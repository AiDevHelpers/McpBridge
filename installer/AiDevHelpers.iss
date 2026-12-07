; AiDevHelpers installer (Inno Setup 6). Built by scripts/build-installer.ps1 from artifacts/package.
; The setup copies the package to a temp folder and runs the pinned service-install.ps1 from there, which installs to
; %ProgramFiles%\AiDevHelpers and starts the Host service. The Host service's watchdog starts the tray in each user's session.

#ifndef AppVersion
#define AppVersion "0.1.0-dev"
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
// SimpleModelServer (decision D1): the installer does not ship it. After install it reads the version on port 11435 and the
// service state, and points to the release page when SimpleModelServer is missing or older than 0.1.0.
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

// Runs one optional extension install as the signed-in user, in a visible window, then shows whether it worked.
procedure RunExtensionStep(Script, Status, Name: String; ToPercent: Integer);
var
  ResultCode: Integer;
begin
  WizardForm.StatusLabel.Caption := Status;
  if not ExecAsOriginalUser('pwsh.exe', '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{tmp}\pkg\') + Script + '"', '', SW_SHOW, ewWaitUntilTerminated, ResultCode) or (ResultCode <> 0) then
    MsgBox(Name + ' could not be installed (exit code ' + IntToStr(ResultCode) + '). Run the setup again to retry.', mbError, MB_OK)
  else
    MsgBox(Name + ' is installed. Reload the window to activate it.', mbInformation, MB_OK);
  WizardForm.ProgressGauge.Position := ToPercent;
end;

// One total bar: the file copy fills the first 60%, the extension steps fill the rest. Per-file status text is hidden.
procedure CurInstallProgressChanged(CurProgress, MaxProgress: Integer);
begin
  WizardForm.StatusLabel.Caption := 'Installing Ai Dev Helpers...';
  WizardForm.ProgressGauge.Max := 100;
  if MaxProgress > 0 then
    WizardForm.ProgressGauge.Position := CurProgress * 60 div MaxProgress;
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

var
  RunningPage: TWizardPage;
  RunningMemo: TNewMemo;

// Fills RunningMemo with each running AiDevHelpers program and its PID. Returns how many are running.
function RefreshRunning(): Integer;
var
  ResultCode, I, J, Count: Integer;
  Images, Lines: TArrayOfString;
  FileName, Row, ImageName, Rest, Pid: String;
begin
  Count := 0;
  RunningMemo.Lines.Clear;
  FileName := ExpandConstant('{tmp}\running.txt');

  Exec(ExpandConstant('{cmd}'), '/c sc queryex AiDevHelpers | findstr /C:"PID" > "' + FileName + '"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  if LoadStringsFromFile(FileName, Lines) then
    for J := 0 to GetArrayLength(Lines) - 1 do
      if Pos(':', Lines[J]) > 0 then
      begin
        Pid := Trim(Copy(Lines[J], Pos(':', Lines[J]) + 1, Length(Lines[J])));
        if (Pid <> '') and (Pid <> '0') then
        begin
          RunningMemo.Lines.Add('AiDevHelpers service    PID ' + Pid);
          Count := Count + 1;
        end;
      end;

  SetArrayLength(Images, 6);
  Images[0] := 'AiDevHelpers.Tray.exe';
  Images[1] := 'AiDevHelpers.Host.exe';
  Images[2] := 'AiDevHelpers.MCP.Http.exe';
  Images[3] := 'AiDevHelpers.MCP.Shim.exe';
  Images[4] := 'scripthelper.exe';
  Images[5] := 'scripthelper-broker.exe';
  for I := 0 to GetArrayLength(Images) - 1 do
  begin
    Exec(ExpandConstant('{cmd}'), '/c tasklist /FI "IMAGENAME eq ' + Images[I] + '" /FO CSV /NH > "' + FileName + '"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    if LoadStringsFromFile(FileName, Lines) then
      for J := 0 to GetArrayLength(Lines) - 1 do
      begin
        // CSV row: "image","pid",... with the quotes removed.
        Row := Lines[J];
        StringChangeEx(Row, '"', '', True);
        if Pos(',', Row) > 0 then
        begin
          ImageName := Copy(Row, 1, Pos(',', Row) - 1);
          Rest := Copy(Row, Pos(',', Row) + 1, Length(Row));
          Pid := Copy(Rest, 1, Pos(',', Rest) - 1);
          if Pid <> '' then
          begin
            RunningMemo.Lines.Add(ImageName + '    PID ' + Pid);
            Count := Count + 1;
          end;
        end;
      end;
  end;

  Result := Count;
end;

procedure InitializeWizard();
begin
  RunningPage := CreateCustomPage(wpSelectComponents, 'Close running programs', 'These AiDevHelpers programs must close before setup can install.');
  RunningMemo := TNewMemo.Create(RunningPage);
  RunningMemo.Parent := RunningPage.Surface;
  RunningMemo.Align := alClient;
  RunningMemo.ReadOnly := True;
  RunningMemo.ScrollBars := ssVertical;
end;

// The page shows only when something is running; Next closes those programs and continues.
function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := False;
  if PageID = RunningPage.ID then
    Result := RefreshRunning() = 0;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = RunningPage.ID then
    WizardForm.NextButton.Caption := 'Close and continue'
  else
    WizardForm.NextButton.Caption := SetupMessage(msgButtonNext);
end;

// Stops the service and the programs the running-programs page listed (close request, 10 seconds, then kill).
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
  if CurStep = ssDone then
    ShowSmsNotice();

  if CurStep = ssPostInstall then
  begin
    Key := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{8F3A2C1E-5B7D-4E9A-B6C2-1D0E4F7A9B31}_is1';
    RegWriteDWordValue(HKLM, Key, 'NoRepair', 0);
    RegWriteStringValue(HKLM, Key, 'RepairPath', 'powershell.exe -NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{commonpf}') + '\AiDevHelpers\service-repair.ps1"');

    // Each optional extension takes 20% of the bar: 60 -> 80 -> 100.
    WizardForm.ProgressGauge.Position := 60;
    if WizardIsComponentSelected('vs2026') then
      RunExtensionStep('install-vs-extension.ps1', 'Installing the Visual Studio extension...', 'The Visual Studio extension', 80)
    else
      WizardForm.ProgressGauge.Position := 80;
    if WizardIsComponentSelected('vscode') then
      RunExtensionStep('install-vscode-extension.ps1', 'Installing the VS Code extension...', 'The VS Code extension', 100)
    else
      WizardForm.ProgressGauge.Position := 100;
  end;
end;
