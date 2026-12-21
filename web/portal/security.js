export function check(condition, status = 400, message = "请检查填写的内容") {
  if (!condition) throw Object.assign(new Error(message), { status });
}
export function field(value, max, optional = false) {
  check(
    typeof value === "string" &&
      value.length <= max &&
      (optional || value.trim().length),
  );
  return value.trim();
}
export const random = () => crypto.randomUUID().replaceAll("-", "");
const encoder = new TextEncoder();
export async function digest(text) {
  const hash = await crypto.subtle.digest("SHA-256", encoder.encode(text));
  return Array.from(new Uint8Array(hash), (n) =>
    n.toString(16).padStart(2, "0"),
  ).join("");
}
export const authorized =
  "EXISTS(SELECT 1 FROM admins WHERE session=? AND expires>unixepoch() AND mustChange=0)";
export async function write(statement) {
  const result = await statement.run();
  check(result.meta.changes, 409, "数据已更新或会话已过期，请刷新确认");
}
export async function limit(db, kind, ip, max) {
  const window = Math.floor(Date.now() / 600000);
  const bucket = await digest(kind + ":" + ip + ":" + window);
  const row = await db
    .prepare(
      `INSERT INTO limits VALUES(?,1,?) ON CONFLICT(bucket)
    DO UPDATE SET hits=hits+1 WHERE hits<? RETURNING hits`,
    )
    .bind(bucket, (window + 1) * 600, max)
    .first();
  check(row, 429, "操作过于频繁，请稍后重试");
  if (row.hits === 1)
    await db.prepare("DELETE FROM limits WHERE expires<unixepoch()").run();
}
export async function sessionFor(db, req) {
  const token = req.headers
    .get("Authorization")
    ?.match(/^Bearer ([0-9a-f]{64})$/)?.[1];
  check(token, 401, "需要登录");
  const user = await db
    .prepare("SELECT * FROM admins WHERE session=? AND expires>unixepoch()")
    .bind(await digest(token))
    .first();
  check(user, 401, "会话已失效");
  return user;
}
export async function authenticate(db, data, ip, current) {
  await limit(db, "login", ip, 20);
  const username = field(data.username, 32);
  check(/^[a-zA-Z0-9_.-]{3,32}$/.test(username));
  const proof = field(data.password, 64);
  check(/^[a-f0-9]{64}$/.test(proof));
  const user =
    current ??
    (await db
      .prepare("SELECT * FROM admins WHERE username=?")
      .bind(username)
      .first());
  const salt = user?.verifier.slice(0, 32) ?? random();
  const expected = salt + (await digest(salt + proof));
  check(
    user &&
      crypto.subtle.timingSafeEqual(
        encoder.encode(expected),
        encoder.encode(user.verifier),
      ),
    current ? 403 : 401,
    "用户名或密码不正确",
  );
  const token = random() + random();
  const session = await digest(token);
  if (current) {
    const next = field(data.newPassword, 64);
    check(/^[a-f0-9]{64}$/.test(next) && next !== proof, 400, "请使用新密码");
    const newSalt = random();
    const verifier = newSalt + (await digest(newSalt + next));
    await write(
      db
        .prepare(
          `UPDATE admins SET username=?,verifier=?,mustChange=0,session=?,expires=unixepoch()+28800
      WHERE id=? AND session=? AND expires>unixepoch()`,
        )
        .bind(username, verifier, session, user.id, user.session),
    );
  } else {
    await write(
      db
        .prepare(
          "UPDATE admins SET session=?,expires=unixepoch()+28800 WHERE id=? AND verifier=?",
        )
        .bind(session, user.id, expected),
    );
  }
  return {
    token,
    username: current ? username : user.username,
    mustChange: !current && !!user.mustChange,
  };
}
