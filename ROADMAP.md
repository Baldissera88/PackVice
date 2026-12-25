# Roadmap

What is planned after PackVice 3.2.0. Everything released so far is in [CHANGELOG.md](CHANGELOG.md).

## Released in 3.2.0

- **Right-click in File Explorer** and the **version chip** of the other Vice tools. See CHANGELOG.md.

## Released in 3.1.0

- **Version and updates on the Start page**, the same in every Vice tool: the installed version, how it is installed and its build date, the answer of the update check with Update, What's new and Check now, and a check every time PackVice opens. See CHANGELOG.md.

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
