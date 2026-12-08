export const PROTOCOL_VERSION = "2.0";
export const HOST_NAME = "com.handy_local_chrome_translator.bridge";
export const SOURCE_LANGUAGE = "ru";
export const TARGET_LANGUAGE = "en";
export const PROVIDER_ID = "chromium_local";
export const MODELS = Object.freeze({
  SELECTED: "translated-dictation-selected-ru-en",
  CHROMIUM_LOCAL: "chromium-local-translator-ru-en",
});

export function createReconnectBackoff(initialMs = 1000, maximumMs = 30000) {
  if (!Number.isInteger(initialMs) || !Number.isInteger(maximumMs) ||
      initialMs < 1 || maximumMs < initialMs) {
    throw new RangeError("Reconnect backoff bounds are invalid.");
  }
  let nextMs = initialMs;
  return Object.freeze({
    nextDelay() {
      const delay = nextMs;
      nextMs = Math.min(nextMs * 2, maximumMs);
      return delay;
    },
    reset() {
      nextMs = initialMs;
    },
  });
}

const ENVELOPE_TYPES = new Set([
  "hello",
  "capabilities",
  "initialize",
  "translate",
  "cancel",
  "result",
  "error",
  "diagnostic",
  "heartbeat",
]);
const ENVELOPE_KEYS = ["message_id", "payload", "protocol_version", "sent_at", "type"];
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[1-5][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;
const DATE_TIME = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|[+-]\d{2}:\d{2})$/;
const ERROR_CODE = /^[A-Z][A-Z0-9_]{2,63}$/;
const LOCAL_MODELS = new Set(Object.values(MODELS));
const LANGUAGE_PAIR_STATES = new Set(["available", "downloadable", "downloading", "unavailable"]);
const ERROR_CLASSIFICATIONS = new Set(["retryable", "blocked", "terminal"]);

export function createEnvelope(type, payload = {}, messageId = crypto.randomUUID()) {
  if (!ENVELOPE_TYPES.has(type)) {
    throw protocolError("IPC_PROTOCOL_MISMATCH", `Unsupported envelope type '${type}'.`);
  }
  validatePayload(type, payload);
  return {
    protocol_version: PROTOCOL_VERSION,
    message_id: messageId,
    type,
    sent_at: new Date().toISOString(),
    payload,
  };
}

export function validateEnvelope(message) {
  if (!isObject(message)) {
    throw protocolError("INVALID_REQUEST", "Envelope must be an object.");
  }
  requireExactKeys(message, ENVELOPE_KEYS, "Envelope");
  if (message.protocol_version !== PROTOCOL_VERSION) {
    throw protocolError("IPC_PROTOCOL_MISMATCH", "Unsupported protocol version.");
  }
  requireUuid(message.message_id, "message_id");
  if (!ENVELOPE_TYPES.has(message.type)) {
    throw protocolError("IPC_PROTOCOL_MISMATCH", "Unsupported message type.");
  }
  requireDateTime(message.sent_at, "sent_at");
  validatePayload(message.type, message.payload);
  return message;
}

