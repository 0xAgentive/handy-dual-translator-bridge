using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using HandyLocalChromeTranslatorBridge.Acceptance;
using HandyLocalChromeTranslatorBridge.Core;

namespace HandyLocalChromeTranslatorBridge.App;

internal sealed partial class SettingsForm : Form
{
    private readonly BridgePaths _paths;
    private readonly BridgeConfig _config;
    private readonly string _token;
    private readonly TranslationCoordinator _coordinator;
    private readonly OpenAiCompatServer _server;
    private readonly SafeLogger _logger;
    private readonly ProductReadinessTracker _readiness;
    private readonly AcceptanceRuntime _acceptanceRuntime;
    private static readonly Color CanvasColor = Color.FromArgb(250, 251, 252);
    private static readonly Color TextColor = Color.FromArgb(24, 32, 45);
    private static readonly Color MutedTextColor = Color.FromArgb(91, 101, 117);
    private static readonly Color PrimaryColor = Color.FromArgb(16, 107, 216);
    private static readonly Color SuccessColor = Color.FromArgb(39, 145, 95);
    private static readonly Color SuccessSurfaceColor = Color.FromArgb(242, 250, 246);
    private static readonly Color AttentionSurfaceColor = Color.FromArgb(255, 248, 235);

    private readonly Label _globalStatus = NewStatusLabel();
    private readonly Label _bridgeStatus = NewStatusLabel();
    private readonly Label _webProviderStatus = NewStatusLabel();
    private readonly Label _localProviderStatus = NewStatusLabel();
    private readonly Label _handyGateStatus = NewStatusLabel();
    private readonly Label _hotkeyGateStatus = NewStatusLabel();
    private readonly Label _failClosedGateStatus = NewStatusLabel();
    private readonly Label _rollbackStatus = NewStatusLabel();
    private readonly Label _heroTitle = new();
    private readonly Label _heroDescription = new();
    private readonly Label _startupState = new();
    private readonly Label _hotkeySummary = new();
    private readonly Label _systemSummary = new();
    private readonly Label _issueTitle = new();
    private readonly Label _issueDescription = new();
    private readonly Label _handyEndpointStatus = new();
    private readonly PictureBox _heroIcon = new();
    private readonly RadioButton _webProviderChoice = new();
    private readonly RadioButton _localProviderChoice = new();
    private readonly ComboBox _providerSelector = new();
    private readonly CheckBox _startupToggle = new();
    private readonly Panel _heroPanel = new();
    private readonly Panel _webProviderPanel = new();
    private readonly Panel _localProviderPanel = new();
    private readonly Panel _issuePanel = new();
    private readonly Panel _handySetupPanel = new();
    private readonly Panel _advancedPanel = new();
    private readonly Panel _mainView = new();
    private readonly Panel _acceptanceHost = new();
    private readonly TextBox _handyPath = new();
    private readonly TextBox _hotkey = new();
    private readonly CheckBox _applyHotkey = new();
    private readonly TextBox _handyPlanText = new();
    private readonly Button _applyHandyButton;
    private readonly Button _restoreHandyButton;
    private readonly Button _quickCheckButton;
    private readonly Button _issueButton;
    private readonly Button _advancedToggle;
    private readonly Button _changeHotkeyButton;
    private readonly Button _checkHandyEndpointButton;
    private readonly WindowsStartupRegistration _startupRegistration;
    private OwnerAcceptanceWizard? _acceptanceWizard;
    private HandyConfigurationPlan? _handyPlan;
    private CancellationTokenSource? _operation;
    private bool _refreshingControls;
    private bool _endpointVerified;
    private bool _basicSetupComplete;
    private bool _basicSetupProbeStarted;
    private const string HandyPlanPlaceholder =
        "После шага 1 здесь появится точный список изменений. До подтверждения ничего не будет применено.";

    public SettingsForm(
        BridgePaths paths,
        BridgeConfig config,
        string token,
        TranslationCoordinator coordinator,
        OpenAiCompatServer server,
        SafeLogger logger,
        ProductReadinessTracker readiness,
        AcceptanceRuntime acceptanceRuntime)
    {
        _paths = paths;
        _config = config;
        _token = token;
        _coordinator = coordinator;
        _server = server;
        _logger = logger;
        _readiness = readiness;
        _acceptanceRuntime = acceptanceRuntime;

        Text = "Handy Dual Translator";
        Width = 1180;
        Height = 900;
        MinimumSize = new Size(940, 720);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 10F, FontStyle.Regular, GraphicsUnit.Point);
        BackColor = CanvasColor;
        ForeColor = TextColor;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;

        _startupRegistration = new WindowsStartupRegistration(Application.ExecutablePath);

        _applyHandyButton = Button("2. Применить настройки", ApplyHandyConfiguration);
        _applyHandyButton.Enabled = false;
        _restoreHandyButton = Button("Восстановить резервную копию", RestoreHandyConfiguration);
        _quickCheckButton = PrimaryButton("Проверить перевод", PrimaryAction);
        _issueButton = Button("Исправить", PrimaryAction);
        _advancedToggle = Button("Показать дополнительные настройки", ToggleAdvanced);
        _changeHotkeyButton = Button("Изменить", ShowHotkeyEditor);
        _checkHandyEndpointButton = Button("3. Проверить связь с Handy", CheckEndpointFromUi);

