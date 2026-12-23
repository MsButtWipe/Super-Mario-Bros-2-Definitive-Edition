; Makes the Windows installer. Built by tools/make_release.py, which passes Version, Game, License, OutDir and OutName.
#define Name "Super Mario Bros 2 Definitive Edition"

[Setup]
AppId=SMB2DefinitiveEdition
AppName={#Name}
AppVersion={#Version}
VersionInfoVersion={#Version}
DefaultDirName={autopf}\{#Name}
; For the current person only, so Windows doesn't ask for an administrator and the game can update itself.
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DisableProgramGroupPage=yes
WizardStyle=modern
SetupIconFile={#Icon}
UninstallDisplayIcon={app}\{#Name}.exe
OutputDir={#OutDir}
OutputBaseFilename={#OutName}
Compression=lzma2/max
SolidCompression=yes

[Tasks]
Name: desktopicon; Description: "{cm:CreateDesktopIcon}"

[Files]
Source: "{#Game}"; DestDir: "{app}"; DestName: "{#Name}.exe"; Flags: ignoreversion
Source: "{#License}"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#Name}"; Filename: "{app}\{#Name}.exe"
Name: "{autodesktop}\{#Name}"; Filename: "{app}\{#Name}.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\{#Name}.exe"; Description: "{cm:LaunchProgram,{#Name}}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; What the in-game updater can leave behind
Type: files; Name: "{app}\{#Name}.exe.old"
Type: files; Name: "{app}\{#Name}.exe.update"

; Saves are in %APPDATA%\Godot\app_userdata\SMB2 Godot and stay there after uninstalling.
