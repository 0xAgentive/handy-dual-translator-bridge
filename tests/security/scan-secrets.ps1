param(
  [string]$Root = (Resolve-Path "$PSScriptRoot\..\..").Path
)

$ErrorActionPreference = "Stop"
$rootPath = [System.IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
if (-not (Test-Path -LiteralPath $rootPath -PathType Container)) {
  throw "Secret-scan root does not exist: $rootPath"
}

$textExtensions = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($extension in @(
  ".cs", ".csproj", ".props", ".json", ".jsonl", ".js", ".mjs", ".ps1", ".md", ".txt",
  ".html", ".css", ".xml", ".yml", ".yaml", ".csv", ".tsv", ".toml", ".lock", ".sha256"
)) {
  [void]$textExtensions.Add($extension)
}

$rules = @(
  @{ Id = "private_key"; Pattern = '-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----' },
  @{ Id = "openai_key"; Pattern = '(?<![A-Za-z0-9])sk-[A-Za-z0-9_-]{20,}' },
  @{ Id = "google_api_key"; Pattern = '(?<![A-Za-z0-9])AIza[0-9A-Za-z_-]{35}(?![0-9A-Za-z_-])' },
  @{ Id = "aws_access_key"; Pattern = '(?<![A-Z0-9])AKIA[0-9A-Z]{16}(?![A-Z0-9])' },
  @{ Id = "github_token"; Pattern = '(?<![A-Za-z0-9])gh[pousr]_[A-Za-z0-9]{30,}' },
  @{ Id = "slack_token"; Pattern = '(?<![A-Za-z0-9])xox[baprs]-[A-Za-z0-9-]{20,}' },
  @{ Id = "stripe_live_key"; Pattern = '(?<![A-Za-z0-9])sk_live_[A-Za-z0-9]{20,}' }
)

$excludedDirectories = [Collections.Generic.HashSet[string]]::new(
  [string[]]@(".git", ".vs", "node_modules", "bin", "obj", "dist", "coverage", ".cache"),
  [StringComparer]::OrdinalIgnoreCase)
$files = @(Get-ChildItem -LiteralPath $rootPath -Recurse -File -Force | Where-Object {
  $relative = $_.FullName.Substring($rootPath.Length).TrimStart('\', '/')
  $segments = $relative -split '[\\/]'
  -not ($segments | Where-Object { $excludedDirectories.Contains($_) }) -and
  $_.Name -cne "scan-secrets.ps1" -and
  $textExtensions.Contains($_.Extension)
})

$violations = @()
foreach ($file in $files) {
  $text = Get-Content -LiteralPath $file.FullName -Raw -Encoding UTF8 -ErrorAction Stop
  foreach ($rule in $rules) {
    $match = [regex]::Match($text, $rule.Pattern, [Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if ($match.Success) {
      $line = 1 + ([regex]::Matches($text.Substring(0, $match.Index), "`n").Count)
      $violations += [pscustomobject]@{
        path = $file.FullName.Substring($rootPath.Length).TrimStart('\', '/').Replace('\', '/')
        line = $line
        rule = $rule.Id
      }
    }
  }
}

if ($violations.Count -ne 0) {
  $violations | ForEach-Object { "{0}:{1}: [{2}] possible secret" -f $_.path, $_.line, $_.rule }
  exit 1
}

"PASS secret scan (files=$($files.Count), violations=0)"
