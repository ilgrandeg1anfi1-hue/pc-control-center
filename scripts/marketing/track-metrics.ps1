<#
.SYNOPSIS
    PC Control Center — Automated Launch & Growth Metrics Tracker (Privacy-Respecting).
.DESCRIPTION
    Collects GitHub repository metrics (stars, forks, watchers, open issues),
    release download counts (latest & cumulative), and — when authenticated with `gh`
    having repo push scope — GitHub Traffic views, clones, and top referral sources.
    Appends daily snapshots to marketing/analytics/metrics-history.csv and generates
    marketing/analytics/LATEST_REPORT.md.
#>
param(
    [string]$Repo = "ilgrandeg1anfi1-hue/pc-control-center"
)

$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$OutDir = Join-Path $Root "marketing\analytics"
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$CsvPath = Join-Path $OutDir "metrics-history.csv"
$JsonPath = Join-Path $OutDir "latest-snapshot.json"
$ReportPath = Join-Path $OutDir "LATEST_REPORT.md"

$Headers = @{ "User-Agent" = "PCC-Launch-Tracker" }
$Timestamp = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
$DateStr = (Get-Date).ToUniversalTime().ToString("yyyy-MM-dd")

# 1. Public Repo Metadata
$repoData = Invoke-RestMethod -Uri "https://api.github.com/repos/$Repo" -Headers $Headers
$stars = [int]$repoData.stargazers_count
$forks = [int]$repoData.forks_count
$watchers = [int]$repoData.subscribers_count
$openIssues = [int]$repoData.open_issues_count

# 2. Release Downloads (All Releases + Latest)
$releases = Invoke-RestMethod -Uri "https://api.github.com/repos/$Repo/releases?per_page=30" -Headers $Headers
$totalDownloads = 0
$installerDownloads = 0
$portableDownloads = 0
$latestTag = ""
$latestDownloads = 0

if ($releases.Count -gt 0) {
    $latestTag = $releases[0].tag_name
    foreach ($a in $releases[0].assets) {
        if ($a.name -match '\.(exe|zip)$') {
            $latestDownloads += [int]$a.download_count
        }
    }
}

foreach ($rel in $releases) {
    foreach ($a in $rel.assets) {
        $c = [int]$a.download_count
        if ($a.name -match '\.exe$') { $installerDownloads += $c; $totalDownloads += $c }
        elseif ($a.name -match '\.zip$') { $portableDownloads += $c; $totalDownloads += $c }
    }
}

# 3. GitHub Traffic API (requires authenticated `gh` with repo maintainer scope; gracefully degrades)
$views14d = $null
$uniques14d = $null
$clones14d = $null
$referrers = @()
$trafficNote = "Not fetched (run ``gh auth login`` as repo owner to unlock 14-day views, clones & referrers)."

$ghCmd = Get-Command gh -ErrorAction SilentlyContinue
if ($ghCmd) {
    try {
        $vRaw = & gh api "repos/$Repo/traffic/views" 2>$null
        if ($LASTEXITCODE -eq 0 -and $vRaw) {
            $vObj = $vRaw | ConvertFrom-Json
            $views14d = [int]$vObj.count
            $uniques14d = [int]$vObj.uniques
            $trafficNote = "Authenticated via GitHub CLI."
        }
        $cRaw = & gh api "repos/$Repo/traffic/clones" 2>$null
        if ($LASTEXITCODE -eq 0 -and $cRaw) {
            $cObj = $cRaw | ConvertFrom-Json
            $clones14d = [int]$cObj.count
        }
        $rRaw = & gh api "repos/$Repo/traffic/popular/referrers" 2>$null
        if ($LASTEXITCODE -eq 0 -and $rRaw) {
            $referrers = $rRaw | ConvertFrom-Json
        }
    } catch {
        # Keep graceful fallback
    }
}

# 4. Compute conversion metrics where available
$dlPerUnique = if ($uniques14d -and $uniques14d -gt 0) { [math]::Round(($latestDownloads / $uniques14d) * 100, 2) } else { $null }
$starPerUnique = if ($uniques14d -and $uniques14d -gt 0) { [math]::Round(($stars / $uniques14d) * 100, 2) } else { $null }

