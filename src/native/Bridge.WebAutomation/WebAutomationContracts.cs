using HandyLocalChromeTranslatorBridge.Core;

namespace HandyLocalChromeTranslatorBridge.WebAutomation;

public sealed record IsolatedWebTranslationResult(
    string TranslatedText,
    TranslationProvenance Provenance);

public sealed record WebTranslationPhaseTimings(
    int BrowserStartMilliseconds,
    int PageReadyMilliseconds,
    int ClearPreviousMilliseconds,
    int SubmitSourceMilliseconds,
    int VerifyLanguagesMilliseconds,
    int ResultWaitMilliseconds,
    int WitnessMilliseconds);

public interface IWebTranslationTimingSource
{
    WebTranslationPhaseTimings? LastTranslationTimings { get; }
}

public interface IIsolatedGoogleTranslateEngine : IAsyncDisposable
{
    bool IsReady { get; }
    string BrowserVersion { get; }
    string CurrentPhase { get; }
    Task InitializeAsync(DateTimeOffset deadlineUtc, CancellationToken cancellationToken);
    Task<IsolatedWebTranslationResult> TranslateAsync(TranslationJob job, CancellationToken cancellationToken);
    Task ResetAsync(CancellationToken cancellationToken);
}
