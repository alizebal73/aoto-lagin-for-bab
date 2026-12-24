$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$solution = Join-Path $repoRoot "GameNet.Accounts.sln"
$publishRoot = Join-Path $repoRoot "artifacts\publish"

Push-Location $repoRoot
try {
    $sdkVersion = (& dotnet --version).Trim()
    if ($LASTEXITCODE -ne 0 -or $sdkVersion -notmatch '^10\.') {
        throw "The .NET 10 SDK is required. Detected: $sdkVersion"
    }

    & dotnet restore $solution --runtime win-x64
    if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed." }
    & dotnet build $solution --configuration Release --runtime win-x64 --no-restore
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed." }
    & dotnet test $solution --configuration Release --runtime win-x64 --no-build
    if ($LASTEXITCODE -ne 0) { throw "dotnet test failed." }

    if (Test-Path $publishRoot) { Remove-Item $publishRoot -Recurse -Force }
    New-Item -ItemType Directory -Path $publishRoot -Force | Out-Null

    $targets = @(
        @{ Name = "Server"; Project = "src\GameNet.Accounts.Server\GameNet.Accounts.Server.csproj" },
        @{ Name = "Admin"; Project = "src\GameNet.Accounts.Admin\GameNet.Accounts.Admin.csproj" },
        @{ Name = "Client"; Project = "src\GameNet.Accounts.Client\GameNet.Accounts.Client.csproj" }
    )
    foreach ($target in $targets) {
        $arguments = @("publish", (Join-Path $repoRoot $target.Project),
            "--configuration", "Release", "--runtime", "win-x64", "--self-contained", "true",
            "--no-restore", "--output", (Join-Path $publishRoot $target.Name))
        & dotnet @arguments
        if ($LASTEXITCODE -ne 0) { throw "Publishing $($target.Name) failed." }
    }
    Write-Host "Self-contained Server/Admin/Client outputs are ready in artifacts\publish." -ForegroundColor Green
}
finally { Pop-Location }
