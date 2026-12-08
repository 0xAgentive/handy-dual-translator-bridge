using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HandyLocalChromeTranslatorBridge.Acceptance;
using HandyLocalChromeTranslatorBridge.Core;
using HandyLocalChromeTranslatorBridge.WebAutomation;

var repoRoot = Path.GetFullPath(ReadStringArgument(args, "--repo-root") ?? Directory.GetCurrentDirectory());
var evidenceRoot = Path.Combine(repoRoot, "evidence");
var repetitions = ReadIntArgument(args, "--repetitions", 3);
var deadlineMilliseconds = ReadIntArgument(args, "--deadline-ms", 30_000);
var cancelAfterMilliseconds = ReadIntArgument(args, "--cancel-after-ms", 0);
var expectedError = ReadStringArgument(args, "--expect-error");
var outputPath = Path.GetFullPath(ReadStringArgument(args, "--output") ?? Path.Combine(
    evidenceRoot,
    $"ISOLATED_EDGE_PROTECTED_GATE_{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.jsonl"));
var ledgerPath = Path.GetFullPath(ReadStringArgument(args, "--ledger-output") ??
                                  Path.ChangeExtension(outputPath, null) + ".ledger.jsonl");
var sourceArtifact = RequireExistingFileArgument(args, "--source-artifact");
var packageArtifact = RequireExistingFileArgument(args, "--package-artifact");
var setupArtifact = RequireExistingFileArgument(args, "--setup-artifact");
var extensionArtifact = RequireExistingFileArgument(args, "--extension-artifact");
var bridgeExecutable = RequireExistingFileArgument(args, "--bridge-executable");
var handyExecutable = RequireExistingFileArgument(args, "--handy-executable");
var freeze = CandidateFreezeDocument.Load(RequireExistingFileArgument(args, "--candidate-freeze"));
var screenshotDirectory = ReadStringArgument(args, "--screenshot-directory") is { } screenshotValue
    ? Path.GetFullPath(screenshotValue)
    : null;
EnsureNewEvidencePath(outputPath, evidenceRoot, "run output");
EnsureNewEvidencePath(ledgerPath, evidenceRoot, "ledger output");
if (screenshotDirectory is not null)
{
    EnsureNewEvidenceDirectory(screenshotDirectory, evidenceRoot, "screenshot directory");
    Directory.CreateDirectory(screenshotDirectory);
}
if (string.Equals(outputPath, ledgerPath, StringComparison.OrdinalIgnoreCase))
{
    throw new ArgumentException("Run output and ledger output must be different files.");
}

var configSchemaPath = RequireExistingFile(Path.Combine(repoRoot, "schemas", "config.schema.v4.json"));
var protocolSchemaPath = RequireExistingFile(Path.Combine(repoRoot, "schemas", "native-protocol.schema.v2.json"));
var runSchemaPath = RequireExistingFile(Path.Combine(repoRoot, "schemas", "run-record.schema.json"));
if (freeze.Candidate.Version != BridgeConstants.ProductVersion ||
    Sha256File(sourceArtifact) != freeze.Candidate.SourceSha256 ||
    Sha256File(packageArtifact) != freeze.Candidate.PortableSha256 ||
    Sha256File(setupArtifact) != freeze.Candidate.SetupSha256 ||
    Sha256File(extensionArtifact) != freeze.Candidate.ExtensionSha256 ||
    Sha256File(bridgeExecutable) != freeze.Candidate.BridgeSha256 ||
    Sha256File(handyExecutable) != freeze.Candidate.HandySha256 ||
    Sha256File(configSchemaPath) != freeze.Candidate.ConfigSha256)
{
    throw new InvalidDataException("Web probe inputs do not match the exact frozen candidate.");
}
var candidate = new CandidateRecord(
    freeze.Candidate.Version,
    "release_candidate",
    freeze.Candidate.GitCommit,
    freeze.Candidate.GitTree,
    Sha256File(sourceArtifact),
    Path.GetFileName(packageArtifact),
    Sha256File(packageArtifact),
    freeze.Candidate.PortableSha256,
    freeze.Candidate.SetupSha256,
    freeze.Candidate.ExtensionSha256,
    freeze.Candidate.BridgeSha256,
    freeze.Candidate.HandySha256,
    Sha256File(configSchemaPath),
    Sha256File(protocolSchemaPath),
    Sha256File(runSchemaPath));

