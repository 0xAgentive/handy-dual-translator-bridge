import { spawn } from "node:child_process";
import crypto from "node:crypto";
import { mkdtemp, rm } from "node:fs/promises";
import { existsSync } from "node:fs";
import { tmpdir } from "node:os";
import path from "node:path";
import { buildGoogleTranslateUrlState } from "../../src/extension/providers/google-translate-web/url_state_transport.js";

const browserPath = process.argv[2] || "C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe";
const remotePort = Number(process.argv[3] || 9345);
const extensionDir = path.resolve(readArg("--extension-dir") || (existsSync("dist/publish/extension") ? "dist/publish/extension" : "src/extension"));
const extensionId = "onmgjhfgdnlociaogdkfmgmcmfnbjgeh";
const headed = process.argv.includes("--headed");
const activeTabs = process.argv.includes("--active-tabs");
const userDataDir = await mkdtemp(path.join(tmpdir(), "hdt-google-web-extension-spike-"));
let nextCommandId = 1000;

const args = [
  "--disable-gpu",
  "--no-first-run",
  "--disable-default-apps",
  "--lang=en-US",
  `--remote-debugging-port=${remotePort}`,
  `--user-data-dir=${userDataDir}`,
  `--disable-extensions-except=${extensionDir}`,
  `--load-extension=${extensionDir}`,
  "about:blank",
];
if (!headed) {
  args.unshift("--headless=new");
}

const browser = spawn(browserPath, args, { stdio: ["ignore", "ignore", "pipe"] });

try {
  await waitForJson(`http://127.0.0.1:${remotePort}/json/version`, 15000);
  const workerTarget = await waitForExtensionWorker(remotePort, extensionId, 15000);
  const ws = new WebSocket(workerTarget.webSocketDebuggerUrl);
  await onceOpen(ws);
  await cdpCommand(ws, "Runtime.enable");
  const browserVersion = await cdpEvaluate(ws, "navigator.userAgent");
  await waitForWorkerTabsApi(ws, 10000);

  const results = [];
  for (const testCase of makeCases()) {
    const nonce = `${testCase.id}-${Date.now()}-${Math.random().toString(16).slice(2)}`;
    const route = buildGoogleTranslateUrlState({
      variant: "query",
      sourceLanguage: "ru",
      targetLanguage: "en",
      sourceText: testCase.source,
      nonce,
    });
    const started = Date.now();
    const observed = await runExtensionCase(ws, {
      id: testCase.id,
      marker: testCase.marker,
      url: route.url,
      source: route.source,
      encodedUrlChars: route.encoded_url_length,
      nonce,
      deadlineUtc: new Date(Date.now() + 30000).toISOString(),
      activeTabs,
    });
    results.push({
      case_id: testCase.id,
      route_id: route.route_id,
      terminal_status: observed.ok ? "completed" : "failed",
      error_code: observed.error_code,
      phase: observed.phase || null,
      accepted_source_chars: observed.accepted_source_chars ?? null,
      self_test: observed.self_test || null,
      dom_profile: observed.dom_profile || null,
      source_hash: sha256(route.source),
      source_readback_hash: observed.source_readback_hash || null,
      adapter_result_hash: observed.adapter_result_hash || null,
      witness_result_hash: observed.witness_hash || null,
      marker_present: observed.marker_present,
      source_readback_equal: Boolean(observed.source_hash && observed.source_hash === observed.source_readback_hash),
      result_hash_equal: Boolean(observed.adapter_result_hash && observed.adapter_result_hash === observed.witness_hash),
      duration_ms: Date.now() - started,
      encoded_url_chars: route.encoded_url_length,
      url_sanitization: observed.url_sanitization || null,
      current_url_contains_source_state: observed.current_url_contains_source_state ?? null,
    });
  }

  console.log(JSON.stringify({
    candidate: "0.3.0-rc.1",
    harness: "extension-owned-tab-url-state-spike",
    production_transport: true,
    browser_path: browserPath,
    browser_user_agent: browserVersion,
    extension_dir: extensionDir,
    extension_id: extensionId,
    active_tabs: activeTabs,
    pass_count: results.filter(result =>
      result.terminal_status === "completed" &&
      result.source_readback_equal &&
      result.result_hash_equal &&
      result.marker_present === true).length,
    total_count: results.length,
    results,
  }, null, 2));
  ws.close();
} finally {
  browser.kill();
  await onceExit(browser);
  await rm(userDataDir, { recursive: true, force: true, maxRetries: 5, retryDelay: 250 });
}

async function runExtensionCase(ws, testCase) {
  return cdpEvaluate(ws, `(${extensionCaseScript.toString()})(${JSON.stringify(testCase)})`);
}

