using System.Security.Cryptography;
using System.Text;

namespace HandyLocalChromeTranslatorBridge.WebAutomation;

public static class GoogleTextNormalization
{
    public static string NormalizeForExactComparison(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value ?? string.Empty;
        }

        var normalized = value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var builder = new StringBuilder(normalized.Length);
        foreach (var character in normalized)
        {
            // Google may inject U+200B/BOM page artifacts. ZWNJ (U+200C) and
            // ZWJ (U+200D) are semantic Unicode and must survive unchanged.
            if (character is not ('\u200B' or '\uFEFF'))
            {
                builder.Append(character);
            }
        }

        return builder.ToString();
    }

    public static string Sha256(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
