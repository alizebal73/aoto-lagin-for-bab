$ErrorActionPreference = "Stop"

$helperPath = Join-Path $PSScriptRoot "setup-postgresql.ps1"
$tokens = $null
$parseErrors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile(
    $helperPath,
    [ref]$tokens,
    [ref]$parseErrors
)
if ($parseErrors.Count -gt 0) {
    throw "setup-postgresql.ps1 contains PowerShell parse errors."
}

# Load only the two pure service-discovery functions; no services are changed by this test.
foreach ($functionName in @("Get-ServiceDataDirectory","Find-GameNetPostgreSqlService")) {
    $functionAst = $ast.Find({
        param($node)
        $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
            $node.Name -eq $functionName
    }, $true)
    if ($null -eq $functionAst) {
        throw ("PostgreSQL service discovery function was not found: " + $functionName)
    }
    Invoke-Expression $functionAst.Extent.Text
}

$script:DataDirectory = "C:\ProgramData\GameNet\PostgreSQL17\data"
$script:mockServices = @()

function Get-CimInstance {
    [CmdletBinding()]
    param([string]$ClassName,[string]$Filter)
    return @($script:mockServices)
}

$script:mockServices = @(
    [pscustomobject]@{
        Name = "postgresql-x64-17"
        PathName = '"C:\Program Files\PostgreSQL\17\bin\pg_ctl.exe" runservice -N "postgresql-x64-17" -D "C:\ProgramData\GameNet\PostgreSQL17\data" -w'
    }
)
$found = Find-GameNetPostgreSqlService
if ($null -eq $found -or $found.Name -ne "postgresql-x64-17") {
    throw "A PostgreSQL service using GameNet's exact data directory was not detected."
}

# An unrelated PostgreSQL service must remain unclaimed and untouched.
$script:mockServices = @(
    [pscustomobject]@{
        Name = "postgresql-x64-17"
        PathName = '"C:\Program Files\PostgreSQL\17\bin\pg_ctl.exe" runservice -N "postgresql-x64-17" -D "C:\Program Files\PostgreSQL\17\data" -w'
    }
)
$unrelated = Find-GameNetPostgreSqlService
if ($null -ne $unrelated) {
    throw "An unrelated PostgreSQL service was incorrectly identified as GameNet's service."
}

$script:mockServices = @()
$missing = Find-GameNetPostgreSqlService
if ($null -ne $missing) {
    throw "A missing PostgreSQL service should return null for a fresh GameNet installation."
}

$script:mockServices = @(
    [pscustomobject]@{
        Name = "postgresql-x64-17"
        PathName = '"C:\Program Files\PostgreSQL\17\bin\pg_ctl.exe" runservice -N "postgresql-x64-17" -D "C:\ProgramData\GameNet\PostgreSQL17\data" -w'
    },
    [pscustomobject]@{
        Name = "GameNetPostgreSQL17-duplicate"
        PathName = '"C:\Program Files\GameNetDatabase\PostgreSQL17\bin\pg_ctl.exe" runservice -N "GameNetPostgreSQL17-duplicate" -D "C:\ProgramData\GameNet\PostgreSQL17\data" -w'
    }
)
$ambiguousRejected = $false
try {
    $null = Find-GameNetPostgreSqlService
}
catch {
    $ambiguousRejected = $_.Exception.Message -like "Multiple PostgreSQL services point to GameNet*"
}
if (-not $ambiguousRejected) {
    throw "Multiple PostgreSQL services pointing to GameNet's data directory were not rejected."
}

Write-Host "PostgreSQL service discovery and isolation tests passed." -ForegroundColor Green
