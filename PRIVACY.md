# Privacy policy

PackVice works on your files on your own computer. It sends nothing to the author, unless you turn on anonymous usage data, and it has no tracking. Usage data is off until you turn it on.

It only connects to these places, and each can be turned off:

| What | Where | When | Turn it off |
|---|---|---|---|
| Update check | `api.github.com` | Right after PackVice opens and every 6 hours while open, and when you select **Check now** (after GitHub asks PackVice to wait, the automatic checks wait until the time GitHub gives). Only the request for the latest release is sent, nothing about you or your files. | **Settings > Updates > Check for updates**, or the policy `DisableUpdateCheck` |
| Download of an update | `github.com` and the GitHub addresses it redirects to | Only when you select **Install** | Do not select it, or the policy `DisableUpdateCheck` |
| Sign in to Intune | `login.microsoftonline.com` | Only when you select **Sign in to Intune**, and to renew the sign-in while Stay signed in is on | Do not sign in, or the policy `DisableGraphSignIn` |
| Publish to Intune, the list of apps and groups | `graph.microsoft.com` | Only after you sign in and use the Publish to Intune page. What you publish goes to Microsoft: the app information, the commands, the rules, the assignments and the content of the package. Groups are searched only when **Look up groups** is on. | Do not sign in, or the policy `DisableGraphSignIn` |
| Upload of the package content | The Azure blob storage address (`*.blob.core.windows.net`) that Intune gives for this one file | Only while you publish. The sign-in token is never sent there | Do not publish |
| Winget catalog | `cdn.winget.microsoft.com`, and `api.github.com` and `raw.githubusercontent.com` when the catalog cannot be read | Only when you use the Winget page. The catalog index is downloaded the first time and when the saved copy is older than the number of hours in Settings > Winget. Searches are made on this PC | The policy `DisableWinget` |
| Download of a winget installer | The vendor's own address from the winget manifest (any HTTPS host) | Only when you select **Download**. The file must match the SHA256 of the manifest | Do not download, or the policy `DisableWinget` |
| PSADT toolkit | `api.github.com` and `github.com` (and the GitHub addresses it redirects to) | Only when you select **Download now** or **Check for the newest version** on the PSADT page | **Script only**, or the policy `DisablePsadtDownload` |
| App sign-in for scripts and the update watch | `login.microsoftonline.com` and `graph.microsoft.com` | Only after you set up app sign-in (Settings > Automation or `signin app`) and run a command or the update watch that publishes. The same app information goes to Microsoft as when you publish yourself | Do not set it up, or the policy `DisableAppSignIn` |
| Update watch | `api.github.com` and `github.com` for a GitHub source; the winget catalog and the vendor's address from the manifest for a winget source | Only for apps you watch, when you select **Check now** or **Run next step**, or when the scheduled task runs. Downloads must match the SHA256 of the manifest or of the GitHub release | Do not watch apps, or the policy `DisableUpdateWatch` |
| Hyper-V | The virtual machine you choose, on this PC, with PowerShell Direct | Only when you test or capture in Hyper-V. Nothing leaves the PC | Choose Windows Sandbox, or the policy `DisableHyperV` |
| Anonymous usage data | `northeurope-2.in.applicationinsights.azure.com` (Azure Application Insights) | Once a day, only after you turned it on. See below | **Settings > Privacy**, or the policy `DisableUsageData` |
| Another PC | The PC you name, on your own network or VPN, with WMI or Remote Registry | Only when you read another PC on the Installed apps page. Read-only | Do not connect |
| Report a problem, Suggest a feature | Your web browser opens `github.com`, or your mail program opens | Only when you select one of them. You see the text before you send it | Do not select them |

PackVice also starts a listener on `http://localhost` on a free port while a browser sign-in is open, to receive the answer of the Microsoft sign-in page. Nothing outside your PC can reach it, and it stops when the sign-in is done.

