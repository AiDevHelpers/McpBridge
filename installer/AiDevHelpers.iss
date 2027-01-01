; AiDevHelpers installer (Inno Setup 6). Built by scripts/build-installer.ps1 from artifacts/package.
; The setup copies the package to a temp folder and runs the pinned service-install.ps1 from there, which installs to
; %ProgramFiles%\AiDevHelpers and starts the Host service. The Host service's watchdog starts the tray in each user's session.

#ifndef AppVersion
#define AppVersion "0.1.0-dev"
#endif

; The pinned SimpleModelServer release (scripts/simple-model-server.json), passed in by scripts/build-installer.ps1.
#ifndef SmsUrl
#define SmsUrl ""
#endif
#ifndef SmsFile
#define SmsFile ""
#endif
#ifndef SmsSha256
#define SmsSha256 ""
#endif

[Setup]
AppId={{8F3A2C1E-5B7D-4E9A-B6C2-1D0E4F7A9B31}
AppName=Ai Dev Helpers
AppVersion={#AppVersion}
AppPublisher=AiDevHelpers
PrivilegesRequired=admin
ArchitecturesInstallIn64BitMode=x64compatible
DefaultDirName={commonpf}\AiDevHelpers
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
; The uninstaller lives in ProgramData, so the service uninstall (which removes the install folder) does not remove it too early.
UninstallFilesDir={commonappdata}\AiDevHelpers\uninstall
OutputDir=..\artifacts\installer
OutputBaseFilename=AiDevHelpers-Setup-{#AppVersion}
SetupIconFile=..\src\Tray\Tray\src\Resources\AppIcon.ico
Compression=lzma2
SolidCompression=yes

[Types]
Name: "full"; Description: "Full installation (all components)"
Name: "custom"; Description: "Custom installation"; Flags: iscustom

[Components]
Name: "core"; Description: "AiDevHelpers service and tray"; Types: full custom; Flags: fixed
Name: "sms"; Description: "SimpleModelServer (downloaded from the release)"; Types: full custom
Name: "vs2026"; Description: "AiDevHelpers IDE Bridge for Visual Studio 2026"; Types: full custom
Name: "vscode"; Description: "AiDevHelpers IDE Bridge for VS Code"; Types: full custom

[Files]
Source: "..\artifacts\package\*"; DestDir: "{tmp}\pkg"; Flags: recursesubdirs ignoreversion deleteafterinstall

[UninstallRun]
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\service-uninstall.ps1"" -RemoveLogonSettings"; RunOnceId: "ServiceUninstall"; Flags: runhidden waituntilterminated

[Icons]
; Restarts the tray for this user: stops the running tray, then starts it again from the install folder.
Name: "{group}\Restart AiDevHelpers Tray"; Filename: "powershell.exe"; Parameters: "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -Command ""Stop-Process -Name 'AiDevHelpers.Tray' -Force -ErrorAction SilentlyContinue; Start-Sleep -Milliseconds 800; Start-Process -FilePath '{app}\AiDevHelpers.Tray.exe'"""; IconFilename: "{app}\AiDevHelpers.Tray.exe"; Comment: "Restart the AiDevHelpers tray icon"

[Registry]
; The watchdog is the only logon starter. Older builds wrote a Run entry; remove it for the installing user.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "AiDevHelpers"; Flags: deletevalue uninsdeletevalue

[Code]
// Same version already installed: ask before reinstalling it. A newer version installs as an upgrade without asking.
function InitializeSetup(): Boolean;
var
  Installed: String;
begin
  Result := True;
  if RegQueryStringValue(HKLM, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{8F3A2C1E-5B7D-4E9A-B6C2-1D0E4F7A9B31}_is1', 'DisplayVersion', Installed) and (Installed = '{#AppVersion}') then
    Result := MsgBox('AiDevHelpers ' + Installed + ' is already installed. Reinstall this version?', mbConfirmation, MB_YESNO) = IDYES;
end;

// Repair: Apps & Features runs the pinned repair script. Inno writes its uninstall entry as NoRepair, so clear it and set the command
// after that entry exists.
// SimpleModelServer (decision D1, changed 2026-12-07): the installer does not pack it. It is a component: installed and current
// is listed checked and grayed out; otherwise it is included by default, downloaded from the pinned release (SHA-256 checked) and
// installed. The version on port 11435 and the service state tell the two apart. A notice at the end points to the release page when
// it is missing or older than the latest release and this setup did not install it.
function SmsReportedVersion(): String;
var
  Http: Variant;
  Body: String;
  P, Q: Integer;
begin
  Result := '';
  try
    Http := CreateOleObject('WinHttp.WinHttpRequest.5.1');
    Http.SetTimeouts(2000, 2000, 2000, 2000);
    Http.Open('GET', 'http://127.0.0.1:11435/api/version', False);
    Http.Send('');
    if Http.Status = 200 then
    begin
      Body := Http.ResponseText;
      P := Pos('"version"', Body);
      if P > 0 then
      begin
        Body := Copy(Body, P + 9, Length(Body));
        P := Pos('"', Body);
        Body := Copy(Body, P + 1, Length(Body));
        Q := Pos('"', Body);
        Result := Copy(Body, 1, Q - 1);
      end;
    end;
  except
    Result := '';
  end;
end;

function SmsServiceInstalled(): Boolean;
var
  Code: Integer;
begin
  // sc query exits 0 when the service exists and 1060 when it does not.
  Exec(ExpandConstant('{sys}\sc.exe'), 'query SimpleModelServer', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Result := Code = 0;
end;

// The newest SimpleModelServer release tag on GitHub (for example "v0.1.1"), or '' when GitHub cannot be reached.
function SmsLatestVersion(): String;
var
  Http: Variant;
  Body: String;
  P, Q: Integer;
begin
  Result := '';
  try
    Http := CreateOleObject('WinHttp.WinHttpRequest.5.1');
    Http.SetTimeouts(3000, 3000, 3000, 3000);
    Http.Open('GET', 'https://api.github.com/repos/AiDevHelpers/SimpleModelServer/releases/latest', False);
    Http.SetRequestHeader('User-Agent', 'AiDevHelpers-Installer');
    Http.SetRequestHeader('Accept', 'application/vnd.github+json');
    Http.Send('');
    if Http.Status = 200 then
    begin
      Body := Http.ResponseText;
      P := Pos('"tag_name"', Body);
      if P > 0 then
      begin
        Body := Copy(Body, P + 10, Length(Body));
        P := Pos('"', Body);
        Body := Copy(Body, P + 1, Length(Body));
        Q := Pos('"', Body);
        Result := Copy(Body, 1, Q - 1);
      end;
    end;
  except
    Result := '';
  end;
end;

// Major * 1000000 + Minor * 1000 + Patch. Accepts "v0.1.1", "0.1.1", "0.1.1-pre"; the pre-release suffix is ignored
// (matches SimpleModelServerStatus). A version that cannot be read is 0.
function SmsVersionKey(Version: String): Integer;
var
  Major, Minor, Patch, P: Integer;
  S: String;
begin
  S := Version;
  if (Length(S) > 0) and ((S[1] = 'v') or (S[1] = 'V')) then S := Copy(S, 2, Length(S));
  P := Pos('-', S);
  if P > 0 then S := Copy(S, 1, P - 1);
  P := Pos('.', S);
  Major := StrToIntDef(Copy(S, 1, P - 1), 0);
  S := Copy(S, P + 1, Length(S));
  P := Pos('.', S);
  Minor := StrToIntDef(Copy(S, 1, P - 1), 0);
  Patch := StrToIntDef(Copy(S, P + 1, Length(S)), 0);
  Result := Major * 1000000 + Minor * 1000 + Patch;
end;

// True when the installed version is at least the latest release. With no latest release (GitHub unreachable) nothing is outdated.
function SmsVersionAtLeast(Installed, Latest: String): Boolean;
begin
  if Latest = '' then
    Result := True
  else
    Result := SmsVersionKey(Installed) >= SmsVersionKey(Latest);
end;

procedure ShowSmsNotice();
var
  Ver, Msg: String;
begin
  Ver := SmsReportedVersion();
  if (Ver <> '') and SmsVersionAtLeast(Ver, SmsLatestVersion()) then exit;

  if Ver = '' then
  begin
    if SmsServiceInstalled() then
      Msg := 'SimpleModelServer is installed but not answering on port 11435. Start it from the AiDevHelpers tray (Services page).'
    else
      Msg := 'SimpleModelServer is not installed. Model tools need it.';
  end
  else
    Msg := 'SimpleModelServer ' + Ver + ' is older than the latest release. Upgrade it from the AiDevHelpers tray (Services page).';

  Msg := Msg + #13#10#13#10 + 'Release page: https://github.com/AiDevHelpers/SimpleModelServer/releases/latest';
  MsgBox(Msg, mbInformation, MB_OK);
end;

var
  SmsChecked: Boolean;
  SmsCurrent: Boolean;
  SmsJustInstalled: Boolean;

// True when SimpleModelServer needs no install: a current version answers on port 11435, or the service exists but is not answering.
// An older version counts as not installed, so the latest release upgrades it.
function SmsIsCurrent(): Boolean;
var
  Ver: String;
begin
  if not SmsChecked then
  begin
    Ver := SmsReportedVersion();
    if Ver <> '' then
      SmsCurrent := SmsVersionAtLeast(Ver, SmsLatestVersion())
    else
      SmsCurrent := SmsServiceInstalled();
    SmsChecked := True;
  end;
  Result := SmsCurrent;
end;

// Installed SimpleModelServer is listed checked and grayed out; otherwise it is included by default.
procedure ShowSmsOnComponentsPage(CurPageID: Integer);
begin
  if (CurPageID = wpSelectComponents) and SmsIsCurrent() then
  begin
    WizardForm.ComponentsList.Checked[1] := True;
    WizardForm.ComponentsList.ItemEnabled[1] := False;
    WizardForm.ComponentsList.ItemCaption[1] := 'SimpleModelServer (installed)';
  end;
end;

// Moves the total bar from 40% to 50% while the installer downloads.
function OnSmsDownload(const Url, FileName: String; const Progress, ProgressMax: Int64): Boolean;
begin
  if ProgressMax > 0 then
    WizardForm.ProgressGauge.Position := 40 + Integer(Progress * 10 div ProgressMax);
  Result := True;
end;

// Downloads the pinned SimpleModelServer installer (the download is checked against the pinned SHA-256) and runs it silently.
procedure InstallSms();
var
  ResultCode: Integer;
begin
  if '{#SmsUrl}' = '' then
    exit;

  WizardForm.StatusLabel.Caption := 'Downloading SimpleModelServer...';
  try
    DownloadTemporaryFile('{#SmsUrl}', '{#SmsFile}', '{#SmsSha256}', @OnSmsDownload);
  except
    MsgBox('SimpleModelServer could not be downloaded: ' + GetExceptionMessage + #13#10#13#10 +
      'Install it from https://github.com/AiDevHelpers/SimpleModelServer/releases/latest', mbError, MB_OK);
    exit;
  end;

  WizardForm.StatusLabel.Caption := 'Installing SimpleModelServer...';
  WizardForm.ProgressGauge.Position := 50;
  if Exec(ExpandConstant('{tmp}\{#SmsFile}'), '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0) then
    SmsJustInstalled := True
  else
    MsgBox('SimpleModelServer could not be installed (exit code ' + IntToStr(ResultCode) + ').', mbError, MB_OK);
end;

// The full path of pwsh.exe: the Store copy is an alias in the user's WindowsApps folder that the installer's PATH does not include.
function FindPwsh(): String;
begin
  Result := ExpandConstant('{localappdata}\Microsoft\WindowsApps\pwsh.exe');
  if FileExists(Result) then exit;
  Result := ExpandConstant('{commonpf64}\PowerShell\7\pwsh.exe');
  if FileExists(Result) then exit;
  Result := 'pwsh.exe';
end;

// Runs one optional extension install as the signed-in user. Quiet runs it with no window (the wizard already asked) and reports a
// failure in a message box; otherwise the script's own window shows (the Visual Studio VSIX installer).
procedure RunExtensionStep(Script, Args, Status: String; Quiet: Boolean; ToPercent: Integer);
var
  ResultCode, Show: Integer;
  Started: Boolean;
  LogFile: String;
begin
  WizardForm.StatusLabel.Caption := Status;
  // Started normally so a script window shows (a hidden start hides it); -WindowStyle Hidden hides only the console.
  if Quiet then Show := SW_HIDE else Show := SW_SHOWNORMAL;
  // Through cmd: a Store-installed pwsh is an app-execution alias that cannot be started directly as the original user (exit code -1).
  ForceDirectories(ExpandConstant('{localappdata}\AiDevHelpers'));
  LogFile := ExpandConstant('{localappdata}\AiDevHelpers\setup-') + Script + '.log';
  Started := ExecAsOriginalUser(ExpandConstant('{cmd}'), '/c ""' + FindPwsh() + '" -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "' + ExpandConstant('{tmp}\pkg\') + Script + '" ' + Args + ' > "' + LogFile + '" 2>&1"', '', Show, ewWaitUntilTerminated, ResultCode);
  if Quiet and not Started then
    MsgBox(Status + ' could not start: ' + SysErrorMessage(ResultCode) + ' (error ' + IntToStr(ResultCode) + ').', mbError, MB_OK)
  else if Quiet and (ResultCode <> 0) then
    MsgBox(Status + ' failed (exit code ' + IntToStr(ResultCode) + '). Output: ' + LogFile, mbError, MB_OK);
  WizardForm.ProgressGauge.Position := ToPercent;
end;

var
  TargetsPage: TWizardPage;
  TargetsList: TNewCheckListBox;
  VsIds, VsNames, VsPaths: TArrayOfString;
  VsFirst, CodeIndex, InsidersIndex: Integer;
  HaveCode, HaveInsiders: Boolean;

// One vswhere property for every Visual Studio 18 instance, one value per line (blank lines dropped).
procedure ReadVsProperty(Prop: String; var Values: TArrayOfString);
var
  Vswhere, Tmp: String;
  Lines: TArrayOfString;
  Code, I, N: Integer;
begin
  SetArrayLength(Values, 0);
  Vswhere := ExpandConstant('{commonpf32}') + '\Microsoft Visual Studio\Installer\vswhere.exe';
  if not FileExists(Vswhere) then exit;
  Tmp := ExpandConstant('{tmp}\vswhere-' + Prop + '.txt');
  Exec(ExpandConstant('{cmd}'), '/c ""' + Vswhere + '" -all -prerelease -version [18.0,) -property ' + Prop + ' > "' + Tmp + '""', '', SW_HIDE, ewWaitUntilTerminated, Code);
  if not LoadStringsFromFile(Tmp, Lines) then exit;
  N := 0;
  for I := 0 to GetArrayLength(Lines) - 1 do
    if Trim(Lines[I]) <> '' then
    begin
      SetArrayLength(Values, N + 1);
      Values[N] := Trim(Lines[I]);
      N := N + 1;
    end;
end;

// One page for the IDE Bridge targets, after Select Components: a Visual Studio section (every Visual Studio 2026 instance) and a
// VS Code section (VS Code, VS Code Insiders). Anything not found is listed grayed out. The installs then run silently.
procedure InitializeWizard();
var
  I: Integer;
begin
  ReadVsProperty('instanceId', VsIds);
  ReadVsProperty('displayName', VsNames);
  ReadVsProperty('installationPath', VsPaths);
  HaveCode := FileSearch('code.cmd', GetEnv('PATH')) <> '';
  HaveInsiders := FileSearch('code-insiders.cmd', GetEnv('PATH')) <> '';

  TargetsPage := CreateCustomPage(wpSelectComponents, 'IDE Bridge targets', 'Where should the AiDevHelpers IDE Bridge be installed?');
  TargetsList := TNewCheckListBox.Create(TargetsPage);
  TargetsList.Parent := TargetsPage.Surface;
  TargetsList.Align := alClient;

  VsFirst := TargetsList.AddGroup('Visual Studio (must be closed to install)', '', 0, nil) + 1;
  if GetArrayLength(VsIds) = 0 then
    TargetsList.AddCheckBox('Visual Studio 2026 not found', '', 1, False, False, False, True, nil)
  else
    for I := 0 to GetArrayLength(VsIds) - 1 do
    begin
      if (I < GetArrayLength(VsNames)) and (I < GetArrayLength(VsPaths)) then
        TargetsList.AddCheckBox(VsNames[I] + ' - ' + VsPaths[I], '', 1, True, True, False, True, nil)
      else if I < GetArrayLength(VsNames) then
        TargetsList.AddCheckBox(VsNames[I], '', 1, True, True, False, True, nil)
      else
        TargetsList.AddCheckBox(VsIds[I], '', 1, True, True, False, True, nil);
    end;

  TargetsList.AddGroup('Visual Studio Code (can stay open; reload its window afterwards)', '', 0, nil);
  CodeIndex := TargetsList.AddCheckBox('Visual Studio Code', '', 1, HaveCode, HaveCode, False, True, nil);
  InsidersIndex := TargetsList.AddCheckBox('Visual Studio Code Insiders', '', 1, HaveInsiders, HaveInsiders, False, True, nil);
  if not HaveCode then TargetsList.ItemCaption[CodeIndex] := 'Visual Studio Code (not found)';
  if not HaveInsiders then TargetsList.ItemCaption[InsidersIndex] := 'Visual Studio Code Insiders (not found)';
end;

function ShouldSkipPage(PageID: Integer): Boolean;
var
  UseVs, UseCode: Boolean;
begin
  Result := False;
  if PageID = TargetsPage.ID then
  begin
    UseVs := WizardIsComponentSelected('vs2026') and (GetArrayLength(VsIds) > 0);
    UseCode := WizardIsComponentSelected('vscode') and (HaveCode or HaveInsiders);
    Result := not UseVs and not UseCode;
  end;
end;

// Grays out a section whose component is not ticked.
procedure CurPageChanged(CurPageID: Integer);
var
  I: Integer;
  VsOn, CodeOn: Boolean;
begin
  ShowSmsOnComponentsPage(CurPageID);
  if CurPageID = TargetsPage.ID then
  begin
    VsOn := WizardIsComponentSelected('vs2026');
    CodeOn := WizardIsComponentSelected('vscode');
    for I := 0 to GetArrayLength(VsIds) - 1 do
      TargetsList.ItemEnabled[VsFirst + I] := VsOn;
    TargetsList.ItemEnabled[CodeIndex] := CodeOn and HaveCode;
    TargetsList.ItemEnabled[InsidersIndex] := CodeOn and HaveInsiders;
  end;
end;

// The ticked Visual Studio instance ids, comma separated (the script's -InstanceIds value).
function SelectedVsIds(): String;
var
  I: Integer;
begin
  Result := '';
  if not WizardIsComponentSelected('vs2026') then exit;
  for I := 0 to GetArrayLength(VsIds) - 1 do
    if TargetsList.Checked[VsFirst + I] then
    begin
      if Result <> '' then Result := Result + ',';
      Result := Result + VsIds[I];
    end;
end;

// The ticked VS Code editions, comma separated (the script's -Editions value).
function SelectedEditions(): String;
begin
  Result := '';
  if not WizardIsComponentSelected('vscode') then exit;
  if TargetsList.Checked[CodeIndex] and HaveCode then Result := 'code';
  if TargetsList.Checked[InsidersIndex] and HaveInsiders then
  begin
    if Result <> '' then Result := Result + ',';
    Result := Result + 'code-insiders';
  end;
end;

// One total bar: the file copy fills the first 40%; SimpleModelServer, Visual Studio and VS Code take 20% each. Per-file status text is hidden.
procedure CurInstallProgressChanged(CurProgress, MaxProgress: Integer);
begin
  WizardForm.StatusLabel.Caption := 'Installing Ai Dev Helpers...';
  WizardForm.ProgressGauge.Max := 100;
  if MaxProgress > 0 then
    WizardForm.ProgressGauge.Position := CurProgress * 40 div MaxProgress;
end;

// True while an image with this name is running.
function IsRunning(Image: String): Boolean;
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{cmd}'), '/c tasklist /FI "IMAGENAME eq ' + Image + '" /NH | findstr /I /C:"' + Image + '" >nul', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Result := ResultCode = 0;
end;

// Asks the image to close, waits up to 10 seconds for it, then kills it.
procedure StopImage(Image: String);
var
  ResultCode, Tries: Integer;
begin
  if not IsRunning(Image) then
    exit;
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM "' + Image + '" /T', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Tries := 0;
  while (Tries < 20) and IsRunning(Image) do
  begin
    Sleep(500);
    Tries := Tries + 1;
  end;
  if IsRunning(Image) then
    Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /T /IM "' + Image + '"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

// Stops the service and the AiDevHelpers programs automatically (close request, 10 seconds, then kill). VS and VS Code are not touched.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
  Images: TArrayOfString;
  I: Integer;
begin
  Result := '';
  SetArrayLength(Images, 6);
  Images[0] := 'AiDevHelpers.Tray.exe';
  Images[1] := 'AiDevHelpers.Host.exe';
  Images[2] := 'AiDevHelpers.MCP.Http.exe';
  Images[3] := 'AiDevHelpers.MCP.Shim.exe';
  Images[4] := 'scripthelper.exe';
  Images[5] := 'scripthelper-broker.exe';

  Exec(ExpandConstant('{sys}\sc.exe'), 'stop AiDevHelpers', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  for I := 0 to GetArrayLength(Images) - 1 do
    StopImage(Images[I]);

  for I := 0 to GetArrayLength(Images) - 1 do
    if IsRunning(Images[I]) then
      Result := 'Could not stop ' + Images[I] + '. Close it from Task Manager and run the setup again.';
end;

// The Visual Studio instances found, one per line, for the open-Visual-Studio question.
function VsInstanceList(): String;
var
  I: Integer;
begin
  Result := '';
  for I := 0 to GetArrayLength(VsIds) - 1 do
  begin
    if I < GetArrayLength(VsNames) then Result := Result + VsNames[I];
    if (I < GetArrayLength(VsPaths)) then Result := Result + ' - ' + VsPaths[I];
    Result := Result + #13#10;
  end;
end;

// Runs one of the package's elevated setup scripts and waits. A failure is shown with the log's path: a [Run] entry would hide it.
function RunSetupScript(Script, Args, Status: String): Boolean;
var
  ResultCode: Integer;
  LogFile: String;
begin
  WizardForm.StatusLabel.Caption := Status;
  ForceDirectories(ExpandConstant('{commonappdata}\AiDevHelpers\logs'));
  LogFile := ExpandConstant('{commonappdata}\AiDevHelpers\logs\setup-') + Script + '.log';
  if not Exec(ExpandConstant('{cmd}'), '/c ""' + FindPwsh() + '" -NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{tmp}\pkg\') + Script + '" ' + Args + ' > "' + LogFile + '" 2>&1"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    ResultCode := -1;
  Result := not (ResultCode <> 0);
  if not Result then
    MsgBox(Status + ' failed (exit code ' + IntToStr(ResultCode) + ').' + #13#10#13#10 + 'The installation is not complete. Output: ' + LogFile, mbError, MB_OK);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Key: String;
  Choice: Integer;
begin
  // The notice is for a SimpleModelServer this setup did not install; one it just installed may still be starting.
  if (CurStep = ssDone) and not SmsJustInstalled then
    ShowSmsNotice();

  if CurStep = ssPostInstall then
  begin
    // The broker setup needs the files the service install copies, so it runs only after that succeeded.
    if RunSetupScript('service-install.ps1', '-SourceFolder "' + ExpandConstant('{tmp}\pkg') + '"', 'Installing the AiDevHelpers service...') then
      RunSetupScript('script-helper-install.ps1', '', 'Setting up the elevation broker...');

    Key := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{8F3A2C1E-5B7D-4E9A-B6C2-1D0E4F7A9B31}_is1';
    RegWriteDWordValue(HKLM, Key, 'NoRepair', 0);
    RegWriteStringValue(HKLM, Key, 'RepairPath', 'powershell.exe -NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{commonpf}') + '\AiDevHelpers\service-repair.ps1"');

    // Each optional step takes 20% of the bar: SimpleModelServer 40 -> 60, Visual Studio 60 -> 80, VS Code 80 -> 100.
    WizardForm.ProgressGauge.Position := 40;
    if WizardIsComponentSelected('sms') and not SmsIsCurrent() then
      InstallSms();
    WizardForm.ProgressGauge.Position := 60;
    if SelectedVsIds() <> '' then
    begin
      // Visual Studio open: list its instances and ask. Abort skips the extension, Retry waits and checks again, Ignore closes Visual Studio.
      while IsRunning('devenv.exe') do
      begin
        Choice := MsgBox('Visual Studio is open, so its extension cannot be installed yet.' + #13#10#13#10 + 'Visual Studio instances:' + #13#10 + VsInstanceList() + #13#10 + 'Abort: skip the Visual Studio extension.' + #13#10 + 'Retry: wait until you close Visual Studio, then check again.' + #13#10 + 'Ignore: close Visual Studio now (unsaved work may be lost).', mbError, MB_ABORTRETRYIGNORE);
        if Choice = IDABORT then break;
        if Choice = IDIGNORE then StopImage('devenv.exe');
      end;
      if IsRunning('devenv.exe') then
      begin
        MsgBox('Visual Studio is still running, so its extension was skipped. Run this setup again after closing it.', mbError, MB_OK);
        WizardForm.ProgressGauge.Position := 80;
      end
      else
        RunExtensionStep('install-vs-extension.ps1', '-Quiet -InstanceIds "' + SelectedVsIds() + '"', 'Installing the Visual Studio extension...', True, 80);
    end
    else
      WizardForm.ProgressGauge.Position := 80;
    // The editions page already asked which VS Code editions; the script runs with no window of its own.
    if WizardIsComponentSelected('vscode') and (SelectedEditions() <> '') then
      RunExtensionStep('install-vscode-extension.ps1', '-Editions "' + SelectedEditions() + '"', 'Installing the VS Code extension...', True, 100)
    else
      WizardForm.ProgressGauge.Position := 100;
  end;
end;
