<#
Builds WiredBridge.dll on Windows and gathers in one folder what it needs, for the application to copy
(App\src\Wired.App takes native\win-arm64 or native\win-x64). Written for Windows PowerShell 5.1.

    powershell -ExecutionPolicy Bypass -File Scripts\windows-library.ps1
    powershell -ExecutionPolicy Bypass -File Scripts\windows-library.ps1 -Try some.dll -Out C:\folder

Needs, and only checks for, never installs: Swift 6.2.4 for this processor, the C++ tools of Visual Studio
with a Windows SDK, and Git (for the packages Swift fetches). WiredSwift is fetched too, at the version that
Bridge\Package.swift names; WIRED_SWIFT_PATH takes a local copy instead.

-AllowNewerCxx: for a Visual C++ newer than 14.44, whose headers refuse the clang of Swift 6.2.
#>
param(
    [ValidateSet('arm64', 'x64')] [string] $Arch = $(if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'arm64' } else { 'x64' }),
    [string] $Out,
    [string] $Try,
    [int] $Jobs = 2,
    [switch] $AllowNewerCxx
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2
$root = Split-Path -Parent (Split-Path -Parent $PSCommandPath)
if (-not $Out) { $Out = Join-Path $root "native\win-$Arch" }
$machine = @{ arm64 = 0xAA64; x64 = 0x8664 }[$Arch]

function Stop-Because([string] $why) { Write-Host "windows-library: $why"; exit 1 }

# The libraries a PE file asks for, those it loads later included.
function Get-Imports([string] $path) {
    $data = [IO.File]::ReadAllBytes($path)
    if ($data.Length -lt 0x40 -or $data[0] -ne 0x4D -or $data[1] -ne 0x5A) { Stop-Because "$path is not a library" }
    $start = [BitConverter]::ToInt32($data, 0x3C)
    if ([BitConverter]::ToUInt32($data, $start) -ne 0x4550) { Stop-Because "$path is not a library" }
    $found = [BitConverter]::ToUInt16($data, $start + 4)
    if ($found -ne $machine) { Stop-Because ("{0} is for another processor ({1:X4})" -f $path, $found) }
    $sections = [BitConverter]::ToUInt16($data, $start + 6)
    $optional = [BitConverter]::ToUInt16($data, $start + 20)
    $header = $start + 24
    if ([BitConverter]::ToUInt16($data, $header) -ne 0x20B) { Stop-Because "$path is not a 64-bit library" }

    function Offset([uint32] $address) {
        for ($i = 0; $i -lt $sections; $i++) {
            $at = $header + $optional + 40 * $i
            $size = [BitConverter]::ToUInt32($data, $at + 8); $base = [BitConverter]::ToUInt32($data, $at + 12)
            $rawSize = [BitConverter]::ToUInt32($data, $at + 16); $raw = [BitConverter]::ToUInt32($data, $at + 20)
            if ($address -ge $base -and $address -lt $base + [Math]::Max($size, $rawSize)) { return [int]($address - $base + $raw) }
        }
        Stop-Because "${path}: an address leads nowhere"
    }

    # Directory entries 1 and 13; size of a descriptor; where the name is in it.
    foreach ($table in @(@(1, 20, 12), @(13, 32, 4))) {
        $address = [BitConverter]::ToUInt32($data, $header + 112 + 8 * $table[0])
        while ($address -ne 0) {
            $name = [BitConverter]::ToUInt32($data, (Offset $address) + $table[2])
            if ($name -eq 0) { break }
            $from = Offset $name; $to = [Array]::IndexOf($data, [byte]0, $from)
            [Text.Encoding]::ASCII.GetString($data, $from, $to - $from)
            $address += $table[1]
        }
    }
}

function Get-Index($folders) {
    $index = @{}
    foreach ($folder in $folders) { foreach ($file in [IO.Directory]::GetFiles($folder, '*.dll')) { $key = [IO.Path]::GetFileName($file).ToLowerInvariant(); if (-not $index.ContainsKey($key)) { $index[$key] = $file } } }
    $index
}

