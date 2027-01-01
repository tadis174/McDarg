; McDarg's installer for Windows, built with Inno Setup 7. build.ps1 beside this script
; publishes the program and compiles the script, passing the version and the folders it names.
;
; The installer installs for the user who runs it, without administrator rights. Started by hand,
; it asks for the data folder and the port and has the program check both, so that each check
; exists once, in the program; an installation without questions keeps the setup there is. It
; sets up the start at logon, starts McDarg at once and offers to open the web view, and its
; uninstaller deletes the data only on the user's confirmation.

#ifndef AppVersion
  #error Build the installer with build.ps1, which passes AppVersion, ProgramFolder, RepositoryFolder and OutputFolder.
#endif

[Setup]
AppId={{5F274B86-3489-45F5-8A01-ED1D000A9875}
AppName=McDarg
AppVersion={#AppVersion}
AppVerName=McDarg {#AppVersion}
AppPublisher=Tadis
DefaultDirName={autopf}\McDarg
DefaultGroupName=McDarg
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; The program has no window, which the Restart Manager could only end by force, so the installer
; and the uninstaller end it themselves through the program's own command, which says so in the log.
CloseApplications=no
OutputDir={#OutputFolder}
OutputBaseFilename=McDarg-{#AppVersion}-setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; The page for GitHub Copilot stacks a note, the lines its button runs and their result, and the last
; page the state of each client above the offer to open the web view, which the default of 120
; percent cuts off at its bottom. The height grows by no more than these pages need, since the
; wizard cannot be resized and has to fit small screens at high scaling.
WizardSizePercent=120,130
UninstallDisplayIcon={app}\McDarg.exe
UninstallDisplayName=McDarg

[InstallDelete]
; An update replaces the package whole, so that a skill a newer version drops or renames does not
; stay beside the new ones. Other programs read the skill files at their paths in the program
; folder, so a renamed or moved skill file is a change they notice.
Type: filesandordirs; Name: "{app}\package"

[Files]
Source: "{#ProgramFolder}\McDarg.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#RepositoryFolder}\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#RepositoryFolder}\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#RepositoryFolder}\third-party-licenses\*"; DestDir: "{app}\third-party-licenses"; Excludes: "check.ps1"; Flags: ignoreversion recursesubdirs
; The package of skills for GitHub Copilot and the marketplace file that makes the program folder a
; marketplace, from which the page for GitHub Copilot installs it. Copilot reads a package of a
; local marketplace where it lies, so the skills carry the texts of the server installed with them.
; Other programs read the skill files at these paths as well, as the note in [InstallDelete] says.
Source: "{#RepositoryFolder}\package\*"; DestDir: "{app}\package"; Flags: ignoreversion recursesubdirs
Source: "{#RepositoryFolder}\.github\plugin\marketplace.json"; DestDir: "{app}\.github\plugin"; Flags: ignoreversion

[Icons]
Name: "{group}\McDarg"; Filename: "{app}\McDarg.exe"; WorkingDir: "{app}"; Comment: "Starts McDarg, unless it runs already"
Name: "{group}\McDarg log"; Filename: "{localappdata}\McDarg\mcdarg.log"; Comment: "Opens McDarg's log"

[Registry]
; The start at logon, an entry that Windows shows among the startup apps, where the user can
; switch it off. Nothing starts McDarg again after a crash, so that a crash is seen rather
; than hidden: it stays off until the next logon or a start from the Start menu.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "McDarg"; ValueData: """{app}\McDarg.exe"""; Flags: uninsdeletevalue

[Run]
; The web view, where the user reads the store and changes its settings, offered on the last page.
; An installation without questions opens it in CurStepChanged, and only while no data folder is
; chosen, for the user to choose one there; an update without questions has nothing to choose.
Filename: "{code:ViewAddress}"; Description: "Open the web view at {code:ViewAddress}, where you read your knowledge and change the settings"; Flags: postinstall shellexec nowait skipifsilent

[Code]
const
  ProgramFile = 'McDarg.exe';
  ProposedPort = '48800';
  { What the installer found of a client: the client is not on this machine, McDarg is
    entered in it at the address AddressFor gives, or the client lacks McDarg or holds
    another address for it. }
  NotFound = 0;
  Entered = 1;
  ToEnter = 2;

var
  DataPage: TInputDirWizardPage;
  PortPage: TInputQueryWizardPage;
  NoticePage: TOutputMsgWizardPage;
  { Whether a data folder was chosen before, as at an update or a change of the port. }
  SetUpBefore: Boolean;
  ClaudePage, CopilotPage: TWizardPage;
  ClaudeNote, ClaudeResult, CopilotNote, CopilotResult: TNewStaticText;
  ClaudeLine, CopilotServerLine, CopilotPackageLine: TNewEdit;
  ClaudeButton, CopilotButton: TNewButton;
  StartNote: TNewStaticText;
  CheckingProgram: String;
  { The files that start claude and copilot as a terminal finds them, empty where there is none,
    and what the installer found of each client, both read once the installation is done. }
  ClaudeCommand, CopilotCommand, ClientPort: String;
  { The address each client is to hold, as AddressFor gives it. }
  ClaudeAddress, CopilotAddress: String;
  ClaudeState, CopilotState: Integer;
  CopilotApp, ClientsRead: Boolean;

{ A value in quotes for the program's command line. A backslash before the closing quote would
  escape it, so a closing backslash, as a drive's root has, is doubled. }
function Argument(const Value: String): String;
begin
  Result := Value;
  if (Result <> '') and (Result[Length(Result)] = '\') then
    Result := Result + '\';
  Result := '"' + Result + '"';
end;

{ The lines the program answered, each without the word it opens with, such as refused:. }
function Message(const Lines: TArrayOfString): String;
var
  I, P: Integer;
  Line: String;
begin
  Result := '';
  for I := 0 to GetArrayLength(Lines) - 1 do
  begin
    Line := Lines[I];
    if Line = '' then
      Continue;
    P := Pos(': ', Line);
    if P > 0 then
      Line := Copy(Line, P + 2, Length(Line));
    if Result <> '' then
      Result := Result + #13#10#13#10;
    Result := Result + Line;
  end;
end;

{ Runs the program with Params and returns its exit code, with the lines of its standard output
  in Lines. The program writes them in UTF-8, as Inno Setup reads them. A program that failed
  without a line of its own, such as by a crash, is named with its exit code and its error output. }
function RunProgram(const FileName, Params: String; var Lines: TArrayOfString): Integer;
var
  Output: TExecOutput;
  ResultCode, I: Integer;
begin
  if ExecAndCaptureOutput(FileName, Params, '', SW_HIDE, ewWaitUntilTerminated, ResultCode, Output) then
  begin
    SetArrayLength(Lines, GetArrayLength(Output.StdOut));
    for I := 0 to GetArrayLength(Output.StdOut) - 1 do
      Lines[I] := Output.StdOut[I];
    if (ResultCode <> 0) and (Message(Lines) = '') then
    begin
      SetArrayLength(Lines, 1);
      Lines[0] := 'failed: McDarg ended with the exit code ' + IntToStr(ResultCode) + '.';
      for I := 0 to GetArrayLength(Output.StdErr) - 1 do
        Lines[0] := Lines[0] + ' ' + Output.StdErr[I];
    end;
    Result := ResultCode;
  end
  else
  begin
    SetArrayLength(Lines, 1);
    Lines[0] := 'failed: ' + FileName + ' could not be started: ' + SysErrorMessage(ResultCode);
    Result := -1;
  end;
end;

{ The file that a terminal starts for a command's name: a program or a batch file, such as a
  package manager puts on the path, from the first folder of the path that holds either, as a
  terminal looks for it folder by folder. Empty where there is none. }
function FindCommand(const Name: String): String;
var
  Folders, Folder: String;
  Split: Integer;
begin
  Result := '';
  Folders := GetEnv('PATH') + ';';
  while Folders <> '' do
  begin
    Split := Pos(';', Folders);
    Folder := Trim(RemoveQuotes(Copy(Folders, 1, Split - 1)));
    Delete(Folders, 1, Split);
    if Folder = '' then
      Continue;
    if FileExists(AddBackslash(Folder) + Name + '.exe') then
      Result := AddBackslash(Folder) + Name + '.exe'
    else if FileExists(AddBackslash(Folder) + Name + '.cmd') then
      Result := AddBackslash(Folder) + Name + '.cmd';
    if Result <> '' then
      Exit;
  end;
end;

{ Runs a client's command, such as claude or copilot, in the user's home folder, so that no
  project's settings take part, and returns its exit code, with its standard output followed by
  its error output in Lines. A batch file runs through cmd. }
function RunCommand(const Command, Params: String; var Lines: TArrayOfString): Integer;
var
  Output: TExecOutput;
  ResultCode, I, Count: Integer;
  FileName, Arguments: String;
begin
  FileName := Command;
  Arguments := Params;
  if CompareText(ExtractFileExt(Command), '.cmd') = 0 then
  begin
    FileName := ExpandConstant('{cmd}');
    Arguments := '/c "' + Argument(Command) + ' ' + Params + '"';
  end;
  if ExecAndCaptureOutput(FileName, Arguments, ExpandConstant('{%USERPROFILE}'), SW_HIDE, ewWaitUntilTerminated, ResultCode, Output) then
  begin
    Count := GetArrayLength(Output.StdOut);
    SetArrayLength(Lines, Count + GetArrayLength(Output.StdErr));
    for I := 0 to Count - 1 do
      Lines[I] := Output.StdOut[I];
    for I := 0 to GetArrayLength(Output.StdErr) - 1 do
      Lines[Count + I] := Output.StdErr[I];
    Result := ResultCode;
  end
  else
  begin
    SetArrayLength(Lines, 1);
    Lines[0] := Command + ' could not be started: ' + SysErrorMessage(ResultCode);
    Result := -1;
  end;
end;

{ The last lines that are not empty, at most eight, one below the other: a client's error often
  stands at the end of a long output, and the page has room for a few lines only. }
function Joined(const Lines: TArrayOfString): String;
var
  I, First, Count: Integer;
begin
  Result := '';
  First := GetArrayLength(Lines);
  Count := 0;
  while (First > 0) and (Count < 8) do
  begin
    First := First - 1;
    if Trim(Lines[First]) <> '' then
      Count := Count + 1;
  end;
  for I := First to GetArrayLength(Lines) - 1 do
    if Trim(Lines[I]) <> '' then
    begin
      if Result <> '' then
        Result := Result + #13#10;
      Result := Result + Trim(Lines[I]);
    end;
end;

{ Whether the user goes on with a value the program checked: not where it refused the value,
  and where it warned, only on the user's yes. }
function Accepted(const Code: Integer; const Lines: TArrayOfString; const Question: String): Boolean;
begin
  if Code <> 0 then
  begin
    MsgBox(Message(Lines), mbError, MB_OK);
    Result := False;
  end
  else if Message(Lines) <> '' then
    Result := MsgBox(Message(Lines) + #13#10#13#10 + Question, mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES
  else
    Result := True;
end;

procedure InitializeWizard;
var
  Lines: TArrayOfString;
  Folder, Port: String;
begin
  { The checks run in the program itself, taken out of the installer before the installation. }
  ExtractTemporaryFile(ProgramFile);
  CheckingProgram := ExpandConstant('{tmp}\' + ProgramFile);

  { At an update, or when the installer runs again to change the port, the pages show the
    present values. }
  Folder := ExpandConstant('{%USERPROFILE}\McDarg');
  Port := ProposedPort;
  if (RunProgram(CheckingProgram, 'show-setup', Lines) = 0) and (GetArrayLength(Lines) >= 2) then
  begin
    SetUpBefore := Lines[0] <> '';
    if SetUpBefore then
      Folder := Lines[0];
    Port := Lines[1];
  end;

  { The first page, since a person can get the installer without having seen the project.
    ShouldSkipPage leaves it out where a data folder was chosen before. }
  NoticePage := CreateOutputMsgPage(wpWelcome,
    'McDarg is an experiment', 'Please read this before you install it.',
    'McDarg is built for its author''s own use, and its development can stop at any time. Updates, fixes and answers to questions are not promised. Please do not rely on it.' + #13#10#13#10 +
    'McDarg is under the MIT License, so anyone can run it and develop it further on their own. Your knowledge and tasks lie in plain text files, so you can still read them if McDarg is given up.');

  DataPage := CreateInputDirPage(wpSelectDir,
    'Data folder', 'Where should McDarg keep its knowledge?',
    'McDarg keeps its knowledge in this folder: the sources, the statements drawn from them, the topic pages built from those, and the journal of every change.' + #13#10#13#10 +
    'A folder other than the one used so far starts with the store it holds, such as an unpacked backup, or else with an empty store; the knowledge used so far stays where it was.',
    False, '');
  DataPage.Add('');
  DataPage.Values[0] := Folder;

  PortPage := CreateInputQueryPage(DataPage.ID,
    'Port', 'On which port should McDarg answer?',
    'MCP clients on this machine reach McDarg at http://127.0.0.1:<port>/mcp. Keep 48800 unless another program holds it.');
  PortPage.Add('Port:', False);
  PortPage.Values[0] := Port;

  { The pages that add McDarg to Claude Code and to GitHub Copilot come after the
    installation, which they need: their address names the installed port. CurPageChanged fills
    them, and ShouldSkipPage leaves out each that has nothing to do. }
  ClaudePage := CreateCustomPage(wpInfoAfter, 'Claude Code', 'Add McDarg to Claude Code?');
  ClaudeNote := TNewStaticText.Create(ClaudePage);
  ClaudeNote.Parent := ClaudePage.Surface;
  ClaudeNote.WordWrap := True;
  ClaudeLine := TNewEdit.Create(ClaudePage);
  ClaudeLine.Parent := ClaudePage.Surface;
  ClaudeLine.ReadOnly := True;
  ClaudeButton := TNewButton.Create(ClaudePage);
  ClaudeButton.Parent := ClaudePage.Surface;
  ClaudeButton.Caption := 'Add to Claude Code';
  ClaudeResult := TNewStaticText.Create(ClaudePage);
  ClaudeResult.Parent := ClaudePage.Surface;
  ClaudeResult.WordWrap := True;

  CopilotPage := CreateCustomPage(ClaudePage.ID, 'GitHub Copilot', 'Add McDarg to GitHub Copilot?');
  CopilotNote := TNewStaticText.Create(CopilotPage);
  CopilotNote.Parent := CopilotPage.Surface;
  CopilotNote.WordWrap := True;
  CopilotServerLine := TNewEdit.Create(CopilotPage);
  CopilotServerLine.Parent := CopilotPage.Surface;
  CopilotServerLine.ReadOnly := True;
  CopilotPackageLine := TNewEdit.Create(CopilotPage);
  CopilotPackageLine.Parent := CopilotPage.Surface;
  CopilotPackageLine.ReadOnly := True;
  CopilotButton := TNewButton.Create(CopilotPage);
  CopilotButton.Parent := CopilotPage.Surface;
  CopilotButton.Caption := 'Add to GitHub Copilot';
  CopilotResult := TNewStaticText.Create(CopilotPage);
  CopilotResult.Parent := CopilotPage.Surface;
  CopilotResult.WordWrap := True;

  StartNote := TNewStaticText.Create(WizardForm);
  StartNote.Parent := WizardForm.FinishedPage;
  StartNote.WordWrap := True;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Lines: TArrayOfString;
  Code: Integer;
begin
  Result := True;
  { An installation without questions checks nothing, since it sets nothing up. }
  if WizardSilent then
    Exit;
  if CurPageID = DataPage.ID then
  begin
    Code := RunProgram(CheckingProgram, 'check-folder ' + Argument(DataPage.Values[0]) + ' ' + Argument(WizardDirValue), Lines);
    Result := Accepted(Code, Lines, 'Use this folder all the same?');
  end
  else if CurPageID = PortPage.ID then
  begin
    Code := RunProgram(CheckingProgram, 'check-port ' + Argument(Trim(PortPage.Values[0])) + ' ' + Argument(WizardDirValue), Lines);
    Result := Accepted(Code, Lines, 'Use this port all the same?');
  end;
end;

{ The installed setup as show-setup gives it: the data folder on the first line, empty while none
  is chosen, and the port on the second. Returns whether it could be read. }
function InstalledSetup(var Lines: TArrayOfString): Boolean;
begin
  Result := (RunProgram(ExpandConstant('{app}\' + ProgramFile), 'show-setup', Lines) = 0) and (GetArrayLength(Lines) >= 2);
end;

{ The port the installed setup holds, which differs from the page's where writing the setup failed. }
function InstalledPort: String;
var
  Lines: TArrayOfString;
begin
  Result := Trim(PortPage.Values[0]);
  if InstalledSetup(Lines) then
    Result := Lines[1];
end;

{ Whether the installed setup names no data folder, which the user then chooses in the web view. }
function WithoutDataFolder: Boolean;
var
  Lines: TArrayOfString;
begin
  Result := InstalledSetup(Lines) and (Lines[0] = '');
end;

{ The web view's address, for the last page and the entry of [Run] that opens it. }
function ViewAddress(Param: String): String;
begin
  Result := 'http://127.0.0.1:' + InstalledPort + '/';
end;

{ The address of McDarg's MCP endpoint, which the clients are given. The installed port is
  read once, after the installation, since each read starts the program. }
function McpAddress: String;
begin
  if ClientPort = '' then
    ClientPort := InstalledPort;
  Result := 'http://127.0.0.1:' + ClientPort + '/mcp';
end;

{ The name in an address of an application's own on this machine, whatever its port, such as
  copilot in http://127.0.0.1:48800/mcp/copilot, and empty for any other address. The settings
  page allows names of lowercase letters, digits and hyphens. }
function OwnName(const Address: String): String;
var
  Rest: String;
  I: Integer;
begin
  Result := '';
  Rest := Lowercase(Address);
  if (Pos('http://127.0.0.1:', Rest) <> 1) and (Pos('http://localhost:', Rest) <> 1) then
    Exit;
  Delete(Rest, 1, Length('http://'));
  Delete(Rest, 1, Pos(':', Rest));
  if StrToIntDef(Copy(Rest, 1, Pos('/', Rest) - 1), 0) = 0 then
    Exit;
  Delete(Rest, 1, Pos('/', Rest) - 1);
  if Pos('/mcp/', Rest) <> 1 then
    Exit;
  Delete(Rest, 1, Length('/mcp/'));
  if (Rest <> '') and (Rest[Length(Rest)] = '/') then
    Delete(Rest, Length(Rest), 1);
  for I := 1 to Length(Rest) do
    if Pos(Rest[I], 'abcdefghijklmnopqrstuvwxyz0123456789-') = 0 then
      Exit;
  Result := Rest;
end;

{ The address that a client holding Present is to hold: with the present port, and with the
  application's own name where Present has one, since its own address can limit what the
  application sees, and the common one in its place would lift that limit. }
function AddressFor(const Present: String): String;
var
  Name: String;
begin
  Result := McpAddress;
  Name := OwnName(Present);
  if Name <> '' then
    Result := Result + '/' + Name;
end;

{ Whether a client's command holds McDarg at the address the client is to hold, which
  Address returns. Where the client has no entry, Address keeps what an earlier read found, so
  that an application's own address is not lost where the button removed the entry and could not
  add it again. }
function HasServer(const Command: String; var Address: String): Boolean;
var
  Lines: TArrayOfString;
  Line: String;
  I: Integer;
begin
  Result := False;
  if Address = '' then
    Address := McpAddress;
  if RunCommand(Command, 'mcp get mcdarg', Lines) <> 0 then
    Exit;
  for I := 0 to GetArrayLength(Lines) - 1 do
  begin
    Line := Trim(Lines[I]);
    if Pos('URL: ', Line) = 1 then
    begin
      Delete(Line, 1, Length('URL: '));
      Address := AddressFor(Line);
      Result := Line = Address;
      Exit;
    end;
  end;
end;

{ What the installer finds of Claude Code: whether its command is on the path and holds
  McDarg at the address it is to hold, in whichever of its scopes. }
procedure ReadClaude;
begin
  ClaudeCommand := FindCommand('claude');
  if ClaudeCommand = '' then
    ClaudeState := NotFound
  else if HasServer(ClaudeCommand, ClaudeAddress) then
    ClaudeState := Entered
  else
    ClaudeState := ToEnter;
end;

{ Whether GitHub Copilot's command line has the package switched on, from the marketplace in the
  program folder, which it names on the line after the package. A package of a local marketplace
  stands in the list as soon as the marketplace is added, switched off until it is installed, and
  uninstalling it only switches it off again, so a package switched off counts as missing. }
function CopilotHasPackage: Boolean;
var
  Lines: TArrayOfString;
  I: Integer;
begin
  Result := False;
  if RunCommand(CopilotCommand, 'plugin list', Lines) <> 0 then
    Exit;
  for I := 0 to GetArrayLength(Lines) - 2 do
    if (Pos('mcdarg@mcdarg', Lowercase(Lines[I])) > 0) and (Pos('(enabled)', Lowercase(Lines[I])) > 0) and
      (CompareText(Trim(Lines[I + 1]), 'from ' + ExpandConstant('{app}')) = 0) then
    begin
      Result := True;
      Exit;
    end;
end;

{ Whether the GitHub Copilot app is installed. Its version 1.8.0 registers its uninstaller under
  the key GitHub Copilot and installs into Programs\GitHub Copilot of the local application data. }
function CopilotAppInstalled: Boolean;
begin
  Result := RegKeyExists(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\GitHub Copilot') or
    DirExists(ExpandConstant('{localappdata}\Programs\GitHub Copilot'));
end;

{ The address of the server mcdarg in the text of GitHub Copilot's mcp-config.json, empty
  where the text holds none. The entry ends at the first closing brace, so that the address of
  the server after it is not taken for it. }
function CopilotFileAddress(const Servers: String): String;
var
  Rest: String;
begin
  Result := '';
  Rest := Servers;
  if Pos('"mcdarg"', Rest) = 0 then
    Exit;
  Delete(Rest, 1, Pos('"mcdarg"', Rest));
  Rest := Copy(Rest, 1, Pos('}', Rest));
  if Pos('"url"', Rest) = 0 then
    Exit;
  Delete(Rest, 1, Pos('"url"', Rest) + Length('"url"') - 1);
  Delete(Rest, 1, Pos('"', Rest));
  Result := Copy(Rest, 1, Pos('"', Rest) - 1);
end;

{ Whether the files in which GitHub Copilot keeps its servers and marketplaces name the address it
  is to hold, the program folder and the package switched on, as its command line writes them. Their
  layout is Copilot's own: this only spares the page to a user of the app alone who added
  McDarg. Where the layout or the app's way of writing differs, the page shows again, with the
  common address where the application's own could not be read. }
function CopilotFilesHoldMcDarg: Boolean;
var
  Servers, Settings: AnsiString;
  Folder: String;
begin
  Folder := ExpandConstant('{app}');
  StringChangeEx(Folder, '\', '\\', True);
  CopilotAddress := McpAddress;
  if LoadStringFromFile(ExpandConstant('{%USERPROFILE}\.copilot\mcp-config.json'), Servers) then
    CopilotAddress := AddressFor(CopilotFileAddress(Utf8Decode(Servers)));
  Result := LoadStringFromFile(ExpandConstant('{%USERPROFILE}\.copilot\settings.json'), Settings) and
    (Pos('"' + CopilotAddress + '"', Utf8Decode(Servers)) > 0) and
    (Pos(Lowercase('"' + Folder + '"'), Lowercase(Utf8Decode(Settings))) > 0) and
    (Pos('"mcdarg@mcdarg": true', Utf8Decode(Settings)) > 0);
end;

{ What the installer finds of GitHub Copilot: its command line, which the page uses where it is
  on the path, or else the app alone, for which the page shows the steps in the app. }
procedure ReadCopilot;
begin
  CopilotCommand := FindCommand('copilot');
  CopilotApp := CopilotAppInstalled;
  if CopilotCommand <> '' then
  begin
    if HasServer(CopilotCommand, CopilotAddress) and CopilotHasPackage then
      CopilotState := Entered
    else
      CopilotState := ToEnter;
  end
  else if CopilotApp then
  begin
    if CopilotFilesHoldMcDarg then
      CopilotState := Entered
    else
      CopilotState := ToEnter;
  end
  else
    CopilotState := NotFound;
end;

{ Reads both clients once, when the first of their pages comes up after the installation. }
procedure ReadClients;
begin
  if ClientsRead then
    Exit;
  ClientsRead := True;
  ReadClaude;
  ReadCopilot;
end;

procedure ClaudeButtonClick(Sender: TObject);
var
  Lines: TArrayOfString;
  Report: String;
begin
  ClaudeButton.Enabled := False;
  { Read once more right before the entry goes, so that an address of its own is kept also where
    the first read failed or the entry changed since. }
  HasServer(ClaudeCommand, ClaudeAddress);
  { claude mcp add refuses a name it holds, so an entry under the name mcdarg in the user
    scope, at another address, goes first. claude mcp get shows the entry of a project or a
    folder before it, so the removal runs in any case; where there is no such entry, it fails and
    changes nothing. }
  RunCommand(ClaudeCommand, 'mcp remove mcdarg -s user', Lines);
  Report := '';
  if RunCommand(ClaudeCommand, 'mcp add --transport http --scope user mcdarg ' + ClaudeAddress, Lines) <> 0 then
    Report := Joined(Lines);
  ReadClaude;
  if ClaudeState = Entered then
    ClaudeResult.Caption := 'McDarg is added to Claude Code for all your projects.'
  else
  begin
    { Where adding succeeded and Claude Code still names another address, an entry of a project
      or of a folder of the user's home folder stands before the one in the user scope. }
    if Report = '' then
    begin
      RunCommand(ClaudeCommand, 'mcp get mcdarg', Lines);
      Report := Joined(Lines);
    end;
    ClaudeResult.Caption := 'Claude Code does not show McDarg at ' + ClaudeAddress + ' yet. It answered:' + #13#10 + Report;
    ClaudeButton.Enabled := True;
  end;
  WizardForm.AdjustLabelHeight(ClaudeResult);
end;

procedure CopilotButtonClick(Sender: TObject);
var
  Lines: TArrayOfString;
  Report: String;
begin
  CopilotButton.Enabled := False;
  Report := '';
  if not HasServer(CopilotCommand, CopilotAddress) then
  begin
    { copilot mcp add refuses a name it holds, so an entry at another address goes first. }
    if RunCommand(CopilotCommand, 'mcp get mcdarg', Lines) = 0 then
      RunCommand(CopilotCommand, 'mcp remove mcdarg', Lines);
    if RunCommand(CopilotCommand, 'mcp add --transport http mcdarg ' + CopilotAddress, Lines) <> 0 then
      Report := Report + Joined(Lines) + #13#10;
  end;
  if not CopilotHasPackage then
  begin
    { A marketplace under the name mcdarg in another folder, such as a clone of the
      repository, and the package installed from it go first, since copilot plugin marketplace add
      refuses a name it holds. Where there is neither, these two commands fail and change nothing. }
    RunCommand(CopilotCommand, 'plugin uninstall mcdarg@mcdarg', Lines);
    RunCommand(CopilotCommand, 'plugin marketplace remove mcdarg', Lines);
    if RunCommand(CopilotCommand, 'plugin marketplace add ' + Argument(ExpandConstant('{app}')), Lines) <> 0 then
      Report := Report + Joined(Lines)
    else if RunCommand(CopilotCommand, 'plugin install mcdarg@mcdarg', Lines) <> 0 then
      Report := Report + Joined(Lines);
  end;
  ReadCopilot;
  if CopilotState = Entered then
    CopilotResult.Caption := 'McDarg and its skills are added to GitHub Copilot.'
  else
  begin
    { Where every command succeeded and Copilot still names another address or folder, an entry
      of a workspace or another plugin stands before the user's, which its own answers show. }
    if Trim(Report) = '' then
    begin
      RunCommand(CopilotCommand, 'mcp get mcdarg', Lines);
      Report := Joined(Lines) + #13#10;
      RunCommand(CopilotCommand, 'plugin list', Lines);
      Report := Report + Joined(Lines);
    end;
    CopilotResult.Caption := 'GitHub Copilot does not show McDarg at ' + CopilotAddress + ' with its skills yet. It answered:' + #13#10 + Trim(Report);
    CopilotButton.Enabled := True;
  end;
  WizardForm.AdjustLabelHeight(CopilotResult);
end;

{ Waits up to about 30 seconds for McDarg to answer at Address. A program just installed
  can start late, such as while a virus scanner checks it, and a browser opened before it listens
  shows an error. Where it does not answer in time, the browser shows that error all the same,
  so that a failed start is seen. }
procedure WaitForAnswer(const Address: String);
var
  Request: Variant;
  Tries: Integer;
begin
  for Tries := 1 to 60 do
  begin
    try
      Request := CreateOleObject('WinHttp.WinHttpRequest.5.1');
      Request.Open('GET', Address, False);
      Request.Send('');
      Exit;
    except
      Sleep(500);
    end;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Lines: TArrayOfString;
begin
  Result := '';
  { A running McDarg holds its program file, which the installation replaces. }
  if RunProgram(CheckingProgram, 'stop-server ' + Argument(WizardDirValue), Lines) <> 0 then
    Result := 'McDarg could not be ended: ' + Message(Lines);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Lines: TArrayOfString;
  Installed, Address: String;
  ResultCode: Integer;
begin
  if CurStep <> ssPostInstall then
    Exit;
  Installed := ExpandConstant('{app}\' + ProgramFile);
  { An installation without questions keeps the setup there is. Without one, McDarg runs
    without a data folder and names the web view to every client, where the user chooses one. }
  if not WizardSilent then
    if RunProgram(Installed, 'write-setup ' + Argument(DataPage.Values[0]) + ' ' + Argument(Trim(PortPage.Values[0])), Lines) <> 0 then
      MsgBox('McDarg could not save the data folder and the port:' + #13#10#13#10 + Message(Lines), mbError, MB_OK);
  { McDarg starts now, as it will at each logon. Its working folder is its own, so that it
    holds no folder the user may want to delete, such as the one the installer ran from. }
  if not Exec(Installed, '', ExpandConstant('{app}'), SW_HIDE, ewNoWait, ResultCode) then
    MsgBox('McDarg could not be started: ' + SysErrorMessage(ResultCode), mbError, MB_OK)
  else if WizardSilent and WithoutDataFolder then
  begin
    Address := ViewAddress('');
    WaitForAnswer(Address);
    ShellExec('open', Address, '', '', SW_SHOWNORMAL, ewNoWait, ResultCode);
  end;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PageID = NoticePage.ID) and SetUpBefore;
  if (PageID <> ClaudePage.ID) and (PageID <> CopilotPage.ID) then
    Exit;
  { An installation without questions changes no other program's settings. }
  if WizardSilent then
  begin
    Result := True;
    Exit;
  end;
  ReadClients;
  if PageID = ClaudePage.ID then
    Result := ClaudeState <> ToEnter
  else
    Result := CopilotState <> ToEnter;
end;

procedure ShowClaudePage;
begin
  ClaudeButton.OnClick := @ClaudeButtonClick;
  ClaudeNote.Width := ClaudePage.SurfaceWidth;
  ClaudeNote.Caption := 'Claude Code is installed on this machine, and McDarg is not entered in it at ' + ClaudeAddress + '. ' +
    'The button adds McDarg for all your projects, as this line in a terminal does, and first removes an entry under the name mcdarg at another address:';
  WizardForm.AdjustLabelHeight(ClaudeNote);
  ClaudeLine.Top := ClaudeNote.Top + ClaudeNote.Height + ScaleY(8);
  ClaudeLine.Width := ClaudePage.SurfaceWidth;
  ClaudeLine.Text := 'claude mcp add --transport http --scope user mcdarg ' + ClaudeAddress;
  ClaudeButton.Top := ClaudeLine.Top + ClaudeLine.Height + ScaleY(12);
  ClaudeButton.Width := ScaleX(160);
  ClaudeButton.Height := ScaleY(25);
  ClaudeResult.Top := ClaudeButton.Top + ClaudeButton.Height + ScaleY(12);
  ClaudeResult.Width := ClaudePage.SurfaceWidth;
  if ClaudeResult.Caption = '' then
    ClaudeResult.Caption := 'Next goes on without it, and running this installer again offers it again.';
  WizardForm.AdjustLabelHeight(ClaudeResult);
end;

procedure ShowCopilotPage;
var
  Folder: String;
begin
  CopilotButton.OnClick := @CopilotButtonClick;
  CopilotNote.Width := CopilotPage.SurfaceWidth;
  CopilotServerLine.Width := CopilotPage.SurfaceWidth;
  CopilotPackageLine.Width := CopilotPage.SurfaceWidth;
  if CopilotCommand <> '' then
  begin
    CopilotNote.Caption := 'GitHub Copilot''s command line is installed on this machine, and McDarg is not entered in it at ' + CopilotAddress + ' with its workflows and rules as skills. ' +
      'The button adds the server and installs the skills from a marketplace in McDarg''s program folder, so that they follow each update, as these lines in PowerShell do. ' +
      'It first removes an entry under the name mcdarg at another address or from another folder. The GitHub Copilot app uses what it adds.';
    CopilotServerLine.Text := 'copilot mcp add --transport http mcdarg ' + CopilotAddress;
    { In single quotes PowerShell expands nothing of the path, such as a $ in a folder's name,
      and reads a doubled single quote as one. }
    Folder := ExpandConstant('{app}');
    StringChangeEx(Folder, '''', '''''', True);
    CopilotPackageLine.Text := 'copilot plugin marketplace add ''' + Folder + '''; copilot plugin install mcdarg@mcdarg';
  end
  else
  begin
    { The app alone brings no command the installer could run, so the page names its steps. }
    CopilotNote.Caption := 'The GitHub Copilot app is installed on this machine, without GitHub Copilot''s command line, which this installer would need to add McDarg. Add it in the app, under Customize:' + #13#10#13#10 +
      '1. Add > MCP Server..., with the name mcdarg, the type HTTP and the address in the first line below.' + #13#10 +
      '2. Add > Manage marketplaces..., with the folder in the second line as its source; then switch on the plugin mcdarg, which the marketplace adds to the plugins switched off and which brings McDarg''s workflows and rules as skills.';
    CopilotServerLine.Text := CopilotAddress;
    CopilotPackageLine.Text := ExpandConstant('{app}');
  end;
  WizardForm.AdjustLabelHeight(CopilotNote);
  CopilotServerLine.Top := CopilotNote.Top + CopilotNote.Height + ScaleY(8);
  CopilotPackageLine.Top := CopilotServerLine.Top + CopilotServerLine.Height + ScaleY(4);
  CopilotButton.Visible := CopilotCommand <> '';
  CopilotResult.Visible := CopilotCommand <> '';
  CopilotButton.Top := CopilotPackageLine.Top + CopilotPackageLine.Height + ScaleY(12);
  CopilotButton.Width := ScaleX(160);
  CopilotButton.Height := ScaleY(25);
  CopilotResult.Top := CopilotButton.Top + CopilotButton.Height + ScaleY(12);
  CopilotResult.Width := CopilotPage.SurfaceWidth;
  if CopilotResult.Caption = '' then
    CopilotResult.Caption := 'Next goes on without it, and running this installer again offers it again.';
  WizardForm.AdjustLabelHeight(CopilotResult);
end;

{ Where a client is to reach McDarg, as the last page says it, which gives the common address
  above the clients' lines. }
function Place(const Address: String): String;
begin
  if Address = McpAddress then
    Result := 'at this address'
  else
    Result := 'at its own address, ' + Address + ',';
end;

{ What the last page advises for a client that lacks McDarg at Address. For an address of its
  own, it does not send the user back to the installer: where the button removed the entry and
  could not add it again, the installer would no longer find that address and offer the common one. }
function Advice(const Address, Common: String): String;
begin
  if Address = McpAddress then
    Result := Common
  else
    Result := 'Add it at that address, since the common one can show the application more.';
end;

{ One line for each client on the last page, read anew, since the user may have added McDarg
  by the pages' buttons or in the GitHub Copilot app meanwhile. }
function ClientLines: String;
begin
  ClientsRead := True;
  ReadClaude;
  ReadCopilot;
  case ClaudeState of
    Entered: Result := 'Claude Code: McDarg is added ' + Place(ClaudeAddress) + ' for all your projects.';
    ToEnter: Result := 'Claude Code: McDarg is not added ' + Place(ClaudeAddress) + ' yet. ' + Advice(ClaudeAddress, 'Running this installer again offers to add it.');
  else
    Result := 'Claude Code: not found on this machine. Once it is installed, running this installer again offers to add McDarg to it.';
  end;
  Result := Result + #13#10#13#10;
  case CopilotState of
    Entered: Result := Result + 'GitHub Copilot: McDarg is added ' + Place(CopilotAddress) + ' with its skills.';
    ToEnter:
      if CopilotCommand <> '' then
        Result := Result + 'GitHub Copilot: McDarg is not added ' + Place(CopilotAddress) + ' with its skills. ' + Advice(CopilotAddress, 'Running this installer again offers to add it.')
      else
        Result := Result + 'GitHub Copilot: McDarg is not added ' + Place(CopilotAddress) + ' with its skills. ' + Advice(CopilotAddress, 'Running this installer again shows how to add it in the app.');
  else
    Result := Result + 'GitHub Copilot: not found on this machine. Once it is installed, running this installer again offers to add McDarg to it.';
  end;
  if CopilotApp then
    Result := Result + ' In the GitHub Copilot app, ask about your knowledge in a session under Sessions, not in a project''s chat.';
end;

procedure CurPageChanged(CurPageID: Integer);
var
  Text: String;
begin
  if CurPageID = ClaudePage.ID then
    ShowClaudePage
  else if CurPageID = CopilotPage.ID then
    ShowCopilotPage
  else if CurPageID = wpFinished then
  begin
    Text := 'McDarg is installed and was started. MCP clients on this machine reach it at ' + McpAddress + '.';
    { An installation without questions changes no other program's settings and reads none. }
    if not WizardSilent then
      Text := Text + #13#10#13#10 + ClientLines;
    WizardForm.FinishedLabel.Caption := Text;
    WizardForm.AdjustLabelHeight(WizardForm.FinishedLabel);
    StartNote.Left := WizardForm.FinishedLabel.Left;
    StartNote.Width := WizardForm.FinishedLabel.Width;
    StartNote.Top := WizardForm.FinishedLabel.Top + WizardForm.FinishedLabel.Height + ScaleY(16);
    StartNote.Caption := 'McDarg starts at each logon. Should a client not reach it, such as after a crash, the Start menu starts it again and opens its log, which records why a start failed or why McDarg crashed, as far as it could write that before it ended.';
    WizardForm.AdjustLabelHeight(StartNote);
    { The offer to open the web view, from [Run], stands below the notes rather than over them. }
    WizardForm.RunList.Top := StartNote.Top + StartNote.Height + ScaleY(16);
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Lines: TArrayOfString;
  Installed, Question: String;
begin
  if CurUninstallStep <> usUninstall then
    Exit;
  Installed := ExpandConstant('{app}\' + ProgramFile);
  { A running McDarg holds its program file, which the uninstall removes. }
  if RunProgram(Installed, 'stop-server ' + Argument(ExpandConstant('{app}')), Lines) <> 0 then
    MsgBox('McDarg could not be ended: ' + Message(Lines), mbError, MB_OK);
  { An uninstall without questions keeps the data, as one with them does by default. }
  if UninstallSilent then
    Exit;
  Question := 'Delete McDarg''s data as well?';
  if (RunProgram(Installed, 'show-setup', Lines) = 0) and (GetArrayLength(Lines) >= 1) and (Lines[0] <> '') then
    Question := 'Delete McDarg''s data in ' + Lines[0] + ' as well?';
  Question := Question + #13#10#13#10 +
    'Yes deletes the knowledge McDarg keeps there, the journal of every change included, and its setup and log. Files that are not McDarg''s stay.' + #13#10#13#10 +
    'No keeps everything for a later installation.';
  if MsgBox(Question, mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
    if (RunProgram(Installed, 'delete-data', Lines) <> 0) or (Message(Lines) <> '') then
      MsgBox(Message(Lines), mbInformation, MB_OK);
end;
