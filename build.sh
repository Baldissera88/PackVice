#!/bin/sh
# Builds PackVice.exe with Mono, and PackVice.msi with wixl (msitools) when "msi" is given.
set -e
cd "$(dirname "$0")"
mkdir -p bin
mcs -langversion:5 -sdk:4.5 -target:winexe -platform:anycpu -optimize+ -out:bin/PackVice.exe \
    -win32icon:PackVice.ico \
    -r:System.dll -r:System.Core.dll -r:System.Data.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll \
    -r:System.Xml.dll -r:System.IO.Compression.dll -r:System.IO.Compression.FileSystem.dll src/*.cs
echo "Built bin/PackVice.exe"
if [ "$1" = "msi" ]; then
    wixl -a x64 -o bin/PackVice.msi PackVice.wxs
    echo "Built bin/PackVice.msi"
fi
