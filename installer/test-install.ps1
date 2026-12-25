# Elevated installer test. Runs on a clean machine (CI) or on a PC that already has PC Control Center installed.
#   -Setup      installer under test (default: the newest in dist-installer)
#   -Previous   older installer installed first (clean machine: upgrade test from a real older version)
#   -Configure  set a throwaway password when the install is still unconfigured (CI only: never on a real PC)
#   -Purge      end with an uninstall that deletes the data (CI only)
#   -Portable   portable zip to start and check
# Covers: upgrade (as the service runs it for its own updates) keeps data, failed upgrade restores the previous version, no backup or a
# setup killed halfway leave a service that starts, silent uninstall keeps data, reinstall, start type kept, no duplicate uninstall entries,
# Start menu entry, port reservation (no other program can listen on 47100), purge, portable. Exit code = number of failures.
param([string]$Setup, [string]$Previous, [switch]$Configure, [switch]$Purge, [string]$Portable)
$ErrorActionPreference = 'Continue'
$root = Split-Path $PSScriptRoot
if (-not $Setup) { $Setup = (Get-ChildItem "$root\dist-installer\PCControlCenter-Setup-*.exe" | Sort-Object LastWriteTime | Select-Object -Last 1).FullName }
$version = [regex]::Match((Split-Path $Setup -Leaf), 'Setup-(.+)\.exe$').Groups[1].Value
$app = "$env:ProgramFiles\PC Control Center"
$data = "$env:ProgramData\PCControlCenter"
$link = "$env:ProgramData\Microsoft\Windows\Start Menu\Programs\PC Control Center.lnk"
$log = "$root\dist-installer\test-install.log"
New-Item -ItemType Directory -Force (Split-Path $log) | Out-Null
"test $(Get-Date -f s) $(Split-Path $Setup -Leaf) previous=$(if ($Previous) { Split-Path $Previous -Leaf } else { 'installed' })" | Set-Content $log
$script:fails = 0
function Check($ok, $msg) { $line = "$(if ($ok) { 'ok  ' } else { $script:fails++; 'FAIL' }) $msg"; $line | Add-Content $log; Write-Host $line }
function State { try { Invoke-RestMethod http://127.0.0.1:47100/api/auth/state -TimeoutSec 5 } catch { $null } }
function WaitUp { for ($i = 0; $i -lt 60 -and -not (State); $i++) { Start-Sleep -Milliseconds 500 }; State }
function Run($exe, $argList) { (Start-Process $exe $argList -Wait -PassThru).ExitCode }
function Install($exe, $extra = '') { Run $exe "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART $extra /LOG=`"$root\dist-installer\setup-$(Get-Date -f HHmmss).log`"" }
# the updater in the service: SYSTEM, session 0, a temporary folder of its own (Updates.cs)
function InstallAsService($exe) {
  $tmp = "$data\updates\tmp"; New-Item -ItemType Directory -Force $tmp | Out-Null
  $run = "`$env:TEMP = `$env:TMP = '$tmp'; exit (Start-Process '$exe' '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG=$data\updates\update.log' -Wait -PassThru).ExitCode"
  Register-ScheduledTask PccTestUpdate -User SYSTEM -Force -Action (New-ScheduledTaskAction -Execute powershell.exe -Argument "-NoProfile -ExecutionPolicy Bypass -Command `"$run`"") | Out-Null
  Start-ScheduledTask PccTestUpdate
  $i = 0; do { Start-Sleep 2 } while ((Get-ScheduledTask PccTestUpdate).State -ne 'Ready' -and $i++ -lt 300)
  (Get-ScheduledTaskInfo PccTestUpdate).LastTaskResult
  Unregister-ScheduledTask PccTestUpdate -Confirm:$false
  Copy-Item "$data\updates\update.log" "$root\dist-installer\update-as-service.log" -ErrorAction SilentlyContinue
}
function Uninstall($extra = '') {
  $code = Run "$app\unins000.exe" "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART $extra"
  Start-Sleep 3 # the uninstaller copies itself to temp and returns early
  for ($i = 0; $i -lt 60 -and (Test-Path "$app\pcc.exe"); $i++) { Start-Sleep -Milliseconds 500 }
  $code
}
function FileVer { if (Test-Path "$app\pcc.exe") { (Get-Item "$app\pcc.exe").VersionInfo.ProductVersion -replace '\+.*$', '' } }
function Entries { @(Get-ChildItem HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall, HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall -ErrorAction SilentlyContinue |
  Where-Object { (Get-ItemProperty $_.PSPath).DisplayName -eq 'PC Control Center' }).Count }
$H = @{ 'X-PCC' = '1' }
function Post($path, $body, $cookie) { $h = $H.Clone(); if ($cookie) { $h.Cookie = $cookie }; Invoke-WebRequest "http://127.0.0.1:47100$path" -Method Post -Headers $h -ContentType 'application/json' -Body ($body | ConvertTo-Json) }
function Cookie($r) { (@($r.Headers['Set-Cookie'])[0] -split ';')[0] }
function Login { try { Cookie (Post '/api/auth/login' @{ password = $script:pw }) } catch { $null } }
# the service's port reservation (PortGuard): an administrator binds it only through the reservation's token
Add-Type -Namespace Pcc -Name Port -MemberDefinition '[DllImport("iphlpapi.dll")] public static extern uint LookupPersistentTcpPortReservation(ushort s, ushort n, out ulong t);'
$PortN = [uint16]0xFCB7 # 47100 in network byte order
function Reserved { $t = [uint64]0; [Pcc.Port]::LookupPersistentTcpPortReservation($PortN, 1, [ref]$t) -eq 0 }
function Hold {
  $s = [System.Net.Sockets.Socket]::new('InterNetwork', 'Stream', 'Tcp')
  if (Reserved) { $t = [uint64]0; [Pcc.Port]::LookupPersistentTcpPortReservation($PortN, 1, [ref]$t) | Out-Null
    $s.IOControl([int]-1744830362, [BitConverter]::GetBytes($t), $null) | Out-Null }
  $s.Bind([System.Net.IPEndPoint]::new([System.Net.IPAddress]::Loopback, 47100)); $s.Listen(1); $s
}
function CanBind { try { $l = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Any, 47100); $l.Start(); $l.Stop(); $true } catch { $false } }
function Get-Api($path, $cookie) { Invoke-RestMethod "http://127.0.0.1:47100$path" -Headers @{ Cookie = $cookie } }

# 1. starting point
if ($Previous) {
  Check ((Install $Previous) -eq 0) "install previous $(Split-Path $Previous -Leaf)"
}
$s0 = WaitUp
Check ($null -ne $s0) 'service answers before the upgrade'
$prevVer = FileVer
$startType = (Get-Service PCControlCenter -ErrorAction SilentlyContinue).StartType
$script:pw = $null
if ($Configure -and $s0.setup) {
  $script:pw = 'Ci-' + [guid]::NewGuid().ToString('N')
  $c = Cookie (Post '/api/auth/setup' @{ code = (Get-Content "$data\setup-code.txt").Trim(); password = $script:pw })
  Post '/api/auth/confirm' @{ password = $script:pw } $c | Out-Null
  Post '/api/settings' @{ idleMinutes = 77 } $c | Out-Null
  Check ((Get-Api '/api/settings' $c).idleMinutes -eq 77) 'configured: password and a setting'
  $s0 = State # the state every later step must keep
}
function SameConfig($what) {
  $s = WaitUp
  Check ($s -and $s.setup -eq $s0.setup) "$what`: configuration state kept (setup=$($s.setup))"
  if ($script:pw) {
    $c = Login
    Check ($null -ne $c) "$what`: the password still works"
    if ($c) { Check ((Get-Api '/api/settings' $c).idleMinutes -eq 77) "$what`: settings kept" }
  }
}

# 2. an upgrade whose new version cannot start (port held by another program) restores the previous one
Stop-Service PCControlCenter -Force
$hold = Hold
Install $Setup | Out-Null
Check ((FileVer) -eq $prevVer) "failed upgrade restored the previous version ($(FileVer), expected $prevVer)"
Check (Test-Path "$data\pcc.db") 'failed upgrade: database in place'
$hold.Close()
Start-Service PCControlCenter -ErrorAction SilentlyContinue
SameConfig 'after restore'

# nobody is looking and the version in use cannot be saved first (here a file sits where its copy goes): nothing is touched
Remove-Item "$data\rollback" -Recurse -Force -ErrorAction SilentlyContinue # left by the failed upgrade
Set-Content "$data\rollback" 'x'
Check ((Install $Setup) -eq 7) 'no backup: the silent setup gives up'
Remove-Item "$data\rollback"
Check ((FileVer) -eq $prevVer) "no backup: still the previous version ($(FileVer))"
SameConfig 'no backup'
Check ((Invoke-WebRequest http://127.0.0.1:47100/ -UseBasicParsing).Content -match 'id="app"') 'no backup: the pages are still there'

# the PC is turned off halfway: at the next start Windows has to start the service, whatever version it is
Start-Process $Setup '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART'
for ($i = 0; $i -lt 600 -and -not (Test-Path "$data\rollback\app\pcc.exe"); $i++) { Start-Sleep -Milliseconds 100 }
Get-Process PCControlCenter-Setup-* | Stop-Process -Force
Check ((Get-Service PCControlCenter).Status -eq 'Stopped') 'setup killed halfway: the service was stopped'
Check ((Get-Service PCControlCenter).StartType -eq $startType) "setup killed halfway: start type $((Get-Service PCControlCenter).StartType), expected $startType"
Wait-Process robocopy -Timeout 60 -ErrorAction SilentlyContinue # the copy it had started

# 3. upgrade
Check ((InstallAsService $Setup) -eq 0) "upgrade to $version, run as the service does"
SameConfig 'after upgrade'
Check ((FileVer) -eq $version) "version $(FileVer)"
Check ((Get-Service PCControlCenter).Status -eq 'Running') 'service running'
Check ((Get-Service PCControlCenter).StartType -eq $startType) "start type kept ($startType)"
Check (Test-Path $link) 'Start menu entry'
Check (-not (Test-Path "$data\rollback")) 'backup of the previous version removed after success'
Check ((Entries) -eq 1) "one entry in Apps & features ($(Entries))"
Check (Test-Path "$app\pcc-link.exe") 'WebRTC sidecar installed'
Check (Reserved) 'port 47100 reserved (persistent TCP port reservation)'
Check (-not (CanBind)) 'no other program can listen on port 47100 (not even an administrator without the token)'
Stop-Service PCControlCenter -Force
Check (-not (CanBind)) 'service stopped: port 47100 still cannot be taken'
Start-Service PCControlCenter
Check ($null -ne (WaitUp)) 'service restarts on the reserved port'
$cam = 'HKLM:\SOFTWARE\Classes\CLSID\{7B6E5C0A-93D4-4E0B-9C31-2D8F41A6E5B7}'
Check ((Test-Path "$app\pcc-cam.dll") -and (Get-ItemProperty "$cam\InprocServer32" -ErrorAction SilentlyContinue).'(default)' -eq "$app\pcc-cam.dll") 'virtual camera registered'
$fw = Get-NetFirewallRule -DisplayName 'PC Control Center Link' -ErrorAction SilentlyContinue
$fwAddr = if ($fw) { $fw | Get-NetFirewallAddressFilter }
Check ($fw -and $fw.Direction -eq 'Inbound' -and $fw.Action -eq 'Allow' -and ($fw | Get-NetFirewallPortFilter).Protocol -eq 'UDP' -and
  ($fw | Get-NetFirewallApplicationFilter).Program -eq "$app\pcc-link.exe" -and "$($fwAddr.RemoteAddress)" -match '100\.64\.0\.0' -and "$($fwAddr.RemoteAddress)" -match 'fd7a:115c:a1e0::' -and @($fwAddr.RemoteAddress).Count -eq 2) 'firewall: UDP in for pcc-link.exe from the tailnet only'
$n = (Get-ChildItem "$app\wwwroot\assets").Count; $want = (Get-ChildItem "$root\dist\wwwroot\assets" -ErrorAction SilentlyContinue).Count
if ($want) { Check ($n -eq $want) "no stale web assets ($n files, expected $want)" }
if ($script:pw) { $c = Login; $u = Get-Api '/api/update' $c; Check ($u.current -eq $version -and $u.canInstall) "updater: current $($u.current), can install $($u.canInstall)" }

# 4. silent uninstall keeps the data
Uninstall | Out-Null
Check (-not (Get-Service PCControlCenter -ErrorAction SilentlyContinue)) 'uninstall: service removed'
Check (-not (Test-Path "$app\pcc.exe")) 'uninstall: program files removed'
Check (-not (Test-Path $link)) 'uninstall: Start menu entry removed'
Check (Test-Path "$data\pcc.db") 'uninstall: data kept'
Check (-not (Get-Process pcc -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$app*" })) 'uninstall: no process left'
Check ((Entries) -eq 0) 'uninstall: Apps & features entry removed'
Check (-not (Get-NetFirewallRule -DisplayName 'PC Control Center Link' -ErrorAction SilentlyContinue)) 'uninstall: firewall rule removed'
Check (-not (Test-Path $cam)) 'uninstall: virtual camera removed'
Check (-not (Reserved)) 'uninstall: port reservation removed'

# 5. reinstall without autostart, then an upgrade keeps that choice
Check ((Install $Setup '/MERGETASKS="!autostart"') -eq 0) 'reinstall without autostart'
SameConfig 'after reinstall'
Check ((Get-Service PCControlCenter).StartType -eq 'Manual') 'without autostart: Manual'
Install $Setup | Out-Null
WaitUp | Out-Null
Check ((Get-Service PCControlCenter).StartType -eq 'Manual') 'upgrade keeps Manual'

# 6. end state
if ($Purge) {
  Uninstall '/PURGE' | Out-Null
  Check (-not (Test-Path $data)) 'uninstall /PURGE: data deleted'
  Check (-not (Get-Service PCControlCenter -ErrorAction SilentlyContinue)) 'uninstall /PURGE: service removed'
} else {
  # back to a default install, then the start type found at the beginning
  Uninstall | Out-Null
  Install $Setup | Out-Null
  WaitUp | Out-Null
  if ($startType -eq 'Manual') { Set-Service PCControlCenter -StartupType Manual }
  Check ((Get-Service PCControlCenter).Status -eq 'Running') 'service running at the end'
  Check ((Get-Service PCControlCenter).StartType -eq $startType) "start type at the end: $startType"
  SameConfig 'at the end'
}

# 7. portable
if ($Portable) {
  $dir = Join-Path ([IO.Path]::GetTempPath()) "pcc-portable-$PID"
  Expand-Archive $Portable $dir -Force
  $p = Start-Process "$dir\pcc.exe" -PassThru -WindowStyle Minimized
  $port = $null
  for ($i = 0; $i -lt 60 -and -not $port; $i++) {
    Start-Sleep -Milliseconds 500
    # the port this pcc.exe listens on (47100 may be the installed service's)
    $q = (Get-NetTCPConnection -OwningProcess $p.Id -State Listen -ErrorAction SilentlyContinue | Select-Object -First 1).LocalPort
    if ($q) { try { if (Invoke-RestMethod "http://127.0.0.1:$q/api/auth/state" -TimeoutSec 1) { $port = $q } } catch {} }
  }
  Check ($null -ne $port) "portable answers (port $port)"
  Check (Test-Path "$dir\data\setup-code.txt") 'portable: data folder next to pcc.exe'
  Check ((Run "$dir\pcc.exe" 'install') -eq 3) 'portable: refuses to install the service from its folder'
  Stop-Process $p -Force -ErrorAction SilentlyContinue
  Start-Sleep 1
  Remove-Item $dir -Recurse -Force -ErrorAction SilentlyContinue
}

"done: $script:fails failed" | Add-Content $log
Write-Host "done: $script:fails failed"
exit $script:fails
