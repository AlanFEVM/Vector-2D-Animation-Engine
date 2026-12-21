import { api, sessionToken } from "./api.js";
import { startSession } from "./session.js";
import { startVersionCheck, checkForUpdate } from "./update.js";
import { $, refreshIcons } from "./ui.js";
import { startCatalog, clearCatalog, checkCatalogConflict } from "./catalog.js";
import { startFeedback, clearFeedback, setFeedback } from "./feedback.js";
import { showWorkspace } from "./workspace.js";

let state;
let route;
let syncId = 0;
let loading = false;
let saving = false;
const links = [...document.querySelectorAll("#navigation a")];
const workspace = $("#workspace");

function notice(message) {
  $("#sync").hidden = !message;
  $("#sync span").textContent = message;
}

function navigate() {
  if ($("#shell").hidden || !state) return;
  const active = links.find((a) => a.hash === location.hash) || links[0];
  links.forEach((a) => a.classList.toggle("active", a === active));
  route = active.hash.slice(1);
  const title = active.textContent.trim();
  document.title = title + " · Vector 2D";
  $("#feedback").hidden = route !== "feedback";
  workspace.hidden = route === "feedback";
  if (route === "feedback") workspace.replaceChildren();
  else showWorkspace(workspace, route, title, state);
  window.scrollTo(0, 0);
}

function changed(previous, next) {
  return JSON.stringify(previous) !== JSON.stringify(next);
}

function acceptState(next) {
  const prior = state;
  state = next;
  $("#username").textContent = state.username;
  if (
    !prior ||
    changed(prior.feedback, state.feedback) ||
    changed(prior.admins, state.admins)
  )
    setFeedback(state);
  checkCatalogConflict(state);
  if (!prior || !route) {
    navigate();
    return;
  }
  if (
    (route === "overview" && changed(prior, state)) ||
    (["plugins", "releases"].includes(route) &&
      changed(prior[route], state[route]))
  ) {
    const title = $("#workspace h1").textContent;
    const search = $("#workspace input[type=search]");
    const term = search?.value;
    const focused = search === document.activeElement;
    showWorkspace(workspace, route, title, state);
    const replacement = $("#workspace input[type=search]");
    if (replacement && term) {
      replacement.value = term;
      replacement.dispatchEvent(new Event("input"));
    }
    if (focused && replacement) replacement.focus();
  }
}

async function synchronize() {
  if ($("#update").open || $("#shell").hidden || !sessionToken() || loading || saving) return;
  const id = ++syncId;
  loading = true;
  try {
    const next = await api("state", { cursor: state?.cursor });
    if (id !== syncId) return;
    if (!next.unchanged) acceptState(next);
    notice("");
  } catch (error) {
    if (id === syncId) notice(error.message);
  } finally {
    if (id === syncId) loading = false;
  }
}

async function save(action, body, dialog) {
  if (saving) return;
  // Discard any poll started before this edit so it cannot roll the UI back.
  const id = ++syncId;
  loading = false;
  saving = true;
  const panel = dialog?.querySelector('[role="alert"]');
  if (panel) panel.textContent = "";
  const buttons =
    dialog?.querySelectorAll("button,input,textarea,select") || [];
  const enabled = Array.from(buttons).filter((field) => !field.disabled);
  enabled.forEach((field) => (field.disabled = true));
  let failure;
  try {
    await api(action, body);
    if (id === syncId) dialog?.close();
  } catch (error) {
    failure = error;
  } finally {
    enabled.forEach((field) => (field.disabled = false));
    if (id === syncId) saving = false;
  }
  if (id !== syncId) return;
  if (!failure || failure.status === 409) await synchronize();
  if (failure && sessionToken()) {
    if (dialog?.open) {
      if (!panel.children.length) panel.textContent = failure.message;
    } else notice(failure.message);
  }
}

for (const dialog of [$("#ticket"), $("#catalog-editor")]) {
  dialog.querySelector("[data-close]").onclick = () => dialog.close();
  dialog.oncancel = (e) => {
    if (saving) e.preventDefault();
  };
}
window.addEventListener("session-ended", () => {
  ++syncId;
  state = undefined;
  route = undefined;
  loading = saving = false;
  $("#username").textContent = "";
  workspace.hidden = false;
  $("#feedback").hidden = true;
  workspace.replaceChildren();
  notice("");
  clearCatalog();
  clearFeedback();
});
window.addEventListener("session-ready", () => {
  if (!state) workspace.textContent = "正在同步…";
  synchronize();
});
window.addEventListener("hashchange", () => {
  if (saving && route) {
    history.replaceState(null, "", "#" + route);
    return;
  }
  $("#ticket").close();
  $("#catalog-editor").close();
  navigate();
});
function refreshVisible() {
  if (document.hidden) return;
  if ($("#update").open || $("#shell").hidden || loading || saving) checkForUpdate();
  else synchronize();
}
document.addEventListener("visibilitychange", refreshVisible);
window.addEventListener("focus", refreshVisible);
$("#refresh").onclick = synchronize;
setInterval(refreshVisible, 30000);
startFeedback(save);
startCatalog(save);
refreshIcons();
window.addEventListener("version-ready", startSession, { once: true });
startVersionCheck();
