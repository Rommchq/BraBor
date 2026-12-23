[Setup]
AppId=Brenido.Desktop
AppName=Brenido
AppVersion=5.0.0
AppPublisher=Brenido
VersionInfoVersion=5.0.0.0
VersionInfoCompany=Brenido
VersionInfoDescription=Brenido
DefaultDirName={autopf}\Brenido
DisableDirPage=yes
UsePreviousAppDir=no
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
PrivilegesRequired=admin
MinVersion=10.0.22621
SetupIconFile=..\src\Brenido.ico
UninstallDisplayIcon={app}\Brenido.exe
#ifdef DesktopRuntime
OutputBaseFilename=Brenido-Offline
#else
OutputBaseFilename=Brenido-Setup
#endif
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
#ifdef DesktopRuntime
Source: "{#DesktopRuntime}"; DestDir: "{tmp}"; DestName: "desktop.exe"; Flags: dontcopy
#endif
Source: "{#Stage}\*"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\licenses\*"; DestDir: "{app}\licenses"; Flags: ignoreversion
[InstallDelete]
Type: files; Name: "{app}\SharpGen.Runtime.COM.dll"
Type: files; Name: "{app}\SharpGen.Runtime.dll"
Type: files; Name: "{app}\Vortice.DirectX.dll"
Type: files; Name: "{app}\Vortice.Mathematics.dll"
Type: files; Name: "{app}\gamestate_integration_brenido.cfg"
Type: files; Name: "{app}\Vortice.Direct3D11.dll"
Type: files; Name: "{app}\Vortice.DXGI.dll"
[Icons]
Name: "{commonprograms}\Brenido"; Filename: "{app}\Brenido.exe"
Name: "{commondesktop}\Brenido"; Filename: "{app}\Brenido.exe"; Tasks: desktopicon
[Run]
Filename: "{app}\Brenido.exe"; Description: "Открыть Brenido"; Flags: nowait postinstall skipifsilent runasoriginaluser
[Code]
const
  TaskName = 'Brenido - DDR5';
  TaskDescription = 'Brenido DDR5 lighting';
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
const
  RuntimeURL = 'https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/10.0.16/windowsdesktop-runtime-10.0.16-win-x64.exe';
  RuntimeHash = 'cb64d47d25e65b95d9a33acacabc8742bf432db2cc687e0642765566fc3a3fd3';
function NeedDesktop: Boolean;
var Code: Integer; Installer: String;
begin
  Result := not HasDesktop;
  if not Result then exit;
  if SuppressibleMsgBox('Для работы Brenido нужен Microsoft .NET Desktop Runtime 10 x64. Установить его сейчас?', mbConfirmation, MB_YESNO, IDNO) <> IDYES then exit;
  try
    Installer := ExpandConstant('{tmp}\desktop.exe');
#ifdef DesktopRuntime
    if not FileExists(Installer) then ExtractTemporaryFile('desktop.exe');
#else
    DownloadTemporaryFile(RuntimeURL, 'desktop.exe', RuntimeHash, nil);
#endif
    if CompareText(GetSHA256OfFile(Installer), RuntimeHash) <> 0 then exit;
    if Exec(Installer, '/install /passive /norestart', '', SW_SHOW, ewWaitUntilTerminated, Code)
        and ((Code = 0) or (Code = 3010)) then Result := not HasDesktop;
  except
    Log(GetExceptionMessage);
  end;
end;
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if CompareText(ExpandConstant('{app}'),ExpandConstant('{commonpf64}\Brenido'))<>0 then
    Result := 'Установите Brenido в Program Files.';
  if CheckForMutexes('Brenido.Desktop.Running') then
    Result := 'Закройте Brenido через меню значка рядом с часами.';
  if Result = '' then
    if NeedDesktop then Result := 'Установите .NET Desktop Runtime 10 x64 с сайта Microsoft или воспользуйтесь Brenido-Offline.';
end;
procedure ConfigureMemory(Enable: Boolean);
var Cmd, Exe: String; Code: Integer;
begin
  Exe := ExpandConstant('{commonpf64}\Brenido\Brenido.exe');
  if Enable then Cmd := '--enable-memory' else Cmd := '--disable-memory';
  if not FileExists(Exe) then exit;
  if not Exec(Exe,Cmd,ExpandConstant('{commonpf64}\Brenido'),SW_HIDE,ewWaitUntilTerminated,Code) or (Code<>0) then begin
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
    if RegQueryStringValue(HKCU,'Software\Microsoft\Windows\CurrentVersion\Run','Brenido',Cmd) and
      (CompareText(Cmd,ExpandConstant('"{app}\Brenido.exe" --tray'))=0) then
      RegDeleteValue(HKCU,'Software\Microsoft\Windows\CurrentVersion\Run','Brenido');
  end;
end;


