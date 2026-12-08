# Extension Permission Justification

Production extension обслуживает только опциональный Chromium Local Translator.

- `nativeMessaging` — связь с exact per-user host manifest и локальным bridge.
- `offscreen` — document context для встроенного Translator API, который недоступен service worker.

`host_permissions`, `content_scripts` и `storage` отсутствуют. Расширение не имеет доступа к Google Translate Web или другим страницам, не читает tabs/cookies/history/bookmarks/clipboard и не использует debugger/webRequest. Web-провайдер полностью находится в native isolated runtime.
