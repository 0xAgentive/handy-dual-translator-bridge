import { SOURCE_LANGUAGE, TARGET_LANGUAGE } from "./common.js";
import { TranslatorRuntime, languagePairState } from "./translator_api.js";

const status = document.getElementById("status");
const progress = document.getElementById("progress");
const output = document.getElementById("output");
const runtime = new TranslatorRuntime(globalThis);

document.getElementById("check").addEventListener("click", async () => {
  await check();
});

document.getElementById("init").addEventListener("click", async () => {
  try {
    setStatus("Инициализация...");
    await runtime.initialize(SOURCE_LANGUAGE, TARGET_LANGUAGE, event => {
      const percent = event.total ? Math.round((event.loaded / event.total) * 100) : Math.round(event.loaded * 100);
      progress.value = Math.max(0, Math.min(100, percent));
      setStatus(`Загрузка языкового пакета: ${progress.value}%`);
    });
    setStatus("Языковой пакет готов");
  } catch (error) {
    setStatus(`Ошибка: ${error.code || "INTERNAL_ERROR"}`);
    output.textContent = error.message;
  }
});

document.getElementById("test").addEventListener("click", async () => {
  try {
    const translated = await runtime.translate(SOURCE_LANGUAGE, TARGET_LANGUAGE, "Привет, мир.", new Date(Date.now() + 10000).toISOString());
    output.textContent = translated;
    setStatus("Тестовый перевод выполнен");
  } catch (error) {
    setStatus(`Ошибка: ${error.code || "INTERNAL_ERROR"}`);
    output.textContent = error.message;
  }
});

async function check() {
  try {
    const state = await languagePairState(globalThis, SOURCE_LANGUAGE, TARGET_LANGUAGE);
    setStatus(`${state.api_kind}: ${state.language_pair_state}`);
  } catch (error) {
    setStatus(`Ошибка: ${error.code || "INTERNAL_ERROR"}`);
    output.textContent = error.message;
  }
}

function setStatus(value) {
  status.textContent = value;
}

check();
