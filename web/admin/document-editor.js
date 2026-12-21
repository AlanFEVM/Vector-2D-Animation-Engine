import { api, origin } from "./api.js";

export function setupDocumentEditor(header, route, frame) {
  const button = document.createElement("button");
  button.className = "primary";
  button.textContent = route === "wiki" ? "编辑词条" : "编辑章节";
  header.append(button);
  button.onclick = async () => {
    button.disabled = true;
    try {
      const response = await fetch(origin + "/" + route + "-sources.json");
      if (!response.ok) throw Error("无法读取文档");
      const pages = await response.json();
      if (header.isConnected) await edit(pages, frame);
    } catch (error) {
      alert(error.message);
    } finally {
      button.disabled = false;
    }
  };
}

async function edit(pages, frame) {
  const dialog = document.createElement("dialog");
  dialog.style.width = "min(840px,100%)";
  dialog.innerHTML = `<header><select aria-label="页面"></select><button data-close>关闭</button></header>
 <p></p><textarea aria-label="正文" style="width:100%;height:55vh;font-family:monospace"></textarea>
 <details hidden><summary>查看最新内容</summary><pre></pre></details>
 <header><output></output><button class="primary">保存并公开</button></header>`;
  const select = dialog.querySelector("select");
  const source = dialog.querySelector("textarea");
  const save = dialog.querySelector(".primary");
  const status = dialog.querySelector("output");
  const details = dialog.querySelector("details");
  const close = dialog.querySelector("[data-close]");
  let current,
    version,
    original,
    working = false;
  for (const page of pages) select.add(new Option(page.title, page.slug));
  function busy(value) {
    working = value;
    close.disabled = select.disabled = source.disabled = save.disabled = value;
  }
  function discard() {
    return source.value === original || confirm("放弃未保存的编辑？");
  }
  function end() {
    dialog.close();
    dialog.remove();
    window.removeEventListener("session-ended", end);
  }
  async function load() {
    busy(true);
    details.hidden = true;
    current = pages[select.selectedIndex];
    source.value = original = "";
    status.textContent = "读取中…";
    try {
      const result = await api("document", { slug: current.slug });
      source.value = original = result.body ?? current.body;
      version = result.revision;
      status.textContent = "修订 " + version;
      busy(false);
    } catch (error) {
      status.textContent = error.message;
      working = close.disabled = select.disabled = false;
    }
  }
  close.onclick = () => {
    if (discard()) end();
  };
  dialog.oncancel = (e) => {
    e.preventDefault();
    if (!working && discard()) end();
  };
  select.onchange = () => {
    if (discard()) load();
    else select.value = current.slug;
  };
  dialog.querySelector("p").textContent = pages[0].slug.startsWith("wiki/")
    ? "使用 Markdown 编辑正文。保存后官网读者可见。"
    : "编辑此章节的 HTML，保留标题、图片与排版标签。保存后官网读者可见。";
  save.onclick = async () => {
    if (!source.value.trim() || source.value === original) {
      status.textContent = "请先修改正文";
      return;
    }
    if (!confirm("将本次修订公开到官网？")) return;
    busy(true);
    try {
      const result = await api("document", {
        slug: current.slug,
        revision: version,
        body: source.value,
      });
      version = result.revision;
      original = source.value;
      status.textContent = "已公开修订 " + version;
      const url = current.slug.startsWith("wiki/")
        ? "/" + current.slug.replace(/\/index$/, "") + "/"
        : "/manual/#" + current.slug.split("/")[1];
      frame.src = origin + url;
    } catch (error) {
      status.textContent = error.message;
      if (error.status === 409) {
        try {
          const latest = await api("document", { slug: current.slug });
          details.hidden = false;
          details.querySelector("pre").textContent = latest.body;
          status.textContent =
            "另一位管理员已修改。请复制草稿，重新打开后合并。";
        } catch (failure) {
          status.textContent = failure.message;
        }
      }
    } finally {
      busy(false);
    }
  };
  window.addEventListener("session-ended", end);
  document.body.append(dialog);
  dialog.showModal();
  await load();
}
