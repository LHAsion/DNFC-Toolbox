[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$testsDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $testsDir
$frameworkDir = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $frameworkDir 'csc.exe'
if (-not (Test-Path -LiteralPath $csc)) {
    throw 'Could not find the .NET Framework 4.x x64 C# compiler.'
}

$outputDir = Join-Path $env:TEMP 'DNFCLF-tests\repeater-recovery'
New-Item -ItemType Directory -Path $outputDir -Force | Out-Null
$outputExe = Join-Path $outputDir 'RepeaterChatRecoveryTests.exe'

$references = @(
    'System.dll',
    'System.Core.dll',
    'System.Drawing.dll',
    'System.Windows.Forms.dll',
    'System.Web.Extensions.dll'
) | ForEach-Object { Join-Path $frameworkDir $_ }

$sources = @(
    'Models.cs',
    'DataPaths.cs',
    'JobCatalog.cs',
    'AppSettings.cs',
    'KeyCatalog.cs',
    'NativeInput.cs',
    'RepeaterForegroundGuard.cs',
    'RepeaterEngine.cs'
) | ForEach-Object { Join-Path $root ('src\' + $_) }

$compilerArgs = @(
    '/nologo',
    '/target:exe',
    '/platform:x64',
    '/optimize+',
    '/checked+',
    '/langversion:5',
    '/debug-',
    ('/out:' + $outputExe)
) + ($references | ForEach-Object { '/reference:' + $_ }) +
    $sources +
    @(Join-Path $testsDir 'RepeaterChatRecoveryTests.cs')

& $csc @compilerArgs
if ($LASTEXITCODE -ne 0) {
    throw "Repeater recovery test compilation failed with exit code $LASTEXITCODE."
}

& $outputExe
if ($LASTEXITCODE -ne 0) {
    throw "Repeater recovery test failed with exit code $LASTEXITCODE."
}
