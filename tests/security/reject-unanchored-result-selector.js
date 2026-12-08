export function badResultSelector(document) {
  return document.querySelector("div[lang='en']")?.innerText || "";
}
