namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    // What a new version of a library app would look like, and what the user should look at.
    public sealed class NewVersionPlan
    {
        public AppPackage Package;
        public List<string> Changes = new List<string>();
        public List<string> Warnings = new List<string>();
        public string OldVersion, NewVersion;
    }

    // Plans the next version of a library app from the new setup file: the old commands and rules carry over, with the
    // file name, version and MSI product code replaced.
    public static class NewVersionPlanner
    {
        // guessed: what Services.GuessPackage (or the winget builder) read from the new setup file. May be null.
        public static NewVersionPlan Plan(LibraryApp app, string newSetupPath, AppPackage guessed)
        {
            if (app == null) throw new ArgumentNullException("app");
            if (string.IsNullOrEmpty(newSetupPath)) throw new ArgumentNullException("newSetupPath");
            NewVersionPlan plan = new NewVersionPlan();
            LibraryVersion old = app.Latest;
            AppPackage p = LibraryStore.PackageFor(app, old, null);
            plan.Package = p;
            plan.OldVersion = old == null ? null : old.Version;

            // A new build and new source facts: nothing of the old version's files carries over.
            p.IntuneWinPath = null;
            p.InstallerSha256 = null;
            p.WingetVersion = null;
            p.InstallerUrl = null;
            p.LibraryAppId = app.Id;

            if (old == null) plan.Warnings.Add("This app has no version yet. Check every field.");
            if (guessed == null) plan.Warnings.Add("The new setup file could not be read. Check the version, the commands and the rules.");

            string oldFile = old == null ? null : LastPart(old.SetupFile);
            string newFile = Path.GetFileName(newSetupPath);
            p.SourceFolder = Path.GetDirectoryName(newSetupPath);
            p.SetupFile = newFile;
            if (!string.IsNullOrEmpty(oldFile) && !string.Equals(oldFile, newFile, StringComparison.Ordinal))
                plan.Changes.Add("Setup file: " + old.SetupFile + " to " + newFile);
            if (File.Exists(newSetupPath)) p.InstallerSha256 = LibraryStore.HashFile(newSetupPath);

            if (guessed != null)
            {
                if (!string.IsNullOrEmpty(guessed.WingetVersion)) p.WingetVersion = guessed.WingetVersion;
                if (!string.IsNullOrEmpty(guessed.InstallerUrl)) p.InstallerUrl = guessed.InstallerUrl;
                if (!string.IsNullOrEmpty(guessed.InstallerSha256)) p.InstallerSha256 = guessed.InstallerSha256;
            }

            Version(plan, old, guessed);
            Commands(plan, old, oldFile, newFile, guessed);
            Rules(plan, old, guessed);
            plan.NewVersion = p.Version;
            if (app.Template != null && (app.Template.Requirements.Count > 0 || app.Template.Assignments.Count > 0 || app.Template.ReturnCodes.Count > 0))
                plan.Changes.Add("Requirements, return codes and assignments carry over.");
            return plan;
        }

        static void Version(NewVersionPlan plan, LibraryVersion old, AppPackage guessed)
        {
            AppPackage p = plan.Package;
            string nv = guessed == null ? null : guessed.Version;
            if (string.IsNullOrEmpty(nv))
            {
                p.Version = null;
                plan.Warnings.Add("No version was found in the new setup file. Type the version.");
                return;
            }
            p.Version = nv;
            if (old == null || string.IsNullOrEmpty(old.Version)) return;
            int c = WingetVersion.Compare(nv, old.Version);
            if (c > 0) plan.Changes.Add("Version: " + old.Version + " to " + nv);
            else plan.Warnings.Add("The version " + nv + " is not higher than the newest version in the library (" + old.Version + "). Check it.");
        }

        static void Commands(NewVersionPlan plan, LibraryVersion old, string oldFile, string newFile, AppPackage guessed)
        {
            AppPackage p = plan.Package;
            string oldCode = old == null ? null : old.ProductCode;
            if (string.IsNullOrEmpty(oldCode) && old != null)
            {
                foreach (AppRule r in old.Detection)
                    if (r.Kind == RuleKind.MsiProductCode && !string.IsNullOrEmpty(r.ProductCode)) { oldCode = r.ProductCode; break; }
            }
            string newCode = guessed == null ? null : guessed.ProductCode;
            bool codeChanges = !string.IsNullOrEmpty(oldCode) && !string.IsNullOrEmpty(newCode) && !string.Equals(oldCode, newCode, StringComparison.OrdinalIgnoreCase);

            string beforeInstall = p.InstallCommand, beforeUninstall = p.UninstallCommand;
            if (!string.IsNullOrEmpty(oldFile) && !string.Equals(oldFile, newFile, StringComparison.Ordinal))
            {
                p.InstallCommand = ReplaceNoCase(p.InstallCommand, oldFile, newFile);
                p.UninstallCommand = ReplaceNoCase(p.UninstallCommand, oldFile, newFile);
            }
            if (codeChanges)
            {
                p.InstallCommand = ReplaceNoCase(p.InstallCommand, oldCode, newCode);
                p.UninstallCommand = ReplaceNoCase(p.UninstallCommand, oldCode, newCode);
                plan.Changes.Add("Product code: " + oldCode + " to " + newCode);
            }
            if (guessed != null)
            {
                if (guessed.IsMsi) p.IsMsi = true;
                if (!string.IsNullOrEmpty(newCode)) p.ProductCode = newCode;
                if (!string.IsNullOrEmpty(guessed.UpgradeCode)) p.UpgradeCode = guessed.UpgradeCode;
                if (string.IsNullOrEmpty(p.InstallCommand) && !string.IsNullOrEmpty(guessed.InstallCommand))
                {
                    p.InstallCommand = guessed.InstallCommand;
                    plan.Changes.Add("Install command taken from the new setup file.");
                }
                if (string.IsNullOrEmpty(p.UninstallCommand) && !string.IsNullOrEmpty(guessed.UninstallCommand))
                {
                    p.UninstallCommand = guessed.UninstallCommand;
                    plan.Changes.Add("Uninstall command taken from the new setup file.");
                }
            }
            if (!string.Equals(beforeInstall, p.InstallCommand, StringComparison.Ordinal) && !string.IsNullOrEmpty(beforeInstall))
                plan.Changes.Add("Install command: " + p.InstallCommand);
            if (!string.Equals(beforeUninstall, p.UninstallCommand, StringComparison.Ordinal) && !string.IsNullOrEmpty(beforeUninstall))
                plan.Changes.Add("Uninstall command: " + p.UninstallCommand);
            if (string.IsNullOrEmpty(p.InstallCommand)) plan.Warnings.Add("There is no install command. Type it.");
            else if (p.InstallCommand.IndexOf(newFile, StringComparison.OrdinalIgnoreCase) < 0 && p.InstallCommand.IndexOf("msiexec", StringComparison.OrdinalIgnoreCase) < 0)
                plan.Warnings.Add("The install command does not mention " + newFile + ". Check it.");
        }

        static void Rules(NewVersionPlan plan, LibraryVersion old, AppPackage guessed)
        {
            AppPackage p = plan.Package;
            string oldVersion = old == null ? null : old.Version;
            string newVersion = p.Version;
            string newCode = guessed == null ? null : guessed.ProductCode;
            string oldCode = old == null ? null : old.ProductCode;
            bool versionChanges = !string.IsNullOrEmpty(newVersion) && !string.Equals(oldVersion, newVersion, StringComparison.OrdinalIgnoreCase);

            foreach (AppRule r in p.Detection)
            {
                if (r.Kind == RuleKind.MsiProductCode)
                {
                    if (string.IsNullOrEmpty(newCode)) plan.Warnings.Add("The product code of the new setup file is not known. Check the detection rule.");
                    else if (!string.Equals(r.ProductCode, newCode, StringComparison.OrdinalIgnoreCase))
                    {
                        oldCode = r.ProductCode;
                        r.ProductCode = newCode;
                        plan.Changes.Add("Detection rule (product code): " + oldCode + " to " + newCode);
                    }
                }
                else if (r.Kind == RuleKind.File && r.FileCheck == FileCheck.Version && r.Op != CompareOp.NotConfigured)
                    ReplaceValue(plan, r, "file version", newVersion);
                else if (r.Kind == RuleKind.Registry && r.RegistryCheck == RegistryCheck.Version && r.Op != CompareOp.NotConfigured)
                    ReplaceValue(plan, r, "registry version", newVersion);
                else if (r.Kind == RuleKind.Registry && r.RegistryCheck == RegistryCheck.String && r.Op != CompareOp.NotConfigured && !string.IsNullOrEmpty(oldVersion) && string.Equals(r.Value, oldVersion, StringComparison.OrdinalIgnoreCase))
                    ReplaceValue(plan, r, "registry text", newVersion);
                if (!string.IsNullOrEmpty(oldCode) && !string.IsNullOrEmpty(newCode) && r.Kind == RuleKind.Registry && !string.IsNullOrEmpty(r.KeyPath) && r.KeyPath.IndexOf(oldCode, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    r.KeyPath = ReplaceNoCase(r.KeyPath, oldCode, newCode);
                    plan.Changes.Add("Detection rule (registry key): product code replaced.");
                }
            }

            if (!versionChanges || string.IsNullOrEmpty(oldVersion)) return;
            Mentions(plan, p.Detection, "detection", oldVersion);
            Mentions(plan, p.Requirements, "requirement", oldVersion);
        }

        static void ReplaceValue(NewVersionPlan plan, AppRule r, string what, string newVersion)
        {
            if (string.IsNullOrEmpty(newVersion))
            {
                plan.Warnings.Add("A detection rule compares the " + what + ", and the new version is not known. Check it.");
                return;
            }
            if (string.Equals(r.Value, newVersion, StringComparison.Ordinal)) return;
            plan.Changes.Add("Detection rule (" + what + "): " + (r.Value ?? "empty") + " to " + newVersion);
            r.Value = newVersion;
        }

        // Rules that still contain the old version in a script or a path.
        static void Mentions(NewVersionPlan plan, List<AppRule> rules, string kind, string oldVersion)
        {
            foreach (AppRule r in rules)
            {
                if (r.Kind == RuleKind.Script && Has(r.ScriptText, oldVersion))
                    plan.Warnings.Add("A " + kind + " script contains the old version " + oldVersion + ". Check it.");
                else if (r.Kind != RuleKind.Script && (Has(r.Path, oldVersion) || Has(r.FileOrFolder, oldVersion) || Has(r.KeyPath, oldVersion)))
                    plan.Warnings.Add("A " + kind + " rule has the old version " + oldVersion + " in its path. Check it.");
            }
        }

        static bool Has(string s, string part)
        {
            return !string.IsNullOrEmpty(s) && s.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // The last part of a path, whatever slash it uses.
        static string LastPart(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            int k = Math.Max(path.LastIndexOf('\\'), path.LastIndexOf('/'));
            return k < 0 ? path : path.Substring(k + 1);
        }

        static string ReplaceNoCase(string s, string find, string with)
        {
            if (string.IsNullOrEmpty(s) || string.IsNullOrEmpty(find)) return s;
            int at = s.IndexOf(find, StringComparison.OrdinalIgnoreCase);
            if (at < 0) return s;
            System.Text.StringBuilder b = new System.Text.StringBuilder();
            int from = 0;
            while (at >= 0)
            {
                b.Append(s, from, at - from).Append(with);
                from = at + find.Length;
                at = s.IndexOf(find, from, StringComparison.OrdinalIgnoreCase);
            }
            b.Append(s, from, s.Length - from);
            return b.ToString();
        }
    }
}
