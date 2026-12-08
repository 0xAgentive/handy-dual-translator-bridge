# Architecture

- `Bridge.App` — WinForms tray/setup UI, loopback HTTP listener, provider lifecycle и общий executable entrypoint.
- `Bridge.Core` — schema v4, DPAPI, routing/FIFO/cancellation, protocol v2, named pipe, protected spans, privacy-safe logs, Handy transaction/readiness/receipt.
- `Bridge.WebAutomation` — единственный scoped production subtree с Playwright; отдельный installed Edge Stable, non-persistent context и consumer Google Translate DOM.
- `Bridge.Host` — Native Messaging framing/relay и Handy recovery CLI как assembly внутри общего App EXE; standalone Host EXE не упаковывается.
- `src/extension` — минимальное MV3-расширение только для optional Chromium Local Translator API.

Поток web-провайдера:

1. Handy отправляет один transcript в authenticated `/v1/chat/completions`.
2. Bridge проверяет model/request/limits и фиксирует selected provider.
3. Coordinator ставит bounded request в FIFO; активен один web request.
4. Изолированный Edge открывает consumer page, вводит source, читает его обратно, подтверждает `ru/en`, strict primary result и независимый witness.
5. Protected spans и current-generation provenance проверяются до ответа.
6. Любая неоднозначность возвращает terminal error; provider fallback отсутствует.

Local-поток идёт через общий EXE в режиме Native Messaging, authenticated per-user named pipe и extension offscreen document. Web route не зависит от extension.
