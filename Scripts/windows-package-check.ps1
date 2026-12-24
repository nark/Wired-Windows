<#
Opens a package the way a user does: the zip carries the mark of the web, as after a download, and it is Windows
Explorer that extracts it, not a library of ours. Then: are all the files there, whole, and does the program start?

    powershell -ExecutionPolicy Bypass -File Scripts\windows-package-check.ps1 -Package C:\folder\of\windows-package -At "C:\somewhere\new é"

Without -Checked in windows-package.ps1, the last step is left out: the program for users has no checks.
What it cannot see: the warning of SmartScreen for a program that is not signed, and the window itself.
#>
param([Parameter(Mandatory)] [string] $Package, [Parameter(Mandatory)] [string] $At)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2
if (Test-Path -LiteralPath $At) { Write-Host "$At exists already"; exit 1 }
$zip = Get-ChildItem $Package -Filter *.zip | Select-Object -First 1
$faults = 0
function Say([bool] $isGood, [string] $what) { if (-not $isGood) { $script:faults++ }; "{0} {1}" -f $(if ($isGood) { 'ok   ' } else { 'FAULT' }), $what }

New-Item -ItemType Directory $At | Out-Null
$copy = Join-Path $At $zip.Name
Copy-Item $zip.FullName $copy
# An antivirus may hold a file that was just written.
for ($try = 1; ; $try++) {
    try { Set-Content -LiteralPath $copy -Stream Zone.Identifier -Value "[ZoneTransfer]`r`nZoneId=3`r`nHostUrl=https://example.org/$($zip.Name)"; break }
    catch { if ($try -ge 10) { throw }; Start-Sleep -Seconds 1 }
}
$target = Join-Path $At ([IO.Path]::GetFileNameWithoutExtension($zip.Name)); New-Item -ItemType Directory $target | Out-Null

$shell = New-Object -ComObject Shell.Application
$inside = $shell.NameSpace($copy)
Say ($null -ne $inside) 'Explorer opens the zip as a folder'
if ($null -eq $inside) { exit 1 }
Say (@($inside.Items()).Count -eq 1) "it shows one folder: $(@($inside.Items()) | ForEach-Object { $_.Name })"
$expected = @(Get-ChildItem (Join-Path $Package 'Wired') -Recurse -File)
$started = Get-Date
# 4: no progress window; 16: yes to all; 1024: no window for an error.
$shell.NameSpace($target).CopyHere($inside.Items(), 4 + 16 + 1024)
do { Start-Sleep -Milliseconds 500; $size = (Get-ChildItem $target -Recurse -File | Measure-Object Length -Sum).Sum } while ($size -lt ($expected | Measure-Object Length -Sum).Sum -and ((Get-Date) - $started).TotalSeconds -lt 300)
$seconds = ((Get-Date) - $started).TotalSeconds

$here = Join-Path $target 'Wired'; $wrong = @(); $marked = 0
foreach ($file in $expected) {
    $path = Join-Path $here $file.FullName.Substring((Join-Path $Package 'Wired').Length + 1)
    if (-not (Test-Path -LiteralPath $path) -or (Get-FileHash -LiteralPath $path).Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash) { $wrong += $file.Name; continue }
    if (Get-Item -LiteralPath $path -Stream Zone.Identifier -ErrorAction SilentlyContinue) { $marked++ }
}
$found = @(Get-ChildItem $here -Recurse -File).Count
Say ($wrong.Count -eq 0 -and $found -eq $expected.Count) ("{0} files of {1} are there and identical, in {2:N0} s{3}" -f ($expected.Count - $wrong.Count), $expected.Count, $seconds, $(if ($wrong) { ": $($wrong[0..4] -join ', ')" }))
"      $marked of them carry the mark of the web"
$program = Join-Path $here 'Wired.exe'
Add-Type -Namespace Check -Name Icons -MemberDefinition '[DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern uint ExtractIconEx(string file, int index, IntPtr large, IntPtr small, uint count);'
Say ([Check.Icons]::ExtractIconEx($program, -1, [IntPtr]::Zero, [IntPtr]::Zero, 0) -gt 0) 'Wired.exe carries an icon'
"      signature: $((Get-AuthenticodeSignature -LiteralPath $program).Status)"

if ($zip.Name -match '-checked\.zip$') {
    $report = Join-Path $At 'check.txt'
    $start = New-Object Diagnostics.ProcessStartInfo $program, "--demo --check `"$report`""
    # Somewhere else than its folder, as from a shortcut.
    $start.UseShellExecute = $false; $start.WorkingDirectory = $env:SystemRoot
    $process = [Diagnostics.Process]::Start($start)
    if (-not $process.WaitForExit(60000)) { $process.Kill() }
    $lines = @(Get-Content -LiteralPath $report -Encoding UTF8 -ErrorAction SilentlyContinue)
    Say (@($lines -match '^ok').Count -gt 0 -and @($lines -match '^FAULT').Count -eq 0) "it starts from there: $(@($lines -match '^ok').Count) screens and dialogs, $(@($lines -match '^FAULT').Count) faults"
    $lines -match '^FAULT' | Select-Object -First 5
    "      last: $($lines[-1])"
}
"$faults faults"; exit [int]($faults -gt 0)
