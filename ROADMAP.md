# Roadmap

What is planned after PackVice 3.0.0. Everything released so far is in [CHANGELOG.md](CHANGELOG.md).

## In the next release: version and update status on the Start page

The Start page shows which version is installed and whether it is the newest one, in the same place and with the same words in every Vice tool: LogVice, TrackVice, PolicyVice, PxeVice, NotifyVice and PackVice.

- **A version card on the Start page**, in both layouts where PackVice has two: the installed version and its build date, whether it is the MSI or the exe, and the update state in one line: *Checking for updates…*, *Up to date, checked at 08:41*, *3.1.0 is available* with **Install** and **What's new**, *Could not check* with **Retry** when GitHub cannot be reached, or *Update check turned off* (in Settings or by your organization's policy).
- **A check the moment PackVice opens**, not after a delay. The card shows the answer as soon as it comes, and **Check now** on the card checks again. While PackVice is open it still checks every 6 hours.
- **The same rules as today.** Only published releases are offered, never pre-releases. The setting and the policy `DisableUpdateCheck` are respected, and the check stays quiet on the command line, in screenshot and demo runs, as SYSTEM, in Windows PE and during setup. Nothing but the request for the latest release is sent.
- **One shared card.** The card is made once and used in every Vice tool, so it looks and works the same everywhere, and a fix in one reaches the others.

## Next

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
