$ErrorActionPreference = "Stop"

$scriptRoot = Split-Path -Parent $PSScriptRoot
$installScript = Join-Path $scriptRoot "scripts\install.ps1"
$clientSetupScript = Join-Path $scriptRoot "scripts\setup-client.ps1"
$uninstallScript = Join-Path $scriptRoot "scripts\uninstall.ps1"
$testRoot = Join-Path $env:TEMP ("GameNet-Installer-Integration-" + [Guid]::NewGuid().ToString("N"))
$adminSource = Join-Path $testRoot "source\Admin"
$clientPayloadRoot = Join-Path $testRoot "install-client\payload\Client"
$adminInstallRoot = Join-Path $testRoot "install-admin"
$clientInstallRoot = Join-Path $testRoot "install-client"
$startMenu = Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs\GameNet"
$desktop = [Environment]::GetFolderPath([Environment+SpecialFolder]::CommonDesktopDirectory)
if ([string]::IsNullOrWhiteSpace($desktop)) {
    $desktop = [Environment]::GetFolderPath([Environment+SpecialFolder]::Desktop)
}

$global:GameNetTestFirewallRules = New-Object 'System.Collections.Generic.Dictionary[string,object]' ([StringComparer]::OrdinalIgnoreCase)
$global:GameNetTestFailFirewall = $false

function Get-NetFirewallRule {
    [CmdletBinding()]
    param([string]$DisplayName)
    if ($global:GameNetTestFirewallRules.ContainsKey($DisplayName)) {
        return $global:GameNetTestFirewallRules[$DisplayName]
    }
    return $null
}
function New-NetFirewallRule {
    [CmdletBinding()]
    param(
        [string]$DisplayName,
        [string]$Direction,
        [string]$Action,
        [string]$Program,
        [string[]]$RemoteAddress,
        [string[]]$Profile,
        [string]$Description
    )
    if ($global:GameNetTestFailFirewall) {
        throw "Injected firewall failure for rollback verification."
    }
    $rule = [pscustomobject]@{ DisplayName = $DisplayName; Program = $Program }
    $global:GameNetTestFirewallRules[$DisplayName] = $rule
    return $rule
}
function Remove-NetFirewallRule {
    [CmdletBinding()]
    param([Parameter(ValueFromPipeline=$true)][object]$InputObject)
    process {
        if ($null -ne $InputObject -and $InputObject.DisplayName) {
            [void]$global:GameNetTestFirewallRules.Remove([string]$InputObject.DisplayName)
        }
    }
}

function Assert-True {
    param([bool]$Condition,[string]$Message)
    if (-not $Condition) { throw $Message }
}

function Get-ShortcutTarget {
    param([string]$Path)
    $shell = New-Object -ComObject WScript.Shell
    $link = $null
    try {
        $link = $shell.CreateShortcut($Path)
        return $link.TargetPath
    }
    finally {
        if ($link) { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($link) }
        if ($shell) { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($shell) }
    }
}

function Assert-ShortcutTargetsFile {
    param([string]$ShortcutPath,[string]$ExpectedFile,[string]$Message)
    $actualTarget = Get-ShortcutTarget $ShortcutPath
    if (-not (Test-Path -LiteralPath $actualTarget -PathType Leaf)) {
        throw ($Message + " Shortcut target does not exist: " + $actualTarget)
    }
    $actualHash = (Get-FileHash -LiteralPath $actualTarget -Algorithm SHA256).Hash
    $expectedHash = (Get-FileHash -LiteralPath $ExpectedFile -Algorithm SHA256).Hash
    Assert-True ($actualHash -eq $expectedHash) $Message
}

function New-TestExecutable {
    param([string]$Path,[string]$Content)
    $parent = Split-Path -Parent $Path
    New-Item -ItemType Directory -Path $parent -Force | Out-Null
    [IO.File]::WriteAllText($Path,$Content,(New-Object Text.UTF8Encoding($false)))
}

