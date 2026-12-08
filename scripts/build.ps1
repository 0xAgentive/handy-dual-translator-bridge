param(
  [string]$Configuration = "Release",
  [string]$Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"
$root = Resolve-Path "$PSScriptRoot\.."
$publishRoot = Join-Path $root "dist\publish"
$appOut = Join-Path $publishRoot "app"
$extensionOut = Join-Path $publishRoot "extension"
$symbolsOut = Join-Path $publishRoot "symbols"
$acceptanceOut = Join-Path $publishRoot "acceptance"
$authorityOut = Join-Path $publishRoot "release-authority"

Push-Location $root
try {
  if (Test-Path -LiteralPath $publishRoot) {
    $resolvedPublish = [System.IO.Path]::GetFullPath($publishRoot)
    $resolvedDist = [System.IO.Path]::GetFullPath((Join-Path $root "dist"))
    if (-not $resolvedPublish.StartsWith($resolvedDist + [System.IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
      throw "Refusing to clean publish directory outside dist."
    }
    Remove-Item -LiteralPath $resolvedPublish -Recurse -Force
  }
  New-Item -ItemType Directory -Force -Path $appOut,$extensionOut,$symbolsOut,$acceptanceOut,$authorityOut | Out-Null

  dotnet restore ".\src\native\Bridge.App\Bridge.App.csproj" -r $Runtime --locked-mode
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  dotnet restore ".\src\native\Bridge.InsertionProbe\Bridge.InsertionProbe.csproj" -r $Runtime --locked-mode
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  dotnet restore ".\src\native\Bridge.ReleaseAuthority\Bridge.ReleaseAuthority.csproj" -r $Runtime --locked-mode
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

  dotnet publish ".\src\native\Bridge.App\Bridge.App.csproj" `
    -c $Configuration -r $Runtime --self-contained true --no-restore `
    -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishReadyToRun=false -o $appOut
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

  dotnet publish ".\src\native\Bridge.InsertionProbe\Bridge.InsertionProbe.csproj" `
    -c $Configuration -r $Runtime --self-contained true --no-restore `
    -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishReadyToRun=false -o $acceptanceOut
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

  dotnet publish ".\src\native\Bridge.ReleaseAuthority\Bridge.ReleaseAuthority.csproj" `
    -c $Configuration -r $Runtime --self-contained true --no-restore `
    -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishReadyToRun=false -o $authorityOut
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

  $acceptanceToolsOut = Join-Path $appOut "tools\acceptance"
  New-Item -ItemType Directory -Force -Path $acceptanceToolsOut | Out-Null
  foreach ($item in Get-ChildItem -LiteralPath $acceptanceOut -Force) {
    if ($item.Extension -ieq ".pdb") {
      Move-Item -LiteralPath $item.FullName -Destination (Join-Path $symbolsOut $item.Name) -Force
    } else {
      Move-Item -LiteralPath $item.FullName -Destination (Join-Path $acceptanceToolsOut $item.Name) -Force
    }
  }
  foreach ($item in Get-ChildItem -LiteralPath $authorityOut -Force) {
    if ($item.Extension -ieq ".pdb") {
      Move-Item -LiteralPath $item.FullName -Destination (Join-Path $symbolsOut $item.Name) -Force
    } else {
      Move-Item -LiteralPath $item.FullName -Destination (Join-Path $acceptanceToolsOut $item.Name) -Force
    }
  }

  # Microsoft.Playwright marks its driver as publish content, but single-file
  # publishing otherwise bundles several required files where Driver cannot
  # resolve them at runtime. Keep the complete pinned driver tree external.
  $playwrightSource = Join-Path $root "src\native\Bridge.App\bin\$Configuration\net8.0-windows\$Runtime\.playwright"
  $playwrightDestination = Join-Path $appOut ".playwright"
  $playwrightNodeDestination = Join-Path $playwrightDestination "node\win32_x64\node.exe"
  if (-not (Test-Path -LiteralPath (Join-Path $playwrightSource "node\win32_x64\node.exe") -PathType Leaf) -or
      -not (Test-Path -LiteralPath (Join-Path $playwrightSource "package\lib\coreBundle.js") -PathType Leaf)) {
    throw "Playwright driver output is incomplete: $playwrightSource"
  }
  New-Item -ItemType Directory -Force -Path $playwrightDestination | Out-Null
  foreach ($item in Get-ChildItem -LiteralPath $playwrightSource -Force) {
    Copy-Item -LiteralPath $item.FullName -Destination $playwrightDestination -Recurse -Force
  }

  $requiredExecutables = @(
    (Join-Path $appOut "HandyLocalChromeTranslatorBridge.exe"),
    (Join-Path $appOut "tools\acceptance\HandyDualTranslatorInsertionProbe.exe"),
    (Join-Path $appOut "tools\acceptance\HandyDualTranslatorReleaseAuthority.exe"),
    $playwrightNodeDestination
  )
  foreach ($required in $requiredExecutables) {
    if (-not (Test-Path -LiteralPath $required -PathType Leaf)) {
      throw "Publish output is incomplete: $required"
    }
  }

  foreach ($pdb in @(Get-ChildItem -LiteralPath $appOut -Filter *.pdb -File -Recurse)) {
    $relative = $pdb.FullName.Substring($appOut.Length).TrimStart('\', '/')
    $destination = Join-Path $symbolsOut $relative
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null
    Move-Item -LiteralPath $pdb.FullName -Destination $destination -Force
  }

  Copy-Item -Path ".\src\extension\*" -Destination $extensionOut -Recurse -Force
  Copy-Item -LiteralPath `
    ".\README_RU.md", ".\RELEASE_STATUS_RU.md", ".\INSTALL_RU.md", ".\USER_GUIDE_RU.md", ".\HANDY_INTEGRATION_RU.md", `
    ".\HANDY_PATCH_RU.md", ".\HOTKEY_SETUP_RU.md", ".\TROUBLESHOOTING_RU.md", `
    ".\PROVIDER_COMPARISON_RU.md", ".\PRIVACY_RU.md", ".\SECURITY.md", ".\ARCHITECTURE.md", `
    ".\WEB_AUTOMATION_RISK_RU.md", ".\EXTENSION_PERMISSION_JUSTIFICATION.md", ".\ROLLBACK_RU.md", `
    ".\TEST_REPORT.md", ".\RELEASE_NOTES_RU.md", ".\BUILD.md", ".\THIRD_PARTY_NOTICES.md", `
    ".\SBOM.cdx.json" `
    -Destination $appOut -ErrorAction SilentlyContinue
  Copy-Item -LiteralPath `
    ".\scripts\register-native-host.ps1", ".\scripts\handy-cli-common.ps1", `
    ".\scripts\configure-handy-dry-run.ps1", ".\scripts\configure-handy.ps1" `
    -Destination $appOut -Force
  Copy-Item -LiteralPath ".\LICENSES" -Destination $appOut -Recurse -Force
  Copy-Item -LiteralPath ".\schemas" -Destination $appOut -Recurse -Force

  $manifest = [ordered]@{
    name = "com.handy_local_chrome_translator.bridge"
    description = "Handy Dual Translator Bridge native messaging host"
    path = "__INSTALL_DIR__\HandyLocalChromeTranslatorBridge.exe"
    type = "stdio"
    allowed_origins = @("chrome-extension://onmgjhfgdnlociaogdkfmgmcmfnbjgeh/")
  } | ConvertTo-Json -Depth 5
  $manifestPath = Join-Path $publishRoot "com.handy_local_chrome_translator.bridge.json"
  [System.IO.File]::WriteAllText($manifestPath, $manifest + [Environment]::NewLine, [System.Text.UTF8Encoding]::new($false))

  if (@(Get-ChildItem -LiteralPath $appOut -Filter *.pdb -File -Recurse).Count -ne 0) {
    throw "PDB files leaked into the portable application payload."
  }
}
finally {
  Pop-Location
}
