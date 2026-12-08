import { SOURCE_LANGUAGE, TARGET_LANGUAGE } from "./common.js";
import { TranslatorRuntime } from "./translator_api.js";

const runtime = new TranslatorRuntime(globalThis);
const active = new Map();

chrome.runtime.onMessage.addListener((message, _sender, sendResponse) => {
  if (message?.target !== "offscreen") {
    return false;
  }

  if (message.command === "capabilities") {
    runtime.capabilities(message.source_language || SOURCE_LANGUAGE, message.target_language || TARGET_LANGUAGE)
      .then(sendResponse)
      .catch(error => sendResponse({
        api_present: false,
        language_pair_state: "unavailable",
        error_code: error.code || "LOCAL_API_UNAVAILABLE",
      }));
    return true;
  }

  if (message.command === "initialize") {
    runtime.initialize(message.source_language || SOURCE_LANGUAGE, message.target_language || TARGET_LANGUAGE)
      .then(() => sendResponse({ ok: true, language_pair_state: "available" }))
      .catch(error => sendResponse({
        ok: false,
        language_pair_state: "unavailable",
        error_code: error.code || "LOCAL_INITIALIZATION_FAILED",
      }));
    return true;
  }

  if (message.command === "cancel") {
    const state = active.get(message.request_id);
    if (state) {
      state.cancelled = true;
      state.abortController.abort();
    }
    sendResponse({ ok: true });
    return false;
  }

  if (message.command === "translate") {
    const started = performance.now();
    const state = {
      generationId: message.generation_id,
      cancelled: false,
      abortController: new AbortController(),
    };
    active.set(message.request_id, state);
    runtime.translate(
      message.source_language || SOURCE_LANGUAGE,
      message.target_language || TARGET_LANGUAGE,
      message.source_text,
      message.deadline_utc,
      state.abortController.signal)
      .then(translated => {
        if (state.cancelled || active.get(message.request_id) !== state) {
          sendResponse({ ok: false, error_code: "TRANSLATION_CANCELLED", retryable: false });
          return;
        }
        sendResponse({
          ok: true,
          translated_text: translated,
          generation_id: state.generationId,
          duration_ms: Math.round(performance.now() - started),
        });
      })
      .catch(error => sendResponse({
        ok: false,
        error_code: error.code || "INTERNAL_ERROR",
        retryable: Boolean(error.retryable),
      }))
      .finally(() => {
        if (active.get(message.request_id) === state) {
          active.delete(message.request_id);
        }
      });
    return true;
  }

  return false;
});
