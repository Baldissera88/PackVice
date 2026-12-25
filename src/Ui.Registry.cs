namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Reflection;

    // One page of the sidebar.
    public sealed class PageInfo
    {
        public string Id, Title, Group, ClassName, Hint, Keywords, Keys;   // Keys: "Alt+1" or null
        public Glyph Glyph;
        public string HiddenByPolicy;                                      // a PolicyNames value, or null

        public PageInfo(string id, string title, string group, string className, Glyph glyph, string keys, string hiddenByPolicy, string hint, string keywords)
        {
            Id = id;
            Title = title;
            Group = group;
            ClassName = className;
            Glyph = glyph;
            Keys = keys;
            HiddenByPolicy = hiddenByPolicy;
            Hint = hint;
            Keywords = keywords;
        }
    }

    // Every page in sidebar order. Pages are found by class name when they are first shown, so this file compiles before
    // the pages exist: a page that is missing or fails to start is a greyed row, never a crash.
    public static class PageRegistry
    {
        public static readonly PageInfo[] All =
        {
            new PageInfo(PageIds.Home, "Home", PageGroups.Start, "HomePage", Glyph.Home, "Alt+1", null,
                "Start here: open a file, pick a task or go back to a recent file.", "start overview recent"),
            new PageInfo(PageIds.Library, "Library", PageGroups.Start, "LibraryPage", Glyph.Library, "Alt+2", null,
                "Apps you saved, with their versions, ready to package again.", "saved apps versions pvapp"),
            new PageInfo(PageIds.Analyze, "Analyze", PageGroups.Inspect, "AnalyzePage", Glyph.Search, "Alt+3", null,
                "Find the installer type, silent switches and MSI codes of a setup file.", "installer silent switches detection exe msi"),
            new PageInfo(PageIds.InstalledApps, "Installed apps", PageGroups.Inspect, "InstalledAppsPage", Glyph.Apps, "Alt+4", null,
                "List the apps installed on this PC or another, and copy their uninstall details.", "uninstall programs registry remote inventory"),
            new PageInfo(PageIds.Winget, "Winget", PageGroups.Inspect, "WingetPage", Glyph.Download, "Alt+5", PolicyNames.DisableWinget,
                "Look up an app in the winget catalog and download its installer.", "download catalog manifest package"),
            new PageInfo(PageIds.MsiEditor, "MSI editor", PageGroups.Inspect, "MsiEditorPage", Glyph.Rows, "Alt+6", null,
                "Edit MSI tables like Orca, or save your changes as an MST transform.", "orca tables mst transform"),
            new PageInfo(PageIds.MsiCompare, "Compare and check", PageGroups.Inspect, "MsiComparePage", Glyph.Merge, null, null,
                "Compare two MSI files, or check one for common problems.", "diff differences validate checks"),
            new PageInfo(PageIds.BuildMsi, "Build MSI", PageGroups.Build, "BuildMsiPage", Glyph.Build, "Alt+7", null,
                "Package files, an installer EXE or a script as a clean MSI.", "wrap package wix upgrade"),
            new PageInfo(PageIds.Capture, "Capture an install", PageGroups.Build, "CapturePage", Glyph.Follow, null, null,
                "Watch a setup run in a test machine and make an MSI or MSIX of what it changed.", "repackage repackager snapshot msix pvcap"),
            new PageInfo(PageIds.Script, "Script to EXE / MSI", PageGroups.Build, "ScriptPage", Glyph.Code, null, null,
                "Turn a script into an EXE, or into an MSI that runs it.", "powershell ps1 bat cmd vbs compile"),
            new PageInfo(PageIds.Resources, "EXE version and icon", PageGroups.Build, "ResourcesPage", Glyph.Image, null, null,
                "Change the version information and main icon of an EXE or DLL.", "icon version resources manifest"),
            new PageInfo(PageIds.Psadt, "PSADT package", PageGroups.Build, "PsadtPage", Glyph.Toolkit, null, null,
                "Make a PowerShell App Deployment Toolkit folder for an app.", "psadt toolkit deploy-application"),
            new PageInfo(PageIds.Sign, "Sign", PageGroups.Build, "SignPage", Glyph.Shield, null, null,
                "Sign files with your code signing certificate, and check signatures.", "certificate authenticode timestamp"),
            new PageInfo(PageIds.IntunePackage, "Intune package", PageGroups.Intune, "IntunePage", Glyph.Package, "Alt+8", null,
                "Create .intunewin files for Win32 apps, or open one to see what is inside.", "intunewin win32 content prep"),
            new PageInfo(PageIds.Sandbox, "Test in Sandbox", PageGroups.Intune, "SandboxPage", Glyph.Sandbox, null, null,
                "Install and uninstall an app in Windows Sandbox and see what happened.", "wsb test install uninstall verify"),
            new PageInfo(PageIds.Publish, "Publish to Intune", PageGroups.Intune, "PublishPage", Glyph.Cloud, "Alt+9", PolicyNames.DisableGraphSignIn,
                "Upload a package to Intune as a new app, an update or a replacement.", "graph upload tenant assign supersede"),
            new PageInfo(PageIds.Watch, "Update watch", PageGroups.Intune, "WatchPage", Glyph.Watch, null, PolicyNames.DisableUpdateWatch,
                "Look for new versions of your apps, test them and publish them in rings.", "update watch new version automatic pilot winget github schedule"),
            new PageInfo(PageIds.Settings, "Settings", PageGroups.Bottom, "SettingsPage", Glyph.Gear, "Ctrl+,", null,
                "Look, files, updates, privacy and the settings of each tool.", "options preferences theme policy")
        };

        public static PageInfo Find(string id)
        {
            if (id == null) return null;
            foreach (PageInfo p in All) if (p.Id == id) return p;
            return null;
        }

        // The page that opens with a key like "Alt+3", or null.
        public static PageInfo ForKey(string keys)
        {
            if (keys == null) return null;
            foreach (PageInfo p in All) if (p.Keys == keys) return p;
            return null;
        }

        static Type FindClass(PageInfo p)
        {
            if (p == null || string.IsNullOrEmpty(p.ClassName)) return null;
            try { return Type.GetType("PackVice." + p.ClassName, false); }
            catch (Exception) { return null; }
        }

        // An administrator turned the page off: it is not in the sidebar at all.
        public static bool HiddenByPolicy(PageInfo p)
        {
            return p != null && p.HiddenByPolicy != null && Policy.IsOn(p.HiddenByPolicy);
        }

        // The class is there and no policy hides the page.
        public static bool Available(PageInfo p)
        {
            return p != null && FindClass(p) != null && !HiddenByPolicy(p);
        }

        // Why a page is not available, or null.
        public static string Problem(PageInfo p)
        {
            if (p == null) return "This page is not known.";
            if (HiddenByPolicy(p)) return p.Title + " is turned off by your organization.";
            if (FindClass(p) == null) return p.Title + ": Not available in this build.";
            return null;
        }

        // Makes the page. On a problem it returns null and says why; it never throws.
        public static ToolPage Create(PageInfo p, IAppHost host, out string problem)
        {
            problem = Problem(p);
            if (problem != null) return null;
            try
            {
                object o = Activator.CreateInstance(FindClass(p));
                ToolPage page = o as ToolPage;
                if (page == null)
                {
                    problem = p.Title + ": the page class is not a page.";
                    return null;
                }
                page.Host = host;
                return page;
            }
            catch (Exception ex)
            {
                Exception inner = ex;
                TargetInvocationException tie = ex as TargetInvocationException;
                if (tie != null && tie.InnerException != null) inner = tie.InnerException;
                problem = p.Title + " could not start: " + inner.Message;
                return null;
            }
        }
    }

    // Which page opens a file or a folder.
    public static class FileRoutes
    {
        public static string PageFor(string path)
        {
            if (string.IsNullOrEmpty(path)) return PageIds.Analyze;
            string p = path.Trim().Trim('"');
            if (Directory.Exists(p)) return PageIds.BuildMsi;
            string ext = Path.GetExtension(p).ToLowerInvariant();
            if (ext == ".pvproj") return PageIds.BuildMsi;
            if (ext == ".msi" || ext == ".mst") return PageIds.MsiEditor;
            if (ext == ".intunewin") return PageIds.IntunePackage;
            if (ext == ".pvapp") return PageIds.Library;
            if (ext == ".msix" || ext == ".appx") return PageIds.Analyze;
            if (ext == ".pvcap") return PageIds.Capture;
            if (ext == ".pvblueprint") return PageIds.Settings;
            if (ScriptCompiler.IsScript(p)) return PageIds.Script;
            return PageIds.Analyze;
        }
    }

    // The ISettingsSection classes that feature packages provide, in the order the Settings page shows them.
    public static class SettingsRegistry
    {
        public static readonly string[] Sections = { "SignInSettings", "SandboxSettings", "PsadtSettings", "WingetSettings", "LibrarySettings", "ShellMenuSettings",
            "HyperVSettings", "TestGateSettings", "BlueprintSettings", "CaptureSettings", "AutomationSettings" };

        // The sections that exist in this build. A missing or broken class is left out.
        public static List<ISettingsSection> Create()
        {
            List<ISettingsSection> list = new List<ISettingsSection>();
            foreach (string name in Sections)
            {
                try
                {
                    Type t = Type.GetType("PackVice." + name, false);
                    if (t == null) continue;
                    ISettingsSection s = Activator.CreateInstance(t) as ISettingsSection;
                    if (s != null) list.Add(s);
                }
                catch (Exception) { }
            }
            return list;
        }
    }

    // Classes with "public static void Init()", called once at start-up before the window shows.
    public static class StartupHooks
    {
        public static readonly string[] Classes = { "ClassicHooks", "LocalHooks", "LibraryHooks" };

        // Returns the names of the hooks that threw, so the Activity panel can say so.
        public static List<string> Run()
        {
            List<string> failed = new List<string>();
            foreach (string name in Classes)
            {
                try
                {
                    Type t = Type.GetType("PackVice." + name, false);
                    if (t == null) continue;
                    MethodInfo m = t.GetMethod("Init", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
                    if (m != null) m.Invoke(null, null);
                }
                catch (Exception) { failed.Add(name); }
            }
            return failed;
        }
    }
}
