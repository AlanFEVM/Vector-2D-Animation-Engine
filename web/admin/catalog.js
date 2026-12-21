import { $, showConflict } from "./ui.js";
import { origin } from "./api.js";

const dialog = $("#catalog-editor");
const form = dialog.querySelector("form");
const fields = form.elements;
const remove = $("#remove-plugin");
let current;
let plugin;

function setupField(name, visible, value, locked = false) {
  const field = fields.namedItem(name);
  field.disabled = !visible;
  field.closest("label").hidden = !visible;
  field.readOnly = locked;
  field.value = value || "";
}

function edit(isPlugin, row) {
  current = row;
  plugin = isPlugin;
  const locked = !plugin && !!row;
  const title = plugin
    ? row
      ? "编辑扩展"
      : "新增扩展"
    : row
      ? "修改版本摘要"
      : "发布新版本";
  $("#editor-title").textContent = title;
  $("#description-label").textContent = plugin ? "扩展介绍" : "官网版本摘要";
  setupField("name", plugin, row?.name);
  setupField("version", true, row?.version, locked);
  setupField("url", true, row?.url, locked);
  fields.url.type = locked ? "text" : "url";
  fields.url.placeholder = plugin
    ? "GitHub Releases 的 ZIP 下载链接"
    : "GitHub Releases 的 EXE 下载链接";
  setupField("sha256", !plugin, row?.sha256, locked);
  const today = new Date();
  const localDate = new Date(
    today.getTime() - today.getTimezoneOffset() * 60000,
  )
    .toISOString()
    .slice(0, 10);
  setupField("date", !plugin, row?.date?.slice(0, 10) || localDate, locked);
  setupField("description", true, row?.description);
  fields.description.maxLength = plugin ? 4000 : 16000;
  remove.hidden = !plugin || !row;
  dialog.querySelector(".primary").textContent = row ? "保存更改" : title;
  dialog.querySelector('[role="alert"]').textContent = "";
  dialog.showModal();
}

export function startCatalog(save) {
  fields.version.pattern = "[0-9]+[.][0-9]+[.][0-9]+";
  fields.version.title = "版本号格式为 0.3.2";
  fields.namedItem("name").maxLength = 80;
  remove.onclick = () => {
    if (confirm("确定从扩展大全删除“" + current.name + "”？"))
      save("plugin", { ...current, deleted: true }, dialog);
  };
  form.onsubmit = (event) => {
    event.preventDefault();
    const values = current && !plugin
      ? { id: current.id, revision: current.revision }
      : { ...current };
    for (const [name, value] of new FormData(form)) {
      if (!fields.namedItem(name).readOnly) values[name] = value.trim();
    }
    const error = dialog.querySelector('[role="alert"]');
    if (plugin || !current) {
      const suffix = plugin ? ".zip" : ".exe";
      if (
        !/^https:\/\/github\.com\/[\w.-]+\/[\w.-]+\/releases\/download\/[^/?#]+\/[^/?#]+$/i.test(
          values.url,
        ) ||
        !values.url.toLowerCase().endsWith(suffix)
      ) {
        error.textContent =
          "请填写 GitHub Releases 中 " + suffix + " 文件的直接下载链接。";
        return;
      }
    }
    if (
      !plugin &&
      !current &&
      !confirm(
        "确认发布 v" +
          values.version +
          "？正式版本的下载地址和校验值发布后不可修改。",
      )
    )
      return;
    save(plugin ? "plugin" : "release", values, dialog);
  };
}

export function checkCatalogConflict(state) {
  if (!dialog.open || !current) return;
  const rows = plugin ? state.plugins : state.releases;
  const latest = rows.find((row) => row.id === current.id);
  if (!latest || latest.revision !== current.revision) {
    showConflict(
      dialog,
      latest
        ? [latest.name, latest.version, latest.url, latest.description]
            .filter(Boolean)
            .join("\n")
        : "该扩展已删除",
    );
  }
}

export function clearCatalog() {
  dialog.close();
  form.reset();
  current = null;
  dialog.querySelector('[role="alert"]').textContent = "";
}

export function showCatalog(root, header, route, state) {
  const overview = route === "overview";
  const isPlugin = route === "plugins";
  const items = isPlugin ? state.plugins : state.releases;
  const panel = document.createElement("article");
  panel.className = "catalog";
  root.append(panel);
  const search = document.createElement("input");
  search.type = "search";
  search.placeholder = isPlugin
    ? "搜索扩展名称、版本或介绍"
    : "搜索版本号或日志";
  if (!overview) {
    const button = document.createElement("button");
    button.className = "primary";
    button.textContent = isPlugin ? "新增扩展" : "发布新版本";
    button.onclick = () => edit(isPlugin);
    header.append(button);
    panel.append(search);
  }
  const list = document.createElement("div");
  panel.append(list);
  function display() {
    const term = search.value.trim().toLowerCase();
    list.replaceChildren();
    for (const row of overview ? items.slice(0, 3) : items) {
      const sections = (row.sections || []).map(({heading, items}) =>
        [heading, ...items.map(text => "• " + text)].join("\n"));
      if (
        ![row.name, "v" + row.version, row.description, ...sections]
          .join(" ")
          .toLowerCase()
          .includes(term)
      )
        continue;
      const item = document.createElement("details");
      const summary = document.createElement("summary");
      summary.textContent =
        (isPlugin ? row.name + "  " : "") + "v" + row.version;
      if (!isPlugin) {
        const status = document.createElement("small");
        status.className = row.url ? "downloadable" : "";
        status.textContent = row.url ? "可下载" : "仅日志";
        summary.append(status);
      }
      const meta = document.createElement("span");
      meta.textContent = row.date || "";
      summary.append(meta);
      const content = document.createElement("pre");
      content.textContent = [row.description, ...sections].filter(Boolean).join("\n\n");
      item.append(summary, content);
      if (!isPlugin && !row.id) {
        const hint = document.createElement("p");
        hint.className = "demo";
        hint.textContent = "此版本尚未登记安装包。日志来自引擎源码，在发布管理器中维护。";
        item.append(hint);
        list.append(item);
        continue;
      }
      if (row.sha256) {
        const hash = document.createElement("code");
        hash.textContent = "SHA-256  " + row.sha256;
        item.append(hash);
      }
      const actions = document.createElement("div");
      actions.className = "actions";
      if (row.url) {
        const url = new URL(row.url, origin);
        if (url.protocol === "https:" || url.origin === origin) {
          const link = document.createElement("a");
          link.href = url.href;
          link.target = "_blank";
          link.rel = "noopener noreferrer";
          link.textContent = "下载 " + (isPlugin ? "ZIP" : "EXE") + " ↗";
          actions.append(link);
        }
      }
      const editButton = document.createElement("button");
      editButton.textContent = isPlugin ? "编辑扩展" : "修改版本摘要";
      editButton.onclick = () => edit(isPlugin, row);
      actions.append(editButton);
      item.append(actions);
      list.append(item);
    }
    if (!list.children.length) {
      const message = document.createElement("p");
      message.textContent = term
        ? "没有匹配的内容"
        : isPlugin
          ? "扩展大全暂无扩展"
          : "暂无已发布版本";
      list.append(message);
    }
  }
  search.oninput = display;
  display();
}
