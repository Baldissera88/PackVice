namespace PackVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    // Company templates: Apply in both modes, the .pvblueprint file, the folder and the forced blueprint.
    public static class BlueprintTests
    {
        public static void Run()
        {
            string work = Path.Combine(Path.GetTempPath(), "pv-blueprint-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            Func<string, object> policy = Policy.Source;
            string active = Settings.Get(PrefKeys.ActiveBlueprint);
            try
            {
                Policy.Source = delegate (string n) { return null; };
                ApplyOverwrite();
                ApplyEmpty();
                Names();
                Folders();
                RoundTrip();
                Store(work);
                Forced(work);
                Remember(work);
            }
            finally
            {
                Policy.Source = policy;
                Settings.Set(PrefKeys.ActiveBlueprint, active);
                try { Directory.Delete(work, true); }
                catch (IOException) { }
            }
        }

        static Blueprint Full()
        {
            Blueprint b = new Blueprint();
            b.Id = "abc123";
            b.Name = "Example Corp";
            b.NamePattern = "{Publisher} {Name} {Version}";
            b.Owner = "Example Corp IT";
            b.Developer = "Endpoint team";
            b.InformationUrl = "https://intranet.example.com/apps";
            b.PrivacyUrl = "https://intranet.example.com/privacy";
            b.Notes = "Packaged here.";
            b.Context = InstallContext.User;
            b.Restart = RestartBehavior.Suppress;
            b.MaxRunMinutes = 90;
            b.ReturnCodes.Add(new ReturnCode(0, ReturnCodeKind.Success));
            b.ReturnCodes.Add(new ReturnCode(3010, ReturnCodeKind.SoftReboot));
            b.Architectures = "x64";
            b.MinimumWindows = "v10_21H2";
            AppRule req = new AppRule();
            req.Kind = RuleKind.File;
            req.Path = @"C:\Windows";
            req.FileOrFolder = "explorer.exe";
            b.Requirements.Add(req);
            AppAssignment a = new AppAssignment();
            a.GroupId = "1b2c3d4e-0000-4000-8000-0123456789ab";
            a.GroupName = "Northwind Pilot";
            a.Intent = AssignmentIntent.Available;
            b.Assignments.Add(a);
            b.Notifications = "hideAll";
            b.Detection = Blueprint.DetectionMsi;
            return b;
        }

        static AppPackage Msi()
        {
            AppPackage p = new AppPackage();
            p.Name = "Notes";
            p.Publisher = "Fabrikam";
            p.Version = "4.2.0";
            p.IsMsi = true;
            p.ProductCode = "{6F1C0A52-3B17-4B52-9E0A-5C1B7B8D2A10}";
            return p;
        }

        static void ApplyOverwrite()
        {
            Blueprint b = Full();
            AppPackage p = Msi();
            p.Owner = "Someone";
            p.Context = InstallContext.System;
            p.MaxRunMinutes = 15;
            AppRule file = new AppRule();
            file.Kind = RuleKind.File;
            p.Detection.Add(file);
            List<string> changed = b.Apply(p, true);
            T.Equal("Example Corp IT", p.Owner, "blueprint: overwrite replaces the owner");
            T.Equal("Fabrikam", p.Publisher, "blueprint: an empty field leaves the publisher");
            T.Equal("Fabrikam Notes 4.2.0", p.Name, "blueprint: the name pattern");
            T.Check(p.Context == InstallContext.User && p.Restart == RestartBehavior.Suppress && p.MaxRunMinutes == 90, "blueprint: behavior");
            T.Equal(2, p.ReturnCodes.Count, "blueprint: return codes");
            T.Check(p.Architectures == "x64" && p.MinimumWindows == "v10_21H2", "blueprint: architectures and Windows");
            T.Check(p.Requirements.Count == 1 && p.Requirements[0] != b.Requirements[0], "blueprint: requirements are copies");
            T.Check(p.Assignments.Count == 1 && p.Assignments[0] != b.Assignments[0] && p.Assignments[0].Notifications == "hideAll", "blueprint: assignments are copies with the notifications");
            T.Equal("showAll", b.Assignments[0].Notifications, "blueprint: the blueprint itself is not changed");
            T.Check(p.Detection.Count == 1 && p.Detection[0].Kind == RuleKind.MsiProductCode, "blueprint: MSI detection replaces the file rule");
            T.Equal("abc123", p.Extra[Blueprint.ExtraKey], "blueprint: the package names its blueprint");
            T.Check(changed.Contains("owner") && changed.Contains("detection rule") && !changed.Contains("publisher"), "blueprint: what changed");
            T.Equal(0, b.Apply(p, true).Count, "blueprint: applying twice changes nothing");

            AppPackage exe = new AppPackage();
            exe.Detection.Add(file);
            b.Apply(exe, true);
            T.Check(exe.Detection.Count == 1 && exe.Detection[0].Kind == RuleKind.File, "blueprint: MSI detection leaves an EXE alone");

            AppPackage shared = new AppPackage();
            shared.Extra = new Dictionary<string, object>();
            AppPackage clone = shared.Clone();
            b.Apply(clone, true);
            T.Equal(0, shared.Extra.Count, "blueprint: the package the clone came from is not marked");
        }

        static void ApplyEmpty()
        {
            Blueprint b = Full();
            b.Publisher = "Example Corp";
            AppPackage p = Msi();
            p.Owner = "Someone";
            p.MaxRunMinutes = 15;
            p.Architectures = "arm64";
            AppRule file = new AppRule();
            file.Kind = RuleKind.File;
            p.Detection.Add(file);
            AppAssignment own = new AppAssignment();
            own.Target = AssignmentTarget.AllDevices;
            own.Notifications = "showReboot";
            p.Assignments.Add(own);
            b.Apply(p, false);
            T.Equal("Someone", p.Owner, "blueprint empty only: a filled owner stays");
            T.Equal("Fabrikam", p.Publisher, "blueprint empty only: a filled publisher stays");
            T.Equal("Endpoint team", p.Developer, "blueprint empty only: an empty field is filled");
            T.Equal("Notes", p.Name, "blueprint empty only: the name stays");
            T.Check(p.MaxRunMinutes == 15 && p.Architectures == "arm64", "blueprint empty only: changed settings stay");
            T.Check(p.Context == InstallContext.User && p.MinimumWindows == "v10_21H2", "blueprint empty only: default settings are filled");
            T.Check(p.Assignments.Count == 1 && p.Assignments[0].Notifications == "showReboot", "blueprint empty only: own assignments stay");
            T.Check(p.Detection.Count == 1 && p.Detection[0].Kind == RuleKind.File, "blueprint empty only: a detection rule stays");
            AppPackage none = Msi();
            b.Apply(none, false);
            T.Check(none.Detection.Count == 1 && none.Detection[0].ProductCode == none.ProductCode, "blueprint empty only: MSI detection when there is none");
        }

        static void Names()
        {
            Blueprint b = new Blueprint();
            b.NamePattern = "{Publisher} {Name} {Version}";
            T.Equal("Fabrikam Notes", b.FormatName("Fabrikam", "Notes", ""), "name: no version");
            T.Equal("Notes 1.0", b.FormatName(null, "Notes", "1.0"), "name: no publisher");
            T.Equal("Notes", b.BaseName("Fabrikam Notes 4.1.0", "Fabrikam"), "name: an older name of the same app");
            T.Equal("Notes", b.BaseName("Notes", "Fabrikam"), "name: a plain name");
            T.Equal("Tool 2", b.BaseName("Tool 2", "Fabrikam"), "name: a number in the name is no version");
            b.NamePattern = "{Name} ({Version}) - Northwind";
            T.Equal("Notes (4.2.0) - Northwind", b.FormatName("x", "Notes", "4.2.0"), "name: other text");
            T.Equal("Notes", b.BaseName("Notes (4.1) - Northwind", "x"), "name: other text taken away again");
            b.NamePattern = "Company app";
            T.Equal("Notes", b.BaseName("Notes", "x"), "name: a pattern without {Name}");
        }

        static void Folders()
        {
            Blueprint b = new Blueprint();
            T.Equal(null, b.OutputFor("a", "b", "c"), "folder: none");
            b.OutputFolder = @"C:\Packages\{Publisher}\{Name}\{Version}";
            T.Equal(@"C:\Packages\Fabrikam\Notes\4.2.0", b.OutputFor("Fabrikam", "Notes", "4.2.0"), "folder: tokens");
            T.Equal(@"C:\Packages\Notes", b.OutputFor("", "Notes", null), "folder: empty tokens leave no empty level");
            T.Equal(@"C:\Packages\A_B\_.._x", b.OutputFor("A/B", @"..\..\x", ".."), "folder: a value adds no level and cannot climb out");
            b.OutputFolder = @"\\files\packages\{Name}\";
            T.Equal(@"\\files\packages\Notes", b.OutputFor(null, "Notes", null), "folder: a share keeps its two backslashes");
        }

        static void RoundTrip()
        {
            Blueprint b = Full();
            b.MsiManufacturer = "Example Corp";
            b.PsadtVendor = "Vendor";
            b.PsadtAuthor = "Author";
            b.PsadtLogo = @"C:\logo.png";
            b.OutputFolder = @"C:\Packages\{Name}";
            b.CertThumbprint = "0123456789ABCDEF0123456789ABCDEF01234567";
            b.PilotGroupId = "g";
            b.PilotGroupName = "Pilot";
            b.PilotDays = 3;
            string json = BlueprintJson.Write(b);
            T.Check(json.Contains("\"schema\": \"packvice.blueprint/1\""), "blueprint json: schema");
            T.Equal(json, BlueprintJson.Write(BlueprintJson.Read(json)), "blueprint json: round trip");

            Blueprint empty = new Blueprint();
            empty.Name = "Empty";
            Blueprint back = BlueprintJson.Read(BlueprintJson.Write(empty));
            T.Check(back.ReturnCodes.Count == 0 && !back.Context.HasValue && !back.Restart.HasValue && back.MaxRunMinutes == 0 && back.Architectures == null,
                "blueprint json: nothing stays nothing");
            AppPackage p = new AppPackage();
            T.Equal(0, back.Apply(p, true).Count, "blueprint json: an empty blueprint changes nothing");

            string big = new string('x', 30000);
            string newer = "{\"schema\":\"packvice.blueprint/1\",\"name\":\"N\",\"later\":{\"a\":[1,true,null,\"" + big + "\"]},"
                + "\"psadt\":{\"banner\":\"b.png\"},\"intune\":{\"newSetting\":2,\"context\":\"9\"},\"pilot\":{\"rings\":[1,2]}}";
            Blueprint n = BlueprintJson.Read(newer);
            string written = BlueprintJson.Write(n);
            T.Check(written.Contains(big) && written.Contains("\"banner\": \"b.png\"") && written.Contains("\"newSetting\": 2") && written.Contains("\"rings\""),
                "blueprint json: unknown keys are written back, whatever their size");
            T.Check(!n.Context.HasValue, "blueprint json: a value out of range is not taken");
            T.Equal(written, BlueprintJson.Write(BlueprintJson.Read(written)), "blueprint json: unknown keys round trip");

            T.Check(Refused("{\"schema\":\"packvice.app/1\",\"name\":\"x\"}"), "blueprint json: another file is refused");
            T.Check(Refused("{\"schema\":\"packvice.blueprint/2\",\"name\":\"x\"}"), "blueprint json: a newer schema is refused");
            T.Check(Refused("{\"schema\":\"packvice.blueprint/1\"}"), "blueprint json: a name is needed");
            T.Check(Refused("nonsense"), "blueprint json: not JSON");
        }

        static bool Refused(string json)
        {
            try { BlueprintJson.Read(json); return false; }
            catch (FormatException) { return true; }
        }

        static void Store(string work)
        {
            BlueprintStore store = new BlueprintStore(Path.Combine(work, "Blueprints"));
            T.Equal(0, store.List(null).Count, "store: no folder, no blueprints");
            Blueprint b = new Blueprint();
            b.Name = "Example Corp";
            store.Save(b);
            T.Check(!string.IsNullOrEmpty(b.Id), "store: an id is given");
            b.Name = "Northwind";
            store.Save(b);
            T.Equal(1, Directory.GetFiles(store.Folder, "*.pvblueprint").Length, "store: a rename leaves one file");
            Blueprint second = new Blueprint();
            second.Name = "northwind";
            bool refused = false;
            try { store.Save(second); }
            catch (ArgumentException) { refused = true; }
            T.Check(refused, "store: two blueprints cannot have one name");
            Blueprint copy = store.Duplicate(b);
            store.Save(copy);
            T.Equal("Northwind (2)", copy.Name, "store: duplicate");
            string file = Path.Combine(work, "out.pvblueprint");
            BlueprintStore.Export(b, file);
            Blueprint imported = store.Import(file);
            T.Check(imported.Id != b.Id && imported.Name == "Northwind (3)", "store: an import replaces nothing");
            File.WriteAllText(Path.Combine(store.Folder, "broken.pvblueprint"), "{");
            List<string> problems = new List<string>();
            T.Equal(3, store.List(problems).Count, "store: a broken file is skipped");
            T.Equal(1, problems.Count, "store: and named");
            store.Delete(b.Id);
            T.Equal(2, store.List(null).Count, "store: delete");
        }

        static void Forced(string work)
        {
            string folder = Path.Combine(work, "Forced");
            BlueprintStore store = new BlueprintStore(folder);
            Blueprint a = new Blueprint();
            a.Name = "Alpha";
            store.Save(a);
            Blueprint n = new Blueprint();
            n.Name = "Northwind";
            store.Save(n);
            List<Blueprint> list = store.List(null);
            Settings.Set(PrefKeys.ActiveBlueprint, a.Id);
            if (Settings.Get(PrefKeys.ActiveBlueprint) == a.Id)
                T.Equal("Alpha", BlueprintStore.Active(list).Name, "active: the default blueprint");
            else T.Skip("active: settings cannot be written here");
            Policy.Source = delegate (string name)
            {
                return name == PolicyNames.Blueprint ? (object)"northwind" : name == PolicyNames.BlueprintFolder ? folder : null;
            };
            T.Equal("Northwind", BlueprintStore.Active(list).Name, "active: the policy wins over the default");
            T.Equal(folder, BlueprintStore.ResolveFolder(), "folder: the policy");
            Policy.Source = delegate (string name) { return name == PolicyNames.Blueprint ? (object)"Missing" : null; };
            T.Check(BlueprintStore.Active(list) == null, "active: a forced blueprint that is not there gives none");
            Policy.Source = delegate (string name) { return name == PolicyNames.LibraryFolder ? (object)work : null; };
            T.Equal(Path.Combine(work, "Blueprints"), BlueprintStore.ResolveFolder(), "folder: in a library that was moved");
            Policy.Source = delegate (string name) { return null; };
        }

        static void Remember(string work)
        {
            LibraryStore library = new LibraryStore(Path.Combine(work, "Library"));
            LibraryApp app = library.FromPackage(Msi());
            library.Save(app);
            BlueprintStore.Remember(library, app.Id, "abc123");
            LibraryApp read = library.Load(app.Id);
            T.Equal("abc123", read.Extra[Blueprint.ExtraKey], "library: the blueprint is kept with the app");
            long revision = read.Revision;
            BlueprintStore.Remember(library, app.Id, "abc123");
            T.Equal(revision, library.Load(app.Id).Revision, "library: nothing is saved again");
            T.Check(PackageDoc.BlueprintOf(new AppPackage(), read, new List<Blueprint>(new Blueprint[] { Full() })) != null, "library: found again");
        }
    }
}
