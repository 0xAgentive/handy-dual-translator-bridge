using System.Text.Json.Serialization;
using System.Text.Json.Nodes;

namespace HandyLocalChromeTranslatorBridge.Core;

public sealed record TranslationJob(
    string RequestId,
    string ModelId,
    string ProviderId,
    string SourceLanguage,
    string TargetLanguage,
    string SourceText,
    DateTimeOffset DeadlineUtc);

public sealed record TranslationOutcome(
    bool Success,
    string? TranslatedText,
    string? ErrorCode,
    bool Retryable,
    TimeSpan QueueWait,
    TimeSpan TranslationDuration,
    TimeSpan TotalDuration,
    TranslationProvenance? Provenance = null,
    string? GenerationId = null)
{
    public static TranslationOutcome Ok(
        string text,
        TimeSpan queueWait,
        TimeSpan translationDuration,
        TimeSpan totalDuration,
        TranslationProvenance? provenance = null,
        string? generationId = null) =>
        new(true, text, null, false, queueWait, translationDuration, totalDuration, provenance, generationId);

    public static TranslationOutcome Error(string code, bool retryable, TimeSpan totalDuration) =>
        new(false, null, code, retryable, TimeSpan.Zero, TimeSpan.Zero, totalDuration);
}

public sealed record TranslationProvenance(
    string ProviderId,
    string TransportRoute,
    string InputStrategy,
    string RuntimeVersion,
    string BrowserVersion,
    string LocatorStrategyId,
    string WitnessStrategyId,
    string SourceHash,
    string SourceReadbackHash,
    string ResultHash,
    string WitnessResultHash,
    string ContextPolicy,
    string ManualGateState,
    string GenerationId = "",
    bool TargetMutationObserved = false);

public sealed record RuntimeSnapshot(
    bool NativeBridgeRunning,
    bool ExtensionConnected,
    string TranslatorState,
    int QueueDepth,
    string? LastErrorCode,
    string ActiveProviderId,
    string? ExtensionId,
    string? ExtensionVersion,
    string? BrowserUserAgent,
    string? DocumentContext,
    IReadOnlyList<string> ExtensionSupportedFeatures,
    IReadOnlyDictionary<string, ProviderRuntimeSnapshot> Providers);

public sealed record ProviderRuntimeSnapshot(
    string ProviderId,
    string DisplayName,
    string Readiness,
    string? LastErrorCode,
    int? WarmLatencyMs,
    string PrivacyBehavior,
    string SetupRequirements);

public interface ITranslatorDispatcher
{
    RuntimeSnapshot Snapshot { get; }
    Task<TranslationOutcome> TranslateAsync(TranslationJob job, CancellationToken cancellationToken);
}

public sealed record AcceptanceFaultRequest(
    string RequestId,
    string ModelId,
    string ProviderId,
    DateTimeOffset DeadlineUtc);

public sealed record AcceptanceRequestMetadata(
    string RequestId,
    string ModelId,
    string ProviderId,
    string SourceHash,
    int SourceChars,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset DeadlineUtc,
    string? SourceFingerprint = null);

public sealed record AcceptanceTerminalMetadata(
    string RequestId,
    string ModelId,
    string ProviderId,
    bool Success,
    string? ErrorCode,
    string? GenerationId,
    string? ResultHash,
    int? ResultChars,
    string? SourceReadbackHash,
    string? PageResultHash,
    string? WitnessResultHash,
    string? InputStrategy,
    string? RuntimeVersion,
    string? BrowserVersion,
    bool? TargetMutationObserved,
    int TotalMilliseconds,
    DateTimeOffset CompletedAtUtc,
    string? ResultFingerprint = null);

public interface IAcceptanceRuntime
{
    bool IsActive { get; }
    string? ComputeFingerprint(string value) => null;
    ValueTask<TranslationOutcome?> TryInjectFaultAsync(
        AcceptanceFaultRequest request,
        CancellationToken cancellationToken);
    void ObserveRequest(AcceptanceRequestMetadata request);
    void ObserveTerminal(AcceptanceTerminalMetadata terminal);
}

