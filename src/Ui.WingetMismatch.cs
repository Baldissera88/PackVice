namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Windows.Forms;

    // Shown when a winget download is not the file the manifest describes. Result OK: keep the file. Anything else: delete it.
    public sealed class MismatchDialog : PageForm
    {
        public MismatchDialog(Theme t, MismatchFacts f, WingetManifest m, MismatchDecision d, string releaseUrl) : base("The file has changed", t)
        {
            Size = new Size(Dpi.S(760), Dpi.S(760));
            MinimumSize = new Size(Dpi.S(560), Dpi.S(420));
            Add(new SettingRow(Glyph.Warning, "The file at this address has changed since the manifest was made",
                "The SHA256 of the download is not the one in the winget manifest. Some vendors, Google for example, always serve their newest build at the same address, so the hash in the manifest is old as soon as the vendor updates. winget fails the same way. PackVice has kept the file apart and checked it. Nothing has been installed or opened.", null));

            Add(new SectionTitle("The hash"));
            List<FeedbackField> hash = new List<FeedbackField>();
            hash.Add(new FeedbackField("exp", "In the manifest", f.ExpectedSha256 ?? "", false));
            hash.Add(new FeedbackField("act", "Downloaded", f.ActualSha256 ?? "", false));
            FieldList hl = new FieldList();
            hl.SetRows(hash);
            Add(hl);

            Add(new SectionTitle("The signature"));
            bool valid = f.Signature != null && f.Signature.Valid;
            string signer = f.Signature == null ? null : f.Signature.Signer;
            Add(new SettingRow(valid ? Glyph.Shield : Glyph.Warning,
                valid ? "Signed by " + (signer ?? "an unknown signer") + " - valid" : "Not signed, or the signature is not valid",
                valid ? (f.Signature.Subject ?? "") : (f.Signature == null || string.IsNullOrEmpty(f.Signature.Message) ? "The file has no valid signature." : f.Signature.Message), null));
            if (d.Warning != null) Add(new SettingRow(Glyph.Warning, "Check the publisher", d.Warning, null));

            Add(new SectionTitle("The file itself"));
            List<FeedbackField> own = new List<FeedbackField>();
            own.Add(new FeedbackField("file", "File name", f.FileName ?? "", false));
            own.Add(new FeedbackField("name", "Product", f.ProductName ?? "", false));
            own.Add(new FeedbackField("ver", "Version", (f.ProductVersion ?? "unknown") + "   (manifest: " + (m.Version ?? "") + ")", false));
            own.Add(new FeedbackField("pub", "Publisher", f.Publisher ?? "", false));
            if (!string.IsNullOrEmpty(f.ProductCode)) own.Add(new FeedbackField("pc", "Product code", f.ProductCode, false));
            FieldList ol = new FieldList();
            ol.SetRows(own);
            Add(ol);

            if (d.Reason != null)
                Add(new SettingRow(d.BlockedByPolicy ? Glyph.Shield : Glyph.Warning, d.BlockedByPolicy ? "Blocked by policy" : "It cannot be kept", d.Reason, null));
            else
                Add(new SettingRow(Glyph.Info, "Keep it?", "Keep the file when you trust the signer and the version. PackVice then uses the version, product code and hash of this file for Build MSI, Intune package, Publish and Test in Sandbox, and notes the difference in the package.", null));

            CloseAs("Delete it", !d.CanKeep);
            if (d.CanKeep)
            {
                FlatButton keep = Footer("Keep the file", true, delegate { DialogResult = DialogResult.OK; Close(); });
                keep.Enabled = true;
            }
            if (!string.IsNullOrEmpty(releaseUrl))
                Footer("Open the release page", false, delegate
                {
                    try { System.Diagnostics.Process.Start(releaseUrl); }
                    catch (Exception) { Menus.Copy(releaseUrl); }
                });
        }
    }
}
