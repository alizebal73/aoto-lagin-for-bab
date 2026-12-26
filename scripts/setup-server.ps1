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
function Save-DpapiBootstrap([string]$Value,[string]$Path) {
 Add-Type -AssemblyName System.Security
 $dir=Split-Path -Parent $Path
 New-Item -ItemType Directory -Path $dir -Force|Out-Null
 & icacls.exe $dir /inheritance:r /grant:r "*S-1-5-18:(OI)(CI)(F)" "*S-1-5-32-544:(OI)(CI)(F)"|Out-Null
 if($LASTEXITCODE -ne 0){throw "Could not secure the PostgreSQL bootstrap secret directory."}
 $plain=[Text.Encoding]::UTF8.GetBytes($Value)
 $entropyText=[Text.Encoding]::UTF8.GetBytes("GameNet.Setup.PostgreSqlBootstrap.v1")
 $sha=[Security.Cryptography.SHA256]::Create();$entropy=$null;$protected=$null
 $temp=$Path+".new"
 try {
  $entropy=$sha.ComputeHash($entropyText)
  $protected=[Security.Cryptography.ProtectedData]::Protect($plain,$entropy,[Security.Cryptography.DataProtectionScope]::LocalMachine)
  [IO.File]::WriteAllBytes($temp,$protected)
  & icacls.exe $temp /inheritance:r /grant:r "*S-1-5-18:(F)" "*S-1-5-32-544:(F)"|Out-Null
  if($LASTEXITCODE -ne 0){throw "Could not secure the PostgreSQL bootstrap secret file."}
  Move-Item -LiteralPath $temp -Destination $Path -Force
 } finally {
  if(Test-Path -LiteralPath $temp){Remove-Item -LiteralPath $temp -Force -ErrorAction SilentlyContinue}
  [Array]::Clear($plain,0,$plain.Length);[Array]::Clear($entropyText,0,$entropyText.Length)
  if($entropy){[Array]::Clear($entropy,0,$entropy.Length)}
  if($protected){[Array]::Clear($protected,0,$protected.Length)}
  $sha.Dispose()
 }
}
function Read-DpapiBootstrap([string]$Path) {
 Add-Type -AssemblyName System.Security
 if(-not(Test-Path -LiteralPath $Path -PathType Leaf)){throw "PostgreSQL bootstrap recovery secret is missing."}
 $cipher=[IO.File]::ReadAllBytes($Path)
 $entropyText=[Text.Encoding]::UTF8.GetBytes("GameNet.Setup.PostgreSqlBootstrap.v1")
 $sha=[Security.Cryptography.SHA256]::Create();$entropy=$null;$plain=$null
 try {
  $entropy=$sha.ComputeHash($entropyText)
  $plain=[Security.Cryptography.ProtectedData]::Unprotect($cipher,$entropy,[Security.Cryptography.DataProtectionScope]::LocalMachine)
  return [Text.Encoding]::UTF8.GetString($plain)
 } finally {
  [Array]::Clear($cipher,0,$cipher.Length);[Array]::Clear($entropyText,0,$entropyText.Length)
  if($entropy){[Array]::Clear($entropy,0,$entropy.Length)}
  if($plain){[Array]::Clear($plain,0,$plain.Length)}
  $sha.Dispose()
 }
}
function Test-PortFree([int]$Port) {
 $listener=$null
 try {$listener=New-Object Net.Sockets.TcpListener([Net.IPAddress]::Loopback,$Port);$listener.Start();return $true}
 catch {return $false}
 finally {if($null -ne $listener){$listener.Stop()}}
}

