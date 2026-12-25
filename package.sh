#!/bin/sh
# Builds PackVice.exe, PackVice.com and PackVice.msi and writes SHA256SUMS.txt. PackVice.com is inside the MSI.
set -e
cd "$(dirname "$0")"
./build.sh
wixl -D Wixl=1 -a x64 -o PackVice.msi PackVice.wxs
./patch_msi.sh "$PWD/PackVice.msi"
./sums.sh >/dev/null
echo PACKAGE_OK
