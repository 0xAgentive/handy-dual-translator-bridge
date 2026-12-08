[CmdletBinding()]
param(
  [Parameter(Mandatory = $true)][string]$Version,
  [Parameter(Mandatory = $true)][string]$CandidateFreezePath,
  [Parameter(Mandatory = $true)][string]$EvidenceRoot,
  [Parameter(Mandatory = $true)][string]$EvidenceIndexPath,
  [Parameter(Mandatory = $true)][string]$EvaluatorPath,
  [string]$DerivedGateReportPath,
  [string]$ArtifactDirectory,
  [string]$GitBundlePath
)

$ErrorActionPreference = 'Stop'
$repoRoot = [System.IO.Path]::GetFullPath((Resolve-Path "$PSScriptRoot\..").Path).TrimEnd('\', '/')
if ([string]::IsNullOrWhiteSpace($ArtifactDirectory)) {
  $ArtifactDirectory = Join-Path $repoRoot 'dist\artifacts'
}
$artifactRoot = [System.IO.Path]::GetFullPath($ArtifactDirectory).TrimEnd('\', '/')

function Get-Sha256([string]$Path) {
  if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
    throw "Release input is missing: $Path"
  }
  (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Assert-Sha256([string]$Value, [string]$Label) {
  if ($Value -cnotmatch '^[a-f0-9]{64}$') {
    throw "$Label is not a lowercase SHA-256."
  }
}

function Read-Json([string]$Path) {
  Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json
}

function Resolve-RegularFile([string]$Path, [string]$Label) {
  $full = [System.IO.Path]::GetFullPath((Resolve-Path -LiteralPath $Path).Path)
  $item = Get-Item -LiteralPath $full -Force
  if ($item.PSIsContainer -or
      (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0)) {
    throw "$Label must be a regular file."
  }
  $full
}

function Resolve-IndexedFile([string]$Root, [string]$Locator, [string]$Label) {
  if ([string]::IsNullOrWhiteSpace($Locator) -or [System.IO.Path]::IsPathRooted($Locator) -or
      $Locator -match '(^|[\\/])\.\.([\\/]|$)' -or $Locator -match '[\r\n]') {
    throw "$Label has an unsafe locator."
  }
  $rootPrefix = $Root.TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar
  $full = [System.IO.Path]::GetFullPath((Join-Path $Root $Locator))
  if (-not $full.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw "$Label escaped EvidenceRoot."
  }
  Resolve-RegularFile $full $Label
}

function Get-IndexedArtifact([object]$Index, [string]$Role) {
  $matches = @($Index.artifacts | Where-Object { [string]$_.role -ceq $Role })
  if ($matches.Count -ne 1) {
    throw "Evidence index must contain exactly one '$Role' artifact."
  }
  $matches[0]
}

if ($Version -cnotmatch '^0\.5\.0-rc\.(?:[2-9]|[1-9][0-9]+)$') {
  throw "Final owner release requires 0.5.0-rc.2 or later; received $Version."
}
if (-not (Test-Path -LiteralPath $artifactRoot -PathType Container)) {
  throw 'ArtifactDirectory must already contain the frozen candidate artifacts.'
}
$evidenceRootFull = [System.IO.Path]::GetFullPath((Resolve-Path -LiteralPath $EvidenceRoot).Path).TrimEnd('\', '/')
$freezePath = Resolve-RegularFile $CandidateFreezePath 'CandidateFreezePath'
$indexPath = Resolve-RegularFile $EvidenceIndexPath 'EvidenceIndexPath'
$evaluator = Resolve-RegularFile $EvaluatorPath 'EvaluatorPath'
$evidencePrefix = $evidenceRootFull + [System.IO.Path]::DirectorySeparatorChar
if (-not $indexPath.StartsWith($evidencePrefix, [StringComparison]::OrdinalIgnoreCase)) {
  throw 'EvidenceIndexPath must be inside EvidenceRoot.'
}

$freeze = Read-Json $freezePath
$freezeSha256 = Get-Sha256 $freezePath
if ($freeze.schema_version -cne '3.0' -or $freeze.candidate.version -cne $Version -or
    $freeze.git_tag -cne "v$Version" -or $freeze.git_status_clean -ne $true) {
  throw 'Candidate freeze identity is invalid.'
}
$index = Read-Json $indexPath
$indexedFreeze = Get-IndexedArtifact $index 'candidate_freeze'
$indexedFreezePath = Resolve-IndexedFile $evidenceRootFull ([string]$indexedFreeze.locator) 'candidate freeze evidence'
if ((Get-Sha256 $indexedFreezePath) -cne $freezeSha256 -or
    [string]$index.candidate_freeze_sha256 -cne $freezeSha256 -or
    [string]$index.candidate_version -cne $Version) {
  throw 'Evidence index is not bound to the exact candidate freeze.'
}
if ((Get-Sha256 $evaluator) -cne [string]$freeze.candidate.gate_evaluator_sha256) {
  throw 'Evaluator executable does not match the frozen evaluator identity.'
}

$artifactNames = [ordered]@{
  setup = "Handy-Dual-Translator-Bridge-$Version-Setup.exe"
  portable = "Handy-Dual-Translator-Bridge-$Version-Portable.zip"
  extension = "Handy-Dual-Translator-Bridge-Extension-$Version.zip"
  source = "Handy-Dual-Translator-Bridge-$Version-Source.zip"
  symbols = "Handy-Dual-Translator-Bridge-$Version-Symbols.zip"
  evidence = "Handy-Dual-Translator-Bridge-$Version-Evidence.zip"
}
$candidatePackageManifestPath = Join-Path $artifactRoot 'candidate-package-manifest.json'
Assert-Sha256 ([string]$freeze.candidate_package_manifest_sha256) 'candidate package manifest identity'
if ((Get-Sha256 $candidatePackageManifestPath) -cne [string]$freeze.candidate_package_manifest_sha256) {
  throw 'Pre-acceptance candidate package manifest changed after freeze.'
}
foreach ($role in @('source', 'portable', 'setup', 'extension')) {
  $expected = [string]$freeze.candidate.PSObject.Properties["${role}_sha256"].Value
  Assert-Sha256 $expected "frozen $role identity"
  if ((Get-Sha256 (Join-Path $artifactRoot $artifactNames[$role])) -cne $expected) {
    throw "Frozen $role artifact changed after live testing."
  }
}

if ([string]::IsNullOrWhiteSpace($DerivedGateReportPath)) {
  $DerivedGateReportPath = Join-Path $evidenceRootFull 'release\owner-p0-derived-gates.json'
}
$derivedPath = [System.IO.Path]::GetFullPath($DerivedGateReportPath)
if (-not $derivedPath.StartsWith($evidencePrefix, [StringComparison]::OrdinalIgnoreCase)) {
  throw 'Derived gate report must stay inside EvidenceRoot.'
}
if (Test-Path -LiteralPath $derivedPath) {
  throw 'Derived gate report already exists; final release evidence is append-only.'
}
[System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($derivedPath)) | Out-Null
& $evaluator --evidence-root $evidenceRootFull --index $indexPath --output $derivedPath
if ($LASTEXITCODE -ne 0) {
  throw "Frozen owner P0 evaluator failed with exit code $LASTEXITCODE."
}

$derived = Read-Json $derivedPath
$expectedGateIds = @(1..40 | ForEach-Object { 'P0-{0:D2}' -f $_ })
$actualGateIds = @($derived.gates | ForEach-Object { [string]$_.id } | Sort-Object)
if ($derived.schema_version -cne '3.0' -or $derived.candidate_version -cne $Version -or
    $derived.candidate_freeze_sha256 -cne $freezeSha256 -or
    $derived.evidence_index_sha256 -cne (Get-Sha256 $indexPath) -or
    $derived.evaluator.sha256 -cne (Get-Sha256 $evaluator) -or
    [int]$derived.p0_total -ne 40 -or [int]$derived.p0_pass -ne 40 -or
    [int]$derived.p0_fail -ne 0 -or [int]$derived.p0_not_evaluated -ne 0 -or
    @($derived.gates).Count -ne 40 -or
    [string]::Join("`n", $actualGateIds) -cne [string]::Join("`n", $expectedGateIds) -or
    @($derived.gates | Where-Object { $_.status -cne 'pass' }).Count -ne 0) {
  throw 'Frozen evaluator did not derive a complete 40/40 PASS; candidate is not deliverable.'
}

$rollbackArtifact = Get-IndexedArtifact $index 'rollback_restore'
$approvalArtifact = Get-IndexedArtifact $index 'owner_approval'
$rollbackPath = Resolve-IndexedFile $evidenceRootFull ([string]$rollbackArtifact.locator) 'rollback evidence'
$approvalPath = Resolve-IndexedFile $evidenceRootFull ([string]$approvalArtifact.locator) 'owner approval evidence'
$rollback = Read-Json $rollbackPath
$approval = Read-Json $approvalPath
if ($approval.decision -cne 'approve_owner_local' -or $approval.owner_local_risk_accepted -ne $true -or
    $approval.unsigned_setup_accepted -ne $true -or $approval.patched_handy_accepted -ne $true -or
    $approval.exact_hashes_approved -ne $true -or
    [string]$approval.evidence_set_sha256 -cne [string]$derived.evidence_set_sha256) {
  throw 'Owner approval is incomplete or is not bound to this exact evidence set.'
}

$forbiddenEvidence = @(Get-ChildItem -LiteralPath $evidenceRootFull -File -Recurse -Force | Where-Object {
  $_.FullName -match '(?i)(acceptance[\\/]protected|live-system-backup|secret\.(?:dat|dpapi)|config\.json$)' -or
  $_.Name -match '(?i)(token|cookie|password)'
})
if ($forbiddenEvidence.Count -ne 0) {
  throw "Evidence contains restricted material: $($forbiddenEvidence[0].FullName)"
}

$stage = [System.IO.Path]::GetFullPath((Join-Path $repoRoot 'dist\final-evidence-stage'))
$distPrefix = [System.IO.Path]::GetFullPath((Join-Path $repoRoot 'dist')).TrimEnd('\', '/') +
  [System.IO.Path]::DirectorySeparatorChar
if (-not $stage.StartsWith($distPrefix, [StringComparison]::OrdinalIgnoreCase)) {
  throw 'Evidence stage escaped dist.'
}
if (Test-Path -LiteralPath $stage) {
  $stageItem = Get-Item -LiteralPath $stage -Force
  if (($stageItem.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
    throw 'Evidence stage cannot be a reparse point.'
  }
  Remove-Item -LiteralPath $stage -Recurse -Force
}
[System.IO.Directory]::CreateDirectory($stage) | Out-Null
foreach ($item in Get-ChildItem -LiteralPath $evidenceRootFull -Force) {
  Copy-Item -LiteralPath $item.FullName -Destination $stage -Recurse -Force
}
[System.IO.Directory]::CreateDirectory((Join-Path $stage 'release')) | Out-Null
Copy-Item -LiteralPath $candidatePackageManifestPath `
  -Destination (Join-Path $stage 'release\pre-acceptance-candidate-package-manifest.json') -Force

$secretScan = & powershell -NoProfile -ExecutionPolicy Bypass `
  -File (Join-Path $repoRoot 'tests\security\scan-secrets.ps1') -Root $stage 2>&1
if ($LASTEXITCODE -ne 0) {
  throw "Final evidence secret scan failed: $($secretScan -join ' ')"
}
$evidenceZip = Join-Path $artifactRoot $artifactNames.evidence
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repoRoot 'scripts\New-DeterministicZip.ps1') `
  -SourceDirectory $stage -OutputPath $evidenceZip | Out-Null
if ($LASTEXITCODE -ne 0) {
  throw 'Final deterministic Evidence ZIP failed.'
}

$manifest = [ordered]@{
  schema_version = '3.0'
  candidate = [ordered]@{
    version = $Version
    git_commit = [string]$freeze.candidate.git_commit
    git_tree = [string]$freeze.candidate.git_tree
    tag = [string]$freeze.git_tag
    candidate_freeze_sha256 = $freezeSha256
    source_sha256 = [string]$freeze.candidate.source_sha256
    portable_sha256 = [string]$freeze.candidate.portable_sha256
    setup_sha256 = [string]$freeze.candidate.setup_sha256
    extension_sha256 = [string]$freeze.candidate.extension_sha256
    bridge_sha256 = [string]$freeze.candidate.bridge_sha256
    handy_sha256 = [string]$freeze.candidate.handy_sha256
    acceptance_probe_sha256 = [string]$freeze.candidate.acceptance_probe_sha256
    gate_evaluator_sha256 = [string]$freeze.candidate.gate_evaluator_sha256
    config_sha256 = [string]$freeze.candidate.config_sha256
  }
  evidence_index_sha256 = Get-Sha256 $indexPath
  gate_report_sha256 = Get-Sha256 $derivedPath
  final_evidence_zip_sha256 = Get-Sha256 $evidenceZip
  p0 = [ordered]@{ total = 40; pass = 40; fail = 0; not_evaluated = 0 }
  owner_local_status = 'DELIVERED_OWNER_RC'
  distribution_status = 'blocked_unsigned'
  signing_status = 'unsigned'
  patched_handy_trust_acceptance = $true
  rollback = [ordered]@{
    report_sha256 = Get-Sha256 $rollbackPath
    original_restored = [bool]$rollback.original.restored
    ordinary_smoke_passed = [bool]$rollback.original.ordinary_notepad_smoke
    final_candidate_restored = [bool]$rollback.candidate_restore.restored
    final_smoke_passed = [bool]($rollback.candidate_restore.ordinary_smoke -and
      $rollback.candidate_restore.translated_web_smoke -and $rollback.candidate_restore.fail_closed_smoke)
  }
  owner_approval = [ordered]@{
    operator_id = 'owner-local-operator'
    approved_at_utc = [string]$approval.approved_at_utc
    unsigned_setup_accepted = [bool]$approval.unsigned_setup_accepted
    patched_handy_accepted = [bool]$approval.patched_handy_accepted
    exact_hashes_approved = [bool]$approval.exact_hashes_approved
    approval_record_sha256 = Get-Sha256 $approvalPath
  }
}
$manifestPath = Join-Path $artifactRoot 'final-owner-release-manifest.json'
[System.IO.File]::WriteAllText(
  $manifestPath,
  ($manifest | ConvertTo-Json -Depth 10) + [Environment]::NewLine,
  [System.Text.UTF8Encoding]::new($false))

$hashTargets = @(Get-ChildItem -LiteralPath $artifactRoot -File | Where-Object {
  $_.Name -ne 'FILE_HASHES.sha256'
} | Sort-Object Name)
$hashLines = @($hashTargets | ForEach-Object { "$(Get-Sha256 $_.FullName)  $($_.Name)" })
[System.IO.File]::WriteAllLines(
  (Join-Path $artifactRoot 'FILE_HASHES.sha256'),
  $hashLines,
  [System.Text.UTF8Encoding]::new($false))

$result = [ordered]@{
  status = 'PASS'
  owner_release_status = 'DELIVERED_OWNER_RC'
  distribution_status = 'blocked_unsigned'
  signing_status = 'unsigned'
  p0_total = 40
  p0_pass = 40
  p0_fail = 0
  p0_not_evaluated = 0
  manifest_path = $manifestPath
  manifest_sha256 = Get-Sha256 $manifestPath
  evidence_zip_path = $evidenceZip
  evidence_zip_sha256 = Get-Sha256 $evidenceZip
  derived_gate_report_path = $derivedPath
  derived_gate_report_sha256 = Get-Sha256 $derivedPath
}
if (-not [string]::IsNullOrWhiteSpace($GitBundlePath)) {
  $bundle = Resolve-RegularFile $GitBundlePath 'GitBundlePath'
  $result.git_bundle_path = $bundle
  $result.git_bundle_sha256 = Get-Sha256 $bundle
}
$result | ConvertTo-Json -Depth 5