export function validatePayload(type, payload) {
  if (!isObject(payload)) {
    throw protocolError("INVALID_REQUEST", "Payload must be an object.");
  }

  switch (type) {
    case "hello":
      validateHelloPayload(payload);
      break;
    case "capabilities":
      requireExactKeys(payload, [
        "api_present", "browser_version", "document_context", "error_code", "language_pair_state",
        "provider_id", "warm_latency_ms",
      ], "capabilities payload");
      requireProvider(payload.provider_id);
      requireString(payload.browser_version, "browser_version", 1, 512);
      requireEnum(payload.document_context, new Set(["service_worker"]), "document_context");
      requireEnum(payload.language_pair_state, LANGUAGE_PAIR_STATES, "language_pair_state");
      requireNullableErrorCode(payload.error_code, "error_code");
      requireBoolean(payload.api_present, "api_present");
      requireNullableInteger(payload.warm_latency_ms, "warm_latency_ms", 0, 600000);
      break;
    case "initialize":
      requireExactKeys(payload, ["provider_id", "request_id", "source_language", "target_language"], "initialize payload");
      requireUuid(payload.request_id, "request_id");
      requireProvider(payload.provider_id);
      requireLanguagePair(payload.source_language, payload.target_language);
      break;
    case "translate":
      requireExactKeys(payload, [
        "deadline_utc", "generation_id", "model_id", "normalization_version", "provider_id", "request_id",
        "source_language", "source_text", "target_language",
      ], "translate payload");
      requireUuid(payload.request_id, "request_id");
      requireUuid(payload.generation_id, "generation_id");
      requireModel(payload.model_id);
      requireProvider(payload.provider_id);
      requireLanguagePair(payload.source_language, payload.target_language);
      requireString(payload.source_text, "source_text", 1, 12000);
      if (payload.source_text.trim() === "") {
        throw protocolError("EMPTY_SOURCE_TEXT", "source_text must contain non-whitespace text.");
      }
      requireDateTime(payload.deadline_utc, "deadline_utc");
      requireEnum(payload.normalization_version, new Set(["1"]), "normalization_version");
      break;
    case "cancel":
      requireExactKeys(payload, ["reason", "request_id"], "cancel payload");
      requireUuid(payload.request_id, "request_id");
      requireString(payload.reason, "reason", 1, 64);
      break;
    case "result":
      requireExactKeys(payload, [
        "duration_ms", "generation_id", "model_id", "normalization_version", "provider_id", "request_id",
        "result_chars", "source_chars", "translated_text", "transport_route",
      ], "result payload");
      requireUuid(payload.request_id, "request_id");
      requireUuid(payload.generation_id, "generation_id");
      requireModel(payload.model_id);
      requireProvider(payload.provider_id);
      requireString(payload.translated_text, "translated_text", 1, 50000);
      requireInteger(payload.source_chars, "source_chars", 1, 12000);
      requireInteger(payload.result_chars, "result_chars", 1, 50000);
      requireInteger(payload.duration_ms, "duration_ms", 0, 600000);
      requireEnum(payload.normalization_version, new Set(["1"]), "normalization_version");
      requireEnum(payload.transport_route, new Set(["chromium_translator_api"]), "transport_route");
      break;
    case "error":
      requireExactKeys(payload, [
        "classification", "error_code", "provider_id", "request_id", "retryable", "user_message_ru",
      ], "error payload");
      requireNullableUuid(payload.request_id, "request_id");
      requireProvider(payload.provider_id);
      requireErrorCode(payload.error_code, "error_code");
      requireBoolean(payload.retryable, "retryable");
      requireEnum(payload.classification, ERROR_CLASSIFICATIONS, "classification");
      requireString(payload.user_message_ru, "user_message_ru", 1, 256);
      break;
    case "diagnostic":
      requireExactKeys(payload, [
        "duration_ms", "error_code", "manual_gate", "phase", "provider_id", "request_id", "result_chars",
        "retryable", "source_chars", "terminal_status",
      ], "diagnostic payload");
      requireNullableUuid(payload.request_id, "request_id");
      requireProvider(payload.provider_id);
      requireString(payload.phase, "phase", 1, 64);
      requireNullableErrorCode(payload.error_code, "error_code");
      requireNullableBoolean(payload.retryable, "retryable");
      requireNullableInteger(payload.duration_ms, "duration_ms", 0, 600000);
      requireNullableInteger(payload.source_chars, "source_chars", 0, 12000);
      requireNullableInteger(payload.result_chars, "result_chars", 0, 50000);
      requireNullableString(payload.manual_gate, "manual_gate", 64);
      requireNullableString(payload.terminal_status, "terminal_status", 32);
      break;
    case "heartbeat":
      requireExactKeys(payload, ["extension_version", "instance_id"], "heartbeat payload");
      requireString(payload.extension_version, "extension_version", 1, 32);
      requireString(payload.instance_id, "instance_id", 32, 32);
      break;
    default:
      throw protocolError("IPC_PROTOCOL_MISMATCH", `Unsupported envelope type '${type}'.`);
  }
  return payload;
}

function validateHelloPayload(payload) {
  const keys = Object.keys(payload).sort();
  const extensionKeys = ["extension_version", "instance_id", "protocol_version", "supported_features"];
  const hostKeys = ["application_version", "build_id", "challenge", "features", "origin", "process_id", "protocol_version"];
  if (sameKeys(keys, extensionKeys)) {
    requireString(payload.extension_version, "extension_version", 1, 32);
    requireEnum(payload.protocol_version, new Set([PROTOCOL_VERSION]), "protocol_version");
    requireString(payload.instance_id, "instance_id", 32, 32);
    requireStringArray(payload.supported_features, "supported_features", 1, 32, 64);
    return;
  }
  if (sameKeys(keys, hostKeys)) {
    requireString(payload.application_version, "application_version", 1, 32);
    requireEnum(payload.protocol_version, new Set([PROTOCOL_VERSION]), "protocol_version");
    requireString(payload.origin, "origin", 1, 256);
    requireInteger(payload.process_id, "process_id", 1, 2147483647);
    requireString(payload.challenge, "challenge", 32, 256);
    requireString(payload.build_id, "build_id", 1, 64);
    requireStringArray(payload.features, "features", 1, 32, 64);
    return;
  }
  throw protocolError("IPC_PROTOCOL_MISMATCH", "hello payload fields do not match a protocol v2 variant.");
}

export function validateLanguageCode(value) {
  return typeof value === "string" && /^[a-z]{2,3}(-[A-Za-z0-9]{2,8})?$/.test(value);
}

export function isLocalModel(value) {
  return LOCAL_MODELS.has(value);
}

export function protocolError(code, message, retryable = false) {
  const error = new Error(message);
  error.code = code;
  error.retryable = retryable;
  return error;
}

