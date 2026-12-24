param(
    [Parameter(Mandatory = $true)]
    [ValidateSet("Server", "Admin", "Client")]
    [string]$Role,
    [Parameter(Mandatory = $true)]
    [string]$PublishDirectory,
    [string]$InstallRoot = "$env:ProgramFiles\GameNet"
)

$ErrorActionPreference = "Stop"
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Run this installer from PowerShell as Administrator."
}

$source = (Resolve-Path -LiteralPath $PublishDirectory).Path
$expectedExe = switch ($Role) {
    "Server" { "GameNet.Accounts.Server.exe" }
    "Admin" { "GameNet.Accounts.Admin.exe" }
    "Client" { "GameNet.Accounts.Client.exe" }
}
if (-not (Test-Path -LiteralPath (Join-Path $source $expectedExe) -PathType Leaf)) {
    throw "Publish directory does not contain $expectedExe. Run scripts\publish.ps1 first."
}
if ($Role -eq "Server") {
    $dbSecret = Join-Path $env:ProgramData "GameNet\Secrets\postgres.connection.dpapi"
    if (-not (Test-Path -LiteralPath $dbSecret -PathType Leaf)) {
        throw "Run scripts\set-database-connection.ps1 before installing the server."
    }
}

$destination = Join-Path $InstallRoot $Role
New-Item -ItemType Directory -Path $destination -Force | Out-Null
Copy-Item -Path (Join-Path $source "*") -Destination $destination -Recurse -Force
$installedExe = Join-Path $destination $expectedExe

function New-GameNetShortcut {
    param([string]$ShortcutPath, [string]$TargetPath, [string]$WorkingDirectory, [string]$Description)
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($ShortcutPath)
    $shortcut.TargetPath = $TargetPath
    $shortcut.WorkingDirectory = $WorkingDirectory
    $shortcut.Description = $Description
    $shortcut.Save()
}

$shortcutDirectory = Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs\GameNet"
New-Item -ItemType Directory -Path $shortcutDirectory -Force | Out-Null

switch ($Role) {
    "Server" {
        $taskName = "GameNetAccountsServer"
        Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
        $action = New-ScheduledTaskAction -Execute $installedExe -WorkingDirectory $destination
        $trigger = New-ScheduledTaskTrigger -AtStartup
        $systemPrincipal = New-ScheduledTaskPrincipal -UserId "SYSTEM" -LogonType ServiceAccount -RunLevel Highest
        $settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -RestartCount 20 -RestartInterval (New-TimeSpan -Minutes 1) -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew
        Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $systemPrincipal -Settings $settings -Description "GameNet Accounts local API" -Force | Out-Null
        Start-ScheduledTask -TaskName $taskName
    }
    "Admin" {
        New-GameNetShortcut -ShortcutPath (Join-Path $shortcutDirectory "Manager.lnk") -TargetPath $installedExe -WorkingDirectory $destination -Description "GameNet manager dashboard"
    }
    "Client" {
        New-GameNetShortcut -ShortcutPath (Join-Path $shortcutDirectory "GameNet Launcher.lnk") -TargetPath $installedExe -WorkingDirectory $destination -Description "GameNet customer launcher"
    }
}

$ruleName = "GameNet Offline - Block Internet - $expectedExe"
Get-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue | Remove-NetFirewallRule
New-NetFirewallRule -DisplayName $ruleName -Direction Outbound -Action Block -Program $installedExe -RemoteAddress Internet -Profile Any -Description "Block public Internet egress for this GameNet management executable; preserve private LAN." | Out-Null

Write-Host "$Role installed successfully: $installedExe" -ForegroundColor Green
