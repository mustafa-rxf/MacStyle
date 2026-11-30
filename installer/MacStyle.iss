; MacStyle installer (Inno Setup 6)
; Build with:  .\build.ps1   (or: ISCC.exe /DAppVersion=1.0.0 installer\MacStyle.iss after publishing to .\publish)

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#define AppName "MacStyle"
#define AppExe "MacStyle.exe"
#define AppUrl "https://github.com/mustafa-rxf/MacStyle"

[Setup]
AppId={{B1A3C997-CC51-4A89-81D2-7527B71307ED}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=mustafa-rxf
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
; Per-user install by default: no admin prompt (can be changed in the first dialog)
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Windows 10 (1809+) and Windows 11
MinVersion=10.0.17763
OutputDir=..\dist
OutputBaseFilename=MacStyle-Setup-{#AppVersion}
SetupIconFile=..\assets\icon.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
WizardImageFile=..\assets\wizard-large.bmp,..\assets\wizard-large@2x.bmp
WizardSmallImageFile=..\assets\wizard-small.bmp,..\assets\wizard-small@2x.bmp
Compression=lzma2/ultra64
SolidCompression=yes
LZMANumBlockThreads=4
CloseApplications=no
VersionInfoVersion={#AppVersion}
VersionInfoDescription={#AppName} Setup

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"

[CustomMessages]
english.AutoStart=Start MacStyle automatically when I sign in
turkish.AutoStart=Oturum açınca MacStyle'ı otomatik başlat
english.Launch=Launch MacStyle now
turkish.Launch=MacStyle'ı şimdi başlat

[Tasks]
Name: "autostart"; Description: "{cm:AutoStart}"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; Same value the app writes from its own "Start at login" menu item
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "MacStyle"; \
    ValueData: """{app}\{#AppExe}"""; Tasks: autostart; Flags: uninsdeletevalue; Check: IsFreshInstall

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:Launch}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Downloaded updates
Type: filesandordirs; Name: "{localappdata}\MacStyle\updates"

[UninstallRun]
; Stop the running app and bring the Windows taskbar back before files are removed
Filename: "{app}\{#AppExe}"; Parameters: "--quit --uninstall"; Flags: runhidden waituntilterminated; RunOnceId: "QuitMacStyle"

[Code]
var
  RestartAfterUpdate: Boolean;
  FreshInstall: Boolean;

function InitializeSetup(): Boolean;
begin
  // The app's auto-updater runs:  MacStyle-Setup.exe /VERYSILENT ... /restart=1
  RestartAfterUpdate := ExpandConstant('{param:restart|0}') = '1';
  FreshInstall := not RegKeyExists(HKA, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{B1A3C997-CC51-4A89-81D2-7527B71307ED}_is1');
  Result := True;
end;

// "Start at login" is only written on a fresh install, so an update never re-enables
// something the user turned off from the app's own menu.
function IsFreshInstall(): Boolean;
begin
  Result := FreshInstall;
end;

// After an automatic update, start MacStyle again (the new version, or the old one if the update failed).
procedure DeinitializeSetup();
var
  Code: Integer;
  Exe: String;
begin
  if not RestartAfterUpdate then Exit;
  try
    Exe := ExpandConstant('{app}\{#AppExe}');
    if FileExists(Exe) then
      ExecAsOriginalUser(Exe, '', '', SW_SHOWNORMAL, ewNoWait, Code);
  except
  end;
end;

// On upgrade: stop the running copy cleanly (restores the taskbar) so its files can be replaced.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Exe: String;
  Code: Integer;
begin
  Result := '';
  Exe := ExpandConstant('{app}\{#AppExe}');
  if FileExists(Exe) then
    Exec(Exe, '--quit', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;