var cases = ReadStringArgument(args, "--dataset") is { } datasetPath
    ? LoadDataset(Path.GetFullPath(datasetPath))
    : DefaultProtectedCases();
var selectedCase = ReadStringArgument(args, "--case");
if (!string.IsNullOrWhiteSpace(selectedCase))
{
    cases = cases.Where(testCase => testCase.Id == selectedCase).ToArray();
    if (cases.Length == 0)
    {
        Console.Error.WriteLine($"Unknown case '{selectedCase}'.");
        return 2;
    }
}

if (cases.Length == 0 || repetitions < 1 || repetitions > 20 || deadlineMilliseconds is < 1 or > 60_000 ||
    cancelAfterMilliseconds is < 0 or > 60_000 ||
    expectedError is not null and not ("TRANSLATION_CANCELLED" or "TRANSLATION_TIMEOUT"))
{
    Console.Error.WriteLine("The probe arguments are outside the accepted bounded ranges.");
    return 2;
}

var duplicateCase = cases.GroupBy(testCase => testCase.Id, StringComparer.Ordinal).FirstOrDefault(group => group.Count() != 1);
if (duplicateCase is not null)
{
    Console.Error.WriteLine($"Duplicate case id '{duplicateCase.Key}'.");
    return 2;
}

Directory.CreateDirectory(evidenceRoot);
var temp = Path.Combine(Path.GetTempPath(), "handy-dual-translator-probe", Guid.NewGuid().ToString("N"));
var logger = new SafeLogger(temp);
var config = BridgeConfig.CreateDefault();
var engine = new PlaywrightGoogleTranslateEngine(config.GoogleTranslateWeb);
var web = new GoogleTranslateWebIsolatedProvider(config.GoogleTranslateWeb, logger, engine);
var local = new UnavailableLocalProvider();
var coordinator = new TranslationCoordinator(config, [web, local], logger);
var detectedEdgeVersion = DetectEdgeVersion(config.GoogleTranslateWeb);
var options = new JsonSerializerOptions
{
    PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    WriteIndented = false
};
var records = new List<RunRecord>();
var sensitiveValues = new List<string>();
var passedBeforeCleanup = 0;
var total = checked(cases.Length * repetitions);
var screenshotCases = new HashSet<string>(StringComparer.Ordinal);

