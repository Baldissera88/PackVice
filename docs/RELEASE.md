# Releasing PackVice

How a release is made. The author builds and tests on the PC, then publishes a GitHub release with the release notes. Everything else is done by the [Build workflow](../.github/workflows/build.yml) on GitHub. Nothing is signed: the exe and the MSI are unsigned, and the build is attested instead.

## What you need

- Git and the [GitHub CLI](https://cli.github.com/) (`gh auth login` once), or the GitHub web page for the release.
- To check a build before you push: Mono and msitools (with `wixl`) for `build.sh`, `package.sh` and `tests/run.sh`, or Windows with .NET Framework 4.5 or later for `build.ps1`.
- A Windows PC for the manual checks below. The pages are not tested by the test run, only the engines are.
- A test tenant with an Intune role that can create apps, for the Publish to Intune checks. Use a tenant that is not in production.
- Only to send a release to winget: the repository variable `WINGET_SUBMIT` set to `true` (Settings > Secrets and variables > Actions > Variables) and a repository secret `WINGET_TOKEN`, a classic GitHub token with the `public_repo` scope. Without the variable, no winget pull request is made and the manifests are only kept as an artifact.

## Steps

1. **Bump the version.** On a clean `main`:

   ```sh
   ./bump.sh 3.1.0
   ```

   or `.\bump.ps1 3.1.0` on Windows. It writes the version to `PackVice.wxs` with a new product code (the upgrade code stays, so the MSI upgrades the old version) and to `src/AssemblyInfo.cs`. In `README.md` it sets the version badge, the uninstall command and the detection product code. In `CHANGELOG.md` it adds a row to the At a glance table, a dated section with the product code, and the product code in the install table at the end. It refuses a version that is not higher than the current one.

2. **Write the changelog.** Fill in the new section in `CHANGELOG.md` in the same style as the others: one short sentence on the release, then New, Changed and Fixed. Write the highlights in the At a glance row too. This text is what users read, and PackVice shows it under What's new, so keep the markdown simple: headings, bullets, bold, `code`, links and small tables. Update the **What's new** part of `README.md` and the pictures if the look changed.

3. **Check the release.** `./release-check.sh` checks that the version is the same in `src/AssemblyInfo.cs`, `PackVice.wxs` and `README.md`, that the top section of `CHANGELOG.md` is for it, dated and with items, that every picture the documents link is in `docs/images` and shows no Linux path, and that no tracked file has a word that must not be in the repository. With `--no-tests` it skips the build and the tests. The workflow runs it with `--no-tests`.

4. **Build.** `./build.sh` must print `EXE_OK`, or `.\build.ps1` on Windows. `./package.sh` builds the exe and the MSI, gives the MSI its long names, writes `SHA256SUMS.txt` with `./sums.sh` and must print `PACKAGE_OK`.

5. **Test.** `./tests/run.sh` must end with `ALL TESTS PASSED`. Go through the checklist below for anything that changed. Then commit and push:

   ```sh
   git commit -am "PackVice 3.1.0"
   git push
   ```

   The workflow runs on the push, builds and tests, and keeps `PackVice.exe`, `PackVice.msi` and `SHA256SUMS.txt` as an artifact of the run. Check that it is green before you publish.

6. **Sync the winget fork** (only when `WINGET_SUBMIT` is `true`). Before you publish, open [Baldissera88/winget-pkgs](https://github.com/Baldissera88/winget-pkgs) on GitHub and select **Sync fork**. The pull request that `wingetcreate` opens starts from the fork, so an old fork gives a pull request with conflicts or old files.

7. **Publish the GitHub release.** On GitHub, create a release with the tag `v<version>`, for example `v3.1.0`, on the pushed commit, with the title `PackVice 3.1.0`. In the description put the release notes. [`RELEASE_NOTES.md`](../RELEASE_NOTES.md) is the template: copy it, change the version, the product code and the text, and describe what is new, the install and the known limitations. The workflow adds the verified checksums itself and drops a **Checksums** section from the description, so the `<sha256>` placeholders of the template never reach the published notes. If a placeholder is left anywhere else, the workflow stops. Do not attach files by hand. Do not mark a normal release as a pre-release: PackVice asks GitHub for the latest release, which leaves pre-releases out, and the winget pull request is skipped for them.

   When the release is published, the workflow:

   1. Builds `PackVice.exe` and `PackVice.msi` with `package.sh`, and runs the tests.
   2. Reads the version and product code from the MSI. It stops when the tag and the version in `PackVice.wxs` differ.
   3. Writes `SHA256SUMS.txt` for the exe and the MSI with `sums.sh`.
   4. Signs a build provenance attestation for both files, so `gh attestation verify` can show that GitHub built them from this repository.
   5. Uploads `PackVice.exe`, `PackVice.msi` and `SHA256SUMS.txt` to the release.
   6. Rewrites the release description: a **Verify this download** block first, with the checksums, the commands `Get-FileHash` and `gh attestation verify`, and the commit; then **What's new** with your notes; then a **Deployment** table with the product code and the install and uninstall commands. Keep those headings as they are.
   7. Writes the winget manifests with `winget/manifests.sh` and keeps them as the `winget-<version>` artifact.
   8. Only when the repository variable `WINGET_SUBMIT` is `true`, and for a release that is not a pre-release, a second job submits the manifests to [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs) with `wingetcreate`, which opens the pull request from the fork. It needs the `WINGET_TOKEN` secret. Without it, the job says so and stops. When the variable is not set, the job is skipped and the release is on GitHub only.

8. **Check the published release.** Open the release page and read the description. Download the files and compare them:

   ```powershell
   Get-FileHash .\PackVice.msi -Algorithm SHA256     # compare with SHA256SUMS.txt
   gh attestation verify .\PackVice.msi -R Baldissera88/PackVice
   ```

   If a winget pull request was made, look at it and answer the questions of its checks. If the workflow failed, fix the cause, push, and run the workflow again from the **Actions** page. A release that has no `SHA256SUMS.txt` is offered to users only as a download, not as an update they can install from PackVice.

## Screenshots

The pictures in `README.md`, `CHANGELOG.md` and `docs/GUIDE.md` come from the app itself, with made-up data (ExampleSoftware, ExampleNotes). Take them again when the look of PackVice changes. On Windows, from the folder with `PackVice.exe`:

```sh
PackVice.exe --page home --theme vice --size 1400x900 --shot docs/images/home.png
```

The pictures are `home`, `publish`, `winget`, `library`, `sandbox`, `installed-apps`, `msi-compare`, `msi-editor`, `build-msi` and `settings`. Each picture has the name of its page, so `--page <name>` goes with `--shot docs/images/<name>.png`. Use `--scale 150` for a high-DPI picture, and `--select <text>` for a page with more than one state. A run with `--shot` shows made-up data, saves nothing to the registry, and makes no update check and no sign-in. Look at each picture before you commit it, make sure no real name, tenant, user or computer is in it, and remove pictures that no page links to.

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
- [ ] The policies in `policy/` load in the Group Policy editor, and each one works: `DisableUpdateCheck`, `DisableUsageData`, `DisableGraphSignIn`, `GraphClientId`, `GraphTenant`, `DisableWinget`, `DisablePsadtDownload`, `LibraryFolder` and `DisableSandboxNetworking`.
- [ ] The MSI: a clean install, an upgrade over the previous release with PackVice open, and an uninstall. After the install, `HKLM\SOFTWARE\PackVice` has `InstallDir`, so Settings > Updates offers Install and not a download. Double-click a `.pvproj` and a `.pvapp` file.
- [ ] The update from the previous release, once published: Settings > Updates > Check now, then Install, with the MSI install and with a copy in a folder. PackVice opens again in the new version.
- [ ] Anything that failed is in the changelog or fixed before the release.
