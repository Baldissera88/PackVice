namespace PackVice
{
    using System;
    using System.Collections.Generic;

    // PackVice doc: writes the documentation of a library app version.
    public sealed class CliDoc : ICliCommand
    {
        public string Name { get { return "doc"; } }
        public string Usage { get { return "doc --app <id|name> [--version <v>] [--out <folder>] [--format html,md]"; } }

        public int Run(CliContext c)
        {
            string wanted, version, output, format;
            c.Options.TryGetValue("app", out wanted);
            c.Options.TryGetValue("version", out version);
            c.Options.TryGetValue("out", out output);
            c.Options.TryGetValue("format", out format);
            // Cli takes --version for a flag without a value, so "--version 4.2.0" leaves the number on its own.
            if (version == "true") version = c.Positional.Count > 0 ? c.Positional[0] : null;
            if (string.IsNullOrEmpty(wanted) || wanted == "true") return Wrong(c, "Give the app with --app <id|name>.");
            if (output == "true") return Wrong(c, "Give a folder after --out.");

            bool html = false, md = false;
            foreach (string part in (format ?? "html,md").Split(','))
            {
                string f = part.Trim().ToLowerInvariant();
                if (f == "html") html = true;
                else if (f == "md") md = true;
                else return Wrong(c, "--format is html, md or html,md.");
            }

            LibraryStore store = new LibraryStore(LibraryStore.ResolveRoot());
            LibraryApp app = store.Load(wanted);
            if (app == null)
            {
                List<LibraryApp> named = new List<LibraryApp>();
                foreach (LibraryApp a in store.List(null)) if (string.Equals(a.Name, wanted, StringComparison.OrdinalIgnoreCase)) named.Add(a);
                if (named.Count > 1)
                {
                    c.Err.WriteLine("More than one app is called " + wanted + ". Use the id.");
                    return CliExit.Failed;
                }
                if (named.Count == 1) app = named[0];
            }
            if (app == null)
            {
                c.Err.WriteLine("The app is not in the library: " + wanted);
                return CliExit.Failed;
            }
            LibraryVersion v = string.IsNullOrEmpty(version) ? app.Latest : app.Find(version);
            if (v == null)
            {
                c.Err.WriteLine(string.IsNullOrEmpty(version) ? "The app has no version." : "The app has no version " + version + ".");
                return CliExit.Failed;
            }
            c.Cancel.ThrowIfCancellationRequested();

            DocModel m = PackageDoc.Build(PackageDoc.ForLibrary(store, app, v, BlueprintStore.Default().List(null)));
            bool own = string.IsNullOrEmpty(output);
            string folder = own ? PackageDoc.FolderFor(store, app) : output;
            string name = PackageDoc.SafeName(own ? v.Version : LibraryStore.Slug(app.Name) + "-" + v.Version);
            List<string> files = PackageDoc.Write(m, folder, name, html, md);
            c.Data["files"] = files;
            foreach (string f in files) c.Out.WriteLine("Saved " + f);
            return CliExit.Ok;
        }

        int Wrong(CliContext c, string text)
        {
            c.Err.WriteLine(text + " Usage: PackVice " + Usage);
            return CliExit.Usage;
        }
    }
}
