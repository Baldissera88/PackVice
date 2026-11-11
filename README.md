# PackVice

A packaging tool for Windows admins. It analyzes installers, edits MSI files, creates MST transforms, builds MSI packages, turns scripts into EXE and MSI files, edits EXE version info and icons, creates `.intunewin` packages and signs files.

PackVice is one portable `PackVice.exe`. It needs .NET Framework 4.5 or later, which every supported Windows version includes. It uses only what ships with Windows: the Windows Installer API, `makecab.exe`, the .NET C# compiler and Windows PowerShell.

> **Preview**: PackVice 0.0.2 is an early version. Test it on a test machine or VM before you use it on real packages, and report problems in [Issues](../../issues).

## Download

Get `PackVice.msi` or the portable `PackVice.exe` from [Releases](../../releases/latest). Check the download against the SHA256 checksums in the release notes.

- **MSI**: per machine, into `C:\Program Files\PackVice`, with a Start menu shortcut. Silent: `msiexec /i PackVice.msi /qn`
- **Portable**: run `PackVice.exe` from anywhere.

## Pages

| Page | What it does |
|---|---|
| Analyze | Reads an EXE or MSI. Shows the installer type (Inno Setup, NSIS, InstallShield, WiX Burn, Advanced Installer, Squirrel, self-extracting archives), silent install and uninstall commands, MSI product and upgrade codes, install scope, public properties and detection details. |
| MSI editor | Opens an MSI like Orca. Edit cells, add and delete rows, filter, import and export tables as `.idt`, import and export binary data, edit summary information. Save to the MSI, or save your changes as an MST and leave the MSI untouched. Apply an existing MST to keep working on it. |
| Build MSI | Builds a per-machine MSI from a folder or files. Sets product details, shortcuts, an icon, and optional install and uninstall commands that run as SYSTEM. Use it to wrap a setup EXE or a script in an MSI. Older versions are removed on upgrade and downgrades are blocked. |
| Script to EXE / MSI | Wraps a `.ps1`, `.cmd`, `.bat`, `.vbs`, `.js`, `.wsf` or `.py` script in an EXE with your version info and icon, or sends it to Build MSI. |
| EXE version and icon | Replaces the version information and main icon of an EXE or DLL. |
| Intune package | Creates `.intunewin` files in the format of the Microsoft Win32 Content Prep Tool, and extracts existing ones. Shows install, uninstall and detection details for the Intune app. |
| Sign | Signs EXE, DLL, MSI, MST and script files with a certificate from your store or a `.pfx` file, with a timestamp. Checks existing signatures. |

Drop a file or folder anywhere in the window and PackVice opens it on the right page.

## Things to know

- **MST transforms** hold table changes only. Summary information changes are not carried by an MST.
- **Upgrade code**: keep the same one for every version of a product you build. Save the project (`.pvproj`) to keep it, and raise the version before you build an update.
- **Wrapping an EXE in an MSI**: add the vendor's silent uninstall command, or removing the MSI leaves the app installed. An MSI cannot run another MSI during its own installation, so use an MST for those.
- **Script EXEs** store the script as is. It is extracted to a temporary folder at run time, so it is not hidden or protected. `.py` scripts need Python on the target device.
- **Editing a signed file** removes its signature. Sign it again afterwards.
- **Setup EXEs with appended data** (most installers): Windows may drop that data when it rewrites resources. PackVice warns about this. Test the result or work on a copy.
- Built EXE and MSI files are unsigned until you sign them. SmartScreen warns on unsigned downloads, and AppLocker or WDAC need a signature you trust.

## Settings

Settings are stored per user in `HKEY_CURRENT_USER\Software\PackVice`. Delete that key to reset them. Temporary working files go in `%TEMP%\PackVice` and are removed after use.

## Build from source

PackVice is plain C# 5 and Windows Forms, with no NuGet packages.

**On Windows**, with the compiler that ships with .NET Framework:

```powershell
.\build.ps1          # bin\PackVice.exe
.\build.ps1 -Msi     # also bin\PackVice.msi, needs WiX Toolset 3
```

**On Linux or macOS**, with Mono and msitools:

```sh
./build.sh           # bin/PackVice.exe
./build.sh msi       # also bin/PackVice.msi
```

| Path | Contents |
|---|---|
| `src/Native.cs` | Windows Installer and resource API declarations |
| `src/MsiDb.cs` | MSI database: tables, rows, transforms, summary information |
| `src/MsiBuilder.cs` | MSI builder |
| `src/Analyzer.cs` | PE reader and installer detection |
| `src/IntuneWin.cs` | `.intunewin` create and extract |
| `src/ScriptCompiler.cs` | Script to EXE |
| `src/ExeResources.cs` | Version information and icon resources |
| `src/Signer.cs` | Signing and signature checks |
| `src/Ui.*.cs` | The window and its pages |
| `tests/Tests.cs` | Test harness that runs the engines on Linux through msitools |
| `PackVice.wxs` | WiX source for the installer |

## Changelog

See [CHANGELOG.md](CHANGELOG.md) for every version.

## License

PackVice is released under the [MIT license](LICENSE).

## Author

Developed by **Daniel L. Baldissera**.
