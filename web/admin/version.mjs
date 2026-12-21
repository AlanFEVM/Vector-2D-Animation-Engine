import { readFileSync } from "node:fs";

// The desktop app, web dashboard and Worker must agree on one release number.
const manifest = readFileSync(new URL("./src-tauri/Cargo.toml", import.meta.url), "utf8");
export const adminVersion = manifest.match(/^version\s*=\s*"(\d+\.\d+\.\d+)"\s*$/m)?.[1];
if (!adminVersion) throw new Error("无法读取管理后台版本号");
