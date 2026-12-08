[CmdletBinding()]
param(
  [Parameter(Mandatory = $true)][string]$SourceRepository,
  [Parameter(Mandatory = $true)][string]$OutputPath,
  [string]$CargoTargetDirectory
)

$ErrorActionPreference = 'Stop'
$bridgeRoot = [System.IO.Path]::GetFullPath((Resolve-Path "$PSScriptRoot\..").Path).TrimEnd('\', '/')
$sourceRoot = [System.IO.Path]::GetFullPath((Resolve-Path -LiteralPath $SourceRepository).Path).TrimEnd('\', '/')
$patchPath = Join-Path $bridgeRoot 'patches\handy-fail-closed.patch'
$expectedCommit = '17d6c763413e3e29ec5cee76aa19ad01eccb73b2'
$expectedTree = '741615b433d5722e19a52180a1dd11b4150f4c90'
$expectedPatchSha256 = '63c6b1ee8d1d3ad4866170b9b27fa98dd61c9592d0a829a27e9e4a69ab621727'

function Assert-LastExit([string]$Step) {
  if ($LASTEXITCODE -ne 0) {
    throw "$Step failed with exit code $LASTEXITCODE."
  }
}

function Invoke-GitSingle([string[]]$Arguments) {
  $lines = @(& git -C $sourceRoot @Arguments 2>&1)
  Assert-LastExit "git $($Arguments -join ' ')"
  if ($lines.Count -ne 1 -or [string]::IsNullOrWhiteSpace([string]$lines[0])) {
    throw "git $($Arguments -join ' ') returned an ambiguous result."
  }
  [string]$lines[0]
}

if (-not (Test-Path -LiteralPath (Join-Path $sourceRoot '.git'))) {
  throw "SourceRepository is not a Git checkout: $sourceRoot"
}
if ((Invoke-GitSingle @('rev-parse', 'HEAD')) -cne $expectedCommit -or
    (Invoke-GitSingle @('rev-parse', 'HEAD^{tree}')) -cne $expectedTree) {
  throw 'Handy source commit/tree does not match exact upstream v0.9.4.'
}
$sourceStatus = @(& git -C $sourceRoot status --porcelain=v1 --untracked-files=normal)
Assert-LastExit 'git status'
if ($sourceStatus.Count -ne 0) {
  throw 'Handy source checkout must be clean before applying the release patch.'
}
$patchSha256 = (Get-FileHash -LiteralPath $patchPath -Algorithm SHA256).Hash.ToLowerInvariant()
if ($patchSha256 -cne $expectedPatchSha256) {
  throw "Handy patch identity mismatch: $patchSha256"
}

& git -C $sourceRoot apply --check -- $patchPath
Assert-LastExit 'git apply --check'
& git -C $sourceRoot apply -- $patchPath
Assert-LastExit 'git apply'
& git -C $sourceRoot diff --check
Assert-LastExit 'git diff --check after patch'

$handyBunExe = (Get-Command bun -ErrorAction Stop).Source
$handyBunDirectory = Split-Path -Parent $handyBunExe
$handyCargoDirectory = Split-Path -Parent (Get-Command cargo -ErrorAction Stop).Source

Push-Location $sourceRoot
try {
  & $handyBunExe install --frozen-lockfile
  Assert-LastExit 'bun install --frozen-lockfile'
  & $handyBunExe run lint
  Assert-LastExit 'bun run lint'
  & $handyBunExe run build
  Assert-LastExit 'bun run build'

  $handyUserProfile = $env:USERPROFILE
  $handyAppData = $env:APPDATA
  $handyLocalAppData = $env:LOCALAPPDATA
  $handyTemp = $env:TEMP
  $handyTmp = $env:TMP
  $handyVulkanSdk = $env:VULKAN_SDK
  if ([string]::IsNullOrWhiteSpace($handyVulkanSdk) -or
      -not (Test-Path -LiteralPath (Join-Path $handyVulkanSdk 'Lib\cmake\SPIRV-HeadersConfig.cmake') -PathType Leaf)) {
    throw 'VULKAN_SDK does not point to a complete Vulkan SDK with SPIRV-HeadersConfig.cmake.'
  }

  $vswhere = 'C:\Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe'
  $vsInstallPath = @(& $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath)
  Assert-LastExit 'vswhere'
  if ($vsInstallPath.Count -ne 1 -or [string]::IsNullOrWhiteSpace([string]$vsInstallPath[0])) {
    throw 'A unique Visual Studio installation with the x64 C++ toolchain was not found.'
  }
  $vsInstallPath = [string]$vsInstallPath[0]
  $devShell = Join-Path $vsInstallPath 'Common7\Tools\Launch-VsDevShell.ps1'
  $cmakeDirectory = Join-Path $vsInstallPath 'Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin'
  $ninjaDirectory = Join-Path $vsInstallPath 'Common7\IDE\CommonExtensions\Microsoft\CMake\Ninja'
  foreach ($required in @($devShell, (Join-Path $cmakeDirectory 'cmake.exe'), (Join-Path $ninjaDirectory 'ninja.exe'))) {
    if (-not (Test-Path -LiteralPath $required -PathType Leaf)) {
      throw "Visual Studio build prerequisite is missing: $required"
    }
  }

  & $devShell -VsInstallationPath $vsInstallPath -Arch amd64 -HostArch amd64 -SkipAutomaticLocation
  $env:USERPROFILE = $handyUserProfile
  $env:APPDATA = $handyAppData
  $env:LOCALAPPDATA = $handyLocalAppData
  $env:TEMP = $handyTemp
  $env:TMP = $handyTmp
  $env:RUSTUP_HOME = Join-Path $handyUserProfile '.rustup'
  $env:CARGO_HOME = Join-Path $handyUserProfile '.cargo'
  $env:CMAKE_PREFIX_PATH = Join-Path $handyVulkanSdk 'Lib\cmake'
  if (-not [string]::IsNullOrWhiteSpace($CargoTargetDirectory)) {
    $cargoTargetFull = if ([System.IO.Path]::IsPathRooted($CargoTargetDirectory)) {
      [System.IO.Path]::GetFullPath($CargoTargetDirectory)
    } else {
      [System.IO.Path]::GetFullPath((Join-Path $bridgeRoot $CargoTargetDirectory))
    }
    [System.IO.Directory]::CreateDirectory($cargoTargetFull) | Out-Null
    $env:CARGO_TARGET_DIR = $cargoTargetFull
  }
  $env:Path = "$cmakeDirectory;$ninjaDirectory;$(Join-Path $handyVulkanSdk 'Bin');$handyBunDirectory;$handyCargoDirectory;$($env:Path)"

  $cargoManifest = Join-Path $sourceRoot 'src-tauri\Cargo.toml'
  & cargo test --manifest-path $cargoManifest --locked --all-targets
  Assert-LastExit 'cargo test --locked --all-targets'
  & $handyBunExe run tauri build --no-bundle
  Assert-LastExit 'bun run tauri build --no-bundle'

  $metadata = (& cargo metadata --manifest-path $cargoManifest --locked --no-deps --format-version 1 | ConvertFrom-Json)
  Assert-LastExit 'cargo metadata'
  $builtExe = Join-Path ([string]$metadata.target_directory) 'release\handy.exe'
  if (-not (Test-Path -LiteralPath $builtExe -PathType Leaf)) {
    throw "Patched Handy release executable was not created: $builtExe"
  }

  $outputFull = if ([System.IO.Path]::IsPathRooted($OutputPath)) {
    [System.IO.Path]::GetFullPath($OutputPath)
  } else {
    [System.IO.Path]::GetFullPath((Join-Path $bridgeRoot $OutputPath))
  }
  [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($outputFull)) | Out-Null
  Copy-Item -LiteralPath $builtExe -Destination $outputFull -Force
  $item = Get-Item -LiteralPath $outputFull
  $version = [Diagnostics.FileVersionInfo]::GetVersionInfo($outputFull)
  $signature = Get-AuthenticodeSignature -LiteralPath $outputFull

  [ordered]@{
    status = 'PASS'
    source_commit = $expectedCommit
    source_tree = $expectedTree
    patch_sha256 = $patchSha256
    output_path = $outputFull
    size_bytes = $item.Length
    sha256 = (Get-FileHash -LiteralPath $outputFull -Algorithm SHA256).Hash.ToLowerInvariant()
    file_version = $version.FileVersion
    product_version = $version.ProductVersion
    signature_status = $signature.Status.ToString()
  } | ConvertTo-Json -Depth 4
}
finally {
  Pop-Location
}
