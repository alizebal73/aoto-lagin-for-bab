$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$generator = Join-Path $repoRoot "scripts\new-assigned-access-config.ps1"
$outputPath = Join-Path ([System.IO.Path]::GetTempPath()) ("GameNet-AssignedAccess-" + [guid]::NewGuid().ToString("N") + ".xml")
$accountName = "GNKioskCI" + ([guid]::NewGuid().ToString("N").Substring(0, 8))
$passwordText = "Aa!" + [guid]::NewGuid().ToString("N") + "9z#"
$securePassword = ConvertTo-SecureString $passwordText -AsPlainText -Force
$createdUser = $false
$shortcutDirectory = Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs\GameNet"
$clientShortcut = Join-Path $shortcutDirectory "GameNet Launcher.lnk"
$createdShortcut = $false

try {
    New-LocalUser -Name $accountName -Password $securePassword -PasswordNeverExpires -AccountNeverExpires -Description "GameNet kiosk CI" | Out-Null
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

    if (-not (Test-Path -LiteralPath $clientPath -PathType Leaf)) {
        throw "Windows CI is missing notepad.exe required by the Assigned Access generator test."
    }
    if (-not (Test-Path -LiteralPath $allowedPath -PathType Leaf)) {
        throw "Windows CI is missing cmd.exe required by the Assigned Access generator test."
    }

    $generatorArguments = @{
        CustomerAccount = ".\$accountName"
        ClientExecutablePath = $clientPath
        AllowedExecutablePaths = @($allowedPath)
        OutputPath = $outputPath
    }
    & $generator @generatorArguments

    if (-not (Test-Path -LiteralPath $outputPath -PathType Leaf)) {
        throw "Assigned Access generator did not create its XML output."
    }

    [xml]$xml = Get-Content -LiteralPath $outputPath -Raw
    $namespace = [System.Xml.XmlNamespaceManager]::new($xml.NameTable)
    $namespace.AddNamespace("aa", "http://schemas.microsoft.com/AssignedAccess/2017/config")
    $namespace.AddNamespace("rs5", "http://schemas.microsoft.com/AssignedAccess/201810/config")

    $accountNode = $xml.SelectSingleNode("/aa:AssignedAccessConfiguration/aa:Configs/aa:Config/aa:Account", $namespace)
    if ($null -eq $accountNode -or $accountNode.InnerText -ne ".\$accountName") {
        throw "Assigned Access XML does not target the expected standard local user."
    }

    $appNodes = $xml.SelectNodes("/aa:AssignedAccessConfiguration/aa:Profiles/aa:Profile/aa:AllAppsList/aa:AllowedApps/aa:App", $namespace)
    if ($appNodes.Count -ne 2) {
        throw "Assigned Access XML should contain exactly two approved executable entries; found $($appNodes.Count)."
    }

    $clientNode = $null
    foreach ($node in $appNodes) {
        if ([string]::Equals($node.GetAttribute("DesktopAppPath"), $clientPath, [System.StringComparison]::OrdinalIgnoreCase)) {
            $clientNode = $node
            break
        }
    }

    if ($null -eq $clientNode) {
        throw "The GameNet client executable is not present in the allowed-app list."
    }

    $autoLaunch = $clientNode.GetAttribute("AutoLaunch", "http://schemas.microsoft.com/AssignedAccess/201810/config")
    if ($autoLaunch -ne "true") {
        throw "The GameNet client was not marked as the auto-launch application."
    }

    $startLayoutNode = $xml.SelectSingleNode("/aa:AssignedAccessConfiguration/aa:Profiles/aa:Profile/aa:StartLayout", $namespace)
    if ($null -eq $startLayoutNode) {
        throw "Assigned Access restricted-user profile is missing its required StartLayout node."
    }

    [xml]$startLayout = $startLayoutNode.InnerText
    $startNamespace = [System.Xml.XmlNamespaceManager]::new($startLayout.NameTable)
    $startNamespace.AddNamespace("start", "http://schemas.microsoft.com/Start/2014/StartLayout")
    $pinnedClient = $startLayout.SelectSingleNode("//start:DesktopApplicationTile", $startNamespace)
    if ($null -eq $pinnedClient -or $pinnedClient.GetAttribute("DesktopApplicationLinkPath") -notlike "*GameNet Launcher.lnk") {
        throw "The GameNet client Start Menu shortcut was not pinned in StartLayout."
    }

    Write-Host "Assigned Access XML generator test passed." -ForegroundColor Green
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
