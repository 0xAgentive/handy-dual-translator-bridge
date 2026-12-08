import { chromium } from "playwright";

export async function forbiddenWebDriverTransport() {
  const browser = await chromium.launch();
  const page = await browser.newPage();
  await page.goto("https://translate.google.com/");
  return page.textContent("body");
}
