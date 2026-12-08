param(
  [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$root = [System.IO.Path]::GetFullPath((Resolve-Path "$PSScriptRoot\..").Path).TrimEnd('\', '/')
$version = "0.5.0-rc.2"
$dist = Join-Path $root "dist"
$artifacts = Join-Path $dist "artifacts"
$work = Join-Path $dist "package-work"
$validation = Join-Path $dist "extract-validation\$version"
$zipScript = Join-Path $root "scripts\New-DeterministicZip.ps1"

function Reset-GeneratedDirectory([string]$Path) {
  $full = [System.IO.Path]::GetFullPath($Path).TrimEnd('\', '/')
  $distPrefix = [System.IO.Path]::GetFullPath($dist).TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar
  if (-not $full.StartsWith($distPrefix, [StringComparison]::OrdinalIgnoreCase) -or $full.Length -le $distPrefix.Length) {
    throw "Refusing to reset a directory outside dist: $full"
  }
  if (Test-Path -LiteralPath $full) {
    $item = Get-Item -LiteralPath $full -Force
    if (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
      throw "Refusing to reset a reparse point: $full"
    }
    Remove-Item -LiteralPath $full -Recurse -Force
  }
  New-Item -ItemType Directory -Path $full | Out-Null
}

function Copy-TreeFiltered {
  param(
    [Parameter(Mandatory = $true)][string]$Source,
    [Parameter(Mandatory = $true)][string]$Destination,
    [string[]]$AdditionalExcludedDirectories = @(),
    [string[]]$AdditionalExcludedFiles = @()
  )

  $sourceFull = [System.IO.Path]::GetFullPath($Source).TrimEnd('\', '/')
  $destinationFull = [System.IO.Path]::GetFullPath($Destination).TrimEnd('\', '/')
  $excludedDirectories = @(".git", ".cache", ".vs", "dist", "evidence", "node_modules", "coverage", "bin", "obj", "Payload", ".builds", ".agy", ".agents", ".pipeline_adopt_backup", ".playwright") + $AdditionalExcludedDirectories
  $excludedFiles = @(
    "FILE_HASHES.sha256", "SOURCE_TREE_HASHES.sha256", "release-manifest.json", "config.json", "secret.dat"
  ) + $AdditionalExcludedFiles
  New-Item -ItemType Directory -Force -Path $destinationFull | Out-Null

  foreach ($item in Get-ChildItem -LiteralPath $sourceFull -Force) {
    if ($item.PSIsContainer -and $excludedDirectories -contains $item.Name) {
      continue
    }
    if (-not $item.PSIsContainer -and ($excludedFiles -contains $item.Name -or $item.Name -like "*.user" -or $item.Name -like "*.suo" -or $item.Name -like ".env*")) {
      continue
    }
    if (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
      throw "Release staging refuses reparse points: $($item.FullName)"
    }
    $target = Join-Path $destinationFull $item.Name
    if ($item.PSIsContainer) {
      Copy-TreeFiltered -Source $item.FullName -Destination $target -AdditionalExcludedDirectories $AdditionalExcludedDirectories -AdditionalExcludedFiles $AdditionalExcludedFiles
    } else {
      Copy-Item -LiteralPath $item.FullName -Destination $target -Force
    }
  }
}

function Copy-DirectoryContents([string]$Source, [string]$Destination) {
  New-Item -ItemType Directory -Force -Path $Destination | Out-Null
  foreach ($item in Get-ChildItem -LiteralPath $Source -Force) {
    if (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
      throw "Release staging refuses reparse points: $($item.FullName)"
    }
    Copy-Item -LiteralPath $item.FullName -Destination $Destination -Recurse -Force
  }
}

function New-ReleaseZip([string]$Source, [string]$Output) {
  powershell -NoProfile -InputFormat None -ExecutionPolicy Bypass -File $zipScript -SourceDirectory $Source -OutputPath $Output | Out-Null
  if ($LASTEXITCODE -ne 0) {
    throw "Deterministic ZIP creation failed for $Output with exit code $LASTEXITCODE."
  }
}

function Write-Utf8NoBom([string]$Path, [string]$Text) {
  [System.IO.File]::WriteAllText($Path, $Text, [System.Text.UTF8Encoding]::new($false))
}

function Get-RelativeForwardPath([string]$Base, [string]$Path) {
  $baseFull = [System.IO.Path]::GetFullPath($Base).TrimEnd('\', '/')
  $pathFull = [System.IO.Path]::GetFullPath($Path)
  $pathFull.Substring($baseFull.Length).TrimStart('\', '/').Replace('\', '/')
}

Push-Location $root
try {
  powershell -NoProfile -InputFormat None -ExecutionPolicy Bypass -File ".\scripts\build.ps1" -Configuration $Configuration
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

  Reset-GeneratedDirectory $artifacts
  Reset-GeneratedDirectory $work
  Reset-GeneratedDirectory $validation
  $staleFinalManifest = Join-Path $dist "release-manifest.json"
  if (Test-Path -LiteralPath $staleFinalManifest -PathType Leaf) {
    Remove-Item -LiteralPath $staleFinalManifest -Force
  }

  $portableStage = Join-Path $work "portable"
  $extensionStage = Join-Path $work "extension"
  $sourceStage = Join-Path $work "source"
  $evidenceStage = Join-Path $work "evidence"
  $symbolsStage = Join-Path $work "symbols"
  foreach ($stage in @($portableStage, $extensionStage, $sourceStage, $evidenceStage, $symbolsStage)) {
    New-Item -ItemType Directory -Path $stage | Out-Null
  }

  Copy-DirectoryContents (Join-Path $dist "publish\app") $portableStage
  Copy-Item -LiteralPath (Join-Path $dist "publish\extension") -Destination (Join-Path $portableStage "extension") -Recurse -Force
  Copy-Item -LiteralPath (Join-Path $dist "publish\com.handy_local_chrome_translator.bridge.json") -Destination $portableStage -Force
  Copy-DirectoryContents (Join-Path $dist "publish\extension") $extensionStage

  Copy-TreeFiltered -Source $root -Destination $sourceStage
  $sourceHashLines = @(Get-ChildItem -LiteralPath $sourceStage -File -Recurse -Force | ForEach-Object {
    $relative = Get-RelativeForwardPath $sourceStage $_.FullName
    $hash = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    [pscustomobject]@{ Relative = $relative; Line = "$hash  $relative" }
  } | Sort-Object Relative | ForEach-Object { $_.Line })
  [System.IO.File]::WriteAllLines((Join-Path $sourceStage "SOURCE_TREE_HASHES.sha256"), $sourceHashLines, [System.Text.UTF8Encoding]::new($false))

  $evidenceSource = Join-Path $root "evidence"
  if (Test-Path -LiteralPath $evidenceSource -PathType Container) {
    Copy-TreeFiltered -Source $evidenceSource -Destination (Join-Path $evidenceStage "evidence") -AdditionalExcludedDirectories @("live-system-backup")
  } else {
    New-Item -ItemType Directory -Path (Join-Path $evidenceStage "evidence") | Out-Null
  }
  if (Test-Path -LiteralPath (Join-Path $root "archive\rejected-routes")) {
    Copy-TreeFiltered -Source (Join-Path $root "archive\rejected-routes") -Destination (Join-Path $evidenceStage "archive\rejected-routes")
  }
  foreach ($file in @(
    "RELEASE_STATUS_RU.md",
    "TEST_REPORT.md",
    "AUDITOR_HANDOFF_RU.md",
    "HANDY_PATCH_RU.md",
    "PRIVACY_RU.md",
    "SECURITY.md",
    "ROLLBACK_RU.md"
  )) {
    $path = Join-Path $root $file
    if (Test-Path -LiteralPath $path -PathType Leaf) {
      Copy-Item -LiteralPath $path -Destination $evidenceStage -Force
    }
  }
  if (Test-Path -LiteralPath (Join-Path $root "docs")) {
    Copy-TreeFiltered -Source (Join-Path $root "docs") -Destination (Join-Path $evidenceStage "docs")
  }
  Copy-TreeFiltered -Source (Join-Path $root "schemas") -Destination (Join-Path $evidenceStage "schemas")
  $evidenceTools = Join-Path $evidenceStage "tools"
  New-Item -ItemType Directory -Path $evidenceTools | Out-Null
  Copy-Item -LiteralPath `
    (Join-Path $root "tests\e2e\validate-evidence.mjs"), `
    (Join-Path $root "tests\e2e\web-live-cases.jsonl"), `
    (Join-Path $root "tests\e2e\web-unicode-cases.jsonl") `
    -Destination $evidenceTools -Force

  Copy-DirectoryContents (Join-Path $dist "publish\symbols") $symbolsStage
  Write-Utf8NoBom (Join-Path $symbolsStage "README_RU.txt") ("Отладочные символы Handy Dual Translator Bridge $version.`r`nОни отделены от пользовательских пакетов и не требуются для запуска.`r`n")

  $setup = Join-Path $artifacts "Handy-Dual-Translator-Bridge-$version-Setup.exe"
  $setupRepro = Join-Path $work "Handy-Dual-Translator-Bridge-$version-Setup.repro.exe"
  powershell -NoProfile -InputFormat None -ExecutionPolicy Bypass -File ".\scripts\build-installer.ps1" -Version $version -OutputPath $setup
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  powershell -NoProfile -InputFormat None -ExecutionPolicy Bypass -File ".\scripts\build-installer.ps1" -Version $version -OutputPath $setupRepro
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  if ((Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash -cne (Get-FileHash -LiteralPath $setupRepro -Algorithm SHA256).Hash) {
    throw "Setup reproducibility check failed."
  }

  $portable = Join-Path $artifacts "Handy-Dual-Translator-Bridge-$version-Portable.zip"
  $extension = Join-Path $artifacts "Handy-Dual-Translator-Bridge-Extension-$version.zip"
  $source = Join-Path $artifacts "Handy-Dual-Translator-Bridge-$version-Source.zip"
  $evidence = Join-Path $artifacts "Handy-Dual-Translator-Bridge-$version-Evidence.zip"
  $symbols = Join-Path $artifacts "Handy-Dual-Translator-Bridge-$version-Symbols.zip"
  New-ReleaseZip $portableStage $portable
  New-ReleaseZip $extensionStage $extension
  New-ReleaseZip $sourceStage $source
  New-ReleaseZip $evidenceStage $evidence
  New-ReleaseZip $symbolsStage $symbols

  $binaryArtifacts = @($setup, $portable, $extension, $source, $evidence, $symbols) | Sort-Object { [System.IO.Path]::GetFileName($_) }
  $artifactRecords = @($binaryArtifacts | ForEach-Object {
    $item = Get-Item -LiteralPath $_
    [ordered]@{
      name = $item.Name
      size_bytes = $item.Length
      sha256 = (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    }
  })

  $candidatePackageManifest = [ordered]@{
    schema_version = "1.0"
    candidate_version = $version
    candidate_identity = "pre_owner_acceptance_candidate_package"
    release_authority = $false
    package_state = "awaiting_owner_acceptance"
    reason = "Candidate package created before owner physical acceptance. This file has no release authority; all 40 owner P0 gates remain not_evaluated until the exact hash-bound live run, rollback drill, final evidence assembly, and finalizer complete."
    p0_total = 40
    p0_pass = 0
    p0_fail = 0
    p0_not_evaluated = 40
    critical_not_evaluated = @(
      "physical Alt+Space conflict and focus behavior",
      "microphone-to-translation exactly-one target insertion",
      "live Handy UI zero-insertion across protected failure families",
      "clean-account Setup install/repair/uninstall",
      "full rollback drill and frozen-candidate restoration",
      "unsigned Setup and patched Handy trust decision",
      "owner acceptance"
    )
    provider_route = "native_isolated_edge_consumer_dom"
    default_provider = "google_translate_web"
    selected_model_id = "translated-dictation-selected-ru-en"
    prompt = '${output}'
    failure_policy = "block"
    automatic_provider_fallback = $false
    setup_code_signing = "unsigned_not_evaluated"
    setup_reproducible_in_workspace = $true
    deterministic_zip_epoch = "2026-08-08T00:00:00Z"
    acceptance_integrity_handoff_sha256 = "4aeb7e78669ecd6f1e60349fb9d0b9f0eb84080dd5ceeab6544d068439083796"
    donor_source_sha256 = "774a6b5107dc0dbd4667f060e83af4a60ee2b3281b7b19e8eedd833be7d28465"
    artifacts = $artifactRecords
  }
  $manifestPath = Join-Path $artifacts "candidate-package-manifest.json"
  Write-Utf8NoBom $manifestPath (($candidatePackageManifest | ConvertTo-Json -Depth 8) + [Environment]::NewLine)

  $hashTargets = @($binaryArtifacts + $manifestPath) | Sort-Object { [System.IO.Path]::GetFileName($_) }
  $hashLines = @($hashTargets | ForEach-Object {
    $item = Get-Item -LiteralPath $_
    $hash = (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $($item.Name)"
  })
  $hashPath = Join-Path $artifacts "FILE_HASHES.sha256"
  [System.IO.File]::WriteAllLines($hashPath, $hashLines, [System.Text.UTF8Encoding]::new($false))

  $validationJson = powershell -NoProfile -InputFormat None -ExecutionPolicy Bypass -File ".\scripts\Test-ReleaseArtifacts.ps1" -ArtifactDirectory $artifacts -Version $version -ValidationDirectory $validation
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  Write-Utf8NoBom (Join-Path $dist "package-validation.json") (($validationJson -join [Environment]::NewLine) + [Environment]::NewLine)
  Copy-Item -LiteralPath $manifestPath -Destination (Join-Path $dist "candidate-package-manifest.json") -Force
  Copy-Item -LiteralPath $hashPath -Destination (Join-Path $root "FILE_HASHES.sha256") -Force

  Get-ChildItem -LiteralPath $artifacts -File | Sort-Object Name | Select-Object Name,Length
  $validationJson
}
finally {
  Pop-Location
}
