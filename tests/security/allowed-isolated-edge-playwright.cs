using Microsoft.Playwright;

namespace HandyLocalChromeTranslatorBridge.WebAutomation;

internal static class AllowedIsolatedRuntimeFixture
{
    public static BrowserTypeLaunchOptions Options => new()
    {
        Channel = "msedge",
        Headless = true
    };
}
