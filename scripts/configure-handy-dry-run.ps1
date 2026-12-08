param(
  [string]$SettingsPath,
  [string]$Hotkey = "Alt+Space",
  [switch]$NoHotkey,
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
$arguments = @("handy-config", "analyze")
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
