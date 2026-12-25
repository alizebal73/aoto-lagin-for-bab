[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet("Server", "Admin", "Client")]
    [string]$Role,
    [Parameter(Mandatory = $true)]
    [string]$PublishDirectory,
    [string]$InstallRoot = "$env:ProgramFiles\GameNet"
)

$ErrorActionPreference = "Stop"
$serviceName = "GameNetAccountsServer"
$expectedExe = switch ($Role) {
    "Server" { "GameNet.Accounts.Server.exe" }
    "Admin"  { "GameNet.Accounts.Admin.exe" }
    "Client" { "GameNet.Accounts.Client.exe" }
}
$destination = Join-Path $InstallRoot $Role
$staging = "$destination.__new"
$backup = "$destination.__previous"
$shortcutDirectory = Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs\GameNet"
$desktopShortcutDirectory = [Environment]::GetFolderPath([Environment+SpecialFolder]::CommonDesktopDirectory)
if ([string]::IsNullOrWhiteSpace($desktopShortcutDirectory)) {
    $desktopShortcutDirectory = [Environment]::GetFolderPath([Environment+SpecialFolder]::Desktop)
}
$logDirectory = Join-Path $env:ProgramData "GameNet\Logs"
$logPath = Join-Path $logDirectory ("install-{0}.log" -f $Role)
$source = $null
$sourceExe = $null
$installedExe = Join-Path $destination $expectedExe
$shortcutTransactions = New-Object 'System.Collections.Generic.List[object]'
$destinationBackedUp = $false
$newDestinationInstalled = $false
$previousServicePresent = $false
$previousServiceWasRunning = $false
$newServiceStarted = $false
$legacyTaskWasDisabled = $false
$firewallRuleCreated = $false
$firewallRuleName = "GameNet Offline - Block Internet - $expectedExe"

function Write-InstallLog {
    param([string]$Message)
    try {
        $line = (Get-Date).ToString("u") + " [" + $Role + "] " + $Message + [Environment]::NewLine
        [IO.File]::AppendAllText($logPath, $line, (New-Object Text.UTF8Encoding($false)))
    }
    catch {
        Write-Warning ("Could not write GameNet install log: " + $_.Exception.Message)
    }
}

function New-GameNetShortcutTransactional {
    param(
        [string]$ShortcutPath,
        [string]$TargetPath,
        [string]$WorkingDirectory,
        [string]$Description,
        [System.Collections.Generic.List[object]]$Transactions
    )

    $token = [Guid]::NewGuid().ToString("N")
    $temporaryPath = $ShortcutPath + "." + $token + ".new.lnk"
    $backupPath = $ShortcutPath + "." + $token + ".previous.lnk"
    $hadOriginal = Test-Path -LiteralPath $ShortcutPath -PathType Leaf
    $Transactions.Add([pscustomobject]@{
        ShortcutPath = $ShortcutPath
        TemporaryPath = $temporaryPath
        BackupPath = $backupPath
        HadOriginal = $hadOriginal
    })

    $shell = $null
    $shortcut = $null
    $verifyShortcut = $null
    try {
        $shell = New-Object -ComObject WScript.Shell
        $shortcut = $shell.CreateShortcut($temporaryPath)
        $shortcut.TargetPath = $TargetPath
        $shortcut.WorkingDirectory = $WorkingDirectory
        $shortcut.Description = $Description
        $shortcut.Save()

        if (-not (Test-Path -LiteralPath $temporaryPath -PathType Leaf)) {
            throw "Windows did not create the temporary shortcut: $temporaryPath."
        }

        $verifyShortcut = $shell.CreateShortcut($temporaryPath)
        if (-not [string]::Equals(
            [IO.Path]::GetFullPath($verifyShortcut.TargetPath),
            [IO.Path]::GetFullPath($TargetPath),
            [StringComparison]::OrdinalIgnoreCase)) {
            throw "The temporary shortcut points to an unexpected target."
        }

        [void][Runtime.InteropServices.Marshal]::ReleaseComObject($verifyShortcut)
        $verifyShortcut = $null
        if ($shortcut) {
            [void][Runtime.InteropServices.Marshal]::ReleaseComObject($shortcut)
            $shortcut = $null
        }

        if ($hadOriginal) {
            Move-Item -LiteralPath $ShortcutPath -Destination $backupPath -ErrorAction Stop
        }
        Move-Item -LiteralPath $temporaryPath -Destination $ShortcutPath -ErrorAction Stop

        if (-not (Test-Path -LiteralPath $ShortcutPath -PathType Leaf)) {
            throw "The final shortcut was not created: $ShortcutPath."
        }

        $verifyShortcut = $shell.CreateShortcut($ShortcutPath)
        if (-not [string]::Equals(
            [IO.Path]::GetFullPath($verifyShortcut.TargetPath),
            [IO.Path]::GetFullPath($TargetPath),
            [StringComparison]::OrdinalIgnoreCase)) {
            throw "The final shortcut target verification failed: $ShortcutPath."
        }
    }
    finally {
        if ($verifyShortcut) { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($verifyShortcut) }
        if ($shortcut) { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($shortcut) }
        if ($shell) { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($shell) }
    }
}

