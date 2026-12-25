namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    // Publishes a version of a library app. It goes through the test gate like the window does.
    public sealed class CliPublish : ICliCommand
    {
        public string Name { get { return "publish"; } }
        public string Usage { get { return "publish --app <id|name> [--version <v>] --mode new|update|supersede [--target <appId>] [--supersedence update|replace] [--assign]"; } }

        static string Option(CliContext c, string key)
        {
            string v;
            return c.Options.TryGetValue(key, out v) ? v : null;
        }

        static int Wrong(CliContext c, string text)
        {
            c.Err.WriteLine(text);
            return CliExit.Usage;
        }

        public int Run(CliContext c)
        {
            string which = Option(c, "app"), version = Option(c, "version"), mode = (Option(c, "mode") ?? "").ToLowerInvariant();
            // Cli reads --version as a flag, so its value arrives as the first argument that is not an option.
            if (version == "true") version = c.Positional.Count > 0 ? c.Positional[0] : null;
            if (string.IsNullOrEmpty(which) || (mode != "new" && mode != "update" && mode != "supersede"))
                return Wrong(c, "Usage: PackVice " + Usage);
            string action = mode == "update" ? HandoffActions.PublishUpdate : mode == "supersede" ? HandoffActions.PublishSupersede : HandoffActions.PublishNew;

            LibraryStore store = LibraryHooks.StoreFactory();
            string problem;
            LibraryApp app = Automation.FindApp(store, which, out problem);
            if (app == null) return Wrong(c, problem);
            LibraryVersion v = string.IsNullOrEmpty(version) ? app.Latest : app.Find(version);
            if (v == null) return Wrong(c, app.Name + " has no version " + (version ?? "") + " in the library.");

            AppPackage p = store.ToPackage(app, v);
            string target = null;
            if (action != HandoffActions.PublishNew)
            {
                target = Option(c, "target") ?? (action == HandoffActions.PublishUpdate ? p.IntuneAppId : app.IntuneAppId);
                if (!Guids.IsGuid(target)) return Wrong(c, "Give the app in Intune with --target <appId>.");
            }
            else p.IntuneAppId = null;

            if (string.IsNullOrEmpty(p.IntuneWinPath) || !File.Exists(p.IntuneWinPath))
            {
                if (string.IsNullOrEmpty(p.SourceFolder) || !Directory.Exists(p.SourceFolder))
                    return Wrong(c, "This version has no .intunewin and no source folder that can be read.");
                p.IntuneWinPath = IntuneWin.Create(p.SourceFolder, p.SetupFile, store.BuildsFolder(app, v.Version), c.Job.Log);
                v.IntuneWin = "builds\\" + Path.GetFileName(Path.GetDirectoryName(p.IntuneWinPath)) + "\\" + Path.GetFileName(p.IntuneWinPath);
                store.Save(app);
            }

            string fingerprint = Automation.Fingerprint(p.IntuneWinPath, p, null);
            GateResult gate = PublishGate.Check(fingerprint, PublishGate.Store());
            c.Data["app"] = app.Name;
            c.Data["version"] = v.Version;
            c.Data["fingerprint"] = fingerprint;
            c.Data["overridden"] = gate.Overridden;
            if (!gate.Allowed)
            {
                c.Err.WriteLine(gate.Reason);
                return CliExit.GateBlocked;
            }
            if (gate.Overridden)
            {
                c.Job.Log("Publishing without a passed test, as Settings allows.");
                TestGate.RecordOverride(fingerprint, app.Name);
            }

            ITokenSource token;
            try { token = Automation.SignIn(); }
            catch (SignInNeededException ex)
            {
                c.Err.WriteLine(ex.Message);
                return CliExit.SignIn;
            }
            IGraphClient graph = Automation.Graph(token, c.Job.Log);

            PublishRequest r = new PublishRequest();
            r.Package = p;
            r.Info = IntuneWinFile.Read(p.IntuneWinPath);
            r.Mode = action;
            r.TargetAppId = target;
            string supersedence = Option(c, "supersedence");
            if (supersedence == "replace") r.SupersedenceType = "replace";
            r.Assign = c.Options.ContainsKey("assign") && p.Assignments.Count > 0;

            IntunePublisher publisher = Automation.Publisher(graph, c.Cancel);
            PublishResult result;
            try { result = publisher.Publish(r, c.Job); }
            catch (PublishException ex)
            {
                if (ex.AppId != null) c.Data["appId"] = ex.AppId;
                c.Data["halfMade"] = ex.CanDelete;
                c.Err.WriteLine(ex.Message + (ex.CanDelete ? " A half-made app is in Intune: " + ex.AppId + "." : ""));
                return ex.Cancelled ? CliExit.Cancelled : CliExit.Failed;
            }
            LibraryHooks.Record(result);
            c.Data["appId"] = result.AppId;
            c.Data["assigned"] = r.Assign;
            c.Out.WriteLine("Published " + app.Name + " " + v.Version + " (" + result.AppId + ").");
            if (c.Options.ContainsKey("assign") && !r.Assign) c.Out.WriteLine("The app has no assignments in the library, so none were sent.");
            return CliExit.Ok;
        }
    }
}
