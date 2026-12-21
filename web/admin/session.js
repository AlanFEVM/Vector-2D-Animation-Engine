import { api, derivePassword, sessionToken } from "./api.js";

const access = document.querySelector("#access");
const login = document.querySelector("#login");
const account = document.querySelector("#account");
const message = document.querySelector("#access-error");
const shell = document.querySelector("#shell");
const cancel = document.querySelector("#cancel-account");

function displayAccess(form, error = "") {
  shell.hidden = true;
  access.hidden = false;
  login.hidden = form !== login;
  account.hidden = form !== account;
  message.textContent = error;
  form.reset();
}

function clearSession(error) {
  sessionStorage.removeItem("v2d-token");
  sessionStorage.removeItem("v2d-username");
  sessionStorage.removeItem("v2d-first");
  window.dispatchEvent(new Event("session-ended"));
  displayAccess(login, error);
}

function showAccount() {
  displayAccess(account);
  account.elements.username.value = sessionStorage.getItem("v2d-username");
  const required = sessionStorage.getItem("v2d-first") === "1";
  document.querySelector("#first-login").hidden = !required;
  cancel.textContent = required ? "退出登录" : "取消";
}

function resume() {
  if (!sessionToken()) {
    displayAccess(login);
  } else if (sessionStorage.getItem("v2d-first") === "1") {
    showAccount();
  } else {
    access.hidden = true;
    shell.hidden = false;
    document.querySelector("#username").textContent =
      sessionStorage.getItem("v2d-username");
    window.dispatchEvent(new Event("session-ready"));
  }
}

async function submit(e) {
  e.preventDefault();
  const form = e.currentTarget;
  const changing = form === account;
  const fields = form.elements;
  const username = fields.username.value.trim();
  const previous = sessionStorage.getItem("v2d-username");
  const token = sessionToken();
  const submitButton = form.querySelector(".primary");
  if (changing && fields.confirm.value !== fields.newPassword.value) {
    message.textContent = "两次输入的新密码不一致";
    return;
  }
  if (changing && fields.password.value === fields.newPassword.value) {
    message.textContent = "新密码必须与当前密码不同";
    return;
  }
  submitButton.disabled = cancel.disabled = true;
  message.textContent = "";
  try {
    const newPassword = changing ? fields.newPassword.value : "";
    const password = await derivePassword(
      changing ? previous : username,
      fields.password.value,
    );
    const values = { username, password };
    if (changing)
      values.newPassword = await derivePassword(username, newPassword);
    if (token !== sessionToken()) return;
    const result = await api(changing ? "account" : "login", values);
    sessionStorage.setItem("v2d-token", result.token);
    sessionStorage.setItem("v2d-username", result.username);
    sessionStorage.setItem("v2d-first", result.mustChange ? "1" : "0");
    form.reset();
    resume();
  } catch (error) {
    if (token === sessionToken()) message.textContent = error.message;
  } finally {
    submitButton.disabled = cancel.disabled = false;
  }
}

async function logout() {
  const request = api("logout");
  clearSession("");
  try {
    await request;
  } catch {
    if (!sessionToken())
      message.textContent =
        "已退出本机。网络中断，无法确认服务器是否已注销会话。";
  }
}

export function startSession() {
  for (const form of [login, account]) {
    form.elements.username.pattern = "[A-Za-z0-9._\\-]{3,32}";
    form.elements.username.title = "3–32 位英文字母、数字、点、下划线或连字符";
    form.onsubmit = submit;
  }
  account.elements.newPassword.minLength = 12;
  account.elements.newPassword.maxLength = 128;
  account.elements.newPassword.placeholder = "12–128 个字符";
  document.querySelector("#settings").onclick = showAccount;
  document.querySelector("#logout").onclick = logout;
  cancel.onclick = () => {
    account.reset();
    if (sessionStorage.getItem("v2d-first") === "1") logout();
    else resume();
  };
  window.addEventListener("session-expired", () =>
    clearSession("登录已失效，请重新登录。"),
  );
  resume();
}
