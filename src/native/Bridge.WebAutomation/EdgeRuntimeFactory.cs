using HandyLocalChromeTranslatorBridge.Core;
using Microsoft.Playwright;

namespace HandyLocalChromeTranslatorBridge.WebAutomation;

public sealed class EdgeRuntimeFactory
{
    private readonly GoogleTranslateWebSection _config;

    public EdgeRuntimeFactory(GoogleTranslateWebSection config)
    {
        _config = config;
    }

    public string? DetectInstalledEdgePath()
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var candidates = new[]
        {
            Path.Combine(programFiles, "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(programFilesX86, "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(localAppData, "Microsoft", "Edge", "Application", "msedge.exe")
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    public async Task<EdgeRuntime> LaunchAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (_config.EdgeChannel != "msedge" || !_config.Headless || _config.ContextPolicy != "non_persistent")
        {
            throw new BridgeException("WEB_RUNTIME_POLICY_INVALID", "Isolated Edge runtime policy is invalid.");
        }

        if (DetectInstalledEdgePath() is null)
        {
            throw new BridgeException("EDGE_NOT_FOUND", "Microsoft Edge Stable was not found.");
        }

        IPlaywright? playwright = null;
        try
        {
            playwright = await Playwright.CreateAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
            var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
            {
                Channel = _config.EdgeChannel,
                Headless = _config.Headless,
                Timeout = (float)Math.Clamp(timeout.TotalMilliseconds, 1, 60_000)
            }).WaitAsync(cancellationToken).ConfigureAwait(false);
            return new EdgeRuntime(playwright, browser);
        }
        catch (OperationCanceledException)
        {
            playwright?.Dispose();
            throw;
        }
        catch (PlaywrightException ex)
        {
            playwright?.Dispose();
            throw new BridgeException("WEB_BROWSER_LAUNCH_FAILED", "Isolated Microsoft Edge failed to launch.", ex);
        }
    }
}

public sealed class EdgeRuntime : IAsyncDisposable
{
    public EdgeRuntime(IPlaywright playwright, IBrowser browser)
    {
        Playwright = playwright;
        Browser = browser;
    }

    public IPlaywright Playwright { get; }
    public IBrowser Browser { get; }
    public string BrowserVersion => Browser.Version;

    public async ValueTask DisposeAsync()
    {
        try
        {
            try
            {
                await Browser.CloseAsync().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is TimeoutException or PlaywrightException)
            {
            }
        }
        finally
        {
            Playwright.Dispose();
        }
    }
}
