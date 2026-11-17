# mcp-raw.ps1 - raw MCP JSON-RPC client (Windows PowerShell 5.1) for the MCP-for-Unity HTTP bridge.
# Prints the FULL JSON-RPC result so callers can inspect every field (logs, resources, data...).
#
# Examples:
#   powershell -NoProfile -File tools\mcp-raw.ps1 -Tool read_console -ArgsJson '{"action":"get","count":20}'
#   powershell -NoProfile -File tools\mcp-raw.ps1 -Method resources/list
#   powershell -NoProfile -File tools\mcp-raw.ps1 -Method resources/read -ArgsJson '{"uri":"mcpforunity://editor/windows"}'
param(
    [string]$Endpoint = 'http://127.0.0.1:8080/mcp',
    [string]$Method = 'tools/call',
    [string]$Tool = '',
    [string]$ArgsJson = '{}'
)

$ErrorActionPreference = 'Stop'
[System.Net.ServicePointManager]::Expect100Continue = $false
Add-Type -AssemblyName System.Net.Http
$script:SessionId = $null
$script:Proto = $null

$handler = New-Object System.Net.Http.HttpClientHandler
$client = New-Object System.Net.Http.HttpClient($handler)
$client.Timeout = [TimeSpan]::FromSeconds(180)

function Send-Rpc {
    param([string]$M, $Params, [int]$Id)
    $body = @{ jsonrpc = '2.0'; method = $M }
    if ($null -ne $Params) { $body['params'] = $Params }
    if ($Id -ge 0) { $body['id'] = $Id }
    $json = $body | ConvertTo-Json -Depth 30 -Compress
    $req = New-Object System.Net.Http.HttpRequestMessage ([System.Net.Http.HttpMethod]::Post), $Endpoint
    $req.Content = New-Object System.Net.Http.StringContent ($json, [System.Text.Encoding]::UTF8, 'application/json')
    $req.Headers.Accept.Clear()
    [void]$req.Headers.Accept.ParseAdd('application/json')
    [void]$req.Headers.Accept.ParseAdd('text/event-stream')
    if ($script:SessionId) { [void]$req.Headers.TryAddWithoutValidation('Mcp-Session-Id', $script:SessionId) }
    if ($script:Proto) { [void]$req.Headers.TryAddWithoutValidation('MCP-Protocol-Version', $script:Proto) }
    $resp = $client.SendAsync($req, [System.Net.Http.HttpCompletionOption]::ResponseHeadersRead).GetAwaiter().GetResult()
    [System.Collections.Generic.IEnumerable[string]]$sess = $null
    if ($resp.Headers.TryGetValues('Mcp-Session-Id', [ref]$sess)) { $script:SessionId = ($sess | Select-Object -First 1) }
    $text = $resp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
    $status = [int]$resp.StatusCode
    $resp.Dispose()
    return [pscustomobject]@{ Status = $status; Text = $text }
}

function Extract-Json {
    param([string]$Text)
    if ([string]::IsNullOrWhiteSpace($Text)) { return $null }
    $t = $Text.Trim()
    if ($t.StartsWith('{') -or $t.StartsWith('[')) {
        try { return ($t | ConvertFrom-Json) } catch { }
    }
    $events = New-Object System.Collections.ArrayList
    $cur = New-Object System.Collections.ArrayList
    foreach ($line in ($Text -split "`r?`n")) {
        if ($line -like 'data:*') { [void]$cur.Add($line.Substring(5).TrimStart()) }
        elseif ([string]::IsNullOrWhiteSpace($line)) {
            if ($cur.Count -gt 0) { [void]$events.Add(($cur -join "`n")); $cur.Clear() }
        }
    }
    if ($cur.Count -gt 0) { [void]$events.Add(($cur -join "`n")) }
    for ($i = $events.Count - 1; $i -ge 0; $i--) {
        $e = ([string]$events[$i]).Trim()
        if ($e.StartsWith('{') -or $e.StartsWith('[')) {
            try { return ($e | ConvertFrom-Json) } catch { }
        }
    }
    return $null
}

# ---- handshake ----
$init = Send-Rpc -M 'initialize' -Params @{ protocolVersion = '2025-06-18'; capabilities = @{}; clientInfo = @{ name = 'mcp-raw'; version = '1.0.0' } } -Id 1
$initJson = Extract-Json $init.Text
if ($initJson -and $initJson.result) { $script:Proto = $initJson.result.protocolVersion }
[void](Send-Rpc -M 'notifications/initialized' -Params $null -Id -1)

# ---- call ----
if ($Method -eq 'tools/call') {
    if (-not $Tool) { throw '-Tool is required for tools/call' }
    $params = @{ name = $Tool; arguments = ($ArgsJson | ConvertFrom-Json) }
    $rpc = Send-Rpc -M 'tools/call' -Params $params -Id 2
}
elseif ($Method -eq 'tools/list') {
    $rpc = Send-Rpc -M 'tools/list' -Params @{} -Id 2
}
else {
    $prm = $null
    if ($ArgsJson -and $ArgsJson -ne '{}') { $prm = $ArgsJson | ConvertFrom-Json }
    $rpc = Send-Rpc -M $Method -Params $prm -Id 2
}

$json = Extract-Json $rpc.Text
if ($null -eq $json) { Write-Output ('http_status: ' + $rpc.Status); Write-Output $rpc.Text; exit 3 }

$flat = ($json | ConvertTo-Json -Depth 40)
# strip huge base64 blobs before printing so output stays readable
$flat = [regex]::Replace($flat, '"(?<n>imageBase64|image_base64)"\s*:\s*"(?<v>[A-Za-z0-9+/=\s]{200,})"', {
        param($m)
        $v = $m.Groups['v'].Value
        return '"' + $m.Groups['n'].Value + '": "<base64 ' + $v.Length + ' chars>"'
    })
Write-Output ('http_status: ' + $rpc.Status)
Write-Output $flat
