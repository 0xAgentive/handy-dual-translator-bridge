using System.Text.Json;
using System.Text.Json.Serialization;

namespace HandyLocalChromeTranslatorBridge.Core;

public sealed record HandyTransactionReceipt
{
    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; init; } = 1;

    [JsonPropertyName("settings_path")]
    public required string SettingsPath { get; init; }

    [JsonPropertyName("backup_path")]
    public required string BackupPath { get; init; }

    [JsonPropertyName("original_sha256")]
    public required string OriginalSha256 { get; init; }

    [JsonPropertyName("applied_sha256")]
    public required string AppliedSha256 { get; init; }

    [JsonPropertyName("previous_translated_hotkey")]
    public string? PreviousTranslatedHotkey { get; init; }

    [JsonPropertyName("applied_translated_hotkey")]
    public string? AppliedTranslatedHotkey { get; init; }

    [JsonPropertyName("applied_at_utc")]
    public DateTimeOffset AppliedAtUtc { get; init; }
}

public static class HandyTransactionReceiptStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static void Save(
        string path,
        HandyConfigurationApplyResult result,
        string? previousTranslatedHotkey,
        string? appliedTranslatedHotkey)
    {
        var receipt = new HandyTransactionReceipt
        {
            SettingsPath = result.SettingsPath,
            BackupPath = result.BackupPath,
            OriginalSha256 = result.OriginalSha256,
            AppliedSha256 = result.AppliedSha256,
            PreviousTranslatedHotkey = previousTranslatedHotkey,
            AppliedTranslatedHotkey = appliedTranslatedHotkey,
            AppliedAtUtc = result.AppliedAtUtc
        };
        Validate(receipt);
        ProductReadinessTracker.SaveAtomic(path, receipt);
    }

    public static HandyTransactionReceipt? Load(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        var json = File.ReadAllText(path);
        StrictJson.RejectDuplicateFields(json, "Handy transaction receipt");
        var receipt = JsonSerializer.Deserialize<HandyTransactionReceipt>(json, JsonOptions)
                      ?? throw new BridgeException("HANDY_RESTORE_FAILED", "Handy transaction receipt is empty.");
        Validate(receipt);
        return receipt;
    }

    public static void ArchiveRestored(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        var archivePath = $"{path}.restored.{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfffZ}.json";
        File.Move(path, archivePath);
        ProductReadinessTracker.RestrictToCurrentUser(archivePath);
    }

    private static void Validate(HandyTransactionReceipt receipt)
    {
        if (receipt.SchemaVersion != 1 ||
            string.IsNullOrWhiteSpace(receipt.SettingsPath) ||
            string.IsNullOrWhiteSpace(receipt.BackupPath) ||
            !IsSha256(receipt.OriginalSha256) ||
            !IsSha256(receipt.AppliedSha256) ||
            receipt.AppliedAtUtc == default)
        {
            throw new BridgeException("HANDY_RESTORE_FAILED", "Handy transaction receipt is invalid.");
        }
    }

    private static bool IsSha256(string value) =>
        value.Length == 64 && value.All(character => char.IsAsciiHexDigit(character));
}
