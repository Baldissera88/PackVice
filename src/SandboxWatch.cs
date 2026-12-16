namespace PackVice
{
    using System;
    using System.IO;
    using System.Threading;

    // Watches the results folder of a run. A FileSystemWatcher and a 2 s timer, because mapped folders do not always raise events.
    // The events come on a worker thread.
    public sealed class SandboxWatch : IDisposable
    {
        readonly string folder;
        readonly DateTime startedUtc;
        readonly TimeSpan maxWait;
        readonly object gate = new object();
        FileSystemWatcher watcher;
        Timer timer;
        string lastKey;
        bool finished;
        bool disposed;

        // Replaced in tests.
        public Func<DateTime> Clock = delegate { return DateTime.UtcNow; };
        // Is the sandbox still there? Replaced in tests.
        public Func<bool> Alive = delegate { return SandboxCheck.IsAlive(); };

        // A sandbox that waits for the person: it has no time limit while it waits, and the window being closed is noticed.
        public bool WaitMode;
        // Polls (2 s) in a row without a sandbox program, and seconds without a sign of life from a waiting sandbox.
        public const int ClosedPolls = 5;
        public const int ClosedSeconds = 90;
        DateTime lastChange;
        DateTime lastBeat;
        DateTime lastPoll;
        string lastUtc;
        int gone;
        bool seen;

        public event Action<SandboxLive> Progress;
        // The final report. Done is false when the wait ran out.
        public event Action<SandboxReport> Finished;

        public SandboxWatch(string resultsFolder, int timeoutMinutes)
        {
            folder = resultsFolder;
            startedUtc = DateTime.UtcNow;
            maxWait = MaxWait(timeoutMinutes);
            lastChange = lastBeat = lastPoll = startedUtc;
        }

        // The step timeout plus ten minutes for starting the sandbox and for the other steps.
        public static TimeSpan MaxWait(int timeoutMinutes)
        {
            return TimeSpan.FromMinutes((timeoutMinutes < 1 ? 1 : timeoutMinutes) + 10);
        }

        public bool IsFinished { get { return finished; } }

        public void Start()
        {
            try
            {
                if (Directory.Exists(folder))
                {
                    watcher = new FileSystemWatcher(folder);
                    watcher.IncludeSubdirectories = false;
                    watcher.Changed += delegate { Poll(); };
                    watcher.Created += delegate { Poll(); };
                    watcher.EnableRaisingEvents = true;
                }
            }
            catch (Exception) { watcher = null; }
            timer = new Timer(delegate { Poll(); }, null, 2000, 2000);
        }

        public void Poll()
        {
            Action<SandboxLive> onProgress;
            Action<SandboxReport> onFinished;
            SandboxLive live = null;
            SandboxReport report = null;
            lock (gate)
            {
                if (finished || disposed) return;
                onProgress = Progress;
                onFinished = Finished;
                DateTime now = Clock();
                // The PC slept: nothing in the sandbox moved either, so the waits start again.
                if (now - lastPoll > TimeSpan.FromSeconds(20)) { lastBeat = now; lastChange = now; gone = 0; }
                lastPoll = now;
                SandboxLive cur = SandboxResults.ReadStatus(folder);
                live = cur;
                string key = live == null ? "" : live.Step + "|" + live.State + "|" + live.Attempt.ToString();
                bool changed = key != lastKey;
                lastKey = key;
                if (changed) lastChange = now;
                if (cur != null)
                {
                    seen = true;
                    string utc = cur.Utc.HasValue ? cur.Utc.Value.Ticks.ToString() : "";
                    if (utc != lastUtc) { lastUtc = utc; lastBeat = now; }
                }
                if (!changed) live = null;
                bool waiting = cur != null && cur.IsWaiting;
                if (SandboxResults.IsDone(folder))
                {
                    finished = true;
                    report = SandboxResults.Read(folder);
                }
                else if (WaitMode && seen && cur != null && Closed(waiting, now))
                {
                    finished = true;
                    report = SandboxResults.Read(folder);
                    report.Closed = true;
                }
                else if (WaitMode ? now - lastChange > (waiting ? TimeSpan.FromMinutes(SandboxOptions.WaitMinutes + 5) : maxWait) : now - startedUtc > maxWait)
                {
                    finished = true;
                    report = SandboxResults.Read(folder);
                    if (string.IsNullOrEmpty(report.Error)) report.Error = "The sandbox did not finish in time.";
                }
            }
            try
            {
                if (live != null && onProgress != null) onProgress(live);
                if (report != null && onFinished != null) onFinished(report);
            }
            catch (Exception) { }
            if (finished) Stop();
        }

        // The window was closed: no sandbox program for a while, or a waiting sandbox that has stopped writing its sign of life.
        bool Closed(bool waiting, DateTime now)
        {
            bool alive;
            try { alive = Alive(); }
            catch (Exception) { alive = true; }
            gone = alive ? 0 : gone + 1;
            if (gone >= ClosedPolls) return true;
            return waiting && now - lastBeat > TimeSpan.FromSeconds(ClosedSeconds);
        }

        public void Stop()
        {
            lock (gate)
            {
                if (timer != null) { timer.Dispose(); timer = null; }
                if (watcher != null) { watcher.EnableRaisingEvents = false; watcher.Dispose(); watcher = null; }
            }
        }

        public void Dispose()
        {
            disposed = true;
            Stop();
        }
    }
}
