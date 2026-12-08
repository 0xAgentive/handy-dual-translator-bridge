# Диагностика

Частые состояния:

- `BRIDGE_AUTH_FAILED` — обновите API key Handy из companion; token не выводится в план или logs.
- `EDGE_NOT_FOUND` / `WEB_BROWSER_LAUNCH_FAILED` — установите/обновите Edge Stable и проверьте целостность `.playwright` driver files.
- `WEB_CONSENT_REQUIRED`, `WEB_CAPTCHA_REQUIRED`, `WEB_UNUSUAL_TRAFFIC`, `WEB_SIGN_IN_ATTENTION_REQUIRED` — запрос остановлен. Автоматический обход запрещён.
- `WEB_SOURCE_READBACK_MISMATCH`, `WEB_LANGUAGE_CONTROLS_UNVERIFIED`, `WEB_RESULT_AMBIGUOUS`, `WEB_RESULT_WITNESS_MISMATCH`, `WEB_STALE_RESULT` — результат отклонён; сбросьте изолированный runtime и повторите после диагностики.
- `EXTENSION_NOT_CONNECTED` / `NATIVE_HOST_NOT_REGISTERED` — относится только к опциональному Chromium Local; проверьте unpacked extension и HKCU registration.
- `LOCAL_LANGUAGE_PACK_REQUIRED` — откройте локальную вкладку и выполните явную инициализацию.
- `QUEUE_FULL`, `HTTP_ADMISSION_FULL` — дождитесь текущего перевода; очередь ограничена.
- `TRANSLATION_TIMEOUT` / `TRANSLATION_CANCELLED` — вставка должна быть заблокирована.
- `HANDY_CONFIG_CHANGED` / `HANDY_RUNNING` — закройте Handy и повторите анализ перед применением.
- `HANDY_PATCH_REQUIRED` / `HANDY_SILENT_FALLBACK_UNRESOLVED` — zero-insertion не доказан; translated mode не готов.

Support bundle формируется по allowlist и не включает source/result, bearer token, cookies, browser profile, clipboard, audio или полный URL. Для manual gate допустим только synthetic диагностический запуск.
