<#
.SYNOPSIS
    Builds a Windows release of Hermes, packs its installer and update (Velopack), and uploads
    it to GitHub Releases (Support/release.sh on macOS).

.DESCRIPTION
    1. Publishes Windows/Hermes (Release, x64, self-contained: .NET and the Windows App SDK are
       included) with hermesd.exe and hermes-signin.exe, at the given version.
    2. Downloads the previous release from GitHub, so the update is only what changed (a delta).
    3. Packs it (vpk): Hermes-win-Setup.exe (the installer), the full and delta packages, and
       releases.win.json, which installed copies check for updates (Core/Updater.cs).
    4. Uploads them as a draft release tagged windows-v<version>, with the notes from
       Windows/releases/<version>.md (they're also what the update dialog shows). Publish it on
       GitHub after a look, or pass -Publish.

    Needs: the .NET SDK, Go, vpk (dotnet tool install -g vpk --version 1.2.161) and the GitHub
    CLI, signed in (gh auth login). The installer isn't code-signed: Windows SmartScreen warns
    the first time it runs (More info > Run anyway).

.PARAMETER Version
    The Windows release's version (its own line, e.g. 0.1.0; see docs/Windows.md).

.PARAMETER Publish
    Publish the release at once instead of leaving it as a draft.

.PARAMETER NoUpload
    Only build and pack (into Windows/build/releases), for trying the installer.
#>
param(
    [Parameter(Mandatory)][string]$Version,
    [switch]$Publish,
    [switch]$NoUpload
)

$ErrorActionPreference = 'Stop'
$repoUrl = 'https://github.com/sesamsys/Hermes'   # Core/Updater.cs's Repository
$packId = 'HermesWindows'                          # installs to %LOCALAPPDATA%\HermesWindows

if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "The version is three numbers, like 0.1.0 (not '$Version')." }
$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $PSScriptRoot 'Hermes'
$notes = Join-Path $PSScriptRoot "releases\$Version.md"
$build = Join-Path $PSScriptRoot 'build'
$publishDir = Join-Path $build 'publish'
$releases = Join-Path $build 'releases'

if (-not (Test-Path $notes)) { throw "Write the release notes first: $notes (see the earlier ones)." }
foreach ($tool in 'dotnet', 'vpk') {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "$tool isn't installed (see this script's help)." }
}
$token = $null
if (-not $NoUpload) {
    if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { throw 'The GitHub CLI is needed to upload: winget install GitHub.cli' }
    # gh may warn on stderr (e.g. that the token expires soon), which 'Stop' would make fatal.
    $token = & { $ErrorActionPreference = 'Continue'; gh auth token 2>$null }
    $token = "$token".Trim()
    if (-not $token) { throw 'Sign in to GitHub first: gh auth login' }
}
# Hermes.csproj keeps the last release's version, so dev builds show it too. A new release
# writes it there first; that change goes into the release's commit, with the notes.
$csproj = Join-Path $project 'Hermes.csproj'
$csprojText = [IO.File]::ReadAllText($csproj)
$versionTag = [regex]::Match($csprojText, '<Version>([^<]*)</Version>')
if (-not $versionTag.Success) { throw "Hermes.csproj has no <Version>." }
if ($versionTag.Groups[1].Value -ne $Version) {
    $hasBom = [IO.File]::ReadAllBytes($csproj)[0] -eq 0xEF
    $csprojText = $csprojText.Remove($versionTag.Index, $versionTag.Length).Insert($versionTag.Index, "<Version>$Version</Version>")
    [IO.File]::WriteAllText($csproj, $csprojText, (New-Object Text.UTF8Encoding $hasBom))
    Write-Host "Hermes.csproj's version is now $Version (it was $($versionTag.Groups[1].Value))."
    if (-not $NoUpload) {
        throw "Commit Hermes.csproj with the notes, push (git push origin windows-port), then run this again."
    }
}

if (git -C $root status --porcelain) {
    Write-Warning 'There are uncommitted changes: the release is built from them as they are.'
}

Write-Host "Publishing Hermes $Version..."
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
dotnet publish $project -c Release -p:Platform=x64 --self-contained true "-p:Version=$Version" -o $publishDir
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }
foreach ($file in 'Hermes.exe', 'hermesd.exe', 'hermes-signin.exe', 'Hermes.pri') {
    # Hermes.pri has the compiled XAML: without it the app crashes at launch (EnableMsixTooling).
    if (-not (Test-Path (Join-Path $publishDir $file))) { throw "$file is missing from the published app." }
}

New-Item -ItemType Directory -Force -Path $releases | Out-Null
if (-not $NoUpload) {
    Write-Host 'Downloading the previous release (for the delta update)...'
    vpk download github --repoUrl $repoUrl --token $token -o $releases
    if ($LASTEXITCODE -ne 0) { Write-Warning 'No previous release was downloaded: this one has a full package only.' }
}

Write-Host 'Packing...'
vpk pack -u $packId -v $Version -p $publishDir -e Hermes.exe -o $releases `
    --packTitle Hermes --packAuthors Hermes --icon (Join-Path $project 'Assets\Hermes.ico') --releaseNotes $notes
if ($LASTEXITCODE -ne 0) { throw 'vpk pack failed.' }

if ($NoUpload) {
    Write-Host "Packed into $releases (not uploaded). The installer: $(Join-Path $releases "$packId-win-Setup.exe")"
    return
}

Write-Host 'Uploading to GitHub...'
# The tag goes on the commit this was built from (else GitHub uses the default branch, main),
# so that commit has to be on GitHub already.
$commit = (git -C $root rev-parse HEAD).Trim()
git -C $root fetch -q origin
if (-not (git -C $root branch -r --contains $commit)) {
    throw "Commit $commit isn't on GitHub yet: push it first (git push origin windows-port)."
}
$upload = @('upload', 'github', '--repoUrl', $repoUrl, '--token', $token, '-o', $releases,
            '--tag', "windows-v$Version", '--releaseName', "Hermes for Windows $Version", '--targetCommitish', $commit)
if ($Publish) { $upload += '--publish' }
vpk @upload
if ($LASTEXITCODE -ne 0) { throw 'vpk upload failed.' }
if ($Publish) { Write-Host "Published: $repoUrl/releases/tag/windows-v$Version" } else { Write-Host "Uploaded as a draft: publish it at $repoUrl/releases" }
