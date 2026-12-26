$ErrorActionPreference = "Stop"

$scriptPath = Join-Path $PSScriptRoot "stop-existing-service.ps1"
if (-not (Test-Path -LiteralPath $scriptPath -PathType Leaf)) {
    throw "The installer service-stop script is missing."
}

# Use a unique service name that cannot exist on the hosted Windows runner.
# This verifies that a fresh installation is allowed to continue without
# attempting to stop unrelated Windows services.
$missingServiceName = "GameNetInstallerMissingServiceTest-$([Guid]::NewGuid().ToString('N'))"
$existing = Get-Service -Name $missingServiceName -ErrorAction SilentlyContinue
if ($null -ne $existing) {
    throw "The test service name unexpectedly exists."
}

$arguments = @(
    "-NoLogo",
    "-NoProfile",
    "-NonInteractive",
    "-ExecutionPolicy",
    "Bypass",
    "-File",
    ('"' + $scriptPath + '"'),
    "-ServiceName",
    $missingServiceName,
    "-TimeoutSeconds",
    "5"
)

$powerShell = Join-Path $PSHOME "powershell.exe"
$process = Start-Process -FilePath $powerShell -ArgumentList $arguments -Wait -PassThru -NoNewWindow
if ($process.ExitCode -ne 0) {
    throw "A missing GameNet service should not block Setup. Exit code: $($process.ExitCode)."
}

Write-Host "Installer service preflight passed: a missing prior GameNet service is treated as a fresh install." -ForegroundColor Green
