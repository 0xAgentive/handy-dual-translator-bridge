using System.Diagnostics;
using System.Threading.Channels;

namespace HandyLocalChromeTranslatorBridge.Core;

public sealed class TranslationCoordinator : ITranslatorDispatcher, IAsyncDisposable
{
    private readonly BridgeConfig _config;
    private readonly SafeLogger _logger;
    private readonly IReadOnlyDictionary<string, ITranslationProvider> _providers;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _inflight = new(StringComparer.Ordinal);
    private readonly Channel<TranslationWorkItem> _webQueue;
    private readonly BoundedTerminalCache _terminal = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _localActive = new(1, 1);
    private readonly Task _webWorker;
    private int _webWaiting;
    private int _webActive;
    private string? _lastErrorCode;

    public TranslationCoordinator(
        BridgeConfig config,
        IEnumerable<ITranslationProvider> providers,
        SafeLogger logger)
    {
        _config = config;
        _logger = logger;
        _providers = providers.ToDictionary(provider => provider.ProviderId, StringComparer.Ordinal);
        foreach (var providerId in new[] { BridgeConstants.GoogleTranslateWebProviderId, BridgeConstants.ChromiumLocalProviderId })
        {
            if (!_providers.ContainsKey(providerId))
            {
                throw new ArgumentException($"Missing provider '{providerId}'.", nameof(providers));
            }
        }

        _webQueue = Channel.CreateBounded<TranslationWorkItem>(new BoundedChannelOptions(config.Bridge.QueueLimit)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
            AllowSynchronousContinuations = false
        });
        _webWorker = Task.Run(ProcessWebQueueAsync);
    }

    public RuntimeSnapshot Snapshot
    {
        get
        {
            var providerSnapshots = _providers.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.CurrentSnapshot,
                StringComparer.Ordinal);
            var selected = providerSnapshots[_config.SelectedProvider];
            var local = _providers[BridgeConstants.ChromiumLocalProviderId] as INativeExtensionRuntime;
            return new RuntimeSnapshot(
                !_stop.IsCancellationRequested,
                local?.ExtensionConnected == true,
                selected.Readiness,
                Volatile.Read(ref _webWaiting) + Volatile.Read(ref _webActive),
                _lastErrorCode,
                _config.SelectedProvider,
                local?.ExtensionInstanceId,
                local?.ExtensionVersion,
                local?.BrowserUserAgent,
                local?.DocumentContext,
                local?.ExtensionSupportedFeatures ?? [],
                providerSnapshots);
        }
    }

    public async Task<ProviderRuntimeSnapshot> InitializeProviderAsync(string providerId, CancellationToken cancellationToken)
    {
        if (!_providers.TryGetValue(providerId, out var provider))
        {
            throw new BridgeException("INVALID_REQUEST", "Unknown provider for initialization.");
        }

        await provider.InitializeAsync(cancellationToken).ConfigureAwait(false);
        return await provider.GetReadinessAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task<TranslationOutcome> SelfTestProviderAsync(string providerId, CancellationToken cancellationToken)
    {
        var modelId = providerId switch
        {
            BridgeConstants.GoogleTranslateWebProviderId => BridgeConstants.GoogleTranslateWebModelId,
            BridgeConstants.ChromiumLocalProviderId => BridgeConstants.ChromiumLocalModelId,
            _ => throw new BridgeException("INVALID_REQUEST", "Unknown provider for self-test.")
        };
        return TranslateAsync(new TranslationJob(
            Guid.NewGuid().ToString("D"),
            modelId,
            providerId,
            BridgeConstants.SourceLanguage,
            BridgeConstants.TargetLanguage,
            "Проверка HDT 8041.",
            DateTimeOffset.UtcNow.AddMilliseconds(_config.Bridge.RequestTimeoutMs)), cancellationToken);
    }

    public async Task<ProviderRuntimeSnapshot> ResetProviderAsync(string providerId, CancellationToken cancellationToken)
    {
        if (!_providers.TryGetValue(providerId, out var provider))
        {
            throw new BridgeException("INVALID_REQUEST", "Unknown provider for reset.");
        }
        if (_inflight.Count != 0 || Volatile.Read(ref _webWaiting) != 0 || Volatile.Read(ref _webActive) != 0)
        {
            throw new BridgeException("QUEUE_FULL", "Provider cannot be reset while translation work is active.");
        }

        await provider.ResetAsync(cancellationToken).ConfigureAwait(false);
        return await provider.GetReadinessAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<TranslationOutcome> TranslateAsync(TranslationJob job, CancellationToken cancellationToken)
    {
        if (!_providers.TryGetValue(job.ProviderId, out var provider))
        {
            return TranslationOutcome.Error("INVALID_REQUEST", false, TimeSpan.Zero);
        }

        if (_terminal.Contains(job.RequestId))
        {
            return TranslationOutcome.Error("TRANSLATION_STALE_RESULT", false, TimeSpan.Zero);
        }

        if (!_inflight.TryAdd(job.RequestId, 0))
        {
            return TranslationOutcome.Error("INVALID_REQUEST", false, TimeSpan.Zero);
        }

        try
        {
            if (job.DeadlineUtc <= DateTimeOffset.UtcNow)
            {
                return TranslationOutcome.Error("TRANSLATION_TIMEOUT", true, TimeSpan.Zero);
            }

            if (job.ProviderId == BridgeConstants.GoogleTranslateWebProviderId)
            {
                return await EnqueueWebAsync(job, cancellationToken).ConfigureAwait(false);
            }

            if (!_localActive.Wait(0))
            {
                return TranslationOutcome.Error("QUEUE_FULL", true, TimeSpan.Zero);
            }

            try
            {
                var outcome = await ExecuteProviderAsync(provider, job, TimeSpan.Zero, cancellationToken).ConfigureAwait(false);
                if (!_terminal.TryMarkTerminal(job.RequestId))
                {
                    return TranslationOutcome.Error("TRANSLATION_STALE_RESULT", false, outcome.TotalDuration);
                }
                return outcome;
            }
            finally
            {
                _localActive.Release();
            }
        }
        finally
        {
            _inflight.TryRemove(job.RequestId, out _);
        }
    }

    private async Task<TranslationOutcome> EnqueueWebAsync(TranslationJob job, CancellationToken cancellationToken)
    {
        var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);
        var remaining = job.DeadlineUtc - DateTimeOffset.UtcNow;
        if (remaining <= TimeSpan.Zero)
        {
            linked.Dispose();
            return TranslationOutcome.Error("TRANSLATION_TIMEOUT", true, TimeSpan.Zero);
        }
        linked.CancelAfter(remaining);
        var work = new TranslationWorkItem(job, linked);
        Interlocked.Increment(ref _webWaiting);
        if (!_webQueue.Writer.TryWrite(work))
        {
            Interlocked.Decrement(ref _webWaiting);
            work.Dispose();
            _lastErrorCode = "QUEUE_FULL";
            _logger.Error("coordinator", "queue_full", "QUEUE_FULL", new Dictionary<string, object?>
            {
                ["request_id"] = job.RequestId,
                ["provider_id"] = job.ProviderId,
                ["queue_depth"] = Volatile.Read(ref _webWaiting)
            });
            return TranslationOutcome.Error("QUEUE_FULL", true, TimeSpan.Zero);
        }

        using var registration = linked.Token.Register(() =>
        {
            var expired = DateTimeOffset.UtcNow >= job.DeadlineUtc.AddMilliseconds(-100);
            var code = expired ? "TRANSLATION_TIMEOUT" : "TRANSLATION_CANCELLED";
            if (work.TryComplete(TranslationOutcome.Error(code, expired, DateTimeOffset.UtcNow - work.EnqueuedUtc),
                    expired ? RequestState.Expired : RequestState.Cancelled))
            {
                _terminal.TryMarkTerminal(job.RequestId);
                _ = _providers[job.ProviderId].CancelAsync(job.RequestId);
            }
        });

        try
        {
            return await work.Completion.Task.ConfigureAwait(false);
        }
        finally
        {
            work.Dispose();
        }
    }

    private async Task ProcessWebQueueAsync()
    {
        try
        {
            await foreach (var work in _webQueue.Reader.ReadAllAsync(_stop.Token).ConfigureAwait(false))
            {
                Interlocked.Decrement(ref _webWaiting);
                if (work.IsTerminal)
                {
                    continue;
                }

                Interlocked.Increment(ref _webActive);
                try
                {
                    work.State.TransitionTo(RequestState.WaitingForProvider);
                    var queueWait = DateTimeOffset.UtcNow - work.EnqueuedUtc;
                    var outcome = await ExecuteProviderAsync(
                        _providers[BridgeConstants.GoogleTranslateWebProviderId],
                        work.Job,
                        queueWait,
                        work.Cancellation.Token).ConfigureAwait(false);
                    var terminalState = TerminalState(outcome);
                    if (work.TryComplete(outcome, terminalState))
                    {
                        _terminal.TryMarkTerminal(work.Job.RequestId);
                    }
                }
                catch (OperationCanceledException)
                {
                    var expired = DateTimeOffset.UtcNow >= work.Job.DeadlineUtc;
                    var code = expired ? "TRANSLATION_TIMEOUT" : "TRANSLATION_CANCELLED";
                    if (work.TryComplete(TranslationOutcome.Error(code, expired, DateTimeOffset.UtcNow - work.EnqueuedUtc),
                            expired ? RequestState.Expired : RequestState.Cancelled))
                    {
                        _terminal.TryMarkTerminal(work.Job.RequestId);
                    }
                }
                catch (Exception ex)
                {
                    _lastErrorCode = ex is BridgeException bridge ? bridge.ErrorCode : "INTERNAL_ERROR";
                    if (work.TryComplete(TranslationOutcome.Error(_lastErrorCode, false, DateTimeOffset.UtcNow - work.EnqueuedUtc), RequestState.Failed))
                    {
                        _terminal.TryMarkTerminal(work.Job.RequestId);
                    }
                }
                finally
                {
                    Interlocked.Decrement(ref _webActive);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task<TranslationOutcome> ExecuteProviderAsync(
        ITranslationProvider provider,
        TranslationJob job,
        TimeSpan queueWait,
        CancellationToken cancellationToken)
    {
        var total = Stopwatch.StartNew();
        var protectedText = TextProtector.Protect(job.SourceText);
        var providerJob = job with { SourceText = protectedText.Text };
        var providerOutcome = await provider.TranslateAsync(providerJob, cancellationToken).ConfigureAwait(false);
        if (!providerOutcome.Success)
        {
            _lastErrorCode = providerOutcome.ErrorCode;
            return providerOutcome with { QueueWait = queueWait, TotalDuration = total.Elapsed };
        }

        try
        {
            var restored = TextProtector.Restore(protectedText, providerOutcome.TranslatedText ?? string.Empty);
            _lastErrorCode = null;
            return providerOutcome with
            {
                TranslatedText = restored,
                QueueWait = queueWait,
                TotalDuration = total.Elapsed
            };
        }
        catch (BridgeException ex)
        {
            _lastErrorCode = ex.ErrorCode;
            return TranslationOutcome.Error(ex.ErrorCode, false, total.Elapsed) with { QueueWait = queueWait };
        }
    }

    private static RequestState TerminalState(TranslationOutcome outcome)
    {
        if (outcome.Success)
        {
            return RequestState.Completed;
        }
        return outcome.ErrorCode switch
        {
            "TRANSLATION_CANCELLED" => RequestState.Cancelled,
            "TRANSLATION_TIMEOUT" => RequestState.Expired,
            "WEB_CONSENT_REQUIRED" or "WEB_CAPTCHA_REQUIRED" or "WEB_UNUSUAL_TRAFFIC" or
                "WEB_SIGN_IN_ATTENTION_REQUIRED" or "WEB_PROVIDER_DISABLED" => RequestState.Blocked,
            _ => RequestState.Failed
        };
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _webQueue.Writer.TryComplete();
        try
        {
            await _webWorker.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        foreach (var provider in _providers.Values)
        {
            await provider.DisposeAsync().ConfigureAwait(false);
        }
        _localActive.Dispose();
        _stop.Dispose();
    }
}

public interface INativeExtensionRuntime
{
    bool ExtensionConnected { get; }
    string? ExtensionInstanceId { get; }
    string? ExtensionVersion { get; }
    string? BrowserUserAgent { get; }
    string? DocumentContext { get; }
    IReadOnlyList<string> ExtensionSupportedFeatures { get; }
}
