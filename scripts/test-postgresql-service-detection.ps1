$ErrorActionPreference = "Stop"

$setupServerPath = Join-Path $PSScriptRoot "setup-server.ps1"
$tokens = $null
$parseErrors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile(
    $setupServerPath,
    [ref]$tokens,
    [ref]$parseErrors
)
if ($parseErrors.Count -gt 0) {
    throw "setup-server.ps1 contains PowerShell parse errors."
}

$helperAst = $ast.Find({
    param($node)
    $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
        $node.Name -eq "Get-PostgreSqlServiceForDataDirectory"
}, $true)
if ($null -eq $helperAst) {
    throw "PostgreSQL service discovery helper was not found."
}

# Load only the helper; do not execute the full server setup in this test.
Invoke-Expression $helperAst.Extent.Text

$script:mockServices = @()
$script:mockControllerNames = @()

function Get-CimInstance {
    [CmdletBinding()]
    param([string]$ClassName)
    return @($script:mockServices)
}

function Get-Service {
    [CmdletBinding()]
    param([string]$Name)
    if ($script:mockControllerNames -contains $Name) {
        return [pscustomobject]@{
            Name = $Name
            Status = "Running"
        }
    }
    return $null
}

function Write-SetupLog {
    param([string]$Message)
}

$targetData = "C:\ProgramData\GameNet\PostgreSQL17\data"
$script:mockServices = @(
    [pscustomobject]@{
        Name = "postgresql-x64-17"
        PathName = '"C:\Program Files\PostgreSQL\17\bin\pg_ctl.exe" runservice -N "postgresql-x64-17" -D "C:\ProgramData\GameNet\PostgreSQL17\data" -w'
    }
)
$script:mockControllerNames = @("postgresql-x64-17")
$found = Get-PostgreSqlServiceForDataDirectory -DataDirectory $targetData
if ($null -eq $found -or $found.Name -ne "postgresql-x64-17") {
    throw "A PostgreSQL service with GameNet's exact data directory was not detected."
}

$script:mockServices = @(
    [pscustomobject]@{
        Name = "postgresql-x64-17"
        PathName = '"C:\Program Files\PostgreSQL\17\bin\pg_ctl.exe" runservice -N "postgresql-x64-17" -D "C:\Program Files\PostgreSQL\17\data" -w'
    }
)
try {
    $null = Get-PostgreSqlServiceForDataDirectory -DataDirectory $targetData
    throw "An unrelated PostgreSQL 17 service should have been rejected."
}
catch {
    if ($_.Exception.Message -notlike "A PostgreSQL 17 service already exists*") {
        throw
    }
}

$script:mockServices = @()
$script:mockControllerNames = @()
$missing = Get-PostgreSqlServiceForDataDirectory -DataDirectory $targetData
if ($null -ne $missing) {
    throw "A missing PostgreSQL service should return null for a fresh installation."
}

$script:mockServices = @(
    [pscustomobject]@{
        Name = "postgresql-x64-17"
        PathName = '"C:\Program Files\PostgreSQL\17\bin\pg_ctl.exe" runservice -N "postgresql-x64-17" -D "C:\ProgramData\GameNet\PostgreSQL17\data" -w'
    },
    [pscustomobject]@{
        Name = "GameNetPostgreSQL17-duplicate"
        PathName = '"C:\Program Files\PostgreSQL\17\bin\pg_ctl.exe" runservice -N "GameNetPostgreSQL17-duplicate" -D "C:\ProgramData\GameNet\PostgreSQL17\data" -w'
    }
)
$script:mockControllerNames = @("postgresql-x64-17", "GameNetPostgreSQL17-duplicate")
try {
    $null = Get-PostgreSqlServiceForDataDirectory -DataDirectory $targetData
    throw "Ambiguous PostgreSQL service registration should have been rejected."
}
catch {
    if ($_.Exception.Message -notlike "More than one PostgreSQL 17 service*") {
        throw
    }
}

Write-Host "PostgreSQL service discovery and isolation tests passed." -ForegroundColor Green
