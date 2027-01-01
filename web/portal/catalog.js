import { check, field, write, authorized } from "./security.js";
import { version as sourceVersion } from "./target.json";

function rank(version) {
  check(/^(0|[1-9]\d{0,3})\.(0|[1-9]\d{0,4})\.(0|[1-9]\d{0,4})$/.test(version));
  const order = version
    .split(".")
    .reduce((n, part) => n * 1000000 + Number(part), 0);
  check(Number.isSafeInteger(order));
  return order;
}

const repo = "AlanFEVM/Vector-2D-Animation-Engine";

export async function releaseDownloads(db) {
  const { results } = await db.prepare("SELECT version,url FROM releases").all();
  const packages = new Map(results.map(row => [row.url, "v" + row.version]));
  const counts = new Map();
  const signal = AbortSignal.timeout(12000);
  for (let page = 1; counts.size < packages.size; page++) {
    const response = await fetch(
      "https://api.github.com/repos/" + repo + "/releases?per_page=100&page=" + page,
      {
        headers: { "User-Agent": "Vector2D-Portal", Accept: "application/vnd.github+json" },
        redirect: "manual",
        signal,
      },
    );
    check(response.ok, 502, "暂时无法读取 GitHub 下载量");
    const releases = await response.json();
    for (const release of releases) {
      if (release.draft || release.prerelease) continue;
      for (const asset of release.assets) {
        const url = asset.browser_download_url;
        if (packages.has(url) && packages.get(url) === release.tag_name &&
            asset.state === "uploaded" && Number.isSafeInteger(asset.download_count) &&
            asset.download_count >= 0)
          counts.set(url, asset.download_count);
      }
    }
    if (!response.headers.get("Link")?.includes('rel="next"')) break;
  }
  return { counts: Object.fromEntries(counts) };
}

async function verifyRelease(url, version, hash) {
  const name = "VectorAnimationEngine-" + version + "-win-x64.exe";
  check(
    url ===
      "https://github.com/" +
        repo +
        "/releases/download/v" +
        version +
        "/" +
        name,
    400,
    "请使用项目正式 GitHub Release 的版本化 EXE 链接",
  );
  const response = await fetch(
    "https://api.github.com/repos/" + repo + "/releases/latest",
    {
      headers: {
        "User-Agent": "Vector2D-Portal",
        Accept: "application/vnd.github+json",
      },
      signal: AbortSignal.timeout(10000),
    },
  );
  check(response.ok, 502, "无法核实 GitHub 最新正式版");
  const release = await response.json();
  const file = release.assets.find((asset) => asset.name === name);
  check(
    release.tag_name === "v" + version &&
      file?.browser_download_url === url &&
      file.state === "uploaded" &&
      Number.isSafeInteger(file.size) &&
      file.size > 0 &&
      file.digest === "sha256:" + hash,
    409,
    "版本或摘要与 GitHub 最新正式版不一致",
  );
  return release.published_at.slice(0, 10);
}

export async function changeCatalog(db, user, data, action) {
  const plugin = action === "plugin";
  const description = field(data.description, plugin ? 4000 : 16000, true);
  const id = data.id;
  if (!plugin && id) {
    await write(
      db
        .prepare(
          `UPDATE releases SET description=?,revision=revision+1,actor=?
      WHERE id=? AND revision=? AND ${authorized}`,
        )
        .bind(description, user.id, id, data.revision, user.session),
    );
    return;
  }
  const version = field(data.version, 20);
  const order = rank(version);
  const url = field(data.url, 600);
  if (!plugin) {
    const sha256 = field(data.sha256, 64).toLowerCase();
    check(/^[0-9a-f]{64}$/.test(sha256));
    check(version === sourceVersion, 409, "待发布版本与官网部署的源码版本不符");
    const date = await verifyRelease(url, version, sha256);
    await write(
      db
        .prepare(
          `INSERT INTO releases(version,rank,url,sha256,description,date,actor)
      SELECT ?,?,?,?,?,?,? WHERE NOT EXISTS(SELECT 1 FROM releases WHERE rank>=?) AND ${authorized}`,
        )
        .bind(
          version,
          order,
          url,
          sha256,
          description,
          date,
          user.id,
          order,
          user.session,
        ),
    );
    return;
  }
  const name = field(data.name, 80);
  check(
    /^https:\/\/github\.com\/[\w.-]+\/[\w.-]+\/releases\/download\/[\w.+%-]+\/[\w.+%-]+\.(?:V2DPlugin|zip)$/i.test(
      url,
    ) && new URL(url).href === url,
    400,
    "扩展须为 GitHub Releases 的 .V2DPlugin 或 .zip 链接",
  );
  if (id) {
    await write(
      db
        .prepare(
          `UPDATE plugins SET name=?,version=?,url=?,description=?,deleted=?,actor=?,revision=revision+1
      WHERE id=? AND revision=? AND deleted=0 AND ${authorized}`,
        )
        .bind(
          name,
          version,
          url,
          description,
          data.deleted === true ? 1 : 0,
          user.id,
          id,
          data.revision,
          user.session,
        ),
    );
  } else {
    await write(
      db
        .prepare(
          `INSERT INTO plugins(name,version,url,description,actor)
      SELECT ?,?,?,?,? WHERE ${authorized}`,
        )
        .bind(name, version, url, description, user.id, user.session),
    );
  }
}
