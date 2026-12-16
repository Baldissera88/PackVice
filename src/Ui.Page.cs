namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Threading;
    using System.Threading.Tasks;
    using System.Windows.Forms;

    // The base of every page of PackVice. It gives a page its head (title and hint), a scrolling Body with the themed
    // scroll bar, the theme, logging, background work and the way to hand something to another page.
    public abstract class ToolPage : ShellPage
    {
        // Set by the shell before the first Activate.
        public IAppHost Host;

        readonly PageHead head = new PageHead();
        readonly Panel body = new Panel();
        bool busy;
        string busyText, lastBusyText;

        // True while a Run job of this page works.
        public bool IsBusy { get { return busy; } }
        // What the running job says, or null.
        public string BusyText { get { return busy ? busyText : null; } }

        // The jobs that run now, over all pages, oldest first. The busy bar shows the newest one, and goes back to the one
        // before it when that one ends. UI thread only.
        sealed class RunningJob
        {
            public ToolPage Page;
            public string Text;
            public int Percent = -1;
            public Action Cancel;
            public IJob Job;
        }
        static readonly List<RunningJob> running = new List<RunningJob>();

        // The ids of the pages that have a job running.
        public static List<string> BusyPageIds()
        {
            List<string> l = new List<string>();
            foreach (RunningJob r in running) if (!l.Contains(r.Page.Id)) l.Add(r.Page.Id);
            return l;
        }

        static void ShowTop()
        {
            if (running.Count == 0) return;
            RunningJob top = running[running.Count - 1];
            IAppHost host = top.Page.Host;
            if (host == null) return;
            IBusyDisplay d = host as IBusyDisplay;
            if (d != null) d.SetBusy(top.Text, top.Percent, top.Cancel);
            else host.SetBusy(top.Text);
        }

        // The line under the title in the page head.
        public abstract string Hint { get; }

        // A file was dropped on the window or opened from the command line, Recent or Open, and FileRoutes chose this page.
        public virtual bool CanOpen(string path) { return false; }
        public virtual void Open(string path) { }
        // Another page handed something over (IAppHost.Go). The default opens h.Path.
        public virtual void Receive(Handoff h) { if (h != null && h.Path != null) Open(h.Path); }
        // Before the shell leaves the page or closes the window. False keeps the page (unsaved changes).
        public virtual bool ConfirmLeave() { return true; }
        // Lines for the command palette while the page shows.
        public virtual List<PageCommand> Commands() { return new List<PageCommand>(); }
        // After the theme changed and UiStyle.Apply ran on the page. For custom painting.
        protected virtual void OnThemeChanged(Theme t) { }

        // The scrolling content panel (themed scroll bar). Add the page's controls here.
        protected Panel Body { get { return body; } }

        protected ToolPage()
        {
            Font = Fonts.Ui;
            Dock = DockStyle.Fill;
            body.Dock = DockStyle.Fill;
            body.AutoScroll = true;
            body.Padding = new Padding(Dpi.S(26), Dpi.S(4), Dpi.S(26), Dpi.S(8));
            body.Font = Fonts.Ui;
            Controls.Add(body);
            ThemedScroll.Attach(body, delegate { return Theme; });
        }

        public override Control Head { get { return head; } }

        public override void Activate(ShellContext ctx, string state)
        {
            base.Activate(ctx, state);
            head.Set(Title, Hint);
        }

        public override void ApplyTheme(Theme t)
        {
            base.ApplyTheme(t);
            head.ApplyTheme(t);
            body.BackColor = t.Bg;
            UiStyle.Apply(this, t);
            OnThemeChanged(t);
        }

        // Buttons at the right of the page head, the first one at the far right.
        protected void AddHeadButton(Control c)
        {
            head.AddRight(c);
            IThemed th = c as IThemed;
            if (th != null) th.ApplyTheme(Theme);
        }

        protected void Log(string text)
        {
            if (Host != null) Host.Log(text);
        }

        protected void Error(Exception ex)
        {
            Log("Error: " + ex.Message);
            Ui.Notify(FindForm(), ex.Message, AppInfo.Name);
        }

        // Runs work off the UI thread, with the page disabled meanwhile. Pass the work as "delegate ()" or a lambda: a plain
        // "delegate" fits both overloads and the compiler cannot choose.
        protected void Run(string busyText, Action work, Action done)
        {
            RunCore(busyText, delegate (IJob job) { work(); }, done, false);
        }

        // The same, with progress and a Cancel button in the busy bar of the window.
        protected void Run(string busyText, Action<IJob> work, Action done)
        {
            RunCore(busyText, work, done, true);
        }

        sealed class Job : IJob
        {
            readonly CancellationTokenSource source = new CancellationTokenSource();
            readonly ToolPage page;

            public Job(ToolPage page) { this.page = page; }

            public CancellationToken Cancel { get { return source.Token; } }
            public void Request() { source.Cancel(); }
            public void Log(string text) { page.SafeLog(text); }

            public void Progress(int percent, string text)
            {
                page.ShowProgress(text, percent, this);
            }
        }

        void ShowProgress(string text, int percent, Job job)
        {
            try
            {
                if (IsDisposed || !IsHandleCreated) return;
                MethodInvoker m = delegate
                {
                    if (!busy) return;
                    foreach (RunningJob r in running)
                    {
                        if (r.Job != job) continue;
                        r.Text = text;
                        r.Percent = percent;
                    }
                    ShowTop();
                };
                if (InvokeRequired) BeginInvoke(m); else m();
            }
            catch (Exception) { }
        }

        async void RunCore(string busyText, Action<IJob> work, Action done, bool withJob)
        {
            Job job = new Job(this);
            Enabled = false;
            busy = true;
            this.busyText = busyText;
            lastBusyText = busyText;
            RunningJob entry = new RunningJob();
            entry.Page = this;
            entry.Text = busyText;
            entry.Cancel = withJob ? (Action)delegate { job.Request(); } : null;
            entry.Job = job;
            running.Add(entry);
            ShowTop();
            bool ok = false;
            DateTime began = DateTime.Now;
            try
            {
                await Task.Run(delegate { work(job); });
                if (done != null) done();
                ok = true;
            }
            catch (OperationCanceledException) { Log("Cancelled."); }
            catch (Exception ex) { Error(ex); }
            finally
            {
                busy = false;
                this.busyText = null;
                Enabled = true;
                running.Remove(entry);
                if (running.Count > 0) ShowTop();
                else if (Host != null) Host.SetBusy(null);
                // A short message in the shell when a job ends well, so that the end is not only a line in the Activity panel.
                if (ok && withJob && (DateTime.Now - began).TotalSeconds >= 3 && Host != null && !string.IsNullOrEmpty(entry.Text)) Host.Note(BusyHints.Done(this.lastBusyText));
            }
        }

        // Logs from a worker thread.
        protected Action<string> SafeLog
        {
            get
            {
                return delegate (string s)
                {
                    IAppHost h = Host;
                    if (h != null) h.Log(s);
                };
            }
        }

        // Shows another page and hands it something. False when the page is not there.
        protected bool Go(string pageId, Handoff h)
        {
            if (Host == null) return false;
            if (h != null && h.From == null) h.From = Id;
            return Host.Go(pageId, h);
        }
    }
}
