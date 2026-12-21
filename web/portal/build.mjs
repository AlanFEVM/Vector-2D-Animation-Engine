import { readFile, writeFile, cp, mkdir, rm } from "node:fs/promises";
import { execFileSync } from "node:child_process";
import { build } from "esbuild";
import { fileURLToPath } from "node:url";
import { adminVersion } from "../admin/version.mjs";
process.chdir(fileURLToPath(new URL(".", import.meta.url)));
const read = (path) => readFile(path, "utf8");
const wiki = "../../docs/encyclopedia";
const run = (cwd, script) =>
  execFileSync(process.execPath, [process.env.npm_execpath, "run", script], {
    cwd,
    stdio: "inherit",
  });
run(wiki, "build");
run("../admin", "build");
const version = (await read("../../Directory.Build.props")).match(
  /<Version>(.*?)<\/Version>/,
)[1];
await rm("public", { recursive: true, force: true });
await cp("../site", "public", { recursive: true });
const { historyRevision } = await import("./build-history.mjs");
await cp("../admin/dist", "public/admin", { recursive: true });
for (const folder of [
  "_astro",
  "manual",
  "images",
  "vector2d.ico",
  "USER_GUIDE.md",
]) {
  await cp(wiki + "/dist/" + folder, "public/" + folder, { recursive: true });
}
const sections = { wiki: [], manual: [] };
const script = '<script type="module" src="/documents.js"></script>';
const { wikiSections } =
  await import("../../docs/encyclopedia/src/wiki-sections.mjs");
const slugs = [
  "index",
  "edit-guide",
  "entry-template",
  ...wikiSections.map((item) => item.slug),
];
for (const slug of slugs) {
  const folder = slug === "index" ? "" : slug + "/";
  const md = await read(wiki + "/src/content/docs/" + slug + ".md");
  const title = md.match(/^title: *(.*)/m)[1];
  sections.wiki.push({
    slug: "wiki/" + slug,
    title,
    body: md.replace(/^---[\s\S]*?---\s*/, ""),
  });
  const html = await read(wiki + "/dist/" + folder + "index.html");
  const output = html
    .replace(/href="\/([^"]*)"/g, (match, path) => {
      const segment = path.split(/[\/#]/)[0];
      return !segment || slugs.includes(segment)
        ? 'href="/wiki/' + path + '"'
        : match;
    })
    .replace("</body>", script + "</body>");
  await mkdir("public/wiki/" + folder, { recursive: true });
  await writeFile("public/wiki/" + folder + "index.html", output);
}
const manual = await read("public/manual/index.html");
for (const section of manual.matchAll(
  /<section id="([\w-]+)">([\s\S]*?)<\/section>/g,
)) {
  sections.manual.push({
    slug: "manual/" + section[1],
    title: section[2].match(/<h2>(.*?)<\/h2>/)[1],
    body: section[2],
  });
}
await writeFile(
  "public/manual/index.html",
  manual
    .replace('id="wiki-entry" href="../"', 'id="wiki-entry" href="/wiki/"')
    .replace("</body>", script + "</body>"),
);
for (const [name, items] of Object.entries(sections))
  await writeFile("public/" + name + "-sources.json", JSON.stringify(items));
await writeFile(
  "target.json",
  JSON.stringify({
    version,
    adminVersion,
    historyRevision,
    slugs: Object.values(sections)
      .flat()
      .map((item) => item.slug),
  }),
);
await build({
  entryPoints: ["documents.js"],
  bundle: true,
  minify: true,
  outfile: "public/documents.js",
});
await cp("_headers", "public/_headers");