# 1. What is needed, all said at once.
$missing = @()
$swift = Get-Command swift.exe -ErrorAction SilentlyContinue
$runtime = $env:PATH.Split(';') | Where-Object { $_ -and (Test-Path (Join-Path $_ 'swiftCore.dll')) } | Select-Object -First 1
$redist = Get-ChildItem "$env:ProgramFiles\Microsoft Visual Studio\*\*\VC\Redist\MSVC\*\$Arch\Microsoft.VC*.CRT", "${env:ProgramFiles(x86)}\Microsoft Visual Studio\*\*\VC\Redist\MSVC\*\$Arch\Microsoft.VC*.CRT" -Directory -ErrorAction SilentlyContinue |
    Sort-Object { if ($_.FullName -match 'MSVC\\(\d+(\.\d+)+)\\') { [version]$Matches[1] } else { [version]'0.0' } } | Select-Object -Last 1
if (-not $Try) {
    if (-not $swift) { $missing += 'Swift (swift.exe is not in the path)' }
    if (-not $runtime) { $missing += 'the runtime of Swift (swiftCore.dll is not in the path)' }
    if (-not $redist) { $missing += "the C++ tools of Visual Studio for $Arch" }
    if (-not (Get-Command git.exe -ErrorAction SilentlyContinue)) { $missing += 'Git' }
    $library = if ($env:WIRED_SWIFT_PATH) { $env:WIRED_SWIFT_PATH } else { Join-Path $root 'Bridge\.build\checkouts\WiredSwift' }
    if ($env:WIRED_SWIFT_PATH -and -not (Test-Path (Join-Path $library 'Package.swift'))) { $missing += "WiredSwift, at WIRED_SWIFT_PATH ($library)" }
    # The description of the packages is itself a program, linked for this machine: its libraries and those of the
    # other processor would both be needed at once.
    $own = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'arm64' } else { 'x64' }
    if ($Arch -ne $own) { Stop-Because "a library for $Arch is to be built on a Windows for ${Arch}: this one is for $own" }
    if ($missing) { Stop-Because ("missing: " + ($missing -join '; ') + '. Nothing was installed.') }
}
if (Test-Path $Out) { Stop-Because "$Out exists already: remove it first, so that no old library stays among the new ones" }

