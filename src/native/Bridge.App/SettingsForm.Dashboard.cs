using HandyLocalChromeTranslatorBridge.Core;

namespace HandyLocalChromeTranslatorBridge.App;

internal sealed partial class SettingsForm
{
    private void BuildShell()
    {
        _mainView.Dock = DockStyle.Fill;
        _mainView.AutoScroll = true;
        _mainView.BackColor = CanvasColor;
        _mainView.Controls.Add(BuildDashboard());

        _acceptanceHost.Dock = DockStyle.Fill;
        _acceptanceHost.BackColor = CanvasColor;
        _acceptanceHost.Visible = false;

        Controls.Add(_mainView);
        Controls.Add(_acceptanceHost);
        _mainView.BringToFront();
    }

    private Control BuildDashboard()
    {
        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 0,
            Padding = new Padding(34, 22, 34, 30),
            BackColor = CanvasColor
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        AddDashboardRow(content, BuildBrandHeader(), new Padding(0, 0, 0, 14));
        AddDashboardRow(content, BuildHero(), new Padding(0, 0, 0, 20));
        AddDashboardRow(content, SectionHeading(
            "Источник перевода",
            "Выберите, где переводить диктовку. Автоматическое переключение отключено."), new Padding(0, 0, 0, 14));
        AddDashboardRow(content, BuildProviderChoices(), new Padding(0, 0, 0, 20));
        AddDashboardRow(content, Divider(), Padding.Empty);
        AddDashboardRow(content, BuildStartupRow(), Padding.Empty);
        AddDashboardRow(content, Divider(), Padding.Empty);
        AddDashboardRow(content, BuildHotkeyRow(), Padding.Empty);
        AddDashboardRow(content, Divider(), Padding.Empty);
        AddDashboardRow(content, BuildSystemRow(), new Padding(0, 0, 0, 14));
        BuildIssuePanel();
        AddDashboardRow(content, _issuePanel, new Padding(0, 0, 0, 16));

        _handySetupPanel.Dock = DockStyle.Fill;
        _handySetupPanel.AutoSize = true;
        _handySetupPanel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _handySetupPanel.BackColor = Color.White;
        _handySetupPanel.BorderStyle = BorderStyle.FixedSingle;
        _handySetupPanel.Padding = new Padding(20, 18, 20, 18);
        _handySetupPanel.Visible = false;
        _handySetupPanel.Controls.Add(BuildHandySetupContent());
        AddDashboardRow(content, _handySetupPanel, new Padding(0, 0, 0, 16));

        _advancedToggle.FlatStyle = FlatStyle.Flat;
        _advancedToggle.FlatAppearance.BorderColor = Color.FromArgb(215, 220, 228);
        _advancedToggle.FlatAppearance.BorderSize = 1;
        _advancedToggle.BackColor = Color.White;
        _advancedToggle.ForeColor = TextColor;
        _advancedToggle.Font = new Font(Font, FontStyle.Bold);
        _advancedToggle.Height = 48;
        _advancedToggle.Dock = DockStyle.Fill;
        _advancedToggle.TextAlign = ContentAlignment.MiddleLeft;
        _advancedToggle.Padding = new Padding(14, 0, 14, 0);
        AddDashboardRow(content, _advancedToggle, new Padding(0, 0, 0, 8));

        _advancedPanel.Dock = DockStyle.Fill;
        _advancedPanel.AutoSize = true;
        _advancedPanel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _advancedPanel.BackColor = Color.White;
        _advancedPanel.Padding = new Padding(0, 4, 0, 0);
        _advancedPanel.Visible = false;
        _advancedPanel.Controls.Add(BuildAdvancedContent());
        AddDashboardRow(content, _advancedPanel, Padding.Empty);

        AddDashboardRow(content, new Label
        {
            Text = $"Версия {BridgeConstants.ProductVersion}",
            AutoSize = true,
            ForeColor = MutedTextColor,
            Font = new Font("Segoe UI", 9F, FontStyle.Regular),
            Margin = Padding.Empty
        }, new Padding(0, 10, 0, 0));

        return content;
    }

