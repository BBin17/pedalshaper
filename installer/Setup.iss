#define AppVersion "0.2.7"
#define AppName "PedalShaper"
#define DriverSHA256 "ef569a3105cd301b89580f18f60c66b339e95296acf2c0dfcaf4b4bbf8ab68fe"
#define HidHideSHA256 "f4bbbcb82e6258641b887c74bc81c4c5f66e4aa811808dfc304347687b7605f6"
[Setup]
AppId={{136C8CA4-88C6-4724-A74D-90E58DC5475C}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=BBin17
AppPublisherURL=https://github.com/BBin17/pedalshaper
AppUpdatesURL=https://github.com/BBin17/pedalshaper/releases
DefaultDirName={localappdata}\Programs\HePedalCurves
DefaultGroupName={#AppName}
UninstallDisplayIcon={app}\HePedalCurves.exe
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.19045
AppMutex=Local\HePedalCurves
OutputDir=..\artifacts\release
OutputBaseFilename=HePedalCurves-Setup-v{#AppVersion}
SetupIconFile=..\assets\pedal-curve.ico
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
VersionInfoVersion={#AppVersion}.0
ShowLanguageDialog=yes
LanguageDetectionMethod=uilanguage
UsePreviousLanguage=no

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "zhcn"; MessagesFile: "lang\ChineseSimplified.isl"

[CustomMessages]
en.OpenPedalShaper=Open PedalShaper
zhcn.OpenPedalShaper=运行 PedalShaper
en.GameOutput=Prepare game output (install signed vJoy and HidHide drivers if needed)
zhcn.GameOutput=准备游戏输出（按需安装签名版 vJoy 和 HidHide 驱动）
en.GameOutputUnavailable=The virtual pedal device could not be prepared. Calibration, preview and saving are available. Check the driver status and run Setup again to enable game output.
zhcn.GameOutputUnavailable=虚拟踏板设备未能准备就绪。校准、预览和保存仍可使用。请检查驱动状态后重新运行安装程序，以便启用游戏输出。
en.PedalIsolationUnavailable=Could not set up pedal isolation. Run Setup again to enable game output.
zhcn.PedalIsolationUnavailable=未能准备踏板隔离。请重新运行安装程序以启用游戏输出。

[Tasks]
Name: "gameoutput"; Description: "{cm:GameOutput}"

[Files]
Source: "..\artifacts\publish\HePedalCurves.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\artifacts\publish\notices\*"; DestDir: "{app}\notices"; Flags: ignoreversion recursesubdirs

Source: "lang\ChineseSimplified-LICENSE.txt"; DestDir: "{app}\notices"; Flags: ignoreversion
Source: "..\artifacts\dependencies\vJoySetup.exe"; Flags: dontcopy
Source: "..\artifacts\dependencies\HidHideSetup.exe"; Flags: dontcopy

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\HePedalCurves.exe"

[InstallDelete]
Type: files; Name: "{autoprograms}\HE Pedal Curves.lnk"

[Run]
Filename: "{app}\HePedalCurves.exe"; Parameters: "--apply-startup"; Flags: runhidden waituntilterminated runasoriginaluser
Filename: "{app}\HePedalCurves.exe"; Description: "{cm:OpenPedalShaper}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{app}\HePedalCurves.exe"; Parameters: "--remove-startup"; Flags: runhidden waituntilterminated; RunOnceId: "RemovePedalShaperStartup"

[Code]
const
  MissingDriver = 10;
  SlotBase = 32;
  SlotLimit = 16;

var
  IsolationNeedsRestart: Boolean;

function NeedRestart(): Boolean;
begin
  Result := IsolationNeedsRestart;
end;

function GameOutputStatus(): Integer;
var
  ExitCode: Integer;
begin
  Result := -1;
  if Exec(ExpandConstant('{app}\HePedalCurves.exe'), '--probe-game-output',
     ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, ExitCode) then
    Result := ExitCode;
end;

function WaitForGameOutput(): Integer;
var
  Attempt: Integer;
begin
  for Attempt := 1 to 8 do
  begin
    Result := GameOutputStatus();
    if (Result = 0) or ((Result > SlotBase) and (Result <= SlotBase + SlotLimit)) then
      Exit;
    Sleep(500);
  end;
end;

function PrepareGameOutput(): Boolean;
var
  Status, ExitCode: Integer;
  DriverSetup, ConfigTool: String;
begin
  Result := False;
  Status := GameOutputStatus();
  if (Status = MissingDriver) and
     not RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\vjoy') then
  begin
    ExtractTemporaryFile('vJoySetup.exe');
    DriverSetup := ExpandConstant('{tmp}\vJoySetup.exe');
    if CompareText(GetSHA256OfFile(DriverSetup), '{#DriverSHA256}') <> 0 then
    begin
      Log('The embedded vJoy setup did not match the pinned hash.');
      Exit;
    end;
    if not ShellExec('runas', DriverSetup,
      '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /COMPONENTS="Apps\vJoyConf"',
      ExpandConstant('{tmp}'), SW_HIDE, ewWaitUntilTerminated, ExitCode) then
    begin
      Log('Unable to launch vJoy setup: ' + IntToStr(ExitCode));
      Exit;
    end;
    Log('Signed vJoy setup exit code: ' + IntToStr(ExitCode));
    if ExitCode <> 0 then
      Exit;
    Status := WaitForGameOutput();
  end;

  if (Status > SlotBase) and (Status <= SlotBase + SlotLimit) then
  begin
    ConfigTool := ExpandConstant('{commonpf64}\vJoy\x64\vJoyConfig.exe');
    if not FileExists(ConfigTool) then
      Exit;
    // Without -f, the vendor tool refuses to replace an existing device.
    if not ShellExec('runas', ConfigTool, IntToStr(Status - SlotBase) + ' -a x y z -b 0 -s 0',
      ExtractFileDir(ConfigTool), SW_HIDE, ewWaitUntilTerminated, ExitCode) then
      Exit;
    Log('vJoy configuration exit code: ' + IntToStr(ExitCode));
    if ExitCode <> 0 then
      Exit;
    Status := WaitForGameOutput();
  end;

  Log('Virtual pedal readiness: ' + IntToStr(Status));
  Result := Status = 0;
end;

function PreparePedalIsolation(): Boolean;
var
  ExitCode: Integer;
  DriverSetup: String;
begin
  Result := True;
  if RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\HidHide') then
    Exit;
  Result := False;
  ExtractTemporaryFile('HidHideSetup.exe');
  DriverSetup := ExpandConstant('{tmp}\HidHideSetup.exe');
  if CompareText(GetSHA256OfFile(DriverSetup), '{#HidHideSHA256}') <> 0 then
  begin
    Log('The embedded HidHide setup did not match the pinned hash.');
    Exit;
  end;
  if not ShellExec('runas', DriverSetup, '/quiet /norestart', ExpandConstant('{tmp}'),
    SW_HIDE, ewWaitUntilTerminated, ExitCode) then
  begin
    Log('Unable to launch HidHide setup: ' + IntToStr(ExitCode));
    Exit;
  end;
  Log('Signed HidHide setup exit code: ' + IntToStr(ExitCode));
  Result := (ExitCode = 0) or (ExitCode = 3010);
  // A fresh class filter must attach to existing HID devices before game output starts.
  IsolationNeedsRestart := Result;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep <> ssPostInstall) or not WizardIsTaskSelected('gameoutput') then
    Exit;
  try
    if not PrepareGameOutput() then
      SuppressibleMsgBox(CustomMessage('GameOutputUnavailable'), mbInformation, MB_OK, IDOK)
    else if not PreparePedalIsolation() then
      SuppressibleMsgBox(CustomMessage('PedalIsolationUnavailable'), mbInformation, MB_OK, IDOK);
  except
    Log(GetExceptionMessage());
    SuppressibleMsgBox(CustomMessage('GameOutputUnavailable'), mbInformation, MB_OK, IDOK);
  end;
end;
