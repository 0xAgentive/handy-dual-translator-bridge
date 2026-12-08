using System.Collections.Concurrent;
using System.Diagnostics;
using HandyLocalChromeTranslatorBridge.Core;

namespace HandyLocalChromeTranslatorBridge.WebAutomation;

public sealed class GoogleTranslateWebIsolatedProvider : ITranslationProvider
{
    private readonly GoogleTranslateWebSection _config;
    private readonly SafeLogger _logger;
    private readonly IIsolatedGoogleTranslateEngine _engine;
    private readonly SemaphoreSlim _singleRequest = new(1, 1);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _active = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _stop = new();
    private readonly object _idleLock = new();
    private CancellationTokenSource? _idleShutdown;
    private Task? _idleShutdownTask;
    private string? _lastErrorCode;
    private int? _warmLatencyMs;
    private int _disposed;

    public GoogleTranslateWebIsolatedProvider(
        GoogleTranslateWebSection config,
        SafeLogger logger,
        IIsolatedGoogleTranslateEngine? engine = null)
    {
        _config = config;
        _logger = logger;
        _engine = engine ?? new PlaywrightGoogleTranslateEngine(config);
    }

    public string ProviderId => BridgeConstants.GoogleTranslateWebProviderId;
    public string ModelId => BridgeConstants.GoogleTranslateWebModelId;
    public string DisplayName => "Google Translate — изолированный Edge";

    public IReadOnlyDictionary<string, object?> Capabilities { get; } = new Dictionary<string, object?>
    {
        ["transport_route"] = "isolated_edge_playwright",
        ["edge_channel"] = "msedge",
        ["headless"] = true,
        ["context_policy"] = "non_persistent",
        ["automatic_fallback"] = false,
        ["max_active_requests"] = 1
    };

    public ProviderRuntimeSnapshot CurrentSnapshot => new(
        ProviderId,
        DisplayName,
        Readiness,
        _lastErrorCode,
        _warmLatencyMs,
        "Completed text is sent to the consumer Google Translate page in a product-owned non-persistent headless Edge context; no user profile or account state is imported.",
        "Requires installed Microsoft Edge Stable; route evidence remains not_evaluated until the protected live gate is recorded.");

    private string Readiness
    {
        get
        {
            if (!_config.Enabled || !_config.FeatureFlag || _config.KillSwitch)
            {
                return "disabled";
            }
            if (!_engine.IsReady)
            {
                if (_lastErrorCode is not null)
                {
                    return "unavailable";
                }

                return HasCurrentRouteEvidence() ? "ready" : "not_started";
            }
            return HasCurrentRouteEvidence() ? "ready" : "runtime_ready_evidence_not_evaluated";
        }
    }

