export const automatic_fallback = {
  enabled: true,
  order: ["google_translate_web", "chromium_local"]
};

export async function forbiddenBulkTranslation(items, logger) {
  items.forEach(item => translate(item));
  logger.Information("transcript " + items[0].sourceText);
}
