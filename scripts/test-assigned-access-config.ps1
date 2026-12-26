$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$generator = Join-Path $repoRoot "scripts\new-assigned-access-config.ps1"
$applyScript = Join-Path $repoRoot "scripts\set-gamenet-assigned-access.ps1"
$outputPath = Join-Path ([System.IO.Path]::GetTempPath()) ("GameNet-AssignedAccess-" + [guid]::NewGuid().ToString("N") + ".xml")
$accountName = "GNKioskTest" + ([guid]::NewGuid().ToString("N").Substring(0, 7))
$passwordText = "Aa!" + [guid]::NewGuid().ToString("N") + "9z#"
$securePassword = ConvertTo-SecureString $passwordText -AsPlainText -Force
$createdUser = $false
$shortcutDirectory = Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs\GameNet"
$clientShortcut = Join-Path $shortcutDirectory "GameNet Launcher.lnk"
$createdShortcut = $false

try {
    New-LocalUser -Name $accountName -Password $securePassword -AccountNeverExpires -Description "GameNet Kiosk validation test" | Out-Null
    $createdUser = $true

    New-Item -ItemType Directory -Path $shortcutDirectory -Force | Out-Null
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($clientShortcut)
    $shortcut.TargetPath = Join-Path $env:WINDIR "System32\notepad.exe"
    $shortcut.WorkingDirectory = Join-Path $env:WINDIR "System32"
    $shortcut.Save()
    [void][System.Runtime.InteropServices.Marshal]::ReleaseComObject($shell)
    $createdShortcut = $true

    $clientPath = Join-Path $env:WINDIR "System32\notepad.exe"
    $allowedPath = Join-Path $env:WINDIR "System32\cmd.exe"
    if (-not (Test-Path -LiteralPath $clientPath -PathType Leaf) -or -not (Test-Path -LiteralPath $allowedPath -PathType Leaf)) {
        throw "Windows CI is missing an executable required by the Assigned Access validation test."
    }

    & $generator -CustomerAccount ".\$accountName" -ClientExecutablePath $clientPath -AllowedExecutablePaths @($allowedPath) -OutputPath $outputPath
    if (-not (Test-Path -LiteralPath $outputPath -PathType Leaf)) {
        throw "Assigned Access generator did not create its XML output."
    }

    $validationOutput = & $applyScript -Action Apply -XmlPath $outputPath -CustomerAccount ".\$accountName" -ConfirmApply -ValidateOnly
    $validation = $validationOutput | ConvertFrom-Json
    if (-not $validation.Valid -or $validation.CustomerAccount -ne ".\$accountName" -or $validation.AllowedExecutableCount -ne 2) {
        throw "Assigned Access preflight validation did not return the expected customer account or executable count."
    }
    if ($validation.ConfigurationChanged) {
        throw "ValidateOnly must never apply a Windows policy."
    }
    if ($validation.AutomaticRollbackMinutes -ne 15 -or
        -not $validation.AdministratorConfirmationRequired -or
        -not $validation.EmergencyRollbackAvailable) {
        throw "Kiosk recovery preflight did not report the expected 15-minute automatic rollback and administrator confirmation."
    }

    & $applyScript -Action TestRecovery -RecoveryTimeoutMinutes 5

    $invalidTimeoutRejected = $false
    try {
        & $applyScript -Action TestRecovery -RecoveryTimeoutMinutes 4
    }
    catch {
        $invalidTimeoutRejected = $true
    }
    if (-not $invalidTimeoutRejected) {
        throw "The recovery timer accepted a value below the safe minimum."
    }

    Write-Host "Assigned Access XML, preflight, safe timer bounds and SYSTEM recovery-task registration passed; no Windows policy was applied." -ForegroundColor Green
}
finally {
    if (Test-Path -LiteralPath $outputPath) {
        Remove-Item -LiteralPath $outputPath -Force -ErrorAction SilentlyContinue
    }
    if ($createdUser) {
        Remove-LocalUser -Name $accountName -ErrorAction SilentlyContinue
    }
    if ($createdShortcut -and (Test-Path -LiteralPath $clientShortcut)) {
        Remove-Item -LiteralPath $clientShortcut -Force -ErrorAction SilentlyContinue
    }
    $securePassword.Dispose()
    $passwordText = $null
}
