using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HandyLocalChromeTranslatorBridge.Core;

public sealed class OpenAiCompatServer : IAsyncDisposable
{
    private static readonly HashSet<string> ChatRequestKeys = new(StringComparer.Ordinal)
    {
        "messages", "model", "reasoning_effort", "stream"
    };
    private static readonly HashSet<string> MessageKeys = new(StringComparer.Ordinal)
    {
        "content", "role"
    };

    private readonly BridgeConfig _config;
    private readonly string _bearerToken;
    private readonly ITranslatorDispatcher _dispatcher;
    private readonly IProductReadinessSource? _productReadiness;
    private readonly IAcceptanceRuntime? _acceptanceRuntime;
    private readonly IRuntimeIdentitySource? _runtimeIdentity;
    private readonly SafeLogger _logger;
    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _admission;
    private readonly ConcurrentDictionary<long, Task> _activeRequests = new();
    private Task? _loop;
    private long _requestSequence;

    public OpenAiCompatServer(
        BridgeConfig config,
        string bearerToken,
        ITranslatorDispatcher dispatcher,
        SafeLogger logger,
        IProductReadinessSource? productReadiness = null,
        IAcceptanceRuntime? acceptanceRuntime = null,
        IRuntimeIdentitySource? runtimeIdentity = null)
    {
        _config = config;
        _bearerToken = bearerToken;
        _dispatcher = dispatcher;
        _logger = logger;
        _productReadiness = productReadiness;
        _acceptanceRuntime = acceptanceRuntime;
        _runtimeIdentity = runtimeIdentity;
        _admission = new SemaphoreSlim(config.Bridge.HttpConcurrencyLimit, config.Bridge.HttpConcurrencyLimit);
    }

    public string BaseUrl => $"http://127.0.0.1:{_config.Bridge.Port}/v1";
    public bool IsRunning => _listener.IsListening;
    public int ActiveRequestCount => _activeRequests.Count;

    public void Start()
    {
        if (_listener.IsListening)
        {
            return;
        }

        _listener.Prefixes.Add($"http://127.0.0.1:{_config.Bridge.Port}/");
        try
        {
            _listener.Start();
        }
        catch (HttpListenerException ex)
        {
            throw new BridgeException("BRIDGE_PORT_CONFLICT", $"Cannot bind 127.0.0.1:{_config.Bridge.Port}.", ex);
        }

        _loop = Task.Run(AcceptLoopAsync);
        _logger.Info("http", "started", new Dictionary<string, object?>
        {
            ["host"] = "127.0.0.1",
            ["port"] = _config.Bridge.Port
        });
    }