$snapshot = [PSCustomObject]@{
    timestamp          = $Timestamp
    date               = $DateStr
    repo               = $Repo
    latest_tag         = $latestTag
    stars              = $stars
    forks              = $forks
    watchers           = $watchers
    open_issues        = $openIssues
    latest_downloads   = $latestDownloads
    total_downloads    = $totalDownloads
    installer_dl_total = $installerDownloads
    portable_dl_total  = $portableDownloads
    views_14d          = $views14d
    unique_visitors_14d = $uniques14d
    clones_14d         = $clones14d
    referrers          = $referrers
}

# Save JSON snapshot
$snapshot | ConvertTo-Json -Depth 5 | Set-Content -Path $JsonPath -Encoding UTF8

# Append to CSV history
$csvRow = [PSCustomObject]@{
    timestamp           = $Timestamp
    date                = $DateStr
    latest_tag          = $latestTag
    stars               = $stars
    forks               = $forks
    open_issues         = $openIssues
    latest_downloads    = $latestDownloads
    total_downloads     = $totalDownloads
    installer_dl_total  = $installerDownloads
    portable_dl_total   = $portableDownloads
    views_14d           = if ($null -ne $views14d) { $views14d } else { "" }
    unique_visitors_14d = if ($null -ne $uniques14d) { $uniques14d } else { "" }
    clones_14d          = if ($null -ne $clones14d) { $clones14d } else { "" }
}

if (Test-Path $CsvPath) {
    $csvRow | Export-Csv -Path $CsvPath -Append -NoTypeInformation -Encoding UTF8
} else {
    $csvRow | Export-Csv -Path $CsvPath -NoTypeInformation -Encoding UTF8
}

# Compute deltas from previous snapshot if available
$history = @(Import-Csv -Path $CsvPath)
$deltaStars = 0
$deltaDl = 0
if ($history.Count -ge 2) {
    $prev = $history[$history.Count - 2]
    $deltaStars = $stars - [int]$prev.stars
    $deltaDl = $totalDownloads - [int]$prev.total_downloads
}

# Build Markdown KPI Report
$refLines = if ($referrers.Count -gt 0) {
    ($referrers | ForEach-Object { "| ``$($_.referrer)`` | $($_.count) | $($_.uniques) |" }) -join "`n"
} else {
    "| *(none yet or unauthenticated)* | - | - |"
}

$md = @"
# PC Control Center — Launch KPI Snapshot

- **Captured (UTC):** ``$Timestamp``
- **Repository:** [$Repo](https://github.com/$Repo)
- **Latest Release:** ``$latestTag``
- **Traffic API:** $trafficNote

## Core Funnel KPIs

| Metric | Current Value | Delta vs Previous |
|---|---:|---:|
| **GitHub Stars** | **$stars** | $(if ($deltaStars -ge 0) { "+$deltaStars" } else { "$deltaStars" }) |
| **GitHub Forks** | $forks | - |
| **Open Issues / PRs** | $openIssues | - |
| **Latest Release Binary Downloads ($latestTag)** | **$latestDownloads** | - |
| **Cumulative Binary Downloads (All Releases)** | **$totalDownloads** ($installerDownloads setup / $portableDownloads portable) | $(if ($deltaDl -ge 0) { "+$deltaDl" } else { "$deltaDl" }) |
| **14-Day Repo Views** | $(if ($null -ne $views14d) { $views14d } else { "N/A (auth needed)" }) | - |
| **14-Day Unique Visitors** | $(if ($null -ne $uniques14d) { $uniques14d } else { "N/A (auth needed)" }) | - |
| **14-Day Git Clones** | $(if ($null -ne $clones14d) { $clones14d } else { "N/A (auth needed)" }) | - |

## Top Referral Sources (14 Days)

| Referrer | Views | Unique Visitors |
|---|---:|---:|
$refLines

## Historical Log
Stored in ``marketing/analytics/metrics-history.csv`` ($($history.Count) snapshot(s) recorded).
Re-run daily during launch week:
``````powershell
pwsh scripts/marketing/track-metrics.ps1
``````
"@

Set-Content -Path $ReportPath -Value $md -Encoding UTF8
Write-Output "TRACKER OK: Stars=$stars | Forks=$forks | Latest($latestTag)=$latestDownloads dl | Total=$totalDownloads dl ($installerDownloads exe / $portableDownloads zip) | Views14d=$views14d | Report -> $ReportPath"
