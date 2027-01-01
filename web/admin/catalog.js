import { $, showConflict } from "./ui.js";
import { api, origin } from "./api.js";
import { invoke, isTauri } from "@tauri-apps/api/core";
import { createElement, Download, Github, RefreshCw } from "lucide";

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
    ? "GitHub Releases 的 .V2DPlugin 或 .zip 下载链接"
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
      const suffixes = plugin ? [".V2DPlugin", ".zip"] : [".exe"];
      if (
        !/^https:\/\/github\.com\/[\w.-]+\/[\w.-]+\/releases\/download\/[^/?#]+\/[^/?#]+$/i.test(
          values.url,
        ) ||
        !suffixes.some((ext) => values.url.toLowerCase().endsWith(ext.toLowerCase()))
      ) {
        error.textContent =
          "请填写 GitHub Releases 中 " + suffixes.join(" 或 ") + " 文件的直接下载链接。";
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
  downloadCache = undefined;
  dialog.close();
  form.reset();
  current = null;
  dialog.querySelector('[role="alert"]').textContent = "";
}

let downloadCache;

async function fetchDownloads() {
  try {
    return await api("downloads");
  } catch (error) {
    // Keep login, permission and client version errors on the normal admin path.
    if (!isTauri() || !(error.status >= 500 || error.name === "NetworkError")) throw error;
    return { counts: await invoke("github_downloads") };
  }
}

function showDownloads(toolbar, items) {
  const packages = new Set(items.map(row => row.url).filter(Boolean));
  if (!packages.size) return;
  const key = JSON.stringify([...packages]);
  const group = document.createElement("div");
  group.className = "download-total";
  const status = document.createElement("span");
  status.setAttribute("role", "status");
  const refresh = document.createElement("button");
  refresh.title = "刷新 GitHub 下载量";
  refresh.setAttribute("aria-label", refresh.title);
  refresh.append(createElement(RefreshCw));
  group.append(createElement(Github), status, refresh);
  toolbar.append(group);
  const cells = new Map();
  let counts = downloadCache?.key === key ? downloadCache.last : undefined;
  function update(cell, url) {
    const value = counts?.get(url);
    cell.textContent = value !== undefined ? value.toLocaleString("zh-CN") + " 次" :
      counts ? "暂无数据" : "读取中…";
  }
  async function load(force) {
    refresh.disabled = true;
    status.textContent = "正在读取 GitHub 下载量…";
    if (downloadCache?.key !== key || force || Date.now() >= downloadCache.expires) {
      downloadCache = { key, expires: Date.now() + 300000, result: fetchDownloads(), last: counts };
    }
    const pending = downloadCache;
    try {
      const result = await pending.result;
      const current = new Map(Object.entries(result.counts).filter(([url, n]) =>
        packages.has(url) && Number.isSafeInteger(n) && n >= 0));
      if (!current.size) throw new Error("未获取到安装包下载量");
      counts = pending.last = current;
      const total = [...counts.values()].reduce((sum, n) => sum + n, 0);
      status.textContent = counts.size === packages.size
        ? "安装包累计下载 " + total.toLocaleString("zh-CN") + " 次"
        : "已获取 " + counts.size + " / " + packages.size + " 个版本的下载量";
    } catch {
      pending.expires = Date.now() + 30000;
      status.textContent = counts?.size ? "刷新失败，显示上次下载量" : "下载量暂不可用，请稍后刷新";
      counts ??= new Map();
    } finally {
      for (const [url, cell] of cells) update(cell, url);
      refresh.disabled = false;
    }
  }
  refresh.onclick = () => load(true);
  load(false);
  return (parent, url) => {
    const count = document.createElement("span");
    count.className = "download-count";
    count.title = "GitHub 安装包累计下载次数";
    const value = document.createElement("span");
    cells.set(url, value);
    update(value, url);
    count.append(createElement(Download), value);
    parent.append(count);
  };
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
  let addDownloadCount;
  if (!overview) {
    const button = document.createElement("button");
    button.className = "primary";
    button.textContent = isPlugin ? "新增扩展" : "发布新版本";
    button.onclick = () => edit(isPlugin);
    header.append(button);
    const toolbar = document.createElement("div");
    toolbar.className = "catalog-tools";
    toolbar.append(search);
    panel.append(toolbar);
    if (!isPlugin) addDownloadCount = showDownloads(toolbar, items);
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
      meta.className = "catalog-meta";
      if (row.url) addDownloadCount?.(meta, row.url);
      const date = document.createElement("time");
      date.textContent = row.date || "";
      meta.append(date);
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
          const format = /\.zip$/i.test(url.pathname) ? "ZIP" : "V2DPlugin";
          link.textContent = "下载 " + (isPlugin ? format : "EXE") + " ↗";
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
