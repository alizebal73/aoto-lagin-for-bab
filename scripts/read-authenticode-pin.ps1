$ErrorActionPreference = "Stop"
param(
    [Parameter(Mandatory = $true)]
    [string]$FilePath
)

if (-not (Test-Path -LiteralPath $FilePath -PathType Leaf)) {
    Write-Error "Executable was not found."
    exit 10
}

$signature = Get-AuthenticodeSignature -LiteralPath $FilePath
if ($signature.Status -ne [System.Management.Automation.SignatureStatus]::Valid -or $null -eq $signature.SignerCertificate) {
    Write-Error "Executable Authenticode signature is not valid."
    exit 20
}

$hash = $signature.SignerCertificate.GetCertHashString([System.Security.Cryptography.HashAlgorithmName]::SHA256)
[Console]::Out.Write($hash.ToUpperInvariant())
exit 0
