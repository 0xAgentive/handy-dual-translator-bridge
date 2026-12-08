# Интеграция с Handy

Целевая версия — Handy 0.9.4.

Канонический Custom provider:

- Base URL: `http://127.0.0.1:48731/v1` либо фактически выбранный loopback port;
- Model: `translated-dictation-selected-ru-en`;
- Prompt: ровно `${output}`;
- API key: локальный bearer token companion;
- post-processing: включён;
- failure policy: `block`.

Графическая транзакция:

1. строго читает `settings_store.json` и проверяет schema/duplicate keys;
2. показывает redacted план и hash исходных байтов;
3. не продолжает, если Handy запущен или настройки изменились после анализа;
4. создаёт byte-exact backup с ACL текущего пользователя;
5. пишет атомарно, читает обратно и проверяет hash/семантику;
6. выполняет endpoint auth/model check;
7. сохраняет receipt без token;
8. при ошибке откатывает исходные байты.

Сохраняются GigaAM model, microphone, обычный `Space`, paste method, history и неизвестные несвязанные настройки. Legacy schema без fail-closed контракта блокируется кодом `HANDY_PATCH_REQUIRED`.

Истинный zero-insertion на ошибке требует патча `patches/handy-fail-closed.patch` или эквивалентного upstream behavior. Companion не маскирует эту границу готовности. `scripts/configure-handy*.ps1` — только developer/recovery fallback; основной путь графический.
