[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet("Server", "Admin", "Client", "All")]
    [string]$Role,
    [string]$InstallRoot = "$env:ProgramFiles\GameNet"
)

$ErrorActionPreference = "Stop"
$logDirectory = Join-Path $env:ProgramData "GameNet\Logs"
$logPath = Join-Path $logDirectory "uninstall.log"

function Write-UninstallLog {
    param([string]$Message)
    try {
        New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null
        $line = (Get-Date).ToString("u") + " " + $Message + [Environment]::NewLine
        [IO.File]::AppendAllText($logPath, $line, (New-Object Text.UTF8Encoding($false)))
    }
    catch {
        Write-Warning ("Could not write GameNet uninstall log: " + $_.Exception.Message)
    }
}

try {
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw "Run this uninstaller from PowerShell as Administrator."
    }

    $roles = if ($Role -eq "All") { @("Server", "Admin", "Client") } else { @($Role) }
    $kioskBackupPath = Join-Path $env:ProgramData "GameNet\Kiosk\assigned-access-backup.json"
    $kioskActiveMarker = Join-Path $env:ProgramData "GameNet\Kiosk\assigned-access-active.flag"
    if (($roles -contains "Client") -and
        ((Test-Path -LiteralPath $kioskBackupPath -PathType Leaf) -or
         (Test-Path -LiteralPath $kioskActiveMarker -PathType Leaf))) {
        throw "Assigned Access may still be active on this PC. Run set-gamenet-assigned-access.ps1 -Action Rollback first; no application components were removed."
    }

    Write-UninstallLog ("Starting role '{0}' removal from '{1}'." -f $Role,$InstallRoot)
    $shortcutDirectory = Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs\GameNet"
    $desktopShortcutDirectory = [Environment]::GetFolderPath([Environment+SpecialFolder]::CommonDesktopDirectory)
    if ([string]::IsNullOrWhiteSpace($desktopShortcutDirectory)) {
        $desktopShortcutDirectory = [Environment]::GetFolderPath([Environment+SpecialFolder]::Desktop)
    }

    if ($roles -contains "Server") {
        $serviceName = "GameNetAccountsServer"
        $service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
        if ($null -ne $service -and $service.Status -ne "Stopped") {
            Stop-Service -Name $serviceName -Force -ErrorAction Stop
            $stopped = $false
            for ($attempt = 0; $attempt -lt 60; $attempt++) {
                $service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
                if ($null -eq $service -or $service.Status -eq "Stopped") {
                    $stopped = $true
                    break
                }
                Start-Sleep -Milliseconds 500
            }
            if (-not $stopped) {
                throw "GameNet Server did not stop; application files were preserved."
            }
        }

        $service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
        if ($null -ne $service) {
            & sc.exe delete $serviceName | Out-Null
            $deleteExitCode = $LASTEXITCODE
            $deleted = $false
            for ($attempt = 0; $attempt -lt 60; $attempt++) {
                if (-not (Get-Service -Name $serviceName -ErrorAction SilentlyContinue)) {
                    $deleted = $true
                    break
                }
                Start-Sleep -Milliseconds 500
            }
            if (-not $deleted) {
                throw "GameNet Server service is still registered (sc.exe exit code $deleteExitCode); application files were preserved."
            }
        }

        $legacyTask = Get-ScheduledTask -TaskName $serviceName -ErrorAction SilentlyContinue
        if ($null -ne $legacyTask) {
            Stop-ScheduledTask -TaskName $serviceName -ErrorAction SilentlyContinue
            Unregister-ScheduledTask -TaskName $serviceName -Confirm:$false -ErrorAction Stop
        }

        $tlsRuleName = "GameNet Accounts LAN API 5081"
        $tlsRules = Get-NetFirewallRule -DisplayName $tlsRuleName -ErrorAction SilentlyContinue
        if ($null -ne $tlsRules) {
            $tlsRules | Remove-NetFirewallRule -ErrorAction Stop
            if (Get-NetFirewallRule -DisplayName $tlsRuleName -ErrorAction SilentlyContinue) {
                throw "GameNet TLS firewall rule remains after Server removal."
            }
        }
    }

    foreach ($item in $roles) {
        $directory = Join-Path $InstallRoot $item
        if (Test-Path -LiteralPath $directory) {
            Remove-Item -LiteralPath $directory -Recurse -Force -ErrorAction Stop
            if (Test-Path -LiteralPath $directory) {
                throw "GameNet $item files remain after removal: $directory."
            }
        }

        $shortcutPaths = @()
        if ($item -eq "Admin") {
            $shortcutPaths += Join-Path $shortcutDirectory "Manager.lnk"
            if (-not [string]::IsNullOrWhiteSpace($desktopShortcutDirectory)) {
                $shortcutPaths += Join-Path $desktopShortcutDirectory "GameNet Manager.lnk"
            }
        }
        elseif ($item -eq "Client") {
            $shortcutPaths += Join-Path $shortcutDirectory "GameNet Launcher.lnk"
            if (-not [string]::IsNullOrWhiteSpace($desktopShortcutDirectory)) {
                $shortcutPaths += Join-Path $desktopShortcutDirectory "GameNet Launcher.lnk"
            }
        }

        foreach ($shortcutPath in $shortcutPaths) {
            if (Test-Path -LiteralPath $shortcutPath) {
                Remove-Item -LiteralPath $shortcutPath -Force -ErrorAction Stop
                if (Test-Path -LiteralPath $shortcutPath) {
                    throw "GameNet shortcut remains after removal: $shortcutPath."
                }
            }
        }

        $exeName = switch ($item) {
            "Server" { "GameNet.Accounts.Server.exe" }
            "Admin"  { "GameNet.Accounts.Admin.exe" }
            "Client" { "GameNet.Accounts.Client.exe" }
        }
        $ruleName = "GameNet Offline - Block Internet - $exeName"
        $rules = Get-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue
        if ($null -ne $rules) {
            $rules | Remove-NetFirewallRule -ErrorAction Stop
            if (Get-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue) {
                throw "GameNet firewall rule remains after removal: $ruleName."
            }
        }
        Write-UninstallLog ("Removed role '{0}'." -f $item)
    }

    if ($Role -eq "All") {
        $launcherInspector = Join-Path $InstallRoot "LauncherInspector"
        if (Test-Path -LiteralPath $launcherInspector) {
            Remove-Item -LiteralPath $launcherInspector -Recurse -Force -ErrorAction Stop
        }
        $payload = Join-Path $InstallRoot "payload"
        if (Test-Path -LiteralPath $payload) {
            Remove-Item -LiteralPath $payload -Recurse -Force -ErrorAction Stop
        }
        $connectionFile = Join-Path $InstallRoot "ServerConnection.txt"
        if (Test-Path -LiteralPath $connectionFile) {
            Remove-Item -LiteralPath $connectionFile -Force -ErrorAction Stop
        }
        if (Test-Path -LiteralPath $shortcutDirectory) {
            $remainingShortcuts = @(Get-ChildItem -LiteralPath $shortcutDirectory -Force -ErrorAction Stop)
            if ($remainingShortcuts.Count -eq 0) {
                Remove-Item -LiteralPath $shortcutDirectory -Force -ErrorAction Stop
            }
        }
        if (-not [string]::IsNullOrWhiteSpace($desktopShortcutDirectory)) {
            $desktopConnection = Join-Path $desktopShortcutDirectory "GameNet Client Connection.txt"
            if (Test-Path -LiteralPath $desktopConnection) {
                Remove-Item -LiteralPath $desktopConnection -Force -ErrorAction Stop
            }
        }
    }

    Write-UninstallLog "Selected application components were removed; PostgreSQL and persistent data were preserved."
    Write-Host "Selected GameNet application components were removed." -ForegroundColor Green
    Write-Host "PostgreSQL, database secrets, vault state, TLS certificates and backups were NOT deleted."
}
catch {
    Write-UninstallLog ("Uninstall failed: " + $_.Exception.ToString())
    throw
}
