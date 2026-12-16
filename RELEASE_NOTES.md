## Checksums

| File | SHA256 |
|---|---|
| `PackVice.msi` | `<sha256>` |
| `PackVice.exe` | `<sha256>` |

Check a download in PowerShell:

```powershell
(Get-FileHash .\PackVice.msi -Algorithm SHA256).Hash -eq '<sha256>'
(Get-FileHash .\PackVice.exe -Algorithm SHA256).Hash -eq '<sha256>'
```

## PackVice 3.0.1

PackVice 3.0.1 fixes two problems found in 3.0.0. See [PackVice 3.0.0](https://github.com/Baldissera88/PackVice/releases/tag/v3.0.0) for everything that is new in 3.0.

### Fixed

- **Wrap EXE in MSI** put the name of the setup file twice in the install command, for example `"[INSTALLDIR]setup.exe" setup.exe /S`. The installer got an argument it did not know, and the MSI failed with error 1722 and exit code 1603. The command now has the setup file once. Rebuild MSIs that you wrapped with 3.0.0.
- **Test in Sandbox** waited for the whole time limit when an install or uninstall step stopped without a result. It now reports the step at once.
- **Test in Sandbox** runs the steps from a local copy inside the sandbox, so the SYSTEM account never needs the shared folders. Each step now writes its own log, `logs\step-install.log` and the others, next to the installer logs.

### Install

- **MSI**: per machine, into `C:\Program Files\PackVice`. Silent: `msiexec /i PackVice.msi /qn`. It replaces 3.0.0, 0.0.2 and the 1.0.0 test build.
- **Portable**: run `PackVice.exe` from anywhere.
- **From PackVice 3.0.0**: select **Install** when PackVice says that 3.0.1 is out, or Help > **Check for updates**.
