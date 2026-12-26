param(
    [string]$OutputPath
)

$ErrorActionPreference = "Stop"

$os = Get-CimInstance -ClassName Win32_OperatingSystem
$caption = [string]$os.Caption
$build = [int]$os.BuildNumber
$productType = [int]$os.ProductType
$edition = switch -Regex ($caption) {
    "IoT Enterprise" { "IoT Enterprise"; break }
    "Enterprise" { "Enterprise"; break }
    "Education" { "Education"; break }
    "Pro" { "Pro"; break }
    default { "Other/Unknown" }
}

$assignedAccessSupported = $productType -eq 1 -and $build -ge 16299 -and
    $edition -in @("Pro", "Enterprise", "Education", "IoT Enterprise")

$shellLauncherSupported = $productType -eq 1 -and $build -ge 17134 -and
    $edition -in @("Enterprise", "Education", "IoT Enterprise")

$shellLauncherState = "Unknown"
try {
    $feature = Get-WindowsOptionalFeature -Online -FeatureName "Client-EmbeddedShellLauncher" -ErrorAction Stop
    $shellLauncherState = [string]$feature.State
}
catch {
    $shellLauncherState = "NotAvailableOrQueryFailed"
}

$assignedAccessCmdlet = [bool](Get-Command -Name "Set-AssignedAccess" -ErrorAction SilentlyContinue)
$appIdService = Get-Service -Name "AppIDSvc" -ErrorAction SilentlyContinue
$appIdServiceState = if ($null -eq $appIdService) { "NotFound" } else { [string]$appIdService.Status }

$isAdministrator = ([Security.Principal.WindowsPrincipal]::new(
    [Security.Principal.WindowsIdentity]::GetCurrent()
)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

$recommendation = switch ($edition) {
    "Pro" { "Windows Pro supports Assigned Access restricted user experience. For a Win32/WPF launcher, evaluate the multi-app restricted experience; single-app Assigned Access is for UWP/Edge. Shell Launcher is not supported on Pro." }
    "Enterprise" { "Windows Enterprise supports Assigned Access and Shell Launcher. For a Win32/WPF custom shell, evaluate Shell Launcher plus a separate application-control policy." }
    "Education" { "Windows Education supports Assigned Access and Shell Launcher. Evaluate the option against the required Win32/WPF workflow." }
    "IoT Enterprise" { "Windows IoT Enterprise supports Assigned Access and Shell Launcher. Evaluate the option against the required Win32/WPF workflow." }
    default { "Edition could not be classified reliably. Do not apply a kiosk policy until the Windows edition is verified." }
}

$report = [pscustomobject]@{
    CapturedAt = (Get-Date).ToUniversalTime().ToString("o")
    ComputerName = $env:COMPUTERNAME
    WindowsCaption = $caption
    Version = [string]$os.Version
    BuildNumber = $build
    ProductType = $productType
    Edition = $edition
    AssignedAccessSupported = $assignedAccessSupported
    AssignedAccessManagementCmdletFound = $assignedAccessCmdlet
    ShellLauncherSupportedByEdition = $shellLauncherSupported
    ShellLauncherOptionalFeatureState = $shellLauncherState
    AppIDSvcState = $appIdServiceState
    CurrentUser = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
    CurrentUserIsAdministrator = $isAdministrator
    Recommendation = $recommendation
    ConfigurationChanged = $false
}

$json = $report | ConvertTo-Json -Depth 5
Write-Output $json

if (-not [string]::IsNullOrWhiteSpace($OutputPath)) {
    $fullPath = [System.IO.Path]::GetFullPath($OutputPath)
    $parent = Split-Path -Parent $fullPath
    if (-not [string]::IsNullOrWhiteSpace($parent) -and -not (Test-Path -LiteralPath $parent)) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }
    Set-Content -LiteralPath $fullPath -Value $json -Encoding UTF8
}

if ($edition -eq "Other/Unknown") { exit 2 }
exit 0
