namespace PackVice
{
    using System;
    using System.Diagnostics;
    using System.Threading;
    using System.Windows.Forms;
    using Vice.Shared;

    // The version chip and the update bar on Home: PackVice's side of src/VersionCard.cs and src/Ui.VersionCard.cs.
    public sealed partial class MainForm
    {
        VersionCardDriver versionDriver;

        // One model for the window.
        VersionCardDriver VersionDriver
        {
            get
            {
                if (versionDriver != null) return versionDriver;
                versionDriver = new VersionCardDriver(new CardHost(this), this);
                if (IsShot) VersionHost.Shot(versionDriver.Model, options.UpdateState, AppInfo.Version, DateTime.Now);
                FormClosed += delegate { versionDriver.Dispose(); };
                UpdatesUi.Checked = delegate (UpdateInfo r)
                {
                    // A check from About, Settings or Help counts as much as one of the window's own: Update then uses it.
                    if (r != null && r.Error == null) UpdateFound(r);
                    versionDriver.Model.Learned(VersionHost.ToCard(r));
                    PlanRetry(r);
                };
                UpdatesUi.SettingChanged = delegate { versionDriver.Model.Refresh(); };
                return versionDriver;
            }
        }

        // The chip and the bar of Home show the one model of the window.
        VersionChip IHomeHost.NewVersionChip()
        {
            VersionChip c = new VersionChip(VersionDriver.Model);
            c.Font = Fonts.Small;
            c.UiScale = Dpi.Scale;
            c.Animate = !IsShot;
            c.Activated += delegate { ShowPage(PageIds.Settings, PlaceState.Make("section", SettingsCatalog.Updates), true, null); };
            return c;
        }

        VersionBar IHomeHost.NewVersionBar()
        {
            VersionBar b = new VersionBar(VersionDriver.Model);
            b.Font = Fonts.Ui;
            b.UiScale = Dpi.Scale;
            return b;
        }

        // The check at once when the window is shown, then every 6 hours. Not in a picture: it shows its made-up state.
        void OpenVersionCard()
        {
            if (IsShot) return;
            VersionDriver.Open();
        }

        const string DismissedKey = "UpdateBarDismissed";
        // When GitHub asked PackVice to wait, one check comes at the time it gave, as the chip says ("It checks again after
        // 10:42"), instead of only at the next 6-hour check.
        System.Windows.Forms.Timer retryTimer;

        void PlanRetry(UpdateInfo r)
        {
            if (r == null || !r.Wait || IsShot || versionDriver == null) return;
            TimeSpan wait = r.RetryUtc - DateTime.UtcNow;
            if (wait > UpdateReasons.LongestWait) return;
            if (wait < TimeSpan.FromSeconds(5)) wait = TimeSpan.FromSeconds(5);
            if (retryTimer == null)
            {
                retryTimer = new System.Windows.Forms.Timer();
                retryTimer.Tick += Safe.Wrap(delegate
                {
                    retryTimer.Stop();
                    if (versionDriver != null && Updates.Enabled && !installingUpdate) versionDriver.Model.CheckNow();
                });
            }
            retryTimer.Stop();
            // Plus a few seconds, so the check comes after GitHub's time, not just before it.
            retryTimer.Interval = (int)Math.Min(int.MaxValue, wait.TotalMilliseconds + 3000);
            retryTimer.Start();
        }


        sealed class CardHost : IVersionHost
        {
            readonly MainForm f;
            bool? msi;

            public CardHost(MainForm f) { this.f = f; }

            public string Product { get { return AppInfo.Name; } }
            public string Version { get { return AppInfo.Version; } }
            public string BuildDate { get { return VersionHost.BuildText(AppInfo.BuildDate); } }

            public bool IsMsi
            {
                get
                {
                    if (f.IsShot) return true;
                    if (!msi.HasValue) msi = Updates.IsInstalled;
                    return msi.Value;
                }
            }