for (var repetition = 1; repetition <= repetitions; repetition++)
{
    foreach (var testCase in cases)
    {
        var requestId = Guid.NewGuid().ToString("D").ToLowerInvariant();
        var generationId = Guid.NewGuid().ToString("D").ToLowerInvariant();
        var foregroundBefore = GetForegroundWindow();
        var visibleEdgeBefore = VisibleEdgeWindowCount();
        var startedAt = DateTimeOffset.UtcNow;
        var started = Stopwatch.StartNew();
        var originalNormalized = GoogleTextNormalization.NormalizeForExactComparison(testCase.Source);
        var protectionPreview = TextProtector.Protect(testCase.Source);
        using var requestCancellation = new CancellationTokenSource();
        if (cancelAfterMilliseconds > 0)
        {
            requestCancellation.CancelAfter(cancelAfterMilliseconds);
        }
        var outcome = await coordinator.TranslateAsync(new TranslationJob(
            requestId,
            BridgeConstants.GoogleTranslateWebModelId,
            BridgeConstants.GoogleTranslateWebProviderId,
            BridgeConstants.SourceLanguage,
            BridgeConstants.TargetLanguage,
            testCase.Source,
            startedAt.AddMilliseconds(deadlineMilliseconds)), requestCancellation.Token);
        var completedAt = DateTimeOffset.UtcNow;
        var foregroundAfter = GetForegroundWindow();
        var visibleEdgeAfter = VisibleEdgeWindowCount();
        var markerRequired = !string.IsNullOrEmpty(testCase.Marker);
        var markerPresent = markerRequired
            ? outcome.TranslatedText?.Contains(testCase.Marker!, StringComparison.Ordinal) == true
            : (bool?)null;
        var focusUnchanged = foregroundBefore == foregroundAfter;
        var noNewVisibleEdgeWindow = visibleEdgeAfter <= visibleEdgeBefore;
        var provenance = outcome.Provenance;
        var sourceReadbackValid = provenance is not null &&
                                  provenance.SourceHash == provenance.SourceReadbackHash;
        var witnessValid = provenance is not null &&
                           provenance.ResultHash == provenance.WitnessResultHash;
        var bridgeHash = outcome.TranslatedText is null
            ? null
            : GoogleTextNormalization.Sha256(outcome.TranslatedText);
        var bridgeValid = provenance is not null && bridgeHash is not null &&
                          (protectionPreview.Placeholders.Count != 0 || bridgeHash == provenance.ResultHash);
        var targetMutationValid = provenance?.TargetMutationObserved == true;
        var normalSuccess = outcome.Success && provenance is not null && sourceReadbackValid && witnessValid && bridgeValid &&
                      targetMutationValid && (!markerRequired || markerPresent == true) && focusUnchanged && noNewVisibleEdgeWindow;
        var expectedFailurePass = expectedError is not null && outcome.Success == false && outcome.ErrorCode == expectedError &&
                                  outcome.TranslatedText is null && focusUnchanged && noNewVisibleEdgeWindow;
        var casePassed = expectedError is null ? normalSuccess : expectedFailurePass;
        var probeError = normalSuccess ? null : ProbeError(
            outcome,
            provenance,
            sourceReadbackValid,
            witnessValid,
            bridgeValid,
            targetMutationValid,
            markerRequired,
            markerPresent,
            focusUnchanged,
            noNewVisibleEdgeWindow);
        if (casePassed)
        {
            passedBeforeCleanup++;
        }

        string? screenshotSha256 = null;
        if (normalSuccess && screenshotDirectory is not null && screenshotCases.Count < 5 && screenshotCases.Add(testCase.Id))
        {
            var screenshotPath = Path.Combine(screenshotDirectory, $"{screenshotCases.Count:D2}-{testCase.Id}.png");
            await engine.CaptureSyntheticScreenshotAsync(screenshotPath, CancellationToken.None);
            screenshotSha256 = Sha256File(screenshotPath);
        }

        sensitiveValues.Add(testCase.Source);
        if (!string.IsNullOrEmpty(outcome.TranslatedText))
        {
            sensitiveValues.Add(outcome.TranslatedText);
        }

        var lineNumber = records.Count + 1;
        records.Add(new RunRecord(
            "1.1",
            requestId,
            testCase.Id,
            repetition,
            startedAt.ToString("O"),
            completedAt.ToString("O"),
            new EnvironmentRecord(
                "isolated-edge-current-user",
                RuntimeInformation.OSDescription,
                RuntimeInformation.ProcessArchitecture == Architecture.X64 ? "x64" : RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
                "current_user",
                "isolated_workspace"),
            candidate,
            new RouteRecord(
                BridgeConstants.GoogleTranslateWebProviderId,
                BridgeConstants.GoogleTranslateWebModelId,
                config.GoogleTranslateWeb.TransportRoute,
                config.GoogleTranslateWeb.InputStrategy,
                "https://translate.google.com",
                false,
                0),
            new RequestRecord(
                requestId,
                provenance?.GenerationId ?? generationId,
                originalNormalized.Length,
                provenance is null ? null : GoogleTextNormalization.NormalizeForExactComparison(protectionPreview.Text).Length,
                GoogleTextNormalization.Sha256(originalNormalized),
                provenance?.SourceHash,
                protectionPreview.Placeholders.Count,
                markerRequired,
                deadlineMilliseconds,
                probeError == "TRANSLATION_CANCELLED"),
            new BrowserRecord(
                provenance?.RuntimeVersion ?? WebRuntimeIdentity.Describe(GoogleTranslatePageDriver.DriverVersion),
                provenance?.BrowserVersion ?? detectedEdgeVersion,
                config.GoogleTranslateWeb.EdgeChannel,
                config.GoogleTranslateWeb.Headless,
                config.GoogleTranslateWeb.ContextPolicy,
                false,
                !focusUnchanged,
                visibleEdgeBefore,
                visibleEdgeAfter,
                !noNewVisibleEdgeWindow,
                provenance?.ManualGateState ?? ManualGateState(probeError),
                "not_evaluated"),
            HandyRecord.NotEvaluated,
            new EvidenceRecord(
                provenance?.SourceReadbackHash,
                provenance?.ResultHash,
                provenance?.WitnessResultHash,
                bridgeHash,
                markerPresent,
                provenance?.LocatorStrategyId,
                provenance?.WitnessStrategyId,
                protectionPreview.Placeholders.Count == 0 ? "not_applicable" : normalSuccess ? "pass" : "not_evaluated",
                "google-text-normalization-v1",
                provenance?.TargetMutationObserved,
                screenshotSha256,
                $"{Path.GetFileName(outputPath)}#line={lineNumber}"),
            new MetricsRecord(
                outcome.QueueWait.TotalMilliseconds,
                null,
                null,
                outcome.TranslationDuration.TotalMilliseconds,
                started.Elapsed.TotalMilliseconds),
            new OutcomeRecord(
                normalSuccess ? "success" : OutcomeStatus(outcome.ErrorCode ?? probeError),
                normalSuccess ? null : outcome.ErrorCode ?? probeError,
                !casePassed && testCase.Critical,
                1),
            new PrivacyRecord(false, false, false, false, true, "not_evaluated")));
        Console.WriteLine($"{(casePassed ? "PASS" : "FAIL")} {testCase.Id} repetition={repetition} error={outcome.ErrorCode ?? probeError ?? "none"} duration_ms={(int)started.Elapsed.TotalMilliseconds}");
    }
}

