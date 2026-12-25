[CmdletBinding()]
param(
 [Parameter(Mandatory=$true)][string]$PostgreSqlInstallerPath,
 [Parameter(Mandatory=$true)][string]$PostgreSqlSha256Path,
 [Parameter(Mandatory=$true)][string]$PublishRoot,
 [string]$InstallRoot="$env:ProgramFiles\GameNet",
 [string]$LanIpAddress="192.168.0.9"
)
$ErrorActionPreference="Stop"
$script:SetupLogPath=$null
try {
 $logDirectory=Join-Path $env:ProgramData "GameNet\Logs"
 New-Item -ItemType Directory -Path $logDirectory -Force|Out-Null
 $script:SetupLogPath=Join-Path $logDirectory "server-install.log"
 $logStart=(Get-Date).ToString("u") + " Starting server/admin setup." + [Environment]::NewLine
 [IO.File]::AppendAllText($script:SetupLogPath,$logStart,(New-Object Text.UTF8Encoding($false)))
} catch {
 Write-Warning ("Could not initialize GameNet setup log: " + $_.Exception.Message)
}
function Write-SetupLog([string]$Message) {
 if(-not [string]::IsNullOrWhiteSpace($script:SetupLogPath)) {
  try {
   $entry=(Get-Date).ToString("u") + " " + $Message + [Environment]::NewLine
   [IO.File]::AppendAllText($script:SetupLogPath,$entry,(New-Object Text.UTF8Encoding($false)))
  } catch {}
 }
}
function Assert-Admin {
 $p=New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
 if(-not $p.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw "Setup must run as Administrator."}
}
function New-RandomPassword {
 $data=New-Object byte[] 32
 $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
 try {$rng.GetBytes($data);return [Convert]::ToBase64String($data).TrimEnd('=').Replace('+','A').Replace('/','B')}
 finally {[Array]::Clear($data,0,$data.Length);$rng.Dispose()}
}
function Save-DpapiConnection([string]$Value) {
 Add-Type -AssemblyName System.Security
 $dir=Join-Path $env:ProgramData "GameNet\Secrets"
 New-Item -ItemType Directory -Path $dir -Force|Out-Null
 & icacls.exe $dir /inheritance:r /grant:r "*S-1-5-18:(OI)(CI)(F)" "*S-1-5-32-544:(OI)(CI)(F)"|Out-Null
 if($LASTEXITCODE -ne 0){throw "Could not secure the database secret directory."}
 $path=Join-Path $dir "postgres.connection.dpapi";$temp="$path.new"
 $plain=[Text.Encoding]::UTF8.GetBytes($Value)
 $entropyText=[Text.Encoding]::UTF8.GetBytes("GameNet.Accounts.Server.PostgreSqlConnection.v1")
 $sha=[Security.Cryptography.SHA256]::Create();$entropy=$null;$protected=$null
 try {
  $entropy=$sha.ComputeHash($entropyText)
  $protected=[Security.Cryptography.ProtectedData]::Protect($plain,$entropy,[Security.Cryptography.DataProtectionScope]::LocalMachine)
  [IO.File]::WriteAllBytes($temp,$protected)
  & icacls.exe $temp /inheritance:r /grant:r "*S-1-5-18:(F)" "*S-1-5-32-544:(F)"|Out-Null
  if($LASTEXITCODE -ne 0){throw "Could not secure the database secret file."}
  Move-Item -LiteralPath $temp -Destination $path -Force
 } finally {
  if(Test-Path -LiteralPath $temp){Remove-Item -LiteralPath $temp -Force -ErrorAction SilentlyContinue}
  [Array]::Clear($plain,0,$plain.Length);[Array]::Clear($entropyText,0,$entropyText.Length)
  if($entropy){[Array]::Clear($entropy,0,$entropy.Length)}
  if($protected){[Array]::Clear($protected,0,$protected.Length)}
  $sha.Dispose()
 }
}
function Test-PortFree([int]$Port) {
 $listener=$null
 try {$listener=New-Object Net.Sockets.TcpListener([Net.IPAddress]::Loopback,$Port);$listener.Start();return $true}
 catch {return $false}
 finally {if($null -ne $listener){$listener.Stop()}}
}
function Install-Database([string]$InstallerPath) {
 $secret=Join-Path $env:ProgramData "GameNet\Secrets\postgres.connection.dpapi"
 if(Test-Path -LiteralPath $secret -PathType Leaf){Write-Host "Existing database connection is preserved.";return}
 if(Get-Service -Name "GameNetPostgreSQL17" -ErrorAction SilentlyContinue){throw "GameNet PostgreSQL service exists but its protected connection file is missing. Setup stopped to protect data."}
 if(-not(Test-Path -LiteralPath $InstallerPath -PathType Leaf)){throw "Bundled PostgreSQL installer is missing."}
 if(-not(Test-Path -LiteralPath $PostgreSqlSha256Path -PathType Leaf)){throw "PostgreSQL checksum manifest is missing from Setup."}
 $expected=(Get-Content -LiteralPath $PostgreSqlSha256Path -Raw).Trim().ToUpperInvariant()
 if($expected -notmatch "^[0-9A-F]{64}$"){throw "PostgreSQL checksum manifest is invalid."}
 $actual=(Get-FileHash -LiteralPath $InstallerPath -Algorithm SHA256).Hash.ToUpperInvariant()
 if($actual -ne $expected){throw "PostgreSQL installer SHA-256 verification failed."}
 $sig=Get-AuthenticodeSignature -FilePath $InstallerPath
 if($sig.Status -ne [Management.Automation.SignatureStatus]::Valid -or $sig.SignerCertificate.Subject -notmatch "EnterpriseDB"){throw "PostgreSQL installer signature is not valid."}
 $port=5432
 while($port -le 5440 -and -not(Test-PortFree $port)){$port++}
 if($port -gt 5440){throw "No free local PostgreSQL port was found in 5432-5440."}
 $tempRoot=Join-Path $env:ProgramData ("GameNet\SetupTemp\"+[Guid]::NewGuid().ToString("N"))
 New-Item -ItemType Directory -Path $tempRoot -Force|Out-Null
 & icacls.exe $tempRoot /inheritance:r /grant:r "*S-1-5-18:(OI)(CI)(F)" "*S-1-5-32-544:(OI)(CI)(F)"|Out-Null
 if($LASTEXITCODE -ne 0){throw "Could not secure temporary database setup files."}
 $superPassword=New-RandomPassword;$appPassword=New-RandomPassword
 $optionsPath=Join-Path $tempRoot "postgresql-options.ini";$sqlPath=Join-Path $tempRoot "initialize.sql"
 $pgPrefix=Join-Path $env:ProgramFiles "PostgreSQL\17";$oldPgPassword=$env:PGPASSWORD
 try {
  $pgData=Join-Path $env:ProgramData "GameNet\PostgreSQL17\data"
  New-Item -ItemType Directory -Path (Split-Path -Parent $pgData) -Force|Out-Null
  $options=@("mode=unattended","unattendedmodeui=minimal","superaccount=postgres","superpassword=$superPassword","prefix=$pgPrefix","datadir=$pgData","serverport=$port","servicename=GameNetPostgreSQL17","disable-components=pgAdmin,stackbuilder","enable_acledit=1","install_runtimes=1","create_shortcuts=0")
  [IO.File]::WriteAllLines($optionsPath,$options,(New-Object Text.UTF8Encoding($false)))
  $installerArgs='--mode unattended --unattendedmodeui minimal --optionfile "'+$optionsPath+'"'
  $proc=Start-Process -FilePath $InstallerPath -ArgumentList $installerArgs -Wait -PassThru -WindowStyle Hidden
  if($proc.ExitCode -ne 0){throw "PostgreSQL installation failed with exit code $($proc.ExitCode)."}
  $service=$null
  for($i=0;$i -lt 60;$i++){$service=Get-Service -Name "GameNetPostgreSQL17" -ErrorAction SilentlyContinue;if($null -ne $service -and $service.Status -eq "Running"){break};Start-Sleep -Seconds 2}
  if($null -eq $service -or $service.Status -ne "Running"){throw "PostgreSQL service did not start."}
  # PostgreSQL is a local-only dependency. Keep the listener off the LAN.
  $pgConfig=Join-Path $pgData "postgresql.conf"
  if(-not(Test-Path -LiteralPath $pgConfig -PathType Leaf)){throw "PostgreSQL configuration file was not created."}
  $configText=[IO.File]::ReadAllText($pgConfig)
  if($configText -match "(?m)^[ \t]*#?[ \t]*listen_addresses[ \t]*="){
   $configText=[regex]::Replace($configText,"(?m)^[ \t]*#?[ \t]*listen_addresses[ \t]*=.*$","listen_addresses = 'localhost'")
  }else{
   $configText += [Environment]::NewLine + "listen_addresses = 'localhost'" + [Environment]::NewLine
  }
  [IO.File]::WriteAllText($pgConfig,$configText,(New-Object Text.UTF8Encoding($false)))
  Restart-Service -Name "GameNetPostgreSQL17" -Force
  $service=Get-Service -Name "GameNetPostgreSQL17"
  $service.WaitForStatus([System.ServiceProcess.ServiceControllerStatus]::Running,[TimeSpan]::FromSeconds(60))
  $psql=Join-Path $pgPrefix "bin\psql.exe"
  if(-not(Test-Path -LiteralPath $psql -PathType Leaf)){throw "PostgreSQL command-line tools were not installed."}
  $sql=@("CREATE ROLE gamenet_accounts_app LOGIN PASSWORD '$appPassword';","CREATE DATABASE gamenet_accounts OWNER gamenet_accounts_app ENCODING 'UTF8';")
  [IO.File]::WriteAllLines($sqlPath,$sql,(New-Object Text.UTF8Encoding($false)))
  $env:PGPASSWORD=$superPassword;$created=$false
  for($i=0;$i -lt 30;$i++){& $psql -w -h 127.0.0.1 -p $port -U postgres -d postgres -v ON_ERROR_STOP=1 -f $sqlPath 2>$null|Out-Null;if($LASTEXITCODE -eq 0){$created=$true;break};Start-Sleep -Seconds 2}
  if(-not $created){throw "GameNet database and role could not be created."}
  $connection="Host=127.0.0.1;Port=$port;Database=gamenet_accounts;Username=gamenet_accounts_app;Password=$appPassword;Pooling=true;Timeout=15;Command Timeout=30"
  Save-DpapiConnection $connection
 } finally {
  if($null -eq $oldPgPassword){Remove-Item Env:\PGPASSWORD -ErrorAction SilentlyContinue}else{$env:PGPASSWORD=$oldPgPassword}
  if(Test-Path -LiteralPath $tempRoot){Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue}
  $superPassword=$null;$appPassword=$null
 }
}
Assert-Admin
Write-SetupLog ("InstallRoot={0}; PublishRoot={1}; LAN IP={2}" -f $InstallRoot,$PublishRoot,$LanIpAddress)
$ip=$null
if(-not[Net.IPAddress]::TryParse($LanIpAddress,[ref]$ip) -or $ip.AddressFamily -ne [Net.Sockets.AddressFamily]::InterNetwork){throw "Server address must be a valid private IPv4 address."}
$b=$ip.GetAddressBytes()
$private=($b[0] -eq 10)-or($b[0] -eq 172 -and $b[1] -ge 16 -and $b[1] -le 31)-or($b[0] -eq 192 -and $b[1] -eq 168)-or($b[0] -eq 169 -and $b[1] -eq 254)
if(-not $private){throw "Server address must be a private LAN address."}
foreach($required in @((Join-Path $PublishRoot "Server\GameNet.Accounts.Server.exe"),(Join-Path $PublishRoot "Admin\GameNet.Accounts.Admin.exe"))){if(-not(Test-Path -LiteralPath $required -PathType Leaf)){throw "A required Server/Admin publish file is missing."}}
Install-Database $PostgreSqlInstallerPath
if (Test-Path -LiteralPath $PostgreSqlInstallerPath) { Remove-Item -LiteralPath $PostgreSqlInstallerPath -Force }
if (Test-Path -LiteralPath $PostgreSqlSha256Path) { Remove-Item -LiteralPath $PostgreSqlSha256Path -Force }
$installer=Join-Path $PSScriptRoot "install.ps1";$tls=Join-Path $PSScriptRoot "setup-lan-certificate.ps1"
if(-not(Test-Path -LiteralPath $installer)-or-not(Test-Path -LiteralPath $tls)){throw "An internal setup script is missing."}
$serverExe=Join-Path $InstallRoot "Server\GameNet.Accounts.Server.exe"
$adminExe=Join-Path $InstallRoot "Admin\GameNet.Accounts.Admin.exe"
Write-SetupLog ("Installing Server from {0} to {1}" -f (Join-Path $PublishRoot "Server"),$serverExe)
try {
 & $installer -Role Server -PublishDirectory (Join-Path $PublishRoot "Server") -InstallRoot $InstallRoot
} catch {
 Write-SetupLog ("Server installation failed: " + $_.Exception.ToString())
 throw
}
if(-not(Test-Path -LiteralPath $serverExe -PathType Leaf)){Write-SetupLog ("Missing installed Server executable: " + $serverExe);throw "Server install returned, but the executable is missing: $serverExe"}
$serverService=Get-Service -Name "GameNetAccountsServer" -ErrorAction SilentlyContinue
if($null -eq $serverService -or $serverService.Status -ne "Running"){Write-SetupLog "GameNetAccountsServer is not Running after Server install.";throw "The GameNet Accounts Server service is not running."}
Write-SetupLog ("Server installed and running: " + $serverExe)

Write-SetupLog ("Installing Admin from {0} to {1}" -f (Join-Path $PublishRoot "Admin"),$adminExe)
try {
 & $installer -Role Admin -PublishDirectory (Join-Path $PublishRoot "Admin") -InstallRoot $InstallRoot
} catch {
 Write-SetupLog ("Admin installation failed: " + $_.Exception.ToString())
 throw
}
if(-not(Test-Path -LiteralPath $adminExe -PathType Leaf)){Write-SetupLog ("Missing installed Admin executable: " + $adminExe);throw "Admin install returned, but the executable is missing: $adminExe"}
$desktopFolder=[Environment]::GetFolderPath([Environment+SpecialFolder]::CommonDesktopDirectory)
if([string]::IsNullOrWhiteSpace($desktopFolder)){$desktopFolder=[Environment]::GetFolderPath([Environment+SpecialFolder]::Desktop)}
if(-not[string]::IsNullOrWhiteSpace($desktopFolder)){
 $managerShortcut=Join-Path $desktopFolder "GameNet Manager.lnk"
 if(-not(Test-Path -LiteralPath $managerShortcut -PathType Leaf)){Write-SetupLog ("Missing Manager shortcut: " + $managerShortcut);throw "Admin executable is installed, but the desktop shortcut is missing: $managerShortcut"}
}
Write-SetupLog ("Admin installed and shortcut verified: " + $adminExe)
& $tls -LanIpAddress $LanIpAddress
$certPath=Join-Path $env:ProgramData "GameNet\Certificates\GameNetServer.cer"
if(-not(Test-Path -LiteralPath $certPath -PathType Leaf)){throw "TLS server certificate was not created."}
$cert=New-Object Security.Cryptography.X509Certificates.X509Certificate2($certPath)
try{$pin=$cert.GetCertHashString([Security.Cryptography.HashAlgorithmName]::SHA256).ToUpperInvariant()}finally{$cert.Dispose()}
$baseUrl="https://"+$LanIpAddress+":5081"
$info="Server.BaseUrl="+$baseUrl+[Environment]::NewLine+"Server.CertificateSha256="+$pin+[Environment]::NewLine
[IO.File]::WriteAllText((Join-Path $InstallRoot "ServerConnection.txt"),$info,(New-Object Text.UTF8Encoding($false)))
$desktop=[Environment]::GetFolderPath([Environment+SpecialFolder]::CommonDesktopDirectory)
if([string]::IsNullOrWhiteSpace($desktop)){$desktop=[Environment]::GetFolderPath([Environment+SpecialFolder]::Desktop)}
if(-not[string]::IsNullOrWhiteSpace($desktop)){[IO.File]::WriteAllText((Join-Path $desktop "GameNet Client Connection.txt"),$info,(New-Object Text.UTF8Encoding($false)))}
$ready=$false
for($i=0;$i -lt 30;$i++){try{$r=Invoke-RestMethod -Uri "http://127.0.0.1:5080/health/ready" -TimeoutSec 5;if($r.Status -eq "ready"){$ready=$true;break}}catch{};Start-Sleep -Seconds 2}
if(-not $ready){throw "Server installed, but database readiness check failed."}
if(Test-Path -LiteralPath $PublishRoot){
 Remove-Item -LiteralPath $PublishRoot -Recurse -Force
 if(Test-Path -LiteralPath $PublishRoot){Write-SetupLog ("Publish staging folder remains after cleanup: " + $PublishRoot);throw "Temporary payload folder could not be removed: $PublishRoot"}
}
if(-not(Test-Path -LiteralPath $serverExe -PathType Leaf)){Write-SetupLog ("Final verification failed; Server executable missing: " + $serverExe);throw "Final verification failed: Server executable is missing."}
if(-not(Test-Path -LiteralPath $adminExe -PathType Leaf)){Write-SetupLog ("Final verification failed; Admin executable missing: " + $adminExe);throw "Final verification failed: Admin executable is missing."}
Write-SetupLog "Server/Admin installation and final file checks completed successfully."
Write-Host "GameNet Server and Admin are installed. Client connection details are on the desktop." -ForegroundColor Green
