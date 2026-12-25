namespace PackVice
{
    using System;
    using System.Threading.Tasks;
    using System.Windows.Forms;

    // Settings > Automation: the app sign-in for scheduled and command line use.
    public sealed class AutomationSettings : ISettingsSection
    {
        public string Id { get { return "automation"; } }
        public string Title { get { return "Automation"; } }
        public string Summary { get { return "Sign-in for scheduled and command line use."; } }
        public string Keywords { get { return "automation command line app sign-in secret certificate schedule update watch hash"; } }

        public Control Create(IAppHost host)
        {
            bool shot = host != null && host.IsShot;
            bool off = Policy.IsOn(PolicyNames.DisableAppSignIn) || Policy.IsOn(PolicyNames.DisableGraphSignIn);
            FieldGrid g = new FieldGrid();
            g.Heading("App sign-in");
            g.Note("Lets PackVice.com publish when nobody is there. The app registration needs the application permissions "
                + AppCredential.Permissions + ", with admin consent. What is saved here is encrypted for your Windows user.");

            TextBox tenant = Ui.Text("");
            g.Add("Tenant ID or domain", tenant);
            TextBox client = Ui.Text("");
            g.Add("Client ID", client);
            ComboBox method = Ui.Combo("Certificate", "Client secret");
            g.Add("Proves itself with", method);
            TextBox thumb = Ui.Text("");
            g.Add("Certificate thumbprint", thumb);
            TextBox secret = Ui.Text("");
            secret.UseSystemPasswordChar = true;
            g.Add("Client secret", secret);
            Label state = LocalUi.Muted("No app sign-in is saved.");
            Button save = null, clear = null;

            Action methodChanged = delegate
            {
                thumb.Enabled = !off && method.SelectedIndex == 0;
                secret.Enabled = !off && method.SelectedIndex == 1;
            };
            method.SelectedIndexChanged += delegate { methodChanged(); };
            Action show = delegate
            {
                AppSignInInfo i = null;
                string problem = null;
                try { if (!shot) i = Automation.SignInStore().Load(); }
                catch (Exception ex) { problem = ex.Message; }
                if (shot)
                {
                    i = new AppSignInInfo();
                    i.Tenant = "example.onmicrosoft.com";
                    i.ClientId = "11111111-2222-3333-4444-555555555555";
                    i.Method = AppSignInInfo.Certificate;
                    i.Thumbprint = "0123456789ABCDEF0123456789ABCDEF01234567";
                }
                if (i != null)
                {
                    tenant.Text = i.Tenant;
                    client.Text = i.ClientId;
                    method.SelectedIndex = i.Method == AppSignInInfo.Secret ? 1 : 0;
                    thumb.Text = i.Thumbprint ?? "";
                }
                state.Text = problem ?? (i == null ? "No app sign-in is saved."
                    : "An app sign-in is saved." + (i.Method == AppSignInInfo.Secret ? " The secret is not shown; leave the box empty to keep it." : ""));
                clear.Enabled = !shot && (i != null || problem != null);
                methodChanged();
            };

            save = Ui.Button("Test and save", delegate
            {
                if (shot) return;
                AppSignInInfo i = new AppSignInInfo();
                i.Tenant = tenant.Text.Trim();
                i.ClientId = client.Text.Trim();
                i.Method = method.SelectedIndex == 1 ? AppSignInInfo.Secret : AppSignInInfo.Certificate;
                if (i.Method == AppSignInInfo.Certificate) i.Thumbprint = thumb.Text;
                else
                {
                    i.ClientSecret = secret.Text.Trim();
                    if (i.ClientSecret.Length == 0)
                    {
                        // The saved secret belongs to the saved app.
                        try
                        {
                            AppSignInInfo old = Automation.SignInStore().Load();
                            if (old != null && string.Equals(old.ClientId, Guids.Clean(i.ClientId), StringComparison.OrdinalIgnoreCase)) i.ClientSecret = old.ClientSecret;
                        }
                        catch (Exception) { }
                    }
                }
                string problem = i.Problem();
                if (problem != null) { state.Text = problem; return; }
                save.Enabled = false;
                state.Text = "Signing in...";
                TaskScheduler ui = TaskScheduler.FromCurrentSynchronizationContext();
                Task.Factory.StartNew(delegate
                {
                    new AppCredential(i, Automation.Endpoint(), null, Automation.Clock).AccessToken();
                    Automation.SignInStore().Save(i);
                }).ContinueWith(delegate (Task t)
                {
                    if (state.IsDisposed) return;
                    save.Enabled = true;
                    if (t.IsFaulted)
                    {
                        state.Text = t.Exception.GetBaseException().Message + " Nothing was saved.";
                        return;
                    }
                    secret.Text = "";
                    Usage.Count(UsageCounters.AppSignIn);
                    show();
                    state.Text = "The app sign-in works and is saved.";
                }, ui);
            });
            clear = Ui.Button("Remove", delegate
            {
                if (shot) return;
                try
                {
                    Automation.SignInStore().Clear();
                    tenant.Text = client.Text = thumb.Text = secret.Text = "";
                    show();
                }
                catch (Exception ex) { state.Text = ex.Message; }
            });
            g.Add(null, Ui.Row(save, clear));
            g.Full(state);
            if (off) g.Note("Sign-in as an app is turned off by your organization.");

            g.Heading("Update watch");
            bool forced = Policy.IsOn(PolicyNames.AllowUnhashedDownloads);
            CheckBox unhashed = Ui.Check("Allow downloads without a hash", forced || Settings.GetBool(PrefKeys.WatchAllowUnhashed, false));
            unhashed.Enabled = !forced;
            unhashed.CheckedChanged += delegate { Settings.SetBool(PrefKeys.WatchAllowUnhashed, unhashed.Checked); };
            g.Add(null, unhashed);
            g.Note(forced ? "Your organization allows this." : "Off: a new version is only used when its source gives a SHA256 that the download matches. Some GitHub releases have none.");
            g.Note("Command line: PackVice help lists the commands, among them signin app, package, publish and watch.");

            tenant.Enabled = client.Enabled = method.Enabled = save.Enabled = !off;
            show();
            return g;
        }
    }
}
