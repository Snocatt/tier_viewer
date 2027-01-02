; Tier Player installer (Inno Setup 6). Built by tools/build-installer.ps1, which publishes the app
; into dist\app first. Per-user install: no admin rights needed.

#define AppName "Tier Player"
#define AppVersion "1.0.0"
; Numeric part only: Windows file version fields take no pre-release label.
#define AppNumVersion "1.0.0"
#define AppExe "tierp.exe"
#define Root ".."
#define AppDir Root + "\dist\app"

[Setup]
AppId={{6E0B7C3A-2F5D-4B8E-9C1A-7D4F2E9B3A61}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Snocatt
AppPublisherURL=https://github.com/Snocatt/tier_viewer
AppSupportURL=https://github.com/Snocatt/tier_viewer/issues
DefaultDirName={localappdata}\Programs\TierPlayer
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
LicenseFile={#Root}\LICENSE.txt
OutputDir={#Root}\dist
OutputBaseFilename=TierPlayer-{#AppVersion}-Setup
SetupIconFile={#Root}\assets\brand\tierp.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
; Installers up to 2027-01-01 told their uninstaller to delete the whole tools folder (with Faster-Whisper-XXL in it).
; Appending to that log, the default, would keep the rule alive after an update.
UninstallLogMode=overwrite
VersionInfoVersion={#AppNumVersion}

[Languages]
; English first: the fallback when Windows' language is neither.
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ko"; MessagesFile: "compiler:Languages\Korean.isl"

[CustomMessages]
ko.CompMain=Tier Player (필수)
en.CompMain=Tier Player (required)
ko.CompOnline=온라인 영상 지원 (유튜브 등: yt-dlp, Deno, ffmpeg)
en.CompOnline=Online video support (YouTube and more: yt-dlp, Deno, ffmpeg)
ko.Guide=Tier Player 사용 설명서
en.Guide=Tier Player user guide
ko.GuideFile=GUIDE-ko.html
en.GuideFile=GUIDE.html

[Types]
Name: "full"; Description: "{code:FullType}"
Name: "custom"; Description: "{code:CustomType}"; Flags: iscustom

[Components]
Name: "main"; Description: "{cm:CompMain}"; Types: full custom; Flags: fixed
Name: "online"; Description: "{cm:CompOnline}"; Types: full

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#AppDir}\*"; DestDir: "{app}"; Excludes: "yt-dlp.exe,deno.exe,ffmpeg.exe,*.pdb,*.xml"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: main
Source: "{#AppDir}\yt-dlp.exe"; DestDir: "{app}"; Flags: ignoreversion; Components: online
Source: "{#AppDir}\deno.exe"; DestDir: "{app}"; Flags: ignoreversion; Components: online
Source: "{#AppDir}\ffmpeg.exe"; DestDir: "{app}"; Flags: ignoreversion; Components: online
Source: "{#Root}\LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Root}\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Root}\dist\licenses\*"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "README.txt"; DestDir: "{app}"; Flags: ignoreversion

[Dirs]
; After an update the folders already existed, so without this the uninstaller would leave them behind empty.
Name: "{app}\cs"; Flags: uninsalwaysuninstall
Name: "{app}\de"; Flags: uninsalwaysuninstall
Name: "{app}\es"; Flags: uninsalwaysuninstall
Name: "{app}\fr"; Flags: uninsalwaysuninstall
Name: "{app}\it"; Flags: uninsalwaysuninstall
Name: "{app}\ja"; Flags: uninsalwaysuninstall
Name: "{app}\ko"; Flags: uninsalwaysuninstall
Name: "{app}\pl"; Flags: uninsalwaysuninstall
Name: "{app}\pt-BR"; Flags: uninsalwaysuninstall
Name: "{app}\ru"; Flags: uninsalwaysuninstall
Name: "{app}\tr"; Flags: uninsalwaysuninstall
Name: "{app}\zh-Hans"; Flags: uninsalwaysuninstall
Name: "{app}\zh-Hant"; Flags: uninsalwaysuninstall
Name: "{app}\runtimes"; Flags: uninsalwaysuninstall
Name: "{app}\runtimes\win-x64"; Flags: uninsalwaysuninstall
Name: "{app}\runtimes\win-x64\native"; Flags: uninsalwaysuninstall
Name: "{app}\x64"; Flags: uninsalwaysuninstall
Name: "{app}\licenses"; Flags: uninsalwaysuninstall

[InstallDelete]
; Files of older versions that this one no longer has (the 32-bit 7z.dll was never used).
Type: filesandordirs; Name: "{app}\x86"
Type: files; Name: "{app}\Magick.NET-NOTICE.txt"

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autoprograms}\{cm:Guide}"; Filename: "{app}\{cm:GuideFile}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; Win+R "tierp"
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\App Paths\{#AppExe}"; ValueType: string; ValueName: ""; ValueData: "{app}\{#AppExe}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\App Paths\{#AppExe}"; ValueType: string; ValueName: "Path"; ValueData: "{app}"

[Run]
Filename: "{app}\{#AppExe}"; Parameters: "--register-menu"; Flags: runhidden waituntilterminated
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\{cm:GuideFile}"; Description: "{cm:Guide}"; Flags: postinstall shellexec skipifsilent

[UninstallRun]
; Takes out "Set as default player" entries, if the user made them.
Filename: "{app}\{#AppExe}"; Parameters: "--unregister"; Flags: runhidden waituntilterminated; RunOnceId: "Unregister"

[UninstallDelete]
; Online tools the app downloaded later (when the component was skipped), and yt-dlp's self-update leftovers.
Type: files; Name: "{app}\yt-dlp.exe"
Type: files; Name: "{app}\yt-dlp.exe.old"
Type: files; Name: "{app}\deno.exe"
Type: files; Name: "{app}\ffmpeg.exe"
; Only what the app fetched itself: people also keep Faster-Whisper-XXL and its models in this folder.
Type: files; Name: "{localappdata}\TierPlayer\tools\yt-dlp.exe"
Type: files; Name: "{localappdata}\TierPlayer\tools\yt-dlp.exe.old"
Type: files; Name: "{localappdata}\TierPlayer\tools\deno.exe"
Type: files; Name: "{localappdata}\TierPlayer\tools\ffmpeg.exe"
Type: files; Name: "{localappdata}\TierPlayer\tools\gallery-dl.exe"
Type: files; Name: "{app}\gallery-dl.exe"
Type: dirifempty; Name: "{localappdata}\TierPlayer\tools"
Type: filesandordirs; Name: "{app}\tierp.exe.WebView2"
Type: dirifempty; Name: "{app}"

[Code]
function FullType(Param: String): String;
begin
  if ActiveLanguage = 'ko' then Result := '전체 설치 (권장)' else Result := 'Full installation (recommended)';
end;

function CustomType(Param: String): String;
begin
  if ActiveLanguage = 'ko' then Result := '직접 선택' else Result := 'Custom installation';
end;
