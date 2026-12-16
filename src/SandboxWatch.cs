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

        public event Action<SandboxLive> Progress;
        // The final report. Done is false when the wait ran out.
        public event Action<SandboxReport> Finished;

        public SandboxWatch(string resultsFolder, int timeoutMinutes)
        {
            folder = resultsFolder;
            startedUtc = DateTime.UtcNow;
            maxWait = MaxWait(timeoutMinutes);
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
                live = SandboxResults.ReadStatus(folder);
                string key = live == null ? "" : live.Step + "|" + live.State;
                bool changed = key != lastKey;
                lastKey = key;
                if (!changed) live = null;
                if (SandboxResults.IsDone(folder))
                {
                    finished = true;
                    report = SandboxResults.Read(folder);
                }
                else if (Clock() - startedUtc > maxWait)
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
