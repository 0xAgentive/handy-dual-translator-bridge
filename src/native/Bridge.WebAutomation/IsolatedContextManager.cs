using HandyLocalChromeTranslatorBridge.Core;
using Microsoft.Playwright;

namespace HandyLocalChromeTranslatorBridge.WebAutomation;

public sealed class IsolatedContextManager : IAsyncDisposable
{
    private readonly GoogleTranslateWebSection _config;
    private readonly EdgeRuntimeFactory _runtimeFactory;
    private EdgeRuntime? _runtime;
    private IBrowserContext? _context;
    private IPage? _page;
    private int _completedRequests;
    private readonly SemaphoreSlim _closeGate = new(1, 1);
    private int _disposed;

    public IsolatedContextManager(GoogleTranslateWebSection config, EdgeRuntimeFactory runtimeFactory)
    {
        _config = config;
        _runtimeFactory = runtimeFactory;
    }

    public bool IsReady => _runtime?.Browser.IsConnected == true && _context is not null && _page is { IsClosed: false };
    public string BrowserVersion => _runtime?.BrowserVersion ?? "not_started";
    public DateTimeOffset LastActivityUtc { get; private set; } = DateTimeOffset.MinValue;

    public async Task<IPage> EnsurePageAsync(DateTimeOffset deadlineUtc, CancellationToken cancellationToken)
    {
        if (IsReady)
        {
            LastActivityUtc = DateTimeOffset.UtcNow;
            return _page!;
        }

        await _closeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsReady)
            {
                LastActivityUtc = DateTimeOffset.UtcNow;
                return _page!;
            }

            await CloseContextCoreAsync().ConfigureAwait(false);
            if (_runtime?.Browser.IsConnected != true)
            {
                await CloseRuntimeCoreAsync().ConfigureAwait(false);
                var launchRemaining = deadlineUtc - DateTimeOffset.UtcNow;
                if (launchRemaining <= TimeSpan.Zero)
                {
                    throw new BridgeException("TRANSLATION_TIMEOUT", "Deadline expired before isolated Edge startup.");
                }
                _runtime = await _runtimeFactory.LaunchAsync(launchRemaining, cancellationToken).ConfigureAwait(false);
            }

            var remaining = deadlineUtc - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                throw new BridgeException("TRANSLATION_TIMEOUT", "Deadline expired before isolated Edge context creation.");
            }
            var runtime = _runtime ?? throw new BridgeException(
                "WEB_BROWSER_LAUNCH_FAILED",
                "Isolated Microsoft Edge runtime was not available after launch.");
            _context = await runtime.Browser.NewContextAsync(new BrowserNewContextOptions
            {
                ViewportSize = new ViewportSize { Width = 1280, Height = 900 },
                AcceptDownloads = false,
                Locale = "en-US"
            }).WaitAsync(cancellationToken).ConfigureAwait(false);
            _page = await _context.NewPageAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
            _page.SetDefaultTimeout((float)Math.Clamp(remaining.TotalMilliseconds, 1, 60_000));
            _page.SetDefaultNavigationTimeout((float)Math.Clamp(remaining.TotalMilliseconds, 1, 60_000));
            _completedRequests = 0;
            LastActivityUtc = DateTimeOffset.UtcNow;
            return _page;
        }
        catch
        {
            await CloseCoreAsync(closeRuntime: true).ConfigureAwait(false);
            throw;
        }
        finally
        {
            _closeGate.Release();
        }
    }

    public async Task CompleteRequestAsync(bool integrityFailure)
    {
        LastActivityUtc = DateTimeOffset.UtcNow;
        _completedRequests++;
        if (integrityFailure)
        {
            await CloseAsync().ConfigureAwait(false);
        }
        else if (_completedRequests >= _config.ContextRecycleRequests)
        {
            await RecycleContextAsync().ConfigureAwait(false);
        }
    }

    public Task AbortCurrentAsync() => CloseAsync();

    public async Task CloseIfIdleAsync(DateTimeOffset nowUtc)
    {
        if (IsReady && nowUtc - LastActivityUtc >= TimeSpan.FromSeconds(_config.IdleShutdownSeconds))
        {
            await CloseAsync().ConfigureAwait(false);
        }
    }

    public async Task CloseAsync()
    {
        await _closeGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await CloseCoreAsync(closeRuntime: true).ConfigureAwait(false);
        }
        finally
        {
            _closeGate.Release();
        }
    }

    public async Task RecycleContextAsync()
    {
        await _closeGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await CloseCoreAsync(closeRuntime: false).ConfigureAwait(false);
        }
        finally
        {
            _closeGate.Release();
        }
    }

    private async Task CloseCoreAsync(bool closeRuntime)
    {
        await CloseContextCoreAsync().ConfigureAwait(false);
        if (closeRuntime)
        {
            await CloseRuntimeCoreAsync().ConfigureAwait(false);
        }
    }

    private async Task CloseContextCoreAsync()
    {
        var page = _page;
        var context = _context;
        _page = null;
        _context = null;
        _completedRequests = 0;

        if (page is not null)
        {
            try
            {
                await page.CloseAsync(new PageCloseOptions { RunBeforeUnload = false })
                    .WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is PlaywrightException or TimeoutException)
            {
            }
        }

        if (context is not null)
        {
            try
            {
                await context.CloseAsync().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is PlaywrightException or TimeoutException)
            {
            }
        }

    }

    private async Task CloseRuntimeCoreAsync()
    {
        var runtime = _runtime;
        _runtime = null;

        if (runtime is not null)
        {
            await runtime.DisposeAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }
        await CloseAsync().ConfigureAwait(false);
        _closeGate.Dispose();
    }
}
