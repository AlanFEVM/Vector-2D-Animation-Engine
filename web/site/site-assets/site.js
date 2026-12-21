import { mergeHistory } from "./history.js";

const $ = (selector) => document.querySelector(selector);
const headings = {
  home: "二维矢量动画引擎",
  versions: "下载与版本",
  extensions: "扩展大全",
  feedback: "意见反馈",
  track: "查询反馈进度",
};

function showPage() {
  const name = location.hash.slice(1);
  const page = Object.hasOwn(headings, name) ? name : "home";
  const support = page === "feedback" || page === "track";
  document.title = headings[page] + " · Vector 2D";
  for (const section of document.querySelectorAll("main > [id]")) {
    section.hidden = section.id !== (support ? "support" : page);
  }
  $("#track").hidden = page !== "track";
  $("#feedback").hidden = page !== "feedback" || Boolean($("#receipt").textContent);
  $("#sent").hidden = page !== "feedback" || !$("#feedback").hidden;

  for (const link of document.querySelectorAll("header a, .tabs a")) {
    const activePage = support && link.closest("header") ? "feedback" : page;
    if (link.hash === "#" + activePage) link.setAttribute("aria-current", "page");
    else link.removeAttribute("aria-current");
  }
  window.scrollTo(0, 0);
  if (page === "versions") loadHistory();
}

function append(parent, tag, content) {
  const node = document.createElement(tag);
  node.textContent = content;
  parent.append(node);
  return node;
}

async function request(path, data) {
  const options = {signal: AbortSignal.timeout(20000), cache: "no-store"};
  if (data) {
    options.method = "POST";
    options.headers = {"Content-Type": "application/json"};
    options.body = JSON.stringify(data);
  }
  const response = await fetch("/api/" + path, options);
  const result = await response.json();
  if (!response.ok || result.error) throw new Error(result.error || "请求失败，请稍后重试。");
  return result;
}

function downloadUrl(value) {
  if (!value) return null;
  try {
    const url = new URL(value, location.origin);
    if (url.protocol === "https:" || url.origin === location.origin) return url.href;
  } catch {
    return null;
  }
  return null;
}

function renderPackage(container, entry) {
  const plugin = container.id === "plugins";
  const card = append(container, "article", "");
  const row = append(card, "div", "");
  row.className = "row";
  const version = "v" + entry.version.replace(/^v/i, "");
  const title = append(row, "div", "");
  append(title, plugin ? "h2" : "h3", plugin ? entry.name : "Vector 2D " + version);
  append(title, "small", plugin ? version : entry.date);
  const url = downloadUrl(entry.url);
  if (url) {
    const link = append(row, "a", plugin ? "下载扩展" : "下载");
    link.className = "button";
    link.href = url;
    link.setAttribute("aria-label", "下载 " + (entry.name || "Vector 2D") + " " + version);
  } else {
    append(row, "small", !plugin && !packages ? (loading ? "查询中…" : "下载状态未知") : "暂无下载");
  }
  if (entry.description) append(card, "p", entry.description);
  if (entry.sections?.length) {
    const details = append(card, "details", "");
    append(details, "summary", "查看更新日志");
    for (const section of entry.sections) {
      append(details, "h4", section.heading);
      const list = append(details, "ul", "");
      for (const item of section.items) append(list, "li", item);
    }
  }
  if (entry.sha256) append(card, "code", "SHA-256  " + entry.sha256);
}

let historyNotes;
let packages;
let fetchingHistory = false;
const available = $("#available");
available.onchange = filterHistory;

function filterHistory() {
  const cards = $("#releases").querySelectorAll("article");
  let visible = 0;
  for (const card of cards) {
    card.hidden = available.checked && !card.querySelector("a");
    if (!card.hidden) visible++;
  }
  $("#count").textContent = "共 " + visible + " 个版本";
}

function renderHistory() {
  if (!historyNotes && !packages) return;
  const releases = $("#releases");
  releases.replaceChildren();
  for (const entry of mergeHistory(historyNotes || [], packages || [])) {
    renderPackage(releases, entry);
  }
  available.disabled = !packages?.length;
  if (available.disabled) available.checked = false;
  filterHistory();
}

async function loadHistory() {
  if (historyNotes || fetchingHistory) return;
  fetchingHistory = true;
  const status = $("#history-status");
  status.textContent = "正在读取更新日志…";
  try {
    const response = await fetch("/site-assets/history.json", {signal: AbortSignal.timeout(10000)});
    if (!response.ok) throw new Error();
    historyNotes = await response.json();
    status.replaceChildren();
    renderHistory();
  } catch {
    status.textContent = "暂时无法加载完整版本记录。";
    append(status, "button", "重试").onclick = loadHistory;
  } finally {
    fetchingHistory = false;
  }
}

