# Testing PackVice on a real PC

For PackVice 3.0.0.

The automatic tests (`./tests/run.sh`) cover the engines with fake services. They cannot try the pages on Windows, Windows Sandbox, a real Intune tenant or another PC. This checklist does. Note anything that is wrong, with the text of the Activity panel, so it can be fixed.

Use a test PC (a virtual machine is fine) and, for Publish to Intune, a test tenant that is not in production. PackVice changes nothing outside the files you choose, except Publish to Intune and Library, which write to the tenant and the library folder.

## Before you start

1. Copy `PackVice.exe` to a folder, or install `PackVice.msi`. Have a few installers at hand: an MSI, an EXE (NSIS, Inno Setup or InstallShield), and an MSI that fails on purpose (exit code 1603).
2. For the Sandbox checks: Windows 10 or 11 Pro, Enterprise or Education, with **Windows Sandbox** turned on and virtualization enabled.
3. For the Intune checks: an account with an Intune role that can create and assign apps, and a test group.
4. Have LogVice at hand for **Open in LogVice**.

## 1. First start and the window

- [ ] A fresh profile opens the Welcome window: theme, then usage data (off unless you turn it on).
- [ ] Home shows the cards and, after you open a file, the recent files. Pin one, restart, and it is still there.
- [ ] The sidebar has 16 pages in four groups. Ctrl+B folds it. Below 1200 pixels wide (at 100% scale) it folds by itself, and opens over the page.
- [ ] Ctrl+K opens the command palette: a page, an action, a recent file and a setting can each be found and opened.
- [ ] All six themes work, and the window has no unreadable text in any of them. Try a standard control such as the MSI editor grid in a dark theme.
- [ ] At 150% and 200% display scale nothing is cut off or wrapped badly, in Settings and in the input windows.
- [ ] Close the window while a task runs (for example a Build MSI of a large folder, or a winget download): PackVice asks before it closes.
- [ ] Start a second task on another page while the first runs. The busy bar shows the newest one, and goes back to the first when the newest ends.

## 2. The MSI install

- [ ] A clean install puts PackVice in `C:\Program Files\PackVice` with a Start menu shortcut. `HKLM\SOFTWARE\PackVice` has `InstallDir`, and there is an `App Paths` entry.
- [ ] A PC without .NET Framework 4.5 refuses the install and says so.
- [ ] Install over 0.0.2, and over the 1.0.0 test build: the old version is replaced, with no uninstall, and the settings stay.
- [ ] While a job runs (Build MSI, Winget download, Sign, Publish to Intune, Installed apps on another PC) the button that started it shows a spinner and its word, the busy strip shows what goes on, and the window does not stop. When it ends the result line shows under the head, with a button that goes on.
- [ ] Publish to Intune shows "Waiting for Intune to prepare the upload" and "Intune is processing the file" with the seconds, and Cancel in the strip stops it after the current step.
- [ ] Install over 3.0.0 with PackVice open, and uninstall with `msiexec /x {255F8BB8-0644-442D-87C2-D17B1E80B15F} /qn`.
- [ ] Double-click a `.pvproj` and a `.pvapp` file. Right-click (Show more options on Windows 11) an `.msi`, `.mst`, `.exe`, `.ps1`, `.bat`, `.intunewin` file and a folder: the **PackVice** submenu has the entries of the table in the guide, and each opens the right page with the file. After an upgrade from 3.1.x the old **Open in PackVice** and **Analyze in PackVice** entries are gone. A double-click on an `.msi` or `.exe` still runs it.
- [ ] Portable exe: Settings > File Explorer > **Add PackVice to the right-click menu**, the menu shows; **Remove it**, it is gone.
- [ ] The version chip on Home: green dot when up to date; pink with the update bar when a newer release exists; point at it for the line; select it, Settings > Updates opens.
- [ ] Add and remove Programs shows the icon and no Repair or Change button.

## 3. Updates

- [ ] Settings > Updates > **Check now** says you have the latest version, or offers a newer one.
- [ ] With the MSI install and a newer release: **Install** downloads `PackVice.msi`, checks it, asks for administrator rights, and PackVice opens again in the new version.
- [ ] With a portable copy in a folder you can write to: **Install** replaces the exe and PackVice opens again.
- [ ] A portable copy in `C:\Program Files` without the MSI says it cannot replace itself, and where to find the download.
- [ ] The policy `DisableUpdateCheck` turns the check off and says so in Settings.

## 4. Analyze, MSI editor, Compare and check