function Restore-ShortcutTransactions {
    param([System.Collections.Generic.List[object]]$Transactions)
    $failures = New-Object 'System.Collections.Generic.List[string]'
    for ($index = $Transactions.Count - 1; $index -ge 0; $index--) {
        $record = $Transactions[$index]
        try {
            if (Test-Path -LiteralPath $record.BackupPath -PathType Leaf) {
                if (Test-Path -LiteralPath $record.ShortcutPath) {
                    Remove-Item -LiteralPath $record.ShortcutPath -Force -ErrorAction Stop
                }
                Move-Item -LiteralPath $record.BackupPath -Destination $record.ShortcutPath -ErrorAction Stop
            }
            elseif (-not $record.HadOriginal -and (Test-Path -LiteralPath $record.ShortcutPath)) {
                Remove-Item -LiteralPath $record.ShortcutPath -Force -ErrorAction Stop
            }
            if (Test-Path -LiteralPath $record.TemporaryPath) {
                Remove-Item -LiteralPath $record.TemporaryPath -Force -ErrorAction Stop
            }
        }
        catch {
            $failures.Add(("{0}: {1}" -f $record.ShortcutPath, $_.Exception.Message))
        }
    }
    return ,$failures
}

function Commit-ShortcutTransactions {
    param([System.Collections.Generic.List[object]]$Transactions)
    foreach ($record in $Transactions) {
        try {
            if (Test-Path -LiteralPath $record.BackupPath) {
                Remove-Item -LiteralPath $record.BackupPath -Force -ErrorAction Stop
            }
            if (Test-Path -LiteralPath $record.TemporaryPath) {
                Remove-Item -LiteralPath $record.TemporaryPath -Force -ErrorAction Stop
            }
        }
        catch {
            Write-InstallLog ("Could not remove shortcut backup '{0}': {1}" -f $record.BackupPath,$_.Exception.Message)
        }
    }
}

function Stop-AndRemoveServerService {
    $currentService = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
    if ($null -eq $currentService) { return }

    if ($currentService.Status -ne "Stopped") {
        Stop-Service -Name $serviceName -Force -ErrorAction Stop
        $stopped = $false
        for ($attempt = 0; $attempt -lt 60; $attempt++) {
            $currentService = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
            if ($null -eq $currentService -or $currentService.Status -eq "Stopped") {
                $stopped = $true
                break
            }
            Start-Sleep -Milliseconds 500
        }
        if (-not $stopped) {
            throw "The existing GameNet Server service did not stop within 30 seconds."
        }
    }

    & sc.exe delete $serviceName | Out-Null
    $deleteExitCode = $LASTEXITCODE
    for ($attempt = 0; $attempt -lt 60; $attempt++) {
        if (-not (Get-Service -Name $serviceName -ErrorAction SilentlyContinue)) { return }
        Start-Sleep -Milliseconds 500
    }
    if (Get-Service -Name $serviceName -ErrorAction SilentlyContinue) {
        throw "The existing GameNet Server service could not be removed (sc.exe exit code $deleteExitCode)."
    }
}

