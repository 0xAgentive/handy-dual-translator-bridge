using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace HandyLocalChromeTranslatorBridge.Core;

public interface IRuntimeIdentitySource
{
    JsonObject Build(BridgeConfig config, bool acceptanceModeActive);
}

public sealed class RuntimeIdentitySource : IRuntimeIdentitySource
{
    private readonly BridgePaths _paths;

    public RuntimeIdentitySource(BridgePaths paths)
    {
        _paths = paths;
    }

    public JsonObject Build(BridgeConfig config, bool acceptanceModeActive)
    {
        var freeze = TryReadFreeze();
        var executable = Path.Combine(AppContext.BaseDirectory, "HandyLocalChromeTranslatorBridge.exe");
        var configSchema = Path.Combine(AppContext.BaseDirectory, "schemas", "config.schema.v4.json");
        var acceptanceSchema = Path.Combine(AppContext.BaseDirectory, "schemas", "acceptance-protocol.schema.v2.json");
        var extensionManifest = Path.Combine(AppContext.BaseDirectory, "extension", "manifest.json");
        string? extensionVersion = null;
        if (File.Exists(extensionManifest))
        {
            try
            {
                extensionVersion = JsonNode.Parse(File.ReadAllText(extensionManifest))?["version"]?.GetValue<string>();
            }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidOperationException)
            {
            }
        }

        return new JsonObject
        {
            ["status"] = "live",
            ["product"] = BridgeConstants.ProductName,
            ["version"] = BridgeConstants.ProductVersion,
            ["git_commit"] = freeze?["candidate"]?["git_commit"]?.GetValue<string>(),
            ["git_tree"] = freeze?["candidate"]?["git_tree"]?.GetValue<string>(),
            ["git_tag"] = freeze?["git_tag"]?.GetValue<string>(),
            ["candidate_freeze_sha256"] = FileHashOrNull(_paths.CandidateFreezePath),
            ["bridge_executable_sha256"] = FileHashOrNull(executable),
            ["config_schema_sha256"] = FileHashOrNull(configSchema),
            ["acceptance_protocol_schema_sha256"] = FileHashOrNull(acceptanceSchema),
            ["extension_id"] = BridgeConstants.ExtensionId,
            ["extension_version"] = extensionVersion,
            ["provider_route"] = config.SelectedProvider,
            ["acceptance_mode_active"] = acceptanceModeActive
        };
    }

    private JsonObject? TryReadFreeze()
    {
        if (!File.Exists(_paths.CandidateFreezePath))
        {
            return null;
        }
        try
        {
            var json = File.ReadAllText(_paths.CandidateFreezePath);
            StrictJson.RejectDuplicateFields(json, "candidate freeze runtime identity");
            return JsonNode.Parse(json)?.AsObject();
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidOperationException or BridgeException)
        {
            return null;
        }
    }

    private static string? FileHashOrNull(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }
}
