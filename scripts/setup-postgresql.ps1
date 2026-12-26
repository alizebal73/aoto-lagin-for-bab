[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$PostgreSqlArchivePath,
    [Parameter(Mandatory=$true)][string]$PostgreSqlSha256Path,
    [Parameter(Mandatory=$true)][string]$VcRedistPath,
    [string]$DataDirectory = "$env:ProgramData\GameNet\PostgreSQL17\data",
    [string]$EngineDirectory = "$env:ProgramFiles\GameNetDatabase\PostgreSQL17",
    [string]$ServiceName = "GameNetPostgreSQL17",
    [string]$BootstrapSecretPath = "$env:ProgramData\GameNet\Secrets\postgres.bootstrap.dpapi",
    [string]$ConnectionSecretPath = "$env:ProgramData\GameNet\Secrets\postgres.connection.dpapi",
    [string]$LogPath = "$env:ProgramData\GameNet\Logs\postgresql-install.log"
)

$ErrorActionPreference = "Stop"
$script:BootstrapEntropy = "GameNet.Setup.PostgreSqlBootstrap.v1"
$script:ConnectionEntropy = "GameNet.Accounts.Server.PostgreSqlConnection.v1"
$script:PgService = $null
$script:PgBin = $null
$script:PgPort = 5432

function Write-PgLog([string]$Message) {
    try {
        $directory = Split-Path -Parent $LogPath
        New-Item -ItemType Directory -Path $directory -Force | Out-Null
        $line = (Get-Date).ToString("u") + " " + $Message + [Environment]::NewLine
        [IO.File]::AppendAllText($LogPath, $line, (New-Object Text.UTF8Encoding($false)))
    }
    catch {
        Write-Warning ("Could not write PostgreSQL setup log: " + $_.Exception.Message)
    }
}

function Assert-Administrator {
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw "PostgreSQL setup must run as Administrator."
    }
}

function Set-PrivateDirectory([string]$Path, [string]$AdditionalIdentity = $null) {
    New-Item -ItemType Directory -Path $Path -Force | Out-Null
    $icaclsArguments = @(
        $Path,
        "/inheritance:r",
        "/grant:r",
        "*S-1-5-18:(OI)(CI)(F)",
        "*S-1-5-32-544:(OI)(CI)(F)"
    )
    $systemIdentities = @("LocalSystem","SYSTEM",("NT AUTHORITY" + [char]92 + "SYSTEM"))
    if (-not [string]::IsNullOrWhiteSpace($AdditionalIdentity) -and
        $systemIdentities -notcontains $AdditionalIdentity) {
        $icaclsArguments += ("{0}:(OI)(CI)(F)" -f $AdditionalIdentity)
    }
    & icacls.exe @icaclsArguments | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "Could not restrict access to the GameNet PostgreSQL directory: $Path"
    }
}

function New-RandomPassword {
    $bytes = New-Object byte[] 32
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $rng.GetBytes($bytes)
        return [Convert]::ToBase64String($bytes).TrimEnd("=").Replace("+","A").Replace("/","B")
    }
    finally {
        [Array]::Clear($bytes, 0, $bytes.Length)
        $rng.Dispose()
    }
}

function Protect-TextToFile([string]$Value, [string]$Path, [string]$EntropyLabel) {
    Add-Type -AssemblyName System.Security
    $directory = Split-Path -Parent $Path
    Set-PrivateDirectory $directory
    $plain = [Text.Encoding]::UTF8.GetBytes($Value)
    $entropyText = [Text.Encoding]::UTF8.GetBytes($EntropyLabel)
    $sha = [Security.Cryptography.SHA256]::Create()
    $entropy = $null
    $protected = $null
    $temporary = $Path + ".new"
    try {
        $entropy = $sha.ComputeHash($entropyText)
        $protected = [Security.Cryptography.ProtectedData]::Protect(
            $plain, $entropy, [Security.Cryptography.DataProtectionScope]::LocalMachine)
        [IO.File]::WriteAllBytes($temporary, $protected)
        & icacls.exe $temporary /inheritance:r /grant:r "*S-1-5-18:(F)" "*S-1-5-32-544:(F)" | Out-Null
        if ($LASTEXITCODE -ne 0) {
            throw "Could not secure the protected PostgreSQL secret file."
        }
        Move-Item -LiteralPath $temporary -Destination $Path -Force
    }
    finally {
        if (Test-Path -LiteralPath $temporary) {
            Remove-Item -LiteralPath $temporary -Force -ErrorAction SilentlyContinue
        }
        [Array]::Clear($plain, 0, $plain.Length)
        [Array]::Clear($entropyText, 0, $entropyText.Length)
        if ($entropy) { [Array]::Clear($entropy, 0, $entropy.Length) }
        if ($protected) { [Array]::Clear($protected, 0, $protected.Length) }
        $sha.Dispose()
    }
}