# 2. The library.
if ($Try) { $first = (Resolve-Path $Try).Path }
else {
    # Where the C libraries of this processor are: what the "developer prompt" of Visual Studio sets, for this process alone.
    $tools = Get-ChildItem "$env:ProgramFiles\Microsoft Visual Studio\*\*\Common7\Tools\VsDevCmd.bat", "${env:ProgramFiles(x86)}\Microsoft Visual Studio\*\*\Common7\Tools\VsDevCmd.bat" -ErrorAction SilentlyContinue | Select-Object -Last 1
    if (-not $tools) { Stop-Because 'the developer prompt of Visual Studio (VsDevCmd.bat) is not on this machine' }
    $hostArch = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'arm64' } else { 'x64' }
    $env:VSCMD_SKIP_SENDTELEMETRY = '1'
    foreach ($line in & cmd.exe /d /c "`"$($tools.FullName)`" -no_logo -arch=$Arch -host_arch=$hostArch >nul && set") {
        # The SDK of Swift stays the one its installer chose.
        if ($line -match '^([^=]+)=(.*)$' -and $Matches[1] -ne 'SDKROOT') { [Environment]::SetEnvironmentVariable($Matches[1], $Matches[2], 'Process') }
    }
    # An installation of the tools for one processor alone leaves its own libraries out of the prompt.
    $msvc = Get-ChildItem "$env:ProgramFiles\Microsoft Visual Studio\*\*\VC\Tools\MSVC\*", "${env:ProgramFiles(x86)}\Microsoft Visual Studio\*\*\VC\Tools\MSVC\*" -Directory -ErrorAction SilentlyContinue |
        Where-Object { Test-Path (Join-Path $_.FullName "lib\$Arch\msvcrt.lib") } | Sort-Object { [version]$_.Name } | Select-Object -Last 1
    if ($msvc -and -not ($env:LIB -and $env:LIB.Contains('\MSVC\'))) {
        $env:LIB = "$($msvc.FullName)\lib\$Arch;$env:LIB"
        $env:INCLUDE = "$($msvc.FullName)\include;$env:INCLUDE"
        $env:PATH = "$($msvc.FullName)\bin\Host$hostArch\$Arch;$env:PATH"
        $env:VCToolsInstallDir = "$($msvc.FullName)\"
        $env:VCToolsVersion = $msvc.Name
    }
    if (-not ($env:LIB -and ($env:LIB.Split(';') | Where-Object { $_ -and (Test-Path (Join-Path $_ 'msvcrt.lib')) }))) { Stop-Because "the C++ libraries for $Arch are not on this machine" }
    # What a debugger needs goes to a file of its own, WiredBridge.pdb, which stays here: within the library it would
    # be 20 MB more for each user, with the paths of this machine.
    $options = @('--package-path', (Join-Path $root 'Bridge'), '-c', 'release', '-debug-info-format', 'codeview')
    # The versions written in Package.resolved and no others, unless a local copy takes the place of one.
    if (-not $env:WIRED_SWIFT_PATH) { $options += '--force-resolved-versions' }
    if ($AllowNewerCxx) { $options += '-Xcxx', '-D_ALLOW_COMPILER_AND_STL_VERSION_MISMATCH' }
    & swift.exe build @options -j $Jobs --product WiredBridge
    if ($LASTEXITCODE) { Stop-Because 'the build failed' }
    $products = (& swift.exe build @options --show-bin-path | Select-Object -Last 1).Trim()
    $first = Join-Path $products 'WiredBridge.dll'
    if (-not (Test-Path $first)) { Stop-Because "$first was not made" }
}

# 3. What it loads: from the runtime of Swift, then from what Visual C++ lets programs carry, then from Windows, which stays where it is.
$swiftIndex = Get-Index @($runtime | Where-Object { $_ }); $redistIndex = Get-Index @($redist | Where-Object { $_ } | ForEach-Object { $_.FullName })
$beside = if ($Try) { Get-Index @(Split-Path -Parent $first) } else { @{} }
$windows = Get-Index @([Environment]::SystemDirectory)
New-Item -ItemType Directory $Out | Out-Null
Copy-Item $first $Out
$waiting = New-Object Collections.Queue; $waiting.Enqueue($first)
$seen = @{ ([IO.Path]::GetFileName($first).ToLowerInvariant()) = $true }; $carried = @(); $left = @(); $problems = @()
while ($waiting.Count) {
    $user = $waiting.Dequeue()
    foreach ($name in Get-Imports $user) {
        $key = $name.ToLowerInvariant()
        if ($seen.ContainsKey($key)) { continue }
        $seen[$key] = $true
        $origin = $null
        foreach ($place in @(@('Visual C++', $redistIndex), @('Swift', $swiftIndex), @('beside', $beside))) { if ($place[1].ContainsKey($key)) { $origin = $place[0]; $source = $place[1][$key]; break } }
        if ($origin) { Copy-Item $source $Out; $carried += "$name ($origin; $([IO.Path]::GetFileName($user)))"; $waiting.Enqueue($source); continue }
        if ($key -match '^(api|ext)-ms-win-' -or $windows.ContainsKey($key)) {
            # This machine may have it from a program that brought it. Another one will not.
            if ($key -match '^(vcruntime|msvcp|concrt|vccorlib|mfc|swift)') { $problems += "$name, asked for by $user, is not a part of Windows, though this machine has it" }
            $left += $name
        } else { $problems += "$name, asked for by $user, is nowhere" }
    }
}
if ($problems) { Remove-Item $Out -Recurse; Stop-Because ($problems -join '; ') }

if (-not $Try) {
    Copy-Item (Join-Path $library 'Sources\WiredSwift\Resources\wired.xml') $Out
    # The application asks for these seven functions, and nothing else may be shown.
    $loaded = Add-Type -PassThru -Name Wired -Namespace Check -MemberDefinition ('[System.Runtime.InteropServices.DllImport(@"{0}")] public static extern uint wired_bridge_version();' -f (Join-Path $Out 'WiredBridge.dll'))
    $version = $loaded::wired_bridge_version()
    $wanted = Select-String -Path (Join-Path $root 'Bridge\Sources\CWiredBridge\include\wired_bridge.h') -Pattern 'define WIRED_BRIDGE_VERSION_(MAJOR|MINOR) (\d+)' | ForEach-Object { [int]$_.Matches[0].Groups[2].Value }
    if (($version -shr 16) -ne $wanted[0] -or ($version -band 0xFFFF) -ne $wanted[1]) { Stop-Because "the library loads, and is of version $($version -shr 16).$($version -band 0xFFFF), not $($wanted -join '.')" }
}
$size = (Get-ChildItem $Out -Recurse -File | Measure-Object Length -Sum).Sum
"In ${Out}, {0:N1} MB:" -f ($size / 1MB)
$carried | Sort-Object | ForEach-Object { "  $_" }
'Asked from Windows itself: ' + (($left | Sort-Object) -join ', ')
