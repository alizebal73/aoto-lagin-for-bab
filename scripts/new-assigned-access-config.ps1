param(
    [Parameter(Mandatory = $true)]
    [string]$CustomerAccount,

    [Parameter(Mandatory = $true)]
    [string]$ClientExecutablePath,

    [Parameter(Mandatory = $true)]
    [string[]]$AllowedExecutablePaths,

    [string]$OutputPath = ".\GameNet-AssignedAccess.xml",

    [switch]$DoNotAutoLaunchClient
)

$ErrorActionPreference = "Stop"

function Resolve-LocalExecutable {
    param([Parameter(Mandatory = $true)][string]$Path)

    if ([string]::IsNullOrWhiteSpace($Path)) {
        throw "An empty executable path was supplied."
    }

    if ($Path.StartsWith("\\")) {
        throw "Network/UNC executable paths are not accepted: $Path"
    }

    if (-not [System.IO.Path]::IsPathRooted($Path)) {
        throw "Executable paths must be fully qualified: $Path"
    }

    $resolved = (Resolve-Path -LiteralPath $Path -ErrorAction Stop).Path
    if (-not (Test-Path -LiteralPath $resolved -PathType Leaf)) {
        throw "Executable file not found: $resolved"
    }

    if ([System.IO.Path]::GetExtension($resolved) -ine ".exe") {
        throw "Only exact .exe paths can be added to this restricted-user profile: $resolved"
    }

    return $resolved
}

function Add-XmlElement {
    param(
        [System.Xml.XmlWriter]$Writer,
        [string]$LocalName,
        [string]$Value
    )

    $Writer.WriteStartElement($LocalName, "http://schemas.microsoft.com/AssignedAccess/2017/config")
    $Writer.WriteString($Value)
    $Writer.WriteEndElement()
}

# This script intentionally generates a configuration file only. It does not
# create accounts, change groups, write policy, or call the Assigned Access WMI bridge.
if (-not (Get-Command Get-LocalUser -ErrorAction SilentlyContinue)) {
    throw "The Windows LocalAccounts PowerShell module is unavailable. Use 64-bit Windows PowerShell 5.1."
}

$accountName = $CustomerAccount.Trim()
if ($accountName.Contains([string][char]92)) {
    $parts = $accountName.Split([char]92)
    if ($parts.Count -ne 2 -or $parts[0] -notin @(".", $env:COMPUTERNAME)) {
        throw "Only an existing local account is supported. Use .\GameNetPlayer or COMPUTERNAME\GameNetPlayer."
    }
    $accountName = $parts[1]
}

$localUser = Get-LocalUser -Name $accountName -ErrorAction Stop
if (-not $localUser.Enabled) {
    throw "The customer account is disabled: $accountName"
}

$administratorGroup = Get-LocalGroup -SID ([System.Security.Principal.SecurityIdentifier]::new("S-1-5-32-544"))
$adminMembers = @(Get-LocalGroupMember -Group $administratorGroup.Name -ErrorAction Stop)
$isAdministrator = $adminMembers | Where-Object {
    $_.SID -and $_.SID.Value -eq $localUser.SID.Value
}
if ($null -ne $isAdministrator) {
    throw "The customer account is a member of local Administrators. Use a standard, non-administrator account."
}

$clientExe = Resolve-LocalExecutable -Path $ClientExecutablePath
$clientShortcut = Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs\GameNet\GameNet Launcher.lnk"
if (-not (Test-Path -LiteralPath $clientShortcut -PathType Leaf)) {
    throw "GameNet Client Start Menu shortcut was not found. Install the Client role first: $clientShortcut"
}
$allowed = [System.Collections.Generic.List[string]]::new()
$allowed.Add($clientExe)

foreach ($path in $AllowedExecutablePaths) {
    $resolved = Resolve-LocalExecutable -Path $path
    if (-not ($allowed | Where-Object { [string]::Equals($_, $resolved, [System.StringComparison]::OrdinalIgnoreCase) })) {
        $allowed.Add($resolved)
    }
}

$profileId = [guid]::NewGuid().ToString("B").ToUpperInvariant()
$accountValue = ".\$accountName"
$fullOutputPath = [System.IO.Path]::GetFullPath($OutputPath)
$outputDirectory = Split-Path -Parent $fullOutputPath
if (-not [string]::IsNullOrWhiteSpace($outputDirectory) -and -not (Test-Path -LiteralPath $outputDirectory)) {
    New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
}

$settings = [System.Xml.XmlWriterSettings]::new()
$settings.Encoding = [System.Text.UTF8Encoding]::new($false)
$settings.Indent = $true
$settings.IndentChars = "  "
$settings.NewLineChars = [Environment]::NewLine
$settings.OmitXmlDeclaration = $false

