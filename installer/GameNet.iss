#ifndef SourceRoot
  #define SourceRoot ".."
#endif
#ifndef PublishRoot
  #define PublishRoot "..\artifacts\publish"
#endif
#ifndef PostgreSqlInstallerPath
  #define PostgreSqlInstallerPath "..\artifacts\dependencies\postgresql-17.12-4-windows-x64.exe"
#endif
#ifndef PostgreSqlChecksumPath
  #define PostgreSqlChecksumPath "..\artifacts\dependencies\postgresql-17.12-4-windows-x64.exe.sha256"
#endif
#ifndef OutputRoot
  #define OutputRoot "..\artifacts\installer"
#endif
#define AppVersion "0.1.0"
[Setup]
AppId={{8F9D0A42-0F63-4CE8-A6A4-3A4B61B4D6F1}
AppName=GameNet Accounts
AppVersion={#AppVersion}
AppPublisher=GameNet
DefaultDirName={autopf}\GameNet
DefaultGroupName=GameNet Accounts
DisableProgramGroupPage=yes
OutputDir={#OutputRoot}
OutputBaseFilename=GameNet-Accounts-Setup
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
PrivilegesRequired=admin
WizardStyle=modern
Compression=lzma2/ultra64
SolidCompression=yes
CloseApplications=yes
RestartApplications=no
SetupLogging=yes
UninstallDisplayName=GameNet Accounts
Uninstallable=yes
VersionInfoCompany=GameNet
VersionInfoDescription=Offline GameNet Accounts installer
VersionInfoProductName=GameNet Accounts
VersionInfoProductVersion={#AppVersion}
[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
[Files]
Source: "{#PublishRoot}\Server\*"; DestDir: "{app}\payload\Server"; Flags: ignoreversion recursesubdirs createallsubdirs; Check: IsServerRole
Source: "{#PublishRoot}\Admin\*"; DestDir: "{app}\payload\Admin"; Flags: ignoreversion recursesubdirs createallsubdirs; Check: IsServerRole
Source: "{#PublishRoot}\Client\*"; DestDir: "{app}\payload\Client"; Flags: ignoreversion recursesubdirs createallsubdirs; Check: IsClientRole
Source: "{#SourceRoot}\scripts\install.ps1"; DestDir: "{app}\_setup"; Flags: ignoreversion
Source: "{#SourceRoot}\scripts\uninstall.ps1"; DestDir: "{app}\_setup"; Flags: ignoreversion
Source: "{#SourceRoot}\scripts\setup-server.ps1"; DestDir: "{app}\_setup"; Flags: ignoreversion; Check: IsServerRole
Source: "{#SourceRoot}\scripts\setup-client.ps1"; DestDir: "{app}\_setup"; Flags: ignoreversion; Check: IsClientRole
Source: "{#SourceRoot}\scripts\setup-lan-certificate.ps1"; DestDir: "{app}\_setup"; Flags: ignoreversion; Check: IsServerRole
Source: "{#PostgreSqlInstallerPath}"; DestDir: "{app}\_setup"; DestName: "postgresql-17.12-4-windows-x64.exe"; Flags: ignoreversion; Check: IsServerRole
Source: "{#PostgreSqlChecksumPath}"; DestDir: "{app}\_setup"; DestName: "postgresql-17.12-4-windows-x64.exe.sha256"; Flags: ignoreversion; Check: IsServerRole
[Run]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File ""{app}\_setup\setup-server.ps1"" -PostgreSqlInstallerPath ""{app}\_setup\postgresql-17.12-4-windows-x64.exe"" -PostgreSqlSha256Path ""{app}\_setup\postgresql-17.12-4-windows-x64.exe.sha256"" -PublishRoot ""{app}\payload"" -InstallRoot ""{app}"" -LanIpAddress ""{code:GetServerIp}"""; WorkingDir: "{app}\_setup"; StatusMsg: "در حال نصب سرور، پایگاه‌داده و پنل مدیریت..."; Flags: runhidden waituntilterminated; Check: IsServerRole
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File ""{app}\_setup\setup-client.ps1"" -ServerBaseUrl ""{code:GetClientBaseUrl}"" -CertificateSha256 ""{code:GetClientPin}"" -InstallRoot ""{app}"""; WorkingDir: "{app}\_setup"; StatusMsg: "در حال نصب و تنظیم کلاینت..."; Flags: runhidden waituntilterminated; Check: IsClientRole
[UninstallRun]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File ""{app}\_setup\uninstall.ps1"" -Role All -InstallRoot ""{app}"""; WorkingDir: "{app}\_setup"; Flags: runhidden waituntilterminated
[UninstallDelete]
Type: files; Name: "{app}\ServerConnection.txt"
[Code]
var
 RolePage:TInputOptionWizardPage;
 ServerPage:TInputQueryWizardPage;
 ClientPage:TInputQueryWizardPage;
function IsServerRole:Boolean;
begin Result:=RolePage.SelectedValueIndex=0;end;
function IsClientRole:Boolean;
begin Result:=RolePage.SelectedValueIndex=1;end;
procedure InitializeWizard;
begin
 RolePage:=CreateInputOptionPage(wpSelectDir,'نوع نصب GameNet','نقش این کامپیوتر را انتخاب کن',
  'روی کامپیوتر مدیر، «سرور و ادمین» را انتخاب کن. روی هر کامپیوتر مشتری، «کلاینت» را انتخاب کن.',True,False);
 RolePage.Add('سرور و ادمین');RolePage.Add('کلاینت');RolePage.SelectedValueIndex:=0;
 ServerPage:=CreateInputQueryPage(RolePage.ID,'تنظیم شبکه سرور','آدرس شبکه داخلی این کامپیوتر را وارد کن',
  'این آدرس باید IP خصوصی ثابت کامپیوتر مدیر باشد؛ نمونه: 192.168.0.9');
 ServerPage.Add('IP سرور (IPv4 خصوصی):',False);ServerPage.Values[0]:='192.168.0.9';
 ClientPage:=CreateInputQueryPage(ServerPage.ID,'اتصال به سرور مدیر',
  'اطلاعات اتصال را از فایل GameNet Client Connection.txt روی دسکتاپ کامپیوتر مدیر وارد کن',
  'نشانی سرور و اثر انگشت SHA-256 باید دقیقاً با اطلاعات کامپیوتر مدیر مطابقت داشته باشند.');
 ClientPage.Add('نشانی سرور:',False);ClientPage.Add('اثر انگشت گواهی SHA-256:',False);
 ClientPage.Values[0]:='https://192.168.0.9:5081';
end;
function ShouldSkipPage(PageID:Integer):Boolean;
begin Result:=False;if PageID=ServerPage.ID then Result:=not IsServerRole;if PageID=ClientPage.ID then Result:=not IsClientRole;end;
function GetServerIp(Param:String):String;
begin Result:=Trim(ServerPage.Values[0]);end;
function GetClientBaseUrl(Param:String):String;
begin Result:=Trim(ClientPage.Values[0]);end;
function GetClientPin(Param:String):String;
begin Result:=Trim(ClientPage.Values[1]);end;
function NextButtonClick(CurPageID:Integer):Boolean;
begin
 Result:=True;
 if CurPageID=ServerPage.ID then if Trim(ServerPage.Values[0])='' then begin MsgBox('IP سرور را وارد کن.',mbError,MB_OK);Result:=False;end;
 if CurPageID=ClientPage.ID then begin
  if Pos('https://',Lowercase(Trim(ClientPage.Values[0])))<>1 then begin MsgBox('نشانی سرور باید با https:// شروع شود.',mbError,MB_OK);Result:=False;end
  else if Length(Trim(ClientPage.Values[1]))<>64 then begin MsgBox('اثر انگشت SHA-256 باید ۶۴ نویسه باشد.',mbError,MB_OK);Result:=False;end;
 end;
end;
function PrepareToInstall(var NeedsRestart:Boolean):String;
var Code:Integer;Args:String;
begin
 Result:='';
 Args:='-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command '+
  '"$s=Get-Service -Name ''GameNetAccountsServer'' -ErrorAction SilentlyContinue; if($null -ne $s){Stop-Service -Name ''GameNetAccountsServer'' -Force; $s=Get-Service -Name ''GameNetAccountsServer''; $s.WaitForStatus(''Stopped'',[TimeSpan]::FromSeconds(30))}"';
 if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),Args,'',SW_HIDE,ewWaitUntilTerminated,Code) then
  Result:='نتوانستم سرویس قبلی GameNet را برای ارتقا متوقف کنم.'
 else if Code<>0 then Result:='سرویس قبلی GameNet متوقف نشد؛ برای جلوگیری از خرابی نصب ادامه پیدا نمی‌کند.';
end;
procedure CurStepChanged(CurStep:TSetupStep);
var ConnectionInfo:String;
begin
 if(CurStep=ssDone)and IsServerRole then if LoadStringFromFile(ExpandConstant('{app}\ServerConnection.txt'),ConnectionInfo) then
  MsgBox('نصب سرور و ادمین کامل شد.'+#13#10+#13#10+'اطلاعات اتصال کلاینت روی دسکتاپ ذخیره شده است:'+#13#10+#13#10+ConnectionInfo,mbInformation,MB_OK);
 if(CurStep=ssDone)and IsClientRole then MsgBox('نصب کلاینت کامل شد. پس از ثبت این کامپیوتر توسط مدیر، سرویس‌های مجاز نمایش داده می‌شوند.',mbInformation,MB_OK);
end;
