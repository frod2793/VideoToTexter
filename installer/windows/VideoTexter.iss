#ifndef MyAppVersion
  #define MyAppVersion "1.4.2"
#endif
#ifndef SourceDir
  #define SourceDir "..\..\VideoToText.Avalonia\Publish\win-x64-stage"
#endif
#ifndef OutputDir
  #define OutputDir "..\..\VideoToText.Avalonia\Publish"
#endif

[Setup]
AppId={{B8F4E2A1-6C91-4D3E-9A55-7F2B4C8E1D09}
AppName=VideoTexter
AppVersion={#MyAppVersion}
AppVerName=VideoTexter {#MyAppVersion}
AppPublisher=woodenshield
AppPublisherURL=https://github.com/frod2793/VideoToTexter
AppSupportURL=https://github.com/frod2793/VideoToTexter/issues
AppUpdatesURL=https://github.com/frod2793/VideoToTexter/releases
DefaultDirName={autopf}\VideoTexter
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
DisableProgramGroupPage=yes
#if VER >= 0x06030000
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#else
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
#endif
SetupIconFile=..\..\VideoToText.Avalonia\Assets\AppIcon.ico
UninstallDisplayIcon={app}\VideoToText.Avalonia.exe
OutputDir={#OutputDir}
OutputBaseFilename=VideoTexter_Setup_win-x64
Compression=lzma2/normal
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no

[Languages]
#if FileExists(CompilerPath + "Languages\Korean.isl")
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"
#endif
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\VideoTexter"; Filename: "{app}\VideoToText.Avalonia.exe"
Name: "{autodesktop}\VideoTexter"; Filename: "{app}\VideoToText.Avalonia.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\VideoToText.Avalonia.exe"; Description: "{cm:LaunchProgram,VideoTexter}"; Flags: nowait postinstall skipifsilent
