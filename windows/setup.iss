#ifndef PayloadDir
  #error PayloadDir is required
#endif
#ifndef BuildOutput
  #error BuildOutput is required
#endif
#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif

[Setup]
AppId={{AA444BC7-417E-45D6-A9E7-A8DDCE56F674}
AppName=Mantis Windows Native
AppVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\Mantis Windows Native
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19044
DisableProgramGroupPage=yes
DisableDirPage=no
UninstallDisplayIcon={app}\Mantis.Desktop.exe
OutputDir={#BuildOutput}
OutputBaseFilename=Mantis-Windows-Native-Setup-x64
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "it"; MessagesFile: "compiler:Languages\Italian.isl"

[Tasks]
Name: "desktopicon"; Description: "Crea un collegamento sul desktop"; Flags: unchecked

[Files]
Source: "{#PayloadDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Mantis Windows Native"; Filename: "{app}\Mantis.Desktop.exe"
Name: "{autodesktop}\Mantis Windows Native"; Filename: "{app}\Mantis.Desktop.exe"; Tasks: desktopicon
