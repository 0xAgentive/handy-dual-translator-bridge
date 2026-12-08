export async function forbiddenCookieAccess() {
  const cookies = await chrome.cookies.getAll({ domain: "translate.google.com" });
  const session = document.cookie;
  sessionStorage.setItem("copied-session", session);
  return cookies.length;
}