function Start-InstalledServerService {
    param([string]$ExecutablePath)
    if (-not (Test-Path -LiteralPath $ExecutablePath -PathType Leaf)) {
        throw "The installed GameNet Server executable is missing: $ExecutablePath."
    }
    if (Get-Service -Name $serviceName -ErrorAction SilentlyContinue) {
        throw "A GameNet Server service already exists; refusing to register a duplicate service."
    }

    $binaryPath = '"' + $ExecutablePath + '"'
    New-Service -Name $serviceName -BinaryPathName $binaryPath -DisplayName "GameNet Accounts Server" -Description "Local GameNet account management API" -StartupType Automatic | Out-Null
    & sc.exe failure $serviceName reset= 86400 actions= restart/60000/restart/60000/restart/60000 | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "Could not configure Windows Service recovery actions."
    }

    Start-Service -Name $serviceName -ErrorAction Stop
    $started = $false
    for ($attempt = 0; $attempt -lt 60; $attempt++) {
        $currentService = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
        if ($null -ne $currentService -and $currentService.Status -eq "Running") {
            $started = $true
            break
        }
        Start-Sleep -Milliseconds 500
    }
    if (-not $started) {
        throw "GameNet Accounts Server did not reach Running state within 30 seconds."
    }
}

function Restore-PreviousServerService {
    param([bool]$WasPresent,[bool]$WasRunning,[string]$ExecutablePath)
    if (-not $WasPresent) { return }

    $existing = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
    if ($null -eq $existing) {
        if (-not (Test-Path -LiteralPath $ExecutablePath -PathType Leaf)) {
            throw "Previous GameNet Server executable is missing; service cannot be restored: $ExecutablePath."
        }
        $binaryPath = '"' + $ExecutablePath + '"'
        New-Service -Name $serviceName -BinaryPathName $binaryPath -DisplayName "GameNet Accounts Server" -Description "Local GameNet account management API" -StartupType Automatic | Out-Null
        & sc.exe failure $serviceName reset= 86400 actions= restart/60000/restart/60000/restart/60000 | Out-Null
        if ($LASTEXITCODE -ne 0) {
            throw "Could not restore Windows Service recovery actions."
        }
    }

    if ($WasRunning) {
        Start-Service -Name $serviceName -ErrorAction Stop
        $existing = Get-Service -Name $serviceName
        $existing.WaitForStatus([System.ServiceProcess.ServiceControllerStatus]::Running, [TimeSpan]::FromSeconds(30))
    }
}

