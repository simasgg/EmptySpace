; EmptySpace - Inno Setup script for the end-user installer.
;
; One offline .exe that installs, as the user picks:
;
;   * the VST3 plugin                   -> {commoncf64}\VST3\EmptySpace.vst3, the folder every VST3
;                                          host scans (FL Studio included)
;   * the VST2 plugin                   -> {commoncf64}\VST2\EmptySpace, a folder FL Studio scans by
;                                          default
;   * the licences and the uninstaller  -> {commonpf64}\EmptySpace
;
; The VST3 is ticked; the VST2 only where there is one already, because projects saved with
; EmptySpace 1.1 use it, and the two formats are separate plugins to a host (projects do not migrate
; between them). Nobody else needs it, and FL Studio notes each of the helper DLLs in its folder as a
; plugin that failed. What is there and not ticked is removed, after a question.
;
; The same AppId as 1.1 makes this an in-place upgrade. 1.1 let the user choose the folder and kept its
; uninstaller in it: in the VST2 folder above it is deleted (the new one lives in {app}), and a copy
; anywhere else is removed by that uninstaller, or a host would find two.
;
; Setup silently installs what is missing of the two prerequisites (both embedded, so no internet is
; needed at install time):
;
;   * .NET 10 Desktop Runtime (x64) - both plugins are framework-dependent. A self-contained or
;     app-local runtime is NOT an option: VST.NET's ijwhost calls hostfxr_initialize_for_runtime_config,
;     which rejects self-contained configs (0x80008093), and both it and NPlug's VST3 proxy find
;     hostfxr through the machine-wide install registered under
;     HKLM\SOFTWARE\dotnet\Setup\InstalledVersions\x64. Verified empirically, 2026-08-25.
;   * Visual C++ v14 Redistributable (x64) - only for the VST2 plugin: VST.NET's native bridge imports
;     VCRUNTIME140.dll and is linked with a recent toolset, so the installed runtime must be at least
;     the bundled redistributable's version (which the compiler reads from the file). NPlug's VST3
;     proxy is statically linked and needs nothing.
;
; Build it with build-release.ps1 in the repository root, which passes the defines below
; (IncludeVst2 unless -NoVst2: then setup knows only the VST3 and leaves an installed VST2 alone).
; Two more exist for testing: Sandbox=<folder> installs everything under that folder without elevation
; and with an AppId of its own, so it never meets a real installation, and leaves Microsoft's installers
; out; ForcePrerequisites runs them even when present - stand-ins for them, in RedistDir
; (tools\Test-Installer.ps1 does that).

#define AppName       "EmptySpace"
#define AppPublisher  "EmptySpace"
#define AppUrl        "https://github.com/simasgg/EmptySpace"

#ifndef AppVersion
  ; A run without build-release.ps1 reads <Version> where that does, too.
  #define PropsFile FileOpen(AddBackslash(SourcePath) + "..\Directory.Build.props")
  #define PropsLine ""
  #sub ReadPropsLine
    #expr PropsLine = FileRead(PropsFile)
  #endsub
  #for {0; Pos("<Version>", PropsLine) == 0 && !FileEof(PropsFile); 0} ReadPropsLine
  #expr FileClose(PropsFile)
  #define AppVersion Copy(PropsLine, Pos(">", PropsLine) + 1, Pos("</", PropsLine) - Pos(">", PropsLine) - 1)
#endif
#ifndef Vst3Bundle
  #define Vst3Bundle  "..\EmptySpace.Vst3\bin\x64\Release\net10.0-windows\deploy\EmptySpace.vst3"
#endif
#ifndef Vst2Dir
  #define Vst2Dir     "..\EmptySpace.Vst2\bin\x64\Release\net10.0-windows\deploy"
#endif
#ifndef LicensesDir
  #define LicensesDir "licenses"
#endif
#ifndef RedistDir
  #define RedistDir   "redist"
#endif
#ifndef OutputDir
  #define OutputDir   "..\dist\" + AppVersion
#endif

