# Makes the SQLite fixtures for SqliteReaderTests and IndexCatalogTests with the winget V2 index layout
# (tables as in winget-cli src/AppInstallerRepositoryCore/Microsoft/Schema/2_0), plus a stress table.
import os
import sqlite3

here = os.path.dirname(os.path.abspath(__file__))
out = os.path.join(here, "out")
os.makedirs(out, exist_ok=True)

INTS = [0, 1, -1, 2, 127, 128, -128, -129, 255, 256, 32767, 32768, -32768, -32769, 65535, 8388607, 8388608, -8388608,
        -8388609, 2147483647, 2147483648, -2147483648, -2147483649, 140737488355327, 140737488355328,
        -140737488355328, -140737488355329, 9223372036854775807, -9223372036854775808]

PACKAGES = [
    ("ExampleSoftware.ExampleNotes", "Example Notes", "examplenotes", "4.10.0", ["notes", "sample"]),
    ("ExampleSoftware.SampleSync", "Sample Sync", "samplesync", "2.2.0", ["sync", "sample"]),
    ("ExamplesLtd.DemoViewer", "Demo Viewer", None, "1.0.3", ["viewer"]),
    ("OtherVendor.Unrelated", "Unrelated Tool", "unrelated", "9.0", []),
]


def make(name, page_size, stress_rows, map_rows, encoding="UTF-8"):
    path = os.path.join(out, name)
    if os.path.exists(path):
        os.remove(path)
    db = sqlite3.connect(path)
    db.execute("PRAGMA page_size=%d" % page_size)
    if encoding != "UTF-8":
        db.execute("PRAGMA encoding='%s'" % encoding)
    db.execute("CREATE TABLE [metadata]([name] TEXT PRIMARY KEY NOT NULL, [value] TEXT NOT NULL) WITHOUT ROWID")
    db.execute("INSERT INTO metadata VALUES ('majorVersion', '2')")
    db.execute("INSERT INTO metadata VALUES ('minorVersion', '0')")
    db.execute("CREATE TABLE [packages](rowid INTEGER PRIMARY KEY, [id] TEXT NOT NULL, [name] TEXT NOT NULL, "
               "[moniker] TEXT, [latest_version] TEXT NOT NULL, [arp_min_version] TEXT, [arp_max_version] TEXT, [hash] BLOB)")
    db.execute("CREATE UNIQUE INDEX packages_index ON packages(id)")
    db.execute("CREATE TABLE [tags2](rowid INTEGER PRIMARY KEY, [tag] TEXT NOT NULL)")
    db.execute("CREATE UNIQUE INDEX tags2_pkindex ON tags2(tag)")
    db.execute("CREATE TABLE [tags2_map]([tag] INT64 NOT NULL, [package] INT64 NOT NULL, PRIMARY KEY([tag], [package])) WITHOUT ROWID")
    tag_ids = {}
    for i, (pid, pname, moniker, latest, tags) in enumerate(PACKAGES):
        db.execute("INSERT INTO packages VALUES (?,?,?,?,?,?,?,?)", (i + 1, pid, pname, moniker, latest, None, None, bytes([i] * 32)))
        for t in tags:
            if t not in tag_ids:
                tag_ids[t] = len(tag_ids) + 1
                db.execute("INSERT INTO tags2 VALUES (?,?)", (tag_ids[t], t))
            db.execute("INSERT INTO tags2_map VALUES (?,?)", (tag_ids[t], i + 1))

    # A table that makes the reader walk interior pages and overflow chains.
    db.execute("CREATE TABLE [stress](rowid INTEGER PRIMARY KEY, [n] INTEGER, [f] REAL, [s] TEXT, [b] BLOB, [z] TEXT)")
    for i in range(1, stress_rows + 1):
        if i % 97 == 0:
            text = ("long text %d " % i) * (700 + i % 50)        # overflow chain
        elif i % 13 == 0:
            text = None
        else:
            text = "row %d åæø €" % i
        blob = bytes((i + k) % 256 for k in range(i % 300)) if i % 7 else None
        n = INTS[i % len(INTS)] if i % 11 else None
        f = (i / 8.0) if i % 5 else None
        db.execute("INSERT INTO stress VALUES (?,?,?,?,?,?)", (i, n, f, text, blob, "" if i % 3 == 0 else None))
    # A WITHOUT ROWID table with enough rows for interior index pages, and a few big keys.
    db.execute("CREATE TABLE [pairs]([a] INT64 NOT NULL, [b] TEXT NOT NULL, PRIMARY KEY([a], [b])) WITHOUT ROWID")
    for i in range(map_rows):
        db.execute("INSERT INTO pairs VALUES (?,?)", (i * 3, "v%05d" % i))
    db.execute("INSERT INTO pairs VALUES (-5, ?)", ("big " * 2500,))
    db.commit()
    db.close()


make("index.db", 4096, 1500, 4000)
make("index-1k.db", 1024, 900, 3000)
make("index-512.db", 512, 300, 1500)
make("index-utf16.db", 4096, 5, 5, "UTF-16le")
v1 = os.path.join(out, "index-v1.db")
if os.path.exists(v1):
    os.remove(v1)
db = sqlite3.connect(v1)
db.execute("CREATE TABLE [metadata]([name] TEXT PRIMARY KEY NOT NULL, [value] TEXT NOT NULL) WITHOUT ROWID")
db.execute("INSERT INTO metadata VALUES ('majorVersion', '1')")
db.execute("INSERT INTO metadata VALUES ('minorVersion', '7')")
db.execute("CREATE TABLE [ids](rowid INTEGER PRIMARY KEY, [id] TEXT NOT NULL)")
db.commit()
db.close()
with open(os.path.join(out, "notsqlite.db"), "wb") as f:
    f.write(b"This is not a database. " * 100)
