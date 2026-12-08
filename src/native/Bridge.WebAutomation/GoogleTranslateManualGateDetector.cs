using HandyLocalChromeTranslatorBridge.Core;
using Microsoft.Playwright;

namespace HandyLocalChromeTranslatorBridge.WebAutomation;

public sealed class GoogleTranslateManualGateDetector
{
    private static readonly string[] ConsentPhrases =
    [
        "before you continue",
        "agree to the processing",
        "прежде чем продолжить",
        "согласиться"
    ];

    private static readonly string[] ChallengePhrases =
    [
        "verify you are human",
        "enter the characters",
        "подтвердите, что вы человек",
        "введите символы"
    ];

    public async Task AssertClearAsync(IPage page, CancellationToken cancellationToken)
    {
        var url = page.Url;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed))
        {
            throw new BridgeException("WEB_ORIGIN_MISMATCH", "Google Translate page URL is invalid.");
        }

        if (parsed.Host.Equals("consent.google.com", StringComparison.OrdinalIgnoreCase))
        {
            throw new BridgeException("WEB_CONSENT_REQUIRED", "Google consent requires explicit user attention.");
        }

        if (parsed.AbsolutePath.Contains("/sorry/", StringComparison.OrdinalIgnoreCase) ||
            parsed.Host.Contains("sorry", StringComparison.OrdinalIgnoreCase))
        {
            throw new BridgeException("WEB_UNUSUAL_TRAFFIC", "Google unusual-traffic gate is active.");
        }

        if (parsed.Host.Equals("accounts.google.com", StringComparison.OrdinalIgnoreCase))
        {
            throw new BridgeException("WEB_SIGN_IN_ATTENTION_REQUIRED", "Google sign-in interruption is active.");
        }

        if (!parsed.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !parsed.Host.Equals("translate.google.com", StringComparison.OrdinalIgnoreCase))
        {
            throw new BridgeException("WEB_ORIGIN_MISMATCH", "The isolated page navigated away from the consumer Google Translate origin.");
        }

        var title = (await page.TitleAsync().WaitAsync(cancellationToken).ConfigureAwait(false)).ToLowerInvariant();
        if (title.Contains("before you continue", StringComparison.Ordinal) || title.Contains("прежде чем продолжить", StringComparison.Ordinal))
        {
            throw new BridgeException("WEB_CONSENT_REQUIRED", "Google consent requires explicit user attention.");
        }

        if (title.Contains("page unavailable", StringComparison.Ordinal) || title.Contains("страница недоступна", StringComparison.Ordinal))
        {
            throw new BridgeException("WEB_SERVICE_UNAVAILABLE", "Google Translate page is unavailable.");
        }

        if (await HasVisibleAsync(page, "form[action*='/sorry/'], input[name='captcha'], #captcha", cancellationToken).ConfigureAwait(false))
        {
            throw new BridgeException("WEB_CAPTCHA_REQUIRED", "Google challenge requires explicit user attention.");
        }

        if (await HasVisibleAsync(page, "iframe[src*='consent.google'], form[action*='consent.google']", cancellationToken).ConfigureAwait(false))
        {
            throw new BridgeException("WEB_CONSENT_REQUIRED", "Google consent requires explicit user attention.");
        }

        var dialogs = page.Locator("[role='dialog']");
        var count = await dialogs.CountAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        for (var index = 0; index < count; index++)
        {
            var dialog = dialogs.Nth(index);
            if (!await dialog.IsVisibleAsync().WaitAsync(cancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            var dialogText = (await dialog.InnerTextAsync().WaitAsync(cancellationToken).ConfigureAwait(false));
            if (dialogText.Length > 2000)
            {
                dialogText = dialogText[..2000];
            }
            var normalized = dialogText.ToLowerInvariant();
            if (ChallengePhrases.Any(phrase => normalized.Contains(phrase, StringComparison.Ordinal)))
            {
                throw new BridgeException("WEB_CAPTCHA_REQUIRED", "Google challenge requires explicit user attention.");
            }
            if (ConsentPhrases.Any(phrase => normalized.Contains(phrase, StringComparison.Ordinal)))
            {
                throw new BridgeException("WEB_CONSENT_REQUIRED", "Google consent requires explicit user attention.");
            }
        }
    }

    private static async Task<bool> HasVisibleAsync(IPage page, string selector, CancellationToken cancellationToken)
    {
        var candidates = page.Locator(selector);
        var count = await candidates.CountAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        for (var index = 0; index < count; index++)
        {
            if (await candidates.Nth(index).IsVisibleAsync().WaitAsync(cancellationToken).ConfigureAwait(false))
            {
                return true;
            }
        }
        return false;
    }
}
