#!/bin/sh
# Checks a release before it is built, signed or published, and stops at the first problem:
#   1. one version in src/AssemblyInfo.cs, PackVice.wxs (Version and DefaultVersion) and the version badge of README.md;
#   2. a top section in CHANGELOG.md for that version, with its date and at least one item;
#   3. every picture that README.md, CHANGELOG.md and docs/GUIDE.md link in docs/images exists, and none has a Linux path
#      (/tmp/, /root/, /home/) in its bytes, or in its text when tesseract is installed (PV_NO_OCR=1 skips it);
#   4. no tracked file with a word from the list of words that must not be in the repository (see below).
# Then it builds and runs the tests, unless --no-tests is given.
# Usage: ./release-check.sh [--no-tests]
set -e
cd "$(dirname "$0")"

fail() {
  echo "release-check: $*" >&2
  exit 1
}

# 1. Versions.
asm=$(sed -n 's/.*AssemblyInformationalVersion("\([^"]*\)").*/\1/p' src/AssemblyInfo.cs | head -n 1)
[ -n "$asm" ] || fail "no AssemblyInformationalVersion in src/AssemblyInfo.cs."
wxs=$(sed -n 's/^ *Version="\([^"]*\)".*/\1/p' PackVice.wxs | head -n 1)
[ "$wxs" = "$asm" ] || fail "PackVice.wxs has $wxs, src/AssemblyInfo.cs has $asm. Run ./bump.sh."
file=$(sed -n 's/.*DefaultVersion="\([^"]*\)".*/\1/p' PackVice.wxs | head -n 1)
[ "$file" = "$asm.0" ] || fail "the File in PackVice.wxs has DefaultVersion $file, not $asm.0."
other=$(sed -n 's/.*DefaultVersion="\([^"]*\)".*/\1/p' PackVice.wxs | grep -v -x -F "$asm.0" || true)
[ -z "$other" ] || fail "a File in PackVice.wxs has DefaultVersion $other, not $asm.0."
badge=$(sed -n 's/.*alt="Version \([^"]*\)".*/\1/p' README.md | head -n 1)
[ "$badge" = "$asm" ] || fail "the version badge in README.md says $badge, the version is $asm."
code=$(sed -n 's/.*<Product Id="\([^"]*\)".*/\1/p' PackVice.wxs | head -n 1)
grep -q "msiexec /x {$code} /qn" README.md || fail "README.md does not have the uninstall command for the product code {$code}."
echo "Version $asm in AssemblyInfo, PackVice.wxs and README.md."

# 2. The changelog.
top=$(sed -n 's/^## PackVice \(.*\)$/\1/p' CHANGELOG.md | head -n 1)
[ -n "$top" ] || fail "CHANGELOG.md has no '## PackVice <version>' section."
[ "$top" = "$asm" ] || fail "the top section of CHANGELOG.md is $top, the version is $asm."
awk '
  /^## / { n++; if (n == 2) exit; next }
  n == 1 && /^[0-9]+ [A-Z][a-z]+ [0-9]{4}\.$/ { dated = 1 }
  n == 1 && /^- / { items++ }
  END { exit (dated && items > 0) ? 0 : 1 }
' CHANGELOG.md || fail "the section PackVice $top in CHANGELOG.md has no date line or no items. Write it first."
echo "CHANGELOG.md starts with PackVice $top, dated, with items."

# 3. The pictures.
missing=""
for ref in $( (sed -n 's/.*(\(docs\/images\/[^)]*\.png\)).*/\1/p' README.md CHANGELOG.md; sed -n 's/.*(\(images\/[^)]*\.png\)).*/docs\/\1/p' docs/GUIDE.md) | sort -u); do
  [ -f "$ref" ] || missing="$missing $ref"
