[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet("Apply", "Confirm", "Rollback", "TestRecovery")]
    [string]$Action,
    [string]$XmlPath,
    [string]$CustomerAccount,
    [switch]$ConfirmApply,
    [switch]$ConfirmKioskTestPassed,
    [switch]$ValidateOnly,
    [switch]$RunAsSystem,
    [switch]$AutoRollback,
    [ValidateRange(5, 60)]
    [int]$RecoveryTimeoutMinutes = 15,
    [string]$StateRoot = "$env:ProgramData\GameNet\Kiosk"
)

$ErrorActionPreference = "Stop"
$namespaceName = "root\cimv2\mdm\dmmap"
$className = "MDM_AssignedAccess"
$systemSid = "S-1-5-18"
$backupPath = Join-Path $StateRoot "assigned-access-backup.json"
$xmlStatePath = Join-Path $StateRoot "assigned-access.xml"
$resultPath = Join-Path $StateRoot "last-operation.json"
$activeMarkerPath = Join-Path $StateRoot "assigned-access-active.flag"
$confirmedPath = Join-Path $StateRoot "assigned-access-confirmed.flag"
$recoveryLockPath = Join-Path $StateRoot "recovery.lock"
$autoRollbackTaskName = "GameNet-AssignedAccess-AutoRollback"
$expectedStateRoot = [System.IO.Path]::GetFullPath((Join-Path $env:ProgramData "GameNet\Kiosk"))
$resolvedStateRoot = [System.IO.Path]::GetFullPath($StateRoot)
if (-not [string]::Equals($expectedStateRoot, $resolvedStateRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "StateRoot must be the protected ProgramData\GameNet\Kiosk directory."
}

function Assert-Administrator {
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw "Run this script from an elevated PowerShell window."
    }
}

function Test-SupportedWindows {
    $os = Get-CimInstance -ClassName Win32_OperatingSystem
    $caption = [string]$os.Caption
    $build = [int]$os.BuildNumber
    $productType = [int]$os.ProductType
    $supportedEdition = $caption -match "Pro|Enterprise|Education|IoT Enterprise"
    $supported = $productType -eq 1 -and $build -ge 16299 -and $supportedEdition

    $uac = Get-ItemProperty -LiteralPath "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System" -Name EnableLUA -ErrorAction Stop
    if ([int]$uac.EnableLUA -ne 1 -and $Action -eq "Apply" -and -not $ValidateOnly) {
        throw "Windows User Account Control must remain enabled for Assigned Access."
    }
    if (-not $supported -and $Action -eq "Apply" -and -not $ValidateOnly) {
        throw "This Windows edition/build is not supported for Assigned Access restricted-user experience."
    }

    return [pscustomobject]@{
        Supported = $supported
        Caption = $caption
        BuildNumber = $build
        ProductType = $productType
    }
}

