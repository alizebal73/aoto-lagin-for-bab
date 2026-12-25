# Windows customer Kiosk — setup and rollback

## Supported behavior

The customer account is a separate **standard local Windows account**. Keep an independent administrator account for maintenance. This flow uses Assigned Access multi-app restricted-user experience and does not replace the Windows shell.

The scripts never apply policy by default. A preflight operation validates the edition, account, administrator escape route, target XML and allowed executable files without changing Windows.

## Create the customer account

Open Windows PowerShell 5.1 as Administrator at the physical customer PC:

~~~~powershell
$setup = Join-Path $env:ProgramFiles "GameNet\_setup"
& (Join-Path $setup "new-gamenet-kiosk-user.ps1")
~~~~

The script prompts for a strong password. It does not save or print the password and never creates an administrator account. The default local account name is GameNetPlayer.

## Generate and preflight the XML

Install the GameNet Client role first so its Start Menu shortcut exists. Use the actual, local executable paths for the client and the approved launchers:

~~~~powershell
$setup = Join-Path $env:ProgramFiles "GameNet\_setup"
$client = Join-Path $env:ProgramFiles "GameNet\Client\GameNet.Accounts.Client.exe"
$output = Join-Path $env:ProgramData "GameNet\Kiosk\assigned-access.xml"

& (Join-Path $setup "new-assigned-access-config.ps1") -CustomerAccount ".\GameNetPlayer" -ClientExecutablePath $client -AllowedExecutablePaths @("C:\Program Files (x86)\Steam\steam.exe") -OutputPath $output
~~~~

Add the real Epic/Zula executable paths required by that PC; do not copy guessed paths. The script only allows existing local EXE files.

Validate without applying any policy:

~~~~powershell
& (Join-Path $setup "set-gamenet-assigned-access.ps1") -Action Apply -XmlPath $output -CustomerAccount ".\GameNetPlayer" -ConfirmApply -ValidateOnly
~~~~

The output includes whether the current Windows edition supports applying the policy. Validation does not modify Windows.

## Apply and rollback

After you have verified that the separate administrator account works locally and the allowed-app list contains every required application, apply explicitly:

~~~~powershell
& (Join-Path $setup "set-gamenet-assigned-access.ps1") -Action Apply -XmlPath $output -CustomerAccount ".\GameNetPlayer" -ConfirmApply
~~~~

The script schedules the MDM Bridge operation as LocalSystem because Windows requires the WMI Bridge client to run as SYSTEM. The previous Assigned Access configuration is saved with SYSTEM/Administrators-only ACLs. The script does not force a sign-out or reboot. Sign in as the customer account at the console to test it.

To restore the previous policy, run locally as administrator (this emergency rollback is also allowed from an elevated Remote Desktop session):

~~~~powershell
& (Join-Path $setup "set-gamenet-assigned-access.ps1") -Action Rollback
~~~~

Rollback restores the prior Assigned Access configuration (or removes the GameNet configuration when there was no prior one). Windows may retain Start-menu changes after policy removal; review the account and sign out/reboot as needed.

The normal GameNet uninstaller refuses to remove the Client role while the Kiosk backup/active marker exists. Roll back the policy first; this prevents leaving a restricted customer account with no GameNet Client application.

## Important boundaries

- Assigned Access is supported on Windows 10/11 Pro, Enterprise, Education and IoT Enterprise (build 16299+). Shell Launcher is a separate feature and is not supported on Pro.
- Apply only from a local console session, never over Remote Desktop. The actual customer sign-in and launcher experience must be tested at the local console.
- The CI test checks XML generation and preflight only. It does **not** apply policy on a GitHub runner.
- Steam/Epic/Zula child processes, anti-cheat updaters and patchers must be verified on a real customer PC before adding them to the allow-list.
- Keep the separate admin account and verify rollback access before enabling restricted-user experience.
