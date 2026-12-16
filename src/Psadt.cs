namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;

    public sealed class PsadtProject
    {
        public AppPackage Package;
        public string OutputFolder;
        public string Vendor, AppName, AppVersion;
        // x64, x86 or empty
        public string Arch = "";
        public string Lang = "EN";
        public string Revision = "01";
        public string Author = "";
        public string ScriptVersion = "1.0.0";
        // yyyy-MM-dd; today when empty
        public string ScriptDate;
        public List<string> CloseProcesses = new List<string>();
        public bool ShowWelcome = true;
        public int DeferTimes = 3;
        public bool ShowProgress = true;
        // The installer, relative to Files
        public string InstallerFile;
        // true: the whole source folder goes to Files. false: only the installer and the transform.
        public bool WholeSourceFolder = true;
        public string InstallArgs;
        public string Transform;
        public bool IsMsi;
        public string UninstallCommand;
        public string UninstallProductCode;
        public string RepairArgs;

        // A project from a package: names, the installer and the commands, split like PSADT wants them.
        public static PsadtProject FromPackage(AppPackage p)
        {
            PsadtProject j = new PsadtProject();
            j.Package = p;
            j.AppName = p.Name;
            j.Vendor = p.Publisher;
            j.AppVersion = p.Version;
            j.InstallerFile = p.SetupFile;
            bool msi = p.IsMsi || (p.SetupFile != null && p.SetupFile.EndsWith(".msi", StringComparison.OrdinalIgnoreCase));
            j.IsMsi = msi;
            j.UninstallProductCode = p.ProductCode;
            j.UninstallCommand = p.UninstallCommand;
            if (msi)
            {
                string transform, args;
                PsadtScript.ParseMsiInstall(p.InstallCommand, out transform, out args);
                j.Transform = transform;
                j.InstallArgs = args;
                if (string.IsNullOrEmpty(j.UninstallProductCode)) j.UninstallProductCode = UninstallGuess.MsiCodeFrom(p.UninstallCommand);
            }
            else
            {
                j.InstallArgs = PsadtScript.ExeArguments(p.InstallCommand, p.SetupFile);
            }
            if (p.Architectures != null)
            {
                if (p.Architectures == "x64") j.Arch = "x64";
                else if (p.Architectures == "x86") j.Arch = "x86";
            }
            return j;
        }
    }

    public static class PsadtScript
    {
        // The release the generated script was written for.
        public const string TestedVersion = "4.1.8";
        public const string ModuleGuid = "8c3c366b-8606-4576-9f2d-4051144f7ca2";

        public const string MarkerPreInstall = "## <Perform Pre-Installation tasks here>";
        public const string MarkerInstall = "## <Perform Installation tasks here>";
        public const string MarkerPreUninstall = "## <Perform Pre-Uninstallation tasks here>";
        public const string MarkerUninstall = "## <Perform Uninstallation tasks here>";
        public const string MarkerRepair = "## <Perform Repair tasks here>";

        static readonly string[] Markers = { MarkerPreInstall, MarkerInstall, MarkerPreUninstall, MarkerUninstall, MarkerRepair };
        // The variable names of the 4.2 template, in the same order as Markers.
        static readonly string[] VariableNames = { "Pre-Install", "Install", "Pre-Uninstall", "Uninstall", "Repair" };

        // A single-quoted PowerShell string. PowerShell treats the typographic single quotes like the plain one, so all are doubled.
        public static string Q(string s)
        {
            if (s == null) s = "";
            StringBuilder sb = new StringBuilder("'");
            foreach (char c in s)
            {
                sb.Append(c);
                if (c == '\'' || c == '‘' || c == '’' || c == '‚' || c == '‛') sb.Append(c);
            }
            sb.Append('\'');
            return sb.ToString();
        }

        static string QList(IList<string> items)
        {
            StringBuilder sb = new StringBuilder("@(");
            for (int i = 0; i < items.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(Q(items[i]));
            }
            return sb.Append(')').ToString();
        }

        static List<string> Processes(PsadtProject p)
        {
            List<string> l = new List<string>();
            foreach (string s in p.CloseProcesses)
            {
                string n = (s ?? "").Trim();
                if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 4);
                if (n.Length > 0 && !l.Contains(n)) l.Add(n);
            }
            return l;
        }

        // The arguments of an EXE install command: what follows the setup file.
        public static string ExeArguments(string command, string setupFile)
        {
            if (string.IsNullOrEmpty(command)) return null;
            string exe, args;
            UninstallGuess.Split(command, out exe, out args);
            if (!string.IsNullOrEmpty(setupFile))
            {
                string name = Path.GetFileName(setupFile.Replace('/', '\\'));
                string given = Path.GetFileName(exe.Replace('/', '\\'));
                if (!string.Equals(name, given, StringComparison.OrdinalIgnoreCase))
                {
                    // The command does not start with the setup file (cmd /c, powershell), so there are no plain arguments to give.
                    return null;
                }
            }
            return args.Length == 0 ? null : args;
        }

        // The TRANSFORMS value and the other properties (NAME=value) of an msiexec install command.
        public static void ParseMsiInstall(string command, out string transform, out string args)
        {
            transform = null;
            args = null;
            if (string.IsNullOrEmpty(command)) return;
            List<string> keep = new List<string>();
            foreach (Match m in Regex.Matches(command, "(?:[^\\s\"]+|\"[^\"]*\")+"))
            {
                string tok = m.Value;
                Match prop = Regex.Match(tok, "^([A-Za-z_][A-Za-z0-9_]*)=(.*)$");
                if (!prop.Success) continue;
                string val = prop.Groups[2].Value;
                if (prop.Groups[1].Value.Equals("TRANSFORMS", StringComparison.OrdinalIgnoreCase))
                {
                    transform = val.Trim('"').TrimStart(':');
                    continue;
                }
                keep.Add(tok);
            }
            if (keep.Count > 0) args = string.Join(" ", keep.ToArray());
        }

        // The commands for one marker (without indentation).
        public static List<string> Commands(PsadtProject p, string marker)
        {
            List<string> c = new List<string>();
            string file = p.InstallerFile ?? "";
            if (marker == MarkerPreInstall)
            {
                if (p.ShowWelcome) c.Add(WelcomeCommand(p));
                if (p.ShowProgress) c.Add("Show-ADTInstallationProgress");
            }
            else if (marker == MarkerInstall)
            {
                if (p.IsMsi)
                {
                    string l = "Start-ADTMsiProcess -Action Install -FilePath " + Q(file);
                    if (!string.IsNullOrEmpty(p.Transform)) l += " -Transforms " + Q(p.Transform);
                    if (!string.IsNullOrEmpty(p.InstallArgs)) l += " -ArgumentList " + Q(p.InstallArgs);
                    c.Add(l);
                }
                else
                {
                    c.Add(ExeLine(file, p.InstallArgs));
                }
            }
            else if (marker == MarkerUninstall)
            {
                string code = p.UninstallProductCode;
                if (string.IsNullOrEmpty(code) && !string.IsNullOrEmpty(p.UninstallCommand)) code = UninstallGuess.MsiCodeFrom(p.UninstallCommand);
                if (!string.IsNullOrEmpty(code))
                {
                    c.Add("Start-ADTMsiProcess -Action Uninstall -ProductCode " + Q(code));
                }
                else if (!string.IsNullOrEmpty(p.UninstallCommand))
                {
                    string exe, args;
                    UninstallGuess.Split(p.UninstallCommand, out exe, out args);
                    c.Add(ExeLine(exe, args));
                }
                else if (p.IsMsi && file.Length > 0)
                {
                    c.Add("Start-ADTMsiProcess -Action Uninstall -FilePath " + Q(file));
                }
                else
                {
                    c.Add("# No uninstall command was set.");
                }
            }
            else if (marker == MarkerRepair)
            {
                if (p.IsMsi)
                {
                    c.Add("Start-ADTMsiProcess -Action Repair -FilePath " + Q(file));
                }
                else
                {
                    c.Add(ExeLine(file, string.IsNullOrEmpty(p.RepairArgs) ? p.InstallArgs : p.RepairArgs));
                }
            }
            return c;
        }

        static string WelcomeCommand(PsadtProject p)
        {
            List<string> procs = Processes(p);
            StringBuilder sb = new StringBuilder("Show-ADTInstallationWelcome");
            if (procs.Count > 0) sb.Append(" -CloseProcesses ").Append(QList(procs));
            sb.Append(" -AllowDefer -DeferTimes ").Append(p.DeferTimes.ToString(CultureInfo.InvariantCulture));
            sb.Append(" -CheckDiskSpace -PersistPrompt");
            return sb.ToString();
        }

        static string ExeLine(string file, string args)
        {
            string l = "Start-ADTProcess -FilePath " + Q(file);
            if (!string.IsNullOrEmpty(args)) l += " -ArgumentList " + Q(args);
            return l;
        }

        // Fills the template of the toolkit. A template without the markers gives a warning and the script PackVice writes itself.
        public static string FillTemplate(string templateText, PsadtProject p, out List<string> warnings)
        {
            warnings = new List<string>();
            string text = Fill(templateText, p, warnings);
            if (text == null)
            {
                text = Generate(p);
            }
            return text;
        }

        // null when the template is not one PackVice can fill.
        static string Fill(string templateText, PsadtProject p, List<string> warnings)
        {
            if (string.IsNullOrEmpty(templateText))
            {
                warnings.Add("The template script is empty. PackVice wrote its own script instead.");
                return null;
            }
            string nl = templateText.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
            List<string> lines = new List<string>(templateText.Replace("\r\n", "\n").Split('\n'));

            // Which kind of template: the 4.1 markers inside functions, or the 4.2 blocks in variables.
            int[] at = new int[Markers.Length];
            bool classic = true;
            for (int i = 0; i < Markers.Length; i++)
            {
                at[i] = IndexOfTrimmed(lines, Markers[i]);
                if (at[i] < 0) classic = false;
            }
            bool blocks = false;
            if (!classic)
            {
                blocks = true;
                for (int i = 0; i < VariableNames.Length; i++)
                {
                    at[i] = IndexOfBlock(lines, VariableNames[i]);
                    if (at[i] < 0) blocks = false;
                }
            }
            if (!classic && !blocks)
            {
                for (int i = 0; i < Markers.Length; i++)
                    if (IndexOfTrimmed(lines, Markers[i]) < 0) warnings.Add("The template has no marker " + Markers[i] + ".");
                warnings.Add("The template does not look like PSAppDeployToolkit 4. PackVice wrote its own script instead.");
                return null;
            }

            int start = -1, end = -1;
            for (int i = 0; i < lines.Count; i++)
            {
                if (start < 0 && Regex.IsMatch(lines[i], @"^\s*\$adtSession\s*=\s*@\{\s*$")) { start = i; continue; }
                if (start >= 0 && Regex.IsMatch(lines[i], @"^\}\s*$")) { end = i; break; }
            }
            if (start < 0 || end < 0)
            {
                warnings.Add("The template has no $adtSession block. PackVice wrote its own script instead.");
                return null;
            }

            // Work from the bottom, so the line numbers above stay valid: markers first, then the session block, then the dialogs.
            string date = string.IsNullOrEmpty(p.ScriptDate) ? DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : p.ScriptDate;
            bool welcomeInTemplate = lines.Exists(delegate (string l) { return l.Trim() == "Show-ADTInstallationWelcome @saiwParams"; });
            int[] order = new int[Markers.Length];
            for (int i = 0; i < order.Length; i++) order[i] = i;
            Array.Sort(order, delegate (int a, int b) { return at[b].CompareTo(at[a]); });
            foreach (int i in order)
            {
                List<string> cmds = Commands(p, Markers[i]);
                if (i == 0 && welcomeInTemplate)
                {
                    // The template already shows the welcome and progress dialogs. They are switched below.
                    cmds.RemoveAll(delegate (string c) { return c.StartsWith("Show-ADTInstallation", StringComparison.Ordinal); });
                }
                if (cmds.Count == 0) continue;
                string indent = classic ? Indent(lines[at[i]]) : "    ";
                List<string> add = new List<string>();
                for (int k = 0; k < cmds.Count; k++) add.Add(indent + cmds[k]);
                if (classic) add.Insert(0, "");
                lines.InsertRange(at[i] + 1, add);
            }

            SwitchDialogs(lines, p);

            SetSession(lines, start, end, p, date, warnings);
            return string.Join(nl, lines.ToArray());
        }

        static int IndexOfTrimmed(List<string> lines, string trimmed)
        {
            for (int i = 0; i < lines.Count; i++) if (lines[i].Trim() == trimmed) return i;
            return -1;
        }

        static int IndexOfBlock(List<string> lines, string name)
        {
            Regex re = new Regex(@"^\s*New-Variable\s+-Name\s+" + Regex.Escape(name) + @"\s+-Force\s+-Value\s+\{\s*$");
            for (int i = 0; i < lines.Count; i++) if (re.IsMatch(lines[i])) return i;
            return -1;
        }

        static string Indent(string line)
        {
            int n = 0;
            while (n < line.Length && (line[n] == ' ' || line[n] == '\t')) n++;
            return line.Substring(0, n);
        }

        // The dialogs of the template: defer count, and the welcome and progress calls when they are switched off.
        static void SwitchDialogs(List<string> lines, PsadtProject p)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                string t = lines[i].Trim();
                if (Regex.IsMatch(t, @"^DeferTimes\s*=\s*\d+$"))
                {
                    lines[i] = Indent(lines[i]) + "DeferTimes = " + p.DeferTimes.ToString(CultureInfo.InvariantCulture);
                }
                else if (!p.ShowWelcome && t == "Show-ADTInstallationWelcome @saiwParams")
                {
                    lines[i] = Indent(lines[i]) + "# " + t;
                }
                else if (!p.ShowProgress && t == "Show-ADTInstallationProgress")
                {
                    lines[i] = Indent(lines[i]) + "# " + t;
                }
            }
        }

        static void SetSession(List<string> lines, int start, int end, PsadtProject p, string date, List<string> warnings)
        {
            List<string> procs = Processes(p);
            Dictionary<string, string> values = new Dictionary<string, string>();
            values["AppVendor"] = Q(p.Vendor);
            values["AppName"] = Q(p.AppName);
            values["AppVersion"] = Q(p.AppVersion);
            values["AppArch"] = Q(p.Arch);
            values["AppLang"] = Q(string.IsNullOrEmpty(p.Lang) ? "EN" : p.Lang);
            values["AppRevision"] = Q(string.IsNullOrEmpty(p.Revision) ? "01" : p.Revision);
            values["AppScriptVersion"] = Q(string.IsNullOrEmpty(p.ScriptVersion) ? "1.0.0" : p.ScriptVersion);
            values["AppScriptDate"] = Q(date);
            values["AppScriptAuthor"] = Q(p.Author);
            if (procs.Count > 0) values["AppProcessesToClose"] = QList(procs);
            foreach (KeyValuePair<string, string> kv in values)
            {
                Regex re = new Regex(@"^(\s*" + kv.Key + @"\s*=\s*)('(?:[^']|'')*'|@\([^)]*\))(.*)$");
                bool found = false;
                for (int i = start + 1; i < end; i++)
                {
                    Match m = re.Match(lines[i]);
                    if (!m.Success) continue;
                    lines[i] = m.Groups[1].Value + kv.Value + m.Groups[3].Value;
                    found = true;
                    break;
                }
                if (!found) warnings.Add("The template has no " + kv.Key + " line.");
            }
        }

        // PackVice's own PSADT 4 script, for script only mode and for templates it cannot fill.
        public static string Generate(PsadtProject p)
        {
            List<string> warnings = new List<string>();
            string text = Fill(BuiltIn.Replace("\r\n", "\n").Replace("__VERSION__", TestedVersion).Replace("__GUID__", ModuleGuid), p, warnings);
            if (text == null) throw new InvalidOperationException("The built-in script could not be filled.");
            return text.Replace("\n", "\r\n");
        }

        const string BuiltIn = @"[CmdletBinding()]
param
(
    [Parameter(Mandatory = $false)]
    [ValidateSet('Install', 'Uninstall', 'Repair')]
    [System.String]$DeploymentType,

    [Parameter(Mandatory = $false)]
    [ValidateSet('Auto', 'Interactive', 'NonInteractive', 'Silent')]
    [System.String]$DeployMode,

    [Parameter(Mandatory = $false)]
    [System.Management.Automation.SwitchParameter]$SuppressRebootPassThru,

    [Parameter(Mandatory = $false)]
    [System.Management.Automation.SwitchParameter]$TerminalServerMode,

    [Parameter(Mandatory = $false)]
    [System.Management.Automation.SwitchParameter]$DisableLogging
)

## MARK: Variables
$adtSession = @{
    AppVendor = ''
    AppName = ''
    AppVersion = ''
    AppArch = ''
    AppLang = 'EN'
    AppRevision = '01'
    AppSuccessExitCodes = @(0)
    AppRebootExitCodes = @(1641, 3010)
    AppProcessesToClose = @()
    AppScriptVersion = '1.0.0'
    AppScriptDate = '2000-12-31'
    AppScriptAuthor = ''
    RequireAdmin = $true
    InstallName = ''
    InstallTitle = ''
    DeployAppScriptFriendlyName = $MyInvocation.MyCommand.Name
    DeployAppScriptParameters = $PSBoundParameters
    DeployAppScriptVersion = '__VERSION__'
}

