# mcp-shot.ps1 - small MCP Streamable HTTP client for MCP for Unity.
# Pure Windows PowerShell 5.1, no modules, ASCII only.
#
# Exit codes:
#   0  success
#   1  usage / bad arguments
#   2  bridge not reachable (no TCP listener)
#   3  transport / HTTP / protocol failure
#   4  JSON-RPC error returned by the server
#   5  tool error, or no image in the tool response
#   6  invalid PNG payload or file write failure
#
# Examples:
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\mcp-shot.ps1 -ListTools
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\mcp-shot.ps1
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\mcp-shot.ps1 -Out C:\tmp\shot.png -MaxResolution 1920
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\mcp-shot.ps1 -CameraName "Main Camera"
#
# Notes:
# - Streamable HTTP needs: Content-Type: application/json and
#   Accept: application/json, text/event-stream.
# - The initialize response carries Mcp-Session-Id; every later request echoes it.
# - Responses may be plain JSON or SSE; both are parsed.
# - The MCP server usually lifts data.imageBase64 out of the JSON text and
#   returns it as an MCP image content block (type=image, mimeType=image/png).
#   The client reads that block first, then falls back to data.imageBase64 and
#   finally to the PNG the Unity tool saved under the project folder.
# - The default tool is manage_camera with action=screenshot. The capture
#   parameters (capture_source / include_image / max_resolution) are consumed by
#   ManageScene, which ManageCamera delegates to for the screenshot action.
# - Omit -CameraName to let Unity use its ScreenCapture composite path
#   (captures Screen Space Overlay UI when the editor is in Play mode).

[CmdletBinding()]
param(
    [switch]$ListTools,
    [string]$Endpoint = 'http://127.0.0.1:8080/mcp',
    [string]$Out = '',
    [string]$Tool = 'manage_camera',
    [string]$Action = 'screenshot',
    [string]$CaptureSource = 'game_view',
    [int]$MaxResolution = 1280,
    [string]$CameraName = '',
    [hashtable]$ExtraParams = @{},
    [int]$TimeoutSec = 60,
    [switch]$FocusEditor,
    [switch]$SkipAction,
    [switch]$ShowData,
    [switch]$WhatIf
)

$ErrorActionPreference = 'Stop'
[System.Net.ServicePointManager]::Expect100Continue = $false

$script:McpUrl = ''
$script:SessionId = ''
$script:ProtocolVersion = ''
$script:NextId = 0

function Stop-Script {
    param([int]$Code, [string]$Message)
    if (-not [string]::IsNullOrWhiteSpace($Message)) {
        Write-Output $Message
    }
    exit $Code
}

function Get-Snippet {
    param([string]$Text, [int]$Length = 300)
    if ([string]::IsNullOrWhiteSpace($Text)) { return '' }
    $oneLine = $Text -replace '\s+', ' '
    if ($oneLine.Length -le $Length) { return $oneLine }
    return $oneLine.Substring(0, $Length) + '...'
}

function Get-Prop {
    param($Node, [string]$Name)
    if ($null -eq $Node) { return $null }
    $prop = $Node.PSObject.Properties[$Name]
    if ($null -ne $prop) { return $prop.Value }
    return $null
}

function Test-TcpPort {
    param([string]$HostName, [int]$Port, [int]$TimeoutMs = 1000)
    $client = New-Object System.Net.Sockets.TcpClient
    try {
        $iar = $client.BeginConnect($HostName, $Port, $null, $null)
        if (-not $iar.AsyncWaitHandle.WaitOne($TimeoutMs, $false)) { return $false }
        $client.EndConnect($iar)
        return $true
    }
    catch {
        return $false
    }
    finally {
        try { $client.Close() } catch { }
    }
}

