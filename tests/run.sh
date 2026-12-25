#!/bin/sh
# Builds the engine code (every src file except Ui.*.cs and Program.cs) and the platform UI files that the registry needs, with tests/*.cs and runs the tests under Mono.
set -e
cd "$(dirname "$0")/.."
API=/usr/lib/mono/4.5-api
for f in tests/fixtures/*/make-*.py; do
  [ -f "$f" ] && python3 -I "$f"
done
SRC=$(ls src/*.cs | grep -v -e '/Ui\.' -e '/Program\.cs$' | sort)
# The page registry and what it needs (ToolPage and the controls under it) are tested too. They are only compiled here,
# no window is made.
for u in VersionCard Base Kit Controls Controls2 ThemedScroll Style ListKit Common ShellContract Job Page Registry; do SRC="$SRC src/Ui.$u.cs"; done
mcs -langversion:5 -target:exe -main:PackVice.Tests.Harness -warn:4 -warnaserror+ -noconfig -nostdlib \
  -r:$API/mscorlib.dll -r:$API/System.dll -r:$API/System.Core.dll -r:$API/System.Xml.dll -r:$API/System.Data.dll -r:$API/System.Drawing.dll \
  -r:$API/System.Windows.Forms.dll -r:$API/Accessibility.dll -r:$API/System.Management.dll -r:$API/System.Security.dll \
  -r:$API/System.IO.Compression.dll -r:$API/System.IO.Compression.FileSystem.dll \
  -resource:PackVice.ico,PackVice.ico -resource:CHANGELOG.md,CHANGELOG.md \
  -out:tests/PackViceTests.exe $SRC tests/*.cs
mono tests/PackViceTests.exe "$@"