- [ ] Open an NSIS, an Inno Setup, an InstallShield and a plain MSI. Silent install and uninstall commands and the MSI codes are right.
- [ ] MSI editor: edit a cell, add and delete a row, save as an MST, apply it again to the original, and check the result with Compare and check.
- [ ] Compare two MSI files (with an MST each): the changed tables, rows and cells are right. Save the HTML and CSV reports.
- [ ] Checks on an MSI with a known problem (no upgrade code, a custom action from a temporary folder) report it.
- [ ] `PackVice.exe --compare a.msi b.msi` and `--check a.msi` open the right page.

## 5. Build MSI, Script, EXE version and icon, Sign

- [ ] Build MSI from a folder, install it, build a higher version from the saved `.pvproj`, and check that it upgrades and that a lower version is refused.
- [ ] Script to EXE and to MSI: one of each, run it.
- [ ] EXE version and icon: change both on a copy of an EXE, and check in Explorer. A setup EXE with appended data gets the warning.
- [ ] Sign with a test certificate from the store and with a `.pfx`, and check the signature.

## 6. Intune package, PSADT package

- [ ] Intune package: create an `.intunewin` from an MSI and from an EXE, then open it and extract it.
- [ ] PSADT package: **Download now** gets the toolkit and says the hash matched. Make a package for an MSI and for an EXE, run `Invoke-AppDeployToolkit.ps1` on the test PC with install and uninstall, and look at the welcome dialog. Try **Script only**.
- [ ] The policy `DisablePsadtDownload` turns the download off.

## 7. Winget

- [ ] Search finds an app, shows its versions and installers, and downloads one into its own folder. The hash is checked.
- [ ] A download without a hash in the manifest is refused, and a changed file is deleted.
- [ ] With no connection, or when the catalog cannot be read, **Look up by ID** still works.
- [ ] 32-bit (x86) installers get **x64 and x86** as architectures in the package, not x86 only.
- [ ] The policy `DisableWinget` hides the page.

## 8. Installed apps

- [ ] This PC, as an administrator and as a standard user: the list has product code, scope, 32-bit and install date. A 32-bit app has **x64 and x86** as architectures when handed on.
- [ ] Another PC, with administrator rights there: WMI works, and Remote Registry is used when WMI is blocked. The error for a PC that cannot be reached says why.
- [ ] Each app has a silent uninstall command and a detection rule. Export to CSV.
- [ ] **Use in Publish to Intune** hands the app over with its commands and rules.

## 9. Test in Sandbox

- [ ] On a PC without Windows Sandbox, the banner says what is missing.
- [ ] An MSI install that passes: the report says it passed, with the exit codes, the new uninstall entries and the logs. **Use as detection rule** and **Use uninstall command** hand a finding back.
- [ ] An EXE install that passes, and one that exits 1603 (the report says it failed, with the meaning of the code).
- [ ] Run as SYSTEM and 32-bit, and with networking off. An install that needs the network fails with networking off and passes with it on.
- [ ] A rule that does not detect after the install is reported.
- [ ] **Open in LogVice** opens a log of the run.
- [ ] The package folder is read-only in the sandbox, and PackVice has not changed it.
- [ ] The policy `DisableSandboxNetworking` turns networking off.

## 10. Publish to Intune

Use the test tenant.

- [ ] Sign in with the browser, and again with a device code. For the default app, admin consent for `DeviceManagementApps.ReadWrite.All` is asked for when it is missing, and the message says so. Try it with an app registration of your own.
- [ ] Publish a new app from an MSI and from an EXE `.intunewin`. Check the app in the Intune admin center: name, publisher, commands, return codes, requirements, detection rules, logo and architectures.
- [ ] Load an MSI package, then an EXE one in the same session: the EXE app has no MSI product code and no MSI detection rule.
- [ ] Publish an update of an app, and a new app that supersedes another. The assignments of the app that was updated stay.
- [ ] Assign to a test group, All devices and All users, with an exclusion. Required, Available and Uninstall.
- [ ] Cancel an upload. PackVice offers to delete the app that was made, and deleting works.
- [ ] A large package uploads in blocks with progress, and the app installs on a test device.
- [ ] **Test detection on this PC** asks first, shows which rules it will run, and says whether the app is detected. A script that never ends stops after a minute.
- [ ] **Stay signed in** keeps the sign-in after a restart. **Sign out of Intune** removes it.
- [ ] The policies `DisableGraphSignIn`, `GraphClientId` and `GraphTenant` work: the page is hidden, or the sign-in app and tenant are set and cannot be changed.

## 11. Library