try {
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw "Installer integration tests must run in an elevated Windows job."
    }

    New-Item -ItemType Directory -Path $adminSource -Force | Out-Null
    New-TestExecutable (Join-Path $adminSource "GameNet.Accounts.Admin.exe") "Admin-v1"
    New-Item -ItemType Directory -Path (Join-Path $adminSource "Dependencies") -Force | Out-Null
    [IO.File]::WriteAllText((Join-Path $adminSource "Dependencies\helper.dat"),"Nested-file-check")

    & $installScript -Role Admin -PublishDirectory $adminSource -InstallRoot $adminInstallRoot
    $adminExe = Join-Path $adminInstallRoot "Admin\GameNet.Accounts.Admin.exe"
    $managerStartMenu = Join-Path $startMenu "Manager.lnk"
    $managerDesktop = if ([string]::IsNullOrWhiteSpace($desktop)) { $null } else { Join-Path $desktop "GameNet Manager.lnk" }
    $adminRule = "GameNet Offline - Block Internet - GameNet.Accounts.Admin.exe"

    Assert-True (Test-Path -LiteralPath $adminExe -PathType Leaf) "Admin executable was not copied to the final directory."
    Assert-True ([IO.File]::ReadAllText($adminExe) -eq "Admin-v1") "Admin executable content changed during copy."
    Assert-True (Test-Path -LiteralPath (Join-Path $adminInstallRoot "Admin\Dependencies\helper.dat") -PathType Leaf) "Nested Admin files were not copied."
    Assert-True (Test-Path -LiteralPath $managerStartMenu -PathType Leaf) "Admin Start Menu shortcut is missing."
    Assert-ShortcutTargetsFile $managerStartMenu $adminExe "Admin Start Menu shortcut target is wrong."
    if ($managerDesktop) {
        Assert-True (Test-Path -LiteralPath $managerDesktop -PathType Leaf) "Admin desktop shortcut is missing."
        Assert-ShortcutTargetsFile $managerDesktop $adminExe "Admin desktop shortcut target is wrong."
    }
    Assert-True (-not (Test-Path -LiteralPath "$adminInstallRoot\Admin.__new")) "Admin staging folder was not removed."
    Assert-True ($global:GameNetTestFirewallRules.ContainsKey($adminRule)) "Admin outbound firewall rule was not registered."
    Write-Host "Admin install layout and shortcut checks passed." -ForegroundColor Green

    New-TestExecutable (Join-Path $adminSource "GameNet.Accounts.Admin.exe") "Admin-v2"
    [void]$global:GameNetTestFirewallRules.Remove($adminRule)
    $global:GameNetTestFailFirewall = $true
    $rollbackFailedAsExpected = $false
    try {
        & $installScript -Role Admin -PublishDirectory $adminSource -InstallRoot $adminInstallRoot
    }
    catch {
        $rollbackFailedAsExpected = $_.Exception.Message -like "*Injected firewall failure*"
    }
    finally {
        $global:GameNetTestFailFirewall = $false
    }

    Assert-True $rollbackFailedAsExpected "The injected upgrade failure did not reach the expected stage."
    Assert-True ([IO.File]::ReadAllText($adminExe) -eq "Admin-v1") "Failed upgrade did not restore the previous Admin executable."
    Assert-ShortcutTargetsFile $managerStartMenu $adminExe "Failed upgrade did not restore the previous Start Menu shortcut."
    if ($managerDesktop) {
        Assert-ShortcutTargetsFile $managerDesktop $adminExe "Failed upgrade did not restore the previous desktop shortcut."
    }
    Assert-True (-not (Test-Path -LiteralPath "$adminInstallRoot\Admin.__previous")) "Previous-version backup remains after successful rollback."
    Write-Host "Admin upgrade rollback checks passed." -ForegroundColor Green

    New-TestExecutable (Join-Path $clientPayloadRoot "GameNet.Accounts.Client.exe") "Client-v1"
    New-Item -ItemType Directory -Path (Join-Path $clientPayloadRoot "Runtime") -Force | Out-Null
    [IO.File]::WriteAllText((Join-Path $clientPayloadRoot "Runtime\dependency.dat"),"Client-nested-file")

    & $clientSetupScript -ServerBaseUrl "https://192.168.0.9:5081" -CertificateSha256 ("A" * 64) -InstallRoot $clientInstallRoot
    $clientExe = Join-Path $clientInstallRoot "Client\GameNet.Accounts.Client.exe"
    $clientConfig = Join-Path $clientInstallRoot "Client\appsettings.json"
    $launcherStartMenu = Join-Path $startMenu "GameNet Launcher.lnk"
    $launcherDesktop = if ([string]::IsNullOrWhiteSpace($desktop)) { $null } else { Join-Path $desktop "GameNet Launcher.lnk" }
    $clientRule = "GameNet Offline - Block Internet - GameNet.Accounts.Client.exe"

    Assert-True (Test-Path -LiteralPath $clientExe -PathType Leaf) "Client executable was not copied to the final directory."
    Assert-True (Test-Path -LiteralPath $clientConfig -PathType Leaf) "Client appsettings.json is missing."
    Assert-True (Test-Path -LiteralPath (Join-Path $clientInstallRoot "Client\Runtime\dependency.dat") -PathType Leaf) "Nested Client files were not copied."
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $clientInstallRoot "payload\Client"))) "Client payload was not cleaned after install."
    $configData = Get-Content -LiteralPath $clientConfig -Raw | ConvertFrom-Json
    Assert-True ($configData.Server.BaseUrl -eq "https://192.168.0.9:5081") "Client BaseUrl was not preserved."
    Assert-True ($configData.Server.CertificateSha256 -eq ("A" * 64)) "Client certificate pin was not preserved."
    Assert-True (Test-Path -LiteralPath $launcherStartMenu -PathType Leaf) "Client Start Menu shortcut is missing."
    Assert-ShortcutTargetsFile $launcherStartMenu $clientExe "Client Start Menu shortcut target is wrong."
    if ($launcherDesktop) {
        Assert-True (Test-Path -LiteralPath $launcherDesktop -PathType Leaf) "Client desktop shortcut is missing."
        Assert-ShortcutTargetsFile $launcherDesktop $clientExe "Client desktop shortcut target is wrong."
    }
    Assert-True ($global:GameNetTestFirewallRules.ContainsKey($clientRule)) "Client outbound firewall rule was not registered."
    Write-Host "Client install, connection settings and shortcut checks passed." -ForegroundColor Green

    $invalidIpRoot = Join-Path $testRoot "invalid-ip"
    $invalidIpFailed = $false
    try {
        & $clientSetupScript -ServerBaseUrl "https://169.254.10.1:5081" -CertificateSha256 ("A" * 64) -InstallRoot $invalidIpRoot
    }
    catch { $invalidIpFailed = $true }
    Assert-True $invalidIpFailed "Client setup accepted a link-local address."
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $invalidIpRoot "Client"))) "Invalid Client setup created an installation folder."

    $invalidPinRoot = Join-Path $testRoot "invalid-pin"
    $invalidPinFailed = $false
    try {
        & $clientSetupScript -ServerBaseUrl "https://192.168.0.9:5081" -CertificateSha256 (("A" * 63) + "Z") -InstallRoot $invalidPinRoot
    }
    catch { $invalidPinFailed = $true }
    Assert-True $invalidPinFailed "Client setup accepted a malformed certificate pin."
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $invalidPinRoot "Client"))) "Invalid pin setup created an installation folder."
    Write-Host "Client input validation checks passed." -ForegroundColor Green

    & $uninstallScript -Role All -InstallRoot $adminInstallRoot
    & $uninstallScript -Role All -InstallRoot $clientInstallRoot

    Assert-True (-not (Test-Path -LiteralPath (Join-Path $adminInstallRoot "Admin"))) "Admin files remain after uninstall."
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $clientInstallRoot "Client"))) "Client files remain after uninstall."
    Assert-True (-not (Test-Path -LiteralPath $managerStartMenu)) "Manager Start Menu shortcut remains after uninstall."
    Assert-True (-not (Test-Path -LiteralPath $launcherStartMenu)) "Launcher Start Menu shortcut remains after uninstall."
    Assert-True (-not $global:GameNetTestFirewallRules.ContainsKey($adminRule)) "Admin firewall rule remains after uninstall."
    Assert-True (-not $global:GameNetTestFirewallRules.ContainsKey($clientRule)) "Client firewall rule remains after uninstall."

    $tlsRuleName = "GameNet Accounts LAN API 5081"
    $global:GameNetTestFirewallRules[$tlsRuleName] = [pscustomobject]@{
        DisplayName = $tlsRuleName
        Program = "GameNet.Server"
    }
    & $uninstallScript -Role Admin -InstallRoot $adminInstallRoot
    Assert-True ($global:GameNetTestFirewallRules.ContainsKey($tlsRuleName)) "Removing Admin unexpectedly removed the shared Server TLS firewall rule."
    & $uninstallScript -Role Client -InstallRoot $clientInstallRoot
    Assert-True ($global:GameNetTestFirewallRules.ContainsKey($tlsRuleName)) "Removing Client unexpectedly removed the shared Server TLS firewall rule."
    & $uninstallScript -Role Server -InstallRoot (Join-Path $testRoot "server-only")
    Assert-True (-not $global:GameNetTestFirewallRules.ContainsKey($tlsRuleName)) "Removing Server did not remove the shared TLS firewall rule."
    Write-Host "Installer/uninstaller role-scoped firewall checks passed." -ForegroundColor Green
    Write-Host "Installer/uninstaller integration checks passed." -ForegroundColor Green
}
finally {
    $global:GameNetTestFailFirewall = $false
    try {
        & $uninstallScript -Role All -InstallRoot $adminInstallRoot -ErrorAction SilentlyContinue
        & $uninstallScript -Role All -InstallRoot $clientInstallRoot -ErrorAction SilentlyContinue
    }
    catch {}

    $cleanupPaths = @(
        (Join-Path $startMenu "Manager.lnk"),
        (Join-Path $startMenu "GameNet Launcher.lnk")
    )
    if (-not [string]::IsNullOrWhiteSpace($desktop)) {
        $cleanupPaths += Join-Path $desktop "GameNet Manager.lnk"
        $cleanupPaths += Join-Path $desktop "GameNet Launcher.lnk"
    }
    foreach ($path in $cleanupPaths) {
        if (Test-Path -LiteralPath $path) {
            Remove-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue
        }
    }
    if (Test-Path -LiteralPath $startMenu) {
        $remaining = @(Get-ChildItem -LiteralPath $startMenu -Force -ErrorAction SilentlyContinue)
        if ($remaining.Count -eq 0) {
            Remove-Item -LiteralPath $startMenu -Force -ErrorAction SilentlyContinue
        }
    }
    if (Test-Path -LiteralPath $testRoot) {
        Remove-Item -LiteralPath $testRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}