var cleanupStatus = "pass";
try
{
    await coordinator.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(12));
}
catch (Exception exception) when (exception is TimeoutException or IOException or UnauthorizedAccessException)
{
    cleanupStatus = "fail";
}

var privacyPassed = VerifyMetadataOnlyLogs(temp, sensitiveValues);
for (var index = 0; index < records.Count; index++)
{
    var record = records[index];
    var outcome = record.Outcome;
    if (cleanupStatus != "pass")
    {
        outcome = new OutcomeRecord("failed", "WEB_CONTEXT_CLEANUP_FAILED", true, 1);
    }
    else if (!privacyPassed)
    {
        outcome = new OutcomeRecord("failed", "PROBE_PRIVACY_REDACTION_FAILED", true, 1);
    }
    records[index] = record with
    {
        Browser = record.Browser with { ContextCleanup = cleanupStatus },
        Outcome = outcome,
        Privacy = record.Privacy with
        {
            ContentLogged = !privacyPassed,
            SourceUrlLogged = !privacyPassed,
            RedactionPassed = privacyPassed
        }
    };
}

var runLines = records.Select(record => JsonSerializer.Serialize(record, options));
await WriteNewUtf8JsonLinesAsync(outputPath, runLines);
var finalPassed = cleanupStatus == "pass" && privacyPassed ? passedBeforeCleanup : 0;
var suitePassed = finalPassed == total && cleanupStatus == "pass" && privacyPassed;
var ledgerStatus = suitePassed ? expectedError is null ? "pass" : "completed" : "failed";
var ledgerDecision = suitePassed
    ? expectedError is null ? "isolated_edge_suite_pass" : "isolated_edge_expected_failure_suite_completed"
    : "isolated_edge_suite_failed";
var ledger = new LedgerRecord(
    "1.0",
    $"hdt.isolated-edge.{DateTimeOffset.UtcNow:yyyyMMddHHmmss}",
    DateTimeOffset.UtcNow.ToString("O"),
    BridgeConstants.ProductVersion,
    "Isolated Edge protected translation suite",
    Sha256File(outputPath),
    "isolated_live_runtime",
    suitePassed,
    ledgerStatus,
    ledgerDecision,
    records.Count,
    [
        "Physical Handy, insertion and rollback evidence is maintained in the separate owner acceptance ledger.",
        "This suite exercises the frozen source/runtime route and does not substitute for physical insertion evidence."
    ],
    Path.GetFileName(outputPath));
await WriteNewUtf8JsonLinesAsync(ledgerPath, [JsonSerializer.Serialize(ledger, options)]);

TryDeleteProbeTemp(temp);
Console.WriteLine($"passed={finalPassed} total={total} cleanup={cleanupStatus} privacy={(privacyPassed ? "pass" : "fail")} evidence={outputPath} ledger={ledgerPath}");
return suitePassed ? 0 : cleanupStatus == "pass" ? 1 : 3;

