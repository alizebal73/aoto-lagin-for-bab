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

if ($Role -eq "Server") {
    $serviceName = "GameNetAccountsServer"

    $legacyTask = Get-ScheduledTask -TaskName $serviceName -ErrorAction SilentlyContinue
    if ($null -ne $legacyTask) {
        Stop-ScheduledTask -TaskName $serviceName -ErrorAction SilentlyContinue
        Unregister-ScheduledTask -TaskName $serviceName -Confirm:$false -ErrorAction SilentlyContinue
    }

    $existingService = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
    if ($null -ne $existingService) {
        Stop-Service -Name $serviceName -Force -ErrorAction SilentlyContinue
        for ($attempt = 0; $attempt -lt 30; $attempt++) {
            $current = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
            if ($null -eq $current -or $current.Status -eq "Stopped") { break }
            Start-Sleep -Milliseconds 500
        }

        $current = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
        if ($null -ne $current -and $current.Status -ne "Stopped") {
            throw "The existing GameNet Accounts Server service did not stop; files were not replaced."
        }

        & sc.exe delete $serviceName | Out-Null
        for ($attempt = 0; $attempt -lt 30; $attempt++) {
            if (-not (Get-Service -Name $serviceName -ErrorAction SilentlyContinue)) { break }
            Start-Sleep -Milliseconds 500
        }
        if (Get-Service -Name $serviceName -ErrorAction SilentlyContinue) {
            throw "The previous GameNet Accounts Server service is still being removed; files were not replaced."
        }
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
$desktopShortcutDirectory = [Environment]::GetFolderPath([Environment+SpecialFolder]::CommonDesktopDirectory)
if ([string]::IsNullOrWhiteSpace($desktopShortcutDirectory)) {
    $desktopShortcutDirectory = [Environment]::GetFolderPath([Environment+SpecialFolder]::Desktop)
}
New-Item -ItemType Directory -Path $shortcutDirectory -Force | Out-Null

switch ($Role) {
    "Server" {
        $serviceName = "GameNetAccountsServer"
        $legacyTask = Get-ScheduledTask -TaskName $serviceName -ErrorAction SilentlyContinue
        if ($null -ne $legacyTask) {
            Stop-ScheduledTask -TaskName $serviceName -ErrorAction SilentlyContinue
            Unregister-ScheduledTask -TaskName $serviceName -Confirm:$false -ErrorAction SilentlyContinue
        }

        $existingService = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
        if ($null -ne $existingService) {
            Stop-Service -Name $serviceName -Force -ErrorAction SilentlyContinue
            for ($attempt = 0; $attempt -lt 20; $attempt++) {
                $current = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
                if ($null -eq $current -or $current.Status -eq "Stopped") { break }
                Start-Sleep -Milliseconds 500
            }
            & sc.exe delete $serviceName | Out-Null
            Start-Sleep -Seconds 2
        }

        $binaryPath = '"' + $installedExe + '"'
        New-Service -Name $serviceName -BinaryPathName $binaryPath -DisplayName "GameNet Accounts Server" -Description "Local GameNet account management API" -StartupType Automatic | Out-Null
        & sc.exe failure $serviceName reset= 86400 actions= restart/60000/restart/60000/restart/60000 | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Could not configure Windows Service recovery actions." }

        Start-Service -Name $serviceName
        $started = $false
        for ($attempt = 0; $attempt -lt 20; $attempt++) {
            $current = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
            if ($null -ne $current -and $current.Status -eq "Running") {
                $started = $true
                break
            }
            Start-Sleep -Milliseconds 500
        }
        if (-not $started) { throw "GameNet Accounts Server Windows Service did not reach Running state." }
    }
    "Admin" {
        New-GameNetShortcut -ShortcutPath (Join-Path $shortcutDirectory "Manager.lnk") -TargetPath $installedExe -WorkingDirectory $destination -Description "GameNet manager dashboard"
        if (-not [string]::IsNullOrWhiteSpace($desktopShortcutDirectory)) {
            New-GameNetShortcut -ShortcutPath (Join-Path $desktopShortcutDirectory "GameNet Manager.lnk") -TargetPath $installedExe -WorkingDirectory $destination -Description "GameNet manager dashboard"
        }
    }
    "Client" {
        New-GameNetShortcut -ShortcutPath (Join-Path $shortcutDirectory "GameNet Launcher.lnk") -TargetPath $installedExe -WorkingDirectory $destination -Description "GameNet customer launcher"
        if (-not [string]::IsNullOrWhiteSpace($desktopShortcutDirectory)) {
            New-GameNetShortcut -ShortcutPath (Join-Path $desktopShortcutDirectory "GameNet Launcher.lnk") -TargetPath $installedExe -WorkingDirectory $destination -Description "GameNet customer launcher"
        }
    }
}

$ruleName = "GameNet Offline - Block Internet - $expectedExe"
Get-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue | Remove-NetFirewallRule
New-NetFirewallRule -DisplayName $ruleName -Direction Outbound -Action Block -Program $installedExe -RemoteAddress Internet -Profile Any -Description "Block public Internet egress for this GameNet management executable; preserve private LAN." | Out-Null

Write-Host "$Role installed successfully: $installedExe" -ForegroundColor Green
