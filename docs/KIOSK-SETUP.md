# Windows customer Kiosk — safe setup and recovery

## Safety model

GameNet uses the Windows Assigned Access multi-app restricted-user experience for the separate local customer account. This is the common path for Windows 10/11 Pro and Enterprise. It does not replace the Windows shell and does not change the separate administrator account.

The script refuses to apply unless:
- the customer account is local, enabled and not a member of Administrators;
- a separate local administrator account exists;
- Windows edition/build supports Assigned Access;
- every allowed application is an existing local EXE;
- the configuration targets the selected customer account.

The script does not force a sign-out or reboot.

## 1. Prepare administrator access first

At the physical customer PC, sign in with the administrator account you will use for maintenance. Before doing anything else, verify that you know this account's password and can sign out and sign back in locally. Do not rely on an admin account that you have not tested.

Keep this administrator account separate from GameNetPlayer. Never add the customer account to local Administrators.

## 2. Create the customer account

Open Windows PowerShell 5.1 as Administrator:

~~~~powershell
$setup = Join-Path $env:ProgramFiles "GameNet\_setup"
& (Join-Path $setup "new-gamenet-kiosk-user.ps1")
~~~~

The script prompts for a strong password. It does not save or print the password and never creates an administrator account. The default local account name is GameNetPlayer.

## 3. Generate and validate the allow-list

Install the GameNet Client role first. Use the actual local executable paths present on that PC:

~~~~powershell
$setup = Join-Path $env:ProgramFiles "GameNet\_setup"
$client = Join-Path $env:ProgramFiles "GameNet\Client\GameNet.Accounts.Client.exe"
$output = Join-Path $env:ProgramData "GameNet\Kiosk\assigned-access.xml"

& (Join-Path $setup "new-assigned-access-config.ps1") -CustomerAccount ".\GameNetPlayer" -ClientExecutablePath $client -AllowedExecutablePaths @("C:\Program Files (x86)\Steam\steam.exe") -OutputPath $output

& (Join-Path $setup "set-gamenet-assigned-access.ps1") -Action Apply -XmlPath $output -CustomerAccount ".\GameNetPlayer" -ConfirmApply -ValidateOnly
~~~~

Add the real Epic/Zula executable paths, game EXEs, anti-cheat and required helper EXEs for that exact PC. Do not copy guessed paths. The validation command changes no Windows policy. It must report EmergencyRollbackAvailable: true and AutomaticRollbackMinutes: 15.

## 4. Apply with automatic recovery armed

Start from the local console, not Remote Desktop. Apply the policy with a 15-minute recovery window:

~~~~powershell
& (Join-Path $setup "set-gamenet-assigned-access.ps1") -Action Apply -XmlPath $output -CustomerAccount ".\GameNetPlayer" -ConfirmApply -RecoveryTimeoutMinutes 15
~~~~

Before changing Windows policy, GameNet saves the previous Assigned Access configuration in the protected C:\ProgramData\GameNet\Kiosk folder and registers a one-time Scheduled Task running as LocalSystem. If you do not explicitly confirm the test within 15 minutes, Windows automatically restores the previous Assigned Access configuration. The task is set to run when available if the PC was temporarily powered off.

The customer session is not forced open. Sign out from the administrator account, choose GameNetPlayer at the Windows sign-in screen and test the launcher and every approved app.

## 5. Confirm only after the test succeeds

After testing, sign out of GameNetPlayer, return to the administrator account and run:

~~~~powershell
$setup = Join-Path $env:ProgramFiles "GameNet\_setup"
& (Join-Path $setup "set-gamenet-assigned-access.ps1") -Action Confirm -ConfirmKioskTestPassed
~~~~

This cancels the automatic timer but retains the protected backup for manual rollback. Do not run Confirm before you have successfully returned to the administrator account and tested the customer session.

## 6. Emergency recovery

If the customer experience is broken or you do not confirm in time, the automatic rollback restores the previous Assigned Access policy. Sign in with the administrator account.

For immediate manual recovery, use GameNet Kiosk Recovery (Administrator) from the GameNet Start Menu, or open elevated PowerShell and run:

~~~~powershell
$setup = Join-Path $env:ProgramFiles "GameNet\_setup"
& (Join-Path $setup "recover-gamenet-kiosk.ps1")
~~~~

The recovery helper requests administrator elevation and restores the saved policy. You can also run set-gamenet-assigned-access.ps1 -Action Rollback directly. Manual rollback remains available even after the test was confirmed.

The normal GameNet uninstaller refuses to remove the Client role while the active Kiosk backup/marker exists. Run manual Rollback first; this prevents leaving a restricted customer account without the GameNet Client application.

## Important boundaries

- Assigned Access is supported on supported Windows Pro, Enterprise, Education and IoT Enterprise editions. GameNet currently uses the same Assigned Access path on Pro and Enterprise; it does not switch the Windows shell to Shell Launcher.
- The policy is account-specific. The separate administrator account remains outside the restricted customer session.
- The CI test validates XML generation and preflight, checks timer limits, and creates/verifies/removes a real SYSTEM scheduled recovery task. It does not apply an Assigned Access policy on a GitHub runner.
- Steam/Epic/Zula child processes, anti-cheat updaters and patchers must still be verified on a real customer PC before adding them to the allow-list.
- Test on one spare PC before deploying to customer stations.
