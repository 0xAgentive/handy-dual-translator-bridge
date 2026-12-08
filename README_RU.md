# Handy Dual Translator 0.5.0-rc.2

Windows companion для Handy 0.9.4. Приложение принимает результат диктовки через локальный OpenAI-compatible endpoint, переводит `ru → en` и возвращает только подтверждённый результат.

Основной пользовательский маршрут — Google Translate Web. Он работает не через встроенный переводчик Chrome и не через скрытый API: приложение управляет отдельным непостоянным headless Edge, вводит текст в consumer-страницу `https://translate.google.com/`, проверяет точное чтение источника, языки, актуальность результата и независимый DOM witness. Профиль пользователя, cookies, аккаунт и история не импортируются.

Всё основное находится в одном окне: готовность, автозапуск, горячая клавиша, проверка перевода, исправление проблем, диагностика и встроенная расширенная приёмка. Повторный запуск выводит уже работающий экземпляр.

Модель Handy — `translated-dictation-selected-ru-en`, prompt — ровно `${output}`. Endpoint слушает только `127.0.0.1`, требует bearer auth, автоматический fallback выключен, failure policy — `block`.

Идентичность текущего кандидата — `0.5.0-rc.2`, file/assembly/extension version — `0.5.0.2`. Это ещё не утверждение `DELIVERED_OWNER_RC`: такой статус разрешён только после freeze точных байтов, физической проверки Handy, web-suite, rollback/final restore и финального отчёта 40/40. Предварительный `candidate-package-manifest.json` не имеет release-authority.
