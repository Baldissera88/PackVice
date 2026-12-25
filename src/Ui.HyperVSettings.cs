namespace PackVice
{
    using System;
    using System.Drawing;
    using System.Windows.Forms;

    // Settings > Hyper-V: the virtual machine that tests run in.
    public sealed class HyperVSettings : ISettingsSection
    {
        public string Id { get { return "hyperv"; } }
        public string Title { get { return "Hyper-V"; } }
        public string Summary { get { return "The virtual machine that tests run in."; } }
        public string Keywords { get { return "hyper-v vm virtual machine checkpoint password test"; } }

        public Control Create(IAppHost host)
        {
            FieldGrid g = new FieldGrid();
            if (Policy.IsOn(PolicyNames.DisableHyperV))
            {
                g.Note("Hyper-V is turned off by your organization.");
                return g;
            }
            bool shot = host != null && host.IsShot;
            HyperVConfig c = HyperVConfig.FromSettings();
            if (shot)
            {
                c.Vm = "Win11-Test";
                c.Checkpoint = "Clean";
                c.User = "tester";
            }

            ComboBox vm = Editable(c.Vm);
            g.Add("VM", vm);
            ComboBox checkpoint = Editable(c.Checkpoint);
            g.Add("Checkpoint", checkpoint);
            TextBox user = Ui.Text(c.User);
            Label saved = LocalUi.Muted("");
            saved.Margin = new Padding(6, 7, 0, 0);
            Action showPassword = delegate { saved.Text = shot || HyperVPassword.Has() ? "A password is saved." : "No password yet."; };
            Button set = Ui.Button("Set password...", delegate
            {
                string password;
                if (!AskPassword(g.FindForm(), out password)) return;
                try
                {
                    HyperVPassword.Set(password);
                    showPassword();
                }
                catch (Exception ex) { if (host != null) host.Log("The password could not be saved: " + ex.Message); }
            });
            g.Add("User name", user);
            g.Add("Password", Ui.Row(set, saved));
            showPassword();
            CheckBox revert = Ui.Check("Revert to the checkpoint after the test", c.RevertAfter);
            g.Add(null, revert);

            Label result = LocalUi.Muted("");
            result.Visible = false;
            Button copy = null;
            string copyText = null;
            copy = Ui.Button("Copy the command", delegate { if (copyText != null) Menus.Copy(copyText); });
            copy.Visible = false;

            Action save = delegate
            {
                Settings.Set(PrefKeys.HyperVVm, Trimmed(vm.Text));
                Settings.Set(PrefKeys.HyperVCheckpoint, Trimmed(checkpoint.Text));
                Settings.Set(PrefKeys.HyperVUser, Trimmed(user.Text));
            };
            vm.TextChanged += delegate { save(); };
            checkpoint.TextChanged += delegate { save(); };
            user.TextChanged += delegate { save(); };
            revert.CheckedChanged += delegate { Settings.SetBool(PrefKeys.HyperVRevertAfter, revert.Checked); };

            Button check = null;
            check = Ui.Button("Check", delegate
            {
                HyperVConfig now = HyperVConfig.FromSettings();
                now.Vm = vm.Text.Trim();
                now.Checkpoint = checkpoint.Text.Trim();
                now.User = user.Text.Trim();
                check.Enabled = false;
                result.Text = "Checking...";
                result.Visible = true;
                Dlg.Work<HyperVInventory>(g, delegate { return HyperVReader.Read(now); }, delegate (HyperVInventory inv)
                {
                    check.Enabled = true;
                    Fill(vm, inv.Vms);
                    Fill(checkpoint, inv.Checkpoints);
                    HyperVStatus s = HyperVCheck.Evaluate(inv.Facts, now);
                    string text = HyperVCheck.Explain(s, HyperVReader.CurrentAccount(), out copyText);
                    if (s == HyperVStatus.Ready && !inv.Facts.Allowed)
                        text = "Windows asks for administrator rights when the test starts. The VM and checkpoint are checked then.";
                    result.Text = text;
                    copy.Visible = copyText != null;
                }, delegate (Exception ex)
                {
                    check.Enabled = true;
                    result.Text = ex.Message;
                });
            });
            g.Add(null, Ui.Row(check, copy));
            g.Full(result);
            g.Note("Make the VM with Windows, let the user be an administrator in it, and take a checkpoint of the clean state. The password is kept encrypted for your Windows account.");
            return g;
        }

        static string Trimmed(string s)
        {
            s = (s ?? "").Trim();
            return s.Length == 0 ? null : s;
        }

        static ComboBox Editable(string text)
        {
            ComboBox c = Ui.Combo();
            c.DropDownStyle = ComboBoxStyle.DropDown;
            c.Text = text ?? "";
            return c;
        }

        static void Fill(ComboBox c, System.Collections.Generic.List<string> items)
        {
            string keep = c.Text;
            c.Items.Clear();
            foreach (string s in items) c.Items.Add(s);
            c.Text = keep;
        }

        static bool AskPassword(IWin32Window owner, out string password)
        {
            password = null;
            using (Form f = Dlg.Make("Password of the VM user"))
            {
                FieldGrid g = new FieldGrid();
                TextBox box = Ui.Text("");
                box.UseSystemPasswordChar = true;
                g.Add("Password", box);
                g.Note("Leave it empty to remove the saved password.");
                Button ok = Ui.Primary("Save", delegate { f.DialogResult = DialogResult.OK; });
                Button cancel = Ui.Button("Cancel", delegate { f.DialogResult = DialogResult.Cancel; });
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                g.Full(Ui.Row(ok, cancel));
                Dlg.Fit(f, g, 380);
                if (f.ShowDialog(owner) != DialogResult.OK) return false;
                password = box.Text;
                return true;
            }
        }
    }
}