function Focus-UnityEditor {
    # Unity throttles its main loop while the editor window is in the background.
    # The MCP server's fast-fail gate pings Unity first and gives up after ~6s, so
    # read_console & friends return "ping not answered" unless the editor is focused.
    try {
        if (-not ('MoshWin32' -as [type])) {
            Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public class MoshWin32 {
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int n);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    public delegate bool EnumProc(IntPtr h, IntPtr p);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr p);
    public static IntPtr Find(uint pid, string mustContain) {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, p) => {
            uint owner; GetWindowThreadProcessId(h, out owner);
            if (owner == pid && IsWindowVisible(h)) {
                int len = GetWindowTextLength(h);
                var sb = new StringBuilder(len + 2);
                GetWindowText(h, sb, sb.Capacity);
                string title = sb.ToString();
                if (title.IndexOf(mustContain, StringComparison.OrdinalIgnoreCase) >= 0) { found = h; return false; }
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }
}
'@
        }
        $target = [IntPtr]::Zero
        foreach ($p in @(Get-Process | Where-Object { $_.ProcessName -eq 'Tuanjie' })) {
            $target = [MoshWin32]::Find([uint32]$p.Id, 'Tuanjie Editor')
            if ($target -ne [IntPtr]::Zero) { break }
        }
        if ($target -eq [IntPtr]::Zero) { Write-Output '# focus: editor window not found (continuing)'; return }
        [MoshWin32]::ShowWindow($target, 9) | Out-Null
        $ok = [MoshWin32]::SetForegroundWindow($target)
        Write-Output ('# focus: ' + $(if ($ok) { 'ok' } else { 'refused' }))
        Start-Sleep -Milliseconds 700
    }
    catch {
        Write-Output ('# focus: skipped (' + $_.Exception.Message + ')')
    }
}

function Get-EndpointInfo {
    param([string]$Url)
    $uri = $null
    try {
        $uri = New-Object System.Uri($Url)
    }
    catch {
        Stop-Script 1 ('invalid endpoint URL: ' + $Url)
    }
    if (-not $uri.IsAbsoluteUri) {
        Stop-Script 1 ('endpoint must be absolute: ' + $Url)
    }
    if ($uri.Scheme -ne 'http' -and $uri.Scheme -ne 'https') {
        Stop-Script 1 ('unsupported endpoint scheme: ' + $uri.Scheme)
    }
    return [pscustomobject]@{
        Url    = $Url
        Host   = $uri.Host
        Port   = $uri.Port
        Scheme = $uri.Scheme
    }
}

function Test-TerminalJson {
    param([string]$Text, $ExpectedId)
    if ([string]::IsNullOrWhiteSpace($Text)) { return $false }
    try { $obj = $Text | ConvertFrom-Json } catch { return $false }
    if ($null -eq $obj) { return $false }
    $hasResult = ($null -ne $obj.PSObject.Properties['result'])
    $hasError = ($null -ne $obj.PSObject.Properties['error'])
    if (-not ($hasResult -or $hasError)) { return $false }
    if ($null -eq $ExpectedId) { return $true }
    $idProp = $obj.PSObject.Properties['id']
    if ($null -eq $idProp) { return $false }
    return ([string]$idProp.Value -eq [string]$ExpectedId)
}

function Convert-McpResponse {
    param([string]$Body, [string]$ContentType, $Id)

    $text = $Body.Trim()
    if ($text.Length -eq 0) { return $null }
    if ([int]$text[0] -eq 0xFEFF) { $text = $text.Substring(1) }

    $ctLower = ''
    if (-not [string]::IsNullOrWhiteSpace($ContentType)) { $ctLower = $ContentType.ToLowerInvariant() }
    $isSse = $ctLower.Contains('text/event-stream') -or
             $text.StartsWith('data:') -or
             $text.StartsWith('event:') -or
             $text.StartsWith('id:')

    if (-not $isSse) {
        try {
            return ($text | ConvertFrom-Json)
        }
        catch {
            throw ('invalid JSON response: ' + (Get-Snippet $text 300))
        }
    }

    $objects = New-Object System.Collections.ArrayList
    $blocks = [regex]::Split($text, '(?:\r\n|\n|\r){2,}')
    foreach ($block in $blocks) {
        if ([string]::IsNullOrWhiteSpace($block)) { continue }
        $data = New-Object System.Collections.Generic.List[string]
        foreach ($line in [regex]::Split($block, '\r\n|\n|\r')) {
            if ($line -match '^data:(.*)$') {
                $payloadLine = $matches[1]
                if ($payloadLine.StartsWith(' ')) { $payloadLine = $payloadLine.Substring(1) }
                $data.Add($payloadLine)
            }
        }
        if ($data.Count -eq 0) { continue }
        $payload = ($data -join "`n").Trim()
        if ($payload.Length -eq 0) { continue }
        try {
            [void]$objects.Add(($payload | ConvertFrom-Json))
        }
        catch {
            # Non-JSON event payload (comments, keepalives) - ignore.
        }
    }

    if ($objects.Count -eq 0) {
        try {
            return ($text | ConvertFrom-Json)
        }
        catch {
            throw ('invalid SSE payload: ' + (Get-Snippet $text 300))
        }
    }

    $chosen = $null
    $bestScore = -1
    foreach ($obj in $objects) {
        $hasResult = ($null -ne $obj.PSObject.Properties['result'])
        $hasError = ($null -ne $obj.PSObject.Properties['error'])
        if (-not ($hasResult -or $hasError)) { continue }
        $score = 2
        $idProp = $obj.PSObject.Properties['id']
        if ($null -ne $idProp -and $null -ne $Id -and [string]$idProp.Value -eq [string]$Id) {
            $score = 3
        }
        if ($score -ge $bestScore) {
            $chosen = $obj
            $bestScore = $score
        }
    }
    return $chosen
}

