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
Name: "vs2026"; Description: "Visual Studio 2026 extension (AiDevHelpers IDE Bridge)"; Types: full custom
Name: "vscode"; Description: "VS Code extension (AiDevHelpers)"; Types: full custom

[Files]
Source: "..\artifacts\package\*"; DestDir: "{tmp}\pkg"; Flags: recursesubdirs ignoreversion deleteafterinstall

[Run]
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{tmp}\pkg\service-install.ps1"" -SourceFolder ""{tmp}\pkg"""; StatusMsg: "Installing the AiDevHelpers service..."; Flags: runhidden waituntilterminated

[UninstallRun]
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\service-uninstall.ps1"""; RunOnceId: "ServiceUninstall"; Flags: runhidden waituntilterminated

[Registry]
; The watchdog is the only logon starter. Older builds wrote a Run entry; remove it for the installing user.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "AiDevHelpers"; Flags: deletevalue uninsdeletevalue

[Code]
// Repair: Apps & Features runs the pinned repair script. Inno writes its uninstall entry as NoRepair, so clear it and set the command
// after that entry exists.
// SimpleModelServer (decision D1, changed 2026-12-07): the installer does not pack it. It is a component: installed and current
// is listed checked and grayed out; otherwise it is included by default, downloaded from the pinned release (SHA-256 checked) and
// installed. The version on port 11435 and the service state tell the two apart. A notice at the end points to the release page when
// it is missing or older than 0.1.0 and this setup did not install it.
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

function SmsVersionAtLeast010(Version: String): Boolean;
var
  Major, Minor, Patch, P: Integer;
  S: String;
begin
  // Accepts "v0.1.0", "0.1.0", "0.1.0-pre"; the pre-release suffix is ignored (matches SimpleModelServerStatus).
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
  Result := (Major > 0) or (Minor > 1) or ((Minor = 1) and (Patch >= 0));
end;

procedure ShowSmsNotice();
var
  Ver, Msg: String;
begin
  Ver := SmsReportedVersion();
  if (Ver <> '') and SmsVersionAtLeast010(Ver) then exit;

  if Ver = '' then
  begin
    if SmsServiceInstalled() then
      Msg := 'SimpleModelServer is installed but not answering on port 11435. Start it from the AiDevHelpers tray (Services page).'
    else
      Msg := 'SimpleModelServer is not installed. Model tools need it.';
  end
  else
    Msg := 'SimpleModelServer ' + Ver + ' is older than 0.1.0. Upgrade it from the AiDevHelpers tray (Services page).';

  Msg := Msg + #13#10#13#10 + 'Release page: https://github.com/AiDevHelpers/SimpleModelServer/releases/latest';
  MsgBox(Msg, mbInformation, MB_OK);
end;

var
  SmsChecked: Boolean;
  SmsCurrent: Boolean;
  SmsJustInstalled: Boolean;

// True when SimpleModelServer needs no install: a current version answers on port 11435, or the service exists but is not answering.
// An older version counts as not installed, so the pinned release upgrades it.
function SmsIsCurrent(): Boolean;
var
  Ver: String;
begin
  if not SmsChecked then
  begin
    Ver := SmsReportedVersion();
    if Ver <> '' then
      SmsCurrent := SmsVersionAtLeast010(Ver)
    else
      SmsCurrent := SmsServiceInstalled();
    SmsChecked := True;
  end;
  Result := SmsCurrent;
end;

// Installed SimpleModelServer is listed checked and grayed out; otherwise it is included by default.
procedure CurPageChanged(CurPageID: Integer);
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

// Runs one optional extension install as the signed-in user, in a visible window.
procedure RunExtensionStep(Script, Status: String; ToPercent: Integer);
var
  ResultCode: Integer;
begin
  WizardForm.StatusLabel.Caption := Status;
  // Started normally so the script's own window shows (a hidden start hides it); -WindowStyle Hidden hides only the console.
  ExecAsOriginalUser('pwsh.exe', '-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "' + ExpandConstant('{tmp}\pkg\') + Script + '"', '', SW_SHOWNORMAL, ewWaitUntilTerminated, ResultCode);
  WizardForm.ProgressGauge.Position := ToPercent;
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

procedure CurStepChanged(CurStep: TSetupStep);
var
  Key: String;
begin
  // The notice is for a SimpleModelServer this setup did not install; one it just installed may still be starting.
  if (CurStep = ssDone) and not SmsJustInstalled then
    ShowSmsNotice();

  if CurStep = ssPostInstall then
  begin
    Key := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{8F3A2C1E-5B7D-4E9A-B6C2-1D0E4F7A9B31}_is1';
    RegWriteDWordValue(HKLM, Key, 'NoRepair', 0);
    RegWriteStringValue(HKLM, Key, 'RepairPath', 'powershell.exe -NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{commonpf}') + '\AiDevHelpers\service-repair.ps1"');

    // Each optional step takes 20% of the bar: SimpleModelServer 40 -> 60, Visual Studio 60 -> 80, VS Code 80 -> 100.
    WizardForm.ProgressGauge.Position := 40;
    if WizardIsComponentSelected('sms') and not SmsIsCurrent() then
      InstallSms();
    WizardForm.ProgressGauge.Position := 60;
    if WizardIsComponentSelected('vs2026') then
      RunExtensionStep('install-vs-extension.ps1', 'Installing the Visual Studio extension...', 80)
    else
      WizardForm.ProgressGauge.Position := 80;
    // VS Code has no installer dialog of its own, so ask first, as the Visual Studio installer does.
    if WizardIsComponentSelected('vscode') and (MsgBox('Install the AiDevHelpers IDE Bridge into VS Code (and VS Code Insiders, if installed)?', mbConfirmation, MB_YESNO) = IDYES) then
      RunExtensionStep('install-vscode-extension.ps1', 'Installing the VS Code extension...', 100)
    else
      WizardForm.ProgressGauge.Position := 100;
  end;
end;
