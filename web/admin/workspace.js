import { invoke, isTauri } from "@tauri-apps/api/core";
import {
  createElement, Cloud, Layers, Zap, ArrowDownToLine, ArrowUpFromLine, RefreshCw, Info,
} from "lucide";
import { api, origin } from "./api.js";
import { showCatalog } from "./catalog.js";
import { setupDocumentEditor } from "./document-editor.js";
import props from "../../Directory.Build.props?raw";
let managerRunning = false;

function releaseManagerButton(panel) {
  const button = element(panel, "button");
  button.className = "primary";
  const message = element(panel, "div");
  message.setAttribute("role", "status");
  function update() {
    button.disabled = managerRunning;
    button.textContent = managerRunning
      ? "发布管理器启动中或已打开"
      : "打开发布管理器";
  }
  update();
  button.onclick = async () => {
    managerRunning = true;
    message.textContent = "";
    update();
    try {
      await api("packaging");
      await invoke("open_release_manager");
    } catch (error) {
      message.textContent = String(error);
    } finally {
      managerRunning = false;
      update();
      window.dispatchEvent(new Event("manager-closed"));
    }
  };
  if (managerRunning)
    window.addEventListener("manager-closed", update, { once: true });
}

const version = props.match(/<Version>(.*?)<\/Version>/)[1];
const packages = [
  [
    "引擎 · Windows x64",
    "EXE",
    "在发布管理器选择「引擎（EXE）」，按需勾选随引擎发布的插件。\n输出目录  artifacts/release",
  ],
  [
    "独立插件",
    "V2DPlugin",
    "选择「仅打包插件」，每个勾选项生成一个 .V2DPlugin 文件。\n输出目录  artifacts/extensions",
  ],
];
function element(parent, tag, text) {
  const node = document.createElement(tag);
  node.textContent = text;
  parent.append(node);
  return node;
}
function usageIcon(shape) {
  const icon = createElement(shape);
  icon.setAttribute("aria-hidden", "true");
  return icon;
}

function usageMetric(grid, label, icon, metric, used, limit, unit) {
  const monthly = metric === "pages";
  const card = element(grid, "div");
  card.className = "usage-metric " + metric;
  const heading = element(card, "h4", label);
  heading.prepend(usageIcon(icon));
  if (!Number.isFinite(used)) {
    const permission = monthly ? "Pages Read" : "Account Analytics Read";
    element(card, "div", "读取失败").className = "usage-error";
    element(card, "div", "请重试或检查 " + permission + " 权限");
    return;
  }
  const ratio = used / limit;
  const warning = ratio >= 1 ? "已达上限" : ratio >= 0.8 ? "接近上限" : "";
  if (warning) card.classList.add(ratio >= 1 ? "full" : "warning");
  const percent = ratio > 0 && ratio < 0.001 ? "<0.1%" : Math.floor(used * 1000 / limit) / 10 + "%";
  element(heading, "span", percent);
  const amount = element(card, "div");
  amount.className = "usage-amount";
  element(amount, "b", used.toLocaleString("zh-CN"));
  element(amount, "span", " / " + limit.toLocaleString("zh-CN"));
  const bar = element(card, "progress");
  bar.setAttribute("aria-label", label);
  bar.setAttribute("aria-valuetext", used + " / " + limit + " " + unit + "，" + percent);
  bar.max = limit;
  bar.value = used;
  const left = Math.max(0, limit - used).toLocaleString("zh-CN");
  const detail = element(card, "div", (monthly ? "预计剩余 " : "剩余 ") + left + " " + unit);
  if (warning) element(detail, "b", warning);
}

