using HandyLocalChromeTranslatorBridge.Core;
using Microsoft.Playwright;

namespace HandyLocalChromeTranslatorBridge.WebAutomation;

public sealed record ResolvedGoogleLocator(ILocator Locator, string StrategyId);

public static class GoogleTranslateLocators
{
    private const string MutationStateKey = "__hdtTargetMutationState";
    private static readonly (string Id, string Selector)[] SourceStrategies =
    [
        ("source.aria_label.en.v1", "textarea[aria-label='Source text']"),
        ("source.autocomplete_off.v1", "textarea[aria-label][autocomplete='off']"),
        ("source.textarea_aria.v1", "textarea[aria-label]"),
        ("source.contenteditable_aria.v1", "[contenteditable='true'][role='textbox'][aria-label]")
    ];

    private static readonly (string Id, string Selector)[] TargetPaneStrategies =
    [
        ("target.language_alternatives_en.v1", "[data-language-for-alternatives='en']"),
        ("target.result_language_en.v1", "[data-result-language='en']"),
        ("target.edge151.r5xl4.v1", "div[jsname='r5xl4']")
    ];

    private static readonly (string Id, string Selector)[] ProductionResultStrategies =
    [
        ("result.primary_marker.v1", "[data-primary-translation]"),
        ("result.index_zero.v1", "[data-result-index='0']"),
        ("result.group_kkblmb.edge151.v1", "div.KkbLmb"),
        ("result.jsname_w297wb.v1", "span[jsname='W297wb']"),
        ("result.ryNqvb.v1", "span.ryNqvb")
    ];

    public static Task<ResolvedGoogleLocator> ResolveSourceAsync(IPage page, CancellationToken cancellationToken) =>
        ResolveUniqueVisibleAsync(page, SourceStrategies, "WEB_SOURCE_LAYOUT_UNSUPPORTED", cancellationToken);

    public static async Task<ResolvedGoogleLocator> ResolveTargetPaneAsync(IPage page, CancellationToken cancellationToken)
    {
        var pane = await ResolveUniqueVisibleAsync(page, TargetPaneStrategies, "WEB_TARGET_LAYOUT_UNSUPPORTED", cancellationToken).ConfigureAwait(false);
        var source = await ResolveSourceAsync(page, cancellationToken).ConfigureAwait(false);
        var targetLanguage = await ResolveTargetLanguageAsync(page, cancellationToken).ConfigureAwait(false);
        var paneBox = await pane.Locator.BoundingBoxAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        var sourceBox = await source.Locator.BoundingBoxAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        var targetBox = await targetLanguage.Locator.BoundingBoxAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        if (paneBox is null || sourceBox is null || targetBox is null ||
            paneBox.X <= sourceBox.X + sourceBox.Width / 2 ||
            targetBox.X + targetBox.Width / 2 < paneBox.X - 32 ||
            targetBox.X + targetBox.Width / 2 > paneBox.X + paneBox.Width + 32)
        {
            throw new BridgeException("WEB_TARGET_LAYOUT_UNSUPPORTED", "Result pane is not anchored to the rendered target-language side.");
        }
        return pane;
    }

    public static async Task<(string Text, string StrategyId)?> TryReadProductionResultAsync(
        IPage page,
        CancellationToken cancellationToken)
    {
        ResolvedGoogleLocator targetPane;
        try
        {
            targetPane = await ResolveTargetPaneAsync(page, cancellationToken).ConfigureAwait(false);
        }
        catch (BridgeException ex) when (ex.ErrorCode == "WEB_TARGET_LAYOUT_UNSUPPORTED")
        {
            return null;
        }

        foreach (var strategy in ProductionResultStrategies)
        {
            var candidates = targetPane.Locator.Locator(strategy.Selector);
            var visible = await VisibleAsync(candidates, cancellationToken).ConfigureAwait(false);
            if (visible.Count > 1)
            {
                throw new BridgeException("WEB_RESULT_AMBIGUOUS", $"Result locator '{strategy.Id}' matched multiple visible candidates.");
            }

            if (visible.Count == 1)
            {
                var text = GoogleTextNormalization.NormalizeForExactComparison(
                    await visible[0].InnerTextAsync().WaitAsync(cancellationToken).ConfigureAwait(false));
                if (!string.IsNullOrWhiteSpace(text) && text != "Translation results available")
                {
                    return (text, $"{targetPane.StrategyId}+{strategy.Id}");
                }
            }
        }

        return null;
    }

    public static async Task<string> ReadSourceAsync(ResolvedGoogleLocator source, CancellationToken cancellationToken)
    {
        var contentEditable = await source.Locator.GetAttributeAsync("contenteditable").WaitAsync(cancellationToken).ConfigureAwait(false);
        var value = string.Equals(contentEditable, "true", StringComparison.OrdinalIgnoreCase)
            ? await source.Locator.TextContentAsync().WaitAsync(cancellationToken).ConfigureAwait(false)
            : await source.Locator.InputValueAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        return GoogleTextNormalization.NormalizeForExactComparison(value);
    }

