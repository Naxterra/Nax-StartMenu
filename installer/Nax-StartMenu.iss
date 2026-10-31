#ifndef AppVersion
  #error AppVersion must be defined by the build script
#endif
#ifndef NumericVersion
  #error NumericVersion must be defined by the build script
#endif
#ifndef SourceDir
  #error SourceDir must be defined by the build script
#endif
#ifndef OutputDir
  #error OutputDir must be defined by the build script
#endif
#ifndef InstallerBaseName
  #error InstallerBaseName must be defined by the build script
#endif
#ifndef IconPath
  #error IconPath must be defined by the build script
#endif

#define AppName "Nax-StartMenu"
#define AppPublisher "Naxterra"
#define AppExeName "Nax-StartMenu.exe"
; The native start program: the task and Setup's helper steps run the menu through it with a clean environment.
#define LauncherExeName "Nax-StartMenu-Launcher.exe"
#define TaskName "Nax-StartMenu"
#define AppUrl "https://github.com/Naxterra/Nax-StartMenu"

[Setup]
AppId={{2BB92669-19C0-4155-B1C8-87358CF3FE2C}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
VersionInfoVersion={#NumericVersion}
VersionInfoProductVersion={#NumericVersion}
VersionInfoCompany={#AppPublisher}
VersionInfoDescription={#AppName} Setup
; Program Files on purpose: the sign-in task runs this exe with administrator rights, so normal processes must not be
; able to replace it.
DefaultDirName={autopf}\{#AppName}
; No folder choice: anywhere else, normal users could replace the exe that the task runs as administrator. PrepareToInstall
; also refuses a folder given with /DIR.
DisableDirPage=yes
UsePreviousAppDir=no
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
OutputDir={#OutputDir}
OutputBaseFilename={#InstallerBaseName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern dynamic
SetupLogging=yes
SetupIconFile={#IconPath}
; The running menu is stopped in PrepareToInstall; Restart Manager would only hide its window.
CloseApplications=no
UninstallDisplayIcon={app}\{#AppExeName}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"

[CustomMessages]
english.RegisteringTask=Setting up the start at sign-in...
german.RegisteringTask=Start bei der Anmeldung wird eingerichtet...
english.TaskSetupFailed=The elevated startup task could not be configured. Setup returned error code %1. Run Setup again to repair the installation.
german.TaskSetupFailed=Die Aufgabe für den Start mit Administratorrechten konnte nicht eingerichtet werden. Setup hat den Fehlercode %1 zurückgegeben. Führen Sie Setup erneut aus, um die Installation zu reparieren.
english.DeleteUserData=Also delete the saved Start menu layouts and logs of all users on this PC?%n%nChoose No to keep them for a later installation.
german.DeleteUserData=Auch die gespeicherten Startmenü-Anordnungen und Protokolle aller Benutzer dieses PCs löschen?%n%nWählen Sie Nein, um sie für eine spätere Installation zu behalten.
english.NotProgramFiles=Nax-StartMenu can only be installed in %1, because the sign-in task starts it with administrator rights.
german.NotProgramFiles=Nax-StartMenu kann nur in %1 installiert werden, weil die Aufgabe bei der Anmeldung es mit Administratorrechten startet.
english.WrongAccount=Setup runs under a different account than the one signed in at this PC. Sign in with the account that will use the Start menu and run Setup there.
german.WrongAccount=Setup läuft unter einem anderen Konto als dem an diesem PC angemeldeten. Melden Sie sich mit dem Konto an, das das Startmenü verwenden soll, und führen Sie Setup dort aus.
english.DataKept=Not all saved Start menu data could be removed safely. Folders that another user can change, or all folders if the app could not start, were left in place. Check these folders and delete what is left yourself:%n%n%1%n%2%n%3
german.DataKept=Nicht alle gespeicherten Startmenü-Daten konnten sicher entfernt werden. Ordner, die ein anderer Benutzer ändern kann, oder alle Ordner, falls die App nicht starten konnte, wurden belassen. Prüfen Sie diese Ordner und löschen Sie die Reste selbst:%n%n%1%n%2%n%3

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Parameters: "--show"; WorkingDir: "{app}"

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM {#LauncherExeName} /IM {#AppExeName}"; Flags: runhidden waituntilterminated; RunOnceId: "StopMenu"
; Removed with schtasks directly, so uninstalling works even when the app itself can no longer start (for example
; without a .NET runtime).
Filename: "{sys}\schtasks.exe"; Parameters: "/delete /tn ""{#TaskName}"" /f"; Flags: runhidden waituntilterminated; RunOnceId: "RemoveTask"

[Code]
var
  TaskSetupFailed: Boolean;
  InstallCompleted: Boolean;
  AppCouldNotRun: Boolean;

// The program folder must be exactly Program Files\Nax-StartMenu: Program Files itself or another folder in it would make
// the owner change below (icacls /T) reach Windows' own files, and UserData would land outside the program's folder.
function IsExpectedAppDir(Path: String): Boolean;
begin
  Result := CompareText(RemoveBackslashUnlessRoot(ExpandFileName(Path)), ExpandConstant('{commonpf}\{#AppName}')) = 0;
end;

procedure StopMenu;
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#LauncherExeName} /IM {#AppExeName}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

// A failure after the files are copied is logged and, unless Setup runs silently, shown in a message box. The exit code
// says it as well (9; the code 1 means "setup failed to initialize" in Inno Setup). An exception would show a dialog
// even in a silent run without /SUPPRESSMSGBOXES and block an unattended installation.
procedure FailTaskSetup(Code: Integer);
var
  Text: String;
begin
  TaskSetupFailed := True;
  if Code = 7 then
    Text := CustomMessage('WrongAccount')
  else
    Text := FmtMessage(CustomMessage('TaskSetupFailed'), [IntToStr(Code)]);
  Log(Text);
  if not WizardSilent then
    MsgBox(Text, mbError, MB_OK);
end;

function GetCustomSetupExitCode: Integer;
begin
  if TaskSetupFailed then Result := 9 else Result := 0;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
begin
  if CurStep = ssPostInstall then
  begin
    // The task is only set up for a program folder owned by the administrators. A Setup run with a full administrator
    // token (the built-in Administrator account, or with UAC turned off) creates it with the account itself as owner,
    // so the owner is set explicitly (S-1-5-32-544 is the Administrators group).
    Exec(ExpandConstant('{sys}\icacls.exe'), '"' + ExpandConstant('{app}') + '" /setowner *S-1-5-32-544 /T /C /Q', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    // Through the launcher, so the elevated helper step also starts without the user's runtime settings.
    if not Exec(ExpandConstant('{app}\{#LauncherExeName}'), '--register-task', ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, ResultCode) then
      ResultCode := -1;
    if ResultCode <> 0 then
    begin
      FailTaskSetup(ResultCode);
      Exit;
    end;
    if not Exec(ExpandConstant('{sys}\schtasks.exe'), '/run /tn "{#TaskName}"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
      ResultCode := -1;
    if ResultCode <> 0 then
      FailTaskSetup(ResultCode);
  end;
  // Only a run whose task setup worked counts as complete. Otherwise the menu that PrepareToInstall stopped is started
  // again through the existing task, so the user is not left without one until the next sign-in.
  if CurStep = ssDone then
    InstallCompleted := not TaskSetupFailed;
end;

// An update that fails, is cancelled or could not set up the task after PrepareToInstall stopped the menu would leave
// the user without one, so the existing task is started again.
procedure DeinitializeSetup;
var
  ResultCode: Integer;
begin
  if not InstallCompleted then
    Exec(ExpandConstant('{sys}\schtasks.exe'), '/run /tn "{#TaskName}"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

// The elevated menu keeps layouts and logs in an Administrators-only folder that users cannot remove themselves, so
// uninstall offers to delete it, and a silent uninstall keeps it. The fallback folder inside the program folder is
// removed in every case. The app removes the folders itself, before its files are deleted, because it enters only
// folders that no normal user can change: DelTree would also walk a folder that another user owns and could follow a
// link planted there. When the app could not run at all (it returns 1 only when it deliberately left a folder), the
// fallback folder is still removed after the files, so the program folder does not stay behind; that is safe only inside
// Program Files, where nobody but administrators can create or change anything. When folders remain, the user is told
// which (a silent uninstall cannot ask, so it only keeps them). The user's own %LOCALAPPDATA% copy is not touched.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Parameters: String;
  ResultCode: Integer;
  Removed: Boolean;
begin
  if (CurUninstallStep = usPostUninstall) and AppCouldNotRun and IsExpectedAppDir(ExpandConstant('{app}')) then
  begin
    DelTree(ExpandConstant('{app}\UserData'), True, True, True);
    RemoveDir(ExpandConstant('{app}'));
  end;
  if CurUninstallStep = usUninstall then
  begin
    Parameters := '--remove-data --keep-layouts';
    if not UninstallSilent then
      if MsgBox(CustomMessage('DeleteUserData'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        Parameters := '--remove-data';
    // Stop the running menu first, so it cannot write into a folder while that is removed.
    StopMenu;
    if not Exec(ExpandConstant('{app}\{#LauncherExeName}'), Parameters, ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, ResultCode) then
      ResultCode := -1;
    Removed := ResultCode = 0;
    AppCouldNotRun := (ResultCode <> 0) and (ResultCode <> 1);
    if not Removed and not UninstallSilent then
      MsgBox(FmtMessage(CustomMessage('DataKept'), [ExpandConstant('{app}\UserData'), ExpandConstant('{commonappdata}\NaxStartMenu'), ExpandConstant('{commonappdata}\NaxStartMenu.untrusted-*')]), mbInformation, MB_OK);
    // An old build started the menu through the Run key. The app removes that value, but only for an account where it
    // ran, so the uninstaller removes it for the uninstalling account as well.
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', '{#AppName}');
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if not IsExpectedAppDir(ExpandConstant('{app}')) then
  begin
    Result := FmtMessage(CustomMessage('NotProgramFiles'), [ExpandConstant('{commonpf}\{#AppName}')]);
    Exit;
  end;
  // Stop a running copy (installed or a development build) so its files can be replaced.
  StopMenu;
  Sleep(500);
end;
