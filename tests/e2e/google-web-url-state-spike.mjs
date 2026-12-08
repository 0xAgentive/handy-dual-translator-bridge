import { spawn } from "node:child_process";
import crypto from "node:crypto";
import { mkdtemp, rm } from "node:fs/promises";
import { tmpdir } from "node:os";
import path from "node:path";
import {
  buildGoogleTranslateUrlState,
} from "../../src/extension/providers/google-translate-web/url_state_transport.js";

const browserPath = process.argv[2] || "C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe";
const remotePort = Number(process.argv[3] || 9335);
const headed = process.argv.includes("--headed");
const variantArg = readArg("--variant") || "query";
const variants = variantArg === "both" ? ["fragment", "query"] : [variantArg];
const userDataDir = await mkdtemp(path.join(tmpdir(), "hdt-google-web-spike-"));
let nextCommandId = 1000;

const args = [
  "--disable-gpu",
  "--no-first-run",
  "--disable-default-apps",
  "--lang=en-US",
  `--remote-debugging-port=${remotePort}`,
  `--user-data-dir=${userDataDir}`,
  "about:blank",
];
if (!headed) {
  args.unshift("--headless=new");
}

const browser = spawn(browserPath, args, { stdio: ["ignore", "ignore", "pipe"] });
let stderr = "";
browser.stderr.on("data", chunk => {
  stderr += chunk.toString("utf8");
});

try {
  await waitForJson(`http://127.0.0.1:${remotePort}/json/version`, 15000);
  const targets = await waitForJson(`http://127.0.0.1:${remotePort}/json/list`, 15000);
  const page = targets.find(target => target.type === "page" && target.webSocketDebuggerUrl);
  if (!page) {
    throw new Error("No Edge page target was exposed by DevTools.");
  }
  const ws = new WebSocket(page.webSocketDebuggerUrl);
  await onceOpen(ws);
  await cdpCommand(ws, "Page.enable");
  await cdpCommand(ws, "Runtime.enable");

  const browserVersion = await cdpEvaluate(ws, "navigator.userAgent");
  const cases = makeCases();
  const results = [];
  for (const variant of variants) {
    for (const testCase of cases) {
      const nonce = `${testCase.id}-${Date.now()}-${Math.random().toString(16).slice(2)}`;
      const route = buildGoogleTranslateUrlState({
        variant,
        sourceLanguage: "ru",
        targetLanguage: "en",
        sourceText: testCase.source,
        nonce,
      });
      const before = Date.now();
      await cdpCommand(ws, "Page.navigate", { url: route.url });
      await waitForPageLoad(ws, 20000);
      const observed = await waitForTranslateState(ws, route.source, testCase.marker, 30000);
      results.push({
        case_id: testCase.id,
        variant,
        route_id: route.route_id,
        terminal_status: observed.ok ? "completed" : "failed",
        error_code: observed.error_code,
        source_hash: sha256(route.source),
        source_readback_hash: observed.source ? sha256(observed.source) : null,
        adapter_result_hash: observed.adapterResult ? sha256(observed.adapterResult) : null,
        witness_result_hash: observed.witnessResult ? sha256(observed.witnessResult) : null,
        marker_present: observed.markerPresent,
        source_readback_equal: observed.source === route.source,
        result_hash_equal: Boolean(observed.adapterResult && observed.adapterResult === observed.witnessResult),
        duration_ms: Date.now() - before,
        encoded_url_chars: route.encoded_url_length,
      });
    }
  }

  console.log(JSON.stringify({
    candidate: "0.3.0-rc.1",
    harness: "cdp-isolated-profile-url-state-spike",
    production_transport: false,
    browser_path: browserPath,
    browser_user_agent: browserVersion,
    variants,
    pass_count: results.filter(result => result.terminal_status === "completed" && result.source_readback_equal && result.result_hash_equal && result.marker_present !== false).length,
    total_count: results.length,
    results,
  }, null, 2));
  ws.close();
} finally {
  browser.kill();
  await onceExit(browser);
  await rm(userDataDir, { recursive: true, force: true, maxRetries: 5, retryDelay: 250 });
  if (stderr.trim() && process.env.HDT_SHOW_BROWSER_STDERR === "1") {
    console.error(stderr);
  }
}

