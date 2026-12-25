# PackVice guide

This guide explains PackVice one task at a time. It is written for an endpoint admin who packages apps for Intune or Configuration Manager and has not used PackVice before. For a quick start, see the [README](../README.md).

All apps, names, tenants and computers in the pictures are made up.

**Contents**

- [The window](#the-window)
- [Analyze an installer](#analyze-an-installer)
- [Build an MSI from files](#build-an-msi-from-files)
- [Wrap an EXE in an MSI](#wrap-an-exe-in-an-msi)
- [Turn a script into an EXE or an MSI](#turn-a-script-into-an-exe-or-an-msi)
- [Change an MSI with a transform](#change-an-msi-with-a-transform)
- [Change the version and icon of an EXE](#change-the-version-and-icon-of-an-exe)
- [Find an app in winget](#find-an-app-in-winget)
- [Check and compare MSI files](#check-and-compare-msi-files)
- [Installed apps](#installed-apps)
- [PSADT package](#psadt-package)
- [Make an .intunewin file](#make-an-intunewin-file)
- [Test in Windows Sandbox](#test-in-windows-sandbox)
- [Publish to Intune](#publish-to-intune)
- [Library and New version](#library-and-new-version)
- [Sign files](#sign-files)
- [Command palette and keyboard shortcuts](#command-palette-and-keyboard-shortcuts)
- [Settings and policies](#settings-and-policies)
- [Updates](#updates)
- [Command line](#command-line)
- [Privacy](#privacy)
- [Troubleshooting](#troubleshooting)

## The window

![The PackVice window](images/home.png)

| Part | What it does |
|---|---|
| Sidebar | The pages in four groups: **Start** (Home, Library), **Inspect** (Analyze, Installed apps, Winget, MSI editor, Compare and check), **Build** (Build MSI, Script to EXE / MSI, EXE version and icon, PSADT package, Sign) and **Intune** (Intune package, Test in Sandbox, Publish to Intune). **Settings** is at the bottom. **Fold** shows only the icons. The sidebar also folds by itself in a narrow window |
| Top bar | Back and Forward, **Open**, a search box that opens the command palette, and the theme button |
| Page | The page you chose. The buttons of the page are in its head, and they are also in the command palette |
| Busy strip | Under the top bar while PackVice works: what it does, how long, a hint when it takes long, and Cancel where the job can be cancelled. A dot beside the page in the sidebar pulses, and the window title says "working". The button that started the job shows a spinner and its own word ("Building...", "Reading PC-01..."), and the other buttons are off until it ends |
| Result line | Under the head of the page when a job ends: green with a button to go on (Open folder, Test in Sandbox, Publish to Intune), amber for a note, red with the error in plain words and what to do. **Close** removes it |
| Activity panel | At the bottom, with Ctrl+J. Drag its top edge to change the height. A line for each thing PackVice did: files read, commands built, calls to Microsoft Graph, downloads. It also lists command line options that PackVice did not understand |
| Status | The version, and a note with **Install** when a new version is out |

**Open** (Ctrl+O) or a file dropped anywhere in the window opens the file on the right page: an MSI or MST in the **MSI editor**, an `.intunewin` in **Intune package**, a script in **Script to EXE / MSI**, a `.pvproj` or a folder in **Build MSI**, a `.pvapp` in **Library**, and any other file in **Analyze**.

**Home** starts with PackVice's name and a small version chip after it, for example `4.0.0` with a dot: green when PackVice is up to date, grey when the last check could not be made, pulsing while it checks, and none when the update check is off. Point at the chip for the full line, such as "Up to date, checked at 09:14"; select it to open Settings > Updates. When a new version is ready, the chip turns pink and a slim bar under it offers **What's new** and **Update**. Under it are your recent files and a card for each page. Select the pin of a file to keep it at the top. **Clear the list** removes the files that are not pinned.

**Handing a package on.** Most pages end with buttons such as **Test in Sandbox**, **Publish to Intune**, **PSADT package**, **Intune package** and **Save to library**. They open the next page with the app name, version, commands and detection rule already filled in, so you do not type them twice. You can change everything there.

**Themes.** Light, Dark, Vice, Terminal, Amber and Synthwave, and **System**, which follows the Windows app mode. Change it with the theme button or under Settings > Appearance.

## Analyze an installer

Open a setup EXE or an MSI, or drop it on the window. **Analyze** reads the file and shows:

- For an **EXE**: the installer type (Inno Setup, NSIS, InstallShield, WiX Burn, Advanced Installer, Squirrel, or a self-extracting archive), the silent install and uninstall commands, and the way to extract it.
- For an **MSI**: the product, upgrade and package codes, the version, install scope, the public properties you can set on the command line, and the details for an Intune detection rule.

Use **Copy report** for a ticket. The buttons after the report hand the file on: **Package for Intune**, **Test in Sandbox**, **PSADT package** and **Save to library**. For an MSI, **Check this MSI** and **Compare with another MSI** open [Compare and check](#check-and-compare-msi-files).

A silent switch that PackVice shows for an EXE comes from the installer type. Test it before you rely on it, with [Test in Windows Sandbox](#test-in-windows-sandbox).

## Build an MSI from files

**Build MSI** makes a clean, per-machine MSI from a folder or from single files.

1. Select **Add folder contents** or **Add files**, or drop a folder on the window.
2. Fill in the **Product** card: product name, manufacturer, version, description, install folder, architecture and an icon.
3. Add shortcuts if you want them (Start menu or desktop).
4. Check the **Upgrade code**. It stays the same for every version of this product. Select **Save project** to keep it in a `.pvproj` file, and open the project again for the next version.
5. Select **Build MSI** and choose where to save it.

The MSI removes older versions when it upgrades and blocks a downgrade. **Hide from Apps and Features** keeps the product out of the installed apps list.

For the next version, load the project, raise the **Version**, change the files and build again. Keep the upgrade code, or Windows Installer sees a different product. **New upgrade code** makes a new one, for a product that is not an update of another.

The **Commands** card is described in the next section.

## Wrap an EXE in an MSI

Intune can install an EXE directly, but an MSI is easier to detect, repair and remove. To wrap a setup EXE:

1. In **Build MSI**, add the setup EXE and the files it needs.
2. In the **Commands** card, enter the install command, for example `ExampleSetup.exe /S`, and the uninstall command from the vendor. If you do not have it, select **Find the uninstall command** (see below).
3. Build the MSI.

The commands run as SYSTEM, after the files are copied, with the install folder as the working folder. `[INSTALLDIR]` stands for the install folder.

Things to know:

- **Add the vendor's silent uninstall command.** Without it, removing the MSI removes the copied files and leaves the app installed. **Installed apps** and **Analyze** help you find the command, and so does **Find the uninstall command**.
- **Find the uninstall command.** The button next to the uninstall command installs the setup EXE once in [Windows Sandbox](#test-in-windows-sandbox), with the install command of the form, as SYSTEM. It reads the uninstall entries that the setup added and fills in the silent uninstall of the main one: the quiet uninstall string of the entry, the product code of an MSI, or the uninstall string made silent (`/S` for NSIS, `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART` for Inno Setup, and so on). When the setup adds several entries, a list lets you choose. There is no uninstall step, so the search is short. When the installer type is known, a first guess is filled in right away and marked **Guessed from the installer type, test it**. A guess is only a guess: the folder it uses is the usual one for the product name.
- **After a Sandbox test.** When [Test in Sandbox](#test-in-windows-sandbox) reports an entry left behind, **Use it in the package** brings the page the new uninstall command with the note **Uninstall command updated — build the MSI again**. Build the MSI again, because the command is stored in the MSI.
- **Exit codes.** Any exit code other than 0 fails the install and rolls it back. **Ignore exit codes of the commands** turns that off, for a setup that returns 3010 or similar.
- **Run the uninstall command on upgrade.** **Also run the uninstall command when a newer version of this MSI replaces it** is for setups that do not upgrade in place.
- **An MSI cannot run another MSI** while it installs. For an MSI from a vendor, make a [transform](#change-an-msi-with-a-transform) instead.

Test the result before you publish it.

## Turn a script into an EXE or an MSI

**Script to EXE / MSI** takes a `.ps1`, `.cmd`, `.bat`, `.vbs`, `.js`, `.wsf` or `.py` script.

1. Choose the script.
2. For an **EXE**, fill in the version information (product name, company, versions, copyright) and an icon. Choose whether it needs administrator rights (UAC prompt), and for a `.ps1` whether to use PowerShell 7 when it is installed. **Also bundle the other files in the script's folder** adds the files next to the script. Select **Build EXE**.
3. For an **MSI**, select **Continue to Build MSI**. The MSI copies the script to `ProgramData` and runs it as SYSTEM during the install.

The EXE carries the script, extracts it to a temporary folder when it starts, and runs it with the arguments it was given. The script is stored as it is, so it is not hidden or protected, and anyone who can run the EXE can read it. `.py` scripts need Python on the target device. A built EXE is not signed: see [Sign files](#sign-files).

## Change an MSI with a transform

The **MSI editor** opens an MSI like Orca. Open a file with **Open an MSI**, or drop it on the window.

![The MSI editor with the Property table](images/msi-editor.png)

- Select a table to see its rows. Edit a cell by selecting it. Add or delete a row. Filter the rows with the filter box.
- Import and export a table as an `.idt` file.
- **Files in the MSI** (binary data, such as the Icon and Binary tables). **Add row** in such a table asks for the file first and fills in the name from it, for example a new icon. To replace the file of a row, double-click its data cell, or right-click the row and choose **Replace the file**. **Save the file as** writes it to disk. Save the MSI to keep the change.
- Edit the summary information (title, author, template, package code and so on).
- Select **Apply transform** to open an existing MST on top of the MSI and keep working on it.
- **Save** (Ctrl+S) writes the MSI. **Save as transform** writes your changes to an `.mst` file and leaves the MSI as it was. Use a transform to change a vendor's MSI without touching it, and install with `msiexec /i App.msi TRANSFORMS=App.mst /qn`.

An MST holds table changes only. Changes to the summary information are not carried by an MST. PackVice asks before you close the window with unsaved changes.

## Change the version and icon of an EXE

**EXE version and icon** replaces the version information and the main icon of an EXE or DLL.

1. Choose the file and select **Read**. The current values fill the form.
2. Turn on **Replace the version information** or **Replace the main icon**, or both, and change the values.
3. Choose where to save. Choose the same path to change the file in place, and work on a copy to be safe.
4. Select **Apply version and icon**.

Windows writes the changes. A signed file loses its signature, so sign it again afterwards. A setup EXE with appended data (most installers) can break when its resources are rewritten, and PackVice warns about it. Test the result.

## Find an app in winget

The **Winget** page looks an app up in the winget community catalog and downloads its installer.

![The Winget page with the installers of one version](images/winget.png)

1. Type an ID, a name, a moniker or a tag and select **Search**, or type an ID such as `ExampleSoftware.ExampleNotes` and select **Look up by ID**.
2. Select the app and choose a version. The page lists the installers of that version with architecture, scope, type, locale, the download host, the SHA256 and the product code, and the silent switches.
3. Select an installer and **Download**. The file goes to `Downloads\PackVice\<id>\<version>\<architecture>-<scope>` in your profile, or to the download folder you chose in Settings > Winget.
4. Hand it on: **Build MSI**, **Intune package**, **Publish to Intune**, **PSADT package**, **Test in Sandbox** or **Save to library**.

PackVice reads the catalog itself, with no need for winget on the PC. The first time you use the page it downloads the catalog index (about 10 to 20 MB) and keeps a copy. It refreshes the copy when it is older than the number of hours in Settings > Winget (24 by default). **Refresh index** does it now.

**Downloads are checked.** The download must have a SHA256 in the winget manifest, or PackVice refuses it. If the file does not match, PackVice keeps it apart in a temporary folder, checks it and asks you (below). Nothing is installed or opened. The installer comes from the vendor's own address, not from Microsoft or GitHub.

**When the file has changed.** Some vendors, Google for example, serve their newest build at one fixed address, so the hash in the manifest is old as soon as they update (winget itself fails the same way). PackVice then opens a window with the expected and the actual SHA256, the signature of the file (the signer and whether it is valid), and the product name and version in the file against the version in the manifest. **Keep the file** is on only when the signature is valid. When the signer does not look like the publisher of the manifest, the window warns you. A file that is not signed, or has an invalid signature, can only be deleted, and the window says why. **Open the release page** opens the homepage of the manifest. A kept file goes to the download folder under its real name, and Build MSI, Intune package, Publish and Test in Sandbox get its real version, product code and SHA256, with a note that it differs from the manifest. An administrator can forbid keeping with the policy `BlockWingetHashMismatch`: the file is then always deleted.

**An MSI from winget.** When the installer is an MSI (type msi or wix) it needs no wrapping: **Build MSI** is off, and the next steps are **Intune package**, **Test in Sandbox**, **Publish to Intune**, **PSADT package** and **Make an MST** (a transform in the MSI editor).

**Silent switches.** When the manifest has none, PackVice uses the usual ones for the type: `/qn /norestart` for MSI, `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-` for Inno Setup, `/S` for NSIS, `/quiet /norestart` for WiX Burn. For a plain EXE it has none and says so. MSIX and APPX packages are not Win32 apps: add them to Intune as line-of-business apps. A winget app may need a different uninstall command than the one PackVice fills in. Test it.

**Rate limits.** The catalog index is one download a day at most. **Look up by ID** uses the GitHub API when the index cannot be read, and GitHub allows 60 requests an hour per network address without a token. When that is used up, the page says until when.

An administrator can turn the page off with the policy `DisableWinget`.

## Check and compare MSI files

**Compare and check** has two jobs.

![Two MSI files compared](images/msi-compare.png)

**Compare.** Choose MSI **A** and MSI **B**, and an MST for either if you like. Select **Compare or check**. The list on the left shows the tables with the number of changes. Select a table to see the changed rows with the old and new value of each cell, side by side. A **Summary** tab shows the summary information. **Swap A and B** exchanges the files.

| Option | What it does |
|---|---|
| **Changed tables only** | Hides tables that are the same |
| **Hide system tables** | Hides `_Validation`, `_Streams`, `_Storages` and `_SummaryInformation`. On by default |
| **Ignore the package code** | A new build always has a new package code, so it is not a difference. On by default |

**Check.** Choose one MSI and open the **Checks** tab. PackVice runs 22 checks and lists the findings by severity, each with an explanation. **Show in MSI editor** goes to the table and row.

| Check | What it finds |
|---|---|
| PV001 to PV004 | A missing or invalid product code, upgrade code or version, and a fourth version part that Windows Installer ignores |
| PV005 | ALLUSERS is not 1, so the app may not install per machine |
| PV006, PV007 | No major upgrade, or old versions removed only at the end |
| PV008 to PV010 | Custom actions that run a program from a temporary or user folder, run as the user instead of SYSTEM, or are skipped in a silent install |
| PV011, PV012 | A restart during the install, and a product hidden in Apps |
| PV013 to PV016 | Components without an ID, with the same ID, without a key path, or a 32-bit and 64-bit mismatch |
| PV017, PV018 | An embedded cabinet that is missing, and a nested installation |
| PV019 to PV022 | Launch conditions, a service that stays after uninstall, a missing manufacturer or product name, and no restart manager control |

**Export HTML** and **Export CSV** save the result as one self-contained HTML file or a CSV file. `PackVice.exe --compare a.msi b.msi` and `--check app.msi` open the page from the command line.

## Installed apps

**Installed apps** lists what is installed, from the uninstall keys in the registry, and turns an entry into a silent uninstall command and a detection rule.

![Installed apps with the details of one app](images/installed-apps.png)

- **This PC.** The page reads the machine entries (64-bit and 32-bit) and your own. **Include the profiles of other users** adds the entries of the loaded profiles. Run PackVice as administrator for that.
- **Another PC.** Type a computer name. PackVice uses WMI first, and Remote Registry when WMI is refused. You need to be an administrator on that PC, and the firewall must allow Windows Management Instrumentation. **Connect as** uses another account. Only the profiles that are loaded on that PC show their apps.
- **Show system components** and **Show updates** add those entries. Use the search box to filter.
- **The details** of the selected app: name, version, publisher, scope, install location, registry key, product code and the uninstall string. PackVice builds the **silent uninstall command**: `msiexec /x {code} /qn /norestart` for an MSI, the vendor's quiet string when there is one, and the usual switches for Inno Setup, NSIS, WiX Burn and Squirrel. For an unknown type it shows the uninstall string and says to test it.
- **The detection rule**: the MSI product code for an MSI, otherwise a registry rule on the app's uninstall key that compares the version. A rule for a user-context app works only when the app is installed for the user.
- **Use in Publish to Intune** hands the app name, publisher, version, uninstall command and detection rule to the Publish page. **Copy script** copies the detection script.
- **Export CSV** saves the list that is shown, in UTF-8 with a byte order mark so that Excel opens it.

## PSADT package

The **PSADT package** page wraps an installer in a PSAppDeployToolkit 4 folder, ready for Intune.

1. Choose the installer, or arrive from Analyze or Winget with it filled in.
2. Fill in the vendor, app name, version, architecture, language and revision, and the script author.
3. **Close these apps**: process names, one per line. The welcome dialog asks users to close them. Turn on **Show the welcome dialog (users can defer)** and set **Defer up to**. **Show the progress message** is for the install.
4. For an MSI, give an optional **Transform (MST)** and extra **Install arguments** such as `ALLUSERS=1`. For an EXE, the install arguments are the silent switches.
5. Fill in the **Uninstall product code** or the **Uninstall command**.
6. Choose an empty **Output folder** and select **Create the PSADT package**.

The toolkit has two ways in:

- **Download the toolkit.** PackVice gets the newest PSAppDeployToolkit 4 template from its GitHub releases, checks it against the hash GitHub publishes for the file, and edits the template's own `Invoke-AppDeployToolkit.ps1`. Select **Download now** or **Check for the newest version**. The copy is cached under `%LOCALAPPDATA%\PackVice\PSADT`.
- **Script only.** PackVice writes its own `Invoke-AppDeployToolkit.ps1` for the version it was tested with (4.1.8) and a note on which toolkit files to add.

PSAppDeployToolkit is a separate project under the LGPL-3.0 license. PackVice does not bundle it, does not change it, and leaves its license files in the output folder. An administrator can stop the download with the policy `DisablePsadtDownload`.

The package for Intune has `Invoke-AppDeployToolkit.exe` as its setup file, with the commands `Invoke-AppDeployToolkit.exe -DeploymentType Install -DeployMode Silent` and `-DeploymentType Uninstall -DeployMode Silent`. The same detection rule applies, and the return codes 60001 to 60012 count as failed. After **Create**, use **Open folder**, **Intune package**, **Test in Sandbox** or **Publish to Intune**. A preview of the script is on the page, with **Copy the PSADT script**.

## Make an .intunewin file

**Intune package** makes the `.intunewin` file that Intune needs, in the format of the Microsoft Win32 Content Prep Tool.

1. Choose the **Source folder**. Everything in it is packaged, so keep only what the setup needs.
2. Choose the **Setup file** inside the folder and the **Output folder**.
3. Check the **App settings**: install command, uninstall command, MSI product code and a detection file. PackVice fills them in from the setup file. The detection rule is the product code, or a file the install creates.
4. Select **Create .intunewin**.

**Open .intunewin** shows what is inside an existing file, and **Extract** unpacks it. The page shows the setup file, the sizes and, for an MSI, the product code and version.

After the file is made, hand it on: **Test in Sandbox**, **Publish to Intune** or **Save to library**.

## Test in Windows Sandbox

**Test in Sandbox** installs the app in Windows Sandbox, a clean, disposable Windows that is thrown away when it closes. It answers the questions Intune answers badly: does the install command work, does the detection rule find the app, does the uninstall work.

![Test in Sandbox with the result of a run](images/sandbox.png)

**What you need.** Windows 10 or 11 Pro, Enterprise or Education, Windows Sandbox turned on, and virtualization turned on in the firmware (and nested virtualization in a virtual machine). The banner at the top of the page says if something is missing, with how to turn it on and a **Copy the command** button. **Check again** reads it again. Windows Sandbox runs only once at a time.

**Run a test.**

1. Choose the **Source folder** and **Setup file**, or an `.intunewin` file. Arriving from another page fills this in.
2. Check the **Install command**, the **Uninstall command** and the **Detection rules**. Rules are edited on Publish to Intune and Intune package.
3. Check the options: **Memory**, **Turn on networking**, **Run as SYSTEM, like Intune**, **Run the commands as 32-bit, like the Intune Management Extension**, the **Uninstall** choice (below), **Close the sandbox when the test is done** and the **time limit per step**. The defaults are in Settings.
4. Select **Start the sandbox test**.

PackVice starts Windows Sandbox. It installs, runs the detection rules and reads the new uninstall entries. What happens next is the **Uninstall** choice. You can watch the steps on the page, and leave the page while it runs.

**Uninstall.** Choose what happens after the install:

- **Uninstall right after the install** (the default): the sandbox uninstalls at once, runs the rules again and looks for what the uninstall left behind.
- **Wait, I uninstall with a button**: the sandbox stays open after the install, so you can look around: the Apps list, the Start menu, the files and the shortcuts. The page shows **The app is installed in the sandbox. Look around, then uninstall.** with the **Uninstall command** in a box. It holds the command of the package. When the install added uninstall entries, a list offers their silent uninstall commands too. Change the command if you like and select **Uninstall now**. The sandbox runs it as SYSTEM, as 32-bit if that option is on, checks the rules and looks for what is left behind, then waits again, so you can edit the command and select **Uninstall again** as often as you need. **Finish** (or **Finish without uninstall** before the first attempt) ends the test: the logs are collected, and the sandbox closes if **Close the sandbox when the test is done** is on. The report is about the last attempt, and lists the earlier ones. If you close the Windows Sandbox window before you select Finish, PackVice notices after a few seconds and ends the report with a note. The sandbox waits for you for 120 minutes, counted again after every attempt, and then ends the test by itself. PackVice talks to the sandbox only through two small files in the results folder, and the command it sends is always the one in the box on the page.
- **Do not uninstall**: install, detection and the new uninstall entries only. The report says that the uninstall was not tested, which is a note and not a warning. The sandbox stays open unless **Close the sandbox when the test is done** is on.

The choice is saved as the default in Settings > Test in Sandbox.

**The report** is the same list as the progress: one table with a row for each step that shows its state while the test runs, and then the exit code, what it means (including the common Windows Installer codes such as 1603, 1618, 1619 and 1638) and the seconds. Above it is the verdict and a sentence for each point that failed:

- **Passed**: the install and the uninstall succeeded (in Wait mode, the last attempt), the app is detected after the install and not detected after the uninstall, and the uninstall left nothing of the install behind.
- **Passed with warnings**: everything above passed, but some uninstall entries that the install added are still there after the uninstall. They are listed as **Left behind after the uninstall**. A wrapper that runs another setup does this: an MSI that wraps `setup.exe /S` and removes only its own entry leaves the entry of the app.
- **Failed**: a step failed or timed out, or the rules do not match.

PackVice reads the uninstall entries three times: before the install, after the install and after the uninstall.

**Fix the uninstall.** When entries are left behind, or the package has no uninstall command, the report shows **Fix the uninstall** with a silent uninstall command made from the entry (when there are several, choose one in the list). The command is in a text box, so you can change it. Then:

- **Test again with this uninstall command** runs the whole test again with the same package and options. After an uninstall that left something behind, the new command runs after the command of the package.
- **Use it in the package** puts the command in the package and hands the package back to the page it came from. In **Build MSI** the command goes in the Uninstall command box with the note **Uninstall command updated — build the MSI again**: build the MSI again so it carries the command.

**Test again** (under the table) repeats the test without retyping anything. The package, the commands and the options stay in the page. You can edit the Uninstall command at the top before you do.

The report also shows:

- **New uninstall entries** that appeared during the install, with what happened to each after the uninstall (**Removed** or **Left behind**). Select an entry to turn on **Use as detection rule** and **Use uninstall command**, which change the package. **Hand the package back** returns it to the page you came from.
- **Logs** that the install wrote, with **Open**, and **Open in LogVice** when [LogVice](https://github.com/Baldissera88/LogVice) is installed. Set its path in Settings > Test in Sandbox if PackVice does not find it.
- **Open the results folder**.

**What PackVice does and does not do.** The package folder is shared with the sandbox read-only, and PackVice never changes it. The test runs only inside the sandbox. PackVice writes its scripts and reads the results in `%LOCALAPPDATA%\PackVice\Sandbox\<date-time>-<id>`. An install that needs the network works when networking is on. An administrator can turn it off for everyone with `DisableSandboxNetworking`.

## Test in Hyper-V

Next to Windows Sandbox, Test in Sandbox and Capture an install can use a Hyper-V virtual machine on this PC. Use it when Windows Sandbox is not available, when you need a domain-joined or a specific Windows build, or for the update watch at night without anyone signed in.

1. Make a Windows VM in Hyper-V Manager, sign in once with a local account, and take a checkpoint, for example `Clean`.
2. In **Settings > Hyper-V**, choose the VM and the checkpoint, type the user name of the VM and select **Set password**. **Check** tells you what is missing.
3. On **Test in Sandbox** (or **Capture an install**), choose **Test in: Hyper-V**.

Before each run PackVice turns the VM off, goes back to the checkpoint, starts it and copies the package in with PowerShell Direct. The steps are the same as in Windows Sandbox. After the run it turns the VM off and goes back to the checkpoint, unless you turn off **Revert to the checkpoint after the test**. PackVice needs to run as administrator or as a member of Hyper-V Administrators; if you are an administrator, Windows asks once. The password is kept protected for your Windows account only. Policy `DisableHyperV` turns Hyper-V off in PackVice.

## Test before publish

Publish to Intune needs a passed test of the exact package: the install ended with a success code, the detection rule found the app, the uninstall ended with a success code, and the detection rule no longer found it. Leftovers are listed as warnings.

The test must also have run in the same context as the package: as SYSTEM for a system app, as the user for a user app. PackVice recognizes "the exact package" by its contents, the commands and the detection rules, so building the same files again into a new `.intunewin` keeps the test, while any change to a file, a command or a rule needs a new test. Above the Publish button you see either *Tested: passed in Windows Sandbox on 24 December 2026 (this exact package)* or *Not tested* with **Test now**, which opens Test in Sandbox with the package and comes back to Publish.

In **Settings > Test before publish** you can allow **Publish without a test**. PackVice then asks before it publishes and records that it did. Policy `TestGate` = 1 makes the test required for everyone, 0 lets users choose. The same gate applies to the command line and the update watch.

## Capture an install

![Capture an install with a setup file and Windows Sandbox](images/capture.png)

**Capture an install** (under Build) turns a setup that cannot be made silent, or that you want to clean up, into an MSI or an MSIX.

1. Choose the setup file and, if needed, its arguments. Choose **Install by hand** (you click through the setup in the window) or **Run silently**, and the environment: Windows Sandbox or Hyper-V.
2. Select **Start capture**. PackVice records the machine, runs the setup, and when you select **Done installing** (or the silent setup ends) records it again and compares.
3. **Review** shows what changed on three tabs: **Files**, **Registry**, and **Shortcuts and services**. Noise such as temp folders, logs and Windows Update is unticked, with the reason in **Why left out**. Untick anything else that does not belong; **Exclusions** keeps your own rules for next time.
4. Select **Build MSI**, **Build MSIX** or **Save capture** (a `.pvcap` file you can open again later). After a build, **Test in Sandbox** tests the new package.

The MSI gets the files, registry values, shortcuts and services. Files and settings in the user profile are listed but not put in the package, because the package installs for the whole machine. Drivers, COM registration as such, firewall rules and file permissions are not converted.

## MSIX packages

- **Build MSIX** on Capture an install writes an MSIX package with the files (in the VFS folders), the registry (as Registry.dat), one app per Start menu shortcut and the icon of the program. Give the publisher as the subject of your signing certificate, for example `CN=Example Corp`. When `makeappx.exe` from the Windows SDK is found, PackVice can use it to compress the package (Settings > Capture an install).
- **Analyze** opens `.msix` and `.appx` files and shows the identity, version, capabilities, apps and signature.
- **Sign** signs `.msix` files and warns when the publisher in the package is not the subject of the certificate, because Windows then refuses to install it.

Services, COM servers and shell extensions in an MSIX are not converted; PackVice warns about them.

## Blueprints

A blueprint is a company template: the settings you use for every package of one company or customer. Make them in **Settings > Blueprints** (**New**, **Edit**, **Duplicate**, **Import**, **Export**, **Default blueprint**).

A blueprint holds a name pattern such as `{Publisher} {Name} {Version}`, the publisher, owner, information and privacy links, the MSI manufacturer and PSADT vendor and logo, the Intune defaults (install as system or user, restart, maximum run time, return codes, architectures, minimum Windows, requirements, assignments and notifications), the detection preference, the output folder, the signing certificate and the pilot group for the update watch.

Intune package, Publish to Intune, PSADT package and Build MSI have a **Blueprint** bar: choose one and select **Apply**. **Only empty fields** keeps what you already filled in. The chosen blueprint is remembered for a library app.

Blueprints are `.pvblueprint` files. Policy `BlueprintFolder` points everyone to a shared folder, and policy `Blueprint` forces one blueprint and locks the bar.

## Package documentation

**Documentation** on a library version, **Save documentation** on a test result, and **Save documentation** after a publish write one document for the package: app and version, source file with hash and signature, commands, detection rules, requirements, the test result with leftovers and screenshots, the Intune settings and the version history. It is one HTML file that prints well (print it to PDF from the browser) and a Markdown file, in the `docs` folder of the app in the library. From the command line: `doc --app <name>`.

## Update watch

![Update watch with four apps at different stages](images/watch.png)

**Update watch** (under Intune) keeps library apps up to date in Intune, on your own PC, without a cloud service.

1. In the Library, choose an app and select **Watch for updates**. Choose the source (winget, or a GitHub repository with a file pattern), whether to publish by itself, how (a new app that supersedes the old one, or a separate app), the pilot group (object ID) and how many days the pilot lasts (3 by default).
2. **Update watch** lists the watched apps with the newest version, the stage and the next step. **Check now** looks for new versions; **Run next step** does the next step for an app.

For a new version the watch downloads the installer and checks it against the hash in the winget manifest or the GitHub release (without a hash it stops, unless Settings or policy `AllowUnhashedDownloads` allows it), builds the package with the settings of the last version and the app's blueprint, tests it, publishes it as Required to the pilot group, and after the pilot days gives it the assignments of the old app. It stops with a reason at any step that fails, and never publishes an untested package.

**Schedule** makes a Windows scheduled task that runs `PackVice.com watch run` every night. With Windows Sandbox the task runs only while you are signed in, because Windows Sandbox needs a desktop; with Hyper-V it can run without anyone signed in. For publishing without you, set up app sign-in (below). Policy `DisableUpdateWatch` turns the watch off.

## Publish to Intune

**Publish to Intune** creates a Win32 app in your tenant from a package.

![Publish to Intune](images/publish.png)

### Before the first time

You need a work account with an Intune role that can create and assign apps, such as Intune Administrator or Application Manager. PackVice signs in with the **Microsoft Graph Command Line Tools** app by default, and that app needs admin consent for the delegated permission `DeviceManagementApps.ReadWrite.All`. A Global Administrator or Intune Administrator can give it. If your tenant does not allow that app, use [your own app registration](#use-your-own-app-registration).

Select **Sign in to Intune** (on the page, or in the command palette). The Microsoft sign-in page opens in your browser. The page shows who is signed in and has **Sign out of Intune**.

### Make the app

The page is one scroll with these cards:

1. **Package.** The `.intunewin`, or a source folder and setup file that PackVice packages with **Make .intunewin**. It shows what the file holds.
2. **App information.** Name, publisher, version, description, information and privacy URLs, developer, owner, notes and a logo. Name and publisher are required.
3. **Program.** The install and uninstall commands (both required), install behavior (System or User), device restart behavior, maximum run time, **Allow uninstall from the Company Portal**, and the return codes. **Standard codes** fills in the usual ones (0 and 1707 success, 3010 soft restart, 1641 hard restart, 1618 retry). Add your own, such as `3010`.
4. **Requirements.** The architectures (x64, x86, Arm64), the minimum Windows version, and extra rules. *Intune installs the app only on a PC where every rule is true.*
5. **Detection.** At least one rule is required, and **all of them must be true**. Add an **MSI product code**, a **file or folder** (exists, date, version, size), a **registry** value, or a **PowerShell script** that ends with exit code 0 and writes something. File and registry rules have a **Check the 32-bit** option for 64-bit PCs. **Test detection on this PC** runs the rules as a script on this PC with Windows PowerShell and says whether the app is detected. It is for an app that is already installed here.
6. **Assignments.** Optional. Pick **Required**, **Available** or **Uninstall**, and the target: a group, **All devices** or **All users**, or **Exclude this group**. Available is for users, not devices. Without an assignment, the app is in Intune but nobody receives it. Turn on **Assign the app as listed above** to assign when publishing. Without **Look up groups**, paste the group ID. With it, **Find** searches by name.
7. **How to publish.** Choose one of the three ways below.

When the form is complete, **Publish** turns on in the head of the page.

### New app

Creates a new app in Intune. Select **Publish**. PackVice creates the app, uploads the content in blocks with a progress bar, commits it and sets the app to use it. When it is done, **Open in Intune** shows the app in the admin center, **Save to library** keeps it, and **Publish another** starts again. **Cancel** stops after the current block.

### Update an app

Choose **Update an app in Intune** and **Choose app** from the Win32 apps in your tenant. PackVice uploads a new content version to that app and updates its information, commands, return codes and rules to what is on the page. The app keeps its ID, its assignments and its place in Intune, so devices that have it get the new version. Detection and requirement rules and return codes are replaced as a whole, so check them. If assignments are on, the new ones are added to the existing ones.

Use this for a new version of an app with the same detection (for example a file version or an MSI product code range). Detection by an MSI product code of one version does not find the next version: change the rule, or supersede.

### New app that supersedes an app

Choose **New app that supersedes an app**, choose the old app and the type:

- **Update** installs the new app over the old one, without an uninstall.
- **Replace** uninstalls the old app first.

PackVice creates a new app as above and then sets the relationship in Intune. This is the way to move to a new MSI product code, or to a different package type. After devices have the new app, you can remove the old one in Intune.

### If something fails

A failed or cancelled publish of a new app or a replacement offers **Delete the app that was made**, so no half-made app stays in Intune, and **Back to the form** to try again. An error from Microsoft Graph is shown with its message and the step it happened in. The Activity panel has the call, the path, the status and the request ID of each Graph call, which a support case needs.

### Use your own app registration

1. In Microsoft Entra ID, register an app. Add the redirect address `http://localhost` under **Mobile and desktop applications**. Turn on **Allow public client flows** if you use Device code.
2. Under API permissions, add the delegated Microsoft Graph permission `DeviceManagementApps.ReadWrite.All`, and `GroupMember.Read.All` if you use Look up groups. Grant admin consent.
3. In PackVice, open Settings > **Sign in to Intune**, enter the **Client ID** and, if you want, the **Tenant** (an ID or a domain such as `example.onmicrosoft.com`), and sign in again.

An administrator can fix both for every user with the policies `GraphClientId` and `GraphTenant`. A value that is set by policy shows in Settings but cannot be changed.

### Sign-in settings

| Setting | What it does |
|---|---|
| **Method** | **Browser** opens the Microsoft sign-in page on this PC. **Device code** shows a code to type on any device, for a PC without a browser or a proxy that blocks local sign-in |
| **Stay signed in** | Keeps the sign-in on this PC for the next start, protected for your Windows account. Turn it off on a shared PC |
| **Look up groups** | Lets you search Entra groups by name when you assign an app. It asks for one more permission, so sign in again after you change it |
| **Client ID**, **Tenant** | The app registration and tenant to use, see above |

PackVice talks to Microsoft Graph at `graph.microsoft.com` and to the Microsoft sign-in service. The upload goes to an Azure blob storage address that Intune gives for this one file, without your sign-in token. The policy `DisableGraphSignIn` turns the page off.

## Library and New version

The **Library** keeps the apps you packaged, so the next version starts from what you did last time.

![The Library](images/library.png)

**Save an app.** Use **Save to library** on Analyze, Winget, Intune package, Publish to Intune or the PSADT page, or **Import** a `.pvapp` file. The app is saved with its name, publisher, description, icon, commands, detection rules, requirements, return codes, assignments and its versions. **Edit** changes the details, and **Icon** the logo.

**The page.** The apps are on the left, with the newest version and when it was last published. The selected app shows its versions with the date added, when it was published, the result of a sandbox test and the Intune app ID, and the commands and detection of the selected version.

| Button | What it does |
|---|---|
| **New version** | Plans the next version, see below |
| **Build .intunewin** | Makes the `.intunewin` of the selected version |
| **Test in Sandbox** | Opens the version on the Sandbox page |
| **Publish** | Opens the version on the Publish page, as an update, a replacement or a new app |
| **Check winget** | For an app that came from winget: looks for a newer version in the catalog and offers to download it and start New version |
| **Open source folder** | Opens the folder of the selected version |
| **Export** and **Import** | Save an app as a `.pvapp` file, or add one to the library |
| **Delete** | Moves the app to a `.deleted` folder in the library, so nothing is lost for good |

**New version.**

1. Select the app and **New version**.
2. Choose the new installer, or the download of the winget version.
3. PackVice shows the changes it plans: the new version number (from the MSI or the EXE), the new setup file name in the commands, the new MSI product code in the commands and in the detection rule, and the new version in file and registry detection rules that compare a version. The requirements, return codes and assignments carry over.
4. Read the warnings in **Check these**. For example, a detection script that contains the old version number is not changed, and a version that is not higher than the old one is flagged. Correct the **Version**, the **Install command** and the **Uninstall command** if needed.
5. Choose **Save**, or **Save, build and publish**, which builds the `.intunewin` and opens Publish to Intune with the update or the replacement ready. **Keep the .intunewin in the library** keeps a build for each version.

**Where the library is.** By default in `%APPDATA%\PackVice\Library`. Change it with **Change** or in Settings > Library, or fix it for everyone with the policy `LibraryFolder`. It can be a network share that a team uses together. Each app is its own folder, so two people can work on different apps at once. If two people change the same app, the second save says that someone else changed it, and lets you reload or keep your changes. The page reads the folder in the background, so a slow share does not freeze it. The saved file records the Windows user name of the last person who changed an app.

## Sign files

**Sign** signs EXE, DLL, MSI, MST and script files with a code signing certificate, and checks signatures.

1. **Add files to sign**, or drop them on the page.
2. Choose the certificate: **From the store** (select **Refresh** to read it again), or **Or a .pfx file** with its **PFX password**.
3. Leave the **Timestamp server** filled in. A timestamp keeps the signature valid after the certificate expires. Leave it empty to sign without one.
4. Select **Sign the files**. **Check signatures** shows the state of each file in the list.

The files are not code signed in a PackVice release, so SmartScreen warns on a download, and AppLocker or WDAC need a signature you trust. Sign the packages you build for your own devices. Editing a file removes its signature, so sign last.

## Right-click in File Explorer

Right-click a file or folder in File Explorer and choose **PackVice** to open it straight on the page you want. On Windows 11 the menu is under **Show more options** (or press Shift+F10).

| What you right-click | PackVice menu |
|---|---|
| `.msi` | Open in the MSI editor, Analyze, Run checks, Make an Intune package, Test in Sandbox |
| `.mst` | Open in the MSI editor |
| `.exe` | Analyze, Wrap in an MSI, Make an Intune package, Test in Sandbox, Edit version and icon, Sign |
| `.ps1` | Make an EXE or MSI, Sign |
| `.bat`, `.cmd`, `.vbs` | Make an EXE or MSI |
| `.intunewin` | Open in PackVice |
| A folder | Make an Intune package, Build an MSI from this folder |

The MSI adds the menu for everyone on the PC. With the portable `PackVice.exe`, open **Settings > File Explorer** and select **Add PackVice to the right-click menu**: it is added for you only, without administrator rights, and opens that copy of PackVice. Select **Remove it** before you move or delete the exe. If you later install the MSI, Settings > File Explorer offers to remove the menu of the portable copy, so the installed one is used.

PackVice never becomes the program that opens installers: a double-click on an `.msi` or `.exe` still runs it. Each right-click opens a new PackVice window.

## Command palette and keyboard shortcuts

**Ctrl+K** (or Ctrl+P, or the search box in the top bar) opens the command palette. Type to find a page, an action of the page you are on, a recent file or a setting, and press Enter. It shows the keys next to the commands.

| Keys | What it does |
|---|---|
| Ctrl+K or Ctrl+P | Command palette |
| Ctrl+O | Open a file or folder |
| Alt+Left, Alt+Right | Back and Forward |
| Alt+1 to Alt+9 | Home, Library, Analyze, Installed apps, Winget, MSI editor, Build MSI, Intune package, Publish to Intune |
| Ctrl+B | Fold or unfold the sidebar |
| Ctrl+J | Show or hide the Activity panel |
| Ctrl+, | Settings |
| F1 | The Help menu: Guide, Keyboard shortcuts, What's new, Report a problem, Suggest a feature, Usage data, Check for updates and About |
| Ctrl+S | Save, in the MSI editor |
| Esc | Close the palette or a dialog |

## Settings and policies

![Settings](images/settings.png)

Select **Settings** in the sidebar (Ctrl+,). The search box at the top finds a setting. Settings are kept for your Windows account in `HKEY_CURRENT_USER\Software\PackVice`. A setting that your administrator fixed shows as read-only.

| Page | Settings |
|---|---|
| Appearance | Theme, fold the sidebar, start page (Home or the page you used last) |
| Files | Default output folder, and the recent files |
| Updates | Check for updates, Check now, the release page and What's new |
| Privacy | What PackVice sends, usage data and **What is sent**, Report a problem, and **Reset all settings** |
| Sign in to Intune | Method, Stay signed in, Look up groups, Client ID and Tenant |
| Test in Sandbox | Memory, networking, run as SYSTEM, 32-bit, time limit, what happens after the install (uninstall at once, wait for a button, or not at all), close when done and the LogVice program |
| PSADT package | The script author, and **Clear the cache** of the toolkit |
| Winget | How old the index may get, the download folder and the index copy |
| Library | The library folder, and **Keep builds in the library** |

**Policies.** The administrative template is in the [`policy`](../policy) folder: `PackVice.admx` and `en-US/PackVice.adml`. Copy them to your central store, or import them into Intune as custom ADMX. They are machine policies under `HKLM\SOFTWARE\Policies\PackVice`.

| Policy | Value | What it does |
|---|---|---|
| Turn off the update check | `DisableUpdateCheck` = 1 | No check, no update note. Settings > Updates says "Updates are managed by your organization", and the version chip shows no dot. Use it when you deploy PackVice yourself |
| Turn off usage data | `DisableUsageData` = 1 | No counting, no question, and the user cannot turn it on |
| Turn off Publish to Intune | `DisableGraphSignIn` = 1 | No sign-in, and the page is not in the sidebar |
| Client ID for the sign-in to Intune | `GraphClientId` (text) | The app registration to sign in with. Must be a GUID |
| Tenant for the sign-in to Intune | `GraphTenant` (text) | A tenant ID or domain |
| Turn off Winget lookup | `DisableWinget` = 1 | No Winget page, and no call to the winget catalog or the winget packages on GitHub |
| Turn off the PSADT download | `DisablePsadtDownload` = 1 | The page only writes the script |
| Library folder | `LibraryFolder` (text) | Fixes the library folder |
| Turn off networking in the sandbox | `DisableSandboxNetworking` = 1 | The sandbox always starts without networking |
| Do not keep a winget download that differs from the manifest | `BlockWingetHashMismatch` = 1 | A download with another hash than the manifest is always deleted |

## Updates

Every time PackVice opens, right after the window is shown, and then every 6 hours while PackVice is open, it asks GitHub for the latest release of PackVice. The version chip on Home shows the answer. When there is a newer one, the chip turns pink, and a slim bar on Home and the Activity panel say so. When a check fails, the chip, Settings > Updates and About say why in a few words: GitHub asked PackVice to wait (with the time of the next try), the proxy asked for a sign-in, the connection was not trusted (a proxy that inspects HTTPS), github.com could not be found, GitHub did not answer in time, or GitHub answered with a status such as 502 Bad Gateway. Settings > Updates has the **Details** of the last failed check. **Update** asks GitHub once more, so it never uses an older answer, then opens the update window, which shows each step: downloading, checking, closing PackVice, installing and starting again. PackVice downloads only from GitHub's own hosts, and checks the files against the release's `SHA256SUMS.txt` before it installs them.

A portable `PackVice.exe` updates itself in place too. The check does not run, and nothing installs, while PackVice runs as SYSTEM, in Windows PE, during Windows setup or the Enrollment Status Page, or while a task sequence runs. Turn the check off in Settings > Updates, or for everyone with `DisableUpdateCheck`. **What's new** (Help menu, Settings > Updates) shows the changelog.

To deploy a new version with Intune or Configuration Manager, add the new MSI as an app that supersedes the old one. The MSI closes a running PackVice before it installs, so the new version is in place at once and no restart is needed; unsaved work in that window is lost. The product code of each version is in the [changelog](../CHANGELOG.md).

## Command line

```
PackVice.exe [file or folder]
  --page <id>
  --to <id> <file or folder>
  --compare <a.msi> <b.msi>
  --check <file.msi>
  --theme <name>
  --fold
  --size <width>x<height>
  --shot <file.png> [--scale <percent>] [--select <text>]
  -- <file> ...
```

| Option | What it does |
|---|---|
| `file or folder` | Opens it on its page, like a drop |
| `--page <id>` | Opens a page: `home`, `library`, `analyze`, `installed-apps`, `winget`, `msi-editor`, `msi-compare`, `build-msi`, `script`, `exe-resources`, `psadt`, `sign`, `intune-package`, `sandbox`, `publish` or `settings` |
| `--to <id> <file or folder>` | Opens the file or folder on that page, as the right-click menu does, for example `--to sandbox "C:\Setup\Example Notes.msi"`. When the page cannot take that kind of file, the Activity panel says so and the file opens on its usual page |
| `--compare <a.msi> <b.msi>` | Compare and check, with the two files |
| `--check <file.msi>` | Compare and check, on the Checks tab |
| `--theme <name>` | Light, Dark, Vice, Terminal, Amber or Synthwave, for this run only |
| `--fold` | The sidebar starts folded, for this run only |
| `--size <width>x<height>` | The window size, for example `1400x900` |
| `--shot <file.png>` | Draws the window with made-up data into a picture and exits. Nothing is saved or sent in that run. `--scale` sets the display scale and `--select` picks one state of a page, and `--update <state>` the state of the version chip: `checking`, `uptodate`, `ready`, `noinstall`, `offline`, `waiting`, `untrusted`, `off` or `managed` |

Options also work as `--page=analyze`, and a page ID also works without hyphens (`msicompare`). `--` ends the options, so the file names after it can start with `--`. An option or page ID that PackVice does not know is ignored, and the Activity panel says so. A `--shot` run with an unknown page ID prints it and exits with code 2. A `--shot` run ignores the saved theme, Activity panel and sidebar settings: it uses the Vice theme unless `--theme` is given, with the Activity panel closed and the sidebar open at 1200 pixels or wider. Several windows can run at once.

### Commands for scripts and scheduled tasks

`PackVice.com` (next to `PackVice.exe`) runs commands without a window, waits for them, and gives an exit code. In a command prompt `PackVice <command>` runs it.

| Command | What it does |
|---|---|
| `test --app <name> [--version <v>] [--env sandbox\|hyperv]` | Tests a library version, or `--source <folder> --setup <file>` a package |
| `build msi --project <x.pvproj>` / `build msi --capture <x.pvcap>` / `build msix --capture <x.pvcap> --publisher <CN=...>` | Builds an MSI or MSIX |
| `package --source <folder> --setup <file> --out <folder>` | Makes an `.intunewin` file |
| `publish --app <name> [--version <v>] --mode new\|update\|supersede` | Publishes through the test gate |
| `doc --app <name> [--version <v>] [--format html,md]` | Writes the package documentation |
| `watch run [--app <name>] [--dry-run]`, `watch install-task [--at 03:00]`, `watch remove-task` | Runs the update watch, or schedules it |
| `signin app --tenant <id> --client-id <id> (--cert <thumbprint> \| --secret-stdin)`, `signin status`, `signin clear` | App sign-in for unattended use |

`--json` gives one JSON object `{ok, code, command, message, data}`. Exit codes: 0 done, 1 failed, 2 wrong use, 3 blocked by the test gate, 4 sign-in needed, 5 no test environment, 6 cancelled. Each run writes a log in `%LOCALAPPDATA%\PackVice\Logs` that LogVice reads; it holds option names, never their values.

**App sign-in.** A scheduled task cannot sign in in a browser. Register an app in Entra ID with the application permissions `DeviceManagementApps.ReadWrite.All` and `Group.Read.All`, give it a certificate (recommended) or a secret, and run `signin app` once, or use **Settings > Automation**. The secret is read from the input, never from the command line, and kept protected for your Windows account. Policy `DisableAppSignIn` turns it off.

## Privacy

PackVice reads and writes your files on your own computer and sends nothing to the author unless you turn on usage data. The full list of what it connects to and what it keeps is in [PRIVACY.md](../PRIVACY.md). In short:

- **Updates**: GitHub, to ask for the latest release and to download it when you select Install.
- **Winget and PSADT**: the winget catalog, GitHub, and the vendor's download address, only when you use those pages.
- **Publish to Intune**: Microsoft sign-in and Microsoft Graph, and Azure blob storage for the upload, only after you sign in, and only what you publish.
- **Usage data**: off until you turn it on. Then once a day: the version, the Windows build, which pages and features you used and how often, and the type of a crash, with a random ID. Never paths, file names, app, tenant or group names, or names of computers, users or domains. **What is sent** under Settings > Privacy shows the exact text. Turn it off there at any time.
- **Report a problem** and **Suggest a feature** show the text before anything leaves, and you send it yourself.

## Troubleshooting

**Sign in to Intune fails.** The message names the cause when PackVice knows it. The usual ones:

| Code | What it means and what to do |
|---|---|
| AADSTS65001, AADSTS65002, AADSTS90094 | The tenant has not given the app permission to publish apps. A Global Administrator or Intune Administrator must give admin consent to `DeviceManagementApps.ReadWrite.All` for the app, or you use [your own app registration](#use-your-own-app-registration) |
| AADSTS700016 | The client ID is not in this tenant. Check the **Client ID** in Settings, or clear it to use the default |
| AADSTS50011 | The app registration has no redirect address `http://localhost`. Add it under **Mobile and desktop applications**, or sign in with a code |
| AADSTS7000218 | **Allow public client flows** is off in the app registration, and Device code needs it |
| AADSTS53003 | A Conditional Access policy blocked the sign-in from this device |
| AADSTS50076, AADSTS50079 | Multi-factor authentication is needed. Sign in again and finish it in the browser |

If the browser shows nothing or no answer comes back, a proxy or a security product may block the local address. Choose **Device code** under Settings > Sign in to Intune.

**Publish says 403 or "forbidden".** The permission has no admin consent, or your account has no Intune role that can create apps. The message names which. The Activity panel has the request ID.

**A group does not show up in the search.** **Look up groups** is off, or it was turned on without signing in again. Sign out, turn it on, and sign in. Or paste the group ID.

**The app is in Intune but nothing installs.** Without an assignment, nobody receives the app. And Intune installs only where every requirement rule is true and reports success only when every detection rule is true. Test the rules with **Test in Sandbox**.

**Test in Sandbox says Windows Sandbox is not turned on.** Open **Turn Windows features on or off**, select **Windows Sandbox** and restart. Or run this as administrator: `Enable-WindowsOptionalFeature -Online -FeatureName Containers-DisposableClientVM -All`. Windows Home does not have Windows Sandbox. In a virtual machine, turn on nested virtualization. If it says Sandbox is already running, close the open one.

**An installer fails in the sandbox but works on your PC.** Turn on networking if it downloads files, and look at the exit code and the logs in the report. Try turning off **Run the commands as 32-bit** to see whether the setup depends on it. Many setups behave differently as SYSTEM than as a user, which is the point of the test.

**Installed apps cannot read another PC.** You need to be an administrator on that PC. "Access denied" means your account is not. "The RPC server is unavailable" means the PC is off, or the firewall blocks WMI: allow Windows Management Instrumentation (WMI-In). Remote Registry is the fallback, and it is often stopped. Use **Connect as** to use another account. Apps of users that are not logged on are not in the registry of a remote PC.

**Winget says GitHub's limit is used up.** The catalog fallback uses the GitHub API, which allows 60 requests an hour per network address. Wait until the time the page names, or use the search, which reads the index and does not use the API. If the index cannot be read, the page says the format is not known and offers **Look up by ID**.

**A winget download is refused.** The manifest has no SHA256 for it, or the file did not match the hash and you deleted it, it was not signed, or the policy `BlockWingetHashMismatch` is on. PackVice does not keep a download it cannot check. When the signature is valid and the only difference is that the vendor has a newer build, choose **Keep the file** in the window.

**Build MSI says "This is already an MSI".** An MSI cannot run from inside another MSI. Test it in the sandbox, package it for Intune as it is, or change it with an MST transform.

**The PSADT download is blocked.** A proxy or the policy `DisablePsadtDownload` is stopping it. Use **Script only**, then download the PSAppDeployToolkit 4 template yourself from its releases page and copy its files into the folder, except `Invoke-AppDeployToolkit.ps1` and `Files`.

**An update says it did not change anything.** Check the **Activity** panel and the update folder under `%LOCALAPPDATA%\PackVice\Updates`, which has the installer log of the last try. Download the MSI from the release page and run it yourself.

**SmartScreen blocks PackVice.exe or the MSI.** The files are not code signed. Select **More info** and **Run anyway**, after you check the file against `SHA256SUMS.txt` (see [SECURITY.md](../SECURITY.md#checking-a-download)). Your organization can sign the files with its own certificate, or allow them by hash.

**A page is grey in the sidebar.** The page is not in this build, or failed to start. Opening it says why. A page that is missing from the sidebar altogether was turned off by an administrator policy.

**Start again from the defaults.** Settings > Privacy > **Reset all settings**, or delete `HKEY_CURRENT_USER\Software\PackVice`. Your library, sign-in and downloaded files are separate: they are under `%APPDATA%\PackVice` and `%LOCALAPPDATA%\PackVice`.

Report anything else with **Report a problem** in the Help menu. It shows what goes along before anything leaves.
