[CmdletBinding()]
param(
  [Parameter(Mandatory = $true)][string]$EvidenceRoot,
  [Parameter(Mandatory = $true)][string]$EvidenceIndexPath,
  [Parameter(Mandatory = $true)][string]$OutputPath,
  [Parameter(Mandatory = $true)][string]$EvaluatorPath
)

$ErrorActionPreference = 'Stop'

function Resolve-RegularFile([string]$Path, [string]$Label) {
  $full = [System.IO.Path]::GetFullPath((Resolve-Path -LiteralPath $Path).Path)
  $item = Get-Item -LiteralPath $full -Force
  if (-not $item.PSIsContainer -and
      -not (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0)) {
    return $full
  }
  throw "$Label must be a regular file."
}

$root = [System.IO.Path]::GetFullPath((Resolve-Path -LiteralPath $EvidenceRoot).Path).TrimEnd('\', '/')
if (-not (Test-Path -LiteralPath $root -PathType Container)) {
  throw 'EvidenceRoot must be an existing directory.'
}
$index = Resolve-RegularFile $EvidenceIndexPath 'EvidenceIndexPath'
$rootPrefix = $root + [System.IO.Path]::DirectorySeparatorChar
if (-not $index.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) {
  throw 'Evidence index must be inside EvidenceRoot.'
}
$evaluator = Resolve-RegularFile $EvaluatorPath 'EvaluatorPath'
$output = [System.IO.Path]::GetFullPath($OutputPath)
if (-not $output.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) {
  throw 'Derived gate output must stay inside EvidenceRoot.'
}
if (Test-Path -LiteralPath $output) {
  throw 'Derived gate output already exists; release evidence is append-only.'
}

& $evaluator --evidence-root $root --index $index --output $output
if ($LASTEXITCODE -ne 0) {
  throw "Owner P0 evaluator failed with exit code $LASTEXITCODE."
}

$report = Get-Content -LiteralPath $output -Raw -Encoding UTF8 | ConvertFrom-Json
if ($report.schema_version -cne '3.0' -or [int]$report.p0_total -ne 40 -or
    @($report.gates).Count -ne 40) {
  throw 'Owner P0 evaluator returned an invalid report envelope.'
}
[ordered]@{
  status = 'PASS'
  output_path = $output
  output_sha256 = (Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash.ToLowerInvariant()
  p0_total = [int]$report.p0_total
  p0_pass = [int]$report.p0_pass
  p0_fail = [int]$report.p0_fail
  p0_not_evaluated = [int]$report.p0_not_evaluated
} | ConvertTo-Json -Depth 4
