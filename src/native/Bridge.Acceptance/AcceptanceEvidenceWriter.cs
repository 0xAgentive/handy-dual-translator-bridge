using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HandyLocalChromeTranslatorBridge.Acceptance;

public sealed class AcceptanceEvidenceWriter
{
    private static readonly JsonSerializerOptions CanonicalOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        WriteIndented = false
    };

    private static readonly string[] ForbiddenSerializedKeys =
    [
        "source_text",
        "translated_text",
        "window_title",
        "clipboard_text",
        "audio_bytes",
        "session_token",
        "bearer_token"
    ];

    private readonly object _sync = new();
    private readonly string _root;
    private readonly string _runsDirectory;
    private readonly string _jsonlPath;

    public AcceptanceEvidenceWriter(string evidenceDirectory)
    {
        _root = Path.GetFullPath(evidenceDirectory);
        _runsDirectory = Path.Combine(_root, "runs");
        _jsonlPath = Path.Combine(_root, "run-records.jsonl");
        Directory.CreateDirectory(_runsDirectory);
        CurrentUserFileSecurity.RestrictDirectory(_root);
        CurrentUserFileSecurity.RestrictDirectory(_runsDirectory);
    }

    public string RootDirectory => _root;
    public string JsonlPath => _jsonlPath;

    public AcceptanceRunRecord Write(AcceptanceRunRecord record)
    {
        record.Validate();
        var unhashed = record with { Evidence = record.Evidence with { RecordSha256 = null } };
        var canonical = JsonSerializer.SerializeToUtf8Bytes(unhashed, CanonicalOptions);
        RejectPlaintextFields(canonical);
        var digest = Convert.ToHexString(SHA256.HashData(canonical)).ToLowerInvariant();
        var final = record with { Evidence = record.Evidence with { RecordSha256 = digest } };
        final.Validate();
        var finalBytes = JsonSerializer.SerializeToUtf8Bytes(final, CanonicalOptions);
        RejectPlaintextFields(finalBytes);

        lock (_sync)
        {
            var path = Path.Combine(_runsDirectory, $"{final.RunId:D}.json");
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough))
            {
                stream.Write(finalBytes);
                stream.WriteByte((byte)'\n');
                stream.Flush(flushToDisk: true);
            }
            CurrentUserFileSecurity.Restrict(path);

            using (var stream = new FileStream(_jsonlPath, FileMode.Append, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough))
            {
                stream.Write(finalBytes);
                stream.WriteByte((byte)'\n');
                stream.Flush(flushToDisk: true);
            }
            CurrentUserFileSecurity.Restrict(_jsonlPath);
        }

        return final;
    }

    public static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static void RejectPlaintextFields(byte[] bytes)
    {
        var json = Encoding.UTF8.GetString(bytes);
        foreach (var forbidden in ForbiddenSerializedKeys)
        {
            if (json.Contains($"\"{forbidden}\"", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Acceptance evidence contains forbidden field '{forbidden}'.");
            }
        }
    }
}
