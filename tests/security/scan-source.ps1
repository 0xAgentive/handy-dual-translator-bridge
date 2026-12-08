param(
  [string]$Root = (Resolve-Path "$PSScriptRoot\..\..").Path,
  [switch]$SkipFixtureTests
)

$ErrorActionPreference = "Stop"

function Convert-ToRepoPath([string]$Path) {
  $full = [System.IO.Path]::GetFullPath($Path)
  $base = [System.IO.Path]::GetFullPath($Root).TrimEnd('\')
  if ($full.StartsWith($base, [System.StringComparison]::OrdinalIgnoreCase)) {
    return $full.Substring($base.Length).TrimStart('\') -replace '\\', '/'
  }
  return $full -replace '\\', '/'
}

function Get-LineNumber([string]$Text, [int]$Index) {
  if ($Index -le 0) { return 1 }
  return (($Text.Substring(0, $Index) -split "`r?`n").Count)
}

function Get-LineText([string]$Text, [int]$LineNumber) {
  $lines = $Text -split "`r?`n"
  if ($LineNumber -lt 1 -or $LineNumber -gt $lines.Count) { return "" }
  return $lines[$LineNumber - 1].Trim()
}

function Test-AllowedTranslateGoogle([string]$RelativePath, [string]$Line) {
  if ($RelativePath -like "src/native/Bridge.WebAutomation/*") { return $true }
  if ($RelativePath -like "tests/extension/*") { return $true }
  if ($RelativePath -like "tests/e2e/*") { return $true }
  if ($RelativePath -like "tests/security/allowed-google-translate-dom-provider.*") { return $true }
  if ($RelativePath -like "tests/security/allowed-isolated-edge-playwright.*") { return $true }
  return $false
}

function Test-AllowedAutomationTransport([string]$RelativePath, [string]$Line) {
  if ($RelativePath -like "src/native/Bridge.WebAutomation/*") { return $true }
  if ($RelativePath -like "tests/e2e/*") { return $true }
  if ($RelativePath -like "tests/extension/*") { return $true }
  if ($RelativePath -like "tests/security/allowed-isolated-edge-playwright.*") { return $true }
  if ($RelativePath -eq "src/native/Bridge.App/packages.lock.json") {
    return $Line -match 'Microsoft\.Playwright'
  }
  if ($RelativePath -in @("scripts/build.ps1", "scripts/package.ps1", "scripts/Test-ReleaseArtifacts.ps1")) {
    if ($Line -match '(?i)(chrome\.debugger|["'']debugger["'']|--remote-debugging-port|webSocketDebuggerUrl|Runtime\.evaluate|Input\.dispatchMouseEvent|\bCDP\b)') {
      return $false
    }
    return $Line -match '(?i)(\.playwright|Playwright)'
  }
  if ($RelativePath -eq "src/native/Bridge.Core/BridgeConfig.cs") {
    return $Line -match 'isolated_edge_playwright'
  }
  if ($RelativePath -eq "src/native/Bridge.Core/TranslationContracts.cs") {
    return $Line -match 'packaged Playwright driver'
  }
  if ($RelativePath -eq "src/native/Bridge.Core/SafeLogger.cs") {
    return $Line -match 'isolated_edge_playwright'
  }
  if ($RelativePath -eq "src/native/Bridge.Core/OpenAiCompatServer.cs") {
    return $Line -match 'edge_playwright_web_runtime'
  }
  return $false
}

function Test-AllowedDefensiveSecretPattern([string]$RelativePath, [string]$Line) {
  return $RelativePath -in @(
    "src/native/Bridge.Core/SafeLogger.cs",
    "src/native/Bridge.Core/SupportBundle.cs"
  ) -and $Line -match 'GeneratedRegex'
}

$Rules = @(
  @{
    Id = "translate_google_com_scope"
    Pattern = 'translate\.google\.com'
    Message = "translate.google.com is allowed only for the scoped DOM provider, exact extension host permission, and tests."
    Allow = { param($relativePath, $line, $text, $match) Test-AllowedTranslateGoogle $relativePath $line }
  },
  @{
    Id = "internal_google_translate_endpoint"
    Pattern = '(?i)(/translate_a\b|/_/TranslateWebserverUi\b|batchexecute|TranslateWebserverUi)'
    Message = "Internal Google Translate endpoints and copied RPCs are forbidden."
    Allow = { param($relativePath, $line, $text, $match) $false }
  },
  @{
    Id = "google_cloud_translation"
    Pattern = '(?i)(translate\.googleapis\.com|cloudtranslation|Google\.Cloud\.Translation|@google-cloud/translate)'
    Message = "Google Cloud Translation clients/endpoints are forbidden."
    Allow = { param($relativePath, $line, $text, $match) $false }
  },
  @{
    Id = "gemini_or_googletrans"
    Pattern = '(?i)(\bgemini\b|\bgoogletrans\b)'
    Message = "Gemini translation fallback and googletrans are forbidden."
    Allow = { param($relativePath, $line, $text, $match) $relativePath -like "scripts/windows/*" -and $line -match '\.gemini' }
  },
  @{
    Id = "direct_google_endpoint_fetch"
    Pattern = '(?is)(fetch\s*\(\s*["''][^"'']*translate\.google\.com|XMLHttpRequest[\s\S]{0,240}translate\.google\.com)'
    Message = "Direct fetch/XMLHttpRequest to Google Translate web endpoints is forbidden; use visible DOM automation only."
    Allow = { param($relativePath, $line, $text, $match) $false }
  },
  @{
    Id = "source_bearing_google_url"
    Pattern = '(?i)(translate\.google\.com[^\r\n]{0,240}[?&]text=|input_strategy\s*["'']?\s*[:=]\s*["'']url_query["'']|InputStrategy\s*==\s*["'']url_query["''])'
    Message = "Production source text must enter the consumer page only through browser_input, never a URL query."
    Allow = { param($relativePath, $line, $text, $match) $relativePath -like "tests/e2e/*" }
  },
  @{
    Id = "credential_or_cookie_access"
    Pattern = '(?i)(chrome\.cookies|document\.cookie|["'']cookies["'']|Cookie\s*:|OAuth|access_token|sessionStorage\s*\.)'
    Message = "Cookie, OAuth/session, or credential extraction is forbidden."
    Allow = { param($relativePath, $line, $text, $match) Test-AllowedDefensiveSecretPattern $relativePath $line }
  },
  @{
    Id = "broad_or_sensitive_extension_permission"
    Pattern = '(?i)(<all_urls>|["'']tabs["'']|["'']history["'']|["'']bookmarks["'']|["'']webRequest["'']|["'']webRequestBlocking["'']|["'']clipboardRead["''])'
    Message = "Broad or unrelated extension permissions are forbidden."
    Allow = { param($relativePath, $line, $text, $match) $relativePath -like "tests/e2e/*" }
  },
  @{
    Id = "debugger_or_webdriver_transport"
    Pattern = '(?i)(chrome\.debugger|["'']debugger["'']|Playwright|Puppeteer|Selenium|WebDriver|--remote-debugging-port|webSocketDebuggerUrl|Runtime\.evaluate|Input\.dispatchMouseEvent|\bCDP\b)'
    Message = "Debugger, WebDriver, browser automation, and CDP transports are forbidden in production provider code."
    Allow = { param($relativePath, $line, $text, $match) Test-AllowedAutomationTransport $relativePath $line }
  },
  @{
    Id = "anti_abuse_bypass"
    Pattern = '(?i)(captchaSolver|solveCaptcha|captcha\s+solver|2captcha|anti-captcha|proxy\s+rotation|account\s+rotation|fingerprint\s+spoof|stealth\s+plugin|anti-abuse\s+evasion)'
    Message = "CAPTCHA solving, proxy/account rotation, fingerprint spoofing, and anti-abuse bypass are forbidden."
    Allow = { param($relativePath, $line, $text, $match) $false }
  },
  @{
    Id = "bulk_translation"
    Pattern = '(?i)(bulk\s+translation|high-volume\s+scraping|background\s+bulk|\.forEach\s*\([^)]*translate|while\s*\(\s*true\s*\)[\s\S]{0,240}translate)'
    Message = "Background bulk translation and high-volume scraping are forbidden."
    Allow = { param($relativePath, $line, $text, $match) $false }
  },
  @{
    Id = "silent_provider_fallback"
    Pattern = '(?is)(automatic_fallback[\s\S]{0,160}enabled\s*[:=]\s*true|silent\s+fallback|fallbackProvider\s*=|fallback_provider\s*=)'
    Message = "Automatic or silent provider fallback must not be enabled by default."
    Allow = { param($relativePath, $line, $text, $match) $false }
  },
  @{
    Id = "transcript_content_logging"
    Pattern = '(?i)(console\.(log|debug|info)\s*\([^)]*(sourceText|translatedText|transcript|translation)|logger\.(Log|Debug|Information)\s*\([^)]*(sourceText|translatedText|transcript|translation))'
    Message = "Transcript or translation content logging is forbidden."
    Allow = { param($relativePath, $line, $text, $match) $false }
  },
  @{
    Id = "unanchored_google_result_selector"
    Pattern = '(?i)(querySelector(All)?\s*\(\s*["'']div\[lang\s*=\s*["'']en["'']\]|["'']div\[lang\s*=\s*["'']en["'']\])'
    Message = "Google Translate result extraction must not use unanchored div[lang='en'] selectors."
    Allow = { param($relativePath, $line, $text, $match) $false }
  },
  @{
    Id = "circular_provenance"
    Pattern = '(?is)(page_displayed_result_hash\s*:\s*([A-Za-z_$][\w$]*)[\s\S]{0,160}adapter_extracted_result_hash\s*:\s*\2|witness_result_hash\s*:\s*([A-Za-z_$][\w$]*)[\s\S]{0,160}adapter_result_hash\s*:\s*\3)'
    Message = "Live evidence must not assign witness/display and adapter provenance from the same value."
    Allow = { param($relativePath, $line, $text, $match) $false }
  }
)

function Find-SecurityViolationsForFile([System.IO.FileInfo]$File) {
  $relativePath = Convert-ToRepoPath $File.FullName
  $text = Get-Content -LiteralPath $File.FullName -Raw -ErrorAction Stop
  $violations = @()
  foreach ($rule in $Rules) {
    $regex = [regex]::new($rule.Pattern, [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
    foreach ($match in $regex.Matches($text)) {
      $lineNumber = Get-LineNumber $text $match.Index
      $line = Get-LineText $text $lineNumber
      if (& $rule.Allow $relativePath $line $text $match) {
        continue
      }
      $violations += [pscustomobject]@{
        Path = $File.FullName
        RelativePath = $relativePath
        LineNumber = $lineNumber
        RuleId = $rule.Id
        Message = $rule.Message
        Line = $line
      }
    }
  }
  return $violations
}

function Get-RepositorySourceFiles {
  $scanPaths = @(
    (Join-Path $Root "src"),
    (Join-Path $Root "scripts"),
    (Join-Path $Root "package.json"),
    (Join-Path $Root "tests\e2e"),
    (Join-Path $Root "tests\extension")
  )

  foreach ($path in $scanPaths) {
    if (Test-Path $path -PathType Leaf) {
      Get-Item -LiteralPath $path
    } elseif (Test-Path $path -PathType Container) {
      Get-ChildItem -Path $path -Recurse -File -Force |
        Where-Object {
          $_.FullName -notmatch '\\(bin|obj|dist|artifacts)\\' -and
          $_.Name -ne "AGENTS.md" -and
          $_.Extension -in @(".cs", ".js", ".mjs", ".json", ".ps1", ".html", ".css")
        }
    }
  }
}

$repositoryViolations = @()
foreach ($file in Get-RepositorySourceFiles) {
  $repositoryViolations += Find-SecurityViolationsForFile $file
}

if ($repositoryViolations.Count -gt 0) {
  $repositoryViolations | ForEach-Object {
    "{0}:{1}: [{2}] {3}" -f $_.Path, $_.LineNumber, $_.RuleId, $_.Line
  }
  exit 1
}

$positiveCount = 0
$negativeCount = 0

if (-not $SkipFixtureTests) {
  $positiveFixtures = @(
    "tests\security\allowed-google-translate-dom-provider.js",
    "tests\security\allowed-isolated-edge-playwright.cs"
  )
  foreach ($fixturePath in $positiveFixtures) {
    $positiveFixture = Get-Item -LiteralPath (Join-Path $Root $fixturePath)
    $positiveViolations = @(Find-SecurityViolationsForFile $positiveFixture)
    if ($positiveViolations.Count -gt 0) {
      $positiveViolations | ForEach-Object {
        "{0}:{1}: [{2}] {3}" -f $_.Path, $_.LineNumber, $_.RuleId, $_.Line
      }
      exit 1
    }
    $positiveCount += 1
  }

  $negativeFixtures = @(
    @{ Path = "tests\security\reject-internal-google-endpoint.js"; Rule = "internal_google_translate_endpoint" },
    @{ Path = "tests\security\reject-cookie-access.js"; Rule = "credential_or_cookie_access" },
    @{ Path = "tests\security\reject-debugger-automation.json"; Rule = "debugger_or_webdriver_transport" },
    @{ Path = "tests\security\reject-captcha-bypass.js"; Rule = "anti_abuse_bypass" },
    @{ Path = "tests\security\reject-webdriver-transport.js"; Rule = "debugger_or_webdriver_transport" },
    @{ Path = "tests\security\reject-bulk-fallback-and-logging.js"; Rule = "silent_provider_fallback" },
    @{ Path = "tests\security\reject-wildcard-permission.json"; Rule = "broad_or_sensitive_extension_permission" },
    @{ Path = "tests\security\reject-unanchored-result-selector.js"; Rule = "unanchored_google_result_selector" },
    @{ Path = "tests\security\reject-circular-provenance.js"; Rule = "circular_provenance" },
    @{ Path = "tests\security\reject-playwright-outside-scoped-provider.cs"; Rule = "debugger_or_webdriver_transport" },
    @{ Path = "tests\security\reject-url-source-route.js"; Rule = "source_bearing_google_url" }
  )

  foreach ($fixture in $negativeFixtures) {
    $file = Get-Item -LiteralPath (Join-Path $Root $fixture.Path)
    $violations = @(Find-SecurityViolationsForFile $file)
    if (-not ($violations | Where-Object { $_.RuleId -eq $fixture.Rule })) {
      "Expected fixture $($fixture.Path) to trigger $($fixture.Rule), but it did not."
      exit 1
    }
    $negativeCount += 1
  }
}

"PASS security source scan (repository=0, positive=$positiveCount, negative=$negativeCount)"
