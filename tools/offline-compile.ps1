<#
  Gate 1 of the acceptance protocol (HANDOFF section 5):
  compile every .cs under Assets/Scripts with the SYSTEM csc against the REAL
  Tuanjie assemblies, and require 0 error / 0 warning.

  Usage:
      powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools\offline-compile.ps1

  Options:
      -OutDir       output directory (default: %TEMP%\pose-snack-offline)
      -LangVersion  C# language version (default: 5, matching the protocol)
      -KeepRsp      keep the csc response file for troubleshooting

  Keep this file pure ASCII: Windows PowerShell 5.1 reads BOM-less .ps1 as ANSI,
  and non-ASCII comments then break parsing.
#>
[CmdletBinding()]
param(
    [string]$OutDir = (Join-Path $env:TEMP 'pose-snack-offline'),
    [switch]$KeepRsp,
    [string]$LangVersion = '5'
)

$ErrorActionPreference = 'Stop'

# 支持两种调用：`-File tools\offline-compile.ps1`（有 PSScriptRoot）与进程内 &([scriptblock]::Create(...))（没有）
$root = if ([string]::IsNullOrEmpty($PSScriptRoot)) { (Get-Location).Path } else { Split-Path -Parent $PSScriptRoot }
if (-not (Test-Path (Join-Path $root 'Assets\Scripts'))) {
    throw "Assets\Scripts not found; keep this script under <project>/tools/. root=$root"
}

$editor = 'D:\tuanjie_editor\2022.3.61t9\Editor\Data'
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
foreach ($p in @($editor, $csc)) { if (-not (Test-Path $p)) { throw "missing dependency: $p" } }

# --- references: netstandard 2.1 reference assembly + netfx compat shims
# (equivalent to Unity's .NET Standard 2.1 profile)
$refs = New-Object System.Collections.Generic.List[string]
$refs.Add((Join-Path $editor 'NetStandard\ref\2.1.0\netstandard.dll'))
Get-ChildItem (Join-Path $editor 'NetStandard\compat\2.1.0\shims\netfx') -Filter *.dll |
    ForEach-Object { $refs.Add($_.FullName) }

# --- references: UnityEngine modules (the set pinned by HANDOFF section 5)
$modules = 'UnityEngine.CoreModule.dll', 'UnityEngine.UIModule.dll', 'UnityEngine.TextRenderingModule.dll',
           'UnityEngine.ParticleSystemModule.dll', 'UnityEngine.IMGUIModule.dll', 'UnityEngine.InputLegacyModule.dll',
    'UnityEngine.ImageConversionModule.dll', 'UnityEngine.AudioModule.dll'
foreach ($m in $modules) {
    $p = Join-Path $editor "Managed\UnityEngine\$m"
    if (-not (Test-Path $p)) { throw "missing UnityEngine module: $p" }
    $refs.Add($p)
}

# --- references: package assemblies already built into the project (UGUI + Youdoo SDK)
# These come from the editor's last compile; open the project in Tuanjie once if absent.
$scriptAsm = Join-Path $root 'Library\ScriptAssemblies'
if (-not (Test-Path $scriptAsm)) {
    throw "missing $scriptAsm; open the project in Tuanjie once so UGUI and the Youdoo SDK get built"
}
foreach ($p in @(Get-ChildItem $scriptAsm -Filter 'UnityEngine.UI.dll') +
                @(Get-ChildItem $scriptAsm -Filter 'Youdoo*.dll')) {
    $refs.Add($p.FullName)
}
if ($refs.Count -eq 0) { throw 'no references collected' }

# --- sources
$sources = @(Get-ChildItem (Join-Path $root 'Assets\Scripts') -Recurse -Filter *.cs |
             Sort-Object FullName | ForEach-Object { $_.FullName })
if ($sources.Count -eq 0) { throw 'no .cs files found' }

if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir -Force | Out-Null }
$rsp = Join-Path $OutDir 'csc.rsp'
$outDll = Join-Path $OutDir 'Assembly-CSharp.dll'
if (Test-Path $outDll) { Remove-Item $outDll -Force }

