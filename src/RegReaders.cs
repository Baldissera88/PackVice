namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Management;
    using System.Net.Sockets;
    using System.Security;
    using Microsoft.Win32;

    // A reader that can be told which value names matter, so a remote read does not fetch every value of every key.
    public interface IValueFilter
    {
        // null reads every value.
        void Limit(string[] names);
    }

    public static class RegPaths
    {
        public const string Uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

        public static string HiveName(RegHive h)
        {
            switch (h)
            {
                case RegHive.LocalMachine: return "HKEY_LOCAL_MACHINE";
                case RegHive.Users: return "HKEY_USERS";
                default: return "HKEY_CURRENT_USER";
            }
        }

        public static RegistryHive Native(RegHive h)
        {
            switch (h)
            {
                case RegHive.LocalMachine: return RegistryHive.LocalMachine;
                case RegHive.Users: return RegistryHive.Users;
                default: return RegistryHive.CurrentUser;
            }
        }

        // The registry value as one of the types of IRegReader.Values.
        public static object Normalize(object v)
        {
            if (v == null) return null;
            if (v is string || v is int || v is long || v is string[] || v is byte[]) return v;
            if (v is uint) return unchecked((int)(uint)v);
            if (v is ulong) return unchecked((long)(ulong)v);
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }
    }

    // This PC.
    public sealed class LocalRegReader : IRegReader
    {
        public string Computer { get { return null; } }

        static RegistryKey Open(RegHive hive, string path, bool view32)
        {
            using (RegistryKey root = RegistryKey.OpenBaseKey(RegPaths.Native(hive), view32 ? RegistryView.Registry32 : RegistryView.Registry64))
            {
                if (string.IsNullOrEmpty(path)) return root.OpenSubKey("");
                return root.OpenSubKey(path);
            }
        }

        public string[] SubKeys(RegHive hive, string path, bool view32)
        {
            try
            {
                using (RegistryKey k = Open(hive, path, view32))
                {
                    return k == null ? null : k.GetSubKeyNames();
                }
            }
            catch (SecurityException) { return null; }
        }

        public Dictionary<string, object> Values(RegHive hive, string path, bool view32)
        {
            try
            {
                using (RegistryKey k = Open(hive, path, view32))
                {
                    if (k == null) return null;
                    Dictionary<string, object> d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                    foreach (string name in k.GetValueNames())
                    {
                        try { d[name] = RegPaths.Normalize(k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)); }
                        catch (Exception) { }
                    }
                    return d;
                }
            }
            catch (SecurityException) { return null; }
        }

        public void Dispose() { }
    }

    // Another PC over WMI (StdRegProv in root\default). Needs no Remote Registry service.
    public sealed class WmiRegReader : IRegReader, IValueFilter
    {
        readonly string computer;
        readonly ManagementScope scope;
        ManagementClass cls32, cls64;
        string[] limit;

        public WmiRegReader(string computer, string user, string password)
        {
            this.computer = RemoteLogin.Host(computer);
            ConnectionOptions co = new ConnectionOptions();
            co.Timeout = TimeSpan.FromSeconds(15);
            co.Impersonation = ImpersonationLevel.Impersonate;
            co.Authentication = AuthenticationLevel.PacketPrivacy;
            if (!string.IsNullOrEmpty(user))
            {
                co.Username = user;
                co.Password = password;
            }
            scope = new ManagementScope(@"\\" + this.computer + @"\root\default", co);
            scope.Connect();
        }

        public string Computer { get { return computer; } }

        public void Limit(string[] names)
        {
            limit = names;
        }

        ManagementClass Class(bool view32)
        {
            if (view32)
            {
                if (cls32 == null) cls32 = new ManagementClass(scope, new ManagementPath("StdRegProv"), null);
                return cls32;
            }
            if (cls64 == null) cls64 = new ManagementClass(scope, new ManagementPath("StdRegProv"), null);
            return cls64;
        }

        static uint HiveId(RegHive h)
        {
            switch (h)
            {
                case RegHive.LocalMachine: return 0x80000002u;
                case RegHive.Users: return 0x80000003u;
                default: throw new NotSupportedException("The current user hive of another PC cannot be read. Use the users hive.");
            }
        }

        static InvokeMethodOptions Options(bool view32)
        {
            ManagementNamedValueCollection ctx = new ManagementNamedValueCollection();
            ctx.Add("__ProviderArchitecture", view32 ? 32 : 64);
            ctx.Add("__RequiredArchitecture", true);
            return new InvokeMethodOptions(ctx, TimeSpan.FromSeconds(30));
        }

        static uint Code(ManagementBaseObject o)
        {
            object rv = o == null ? null : o["ReturnValue"];
            return rv == null ? 0xFFFFFFFFu : Convert.ToUInt32(rv, CultureInfo.InvariantCulture);
        }

        ManagementBaseObject Call(bool view32, string method, RegHive hive, string path, string name)
        {
            ManagementClass c = Class(view32);
            ManagementBaseObject inp = c.GetMethodParameters(method);
            inp["hDefKey"] = HiveId(hive);
            inp["sSubKeyName"] = path ?? "";
            if (name != null) inp["sValueName"] = name;
            return c.InvokeMethod(method, inp, Options(view32));
        }

        // Code 2 is "key not found". Code 5 is access denied.
        static bool Missing(uint code)
        {
            return code == 2 || code == 1;
        }

        static void Check(uint code)
        {
            if (code == 5) throw new UnauthorizedAccessException("Access is denied.");
            if (code != 0) throw new InvalidOperationException("The registry read failed (code " + code.ToString(CultureInfo.InvariantCulture) + ").");
        }

        public string[] SubKeys(RegHive hive, string path, bool view32)
        {
            ManagementBaseObject o = Call(view32, "EnumKey", hive, path, null);
            uint code = Code(o);
            if (Missing(code)) return null;
            Check(code);
            string[] names = o["sNames"] as string[];
            return names ?? new string[0];
        }

        public Dictionary<string, object> Values(RegHive hive, string path, bool view32)
        {
            ManagementBaseObject o = Call(view32, "EnumValues", hive, path, null);
            uint code = Code(o);
            if (Missing(code)) return null;
            Check(code);
            string[] names = o["sNames"] as string[];
            Array types = o["Types"] as Array;
            Dictionary<string, object> d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            if (names == null || types == null) return d;
            for (int i = 0; i < names.Length; i++)
            {
                string name = names[i];
                if (limit != null && Array.IndexOf(limit, name) < 0 && !ContainsIgnoreCase(limit, name)) continue;
                int type = Convert.ToInt32(types.GetValue(i), CultureInfo.InvariantCulture);
                object v;
                if (ReadValue(hive, path, view32, name, type, out v)) d[name] = v;
            }
            return d;
        }

        static bool ContainsIgnoreCase(string[] list, string name)
        {
            foreach (string s in list) if (string.Equals(s, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        bool ReadValue(RegHive hive, string path, bool view32, string name, int type, out object value)
        {
            value = null;
            string method, prop;
            switch (type)
            {
                case 1:
                case 2: method = "GetStringValue"; prop = "sValue"; break;
                case 4: method = "GetDWORDValue"; prop = "uValue"; break;
                case 7: method = "GetMultiStringValue"; prop = "sValue"; break;
                case 11: method = "GetQWORDValue"; prop = "uValue"; break;
                default: method = "GetBinaryValue"; prop = "uValue"; break;
            }
            ManagementBaseObject o = Call(view32, method, hive, path, name);
            uint code = Code(o);
            if (code != 0 && type == 2 && code != 5)
            {
                o = Call(view32, "GetExpandedStringValue", hive, path, name);
                code = Code(o);
            }
            if (code == 5) throw new UnauthorizedAccessException("Access is denied.");
            if (code != 0) return false;
            object v = o[prop];
            switch (type)
            {
                case 4: value = v == null ? 0 : unchecked((int)Convert.ToUInt32(v, CultureInfo.InvariantCulture)); break;
                case 11: value = v == null ? 0L : unchecked((long)Convert.ToUInt64(v, CultureInfo.InvariantCulture)); break;
                case 1:
                case 2: value = v as string ?? ""; break;
                case 7: value = v as string[] ?? new string[0]; break;
                default:
                    Array a = v as Array;
                    byte[] b = new byte[a == null ? 0 : a.Length];
                    for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(a.GetValue(i), CultureInfo.InvariantCulture);
                    value = b;
                    break;
            }
            return true;
        }

        public void Dispose()
        {
            if (cls32 != null) cls32.Dispose();
            if (cls64 != null) cls64.Dispose();
            cls32 = null;
            cls64 = null;
        }
    }

    // Another PC over the Remote Registry service. With an account, a connection to \\pc\IPC$ is made first.
    public sealed class RemoteRegistryReader : IRegReader
    {
        readonly string computer;
        readonly bool connected;

        public RemoteRegistryReader(string computer, string user, string password)
        {
            this.computer = RemoteLogin.Host(computer);
            if (!string.IsNullOrEmpty(user))
            {
                string note;
                int r = RemoteLogin.Connect(this.computer, user, password, out note);
                if (r != 0) throw new InvalidOperationException(RemoteLogin.Explain(r, this.computer));
                connected = true;
            }
        }

        public RemoteRegistryReader(string computer) : this(computer, null, null) { }

        public string Computer { get { return computer; } }

        RegistryKey Open(RegHive hive, string path, bool view32)
        {
            if (hive == RegHive.CurrentUser) throw new NotSupportedException("The current user hive of another PC cannot be read. Use the users hive.");
            string host = RemoteLogin.PathHost(computer);
            using (RegistryKey root = RegistryKey.OpenRemoteBaseKey(RegPaths.Native(hive), host, view32 ? RegistryView.Registry32 : RegistryView.Registry64))
            {
                if (string.IsNullOrEmpty(path)) return root.OpenSubKey("");
                return root.OpenSubKey(path);
            }
        }

        public string[] SubKeys(RegHive hive, string path, bool view32)
        {
            using (RegistryKey k = Open(hive, path, view32))
            {
                return k == null ? null : k.GetSubKeyNames();
            }
        }

        public Dictionary<string, object> Values(RegHive hive, string path, bool view32)
        {
            using (RegistryKey k = Open(hive, path, view32))
            {
                if (k == null) return null;
                Dictionary<string, object> d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                foreach (string name in k.GetValueNames())
                {
                    try { d[name] = RegPaths.Normalize(k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)); }
                    catch (Exception) { }
                }
                return d;
            }
        }

        public void Dispose()
        {
            if (connected) RemoteLogin.Disconnect(computer);
        }
    }

    // Plain-word explanations of the errors of a remote read.
    public static class RegReadErrors
    {
        public const string WmiFirewall = "Allow Windows Management Instrumentation (WMI-In) in the firewall of that PC.";

        public static bool IsAccessDenied(Exception ex)
        {
            for (int depth = 0; ex != null && depth < 6; ex = ex.InnerException, depth++)
            {
                if (ex is UnauthorizedAccessException || ex is SecurityException) return true;
                uint hr = unchecked((uint)HResult(ex));
                if (hr == 0x80070005u || hr == 0x80041003u) return true;
            }
            return false;
        }

        public static bool IsRpcUnavailable(Exception ex)
        {
            for (int depth = 0; ex != null && depth < 6; ex = ex.InnerException, depth++)
            {
                uint hr = unchecked((uint)HResult(ex));
                if (hr == 0x800706BAu || hr == 0x800706BEu || hr == 0x800706BFu || hr == 0x80041015u || hr == 0x80010108u) return true;
                if (ex.Message != null && ex.Message.IndexOf("RPC server is unavailable", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (ex is SocketException) return true;
            }
            return false;
        }

        static int HResult(Exception e)
        {
            ManagementException me = e as ManagementException;
            if (me != null && (int)me.ErrorCode != 0) return (int)me.ErrorCode;
            return e.HResult;
        }

        // wmi is true when the error came from the WMI reader, false for Remote Registry.
        public static string Explain(Exception ex, string pc, bool wmi)
        {
            if (ex == null) return "The registry of " + pc + " could not be read.";
            if (ex is OperationCanceledException) return "The read was cancelled.";
            if (ex is TimeoutException) return "The connection to " + pc + " timed out. The PC may be off. " + (wmi ? RegReadErrors.WmiFirewall : "");
            if (IsAccessDenied(ex)) return "You need to be an administrator on " + pc + ". Use Connect as to give another account.";
            if (IsRpcUnavailable(ex))
            {
                if (wmi) return "The PC is off, or the firewall blocks WMI. " + WmiFirewall;
                return "The PC is off, or the firewall blocks file sharing. Allow File and Printer Sharing (SMB-In) and make sure the Remote Registry service is running.";
            }
            IOException io = ex as IOException;
            if (io != null && !wmi) return "The Remote Registry service is stopped on " + pc + ", or the network path was not found. Start the service, or use WMI instead.";
            string m = ex.Message == null ? "" : ex.Message.Trim();
            if (m.Length == 0) m = ex.GetType().Name;
            return "The registry of " + pc + " could not be read: " + m;
        }
    }
}
