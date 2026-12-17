param(
    [Parameter(Mandatory = $true)]
    [string]$FilePath
)

$ErrorActionPreference = "Stop"
if (-not (Test-Path -LiteralPath $FilePath -PathType Leaf)) {
    Write-Error "Executable was not found."
    exit 10
}

$signature = Get-AuthenticodeSignature -LiteralPath $FilePath
if ($signature.Status -ne [System.Management.Automation.SignatureStatus]::Valid -or $null -eq $signature.SignerCertificate) {
    Write-Error "Executable Authenticode signature is not valid."
    exit 20
}

$sha = [System.Security.Cryptography.SHA256]::Create()
try {
    $hashBytes = $sha.ComputeHash($signature.SignerCertificate.RawData)
    $hash = ([System.BitConverter]::ToString($hashBytes)).Replace("-", "")
}
finally {
    if ($hashBytes) { [System.Array]::Clear($hashBytes, 0, $hashBytes.Length) }
    $sha.Dispose()
}

[Console]::Out.Write($hash.ToUpperInvariant())
exit 0
