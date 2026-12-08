[CmdletBinding()]
param(
  [Parameter(Mandatory = $true)][string]$OriginalHandyPath,
  [Parameter(Mandatory = $true)][string]$OriginalSettingsPath,
  [Parameter(Mandatory = $true)][string]$CurrentHandyPath,
  [Parameter(Mandatory = $true)][string]$CurrentSettingsPath,
  [string]$BridgeDataDirectory = (Join-Path $env:APPDATA 'HandyDualTranslatorBridge'),
  [string]$ExtensionTreePath
)

$ErrorActionPreference = 'Stop'
$destination = [System.IO.Path]::GetFullPath((Join-Path $BridgeDataDirectory 'acceptance\protected'))
$bridgeRoot = [System.IO.Path]::GetFullPath($BridgeDataDirectory).TrimEnd('\', '/')
if (-not $destination.StartsWith($bridgeRoot + [System.IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
  throw 'Protected backup destination escaped the bridge data directory.'
}
$manifestPath = Join-Path $destination 'owner-closeout-backup.json'
if (Test-Path -LiteralPath $destination) {
  $destinationItem = Get-Item -LiteralPath $destination -Force
  if ($destinationItem.Attributes -band [System.IO.FileAttributes]::ReparsePoint) {
    throw 'Protected backup destination cannot be a reparse point.'
  }
  if (Test-Path -LiteralPath $manifestPath -PathType Leaf) {
    throw "Protected backup is already finalized: $manifestPath"
  }
  Remove-Item -LiteralPath $destination -Recurse -Force
}

function Get-Sha256([string]$Path) {
  if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
    throw "Backup source is missing: $Path"
  }
  (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Copy-Verified([string]$Source, [string]$LeafName) {
  $sourceFull = [System.IO.Path]::GetFullPath($Source)
  if ((Get-Item -LiteralPath $sourceFull -Force).Attributes -band [System.IO.FileAttributes]::ReparsePoint) {
    throw "Backup source cannot be a reparse point: $sourceFull"
  }
  $target = Join-Path $destination $LeafName
  Copy-Item -LiteralPath $sourceFull -Destination $target -Force
  if ((Get-Sha256 $sourceFull) -cne (Get-Sha256 $target)) {
    throw "Protected backup verification failed: $LeafName"
  }
  $target
}

[System.IO.Directory]::CreateDirectory($destination) | Out-Null
$sid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
& icacls.exe $destination '/inheritance:r' '/grant:r' "*${sid}:(OI)(CI)F" 'SYSTEM:(OI)(CI)F' | Out-Null
if ($LASTEXITCODE -ne 0) {
  throw 'Unable to restrict the protected backup directory ACL.'
}

$originalHandy = Copy-Verified $OriginalHandyPath 'handy-original.exe'
$originalSettings = Copy-Verified $OriginalSettingsPath 'settings-original.json'
$currentHandy = Copy-Verified $CurrentHandyPath 'handy-current-before-rc.exe'
$currentSettings = Copy-Verified $CurrentSettingsPath 'settings-current-before-rc.json'

$configPath = Join-Path $BridgeDataDirectory 'config.json'
$secretPath = Join-Path $BridgeDataDirectory 'secret.dpapi'
$configBackup = if (Test-Path -LiteralPath $configPath -PathType Leaf) { Copy-Verified $configPath 'bridge-config-before-rc.json' } else { $null }
$secretBackup = if (Test-Path -LiteralPath $secretPath -PathType Leaf) { Copy-Verified $secretPath 'bridge-secret-before-rc.dpapi' } else { $null }

$extensionBackup = $null
if (-not [string]::IsNullOrWhiteSpace($ExtensionTreePath) -and (Test-Path -LiteralPath $ExtensionTreePath -PathType Container)) {
  $extensionBackup = Join-Path $destination 'extension-before-rc'
  if (Test-Path -LiteralPath $extensionBackup) {
    throw "Protected extension backup already exists: $extensionBackup"
  }
  Copy-Item -LiteralPath ([System.IO.Path]::GetFullPath($ExtensionTreePath)) -Destination $extensionBackup -Recurse
}

$settings = Get-Content -LiteralPath $CurrentSettingsPath -Raw -Encoding UTF8 | ConvertFrom-Json
$rootSettings = if ($null -ne $settings.settings) { $settings.settings } else { $settings }
$nativeEdgeKey = Get-Item -LiteralPath 'Registry::HKEY_CURRENT_USER\Software\Microsoft\Edge\NativeMessagingHosts\com.handy_local_chrome_translator.bridge' -ErrorAction SilentlyContinue
$nativeChromeKey = Get-Item -LiteralPath 'Registry::HKEY_CURRENT_USER\Software\Google\Chrome\NativeMessagingHosts\com.handy_local_chrome_translator.bridge' -ErrorAction SilentlyContinue
$nativeEdge = if ($null -ne $nativeEdgeKey) { $nativeEdgeKey.GetValue('', $null, 'DoNotExpandEnvironmentNames') } else { $null }
$nativeChrome = if ($null -ne $nativeChromeKey) { $nativeChromeKey.GetValue('', $null, 'DoNotExpandEnvironmentNames') } else { $null }
$startupKey = Get-Item -LiteralPath 'Registry::HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run' -ErrorAction SilentlyContinue
$startup = if ($null -ne $startupKey) { $startupKey.GetValue('HandyDualTranslatorBridge', $null, 'DoNotExpandEnvironmentNames') } else { $null }
$manifest = [ordered]@{
  schema_version = '1.0'
  captured_at_utc = (Get-Date).ToUniversalTime().ToString('o')
  current_user_sid = $sid
  original_handy_sha256 = Get-Sha256 $originalHandy
  original_handy_signature = (Get-AuthenticodeSignature -LiteralPath $originalHandy).Status.ToString()
  original_settings_sha256 = Get-Sha256 $originalSettings
  current_handy_sha256 = Get-Sha256 $currentHandy
  current_settings_sha256 = Get-Sha256 $currentSettings
  ordinary_binding = [string]$rootSettings.bindings.transcribe.current_binding
  translated_binding = [string]$rootSettings.bindings.transcribe_with_post_process.current_binding
  paste_method = [string]$rootSettings.paste_method
  selected_model_present = -not [string]::IsNullOrWhiteSpace([string]$rootSettings.selected_model)
  selected_microphone_present = -not [string]::IsNullOrWhiteSpace([string]$rootSettings.selected_microphone)
  bridge_config_sha256 = if ($null -ne $configBackup) { Get-Sha256 $configBackup } else { $null }
  bridge_secret_blob_sha256 = if ($null -ne $secretBackup) { Get-Sha256 $secretBackup } else { $null }
  native_host_edge_present = -not [string]::IsNullOrWhiteSpace([string]$nativeEdge)
  native_host_chrome_present = -not [string]::IsNullOrWhiteSpace([string]$nativeChrome)
  startup_present = -not [string]::IsNullOrWhiteSpace([string]$startup)
  extension_tree_present = $null -ne $extensionBackup
}
[System.IO.File]::WriteAllText(
  $manifestPath,
  ($manifest | ConvertTo-Json -Depth 6) + [Environment]::NewLine,
  [System.Text.UTF8Encoding]::new($false))
& icacls.exe $destination '/inheritance:r' '/grant:r' "*${sid}:(OI)(CI)F" 'SYSTEM:(OI)(CI)F' | Out-Null
if ($LASTEXITCODE -ne 0) {
  throw 'Unable to re-apply the protected backup ACL.'
}

[ordered]@{
  status = 'PASS'
  protected_directory = $destination
  manifest_sha256 = Get-Sha256 $manifestPath
  original_handy_sha256 = $manifest.original_handy_sha256
  original_settings_sha256 = $manifest.original_settings_sha256
  current_handy_sha256 = $manifest.current_handy_sha256
  current_settings_sha256 = $manifest.current_settings_sha256
  ordinary_binding = $manifest.ordinary_binding
  translated_binding = $manifest.translated_binding
  startup_present = $manifest.startup_present
} | ConvertTo-Json -Depth 5
