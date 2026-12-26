<#
Makes the folder and the zip that a user receives: no administrator right, no installation, nothing written
outside of %LOCALAPPDATA%\Wired. Signs and publishes nothing. Written for Windows PowerShell 5.1.

    powershell -ExecutionPolicy Bypass -File Scripts\windows-package.ps1 -Out C:\folder
    -Arch arm64|x64   -Trimmed   -Checked (keeps the checks of the screens: for Scripts\windows-package-check.ps1, never for a user)

Needs native\win-<arch>, made by windows-library.ps1, and the .NET 10 SDK (-Dotnet: where dotnet.exe is).
#>
param(
    [Parameter(Mandatory)] [string] $Out,
    [ValidateSet('arm64', 'x64')] [string] $Arch = $(if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'arm64' } else { 'x64' }),
    [switch] $Trimmed,
    [switch] $Checked,
    [string] $Dotnet = 'dotnet.exe',
    # Shown beside the version in "About": the commit this is made from.
    [string] $Commit,
    # For the trials of the updates alone, with -Checked: a list of versions on this computer, and a key made for the trial.
    [string] $TrialFeed,
    [string] $TrialKey
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2
$root = Split-Path -Parent (Split-Path -Parent $PSCommandPath)
$native = Join-Path $root "native\win-$Arch"
function Stop-Because([string] $why) { Write-Host "windows-package: $why"; exit 1 }

foreach ($name in 'WiredBridge.dll', 'wired.xml', 'swiftCore.dll') { if (-not (Test-Path (Join-Path $native $name))) { Stop-Because "$native lacks $name`: run windows-library.ps1 first" } }
if (Test-Path $Out) { Stop-Because "$Out exists already" }
[xml] $properties = Get-Content (Join-Path $root 'App\Directory.Build.props') -Encoding UTF8
function Property([string] $name) { ($properties.Project.PropertyGroup | ForEach-Object { $_.SelectSingleNode($name) } | Where-Object { $_ }).InnerText }
# The build number with a "-", as in the files of the other Wired applications: a "+" is changed on the way by some sites.
$version = (Property 'WiredVersion') + $(if ((Property 'WiredBuild') -ne '0') { "-$(Property 'WiredBuild')" })
if ([bool]$TrialFeed -ne [bool]$TrialKey -or $TrialFeed -and -not $Checked) { Stop-Because '-TrialFeed, -TrialKey and -Checked go together' }
$name = "Wired-$version-windows-$Arch" + $(if ($TrialFeed) { '-trial' }) + $(if ($Trimmed) { '-trimmed' }) + $(if ($Checked) { '-checked' })
$folder = Join-Path $Out 'Wired'
New-Item -ItemType Directory $Out | Out-Null

# 1. The program, with what it needs of .NET and of Windows App SDK.
$options = @('publish', (Join-Path $root 'App\src\Wired.App\Wired.App.csproj'), '-c', 'Release', '-r', "win-$Arch", "-p:Platform=$(@{ arm64 = 'ARM64'; x64 = 'x64' }[$Arch])",
    '-p:DebugType=none', "-p:WiredBridgeFolder=$native", '-o', $folder, '--no-restore', '--nologo', '-v', 'q', '-maxcpucount:2')
if ($Checked) { $options += '-p:Pictures=true' }
if ($TrialFeed) { $options += "-p:WiredUpdateFeed=$TrialFeed", "-p:WiredUpdateKey=$TrialKey", '-p:WiredUpdateTrial=true' }
if ($Commit) { $options += "-p:Commit=$Commit" }
# The trimmer warns about assemblies of Microsoft, which this project cannot change.
if ($Trimmed) { $options += '-p:PublishTrimmed=true', '-p:TrimMode=partial', '-p:DebuggerSupport=false', '-p:ILLinkTreatWarningsAsErrors=false', '-p:TreatWarningsAsErrors=false' }
Push-Location (Join-Path $root 'App')
try {
    # Apart, and for both processors: with -r, NuGet would write packages.lock.json for one of them alone.
    & $Dotnet restore src\Wired.App\Wired.App.csproj --nologo -v q
    if ($LASTEXITCODE) { Stop-Because 'the packages could not be restored' }
    & $Dotnet @options | ForEach-Object { "$_" } | Where-Object { $_ -notmatch 'IL2104' }
} finally { Pop-Location }
if ($LASTEXITCODE) { Stop-Because 'the build failed' }

# 2. What is of no use: the texts of the controls in languages the program does not speak.
Get-ChildItem $folder -Directory | Where-Object { $_.Name -match '^[a-z]{2,3}(-[A-Za-z]+)*$' -and $_.Name -notmatch '^(en|fr)(-|$)' -and -not (Get-ChildItem $_.FullName -File | Where-Object { $_.Extension -ne '.mui' }) } |
    ForEach-Object { Remove-Item $_.FullName -Recurse }

