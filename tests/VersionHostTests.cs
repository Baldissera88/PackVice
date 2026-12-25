namespace PackVice.Tests
{
    using System;
    using System.Globalization;
    using System.IO;
    using System.Net;
    using Vice.Shared;

    // The version chip and bar as PackVice uses them, why a check failed, the wait GitHub asks for, and the pictures.
    public static class VersionHostTests
    {
        static readonly DateTime Noon = new DateTime(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);

        sealed class Host : IVersionHost
        {
            public string Product { get { return AppInfo.Name; } }
            public string Version { get { return "3.1.0"; } }
            public string BuildDate { get { return "16 December 2026"; } }
            public bool IsMsi { get { return true; } }
            public VersionCardColors Colors { get { return new VersionCardColors(); } }
            public string Quiet { get { return null; } }
            public bool PolicyOff { get { return false; } }
            public bool InstallOff { get { return false; } }
            public bool CheckOn { get { return true; } }
            public string DismissedVersion { get { return ""; } set { } }
            public void CheckNow(Action<VersionCheck> done) { }
            public void Install(VersionCheck shown, Action<VersionCheck> resolved) { }
            public void WhatsNew() { }
        }

        public static void Run()
        {
            Vice.Shared.Tests.VersionCardTests.Run(T.Check);
            Answers();
            Pictures();
            Reasons();
            Checks();
        }

        static string Clock(DateTime utc)
        {
            return DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        static UpdateReply Reply(int code, string reason, string body)
        {
            UpdateReply a = new UpdateReply();
            a.Status = code;
            a.Reason = reason;
            a.Body = body;
            return a;
        }

        static void Answers()
        {
            T.Equal("16 December 2026", VersionHost.BuildText("2026-12-16"), "build date as words");
            T.Check(VersionHost.BuildText("") == "" && VersionHost.BuildText(null) == "" && VersionHost.BuildText("not a date") == "", "a missing or bad build date is left out");

            UpdateInfo pub = new UpdateInfo();
            pub.Latest = "3.2.0";
            pub.Newer = true;
            T.Check(Updates.StillPublishing(pub), "publishing: files not attached yet");
            VersionCheck c = VersionHost.ToCard(pub);
            T.Check(!c.Newer && c.Error == pub.Error, "a release being published is not offered on the chip");
            T.Check(VersionHost.ToCard(null) == null, "no answer, no card");

            UpdateInfo shown = new UpdateInfo(), fresh = new UpdateInfo();
            shown.Newer = fresh.Newer = true;
            T.Check(VersionHost.PickForInstall(shown, fresh) == fresh, "Update installs what the new look found");
            T.Check(VersionHost.PickForInstall(shown, null) == shown, "a failed look keeps what was shown");
            fresh.Newer = false;
            T.Check(VersionHost.PickForInstall(shown, fresh) == null, "nothing to install when this is now the latest");
            UpdateInfo notNewer = new UpdateInfo();
            notNewer.Latest = AppInfo.Version;
            T.Check(VersionHost.PickForInstall(notNewer, null) == null, "a failed look never installs an answer that was not newer");
            T.Check(VersionHost.PickForInstall(null, null) == null, "a failed look with nothing shown installs nothing");

            T.Check(Updates.FirstCheckAfter == TimeSpan.Zero && Updates.CheckEvery == VersionCardModel.Every, "checks at once, then every 6 hours");
        }

        static void Pictures()
        {
            DateTime day = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Local);
            string[] want = { "Checking for updates\u2026", "Up to date, checked at 08:41", "3.2.0 is ready", "GitHub could not be reached", "Update check is off", "Updates are managed by your organization", "3.2.0 is ready", "GitHub asked PackVice to wait. It checks again after 10:42", "The connection to GitHub was not trusted. A proxy that inspects HTTPS may be in the way" };
            for (int k = 0; k < VersionHost.ShotStates.Length; k++)
            {
                VersionCardModel m = new VersionCardModel(new Host());
                VersionHost.Shot(m, VersionHost.ShotStates[k], "3.1.0", day);
                T.Equal(want[k], m.View().Status, "picture of the chip: " + VersionHost.ShotStates[k]);
            }
            VersionCardModel rd = new VersionCardModel(new Host());
            VersionHost.Shot(rd, "ready", "3.1.0", day);
            T.Check(rd.View().BarVisible && rd.View().BarText == "PackVice 3.2.0 is ready" && rd.View().ChipNews, "picture of the bar: ready");
            VersionCardModel of = new VersionCardModel(new Host());
            VersionHost.Shot(of, "offline", "3.1.0", day);
            T.Check(of.View().Dot == ChipDot.Grey && !of.View().BarVisible, "picture of the chip: offline");
            VersionCardModel up = new VersionCardModel(new Host());
            VersionHost.Shot(up, null, "3.1.0", day);
            T.Check(up.State == VersionCardState.UpToDate && up.View().Dot == ChipDot.Ok, "picture of the chip: up to date when no state is given");
            T.Check(VersionHost.NextMinor("3.1.3") == "3.2.0" && VersionHost.NextMinor("x") == "3.1.0", "picture of the chip: the next version");

            UpdateInfo s = VersionHost.ShotInfo("ready", "3.1.0", day);
            T.Check(s.Newer && s.Latest == "3.2.0" && s.Error == null, "picture of Settings: ready");
            s = VersionHost.ShotInfo("offline", "3.1.0", day);
            T.Check(s.Error == UpdateReasons.NotReached && s.Detail == "ConnectFailure" && s.TriedUtc > s.CheckedUtc, "picture of Settings: offline, with details");
            T.Check(!VersionHost.ShotInfo(null, "3.1.0", day).Newer, "picture of Settings: up to date");

            StartOptions o = StartOptions.Parse(new string[] { "--update", "Ready", "--shot", "x.png" });
            T.Check(o.UpdateState == "ready" && o.Ignored.Count == 0, "--update takes the state of the chip for a picture");
            T.Check(StartOptions.Parse(new string[] { "--update=offline" }).UpdateState == "offline", "--update=state");
            T.Equal(1, StartOptions.Parse(new string[] { "--update" }).Ignored.Count, "--update without a state is said to be ignored");
        }

        static void Reasons()
        {
            DateTime reset = Noon.AddMinutes(42);
            UpdateReply limit = Reply(403, "rate limit exceeded", "{\"message\":\"API rate limit exceeded.\"}");
            limit.RateRemaining = "0";
            limit.RateReset = ((long)(reset - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds).ToString(CultureInfo.InvariantCulture);
            UpdateFailure f = UpdateReasons.ForReply(limit, Noon);
            T.Check(f.Wait && f.RetryUtc == reset && f.Text == "GitHub asked PackVice to wait. It checks again after " + Clock(reset) + "." && f.Detail == "ProtocolError 403 rate limit", "rate limit: a wait until the reset, in local time");
            f = UpdateReasons.ForReply(Reply(429, "Too Many Requests", ""), Noon);
            T.Check(f.Wait && f.RetryUtc == Noon + UpdateReasons.DefaultWait, "429 with no time waits a default");
            T.Equal(UpdateReasons.ProxySignIn, UpdateReasons.ForReply(Reply(407, "", ""), Noon).Text, "proxy sign-in");
            T.Equal("No release has been published yet.", UpdateReasons.ForReply(Reply(404, "Not Found", ""), Noon).Text, "404");
            T.Equal("GitHub answered with 502 Bad Gateway.", UpdateReasons.ForReply(Reply(502, "Bad Gateway", ""), Noon).Text, "another status");
            T.Equal("GitHub answered with 500 Internal Server Error.", UpdateReasons.ForReply(Reply(500, "", ""), Noon).Text, "a missing reason is filled in");
            T.Equal(UpdateReasons.NotTrusted, UpdateReasons.ForStatus(WebExceptionStatus.TrustFailure).Text, "not trusted");
            T.Equal(UpdateReasons.NotTrusted, UpdateReasons.ForStatus(WebExceptionStatus.SecureChannelFailure).Text, "no secure channel");
            T.Equal(UpdateReasons.NotFound, UpdateReasons.ForStatus(WebExceptionStatus.NameResolutionFailure).Text, "github.com not found");
            T.Equal(UpdateReasons.TimedOut, UpdateReasons.ForException(new WebException("x", WebExceptionStatus.Timeout)).Text, "timeout");
            T.Equal(UpdateReasons.NotReached, UpdateReasons.ForException(new IOException("x")).Text, "anything else");
            T.Check(UpdateReasons.ShouldSkip(reset, Noon, false) && !UpdateReasons.ShouldSkip(reset, Noon, true) && !UpdateReasons.ShouldSkip(reset, reset, false), "automatic checks wait, Check now does not");
            T.Check(!UpdateReasons.ShouldSkip(Noon.AddDays(30), Noon, false), "a wait further away than a day (a clock that was wrong) is ignored");
            UpdateInfo info = new UpdateInfo();
            info.Error = UpdateReasons.NotTrusted;
            info.Detail = "TrustFailure";
            T.Check(info.Error.Length > 0 && info.Detail == "TrustFailure", "the reason and the detail are kept apart");
        }

        static void Checks()
        {
            Func<string> gate = Updates.Gate;
            Func<string, string> fetch = Updates.Fetch;
            Func<DateTime> clock = Updates.UtcNow;
            bool ro = Settings.ReadOnly;
            Settings.ReadOnly = true;
            try
            {
                Updates.Gate = delegate { return null; };
                Updates.UtcNow = delegate { return Noon; };
                Updates.WaitUntil = null;
                Updates.LastFailedTry = null;
                int asked = 0;
                UpdateReply limit = Reply(429, "Too Many Requests", "");
                limit.RetryAfter = "600";
                Updates.Fetch = delegate { asked++; throw new UpdateReplyException(limit); };
                UpdateInfo r = Updates.Check(false);
                T.Check(r.Wait && r.RetryUtc == Noon.AddMinutes(10) && r.TriedUtc == Noon && Updates.WaitUntil == r.RetryUtc, "a rate limit is kept until its time");
                r = Updates.Check(false);
                T.Check(r.Wait && asked == 1 && r.Error == UpdateReasons.WaitText(Noon.AddMinutes(10)), "an automatic check keeps still meanwhile");
                Updates.Check(true);
                T.Equal(2, asked, "Check now still asks");
                Updates.Fetch = delegate { return "{\"tag_name\":\"v0.1.0\"}"; };
                r = Updates.Check(true);
                T.Check(r.Error == null && Updates.WaitUntil == null && Updates.LastFailedTry == null, "an answer ends the wait and the failed try");
                Updates.Fetch = delegate { throw new WebException("x", WebExceptionStatus.TrustFailure); };
                r = Updates.Check(true);
                T.Check(r.Error == UpdateReasons.NotTrusted && r.Detail == "TrustFailure" && !r.Wait && Updates.LastFailedTry == Noon, "a failed check says why and when");
            }
            finally
            {
                Updates.WaitUntil = null;
                Updates.LastFailedTry = null;
                Updates.Gate = gate;
                Updates.Fetch = fetch;
                Updates.UtcNow = clock;
                Settings.ReadOnly = ro;
            }
        }
    }
}
