# Сравнение провайдеров

| Свойство | Google Translate Web | Chromium Local |
|---|---|---|
| Роль | основной по умолчанию | опциональный |
| Runtime | отдельный headless Edge + Playwright | MV3 offscreen document + Translator API |
| Сеть | текст отправляется Google через consumer page | перевод выполняет browser model; пакет может загружаться по сети |
| Профиль пользователя | не используется | расширение устанавливается пользователем в выбранный профиль |
| Google host permission в extension | отсутствует | отсутствует |
| Типичные блокеры | layout/manual gate/network | API/языковая пара/пакет/Native Messaging |
| Fallback | отсутствует | отсутствует |

Web route по умолчанию использует `browser_input`; bounded `url_query` разрешён только как отдельно выбранная и отдельно доказанная стратегия внутри того же disposable context. Смена input strategy или provider посреди запроса запрещена.

Виртуальная модель `translated-dictation-selected-ru-en` направляет новый запрос только в выбранный provider и записывает фактический provider id в provenance.
