namespace PackVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;

    // The documentation of a package: the model, the HTML and Markdown text, escaping, and the doc command.
    public static class PackageDocTests
    {
        sealed class Records : ITestRecordStore
        {
            public List<TestRecord> Items = new List<TestRecord>();
            public string Asked;
            public void Save(TestRecord r) { Items.Add(r); }
            public TestRecord Newest(string fingerprint) { return null; }
            public List<TestRecord> All(string fingerprint) { Asked = fingerprint; return new List<TestRecord>(Items); }
        }

        public static void Run()
        {
            string work = Path.Combine(Path.GetTempPath(), "pv-doc-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            Func<string, object> policy = Policy.Source;
            try
            {
                Golden();
                Build(work);
                Command(work);
            }
            finally
            {
                Policy.Source = policy;
                try { Directory.Delete(work, true); }
                catch (IOException) { }
            }
        }

        static DocModel Small()
        {
            DocModel m = new DocModel();
            m.Title = "A <script>alert(1)</script> & \"B\" 'c'";
            m.Footer = "Made | here";
            DocSection s = new DocSection();
            s.Title = "App";
            m.Sections.Add(s);
            DocBlock f = new DocBlock();
            f.Fields = new List<string[]>();
            f.Fields.Add(new string[] { "Notes", "one\r\ntwo <b> *x* [y](javascript:z)" });
            s.Blocks.Add(f);
            DocBlock t = new DocBlock();
            t.Header = new string[] { "Code", "Meaning" };
            t.Rows = new List<string[]>();
            t.Rows.Add(new string[] { "0", "a|b" });
            s.Blocks.Add(t);
            s.Blocks.Add(DocBlock.Command("Install", "setup.exe \"a\" <x> ``` y"));
            s.Blocks.Add(DocBlock.Picture("shot", "data:image/png;base64,AAAA"));
            s.Blocks.Add(DocBlock.Picture("remote", "https://example.com/x.png"));
            s.Blocks.Add(DocBlock.Line("Done."));
            return m;
        }

        static void Golden()
        {
            string html = PackageDocHtml.Write(Small());
            string body = html.Substring(html.IndexOf("<body>", StringComparison.Ordinal));
            T.Equal("<body>\n"
                + "<h1>A &lt;script&gt;alert(1)&lt;/script&gt; &amp; &quot;B&quot; &#39;c&#39;</h1>\n"
                + "<h2>App</h2>\n"
                + "<table class=\"fields\">\n<tr><th>Notes</th><td>one<br>two &lt;b&gt; *x* [y](javascript:z)</td></tr>\n</table>\n"
                + "<table>\n<tr><th>Code</th><th>Meaning</th></tr>\n<tr><td>0</td><td>a|b</td></tr>\n</table>\n"
                + "<h3>Install</h3>\n<pre>setup.exe &quot;a&quot; &lt;x&gt; ``` y</pre>\n"
                + "<figure><img src=\"data:image/png;base64,AAAA\" alt=\"shot\"><figcaption>shot</figcaption></figure>\n"
                + "<p>Done.</p>\n"
                + "<footer>Made | here</footer>\n</body>\n</html>\n", body, "html: golden");
            T.Check(html.IndexOf("<script", StringComparison.OrdinalIgnoreCase) < 0 && !html.Contains("<a ") && !html.Contains("<link"), "html: no scripts, links or outside files");
            T.Check(html.Contains("default-src 'none'") && html.Contains("@media print"), "html: content policy and print style");

            T.Equal("# A &lt;script&gt;alert(1)&lt;/script&gt; &amp; \"B\" 'c'\n"
                + "\n## App\n"
                + "\n- **Notes:** one two &lt;b&gt; \\*x\\* \\[y\\](javascript:z)\n"
                + "\n| Code | Meaning |\n| --- | --- |\n| 0 | a\\|b |\n"
                + "\nInstall:\n\n````\nsetup.exe \"a\" <x> ``` y\n````\n"
                + "\nPicture in the HTML file: shot\n\nPicture in the HTML file: remote\n\nDone.\n"
                + "\n---\n\nMade \\| here\n", PackageDocMarkdown.Write(Small()), "markdown: golden");
        }

        static string All(DocModel m)
        {
            return PackageDocMarkdown.Write(m);
        }

        static void Build(string work)
        {
            string source = Path.Combine(work, "source");
            Directory.CreateDirectory(source);
            File.WriteAllText(Path.Combine(source, "setup.msi"), "abc");
            AppPackage p = new AppPackage();
            p.Name = "Example Notes";
            p.Version = "4.2.0";
            p.Publisher = "Fabrikam";
            p.SourceFolder = source;
            p.SetupFile = "setup.msi";
            p.InstallCommand = "msiexec /i setup.msi /qn";
            p.Detection.Add(AppRule.MsiCode("{6F1C0A52-3B17-4B52-9E0A-5C1B7B8D2A10}"));
            AppRule script = new AppRule();
            script.Kind = RuleKind.Script;
            script.ScriptText = "exit 0";
            p.Requirements.Add(script);
            AppAssignment a = new AppAssignment();
            a.Target = AssignmentTarget.AllDevices;
            a.Exclude = false;
            p.Assignments.Add(a);

            string run = Path.Combine(work, "results");
            Directory.CreateDirectory(Path.Combine(run, "screens"));
            File.WriteAllBytes(Path.Combine(run, "screens", "1-welcome.png"), new byte[] { 1, 2, 3 });
            File.WriteAllBytes(Path.Combine(run, "screens", "2-large.png"), new byte[2 * 1024 * 1024]);

            Records records = new Records();
            TestRecord r = new TestRecord();
            r.Outcome = TestRecord.PassedWithWarnings;
            r.Environment = "Windows Sandbox";
            r.StartedUtc = new DateTime(2026, 12, 20, 9, 5, 0, DateTimeKind.Utc);
            r.InstallExit = 0;
            r.DetectedAfterInstall = true;
            r.UninstallExit = 0;
            r.DetectedAfterUninstall = false;
            r.Warnings.Add("A folder stays.");
            r.ResultsFolder = run;
            records.Save(r);

            DocInput i = new DocInput();
            i.Package = p;
            i.Tests = records;
            i.MadeUtc = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);
            i.Verify = delegate (string file)
            {
                SignatureInfo s = new SignatureInfo();
                s.Status = "Valid";
                s.Signer = "Fabrikam Inc.";
                return s;
            };
            i.Blueprint = new Blueprint();
            i.Blueprint.Name = "Example Corp";
            DocModel m = PackageDoc.Build(i);
            string text = All(m);
            T.Equal("Example Notes 4.2.0", m.Title, "doc: title");
            T.Equal(PackageFingerprint.Compute(source, p), records.Asked, "doc: records of this exact package");
            T.Check(text.Contains("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD"), "doc: hash of the setup file");
            T.Check(text.Contains("- **Signature:** Valid, signed by Fabrikam Inc."), "doc: signature");
            T.Check(text.Contains("| 2026-12-20 09:05 UTC | Windows Sandbox | Passed with warnings | exit 0, detected | exit 0, not detected |"), "doc: test record");
            T.Check(text.Contains("| Warning | A folder stays. |"), "doc: warnings of the test");
            T.Check(text.Contains("| All devices | Required | Show all |"), "doc: assignments");
            T.Check(text.Contains("exit 0") && text.Contains("msiexec /i setup.msi /qn"), "doc: commands and scripts");
            T.Check(text.Contains("Picture in the HTML file: 1-welcome") && !text.Contains("2-large") && text.Contains("1 more pictures are left out"), "doc: pictures up to 2 MB");
            T.Equal("Made with PackVice " + AppInfo.Version + " on 2026-12-21 12:00 UTC. Blueprint: Example Corp.", m.Footer, "doc: footer");
            T.Check(PackageDocHtml.Write(m).Contains("data:image/png;base64,AQID"), "doc: the picture is inside the file");

            // Nothing but a package: no files, no records.
            DocInput bare = new DocInput();
            bare.Package = new AppPackage();
            string plain = All(PackageDoc.Build(bare));
            T.Check(plain.Contains("No test of this exact package is recorded.") && plain.Contains("There is no detection rule.") && plain.Contains("Not checked"), "doc: an empty package");

            // A report on the screen.
            DocInput shown = new DocInput();
            shown.Package = p;
            SandboxReport rep = new SandboxReport();
            rep.Valid = rep.Done = true;
            SandboxStep install = new SandboxStep();
            install.Name = "install";
            install.ExitCode = 1603;
            rep.Steps.Add(install);
            shown.Report = rep;
            shown.Verdict = rep.Verdict(p.ReturnCodes);
            string report = All(PackageDoc.Build(shown));
            T.Check(report.Contains("Sandbox test: failed.") && report.Contains("| Install | 1603 |"), "doc: the report on the screen");

            T.Check(PackageDoc.DefaultStore() == null || PackageDoc.DefaultStore() is ITestRecordStore, "doc: the record store is optional");
            T.Equal("a_b_c", PackageDoc.SafeName("a/b\\c"), "doc: a file name");
            T.Equal("package", PackageDoc.SafeName(".."), "doc: no climbing out");
        }

        static int Cli_(string root, out string output, params string[] args)
        {
            StringWriter o = new StringWriter();
            int code = Cli.Run(args, o, o, CancellationToken.None);
            output = o.ToString();
            return code;
        }

        static void Command(string work)
        {
            string root = Path.Combine(work, "Library");
            Policy.Source = delegate (string n) { return n == PolicyNames.LibraryFolder ? (object)root : null; };
            LibraryStore store = new LibraryStore(root);
            AppPackage p = new AppPackage();
            p.Name = "Example Notes";
            p.Version = "4.2.0";
            LibraryApp app = store.FromPackage(p);
            store.Save(app);
            string oldLog = Cli.LogFolder;
            Cli.LogFolder = Path.Combine(work, "Logs");
            try
            {
                string o;
                T.Equal(CliExit.Ok, Cli_(root, out o, "doc", "--app", "example notes"), "cli doc: by name");
                string docs = Path.Combine(store.FolderOf(app), "docs");
                T.Check(File.Exists(Path.Combine(docs, "4.2.0.html")) && File.Exists(Path.Combine(docs, "4.2.0.md")), "cli doc: files in the app folder");
                string outFolder = Path.Combine(work, "out");
                T.Equal(CliExit.Ok, Cli_(root, out o, "doc", "--app", app.Id, "--version", "4.2.0", "--out", outFolder, "--format", "md"), "cli doc: by id");
                T.Check(File.Exists(Path.Combine(outFolder, "example-notes-4.2.0.md")) && Directory.GetFiles(outFolder).Length == 1, "cli doc: --out and --format");
                T.Equal(CliExit.Usage, Cli_(root, out o, "doc"), "cli doc: no app");
                T.Equal(CliExit.Usage, Cli_(root, out o, "doc", "--app", app.Id, "--format", "pdf"), "cli doc: unknown format");
                T.Equal(CliExit.Failed, Cli_(root, out o, "doc", "--app", "Missing"), "cli doc: unknown app");
                T.Equal(CliExit.Failed, Cli_(root, out o, "doc", "--app", app.Id, "--version", "9"), "cli doc: unknown version");
            }
            finally { Cli.LogFolder = oldLog; }
        }
    }
}
