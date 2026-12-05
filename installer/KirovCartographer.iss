; Inno Setup script for Kirov Cartographer (https://jrsoftware.org/isinfo.php)
; Built by release.bat / GitHub Actions after the portable publish:  iscc /DMyVersion=1.0.0 installer\KirovCartographer.iss

#ifndef MyVersion
  #define MyVersion "1.0.0"
#endif
#define MyApp "Kirov Cartographer"
#define Src "..\release\KirovCartographer-" + MyVersion

[Setup]
AppId={{6B0E9D3C-4F1A-4E7B-9C2D-8A5F3E1B7C40}
AppName={#MyApp}
AppVersion={#MyVersion}
AppPublisher=Nyx Systems
AppPublisherURL=https://github.com/mgiakalaras/KirovCartographer
DefaultDirName={autopf}\Kirov Cartographer
DefaultGroupName={#MyApp}
UninstallDisplayIcon={app}\KirovCartographer.exe
SetupIconFile=..\src\KirovCartographer.App\Assets\app.ico
LicenseFile=..\LICENSE
OutputDir=..\release
OutputBaseFilename=KirovCartographer-{#MyVersion}-setup
Compression=lzma2/max
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequiredOverridesAllowed=dialog
WizardStyle=modern

[Files]
Source: "{#Src}\KirovCartographer.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Src}\KirovCartographer.Cli.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Src}\*.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Src}\LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyApp}"; Filename: "{app}\KirovCartographer.exe"
Name: "{group}\User guide"; Filename: "{app}\USER-GUIDE.md"
Name: "{autodesktop}\{#MyApp}"; Filename: "{app}\KirovCartographer.exe"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"

[Run]
Filename: "{app}\KirovCartographer.exe"; Description: "Start {#MyApp}"; Flags: nowait postinstall skipifsilent
