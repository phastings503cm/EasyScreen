; EasyScreen for Windows — per-user installer (no admin rights needed).
; Built by windows/scripts/build.ps1, which passes:
;   /DAppVersion=1.2.3  /DRuntime=win-x64|win-arm64  /DSourceExe=<published EasyScreen.exe>
;   /DOutputDir=<folder>  /DOutputBaseFilename=EasyScreen-1.2.3-win-x64-setup

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef Runtime
  #define Runtime "win-x64"
#endif
#ifndef SourceExe
  #define SourceExe "..\artifacts\publish\" + Runtime + "\EasyScreen.exe"
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts"
#endif
#ifndef OutputBaseFilename
  #define OutputBaseFilename "EasyScreen-" + AppVersion + "-" + Runtime + "-setup"
#endif

[Setup]
AppId={{1C198E15-07D6-427D-91C5-7B583432F8BE}
AppName=EasyScreen
AppVersion={#AppVersion}
AppVerName=EasyScreen {#AppVersion}
AppPublisher=Patrick Hastings
AppPublisherURL=https://github.com/phastings503cm/EasyScreen
AppSupportURL=https://github.com/phastings503cm/EasyScreen/issues
AppUpdatesURL=https://github.com/phastings503cm/EasyScreen/releases
AppCopyright=Copyright © 2026 Patrick Hastings
VersionInfoVersion={#AppVersion}.0
; Per-user: %LOCALAPPDATA%\Programs\EasyScreen, no UAC prompt.
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\EasyScreen
DisableDirPage=auto
DefaultGroupName=EasyScreen
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\EasyScreen.exe
UninstallDisplayName=EasyScreen
SetupIconFile=..\src\EasyScreen\Assets\EasyScreen.ico
OutputDir={#OutputDir}
OutputBaseFilename={#OutputBaseFilename}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; Close a running EasyScreen before replacing it.
CloseApplications=force
CloseApplicationsFilter=EasyScreen.exe
RestartApplications=no
#if Runtime == "win-arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif
#if FileExists(AddBackslash(SourcePath) + "..\..\LICENSE")
LicenseFile=..\..\LICENSE
#endif

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "startup"; Description: "Start EasyScreen when I sign in"; GroupDescription: "Startup:"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceExe}"; DestDir: "{app}"; DestName: "EasyScreen.exe"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\EasyScreen"; Filename: "{app}\EasyScreen.exe"; Comment: "Capture and annotate screenshots"
Name: "{userdesktop}\EasyScreen"; Filename: "{app}\EasyScreen.exe"; Tasks: desktopicon

[Registry]
; Start at sign-in (the app's Settings toggle manages the same value later).
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "EasyScreen"; ValueData: """{app}\EasyScreen.exe"" --background"; Flags: uninsdeletevalue; Tasks: startup
; Tells the app the installer already asked, so its first launch doesn't turn start-at-sign-in back on.
Root: HKCU; Subkey: "Software\EasyScreen"; ValueType: dword; ValueName: "InstallerConfiguredStartup"; ValueData: 1; Flags: uninsdeletekey

[Run]
Filename: "{app}\EasyScreen.exe"; Description: "Launch EasyScreen"; Flags: nowait postinstall skipifsilent

[Code]
procedure StopEasyScreen();
var
  ResultCode: Integer;
begin
  { EasyScreen lives in the notification area; make sure no copy holds the exe open. }
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM EasyScreen.exe /FI "USERNAME eq ' + GetUserNameString + '"',
       '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopEasyScreen();
  Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  { Unticking "Start when I sign in" on an upgrade removes an entry made earlier. }
  if (CurStep = ssPostInstall) and (not WizardIsTaskSelected('startup')) then
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'EasyScreen');
end;

function InitializeUninstall(): Boolean;
begin
  StopEasyScreen();
  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'EasyScreen');
end;
