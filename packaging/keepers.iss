; Windows installer. Built by .github/workflows/release.yml:  ISCC /DVersion=1.0.0 packaging\keepers.iss
#ifndef Version
  #define Version "0.0.0"
#endif
[Setup]
AppId={{6B0F2C1E-5D3A-4C57-9F0B-2E8D7A41C9B3}
AppName=Keepers
AppVersion={#Version}
AppVerName=Keepers {#Version}
AppPublisher=BRUH Automation
AppPublisherURL=https://bruhautomation.com/keepers/
AppSupportURL=https://github.com/bruhautomation/Keepers/issues
; Installs for the current user, so Windows never asks for an administrator.
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\Keepers
DisableProgramGroupPage=yes
DisableDirPage=auto
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
LicenseFile=..\LICENSE
SetupIconFile=..\src\keepers.ico
UninstallDisplayIcon={app}\Keepers.exe
OutputDir=..\dist
OutputBaseFilename=Keepers-Setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
[Tasks]
Name: desktopicon; Description: "Put a shortcut on the desktop"
Name: foldermenu; Description: "Add ""Open in Keepers"" to the right-click menu of folders"
[Files]
Source: "..\Keepers.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
[Icons]
Name: "{autoprograms}\Keepers"; Filename: "{app}\Keepers.exe"
Name: "{autodesktop}\Keepers"; Filename: "{app}\Keepers.exe"; Tasks: desktopicon
[Registry]
Root: HKCU; Subkey: "Software\Classes\Directory\shell\Keepers"; ValueType: string; ValueData: "Open in Keepers"; Flags: uninsdeletekey; Tasks: foldermenu
Root: HKCU; Subkey: "Software\Classes\Directory\shell\Keepers"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\Keepers.exe"; Tasks: foldermenu
Root: HKCU; Subkey: "Software\Classes\Directory\shell\Keepers\command"; ValueType: string; ValueData: """{app}\Keepers.exe"" ""%1"""; Tasks: foldermenu
[Run]
Filename: "{app}\Keepers.exe"; Description: "Open Keepers"; Flags: nowait postinstall skipifsilent
