# Run from any directory: this script locates the repository root automatically.
$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$solution = Join-Path $repoRoot "GameNet.Accounts.sln"

Push-Location $repoRoot
try {
    $sdkVersion = (& dotnet --version).Trim()
    if ($LASTEXITCODE -ne 0 -or $sdkVersion -notmatch '^10\.') {
        throw "The .NET 10 SDK is required. Detected: $sdkVersion"
    }

    Write-Host "Using .NET SDK $sdkVersion" -ForegroundColor Cyan

    & dotnet restore $solution
    if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed." }

    & dotnet build $solution --configuration Release --no-restore
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed." }

    & dotnet test $solution --configuration Release --no-build
    if ($LASTEXITCODE -ne 0) { throw "dotnet test failed." }

    Write-Host "Restore, build, and tests completed successfully." -ForegroundColor Green
}
finally {
    Pop-Location
}
