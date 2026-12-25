namespace PackVice
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Threading;

    // One command of the command line. Listed by class name in CliRegistry; the class needs a public parameterless
    // constructor.
    public interface ICliCommand
    {
        // The verb, such as "test".
        string Name { get; }
        // The line that help shows.
        string Usage { get; }
        // Returns a CliExit code.
        int Run(CliContext c);
    }

    // What a command gets. In a --json run, everything written to Out and Err becomes "message" of the answer, and
    // Data becomes "data".
    public sealed class CliContext
    {
        // The arguments as they were given, with the verb.
        public string[] Args;
        // --key value and --key=value by key without the dashes; a --key without a value has "true". --json is in Json.
        public Dictionary<string, string> Options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // What is not an option, without the verb: "run" of "watch run".
        public List<string> Positional = new List<string>();
        public bool Json;
        public TextWriter Out, Err;
        // Writes to the log file, and to Out when the run is not --json.
        public Action<string> Log;
        public IJob Job;
        public CancellationToken Cancel;
        public Dictionary<string, object> Data = new Dictionary<string, object>();
    }

    // Exit codes of the command line.
    public static class CliExit
    {
        public const int Ok = 0, Failed = 1, Usage = 2, GateBlocked = 3, SignIn = 4, NoEnvironment = 5, Cancelled = 6;
    }

    // The classes of the commands, found by name like pages, so a missing one is "not available" and not a build error.
    public static class CliRegistry
    {
        public static readonly string[] Classes =
            { "CliTest", "CliBuild", "CliCaptureSnapshot", "CliDoc", "CliPackage", "CliPublish", "CliWatch", "CliSignIn" };

        // The verb of each class, in the same order.
        public static readonly string[] Verbs =
            { "test", "build", "capture-snapshot", "doc", "package", "publish", "watch", "signin" };

        // The command of a verb, or null. Tests replace it.
        public static Func<string, ICliCommand> Create = CreateByName;

        public static ICliCommand CreateByName(string verb)
        {
            int i = Array.IndexOf(Verbs, verb);
            if (i < 0) return null;
            try
            {
                Type t = Type.GetType("PackVice." + Classes[i], false);
                return t == null ? null : Activator.CreateInstance(t) as ICliCommand;
            }
            catch (Exception) { return null; }
        }
    }

    // The command line: PackVice <verb> [options]. PackVice.com is the same program built for the console.
    public static class Cli
    {
#if CONSOLE_BUILD
        public static readonly bool ConsoleBuild = true;
#else
        public static readonly bool ConsoleBuild = false;
#endif

        // True while Main works, so that nothing opens a window.
        public static bool Running;

        // Where the log goes. Tests replace it.
        internal static string LogFolder = Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PackVice"), "Logs");

        // Options that never take the next argument as their value.
        // "--version" alone is the version verb (see Run); after a verb it takes a value, as in "publish --version 2.1".
        static readonly string[] Flags = { "json", "help", "assign", "dry-run", "secret-stdin" };

        static readonly object LogGate = new object();

        // True when the arguments are for the command line. Anything else opens the window.
        public static bool IsCommand(string[] args)
        {
            string v = Verb(args);
            return v != null && (IsHelp(v) || v == "--version" || Array.IndexOf(CliRegistry.Verbs, v) >= 0);
        }

        // The first argument that is not --json, in lower case, or null.
        static string Verb(string[] args)
        {
            if (args == null) return null;
            foreach (string a in args)
            {
                string low = (a ?? "").ToLowerInvariant();
                if (low != "--json") return low;
            }
            return null;
        }

        static bool IsHelp(string v)
        {
            return v == "help" || v == "--help" || v == "-h" || v == "/?";
        }

        public static int Main(string[] args)
        {
            Running = true;
            using (CancellationTokenSource stop = new CancellationTokenSource())
            {
                ConsoleCancelEventHandler onCancel = delegate (object sender, ConsoleCancelEventArgs e)
                {
                    e.Cancel = true;
                    try { stop.Cancel(); }
                    catch (ObjectDisposedException) { }
                };
                try { Console.CancelKeyPress += onCancel; }
                catch (Exception) { }
                try
                {
                    if (Services.Http == null) Services.Http = new WebHttp();
                    StartupHooks.Run();
                    int code = Run(args, Console.Out, Console.Error, stop.Token);
                    Console.Out.Flush();
                    Console.Error.Flush();
                    return code;
                }
                finally
                {
                    try { Console.CancelKeyPress -= onCancel; }
                    catch (Exception) { }
                }
            }
        }

        // One command from start to end. Never throws for a failing command.
        public static int Run(string[] args, TextWriter output, TextWriter error, CancellationToken cancel)
        {
            CliContext c = Parse(args);
            string verb = Verb(args);
            bool help = verb == null || IsHelp(verb) || c.Options.ContainsKey("help");
            bool version = verb == "--version";
            // "help test" and "test --help" are both about test.
            string about = verb != null && IsHelp(verb) ? (c.Positional.Count > 0 ? c.Positional[0].ToLowerInvariant() : null) : verb;
            string name = version ? "version" : help ? "help" : verb;

            StringWriter buffer = c.Json ? new StringWriter(CultureInfo.InvariantCulture) : null;
            c.Out = TextWriter.Synchronized(buffer ?? output);
            c.Err = c.Json ? c.Out : TextWriter.Synchronized(error);
            c.Cancel = cancel;
            c.Log = delegate (string text)
            {
                WriteLog(text, 1);
                if (!c.Json) c.Out.WriteLine(text);
            };
            c.Job = new CliJob(c);

            // Option names only: a value can be a password.
            List<string> names = new List<string>(c.Options.Keys);
            WriteLog("PackVice " + AppInfo.Version + ", command " + name + (names.Count > 0 ? ", options: " + string.Join(", ", names.ToArray()) : ""), 1);

            int code;
            bool readOnly = Settings.ReadOnly;
            try
            {
                if (version) code = Version(c);
                else if (help) code = Help(c, about);
                else
                {
                    // The snapshot runs inside a test machine and changes nothing there.
                    if (verb == "capture-snapshot") Settings.ReadOnly = true;
                    code = Command(c, verb);
                }
            }
            catch (OperationCanceledException)
            {
                c.Err.WriteLine("Cancelled.");
                code = CliExit.Cancelled;
            }
            catch (Exception ex)
            {
                WriteLog(ex.ToString(), 3);
                Explained e = JobMessages.Explain(ex);
                c.Err.WriteLine((e.Headline + " " + e.Todo).Trim());
                code = CliExit.Failed;
            }
            finally { Settings.ReadOnly = readOnly; }

            if (buffer != null)
            {
                string message = buffer.ToString().Replace("\r\n", "\n").Trim();
                output.WriteLine(Envelope(code, name, message, c.Data));
                if (code != CliExit.Ok) WriteLog(message, 3);
            }
            WriteLog("Exit code " + code.ToString(CultureInfo.InvariantCulture), code == CliExit.Ok ? 1 : 2);
            return code;
        }

        internal static CliContext Parse(string[] args)
        {
            CliContext c = new CliContext();
            c.Args = args ?? new string[0];
            bool verbSeen = false, ended = false;
            for (int i = 0; i < c.Args.Length; i++)
            {
                string a = c.Args[i] ?? "";
                if (!ended && a == "--") { ended = true; continue; }
                bool option = !ended && a.Length > 2 && a.StartsWith("--", StringComparison.Ordinal);
                // The first argument that is not --json is the verb, also "--version" and "--help".
                if (!verbSeen && !ended && !string.Equals(a, "--json", StringComparison.OrdinalIgnoreCase))
                {
                    verbSeen = true;
                    continue;
                }
                if (!option)
                {
                    c.Positional.Add(a);
                    continue;
                }
                string key = a.Substring(2), value = null;
                int eq = key.IndexOf('=');
                if (eq > 0)
                {
                    value = key.Substring(eq + 1);
                    key = key.Substring(0, eq);
                }
                if (string.Equals(key, "json", StringComparison.OrdinalIgnoreCase))
                {
                    c.Json = true;
                    continue;
                }
                if (value == null)
                {
                    bool flag = Array.IndexOf(Flags, key.ToLowerInvariant()) >= 0;
                    // A value that starts with -- is given as --key=value.
                    if (!flag && i + 1 < c.Args.Length && !(c.Args[i + 1] ?? "").StartsWith("--", StringComparison.Ordinal)) value = c.Args[++i] ?? "";
                    else value = "true";
                }
                c.Options[key] = value;
            }
            return c;
        }

        // The option is there without a value, so a command does not fall back to a default that nobody asked for.
        internal static bool MissingValue(CliContext c, string key)
        {
            string v;
            return c.Options.TryGetValue(key, out v) && (string.IsNullOrEmpty(v) || v == "true");
        }

        static int Version(CliContext c)
        {
            c.Data["version"] = AppInfo.Version;
            c.Out.WriteLine("PackVice " + AppInfo.Version);
            return CliExit.Ok;
        }

        static int Help(CliContext c, string about)
        {
            List<object> list = new List<object>();
            foreach (string verb in CliRegistry.Verbs)
            {
                if (about != null && Array.IndexOf(CliRegistry.Verbs, about) >= 0 && verb != about) continue;
                ICliCommand command = CliRegistry.Create(verb);
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["name"] = verb;
                d["usage"] = command == null ? verb + " (not available in this build)" : command.Usage;
                list.Add(d);
            }
            c.Data["version"] = AppInfo.Version;
            c.Data["commands"] = list;
            if (c.Json) return CliExit.Ok;

            c.Out.WriteLine("PackVice " + AppInfo.Version);
            c.Out.WriteLine();
            c.Out.WriteLine("Usage: PackVice <command> [options]");
            c.Out.WriteLine();
            c.Out.WriteLine("Commands:");
            foreach (Dictionary<string, object> d in list) c.Out.WriteLine("  " + d["usage"]);
            c.Out.WriteLine("  help [command]");
            c.Out.WriteLine("  --version");
            c.Out.WriteLine();
            c.Out.WriteLine("--json gives the result as one JSON object. A value that starts with -- is given as --key=value.");
            c.Out.WriteLine("Exit codes: 0 done, 1 failed, 2 wrong use, 3 blocked by the test gate, 4 sign-in needed, 5 no test environment, 6 cancelled.");
            c.Out.WriteLine(@"Log: %LOCALAPPDATA%\PackVice\Logs");
            c.Out.WriteLine("To open a file in the window, run PackVice.exe <file>.");
            return CliExit.Ok;
        }

        static int Command(CliContext c, string verb)
        {
            if (Array.IndexOf(CliRegistry.Verbs, verb) < 0)
            {
                c.Err.WriteLine("Unknown command: " + verb + ". Run PackVice help. To open a file in the window, run PackVice.exe <file>.");
                return CliExit.Usage;
            }
            ICliCommand command = CliRegistry.Create(verb);
            if (command == null)
            {
                c.Err.WriteLine("\"" + verb + "\" is not available in this build.");
                return CliExit.Usage;
            }
            return command.Run(c);
        }

        // {"ok":true,"code":0,"command":"test","message":"...","data":{...}} on one line, in ASCII, so that the code page
        // of the console changes nothing.
        internal static string Envelope(int code, string command, string message, Dictionary<string, object> data)
        {
            JsonWriter w = new JsonWriter(true);
            w.Begin(null);
            w.Bool("ok", code == CliExit.Ok);
            w.Num("code", code);
            w.Str("command", command);
            w.Str("message", message ?? "");
            Write(w, "data", data ?? new Dictionary<string, object>(), 0);
            w.End();
            StringBuilder b = new StringBuilder();
            foreach (char ch in w.ToString())
            {
                if (ch < 127) b.Append(ch);
                else b.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
            }
            return b.ToString();
        }

        static void Write(JsonWriter w, string key, object v, int depth)
        {
            IDictionary map = v as IDictionary;
            IEnumerable list = v as IEnumerable;
            if (v == null || depth > 20) w.Null(key);
            else if (v is string) w.Str(key, (string)v);
            else if (v is bool) w.Bool(key, (bool)v);
            else if (v is Enum) w.Str(key, v.ToString());
            else if (v is int || v is long || v is short || v is byte || v is uint) w.Num(key, Convert.ToInt64(v, CultureInfo.InvariantCulture));
            else if (v is double || v is float || v is decimal) w.Num(key, Convert.ToDouble(v, CultureInfo.InvariantCulture));
            else if (v is DateTime) w.Str(key, LibraryJson.Utc((DateTime)v));
            else if (map != null)
            {
                w.Begin(key);
                foreach (DictionaryEntry e in map) Write(w, Convert.ToString(e.Key, CultureInfo.InvariantCulture), e.Value, depth + 1);
                w.End();
            }
            else if (list != null)
            {
                w.BeginArray(key);
                foreach (object o in list) Write(w, null, o, depth + 1);
                w.End();
            }
            else w.Str(key, Convert.ToString(v, CultureInfo.InvariantCulture));
        }

        // A line in the format of CMTrace and LogVice. type: 1 information, 2 warning, 3 error.
        internal static string LogLine(string text, int type, DateTime local, TimeSpan offset, int thread)
        {
            // CMTrace writes the bias: the minutes to add to the local time to get UTC.
            int bias = -(int)offset.TotalMinutes;
            CultureInfo inv = CultureInfo.InvariantCulture;
            return "<![LOG[" + (text ?? "").Replace("]LOG]!>", "] LOG]!>") + "]LOG]!><time=\"" + local.ToString("HH':'mm':'ss'.'fff", inv)
                + (bias < 0 ? "-" : "+") + Math.Abs(bias).ToString("000", inv) + "\" date=\"" + local.ToString("MM'-'dd'-'yyyy", inv)
                + "\" component=\"PackVice\" context=\"\" type=\"" + type.ToString(inv) + "\" thread=\"" + thread.ToString(inv) + "\" file=\"\">";
        }

        static void WriteLog(string text, int type)
        {
            try
            {
                DateTime now = DateTime.Now;
                string line = LogLine(text, type, now, TimeZoneInfo.Local.GetUtcOffset(now), Thread.CurrentThread.ManagedThreadId) + "\r\n";
                lock (LogGate)
                {
                    Directory.CreateDirectory(LogFolder);
                    string file = Path.Combine(LogFolder, "cli-" + now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".log");
                    using (FileStream s = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                    {
                        byte[] b = new UTF8Encoding(false).GetBytes(line);
                        s.Write(b, 0, b.Length);
                    }
                }
            }
            // A log that cannot be written never stops a command.
            catch (Exception) { }
        }

        sealed class CliJob : IJob
        {
            readonly CliContext c;
            string last;

            public CliJob(CliContext context) { c = context; }

            public CancellationToken Cancel { get { return c.Cancel; } }

            public void Log(string text) { c.Log(text); }

            // Each new text once; the percentage alone is not a line.
            public void Progress(int percent, string text)
            {
                if (string.IsNullOrEmpty(text) || text == last) return;
                last = text;
                c.Log(text);
            }
        }
    }
}
