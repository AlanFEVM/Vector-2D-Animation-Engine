import MarkdownIt from "markdown-it";
import DOMPurify from "dompurify";

const wiki = location.pathname.startsWith("/wiki/");
const section = wiki ? "wiki" : "manual";
const slug = "wiki/" + (location.pathname.split("/")[2] || "index");
const markdown = new MarkdownIt({ html: false });
const updated = new Map();
const sanitize = (html) =>
  DOMPurify.sanitize(html, {
    ALLOWED_TAGS:
      "h2 h3 h4 h5 p span div a img strong b i em code pre blockquote ol ul li table thead tbody tr th td br hr figure figcaption button del kbd".split(
        " ",
      ),
    ALLOWED_ATTR: [
      "class",
      "href",
      "src",
      "width",
      "height",
      "alt",
      "type",
      "title",
      "loading",
      "colspan",
      "rowspan",
    ],
    ALLOW_DATA_ATTR: false,
    ALLOWED_URI_REGEXP: /^(?:https:\/\/|\/(?!\/)|#|images\/|\.\.?\/)/,
  });
const home = document.createElement("a");
home.href = "/";
home.textContent = "返回官网";
if (wiki) document.querySelector(".wiki-header")?.append(home);
else document.querySelector(".hero-top")?.prepend(home);

let searchItems = [];
let searchReady;
if (wiki) {
  const search = document.createElement("input");
  search.type = "search";
  search.placeholder = "搜索百科";
  search.style.cssText =
    "width:100%;padding:7px;border-radius:4px;color:#182938;background:white";
  const results = document.createElement("div");
  results.style.cssText =
    "position:absolute;background:white;z-index:90;max-height:50vh;overflow:auto;box-shadow:0 6px 24px #1233";
  document.querySelector(".wiki-search")?.replaceChildren(search, results);
  search.oninput = () => {
    results.replaceChildren();
    const term = search.value.trim().toLowerCase();
    if (!term) return;
    for (const item of searchItems) {
      if (
        !(item.title + (updated.get(item.slug)?.body ?? item.body))
          .toLowerCase()
          .includes(term)
      )
        continue;
      const link = document.createElement("a");
      link.textContent = item.title;
      link.style.cssText = "display:block;color:#175985;padding:10px 24px";
      link.href = "/" + item.slug.replace(/\/index$/, "") + "/";
      results.append(link);
    }
    if (!results.children.length) results.textContent = "未找到词条";
  };
  searchReady = fetch("/wiki-sources.json")
    .then((r) => r.json())
    .then((list) => {
      searchItems = list;
    })
    .catch(console.warn);
}
async function refresh() {
  if (document.hidden) return;
  const response = await fetch("/api/documents?section=" + section);
  if (!response.ok) return;
  await searchReady;
  for (const item of await response.json()) {
    if ((updated.get(item.slug)?.revision || 0) >= item.revision) continue;
    updated.set(item.slug, item);
    if (wiki && item.slug !== slug) continue;
    const target = wiki
      ? document.querySelector(".sl-markdown-content")
      : document.getElementById(item.slug.split("/")[1]);
    if (!target) continue;
    target.innerHTML = sanitize(wiki ? markdown.render(item.body) : item.body);
    if (wiki) {
      for (const heading of target.querySelectorAll("h2,h3,h4,h5")) {
        heading.id = heading.textContent
          .trim()
          .toLowerCase()
          .replace(/\s+/g, "-");
      }
      for (const link of target.querySelectorAll("a[href]")) {
        if (link.origin !== location.origin) continue;
        const path = link.pathname.replace(/^\//, "").replace(/\/$/, "");
        if (searchItems.some((page) => page.slug === "wiki/" + path)) {
          link.pathname = "/wiki/" + path + "/";
        }
      }
    } else {
      const label = document.querySelector('nav a[href="#' + target.id + '"]');
      if (label && target.querySelector("h2"))
        label.textContent = target.querySelector("h2").textContent;
      for (const button of target.querySelectorAll(".zoom"))
        button.onclick = () => {
          const img = button.querySelector("img");
          if (!img) return;
          document.querySelector("dialog img").src = img.src;
          document.querySelector("dialog p").textContent = img.alt;
          document.querySelector("dialog").showModal();
        };
    }
  }
}
refresh().catch(console.warn);
document.addEventListener("visibilitychange", () =>
  refresh().catch(console.warn),
);
setInterval(() => refresh().catch(console.warn), 60000);