- [ ] Save an app, make **New version** from a new installer, and look at the plan. **Save, build and publish** goes on to Publish to Intune.
- [ ] **Check winget** finds a newer version of an app that has a winget ID.
- [ ] Export a `.pvapp` and import it on another PC.
- [ ] Use a folder on a network share, with two PCs: two apps can be changed at once, and a change of the same app says someone else changed it. With the share offline the page does not freeze.
- [ ] The policy `LibraryFolder` fixes the folder.

## 12. Usage data, Report a problem, policies

- [ ] **What is sent** shows exactly what would be sent. Turn usage data on and off. The policy `DisableUsageData` turns it off for good.
- [ ] **Report a problem** and **Suggest a feature** show the text before it leaves, and open the GitHub form or the e-mail.
- [ ] `policy/PackVice.admx` and `policy/en-US/PackVice.adml` load in the Group Policy editor (copy them to `PolicyDefinitions`), and every policy in them works: `DisableUpdateCheck`, `DisableUsageData`, `DisableGraphSignIn`, `GraphClientId`, `GraphTenant`, `DisableWinget`, `DisablePsadtDownload`, `LibraryFolder`, `DisableSandboxNetworking`, `BlockWingetHashMismatch`, `TestGate`, `DisableHyperV`, `BlueprintFolder`, `Blueprint`, `DisableUpdateWatch`, `DisableAppSignIn` and `AllowUnhashedDownloads`.

## 13. Command line and pictures

- [ ] `PackVice.exe --page msicompare` opens Compare and check. An unknown page ID opens Home, and the Activity panel says so.
- [ ] `PackVice.exe -- --odd.msi` opens a file whose name starts with `--`.
- [ ] `PackVice.exe --page home --theme vice --size 1400x900 --shot home.png` writes the picture and exits, with the Activity panel closed and the sidebar open, also on a PC where both are saved otherwise. With an unknown page ID it exits with code 2.
- [ ] Each picture in `docs/images` shows made-up data only, no real tenant, user, computer or company.

## 14. New in 4.0

- [ ] **Hyper-V.** Settings > Hyper-V: choose a VM and checkpoint, set the user and password, **Check** passes. As a non-administrator it says what is missing. Test in Sandbox with Test in: Hyper-V installs, detects, uninstalls and reverts the VM; the result is the same as in Windows Sandbox. Networking off by option disconnects the VM.
- [ ] **Test before publish.** Publish shows *Not tested* for a new package and blocks; **Test now** tests and comes back, then *Tested: passed*. Rebuilding the same files keeps the pass; changing a command needs a new test. With the override allowed, **Publish without a test** asks and is recorded. Policy `TestGate` = 1 removes the override.
- [ ] **Capture an install.** By hand in Windows Sandbox and in Hyper-V, and silently: **Done installing**, the review lists files, registry and shortcuts, noise is unticked with a reason. **Build MSI** installs and uninstalls cleanly (ICE checks in Compare and check), with its registry values, shortcuts and a service. **Save capture** and open it again.
- [ ] **MSIX.** **Build MSIX** from a capture; sign it with a certificate whose subject is the publisher; `Add-AppxPackage` installs it and the Start menu shows the app; `makeappx unpack /v` accepts it. Analyze opens it. Sign warns when the publisher differs.
- [ ] **Blueprints.** New, edit, duplicate, export, import. **Apply** on Intune package, Publish, PSADT package and Build MSI, with and without **Only empty fields**. Policy `Blueprint` locks the bar; `BlueprintFolder` reads a share.
- [ ] **Documentation** from the Library, a test result and after a publish: the HTML opens, prints to PDF on A4, shows the test and screenshots; the Markdown matches.
- [ ] **Update watch.** Watch an app from winget and one from GitHub; **Check now** finds a new version; **Run next step** downloads (hash checked), builds, tests, publishes to the pilot group, and after the pilot days widens to the old assignments. A download without a hash stops. **Schedule** creates the task; it runs at night with Hyper-V without anyone signed in, and with Windows Sandbox while signed in.
- [ ] **Commands.** `PackVice --version`, `PackVice help`, `PackVice test --app <name> --json`, `PackVice publish ... --json` (exit 3 when not tested), `PackVice signin app ... --secret-stdin` from PowerShell, `PackVice signin status`. `PackVice.com` never opens a window; the log in `%LOCALAPPDATA%\PackVice\Logs` opens in LogVice and holds no secrets.

## Reporting what you find

Open an [issue](https://github.com/Baldissera88/PackVice/issues) with the page, what you did, what you expected, and the Activity panel text (Report a problem copies it). Say whether it was the MSI or the portable exe, and the Windows version.
