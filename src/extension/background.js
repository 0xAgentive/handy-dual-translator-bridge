import {
  HOST_NAME,
  MODELS,
  PROVIDER_ID,
  PROTOCOL_VERSION,
  SOURCE_LANGUAGE,
  TARGET_LANGUAGE,
  createReconnectBackoff,
  createEnvelope,
  isLocalModel,
  toErrorEnvelope,
  validateEnvelope,
} from "./common.js";
import { createChromiumLocalProvider } from "./providers/chromium-local-provider.js";

const OFFSCREEN_DOCUMENT = "offscreen.html";
const CAPABILITY_TIMEOUT_MS = 2500;
const NATIVE_CONNECTION_STABLE_MS = 30000;
let nativePort = null;
let reconnectTimer = null;
let nativeStableTimer = null;
let creatingOffscreen = null;
let heartbeatTimer = null;
const reconnectBackoff = createReconnectBackoff();
const localProvider = createChromiumLocalProvider(chrome, ensureOffscreenDocument);

chrome.runtime.onInstalled.addListener(() => connectNative());
chrome.runtime.onStartup.addListener(() => connectNative());
connectNative();

function connectNative() {
  if (nativePort || reconnectTimer !== null) {
    return;
  }
  try {
    const port = chrome.runtime.connectNative(HOST_NAME);
    nativePort = port;
    port.onMessage.addListener(message => {
      handleNativeMessage(message).catch(error => {
      postNative(toErrorEnvelope(
        message?.payload?.request_id,
        error.code || "INTERNAL_ERROR",
        Boolean(error.retryable),
        Boolean(error.blocked)));
      });
    });
    port.onDisconnect.addListener(() => {
      if (nativePort !== port) {
        return;
      }
      stopNativeHeartbeat();
      stopNativeStabilityTimer();
      nativePort = null;
      void localProvider.cancelAll();
      scheduleNativeReconnect();
    });
    postNative(createEnvelope("hello", {
      extension_version: chrome.runtime.getManifest().version,
      protocol_version: PROTOCOL_VERSION,
      instance_id: chrome.runtime.id,
      supported_features: ["translator-api", "offscreen-document", "native-messaging", "cancel", "protocol-v2"],
    }));
    startNativeHeartbeat();
    startNativeStabilityTimer(port);
    void requestCapabilities();
  } catch (_error) {
    nativePort = null;
    stopNativeHeartbeat();
    stopNativeStabilityTimer();
    scheduleNativeReconnect();
  }
}

function scheduleNativeReconnect() {
  if (reconnectTimer !== null) {
    return;
  }
  const delayMs = reconnectBackoff.nextDelay();
  reconnectTimer = setTimeout(() => {
    reconnectTimer = null;
    connectNative();
  }, delayMs);
}

function startNativeStabilityTimer(port) {
  stopNativeStabilityTimer();
  nativeStableTimer = setTimeout(() => {
    nativeStableTimer = null;
    if (nativePort === port) {
      reconnectBackoff.reset();
    }
  }, NATIVE_CONNECTION_STABLE_MS);
}

function stopNativeStabilityTimer() {
  if (nativeStableTimer !== null) {
    clearTimeout(nativeStableTimer);
    nativeStableTimer = null;
  }
}

async function handleNativeMessage(message) {
  const envelope = validateEnvelope(message);
  const payload = envelope.payload;
  if (envelope.type === "translate") {
    if (payload.provider_id !== PROVIDER_ID || !isLocalModel(payload.model_id)) {
      throw Object.assign(new Error("Local extension received a non-local route."), { code: "PROVIDER_PROVENANCE_MISMATCH" });
    }
    const response = await localProvider.translate(payload);
    if (!response?.ok) {
      postNative(toErrorEnvelope(payload.request_id, response?.error_code || "INTERNAL_ERROR", Boolean(response?.retryable)));
      return;
    }
    postNative(createEnvelope("result", {
      request_id: payload.request_id,
      generation_id: response.generation_id,
      model_id: payload.model_id,
      provider_id: PROVIDER_ID,
      translated_text: response.translated_text,
      source_chars: Number(payload.source_text?.length || 0),
      result_chars: Number(response.translated_text?.length || 0),
      duration_ms: Number(response.duration_ms || 0),
      normalization_version: "1",
      transport_route: "chromium_translator_api",
    }));
  } else if (envelope.type === "cancel") {
    await localProvider.cancel(payload.request_id, payload.reason);
  } else if (envelope.type === "initialize") {
    const initialized = await localProvider.initialize();
    if (!initialized?.ok) {
      postNative(toErrorEnvelope(payload.request_id, initialized?.error_code || "LOCAL_INITIALIZATION_FAILED", false));
    } else {
      await requestCapabilities();
    }
  } else {
    throw Object.assign(new Error(`Unexpected native message type '${envelope.type}'.`), { code: "IPC_PROTOCOL_MISMATCH" });
  }
}

async function requestCapabilities() {
  const state = await withTimeout(
    localProvider.capabilities(),
    CAPABILITY_TIMEOUT_MS,
    () => ({ api_present: false, language_pair_state: "unavailable", error_code: "LOCAL_API_UNAVAILABLE" }))
    .catch(error => ({ api_present: false, language_pair_state: "unavailable", error_code: error.code || "LOCAL_API_UNAVAILABLE" }));
  postNative(createEnvelope("capabilities", {
    provider_id: PROVIDER_ID,
    browser_version: navigator.userAgent,
    document_context: "service_worker",
    language_pair_state: state?.language_pair_state || "unavailable",
    error_code: state?.error_code || null,
    api_present: Boolean(state?.api_present),
    warm_latency_ms: null,
  }));
}

async function ensureOffscreenDocument() {
  const offscreenUrl = chrome.runtime.getURL(OFFSCREEN_DOCUMENT);
  if (chrome.offscreen.hasDocument && await chrome.offscreen.hasDocument()) {
    return;
  }
  if (chrome.runtime.getContexts) {
    const contexts = await chrome.runtime.getContexts({
      contextTypes: ["OFFSCREEN_DOCUMENT"],
      documentUrls: [offscreenUrl],
    });
    if (contexts.length > 0) {
      return;
    }
  }
  if (creatingOffscreen) {
    await creatingOffscreen;
    return;
  }
  creatingOffscreen = chrome.offscreen.createDocument({
    url: OFFSCREEN_DOCUMENT,
    reasons: ["DOM_PARSER"],
    justification: "Document context required for the browser-local Translator API.",
  });
  try {
    await creatingOffscreen;
  } finally {
    creatingOffscreen = null;
  }
}

function postNative(message) {
  nativePort?.postMessage(message);
}

function startNativeHeartbeat() {
  stopNativeHeartbeat();
  heartbeatTimer = setInterval(() => postNative(createEnvelope("heartbeat", {
    extension_version: chrome.runtime.getManifest().version,
    instance_id: chrome.runtime.id,
  })), 20000);
}

function stopNativeHeartbeat() {
  if (heartbeatTimer !== null) {
    clearInterval(heartbeatTimer);
    heartbeatTimer = null;
  }
}

function withTimeout(promise, timeoutMs, onTimeout) {
  let timeout = null;
  const timeoutPromise = new Promise(resolve => {
    timeout = setTimeout(() => resolve(onTimeout()), timeoutMs);
  });
  return Promise.race([promise, timeoutPromise]).finally(() => {
    if (timeout !== null) {
      clearTimeout(timeout);
    }
  });
}
