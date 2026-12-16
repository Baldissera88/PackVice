namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Windows.Forms;

    // The first start: three steps in one window. What PackVice does, a theme, and the question about anonymous usage data.
    // Nothing is chosen for the user: usage data stays off until the button is pressed.
    public sealed class WelcomeForm : PageForm
    {
        public const int Steps = 3;

        readonly FlatButton bNext, bBack;
        readonly bool askUsage;
        int step;
        string themeName;
        // Raised when a theme is picked, so the main window changes at once.
        public event Action<string> ThemePicked;
        // The answer to the usage data question. Answered is false when it was not asked or the window was skipped.
        public bool Answered, UsageOn;

        // startTheme: the theme in use. askUsage: this build has usage data, nobody decided yet and this device may send.
        public WelcomeForm(Theme t, string startTheme, bool askUsage) : base("Welcome to " + AppInfo.Name, t)
        {
            this.askUsage = askUsage;
            themeName = startTheme;
            Size = new Size(Dpi.S(760), Dpi.S(640));
            CloseAs("Skip", false);
            bNext = Footer("Next", true, delegate { Advance(1); });
            bBack = Footer("Back", false, delegate { Advance(-1); });
            Show(0);
        }

        int Count
        {
            get { return askUsage ? Steps : Steps - 1; }
        }

        void Advance(int by)
        {
            int next = step + by;
            if (next < 0) return;
            if (next >= Count) { DialogResult = DialogResult.OK; Close(); return; }
            Show(next);
        }

        void Show(int n)
        {
            step = n;
            ClearItems();
            Add(new SectionTitle("Step " + (n + 1) + " of " + Count));
            if (n == 0) StepWhat();
            else if (n == 1) StepTheme();
            else StepUsage();
            bBack.Visible = n > 0;
            bNext.Text = n == Count - 1 ? "Start" : "Next";
            bNext.AutoWidth();
            bNext.Width = Math.Max(bNext.Width + Dpi.S(8), Dpi.S(96));
            Relayout();
        }

        void StepWhat()
        {
            Add(new SettingRow(Glyph.Package, "Welcome to " + AppInfo.Name, "A packaging tool for Windows apps. It sits in four groups in the sidebar. You can reach every page with Ctrl+K.", null));
            Add(new SettingRow(Glyph.Home, "Start", "Home, and your Library of apps with their versions.", null));
            Add(new SettingRow(Glyph.Search, "Inspect", "Analyze an installer, list installed apps, look up winget packages, edit MSI tables, compare and check MSI files.", null));
            Add(new SettingRow(Glyph.Build, "Build", "Build an MSI, turn a script into EXE or MSI, change EXE version and icon, make a PSADT package, sign files.", null));
            Add(new SettingRow(Glyph.Cloud, "Intune", "Create .intunewin files, test them in Windows Sandbox and publish them to Intune.", null));
            Add(new SettingRow(Glyph.Open, "Drop a file anywhere", "PackVice opens an MSI, EXE, script, .intunewin file or folder on the page that fits it.", null));
        }

        void StepTheme()
        {
            Add(new SettingRow(Glyph.Palette, "Pick a theme", "You can change it later with the theme button in the top bar, or in Settings.", null));
            ThemePicker picker = new ThemePicker(Palettes.Choices);
            picker.SelectedName = themeName;
            picker.Changed += delegate
            {
                themeName = picker.SelectedName;
                if (ThemePicked != null) ThemePicked(themeName);
            };
            SettingRow row = new SettingRow(Glyph.Moon, "Theme", "", picker);
            row.WrapAccessory = true;
            Add(row);
        }

        void StepUsage()
        {
            Add(new SettingRow(Glyph.Shield, UsageText.Title, UsageText.Why, null));
            Add(new SettingRow(Glyph.Info, "What is sent", UsageText.What + " " + UsageText.Off, null));
            UsagePrompt p = new UsagePrompt();
            p.TurnedOn += delegate { Answered = true; UsageOn = true; bNext.PerformClick(); };
            p.Declined += delegate { Answered = true; UsageOn = false; bNext.PerformClick(); };
            p.WhatRequested += delegate
            {
                using (UsageForm f = new UsageForm(theme, Telemetry.Data, Telemetry.ShotDemo ? UsageData.SampleId : null)) f.ShowDialog(this);
            };
            Add(p);
        }

        // For screenshots: go straight to a step.
        public void ShowStep(int n)
        {
            if (n >= 0 && n < Count) Show(n);
        }
    }
}
