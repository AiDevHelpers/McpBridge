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
Filename: "pwsh.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{tmp}\pkg\install-vs-extension.ps1"""; Components: vs2026; StatusMsg: "Installing the Visual Studio extension..."; Flags: runasoriginaluser runhidden waituntilterminated
Filename: "pwsh.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{tmp}\pkg\install-vscode-extension.ps1"""; Components: vscode; StatusMsg: "Installing the VS Code extension..."; Flags: runasoriginaluser runhidden waituntilterminated

[UninstallRun]
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\service-uninstall.ps1"""; RunOnceId: "ServiceUninstall"; Flags: runhidden waituntilterminated

[Registry]
; The watchdog is the only logon starter. Older builds wrote a Run entry; remove it for the installing user.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "AiDevHelpers"; Flags: deletevalue uninsdeletevalue

[Code]
// Repair: Apps & Features runs the pinned repair script. Inno writes its uninstall entry as NoRepair, so clear it and set the command
// after that entry exists.
procedure CurStepChanged(CurStep: TSetupStep);
var
  Key: String;
begin
  if CurStep = ssPostInstall then
  begin
    Key := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{8F3A2C1E-5B7D-4E9A-B6C2-1D0E4F7A9B31}_is1';
    RegWriteDWordValue(HKLM, Key, 'NoRepair', 0);
    RegWriteStringValue(HKLM, Key, 'RepairPath', 'powershell.exe -NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{commonpf}') + '\AiDevHelpers\service-repair.ps1"');
  end;
end;
