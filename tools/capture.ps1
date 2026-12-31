<#
.SYNOPSIS
    Opens the PbiQuality window, walks through navigation pages and saves a screenshot of each one.

.DESCRIPTION
    Used by the main session and by the qa-tester agent to look at the real UI.
    It only clicks navigation items (left menu); it never clicks action buttons, so it never writes to the model.
    The app connects to the Power BI Desktop that is open (read-only), or shows its own "not found" screen.

    Launched from inside a packaged app (such as the Claude desktop app), %LOCALAPPDATA% is redirected to that
    package's folder: snapshots and backups written by this run do not show up in Explorer at the usual place.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\capture.ps1 -Pages 'Formatar DAX','Medidas'
#>
param(
    # Navigation items to open, in order (their visible names).
    [string[]]$Pages = @('Visão geral', 'Tabelas', 'Medidas', 'Relacionamentos', 'Segurança', 'Regras', 'Não usados', 'Formatar DAX', 'Formato e descrição'),
    # Executable to open. Default: the Debug build (run `dotnet build` first).
    [string]$Exe = (Join-Path $PSScriptRoot '..\src\PbiQuality.App\bin\Debug\net10.0-windows\PbiQuality.exe'),
    # Folder for the PNG files. Default: artifacts\qa\<date-time> (ignored by git).
    [string]$OutDir = (Join-Path $PSScriptRoot ('..\artifacts\qa\' + (Get-Date -Format 'yyyy-MM-dd_HHmmss'))),
    # Optional regex: after the screenshots, list UI elements whose name matches it (layout debugging).
    [string]$Probe,
    # Size of the window, in the units of the screen design (96 dpi); 0 leaves the one it opens with. The smallest is 960 x 640.
    [int]$Width = 0,
    [int]$Height = 0
)
$ErrorActionPreference = 'Stop'
if (-not (Test-Path $Exe)) { throw "Executável não encontrado: $Exe. Rode 'dotnet build' antes." }

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class CaptureWin32 {
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int t, int f);
  [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(int f, int x, int y, int d, int e);
  [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr c);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
}
"@

# Per-monitor DPI aware: UI Automation bounds, SetCursorPos and GetWindowRect then all use physical pixels.
# Without it, on a scaled monitor (125 %, 150 %) the click lands beside the menu item and the page never changes.
try { if (-not [CaptureWin32]::SetProcessDpiAwarenessContext([IntPtr]-4)) { [CaptureWin32]::SetProcessDPIAware() | Out-Null } }
catch { [CaptureWin32]::SetProcessDPIAware() | Out-Null } # before Windows 10 1703

# With -File, -Pages 'A','B' arrives as one string "A,B": split it (no page name has a comma).
$Pages = @($Pages | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })

New-Item -ItemType Directory -Force $OutDir | Out-Null

$p = Start-Process $Exe -PassThru
try {
    $deadline = (Get-Date).AddSeconds(30)
    while ($p.MainWindowHandle -eq 0 -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 300; $p.Refresh() }
    $h = $p.MainWindowHandle
    if ($h -eq 0) { throw 'A janela do PbiQuality não abriu em 30 s.' }
    $root = [Windows.Automation.AutomationElement]::FromHandle($h)

    function Save-Shot([string]$name) {
        [CaptureWin32]::ShowWindow($h, 9) | Out-Null; [CaptureWin32]::SetForegroundWindow($h) | Out-Null
        Start-Sleep -Milliseconds 700
        $r = New-Object CaptureWin32+RECT; [CaptureWin32]::GetWindowRect($h, [ref]$r) | Out-Null
        $bmp = New-Object Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
        $g = [Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($r.L, $r.T, 0, 0, $bmp.Size); $g.Dispose()
        $file = Join-Path $OutDir "$name.png"; $bmp.Save($file); $bmp.Dispose(); $file
    }

    # Wait until the navigation is visible (model loaded) or 40 s; otherwise capture whatever screen is shown.
    $cond = New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty, 'Tabelas')
    $deadline = (Get-Date).AddSeconds(40)
    do { Start-Sleep -Milliseconds 500; $nav = $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $cond) }
    while (-not $nav -and (Get-Date) -lt $deadline)
    if ($Width -gt 0 -and $Height -gt 0) {
        $scale = [CaptureWin32]::GetDpiForWindow($h) / 96
        [CaptureWin32]::SetWindowPos($h, [IntPtr]::Zero, 40, 20, [int]($Width * $scale), [int]($Height * $scale), 4) | Out-Null
    }
    Start-Sleep -Seconds 1
    if (-not $nav) { 'Navegação não apareceu (sem modelo?): capturando a tela atual.'; Save-Shot '00-tela-inicial'; return }

    $i = 0
    foreach ($page in $Pages) {
        $i++
        $c = New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty, $page)
        # Only navigation items: never buttons.
        $el = $root.FindAll([Windows.Automation.TreeScope]::Descendants, $c) |
            Where-Object { $_.Current.ClassName -in 'ItemsControlItem', 'NavigationViewItem' } | Select-Object -First 1
        if ($el) {
            [CaptureWin32]::SetForegroundWindow($h) | Out-Null; Start-Sleep -Milliseconds 200
            $b = $el.Current.BoundingRectangle
            [CaptureWin32]::SetCursorPos([int]($b.X + $b.Width / 2), [int]($b.Y + $b.Height / 2)) | Out-Null
            [CaptureWin32]::mouse_event(2, 0, 0, 0, 0); [CaptureWin32]::mouse_event(4, 0, 0, 0, 0)
            Start-Sleep -Milliseconds 1200
        }
        else { "Página não encontrada na navegação: $page" }
        Save-Shot ('{0:D2}-{1}' -f $i, ($page -replace '[^\w]', '_'))
    }

    if ($Probe) {
        foreach ($e in $root.FindAll([Windows.Automation.TreeScope]::Descendants, [Windows.Automation.Condition]::TrueCondition)) {
            $n = $e.Current.Name
            if ($n -match $Probe) { '{0} | {1} | {2} | offscreen={3}' -f $e.Current.ControlType.ProgrammaticName, $n, $e.Current.BoundingRectangle, $e.Current.IsOffscreen }
        }
    }
}
finally {
    # Close only the window this script opened.
    if (-not $p.HasExited) { $p.CloseMainWindow() | Out-Null; Start-Sleep 1; if (-not $p.HasExited) { $p.Kill() } }
}
