# Start the local-only development API from the repository root.
$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repoRoot "src\GameNet.Accounts.Server\GameNet.Accounts.Server.csproj"

Push-Location $repoRoot
try {
    & dotnet run --project $project
    if ($LASTEXITCODE -ne 0) {
        throw "GameNet Accounts Server exited with code $LASTEXITCODE."
    }
}
finally {
    Pop-Location
}
