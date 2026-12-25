namespace PackVice
{
    using System;

    // Classes that PageRegistry.Create finds by name in the tests.
    public class NotAPageForTests
    {
    }

    public class BrokenPageForTests
    {
        public BrokenPageForTests()
        {
            throw new InvalidOperationException("It broke.");
        }
    }
}

namespace PackVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    // Tests for the shell of F1b: the page registry, file routes, the sidebar fit, the history and the keys. No window is made.
    public static class ShellTests
    {
        public static void Run()
        {
            RegistryShape();
            RegistryKeysAndGroups();
            RegistryMissingClass();
            RegistryPolicy();
            RegistryHooks();
            Routes();
            SidebarFitSizes();
            SidebarFitInvariants();
            FoldRules();
            TopBar();
            History();
            Keys();
            PlaceStates();
            Narrow();
            EndOfOptions();
        }

        static void EndOfOptions()
        {
            StartOptions o = StartOptions.Parse(new string[] { "--page", "home", "--", "--x.msi", "--size=1x1", "b.msi" });
            T.Equal("home", o.Page, "options before -- still work");
            T.Equal(3, o.Paths.Length, "everything after -- is a file name");
            T.Equal("--x.msi", o.Paths[0], "a file name that starts with --");
            T.Equal("--size=1x1", o.Paths[1], "--key=value after -- is a file name");
            T.Equal(0, o.Ignored.Count, "nothing is ignored after --");
        }

        static void RegistryShape()
        {
            Dictionary<string, int> seen = new Dictionary<string, int>();
            foreach (PageInfo p in PageRegistry.All)
            {
                int n;
                seen.TryGetValue(p.Id, out n);
                seen[p.Id] = n + 1;
                T.Check(!string.IsNullOrEmpty(p.Title), "registry: title of " + p.Id);
                T.Check(!string.IsNullOrEmpty(p.ClassName), "registry: class of " + p.Id);
                T.Check(!string.IsNullOrEmpty(p.Hint), "registry: hint of " + p.Id);
                T.Check(p.Glyph != Glyph.None, "registry: glyph of " + p.Id);
            }
            foreach (KeyValuePair<string, int> kv in seen) T.Equal(1, kv.Value, "registry: id listed once " + kv.Key);
            T.Equal(PageIds.All.Length, PageRegistry.All.Length, "registry: same count as PageIds.All");
            foreach (string id in PageIds.All)
            {
                T.Check(seen.ContainsKey(id), "registry: PageIds id is listed " + id);
                T.Check(PageRegistry.Find(id) != null, "registry: Find " + id);
            }
            T.Check(PageRegistry.Find("nope") == null, "registry: Find of an unknown id is null");
            T.Check(PageRegistry.Find(null) == null, "registry: Find of null is null");
            T.Equal(SidebarFit.Pages, PageRegistry.All.Length, "registry: SidebarFit counts the pages");
        }

        static void RegistryKeysAndGroups()
        {
            Dictionary<string, bool> keys = new Dictionary<string, bool>();
            int bottom = 0;
            foreach (PageInfo p in PageRegistry.All)
            {
                if (p.Keys != null)
                {
                    T.Check(!keys.ContainsKey(p.Keys), "registry: key used once " + p.Keys);
                    keys[p.Keys] = true;
                }
                bool known = p.Group == PageGroups.Start || p.Group == PageGroups.Inspect || p.Group == PageGroups.Build || p.Group == PageGroups.Intune || p.Group == PageGroups.Bottom;
                T.Check(known, "registry: known group of " + p.Id);
                if (p.Group == PageGroups.Bottom) bottom++;
            }
            T.Equal(1, bottom, "registry: one page in the bottom zone");
            T.Equal(PageIds.Settings, PageRegistry.ForKey("Ctrl+,").Id, "registry: Ctrl+, is Settings");
            for (int i = 1; i <= 9; i++) T.Check(PageRegistry.ForKey("Alt+" + i) != null, "registry: Alt+" + i + " has a page");
            T.Equal(PageIds.Home, PageRegistry.ForKey("Alt+1").Id, "registry: Alt+1");
            T.Equal(PageIds.Publish, PageRegistry.ForKey("Alt+9").Id, "registry: Alt+9");
            T.Check(PageRegistry.ForKey("Alt+0") == null, "registry: Alt+0 has none");
            T.Check(PageRegistry.ForKey(null) == null, "registry: null key");
            // The order of the table: groups stay together.
            string last = null;
            List<string> done = new List<string>();
            foreach (PageInfo p in PageRegistry.All)
            {
                if (p.Group != last)
                {
                    T.Check(!done.Contains(p.Group), "registry: group is one block " + p.Group);
                    done.Add(p.Group);
                    last = p.Group;
                }
            }
        }

        static void RegistryMissingClass()
        {
            string problem;
            // The pages of other packages are not in this build of the tests.
            PageInfo publish = PageRegistry.Find(PageIds.Publish);
            ToolPage page = null;
            Exception thrown = null;
            try { page = PageRegistry.Create(publish, null, out problem); }
            catch (Exception ex) { thrown = ex; problem = null; }
            T.Check(thrown == null, "registry: a missing class does not throw");
            page = PageRegistry.Create(publish, null, out problem);
            T.Check(page == null, "registry: a missing class gives no page");
            T.Check(problem != null && problem.IndexOf("Not available in this build", StringComparison.Ordinal) >= 0, "registry: the problem says not available: " + problem);
            T.Check(!PageRegistry.Available(publish), "registry: a missing class is not available");
            T.Check(PageRegistry.Problem(publish) != null, "registry: Problem for a missing class");

            PageInfo ghost = new PageInfo("ghost", "Ghost", PageGroups.Build, "NoSuchPageAnywhere", Glyph.Gear, null, null, "A page that is not there.", "");
            page = PageRegistry.Create(ghost, null, out problem);
            T.Check(page == null && problem != null, "registry: unknown class name");

            PageInfo notPage = new PageInfo("np", "Not a page", PageGroups.Build, "NotAPageForTests", Glyph.Gear, null, null, "x", "");
            thrown = null;
            try { page = PageRegistry.Create(notPage, null, out problem); }
            catch (Exception ex) { thrown = ex; problem = null; }
            T.Check(thrown == null && page == null && problem != null, "registry: a class that is not a page gives a problem: " + problem);

            PageInfo broken = new PageInfo("br", "Broken", PageGroups.Build, "BrokenPageForTests", Glyph.Gear, null, null, "x", "");
            thrown = null;
            try { page = PageRegistry.Create(broken, null, out problem); }
            catch (Exception ex) { thrown = ex; problem = null; }
            T.Check(thrown == null && page == null, "registry: a constructor that throws does not throw out");
            T.Check(problem != null && problem.IndexOf("It broke.", StringComparison.Ordinal) >= 0, "registry: the problem has the message: " + problem);

            thrown = null;
            try { page = PageRegistry.Create(null, null, out problem); }
            catch (Exception ex) { thrown = ex; problem = null; }
            T.Check(thrown == null && page == null && problem != null, "registry: null info");
        }

        static void RegistryPolicy()
        {
            Func<string, object> old = Policy.Source;
            try
            {
                Policy.Source = delegate (string name) { return name == PolicyNames.DisableWinget ? (object)1 : null; };
                T.Check(PageRegistry.HiddenByPolicy(PageRegistry.Find(PageIds.Winget)), "registry: Winget is hidden by DisableWinget");
                T.Check(!PageRegistry.HiddenByPolicy(PageRegistry.Find(PageIds.Publish)), "registry: Publish stays when only Winget is off");
                string problem = PageRegistry.Problem(PageRegistry.Find(PageIds.Winget));
                T.Check(problem != null && problem.IndexOf("organization", StringComparison.Ordinal) >= 0, "registry: the policy problem says organization");
                T.Check(!PageRegistry.Available(PageRegistry.Find(PageIds.Winget)), "registry: a hidden page is not available");
                Policy.Source = delegate (string name) { return name == PolicyNames.DisableGraphSignIn ? (object)1 : null; };
                T.Check(PageRegistry.HiddenByPolicy(PageRegistry.Find(PageIds.Publish)), "registry: Publish is hidden by DisableGraphSignIn");
                Policy.Source = delegate (string name) { return null; };
                T.Check(!PageRegistry.HiddenByPolicy(PageRegistry.Find(PageIds.Winget)), "registry: nothing hidden without a policy");
            }
            finally { Policy.Source = old; }
        }

        static void RegistryHooks()
        {
            Exception thrown = null;
            List<string> failed = null;
            try { failed = StartupHooks.Run(); }
            catch (Exception ex) { thrown = ex; }
            T.Check(thrown == null && failed != null, "hooks: missing hook classes do not throw");
            T.Equal(3, StartupHooks.Classes.Length, "hooks: three classes");
            T.Equal("ClassicHooks", StartupHooks.Classes[0], "hooks: order starts with ClassicHooks");
            thrown = null;
            try { SettingsRegistry.Create(); }
            catch (Exception ex) { thrown = ex; }
            T.Check(thrown == null, "settings registry: missing section classes do not throw");
            T.Equal(11, SettingsRegistry.Sections.Length, "settings registry: eleven sections");
            T.Equal("SignInSettings", SettingsRegistry.Sections[0], "settings registry: sign-in first");
        }

        static void Routes()
        {
            T.Equal(PageIds.MsiEditor, FileRoutes.PageFor(@"C:\x\Example Notes.msi"), "routes: msi");
            T.Equal(PageIds.MsiEditor, FileRoutes.PageFor(@"C:\x\Example Notes.MSI"), "routes: MSI upper case");
            T.Equal(PageIds.MsiEditor, FileRoutes.PageFor(@"C:\x\changes.mst"), "routes: mst");
            T.Equal(PageIds.IntunePackage, FileRoutes.PageFor(@"C:\x\ExampleNotes.intunewin"), "routes: intunewin");
            T.Equal(PageIds.BuildMsi, FileRoutes.PageFor(@"C:\x\project.pvproj"), "routes: pvproj");
            T.Equal(PageIds.Library, FileRoutes.PageFor(@"C:\x\Example Notes.pvapp"), "routes: pvapp");
            foreach (string ext in ScriptCompiler.Extensions) T.Equal(PageIds.Script, FileRoutes.PageFor("C:\\x\\run" + ext), "routes: script " + ext);
            T.Equal(PageIds.Script, FileRoutes.PageFor(@"C:\x\run.PS1"), "routes: script upper case");
            T.Equal(PageIds.Analyze, FileRoutes.PageFor(@"C:\x\setup.exe"), "routes: exe");
            T.Equal(PageIds.Analyze, FileRoutes.PageFor(@"C:\x\lib.dll"), "routes: dll");
            T.Equal(PageIds.Analyze, FileRoutes.PageFor(@"C:\x\notes.txt"), "routes: other file");
            T.Equal(PageIds.Analyze, FileRoutes.PageFor(@"C:\x\noextension"), "routes: no extension");
            T.Equal(PageIds.Analyze, FileRoutes.PageFor(""), "routes: empty");
            T.Equal(PageIds.Analyze, FileRoutes.PageFor(null), "routes: null");
            T.Equal(PageIds.MsiEditor, FileRoutes.PageFor("\"C:\\x\\quoted.msi\""), "routes: quoted path");
            string dir = Path.Combine(Path.GetTempPath(), "pv-routes-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try { T.Equal(PageIds.BuildMsi, FileRoutes.PageFor(dir), "routes: folder"); }
            finally { Directory.Delete(dir); }
        }

        static void SidebarFitSizes()
        {
            int row;
            bool labels, scrolls;
            SidebarFit.Fit(1080, 1f, out row, out labels, out scrolls);
            T.Check(row == 36 && labels && !scrolls, "fit 1080: 36 px rows, labels, no scroll (" + row + ")");
            SidebarFit.Fit(900, 1f, out row, out labels, out scrolls);
            T.Check(row == 36 && labels && !scrolls, "fit 900: 36 px rows, labels, no scroll (" + row + ")");
            SidebarFit.Fit(768, 1f, out row, out labels, out scrolls);
            T.Check(row == 28 && labels && !scrolls, "fit 768: 28 px rows, labels, no scroll (" + row + ")");
            SidebarFit.Fit(600, 1f, out row, out labels, out scrolls);
            T.Check(row == 28 && !labels && scrolls, "fit 600: 28 px rows, no labels, the list scrolls (" + row + ")");
            SidebarFit.Fit(650, 1f, out row, out labels, out scrolls);
            T.Check(row == 28 && !labels && !scrolls, "fit 650: 28 px rows, no labels, no scroll (" + row + ")");
            SidebarFit.Fit(500, 1f, out row, out labels, out scrolls);
            T.Check(row == 28 && !labels && scrolls, "fit 500: 28 px rows, no labels, the list scrolls");
            SidebarFit.Fit(768, 1f, true, out row, out labels, out scrolls);
            T.Check(!labels && !scrolls, "fit folded: no labels");
            SidebarFit.Fit(0, 1f, out row, out labels, out scrolls);
            T.Check(scrolls, "fit 0: scrolls");
            SidebarFit.Fit(900, 0f, out row, out labels, out scrolls);
            T.Check(row == 36, "fit: a scale of 0 counts as 1");
            T.Equal(3, SidebarFit.BottomRows + 1, "fit: Settings, Help and Fold below the list");
        }

        static void SidebarFitInvariants()
        {
            float[] scales = { 1f, 1.25f, 1.5f, 2f };
            foreach (float scale in scales)
            {
                for (int h = 300; h <= 1400; h += 20)
                {
                    int row;
                    bool labels, scrolls;
                    SidebarFit.Fit(h, scale, out row, out labels, out scrolls);
                    if (!scrolls) T.Check(SidebarFit.Need(row, scale, labels) <= h, "fit: the rows fit at " + h + " scale " + scale);
                    T.Check(row >= (int)Math.Round(28 * scale) && row <= (int)Math.Round(36 * scale), "fit: row height in range at " + h);
                    // The labels go only when even the smallest rows with labels do not fit.
                    if (!labels) T.Check(SidebarFit.Need((int)Math.Round(28 * scale), scale, true) > h, "fit: labels stay while they fit at " + h);
                    int frow;
                    bool flabels, fscrolls;
                    SidebarFit.Fit(h, scale, true, out frow, out flabels, out fscrolls);
                    T.Check(!flabels, "fit folded: no labels at " + h);
                    if (!fscrolls) T.Check(SidebarFit.Need(frow, scale, false) <= h, "fit folded: rows fit at " + h);
                }
            }
        }

        static void FoldRules()
        {
            T.Check(ShellFold.ShouldFold(1100, false, 1.0), "fold: narrow window folds by itself");
            T.Check(!ShellFold.ShouldFold(1300, false, 1.0), "fold: wide window follows the saved choice (open)");
            T.Check(ShellFold.ShouldFold(1300, true, 1.0), "fold: wide window follows the saved choice (folded)");
            T.Check(!ShellFold.ShouldFold(1100, false, 1.0, true), "fold: Ctrl+B opened it in a narrow window");
            T.Check(ShellFold.IsNarrow(1199, 1.0) && !ShellFold.IsNarrow(1200, 1.0), "fold: 1200 px is the limit");
            T.Check(ShellFold.IsNarrow(1799, 1.5) && !ShellFold.IsNarrow(1800, 1.5), "fold: the limit scales");
        }

        static void TopBar()
        {
            T.Equal(TopBarFit.Full, TopBarFit.Mode(1200, 1f), "top bar: full");
            T.Equal(TopBarFit.Compact, TopBarFit.Mode(900, 1f), "top bar: compact");
            T.Equal(TopBarFit.Tight, TopBarFit.Mode(700, 1f), "top bar: tight");
            T.Equal(TopBarFit.Compact, TopBarFit.Mode(1200, 1.5f), "top bar: scaled");
            T.Equal(TopBarFit.Tight, TopBarFit.Mode(1100, 1.5f), "top bar: scaled and narrow");
        }

        static void History()
        {
            PlaceHistory h = new PlaceHistory();
            T.Check(!h.CanBack && !h.CanForward && h.Current == null, "history: starts empty");
            h.Visit(PlaceEntry.ForPage(PageIds.Home, null));
            h.Visit(PlaceEntry.ForPage(PageIds.Analyze, "a=1"));
            h.Visit(PlaceEntry.ForPage(PageIds.Sign, null));
            T.Check(h.CanBack && !h.CanForward, "history: back only");
            T.Equal(PageIds.Analyze, h.Back().PageId, "history: back to Analyze");
            T.Equal("a=1", h.Current.State, "history: state is kept");
            T.Check(h.CanForward, "history: can go forward");
            h.Visit(PlaceEntry.ForPage(PageIds.Script, null));
            T.Check(!h.CanForward, "history: a new page drops what was ahead");
            T.Equal(3, h.Count, "history: count after dropping");
            h.Visit(PlaceEntry.ForPage(PageIds.Script, "x=2"));
            T.Equal(3, h.Count, "history: the same page replaces the entry");
            T.Equal("x=2", h.Current.State, "history: replaced state");
            T.Equal(PageIds.Script, h.Forward() == null ? PageIds.Script : "moved", "history: no forward at the end");
            h.RemovePage(PageIds.Analyze);
            T.Equal(2, h.Count, "history: RemovePage");
            T.Equal(PageIds.Script, h.Current.PageId, "history: still on Script");
            h.Clear();
            T.Check(h.Count == 0 && !h.CanBack, "history: clear");
            for (int i = 0; i < PlaceHistory.Max + 10; i++) h.Visit(PlaceEntry.ForPage("p" + i, null));
            T.Equal(PlaceHistory.Max, h.Count, "history: at most Max entries");
            T.Equal("p" + (PlaceHistory.Max + 9), h.Current.PageId, "history: the newest stays");
            h.Visit(null);
            T.Equal(PlaceHistory.Max, h.Count, "history: null is ignored");
        }

        static void Keys()
        {
            const int Alt = 0x40000, Ctrl = 0x20000, Shift = 0x10000;
            T.Equal("Alt+1", ShellKeys.PageKey(Alt | 0x31), "keys: Alt+1");
            T.Equal("Alt+9", ShellKeys.PageKey(Alt | 0x39), "keys: Alt+9");
            T.Check(ShellKeys.PageKey(Alt | 0x30) == null, "keys: Alt+0 is not a page");
            T.Check(ShellKeys.PageKey(0x31) == null, "keys: 1 alone is not a page");
            T.Check(ShellKeys.PageKey(Ctrl | 0x31) == null, "keys: Ctrl+1 is not a page");
            T.Check(ShellKeys.PageKey(Alt | Shift | 0x31) == null, "keys: Alt+Shift+1 is not a page");
            T.Equal("Ctrl+,", ShellKeys.PageKey(Ctrl | 0xBC), "keys: Ctrl+,");
        }

        static void PlaceStates()
        {
            string s = PlaceState.Make("tab", "checks", "name", "a;b", "empty", "");
            T.Equal("checks", PlaceState.Get(s, "tab"), "state: value");
            T.Equal("a,b", PlaceState.Get(s, "name"), "state: semicolon replaced");
            T.Check(PlaceState.Get(s, "empty") == null, "state: empty value is left out");
            T.Check(PlaceState.Get(null, "tab") == null, "state: null state");
            T.Check(PlaceState.Make("a", "") == null, "state: nothing to say");
        }

        static void Narrow()
        {
            bool[] hidden = NarrowFit.Hidden(new int[] { 50, 50, 50 }, new int[] { 2, 1 }, 20, 150);
            T.Check(!hidden[0] && !hidden[1] && !hidden[2], "narrow: all fit");
            hidden = NarrowFit.Hidden(new int[] { 50, 50, 50 }, new int[] { 2, 1 }, 20, 130);
            T.Check(!hidden[0] && !hidden[1] && hidden[2], "narrow: the first in the order folds first");
            T.Equal(100, NarrowFit.Capped(200, 100), "narrow: capped");
            T.Equal(20, NarrowFit.Inside(10, 50, 20, 100), "narrow: inside, left edge");
        }
    }
}