static ProbeCase[] DefaultProtectedCases() =>
[
    new("protected-marker-a", "Переведи фразу с маркером HDT8041A: проверка готовности.", "HDT8041A", true),
    new("protected-marker-b", "Вторая проверка HDT8041B содержит число 42 и дату 8 августа 2026 года.", "HDT8041B", true),
    new("protected-repeat", "Повторяемый запрос HDT8041R должен обрабатываться как новое поколение.", "HDT8041R", true),
    new("protected-multiline", "Первая строка HDT8041M.\nВторая строка остаётся отдельной.", "HDT8041M", true),
    new("protected-spans", "HDT8041S: открой https://example.test/a?q=1, напиши qa@example.test, сумма 1 250,50 ₽, путь C:\\Temp\\demo.txt.", "HDT8041S", true)
];

static ProbeCase[] LoadDataset(string path)
{
    RequireExistingFile(path);
    var result = new List<ProbeCase>();
    var lineNumber = 0;
    foreach (var line in File.ReadLines(path, Encoding.UTF8))
    {
        lineNumber++;
        if (string.IsNullOrWhiteSpace(line))
        {
            throw new InvalidDataException($"Dataset contains a blank line at {lineNumber}.");
        }
        using var document = JsonDocument.Parse(line);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"Dataset line {lineNumber} is not an object.");
        }
        var names = root.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal).ToArray();
        var expected = new[] { "case_id", "critical", "marker", "source" };
        if (!names.SequenceEqual(expected, StringComparer.Ordinal))
        {
            throw new InvalidDataException($"Dataset line {lineNumber} has an invalid field set.");
        }
        var id = root.GetProperty("case_id").GetString();
        var source = root.GetProperty("source").GetString();
        var markerElement = root.GetProperty("marker");
        var marker = markerElement.ValueKind == JsonValueKind.Null ? null : markerElement.GetString();
        var critical = root.GetProperty("critical").GetBoolean();
        if (id is null || !Regex.IsMatch(id, "^[a-z0-9][a-z0-9._-]{2,95}$", RegexOptions.CultureInvariant) ||
            string.IsNullOrWhiteSpace(source) || source.Length > 12_000 || marker is { Length: > 256 })
        {
            throw new InvalidDataException($"Dataset line {lineNumber} contains invalid values.");
        }
        result.Add(new ProbeCase(id, source, marker, critical));
    }
    return result.ToArray();
}

static string ProbeError(
    TranslationOutcome outcome,
    TranslationProvenance? provenance,
    bool sourceReadbackValid,
    bool witnessValid,
    bool bridgeValid,
    bool targetMutationValid,
    bool markerRequired,
    bool? markerPresent,
    bool focusUnchanged,
    bool noNewVisibleEdgeWindow)
{
    if (!outcome.Success)
    {
        return outcome.ErrorCode ?? "INTERNAL_ERROR";
    }
    if (provenance is null)
    {
        return "PROBE_PROVENANCE_MISSING";
    }
    if (!sourceReadbackValid)
    {
        return "WEB_SOURCE_READBACK_MISMATCH";
    }
    if (!witnessValid)
    {
        return "WEB_RESULT_WITNESS_MISMATCH";
    }
    if (!bridgeValid)
    {
        return "PROBE_BRIDGE_HASH_MISMATCH";
    }
    if (!targetMutationValid)
    {
        return "WEB_TARGET_MUTATION_MISSING";
    }
    if (markerRequired && markerPresent != true)
    {
        return "PROBE_MARKER_MISSING";
    }
    if (!focusUnchanged)
    {
        return "PROBE_FOREGROUND_CHANGED";
    }
    return noNewVisibleEdgeWindow ? "INTERNAL_ERROR" : "PROBE_VISIBLE_WINDOW_CREATED";
}

static string OutcomeStatus(string? errorCode) => errorCode switch
{
    "TRANSLATION_CANCELLED" => "cancelled",
    "TRANSLATION_TIMEOUT" => "expired",
    "WEB_CONSENT_REQUIRED" or "WEB_CAPTCHA_REQUIRED" or "WEB_UNUSUAL_TRAFFIC" or
        "WEB_SIGN_IN_ATTENTION_REQUIRED" => "blocked",
    _ => "failed"
};

static string? ManualGateState(string? errorCode) => errorCode switch
{
    "WEB_CONSENT_REQUIRED" => "consent",
    "WEB_CAPTCHA_REQUIRED" => "captcha",
    "WEB_UNUSUAL_TRAFFIC" => "unusual_traffic",
    "WEB_SIGN_IN_ATTENTION_REQUIRED" => "sign_in",
    _ => null
};

