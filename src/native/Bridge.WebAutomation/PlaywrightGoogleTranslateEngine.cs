using System.Diagnostics;
using HandyLocalChromeTranslatorBridge.Core;
using Microsoft.Playwright;

namespace HandyLocalChromeTranslatorBridge.WebAutomation;

public sealed class PlaywrightGoogleTranslateEngine : IIsolatedGoogleTranslateEngine, IWebTranslationTimingSource
{
    private readonly IsolatedContextManager _contexts;
    private readonly GoogleTranslatePageDriver _driver;
    private string _phase = "not_started";

    public PlaywrightGoogleTranslateEngine(GoogleTranslateWebSection config)
    {
        _contexts = new IsolatedContextManager(config, new EdgeRuntimeFactory(config));
        _driver = new GoogleTranslatePageDriver(config, phaseChanged: value => _phase = value);
    }

    public bool IsReady => _contexts.IsReady;
    public string BrowserVersion => _contexts.BrowserVersion;
    public string CurrentPhase => _phase;
    public WebTranslationPhaseTimings? LastTranslationTimings { get; private set; }

    public async Task InitializeAsync(DateTimeOffset deadlineUtc, CancellationToken cancellationToken)
    {
        _phase = "starting_browser";
        var page = await _contexts.EnsurePageAsync(deadlineUtc, cancellationToken).ConfigureAwait(false);
        using var cancellation = cancellationToken.Register(() => _ = _contexts.AbortCurrentAsync());
        await _driver.InitializeAsync(page, deadlineUtc, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IsolatedWebTranslationResult> TranslateAsync(TranslationJob job, CancellationToken cancellationToken)
    {
        var integrityFailure = false;
        LastTranslationTimings = null;
        try
        {
            _phase = "starting_browser";
            var browserStart = Stopwatch.StartNew();
            var page = await _contexts.EnsurePageAsync(job.DeadlineUtc, cancellationToken).ConfigureAwait(false);
            var browserStartMilliseconds = (int)Math.Clamp(
                Math.Ceiling(browserStart.Elapsed.TotalMilliseconds),
                0,
                int.MaxValue);
            using var cancellation = cancellationToken.Register(() => _ = _contexts.AbortCurrentAsync());
            var result = await _driver.TranslateAsync(page, job, _contexts.BrowserVersion, cancellationToken).ConfigureAwait(false);
            if (_driver.LastTranslationTimings is { } timings)
            {
                LastTranslationTimings = timings with { BrowserStartMilliseconds = browserStartMilliseconds };
            }
            return result;
        }
        catch (BridgeException ex) when (ex.ErrorCode.StartsWith("WEB_", StringComparison.Ordinal))
        {
            integrityFailure = true;
            throw;
        }
        catch (PlaywrightException ex)
        {
            integrityFailure = true;
            throw new BridgeException("WEB_BROWSER_CRASHED", "Isolated Edge page failed during translation.", ex);
        }
        finally
        {
            await _contexts.CompleteRequestAsync(integrityFailure).ConfigureAwait(false);
        }
    }

    public async Task ResetAsync(CancellationToken cancellationToken)
    {
        _phase = "resetting";
        await _contexts.CloseAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        _phase = "not_started";
    }

    public async Task CaptureSyntheticScreenshotAsync(string path, CancellationToken cancellationToken)
    {
        var output = Path.GetFullPath(path);
        if (!output.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || File.Exists(output))
        {
            throw new IOException("Synthetic acceptance screenshot must be a new PNG file.");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var page = await _contexts.EnsurePageAsync(DateTimeOffset.UtcNow.AddSeconds(10), cancellationToken)
            .ConfigureAwait(false);
        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = output,
            FullPage = false,
            Type = ScreenshotType.Png
        }).WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public ValueTask DisposeAsync() => _contexts.DisposeAsync();
}
