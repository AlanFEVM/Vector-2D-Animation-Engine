import { isTauri } from "@tauri-apps/api/core";
import { origin } from "./api.js";

const dialog = document.querySelector("#update");
const title = dialog.querySelector("h2");
const message = dialog.querySelector("p");
const action = dialog.querySelector("button");
let required = false;
let checking = false;

function requireUpdate(version) {
  if (required) return;
  required = true;
  title.textContent = "需要更新管理后台";
  const versions = `当前 v${__ADMIN_VERSION__}，服务器要求 v${version}。\n`;
  message.textContent = versions + (isTauri()
    ? "请退出后台，拉取最新代码并重新构建。更新完成后才能继续使用。"
    : "请刷新页面加载新版后台，再继续使用。");

  // Keep the editor text available for manual merging, never the login form.
  const editor = document.querySelector("dialog[open]:not(#update)");
  if (editor) {
    const text = [...editor.querySelectorAll("textarea, input:not([type=password]), select")]
      .filter(field => field.getClientRects().length && field.value)
      .map(field => field.value)
      .join("\n\n");
    dialog.querySelector("textarea").value = text;
    dialog.querySelector("details").hidden = !text;
  }
  if (!dialog.open) dialog.showModal();
  action.hidden = false;
  if (isTauri()) {
    action.textContent = "复制给 Codex 的更新指令";
    action.onclick = async () => {
      const instruction = `请按 AGENTS.md 更新桌面管理后台到线上要求的 v${version}，保留本机修改，拉取、重新构建并验证。`;
      try {
        await navigator.clipboard.writeText(instruction);
        action.textContent = "已复制更新指令";
      } catch {
        message.textContent = versions + instruction;
      }
    };
  } else {
    action.textContent = "刷新并更新";
    action.onclick = () => location.reload();
  }
}

export async function checkForUpdate() {
  if (required || checking || document.hidden) return;
  checking = true;
  try {
    const response = await fetch(origin + "/api/admin/version", {
      cache: "no-store",
      redirect: "error",
      signal: AbortSignal.timeout(10000),
    });
    if (!response.ok) throw new Error();
    const { adminVersion } = await response.json();
    if (typeof adminVersion !== "string" || !adminVersion) throw new Error();
    if (adminVersion !== __ADMIN_VERSION__) requireUpdate(adminVersion);
    if (!required && dialog.open) {
      dialog.close();
      window.dispatchEvent(new Event("version-ready"));
    }
  } catch {
    if (required || !dialog.open) return;
    title.textContent = "暂时无法确认后台版本";
    message.textContent = "请检查网络连接，完成版本检查后再登录。";
    action.hidden = false;
  } finally {
    checking = false;
  }
}

export function startVersionCheck() {
  dialog.oncancel = event => event.preventDefault();
  action.onclick = checkForUpdate;
  window.addEventListener("update-required", event => requireUpdate(event.detail));
  dialog.showModal();
  checkForUpdate();
}
