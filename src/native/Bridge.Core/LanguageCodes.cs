using System.Text.RegularExpressions;

namespace HandyLocalChromeTranslatorBridge.Core;

public static partial class LanguageCodes
{
    public static bool IsValid(string value) => LanguageCodeRegex().IsMatch(value);

    [GeneratedRegex("^[a-z]{2,3}(-[A-Za-z0-9]{2,8})?$", RegexOptions.CultureInvariant)]
    private static partial Regex LanguageCodeRegex();
}
