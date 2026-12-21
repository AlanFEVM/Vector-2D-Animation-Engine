import { invoke, isTauri } from "@tauri-apps/api/core";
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
    "在发布管理器的打包页选择「引擎（EXE）」。\n输出目录  artifacts/release",
  ],
  [
    "MC 场景扩展",
    "ZIP",
    "在发布管理器的打包页选择「MC 场景扩展（ZIP）」。\n输出目录  artifacts/extensions",
  ],
];
function element(parent, tag, text) {
  const node = document.createElement(tag);
  node.textContent = text;
  parent.append(node);
  return node;
}
function showUsage(root) {
  const panel = element(root, "section");
  const header = element(panel, "header");
  element(header, "h3", "Cloudflare 额度");
  const button = element(header, "button", "刷新额度");
  const status = element(panel, "div");
  status.setAttribute("role", "status");
  const grid = element(panel, "div");
  grid.className = "modules usage";
  async function refresh() {
    button.disabled = true;
    grid.replaceChildren();
    status.textContent = "正在读取用量…";
    try {
      const data = await api("usage");
      if (!data.configured) {
        status.textContent = "尚未配置统计。请在 Worker 设置 ANALYTICS_ACCOUNT_ID 和 ANALYTICS_TOKEN。";
        return;
      }
      status.textContent = "Workers 和 D1 按账户统计，每日北京时间 08:00 重置 · 查询于 " +
        new Date(data.end).toLocaleString("zh-CN") + "（本地时间）· 统计可能延迟";
      for (const [label, used, limit, monthly] of [
        ["Pages 本站部署 · " + data.end.slice(0, 7) + " UTC", data.pages, 500, true],
        ["Workers 请求", data.requests, 100000],
        ["D1 读取行数", data.reads, 5000000],
        ["D1 写入行数", data.writes, 100000],
      ]) {
        const card = element(grid, "div");
        element(card, "strong", label);
        if (!Number.isFinite(used)) {
          element(card, "div", monthly ? "读取失败，请检查 Pages Read 权限或重试" :
            "读取失败，请检查 Account Analytics Read 权限或重试");
          continue;
        }
        const ratio = used / limit;
        const warning = ratio >= 1 ? "已达上限" : ratio >= 0.8 ? "接近上限" : "";
        if (monthly) element(card, "div", "预计剩余 " + Math.max(0, limit - used) + " 次");
        const bar = element(card, "progress");
        bar.setAttribute("aria-label", label);
        bar.max = limit;
        bar.value = used;
        element(card, "div", used.toLocaleString() + " / " + limit.toLocaleString());
        element(card, "b", (Math.floor(ratio * 1000) / 10) + "% " + warning);
        if (warning) card.className = "warning";
        if (monthly) element(card, "small", "按部署记录估算，账户构建余额以 Cloudflare 为准");
      }
    } catch (error) {
      status.textContent = error.message;
    } finally {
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
