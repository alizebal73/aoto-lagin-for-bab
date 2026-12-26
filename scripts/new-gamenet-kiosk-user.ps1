[CmdletBinding()]
param(
    [string]$UserName = "GameNetPlayer",
    [string]$FullName = "GameNet Customer",
    [string]$Description = "Standard local account for the GameNet restricted customer session"
)

$ErrorActionPreference = "Stop"
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Run this script as Administrator."
}

if ($UserName -notmatch '^[A-Za-z][A-Za-z0-9._-]{0,19}$') {
    throw "The local account name must be 1-20 characters and use letters, numbers, dot, underscore or hyphen."
}
if (Get-LocalUser -Name $UserName -ErrorAction SilentlyContinue) {
    throw "A local account with this name already exists. This script never resets an existing account password."
}

$password = Read-Host "Set a password for the customer Windows account (at least 14 characters)" -AsSecureString
if ($password.Length -lt 14) {
    $password.Dispose()
    throw "Use a password of at least 14 characters."
}

try {
    $user = New-LocalUser -Name $UserName -FullName $FullName -Description $Description -Password $password -AccountNeverExpires
    $usersGroup = Get-LocalGroup -SID ([Security.Principal.SecurityIdentifier]::new("S-1-5-32-545"))
    $usersMembers = @(Get-LocalGroupMember -Group $usersGroup.Name -ErrorAction Stop)
    if (-not ($usersMembers | Where-Object { $_.SID -and $_.SID.Value -eq $user.SID.Value })) {
        Add-LocalGroupMember -Group $usersGroup.Name -Member $user -ErrorAction Stop
    }

    $administratorsGroup = Get-LocalGroup -SID ([Security.Principal.SecurityIdentifier]::new("S-1-5-32-544"))
    $administrators = @(Get-LocalGroupMember -Group $administratorsGroup.Name -ErrorAction Stop)
    if ($administrators | Where-Object { $_.SID -and $_.SID.Value -eq $user.SID.Value }) {
        Remove-LocalGroupMember -Group $administratorsGroup.Name -Member $user -ErrorAction SilentlyContinue
        throw "The new customer account unexpectedly received administrator membership."
    }

    Write-Host "Standard local GameNet customer account created: $env:COMPUTERNAME\$UserName" -ForegroundColor Green
    Write-Host "The password was not saved to a file or printed. Keep a separate administrator account for maintenance."
}
finally {
    $password.Dispose()
}
