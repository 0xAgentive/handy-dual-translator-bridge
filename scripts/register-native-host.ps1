[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = "Medium")]
param(
  [string]$ManifestPath = (Join-Path $PSScriptRoot "com.handy_local_chrome_translator.bridge.json"),

  [ValidateSet("Chrome", "Edge", "Both")]
  [string]$Browser = "Edge"
)

$ErrorActionPreference = "Stop"
$hostName = "com.handy_local_chrome_translator.bridge"
$origin = "chrome-extension://onmgjhfgdnlociaogdkfmgmcmfnbjgeh/"
$manifestFull = [System.IO.Path]::GetFullPath($ManifestPath)
if (-not (Test-Path -LiteralPath $manifestFull -PathType Leaf)) {
  throw "Native Messaging manifest does not exist: $manifestFull"
}
if ((Get-Item -LiteralPath $manifestFull).Attributes -band [System.IO.FileAttributes]::ReparsePoint) {
  throw "Native Messaging manifest must not be a reparse point."
}

$manifestDirectory = [System.IO.Path]::GetDirectoryName($manifestFull)
$appPath = Join-Path $manifestDirectory "HandyLocalChromeTranslatorBridge.exe"
if (-not (Test-Path -LiteralPath $appPath -PathType Leaf)) {
  throw "Bridge executable is not next to the manifest: $appPath"
}

$manifest = Get-Content -LiteralPath $manifestFull -Raw -Encoding UTF8 | ConvertFrom-Json
if ($manifest.name -cne $hostName -or $manifest.type -cne "stdio") {
  throw "Native Messaging manifest identity/type is invalid."
}
$origins = @($manifest.allowed_origins)
if ($origins.Count -ne 1 -or $origins[0] -cne $origin) {
  throw "Native Messaging manifest has an unexpected allowed_origins set."
}
$manifest.path = [System.IO.Path]::GetFullPath($appPath)

$targets = @()
if ($Browser -eq "Chrome" -or $Browser -eq "Both") {
  $targets += "Software\Google\Chrome\NativeMessagingHosts\$hostName"
}
if ($Browser -eq "Edge" -or $Browser -eq "Both") {
  $targets += "Software\Microsoft\Edge\NativeMessagingHosts\$hostName"
}

$snapshots = @{}
foreach ($target in $targets) {
  $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($target)
  try {
    $snapshots[$target] = [ordered]@{
      existed = $null -ne $key
      default_existed = $null -ne $key -and @($key.GetValueNames()) -contains ""
      value = if ($null -ne $key) { $key.GetValue("") } else { $null }
      kind = if ($null -ne $key -and @($key.GetValueNames()) -contains "") { $key.GetValueKind("") } else { [Microsoft.Win32.RegistryValueKind]::String }
    }
  }
  finally {
    if ($null -ne $key) { $key.Dispose() }
  }
}

if (-not $PSCmdlet.ShouldProcess("HKCU NativeMessagingHosts for $Browser", "Register $hostName")) {
  return
}

$json = $manifest | ConvertTo-Json -Depth 5
$tempManifest = Join-Path $manifestDirectory (".$hostName." + [Guid]::NewGuid().ToString("N") + ".tmp")
$backupManifest = Join-Path $manifestDirectory (".$hostName." + [Guid]::NewGuid().ToString("N") + ".bak")
try {
  [System.IO.File]::WriteAllText($tempManifest, $json + [Environment]::NewLine, [System.Text.UTF8Encoding]::new($false))
  [System.IO.File]::Replace($tempManifest, $manifestFull, $backupManifest, $true)

  foreach ($target in $targets) {
    $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($target)
    try {
      if ($null -eq $key) { throw "Unable to create HKCU\$target" }
      $key.SetValue("", $manifestFull, [Microsoft.Win32.RegistryValueKind]::String)
    }
    finally {
      if ($null -ne $key) { $key.Dispose() }
    }
  }
}
catch {
  foreach ($target in $targets) {
    $snapshot = $snapshots[$target]
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($target, $true)
    try {
      if ($null -ne $key) {
        if ($snapshot.default_existed) {
          $key.SetValue("", $snapshot.value, $snapshot.kind)
        } else {
          $key.DeleteValue("", $false)
        }
      }
    }
    finally {
      if ($null -ne $key) { $key.Dispose() }
    }
  }
  if (Test-Path -LiteralPath $backupManifest -PathType Leaf) {
    [System.IO.File]::Replace($backupManifest, $manifestFull, $null, $true)
  }
  throw
}
finally {
  foreach ($temporary in @($tempManifest, $backupManifest)) {
    if (Test-Path -LiteralPath $temporary -PathType Leaf) {
      Remove-Item -LiteralPath $temporary -Force
    }
  }
}

"Registered $hostName for $Browser at $manifestFull"
