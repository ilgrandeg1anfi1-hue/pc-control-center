# Dev deploy (elevated): copy the published build to Program Files and (re)install/restart the service.
# Program Files is admin-only, so the SYSTEM service never runs user-writable binaries.
param([string]$From = "$PSScriptRoot\..\dist")
$ErrorActionPreference = 'Stop'
$dest = 'C:\Program Files\PC Control Center'
$log = "$PSScriptRoot\..\dist-deploy.log"
"deploy $(Get-Date -f s)" | Set-Content $log
$prevStart = $null
try {
  if ($svc = Get-Service PCControlCenter -ErrorAction SilentlyContinue) {
    $prevStart = $svc.StartType
    # Disable first so a scheduled SCM recovery restart cannot lock pcc.exe during robocopy
    Set-Service PCControlCenter -StartupType Disabled -ErrorAction SilentlyContinue
    Stop-Service PCControlCenter -Force -ErrorAction SilentlyContinue
    for ($i = 0; $i -lt 30 -and (Get-Process pcc, pcc-link -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$dest*" }); $i++) { Start-Sleep -Milliseconds 500 }
  }
  # Windows' camera service keeps pcc-cam.dll open; it starts again by itself when a program opens a camera
  if (Test-Path "$dest\pcc-cam.dll") { Stop-Service FrameServerMonitor, FrameServer -Force -ErrorAction SilentlyContinue }
  # previous build kept for rollback: run this script with -From "C:\Program Files\PC Control Center.prev"
  $prev = "$dest.prev"
  $backedUp = $false
  if ((Test-Path "$dest\pcc.exe") -and ((Resolve-Path $From).Path -ne $prev)) {
    robocopy $dest $prev /MIR /NFL /NDL /NJH /NJS /R:2 /W:1 | Out-Null
    if ($LASTEXITCODE -lt 8) { $backedUp = $true }
  }
  New-Item -ItemType Directory -Force $dest | Out-Null
  # keep the Inno uninstaller (not in dist); robocopy codes of 8 and above are failures (e.g. pcc.exe still locked)
  robocopy $From $dest /MIR /XF unins000.exe unins000.dat /NFL /NDL /NJH /NJS /R:2 /W:1 | Out-Null
  if ($LASTEXITCODE -ge 8) { throw "copy to $dest failed (robocopy $LASTEXITCODE)" }
  $installArgs = @('install')
  if ($prevStart -eq 'Manual') { $installArgs += '--manual' }
  & "$dest\pcc.exe" @installArgs 2>&1 | Add-Content $log
  if ($LASTEXITCODE -ne 0) { throw "pcc.exe install failed (exit $LASTEXITCODE)" }
  Start-Sleep 4
  (Get-Service PCControlCenter | Select-Object Status, StartType | Out-String) | Add-Content $log
  Get-Process pcc -ErrorAction SilentlyContinue | ForEach-Object { "pid $($_.Id) session $($_.SessionId)" } | Add-Content $log
} catch {
  "ERROR: $_" | Add-Content $log
  if ($backedUp -and (Test-Path "$prev\pcc.exe")) {
    "ROLLBACK: restoring previous build from $prev" | Add-Content $log
    robocopy $prev $dest /MIR /XF unins000.exe unins000.dat /NFL /NDL /NJH /NJS /R:2 /W:1 | Out-Null
  }
  if ($prevStart -and $prevStart -ne 'Disabled') {
    Set-Service PCControlCenter -StartupType $prevStart -ErrorAction SilentlyContinue
    Start-Service PCControlCenter -ErrorAction SilentlyContinue
  }
  throw
}
