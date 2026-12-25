namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using Microsoft.Win32;

    // One entry of the PackVice submenu in File Explorer.
    public sealed class ShellMenuEntry
    {
        public readonly string Name, Label, Page;   // Name: the registry subkey, which also gives the order

        public ShellMenuEntry(string name, string label, string page)
        {
            Name = name;
            Label = label;
            Page = page;
        }
    }

    // One registry value. Key is relative to Software\Classes, Name is null for the default value.
    public sealed class ShellValue
    {
        public readonly string Key, Name, Data;

        public ShellValue(string key, string name, string data)
        {
            Key = key;
            Name = name;
            Data = data;
        }
    }

    // The right-click menu of File Explorer. This is the only list of it: PackVice.wxs writes the same values for all
    // users (a test compares the two), and the portable PackVice writes them for one user from the Settings page.
    // Only verbs under SystemFileAssociations and Directory are used: PackVice never becomes the program of a file type.
    public static class ShellMenu
    {
        public const string Folder = "Directory";

        public static readonly string[] Types = { ".msi", ".mst", ".exe", ".ps1", ".bat", ".cmd", ".vbs", ".intunewin", Folder };

        public static ShellMenuEntry[] Entries(string type)
        {
            switch (type)
            {
                case ".msi":
                    return new ShellMenuEntry[] {
                        new ShellMenuEntry("01-editor", "Open in the MSI editor", PageIds.MsiEditor),
                        new ShellMenuEntry("02-analyze", "Analyze", PageIds.Analyze),
                        new ShellMenuEntry("03-check", "Run checks", PageIds.MsiCompare),
                        new ShellMenuEntry("04-intune", "Make an Intune package", PageIds.IntunePackage),
                        new ShellMenuEntry("05-sandbox", "Test in Sandbox", PageIds.Sandbox) };
                case ".mst":
                    return new ShellMenuEntry[] { new ShellMenuEntry("01-editor", "Open in the MSI editor", PageIds.MsiEditor) };
                case ".exe":
                    return new ShellMenuEntry[] {
                        new ShellMenuEntry("01-analyze", "Analyze", PageIds.Analyze),
                        new ShellMenuEntry("02-wrap", "Wrap in an MSI", PageIds.BuildMsi),
                        new ShellMenuEntry("03-intune", "Make an Intune package", PageIds.IntunePackage),
                        new ShellMenuEntry("04-sandbox", "Test in Sandbox", PageIds.Sandbox),
                        new ShellMenuEntry("05-resources", "Edit version and icon", PageIds.Resources),
                        new ShellMenuEntry("06-sign", "Sign", PageIds.Sign) };
                case ".ps1":
                    return new ShellMenuEntry[] {
                        new ShellMenuEntry("01-script", "Make an EXE or MSI", PageIds.Script),
                        new ShellMenuEntry("02-sign", "Sign", PageIds.Sign) };
                case ".bat":
                case ".cmd":
                case ".vbs":
                    return new ShellMenuEntry[] { new ShellMenuEntry("01-script", "Make an EXE or MSI", PageIds.Script) };
                case ".intunewin":
                    return new ShellMenuEntry[] { new ShellMenuEntry("01-open", "Open in PackVice", PageIds.IntunePackage) };
                case Folder:
                    return new ShellMenuEntry[] {
                        new ShellMenuEntry("01-intune", "Make an Intune package", PageIds.IntunePackage),
                        new ShellMenuEntry("02-build", "Build an MSI from this folder", PageIds.BuildMsi) };
                default:
                    return new ShellMenuEntry[0];
            }
        }

        // The key of the PackVice submenu of a type, relative to Software\Classes.
        public static string KeyFor(string type)
        {
            return (type == Folder ? Folder : @"SystemFileAssociations\" + type) + @"\shell\PackVice";
        }

        // Every value of the menu, for the PackVice.exe at the given path.
        public static List<ShellValue> Values(string exe)
        {
            List<ShellValue> l = new List<ShellValue>();
            foreach (string type in Types)
            {
                string key = KeyFor(type);
                l.Add(new ShellValue(key, "MUIVerb", "PackVice"));
                l.Add(new ShellValue(key, "Icon", exe));
                // An empty SubCommands makes Explorer read the entries from the shell subkey.
                l.Add(new ShellValue(key, "SubCommands", ""));
                foreach (ShellMenuEntry e in Entries(type))
                {
                    string sub = key + @"\shell\" + e.Name;
                    l.Add(new ShellValue(sub, "MUIVerb", e.Label));
                    l.Add(new ShellValue(sub, "Icon", exe));
                    l.Add(new ShellValue(sub + @"\command", null, "\"" + exe + "\" --to " + e.Page + " \"%1\""));
                }
            }
            return l;
        }

        // ---------- what a page can take ----------

        static readonly string[] Signable = { ".exe", ".dll", ".msi", ".mst", ".msp", ".ps1", ".psm1", ".psd1", ".vbs", ".js", ".wsf", ".cab", ".sys" };

        // Whether --to <page> can put this file or folder on the page.
        public static bool CanTake(string pageId, string path, bool isFolder)
        {
            if (string.IsNullOrEmpty(path)) return false;
            if (isFolder) return pageId == PageIds.BuildMsi || pageId == PageIds.IntunePackage || pageId == PageIds.Sandbox;
            string ext = Path.GetExtension(path).ToLowerInvariant();
            bool setup = ext == ".msi" || ext == ".exe" || ScriptCompiler.IsScript(path);
            switch (pageId)
            {
                case PageIds.Analyze: return true;
                case PageIds.MsiEditor:
                case PageIds.MsiCompare: return ext == ".msi" || ext == ".mst";
                case PageIds.BuildMsi: return ext == ".exe" || ext == ".pvproj";
                case PageIds.Script: return ScriptCompiler.IsScript(path);
                case PageIds.Resources: return ext == ".exe" || ext == ".dll";
                case PageIds.Sign: return Array.IndexOf(Signable, ext) >= 0;
                case PageIds.Psadt: return ext == ".msi" || ext == ".exe";
                case PageIds.IntunePackage:
                case PageIds.Sandbox: return setup || ext == ".intunewin";
                case PageIds.Publish: return ext == ".intunewin";
                case PageIds.Library: return ext == ".pvapp";
                default: return false;
            }
        }

        // What the page is handed: the file to open, or for an MSI on Compare and check, the checks.
        public static Handoff HandoffFor(string pageId, string path)
        {
            if (pageId == PageIds.MsiCompare && path.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
                return Handoff.ForPaths(HandoffActions.Check, new string[] { path });
            return Handoff.ForPath(path);
        }
    }

    // The classes of one user, so a test can see what would be written and removed. Keys are relative to Software\Classes.
    public interface IShellRegistry
    {
        // The value as text, or null when the key or value is missing. name null: the default value.
        string Read(string key, string name);
        void Write(string key, string name, string data);
        void DeleteTree(string key);
    }

    public sealed class UserShellRegistry : IShellRegistry
    {
        const string Root = @"Software\Classes\";

        public string Read(string key, string name)
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Root + key))
            {
                object v = k == null ? null : k.GetValue(name);
                return v == null ? null : v.ToString();
            }
        }

        public void Write(string key, string name, string data)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Root + key)) k.SetValue(name, data, RegistryValueKind.String);
        }

        public void DeleteTree(string key)
        {
            Registry.CurrentUser.DeleteSubKeyTree(Root + key, false);
        }
    }

    public enum ShellMenuState { NotAdded, Added, Outdated }

    // The menu of the portable PackVice, for the signed-in user only.
    public static class UserShellMenu
    {
        // Outdated: something is there, but not all of it or for another PackVice.exe (the folder was moved).
        public static ShellMenuState State(IShellRegistry reg, string exe)
        {
            bool any = false, all = true;
            foreach (string type in ShellMenu.Types)
                if (reg.Read(ShellMenu.KeyFor(type), "MUIVerb") != null) any = true;
            if (!any) return ShellMenuState.NotAdded;
            foreach (ShellValue v in ShellMenu.Values(exe))
                if (reg.Read(v.Key, v.Name) != v.Data) { all = false; break; }
            return all ? ShellMenuState.Added : ShellMenuState.Outdated;
        }

        public static void Add(IShellRegistry reg, string exe)
        {
            // Entries of an earlier version do not stay behind.
            Remove(reg);
            foreach (ShellValue v in ShellMenu.Values(exe)) reg.Write(v.Key, v.Name, v.Data);
        }

        public static void Remove(IShellRegistry reg)
        {
            foreach (string type in ShellMenu.Types) reg.DeleteTree(ShellMenu.KeyFor(type));
        }
    }
}
