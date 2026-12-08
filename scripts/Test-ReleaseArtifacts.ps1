param(
  [Parameter(Mandatory = $true)]
  [string]$ArtifactDirectory,

  [Parameter(Mandatory = $true)]
  [string]$Version,

  [Parameter(Mandatory = $true)]
  [string]$ValidationDirectory
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = [System.IO.Path]::GetFullPath((Resolve-Path "$PSScriptRoot\..").Path).TrimEnd('\', '/')

$artifactRoot = [System.IO.Path]::GetFullPath($ArtifactDirectory).TrimEnd('\', '/')
$validationRoot = [System.IO.Path]::GetFullPath($ValidationDirectory).TrimEnd('\', '/')
if (-not (Test-Path -LiteralPath $artifactRoot -PathType Container)) {
  throw "Artifact directory does not exist: $artifactRoot"
}
if (-not (Test-Path -LiteralPath $validationRoot -PathType Container)) {
  throw "Validation directory does not exist: $validationRoot"
}

$names = [ordered]@{
  setup = "Handy-Dual-Translator-Bridge-$Version-Setup.exe"
  portable = "Handy-Dual-Translator-Bridge-$Version-Portable.zip"
  extension = "Handy-Dual-Translator-Bridge-Extension-$Version.zip"
  source = "Handy-Dual-Translator-Bridge-$Version-Source.zip"
  evidence = "Handy-Dual-Translator-Bridge-$Version-Evidence.zip"
  symbols = "Handy-Dual-Translator-Bridge-$Version-Symbols.zip"
  manifest = "candidate-package-manifest.json"
  hashes = "FILE_HASHES.sha256"
}

$expectedFiles = @($names.Values | Sort-Object)
$actualFiles = @(Get-ChildItem -LiteralPath $artifactRoot -File -Force | ForEach-Object { $_.Name } | Sort-Object)
if ([string]::Join("`n", $actualFiles) -cne [string]::Join("`n", $expectedFiles)) {
  throw "Artifact directory does not contain the exact expected file set.`nExpected: $($expectedFiles -join ', ')`nActual: $($actualFiles -join ', ')"
}

function Get-Sha256([string]$Path) {
  (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Assert-NoForbiddenBrowser([string[]]$EntryNames, [string]$Label) {
  $forbidden = @($EntryNames | Where-Object {
    $_ -match '(^|/)(msedge|chrome)\.exe$' -or
    $_ -match '(^|/)(\.local-browsers|ms-playwright)(/|$)' -or
    $_ -match '(^|/)(chrome-win(?:64)?|chromium-[0-9][^/]*)(/|$)'
  })
  if ($forbidden.Count -ne 0) {
    throw "$Label embeds a downloaded browser: $($forbidden -join ', ')"
  }
}

function Test-AndExtractArchive {
  param(
    [Parameter(Mandatory = $true)][System.IO.Compression.ZipArchive]$Archive,
    [Parameter(Mandatory = $true)][string]$Label,
    [Parameter(Mandatory = $true)][string]$Destination
  )

  $entries = @($Archive.Entries)
  if ($entries.Count -eq 0) {
    throw "$Label is empty."
  }
  $entryNames = [string[]]@($entries | ForEach-Object { $_.FullName })
  $sorted = [string[]]$entryNames.Clone()
  [Array]::Sort($sorted, [StringComparer]::Ordinal)
  for ($index = 0; $index -lt $entryNames.Length; $index += 1) {
    if ($entryNames[$index] -cne $sorted[$index]) {
      throw "$Label entries are not sorted with ordinal ordering."
    }
  }

  $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
  $destinationFull = [System.IO.Path]::GetFullPath($Destination).TrimEnd('\', '/')
  $destinationPrefix = $destinationFull + [System.IO.Path]::DirectorySeparatorChar
  [System.IO.Directory]::CreateDirectory($destinationFull) | Out-Null

  foreach ($entry in $entries) {
    $name = $entry.FullName
    if ([string]::IsNullOrEmpty($name) -or $name.EndsWith("/", [StringComparison]::Ordinal) -or
        $name.StartsWith("/", [StringComparison]::Ordinal) -or $name.Contains("\") -or $name.Contains(":")) {
      throw "$Label has an unsafe/non-portable ZIP entry: $name"
    }
    $segments = $name.Split('/')
    if ($segments -contains "" -or $segments -contains "." -or $segments -contains ".." -or
        $name.IndexOfAny([char[]](0..31)) -ge 0) {
      throw "$Label has an unsafe ZIP entry segment: $name"
    }
    if (-not $seen.Add($name)) {
      throw "$Label has a duplicate or case-colliding ZIP entry: $name"
    }
    if ($entry.LastWriteTime.DateTime.ToString("yyyy-MM-ddTHH:mm:ss") -cne "2026-08-08T00:00:00") {
      throw "$Label entry timestamp is not fixed: $name"
    }
    if ($entry.ExternalAttributes -ne 0) {
      throw "$Label entry external attributes are not normalized: $name"
    }

    $target = [System.IO.Path]::GetFullPath((Join-Path $destinationFull ($name -replace '/', '\')))
    if (-not $target.StartsWith($destinationPrefix, [StringComparison]::OrdinalIgnoreCase)) {
      throw "$Label entry escapes extraction root: $name"
    }
    [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($target)) | Out-Null
    $input = $entry.Open()
    try {
      $output = [System.IO.File]::Open($target, [System.IO.FileMode]::CreateNew, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
      try {
        $input.CopyTo($output)
      }
      finally {
        $output.Dispose()
      }
    }
    finally {
      $input.Dispose()
    }
  }

  [pscustomobject]@{
    label = $Label
    entries = $entries.Count
    names = $entryNames
    destination = $destinationFull
  }
}

function Test-ZipFile([string]$Path, [string]$Label, [string]$Destination) {
  $stream = [System.IO.File]::Open($Path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
  try {
    $archive = [System.IO.Compression.ZipArchive]::new($stream, [System.IO.Compression.ZipArchiveMode]::Read, $false, [System.Text.Encoding]::UTF8)
    try {
      Test-AndExtractArchive -Archive $archive -Label $Label -Destination $Destination
    }
    finally {
      $archive.Dispose()
    }
  }
  finally {
    $stream.Dispose()
  }
}

$portablePath = Join-Path $artifactRoot $names.portable
$extensionPath = Join-Path $artifactRoot $names.extension
$sourcePath = Join-Path $artifactRoot $names.source
$evidencePath = Join-Path $artifactRoot $names.evidence
$symbolsPath = Join-Path $artifactRoot $names.symbols
$setupPath = Join-Path $artifactRoot $names.setup

$portable = Test-ZipFile $portablePath "Portable" (Join-Path $validationRoot "portable")
$extension = Test-ZipFile $extensionPath "Extension" (Join-Path $validationRoot "extension")
$source = Test-ZipFile $sourcePath "Source" (Join-Path $validationRoot "source")
$evidence = Test-ZipFile $evidencePath "Evidence" (Join-Path $validationRoot "evidence")
$symbols = Test-ZipFile $symbolsPath "Symbols" (Join-Path $validationRoot "symbols")
$requiredSchemaNames = @(Get-ChildItem -LiteralPath (Join-Path $root 'schemas') -File -Filter '*.json' |
  Sort-Object Name | ForEach-Object { $_.Name })
if ($requiredSchemaNames.Count -lt 16) {
  throw 'Source schema inventory is unexpectedly incomplete.'
}

foreach ($required in @(
  "HandyLocalChromeTranslatorBridge.exe",
  "tools/acceptance/HandyDualTranslatorInsertionProbe.exe",
  "com.handy_local_chrome_translator.bridge.json",
  "register-native-host.ps1",
  "handy-cli-common.ps1",
  "configure-handy-dry-run.ps1",
  "configure-handy.ps1",
  "extension/manifest.json",
  "SBOM.cdx.json",
  "schemas/config.schema.v4.json",
  "schemas/native-protocol.schema.v2.json",
  "schemas/run-record.schema.json",
  "schemas/live-evidence.schema.json",
  "schemas/evidence-ledger.schema.json",
  "schemas/release-manifest.schema.json",
  "schemas/acceptance-run-record.schema.json",
  "schemas/acceptance-protocol.schema.v2.json",
  "schemas/product-readiness.schema.v2.json",
  ".playwright/package/LICENSE",
  ".playwright/package/NOTICE",
  ".playwright/package/ThirdPartyNotices.txt",
  ".playwright/package/lib/coreBundle.js",
  ".playwright/node/LICENSE",
  ".playwright/node/win32_x64/node.exe"
)) {
  if (-not ($portable.names -ccontains $required)) {
    throw "Portable is missing $required"
  }
}
foreach ($schemaName in $requiredSchemaNames) {
  if (-not ($portable.names -ccontains "schemas/$schemaName")) {
    throw "Portable is missing schema $schemaName"
  }
}
$portablePlaywrightNode = Join-Path $portable.destination ".playwright\node\win32_x64\node.exe"
$portablePlaywrightCli = Join-Path $portable.destination ".playwright\package\cli.js"
if ((Get-Item -LiteralPath $portablePlaywrightNode).Length -lt 50MB) {
  throw "Portable Playwright driver is unexpectedly small."
}
$portablePlaywrightVersion = & $portablePlaywrightNode $portablePlaywrightCli --version 2>&1
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace(($portablePlaywrightVersion -join ""))) {
  throw "Portable Playwright driver cannot execute."
}
if (@($portable.names | Where-Object { $_.EndsWith(".pdb", [StringComparison]::OrdinalIgnoreCase) }).Count -ne 0) {
  throw "Portable contains PDB files."
}
if (@($portable.names | Where-Object { $_ -match 'Host\.exe$' }).Count -ne 0) {
  throw "Portable contains a duplicate standalone Native Messaging host executable."
}
Assert-NoForbiddenBrowser $portable.names "Portable"

$portableManifestPath = Join-Path $portable.destination "com.handy_local_chrome_translator.bridge.json"
$nativeManifest = Get-Content -LiteralPath $portableManifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
if ($nativeManifest.name -cne "com.handy_local_chrome_translator.bridge" -or
    $nativeManifest.type -cne "stdio" -or
    $nativeManifest.path -cne "__INSTALL_DIR__\HandyLocalChromeTranslatorBridge.exe") {
  throw "Portable Native Messaging manifest is not canonical."
}

$extensionManifest = Get-Content -LiteralPath (Join-Path $extension.destination "manifest.json") -Raw -Encoding UTF8 | ConvertFrom-Json
if ($extensionManifest.manifest_version -ne 3 -or $extensionManifest.version -cne "0.5.0.2") {
  throw "Extension manifest version is not the expected 0.5.0.2 MV3 identity."
}
if ($null -ne $extensionManifest.host_permissions -or $null -ne $extensionManifest.content_scripts) {
  throw "Extension contains production web host permissions/content scripts."
}
$extensionPermissions = @($extensionManifest.permissions | Sort-Object)
if ([string]::Join("`n", $extensionPermissions) -cne "nativeMessaging`noffscreen") {
  throw "Extension permission set is not minimal/canonical."
}
if (@($extension.names | Where-Object { $_ -match 'google-translate-web|content_script' }).Count -ne 0) {
  throw "Extension ZIP contains rejected Google web route files."
}

$blockedSourceSegments = @($source.names | Where-Object {
  $_ -match '(^|/)(dist|evidence|node_modules|coverage|bin|obj|Payload)(/|$)' -or
  $_ -match '(^|/)(config\.json|secret\.dat)$'
})
if ($blockedSourceSegments.Count -ne 0) {
  throw "Source ZIP contains generated/private paths: $($blockedSourceSegments -join ', ')"
}
if (-not ($source.names -ccontains "SOURCE_TREE_HASHES.sha256")) {
  throw "Source ZIP is missing SOURCE_TREE_HASHES.sha256."
}
foreach ($required in @(
  "schemas/config.schema.v4.json",
  "schemas/native-protocol.schema.v2.json",
  "schemas/run-record.schema.json",
  "schemas/live-evidence.schema.json",
  "schemas/evidence-ledger.schema.json",
  "schemas/release-manifest.schema.json",
  "schemas/acceptance-run-record.schema.json",
  "schemas/acceptance-protocol.schema.v2.json",
  "schemas/product-readiness.schema.v2.json",
  "tests/e2e/validate-evidence.mjs",
  "tests/e2e/web-live-cases.jsonl"
)) {
  if (-not ($source.names -ccontains $required)) {
    throw "Source is missing $required"
  }
}
foreach ($schemaName in $requiredSchemaNames) {
  if (-not ($source.names -ccontains "schemas/$schemaName")) {
    throw "Source is missing schema $schemaName"
  }
}

if (@($evidence.names | Where-Object { $_ -match '(^|/)live-system-backup(/|$)' }).Count -ne 0) {
  throw "Evidence ZIP contains a live-system backup."
}
foreach ($required in @(
  "schemas/config.schema.v4.json",
  "schemas/native-protocol.schema.v2.json",
  "schemas/run-record.schema.json",
  "schemas/live-evidence.schema.json",
  "schemas/evidence-ledger.schema.json",
  "schemas/release-manifest.schema.json",
  "schemas/acceptance-run-record.schema.json",
  "schemas/acceptance-protocol.schema.v2.json",
  "schemas/product-readiness.schema.v2.json",
  "tools/validate-evidence.mjs",
  "tools/web-live-cases.jsonl"
)) {
  if (-not ($evidence.names -ccontains $required)) {
    throw "Evidence is missing $required"
  }
}
foreach ($schemaName in $requiredSchemaNames) {
  if (-not ($evidence.names -ccontains "schemas/$schemaName")) {
    throw "Evidence is missing schema $schemaName"
  }
}
$packagedEvidenceValidator = Join-Path $evidence.destination "tools\validate-evidence.mjs"
$validatorOutput = & node $packagedEvidenceValidator --self-test 2>&1
if ($LASTEXITCODE -ne 0) {
  throw "Packaged evidence validator self-test failed: $($validatorOutput -join ' ')"
}
$secretScanner = Join-Path ([System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot ".."))) "tests\security\scan-secrets.ps1"
foreach ($scanRoot in @($portable.destination, $source.destination, $evidence.destination)) {
  $secretScanOutput = & powershell -NoProfile -ExecutionPolicy Bypass -File $secretScanner -Root $scanRoot 2>&1
  if ($LASTEXITCODE -ne 0) {
    throw "Release secret scan failed for $scanRoot`: $($secretScanOutput -join ' ')"
  }
}

$symbolPdbs = @($symbols.names | Where-Object { $_.EndsWith(".pdb", [StringComparison]::OrdinalIgnoreCase) })
if ($symbolPdbs.Count -lt 4 -or @($symbols.names | Where-Object { -not $_.EndsWith(".pdb", [StringComparison]::OrdinalIgnoreCase) -and $_ -cne "README_RU.txt" }).Count -ne 0) {
  throw "Symbols ZIP does not contain the expected separated PDB set."
}

$setupInfo = [Diagnostics.FileVersionInfo]::GetVersionInfo($setupPath)
if ($setupInfo.FileVersion -cne "0.5.0.2" -or (Get-Item -LiteralPath $setupPath).Length -ge 275000000) {
  throw "Setup version/size optimization gate failed."
}
$setupAssembly = [Reflection.Assembly]::LoadFile([System.IO.Path]::GetFullPath($setupPath))
$resourceNames = @($setupAssembly.GetManifestResourceNames())
if ($resourceNames.Count -ne 1 -or $resourceNames[0] -cne "payload.zip") {
  throw "Setup does not embed exactly one payload.zip resource."
}
$payloadStream = $setupAssembly.GetManifestResourceStream("payload.zip")
try {
  $payloadArchive = [System.IO.Compression.ZipArchive]::new($payloadStream, [System.IO.Compression.ZipArchiveMode]::Read, $false, [System.Text.Encoding]::UTF8)
  try {
    $setupPayload = Test-AndExtractArchive -Archive $payloadArchive -Label "Setup payload" -Destination (Join-Path $validationRoot "setup-payload")
  }
  finally {
    $payloadArchive.Dispose()
  }
}
finally {
  $payloadStream.Dispose()
}

foreach ($required in @("HandyLocalChromeTranslatorBridge.exe", "HandyDualTranslatorBridge.Uninstall.exe", "tools/acceptance/HandyDualTranslatorInsertionProbe.exe", "extension/manifest.json", "com.handy_local_chrome_translator.bridge.json", ".playwright/node/win32_x64/node.exe", ".playwright/package/lib/coreBundle.js")) {
  if (-not ($setupPayload.names -ccontains $required)) {
    throw "Setup payload is missing $required"
  }
}
if (@($setupPayload.names | Where-Object { $_.EndsWith(".pdb", [StringComparison]::OrdinalIgnoreCase) -or $_ -match 'Host\.exe$' }).Count -ne 0) {
  throw "Setup payload contains PDB or a duplicate standalone host executable."
}
Assert-NoForbiddenBrowser $setupPayload.names "Setup payload"

$portableSet = [Collections.Generic.HashSet[string]]::new($portable.names, [StringComparer]::Ordinal)
$setupSet = [Collections.Generic.HashSet[string]]::new($setupPayload.names, [StringComparer]::Ordinal)
if (-not $setupSet.Remove("HandyDualTranslatorBridge.Uninstall.exe") -or -not $portableSet.SetEquals($setupSet)) {
  throw "Setup payload and Portable contents differ beyond the expected uninstaller."
}
foreach ($relative in $portable.names) {
  $portableFile = Join-Path $portable.destination ($relative -replace '/', '\')
  $setupFile = Join-Path $setupPayload.destination ($relative -replace '/', '\')
  if ((Get-Sha256 $portableFile) -cne (Get-Sha256 $setupFile)) {
    throw "Setup payload/Portable identity mismatch: $relative"
  }
}

$candidateManifestPath = Join-Path $artifactRoot $names.manifest
$candidateManifest = Get-Content -LiteralPath $candidateManifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
$manifestFields = @($candidateManifest.PSObject.Properties.Name | Sort-Object)
$expectedManifestFields = @(
  "schema_version", "candidate_version", "candidate_identity", "release_authority", "package_state", "reason",
  "p0_total", "p0_pass", "p0_fail", "p0_not_evaluated", "critical_not_evaluated", "provider_route",
  "default_provider", "selected_model_id", "prompt", "failure_policy", "automatic_provider_fallback",
  "setup_code_signing", "setup_reproducible_in_workspace", "deterministic_zip_epoch",
  "acceptance_integrity_handoff_sha256", "donor_source_sha256", "artifacts" | Sort-Object
)
if ([string]::Join("`n", $manifestFields) -cne [string]::Join("`n", $expectedManifestFields) -or
    $candidateManifest.schema_version -cne "1.0" -or
    $candidateManifest.candidate_version -cne $Version -or
    $candidateManifest.candidate_identity -cne "pre_owner_acceptance_candidate_package" -or
    $candidateManifest.release_authority -ne $false -or
    $candidateManifest.package_state -cne "awaiting_owner_acceptance" -or
    $candidateManifest.p0_total -ne 40 -or
    $candidateManifest.p0_pass -ne 0 -or
    $candidateManifest.p0_fail -ne 0 -or
    $candidateManifest.p0_not_evaluated -ne 40 -or
    $candidateManifest.provider_route -cne "native_isolated_edge_consumer_dom" -or
    $candidateManifest.automatic_provider_fallback -ne $false -or
    $candidateManifest.selected_model_id -cne "translated-dictation-selected-ru-en" -or
    $candidateManifest.prompt -cne '${output}' -or
    $candidateManifest.failure_policy -cne "block" -or
    $candidateManifest.acceptance_integrity_handoff_sha256 -cne "4aeb7e78669ecd6f1e60349fb9d0b9f0eb84080dd5ceeab6544d068439083796" -or
    $candidateManifest.donor_source_sha256 -cne "774a6b5107dc0dbd4667f060e83af4a60ee2b3281b7b19e8eedd833be7d28465") {
  throw "Candidate package manifest identity/hold contract is invalid."
}
$artifactNames = @($candidateManifest.artifacts | ForEach-Object { $_.name })
$binaryArtifactNames = @($names.setup, $names.portable, $names.extension, $names.source, $names.evidence, $names.symbols | Sort-Object)
if ([string]::Join("`n", @($artifactNames | Sort-Object)) -cne [string]::Join("`n", $binaryArtifactNames)) {
  throw "Candidate package manifest artifact set is incomplete."
}
foreach ($artifact in $candidateManifest.artifacts) {
  $path = Join-Path $artifactRoot $artifact.name
  $item = Get-Item -LiteralPath $path
  if ([long]$artifact.size_bytes -ne $item.Length -or $artifact.sha256 -cne (Get-Sha256 $path)) {
    throw "Candidate package manifest hash/size mismatch: $($artifact.name)"
  }
}

$hashLines = @(Get-Content -LiteralPath (Join-Path $artifactRoot $names.hashes) -Encoding UTF8 | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
$hashExpectedNames = @($binaryArtifactNames + $names.manifest | Sort-Object)
if ($hashLines.Count -ne $hashExpectedNames.Count) {
  throw "FILE_HASHES.sha256 line count is invalid."
}
foreach ($line in $hashLines) {
  if ($line -notmatch '^(?<hash>[0-9a-f]{64})  (?<name>[^/\\]+)$') {
    throw "Invalid FILE_HASHES.sha256 line: $line"
  }
  $hashPath = Join-Path $artifactRoot $Matches.name
  if (-not (Test-Path -LiteralPath $hashPath -PathType Leaf) -or $Matches.hash -cne (Get-Sha256 $hashPath)) {
    throw "FILE_HASHES.sha256 mismatch: $($Matches.name)"
  }
}
if ([string]::Join("`n", @($hashLines | ForEach-Object { ($_ -split '  ', 2)[1] } | Sort-Object)) -cne [string]::Join("`n", $hashExpectedNames)) {
  throw "FILE_HASHES.sha256 file set is invalid."
}

$signature = Get-AuthenticodeSignature -LiteralPath $setupPath
[ordered]@{
  status = "PASS"
  candidate_version = $Version
  artifact_count = $expectedFiles.Count
  setup_size_bytes = (Get-Item -LiteralPath $setupPath).Length
  setup_sha256 = Get-Sha256 $setupPath
  setup_signature_status = $signature.Status.ToString()
  portable_entries = $portable.entries
  extension_entries = $extension.entries
  source_entries = $source.entries
  evidence_entries = $evidence.entries
  symbols_entries = $symbols.entries
  setup_payload_entries = $setupPayload.entries
  clean_extraction = $true
  deterministic_zip_contract = $true
  embedded_browser_count = 0
  portable_pdb_count = 0
  duplicate_host_executable_count = 0
  packaged_evidence_validator = "PASS"
  release_secret_scan = "PASS"
} | ConvertTo-Json -Depth 5