#define DotNetExe     "windowsdesktop-runtime-win-x64.exe"
#define VcRedistExe   "VC_redist.x64.exe"

#ifdef IncludeVst2
  #if Pos(":", RedistDir) == 0
    #define VcRedistPath AddBackslash(SourcePath) + RedistDir + "\" + VcRedistExe
  #else
    #define VcRedistPath AddBackslash(RedistDir) + VcRedistExe
  #endif
  #define VcRedistVersion GetVersionNumbersString(VcRedistPath)
  #if VcRedistVersion == ""
    #error The bundled Visual C++ redistributable has no version number: check RedistDir.
  #endif
#endif

#ifdef Sandbox
  #define AppGuid     "{2EC8EF9F-C4CE-4A94-B8FD-8A98217AF018}"
  #define ProgramRoot Sandbox + "\Program Files"
  #define CommonRoot  Sandbox + "\Common Files"
#else
  #define AppGuid     "{8F3C4E21-9B7A-4D5E-A6C2-7E1F0B93D4A8}"
  #define ProgramRoot "{commonpf64}"
  #define CommonRoot  "{commoncf64}"
#endif
#define Vst3Folder    CommonRoot + "\VST3\" + AppName + ".vst3"
#define Vst2Folder    CommonRoot + "\VST2\" + AppName

#ifdef IncludeVst2
  #define Formats     "VST3 and VST2 plugin"
  #define Hosts       "VST3 or VST2"
  #define Runtimes    "the Microsoft .NET 10 Desktop Runtime, and for the VST2 plugin the Visual C++ runtime"
  #define IfVst3      "; Components: vst3"
#else
  #define Formats     "VST3 plugin"
  #define Hosts       "VST3"
  #define Runtimes    "the Microsoft .NET 10 Desktop Runtime"
  #define IfVst3      ""
#endif

