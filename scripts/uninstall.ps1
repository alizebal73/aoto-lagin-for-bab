param(
    [Parameter(Mandatory = $true)]
    [ValidateSet("Server", "Admin", "Client", "All")]
    [string]$Role,
    [string]$InstallRoot = "$env:ProgramFiles\GameNet"
)

$ErrorActionPreference = "Stop"
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Run this uninstaller from PowerShell as Administrator."
}

$roles = if ($Role -eq "All") { @("Server", "Admin", "Client") } else { @($Role) }
$kioskBackupPath = Join-Path $env:ProgramData "GameNet\Kiosk\assigned-access-backup.json"
$kioskActiveMarker = Join-Path $env:ProgramData "GameNet\Kiosk\assigned-access-active.flag"
if (($roles -contains "Client") -and ((Test-Path -LiteralPath $kioskBackupPath -PathType Leaf) -or (Test-Path -LiteralPath $kioskActiveMarker -PathType Leaf))) {
    throw "Assigned Access may still be active on this PC. Run set-gamenet-assigned-access.ps1 -Action Rollback first; no application components were removed."
}
$shortcutDirectory = Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs\GameNet"
$desktopShortcutDirectory = [Environment]::GetFolderPath([Environment+SpecialFolder]::CommonDesktopDirectory)
if ([string]::IsNullOrWhiteSpace($desktopShortcutDirectory)) {
    $desktopShortcutDirectory = [Environment]::GetFolderPath([Environment+SpecialFolder]::Desktop)
}
foreach ($item in $roles) {
    if ($item -eq "Server") {
        $serviceName = "GameNetAccountsServer"
        Stop-Service -Name $serviceName -Force -ErrorAction SilentlyContinue
        for ($attempt = 0; $attempt -lt 40; $attempt++) {
            $service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
            if ($null -eq $service -or $service.Status -eq "Stopped") { break }
            Start-Sleep -Milliseconds 500
        }
        $service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
        if ($null -ne $service -and $service.Status -ne "Stopped") {
            throw "GameNet Server did not stop; application files were preserved."
        }
        if ($null -ne $service) {
            & sc.exe delete $serviceName | Out-Null
            for ($attempt = 0; $attempt -lt 40; $attempt++) {
                if (-not (Get-Service -Name $serviceName -ErrorAction SilentlyContinue)) { break }
                Start-Sleep -Milliseconds 500
            }
            if (Get-Service -Name $serviceName -ErrorAction SilentlyContinue) {
                throw "GameNet Server service is still being removed; application files were preserved."
            }
        }

        $legacyTask = Get-ScheduledTask -TaskName $serviceName -ErrorAction SilentlyContinue
        if ($null -ne $legacyTask) {
            Stop-ScheduledTask -TaskName $serviceName -ErrorAction SilentlyContinue
            Unregister-ScheduledTask -TaskName $serviceName -Confirm:$false -ErrorAction SilentlyContinue
        }
    }

    $directory = Join-Path $InstallRoot $item
    if (Test-Path -LiteralPath $directory) {
        Remove-Item -LiteralPath $directory -Recurse -Force
    }

    if ($item -eq "Admin") {
        Remove-Item -LiteralPath (Join-Path $shortcutDirectory "Manager.lnk") -Force -ErrorAction SilentlyContinue
        if (-not [string]::IsNullOrWhiteSpace($desktopShortcutDirectory)) {
            Remove-Item -LiteralPath (Join-Path $desktopShortcutDirectory "GameNet Manager.lnk") -Force -ErrorAction SilentlyContinue
        }
    }
    elseif ($item -eq "Client") {
        Remove-Item -LiteralPath (Join-Path $shortcutDirectory "GameNet Launcher.lnk") -Force -ErrorAction SilentlyContinue
        if (-not [string]::IsNullOrWhiteSpace($desktopShortcutDirectory)) {
            Remove-Item -LiteralPath (Join-Path $desktopShortcutDirectory "GameNet Launcher.lnk") -Force -ErrorAction SilentlyContinue
        }
    }

    $exeName = switch ($item) {
        "Server" { "GameNet.Accounts.Server.exe" }
        "Admin" { "GameNet.Accounts.Admin.exe" }
        "Client" { "GameNet.Accounts.Client.exe" }
    }
    Get-NetFirewallRule -DisplayName "GameNet Offline - Block Internet - $exeName" -ErrorAction SilentlyContinue | Remove-NetFirewallRule
}

if ($Role -eq "All") {
    Remove-Item -LiteralPath $shortcutDirectory -Recurse -Force -ErrorAction SilentlyContinue
    if (-not [string]::IsNullOrWhiteSpace($desktopShortcutDirectory)) {
        Remove-Item -LiteralPath (Join-Path $desktopShortcutDirectory "GameNet Client Connection.txt") -Force -ErrorAction SilentlyContinue
    }
}
Write-Host "Selected GameNet application components were removed." -ForegroundColor Green
Write-Host "PostgreSQL, database secrets, vault state, TLS certificates and backups were NOT deleted."
