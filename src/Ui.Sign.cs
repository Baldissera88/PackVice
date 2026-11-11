using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace PackVice
{
    public class SignPage : Page
    {
        readonly ListBox files = new ListBox();
        readonly ComboBox certs = new ComboBox();
        readonly TextBox pfx = Ui.Text("");
        readonly TextBox password = Ui.Text("");
        readonly TextBox timestamp = Ui.Text(Settings.Get("TimestampUrl", "http://timestamp.digicert.com"));
        readonly TextBox result = Ui.Report();

        public override string Title { get { return "Sign"; } }
        public override string Hint { get { return "Sign EXE, DLL, MSI, MST and script files with your code signing certificate, and check signatures."; } }

        public SignPage()
        {
            FieldGrid g = new FieldGrid();
            g.Heading("Files");
            files.Height = 110;
            files.IntegralHeight = false;
            files.SelectionMode = SelectionMode.MultiExtended;
            g.Full(files);
            files.Dock = DockStyle.Fill;
            g.Full(Ui.Row(
                Ui.Button("Add files...", delegate { AddFiles(); }),
                Ui.Button("Remove", delegate { List<object> sel = new List<object>(); foreach (object o in files.SelectedItems) sel.Add(o); foreach (object o in sel) files.Items.Remove(o); }),
                Ui.Button("Check signatures", delegate { Verify(); })));

            g.Heading("Certificate");
            certs.DropDownStyle = ComboBoxStyle.DropDownList;
            g.Add("From the store", certs, Ui.Button("Refresh", delegate { LoadCerts(); }));
            g.Add("Or a .pfx file", pfx, Ui.BrowseFile(pfx, "Certificates (*.pfx;*.p12)|*.pfx;*.p12", false));
            password.UseSystemPasswordChar = true;
            g.Add("PFX password", password);
            g.Add("Timestamp server", timestamp);
            g.Note("A timestamp keeps the signature valid after the certificate expires. Leave it empty to sign without one.");
            g.Full(Ui.Row(Ui.Primary("Sign", delegate { Sign(); })));

            g.Heading("Result");
            result.Height = 200;
            g.Full(result);
            result.Dock = DockStyle.Fill;
            Controls.Add(g);
            VisibleChanged += delegate { if (Visible && certs.Items.Count == 0) LoadCerts(); };
        }

        public void AddFile(string path)
        {
            if (!files.Items.Contains(path)) files.Items.Add(path);
        }

        void AddFiles()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Multiselect = true;
                d.Filter = "Signable files|*.exe;*.dll;*.msi;*.mst;*.msp;*.ps1;*.psm1;*.psd1;*.vbs;*.js;*.wsf;*.cab;*.sys|All files|*.*";
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                foreach (string f in d.FileNames) AddFile(f);
            }
        }

        void LoadCerts()
        {
            certs.Items.Clear();
            try
            {
                foreach (SigningCert c in Signer.FindCodeSigningCerts()) certs.Items.Add(c);
            }
            catch (Exception ex) { Log("Could not read the certificate stores: " + ex.Message); }
            string saved = Settings.Get("CertThumbprint", "");
            for (int i = 0; i < certs.Items.Count; i++)
                if (((SigningCert)certs.Items[i]).Thumbprint == saved) certs.SelectedIndex = i;
            if (certs.SelectedIndex < 0 && certs.Items.Count > 0) certs.SelectedIndex = 0;
            if (certs.Items.Count == 0) Log("No code signing certificate with a private key was found in your certificate stores.");
        }

        List<string> FileList()
        {
            List<string> l = new List<string>();
            foreach (object o in files.Items) l.Add((string)o);
            return l;
        }

        void Sign()
        {
            List<string> l = FileList();
            if (l.Count == 0) { Error(new ArgumentException("Add the files to sign.")); return; }
            SigningCert c = certs.SelectedItem as SigningCert;
            string pfxPath = pfx.Text.Trim().Trim('"');
            if (pfxPath.Length > 0 && !File.Exists(pfxPath)) { Error(new FileNotFoundException("The .pfx file was not found.")); return; }
            string pw = password.Text;
            string ts = timestamp.Text.Trim();
            Settings.Set("TimestampUrl", ts);
            if (c != null && pfxPath.Length == 0) Settings.Set("CertThumbprint", c.Thumbprint);
            string text = null;
            bool ok = false;
            Run("Signing " + l.Count + " file(s)", delegate { text = Signer.Sign(l, pfxPath.Length > 0 ? null : c, pfxPath, pw, ts, out ok); }, delegate
            {
                result.Text = text.Replace("\n", "\r\n").Replace("\r\r\n", "\r\n");
                Log(ok ? "Signed " + l.Count + " file(s)" : "Signing failed for one or more files. See the result.");
            });
        }

        void Verify()
        {
            List<string> l = FileList();
            if (l.Count == 0) { Error(new ArgumentException("Add the files to check.")); return; }
            string text = null;
            Run("Checking signatures", delegate { text = Signer.Verify(l); }, delegate { result.Text = text.Replace("\n", "\r\n").Replace("\r\r\n", "\r\n"); });
        }
    }
}
