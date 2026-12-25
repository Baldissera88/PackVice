namespace PackVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Xml;
    using PackVice;

    public static class ShellMenuTests
    {
        sealed class FakeRegistry : IShellRegistry
        {
            public readonly Dictionary<string, string> Values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public readonly List<string> Deleted = new List<string>();

            public string Read(string key, string name)
            {
                string v;
                return Values.TryGetValue(key + "|" + name, out v) ? v : null;
            }

            public void Write(string key, string name, string data) { Values[key + "|" + name] = data; }

            public void DeleteTree(string key)
            {
                Deleted.Add(key);
                List<string> gone = new List<string>();
                foreach (string k in Values.Keys)
                    if (k.StartsWith(key + "|", StringComparison.OrdinalIgnoreCase) || k.StartsWith(key + "\\", StringComparison.OrdinalIgnoreCase)) gone.Add(k);
                foreach (string k in gone) Values.Remove(k);
            }
        }

        public static void Run()
        {
            Options();
            Entries();
            Takes();
            Wxs();
            PerUser();
        }

        static void Options()
        {
            StartOptions o = StartOptions.Parse(new string[] { "--to", "MSI-Editor", @"C:\x\Example Notes.msi" });
            T.Equal(PageIds.MsiEditor, o.To, "--to: the page id, lower case");
            T.Equal(@"C:\x\Example Notes.msi", o.ToPath, "--to: the path");
            T.Equal(0, o.Paths.Length, "--to: the path is not a plain file argument");
            T.Equal(0, o.Ignored.Count, "--to: nothing ignored");
            o = StartOptions.Parse(new string[] { "--to=sign", "a.exe", "--fold" });
            T.Check(o.To == PageIds.Sign && o.ToPath == "a.exe" && o.Fold, "--to=page path");
            o = StartOptions.Parse(new string[] { "--to", "sign" });
            T.Check(o.To == null && o.Paths.Length == 0 && o.Ignored.Count == 1, "--to without a file is ignored, the page is not taken for a file");
            o = StartOptions.Parse(new string[] { "--to", "sign", "--fold" });
            T.Check(o.To == null && o.Fold && o.Ignored.Count == 1, "--to before another option");
            o = StartOptions.Parse(new string[] { "--to" });
            T.Check(o.To == null && o.Ignored.Count == 1 && o.Ignored[0].StartsWith("--to", StringComparison.Ordinal), "--to alone is ignored");
        }

        static void Entries()
        {
            foreach (string type in ShellMenu.Types)
            {
                ShellMenuEntry[] l = ShellMenu.Entries(type);
                T.Check(l.Length > 0, "menu: " + type + " has entries");
                string last = "";
                foreach (ShellMenuEntry e in l)
                {
                    T.Check(string.CompareOrdinal(last, e.Name) < 0, "menu: " + type + " " + e.Name + " is in order");
                    last = e.Name;
                    T.Check(Array.IndexOf(PageIds.All, e.Page) >= 0, "menu: " + e.Page + " is a page");
                    bool folder = type == ShellMenu.Folder;
                    T.Check(ShellMenu.CanTake(e.Page, folder ? @"C:\x\Example Notes" : @"C:\x\file" + type.ToUpperInvariant(), folder), "menu: " + e.Page + " takes " + type);
                }
            }
        }

        static void Takes()
        {
            T.Check(!ShellMenu.CanTake(PageIds.MsiEditor, "a.exe", false), "takes: the MSI editor takes no EXE");
            T.Check(!ShellMenu.CanTake(PageIds.Settings, "a.msi", false), "takes: Settings takes nothing");
            T.Check(!ShellMenu.CanTake(PageIds.Psadt, "folder", true), "takes: PSADT takes no folder");
            T.Check(!ShellMenu.CanTake("no-such-page", "a.msi", false), "takes: an unknown page");
            Handoff h = ShellMenu.HandoffFor(PageIds.MsiCompare, "a.msi");
            T.Check(h.Action == HandoffActions.Check && h.Path == "a.msi", "handoff: an MSI on Compare and check is checked");
            h = ShellMenu.HandoffFor(PageIds.Sign, "a.exe");
            T.Check(h.Action == HandoffActions.Open && h.Path == "a.exe", "handoff: the others open the file");
        }

        // PackVice.wxs writes exactly the values of ShellMenu, and deletes the flat verbs of 3.1.
        static void Wxs()
        {
            XmlDocument doc = new XmlDocument();
            doc.Load("PackVice.wxs");
            XmlNamespaceManager ns = new XmlNamespaceManager(doc.NameTable);
            ns.AddNamespace("w", "http://schemas.microsoft.com/wix/2006/wi");

            Dictionary<string, string> wxs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (XmlElement v in doc.SelectNodes("//w:RegistryValue", ns))
            {
                string key = v.GetAttribute("Key");
                if (key.IndexOf(@"\shell\PackVice", StringComparison.OrdinalIgnoreCase) < 0 || key.IndexOf(@"PackVice.P", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                string id = key + "|" + (v.HasAttribute("Name") ? v.GetAttribute("Name") : null);
                T.Check(!wxs.ContainsKey(id), "wxs: written once: " + id);
                T.Equal("HKLM", v.GetAttribute("Root"), "wxs: all users: " + id);
                T.Equal("ShellMenu", ((XmlElement)v.ParentNode).GetAttribute("Id"), "wxs: in the ShellMenu component: " + id);
                wxs[id] = v.GetAttribute("Value");
            }
            List<ShellValue> values = ShellMenu.Values("[INSTALLDIR]PackVice.exe");
            foreach (ShellValue v in values)
            {
                string id = @"SOFTWARE\Classes\" + v.Key + "|" + v.Name;
                string data;
                T.Check(wxs.TryGetValue(id, out data), "wxs: has " + id);
                if (data != null) T.Equal(v.Data, data, "wxs: data of " + id);
            }
            T.Equal(values.Count, wxs.Count, "wxs: no other menu values");

            List<string> removed = new List<string>();
            foreach (XmlElement r in doc.SelectNodes("//w:Component[@Id='ShellMenu']/w:RemoveRegistryKey[@Root='HKLM'][@Action='removeOnInstall']", ns))
                removed.Add(r.GetAttribute("Key"));
            T.Equal(3, removed.Count, "wxs: three old keys are removed");
            foreach (string ext in new string[] { ".msi", ".mst", ".exe" })
                T.Check(removed.Contains(@"SOFTWARE\Classes\" + ShellMenu.KeyFor(ext)), "wxs: the old " + ext + " verb is removed");
            T.Check(doc.SelectSingleNode("//w:ComponentRef[@Id='ShellMenu']", ns) != null, "wxs: ShellMenu is in the feature");
        }

        static void PerUser()
        {
            FakeRegistry reg = new FakeRegistry();
            string exe = @"D:\Tools\PackVice.exe";
            T.Equal(ShellMenuState.NotAdded, UserShellMenu.State(reg, exe), "user menu: nothing at first");
            reg.Write(@"SystemFileAssociations\.msi\shell\Other", "MUIVerb", "Another program");
            UserShellMenu.Add(reg, exe);
            T.Equal(ShellMenu.Values(exe).Count + 1, reg.Values.Count, "user menu: every value is written");
            T.Equal("\"" + exe + "\" --to msi-editor \"%1\"", reg.Read(@"SystemFileAssociations\.msi\shell\PackVice\shell\01-editor\command", null), "user menu: the command has the running exe");
            T.Equal("", reg.Read(@"Directory\shell\PackVice", "SubCommands"), "user menu: folders get a submenu");
            T.Equal(ShellMenuState.Added, UserShellMenu.State(reg, exe), "user menu: added");
            T.Equal(ShellMenuState.Outdated, UserShellMenu.State(reg, @"E:\PackVice.exe"), "user menu: added by another copy");
            reg.Deleted.Clear();
            UserShellMenu.Remove(reg);
            T.Equal(ShellMenu.Types.Length, reg.Deleted.Count, "user menu: one key per type is removed");
            foreach (string key in reg.Deleted) T.Check(key.EndsWith(@"\shell\PackVice", StringComparison.Ordinal), "user menu: only PackVice keys are removed: " + key);
            T.Equal(1, reg.Values.Count, "user menu: what others added stays");
            T.Equal(ShellMenuState.NotAdded, UserShellMenu.State(reg, exe), "user menu: removed");
        }
    }
}