$writer = [System.Xml.XmlWriter]::Create($fullOutputPath, $settings)
try {
    $writer.WriteStartDocument()
    $writer.WriteStartElement("AssignedAccessConfiguration", "http://schemas.microsoft.com/AssignedAccess/2017/config")
    $writer.WriteAttributeString("xmlns", "rs5", $null, "http://schemas.microsoft.com/AssignedAccess/201810/config")

    $writer.WriteStartElement("Profiles", "http://schemas.microsoft.com/AssignedAccess/2017/config")
    $writer.WriteStartElement("Profile", "http://schemas.microsoft.com/AssignedAccess/2017/config")
    $writer.WriteAttributeString("Id", $profileId)

    $writer.WriteStartElement("AllAppsList", "http://schemas.microsoft.com/AssignedAccess/2017/config")
    $writer.WriteStartElement("AllowedApps", "http://schemas.microsoft.com/AssignedAccess/2017/config")

    foreach ($exe in $allowed) {
        $writer.WriteStartElement("App", "http://schemas.microsoft.com/AssignedAccess/2017/config")
        $writer.WriteAttributeString("DesktopAppPath", $exe)

        if (-not $DoNotAutoLaunchClient -and [string]::Equals($exe, $clientExe, [System.StringComparison]::OrdinalIgnoreCase)) {
            $writer.WriteAttributeString(
                "rs5",
                "AutoLaunch",
                "http://schemas.microsoft.com/AssignedAccess/201810/config",
                "true")
        }

        $writer.WriteEndElement()
    }

    $writer.WriteEndElement() # AllowedApps
    $writer.WriteEndElement() # AllAppsList

    $startLayout = @'
<LayoutModificationTemplate xmlns:defaultlayout="http://schemas.microsoft.com/Start/2014/FullDefaultLayout"
    xmlns:start="http://schemas.microsoft.com/Start/2014/StartLayout"
    xmlns="http://schemas.microsoft.com/Start/2014/LayoutModification" Version="1">
  <LayoutOptions StartTileGroupCellWidth="6" />
  <DefaultLayoutOverride>
    <StartLayoutCollection>
      <defaultlayout:StartLayout GroupCellWidth="6">
        <start:Group Name="GameNet">
          <start:DesktopApplicationTile Size="2x2" Column="0" Row="0"
              DesktopApplicationLinkPath="%ALLUSERSPROFILE%\Microsoft\Windows\Start Menu\Programs\GameNet\GameNet Launcher.lnk" />
        </start:Group>
      </defaultlayout:StartLayout>
    </StartLayoutCollection>
  </DefaultLayoutOverride>
</LayoutModificationTemplate>
'@

    $writer.WriteStartElement("StartLayout", "http://schemas.microsoft.com/AssignedAccess/2017/config")
    $writer.WriteCData($startLayout)
    $writer.WriteEndElement()

    $writer.WriteStartElement("Taskbar", "http://schemas.microsoft.com/AssignedAccess/2017/config")
    $writer.WriteAttributeString("ShowTaskbar", "true")
    $writer.WriteEndElement()

    $writer.WriteEndElement() # Profile
    $writer.WriteEndElement() # Profiles

    $writer.WriteStartElement("Configs", "http://schemas.microsoft.com/AssignedAccess/2017/config")
    $writer.WriteStartElement("Config", "http://schemas.microsoft.com/AssignedAccess/2017/config")
    Add-XmlElement -Writer $writer -LocalName "Account" -Value $accountValue

    $writer.WriteStartElement("DefaultProfile", "http://schemas.microsoft.com/AssignedAccess/2017/config")
    $writer.WriteAttributeString("Id", $profileId)
    $writer.WriteEndElement()

    $writer.WriteEndElement() # Config
    $writer.WriteEndElement() # Configs
    $writer.WriteEndElement() # AssignedAccessConfiguration
    $writer.WriteEndDocument()
    $writer.Flush()
}
finally {
    $writer.Dispose()
}

# Parse the output again before reporting success.
[xml]$validated = Get-Content -LiteralPath $fullOutputPath -Raw
if ($validated.DocumentElement.LocalName -ne "AssignedAccessConfiguration") {
    Remove-Item -LiteralPath $fullOutputPath -Force -ErrorAction SilentlyContinue
    throw "Generated Assigned Access XML did not pass basic XML validation."
}

Write-Host "Assigned Access multi-app XML created; no Windows policy was applied." -ForegroundColor Green
Write-Host "Account: $accountValue"
Write-Host "Approved EXE count: $($allowed.Count)"
Write-Host "Client auto-launch: $(-not $DoNotAutoLaunchClient)"
Write-Host "Output: $fullOutputPath"
Write-Host ""
Write-Host "Review the allowed EXE list and test on one expendable PC before applying."
Write-Host "This XML is not an AppLocker policy and does not validate every child process or anti-cheat dependency."
