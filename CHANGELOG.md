# Changelog

All versions of PackVice, newest first.

| Version | Highlights |
|---|---|
| **0.0.2** (latest) | First public preview: Analyze, MSI editor with MST transforms, Build MSI, Script to EXE / MSI, EXE version and icon, Intune package, Sign |

## PackVice 0.0.2

The first public preview.

- **Analyze**: installer type, silent install, uninstall and extract commands for EXE installers. Product, upgrade and package codes, install scope, public properties and detection details for MSI files.
- **MSI editor**: edit tables, filter, add and delete rows, import and export tables and binary data, edit summary information. Save to the MSI or as an MST transform. Apply existing transforms.
- **Build MSI**: per-machine MSI from a folder or files, with shortcuts, an icon, upgrade handling and optional install and uninstall commands. Projects saved as `.pvproj`.
- **Script to EXE / MSI**: `.ps1`, `.cmd`, `.bat`, `.vbs`, `.js`, `.wsf` and `.py` scripts as an EXE with version info and icon, or as an MSI.
- **EXE version and icon**: replace version information and the main icon.
- **Intune package**: create and extract `.intunewin` files.
- **Sign**: sign files with a certificate from the store or a `.pfx` file, and check signatures.
- Installer with a Start menu shortcut, an icon for `.pvproj` files, and Open with for `.msi`, `.mst` and `.intunewin` files.

The earlier test build was numbered 1.0.0. Uninstall it before you install 0.0.2.
