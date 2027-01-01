import {
  authenticate,
  sessionFor,
  digest,
  random,
  limit,
  check,
  field,
  write,
  authorized,
} from "./security.js";
import { changeCatalog, releaseDownloads } from "./catalog.js";
import { adminVersion, historyRevision, slugs } from "./target.json";
import historyNotes from "./public/site-assets/history.json";
import { mergeHistory } from "../site/site-assets/history.js";
import { isListed } from "./withdrawn.mjs";

const sources = ["官网", "桌面软件"];
const releases =
  "SELECT id,version,url,sha256,description,date,revision FROM releases ORDER BY rank DESC";
const plugins =
  "SELECT id,name,version,url,description,revision FROM plugins WHERE deleted=0 ORDER BY id DESC";
const rows = async (statement) => (await statement.all()).results;

async function feedback(db, data, ip) {
  await limit(db, "submit", ip, 12);
  const title = field(data.title, 120);
  const text = field(data.text, 4000);
  const contact = field(data.contact ?? "", 160, true);
  const version = field(data.version ?? "", 32, true);
  check(sources.includes(data.source) && [0, 1, 2].includes(data.type));
  const requestId = data.requestId ?? random();
  check(typeof requestId === "string" && /^[a-f0-9]{32}$/.test(requestId));
  const receipt = random();
  const values = [title, text, contact, data.source, version, data.type];
  const fingerprint = await digest(JSON.stringify([requestId, ...values]));
  const item = await db
    .prepare(
      `INSERT INTO feedback(receipt,requestId,title,text,contact,source,version,type)
    VALUES(?,?,?,?,?,?,?,?) ON CONFLICT(requestId) DO NOTHING RETURNING id,receipt`,
    )
    .bind(receipt, fingerprint, ...values)
    .first();
  return (
    item ||
    db
      .prepare("SELECT id,receipt FROM feedback WHERE requestId=?")
      .bind(fingerprint)
      .first()
  );
}

async function state(db, user, cursor) {
  // Capture before the snapshot so a concurrent commit can only cause a redundant refresh.
  const version = await db
    .prepare(
      `SELECT
    coalesce((SELECT max(id) FROM audit),0) AS audit,
    coalesce((SELECT max(id) FROM feedback),0) AS ticket,
    (SELECT username FROM admins WHERE id=1) AS first,
    (SELECT username FROM admins WHERE id=2) AS second`,
    )
    .first();
  const next = JSON.stringify({ ...version, historyRevision });
  if (cursor === next) return { unchanged: true };
  const result = await db.batch([
    db.prepare("SELECT username FROM admins ORDER BY id"),
    db.prepare(`SELECT f.id,title,text,contact,source,version,type,date,status,note,reply,star,archived,revision,
      coalesce(a.username,'') AS assignee FROM feedback f LEFT JOIN admins a ON f.owner=a.id ORDER BY f.id DESC`),
    db.prepare(plugins),
    db.prepare(releases),
  ]);
  return {
    username: user.username,
    cursor: next,
    admins: result[0].results.map((a) => a.username),
    feedback: result[1].results,
    plugins: result[2].results,
    releases: mergeHistory(historyNotes, result[3].results.filter(isListed)),
  };
}

async function assign(db, user, data) {
  check(
    [1, 2, 3].includes(data.status) &&
      [0, 1].includes(data.archived) &&
      [0, 1].includes(data.star),
  );
  const name = field(data.assignee, 32, true);
  await write(
    db
      .prepare(
        `UPDATE feedback SET status=?,note=?,reply=?,star=?,archived=?,
    owner=(SELECT id FROM admins WHERE username=?),actor=?,revision=revision+1
    WHERE id=? AND revision=? AND (?='' OR EXISTS(SELECT 1 FROM admins WHERE username=?)) AND ${authorized}`,
      )
      .bind(
        data.status,
        field(data.note, 4000, true),
        field(data.reply, 4000, true),
        data.star,
        data.archived,
        name,
        user.id,
        data.id,
        data.revision,
        name,
        name,
        user.session,
      ),
  );
}

async function documentEdit(db, user, data) {
  const slug = field(data.slug, 80);
  check(slugs.includes(slug));
  const find = () =>
    db
      .prepare("SELECT body,revision FROM documents WHERE slug=?")
      .bind(slug)
      .first();
  if (data.body === undefined) return (await find()) ?? { revision: 0 };
  const body = field(data.body, 140000);
  if (slug.startsWith("manual/"))
    check(/<h2>[^<>]+<\/h2>/.test(body), 400, "手册章节需保留 h2 标题");
  check(Number.isInteger(data.revision));
  if (data.revision === 0) {
    await write(
      db
        .prepare(
          `INSERT OR IGNORE INTO documents(slug,body,actor) SELECT ?,?,? WHERE ${authorized}`,
        )
        .bind(slug, body, user.id, user.session),
    );
  } else {
    await write(
      db
        .prepare(
          `UPDATE documents SET body=?,actor=?,revision=revision+1,updated=CURRENT_TIMESTAMP
      WHERE slug=? AND revision=? AND ${authorized}`,
        )
        .bind(body, user.id, slug, data.revision, user.session),
    );
  }
  return { revision: data.revision + 1 };
}

