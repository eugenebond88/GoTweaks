; Builds GoTweaksSetup_<version>.exe with Inno Setup 6.
; Normally started by scripts\Build.ps1 -Installer, which passes:
;   AppVersion  package version, e.g. 0.3.2785.0
;   PackageDir  folder with the built .msixbundle, .cer and Dependencies\x64
; The update inside the app runs the setup with /SILENT /NORESTART /UPDATE=1.

#ifndef AppVersion
  #error AppVersion is not defined. Use scripts\Build.ps1 -Installer.
#endif
#ifndef PackageDir
  #error PackageDir is not defined. Use scripts\Build.ps1 -Installer.
#endif

[Setup]
AppId={{C584773D-5645-497C-B536-10E0C73FFF36}
AppName=GoTweaks
AppVersion={#AppVersion}
AppVerName=GoTweaks {#AppVersion}
AppPublisher=GoTweaks
AppPublisherURL=https://github.com/eugenebond88/GoTweaks
AppUpdatesURL=https://github.com/eugenebond88/GoTweaks/releases
VersionInfoVersion={#AppVersion}
OutputBaseFilename=GoTweaksSetup_{#AppVersion}
SetupIconFile=..\XboxGamingBarHelper\Resources\GoTweaksTray.ico
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
PrivilegesRequired=admin
; AMD handhelds only; the helper has no ARM or 32-bit build.
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
; Same minimum as the widget. Windows includes .NET Framework 4.8 from this version on.
MinVersion=10.0.18362
DefaultDirName={autopf}\GoTweaks
DisableDirPage=yes
DisableProgramGroupPage=yes
CloseApplications=no
SetupMutex=GoTweaksSetup
SetupLogging=yes
UninstallDisplayIcon={app}\GoTweaks.ico
; Not shown, see CurStepChanged.
UninstallDisplayName=GoTweaks

[Messages]
ReadyLabel1=GoTweaks is ready to install.
FinishedHeadingLabel=GoTweaks is installed
FinishedLabelNoIcons=Press Win+G to open Game Bar and choose GoTweaks in the widget menu.%n%nFor per-game profiles, also open the Game Bar settings, go to More settings > GoTweaks and turn on "Know which game or app is in focus".
FinishedLabel=Press Win+G to open Game Bar and choose GoTweaks in the widget menu.%n%nFor per-game profiles, also open the Game Bar settings, go to More settings > GoTweaks and turn on "Know which game or app is in focus".
ConfirmUninstall=Do you want to remove %1 completely?%n%nThis also deletes your GoTweaks profiles and settings, and closes Game Bar. Shared programs such as RTSS, PawnIO and HidHide stay installed.

[Tasks]
Name: vcredist; Description: "Microsoft Visual C++ Runtime (required, missing on this PC)"; GroupDescription: "Extra programs, downloaded with winget. By selecting one you accept its licence."; Check: NeedsVCRuntime
Name: rtss; Description: "RivaTuner Statistics Server (for the on-screen overlay and FPS limit)"; GroupDescription: "Extra programs, downloaded with winget. By selecting one you accept its licence."; Flags: unchecked; Check: not IsRtssInstalled
Name: pawnio; Description: "PawnIO driver (for fan speed, extra sensors and, on some devices, power limits)"; GroupDescription: "Extra programs, downloaded with winget. By selecting one you accept its licence."; Flags: unchecked; Check: not IsPawnIOInstalled

[Files]
; Only needed while installing.
Source: "{#PackageDir}\*.msixbundle"; Flags: dontcopy nocompression
Source: "{#PackageDir}\Dependencies\x64\*"; Flags: dontcopy nocompression
; Needed by the uninstaller.
Source: "Setup-GoTweaks.ps1"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PackageDir}\XboxGamingBarPackage_{#AppVersion}_x64.cer"; DestDir: "{app}"; DestName: "GoTweaks.cer"; Flags: ignoreversion
Source: "..\XboxGamingBarHelper\Resources\GoTweaksTray.ico"; DestDir: "{app}"; DestName: "GoTweaks.ico"; Flags: ignoreversion
; Licences
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
Source: "..\COPYING"; DestDir: "{app}"; DestName: "COPYING.txt"; Flags: ignoreversion
Source: "..\LICENSING.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\licenses\*"; DestDir: "{app}\licenses"; Flags: ignoreversion

[Run]
; Setup closed Game Bar. This link starts it again in the background, without showing it.
Filename: "ms-gamebar:"; Flags: shellexec nowait runasoriginaluser skipifsilent
; Only "launchforeground" shows Game Bar; the documented "launch" does nothing while it is closed.
Filename: "ms-gamebar://launchforeground/activate/PlayandBuildCustom.10365195AA1EC_8edemd50ez3gg_App_GamingWidget"; Description: "Open GoTweaks now"; Flags: postinstall shellexec nowait skipifsilent
; An update from inside the app closed the widget, so bring it back. There is no original user
; to run this as, and Game Bar ignores links opened with admin rights. Explorer passes it on.
Filename: "{win}\explorer.exe"; Parameters: """ms-gamebar://launchforeground/activate/PlayandBuildCustom.10365195AA1EC_8edemd50ez3gg_App_GamingWidget"""; Flags: nowait; Check: IsAppUpdate

[Dirs]
; Setup-GoTweaks.ps1 creates this folder before Setup does, so Setup wouldn't remove it.
Name: "{app}"; Flags: uninsalwaysuninstall

[UninstallDelete]
; The helper, put here by Setup-GoTweaks.ps1. The other two are left if Windows stopped it.
Type: filesandordirs; Name: "{app}\Helper"
Type: filesandordirs; Name: "{app}\Helper.new"
Type: filesandordirs; Name: "{app}\Helper.old"
; Installers downloaded by the helper, for drivers and for the update inside the app
Type: filesandordirs; Name: "{app}\Downloads"
Type: filesandordirs; Name: "{app}\Update"
; Written by the helper
Type: files; Name: "{app}\original-values.json"

[Code]
const
  RESULT_OK = 0;
  RESULT_WARNING = 2;
  UNINSTALL_MUTEX = 'GoTweaksUninstall';

var
  ProgressPage: TOutputProgressWizardPage;

function IsAppUpdate: Boolean;
begin
  Result := ExpandConstant('{param:UPDATE|0}') = '1';
end;

function NeedsVCRuntime: Boolean;
var
  Installed: Cardinal;
begin
  Result := not (RegQueryDWordValue(HKLM64, 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64', 'Installed', Installed)
    and (Installed = 1));
end;

function HasUninstallEntry(const Name: String): Boolean;
begin
  Result := RegKeyExists(HKLM64, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\' + Name)
    or RegKeyExists(HKLM32, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\' + Name);
end;

function IsRtssInstalled: Boolean;
begin
  Result := HasUninstallEntry('RTSS');
end;

function IsPawnIOInstalled: Boolean;
begin
  Result := HasUninstallEntry('PawnIO');
end;

{ Runs one action of Setup-GoTweaks.ps1. Message is the text for the user, if there is one. }
function RunAction(const ScriptDir, Action, ExtraArgs, ResultFile: String; var Message: String): Integer;
var
  Args: String;
  Text: AnsiString;
begin
  Message := '';
  DeleteFile(ResultFile);
  Args := '-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass'
    + ' -File "' + ScriptDir + '\Setup-GoTweaks.ps1" -Action ' + Action
    + ' -ResultFile "' + ResultFile + '" ' + ExtraArgs;
  if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), Args, '', SW_HIDE, ewWaitUntilTerminated, Result) then
  begin
    Message := 'Windows PowerShell could not be started: ' + SysErrorMessage(Result);
    Result := 1;
    Exit;
  end;
  if LoadStringFromFile(ResultFile, Text) then
    Message := UTF8Decode(Text);
  if (Result <> RESULT_OK) and (Message = '') then
    Message := 'Unknown error (exit code ' + IntToStr(Result) + ').';
  Log(Action + ': exit code ' + IntToStr(Result) + ' ' + Message);
end;

{ After the app was removed in Windows, the helper starts the uninstaller without a window. Let it
  finish first, or it would remove what this setup installs. }
function InitializeSetup: Boolean;
var
  I: Integer;
begin
  I := 0;
  while CheckForMutexes(UNINSTALL_MUTEX) and (I < 120) do
  begin
    Sleep(500);
    I := I + 1;
  end;
  Result := not CheckForMutexes(UNINSTALL_MUTEX);
  if not Result then
    SuppressibleMsgBox('GoTweaks is still being uninstalled. Please run this setup again in a minute.', mbError, MB_OK, IDOK);
end;

{ Windows always lists the app itself, and removing that also removes everything else (see
  Program.PackageLifecycle.cs). So the entry of this setup is hidden. Setup writes its entry
  anew each time and has done that by now. }
procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
    if not RegWriteDWordValue(HKLM64, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{C584773D-5645-497C-B536-10E0C73FFF36}_is1', 'SystemComponent', 1) then
      Log('Could not hide the uninstall entry.');
end;

procedure InitializeWizard;
begin
  ProgressPage := CreateOutputProgressPage('Installing GoTweaks', 'This can take a minute or two. Please do not open Game Bar yet.');
end;

function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo, MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: String): String;
begin
  Result := 'Setup will:' + NewLine
    + Space + '- close Game Bar and GoTweaks if they are open' + NewLine
    + Space + '- trust the GoTweaks certificate on this PC' + NewLine
    + Space + '- install the GoTweaks widget (existing profiles are kept)' + NewLine
    + Space + '- start the GoTweaks helper with admin rights at every sign-in';
  if MemoTasksInfo <> '' then
    Result := Result + NewLine + NewLine + MemoTasksInfo;
end;

procedure InstallExtra(const Task, Name, WingetId: String; Step: Integer; var Failed: String);
var
  Message: String;
begin
  if not WizardIsTaskSelected(Task) then
    Exit;
  ProgressPage.SetText('Downloading and installing ' + Name + '...', '');
  ProgressPage.SetProgress(Step, 6);
  if RunAction(ExpandConstant('{tmp}'), 'InstallExtra', '-WingetId "' + WingetId + '"', ExpandConstant('{tmp}\result.txt'), Message) <> RESULT_OK then
    Failed := Failed + #13#10 + '- ' + Name + ' (' + Message + ')';
end;

{ The app is installed here and not after the file copy, because returning a text
  from this function stops the setup cleanly and shows that text. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  TempDir, ResultFile, Message, Failed: String;
  Code: Integer;
begin
  Result := '';
  TempDir := ExpandConstant('{tmp}');
  ResultFile := TempDir + '\result.txt';
  ProgressPage.SetText('Unpacking...', '');
  ProgressPage.SetProgress(0, 6);
  ProgressPage.Show;
  try
    ExtractTemporaryFiles('*.msixbundle');
    ExtractTemporaryFiles('*.appx');
    ExtractTemporaryFile('GoTweaks.cer');
    ExtractTemporaryFile('Setup-GoTweaks.ps1');

    InstallExtra('vcredist', 'Microsoft Visual C++ Runtime', 'Microsoft.VCRedist.2015+.x64', 1, Failed);
    InstallExtra('pawnio', 'PawnIO', 'namazso.PawnIO', 2, Failed);
    InstallExtra('rtss', 'RivaTuner Statistics Server', 'Guru3D.RTSS', 3, Failed);

    ProgressPage.SetText('Installing the GoTweaks widget...', '');
    ProgressPage.SetProgress(4, 6);
    Code := RunAction(TempDir, 'InstallPackage', '-SourceDir "' + TempDir + '" -Version {#AppVersion}', ResultFile, Message);

    if (Code = RESULT_OK) or (Code = RESULT_WARNING) then
    begin
      ProgressPage.SetText('Setting up the GoTweaks helper...', '');
      ProgressPage.SetProgress(5, 6);
      Code := RunAction(TempDir, 'SetupHelper', '', ResultFile, Message);
    end;
    ProgressPage.SetProgress(6, 6);
  finally
    ProgressPage.Hide;
  end;

  if (Code <> RESULT_OK) and (Code <> RESULT_WARNING) then
  begin
    Result := Message + #13#10#13#10 + 'Details: ' + GetEnv('TEMP') + '\GoTweaks-Setup.log';
    Exit;
  end;
  if Code = RESULT_WARNING then
    SuppressibleMsgBox(Message, mbInformation, MB_OK, IDOK);
  if Failed <> '' then
    SuppressibleMsgBox('GoTweaks is installed, but these extra programs are not:' + #13#10 + Failed + #13#10#13#10
      + 'You can install them yourself later.', mbInformation, MB_OK, IDOK);
end;

function InitializeUninstall: Boolean;
begin
  CreateMutex(UNINSTALL_MUTEX);
  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Message: String;
  Code: Integer;
begin
  if CurUninstallStep <> usUninstall then
    Exit;
  Code := RunAction(ExpandConstant('{app}'), 'Uninstall', '', ExpandConstant('{%TEMP}\GoTweaks-Uninstall-result.txt'), Message);
  DeleteFile(ExpandConstant('{%TEMP}\GoTweaks-Uninstall-result.txt'));
  if Code = RESULT_WARNING then
    SuppressibleMsgBox(Message, mbInformation, MB_OK, IDOK)
  else if Code <> RESULT_OK then
  begin
    SuppressibleMsgBox('GoTweaks could not be removed completely:' + #13#10#13#10 + Message + #13#10#13#10
      + 'You can remove what is left in Settings > Apps > GoTweaks.', mbError, MB_OK, IDOK);
  end;
end;

{ A fan speed or controller state set by the helper is only fully reset by a restart.
  A silent uninstall would restart without asking, so it leaves that to the caller. }
function UninstallNeedRestart: Boolean;
begin
  Result := not UninstallSilent;
end;