[Setup]
AppId={{#AppGuid}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}
AppUpdatesURL={#AppUrl}/releases
AppCopyright=Copyright (C) 2026 {#AppPublisher}
VersionInfoVersion={#AppVersion}
VersionInfoDescription={#AppName} reverb - {#Formats} installer

; {app} only holds the licences and the uninstaller; the plugins go to the fixed folders hosts scan.
; Not the previous folder: 1.1 used the VST2 folder itself as {app}.
DefaultDirName={#ProgramRoot}\{#AppName}
UsePreviousAppDir=no
; The page that asks to close the host and names Microsoft's runtimes; Inno Setup leaves it out by default.
DisableWelcomePage=no
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=no
AllowNoIcons=yes

; Program Files, Common Files and the prerequisite installers all need elevation.
#ifdef Sandbox
PrivilegesRequired=lowest
CreateUninstallRegKey=no
#else
PrivilegesRequired=admin
#endif
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Version 1607, the oldest Windows 10 in Microsoft's list for .NET 10.
MinVersion=10.0.14393

; Setup does not close a DAW, which may hold an unsaved project, and goes on over one that stays open: half
; the files would be new and half old. [Code] asks for it to be closed (WaitUntilClosed).
CloseApplications=no

OutputDir={#OutputDir}
OutputBaseFilename={#AppName}-{#AppVersion}-Setup
; The bundled redistributables are already compressed; leaving them raw keeps compile fast.
Compression=lzma2/max
SolidCompression=no
WizardStyle=modern
UninstallDisplayName={#AppName} {#AppVersion}
SetupLogging=yes
#ifdef SignTool
SignTool={#SignTool}
SignedUninstaller=yes
#endif

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Messages]
#define Finished "EmptySpace has been installed.%n%nTo use it in FL Studio:%n%n     1.  Open FL Studio.%n     2.  Go to  Options  >  Manage plugins.%n     3.  Click  ""Find installed plugins""  and wait for the scan to finish.%n     4.  EmptySpace now appears under  Effects  - drag it onto a mixer track."
WelcomeLabel2=This will install [name/ver] on your computer.%n%nEmptySpace is a reverb effect for FL Studio and any other 64-bit {#Hosts} host. Anything else it needs ({#Runtimes}) is installed automatically - you do not need to download anything else.%n%nPlease close FL Studio before continuing.
FinishedLabel={#Finished}
FinishedLabelNoIcons={#Finished}
; What Inno Setup writes under a message of PrepareToInstall; its own says that setup cannot go on.
CannotContinue=Click Back to try again, or Cancel to exit.

#ifdef IncludeVst2
; The first type is what an installation starts with, unless there was one before.
[Types]
Name: "update"; Description: "VST3 and VST2 (recommended: the VST2 is on this computer)"; Check: HasVst2
Name: "vst3"; Description: "VST3 (recommended)"; Check: not HasVst2
Name: "vst3only"; Description: "VST3"; Check: HasVst2
Name: "both"; Description: "VST3 and VST2"; Check: not HasVst2
Name: "custom"; Description: "Custom"; Flags: iscustom

[Components]
Name: "vst3"; Description: "VST3 plugin - FL Studio and any VST3 host"; Types: update vst3 vst3only both custom
Name: "vst2"; Description: "VST2 plugin - projects made with EmptySpace 1.1, hosts without VST3"; Types: update both
#endif

; What lies in the plugins' folders goes first, whether it is replaced or was not ticked: a file this version does
; not have any more, 1.1's uninstaller, the licences of a portable copy. In the VST2 folder only what is
; called like a part of EmptySpace; the bundle is one plugin and goes whole.
[InstallDelete]
Type: filesandordirs; Name: "{#Vst3Folder}"
#ifdef IncludeVst2
Type: files; Name: "{#Vst2Folder}\EmptySpace.*"
Type: files; Name: "{#Vst2Folder}\Jacobi.*"
Type: files; Name: "{#Vst2Folder}\Microsoft.Extensions.*"
Type: files; Name: "{#Vst2Folder}\Ijwhost.dll"
Type: files; Name: "{#Vst2Folder}\unins000.*"
Type: filesandordirs; Name: "{#Vst2Folder}\Licenses"
Type: dirifempty; Name: "{#Vst2Folder}"
#endif

[Files]
; The VST3 bundle: NPlug's proxy (EmptySpace.vst3), the assemblies and the runtimeconfig. Keep the
; whole bundle together - the proxy loads everything next to it.
Source: "{#Vst3Bundle}\*"; DestDir: "{#Vst3Folder}"; Excludes: "*.pdb"; Flags: ignoreversion uninsremovereadonly recursesubdirs createallsubdirs{#IfVst3}

#ifdef IncludeVst2
; The VST2 deploy folder: the native bridge (EmptySpace.Plugin.dll, the file a host loads) and
; everything it boots. Same folder and file names as 1.1, so FL Studio keeps finding it.
Source: "{#Vst2Dir}\*"; DestDir: "{#Vst2Folder}"; Excludes: "*.pdb"; Flags: ignoreversion uninsremovereadonly recursesubdirs createallsubdirs; Components: vst2
#endif

Source: "{#LicensesDir}\*"; DestDir: "{app}\Licenses"; Flags: ignoreversion

; Prerequisites: embedded, extracted to {tmp} only when actually missing.
Source: "{#RedistDir}\{#DotNetExe}"; Flags: dontcopy noencryption nocompression
#ifdef IncludeVst2
Source: "{#RedistDir}\{#VcRedistExe}"; Flags: dontcopy noencryption nocompression
#endif

; Somebody may have unpacked a portable copy over the plugins since.
[UninstallDelete]
Type: filesandordirs; Name: "{#Vst3Folder}"{#IfVst3}
#ifdef IncludeVst2
Type: filesandordirs; Name: "{#Vst2Folder}\Licenses"; Components: vst2
Type: dirifempty; Name: "{#Vst2Folder}"; Components: vst2
#endif
Type: dirifempty; Name: "{app}"

[Code]
const
  { What Microsoft's installers return. }
  ERROR_SUCCESS_REBOOT_REQUIRED = 3010;
  ERROR_NEWER_VERSION_INSTALLED = 1638;
  ERROR_INSTALL_ALREADY_RUNNING = 1618;

var
  redistWantsRestart: Boolean;

{ ---- what is ticked, and what is there --------------------------------------------------- }

function Wants(const plugin: String): Boolean;
begin
#ifdef IncludeVst2
  Result := WizardIsComponentSelected(plugin);
#else
  Result := plugin = 'vst3';
#endif
end;

{ The folder that EmptySpace 1.1 was installed in, if the user had chosen another one than its
  default: its VST2 and its uninstaller are there. '' when there is none. }
function FirstFolder(): String;
begin
  Result := '';
#ifdef IncludeVst2
  #ifdef Sandbox
  Result := '{#Sandbox}\EmptySpace 1.1';
  #else
  RegQueryStringValue(HKLM64, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{#AppGuid}_is1', 'InstallLocation', Result);
  #endif
  Result := RemoveBackslash(Result);
  if (Result = '') or (CompareText(Result, ExpandConstant('{#Vst2Folder}')) = 0) or
     not FileExists(Result + '\EmptySpace.Plugin.dll') or not FileExists(Result + '\unins000.exe') then
    Result := '';
#endif
end;

{ An installer that was built without the VST2 does not look for one, and leaves it alone. }
function HasVst2(): Boolean;
begin
  Result := False;
#ifdef IncludeVst2
  Result := FileExists(ExpandConstant('{#Vst2Folder}\EmptySpace.Plugin.dll')) or (FirstFolder() <> '');
#endif
end;

function HasVst3(): Boolean;
begin
  Result := DirExists(ExpandConstant('{#Vst3Folder}'));
end;

{ The plugin that is there and was not ticked. '' when there is none. }
function Unwanted(): String;
begin
  Result := '';
  if HasVst3() and not Wants('vst3') then
    Result := 'VST3';
  if HasVst2() and not Wants('vst2') then
    Result := 'VST2';
end;

{ ---- prerequisite detection ------------------------------------------------------------ }

{ True when a released Microsoft.WindowsDesktop.App 10.x shared framework is under the given
  root. A prerelease one (10.0.0-rc.2...) does not count: hostfxr does not roll a release's
  request forward onto a prerelease runtime. Neither does a folder without the .deps.json, such as
  one that a removed runtime left behind: hostfxr passes over it. }
function HasDesktopRuntime10(installRoot: String): Boolean;
var
  frameworkDir: String;
  findRec: TFindRec;
begin
  Result := False;
  if installRoot = '' then
    exit;

  frameworkDir := AddBackslash(installRoot) + 'shared\Microsoft.WindowsDesktop.App';
  if FindFirst(frameworkDir + '\10.*', findRec) then
  begin
    try
      repeat
        if (Pos('-', findRec.Name) = 0) and FileExists(frameworkDir + '\' + findRec.Name + '\Microsoft.WindowsDesktop.App.deps.json') then
        begin
          Result := True;
          exit;
        end;
      until not FindNext(findRec);
    finally
      FindClose(findRec);
    end;
  end;
end;

{ Mirrors what hostfxr does: the install location registered in the 32-bit registry view (the
  .NET installer writes it there, under WOW6432Node), the 64-bit view as a fallback, then the
  default folder. On Windows on ARM that folder itself is the ARM64 runtime's, which nothing here
  can use; the x64 one has a subfolder of its own. }
function IsDotNetDesktop10Installed(): Boolean;
var
  installRoot, defaultRoot: String;
begin
  Result := False;
  if RegQueryStringValue(HKLM32, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64', 'InstallLocation', installRoot) then
    Result := HasDesktopRuntime10(installRoot);
  if not Result and RegQueryStringValue(HKLM64, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64', 'InstallLocation', installRoot) then
    Result := HasDesktopRuntime10(installRoot);
  if not Result then
  begin
    defaultRoot := ExpandConstant('{commonpf64}\dotnet');
    if IsArm64() then
      defaultRoot := defaultRoot + '\x64';
    Result := HasDesktopRuntime10(defaultRoot);
  end;
end;

{ The installed VC++ v14 x64 runtime's version, from the key its redistributable writes (in the
  given registry view); False when there is none. }
function InstalledVcRuntime(rootKey: Integer; var version: Int64): Boolean;
var
  installed, major, minor, build, rebuild: Cardinal;
  key: String;
begin
  Result := False;
  key := 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64';
  if not RegQueryDWordValue(rootKey, key, 'Installed', installed) then
    exit;
  if installed <> 1 then
    exit;
  if not RegQueryDWordValue(rootKey, key, 'Major', major) then
    exit;
  if not RegQueryDWordValue(rootKey, key, 'Minor', minor) then
    exit;
  if not RegQueryDWordValue(rootKey, key, 'Bld', build) then
    exit;
  if not RegQueryDWordValue(rootKey, key, 'Rbld', rebuild) then
    rebuild := 0;

  version := PackVersionComponents(major, minor, build, rebuild);
  Result := True;
end;

{ True when the installed VC++ v14 x64 runtime is at least the bundled redistributable's
  version (an older 14.x runtime, or a bare vcruntime140.dll another program dropped in System32,
  is not enough for VST.NET's bridge). }
function IsVcRedistInstalled(): Boolean;
var
  installed, bundled: Int64;
begin
  Result := False;
#ifdef IncludeVst2
  if not StrToVersion('{#VcRedistVersion}', bundled) then
    exit;

  if InstalledVcRuntime(HKLM32, installed) or InstalledVcRuntime(HKLM64, installed) then
  begin
    Log('EmptySpace: VC++ x64 runtime ' + VersionToStr(installed) + ', bundled {#VcRedistVersion}');
    Result := ComparePackedVersion(installed, bundled) >= 0;
  end;
#endif
end;

function NeedsDotNet(): Boolean;
begin
#ifdef ForcePrerequisites
  Result := True;
#else
  Result := not IsDotNetDesktop10Installed();
#endif
end;

function NeedsVcRedist(): Boolean;
begin
#ifdef ForcePrerequisites
  Result := Wants('vst2');
#else
  Result := Wants('vst2') and not IsVcRedistInstalled();
#endif
end;

{ ---- the plugins while a host has them open ---------------------------------------------- }

function YesNo(value: Boolean): String;
begin
  if value then
    Result := 'yes'
  else
    Result := 'no';
end;

{ A file of EmptySpace in that folder that a program has open, or ''. By name, because 1.1 may lie in a
  folder with other people's plugins. A host that has let go of a plugin still holds its managed files:
  .NET stays in the process. (A read-only file cannot be opened like this either, which says nothing.) }
function OpenFileIn(const folder: String): String;
var
  findRec: TFindRec;
  stream: TFileStream;
begin
  Result := '';
  if (folder <> '') and FindFirst(folder + '\EmptySpace.*', findRec) then
  begin
    try
      repeat
        if (findRec.Attributes and (FILE_ATTRIBUTE_DIRECTORY or FILE_ATTRIBUTE_READONLY)) = 0 then
        begin
          try
            stream := TFileStream.Create(folder + '\' + findRec.Name, fmOpenReadWrite or fmShareExclusive);
            stream.Free;
          except
            Result := folder + '\' + findRec.Name;
            exit;
          end;
        end;
      until not FindNext(findRec);
    finally
      FindClose(findRec);
    end;
  end;
end;

function OpenFile(): String;
begin
  Result := OpenFileIn(ExpandConstant('{#Vst3Folder}\Contents\x86_64-win'));
#ifdef IncludeVst2
  if Result = '' then
    Result := OpenFileIn(ExpandConstant('{#Vst2Folder}'));
  if Result = '' then
    Result := OpenFileIn(FirstFolder());
#endif
end;

{ A file that a host has loaded can neither be replaced nor deleted, and the rest would be: half a plugin
  stays, which takes the host along when it is loaded. A host that has just been closed gets 3 s to be gone.
  False when the user gives up, and in a silent run. }
function WaitUntilClosed(): Boolean;
var
  i: Integer;
begin
  Result := True;
  repeat
    for i := 1 to 10 do
    begin
      if OpenFile() = '' then
        exit;
      Sleep(300);
    end;
    Log('EmptySpace: in use: ' + OpenFile());
  until SuppressibleMsgBox('A program has EmptySpace open. Please close FL Studio, or whatever program that is, and then click Retry.', mbError, MB_RETRYCANCEL, IDCANCEL) <> IDRETRY;
  Result := False;
end;

function InitializeUninstall(): Boolean;
begin
  Result := WaitUntilClosed();
end;

{ 1.1's own uninstaller knows what it put there. It goes on from a copy of itself after it has ended. }
procedure RemoveFirst();
var
  folder: String;
  resultCode, i: Integer;
begin
  folder := FirstFolder();
  if folder = '' then
    exit;

  if Exec(folder + '\unins000.exe', '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART', '', SW_HIDE, ewWaitUntilTerminated, resultCode) then
    for i := 1 to 100 do
      if FirstFolder() <> '' then
        Sleep(300);

  Log('EmptySpace: 1.1 in ' + folder + ' is gone: ' + YesNo(FirstFolder() = ''));
  if FirstFolder() <> '' then
    SuppressibleMsgBox('EmptySpace 1.1 could not be removed from ' + folder + '.' + #13#10#13#10 +
                       'A host that searches there will list EmptySpace twice until EmptySpace.Plugin.dll is gone from that folder.', mbInformation, MB_OK, IDOK);
end;

{ ---- prerequisite installation ---------------------------------------------------------- }

{ Inno Setup keeps this label hidden until there is an error to show. }
procedure SetPreparingText(const text: String);
begin
  WizardForm.PreparingLabel.Caption := text;
  WizardForm.PreparingLabel.AdjustHeight();
  WizardForm.PreparingLabel.Visible := text <> '';
  WizardForm.Update();
end;

{ Extracts an embedded redistributable and runs it silently. Returns '' on success or a
  message that says what happened and what to do about it; more is a last sentence for it. }
function RunRedist(const fileName, displayName, address, more: String): String;
var
  resultCode: Integer;
begin
  Result := '';
#ifdef Sandbox
  #ifndef ForcePrerequisites
  Log('EmptySpace: the sandbox leaves out ' + fileName);
  exit;
  #endif
#endif

  SetPreparingText('Installing the ' + displayName + '. This can take a few minutes...');

  try
    ExtractTemporaryFile(fileName);
    if not Exec(ExpandConstant('{tmp}\') + fileName, '/install /quiet /norestart', '', SW_SHOW, ewWaitUntilTerminated, resultCode) then
      Result := 'its installer did not start: ' + SysErrorMessage(resultCode);
  except
    Result := 'its installer could not be unpacked: ' + GetExceptionMessage;
  end;

  if Result = '' then
  begin
    Log('EmptySpace: ' + fileName + ' exited with ' + IntToStr(resultCode));
    if resultCode = ERROR_SUCCESS_REBOOT_REQUIRED then
      redistWantsRestart := True
    else if resultCode = ERROR_INSTALL_ALREADY_RUNNING then
    begin
      Result := 'The ' + displayName + ' could not be installed, because Windows is installing something else at the moment.' + #13#10#13#10 +
                'Please wait until that has finished.';
      exit;
    end
    else if (resultCode <> 0) and (resultCode <> ERROR_NEWER_VERSION_INSTALLED) then
      Result := 'its installer returned error ' + IntToStr(resultCode) + '.';
  end;

  if Result <> '' then
    Result := 'The ' + displayName + ' could not be installed: ' + Result + #13#10#13#10 +
              'You can install it yourself and then run this setup again: ' + address + more + #13#10#13#10 +
              'Details are in ' + ExpandConstant('{log}');
end;

{ Setup asks for a restart when it is done: a runtime that was in use is replaced only then, and
  the registry calls it installed at once, so nothing would say so later. (PrepareToInstall's own
  NeedsRestart is for a setup that cannot go on.) }
function NeedRestart(): Boolean;
begin
  Result := redistWantsRestart;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  dotNet, vcRedist: Boolean;
begin
  Result := '';
  dotNet := NeedsDotNet();
  vcRedist := NeedsVcRedist();

  { Recorded in the setup log (SetupLogging=yes) so a failed install can be diagnosed from
    the user's %TEMP%\Setup Log*.txt without them having to check anything by hand. }
  Log('EmptySpace: to be installed - .NET 10 Desktop Runtime: ' + YesNo(dotNet) + ', VC++ x64 runtime: ' + YesNo(vcRedist));

  { Before the runtimes: a file of theirs that is in use would ask for a restart. }
  if not WaitUntilClosed() then
  begin
    Result := 'EmptySpace is open in another program, so its files cannot be replaced. Nothing has been changed.' + #13#10#13#10 +
              'Please close that program first.';
    exit;
  end;

#ifdef IncludeVst2
  if vcRedist then
    Result := RunRedist('{#VcRedistExe}', 'Microsoft Visual C++ runtime', 'https://aka.ms/vc14/vc_redist.x64.exe', #13#10#13#10 +
                        'Or click Back and untick the VST2 plugin: the VST3 does not need this runtime.');
#endif
  if (Result = '') and dotNet then
    Result := RunRedist('{#DotNetExe}', 'Microsoft .NET 10 Desktop Runtime', 'https://aka.ms/dotnet/10.0/{#DotNetExe}', '');

  SetPreparingText('');
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep <> ssInstall then
    exit;

  if not WaitUntilClosed() then
    Abort();

  RemoveFirst();
end;

{ ---- what the wizard says ---------------------------------------------------------------- }

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if CurPageID <> wpSelectComponents then
    exit;

  if not Wants('vst3') and not Wants('vst2') then
  begin
    SuppressibleMsgBox('No plugin is ticked.' + #13#10#13#10 + 'To remove EmptySpace, go to  Settings > Apps > Installed apps.', mbError, MB_OK, IDOK);
    Result := False;
  end
  else if Unwanted() <> '' then
    Result := SuppressibleMsgBox('The ' + Unwanted() + ' plugin is on this computer and is not ticked, so it will be removed. Projects that use it will open without it.' + #13#10#13#10 +
                                 'Remove the ' + Unwanted() + ' plugin?', mbConfirmation, MB_YESNO, IDYES) = IDYES;
end;

function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo, MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: String): String;
var
  removed: String;
begin
  Result := 'To be installed:' + NewLine;
  if Wants('vst3') then
    Result := Result + Space + 'VST3 plugin, in ' + ExpandConstant('{#Vst3Folder}') + NewLine;
  if Wants('vst2') then
    Result := Result + Space + 'VST2 plugin, in ' + ExpandConstant('{#Vst2Folder}') + NewLine;
  if NeedsDotNet() then
    Result := Result + Space + 'Microsoft .NET 10 Desktop Runtime' + NewLine;
  if NeedsVcRedist() then
    Result := Result + Space + 'Microsoft Visual C++ runtime' + NewLine;

  removed := '';
  if Unwanted() <> '' then
    removed := Space + Unwanted() + ' plugin' + NewLine;
  if FirstFolder() <> '' then
    removed := removed + Space + 'EmptySpace 1.1, in ' + FirstFolder() + NewLine;
  if removed <> '' then
    Result := Result + NewLine + 'To be removed:' + NewLine + removed;
end;

procedure CurPageChanged(CurPageID: Integer);
var
  text: String;
begin
  if (CurPageID = wpFinished) and Wants('vst3') and Wants('vst2') then
  begin
    text := WizardForm.FinishedLabel.Caption;
    StringChangeEx(text, SetupMessage(msgClickFinish), 'Use the VST3 for new projects; projects made with EmptySpace 1.1 keep using the VST2.' + #13#10#13#10 + SetupMessage(msgClickFinish), True);
    WizardForm.FinishedLabel.Caption := text;
    WizardForm.FinishedLabel.AdjustHeight();
  end;
end;
