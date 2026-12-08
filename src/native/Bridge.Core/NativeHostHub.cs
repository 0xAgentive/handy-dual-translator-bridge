using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json.Nodes;

namespace HandyLocalChromeTranslatorBridge.Core;

public sealed class NativeHostHub : ITranslationProvider, INativeExtensionRuntime
{
    private readonly BridgeConfig _config;
    private readonly BridgePaths _paths;
    private readonly SafeLogger _logger;
    private readonly object _connectionLock = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource<ProtocolEnvelope>> _pending = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<bool>> _initializations = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _requestCancellations = new(StringComparer.Ordinal);
    private readonly BoundedTerminalCache _terminalIds = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly NativePipeDiscoveryRecord _discovery = NativePipeDiscovery.Create();
    private Task? _acceptLoop;
    private NativePipeConnection? _connection;
    private string? _lastErrorCode;
    private ProviderRuntimeSnapshot _localSnapshot;

    public NativeHostHub(BridgeConfig config, SafeLogger logger, BridgePaths? paths = null)
    {
        _config = config;
        _logger = logger;
        _paths = paths ?? Paths.GetDefault();
        _localSnapshot = TranslationProviders.DefaultProviderSnapshots()[BridgeConstants.ChromiumLocalProviderId];
    }

    public string ProviderId => BridgeConstants.ChromiumLocalProviderId;
    public string ModelId => BridgeConstants.ChromiumLocalModelId;
    public string DisplayName => "Chromium Local Translator";
    public IReadOnlyDictionary<string, object?> Capabilities { get; } = new Dictionary<string, object?>
    {
        ["transport"] = "native_messaging",
        ["protocol_version"] = BridgeConstants.ProtocolVersion,
        ["max_active_requests"] = 1,
        ["cancellation"] = true,
        ["current_user_pipe"] = true
    };

    public ProviderRuntimeSnapshot CurrentSnapshot => _localSnapshot with
    {
        Readiness = !_config.ChromiumLocal.Enabled
            ? "disabled"
            : ExtensionConnected ? _localSnapshot.Readiness : "extension_unavailable",
        LastErrorCode = _lastErrorCode ?? _localSnapshot.LastErrorCode
    };

    public bool ExtensionConnected
    {
        get
        {
            lock (_connectionLock)
            {
                return _connection?.IsConnected == true;
            }
        }
    }

    public string? ExtensionInstanceId { get; private set; }
    public string? ExtensionVersion { get; private set; }
    public string? BrowserUserAgent { get; private set; }
    public string? DocumentContext { get; private set; }
    public IReadOnlyList<string> ExtensionSupportedFeatures { get; private set; } = [];

    public void Start()
    {
        if (_acceptLoop is not null)
        {
            return;
        }
        NativePipeDiscovery.WriteAtomic(_paths.NativeDiscoveryPath, _discovery);
        _acceptLoop = Task.Run(AcceptLoopAsync);
    }

    public Task<ProviderRuntimeSnapshot> GetReadinessAsync(CancellationToken cancellationToken) =>
        Task.FromResult(CurrentSnapshot);

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        if (!_config.ChromiumLocal.Enabled)
        {
            throw new BridgeException("LOCAL_PROVIDER_DISABLED", "Chromium Local provider is disabled.");
        }
        if (!ExtensionConnected)
        {
            throw new BridgeException("EXTENSION_NOT_CONNECTED", "Local-provider extension is not connected.");
        }

