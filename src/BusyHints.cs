namespace PackVice
{
    using System;

    // Words for the busy strip: how long a job has run, a hint when a wait is long, and the note when it ends.
    public static class BusyHints
    {
        // 5 s, "1 min 12 s", "2 min", "1 h 3 min".
        public static string Elapsed(int seconds)
        {
            if (seconds < 0) seconds = 0;
            if (seconds < 60) return seconds + " s";
            int min = seconds / 60, s = seconds % 60;
            if (min < 60) return s == 0 ? min + " min" : min + " min " + s + " s";
            int h = min / 60;
            min = min % 60;
            return min == 0 ? h + " h" : h + " h " + min + " min";
        }

        // A hint for a wait that the app cannot measure, or null. text is what the job says, seconds how long it has run.
        public static string For(string text, int seconds)
        {
            string t = (text ?? "").ToLowerInvariant();
            if (t.IndexOf("sandbox", StringComparison.Ordinal) >= 0)
            {
                if (seconds < 90 && (t.IndexOf("start", StringComparison.Ordinal) >= 0 || seconds < 45)) return "Windows Sandbox can take a minute to start the first time.";
                if (t.IndexOf("install", StringComparison.Ordinal) >= 0 && seconds >= 60) return "Still installing - " + Elapsed(seconds) + ". Large installers can take several minutes.";
            }
            if (t.IndexOf("install", StringComparison.Ordinal) >= 0 && seconds >= 60) return "Still installing - " + Elapsed(seconds) + ". Large installers can take several minutes.";
            if (t.IndexOf("download", StringComparison.Ordinal) >= 0 && seconds >= 30) return "Still downloading. A slow network or a large file takes a while. You can cancel.";
            if (t.IndexOf("publish", StringComparison.Ordinal) >= 0 && seconds >= 45) return "Intune is still processing the upload. This can take a few minutes.";
            if (seconds >= 30) return "Still working. PackVice has not stopped.";
            return null;
        }

        // "Downloading Example Notes..." gives "Done: downloading Example Notes."
        public static string Done(string busyText)
        {
            string t = (busyText ?? "").Trim().TrimEnd('.', '…', ' ');
            if (t.Length == 0) return "Done.";
            return "Done: " + char.ToLowerInvariant(t[0]) + t.Substring(1) + ".";
        }
    }
}