function showUsage(root) {
  const panel = element(root, "article");
  panel.className = "usage";
  const header = element(panel, "header");
  element(header, "h3", "Cloudflare 额度").prepend(usageIcon(Cloud));
  const status = element(header, "span");
  status.setAttribute("role", "status");
  const button = element(header, "button", "刷新额度");
  button.prepend(usageIcon(RefreshCw));
  const grid = element(panel, "div");
  grid.className = "usage-grid";
  const note = element(panel, "div");
  note.className = "usage-note";
  note.append(usageIcon(Info));
  const period = element(note, "span");
  note.hidden = true;
  async function refresh() {
    button.disabled = true;
    grid.setAttribute("aria-busy", "true");
    status.textContent = "正在读取用量…";
    status.classList.remove("usage-error");
    try {
      const data = await api("usage");
      grid.replaceChildren();
      note.hidden = true;
      if (!data.configured) {
        throw new Error("请在 Worker 设置 ANALYTICS_ACCOUNT_ID 和 ANALYTICS_TOKEN。");
      }
      status.textContent = "更新于 " + new Date(data.end).toLocaleString("zh-CN") + "（本地时间）";
      usageMetric(grid, "Pages 部署", Layers, "pages", data.pages, 500, "次");
      usageMetric(grid, "Workers 请求", Zap, "workers", data.requests, 100000, "次");
      usageMetric(grid, "D1 读取", ArrowDownToLine, "reads", data.reads, 5000000, "行");
      usageMetric(grid, "D1 写入", ArrowUpFromLine, "writes", data.writes, 100000, "行");
      period.textContent = "Pages 按本站 " + data.end.slice(0, 7) +
        "（UTC）部署记录估算，构建余额以 Cloudflare 为准。Workers 和 D1 按账户统计，每日北京时间 08:00 重置，数据可能延迟。";
      note.hidden = false;
    } catch (error) {
      status.classList.add("usage-error");
      status.textContent = error.message + (grid.childElementCount ? " 当前显示上次结果。" : "");
    } finally {
      grid.setAttribute("aria-busy", "false");
      button.disabled = false;
    }
  }
  button.onclick = refresh;
  refresh();
}

export function showWorkspace(root, route, title, state) {
  root.replaceChildren();
  const header = element(root, "header");
  element(header, "h1", title);
  if (route === "wiki" || route === "manual") {
    const url = new URL("/" + route + "/", origin);
    const link = element(header, "a", "在新窗口打开 ↗");
    link.href = url.href;
    link.target = "_blank";
    link.rel = "noopener";
    const frame = element(root, "iframe");
    frame.title = title;
    frame.src = url.href;
    setupDocumentEditor(header, route, frame);
    return;
  }
  if (route === "packages" || route === "overview")
    element(header, "span", "后台构建时源码 v" + version).className = "demo";
  if (route === "overview") {
    const grid = element(root, "section");
    grid.className = "modules";
    const pending = state.feedback.filter(
      (r) => !r.archived && r.status === 1,
    ).length;
    for (const [key, label, value] of [
      ["feedback", "用户反馈", pending + " 条待处理"],
      ["packages", "打包管理", "发布管理器"],
      ["releases", "版本日志", state.releases.length + " 个版本 · " +
        state.releases.filter(row => row.url).length + " 个可下载"],
      ["wiki", "百科", "机制百科 · 词条与编辑"],
      ["manual", "用户手册", "图文手册 · 操作与示例"],
      ["plugins", "插件大全", state.plugins.length + " 个扩展"],
    ]) {
      const card = element(grid, "a");
      card.href = "#" + key;
      const symbol = document.querySelector(
        '#navigation a[href="#' + key + '"] svg',
      );
      if (symbol) card.append(symbol.cloneNode(true));
      element(card, "h3", label);
      element(card, "div", value);
    }
    showUsage(root);
    element(root, "h3", "近期版本日志");
  }
  if (route !== "packages") {
    showCatalog(root, header, route, state);
    return;
  }
  const panel = element(root, "article");
  panel.className = "catalog";
  element(panel, "h3", "本地发布管理器");
  if (isTauri()) {
    releaseManagerButton(panel);
  } else {
    element(panel, "div", "在项目根目录运行以下命令打开打包工具");
    element(panel, "pre", ".\\scripts\\run-release-manager.ps1");
    const copy = element(panel, "button", "复制启动命令");
    copy.onclick = async () => {
      try {
        await navigator.clipboard.writeText(
          panel.querySelector("pre").textContent,
        );
        copy.textContent = "已复制";
      } catch {
        copy.textContent = "请手动复制上方命令";
      }
    };
  }
  for (const [heading, meta, text] of packages) {
    const item = element(panel, "details");
    item.open = true;
    const summary = element(item, "summary", heading);
    element(summary, "span", meta);
    element(item, "pre", text);
  }
}
