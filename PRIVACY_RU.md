# Конфиденциальность

## Google Translate Web

Завершённый текст отправляется Google через consumer-страницу `translate.google.com`. Google Cloud Translation, Gemini, private endpoints и аккаунт пользователя не используются.

Bridge запускает отдельный headless Edge Stable через Playwright, создаёт непостоянный context и не импортирует cookies, passwords, tokens, history, extensions или storage state основного профиля. Browser input не помещает source в URL намеренно. Если пользователь отдельно выберет gated `url_query`, source может временно находиться в URL/памяти процесса; это требует отдельного disclosure и evidence.

## Chromium Local

Перевод выполняется встроенным Chromium Translator API. Браузер может скачать языковой пакет после явной инициализации. Результат может отличаться от Google Translate Web.

## Локальные данные

Bearer token хранится через Windows DPAPI. Обычные logs и support bundle не содержат source/result, audio, clipboard, token, cookies, profile paths или source-bearing URLs. Browser context уничтожается при reset/idle/shutdown; same-user malicious process остаётся документированным остаточным риском.
