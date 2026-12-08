import assert from "node:assert/strict";
import { readFile, readdir } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";
import {
  MODELS,
  PROVIDER_ID,
  PROTOCOL_VERSION,
  createReconnectBackoff,
  createEnvelope,
  isLocalModel,
  safeUserMessage,
  toErrorEnvelope,
  validateEnvelope,
  validateLanguageCode,
  validatePayload,
} from "../../src/extension/common.js";
import {
  TranslatorRuntime,
  detectTranslatorApi,
  languagePairState,
  normalizeAvailability,
} from "../../src/extension/translator_api.js";
import { createChromiumLocalProvider } from "../../src/extension/providers/chromium-local-provider.js";

const requestId = "11111111-1111-4111-8111-111111111111";
const generationId = "22222222-2222-4222-8222-222222222222";
const extensionId = "a".repeat(32);
let passed = 0;
let failed = 0;

async function test(name, fn) {
  try {
    await fn();
    passed += 1;
    console.log(`PASS ${name}`);
  } catch (error) {
    failed += 1;
    console.error(`FAIL ${name}`);
    console.error(error?.stack || error);
  }
}

function translatePayload(overrides = {}) {
  return {
    request_id: requestId,
    generation_id: generationId,
    model_id: MODELS.CHROMIUM_LOCAL,
    provider_id: PROVIDER_ID,
    source_language: "ru",
    target_language: "en",
    source_text: "Привет",
    deadline_utc: new Date(Date.now() + 30000).toISOString(),
    normalization_version: "1",
    ...overrides,
  };
}

await test("protocol v2 accepts exact extension hello", async () => {
  const envelope = createEnvelope("hello", {
    extension_version: "0.5.0.1",
    protocol_version: PROTOCOL_VERSION,
    instance_id: extensionId,
    supported_features: ["translator-api", "protocol-v2"],
  }, requestId);
  assert.equal(validateEnvelope(envelope), envelope);
});

await test("protocol v2 accepts exact native host hello", async () => {
  const envelope = createEnvelope("hello", {
    application_version: "0.5.0-rc.1",
    protocol_version: PROTOCOL_VERSION,
    origin: `chrome-extension://${extensionId}/`,
    process_id: 1234,
    challenge: "x".repeat(43),
    build_id: "0.5.0-rc.1",
    features: ["stdio-native-messaging", "named-pipe-relay"],
  });
  assert.equal(validateEnvelope(envelope).type, "hello");
});

await test("protocol rejects unknown envelope and payload fields", async () => {
  const envelope = createEnvelope("translate", translatePayload());
  assert.throws(() => validateEnvelope({ ...envelope, surprise: true }), error => error.code === "IPC_PROTOCOL_MISMATCH");
  assert.throws(
    () => validatePayload("translate", { ...translatePayload(), route: "web" }),
    error => error.code === "IPC_PROTOCOL_MISMATCH");
});

await test("protocol rejects version, UUID, timestamp and type mismatches", async () => {
  const envelope = createEnvelope("translate", translatePayload());
  assert.throws(() => validateEnvelope({ ...envelope, protocol_version: "1.0" }), /Unsupported protocol/);
  assert.throws(() => validateEnvelope({ ...envelope, message_id: "not-a-uuid" }), /message_id/);
  assert.throws(() => validateEnvelope({ ...envelope, sent_at: "yesterday" }), /sent_at/);
  assert.throws(() => validateEnvelope({ ...envelope, type: "web_translate" }), /Unsupported message type/);
});

await test("translate payload is fixed to local ru-en provenance", async () => {
  assert.equal(validatePayload("translate", translatePayload()).provider_id, PROVIDER_ID);
  assert.throws(() => validatePayload("translate", translatePayload({ provider_id: "google_translate_web" })), /provider_id/);
  assert.throws(() => validatePayload("translate", translatePayload({ source_language: "de" })), /source_language/);
  assert.throws(() => validatePayload("translate", translatePayload({ source_text: " ".repeat(3) })), error => error.code === "EMPTY_SOURCE_TEXT");
});

