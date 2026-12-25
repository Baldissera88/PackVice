# Releasing PackVice

How a release is made, on the author's Windows PC. `release.ps1` does the build, signing, hashes, tag and GitHub release in one run. Nothing here signs or publishes anything by itself: the certificate stays on that PC, and `-Publish` is always given by hand. The [Build workflow](../.github/workflows/build.yml) only builds and tests on every push and pull request; it makes no release.

## What you need

- Windows with .NET Framework 4.5 or later. `build.ps1` uses the C# compiler that ships with it.
- Git and the [GitHub CLI](https://cli.github.com/) (`gh auth login` once).
- For the MSI: [WiX Toolset 3](https://github.com/wixtoolset/wix3/releases) (3.14), or Linux/WSL with Mono and msitools for `package.sh`. See step 6.
- For signing: `signtool.exe` from the Windows SDK, and a code signing certificate or an Azure Trusted Signing account. See step 5. Signing is optional.
- To check a build before you push: Mono and msitools (with `wixl`) for `build.sh`, `package.sh` and `tests/run.sh`.
- A Windows PC for the manual checks below. The pages are not tested by the test run, only the engines are.
- A test tenant with an Intune role that can create apps, for the Publish to Intune checks. Use a tenant that is not in production.
- For winget: `wingetcreate` (`winget install wingetcreate`), and Linux/WSL with msitools for `winget/manifests.sh`. See step 9.

## Steps

1. **Bump the version.** On a clean `main`:

   ```powershell
   .\bump.ps1 3.1.0
   ```

   or `./bump.sh 3.1.0` on Linux. It writes the version to `PackVice.wxs` with a new product code (the upgrade code stays, so the MSI upgrades the old version) and to `src/AssemblyInfo.cs`. In `README.md` it sets the version badge, the uninstall command and the detection product code. In `CHANGELOG.md` it adds a row to the At a glance table, a dated section with the product code, and the product code in the install table at the end. It refuses a version that is not higher than the current one.

2. **Write the changelog.** Fill in the new section in `CHANGELOG.md` in the same style as the others: one short sentence on the release, then New, Changed and Fixed. Write the highlights in the At a glance row too. This text is what users read, and PackVice shows it under What's new. It is also the release notes on GitHub, so keep the markdown simple: headings, bullets, bold, `code`, links with a full web address and small tables. `release.ps1` stops while the section has no items. Update the **What's new** part of `README.md` and the pictures if the look changed.

3. **Check the release.** `./release-check.sh` checks that the version is the same in `src/AssemblyInfo.cs`, `PackVice.wxs` and `README.md`, that the top section of `CHANGELOG.md` is for it, dated and with items, that every picture the documents link is in `docs/images` and shows no Linux path, and that no tracked file has a word that must not be in the repository. With `--no-tests` it skips the build and the tests. The workflow runs it with `--no-tests`.

4. **Build and test.** `./build.sh` must print `EXE_OK`, or `.\build.ps1` on Windows. `./package.sh` builds the exe and the MSI, gives the MSI its long names, writes `SHA256SUMS.txt` with `./sums.sh` and must print `PACKAGE_OK`. `./tests/run.sh` must end with `ALL TESTS PASSED`. Go through the checklist below for anything that changed. Then commit and push:

   ```powershell
   git commit -am "PackVice 3.1.0"
   git push
   ```

   The workflow runs on the push, builds and tests, and keeps `PackVice.exe`, `PackVice.msi` and `SHA256SUMS.txt` as an artifact of the run. Check that it is green before you release. Do not make the tag yourself: `release.ps1` does.

5. **Build and sign.** On Windows, in a clean checkout of the pushed commit, look first at what would happen. `-WhatIf` runs every check and changes nothing:

   ```powershell
   .\release.ps1 -WhatIf
   ```

   It stops when the tree has changes, when `PackVice.wxs`, `src/AssemblyInfo.cs`, the top of `CHANGELOG.md` and the version badge of `README.md` give different versions, or when the tag `v<version>` already exists on origin. Then run it without `-WhatIf` to build and hash only, or with `-Publish` to release (step 8). Add one of these to sign:

   | Signing | Parameters |
   |---|---|
   | Certificate in the store, or on a token | `-Thumbprint <thumbprint>` |
   | Certificate in a .pfx file | `-PfxPath <file> -PfxPassword (Read-Host -AsSecureString)` |
   | Azure Trusted Signing | `-TrustedSigningMetadata <metadata.json>` |
   | No signing | nothing |

   With a .pfx file, `signtool.exe` gets the password on its command line, where every process on the PC can read it while it signs. Prefer a certificate in the store or on a token, or Trusted Signing, and never keep a .pfx, a key or a `metadata.json` in the repository folder.

   It signs `PackVice.exe` first and builds the MSI around the signed exe, then signs the MSI. Every signature uses SHA-256 and an RFC 3161 time stamp (`-TimestampUrl`, by default `http://timestamp.acs.microsoft.com` for Trusted Signing and `http://timestamp.digicert.com` for a certificate; use the server of your CA). After signing, it checks each file with `signtool verify /pa` and `Get-AuthenticodeSignature`, and stops when a signature is not valid or has no time stamp.

   For Trusted Signing, install the client tools (`winget install -e --id Microsoft.Azure.ArtifactSigningClientTools`), sign in with `az login`, and write a `metadata.json`:

   ```json
   {
     "Endpoint": "https://weu.codesigning.azure.net",
     "CodeSigningAccountName": "<account>",
     "CertificateProfileName": "<certificate profile>"
   }
   ```

   The endpoint must be the region of the account. A wrong region gives 403 Forbidden. If the tools are not found, give the path of the x64 `Azure.CodeSigning.Dlib.dll` with `-TrustedSigningDlib`. Unsigned files work the same, but SmartScreen warns on them.

6. **The MSI.** `PackVice.wxs` is plain WiX 3 source, so there are two ways:

   - **WiX Toolset 3 on Windows.** `release.ps1` runs `candle.exe -arch x64` and `light.exe` itself, after signing the exe. `.\build.ps1 -Msi` does the same without signing.
   - **Linux or WSL with `package.sh`.** Build it from the same commit, then give it to `release.ps1`:

     ```sh
     ./package.sh
     ```

     ```powershell
     .\release.ps1 -MsiPath \\wsl$\Ubuntu\home\<you>\PackVice\PackVice.msi -Publish
     ```

     `release.ps1` checks that its version and product code match `PackVice.wxs`. The exe inside this MSI is the one Mono built, and it is not signed here; only the MSI itself is signed.

   Check the MSI on a test device: install, upgrade over the previous version with PackVice running, uninstall.

7. **Hashes and notes.** `release.ps1` writes `out\release\<version>\SHA256SUMS.txt` and `out\release\<version>\release-notes.md`: the top section of `CHANGELOG.md`, a table of the files with their SHA-256, and the install and uninstall commands. Read the notes before you publish.

   `SHA256SUMS.txt` has one `<hash>  <file>` line, as `sha256sum` writes it, for `PackVice.msi` and `PackVice.exe`. PackVice installs an update from Help > Check for updates only when the downloaded file has the hash this file gives. A release without it is only offered as a download.

8. **The GitHub release.** Run `release.ps1` with `-Publish` (and `-Prerelease` for a pre-release, with the same signing parameters as in step 5):

   ```powershell
   .\release.ps1 -Publish
   ```

   It builds and signs again, so the hashes in the notes are those of the uploaded files. It makes the tag `v<version>` on the pushed commit, pushes it, and creates the release "PackVice <version>" with `PackVice.exe`, `PackVice.msi` and `SHA256SUMS.txt`, and the notes of step 7. Check that all three files are attached. Then download the files from the release and compare them with `Get-FileHash` and `SHA256SUMS.txt`. Do not mark a normal release as a pre-release: PackVice asks GitHub for the latest release, which leaves pre-releases out.

   If `gh` fails after the tag was pushed, the script says so. Delete the tag (`git push origin :refs/tags/v<version>` and `git tag -d v<version>`) and run it again.

9. **winget.** After the release is published, with the `PackVice.msi` of the release, on Linux or WSL:

   ```sh
   winget/manifests.sh 3.1.0 PackVice.msi out/release/3.1.0/release-notes.md out/winget
   ```

   It writes the version, installer and en-US locale manifests for `DanielBaldissera.PackVice`, with the MSI's SHA-256 and the product code. Check them on a test device, then on Windows open [Baldissera88/winget-pkgs](https://github.com/Baldissera88/winget-pkgs), select **Sync fork**, and submit:

   ```powershell
   wingetcreate submit --no-open .\out\winget\manifests\d\DanielBaldissera\PackVice\3.1.0
   ```

   Do not submit pre-releases.

## Screenshots

The pictures in `README.md`, `CHANGELOG.md` and `docs/GUIDE.md` come from the app itself, with made-up data (ExampleSoftware, ExampleNotes). Take them again when the look of PackVice changes. On Windows, from the folder with `PackVice.exe`:

```sh
PackVice.exe --page home --theme vice --size 1400x900 --shot docs/images/home.png
```

The pictures are `home`, `publish`, `winget`, `library`, `sandbox`, `installed-apps`, `msi-compare`, `msi-editor`, `build-msi`, `settings`, `capture` and `watch`. Each picture has the name of its page, so `--page <name>` goes with `--shot docs/images/<name>.png`. Use `--scale 150` for a high-DPI picture, and `--select <text>` for a page with more than one state. A run with `--shot` shows made-up data, saves nothing to the registry, and makes no update check and no sign-in. Look at each picture before you commit it, make sure no real name, tenant, user or computer is in it, and remove pictures that no page links to.

## Before a release: checklist

The full test steps for a Windows PC are in [TESTING.md](TESTING.md). This list is the short form.

Try these on a Windows PC for the parts the release changes, and at least:

- [ ] **Build MSI**: build an MSI from a folder, install it, build a higher version from the saved project, and check that it upgrades and that a lower version is refused.
- [ ] **Analyze, MSI editor, Compare and check**: open an EXE and an MSI, save a transform, compare two MSI files, and run the checks on one.
- [ ] **Script to EXE / MSI**, **EXE version and icon** and **Sign**: build and sign one of each, and check the signature.
- [ ] **Intune package**: create an `.intunewin` and extract it again.
- [ ] **Test in Sandbox** on a PC with Windows Sandbox: an MSI and an EXE install that pass, one that fails, and the report with the logs. On a PC without Windows Sandbox, the banner says what is missing.
- [ ] **Publish to Intune** in a test tenant: sign in with the browser and with Device code, publish a new app, an update and a supersede, assign it to a test group, cancel one upload, and delete the app that was made. Try it with the default app and with an own app registration.
- [ ] **Winget**: search, download an installer with a hash, and the refusal of a download without one.
- [ ] **PSADT package**: download the toolkit and make a package. Run it on a test PC. Try Script only.
- [ ] **Installed apps** on this PC and on another PC, as an administrator and as a standard user.
- [ ] **Library**: save an app, make a new version, check winget, export and import a `.pvapp`, and use a folder on a share.
- [ ] Usage data: the question on a fresh profile, **What is sent**, turning it off, and the policy `DisableUsageData`.
- [ ] The policies in `policy/` load in the Group Policy editor, and each one works: `DisableUpdateCheck`, `DisableUsageData`, `DisableGraphSignIn`, `GraphClientId`, `GraphTenant`, `DisableWinget`, `DisablePsadtDownload`, `LibraryFolder`, `DisableSandboxNetworking` and `BlockWingetHashMismatch`.
- [ ] The MSI: a clean install, an upgrade over the previous release with PackVice open, and an uninstall. After the install, `HKLM\SOFTWARE\PackVice` has `InstallDir`, so Settings > Updates offers Install and not a download. Double-click a `.pvproj` and a `.pvapp` file.
- [ ] The update from the previous release, once published: Settings > Updates > Check now, then Install, with the MSI install and with a copy in a folder. PackVice opens again in the new version.
- [ ] Anything that failed is in the changelog or fixed before the release.
