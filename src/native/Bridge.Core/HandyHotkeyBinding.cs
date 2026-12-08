namespace HandyLocalChromeTranslatorBridge.Core;

public sealed record HandyHotkeyBinding(
    string Canonical,
    IReadOnlyList<string> Modifiers,
    string Key)
{
    private static readonly string[] ModifierOrder = ["ctrl", "alt", "shift", "super"];

    private static readonly IReadOnlySet<string> NamedKeys = new HashSet<string>(StringComparer.Ordinal)
    {
        "space", "escape", "enter", "tab", "backspace", "delete", "insert",
        "home", "end", "pageup", "pagedown", "up", "down", "left", "right"
    };

    public static readonly string[] TranslatedCandidates =
    [
        "alt+space",
        "ctrl+alt+space",
        "alt+shift+space",
        "ctrl+shift+space"
    ];

    public static HandyHotkeyBinding Parse(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 64)
        {
            throw Invalid();
        }

        var tokens = value.Trim().ToLowerInvariant().Split('+', StringSplitOptions.TrimEntries);
        if (tokens.Length is < 1 or > 5 || tokens.Any(string.IsNullOrEmpty))
        {
            throw Invalid();
        }

        var key = tokens[^1];
        var modifiers = tokens[..^1];
        if (!IsKey(key) || modifiers.Distinct(StringComparer.Ordinal).Count() != modifiers.Length ||
            modifiers.Any(modifier => !ModifierOrder.Contains(modifier, StringComparer.Ordinal)))
        {
            throw Invalid();
        }

        var ordered = ModifierOrder.Where(modifier => modifiers.Contains(modifier, StringComparer.Ordinal)).ToArray();
        var canonical = string.Join('+', ordered.Append(key));
        return new HandyHotkeyBinding(canonical, ordered, key);
    }

    public static bool TryParse(string? value, out HandyHotkeyBinding? binding)
    {
        try
        {
            binding = value is null ? null : Parse(value);
            return binding is not null;
        }
        catch (BridgeException)
        {
            binding = null;
            return false;
        }
    }

    public static void RequireDistinct(string ordinaryBinding, string translatedBinding)
    {
        var ordinary = Parse(ordinaryBinding);
        var translated = Parse(translatedBinding);
        if (string.Equals(ordinary.Canonical, translated.Canonical, StringComparison.Ordinal))
        {
            throw new BridgeException("HOTKEY_CONFLICT", "Ordinary and translated Handy bindings must be distinct.");
        }
    }

    private static bool IsKey(string value)
    {
        if (NamedKeys.Contains(value) ||
            (value.Length == 1 && (char.IsAsciiLetterLower(value[0]) || char.IsAsciiDigit(value[0]))))
        {
            return true;
        }

        return value.Length is 2 or 3 && value[0] == 'f' &&
               int.TryParse(value.AsSpan(1), out var functionKey) && functionKey is >= 1 and <= 24;
    }

    private static BridgeException Invalid() =>
        new("INVALID_REQUEST", "Handy hotkey binding does not match the supported grammar.");
}
