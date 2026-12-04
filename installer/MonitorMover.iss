#ifndef AppVersion
#define AppVersion "1.2.0"
#endif

[Setup]
AppId={{F2C83907-88D1-4A59-BF26-6EBDB61C2C5E}
AppName=Monitor Mover
AppVersion={#AppVersion}
AppPublisher=alexlvcom
AppPublisherURL=https://github.com/alexlvcom/MonitorMover
AppSupportURL=https://github.com/alexlvcom/MonitorMover/issues
DefaultDirName={autopf}\Monitor Mover
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
DisableProgramGroupPage=yes
OutputDir=..\dist
OutputBaseFilename=MonitorMover-Setup
SetupIconFile=..\MonitorMover.ico
UninstallDisplayIcon={app}\MonitorMover.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
WizardImageFile=images\wizard-164x314.bmp,images\wizard-192x386.bmp,images\wizard-246x459.bmp,images\wizard-273x556.bmp,images\wizard-328x604.bmp,images\wizard-355x700.bmp,images\wizard-410x797.bmp
WizardSmallImageFile=images\wizard-small-55x55.bmp,images\wizard-small-64x68.bmp,images\wizard-small-83x80.bmp,images\wizard-small-92x97.bmp,images\wizard-small-110x106.bmp,images\wizard-small-119x123.bmp,images\wizard-small-138x140.bmp
CloseApplications=yes
RestartApplications=no

[Tasks]
Name: desktopicon; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked
Name: startup; Description: "Start with Windows"; Flags: unchecked

[Files]
Source: "..\publish\installer\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs

[InstallDelete]
Type: files; Name: "{autoprograms}\MonitorMover.lnk"
Type: files; Name: "{autodesktop}\MonitorMover.lnk"
Type: files; Name: "{autostartup}\MonitorMover.lnk"
Type: files; Name: "{userprograms}\MonitorMover.lnk"
Type: files; Name: "{userdesktop}\MonitorMover.lnk"
Type: files; Name: "{userstartup}\MonitorMover.lnk"
Type: files; Name: "{commonprograms}\MonitorMover.lnk"
Type: files; Name: "{commondesktop}\MonitorMover.lnk"
Type: files; Name: "{commonstartup}\MonitorMover.lnk"

[Icons]
Name: "{autoprograms}\Monitor Mover"; Filename: "{app}\MonitorMover.exe"
Name: "{autodesktop}\Monitor Mover"; Filename: "{app}\MonitorMover.exe"; Tasks: desktopicon
Name: "{autostartup}\Monitor Mover"; Filename: "{app}\MonitorMover.exe"; Tasks: startup

[Run]
Filename: "{app}\MonitorMover.exe"; Flags: nowait shellexec; Check: RestartAfterUpgrade
Filename: "{app}\MonitorMover.exe"; Description: "Start Monitor Mover"; Flags: nowait postinstall skipifsilent shellexec; Check: OfferFirstLaunch

[Code]
var
  WasRunning: Boolean;
  AutostartWasOn: Boolean;
  TasksPageShown: Boolean;

function StartupShortcutExists: Boolean;
begin
  Result := FileExists(ExpandConstant('{userstartup}\Monitor Mover.lnk'))
    or FileExists(ExpandConstant('{commonstartup}\Monitor Mover.lnk'));
end;

procedure InitializeWizard;
begin
  AutostartWasOn := StartupShortcutExists;
end;

function TasksOnCommandLine: Boolean; forward;

{ The startup task mirrors whether the shortcut exists now, not the selection remembered from
  the last install: a shortcut the user removed must stay removed after an upgrade. Silent
  setup passes through this page too; an explicit /TASKS or /MERGETASKS wins. }
procedure CurPageChanged(CurPageID: Integer);
begin
  if (CurPageID = wpSelectTasks) and not TasksPageShown then
  begin
    TasksPageShown := True;
    if TasksOnCommandLine then
      Exit;
    if AutostartWasOn then
      WizardSelectTasks('startup')
    else
      WizardSelectTasks('!startup');
  end;
end;

function TasksOnCommandLine: Boolean;
var
  I: Integer;
  Param: String;
begin
  Result := False;
  for I := 1 to ParamCount do
  begin
    Param := Uppercase(ParamStr(I));
    if (Pos('/TASKS=', Param) = 1) or (Pos('/MERGETASKS=', Param) = 1) then
    begin
      Result := True;
      Exit;
    end;
  end;
end;

{ [Icons] only creates the shortcut; an unselected startup task has to remove it here. }
procedure CurStepChanged(CurStep: TSetupStep);
var
  Wanted: Boolean;
begin
  if CurStep <> ssPostInstall then
    Exit;

  if TasksPageShown or TasksOnCommandLine then
    Wanted := WizardIsTaskSelected('startup')
  else
    Wanted := AutostartWasOn;

  Log(Format('Autostart was on: %d; tasks page shown: %d; wanted: %d.', [Ord(AutostartWasOn), Ord(TasksPageShown), Ord(Wanted)]));
  if not Wanted then
  begin
    DeleteFile(ExpandConstant('{userstartup}\Monitor Mover.lnk'));
    DeleteFile(ExpandConstant('{commonstartup}\Monitor Mover.lnk'));
  end;
end;

function RestartAfterUpgrade: Boolean;
begin
  Result := WasRunning;
end;

function OfferFirstLaunch: Boolean;
begin
  Result := not WasRunning;
end;

function StopApplication: Boolean;
var
  AppWindow: HWND;
  Attempt: Integer;
begin
  Result := not CheckForMutexes('MonitorMover.Singleton');
  if Result then
    Exit;

  Log('Requesting application shutdown.');
  AppWindow := FindWindowByWindowName('MonitorMoverListener');
  if AppWindow <> 0 then
    PostMessage(AppWindow, $0010, 0, 0); { WM_CLOSE: clean exit }

  for Attempt := 1 to 100 do
  begin
    if not CheckForMutexes('MonitorMover.Singleton') then
    begin
      Result := True;
      Exit;
    end;
    Sleep(100);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  WasRunning := CheckForMutexes('MonitorMover.Singleton');
  if WasRunning and not StopApplication then
    Result := 'Monitor Mover is running. Please close it before running setup.';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usAppMutexCheck then
  begin
    if not StopApplication then
      RaiseException('Monitor Mover is running. Please close it before uninstalling.');
  end;
end;
