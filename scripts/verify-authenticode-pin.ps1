param(
    [Parameter(Mandatory = $true)]
    [string]$FilePath,
    [Parameter(Mandatory = $true)]
    [string]$ExpectedSha256
)

$ErrorActionPreference = "Stop"
if (-not (Test-Path -LiteralPath $FilePath -PathType Leaf)) {
    Write-Error "Executable was not found."
    exit 10
}

$expected = ($ExpectedSha256 -replace '[^0-9A-Fa-f]', '').ToUpperInvariant()
if ($expected.Length -ne 64) {
    Write-Error "Expected signer SHA-256 pin is invalid."
    exit 11
}

$signature = Get-AuthenticodeSignature -LiteralPath $FilePath
if ($signature.Status -ne [System.Management.Automation.SignatureStatus]::Valid -or $null -eq $signature.SignerCertificate) {
    Write-Error "Executable Authenticode signature is not valid."
    exit 20
}

$actual = $signature.SignerCertificate.GetCertHashString([System.Security.Cryptography.HashAlgorithmName]::SHA256)
if (-not [System.StringComparer]::OrdinalIgnoreCase.Equals($actual, $expected)) {
    Write-Error "Executable signer does not match the manager-approved certificate pin."
    exit 30
}

[Console]::Out.Write("VALID")
exit 0
