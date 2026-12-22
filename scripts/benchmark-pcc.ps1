<#
.SYNOPSIS
Read-only runtime benchmark collector for PC Control Center (v1.4.0 optimization baseline/verification).

.DESCRIPTION
Samples process memory (Working Set, Private Bytes), handle counts, CPU%, network adapter throughput,
and `/api/diagnostics` telemetry for `pcc` (service/user/desktop/tray) and `pcc-link`.
Supports measuring a single state (`Idle`, `Active`, `Paused`, `Remote1080p30`) or appending/saving a JSON snapshot.
#>
[CmdletBinding()]
param(
    [ValidateSet("Idle", "Active", "Paused", "Remote1080p30", "Snapshot")]
    [string]$State = "Snapshot",
    [string]$Url = "http://127.0.0.1:47100",
    [string]$Token = "",
    [int]$SampleSeconds = 2,
    [string]$OutFile = ""
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Resolve-AgentToken {
    param([string]$Explicit)
    if (-not [string]::IsNullOrWhiteSpace($Explicit)) { return $Explicit.Trim() }
    if (-not [string]::IsNullOrWhiteSpace($env:PCC_TOKEN)) { return $env:PCC_TOKEN.Trim() }
    $candidates = @(
        (Join-Path $env:ProgramData "PC Control Center\agent.token"),
        (Join-Path $env:LOCALAPPDATA "PC Control Center\agent.token")
    )
    foreach ($p in $candidates) {
        if ($p -and (Test-Path $p)) {
            $t = (Get-Content $p -Raw -ErrorAction SilentlyContinue)
            if (-not [string]::IsNullOrWhiteSpace($t)) { return $t.Trim() }
        }
    }
    return ""
}

function Get-ProcessRole {
    param([string]$Name, [string]$CommandLine)
    if ($Name -ieq "pcc-link") { return "pcc-link" }
    if ([string]::IsNullOrWhiteSpace($CommandLine)) { return "pcc" }
    if ($CommandLine -match '\sdesktop(\s|$)') { return "pcc:desktop" }
    if ($CommandLine -match '\suser(\s|$)') { return "pcc:user" }
    if ($CommandLine -match '\sservice(\s|$)') { return "pcc:service" }
    if ($CommandLine -match '\stray(\s|$)') { return "pcc:tray" }
    return "pcc:main"
}

function Get-NetBytesTotal {
    $rx = 0L; $tx = 0L
    Get-NetAdapterStatistics -ErrorAction SilentlyContinue | ForEach-Object {
        $rx += [int64]$_.ReceivedBytes
        $tx += [int64]$_.SentBytes
    }
    return [pscustomobject]@{ Rx = $rx; Tx = $tx }
}

function Get-Diagnostics {
    param([string]$BaseUrl, [string]$Bearer)
    $headers = @{}
    if (-not [string]::IsNullOrWhiteSpace($Bearer)) {
        $headers["Authorization"] = "Bearer $Bearer"
    }
    try {
        return Invoke-RestMethod -Uri "$($BaseUrl.TrimEnd('/'))/api/diagnostics" -Headers $headers -TimeoutSec 3 -Method Get
    } catch {
        return [pscustomobject]@{ error = $_.Exception.Message }
    }
}

$cpuCores = [Math]::Max(1, [Environment]::ProcessorCount)
$cmdMap = @{}
Get-CimInstance Win32_Process -Filter "Name = 'pcc.exe' OR Name = 'pcc-link.exe'" -ErrorAction SilentlyContinue | ForEach-Object {
    $cmdMap[[int]$_.ProcessId] = [string]$_.CommandLine
}

$t0 = Get-Date
$net0 = Get-NetBytesTotal
$p0 = @{}
Get-Process -Name pcc, pcc-link -ErrorAction SilentlyContinue | ForEach-Object {
    $p0[$_.Id] = $_.TotalProcessorTime.TotalSeconds
}

Start-Sleep -Seconds ([Math]::Max(1, $SampleSeconds))

$t1 = Get-Date
$elapsed = [Math]::Max(0.1, ($t1 - $t0).TotalSeconds)
$net1 = Get-NetBytesTotal

$procs = @()
$totalWs = 0L
$totalPriv = 0L
$totalHandles = 0

Get-Process -Name pcc, pcc-link -ErrorAction SilentlyContinue | ForEach-Object {
    $procId = $_.Id
    $cpuDelta = if ($p0.ContainsKey($procId)) { $_.TotalProcessorTime.TotalSeconds - $p0[$procId] } else { 0.0 }
    $cpuPct = [Math]::Round(($cpuDelta / ($elapsed * $cpuCores)) * 100.0, 2)
    $ws = [int64]$_.WorkingSet64
    $priv = [int64]$_.PrivateMemorySize64
    $handles = [int]$_.HandleCount
    $totalWs += $ws
    $totalPriv += $priv
    $totalHandles += $handles
    $cmd = if ($cmdMap.ContainsKey($procId)) { $cmdMap[$procId] } else { "" }

    $procs += [pscustomobject]@{
        pid        = $procId
        name       = $_.ProcessName
        role       = (Get-ProcessRole -Name $_.ProcessName -CommandLine $cmd)
        wsMB       = [Math]::Round($ws / 1MB, 2)
        privateMB  = [Math]::Round($priv / 1MB, 2)
        handles    = $handles
        threads    = $_.Threads.Count
        cpuPct     = $cpuPct
    }
}

$resolvedToken = Resolve-AgentToken -Explicit $Token
$diag = Get-Diagnostics -BaseUrl $Url -Bearer $resolvedToken

$snapshot = [pscustomobject]@{
    timestampUtc = (Get-Date).ToUniversalTime().ToString("o")
    state        = $State
    sampleSec    = [Math]::Round($elapsed, 2)
    totals       = [pscustomobject]@{
        processCount = $procs.Count
        wsMB         = [Math]::Round($totalWs / 1MB, 2)
        privateMB    = [Math]::Round($totalPriv / 1MB, 2)
        handles      = $totalHandles
        netRxBps     = [Math]::Round(($net1.Rx - $net0.Rx) / $elapsed, 0)
        netTxBps     = [Math]::Round(($net1.Tx - $net0.Tx) / $elapsed, 0)
    }
    processes    = $procs
    diagnostics  = $diag
}

if (-not [string]::IsNullOrWhiteSpace($OutFile)) {
    $dir = Split-Path -Parent $OutFile
    if ($dir -and -not (Test-Path $dir)) {
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
    }
    $snapshot | ConvertTo-Json -Depth 8 | Set-Content -Path $OutFile -Encoding UTF8
}

$snapshot | ConvertTo-Json -Depth 8
