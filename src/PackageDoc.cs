namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Reflection;
    using System.Text;

    // A part of the documentation: names with values, a table, a command, a line of text or a picture.
    public sealed class DocBlock
    {
        public List<string[]> Fields;          // { name, value }
        public string[] Header;                // a table
        public List<string[]> Rows;
        public string Text, Code, ImageUri;    // Code: with Text as its title; ImageUri: with Text as its caption

        public static DocBlock Line(string text) { DocBlock b = new DocBlock(); b.Text = text; return b; }
        public static DocBlock Command(string title, string code) { DocBlock b = new DocBlock(); b.Text = title; b.Code = code; return b; }
        public static DocBlock Picture(string caption, string uri) { DocBlock b = new DocBlock(); b.Text = caption; b.ImageUri = uri; return b; }
    }

    public sealed class DocSection
    {
        public string Title;
        public List<DocBlock> Blocks = new List<DocBlock>();
    }

    public sealed class DocModel
    {
        public string Title, Footer;
        public List<DocSection> Sections = new List<DocSection>();
    }

    // What the documentation of one package is made from. Only Package is needed.
    public sealed class DocInput
    {
        public AppPackage Package;
        public LibraryApp App;
        public LibraryVersion Version;
        public Blueprint Blueprint;
        // Null: no records are read.
        public ITestRecordStore Tests;
        // A Sandbox report that is on the screen, with its verdict.
        public SandboxReport Report;
        public SandboxVerdict Verdict;
        // Checks the signature of the setup file; null where it cannot be done.
        public Func<string, SignatureInfo> Verify;
        public DateTime MadeUtc = DateTime.UtcNow;
    }

    // Builds the documentation of a package, and writes it as one HTML file and as Markdown.
    public static class PackageDoc
    {
        const long MaxPictures = 2L * 1024 * 1024;

        // The store of the test records, found by name so that the documentation builds without it: the class
        // PackVice.TestRecordStore, its static property Default (or Current), else a new one. Null when there is none.
        public static ITestRecordStore DefaultStore()
        {
            try
            {
                Type t = Type.GetType("PackVice.TestRecordStore", false);
                if (t == null) return null;
                foreach (string name in new string[] { "Default", "Current" })
                {
                    PropertyInfo p = t.GetProperty(name, BindingFlags.Public | BindingFlags.Static);
                    if (p != null) return p.GetValue(null, null) as ITestRecordStore;
                    FieldInfo f = t.GetField(name, BindingFlags.Public | BindingFlags.Static);
                    if (f != null) return f.GetValue(null) as ITestRecordStore;
                }
                return Activator.CreateInstance(t) as ITestRecordStore;
            }
            catch (Exception) { return null; }
        }

        // Signatures can be checked only on Windows.
        public static Func<string, SignatureInfo> DefaultVerify()
        {
            if (Path.DirectorySeparatorChar != '\\') return null;
            return Signer.VerifyFile;
        }

        public static DocInput ForLibrary(LibraryStore store, LibraryApp app, LibraryVersion v, IList<Blueprint> blueprints)
        {
            DocInput i = new DocInput();
            i.Package = store.ToPackage(app, v);
            i.App = app;
            i.Version = v;
            i.Blueprint = BlueprintOf(i.Package, app, blueprints);
            i.Tests = DefaultStore();
            i.Verify = DefaultVerify();
            return i;
        }

        // The blueprint the package or its library app names, else null.
        public static Blueprint BlueprintOf(AppPackage p, LibraryApp app, IList<Blueprint> list)
        {
            if (list == null) return null;
            string id = Extra(p == null ? null : p.Extra) ?? Extra(app == null ? null : app.Extra)
                ?? Extra(app == null || app.Template == null ? null : app.Template.Extra);
            return id == null ? null : BlueprintStore.Find(list, id);
        }

        static string Extra(Dictionary<string, object> d)
        {
            object v;
            return d != null && d.TryGetValue(Blueprint.ExtraKey, out v) ? v as string : null;
        }

        // ---------- the model ----------

        // Reads files (hash, fingerprint, pictures) and checks the signature: not for the window thread.
        public static DocModel Build(DocInput i)
        {
            if (i == null || i.Package == null) throw new ArgumentNullException("i");
            AppPackage p = i.Package;
            DocModel m = new DocModel();
            m.Title = ((p.Name ?? "Unnamed app") + " " + (p.Version ?? "")).Trim();

            DocSection s = Section(m, "App");
            DocBlock f = Fields(s);
            Field(f, "Name", p.Name);
            Field(f, "Version", p.Version);
            Field(f, "Publisher", p.Publisher);
            Field(f, "Developer", p.Developer);
            Field(f, "Owner", p.Owner);
            Field(f, "Description", p.Description);
            Field(f, "Information URL", p.InformationUrl);
            Field(f, "Privacy URL", p.PrivacyUrl);
            Field(f, "Notes", p.Notes);
            if (i.Version != null) Field(f, "Version notes", i.Version.Notes);
            Field(f, "Winget id", p.WingetId);
            Field(f, "Intune app id", p.IntuneAppId);

            Package(m, i);
            Install(m, p);
            Rules(m, p);
            Assignments(m, p);
            string fingerprint = Fingerprint(p);
            List<TestRecord> records = Records(i, fingerprint);
            Tests(m, i, records);
            History(m, i);
            Pictures(m, i, records);

            m.Footer = "Made with PackVice " + AppInfo.Version + " on " + Time(i.MadeUtc) + "."
                + (i.Blueprint != null ? " Blueprint: " + i.Blueprint.Name + "." : "");
            return m;
        }

        static void Package(DocModel m, DocInput i)
        {
            AppPackage p = i.Package;
            DocSection s = Section(m, "Package");
            DocBlock f = Fields(s);
            Field(f, "Setup file", p.SetupFile);
            Field(f, "Source folder", p.SourceFolder);
            if (!string.IsNullOrEmpty(p.IntuneWinPath)) Field(f, "Intune package", FileName(p.IntuneWinPath));
            string setup = null;
            try { setup = p.SetupPath; }
            catch (ArgumentException) { }
            bool there = setup != null && File.Exists(setup);
            string hash = there ? LibraryStore.HashFile(setup) : null;
            Field(f, "SHA256 of the setup file", hash ?? p.InstallerSha256);
            if (p.IsMsi)
            {
                Field(f, "MSI product code", p.ProductCode);
                Field(f, "MSI upgrade code", p.UpgradeCode);
            }
            string fingerprint = Fingerprint(p);
            Field(f, "Package fingerprint", fingerprint);
            if (there && i.Verify != null)
            {
                SignatureInfo sig = i.Verify(setup);
                if (sig != null) Field(f, "Signature", sig.Status + (string.IsNullOrEmpty(sig.Signer) ? "" : ", signed by " + sig.Signer));
            }
            else Field(f, "Signature", "Not checked");
        }

        static void Install(DocModel m, AppPackage p)
        {
            DocSection s = Section(m, "Install and uninstall");
            s.Blocks.Add(DocBlock.Command("Install command", p.InstallCommand ?? ""));
            s.Blocks.Add(DocBlock.Command("Uninstall command", p.UninstallCommand ?? ""));
            DocBlock f = Fields(s);
            Field(f, "Install behavior", p.Context == InstallContext.User ? "User" : "System");
            Field(f, "Restart behavior", p.Restart == RestartBehavior.Allow ? "The app may restart the PC"
                : p.Restart == RestartBehavior.Suppress ? "Do nothing" : p.Restart == RestartBehavior.Force ? "Intune restarts the PC" : "Based on the return codes");
            Field(f, "Maximum run time", p.MaxRunMinutes.ToString(CultureInfo.InvariantCulture) + " minutes");
            Field(f, "Architectures", p.Architectures);
            Field(f, "Minimum Windows", IntuneAppJson.ReleaseLabel(IntuneAppJson.WindowsRelease(p.MinimumWindows)));
            DocBlock codes = Table(s, "Code", "Meaning");
            foreach (ReturnCode c in p.ReturnCodes) codes.Rows.Add(new string[] { c.Code.ToString(CultureInfo.InvariantCulture), Kind(c.Kind) });
        }

        static string Kind(ReturnCodeKind k)
        {
            return k == ReturnCodeKind.SoftReboot ? "Soft reboot" : k == ReturnCodeKind.HardReboot ? "Hard reboot" : k.ToString();
        }

        static void Rules(DocModel m, AppPackage p)
        {
            DocSection s = Section(m, "Detection rules");
            AddRules(s, p.Detection, "There is no detection rule.");
            s = Section(m, "Requirement rules");
            AddRules(s, p.Requirements, "No rules besides the architecture and the minimum Windows.");
        }

        static void AddRules(DocSection s, List<AppRule> rules, string none)
        {
            if (rules.Count == 0) { s.Blocks.Add(DocBlock.Line(none)); return; }
            DocBlock t = Table(s, "Type", "Rule");
            List<DocBlock> scripts = new List<DocBlock>();
            foreach (AppRule r in rules)
            {
                t.Rows.Add(new string[] { r.Kind == RuleKind.MsiProductCode ? "MSI" : r.Kind.ToString(), RuleText(r) });
                if (r.Kind == RuleKind.Script && !string.IsNullOrEmpty(r.ScriptText)) scripts.Add(DocBlock.Command(RuleText(r), r.ScriptText.Trim()));
            }
            s.Blocks.AddRange(scripts);
        }

        static string Op(CompareOp op)
        {
            switch (op)
            {
                case CompareOp.Equal: return "equals";
                case CompareOp.NotEqual: return "is not";
                case CompareOp.GreaterThan: return "greater than";
                case CompareOp.GreaterThanOrEqual: return "at least";
                case CompareOp.LessThan: return "less than";
                case CompareOp.LessThanOrEqual: return "at most";
                default: return "";
            }
        }

        public static string RuleText(AppRule r)
        {
            string compare = r.Op == CompareOp.NotConfigured ? "" : " " + Op(r.Op) + " " + r.Value;
            switch (r.Kind)
            {
                case RuleKind.MsiProductCode:
                    return "MSI product code " + r.ProductCode + (compare.Length > 0 ? ", version" + compare : "");
                case RuleKind.File:
                    string what = r.FileCheck == FileCheck.Exists ? "exists" : r.FileCheck == FileCheck.DoesNotExist ? "does not exist"
                        : r.FileCheck == FileCheck.Version ? "version" : r.FileCheck == FileCheck.SizeInMB ? "size in MB"
                        : r.FileCheck == FileCheck.ModifiedDate ? "date modified" : "date created";
                    return (r.Path ?? "").TrimEnd('\\') + "\\" + r.FileOrFolder + " " + what + compare;
                case RuleKind.Registry:
                    return r.KeyPath + (string.IsNullOrEmpty(r.ValueName) ? "" : ", value " + r.ValueName)
                        + (r.RegistryCheck == RegistryCheck.Exists ? " exists" : r.RegistryCheck == RegistryCheck.DoesNotExist ? " does not exist" : compare);
                default:
                    return "Script" + (string.IsNullOrEmpty(r.DisplayName) ? "" : " " + r.DisplayName) + compare;
            }
        }

        static void Assignments(DocModel m, AppPackage p)
        {
            DocSection s = Section(m, "Assignments");
            if (p.Assignments.Count == 0) { s.Blocks.Add(DocBlock.Line("No assignments.")); return; }
            DocBlock t = Table(s, "Assigned to", "Intent", "Notifications");
            foreach (AppAssignment a in p.Assignments)
            {
                string who = a.Target == AssignmentTarget.AllDevices ? "All devices" : a.Target == AssignmentTarget.AllUsers ? "All users"
                    : (string.IsNullOrEmpty(a.GroupName) ? a.GroupId : a.GroupName);
                if (a.Exclude) who += " (excluded)";
                string notify = a.Notifications == "hideAll" ? "Hide all" : a.Notifications == "showReboot" ? "Show only reboot" : "Show all";
                t.Rows.Add(new string[] { who, a.Intent.ToString(), notify });
            }
        }

        static string Fingerprint(AppPackage p)
        {
            try
            {
                if (string.IsNullOrEmpty(p.SourceFolder) || !Directory.Exists(p.SourceFolder)) return null;
                return PackageFingerprint.Compute(p.SourceFolder, p);
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
        }

        static List<TestRecord> Records(DocInput i, string fingerprint)
        {
            List<TestRecord> list = new List<TestRecord>();
            if (i.Tests == null || fingerprint == null) return list;
            try { list.AddRange(i.Tests.All(fingerprint) ?? new List<TestRecord>()); }
            catch (Exception) { }
            list.Sort(delegate (TestRecord a, TestRecord b) { return b.StartedUtc.CompareTo(a.StartedUtc); });
            return list;
        }

        static void Tests(DocModel m, DocInput i, List<TestRecord> records)
        {
            DocSection s = Section(m, "Test results");
            if (i.Report != null && i.Verdict != null)
            {
                s.Blocks.Add(DocBlock.Line("Sandbox test: " + i.Verdict.Headline.ToLowerInvariant() + "."));
                DocBlock t = Table(s, "Step", "Exit code", "Result", "Seconds");
                foreach (SandboxStep step in i.Report.Steps)
                {
                    string result = step.IsDetect ? (step.Detected == true ? "Detected" : "Not detected")
                        : step.TimedOut ? "Stopped after the time limit"
                        : step.ExitCode.HasValue ? SandboxReport.Meaning(step.ExitCode.Value, i.Package.ReturnCodes) : "No exit code";
                    t.Rows.Add(new string[] { StepName(step.Name), step.ExitCode.HasValue ? step.ExitCode.Value.ToString(CultureInfo.InvariantCulture) : "",
                        result, step.Seconds > 0 ? step.Seconds.ToString("0", CultureInfo.InvariantCulture) : "" });
                }
                Points(s, i.Verdict.Problems, i.Verdict.Warnings, null);
            }
            if (records.Count > 0)
            {
                DocBlock t = Table(s, "Tested", "Where", "Outcome", "Install", "Uninstall");
                foreach (TestRecord r in records)
                    t.Rows.Add(new string[] { Time(r.StartedUtc), r.Environment ?? "", Outcome(r.Outcome),
                        Result(r.InstallExit, r.DetectedAfterInstall), Result(r.UninstallExit, r.DetectedAfterUninstall) });
                s.Blocks.Add(DocBlock.Line("The newest test:"));
                Points(s, records[0].Problems, records[0].Warnings, records[0].Leftovers);
            }
            if (s.Blocks.Count == 0)
            {
                string status = i.Version == null ? null : i.Version.Sandbox;
                s.Blocks.Add(DocBlock.Line(string.IsNullOrEmpty(status) ? "No test of this exact package is recorded."
                    : "The library says the Sandbox test " + (status == "passed" ? "passed." : status == "failed" ? "failed." : "was " + status + ".")));
            }
        }

        static void Points(DocSection s, List<string> problems, List<string> warnings, List<string> leftovers)
        {
            List<string[]> rows = new List<string[]>();
            foreach (string x in problems) rows.Add(new string[] { "Problem", x });
            foreach (string x in warnings) rows.Add(new string[] { "Warning", x });
            if (leftovers != null) foreach (string x in leftovers) rows.Add(new string[] { "Left behind", x });
            if (rows.Count == 0) { s.Blocks.Add(DocBlock.Line("No problems or warnings.")); return; }
            DocBlock t = Table(s, "Kind", "What");
            t.Rows.AddRange(rows);
        }

        static string StepName(string name)
        {
            return name == "install" ? "Install" : name == "detect-install" ? "Detection after the install"
                : name == "uninstall" ? "Uninstall" : name == "detect-uninstall" ? "Detection after the uninstall" : name ?? "";
        }

        static string Outcome(string o)
        {
            return o == TestRecord.Passed ? "Passed" : o == TestRecord.PassedWithWarnings ? "Passed with warnings"
                : o == TestRecord.Failed ? "Failed" : "Not finished";
        }

        static string Result(int? exit, bool? detected)
        {
            if (!exit.HasValue) return "Not run";
            return "exit " + exit.Value.ToString(CultureInfo.InvariantCulture)
                + (detected.HasValue ? (detected.Value ? ", detected" : ", not detected") : "");
        }

        static void History(DocModel m, DocInput i)
        {
            if (i.App == null || i.App.Versions.Count == 0) return;
            DocSection s = Section(m, "Versions in the library");
            DocBlock t = Table(s, "Version", "Added", "Published", "Test", "Intune app id");
            List<LibraryVersion> sorted = new List<LibraryVersion>(i.App.Versions);
            sorted.Sort(delegate (LibraryVersion a, LibraryVersion b) { return WingetVersion.Compare(b.Version, a.Version); });
            foreach (LibraryVersion v in sorted)
                t.Rows.Add(new string[] { v.Version, Time(v.AddedUtc), Time(v.PublishedUtc), v.Sandbox ?? "", v.IntuneAppId ?? "" });
        }

        // PNG files of a capture run, in <results>\screens, at most 2 MB together.
        static void Pictures(DocModel m, DocInput i, List<TestRecord> records)
        {
            string folder = i.Report != null ? i.Report.Folder : records.Count > 0 ? records[0].ResultsFolder : null;
            if (string.IsNullOrEmpty(folder)) return;
            DocSection s = null;
            try
            {
                string dir = Path.Combine(folder, "screens");
                if (!Directory.Exists(dir)) return;
                string[] files = Directory.GetFiles(dir, "*.png");
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                long total = 0;
                int left = 0;
                foreach (string file in files)
                {
                    long size = new FileInfo(file).Length;
                    if (total + size > MaxPictures) { left++; continue; }
                    total += size;
                    if (s == null) s = Section(m, "Screenshots");
                    s.Blocks.Add(DocBlock.Picture(Path.GetFileNameWithoutExtension(file), "data:image/png;base64," + Convert.ToBase64String(File.ReadAllBytes(file))));
                }
                if (left > 0)
                {
                    if (s == null) s = Section(m, "Screenshots");
                    s.Blocks.Add(DocBlock.Line(left.ToString(CultureInfo.InvariantCulture) + " more pictures are left out to keep the file small."));
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        static DocSection Section(DocModel m, string title)
        {
            DocSection s = new DocSection();
            s.Title = title;
            m.Sections.Add(s);
            return s;
        }

        static DocBlock Fields(DocSection s)
        {
            DocBlock b = new DocBlock();
            b.Fields = new List<string[]>();
            s.Blocks.Add(b);
            return b;
        }

        static void Field(DocBlock b, string name, string value)
        {
            if (!string.IsNullOrWhiteSpace(value)) b.Fields.Add(new string[] { name, value });
        }

        static DocBlock Table(DocSection s, params string[] header)
        {
            DocBlock b = new DocBlock();
            b.Header = header;
            b.Rows = new List<string[]>();
            s.Blocks.Add(b);
            return b;
        }

        public static string Time(DateTime utc)
        {
            return utc == DateTime.MinValue ? "" : utc.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
        }

        static string FileName(string path)
        {
            int cut = path.LastIndexOfAny(new char[] { '\\', '/' });
            return cut < 0 ? path : path.Substring(cut + 1);
        }

        // ---------- files ----------

        // A file name from a version or an app name.
        public static string SafeName(string s)
        {
            StringBuilder b = new StringBuilder();
            foreach (char c in s ?? "") b.Append(c < ' ' || "\\/:*?\"<>|".IndexOf(c) >= 0 ? '_' : c);
            string r = b.ToString().Trim().Trim('.');
            return r.Length == 0 ? "package" : r;
        }

        // <app folder>\docs
        public static string FolderFor(LibraryStore store, LibraryApp app)
        {
            return Path.Combine(store.FolderOf(app), "docs");
        }

        // Writes <name>.html and <name>.md (html and md say which) and returns the files.
        public static List<string> Write(DocModel m, string folder, string name, bool html, bool md)
        {
            Directory.CreateDirectory(folder);
            List<string> files = new List<string>();
            if (html)
            {
                string f = Path.Combine(folder, name + ".html");
                SafeIo.WriteAtomic(f, PackageDocHtml.Write(m), new UTF8Encoding(false));
                files.Add(f);
            }
            if (md)
            {
                string f = Path.Combine(folder, name + ".md");
                SafeIo.WriteAtomic(f, PackageDocMarkdown.Write(m), new UTF8Encoding(false));
                files.Add(f);
            }
            return files;
        }
    }
}