try {
    New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null
    Write-InstallLog "Starting installation. Source='$PublishDirectory'; destination='$destination'."

    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw "Run this installer as Administrator."
    }
    if (-not (Test-Path -LiteralPath $PublishDirectory -PathType Container)) {
        throw "Publish directory does not exist: $PublishDirectory."
    }
    if (-not (Test-Path -LiteralPath $InstallRoot -PathType Container)) {
        New-Item -ItemType Directory -Path $InstallRoot -Force | Out-Null
    }

    $source = (Resolve-Path -LiteralPath $PublishDirectory).Path
    $sourceExe = Join-Path $source $expectedExe
    if (-not (Test-Path -LiteralPath $sourceExe -PathType Leaf)) {
        throw "Publish directory does not contain $($expectedExe): $sourceExe."
    }
    if ((Get-Item -LiteralPath $sourceExe).Length -le 0) {
        throw "Publish executable is empty: $sourceExe."
    }
    if ($Role -eq "Server") {
        $dbSecret = Join-Path $env:ProgramData "GameNet\Secrets\postgres.connection.dpapi"
        if (-not (Test-Path -LiteralPath $dbSecret -PathType Leaf)) {
            throw "The protected PostgreSQL connection is missing."
        }
    }

    if (Test-Path -LiteralPath $backup) {
        throw "A previous rollback folder already exists: $backup. Recover it before continuing."
    }
    if (Test-Path -LiteralPath $staging) {
        Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction Stop
    }
    $sourceItems = @(Get-ChildItem -LiteralPath $source -Force -ErrorAction Stop)
    if ($sourceItems.Count -eq 0) {
        throw "Publish directory is empty: $source."
    }

    New-Item -ItemType Directory -Path $staging -Force | Out-Null
    foreach ($item in $sourceItems) {
        Copy-Item -LiteralPath $item.FullName -Destination $staging -Recurse -Force -ErrorAction Stop
    }
    $stagedExe = Join-Path $staging $expectedExe
    if (-not (Test-Path -LiteralPath $stagedExe -PathType Leaf)) {
        throw "The staged installation is missing the required executable: $stagedExe."
    }
    if ((Get-FileHash -LiteralPath $sourceExe -Algorithm SHA256).Hash -ne
        (Get-FileHash -LiteralPath $stagedExe -Algorithm SHA256).Hash) {
        throw "The staged executable does not match the published executable."
    }
    Write-InstallLog "Staging copy validated."

    if ($Role -eq "Server") {
        $existingService = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
        if ($null -ne $existingService) {
            $previousServicePresent = $true
            $previousServiceWasRunning = ($existingService.Status -eq "Running")
        }

        $legacyTask = Get-ScheduledTask -TaskName $serviceName -ErrorAction SilentlyContinue
        if ($null -ne $legacyTask -and [bool]$legacyTask.Settings.Enabled) {
            Disable-ScheduledTask -TaskName $serviceName -ErrorAction Stop | Out-Null
            $legacyTaskWasDisabled = $true
        }

        Stop-AndRemoveServerService
    }

    if (Test-Path -LiteralPath $destination) {
        Move-Item -LiteralPath $destination -Destination $backup -ErrorAction Stop
        $destinationBackedUp = $true
    }
    Move-Item -LiteralPath $staging -Destination $destination -ErrorAction Stop
    $newDestinationInstalled = $true

    $installedExe = Join-Path $destination $expectedExe
    if (-not (Test-Path -LiteralPath $installedExe -PathType Leaf)) {
        throw "The installation copy did not create the expected executable: $installedExe."
    }
    if ((Get-FileHash -LiteralPath $sourceExe -Algorithm SHA256).Hash -ne
        (Get-FileHash -LiteralPath $installedExe -Algorithm SHA256).Hash) {
        throw "The installed executable does not match the published executable."
    }

    New-Item -ItemType Directory -Path $shortcutDirectory -Force | Out-Null
    if (-not [string]::IsNullOrWhiteSpace($desktopShortcutDirectory)) {
        New-Item -ItemType Directory -Path $desktopShortcutDirectory -Force | Out-Null
    }

    switch ($Role) {
        "Server" {
            Start-InstalledServerService -ExecutablePath $installedExe
            $newServiceStarted = $true
        }
        "Admin" {
            $startMenuLink = Join-Path $shortcutDirectory "Manager.lnk"
            New-GameNetShortcutTransactional -ShortcutPath $startMenuLink -TargetPath $installedExe -WorkingDirectory $destination -Description "GameNet manager dashboard" -Transactions $shortcutTransactions
            if (-not [string]::IsNullOrWhiteSpace($desktopShortcutDirectory)) {
                $desktopLink = Join-Path $desktopShortcutDirectory "GameNet Manager.lnk"
                New-GameNetShortcutTransactional -ShortcutPath $desktopLink -TargetPath $installedExe -WorkingDirectory $destination -Description "GameNet manager dashboard" -Transactions $shortcutTransactions
            }
        }
        "Client" {
            $startMenuLink = Join-Path $shortcutDirectory "GameNet Launcher.lnk"
            New-GameNetShortcutTransactional -ShortcutPath $startMenuLink -TargetPath $installedExe -WorkingDirectory $destination -Description "GameNet customer launcher" -Transactions $shortcutTransactions
            if (-not [string]::IsNullOrWhiteSpace($desktopShortcutDirectory)) {
                $desktopLink = Join-Path $desktopShortcutDirectory "GameNet Launcher.lnk"
                New-GameNetShortcutTransactional -ShortcutPath $desktopLink -TargetPath $installedExe -WorkingDirectory $destination -Description "GameNet customer launcher" -Transactions $shortcutTransactions
            }
        }
    }

    $existingFirewallRule = Get-NetFirewallRule -DisplayName $firewallRuleName -ErrorAction SilentlyContinue
    if ($null -eq $existingFirewallRule) {
        New-NetFirewallRule -DisplayName $firewallRuleName -Direction Outbound -Action Block -Program $installedExe -RemoteAddress Internet -Profile Any -Description "Block public Internet egress for this GameNet management executable; preserve private LAN." | Out-Null
        $firewallRuleCreated = $true
    }

    if ($Role -eq "Server") {
        $runningService = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
        if ($null -eq $runningService -or $runningService.Status -ne "Running") {
            throw "GameNet Accounts Server is not Running after installation."
        }
        if ($legacyTaskWasDisabled) {
            Unregister-ScheduledTask -TaskName $serviceName -Confirm:$false -ErrorAction Stop
            $legacyTaskWasDisabled = $false
        }
    }

    foreach ($record in $shortcutTransactions) {
        if (-not (Test-Path -LiteralPath $record.ShortcutPath -PathType Leaf)) {
            throw "Final verification failed; shortcut is missing: $($record.ShortcutPath)."
        }
    }
    if (-not (Test-Path -LiteralPath $installedExe -PathType Leaf)) {
        throw "Final verification failed; installed executable is missing: $installedExe."
    }

    if ($destinationBackedUp -and (Test-Path -LiteralPath $backup)) {
        try {
            Remove-Item -LiteralPath $backup -Recurse -Force -ErrorAction Stop
            $destinationBackedUp = $false
        }
        catch {
            Write-InstallLog ("Previous-version cleanup needs attention; keeping the verified new installation: " + $_.Exception.Message)
        }
    }
    Commit-ShortcutTransactions -Transactions $shortcutTransactions
    Write-InstallLog "Installation completed and final executable/service/shortcut checks passed."
    Write-Host "$Role installed successfully: $installedExe" -ForegroundColor Green
}
catch {
    $installError = $_
    Write-InstallLog ("Installation failed: " + $installError.Exception.ToString())
    $rollbackFailures = New-Object 'System.Collections.Generic.List[string]'

    if ($Role -eq "Server" -and $newDestinationInstalled) {
        try { Stop-AndRemoveServerService }
        catch { $rollbackFailures.Add("Could not stop/remove the new service: " + $_.Exception.Message) }
    }

    if ($newDestinationInstalled -and (Test-Path -LiteralPath $destination)) {
        try { Remove-Item -LiteralPath $destination -Recurse -Force -ErrorAction Stop }
        catch { $rollbackFailures.Add("Could not remove the failed installation folder: " + $_.Exception.Message) }
    }

    if ($destinationBackedUp -and (Test-Path -LiteralPath $backup)) {
        try {
            if (Test-Path -LiteralPath $destination) {
                throw "The destination still exists; refusing to overwrite it during rollback."
            }
            Move-Item -LiteralPath $backup -Destination $destination -ErrorAction Stop
            $destinationBackedUp = $false
        }
        catch { $rollbackFailures.Add("Could not restore the previous installation folder: " + $_.Exception.Message) }
    }

    $shortcutRollbackFailures = Restore-ShortcutTransactions -Transactions $shortcutTransactions
    foreach ($failure in $shortcutRollbackFailures) {
        $rollbackFailures.Add("Shortcut rollback failed: " + $failure)
    }

    if ($firewallRuleCreated) {
        try {
            Get-NetFirewallRule -DisplayName $firewallRuleName -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction Stop
        }
        catch { $rollbackFailures.Add("Could not remove the newly created firewall rule: " + $_.Exception.Message) }
    }

    if ($Role -eq "Server" -and $previousServicePresent) {
        try {
            $previousExe = Join-Path $destination $expectedExe
            if (Test-Path -LiteralPath $previousExe -PathType Leaf) {
                Restore-PreviousServerService -WasPresent $true -WasRunning $previousServiceWasRunning -ExecutablePath $previousExe
            }
        }
        catch { $rollbackFailures.Add("Could not restore the previous GameNet service: " + $_.Exception.Message) }

        if ($legacyTaskWasDisabled) {
            try { Enable-ScheduledTask -TaskName $serviceName -ErrorAction Stop | Out-Null }
            catch { $rollbackFailures.Add("Could not re-enable the previous scheduled task: " + $_.Exception.Message) }
        }
    }

    if ($rollbackFailures.Count -gt 0) {
        $message = "Installation failed: " + $installError.Exception.Message +
            " Rollback was incomplete: " + ($rollbackFailures -join " | ")
        Write-InstallLog $message
        throw $message
    }

    Write-InstallLog "Rollback completed; previous files and shortcuts were restored."
    throw $installError
}
finally {
    if (Test-Path -LiteralPath $staging) {
        Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue
    }
}
