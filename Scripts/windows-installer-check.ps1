<#
Installs, repairs, updates and uninstalls Wired with a real installer, silently, and says what is there after each step.
Written for Windows PowerShell 5.1.

    powershell -ExecutionPolicy Bypass -File Scripts\windows-installer-check.ps1 -Installer C:\folder\Wired-...-setup.exe -Log C:\logs

For the machines of GitHub, or another one where Wired is not installed: it refuses to run where it is. It never starts
Wired, and leaves nothing but the data of Wired, which it does not touch. What it cannot see: the windows of the installer.
#>
param([Parameter(Mandatory)] [string] $Installer, [Parameter(Mandatory)] [string] $Log)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2
$programs = Join-Path $env:LOCALAPPDATA 'Programs'
$app = Join-Path $programs 'Wired'; $before = Join-Path $programs 'Wired.before'; $data = Join-Path $env:LOCALAPPDATA 'Wired'
$link = Join-Path ([Environment]::GetFolderPath('Programs')) 'Wired.lnk'
$place = 'HKCU:\Software\Read-Write\Wired'
$entry = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\fr.read-write.Wired_is1'
foreach ($there in $app, $before, $entry, $place, $link) { if (Test-Path $there) { Write-Host "windows-installer-check: Wired is installed here already ($there). Nothing was done."; exit 1 } }
New-Item -ItemType Directory -Force $Log | Out-Null
$script:faults = 0
function Say([bool] $isGood, [string] $what) { if (-not $isGood) { $script:faults++ }; "{0} {1}" -f $(if ($isGood) { 'ok   ' } else { 'FAULT' }), $what }
function Run([string] $program, [string] $name, [string[]] $more = @()) {
    $process = Start-Process $program -ArgumentList (@('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$Log\$name.log`"") + $more) -PassThru
    $null = $process.Handle
    if (-not $process.WaitForExit(300000)) { $process.Kill(); return 'too long' }
    $process.ExitCode
}
function Sums { $all = @{}; if (Test-Path $app) { Get-ChildItem $app -Recurse -File | Where-Object { $_.Name -notlike 'unins*' } | ForEach-Object { $all[$_.FullName.Substring($app.Length + 1)] = (Get-FileHash -LiteralPath $_.FullName).Hash } }; $all }
function Differences($one, $other) { @($one.Keys | Where-Object { $other[$_] -ne $one[$_] }) + @($other.Keys | Where-Object { -not $one.ContainsKey($_) }) }
function Get-Kept { if (Test-Path $data) { (Get-ChildItem $data -Recurse -File | ForEach-Object { "$($_.FullName) $($_.Length) $($_.LastWriteTimeUtc.Ticks)" }) -join "`n" } else { '' } }
$kept = Get-Kept

# 1. New
$started = Get-Date; $code = Run $Installer 'install'
$whole = Sums
Say ($code -eq 0 -and $whole.Count -gt 200 -and $whole.ContainsKey('Wired.exe')) ("installed in {0:N0} s: {1} files, code {2}" -f ((Get-Date) - $started).TotalSeconds, $whole.Count, $code)
$listed = [IO.File]::ReadAllLines("$app\files.txt")
Say (@(Differences $whole (& { $all = @{}; $listed | ForEach-Object { $all[$_] = $whole[$_] }; $all['files.txt'] = $whole['files.txt']; $all })).Count -eq 0) 'the list of the files is that of the files'
$shown = Get-ItemProperty $entry
Say ($shown.DisplayName -eq 'Wired' -and $shown.DisplayVersion -and $shown.Publisher -eq 'Read-Write') "in the settings of Windows: $($shown.DisplayName) $($shown.DisplayVersion), $($shown.Publisher)"
Say ((Get-ItemProperty $place).InstalledIn -eq $app) 'Wired can tell that it was installed'
$target = (New-Object -ComObject WScript.Shell).CreateShortcut($link)
Say ($target.TargetPath -eq "$app\Wired.exe") 'the Start menu leads to it'
Say (-not (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -ErrorAction SilentlyContinue | Where-Object { "$_" -match 'Wired\.exe' })) 'nothing starts with Windows'
Say (@(Get-ChildItem "$app\licenses").Count -gt 10) 'the licences are there'

# 2. Again, over a damaged one, with a file of the user and one of an older version
[IO.File]::WriteAllText("$app\wired.xml", 'damaged'); Remove-Item "$app\swiftCore.dll"
[IO.File]::WriteAllText("$app\mes notes é.txt", 'mine'); New-Item -ItemType Directory "$app\à moi" | Out-Null; [IO.File]::WriteAllText("$app\à moi\b.txt", 'mine')
[IO.File]::WriteAllText("$app\former.dll", 'old'); [IO.File]::AppendAllText("$app\files.txt", "former.dll`r`n")
$code = Run $Installer 'repair'
$now = Sums
$mine = @($now.Keys | Where-Object { -not $whole.ContainsKey($_) } | Sort-Object)
Say ($code -eq 0 -and @($whole.Keys | Where-Object { $now[$_] -ne $whole[$_] }).Count -eq 0) "installed again over a damaged one: whole, code $code"
Say (($mine -join '|') -eq (@("mes notes é.txt", "à moi\b.txt" | Sort-Object) -join '|')) "what the user had put there is kept, what is no longer of Wired is gone: $($mine -join ', ')"
Say (-not (Test-Path $before)) 'nothing is left beside'

# 3. It must fail, and change nothing
$held = [IO.File]::Open("$app\Wired.dll", 'Open', 'Read', 'Read')
try { $code = Run $Installer 'held' } finally { $held.Close() }
Say ($code -ne 0 -and @(Differences $now (Sums)).Count -eq 0 -and -not (Test-Path $before)) "a file is in use: refused with code $code, nothing changed"
$mutex = New-Object Threading.Mutex $false, 'Local\fr.read-write.Wired.running'
try { $code = Run $Installer 'open' } finally { $mutex.Dispose() }
Say ($code -ne 0 -and @(Differences $now (Sums)).Count -eq 0) "Wired is open: refused with code $code, nothing changed"
$mutex = New-Object Threading.Mutex $false, 'Local\fr.read-write.Wired.setup'
try { $code = Run $Installer 'twice' } finally { $mutex.Dispose() }
Say ($code -ne 0 -and @(Differences $now (Sums)).Count -eq 0 -and -not (Test-Path $before)) "another installer is running: refused with code $code, nothing changed"
$build = (Get-ItemProperty $place).Build; Set-ItemProperty $place Build 2000000000 -Type DWord
$code = Run $Installer 'older'; Set-ItemProperty $place Build $build -Type DWord
Say ($code -ne 0 -and @(Differences $now (Sums)).Count -eq 0) "a newer version is there: refused with code $code, nothing changed"

# 4. Stopped in the middle, as by a power cut: the program that installs is ended while it writes
$process = Start-Process $Installer -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$Log\cut.log`"" -PassThru
for ($i = 0; $i -lt 600 -and -not ((Test-Path $before) -and (Test-Path "$app\coreclr.dll")); $i++) { Start-Sleep -Milliseconds 50 }
# The installer works from a copy of itself in the temporary folder. That copy first: the other one ends with it. Where that
# folder is does not count: its name can be written in two ways.
$copies = @(Get-Process | Where-Object { $_.Path -like '*\is-*.tmp\*-setup.tmp' })
$wasWriting = $copies.Count -gt 0 -and -not $process.HasExited
$copies | ForEach-Object { Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue }
if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue }
Start-Sleep -Seconds 1
$wasWriting = $wasWriting -and -not ($copies | Where-Object { Get-Process -Id $_.Id -ErrorAction SilentlyContinue })
$hasProgram = Test-Path "$app\Wired.exe"
Say ($wasWriting -and (Test-Path "$before\Wired.exe") -and -not $hasProgram) "stopped in the middle: the former version is whole beside, and nothing starts from the incomplete folder"
$code = Run $Installer 'after the cut'
Say ($code -eq 0 -and @(Differences $now (Sums)).Count -eq 0 -and -not (Test-Path $before)) "the installer started again puts everything right, the files of the user too: code $code"

# 5. Uninstalled
$code = Run "$app\unins000.exe" 'uninstall'
for ($i = 0; $i -lt 100 -and (Test-Path "$app\unins000.exe"); $i++) { Start-Sleep -Milliseconds 200 }
$left = @(Get-ChildItem $app -Recurse -File -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName.Substring($app.Length + 1) } | Sort-Object)
Say ($code -eq 0 -and ($left -join '|') -eq ($mine -join '|')) "uninstalled: only the files of the user are left: $($left -join ', ')"
Say (-not (Test-Path $entry) -and -not (Test-Path $place) -and -not (Test-Path $link)) 'neither in the settings of Windows, nor in the Start menu'
Say (-not (Test-Path 'HKCU:\Software\Classes\AppUserModelId\fr.read-write.Wired')) 'nor among the names of the notifications'
Say (-not (Test-Path 'HKCU:\Software\Read-Write')) 'nothing of Wired is left in the registry'
Say ((Get-Kept) -eq $kept) 'the data of Wired was not touched'
if (($left -join '|') -eq ($mine -join '|') -and (Test-Path $app)) { Remove-Item -LiteralPath $app -Recurse }
"$script:faults faults"
exit $(if ($script:faults) { 1 } else { 0 })
