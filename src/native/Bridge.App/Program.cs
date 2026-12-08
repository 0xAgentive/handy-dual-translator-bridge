using System.Diagnostics;
using HandyLocalChromeTranslatorBridge.Acceptance;
using HandyLocalChromeTranslatorBridge.Core;
using HandyLocalChromeTranslatorBridge.Host;
using HandyLocalChromeTranslatorBridge.WebAutomation;

namespace HandyLocalChromeTranslatorBridge.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 0 && string.Equals(args[0], "handy-config", StringComparison.Ordinal))
        {
            return HandyConfigCommand.RunAsync(args[1..]).GetAwaiter().GetResult();
        }
        if (args.Any(argument => argument.StartsWith("chrome-extension://", StringComparison.Ordinal)))
        {
            return NativeMessagingRelay.RunAsync(args).GetAwaiter().GetResult();
        }
        var launchOwnerAcceptance = args.Contains("--owner-acceptance", StringComparer.Ordinal);
        var launchMainWindow = launchOwnerAcceptance || args.Contains("--show", StringComparer.Ordinal);

        ApplicationConfiguration.Initialize();
        using var activationEvent = new EventWaitHandle(
            initialState: false,
            EventResetMode.AutoReset,
            "Local\\HandyLocalChromeTranslatorBridge.Activate");
        using var acceptanceActivationEvent = new EventWaitHandle(
            initialState: false,
            EventResetMode.AutoReset,
            "Local\\HandyLocalChromeTranslatorBridge.AcceptanceActivate");
        using var mutex = new Mutex(initiallyOwned: true, "Local\\HandyLocalChromeTranslatorBridge", out var created);
        if (!created)
        {
            if (launchOwnerAcceptance)
            {
                acceptanceActivationEvent.Set();
            }
            else
            {
                activationEvent.Set();
            }
            return 0;
        }

        var paths = Paths.GetDefault();
        LegacyDataMigrationResult migration;
        try
        {
            migration = LegacyDataMigration.CopyDefaultIfNeeded(paths);
        }
        catch (BridgeException ex)
        {
            MessageBox.Show(ErrorCatalog.Get(ex.ErrorCode).UserMessageRu, BridgeConstants.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        Directory.CreateDirectory(paths.DataDirectory);
        Directory.CreateDirectory(paths.LogDirectory);

        var logger = new SafeLogger(paths.LogDirectory);
        if (migration.Status == "copied")
        {
            logger.Info("app", "legacy_data_copied", new Dictionary<string, object?>
            {
                ["config_migrated"] = migration.ConfigCopied,
                ["secret_migrated"] = migration.SecretCopied
            });
        }
        var readiness = new ProductReadinessTracker(paths.ProductReadinessPath);
        if (readiness.LoadErrorCode is not null)
        {
            logger.Error("app", "readiness_state_rejected", readiness.LoadErrorCode);
        }
        BridgeConfig config;
        string token;
        try
        {
            config = BridgeConfig.LoadOrCreate(paths.ConfigPath);
            token = new SecretStore(paths.SecretPath).LoadOrCreateBearerToken();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Не удалось загрузить конфигурацию: {ex.Message}", BridgeConstants.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }

        var localProvider = new NativeHostHub(config, logger, paths);
        var webProvider = new GoogleTranslateWebIsolatedProvider(config.GoogleTranslateWeb, logger);
        var coordinator = new TranslationCoordinator(config, [webProvider, localProvider], logger);
        var acceptanceRuntime = new AcceptanceRuntime();
        var server = new OpenAiCompatServer(
            config,
            token,
            coordinator,
            logger,
            readiness,
            acceptanceRuntime,
            new RuntimeIdentitySource(paths));

        try
        {
            localProvider.Start();
            server.Start();
        }
        catch (BridgeException ex)
        {
            logger.Error("app", "startup_failed", ex.ErrorCode);
            MessageBox.Show(ErrorCatalog.Get(ex.ErrorCode).UserMessageRu, BridgeConstants.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            coordinator.DisposeAsync().AsTask().GetAwaiter().GetResult();
            return 1;
        }
        catch (Exception ex)
        {
            logger.Error("app", "startup_failed", "INTERNAL_ERROR", new Dictionary<string, object?> { ["exception"] = ex.GetType().Name });
            MessageBox.Show($"Не удалось запустить мост: {ex.Message}", BridgeConstants.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            coordinator.DisposeAsync().AsTask().GetAwaiter().GetResult();
            return 1;
        }

        using var prewarmCancellation = new CancellationTokenSource();
        var prewarmTask = StartGooglePrewarmAsync(config, coordinator, logger, prewarmCancellation.Token);
        try
        {
            Application.Run(new TrayApplicationContext(
                paths,
                config,
                token,
                coordinator,
                server,
                logger,
                readiness,
                acceptanceRuntime,
                activationEvent,
                acceptanceActivationEvent,
                launchMainWindow,
                launchOwnerAcceptance));
        }
        finally
        {
            prewarmCancellation.Cancel();
            prewarmTask.GetAwaiter().GetResult();
            server.DisposeAsync().AsTask().GetAwaiter().GetResult();
            coordinator.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        return 0;
    }

    private static Task StartGooglePrewarmAsync(
        BridgeConfig config,
        TranslationCoordinator coordinator,
        SafeLogger logger,
        CancellationToken cancellationToken)
    {
        if (config.SelectedProvider != BridgeConstants.GoogleTranslateWebProviderId ||
            !config.GoogleTranslateWeb.Enabled ||
            !config.GoogleTranslateWeb.FeatureFlag ||
            config.GoogleTranslateWeb.KillSwitch)
        {
            return Task.CompletedTask;
        }

        return PrewarmGoogleAsync(coordinator, logger, cancellationToken);
    }

    private static async Task PrewarmGoogleAsync(
        TranslationCoordinator coordinator,
        SafeLogger logger,
        CancellationToken cancellationToken)
    {
        var started = Stopwatch.StartNew();
        try
        {
            await coordinator.InitializeProviderAsync(
                BridgeConstants.GoogleTranslateWebProviderId,
                cancellationToken).ConfigureAwait(false);
            logger.Info("web_provider", "startup_prewarm_completed", new Dictionary<string, object?>
            {
                ["provider_id"] = BridgeConstants.GoogleTranslateWebProviderId,
                ["phase"] = "prewarm",
                ["duration_ms"] = ElapsedMilliseconds(started),
                ["terminal_status"] = "completed"
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch (BridgeException ex)
        {
            logger.Error("web_provider", "startup_prewarm_failed", ex.ErrorCode, new Dictionary<string, object?>
            {
                ["provider_id"] = BridgeConstants.GoogleTranslateWebProviderId,
                ["phase"] = "prewarm",
                ["duration_ms"] = ElapsedMilliseconds(started),
                ["terminal_status"] = "failed"
            });
        }
        catch (Exception ex)
        {
            logger.Error("web_provider", "startup_prewarm_failed", "WEB_BROWSER_LAUNCH_FAILED", new Dictionary<string, object?>
            {
                ["provider_id"] = BridgeConstants.GoogleTranslateWebProviderId,
                ["phase"] = "prewarm",
                ["duration_ms"] = ElapsedMilliseconds(started),
                ["terminal_status"] = "failed",
                ["exception"] = ex.GetType().Name
            });
        }
    }

    private static int ElapsedMilliseconds(Stopwatch stopwatch) =>
        (int)Math.Clamp(Math.Ceiling(stopwatch.Elapsed.TotalMilliseconds), 0, int.MaxValue);
}
