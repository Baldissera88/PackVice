#!/bin/sh
# Builds PackVice.exe with Mono. "./build.sh msi" also builds PackVice.msi with wixl (msitools).
set -e
cd "$(dirname "$0")"
API=/usr/lib/mono/4.5-api
mcs -langversion:5 -target:winexe -platform:anycpu -optimize+ -warn:4 -warnaserror+ -noconfig -nostdlib \
  -r:$API/mscorlib.dll -r:$API/System.dll -r:$API/System.Core.dll -r:$API/System.Xml.dll -r:$API/System.Data.dll -r:$API/System.Drawing.dll \
  -r:$API/System.Windows.Forms.dll -r:$API/Accessibility.dll -r:$API/System.Management.dll -r:$API/System.Security.dll \
  -r:$API/System.IO.Compression.dll -r:$API/System.IO.Compression.FileSystem.dll \
  -win32icon:PackVice.ico -resource:PackVice.ico,PackVice.ico -resource:CHANGELOG.md,CHANGELOG.md \
  -out:PackVice.exe src/*.cs
if [ "$1" = "msi" ]; then
    wixl -D Wixl=1 -a x64 -o PackVice.msi PackVice.wxs
    echo "Built PackVice.msi"
fi
echo EXE_OK
