; Cobble installer for Windows. Compile with:
;   ISCC.exe /DAppVersion=0.1.0 /DSourceDir=E:\atticus-project\cobble-win\dist\app Cobble.iss
; scripts/build.ps1 does this automatically when Inno Setup 6 is installed.

#ifndef AppVersion
#define AppVersion "0.1.0"
#endif

#ifndef SourceDir
#define SourceDir "..\dist\app"
#endif

[Setup]
AppId={{8B9E6D9A-3D38-4E84-9B6A-6C4D5A4A9C21}
AppName=Cobble
AppVersion={#AppVersion}
AppPublisher=SaarthurR and contributors
AppPublisherURL=https://github.com/SaarthurR/atticus-mac
AppSupportURL=https://github.com/SaarthurR/atticus-mac
AppUpdatesURL=https://github.com/SaarthurR/atticus-mac
DefaultDirName={localappdata}\Programs\Cobble
DefaultGroupName=Cobble
DisableProgramGroupPage=yes
LicenseFile={#SourceDir}\LICENSE
OutputDir=..\dist
OutputBaseFilename=Cobble-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
UninstallDisplayName=Cobble
UninstallDisplayIcon={app}\Cobble.exe
SetupLogging=yes
CloseApplications=yes
UsePreviousAppDir=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional icons:"; Flags: unchecked

[InstallDelete]
Type: filesandordirs; Name: "{app}\brain"
Type: filesandordirs; Name: "{app}\runtime"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Cobble"; Filename: "{app}\Cobble.exe"
Name: "{autodesktop}\Cobble"; Filename: "{app}\Cobble.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Cobble.exe"; Description: "Launch Cobble"; Flags: nowait postinstall skipifsilent