function Invoke-McpHttp {
    param(
        [string]$Url,
        [string]$Body,
        [string]$SessionId,
        [string]$ProtocolVersion,
        [int]$TimeoutMs,
        $ExpectedId
    )

    $request = [System.Net.HttpWebRequest]::Create($Url)
    $request.Method = 'POST'
    $request.ContentType = 'application/json'
    $request.Accept = 'application/json, text/event-stream'
    $request.UserAgent = 'mcp-shot/1.0'
    $request.KeepAlive = $false
    $request.Proxy = $null
    $request.Timeout = $TimeoutMs
    $request.ReadWriteTimeout = $TimeoutMs
    if (-not [string]::IsNullOrWhiteSpace($SessionId)) {
        [void]$request.Headers.Add('Mcp-Session-Id', $SessionId)
    }
    if (-not [string]::IsNullOrWhiteSpace($ProtocolVersion)) {
        [void]$request.Headers.Add('MCP-Protocol-Version', $ProtocolVersion)
    }

    $payload = [System.Text.Encoding]::UTF8.GetBytes($Body)
    $request.ContentLength = $payload.Length
    $requestStream = $request.GetRequestStream()
    $requestStream.Write($payload, 0, $payload.Length)
    $requestStream.Close()

    $response = $null
    try {
        $response = $request.GetResponse()
    }
    catch {
        $caught = $_.Exception
        $webEx = $null
        if ($caught -is [System.Net.WebException]) {
            $webEx = $caught
        }
        elseif ($null -ne $caught.InnerException -and $caught.InnerException -is [System.Net.WebException]) {
            $webEx = $caught.InnerException
        }
        if ($null -eq $webEx) { throw }
        if ($null -eq $webEx.Response) { throw $webEx }
        $response = $webEx.Response
    }

    $status = [int]$response.StatusCode
    $contentType = [string]$response.ContentType
    $sessionHeader = [string]$response.Headers['Mcp-Session-Id']
    $bodyText = ''
    $stream = $response.GetResponseStream()

    if ($null -ne $stream) {
        $reader = New-Object System.IO.StreamReader($stream, [System.Text.Encoding]::UTF8)
        try {
            if ($contentType -match 'text/event-stream') {
                # Read until a JSON-RPC result/error event arrives, then stop.
                # Do not wait for the server to close a long-lived stream.
                $sb = New-Object System.Text.StringBuilder
                $dataLines = New-Object System.Collections.Generic.List[string]
                while ($true) {
                    $line = $reader.ReadLine()
                    if ($null -eq $line) { break }
                    [void]$sb.AppendLine($line)
                    if ($line.StartsWith('data:')) {
                        $dataLine = $line.Substring(5)
                        if ($dataLine.StartsWith(' ')) { $dataLine = $dataLine.Substring(1) }
                        $dataLines.Add($dataLine)
                        $probe = ($dataLines -join "`n").Trim()
                        if ($probe.Length -gt 0 -and (Test-TerminalJson -Text $probe -ExpectedId $ExpectedId)) {
                            break
                        }
                    }
                    elseif ($line.Length -eq 0 -and $dataLines.Count -gt 0) {
                        $probe = ($dataLines -join "`n").Trim()
                        $dataLines.Clear()
                        if ($probe.Length -gt 0 -and (Test-TerminalJson -Text $probe -ExpectedId $ExpectedId)) {
                            break
                        }
                    }
                }
                $bodyText = $sb.ToString()
            }
            else {
                $bodyText = $reader.ReadToEnd()
            }
        }
        finally {
            try { $reader.Close() } catch { }
        }
    }

    try { $response.Close() } catch { }

    return [pscustomobject]@{
        Status      = $status
        ContentType = $contentType
        SessionId   = $sessionHeader
        Body        = $bodyText
    }
}

