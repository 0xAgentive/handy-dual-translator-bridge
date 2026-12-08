[CmdletBinding()]
param(
  [Parameter(Mandatory = $true)][string]$Version,
  [Parameter(Mandatory = $true)][string]$HandyPatchedPath,
  [Parameter(Mandatory = $true)][string]$OriginalHandyPath,
  [Parameter(Mandatory = $true)][string]$OriginalSettingsPath,
  [string]$ArtifactDirectory,
  [Parameter(Mandatory = $true)][string]$OrdinaryBinding,
  [string]$OutputPath
)

$ErrorActionPreference = "Stop"
$root = [System.IO.Path]::GetFullPath((Resolve-Path "$PSScriptRoot\..").Path).TrimEnd('\', '/')
if ([string]::IsNullOrWhiteSpace($ArtifactDirectory)) {
  $ArtifactDirectory = Join-Path $root "dist\artifacts"
}
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
  $OutputPath = Join-Path $root "dist\CANDIDATE_FREEZE.json"
}

function Get-Sha256([string]$Path) {
  if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
    throw "Required freeze input is missing: $Path"
  }
  (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Invoke-GitSingle([string[]]$Arguments) {
  $lines = @(& git -C $root @Arguments 2>&1)
  if ($LASTEXITCODE -ne 0 -or $lines.Count -ne 1 -or [string]::IsNullOrWhiteSpace($lines[0])) {
    throw "Git command failed or returned an ambiguous result: git $($Arguments -join ' ')"
  }
  [string]$lines[0]
}

if ($Version -notmatch '^0\.5\.0-rc\.(?:[2-9]|[1-9][0-9]+)$') {
  throw "Candidate version must be 0.5.0-rc.2 or later; received $Version."
}
$status = @(& git -C $root status --porcelain=v1 --untracked-files=normal)
if ($LASTEXITCODE -ne 0 -or $status.Count -ne 0) {
  throw "Candidate freeze requires a clean Git worktree."
}
$commit = Invoke-GitSingle @('rev-parse', 'HEAD')
$tree = Invoke-GitSingle @('rev-parse', 'HEAD^{tree}')
$branch = Invoke-GitSingle @('branch', '--show-current')
$baselineCommit = 'b71aa21ed170459e678d08eb4755a74d8e223074'
$baselineTree = 'c8cfb532dade3a6b21fdc5b29b5a18c87c72fda9'
& git -C $root merge-base --is-ancestor $baselineCommit $commit
if ($LASTEXITCODE -ne 0 -or $commit -ceq $baselineCommit -or -not $branch.StartsWith('codex/', [StringComparison]::Ordinal)) {
  throw 'Candidate must be a new codex/* branch commit descended from the exact rc.1 baseline.'
}
$tag = "v$Version"
$tagCommit = Invoke-GitSingle @('rev-list', '-n', '1', $tag)
if ($tagCommit -cne $commit -or (Invoke-GitSingle @('cat-file', '-t', $tag)) -cne 'tag') {
  throw "Candidate freeze requires annotated tag $tag on exact HEAD."
}

$artifactRoot = [System.IO.Path]::GetFullPath($ArtifactDirectory).TrimEnd('\', '/')
$candidatePackageManifestPath = Join-Path $artifactRoot 'candidate-package-manifest.json'
$names = [ordered]@{
  source = "Handy-Dual-Translator-Bridge-$Version-Source.zip"
  portable = "Handy-Dual-Translator-Bridge-$Version-Portable.zip"
  setup = "Handy-Dual-Translator-Bridge-$Version-Setup.exe"
  extension = "Handy-Dual-Translator-Bridge-Extension-$Version.zip"
}
foreach ($name in $names.Values) {
  if (-not (Test-Path -LiteralPath (Join-Path $artifactRoot $name) -PathType Leaf)) {
    throw "Frozen artifact is missing: $name"
  }
}

$validationPath = Join-Path $root "dist\package-validation.json"
if (-not (Test-Path -LiteralPath $candidatePackageManifestPath -PathType Leaf)) {
  throw 'Pre-acceptance candidate package manifest is missing.'
}
$validation = Get-Content -LiteralPath $validationPath -Raw -Encoding UTF8 | ConvertFrom-Json
if ($validation.status -cne 'PASS' -or $validation.candidate_version -cne $Version -or
    $validation.clean_extraction -ne $true -or $validation.release_secret_scan -cne 'PASS') {
  throw "Package validation is missing or does not bind the candidate version."
}
$portableRoot = Join-Path $root "dist\extract-validation\$Version\portable"
$bridgePath = Join-Path $portableRoot "HandyLocalChromeTranslatorBridge.exe"
$probePath = Join-Path $portableRoot "tools\acceptance\HandyDualTranslatorInsertionProbe.exe"
$gateEvaluatorPath = Join-Path $portableRoot "tools\acceptance\HandyDualTranslatorReleaseAuthority.exe"
$configSchemaPath = Join-Path $portableRoot "schemas\config.schema.v4.json"
$extensionManifestPath = Join-Path $portableRoot "extension\manifest.json"
$extensionManifest = Get-Content -LiteralPath $extensionManifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
if ($extensionManifest.manifest_version -ne 3 -or $extensionManifest.version -cne '0.5.0.2') {
  throw "Extracted extension identity is invalid."
}

$canonicalBinding = $OrdinaryBinding.Trim().ToLowerInvariant() -replace '\s+', ''
if ($canonicalBinding -notin @('space', 'ctrl+space', 'alt+space', 'ctrl+alt+space', 'alt+shift+space', 'ctrl+shift+space')) {
  throw "Ordinary binding is outside the accepted Handy grammar: $OrdinaryBinding"
}

$schemaNames = @(Get-ChildItem -LiteralPath (Join-Path $portableRoot 'schemas') -File -Filter '*.json' |
  Sort-Object Name | ForEach-Object { $_.Name })
if ($schemaNames.Count -lt 10) {
  throw 'Frozen portable schema inventory is unexpectedly incomplete.'
}
$schemaHashes = [ordered]@{}
foreach ($schemaName in $schemaNames) {
  $schemaHashes[$schemaName] = Get-Sha256 (Join-Path $portableRoot "schemas\$schemaName")
}

$freeze = [ordered]@{
  schema_version = '3.0'
  candidate = [ordered]@{
    version = $Version
    git_commit = $commit
    git_tree = $tree
    source_sha256 = Get-Sha256 (Join-Path $artifactRoot $names.source)
    portable_sha256 = Get-Sha256 (Join-Path $artifactRoot $names.portable)
    setup_sha256 = Get-Sha256 (Join-Path $artifactRoot $names.setup)
    extension_sha256 = Get-Sha256 (Join-Path $artifactRoot $names.extension)
    bridge_sha256 = Get-Sha256 $bridgePath
    handy_sha256 = Get-Sha256 $HandyPatchedPath
    acceptance_probe_sha256 = Get-Sha256 $probePath
    gate_evaluator_sha256 = Get-Sha256 $gateEvaluatorPath
    config_sha256 = Get-Sha256 $configSchemaPath
  }
  git_tag = $tag
  baseline_git_commit = $baselineCommit
  baseline_git_tree = $baselineTree
  branch_name = $branch
  baseline_is_ancestor = $true
  git_status_clean = $true
  created_at_utc = (Get-Date).ToUniversalTime().ToString('o')
  original_handy_sha256 = Get-Sha256 $OriginalHandyPath
  handy_patch_sha256 = Get-Sha256 (Join-Path $root 'patches\handy-fail-closed.patch')
  candidate_package_manifest_sha256 = Get-Sha256 $candidatePackageManifestPath
  handy_source_commit = '17d6c763413e3e29ec5cee76aa19ad01eccb73b2'
  handy_source_tree = '741615b433d5722e19a52180a1dd11b4150f4c90'
  original_settings_sha256 = Get-Sha256 $OriginalSettingsPath
  ordinary_binding = $canonicalBinding
  extension_id = 'onmgjhfgdnlociaogdkfmgmcmfnbjgeh'
  extension_version = [string]$extensionManifest.version
  schema_sha256 = $schemaHashes
}

$outputFull = if ([System.IO.Path]::IsPathRooted($OutputPath)) {
  [System.IO.Path]::GetFullPath($OutputPath)
} else {
  [System.IO.Path]::GetFullPath((Join-Path $root $OutputPath))
}
[System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($outputFull)) | Out-Null
$json = $freeze | ConvertTo-Json -Depth 8
[System.IO.File]::WriteAllText($outputFull, $json + [Environment]::NewLine, [System.Text.UTF8Encoding]::new($false))

[ordered]@{
  status = 'PASS'
  path = $outputFull
  sha256 = Get-Sha256 $outputFull
  version = $Version
  git_commit = $commit
  git_tree = $tree
  tag = $tag
} | ConvertTo-Json -Depth 4