function Get-PostgreSqlServiceForDataDirectory([string]$DataDirectory) {
 $expectedDataDirectory=[IO.Path]::GetFullPath($DataDirectory).TrimEnd('\')
 try {
  $windowsServices=@(Get-CimInstance -ClassName Win32_Service -ErrorAction Stop)
 } catch {
  $windowsServices=@(Get-WmiObject -Class Win32_Service -ErrorAction Stop)
 }
 $serviceCandidates=@($windowsServices|Where-Object {
  $_.Name -match '(?i)(postgresql.*17|gamenetpostgresql17)' -or
  $_.PathName -match '(?i)\\PostgreSQL\\17\\bin\\'
 })
 $matchedServices=New-Object 'System.Collections.Generic.List[object]'
 foreach($candidate in $serviceCandidates) {
  $dataMatch=[regex]::Match([string]$candidate.PathName,'(?i)(?:^|\s)-D\s+(?:"([^"]+)"|(\S+))')
  if(-not $dataMatch.Success){continue}
  $candidateDataDirectory=$dataMatch.Groups[1].Value
  if([string]::IsNullOrWhiteSpace($candidateDataDirectory)){$candidateDataDirectory=$dataMatch.Groups[2].Value}
  try {
   $actualDataDirectory=[IO.Path]::GetFullPath($candidateDataDirectory).TrimEnd('\')
  } catch {
   continue
  }
  if(-not [string]::Equals($actualDataDirectory,$expectedDataDirectory,[StringComparison]::OrdinalIgnoreCase)){continue}
  $controller=Get-Service -Name $candidate.Name -ErrorAction SilentlyContinue
  if($null -ne $controller){$matchedServices.Add($controller)}
 }
 if($matchedServices.Count -gt 1) {
  throw ("More than one PostgreSQL 17 service points to GameNet's data directory '{0}'. Setup stopped because the database service is ambiguous: {1}" -f $expectedDataDirectory,(($matchedServices|ForEach-Object{$_.Name}) -join ', '))
 }
 if($matchedServices.Count -eq 1) {
  $matched=$matchedServices[0]
  Write-SetupLog ("Matched PostgreSQL service '{0}' to GameNet data directory '{1}'." -f $matched.Name,$expectedDataDirectory)
  return $matched
 }
 if($serviceCandidates.Count -gt 0) {
  $details=($serviceCandidates|ForEach-Object{"{0}: {1}" -f $_.Name,$_.PathName}) -join " | "
  throw ("A PostgreSQL 17 service already exists, but it does not use GameNet's dedicated data directory '{0}'. Setup was stopped to avoid reusing or upgrading an unrelated PostgreSQL instance. Existing service details: {1}" -f $expectedDataDirectory,$details)
 }
 return $null
}

function Install-Database([string]$InstallerPath) {
 $secret=Join-Path $env:ProgramData "GameNet\Secrets\postgres.connection.dpapi"
 $bootstrapPath=Join-Path $env:ProgramData "GameNet\Secrets\postgres.bootstrap.dpapi"
 $pgPrefix=Join-Path $env:ProgramFiles "PostgreSQL\17"
 $pgData=Join-Path $env:ProgramData "GameNet\PostgreSQL17\data"
 $pgConfig=Join-Path $pgData "postgresql.conf"
 $service=Get-PostgreSqlServiceForDataDirectory -DataDirectory $pgData
 $serviceName="GameNetPostgreSQL17"
 if($null -ne $service){$serviceName=$service.Name}
 $oldPgPassword=$env:PGPASSWORD
 $superPassword=$null
 $appPassword=New-RandomPassword
 $tempRoot=$null
 $port=5432

 if(Test-Path -LiteralPath $secret -PathType Leaf) {
  if($null -eq $service){throw "The protected database connection exists, but the PostgreSQL service for GameNet's data directory is missing. Database files and secrets were preserved."}
  if($service.Status -ne "Running"){
   Start-Service -Name $serviceName -ErrorAction Stop
   $service=Get-Service -Name $serviceName
   $service.WaitForStatus([System.ServiceProcess.ServiceControllerStatus]::Running,[TimeSpan]::FromSeconds(60))
  }
  if(Test-Path -LiteralPath $bootstrapPath){Remove-Item -LiteralPath $bootstrapPath -Force -ErrorAction Stop}
  Write-Host "Existing PostgreSQL database connection is preserved."
  return
 }

 if($null -ne $service) {
  if(-not(Test-Path -LiteralPath $bootstrapPath -PathType Leaf)){
   throw ("PostgreSQL service '{0}' already uses GameNet's data directory, but its protected connection and recovery secret are missing. Database files were preserved; automatic reinitialization is blocked." -f $serviceName)
  }
  $superPassword=Read-DpapiBootstrap -Path $bootstrapPath
  if(-not(Test-Path -LiteralPath $pgConfig -PathType Leaf)){throw "PostgreSQL service exists but its configuration file is missing: $pgConfig"}
  $portLine=Select-String -LiteralPath $pgConfig -Pattern '^\s*#?\s*port\s*=\s*(\d+)' | Select-Object -First 1
  if($null -ne $portLine -and $portLine.Matches.Count -gt 0){$port=[int]$portLine.Matches[0].Groups[1].Value}
  if($port -lt 1024 -or $port -gt 65535){throw "PostgreSQL configuration contains an invalid port."}
  if($service.Status -ne "Running"){
   Start-Service -Name $serviceName -ErrorAction Stop
   $service=Get-Service -Name $serviceName
   $service.WaitForStatus([System.ServiceProcess.ServiceControllerStatus]::Running,[TimeSpan]::FromSeconds(60))
  }
  Write-SetupLog ("Resuming interrupted PostgreSQL initialization with service '{0}' on local port {1}." -f $serviceName,$port)
 }
 else {
  if(Test-Path -LiteralPath (Join-Path $pgData "PG_VERSION") -PathType Leaf) {
   throw "A PostgreSQL data directory exists without its Windows service. Setup will not overwrite or initialize that database automatically."
  }
  if(-not(Test-Path -LiteralPath $InstallerPath -PathType Leaf)){throw "Bundled PostgreSQL installer is missing."}
  if(-not(Test-Path -LiteralPath $PostgreSqlSha256Path -PathType Leaf)){throw "PostgreSQL checksum manifest is missing from Setup."}

  $expected=(Get-Content -LiteralPath $PostgreSqlSha256Path -Raw).Trim().ToUpperInvariant()
  if($expected -notmatch "^[0-9A-F]{64}$"){throw "PostgreSQL checksum manifest is invalid."}
  $actual=(Get-FileHash -LiteralPath $InstallerPath -Algorithm SHA256).Hash.ToUpperInvariant()
  if($actual -ne $expected){throw "PostgreSQL installer SHA-256 verification failed."}

  $sig=Get-AuthenticodeSignature -FilePath $InstallerPath
  if($sig.Status -ne [Management.Automation.SignatureStatus]::Valid -or $sig.SignerCertificate.Subject -notmatch "EnterpriseDB"){
   throw "PostgreSQL installer signature is not valid."
  }

  while($port -le 5440 -and -not(Test-PortFree $port)){$port++}
  if($port -gt 5440){throw "No free local PostgreSQL port was found in 5432-5440."}

  $tempRoot=Join-Path $env:ProgramData ("GameNet\SetupTemp\"+[Guid]::NewGuid().ToString("N"))
  New-Item -ItemType Directory -Path $tempRoot -Force|Out-Null
  & icacls.exe $tempRoot /inheritance:r /grant:r "*S-1-5-18:(OI)(CI)(F)" "*S-1-5-32-544:(OI)(CI)(F)"|Out-Null
  if($LASTEXITCODE -ne 0){throw "Could not secure temporary database setup files."}

  $superPassword=New-RandomPassword
  # Persist the bootstrap key before launching EDB; a partially completed install can resume.
  Save-DpapiBootstrap -Value $superPassword -Path $bootstrapPath

  $optionsPath=Join-Path $tempRoot "postgresql-options.ini"
  New-Item -ItemType Directory -Path (Split-Path -Parent $pgData) -Force|Out-Null
  $options=@(
   "mode=unattended",
   "unattendedmodeui=minimal",
   "superaccount=postgres",
   "superpassword=$superPassword",
   "prefix=$pgPrefix",
   "datadir=$pgData",
   "serverport=$port",
   "servicename=GameNetPostgreSQL17",
   "disable-components=pgAdmin,stackbuilder",
   "enable_acledit=1",
   "install_runtimes=1",
   "create_shortcuts=0"
  )
  [IO.File]::WriteAllLines($optionsPath,$options,(New-Object Text.UTF8Encoding($false)))
  $installerTrace=Join-Path $tempRoot "postgresql-installer.log"
  $installerArgs='--mode unattended --unattendedmodeui minimal --optionfile "'+$optionsPath+'" --servicename "GameNetPostgreSQL17" --debugtrace "'+$installerTrace+'"'
  $proc=Start-Process -FilePath $InstallerPath -ArgumentList $installerArgs -Wait -PassThru -WindowStyle Hidden
  if($proc.ExitCode -ne 0){
   $traceTail=""
   if(Test-Path -LiteralPath $installerTrace){$traceTail=(Get-Content -LiteralPath $installerTrace -Tail 25 -ErrorAction SilentlyContinue) -join " "}
   throw ("PostgreSQL installation failed with exit code {0}. Installer trace: {1}" -f $proc.ExitCode,$traceTail)
  }

  $service=$null
  for($i=0;$i -lt 60;$i++){
   $service=Get-PostgreSqlServiceForDataDirectory -DataDirectory $pgData
   if($null -ne $service -and $service.Status -eq "Running"){break}
   Start-Sleep -Seconds 2
  }
  if($null -eq $service -or $service.Status -ne "Running"){
   throw ("PostgreSQL installer finished, but no Running service was found for GameNet data directory '{0}'. Expected service name: GameNetPostgreSQL17. See installer trace: {1}" -f $pgData,$installerTrace)
  }
  $serviceName=$service.Name
  Write-SetupLog ("PostgreSQL service '{0}' is Running for GameNet data directory '{1}'." -f $serviceName,$pgData)

  if(-not(Test-Path -LiteralPath $pgConfig -PathType Leaf)){throw "PostgreSQL configuration file was not created."}
  $configText=[IO.File]::ReadAllText($pgConfig)
  if($configText -match "(?m)^[ \t]*#?[ \t]*listen_addresses[ \t]*="){
   $configText=[regex]::Replace($configText,"(?m)^[ \t]*#?[ \t]*listen_addresses[ \t]*=.*$","listen_addresses = 'localhost'")
  }else{
   $configText += [Environment]::NewLine + "listen_addresses = 'localhost'" + [Environment]::NewLine
  }
  [IO.File]::WriteAllText($pgConfig,$configText,(New-Object Text.UTF8Encoding($false)))
  Restart-Service -Name $serviceName -Force
  $service=Get-Service -Name $serviceName
  $service.WaitForStatus([System.ServiceProcess.ServiceControllerStatus]::Running,[TimeSpan]::FromSeconds(60))
 }

 $psql=Join-Path $pgPrefix "bin\psql.exe"
 if(-not(Test-Path -LiteralPath $psql -PathType Leaf)){throw "PostgreSQL command-line tools were not installed."}

 try {
  $env:PGPASSWORD=$superPassword

  $roleCheck=& $psql -w -h 127.0.0.1 -p $port -U postgres -d postgres -t -A -c "SELECT 1 FROM pg_roles WHERE rolname = 'gamenet_accounts_app';" 2>&1
  if($LASTEXITCODE -ne 0){throw ("Could not inspect PostgreSQL role state: " + ($roleCheck -join " "))}
  if((($roleCheck -join "").Trim()) -eq "1"){
   & $psql -w -h 127.0.0.1 -p $port -U postgres -d postgres -v ON_ERROR_STOP=1 -c "ALTER ROLE gamenet_accounts_app WITH LOGIN PASSWORD '$appPassword';" 2>&1 | Out-Null
  }else{
   & $psql -w -h 127.0.0.1 -p $port -U postgres -d postgres -v ON_ERROR_STOP=1 -c "CREATE ROLE gamenet_accounts_app LOGIN PASSWORD '$appPassword';" 2>&1 | Out-Null
  }
  if($LASTEXITCODE -ne 0){throw "GameNet PostgreSQL application role could not be created or updated."}

  $databaseCheck=& $psql -w -h 127.0.0.1 -p $port -U postgres -d postgres -t -A -c "SELECT 1 FROM pg_database WHERE datname = 'gamenet_accounts';" 2>&1
  if($LASTEXITCODE -ne 0){throw ("Could not inspect PostgreSQL database state: " + ($databaseCheck -join " "))}
  if((($databaseCheck -join "").Trim()) -eq "1"){
   & $psql -w -h 127.0.0.1 -p $port -U postgres -d postgres -v ON_ERROR_STOP=1 -c "ALTER DATABASE gamenet_accounts OWNER TO gamenet_accounts_app;" 2>&1 | Out-Null
  }else{
   & $psql -w -h 127.0.0.1 -p $port -U postgres -d postgres -v ON_ERROR_STOP=1 -c "CREATE DATABASE gamenet_accounts OWNER TO gamenet_accounts_app ENCODING 'UTF8';" 2>&1 | Out-Null
  }
  if($LASTEXITCODE -ne 0){throw "GameNet PostgreSQL database could not be created or assigned to its application role."}

  $env:PGPASSWORD=$appPassword
  & $psql -w -h 127.0.0.1 -p $port -U gamenet_accounts_app -d gamenet_accounts -v ON_ERROR_STOP=1 -t -A -c "SELECT 1;" 2>&1 | Out-Null
  if($LASTEXITCODE -ne 0){throw "The GameNet application database login test failed."}

  $connection="Host=127.0.0.1;Port=$port;Database=gamenet_accounts;Username=gamenet_accounts_app;Password=$appPassword;Pooling=true;Timeout=15;Command Timeout=30"
  Save-DpapiConnection $connection
  if(Test-Path -LiteralPath $bootstrapPath){Remove-Item -LiteralPath $bootstrapPath -Force -ErrorAction Stop}
  Write-SetupLog ("PostgreSQL is ready on local port {0}; protected application connection saved." -f $port)
 } finally {
  if($null -eq $oldPgPassword){Remove-Item Env:\PGPASSWORD -ErrorAction SilentlyContinue}else{$env:PGPASSWORD=$oldPgPassword}
  if($tempRoot -and (Test-Path -LiteralPath $tempRoot)){Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue}
  $superPassword=$null;$appPassword=$null
 }
}

try {
Assert-Admin
Write-SetupLog ("InstallRoot={0}; PublishRoot={1}; LAN IP={2}" -f $InstallRoot,$PublishRoot,$LanIpAddress)
$ip=$null
if(-not[Net.IPAddress]::TryParse($LanIpAddress,[ref]$ip) -or $ip.AddressFamily -ne [Net.Sockets.AddressFamily]::InterNetwork){throw "Server address must be a valid private IPv4 address."}
$b=$ip.GetAddressBytes()
$private=($b[0] -eq 10)-or($b[0] -eq 172 -and $b[1] -ge 16 -and $b[1] -le 31)-or($b[0] -eq 192 -and $b[1] -eq 168)
if(-not $private){throw "Server address must be a private LAN address (10/8, 172.16/12 or 192.168/16). Link-local addresses are not supported."}
foreach($relative in @("Server\GameNet.Accounts.Server.exe","Admin\GameNet.Accounts.Admin.exe")){
 $required=Join-Path $PublishRoot $relative
 if(-not(Test-Path -LiteralPath $required -PathType Leaf)){throw "A required Server/Admin publish file is missing: $relative"}
 if((Get-Item -LiteralPath $required).Length -le 0){throw "A required Server/Admin publish file is empty: $relative"}
}
# Inno Setup extracts LauncherInspector directly to {app}\LauncherInspector,
# not inside {app}\payload. Validate the actual extraction destination.
$inspectorExe=Join-Path $InstallRoot "LauncherInspector\GameNet.Accounts.LauncherInspector.exe"
if(-not(Test-Path -LiteralPath $inspectorExe -PathType Leaf)){throw "Launcher Inspector is missing from its packaged destination: $inspectorExe"}
if((Get-Item -LiteralPath $inspectorExe).Length -le 0){throw "Launcher Inspector executable is empty: $inspectorExe"}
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
$startMenuManager=Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs\GameNet\Manager.lnk"
if(-not(Test-Path -LiteralPath $startMenuManager -PathType Leaf)){Write-SetupLog ("Missing Start Menu Manager shortcut: " + $startMenuManager);throw "Admin executable is installed, but its Start Menu shortcut is missing: $startMenuManager"}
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
$inspectorExe=Join-Path $InstallRoot "LauncherInspector\GameNet.Accounts.LauncherInspector.exe"
if(-not(Test-Path -LiteralPath $inspectorExe -PathType Leaf)){Write-SetupLog ("Final verification failed; Launcher Inspector missing: " + $inspectorExe);throw "Final verification failed: Launcher Inspector is missing."}
$managerStartMenu=Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs\GameNet\Manager.lnk"
if(-not(Test-Path -LiteralPath $managerStartMenu -PathType Leaf)){Write-SetupLog ("Final verification failed; Start Menu Manager shortcut missing: " + $managerStartMenu);throw "Final verification failed: Start Menu Manager shortcut is missing."}
$serverConnectionFile=Join-Path $InstallRoot "ServerConnection.txt"
if(-not(Test-Path -LiteralPath $serverConnectionFile -PathType Leaf)){Write-SetupLog "Server connection file missing.";throw "Final verification failed: ServerConnection.txt is missing."}
if(-not[string]::IsNullOrWhiteSpace($desktop)){
 $desktopConnectionFile=Join-Path $desktop "GameNet Client Connection.txt"
 if(-not(Test-Path -LiteralPath $desktopConnectionFile -PathType Leaf)){Write-SetupLog ("Desktop connection file missing: " + $desktopConnectionFile);throw "Final verification failed: GameNet Client Connection.txt is missing."}
}
$serverService=Get-Service -Name "GameNetAccountsServer" -ErrorAction SilentlyContinue
if($null -eq $serverService -or $serverService.Status -ne "Running"){Write-SetupLog "Final verification failed; server service is not Running.";throw "Final verification failed: GameNet Server service is not running."}
if(Test-Path -LiteralPath $PublishRoot){Write-SetupLog ("Payload still exists after cleanup: " + $PublishRoot);throw "Final verification failed: temporary payload still exists."}
Write-SetupLog "Server/Admin installation and final readiness checks completed successfully."
Write-Host "GameNet Server and Admin are installed. Client connection details are on the desktop." -ForegroundColor Green

} catch {
 Write-SetupLog ("FATAL SETUP ERROR: " + $_.Exception.ToString())
 if($_.ScriptStackTrace){Write-SetupLog ("STACK: " + $_.ScriptStackTrace)}
 throw
}
