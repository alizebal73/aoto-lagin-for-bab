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
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw "Run this installer as Administrator." }
$source = (Resolve-Path -LiteralPath $PublishDirectory).Path
$expectedExe = switch ($Role) {
    "Server" { "GameNet.Accounts.Server.exe" }
    "Admin" { "GameNet.Accounts.Admin.exe" }
    "Client" { "GameNet.Accounts.Client.exe" }
}
if (-not (Test-Path -LiteralPath (Join-Path $source $expectedExe) -PathType Leaf)) { throw "Publish directory does not contain $expectedExe." }
if ($Role -eq "Server") {
    $dbSecret = Join-Path $env:ProgramData "GameNet\Secrets\postgres.connection.dpapi"
    if (-not (Test-Path -LiteralPath $dbSecret -PathType Leaf)) { throw "The protected PostgreSQL connection is missing." }
}
$destination = Join-Path $InstallRoot $Role
$staging = "$destination.__new"
$backup = "$destination.__previous"
$serviceName = "GameNetAccountsServer"
$script:hadExistingService = $false
$newInstalled = $false
$shortcutDirectory = Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs\GameNet"
$desktopShortcutDirectory = [Environment]::GetFolderPath([Environment+SpecialFolder]::CommonDesktopDirectory)
if ([string]::IsNullOrWhiteSpace($desktopShortcutDirectory)) { $desktopShortcutDirectory = [Environment]::GetFolderPath([Environment+SpecialFolder]::Desktop) }

function New-GameNetShortcut {
    param([string]$ShortcutPath,[string]$TargetPath,[string]$WorkingDirectory,[string]$Description)
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($ShortcutPath)
    $shortcut.TargetPath = $TargetPath
    $shortcut.WorkingDirectory = $WorkingDirectory
    $shortcut.Description = $Description
    $shortcut.Save()
}
function Stop-AndRemoveServerService {
    $currentService = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
    if ($null -ne $currentService) {
        Stop-Service -Name $serviceName -Force -ErrorAction SilentlyContinue
        for ($attempt=0;$attempt -lt 40;$attempt++) {
            $currentService=Get-Service -Name $serviceName -ErrorAction SilentlyContinue
            if ($null -eq $currentService -or $currentService.Status -eq "Stopped") { break }
            Start-Sleep -Milliseconds 500
        }
        $currentService=Get-Service -Name $serviceName -ErrorAction SilentlyContinue
        if ($null -ne $currentService -and $currentService.Status -ne "Stopped") { throw "The existing GameNet Server service could not be stopped." }
        & sc.exe delete $serviceName | Out-Null
        for ($attempt=0;$attempt -lt 40;$attempt++) {
            if (-not (Get-Service -Name $serviceName -ErrorAction SilentlyContinue)) { break }
            Start-Sleep -Milliseconds 500
        }
        if (Get-Service -Name $serviceName -ErrorAction SilentlyContinue) { throw "The existing GameNet Server service is still being removed." }
    }
}
function Start-InstalledServerService([string]$ExecutablePath) {
    if (-not (Test-Path -LiteralPath $ExecutablePath -PathType Leaf)) { throw "The installed GameNet Server executable is missing." }
    $binaryPath = '"' + $ExecutablePath + '"'
    New-Service -Name $serviceName -BinaryPathName $binaryPath -DisplayName "GameNet Accounts Server" -Description "Local GameNet account management API" -StartupType Automatic | Out-Null
    & sc.exe failure $serviceName reset= 86400 actions= restart/60000/restart/60000/restart/60000 | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Could not configure Windows Service recovery actions." }
    Start-Service -Name $serviceName
    $started = $false
    for ($attempt=0;$attempt -lt 30;$attempt++) {
        $currentService=Get-Service -Name $serviceName -ErrorAction SilentlyContinue
        if ($null -ne $currentService -and $currentService.Status -eq "Running") { $started=$true;break }
        Start-Sleep -Milliseconds 500
    }
    if (-not $started) { throw "GameNet Accounts Server did not reach Running state." }
}
if (Test-Path -LiteralPath $backup) { throw "A previous rollback folder already exists: $backup. Recover it before continuing." }
if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging -Recurse -Force }
$sourceItems = @(Get-ChildItem -LiteralPath $source -Force -ErrorAction Stop)
if ($sourceItems.Count -eq 0) { throw "Publish directory is empty: $source." }
New-Item -ItemType Directory -Path $staging -Force | Out-Null
try {
    foreach ($item in $sourceItems) {
        Copy-Item -LiteralPath $item.FullName -Destination $staging -Recurse -Force -ErrorAction Stop
    }
    $stagedExe = Join-Path $staging $expectedExe
    if (-not (Test-Path -LiteralPath $stagedExe -PathType Leaf)) {
        throw "The staged installation is missing the required executable: $stagedExe."
    }
}
catch {
    Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue
    throw
}