static int ReadIntArgument(string[] values, string name, int fallback)
{
    var index = Array.IndexOf(values, name);
    return index >= 0 && index + 1 < values.Length && int.TryParse(values[index + 1], out var parsed) ? parsed : fallback;
}

static string? ReadStringArgument(string[] values, string name)
{
    var index = Array.IndexOf(values, name);
    return index >= 0 && index + 1 < values.Length ? values[index + 1] : null;
}

static string RequireExistingFileArgument(string[] values, string name)
{
    var value = ReadStringArgument(values, name) ?? throw new ArgumentException($"{name} is required.");
    return RequireExistingFile(Path.GetFullPath(value));
}

static string RequireExistingFile(string path)
{
    if (!File.Exists(path))
    {
        throw new FileNotFoundException("Required probe input was not found.", path);
    }
    return path;
}

static void EnsureNewEvidencePath(string path, string evidenceRoot, string label)
{
    var root = Path.GetFullPath(evidenceRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
    if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase) || File.Exists(path) || Directory.Exists(path))
    {
        throw new IOException($"{label} must be a new file below the repository evidence directory.");
    }
}

static void EnsureNewEvidenceDirectory(string path, string evidenceRoot, string label)
{
    var root = Path.GetFullPath(evidenceRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
    if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase) || File.Exists(path) || Directory.Exists(path))
    {
        throw new IOException($"{label} must be a new directory below the repository evidence directory.");
    }
}

static string Sha256File(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

static string? DetectEdgeVersion(GoogleTranslateWebSection config)
{
    var path = new EdgeRuntimeFactory(config).DetectInstalledEdgePath();
    return path is null ? null : FileVersionInfo.GetVersionInfo(path).ProductVersion?.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
}

static int VisibleEdgeWindowCount()
{
    var count = 0;
    foreach (var process in Process.GetProcessesByName("msedge"))
    {
        try
        {
            if (process.MainWindowHandle != IntPtr.Zero)
            {
                count++;
            }
        }
        catch (InvalidOperationException)
        {
        }
        finally
        {
            process.Dispose();
        }
    }
    return count;
}

static bool VerifyMetadataOnlyLogs(string directory, IReadOnlyCollection<string> sensitiveValues)
{
    if (!Directory.Exists(directory))
    {
        return true;
    }
    foreach (var file in Directory.GetFiles(directory, "*", SearchOption.AllDirectories))
    {
        var text = File.ReadAllText(file, Encoding.UTF8);
        if (sensitiveValues.Where(value => value.Length >= 8).Any(value => text.Contains(value, StringComparison.Ordinal)))
        {
            return false;
        }
    }
    return true;
}

static async Task WriteNewUtf8JsonLinesAsync(string path, IEnumerable<string> lines)
{
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    var payload = string.Join("\n", lines) + "\n";
    await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous);
    var bytes = new UTF8Encoding(false).GetBytes(payload);
    await stream.WriteAsync(bytes);
    await stream.FlushAsync();
}

static void TryDeleteProbeTemp(string path)
{
    var expectedRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "handy-dual-translator-probe"))
        .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
    var full = Path.GetFullPath(path);
    if (!full.StartsWith(expectedRoot, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(full))
    {
        return;
    }
    try
    {
        Directory.Delete(full, recursive: true);
    }
    catch (IOException)
    {
    }
    catch (UnauthorizedAccessException)
    {
    }
}

[DllImport("user32.dll")]
static extern IntPtr GetForegroundWindow();

internal sealed record ProbeCase(string Id, string Source, string? Marker, bool Critical);

internal sealed record RunRecord(
    string SchemaVersion,
    string RunId,
    string CaseId,
    int Repetition,
    string StartedAt,
    string CompletedAt,
    EnvironmentRecord Environment,
    CandidateRecord Candidate,
    RouteRecord Route,
    RequestRecord Request,
    BrowserRecord Browser,
    HandyRecord Handy,
    EvidenceRecord Evidence,
    MetricsRecord Metrics,
    OutcomeRecord Outcome,
    PrivacyRecord Privacy);

internal sealed record EnvironmentRecord(
    string EnvironmentId,
    string WindowsVersion,
    string Architecture,
    string UserScope,
    string ExecutionScope);

internal sealed record CandidateRecord(
    string Version,
    string Identity,
    string GitCommit,
    string GitTree,
    string SourceSha256,
    string PackageName,
    string PackageSha256,
    string PortableSha256,
    string SetupSha256,
    string ExtensionSha256,
    string BridgeSha256,
    string HandySha256,
    string ConfigSchemaSha256,
    string ProtocolSchemaSha256,
    string RunSchemaSha256);

