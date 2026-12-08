param(
  [Parameter(Mandatory = $true)]
  [string]$Version,

  [Parameter(Mandatory = $true)]
  [string]$OutputPath
)

$ErrorActionPreference = "Stop"
$root = [System.IO.Path]::GetFullPath((Resolve-Path "$PSScriptRoot\..").Path)
$expectedVersion = "0.5.0-rc.2"
if ($Version -cne $expectedVersion) {
  throw "Installer version must be exactly $expectedVersion; received $Version."
}

$publishRoot = Join-Path $root "dist\publish"
$appRoot = Join-Path $publishRoot "app"
$extensionRoot = Join-Path $publishRoot "extension"
$nativeManifest = Join-Path $publishRoot "com.handy_local_chrome_translator.bridge.json"
foreach ($required in @($appRoot, $extensionRoot, $nativeManifest)) {
  if (-not (Test-Path -LiteralPath $required)) {
    throw "Production publish is incomplete: $required"
  }
}

$requestedOutputFull = if ([System.IO.Path]::IsPathRooted($OutputPath)) {
  [System.IO.Path]::GetFullPath($OutputPath)
} else {
  [System.IO.Path]::GetFullPath((Join-Path $root $OutputPath))
}
$requestedOutputDirectory = [System.IO.Path]::GetDirectoryName($requestedOutputFull)
[System.IO.Directory]::CreateDirectory($requestedOutputDirectory) | Out-Null

$sdkLine = @(dotnet --list-sdks | Where-Object { $_ -match '^\s*\d+\.\d+\.\d+\s+\[' } | Select-Object -Last 1)
if ($sdkLine.Count -ne 1 -or $sdkLine[0] -notmatch '^\s*(?<version>\d+\.\d+\.\d+)\s+\[(?<root>.+)\]\s*$') {
  throw "Unable to locate the .NET SDK Roslyn compiler."
}
$compiler = Join-Path (Join-Path $Matches.root $Matches.version) "Roslyn\bincore\csc.dll"
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
  throw "Roslyn compiler was not found: $compiler"
}

$framework = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$referenceNames = @(
  "mscorlib.dll",
  "System.dll",
  "System.Core.dll",
  "System.Drawing.dll",
  "System.Windows.Forms.dll",
  "System.IO.Compression.dll",
  "System.IO.Compression.FileSystem.dll"
)
$references = @($referenceNames | ForEach-Object {
  $reference = Join-Path $framework $_
  if (-not (Test-Path -LiteralPath $reference -PathType Leaf)) {
    throw "Required .NET Framework reference is missing: $reference"
  }
  "/reference:$reference"
})

$source = Join-Path $root "installer\FrameworkSetup\Program.cs"
$icon = Join-Path $root "src\native\Bridge.App\Assets\app-icon.ico"
if (-not (Test-Path -LiteralPath $icon -PathType Leaf)) {
  throw "Application icon was not found: $icon"
}
$zipScript = Join-Path $root "scripts\New-DeterministicZip.ps1"
$tempRoot = [System.IO.Path]::GetFullPath([System.IO.Path]::GetTempPath()).TrimEnd('\') + '\'
$work = Join-Path $tempRoot ("HandyDualTranslatorInstaller-" + [Guid]::NewGuid().ToString("N"))
$payloadStage = Join-Path $work "payload-stage"
$payloadZip = Join-Path $work "payload.zip"
$compilerOutput = Join-Path $work "compiler-output"

function Invoke-FrameworkCompiler {
  param(
    [Parameter(Mandatory = $true)][string]$Output,
    [string]$Define,
    [string]$Resource
  )

  $arguments = @(
    "exec",
    $compiler,
    "/nologo",
    "/noconfig",
    "/nostdlib+",
    "/langversion:latest",
    "/target:winexe",
    "/platform:x64",
    "/deterministic+",
    "/optimize+",
    "/debug-",
    "/utf8output",
    "/win32icon:$icon",
    "/highentropyva+",
    "/pathmap:$root=/_/src"
  ) + $references
  if (-not [string]::IsNullOrWhiteSpace($Define)) {
    $arguments += "/define:$Define"
  }
  if (-not [string]::IsNullOrWhiteSpace($Resource)) {
    $arguments += "/resource:$Resource,payload.zip"
  }
  $arguments += "/out:$Output"
  $arguments += $source

  & dotnet @arguments
  if ($LASTEXITCODE -ne 0) {
    throw "Framework installer compilation failed with exit code $LASTEXITCODE."
  }
}

New-Item -ItemType Directory -Path $payloadStage, $compilerOutput | Out-Null
try {
  foreach ($item in Get-ChildItem -LiteralPath $appRoot -Force) {
    Copy-Item -LiteralPath $item.FullName -Destination $payloadStage -Recurse -Force
  }
  Copy-Item -LiteralPath $extensionRoot -Destination (Join-Path $payloadStage "extension") -Recurse -Force
  Copy-Item -LiteralPath $nativeManifest -Destination (Join-Path $payloadStage ([System.IO.Path]::GetFileName($nativeManifest))) -Force

  $uninstaller = Join-Path $payloadStage "HandyDualTranslatorBridge.Uninstall.exe"
  Invoke-FrameworkCompiler -Output $uninstaller -Define "UNINSTALL_ONLY"
  powershell -NoProfile -ExecutionPolicy Bypass -File $zipScript -SourceDirectory $payloadStage -OutputPath $payloadZip | Out-Null
  if ($LASTEXITCODE -ne 0) {
    throw "Deterministic payload ZIP failed with exit code $LASTEXITCODE."
  }

  $setupOutput = Join-Path $compilerOutput "Handy-Dual-Translator-Bridge-Setup.exe"
  Invoke-FrameworkCompiler -Output $setupOutput -Resource $payloadZip
  if (-not (Test-Path -LiteralPath $setupOutput -PathType Leaf)) {
    throw "Installer output was not created: $setupOutput"
  }
  Copy-Item -LiteralPath $setupOutput -Destination $requestedOutputFull -Force
  Get-Item -LiteralPath $requestedOutputFull | Select-Object FullName,Length
}
finally {
  $resolvedWork = [System.IO.Path]::GetFullPath($work)
  $workLeaf = [System.IO.Path]::GetFileName($resolvedWork)
  if ($resolvedWork.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase) -and
      $workLeaf.StartsWith("HandyDualTranslatorInstaller-", [StringComparison]::Ordinal)) {
    if (Test-Path -LiteralPath $resolvedWork) {
      Remove-Item -LiteralPath $resolvedWork -Recurse -Force
    }
  } else {
    throw "Refusing unsafe installer cleanup target: $resolvedWork"
  }
}