Microsoft's and GitHub's own privacy statements apply to those connections: [Microsoft Privacy Statement](https://www.microsoft.com/privacy/privacystatement) and [GitHub General Privacy Statement](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement).

## What usage data holds

Usage data is off until you turn it on under **Settings > Privacy**, or in the question on the first start. When it is on, PackVice sends one message a day, to the author of PackVice. Settings > Privacy > **What is sent** shows the exact text. It holds:

- The PackVice version, the day, the Windows build and version, the .NET Framework release, the theme, the display language and whether PackVice runs from the MSI install or as a portable exe.
- A counter for each page you opened and each feature you used, such as `msi_build`, `publish_new` or `sandbox_passed`: how often, never what with.
- When PackVice crashed: the type of the crash and the names of PackVice's own functions where it happened. Never a message, a path or a file.
- A random install ID, made when you turn usage data on, to count PCs without knowing whose they are. Turning usage data off deletes it.

It never holds paths, file names, app names, tenant or group names, or names of computers, users or domains, and the address of your PC is not kept. It is never sent while PackVice runs as SYSTEM, in Windows PE, during Windows setup or the Enrollment Status Page, or while a task sequence runs. Administrators turn usage data off for everyone with the policy `DisableUsageData`.

## What PackVice saves on your PC

Everything stays on the PC, and Settings or the folders below remove it.

| What | Where | Notes |
|---|---|---|
| Settings, recent files, pinned files, names of PCs you read, the client ID and tenant you set, and the usage data choice | `HKEY_CURRENT_USER\Software\PackVice` | **Settings > Privacy > Reset all settings** removes the settings. **Files > Recent files > Clear** removes the recent files |
| The Intune sign-in (when **Stay signed in** is on) | `%LOCALAPPDATA%\PackVice\Accounts` | The refresh token, encrypted with DPAPI for your Windows account. **Sign out of Intune** deletes it. With Stay signed in off it is only in memory |
| The library: apps, versions, commands, detection rules, assignments, icons and, when you keep them, the `.intunewin` of each version | `%APPDATA%\PackVice\Library`, or the folder you chose or your administrator fixed | Holds the paths of the source folders and, for each app, the Windows user name of the person who last changed it. Deleted apps wait in a `.deleted` folder until you remove them. On a share, everyone who can read the share can read the library |
| Test in Sandbox runs: scripts, results, logs and a copy of the content of an `.intunewin` | `%LOCALAPPDATA%\PackVice\Sandbox` | One folder for each run. Logs can hold paths and names from the app you tested. Delete the folders you do not need |
| Test records: the result of each test of a package, used by Test before publish | `%LOCALAPPDATA%\PackVice\Tests`, and a copy in the `tests` folder of the app in the library | Exit codes, detection results, leftovers and the path of the results folder |
| The Hyper-V password and the app sign-in secret | `%LOCALAPPDATA%\PackVice` | Encrypted with DPAPI for your Windows account. **Settings > Hyper-V** and **Settings > Automation** (or `signin clear`) remove them |
| Captures and package documentation | Where you save them, and the `docs` folder of the app in the library | A capture holds copies of the files the setup installed |
| Blueprints | `%APPDATA%\PackVice\Blueprints`, the library's `Blueprints` folder, or the folder your administrator fixed | Company settings such as names, links, group IDs and a certificate thumbprint. No secrets |
| Command line logs | `%LOCALAPPDATA%\PackVice\Logs` | Option names, never their values |
| The winget index | `%LOCALAPPDATA%\PackVice\Winget` | **Settings > Winget > Clear** removes it |
| The PSADT toolkit | `%LOCALAPPDATA%\PackVice\PSADT` | **Settings > PSADT package > Clear the cache** removes it |
| Winget downloads | `Downloads\PackVice` in your profile, or the folder you chose | The installers you downloaded |
| Update files | `%LOCALAPPDATA%\PackVice\Updates` | The files and the installer log of an update. Cleaned up later |
| Temporary files | `%TEMP%\PackVice` | Removed after use |

The files PackVice builds, such as MSI, MST, EXE, `.intunewin`, `.pvproj`, `.pvapp`, CSV and HTML reports, are saved where you choose.

A password you type to read another PC with **Connect as** is kept in memory for that connection and never saved. A `.pfx` password for signing is not saved either.

PackVice has no account with the author, and the author cannot see anything about your use of PackVice except the usage data you chose to send. Questions: [dbal.itx@gmail.com](mailto:dbal.itx@gmail.com).
