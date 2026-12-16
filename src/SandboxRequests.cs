namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;

    public enum SandboxRequestKind { Uninstall, Finish }

    public sealed class SandboxRequest
    {
        public SandboxRequestKind Kind;
        public long Id;
        public string Command;
    }

    // The requests that PackVice leaves in the Results folder for a sandbox that waits (uninstall-request.json and
    // finish-request.json). Results is the only folder that the sandbox shares with write access. The sandbox checks every
    // request with the same rules before it acts on it: run.ps1 (Read-Request) mirrors Parse.
    public static class SandboxRequests
    {
        public const string UninstallFile = "uninstall-request.json";
        public const string FinishFile = "finish-request.json";
        public const int MaxBytes = 8192;
        public const int MaxCommand = 4000;

        // Null when the command may be sent, else why not.
        public static string CheckCommand(string command)
        {
            if (command == null || command.Trim().Length == 0) return "Enter the uninstall command first.";
            if (command.Length > MaxCommand) return "The uninstall command is too long.";
            foreach (char c in command)
            {
                if (c < ' ' && c != '\t') return "The uninstall command must be one line.";
            }
            return null;
        }

        // Reads the text of a request file. lastId is the id of the last uninstall request that was accepted: a new one must be higher.
        // False with the reason in error when the file may not be used.
        public static bool Parse(string text, SandboxRequestKind kind, long lastId, out SandboxRequest request, out string error)
        {
            request = null;
            error = null;
            if (text == null) { error = "The request is empty."; return false; }
            if (Encoding.UTF8.GetByteCount(text) > MaxBytes) { error = "The request is too large."; return false; }
            Dictionary<string, object> d;
            try
            {
                bool complete;
                d = Json.Parse(text, out complete) as Dictionary<string, object>;
                if (!complete) d = null;
            }
            catch (Exception) { d = null; }
            if (d == null) { error = "The request is not a JSON object."; return false; }
            SandboxRequest r = new SandboxRequest();
            r.Kind = kind;
            if (kind == SandboxRequestKind.Finish)
            {
                request = r;
                return true;
            }
            object idValue = Json.Get(d, "id");
            if (idValue is string || !Json.Long(idValue).HasValue) { error = "The request has no number as id."; return false; }
            r.Id = Json.Long(idValue).Value;
            if (r.Id <= lastId) { error = "The id of the request is not higher than the last one."; return false; }
            object commandValue = Json.Get(d, "command");
            string command = commandValue as string;
            if (command == null) { error = "The request has no command."; return false; }
            string why = CheckCommand(command);
            if (why != null) { error = why; return false; }
            r.Command = command;
            request = r;
            return true;
        }

        public static string UninstallText(long id, string command)
        {
            JsonWriter w = new JsonWriter();
            w.Begin(null);
            w.Num("id", id);
            w.Str("command", command);
            w.End();
            return w.ToString();
        }

        public static string FinishText(long id)
        {
            JsonWriter w = new JsonWriter();
            w.Begin(null);
            w.Num("id", id);
            w.End();
            return w.ToString();
        }

        // The file is written under another name and then renamed, so that the sandbox never reads half of it.
        public static void WriteUninstall(string resultsFolder, long id, string command)
        {
            string why = CheckCommand(command);
            if (why != null) throw new InvalidOperationException(why);
            if (id < 1) throw new ArgumentOutOfRangeException("id");
            SafeIo.WriteAtomic(Path.Combine(resultsFolder, UninstallFile), UninstallText(id, command), new UTF8Encoding(false));
        }

        public static void WriteFinish(string resultsFolder, long id)
        {
            SafeIo.WriteAtomic(Path.Combine(resultsFolder, FinishFile), FinishText(id), new UTF8Encoding(false));
        }
    }
}
