namespace PackVice
{
    using System;
    using System.IO;
    using System.Threading;

    // There is no way to sign in without a person.
    public sealed class SignInNeededException : Exception
    {
        public SignInNeededException(string message) : base(message) { }
    }

    // What the command line and the update watch need to reach Intune. Tests replace the parts.
    public static class Automation
    {
        public const string NoSignIn = "There is no sign-in to use. Set up an app sign-in (PackVice signin app, or Settings > Automation), or sign in once in PackVice with Stay signed in turned on.";

        public static Func<AppSignInStore> SignInStore = AppSignInStore.Default;
        public static Func<ITokenEndpoint> Endpoint = delegate () { return new GraphTokenEndpoint(); };
        // The sign-in that Stay signed in saved, or null.
        public static Func<ITokenSource> SavedAccount = RestoreAccount;
        public static Func<ITokenSource, Action<string>, IGraphClient> Graph = delegate (ITokenSource t, Action<string> log)
        {
            GraphClient g = new GraphClient(t);
            g.Log = log;
            return g;
        };
        public static Func<IBlobTransport> Blob = delegate () { return new HttpBlobTransport(); };
        public static Func<DateTime> Clock = delegate () { return DateTime.UtcNow; };

        static ITokenSource RestoreAccount()
        {
            Account a = SignInConfig.NewAccount();
            return a.TryRestore() ? a : null;
        }

        // The app sign-in when there is one, else the saved sign-in of the user. Asks for a token once, so that a sign-in
        // that does not work is found before anything is done.
        public static ITokenSource SignIn()
        {
            if (SignInConfig.Disabled) throw new SignInNeededException("Sign-in to Intune is turned off by your organization.");
            ITokenSource source = null;
            try
            {
                if (!Policy.IsOn(PolicyNames.DisableAppSignIn))
                {
                    AppSignInInfo info = SignInStore().Load();
                    if (info != null) source = new AppCredential(info, Endpoint(), null, Clock);
                }
                if (source == null) source = SavedAccount();
                if (source == null) throw new SignInNeededException(NoSignIn);
                source.AccessToken();
                return source;
            }
            catch (GraphException ex) { throw new SignInNeededException(ex.Message); }
        }

        public static IntunePublisher Publisher(IGraphClient graph, CancellationToken cancel)
        {
            return new IntunePublisher(graph, Blob(), Clock, delegate (int ms)
            {
                if (Sleep != null) Sleep(ms);
                else cancel.WaitHandle.WaitOne(ms);
            });
        }

        // Tests set it, so that waits for Intune take no time.
        public static Action<int> Sleep;

        // The fingerprint of what an .intunewin really holds: it is unpacked to a temporary folder and read there.
        public static string Fingerprint(string intunewin, AppPackage p, Action<string> log)
        {
            string work = Path.Combine(Path.Combine(Path.GetTempPath(), "PackVice"), "fp-" + Guid.NewGuid().ToString("N"));
            try
            {
                IntuneWin.Extract(intunewin, work, log ?? delegate (string s) { });
                return PackageFingerprint.Compute(work, p);
            }
            finally
            {
                try { if (Directory.Exists(work)) Directory.Delete(work, true); }
                catch (Exception) { }
            }
        }

        // The app of the library by id, else by name. null when there is none or the name is used twice.
        public static LibraryApp FindApp(LibraryStore store, string idOrName, out string problem)
        {
            problem = null;
            LibraryApp found = null;
            int named = 0;
            foreach (LibraryApp a in store.List(null))
            {
                if (string.Equals(a.Id, idOrName, StringComparison.OrdinalIgnoreCase)) return a;
                if (string.Equals(a.Name, idOrName, StringComparison.OrdinalIgnoreCase)) { found = a; named++; }
            }
            if (named == 1) return found;
            problem = named == 0 ? "There is no app \"" + idOrName + "\" in the library (" + store.Root + ")."
                : "More than one app in the library is called \"" + idOrName + "\". Use its id.";
            return null;
        }
    }
}
