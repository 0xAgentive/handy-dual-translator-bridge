using System.Reflection;
using Microsoft.Playwright;

namespace HandyLocalChromeTranslatorBridge.WebAutomation;

public static class WebRuntimeIdentity
{
    public const string PinnedPackageVersion = "1.61.0";
    public const string PackagesLockSha256 = "bd79aebbf4e0b9832d85d7b4869c0c1d09d9022cbd02b7120030fe03cfdb0a25";

    public static string Describe(string driverVersion)
    {
        var assembly = typeof(Playwright).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var runtimeVersion = string.IsNullOrWhiteSpace(informational)
            ? assembly.GetName().Version?.ToString() ?? "unknown"
            : informational;
        return $"Microsoft.Playwright/{runtimeVersion};pinned/{PinnedPackageVersion};lock/{PackagesLockSha256};driver/{driverVersion}";
    }
}
