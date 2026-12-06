; R4N Launcher setup (Inno Setup 6.7+). Built by CI:
;   ISCC.exe /DAppVersion=1.1.0 /DPublishDir=<dotnet publish output> installer\R4N-Launcher.iss
; Per-user install, no administrator rights: %LocalAppData%\Programs\R4N Launcher.
; Uninstalling removes the program only. Installed plug-ins and the prompt library
; (%LocalAppData%\R4N\Launcher) are kept.

#ifndef AppVersion
  #define AppVersion "1.1.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\publish"
#endif

[Setup]
AppId={{3F6A2C1E-8B47-4D2A-9E5B-7C1D4F8A2B60}
AppName=R4N Launcher
AppVersion={#AppVersion}
AppVerName=R4N Launcher {#AppVersion}
AppPublisher=R4N
AppPublisherURL=https://github.com/R4N-WAV/R4N-LAUNCHER
VersionInfoVersion={#AppVersion}
VersionInfoDescription=R4N Launcher setup
DefaultDirName={localappdata}\Programs\R4N Launcher
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\dist
OutputBaseFilename=R4N-Launcher-{#AppVersion}-Windows-x64-Setup
SetupIconFile=..\src\R4N.Launcher\Assets\r4n.ico
UninstallDisplayIcon={app}\R4N Launcher.exe
UninstallDisplayName=R4N Launcher
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; a running launcher is closed for the upgrade (it holds its own files)
CloseApplications=yes
RestartApplications=no

[Messages]
FinishedLabel=R4N Launcher is installed. Uninstalling it later keeps your installed plug-ins and your prompt library.

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked

[InstallDelete]
; replace the previous program files completely on upgrade (user data lives elsewhere)
Type: filesandordirs; Name: "{app}\*"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\R4N Launcher"; Filename: "{app}\R4N Launcher.exe"
Name: "{userdesktop}\R4N Launcher"; Filename: "{app}\R4N Launcher.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\R4N Launcher.exe"; Description: "Open R4N Launcher"; Flags: nowait postinstall skipifsilent