# 3. The licences.
$licenses = Join-Path $folder 'licenses'; New-Item -ItemType Directory $licenses | Out-Null
$library = if ($env:WIRED_SWIFT_PATH) { $env:WIRED_SWIFT_PATH } else { Join-Path $root 'Bridge\.build\checkouts\WiredSwift' }
$checkouts = Join-Path $root 'Bridge\.build\checkouts'
$packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
$lock = Get-Content (Join-Path $root 'App\src\Wired.App\packages.lock.json') -Raw -Encoding UTF8
function Package([string] $id) { if ($lock -match "(?s)`"$([regex]::Escape($id))`": \{.*?`"resolved`": `"([^`"]+)`"") { Join-Path $packages "$id\$($Matches[1])".ToLowerInvariant() } else { Stop-Because "$id is not in packages.lock.json" } }
$runtime = Get-ChildItem (Join-Path $packages "microsoft.netcore.app.runtime.win-$Arch") -Directory | Sort-Object { [version]$_.Name } | Select-Object -Last 1
$texts = @{
    'Wired' = Join-Path $root 'LICENSE'
    'Wired-notice' = Join-Path $root 'NOTICE'
    'THIRD-PARTY-NOTICES' = Join-Path $root 'THIRD-PARTY-NOTICES.md'
    'WiredSwift' = Join-Path $library 'LICENSE'
    'SocketSwift' = Join-Path $library 'Vendor\SocketSwift\LICENSE'
    'mlkem-native' = Join-Path $library 'Sources\CWiredPQ\vendor\mlkem-native\LICENSE'
    'mldsa-native' = Join-Path $library 'Sources\CWiredPQ\vendor\mldsa-native\LICENSE'
    'dotnet' = Join-Path $runtime.FullName 'LICENSE.TXT'
    'dotnet-notices' = Join-Path $runtime.FullName 'THIRD-PARTY-NOTICES.TXT'
    'WindowsAppSDK' = Join-Path (Package 'Microsoft.WindowsAppSDK.WinUI') 'license.txt'
    'WindowsAppSDK-notices' = Join-Path (Package 'Microsoft.WindowsAppSDK.Base') 'NOTICE.txt'
    'WebView2' = Join-Path (Package 'Microsoft.Web.WebView2') 'LICENSE.txt'
    'WebView2-notices' = Join-Path (Package 'Microsoft.Web.WebView2') 'NOTICE.txt'
}
foreach ($checkout in Get-ChildItem $checkouts -Directory) {
    $found = @(Get-ChildItem $checkout.FullName -File | Where-Object { $_.Name -match '^(LICENSE|NOTICE)(\.txt|\.md)?$' })
    if (-not $found) { Stop-Because "$($checkout.Name) has no licence" }
    foreach ($file in $found) { $texts["$($checkout.Name)$(if ($file.Name -match '^NOTICE') { '-notice' })"] = $file.FullName }
}
foreach ($file in Get-ChildItem (Join-Path $root 'licenses') -File) { $texts[$file.BaseName] = $file.FullName }
foreach ($title in $texts.Keys) {
    if (-not (Test-Path $texts[$title])) { Stop-Because "the licence of $title is not at $($texts[$title])" }
    Copy-Item $texts[$title] (Join-Path $licenses "$title.txt")
    # Swift keeps its checkouts closed: one could not delete the folder without being asked.
    (Get-Item (Join-Path $licenses "$title.txt")).IsReadOnly = $false
}
$zlib = [IO.File]::ReadAllText((Join-Path $library 'Vendor\Zlib\include\nioextras-zlib.h'))
[IO.File]::WriteAllText((Join-Path $licenses 'zlib.txt'), $zlib.Substring(0, $zlib.IndexOf('*/') + 2))

# 4. Is it all there, and nothing that should not be?
$files = @(Get-ChildItem $folder -Recurse -File)
foreach ($needed in 'Wired.exe', 'Wired.ico', 'Wired.png', 'Wired.pri', 'WiredBridge.dll', 'wired.xml', 'swiftCore.dll', 'vcruntime140.dll', 'Microsoft.ui.xaml.dll') { if (-not (Test-Path (Join-Path $folder $needed))) { Stop-Because "$needed is missing" } }
if ($strange = @($files | Where-Object { $_.Extension -in '.pdb', '.lib', '.exp', '.cs' -or $_.Name -match '\.Tests\.|^stand' })) { Stop-Because "not for a user: $($strange.Name -join ', ')" }
if ((Get-FileHash (Join-Path $folder 'WiredBridge.dll')).Hash -ne (Get-FileHash (Join-Path $native 'WiredBridge.dll')).Hash) { Stop-Because 'WiredBridge.dll is not the one of native' }
$hasChecks = [Text.Encoding]::Unicode.GetString([IO.File]::ReadAllBytes((Join-Path $folder 'Wired.dll'))).Contains('--check') -or [Text.Encoding]::Unicode.GetString([IO.File]::ReadAllBytes((Join-Path $folder 'Wired.dll')), 1, (Get-Item (Join-Path $folder 'Wired.dll')).Length - 1).Contains('--check')
if ($hasChecks -ne [bool]$Checked) { Stop-Because 'the checks of the screens are in the program for a user, or missing from the one to check: remove App\src\*\obj and start again' }

# An attribute of the program: its name, then "true" behind its length.
$isTrial = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes((Join-Path $folder 'Wired.dll'))) -match 'UpdateTrial\x04true'
if ($isTrial -ne [bool]$TrialFeed) { Stop-Because 'the program accepts a list of versions without https, or is not the one of a trial' }

# 5. The zip. The names inside are written with "/", as the format wants.
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$zip = Join-Path $Out "$name.zip"
$archive = [IO.Compression.ZipFile]::Open($zip, 'Create')
try { foreach ($file in $files) { [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $file.FullName.Substring($Out.Length + 1).Replace('\', '/'), 'Optimal') } } finally { $archive.Dispose() }
$hash = (Get-FileHash $zip).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$zip.sha256", "$hash  $name.zip`n")
$longest = ($files | ForEach-Object { $_.FullName.Length - $Out.Length } | Measure-Object -Maximum).Maximum
"{0}: {1:N1} MB in {2} files; zip {3:N1} MB; the longest name inside has {4} letters" -f $folder, (($files | Measure-Object Length -Sum).Sum / 1MB), $files.Count, ((Get-Item $zip).Length / 1MB), $longest
"$hash  $zip"
