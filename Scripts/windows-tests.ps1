<#
Builds and runs the tests of the application. Written for Windows PowerShell 5.1.

    powershell -ExecutionPolicy Bypass -File Scripts\windows-tests.ps1
    -Dotnet: where dotnet.exe is   -Native: fails when the C++ tools are missing, instead of skipping their tests

Needs the .NET 10 SDK. With the C++ tools of Visual Studio, also compiles App\tests\StandIn\stand_in.c, which takes the
place of WiredBridge.dll: the tests then call a real library. Reaches no server.
#>
param([string] $Dotnet = 'dotnet.exe', [switch] $Native)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2
$root = Split-Path -Parent (Split-Path -Parent $PSCommandPath)
$arch = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'arm64' } else { 'x64' }
$out = Join-Path $root "App\tests\Wired.Tests\bin\run-$arch"
function Stop-Because([string] $why) { Write-Host "windows-tests: $why"; exit 1 }

Push-Location (Join-Path $root 'App')
try {
    # Apart, and for both processors: with -r, NuGet would write packages.lock.json for one of them alone.
    & $Dotnet restore tests\Wired.Tests\Wired.Tests.csproj --nologo -v q
    if ($LASTEXITCODE) { Stop-Because 'the packages could not be restored' }
    & $Dotnet build tests\Wired.Tests\Wired.Tests.csproj -c Release -r "win-$arch" -o $out --no-restore --nologo -v q -maxcpucount:2
} finally { Pop-Location }
if ($LASTEXITCODE) { Stop-Because 'the build failed' }

$library = Join-Path $out 'WiredBridge.dll'
if (Test-Path $library) { Remove-Item $library }
$folders = "$env:ProgramFiles\Microsoft Visual Studio\*\*", "${env:ProgramFiles(x86)}\Microsoft Visual Studio\*\*"
$cl = Get-ChildItem ($folders | ForEach-Object { "$_\VC\Tools\MSVC\*\bin\Host$arch\$arch\cl.exe" }) -ErrorAction SilentlyContinue |
    Sort-Object { [version]($_.FullName -replace '.*\\MSVC\\([\d.]+)\\.*', '$1') } | Select-Object -Last 1
$kit = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\Lib\10.*" -Directory -ErrorAction SilentlyContinue | Where-Object { Test-Path "$($_.FullName)\um\$arch" } |
    Sort-Object { [version]$_.Name } | Select-Object -Last 1
if ($cl -and $kit) {
    $tools = $cl.FullName -replace '\\bin\\.*', ''; $sdk = $kit.FullName -replace '\\Lib\\.*', ''
    $env:INCLUDE = "$tools\include;" + (('ucrt', 'um', 'shared' | ForEach-Object { "$sdk\Include\$($kit.Name)\$_" }) -join ';')
    $env:LIB = "$tools\lib\$arch;$($kit.FullName)\ucrt\$arch;$($kit.FullName)\um\$arch"
    Push-Location $out
    try {
        & $cl.FullName /nologo /std:c11 /O2 /W3 /D_CRT_SECURE_NO_WARNINGS /LD /MT /utf-8 /I (Join-Path $root 'Bridge\Sources\CWiredBridge\include') (Join-Path $root 'App\tests\StandIn\stand_in.c') "/Fe:$library"
    } finally { Pop-Location }
    if ($LASTEXITCODE) { Stop-Because 'the stand-in for the library was not made' }
} elseif ($Native) { Stop-Because "the C++ tools of Visual Studio for $arch, or the Windows SDK, are missing" }
else { 'The C++ tools of Visual Studio are not here: the tests that need them are skipped.' }

& (Join-Path $out 'Wired.Tests.exe')
exit $LASTEXITCODE
