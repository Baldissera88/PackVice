#!/bin/sh
# wixl writes 8.3 names only. This adds the long names to the Directory, File and Shortcut tables,
# and adds what wixl leaves out of PackVice.wxs: closing a running PackVice before an upgrade, and deleting the
# right-click keys of an earlier version (RemoveRegistryKey).
set -e
msi="$1"
[ -f "$msi" ] || { echo "Usage: $0 <PackVice.msi>" >&2; exit 2; }
msi="$(cd "$(dirname "$msi")" && pwd)/$(basename "$msi")"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
cd "$work"
for t in Directory File Shortcut CustomAction InstallExecuteSequence Property; do msiinfo export "$msi" $t > $t.idt; done
python3 - <<'PY'
def patch(name, fn):
    lines = open(name + '.idt', newline='').read().split('\r\n')
    out = lines[:3] + [fn(l.split('\t')) for l in lines[3:] if l] + ['']
    open(name + '.idt', 'w', newline='').write('\r\n'.join(out))
def d(c):
    if c[0] == 'INSTALLDIR': c[2] = 'PACKVICE|PackVice'
    return '\t'.join(c)
def f(c):
    if c[0] == 'PackViceExe': c[2] = 'PACKVICE.EXE|PackVice.exe'
    if c[0] == 'PackViceCom': c[2] = 'PACKVICE.COM|PackVice.com'
    if c[0] == 'ProjectIcon': c[2] = 'PACKVIC1.ICO|PackViceProject.ico'
    return '\t'.join(c)
def s(c):
    if c[0] == 'StartMenuShortcut':
        c[2] = 'PACKVICE|PackVice'
        c[4] = '[#PackViceExe]'
    return '\t'.join(c)
patch('Directory', d); patch('File', f); patch('Shortcut', s)

# wixl leaves out the ClosePackVice action from PackVice.wxs and ignores MajorUpgrade Schedule.
# Add the action (34 exe in a directory + 64 ignore exit code + 1024 deferred + 2048 no impersonation),
# and run it right after InstallInitialize, before the files are installed. The old version is removed after
# InstallFinalize: Windows Installer allows no action between InstallInitialize and RemoveExistingProducts (error 2613).
# taskkill.exe is named by its full path in the 64-bit system folder, in quotes, so no search order decides what runs
# as SYSTEM. A row wixl wrote itself is replaced, so the command is always this one.
close = ['ClosePackVice', '3170', 'SystemFolder', '"[System64Folder]taskkill.exe" /F /IM PackVice.exe /IM PackVice.com', '']
found = []
def a(c):
    if c[0] != 'ClosePackVice': return '\t'.join(c)
    found.append(1)
    return '\t'.join(close)
patch('CustomAction', a)
if not found:
    with open('CustomAction.idt', 'a', newline='') as fh:
        fh.write('\t'.join(close) + '\r\n')
# Not in a repair (REINSTALL): a repair is the one run a standard user can start, and nothing as SYSTEM should open
# a console window then.
seq = {'ClosePackVice': '1501', 'RemoveExistingProducts': '6700'}
# Nor when PackVice's own update runs the MSI (QUIETCLOSE=1): its helper has closed PackVice already, and the
# update shows no window but the helper's.
cond = {'ClosePackVice': 'NOT REINSTALL AND NOT QUIETCLOSE'}
placed = []
def q(c):
    if c[0] in seq: c[2] = seq[c[0]]
    if c[0] in cond: c[1] = cond[c[0]]
    placed.append(c[0])
    return '\t'.join(c)
patch('InstallExecuteSequence', q)
if 'ClosePackVice' not in placed:
    with open('InstallExecuteSequence.idt', 'a', newline='') as fh:
        fh.write('\t'.join(['ClosePackVice', cond['ClosePackVice'], seq['ClosePackVice']]) + '\r\n')
# QUIETCLOSE may be passed on the command line to the elevated part of the install.
def sec(c):
    if c[0] == 'SecureCustomProperties' and 'QUIETCLOSE' not in c[1].split(';'): c[1] = c[1] + ';QUIETCLOSE'
    return '\t'.join(c)
patch('Property', sec)

# wixl cannot read RemoveRegistryKey, so the RemoveRegistry table is written here: Name "-" deletes the key with all
# under it when the component is installed. RemoveRegistryValues runs before WriteRegistryValues.
rows = ['RemoveRegistry\tRoot\tKey\tName\tComponent_', 's72\ti2\tl255\tL255\ts72', 'RemoveRegistry\tRemoveRegistry']
for ext in ('msi', 'mst', 'exe'):
    rows.append('\t'.join(['OldVerb_' + ext, '2', 'SOFTWARE\\Classes\\SystemFileAssociations\\.' + ext + '\\shell\\PackVice', '-', 'ShellMenu']))
with open('RemoveRegistry.idt', 'w', newline='') as fh:
    fh.write('\r\n'.join(rows) + '\r\n')
PY
msibuild "$msi" -i Directory.idt File.idt Shortcut.idt CustomAction.idt InstallExecuteSequence.idt Property.idt RemoveRegistry.idt
# Stop when the MSI does not hold the command and the condition: a release must never go out with another one.
msiinfo export "$msi" CustomAction | grep -qF '"[System64Folder]taskkill.exe" /F /IM PackVice.exe /IM PackVice.com' || { echo "ClosePackVice is not in $msi." >&2; exit 1; }
msiinfo export "$msi" InstallExecuteSequence | grep -q '^ClosePackVice.NOT REINSTALL AND NOT QUIETCLOSE.1501' || { echo "ClosePackVice has no condition in $msi." >&2; exit 1; }
# The action runs in SystemFolder, so that folder must be in the Directory table: without it Windows Installer stops the
# install with 1603 (error 2732) as soon as the action comes up.
msiinfo export "$msi" Directory | grep -q '^SystemFolder	' || { echo "SystemFolder is not in the Directory table of $msi." >&2; exit 1; }
msiinfo export "$msi" File | grep -qF 'PACKVICE.COM|PackVice.com' || { echo "PackVice.com is not in $msi." >&2; exit 1; }
# The old flat verbs must be deleted on an upgrade, or they stay beside the new submenu.
for ext in msi mst exe; do
    msiinfo export "$msi" RemoveRegistry | grep -qF "	2	SOFTWARE\\Classes\\SystemFileAssociations\\.$ext\\shell\\PackVice	-	ShellMenu" || { echo "The old .$ext right-click key is not removed by $msi." >&2; exit 1; }
done
msiinfo export "$msi" InstallExecuteSequence | grep -q '^RemoveRegistryValues	' || { echo "RemoveRegistryValues is not in the sequence of $msi." >&2; exit 1; }
