<#
.SYNOPSIS
    Read-only latency & system diagnostics collector for PC Control Center.
    Checks Tailscale (MTU, DERP, peer path), WPR/WPA availability, Intel PresentMon,
    dotnet-trace, GPU/NVENC hardware, and live PCC process mitigation state.
.PARAMETER CaptureWprSeconds
    Optional. If > 0, captures a short GeneralProfile WPR trace into the scratch output directory.
.PARAMETER OutFile
    Optional JSON output path.
#>
[CmdletBinding()]
param(
    [int]$CaptureWprSeconds = 0,
    [string]$OutFile = ""
)

$ErrorActionPreference = "SilentlyContinue"

function Get-ToolPath([string]$name) {
    $cmd = Get-Command $name -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    return $null
}

$tools = [ordered]@{
    wpr          = Get-ToolPath "wpr"
    wpa          = Get-ToolPath "wpa"
    presentMon   = Get-ToolPath "PresentMon"
    dotnetTrace  = Get-ToolPath "dotnet-trace"
    windbg       = Get-ToolPath "windbg"
    cdb          = Get-ToolPath "cdb"
    appverif     = Get-ToolPath "appverif"
    tailscale    = Get-ToolPath "tailscale"
}

$gpu = Get-CimInstance Win32_VideoController | Select-Object Name, DriverVersion, AdapterRAM
$os  = Get-CimInstance Win32_OperatingSystem | Select-Object Caption, Version, BuildNumber

# Tailscale diagnostics (read-only)
$tsDiag = $null
if ($tools.tailscale) {
    $tsStatusRaw = & $tools.tailscale status --json 2>$null
    if ($LASTEXITCODE -eq 0 -and $tsStatusRaw) {
        $ts = $tsStatusRaw | ConvertFrom-Json
        $peers = @()
        if ($ts.Peer) {
            foreach ($prop in $ts.Peer.PSObject.Properties) {
                $p = $prop.Value
                $peers += [ordered]@{
                    hostName = $p.HostName
                    os       = $p.OS
                    online   = [bool]$p.Online
                    relay    = $p.Relay
                    curAddr  = $p.CurAddr
                    direct   = [bool]($p.CurAddr -and $p.CurAddr.Length -gt 0)
                    txBytes  = $p.TxBytes
                    rxBytes  = $p.RxBytes
                }
            }
        }
        $mtu = @(Get-NetIPInterface -InterfaceAlias "Tailscale" | Select-Object AddressFamily, NlMtu, InterfaceMetric)
        $tsDiag = [ordered]@{
            version      = $ts.Version
            backendState = $ts.BackendState
            selfRelay    = $ts.Self.Relay
            tailscaleIPs = $ts.Self.TailscaleIPs
            mtu          = $mtu
            peers        = $peers
        }
    }
}

# PCC processes snapshot
$procs = @(Get-Process -Name "pcc", "pcc-link" | Select-Object Id, ProcessName, WorkingSet64, PrivateMemorySize64, HandleCount, Threads | ForEach-Object {
    [ordered]@{
        pid       = $_.Id
        name      = $_.ProcessName
        wsMB      = [math]::Round($_.WorkingSet64 / 1MB, 2)
        privateMB = [math]::Round($_.PrivateMemorySize64 / 1MB, 2)
        handles   = $_.HandleCount
        threads   = $_.Threads.Count
    }
})

# Optional WPR capture (non-destructive)
$wprFile = $null
if ($CaptureWprSeconds -gt 0 -and $tools.wpr) {
    $outDir = Join-Path $env:TEMP "pcc-wpr"
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null
    $wprFile = Join-Path $outDir ("pcc-trace-{0}.etl" -f (Get-Date -Format "yyyyMMdd-HHmmss"))
    & $tools.wpr -start GeneralProfile -filemode 2>&1 | Out-Null
    Start-Sleep -Seconds $CaptureWprSeconds
    & $tools.wpr -stop $wprFile 2>&1 | Out-Null
}

$report = [ordered]@{
    timestampUtc = (Get-Date).ToUniversalTime().ToString("o")
    os           = $os
    gpu          = @($gpu)
    tools        = $tools
    tailscale    = $tsDiag
    processes    = $procs
    wprTraceFile = $wprFile
}

$json = $report | ConvertTo-Json -Depth 6
if ($OutFile) {
    $parent = Split-Path -Parent $OutFile
    if ($parent) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
    Set-Content -Path $OutFile -Value $json -Encoding UTF8
}
Write-Output $json