            public VersionCardColors Colors
            {
                get
                {
                    Theme t = f.theme ?? Theme.Light();
                    VersionCardColors c = new VersionCardColors();
                    c.Back = t.Bg.ToArgb();
                    c.Card = t.Card.ToArgb();
                    c.Line = t.Stroke.ToArgb();
                    c.Text = t.Text.ToArgb();
                    c.Text2 = t.Text2.ToArgb();
                    c.Accent = t.Accent.ToArgb();
                    c.OnAccent = t.OnAccent.ToArgb();
                    c.Hover = t.Hover.ToArgb();
                    c.Ok = t.OkFg.ToArgb();
                    c.Warn = t.WarnFg.ToArgb();
                    c.Err = t.ErrFg.ToArgb();
                    return c;
                }
            }

            // Every reason of the gate except the policy, which the card says by itself.
            public string Quiet { get { return UpdateGate.ForThisDevice(f.IsShot, true); } }

            public bool PolicyOff { get { return Updates.BlockedByPolicy; } }

            // PackVice has one policy value for both: DisableUpdateCheck. A picture can show the bar without Update.
            public bool InstallOff { get { return f.IsShot && f.options.UpdateState == "noinstall"; } }

            public bool CheckOn { get { return Updates.Enabled; } }

            // The newest version whose bar was closed. A picture never reads or writes it.
            string shotDismissed;
            public string DismissedVersion
            {
                get { return f.IsShot ? shotDismissed : Settings.Get(DismissedKey); }
                set
                {
                    if (f.IsShot) shotDismissed = value;
                    else Settings.Set(DismissedKey, value ?? "");
                }
            }

            public void CheckNow(Action<VersionCheck> done)
            {
                // While an install runs, the answer that started it stays.
                if (f.installingUpdate && UpdatesUi.Last != null) { done(VersionHost.ToCard(UpdatesUi.Last)); return; }
                Updates.CheckAsync(delegate (UpdateInfo r)
                {
                    f.SafeInvoke(delegate { f.UpdateFound(r); f.PlanRetry(r); });
                    done(VersionHost.ToCard(r));
                }, f.versionDriver != null && f.versionDriver.Model.Manual);
            }

            // Looks at the release again, then installs what it found, as Install in the Activity panel does. InstallUpdate
            // opens the release page when the files cannot be installed, and says why when an update cannot start now.
            public void Install(VersionCheck shown, Action<VersionCheck> resolved)
            {
                UpdateInfo old = f.pendingUpdate ?? UpdatesUi.Last;
                Thread th = new Thread(delegate ()
                {
                    UpdateInfo fresh = null;
                    try { fresh = Updates.Check(true); }
                    catch (Exception) { fresh = null; }
                    UpdateInfo go = VersionHost.PickForInstall(old, fresh);
                    resolved(fresh != null && fresh.Error == null ? VersionHost.ToCard(fresh) : null);
                    f.SafeInvoke(delegate
                    {
                        if (fresh != null && fresh.Error == null) f.UpdateFound(fresh);
                        if (go == null && (fresh == null || fresh.Error != null))
                        {
                            f.Log("Update: " + (fresh != null ? fresh.Error : "GitHub could not be reached.") + " Try again later.");
                            return;
                        }
                        if (go == null)
                        {
                            f.pendingUpdate = null;
                            if (f.updateNote != null) f.updateNote.Visible = false;
                            return;
                        }
                        f.InstallUpdate(go);
                    });
                });
                th.IsBackground = true;
                th.Start();
            }

            public void WhatsNew()
            {
                UpdateInfo r = f.pendingUpdate ?? UpdatesUi.Last;
                if (r != null && r.Newer && !string.IsNullOrEmpty(r.Notes))
                {
                    using (NotesForm d = new NotesForm(f.theme, "What's new", "What's new in PackVice " + r.Latest, "You have " + AppInfo.Version + ".", r.Notes))
                    {
                        d.AddButton("Release page", DialogResult.Retry, false);
                        if (d.ShowDialog(f) == DialogResult.Retry) UpdatesUi.OpenUrl(r.Url);
                    }
                    return;
                }
                if (r != null && r.Newer) { UpdatesUi.OpenUrl(r.Url); return; }
                f.ShowAllNotes();
            }
        }
    }
}
