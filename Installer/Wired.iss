; The installer of Wired, made by Scripts\windows-installer.ps1, which gives the values below.
;   ISCC /DVersion=3.0-beta.29 /DBuild=56 /DNumbers=3.0.29.56 /DArch=arm64 /DFrom=C:\package\Wired /DOut=C:\package Installer\Wired.iss
; For this user alone, without the rights of an administrator. It starts nothing with Windows, takes no kind of file, and
; does not touch the firewall. It is UTF-8 with a mark, as Inno Setup asks.
;
; The former version is put aside whole, by one change of name, before the first file is written: it comes back whole if
; anything fails. See "The installer" in docs/architecture.md.

#ifndef Version
  #error Run Scripts\windows-installer.ps1
#endif
; /DTrial: that of a trial of the updates, beside a real Wired and apart from it. As in App\src\Wired.App\Installed.cs.
#ifdef Trial
  #define Folder "Wired Trial"
  #define Id "fr.read-write.Wired.Trial"
#else
  #define Folder "Wired"
  #define Id "fr.read-write.Wired"
#endif
#if Arch == "arm64"
  #define Allowed "arm64"
#else
  #define Allowed "x64os"
#endif

[Setup]
AppId={#Id}
; Started twice, the second one stops: together they would mix the former version and the new one.
SetupMutex=Local\{#Id}.setup
AppName={#Folder}
AppVersion={#Version}
AppVerName={#Folder} {#Shown}
AppPublisher=Read-Write
AppPublisherURL=https://wired.read-write.fr/
AppSupportURL=https://github.com/nark/Wired-Windows/issues
AppUpdatesURL=https://wired.read-write.fr/downloads/
VersionInfoVersion={#Numbers}
VersionInfoProductName=Wired
VersionInfoProductTextVersion={#Version}
VersionInfoDescription=Wired Setup
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\{#Folder}
DisableDirPage=yes
UsePreviousAppDir=no
DisableProgramGroupPage=yes
DisableReadyPage=no
DisableWelcomePage=no
ArchitecturesAllowed={#Allowed}
ArchitecturesInstallIn64BitMode={#Allowed}
MinVersion=10.0.17763
OutputDir={#Out}
OutputBaseFilename={#Name}
SetupIconFile=..\App\src\Wired.App\Wired.ico
UninstallDisplayIcon={app}\Wired.exe
UninstallDisplayName={#Folder}
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
; Asked below, in our own words: Windows must never end Wired in the middle of a transfer.
CloseApplications=no
RestartApplications=no
ChangesAssociations=no
ChangesEnvironment=no
SetupLogging=yes
TimeStampsInUTC=yes

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"

[CustomMessages]
en.StillOpen=Wired is open. Close it, then click OK. If files are being transferred, Wired asks before it closes.
fr.StillOpen=Wired est ouvert. Fermez-le, puis cliquez sur OK. Si des fichiers sont en cours de transfert, Wired pose la question avant de se fermer.
en.Newer=A newer version of Wired is installed (%1). It is not replaced by an older one, which may not read what the newer one wrote. To go back all the same, uninstall Wired first: your data is kept.
fr.Newer=Une version plus récente de Wired est installée (%1). Elle n’est pas remplacée par une plus ancienne, qui pourrait ne pas relire ce que la plus récente a écrit. Pour revenir en arrière malgré tout, désinstallez d’abord Wired : vos données sont gardées.
en.Held=The folder of Wired cannot be replaced: another program uses one of its files, or a window of the Explorer shows it. Nothing was changed. Close them, then try again.%n%n%1
fr.Held=Le dossier de Wired ne peut pas être remplacé : un autre programme utilise l’un de ses fichiers, ou une fenêtre de l’Explorateur le montre. Rien n’a été changé. Fermez-les, puis recommencez.%n%n%1
en.Kept=Your servers, messages and settings stay on this computer, in %1. Wired finds them again if you install it later.
fr.Kept=Vos serveurs, messages et réglages restent sur cet ordinateur, dans %1. Wired les retrouvera si vous l’installez de nouveau.
en.Erase=Also delete my servers, messages, passwords and settings, for good
fr.Erase=Supprimer aussi mes serveurs, messages, mots de passe et réglages, définitivement
en.Uninstall=Uninstall
fr.Uninstall=Désinstaller

[Messages]
en.WelcomeLabel2=This will install [name/ver] on your computer, for you alone.%n%nIf you used Wired from a folder you had extracted, your servers and messages are found again. You can then delete that folder.
fr.WelcomeLabel2=[name/ver] sera installé sur votre ordinateur, pour vous seul.%n%nSi vous utilisiez Wired depuis un dossier que vous aviez extrait, vos serveurs et vos messages seront retrouvés. Vous pourrez ensuite supprimer ce dossier.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "{#From}\*"; DestDir: "{app}"; Excludes: "\Wired.exe"; Flags: ignoreversion recursesubdirs createallsubdirs
; Last: as long as it is not there, nothing starts from an incomplete folder.
Source: "{#From}\Wired.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\{#Folder}"; Filename: "{app}\Wired.exe"; WorkingDir: "{app}"; AppUserModelID: "{#Id}"
Name: "{userdesktop}\{#Folder}"; Filename: "{app}\Wired.exe"; WorkingDir: "{app}"; AppUserModelID: "{#Id}"; Tasks: desktopicon

[Registry]
; Read by Wired, to know that it was installed, and by the next installer.
Root: HKCU; Subkey: "Software\Read-Write"; Flags: uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\Read-Write\{#Folder}"; Flags: uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\Read-Write\{#Folder}"; ValueType: string; ValueName: "InstalledIn"; ValueData: "{app}"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Read-Write\{#Folder}"; ValueType: dword; ValueName: "Build"; ValueData: "{#Build}"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Read-Write\{#Folder}"; ValueType: string; ValueName: "Version"; ValueData: "{#Version}"; Flags: uninsdeletevalue

[Run]
Filename: "{app}\Wired.exe"; WorkingDir: "{app}"; Description: "{cm:LaunchProgram,Wired}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\Wired.exe"; WorkingDir: "{app}"; Flags: nowait; Check: MustStartAgain

[UninstallRun]
; Gives back the wired:// addresses and the notifications. It shows nothing.
Filename: "{app}\Wired.exe"; Parameters: "--leaving"; Flags: runhidden; RunOnceId: "Leaving"

[Code]
const
  Presence = 'Local\{#Id}.running';
  Place = 'Software\Read-Write\{#Folder}';

var
  IsAside, IsInstalled, ErasesData: Boolean;
  AskErase: TNewCheckBox;

function Aside: String;
begin
  Result := ExpandConstant('{localappdata}\Programs\{#Folder}.before');
end;

function Data: String;
begin
  Result := ExpandConstant('{localappdata}\{#Folder}');
end;

{ Asked for by Wired itself, which closes. }
function IsUpdate: Boolean;
begin
  Result := ExpandConstant('{param:update|0}') = '1';
end;

function MustStartAgain: Boolean;
begin
  Result := IsUpdate;
end;

{ Wired told to close gives back its sign when everything is written. }
function WaitUntilClosed(const Seconds: Integer): Boolean;
var
  Turn: Integer;
begin
  for Turn := 1 to Seconds * 5 do begin
    if not CheckForMutexes(Presence) then break;
    Sleep(200);
  end;
  Result := not CheckForMutexes(Presence);
end;

function IsClosed: Boolean;
begin
  if IsUpdate then
    Result := WaitUntilClosed(120)
  else begin
    Result := WaitUntilClosed(1);
    while not Result and not WizardSilent do begin
      if MsgBox(CustomMessage('StillOpen'), mbConfirmation, MB_OKCANCEL) <> IDOK then break;
      Result := WaitUntilClosed(20);
    end;
  end;
end;

function InitializeSetup: Boolean;
var
  There: Cardinal;
  Name: String;
begin
  Result := True;
  if RegQueryDWordValue(HKCU, Place, 'Build', There) and (There > {#Build}) and DirExists(ExpandConstant('{localappdata}\Programs\{#Folder}')) then begin
    if not RegQueryStringValue(HKCU, Place, 'Version', Name) then Name := '';
    Log(Format('refused: build %d is there', [There]));
    SuppressibleMsgBox(FmtMessage(CustomMessage('Newer'), [Name]), mbError, MB_OK, IDOK);
    Result := False;
  end;
end;

{ The names of what a version is made of, written beside it by Scripts\windows-installer.ps1. }
function IsOurs(const Names: TStringList; const Name: String): Boolean;
begin
  Result := (Names.IndexOf(Name) >= 0) or (CompareText(Copy(Name, 1, 5), 'unins') = 0);
end;

{ What the person put in the folder of Wired goes on being there. Nothing that is there is replaced. }
procedure BringBack(const Inside: String; const Names: TStringList);
var
  Found: TFindRec;
  Name, Target: String;
begin
  if not FindFirst(Aside + '\' + Inside + '*', Found) then exit;
  try
    repeat
      if (Found.Name = '.') or (Found.Name = '..') then continue;
      Name := Inside + Found.Name;
      Target := ExpandConstant('{app}\') + Name;
      if (Found.Attributes and FILE_ATTRIBUTE_REPARSE_POINT) <> 0 then begin
        if not DirExists(Target) and not FileExists(Target) then RenameFile(Aside + '\' + Name, Target);
      end else if (Found.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
        BringBack(Name + '\', Names)
      else if not IsOurs(Names, Name) and not FileExists(Target) then begin
        ForceDirectories(ExtractFileDir(Target));
        if RenameFile(Aside + '\' + Name, Target) then Log('kept, not ours: ' + Name) else Log('NOT brought back: ' + Name);
      end;
    until not FindNext(Found);
  finally
    FindClose(Found);
  end;
end;

{ True when nothing but what we made is left in the former folder. }
function HoldsNothingElse(const Inside: String; const Names: TStringList): Boolean;
var
  Found: TFindRec;
begin
  Result := True;
  if not FindFirst(Aside + '\' + Inside + '*', Found) then exit;
  try
    repeat
      if (Found.Name = '.') or (Found.Name = '..') then continue;
      if (Found.Attributes and FILE_ATTRIBUTE_REPARSE_POINT) <> 0 then Result := False
      else if (Found.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then Result := HoldsNothingElse(Inside + Found.Name + '\', Names)
      else Result := IsOurs(Names, Inside + Found.Name);
    until not Result or not FindNext(Found);
  finally
    FindClose(Found);
  end;
end;

function NamesOf(const Folder: String): TStringList;
begin
  Result := TStringList.Create;
  Result.CaseSensitive := False;
  if FileExists(Folder + '\files.txt') then Result.LoadFromFile(Folder + '\files.txt');
  Result.Add('files.txt');
end;

{ An installation that a power cut stopped: the version before it is whole, beside an incomplete one. }
procedure GoBackIfStopped;
var
  App: String;
begin
  App := ExpandConstant('{app}');
  if not DirExists(Aside) or FileExists(App + '\Wired.exe') then exit;
  Log('an installation was stopped before its end: the former version comes back');
  DelTree(App, True, True, True);
  RenameFile(Aside, App);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  App: String;
  Turn: Integer;
  Names: TStringList;
begin
  Result := '';
  App := ExpandConstant('{app}');
  if not IsClosed then begin
    Result := CustomMessage('StillOpen');
    exit;
  end;
  GoBackIfStopped;
  if DirExists(Aside) then begin
    { It ended well, but the former folder could not be deleted then. }
    Names := NamesOf(Aside);
    try
      BringBack('', Names);
      if HoldsNothingElse('', Names) then DelTree(Aside, True, True, True);
    finally
      Names.Free;
    end;
    if DirExists(Aside) then begin
      Result := FmtMessage(CustomMessage('Held'), [Aside]);
      exit;
    end;
  end;
  if not DirExists(App) then exit;
  { An antivirus may hold a file for a moment. }
  for Turn := 1 to 20 do begin
    IsAside := RenameFile(App, Aside);
    if IsAside then break;
    Sleep(500);
  end;
  if not IsAside then Result := FmtMessage(CustomMessage('Held'), [App]) else Log('the former version is put aside');
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Names: TStringList;
begin
  if CurStep = ssPostInstall then IsInstalled := True;
  if (CurStep = ssPostInstall) and IsAside then begin
    Names := NamesOf(Aside);
    try
      BringBack('', Names);
      if HoldsNothingElse('', Names) then DelTree(Aside, True, True, True) else Log('something is left in ' + Aside);
    finally
      Names.Free;
    end;
  end;
end;

{ Also after a failure or a cancellation, once Inno Setup has taken away what it had written. }
procedure DeinitializeSetup;
var
  App: String;
  Done: Integer;
begin
  if IsInstalled then exit;
  App := ExpandConstant('{localappdata}\Programs\{#Folder}');
  if IsAside then begin
    DelTree(App, True, True, True);
    if RenameFile(Aside, App) then Log('the former version is back') else Log('THE FORMER VERSION IS STILL IN ' + Aside);
  end;
  { Wired closed for this: it opens again, and says that nothing was changed. }
  if IsUpdate and FileExists(App + '\Wired.exe') and not CheckForMutexes(Presence) then Exec(App + '\Wired.exe', '--not-updated', App, SW_SHOWNORMAL, ewNoWait, Done);
end;

function InitializeUninstall: Boolean;
var
  Form: TSetupForm;
  Words: TNewStaticText;
  Yes, No: TNewButton;
begin
  while CheckForMutexes(Presence) do begin
    if UninstallSilent then begin
      Log('refused: Wired is open');
      Result := False;
      exit;
    end;
    if MsgBox(CustomMessage('StillOpen'), mbConfirmation, MB_OKCANCEL) <> IDOK then begin
      Result := False;
      exit;
    end;
    WaitUntilClosed(20);
  end;
  Result := True;
  if UninstallSilent then exit;
  Form := CreateCustomForm(ScaleX(500), ScaleY(170), False, False);
  try
    Form.Caption := 'Wired';
    Words := TNewStaticText.Create(Form);
    Words.Parent := Form;
    Words.SetBounds(ScaleX(16), ScaleY(16), ScaleX(468), ScaleY(60));
    Words.AutoSize := False;
    Words.WordWrap := True;
    Words.Caption := FmtMessage(CustomMessage('Kept'), [Data]);
    AskErase := TNewCheckBox.Create(Form);
    AskErase.Parent := Form;
    AskErase.SetBounds(ScaleX(16), ScaleY(88), ScaleX(468), ScaleY(20));
    AskErase.Caption := CustomMessage('Erase');
    Yes := TNewButton.Create(Form);
    Yes.Parent := Form;
    Yes.SetBounds(ScaleX(284), ScaleY(130), ScaleX(100), ScaleY(26));
    Yes.Caption := CustomMessage('Uninstall');
    Yes.ModalResult := mrOk;
    No := TNewButton.Create(Form);
    No.Parent := Form;
    No.SetBounds(ScaleX(392), ScaleY(130), ScaleX(92), ScaleY(26));
    No.Caption := SetupMessage(msgButtonCancel);
    No.ModalResult := mrCancel;
    No.Cancel := True;
    Form.ActiveControl := No;
    Result := Form.ShowModal = mrOk;
    ErasesData := Result and AskErase.Checked;
  finally
    Form.Free;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep <> usPostUninstall then exit;
  if ErasesData and (Length(Data) > 20) then DelTree(Data, True, True, True);
end;
