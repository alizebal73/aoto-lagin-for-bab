[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$ServerBaseUrl,
    [Parameter(Mandatory=$true)][string]$CertificateSha256,
    [string]$InstallRoot="$env:ProgramFiles\GameNet"
)

$ErrorActionPreference = "Stop"
$logDirectory = Join-Path $env:ProgramData "GameNet\Logs"
$logPath = Join-Path $logDirectory "client-install.log"

function Write-ClientInstallLog {
    param([string]$Message)
    try {
        New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null
        $line = (Get-Date).ToString("u") + " " + $Message + [Environment]::NewLine
        [IO.File]::AppendAllText($logPath, $line, (New-Object Text.UTF8Encoding($false)))
    }
    catch {
        Write-Warning ("Could not write GameNet client install log: " + $_.Exception.Message)
    }
}

try {
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw "Setup must run as Administrator."
    }

    $uri = $null
    if (-not [Uri]::TryCreate($ServerBaseUrl.Trim(), [UriKind]::Absolute, [ref]$uri) -or
        $uri.Scheme -ne "https" -or $uri.AbsolutePath -ne "/" -or
        -not [string]::IsNullOrEmpty($uri.UserInfo) -or
        -not [string]::IsNullOrEmpty($uri.Query) -or
        -not [string]::IsNullOrEmpty($uri.Fragment)) {
        throw "Server address must be an HTTPS URL such as https://192.168.0.9:5081."
    }

    $address = $null
    $allowed = $false
    if ([Net.IPAddress]::TryParse($uri.Host, [ref]$address)) {
        if ($address.AddressFamily -eq [Net.Sockets.AddressFamily]::InterNetwork) {
            $bytes = $address.GetAddressBytes()
            $allowed = ($bytes[0] -eq 10) -or
                ($bytes[0] -eq 172 -and $bytes[1] -ge 16 -and $bytes[1] -le 31) -or
                ($bytes[0] -eq 192 -and $bytes[1] -eq 168)
        }
    }
    else {
        $allowed = $uri.Host.EndsWith(".local", [StringComparison]::OrdinalIgnoreCase) -or
            $uri.Host.EndsWith(".lan", [StringComparison]::OrdinalIgnoreCase)
    }
    if (-not $allowed) {
        throw "Client may connect only to a private LAN server."
    }

    $pin = $CertificateSha256.Trim().ToUpperInvariant()
    if ($pin -notmatch "^[0-9A-F]{64}$") {
        throw "Server certificate SHA-256 pin must contain exactly 64 hexadecimal characters."
    }

    $payloadRoot = Join-Path $InstallRoot "payload"
    $payload = Join-Path $payloadRoot "Client"
    $sourceExe = Join-Path $payload "GameNet.Accounts.Client.exe"
    if (-not (Test-Path -LiteralPath $sourceExe -PathType Leaf)) {
        throw "Client application files are missing from the installer: $sourceExe."
    }
    if ((Get-Item -LiteralPath $sourceExe).Length -le 0) {
        throw "Client application executable is empty: $sourceExe."
    }

    $config = @{
        Server = @{
            BaseUrl = $uri.ToString().TrimEnd("/")
            CertificateSha256 = $pin
        }
    } | ConvertTo-Json -Depth 4
    $configSourcePath = Join-Path $payload "appsettings.json"
    [IO.File]::WriteAllText($configSourcePath, $config, (New-Object Text.UTF8Encoding($false)))

    $installer = Join-Path $PSScriptRoot "install.ps1"
    if (-not (Test-Path -LiteralPath $installer -PathType Leaf)) {
        throw "Internal client install script is missing: $installer."
    }

    Write-ClientInstallLog ("Installing Client from '{0}' into '{1}'." -f $payload,$InstallRoot)
    & $installer -Role Client -PublishDirectory $payload -InstallRoot $InstallRoot

    $installedExe = Join-Path $InstallRoot "Client\GameNet.Accounts.Client.exe"
    $installedConfig = Join-Path $InstallRoot "Client\appsettings.json"
    if (-not (Test-Path -LiteralPath $installedExe -PathType Leaf)) {
        throw "Client install returned, but the final executable is missing: $installedExe."
    }
    if (-not (Test-Path -LiteralPath $installedConfig -PathType Leaf)) {
        throw "Client install returned, but appsettings.json is missing: $installedConfig."
    }
    if ((Get-FileHash -LiteralPath $sourceExe -Algorithm SHA256).Hash -ne
        (Get-FileHash -LiteralPath $installedExe -Algorithm SHA256).Hash) {
        throw "Installed Client executable does not match its published executable."
    }

    $installedSettings = Get-Content -LiteralPath $installedConfig -Raw | ConvertFrom-Json
    if ($installedSettings.Server.BaseUrl -ne $uri.ToString().TrimEnd("/") -or
        $installedSettings.Server.CertificateSha256 -ne $pin) {
        throw "Installed Client connection settings did not pass verification."
    }

    $startMenuLink = Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs\GameNet\GameNet Launcher.lnk"
    if (-not (Test-Path -LiteralPath $startMenuLink -PathType Leaf)) {
        throw "Client executable is installed, but the Start Menu shortcut is missing: $startMenuLink."
    }

    $desktopDirectory = [Environment]::GetFolderPath([Environment+SpecialFolder]::CommonDesktopDirectory)
    if ([string]::IsNullOrWhiteSpace($desktopDirectory)) {
        $desktopDirectory = [Environment]::GetFolderPath([Environment+SpecialFolder]::Desktop)
    }
    if (-not [string]::IsNullOrWhiteSpace($desktopDirectory)) {
        $desktopLink = Join-Path $desktopDirectory "GameNet Launcher.lnk"
        if (-not (Test-Path -LiteralPath $desktopLink -PathType Leaf)) {
            throw "Client executable is installed, but the desktop shortcut is missing: $desktopLink."
        }
    }

    if (Test-Path -LiteralPath $payload) {
        Remove-Item -LiteralPath $payload -Recurse -Force -ErrorAction Stop
        if (Test-Path -LiteralPath $payload) {
            throw "Temporary Client payload could not be removed: $payload."
        }
    }
    if ((Test-Path -LiteralPath $payloadRoot -PathType Container) -and
        @(Get-ChildItem -LiteralPath $payloadRoot -Force).Count -eq 0) {
        Remove-Item -LiteralPath $payloadRoot -Force -ErrorAction Stop
    }

    Write-ClientInstallLog "Client installation, settings, executable and shortcuts verified."
    Write-Host "GameNet Client is installed and configured." -ForegroundColor Green
}
catch {
    Write-ClientInstallLog ("Client installation failed: " + $_.Exception.ToString())
    throw
}