    private Control BuildBrandHeader()
    {
        var layout = new TableLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var icon = new PictureBox
        {
            Image = Icon.ExtractAssociatedIcon(Application.ExecutablePath)?.ToBitmap() ?? SystemIcons.Application.ToBitmap(),
            SizeMode = PictureBoxSizeMode.Zoom,
            Size = new Size(34, 34),
            Margin = new Padding(0, 2, 12, 0)
        };
        var text = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        text.Controls.Add(new Label
        {
            Text = "Handy Dual Translator",
            AutoSize = true,
            Font = new Font(Font.FontFamily, 15F, FontStyle.Bold),
            ForeColor = TextColor,
            Margin = Padding.Empty
        });
        text.Controls.Add(new Label
        {
            Text = "Перевод диктовки с русского на английский",
            AutoSize = true,
            ForeColor = MutedTextColor,
            Margin = new Padding(0, 3, 0, 0)
        });
        layout.Controls.Add(icon, 0, 0);
        layout.Controls.Add(text, 1, 0);
        return layout;
    }

    private Control BuildHero()
    {
        _heroPanel.Dock = DockStyle.Fill;
        _heroPanel.Height = 126;
        _heroPanel.Padding = new Padding(20);
        _heroPanel.BackColor = SuccessSurfaceColor;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = Padding.Empty
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 74));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _heroIcon.Size = new Size(52, 52);
        _heroIcon.SizeMode = PictureBoxSizeMode.Zoom;
        _heroIcon.Margin = new Padding(0, 10, 18, 0);

        var copy = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 1,
            RowCount = 2,
            Margin = Padding.Empty,
            Padding = new Padding(0, 6, 18, 0)
        };
        _heroTitle.AutoSize = true;
        _heroTitle.Font = new Font(Font.FontFamily, 20F, FontStyle.Bold);
        _heroTitle.ForeColor = TextColor;
        _heroTitle.Margin = Padding.Empty;
        _heroDescription.AutoSize = true;
        _heroDescription.Font = new Font(Font.FontFamily, 11F, FontStyle.Regular);
        _heroDescription.ForeColor = MutedTextColor;
        _heroDescription.MaximumSize = new Size(620, 0);
        _heroDescription.Margin = new Padding(0, 8, 0, 0);
        copy.Controls.Add(_heroTitle, 0, 0);
        copy.Controls.Add(_heroDescription, 0, 1);

        _quickCheckButton.Anchor = AnchorStyles.Right;
        _quickCheckButton.MinimumSize = new Size(190, 46);
        _quickCheckButton.Margin = new Padding(8, 18, 0, 18);
        layout.Controls.Add(_heroIcon, 0, 0);
        layout.Controls.Add(copy, 1, 0);
        layout.Controls.Add(_quickCheckButton, 2, 0);
        _heroPanel.Controls.Add(layout);
        return _heroPanel;
    }

    private Control BuildProviderChoices()
    {
        ConfigureProviderPanel(
            _webProviderPanel,
            _webProviderChoice,
            "Google Translate Web — онлайн",
            "Рекомендуется. Онлайн в отдельном защищённом Edge.");
        ConfigureProviderPanel(
            _localProviderPanel,
            _localProviderChoice,
            "Chromium Local — локально",
            "Без интернета; нужен поддерживаемый Chromium.");

        var layout = new TableLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        _webProviderPanel.Margin = new Padding(0, 0, 8, 0);
        _localProviderPanel.Margin = new Padding(8, 0, 0, 0);
        layout.Controls.Add(_webProviderPanel, 0, 0);
        layout.Controls.Add(_localProviderPanel, 1, 0);
        return layout;
    }

    private void ConfigureProviderPanel(Panel panel, RadioButton choice, string title, string description)
    {
        panel.Dock = DockStyle.Fill;
        panel.Height = 88;
        panel.Padding = new Padding(16, 11, 16, 10);
        panel.BackColor = Color.White;
        panel.BorderStyle = BorderStyle.None;
        panel.Paint += (_, args) =>
        {
            using var pen = new Pen(
                choice.Checked ? PrimaryColor : Color.FromArgb(202, 210, 221),
                choice.Checked ? 2F : 1F);
            args.Graphics.DrawRectangle(pen, 0, 0, panel.ClientSize.Width - 1, panel.ClientSize.Height - 1);
        };

        choice.Text = title;
        choice.AutoSize = true;
        choice.Font = new Font(Font, FontStyle.Bold);
        choice.ForeColor = TextColor;
        choice.Margin = Padding.Empty;

        var explanation = new Label
        {
            Text = description,
            AutoSize = true,
            ForeColor = MutedTextColor,
            MaximumSize = new Size(410, 0),
            Margin = new Padding(28, 7, 0, 0)
        };
        var stack = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Margin = Padding.Empty
        };
        stack.Controls.Add(choice);
        stack.Controls.Add(explanation);
        panel.Controls.Add(stack);
        choice.CheckedChanged += (_, _) => panel.Invalidate();
        panel.Click += (_, _) => choice.Checked = true;
        explanation.Click += (_, _) => choice.Checked = true;
    }

    private Control BuildStartupRow()
    {
        var trailing = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Anchor = AnchorStyles.Right,
            Margin = Padding.Empty
        };
        _startupState.AutoSize = true;
        _startupState.Font = new Font(Font, FontStyle.Bold);
        _startupState.Margin = new Padding(0, 6, 12, 0);
        _startupToggle.Text = "Запускать";
        _startupToggle.AutoSize = true;
        _startupToggle.Margin = new Padding(0, 5, 0, 0);
        trailing.Controls.Add(_startupState);
        trailing.Controls.Add(_startupToggle);
        return BuildSettingRow(
            "Запускать вместе с Windows",
            "Приложение стартует после входа в систему и остаётся в области уведомлений.",
            trailing);
    }

    private Control BuildHotkeyRow()
    {
        var trailing = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Anchor = AnchorStyles.Right,
            Margin = Padding.Empty
        };
        _hotkeySummary.AutoSize = true;
        _hotkeySummary.BackColor = Color.FromArgb(239, 246, 255);
        _hotkeySummary.ForeColor = PrimaryColor;
        _hotkeySummary.Font = new Font(Font, FontStyle.Bold);
        _hotkeySummary.Padding = new Padding(16, 8, 16, 8);
        _hotkeySummary.Margin = new Padding(0, 0, 10, 0);
        _changeHotkeyButton.Margin = Padding.Empty;
        trailing.Controls.Add(_hotkeySummary);
        trailing.Controls.Add(_changeHotkeyButton);
        return BuildSettingRow(
            "Горячая клавиша перевода",
            "Нажмите после диктовки — перевод вставится в активное окно.",
            trailing);
    }

    private Control BuildSystemRow()
    {
        _systemSummary.AutoSize = true;
        _systemSummary.Font = new Font(Font, FontStyle.Bold);
        _systemSummary.MaximumSize = new Size(430, 0);
        return BuildSettingRow(
            "Состояние",
            "Текст диктовки и перевода не сохраняется.",
            _systemSummary);
    }

    private Control BuildSettingRow(string title, string description, Control trailing)
    {
        var row = new TableLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Padding(16, 13, 16, 13),
            Margin = Padding.Empty,
            BackColor = Color.White
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var copy = new TableLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = Padding.Empty
        };
        copy.Controls.Add(new Label
        {
            Text = title,
            AutoSize = true,
            Font = new Font(Font, FontStyle.Bold),
            ForeColor = TextColor,
            Margin = Padding.Empty
        }, 0, 0);
        copy.Controls.Add(new Label
        {
            Text = description,
            AutoSize = true,
            ForeColor = MutedTextColor,
            MaximumSize = new Size(640, 0),
            Margin = new Padding(0, 5, 20, 0)
        }, 0, 1);
        trailing.Anchor = AnchorStyles.Right;
        row.Controls.Add(copy, 0, 0);
        row.Controls.Add(trailing, 1, 0);
        return row;
    }

    private void BuildIssuePanel()
    {
        _issuePanel.Dock = DockStyle.Fill;
        _issuePanel.AutoSize = true;
        _issuePanel.Padding = new Padding(18, 14, 18, 14);
        _issuePanel.BackColor = AttentionSurfaceColor;

        var layout = new TableLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var copy = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        _issueTitle.AutoSize = true;
        _issueTitle.Font = new Font(Font, FontStyle.Bold);
        _issueTitle.ForeColor = TextColor;
        _issueDescription.AutoSize = true;
        _issueDescription.ForeColor = MutedTextColor;
        _issueDescription.MaximumSize = new Size(680, 0);
        _issueDescription.Margin = new Padding(0, 5, 12, 0);
        copy.Controls.Add(_issueTitle, 0, 0);
        copy.Controls.Add(_issueDescription, 0, 1);
        _issueButton.Anchor = AnchorStyles.Right;
        layout.Controls.Add(copy, 0, 0);
        layout.Controls.Add(_issueButton, 1, 0);
        _issuePanel.Controls.Add(layout);
    }

    private Control BuildAdvancedContent()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 0,
            Padding = Padding.Empty,
            BackColor = CanvasColor
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AddAdvancedSection(layout, "Переводчики", BuildProviderAdvancedSection());
        AddAdvancedSection(layout, "Безопасность и готовность", BuildSafetyAdvancedSection());
        AddAdvancedSection(layout, "Технические сведения", BuildTechnicalAdvancedSection());
        AddAdvancedSection(layout, "Диагностика и восстановление", BuildDiagnosticsAdvancedSection());
        return layout;
    }

    private Control BuildHandySetupContent()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 0,
            Margin = Padding.Empty,
            BackColor = Color.White
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        AddDashboardRow(layout, SectionHeading(
            "Подключение к Handy",
            "Выполните три шага по порядку. До вашего подтверждения приложение ничего не изменит."),
            new Padding(0, 0, 0, 14));

        _handyGateStatus.Dock = DockStyle.Fill;
        _handyGateStatus.Padding = new Padding(14, 11, 14, 11);
        _handyGateStatus.BackColor = Color.FromArgb(239, 246, 255);
        _handyGateStatus.ForeColor = Color.FromArgb(34, 75, 125);
        AddDashboardRow(layout, _handyGateStatus, new Padding(0, 0, 0, 12));

        var pathPanel = NewActions();
        pathPanel.Controls.Add(_handyPath);
        pathPanel.Controls.Add(Button("Выбрать файл...", BrowseHandySettings));
        pathPanel.Controls.Add(Button("1. Найти и проверить Handy", AnalyzeHandyConfiguration));
        AddDashboardRow(layout, BuildSetupStep(
            "Шаг 1",
            "Найти Handy",
            "Проверим текущие настройки и покажем план без изменений.",
            pathPanel), new Padding(0, 0, 0, 10));

        var hotkeyPanel = NewActions();
        hotkeyPanel.Controls.Add(_hotkey);
        hotkeyPanel.Controls.Add(_applyHotkey);
        hotkeyPanel.Controls.Add(_applyHandyButton);
        var stepTwo = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            Margin = Padding.Empty
        };
        stepTwo.Controls.Add(hotkeyPanel, 0, 0);
        stepTwo.Controls.Add(_handyPlanText, 0, 1);
        AddDashboardRow(layout, BuildSetupStep(
            "Шаг 2",
            "Применить понятный план",
            "Выберите горячую клавишу, изучите план и подтвердите изменение.",
            stepTwo), new Padding(0, 0, 0, 10));

        _handyEndpointStatus.Text = "Ещё не проверено.";
        _handyEndpointStatus.AutoSize = true;
        _handyEndpointStatus.ForeColor = MutedTextColor;
        _handyEndpointStatus.Margin = new Padding(0, 0, 0, 8);
        var endpointActions = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            Margin = Padding.Empty
        };
        endpointActions.Controls.Add(_handyEndpointStatus, 0, 0);
        endpointActions.Controls.Add(_checkHandyEndpointButton, 0, 1);
        AddDashboardRow(layout, BuildSetupStep(
            "Шаг 3",
            "Проверить подключение",
            "Убедимся, что Handy видит локальную службу перевода.",
            endpointActions), Padding.Empty);
        return layout;
    }

    private static Control BuildSetupStep(string step, string title, string description, Control content)
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Padding(16, 13, 16, 14),
            BackColor = CanvasColor,
            Margin = Padding.Empty
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 78));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.Controls.Add(new Label
        {
            Text = step,
            AutoSize = true,
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
            ForeColor = PrimaryColor,
            Margin = new Padding(0, 2, 12, 0)
        }, 0, 0);
        var body = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 3,
            Margin = Padding.Empty
        };
        body.Controls.Add(new Label
        {
            Text = title,
            AutoSize = true,
            Font = new Font("Segoe UI", 10.5F, FontStyle.Bold),
            ForeColor = TextColor,
            Margin = Padding.Empty
        }, 0, 0);
        body.Controls.Add(new Label
        {
            Text = description,
            AutoSize = true,
            ForeColor = MutedTextColor,
            Margin = new Padding(0, 4, 0, 8)
        }, 0, 1);
        content.Dock = DockStyle.Fill;
        content.Margin = Padding.Empty;
        body.Controls.Add(content, 0, 2);
        layout.Controls.Add(body, 1, 0);
        return layout;
    }

    private Control BuildProviderAdvancedSection()
    {
        var layout = NewAdvancedGrid();
        AddAdvancedRow(layout, "Google Translate Web", _webProviderStatus);
        AddAdvancedRow(layout, "Chromium Local", _localProviderStatus);
        var actions = NewActions();
        actions.Controls.Add(Button("Проверить онлайн-перевод", () => InitializeAndTestProvider(BridgeConstants.GoogleTranslateWebProviderId)));
        actions.Controls.Add(Button("Проверить локальный перевод", () => InitializeAndTestProvider(BridgeConstants.ChromiumLocalProviderId)));
        actions.Controls.Add(Button("Перезапустить онлайн-модуль", () => ResetProvider(BridgeConstants.GoogleTranslateWebProviderId)));
        AddAdvancedRow(layout, "Действия", actions);
        return layout;
    }

    private Control BuildSafetyAdvancedSection()
    {
        var layout = NewAdvancedGrid();
        AddAdvancedRow(layout, "Общее состояние", _globalStatus);
        AddAdvancedRow(layout, "Горячая клавиша", _hotkeyGateStatus);
        AddAdvancedRow(layout, "Защита при ошибке", _failClosedGateStatus);
        AddAdvancedRow(layout, "Конфиденциальность", ReadOnlyText(
            "Онлайн-перевод использует отдельный временный Edge без доступа к вашему профилю. Локальный режим работает через Chromium Translator API. Журналы не содержат текст диктовки или перевода."));
        var actions = NewActions();
        actions.Controls.Add(Button("Показать чек-лист горячей клавиши", ShowHotkeyChecklist));
        AddAdvancedRow(layout, "Проверка", actions);
        return layout;
    }

    private Control BuildTechnicalAdvancedSection()
    {
        var layout = NewAdvancedGrid();
        AddAdvancedRow(layout, "Служба", _bridgeStatus);
        AddAdvancedRow(layout, "Адрес для Handy", ValueWithCopy(_server.BaseUrl));
        AddAdvancedRow(layout, "Модель", ValueWithCopy(_config.Bridge.ModelId));
        AddAdvancedRow(layout, "Шаблон", ValueWithCopy("$" + "{output}"));
        AddAdvancedRow(layout, "Локальный ключ", TokenValueWithCopy());
        AddAdvancedRow(layout, "Резервный провайдер", ReadOnlyText("Отключён: при ошибке приложение не вставляет непереведённый текст."));
        return layout;
    }

    private Control BuildDiagnosticsAdvancedSection()
    {
        var layout = NewAdvancedGrid();
        var actions = NewActions();
        actions.Controls.Add(Button("Расширенная проверка", ShowAcceptanceWizard));
        actions.Controls.Add(Button("Экспорт диагностики", ExportSupportBundle));
        actions.Controls.Add(Button("Открыть журнал", () => OpenPath(_logger.LogPath)));
        actions.Controls.Add(Button("Открыть папку данных", () => OpenPath(_paths.DataDirectory)));
        AddAdvancedRow(layout, "Диагностика", actions);
        AddAdvancedRow(layout, "Приложение", ValueWithOpen(AppContext.BaseDirectory));
        AddAdvancedRow(layout, "Резервная копия Handy", _rollbackStatus);
        var rollbackActions = NewActions();
        rollbackActions.Controls.Add(_restoreHandyButton);
        rollbackActions.Controls.Add(Button("Открыть руководство", () => OpenPath(Path.Combine(AppContext.BaseDirectory, "ROLLBACK_RU.md"))));
        AddAdvancedRow(layout, "Восстановление", rollbackActions);
        return layout;
    }

    private void ConfigureHandyControls()
    {
        _handyPath.Text = HandyEnvironment.SettingsPath;
        _handyPath.Width = 500;
        _hotkey.Text = NormalizeHotkey(_config.Handy.TranslatedHotkeyEffective ?? _config.Handy.TranslatedHotkeyRequested ?? "alt+space");
        _hotkey.Width = 180;
        _applyHotkey.Text = "Применить эту комбинацию";
        _applyHotkey.Checked = true;
        _applyHotkey.AutoSize = true;
        _handyPlanText.Multiline = true;
        _handyPlanText.ReadOnly = true;
        _handyPlanText.ScrollBars = ScrollBars.Vertical;
        _handyPlanText.WordWrap = true;
        _handyPlanText.MinimumSize = new Size(620, 120);
        _handyPlanText.Margin = new Padding(0, 8, 0, 0);
        _handyPlanText.Text = HandyPlanPlaceholder;
    }

    private void ConfigureProviderChoices()
    {
        _webProviderChoice.CheckedChanged += (_, _) =>
        {
            if (_webProviderChoice.Checked)
            {
                SelectProvider(BridgeConstants.GoogleTranslateWebProviderId);
            }
        };
        _localProviderChoice.CheckedChanged += (_, _) =>
        {
            if (_localProviderChoice.Checked)
            {
                SelectProvider(BridgeConstants.ChromiumLocalProviderId);
            }
        };
    }

    private void ConfigureStartupToggle()
    {
        _startupToggle.CheckedChanged += (_, _) =>
        {
            if (_refreshingControls)
            {
                return;
            }

            try
            {
                _startupRegistration.SetEnabled(_startupToggle.Checked);
                RefreshStatus();
            }
            catch (Exception exception)
            {
                ShowError("Не удалось изменить автозапуск", exception);
                RefreshStatus();
            }
        };
    }

    private void SelectProvider(string providerId)
    {
        if (_refreshingControls || _config.SelectedProvider == providerId)
        {
            return;
        }

        var previous = _config.SelectedProvider;
        _config.SelectedProvider = providerId;
        try
        {
            BridgeConfig.SaveAtomic(_paths.ConfigPath, _config);
            RefreshStatus();
        }
        catch (Exception exception)
        {
            _config.SelectedProvider = previous;
            ShowError("Не удалось сохранить способ перевода", exception);
            RefreshStatus();
        }
    }

    private void PrimaryAction()
    {
        if (_basicSetupComplete)
        {
            InitializeAndTestProvider(_config.SelectedProvider);
            return;
        }

        var runtime = _coordinator.Snapshot;
        var selectedReady = runtime.Providers.TryGetValue(_config.SelectedProvider, out var provider) &&
                            provider.Readiness == "ready";
        if (selectedReady && !_readiness.Snapshot.RequiredUserFlowGatesPass)
        {
            ShowHandySetup();
            return;
        }

        InitializeAndTestProvider(_config.SelectedProvider);
    }

    private void ShowHotkeyEditor()
    {
        ShowHandySetup();
        BeginInvoke((Action)(() =>
        {
            _mainView.ScrollControlIntoView(_hotkey);
            _hotkey.Focus();
            _hotkey.SelectAll();
        }));
    }

    private void ShowHandySetup()
    {
        _handySetupPanel.Visible = true;
        _handySetupPanel.PerformLayout();
        _mainView.ScrollControlIntoView(_handySetupPanel);
    }

    private void ToggleAdvanced()
    {
        _advancedPanel.Visible = !_advancedPanel.Visible;
        _advancedToggle.Text = _advancedPanel.Visible
            ? "Скрыть дополнительные настройки"
            : "Показать дополнительные настройки";
    }

    private void SetHero(string title, string description, Color surface, string iconGlyph, Color iconColor, string action)
    {
        _heroTitle.Text = title;
        _heroDescription.Text = description;
        _heroPanel.BackColor = surface;
        _quickCheckButton.Text = action;
        var previous = _heroIcon.Image;
        _heroIcon.Image = RenderFluentIcon(iconGlyph, iconColor, 52);
        previous?.Dispose();
    }

    private static Bitmap RenderFluentIcon(string glyph, Color color, int size)
    {
        var bitmap = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.Transparent);
        graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var font = new Font("Segoe Fluent Icons", size * 0.84F, FontStyle.Regular, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(color);
        using var format = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap
        };
        graphics.DrawString(glyph, font, brush, new RectangleF(0, 0, size, size), format);
        return bitmap;
    }

    private void SetIssue(string title, string description, string action)
    {
        _issueTitle.Text = title;
        _issueDescription.Text = description;
        _issueButton.Text = action;
        _issuePanel.Visible = true;
    }

    private static Control SectionHeading(string title, string description)
    {
        var layout = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        layout.Controls.Add(new Label
        {
            Text = title,
            AutoSize = true,
            Font = new Font("Segoe UI", 13F, FontStyle.Bold),
            ForeColor = TextColor,
            Margin = Padding.Empty
        });
        layout.Controls.Add(new Label
        {
            Text = description,
            AutoSize = true,
            ForeColor = MutedTextColor,
            Margin = new Padding(0, 5, 0, 0)
        });
        return layout;
    }

    private static Control Divider() => new Panel
    {
        Dock = DockStyle.Fill,
        Height = 1,
        BackColor = Color.FromArgb(226, 230, 236),
        Margin = Padding.Empty
    };

    private static void AddDashboardRow(TableLayoutPanel layout, Control control, Padding margin)
    {
        var row = layout.RowCount++;
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        control.Dock = DockStyle.Fill;
        control.Margin = margin;
        layout.Controls.Add(control, 0, row);
    }

    private static TableLayoutPanel NewAdvancedGrid()
    {
        var layout = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Top,
            ColumnCount = 2,
            RowCount = 0,
            Padding = new Padding(12, 8, 12, 12)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 220));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return layout;
    }

    private static void AddAdvancedSection(TableLayoutPanel layout, string title, Control content)
    {
        var row = layout.RowCount++;
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var group = new GroupBox
        {
            Text = title,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            Padding = new Padding(10),
            Margin = new Padding(0, 0, 0, 10),
            Font = new Font("Segoe UI", 10F, FontStyle.Bold)
        };
        content.Font = new Font("Segoe UI", 10F, FontStyle.Regular);
        content.Dock = DockStyle.Top;
        group.Controls.Add(content);
        layout.Controls.Add(group, 0, row);
    }

    private static void AddAdvancedRow(TableLayoutPanel layout, string caption, Control value, int minimumHeight = 0)
    {
        var row = layout.RowCount++;
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var label = new Label
        {
            Text = caption,
            AutoSize = true,
            ForeColor = TextColor,
            Padding = new Padding(0, 7, 12, 7),
            Margin = new Padding(0, 2, 0, 4)
        };
        value.Dock = DockStyle.Fill;
        value.Margin = new Padding(3, 4, 3, 8);
        if (minimumHeight > 0)
        {
            value.MinimumSize = new Size(value.MinimumSize.Width, minimumHeight);
        }
        layout.Controls.Add(label, 0, row);
        layout.Controls.Add(value, 1, row);
    }

    private static Button PrimaryButton(string text, Action action)
    {
        var button = Button(text, action);
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 0;
        button.BackColor = PrimaryColor;
        button.ForeColor = Color.White;
        button.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        button.Padding = new Padding(14, 7, 14, 7);
        return button;
    }

    private static string DisplayHotkey(string value) =>
        string.Join(" + ", NormalizeHotkey(value)
            .Split('+', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Length == 1
                ? part.ToUpperInvariant()
                : char.ToUpperInvariant(part[0]) + part[1..]));

    private static string FriendlyProviderStatus(RuntimeSnapshot snapshot, string providerId)
    {
        if (!snapshot.Providers.TryGetValue(providerId, out var provider))
        {
            return "Состояние пока неизвестно.";
        }

        var online = providerId == BridgeConstants.GoogleTranslateWebProviderId;
        return provider.Readiness switch
        {
            "ready" => online
                ? "Готов. Защищённый онлайн-перевод проверен; используется отдельный временный Edge."
                : "Готов. Перевод выполняется локально через Chromium Translator.",
            "not_started" => "Ещё не проверен. Запустите короткий тест переводчика.",
            "runtime_ready_evidence_not_evaluated" => "Переводчик отвечает; завершается сохранение защищённой проверки.",
            "extension_unavailable" => "Локальный режим не подключён. Установите и запустите локальное расширение Chromium.",
            "disabled" => "Этот способ перевода выключен.",
            _ => $"Требуется внимание. Технический код: {provider.LastErrorCode ?? provider.Readiness}."
        };
    }

    private static string FriendlyHandyStatus(ProductReadinessSnapshot product, HandyConfigurationPlan? plan)
    {
        if (plan is not null)
        {
            if (!plan.CanApply)
            {
                return "Handy найден, но эта сборка не поддерживает безопасное подключение. Ни одно изменение не применено.";
            }

            return plan.Changes.Count == 0
                ? "Handy найден и уже настроен. Переходите к шагу 3."
                : "Handy найден. План готов — изучите его и переходите к шагу 2.";
        }

        return product.HandyConfigured switch
        {
            ReadinessGateState.Pass => "Handy подключён; настройки подтверждены защищённой проверкой.",
            ReadinessGateState.Fail => "Настройки Handy не прошли проверку. Ни одно изменение не применено.",
            _ when product.HandyDetected == ReadinessGateState.Pass => "Handy найден. Проверьте план и подтвердите подключение.",
            _ when product.HandyDetected == ReadinessGateState.Fail => "Handy не найден. Укажите файл settings_store.json вручную.",
            _ => "Ещё не проверено. Начните с шага 1 — текущие настройки не будут изменены."
        };
    }

    private static string BuildFriendlyHandyPlan(HandyConfigurationPlan plan)
    {
        if (!plan.CanApply)
        {
            return "Безопасное подключение заблокировано. Установленная версия Handy не поддерживает обязательную остановку вставки при ошибке.\r\n" +
                   $"Технический код: {plan.BlockingErrorCode ?? "HANDY_CONFIGURATION_INVALID"}";
        }

        if (plan.Changes.Count == 0)
        {
            return "Настройки уже совпадают с безопасной конфигурацией Handy Dual Translator. Повторная запись не требуется.\r\n\r\n" +
                   "Перейдите к шагу 3 и проверьте связь.";
        }

        var friendlyChanges = plan.Changes
            .Select(change => FriendlyHandyChange(change.Path))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var builder = new System.Text.StringBuilder();
        builder.AppendLine("Будет выполнено:");
        foreach (var change in friendlyChanges)
        {
            builder.AppendLine($"• {change}");
        }
        builder.AppendLine();
        builder.AppendLine($"Точных технических изменений: {plan.Changes.Count}. Перед записью появится отдельное подтверждение и будет создана резервная копия.");
        builder.AppendLine();
        builder.AppendLine("Технический план:");
        foreach (var change in plan.Changes)
        {
            builder.AppendLine($"- {change.Path}: {change.Before} → {change.After}");
        }
        return builder.ToString();
    }

    private static string FriendlyHandyChange(string path) => path switch
    {
        "experimental_enabled" or "post_process_enabled" => "Включить перевод после диктовки.",
        "post_processing_failure_policy" => "Не вставлять исходный текст, если перевод не получен.",
        "bindings.transcribe_with_post_process.current_binding" => "Назначить выбранную горячую клавишу перевода.",
        _ when path.StartsWith("post_process_provider", StringComparison.Ordinal) ||
               path.StartsWith("post_process_api", StringComparison.Ordinal) ||
               path.StartsWith("post_process_model", StringComparison.Ordinal) =>
            "Подключить локальную защищённую службу Handy Dual Translator.",
        _ when path.StartsWith("post_process_prompt", StringComparison.Ordinal) ||
               path == "post_process_selected_prompt_id" =>
            "Выбрать безопасный шаблон перевода диктовки.",
        _ => "Обновить связанную настройку Handy."
    };
}
