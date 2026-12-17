using System;
using System.Globalization;

namespace PackVice
{
    // What the version card on the Start page says. The same states and words in every Vice tool.
    public enum VersionState
    {
        NotChecked, Checking, UpToDate, Newer, Publishing, Failed, Off, Managed, Blocked
    }

    // The two lines and the buttons of the version card, worked out from the last check. Kept apart from the control so it can be tested.
    public sealed class VersionStatus
    {
        public const string ActionUpdate = "Update";
        public const string ActionReleasePage = "Release page";
        public const string ActionCheckAgain = "Check again";
        public const string ActionCheckNow = "Check now";
        public const string ActionWhatsNew = "What's new";

        public VersionState State;
        public string Installed;
        public string Line;
        // The main button, or null.
        public string Action;
        // True when What's new (the release notes of the newer version) is offered.
        public bool WhatsNew;
        // True when Check now is offered.
        public bool CheckNow;

        // "Installed: 3.1.0 (MSI), 16 December 2026". buildDate is yyyy-MM-dd or "".
        public static string InstalledLine(string version, bool msi, string buildDate)
        {
            string s = "Installed: " + version + " (" + (msi ? "MSI" : "exe") + ")";
            DateTime d;
            if (!string.IsNullOrEmpty(buildDate) && DateTime.TryParseExact(buildDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d))
                s += ", " + d.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
            return s;
        }

        // "checked at 08:41" today, "checked 16 December at 08:41" on an earlier day.
        public static string CheckedAt(DateTime checkedLocal, DateTime nowLocal)
        {
            string time = checkedLocal.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (checkedLocal.Date == nowLocal.Date) return "checked at " + time;
            return "checked " + checkedLocal.ToString("d MMMM", CultureInfo.InvariantCulture) + " at " + time;
        }

        // last: the result of the newest check, or null. checking: a check runs now. policy: DisableUpdateCheck is set.
        // settingOn: the setting Check for updates. blocked: why no check may run on this device (other than the policy), or null.
        public static VersionStatus From(string name, string installed, UpdateInfo last, bool checking, bool policy, bool settingOn, string blocked, DateTime nowLocal)
        {
            VersionStatus s = new VersionStatus();
            s.Installed = installed;
            if (policy)
            {
                s.State = VersionState.Managed;
                s.Line = "Updates are managed by your organization.";
                return s;
            }
            if (blocked != null)
            {
                s.State = VersionState.Blocked;
                s.Line = blocked;
                return s;
            }
            s.CheckNow = true;
            if (checking)
            {
                s.State = VersionState.Checking;
                s.Line = "Checking for updates\u2026";
                s.CheckNow = false;
                return s;
            }
            if (last != null && last.Newer)
            {
                s.State = VersionState.Newer;
                s.Line = name + " " + last.Latest + " is ready.";
                s.Action = last.CanInstall ? ActionUpdate : ActionReleasePage;
                s.WhatsNew = true;
                return s;
            }
            if (last != null && last.Error != null)
            {
                bool publishing = last.Latest != null && last.Error.IndexOf("is being published", StringComparison.Ordinal) >= 0;
                s.State = publishing ? VersionState.Publishing : VersionState.Failed;
                s.Line = last.Error;
                s.Action = ActionCheckAgain;
                s.CheckNow = false;
                return s;
            }
            if (last != null)
            {
                s.State = VersionState.UpToDate;
                s.Line = "Up to date, " + CheckedAt(last.CheckedUtc.ToLocalTime(), nowLocal) + ".";
                return s;
            }
            if (!settingOn)
            {
                s.State = VersionState.Off;
                s.Line = "The update check is off in Settings.";
                return s;
            }
            s.State = VersionState.NotChecked;
            s.Line = "Not checked yet.";
            return s;
        }
    }
}