function Read-ProtectedText([string]$Path, [string]$EntropyLabel) {
    Add-Type -AssemblyName System.Security
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Protected PostgreSQL secret is missing: $Path"
    }
    $cipher = [IO.File]::ReadAllBytes($Path)
    $entropyText = [Text.Encoding]::UTF8.GetBytes($EntropyLabel)
    $sha = [Security.Cryptography.SHA256]::Create()
    $entropy = $null
    $plain = $null
    try {
        $entropy = $sha.ComputeHash($entropyText)
        $plain = [Security.Cryptography.ProtectedData]::Unprotect(
            $cipher, $entropy, [Security.Cryptography.DataProtectionScope]::LocalMachine)
        return [Text.Encoding]::UTF8.GetString($plain)
    }
    finally {
        [Array]::Clear($cipher, 0, $cipher.Length)
        [Array]::Clear($entropyText, 0, $entropyText.Length)
        if ($entropy) { [Array]::Clear($entropy, 0, $entropy.Length) }
        if ($plain) { [Array]::Clear($plain, 0, $plain.Length) }
        $sha.Dispose()
    }
}


function Get-InstalledVCRuntimeVersion {
    $registryPath = "HKLM:\SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64"
    $runtime = Get-ItemProperty -LiteralPath $registryPath -ErrorAction SilentlyContinue
    if ($null -eq $runtime -or [int]$runtime.Installed -ne 1 -or
        [string]::IsNullOrWhiteSpace([string]$runtime.Version)) {
        return $null
    }
    $versionText = ([string]$runtime.Version).Trim().TrimStart([char[]]@("v","V"))
    try { return [version]$versionText } catch { return $null }
}

function Ensure-VisualCppRuntime {
    $minimumVersion = [version]"14.44.35211.0"
    $installedVersion = Get-InstalledVCRuntimeVersion
    if ($null -ne $installedVersion -and $installedVersion -ge $minimumVersion) {
        Write-PgLog ("Microsoft Visual C++ x64 runtime {0} is already installed." -f $installedVersion)
        return
    }
    if (-not (Test-Path -LiteralPath $VcRedistPath -PathType Leaf)) {
        throw "The bundled Microsoft Visual C++ x64 Redistributable is missing."
    }
    $signature = Get-AuthenticodeSignature -FilePath $VcRedistPath
    if ($signature.Status -ne [Management.Automation.SignatureStatus]::Valid -or
        $null -eq $signature.SignerCertificate -or
        $signature.SignerCertificate.Subject -notmatch "(?i)Microsoft Corporation") {
        throw "The bundled Microsoft Visual C++ Redistributable did not pass Microsoft's signature check."
    }
    $fileVersionText = [string](Get-Item -LiteralPath $VcRedistPath).VersionInfo.FileVersion
    $versionMatch = [regex]::Match($fileVersionText, "\d+\.\d+\.\d+(?:\.\d+)?")
    if (-not $versionMatch.Success -or [version]$versionMatch.Value -lt $minimumVersion) {
        throw ("The bundled Visual C++ Redistributable is older than required version {0}." -f $minimumVersion)
    }
    $runtimeLog = $LogPath + ".vcredist.log"
    Write-PgLog ("Installing Microsoft Visual C++ x64 runtime {0}; current version is {1}." -f $versionMatch.Value,$installedVersion)
    $process = Start-Process -FilePath $VcRedistPath -ArgumentList ('/install /quiet /norestart /log "' + $runtimeLog + '"') -Wait -PassThru
    if ($process.ExitCode -eq 3010) {
        throw ("Microsoft Visual C++ installation requires a Windows restart. Restart Windows, then run GameNet Setup again. Log: {0}" -f $runtimeLog)
    }
    if ($process.ExitCode -ne 0) {
        throw ("Microsoft Visual C++ Redistributable installation failed with exit code {0}. Log: {1}" -f $process.ExitCode,$runtimeLog)
    }
    $verifiedVersion = Get-InstalledVCRuntimeVersion
    if ($null -eq $verifiedVersion -or $verifiedVersion -lt $minimumVersion) {
        throw ("Microsoft Visual C++ runtime verification failed. Required {0}; detected {1}. Log: {2}" -f $minimumVersion,$verifiedVersion,$runtimeLog)
    }
    Write-PgLog ("Microsoft Visual C++ x64 runtime is ready: {0}." -f $verifiedVersion)
}

function Get-ServiceAccountSid([string]$AccountName) {
    $normalized = ([string]$AccountName).Trim()
    switch ($normalized.ToUpperInvariant()) {
        "LOCALSYSTEM" { return "S-1-5-18" }
        "NT AUTHORITY\SYSTEM" { return "S-1-5-18" }
        ".\LOCALSYSTEM" { return "S-1-5-18" }
        "NETWORK SERVICE" { return "S-1-5-20" }
        "NT AUTHORITY\NETWORKSERVICE" { return "S-1-5-20" }
        "LOCALSERVICE" { return "S-1-5-19" }
        "NT AUTHORITY\LOCALSERVICE" { return "S-1-5-19" }
    }
    try {
        $account = New-Object Security.Principal.NTAccount($normalized)
        return $account.Translate([Security.Principal.SecurityIdentifier]).Value
    }
    catch {
        throw ("Could not resolve the PostgreSQL Windows service account '{0}' to a SID: {1}" -f
            $normalized,$_.Exception.Message)
    }
}

