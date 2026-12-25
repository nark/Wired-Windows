<#
Pictures of the windows of Wired as Windows shows them, for the website: light and dark, English and French, with invented
servers. Made for the machines of GitHub (.github/workflows/captures.yml), which are thrown away afterwards: it changes the size
of the screen, its scale and the theme of the session, and gives nothing back. It refuses to run without -ChangeThisComputer.

    powershell -ExecutionPolicy Bypass -File Scripts\captures.ps1 -Program C:\folder\Wired.exe -Out C:\pictures -ChangeThisComputer

-Program: a build with the checks (-p:Pictures=true). The library is not needed.
#>
param([Parameter(Mandatory)] [string] $Program, [Parameter(Mandatory)] [string] $Out, [int] $Scale = 200, [switch] $ChangeThisComputer)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2
if (-not $ChangeThisComputer) { Write-Host 'captures: this changes the screen and the theme of the session: add -ChangeThisComputer on a machine made for that'; exit 1 }
if (Test-Path $Out) { Write-Host "captures: $Out exists already"; exit 1 }
New-Item -ItemType Directory $Out | Out-Null

Add-Type -TypeDefinition @'
using System; using System.Collections.Generic; using System.Runtime.InteropServices;
public static class Screen {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct Mode {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; public short Spec, Driver, Size, Extra; public int Fields;
        public int X, Y, Turn, Fixed; public short Color, Duplex, YRes, TrueType, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form; public short Pixels; public int Bits, Width, Height, Flags, Frequency, a, b, c, d, e, f, g, h; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string device, int number, ref Mode mode);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettings(ref Mode mode, int flags);
    static Mode New() { var mode = new Mode(); mode.Size = (short)Marshal.SizeOf(typeof(Mode)); return mode; }
    public static string Now() { var mode = New(); EnumDisplaySettings(null, -1, ref mode); return mode.Width + "x" + mode.Height; }
    public static string[] All() { var all = new SortedSet<string>(); var mode = New(); for (var n = 0; EnumDisplaySettings(null, n, ref mode); n++) all.Add(mode.Width.ToString("00000") + "x" + mode.Height); var list = new string[all.Count]; all.CopyTo(list); return list; }
    public static int Set(int width, int height) { var mode = New(); for (var n = 0; EnumDisplaySettings(null, n, ref mode); n++) if (mode.Width == width && mode.Height == height && mode.Bits == 32) return ChangeDisplaySettings(ref mode, 0); return -99; }

    [StructLayout(LayoutKind.Sequential)] struct Id { public uint Low; public int High; }
    [StructLayout(LayoutKind.Sequential)] struct Head { public int Type, Size; public Id Adapter; public uint Source; }
    [StructLayout(LayoutKind.Sequential)] struct Ask { public Head Head; public int Least, Now, Most; }
    [StructLayout(LayoutKind.Sequential)] struct Give { public Head Head; public int Relative; }
    [StructLayout(LayoutKind.Sequential, Size = 72)] struct Way { public Id Adapter; public uint Source; }
    [StructLayout(LayoutKind.Sequential, Size = 64)] struct Detail { public int Type; }
    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint ways, out uint modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint ways, [Out] Way[] way, ref uint modes, [Out] Detail[] mode, IntPtr topology);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref Ask ask);
    [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo(ref Give give);
    static readonly int[] Steps = { 100, 125, 150, 175, 200, 225, 250, 300, 350, 400, 450, 500 };
    // What the page "Display" of the settings does, for the session as it is: signing out is not possible here.
    public static string SetScale(int wanted) {
        uint ways, modes; var error = GetDisplayConfigBufferSizes(2, out ways, out modes); if (error != 0) return "sizes: error " + error;
        var way = new Way[ways]; error = QueryDisplayConfig(2, ref ways, way, ref modes, new Detail[modes], IntPtr.Zero); if (error != 0 || ways == 0) return "screens: error " + error;
        var ask = new Ask(); ask.Head.Type = -3; ask.Head.Size = Marshal.SizeOf(typeof(Ask)); ask.Head.Adapter = way[0].Adapter; ask.Head.Source = way[0].Source;
        error = DisplayConfigGetDeviceInfo(ref ask); if (error != 0) return "scales: error " + error;
        var usual = -ask.Least; var most = Math.Min(usual + ask.Most, Steps.Length - 1); var step = Math.Min(Math.Max(Array.IndexOf(Steps, wanted), 0), most);
        var give = new Give(); give.Head = ask.Head; give.Head.Type = -4; give.Head.Size = Marshal.SizeOf(typeof(Give)); give.Relative = step - usual;
        error = DisplayConfigSetDeviceInfo(ref give); return "asked " + wanted + " %, the most is " + Steps[most] + " %, set " + Steps[step] + " %, error " + error; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr w, string l, uint flags, uint time, out IntPtr result);
    public static void ThemeChanged() { IntPtr result; SendMessageTimeout((IntPtr)0xFFFF, 0x1A, IntPtr.Zero, "ImmersiveColorSet", 2, 2000, out result); }
}
'@
"session $((Get-Process -Id $PID).SessionId), $([Environment]::OSVersion.Version), screen $([Screen]::Now())"
$modes = [Screen]::All(); "sizes: $($modes -join ' ')"
$best = $modes | ForEach-Object { , @([int]$_.Split('x')[0], [int]$_.Split('x')[1]) } | Where-Object { $_[0] -le 3840 } | Sort-Object { $_[0] * $_[1] } | Select-Object -Last 1
if ($best) { "set to $($best -join 'x'): $([Screen]::Set($best[0], $best[1]))"; Start-Sleep 3 }
"scale: $([Screen]::SetScale($Scale))"; Start-Sleep 3
"screen now $([Screen]::Now())"

$themes = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
New-Item $themes -Force | Out-Null
$faults = 0
foreach ($theme in 'light', 'dark') {
    foreach ($name in 'AppsUseLightTheme', 'SystemUsesLightTheme') { Set-ItemProperty $themes $name ([int]($theme -eq 'light')) -Type DWord }
    Set-ItemProperty $themes 'EnableTransparency' 1 -Type DWord
    [Screen]::ThemeChanged(); Start-Sleep 2
    foreach ($language in 'en', 'fr') {
        $folder = Join-Path $Out "$language-$theme"
        $start = New-Object Diagnostics.ProcessStartInfo $Program, "--demo --captures `"$folder`" --language $language"
        $start.UseShellExecute = $false
        $process = [Diagnostics.Process]::Start($start)
        if (-not $process.WaitForExit(180000)) { $process.Kill(); "$language $theme`: stopped after three minutes" }
        $log = Join-Path $folder 'captures.txt'
        $lines = @(if (Test-Path $log) { Get-Content $log -Encoding UTF8 })
        "== $language $theme"; $lines
        if (-not $lines -or $lines[-1] -ne 'end') { $faults++ }
    }
}
"$faults faults"; exit [int]($faults -gt 0)
