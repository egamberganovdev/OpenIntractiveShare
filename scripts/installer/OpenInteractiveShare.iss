; Optional Inno Setup 6 script for the Windows PC client.
; NOT COMPILED in this workspace: Inno Setup is a Windows tool and was not installed.
; Build first with build_pc.bat, then compile this file with ISCC.exe on Windows.
; The installer is per-user and does not request administrator privileges.

#define AppName "Open Interactive Share"
#define AppVersion "1.0.0"
#define AppPublisher "Open Interactive Share"
#define AppExeName "OpenInteractiveShare.exe"

[Setup]
AppId={{8D2E1B7A-4C4A-4E91-9F2B-7A8C6D5E4F31}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
DefaultDirName={localappdata}\Programs\OpenInteractiveShare
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\..\dist\installer
OutputBaseFilename=OpenInteractiveShare-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\{#AppExeName}
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
; Uzbek is not bundled with Inno Setup by default; add a custom .isl file if needed.

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked

[Files]
Source: "..\..\dist\pc\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"
Name: "{group}\Uninstall {#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExeName}"; Description: "Launch {#AppName}"; Flags: nowait postinstall skipifsilent