function Grant-ServiceAccountDirectoryAccess([string]$Path, [string]$AccountSid) {
    if ([string]::IsNullOrWhiteSpace($AccountSid) -or $AccountSid -eq "S-1-5-18") {
        return
    }
    if (-not (Test-Path -LiteralPath $Path -PathType Container)) {
        throw ("Cannot grant PostgreSQL service access because its data/log directory is missing: {0}" -f $Path)
    }
    $grant = ("*{0}:(OI)(CI)(F)" -f $AccountSid)
    $output = & icacls.exe $Path /grant $grant /T /C 2>&1
    if ($LASTEXITCODE -ne 0) {
        throw ("Could not grant PostgreSQL service SID {0} access to '{1}': {2}" -f
            $AccountSid,$Path,(($output | ForEach-Object { "$_" }) -join " "))
    }
    Write-PgLog ("Granted PostgreSQL service SID {0} full control on '{1}' and its contents." -f
        $AccountSid,$Path)
}

function Get-ServiceDataDirectory([string]$CommandLine) {
    $match = [regex]::Match($CommandLine, '(?i)(?:^|\s)-D\s+(?:"([^"]+)"|(\S+))')
    if (-not $match.Success) { return $null }
    if (-not [string]::IsNullOrWhiteSpace($match.Groups[1].Value)) {
        return $match.Groups[1].Value
    }
    return $match.Groups[2].Value
}

function Get-ServicePgCtlPath([string]$CommandLine) {
    $match = [regex]::Match($CommandLine, '(?i)^\s*"([^"]*pg_ctl\.exe)"|^\s*(\S*pg_ctl\.exe)')
    if (-not $match.Success) { return $null }
    if (-not [string]::IsNullOrWhiteSpace($match.Groups[1].Value)) {
        return $match.Groups[1].Value
    }
    return $match.Groups[2].Value
}

