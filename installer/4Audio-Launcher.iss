; 4 Audio Launcher setup (Inno Setup 6.7+). Built by CI:
;   ISCC.exe /DAppVersion=2.0.0-beta.1 /DFileVersion=2.0.0.1 /DPublishDir=<dotnet publish output> installer\4Audio-Launcher.iss
; Per-user install, no administrator rights: %LocalAppData%\Programs\4 Audio\Launcher (vendor folder per 4 UI KIT
; tokens/brand.json). Uninstalling removes the program only. Installed plug-ins and the prompt library
; (%LocalAppData%\4 Audio\Launcher; the launcher moves an R4N Launcher's data there at its first start) are kept.
; The icon and wizard image are the 4 (4 UI KIT artwork) placed by brand/make_brand.py.

#ifndef AppVersion
  #error AppVersion is missing (the full version in release.json)
#endif
#ifndef FileVersion
  #error FileVersion is missing (four numbers, in release.json): Windows resources cannot hold "-beta.1"
#endif
#ifndef PublishDir
  #define PublishDir "..\publish"
#endif

[Setup]
; the AppId is the one the R4N Launcher shipped with: 4 Audio Launcher installs over it as an upgrade
AppId={{3F6A2C1E-8B47-4D2A-9E5B-7C1D4F8A2B60}
AppName=4 Audio Launcher
AppVersion={#AppVersion}
AppVerName=4 Audio Launcher {#AppVersion}
AppPublisher=4 Audio
AppPublisherURL=https://github.com/R4N-WAV/R4N-LAUNCHER
AppCopyright=© 4 Audio
VersionInfoVersion={#FileVersion}
VersionInfoProductTextVersion={#AppVersion}
VersionInfoTextVersion={#AppVersion}
VersionInfoCompany=4 Audio
VersionInfoProductName=4 Audio Launcher
VersionInfoDescription=4 Audio Launcher setup
DefaultDirName={localappdata}\Programs\4 Audio\Launcher
; move an R4N Launcher installation to the new folder instead of reusing "R4N Launcher"
UsePreviousAppDir=no
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\dist
OutputBaseFilename=4-Audio-Launcher-{#AppVersion}-Windows-x64-Setup
SetupIconFile=..\src\R4N.Launcher\Assets\4audio.ico
WizardSmallImageFile=wizard-small-55.bmp,wizard-small-64.bmp,wizard-small-69.bmp,wizard-small-83.bmp,wizard-small-92.bmp,wizard-small-110.bmp,wizard-small-119.bmp,wizard-small-138.bmp
UninstallDisplayIcon={app}\4 Audio Launcher.exe
UninstallDisplayName=4 Audio Launcher
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; a running launcher is closed for the upgrade (it holds its own files)
CloseApplications=yes
RestartApplications=no

[Messages]
FinishedLabel=4 Audio Launcher is installed. Uninstalling it later keeps your installed plug-ins and your prompt library.

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked

[InstallDelete]
; replace the previous program files completely on upgrade (user data lives elsewhere)
Type: filesandordirs; Name: "{app}\*"
; an upgrade from the R4N Launcher: remove its program folder and shortcuts (prompts and settings are elsewhere and stay)
Type: filesandordirs; Name: "{localappdata}\Programs\R4N Launcher"
Type: files; Name: "{userprograms}\R4N Launcher.lnk"
Type: files; Name: "{userdesktop}\R4N Launcher.lnk"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\4 Audio Launcher"; Filename: "{app}\4 Audio Launcher.exe"
Name: "{userdesktop}\4 Audio Launcher"; Filename: "{app}\4 Audio Launcher.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\4 Audio Launcher.exe"; Description: "Open 4 Audio Launcher"; Flags: nowait postinstall skipifsilent