await test("result payload carries exact local provenance", async () => {
  validatePayload("result", {
    request_id: requestId,
    generation_id: generationId,
    model_id: MODELS.CHROMIUM_LOCAL,
    provider_id: PROVIDER_ID,
    translated_text: "Hello",
    source_chars: 6,
    result_chars: 5,
    duration_ms: 42,
    normalization_version: "1",
    transport_route: "chromium_translator_api",
  });
  assert.throws(() => validatePayload("result", {
    request_id: requestId,
    generation_id: generationId,
    model_id: MODELS.CHROMIUM_LOCAL,
    provider_id: PROVIDER_ID,
    translated_text: "Hello",
    source_chars: 6,
    result_chars: 5,
    duration_ms: 42,
    normalization_version: "1",
    transport_route: "isolated_edge_playwright",
  }), /transport_route/);
});

await test("error envelope includes terminal classification and safe Russian text", async () => {
  const terminal = toErrorEnvelope(requestId, "INVALID_REQUEST", false);
  assert.equal(terminal.payload.classification, "terminal");
  const retryable = toErrorEnvelope(requestId, "TRANSLATION_TIMEOUT", true);
  assert.equal(retryable.payload.classification, "retryable");
  assert.ok(safeUserMessage("LOCAL_API_UNAVAILABLE").length > 0);
  validateEnvelope(terminal);
});

await test("language and model validation remains narrow", async () => {
  assert.equal(validateLanguageCode("ru"), true);
  assert.equal(validateLanguageCode("ru-RU"), true);
  assert.equal(validateLanguageCode("../../etc"), false);
  assert.equal(isLocalModel(MODELS.SELECTED), true);
  assert.equal(isLocalModel(MODELS.CHROMIUM_LOCAL), true);
  assert.equal(isLocalModel("google-translate-web-ru-en"), false);
});

await test("availability mapping is deterministic", async () => {
  assert.equal(normalizeAvailability("readily"), "available");
  assert.equal(normalizeAvailability("after-download"), "downloadable");
  assert.equal(normalizeAvailability("no"), "unavailable");
  assert.equal(normalizeAvailability("unknown"), "unavailable");
});

await test("native reconnect backoff is bounded and resets only after stability", async () => {
  const backoff = createReconnectBackoff(1000, 30000);
  assert.deepEqual(
    Array.from({ length: 8 }, () => backoff.nextDelay()),
    [1000, 2000, 4000, 8000, 16000, 30000, 30000, 30000]);
  backoff.reset();
  assert.equal(backoff.nextDelay(), 1000);
  assert.throws(() => createReconnectBackoff(0, 30000), RangeError);
  assert.throws(() => createReconnectBackoff(30000, 1000), RangeError);
});

await test("modern Translator API is detected", async () => {
  const scope = { Translator: { create() {}, availability() {} } };
  const api = detectTranslatorApi(scope);
  assert.equal(api.present, true);
  assert.equal(api.kind, "Translator");
});

await test("legacy ai.translator API is isolated behind the local adapter", async () => {
  const scope = { ai: { translator: { create() {}, capabilities: async () => ({ languagePairAvailable: () => "readily" }) } } };
  const api = detectTranslatorApi(scope);
  assert.equal(api.present, true);
  assert.equal(api.kind, "ai.translator");
  assert.equal((await languagePairState(scope, "ru", "en")).language_pair_state, "available");
});

await test("missing Translator API reports local unavailability", async () => {
  assert.deepEqual(await languagePairState({}, "ru", "en"), {
    api_present: false,
    api_kind: "none",
    language_pair_state: "unavailable",
  });
  await assert.rejects(
    () => new TranslatorRuntime({}).initialize("ru", "en"),
    error => error.code === "LOCAL_API_UNAVAILABLE");
});

await test("runtime translates through a fake local API", async () => {
  const calls = [];
  const scope = {
    Translator: {
      availability: async () => "available",
      create: async options => ({ translate: async (text, translateOptions) => {
        calls.push({ options, text, translateOptions });
        return "Hello";
      } }),
    },
  };
  const controller = new AbortController();
  const result = await new TranslatorRuntime(scope).translate("ru", "en", "Привет", new Date(Date.now() + 5000).toISOString(), controller.signal);
  assert.equal(result, "Hello");
  assert.equal(calls[0].options.sourceLanguage, "ru");
  assert.equal(calls[0].translateOptions.signal, controller.signal);
});

await test("runtime rejects empty and expired requests", async () => {
  const runtime = new TranslatorRuntime({});
  await assert.rejects(() => runtime.translate("ru", "en", "   ", new Date(Date.now() + 1000).toISOString()), error => error.code === "EMPTY_SOURCE_TEXT");
  await assert.rejects(() => runtime.translate("ru", "en", "Привет", new Date(Date.now() - 1000).toISOString()), error => error.code === "TRANSLATION_TIMEOUT");
});

