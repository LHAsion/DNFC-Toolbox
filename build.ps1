[CmdletBinding()]
param(
    [string]$OutputDir = ''
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$srcDir = Join-Path $root 'src'
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $defaultOutputName = 'DNFC' +
        [char]0x81EA + [char]0x5236 + [char]0x8FDE +
        [char]0x53D1 + [char]0x5DE5 + [char]0x5177
    $OutputDir = Join-Path (Split-Path -Parent $root) $defaultOutputName
}
$distDir = [System.IO.Path]::GetFullPath($OutputDir)
$backendDir = Join-Path $root 'backend'
$manifest = Join-Path $root 'app.manifest'
$appIcon = Join-Path $root 'assets\DNFCLF.ico'
$outputExe = Join-Path $distDir 'DNFCLF.exe'
$warmerSource = Join-Path $srcDir 'DnfCacheWarmer.cs'
$warmerDir = Join-Path $distDir 'warmer'
$warmerExe = Join-Path $warmerDir 'DnfCacheWarmer.exe'
$distBackend = Join-Path $distDir 'backend'

$frameworkDir = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $frameworkDir 'csc.exe'
if (-not (Test-Path -LiteralPath $csc)) {
    throw 'Could not find the .NET Framework 4.x x64 C# compiler.'
}

$backendSource = Join-Path $backendDir 'DnfcLiveDamage.exe'
if (-not (Test-Path -LiteralPath $backendSource)) {
    throw "Missing backend: $backendSource"
}
if (-not (Test-Path -LiteralPath $warmerSource)) {
    throw "Missing cache warmer: $warmerSource"
}
if (-not (Test-Path -LiteralPath $appIcon)) {
    throw "Missing application icon: $appIcon"
}

New-Item -ItemType Directory -Path $distDir -Force | Out-Null
New-Item -ItemType Directory -Path $warmerDir -Force | Out-Null
New-Item -ItemType Directory -Path $distBackend -Force | Out-Null

# Keep the warmer in its own folder and remove old layout copies.
$legacyWarmerPaths = @(
    (Join-Path $distDir 'DnfCacheWarmer.exe'),
    (Join-Path $distBackend 'DnfCacheWarmer.exe')
)
foreach ($legacyWarmerPath in $legacyWarmerPaths) {
    if (Test-Path -LiteralPath $legacyWarmerPath) {
        Remove-Item -LiteralPath $legacyWarmerPath -Force
    }
}

$sources = @(Get-ChildItem -LiteralPath $srcDir -Filter '*.cs' |
    Where-Object { $_.Name -ne 'DnfCacheWarmer.cs' } |
    Sort-Object Name |
    ForEach-Object { $_.FullName })
if ($sources.Count -eq 0) {
    throw 'No C# source files were found.'
}

$compilerArgs = @(
    '/nologo',
    '/target:winexe',
    '/platform:x64',
    '/optimize+',
    '/checked+',
    '/langversion:5',
    '/debug-',
    ('/out:' + $outputExe),
    ('/win32icon:' + $appIcon),
    ('/win32manifest:' + $manifest),
    ('/reference:' + (Join-Path $frameworkDir 'System.dll')),
    ('/reference:' + (Join-Path $frameworkDir 'System.Core.dll')),
    ('/reference:' + (Join-Path $frameworkDir 'System.Drawing.dll')),
    ('/reference:' + (Join-Path $frameworkDir 'System.Windows.Forms.dll')),
    ('/reference:' + (Join-Path $frameworkDir 'System.Web.Extensions.dll'))
) + $sources

& $csc @compilerArgs
if ($LASTEXITCODE -ne 0) {
    throw "C# compilation failed with exit code $LASTEXITCODE."
}

$warmerArgs = @(
    '/nologo',
    '/target:exe',
    '/platform:x64',
    '/optimize+',
    '/checked+',
    '/unsafe+',
    '/langversion:5',
    '/debug-',
    ('/out:' + $warmerExe),
    ('/win32manifest:' + $manifest),
    ('/reference:' + (Join-Path $frameworkDir 'System.dll')),
    ('/reference:' + (Join-Path $frameworkDir 'System.Core.dll')),
    ('/reference:' + (Join-Path $frameworkDir 'System.Web.Extensions.dll')),
    $warmerSource
)

& $csc @warmerArgs
if ($LASTEXITCODE -ne 0) {
    throw "Cache warmer compilation failed with exit code $LASTEXITCODE."
}

$distBackendExe = Join-Path $distBackend 'DnfcLiveDamage.exe'
Copy-Item -LiteralPath $backendSource -Destination $distBackendExe -Force

# Game rules do not allow reading the current room monster list.
# Patch only the output copy so ReadRoomState returns before accessing game memory.
$expectedBackendSha256 = '210D0DE169A2B342E9D15AA996A97830686E39ABBBAD85132572E6C1CA2E7C5C'
$actualBackendSha256 = (Get-FileHash -LiteralPath $distBackendExe -Algorithm SHA256).Hash
Write-Host "Backend SHA256: $actualBackendSha256"
if (-not [string]::Equals([string]$actualBackendSha256, [string]$expectedBackendSha256, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Unsupported DnfcLiveDamage.exe version; monster-list read guard was not applied."
}
$backendBytes = [System.IO.File]::ReadAllBytes($distBackendExe)
$readRoomStateOffset = 0x4598
$backendBytes[$readRoomStateOffset + 1] = 0x17
$backendBytes[$readRoomStateOffset + 8] = 0x17
$backendBytes[$readRoomStateOffset + 14] = 0x2A
[System.IO.File]::WriteAllBytes($distBackendExe, $backendBytes)

$hash = (Get-FileHash -LiteralPath $outputExe -Algorithm SHA256).Hash
Write-Host "Built: $outputExe"
Write-Host "SHA256: $hash"
Write-Host "Warmer: $warmerExe"
Write-Host "Backend: $distBackendExe (room monster-list read disabled)"