done
[ -z "$missing" ] || fail "these pictures are linked but not in the repository:$missing See Screenshots in docs/RELEASE.md."
bad=""
# A picture that is one flat color is a failed screenshot (it shows as a dark box on GitHub).
if command -v python3 >/dev/null 2>&1 && python3 -c "import PIL" 2>/dev/null; then
  flat=$(python3 - docs/images/*.png <<'PY'
import sys
from PIL import Image, ImageStat
for f in sys.argv[1:]:
    if ImageStat.Stat(Image.open(f).convert("L")).stddev[0] < 3: print(f)
PY
)
  [ -z "$flat" ] || fail "these pictures are one flat color, so the screenshot failed: $flat Take them again, see Screenshots in docs/RELEASE.md."
fi
for f in docs/images/*.png; do
  [ -f "$f" ] || continue
  if grep -a -q -e '/tmp/' -e '/root/' -e '/home/' "$f"; then bad="$bad $f"; fi
done
[ -z "$bad" ] || fail "Linux paths in the bytes of:$bad"
if [ "${PV_NO_OCR:-0}" != 1 ] && command -v tesseract >/dev/null 2>&1 && command -v convert >/dev/null 2>&1 && ls docs/images/*.png >/dev/null 2>&1; then
  work=$(mktemp -d)
  trap 'rm -rf "$work"' EXIT
  # Small text reads well only enlarged; one picture per process, four at a time.
  ls docs/images/*.png | xargs -P 4 -I {} sh -c 'b=$(basename "{}" .png)
    convert "{}" -resize 300% -colorspace Gray "$1/$b.png" 2>"$1/$b.err" || { echo "release-check: convert could not read {}: $(head -c 400 "$1/$b.err")" >&2; exit 1; }
    tesseract "$1/$b.png" "$1/$b" >/dev/null 2>"$1/$b.err" || { echo "release-check: tesseract could not read {}: $(head -c 400 "$1/$b.err")" >&2; exit 1; }' _ "$work" \
    || fail "the pictures in docs/images could not all be read (see above). Fix them, or set PV_NO_OCR=1 to skip reading their text."
  hits=$(grep -l -e '/tmp/' -e '/root/' -e '/home/' "$work"/*.txt 2>/dev/null | sed 's#.*/##; s#\.txt$#.png#' | tr '\n' ' ')
  [ -z "$hits" ] || fail "the text of these pictures in docs/images shows a Linux path: $hits Retake them, see Screenshots in docs/RELEASE.md."
  echo "All linked pictures exist, and none shows a Linux path (read with tesseract)."
else
  echo "All linked pictures exist, and none has a Linux path in its bytes. Their text was not read (PV_NO_OCR=1, or no tesseract)."
fi

# 4. Words that must not be in any tracked file. The list is kept encoded, so this file does not hold them either:
# names of writing tools and their makers, matched in any case, and one short upper-case word as a whole word.
words=$(printf '%s' 'Y2xhdWRlfGFudGhyb3BpYw==' | base64 -d)
short=$(printf '%s' 'QUk=' | base64 -d)
allow=$(printf '%s' 'Y2xhdWRlXC5haQ==' | base64 -d)
found=$( (git grep -n -I -i -E "$words" -- . ':!release-check.sh' || true; git grep -n -I -w -e "$short" -- . ':!release-check.sh' || true) \
  | grep -v -i -E "^[^:]*(NOTICE|THIRD)[^:]*:[0-9]+:.*$allow" || true)
[ -z "$found" ] || fail "tracked files have words that must not be in the repository:
$found"
echo "No tracked file has a word from the list."

if [ "$1" != "--no-tests" ]; then
  ./build.sh
  # PackVice.com is not a release file of its own (it ships inside the MSI), but it must build and run.
  [ -f PackVice.com ] || fail "PackVice.com was not built."
  mono PackVice.com --version | grep -qF "PackVice $asm" || fail "PackVice.com --version does not say $asm."
  ./tests/run.sh
fi
echo "release-check: all checks passed for PackVice $asm."
