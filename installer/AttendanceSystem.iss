; Attendance System - offline Windows x64 installer (Inno Setup 6)
; Customer installer: bundles the self-contained API/Worker/Setup, the SPA, PostgreSQL 16.16 x64 and the VC++ runtime.
; It installs only the BCrypt verifier of the owner activation credential, never the plaintext credential.
#define AppName "Attendance System"
#define AppVersion "1.2.0"
#define AppPublisher "Attendance System"
#define ApiPort "5000"
#define PgVersion "16.16"

[Setup]
AppId={{9C1F0B44-6D2A-4D77-9F4B-2F0C1A6E8D31}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppComments=Offline attendance, access control and commercial subscription.
DefaultDirName=C:\AttendanceSystem
DefaultGroupName={#AppName}
OutputDir=..\release\customer
OutputBaseFilename=AttendanceSystem-Setup-x64
Compression=lzma2/max
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
PrivilegesRequired=admin
WizardStyle=modern
DisableProgramGroupPage=no
UsePreviousAppDir=yes
CloseApplications=yes
RestartApplications=no
UninstallDisplayIcon={app}\Api\AttendanceSystem.Api.exe
UninstallDisplayName={#AppName} {#AppVersion}
VersionInfoVersion=1.2.0.0
VersionInfoProductVersion=1.2.0.0
VersionInfoDescription=Offline Windows x64 installer
LicenseFile=..\LICENSE
InfoBeforeFile=windows\BeforeInstall.txt
SetupLogging=yes
Uninstallable=yes
; SignTool is intentionally not configured here. Sign the finished installer with the vendor's code-signing
; certificate on the Windows build machine. Never place a signing private key in the repository or installer.
; Repair/upgrade preserves C:\ProgramData\AttendanceSystem (database, subscription, secrets, logs, backups).
; Uninstall preserves the same folder by default.
; The application starts unactivated; the installation helper opens the owner activation screen.

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"
Name: "firewall"; Description: "Allow LAN browsers to reach the Attendance System (Domain/Private profiles)"; GroupDescription: "Network:"; Flags: checkedonce

[Files]
; Self-contained Windows applications (no .NET runtime installation required).
Source: "..\publish\api\*"; DestDir: "{app}\Api"; Flags: recursesubdirs createallsubdirs ignoreversion
Source: "..\publish\worker\*"; DestDir: "{app}\Worker"; Flags: recursesubdirs createallsubdirs ignoreversion
Source: "..\publish\setup\*"; DestDir: "{app}\Setup"; Flags: recursesubdirs createallsubdirs ignoreversion
; Offline PostgreSQL 16.16 x64 payload (trimmed official binaries) and Microsoft VC++ runtime.
Source: "..\installer\postgres\postgresql-16.16-1-windows-x64-minimal.zip"; DestDir: "{app}\PostgreSQL"; DestName: "payload.zip"; Flags: ignoreversion
Source: "..\installer\postgres\VC_redist.x64.exe"; DestDir: "{app}\Installers"; Flags: ignoreversion
; Installer helper scripts (no secrets are passed to them).
Source: "..\installer\windows\Install-AttendanceSystem.ps1"; DestDir: "{app}\Installer"; Flags: ignoreversion
Source: "..\installer\windows\InstallerIntegrity.ps1"; DestDir: "{app}\Installer"; Flags: ignoreversion
Source: "..\installer\windows\Uninstall-AttendanceSystem.ps1"; DestDir: "{app}\Installer"; Flags: ignoreversion
Source: "..\installer\windows\Prepare-AttendanceSystem.ps1"; Flags: dontcopy
; Owner activation verifier only. The plaintext credential is never built or shipped.
Source: "..\publish\secrets\owner-credential.hash"; DestDir: "{commonappdata}\AttendanceSystem\secrets"; DestName: "owner-credential.hash"; Flags: ignoreversion onlyifdoesntexist uninsneveruninstall; Permissions: system-full admins-full
; Documentation and commercial terms.
Source: "..\docs\hardware-compatibility.md"; DestDir: "{app}\Docs"; Flags: ignoreversion
Source: "..\docs\known-limitations.md"; DestDir: "{app}\Docs"; Flags: ignoreversion
Source: "..\docs\h081-installation-guide.md"; DestDir: "{app}\Docs"; Flags: ignoreversion
Source: "..\docs\h081-upgrade-uninstall-guide.md"; DestDir: "{app}\Docs"; Flags: ignoreversion
Source: "..\docs\h081-dependency-inventory.md"; DestDir: "{app}\Docs"; Flags: ignoreversion
Source: "..\release\customer\release-notes.txt"; DestDir: "{app}\Docs"; Flags: ignoreversion skipifsourcedoesntexist
Source: "..\LICENSE"; DestDir: "{app}\Docs"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}\Docs"; Flags: ignoreversion
Source: "..\release\customer\Quick-Start-Guide.pdf"; DestDir: "{app}\Docs"; Flags: ignoreversion skipifsourcedoesntexist
Source: "..\release\customer\User-Manual.pdf"; DestDir: "{app}\Docs"; Flags: ignoreversion skipifsourcedoesntexist
Source: "..\release\customer\Installation-Guide.pdf"; DestDir: "{app}\Docs"; Flags: ignoreversion skipifsourcedoesntexist
Source: "..\release\customer\Hardware-Compatibility.pdf"; DestDir: "{app}\Docs"; Flags: ignoreversion skipifsourcedoesntexist

[Icons]
; The install script writes the actual URL shortcut after choosing a free API port.
Name: "{group}\{#AppName}"; Filename: "{app}\AttendanceSystem.url"; WorkingDir: "{app}"
Name: "{group}\Quick start guide"; Filename: "{app}\Docs\Quick-Start-Guide.pdf"
Name: "{group}\System settings (administrator)"; Filename: "{app}\Setup\AttendanceSystem.Setup.exe"
Name: "{group}\Uninstall {#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\AttendanceSystem.url"; Tasks: desktopicon

[Dirs]
Name: "{commonappdata}\AttendanceSystem"; Permissions: system-full admins-full
Name: "{commonappdata}\AttendanceSystem\secrets"; Permissions: system-full admins-full
Name: "{commonappdata}\AttendanceSystem\config"; Permissions: system-full admins-full
Name: "{commonappdata}\AttendanceSystem\logs"; Permissions: system-full admins-full
Name: "{commonappdata}\AttendanceSystem\backups"; Permissions: system-full admins-full
Name: "{commonappdata}\AttendanceSystem\PostgreSQL"; Permissions: system-full admins-full

[UninstallRun]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\Installer\Uninstall-AttendanceSystem.ps1"" -DataDir ""{commonappdata}\AttendanceSystem"""; Flags: runhidden waituntilterminated

[UninstallDelete]
; Remove service binaries only. Database, subscription, configuration, secrets, logs and backups stay in ProgramData.
Type: filesandordirs; Name: "{app}\PostgreSQL"
Type: filesandordirs; Name: "{app}\Installers"
Type: files; Name: "{app}\AttendanceSystem.url"
Type: files; Name: "{app}\Api\appsettings.Production.json"
Type: files; Name: "{app}\Worker\appsettings.Production.json"

[Code]
var
  InstallFailed: Boolean;

function PowerShellPath: String;
begin
  Result := ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe');
end;

function InitializeSetup(): Boolean;
var
  FreeMB, TotalMB: Cardinal;
begin
  Result := True;
  if RegKeyExists(HKLM, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending') or
     RegKeyExists(HKLM, 'SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired') or
     RegValueExists(HKLM, 'SYSTEM\CurrentControlSet\Control\Session Manager', 'PendingFileRenameOperations') then
  begin
    SuppressibleMsgBox('Windows is waiting for a restart. Restart the computer, then run this installer again.', mbError, MB_OK, IDOK);
    Result := False;
    exit;
  end;
  if GetSpaceOnDisk(ExpandConstant('{sd}'), True, FreeMB, TotalMB) and (FreeMB < 3072) then
  begin
    SuppressibleMsgBox('At least 3 GB of free space is required on the system drive. Free space and retry.', mbError, MB_OK, IDOK);
    Result := False;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
  Params: String;
begin
  Result := '';
  NeedsRestart := False;
  ExtractTemporaryFile('Prepare-AttendanceSystem.ps1');
  Params := '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{tmp}\Prepare-AttendanceSystem.ps1') + '"';
  if (not Exec(PowerShellPath, Params, '', SW_HIDE, ewWaitUntilTerminated, ResultCode)) or (ResultCode <> 0) then
    Result := 'The existing Attendance System services could not be stopped. Restart Windows and retry; no data was changed.';
end;

function StopService(ServiceName: String): Boolean;
var
  ResultCode: Integer;
begin
  Exec('net.exe', 'stop ' + ServiceName + ' /y', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Result := True;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Params, ScriptPath, PgZip, VcRedist: String;
  ResultCode: Integer;
  Launch: String;
begin
  if CurStep = ssInstall then
  begin
    // Stop old services before replacing binaries; upgrades must not overwrite files in use.
    StopService('AttendanceSystemApi');
    StopService('AttendanceSystemWorker');
    StopService('AttendanceSystemPostgres');
    Sleep(3000);
  end;

  if CurStep = ssPostInstall then
  begin
    ScriptPath := ExpandConstant('{app}\Installer\Install-AttendanceSystem.ps1');
    PgZip := ExpandConstant('{app}\PostgreSQL\payload.zip');
    VcRedist := ExpandConstant('{app}\Installers\VC_redist.x64.exe');
    if not FileExists(ScriptPath) then
    begin
      InstallFailed := True;
      SuppressibleMsgBox('The installation helper is missing: ' + ScriptPath, mbError, MB_OK, IDOK);
      exit;
    end;
    Params := '-NoProfile -ExecutionPolicy Bypass -File "' + ScriptPath + '"' +
      ' -AppDir "' + ExpandConstant('{app}') + '"' +
      ' -DataDir "' + ExpandConstant('{commonappdata}\AttendanceSystem') + '"' +
      ' -PostgresZip "' + PgZip + '"' +
      ' -VcRedist "' + VcRedist + '"';
    if WizardIsTaskSelected('firewall') then
      Params := Params + ' -OpenFirewall';
    if not WizardSilent then
      Launch := ' -LaunchBrowser'
    else
      Launch := '';
    Params := Params + Launch;

    if not Exec(PowerShellPath, Params, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    begin
      InstallFailed := True;
      SuppressibleMsgBox('The offline installation helper could not run. See the install log under C:\ProgramData\AttendanceSystem\logs.', mbError, MB_OK, IDOK);
    end
    else if ResultCode <> 0 then
    begin
      InstallFailed := True;
      SuppressibleMsgBox('Installation did not complete (exit code ' + IntToStr(ResultCode) + ').' + #13#10 +
        'No success was reported. Diagnostics were written under:' + #13#10 +
        ExpandConstant('{commonappdata}\AttendanceSystem\logs') + #13#10 +
        'Setup log: ' + ExpandConstant('{log}') + #13#10 +
        'Correct the reported issue, then run this installer again. Existing data is preserved.', mbError, MB_OK, IDOK);
    end;
  end;
end;

function GetCustomSetupExitCode: Integer;
begin
  if InstallFailed then
    Result := 1
  else
    Result := 0;
end;