$lines = New-Object System.Collections.Generic.List[string]
$lines.Add('/nologo')
$lines.Add('/utf8output')
$lines.Add('/target:library')
$lines.Add('/nostdlib+')
$lines.Add("/langversion:$LangVersion")
$lines.Add('/warn:4')
$lines.Add('/optimize-')
$lines.Add("/out:`"$outDll`"")
foreach ($r in $refs) { $lines.Add("/r:`"$r`"") }
foreach ($s in $sources) { $lines.Add("`"$s`"") }
[System.IO.File]::WriteAllLines($rsp, $lines, (New-Object System.Text.UTF8Encoding($true)))

Write-Host ("sources={0} refs={1} langversion={2} csc={3}" -f $sources.Count, $refs.Count, $LangVersion,
    (Get-Item $csc).VersionInfo.FileVersion) -ForegroundColor Cyan
$sw = [System.Diagnostics.Stopwatch]::StartNew()
# /noconfig must be on the COMMAND LINE, never inside the response file: csc reads
# its own <csc dir>\csc.rsp before our rsp, so a /noconfig there is too late and is
# rejected ("warning CS2023: /noconfig specified in a response file, ignored").
# Without it that default rsp implicitly references the Framework System.* copies,
# which collide with the Tuanjie netfx shims: 10x CS1703.
# ErrorActionPreference is relaxed around the call so csc stderr cannot abort the run
# (PS 5.1 turns native stderr into terminating errors under 'Stop').
$code = -1
$output = @()
$prevEap = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
try {
    $output = @(& $csc /noconfig "@$rsp" 2>&1 | ForEach-Object { $_.ToString() })
    if ($null -ne $LASTEXITCODE) { $code = $LASTEXITCODE }
} catch {
    $output += "csc invocation failed: $($_.Exception.Message)"
} finally {
    $ErrorActionPreference = $prevEap
    $sw.Stop()
}

# csc emits two diagnostic shapes and both must be counted:
#   path(line,col): error CS0103: message     <- source diagnostics
#   error CS1617: message                     <- command-line level, no file prefix
# A ':\s*error' pattern misses the second form, which used to report a failed
# compile as "errors=0 warnings=0".
$errRe = '(?i)(^|:\s*)error\s+CS\d{4}\b'
$warnRe = '(?i)(^|:\s*)warning\s+CS\d{4}\b'
$errors = @($output | Where-Object { $_ -match $errRe })
$warnings = @($output | Where-Object { $_ -match $warnRe })
$clean = ($code -eq 0 -and $errors.Count -eq 0 -and $warnings.Count -eq 0)

Write-Host ''
Write-Host ("csc exit={0} elapsed={1:N1}s errors={2} warnings={3}" -f $code, $sw.Elapsed.TotalSeconds, $errors.Count, $warnings.Count) `
    -ForegroundColor ($(if ($clean) { 'Green' } else { 'Red' }))
if ($errors.Count) { Write-Host '--- errors ---' -ForegroundColor Red; $errors | Select-Object -First 40 | ForEach-Object { Write-Host $_ } }
if ($warnings.Count) { Write-Host '--- warnings ---' -ForegroundColor Yellow; $warnings | Select-Object -First 40 | ForEach-Object { Write-Host $_ } }
$other = @($output | Where-Object { $_ -notmatch $errRe -and $_ -notmatch $warnRe } | Select-Object -Last 5)
if ($other.Count) { Write-Host '--- csc tail ---'; $other | ForEach-Object { Write-Host $_ } }

$profileOk = $true
if (Test-Path $outDll) {
    $f = Get-Item $outDll
    Write-Host ("artifact {0} = {1:N1} KB" -f $f.FullName, ($f.Length / 1KB)) -ForegroundColor Green
    # Credibility check: the artifact must be built against the Tuanjie netstandard 2.1
    # profile. If it silently referenced Framework mscorlib/System.* instead, a green
    # run would be validating the wrong contract. Metadata only, no type resolution.
    try {
        $asm = [System.Reflection.Assembly]::ReflectionOnlyLoadFrom($f.FullName)
        $refNames = @($asm.GetReferencedAssemblies() | ForEach-Object { "$($_.Name) $($_.Version)" })
        Write-Host ("  references: {0}" -f ($refNames -join '; ')) -ForegroundColor DarkGray
        if (-not (@($refNames | Where-Object { $_ -like 'netstandard 2.1.*' }).Count)) {
            Write-Host '  FAIL: artifact does not reference netstandard 2.1 (wrong reference profile)' -ForegroundColor Red
            $profileOk = $false
        }
    } catch {
        Write-Host ("  (reference check skipped: {0})" -f $_.Exception.Message) -ForegroundColor DarkGray
    }
} else {
    Write-Host 'no Assembly-CSharp.dll produced' -ForegroundColor Red
}
if (-not $KeepRsp -and (Test-Path $rsp)) { Remove-Item $rsp -Force }

if ($clean -and $profileOk -and (Test-Path $outDll)) { exit 0 } else { exit 1 }
