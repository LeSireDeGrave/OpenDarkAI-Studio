; Package the verified Windows x64 portable distribution without rebuilding Studio.
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef PayloadDir
  #error Specify /DPayloadDir=path to the extracted Windows x64 ZIP.
#endif
#ifndef OutputDir
  #error Specify /DOutputDir=path to the installer output directory.
#endif
#define AppName "OpenDarkAI Studio"
#define AppPublisher "Le Sire De Grave"
#define AppExe "OpenDarkAI.Studio.exe"
#define AppUrl "https://github.com/LeSireDeGrave/OpenDarkAI-Studio"

[Setup]
; Keep this installation ID unchanged for every subsequent version.
AppId={{9E95B524-370D-4A9A-95C8-BE6DDF4F2710}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
DefaultDirName={localappdata}\Programs\{#AppName}
DefaultGroupName={#AppName}
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
UsePreviousAppDir=yes
DisableDirPage=auto
DisableProgramGroupPage=yes
DisableWelcomePage=no
CloseApplications=yes
CloseApplicationsFilter=OpenDarkAI.Studio.exe,OpenDarkAI.Core.exe
RestartApplications=no
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\{#AppExe}
SourceDir=..
OutputDir={#OutputDir}
OutputBaseFilename=OpenDarkAI-Studio-Setup-v{#AppVersion}
SetupIconFile=Studio\Assets\opendarkai-studio.ico
WizardStyle=modern dark windows11 hidebevels
WizardBackColor=#0B1220
WizardImageBackColor=#0D1728
WizardSmallImageBackColor=#0D1728
WizardImageFile=Studio\Assets\premium-magic.png
WizardSmallImageFile=Studio\Assets\opendarkai-studio-logo.png
WizardImageStretch=yes
Compression=lzma2/max
SolidCompression=yes
VersionInfoVersion={#AppVersion}
VersionInfoProductVersion={#AppVersion}
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} Setup
VersionInfoCompany={#AppPublisher}

[Languages]
Name: "french"; MessagesFile: "compiler:Languages\French.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "italian"; MessagesFile: "compiler:Languages\Italian.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PayloadDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

; Preferences and programming history are stored separately under
; %LOCALAPPDATA%\OpenDarkAI Studio. Setup and Uninstall never modify that folder.
