using System.Diagnostics;
using HandyLocalChromeTranslatorBridge.Core;
using Microsoft.Playwright;

namespace HandyLocalChromeTranslatorBridge.WebAutomation;

public sealed class GoogleTranslatePageDriver
{
    public const string DriverVersion = "2026-08-10.2";
    private const string ConsumerPage = "https://translate.google.com/?sl=ru&tl=en&hl=en&op=translate";
    private readonly GoogleTranslateWebSection _config;
    private readonly GoogleTranslateManualGateDetector _gateDetector;
    private readonly GoogleTranslateWitness _witness;
    private readonly Action<string>? _phaseChanged;

    public WebTranslationPhaseTimings? LastTranslationTimings { get; private set; }

    public GoogleTranslatePageDriver(
        GoogleTranslateWebSection config,
        GoogleTranslateManualGateDetector? gateDetector = null,
        GoogleTranslateWitness? witness = null,
        Action<string>? phaseChanged = null)
    {
        _config = config;
        _gateDetector = gateDetector ?? new GoogleTranslateManualGateDetector();
        _witness = witness ?? new GoogleTranslateWitness();
        _phaseChanged = phaseChanged;
    }

    public async Task InitializeAsync(IPage page, DateTimeOffset deadlineUtc, CancellationToken cancellationToken)
    {
        if (!IsConsumerPage(page.Url))
        {
            SetPhase("loading_page");
            await NavigateAsync(page, ConsumerPage, deadlineUtc, cancellationToken).ConfigureAwait(false);
        }

        SetPhase("verifying_page");
        await TryResolveConsentGateAsync(page, deadlineUtc, cancellationToken).ConfigureAwait(false);
        await _gateDetector.AssertClearAsync(page, cancellationToken).ConfigureAwait(false);
        _ = await GoogleTranslateLocators.ResolveSourceAsync(page, cancellationToken).ConfigureAwait(false);
    }

