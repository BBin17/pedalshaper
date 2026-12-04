#define AppVersion "0.2.4"
#define AppName "PedalShaper"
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

[Files]
Source: "..\artifacts\publish\HePedalCurves.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\artifacts\publish\notices\*"; DestDir: "{app}\notices"; Flags: ignoreversion recursesubdirs

Source: "lang\ChineseSimplified-LICENSE.txt"; DestDir: "{app}\notices"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\HePedalCurves.exe"

[InstallDelete]
Type: files; Name: "{autoprograms}\HE Pedal Curves.lnk"

[Run]
Filename: "{app}\HePedalCurves.exe"; Description: "{cm:OpenPedalShaper}"; Flags: nowait postinstall skipifsilent
