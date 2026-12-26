<#
.SYNOPSIS
    Installs (or removes) the native messaging host of the Hermes Sign In browser extension
    for Chrome and Edge, for the current user only.

.DESCRIPTION
    Builds LibHermes/cmd/hermes-signin, copies it to %LOCALAPPDATA%\Hermes\SignIn, writes the
    host manifest there (only the Hermes Sign In extension may start it) and registers it under
    HKCU\Software\Google\Chrome\NativeMessagingHosts and HKCU\Software\Microsoft\Edge\NativeMessagingHosts.
    No administrator rights are needed. The extension itself is loaded separately
    (Windows/SignInExtension; see docs/Windows.md).

.PARAMETER Uninstall
    Removes the registry keys and the installed files.
#>
param([switch]$Uninstall)

$ErrorActionPreference = 'Stop'

$hostName    = 'hermes.signin'                       # browsersignin.HostName
$extensionID = 'ohdljkialpkkopjfgjoimoobhnmofpmp'    # browsersignin.ExtensionID (unpacked)
# browsersignin.ExtensionIDs: the unpacked extension and each store's (empty until published).
$extensionIDs = @(
    $extensionID
    'chgncbfopagfponeiabkdgimgpgmdhno'    # browsersignin.EdgeStoreExtensionID
    ''    # browsersignin.ChromeStoreExtensionID
) | Where-Object { $_ }
$installDir  = Join-Path $env:LOCALAPPDATA 'Hermes\SignIn'
$exe         = Join-Path $installDir 'hermes-signin.exe'
$manifest    = Join-Path $installDir "$hostName.json"
$keys = @(
    "HKCU:\Software\Google\Chrome\NativeMessagingHosts\$hostName",
    "HKCU:\Software\Microsoft\Edge\NativeMessagingHosts\$hostName"
)

if ($Uninstall) {
    foreach ($key in $keys) { if (Test-Path $key) { Remove-Item $key -Recurse } }
    if (Test-Path $installDir) { Remove-Item $installDir -Recurse }
    Write-Host 'Removed the Hermes Sign In host.'
    return
}

if (-not (Get-Command go -ErrorAction SilentlyContinue)) {
    throw 'Go is needed to build the host: winget install GoLang.Go'
}

New-Item -ItemType Directory -Force -Path $installDir | Out-Null
$libHermes = Join-Path $PSScriptRoot '..\LibHermes'
$env:CGO_ENABLED = '0'
Push-Location $libHermes
try {
    go build -trimpath -o $exe ./cmd/hermes-signin
    if ($LASTEXITCODE -ne 0) { throw 'Building hermes-signin failed.' }
} finally {
    Pop-Location
}

$hostManifest = [ordered]@{
    name            = $hostName
    description     = 'Hermes Sign In'
    path            = $exe
    type            = 'stdio'
    allowed_origins = @($extensionIDs | ForEach-Object { "chrome-extension://$_/" })
}
# UTF-8 without a BOM: the browsers don't accept a BOM in the manifest.
[IO.File]::WriteAllText($manifest, ($hostManifest | ConvertTo-Json), (New-Object Text.UTF8Encoding $false))

foreach ($key in $keys) {
    New-Item -Path $key -Force | Out-Null
    Set-Item -Path $key -Value $manifest
}

Write-Host "Installed the Hermes Sign In host to $installDir"
Write-Host "Extension ID: $extensionID (load Windows\SignInExtension unpacked in Edge or Chrome)"