function Install-ADTDeployment
{
    [CmdletBinding()]
    param
    (
    )

    ## MARK: Pre-Install
    $adtSession.InstallPhase = ""Pre-$($adtSession.DeploymentType)""
    ## <Perform Pre-Installation tasks here>

    ## MARK: Install
    $adtSession.InstallPhase = $adtSession.DeploymentType
    ## <Perform Installation tasks here>

    ## MARK: Post-Install
    $adtSession.InstallPhase = ""Post-$($adtSession.DeploymentType)""
}

function Uninstall-ADTDeployment
{
    [CmdletBinding()]
    param
    (
    )

    ## MARK: Pre-Uninstall
    $adtSession.InstallPhase = ""Pre-$($adtSession.DeploymentType)""
    if ($adtSession.AppProcessesToClose.Count -gt 0)
    {
        Show-ADTInstallationWelcome -CloseProcesses $adtSession.AppProcessesToClose -CloseProcessesCountdown 60
    }
    Show-ADTInstallationProgress
    ## <Perform Pre-Uninstallation tasks here>

    ## MARK: Uninstall
    $adtSession.InstallPhase = $adtSession.DeploymentType
    ## <Perform Uninstallation tasks here>

    ## MARK: Post-Uninstallation
    $adtSession.InstallPhase = ""Post-$($adtSession.DeploymentType)""
}

