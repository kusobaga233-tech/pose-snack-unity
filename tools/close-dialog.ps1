# List / dismiss modal dialogs of the Tuanjie editor.
#
# Why: once the editor shows a modal dialog (save prompt, compile-error prompt, import confirm),
# its message loop is blocked and MCP refresh/build silently do nothing -- symptom: source changed
# but Assembly-CSharp.dll never updates.
#
# Usage (ASCII-only file: PS 5.1 reads BOM-less .ps1 as ANSI, so non-ASCII breaks parsing):
#   powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools\close-dialog.ps1
#   powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools\close-dialog.ps1 -Click
#   powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools\close-dialog.ps1 -Click -ButtonText "OK"
#
# Only windows that belong to the Tuanjie process are touched.

param(
    [switch]$Click,
    [string]$ButtonText = ""
)

$ErrorActionPreference = "Stop"

Add-Type -TypeDefinition @"
using System;
using System.Text;
using System.Runtime.InteropServices;

public class WinApi
{
    public delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr hWnd, EnumProc cb, IntPtr lParam);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);

    public const uint BM_CLICK = 0x00F5;

    public static string ClassOf(IntPtr h)
    {
        StringBuilder sb = new StringBuilder(256);
        GetClassName(h, sb, sb.Capacity);
        return sb.ToString();
    }

    public static string TextOf(IntPtr h)
    {
        StringBuilder sb = new StringBuilder(1024);
        GetWindowText(h, sb, sb.Capacity);
        return sb.ToString();
    }
}
"@

$proc = Get-Process Tuanjie -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $proc) { Write-Host "Tuanjie is not running"; exit 2 }
$targetPid = [uint32]$proc.Id
Write-Host ("Tuanjie pid={0}" -f $targetPid)

$windows = New-Object System.Collections.Generic.List[object]
$cb = [WinApi+EnumProc]{
    param($hWnd, $lParam)
    $p = [uint32]0
    [WinApi]::GetWindowThreadProcessId($hWnd, [ref]$p) | Out-Null
    if ($p -eq $targetPid) {
        $windows.Add([pscustomobject]@{
            Handle  = $hWnd
            Class   = [WinApi]::ClassOf($hWnd)
            Text    = [WinApi]::TextOf($hWnd)
            Visible = [WinApi]::IsWindowVisible($hWnd)
        })
    }
    return $true
}
[WinApi]::EnumWindows($cb, [IntPtr]::Zero) | Out-Null

# Modal dialogs are usually class #32770.
$dialogs = @($windows | Where-Object { $_.Class -eq '#32770' -and $_.Visible })
if ($dialogs.Count -eq 0) {
    $visible = @($windows | Where-Object { $_.Visible -and $_.Text })
    if ($visible.Count -le 1) { Write-Host "no dialog"; exit 0 }
    Write-Host "no #32770 dialog; visible windows:"
    $visible | ForEach-Object { Write-Host ("  [{0}] {1}  '{2}'" -f $_.Handle, $_.Class, $_.Text) }
    exit 0
}

# U+786E U+5B9A = OK (zh), U+662F = Yes (zh), U+7EE7 U+7EED = Continue (zh)
# U+5173 U+95ED = Close (zh), U+5173 U+95ED = Close
$zhOk       = [string]([char]0x786E) + [char]0x5B9A
$zhYes      = [string]([char]0x662F)
$zhContinue = [string]([char]0x7EE7) + [char]0x7EED
$zhClose    = [string]([char]0x5173) + [char]0x95ED

foreach ($d in $dialogs) {
    Write-Host ("dialog [{0}] '{1}'" -f $d.Handle, $d.Text)

    $buttons = New-Object System.Collections.Generic.List[object]
    $cb2 = [WinApi+EnumProc]{
        param($hChild, $lParam)
        $cls = [WinApi]::ClassOf($hChild)
        $txt = [WinApi]::TextOf($hChild)
        if ($cls -eq 'Button' -and $txt) {
            $buttons.Add([pscustomobject]@{ Handle = $hChild; Text = $txt })
        }
        return $true
    }
    [WinApi]::EnumChildWindows($d.Handle, $cb2, [IntPtr]::Zero) | Out-Null

    $buttons | ForEach-Object { Write-Host ("  button [{0}] '{1}'" -f $_.Handle, $_.Text) }

    if (-not $Click) { continue }

    $want = @($zhOk, 'OK', $zhYes, 'Yes', $zhContinue, $zhClose, 'Close')
    if ($ButtonText) { $want = @($ButtonText) }

    $hit = $null
    foreach ($w in $want) {
        $hit = $buttons | Where-Object { $_.Text -eq $w } | Select-Object -First 1
        if ($hit) { break }
    }
    if (-not $hit) { $hit = $buttons | Select-Object -Last 1 }

    if ($hit) {
        [WinApi]::SendMessage($hit.Handle, [WinApi]::BM_CLICK, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
        Write-Host ("clicked: '{0}'" -f $hit.Text)
    } else {
        Write-Host "no clickable button found"
    }
}
