$ErrorActionPreference = "Stop"

$scriptRoot = Split-Path -Parent $PSScriptRoot
$archive = Join-Path $scriptRoot "artifacts\dependencies\postgresql-17.12-4-windows-x64-binaries.zip"
$checksum = $archive + ".sha256"
$vcRedist = Join-Path $scriptRoot "artifacts\dependencies\VC_redist.x64-14.44.35211.exe"
$setupScript = Join-Path $PSScriptRoot "setup-postgresql.ps1"
if (-not (Test-Path -LiteralPath $archive -PathType Leaf)) { throw "Portable PostgreSQL archive is missing: $archive" }
if (-not (Test-Path -LiteralPath $setupScript -PathType Leaf)) { throw "PostgreSQL setup script is missing." }
if (-not (Test-Path -LiteralPath $vcRedist -PathType Leaf)) { throw "Microsoft Visual C++ x64 Redistributable is missing." }

$testId = [Guid]::NewGuid().ToString("N")
$testRoot = Join-Path $env:ProgramData ("GameNet-PostgreSQL-Integration-" + $testId)
$serviceName = "GameNetPGTest_" + $PID
$dataDirectory = Join-Path $testRoot "data"
$engineDirectory = Join-Path $testRoot "engine"
$bootstrapSecret = Join-Path $testRoot "secrets\postgres.bootstrap.dpapi"
$connectionSecret = Join-Path $testRoot "secrets\postgres.connection.dpapi"
$logPath = Join-Path $testRoot "logs\postgresql-install.log"

function Read-TestConnection([string]$Path) {
    Add-Type -AssemblyName System.Security
    $cipher = [IO.File]::ReadAllBytes($Path)
    $label = [Text.Encoding]::UTF8.GetBytes("GameNet.Accounts.Server.PostgreSqlConnection.v1")
    $sha = [Security.Cryptography.SHA256]::Create()
    $entropy = $null
    $plain = $null
    try {
        $entropy = $sha.ComputeHash($label)
        $plain = [Security.Cryptography.ProtectedData]::Unprotect(
            $cipher, $entropy, [Security.Cryptography.DataProtectionScope]::LocalMachine)
        return [Text.Encoding]::UTF8.GetString($plain)
    }
    finally {
        [Array]::Clear($cipher, 0, $cipher.Length)
        [Array]::Clear($label, 0, $label.Length)
        if ($entropy) { [Array]::Clear($entropy, 0, $entropy.Length) }
        if ($plain) { [Array]::Clear($plain, 0, $plain.Length) }
        $sha.Dispose()
    }
}

try {
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw "Portable PostgreSQL integration test requires an elevated Windows runner."
    }
    New-Item -ItemType Directory -Path $testRoot -Force | Out-Null

    $arguments = @{
        PostgreSqlArchivePath = $archive
        PostgreSqlSha256Path = $checksum
        VcRedistPath = $vcRedist
        DataDirectory = $dataDirectory
        EngineDirectory = $engineDirectory
        ServiceName = $serviceName
        BootstrapSecretPath = $bootstrapSecret
        ConnectionSecretPath = $connectionSecret
        LogPath = $logPath
    }
    & $setupScript @arguments

    $service = Get-Service -Name $serviceName -ErrorAction Stop
    if ($service.Status -ne "Running") { throw "The test PostgreSQL service is not Running." }
    if (-not (Test-Path -LiteralPath (Join-Path $dataDirectory "PG_VERSION"))) {
        throw "PostgreSQL initdb did not create the test data cluster."
    }
    if (-not (Test-Path -LiteralPath $connectionSecret)) {
        throw "The protected GameNet database connection was not created."
    }

    $connection = Read-TestConnection $connectionSecret
    $parts = @{}
    foreach ($segment in $connection.Split(";")) {
        $at = $segment.IndexOf("=")
        if ($at -gt 0) { $parts[$segment.Substring(0,$at).Trim().ToLowerInvariant()] = $segment.Substring($at+1).Trim() }
    }
    $pgBin = Join-Path $engineDirectory "bin"
    $env:PGPASSWORD = $parts["password"]
    try {
        $probe = & (Join-Path $pgBin "psql.exe") -w -h 127.0.0.1 -p ([int]$parts["port"]) -U $parts["username"] -d $parts["database"] -t -A -c "SELECT 1;" 2>&1
        if ($LASTEXITCODE -ne 0 -or (($probe -join "").Trim() -ne "1")) {
            throw ("The real PostgreSQL application login test failed: " + ($probe -join " "))
        }
    }
    finally {
        Remove-Item Env:\PGPASSWORD -ErrorAction SilentlyContinue
    }

    # A second execution must reuse the service, cluster, and protected connection.
    & $setupScript @arguments
    $service = Get-Service -Name $serviceName -ErrorAction Stop
    if ($service.Status -ne "Running") { throw "PostgreSQL service stopped during idempotent repair." }

    Write-Host "Portable PostgreSQL end-to-end install, service startup, DB login and repair test passed." -ForegroundColor Green
}
finally {
    $cleanupFailure = $null
    try {
        $service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
        if ($null -ne $service) {
            if ($service.Status -ne "Stopped") {
                Stop-Service -Name $serviceName -Force -ErrorAction Stop
                $service = Get-Service -Name $serviceName -ErrorAction Stop
                $service.WaitForStatus(
                    [System.ServiceProcess.ServiceControllerStatus]::Stopped,
                    [TimeSpan]::FromSeconds(30)
                )
            }
            if ($service -is [IDisposable]) { $service.Dispose() }

            # Delete the Windows service registration exactly once. Calling both
            # pg_ctl unregister and sc.exe delete caused the second delete to
            # return 1060 and made a successful DB test look like a failed job.
            $scOutput = & "$env:WINDIR\System32\sc.exe" delete $serviceName 2>&1
            $scExitCode = $LASTEXITCODE
            if ($scExitCode -ne 0) {
                $remainingService = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
                if ($null -ne $remainingService) {
                    throw ("Could not delete the temporary PostgreSQL Windows service '{0}' (sc.exe exit {1}): {2}" -f
                        $serviceName,$scExitCode,(($scOutput | ForEach-Object { "$_" }) -join " "))
                }
            }
            $global:LASTEXITCODE = 0

            $removed = $false
            for ($attempt = 0; $attempt -lt 30; $attempt++) {
                $remainingService = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
                if ($null -eq $remainingService) {
                    $removed = $true
                    break
                }
                if ($remainingService -is [IDisposable]) { $remainingService.Dispose() }
                Start-Sleep -Seconds 1
            }
            if (-not $removed) {
                throw ("Temporary PostgreSQL service '{0}' remained registered after deletion." -f $serviceName)
            }
        }
    }
    catch {
        $cleanupFailure = $_
    }
    finally {
        # Native sc.exe exit codes must never leak out of this test script.
        $global:LASTEXITCODE = 0
    }

    if (Test-Path -LiteralPath $testRoot) {
        Remove-Item -LiteralPath $testRoot -Recurse -Force -ErrorAction Stop
    }
    $global:LASTEXITCODE = 0

    if ($null -ne $cleanupFailure) {
        throw $cleanupFailure
    }
}
