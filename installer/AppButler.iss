; AppButler / 应用管家 — Inno Setup 6 installer script
; Build with scripts/release.ps1 or:
;   $env:APPBUTLER_VERSION = (Get-Content ..\version.txt -Raw).Trim()
;   ISCC.exe AppButler.iss

#define MyAppName "应用管家"
#define MyAppPublisher "AppButler"
#define MyAppExeName "AppButler.exe"
#define MyAppVersion GetEnv("APPBUTLER_VERSION")
#if MyAppVersion == ""
  #error APPButlerVersion environment variable is required.
#endif
#define RepoRoot AddBackslash(SourcePath) + ".."
#define BuildDir RepoRoot + "\dist\AppButler-" + MyAppVersion + "\win-x64"

[Setup]
AppId={{7F3B9C2E-6A4D-4E8F-9B1A-2D5C8F0E3A71}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
VersionInfoVersion={#MyAppVersion}
VersionInfoTextVersion={#MyAppVersion}
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppVersion}
VersionInfoDescription=应用管家 — 本地桌面应用更新管理器
VersionInfoCompany={#MyAppPublisher}
DefaultDirName={autopf}\AppButler
DefaultGroupName=应用管家
DisableProgramGroupPage=yes
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog commandline
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#RepoRoot}\release
OutputBaseFilename=AppButler-Setup-{#MyAppVersion}
SetupIconFile={#RepoRoot}\src\AppButler\Assets\app.ico
UninstallDisplayIcon={app}\AppButler.exe
UninstallDisplayName=应用管家
LicenseFile={#RepoRoot}\LICENSE
WizardImageFile={#RepoRoot}\installer\assets\wizard.bmp
WizardSmallImageFile={#RepoRoot}\installer\assets\wizard-small.bmp
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
SetupLogging=yes
CloseApplications=yes
RestartApplications=no
AllowNoIcons=yes
MinVersion=10.0.17763

[Languages]
Name: "chinesesimplified"; MessagesFile: "{#RepoRoot}\installer\languages\ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "附加任务："; Flags: checkedonce

[Files]
Source: "{#BuildDir}\AppButler.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#RepoRoot}\docs\使用说明.txt"; DestDir: "{app}"; DestName: "使用说明.txt"; Flags: ignoreversion
Source: "{#RepoRoot}\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
Source: "{#RepoRoot}\docs\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; DestName: "THIRD-PARTY-NOTICES.md"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\应用管家"; Filename: "{app}\AppButler.exe"; Comment: "发现更新，把选择权留给你"
Name: "{autodesktop}\应用管家"; Filename: "{app}\AppButler.exe"; Comment: "发现更新，把选择权留给你"; Tasks: desktopicon

[Run]
Filename: "{app}\AppButler.exe"; Description: "立即启动应用管家"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\cmd.exe"; Parameters: "/C taskkill /IM AppButler.exe /F >NUL 2>&1"; Flags: runhidden; RunOnceId: "StopAppButler"
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN AppButler /F"; Flags: runhidden; RunOnceId: "RemoveAppButlerStartupTask"