await test("download requiring activation maps to a blocked local error", async () => {
  const scope = {
    Translator: {
      availability: async () => "downloadable",
      create: async () => { throw new Error("user gesture required"); },
    },
  };
  await assert.rejects(
    () => new TranslatorRuntime(scope).initialize("ru", "en"),
    error => error.code === "LOCAL_LANGUAGE_PACK_REQUIRED" && error.retryable === false);
});

await test("runtime propagates cancellation to the local API", async () => {
  const scope = {
    Translator: {
      availability: async () => "available",
      create: async () => ({
        translate: (_text, options) => new Promise((_resolve, reject) => {
          options.signal.addEventListener("abort", () => reject(new DOMException("aborted", "AbortError")), { once: true });
        }),
      }),
    },
  };
  const controller = new AbortController();
  const translation = new TranslatorRuntime(scope).translate("ru", "en", "Привет", new Date(Date.now() + 5000).toISOString(), controller.signal);
  await new Promise(resolve => setImmediate(resolve));
  controller.abort();
  await assert.rejects(() => translation, error => error.code === "TRANSLATION_CANCELLED");
});

await test("local provider routes initialize and capabilities only to offscreen", async () => {
  const commands = [];
  const chromeApi = { runtime: { sendMessage: async message => {
    commands.push(message.command);
    return message.command === "capabilities"
      ? { api_present: true, language_pair_state: "available" }
      : { ok: true };
  } } };
  const provider = createChromiumLocalProvider(chromeApi, async () => {});
  assert.equal((await provider.initialize()).ok, true);
  assert.equal((await provider.capabilities()).api_present, true);
  assert.deepEqual(commands, ["initialize", "capabilities"]);
});

await test("local provider rejects a late result after cancel", async () => {
  let resolveTranslate;
  const commands = [];
  const chromeApi = { runtime: { sendMessage: message => {
    commands.push(message.command);
    if (message.command === "translate") {
      return new Promise(resolve => { resolveTranslate = resolve; });
    }
    return Promise.resolve({ ok: true });
  } } };
  const provider = createChromiumLocalProvider(chromeApi, async () => {});
  const pending = provider.translate(translatePayload());
  await new Promise(resolve => setImmediate(resolve));
  await provider.cancel(requestId, "client_cancelled");
  resolveTranslate({ ok: true, translated_text: "Hello", generation_id: generationId, duration_ms: 3 });
  await assert.rejects(() => pending, error => error.code === "TRANSLATION_STALE_RESULT");
  assert.deepEqual(commands, ["translate", "cancel"]);
});

await test("local provider rejects duplicate terminal request IDs", async () => {
  const chromeApi = { runtime: { sendMessage: async message => message.command === "translate"
    ? { ok: true, translated_text: "Hello", generation_id: generationId, duration_ms: 3 }
    : { ok: true } } };
  const provider = createChromiumLocalProvider(chromeApi, async () => {});
  assert.equal((await provider.translate(translatePayload())).translated_text, "Hello");
  await assert.rejects(() => provider.translate(translatePayload()), error => error.code === "INVALID_REQUEST");
});

await test("production extension manifest is permission-minimized and local-only", async () => {
  const here = path.dirname(fileURLToPath(import.meta.url));
  const extensionRoot = path.resolve(here, "../../src/extension");
  const manifest = JSON.parse(await readFile(path.join(extensionRoot, "manifest.json"), "utf8"));
  assert.deepEqual(manifest.permissions, ["nativeMessaging", "offscreen"]);
  assert.equal("host_permissions" in manifest, false);
  assert.equal("content_scripts" in manifest, false);
  assert.equal("web_accessible_resources" in manifest, false);
  const files = (await readdir(extensionRoot, { recursive: true }))
    .filter(file => /\.(?:js|json|html)$/.test(file));
  const productionText = (await Promise.all(files.map(file => readFile(path.join(extensionRoot, file), "utf8")))).join("\n");
  assert.doesNotMatch(productionText, /translate\.google\.com|chrome\.tabs|chrome\.storage|google_translate_web_owned_tab/i);
});

console.log(`\nExtension tests: ${passed}/${passed + failed} passed.`);
if (failed > 0) {
  process.exitCode = 1;
}
