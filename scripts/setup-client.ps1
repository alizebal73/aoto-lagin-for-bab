[CmdletBinding()]
param(
 [Parameter(Mandatory=$true)][string]$ServerBaseUrl,
 [Parameter(Mandatory=$true)][string]$CertificateSha256,
 [string]$InstallRoot="$env:ProgramFiles\GameNet"
)
$ErrorActionPreference="Stop"
$p=New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if(-not $p.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw "Setup must run as Administrator."}
$uri=$null
if(-not[Uri]::TryCreate($ServerBaseUrl,[UriKind]::Absolute,[ref]$uri)-or $uri.Scheme -ne "https"-or $uri.AbsolutePath -ne "/"-or-not[string]::IsNullOrEmpty($uri.UserInfo)-or-not[string]::IsNullOrEmpty($uri.Query)-or-not[string]::IsNullOrEmpty($uri.Fragment)){
 throw "Server address must be an HTTPS URL such as https://192.168.0.9:5081."
}
$address=$null;$allowed=$false
if([Net.IPAddress]::TryParse($uri.Host,[ref]$address)){
 if($address.AddressFamily -eq [Net.Sockets.AddressFamily]::InterNetwork){
  $b=$address.GetAddressBytes()
  $allowed=($b[0] -eq 10)-or($b[0] -eq 172 -and $b[1] -ge 16 -and $b[1] -le 31)-or($b[0] -eq 192 -and $b[1] -eq 168)-or($b[0] -eq 169 -and $b[1] -eq 254)
 }
}else{$allowed=$uri.Host.EndsWith(".local",[StringComparison]::OrdinalIgnoreCase)-or $uri.Host.EndsWith(".lan",[StringComparison]::OrdinalIgnoreCase)}
if(-not $allowed){throw "Client may connect only to a private LAN server."}
$pin=($CertificateSha256 -replace "[^0-9A-Fa-f]","").ToUpperInvariant()
if($pin.Length -ne 64){throw "Server certificate SHA-256 pin must contain 64 hexadecimal characters."}
$payload=Join-Path $InstallRoot "payload\Client"
$exe=Join-Path $payload "GameNet.Accounts.Client.exe"
if(-not(Test-Path -LiteralPath $exe -PathType Leaf)){throw "Client application files are missing from the installer."}
$config=@{Server=@{BaseUrl=$uri.ToString().TrimEnd("/");CertificateSha256=$pin}}|ConvertTo-Json -Depth 4
[IO.File]::WriteAllText((Join-Path $payload "appsettings.json"),$config,(New-Object Text.UTF8Encoding($false)))
$installer=Join-Path $PSScriptRoot "install.ps1"
if(-not(Test-Path -LiteralPath $installer -PathType Leaf)){throw "Internal client install script is missing."}
& $installer -Role Client -PublishDirectory $payload -InstallRoot $InstallRoot
if($LASTEXITCODE -ne 0){throw "Client component installation failed."}
Remove-Item -LiteralPath (Join-Path $InstallRoot "payload") -Recurse -Force -ErrorAction SilentlyContinue
Write-Host "GameNet Client is installed and configured." -ForegroundColor Green
