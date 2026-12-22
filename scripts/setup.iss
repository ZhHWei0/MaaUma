[Setup]
AppId=MaaUma
AppName=MaaUma
AppVersion={#Release}
DefaultDirName={localappdata}\Programs\MaaUma
DisableDirPage=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\{#IconFile}
Compression=lzma2/fast
SolidCompression=yes
#ifdef CustomIcon
SetupIconFile={#CustomIcon}
#endif

[Languages]
Name: "zh"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "\config\*,\resource\mfa_layout.json"; Flags: ignoreversion recursesubdirs createallsubdirs
#if FileExists(SourceDir + "\resource\mfa_layout.json")
Source: "{#SourceDir}\resource\mfa_layout.json"; DestDir: "{app}\resource"; Flags: onlyifdoesntexist
#endif

[Icons]
Name: "{userprograms}\MaaUma"; Filename: "{app}\Start MaaUma.cmd"; WorkingDir: "{app}"; IconFilename: "{app}\{#IconFile}"; Flags: runminimized
Name: "{userdesktop}\MaaUma"; Filename: "{app}\Start MaaUma.cmd"; WorkingDir: "{app}"; IconFilename: "{app}\{#IconFile}"; Tasks: desktopicon; Flags: runminimized

[Run]
Filename: "{app}\Start MaaUma.cmd"; WorkingDir: "{app}"; Description: "启动 MaaUma"; Flags: nowait postinstall skipifsilent runminimized
