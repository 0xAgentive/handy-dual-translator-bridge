param(
  [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$root = Resolve-Path "$PSScriptRoot\.."
Push-Location $root
try {
  dotnet run --project ".\tests\native\Bridge.Tests\Bridge.Tests.csproj" -c $Configuration
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  npm run test:extension
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  node ".\tests\e2e\validate-evidence.mjs" --self-test
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  powershell -NoProfile -ExecutionPolicy Bypass -File ".\tests\security\scan-source.ps1"
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
  powershell -NoProfile -ExecutionPolicy Bypass -File ".\tests\security\scan-secrets.ps1"
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
finally {
  Pop-Location
}
