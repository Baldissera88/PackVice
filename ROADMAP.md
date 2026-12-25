# Roadmap

What is planned after PackVice 4.0.0. Everything released so far is in [CHANGELOG.md](CHANGELOG.md).

## Released in 4.0.0

- **Capture an install** (repackager) and **MSIX packages**, **Hyper-V** next to Windows Sandbox, **Test before publish**, **Blueprints**, **Package documentation**, the **Update watch** and **commands for scripts** (`PackVice.com`). See CHANGELOG.md.

## Released in 3.2.0

- **Right-click in File Explorer** and the **version chip** of the other Vice tools. See CHANGELOG.md.

## Released in 3.1.0

- **Version and updates on the Start page**, the same in every Vice tool: the installed version, how it is installed and its build date, the answer of the update check with Update, What's new and Check now, and a check every time PackVice opens. See CHANGELOG.md.

## Next

### 1. More MSIX

- **Publish as a line-of-business app.** Upload an MSIX to Intune, with the same update and supersede steps as a Win32 app.
- **Fix-ups and bundles.** Package Support Framework fix-ups, modification packages and `.msixbundle`.

### 2. More from a capture

- **Per-user parts, COM and drivers.** Put files and settings from the user profile, COM registration and drivers in the package, instead of only listing them.

### 3. Configuration Manager applications

PackVice builds the package and the detection rule. The same work is needed for Configuration Manager.

- **Publish to Configuration Manager.** Create an application and a deployment type from a package, with the detection rule and the install and uninstall commands.
- **Export what is in the library.** Write an application that Configuration Manager can import.

### 4. Bulk publish

- **Publish several apps in one go.** Pick apps in the library and publish the newest version of each, with a summary of what worked.
- **More rings in the update watch.** More than a pilot and everyone, with a notice in Teams or by mail.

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
