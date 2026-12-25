#!/bin/sh
# Writes SHA256SUMS.txt next to PackVice.msi and PackVice.exe, as sha256sum writes it: "<hash>  <file>" lines.
# It lists the files of a release. PackVice checks an update against it.
# PackVice.com is not one of them: it ships inside the MSI only. It must still have been built.
set -e
cd "$(dirname "$0")"
for f in PackVice.msi PackVice.exe PackVice.com; do
  [ -f "$f" ] || { echo "$f was not found." >&2; exit 1; }
done
sha256sum PackVice.msi PackVice.exe > SHA256SUMS.txt.tmp
mv SHA256SUMS.txt.tmp SHA256SUMS.txt
cat SHA256SUMS.txt
