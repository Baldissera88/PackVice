namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Security.Cryptography.X509Certificates;
    using System.Text;

    public sealed class CliSignIn : ICliCommand
    {
        public string Name { get { return "signin"; } }
        public string Usage { get { return "signin app --tenant <id|domain> --client-id <id> (--cert <thumbprint> | --secret-stdin) | signin status | signin clear"; } }

        // The secret is read from standard input, never from the command line. Tests replace it.
        internal static Func<string> ReadSecret = FromInput;

        static string FromInput()
        {
            if (Console.IsInputRedirected) return (Console.In.ReadLine() ?? "").Trim().TrimStart('\uFEFF');
            Console.Error.Write("Client secret: ");
            StringBuilder b = new StringBuilder();
            while (true)
            {
                ConsoleKeyInfo k = Console.ReadKey(true);
                if (k.Key == ConsoleKey.Enter) break;
                if (k.Key == ConsoleKey.Backspace) { if (b.Length > 0) b.Length--; }
                else if (k.KeyChar >= ' ') b.Append(k.KeyChar);
            }
            Console.Error.WriteLine();
            return b.ToString().Trim();
        }

        static string Option(CliContext c, string key)
        {
            string v;
            return c.Options.TryGetValue(key, out v) ? v : null;
        }

        public int Run(CliContext c)
        {
            string what = c.Positional.Count > 0 ? c.Positional[0].ToLowerInvariant() : "";
            if (c.Options.ContainsKey("secret") || c.Options.ContainsKey("client-secret"))
            {
                c.Err.WriteLine("A secret on the command line can be read by other programs. Use --secret-stdin and give it on standard input.");
                return CliExit.Usage;
            }
            if (what == "status") return Status(c);
            if (what == "clear")
            {
                Automation.SignInStore().Clear();
                c.Out.WriteLine("The app sign-in is removed. A sign-in saved by Stay signed in is not touched.");
                return CliExit.Ok;
            }
            if (what == "app") return App(c);
            c.Err.WriteLine("Usage: PackVice " + Usage);
            return CliExit.Usage;
        }

        int App(CliContext c)
        {
            if (Policy.IsOn(PolicyNames.DisableAppSignIn) || SignInConfig.Disabled)
            {
                c.Err.WriteLine("Sign-in as an app is turned off by your organization.");
                return CliExit.SignIn;
            }
            AppSignInInfo i = new AppSignInInfo();
            i.Tenant = Option(c, "tenant");
            i.ClientId = Option(c, "client-id");
            bool secret = c.Options.ContainsKey("secret-stdin"), cert = c.Options.ContainsKey("cert");
            if (secret == cert)
            {
                c.Err.WriteLine("Give either --cert <thumbprint> or --secret-stdin.");
                return CliExit.Usage;
            }
            i.Method = secret ? AppSignInInfo.Secret : AppSignInInfo.Certificate;
            if (cert) i.Thumbprint = Option(c, "cert");
            else i.ClientSecret = "?";
            // Check the rest before the secret is asked for.
            string problem = i.Problem();
            if (problem == null && secret)
            {
                i.ClientSecret = ReadSecret();
                problem = i.Problem();
            }
            if (problem != null)
            {
                c.Err.WriteLine(problem);
                return CliExit.Usage;
            }
            // Saved only when it works.
            try { new AppCredential(i, Automation.Endpoint(), null, Automation.Clock).AccessToken(); }
            catch (GraphException ex)
            {
                c.Err.WriteLine(ex.Message + " Nothing was saved.");
                return CliExit.SignIn;
            }
            Automation.SignInStore().Save(i);
            PackVice.Usage.Count(UsageCounters.AppSignIn);
            c.Data["method"] = i.Method;
            c.Out.WriteLine("The app sign-in works and is saved for this Windows user.");
            return CliExit.Ok;
        }

        int Status(CliContext c)
        {
            Dictionary<string, object> app = new Dictionary<string, object>();
            app["allowed"] = !Policy.IsOn(PolicyNames.DisableAppSignIn);
            app["configured"] = false;
            try
            {
                AppSignInInfo i = Automation.SignInStore().Load();
                if (i == null) c.Out.WriteLine("App sign-in: not set up.");
                else
                {
                    app["configured"] = true;
                    app["tenant"] = i.Tenant;
                    app["clientId"] = i.ClientId;
                    app["method"] = i.Method;
                    c.Out.WriteLine("App sign-in: client " + i.ClientId + " in " + i.Tenant + " with a " + (i.Method == AppSignInInfo.Secret ? "client secret" : "certificate") + ".");
                    if (i.Method == AppSignInInfo.Certificate)
                    {
                        app["thumbprint"] = i.Thumbprint;
                        X509Certificate2 found = ClientAssertion.FindInStore(i.Thumbprint);
                        app["certificateFound"] = found != null;
                        if (found != null) app["certificateExpires"] = found.NotAfter.ToUniversalTime();
                        c.Out.WriteLine(found == null ? "The certificate was not found." : "The certificate is valid until " + found.NotAfter.ToString("yyyy-MM-dd") + ".");
                    }
                }
            }
            catch (GraphException ex)
            {
                app["problem"] = ex.Message;
                c.Out.WriteLine(ex.Message);
            }
            bool saved = false;
            string tenant = SignInConfig.CurrentTenant();
            AccountStore accounts = AccountStore.Default();
            saved = Guids.IsGuid(tenant) ? accounts.Exists(tenant) : accounts.LatestTenant() != null;
            c.Data["app"] = app;
            c.Data["savedUserSignIn"] = saved;
            c.Out.WriteLine(saved ? "A sign-in saved by Stay signed in is also there." : "No sign-in is saved by Stay signed in.");
            return CliExit.Ok;
        }
    }
}
