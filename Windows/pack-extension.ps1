<#
.SYNOPSIS
    Packs the Hermes Sign In extension for uploading to Microsoft Edge Add-ons (or the Chrome
    Web Store).
.DESCRIPTION
    Zips Windows/SignInExtension into Windows/build/HermesSignIn-<version>.zip, with the
    manifest at the top of the zip, as the stores want it. The manifest's "key" is left out:
    the stores refuse uploads with one, and each store gives the extension its own ID instead
    (put it in browsersignin.EdgeStoreExtensionID or ChromeStoreExtensionID, see
    docs/Windows.md). The version is the manifest's; a store update needs a higher one.
#>
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

$source = Join-Path $PSScriptRoot 'SignInExtension'
$manifestText = [IO.File]::ReadAllText((Join-Path $source 'manifest.json'))

# Remove the "key" line, keeping the rest of the manifest as it's written.
$storeManifest = [regex]::Replace($manifestText, '(?m)^[ \t]*"key"[ \t]*:[ \t]*"[^"]*",[ \t]*\r?\n', '')
$parsed = $storeManifest | ConvertFrom-Json
if ($parsed.PSObject.Properties.Name -contains 'key') { throw 'Could not remove "key" from manifest.json.' }
$version = $parsed.version
if (-not $version) { throw 'manifest.json has no version.' }

$files = @('background.js', 'signin.js', 'icon.png')
foreach ($file in $files) {
    if (-not (Test-Path (Join-Path $source $file))) { throw "$file is missing from $source." }
}

$outDir = Join-Path $PSScriptRoot 'build'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$zipPath = Join-Path $outDir "HermesSignIn-$version.zip"
if (Test-Path $zipPath) { Remove-Item $zipPath }

# System.IO.Compression rather than Compress-Archive, which on Windows PowerShell 5.1 can
# write entry names the stores don't accept.
$zip = [IO.Compression.ZipFile]::Open($zipPath, [IO.Compression.ZipArchiveMode]::Create)
try {
    $entry = $zip.CreateEntry('manifest.json')
    $writer = New-Object IO.StreamWriter($entry.Open(), (New-Object Text.UTF8Encoding $false))
    try { $writer.Write($storeManifest) } finally { $writer.Dispose() }
    foreach ($file in $files) {
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, (Join-Path $source $file), $file) | Out-Null
    }
} finally {
    $zip.Dispose()
}

Write-Host "Packed Hermes Sign In $version to $zipPath"
