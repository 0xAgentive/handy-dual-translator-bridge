import { protocolError, validateLanguageCode } from "./common.js";

export function detectTranslatorApi(scope = globalThis) {
  if (scope.Translator && typeof scope.Translator.create === "function") {
    return {
      kind: "Translator",
      present: true,
      availability: typeof scope.Translator.availability === "function"
        ? options => scope.Translator.availability(options)
        : null,
      create: options => scope.Translator.create(options),
    };
  }

  if (scope.ai?.translator && typeof scope.ai.translator.create === "function") {
    return {
      kind: "ai.translator",
      present: true,
      availability: typeof scope.ai.translator.capabilities === "function"
        ? async options => {
          const capabilities = await scope.ai.translator.capabilities();
          if (typeof capabilities.languagePairAvailable === "function") {
            return capabilities.languagePairAvailable(options.sourceLanguage, options.targetLanguage);
          }
          return "downloadable";
        }
        : null,
      create: options => scope.ai.translator.create(options),
    };
  }

  return { kind: "none", present: false, availability: null, create: null };
}

export async function languagePairState(scope, sourceLanguage, targetLanguage) {
  if (!validateLanguageCode(sourceLanguage) || !validateLanguageCode(targetLanguage)) {
    throw protocolError("INVALID_REQUEST", "Invalid language code.");
  }

  const api = detectTranslatorApi(scope);
  if (!api.present || !api.create) {
    return { api_present: false, api_kind: api.kind, language_pair_state: "unavailable" };
  }

  if (!api.availability) {
    return { api_present: true, api_kind: api.kind, language_pair_state: "downloadable" };
  }

  const state = await api.availability({ sourceLanguage, targetLanguage });
  return { api_present: true, api_kind: api.kind, language_pair_state: normalizeAvailability(state) };
}

export function normalizeAvailability(value) {
  if (value === "available" || value === "downloadable" || value === "downloading" || value === "unavailable") {
    return value;
  }
  if (value === "readily") {
    return "available";
  }
  if (value === "after-download") {
    return "downloadable";
  }
  if (value === "no") {
    return "unavailable";
  }
  return "unavailable";
}

export class TranslatorRuntime {
  constructor(scope = globalThis) {
    this.scope = scope;
    this.session = null;
    this.sessionKey = null;
    this.state = "new";
  }

  async capabilities(sourceLanguage, targetLanguage) {
    return languagePairState(this.scope, sourceLanguage, targetLanguage);
  }

  async initialize(sourceLanguage, targetLanguage, onProgress = () => {}) {
    const api = detectTranslatorApi(this.scope);
    if (!api.present || !api.create) {
      throw protocolError("LOCAL_API_UNAVAILABLE", "Translator API is absent.");
    }

    const availability = await languagePairState(this.scope, sourceLanguage, targetLanguage);
    if (availability.language_pair_state === "unavailable") {
      throw protocolError("LOCAL_LANGUAGE_PAIR_UNAVAILABLE", "Language pair is unavailable.");
    }

    this.state = availability.language_pair_state === "downloadable" ? "downloading" : "initializing";
    const key = `${sourceLanguage}->${targetLanguage}`;
    if (this.session && this.sessionKey === key) {
      return this.session;
    }

    const options = {
      sourceLanguage,
      targetLanguage,
      monitor(monitorTarget) {
        monitorTarget.addEventListener("downloadprogress", event => {
          onProgress({
            loaded: Number(event.loaded || 0),
            total: Number(event.total || 1),
          });
        });
      },
    };

    try {
      this.session = await api.create(options);
      this.sessionKey = key;
      if (this.session.ready && typeof this.session.ready.then === "function") {
        await this.session.ready;
      }
    } catch (error) {
      throw mapInitializationError(error, availability.language_pair_state);
    }
    this.state = "available";
    return this.session;
  }

  async translate(sourceLanguage, targetLanguage, text, deadlineUtc, signal = null) {
    if (typeof text !== "string" || text.trim() === "") {
      throw protocolError("EMPTY_SOURCE_TEXT", "Source text is empty.");
    }

    const deadline = Date.parse(deadlineUtc);
    if (Number.isFinite(deadline) && Date.now() > deadline) {
      throw protocolError("TRANSLATION_TIMEOUT", "Request deadline expired.", true);
    }

    if (signal?.aborted) {
      throw protocolError("TRANSLATION_CANCELLED", "Request was cancelled.");
    }

    const session = await this.initialize(sourceLanguage, targetLanguage);
    this.state = "translating";
    let result;
    try {
      result = signal
        ? await session.translate(text, { signal })
        : await session.translate(text);
    } catch (error) {
      this.state = "available";
      if (signal?.aborted || error?.name === "AbortError") {
        throw protocolError("TRANSLATION_CANCELLED", "Request was cancelled.");
      }
      throw error;
    }
    this.state = "available";
    if (typeof result !== "string" || result.trim() === "") {
      throw protocolError("TRANSLATION_EMPTY_RESULT", "Empty translation result.", true);
    }
    return result;
  }
}

function mapInitializationError(error, availability) {
  const message = error?.message || String(error);
  if ((availability === "downloadable" || availability === "downloading") &&
      /user gesture|user activation/i.test(message)) {
    return protocolError("LOCAL_LANGUAGE_PACK_REQUIRED", message, false);
  }

  if (availability === "downloadable" || availability === "downloading") {
    return protocolError("LOCAL_LANGUAGE_PACK_DOWNLOAD_FAILED", message, true);
  }

  return protocolError("LOCAL_INITIALIZATION_FAILED", message, true);
}