    public static async Task<string> VerifyRenderedLanguagesAsync(IPage page, CancellationToken cancellationToken)
    {
        var source = await ResolveSourceLanguageAsync(page, cancellationToken).ConfigureAwait(false);

        var target = await ResolveTargetLanguageAsync(page, cancellationToken).ConfigureAwait(false);

        var sourceBox = await source.Locator.BoundingBoxAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        var targetBox = await target.Locator.BoundingBoxAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        if (sourceBox is null || targetBox is null || sourceBox.X >= targetBox.X)
        {
            throw new BridgeException("WEB_LANGUAGE_CONTROLS_UNVERIFIED", "Rendered ru/en controls are not in the expected source/target panes.");
        }

        return $"{source.StrategyId}+{target.StrategyId}";
    }

    public static async Task<long> StartTargetMutationObservationAsync(
        IPage page,
        CancellationToken cancellationToken)
    {
        var pane = await ResolveTargetPaneAsync(page, cancellationToken).ConfigureAwait(false);
        return await pane.Locator.EvaluateAsync<long>(
                "(node, key) => { const prior = window[key]; if (prior && prior.observer) prior.observer.disconnect(); if (prior && prior.waiters) for (const waiter of Array.from(prior.waiters)) waiter(-1); const state = { generation: 0, observer: null, waiters: new Set() }; state.observer = new MutationObserver(() => { state.generation += 1; for (const waiter of Array.from(state.waiters)) waiter(state.generation); }); state.observer.observe(node, { subtree: true, childList: true, characterData: true, attributes: true }); window[key] = state; return state.generation; }",
                MutationStateKey)
            .WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public static Task<long> WaitForTargetMutationAfterAsync(
        IPage page,
        long afterGeneration,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var timeoutMilliseconds = (int)Math.Clamp(Math.Ceiling(timeout.TotalMilliseconds), 1, 60_000);
        return page.EvaluateAsync<long>(
                "([key, after, timeoutMs]) => new Promise(resolve => { const state = window[key]; if (!state || !state.waiters) { resolve(-1); return; } if (state.generation > after) { resolve(state.generation); return; } let completed = false; let timer = 0; const finish = generation => { if (completed) return; completed = true; clearTimeout(timer); state.waiters.delete(finish); resolve(generation); }; state.waiters.add(finish); timer = setTimeout(() => finish(state.generation), timeoutMs); })",
                new object[] { MutationStateKey, afterGeneration, timeoutMilliseconds })
            .WaitAsync(cancellationToken);
    }

    public static Task<long> ReadTargetMutationGenerationAsync(
        IPage page,
        CancellationToken cancellationToken) =>
        page.EvaluateAsync<long>(
                "key => { const state = window[key]; return state ? state.generation : -1; }",
                MutationStateKey)
            .WaitAsync(cancellationToken);

    internal static Task<ResolvedGoogleLocator> ResolveSourceLanguageAsync(IPage page, CancellationToken cancellationToken) =>
        ResolveUniqueVisibleAsync(page,
        [
            ("language.source.ru.selected.v1", "button[data-language-code='ru'][aria-selected='true']"),
            ("language.source.ru.pressed.v1", "button[data-language-code='ru'][aria-pressed='true']"),
            ("language.source.ru.visible.v1", "button[data-language-code='ru']"),
            ("language.source.ru.label.v1", "button[aria-label='Russian']")
        ], "WEB_LANGUAGE_CONTROLS_UNVERIFIED", cancellationToken);

    internal static Task<ResolvedGoogleLocator> ResolveTargetLanguageAsync(IPage page, CancellationToken cancellationToken) =>
        ResolveUniqueVisibleAsync(page,
        [
            ("language.target.en.selected.v1", "button[data-language-code='en'][aria-selected='true']"),
            ("language.target.en.pressed.v1", "button[data-language-code='en'][aria-pressed='true']"),
            ("language.target.en.visible.v1", "button[data-language-code='en']"),
            ("language.target.en.label.v1", "button[aria-label='English']")
        ], "WEB_LANGUAGE_CONTROLS_UNVERIFIED", cancellationToken);

    private static async Task<ResolvedGoogleLocator> ResolveUniqueVisibleAsync(
        IPage page,
        IReadOnlyList<(string Id, string Selector)> strategies,
        string missingCode,
        CancellationToken cancellationToken)
    {
        foreach (var strategy in strategies)
        {
            var visible = await VisibleAsync(page.Locator(strategy.Selector), cancellationToken).ConfigureAwait(false);
            if (visible.Count > 1)
            {
                throw new BridgeException("WEB_LAYOUT_AMBIGUOUS", $"Locator '{strategy.Id}' matched multiple visible candidates.");
            }

            if (visible.Count == 1)
            {
                return new ResolvedGoogleLocator(visible[0], strategy.Id);
            }
        }

        throw new BridgeException(missingCode, "Required Google Translate page element was not found.");
    }

    internal static async Task<IReadOnlyList<ILocator>> VisibleAsync(ILocator candidates, CancellationToken cancellationToken)
    {
        var count = await candidates.CountAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        var visible = new List<ILocator>(Math.Min(count, 2));
        for (var index = 0; index < count; index++)
        {
            var candidate = candidates.Nth(index);
            if (await candidate.IsVisibleAsync().WaitAsync(cancellationToken).ConfigureAwait(false))
            {
                visible.Add(candidate);
                if (visible.Count > 1)
                {
                    break;
                }
            }
        }

        return visible;
    }
}
