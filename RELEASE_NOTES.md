## Checksums

| File | SHA256 |
|---|---|
| `PackVice.msi` | `97864da45de2d062825de6c3ecc51d406a8f0af101cf56b74daac69702492857` |
| `PackVice.exe` | `c39fbf59b299c10be72d465f0553cba076546b3becfabc014a37cc687f1c479d` |

Check a download in PowerShell:

```powershell
(Get-FileHash .\PackVice.msi -Algorithm SHA256).Hash -eq '97864da45de2d062825de6c3ecc51d406a8f0af101cf56b74daac69702492857'
(Get-FileHash .\PackVice.exe -Algorithm SHA256).Hash -eq 'c39fbf59b299c10be72d465f0553cba076546b3becfabc014a37cc687f1c479d'
```

## PackVice 0.0.2

The first public preview of PackVice, a packaging tool for Windows admins. It analyzes installers, edits MSI files, creates MST transforms, builds MSI packages, turns scripts into EXE and MSI files, edits EXE version info and icons, creates `.intunewin` packages and signs files. All in one portable EXE, using only what ships with Windows.

This is an early version. Test it on a test machine or VM first, and please report anything that does not work in [Issues](https://github.com/Baldissera88/PackVice/issues).

| | |
|---|---|
| Product code | `{BD186A9A-6FF3-45B9-8012-CDE80918EB50}` |
| Upgrade code | `{7C1E5B52-3D0A-4F0E-9A63-5B8E0D2A6F41}` |
| Files | `PackVice.msi`, `PackVice.exe`, `SHA256SUMS.txt` |
| Needs | Windows 10 or 11, or Windows Server 2016 or later, with .NET Framework 4.5 or later (built in) |

### What it does

- **Analyze**: finds the installer type of an EXE (Inno Setup, NSIS, InstallShield, WiX Burn, Advanced Installer, Squirrel, self-extracting archives) and shows silent install, uninstall and extract commands. For an MSI it shows the product, upgrade and package codes, install scope, public properties and Intune detection details.
- **MSI editor**: edit tables like in Orca. Filter, add and delete rows, import and export tables and binary data, edit summary information. Save to the MSI, or save your changes as an **MST transform** and leave the MSI untouched.
- **Build MSI**: build a per-machine MSI from a folder or files, with Start menu and desktop shortcuts, an icon and upgrade handling. Wrap a setup EXE or a script in an MSI with install and uninstall commands that run as SYSTEM. Save projects as `.pvproj` to keep the upgrade code between versions.
- **Script to EXE / MSI**: turn a `.ps1`, `.cmd`, `.bat`, `.vbs`, `.js`, `.wsf` or `.py` script into an EXE with your version info and icon, with or without a console window, or into an MSI.
- **EXE version and icon**: replace the version information and main icon of an EXE or DLL.
- **Intune package**: create `.intunewin` files in the same format as Microsoft's Win32 Content Prep Tool, and extract existing ones. Shows the install, uninstall and detection settings for the Intune app.
- **Sign**: sign EXE, DLL, MSI, MST and script files with a certificate from your store or a `.pfx` file, with a timestamp, and check existing signatures.

Drop a file or folder anywhere in the window and PackVice opens it on the right page.

### Install

- **MSI**: per machine, into `C:\Program Files\PackVice`, with a Start menu shortcut. Silent: `msiexec /i PackVice.msi /qn`
- **Portable**: run `PackVice.exe` from anywhere. Nothing to install.

If you tried the earlier test build numbered **1.0.0**, uninstall it first. Windows Installer sees 0.0.2 as an older version and will not install over it.

### Known limitations

- `PackVice.exe` and `PackVice.msi` are not signed yet. SmartScreen warns on downloaded copies, and AppLocker or WDAC need them signed with your own certificate.
- Script EXEs store the script as is. It is extracted to a temporary folder when it runs, so it is not hidden or protected.
- Changing the version or icon of a setup EXE with appended data can break that setup. PackVice warns about it. Work on a copy.
- An MST carries table changes only, not summary information changes.
