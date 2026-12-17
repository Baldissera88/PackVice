using System;

namespace PackVice.Tests
{
    public static class VersionStatusTests
    {
        public static void Run()
        {
            DateTime now = new DateTime(2026, 12, 17, 9, 30, 0, DateTimeKind.Local);
            const string inst = "Installed: 3.1.0 (MSI), 16 December 2026";

            T.Equal(inst, VersionStatus.InstalledLine("3.1.0", true, "2026-12-16"), "installed: MSI with the build date");
            T.Equal("Installed: 3.1.0 (exe)", VersionStatus.InstalledLine("3.1.0", false, ""), "installed: exe without a date");
            T.Equal("Installed: 3.1.0 (exe)", VersionStatus.InstalledLine("3.1.0", false, "not a date"), "installed: a bad date is left out");

            T.Equal("checked at 08:41", VersionStatus.CheckedAt(new DateTime(2026, 12, 17, 8, 41, 0), now), "checked: today");
            T.Equal("checked 16 December at 22:05", VersionStatus.CheckedAt(new DateTime(2026, 12, 16, 22, 5, 0), now), "checked: an earlier day");

            VersionStatus s = VersionStatus.From("PackVice", inst, null, false, false, true, null, now);
            T.Check(s.State == VersionState.NotChecked && s.CheckNow && s.Action == null, "not checked yet: Check now only");
            T.Equal(inst, s.Installed, "the installed line is kept");

            s = VersionStatus.From("PackVice", inst, null, true, false, true, null, now);
            T.Check(s.State == VersionState.Checking && !s.CheckNow, "checking: no Check now while it runs");
            T.Equal("Checking for updates\u2026", s.Line, "checking: words");

            UpdateInfo ok = new UpdateInfo();
            ok.Latest = "3.1.0";
            ok.CheckedUtc = new DateTime(2026, 12, 17, 8, 41, 0, DateTimeKind.Local).ToUniversalTime();
            s = VersionStatus.From("PackVice", inst, ok, false, false, true, null, now);
            T.Check(s.State == VersionState.UpToDate && s.CheckNow && s.Action == null, "up to date: Check now");
            T.Equal("Up to date, checked at 08:41.", s.Line, "up to date: words with the time");

            UpdateInfo newer = new UpdateInfo();
            newer.Latest = "3.2.0";
            newer.Newer = true;
            newer.MsiUrl = "https://github.com/Baldissera88/PackVice/releases/download/v3.2.0/PackVice.msi";
            newer.ExeUrl = "https://github.com/Baldissera88/PackVice/releases/download/v3.2.0/PackVice.exe";
            newer.SumsUrl = "https://github.com/Baldissera88/PackVice/releases/download/v3.2.0/SHA256SUMS.txt";
            s = VersionStatus.From("PackVice", inst, newer, false, false, true, null, now);
            T.Check(s.State == VersionState.Newer && s.WhatsNew && s.CheckNow, "newer: What's new and Check now");
            T.Equal("PackVice 3.2.0 is ready.", s.Line, "newer: words");
            T.Equal(newer.CanInstall ? VersionStatus.ActionUpdate : VersionStatus.ActionReleasePage, s.Action, "newer: Update when it can install");

            UpdateInfo noFiles = new UpdateInfo();
            noFiles.Latest = "3.2.0";
            noFiles.Newer = true;
            s = VersionStatus.From("PackVice", inst, noFiles, false, false, true, null, now);
            T.Equal(VersionStatus.ActionReleasePage, s.Action, "newer without files: Release page");

            UpdateInfo failed = new UpdateInfo();
            failed.Error = "GitHub could not be reached.";
            s = VersionStatus.From("PackVice", inst, failed, false, false, true, null, now);
            T.Check(s.State == VersionState.Failed && s.Action == VersionStatus.ActionCheckAgain && !s.CheckNow, "failed: Check again, not twice");
            T.Equal("GitHub could not be reached.", s.Line, "failed: words");

            UpdateInfo pub = new UpdateInfo();
            pub.Latest = "3.2.0";
            pub.Newer = true;
            T.Check(Updates.StillPublishing(pub), "publishing: files not attached yet");
            s = VersionStatus.From("PackVice", inst, pub, false, false, true, null, now);
            T.Check(s.State == VersionState.Publishing && s.Action == VersionStatus.ActionCheckAgain, "publishing: Check again");

            s = VersionStatus.From("PackVice", inst, ok, false, true, true, null, now);
            T.Check(s.State == VersionState.Managed && !s.CheckNow && s.Action == null, "policy: no buttons");
            T.Equal("Updates are managed by your organization.", s.Line, "policy: words");

            s = VersionStatus.From("PackVice", inst, null, false, false, true, "No update check while PackVice runs as SYSTEM.", now);
            T.Check(s.State == VersionState.Blocked && !s.CheckNow, "blocked: no Check now");

            s = VersionStatus.From("PackVice", inst, null, false, false, false, null, now);
            T.Check(s.State == VersionState.Off && s.CheckNow, "setting off: Check now still works");

            T.Check(Updates.FirstCheckAfter <= TimeSpan.FromSeconds(2), "the first check comes right after the window is shown");
        }
    }
}