async function extensionCaseScript(testCase) {
  const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
  const callChrome = (namespace, method, ...args) => new Promise((resolve, reject) => {
    try {
      chrome[namespace][method](...args, result => {
        const error = chrome.runtime.lastError;
        if (error) reject(new Error(error.message));
        else resolve(result);
      });
    } catch (error) {
      reject(error);
    }
  });
  const waitForComplete = async tabId => {
    const started = Date.now();
    while (Date.now() - started < 20000) {
      const tab = await callChrome("tabs", "get", tabId);
      if (!tab.status || tab.status === "complete") return tab;
      await wait(250);
    }
    throw new Error("tab load timeout");
  };
  const waitForPing = async tabId => {
    const started = Date.now();
    while (Date.now() - started < 10000) {
      try {
        const pong = await callChrome("tabs", "sendMessage", tabId, {
          target: "google-translate-web",
          command: "ping",
        });
        if (pong?.ok) return;
      } catch {}
      await wait(250);
    }
    throw new Error("content script ping timeout");
  };
  let tab = null;
  try {
    if (!globalThis.chrome?.tabs?.create || !globalThis.chrome?.tabs?.sendMessage) {
      throw new Error("chrome.tabs unavailable in extension worker");
    }
    tab = await callChrome("tabs", "create", { url: "about:blank", active: Boolean(testCase.activeTabs) });
    await callChrome("tabs", "update", tab.id, { url: testCase.url, active: Boolean(testCase.activeTabs) });
    await waitForComplete(tab.id);
    await waitForPing(tab.id);
    const translated = await callChrome("tabs", "sendMessage", tab.id, {
      target: "google-translate-web",
      command: "translate_url_state",
      request_id: testCase.id,
      generation_id: testCase.nonce,
      transport_route: "url_query",
      transport_version: "e2e-extension-spike",
      source_language: "ru",
      target_language: "en",
      source_text: testCase.source,
      deadline_utc: testCase.deadlineUtc,
      stabilization_ms: 650,
      encoded_url_chars: testCase.encodedUrlChars,
    });
    if (!translated?.ok) {
      return {
        ok: false,
        error_code: translated?.error_code || "INTERNAL_ERROR",
        phase: translated?.phase || null,
        accepted_source_chars: translated?.accepted_source_chars ?? null,
        self_test: translated?.self_test || null,
        dom_profile: translated?.dom_profile || null,
      };
    }
    const witness = await callChrome("tabs", "sendMessage", tab.id, {
      target: "google-translate-web",
      command: "witness_read",
    });
    const currentTab = await callChrome("tabs", "get", tab.id);
    return {
      ok: true,
      error_code: null,
      source_hash: translated.provenance?.source_hash || null,
      source_readback_hash: translated.provenance?.source_readback_hash || null,
      adapter_result_hash: translated.provenance?.adapter_result_hash || null,
      witness_hash: witness?.witness_hash || null,
      marker_present: Boolean(testCase.marker && translated.translated_text?.includes(testCase.marker) && witness?.witness_text?.includes(testCase.marker)),
      url_sanitization: translated.provenance?.url_sanitization || null,
      current_url_contains_source_state: /(?:[?#&]|%23)(text=|hdt_req=)/i.test(currentTab.url || ""),
    };
  } catch (error) {
    return {
      ok: false,
      error_code: error.message || "INTERNAL_ERROR",
      phase: null,
    };
  } finally {
    if (tab?.id) {
      try {
        await callChrome("tabs", "remove", tab.id);
      } catch {}
    }
  }
}

function makeCases() {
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
      source: "Повторите эту фразу без изменений https://hdt-marker.invalid/repeat",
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

async function waitForExtensionWorker(port, extensionId, timeoutMs) {
  const started = Date.now();
  while (Date.now() - started < timeoutMs) {
    const targets = await waitForJson(`http://127.0.0.1:${port}/json/list`, 5000);
    const worker = targets.find(target =>
      target.type === "service_worker" &&
      target.url === `chrome-extension://${extensionId}/background.js` &&
      target.webSocketDebuggerUrl);
    if (worker) return worker;
    await sleep(250);
  }
  throw new Error("Timed out waiting for extension service worker.");
}

async function waitForWorkerTabsApi(ws, timeoutMs) {
  const started = Date.now();
  let lastError;
  while (Date.now() - started < timeoutMs) {
    try {
      const ready = await cdpEvaluate(ws, "Boolean(globalThis.chrome?.tabs?.create && globalThis.chrome?.tabs?.sendMessage)");
      if (ready) return;
    } catch (error) {
      lastError = error;
    }
    await sleep(250);
  }
  throw lastError || new Error("Timed out waiting for chrome.tabs in extension worker.");
}

async function waitForJson(url, timeoutMs) {
  const started = Date.now();
  let lastError;
  while (Date.now() - started < timeoutMs) {
    try {
      const response = await fetch(url);
      if (response.ok) return await response.json();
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
      if (message.id !== id) return;
      ws.removeEventListener("message", onMessage);
      if (message.error) reject(new Error(message.error.message));
      else resolve(message.result.result.value);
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
      if (message.id !== id) return;
      ws.removeEventListener("message", onMessage);
      if (message.error) reject(new Error(message.error.message));
      else resolve(message.result);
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
