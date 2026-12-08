using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace HandyLocalChromeTranslatorBridge.Core;

public sealed record NativePipeDiscoveryRecord(
    [property: JsonPropertyName("pipe_name")] string PipeName,
    [property: JsonPropertyName("challenge")] string Challenge,
    [property: JsonPropertyName("protocol_version")] string ProtocolVersion,
    [property: JsonPropertyName("product_version")] string ProductVersion,
    [property: JsonPropertyName("extension_origin")] string ExtensionOrigin,
    [property: JsonPropertyName("created_at")] string CreatedAt);

public static class NativePipeDiscovery
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static NativePipeDiscoveryRecord Create()
    {
        var suffix = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var challenge = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        return new NativePipeDiscoveryRecord(
            $"{BridgeConstants.PipeNamePrefix}.{suffix}",
            challenge,
            BridgeConstants.ProtocolVersion,
            BridgeConstants.ProductVersion,
            BridgeConstants.ExtensionOrigin,
            DateTimeOffset.UtcNow.ToString("O"));
    }

    public static void WriteAtomic(string path, NativePipeDiscoveryRecord record)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        var tempPath = path + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(record, Options));
        RestrictToCurrentUser(tempPath);
        if (File.Exists(path))
        {
            File.Replace(tempPath, path, destinationBackupFileName: null, ignoreMetadataErrors: true);
        }
        else
        {
            File.Move(tempPath, path);
        }
        RestrictToCurrentUser(path);
    }

    public static NativePipeDiscoveryRecord Read(string path)
    {
        try
        {
            var json = File.ReadAllText(path);
            RejectDuplicateFields(json);
            var record = JsonSerializer.Deserialize<NativePipeDiscoveryRecord>(json, Options)
                         ?? throw new BridgeException("IPC_AUTH_FAILED", "Native session discovery file is empty.");
            Validate(record);
            return record;
        }
        catch (JsonException ex)
        {
            throw new BridgeException("IPC_AUTH_FAILED", "Native session discovery file is invalid.", ex);
        }
    }

    public static void Validate(NativePipeDiscoveryRecord record)
    {
        var pipePrefix = BridgeConstants.PipeNamePrefix + ".";
        var suffix = record.PipeName.StartsWith(pipePrefix, StringComparison.Ordinal)
            ? record.PipeName[pipePrefix.Length..]
            : string.Empty;
        byte[] challenge;
        try
        {
            challenge = Convert.FromBase64String(record.Challenge);
        }
        catch (FormatException)
        {
            challenge = [];
        }
        if (!record.PipeName.StartsWith(BridgeConstants.PipeNamePrefix + ".", StringComparison.Ordinal) ||
            record.PipeName.Length > 240 ||
            suffix.Length != 32 || !suffix.All(Uri.IsHexDigit) ||
            challenge.Length != 32 ||
            record.ProtocolVersion != BridgeConstants.ProtocolVersion ||
            record.ProductVersion != BridgeConstants.ProductVersion ||
            record.ExtensionOrigin != BridgeConstants.ExtensionOrigin ||
            !DateTimeOffset.TryParse(record.CreatedAt, out _))
        {
            throw new BridgeException("IPC_AUTH_FAILED", "Native session discovery identity is invalid.");
        }
    }

    private static void RejectDuplicateFields(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new BridgeException("IPC_AUTH_FAILED", "Native session discovery must be an object.");
        }
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (!names.Add(property.Name))
            {
                throw new BridgeException("IPC_AUTH_FAILED", "Native session discovery contains duplicate fields.");
            }
        }
    }

    private static void RestrictToCurrentUser(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
        var user = identity.User ?? throw new BridgeException("IPC_AUTH_FAILED", "Current Windows user SID is unavailable.");
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetOwner(user);
        security.AddAccessRule(new FileSystemAccessRule(
            user,
            FileSystemRights.FullControl,
            InheritanceFlags.None,
            PropagationFlags.None,
            AccessControlType.Allow));
        new FileInfo(path).SetAccessControl(security);
    }
}

public static class NativeHostHandshake
{
    public static bool IsValidRelayHello(JsonObject payload, NativePipeDiscoveryRecord discovery)
    {
        if (payload["origin"]?.GetValue<string>() != BridgeConstants.ExtensionOrigin ||
            payload["challenge"]?.GetValue<string>() != discovery.Challenge ||
            payload["protocol_version"]?.GetValue<string>() != BridgeConstants.ProtocolVersion ||
            payload["application_version"]?.GetValue<string>() != BridgeConstants.ProductVersion ||
            payload["build_id"]?.GetValue<string>() != BridgeConstants.ProductVersion ||
            payload["process_id"] is not JsonValue processValue ||
            !processValue.TryGetValue<int>(out var processId) || processId <= 0 ||
            payload["features"] is not JsonArray features)
        {
            return false;
        }

        var actualFeatures = features
            .Select(item => item is JsonValue value && value.TryGetValue<string>(out var feature) ? feature : null)
            .Where(feature => feature is not null)
            .ToHashSet(StringComparer.Ordinal);
        return actualFeatures.SetEquals(["stdio-native-messaging", "named-pipe-relay"]);
    }
}