public interface ITranslationProvider : IAsyncDisposable
{
    string ProviderId { get; }
    string ModelId { get; }
    string DisplayName { get; }
    IReadOnlyDictionary<string, object?> Capabilities { get; }
    ProviderRuntimeSnapshot CurrentSnapshot { get; }
    Task<ProviderRuntimeSnapshot> GetReadinessAsync(CancellationToken cancellationToken);
    Task InitializeAsync(CancellationToken cancellationToken);
    Task<TranslationOutcome> TranslateAsync(TranslationJob job, CancellationToken cancellationToken);
    Task<TranslationOutcome> SelfTestAsync(CancellationToken cancellationToken);
    Task CancelAsync(string requestId);
    Task ResetAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

public static class TranslationProviders
{
    public static readonly ModelEntry[] PublicModels =
    [
        new() { Id = BridgeConstants.SelectedModelId, OwnedBy = "handy-dual-translator" },
        new() { Id = BridgeConstants.GoogleTranslateWebModelId, OwnedBy = "google-translate-web" },
        new() { Id = BridgeConstants.ChromiumLocalModelId, OwnedBy = "chromium-local" }
    ];

    public static bool IsProviderId(string value) =>
        value is BridgeConstants.GoogleTranslateWebProviderId or BridgeConstants.ChromiumLocalProviderId;

    public static bool IsPublicModelId(string value) =>
        PublicModels.Any(model => model.Id == value);

    public static bool IsAcceptedModelId(string value) =>
        IsPublicModelId(value) || value == BridgeConstants.LegacyModelId;

    public static string NormalizeModelId(string requestedModelId) =>
        requestedModelId == BridgeConstants.LegacyModelId ? BridgeConstants.SelectedModelId : requestedModelId;

    public static string ResolveProviderId(string requestedModelId, string selectedProviderId) =>
        requestedModelId switch
        {
            BridgeConstants.GoogleTranslateWebModelId => BridgeConstants.GoogleTranslateWebProviderId,
            BridgeConstants.ChromiumLocalModelId => BridgeConstants.ChromiumLocalProviderId,
            BridgeConstants.SelectedModelId or BridgeConstants.LegacyModelId => selectedProviderId,
            _ => throw new BridgeException("INVALID_REQUEST", $"Unsupported model '{requestedModelId}'.")
        };

    public static IReadOnlyDictionary<string, ProviderRuntimeSnapshot> DefaultProviderSnapshots() =>
        new Dictionary<string, ProviderRuntimeSnapshot>(StringComparer.Ordinal)
        {
            [BridgeConstants.GoogleTranslateWebProviderId] = new(
                BridgeConstants.GoogleTranslateWebProviderId,
                "Google Translate - веб-версия",
                "unknown",
                null,
                null,
                "Uses the consumer Google Translate page over the network in a product-owned non-persistent headless Edge context; normal logs omit transcript, translation text, and source-bearing URLs.",
                "Requires installed Microsoft Edge Stable and the packaged Playwright driver; it never uses the owner browser profile."),
            [BridgeConstants.ChromiumLocalProviderId] = new(
                BridgeConstants.ChromiumLocalProviderId,
                "Локальный переводчик Edge",
                "unknown",
                null,
                null,
                "Uses Chromium built-in Translator API after local language-pack setup; no Google Translate web page.",
                "May require a local language pack initialized by user gesture.")
        };
}

public static class ProviderProvenance
{
    public static string RequireMatchingProvider(JsonObject payload, string expectedProviderId)
    {
        var actualProviderId = payload["provider_id"]?.GetValue<string>();
        if (!string.Equals(actualProviderId, expectedProviderId, StringComparison.Ordinal))
        {
            throw new BridgeException(
                "PROVIDER_PROVENANCE_MISMATCH",
                $"Provider response provenance mismatch. Expected '{expectedProviderId}', got '{actualProviderId ?? "<missing>"}'.");
        }

        return actualProviderId!;
    }
}

public sealed class ModelsResponse
{
    [JsonPropertyName("object")]
    public string Object { get; init; } = "list";

    [JsonPropertyName("data")]
    public ModelEntry[] Data { get; init; } = TranslationProviders.PublicModels;
}

public sealed class ModelEntry
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = BridgeConstants.ModelId;

    [JsonPropertyName("object")]
    public string Object { get; init; } = "model";

    [JsonPropertyName("created")]
    public long Created { get; init; } = 1785856800;

    [JsonPropertyName("owned_by")]
    public string OwnedBy { get; init; } = "local-chrome";
}
