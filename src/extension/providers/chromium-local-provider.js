import { PROVIDER_ID, SOURCE_LANGUAGE, TARGET_LANGUAGE, protocolError } from "../common.js";

export function createChromiumLocalProvider(chromeApi, ensureOffscreenDocument) {
  const active = new Map();
  const terminal = new Set();

  function markTerminal(requestId) {
    terminal.add(requestId);
    if (terminal.size > 1024) {
      terminal.delete(terminal.values().next().value);
    }
  }

  async function cancel(requestId, reason = "cancelled") {
    active.delete(requestId);
    markTerminal(requestId);
    await ensureOffscreenDocument();
    await chromeApi.runtime.sendMessage({
      target: "offscreen",
      command: "cancel",
      request_id: requestId,
      reason,
    });
  }

  return {
    providerId: PROVIDER_ID,
    async translate(payload) {
      if (terminal.has(payload.request_id) || active.has(payload.request_id)) {
        throw protocolError("INVALID_REQUEST", "Duplicate or terminal request_id.");
      }
      await ensureOffscreenDocument();
      const generationId = payload.generation_id;
      active.set(payload.request_id, generationId);
      try {
        const response = await chromeApi.runtime.sendMessage({
          target: "offscreen",
          command: "translate",
          request_id: payload.request_id,
          generation_id: generationId,
          source_language: payload.source_language || SOURCE_LANGUAGE,
          target_language: payload.target_language || TARGET_LANGUAGE,
          source_text: payload.source_text,
          deadline_utc: payload.deadline_utc,
        });
        if (active.get(payload.request_id) !== generationId || terminal.has(payload.request_id)) {
          throw protocolError("TRANSLATION_STALE_RESULT", "Late local-provider result rejected.");
        }
        markTerminal(payload.request_id);
        return response;
      } finally {
        if (active.get(payload.request_id) === generationId) {
          active.delete(payload.request_id);
        }
      }
    },
    cancel,
    async cancelAll() {
      const requestIds = [...active.keys()];
      await Promise.allSettled(requestIds.map(requestId => cancel(requestId, "native_disconnect")));
    },
    async initialize() {
      await ensureOffscreenDocument();
      return chromeApi.runtime.sendMessage({
        target: "offscreen",
        command: "initialize",
        source_language: SOURCE_LANGUAGE,
        target_language: TARGET_LANGUAGE,
      });
    },
    async capabilities() {
      await ensureOffscreenDocument();
      return chromeApi.runtime.sendMessage({
        target: "offscreen",
        command: "capabilities",
        source_language: SOURCE_LANGUAGE,
        target_language: TARGET_LANGUAGE,
      });
    },
  };
}
