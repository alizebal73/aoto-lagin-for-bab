$ErrorActionPreference = "Stop"
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Run this script from PowerShell as Administrator."
}
Add-Type -AssemblyName System.Security
$secureConnection = Read-Host "PostgreSQL connection string (input is hidden)" -AsSecureString
if ($secureConnection.Length -lt 20 -or $secureConnection.Length -gt 8192) {
    $secureConnection.Dispose()
    throw "Connection string length is invalid."
}
$bstr = [IntPtr]::Zero
$plainBytes = $null
$entropy = $null
$protectedBytes = $null
try {
    $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secureConnection)
    $plainText = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)
    $plainBytes = [System.Text.Encoding]::UTF8.GetBytes($plainText)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $entropyInput = [System.Text.Encoding]::UTF8.GetBytes("GameNet.Accounts.Server.PostgreSqlConnection.v1")
    try { $entropy = $sha.ComputeHash($entropyInput) }
    finally {
        $sha.Dispose()
        [System.Array]::Clear($entropyInput, 0, $entropyInput.Length)
    }
    $protectedBytes = [System.Security.Cryptography.ProtectedData]::Protect(
        $plainBytes, $entropy, [System.Security.Cryptography.DataProtectionScope]::LocalMachine)
    $directory = Join-Path $env:ProgramData "GameNet\Secrets"
    New-Item -ItemType Directory -Path $directory -Force | Out-Null
    & icacls.exe $directory /inheritance:r /grant:r "*S-1-5-18:(OI)(CI)(F)" "*S-1-5-32-544:(OI)(CI)(F)" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Could not restrict the database secret directory." }
    $path = Join-Path $directory "postgres.connection.dpapi"
    [System.IO.File]::WriteAllBytes($path, $protectedBytes)
    & icacls.exe $path /inheritance:r /grant:r "*S-1-5-18:(F)" "*S-1-5-32-544:(F)" | Out-Null
    if ($LASTEXITCODE -ne 0) {
        Remove-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue
        throw "Could not restrict the database secret file."
    }
    Write-Host "Encrypted PostgreSQL connection saved in ProgramData." -ForegroundColor Green
}
finally {
    if ($bstr -ne [IntPtr]::Zero) { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
    if ($plainBytes) { [System.Array]::Clear($plainBytes, 0, $plainBytes.Length) }
    if ($entropy) { [System.Array]::Clear($entropy, 0, $entropy.Length) }
    if ($protectedBytes) { [System.Array]::Clear($protectedBytes, 0, $protectedBytes.Length) }
    $plainText = $null
    $secureConnection.Dispose()
}
