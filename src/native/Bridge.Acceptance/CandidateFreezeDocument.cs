using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HandyLocalChromeTranslatorBridge.Core;

namespace HandyLocalChromeTranslatorBridge.Acceptance;

public sealed record CandidateFreezeDocument
{
    [JsonPropertyName("schema_version")]
    public required string SchemaVersion { get; init; }

    [JsonPropertyName("candidate")]
    public required AcceptanceCandidateIdentity Candidate { get; init; }

    [JsonPropertyName("git_tag")]
    public required string GitTag { get; init; }

    [JsonPropertyName("baseline_git_commit")]
    public required string BaselineGitCommit { get; init; }

    [JsonPropertyName("baseline_git_tree")]
    public required string BaselineGitTree { get; init; }

    [JsonPropertyName("branch_name")]
    public required string BranchName { get; init; }

    [JsonPropertyName("baseline_is_ancestor")]
    public required bool BaselineIsAncestor { get; init; }

    [JsonPropertyName("git_status_clean")]
    public required bool GitStatusClean { get; init; }

    [JsonPropertyName("created_at_utc")]
    public required DateTimeOffset CreatedAtUtc { get; init; }

    [JsonPropertyName("original_handy_sha256")]
    public required string OriginalHandySha256 { get; init; }

    [JsonPropertyName("handy_patch_sha256")]
    public required string HandyPatchSha256 { get; init; }

    [JsonPropertyName("candidate_package_manifest_sha256")]
    public required string CandidatePackageManifestSha256 { get; init; }

    [JsonPropertyName("handy_source_commit")]
    public required string HandySourceCommit { get; init; }

    [JsonPropertyName("handy_source_tree")]
    public required string HandySourceTree { get; init; }

    [JsonPropertyName("original_settings_sha256")]
    public required string OriginalSettingsSha256 { get; init; }

    [JsonPropertyName("ordinary_binding")]
    public required string OrdinaryBinding { get; init; }

    [JsonPropertyName("extension_id")]
    public required string ExtensionId { get; init; }

    [JsonPropertyName("extension_version")]
    public required string ExtensionVersion { get; init; }

    [JsonPropertyName("schema_sha256")]
    public required IReadOnlyDictionary<string, string> SchemaSha256 { get; init; }

    public static CandidateFreezeDocument Load(string path)
    {
        var bytes = File.ReadAllBytes(Path.GetFullPath(path));
        var json = new UTF8Encoding(false, true).GetString(bytes);
        RejectDuplicateFields(json);
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = false,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        };
        var document = JsonSerializer.Deserialize<CandidateFreezeDocument>(json, options)
                       ?? throw new InvalidDataException("Candidate freeze document is empty.");
        document.Validate();
        return document;
    }

    public void Validate()
    {
        Candidate.Validate();
        _ = HandyHotkeyBinding.Parse(OrdinaryBinding);
        var requiredSchemas = new HashSet<string>(StringComparer.Ordinal)
        {
            "acceptance-protocol.schema.v2.json",
            "handy-acceptance-event.schema.v2.json",
            "acceptance-run-record.schema.json",
            "product-readiness-acceptance.schema.v3.json",
            "acceptance-authority-ledger.schema.v2.json",
            "candidate-freeze.schema.v3.json",
            "candidate-package-manifest.schema.v1.json",
            "owner-p0-evidence-index.schema.v3.json",
            "owner-p0-derived-gates.schema.v3.json",
            "final-owner-release-manifest.schema.v3.json",
            "static-validation.schema.v3.json",
            "web-validation.schema.v3.json",
            "local-validation.schema.v3.json",
            "deterministic-content.schema.v3.json",
            "rollback-restore.schema.v3.json",
            "owner-approval.schema.v3.json",
            "config.schema.v4.json"
        };
        if (SchemaVersion != "3.0" || Candidate.Version != BridgeConstants.ProductVersion ||
            !GitStatusClean || GitTag != $"v{Candidate.Version}" ||
            BaselineGitCommit != "b71aa21ed170459e678d08eb4755a74d8e223074" ||
            BaselineGitTree != "c8cfb532dade3a6b21fdc5b29b5a18c87c72fda9" ||
            !BaselineIsAncestor || !BranchName.StartsWith("codex/", StringComparison.Ordinal) ||
            !AcceptanceCandidateIdentity.IsSha256(OriginalHandySha256) ||
            !AcceptanceCandidateIdentity.IsSha256(HandyPatchSha256) ||
            !AcceptanceCandidateIdentity.IsSha256(CandidatePackageManifestSha256) ||
            !AcceptanceCandidateIdentity.IsSha256(OriginalSettingsSha256) ||
            HandySourceCommit != "17d6c763413e3e29ec5cee76aa19ad01eccb73b2" ||
            HandySourceTree != "741615b433d5722e19a52180a1dd11b4150f4c90" ||
            ExtensionId != BridgeConstants.ExtensionId ||
            string.IsNullOrWhiteSpace(ExtensionVersion) ||
            !requiredSchemas.IsSubsetOf(SchemaSha256.Keys.ToHashSet(StringComparer.Ordinal)) ||
            SchemaSha256.Keys.Any(key => Path.GetFileName(key) != key || !key.EndsWith(".json", StringComparison.Ordinal)) ||
            SchemaSha256.Values.Any(value => !AcceptanceCandidateIdentity.IsSha256(value)))
        {
            throw new InvalidDataException("Candidate freeze document failed validation.");
        }
    }

    public static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static void RejectDuplicateFields(string json)
    {
        using var parsed = JsonDocument.Parse(json);
        Visit(parsed.RootElement);

        static void Visit(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in element.EnumerateObject())
                {
                    if (!names.Add(property.Name))
                    {
                        throw new InvalidDataException("Candidate freeze document contains duplicate fields.");
                    }
                    Visit(property.Value);
                }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray())
                {
                    Visit(item);
                }
            }
        }
    }
}