try {
    if ($Role -eq "Server") {
        $legacyTask=Get-ScheduledTask -TaskName $serviceName -ErrorAction SilentlyContinue
        if ($null -ne $legacyTask) {
            Stop-ScheduledTask -TaskName $serviceName -ErrorAction SilentlyContinue
            Unregister-ScheduledTask -TaskName $serviceName -Confirm:$false -ErrorAction SilentlyContinue
        }
        $script:hadExistingService = ($null -ne (Get-Service -Name $serviceName -ErrorAction SilentlyContinue))
        Stop-AndRemoveServerService
    }
    if (Test-Path -LiteralPath $destination) { Move-Item -LiteralPath $destination -Destination $backup }
    Move-Item -LiteralPath $staging -Destination $destination
    $newInstalled = $true
    $installedExe=Join-Path $destination $expectedExe
    if (-not (Test-Path -LiteralPath $installedExe -PathType Leaf)) {
        throw "The installation copy did not create the expected executable: $installedExe."
    }
    New-Item -ItemType Directory -Path $shortcutDirectory -Force | Out-Null
    if (-not [string]::IsNullOrWhiteSpace($desktopShortcutDirectory)) {
        New-Item -ItemType Directory -Path $desktopShortcutDirectory -Force | Out-Null
    }
    switch ($Role) {
        "Server" { Start-InstalledServerService $installedExe }
        "Admin" {
            $startMenuLink = Join-Path $shortcutDirectory "Manager.lnk"
            New-GameNetShortcut $startMenuLink $installedExe $destination "GameNet manager dashboard"
            if (-not (Test-Path -LiteralPath $startMenuLink -PathType Leaf)) {
                throw "The GameNet Manager Start Menu shortcut was not created: $startMenuLink."
            }
            if (-not [string]::IsNullOrWhiteSpace($desktopShortcutDirectory)) {
                $desktopLink = Join-Path $desktopShortcutDirectory "GameNet Manager.lnk"
                New-GameNetShortcut $desktopLink $installedExe $destination "GameNet manager dashboard"
                if (-not (Test-Path -LiteralPath $desktopLink -PathType Leaf)) {
                    throw "The GameNet Manager desktop shortcut was not created: $desktopLink."
                }
            }
        }
        "Client" {
            $startMenuLink = Join-Path $shortcutDirectory "GameNet Launcher.lnk"
            New-GameNetShortcut $startMenuLink $installedExe $destination "GameNet customer launcher"
            if (-not (Test-Path -LiteralPath $startMenuLink -PathType Leaf)) {
                throw "The GameNet Launcher Start Menu shortcut was not created: $startMenuLink."
            }
            if (-not [string]::IsNullOrWhiteSpace($desktopShortcutDirectory)) {
                $desktopLink = Join-Path $desktopShortcutDirectory "GameNet Launcher.lnk"
                New-GameNetShortcut $desktopLink $installedExe $destination "GameNet customer launcher"
                if (-not (Test-Path -LiteralPath $desktopLink -PathType Leaf)) {
                    throw "The GameNet Launcher desktop shortcut was not created: $desktopLink."
                }
            }
        }
    }
    $ruleName="GameNet Offline - Block Internet - $expectedExe"
    if (-not (Get-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue)) {
        New-NetFirewallRule -DisplayName $ruleName -Direction Outbound -Action Block -Program $installedExe -RemoteAddress Internet -Profile Any -Description "Block public Internet egress for this GameNet management executable; preserve private LAN." | Out-Null
    }
    if (Test-Path -LiteralPath $backup) { Remove-Item -LiteralPath $backup -Recurse -Force }
    Write-Host "$Role installed successfully: $installedExe" -ForegroundColor Green
}
catch {
    $installError=$_
    if ($Role -eq "Server") { Stop-AndRemoveServerService }
    if ($newInstalled -and (Test-Path -LiteralPath $destination)) { Remove-Item -LiteralPath $destination -Recurse -Force -ErrorAction SilentlyContinue }
    if (Test-Path -LiteralPath $backup) {
        if (Test-Path -LiteralPath $destination) { Remove-Item -LiteralPath $destination -Recurse -Force -ErrorAction SilentlyContinue }
        Move-Item -LiteralPath $backup -Destination $destination
    }
    if ($Role -eq "Server" -and $script:hadExistingService) {
        try { Start-InstalledServerService (Join-Path $destination $expectedExe) }
        catch { throw "Previous files were restored, but the previous service could not be restarted: $($_.Exception.Message). Original error: $($installError.Exception.Message)" }
    }
    throw $installError
}
finally {
    if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue }
}
