namespace PackVice
{
    using System;
    using System.Collections.Generic;

    // A silent uninstall command for one uninstall entry that the install made.
    public sealed class UninstallChoice
    {
        public SandboxArpEntry Entry;
        public string Command;
        // How the command was made, for the page.
        public string Note;

        public string Label
        {
            get
            {
                string name = string.IsNullOrEmpty(Entry.DisplayName) ? Entry.KeyPath : Entry.DisplayName;
                return string.IsNullOrEmpty(Entry.DisplayVersion) || name.IndexOf(Entry.DisplayVersion, StringComparison.OrdinalIgnoreCase) >= 0 ? name : name + " " + Entry.DisplayVersion;
            }
        }
    }

    // Finds the uninstall command that a package is missing, from the uninstall entries that the sandbox saw.
    public static class SandboxFix
    {
        // The silent uninstall of one entry: its own quiet command, the product code of an MSI, or the uninstall string made silent.
        public static UninstallChoice For(SandboxArpEntry e)
        {
            UninstallChoice c = new UninstallChoice();
            c.Entry = e;
            string note;
            c.Command = UninstallGuess.For(e.ToInstalledApp(), out note);
            c.Note = note;
            return c;
        }

        // The entries to offer. Entries left behind after the uninstall come first. A package without an uninstall command
        // offers all new entries, the likely main one first. Entries without a usable command are left out.
        public static List<UninstallChoice> Choices(SandboxReport r, bool hasUninstallCommand)
        {
            List<UninstallChoice> l = new List<UninstallChoice>();
            if (r == null) return l;
            List<SandboxArpEntry> source = r.ArpLeft.Count > 0 ? r.ArpLeft : (hasUninstallCommand ? new List<SandboxArpEntry>() : new List<SandboxArpEntry>(r.ArpNew));
            foreach (SandboxArpEntry e in source)
            {
                UninstallChoice c = For(e);
                if (!string.IsNullOrEmpty(c.Command)) l.Add(c);
            }
            return Order(l);
        }

        // The entry of the app itself first: one with a version and a publisher, before helpers such as a runtime.
        public static List<UninstallChoice> Order(List<UninstallChoice> l)
        {
            List<UninstallChoice> r = new List<UninstallChoice>(l);
            r.Sort(delegate (UninstallChoice a, UninstallChoice b)
            {
                int d = Score(b) - Score(a);
                return d != 0 ? d : l.IndexOf(a) - l.IndexOf(b);
            });
            return r;
        }

        static int Score(UninstallChoice c)
        {
            int s = 0;
            if (!string.IsNullOrEmpty(c.Entry.DisplayVersion)) s += 2;
            if (!string.IsNullOrEmpty(c.Entry.Publisher)) s += 2;
            if (!string.IsNullOrEmpty(c.Entry.QuietUninstallString)) s += 1;
            string n = c.Entry.DisplayName ?? "";
            if (n.IndexOf("redistributable", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("runtime", StringComparison.OrdinalIgnoreCase) >= 0) s -= 3;
            return s;
        }

        // The command of the package, then the command for what it leaves behind, as one command line. cmd runs both.
        public static string Chain(string current, string fix)
        {
            current = (current ?? "").Trim();
            fix = (fix ?? "").Trim();
            if (current.Length == 0) return fix;
            if (fix.Length == 0 || current.IndexOf(fix, StringComparison.OrdinalIgnoreCase) >= 0) return current;
            return current + " & " + fix;
        }

        // A first guess at the silent uninstall of a setup EXE from its installer type, before anything is tested. The folder
        // of Inno Setup and NSIS apps is the usual one for the product name. Null when the type is not known or the name is empty.
        public static string GuessForInstaller(string installerType, string setupFile, string productName)
        {
            if (string.IsNullOrEmpty(installerType)) return null;
            string t = installerType;
            bool named = !string.IsNullOrEmpty(productName) && !string.IsNullOrEmpty(productName.Trim());
            string folder = named ? "C:\\Program Files\\" + productName.Trim() : null;
            if (t.IndexOf("Inno", StringComparison.OrdinalIgnoreCase) >= 0)
                return named ? "\"" + folder + "\\unins000.exe\" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART" : null;
            if (t.IndexOf("NSIS", StringComparison.OrdinalIgnoreCase) >= 0)
                return named ? "\"" + folder + "\\Uninstall.exe\" /S" : null;
            if (string.IsNullOrEmpty(setupFile)) return null;
            if (t.IndexOf("WiX Burn", StringComparison.OrdinalIgnoreCase) >= 0)
                return "\"[INSTALLDIR]" + setupFile + "\" /uninstall /quiet /norestart";
            if (t.IndexOf("Advanced Installer", StringComparison.OrdinalIgnoreCase) >= 0)
                return "\"[INSTALLDIR]" + setupFile + "\" /x /exenoui /qn";
            return null;
        }

        // Does the report call for a fix: entries stay after the uninstall, or the package has no uninstall command.
        public static bool Needed(SandboxReport r, bool hasUninstallCommand)
        {
            if (r == null || !r.Valid) return false;
            SandboxStep install = r.Step("install");
            if (install == null || install.TimedOut || !install.ExitCode.HasValue) return false;
            ReturnCodeKind k = SandboxReport.KindOf(install.ExitCode.Value, null);
            if (k != ReturnCodeKind.Success && k != ReturnCodeKind.SoftReboot && k != ReturnCodeKind.HardReboot) return false;
            return r.ArpLeft.Count > 0 || !hasUninstallCommand;
        }
    }
}
