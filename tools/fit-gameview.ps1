# fit-gameview.ps1 - resize the editor window until the Unity Game View pane (the
# PlayModeView render size, which ScreenCapture reports) is exactly TargetW x TargetH.
#
# Measures by asking the MCP bridge for a 1x screenshot written straight into
# art-bake/screenshots (no base64 transfer) and reading the PNG IHDR.
#
# Usage:
#   . ([scriptblock]::Create((Get-Content .\tools\fit-gameview.ps1 -Raw)))
#   Fit-GameView -TargetW 960 -TargetH 540
param(
    [int]$TargetW = 960,
    [int]$TargetH = 540,
    [int]$MaxIter = 6,
    [int]$X = 0,
    [int]$Y = 0,
    [string]$ProbeFolder = 'art-bake/screenshots',
    [string]$ProbeName = '_probe.png'
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Net.Http
Add-Type -TypeDefinition @"
using System; using System.Runtime.InteropServices;
public class FW {
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
}
"@

function FW-Hwnd {
    $p = Get-Process -Name 'Tuanjie' -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
    if (-not $p) { throw 'editor process not found' }
    return $p.MainWindowHandle
}

function FW-Rect {
    $h = FW-Hwnd
    if ([FW]::IsIconic($h)) { [void][FW]::ShowWindow($h, 9); Start-Sleep -Milliseconds 400 }
    $r = New-Object FW+RECT; [void][FW]::GetWindowRect($h, [ref]$r)
    $c = New-Object FW+RECT; [void][FW]::GetClientRect($h, [ref]$c)
    [pscustomobject]@{
        Hwnd = $h; X = $r.Left; Y = $r.Top
        Width = $r.Right - $r.Left; Height = $r.Bottom - $r.Top
        ClientW = $c.Right - $c.Left; ClientH = $c.Bottom - $c.Top
        ChromeW = ($r.Right - $r.Left) - ($c.Right - $c.Left)
        ChromeH = ($r.Bottom - $r.Top) - ($c.Bottom - $c.Top)
    }
}

function FW-SetClient {
    param([int]$Cx, [int]$Cy, [int]$ClientW, [int]$ClientH)
    $r = FW-Rect
    # SWP_NOSENDCHANGING is what lets the window exceed the desktop 'max track size'
    # (without it Windows/Unity clamp to virtual-screen + border).
    $SWP_NOZORDER = 0x0004; $SWP_NOACTIVATE = 0x0010; $SWP_NOSENDCHANGING = 0x0400
    [void][FW]::SetWindowPos($r.Hwnd, [IntPtr]::Zero, $Cx, $Cy, ($ClientW + $r.ChromeW), ($ClientH + $r.ChromeH), ($SWP_NOZORDER -bor $SWP_NOACTIVATE -bor $SWP_NOSENDCHANGING))
    Start-Sleep -Milliseconds 1100
    return (FW-Rect)
}

function Get-PngWh {
    param([string]$Path)
    $b = [System.IO.File]::ReadAllBytes($Path)
    if ($b.Length -lt 24) { return $null }
    if (-not ($b[12] -eq 0x49 -and $b[13] -eq 0x48 -and $b[14] -eq 0x44 -and $b[15] -eq 0x52)) { return $null }
    $w = ([int]$b[16] -shl 24) -bor ([int]$b[17] -shl 16) -bor ([int]$b[18] -shl 8) -bor [int]$b[19]
    $h = ([int]$b[20] -shl 24) -bor ([int]$b[21] -shl 16) -bor ([int]$b[22] -shl 8) -bor [int]$b[23]
    return [pscustomobject]@{ W = $w; H = $h }
}

# --- minimal MCP client (own copy so this script is standalone) ---
$script:McpUrl = 'http://127.0.0.1:8080/mcp'
$script:Sid = $null
$script:Proto = $null
$script:Http = $null
function Mcp-Init { $script:Http = New-Object System.Net.Http.HttpClient; $script:Http.Timeout = [TimeSpan]::FromSeconds(180) }
function Mcp-Rpc {
    param([string]$M, $Params, [int]$Id)
    $body = @{ jsonrpc = '2.0'; method = $M }
    if ($null -ne $Params) { $body['params'] = $Params }
    if ($Id -ge 0) { $body['id'] = $Id }
    $json = $body | ConvertTo-Json -Depth 30 -Compress
    $req = New-Object System.Net.Http.HttpRequestMessage ([System.Net.Http.HttpMethod]::Post), $script:McpUrl
    $req.Content = New-Object System.Net.Http.StringContent ($json, [System.Text.Encoding]::UTF8, 'application/json')
    $req.Headers.Accept.Clear()
    [void]$req.Headers.Accept.ParseAdd('application/json'); [void]$req.Headers.Accept.ParseAdd('text/event-stream')
    if ($script:Sid) { [void]$req.Headers.TryAddWithoutValidation('Mcp-Session-Id', $script:Sid) }
    if ($script:Proto) { [void]$req.Headers.TryAddWithoutValidation('Mcp-Protocol-Version', $script:Proto) }
    $resp = $script:Http.SendAsync($req, [System.Net.Http.HttpCompletionOption]::ResponseHeadersRead).GetAwaiter().GetResult()
    [System.Collections.Generic.IEnumerable[string]]$sv = $null
    if ($resp.Headers.TryGetValues('Mcp-Session-Id', [ref]$sv)) { $script:Sid = ($sv | Select-Object -First 1) }
    $txt = $resp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
    $resp.Dispose()
    return $txt
}
function Mcp-Parse {
    param([string]$Text)
    $t = $Text.Trim()
    if ($t.StartsWith('{')) { try { return ($t | ConvertFrom-Json) } catch { } }
    $evs = @(); $cur = @()
    foreach ($line in ($Text -split "`r?`n")) {
        if ($line -like 'data:*') { $cur += $line.Substring(5).TrimStart() }
        elseif ([string]::IsNullOrWhiteSpace($line)) { if ($cur.Count -gt 0) { $evs += ($cur -join "`n"); $cur = @() } }
    }
    if ($cur.Count -gt 0) { $evs += ($cur -join "`n") }
    for ($i = $evs.Count - 1; $i -ge 0; $i--) { $e = $evs[$i].Trim(); if ($e.StartsWith('{')) { try { return ($e | ConvertFrom-Json) } catch { } } }
    return $null
}
function Mcp-Tool {
    param([string]$Tool, [hashtable]$Arguments)
    $r = Mcp-Parse (Mcp-Rpc -M 'tools/call' -Params @{ name = $Tool; arguments = $Arguments } -Id 2)
    if ($null -eq $r) { return $null }
    $sc = $r.result.structuredContent
    if ($null -ne $sc) { return $sc }
    $txt = $r.result.content | Where-Object { $_.type -eq 'text' } | Select-Object -First 1
    if ($txt) { return ($txt.text | ConvertFrom-Json) }
    return $null
}

function Fit-GameView {
    param([int]$TargetWidth = $TargetW, [int]$TargetHeight = $TargetH, [int]$Iterations = $MaxIter)

    Mcp-Init
    [void](Mcp-Parse (Mcp-Rpc -M 'initialize' -Params @{ protocolVersion = '2025-06-18'; capabilities = @{}; clientInfo = @{ name = 'fit'; version = '1.0' } } -Id 1))
    [void](Mcp-Rpc -M 'notifications/initialized' -Params $null -Id -1)

    $root = (Get-Location).Path
    $probePath = Join-Path (Join-Path $root $ProbeFolder) $ProbeName

    # slope estimates (pane px per client px) from earlier measurements; refined below
    $aW = 0.5757; $aH = 0.5920
    $cw = 1392; $ch = 624
    $pw = 799; $ph = 299
    $cwPrev = $cw; $chPrev = $ch

    for ($i = 1; $i -le $Iterations; $i++) {
        # solve for the client size that should hit the target
        $cw = [int][Math]::Round($cw + ($TargetWidth - $pw) / $aW)
        $ch = [int][Math]::Round($ch + ($TargetHeight - $ph) / $aH)
        if ($cw -lt 400) { $cw = 400 }
        if ($ch -lt 300) { $ch = 300 }
        $r = FW-SetClient -Cx $X -Cy $Y -ClientW $cw -ClientH $ch
        Write-Output ("iter {0}: client {1}x{2} -> win {3}x{4}" -f $i, $r.ClientW, $r.ClientH, $r.Width, $r.Height)
        $cw = $r.ClientW; $ch = $r.ClientH

        if (Test-Path $probePath) { Remove-Item $probePath -Force }
        $res = Mcp-Tool 'manage_camera' @{
            action             = 'screenshot'
            screenshot_super_size = 1
            include_image      = $false
            capture_source     = 'game_view'
            output_folder      = $ProbeFolder
            screenshot_file_name = $ProbeName
        }
        $deadline = (Get-Date).AddSeconds(25)
        while (-not (Test-Path $probePath) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 400 }
        if (-not (Test-Path $probePath)) {
            Write-Output ("iter {0}: PROBE MISSING (tool said: {1})" -f $i, $res.message)
            return $null
        }
        Start-Sleep -Milliseconds 250
        $wh = Get-PngWh $probePath
        Write-Output ("iter {0}: pane {1}x{2} (target {3}x{4})" -f $i, $wh.W, $wh.H, $TargetWidth, $TargetHeight)

        # refine slopes with the observed response
        if ([Math]::Abs($wh.W - $pw) -ge 20) { $aW = [Math]::Max(0.3, [Math]::Min(0.95, ($wh.W - $pw) / [double]($cw - $cwPrev))) }
        $cwPrev = $cw
        if ([Math]::Abs($wh.H - $ph) -ge 12) { $aH = [Math]::Max(0.3, [Math]::Min(0.95, ($wh.H - $ph) / [double]($ch - $chPrev))) }
        $chPrev = $ch
        $pw = $wh.W; $ph = $wh.H

        if ($pw -eq $TargetWidth -and $ph -eq $TargetHeight) {
            Write-Output ("OK: pane is exactly {0}x{1} at client {2}x{3}" -f $pw, $ph, $cw, $ch)
            return [pscustomobject]@{ ClientW = $cw; ClientH = $ch; PaneW = $pw; PaneH = $ph; Hit = $true }
        }
    }
    return [pscustomobject]@{ ClientW = $cw; ClientH = $ch; PaneW = $pw; PaneH = $ph; Hit = $false }
}
