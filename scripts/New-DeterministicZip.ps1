param(
  [Parameter(Mandatory = $true)]
  [string]$SourceDirectory,

  [Parameter(Mandatory = $true)]
  [string]$OutputPath,

  [datetime]$FixedTimestampUtc = [datetime]::SpecifyKind([datetime]'2026-08-08T00:00:00', [DateTimeKind]::Utc)
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$sourceRoot = [System.IO.Path]::GetFullPath($SourceDirectory).TrimEnd('\', '/')
$outputFull = [System.IO.Path]::GetFullPath($OutputPath)
if (-not (Test-Path -LiteralPath $sourceRoot -PathType Container)) {
  throw "ZIP source directory does not exist: $sourceRoot"
}
if ($outputFull.StartsWith($sourceRoot + [System.IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
  throw "ZIP output must be outside the source directory."
}

$items = @(Get-ChildItem -LiteralPath $sourceRoot -File -Recurse -Force)
foreach ($item in Get-ChildItem -LiteralPath $sourceRoot -Recurse -Force) {
  if (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
    throw "Deterministic ZIP refuses reparse points: $($item.FullName)"
  }
}

$entryNames = [string[]]@($items | ForEach-Object {
  ($_.FullName.Substring($sourceRoot.Length).TrimStart('\', '/') -replace '\\', '/')
})
[Array]::Sort($entryNames, [StringComparer]::Ordinal)

$outputDirectory = [System.IO.Path]::GetDirectoryName($outputFull)
[System.IO.Directory]::CreateDirectory($outputDirectory) | Out-Null
if (Test-Path -LiteralPath $outputFull -PathType Leaf) {
  Remove-Item -LiteralPath $outputFull -Force
}

$fileStream = [System.IO.File]::Open($outputFull, [System.IO.FileMode]::CreateNew, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None)
try {
  $archive = [System.IO.Compression.ZipArchive]::new($fileStream, [System.IO.Compression.ZipArchiveMode]::Create, $true, [System.Text.Encoding]::UTF8)
  try {
    $timestamp = [DateTimeOffset]::new($FixedTimestampUtc.ToUniversalTime())
    foreach ($entryName in $entryNames) {
      $entry = $archive.CreateEntry($entryName, [System.IO.Compression.CompressionLevel]::Optimal)
      $entry.LastWriteTime = $timestamp
      $entry.ExternalAttributes = 0
      $inputPath = Join-Path $sourceRoot ($entryName -replace '/', '\')
      $input = [System.IO.File]::Open($inputPath, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
      try {
        $output = $entry.Open()
        try {
          $input.CopyTo($output)
        }
        finally {
          $output.Dispose()
        }
      }
      finally {
        $input.Dispose()
      }
    }
  }
  finally {
    $archive.Dispose()
  }
}
finally {
  $fileStream.Dispose()
}

Get-Item -LiteralPath $outputFull | Select-Object FullName,Length
