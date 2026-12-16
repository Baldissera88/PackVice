namespace PackVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.IO.Compression;
    using System.Threading;

    // A catalog that answers from a table, for the parts that IndexCatalog hands on.
    public sealed class StubWingetCatalog : IWingetCatalog
    {
        public List<string> Asked = new List<string>();
        public bool Fail;

        public List<WingetPackage> Search(string term, CancellationToken cancel) { return new List<WingetPackage>(); }

        public WingetPackage Find(string id, CancellationToken cancel)
        {
            Asked.Add(id);
            if (Fail) throw new WingetException("GitHub could not be reached.");
            WingetPackage p = new WingetPackage();
            p.Id = id;
            p.Versions.Add("4.10.0");
            p.Versions.Add("4.2.0");
            p.LatestVersion = "4.10.0";
            return p;
        }

        public WingetManifest GetManifest(string id, string version, CancellationToken cancel)
        {
            Asked.Add(id + "|" + version);
            return null;
        }
    }

    public static class IndexCatalogTests
    {
        static byte[] Msix(string dbFile, string entryName)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                using (ZipArchive z = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    ZipArchiveEntry e = z.CreateEntry("AppxManifest.xml");
                    using (StreamWriter w = new StreamWriter(e.Open())) w.Write("<Package/>");
                    if (dbFile != null)
                    {
                        ZipArchiveEntry d = z.CreateEntry(entryName);
                        byte[] data = File.ReadAllBytes(dbFile);
                        using (Stream s = d.Open()) s.Write(data, 0, data.Length);
                    }
                }
                return ms.ToArray();
            }
        }

        static string NewTemp()
        {
            string d = Path.Combine(Path.GetTempPath(), "pvidx-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(d);
            return d;
        }

        public static void Run()
        {
            string temp = NewTemp();
            try
            {
                Loading(Path.Combine(temp, "a"));
                Searching(Path.Combine(temp, "b"));
                Problems(Path.Combine(temp, "c"));
                SystemCopy(temp);
                Find(Path.Combine(temp, "e"));
            }
            finally
            {
                try { Directory.Delete(temp, true); } catch (Exception) { }
            }
        }

        static FakeWingetHttp Http(string db, string entry)
        {
            FakeWingetHttp http = new FakeWingetHttp();
            http.Files[IndexCatalog.Url] = Msix(db, entry);
            return http;
        }

        static IndexCatalog Make(FakeWingetHttp http, string folder, IWingetCatalog manifests)
        {
            IndexCatalog c = new IndexCatalog(http, manifests, folder, 24);
            c.SystemIndexCandidates = delegate () { return new List<string>(); };
            return c;
        }

        static void Loading(string folder)
        {
            FakeWingetHttp http = Http(SqliteReaderTests.Dir + "index.db", "Public/index.db");
            IndexCatalog c = Make(http, folder, null);
            T.Check(!c.Loaded, "not loaded before Load");
            T.Check(c.Load(false, null, CancellationToken.None), "first load downloads");
            T.Equal("downloaded", c.Source, "source after a download");
            T.Equal(4, c.Count, "package count");
            T.Equal(1, http.Downloads.Count, "one download");
            T.Equal(IndexCatalog.Url, http.Downloads[0], "download address");
            T.Check(File.Exists(c.CachedFile), "index is cached");
            T.Check(!File.Exists(Path.Combine(folder, "source2.msix.part")) && !File.Exists(Path.Combine(folder, "index.db.part")), "no temporary files are left");
            T.Check(c.AgeHours < 1, "a new index is young");
            T.Check(c.Problem == null, "no problem");

            IndexCatalog again = Make(http, folder, null);
            T.Check(again.Load(false, null, CancellationToken.None), "second load");
            T.Equal("cache", again.Source, "a young cache is used");
            T.Equal(1, http.Downloads.Count, "no second download");

            File.SetLastWriteTimeUtc(c.CachedFile, DateTime.UtcNow.AddHours(-48));
            IndexCatalog old = Make(http, folder, null);
            T.Check(old.Load(false, null, CancellationToken.None), "load of an old cache");
            T.Equal("downloaded", old.Source, "an old cache is refreshed");
            T.Equal(2, http.Downloads.Count, "second download");

            IndexCatalog forced = Make(http, folder, null);
            forced.Load(true, null, CancellationToken.None);
            T.Equal(3, http.Downloads.Count, "refresh downloads even when young");

            // the download fails: the old copy is used
            File.SetLastWriteTimeUtc(c.CachedFile, DateTime.UtcNow.AddHours(-48));
            FakeWingetHttp offline = new FakeWingetHttp();
            IndexCatalog stale = Make(offline, folder, null);
            T.Check(stale.Load(false, null, CancellationToken.None), "an old copy is used when the download fails");
            T.Equal("cache (old)", stale.Source, "source of an old copy");
            T.Check(stale.Problem != null && stale.Problem.Contains("could not be downloaded"), "the failed download is reported: " + stale.Problem);
            T.Check(stale.AgeHours > 40, "age of the old copy");
        }

        static void Searching(string folder)
        {
            IndexCatalog c = Make(Http(SqliteReaderTests.Dir + "index.db", "Public/index.db"), folder, null);
            T.Equal(0, c.Search("notes", CancellationToken.None).Count, "search before load finds nothing");
            c.Load(false, null, CancellationToken.None);
            List<WingetPackage> r = c.Search("notes", CancellationToken.None);
            T.Equal(1, r.Count, "search by name part");
            T.Equal("ExampleSoftware.ExampleNotes", r[0].Id, "search result id");
            T.Equal("Example Notes", r[0].Name, "search result name");
            T.Equal("ExampleSoftware", r[0].Publisher, "publisher from the id");
            T.Equal("4.10.0", r[0].LatestVersion, "latest version from the index");
            T.Equal("examplenotes", r[0].Moniker, "moniker");

            r = c.Search("SAMPLE", CancellationToken.None);
            T.Equal(2, r.Count, "search by tag and name");
            T.Equal("ExampleSoftware.SampleSync", r[0].Id, "a name that starts with the word comes first");
            T.Equal("ExampleSoftware.ExampleNotes", r[1].Id, "a tag match comes after");
            T.Equal(2, r[1].Tags.Count, "tags are read from the map table");

            r = c.Search("examplenotes", CancellationToken.None);
            T.Equal("ExampleSoftware.ExampleNotes", r[0].Id, "search by moniker");
            r = c.Search("viewer demo", CancellationToken.None);
            T.Equal(1, r.Count, "every word must match");
            T.Equal("ExamplesLtd.DemoViewer", r[0].Id, "words in any order");
            r = c.Search("ExampleSoftware.ExampleNotes", CancellationToken.None);
            T.Equal(1, r.Count, "search by full id");
            T.Equal(1, c.Search("sync", CancellationToken.None).Count, "search by tag");
            T.Equal(0, c.Search("nothing like it", CancellationToken.None).Count, "no match");
            T.Equal(0, c.Search("   ", CancellationToken.None).Count, "empty search");
            T.Equal(0, c.Search(null, CancellationToken.None).Count, "null search");
        }

        static void Problems(string folder)
        {
            // an index of another format
            IndexCatalog c = Make(Http(SqliteReaderTests.Dir + "index-v1.db", "Public/index.db"), folder + "1", null);
            T.Check(!c.Load(false, null, CancellationToken.None), "a V1 index is not read");
            T.Check(c.Problem.Contains("format PackVice does not know (version 1.7)") && c.Problem.Contains("Look up by ID"), "format problem text: " + c.Problem);
            T.Check(!c.Loaded, "not loaded");
            T.Check(!File.Exists(c.CachedFile), "a bad index is not kept");

            // not a database
            c = Make(Http(SqliteReaderTests.Dir + "notsqlite.db", "Public/index.db"), folder + "2", null);
            T.Check(!c.Load(false, null, CancellationToken.None), "garbage is not read");
            T.Check(c.Problem.Contains("cannot be read"), "garbage problem text: " + c.Problem);

            // no index in the package
            c = Make(Http(null, null), folder + "3", null);
            T.Check(!c.Load(false, null, CancellationToken.None), "a package without an index");
            T.Check(c.Problem.Contains("no index"), "missing index text: " + c.Problem);

            // the entry with a backslash path is found too
            c = Make(Http(SqliteReaderTests.Dir + "index.db", "Public\\index.db"), folder + "4", null);
            T.Check(c.Load(false, null, CancellationToken.None), "a backslash entry name");

            // no network
            c = Make(new FakeWingetHttp(), folder + "5", null);
            T.Check(!c.Load(false, null, CancellationToken.None), "no network and no copy");
            T.Check(c.Problem.Contains("could not be downloaded"), "offline text: " + c.Problem);

            // a bad download does not replace a good cache
            FakeWingetHttp good = Http(SqliteReaderTests.Dir + "index.db", "Public/index.db");
            string f = folder + "6";
            Make(good, f, null).Load(false, null, CancellationToken.None);
            FakeWingetHttp bad = Http(SqliteReaderTests.Dir + "notsqlite.db", "Public/index.db");
            File.SetLastWriteTimeUtc(Path.Combine(f, "index.db"), DateTime.UtcNow.AddHours(-30));
            IndexCatalog keep = Make(bad, f, null);
            T.Check(keep.Load(false, null, CancellationToken.None), "the old good copy is used after a bad download");
            T.Equal("cache (old)", keep.Source, "source after a bad download");
            T.Equal(4, keep.Count, "the old copy is intact");
        }

        static void SystemCopy(string temp)
        {
            string sys = Path.Combine(temp, "sys-index.db");
            File.Copy(SqliteReaderTests.Dir + "index.db", sys, true);
            FakeWingetHttp http = new FakeWingetHttp();
            IndexCatalog c = Make(http, Path.Combine(temp, "d"), null);
            c.SystemIndexCandidates = delegate () { return new List<string>(new string[] { Path.Combine(temp, "missing.db"), sys }); };
            T.Check(c.Load(false, null, CancellationToken.None), "the copy of this PC is used");
            T.Equal("Windows copy", c.Source, "source of the copy of this PC");
            T.Equal(0, http.Downloads.Count, "no download needed");
            T.Equal(4, c.Count, "count from the copy of this PC");

            // an old copy of this PC: download first, and the copy is the last resort
            File.SetLastWriteTimeUtc(sys, DateTime.UtcNow.AddHours(-100));
            IndexCatalog old = Make(http, Path.Combine(temp, "d2"), null);
            old.SystemIndexCandidates = c.SystemIndexCandidates;
            T.Check(old.Load(false, null, CancellationToken.None), "an old copy of this PC when nothing else works");
            T.Equal("Windows copy", old.Source, "last resort");
            T.Check(old.Problem != null, "the failed download is noted");
        }

        static void Find(string folder)
        {
            StubWingetCatalog stub = new StubWingetCatalog();
            IndexCatalog c = Make(Http(SqliteReaderTests.Dir + "index.db", "Public/index.db"), folder, stub);
            c.Load(false, null, CancellationToken.None);
            WingetPackage p = c.Find("examplesoftware.examplenotes", CancellationToken.None);
            T.Equal("ExampleSoftware.ExampleNotes", stub.Asked[0], "the id of the index is handed on with its capitals");
            T.Equal("4.10.0,4.2.0", string.Join(",", p.Versions.ToArray()), "versions come from the manifest catalog");
            T.Equal("examplenotes", p.Moniker, "moniker is added from the index");

            stub.Fail = true;
            p = c.Find("ExampleSoftware.SampleSync", CancellationToken.None);
            T.Equal("2.2.0", p.LatestVersion, "when GitHub fails the index still gives the latest version");
            T.Equal(1, p.Versions.Count, "one version from the index");

            bool threw = false;
            try { c.Find("Not.InIndex", CancellationToken.None); } catch (WingetException) { threw = true; }
            T.Check(threw, "an id that is not in the index and cannot be asked throws");

            stub.Fail = false;
            p = c.Find("Not.InIndex", CancellationToken.None);
            T.Equal("Not.InIndex", p.Id, "an id that is not in the index is still asked from the manifest catalog");
            c.GetManifest("ExampleSoftware.ExampleNotes", "4.2.0", CancellationToken.None);
            T.Equal("ExampleSoftware.ExampleNotes|4.2.0", stub.Asked[stub.Asked.Count - 1], "manifests are handed on");
        }
    }
}
