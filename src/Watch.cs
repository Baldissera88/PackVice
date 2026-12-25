namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;

    // How one library app is watched. Kept in app.json under "watch".
    public sealed class WatchConfig
    {
        public const string Key = "watch";
        public const string Winget = "winget", GitHub = "github";
        public const string Supersede = "supersede", NewApp = "new";

        public string Source = Winget;
        public string GitHubRepo, AssetPattern;
        // Publish and widen without asking.
        public bool AutoPublish;
        public string Mode = Supersede;
        // update or replace
        public string SupersedenceType = "update";
        // The object ID of the group that gets the new version first.
        public string PilotGroup;
        public int PilotDays = 3;
        // sandbox or hyperv
        public string Environment = "sandbox";

        public static WatchConfig Read(LibraryApp app)
        {
            Dictionary<string, object> d = app == null || app.Extra == null ? null : Json.Get(app.Extra, Key) as Dictionary<string, object>;
            if (d == null) return null;
            WatchConfig c = new WatchConfig();
            c.Source = Json.Text(Json.Get(d, "source")) == GitHub ? GitHub : Winget;
            c.GitHubRepo = Json.Text(Json.Get(d, "gitHubRepo"));
            c.AssetPattern = Json.Text(Json.Get(d, "assetPattern"));
            object auto = Json.Get(d, "autoPublish");
            c.AutoPublish = auto is bool && (bool)auto;
            c.Mode = Json.Text(Json.Get(d, "mode")) == NewApp ? NewApp : Supersede;
            c.SupersedenceType = Json.Text(Json.Get(d, "supersedenceType")) == "replace" ? "replace" : "update";
            c.PilotGroup = Json.Text(Json.Get(d, "pilotGroup"));
            long? days = Json.Long(Json.Get(d, "pilotDays"));
            if (days.HasValue) c.PilotDays = (int)Math.Max(0, Math.Min(90, days.Value));
            c.Environment = Json.Text(Json.Get(d, "environment")) == "hyperv" ? "hyperv" : "sandbox";
            return c;
        }

        public void Write(LibraryApp app)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["source"] = Source;
            if (Source == GitHub)
            {
                d["gitHubRepo"] = GitHubRepo;
                d["assetPattern"] = AssetPattern;
            }
            d["autoPublish"] = AutoPublish;
            d["mode"] = Mode;
            d["supersedenceType"] = SupersedenceType;
            d["pilotGroup"] = PilotGroup;
            d["pilotDays"] = (long)PilotDays;
            d["environment"] = Environment;
            if (app.Extra == null) app.Extra = new Dictionary<string, object>();
            app.Extra[Key] = d;
        }

        public static void Remove(LibraryApp app)
        {
            if (app.Extra != null) app.Extra.Remove(Key);
        }

        public string SourceText(LibraryApp app)
        {
            return Source == GitHub ? "GitHub " + GitHubRepo : "winget " + app.WingetId;
        }

        // What keeps this app from being watched, or null.
        public string Problem(LibraryApp app)
        {
            if (Source == Winget && string.IsNullOrEmpty(app.WingetId)) return "The app has no winget ID. Set it in the library, or watch a GitHub repository.";
            if (Source == GitHub && GitHubReleases.Repository(GitHubRepo) == null) return "Enter the GitHub repository as owner/name.";
            return null;
        }
    }

    // Blocked and Idle are not steps on the way; the others come in this order.
    public enum WatchStage { Idle, Found, Downloaded, Built, Tested, PilotPublished, Widened, Blocked }

    // How far the newest version of one app has come. Kept in watch-state.json next to app.json.
    public sealed class WatchState
    {
        public const string FileName = "watch-state.json";

        public WatchStage Stage;
        // The version as the source names it, and as the library names it after Build.
        public string Version, LibraryVersion;
        public WatchStage BlockedAt;
        public string Reason;
        // What the source said at the last check, and what went wrong at the last run without blocking.
        public string SourceNewest, LastError;
        public string Url, Sha256, File;
        public string NewAppId, PreviousAppId;
        // The app is in Intune, but the pilot group does not have it yet.
        public bool AssignPending;
        public DateTime PublishedUtc = DateTime.MinValue, LastCheckUtc = DateTime.MinValue;

        // Starts over with a new version.
        public void Restart(string version)
        {
            Stage = WatchStage.Found;
            Version = version;
            BlockedAt = WatchStage.Idle;
            LibraryVersion = Reason = LastError = Url = Sha256 = File = NewAppId = PreviousAppId = null;
            AssignPending = false;
            PublishedUtc = DateTime.MinValue;
        }

        public void Block(string reason)
        {
            if (Stage != WatchStage.Blocked) BlockedAt = Stage;
            Stage = WatchStage.Blocked;
            Reason = reason;
        }

        public string ToJson()
        {
            JsonWriter w = new JsonWriter();
            w.Begin(null);
            w.Str("stage", Stage.ToString());
            w.Str("version", Version);
            w.Str("libraryVersion", LibraryVersion);
            w.Str("blockedAt", BlockedAt.ToString());
            w.Str("reason", Reason);
            w.Str("sourceNewest", SourceNewest);
            w.Str("lastError", LastError);
            w.Str("url", Url);
            w.Str("sha256", Sha256);
            w.Str("file", File);
            w.Str("newAppId", NewAppId);
            w.Str("previousAppId", PreviousAppId);
            w.Bool("assignPending", AssignPending);
            w.Str("publishedUtc", LibraryJson.Utc(PublishedUtc));
            w.Str("lastCheckUtc", LibraryJson.Utc(LastCheckUtc));
            w.End();
            return w.ToString();
        }

        public static WatchState Parse(string json)
        {
            Dictionary<string, object> d = Json.Parse(json) as Dictionary<string, object>;
            if (d == null) throw new FormatException("watch-state.json cannot be read.");
            WatchState s = new WatchState();
            s.Stage = StageOf(d, "stage");
            s.BlockedAt = StageOf(d, "blockedAt");
            s.Version = LibraryJson.Str(d, "version");
            s.LibraryVersion = LibraryJson.Str(d, "libraryVersion");
            s.Reason = LibraryJson.Str(d, "reason");
            s.SourceNewest = LibraryJson.Str(d, "sourceNewest");
            s.LastError = LibraryJson.Str(d, "lastError");
            s.Url = LibraryJson.Str(d, "url");
            s.Sha256 = LibraryJson.Str(d, "sha256");
            s.File = LibraryJson.Str(d, "file");
            s.NewAppId = LibraryJson.Str(d, "newAppId");
            s.PreviousAppId = LibraryJson.Str(d, "previousAppId");
            object pending = Json.Get(d, "assignPending");
            s.AssignPending = pending is bool && (bool)pending;
            s.PublishedUtc = LibraryJson.ParseUtc(LibraryJson.Str(d, "publishedUtc"));
            s.LastCheckUtc = LibraryJson.ParseUtc(LibraryJson.Str(d, "lastCheckUtc"));
            return s;
        }

        static WatchStage StageOf(Dictionary<string, object> d, string key)
        {
            string t = LibraryJson.Str(d, key);
            foreach (WatchStage s in Enum.GetValues(typeof(WatchStage)))
                if (s.ToString() == t) return s;
            return WatchStage.Idle;
        }

        // A damaged file is an error and not a fresh start, so that nothing is published twice.
        public static WatchState Load(string appFolder)
        {
            string f = Path.Combine(appFolder, FileName);
            if (!System.IO.File.Exists(f)) return new WatchState();
            return Parse(new UTF8Encoding(false).GetString(SafeIo.ReadLimited(f, SafeIo.MaxSmallFile)));
        }

        public void Save(string appFolder)
        {
            SafeIo.WriteAtomic(Path.Combine(appFolder, FileName), ToJson(), new UTF8Encoding(false));
        }
    }
}
