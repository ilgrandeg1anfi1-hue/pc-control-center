; PC Control Center installer (Inno Setup 6). Build: installer\build.ps1 (publishes to dist\ first).
; Installs to Program Files (admin-only, so the SYSTEM service never runs user-writable files) and registers the service.
; the version comes from src\Pcc\Pcc.csproj: build.ps1 passes it as /DAppVersion
#ifndef AppVersion
  #error Build with installer\build.ps1 (it passes /DAppVersion from Pcc.csproj)
#endif

[Setup]
AppId={{6F1C9E52-3B7A-4C55-9D0E-1A2B7C4D8E10}
AppName=PC Control Center
AppVersion={#AppVersion}
VersionInfoVersion={#AppVersion}
AppPublisher=PC Control Center
AppPublisherURL=https://github.com/ilgrandeg1anfi1-hue/pc-control-center
AppSupportURL=https://github.com/ilgrandeg1anfi1-hue/pc-control-center/issues
AppUpdatesURL=https://github.com/ilgrandeg1anfi1-hue/pc-control-center/releases/latest
SetupIconFile=..\src\Pcc\app.ico
DefaultDirName={autopf}\PC Control Center
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir=..\dist-installer
OutputBaseFilename=PCControlCenter-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\pcc.exe
UninstallDisplayName=PC Control Center
CloseApplications=no
#ifdef Sign
; build.ps1 with PCC_SIGN_THUMBPRINT: Authenticode on the setup and on the uninstaller it writes (docs/SIGNING.md)
SignTool=signtool
SignedUninstaller=yes
#endif

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "it"; MessagesFile: "compiler:Languages\Italian.isl"

[CustomMessages]
en.TaskAutostart=Start with Windows (recommended: after a remote power-on, the site becomes reachable again on its own)
it.TaskAutostart=Avvia con Windows (consigliato: dopo un'accensione da remoto il sito torna raggiungibile da solo)
en.TaskTailscale=Install Tailscale, to use it from the phone even away from home
it.TaskTailscale=Installa Tailscale, per usarlo dal telefono anche fuori casa
en.GroupMissing=Missing components (downloaded with winget from official sources, integrity verified):
it.GroupMissing=Componenti mancanti (scaricati con winget dalle fonti ufficiali, integrità verificata):
en.TaskWebView2=Install Microsoft Edge WebView2 Runtime, for the PC window
it.TaskWebView2=Installa Microsoft Edge WebView2 Runtime, per la finestra sul PC
en.RunOpenUi=Open PC Control Center to set it up (the code is in the notification area icon)
it.RunOpenUi=Apri PC Control Center per la configurazione (il codice è nell'icona dell'area di notifica)
en.NoBackup=The installed version could not be saved first (is the disk full?): nothing was changed.
it.NoBackup=Impossibile salvare prima la versione installata (il disco è pieno?): nessuna modifica.
en.WhyNoResponse=the service does not respond
it.WhyNoResponse=il servizio non risponde
en.WhyPort=port 47100 is used by another program: close it and run the setup again
it.WhyPort=la porta 47100 è usata da un altro programma: chiudilo e ripeti il setup
en.WhyCode=code %1
it.WhyCode=codice %1
en.StatusWinget=Installing %1 with winget...
it.StatusWinget=Installazione di %1 con winget...
en.StatusStarting=Starting the PC Control Center service...
it.StatusStarting=Avvio del servizio PC Control Center...
en.StatusRestoring=Restoring the previous version...
it.StatusRestoring=Ripristino della versione precedente...
en.NoteInstalledAuto=Done: service installed and started, starts with Windows.
it.NoteInstalledAuto=Completato: servizio installato e avviato, parte con Windows.
en.NoteInstalledManual=Done: service installed and started, does NOT start with Windows by itself (change it in Settings).
it.NoteInstalledManual=Completato: servizio installato e avviato, NON parte da solo con Windows (lo cambi in Impostazioni).
en.NoteRestored=FAILED: the new version did not start (%1). The previous version was restored, with settings and data.
it.NoteRestored=NON riuscito: la nuova versione non si è avviata (%1). Ripristinata la versione precedente, con impostazioni e dati.
en.NoteRestoreFailed=FAILED: the new version did not start (%1), and the restored previous version does not respond either. Restart the PC and run the setup again.
it.NoteRestoreFailed=NON riuscito: la nuova versione non si è avviata (%1) e anche la versione precedente ripristinata non risponde. Riavvia il PC e ripeti il setup.
en.MsgRestored=Update failed (%1): the previous version was restored.
it.MsgRestored=Aggiornamento non riuscito (%1): è stata ripristinata la versione precedente.
en.NoteNoService=FAILED: the service did not start (%1). Run the setup again; if it happens again, open a Command Prompt as administrator and run "pcc.exe install" in the program folder to read the error.
it.NoteNoService=NON riuscito: il servizio non si è avviato (%1). Esegui di nuovo il setup; se ripete, apri un prompt da amministratore e lancia "pcc.exe install" nella cartella del programma per leggere l'errore.
en.MsgNoService=The PC Control Center service did not start (%1). Run the setup again.
it.MsgNoService=Il servizio PC Control Center non si è avviato (%1). Esegui di nuovo il setup.
en.NoteTailscalePresent=Done: Tailscale present.
it.NoteTailscalePresent=Completato: Tailscale presente.
en.NoteTailscaleInstalled=Done: Tailscale installed.
it.NoteTailscaleInstalled=Completato: Tailscale installato.
en.NoteTailscaleFailed=To do: Tailscale installation failed (winget is required). Download it from https://tailscale.com/download/windows
it.NoteTailscaleFailed=Da fare: installazione di Tailscale non riuscita (serve winget). Scaricalo da https://tailscale.com/download/windows
en.NoteTailscaleTodo=To do: install Tailscale from https://tailscale.com/download/windows to use it from the phone.
it.NoteTailscaleTodo=Da fare: installa Tailscale da https://tailscale.com/download/windows per usarlo dal telefono.
en.NoteWebView2Present=Done: WebView2 present.
it.NoteWebView2Present=Completato: WebView2 presente.
en.NoteWebView2Installed=Done: WebView2 installed.
it.NoteWebView2Installed=Completato: WebView2 installato.
en.NoteWebView2Optional=Optional: without the WebView2 Runtime, PC Control Center opens in the browser instead of its own window.
it.NoteWebView2Optional=Facoltativo: senza WebView2 Runtime PC Control Center si apre nel browser invece che in una finestra sua.
en.NoteHwinfoOptional=Optional: for more complete temperature and fan readings, install HWiNFO from https://www.hwinfo.com (with "Shared Memory Support" enabled).
it.NoteHwinfoOptional=Facoltativo: per temperature e ventole più complete installa HWiNFO da https://www.hwinfo.com (con "Shared Memory Support" attivo).
en.NoteManualHeader=To do by hand:
it.NoteManualHeader=Da fare a mano:
en.NoteManualTailscale=- Sign in to Tailscale on the PC and on the phone with the same account.
it.NoteManualTailscale=- Accedi a Tailscale sul PC e sul telefono con lo stesso account.
en.NoteManualSite=- In the site: set the password, then Power, Wake-on-LAN (BIOS, FRITZ!Box, VPN and a test).
it.NoteManualSite=- Nel sito: imposta la password, poi Alimentazione, Accensione da remoto (BIOS, FRITZ!Box, VPN e una prova).
en.UninstallPurgeQuestion=Also delete the settings, password and history of PC Control Center?
it.UninstallPurgeQuestion=Eliminare anche impostazioni, password e storico di PC Control Center?
en.UninstallPurgeHint=Choose No to keep them in case of reinstallation.
it.UninstallPurgeHint=Scegli No per conservarli in caso di reinstallazione.

[InstallDelete]
; web assets have hashed names: drop the previous build's so upgrades do not keep serving or storing stale files
Type: filesandordirs; Name: "{app}\wwwroot"

[Files]
Source: "..\dist\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

; Start menu entry: the interface of the installed service (the tray icon opens its own window)
[INI]
Filename: "{app}\PC Control Center.url"; Section: "InternetShortcut"; Key: "URL"; String: "http://127.0.0.1:47100/"
[Icons]
Name: "{autoprograms}\PC Control Center"; Filename: "{app}\PC Control Center.url"; IconFilename: "{app}\pcc.exe"

[UninstallDelete]
Type: files; Name: "{app}\PC Control Center.url"
; assets of a version restored after a failed update are not in the uninstall log
Type: filesandordirs; Name: "{app}\wwwroot"

; Components already present are not offered. Missing ones install only if ticked (consent), through winget:
; official manifests, the installer's SHA-256 is checked by winget against the manifest before it runs.
[Tasks]
; first install: checked by default; interactive upgrade when autostart was disabled: offer to turn it back on (silent upgrades keep the existing choice)
Name: "autostart"; Description: "{cm:TaskAutostart}"; Check: not IsUpgrade
Name: "enable_autostart"; Description: "{cm:TaskAutostart}"; Check: IsManualUpgrade; Flags: unchecked
Name: "tailscale"; Description: "{cm:TaskTailscale}"; GroupDescription: "{cm:GroupMissing}"; Check: not TailscaleInstalled; Flags: unchecked
Name: "webview2"; Description: "{cm:TaskWebView2}"; GroupDescription: "{cm:GroupMissing}"; Check: not WebView2Installed; Flags: unchecked

[Run]
Filename: "http://127.0.0.1:47100/"; Description: "{cm:RunOpenUi}"; Flags: postinstall shellexec nowait skipifsilent

[Code]
function GetFileAttributesW(lpFileName: string): Cardinal; external 'GetFileAttributesW@kernel32.dll stdcall';
function SetThreadExecutionState(esFlags: Cardinal): Cardinal; external 'SetThreadExecutionState@kernel32.dll stdcall';

function IsReparsePoint(Path: String): Boolean;
var
  Attr: Cardinal;
begin
  Attr := GetFileAttributesW(Path);
  Result := (Attr <> $FFFFFFFF) and ((Attr and $400) <> 0);
end;

// Stops the service and waits until every pcc.exe from {app} (service, helpers, tray) has exited, so files can be replaced.
// Disabled only after a crash (not running, ended badly just now, or stuck and killed here): the recovery actions may start pcc.exe again
// while files are copied. Otherwise the start type stays as it is, or a PC that is turned off halfway would never start the service again,
// with nobody there to notice. "pcc.exe install" sets the start type again; an interrupted setup restores it (DeinitializeSetup).
procedure StopAll();
var
  Code: Integer;
begin
  Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -ExecutionPolicy Bypass -Command "$off = { Set-Service PCControlCenter -StartupType Disabled -ErrorAction SilentlyContinue }; ' +
    'if ((Get-Service PCControlCenter -ErrorAction SilentlyContinue).Status -ne ''Running'') { & $off }; Stop-Service PCControlCenter -Force -ErrorAction SilentlyContinue; ' +
    'if ((Get-CimInstance Win32_Service | Where-Object Name -eq PCControlCenter).ExitCode -ne 0) { & $off }; ' +
    '$p = { Get-Process pcc, pcc-link -ErrorAction SilentlyContinue | Where-Object { $_.Path -like ''' + ExpandConstant('{app}') + '\*'' } }; ' +
    'for ($i = 0; $i -lt 30 -and (& $p); $i++) { Start-Sleep -Milliseconds 500 }; if (& $p) { & $off; & $p | Stop-Process -Force -ErrorAction SilentlyContinue }; Start-Sleep -Milliseconds 500; ' +
    // Windows' camera service may keep pcc-cam.dll open; it starts again by itself when a program opens a camera. Only then: stopping it
    // turns off the webcam of whoever is in a video call
    '$d = ''' + ExpandConstant('{app}') + '\pcc-cam.dll''; if (Test-Path $d) { try { [IO.File]::OpenWrite($d).Close() } catch { Stop-Service FrameServerMonitor, FrameServer -Force -ErrorAction SilentlyContinue } }"',
    '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

var
  Summary: String;
  ExistingStart: Cardinal; // service start type before this setup: 2 auto, 3 manual, 0 = not installed
  HaveBackup, Stopped, Finished: Boolean;

function DataDir(): String;
begin
  Result := ExpandConstant('{commonappdata}\PCControlCenter');
end;

// previous version kept during an upgrade, restored if the new one does not start; inside the data dir (SYSTEM and Administrators only)
function RollbackDir(): String;
begin
  Result := DataDir() + '\rollback';
end;

// robocopy exit codes below 8 mean success
function Robocopy(Src, Dst, Extra: String): Boolean;
var
  Code: Integer;
begin
  Result := Exec(ExpandConstant('{sys}\robocopy.exe'), '"' + Src + '" "' + Dst + '" ' + Extra + ' /R:2 /W:1 /NFL /NDL /NJH /NJS /NP',
    '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code < 8);
end;

// program files and database as they are before the upgrade (a newer version may migrate the database)
procedure Backup();
begin
  if IsReparsePoint(DataDir()) or IsReparsePoint(RollbackDir()) then
  begin
    HaveBackup := False;
    Exit;
  end;
  DelTree(RollbackDir(), True, True, True);
  HaveBackup := Robocopy(ExpandConstant('{app}'), RollbackDir() + '\app', '/MIR')
    and Robocopy(DataDir(), RollbackDir() + '\data', 'pcc.db pcc.db-wal pcc.db-shm')
    and FileExists(RollbackDir() + '\app\pcc.exe');
  if not HaveBackup then DelTree(RollbackDir(), True, True, True); // half a copy is of no use, and the disk may be full
end;

// the web server answers: the service is really up, not only registered
function ServiceAnswers(): Boolean;
var
  Code: Integer;
begin
  Result := Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -ExecutionPolicy Bypass -Command "$end = (Get-Date).AddSeconds(40); while ((Get-Date) -lt $end) { try { Invoke-WebRequest http://127.0.0.1:47100/api/auth/state -UseBasicParsing -TimeoutSec 3 | Out-Null; exit 0 } catch { Start-Sleep -Milliseconds 500 } }; exit 1"',
    '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

// StopAll disabled the service: give it back the start type it had before this setup, and start it
procedure RestoreStart();
var
  Code: Integer;
  Start: String;
begin
  if ExistingStart = 2 then Start := 'auto' else Start := 'demand';
  Exec(ExpandConstant('{sys}\sc.exe'), 'config PCControlCenter start= ' + Start, '', SW_HIDE, ewWaitUntilTerminated, Code);
  Exec(ExpandConstant('{sys}\sc.exe'), 'start PCControlCenter', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

// back to the version before this setup, files and database; the new uninstaller stays (it knows the same paths)
procedure Restore(Args: String);
var
  Code: Integer;
begin
  StopAll();
  Robocopy(RollbackDir() + '\app', ExpandConstant('{app}'), '/MIR /XF unins000.exe unins000.dat');
  DeleteFile(DataDir() + '\pcc.db-wal');
  DeleteFile(DataDir() + '\pcc.db-shm');
  Robocopy(RollbackDir() + '\data', DataDir(), 'pcc.db pcc.db-wal pcc.db-shm');
  // the new version reserved port 47100 (PortGuard); a version before 1.0.0 binds it plainly and could not start with the reservation
  Exec(ExpandConstant('{sys}\netsh.exe'), 'int ipv4 delete excludedportrange protocol=tcp startport=47100 numberofports=1 store=persistent', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Exec(ExpandConstant('{app}\pcc.exe'), Args, '', SW_HIDE, ewWaitUntilTerminated, Code);
  // the old "pcc.exe install" may stop before setting the start type (0.6.0 checks the port first): never leave the service disabled
  RestoreStart();
end;

function Why(Code: Integer): String;
begin
  case Code of
    0: Result := CustomMessage('WhyNoResponse');
    4: Result := CustomMessage('WhyPort');
  else
    Result := FmtMessage(CustomMessage('WhyCode'), [IntToStr(Code)]);
  end;
end;

function HasParam(Name: String): Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), Name) = 0 then Result := True;
end;


function InitializeSetup(): Boolean;
begin
  if not RegQueryDWordValue(HKLM, 'SYSTEM\CurrentControlSet\Services\PCControlCenter', 'Start', ExistingStart) then ExistingStart := 0;
  Result := True;
end;

function IsUpgrade(): Boolean;
begin
  Result := ExistingStart <> 0;
end;

function IsManualUpgrade(): Boolean;
begin
  Result := IsUpgrade and (ExistingStart <> 2) and (not WizardSilent);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  // ES_CONTINUOUS or ES_SYSTEM_REQUIRED, until setup ends: an automatic update starts when nobody is using the PC, just before it goes to sleep
  SetThreadExecutionState($80000001);
  StopAll();
  Stopped := True;
  Result := '';
  if not IsUpgrade then Exit;
  Backup();
  // the pages are deleted before the copy: with no backup, a copy or a version that fails leaves the PC without PC Control Center, and here nobody is looking
  if WizardSilent and not HaveBackup then Result := CustomMessage('NoBackup');
end;

// setup stopped the service but ended before installing it again (error or cancel): the previous files are back (Inno rollback),
// so the service gets its start type back and starts
procedure DeinitializeSetup();
begin
  if Stopped and IsUpgrade and not Finished then
  begin
    // [InstallDelete] is not part of Inno's rollback: without this the old service would come back with no pages
    if HaveBackup then Robocopy(RollbackDir() + '\app\wwwroot', ExpandConstant('{app}\wwwroot'), '/MIR');
    RestoreStart();
  end;
end;

procedure Note(Line: String);
begin
  Summary := Summary + Line + #13#10;
end;

function TailscaleInstalled(): Boolean;
begin
  Result := FileExists(ExpandConstant('{commonpf64}\Tailscale\tailscale.exe'));
end;

// WebView2 Runtime registration, as documented by Microsoft (per machine or per user)
function WebView2Installed(): Boolean;
var
  V: String;
begin
  Result := (RegQueryStringValue(HKLM, 'SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', V) and (V <> '') and (V <> '0.0.0.0'))
    or (RegQueryStringValue(HKCU, 'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', V) and (V <> '') and (V <> '0.0.0.0'));
end;

// winget install of one official package; False if winget is missing or the install failed
function Winget(Id, Name: String): Boolean;
var
  Code: Integer;
begin
  WizardForm.StatusLabel.Caption := FmtMessage(CustomMessage('StatusWinget'), [Name]);
  // Never a bare "winget.exe": this elevated setup would search its own folder (usually Downloads) first, and the usual winget is
  // an alias in the user's writable %LOCALAPPDATA%\Microsoft\WindowsApps. The real one sits in the App Installer package under
  // Program Files\WindowsApps (TrustedInstaller only); Appx is imported by full path, not from a module path the user can write.
  // Exit 9: App Installer (winget) is missing.
  Result := Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -ExecutionPolicy Bypass -Command "Import-Module ''' + ExpandConstant('{sys}') + '\WindowsPowerShell\v1.0\Modules\Appx\Appx.psd1''; ' +
    '$d = (Get-AppxPackage Microsoft.DesktopAppInstaller | Sort-Object Version | Select-Object -Last 1).InstallLocation; ' +
    '$w = Join-Path ([string]$d) winget.exe; ' +
    'if (-not $d -or -not $d.StartsWith(''' + ExpandConstant('{commonpf64}') + '\WindowsApps\'', ''OrdinalIgnoreCase'') -or -not (Test-Path -LiteralPath $w)) { exit 9 }; ' +
    '& $w install --id ' + Id + ' --exact --source winget --silent --accept-package-agreements --accept-source-agreements --disable-interactivity; exit $LASTEXITCODE"',
    ExpandConstant('{sys}'), SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Code: Integer;
  Args: String;
  Auto: Boolean;
begin
  if CurStep <> ssPostInstall then Exit;
  Finished := True;
  if IsUpgrade then Auto := (ExistingStart = 2) or WizardIsTaskSelected('enable_autostart') else Auto := WizardIsTaskSelected('autostart');
  Args := 'install';
  if not Auto then Args := 'install --manual';
  WizardForm.StatusLabel.Caption := CustomMessage('StatusStarting');
  if not Exec(ExpandConstant('{app}\pcc.exe'), Args, '', SW_HIDE, ewWaitUntilTerminated, Code) then Code := -1;
  if (Code = 0) and ServiceAnswers then
  begin
    if Auto then Note(CustomMessage('NoteInstalledAuto'))
    else Note(CustomMessage('NoteInstalledManual'));
    DelTree(RollbackDir(), True, True, True);
  end
  else if HaveBackup then
  begin
    WizardForm.StatusLabel.Caption := CustomMessage('StatusRestoring');
    Restore(Args);
    if ServiceAnswers then Note(FmtMessage(CustomMessage('NoteRestored'), [Why(Code)]))
    else Note(FmtMessage(CustomMessage('NoteRestoreFailed'), [Why(Code)]));
    if not WizardSilent then MsgBox(FmtMessage(CustomMessage('MsgRestored'), [Why(Code)]), mbError, MB_OK);
  end
  else
  begin
    Note(FmtMessage(CustomMessage('NoteNoService'), [Why(Code)]));
    if not WizardSilent then MsgBox(FmtMessage(CustomMessage('MsgNoService'), [Why(Code)]), mbError, MB_OK);
  end;

  if TailscaleInstalled then Note(CustomMessage('NoteTailscalePresent'))
  else if WizardIsTaskSelected('tailscale') and Winget('Tailscale.Tailscale', 'Tailscale') then Note(CustomMessage('NoteTailscaleInstalled'))
  else if WizardIsTaskSelected('tailscale') then Note(CustomMessage('NoteTailscaleFailed'))
  else Note(CustomMessage('NoteTailscaleTodo'));

  if WebView2Installed then Note(CustomMessage('NoteWebView2Present'))
  else if WizardIsTaskSelected('webview2') and Winget('Microsoft.EdgeWebView2Runtime', 'WebView2 Runtime') then Note(CustomMessage('NoteWebView2Installed'))
  else Note(CustomMessage('NoteWebView2Optional'));

  if not FileExists(ExpandConstant('{commonpf64}\HWiNFO64\HWiNFO64.exe')) then
    Note(CustomMessage('NoteHwinfoOptional'));

  Note('');
  Note(CustomMessage('NoteManualHeader'));
  Note(CustomMessage('NoteManualTailscale'));
  Note(CustomMessage('NoteManualSite'));
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if (CurPageID = wpFinished) and (Summary <> '') then
    WizardForm.FinishedLabel.Caption := Summary;
end;

// Uninstall removes the service; settings and history stay unless the user asks (silent uninstall keeps them unless /PURGE).
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Code: Integer;
  Purge: Boolean;
begin
  if CurUninstallStep = usUninstall then
  begin
    Purge := HasParam('/PURGE') or ((not UninstallSilent) and (MsgBox(CustomMessage('UninstallPurgeQuestion') + #13#10 +
      CustomMessage('UninstallPurgeHint'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES));
    // Stop service and all helpers BEFORE uninstall --purge so no helper holds open handles in DataDir.
    StopAll();
    if Purge then Exec(ExpandConstant('{app}\pcc.exe'), 'uninstall --purge', '', SW_HIDE, ewWaitUntilTerminated, Code)
    else Exec(ExpandConstant('{app}\pcc.exe'), 'uninstall', '', SW_HIDE, ewWaitUntilTerminated, Code);
    // program leftovers, never personal data: previous version and downloaded installers
    if not IsReparsePoint(DataDir()) then
    begin
      if not IsReparsePoint(RollbackDir()) then DelTree(RollbackDir(), True, True, True);
      if not IsReparsePoint(DataDir() + '\updates') then DelTree(DataDir() + '\updates', True, True, True);
    end;
    // the window's browser data (guard against user-planted NTFS junctions in %LOCALAPPDATA%)
    if Purge and (not IsReparsePoint(ExpandConstant('{localappdata}\PCControlCenter'))) then
      DelTree(ExpandConstant('{localappdata}\PCControlCenter'), True, True, True);
  end;
end;
