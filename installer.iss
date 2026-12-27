#define AppName "M428 Tool"
#define AppVersion "1.0.0"
#define AppPublisher "M428 Tool"
#define AppExeName "M428Tool.exe"
#define SrcDir "C:\Users\E121~1\Desktop\AA85~1\M428Tool"

[Setup]
AppId={{8C5A2E10-4B7A-4F62-9E31-7A9D2C0B5F11}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
DefaultDirName={userappdata}\Programs\M428Tool
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
OutputDir={#SrcDir}\out
OutputBaseFilename=M428Tool-Setup
SetupIconFile={#SrcDir}\app.ico
Compression=lzma2/ultra64
SolidCompression=yes
PrivilegesRequired=lowest
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#SrcDir}\out\{#AppExeName}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"; IconFilename: "{app}\{#AppExeName}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon; IconFilename: "{app}\{#AppExeName}"

[Run]
Filename: "{app}\{#AppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(AppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent
