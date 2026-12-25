namespace PackVice
{
    using System;
    using System.Globalization;

    public enum WatchStep { None, Download, Build, Test, Publish, Widen }

    public sealed class WatchDecision
    {
        public WatchStep Step;
        // What happens next, or why nothing does.
        public string Text;

        public WatchDecision(WatchStep step, string text) { Step = step; Text = text; }
    }

    // The rules of the update watch, without files, network or a clock of its own.
    public static class WatchPlanner
    {
        // Takes in what a check found. A version newer than both the library and the one in hand starts the way again.
        // While a pilot runs nothing is replaced: the newer version is taken up when the pilot is widened.
        public static void Observe(WatchState s, string sourceNewest, string libraryNewest, DateTime nowUtc)
        {
            s.LastCheckUtc = nowUtc;
            if (string.IsNullOrEmpty(sourceNewest)) return;
            s.SourceNewest = sourceNewest;
            if (s.Stage == WatchStage.PilotPublished) return;

            bool inHand = s.Stage != WatchStage.Idle && s.Stage != WatchStage.Widened;
            if (inHand && s.Version != null)
            {
                if (WingetVersion.Compare(sourceNewest, s.Version) > 0) s.Restart(sourceNewest);
                // Somebody added a newer version by hand.
                else if (libraryNewest != null && WingetVersion.Compare(libraryNewest, s.LibraryVersion ?? s.Version) > 0
                    && WingetVersion.Compare(libraryNewest, sourceNewest) >= 0)
                {
                    s.Restart(null);
                    s.Stage = WatchStage.Idle;
                }
                return;
            }
            string have = libraryNewest;
            if (s.Version != null && (have == null || WingetVersion.Compare(s.Version, have) > 0)) have = s.Version;
            if (have == null || WingetVersion.Compare(sourceNewest, have) > 0) s.Restart(sourceNewest);
        }

        // manual: the person pressed Run next step, which also publishes without AutoPublish, ends a pilot early and tries a
        // blocked version again.
        public static WatchDecision Next(WatchConfig c, WatchState s, DateTime nowUtc, bool manual)
        {
            return Next(c, s, nowUtc, manual, c.PilotGroup);
        }

        // pilotGroup: the one that will be used, which can come from the app's blueprint (WatchRunner.PilotGroupOf).
        public static WatchDecision Next(WatchConfig c, WatchState s, DateTime nowUtc, bool manual, string pilotGroup)
        {
            WatchStage stage = s.Stage;
            if (stage == WatchStage.Blocked)
            {
                if (!manual) return new WatchDecision(WatchStep.None, "Blocked: " + s.Reason);
                stage = s.BlockedAt;
            }
            switch (stage)
            {
                case WatchStage.Found: return new WatchDecision(WatchStep.Download, "Download " + s.Version);
                case WatchStage.Downloaded: return new WatchDecision(WatchStep.Build, "Build the package of " + s.Version);
                case WatchStage.Built: return new WatchDecision(WatchStep.Test, "Test " + s.Version);
                case WatchStage.Tested:
                    if (string.IsNullOrEmpty(pilotGroup)) return new WatchDecision(WatchStep.None, "Choose a pilot group in Watch settings.");
                    if (!c.AutoPublish && !manual) return new WatchDecision(WatchStep.None, "Ready to publish to the pilot group. Use Run next step.");
                    return new WatchDecision(WatchStep.Publish, s.AssignPending ? "Assign " + s.Version + " to the pilot group" : "Publish " + s.Version + " to the pilot group");
                case WatchStage.PilotPublished:
                    DateTime due = s.PublishedUtc.AddDays(c.PilotDays);
                    string day = due.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture);
                    if (manual) return new WatchDecision(WatchStep.Widen, "Give it to everyone who had the old app");
                    if (nowUtc < due) return new WatchDecision(WatchStep.None, "Pilot until " + day);
                    if (!c.AutoPublish) return new WatchDecision(WatchStep.None, "The pilot is over. Use Run next step to widen it.");
                    return new WatchDecision(WatchStep.Widen, "Give it to everyone who had the old app");
                case WatchStage.Widened: return new WatchDecision(WatchStep.None, "Waiting for a newer version");
                default: return new WatchDecision(WatchStep.None, s.SourceNewest == null ? "Not checked yet" : "Up to date");
            }
        }

        public static string Label(WatchStage s)
        {
            switch (s)
            {
                case WatchStage.PilotPublished: return "Pilot";
                case WatchStage.Widened: return "Rolled out";
                case WatchStage.Idle: return "Waiting";
                default: return s.ToString();
            }
        }
    }
}
