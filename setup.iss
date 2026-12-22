#define Executavel "bin\Release\net10.0-windows\win-x64\publish\Imob.exe"
[Setup]
AppName=Imob
AppVersion={#GetFileVersion(Executavel)}
DefaultDirName={autopf}\Imob
DefaultGroupName=Imob
OutputBaseFilename=Imob-Setup
OutputDir=Instalador
Compression=lzma2
SolidCompression=yes
ArchitecturesInstallIn64BitMode=x64compatible
SetupIconFile=IcoImob.ico

[Files]
Source: "bin\Release\net10.0-windows\win-x64\publish\*"; DestDir: "{app}"; Excludes: "appsettings.Development.json,*.pdb"; Flags: recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Imob"; Filename: "{app}\Imob.exe"
Name: "{autodesktop}\Imob"; Filename: "{app}\Imob.exe"

[Run]
Filename: "{app}\Imob.exe"; Description: "Abrir Imob"; Flags: postinstall nowait skipifsilent