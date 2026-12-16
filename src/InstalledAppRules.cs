namespace PackVice
{
    using System;

    // The detection rule and the package facts for an app found in the Uninstall key.
    public static class InstalledAppRules
    {
        public static AppRule Detection(InstalledApp a, out string note)
        {
            note = null;
            if (a == null) return null;
            if (a.IsMsi && !string.IsNullOrEmpty(a.ProductCode))
            {
                AppRule m = AppRule.MsiCode(a.ProductCode);
                return m;
            }
            AppRule r = new AppRule();
            r.Kind = RuleKind.Registry;
            r.KeyPath = RuleKeyPath(a);
            r.Check32On64 = a.View32;
            Version v;
            if (!string.IsNullOrEmpty(a.Version) && Version.TryParse(a.Version.Trim(), out v))
            {
                r.ValueName = "DisplayVersion";
                r.RegistryCheck = RegistryCheck.Version;
                r.Op = CompareOp.GreaterThanOrEqual;
                r.Value = a.Version.Trim();
            }
            else
            {
                r.RegistryCheck = RegistryCheck.Exists;
                note = "The version is missing or is not a plain version number, so the rule only checks that the key exists.";
            }
            if (a.Scope == InstalledScope.User)
            {
                string n = "This app is installed for one user. The rule works only for apps installed in the user context.";
                note = note == null ? n : n + " " + note;
            }
            return r;
        }

        // Machine apps stay under HKEY_LOCAL_MACHINE. Apps of one user use HKEY_CURRENT_USER, which Intune reads in the user context.
        public static string RuleKeyPath(InstalledApp a)
        {
            if (a.Scope == InstalledScope.Machine) return a.KeyPath;
            return "HKEY_CURRENT_USER\\" + RegPaths.Uninstall + "\\" + a.KeyName;
        }

        // A package to hand to Publish to Intune: identity, uninstall command and the detection rule. No files.
        public static AppPackage ToPackage(InstalledApp a)
        {
            AppPackage p = new AppPackage();
            p.Name = a.Name;
            p.Publisher = a.Publisher;
            p.Version = a.Version;
            p.IsMsi = a.IsMsi;
            p.ProductCode = a.ProductCode;
            string unote;
            p.UninstallCommand = UninstallGuess.For(a, out unote);
            string dnote;
            AppRule rule = Detection(a, out dnote);
            if (rule != null) p.Detection.Add(rule);
            if (a.Scope == InstalledScope.User) p.Context = InstallContext.User;
            // A 32-bit app runs on x64 Windows too, and "x86" alone in Intune means only 32-bit Windows.
            p.Architectures = a.View32 ? "x64,x86" : "x64";
            string notes = "Found in the Uninstall key.";
            if (unote != null) notes += " " + unote;
            if (dnote != null) notes += " " + dnote;
            p.Notes = notes;
            return p;
        }
    }
}