function makeCases() {
  const repeated = `Повторите эту фразу без изменений https://hdt-marker.invalid/repeat`;
  return [
    {
      id: "short-marker",
      source: "Проверьте маршрут перевода https://hdt-marker.invalid/short",
      marker: "https://hdt-marker.invalid/short",
    },
    {
      id: "different-marker",
      source: "Сегодня нужно отправить короткий отчёт https://hdt-marker.invalid/different",
      marker: "https://hdt-marker.invalid/different",
    },
    {
      id: "repeat-identical",
      source: repeated,
      marker: "https://hdt-marker.invalid/repeat",
    },
    {
      id: "multiline",
      source: "Первый пункт\nВторой пункт\nhttps://hdt-marker.invalid/multiline",
      marker: "https://hdt-marker.invalid/multiline",
    },
    {
      id: "url-email-number",
      source: "Напишите qa@example.test, сумма 1234,50 и путь C:\\Temp\\demo.txt https://hdt-marker.invalid/mixed",
      marker: "https://hdt-marker.invalid/mixed",
    },
  ];
}

async function waitForTranslateState(ws, expectedSource, marker, timeoutMs) {
  const started = Date.now();
  let last = null;
  while (Date.now() - started < timeoutMs) {
    last = await cdpEvaluate(ws, `(${snapshotTranslateState.toString()})(${JSON.stringify(expectedSource)}, ${JSON.stringify(marker)})`);
    if (last.manualGate) {
      return { ok: false, error_code: "GOOGLE_TRANSLATE_WEB_MANUAL_GATE", ...last };
    }
    if (last.source === expectedSource && last.adapterResult && last.adapterResult === last.witnessResult) {
      return { ok: true, error_code: null, ...last };
    }
    await sleep(500);
  }
  return { ok: false, error_code: "TRANSLATION_TIMEOUT", ...(last || {}) };
}

function snapshotTranslateState(expectedSource, marker) {
  const zeroWidth = /[\u200B-\u200D\uFEFF]/g;
  const normalize = value => String(value || "").replace(/\r\n?/g, "\n").replace(zeroWidth, "").trim();
  const visible = node => {
    if (!node || node.getAttribute?.("aria-hidden") === "true" || node.disabled) return false;
    const style = getComputedStyle(node);
    if (style.visibility === "hidden" || style.display === "none") return false;
    const rects = node.getClientRects?.();
    return !rects || rects.length === 0 || Array.from(rects).some(rect => rect.width > 0 && rect.height > 0);
  };
  const firstVisible = selectors => {
    for (const selector of selectors) {
      const node = Array.from(document.querySelectorAll(selector)).find(visible);
      if (node) return { node, selector };
    }
    return { node: null, selector: null };
  };
  const sourceNode = firstVisible([
    "textarea[aria-label][autocomplete='off']",
    "textarea[aria-label]",
    "textarea",
    "[contenteditable='true'][role='textbox']",
    "[contenteditable='true']",
  ]).node;
  const source = normalize(sourceNode ? ("value" in sourceNode ? sourceNode.value : sourceNode.textContent) : "");
  const adapter = firstVisible([
    "[data-primary-translation]",
    "[data-result-index='0'] span[jsname='W297wb']",
    "span[jsname='W297wb']",
    "span.ryNqvb",
  ]);
  const witness = firstVisible([
    "[data-result-index='0'] span[jsname='W297wb']",
    "[data-primary-translation]",
    "span[jsname='W297wb']",
    "span.ryNqvb",
  ]);
  const adapterResult = normalize(adapter.node?.innerText || adapter.node?.textContent || "");
  const witnessResult = normalize(witness.node?.innerText || witness.node?.textContent || "");
  const body = normalize(document.body?.innerText || "");
  const manualGate = /captcha|unusual traffic|before you continue|verify you are|consent|подтвердите|необычный трафик|прежде чем продолжить|капча/i.test(body);
  return {
    origin: location.origin,
    source,
    sourceEqual: source === expectedSource,
    adapterResult,
    witnessResult,
    adapterSelector: adapter.selector,
    witnessSelector: witness.selector,
    markerPresent: marker ? adapterResult.includes(marker) && witnessResult.includes(marker) : null,
    manualGate,
    urlHasSourceState: /(?:[?#&]|%23)(text=|hdt_req=)/i.test(location.href),
  };
}

async function waitForPageLoad(ws, timeoutMs) {
  const started = Date.now();
  while (Date.now() - started < timeoutMs) {
    const state = await cdpEvaluate(ws, "document.readyState");
    if (state === "complete" || state === "interactive") {
      return;
    }
    await sleep(250);
  }
  throw new Error("Timed out waiting for page load.");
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
    await sleep(200);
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

function sha256(value) {
  return crypto.createHash("sha256").update(String(value || ""), "utf8").digest("hex");
}

function readArg(name) {
  const prefix = `${name}=`;
  return process.argv.find(value => value.startsWith(prefix))?.slice(prefix.length) || null;
}

function sleep(ms) {
  return new Promise(resolve => setTimeout(resolve, ms));
}