function Get-LocalKioskUser {
    param([string]$Account)
    $name = $Account.Trim()
    if ($name.StartsWith(".\")) {
        $name = $name.Substring(2)
    }
    elseif ($name.Contains("\")) {
        $parts = $name.Split('\')
        if ($parts.Count -ne 2 -or $parts[0] -ne $env:COMPUTERNAME) {
            throw "Only a local customer account on this computer is accepted."
        }
        $name = $parts[1]
    }

    $user = Get-LocalUser -Name $name -ErrorAction Stop
    if (-not $user.Enabled) {
        throw "The customer account is disabled."
    }

    $administratorsGroup = Get-LocalGroup -SID ([Security.Principal.SecurityIdentifier]::new("S-1-5-32-544"))
    $adminMembers = @(Get-LocalGroupMember -Group $administratorsGroup.Name -ErrorAction Stop)
    if ($adminMembers | Where-Object { $_.SID -and $_.SID.Value -eq $user.SID.Value }) {
        throw "The customer account is a member of local Administrators. Use a standard account."
    }

    $hasSeparateEnabledLocalAdmin = $false
    foreach ($member in $adminMembers) {
        if (-not $member.SID -or $member.SID.Value -eq $user.SID.Value -or $member.ObjectClass -ne "User") {
            continue
        }

        $localAdminName = [string]$member.Name
        if ($localAdminName.Contains("\")) {
            $localAdminName = $localAdminName.Substring($localAdminName.LastIndexOf("\") + 1)
        }
        $localAdmin = Get-LocalUser -Name $localAdminName -ErrorAction SilentlyContinue
        if ($null -ne $localAdmin -and $localAdmin.Enabled) {
            $hasSeparateEnabledLocalAdmin = $true
            break
        }
    }
    if (-not $hasSeparateEnabledLocalAdmin) {
        throw "No separate enabled local administrator account was found. Enable and test a local administrator account before enabling Kiosk."
    }

    return @{
        User = $user
        AccountValue = ".\$name"
        Name = $name
    }
}

function Read-AndValidateConfiguration {
    param([string]$Path, [string]$ExpectedAccount)
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Assigned Access XML file was not found."
    }

    $settings = New-Object System.Xml.XmlReaderSettings
    $settings.DtdProcessing = [System.Xml.DtdProcessing]::Prohibit
    $settings.XmlResolver = $null
    $reader = [System.Xml.XmlReader]::Create((Resolve-Path -LiteralPath $Path).Path, $settings)
    try {
        $xml = New-Object System.Xml.XmlDocument
        $xml.XmlResolver = $null
        $xml.Load($reader)
    }
    finally {
        $reader.Dispose()
    }

    if ($xml.DocumentElement.LocalName -ne "AssignedAccessConfiguration" -or
        $xml.DocumentElement.NamespaceURI -ne "http://schemas.microsoft.com/AssignedAccess/2017/config") {
        throw "The XML root is not a valid AssignedAccessConfiguration document."
    }

    $ns = New-Object System.Xml.XmlNamespaceManager($xml.NameTable)
    $ns.AddNamespace("aa", "http://schemas.microsoft.com/AssignedAccess/2017/config")
    $accountNode = $xml.SelectSingleNode("/aa:AssignedAccessConfiguration/aa:Configs/aa:Config/aa:Account", $ns)
    if ($null -eq $accountNode -or $accountNode.InnerText -ne $ExpectedAccount) {
        throw "The Assigned Access XML must target the selected local customer account: $ExpectedAccount"
    }

    $apps = $xml.SelectNodes("/aa:AssignedAccessConfiguration/aa:Profiles/aa:Profile/aa:AllAppsList/aa:AllowedApps/aa:App", $ns)
    if ($apps.Count -lt 1) {
        throw "The restricted-user profile does not contain any allowed applications."
    }

    foreach ($app in $apps) {
        $pathValue = $app.GetAttribute("DesktopAppPath")
        if ([string]::IsNullOrWhiteSpace($pathValue)) {
            throw "Only explicit local DesktopAppPath entries are supported by this installer."
        }
        if ($pathValue.StartsWith("\\")) {
            throw "Network/UNC application paths are not accepted in the Kiosk allow-list."
        }
        if (-not [System.IO.Path]::IsPathRooted($pathValue)) {
            throw "Every allowed desktop application path must be fully qualified."
        }
        if (-not (Test-Path -LiteralPath $pathValue -PathType Leaf)) {
            throw "An allowed executable is not present on this PC: $pathValue"
        }
        if ([System.IO.Path]::GetExtension($pathValue) -ine ".exe") {
            throw "Only .exe paths are accepted in the Kiosk allow-list."
        }
    }

    return [pscustomobject]@{
        Account = $ExpectedAccount
        AllowedExecutableCount = $apps.Count
    }
}

function Protect-StateDirectory {
    New-Item -ItemType Directory -Path $StateRoot -Force | Out-Null
    & icacls.exe $StateRoot /inheritance:r /grant:r "*S-1-5-18:(OI)(CI)(F)" "*S-1-5-32-544:(OI)(CI)(F)" | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "Could not restrict access to the Kiosk backup directory."
    }
}

function Write-OperationResult {
    param([bool]$Success, [string]$Message)
    $result = [pscustomobject]@{
        Success = $Success
        Action = $Action
        CompletedAtUtc = (Get-Date).ToUniversalTime().ToString("o")
        Message = $Message
    }
    [System.IO.File]::WriteAllText(
        $resultPath,
        ($result | ConvertTo-Json -Depth 4),
        (New-Object System.Text.UTF8Encoding($false)))
}


function Enter-RecoveryLock {
    Protect-StateDirectory
    $deadline = (Get-Date).AddSeconds(30)
    while ((Get-Date) -lt $deadline) {
        try {
            return [System.IO.File]::Open($recoveryLockPath, [System.IO.FileMode]::OpenOrCreate, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None)
        }
        catch [System.IO.IOException] {
            Start-Sleep -Milliseconds 250
        }
    }
    throw "Another GameNet Kiosk recovery operation is running. Try again after it finishes."
}

function Unregister-AutoRollbackTask {
    param([string]$TaskName)
    if ([string]::IsNullOrWhiteSpace($TaskName)) { $TaskName = $autoRollbackTaskName }
    $task = Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue
    if ($null -ne $task) {
        Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false -ErrorAction Stop
    }
}

function Register-AutoRollbackTask {
    param(
        [ValidateRange(5, 60)][int]$Minutes,
        [string]$TaskName
    )
    if ([string]::IsNullOrWhiteSpace($TaskName)) { $TaskName = $autoRollbackTaskName }
    if (Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue) {
        throw "A previous GameNet Kiosk recovery task still exists. Review Task Scheduler before applying Kiosk again."
    }
    $scriptPath = (Resolve-Path -LiteralPath $PSCommandPath).Path
    $escapedScript = '"' + $scriptPath + '"'
    $escapedState = '"' + $StateRoot + '"'
    $arguments = "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $escapedScript -Action Rollback -RunAsSystem -AutoRollback -StateRoot $escapedState"
    $powerShellPath = Join-Path $env:WINDIR "System32\WindowsPowerShell\v1.0\powershell.exe"
    $taskAction = New-ScheduledTaskAction -Execute $powerShellPath -Argument $arguments
    $trigger = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes($Minutes)
    $principal = New-ScheduledTaskPrincipal -UserId "SYSTEM" -LogonType ServiceAccount -RunLevel Highest
    $settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit (New-TimeSpan -Minutes 5) -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
    Register-ScheduledTask -TaskName $TaskName -Action $taskAction -Trigger $trigger -Principal $principal -Settings $settings -Description "Restore the previous Assigned Access policy unless a GameNet administrator confirms the kiosk test." -Force | Out-Null
    if (-not (Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue)) {
        throw "The automatic Kiosk recovery task could not be verified."
    }
}

function Invoke-SystemOperation {
    param([string]$SelectedAction)
    if ([System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value -ne $systemSid) {
        throw "MDM Bridge operations must run as LocalSystem."
    }

    Protect-StateDirectory
    if ($SelectedAction -eq "Rollback" -and $AutoRollback -and (Test-Path -LiteralPath $confirmedPath -PathType Leaf)) {
        Write-OperationResult -Success $true -Message "Automatic rollback was cancelled because an administrator confirmed the kiosk test."
        try { Unregister-AutoRollbackTask } catch {}
        return
    }
    if ($SelectedAction -eq "Rollback" -and $AutoRollback -and -not (Test-Path -LiteralPath $backupPath -PathType Leaf)) {
        Write-OperationResult -Success $true -Message "Automatic rollback found no pending backup; no policy change was made."
        try { Unregister-AutoRollbackTask } catch {}
        return
    }
    $instance = Get-CimInstance -Namespace $namespaceName -ClassName $className -ErrorAction Stop |
        Where-Object { $_.InstanceID -eq "AssignedAccess" -and $_.ParentID -match "Vendor/MSFT" } |
        Select-Object -First 1
    if ($null -eq $instance) {
        throw "The Windows MDM Assigned Access WMI Bridge instance was not found."
    }

    if ($SelectedAction -eq "Apply") {
        if ((Test-Path -LiteralPath $backupPath -PathType Leaf) -or (Test-Path -LiteralPath $activeMarkerPath -PathType Leaf)) {
            throw "An Assigned Access backup already exists. Roll it back before applying another configuration."
        }

        $backup = [pscustomobject]@{
            CapturedAtUtc = (Get-Date).ToUniversalTime().ToString("o")
            WasConfigured = -not [string]::IsNullOrWhiteSpace([string]$instance.Configuration)
            PreviousConfiguration = [string]$instance.Configuration
        }
        [System.IO.File]::WriteAllText(
            $backupPath,
            ($backup | ConvertTo-Json -Depth 4),
            (New-Object System.Text.UTF8Encoding($false)))

        $configurationXml = [System.IO.File]::ReadAllText($xmlStatePath, [System.Text.Encoding]::UTF8)
        $instance.Configuration = [System.Net.WebUtility]::HtmlEncode($configurationXml)
        Set-CimInstance -CimInstance $instance -ErrorAction Stop | Out-Null
        [System.IO.File]::WriteAllText($activeMarkerPath, (Get-Date).ToUniversalTime().ToString("o"), (New-Object System.Text.UTF8Encoding($false)))
        Write-OperationResult -Success $true -Message "Assigned Access XML was submitted. Sign out and sign in as the customer account to test."
        return
    }

    if (-not (Test-Path -LiteralPath $backupPath -PathType Leaf)) {
        throw "No previous Assigned Access backup was found."
    }

    $backup = Get-Content -LiteralPath $backupPath -Raw | ConvertFrom-Json
    if ([bool]$backup.WasConfigured) {
        $instance.Configuration = [string]$backup.PreviousConfiguration
    }
    else {
        $instance.Configuration = $null
    }
    Set-CimInstance -CimInstance $instance -ErrorAction Stop | Out-Null

    $archive = Join-Path $StateRoot ("assigned-access-backup-restored-" + (Get-Date -Format "yyyyMMdd-HHmmss") + ".json")
    Move-Item -LiteralPath $backupPath -Destination $archive -Force
    if (Test-Path -LiteralPath $activeMarkerPath) { Remove-Item -LiteralPath $activeMarkerPath -Force }
    if (Test-Path -LiteralPath $confirmedPath) { Remove-Item -LiteralPath $confirmedPath -Force }
    try { Unregister-AutoRollbackTask } catch {}
    Write-OperationResult -Success $true -Message "The previous Assigned Access configuration was restored. Sign out or reboot to verify."
}

if ($RunAsSystem) {
    $recoveryLock = $null
    try {
        $recoveryLock = Enter-RecoveryLock
        Invoke-SystemOperation -SelectedAction $Action
        exit 0
    }
    catch {
        try { Write-OperationResult -Success $false -Message $_.Exception.Message } catch {}
        exit 1
    }
    finally {
        if ($null -ne $recoveryLock) { $recoveryLock.Dispose() }
    }
}

Assert-Administrator
$osStatus = Test-SupportedWindows

if ($Action -eq "TestRecovery") {
    $testTaskName = "GameNet-AssignedAccess-RecoveryTest-" + $PID + "-" + [Guid]::NewGuid().ToString("N")
    try {
        Register-AutoRollbackTask -Minutes $RecoveryTimeoutMinutes -TaskName $testTaskName
        $testTask = Get-ScheduledTask -TaskName $testTaskName -ErrorAction Stop
        $taskArguments = [string]$testTask.Actions[0].Arguments
        $systemPrincipal = [string]$testTask.Principal.UserId
        if (($systemPrincipal -notmatch "(?i)SYSTEM$|S-1-5-18$") -or
            -not $testTask.Settings.StartWhenAvailable -or
            $taskArguments -notmatch "-Action Rollback" -or
            $taskArguments -notmatch "-AutoRollback") {
            throw "The scheduled recovery task does not have the expected SYSTEM principal, rollback action or StartWhenAvailable setting."
        }
        Write-Host "Scheduled recovery task registration passed; no Assigned Access policy was changed." -ForegroundColor Green
    }
    finally {
        $testTask = Get-ScheduledTask -TaskName $testTaskName -ErrorAction SilentlyContinue
        if ($null -ne $testTask -and $testTask.State -eq "Running") {
            Stop-ScheduledTask -TaskName $testTaskName -ErrorAction SilentlyContinue
        }
        Unregister-AutoRollbackTask -TaskName $testTaskName
    }
    return
}

if ($Action -eq "Confirm") {
    if (-not $ConfirmKioskTestPassed) {
        throw "Confirm requires -ConfirmKioskTestPassed. Only confirm after signing in as GameNetPlayer, testing the allowed apps, and returning to the administrator account."
    }

    $recoveryLock = $null
    try {
        $recoveryLock = Enter-RecoveryLock
        if (-not (Test-Path -LiteralPath $backupPath -PathType Leaf) -or
            -not (Test-Path -LiteralPath $activeMarkerPath -PathType Leaf)) {
            throw "There is no active GameNet Kiosk policy waiting for administrator confirmation."
        }
        [System.IO.File]::WriteAllText($confirmedPath, (Get-Date).ToUniversalTime().ToString("o"), (New-Object System.Text.UTF8Encoding($false)))
        try {
            Unregister-AutoRollbackTask
        }
        catch {
            Write-Warning ("The confirmation was saved, so automatic rollback will not run. The scheduled task could not be removed: " + $_.Exception.Message)
        }
        Write-OperationResult -Success $true -Message "The Kiosk test was confirmed. Automatic rollback is cancelled; the manual rollback backup is retained."
        Write-Host "Kiosk test confirmed. Automatic rollback cancelled; manual rollback remains available." -ForegroundColor Green
    }
    finally {
        if ($null -ne $recoveryLock) { $recoveryLock.Dispose() }
    }
    return
}

if ($Action -eq "Apply" -and $env:SESSIONNAME -like "RDP-*") {
    throw "Do not apply or roll back Kiosk over Remote Desktop. Use a local console session with a tested administrator account."
}

if ($Action -eq "Apply") {
    if (-not $ConfirmApply) {
        throw "Applying device policy requires the explicit -ConfirmApply switch."
    }
    if ([string]::IsNullOrWhiteSpace($CustomerAccount)) {
        throw "CustomerAccount is required for Apply."
    }

    $kiosk = Get-LocalKioskUser -Account $CustomerAccount
    $validation = Read-AndValidateConfiguration -Path $XmlPath -ExpectedAccount $kiosk.AccountValue
    if ($ValidateOnly) {
        [pscustomobject]@{
            Valid = $true
            CustomerAccount = $kiosk.AccountValue
            AllowedExecutableCount = $validation.AllowedExecutableCount
            WindowsEdition = $osStatus.Caption
            AssignedAccessSupported = $osStatus.Supported
            AutomaticRollbackMinutes = $RecoveryTimeoutMinutes
            AdministratorConfirmationRequired = $true
            EmergencyRollbackAvailable = $true
            ConfigurationChanged = $false
        } | ConvertTo-Json -Depth 4
        return
    }
    if (-not $osStatus.Supported) {
        throw "This Windows edition/build is not supported for applying Assigned Access."
    }

    Protect-StateDirectory
    if (Test-Path -LiteralPath $backupPath -PathType Leaf) {
        throw "A previous Kiosk backup exists. Roll it back before applying another configuration."
    }
    if (Test-Path -LiteralPath $activeMarkerPath -PathType Leaf) {
        throw "A GameNet Kiosk policy is already active. Confirm it or roll it back first."
    }
    $staleRecoveryTask = Get-ScheduledTask -TaskName $autoRollbackTaskName -ErrorAction SilentlyContinue
    if ($null -ne $staleRecoveryTask) {
        if ($staleRecoveryTask.State -eq "Running") {
            throw "The previous Kiosk recovery task is still running. Wait for it to finish."
        }
        Unregister-AutoRollbackTask
    }
    if (Test-Path -LiteralPath $confirmedPath) { Remove-Item -LiteralPath $confirmedPath -Force }
    Copy-Item -LiteralPath $XmlPath -Destination $xmlStatePath -Force
    Register-AutoRollbackTask -Minutes $RecoveryTimeoutMinutes -TaskName $autoRollbackTaskName
}
elseif ($ValidateOnly) {
    throw "-ValidateOnly is supported only with -Action Apply."
}
elseif (-not (Test-Path -LiteralPath $backupPath -PathType Leaf)) {
    throw "No Assigned Access backup is present. Nothing can be safely restored."
}

Protect-StateDirectory
if (Test-Path -LiteralPath $resultPath) {
    Remove-Item -LiteralPath $resultPath -Force
}

$taskName = "GameNet-AssignedAccess-" + [Guid]::NewGuid().ToString("N")
$scriptPath = (Resolve-Path -LiteralPath $PSCommandPath).Path
$escapedScript = '"' + $scriptPath + '"'
$escapedState = '"' + $StateRoot + '"'
$escapedXml = '"' + $xmlStatePath + '"'
$argumentText = "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $escapedScript -Action $Action -RunAsSystem -StateRoot $escapedState -XmlPath $escapedXml"
$powerShellPath = Join-Path $env:WINDIR "System32\WindowsPowerShell\v1.0\powershell.exe"
$scheduledAction = New-ScheduledTaskAction -Execute $powerShellPath -Argument $argumentText
$systemPrincipal = New-ScheduledTaskPrincipal -UserId "SYSTEM" -LogonType ServiceAccount -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit (New-TimeSpan -Minutes 3) -StartWhenAvailable
Register-ScheduledTask -TaskName $taskName -Action $scheduledAction -Principal $systemPrincipal -Settings $settings -Force | Out-Null

$operationResult = $null
try {
    Start-ScheduledTask -TaskName $taskName
    $deadline = (Get-Date).AddSeconds(90)
    while ((Get-Date) -lt $deadline) {
        if (Test-Path -LiteralPath $resultPath -PathType Leaf) {
            $operationResult = Get-Content -LiteralPath $resultPath -Raw | ConvertFrom-Json
            break
        }
        Start-Sleep -Milliseconds 500
    }

    if ($null -eq $operationResult) {
        throw "The LocalSystem Assigned Access task did not return a result within 90 seconds. No success is assumed. Check Task Scheduler task '$taskName' and $resultPath."
    }
    if (-not $operationResult.Success) {
        if (-not (Test-Path -LiteralPath $backupPath -PathType Leaf)) {
            try { Unregister-AutoRollbackTask } catch {}
        }
        throw "Windows rejected the Assigned Access operation: $($operationResult.Message)"
    }

    Write-Host $operationResult.Message -ForegroundColor Green
    Write-Host "Kiosk policy state and rollback data are stored under: $StateRoot"
    Write-Host "Automatic rollback is armed for $RecoveryTimeoutMinutes minutes."
    Write-Host "After testing the customer account and returning to this administrator account, confirm with:"
    Write-Host ('  powershell.exe -NoProfile -ExecutionPolicy Bypass -File "' + $scriptPath + '" -Action Confirm -ConfirmKioskTestPassed')
}
finally {
    # Never leave a timed-out SYSTEM task registered to apply Kiosk later.
    $pendingTask = Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
    if ($null -ne $pendingTask) {
        if ($pendingTask.State -eq "Running") {
            Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
        }
        Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue
    }
}
