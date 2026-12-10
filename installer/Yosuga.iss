#ifndef AppVersion
  #define AppVersion "1.0.0.0"
#endif

[Setup]
AppId={{61C639C0-B913-437A-B045-0B2736B00CEB}
AppName=Yosuga
AppVersion={#AppVersion}
DefaultDirName={localappdata}\Yosuga
DisableDirPage=no
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
OutputBaseFilename=Yosuga-{#AppVersion}-win-x64-setup
Compression=lzma2
SolidCompression=yes
ChangesEnvironment=yes
CloseApplications=no
SetupIconFile=..\assets\yosuga.ico
UninstallDisplayIcon={app}\bin\Yosuga.StdioProxy.exe

[Tasks]
Name: "startup"; Description: "Start Yosuga when I sign in"
Name: "path"; Description: "Add Yosuga to my user PATH"

[Dirs]
Name: "{app}\data"; Flags: uninsneveruninstall
Name: "{app}\config"; Flags: uninsneveruninstall
Name: "{app}\logs"; Flags: uninsneveruninstall

[Files]
Source: "{#Payload}\app\*"; DestDir: "{app}\app\{#AppVersion}"; Flags: recursesubdirs ignoreversion
Source: "{#Payload}\bin\*"; DestDir: "{app}\bin"; Flags: recursesubdirs ignoreversion
#ifdef ReleasePublicKey
Source: "{#ReleasePublicKey}"; DestDir: "{app}\config"; DestName: "release-public-key.pem"; Flags: onlyifdoesntexist uninsneveruninstall
#endif

[UninstallDelete]
; Version folders added by Tray updates and leftover update work files; data, config and logs are kept.
Type: filesandordirs; Name: "{app}\app"
Type: filesandordirs; Name: "{app}\updates"

[Icons]
Name: "{userprograms}\Yosuga"; Filename: "{app}\bin\Yosuga.StdioProxy.exe"; Parameters: "--delegate tray"; IconFilename: "{app}\bin\Yosuga.StdioProxy.exe"; Flags: runminimized
Name: "{userstartup}\Yosuga"; Filename: "{app}\bin\Yosuga.StdioProxy.exe"; Parameters: "--delegate tray"; IconFilename: "{app}\bin\Yosuga.StdioProxy.exe"; Flags: runminimized; Tasks: startup

[Run]
Filename: "{app}\bin\Yosuga.StdioProxy.exe"; Parameters: "--delegate tray"; Description: "Open Yosuga"; Flags: postinstall nowait skipifsilent runhidden

[Code]
function RegGetValue(Key: Cardinal; SubKey, Name: String; Flags: Cardinal; var Kind: Cardinal;
  Data: Cardinal; var Size: Cardinal): Integer;
  external 'RegGetValueW@advapi32.dll stdcall';

// Keeps the existing registry type (REG_SZ or REG_EXPAND_SZ) of the user PATH.
function WriteUserPath(const Value: String): Boolean;
var
  Kind, Size: Cardinal;
begin
  Kind := 0;
  Size := 0;
  // HKEY_CURRENT_USER, RRF_RT_ANY or RRF_NOEXPAND
  if (RegGetValue($80000001, 'Environment', 'Path', $1000FFFF, Kind, 0, Size) = 0) and (Kind = 1) then
    Result := RegWriteStringValue(HKCU, 'Environment', 'Path', Value)
  else
    Result := RegWriteExpandStringValue(HKCU, 'Environment', 'Path', Value);
end;

function StopYosuga(): Boolean;
var
  Launcher: String;
  ResultCode: Integer;
begin
  Launcher := ExpandConstant('{app}\bin\Yosuga.StdioProxy.exe');
  Result := not FileExists(Launcher);
  if Result then exit;
  Result := Exec(Launcher, '--delegate tray --shutdown', '', SW_HIDE,
    ewWaitUntilTerminated, ResultCode) and (ResultCode = 0);
  if Result then
    Result := Exec(Launcher, '--delegate cli server stop-wait', '', SW_HIDE,
      ewWaitUntilTerminated, ResultCode) and (ResultCode = 0);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Root, Probe: String;
begin
  Result := '';
  Root := WizardDirValue();
  if FileExists(Root + '\bin\initial-version.txt') then
  begin
    Result := 'Yosuga is already installed in this directory. Use the Tray update menu to update it.';
    exit;
  end;
  Probe := AddBackslash(Root) + '.yosuga-' + IntToStr(Random(2147483647)) + '.tmp';
  if (not ForceDirectories(Root)) or FileExists(Probe) or
     (not SaveStringToFile(Probe, 'Yosuga', False)) or (not DeleteFile(Probe)) then
    Result := 'Yosuga needs write access to the selected installation directory.';
end;

function InitializeUninstall(): Boolean;
begin
  Result := StopYosuga();
  if not Result then
    MsgBox('Yosuga could not stop safely. Close it, then run the uninstaller again.', mbError, MB_OK);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Bin, UserPath: String;
  ResultCode: Integer;
begin
  if CurStep <> ssPostInstall then exit;
  // A kept config\install-state.json from an earlier installation can name a version folder the
  // uninstaller removed; point it at the version just installed.
  if not (Exec(ExpandConstant('{app}\bin\Yosuga.StdioProxy.exe'), '--adopt-installed-version', '', SW_HIDE,
    ewWaitUntilTerminated, ResultCode) and (ResultCode = 0)) then
    SuppressibleMsgBox('Yosuga could not update its installation state (config\install-state.json).',
      mbError, MB_OK, IDOK);
  if not WizardIsTaskSelected('path') then exit;
  Bin := ExpandConstant('{app}\bin');
  if not RegQueryStringValue(HKCU, 'Environment', 'Path', UserPath) then UserPath := '';
  if Pos(';' + Uppercase(Bin) + ';', ';' + Uppercase(UserPath) + ';') = 0 then
  begin
    if UserPath <> '' then UserPath := UserPath + ';';
    if WriteUserPath(UserPath + Bin) then
      RegWriteStringValue(HKCU, 'Software\Yosuga', 'AddedPath', Bin);
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Bin, UserPath, Entry: String;
  Position: Integer;
begin
  if CurUninstallStep <> usPostUninstall then exit;
  if not RegQueryStringValue(HKCU, 'Software\Yosuga', 'AddedPath', Bin) then exit;
  if CompareText(Bin, ExpandConstant('{app}\bin')) <> 0 then exit;
  if RegQueryStringValue(HKCU, 'Environment', 'Path', UserPath) then
  begin
    UserPath := ';' + UserPath + ';';
    Entry := ';' + Bin + ';';
    Position := Pos(Uppercase(Entry), Uppercase(UserPath));
    if Position > 0 then
    begin
      Delete(UserPath, Position, Length(Entry) - 1);
      if Length(UserPath) < 2 then
        RegDeleteValue(HKCU, 'Environment', 'Path')
      else
        WriteUserPath(Copy(UserPath, 2, Length(UserPath) - 2));
    end;
  end;
  RegDeleteValue(HKCU, 'Software\Yosuga', 'AddedPath');
  RegDeleteKeyIfEmpty(HKCU, 'Software\Yosuga');
end;
