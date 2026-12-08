param(
  [string]$SettingsPath,
  [string]$Hotkey = "Alt+Space",
  [switch]$NoHotkey,
  [string]$ApprovedOriginalSha256,
  [string]$ApprovedCandidateSha256,
  [switch]$ConfirmApply,
  [switch]$Restore,
  [switch]$ConfirmRestore,
  [string]$BridgeDataDir
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "handy-cli-common.ps1")

function Resolve-HandyConfigHost {
  $name = "HandyLocalChromeTranslatorBridge.exe"
  $candidates = @(
    (Join-Path $PSScriptRoot $name),
    (Join-Path $PSScriptRoot "..\dist\publish\app\$name"),
    (Join-Path $PSScriptRoot "..\src\native\Bridge.App\bin\Release\net8.0-windows\$name"),
    (Join-Path $PSScriptRoot "..\src\native\Bridge.App\bin\Debug\net8.0-windows\$name")
  )
  foreach ($candidate in $candidates) {
    if (Test-Path -LiteralPath $candidate -PathType Leaf) {
      return (Resolve-Path -LiteralPath $candidate).Path
    }
  }
  throw "Handy recovery host not found. Build the project or run this script from an extracted package."
}

$hostExePath = Resolve-HandyConfigHost
if ($Restore) {
  if (-not $ConfirmRestore) {
    throw "Restore requires the explicit -ConfirmRestore switch. Handy must be closed."
  }
  $restoreArguments = @("handy-config", "restore", "--confirm-restore")
  if (-not [string]::IsNullOrWhiteSpace($BridgeDataDir)) {
    $restoreArguments += @("--bridge-data-dir", $BridgeDataDir)
  }
  $exitCode = Invoke-HandyConfigHost -Executable $hostExePath -Arguments $restoreArguments
  exit $exitCode
}

if (-not $ConfirmApply) {
  throw "Apply requires the explicit -ConfirmApply switch. Run configure-handy-dry-run.ps1 first."
}
if ($ApprovedOriginalSha256 -notmatch '^[0-9A-Fa-f]{64}$' -or
    $ApprovedCandidateSha256 -notmatch '^[0-9A-Fa-f]{64}$') {
  throw "Apply requires both exact SHA-256 values from the approved dry-run."
}

$arguments = @(
  "handy-config",
  "apply",
  "--approved-original-sha256", $ApprovedOriginalSha256,
  "--approved-candidate-sha256", $ApprovedCandidateSha256,
  "--confirm-apply"
)
if (-not [string]::IsNullOrWhiteSpace($BridgeDataDir)) {
  $arguments += @("--bridge-data-dir", $BridgeDataDir)
}
if (-not [string]::IsNullOrWhiteSpace($SettingsPath)) {
  $arguments += @("--settings", $SettingsPath)
}
if ($NoHotkey) {
  $arguments += "--no-hotkey"
} else {
  $arguments += @("--hotkey", $Hotkey)
}

$exitCode = Invoke-HandyConfigHost -Executable $hostExePath -Arguments $arguments
exit $exitCode
