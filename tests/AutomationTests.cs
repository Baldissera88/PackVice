namespace PackVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Security.Cryptography;
    using System.Security.Cryptography.X509Certificates;
    using System.Text;
    using System.Threading;
    using System.Xml;

    // Unattended sign-in, GitHub releases, the scheduled task and the commands package, publish and signin.
    public static class AutomationTests
    {
        const string Tenant = "0f9e8d7c-6b5a-4938-8271-a0b1c2d3e4f5";
        const string Client = "11111111-2222-3333-4444-555555555555";
        const string NewApp = "9a8b7c6d-5e4f-4a3b-8c2d-1e0f9a8b7c6d";
        internal const string OldApp = "3f2b8a10-5c4d-4e6f-9a7b-1c2d3e4f5a6b";
        const string Secret = "not-a-real~secret+value";

        internal sealed class Protector : ISecretProtector
        {
            public byte[] Protect(byte[] d) { return Flip(d); }
            public byte[] Unprotect(byte[] d) { return Flip(d); }
            static byte[] Flip(byte[] d)
            {
                byte[] r = new byte[d.Length];
                for (int i = 0; i < d.Length; i++) r[i] = (byte)(d[i] ^ 0x5A);
                return r;
            }
        }

        internal sealed class Endpoint : ITokenEndpoint
        {
            public readonly List<string> Urls = new List<string>(), Forms = new List<string>();
            public string Error;

            public Dictionary<string, object> Post(string url, string form)
            {
                Urls.Add(url);
                Forms.Add(form);
                Dictionary<string, object> d = new Dictionary<string, object>();
                if (Error != null)
                {
                    d["error"] = "invalid_client";
                    d["error_description"] = Error;
                    return d;
                }
                d["access_token"] = "x." + Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"tid\":\"" + Tenant + "\"}")) + ".y";
                d["expires_in"] = 3600L;
                return d;
            }
        }

        internal sealed class Token : ITokenSource
        {
            public string AccessToken() { return "token"; }
            public void ExpireAccessToken() { }
            public string TenantId { get { return Tenant; } }
            public string Upn { get { return "test@example.com"; } }
        }

        // Answers like the Intune endpoints that publishing and widening use.
        internal sealed class Graph : IGraphClient
        {
            public readonly List<string> Calls = new List<string>(), Bodies = new List<string>();
            public readonly Dictionary<string, string> Assignments = new Dictionary<string, string>();
            public bool FailAssign;
            bool committed;

            public string TenantId { get { return Tenant; } }
            public string Upn { get { return "test@example.com"; } }

            public string BodyOf(string call)
            {
                for (int i = Calls.Count - 1; i >= 0; i--) if (Calls[i] == call) return Bodies[i];
                return null;
            }

            public GraphResponse Send(string method, string url, string body, IDictionary<string, string> headers, CancellationToken cancel)
            {
                string path = url.Replace("https://graph.microsoft.com", "");
                int q = path.IndexOf('?');
                if (q >= 0) path = path.Substring(0, q);
                Calls.Add(method + " " + path);
                Bodies.Add(body);
                string json = "{}";
                int status = 200;
                if (method == "POST" && path.EndsWith("/mobileApps")) json = "{\"id\":\"" + NewApp + "\"}";
                else if (method == "POST" && path.EndsWith("/contentVersions")) { json = "{\"id\":\"1\"}"; committed = false; }
                else if (method == "POST" && path.EndsWith("/files")) json = "{\"id\":\"f1\"}";
                else if (path.EndsWith("/commit")) committed = true;
                else if (method == "GET" && path.EndsWith("/files/f1"))
                    json = committed ? "{\"uploadState\":\"commitFileSuccess\"}"
                        : "{\"uploadState\":\"azureStorageUriRequestSuccess\",\"azureStorageUri\":\"https://examplestore.blob.core.windows.net/c/f?sig=x\"}";
                else if (path.EndsWith("/assignments"))
                {
                    string[] p = path.Split('/');
                    string a;
                    json = "{\"value\":[" + (Assignments.TryGetValue(p[p.Length - 2], out a) ? a : "") + "]}";
                }
                else if (path.EndsWith("/assign") && FailAssign) status = 500;
                else if (method == "GET") json = "{\"id\":\"" + OldApp + "\",\"publishingState\":\"published\",\"@odata.type\":\"#microsoft.graph.win32LobApp\"}";
                GraphResponse g = new GraphResponse();
                g.Status = status;
                g.Text = json;
                g.Json = Json.Parse(json) as Dictionary<string, object>;
                return g;
            }
        }

        internal sealed class Blob : IBlobTransport
        {
            public int PutBlock(string sas, string id, byte[] buffer, int count, CancellationToken cancel) { return 201; }
            public int PutBlockList(string sas, IList<string> ids, CancellationToken cancel) { return 201; }
        }

        internal sealed class Records : ITestRecordStore
        {
            public readonly List<TestRecord> Saved = new List<TestRecord>();
            public void Save(TestRecord r) { Saved.Add(r); }
            public TestRecord Newest(string f) { List<TestRecord> l = All(f); return l.Count == 0 ? null : l[l.Count - 1]; }
            public List<TestRecord> All(string f) { return Saved.FindAll(delegate (TestRecord r) { return r.Fingerprint == f; }); }
        }

        internal static GateResult Gate(string fingerprint, ITestRecordStore store, InstallContext context)
        {
            GateResult g = new GateResult();
            g.Record = store == null ? null : store.Newest(fingerprint);
            g.Allowed = g.Record != null && g.Record.PassesGate;
            if (!g.Allowed) g.Reason = "Not tested.";
            return g;
        }

        public static void Run()
        {
            string work = Path.Combine(Path.GetTempPath(), "pv-auto-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(work);
            bool readOnly = Settings.ReadOnly;
            Func<string, object> policy = Policy.Source;
            string log = Cli.LogFolder;
            Func<LibraryStore> libraries = LibraryHooks.StoreFactory;
            Func<AppSignInStore> signIns = Automation.SignInStore;
            Func<ITokenEndpoint> endpoints = Automation.Endpoint;
            Func<ITokenSource> saved = Automation.SavedAccount;
            Func<ITokenSource, Action<string>, IGraphClient> graphs = Automation.Graph;
            Func<IBlobTransport> blobs = Automation.Blob;
            Func<ITestRecordStore> records = PublishGate.Store;
            Func<string, ITestRecordStore, InstallContext, GateResult> check = PublishGate.Check;
            Func<string> secret = CliSignIn.ReadSecret;
            try
            {
                Settings.ReadOnly = true;
                Policy.Source = delegate (string n) { return null; };
                Cli.LogFolder = Path.Combine(work, "logs");
                Assertion();
                AppSignIn(work);
                Releases();
                Task();
                SignInCommand(work);
                Commands(work);
            }
            finally
            {
                Settings.ReadOnly = readOnly;
                Policy.Source = policy;
                Cli.LogFolder = log;
                LibraryHooks.StoreFactory = libraries;
                Automation.SignInStore = signIns;
                Automation.Endpoint = endpoints;
                Automation.SavedAccount = saved;
                Automation.Graph = graphs;
                Automation.Blob = blobs;
                PublishGate.Store = records;
                PublishGate.Check = check;
                CliSignIn.ReadSecret = secret;
                try { Directory.Delete(work, true); } catch (Exception) { }
            }
        }

        // ---------- a certificate made here ----------

        static byte[] Der(byte tag, params byte[][] parts)
        {
            MemoryStream body = new MemoryStream();
            foreach (byte[] p in parts) body.Write(p, 0, p.Length);
            int n = (int)body.Length;
            MemoryStream m = new MemoryStream();
            m.WriteByte(tag);
            if (n < 128) m.WriteByte((byte)n);
            else if (n < 256) { m.WriteByte(0x81); m.WriteByte((byte)n); }
            else { m.WriteByte(0x82); m.WriteByte((byte)(n >> 8)); m.WriteByte((byte)n); }
            body.WriteTo(m);
            return m.ToArray();
        }

        static byte[] Integer(byte[] v)
        {
            return Der(2, (v[0] & 0x80) != 0 ? new byte[] { 0 } : new byte[0], v);
        }

        static X509Certificate2 MakeCertificate(RSACryptoServiceProvider rsa)
        {
            RSAParameters k = rsa.ExportParameters(false);
            byte[] nothing = { 5, 0 };
            byte[] shaRsa = Der(0x30, new byte[] { 6, 9, 0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 1, 1, 11 }, nothing);
            byte[] rsaKey = Der(0x30, new byte[] { 6, 9, 0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 1, 1, 1 }, nothing);
            byte[] name = Der(0x30, Der(0x31, Der(0x30, new byte[] { 6, 3, 0x55, 4, 3 }, Der(0x0c, Encoding.ASCII.GetBytes("PackVice Test")))));
            byte[] validity = Der(0x30, Der(0x17, Encoding.ASCII.GetBytes("260101000000Z")), Der(0x17, Encoding.ASCII.GetBytes("450101000000Z")));
            byte[] spki = Der(0x30, rsaKey, Der(3, new byte[] { 0 }, Der(0x30, Integer(k.Modulus), Integer(k.Exponent))));
            byte[] tbs = Der(0x30, Der(0xa0, Integer(new byte[] { 2 })), Integer(new byte[] { 1 }), shaRsa, name, validity, name, spki);
            byte[] cert = Der(0x30, tbs, shaRsa, Der(3, new byte[] { 0 }, rsa.SignData(tbs, "SHA256")));
            X509Certificate2 c = new X509Certificate2(cert);
            return c;
        }

        static byte[] FromBase64Url(string s)
        {
            s = s.Replace('-', '+').Replace('_', '/');
            while (s.Length % 4 != 0) s += "=";
            return Convert.FromBase64String(s);
        }

        static Dictionary<string, object> Part(string s)
        {
            return (Dictionary<string, object>)Json.Parse(Encoding.UTF8.GetString(FromBase64Url(s)));
        }

        static void Assertion()
        {
            CspParameters csp = new CspParameters(24);
            using (RSACryptoServiceProvider rsa = new RSACryptoServiceProvider(2048, csp))
            {
                rsa.PersistKeyInCsp = false;
                X509Certificate2 cert = MakeCertificate(rsa);
                Func<X509Certificate2, RSA> keyOf = ClientAssertion.PrivateKey;
                DateTime now = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
                string url = "https://login.microsoftonline.com/" + Tenant + "/oauth2/v2.0/token";
                Expect(new AppCredential(Info(AppSignInInfo.Certificate), new Endpoint(), delegate (string t) { return cert; }, delegate () { return now; }), "no private key", "a certificate without a key");
                ClientAssertion.PrivateKey = delegate (X509Certificate2 x) { return rsa; };
                string jwt = ClientAssertion.Create(cert, Client, url, now, "id-1");
                string[] p = jwt.Split('.');
                T.Equal(3, p.Length, "jwt: three parts");
                Dictionary<string, object> h = Part(p[0]), c = Part(p[1]);
                T.Equal("RS256", h["alg"], "jwt: alg");
                T.Equal("JWT", h["typ"], "jwt: typ");
                T.Equal(ClientAssertion.Base64Url(cert.GetCertHash()), h["x5t"], "jwt: x5t is the SHA-1 thumbprint");
                T.Equal(url, c["aud"], "jwt: aud");
                T.Check((string)c["iss"] == Client && (string)c["sub"] == Client && (string)c["jti"] == "id-1", "jwt: iss, sub, jti");
                T.Equal(1798113600L, c["nbf"], "jwt: nbf");
                T.Equal(1798113600L + 600, c["exp"], "jwt: exp ten minutes later");
                RSACryptoServiceProvider pub = (RSACryptoServiceProvider)new X509Certificate2(cert.RawData).PublicKey.Key;
                T.Check(pub.VerifyData(Encoding.ASCII.GetBytes(p[0] + "." + p[1]), "SHA256", FromBase64Url(p[2])), "jwt: the signature verifies with the certificate");
                T.Check(jwt.IndexOf('=') < 0 && jwt.IndexOf('+') < 0 && jwt.IndexOf('/') < 0, "jwt: base64url");

                Endpoint e = new Endpoint();
                AppSignInInfo i = Info(AppSignInInfo.Certificate);
                i.Thumbprint = cert.Thumbprint;
                AppCredential a = new AppCredential(i, e, delegate (string t) { return cert; }, delegate () { return now; });
                a.AccessToken();
                T.Check(e.Forms[0].StartsWith("grant_type=client_credentials&") && e.Forms[0].Contains("client_assertion_type=urn%3Aietf%3Aparams%3Aoauth%3Aclient-assertion-type%3Ajwt-bearer")
                    && e.Forms[0].Contains("&client_assertion=") && !e.Forms[0].Contains("client_secret"), "certificate sign-in sends an assertion");
                T.Equal(url, e.Urls[0], "token address of the tenant");

                Expect(new AppCredential(i, e, delegate (string t) { return null; }, null), "not in the Personal store", "a missing certificate");
                ClientAssertion.PrivateKey = keyOf;
            }
        }

        static AppSignInInfo Info(string method)
        {
            AppSignInInfo i = new AppSignInInfo();
            i.Tenant = Tenant;
            i.ClientId = Client;
            i.Method = method;
            if (method == AppSignInInfo.Secret) i.ClientSecret = Secret;
            else i.Thumbprint = "0123456789ABCDEF0123456789ABCDEF01234567";
            return i;
        }

        static void Expect(AppCredential a, string text, string what)
        {
            try { a.AccessToken(); T.Check(false, what + ": must fail"); }
            catch (GraphException ex) { T.Check(ex.Message.Contains(text) && !ex.Message.Contains(Secret), what + ": " + ex.Message); }
        }

        static void AppSignIn(string work)
        {
            AppSignInStore store = new AppSignInStore(Path.Combine(work, "signin"), new Protector());
            T.Check(store.Load() == null, "app sign-in: none saved");
            store.Save(Info(AppSignInInfo.Secret));
            byte[] raw = File.ReadAllBytes(store.FilePath);
            T.Check(Encoding.UTF8.GetString(raw).IndexOf(Secret, StringComparison.Ordinal) < 0, "app sign-in: the secret is not in the file as text");
            AppSignInInfo back = store.Load();
            T.Check(back.ClientSecret == Secret && back.Tenant == Tenant && back.ClientId == Client && back.Method == AppSignInInfo.Secret, "app sign-in: round trip");
            File.WriteAllText(store.FilePath, "damaged");
            try { store.Load(); T.Check(false, "a damaged file must fail"); }
            catch (GraphException) { T.Check(true, "damaged"); }
            store.Clear();
            T.Check(!store.Exists, "app sign-in: cleared");

            AppSignInInfo bad = Info(AppSignInInfo.Secret);
            bad.Tenant = "organizations";
            T.Check(bad.Problem() != null, "app sign-in needs a real tenant");
            T.Equal("ABCDEF0123", AppSignInInfo.CleanThumbprint("\u200eab cd ef 01 23"), "thumbprint as copied");

            Endpoint e = new Endpoint();
            DateTime now = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
            AppCredential a = new AppCredential(Info(AppSignInInfo.Secret), e, null, delegate () { return now; });
            a.AccessToken();
            a.AccessToken();
            T.Equal(1, e.Forms.Count, "the token is kept");
            T.Check(e.Forms[0].Contains("client_secret=" + Uri.EscapeDataString(Secret)) && e.Forms[0].Contains("scope=https%3A%2F%2Fgraph.microsoft.com%2F.default"), "secret form");
            T.Equal(Tenant, a.TenantId, "tenant");
            now = now.AddMinutes(56);
            a.AccessToken();
            a.ExpireAccessToken();
            a.AccessToken();
            T.Equal(3, e.Forms.Count, "a new token near the end and after a 401");

            Endpoint no = new Endpoint();
            no.Error = "AADSTS7000215: Invalid client secret provided.";
            Expect(new AppCredential(Info(AppSignInInfo.Secret), no, null, null), "secret is wrong", "a wrong secret");
            no.Error = "Something with " + Secret + " in it";
            Expect(new AppCredential(Info(AppSignInInfo.Secret), no, null, null), "could not sign in", "the secret is never repeated");
        }

        const string ReleasesJson = "[" +
            "{\"tag_name\":\"v5.0.0-rc1\",\"prerelease\":true,\"draft\":false,\"assets\":[]}," +
            "{\"tag_name\":\"v4.2.0\",\"prerelease\":false,\"draft\":false,\"assets\":[" +
            "{\"name\":\"notes-4.2.0-x64.msi\",\"browser_download_url\":\"https://github.com/example/notes/releases/download/v4.2.0/notes-4.2.0-x64.msi\",\"digest\":\"sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef\"}," +
            "{\"name\":\"notes-4.2.0-x86.msi\",\"browser_download_url\":\"https://github.com/example/notes/releases/download/v4.2.0/notes-4.2.0-x86.msi\",\"digest\":null}," +
            "{\"name\":\"notes-4.2.0.zip\",\"browser_download_url\":\"https://github.com/example/notes/z.zip\"}]}," +
            "{\"tag_name\":\"v4.10.0\",\"prerelease\":false,\"draft\":true,\"assets\":[]}," +
            "{\"tag_name\":\"v4.1.0\",\"assets\":[]}]";

        static void Releases()
        {
            GitHubRelease r = GitHubReleases.Pick(ReleasesJson, "*x64.msi");
            T.Check(r.Version == "4.2.0" && r.Tag == "v4.2.0" && r.AssetName == "notes-4.2.0-x64.msi", "github: newest release that is not a draft or prerelease");
            T.Equal("0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF", r.Sha256, "github: digest");
            T.Check(GitHubReleases.Pick(ReleasesJson, "*x86*").Sha256 == null, "github: no digest");
            foreach (string pattern in new string[] { null, "*.exe" })
            {
                try { GitHubReleases.Pick(ReleasesJson, pattern); T.Check(false, "github: two or no files must fail"); }
                catch (WingetException ex) { T.Check(ex.Message.Contains(pattern == null ? "2 files" : "no file"), "github: " + ex.Message); }
            }
            T.Equal("example/notes", GitHubReleases.Repository("https://github.com/example/notes/releases"), "github: from an address");
            T.Check(GitHubReleases.Repository("notes") == null && GitHubReleases.Repository("a/b/c") == null && GitHubReleases.Repository("a/..") == null, "github: bad names");
        }

        static void Task()
        {
            string xml = WatchTask.Xml(@"C:\Program Files\PackVice & Co\PackVice.com", @"EXAMPLE\alex", new TimeSpan(3, 15, 0), true, new DateTime(2026, 12, 25));
            XmlDocument d = new XmlDocument();
            d.LoadXml(xml.Substring(xml.IndexOf("<Task")));
            XmlNamespaceManager n = new XmlNamespaceManager(d.NameTable);
            n.AddNamespace("t", "http://schemas.microsoft.com/windows/2004/02/mit/task");
            Func<string, string> at = delegate (string path) { XmlNode x = d.SelectSingleNode(path, n); return x == null ? null : x.InnerText; };
            T.Equal("2026-12-25T03:15:00", at("//t:CalendarTrigger/t:StartBoundary"), "task: start");
            T.Equal("1", at("//t:ScheduleByDay/t:DaysInterval"), "task: every day");
            T.Equal(@"C:\Program Files\PackVice & Co\PackVice.com", at("//t:Exec/t:Command"), "task: program, escaped");
            T.Equal("watch run --json", at("//t:Exec/t:Arguments"), "task: arguments");
            T.Equal("InteractiveToken", at("//t:Principal/t:LogonType"), "task: sandbox only when signed in");
            T.Check(WatchTask.Xml("p", "u", TimeSpan.Zero, false, DateTime.Today).Contains("<LogonType>Password</LogonType>"), "task: hyper-v with a password");

            TimeSpan t;
            T.Check(WatchTask.TryTime("3:05", out t) && t == new TimeSpan(3, 5, 0) && !WatchTask.TryTime("25:00", out t) && !WatchTask.TryTime("soon", out t), "task: times");

            LibraryApp sandbox = new LibraryApp(), hyperv = new LibraryApp();
            new WatchConfig().Write(sandbox);
            WatchConfig c = new WatchConfig();
            c.Environment = "hyperv";
            c.Write(hyperv);
            T.Check(!WatchTask.NeedsDesktop(new LibraryApp[] { hyperv }) && WatchTask.NeedsDesktop(new LibraryApp[] { hyperv, sandbox }) && WatchTask.NeedsDesktop(new LibraryApp[0]), "task: logon type");

            Func<string, bool, RunResult> real = WatchTask.Schtasks;
            List<string> calls = new List<string>();
            WatchTask.Schtasks = delegate (string args, bool window)
            {
                calls.Add((window ? "window " : "") + args);
                RunResult r = new RunResult();
                r.Started = true;
                return r;
            };
            try
            {
                T.Check(WatchTask.Install("PackVice.com", TimeSpan.Zero, false) == null && WatchTask.Remove() == null, "task: created and removed");
                T.Check(calls[0].StartsWith("window /Create /TN \"PackVice update watch\" /XML ") && calls[0].EndsWith("/RP *") && calls[1].StartsWith("/Delete "), "task: Windows asks for the password");
                T.Check(WatchTask.Install(null, TimeSpan.Zero, true) != null, "task: no PackVice.com");
            }
            finally { WatchTask.Schtasks = real; }
        }

        // ---------- commands ----------

        static int Cmd(out string text, params string[] args)
        {
            StringWriter o = new StringWriter();
            int code = Cli.Run(args, o, o, CancellationToken.None);
            text = o.ToString();
            return code;
        }

        static string LogText()
        {
            StringBuilder b = new StringBuilder();
            if (Directory.Exists(Cli.LogFolder))
                foreach (string f in Directory.GetFiles(Cli.LogFolder)) b.Append(File.ReadAllText(f));
            return b.ToString();
        }

        static void SignInCommand(string work)
        {
            AppSignInStore store = new AppSignInStore(Path.Combine(work, "cli-signin"), new Protector());
            Endpoint e = new Endpoint();
            Automation.SignInStore = delegate () { return store; };
            Automation.Endpoint = delegate () { return e; };
            Automation.SavedAccount = delegate () { return null; };
            CliSignIn.ReadSecret = delegate () { return Secret; };
            string text;

            T.Equal(CliExit.Usage, Cmd(out text, "signin", "app", "--tenant", Tenant, "--client-id", Client, "--secret", Secret), "signin: a secret as an argument is refused");
            T.Check(!text.Contains(Secret) && !store.Exists && e.Forms.Count == 0, "signin: and not used");
            T.Equal(CliExit.Usage, Cmd(out text, "signin", "app", "--tenant", Tenant, "--client-id", Client), "signin: needs a certificate or a secret");

            e.Error = "AADSTS7000215";
            T.Equal(CliExit.SignIn, Cmd(out text, "signin", "app", "--tenant", Tenant, "--client-id", Client, "--secret-stdin"), "signin: a wrong secret");
            T.Check(!store.Exists, "signin: nothing saved");
            e.Error = null;
            T.Equal(CliExit.Ok, Cmd(out text, "signin", "app", "--tenant", Tenant, "--client-id", Client, "--secret-stdin", "--json"), "signin app: " + text);
            T.Check(store.Load().ClientSecret == Secret && !text.Contains(Secret), "signin: saved and not printed");

            T.Equal(CliExit.Ok, Cmd(out text, "signin", "status", "--json"), "signin status");
            T.Check(text.Contains("\"configured\":true") && text.Contains(Client) && !text.Contains(Secret), "status: " + text);
            T.Check(!LogText().Contains(Secret), "signin: the secret is not in the log");
            T.Check(Automation.SignIn() is AppCredential, "the app sign-in is used");
            Policy.Source = delegate (string n) { return n == PolicyNames.DisableAppSignIn ? (object)1 : null; };
            try
            {
                try { Automation.SignIn(); T.Check(false, "policy: no app sign-in"); }
                catch (SignInNeededException) { T.Check(true, "policy"); }
                T.Equal(CliExit.SignIn, Cmd(out text, "signin", "app", "--tenant", Tenant, "--client-id", Client, "--secret-stdin"), "signin: turned off by policy");
            }
            finally { Policy.Source = delegate (string n) { return null; }; }
            T.Equal(CliExit.Ok, Cmd(out text, "signin", "clear"), "signin clear");
            T.Check(!store.Exists, "cleared");
        }

        // A library with one app, Example Tool 1.0.0, published before.
        internal static LibraryApp Library(string root, out LibraryStore store)
        {
            string source = Path.Combine(root, "source");
            Directory.CreateDirectory(source);
            File.WriteAllText(Path.Combine(source, "tool.exe"), "version one");
            AppPackage p = new AppPackage();
            p.Name = "Example Tool";
            p.Publisher = "Example Software";
            p.Version = "1.0.0";
            p.Description = "A tool.";
            p.SourceFolder = source;
            p.SetupFile = "tool.exe";
            p.InstallCommand = "tool.exe /S";
            p.UninstallCommand = "\"C:\\Program Files\\Example Tool\\uninstall.exe\" /S";
            AppRule rule = new AppRule();
            rule.Kind = RuleKind.File;
            rule.Path = @"C:\Program Files\Example Tool";
            rule.FileOrFolder = "tool.exe";
            p.Detection.Add(rule);
            AppAssignment all = new AppAssignment();
            all.Target = AssignmentTarget.AllDevices;
            p.Assignments.Add(all);
            store = new LibraryStore(Path.Combine(root, "library"));
            LibraryApp app = store.FromPackage(p);
            app.IntuneAppId = OldApp;
            app.TenantId = Tenant;
            store.Save(app);
            return app;
        }

        static void Commands(string work)
        {
            string root = Path.Combine(work, "publish");
            LibraryStore store;
            LibraryApp app = Library(root, out store);
            string text;
            T.Equal(CliExit.Usage, Cmd(out text, "package", "--source", Path.Combine(root, "source")), "package: usage");
            T.Equal(CliExit.Usage, Cmd(out text, "package", "--source", Path.Combine(root, "source"), "--setup", "../x.exe", "--out", root), "package: setup outside the folder");
            T.Equal(CliExit.Ok, Cmd(out text, "package", "--source", Path.Combine(root, "source"), "--setup", "tool.exe", "--out", Path.Combine(root, "out"), "--json"), "package: " + text);
            T.Check(File.Exists(Path.Combine(root, "out", "tool.intunewin")) && text.Contains("\"file\":"), "package: the file is there");

            Graph graph = new Graph();
            Records records = new Records();
            LibraryHooks.StoreFactory = delegate () { return new LibraryStore(store.Root); };
            Automation.Graph = delegate (ITokenSource t, Action<string> l) { return graph; };
            Automation.Blob = delegate () { return new Blob(); };
            Automation.SavedAccount = delegate () { return new Token(); };
            Automation.Sleep = delegate (int ms) { };
            PublishGate.Store = delegate () { return records; };
            PublishGate.Check = Gate;

            T.Equal(CliExit.Usage, Cmd(out text, "publish", "--app", "Example Tool"), "publish: needs a mode");
            T.Equal(CliExit.Usage, Cmd(out text, "publish", "--app", "No Such App", "--mode", "new"), "publish: unknown app");
            T.Equal(CliExit.GateBlocked, Cmd(out text, "publish", "--app", "Example Tool", "--mode", "supersede", "--json"), "publish: not tested: " + text);
            T.Equal(0, graph.Calls.Count, "publish: nothing went to Intune");
            int at = text.IndexOf("pv1:", StringComparison.Ordinal);
            T.Check(at > 0, "publish: the fingerprint is in the answer");
            // The fingerprint of the .intunewin is that of the source folder.
            AppPackage built = store.ToPackage(store.Load(app.Id), store.Load(app.Id).Latest);
            string fp = PackageFingerprint.Compute(built.SourceFolder, built);
            T.Check(built.IntuneWinPath != null && at > 0 && text.Substring(at, 68) == fp, "publish: built, and fingerprinted by content");

            TestRecord ok = new TestRecord();
            ok.Fingerprint = fp;
            ok.Outcome = TestRecord.Passed;
            ok.InstallExit = ok.UninstallExit = 0;
            ok.DetectedAfterInstall = true;
            ok.DetectedAfterUninstall = false;
            records.Save(ok);
            T.Equal(CliExit.Ok, Cmd(out text, "publish", "--app", app.Id, "--version", "1.0.0", "--mode", "supersede", "--assign", "--json"), "publish: " + text);
            T.Check(text.Contains(NewApp) && graph.Calls.Contains("POST /beta/deviceAppManagement/mobileApps/" + NewApp + "/updateRelationships"), "publish: superseded");
            T.Check(graph.BodyOf("POST /beta/deviceAppManagement/mobileApps/" + NewApp + "/assign").Contains("allDevicesAssignmentTarget"), "publish: --assign sends the assignments of the app");
            T.Check(store.Load(app.Id).IntuneAppId == NewApp, "publish: recorded in the library");

            Automation.SavedAccount = delegate () { return null; };
            T.Equal(CliExit.SignIn, Cmd(out text, "publish", "--app", app.Id, "--mode", "new"), "publish: no sign-in");

            // The public Assign keeps what is there.
            Graph g = new Graph();
            g.Assignments[OldApp] = "{\"intent\":\"available\",\"target\":{\"@odata.type\":\"#microsoft.graph.allLicensedUsersAssignmentTarget\"},\"settings\":null}";
            List<AppAssignment> add = new List<AppAssignment>();
            add.Add(new AppAssignment());
            add[0].GroupId = Client;
            new IntunePublisher(g, new Blob(), null, delegate (int ms) { }).Assign(OldApp, add, null);
            string body = g.BodyOf("POST /beta/deviceAppManagement/mobileApps/" + OldApp + "/assign");
            T.Check(body.Contains("allLicensedUsersAssignmentTarget") && body.Contains(Client), "Assign: old and new: " + body);
            Automation.Sleep = null;
        }
    }
}
