; Inno Setup 6 Script for vngpServer
#define MyAppName "vngpServer"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "vngpServer"
#define MyAppExeName "vngpServer.exe"

[Setup]
AppId={{8F8DC752-97B7-4468-B3EF-BFE368B1E001}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\vngpServer
DefaultGroupName={#MyAppName}
SetupIconFile=..\src\LocalServer\Assets\app.ico
Uninstallable=yes
CreateUninstallRegKey=yes
UninstallDisplayName={#MyAppName}
UninstallDisplayIcon={app}\{#MyAppExeName}
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\dist
OutputBaseFilename=vngpServer-Setup-{#MyAppVersion}
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern
DisableProgramGroupPage=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
; Slim WPF Application (self-contained .NET 8 win-x64 — Apache/PHP/MySQL/phpMyAdmin downloaded on-demand!)
Source: "..\dist\vngpServer-Slim\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "data\*,backups\*,htdocs\*,logs\*,temp\*,settings.json,*.pdb,createdump.exe"
; Project folder (htdocs / BillCraft_Pro) installed to user-chosen project path (default: C:\htdocs)
Source: "..\dist\vngpServer-Slim\htdocs\*"; DestDir: "{code:GetHtdocsDir}"; Flags: onlyifdoesntexist uninsneveruninstall recursesubdirs createallsubdirs skipifsourcedoesntexist
; Redistributable VC++ Runtime x64
Source: "..\downloads\vc_redist.x64.exe"; DestDir: "{tmp}"; Flags: deleteafterinstall

[Dirs]
Name: "{code:GetHtdocsDir}"; Flags: uninsneveruninstall
Name: "{app}\apache"
Name: "{app}\php"
Name: "{app}\php-versions"
Name: "{app}\mysql"
Name: "{app}\phpmyadmin"
Name: "{app}\tools"
Name: "{app}\data\mysql"
Name: "{app}\config"
Name: "{app}\logs"
Name: "{app}\temp\sessions"
Name: "{app}\temp\opcache"
Name: "{app}\backups"

[Registry]
Root: HKCU; Subkey: "Software\vngpServer"; ValueType: string; ValueName: "HtdocsDir"; ValueData: "{code:GetHtdocsDir}"; Flags: uninsdeletekey

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{tmp}\vc_redist.x64.exe"; Parameters: "/install /quiet /norestart"; StatusMsg: "Installing Microsoft Visual C++ Redistributable (x64)..."; Check: NeedsVCRedist
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[Code]
var
  HtdocsDirPage: TInputDirWizardPage;

procedure InitializeWizard();
begin
  HtdocsDirPage := CreateInputDirPage(
    wpSelectDir,
    'Select Project Folder (htdocs)',
    'Where should your website project files (htdocs) be stored?',
    'By default, htdocs is placed at the root of your Windows drive for easy file management. ' +
    'This folder is protected from accidental deletion and will only be removed when vngpServer is uninstalled.',
    False,
    'htdocs');
  HtdocsDirPage.Add('Project Folder (htdocs) Path:');
  HtdocsDirPage.Values[0] := ExpandConstant('{sd}\htdocs');
end;

function GetHtdocsDir(Param: String): String;
var
  SavedDir: String;
begin
  if (HtdocsDirPage <> nil) and (Trim(HtdocsDirPage.Values[0]) <> '') then
    Result := RemoveBackslashUnlessRoot(Trim(HtdocsDirPage.Values[0]))
  else if RegQueryStringValue(HKCU, 'Software\vngpServer', 'HtdocsDir', SavedDir) and (Trim(SavedDir) <> '') then
    Result := RemoveBackslashUnlessRoot(Trim(SavedDir))
  else
    Result := ExpandConstant('{sd}\htdocs');
end;

function EscapeJsonString(const S: String): String;
begin
  Result := S;
  StringChangeEx(Result, '\', '\\', True);
  StringChangeEx(Result, '"', '\"', True);
end;

procedure WriteInitialSettings(const AppDir, HtdocsDir: String);
var
  SettingsPath, EscapedHtdocs, JsonText: String;
begin
  SettingsPath := AddBackslash(AppDir) + 'settings.json';
  if not FileExists(SettingsPath) then
  begin
    EscapedHtdocs := EscapeJsonString(HtdocsDir);
    JsonText :=
      '{' + #13#10 +
      '  "ApachePort": 80,' + #13#10 +
      '  "ApacheSslPort": 443,' + #13#10 +
      '  "MySqlPort": 3306,' + #13#10 +
      '  "BindAddress": "127.0.0.1",' + #13#10 +
      '  "RemoteAccessEnabled": false,' + #13#10 +
      '  "HttpsEnabled": false,' + #13#10 +
      '  "ActivePhpVersion": "8.4",' + #13#10 +
      '  "SiteName": "site.vngp",' + #13#10 +
      '  "Theme": "Light",' + #13#10 +
      '  "DocumentRootRelative": "' + EscapedHtdocs + '"' + #13#10 +
      '}' + #13#10;
    SaveStringToFile(SettingsPath, JsonText, False);
  end;
end;

procedure ProtectHtdocsFolder(const DirPath: String);
var
  ResultCode: Integer;
begin
  if DirExists(DirPath) then
  begin
    // Deny DELETE on the root htdocs folder only (files inside stay fully editable)
    Exec('icacls.exe', '"' + DirPath + '" /deny "*S-1-1-0:(DE)"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  end;
end;

procedure UnprotectHtdocsFolder(const DirPath: String);
var
  ResultCode: Integer;
begin
  if DirExists(DirPath) then
  begin
    Exec('icacls.exe', '"' + DirPath + '" /remove:d "*S-1-1-0"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  HtdocsPath: String;
begin
  if CurStep = ssPostInstall then
  begin
    HtdocsPath := GetHtdocsDir('');
    WriteInitialSettings(ExpandConstant('{app}'), HtdocsPath);
    ProtectHtdocsFolder(HtdocsPath);
  end;
end;

function NeedsVCRedist(): Boolean;
var
  Major: Cardinal;
begin
  Result := True;
  if RegQueryDWordValue(HKLM, 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64', 'Installed', Major) then
  begin
    if Major = 1 then Result := False;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  HtdocsPath: String;
  DeleteUserData: Integer;
begin
  if CurUninstallStep = usUninstall then
  begin
    if RegQueryStringValue(HKCU, 'Software\vngpServer', 'HtdocsDir', HtdocsPath) and (Trim(HtdocsPath) <> '') then
      UnprotectHtdocsFolder(RemoveBackslashUnlessRoot(Trim(HtdocsPath)))
    else
      UnprotectHtdocsFolder(ExpandConstant('{sd}\htdocs'));
  end
  else if CurUninstallStep = usPostUninstall then
  begin
    if RegQueryStringValue(HKCU, 'Software\vngpServer', 'HtdocsDir', HtdocsPath) and (Trim(HtdocsPath) <> '') then
      HtdocsPath := RemoveBackslashUnlessRoot(Trim(HtdocsPath))
    else
      HtdocsPath := ExpandConstant('{sd}\htdocs');

    // Remove the protected htdocs folder only when the app itself is uninstalled
    UnprotectHtdocsFolder(HtdocsPath);
    if DirExists(HtdocsPath) then
      DelTree(HtdocsPath, True, True, True);

    DeleteUserData := MsgBox(
      'Do you also want to delete your MySQL databases (data), configuration, and backups?' #13#10 +
      'Choose NO (recommended) to keep your databases and backups safe.',
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2);
    if DeleteUserData = IDYES then
    begin
      DelTree(ExpandConstant('{app}\data'), True, True, True);
      DelTree(ExpandConstant('{app}\backups'), True, True, True);
      DelTree(ExpandConstant('{app}\config'), True, True, True);
      DelTree(ExpandConstant('{app}\logs'), True, True, True);
      DelTree(ExpandConstant('{app}\temp'), True, True, True);
      DeleteFile(ExpandConstant('{app}\settings.json'));
    end;
  end;
end;
