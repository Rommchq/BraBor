[Setup]
AppId=BraBor.Desktop
AppName=BraBor
AppVersion=2.5.0
AppPublisher=BraBor
VersionInfoVersion=2.5.0.0
VersionInfoCompany=BraBor
VersionInfoDescription=BraBor
DefaultDirName={autopf}\BraBor
DisableDirPage=yes
UsePreviousAppDir=no
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
PrivilegesRequired=admin
MinVersion=10.0.22621
SetupIconFile=..\src\BraBor.ico
UninstallDisplayIcon={app}\BraBor.exe
OutputBaseFilename=BraBor-Setup
OutputDir=..\out
WizardStyle=modern
Compression=lzma2/ultra64
SolidCompression=yes
CloseApplications=no
RestartApplications=no
ChangesAssociations=no
SetupLogging=no
[Languages]
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"
[Tasks]
Name: "desktopicon"; Description: "Создать ярлык на рабочем столе"; Flags: unchecked
Name: "memory"; Description: "Управлять подсветкой DDR5 через PawnIO"; Flags: unchecked; Check: PawnInstalled
[Files]
Source: "{#Stage}\*"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\licenses\*"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "gamestate_integration_brabor.cfg"; DestDir: "{app}"; Flags: ignoreversion
[Icons]
Name: "{commonprograms}\BraBor"; Filename: "{app}\BraBor.exe"
Name: "{commondesktop}\BraBor"; Filename: "{app}\BraBor.exe"; Tasks: desktopicon
[Run]
Filename: "{app}\BraBor.exe"; Description: "Открыть BraBor"; Flags: nowait postinstall skipifsilent runasoriginaluser
[Code]
const
  TaskName = 'BraBor - DDR5';
  TaskDescription = 'BraBor DDR5 lighting';
function PawnInstalled: Boolean;
begin
  Result := FileExists(ExpandConstant('{commonpf64}\PawnIO\PawnIOLib.dll'));
end;
function HasDesktop: Boolean;
var Versions: TArrayOfString; I: Integer;
begin
  Result := False;
  if RegGetValueNames(HKLM32,'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App',Versions) then
    for I := 0 to GetArrayLength(Versions)-1 do
      if (Pos('10.0.',Versions[I])=1) and (Pos('-',Versions[I])=0) then begin
        Result := True; exit;
      end;
end;
function InitializeSetup: Boolean;
var Code: Integer;
begin
  Result := HasDesktop;
  if not Result then
    if SuppressibleMsgBox('Для BraBor нужна среда .NET Desktop Runtime 10 (x64). Открыть страницу Microsoft? После установки запустите этот файл ещё раз.',mbConfirmation,MB_YESNO,IDNO)=IDYES then
      ShellExecAsOriginalUser('open','https://dotnet.microsoft.com/download/dotnet/10.0','','',SW_SHOWNORMAL,ewNoWait,Code);
end;
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if CompareText(ExpandConstant('{app}'),ExpandConstant('{commonpf64}\BraBor'))<>0 then
    Result := 'Установите BraBor в Program Files.';
  if CheckForMutexes('BraBor.Desktop.Running') then
    Result := 'Закройте BraBor через меню значка рядом с часами.';
end;
procedure ConfigureMemory(Enable: Boolean);
var Cmd, Exe: String; Code: Integer;
begin
  Exe := ExpandConstant('{commonpf64}\BraBor\BraBor.exe');
  if Enable then Cmd := '--enable-memory' else Cmd := '--disable-memory';
  if not FileExists(Exe) then exit;
  if not Exec(Exe,Cmd,ExpandConstant('{commonpf64}\BraBor'),SW_HIDE,ewWaitUntilTerminated,Code) or (Code<>0) then begin
    Log('Memory task error '+IntToStr(Code));
    SuppressibleMsgBox('Не удалось настроить задачу DDR5. Код '+IntToStr(Code),mbError,MB_OK,IDOK);
  end;
end;
procedure CurStepChanged(Step: TSetupStep);
begin
  if Step=ssPostInstall then
    ConfigureMemory(PawnInstalled and WizardIsTaskSelected('memory'));
end;
procedure CurUninstallStepChanged(Step: TUninstallStep);
var Cmd: String;
begin
  if Step=usUninstall then begin
    ConfigureMemory(False);
    if RegQueryStringValue(HKCU,'Software\Microsoft\Windows\CurrentVersion\Run','BraBor',Cmd) and
      (CompareText(Cmd,ExpandConstant('"{app}\BraBor.exe" --tray'))=0) then
      RegDeleteValue(HKCU,'Software\Microsoft\Windows\CurrentVersion\Run','BraBor');
  end;
end;


