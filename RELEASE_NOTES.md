## Checksums

| File | SHA256 |
|---|---|
| `PackVice.msi` | `<sha256>` |
| `PackVice.exe` | `<sha256>` |

Check a download in PowerShell:

```powershell
(Get-FileHash .\PackVice.msi -Algorithm SHA256).Hash -eq '<sha256>'
(Get-FileHash .\PackVice.exe -Algorithm SHA256).Hash -eq '<sha256>'
```

## PackVice 3.0.0

PackVice 3.0.0 takes a package from the installer to Intune: test it in Windows Sandbox, publish it as a new app, an update or a replacement, and keep it in a library for the next version. The seven pages of 0.0.2 are still here, in a new layout. PackVice jumps from 0.0.2 to 3.0.0 to line up with the other Vice tools.

Please test it on a test machine and, for Publish to Intune, in a test tenant first, and report anything that does not work in [Issues](https://github.com/Baldissera88/PackVice/issues).

| | |
|---|---|
| Product code | `{255F8BB8-0644-442D-87C2-D17B1E80B15F}` |
| Upgrade code | `{7C1E5B52-3D0A-4F0E-9A63-5B8E0D2A6F41}` (unchanged) |
| Files | `PackVice.msi`, `PackVice.exe`, `SHA256SUMS.txt` |
| Needs | Windows 10 or 11, or Windows Server 2016 or later, with .NET Framework 4.5 or later (built in) |

**License.** From 3.0.0, PackVice is released under the Vice Tools License instead of the MIT license: free to use, also at work and for customers, but the source code may not be copied, changed or shared without permission. PackVice 0.0.2 and earlier releases stay under the MIT license.

### Highlights

- **Publish to Intune.** Upload a package as a new Win32 app, as an update of an app in Intune, or as a new app that supersedes another (Update or Replace), with commands, return codes, requirements, detection rules and assignments. A failed publish offers to delete the app that was made.
- **Test in Sandbox.** Install and uninstall in Windows Sandbox as SYSTEM and 32-bit like Intune does, run the detection rules, and read the exit codes, the new uninstall entries and the logs.
- **Library.** Save an app with its commands and rules. **New version** plans the changes for the next installer and goes on to build and publish it.
- **Winget.** Search the winget catalog, download an installer checked against the manifest hash, and hand it to the other pages.
- **Compare and check.** Compare two MSI files table by table, or run 22 deployment checks on one.
- **PSADT package.** Make a PSAppDeployToolkit 4 folder for an installer.
- **Installed apps.** List the apps of this PC or another one, with a silent uninstall command and a detection rule for each.
- **A new layout** with a sidebar, six themes, an Activity panel and a command palette (Ctrl+K).
- **Updates in one window, Report a problem, anonymous usage data (off until you turn it on) and an ADMX template** for the update check, usage data, Publish to Intune, Winget, the PSADT download, the sign-in app and tenant, the library folder and sandbox networking.

The [changelog](https://github.com/Baldissera88/PackVice/blob/main/CHANGELOG.md) has the full list and the [guide](https://github.com/Baldissera88/PackVice/blob/main/docs/GUIDE.md) goes through each task.

### Install

- **MSI**: per machine, into `C:\Program Files\PackVice`, with a Start menu shortcut. Silent: `msiexec /i PackVice.msi /qn`
- **Portable**: run `PackVice.exe` from anywhere. Nothing to install.

The MSI replaces PackVice 0.0.2 and the old 1.0.0 test build in place, with no uninstall needed. Your settings stay.

**Publish to Intune** needs an Intune role that can create and assign apps, and admin consent for the delegated permission `DeviceManagementApps.ReadWrite.All` for the Microsoft Graph Command Line Tools app, or for an app registration of your own (`GroupMember.Read.All` too, only if you use Look up groups). See the [README](https://github.com/Baldissera88/PackVice#publish-to-intune).

### Known limitations

- **Publish to Intune, Test in Sandbox, the PSADT download and reading another PC in Installed apps need Windows and a real environment to work.** Publish needs a tenant and an account with consent. Test in Sandbox needs Windows 10 or 11 Pro, Enterprise or Education with Windows Sandbox turned on and virtualization enabled. PSADT needs a connection to GitHub. Reading another PC needs administrator rights there and WMI or Remote Registry allowed through its firewall. The engines behind these pages are tested with fake services in the automatic tests, but the pages themselves are checked by hand on Windows, and they cannot be fully tried without a tenant or a PC like that. Try them on a test tenant and a test PC first.
- `PackVice.exe` and `PackVice.msi` are not signed yet. SmartScreen warns on downloaded copies, and AppLocker or WDAC need them signed with your own certificate. Releases are built by GitHub Actions and attested instead: `gh attestation verify .\PackVice.msi -R Baldissera88/PackVice`.
- Publish to Intune uses the Microsoft Graph beta endpoint for Win32 apps, the one the Intune admin center uses. Microsoft can change it.
- The winget catalog is read from Microsoft's catalog index. If Microsoft changes its format, PackVice says so and **Look up by ID** keeps working through GitHub, within GitHub's rate limit.
- PackVice does not bundle PSAppDeployToolkit. It downloads the template when you ask, and the package it makes was tested with PSADT 4.1.8.
- Script EXEs store the script as is. It is extracted to a temporary folder when it runs, so it is not hidden or protected.
- Changing the version or icon of a setup EXE with appended data can break that setup. PackVice warns about it. Work on a copy.
- An MST carries table changes only, not summary information changes.
- Some standard controls, such as the MSI editor grid, follow the dark themes only in part.
