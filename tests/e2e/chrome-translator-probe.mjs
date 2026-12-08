import { mkdtemp, rm } from "node:fs/promises";
import { tmpdir } from "node:os";
import path from "node:path";
import { spawn } from "node:child_process";
import http from "node:http";

const chromePath = process.argv[2] || "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe";
const remotePort = Number(process.argv[3] || 9322);
const headed = process.argv.includes("--headed");
const initialize = process.argv.includes("--initialize");
let nextCommandId = 1000;
const userDataDir = await mkdtemp(path.join(tmpdir(), "hlctb-chrome-probe-"));
const pageServer = http.createServer((_request, response) => {
  response.writeHead(200, { "content-type": "text/html; charset=utf-8" });
  response.end(`<!doctype html>
    <meta charset="utf-8">
    <title>Translator probe</title>
    <button id="run" style="width:200px;height:80px">Run</button>
    <script>
      window.__probeResult = null;
      document.getElementById("run").addEventListener("click", async () => {
        const out = { translatorPresent: "Translator" in self, availability: null, translation: null, progress: [], error: null };
        try {
          if (out.translatorPresent) {
            out.availability = await Translator.availability({ sourceLanguage: "ru", targetLanguage: "en" });
            const translator = await Translator.create({
              sourceLanguage: "ru",
              targetLanguage: "en",
              monitor(monitor) {
                monitor.addEventListener("downloadprogress", event => {
                  out.progress.push({ loaded: Number(event.loaded || 0), total: Number(event.total || 1) });
                });
              }
            });
            if (translator.ready) await translator.ready;
            out.translation = await translator.translate("Привет, мир.");
          }
        } catch (error) {
          out.error = String(error && error.message || error);
        }
        window.__probeResult = out;
      });
    </script>`);
});
await new Promise(resolve => pageServer.listen(0, "127.0.0.1", resolve));
const pagePort = pageServer.address().port;

const args = [
  "--disable-gpu",
  "--no-first-run",
  "--disable-default-apps",
  `--remote-debugging-port=${remotePort}`,
  `--user-data-dir=${userDataDir}`,
  `http://127.0.0.1:${pagePort}/probe`,
];
if (!headed) {
  args.unshift("--headless=new");
}

const chrome = spawn(chromePath, args, { stdio: ["ignore", "ignore", "pipe"] });

try {
  await waitForJson(`http://127.0.0.1:${remotePort}/json/version`, 10000);
  const targets = await waitForJson(`http://127.0.0.1:${remotePort}/json/list`, 10000);
  const page = targets.find(target => target.type === "page" && target.webSocketDebuggerUrl);
  if (!page) {
    throw new Error("No Chrome page target was exposed by DevTools.");
  }
  const ws = new WebSocket(page.webSocketDebuggerUrl);
  await onceOpen(ws);
  let result = await cdpEvaluate(ws, `
    (async () => {
      const out = { userAgent: navigator.userAgent, translatorPresent: "Translator" in self, availability: null, translation: null, error: null };
      try {
        if (out.translatorPresent) {
          out.availability = await Translator.availability({ sourceLanguage: "ru", targetLanguage: "en" });
          if (out.availability === "available") {
            const translator = await Translator.create({ sourceLanguage: "ru", targetLanguage: "en" });
            out.translation = await translator.translate("Привет, мир.");
          }
        }
      } catch (error) {
        out.error = String(error && error.message || error);
      }
      return out;
    })()
  `);
  if (initialize) {
    await clickRunButton(ws);
    const initialized = await waitForProbeResult(ws, 180000);
    result = { ...result, initialized };
  }
  console.log(JSON.stringify(result, null, 2));
  ws.close();
} finally {
  chrome.kill();
  await onceExit(chrome);
  await new Promise(resolve => pageServer.close(resolve));
  await rm(userDataDir, { recursive: true, force: true, maxRetries: 5, retryDelay: 250 });
}

async function waitForJson(url, timeoutMs) {
  const started = Date.now();
  let lastError;
  while (Date.now() - started < timeoutMs) {
    try {
      const response = await fetch(url);
      if (response.ok) {
        return await response.json();
      }
    } catch (error) {
      lastError = error;
    }
    await new Promise(resolve => setTimeout(resolve, 200));
  }
  throw lastError || new Error(`Timed out waiting for ${url}`);
}

function onceOpen(ws) {
  return new Promise((resolve, reject) => {
    ws.addEventListener("open", resolve, { once: true });
    ws.addEventListener("error", reject, { once: true });
  });
}

function onceExit(child) {
  return new Promise(resolve => {
    if (child.exitCode !== null || child.killed) {
      setTimeout(resolve, 250);
      return;
    }
    child.once("exit", resolve);
  });
}

function cdpEvaluate(ws, expression) {
  let nextId = 1;
  const id = nextId++;
  return new Promise((resolve, reject) => {
    const onMessage = event => {
      const message = JSON.parse(event.data);
      if (message.id !== id) {
        return;
      }
      ws.removeEventListener("message", onMessage);
      if (message.error) {
        reject(new Error(message.error.message));
        return;
      }
      resolve(message.result.result.value);
    };
    ws.addEventListener("message", onMessage);
    ws.send(JSON.stringify({
      id,
      method: "Runtime.evaluate",
      params: {
        expression,
        awaitPromise: true,
        returnByValue: true,
      },
    }));
  });
}

async function clickRunButton(ws) {
  const rect = await cdpEvaluate(ws, `
    (() => {
      const r = document.getElementById("run").getBoundingClientRect();
      return { x: r.left + r.width / 2, y: r.top + r.height / 2 };
    })()
  `);
  await cdpCommand(ws, "Input.dispatchMouseEvent", { type: "mouseMoved", x: rect.x, y: rect.y, button: "none" });
  await cdpCommand(ws, "Input.dispatchMouseEvent", { type: "mousePressed", x: rect.x, y: rect.y, button: "left", clickCount: 1 });
  await cdpCommand(ws, "Input.dispatchMouseEvent", { type: "mouseReleased", x: rect.x, y: rect.y, button: "left", clickCount: 1 });
}

async function waitForProbeResult(ws, timeoutMs) {
  const started = Date.now();
  while (Date.now() - started < timeoutMs) {
    const result = await cdpEvaluate(ws, "window.__probeResult");
    if (result) {
      return result;
    }
    await new Promise(resolve => setTimeout(resolve, 500));
  }
  throw new Error("Timed out waiting for Translator initialization probe.");
}

function cdpCommand(ws, method, params = {}) {
  const id = nextCommandId++;
  return new Promise((resolve, reject) => {
    const onMessage = event => {
      const message = JSON.parse(event.data);
      if (message.id !== id) {
        return;
      }
      ws.removeEventListener("message", onMessage);
      if (message.error) {
        reject(new Error(message.error.message));
        return;
      }
      resolve(message.result);
    };
    ws.addEventListener("message", onMessage);
    ws.send(JSON.stringify({ id, method, params }));
  });
}
