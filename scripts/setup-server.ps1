[CmdletBinding()]
param(
 [Parameter(Mandatory=$true)][string]$PostgreSqlArchivePath,
 [Parameter(Mandatory=$true)][string]$PostgreSqlSha256Path,
 [Parameter(Mandatory=$true)][string]$VcRedistPath,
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
function Install-Database([string]$ArchivePath, [string]$ChecksumPath) {
 $databaseSetupScript=Join-Path $PSScriptRoot "setup-postgresql.ps1"
 if(-not(Test-Path -LiteralPath $databaseSetupScript -PathType Leaf)){
  throw "The dedicated PostgreSQL setup script is missing: $databaseSetupScript"
 }
 Write-SetupLog "Starting the dedicated portable PostgreSQL setup."
 & $databaseSetupScript -PostgreSqlArchivePath $ArchivePath -PostgreSqlSha256Path $ChecksumPath -VcRedistPath $VcRedistPath
 $connectionSecret=Join-Path $env:ProgramData "GameNet\Secrets\postgres.connection.dpapi"
 if(-not(Test-Path -LiteralPath $connectionSecret -PathType Leaf)){
  throw "PostgreSQL setup returned without creating the protected GameNet database connection."
 }
 Write-SetupLog "Portable PostgreSQL setup and protected connection verification completed."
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
Install-Database $PostgreSqlArchivePath $PostgreSqlSha256Path
if (Test-Path -LiteralPath $PostgreSqlArchivePath) { Remove-Item -LiteralPath $PostgreSqlArchivePath -Force }
if (Test-Path -LiteralPath $PostgreSqlSha256Path) { Remove-Item -LiteralPath $PostgreSqlSha256Path -Force }
if (Test-Path -LiteralPath $VcRedistPath) { Remove-Item -LiteralPath $VcRedistPath -Force }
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