        NativePipeConnection connection;
        lock (_connectionLock)
        {
            connection = _connection ?? throw new BridgeException("EXTENSION_NOT_CONNECTED", "Local-provider extension is not connected.");
        }
        var requestId = Guid.NewGuid().ToString("D");
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_initializations.TryAdd(requestId, completion))
        {
            throw new BridgeException("INVALID_REQUEST", "Duplicate local initialization request.");
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            await connection.SendAsync(ProtocolEnvelope.Create("initialize", new JsonObject
            {
                ["request_id"] = requestId,
                ["provider_id"] = ProviderId,
                ["source_language"] = BridgeConstants.SourceLanguage,
                ["target_language"] = BridgeConstants.TargetLanguage
            }), deadline.Token).ConfigureAwait(false);
            await completion.Task.WaitAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && !_stop.IsCancellationRequested)
        {
            throw new BridgeException("LOCAL_INITIALIZATION_FAILED", "Local provider initialization timed out.");
        }
        finally
        {
            _initializations.TryRemove(requestId, out _);
        }
    }

    public async Task<TranslationOutcome> TranslateAsync(TranslationJob job, CancellationToken cancellationToken)
    {
        var started = Stopwatch.StartNew();
        if (!_config.ChromiumLocal.Enabled)
        {
            return TranslationOutcome.Error("LOCAL_PROVIDER_DISABLED", false, started.Elapsed);
        }
        if (job.ProviderId != ProviderId || string.IsNullOrWhiteSpace(job.SourceText))
        {
            return TranslationOutcome.Error("INVALID_REQUEST", false, started.Elapsed);
        }

        NativePipeConnection connection;
        lock (_connectionLock)
        {
            connection = _connection ?? throw new BridgeException("EXTENSION_NOT_CONNECTED", "Local-provider extension is not connected.");
        }

        var pending = new TaskCompletionSource<ProtocolEnvelope>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_pending.TryAdd(job.RequestId, pending))
        {
            return TranslationOutcome.Error("INVALID_REQUEST", false, started.Elapsed);
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);
        var remaining = job.DeadlineUtc - DateTimeOffset.UtcNow;
        if (remaining <= TimeSpan.Zero)
        {
            _pending.TryRemove(job.RequestId, out _);
            return TranslationOutcome.Error("TRANSLATION_TIMEOUT", true, started.Elapsed);
        }
        deadline.CancelAfter(remaining);
        _requestCancellations[job.RequestId] = deadline;
        var generationId = Guid.NewGuid().ToString("D");

        try
        {
            await connection.SendAsync(ProtocolEnvelope.Create("translate", new JsonObject
            {
                ["request_id"] = job.RequestId,
                ["model_id"] = job.ModelId,
                ["provider_id"] = job.ProviderId,
                ["source_language"] = job.SourceLanguage,
                ["target_language"] = job.TargetLanguage,
                ["source_text"] = job.SourceText,
                ["deadline_utc"] = job.DeadlineUtc.ToString("O"),
                ["generation_id"] = generationId,
                ["normalization_version"] = "1"
            }), deadline.Token).ConfigureAwait(false);

            ProtocolEnvelope response;
            try
            {
                response = await pending.Task.WaitAsync(deadline.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await SendCancelBestEffortAsync(connection, job.RequestId, cancellationToken.IsCancellationRequested ? "client_cancelled" : "deadline_expired").ConfigureAwait(false);
                var code = cancellationToken.IsCancellationRequested ? "TRANSLATION_CANCELLED" : "TRANSLATION_TIMEOUT";
                _lastErrorCode = code;
                return TranslationOutcome.Error(code, code == "TRANSLATION_TIMEOUT", started.Elapsed);
            }

            if (!_terminalIds.TryMarkTerminal(job.RequestId))
            {
                return TranslationOutcome.Error("TRANSLATION_STALE_RESULT", false, started.Elapsed);
            }

            if (response.Type == "result")
            {
                ProviderProvenance.RequireMatchingProvider(response.Payload, job.ProviderId);
                if (response.Payload["model_id"]?.GetValue<string>() != job.ModelId ||
                    response.Payload["generation_id"]?.GetValue<string>() != generationId ||
                    response.Payload["normalization_version"]?.GetValue<string>() != "1" ||
                    response.Payload["transport_route"]?.GetValue<string>() != "chromium_translator_api")
                {
                    return TranslationOutcome.Error("PROVIDER_PROVENANCE_MISMATCH", false, started.Elapsed);
                }
                var translated = response.Payload["translated_text"]?.GetValue<string>() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(translated))
                {
                    return TranslationOutcome.Error("TRANSLATION_EMPTY_RESULT", true, started.Elapsed);
                }

                _lastErrorCode = null;
                _logger.Info("local_provider", "translation_completed", new Dictionary<string, object?>
                {
                    ["request_id"] = job.RequestId,
                    ["provider_id"] = ProviderId,
                    ["source_chars"] = job.SourceText.Length,
                    ["result_chars"] = translated.Length,
                    ["total_ms"] = (int)started.Elapsed.TotalMilliseconds,
                    ["terminal_status"] = "completed"
                });
                return TranslationOutcome.Ok(translated, TimeSpan.Zero, started.Elapsed, started.Elapsed, generationId: generationId);
            }

            var errorCode = response.Payload["error_code"]?.GetValue<string>() ?? "INTERNAL_ERROR";
            var retryable = response.Payload["retryable"]?.GetValue<bool>() ?? ErrorCatalog.Get(errorCode).Retryable;
            _lastErrorCode = errorCode;
            return TranslationOutcome.Error(errorCode, retryable, started.Elapsed);
        }
        catch (BridgeException ex)
        {
            _lastErrorCode = ex.ErrorCode;
            return TranslationOutcome.Error(ex.ErrorCode, ErrorCatalog.Get(ex.ErrorCode).Retryable, started.Elapsed);
        }
        finally
        {
            _pending.TryRemove(job.RequestId, out _);
            _requestCancellations.TryRemove(job.RequestId, out _);
        }
    }

    public Task<TranslationOutcome> SelfTestAsync(CancellationToken cancellationToken) => TranslateAsync(
        new TranslationJob(
            Guid.NewGuid().ToString("D"),
            BridgeConstants.ChromiumLocalModelId,
            ProviderId,
            BridgeConstants.SourceLanguage,
            BridgeConstants.TargetLanguage,
            "Проверка локального перевода HDT 4810.",
            DateTimeOffset.UtcNow.AddSeconds(20)),
        cancellationToken);

    public async Task CancelAsync(string requestId)
    {
        if (_requestCancellations.TryGetValue(requestId, out var cancellation))
        {
            cancellation.Cancel();
        }

        NativePipeConnection? connection;
        lock (_connectionLock)
        {
            connection = _connection;
        }
        if (connection is not null)
        {
            await SendCancelBestEffortAsync(connection, requestId, "coordinator_cancelled").ConfigureAwait(false);
        }
    }

    private async Task AcceptLoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = new NamedPipeServerStream(
                    _discovery.PipeName,
                    PipeDirection.InOut,
                    maxNumberOfServerInstances: 1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);

                var first = await NativeFraming.ReadEnvelopeAsync(pipe, _stop.Token).ConfigureAwait(false);
                if (first?.Type != "hello" || !ValidateNativeHostHello(first.Payload))
                {
                    _lastErrorCode = "IPC_AUTH_FAILED";
                    pipe.Dispose();
                    continue;
                }

                NativePipeConnection connection;
                lock (_connectionLock)
                {
                    if (_connection?.IsConnected == true)
                    {
                        pipe.Dispose();
                        continue;
                    }
                    connection = new NativePipeConnection(pipe, OnEnvelopeAsync, OnDisconnected);
                    _connection = connection;
                    pipe = null;
                }
                _logger.Info("native", "host_connected", new Dictionary<string, object?>
                {
                    ["protocol_version"] = BridgeConstants.ProtocolVersion,
                    ["product_version"] = BridgeConstants.ProductVersion
                });
                await connection.RunAsync(_stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                pipe?.Dispose();
                break;
            }
            catch (Exception ex)
            {
                pipe?.Dispose();
                _lastErrorCode = ex is BridgeException bridge ? bridge.ErrorCode : "INTERNAL_ERROR";
                _logger.Error("native", "accept_failed", _lastErrorCode, new Dictionary<string, object?>
                {
                    ["exception"] = ex.GetType().Name
                });
                try
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(250), _stop.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private bool ValidateNativeHostHello(JsonObject payload)
    {
        return NativeHostHandshake.IsValidRelayHello(payload, _discovery);
    }

    private Task OnEnvelopeAsync(ProtocolEnvelope envelope)
    {
        switch (envelope.Type)
        {
            case "hello":
                StoreExtensionHello(envelope.Payload);
                break;
            case "result":
                var requestId = envelope.Payload["request_id"]?.GetValue<string>() ?? string.Empty;
                if (_pending.TryGetValue(requestId, out var pending) && !_terminalIds.Contains(requestId))
                {
                    pending.TrySetResult(envelope);
                }
                break;
            case "error":
                var errorRequestId = envelope.Payload["request_id"]?.GetValue<string>() ?? string.Empty;
                if (_initializations.TryGetValue(errorRequestId, out var initialization))
                {
                    var initializationCode = ReadString(envelope.Payload, "error_code") ?? "LOCAL_INITIALIZATION_FAILED";
                    initialization.TrySetException(new BridgeException(initializationCode, ErrorCatalog.Get(initializationCode).UserMessageRu));
                }
                else if (_pending.TryGetValue(errorRequestId, out var errorPending) && !_terminalIds.Contains(errorRequestId))
                {
                    errorPending.TrySetResult(envelope);
                }
                break;
            case "capabilities":
                StoreCapabilities(envelope.Payload);
                break;
            case "diagnostic":
                LogExtensionDiagnostic(envelope.Payload);
                break;
            case "heartbeat":
                break;
            default:
                throw new BridgeException("IPC_PROTOCOL_MISMATCH", $"Unexpected extension message type '{envelope.Type}'.");
        }
        return Task.CompletedTask;
    }

    private void StoreExtensionHello(JsonObject payload)
    {
        var instanceId = payload["instance_id"]?.GetValue<string>();
        if (instanceId != BridgeConstants.ExtensionId ||
            payload["protocol_version"]?.GetValue<string>() != BridgeConstants.ProtocolVersion)
        {
            throw new BridgeException("IPC_AUTH_FAILED", "Extension identity or protocol version is invalid.");
        }

        ExtensionInstanceId = instanceId;
        ExtensionVersion = payload["extension_version"]?.GetValue<string>();
        if (payload["supported_features"] is JsonArray features)
        {
            ExtensionSupportedFeatures = features
                .Select(feature => feature?.GetValue<string>())
                .Where(feature => !string.IsNullOrWhiteSpace(feature))
                .Select(feature => feature!)
                .Take(32)
                .ToArray();
        }
        _logger.Info("extension", "hello", new Dictionary<string, object?>
        {
            ["extension_id"] = ExtensionInstanceId,
            ["extension_version"] = ExtensionVersion
        });
    }

    private void StoreCapabilities(JsonObject payload)
    {
        BrowserUserAgent = ReadString(payload, "browser_version");
        DocumentContext = ReadString(payload, "document_context");
        var state = ReadString(payload, "language_pair_state") ?? "unknown";
        var readiness = state switch
        {
            "available" => "ready",
            "downloadable" => "setup_required",
            "downloading" => "initializing",
            _ => state
        };
        var errorCode = ReadString(payload, "error_code");
        _localSnapshot = new ProviderRuntimeSnapshot(
            ProviderId,
            DisplayName,
            readiness,
            errorCode,
            ReadInt(payload, "warm_latency_ms"),
            "Completed text is processed by the browser-local Translator API; a language pack may be downloaded.",
            "Requires the permission-minimized local-provider extension and explicit language-pack initialization when needed.");
        _logger.Info("extension", "capabilities", new Dictionary<string, object?>
        {
            ["provider_id"] = ProviderId,
            ["language_pair_state"] = state
        });
        if (state == "available")
        {
            foreach (var completion in _initializations.Values)
            {
                completion.TrySetResult(true);
            }
        }
        else if (state == "unavailable" && errorCode is not null)
        {
            foreach (var completion in _initializations.Values)
            {
                completion.TrySetException(new BridgeException(errorCode, ErrorCatalog.Get(errorCode).UserMessageRu));
            }
        }
    }

    private void LogExtensionDiagnostic(JsonObject payload)
    {
        _logger.Info("extension", "diagnostic", new Dictionary<string, object?>
        {
            ["request_id"] = ReadString(payload, "request_id"),
            ["provider_id"] = ProviderId,
            ["phase"] = ReadString(payload, "phase"),
            ["error_code"] = ReadString(payload, "error_code"),
            ["retryable"] = ReadBool(payload, "retryable"),
            ["duration_ms"] = ReadInt(payload, "duration_ms"),
            ["source_chars"] = ReadInt(payload, "source_chars"),
            ["result_chars"] = ReadInt(payload, "result_chars")
        });
    }

    private void OnDisconnected(NativePipeConnection connection)
    {
        lock (_connectionLock)
        {
            if (ReferenceEquals(_connection, connection))
            {
                _connection = null;
            }
        }

        _lastErrorCode = "EXTENSION_NOT_CONNECTED";
        foreach (var (requestId, pending) in _pending.ToArray())
        {
            if (_pending.TryRemove(requestId, out _))
            {
                pending.TrySetResult(ProtocolEnvelope.Create("error", new JsonObject
                {
                    ["request_id"] = requestId,
                    ["provider_id"] = BridgeConstants.ChromiumLocalProviderId,
                    ["error_code"] = "EXTENSION_NOT_CONNECTED",
                    ["retryable"] = true,
                    ["classification"] = "retryable",
                    ["user_message_ru"] = ErrorCatalog.Get("EXTENSION_NOT_CONNECTED").UserMessageRu
                }));
            }
        }
        foreach (var initialization in _initializations.Values)
        {
            initialization.TrySetException(new BridgeException("EXTENSION_NOT_CONNECTED", ErrorCatalog.Get("EXTENSION_NOT_CONNECTED").UserMessageRu));
        }
        _logger.Warn("native", "extension_disconnected");
    }

    private static async Task SendCancelBestEffortAsync(NativePipeConnection connection, string requestId, string reason)
    {
        try
        {
            await connection.SendAsync(ProtocolEnvelope.Create("cancel", new JsonObject
            {
                ["request_id"] = requestId,
                ["reason"] = reason
            }), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or
                                   BridgeException { ErrorCode: "EXTENSION_NOT_CONNECTED" })
        {
        }
    }

    private static string? ReadString(JsonObject payload, string key) =>
        payload[key] is JsonValue value && value.TryGetValue<string>(out var parsed) ? parsed : null;

    private static bool? ReadBool(JsonObject payload, string key) =>
        payload[key] is JsonValue value && value.TryGetValue<bool>(out var parsed) ? parsed : null;

    private static int? ReadInt(JsonObject payload, string key) =>
        payload[key] is JsonValue value && value.TryGetValue<int>(out var parsed) ? parsed : null;

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        foreach (var cancellation in _requestCancellations.Values)
        {
            cancellation.Cancel();
        }
        foreach (var initialization in _initializations.Values)
        {
            initialization.TrySetCanceled(_stop.Token);
        }

        NativePipeConnection? connection;
        lock (_connectionLock)
        {
            connection = _connection;
            _connection = null;
        }
        connection?.Dispose();

        if (_acceptLoop is not null)
        {
            try
            {
                await _acceptLoop.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
            {
            }
        }

        var discoveryDeleted = false;
        try
        {
            File.Delete(_paths.NativeDiscoveryPath);
            discoveryDeleted = !File.Exists(_paths.NativeDiscoveryPath);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        _logger.Info("native", "session_cleanup", new Dictionary<string, object?>
        {
            ["discovery_deleted"] = discoveryDeleted
        });
        _stop.Dispose();
    }
}

internal sealed class NativePipeConnection : IDisposable
{
    private readonly NamedPipeServerStream _stream;
    private readonly Func<ProtocolEnvelope, Task> _onEnvelope;
    private readonly Action<NativePipeConnection> _onDisconnected;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly object _lifetimeLock = new();
    private int _activeSends;
    private int _disposed;

    public NativePipeConnection(
        NamedPipeServerStream stream,
        Func<ProtocolEnvelope, Task> onEnvelope,
        Action<NativePipeConnection> onDisconnected)
    {
        _stream = stream;
        _onEnvelope = onEnvelope;
        _onDisconnected = onDisconnected;
    }

    public bool IsConnected => _disposed == 0 && _stream.IsConnected;

    public async Task SendAsync(ProtocolEnvelope envelope, CancellationToken cancellationToken)
    {
        lock (_lifetimeLock)
        {
            if (_disposed != 0)
            {
                throw new BridgeException("EXTENSION_NOT_CONNECTED", "Native pipe connection is closed.");
            }
            _activeSends++;
        }

        try
        {
            await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await NativeFraming.WriteEnvelopeAsync(_stream, envelope, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _writeLock.Release();
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            throw new BridgeException("EXTENSION_NOT_CONNECTED", "Native pipe connection closed during write.", ex);
        }
        finally
        {
            var disposeWriteLock = false;
            lock (_lifetimeLock)
            {
                _activeSends--;
                disposeWriteLock = _disposed != 0 && _activeSends == 0;
            }
            if (disposeWriteLock)
            {
                _writeLock.Dispose();
            }
        }
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested && _stream.IsConnected)
            {
                var envelope = await NativeFraming.ReadEnvelopeAsync(_stream, cancellationToken).ConfigureAwait(false);
                if (envelope is null)
                {
                    break;
                }
                await _onEnvelope(envelope).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or BridgeException)
        {
        }
        finally
        {
            Dispose();
            _onDisconnected(this);
        }
    }

    public void Dispose()
    {
        var disposeWriteLock = false;
        lock (_lifetimeLock)
        {
            if (_disposed != 0)
            {
                return;
            }
            _disposed = 1;
            _stream.Dispose();
            disposeWriteLock = _activeSends == 0;
        }
        if (disposeWriteLock)
        {
            _writeLock.Dispose();
        }
    }
}
