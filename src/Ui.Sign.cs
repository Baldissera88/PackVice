using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace PackVice
{
    public class SignPage : ToolPage
    {
        readonly ListBox files = new ListBox();
        readonly ComboBox certs = new ComboBox();
        readonly TextBox pfx = Ui.Text("");
        readonly TextBox password = Ui.Text("");
        readonly TextBox timestamp = Ui.Text(Settings.Get("TimestampUrl", "http://timestamp.digicert.com"));
        TextBox result { get { return resultPanel.Box; } }

        public override string Id { get { return PageIds.Sign; } }
        public override string Title { get { return "Sign"; } }
        public override string Hint { get { return "Sign EXE, DLL, MSI, MSIX and script files with your code signing certificate, and check signatures."; } }

        readonly CodePanel resultPanel = new CodePanel();

        public SignPage()
        {
            AddHeadButton(Parts.Head("Sign", Glyph.Shield, delegate { Sign(); }));
            AddHeadButton(Parts.Side("Check signatures", Glyph.Check, delegate { Verify(); }));

            PageStack stack = new PageStack();
            files.Height = Dpi.S(110);
            files.IntegralHeight = false;
            files.SelectionMode = SelectionMode.MultiExtended;
            Control fileButtons = Parts.Wrap(
                Parts.Side("Add files...", Glyph.Plus, delegate { AddFiles(); }),
                Parts.Side("Remove", Glyph.Trash, delegate { List<object> sel = new List<object>(); foreach (object o in files.SelectedItems) sel.Add(o); foreach (object o in sel) files.Items.Remove(o); }));
            stack.Add(Parts.CardOf("Files", files, fileButtons));

            FieldGrid g = Parts.Grid();
            certs.DropDownStyle = ComboBoxStyle.DropDownList;
            g.Add("From the store", certs, Ui.Button("Refresh", delegate { LoadCerts(); }));
            g.Add("Or a .pfx file", pfx, Ui.BrowseFile(pfx, "Certificates (*.pfx;*.p12)|*.pfx;*.p12", false));
            password.UseSystemPasswordChar = true;
            g.Add("PFX password", password);
            g.Add("Timestamp server", timestamp);
            g.Note("A timestamp keeps the signature valid after the certificate expires. Leave it empty to sign without one.");
            stack.Add(new Card("Certificate", g));

            resultPanel.Height = Dpi.S(190);
            stack.Add(new Card("Result", resultPanel));
            Body.Controls.Add(stack);
            VisibleChanged += delegate { if (Visible && certs.Items.Count == 0) LoadCerts(); };
        }

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            l.Add(new PageCommand("Sign the files", "Sign the files in the list", delegate { Sign(); }));
            l.Add(new PageCommand("Check signatures", "Check the files in the list", delegate { Verify(); }));
            l.Add(new PageCommand("Add files to sign", "Choose files to add", delegate { AddFiles(); }));
            return l;
        }

        public override void Shot(ShotRequest r)
        {
            files.Items.Clear();
            files.Items.Add(@"C:\Packages\Example Notes\notes.exe");
            files.Items.Add(@"C:\Packages\Example Notes 4.2.1.msi");
            result.Text = "notes.exe: Valid, signed by Example Software, timestamped\r\nExample Notes 4.2.1.msi: NotSigned\r\n";
            if (r != null && r.Select == "busy")
            {
                result.Text = "";
                ShotBusy(HeadButton("Sign"), "Signing 2 files", -1);
            }
            else if (r != null && r.Select == "done")
            {
                result.Text = "notes.exe: Signed, timestamped\r\nExample Notes 4.2.1.msi: Signed, timestamped\r\n";
                ShowDone("Signed 2 files.", "The result is listed below. A timestamp keeps the signature valid after the certificate expires.", new ResultAction("Open folder", Glyph.Folder, null), new ResultAction("Check signatures", Glyph.Check, null));
            }
        }

        public override bool CanOpen(string p) { return File.Exists(p); }

        public override void Open(string p) { AddFile(p); }

        public void AddFile(string path)
        {
            if (!files.Items.Contains(path)) files.Items.Add(path);
        }

        void AddFiles()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Multiselect = true;
                d.Filter = "Signable files|*.exe;*.dll;*.msi;*.mst;*.msp;*.msix;*.appx;*.ps1;*.psm1;*.psd1;*.vbs;*.js;*.wsf;*.cab;*.sys|All files|*.*";
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                foreach (string f in d.FileNames) AddFile(f);
            }
        }

        void LoadCerts()
        {
            certs.Items.Clear();
            // The stores can be slow (a smart card, a policy): they are read in the background.
            Dlg.Work<List<SigningCert>>(this, delegate { return new List<SigningCert>(Signer.FindCodeSigningCerts()); }, delegate (List<SigningCert> found)
            {
                certs.Items.Clear();
                foreach (SigningCert c in found) certs.Items.Add(c);
                string saved = Settings.Get("CertThumbprint", "");
                for (int i = 0; i < certs.Items.Count; i++)
                    if (((SigningCert)certs.Items[i]).Thumbprint == saved) certs.SelectedIndex = i;
                if (certs.SelectedIndex < 0 && certs.Items.Count > 0) certs.SelectedIndex = 0;
                if (certs.Items.Count == 0) Log("No code signing certificate with a private key was found in your certificate stores.");
            }, delegate (Exception ex) { Log("Could not read the certificate stores: " + ex.Message); });
        }

        List<string> FileList()
        {
            List<string> l = new List<string>();
            foreach (object o in files.Items) l.Add((string)o);
            return l;
        }

        void Sign()
        {
            Sign(false);
        }

        // A package can only be signed with the certificate that its manifest names as publisher. The first file that
        // does not match, in words, or null.
        static string PublisherMismatch(List<string> list, SigningCert c, string pfxPath, string password)
        {
            string subject = null;
            foreach (string file in list)
            {
                if (!MsixReader.IsPackage(file)) continue;
                string publisher;
                try
                {
                    publisher = MsixReader.Read(file).Publisher;
                    if (subject == null) subject = pfxPath.Length > 0 ? Signer.PfxSubject(pfxPath, password) : c == null ? null : c.SubjectName;
                }
                // Signing says what is wrong with the file or the password.
                catch (Exception) { continue; }
                if (subject != null && !Signer.SameSubject(publisher, subject))
                    return Path.GetFileName(file) + " names the publisher \"" + publisher + "\", but the certificate is \"" + subject + "\". Windows refuses the package. Build it again with the subject of the certificate as publisher.";
            }
            return null;
        }

        void Sign(bool anyPublisher)
        {
            List<string> l = FileList();
            if (l.Count == 0) { Error(new ArgumentException("Add the files to sign.")); return; }
            SigningCert c = certs.SelectedItem as SigningCert;
            string pfxPath = pfx.Text.Trim().Trim('"');
            if (pfxPath.Length > 0 && !File.Exists(pfxPath)) { Error(new FileNotFoundException("The .pfx file was not found.")); return; }
            string pw = password.Text;
            string mismatch = anyPublisher ? null : PublisherMismatch(l, c, pfxPath, pw);
            if (mismatch != null)
            {
                ShowResult(ResultKind.Info, "The publisher and the certificate differ.", mismatch, new ResultAction("Sign anyway", Glyph.Shield, delegate { Sign(true); }));
                return;
            }
            string ts = timestamp.Text.Trim();
            Settings.Set("TimestampUrl", ts);
            if (c != null && pfxPath.Length == 0) Settings.Set("CertThumbprint", c.Thumbprint);
            string text = null;
            bool ok = false;
            string what = l.Count == 1 ? "Signing " + Path.GetFileName(l[0]) : "Signing " + l.Count + " files";
            Run(what, delegate () { text = Signer.Sign(l, pfxPath.Length > 0 ? null : c, pfxPath, pw, ts, out ok); }, delegate ()
            {
                result.Text = text.Replace("\n", "\r\n").Replace("\r\r\n", "\r\n");
                Log(ok ? "Signed " + l.Count + " file(s)" : "Signing failed for one or more files. See the result.");
                string folder = Path.GetDirectoryName(l[0]);
                if (ok) ShowDone(l.Count == 1 ? "Signed " + Path.GetFileName(l[0]) + "." : "Signed " + l.Count + " files.", "The result is listed below. A timestamp keeps the signature valid after the certificate expires.", OpenFolderAction(folder, "Open folder"), new ResultAction("Check signatures", Glyph.Check, delegate { Verify(); }));
                else ShowResult(ResultKind.Failed, "Not every file was signed.", "The result below says which file failed and why. Check the certificate, its password and the timestamp server, then sign again.", new ResultAction("Check signatures", Glyph.Check, delegate { Verify(); }));
            });
        }

        void Verify()
        {
            List<string> l = FileList();
            if (l.Count == 0) { Error(new ArgumentException("Add the files to check.")); return; }
            string text = null;
            Run("Checking signatures", delegate () { text = Signer.Verify(l); }, delegate ()
            {
                result.Text = text.Replace("\n", "\r\n").Replace("\r\r\n", "\r\n");
                ShowDone("Checked " + l.Count + (l.Count == 1 ? " file." : " files."), "The signature of each file is listed in the result below.");
            });
        }
    }
}