function Find-GameNetPostgreSqlService {
    $expected = [IO.Path]::GetFullPath($DataDirectory).TrimEnd("\")
    $services = @(Get-CimInstance -ClassName Win32_Service -ErrorAction Stop)
    $serviceMatches = New-Object 'System.Collections.Generic.List[object]'
    foreach ($item in $services) {
        if ([string]$item.PathName -notmatch '(?i)pg_ctl\.exe') { continue }
        $serviceData = Get-ServiceDataDirectory -CommandLine ([string]$item.PathName)
        if ([string]::IsNullOrWhiteSpace($serviceData)) { continue }
        try {
            $actual = [IO.Path]::GetFullPath($serviceData).TrimEnd("\")
        }
        catch {
            continue
        }
        if ([string]::Equals($actual, $expected, [StringComparison]::OrdinalIgnoreCase)) {
            $serviceMatches.Add($item)
        }
    }
    if ($serviceMatches.Count -gt 1) {
        throw ("Multiple PostgreSQL services point to GameNet's data directory: " +
            (($serviceMatches | ForEach-Object { $_.Name }) -join ", "))
    }
    if ($serviceMatches.Count -eq 1) {
        return $serviceMatches[0]
    }
    return $null
}

function Get-PgBinFromService($Service) {
    $pgCtl = Get-ServicePgCtlPath -CommandLine ([string]$Service.PathName)
    if ([string]::IsNullOrWhiteSpace($pgCtl) -or -not (Test-Path -LiteralPath $pgCtl -PathType Leaf)) {
        throw ("The PostgreSQL service '{0}' points to missing pg_ctl.exe. The database files were preserved." -f $Service.Name)
    }
    $bin = Split-Path -Parent $pgCtl
    foreach ($name in @("pg_ctl.exe","initdb.exe","postgres.exe","psql.exe","pg_isready.exe")) {
        if (-not (Test-Path -LiteralPath (Join-Path $bin $name) -PathType Leaf)) {
            throw ("The existing PostgreSQL engine is incomplete; missing {0}. The engine was not modified." -f $name)
        }
    }
    return $bin
}

function Get-PortFromConfig([string]$ConfigPath) {
    if (-not (Test-Path -LiteralPath $ConfigPath -PathType Leaf)) { return 5432 }
    $line = Select-String -LiteralPath $ConfigPath -Pattern '^\s*port\s*=\s*(\d+)' |
        Select-Object -First 1
    if ($null -eq $line -or $line.Matches.Count -eq 0) {
        $line = Select-String -LiteralPath $ConfigPath -Pattern '^\s*#\s*port\s*=\s*(\d+)' |
            Select-Object -First 1
    }
    if ($null -eq $line -or $line.Matches.Count -eq 0) { return 5432 }
    return [int]$line.Matches[0].Groups[1].Value
}

function Test-PortIsFree([int]$Port) {
    $listener = $null
    try {
        $listener = New-Object Net.Sockets.TcpListener([Net.IPAddress]::Loopback, $Port)
        $listener.Start()
        return $true
    }
    catch {
        return $false
    }
    finally {
        if ($null -ne $listener) { $listener.Stop() }
    }
}

function Get-FreePort {
    for ($candidate = 5432; $candidate -le 5440; $candidate++) {
        if (Test-PortIsFree $candidate) { return $candidate }
    }
    throw "No free local PostgreSQL port is available in 5432-5440."
}

function Set-PostgreSqlConfigValue([string]$ConfigText, [string]$Name, [string]$Value) {
    $pattern = "(?m)^\s*#?\s*" + [regex]::Escape($Name) + "\s*=.*(?:\r?\n|$)"
    $clean = [regex]::Replace($ConfigText, $pattern, "")
    return $clean.TrimEnd() + [Environment]::NewLine + $Name + " = " + $Value + [Environment]::NewLine
}

function Find-PortablePgBin {
    $required = @("initdb.exe","pg_ctl.exe","postgres.exe","psql.exe","pg_isready.exe")
    if (Test-Path -LiteralPath $EngineDirectory -PathType Container) {
        $existing = Join-Path $EngineDirectory "bin"
        if (Test-Path -LiteralPath (Join-Path $existing "initdb.exe") -PathType Leaf) {
            foreach ($name in $required) {
                if (-not (Test-Path -LiteralPath (Join-Path $existing $name) -PathType Leaf)) {
                    throw ("The existing GameNet PostgreSQL engine is incomplete. Missing: {0}" -f $name)
                }
            }
            return $existing
        }
        throw ("The GameNet PostgreSQL engine folder already exists but is incomplete: {0}. It was left untouched." -f $EngineDirectory)
    }

    if (-not (Test-Path -LiteralPath $PostgreSqlArchivePath -PathType Leaf)) {
        throw "The bundled PostgreSQL binaries ZIP is missing."
    }
    if (-not (Test-Path -LiteralPath $PostgreSqlSha256Path -PathType Leaf)) {
        throw "The PostgreSQL ZIP checksum file is missing."
    }

    $expected = (Get-Content -LiteralPath $PostgreSqlSha256Path -Raw).Trim().ToUpperInvariant()
    if ($expected -notmatch "^[0-9A-F]{64}$") {
        throw "The official PostgreSQL SHA-256 manifest is invalid."
    }
    $actual = (Get-FileHash -LiteralPath $PostgreSqlArchivePath -Algorithm SHA256).Hash.ToUpperInvariant()
    if ($actual -ne $expected) {
        throw "PostgreSQL binaries ZIP SHA-256 verification failed."
    }

    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $parent = Split-Path -Parent $EngineDirectory
    New-Item -ItemType Directory -Path $parent -Force | Out-Null
    $stage = $EngineDirectory + ".staging-" + [Guid]::NewGuid().ToString("N")
    try {
        [IO.Compression.ZipFile]::ExtractToDirectory($PostgreSqlArchivePath, $stage)
        $initdb = Get-ChildItem -LiteralPath $stage -Filter "initdb.exe" -File -Recurse |
            Select-Object -First 1
        if ($null -eq $initdb) {
            throw "The official PostgreSQL ZIP does not contain initdb.exe."
        }
        $sourceBin = $initdb.Directory.FullName
        foreach ($name in $required) {
            if (-not (Test-Path -LiteralPath (Join-Path $sourceBin $name) -PathType Leaf)) {
                throw ("The PostgreSQL ZIP is incomplete. Missing from bin: {0}" -f $name)
            }
        }

        foreach ($name in $required) {
            $path = Join-Path $sourceBin $name
            $signature = Get-AuthenticodeSignature -FilePath $path
            if ($null -eq $signature.SignerCertificate -or
                $signature.SignerCertificate.Subject -notmatch "(?i)EnterpriseDB" -or
                $signature.Status -ne [Management.Automation.SignatureStatus]::Valid) {
                throw ("The PostgreSQL executable did not pass EnterpriseDB signature inspection: {0}" -f $name)
            }
        }

        $sourceRoot = Split-Path -Parent $sourceBin
        if ([string]::Equals($sourceRoot, $stage, [StringComparison]::OrdinalIgnoreCase)) {
            Move-Item -LiteralPath $stage -Destination $EngineDirectory
            $stage = $null
        }
        else {
            Move-Item -LiteralPath $sourceRoot -Destination $EngineDirectory
        }

        foreach ($name in $required) {
            if (-not (Test-Path -LiteralPath (Join-Path $EngineDirectory ("bin\" + $name)) -PathType Leaf)) {
                throw ("PostgreSQL engine extraction verification failed: {0}" -f $name)
            }
        }
        Write-PgLog ("Verified and extracted official PostgreSQL binaries to '{0}'." -f $EngineDirectory)
        return (Join-Path $EngineDirectory "bin")
    }
    finally {
        if ($stage -and (Test-Path -LiteralPath $stage)) {
            Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

function Get-ConnectionParts([string]$ConnectionString) {
    $parts = @{}
    foreach ($segment in $ConnectionString.Split(";")) {
        $position = $segment.IndexOf("=")
        if ($position -gt 0) {
            $key = $segment.Substring(0, $position).Trim().ToLowerInvariant()
            $value = $segment.Substring($position + 1).Trim()
            $parts[$key] = $value
        }
    }
    foreach ($required in @("host","port","database","username","password")) {
        if (-not $parts.ContainsKey($required)) {
            throw ("The protected PostgreSQL connection is missing '{0}'." -f $required)
        }
    }
    return $parts
}

function Invoke-Psql([string]$Executable, [int]$Port, [string]$User, [string]$Password, [string]$Database, [string]$Sql) {
    $previousPassword = $env:PGPASSWORD
    try {
        $env:PGPASSWORD = $Password
        $output = & $Executable -w -h 127.0.0.1 -p $Port -U $User -d $Database -v ON_ERROR_STOP=1 -t -A -c $Sql 2>&1
        $exitCode = $LASTEXITCODE
        if ($exitCode -ne 0) {
            throw ("PostgreSQL query failed (exit {0}): {1}" -f $exitCode, (($output | ForEach-Object { "$_" }) -join " "))
        }
        return (($output | ForEach-Object { "$_" }) -join "").Trim()
    }
    finally {
        if ($null -eq $previousPassword) {
            Remove-Item Env:\PGPASSWORD -ErrorAction SilentlyContinue
        }
        else {
            $env:PGPASSWORD = $previousPassword
        }
    }
}

function Wait-ForPostgreSql([string]$ServiceNameToStart, [string]$PgIsReady, [int]$Port) {
    $service = Get-Service -Name $ServiceNameToStart -ErrorAction Stop
    $startError = $null
    if ($service.Status -ne "Running") {
        try {
            Start-Service -Name $ServiceNameToStart -ErrorAction Stop
        }
        catch {
            $startError = $_.Exception.Message
            Write-PgLog ("Start-Service reported an error for '{0}': {1}" -f $ServiceNameToStart,$startError)
        }
    }
    $ready = $false
    for ($attempt = 0; $attempt -lt 90; $attempt++) {
        $service = Get-Service -Name $ServiceNameToStart -ErrorAction SilentlyContinue
        if ($null -ne $service -and $service.Status -eq "Running") {
            & $PgIsReady -h 127.0.0.1 -p $Port -t 2 2>$null | Out-Null
            if ($LASTEXITCODE -eq 0) {
                $ready = $true
                break
            }
        }
        Start-Sleep -Seconds 1
    }
    if (-not $ready) {
        $logTail = ""
        $logDirectory = Join-Path $DataDirectory "log"
        if (Test-Path -LiteralPath $logDirectory) {
            $latest = Get-ChildItem -LiteralPath $logDirectory -Filter "*.log" -File |
                Sort-Object LastWriteTime -Descending | Select-Object -First 1
            if ($null -ne $latest) {
                $logTail = (Get-Content -LiteralPath $latest.FullName -Tail 30 -ErrorAction SilentlyContinue) -join " | "
            }
        }
        $serviceDetails = ""
        $serviceRecord = Get-CimInstance -ClassName Win32_Service -Filter ("Name='{0}'" -f $ServiceNameToStart.Replace("'","''")) -ErrorAction SilentlyContinue
        if ($null -ne $serviceRecord) {
            $serviceDetails = ("State={0}; StartName={1}; ExitCode={2}; ServiceSpecificExitCode={3}; PathName={4}" -f
                $serviceRecord.State,$serviceRecord.StartName,$serviceRecord.ExitCode,$serviceRecord.ServiceSpecificExitCode,$serviceRecord.PathName)
        }
        $eventTail = ""
        try {
            $events = @(Get-WinEvent -FilterHashtable @{LogName="Application"; StartTime=(Get-Date).AddMinutes(-10)} -ErrorAction SilentlyContinue |
                Where-Object { $_.ProviderName -match "(?i)PostgreSQL" } |
                Select-Object -First 5 -ExpandProperty Message)
            $eventTail = ($events -join " | ")
        }
        catch {}
        throw ("PostgreSQL service '{0}' did not become ready on 127.0.0.1:{1}. Start-Service error: {2}. Service: {3}. PostgreSQL log: {4}. Windows events: {5}" -f
            $ServiceNameToStart, $Port, $startError, $serviceDetails, $logTail, $eventTail)
    }
}

try {
    Assert-Administrator
    Write-PgLog "Starting portable PostgreSQL setup."
    Write-PgLog ("Service='{0}'; DataDirectory='{1}'; EngineDirectory='{2}'." -f $ServiceName,$DataDirectory,$EngineDirectory)

    $dataFull = [IO.Path]::GetFullPath($DataDirectory).TrimEnd("\")
    $connectionExists = Test-Path -LiteralPath $ConnectionSecretPath -PathType Leaf
    $bootstrapExists = Test-Path -LiteralPath $BootstrapSecretPath -PathType Leaf
    $versionPath = Join-Path $dataFull "PG_VERSION"
    $configPath = Join-Path $dataFull "postgresql.conf"

    $script:PgService = Find-GameNetPostgreSqlService
    $script:PgServiceAccountSid = $null
    if ($null -ne $script:PgService) {
        $ServiceName = [string]$script:PgService.Name
        $script:PgBin = Get-PgBinFromService $script:PgService
        $script:PgServiceAccountSid = Get-ServiceAccountSid -AccountName ([string]$script:PgService.StartName)
        if ($script:PgServiceAccountSid -ne "S-1-5-18" -and
            (Test-Path -LiteralPath $dataFull -PathType Container)) {
            Grant-ServiceAccountDirectoryAccess -Path $dataFull -AccountSid $script:PgServiceAccountSid
        }
        Write-PgLog ("Adopting existing PostgreSQL service '{0}' using account '{1}' (SID {2}) because it points to GameNet's exact data directory." -f
            $ServiceName,$script:PgService.StartName,$script:PgServiceAccountSid)
    }
    else {
        $reserved = Get-CimInstance -ClassName Win32_Service -Filter ("Name='{0}'" -f $ServiceName.Replace("'","''")) -ErrorAction SilentlyContinue
        if ($null -ne $reserved) {
            throw ("A service named '{0}' already exists but does not point to GameNet's data directory. It was left untouched." -f $ServiceName)
        }
        $script:PgBin = Find-PortablePgBin
    }

    foreach ($name in @("pg_ctl.exe","initdb.exe","postgres.exe","psql.exe","pg_isready.exe")) {
        if (-not (Test-Path -LiteralPath (Join-Path $script:PgBin $name) -PathType Leaf)) {
            throw ("The selected PostgreSQL engine is missing {0}." -f $name)
        }
    }
    Ensure-VisualCppRuntime
    $pgCtl = Join-Path $script:PgBin "pg_ctl.exe"
    $psql = Join-Path $script:PgBin "psql.exe"
    $pgIsReady = Join-Path $script:PgBin "pg_isready.exe"

    if (Test-Path -LiteralPath $versionPath -PathType Leaf) {
        $major = (Get-Content -LiteralPath $versionPath -Raw).Trim()
        if ($major -ne "17") {
            throw ("GameNet's PostgreSQL data directory is version {0}; expected major version 17. Data was preserved." -f $major)
        }
    }
    elseif ($connectionExists) {
        throw "The protected GameNet database connection exists but PG_VERSION is missing. Database files were preserved."
    }
    elseif ($null -ne $script:PgService) {
        throw "A PostgreSQL service points to GameNet's data directory, but PG_VERSION is missing. The data directory was preserved."
    }

    if (-not (Test-Path -LiteralPath $versionPath -PathType Leaf)) {
        if (-not $bootstrapExists) {
            $existingItems = @()
            if (Test-Path -LiteralPath $dataFull) {
                $existingItems = @(Get-ChildItem -LiteralPath $dataFull -Force -ErrorAction Stop)
            }
            if ($existingItems.Count -gt 0) {
                throw "A non-empty PostgreSQL data directory exists without PG_VERSION or a recovery secret. It was preserved; automatic initialization is blocked."
            }
            $bootstrapPassword = New-RandomPassword
            Protect-TextToFile -Value $bootstrapPassword -Path $BootstrapSecretPath -EntropyLabel $script:BootstrapEntropy
            $bootstrapExists = $true
        }
        else {
            $bootstrapPassword = Read-ProtectedText -Path $BootstrapSecretPath -EntropyLabel $script:BootstrapEntropy
        }

        if (Test-Path -LiteralPath $dataFull) {
            $partialItems = @(Get-ChildItem -LiteralPath $dataFull -Force -ErrorAction Stop)
            if ($partialItems.Count -gt 0) {
                $quarantine = $dataFull + ".partial-" + (Get-Date).ToString("yyyyMMdd-HHmmss")
                Move-Item -LiteralPath $dataFull -Destination $quarantine -ErrorAction Stop
                Write-PgLog ("Preserved incomplete initialization files at '{0}'." -f $quarantine)
            }
        }
        $currentIdentity = [Security.Principal.WindowsIdentity]::GetCurrent()
        try {
            $currentSid = "*" + $currentIdentity.User.Value
        }
        finally {
            $currentIdentity.Dispose()
        }
        # initdb is launched by this elevated setup identity. Grant that exact SID
        # to both the new data directory and its temporary password file rather than
        # relying on a filtered Administrators group token.
        Set-PrivateDirectory $dataFull $currentSid

        $tempDirectory = Join-Path (Join-Path $env:ProgramData "GameNet\SetupTemp") ([Guid]::NewGuid().ToString("N"))
        Set-PrivateDirectory $tempDirectory $currentSid
        $passwordFile = Join-Path $tempDirectory "postgres-password.txt"
        try {
            [IO.File]::WriteAllText($passwordFile, $bootstrapPassword, (New-Object Text.UTF8Encoding($false)))
            $passwordFileGrants = @(
                "*S-1-5-18:(F)",
                "*S-1-5-32-544:(F)",
                ("{0}:(F)" -f $currentSid)
            )
            & icacls.exe $passwordFile /inheritance:r /grant:r @passwordFileGrants | Out-Null
            if ($LASTEXITCODE -ne 0) {
                throw ("Could not secure the PostgreSQL initialization password file for setup identity {0}." -f $currentSid)
            }
            $passwordAcl = & icacls.exe $passwordFile 2>&1
            Write-PgLog ("Created protected initdb password file for current setup identity {0}: {1}" -f $currentSid,($passwordAcl -join " "))

            Write-PgLog "Initializing the dedicated GameNet PostgreSQL 17 data cluster."
            $initOutput = & (Join-Path $script:PgBin "initdb.exe") -D $dataFull -U postgres "--pwfile=$passwordFile" --auth=scram-sha-256 --encoding=UTF8 --data-checksums --no-locale 2>&1
            $initExit = $LASTEXITCODE
            if ($initExit -ne 0) {
                throw ("initdb.exe failed (exit {0}): {1}" -f $initExit, (($initOutput | ForEach-Object { "$_" }) -join " "))
            }
        }
        finally {
            if (Test-Path -LiteralPath $passwordFile) {
                Remove-Item -LiteralPath $passwordFile -Force -ErrorAction SilentlyContinue
            }
            if (Test-Path -LiteralPath $tempDirectory) {
                Remove-Item -LiteralPath $tempDirectory -Recurse -Force -ErrorAction SilentlyContinue
            }
        }
        if (-not (Test-Path -LiteralPath $versionPath -PathType Leaf)) {
            throw "initdb completed without creating PG_VERSION. The files and recovery secret were preserved."
        }
    }
    elseif ($bootstrapExists) {
        $bootstrapPassword = Read-ProtectedText -Path $BootstrapSecretPath -EntropyLabel $script:BootstrapEntropy
    }

    if ($connectionExists) {
        $connectionString = Read-ProtectedText -Path $ConnectionSecretPath -EntropyLabel $script:ConnectionEntropy
        $connection = Get-ConnectionParts $connectionString
        $script:PgPort = [int]$connection["port"]
    }
    else {
        $script:PgPort = Get-PortFromConfig -ConfigPath $configPath
        if ($script:PgPort -lt 1024 -or $script:PgPort -gt 65535) {
            throw "PostgreSQL configuration contains an invalid TCP port."
        }
        if ($null -eq $script:PgService -and -not (Test-PortIsFree $script:PgPort)) {
            $script:PgPort = Get-FreePort
        }
    }

    $configText = [IO.File]::ReadAllText($configPath)
    $newConfigText = $configText
    $newConfigText = Set-PostgreSqlConfigValue $newConfigText "port" ([string]$script:PgPort)
    $newConfigText = Set-PostgreSqlConfigValue $newConfigText "listen_addresses" "'127.0.0.1'"
    $newConfigText = Set-PostgreSqlConfigValue $newConfigText "password_encryption" "'scram-sha-256'"
    $newConfigText = Set-PostgreSqlConfigValue $newConfigText "logging_collector" "on"
    $newConfigText = Set-PostgreSqlConfigValue $newConfigText "log_directory" "'log'"
    $newConfigText = Set-PostgreSqlConfigValue $newConfigText "log_filename" "'postgresql-%Y-%m-%d_%H%M%S.log'"
    $configChanged = ($newConfigText -ne $configText)
    if ($configChanged) {
        [IO.File]::WriteAllText($configPath, $newConfigText, (New-Object Text.UTF8Encoding($false)))
    }
    $postgresServiceIdentity = $null
    if ($null -ne $script:PgService -and $script:PgServiceAccountSid -ne "S-1-5-18") {
        $postgresServiceIdentity = "*" + $script:PgServiceAccountSid
    }
    Set-PrivateDirectory (Join-Path $dataFull "log") $postgresServiceIdentity
    if ($configChanged -and $null -ne $script:PgService) {
        $currentService = Get-Service -Name $ServiceName -ErrorAction Stop
        if ($currentService.Status -eq "Running") {
            Restart-Service -Name $ServiceName -Force -ErrorAction Stop
            Write-PgLog ("Restarted PostgreSQL service '{0}' to apply the local-only configuration." -f $ServiceName)
        }
    }

    if ($null -eq $script:PgService) {
        $registerOutput = & $pgCtl register -N $ServiceName -D $dataFull -S auto -o ("-p {0} -h 127.0.0.1" -f $script:PgPort) 2>&1
        $registerExit = $LASTEXITCODE
        if ($registerExit -ne 0) {
            throw ("pg_ctl register failed (exit {0}): {1}" -f $registerExit, (($registerOutput | ForEach-Object { "$_" }) -join " "))
        }
        Write-PgLog ("Registered dedicated Windows service '{0}'." -f $ServiceName)
        $registeredService = Get-CimInstance -ClassName Win32_Service -Filter ("Name='{0}'" -f $ServiceName.Replace("'","''")) -ErrorAction SilentlyContinue
        if ($null -eq $registeredService) {
            throw ("PostgreSQL service '{0}' was registered but cannot be found in Windows service inventory." -f $ServiceName)
        }
        $script:PgServiceAccountSid = Get-ServiceAccountSid -AccountName ([string]$registeredService.StartName)
        Grant-ServiceAccountDirectoryAccess -Path $dataFull -AccountSid $script:PgServiceAccountSid
        $registeredLogDirectory = Join-Path $dataFull "log"
        if ($script:PgServiceAccountSid -eq "S-1-5-18") {
            Set-PrivateDirectory $registeredLogDirectory
        }
        else {
            Set-PrivateDirectory $registeredLogDirectory ("*" + $script:PgServiceAccountSid)
        }
        Write-PgLog ("PostgreSQL service '{0}' runs as '{1}' (SID {2}). Data and log permissions were verified." -f
            $ServiceName,$registeredService.StartName,$script:PgServiceAccountSid)
    }

    if ($connectionExists) {
        $currentService = Get-Service -Name $ServiceName -ErrorAction Stop
        if ($currentService.Status -ne "Running") {
            Wait-ForPostgreSql -ServiceNameToStart $ServiceName -PgIsReady $pgIsReady -Port $script:PgPort
        }
        else {
            $readyOutput = & $pgIsReady -h 127.0.0.1 -p $script:PgPort -t 3 2>&1
            if ($LASTEXITCODE -ne 0) {
                Restart-Service -Name $ServiceName -Force -ErrorAction Stop
                Wait-ForPostgreSql -ServiceNameToStart $ServiceName -PgIsReady $pgIsReady -Port $script:PgPort
            }
        }

        $probe = Invoke-Psql -Executable $psql -Port $script:PgPort -User $connection["username"] -Password $connection["password"] -Database $connection["database"] -Sql "SELECT 1;"
        if ($probe -ne "1") {
            throw "The saved GameNet database connection did not pass SELECT 1."
        }
        Write-PgLog ("Existing GameNet database connection validated on 127.0.0.1:{0}; no database was reinitialized." -f $script:PgPort)
        if (Test-Path -LiteralPath $BootstrapSecretPath) { Remove-Item -LiteralPath $BootstrapSecretPath -Force -ErrorAction Stop }
        Write-Host "GameNet PostgreSQL is installed and the existing database connection is valid."
        return
    }

    if (-not $bootstrapExists -or [string]::IsNullOrWhiteSpace($bootstrapPassword)) {
        throw "The PostgreSQL bootstrap recovery secret is missing. Existing database files were preserved."
    }

    Wait-ForPostgreSql -ServiceNameToStart $ServiceName -PgIsReady $pgIsReady -Port $script:PgPort
    $bootstrapPassword = Read-ProtectedText -Path $BootstrapSecretPath -EntropyLabel $script:BootstrapEntropy
    $roleCheck = Invoke-Psql -Executable $psql -Port $script:PgPort -User "postgres" -Password $bootstrapPassword -Database "postgres" -Sql "SELECT 1 FROM pg_roles WHERE rolname = 'gamenet_accounts_app';"

    $appPassword = New-RandomPassword
    $escapedPassword = $appPassword.Replace("'","''")
    if ($roleCheck -eq "1") {
        $roleSql = "ALTER ROLE gamenet_accounts_app WITH LOGIN PASSWORD '$escapedPassword';"
    }
    else {
        $roleSql = "CREATE ROLE gamenet_accounts_app LOGIN PASSWORD '$escapedPassword';"
    }
    $null = Invoke-Psql -Executable $psql -Port $script:PgPort -User "postgres" -Password $bootstrapPassword -Database "postgres" -Sql $roleSql

    $databaseCheck = Invoke-Psql -Executable $psql -Port $script:PgPort -User "postgres" -Password $bootstrapPassword -Database "postgres" -Sql "SELECT 1 FROM pg_database WHERE datname = 'gamenet_accounts';"
    if ($databaseCheck -eq "1") {
        $databaseSql = "ALTER DATABASE gamenet_accounts OWNER TO gamenet_accounts_app;"
    }
    else {
        $databaseSql = "CREATE DATABASE gamenet_accounts WITH OWNER = gamenet_accounts_app ENCODING = 'UTF8';"
    }
    $null = Invoke-Psql -Executable $psql -Port $script:PgPort -User "postgres" -Password $bootstrapPassword -Database "postgres" -Sql $databaseSql

    $connectionString = "Host=127.0.0.1;Port=$($script:PgPort);Database=gamenet_accounts;Username=gamenet_accounts_app;Password=$appPassword;Pooling=true;Timeout=15;Command Timeout=30"
    $null = Invoke-Psql -Executable $psql -Port $script:PgPort -User "gamenet_accounts_app" -Password $appPassword -Database "gamenet_accounts" -Sql "SELECT 1;"
    Protect-TextToFile -Value $connectionString -Path $ConnectionSecretPath -EntropyLabel $script:ConnectionEntropy
    if (Test-Path -LiteralPath $BootstrapSecretPath) {
        Remove-Item -LiteralPath $BootstrapSecretPath -Force -ErrorAction Stop
    }
    Write-PgLog ("GameNet database role/login test passed on 127.0.0.1:{0}; the connection was protected with DPAPI." -f $script:PgPort)
    Write-Host "GameNet PostgreSQL database initialized, registered and tested successfully."
}
catch {
    Write-PgLog ("POSTGRESQL SETUP FAILED: " + $_.Exception.ToString())
    if ($_.ScriptStackTrace) { Write-PgLog ("STACK: " + $_.ScriptStackTrace) }
    throw
}
