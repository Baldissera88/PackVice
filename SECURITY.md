# Security

## Supported versions

Security fixes go into a new release of the newest version. Older versions do not get fixes of their own.

| Version | Fixes |
|---|---|
| 3.0.x (the newest release) | Yes |
| 0.0.2 and earlier | No: update to the newest release |

PackVice updates itself from Home, Settings > Updates or the status bar. To update many devices, publish the new MSI as an app that supersedes the old one, see the [changelog](CHANGELOG.md) for the product codes.

## Reporting a vulnerability

Please do not open a public issue, discussion or pull request for a vulnerability.

- Report it privately on GitHub: [Report a vulnerability](https://github.com/Baldissera88/PackVice/security/advisories/new) (the repository's Security tab, private vulnerability reporting).
- Or send an e-mail to the address in [LICENSE](LICENSE): dbal.itx@gmail.com.

Say what is affected, the version, and how to reproduce it. Leave out real tenant names, tokens, customer names and computer names; made-up ones are enough. When it is fixed, the release notes say so.

## What PackVice does on your PC

PackVice runs as the user who starts it. It does not install a service, a scheduled task or a driver, and it does not start with Windows. The MSI installs one program, a Start menu shortcut and the file associations.

- It reads the files you open, and writes the files you ask it to build or save.
- It runs other programs only when you ask for it: the C# compiler that ships with Windows to build a script EXE, `makecab.exe` to build an MSI or `.intunewin`, Windows PowerShell for **Test detection on this PC**, signing with your certificate, and Windows Sandbox. It runs the setup of an app you are packaging only inside Windows Sandbox, never on your PC.
- It connects only to the places listed in [PRIVACY.md](PRIVACY.md), over HTTPS.

## The trust model

- **Your PC and your account are trusted.** The Intune sign-in is kept encrypted with DPAPI for your Windows account when Stay signed in is on. Whoever runs code as you on this PC can use it, so keep the PC as you would keep an administrator's PC, and turn off Stay signed in on a shared PC. **Sign out of Intune** deletes it.
- **Tokens go only to Microsoft.** The sign-in token goes only to `graph.microsoft.com`, over HTTPS, and PackVice does not follow a redirect from Graph to another host. The browser is sent only to the Microsoft sign-in page. The browser sign-in uses the authorization code flow with PKCE and a state value, and receives the answer on `http://localhost` on a free port.
- **The upload carries no token.** The package content goes to the Azure blob storage address that Intune gives for that one file, with its own short-lived access link. PackVice sends no `Authorization` header there, and refuses an upload address that is not HTTPS on `blob.core.windows.net`.
- **The scope is small.** PackVice asks for the delegated permission `DeviceManagementApps.ReadWrite.All`, and `GroupMember.Read.All` only when you turn on Look up groups. It can do only what your account can do in Intune. Publishing creates apps and, if you ask, assignments. A failed publish offers to delete the app it made. PackVice never deletes any other app.
- **Downloads are checked.** An update is checked against the `SHA256SUMS.txt` of its release before it is installed, and PackVice downloads only from GitHub's own hosts. A winget installer must have a SHA256 in its manifest and must match it, or the file is deleted. The PSADT template is checked against the hash GitHub publishes for it, and is unpacked with checks against paths that leave the target folder. Requests without a hash are limited to a short list of hosts (GitHub and the winget catalog), and a redirect is checked like the first address.
- **Windows Sandbox is the place for untrusted installers.** The package folder is mapped into the sandbox read-only, and only the results folder is writable. PackVice reads the results as data: the report text, the exit codes and the logs, which it shows and never runs. Networking in the sandbox is on by default, because some installers need it, and `DisableSandboxNetworking` turns it off.
- **Test detection on this PC runs a script here.** When you select **Test detection on this PC**, PackVice writes the detection rules as a PowerShell script to your temp folder and runs it with Windows PowerShell, for at most a minute, and deletes it. The script only reads: files, the registry and, if you add a script rule, what that script does. Only add a script rule you wrote or read.
- **What you package is yours.** A script EXE carries its script as it is. It is not hidden or protected. PackVice does not add anything to a package that you did not choose, and does not collect what you package.
- **The library is as safe as its folder.** The library is plain files. Whoever can write to the library folder can change an app's commands, which Publish to Intune and Test in Sandbox then use. Put a shared library on a share with the permissions you want.
- **PSADT and winget are third parties.** PackVice reads the winget catalog and downloads the PSAppDeployToolkit template, and shows what it found. Check an app and its silent switches before you deploy them. PSADT stays a separate project under the LGPL-3.0 license.
- **Code you read.** The source code is public, so you can see what PackVice does.

What remains open, by design: the files of a release are not code signed, so SmartScreen warns and AppLocker or WDAC need your own certificate or a hash rule; `SHA256SUMS.txt` comes from the same release as the files, so it shows that a download is complete and unchanged on the way, not who made the release (the build attestation below covers that); someone who controls the GitHub release can hold back a newer release; and a tenant that gives the Microsoft Graph Command Line Tools app consent gives it to everyone who signs in with it, so an administrator who wants a narrower setup uses their own app registration.

## Checking a download

Each release has `SHA256SUMS.txt`, with one `<hash>  <file>` line for `PackVice.msi` and `PackVice.exe`. Download it from the [release page](https://github.com/Baldissera88/PackVice/releases/latest) with the file, then compare.

In PowerShell:

```powershell
$want = (Select-String -Path .\SHA256SUMS.txt -Pattern '  PackVice\.msi$').Line.Split(' ')[0]
$have = (Get-FileHash -Path .\PackVice.msi -Algorithm SHA256).Hash
if ($have -eq $want) { 'OK' } else { 'The hash does not match. Do not run this file.' }
```

On Linux or macOS, in the folder with the downloads:

```sh
sha256sum --check --ignore-missing SHA256SUMS.txt
```

Every release is built by [GitHub Actions](https://github.com/Baldissera88/PackVice/actions/workflows/build.yml) from the source in this repository, and the build is attested. Check that a file was built there from this repository:

```powershell
gh attestation verify .\PackVice.msi -R Baldissera88/PackVice
```

The hashes are also in the release notes. When a release is code signed, the file properties and the UAC prompt also show the publisher.
