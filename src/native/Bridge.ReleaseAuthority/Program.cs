using System.Security.Cryptography;
using HandyLocalChromeTranslatorBridge.Acceptance;

namespace HandyLocalChromeTranslatorBridge.ReleaseAuthority;

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            var options = Parse(args);
            var executable = Environment.ProcessPath
                             ?? throw new InvalidOperationException("Evaluator process path is unavailable.");
            using var stream = File.OpenRead(executable);
            var evaluatorSha256 = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
            var report = OwnerP0GateEvaluator.Evaluate(
                options["evidence-root"], options["index"], evaluatorSha256);
            var output = Path.GetFullPath(options["output"]);
            if (File.Exists(output))
            {
                throw new IOException("Derived gate output already exists; evidence is append-only.");
            }
            Directory.CreateDirectory(Path.GetDirectoryName(output)
                                      ?? throw new InvalidOperationException("Output directory is invalid."));
            var bytes = OwnerP0GateEvaluator.Serialize(report);
            using (var outputStream = new FileStream(
                       output, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough))
            {
                outputStream.Write(bytes);
                outputStream.WriteByte((byte)'\n');
                outputStream.Flush(flushToDisk: true);
            }
            Console.WriteLine($"p0_total={report.P0Total} p0_pass={report.P0Pass} " +
                              $"p0_fail={report.P0Fail} p0_not_evaluated={report.P0NotEvaluated}");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"release-authority-error: {exception.Message}");
            return 1;
        }
    }

    private static IReadOnlyDictionary<string, string> Parse(string[] args)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < args.Length; index += 2)
        {
            if (index + 1 >= args.Length || !args[index].StartsWith("--", StringComparison.Ordinal))
            {
                throw new ArgumentException("Expected --evidence-root, --index and --output arguments.");
            }
            var key = args[index][2..];
            if (!values.TryAdd(key, args[index + 1]))
            {
                throw new ArgumentException($"Duplicate argument --{key}.");
            }
        }
        foreach (var key in new[] { "evidence-root", "index", "output" })
        {
            if (!values.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException($"Missing required argument --{key}.");
            }
        }
        if (values.Count != 3)
        {
            throw new ArgumentException("Unknown release-authority argument.");
        }
        return values;
    }
}