        ConfigureHandyControls();
        ConfigureProviderChoices();
        ConfigureStartupToggle();
        BuildShell();
        RefreshStatus();
        Shown += async (_, _) => await RestoreBasicSetupStateAsync();
    }

    public void RefreshStatus()
    {
        var runtime = _coordinator.Snapshot;
        var product = _readiness.Snapshot;
        var selected = runtime.Providers.TryGetValue(_config.SelectedProvider, out var selectedProvider)
            ? selectedProvider.Readiness
            : "unknown";
        var globalReady = _server.IsRunning && selected == "ready" && product.RequiredUserFlowGatesPass;

        _refreshingControls = true;
        try
        {
            _webProviderChoice.Checked = _config.SelectedProvider == BridgeConstants.GoogleTranslateWebProviderId;
            _localProviderChoice.Checked = _config.SelectedProvider == BridgeConstants.ChromiumLocalProviderId;
            _webProviderPanel.BackColor = _webProviderChoice.Checked ? Color.FromArgb(242, 247, 255) : Color.White;
            _localProviderPanel.BackColor = _localProviderChoice.Checked ? Color.FromArgb(242, 247, 255) : Color.White;
            _startupToggle.Checked = _startupRegistration.IsEnabled;
        }
        finally
        {
            _refreshingControls = false;
        }

        _startupState.Text = _startupToggle.Checked ? "Включено" : "Выключено";
        _startupState.ForeColor = _startupToggle.Checked ? SuccessColor : MutedTextColor;
        _hotkeySummary.Text = DisplayHotkey(_config.Handy.TranslatedHotkeyEffective ?? _config.Handy.TranslatedHotkeyRequested ?? "alt+space");

        if (globalReady)
        {
            SetHero(
                "Готово к работе",
                _startupToggle.Checked
                    ? "Перевод включён и запустится вместе с Windows."
                    : "Перевод включён. Автозапуск сейчас выключен.",
                SuccessSurfaceColor,
                "\uE930",
                SuccessColor,
                "Проверить перевод");
            _systemSummary.Text = "Все системы работают нормально.";
            _systemSummary.ForeColor = SuccessColor;
            _issuePanel.Visible = false;
            _globalStatus.Text = "Готово: весь пользовательский путь подтверждён.";
            _globalStatus.ForeColor = SuccessColor;
        }
        else if (!_server.IsRunning)
        {
            SetHero(
                "Приложение остановлено",
                "Локальная служба перевода не отвечает.",
                Color.FromArgb(255, 241, 241),
                "\uE711",
                Color.FromArgb(177, 45, 45),
                "Повторить проверку");
            SetIssue("Приложение не запущено", "Перезапустите Handy Dual Translator и повторите проверку.", "Повторить");
            _systemSummary.Text = "Требуется перезапуск приложения.";
            _systemSummary.ForeColor = Color.DarkRed;
            _globalStatus.Text = "Не готово: локальная служба остановлена.";
            _globalStatus.ForeColor = Color.DarkRed;
        }
        else if (selected != "ready")
        {
            SetHero(
                "Почти готово",
                "Безопасная проверка займёт меньше минуты.",
                AttentionSurfaceColor,
                "\uE946",
                PrimaryColor,
                "Проверить перевод");
            SetIssue(
                "Переводчик ещё не проверен",
                "Запустите безопасную проверку на короткой тестовой фразе.",
                "Проверить сейчас");
            _systemSummary.Text = "Ожидается первая проверка переводчика.";
            _systemSummary.ForeColor = Color.FromArgb(164, 105, 0);
            _globalStatus.Text = "Почти готово: выбранный переводчик ещё не проверен.";
            _globalStatus.ForeColor = Color.FromArgb(164, 105, 0);
        }
        else if (_basicSetupComplete)
        {
            SetHero(
                "Подключение завершено",
                "Выбранный переводчик и связь с Handy проверены.",
                SuccessSurfaceColor,
                "\uE930",
                SuccessColor,
                "Проверить перевод");
            _systemSummary.Text = "Переводчик и подключение Handy работают.";
            _systemSummary.ForeColor = SuccessColor;
            _issuePanel.Visible = false;
            _globalStatus.Text = "Базовое подключение завершено. Физическая release-приёмка не выполнялась.";
            _globalStatus.ForeColor = SuccessColor;
        }
        else
        {
            SetHero(
                "Нужно завершить настройку",
                "Переводчик готов. Осталось подключить Handy.",
                AttentionSurfaceColor,
                "\uE946",
                PrimaryColor,
                "Завершить настройку");
            SetIssue(
                "Подключение к Handy не подтверждено",
                "Пройдите понятную пошаговую проверку в этом же окне.",
                "Завершить настройку");
            _systemSummary.Text = "Переводчик работает; требуется проверка Handy.";
            _systemSummary.ForeColor = Color.FromArgb(164, 105, 0);
            _globalStatus.Text = "Требуется действие: завершите проверку Handy.";
            _globalStatus.ForeColor = Color.FromArgb(164, 105, 0);
        }

        _bridgeStatus.Text =
            $"Listener: {(_server.IsRunning ? "pass" : "fail")}\r\n" +
            $"Endpoint: {_server.BaseUrl}\r\n" +
            $"Model: {_config.Bridge.ModelId}\r\n" +
            $"Selected provider: {ProviderDisplayName(_config.SelectedProvider)} ({selected})\r\n" +
            $"Queue: {runtime.QueueDepth}; last error: {runtime.LastErrorCode ?? "нет"}";
        _webProviderStatus.Text = FriendlyProviderStatus(runtime, BridgeConstants.GoogleTranslateWebProviderId);
        _localProviderStatus.Text = FriendlyProviderStatus(runtime, BridgeConstants.ChromiumLocalProviderId);
        _handyGateStatus.Text = FriendlyHandyStatus(product, _handyPlan);
        _hotkeyGateStatus.Text = product.TranslatedHotkeyGate switch
        {
            ReadinessGateState.Pass => "Горячая клавиша настроена и подтверждена реальным тестом.",
            ReadinessGateState.Fail => "Горячая клавиша не прошла проверку. Выберите другую комбинацию.",
            _ => $"Ожидается проверка комбинации {DisplayHotkey(_config.Handy.TranslatedHotkeyEffective ?? _config.Handy.TranslatedHotkeyRequested ?? "alt+space")}."
        };
        _failClosedGateStatus.Text = product.FailClosedProven switch
        {
            ReadinessGateState.Pass => "Защита подтверждена: при ошибке непереведённый текст не вставляется.",
            ReadinessGateState.Fail => "Защита не прошла проверку; вставка остаётся заблокированной.",
            _ => "Безопасная остановка ещё не подтверждена расширенной проверкой."
        };

        if (globalReady || _basicSetupComplete)
        {
            _handySetupPanel.Visible = false;
        }

        try
        {
            var receipt = HandyTransactionReceiptStore.Load(_paths.HandyTransactionReceiptPath);
            _restoreHandyButton.Enabled = receipt is not null;
            _rollbackStatus.Text = receipt is null
                ? "Активной транзакции Handy для отката нет."
                : $"Доступен backup от {receipt.AppliedAtUtc:O}\r\n{receipt.BackupPath}\r\noriginal: {receipt.OriginalSha256}\r\napplied: {receipt.AppliedSha256}";
        }
        catch (BridgeException exception)
        {
            _restoreHandyButton.Enabled = false;
            _rollbackStatus.Text = $"Receipt отклонён: {exception.ErrorCode}";
        }
    }

    private Control BuildBridgePage()
    {
        ConfigureProviderSelector();
        var layout = NewPageLayout();
        AddRow(layout, "Состояние", _bridgeStatus);
        AddRow(layout, "Endpoint Handy", ValueWithCopy(_server.BaseUrl));
        AddRow(layout, "Model ID", ValueWithCopy(_config.Bridge.ModelId));
        AddRow(layout, "Prompt", ValueWithCopy("${output}"));
        AddRow(layout, "API key", TokenValueWithCopy());
        AddRow(layout, "Провайдер", _providerSelector);
        AddRow(layout, "Fallback", new Label { Text = "Отключён; автоматическое переключение запрещено.", AutoSize = true });
        return layout;
    }

    private Control BuildWebPage()
    {
        var layout = NewPageLayout();
        AddRow(layout, "Runtime", _webProviderStatus);
        AddRow(layout, "Маршрут", new Label
        {
            AutoSize = true,
            MaximumSize = new Size(680, 0),
            Text = "Установленный Edge Stable, канал msedge, headless, non-persistent context. Главный профиль, cookies и аккаунт не импортируются."
        });
        var actions = NewActions();
        actions.Controls.Add(Button("Запустить и проверить synthetic phrase", () => InitializeAndTestProvider(BridgeConstants.GoogleTranslateWebProviderId)));
        actions.Controls.Add(Button("Сбросить изолированный runtime", () => ResetProvider(BridgeConstants.GoogleTranslateWebProviderId)));
        AddRow(layout, "Действия", actions);
        return layout;
    }

    private Control BuildLocalPage()
    {
        var layout = NewPageLayout();
        AddRow(layout, "Runtime", _localProviderStatus);
        AddRow(layout, "Конфиденциальность", new Label
        {
            AutoSize = true,
            MaximumSize = new Size(680, 0),
            Text = "Перевод выполняется Chromium Translator API. Языковой пакет может потребовать явной загрузки; автоматическое переключение на web отключено."
        });
        var actions = NewActions();
        actions.Controls.Add(Button("Инициализировать по явному действию", () => InitializeAndTestProvider(BridgeConstants.ChromiumLocalProviderId)));
        AddRow(layout, "Действия", actions);
        return layout;
    }

    private Control BuildHandyPage()
    {
        _handyPath.Text = HandyEnvironment.SettingsPath;
        _handyPath.Width = 560;
        _hotkey.Text = NormalizeHotkey(_config.Handy.TranslatedHotkeyEffective ?? _config.Handy.TranslatedHotkeyRequested ?? "Alt+Space");
        _hotkey.Width = 180;
        _applyHotkey.Text = "Включить hotkey в транзакцию";
        _applyHotkey.Checked = true;
        _applyHotkey.AutoSize = true;
        _handyPlanText.Multiline = true;
        _handyPlanText.ReadOnly = true;
        _handyPlanText.ScrollBars = ScrollBars.Both;
        _handyPlanText.WordWrap = false;
        _handyPlanText.Dock = DockStyle.Fill;
        _handyPlanText.MinimumSize = new Size(600, 240);

        var layout = NewPageLayout();
        AddRow(layout, "Gate", _handyGateStatus);
        var pathPanel = NewActions();
        pathPanel.Controls.Add(_handyPath);
        pathPanel.Controls.Add(Button("Выбрать...", BrowseHandySettings));
        AddRow(layout, "settings_store.json", pathPanel);
        var hotkeyPanel = NewActions();
        hotkeyPanel.Controls.Add(_hotkey);
        hotkeyPanel.Controls.Add(_applyHotkey);
        AddRow(layout, "Translated hotkey", hotkeyPanel);
        var actions = NewActions();
        actions.Controls.Add(Button("1. Анализ / dry-run", AnalyzeHandyConfiguration));
        actions.Controls.Add(_applyHandyButton);
        actions.Controls.Add(Button("Проверить endpoint", CheckEndpointFromUi));
        AddRow(layout, "Транзакция", actions);
        AddRow(layout, "Точный план", _handyPlanText);
        return layout;
    }

    private Control BuildHotkeyPage()
    {
        var layout = NewPageLayout();
        AddRow(layout, "Gate", _hotkeyGateStatus);
        AddRow(layout, "Правило", ReadOnlyText(
            "Первый кандидат — Alt+Space через native binding transcribe_with_post_process. PASS требует ровно одну translated recording, " +
            "отсутствие системного меню и ordinary recording, сохранение target focus и отсутствие дублей от key repeat. " +
            "Интерфейс не помечает тест пройденным автоматически."));
        AddRow(layout, "Действие", Button("Показать чек-лист реального теста", ShowHotkeyChecklist));
        return layout;
    }

    private Control BuildFailClosedPage()
    {
        var layout = NewPageLayout();
        AddRow(layout, "Gate", _failClosedGateStatus);
        AddRow(layout, "Обязательные отказы", ReadOnlyText(
            "web timeout; consent/CAPTCHA/unusual traffic; web unavailable; local language pack missing; extension/native-host disconnect; " +
            "cancellation; invalid result/protected-span failure. Для каждого случая: 0 вставок и 0 русского fallback."));
        AddRow(layout, "Состояние", ReadOnlyText(
            "Конфигурация policy=block не является доказательством. Gate станет pass только после реальных failure tests на точных установленных bytes."));
        return layout;
    }

    private Control BuildPrivacyPage()
    {
        var layout = NewPageLayout();
        AddRow(layout, "Web", ReadOnlyText(
            "Текст передаётся consumer-странице Google Translate только выбранным web-провайдером. Контекст отдельный, headless и non-persistent."));
        AddRow(layout, "Local", ReadOnlyText("Chromium Local обрабатывает текст в локальном Translator API; возможна загрузка языкового пакета."));
        AddRow(layout, "Журналы", ReadOnlyText(
            "Обычные logs и support bundle не содержат transcript, translation, audio, tokens, cookies, browser profile data или clipboard contents."));
        return layout;
    }

    private Control BuildDiagnosticsPage()
    {
        var layout = NewPageLayout();
        var actions = NewActions();
        actions.Controls.Add(Button("Экспорт redacted support bundle", ExportSupportBundle));
        actions.Controls.Add(Button("Owner Acceptance Wizard", ShowAcceptanceWizard));
        actions.Controls.Add(Button("Открыть журнал", () => OpenPath(_logger.LogPath)));
        actions.Controls.Add(Button("Открыть папку данных", () => OpenPath(_paths.DataDirectory)));
        AddRow(layout, "Действия", actions);
        AddRow(layout, "Примечание", ReadOnlyText(
            "Перед экспортом показывается privacy preview. Небезопасные строки отклоняются, а raw log в архив не включается."));
        return layout;
    }

    internal void ShowAcceptanceWizard()
    {
        if (_acceptanceWizard is { IsDisposed: false })
        {
            _mainView.Visible = false;
            _acceptanceHost.Visible = true;
            _acceptanceHost.BringToFront();
            _acceptanceWizard.Show();
            return;
        }
        _acceptanceWizard = new OwnerAcceptanceWizard(
            _paths,
            _config,
            _token,
            _coordinator,
            _server,
            _logger,
            _readiness,
            _acceptanceRuntime,
            SetAcceptanceHostMinimized)
        {
            TopLevel = false,
            FormBorderStyle = FormBorderStyle.None,
            Dock = DockStyle.Fill
        };
        _acceptanceWizard.FormClosed += (_, _) =>
        {
            _acceptanceHost.Controls.Clear();
            _acceptanceHost.Visible = false;
            _mainView.Visible = true;
            _mainView.BringToFront();
            _acceptanceWizard = null;
            RefreshStatus();
        };
        _acceptanceHost.Controls.Clear();
        _acceptanceHost.Controls.Add(_acceptanceWizard);
        _mainView.Visible = false;
        _acceptanceHost.Visible = true;
        _acceptanceHost.BringToFront();
        _acceptanceWizard.Show();
    }

    private void SetAcceptanceHostMinimized(bool minimized)
    {
        WindowState = minimized ? FormWindowState.Minimized : FormWindowState.Normal;
        if (!minimized)
        {
            Show();
            Activate();
        }
    }

    private Control BuildInstallationPage()
    {
        var layout = NewPageLayout();
        AddRow(layout, "Приложение", ValueWithOpen(AppContext.BaseDirectory));
        AddRow(layout, "Данные", ValueWithOpen(_paths.DataDirectory));
        AddRow(layout, "Откат Handy", _rollbackStatus);
        var actions = NewActions();
        actions.Controls.Add(_restoreHandyButton);
        actions.Controls.Add(Button("Открыть руководство по откату", () => OpenPath(Path.Combine(AppContext.BaseDirectory, "ROLLBACK_RU.md"))));
        AddRow(layout, "Действия", actions);
        return layout;
    }

    private void ConfigureProviderSelector()
    {
        _providerSelector.DropDownStyle = ComboBoxStyle.DropDownList;
        _providerSelector.Items.Add("Google Translate — web в изолированном Edge");
        _providerSelector.Items.Add("Chromium Local Translator");
        _providerSelector.SelectedIndex = _config.SelectedProvider == BridgeConstants.ChromiumLocalProviderId ? 1 : 0;
        _providerSelector.SelectedIndexChanged += (_, _) =>
        {
            var selected = _providerSelector.SelectedIndex == 1
                ? BridgeConstants.ChromiumLocalProviderId
                : BridgeConstants.GoogleTranslateWebProviderId;
            if (_config.SelectedProvider == selected)
            {
                return;
            }

            var previous = _config.SelectedProvider;
            _config.SelectedProvider = selected;
            try
            {
                BridgeConfig.SaveAtomic(_paths.ConfigPath, _config);
                RefreshStatus();
            }
            catch (Exception exception)
            {
                _config.SelectedProvider = previous;
                _providerSelector.SelectedIndex = previous == BridgeConstants.ChromiumLocalProviderId ? 1 : 0;
                ShowError("Не удалось сохранить выбор провайдера", exception);
            }
        };
    }

    private async void InitializeAndTestProvider(string providerId)
    {
        await RunOperationAsync(async cancellationToken =>
        {
            await _coordinator.InitializeProviderAsync(providerId, cancellationToken);
            var outcome = await _coordinator.SelfTestProviderAsync(providerId, cancellationToken);
            if (!outcome.Success)
            {
                throw new BridgeException(outcome.ErrorCode ?? "INTERNAL_ERROR", "Provider self-test failed.");
            }

            RecordSuccessfulProviderSelfTest(providerId, outcome);
        });
    }

    private void RecordSuccessfulProviderSelfTest(string providerId, TranslationOutcome outcome)
    {
        if (providerId != BridgeConstants.GoogleTranslateWebProviderId)
        {
            return;
        }

        var provenance = outcome.Provenance;
        if (provenance is null ||
            provenance.ProviderId != BridgeConstants.GoogleTranslateWebProviderId ||
            provenance.TransportRoute != _config.GoogleTranslateWeb.TransportRoute ||
            provenance.ContextPolicy != _config.GoogleTranslateWeb.ContextPolicy ||
            provenance.ManualGateState != "clear" ||
            string.IsNullOrWhiteSpace(provenance.GenerationId))
        {
            throw new BridgeException(
                "PROVIDER_PROVENANCE_MISMATCH",
                "Successful Google Translate Web self-test did not contain the required isolated-route provenance.");
        }

        var previous = _config.GoogleTranslateWeb.RouteEvidenceId;
        _config.GoogleTranslateWeb.RouteEvidenceId =
            $"interactive-self-test/{BridgeConstants.ProductVersion}/{provenance.GenerationId}";
        try
        {
            BridgeConfig.SaveAtomic(_paths.ConfigPath, _config);
        }
        catch
        {
            _config.GoogleTranslateWeb.RouteEvidenceId = previous;
            throw;
        }
    }

    private async void ResetProvider(string providerId)
    {
        await RunOperationAsync(async cancellationToken =>
        {
            await _coordinator.ResetProviderAsync(providerId, cancellationToken);
            MessageBox.Show("Изолированный runtime сброшен.", "Провайдер", MessageBoxButtons.OK, MessageBoxIcon.Information);
        });
    }

    private async Task RunOperationAsync(Func<CancellationToken, Task> operation)
    {
        if (_operation is not null)
        {
            MessageBox.Show("Дождитесь завершения текущей операции.", BridgeConstants.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        _operation = new CancellationTokenSource(TimeSpan.FromSeconds(65));
        UseWaitCursor = true;
        try
        {
            await operation(_operation.Token);
        }
        catch (Exception exception)
        {
            ShowError("Операция не завершена", exception);
        }
        finally
        {
            UseWaitCursor = false;
            _operation.Dispose();
            _operation = null;
            RefreshStatus();
        }
    }

    private void BrowseHandySettings()
    {
        using var dialog = new OpenFileDialog
        {
            Filter = "Handy settings_store.json|settings_store.json|JSON files|*.json",
            FileName = "settings_store.json",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _handyPath.Text = dialog.FileName;
            _handyPlan = null;
            _applyHandyButton.Enabled = false;
            _applyHandyButton.Text = "2. Применить настройки";
            _handyPlanText.Text = HandyPlanPlaceholder;
            ResetBasicSetupState();
            RefreshStatus();
        }
    }

    private void AnalyzeHandyConfiguration()
    {
        try
        {
            ResetBasicSetupState();
            _ = AnalyzeHandyConfigurationCore();
            RefreshStatus();
        }
        catch (Exception exception)
        {
            _handyPlan = null;
            _applyHandyButton.Enabled = false;
            try
            {
                _readiness.RecordHandyAnalysis(detected: false);
            }
            catch (Exception)
            {
            }
            _handyPlanText.Text = exception is BridgeException bridge
                ? $"Проверка не завершена. {ErrorCatalog.Get(bridge.ErrorCode).UserMessageRu}\r\nКод: {bridge.ErrorCode}"
                : "Проверка не завершена. Укажите файл settings_store.json и повторите шаг 1.";
            ResetBasicSetupState();
            RefreshStatus();
        }
    }

    private HandyConfigurationPlan AnalyzeHandyConfigurationCore()
    {
        var plan = HandyConfigurationTransaction.Analyze(BuildHandyRequest());
        _readiness.RecordHandyAnalysis(detected: true, plan.OriginalSha256);
        _handyPlan = plan;
        _applyHandyButton.Enabled = plan.CanApply && plan.Changes.Count > 0;
        _applyHandyButton.Text = plan.Changes.Count == 0
            ? "2. Уже настроено"
            : plan.CanApply ? "2. Применить настройки" : "2. Недоступно";
        _handyPlanText.Text = BuildFriendlyHandyPlan(plan);
        return plan;
    }

    private void ResetBasicSetupState()
    {
        _endpointVerified = false;
        _basicSetupComplete = false;
        _handyEndpointStatus.Text = "Ещё не проверено.";
        _handyEndpointStatus.ForeColor = MutedTextColor;
        _checkHandyEndpointButton.Text = "3. Проверить связь с Handy";
        _checkHandyEndpointButton.Enabled = true;
    }

    private void UpdateBasicSetupCompletion()
    {
        _basicSetupComplete = _endpointVerified &&
                              _handyPlan is { CanApply: true } &&
                              _handyPlan.Changes.Count == 0;
        if (_basicSetupComplete)
        {
            _handyEndpointStatus.Text = "Связь проверена. Базовое подключение завершено.";
            _handyEndpointStatus.ForeColor = SuccessColor;
            _checkHandyEndpointButton.Text = "3. Связь проверена";
            _checkHandyEndpointButton.Enabled = false;
            _handySetupPanel.Visible = false;
        }
        else if (_endpointVerified)
        {
            _handyEndpointStatus.Text = "Связь работает. Сначала завершите шаг 2.";
            _handyEndpointStatus.ForeColor = Color.FromArgb(164, 105, 0);
            _checkHandyEndpointButton.Text = "3. Сначала шаг 2";
            _checkHandyEndpointButton.Enabled = false;
        }

        RefreshStatus();
    }

    private async Task RestoreBasicSetupStateAsync()
    {
        if (_basicSetupProbeStarted || IsDisposed)
        {
            return;
        }

        _basicSetupProbeStarted = true;
        ResetBasicSetupState();
        _checkHandyEndpointButton.Text = "Проверяем подключение…";
        _checkHandyEndpointButton.Enabled = false;
        try
        {
            var plan = AnalyzeHandyConfigurationCore();
            if (!plan.CanApply || plan.Changes.Count != 0)
            {
                _checkHandyEndpointButton.Text = plan.CanApply
                    ? "3. Сначала завершите шаг 2"
                    : "3. Недоступно";
                _checkHandyEndpointButton.Enabled = false;
                RefreshStatus();
                return;
            }

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await CheckEndpointAsync(timeout.Token);
            _endpointVerified = true;
            UpdateBasicSetupCompletion();
        }
        catch
        {
            ResetBasicSetupState();
            RefreshStatus();
        }
    }

    private async void ApplyHandyConfiguration()
    {
        if (_handyPlan is null || !_handyPlan.CanApply)
        {
            MessageBox.Show("Сначала выполните применимый dry-run.", "Handy", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (File.Exists(_paths.HandyTransactionReceiptPath))
        {
            MessageBox.Show("Сначала восстановите или разберите предыдущую транзакцию Handy.", "Handy", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var confirmation = new StringBuilder();
        confirmation.AppendLine("Будут изменены установленные настройки Handy.");
        confirmation.AppendLine("Handy должен быть полностью закрыт.");
        confirmation.AppendLine();
        confirmation.AppendLine($"Файл: {_handyPlan.SettingsPath}");
        confirmation.AppendLine($"Изменений: {_handyPlan.Changes.Count}");
        confirmation.AppendLine("Перед записью будет создан byte-exact backup с ACL текущего пользователя.");
        confirmation.AppendLine("Продолжить?");
        if (MessageBox.Show(
                confirmation.ToString(),
                "Подтверждение транзакции Handy",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes)
        {
            return;
        }

        HandyConfigurationApplyResult? applied = null;
        var previousHotkey = _config.Handy.TranslatedHotkeyEffective;
        var requestedHotkey = _applyHotkey.Checked ? NormalizeHotkey(_hotkey.Text) : null;
        try
        {
            using var endpointTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await CheckEndpointAsync(endpointTimeout.Token);
            var request = BuildHandyRequest();
            applied = HandyConfigurationTransaction.Apply(request, _handyPlan);
            await CheckEndpointAsync(endpointTimeout.Token);

            if (requestedHotkey is not null)
            {
                _config.Handy.TranslatedHotkeyEffective = requestedHotkey;
                BridgeConfig.SaveAtomic(_paths.ConfigPath, _config);
            }
            HandyTransactionReceiptStore.Save(
                _paths.HandyTransactionReceiptPath,
                applied,
                previousHotkey,
                requestedHotkey);
            _readiness.RecordHandyConfiguration(applied.AppliedSha256, requestedHotkey is not null);
            _ = AnalyzeHandyConfigurationCore();
            _endpointVerified = true;
            UpdateBasicSetupCompletion();
            MessageBox.Show(
                $"Настройки применены и проверены чтением.\r\nBackup: {applied.BackupPath}\r\n\r\nHotkey и вставка ещё не считаются протестированными.",
                "Handy",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (Exception applyError)
        {
            if (applied is not null)
            {
                try
                {
                    HandyConfigurationTransaction.Restore(
                        applied.SettingsPath,
                        applied.BackupPath,
                        applied.OriginalSha256,
                        applied.AppliedSha256);
                    _readiness.RecordRestore();
                    _config.Handy.TranslatedHotkeyEffective = previousHotkey;
                    BridgeConfig.SaveAtomic(_paths.ConfigPath, _config);
                    if (File.Exists(_paths.HandyTransactionReceiptPath))
                    {
                        HandyTransactionReceiptStore.ArchiveRestored(_paths.HandyTransactionReceiptPath);
                    }
                }
                catch (Exception restoreError)
                {
                    applyError = new BridgeException(
                        "HANDY_RESTORE_FAILED",
                        "Handy setup failed and rollback could not be fully verified.",
                        new AggregateException(applyError, restoreError));
                }
            }
            ResetBasicSetupState();
            ShowError("Настройка Handy не завершена", applyError);
        }
        finally
        {
            RefreshStatus();
        }
    }

    private void RestoreHandyConfiguration()
    {
        try
        {
            var receipt = HandyTransactionReceiptStore.Load(_paths.HandyTransactionReceiptPath)
                          ?? throw new BridgeException("HANDY_RESTORE_FAILED", "Нет активного receipt для восстановления.");
            if (MessageBox.Show(
                    $"Handy должен быть закрыт. Восстановить byte-exact backup?\r\n{receipt.BackupPath}",
                    "Откат Handy",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                return;
            }

            var restored = HandyConfigurationTransaction.Restore(
                receipt.SettingsPath,
                receipt.BackupPath,
                receipt.OriginalSha256,
                receipt.AppliedSha256);
            _readiness.RecordRestore();
            _config.Handy.TranslatedHotkeyEffective = receipt.PreviousTranslatedHotkey;
            BridgeConfig.SaveAtomic(_paths.ConfigPath, _config);
            HandyTransactionReceiptStore.ArchiveRestored(_paths.HandyTransactionReceiptPath);
            _handyPlan = null;
            _applyHandyButton.Enabled = false;
            ResetBasicSetupState();
            MessageBox.Show(
                $"Настройки Handy восстановлены byte-exact.\r\nPre-restore backup: {restored.PreRestoreBackupPath}",
                "Откат Handy",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (Exception exception)
        {
            ShowError("Откат Handy не завершён", exception);
        }
        finally
        {
            RefreshStatus();
        }
    }

    private HandyConfigurationRequest BuildHandyRequest()
    {
        var hotkey = _applyHotkey.Checked ? NormalizeHotkey(_hotkey.Text) : null;
        return new HandyConfigurationRequest(
            _handyPath.Text,
            _server.BaseUrl,
            _token,
            BridgeConstants.SelectedModelId,
            effectiveTranslatedHotkey: hotkey);
    }

    private async void CheckEndpointFromUi()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        _checkHandyEndpointButton.Text = "Проверяем подключение…";
        _checkHandyEndpointButton.Enabled = false;
        try
        {
            _ = _handyPlan ?? AnalyzeHandyConfigurationCore();
            await CheckEndpointAsync(timeout.Token);
            _endpointVerified = true;
            UpdateBasicSetupCompletion();
        }
        catch (Exception exception)
        {
            _endpointVerified = false;
            _basicSetupComplete = false;
            _handyEndpointStatus.Text = exception is BridgeException bridge
                ? $"Связь не подтверждена: {ErrorCatalog.Get(bridge.ErrorCode).UserMessageRu} Код: {bridge.ErrorCode}"
                : "Связь не подтверждена. Перезапустите приложение и повторите шаг 3.";
            _handyEndpointStatus.ForeColor = Color.FromArgb(177, 45, 45);
            _checkHandyEndpointButton.Text = "3. Повторить проверку";
            _checkHandyEndpointButton.Enabled = true;
            RefreshStatus();
        }
    }

    private async Task CheckEndpointAsync(CancellationToken cancellationToken)
    {
        using var handler = new SocketsHttpHandler { UseProxy = false };
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{_server.BaseUrl}/models");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new BridgeException("BRIDGE_AUTH_FAILED", $"Endpoint self-test returned HTTP {(int)response.StatusCode}.");
        }
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var models = System.Text.Json.Nodes.JsonNode.Parse(body)?["data"]?.AsArray();
        if (models is null || !models.OfType<System.Text.Json.Nodes.JsonObject>()
                .Any(model => model["id"]?.GetValue<string>() == BridgeConstants.SelectedModelId))
        {
            throw new BridgeException("HANDY_POSTPROCESS_CONTRACT_UNSUPPORTED", "Endpoint model response is missing the selected-provider model.");
        }
    }

    private void ShowHotkeyChecklist()
    {
        MessageBox.Show(
            "Реальный тест выполняется только в авторизованной системной фазе:\r\n\r\n" +
            "1. Target app остаётся в фокусе.\r\n" +
            "2. Alt+Space не открывает системное меню.\r\n" +
            "3. Запускается ровно одна translated recording.\r\n" +
            "4. Ordinary Space не запускается одновременно и остаётся неизменённым.\r\n" +
            "5. Key repeat не создаёт дубли.\r\n" +
            "6. Вставка происходит ровно один раз.",
            "Hotkey E2E",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }

    private void ExportSupportBundle()
    {
        try
        {
            var preview = SupportBundle.CreatePreview(_paths);
            if (MessageBox.Show(
                    preview.ToUserTextRu() + "\r\n\r\nСоздать пакет?",
                    "Предпросмотр диагностики",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Information) != DialogResult.Yes)
            {
                return;
            }
            var path = SupportBundle.Export(_paths, _config, _coordinator.Snapshot);
            MessageBox.Show($"Пакет диагностики создан:\r\n{path}", "Диагностика", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception exception)
        {
            ShowError("Экспорт диагностики не завершён", exception);
        }
    }

    private static TableLayoutPanel NewPageLayout()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            ColumnCount = 2,
            RowCount = 0,
            Padding = new Padding(14)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return layout;
    }

    private static FlowLayoutPanel NewActions() => new()
    {
        AutoSize = true,
        Dock = DockStyle.Fill,
        WrapContents = true
    };

    private static TabPage Page(string title, Control content)
    {
        var page = new TabPage(title) { Padding = new Padding(3) };
        page.Controls.Add(content);
        return page;
    }

    private static void AddRow(TableLayoutPanel layout, string caption, Control value)
    {
        var row = layout.RowCount++;
        layout.RowStyles.Add(new RowStyle(value is TextBox { Multiline: true } ? SizeType.Percent : SizeType.AutoSize,
            value is TextBox { Multiline: true } ? 100 : 0));
        layout.Controls.Add(new Label
        {
            Text = caption,
            AutoSize = true,
            Padding = new Padding(0, 7, 12, 7)
        }, 0, row);
        value.Dock = DockStyle.Fill;
        value.Margin = new Padding(3, 4, 3, 8);
        layout.Controls.Add(value, 1, row);
    }

    private static Label NewStatusLabel() => new()
    {
        AutoSize = true,
        MaximumSize = new Size(720, 0)
    };

    private static Control ReadOnlyText(string text) => new Label
    {
        Text = text,
        AutoSize = true,
        MaximumSize = new Size(700, 0)
    };

    private static Control ValueWithCopy(string value, string buttonText = "Копировать")
    {
        var panel = NewActions();
        panel.Controls.Add(new TextBox { Text = value, ReadOnly = true, Width = 480 });
        panel.Controls.Add(Button(buttonText, () => Clipboard.SetText(value)));
        return panel;
    }

    private Control TokenValueWithCopy()
    {
        var panel = NewActions();
        panel.Controls.Add(new TextBox { Text = "[локальный секрет — скрыт]", ReadOnly = true, Width = 480 });
        panel.Controls.Add(Button("Скопировать ключ", () => ClipboardSecretLease.CopyWithWarning(this, _token)));
        return panel;
    }

    private static Control ValueWithOpen(string value)
    {
        var panel = NewActions();
        panel.Controls.Add(new TextBox { Text = value, ReadOnly = true, Width = 480 });
        panel.Controls.Add(Button("Открыть", () => OpenPath(value)));
        return panel;
    }

    private static Button Button(string text, Action action)
    {
        var button = new Button
        {
            Text = text,
            AutoSize = true,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.White,
            ForeColor = TextColor,
            Padding = new Padding(10, 4, 10, 4),
            MinimumSize = new Size(0, 34),
            UseVisualStyleBackColor = false
        };
        button.FlatAppearance.BorderColor = Color.FromArgb(202, 210, 221);
        button.FlatAppearance.BorderSize = 1;
        button.Click += (_, _) => action();
        return button;
    }

    private static string ProviderStatus(RuntimeSnapshot snapshot, string providerId)
    {
        if (!snapshot.Providers.TryGetValue(providerId, out var provider))
        {
            return "readiness: unknown";
        }
        return $"readiness: {provider.Readiness}; latency: {provider.WarmLatencyMs?.ToString() ?? "not_evaluated"} ms; " +
               $"last error: {provider.LastErrorCode ?? "нет"}\r\nprivacy: {provider.PrivacyBehavior}\r\nsetup: {provider.SetupRequirements}";
    }

    private static string ProviderDisplayName(string providerId) =>
        providerId == BridgeConstants.ChromiumLocalProviderId
            ? "Chromium Local Translator"
            : "Google Translate Web";

    private static string NormalizeHotkey(string value) =>
        HandyHotkeyBinding.Parse(value).Canonical;

    private static void OpenPath(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            MessageBox.Show($"Путь не найден: {path}", BridgeConstants.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    private static void ShowError(string title, Exception exception)
    {
        var message = exception is BridgeException bridge
            ? $"{ErrorCatalog.Get(bridge.ErrorCode).UserMessageRu}\r\nКод: {bridge.ErrorCode}"
            : exception.Message;
        MessageBox.Show(message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _operation?.Cancel();
        if (_acceptanceWizard is { IsDisposed: false })
        {
            _acceptanceWizard.Close();
        }
        _heroIcon.Image?.Dispose();
        base.OnFormClosed(e);
    }
}