import { cloudflareUsage } from "./usage.js";

async function handle(req, env, path) {
  const db = env.DB;
  if (path === "/api/admin/version" && req.method === "GET") {
    return { adminVersion };
  }
  if (path === "/api/catalog" && req.method === "GET") {
    const [versions, extensions] = await db.batch([
      db.prepare(releases),
      db.prepare(plugins),
    ]);
    const listed = versions.results.filter(isListed);
    return {
      releases: listed,
      plugins: extensions.results,
      latest: listed[0] ?? null,
    };
  }
  if (path === "/api/documents" && req.method === "GET") {
    const section = new URL(req.url).searchParams.get("section");
    check(section === "wiki" || section === "manual");
    return rows(
      db
        .prepare("SELECT slug,body,revision FROM documents WHERE slug LIKE ?")
        .bind(section + "/%"),
    );
  }
  check(
    req.method === "POST" &&
      req.headers.get("Content-Type")?.toLowerCase().split(";")[0] ===
        "application/json",
    405,
  );
  const max = path === "/api/admin/document" ? 600000 : 100000;
  check(Number(req.headers.get("content-length")) <= max, 413);
  let raw = "";
  const decoder = new TextDecoder();
  check(req.body);
  for await (const chunk of req.body) {
    raw += decoder.decode(chunk, { stream: true });
    check(raw.length <= max, 413);
  }
  const data = JSON.parse(raw + decoder.decode());
  check(data && typeof data === "object" && !Array.isArray(data));
  const ip = req.headers.get("cf-connecting-ip") || "local";
  if (path === "/api/feedback") return feedback(db, data, ip);
  if (path === "/api/track") {
    const receipt = field(data.receipt, 32);
    check(/^[0-9a-f]{32}$/i.test(receipt));
    const row = await db
      .prepare("SELECT id,status,reply FROM feedback WHERE receipt=?")
      .bind(receipt.toLowerCase())
      .first();
    check(row, 404, "未找到该回执");
    return row;
  }
  check(path.startsWith("/api/admin/"), 404);
  const action = path.slice("/api/admin/".length);
  if (action !== "logout" && data.adminVersion !== adminVersion) {
    throw Object.assign(new Error(
      `管理后台需要更新至 v${adminVersion}。桌面端请拉取最新代码并重新构建，网页端请刷新。`,
    ), { status: 412, adminVersion });
  }
  if (action === "login") return authenticate(db, data, ip);
  const user = await sessionFor(db, req);
  if (action === "logout") {
    await db
      .prepare("UPDATE admins SET session=NULL WHERE session=?")
      .bind(user.session)
      .run();
    return { ok: true };
  }
  if (action === "account") return authenticate(db, data, ip, user);
  check(!user.mustChange, 403, "首次登录请先修改密码");
  if (action === "usage") return cloudflareUsage(env);
  if (action === "downloads") return releaseDownloads(db);
  if (action === "packaging") return { ok: true };
  if (action === "state") return state(db, user, data.cursor);
  if (action === "document") return documentEdit(db, user, data);
  if (data.id !== undefined)
    check(Number.isSafeInteger(data.id) && Number.isSafeInteger(data.revision));
  if (action === "feedback") await assign(db, user, data);
  else if (["plugin", "release"].includes(action))
    await changeCatalog(db, user, data, action);
  else check(false, 404);
  return { ok: true };
}

export default {
  async fetch(req, env) {
    const url = new URL(req.url);
    const origin = req.headers.get("origin");
    const headers = {
      "Cache-Control": "no-store",
      Vary: "Origin",
      "X-Content-Type-Options": "nosniff",
    };
    const response = (body, status = 200) =>
      Response.json(body, { status, headers });
    if (origin && origin !== url.origin) {
      if (
        !["http://tauri.localhost", "https://tauri.localhost"].includes(origin)
      )
        return response({ error: "来源无效" }, 403);
      headers["Access-Control-Allow-Origin"] = origin;
      headers["Access-Control-Allow-Headers"] = "Content-Type, Authorization";
      headers["Access-Control-Allow-Methods"] = "POST, GET, OPTIONS";
    }
    if (req.method === "OPTIONS")
      return new Response(null, { status: 204, headers });
    try {
      return response(await handle(req, env, url.pathname));
    } catch (error) {
      if (error.status)
        return response({ error: error.message, adminVersion: error.adminVersion }, error.status);
      if (error instanceof SyntaxError)
        return response({ error: "JSON 格式错误" }, 400);
      if (error.message.includes("UNIQUE constraint"))
        return response({ error: "名称或版本已被占用，请刷新" }, 409);
      console.error("Request failed", url.pathname, error.name);
      return response({ error: "服务暂时不可用，请稍后重试" }, 500);
    }
  },
};
