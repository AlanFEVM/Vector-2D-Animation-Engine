import { isTauri } from "@tauri-apps/api/core";

const cloud = import.meta.env.VITE_API_ORIGIN;
export const origin =
  cloud ||
  (isTauri()
    ? "https://vector2d-animation.pages.dev"
    : location.origin);

export async function derivePassword(username, password) {
  const encoder = new TextEncoder();
  const key = await crypto.subtle.importKey(
    "raw",
    encoder.encode(password),
    "PBKDF2",
    false,
    ["deriveBits"],
  );
  const bits = await crypto.subtle.deriveBits(
    {
      name: "PBKDF2",
      hash: "SHA-256",
      iterations: 600000,
      salt: encoder.encode("vector2d-admin-v1:" + username.toLowerCase()),
    },
    key,
    256,
  );
  return Array.from(new Uint8Array(bits), (byte) =>
    byte.toString(16).padStart(2, "0"),
  ).join("");
}

export function sessionToken() {
  return sessionStorage.getItem("v2d-token");
}

export async function api(action, body = {}) {
  const token = sessionToken();
  const headers = { "Content-Type": "application/json" };
  if (action !== "login") {
    if (!token) throw new Error("请重新登录");
    headers.Authorization = "Bearer " + token;
  }
  let response;
  let result;
  try {
    response = await fetch(origin + "/api/admin/" + action, {
      method: "POST",
      headers,
      body: JSON.stringify({ ...body, adminVersion: __ADMIN_VERSION__ }),
      redirect: "error",
      cache: "no-store",
      keepalive: action === "logout",
      signal: AbortSignal.timeout(25000),
    });
    result = await response.json();
  } catch {
    const error = new Error("无法确认服务器响应，请检查网络并重新同步。");
    error.name = "NetworkError";
    throw error;
  }
  if (action !== "logout" && token !== sessionToken())
    throw new Error("登录状态已变更");
  if (!response.ok) {
    if (response.status === 412 && result.adminVersion) {
      window.dispatchEvent(new CustomEvent("update-required", { detail: result.adminVersion }));
    }
    if (response.status === 401 && action !== "login" && action !== "logout") {
      window.dispatchEvent(new Event("session-expired"));
    }
    const error = new Error(result.error || "请求失败，请稍后重试");
    error.status = response.status;
    throw error;
  }
  return result;
}
