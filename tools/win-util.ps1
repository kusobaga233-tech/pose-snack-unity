# win-util.ps1 - Win32 helpers for driving the Tuanjie/Unity editor window.
# Load with:  $w = [scriptblock]::Create((Get-Content .\tools\win-util.ps1 -Raw)); & $w
# ASCII only, Windows PowerShell 5.1.

Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Text;

public class WinU {
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, uint data, IntPtr extra);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);

    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
}
"@

$script:EditorProcName = 'Tuanjie'

function Get-EditorHwnd {
    $p = Get-Process -Name $script:EditorProcName -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
    if (-not $p) { throw 'editor process not found' }
    return $p.MainWindowHandle
}

function Get-EditorRect {
    $h = Get-EditorHwnd
    $r = New-Object WinU+RECT
    [void][WinU]::GetWindowRect($h, [ref]$r)
    $c = New-Object WinU+RECT
    [void][WinU]::GetClientRect($h, [ref]$c)
    [pscustomobject]@{
        Hwnd   = $h
        X      = $r.Left
        Y      = $r.Top
        Width  = $r.Right - $r.Left
        Height = $r.Bottom - $r.Top
        ClientW = $c.Right - $c.Left
        ClientH = $c.Bottom - $c.Top
        ChromeW = ($r.Right - $r.Left) - ($c.Right - $c.Left)
        ChromeH = ($r.Bottom - $r.Top) - ($c.Bottom - $c.Top)
        Maximized = [WinU]::IsZoomed($h)
    }
}

# cx/cy are the OUTER window size; no Z-order change, no activation.
function Set-EditorRect {
    param([int]$X, [int]$Y, [int]$Width, [int]$Height)
    $h = Get-EditorHwnd
    $SWP_NOZORDER = 0x0004
    $SWP_NOACTIVATE = 0x0010
    $ok = [WinU]::SetWindowPos($h, [IntPtr]::Zero, $X, $Y, $Width, $Height, ($SWP_NOZORDER -bor $SWP_NOACTIVATE))
    return $ok
}

function Set-EditorClientSize {
    param([int]$X, [int]$Y, [int]$ClientW, [int]$ClientH)
    $r = Get-EditorRect
    return (Set-EditorRect -X $X -Y $Y -Width ($ClientW + $r.ChromeW) -Height ($ClientH + $r.ChromeH))
}

function Set-EditorForeground {
    $h = Get-EditorHwnd
    [void][WinU]::ShowWindow($h, 9)   # SW_RESTORE
    [void][WinU]::SetForegroundWindow($h)
    Start-Sleep -Milliseconds 250
    return ([WinU]::GetForegroundWindow() -eq $h)
}

function Invoke-ScreenClick {
    param([int]$X, [int]$Y, [int]$Count = 1, [int]$PauseMs = 120)
    [void][WinU]::SetCursorPos($X, $Y)
    Start-Sleep -Milliseconds 120
    for ($i = 0; $i -lt $Count; $i++) {
        [WinU]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero)   # LEFTDOWN
        Start-Sleep -Milliseconds 40
        [WinU]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero)   # LEFTUP
        if ($i -lt ($Count - 1)) { Start-Sleep -Milliseconds $PauseMs }
    }
}

function Save-DesktopShot {
    param([string]$Path, [int]$X, [int]$Y, [int]$W, [int]$H)
    Add-Type -AssemblyName System.Drawing
    $bmp = New-Object System.Drawing.Bitmap $W, $H
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($X, $Y, 0, 0, (New-Object System.Drawing.Size $W, $H))
    $g.Dispose()
    $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return $Path
}
