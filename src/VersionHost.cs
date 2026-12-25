namespace PackVice
{
    using System;
    using System.Globalization;
    using Vice.Shared;

    // PackVice's side of the version chip and bar that are the same in every Vice tool (src/VersionCard.cs): the answers of
    // Updates in the words of the chip, and what Update installs. The window's side is in Ui.VersionHost.cs.
    public static class VersionHost
    {
        public const string StateArg = "--update";
        // The states a picture can show with --update.
        public static readonly string[] ShotStates = { "checking", "uptodate", "available", "failed", "off", "managed", "noinstall", "waiting", "untrusted" };
        // ready is another word for available, and offline for failed.

        // "17 December 2026" from the build date "2026-12-17", or empty.
        public static string BuildText(string buildDate)
        {
            DateTime d;
            if (string.IsNullOrEmpty(buildDate) || !DateTime.TryParseExact(buildDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return "";
            return d.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        }

        // The made-up answer of a picture for Settings > Updates, in the state that --update names.
        public static UpdateInfo ShotInfo(string state, string version, DateTime localNow)
        {
            DateTime day = localNow.Date;
            UpdateInfo r = new UpdateInfo();
            r.Latest = version;
            r.CheckedUtc = day.AddHours(8).AddMinutes(41).ToUniversalTime();
            string s = (state ?? "").ToLowerInvariant();
            if (s == "ready" || s == "available" || s == "noinstall")
            {
                r.Latest = NextMinor(version);
                r.Newer = true;
                r.Url = Updates.ReleasesUrl + "/tag/v" + r.Latest;
                return r;
            }
            if (s != "offline" && s != "failed" && s != "waiting" && s != "untrusted") return r;
            // A failed check, with the last good check the day before.
            r.CheckedUtc = day.AddDays(-1).AddHours(8).AddMinutes(41).ToUniversalTime();
            r.TriedUtc = day.AddHours(10).AddMinutes(5).ToUniversalTime();
            if (s == "waiting")
            {
                r.Wait = true;
                r.RetryUtc = day.AddHours(10).AddMinutes(42).ToUniversalTime();
                r.Error = UpdateReasons.WaitText(r.RetryUtc);
                r.Detail = "ProtocolError 403 rate limit";
            }
            else if (s == "untrusted")
            {
                r.Error = UpdateReasons.NotTrusted;
                r.Detail = "TrustFailure";
            }
            else
            {
                r.Error = UpdateReasons.NotReached;
                r.Detail = "ConnectFailure";
            }
            return r;
        }

        public static VersionCheck ToCard(UpdateInfo r)
        {
            if (r == null) return null;
            VersionCheck c = new VersionCheck();
            c.Latest = r.Latest;
            c.Newer = r.Error == null && r.Newer;
            c.Error = r.Error;
            c.Wait = r.Wait;
            c.CheckedUtc = r.CheckedUtc;
            return c;
        }

        // What Update installs after it looked at the release again: the new answer when it names a newer release, the
        // newer release on the card when the look failed, nothing when GitHub now says this is the latest version or
        // nothing newer was found before.
        public static UpdateInfo PickForInstall(UpdateInfo shown, UpdateInfo fresh)
        {
            if (fresh == null || fresh.Error != null) return shown != null && shown.Newer ? shown : null;
            return fresh.Newer ? fresh : null;
        }

        // The why of no check at all here: every reason of the update gate except the policy, which the chip shows by
        // itself as "Updates are managed by your organization".
        public static string Quiet(UpdateContext c)
        {
            if (c == null) return UpdateGate.NoWindow;
            bool policy = c.Policy;
            c.Policy = false;
            try { return UpdateGate.Reason(c); }
            finally { c.Policy = policy; }
        }

        // The made-up state of a picture: the chip and the bar as they look after the check, with no network. localNow is the local
        // time of the picture; the check is at 08:41 that day.
        public static void Shot(VersionCardModel m, string state, string version, DateTime localNow)
        {
            VersionCheck c = new VersionCheck();
            c.CheckedUtc = new DateTime(localNow.Year, localNow.Month, localNow.Day, 8, 41, 0, DateTimeKind.Local).ToUniversalTime();
            c.Latest = version;
            switch ((state ?? "").ToLowerInvariant())
            {
                case "checking": m.State = VersionCardState.Checking; return;
                case "offline":
                case "failed": c.Error = "GitHub could not be reached."; m.Last = c; m.State = VersionCardState.Failed; return;
                case "waiting":
                    c.Error = UpdateReasons.WaitText(new DateTime(localNow.Year, localNow.Month, localNow.Day, 10, 42, 0, DateTimeKind.Local).ToUniversalTime());
                    c.Wait = true;
                    m.Last = c;
                    m.State = VersionCardState.Failed;
                    return;
                case "untrusted": c.Error = UpdateReasons.NotTrusted; m.Last = c; m.State = VersionCardState.Failed; return;
                case "off": m.State = VersionCardState.Off; return;
                case "managed": m.State = VersionCardState.Managed; return;
                case "ready":
                case "available":
                case "noinstall":
                    c.Latest = NextMinor(version);
                    c.Newer = true;
                    m.Last = c;
                    m.State = VersionCardState.Available;
                    return;
                default: m.Last = c; m.State = VersionCardState.UpToDate; return;
            }
        }

        // 3.0.3 gives 3.1.0, for the picture of a newer version.
        public static string NextMinor(string version)
        {
            string[] p = (version ?? "").Split('.');
            int major, minor;
            if (p.Length < 2 || !int.TryParse(p[0], out major) || !int.TryParse(p[1], out minor)) return "3.1.0";
            return major + "." + (minor + 1) + ".0";
        }
    }
}
