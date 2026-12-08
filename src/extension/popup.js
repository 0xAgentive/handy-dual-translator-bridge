document.getElementById("openSetup").addEventListener("click", () => chrome.runtime.openOptionsPage());

chrome.runtime.sendMessage({
  target: "offscreen",
  command: "capabilities",
  source_language: "ru",
  target_language: "en",
}).then(response => {
  document.getElementById("status").textContent = `Опциональный локальный переводчик ru -> en: ${response?.language_pair_state || "не проверен"}`;
}).catch(() => {
  document.getElementById("status").textContent = "Нажмите «Открыть подготовку».";
});
