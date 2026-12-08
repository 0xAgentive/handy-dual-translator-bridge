param(
  [string]$KeepVersion = "0.5.0-rc.2"
)

$ErrorActionPreference = "Stop"
$root = Resolve-Path "$PSScriptRoot\.."
$dist = Join-Path $root "dist"
if (-not (Test-Path -LiteralPath $dist)) {
  @{ deleted_count = 0; deleted_bytes = 0; kept_version = $KeepVersion } | ConvertTo-Json
  exit 0
}

$distPath = (Resolve-Path -LiteralPath $dist).Path
$delete = @()
$artifactDir = Join-Path $distPath "artifacts"
if (Test-Path -LiteralPath $artifactDir) {
  $delete += Get-ChildItem -LiteralPath $artifactDir -File |
    Where-Object { $_.Name -like "Handy-Dual-Translator-Bridge*" -and $_.Name -notlike "*$KeepVersion*" }
}

foreach ($name in @("publish", "extract-validation", "source-stage", "evidence-stage")) {
  $stage = Join-Path $distPath $name
  if (Test-Path -LiteralPath $stage) {
    $delete += Get-Item -LiteralPath $stage
  }
}

foreach ($baseName in @("src", "tests", "installer")) {
  $base = Join-Path $root $baseName
  if (Test-Path -LiteralPath $base) {
    $delete += Get-ChildItem -LiteralPath $base -Directory -Recurse -Force -ErrorAction SilentlyContinue |
      Where-Object { $_.Name -in @("bin", "obj") }
  }
}

$installerPayload = Join-Path $root "installer\Setup\Payload"
if (Test-Path -LiteralPath $installerPayload) {
  $delete += Get-Item -LiteralPath $installerPayload
}

$deleted = @()
$deletedBytes = 0L
$rootPath = [System.IO.Path]::GetFullPath($root).TrimEnd('\', '/')
$candidates = @($delete | ForEach-Object {
  [System.IO.Path]::GetFullPath($_.FullName).TrimEnd('\', '/')
} | Sort-Object { $_.Length }, { $_ } -Unique)
$targets = @()
foreach ($candidate in $candidates) {
  $nested = $false
  foreach ($parent in $targets) {
    if ($candidate.StartsWith($parent + [System.IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
      $nested = $true
      break
    }
  }
  if (-not $nested) {
    $targets += $candidate
  }
}

foreach ($full in $targets) {
  if (-not $full.StartsWith($rootPath + [System.IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or
      -not (Test-Path -LiteralPath $full)) {
    throw "Refusing to delete outside workspace: $full"
  }

  $item = Get-Item -LiteralPath $full -Force
  if (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
    throw "Refusing to delete a reparse point: $full"
  }

  $bytes = if ($item.PSIsContainer) {
    (Get-ChildItem -LiteralPath $full -Recurse -Force -File -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum
  } else {
    $item.Length
  }
  if ($null -eq $bytes) {
    $bytes = 0
  }
  $deletedBytes += [long]$bytes
  $deleted += $full
  Remove-Item -LiteralPath $full -Recurse -Force
}

$safeVersion = $KeepVersion.ToUpperInvariant().Replace(".", "_").Replace("-", "_")
$manifest = Join-Path $root "evidence\${safeVersion}_CLEANUP_DELETED_PATHS.txt"
$manifestDirectory = Split-Path -Parent $manifest
if (-not (Test-Path -LiteralPath $manifestDirectory)) {
  New-Item -ItemType Directory -Path $manifestDirectory | Out-Null
}
$deleted | Set-Content -LiteralPath $manifest -Encoding UTF8

[ordered]@{
  deleted_count = $deleted.Count
  deleted_bytes = $deletedBytes
  deleted_gb = [math]::Round($deletedBytes / 1GB, 3)
  kept_version = $KeepVersion
  clean_evidence = $false
  manifest = $manifest
} | ConvertTo-Json
