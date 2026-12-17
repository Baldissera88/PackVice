# Roadmap

What is planned after PackVice 3.0.0. Everything released so far is in [CHANGELOG.md](CHANGELOG.md).

## In the next release: version and updates on the Start page

The same in every Vice tool: LogVice, TrackVice, PolicyVice, PxeVice, NotifyVice and PackVice.

- **The installed version on the Start page.** A small card on the Start page, in both layouts, shows the version that is installed and its build date, for example "Installed: 3.1.0, 16 December 2026".
- **A check when PackVice opens.** PackVice asks GitHub for the latest release as soon as it opens, and the card shows the answer: "Checking for updates…", "Up to date", "3.2.0 is ready" with **Update** and **What's new**, "GitHub could not be reached" with **Check again**, or "The update check is turned off by your organization".
- **The same rules as today.** Only published releases, no pre-releases. The setting and the policy `DisableUpdateCheck` still turn the check off, and the check every 6 hours while PackVice is open stays. Nothing about you or the PC is sent.
- **One shared part.** The card is made once and used in all the Vice tools, so it looks and works the same everywhere.

## Next

### Next release: version on the start page, and a check for updates at every start

The same in every Vice app (TrackVice, LogVice, PolicyVice, PxeVice, NotifyVice, DiagVice, and PackVice and PatchVice when they ship):

- **The start page shows the version.** At the top of the start page (Overview or Home), beside the app's name: the installed version, and the update state in plain words: "Up to date", "Checking for updates…", "PackVice X.Y.Z is out" with **Install**, or "Could not check: no connection" with **Try again**. The same place, words and look in every app.
- **A check at every start.** Each time the app opens it asks GitHub for the latest release in the background, a few seconds after the window is shown, without slowing the start. No skip because an earlier check was recent; while it stays open it checks again every 6 hours, as today.
- **Install looks again on click**, so a release whose files were attached after it was published still installs (as TrackVice 3.0.2 does).
- **Policy and settings stay in charge.** The existing "Check for updates" setting and its ADMX policy turn the check off; then the start page shows the version and "Updates are managed by your organization".
- **One shared piece of code** for the check, the words and the start-page line, so a fix in one app reaches the others.

### 1. MSIX packages

PackVice packages Win32 apps. Many apps now come as MSIX, and winget lists them.

- **Read an MSIX or APPX.** Show the identity, version, capabilities and signature in Analyze.
- **Publish as a line-of-business app.** Upload an MSIX to Intune, with the same update and supersede steps as a Win32 app.
- **Sign it.** Sign MSIX files on the Sign page.

### 2. Repackaging and capture

Some apps have only a setup EXE that cannot be made silent.

- **Capture an install.** Run the setup in Windows Sandbox, compare the machine before and after, and build an MSI from what changed. The Sandbox already records the new uninstall entries.
- **Review before you build.** Show the files, registry values and shortcuts it found, so you can remove what does not belong.

### 3. Configuration Manager applications

PackVice builds the package and the detection rule. The same work is needed for Configuration Manager.

- **Publish to Configuration Manager.** Create an application and a deployment type from a package, with the detection rule and the install and uninstall commands.
- **Export what is in the library.** Write an application that Configuration Manager can import.

### 4. Bulk publish

- **Publish several apps in one go.** Pick apps in the library and publish the newest version of each, with a summary of what worked.
- **Update from winget for many apps.** **Check winget** for the whole library at once, with a list of the apps that have a newer version.

### 5. Dependencies and more Intune settings

- **Dependencies and supersedence chains.** Set dependencies between apps in Publish to Intune, and show the chain of an app that supersedes others.
- **More of the app.** Install time, restart and delivery optimization settings for an assignment, and a scope tag for the app.

### 6. LogVice and TrackVice links

PackVice already opens a log of a Sandbox run in [LogVice](https://github.com/Baldissera88/LogVice).

- **Open at the line.** Open the install log in LogVice at the first error.
- **Follow a published app.** Open an app that PackVice published in [TrackVice](https://github.com/Baldissera88/TrackVice) to follow the install on a device.
- **Open the policy.** Show the policy of an app on a device in [PolicyVice](https://github.com/Baldissera88/PolicyVice).

### 7. Code signing

The exe and the MSI are unsigned, so SmartScreen warns on a download, and AppLocker or WDAC need your own certificate. Signing them would remove the first and make the second easier.

Wishes are welcome: Help > Suggest a feature.
