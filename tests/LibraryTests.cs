namespace PackVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.IO.Compression;
    using System.Text;

    public static class LibraryTests
    {
        public static AppPackage Sample(string version)
        {
            AppPackage p = new AppPackage();
            p.Name = "Example Notes";
            p.Publisher = "Example Software";
            p.Version = version;
            p.Description = "Note taking app.";
            p.Notes = "Needs the licence file in the source folder.";
            p.SetupFile = "ExampleNotes-" + version + ".msi";
            p.InstallCommand = "msiexec /i \"" + p.SetupFile + "\" /qn /norestart";
            p.UninstallCommand = "msiexec /x {6F1C2B3A-1111-4222-8333-444455556666} /qn /norestart";
            p.ProductCode = "{6F1C2B3A-1111-4222-8333-444455556666}";
            p.IsMsi = true;
            p.Detection.Add(AppRule.MsiCode(p.ProductCode));
            p.WingetId = "ExampleSoftware.ExampleNotes";
            p.Context = InstallContext.User;
            p.MaxRunMinutes = 30;
            p.Architectures = "x64";
            AppRule req = new AppRule();
            req.Kind = RuleKind.Script;
            req.ScriptText = "Write-Output 'ok'";
            req.Output = ScriptOutput.String;
            req.Op = CompareOp.Equal;
            req.Value = "ok";
            p.Requirements.Add(req);
            AppAssignment a = new AppAssignment();
            a.Intent = AssignmentIntent.Required;
            a.GroupId = "11111111-2222-3333-4444-555555555555";
            a.GroupName = "PV Pilot Devices";
            p.Assignments.Add(a);
            p.ReturnCodes.Add(new ReturnCode(5000, ReturnCodeKind.Retry));
            return p;
        }

        static string NewTemp()
        {
            string d = Path.Combine(Path.GetTempPath(), "pvlib-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(d);
            return d;
        }

        // The build path of an imported app.json can only point inside the app folder.
        static void Paths(string root)
        {
            LibraryStore store = new LibraryStore(root);
            LibraryApp app = store.FromPackage(Sample("1.0.0"));
            string folder = store.FolderOf(app);
            LibraryVersion v = app.Versions[0];
            string other = Path.Combine(Path.GetTempPath(), "outside-" + Guid.NewGuid().ToString("N").Substring(0, 6), "x.intunewin");

            v.IntuneWin = "builds\\1.0.0\\ExampleNotes.intunewin";
            string p = LibraryStore.PackageFor(app, v, folder).IntuneWinPath;
            T.Check(p != null && p.StartsWith(Path.GetFullPath(folder), StringComparison.Ordinal) && p.EndsWith("ExampleNotes.intunewin", StringComparison.Ordinal), "a relative build path stays in the app folder");

            v.IntuneWin = other;
            T.Check(LibraryStore.PackageFor(app, v, folder).IntuneWinPath == null, "an absolute build path elsewhere is ignored");
            v.IntuneWin = "\\\\server\\share\\x.intunewin";
            T.Check(LibraryStore.PackageFor(app, v, folder).IntuneWinPath == null, "a UNC build path is ignored");
            v.IntuneWin = "..\\..\\x.intunewin";
            T.Check(LibraryStore.PackageFor(app, v, folder).IntuneWinPath == null, "a build path that climbs out of the folder is ignored");
            v.IntuneWin = Path.Combine(folder, "builds", "1.0.0", "a.intunewin");
            T.Check(LibraryStore.PackageFor(app, v, folder).IntuneWinPath != null, "an absolute path inside the app folder is kept");
            v.IntuneWin = "builds\\1.0.0\\ExampleNotes.intunewin";
            T.Check(LibraryStore.PackageFor(app, v, null).IntuneWinPath == null, "no app folder, no build path");

            AppPackage sample = Sample("2.0.0");
            T.Check(LibraryStore.VersionFromPackage(sample, false).Sha256 == null, "the setup file is not read when hashing is off");
        }

        public static void Run()
        {
            string temp = NewTemp();
            try
            {
                Basics(Path.Combine(temp, "lib"));
                Conflicts(Path.Combine(temp, "lib2"));
                Broken(Path.Combine(temp, "lib3"));
                Unknown(Path.Combine(temp, "lib4"));
                ExportImport(temp);
                Hooks(Path.Combine(temp, "lib6"));
                Where();
                Paths(Path.Combine(temp, "lib7"));
            }
            finally
            {
                try { Directory.Delete(temp, true); } catch (Exception) { }
            }
        }

        static void Basics(string root)
        {
            LibraryStore store = new LibraryStore(root);
            T.Equal(0, store.List(null).Count, "an empty library lists nothing");
            LibraryApp app = store.FromPackage(Sample("4.2.0"));
            T.Equal(0L, app.Revision, "a new app has revision 0");
            T.Check(app.Id.Length == 32, "app id is a GUID without dashes");
            T.Equal("example-notes-" + app.Id.Substring(0, 6), app.FolderName, "folder name is the slug and the start of the id");
            store.Save(app);
            T.Equal(1L, app.Revision, "revision after the first save");
            T.Check(File.Exists(Path.Combine(Path.Combine(root, app.FolderName), "app.json")), "app.json written");

            List<string> problems = new List<string>();
            List<LibraryApp> list = store.List(problems);
            T.Equal(1, list.Count, "list count");
            T.Equal(0, problems.Count, "no problems");
            LibraryApp back = store.Load(app.Id);
            T.Check(back != null, "load by id");
            T.Equal("Example Notes", back.Name, "name round trip");
            T.Equal("Example Software", back.Publisher, "publisher round trip");
            T.Equal("ExampleSoftware.ExampleNotes", back.WingetId, "winget id round trip");
            T.Equal(1L, back.Revision, "revision round trip");
            T.Check(back.CreatedUtc != DateTime.MinValue && back.UpdatedUtc != DateTime.MinValue, "dates written");
            T.Equal(1, back.Versions.Count, "version count");
            LibraryVersion v = back.Versions[0];
            T.Equal("4.2.0", v.Version, "version round trip");
            T.Equal("ExampleNotes-4.2.0.msi", v.SetupFile, "setup file round trip");
            T.Equal(1, v.Detection.Count, "detection round trip");
            T.Equal("{6F1C2B3A-1111-4222-8333-444455556666}", v.Detection[0].ProductCode, "detection code round trip");
            T.Equal(InstallContext.User, back.Template.Context, "template context");
            T.Equal(30, back.Template.MaxRunMinutes, "template run time");
            T.Equal("x64", back.Template.Architectures, "template architectures");
            T.Equal(6, back.Template.ReturnCodes.Count, "template return codes");
            T.Equal(1, back.Template.Requirements.Count, "template requirements");
            T.Equal(ScriptOutput.String, back.Template.Requirements[0].Output, "requirement output");
            T.Equal("PV Pilot Devices", back.Template.Assignments[0].GroupName, "template assignment");
            T.Check(back.Template.Detection.Count == 0 && back.Template.InstallCommand == null, "the template has no version fields");

            // every rule field survives
            AppRule all = new AppRule();
            all.Kind = RuleKind.Registry;
            all.Op = CompareOp.GreaterThanOrEqual;
            all.Value = "4.2.0";
            all.Check32On64 = true;
            all.KeyPath = "HKEY_LOCAL_MACHINE\\SOFTWARE\\Example Software\\Notes";
            all.ValueName = "Version";
            all.RegistryCheck = RegistryCheck.Version;
            back.Versions[0].Detection.Add(all);
            AppRule file = new AppRule();
            file.Kind = RuleKind.File;
            file.Path = "C:\\Program Files\\Example Notes";
            file.FileOrFolder = "notes.exe";
            file.FileCheck = FileCheck.Version;
            file.Op = CompareOp.Equal;
            file.Value = "4.2.0";
            back.Versions[0].Detection.Add(file);
            store.Save(back);
            T.Equal(2L, back.Revision, "revision after the second save");
            LibraryApp again = store.Load(app.Id);
            AppRule r1 = again.Versions[0].Detection[1], r2 = again.Versions[0].Detection[2];
            T.Check(r1.Kind == RuleKind.Registry && r1.Op == CompareOp.GreaterThanOrEqual && r1.Check32On64 && r1.RegistryCheck == RegistryCheck.Version && r1.ValueName == "Version" && r1.Value == "4.2.0", "registry rule round trip");
            T.Check(r2.Kind == RuleKind.File && r2.FileCheck == FileCheck.Version && r2.FileOrFolder == "notes.exe" && r2.Path == "C:\\Program Files\\Example Notes", "file rule round trip");

            // a new version, a version with the same number replaces
            store.AddVersion(again, Sample("4.3.0"));
            T.Equal(2, again.Versions.Count, "added version");
            T.Equal("4.3.0", again.Latest.Version, "latest version");
            store.AddVersion(again, Sample("4.3.0"));
            T.Equal(2, again.Versions.Count, "same version number replaces");
            again.Find("4.3.0").Version = "4.10.0";
            T.Equal("4.10.0", again.Latest.Version, "latest uses version order, not text order");

            // a package from a version
            AppPackage pk = store.ToPackage(again, again.Versions[0]);
            T.Equal(app.Id, pk.LibraryAppId, "package carries the library app id");
            T.Equal("Example Notes", pk.Name, "package name");
            T.Equal("4.2.0", pk.Version, "package version");
            T.Equal(InstallContext.User, pk.Context, "package context comes from the template");
            T.Equal("msiexec /i \"ExampleNotes-4.2.0.msi\" /qn /norestart", pk.InstallCommand, "package install command");
            T.Equal(3, pk.Detection.Count, "package detection");
            T.Check(pk.IsMsi, "package is an msi");
            pk.Detection[0].ProductCode = "changed";
            T.Equal("{6F1C2B3A-1111-4222-8333-444455556666}", again.Versions[0].Detection[0].ProductCode, "the package holds copies of the rules");

            // icon and kept build
            string png = Path.Combine(root, "pic.png");
            File.WriteAllBytes(png, new byte[] { 1, 2, 3 });
            store.SetIcon(again, png);
            T.Equal("icon.png", again.Icon, "icon name");
            T.Check(store.IconPath(again) != null, "icon path");
            string iw = Path.Combine(root, "ExampleNotes.intunewin");
            File.WriteAllBytes(iw, new byte[] { 9 });
            store.KeepBuild(again, again.Versions[0], iw);
            T.Equal("builds\\4.2.0\\ExampleNotes.intunewin", again.Versions[0].IntuneWin, "kept build path");
            store.Save(again);
            AppPackage kept = store.ToPackage(store.Load(app.Id), store.Load(app.Id).Versions[0]);
            T.Check(kept.IntuneWinPath != null && File.Exists(kept.IntuneWinPath), "package finds the kept build");
            T.Check(kept.IconPath != null && File.Exists(kept.IconPath), "package finds the icon");

            // delete moves
            store.Delete(app.Id);
            T.Check(store.Load(app.Id) == null, "deleted app is gone");
            T.Equal(0, store.List(null).Count, "deleted app is not listed");
            T.Check(Directory.Exists(Path.Combine(root, ".deleted")) && Directory.GetDirectories(Path.Combine(root, ".deleted")).Length == 1, "the folder is in .deleted");
        }

        static void Conflicts(string root)
        {
            LibraryStore a = new LibraryStore(root);
            LibraryStore b = new LibraryStore(root);
            LibraryApp app = a.FromPackage(Sample("1.0.0"));
            a.Save(app);
            LibraryApp mine = a.Load(app.Id);
            LibraryApp theirs = b.Load(app.Id);
            theirs.Name = "Example Notes Pro";
            b.Save(theirs);
            T.Equal(2L, theirs.Revision, "their save moved the revision");
            mine.Description = "My text";
            bool conflict = false;
            try { a.Save(mine); }
            catch (LibraryConflictException ex)
            {
                conflict = true;
                T.Equal(2L, ex.DiskRevision, "conflict names the disk revision");
                T.Equal(1L, ex.LoadedRevision, "conflict names the loaded revision");
                T.Equal("Someone else changed this app. Reload, or keep your changes and overwrite.", ex.Message, "conflict text");
            }
            T.Check(conflict, "a changed revision is a conflict");
            T.Equal(1L, mine.Revision, "a refused save leaves the revision");
            T.Equal("Example Notes Pro", a.Load(app.Id).Name, "nothing was overwritten");
            a.Save(mine, true);
            LibraryApp final = a.Load(app.Id);
            T.Equal(3L, final.Revision, "overwrite goes on from the disk revision");
            T.Equal("My text", final.Description, "overwrite keeps my text");
            T.Equal("Example Notes", final.Name, "overwrite also keeps my name");
            // a reload resolves it
            theirs = b.Load(app.Id);
            theirs.Notes = "n";
            b.Save(theirs);
            T.Equal(4L, theirs.Revision, "save after a reload works");
            T.Check(!HasExt(Directory.GetFiles(Path.Combine(root, final.FolderName)), ".tmp"), "no temporary files are left");
        }

        static bool HasExt(string[] files, string ext)
        {
            foreach (string f in files) if (f.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static void Broken(string root)
        {
            LibraryStore store = new LibraryStore(root);
            LibraryApp good = store.FromPackage(Sample("1.0.0"));
            store.Save(good);
            string badDir = Path.Combine(root, "broken-app-abc123");
            Directory.CreateDirectory(badDir);
            File.WriteAllText(Path.Combine(badDir, "app.json"), "{ not json");
            string otherDir = Path.Combine(root, "other-def456");
            Directory.CreateDirectory(otherDir);
            File.WriteAllText(Path.Combine(otherDir, "app.json"), "{\"schema\":\"something.else/1\",\"id\":\"def456def456\"}");
            string newer = Path.Combine(root, "newer-aaa111");
            Directory.CreateDirectory(newer);
            File.WriteAllText(Path.Combine(newer, "app.json"), "{\"schema\":\"packvice.app/2\",\"id\":\"aaa111aaa111\",\"name\":\"x\"}");
            Directory.CreateDirectory(Path.Combine(root, "empty-folder"));
            List<string> problems = new List<string>();
            List<LibraryApp> list = store.List(problems);
            T.Equal(1, list.Count, "broken apps are skipped");
            T.Equal(3, problems.Count, "broken apps are reported");
            T.Check(problems[0].StartsWith("broken-app-abc123: ", StringComparison.Ordinal), "problem names the folder: " + problems[0]);
            T.Check(problems.Exists(delegate (string s) { return s.Contains("newer PackVice"); }), "a newer schema is named");
            T.Check(File.ReadAllText(Path.Combine(badDir, "app.json")) == "{ not json", "a broken file is left as it is");

            // saving over a damaged file is refused
            LibraryApp clash = store.FromPackage(Sample("1.0.0"));
            clash.FolderName = "broken-app-abc123";
            bool refused = false;
            try { store.Save(clash); } catch (LibraryException) { refused = true; }
            T.Check(refused, "save does not overwrite a damaged app.json");
            T.Equal("{ not json", File.ReadAllText(Path.Combine(badDir, "app.json")), "the damaged file is untouched");
        }

        static void Unknown(string root)
        {
            Directory.CreateDirectory(Path.Combine(root, "example-notes-3f9a1c"));
            string json = "{\"schema\":\"packvice.app/1\",\"id\":\"3f9a1c7e2b5d4c8a9e0f1a2b3c4d5e6f\",\"revision\":7,\"name\":\"Example Notes\"," +
                "\"futureField\":{\"a\":[1,2,{\"b\":true}]},\"template\":{\"context\":\"User\",\"futureTemplate\":\"t\"}," +
                "\"versions\":[{\"version\":\"4.2.0\",\"futureVersion\":3.5,\"detection\":[{\"kind\":\"File\",\"fileCheck\":\"Exists\",\"path\":\"C:\\\\x\",\"fileOrFolder\":\"y.exe\",\"futureRule\":\"r\"}]}]}";
            File.WriteAllText(Path.Combine(Path.Combine(root, "example-notes-3f9a1c"), "app.json"), json);
            LibraryStore store = new LibraryStore(root);
            LibraryApp app = store.Load("3f9a1c7e2b5d4c8a9e0f1a2b3c4d5e6f");
            T.Equal(7L, app.Revision, "revision from file");
            app.Notes = "changed";
            store.Save(app);
            T.Equal(8L, app.Revision, "revision up by one");
            string text = File.ReadAllText(Path.Combine(Path.Combine(root, "example-notes-3f9a1c"), "app.json"));
            T.Check(text.Contains("\"futureField\""), "unknown app key is kept");
            T.Check(text.Contains("\"futureTemplate\""), "unknown template key is kept");
            T.Check(text.Contains("\"futureVersion\""), "unknown version key is kept");
            T.Check(text.Contains("\"futureRule\""), "unknown rule key is kept");
            T.Check(text.Replace(" ", "").Contains("{\"b\":true}"), "nested unknown values are kept");
            T.Check(text.Contains("\"changed\""), "the change is saved");
        }

        static void ExportImport(string temp)
        {
            LibraryStore src = new LibraryStore(Path.Combine(temp, "lib5a"));
            LibraryStore dst = new LibraryStore(Path.Combine(temp, "lib5b"));
            LibraryApp app = src.FromPackage(Sample("4.2.0"));
            src.Save(app);
            string iw = Path.Combine(temp, "ExampleNotes.intunewin");
            File.WriteAllBytes(iw, new byte[] { 1, 2, 3, 4 });
            src.KeepBuild(app, app.Versions[0], iw);
            src.Save(app);
            string pv = Path.Combine(temp, "ExampleNotes.pvapp");
            T.Equal(pv, src.Export(app.Id, pv), "export returns the file");
            using (ZipArchive z = ZipFile.OpenRead(pv))
            {
                bool hasJson = false, hasBuild = false;
                foreach (ZipArchiveEntry e in z.Entries)
                {
                    if (e.FullName == "app.json") hasJson = true;
                    if (e.FullName == "builds/4.2.0/ExampleNotes.intunewin") hasBuild = true;
                    T.Check(!e.FullName.EndsWith(".lock", StringComparison.Ordinal), "the lock file is not exported");
                }
                T.Check(hasJson, "export has app.json at the top");
                T.Check(hasBuild, "export has the build with forward slashes");
            }

            LibraryApp imp = dst.Import(pv);
            T.Equal(app.Id, imp.Id, "import keeps the id in a library without it");
            T.Equal(app.FolderName, imp.FolderName, "import keeps the folder name");
            LibraryApp loaded = dst.Load(app.Id);
            T.Check(loaded != null && loaded.Versions.Count == 1, "imported app loads");
            T.Equal(app.Revision, loaded.Revision, "revision is kept");
            AppPackage pk = dst.ToPackage(loaded, loaded.Versions[0]);
            T.Check(File.Exists(pk.IntuneWinPath), "the build came along");

            LibraryApp second = dst.Import(pv);
            T.Check(second.Id != app.Id, "an app with the same id is imported as a new app");
            T.Equal(2, dst.List(null).Count, "two apps after the second import");
            T.Check(dst.Load(second.Id) != null, "the copy loads by its new id");
            string[] leftovers = Directory.GetDirectories(dst.Root, ".import-*");
            T.Equal(0, leftovers.Length, "no import folder is left");

            // a zip that tries to leave the folder
            string evil = Path.Combine(temp, "evil.pvapp");
            using (FileStream fs = new FileStream(evil, FileMode.Create))
            using (ZipArchive z = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                ZipArchiveEntry e = z.CreateEntry("app.json");
                using (StreamWriter w = new StreamWriter(e.Open())) w.Write("{}");
                ZipArchiveEntry e2 = z.CreateEntry("../escaped.txt");
                using (StreamWriter w = new StreamWriter(e2.Open())) w.Write("x");
            }
            bool refused = false;
            try { dst.Import(evil); } catch (LibraryException) { refused = true; }
            T.Check(refused, "a path with .. is refused");
            T.Check(!File.Exists(Path.Combine(dst.Root, "..", "escaped.txt")) && !File.Exists(Path.Combine(dst.Root, "escaped.txt")), "nothing was written outside");
            T.Equal(0, Directory.GetDirectories(dst.Root, ".import-*").Length, "no import folder after a refusal");

            // not a PackVice app
            string other = Path.Combine(temp, "other.pvapp");
            using (FileStream fs = new FileStream(other, FileMode.Create))
            using (ZipArchive z = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                ZipArchiveEntry e = z.CreateEntry("readme.txt");
                using (StreamWriter w = new StreamWriter(e.Open())) w.Write("hi");
            }
            refused = false;
            try { dst.Import(other); } catch (LibraryException) { refused = true; }
            T.Check(refused, "a zip without app.json is refused");
            refused = false;
            string junk = Path.Combine(temp, "junk.pvapp");
            File.WriteAllText(junk, "not a zip");
            try { dst.Import(junk); } catch (Exception) { refused = true; }
            T.Check(refused, "a file that is not a zip is refused");
        }

        static void Hooks(string root)
        {
            LibraryStore store = new LibraryStore(root);
            Func<LibraryStore> saved = LibraryHooks.StoreFactory;
            try
            {
                LibraryHooks.StoreFactory = delegate () { return new LibraryStore(root); };
                LibraryApp app = store.FromPackage(Sample("4.2.0"));
                store.AddVersion(app, Sample("4.3.0"));
                store.Save(app);

                LibraryHooks.Init();
                LibraryHooks.Init();
                PublishResult r = new PublishResult();
                r.Package = store.ToPackage(app, app.Versions[0]);
                r.TenantId = "00000000-1111-2222-3333-444444444444";
                r.AppId = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee";
                r.Mode = HandoffActions.PublishNew;
                r.Utc = new DateTime(2026, 12, 15, 10, 20, 0, DateTimeKind.Utc);
                AppEvents.RaisePublished(r);

                LibraryApp back = store.Load(app.Id);
                LibraryVersion v = back.Find("4.2.0");
                T.Equal("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee", v.IntuneAppId, "published event records the Intune app id");
                T.Equal(new DateTime(2026, 12, 15, 10, 20, 0, DateTimeKind.Utc), v.PublishedUtc, "published event records the time");
                T.Equal("00000000-1111-2222-3333-444444444444", back.TenantId, "published event records the tenant");
                T.Equal("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee", back.IntuneAppId, "the app holds its newest published app id");
                T.Check(string.IsNullOrEmpty(back.Find("4.3.0").IntuneAppId), "the other version is not touched");
                T.Equal(app.Revision + 1, back.Revision, "one save for one event (Init twice subscribes once)");

                // a package that is not from the library, and a version that is not there
                long rev = back.Revision;
                PublishResult none = new PublishResult();
                none.Package = Sample("9.9.9");
                none.AppId = "x";
                AppEvents.RaisePublished(none);
                PublishResult missing = new PublishResult();
                missing.Package = Sample("9.9.9");
                missing.Package.LibraryAppId = app.Id;
                missing.AppId = "y";
                AppEvents.RaisePublished(missing);
                T.Equal(rev, store.Load(app.Id).Revision, "events that match nothing change nothing");

                // a second publish (update) of the same version replaces the time
                r.Utc = new DateTime(2026, 12, 16, 8, 0, 0, DateTimeKind.Utc);
                T.Check(LibraryHooks.Record(r), "record returns true");
                T.Equal(r.Utc, store.Load(app.Id).Find("4.2.0").PublishedUtc, "a later publish updates the time");
            }
            finally
            {
                LibraryHooks.StoreFactory = saved;
            }
        }

        static void Where()
        {
            Func<string, object> saved = Policy.Source;
            try
            {
                Policy.Source = delegate (string name) { return name == PolicyNames.LibraryFolder ? (object)"\\\\files\\packages\\Library" : null; };
                T.Equal("\\\\files\\packages\\Library", LibraryStore.ResolveRoot(), "the policy fixes the library folder");
                T.Check(LibraryStore.IsFixedByPolicy, "policy flag");
            }
            finally
            {
                Policy.Source = saved;
            }
            T.Check(LibraryStore.IsShared("\\\\files\\packages\\Library"), "a UNC path is shared");
            T.Check(!LibraryStore.IsShared("/tmp/library"), "a local path is not shared");
            T.Equal("example-notes", LibraryStore.Slug("Example Notes!"), "slug");
            T.Equal("app", LibraryStore.Slug("***"), "slug of nothing");
            T.Equal("sample-sync-2", LibraryStore.Slug("  Sample  Sync 2 "), "slug trims");
        }
    }
}
