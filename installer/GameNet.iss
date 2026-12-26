#ifndef SourceRoot
  #define SourceRoot ".."
#endif
#ifndef PublishRoot
  #define PublishRoot "..\artifacts\publish"
#endif
#ifndef PostgreSqlArchivePath
  #define PostgreSqlArchivePath "..\artifacts\dependencies\postgresql-17.12-4-windows-x64-binaries.zip"
#endif
#ifndef PostgreSqlChecksumPath
  #define PostgreSqlChecksumPath "..\artifacts\dependencies\postgresql-17.12-4-windows-x64-binaries.zip.sha256"
#endif
#ifndef VcRedistPath
  #define VcRedistPath "..\\artifacts\\dependencies\\VC_redist.x64-14.44.35211.exe"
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
Source: "{#PublishRoot}\LauncherInspector\*"; DestDir: "{app}\LauncherInspector"; Flags: ignoreversion recursesubdirs createallsubdirs; Check: IsServerRole
Source: "{#SourceRoot}\scripts\install.ps1"; DestDir: "{app}\_setup"; Flags: ignoreversion
Source: "{#SourceRoot}\scripts\uninstall.ps1"; DestDir: "{app}\_setup"; Flags: ignoreversion
Source: "{#SourceRoot}\scripts\setup-server.ps1"; DestDir: "{app}\_setup"; Flags: ignoreversion; Check: IsServerRole
Source: "{#SourceRoot}\scripts\setup-postgresql.ps1"; DestDir: "{app}\_setup"; Flags: ignoreversion; Check: IsServerRole
Source: "{#SourceRoot}\scripts\setup-client.ps1"; DestDir: "{app}\_setup"; Flags: ignoreversion; Check: IsClientRole
Source: "{#SourceRoot}\scripts\new-gamenet-kiosk-user.ps1"; DestDir: "{app}\_setup"; Flags: ignoreversion; Check: IsClientRole
Source: "{#SourceRoot}\scripts\new-assigned-access-config.ps1"; DestDir: "{app}\_setup"; Flags: ignoreversion; Check: IsClientRole
Source: "{#SourceRoot}\scripts\set-gamenet-assigned-access.ps1"; DestDir: "{app}\_setup"; Flags: ignoreversion; Check: IsClientRole
Source: "{#SourceRoot}\scripts\recover-gamenet-kiosk.ps1"; DestDir: "{app}\_setup"; Flags: ignoreversion; Check: IsClientRole
Source: "{#SourceRoot}\scripts\setup-lan-certificate.ps1"; DestDir: "{app}\_setup"; Flags: ignoreversion; Check: IsServerRole
Source: "{#SourceRoot}\scripts\stop-existing-service.ps1"; Flags: dontcopy
Source: "{#PostgreSqlArchivePath}"; DestDir: "{app}\_setup"; DestName: "postgresql-17.12-4-windows-x64-binaries.zip"; Flags: ignoreversion; Check: IsServerRole
Source: "{#PostgreSqlChecksumPath}"; DestDir: "{app}\_setup"; DestName: "postgresql-17.12-4-windows-x64-binaries.zip.sha256"; Flags: ignoreversion; Check: IsServerRole
Source: "{#VcRedistPath}"; DestDir: "{app}\_setup"; DestName: "vc_redist.x64.exe"; Flags: ignoreversion; Check: IsServerRole
[Icons]
Name: "{group}\Launcher Inspector"; Filename: "{app}\LauncherInspector\GameNet.Accounts.LauncherInspector.exe"; Check: IsServerRole
Name: "{group}\GameNet Kiosk Recovery (Administrator)"; Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoLogo -NoProfile -ExecutionPolicy Bypass -File ""{app}\_setup\recover-gamenet-kiosk.ps1"""; WorkingDir: "{app}\_setup"; Check: IsClientRole

[UninstallDelete]
Type: files; Name: "{app}\ServerConnection.txt"
[Code]
var
 RolePage:TInputOptionWizardPage;
 ServerPage:TInputQueryWizardPage;
 ClientPage:TInputQueryWizardPage;
 ServerSetupSucceeded:Boolean;
 ClientSetupSucceeded:Boolean;
function IsServerRole:Boolean;
begin Result:=RolePage.SelectedValueIndex=0;end;
function IsClientRole:Boolean;
begin Result:=RolePage.SelectedValueIndex=1;end;
procedure InitializeWizard;
begin
 ServerSetupSucceeded:=False;ClientSetupSucceeded:=False;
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
var
  Code:Integer;
  Args:String;
  ScriptPath:String;
begin
  Result:='';
  if IsServerRole then
  begin
    ExtractTemporaryFile('stop-existing-service.ps1');
    ScriptPath:=ExpandConstant('{tmp}\stop-existing-service.ps1');
    Args:=
      '-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass '+
      '-File "'+ScriptPath+'" -ServiceName "GameNetAccountsServer" -TimeoutSeconds 60';
    if not Exec(
      ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
      Args,
      ExpandConstant('{tmp}'),
      SW_HIDE,
      ewWaitUntilTerminated,
      Code) then
      Result:='اجرای بررسی سرویس قبلی GameNet ممکن نشد.'
    else if Code<>0 then
      Result:='سرویس قبلی GameNet متوقف نشد؛ برای جلوگیری از خرابی نصب ادامه پیدا نمی‌کند. کد خطا: '+IntToStr(Code);
  end;
end;
procedure RunPowerShell(const Arguments, OperationName: String);
var
  ResultCode: Integer;
begin
  if not Exec(
    ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    Arguments,
    ExpandConstant('{app}\_setup'),
    SW_HIDE,
    ewWaitUntilTerminated,
    ResultCode) then
  begin
    RaiseException('اجرای مرحله ' + OperationName + ' ممکن نشد. کد خطا: ' + IntToStr(ResultCode));
  end;

  if ResultCode <> 0 then
  begin
    RaiseException('مرحله ' + OperationName + ' ناموفق بود. کد خطا: ' + IntToStr(ResultCode) +
      '. گزارش نصب را بررسی کن و Setup را دوباره اجرا کن.');
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Arguments: String;
begin
  if CurStep = ssPostInstall then
  begin
    if IsServerRole then
    begin
      Arguments :=
        '-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass ' +
        '-File "' + ExpandConstant('{app}\_setup\setup-server.ps1') + '" ' +
        '-PostgreSqlArchivePath "' + ExpandConstant('{app}\_setup\postgresql-17.12-4-windows-x64-binaries.zip') + '" ' +
        '-PostgreSqlSha256Path "' + ExpandConstant('{app}\_setup\postgresql-17.12-4-windows-x64-binaries.zip.sha256') + '" ' +
        '-VcRedistPath "' + ExpandConstant('{app}\_setup\vc_redist.x64.exe') + '" '+
        '-PublishRoot "' + ExpandConstant('{app}\payload') + '" ' +
        '-InstallRoot "' + ExpandConstant('{app}') + '" ' +
        '-LanIpAddress "' + GetServerIp('') + '"';
      RunPowerShell(Arguments, 'نصب سرور و ادمین');
      ServerSetupSucceeded:=True;
    end
    else if IsClientRole then
    begin
      Arguments :=
        '-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass ' +
        '-File "' + ExpandConstant('{app}\_setup\setup-client.ps1') + '" ' +
        '-ServerBaseUrl "' + GetClientBaseUrl('') + '" ' +
        '-CertificateSha256 "' + GetClientPin('') + '" ' +
        '-InstallRoot "' + ExpandConstant('{app}') + '"';
      RunPowerShell(Arguments, 'نصب کلاینت');
      ClientSetupSucceeded:=True;
    end;
  end;

  if CurStep = ssDone then
  begin
    if IsServerRole then
    begin
      if ServerSetupSucceeded then
        MsgBox(
          'نصب سرور و ادمین کامل شد.' + #13#10 + #13#10 +
          'اطلاعات اتصال کلاینت در فایل GameNet Client Connection.txt روی دسکتاپ ذخیره شده است.',
          mbInformation,
          MB_OK)
      else
        MsgBox(
          'نصب سرور و ادمین کامل نشد.' + #13#10 + #13#10 +
          'برنامه را آماده و نصب‌شده فرض نکن. گزارش را در مسیر زیر بررسی کن:' + #13#10 +
          'C:\ProgramData\GameNet\Logs\server-install.log',
          mbError,
          MB_OK);
    end
    else if IsClientRole then
    begin
      if ClientSetupSucceeded then
        MsgBox(
          'نصب کلاینت کامل شد. پس از ثبت این کامپیوتر توسط مدیر، سرویس‌های مجاز نمایش داده می‌شوند.',
          mbInformation,
          MB_OK)
      else
        MsgBox(
          'نصب کلاینت کامل نشد. گزارش را در C:\ProgramData\GameNet\Logs\client-install.log بررسی کن.',
          mbError,
          MB_OK);
    end;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ResultCode: Integer;
  Executed: Boolean;
  Arguments: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    Arguments :=
      '-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass ' +
      '-File "' + ExpandConstant('{app}\_setup\uninstall.ps1') + '" ' +
      '-Role All -InstallRoot "' + ExpandConstant('{app}') + '"';

    Executed := Exec(
      ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
      Arguments,
      ExpandConstant('{app}\_setup'),
      SW_HIDE,
      ewWaitUntilTerminated,
      ResultCode);

    if (not Executed) or (ResultCode <> 0) then
    begin
      MsgBox(
        'حذف برنامه کامل نشد، بنابراین فایل‌های برنامه حذف نخواهند شد. ' +
        'پایگاه‌داده و نسخه‌های پشتیبان دست‌نخورده می‌مانند. ' +
        'کد خطا: ' + IntToStr(ResultCode),
        mbError,
        MB_OK);
      Abort;
    end;
  end;
end;
