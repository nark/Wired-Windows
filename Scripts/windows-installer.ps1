<#
Makes the installer from a folder made by windows-package.ps1. Signs and publishes nothing. Written for Windows PowerShell 5.1.

    powershell -ExecutionPolicy Bypass -File Scripts\windows-installer.ps1 -Package C:\folder
    -Arch arm64|x64   -Compiler: where ISCC.exe is

Needs Inno Setup 6.7, which the machines of GitHub have: https://jrsoftware.org/isinfo.php. An installer for either
processor can be made on either.
#>
param(
    [Parameter(Mandatory)] [string] $Package,
    [ValidateSet('arm64', 'x64')] [string] $Arch = $(if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'arm64' } else { 'x64' }),
    [string] $Compiler
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2
$root = Split-Path -Parent (Split-Path -Parent $PSCommandPath)
function Stop-Because([string] $why) { Write-Host "windows-installer: $why"; exit 1 }

if (-not $Compiler) {
    $Compiler = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $Compiler) { Stop-Because 'Inno Setup 6.7 is missing. Nothing was installed.' }
}
$folder = Join-Path (Resolve-Path $Package).Path 'Wired'
$program = Join-Path $folder 'Wired.exe'
if (-not (Test-Path $program)) { Stop-Because "$program is not there: run windows-package.ps1 first" }

# The program itself says which version it is, and for which processor.
$data = [IO.File]::ReadAllBytes($program)
$machine = [BitConverter]::ToUInt16($data, [BitConverter]::ToInt32($data, 0x3C) + 4)
if ($machine -ne @{ arm64 = 0xAA64; x64 = 0x8664 }[$Arch]) { Stop-Because "$program is not for $Arch" }
$info = (Get-Item $program).VersionInfo
if ($info.ProductVersion -notmatch '^(\d+\.\d+(?:\.\d+)?(?:-beta\.\d+)?)\+(\d+)(?:\.[0-9a-f]+)?$') { Stop-Because "the version of $program cannot be read: $($info.ProductVersion)" }
$version = $Matches[1]; $build = $Matches[2]
# One made for the trials of the updates is installed apart, beside a real Wired.
$isTrial = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes((Join-Path $folder 'Wired.dll'))) -match 'UpdateTrial\x04true'
$name = "Wired-$version$(if ($build -ne '0') { "-$build" })-windows-$Arch$(if ($isTrial) { '-trial' })-setup"
$installer = Join-Path (Split-Path $folder) "$name.exe"
if (Test-Path $installer) { Stop-Because "$installer exists already" }

# What a version is made of, so that the next one takes that away and nothing else.
$list = Join-Path $folder 'files.txt'
if (Test-Path $list) { Remove-Item $list }
$files = @(Get-ChildItem $folder -Recurse -File | ForEach-Object { $_.FullName.Substring($folder.Length + 1) } | Sort-Object)
[IO.File]::WriteAllLines($list, $files, (New-Object Text.UTF8Encoding $true))

try {
    $more = @(); if ($isTrial) { $more = @('/DTrial') }
    & $Compiler /Qp @more "/DVersion=$version" "/DShown=$($version.Replace('-beta.', ' beta '))" "/DBuild=$build" "/DNumbers=$($info.FileVersion)" "/DArch=$Arch" "/DFrom=$folder" "/DOut=$(Split-Path $folder)" "/DName=$name" (Join-Path $root 'Installer\Wired.iss')
} finally { Remove-Item $list }
if ($LASTEXITCODE -or -not (Test-Path $installer)) { Stop-Because 'the installer was not made' }
$hash = (Get-FileHash $installer).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$installer.sha256", "$hash  $name.exe`n")
"{0}: {1:N1} MB, with {2} files" -f $installer, ((Get-Item $installer).Length / 1MB), $files.Count
"$hash  $installer"
