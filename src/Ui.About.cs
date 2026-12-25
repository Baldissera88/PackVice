namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Drawing;
    using System.Text;
    using System.Windows.Forms;
    using Microsoft.Win32;

    // Facts about this installation, for About and for Copy details.
    public static class SysInfo
    {
        public static List<string[]> Details()
        {
            List<string[]> d = new List<string[]>();
            d.Add(new string[] { "Version", AppInfo.Version });
            d.Add(new string[] { "Developer", AppInfo.Developer });
            d.Add(new string[] { ".NET Framework", NetVersion() });
            d.Add(new string[] { "Windows", WindowsVersion() });
            d.Add(new string[] { "Process", (Environment.Is64BitProcess ? "64-bit" : "32-bit") + ", " + Environment.ProcessorCount + " logical processors" });
            d.Add(new string[] { "Computer", Environment.MachineName });
            d.Add(new string[] { "Program", AppInfo.Location });
            d.Add(new string[] { "Settings", Settings.Location });
            d.Add(new string[] { "Fonts", Fonts.UiName + ", " + Fonts.MonoName });
            return d;
        }

        public static string NetVersion()
        {
            try
            {
                using (RegistryKey hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = hk.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
                {
                    object v = k == null ? null : k.GetValue("Release");
                    if (v is int)
                    {
                        int r = (int)v;
                        string name = r >= 533320 ? "4.8.1" : r >= 528040 ? "4.8" : r >= 461808 ? "4.7.2" : r >= 461308 ? "4.7.1" : r >= 460798 ? "4.7" :
                            r >= 394802 ? "4.6.2" : r >= 394254 ? "4.6.1" : r >= 393295 ? "4.6" : r >= 379893 ? "4.5.2" : r >= 378675 ? "4.5.1" : "4.5";
                        return name + " (release " + r + ")";
                    }
                }
            }
            catch (Exception) { }
            return "CLR " + Environment.Version;
        }

        public static string WindowsVersion()
        {
            try
            {
                using (RegistryKey hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = hk.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (k != null)
                    {
                        string name = k.GetValue("ProductName") as string ?? "Windows";
                        string disp = k.GetValue("DisplayVersion") as string ?? k.GetValue("ReleaseId") as string ?? "";
                        string build = k.GetValue("CurrentBuild") as string ?? "";
                        object ubr = k.GetValue("UBR");
                        int b;
                        if (int.TryParse(build, out b) && b >= 22000 && name.StartsWith("Windows 10", StringComparison.Ordinal)) name = "Windows 11" + name.Substring(10);
                        string s = name;
                        if (disp.Length > 0) s += " " + disp;
                        if (build.Length > 0) s += " (build " + build + (ubr is int ? "." + ubr : "") + ")";
                        return s;
                    }
                }
            }
            catch (Exception) { }
            return Environment.OSVersion.VersionString;
        }
    }

    // The texts of the Help pages: what PackVice does, its keyboard shortcuts and its command line.
    public static class HelpTexts
    {
        public const string Blurb = "A packaging tool for Windows apps. Analyze installers, edit MSI tables and transforms, build MSI packages, turn scripts into EXE and MSI files, create .intunewin packages, test them in Windows Sandbox, compare and check MSI files, find apps with winget, build PSADT packages, keep a library of apps and publish them to Intune.";

        public const string Privacy = "Your files stay on this PC. PackVice reads and writes only the files you choose. It goes on the internet for updates, for winget lookups (GitHub and the winget CDN), for installer downloads (from the vendor's own https host, checked against the hash in the manifest), for the PSADT download, and for Publish to Intune after you sign in, including a search for groups when Look up groups is on. For updates, at every start and every 6 hours while it is open, it asks GitHub for the latest version, and when you select Install it downloads that version from GitHub and checks it against the checksums of the release. Anonymous usage data is off until you turn it on under Settings > Privacy: then, once a day, PackVice sends the version, the Windows build, which pages and features you used and the type of a crash to the author, and never paths, file names, app, tenant or group names, or names of computers, users or domains. Tokens for Intune are kept encrypted for your Windows account only.";

        public const string Licence = "PackVice is released under the Vice Tools License: free to use, also at work and for customers, but the code may not be copied or changed. Releases before 3.0.0 stay under the MIT license.";

        public const string Notes = "PSADT (PowerShell App Deployment Toolkit) is downloaded only when you ask for it. It is released under LGPL-3.0 by its authors. Winget manifests come from the microsoft/winget-pkgs repository and are released under the MIT license. Windows Sandbox and winget are parts of Windows.";

        public const string ShellMenuWindows11 = "On Windows 11 the PackVice menu is under Show more options: right-click the file and choose it, or select the file and press Shift+F10.";

        public const string ShellMenu = "Right-click an MSI, MST, EXE, script, .intunewin file or folder in File Explorer and open PackVice to see what you can do with it. The installer adds the menu; the portable PackVice adds it under Settings > File Explorer. " + ShellMenuWindows11;

        public static readonly string[][] Shortcuts =
        {
            new string[] { "Ctrl+K", "The command palette: find a page, an action, a recent file or a setting by typing" },
            new string[] { "Ctrl+O", "Open a file or folder. PackVice picks the page from the file type" },
            new string[] { "Alt+1 to Alt+9", "Go to the first nine pages of the sidebar" },
            new string[] { "Alt+Left / Alt+Right", "Back and Forward through the pages you visited" },
            new string[] { "Ctrl+B", "Fold or unfold the sidebar" },
            new string[] { "Ctrl+J", "Open or close the Activity panel" },
            new string[] { "Ctrl+,", "Settings" },
            new string[] { "Ctrl+S", "Save, on the pages that save: the MSI editor and the Intune package page" },
            new string[] { "F1", "The Help menu" },
            new string[] { "Esc", "Close the palette or a window" }
        };

        // Every way to start PackVice.
        public static readonly string[][] CommandLine =
        {
            new string[] { "PackVice.exe", "Start on Home, or on the page you used last" },
            new string[] { "PackVice.exe <file or folder>", "Open it on the right page: .msi and .mst on the MSI editor, .intunewin on Intune package, a script on Script, .pvproj on Build MSI, .pvapp on Library, anything else on Analyze" },
            new string[] { "--page <id>", "Open a page: home, library, analyze, installed-apps, winget, msi-editor, msi-compare, build-msi, script, exe-resources, psadt, sign, intune-package, sandbox, publish, settings" },
            new string[] { "--to <id> <file or folder>", "Open it on that page. When the page cannot take it, the usual page opens it" },
            new string[] { "--compare <a.msi> <b.msi>", "Compare and check with two files" },
            new string[] { "--check <file.msi>", "Compare and check, on the Checks tab" },
            new string[] { "--theme <name>", "Use this theme for this run only: Light, Dark, Vice, Terminal, Amber or Synthwave. System follows Windows" },
            new string[] { "--fold", "Start with the sidebar folded (this run only)" },
            new string[] { "--size WxH", "The size of the window, for example 1400x900" },
            new string[] { "--", "The rest are file names, also one that starts with --" },
            new string[] { "--shot <file.png> [--size WxH] [--scale <n>] [--update <state>]", "Save a picture of the window with made-up data and exit. Nothing is saved in this run" },
            new string[] { "Example", "PackVice.exe \"C:\\Packages\\Example Notes.msi\" --theme vice" }
        };
    }

    // About PackVice, Keyboard shortcuts and Command line: pages with cards, opened from the Help menu.
    public sealed class AboutForm : PageForm
    {
        public const string AboutPart = "about", ShortcutsPart = "shortcuts", CommandLinePart = "commandline";
        public event Action<UpdateInfo> InstallRequested;
        public event EventHandler WhatsNewRequested;
        readonly KeyTable cli;
        SettingRow rowUpdate;
        FlatButton bUpdate;
        UpdateInfo update;

        public static string TitleFor(string part)
        {
            return part == CommandLinePart ? "Command line" : part == ShortcutsPart ? "Keyboard shortcuts" : "About PackVice";
        }

        public AboutForm(Theme t, string part, UpdateInfo known) : base(TitleFor(part), t)
        {
            update = known;
            if (part == CommandLinePart)
            {
                Add(new SectionTitle("Command line"));
                cli = new KeyTable(true, HelpTexts.CommandLine);
                Add(cli);
                Add(new SettingRow(Glyph.File, "Right-click menu", HelpTexts.ShellMenu, null));
                Add(new SettingRow(Glyph.Info, "Spaces and unknown options", "Quote a path that has spaces. PackVice ignores an option it does not know and says so in the Activity panel. Several windows can run at once.", null));
            }
            else if (part == ShortcutsPart)
            {
                Add(new SectionTitle("Keyboard shortcuts"));
                Add(new KeyTable(false, HelpTexts.Shortcuts));
            }
            else BuildAbout();
            if (part == ShortcutsPart) return;

            FlatButton bCopy = new FlatButton("Copy details", Glyph.Copy);
            bCopy.Outline = true;
            bCopy.Dock = DockStyle.Left;
            bCopy.ApplyTheme(t);
            bCopy.Click += Safe.Wrap(delegate
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("PackVice ").Append(AppInfo.Version).Append(" (built ").Append(AppInfo.BuildDate).Append(") by ").Append(AppInfo.Developer).Append("\r\n");
                foreach (string[] kv in SysInfo.Details()) sb.Append(kv[0]).Append(": ").Append(kv[1]).Append("\r\n");
                if (cli != null) sb.Append("\r\n").Append(cli.AsText());
                bCopy.Text = Menus.Copy(sb.ToString()) ? "Copied" : "Clipboard busy";
            });
            footer.Controls.Add(bCopy);
        }

        void BuildAbout()
        {
            AboutHero hero = new AboutHero();
            hero.Version = "Version " + AppInfo.Version;
            hero.Detail = "Built " + AppInfo.BuildDate;
            hero.Developer = AppInfo.Developer;
            hero.Blurb = HelpTexts.Blurb;
            hero.License = "Vice Tools License  \u00b7  Part of the Vice tools, with LogVice, TrackVice and PolicyVice";
            Add(hero);

            Add(new SectionTitle("Privacy"));
            Add(new SettingRow(Glyph.Shield, "Your files stay where they are", HelpTexts.Privacy, null));

            Add(new SectionTitle("License"));
            FlatButton bLicense = SmallButton("Open", delegate { try { Process.Start(AppInfo.Repo + "/blob/main/LICENSE"); } catch (Exception) { Safe.Say("Could not open the license"); } });
            Add(new SettingRow(Glyph.File, "Vice Tools License", HelpTexts.Licence, bLicense));
            Add(new SettingRow(Glyph.Info, "Other software", HelpTexts.Notes, null));

            Add(new SectionTitle("Updates"));
            bUpdate = SmallButton("Check now", delegate { UpdateClicked(); });
            rowUpdate = new SettingRow(Glyph.Live, "Updates", "Releases are published on GitHub: " + Updates.ReleasesUrl, bUpdate);
            Add(rowUpdate);
            FlatButton bNotes = SmallButton("Show", delegate { if (WhatsNewRequested != null) WhatsNewRequested(this, EventArgs.Empty); });
            Add(new SettingRow(Glyph.Text, "What's new", "Read what changed in this version and the ones before it.", bNotes));
            FlatButton bPage = SmallButton("Open", delegate { try { Process.Start(Updates.ReleasesUrl); } catch (Exception) { Safe.Say("Could not open " + Updates.ReleasesUrl); } });
            Add(new SettingRow(Glyph.Github, "PackVice on GitHub", "The releases, the source and the issues.", bPage));
            if (update != null) ShowUpdate(update);
        }

        void UpdateClicked()
        {
            if (update != null && update.Newer)
            {
                if (update.CanInstall && InstallRequested != null) InstallRequested(update);
                else try { Process.Start(update.Url); } catch (Exception) { }
                return;
            }
            bUpdate.Enabled = false;
            SetUpdateText("Checking GitHub\u2026", "Checking\u2026");
            Updates.CheckAsync(delegate (UpdateInfo r)
            {
                if (IsDisposed || !IsHandleCreated) return;
                try { BeginInvoke((Action)delegate { bUpdate.Enabled = true; ShowUpdate(r); if (UpdatesUi.Checked != null) UpdatesUi.Checked(r); }); } catch (InvalidOperationException) { }
            }, true);
        }

        public void ShowUpdate(UpdateInfo r)
        {
            update = r;
            if (r == null || rowUpdate == null) return;
            if (r.Error != null) SetUpdateText(UpdatesUi.FailedText(r, " Releases are published on " + Updates.ReleasesUrl), "Check now");
            else if (r.Newer) SetUpdateText("PackVice " + r.Latest + " is available. You have " + AppInfo.Version + ". " + (r.CanInstall ? "Install downloads it from GitHub, checks it against the release's checksum and installs it. PackVice then opens again with the file you had open." : "Download opens the release page."), (r.CanInstall ? "Install " : "Download ") + r.Latest);
            else SetUpdateText("You have the latest version, " + AppInfo.Version + ".", "Check now");
        }

        void SetUpdateText(string desc, string button)
        {
            rowUpdate.Desc = desc;
            bUpdate.Text = button;
            bUpdate.Compact = true;
            bUpdate.AutoWidth();
            bUpdate.Width += Dpi.S(8);
            rowUpdate.PerformLayout();
            Relayout();
            rowUpdate.Invalidate();
        }
    }

    // The Help menu and the pages under it.
    public sealed partial class MainForm
    {
        public const string GuideUrl = AppInfo.Repo + "/blob/main/docs/GUIDE.md";

        void ShowHelpMenu()
        {
            Rectangle r = sidebar.BoundsOf(ShellSidebar.HelpId);
            ContextMenuStrip m = Menus.New(theme);
            Menus.Add(m, "Guide", delegate { OpenLink(GuideUrl); });
            Menus.Add(m, "Keyboard shortcuts", delegate { ShowAbout(AboutForm.ShortcutsPart); });
            Menus.Add(m, "What's new", delegate { ShowAllNotes(); });
            Menus.Separator(m);
            string why = FeedbackBlocked();
            ToolStripMenuItem report = Menus.Add(m, "Report a problem", delegate { OpenProblem(); });
            ToolStripMenuItem feature = Menus.Add(m, "Suggest a feature", delegate { OpenFeature(); });
            if (why != null)
            {
                report.Enabled = feature.Enabled = false;
                report.ToolTipText = feature.ToolTipText = why;
            }
            Menus.Add(m, "Usage data", delegate { ShowUsage(); });
            string blocked = Updates.Blocked;
            ToolStripMenuItem check = Menus.Add(m, "Check for updates", delegate { CheckForUpdates(); });
            if (blocked != null)
            {
                check.Enabled = false;
                check.ToolTipText = blocked;
            }
            Menus.Separator(m);
            Menus.Add(m, "About " + AppInfo.Name, delegate { ShowAbout(AboutForm.AboutPart); });
            m.Show(sidebar, new Point(r.Right + Dpi.S(4), Math.Max(0, r.Bottom - m.PreferredSize.Height)));
        }

        void OpenLink(string url)
        {
            try { Process.Start(url); }
            catch (Exception) { Note("Could not open " + url); }
        }

        AboutForm MakeAbout(string part)
        {
            AboutForm f = new AboutForm(theme, part, pendingUpdate);
            f.InstallRequested += delegate (UpdateInfo u) { f.Close(); InstallUpdate(u); };
            f.WhatsNewRequested += delegate { ShowAllNotes(); };
            return f;
        }

        void ShowAbout(string part)
        {
            using (AboutForm f = MakeAbout(part)) f.ShowDialog(this);
        }

        // ---------- what's new ----------

        string notesSince;

        // At the start: after an upgrade, Home says what changed.
        void CheckUpgraded()
        {
            string last = Settings.Get(PrefKeys.LastVersion);
            if (IsShot) return;
            bool known = !string.IsNullOrEmpty(last) || Settings.Get(PrefKeys.WelcomeSeen) != null || RecentFiles.List().Count > 0;
            if (last != AppInfo.Version) Settings.Set(PrefKeys.LastVersion, AppInfo.Version);
            if (!known || last == AppInfo.Version) return;
            if (!string.IsNullOrEmpty(last) && !Updates.IsNewer(AppInfo.Version, last)) return;
            notesSince = string.IsNullOrEmpty(last) ? null : last;
            UpgradeMessage = AppInfo.Name + " was updated to " + AppInfo.Version + (notesSince != null ? " from " + notesSince : "") + ".";
        }

        // Set when this start follows an upgrade. Home shows it with a button for What's new.
        public string UpgradeMessage;

        void ShowWhatsNew()
        {
            UpgradeMessage = null;
            string md = notesSince != null ? ReleaseNotes.Sections(ReleaseNotes.Changelog, notesSince, AppInfo.Version) : ReleaseNotes.Section(ReleaseNotes.Changelog, AppInfo.Version);
            ShowNotes("What's new", "What's new in " + AppInfo.Name + " " + AppInfo.Version, notesSince != null ? "Everything that changed since " + notesSince + "." : "", md);
        }

        void ShowAllNotes()
        {
            Telemetry.Count("whatsnew_open");
            ShowNotes("What's new", "What's new in " + AppInfo.Name, "You have " + AppInfo.Version + ". The newest versions are listed first.", ReleaseNotes.Sections(ReleaseNotes.Changelog, null, AppInfo.Version));
        }

        void ShowNotes(string caption, string title, string text, string md)
        {
            using (NotesForm f = new NotesForm(theme, caption, title, text, md))
            {
                f.AddButton("Full changelog", DialogResult.Retry, false);
                if (f.ShowDialog(this) == DialogResult.Retry) OpenLink(ReleaseNotes.ChangelogUrl);
            }
        }

        // ---------- updates and usage data ----------

        // Help > Check for updates: asks GitHub now and says what it found.
        void CheckForUpdates()
        {
            string blocked = Updates.Blocked;
            if (blocked != null) { Note(blocked); return; }
            Note("Checking GitHub for updates\u2026");
            Updates.CheckAsync(delegate (UpdateInfo r)
            {
                SafeInvoke(delegate
                {
                    if (UpdatesUi.Checked != null) UpdatesUi.Checked(r);
                    if (r.Error != null) { Note(r.Error); return; }
                    UpdatesUi.Last = r;
                    if (r.Newer) { UpdateFound(r); Note("PackVice " + r.Latest + " is out. You have " + AppInfo.Version + "."); }
                    else Note("You have the latest version, " + AppInfo.Version + ".");
                });
            }, true);
        }

        // Help > Usage data: what it is, the choice, and the exact text of the next message.
        void ShowUsage()
        {
            Telemetry.Count("usage_preview");
            using (UsageForm f = new UsageForm(theme, Telemetry.Data, Telemetry.ShotDemo ? UsageData.SampleId : null)) f.ShowDialog(this);
        }
    }
}
