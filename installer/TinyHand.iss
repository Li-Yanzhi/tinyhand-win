#ifndef AppVersion
  #error AppVersion must be supplied by Build-Installer.ps1
#endif

[Setup]
AppId={{BC72A6B8-5026-43C5-AF36-E70077D18409}
AppName=TinyHand for Windows
AppVersion={#AppVersion}
VersionInfoVersion={#AppVersion}
AppPublisher=TinyHand for Windows contributors
AppPublisherURL=https://github.com/Li-Yanzhi/tinyhand-win
DefaultDirName={localappdata}\Programs\TinyHand.Win
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\TinyHand.Win.exe
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.22000
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
OutputDir={#OutputDir}
OutputBaseFilename=TinyHand.Win-Setup-x64
CloseApplications=yes
RestartApplications=no
ChangesAssociations=yes

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "zh"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[CustomMessages]
en.Launch=Launch TinyHand
zh.Launch=启动 TinyHand
en.RuntimeDownload=Downloading .NET 10 Desktop Runtime
zh.RuntimeDownload=正在下载 .NET 10 桌面运行时
en.RuntimeInstall=Installing .NET 10 Desktop Runtime
zh.RuntimeInstall=正在安装 .NET 10 桌面运行时
en.RuntimeLaunchError=Could not start the .NET installer (Windows error %1). Check administrator permission or install the x64 .NET 10 Desktop Runtime manually.
zh.RuntimeLaunchError=无法启动 .NET 安装程序（Windows 错误 %1）。请检查管理员权限，或手动安装 x64 .NET 10 桌面运行时。
en.RuntimeExitError=.NET Desktop Runtime setup failed (exit code %1). Install the x64 .NET 10 Desktop Runtime manually, then try again.
zh.RuntimeExitError=.NET 桌面运行时安装失败（退出代码 %1）。请手动安装 x64 .NET 10 桌面运行时，然后重试。
en.RuntimeDownloadError=Could not download or verify the .NET Desktop Runtime. Check your internet connection or install the x64 .NET 10 Desktop Runtime manually.
zh.RuntimeDownloadError=无法下载或校验 .NET 桌面运行时。请检查网络连接，或手动安装 x64 .NET 10 桌面运行时。
en.RuntimeRestart=Restart Windows to finish installing the .NET Desktop Runtime, then run TinyHand Setup again.
zh.RuntimeRestart=请重启 Windows 以完成 .NET 桌面运行时安装，再次运行 TinyHand 安装程序。
en.UpdateWaitError=Could not wait for TinyHand to exit. Close TinyHand and run the installer again.
zh.UpdateWaitError=无法等待 TinyHand 退出。请关闭 TinyHand 后重新运行安装程序。

[Files]
Source: "{#PayloadDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\TinyHand"; Filename: "{app}\TinyHand.Win.exe"; WorkingDir: "{app}"

[Run]
Filename: "{app}\TinyHand.Win.exe"; WorkingDir: "{app}"; Description: "{cm:Launch}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\TinyHand.Win.exe"; Parameters: "--background"; WorkingDir: "{app}"; Flags: nowait; Check: IsUpdate

[Code]
const
  RuntimeName = 'windowsdesktop-runtime-win-x64.exe';
  RuntimePrefix = 'Microsoft.WindowsDesktop.App 10.0.';
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  ProtocolKey = 'Software\Classes\tinyhand';

var
  DownloadPage: TDownloadWizardPage;

function OpenProcess(Access: LongWord; Inherit: Boolean; ProcessId: LongWord): THandle;
  external 'OpenProcess@kernel32.dll stdcall';
function WaitForSingleObject(Handle: THandle; Milliseconds: LongWord): LongWord;
  external 'WaitForSingleObject@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';

function IsUpdate: Boolean;
begin
  Result := ExpandConstant('{param:UPDATE|0}') = '1';
end;

procedure InitializeWizard;
begin
  DownloadPage := CreateDownloadPage(CustomMessage('RuntimeDownload'), '', nil);
end;

function HasDesktopRuntime: Boolean;
var
  Dotnet: String;
  Line: String;
  I, EndOfVersion, Code: Integer;
  Output: TExecOutput;
begin
  Result := False;
  Dotnet := ExpandConstant('{commonpf64}\dotnet\dotnet.exe');
  if not FileExists(Dotnet) then
    Exit;
  if not ExecAndCaptureOutput(Dotnet, '--list-runtimes', '', SW_HIDE, ewWaitUntilTerminated, Code, Output) then
    Exit;
  if (Code <> 0) or Output.Error then
    Exit;
  for I := 0 to GetArrayLength(Output.StdOut) - 1 do
  begin
    Line := Output.StdOut[I];
    EndOfVersion := Pos(' [', Line);
    if (Pos(RuntimePrefix, Line) = 1) and (EndOfVersion > Length(RuntimePrefix)) and
       (Pos('-', Copy(Line, 1, EndOfVersion - 1)) = 0) then
    begin
      Result := True;
      Exit;
    end;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code, ProcessId: Integer;
  ProcessHandle: THandle;
begin
  Result := '';
  if IsUpdate then
  begin
    ProcessId := StrToIntDef(ExpandConstant('{param:UPDATEPID|0}'), 0);
    if ProcessId <= 0 then
    begin
      Result := CustomMessage('UpdateWaitError');
      Exit;
    end;
    ProcessHandle := OpenProcess($00100000, False, ProcessId);
    if ProcessHandle <> 0 then
    begin
      try
        if WaitForSingleObject(ProcessHandle, 30000) <> 0 then
          Result := CustomMessage('UpdateWaitError');
      finally
        CloseHandle(ProcessHandle);
      end;
    end
    else if DLLGetLastError <> 87 then
      Result := CustomMessage('UpdateWaitError');
    if Result <> '' then
      Exit;
  end;
  if HasDesktopRuntime then
    Exit;

  DownloadPage.Clear;
  DownloadPage.Add('{#RuntimeUrl}', RuntimeName, '{#RuntimeSha256}');
  if not WizardSilent then
    DownloadPage.Show;
  try
    try
      DownloadPage.Download;
    except
      Log(GetExceptionMessage);
      Result := CustomMessage('RuntimeDownloadError');
    end;
  finally
    if not WizardSilent then
      DownloadPage.Hide;
  end;
  if Result <> '' then
    Exit;

  WizardForm.PreparingLabel.Caption := CustomMessage('RuntimeInstall');
  if not ShellExec('runas', ExpandConstant('{tmp}\' + RuntimeName), '/install /quiet /norestart',
                   '', SW_SHOWNORMAL, ewWaitUntilTerminated, Code) then
    Result := FmtMessage(CustomMessage('RuntimeLaunchError'), [IntToStr(Code)])
  else if (Code = 3010) or (Code = 1641) then
  begin
    NeedsRestart := True;
    Result := CustomMessage('RuntimeRestart');
  end
  else if (Code <> 0) or not HasDesktopRuntime then
    Result := FmtMessage(CustomMessage('RuntimeExitError'), [IntToStr(Code)]);
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  Command, Owner, Exe: String;
begin
  if Step <> usPostUninstall then
    Exit;
  Exe := '"' + ExpandConstant('{app}\TinyHand.Win.exe') + '"';
  if RegQueryStringValue(HKCU, RunKey, 'TinyHand.Win', Command) and
     (CompareText(Command, Exe + ' --background') = 0) then
    RegDeleteValue(HKCU, RunKey, 'TinyHand.Win');
  if RegQueryStringValue(HKCU, ProtocolKey, 'TinyHand.Win.Owner', Owner) and (Owner = 'TinyHand.Win') and
     RegQueryStringValue(HKCU, ProtocolKey + '\shell\open\command', '', Command) and
     (CompareText(Command, Exe + ' "%1"') = 0) then
    RegDeleteKeyIncludingSubkeys(HKCU, ProtocolKey);
end;
