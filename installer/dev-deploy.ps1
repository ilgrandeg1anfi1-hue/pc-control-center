# Dev deploy (elevated): copy the published build to Program Files and (re)install/restart the service.
# Program Files is admin-only, so the SYSTEM service never runs user-writable binaries.
param([string]$From = "$PSScriptRoot\..\dist")
$ErrorActionPreference = 'Stop'
$dest = 'C:\Program Files\PC Control Center'
$log = "$PSScriptRoot\..\dist-deploy.log"
"deploy $(Get-Date -f s)" | Set-Content $log
try {
  if (Get-Service PCControlCenter -ErrorAction SilentlyContinue) {
    Stop-Service PCControlCenter -Force
    for ($i = 0; $i -lt 30 -and (Get-Process pcc, pcc-link -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$dest*" }); $i++) { Start-Sleep -Milliseconds 500 }
  }
  # Windows' camera service keeps pcc-cam.dll open; it starts again by itself when a program opens a camera
  if (Test-Path "$dest\pcc-cam.dll") { Stop-Service FrameServerMonitor, FrameServer -Force -ErrorAction SilentlyContinue }
  # previous build kept for rollback: run this script with -From "C:\Program Files\PC Control Center.prev"
  $prev = "$dest.prev"
  if ((Test-Path "$dest\pcc.exe") -and ((Resolve-Path $From).Path -ne $prev)) { robocopy $dest $prev /MIR /NFL /NDL /NJH /NJS /R:2 /W:1 | Out-Null }
  New-Item -ItemType Directory -Force $dest | Out-Null
  # keep the Inno uninstaller (not in dist); robocopy codes of 8 and above are failures (e.g. pcc.exe still locked)
  robocopy $From $dest /MIR /XF unins000.exe unins000.dat /NFL /NDL /NJH /NJS /R:2 /W:1 | Out-Null
  if ($LASTEXITCODE -ge 8) { throw "copy to $dest failed (robocopy $LASTEXITCODE)" }
  & "$dest\pcc.exe" install 2>&1 | Add-Content $log
  Start-Sleep 4
  (Get-Service PCControlCenter | Select-Object Status, StartType | Out-String) | Add-Content $log
  Get-Process pcc -ErrorAction SilentlyContinue | ForEach-Object { "pid $($_.Id) session $($_.SessionId)" } | Add-Content $log
} catch { "ERROR: $_" | Add-Content $log }