    private async Task AcceptLoopAsync()
    {
        while (!_stop.IsCancellationRequested && _listener.IsListening)
        {
            try
            {
                var context = await _listener.GetContextAsync().WaitAsync(_stop.Token).ConfigureAwait(false);
                if (!_admission.Wait(0))
                {
                    await TryWriteErrorAsync(
                        context,
                        HttpStatusCode.ServiceUnavailable,
                        "HTTP_ADMISSION_FULL",
                        ErrorCatalog.Get("HTTP_ADMISSION_FULL").UserMessageRu,
                        CancellationToken.None).ConfigureAwait(false);
                    continue;
                }

                var id = Interlocked.Increment(ref _requestSequence);
                var task = HandleAdmittedContextAsync(context);
                _activeRequests[id] = task;
                _ = ObserveRequestAsync(id, task);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (HttpListenerException)
            {
                break;
            }
        }
    }

    private async Task ObserveRequestAsync(long id, Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        finally
        {
            _activeRequests.TryRemove(id, out _);
        }
    }

    private async Task HandleAdmittedContextAsync(HttpListenerContext context)
    {
        using var requestCancellation = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        requestCancellation.CancelAfter(_config.Bridge.RequestTimeoutMs);
        var deadlineUtc = DateTimeOffset.UtcNow.AddMilliseconds(_config.Bridge.RequestTimeoutMs);
        try
        {
            await HandleContextAsync(context, deadlineUtc, requestCancellation.Token).ConfigureAwait(false);
        }
        catch (BridgeException ex)
        {
            await TryWriteErrorAsync(
                context,
                StatusFor(ex.ErrorCode),
                ex.ErrorCode,
                ErrorCatalog.Get(ex.ErrorCode).UserMessageRu,
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await TryWriteErrorAsync(
                context,
                HttpStatusCode.GatewayTimeout,
                "TRANSLATION_TIMEOUT",
                ErrorCatalog.Get("TRANSLATION_TIMEOUT").UserMessageRu,
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or HttpListenerException or ObjectDisposedException)
        {
            _logger.Warn("http", "client_disconnected", new Dictionary<string, object?>
            {
                ["exception"] = ex.GetType().Name
            });
            requestCancellation.Cancel();
        }
        catch (Exception ex)
        {
            _logger.Error("http", "internal_error", "INTERNAL_ERROR", new Dictionary<string, object?>
            {
                ["exception"] = ex.GetType().Name
            });
            await TryWriteErrorAsync(
                context,
                HttpStatusCode.InternalServerError,
                "INTERNAL_ERROR",
                ErrorCatalog.Get("INTERNAL_ERROR").UserMessageRu,
                CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                context.Response.Close();
            }
            catch (ObjectDisposedException)
            {
            }
            try
            {
                _admission.Release();
            }
            catch (ObjectDisposedException)
            {
                // Shutdown may outlive the bounded drain window; the request is already terminal.
            }
        }
    }

    private async Task HandleContextAsync(HttpListenerContext context, DateTimeOffset deadlineUtc, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        if (!IsLoopback(context.Request.RemoteEndPoint?.Address))
        {
            await WriteErrorAsync(context, HttpStatusCode.Forbidden, "INVALID_REQUEST", "Only loopback clients are accepted.", cancellationToken).ConfigureAwait(false);
            return;
        }
        if (!IsValidHost(context.Request.UserHostName))
        {
            await WriteErrorAsync(context, HttpStatusCode.Forbidden, "INVALID_REQUEST", "Invalid Host header.", cancellationToken).ConfigureAwait(false);
            return;
        }
        if (HeaderBytes(context.Request) > _config.Bridge.MaxHeaderBytes)
        {
            await WriteErrorAsync(context, HttpStatusCode.RequestHeaderFieldsTooLarge, "HTTP_HEADERS_TOO_LARGE", ErrorCatalog.Get("HTTP_HEADERS_TOO_LARGE").UserMessageRu, cancellationToken).ConfigureAwait(false);
            return;
        }

        var path = context.Request.Url?.AbsolutePath ?? string.Empty;
        if (context.Request.HttpMethod == "GET" && path == "/health")
        {
            var identity = _runtimeIdentity?.Build(_config, _acceptanceRuntime?.IsActive == true) ?? new JsonObject
            {
                ["status"] = "live",
                ["product"] = BridgeConstants.ProductName,
                ["version"] = BridgeConstants.ProductVersion,
                ["provider_route"] = _config.SelectedProvider,
                ["acceptance_mode_active"] = _acceptanceRuntime?.IsActive == true
            };
            await WriteJsonAsync(context, HttpStatusCode.OK, identity, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (!IsAuthorized(context.Request.Headers["Authorization"]))
        {
            _logger.Error("http", "auth_failed", "BRIDGE_AUTH_FAILED");
            await WriteErrorAsync(context, HttpStatusCode.Unauthorized, "BRIDGE_AUTH_FAILED", "Invalid bearer token.", cancellationToken).ConfigureAwait(false);
            return;
        }

        if (context.Request.HttpMethod == "GET" && path == "/v1/models")
        {
            await WriteJsonAsync(context, HttpStatusCode.OK, new ModelsResponse { Data = TranslationProviders.PublicModels }, cancellationToken).ConfigureAwait(false);
            return;
        }
        if (context.Request.HttpMethod == "GET" && path == "/v1/readiness")
        {
            await WriteJsonAsync(context, HttpStatusCode.OK, BuildReadiness(), cancellationToken).ConfigureAwait(false);
            return;
        }
        if (context.Request.HttpMethod == "POST" && path == "/v1/chat/completions")
        {
            await HandleChatCompletionAsync(context, stopwatch, deadlineUtc, cancellationToken).ConfigureAwait(false);
            return;
        }

        await WriteErrorAsync(context, HttpStatusCode.NotFound, "INVALID_REQUEST", "Unsupported endpoint.", cancellationToken).ConfigureAwait(false);
    }

    private async Task HandleChatCompletionAsync(
        HttpListenerContext context,
        Stopwatch requestStopwatch,
        DateTimeOffset deadlineUtc,
        CancellationToken cancellationToken)
    {
        if (context.Request.ContentLength64 > _config.Bridge.MaxBodyBytes)
        {
            throw new BridgeException("INPUT_TOO_LARGE", "Request body exceeds configured limit.");
        }

        var requestJson = await ReadRequestBodyAsync(context.Request, cancellationToken).ConfigureAwait(false);
        var (requestedModel, sourceText) = ParseChatRequest(requestJson);
        var canonicalModel = TranslationProviders.NormalizeModelId(requestedModel);
        var providerId = TranslationProviders.ResolveProviderId(requestedModel, _config.SelectedProvider);
        if (sourceText.Length > _config.Bridge.MaxSourceChars)
        {
            throw new BridgeException("INPUT_TOO_LARGE", "Source text exceeds configured character limit.");
        }
        if (string.IsNullOrWhiteSpace(sourceText))
        {
            throw new BridgeException("EMPTY_SOURCE_TEXT", "Source text is empty.");
        }

        var requestId = ResolveAcceptanceRequestId(context.Request);
        var requestStartedAt = DateTimeOffset.UtcNow;
        var requestMetadata = new AcceptanceRequestMetadata(
            requestId,
            canonicalModel,
            providerId,
            Sha256(sourceText),
            sourceText.Length,
            requestStartedAt,
            deadlineUtc,
            TryComputeAcceptanceFingerprint(sourceText));
        TryObserveRequest(requestMetadata);
        _logger.Info("http", "request_received", new Dictionary<string, object?>
        {
            ["request_id"] = requestId,
            ["model_id"] = canonicalModel,
            ["requested_model_id"] = requestedModel,
            ["provider_id"] = providerId,
            ["source_language"] = _config.SourceLanguage,
            ["target_language"] = _config.TargetLanguage,
            ["source_chars"] = sourceText.Length
        });

        var job = new TranslationJob(
            requestId,
            canonicalModel,
            providerId,
            _config.SourceLanguage,
            _config.TargetLanguage,
            sourceText,
            deadlineUtc);
        TranslationOutcome outcome;
        try
        {
            outcome = _acceptanceRuntime is { IsActive: true }
                ? await _acceptanceRuntime.TryInjectFaultAsync(
                    new AcceptanceFaultRequest(requestId, canonicalModel, providerId, deadlineUtc),
                    cancellationToken).ConfigureAwait(false)
                    ?? await _dispatcher.TranslateAsync(job, cancellationToken).ConfigureAwait(false)
                : await _dispatcher.TranslateAsync(job, cancellationToken).ConfigureAwait(false);
        }
        catch (BridgeException ex)
        {
            TryObserveTerminal(requestMetadata, TranslationOutcome.Error(
                ex.ErrorCode,
                ErrorCatalog.Get(ex.ErrorCode).Retryable,
                DateTimeOffset.UtcNow - requestStartedAt));
            throw;
        }
        catch (OperationCanceledException)
        {
            TryObserveTerminal(requestMetadata, TranslationOutcome.Error(
                DateTimeOffset.UtcNow >= deadlineUtc ? "TRANSLATION_TIMEOUT" : "TRANSLATION_CANCELLED",
                DateTimeOffset.UtcNow >= deadlineUtc,
                DateTimeOffset.UtcNow - requestStartedAt));
            throw;
        }
        TryObserveTerminal(requestMetadata, outcome);

        if (!outcome.Success)
        {
            var code = outcome.ErrorCode ?? "INTERNAL_ERROR";
            _logger.Error("http", "request_failed", code, new Dictionary<string, object?>
            {
                ["request_id"] = requestId,
                ["provider_id"] = providerId,
                ["source_language"] = _config.SourceLanguage,
                ["target_language"] = _config.TargetLanguage,
                ["source_chars"] = sourceText.Length,
                ["total_ms"] = (int)requestStopwatch.Elapsed.TotalMilliseconds,
                ["terminal_status"] = code == "TRANSLATION_TIMEOUT" ? "expired" : "failed"
            });
            await WriteErrorAsync(context, StatusFor(code), code, ErrorCatalog.Get(code).UserMessageRu, cancellationToken).ConfigureAwait(false);
            return;
        }

        var completion = new JsonObject
        {
            ["id"] = $"chatcmpl-{requestId}",
            ["object"] = "chat.completion",
            ["created"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ["model"] = canonicalModel,
            ["choices"] = new JsonArray
            {
                new JsonObject
                {
                    ["index"] = 0,
                    ["message"] = new JsonObject
                    {
                        ["role"] = "assistant",
                        ["content"] = outcome.TranslatedText
                    },
                    ["finish_reason"] = "stop"
                }
            }
        };
        await WriteJsonAsync(context, HttpStatusCode.OK, completion, cancellationToken).ConfigureAwait(false);
    }

    private (string Model, string SourceText) ParseChatRequest(string json)
    {
        try
        {
            RejectDuplicateJsonFields(json);
            var parsed = JsonNode.Parse(json) as JsonObject
                         ?? throw new BridgeException("INVALID_REQUEST", "Chat request must be a JSON object.");
            RequireExactOrOptionalKeys(parsed, ChatRequestKeys, ["model", "messages"], "chat request");
            var model = RequiredString(parsed, "model");
            if (!TranslationProviders.IsAcceptedModelId(model))
            {
                throw new BridgeException("INVALID_REQUEST", "Unsupported model.");
            }
            if (parsed["stream"] is JsonValue streamValue &&
                (!streamValue.TryGetValue<bool>(out var stream) || stream))
            {
                throw new BridgeException("INVALID_REQUEST", "Streaming is not supported.");
            }
            if (parsed["reasoning_effort"] is JsonValue reasoningValue &&
                (!reasoningValue.TryGetValue<string>(out var reasoning) || reasoning is not ("none" or "minimal")))
            {
                throw new BridgeException("INVALID_REQUEST", "Unsupported reasoning_effort.");
            }

            var messages = parsed["messages"] as JsonArray
                           ?? throw new BridgeException("INVALID_REQUEST", "messages must be an array.");
            if (messages.Count is < 1 or > 8)
            {
                throw new BridgeException("INVALID_REQUEST", "messages count is invalid.");
            }
            var userMessages = new List<string>();
            foreach (var node in messages)
            {
                if (node is not JsonObject message)
                {
                    throw new BridgeException("INVALID_REQUEST", "Each message must be an object.");
                }
                RequireExactOrOptionalKeys(message, MessageKeys, MessageKeys, "message");
                var role = RequiredString(message, "role");
                var content = RequiredString(message, "content");
                if (role is not ("system" or "user"))
                {
                    throw new BridgeException("INVALID_REQUEST", "Unsupported message role.");
                }
                if (role == "user")
                {
                    userMessages.Add(content);
                }
            }
            if (userMessages.Count != 1)
            {
                throw new BridgeException("INVALID_REQUEST", "Exactly one user transcript message is required.");
            }
            return (model, userMessages[0]);
        }
        catch (BridgeException)
        {
            throw;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            throw new BridgeException("INVALID_REQUEST", "Chat request JSON is malformed.", ex);
        }
    }

    private JsonObject BuildReadiness()
    {
        var snapshot = _dispatcher.Snapshot;
        var selected = snapshot.Providers.TryGetValue(_config.SelectedProvider, out var provider)
            ? provider.Readiness
            : "unknown";
        var providerReady = selected == "ready";
        var product = _productReadiness?.Snapshot ?? new ProductReadinessSnapshot();
        var globalReady = IsRunning && providerReady && product.RequiredUserFlowGatesPass;
        return new JsonObject
        {
            ["global_ready"] = globalReady,
            ["status"] = globalReady ? "ready" : "not_ready",
            ["selected_provider"] = _config.SelectedProvider,
            ["acceptance_authority"] = new JsonObject
            {
                ["validated"] = product.HasValidatedAcceptanceAuthority,
                ["session_id"] = product.AcceptanceSessionId?.ToString("D"),
                ["report_sha256"] = product.AcceptanceReportSha256,
                ["ledger_id"] = product.LedgerId,
                ["ledger_entry_sha256"] = product.LedgerEntrySha256
            },
            ["gates"] = new JsonObject
            {
                ["bridge_listener"] = IsRunning ? "pass" : "fail",
                ["selected_provider"] = providerReady ? "pass" : selected,
                ["edge_playwright_web_runtime"] = GateForProvider(snapshot, BridgeConstants.GoogleTranslateWebProviderId),
                ["local_extension_runtime"] = GateForProvider(snapshot, BridgeConstants.ChromiumLocalProviderId),
                ["handy_detected"] = product.HandyDetected,
                ["handy_configured"] = product.HandyConfigured,
                ["translated_hotkey"] = product.TranslatedHotkeyGate,
                ["translated_hotkey_configured"] = product.TranslatedHotkeyConfigured,
                ["translated_hotkey_tested"] = product.TranslatedHotkeyTested,
                ["fail_closed"] = product.FailClosedProven,
                ["last_end_to_end_smoke"] = product.LastEndToEndSmoke
            }
        };
    }

    private static string GateForProvider(RuntimeSnapshot snapshot, string providerId)
    {
        if (!snapshot.Providers.TryGetValue(providerId, out var provider))
        {
            return "unknown";
        }
        return provider.Readiness == "ready" ? "pass" : provider.Readiness;
    }

    private async Task<string> ReadRequestBodyAsync(HttpListenerRequest request, CancellationToken cancellationToken)
    {
        if (request.ContentLength64 < 0)
        {
            throw new BridgeException("INVALID_REQUEST", "Content-Length is required.");
        }
        if (request.ContentLength64 > _config.Bridge.MaxBodyBytes)
        {
            throw new BridgeException("INPUT_TOO_LARGE", "Request body exceeds configured limit.");
        }

        using var stream = new MemoryStream((int)Math.Max(0, request.ContentLength64));
        var buffer = new byte[8192];
        while (true)
        {
            var read = await request.InputStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }
            if (stream.Length + read > _config.Bridge.MaxBodyBytes)
            {
                throw new BridgeException("INPUT_TOO_LARGE", "Request body exceeds configured limit.");
            }
            await stream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        try
        {
            return new UTF8Encoding(false, true).GetString(stream.ToArray());
        }
        catch (DecoderFallbackException ex)
        {
            throw new BridgeException("INVALID_REQUEST", "Request body is not valid UTF-8.", ex);
        }
    }

    private bool IsAuthorized(string? authorization)
    {
        const string prefix = "Bearer ";
        if (authorization is null || !authorization.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }
        var supplied = authorization[prefix.Length..].Trim();
        var a = Encoding.UTF8.GetBytes(supplied);
        var b = Encoding.UTF8.GetBytes(_bearerToken);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    private string ResolveAcceptanceRequestId(HttpListenerRequest request)
    {
        const string headerName = "X-Handy-Acceptance-Request-Id";
        var values = request.Headers.GetValues(headerName);
        if (values is null)
        {
            return Guid.NewGuid().ToString("D");
        }
        if (_acceptanceRuntime is not { IsActive: true } || values.Length != 1 ||
            !Guid.TryParseExact(values[0], "D", out var parsed) || parsed == Guid.Empty)
        {
            throw new BridgeException("INVALID_REQUEST", "Acceptance request correlation header is invalid or inactive.");
        }
        return parsed.ToString("D");
    }

    private bool IsValidHost(string? host) =>
        string.Equals(host, $"127.0.0.1:{_config.Bridge.Port}", StringComparison.OrdinalIgnoreCase);

    private static bool IsLoopback(IPAddress? address) => address is not null && IPAddress.IsLoopback(address);

    private static int HeaderBytes(HttpListenerRequest request)
    {
        var total = 0;
        foreach (var key in request.Headers.AllKeys)
        {
            if (key is null)
            {
                continue;
            }
            total += Encoding.UTF8.GetByteCount(key) + 2;
            foreach (var value in request.Headers.GetValues(key) ?? [])
            {
                total += Encoding.UTF8.GetByteCount(value) + 2;
            }
        }
        return total;
    }

    private static HttpStatusCode StatusFor(string code) => code switch
    {
        "INPUT_TOO_LARGE" => HttpStatusCode.RequestEntityTooLarge,
        "HTTP_HEADERS_TOO_LARGE" => HttpStatusCode.RequestHeaderFieldsTooLarge,
        "QUEUE_FULL" or "HTTP_ADMISSION_FULL" => HttpStatusCode.ServiceUnavailable,
        "TRANSLATION_TIMEOUT" => HttpStatusCode.GatewayTimeout,
        "TRANSLATION_CANCELLED" => HttpStatusCode.RequestTimeout,
        "INVALID_REQUEST" or "EMPTY_SOURCE_TEXT" or "IPC_PROTOCOL_MISMATCH" => HttpStatusCode.BadRequest,
        _ => HttpStatusCode.ServiceUnavailable
    };

    private void TryObserveRequest(AcceptanceRequestMetadata metadata)
    {
        if (_acceptanceRuntime is not { IsActive: true })
        {
            return;
        }
        try
        {
            _acceptanceRuntime.ObserveRequest(metadata);
        }
        catch (Exception ex)
        {
            _logger.Error("acceptance", "observer_failed", "INTERNAL_ERROR", new Dictionary<string, object?>
            {
                ["request_id"] = metadata.RequestId,
                ["exception"] = ex.GetType().Name
            });
        }
    }

    private void TryObserveTerminal(AcceptanceRequestMetadata request, TranslationOutcome outcome)
    {
        if (_acceptanceRuntime is not { IsActive: true })
        {
            return;
        }
        try
        {
            var result = outcome.Success ? outcome.TranslatedText : null;
            var provenance = outcome.Provenance;
            _acceptanceRuntime.ObserveTerminal(new AcceptanceTerminalMetadata(
                request.RequestId,
                request.ModelId,
                request.ProviderId,
                outcome.Success,
                outcome.ErrorCode,
                outcome.GenerationId ?? provenance?.GenerationId,
                result is null ? null : Sha256(result),
                result?.Length,
                provenance?.SourceReadbackHash,
                provenance?.ResultHash,
                provenance?.WitnessResultHash,
                provenance?.InputStrategy,
                provenance?.RuntimeVersion,
                provenance?.BrowserVersion,
                provenance?.TargetMutationObserved,
                (int)outcome.TotalDuration.TotalMilliseconds,
                DateTimeOffset.UtcNow,
                result is null ? null : TryComputeAcceptanceFingerprint(result)));
        }
        catch (Exception ex)
        {
            _logger.Error("acceptance", "observer_failed", "INTERNAL_ERROR", new Dictionary<string, object?>
            {
                ["request_id"] = request.RequestId,
                ["exception"] = ex.GetType().Name
            });
        }
    }

    private string? TryComputeAcceptanceFingerprint(string value)
    {
        if (_acceptanceRuntime is not { IsActive: true })
        {
            return null;
        }
        try
        {
            return _acceptanceRuntime.ComputeFingerprint(value);
        }
        catch (Exception ex)
        {
            _logger.Error("acceptance", "fingerprint_failed", "INTERNAL_ERROR", new Dictionary<string, object?>
            {
                ["exception"] = ex.GetType().Name
            });
            return null;
        }
    }

    private static string Sha256(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static async Task WriteJsonAsync(
        HttpListenerContext context,
        HttpStatusCode status,
        object body,
        CancellationToken cancellationToken)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(body, NativeProtocolJson.Options);
        context.Response.StatusCode = (int)status;
        context.Response.ContentType = "application/json; charset=utf-8";
        context.Response.ContentLength64 = bytes.Length;
        await context.Response.OutputStream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        context.Response.Close();
    }

    private static Task WriteErrorAsync(
        HttpListenerContext context,
        HttpStatusCode status,
        string code,
        string message,
        CancellationToken cancellationToken) =>
        WriteJsonAsync(context, status, new JsonObject
        {
            ["error"] = new JsonObject
            {
                ["message"] = message,
                ["type"] = "bridge_error",
                ["code"] = code
            }
        }, cancellationToken);

    private static async Task TryWriteErrorAsync(
        HttpListenerContext context,
        HttpStatusCode status,
        string code,
        string message,
        CancellationToken cancellationToken)
    {
        try
        {
            await WriteErrorAsync(context, status, code, message, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or HttpListenerException or ObjectDisposedException or InvalidOperationException)
        {
        }
    }

    private static void RequireExactOrOptionalKeys(
        JsonObject value,
        IEnumerable<string> allowedKeys,
        IEnumerable<string> requiredKeys,
        string label)
    {
        var allowed = new HashSet<string>(allowedKeys, StringComparer.Ordinal);
        if (value.Any(pair => !allowed.Contains(pair.Key)) || requiredKeys.Any(key => !value.ContainsKey(key)))
        {
            throw new BridgeException("INVALID_REQUEST", $"{label} fields are invalid.");
        }
    }

    private static string RequiredString(JsonObject value, string key)
    {
        if (value[key] is JsonValue jsonValue && jsonValue.TryGetValue<string>(out var parsed))
        {
            return parsed;
        }
        throw new BridgeException("INVALID_REQUEST", $"{key} must be a string.");
    }

    private static void RejectDuplicateJsonFields(string json)
    {
        using var document = JsonDocument.Parse(json);
        RejectDuplicateJsonFields(document.RootElement, "request");
    }

    private static void RejectDuplicateJsonFields(JsonElement element, string path)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name))
                {
                    throw new BridgeException("INVALID_REQUEST", $"Duplicate JSON field '{path}.{property.Name}'.");
                }
                RejectDuplicateJsonFields(property.Value, $"{path}.{property.Name}");
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var item in element.EnumerateArray())
            {
                RejectDuplicateJsonFields(item, $"{path}[{index++}]");
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        if (_listener.IsListening)
        {
            _listener.Stop();
        }
        _listener.Close();
        if (_loop is not null)
        {
            try
            {
                await _loop.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
            {
            }
        }

        var active = _activeRequests.Values.ToArray();
        if (active.Length > 0)
        {
            try
            {
                await Task.WhenAll(active).WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException or IOException)
            {
            }
        }
        _admission.Dispose();
        _stop.Dispose();
    }
}
