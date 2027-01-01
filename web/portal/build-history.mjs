import {readFile, writeFile} from "node:fs/promises";
import {createHash} from "node:crypto";
import {isListed} from "./withdrawn.mjs";

// showInApplication controls the desktop changelog only. Never infer a
// download URL or a published package from a release note.
const source = new URL("../../release/release-notes.json", import.meta.url);
const {releases} = JSON.parse(await readFile(source, "utf8"));
const history = releases.filter(isListed).map(({version, releaseDate, locales}) => {
  const {summary, sections} = locales["zh-CN"];
  return {version, date: releaseDate, description: summary, sections};
});
const json = JSON.stringify(history);
export const historyRevision = createHash("sha256").update(json).digest("hex");
await writeFile(new URL("public/site-assets/history.json", import.meta.url), json);
