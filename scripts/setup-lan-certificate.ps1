param(
    [string]$LanIpAddress = "192.168.0.9",
    [string]$DnsName = "gamenet.local",
    [int]$HttpsPort = 5081
)

$ErrorActionPreference = "Stop"
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Run this script from PowerShell as Administrator."
}

$parsedIp = $null
if (-not [System.Net.IPAddress]::TryParse($LanIpAddress, [ref]$parsedIp)) {
    throw "LanIpAddress is not a valid IP address."
}
if ($parsedIp.AddressFamily -ne [System.Net.Sockets.AddressFamily]::InterNetwork) {
    throw "This setup script currently expects an IPv4 LAN address."
}
$ipBytes = $parsedIp.GetAddressBytes()
$isPrivateLan = ($ipBytes[0] -eq 10) -or
    ($ipBytes[0] -eq 172 -and $ipBytes[1] -ge 16 -and $ipBytes[1] -le 31) -or
    ($ipBytes[0] -eq 192 -and $ipBytes[1] -eq 168)
if (-not $isPrivateLan) {
    throw "TLS server address must be a private LAN IPv4 address (10/8, 172.16/12 or 192.168/16)."
}
if ($HttpsPort -lt 1024 -or $HttpsPort -gt 65535) {
    throw "HttpsPort is outside the valid range."
}

# Reuse the current TLS certificate during upgrades so the client pin remains stable.
$certificate = $null
$existingPin = [Environment]::GetEnvironmentVariable("Tls__CertificateSha256", "Machine")
$existingIp = [Environment]::GetEnvironmentVariable("Tls__LanIpAddress", "Machine")
if (-not [string]::IsNullOrWhiteSpace($existingPin) -and $existingIp -eq $LanIpAddress) {
    $certificate = Get-ChildItem -Path "Cert:\LocalMachine\My" |
        Where-Object {
            $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date).AddDays(7) -and
            $_.GetCertHashString([System.Security.Cryptography.HashAlgorithmName]::SHA256) -eq $existingPin
        } |
        Select-Object -First 1
}
if ($null -eq $certificate) {
    $certificateParams = @{
        Subject = "CN=$DnsName"
        TextExtension = @(
            "2.5.29.17={text}DNS=$DnsName&IPAddress=$LanIpAddress",
            "2.5.29.37={text}1.3.6.1.5.5.7.3.1"
        )
        KeyAlgorithm = "RSA"
        Provider = "Microsoft Software Key Storage Provider"
        KeyLength = 3072
        HashAlgorithm = "SHA256"
        KeyExportPolicy = "NonExportable"
        KeyUsage = @("DigitalSignature", "KeyEncipherment")
        CertStoreLocation = "Cert:\LocalMachine\My"
        NotAfter = (Get-Date).AddYears(5)
        FriendlyName = "GameNet Accounts LAN API"
    }
    $certificate = New-SelfSignedCertificate @certificateParams
}

# The Windows Service runs as LocalSystem. Grant it read-only access
# to the non-exportable machine private key so Kestrel can load the certificate.
$rsaPrivateKey = [System.Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($certificate)
try {
    if ($rsaPrivateKey -isnot [System.Security.Cryptography.RSACng]) {
        throw "The generated certificate did not use the expected CNG key provider."
    }

    $privateKeyPath = Join-Path (Join-Path $env:ProgramData "Microsoft\Crypto\Keys") $rsaPrivateKey.Key.UniqueName
    if (-not (Test-Path -LiteralPath $privateKeyPath -PathType Leaf)) {
        throw "The certificate private-key file was not found in the machine CNG key store."
    }

    $privateKeyAcl = Get-Acl -LiteralPath $privateKeyPath
    $systemSid = New-Object System.Security.Principal.SecurityIdentifier("S-1-5-18")
    $systemReadRule = New-Object System.Security.AccessControl.FileSystemAccessRule(
        $systemSid,
        [System.Security.AccessControl.FileSystemRights]::Read,
        [System.Security.AccessControl.AccessControlType]::Allow
    )
    $privateKeyAcl.SetAccessRule($systemReadRule)
    Set-Acl -LiteralPath $privateKeyPath -AclObject $privateKeyAcl
}
finally {
    if ($null -ne $rsaPrivateKey) { $rsaPrivateKey.Dispose() }
}

$certificateDirectory = Join-Path $env:ProgramData "GameNet\Certificates"
New-Item -ItemType Directory -Path $certificateDirectory -Force | Out-Null
$publicCertificatePath = Join-Path $certificateDirectory "GameNetServer.cer"
Export-Certificate -Cert $certificate -FilePath $publicCertificatePath -Force | Out-Null
Import-Certificate -FilePath $publicCertificatePath -CertStoreLocation "Cert:\LocalMachine\Root" | Out-Null

$certificateSha256 = $certificate.GetCertHashString([System.Security.Cryptography.HashAlgorithmName]::SHA256)
[Environment]::SetEnvironmentVariable("Tls__CertificateSha256", $certificateSha256, "Machine")
[Environment]::SetEnvironmentVariable("Tls__LanIpAddress", $LanIpAddress, "Machine")
[Environment]::SetEnvironmentVariable("Tls__LanPort", "$HttpsPort", "Machine")

$ruleName = "GameNet Accounts LAN API $HttpsPort"
Get-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue | Remove-NetFirewallRule
New-NetFirewallRule -DisplayName $ruleName -Direction Inbound -Action Allow -Protocol TCP `
    -LocalPort $HttpsPort -LocalAddress $LanIpAddress -RemoteAddress LocalSubnet | Out-Null

Write-Host ""
Write-Host "TLS endpoint: https://${LanIpAddress}:$HttpsPort" -ForegroundColor Green
Write-Host "DNS name: $DnsName"
Write-Host "SHA-256 pin: $certificateSha256"
Write-Host "Public certificate: $publicCertificatePath"
Write-Host "Restarting the installed GameNet Windows Service, if it exists..." -ForegroundColor Yellow
$service = Get-Service -Name "GameNetAccountsServer" -ErrorAction SilentlyContinue
if ($null -ne $service) {
    Restart-Service -Name "GameNetAccountsServer" -Force
    $started = $false
    for ($attempt = 0; $attempt -lt 30; $attempt++) {
        $service = Get-Service -Name "GameNetAccountsServer" -ErrorAction SilentlyContinue
        if ($null -ne $service -and $service.Status -eq "Running") {
            $started = $true
            break
        }
        Start-Sleep -Milliseconds 500
    }
    if (-not $started) {
        throw "GameNet Accounts Server did not return to Running state after TLS certificate setup."
    }
}
Write-Host "The non-exportable private key remains on this server; its read-only ACL is assigned to LocalSystem for the Windows Service."