let loading = false;
async function loadCatalog() {
  if (loading) return;
  loading = true;
  const releases = $("#releases");
  const plugins = $("#plugins");
  const download = $("#latest");
  $("#download-status").replaceChildren();
  if (!historyNotes) releases.textContent = "正在获取版本…";
  plugins.textContent = "正在获取扩展…";
  try {
    const data = await request("catalog");
    plugins.replaceChildren();
    packages = data.releases;
    renderHistory();
    for (const entry of data.plugins) renderPackage(plugins, entry);
    if (!plugins.childElementCount) plugins.textContent = "暂时没有已发布的扩展。";
    const url = downloadUrl(data.latest?.url);
    $("#stable").hidden = !url;
    if (url) {
      $("#stable h2").textContent = "Vector 2D v" + data.latest.version;
      $("#stable a").href = url;
    }
    download.href = url || "#versions";
    $("#latest span").textContent = url ? "下载 Windows 版" : "查看下载";
    $("#current").textContent = url ? " · v" + data.latest.version.replace(/^v/i, "") : "";
  } catch {
    loading = false;
    packages = null;
    $("#stable").hidden = true;
    download.href = "#versions";
    $("#latest span").textContent = "查看下载";
    $("#current").textContent = "";
    renderHistory();
    if (!historyNotes) releases.replaceChildren();
    for (const container of [$("#download-status"), plugins]) {
      container.replaceChildren();
      append(container, "p", "暂时无法获取列表，请检查网络后重试。").className = "error";
      const retry = append(container, "button", "重新加载");
      retry.className = "button secondary";
      retry.onclick = loadCatalog;
    }
  } finally {
    loading = false;
  }
}

let submissionId;
async function sendFeedback(values) {
  if (!values.title || !values.text) throw new Error("请填写标题和详细描述。");
  submissionId ??= crypto.randomUUID().replaceAll("-", "");
  const result = await request("feedback", {
    ...values, type: Number(values.type), source: "官网", version: "", requestId: submissionId,
  });
  submissionId = undefined;
  $("#receipt").textContent = result.receipt;
  $("#track input").value = result.receipt;
  $("#track [role=status]").replaceChildren();
  $("#feedback").reset();
  showPage();
}

async function checkFeedback(values, status) {
  const record = await request("track", {receipt: values.receipt.toLowerCase()});
  const names = ["", "待处理", "处理中", "已解决"];
  append(status, "h2", "反馈 #" + record.id + " · " + names[record.status]);
  append(status, "p", record.reply || "管理员暂未回复。");
}

for (const form of document.forms) {
  const status = form.querySelector("[role=status]");
  form.addEventListener("submit", async (event) => {
    event.preventDefault();
    const button = form.querySelector("button");
    if (button.disabled) return;
    button.disabled = true;
    const label = button.textContent;
    button.textContent = "请求中…";
    status.replaceChildren();
    const data = {};
    for (const [key, value] of new FormData(form)) data[key] = value.trim();
    try {
      if (form.id === "feedback") await sendFeedback(data);
      else await checkFeedback(data, status);
    } catch (error) {
      const message = error.name === "Error" ? error.message : "暂时无法连接，请稍后重试。";
      append(status, "div", message).className = "error";
    } finally {
      button.disabled = false;
      button.textContent = label;
    }
  });
}

$("#copy").onclick = async () => {
  try {
    await navigator.clipboard.writeText($("#receipt").textContent);
    $("#copy").textContent = "已复制";
  } catch {
    $("#copy").textContent = "请手动复制上方查询码";
  }
};
$("#again").onclick = () => {
  $("#receipt").textContent = "";
  $("#copy").textContent = "复制查询码";
  showPage();
};

const screenshot = $("#screenshot");
const previewDescriptions = {
  demo: screenshot.alt,
  workspace: "基础绘制工作区中的矩形、圆形和三角形",
  "onion-skin": "开启洋葱皮后，上一帧的图形以半透明轮廓显示",
};
for (const button of document.querySelectorAll("[data-view]")) {
  button.onclick = () => {
    const view = button.dataset.view;
    screenshot.src = "/site-assets/" + view + ".png";
    screenshot.alt = previewDescriptions[view];
    for (const tab of document.querySelectorAll("[data-view]")) {
      tab.setAttribute("aria-pressed", String(tab === button));
    }
  };
}

window.addEventListener("hashchange", showPage);
window.addEventListener("pageshow", (event) => {
  if (event.persisted) loadCatalog();
});
showPage();
loadCatalog();