    private async Task TryResolveConsentGateAsync(IPage page, DateTimeOffset deadlineUtc, CancellationToken cancellationToken)
    {
        if (Uri.TryCreate(page.Url, UriKind.Absolute, out var parsed) &&
            parsed.Host.Equals("consent.google.com", StringComparison.OrdinalIgnoreCase))
        {
            SetPhase("resolving_consent");
            var rejectBtn = page.Locator("button:has-text('Reject all'), button:has-text('Отклонить все'), button[aria-label='Reject all'], button[aria-label='Отклонить все']").First;
            var acceptBtn = page.Locator("button:has-text('Accept all'), button:has-text('Принять все'), button[aria-label='Accept all'], button[aria-label='Принять все']").First;

            if (await rejectBtn.IsVisibleAsync().WaitAsync(cancellationToken).ConfigureAwait(false))
            {
                await rejectBtn.ClickAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            else if (await acceptBtn.IsVisibleAsync().WaitAsync(cancellationToken).ConfigureAwait(false))
            {
                await acceptBtn.ClickAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            try
            {
                await page.WaitForURLAsync(url => url.Contains("translate.google.com"), new PageWaitForURLOptions
                {
                    Timeout = RemainingMilliseconds(deadlineUtc)
                }).WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is TimeoutException or PlaywrightException)
            {
                // Fall through to validation
            }
        }

        try
        {
            var dialogConsent = page.Locator("[role='dialog'] button:has-text('Reject all'), [role='dialog'] button:has-text('Отклонить все'), [role='dialog'] button:has-text('Accept all'), [role='dialog'] button:has-text('Принять все')").First;
            if (await dialogConsent.IsVisibleAsync().WaitAsync(cancellationToken).ConfigureAwait(false))
            {
                await dialogConsent.ClickAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
                await Task.Delay(500, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is TimeoutException or PlaywrightException)
        {
            // Ignored if dialog is not present or closed
        }
    }

    public async Task<IsolatedWebTranslationResult> TranslateAsync(
        IPage page,
        TranslationJob job,
        string browserVersion,
        CancellationToken cancellationToken)
    {
        LastTranslationTimings = null;
        var phase = Stopwatch.StartNew();
        await InitializeAsync(page, job.DeadlineUtc, cancellationToken).ConfigureAwait(false);
        await _gateDetector.AssertClearAsync(page, cancellationToken).ConfigureAwait(false);
        var pageReadyMilliseconds = ElapsedMilliseconds(phase);

        SetPhase("clearing_previous_generation");
        phase.Restart();
        await ClearPreviousGenerationAsync(page, job.DeadlineUtc, cancellationToken).ConfigureAwait(false);
        var clearPreviousMilliseconds = ElapsedMilliseconds(phase);
        var generationId = Guid.NewGuid().ToString("D");
        phase.Restart();
        var targetMutationBaseline = await GoogleTranslateLocators.StartTargetMutationObservationAsync(
            page,
            cancellationToken).ConfigureAwait(false);
        SetPhase("submitting_source");
        var source = await SubmitSourceAsync(page, job.SourceText, job.DeadlineUtc, cancellationToken).ConfigureAwait(false);
        var expected = GoogleTextNormalization.NormalizeForExactComparison(job.SourceText);
        var readback = await GoogleTranslateLocators.ReadSourceAsync(source, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(expected, readback, StringComparison.Ordinal))
        {
            throw new BridgeException("WEB_SOURCE_READBACK_MISMATCH", "Google Translate source readback did not match the submitted source.");
        }
        var submitSourceMilliseconds = ElapsedMilliseconds(phase);

        SetPhase("source_verified");
        phase.Restart();
        var languageStrategy = await GoogleTranslateLocators.VerifyRenderedLanguagesAsync(page, cancellationToken).ConfigureAwait(false);
        var verifyLanguagesMilliseconds = ElapsedMilliseconds(phase);
        SetPhase("waiting_for_result");
        phase.Restart();
        var (result, resultStrategy, targetMutationObserved) = await WaitForStableResultAsync(
            page,
            source,
            readback,
            targetMutationBaseline,
            job.DeadlineUtc,
            cancellationToken).ConfigureAwait(false);
        var resultWaitMilliseconds = ElapsedMilliseconds(phase);
        SetPhase("validating_result");
        phase.Restart();
        var witness = await _witness.ReadAsync(page, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(result, witness.Text, StringComparison.Ordinal))
        {
            throw new BridgeException("WEB_RESULT_WITNESS_MISMATCH", "Production result and second DOM witness differ.");
        }
        var witnessMilliseconds = ElapsedMilliseconds(phase);

        LastTranslationTimings = new WebTranslationPhaseTimings(
            0,
            pageReadyMilliseconds,
            clearPreviousMilliseconds,
            submitSourceMilliseconds,
            verifyLanguagesMilliseconds,
            resultWaitMilliseconds,
            witnessMilliseconds);

        var sourceHash = GoogleTextNormalization.Sha256(expected);
        var readbackHash = GoogleTextNormalization.Sha256(readback);
        var resultHash = GoogleTextNormalization.Sha256(result);
        var witnessHash = GoogleTextNormalization.Sha256(witness.Text);
        var provenance = new TranslationProvenance(
            BridgeConstants.GoogleTranslateWebProviderId,
            _config.TransportRoute,
            _config.InputStrategy,
            WebRuntimeIdentity.Describe(DriverVersion),
            browserVersion,
            $"{languageStrategy}+{resultStrategy}",
            $"{witness.StrategyId};structure/{witness.SanitizedStructureHash}",
            sourceHash,
            readbackHash,
            resultHash,
            witnessHash,
            _config.ContextPolicy,
            "clear",
            generationId,
            targetMutationObserved);
        SetPhase("completed");
        return new IsolatedWebTranslationResult(result, provenance);
    }

    private async Task<ResolvedGoogleLocator> SubmitSourceAsync(
        IPage page,
        string sourceText,
        DateTimeOffset deadlineUtc,
        CancellationToken cancellationToken)
    {
        if (sourceText.Length > _config.MeasuredSourceLimit)
        {
            throw new BridgeException("INPUT_TOO_LARGE", "Source exceeds the measured web-route limit.");
        }

        if (_config.InputStrategy != "browser_input")
        {
            throw new BridgeException("WEB_INPUT_STRATEGY_INVALID", "Configured web input strategy is invalid.");
        }

        var browserSource = await GoogleTranslateLocators.ResolveSourceAsync(page, cancellationToken).ConfigureAwait(false);
        await browserSource.Locator.FillAsync(sourceText, new LocatorFillOptions
        {
            Timeout = RemainingMilliseconds(deadlineUtc)
        }).WaitAsync(cancellationToken).ConfigureAwait(false);
        _ = await WaitForSourceReadbackAsync(browserSource, sourceText, deadlineUtc, cancellationToken).ConfigureAwait(false);
        return browserSource;
    }

    private async Task ClearPreviousGenerationAsync(IPage page, DateTimeOffset deadlineUtc, CancellationToken cancellationToken)
    {
        var source = await GoogleTranslateLocators.ResolveSourceAsync(page, cancellationToken).ConfigureAwait(false);
        var observedMutationGeneration = await GoogleTranslateLocators.StartTargetMutationObservationAsync(
            page,
            cancellationToken).ConfigureAwait(false);
        await source.Locator.FillAsync(string.Empty, new LocatorFillOptions
        {
            Timeout = RemainingMilliseconds(deadlineUtc)
        }).WaitAsync(cancellationToken).ConfigureAwait(false);

        var clearDeadline = Min(deadlineUtc, DateTimeOffset.UtcNow.AddMilliseconds(2500));
        while (DateTimeOffset.UtcNow < clearDeadline)
        {
            await _gateDetector.AssertClearAsync(page, cancellationToken).ConfigureAwait(false);
            var sourceText = await GoogleTranslateLocators.ReadSourceAsync(source, cancellationToken).ConfigureAwait(false);
            var result = await GoogleTranslateLocators.TryReadProductionResultAsync(page, cancellationToken).ConfigureAwait(false);
            var currentMutationGeneration = await GoogleTranslateLocators.ReadTargetMutationGenerationAsync(
                page,
                cancellationToken).ConfigureAwait(false);
            if (currentMutationGeneration < 0)
            {
                throw new BridgeException("WEB_STALE_RESULT", "Google Translate target mutation observer was replaced while clearing the previous generation.");
            }
            observedMutationGeneration = Math.Max(observedMutationGeneration, currentMutationGeneration);
            if (sourceText.Length == 0 && result is null)
            {
                return;
            }

            if (sourceText.Length != 0)
            {
                await Task.Delay(75, cancellationToken).ConfigureAwait(false);
                continue;
            }

            var remaining = clearDeadline - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }
            var wait = remaining < TimeSpan.FromMilliseconds(500)
                ? remaining
                : TimeSpan.FromMilliseconds(500);
            var nextGeneration = await GoogleTranslateLocators.WaitForTargetMutationAfterAsync(
                page,
                observedMutationGeneration,
                wait,
                cancellationToken).ConfigureAwait(false);
            if (nextGeneration < 0)
            {
                throw new BridgeException("WEB_STALE_RESULT", "Google Translate target mutation observer was lost while clearing the previous generation.");
            }
            observedMutationGeneration = Math.Max(observedMutationGeneration, nextGeneration);
        }

        throw new BridgeException("WEB_STALE_RESULT", "Previous Google Translate generation did not clear.");
    }

    private async Task<string> WaitForSourceReadbackAsync(
        ResolvedGoogleLocator source,
        string expectedSource,
        DateTimeOffset deadlineUtc,
        CancellationToken cancellationToken)
    {
        var expected = GoogleTextNormalization.NormalizeForExactComparison(expectedSource);
        var readback = string.Empty;
        while (DateTimeOffset.UtcNow < deadlineUtc)
        {
            readback = await GoogleTranslateLocators.ReadSourceAsync(source, cancellationToken).ConfigureAwait(false);
            if (string.Equals(readback, expected, StringComparison.Ordinal))
            {
                return readback;
            }
            await Task.Delay(75, cancellationToken).ConfigureAwait(false);
        }

        throw new BridgeException(
            "WEB_SOURCE_ACCEPTANCE_TIMEOUT",
            $"Google Translate did not confirm browser input before the request deadline; last readback chars={readback.Length}.");
    }

    private async Task<(string Result, string StrategyId, bool TargetMutationObserved)> WaitForStableResultAsync(
        IPage page,
        ResolvedGoogleLocator source,
        string expectedSource,
        long targetMutationBaseline,
        DateTimeOffset deadlineUtc,
        CancellationToken cancellationToken)
    {
        string? lastResult = null;
        string? lastStrategy = null;
        DateTimeOffset? stableSince = null;
        DateTimeOffset? ambiguitySince = null;
        var observedMutationGeneration = targetMutationBaseline;
        while (DateTimeOffset.UtcNow < deadlineUtc)
        {
            await _gateDetector.AssertClearAsync(page, cancellationToken).ConfigureAwait(false);
            var currentSource = await GoogleTranslateLocators.ReadSourceAsync(source, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(currentSource, expectedSource, StringComparison.Ordinal))
            {
                throw new BridgeException("WEB_SOURCE_READBACK_MISMATCH", "Google Translate source changed while waiting for the result.");
            }

            var currentMutationGeneration = await GoogleTranslateLocators.ReadTargetMutationGenerationAsync(
                page,
                cancellationToken).ConfigureAwait(false);
            if (currentMutationGeneration < 0)
            {
                throw new BridgeException("WEB_STALE_RESULT", "Google Translate target mutation observer was replaced while waiting for the result.");
            }
            observedMutationGeneration = Math.Max(observedMutationGeneration, currentMutationGeneration);

            (string Text, string StrategyId)? current;
            try
            {
                current = await GoogleTranslateLocators.TryReadProductionResultAsync(page, cancellationToken).ConfigureAwait(false);
                ambiguitySince = null;
            }
            catch (BridgeException ex) when (ex.ErrorCode is "WEB_RESULT_AMBIGUOUS" or "WEB_LAYOUT_AMBIGUOUS")
            {
                ambiguitySince ??= DateTimeOffset.UtcNow;
                if (DateTimeOffset.UtcNow - ambiguitySince.Value >= TimeSpan.FromMilliseconds(Math.Max(1500, _config.StabilizationMs * 2)))
                {
                    throw;
                }
                var ambiguityWait = Min(deadlineUtc, DateTimeOffset.UtcNow.AddMilliseconds(100)) - DateTimeOffset.UtcNow;
                if (ambiguityWait > TimeSpan.Zero)
                {
                    var nextGeneration = await GoogleTranslateLocators.WaitForTargetMutationAfterAsync(
                        page,
                        observedMutationGeneration,
                        ambiguityWait,
                        cancellationToken).ConfigureAwait(false);
                    if (nextGeneration < 0)
                    {
                        throw new BridgeException("WEB_STALE_RESULT", "Google Translate target mutation observer was lost during result disambiguation.");
                    }
                    observedMutationGeneration = Math.Max(observedMutationGeneration, nextGeneration);
                }
                continue;
            }
            if (current is not null)
            {
                if (!string.Equals(lastResult, current.Value.Text, StringComparison.Ordinal) ||
                    !string.Equals(lastStrategy, current.Value.StrategyId, StringComparison.Ordinal))
                {
                    lastResult = current.Value.Text;
                    lastStrategy = current.Value.StrategyId;
                    stableSince = DateTimeOffset.UtcNow;
                }
                else if (stableSince.HasValue &&
                         DateTimeOffset.UtcNow - stableSince.Value >= TimeSpan.FromMilliseconds(_config.StabilizationMs))
                {
                    if (currentMutationGeneration > targetMutationBaseline)
                    {
                        return (lastResult!, lastStrategy!, true);
                    }
                }
            }

            var now = DateTimeOffset.UtcNow;
            var wakeDeadline = Min(deadlineUtc, now.AddMilliseconds(500));
            if (stableSince.HasValue)
            {
                var stableDeadline = stableSince.Value.AddMilliseconds(_config.StabilizationMs);
                if (stableDeadline > now)
                {
                    wakeDeadline = Min(wakeDeadline, stableDeadline);
                }
            }
            var wait = wakeDeadline - now;
            if (wait <= TimeSpan.Zero)
            {
                wait = TimeSpan.FromMilliseconds(1);
            }
            var nextMutationGeneration = await GoogleTranslateLocators.WaitForTargetMutationAfterAsync(
                page,
                observedMutationGeneration,
                wait,
                cancellationToken).ConfigureAwait(false);
            if (nextMutationGeneration < 0)
            {
                throw new BridgeException("WEB_STALE_RESULT", "Google Translate target mutation observer was lost while waiting for stability.");
            }
            observedMutationGeneration = Math.Max(observedMutationGeneration, nextMutationGeneration);
        }

        throw new BridgeException(lastResult is null ? "TRANSLATION_TIMEOUT" : "WEB_STALE_RESULT", "Google Translate result did not stabilize before the deadline.");
    }

    private static async Task NavigateAsync(
        IPage page,
        string url,
        DateTimeOffset deadlineUtc,
        CancellationToken cancellationToken)
    {
        try
        {
            var response = await page.GotoAsync(url, new PageGotoOptions
            {
                WaitUntil = WaitUntilState.DOMContentLoaded,
                Timeout = RemainingMilliseconds(deadlineUtc)
            }).WaitAsync(cancellationToken).ConfigureAwait(false);
            if (response is not null && response.Status >= 500)
            {
                throw new BridgeException("WEB_SERVICE_UNAVAILABLE", "Google Translate consumer page returned a server error.");
            }
        }
        catch (PlaywrightException ex)
        {
            throw new BridgeException("WEB_PAGE_LOAD_FAILED", "Google Translate consumer page failed to load.", ex);
        }
    }

    private static bool IsConsumerPage(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var parsed) &&
        parsed.Scheme == Uri.UriSchemeHttps &&
        parsed.Host.Equals("translate.google.com", StringComparison.OrdinalIgnoreCase);

    private static float RemainingMilliseconds(DateTimeOffset deadlineUtc)
    {
        var remaining = deadlineUtc - DateTimeOffset.UtcNow;
        if (remaining <= TimeSpan.Zero)
        {
            throw new BridgeException("TRANSLATION_TIMEOUT", "Translation deadline expired.");
        }
        return (float)Math.Clamp(remaining.TotalMilliseconds, 1, 60_000);
    }

    private static DateTimeOffset Min(DateTimeOffset left, DateTimeOffset right) => left <= right ? left : right;

    private static int ElapsedMilliseconds(Stopwatch stopwatch) =>
        (int)Math.Clamp(Math.Ceiling(stopwatch.Elapsed.TotalMilliseconds), 0, int.MaxValue);

    private void SetPhase(string value) => _phaseChanged?.Invoke(value);
}
