using System.Collections.ObjectModel;

namespace HandyLocalChromeTranslatorBridge.Core;

public sealed record ErrorDefinition(
    string Code,
    bool Terminal,
    bool Retryable,
    bool BlocksInsertion,
    string UserMessageRu,
    string RequiredActionRu);

public static class ErrorCatalog
{
    private static readonly ErrorDefinition[] Definitions =
    [
        new("HANDY_NOT_FOUND", true, false, true, "Handy не найден.", "Установите Handy 0.9.4 или укажите путь вручную."),
        new("HANDY_VERSION_UNSUPPORTED", true, false, true, "Версия Handy не поддерживается.", "Используйте точную версию Handy 0.9.4."),
        new("HANDY_CONFIG_UNREADABLE", true, false, true, "Не удалось прочитать настройки Handy.", "Проверьте доступ к settings_store.json."),
        new("HANDY_CONFIG_WRITE_DENIED", true, false, true, "Нет разрешения на изменение настроек Handy.", "Закройте Handy и проверьте права текущего пользователя."),
        new("HANDY_CONFIGURATION_INVALID", true, false, true, "Формат настроек Handy не прошёл строгую проверку.", "Не применяйте изменения; восстановите поддерживаемый settings_store.json."),
        new("HANDY_CONFIG_CHANGED", true, true, true, "Настройки Handy изменились после подтверждения.", "Повторите анализ и подтвердите новый план."),
        new("HANDY_PATCH_REQUIRED", true, false, true, "Для режима fail-closed требуется совместимый патч Handy.", "Соберите и установите подтверждённый патч Handy 0.9.4 в авторизованной фазе."),
        new("HANDY_TRANSACTION_FAILED", true, true, true, "Транзакция настройки Handy не завершилась.", "Проверьте автоматический откат и повторите анализ."),
        new("HANDY_RESTORE_FAILED", true, false, true, "Восстановление настроек Handy не подтверждено.", "Не запускайте диктовку; проверьте backup и hashes вручную."),
        new("HANDY_RUNNING", true, true, true, "Handy запущен и удерживает настройки.", "Закройте Handy перед применением или восстановлением."),
        new("HANDY_POSTPROCESS_CONTRACT_UNSUPPORTED", true, false, true, "Контракт постобработки Handy не поддерживается.", "Не включайте перевод до обновления интеграции."),
        new("HANDY_SILENT_FALLBACK_UNRESOLVED", true, false, true, "Handy может вставить исходный текст при сбое перевода.", "Примените fail-closed патч или примите ограничение."),
        new("HOTKEY_CONFLICT", true, false, true, "Горячие клавиши обычной и переводной диктовки совпадают.", "Выберите отдельную комбинацию для переводной диктовки."),
        new("HOTKEY_CONFLICT_ALT_SPACE", true, false, true, "Alt+Space конфликтует с системным меню окна.", "Выберите другую комбинацию только после явного подтверждения владельца."),

        new("EDGE_NOT_FOUND", true, false, true, "Microsoft Edge Stable не найден.", "Установите Edge Stable для изолированного web-провайдера."),
        new("WEB_PROVIDER_DISABLED", true, false, true, "Google Translate Web отключён политикой.", "Включите провайдер явно и проверьте kill switch."),
        new("WEB_RUNTIME_POLICY_INVALID", true, false, true, "Политика изолированного браузера недействительна.", "Восстановите headless non-persistent конфигурацию Edge."),
        new("WEB_BROWSER_LAUNCH_FAILED", true, true, true, "Не удалось запустить изолированный Edge.", "Проверьте Edge Stable и файлы упакованного browser runtime."),
        new("WEB_BROWSER_CRASHED", true, true, true, "Изолированный Edge завершился аварийно.", "Перезапустите web-провайдер и повторите."),
        new("WEB_PAGE_LOAD_FAILED", true, true, true, "Страница Google Translate не загрузилась.", "Проверьте сеть и повторите."),
        new("WEB_SERVICE_UNAVAILABLE", true, true, true, "Google Translate Web временно недоступен.", "Повторите после восстановления сервиса."),
        new("WEB_CONSENT_REQUIRED", true, false, true, "Google Translate требует ручного согласия.", "Откройте диагностический запуск и выполните разрешённое ручное действие."),
        new("WEB_CAPTCHA_REQUIRED", true, false, true, "Google Translate показал CAPTCHA.", "Остановите перевод; решать или обходить CAPTCHA автоматически запрещено."),
        new("WEB_UNUSUAL_TRAFFIC", true, false, true, "Google сообщил о необычном трафике.", "Остановите провайдер и разберите ограничение вручную."),
        new("WEB_SIGN_IN_ATTENTION_REQUIRED", true, false, true, "Страница Google требует ручного внимания или входа.", "Не используйте учётные данные; остановите запрос и проверьте страницу."),
        new("WEB_INPUT_STRATEGY_INVALID", true, false, true, "Стратегия ввода Google Translate не разрешена.", "Восстановите единственную production-стратегию browser_input."),
        new("WEB_LANGUAGE_CONTROLS_UNVERIFIED", true, false, true, "Не удалось подтвердить языки ru → en на странице.", "Не принимайте результат; обновите поддерживаемую DOM-стратегию."),
        new("WEB_LAYOUT_AMBIGUOUS", true, false, true, "Разметка Google Translate неоднозначна.", "Не принимайте результат; обновите локаторы."),
        new("WEB_ORIGIN_MISMATCH", true, false, true, "Открыт неожиданный origin web-провайдера.", "Закройте контекст и повторите только на consumer-странице Google Translate."),
        new("WEB_SOURCE_LAYOUT_UNSUPPORTED", true, false, true, "Поле исходного текста не распознано однозначно.", "Обновите DOM-стратегию web-провайдера."),
        new("WEB_TARGET_LAYOUT_UNSUPPORTED", true, false, true, "Целевая панель перевода не распознана однозначно.", "Обновите DOM-стратегию web-провайдера."),
        new("WEB_SOURCE_READBACK_MISMATCH", true, true, true, "Страница приняла другой исходный текст.", "Повторите после сброса изолированного контекста."),
        new("WEB_SOURCE_ACCEPTANCE_TIMEOUT", true, true, true, "Страница не подтвердила исходный текст до deadline.", "Сбросьте изолированный контекст и повторите."),
        new("WEB_RESULT_AMBIGUOUS", true, false, true, "На странице найдено несколько основных результатов.", "Не вставляйте текст; обновите строгий локатор результата."),
        new("WEB_RESULT_WITNESS_MISMATCH", true, false, true, "Независимый свидетель не подтвердил результат.", "Не вставляйте текст; сохраните безопасную запись прогона."),
        new("WEB_STALE_RESULT", true, true, true, "Получен результат предыдущего поколения.", "Сбросьте изолированный контекст и повторите."),
        new("WEB_WITNESS_TARGET_MISSING", true, false, true, "Свидетель не нашёл целевую панель.", "Обновите независимую стратегию provenance."),
        new("WEB_WITNESS_TARGET_AMBIGUOUS", true, false, true, "Свидетель нашёл несколько целевых панелей.", "Не принимайте результат; обновите независимую стратегию."),
        new("WEB_WITNESS_RESULT_MISSING", true, false, true, "Свидетель не нашёл основной перевод.", "Не принимайте результат; обновите независимую стратегию."),
        new("WEB_WITNESS_RESULT_AMBIGUOUS", true, false, true, "Свидетель нашёл несколько основных переводов.", "Не принимайте результат; обновите независимую стратегию."),

        new("LOCAL_PROVIDER_DISABLED", true, false, true, "Локальный переводчик отключён.", "Включите его явно, если хотите использовать локальный маршрут."),
        new("LOCAL_API_UNAVAILABLE", true, false, true, "Chromium Translator API недоступен.", "Проверьте поддерживаемый Edge/Chrome и расширение."),
        new("LOCAL_LANGUAGE_PAIR_UNAVAILABLE", true, false, true, "Локальная пара ru → en недоступна.", "Используйте другой явно выбранный провайдер."),
        new("LOCAL_LANGUAGE_PACK_REQUIRED", true, true, true, "Требуется локальный языковой пакет.", "Запустите явную инициализацию локального переводчика."),
        new("LOCAL_LANGUAGE_PACK_DOWNLOAD_FAILED", true, true, true, "Языковой пакет не загрузился.", "Повторите явную инициализацию при доступной сети."),
        new("LOCAL_INITIALIZATION_FAILED", true, true, true, "Локальный переводчик не инициализирован.", "Проверьте расширение и повторите инициализацию."),

        // Legacy 0.3 codes remain catalogued so old diagnostics stay interpretable.
        new("CHROME_NOT_FOUND", true, false, true, "Google Chrome не найден.", "Установите Chrome 138+ для Windows."),
        new("CHROME_VERSION_UNSUPPORTED", true, false, true, "Версия Chrome не поддерживает встроенный переводчик.", "Обновите Chrome."),
        new("TRANSLATOR_API_UNAVAILABLE", true, false, true, "Встроенный переводчик Chrome недоступен.", "Проверьте версию Chrome и страницу подготовки расширения."),
        new("LANGUAGE_PAIR_UNAVAILABLE", true, false, true, "Пара языков недоступна.", "Выберите поддерживаемую пару после проверки в Chrome."),
        new("LANGUAGE_PACK_DOWNLOAD_REQUIRED", false, true, true, "Требуется загрузка языкового пакета Chrome.", "Откройте подготовку расширения и нажмите инициализацию."),
        new("LANGUAGE_PACK_DOWNLOAD_FAILED", true, true, true, "Загрузка языкового пакета не завершилась.", "Повторите подготовку при доступной сети."),
        new("TRANSLATOR_INITIALIZATION_FAILED", true, true, true, "Переводчик Chrome не инициализирован.", "Повторите подготовку расширения."),
        new("GOOGLE_TRANSLATE_WEB_TAB_UNAVAILABLE", true, true, true, "Вкладка Google Translate Web недоступна.", "Откройте диагностику провайдера и повторите."),
        new("GOOGLE_TRANSLATE_WEB_MANUAL_GATE", true, false, true, "Google Translate требует ручного действия.", "Проверьте вкладку Google Translate Web в Edge."),
        new("GOOGLE_TRANSLATE_WEB_UNSUPPORTED_LAYOUT", true, false, true, "Страница Google Translate изменилась или не поддерживается.", "Обновите расширение или переключите провайдер вручную."),
        new("GOOGLE_TRANSLATE_WEB_STALE_CONTENT_SCRIPT", true, true, true, "Вкладка Google Translate использует старый код расширения.", "Перезагрузите вкладку Google Translate Web и повторите."),
        new("GOOGLE_TRANSLATE_WEB_STALE_RESULT", true, true, true, "Получен устаревший web-результат.", "Повторите диктовку."),
        new("GOOGLE_TRANSLATE_WEB_SOURCE_READBACK_MISMATCH", true, true, true, "Google Translate не принял исходный текст.", "Повторите после обновления вкладки Google Translate Web."),
        new("GOOGLE_TRANSLATE_WEB_ORIGIN_MISMATCH", true, false, true, "Вкладка перевода открыта не на ожидаемом origin.", "Закройте вкладку провайдера и повторите."),
        new("EXTENSION_NOT_INSTALLED", true, false, true, "Расширение Chrome не установлено.", "Загрузите папку расширения в chrome://extensions."),
        new("EXTENSION_NOT_CONNECTED", true, true, true, "Расширение Chrome не подключено к мосту.", "Запустите Chrome и проверьте расширение."),
        new("NATIVE_HOST_NOT_REGISTERED", true, false, true, "Native Messaging host не зарегистрирован.", "Запустите установщик от текущего пользователя."),
        new("IPC_AUTH_FAILED", true, false, true, "Расширение не прошло проверку origin.", "Проверьте ID расширения и регистрацию host."),
        new("IPC_PROTOCOL_MISMATCH", true, false, true, "Версия IPC-протокола не совпадает.", "Обновите оба компонента."),
        new("IPC_MESSAGE_TOO_LARGE", true, false, true, "IPC-сообщение слишком большое.", "Сократите текст."),
        new("BRIDGE_PORT_CONFLICT", true, true, true, "Локальный порт занят.", "Выберите другой порт в настройках."),
        new("BRIDGE_AUTH_FAILED", true, false, true, "Неверный локальный токен.", "Скопируйте актуальный ключ из настроек моста в Handy."),
        new("HTTP_ADMISSION_FULL", true, true, true, "Лимит параллельных HTTP-запросов исчерпан.", "Дождитесь завершения текущего запроса."),
        new("HTTP_HEADERS_TOO_LARGE", true, false, true, "HTTP-заголовки превышают безопасный лимит.", "Исправьте локальный клиент Handy."),
        new("INVALID_REQUEST", true, false, true, "Неверный запрос к мосту.", "Проверьте модель, prompt и endpoint в Handy."),
        new("EMPTY_SOURCE_TEXT", true, false, true, "Пустой текст не переводится.", "Повторите диктовку."),
        new("INPUT_TOO_LARGE", true, false, true, "Текст слишком большой для одного запроса.", "Сократите фрагмент."),
        new("QUEUE_FULL", true, true, true, "Очередь перевода заполнена.", "Подождите завершения предыдущих переводов."),
        new("TRANSLATION_TIMEOUT", true, true, true, "Перевод не завершился вовремя.", "Повторите после восстановления Chrome."),
        new("TRANSLATION_CANCELLED", true, false, true, "Перевод отменён.", "Повторите диктовку при необходимости."),
        new("TRANSLATION_EMPTY_RESULT", true, true, true, "Chrome вернул пустой перевод.", "Повторите перевод или проверьте языковой пакет."),
        new("TRANSLATION_PARTIAL_RESULT", true, true, true, "Получен неполный перевод.", "Повторите перевод."),
        new("TRANSLATION_STALE_RESULT", true, false, true, "Получен устаревший результат.", "Повторите перевод."),
        new("PROVIDER_PROVENANCE_MISMATCH", true, false, true, "Ответ пришёл не от выбранного провайдера.", "Обновите расширение и повторите проверку."),
        new("PLACEHOLDER_INTEGRITY_FAILED", true, false, true, "Защищённые фрагменты повреждены.", "Сократите или переформулируйте текст."),
        new("INSERTION_BLOCKED", true, false, true, "Вставка заблокирована политикой безопасности.", "Откройте журнал состояния и повторите."),
        new("SUPPORT_BUNDLE_CONTENT_REJECTED", true, false, false, "Диагностическая запись отклонена фильтром конфиденциальности.", "Экспортируйте только очищенный support bundle."),
        new("CONFIGURATION_INVALID", true, false, true, "Конфигурация моста недействительна.", "Восстановите последнюю корректную конфигурацию."),
        new("INTERNAL_ERROR", true, true, true, "Внутренняя ошибка моста.", "Экспортируйте пакет диагностики без текстов диктовки.")
    ];

    public static IReadOnlyDictionary<string, ErrorDefinition> All { get; } =
        new ReadOnlyDictionary<string, ErrorDefinition>(Definitions.ToDictionary(x => x.Code, x => x));

    public static ErrorDefinition Get(string code) =>
        All.TryGetValue(code, out var definition) ? definition : All["INTERNAL_ERROR"];
}
