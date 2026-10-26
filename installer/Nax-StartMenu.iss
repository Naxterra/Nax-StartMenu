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
english.DataKept=Not all saved Start menu data could be removed safely. Folders that another user can change, or all folders if the app could not start, were left in place. Check these folders and delete what is left yourself:%n%n%1%n%2
german.DataKept=Nicht alle gespeicherten Startmenü-Daten konnten sicher entfernt werden. Ordner, die ein anderer Benutzer ändern kann, oder alle Ordner, falls die App nicht starten konnte, wurden belassen. Prüfen Sie diese Ordner und löschen Sie die Reste selbst:%n%n%1%n%2

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Parameters: "--show"; WorkingDir: "{app}"

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM {#AppExeName}"; Flags: runhidden waituntilterminated; RunOnceId: "StopMenu"
; Removed with schtasks directly, so uninstalling works even when the app itself can no longer start (for example
; without a .NET runtime).
Filename: "{sys}\schtasks.exe"; Parameters: "/delete /tn ""{#TaskName}"" /f"; Flags: runhidden waituntilterminated; RunOnceId: "RemoveTask"

[Code]
procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
begin
  if CurStep = ssPostInstall then begin
    if not Exec(ExpandConstant('{app}\{#AppExeName}'), '--register-task', ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, ResultCode) then
      RaiseException(FmtMessage(CustomMessage('TaskSetupFailed'), [IntToStr(ResultCode)]));
    if ResultCode <> 0 then
      RaiseException(FmtMessage(CustomMessage('TaskSetupFailed'), [IntToStr(ResultCode)]));
    if not Exec(ExpandConstant('{sys}\schtasks.exe'), '/run /tn "{#TaskName}"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
      RaiseException(FmtMessage(CustomMessage('TaskSetupFailed'), [IntToStr(ResultCode)]));
    if ResultCode <> 0 then
      RaiseException(FmtMessage(CustomMessage('TaskSetupFailed'), [IntToStr(ResultCode)]));
  end;
end;

// The elevated menu keeps layouts and logs in an Administrators-only folder that users cannot remove themselves, so
// uninstall offers to delete it, and a silent uninstall keeps it. The fallback folder inside the program folder is
// removed in every case. The app removes the folders itself, before its files are deleted, because it enters only
// folders that no normal user can change: DelTree would also walk a folder that another user owns and could follow a
// link planted there. When the app cannot start or has to leave a folder in place, the user is told which folders
// remain (a silent uninstall cannot ask, so it only keeps them). The user's own %LOCALAPPDATA% copy is not touched.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Parameters: String;
  ResultCode: Integer;
  Removed: Boolean;
begin
  if CurUninstallStep = usUninstall then
  begin
    Parameters := '--remove-data --keep-layouts';
    if not UninstallSilent then
      if MsgBox(CustomMessage('DeleteUserData'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        Parameters := '--remove-data';
    // Stop the running menu first, so it cannot write into a folder while that is removed.
    Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#AppExeName}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Removed := Exec(ExpandConstant('{app}\{#AppExeName}'), Parameters, ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0);
    if not Removed and not UninstallSilent then
      MsgBox(FmtMessage(CustomMessage('DataKept'), [ExpandConstant('{app}\UserData'), ExpandConstant('{commonappdata}\NaxStartMenu')]), mbInformation, MB_OK);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  // Stop a running copy (installed or a development build) so its files can be replaced.
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#AppExeName}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(500);
  Result := '';
end;
