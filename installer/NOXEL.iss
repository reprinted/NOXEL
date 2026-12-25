; SPDX-License-Identifier: GPL-3.0-only
; NOXEL installer (Inno Setup 6). Built by scripts/publish.ps1, which passes the version from Directory.Build.props:
;   ISCC.exe /DAppVersion=1.0.0 installer\NOXEL.iss
; Output: artifacts\installer\NOXEL-Setup.exe
;
; Per-user install by default (no administrator rights). Settings in %LOCALAPPDATA%\NOXEL are never touched, so
; updates and reinstalls keep presets, shortcuts and preferences. The AppId never changes, so an update installs over
; the existing copy instead of creating a second one. No startup entry is created by the installer.
;
; Silent updates (started by NOXEL's updater: /SILENT /SUPPRESSMSGBOXES /NORESTART /NOCANCEL /RELAUNCH=1) wait for the running
; NOXEL to exit, install, then start NOXEL again with --updated.
;
; Kept short on purpose (Dec 2026): one page with the desktop-shortcut box and an Install button, then Finish with
; "Launch NOXEL" ticked. No license acceptance (the GPL needs none; LICENSE.txt is still installed), no "for me or for
; all users" question (per-user; /ALLUSERS still works from the command line, and an existing all-users copy is
; updated in place), no folder page (/DIR= still works), no Ready page. Running Setup while NOXEL is open offers to
; close it. An installer older than the installed NOXEL refuses to replace it.

#define AppName "NOXEL"
#ifndef AppVersion
  #define AppVersion "0.0.0-dev"
#endif
#define AppExe "NOXEL.exe"
#ifndef SourceExe
  #define SourceExe "..\artifacts\release\NOXEL.exe"
#endif
#define AppMutex "Local\NOXEL.SingleInstance.7f3c2a91"
#define AppNumericVersion GetFileVersion(SourceExe)

