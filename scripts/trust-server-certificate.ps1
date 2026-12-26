param(
    [Parameter(Mandatory = $true)]
    [string]$CertificatePath
)
$ErrorActionPreference = "Stop"
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Run this script from PowerShell as Administrator."
}
if (-not (Test-Path -LiteralPath $CertificatePath -PathType Leaf)) {
    throw "Certificate file was not found: $CertificatePath"
}
$certificate = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new((Resolve-Path -LiteralPath $CertificatePath).Path)
$eku = $certificate.Extensions | Where-Object { $_.Oid.Value -eq "2.5.29.37" } | Select-Object -First 1
if ($null -eq $eku -or $eku.Format($false) -notmatch "Server Authentication") {
    throw "Certificate is not marked for TLS server authentication."
}
Import-Certificate -FilePath $CertificatePath -CertStoreLocation "Cert:\LocalMachine\Root" | Out-Null
$sha = [System.Security.Cryptography.SHA256]::Create()
try {
    $hash = $sha.ComputeHash($certificate.RawData)
    $pin = ([System.BitConverter]::ToString($hash)).Replace("-", "")
}
finally {
    if ($hash) { [System.Array]::Clear($hash, 0, $hash.Length) }
    $sha.Dispose()
}
Write-Host "GameNet server certificate trusted." -ForegroundColor Green
Write-Host "SHA-256 pin: $pin"