function Invoke-Rpc {
    param(
        [string]$Method,
        [object]$Params,
        [switch]$Notification
    )

    $script:NextId = $script:NextId + 1
    $id = $script:NextId
    $message = [ordered]@{
        jsonrpc = '2.0'
        method  = $Method
    }
    if (-not $Notification) { $message['id'] = $id }
    if ($null -ne $Params) { $message['params'] = $Params }
    $body = $message | ConvertTo-Json -Depth 20 -Compress

    $expectedId = $null
    if (-not $Notification) { $expectedId = $id }

    $response = Invoke-McpHttp -Url $script:McpUrl -Body $body -SessionId $script:SessionId `
        -ProtocolVersion $script:ProtocolVersion -TimeoutMs ($script:TimeoutSec * 1000) -ExpectedId $expectedId

    if (-not [string]::IsNullOrWhiteSpace($response.SessionId)) {
        $script:SessionId = $response.SessionId
    }

    $json = $null
    if (-not [string]::IsNullOrWhiteSpace($response.Body)) {
        $json = Convert-McpResponse -Body $response.Body -ContentType $response.ContentType -Id $id
    }

    if ($response.Status -ge 400) {
        $hasJsonError = ($null -ne $json -and $null -ne $json.PSObject.Properties['error'])
        if (-not $hasJsonError) {
            Stop-Script 3 ('http ' + $response.Status + ' from ' + $Method + ': ' + (Get-Snippet $response.Body 500))
        }
    }

    return [pscustomobject]@{
        HttpResponse = $response
        Json         = $json
        Id           = $id
    }
}

function Write-JsonRpcError {
    param($Json)
    $err = $Json.error
    if ($null -eq $err) {
        Write-Output 'jsonrpc_error_code: <none>'
        Write-Output 'jsonrpc_error_message: <empty error object>'
        return
    }
    if ($err -is [string]) {
        Write-Output ('jsonrpc_error_message: ' + $err)
        return
    }
    $code = ''
    $message = ''
    if ($null -ne $err.PSObject.Properties['code']) { $code = [string]$err.code }
    if ($null -ne $err.PSObject.Properties['message']) { $message = [string]$err.message }
    Write-Output ('jsonrpc_error_code: ' + $code)
    Write-Output ('jsonrpc_error_message: ' + $message)
    $dataProp = $err.PSObject.Properties['data']
    if ($null -ne $dataProp -and $null -ne $dataProp.Value) {
        if ($dataProp.Value -is [string]) {
            Write-Output ('jsonrpc_error_data: ' + (Get-Snippet ([string]$dataProp.Value) 1000))
        }
        else {
            Write-Output ('jsonrpc_error_data: ' + (Get-Snippet ($dataProp.Value | ConvertTo-Json -Depth 10 -Compress) 1000))
        }
    }
}

function Get-ToolText {
    param($Result)
    if ($null -eq $Result) { return $null }
    $contentProp = $Result.PSObject.Properties['content']
    if ($null -ne $contentProp -and $null -ne $contentProp.Value) {
        foreach ($item in @($contentProp.Value)) {
            if ($null -eq $item) { continue }
            $typeProp = $item.PSObject.Properties['type']
            $textProp = $item.PSObject.Properties['text']
            if ($null -ne $typeProp -and [string]$typeProp.Value -eq 'text' -and $null -ne $textProp) {
                return [string]$textProp.Value
            }
        }
    }
    $structuredProp = $Result.PSObject.Properties['structuredContent']
    if ($null -ne $structuredProp -and $null -ne $structuredProp.Value) {
        return ($structuredProp.Value | ConvertTo-Json -Depth 20 -Compress)
    }
    return $null
}

function Get-ToolImage {
    # The MCP server (3.x) lifts data.imageBase64 out of the JSON and returns it
    # as a separate content block: { "type": "image", "data": "<base64>", "mimeType": "image/png" }.
    param($Result)
    if ($null -eq $Result) { return $null }
    $contentProp = $Result.PSObject.Properties['content']
    if ($null -eq $contentProp -or $null -eq $contentProp.Value) { return $null }
    foreach ($item in @($contentProp.Value)) {
        if ($null -eq $item) { continue }
        $type = [string](Get-Prop $item 'type')
        if ($type -ne 'image') { continue }
        $imageData = [string](Get-Prop $item 'data')
        if ([string]::IsNullOrWhiteSpace($imageData)) { continue }
        return [pscustomobject]@{
            Base64   = $imageData
            MimeType = [string](Get-Prop $item 'mimeType')
        }
    }
    return $null
}

function Find-McpValue {
    param($Node, [string[]]$Names, [int]$Depth = 0)
    if ($null -eq $Node -or $Depth -gt 8) { return $null }
    if ($Node -is [string]) { return $null }

    if ($Node -is [System.Collections.IDictionary]) {
        foreach ($name in $Names) {
            foreach ($key in $Node.Keys) {
                if ([string]$key -ieq $name) { return $Node[$key] }
            }
        }
        foreach ($key in $Node.Keys) {
            $found = Find-McpValue -Node $Node[$key] -Names $Names -Depth ($Depth + 1)
            if ($null -ne $found) { return $found }
        }
        return $null
    }

    if ($Node -is [System.Collections.IEnumerable]) {
        foreach ($item in $Node) {
            $found = Find-McpValue -Node $item -Names $Names -Depth ($Depth + 1)
            if ($null -ne $found) { return $found }
        }
        return $null
    }

    if ($null -ne $Node.PSObject -and $Node.PSObject.Properties.Count -gt 0) {
        foreach ($prop in $Node.PSObject.Properties) {
            foreach ($name in $Names) {
                if ($prop.Name -ieq $name) { return $prop.Value }
            }
        }
        foreach ($prop in $Node.PSObject.Properties) {
            if ($prop.Value -is [string]) { continue }
            $found = Find-McpValue -Node $prop.Value -Names $Names -Depth ($Depth + 1)
            if ($null -ne $found) { return $found }
        }
    }
    return $null
}

function Get-PngSize {
    param([byte[]]$Bytes)
    if ($null -eq $Bytes -or $Bytes.Length -lt 24) { return $null }
    if (-not ($Bytes[12] -eq 0x49 -and $Bytes[13] -eq 0x48 -and $Bytes[14] -eq 0x44 -and $Bytes[15] -eq 0x52)) {
        return $null
    }
    $w = ([uint64]$Bytes[16] -shl 24) -bor ([uint64]$Bytes[17] -shl 16) -bor ([uint64]$Bytes[18] -shl 8) -bor [uint64]$Bytes[19]
    $h = ([uint64]$Bytes[20] -shl 24) -bor ([uint64]$Bytes[21] -shl 16) -bor ([uint64]$Bytes[22] -shl 8) -bor [uint64]$Bytes[23]
    if ($w -le 0 -or $h -le 0) { return $null }
    return [pscustomobject]@{ Width = [int]$w; Height = [int]$h }
}

# ----------------------------- main -----------------------------

try {
    if ($MaxResolution -le 0) {
        Stop-Script 1 'MaxResolution must be a positive integer.'
    }
    if ($TimeoutSec -le 0 -or $TimeoutSec -gt 600) {
        Stop-Script 1 'TimeoutSec must be between 1 and 600.'
    }
    if ([string]::IsNullOrWhiteSpace($Tool)) {
        Stop-Script 1 'Tool must not be empty.'
    }

    $script:TimeoutSec = $TimeoutSec
    $script:McpUrl = $Endpoint

    if ($FocusEditor) { Focus-UnityEditor }

    $endpointInfo = Get-EndpointInfo -Url $Endpoint

    $effectiveOut = $Out
    if ([string]::IsNullOrWhiteSpace($effectiveOut)) {
        $effectiveOut = [System.IO.Path]::Combine([System.IO.Path]::GetTempPath(), 'game_view.png')
    }
    try {
        $effectiveOut = [System.IO.Path]::GetFullPath($effectiveOut)
    }
    catch {
        Stop-Script 1 ('invalid output path: ' + $Out)
    }

    $toolArgs = [ordered]@{}
    if (-not $SkipAction) { $toolArgs['action'] = $Action }
    if ($Tool -eq 'manage_camera') {
        if (-not [string]::IsNullOrWhiteSpace($CaptureSource)) {
            $toolArgs['capture_source'] = $CaptureSource
        }
        $toolArgs['include_image'] = $true
        $toolArgs['max_resolution'] = $MaxResolution
        if (-not [string]::IsNullOrWhiteSpace($CameraName)) {
            $toolArgs['camera'] = $CameraName
        }
    }
    if ($null -ne $ExtraParams) {
        foreach ($key in $ExtraParams.Keys) {
            $toolArgs[[string]$key] = $ExtraParams[$key]
        }
    }
    $toolArgsJson = $toolArgs | ConvertTo-Json -Depth 20 -Compress

    if ($WhatIf) {
        Write-Output ('endpoint: ' + $Endpoint)
        Write-Output ('tcp_precheck: skipped (WhatIf)')
        if ($ListTools) {
            Write-Output 'mode: tools/list'
        }
        else {
            Write-Output ('tool: ' + $Tool)
            Write-Output ('arguments: ' + $toolArgsJson)
            Write-Output ('out: ' + $effectiveOut)
        }
        Write-Output 'whatif: no request sent'
        return
    }

    if (-not (Test-TcpPort -HostName $endpointInfo.Host -Port $endpointInfo.Port -TimeoutMs 1000)) {
        Stop-Script 2 ('bridge not up: no listener on ' + $endpointInfo.Host + ':' + $endpointInfo.Port + ' (connection refused)')
    }

    $initParams = [ordered]@{
        protocolVersion = '2025-06-18'
        capabilities    = @{}
        clientInfo      = [ordered]@{
            name    = 'mcp-shot'
            version = '1.0.0'
        }
    }

    $initRpc = Invoke-Rpc -Method 'initialize' -Params $initParams
    if ($null -ne $initRpc.Json -and $null -ne $initRpc.Json.PSObject.Properties['error']) {
        Write-JsonRpcError -Json $initRpc.Json
        exit 4
    }
    $initResult = $null
    if ($null -ne $initRpc.Json) { $initResult = $initRpc.Json.result }
    if ($null -eq $initResult) {
        Stop-Script 3 'initialize returned no result (not a valid MCP endpoint?)'
    }

    $negotiated = Get-Prop $initResult 'protocolVersion'
    if ([string]::IsNullOrWhiteSpace([string]$negotiated)) {
        Stop-Script 3 'initialize result has no protocolVersion (not a real MCP handshake)'
    }
    $script:ProtocolVersion = [string]$negotiated

    $serverName = [string](Get-Prop (Get-Prop $initResult 'serverInfo') 'name')
    $serverVersion = [string](Get-Prop (Get-Prop $initResult 'serverInfo') 'version')
    $serverInfoText = ($serverName + ' ' + $serverVersion).Trim()
    if ([string]::IsNullOrWhiteSpace($serverInfoText)) { $serverInfoText = '<none>' }

    $sessionText = '<none>'
    if (-not [string]::IsNullOrWhiteSpace($script:SessionId)) { $sessionText = $script:SessionId }

    try {
        $null = Invoke-Rpc -Method 'notifications/initialized' -Notification
    }
    catch {
        Write-Output ('warning: notifications/initialized failed: ' + (Get-Snippet $_.Exception.Message 300))
    }

    if ($ListTools) {
        Write-Output ('# endpoint: ' + $Endpoint)
        Write-Output ('# http_status: ' + $initRpc.HttpResponse.Status)
        Write-Output ('# protocol_version: ' + $script:ProtocolVersion)
        Write-Output ('# server_info: ' + $serverInfoText)
        Write-Output ('# session_id: ' + $sessionText)

        $names = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::Ordinal)
        $cursor = $null
        $page = 0
        do {
            $listParams = @{}
            if (-not [string]::IsNullOrWhiteSpace($cursor)) { $listParams['cursor'] = $cursor }
            $listRpc = Invoke-Rpc -Method 'tools/list' -Params $listParams
            if ($null -ne $listRpc.Json -and $null -ne $listRpc.Json.PSObject.Properties['error']) {
                Write-JsonRpcError -Json $listRpc.Json
                exit 4
            }
            $listResult = $null
            if ($null -ne $listRpc.Json) { $listResult = $listRpc.Json.result }
            if ($null -eq $listResult) {
                Stop-Script 3 'tools/list returned no result'
            }
            foreach ($toolItem in @(Get-Prop $listResult 'tools')) {
                if ($null -eq $toolItem) { continue }
                $name = [string](Get-Prop $toolItem 'name')
                if (-not [string]::IsNullOrWhiteSpace($name)) { [void]$names.Add($name) }
            }
            $cursor = ''
            $nextCursor = Get-Prop $listResult 'nextCursor'
            if ($null -ne $nextCursor) { $cursor = [string]$nextCursor }
            $page = $page + 1
            if ($page -gt 50) { break }
        } while (-not [string]::IsNullOrWhiteSpace($cursor))

        $sorted = @($names) | Sort-Object
        Write-Output ('# tools: ' + @($sorted).Count)
        foreach ($name in $sorted) { Write-Output $name }
        exit 0
    }

    $callParams = [ordered]@{
        name      = $Tool
        arguments = $toolArgs
    }
    $callRpc = Invoke-Rpc -Method 'tools/call' -Params $callParams
    if ($null -ne $callRpc.Json -and $null -ne $callRpc.Json.PSObject.Properties['error']) {
        Write-JsonRpcError -Json $callRpc.Json
        exit 4
    }
    $callResult = $null
    if ($null -ne $callRpc.Json) { $callResult = $callRpc.Json.result }
    if ($null -eq $callResult) {
        Stop-Script 3 'tools/call returned no result'
    }

    Write-Output ('endpoint: ' + $Endpoint)
    Write-Output ('http_status: ' + $callRpc.HttpResponse.Status)
    Write-Output ('protocol_version: ' + $script:ProtocolVersion)
    Write-Output ('server_info: ' + $serverInfoText)
    Write-Output ('session_id: ' + $sessionText)
    Write-Output ('tool: ' + $Tool)

    $isError = Get-Prop $callResult 'isError'
    if ($isError -eq $true) {
        $errorText = Get-ToolText -Result $callResult
        Write-Output ('tool_error: ' + (Get-Snippet ([string]$errorText) 2000))
        exit 5
    }

    $toolText = Get-ToolText -Result $callResult
    $payload = $null
    if (-not [string]::IsNullOrWhiteSpace($toolText)) {
        try {
            $payload = $toolText | ConvertFrom-Json
        }
        catch {
            Write-Output ('tool_error: response text is not JSON: ' + (Get-Snippet $toolText 500))
            exit 5
        }
    }
    if ($null -eq $payload) {
        Stop-Script 3 'tools/call returned no text content'
    }

    $successValue = Get-Prop $payload 'success'
    if ($successValue -eq $false) {
        $failMessage = [string](Get-Prop $payload 'error')
        if ([string]::IsNullOrWhiteSpace($failMessage)) { $failMessage = [string](Get-Prop $payload 'message') }
        if ([string]::IsNullOrWhiteSpace($failMessage)) { $failMessage = (Get-Snippet $toolText 500) }
        Write-Output ('tool_failed: ' + $failMessage)
        $failCode = Get-Prop $payload 'code'
        if ($null -ne $failCode) { Write-Output ('tool_failed_code: ' + [string]$failCode) }
        exit 5
    }

    $message = [string](Get-Prop $payload 'message')
    if (-not [string]::IsNullOrWhiteSpace($message)) {
        Write-Output ('message: ' + $message)
    }

    $data = Get-Prop $payload 'data'
    if ($ShowData -and $null -ne $data) {
        $dump = $data | ConvertTo-Json -Depth 10 -Compress
        Write-Output ('data: ' + (Get-Snippet ([string]$dump) 6000))
    }
    if ($null -ne $data) {
        $projectPath = [string](Get-Prop $data 'path')
        if (-not [string]::IsNullOrWhiteSpace($projectPath)) {
            Write-Output ('project_path: ' + $projectPath)
        }
        $cameraName = [string](Get-Prop $data 'camera')
        if (-not [string]::IsNullOrWhiteSpace($cameraName)) {
            Write-Output ('capture_camera: ' + $cameraName)
        }
        $captureSourceOut = [string](Get-Prop $data 'captureSource')
        if (-not [string]::IsNullOrWhiteSpace($captureSourceOut)) {
            Write-Output ('capture_source: ' + $captureSourceOut)
        }
    }

    $imageBase64 = $null
    $imageMime = ''
    $imageSource = ''

    $imageBlock = Get-ToolImage -Result $callResult
    if ($null -ne $imageBlock) {
        $imageBase64 = [string]$imageBlock.Base64
        $imageMime = [string]$imageBlock.MimeType
        $imageSource = 'mcp_image_content'
    }
    if ([string]::IsNullOrWhiteSpace([string]$imageBase64) -and $null -ne $data) {
        $imageBase64 = Get-Prop $data 'imageBase64'
        if ([string]::IsNullOrWhiteSpace([string]$imageBase64)) { $imageBase64 = Get-Prop $data 'image_base64' }
        if (-not [string]::IsNullOrWhiteSpace([string]$imageBase64)) { $imageSource = 'unity_data_imageBase64' }
    }
    if ([string]::IsNullOrWhiteSpace([string]$imageBase64)) {
        $imageBase64 = Get-Prop $payload 'imageBase64'
        if (-not [string]::IsNullOrWhiteSpace([string]$imageBase64)) { $imageSource = 'unity_root_imageBase64' }
    }
    if ([string]::IsNullOrWhiteSpace([string]$imageBase64)) {
        $imageBase64 = Find-McpValue -Node $payload -Names @('imageBase64', 'image_base64')
        if (-not [string]::IsNullOrWhiteSpace([string]$imageBase64)) { $imageSource = 'unity_json_imageBase64' }
    }

    $bytes = $null
    if (-not [string]::IsNullOrWhiteSpace([string]$imageBase64)) {
        $base64Text = [string]$imageBase64
        if ($base64Text -match '^data:image/[A-Za-z0-9.+-]+;base64,') {
            $base64Text = $base64Text.Substring($matches[0].Length)
        }
        $base64Text = $base64Text -replace '\s', ''
        try {
            $bytes = [System.Convert]::FromBase64String($base64Text)
        }
        catch {
            $bytes = $null
        }
    }

    if ($null -eq $bytes -or $bytes.Length -eq 0) {
        # Fallback: the Unity tool always writes the PNG to the project folder too.
        $savedPath = ''
        if ($null -ne $data) { $savedPath = [string](Get-Prop $data 'fullPath') }
        if (-not [string]::IsNullOrWhiteSpace($savedPath) -and [System.IO.File]::Exists($savedPath)) {
            try {
                $bytes = [System.IO.File]::ReadAllBytes($savedPath)
                $imageSource = 'project_file'
                if ([string]::IsNullOrWhiteSpace($imageMime)) { $imageMime = 'image/png' }
            }
            catch {
                $bytes = $null
            }
        }
    }

    if ($null -eq $bytes -or $bytes.Length -eq 0) {
        Stop-Script 5 'tool succeeded but returned no image data (include_image off, or saved file unreadable?)'
    }

    $outDir = [System.IO.Path]::GetDirectoryName($effectiveOut)
    if (-not [string]::IsNullOrWhiteSpace($outDir) -and -not [System.IO.Directory]::Exists($outDir)) {
        try {
            [void][System.IO.Directory]::CreateDirectory($outDir)
        }
        catch {
            Stop-Script 6 ('cannot create output directory ' + $outDir + ': ' + $_.Exception.Message)
        }
    }
    try {
        [System.IO.File]::WriteAllBytes($effectiveOut, $bytes)
    }
    catch {
        Stop-Script 6 ('cannot write ' + $effectiveOut + ': ' + $_.Exception.Message)
    }

    $magicOk = ($bytes.Length -ge 8)
    if ($magicOk) {
        $expectedMagic = @(0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)
        for ($i = 0; $i -lt 8; $i++) {
            if ($bytes[$i] -ne [byte]$expectedMagic[$i]) { $magicOk = $false; break }
        }
    }
    $headLength = [Math]::Min(7, $bytes.Length - 1)
    $headHex = ''
    if ($headLength -ge 0) {
        $headHex = (($bytes[0..$headLength] | ForEach-Object { $_.ToString('X2') }) -join ' ')
    }

    $pngSize = Get-PngSize -Bytes $bytes

    Write-Output ('out: ' + $effectiveOut)
    Write-Output ('bytes: ' + $bytes.Length)
    if (-not [string]::IsNullOrWhiteSpace($imageSource)) {
        Write-Output ('image_source: ' + $imageSource)
    }
    if (-not [string]::IsNullOrWhiteSpace($imageMime)) {
        Write-Output ('mime_type: ' + $imageMime)
    }
    if ($magicOk) {
        Write-Output 'png_magic: OK (89 50 4E 47)'
    }
    else {
        Write-Output ('png_magic: FAIL (expected 89 50 4E 47, head: ' + $headHex + ')')
    }

    $reportedWidth = Get-Prop $data 'imageWidth'
    $reportedHeight = Get-Prop $data 'imageHeight'
    if ($null -ne $reportedWidth -and $null -ne $reportedHeight) {
        Write-Output ('image_reported: ' + [string]$reportedWidth + 'x' + [string]$reportedHeight)
    }

    if ($null -ne $pngSize) {
        Write-Output ('resolution: ' + $pngSize.Width + 'x' + $pngSize.Height + ' (IHDR)')
    }
    else {
        Write-Output 'resolution: unknown (IHDR missing or truncated)'
    }

    if (-not $magicOk -or $null -eq $pngSize) {
        exit 6
    }
    exit 0
}
catch {
    $exception = $_.Exception
    $webException = $null
    if ($exception -is [System.Net.WebException]) {
        $webException = $exception
    }
    elseif ($null -ne $exception.InnerException -and $exception.InnerException -is [System.Net.WebException]) {
        $webException = $exception.InnerException
    }
    if ($null -ne $webException) {
        if ($webException.Status -eq [System.Net.WebExceptionStatus]::ConnectFailure) {
            Stop-Script 2 ('bridge not up: no listener on ' + $endpointInfo.Host + ':' + $endpointInfo.Port + ' (connection refused)')
        }
        if ($webException.Status -eq [System.Net.WebExceptionStatus]::Timeout) {
            Stop-Script 3 'http failure: timed out waiting for the MCP endpoint (is the bridge responsive?)'
        }
        Stop-Script 3 ('http failure: ' + (Get-Snippet $webException.Message 500))
    }
    Stop-Script 3 ('error: ' + (Get-Snippet $exception.Message 1000))
}
