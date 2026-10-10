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

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"

[Run]
; The sign-in task starts the menu elevated without a UAC prompt; then start it right away through the same task.
Filename: "{app}\{#AppExeName}"; Parameters: "--register-task"; WorkingDir: "{app}"; StatusMsg: "{cm:RegisteringTask}"; Flags: runhidden waituntilterminated
Filename: "{sys}\schtasks.exe"; Parameters: "/run /tn ""{#TaskName}"""; Flags: runhidden waituntilterminated

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM {#AppExeName}"; Flags: runhidden waituntilterminated; RunOnceId: "StopMenu"
Filename: "{app}\{#AppExeName}"; Parameters: "--unregister-task"; WorkingDir: "{app}"; Flags: runhidden waituntilterminated; RunOnceId: "RemoveTask"

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  // Stop a running copy (installed or a development build) so its files can be replaced.
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#AppExeName}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(500);
  Result := '';
end;
