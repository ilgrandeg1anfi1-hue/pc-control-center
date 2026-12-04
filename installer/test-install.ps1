# Elevated installer test on this PC: upgrade over the current install, silent uninstall (data kept), reinstall.
# Settings, password and history survive (silent uninstall never purges). If the service is missing at the end,
# the last build is redeployed with dev-deploy.ps1. Result in dist-installer\test-install.log.
$ErrorActionPreference = 'Continue'
$root = Split-Path $PSScriptRoot
$setup = Get-ChildItem "$root\dist-installer\PCControlCenter-Setup-*.exe" | Sort-Object LastWriteTime | Select-Object -Last 1
$app = 'C:\Program Files\PC Control Center'
$data = "$env:ProgramData\PCControlCenter"
$log = "$root\dist-installer\test-install.log"
"test $(Get-Date -f s) $($setup.Name)" | Set-Content $log
function Check($ok, $msg) { "$(if ($ok) { 'ok  ' } else { 'FAIL' }) $msg" | Add-Content $log }
function State { try { Invoke-RestMethod http://127.0.0.1:47100/api/auth/state -TimeoutSec 5 } catch { $null } }
function WaitUp { for ($i = 0; $i -lt 40 -and -not (State); $i++) { Start-Sleep -Milliseconds 500 } }

$p = Start-Process $setup.FullName '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -Wait -PassThru
Check ($p.ExitCode -eq 0) "upgrade install exit $($p.ExitCode)"
WaitUp
Check ((Get-Service PCControlCenter -ErrorAction SilentlyContinue).Status -eq 'Running') 'service running after upgrade'
$s = State
Check ($s -and -not $s.setup) 'web answers and keeps the configured password'
Check (Test-Path "$app\unins000.exe") 'uninstaller registered'
$n = (Get-ChildItem "$app\wwwroot\assets").Count; $want = (Get-ChildItem "$root\dist\wwwroot\assets").Count
Check ($n -eq $want) "no stale web assets after upgrade ($n files, expected $want)"

$p = Start-Process "$app\unins000.exe" '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -Wait -PassThru
Start-Sleep 3 # the uninstaller copies itself to temp and returns early
for ($i = 0; $i -lt 40 -and (Test-Path "$app\pcc.exe"); $i++) { Start-Sleep -Milliseconds 500 }
Check (-not (Get-Service PCControlCenter -ErrorAction SilentlyContinue)) 'service removed by uninstall'
Check (-not (Test-Path "$app\pcc.exe")) 'program files removed'
Check (Test-Path "$data\pcc.db") 'data kept on silent uninstall'
Check (-not (Get-Process pcc -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$app*" })) 'no process left'

# fresh install without "Avvia con Windows": running now, on demand at boot
$p = Start-Process $setup.FullName '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /MERGETASKS="!autostart"' -Wait -PassThru
Check ($p.ExitCode -eq 0) "reinstall without autostart exit $($p.ExitCode)"
WaitUp
Check ((Get-Service PCControlCenter -ErrorAction SilentlyContinue).Status -eq 'Running') 'service running after reinstall'
$s = State
Check ($s -and -not $s.setup) 'configuration survived uninstall + reinstall'
Check ((Get-Service PCControlCenter).StartType -eq 'Manual') 'without autostart: start type Manual'

# an upgrade keeps the current choice (it may come from Impostazioni, Avvio)
$p = Start-Process $setup.FullName '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -Wait -PassThru
Check ($p.ExitCode -eq 0) "upgrade exit $($p.ExitCode)"
WaitUp
Check ((Get-Service PCControlCenter).StartType -eq 'Manual') 'upgrade keeps Manual'

# fresh install with the default: starts with Windows (the state the PC is left in)
$p = Start-Process "$app\unins000.exe" '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -Wait -PassThru
Start-Sleep 3
for ($i = 0; $i -lt 40 -and (Test-Path "$app\pcc.exe"); $i++) { Start-Sleep -Milliseconds 500 }
$p = Start-Process $setup.FullName '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -Wait -PassThru
WaitUp
Check ((Get-Service PCControlCenter).StartType -eq 'Automatic') 'fresh default install: start type Automatic'
Check ((Get-Service PCControlCenter).Status -eq 'Running') 'service running at the end'

if (-not (Get-Service PCControlCenter -ErrorAction SilentlyContinue)) {
  'RESTORE: service missing, redeploying dist' | Add-Content $log
  & "$PSScriptRoot\dev-deploy.ps1"
}
'done' | Add-Content $log
