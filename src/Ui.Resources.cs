using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace PackVice
{
    public class ResourcesPage : Page
    {
        readonly TextBox file = Ui.Text("");
        readonly CheckBox doVersion = Ui.Check("Replace the version information", true);
        readonly TextBox fileVersion = Ui.Text("");
        readonly TextBox productVersion = Ui.Text("");
        readonly TextBox productName = Ui.Text("");
        readonly TextBox company = Ui.Text("");
        readonly TextBox description = Ui.Text("");
        readonly TextBox copyright = Ui.Text("");
        readonly TextBox originalName = Ui.Text("");
        readonly TextBox internalName = Ui.Text("");
        readonly TextBox comments = Ui.Text("");
        readonly CheckBox doIcon = Ui.Check("Replace the main icon", false);
        readonly TextBox icon = Ui.Text("");
        readonly PictureBox preview = new PictureBox();
        readonly TextBox output = Ui.Text("");
        readonly Label signedWarning = new Label();

        public override string Title { get { return "EXE version and icon"; } }
        public override string Hint { get { return "Change the version information and main icon of an EXE or DLL."; } }

        public ResourcesPage()
        {
            FieldGrid g = new FieldGrid();
            g.Heading("File");
            g.Add("EXE or DLL", file, Ui.Row(Ui.BrowseFile(file, "Programs (*.exe;*.dll)|*.exe;*.dll", false), Ui.Button("Read", delegate { Read(); })));
            signedWarning.AutoSize = true;
            signedWarning.ForeColor = Color.FromArgb(180, 60, 20);
            g.Full(signedWarning);

            g.Heading("Version information");
            g.Add(null, doVersion);
            g.Add("File version", fileVersion);
            g.Add("Product version", productVersion);
            g.Add("Product name", productName);
            g.Add("Company", company);
            g.Add("File description", description);
            g.Add("Copyright", copyright);
            g.Add("Original file name", originalName);
            g.Add("Internal name", internalName);
            g.Add("Comments", comments);

            g.Heading("Icon");
            g.Add(null, doIcon);
            g.Add("Icon (.ico)", icon, Ui.BrowseFile(icon, "Icons (*.ico)|*.ico", false));
            preview.Size = new Size(48, 48);
            preview.SizeMode = PictureBoxSizeMode.Zoom;
            g.Full(preview);
            icon.TextChanged += delegate { ShowIcon(); };

            g.Heading("Save");
            g.Add("Save as", output, Ui.BrowseFile(output, "Programs (*.exe;*.dll)|*.exe;*.dll", true));
            g.Full(Ui.Row(Ui.Primary("Apply", delegate { Apply(); })));
            g.Note("Windows writes the changes. Choose the same path to change the file in place. Changing a signed file removes its signature, so sign it again afterwards.");
            Controls.Add(g);
        }

        public override bool CanOpen(string p) { return p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase); }

        public override void Open(string p)
        {
            file.Text = p;
            Read();
        }

        void Read()
        {
            string p = file.Text.Trim().Trim('"');
            if (!File.Exists(p)) { Error(new FileNotFoundException("Choose an EXE or DLL.")); return; }
            VersionFields v = VersionFields.FromFile(p);
            fileVersion.Text = v.FileVersion;
            productVersion.Text = v.ProductVersion;
            productName.Text = v.ProductName;
            company.Text = v.CompanyName;
            description.Text = v.FileDescription;
            copyright.Text = v.LegalCopyright;
            originalName.Text = v.OriginalFilename;
            internalName.Text = v.InternalName;
            comments.Text = v.Comments;
            output.Text = p;
            PeInfo pe = Analyzer.ReadPe(p);
            signedWarning.Text = pe.HasSignature ? "This file is signed. Changing it removes the signature." : "";
            if (pe.OverlaySize > 0)
                signedWarning.Text += (signedWarning.Text.Length > 0 ? " " : "") + "It also has data appended after the program (typical for setup EXEs). Windows may drop that data when it rewrites the file, so test the result or use a copy.";
        }

        void ShowIcon()
        {
            try
            {
                string p = icon.Text.Trim().Trim('"');
                preview.Image = File.Exists(p) ? new Icon(p, 48, 48).ToBitmap() : null;
                if (File.Exists(p)) doIcon.Checked = true;
            }
            catch { preview.Image = null; }
        }

        void Apply()
        {
            string p = file.Text.Trim().Trim('"');
            string o = output.Text.Trim().Trim('"');
            if (!File.Exists(p)) { Error(new FileNotFoundException("Choose an EXE or DLL.")); return; }
            if (o.Length == 0) { Error(new ArgumentException("Choose where to save.")); return; }
            if (!doVersion.Checked && !doIcon.Checked) { Error(new ArgumentException("Choose what to change.")); return; }
            VersionFields v = null;
            if (doVersion.Checked)
            {
                v = new VersionFields();
                v.IsDll = p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
                v.FileVersion = fileVersion.Text.Trim();
                v.ProductVersion = productVersion.Text.Trim();
                v.ProductName = productName.Text.Trim();
                v.CompanyName = company.Text.Trim();
                v.FileDescription = description.Text.Trim();
                v.LegalCopyright = copyright.Text.Trim();
                v.OriginalFilename = originalName.Text.Trim();
                v.InternalName = internalName.Text.Trim();
                v.Comments = comments.Text.Trim();
            }
            string ico = doIcon.Checked ? icon.Text.Trim().Trim('"') : null;
            if (doIcon.Checked && !File.Exists(ico)) { Error(new FileNotFoundException("Choose an .ico file.")); return; }
            Run("Updating " + Path.GetFileName(o), delegate { ExeResources.Apply(p, o, v, ico, SafeLog); }, null);
        }
    }
}