function Repair-ADTDeployment
{
    [CmdletBinding()]
    param
    (
    )

    ## MARK: Pre-Repair
    $adtSession.InstallPhase = ""Pre-$($adtSession.DeploymentType)""

    ## MARK: Repair
    $adtSession.InstallPhase = $adtSession.DeploymentType
    ## <Perform Repair tasks here>

    ## MARK: Post-Repair
    $adtSession.InstallPhase = ""Post-$($adtSession.DeploymentType)""
}

## MARK: Initialization
$ErrorActionPreference = [System.Management.Automation.ActionPreference]::Stop
$ProgressPreference = [System.Management.Automation.ActionPreference]::SilentlyContinue
Set-StrictMode -Version 1

try
{
    if (Test-Path -LiteralPath ""$PSScriptRoot\PSAppDeployToolkit\PSAppDeployToolkit.psd1"" -PathType Leaf)
    {
        Get-ChildItem -LiteralPath ""$PSScriptRoot\PSAppDeployToolkit"" -Recurse -File | Unblock-File -ErrorAction Ignore
        Import-Module -FullyQualifiedName @{ ModuleName = ""$PSScriptRoot\PSAppDeployToolkit\PSAppDeployToolkit.psd1""; Guid = '__GUID__'; ModuleVersion = '__VERSION__' } -Force
    }
    else
    {
        Import-Module -FullyQualifiedName @{ ModuleName = 'PSAppDeployToolkit'; Guid = '__GUID__'; ModuleVersion = '__VERSION__' } -Force
    }
    $iadtParams = Get-ADTBoundParametersAndDefaultValues -Invocation $MyInvocation
    $adtSession = Remove-ADTHashtableNullOrEmptyValues -Hashtable $adtSession
    $adtSession = Open-ADTSession @adtSession @iadtParams -PassThru
}
catch
{
    $Host.UI.WriteErrorLine((Out-String -InputObject $_ -Width ([System.Int32]::MaxValue)))
    exit 60008
}

## MARK: Invocation
try
{
    Get-ChildItem -LiteralPath $PSScriptRoot -Directory | & {
        process
        {
            if ($_.Name -match 'PSAppDeployToolkit\..+$')
            {
                Get-ChildItem -LiteralPath $_.FullName -Recurse -File | Unblock-File -ErrorAction Ignore
                Import-Module -Name $_.FullName -Force
            }
        }
    }
    & ""$($adtSession.DeploymentType)-ADTDeployment""
    Close-ADTSession
}
catch
{
    Write-ADTLogEntry -Message ""An unhandled error within [$($MyInvocation.MyCommand.Name)] has occurred.`n$(Resolve-ADTErrorRecord -ErrorRecord $_)"" -Severity 3
    Close-ADTSession -ExitCode 60001
}
";
    }
}
