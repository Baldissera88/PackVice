namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Management;
    using System.Runtime.InteropServices;
    using System.Security.Cryptography;
    using System.Security.Principal;
    using System.Text;

    // What the person chose in Settings > Hyper-V. The password is kept apart (HyperVPassword).
    public sealed class HyperVConfig
    {
        public string Vm, Checkpoint, User;
        public bool RevertAfter = true;

        public static HyperVConfig FromSettings()
        {
            HyperVConfig c = new HyperVConfig();
            c.Vm = Settings.Get(PrefKeys.HyperVVm, "").Trim();
            c.Checkpoint = Settings.Get(PrefKeys.HyperVCheckpoint, "").Trim();
            c.User = Settings.Get(PrefKeys.HyperVUser, "").Trim();
            c.RevertAfter = Settings.GetBool(PrefKeys.HyperVRevertAfter, true);
            return c;
        }

        // "Hyper-V: Win11-Test (Clean)", or "Hyper-V" before a VM is chosen.
        public string Title
        {
            get
            {
                if (string.IsNullOrEmpty(Vm)) return "Hyper-V";
                return "Hyper-V: " + Vm + (string.IsNullOrEmpty(Checkpoint) ? "" : " (" + Checkpoint + ")");
            }
        }
    }

    // What PackVice knows about Hyper-V on this PC and the chosen VM.
    public sealed class HyperVFacts
    {
        public bool DisabledByPolicy;
        // The WMI namespace of Hyper-V is there. null when it could not be asked.
        public bool? Installed;
        // The PowerShell module with Get-VM is there.
        public bool? ModulePresent;
        public bool Elevated;
        public bool HyperVAdmin;
        // An administrator who has not started PackVice as administrator: Windows can ask when the test starts.
        public bool CanElevate;
        // null: not known, because Hyper-V does not list machines to this account.
        public bool? VmFound, CheckpointFound;
        public bool HasPassword;

        // True when the test script can run without asking for administrator rights.
        public bool Allowed { get { return Elevated || HyperVAdmin; } }
    }

    public enum HyperVStatus { Ready, TurnedOff, NotInstalled, NoModule, NoAccess, NoVmChosen, VmNotFound, NoCheckpointChosen, CheckpointNotFound, NoUser, NoPassword }

    public static class HyperVCheck
    {
        public const string EnableCommand = "Enable-WindowsOptionalFeature -Online -FeatureName Microsoft-Hyper-V-All -All";
        public const string ModuleCommand = "Enable-WindowsOptionalFeature -Online -FeatureName Microsoft-Hyper-V-Management-PowerShell -All";

        // Pure: the same facts and choices always give the same answer.
        public static HyperVStatus Evaluate(HyperVFacts f, HyperVConfig c)
        {
            if (f == null || c == null) return HyperVStatus.NotInstalled;
            if (f.DisabledByPolicy) return HyperVStatus.TurnedOff;
            if (f.Installed == false) return HyperVStatus.NotInstalled;
            if (f.ModulePresent == false) return HyperVStatus.NoModule;
            if (!f.Allowed && !f.CanElevate) return HyperVStatus.NoAccess;
            if (string.IsNullOrEmpty(c.Vm)) return HyperVStatus.NoVmChosen;
            if (f.VmFound == false) return HyperVStatus.VmNotFound;
            if (string.IsNullOrEmpty(c.Checkpoint)) return HyperVStatus.NoCheckpointChosen;
            if (f.CheckpointFound == false) return HyperVStatus.CheckpointNotFound;
            if (string.IsNullOrEmpty(c.User)) return HyperVStatus.NoUser;
            if (!f.HasPassword) return HyperVStatus.NoPassword;
            return HyperVStatus.Ready;
        }

        // The plain explanation. copyText is a command for the Copy button, or null. account is DOMAIN\user.
        public static string Explain(HyperVStatus s, string account, out string copyText)
        {
            copyText = null;
            switch (s)
            {
                case HyperVStatus.TurnedOff: return "Hyper-V is turned off by your organization.";
                case HyperVStatus.NotInstalled:
                    copyText = EnableCommand;
                    return "Hyper-V is not installed.";
                case HyperVStatus.NoModule:
                    copyText = ModuleCommand;
                    return "The Hyper-V PowerShell module is not installed.";
                case HyperVStatus.NoAccess:
                    // The group by its SID, because its name is translated on Windows in other languages.
                    copyText = "Add-LocalGroupMember -SID 'S-1-5-32-578' -Member " + HyperVScripts.Quote(account ?? "");
                    return "Run PackVice as administrator, or join the Hyper-V Administrators group.";
                case HyperVStatus.NoVmChosen: return "Choose the VM in Settings > Hyper-V.";
                case HyperVStatus.VmNotFound: return "The VM was not found.";
                case HyperVStatus.NoCheckpointChosen: return "Choose the checkpoint in Settings > Hyper-V.";
                case HyperVStatus.CheckpointNotFound: return "The checkpoint was not found.";
                case HyperVStatus.NoUser: return "No user name for the VM.";
                case HyperVStatus.NoPassword: return "No password for the VM. Set it in Settings > Hyper-V.";
                default: return "Hyper-V is ready.";
            }
        }
    }

    // What the machines and checkpoints of this PC are, with the facts.
    public sealed class HyperVInventory
    {
        public HyperVFacts Facts = new HyperVFacts();
        public List<string> Vms = new List<string>();
        // Of the chosen VM.
        public List<string> Checkpoints = new List<string>();
    }

    // Reads this PC. Every part is best effort: a fact that cannot be read stays unknown.
    public static class HyperVReader
    {
        const string Namespace = @"root\virtualization\v2";

        public static HyperVInventory Read(HyperVConfig c)
        {
            HyperVInventory inv = new HyperVInventory();
            HyperVFacts f = inv.Facts;
            f.DisabledByPolicy = Policy.IsOn(PolicyNames.DisableHyperV);
            f.HasPassword = HyperVPassword.Has();
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    WindowsPrincipal p = new WindowsPrincipal(id);
                    f.Elevated = p.IsInRole(WindowsBuiltInRole.Administrator);
                    f.HyperVAdmin = p.IsInRole(new SecurityIdentifier("S-1-5-32-578"));
                    f.CanElevate = !f.Elevated && IsLimitedToken(id.Token);
                }
            }
            catch (Exception) { }
            try
            {
                string system = Environment.GetFolderPath(Environment.SpecialFolder.System);
                if (!string.IsNullOrEmpty(system))
                    f.ModulePresent = Directory.Exists(Path.Combine(system, @"WindowsPowerShell\v1.0\Modules\Hyper-V"));
            }
            catch (Exception) { }
            try
            {
                string vmId = null;
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(Namespace, "SELECT Name, ElementName, Caption, Description FROM Msvm_ComputerSystem"))
                {
                    foreach (ManagementBaseObject o in s.Get())
                    {
                        string name = o["Name"] as string, element = o["ElementName"] as string;
                        Guid g;
                        // The PC itself is in the list too; a virtual machine has a GUID as its name.
                        if (name == null || element == null || !Guid.TryParse(name, out g)) continue;
                        inv.Vms.Add(element);
                        if (c != null && string.Equals(element, c.Vm, StringComparison.OrdinalIgnoreCase)) vmId = name;
                    }
                }
                f.Installed = true;
                // An account without the rights gets an empty list, not an error.
                if (f.Allowed) f.VmFound = vmId != null;
                if (vmId != null)
                {
                    using (ManagementObjectSearcher s = new ManagementObjectSearcher(Namespace, "SELECT ElementName, VirtualSystemType, VirtualSystemIdentifier FROM Msvm_VirtualSystemSettingData"))
                    {
                        foreach (ManagementBaseObject o in s.Get())
                        {
                            string type = o["VirtualSystemType"] as string, owner = o["VirtualSystemIdentifier"] as string, element = o["ElementName"] as string;
                            if (type == null || element == null || !type.StartsWith("Microsoft:Hyper-V:Snapshot:", StringComparison.OrdinalIgnoreCase)) continue;
                            if (string.Equals(owner, vmId, StringComparison.OrdinalIgnoreCase)) inv.Checkpoints.Add(element);
                        }
                    }
                    f.CheckpointFound = c != null && inv.Checkpoints.Exists(delegate (string n) { return string.Equals(n, c.Checkpoint, StringComparison.OrdinalIgnoreCase); });
                }
            }
            catch (ManagementException ex)
            {
                if (ex.ErrorCode == ManagementStatus.InvalidNamespace) f.Installed = false;
            }
            catch (Exception) { }
            inv.Vms.Sort(StringComparer.OrdinalIgnoreCase);
            inv.Checkpoints.Sort(StringComparer.OrdinalIgnoreCase);
            return inv;
        }

        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool GetTokenInformation(IntPtr token, int infoClass, out int info, int length, out int returned);

        // TokenElevationType (18): 3 is the limited token of an administrator under User Account Control.
        static bool IsLimitedToken(IntPtr token)
        {
            try
            {
                int type, size;
                return GetTokenInformation(token, 18, out type, 4, out size) && type == 3;
            }
            catch (Exception) { return false; }
        }

        public static string CurrentAccount()
        {
            return Environment.UserDomainName + "\\" + Environment.UserName;
        }
    }

    // DPAPI for the current user. The test script opens the password with the same scope and entropy.
    public sealed class HyperVProtector : ISecretProtector
    {
        public const string EntropyText = "PackVice hyper-v v1";

        public byte[] Protect(byte[] data)
        {
            return ProtectedData.Protect(data, Encoding.UTF8.GetBytes(EntropyText), DataProtectionScope.CurrentUser);
        }

        public byte[] Unprotect(byte[] data)
        {
            return ProtectedData.Unprotect(data, Encoding.UTF8.GetBytes(EntropyText), DataProtectionScope.CurrentUser);
        }
    }

    // The password of the VM user, encrypted in a file of its own. It is never written into a script, a log or a run folder.
    public static class HyperVPassword
    {
        // Replaced in tests.
        public static string FilePath = Path.Combine(Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PackVice"), "Tests"), "hyperv-password.bin");
        public static ISecretProtector Protector = new HyperVProtector();

        // An empty password removes the saved one.
        public static void Set(string password)
        {
            if (Settings.ReadOnly) return;
            if (string.IsNullOrEmpty(password))
            {
                if (File.Exists(FilePath)) File.Delete(FilePath);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            SafeIo.WriteAtomic(FilePath, Protector.Protect(Encoding.UTF8.GetBytes(password)));
        }

        public static bool Has()
        {
            try { return File.Exists(FilePath); }
            catch (Exception) { return false; }
        }
    }
}
