# Конфиденциальность — техническая сводка

Каноническое пользовательское disclosure находится в корневом `PRIVACY_RU.md`.

- Companion не получает аудио; от Handy приходит уже распознанный текст.
- Web route отправляет текст Google через consumer page в отдельном non-persistent Edge context.
- Local route использует Chromium Translator API; browser может загрузить language pack.
- DPAPI защищает bearer token текущего пользователя.
- Обычные logs/support bundle не содержат source/result/token/full URL/cookies/profile/clipboard.
- Synthetic screenshots/DOM разрешены только для evidence; реальные тексты в diagnostics запрещены.
- Same-user malicious process может читать память/перехватывать локальные процессы; полной изоляции от владельца той же Windows session не заявляется.

Финальная проверка cleanup context, support bundle и локального пакета на реальной установке остаётся отдельным runtime gate.
