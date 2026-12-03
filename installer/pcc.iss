; PC Control Center installer (Inno Setup 6). Build: installer\build.ps1 (publishes to dist\ first).
; Installs to Program Files (admin-only, so the SYSTEM service never runs user-writable files) and registers the service.
#define AppVersion "0.2.0"

[Setup]
AppId={{6F1C9E52-3B7A-4C55-9D0E-1A2B7C4D8E10}
AppName=PC Control Center
AppVersion={#AppVersion}
AppPublisher=PC Control Center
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

[Languages]
Name: "it"; MessagesFile: "compiler:Languages\Italian.isl"

[InstallDelete]
; web assets have hashed names: drop the previous build's so upgrades do not keep serving or storing stale files
Type: filesandordirs; Name: "{app}\wwwroot"

[Files]
Source: "..\dist\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Run]
Filename: "{app}\pcc.exe"; Parameters: "install"; StatusMsg: "Avvio del servizio PC Control Center..."; Flags: runhidden waituntilterminated
Filename: "http://127.0.0.1:47100/"; Description: "Apri PC Control Center per la configurazione (il codice è nell'icona dell'area di notifica)"; Flags: postinstall shellexec nowait skipifsilent

[Code]
// Stops the service and waits until every pcc.exe from {app} (service, helpers, tray) has exited, so files can be replaced.
procedure StopAll();
var
  Code: Integer;
begin
  Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -ExecutionPolicy Bypass -Command "Stop-Service PCControlCenter -Force -ErrorAction SilentlyContinue; ' +
    'for ($i = 0; $i -lt 30 -and (Get-Process pcc -ErrorAction SilentlyContinue | Where-Object { $_.Path -like ''' + ExpandConstant('{app}') + '\*'' }); $i++) { Start-Sleep -Milliseconds 500 }"',
    '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopAll();
  Result := '';
end;

// Uninstall removes the service; settings and history stay unless the user asks (silent uninstall keeps them).
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Code: Integer;
  Args: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    Args := 'uninstall';
    if (not UninstallSilent) and (MsgBox('Eliminare anche impostazioni, password e storico di PC Control Center?' + #13#10 +
      'Scegli No per conservarli in caso di reinstallazione.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES) then
      Args := 'uninstall --purge';
    Exec(ExpandConstant('{app}\pcc.exe'), Args, '', SW_HIDE, ewWaitUntilTerminated, Code);
    StopAll();
  end;
end;
