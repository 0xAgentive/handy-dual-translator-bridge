using System.Diagnostics;
using HandyLocalChromeTranslatorBridge.Acceptance;
using HandyLocalChromeTranslatorBridge.Core;

namespace HandyLocalChromeTranslatorBridge.App;

internal sealed class TrayApplicationContext : ApplicationContext
{
    private readonly BridgePaths _paths;
    private readonly BridgeConfig _config;
    private readonly string _token;
    private readonly TranslationCoordinator _dispatcher;
    private readonly OpenAiCompatServer _server;
    private readonly SafeLogger _logger;
    private readonly ProductReadinessTracker _readiness;
    private readonly AcceptanceRuntime _acceptanceRuntime;
    private readonly EventWaitHandle _activationEvent;
    private readonly EventWaitHandle _acceptanceActivationEvent;
    private readonly NotifyIcon _notifyIcon;
    private readonly System.Windows.Forms.Timer _timer = new();
    private readonly System.Windows.Forms.Timer _activationTimer = new();
    private readonly System.Windows.Forms.Timer? _startupTimer;
    private SettingsForm? _settingsForm;

    public TrayApplicationContext(
        BridgePaths paths,
        BridgeConfig config,
        string token,
        TranslationCoordinator dispatcher,
        OpenAiCompatServer server,
        SafeLogger logger,
        ProductReadinessTracker readiness,
        AcceptanceRuntime acceptanceRuntime,
        EventWaitHandle activationEvent,
        EventWaitHandle acceptanceActivationEvent,
        bool launchMainWindow = false,
        bool launchOwnerAcceptance = false)
    {
        _paths = paths;
        _config = config;
        _token = token;
        _dispatcher = dispatcher;
        _server = server;
        _logger = logger;
        _readiness = readiness;
        _acceptanceRuntime = acceptanceRuntime;
        _activationEvent = activationEvent;
        _acceptanceActivationEvent = acceptanceActivationEvent;

        _notifyIcon = new NotifyIcon
        {
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application,
            Visible = true,
            Text = "Перевод Handy: запуск",
            ContextMenuStrip = BuildMenu()
        };
        _notifyIcon.DoubleClick += (_, _) => ShowSettings();

        _timer.Interval = 2000;
        _timer.Tick += (_, _) => RefreshStatus();
        _timer.Start();
        RefreshStatus();

        _activationTimer.Interval = 250;
        _activationTimer.Tick += (_, _) =>
        {
            if (_acceptanceActivationEvent.WaitOne(0))
            {
                ShowSettings(showOwnerAcceptance: true);
                return;
            }
            if (_activationEvent.WaitOne(0))
            {
                ShowSettings();
            }
        };
        _activationTimer.Start();

        if (launchMainWindow)
        {
            _startupTimer = new System.Windows.Forms.Timer { Interval = 250 };
            _startupTimer.Tick += (_, _) =>
            {
                _startupTimer.Stop();
                ShowSettings(showOwnerAcceptance: launchOwnerAcceptance);
            };
            _startupTimer.Start();
        }
    }

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Открыть Handy Dual Translator", null, (_, _) => ShowSettings());
        menu.Items.Add("Расширенная проверка...", null, (_, _) => ShowSettings(showOwnerAcceptance: true));
        menu.Items.Add("Скопировать endpoint Handy", null, (_, _) => Clipboard.SetText(_server.BaseUrl));
        menu.Items.Add("Скопировать model id", null, (_, _) => Clipboard.SetText(_config.Bridge.ModelId));
        menu.Items.Add("Скопировать API key", null, (_, _) => ClipboardSecretLease.CopyWithWarning(null, _token));
        menu.Items.Add("Открыть журнал", null, (_, _) => OpenPath(_logger.LogPath));
        menu.Items.Add("Экспорт диагностики", null, (_, _) => ExportSupportBundle());
        menu.Items.Add("Открыть справку", null, (_, _) => OpenPath(Path.Combine(AppContext.BaseDirectory, "README_RU.md")));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => ExitThread());
        return menu;
    }

    private void ShowSettings(bool showOwnerAcceptance = false)
    {
        if (_settingsForm is { IsDisposed: false })
        {
            _settingsForm.Activate();
            if (showOwnerAcceptance)
            {
                _settingsForm.ShowAcceptanceWizard();
            }
            return;
        }

        _settingsForm = new SettingsForm(
            _paths,
            _config,
            _token,
            _dispatcher,
            _server,
            _logger,
            _readiness,
            _acceptanceRuntime);
        _settingsForm.Show();
        if (showOwnerAcceptance)
        {
            _settingsForm.ShowAcceptanceWizard();
        }
    }

    private void RefreshStatus()
    {
        var snapshot = _dispatcher.Snapshot;
        var provider = _config.SelectedProvider == BridgeConstants.ChromiumLocalProviderId ? "локальный Edge" : "Google Translate Web";
        var selectedReadiness = snapshot.Providers.TryGetValue(_config.SelectedProvider, out var selected)
            ? selected.Readiness
            : "unknown";
        var globalReady = _server.IsRunning && selectedReadiness == "ready" && _readiness.Snapshot.RequiredUserFlowGatesPass;
        var status = globalReady ? $"готов: {provider}" : $"не готов: {selectedReadiness}";
        _notifyIcon.Text = $"Перевод Handy: {status}";
        if (_settingsForm is { IsDisposed: false })
        {
            _settingsForm.RefreshStatus();
        }
    }

    private void ExportSupportBundle()
    {
        try
        {
            var preview = SupportBundle.CreatePreview(_paths);
            if (MessageBox.Show(
                    preview.ToUserTextRu() + "\n\nСоздать пакет?",
                    "Предпросмотр диагностики",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Information) != DialogResult.Yes)
            {
                return;
            }
            var path = SupportBundle.Export(_paths, _config, _dispatcher.Snapshot);
            _notifyIcon.ShowBalloonTip(4000, "Диагностика экспортирована", path, ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            _notifyIcon.ShowBalloonTip(4000, "Ошибка диагностики", ex.Message, ToolTipIcon.Error);
        }
    }

    private static void OpenPath(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            MessageBox.Show($"Путь не найден: {path}", BridgeConstants.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    protected override void ExitThreadCore()
    {
        _timer.Stop();
        _timer.Dispose();
        _activationTimer.Stop();
        _activationTimer.Dispose();
        _startupTimer?.Stop();
        _startupTimer?.Dispose();
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        base.ExitThreadCore();
    }
}