    private bool HasCurrentRouteEvidence()
    {
        var expectedPrefix = $"interactive-self-test/{BridgeConstants.ProductVersion}/";
        if (_config.RouteEvidenceId is null ||
            !_config.RouteEvidenceId.StartsWith(expectedPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        return Guid.TryParseExact(_config.RouteEvidenceId[expectedPrefix.Length..], "D", out _);
    }

    public Task<ProviderRuntimeSnapshot> GetReadinessAsync(CancellationToken cancellationToken) =>
        Task.FromResult(CurrentSnapshot);

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        EnsureEnabled();
        _ = CancelIdleShutdown();
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        var acquired = false;
        try
        {
            await _singleRequest.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;
            await _engine.InitializeAsync(deadline, cancellationToken).ConfigureAwait(false);
            _lastErrorCode = null;
        }
        catch (BridgeException ex)
        {
            _lastErrorCode = ex.ErrorCode;
            throw;
        }
        finally
        {
            if (acquired)
            {
                _singleRequest.Release();
            }
            ScheduleIdleShutdown();
        }
    }

    public async Task<TranslationOutcome> TranslateAsync(TranslationJob job, CancellationToken cancellationToken)
    {
        var total = Stopwatch.StartNew();
        EnsureEnabled();
        ValidateJob(job);

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);
        var remaining = job.DeadlineUtc - DateTimeOffset.UtcNow;
        if (remaining <= TimeSpan.Zero)
        {
            return TranslationOutcome.Error("TRANSLATION_TIMEOUT", true, total.Elapsed);
        }
        linked.CancelAfter(remaining);

        if (!_active.TryAdd(job.RequestId, linked))
        {
            return TranslationOutcome.Error("INVALID_REQUEST", false, total.Elapsed);
        }

        _ = CancelIdleShutdown();
        var queueStarted = Stopwatch.StartNew();
        try
        {
            await _singleRequest.WaitAsync(linked.Token).ConfigureAwait(false);
            var queueWait = queueStarted.Elapsed;
            var translation = Stopwatch.StartNew();
            try
            {
                var result = await _engine.TranslateAsync(job, linked.Token).ConfigureAwait(false);
                _lastErrorCode = null;
                _warmLatencyMs = (int)translation.Elapsed.TotalMilliseconds;
                var metadata = new Dictionary<string, object?>
                {
                    ["request_id"] = job.RequestId,
                    ["provider_id"] = ProviderId,
                    ["transport_route"] = _config.TransportRoute,
                    ["input_strategy"] = _config.InputStrategy,
                    ["source_chars"] = job.SourceText.Length,
                    ["result_chars"] = result.TranslatedText.Length,
                    ["duration_ms"] = _warmLatencyMs,
                    ["browser_version"] = result.Provenance.BrowserVersion,
                    ["locator_strategy_id"] = result.Provenance.LocatorStrategyId,
                    ["terminal_status"] = "completed"
                };
                if (_engine is IWebTranslationTimingSource { LastTranslationTimings: { } timings })
                {
                    metadata["browser_start_ms"] = timings.BrowserStartMilliseconds;
                    metadata["page_ready_ms"] = timings.PageReadyMilliseconds;
                    metadata["clear_previous_ms"] = timings.ClearPreviousMilliseconds;
                    metadata["submit_source_ms"] = timings.SubmitSourceMilliseconds;
                    metadata["verify_languages_ms"] = timings.VerifyLanguagesMilliseconds;
                    metadata["result_wait_ms"] = timings.ResultWaitMilliseconds;
                    metadata["witness_ms"] = timings.WitnessMilliseconds;
                }
                _logger.Info("web_provider", "translation_completed", metadata);
                return TranslationOutcome.Ok(
                    result.TranslatedText,
                    queueWait,
                    translation.Elapsed,
                    total.Elapsed,
                    result.Provenance,
                    result.Provenance.GenerationId);
            }
            finally
            {
                _singleRequest.Release();
            }
        }
        catch (OperationCanceledException)
        {
            var deadlineExpired = DateTimeOffset.UtcNow >= job.DeadlineUtc.AddMilliseconds(-100);
            var code = deadlineExpired ? "TRANSLATION_TIMEOUT" : "TRANSLATION_CANCELLED";
            _lastErrorCode = code;
            _logger.Error("web_provider", "translation_failed", code, new Dictionary<string, object?>
            {
                ["request_id"] = job.RequestId,
                ["provider_id"] = ProviderId,
                ["phase"] = _engine.CurrentPhase,
                ["source_chars"] = job.SourceText.Length,
                ["total_ms"] = (int)total.Elapsed.TotalMilliseconds,
                ["terminal_status"] = deadlineExpired ? "expired" : "cancelled"
            });
            return TranslationOutcome.Error(code, code == "TRANSLATION_TIMEOUT", total.Elapsed);
        }
        catch (BridgeException ex)
        {
            _lastErrorCode = ex.ErrorCode;
            _logger.Error("web_provider", "translation_failed", ex.ErrorCode, new Dictionary<string, object?>
            {
                ["request_id"] = job.RequestId,
                ["provider_id"] = ProviderId,
                ["transport_route"] = _config.TransportRoute,
                ["input_strategy"] = _config.InputStrategy,
                ["source_chars"] = job.SourceText.Length,
                ["total_ms"] = (int)total.Elapsed.TotalMilliseconds,
                ["terminal_status"] = "failed"
            });
            return TranslationOutcome.Error(ex.ErrorCode, IsRetryable(ex.ErrorCode), total.Elapsed);
        }
        finally
        {
            _active.TryRemove(job.RequestId, out _);
            ScheduleIdleShutdown();
        }
    }

    public async Task<TranslationOutcome> SelfTestAsync(CancellationToken cancellationToken)
    {
        var requestId = Guid.NewGuid().ToString("D");
        return await TranslateAsync(new TranslationJob(
            requestId,
            BridgeConstants.GoogleTranslateWebModelId,
            ProviderId,
            BridgeConstants.SourceLanguage,
            BridgeConstants.TargetLanguage,
            "Проверка HDT 8041.",
            DateTimeOffset.UtcNow.AddSeconds(30)), cancellationToken).ConfigureAwait(false);
    }