internal sealed record RouteRecord(
    string ProviderId,
    string ModelId,
    string RouteId,
    string? InputStrategy,
    string? ConsumerOrigin,
    bool FallbackEnabled,
    int QueuePosition);

internal sealed record RequestRecord(
    string RequestId,
    string GenerationId,
    int OriginalSourceChars,
    int? SubmittedSourceChars,
    string OriginalSourceHash,
    string? SubmittedSourceHash,
    int ProtectedSpanCount,
    bool MarkerRequired,
    int DeadlineMs,
    bool Cancelled);

internal sealed record BrowserRecord(
    string? PlaywrightVersion,
    string? EdgeVersion,
    string? EdgeChannel,
    bool? Headless,
    string? ContextPolicy,
    bool MainProfileUsed,
    bool WindowActivated,
    int VisibleWindowCountBefore,
    int VisibleWindowCountAfter,
    bool VisibleWindowCreated,
    string? ManualGate,
    string ContextCleanup);

internal sealed record HandyRecord(
    string EvaluationStatus,
    string? Version,
    string? BinarySha256,
    string? Hotkey,
    string OrdinaryModeStatus,
    string? TargetApplication,
    string InsertionStatus,
    int? InsertionCount,
    string FocusStatus,
    string? InsertedHash)
{
    public static HandyRecord NotEvaluated { get; } = new(
        "not_evaluated", null, null, null, "not_evaluated", null, "not_evaluated", null, "not_evaluated", null);
}

internal sealed record EvidenceRecord(
    string? SourceReadbackHash,
    string? ProductionResultHash,
    string? WitnessResultHash,
    string? BridgeResponseHash,
    bool? MarkerPresent,
    string? LocatorStrategyId,
    string? WitnessStrategyId,
    string ProtectedSpansRestored,
    string NormalizationId,
    bool? TargetMutationObserved,
    string? ScreenshotSha256,
    string Locator);

internal sealed record MetricsRecord(
    double QueueMs,
    double? BrowserStartMs,
    double? PageMs,
    double? TranslationMs,
    double TotalMs);

internal sealed record OutcomeRecord(string Status, string? ErrorCode, bool CriticalFailure, int TerminalCount);

internal sealed record PrivacyRecord(
    bool ContentLogged,
    bool SecretsPresent,
    bool MainProfileAccess,
    bool SourceUrlLogged,
    bool RedactionPassed,
    string NetworkAuditStatus);

internal sealed record LedgerRecord(
    string SchemaVersion,
    string LedgerId,
    string RecordedAt,
    string CandidateVersion,
    string Subject,
    string? ArtifactSha256,
    string EvidenceClass,
    bool PromotionEligible,
    string Status,
    string Decision,
    int RunCount,
    IReadOnlyList<string> Limitations,
    string EvidenceLocator);

internal sealed class UnavailableLocalProvider : ITranslationProvider
{
    public string ProviderId => BridgeConstants.ChromiumLocalProviderId;
    public string ModelId => BridgeConstants.ChromiumLocalModelId;
    public string DisplayName => "Unavailable local probe stub";
    public IReadOnlyDictionary<string, object?> Capabilities { get; } = new Dictionary<string, object?>();
    public ProviderRuntimeSnapshot CurrentSnapshot { get; } = new(
        BridgeConstants.ChromiumLocalProviderId,
        "Unavailable local probe stub",
        "not_evaluated",
        null,
        null,
        "not_evaluated",
        "not_evaluated");
    public Task<ProviderRuntimeSnapshot> GetReadinessAsync(CancellationToken cancellationToken) => Task.FromResult(CurrentSnapshot);
    public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task<TranslationOutcome> TranslateAsync(TranslationJob job, CancellationToken cancellationToken) =>
        Task.FromResult(TranslationOutcome.Error("TRANSLATOR_API_UNAVAILABLE", false, TimeSpan.Zero));
    public Task<TranslationOutcome> SelfTestAsync(CancellationToken cancellationToken) =>
        Task.FromResult(TranslationOutcome.Error("TRANSLATOR_API_UNAVAILABLE", false, TimeSpan.Zero));
    public Task CancelAsync(string requestId) => Task.CompletedTask;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
