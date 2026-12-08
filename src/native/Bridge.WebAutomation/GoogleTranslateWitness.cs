using HandyLocalChromeTranslatorBridge.Core;
using Microsoft.Playwright;

namespace HandyLocalChromeTranslatorBridge.WebAutomation;

public sealed record GoogleTranslateWitnessResult(string Text, string StrategyId, string SanitizedStructureHash);

public sealed class GoogleTranslateWitness
{
    public async Task<GoogleTranslateWitnessResult> ReadAsync(IPage page, CancellationToken cancellationToken)
    {
        var source = await GoogleTranslateLocators.ResolveSourceAsync(page, cancellationToken).ConfigureAwait(false);
        var targetLanguage = await GoogleTranslateLocators.ResolveTargetLanguageAsync(page, cancellationToken).ConfigureAwait(false);
        var sourceBox = await source.Locator.BoundingBoxAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        var targetBox = await targetLanguage.Locator.BoundingBoxAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        if (sourceBox is null || targetBox is null)
        {
            throw new BridgeException("WEB_WITNESS_TARGET_MISSING", "Second DOM witness could not establish source/target geometry.");
        }

        var regions = await GoogleTranslateLocators.VisibleAsync(
            page.Locator("c-wiz[role='region'][jsname='e79Xi']"),
            cancellationToken).ConfigureAwait(false);
        var targetRegions = new List<ILocator>();
        foreach (var region in regions)
        {
            var regionBox = await region.BoundingBoxAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
            if (regionBox is not null &&
                regionBox.X > sourceBox.X + sourceBox.Width / 2 &&
                regionBox.X + regionBox.Width / 2 > targetBox.X - 64)
            {
                targetRegions.Add(region);
            }
        }

        if (targetRegions.Count != 1)
        {
            throw new BridgeException(
                targetRegions.Count == 0 ? "WEB_WITNESS_TARGET_MISSING" : "WEB_WITNESS_TARGET_AMBIGUOUS",
                "Second DOM witness did not find exactly one target region.");
        }

        var resultGroups = await GoogleTranslateLocators.VisibleAsync(
            targetRegions[0].Locator("span.HwtZe"),
            cancellationToken).ConfigureAwait(false);
        if (resultGroups.Count != 1)
        {
            throw new BridgeException(
                resultGroups.Count == 0 ? "WEB_WITNESS_RESULT_MISSING" : "WEB_WITNESS_RESULT_AMBIGUOUS",
                "Second DOM witness did not find exactly one logical result group.");
        }

        var result = resultGroups[0];
        var text = GoogleTextNormalization.NormalizeForExactComparison(
            await result.InnerTextAsync().WaitAsync(cancellationToken).ConfigureAwait(false));
        if (string.IsNullOrWhiteSpace(text) || text == "Translation results available")
        {
            throw new BridgeException("WEB_WITNESS_RESULT_MISSING", "Second DOM witness result is empty.");
        }

        var structure = await result.EvaluateAsync<string>(
            "node => { let x = node; const parts = []; for (let i = 0; i < 8 && x; i++, x = x.parentElement) parts.push(x.tagName + ':' + (x.getAttribute('role') || '') + ':' + (x.getAttribute('jsname') || '') + ':' + (x.getAttribute('data-result-index') || '')); return parts.join('|'); }")
            .WaitAsync(cancellationToken).ConfigureAwait(false);
        return new GoogleTranslateWitnessResult(text, "second_dom_witness.region_e79xi.group_hwtze.edge151.v1", GoogleTextNormalization.Sha256(structure));
    }
}
