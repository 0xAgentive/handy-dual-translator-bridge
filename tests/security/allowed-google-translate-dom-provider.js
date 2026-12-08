const GOOGLE_TRANSLATE_ORIGIN = "https://translate.google.com";
const GOOGLE_TRANSLATE_HOST_PERMISSION = "https://translate.google.com/*";

export function allowedDomProviderFixture(documentRef) {
  const source = documentRef.querySelector("textarea[aria-label]") ||
    documentRef.querySelector("[contenteditable='true']");
  const result = documentRef.querySelector("[data-primary-translation]") ||
    documentRef.querySelector("[aria-live='polite']");

  if (!source || !result) {
    return { ok: false, code: "UNSUPPORTED_LAYOUT" };
  }

  source.focus();
  source.value = "";
  source.dispatchEvent(new InputEvent("input", { bubbles: true, inputType: "deleteContentBackward" }));
  source.value = "fixture";
  source.dispatchEvent(new InputEvent("input", { bubbles: true, inputType: "insertText", data: "fixture" }));

  const observer = new MutationObserver(() => {});
  observer.observe(result, { childList: true, characterData: true, subtree: true });

  return {
    ok: true,
    origin: GOOGLE_TRANSLATE_ORIGIN,
    hostPermission: GOOGLE_TRANSLATE_HOST_PERMISSION,
    resultText: result.textContent.trim()
  };
}