export function toErrorEnvelope(requestId, code, retryable = false, blocked = false) {
  const isBlocked = blocked || code === "LOCAL_LANGUAGE_PACK_REQUIRED";
  return createEnvelope("error", {
    request_id: typeof requestId === "string" && UUID.test(requestId) ? requestId : null,
    provider_id: PROVIDER_ID,
    error_code: ERROR_CODE.test(code || "") ? code : "INTERNAL_ERROR",
    retryable,
    classification: isBlocked ? "blocked" : retryable ? "retryable" : "terminal",
    user_message_ru: safeUserMessage(code),
  });
}

export function safeUserMessage(code) {
  const messages = {
    LOCAL_API_UNAVAILABLE: "Встроенный переводчик Chromium недоступен.",
    LOCAL_LANGUAGE_PAIR_UNAVAILABLE: "Локальная пара языков недоступна.",
    LOCAL_LANGUAGE_PACK_REQUIRED: "Требуется загрузка локального языкового пакета.",
    LOCAL_LANGUAGE_PACK_DOWNLOAD_FAILED: "Загрузка локального языкового пакета не завершилась.",
    LOCAL_INITIALIZATION_FAILED: "Не удалось инициализировать локальный переводчик.",
    TRANSLATION_CANCELLED: "Локальный перевод отменён.",
    TRANSLATION_STALE_RESULT: "Получен запоздалый локальный результат.",
    PROVIDER_PROVENANCE_MISMATCH: "Ответ получен не от выбранного локального провайдера.",
    INVALID_REQUEST: "Неверный запрос.",
    EMPTY_SOURCE_TEXT: "Пустой текст не переводится.",
    TRANSLATION_TIMEOUT: "Локальный перевод не завершился вовремя.",
    TRANSLATION_EMPTY_RESULT: "Локальный переводчик вернул пустой результат.",
    IPC_PROTOCOL_MISMATCH: "Версия или структура локального протокола не поддерживается.",
    INTERNAL_ERROR: "Внутренняя ошибка расширения.",
  };
  return messages[code] || messages.INTERNAL_ERROR;
}

function isObject(value) {
  return value !== null && typeof value === "object" && !Array.isArray(value);
}

function sameKeys(actual, expected) {
  return actual.length === expected.length && actual.every((key, index) => key === expected[index]);
}

function requireExactKeys(value, expected, label) {
  const actual = Object.keys(value).sort();
  const sortedExpected = [...expected].sort();
  if (!sameKeys(actual, sortedExpected)) {
    throw protocolError("IPC_PROTOCOL_MISMATCH", `${label} fields do not match protocol v2.`);
  }
}

function requireString(value, field, min, max) {
  if (typeof value !== "string" || value.length < min || value.length > max) {
    throw protocolError("INVALID_REQUEST", `${field} is invalid.`);
  }
}

function requireNullableString(value, field, max) {
  if (value !== null) {
    requireString(value, field, 1, max);
  }
}

function requireStringArray(value, field, minItems, maxItems, maxLength) {
  if (!Array.isArray(value) || value.length < minItems || value.length > maxItems ||
      value.some(item => typeof item !== "string" || item.length < 1 || item.length > maxLength) ||
      new Set(value).size !== value.length) {
    throw protocolError("INVALID_REQUEST", `${field} is invalid.`);
  }
}

function requireBoolean(value, field) {
  if (typeof value !== "boolean") {
    throw protocolError("INVALID_REQUEST", `${field} is invalid.`);
  }
}

function requireNullableBoolean(value, field) {
  if (value !== null) {
    requireBoolean(value, field);
  }
}

function requireInteger(value, field, min, max) {
  if (!Number.isInteger(value) || value < min || value > max) {
    throw protocolError("INVALID_REQUEST", `${field} is invalid.`);
  }
}

function requireNullableInteger(value, field, min, max) {
  if (value !== null) {
    requireInteger(value, field, min, max);
  }
}

function requireEnum(value, allowed, field) {
  if (!allowed.has(value)) {
    throw protocolError("INVALID_REQUEST", `${field} is invalid.`);
  }
}

function requireUuid(value, field) {
  if (typeof value !== "string" || !UUID.test(value)) {
    throw protocolError("INVALID_REQUEST", `${field} is invalid.`);
  }
}

function requireNullableUuid(value, field) {
  if (value !== null) {
    requireUuid(value, field);
  }
}

function requireDateTime(value, field) {
  if (typeof value !== "string" || !DATE_TIME.test(value) || !Number.isFinite(Date.parse(value))) {
    throw protocolError("INVALID_REQUEST", `${field} is invalid.`);
  }
}

function requireErrorCode(value, field) {
  if (typeof value !== "string" || !ERROR_CODE.test(value)) {
    throw protocolError("INVALID_REQUEST", `${field} is invalid.`);
  }
}

function requireNullableErrorCode(value, field) {
  if (value !== null) {
    requireErrorCode(value, field);
  }
}

function requireProvider(value) {
  requireEnum(value, new Set([PROVIDER_ID]), "provider_id");
}

function requireModel(value) {
  requireEnum(value, LOCAL_MODELS, "model_id");
}

function requireLanguagePair(source, target) {
  requireEnum(source, new Set([SOURCE_LANGUAGE]), "source_language");
  requireEnum(target, new Set([TARGET_LANGUAGE]), "target_language");
}