[Setup]
AppId={{7F3C2A91-5E2B-4C8E-9D6A-0E4B1A6C9F21}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=reprinted
AppPublisherURL=https://github.com/reprinted/NOXEL-Releases
AppUpdatesURL=https://github.com/reprinted/NOXEL-Releases/releases
VersionInfoVersion={#AppNumericVersion}
VersionInfoProductVersion={#AppNumericVersion}
VersionInfoProductTextVersion={#AppVersion}
VersionInfoTextVersion={#AppVersion}
VersionInfoCompany=reprinted
VersionInfoDescription=NOXEL Setup
VersionInfoProductName=NOXEL
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=yes
DisableReadyPage=yes
DisableWelcomePage=yes
UsePreviousAppDir=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=commandline
UsePreviousPrivileges=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
; Tells Windows to reload icons after installing, so an update does not keep showing the old taskbar icon.
ChangesAssociations=yes
OutputDir=..\artifacts\installer
OutputBaseFilename=NOXEL-Setup
SetupIconFile=..\src\NOXEL.App\Assets\noxel.ico
UninstallDisplayIcon={app}\{#AppExe}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
; The GNU GPL v3 is installed as LICENSE.txt. It does not restrict running the program, so Setup asks nobody to accept it.

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked

[Files]
Source: "{#SourceExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion

[InstallDelete]
; File from 1.0 previews that the notices replaced.
Type: files; Name: "{app}\THIRD-PARTY-NOTICES.md"

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; Only removes NOXEL's own optional "Start with Windows" entry on uninstall; never creates it.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "NOXEL"; Flags: uninsdeletevalue dontcreatekey

[Run]
Filename: "{app}\{#AppExe}"; Description: "Launch NOXEL"; Flags: nowait postinstall skipifsilent
; After a silent update started by NOXEL itself (/RELAUNCH=1), reopen NOXEL. Other silent installs don't launch it.
Filename: "{app}\{#AppExe}"; Parameters: "--updated"; Flags: nowait; Check: ShouldRelaunch

[Code]
const
  EVENT_MODIFY_STATE = $0002;
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{7F3C2A91-5E2B-4C8E-9D6A-0E4B1A6C9F21}_is1';

function OpenEvent(dwDesiredAccess: Cardinal; bInheritHandle: Integer; lpName: String): THandle;
  external 'OpenEventW@kernel32.dll stdcall';
function SetEvent(hEvent: THandle): Integer;
  external 'SetEvent@kernel32.dll stdcall';
function CloseHandle(hObject: THandle): Integer;
  external 'CloseHandle@kernel32.dll stdcall';

function ShouldRelaunch(): Boolean;
begin
  Result := WizardSilent() and (ExpandConstant('{param:RELAUNCH|0}') = '1');
end;

// Waits up to Quarters x 250 ms for the running NOXEL to release its single-instance mutex.
function WaitForNoxelToExit(Quarters: Integer): Boolean;
var
  Tries: Integer;
begin
  Tries := 0;
  while CheckForMutexes('{#AppMutex}') and (Tries < Quarters) do
  begin
    Sleep(250);
    Tries := Tries + 1;
  end;
  Result := not CheckForMutexes('{#AppMutex}');
end;

// Asks a running NOXEL (1.3.1 and later) to close cleanly: it restores colours and saves first.
function AskNoxelToExit(): Boolean;
var
  H: THandle;
begin
  Result := False;
  H := OpenEvent(EVENT_MODIFY_STATE, 0, 'Local\NOXEL.Exit.7f3c2a91');
  if H <> 0 then
  begin
    Result := SetEvent(H) <> 0;
    CloseHandle(H);
  end;
end;

// "1.3.0", "1.3.1-dev+5" -> number for comparing; the part after - or + is ignored. -1 when unreadable.
function VersionNumber(V: String): Int64;
var
  P, Part, I: Integer;
  S: String;
begin
  Result := 0;
  P := Pos('-', V); if P > 0 then V := Copy(V, 1, P - 1);
  P := Pos('+', V); if P > 0 then V := Copy(V, 1, P - 1);
  for I := 1 to 3 do
  begin
    P := Pos('.', V);
    if P > 0 then begin S := Copy(V, 1, P - 1); V := Copy(V, P + 1, Length(V)); end
    else begin S := V; V := ''; end;
    Part := StrToIntDef(Trim(S), -1);
    if (Part < 0) or (Part > 65535) then begin Result := -1; exit; end;
    Result := Result * 65536 + Part;
  end;
end;

function InstalledVersion(): String;
begin
  Result := '';
  if not RegQueryStringValue(HKCU, UninstallKey, 'DisplayVersion', Result) then
    RegQueryStringValue(HKLM, UninstallKey, 'DisplayVersion', Result);
end;

function InitializeSetup(): Boolean;
var
  Installed: String;
begin
  Result := True;

  // An old NOXEL-Setup.exe (say, one left in Downloads) must not replace a newer NOXEL.
  Installed := InstalledVersion();
  if (Installed <> '') and (VersionNumber('{#AppVersion}') >= 0) and
     (VersionNumber(Installed) > VersionNumber('{#AppVersion}')) then
  begin
    if not WizardSilent() then
      MsgBox('NOXEL v' + Installed + ' is already installed, and this installer is the older v{#AppVersion}.' + #13#10#13#10 +
        'Nothing was changed. The newest version is always at github.com/reprinted/NOXEL-Releases/releases/latest, and NOXEL updates itself from Settings ' + #187 + ' Updates.',
        mbInformation, MB_OK);
    Result := False;
    exit;
  end;

  if not CheckForMutexes('{#AppMutex}') then exit;

  // Started by NOXEL's own updater: NOXEL is already shutting down (restoring colours, saving settings).
  if WizardSilent() then
  begin
    Result := WaitForNoxelToExit(120);
    exit;
  end;

  // Run by hand while NOXEL is open: offer to close it instead of sending the user to the tray icon.
  if WaitForNoxelToExit(4) then exit;
  if MsgBox('NOXEL is open. Setup will close it (your colours go back to normal and your settings are saved), install, and open it again.', mbConfirmation, MB_OKCANCEL) <> IDOK then
  begin
    Result := False;
    exit;
  end;
  if AskNoxelToExit() and WaitForNoxelToExit(120) then exit;

  // An older NOXEL that can't be asked, or one that didn't close in time.
  while CheckForMutexes('{#AppMutex}') do
    if MsgBox('NOXEL is still open. Right-click its icon near the clock, choose Exit, then press Retry.', mbError, MB_RETRYCANCEL) <> IDRETRY then
    begin
      Result := False;
      exit;
    end;
end;
