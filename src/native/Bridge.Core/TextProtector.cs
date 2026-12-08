using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace HandyLocalChromeTranslatorBridge.Core;

public sealed record ProtectedText(string Text, IReadOnlyDictionary<string, string> Placeholders);

public static partial class TextProtector
{
    public static ProtectedText Protect(string input)
    {
        var matches = ProtectedSpanRegex().Matches(input)
            .Cast<Match>()
            .Where(match => match.Success && match.Length > 0)
            .OrderBy(match => match.Index)
            .ToArray();

        if (matches.Length == 0)
        {
            return new ProtectedText(input, new Dictionary<string, string>());
        }

        var nonce = RandomHex(8);
        var output = new StringWriter();
        var placeholders = new Dictionary<string, string>(StringComparer.Ordinal);
        var cursor = 0;
        var counter = 0;

        foreach (var match in matches)
        {
            if (match.Index < cursor)
            {
                continue;
            }

            output.Write(input.AsSpan(cursor, match.Index - cursor));
            string placeholder;
            do
            {
                placeholder = $"ZXQHLC{nonce}{counter:0000}QXZ";
                counter++;
            }
            while (input.Contains(placeholder, StringComparison.Ordinal));

            placeholders[placeholder] = match.Value;
            output.Write(placeholder);
            cursor = match.Index + match.Length;
        }

        output.Write(input.AsSpan(cursor));
        return new ProtectedText(output.ToString(), placeholders);
    }

    public static string Restore(ProtectedText protectedText, string translated)
    {
        var output = translated;
        foreach (var (placeholder, original) in protectedText.Placeholders)
        {
            var exactCount = CountOccurrences(output, placeholder);
            if (exactCount == 1)
            {
                output = output.Replace(placeholder, original, StringComparison.Ordinal);
                continue;
            }

            var tolerantPattern = string.Join(@"\s*", placeholder.Select(character => Regex.Escape(character.ToString())));
            var tolerantMatches = Regex.Matches(output, tolerantPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (tolerantMatches.Count != 1)
            {
                throw new BridgeException("PLACEHOLDER_INTEGRITY_FAILED", $"Placeholder integrity failed for {placeholder}.");
            }

            output = Regex.Replace(output, tolerantPattern, original, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        }

        return output;
    }

    private static int CountOccurrences(string text, string needle)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }

    private static string RandomHex(int bytes)
    {
        Span<byte> buffer = stackalloc byte[bytes];
        RandomNumberGenerator.Fill(buffer);
        return Convert.ToHexString(buffer);
    }

    [GeneratedRegex(@"https?://[^\s]+|[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}|[A-Za-z]:\\[^\r\n\t ]+|\$\{[A-Za-z0-9_.\-]+\}|`[^`\r\n]+`", RegexOptions.CultureInvariant)]
    private static partial Regex ProtectedSpanRegex();
}