    public Task CancelAsync(string requestId)
    {
        if (_active.TryGetValue(requestId, out var cancellation))
        {
            cancellation.Cancel();
        }
        return Task.CompletedTask;
    }

    public async Task ResetAsync(CancellationToken cancellationToken)
    {
        _ = CancelIdleShutdown();
        await _singleRequest.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _engine.ResetAsync(cancellationToken).ConfigureAwait(false);
            _lastErrorCode = null;
        }
        finally
        {
            _singleRequest.Release();
        }
    }

    private void ScheduleIdleShutdown()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        CancellationTokenSource? previous;
        lock (_idleLock)
        {
            if (_disposed != 0)
            {
                cancellation.Dispose();
                return;
            }
            previous = _idleShutdown;
            _idleShutdown = cancellation;
            _idleShutdownTask = RunIdleShutdownAsync(cancellation);
        }
        previous?.Cancel();
    }

    private Task? CancelIdleShutdown()
    {
        CancellationTokenSource? cancellation;
        Task? task;
        lock (_idleLock)
        {
            cancellation = _idleShutdown;
            task = _idleShutdownTask;
            _idleShutdown = null;
            _idleShutdownTask = null;
        }
        cancellation?.Cancel();
        return task;
    }

    private async Task RunIdleShutdownAsync(CancellationTokenSource cancellation)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(_config.IdleShutdownSeconds), cancellation.Token)
                .ConfigureAwait(false);
            await _singleRequest.WaitAsync(cancellation.Token).ConfigureAwait(false);
            try
            {
                cancellation.Token.ThrowIfCancellationRequested();
                await _engine.ResetAsync(CancellationToken.None).ConfigureAwait(false);
                _logger.Info("web_provider", "idle_shutdown_completed", new Dictionary<string, object?>
                {
                    ["provider_id"] = ProviderId,
                    ["phase"] = "idle_shutdown",
                    ["terminal_status"] = "completed"
                });
            }
            finally
            {
                _singleRequest.Release();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (BridgeException ex)
        {
            _lastErrorCode = ex.ErrorCode;
            _logger.Error("web_provider", "idle_shutdown_failed", ex.ErrorCode, new Dictionary<string, object?>
            {
                ["provider_id"] = ProviderId,
                ["phase"] = "idle_shutdown",
                ["terminal_status"] = "failed"
            });
        }
        catch (Exception)
        {
            _lastErrorCode = "WEB_BROWSER_CRASHED";
            _logger.Error("web_provider", "idle_shutdown_failed", "WEB_BROWSER_CRASHED", new Dictionary<string, object?>
            {
                ["provider_id"] = ProviderId,
                ["phase"] = "idle_shutdown",
                ["terminal_status"] = "failed"
            });
        }
        finally
        {
            lock (_idleLock)
            {
                if (ReferenceEquals(_idleShutdown, cancellation))
                {
                    _idleShutdown = null;
                    _idleShutdownTask = null;
                }
            }
            cancellation.Dispose();
        }
    }

    private void EnsureEnabled()
    {
        ObjectDisposedException.ThrowIf(_disposed != 0, this);
        if (!_config.Enabled || !_config.FeatureFlag || _config.KillSwitch)
        {
            throw new BridgeException("WEB_PROVIDER_DISABLED", "Google Translate Web provider is disabled by policy.");
        }
    }

    private static void ValidateJob(TranslationJob job)
    {
        if (job.ProviderId != BridgeConstants.GoogleTranslateWebProviderId ||
            job.SourceLanguage != BridgeConstants.SourceLanguage ||
            job.TargetLanguage != BridgeConstants.TargetLanguage ||
            string.IsNullOrWhiteSpace(job.SourceText))
        {
            throw new BridgeException("INVALID_REQUEST", "Invalid isolated Google Translate Web job.");
        }
    }

    private static bool IsRetryable(string code) => code is
        "WEB_BROWSER_LAUNCH_FAILED" or
        "WEB_BROWSER_CRASHED" or
        "WEB_PAGE_LOAD_FAILED" or
        "WEB_SERVICE_UNAVAILABLE" or
        "TRANSLATION_TIMEOUT";

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        var idleShutdown = CancelIdleShutdown();
        _stop.Cancel();
        foreach (var cancellation in _active.Values)
        {
            cancellation.Cancel();
        }
        if (idleShutdown is not null)
        {
            await idleShutdown.ConfigureAwait(false);
        }
        await _engine.DisposeAsync().ConfigureAwait(false);
        _singleRequest.Dispose();
        _stop.Dispose();
    }
}
