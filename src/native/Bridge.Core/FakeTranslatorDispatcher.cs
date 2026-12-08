namespace HandyLocalChromeTranslatorBridge.Core;

public sealed class FakeTranslatorDispatcher : ITranslatorDispatcher
{
    private readonly Func<TranslationJob, TranslationOutcome> _handler;

    public FakeTranslatorDispatcher(Func<TranslationJob, TranslationOutcome>? handler = null)
    {
        _handler = handler ?? (job => TranslationOutcome.Ok($"translated:{job.SourceText}", TimeSpan.Zero, TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1)));
    }

    public RuntimeSnapshot Snapshot { get; private set; } = new(
        true,
        true,
        "test",
        0,
        null,
        BridgeConstants.GoogleTranslateWebProviderId,
        BridgeConstants.ExtensionId,
        "0.0.0-test",
        "test-user-agent",
        "test",
        ["test"],
        TranslationProviders.DefaultProviderSnapshots());

    public Task<TranslationOutcome> TranslateAsync(TranslationJob job, CancellationToken cancellationToken) =>
        Task.FromResult(_handler(job));
}
