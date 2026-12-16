using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace PackVice
{
    public class ResourcesPage : ToolPage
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

        public override string Id { get { return PageIds.Resources; } }
        public override string Title { get { return "EXE version and icon"; } }
        public override string Hint { get { return "Change the version information and main icon of an EXE or DLL."; } }

        public ResourcesPage()
        {
            AddHeadButton(Parts.Head("Apply", Glyph.Check, delegate { Apply(); }));

            PageStack stack = new PageStack();
            FieldGrid f = Parts.Grid();
            f.Add("EXE or DLL", file, Ui.Row(Ui.BrowseFile(file, "Programs (*.exe;*.dll)|*.exe;*.dll", false), Ui.Button("Read", delegate { Read(); })));
            signedWarning.AutoSize = true;
            signedWarning.Tag = "warn";
            signedWarning.MaximumSize = new Size(Dpi.S(900), 0);
            f.Full(signedWarning);
            stack.Add(new Card("File", f));

            FieldGrid g = Parts.Grid();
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
            stack.Add(new Card("Version information", g));

            FieldGrid i = Parts.Grid();
            i.Add(null, doIcon);
            i.Add("Icon (.ico)", icon, Ui.BrowseFile(icon, "Icons (*.ico)|*.ico", false));
            preview.Size = new Size(Dpi.S(48), Dpi.S(48));
            preview.SizeMode = PictureBoxSizeMode.Zoom;
            preview.BackColor = Color.Transparent;
            i.Full(preview);
            icon.TextChanged += delegate { ShowIcon(); };
            stack.Add(new Card("Icon", i));

            FieldGrid o = Parts.Grid();
            o.Add("Save as", output, Ui.BrowseFile(output, "Programs (*.exe;*.dll)|*.exe;*.dll", true));
            o.Note("Windows writes the changes. Choose the same path to change the file in place. Changing a signed file removes its signature, so sign it again afterwards.");
            stack.Add(new Card("Save", o));
            Body.Controls.Add(stack);
        }

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            l.Add(new PageCommand("Read version information", "Read the file in the box", delegate { Read(); }));
            l.Add(new PageCommand("Apply version and icon", "Write the changes to the file", delegate { Apply(); }));
            l.Add(new PageCommand("Sign this file", "Open the Sign page with the output file", delegate { string o = Parts.Clean(output.Text); if (o.Length > 0) Go(PageIds.Sign, Handoff.ForPath(o)); }));
            return l;
        }

        public override void Shot(ShotRequest r)
        {
            file.Text = @"C:\Packages\Example Notes\notes.exe";
            fileVersion.Text = "4.2.1.0";
            productVersion.Text = "4.2.1";
            productName.Text = "Example Notes";
            company.Text = "Example Software";
            description.Text = "Example Notes";
            copyright.Text = "Copyright Example Software";
            originalName.Text = "notes.exe";
            internalName.Text = "notes";
            output.Text = file.Text;
            signedWarning.Text = "This file is signed. Changing it removes the signature.";
            if (r != null && r.Select == "busy") ShotBusy(HeadButton("Apply"), "Updating notes.exe", -1);
            else if (r != null && r.Select == "done") ShowDone("Updated notes.exe.", "The version information and the icon are written. Sign the file again if it was signed.", new ResultAction("Show the file", Glyph.Folder, null), new ResultAction("Sign it", Glyph.Shield, null));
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
            VersionFields v = null;
            PeInfo pe = null;
            Run("Reading " + Path.GetFileName(p), delegate ()
            {
                v = VersionFields.FromFile(p);
                pe = Analyzer.ReadPe(p);
            }, delegate { ShowRead(p, v, pe); });
        }

        void ShowRead(string p, VersionFields v, PeInfo pe)
        {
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
            Run("Updating " + Path.GetFileName(o), delegate () { ExeResources.Apply(p, o, v, ico, SafeLog); }, delegate
            {
                ShowDone("Updated " + Path.GetFileName(o) + ".", "The version information and the icon are written. Sign the file again if it was signed.", OpenFolderAction(o, "Show the file"), new ResultAction("Sign it", Glyph.Shield, delegate { Go(PageIds.Sign, Handoff.ForPath(o)); }));
            });
        }
    }
}
