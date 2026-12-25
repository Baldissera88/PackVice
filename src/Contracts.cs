using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Forms;

// The shared contracts of PackVice 3.0: what the pages, the shell and the engines agree on.

namespace PackVice
{
    // ---------------------------------------------------------------------------------------------------------------
    // Pages
    // ---------------------------------------------------------------------------------------------------------------

    // The id of every page. The sidebar order and the class names are in Ui.Registry.cs (WP1).
    public static class PageIds
    {
        public const string Home = "home";
        public const string Library = "library";
        public const string Analyze = "analyze";
        public const string InstalledApps = "installed-apps";
        public const string Winget = "winget";
        public const string MsiEditor = "msi-editor";
        public const string MsiCompare = "msi-compare";
        public const string BuildMsi = "build-msi";
        public const string Script = "script";
        public const string Resources = "exe-resources";
        public const string Psadt = "psadt";
        public const string Sign = "sign";
        public const string IntunePackage = "intune-package";
        public const string Sandbox = "sandbox";
        public const string Publish = "publish";
        public const string Capture = "capture";
        public const string Watch = "watch";
        public const string Settings = "settings";

        public static readonly string[] All =
        {
            Home, Library, Analyze, InstalledApps, Winget, MsiEditor, MsiCompare, BuildMsi, Capture, Script, Resources, Psadt, Sign,
            IntunePackage, Sandbox, Publish, Watch, Settings
        };
    }

    // The groups of the sidebar, in order.
    public static class PageGroups
    {
        public const string Start = "Start";
        public const string Inspect = "Inspect";
        public const string Build = "Build";
        public const string Intune = "Intune";
        public const string Bottom = "";
    }

    // What a page asks another page to do with a handoff.
    public static class HandoffActions
    {
        public const string Open = "open";                       // open Path (or Paths) on the page
        public const string Prefill = "prefill";                 // fill the page from Package
        public const string Compare = "compare";                 // MSI compare: Paths[0] and Paths[1]
        public const string Check = "check";                     // MSI compare page: run the checks on Path
        public const string UninstallUpdate = "uninstall-update"; // Build MSI: only the uninstall command of Package changes, build the MSI again
        public const string Test = "test";                       // Sandbox: test Package
        public const string SaveToLibrary = "save-to-library";   // Library: save Package as a new app or a new version
        public const string NewVersion = "new-version";          // Library: start a new version of Package.LibraryAppId
        public const string PublishNew = "publish-new";          // Publish: create a new Win32 app
        public const string PublishUpdate = "publish-update";    // Publish: new content and settings for Package.IntuneAppId
        public const string PublishSupersede = "publish-supersede"; // Publish: new app that supersedes Package.IntuneAppId
    }

    // What one page hands to another through IAppHost.Go.
    public sealed class Handoff
    {
        public string Action = HandoffActions.Open;
        public string Path;
        public string[] Paths;
        public AppPackage Package;
        // The page id the handoff came from, so the target can offer a way back.
        public string From;

        public static Handoff ForPath(string path)
        {
            Handoff h = new Handoff();
            h.Path = path;
            return h;
        }

        public static Handoff ForPaths(string action, string[] paths)
        {
            Handoff h = new Handoff();
            h.Action = action;
            h.Paths = paths;
            if (paths != null && paths.Length > 0) h.Path = paths[0];
            return h;
        }

        public static Handoff ForPackage(string action, AppPackage package)
        {
            Handoff h = new Handoff();
            h.Action = action;
            h.Package = package;
            return h;
        }
    }

    // One line of the command palette offered by a page while it is shown.
    public sealed class PageCommand
    {
        public string Title = "", Detail = "", Keywords = "", Shortcut;
        public bool Enabled = true;
        public Action Run;

        public PageCommand() { }

        public PageCommand(string title, string detail, Action run)
        {
            Title = title;
            Detail = detail;
            Run = run;
        }
    }

    // What the main window gives every page. MainForm (WP1) implements it.
    public interface IAppHost
    {
        IWin32Window Owner { get; }
        string ActivePageId { get; }
        // A screenshot run (--shot): pages show made-up data and read nothing from this PC or the network.
        bool IsShot { get; }

        // A line in the Activity panel. Safe from any thread.
        void Log(string text);
        // The busy text in the status strip, or null when done. UI thread only.
        void SetBusy(string text);
        // A short note in the top bar that goes away by itself. Safe from any thread.
        void Note(string text);
        // Shows a page and hands it something. False when the page is not there or is turned off by policy.
        bool Go(string pageId, Handoff handoff);
        void AddRecent(string path, string pageId);
    }

    // Implemented by the main window next to IAppHost: the busy text with a progress percentage and a Cancel button.
    // ToolPage.Run uses it for a job with progress. Added in F1b.
    public interface IBusyDisplay
    {
        // percent 0-100, or -1 when the length is not known. cancel: null hides the Cancel button. text null: done.
        void SetBusy(string text, int percent, Action cancel);
    }

    // A background job started with ToolPage.Run. Safe from the worker thread.
    public interface IJob
    {
        CancellationToken Cancel { get; }
        void Log(string text);
        // percent 0-100, or -1 when the length is not known.
        void Progress(int percent, string text);
    }

    // A block of the Settings page that a feature package provides. Listed by class name in SettingsRegistry (Ui.Registry.cs).
    // The class needs a public parameterless constructor.
    public interface ISettingsSection
    {
        string Id { get; }
        string Title { get; }
        string Summary { get; }
        // Words the Settings search and the command palette match.
        string Keywords { get; }
        // Dock=Top control, styled by the Settings page with UiStyle.Apply.
        Control Create(IAppHost host);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Settings, policies and usage counters
    // ---------------------------------------------------------------------------------------------------------------

    // Value names under HKCU\Software\PackVice. Read and write them with Settings (Settings.cs, WP1).
    public static class PrefKeys
    {
        // Platform (WP1)
        public const string Theme = "Theme";
        public const string SidebarFolded = "SidebarFolded";
        public const string StartPage = "StartPage";
        public const string WelcomeSeen = "WelcomeSeen";
        public const string Recent = "Recent";
        public const string ActivityOpen = "ActivityOpen";
        public const string UpdateCheck = "UpdateCheck";
        public const string LastVersion = "LastVersion";
        public const string LastPage = "LastPage";
        public const string LibraryKeepBuilds = "LibraryKeepBuilds";
        // Existing pages (WP2)
        public const string Manufacturer = "Manufacturer";
        public const string TimestampUrl = "TimestampUrl";
        public const string CertThumbprint = "CertThumbprint";
        public const string OutputFolder = "OutputFolder";
        // Publish to Intune (WP3)
        public const string GraphClientId = "GraphClientId";
        public const string GraphTenant = "GraphTenant";
        public const string SignInMethod = "SignInMethod";
        public const string StaySignedIn = "StaySignedIn";
        public const string LookUpGroups = "LookUpGroups";
        public const string PublishAssignByDefault = "PublishAssignByDefault";
        // Sandbox, Installed apps, PSADT (WP4)
        public const string SandboxMemoryMB = "SandboxMemoryMB";
        public const string SandboxNetworking = "SandboxNetworking";
        public const string SandboxAsSystem = "SandboxAsSystem";
        public const string Sandbox32Bit = "Sandbox32Bit";
        public const string SandboxTimeoutMinutes = "SandboxTimeoutMinutes";
        public const string SandboxCloseWhenDone = "SandboxCloseWhenDone";
        public const string SandboxUninstallMode = "SandboxUninstallMode";
        public const string RemoteComputers = "RemoteComputers";
        public const string PsadtAuthor = "PsadtAuthor";
        public const string LogVicePath = "LogVicePath";
        // Winget and Library (WP5)
        public const string WingetIndexMaxAgeHours = "WingetIndexMaxAgeHours";
        public const string DownloadFolder = "DownloadFolder";
        public const string LibraryFolder = "LibraryFolder";
        // Test environments and the test gate
        public const string TestEnvironment = "TestEnvironment";
        public const string HyperVVm = "HyperVVm";
        public const string HyperVCheckpoint = "HyperVCheckpoint";
        public const string HyperVUser = "HyperVUser";
        public const string HyperVRevertAfter = "HyperVRevertAfter";
        public const string PublishWithoutTest = "PublishWithoutTest";
        // Blueprints and capture
        public const string ActiveBlueprint = "ActiveBlueprint";
        public const string CaptureExclusions = "CaptureExclusions";
        public const string CaptureInteractive = "CaptureInteractive";
        // Automation and the update watch
        public const string WatchAllowUnhashed = "WatchAllowUnhashed";
        public const string AppSignInTenant = "AppSignInTenant";
        public const string AppSignInClientId = "AppSignInClientId";
        public const string AppSignInMethod = "AppSignInMethod";
    }

    // Value names under HKLM\SOFTWARE\Policies\PackVice (policy/PackVice.admx). Read them with Policy (Settings.cs, WP1).
    public static class PolicyNames
    {
        public const string Key = @"SOFTWARE\Policies\PackVice";
        public const string DisableUpdateCheck = "DisableUpdateCheck";   // DWORD 1
        public const string DisableUsageData = "DisableUsageData";       // DWORD 1
        public const string DisableGraphSignIn = "DisableGraphSignIn";   // DWORD 1: no sign-in, Publish to Intune is hidden
        public const string GraphClientId = "GraphClientId";             // string GUID
        public const string GraphTenant = "GraphTenant";                 // string: tenant ID or domain
        public const string DisableWinget = "DisableWinget";             // DWORD 1: Winget page hidden
        public const string DisablePsadtDownload = "DisablePsadtDownload"; // DWORD 1: script only
        public const string LibraryFolder = "LibraryFolder";             // string: fixed library folder (shared)
        public const string DisableSandboxNetworking = "DisableSandboxNetworking"; // DWORD 1
        public const string BlockHashMismatch = "BlockWingetHashMismatch"; // DWORD 1: a winget download that differs from the manifest is always deleted
        public const string TestGate = "TestGate";                       // DWORD 1: publish always needs a passed test; 0: users may turn that off
        public const string DisableHyperV = "DisableHyperV";             // DWORD 1
        public const string BlueprintFolder = "BlueprintFolder";         // string: fixed blueprint folder (shared)
        public const string Blueprint = "Blueprint";                     // string: the blueprint everyone uses
        public const string DisableUpdateWatch = "DisableUpdateWatch";   // DWORD 1: Update watch page hidden
        public const string DisableAppSignIn = "DisableAppSignIn";       // DWORD 1: no sign-in as an app
        public const string AllowUnhashedDownloads = "AllowUnhashedDownloads"; // DWORD 1: the update watch may use a download without a hash
    }

    // Names of the anonymous usage counters. Count them with Usage.Count. Never put a file, app, tenant or computer name in a counter.
    public static class UsageCounters
    {
        public const string PageShown = "page_";                // + page id, counted by the shell
        public const string Palette = "palette_run";
        public const string AnalyzeFile = "analyze_file";
        public const string MsiSave = "msi_save";
        public const string MstSave = "mst_save";
        public const string MsiBuild = "msi_build";
        public const string ScriptExe = "script_exe";
        public const string ExeResources = "exe_resources";
        public const string IntuneWinCreate = "intunewin_create";
        public const string IntuneWinExtract = "intunewin_extract";
        public const string Sign = "sign_files";
        public const string MsiCompare = "msi_compare";
        public const string MsiCheck = "msi_check";
        public const string MsiReportExport = "msi_report_export";
        public const string SignIn = "signin_ok";
        public const string SignInFallback = "signin_device_code";
        public const string PublishNew = "publish_new";
        public const string PublishUpdate = "publish_update";
        public const string PublishSupersede = "publish_supersede";
        public const string PublishAssign = "publish_assign";
        public const string PublishFailed = "publish_failed";
        public const string SandboxRun = "sandbox_run";
        public const string SandboxPassed = "sandbox_passed";
        public const string SandboxFailed = "sandbox_failed";
        public const string InstalledLocal = "installed_local";
        public const string InstalledRemote = "installed_remote";
        public const string InstalledExport = "installed_export";
        public const string PsadtCreate = "psadt_create";
        public const string PsadtDownload = "psadt_download";
        public const string WingetSearch = "winget_search";
        public const string WingetDownload = "winget_download";
        public const string LibrarySave = "library_save";
        public const string LibraryNewVersion = "library_new_version";
        public const string HyperVRun = "hyperv_run";
        public const string GateBlocked = "gate_blocked";
        public const string GateOverride = "gate_override";
        public const string CaptureRun = "capture_run";
        public const string CaptureMsi = "capture_msi";
        public const string MsixBuild = "msix_build";
        public const string BlueprintApply = "blueprint_apply";
        public const string DocSave = "doc_save";
        public const string WatchRun = "watch_run";
        public const string WatchPublish = "watch_publish";
        public const string CliRun = "cli_run";
        public const string AppSignIn = "signin_app";
    }

    // Counts a usage counter when usage data is on. WP1 sets Counter at start-up (Telemetry.Count); null in tests.
    public static class Usage
    {
        public static Action<string> Counter;

        public static void Count(string name)
        {
            Action<string> c = Counter;
            if (c == null || string.IsNullOrEmpty(name)) return;
            try { c(name); }
            catch (Exception) { }
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The app package: what Analyze, Winget, Installed apps, Library, Intune package, Sandbox, PSADT and Publish share
    // ---------------------------------------------------------------------------------------------------------------

    public enum InstallContext { System, User }

    public enum RestartBehavior { BasedOnReturnCode, Allow, Suppress, Force }

    public enum ReturnCodeKind { Success, SoftReboot, HardReboot, Retry, Failed }

    public enum RuleKind { MsiProductCode, File, Registry, Script }

    public enum FileCheck { Exists, DoesNotExist, Version, SizeInMB, ModifiedDate, CreatedDate }

    public enum RegistryCheck { Exists, DoesNotExist, String, Integer, Version }

    public enum CompareOp { NotConfigured, Equal, NotEqual, GreaterThan, GreaterThanOrEqual, LessThan, LessThanOrEqual }

    // The output type of a requirement script. None for a detection script (detected = exit code 0 and output on STDOUT).
    public enum ScriptOutput { None, String, DateTime, Integer, Float, Version, Boolean }

    public enum AssignmentIntent { Required, Available, Uninstall }

    public enum AssignmentTarget { Group, AllDevices, AllUsers }

    public sealed class ReturnCode
    {
        public int Code;
        public ReturnCodeKind Kind;

        public ReturnCode() { }
        public ReturnCode(int code, ReturnCodeKind kind) { Code = code; Kind = kind; }
    }

    // One detection or requirement rule, in the shape of the Intune win32LobApp rules.
    public sealed class AppRule
    {
        public RuleKind Kind;
        public CompareOp Op = CompareOp.NotConfigured;
        // The value to compare with (a version, a number, a text or a date in ISO 8601).
        public string Value;
        public bool Check32On64;

        // MsiProductCode
        public string ProductCode;

        // File: folder and file or folder name, like "C:\Program Files\Example Notes" and "notes.exe"
        public string Path;
        public string FileOrFolder;
        public FileCheck FileCheck = FileCheck.Exists;

        // Registry: full key like "HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{GUID}"
        public string KeyPath;
        public string ValueName;
        public RegistryCheck RegistryCheck = RegistryCheck.Exists;

        // Script: the PowerShell text (not Base64)
        public string ScriptText;
        public bool RunAs32Bit;
        public bool EnforceSignatureCheck;
        // Requirement scripts only
        public ScriptOutput Output = ScriptOutput.None;
        public bool RunAsUser;
        public string DisplayName;

        // Keys of a newer PackVice that the library file held and this one does not know. Written back unchanged (WP5).
        public Dictionary<string, object> Extra;

        public AppRule Clone()
        {
            return (AppRule)MemberwiseClone();
        }

        public static AppRule MsiCode(string productCode)
        {
            AppRule r = new AppRule();
            r.Kind = RuleKind.MsiProductCode;
            r.ProductCode = productCode;
            return r;
        }
    }

    public sealed class AppAssignment
    {
        public AssignmentIntent Intent = AssignmentIntent.Required;
        public AssignmentTarget Target = AssignmentTarget.Group;
        public string GroupId;
        public string GroupName;
        public bool Exclude;
        // showAll, showReboot or hideAll
        public string Notifications = "showAll";

        public AppAssignment Clone()
        {
            return (AppAssignment)MemberwiseClone();
        }
    }

    // A Win32 app as PackVice knows it: the files, the commands, the rules and where it came from.
    public sealed class AppPackage
    {
        // Identity
        public string Name, Publisher, Version, Description, Notes, InformationUrl, PrivacyUrl, Developer, Owner;
        public string IconPath;

        // Content: the source folder, the setup file in it (relative), and the .intunewin made from them.
        public string SourceFolder, SetupFile, IntuneWinPath;

        // Commands and behavior
        public string InstallCommand, UninstallCommand;
        public InstallContext Context = InstallContext.System;
        public RestartBehavior Restart = RestartBehavior.BasedOnReturnCode;
        public int MaxRunMinutes = 60;
        public bool AllowAvailableUninstall = true;
        public List<ReturnCode> ReturnCodes = StandardReturnCodes();

        // Rules
        public List<AppRule> Detection = new List<AppRule>();
        public List<AppRule> Requirements = new List<AppRule>();
        // "x64", "x86", "x64,x86", "arm64" or "x64,arm64"
        public string Architectures = "x64,x86";
        // A windowsMinimumOperatingSystem property name, like "v10_1607"
        public string MinimumWindows = "v10_1607";

        // MSI facts, when the setup file is an MSI
        public bool IsMsi;
        public string ProductCode, UpgradeCode;

        // Where it came from
        public string WingetId, WingetVersion, InstallerUrl, InstallerSha256;

        // Links
        public string LibraryAppId;
        public string IntuneAppId, TenantId;
        public List<AppAssignment> Assignments = new List<AppAssignment>();

        // Keys of a newer PackVice that the library file held and this one does not know. Written back unchanged (WP5).
        public Dictionary<string, object> Extra;

        public static List<ReturnCode> StandardReturnCodes()
        {
            List<ReturnCode> l = new List<ReturnCode>();
            l.Add(new ReturnCode(0, ReturnCodeKind.Success));
            l.Add(new ReturnCode(1707, ReturnCodeKind.Success));
            l.Add(new ReturnCode(3010, ReturnCodeKind.SoftReboot));
            l.Add(new ReturnCode(1641, ReturnCodeKind.HardReboot));
            l.Add(new ReturnCode(1618, ReturnCodeKind.Retry));
            return l;
        }

        public AppPackage Clone()
        {
            AppPackage p = (AppPackage)MemberwiseClone();
            p.ReturnCodes = new List<ReturnCode>();
            foreach (ReturnCode c in ReturnCodes) p.ReturnCodes.Add(new ReturnCode(c.Code, c.Kind));
            p.Detection = new List<AppRule>();
            foreach (AppRule r in Detection) p.Detection.Add(r.Clone());
            p.Requirements = new List<AppRule>();
            foreach (AppRule r in Requirements) p.Requirements.Add(r.Clone());
            p.Assignments = new List<AppAssignment>();
            foreach (AppAssignment a in Assignments) p.Assignments.Add(a.Clone());
            return p;
        }

        // The full path of the setup file, or null.
        public string SetupPath
        {
            get
            {
                if (string.IsNullOrEmpty(SourceFolder) || string.IsNullOrEmpty(SetupFile)) return null;
                return System.IO.Path.Combine(SourceFolder, SetupFile);
            }
        }
    }

    // Sent after a successful publish, so the library can store the Intune app id.
    public sealed class PublishResult
    {
        public AppPackage Package;
        public string TenantId, AppId, ContentVersion, SupersededAppId;
        // HandoffActions.PublishNew, PublishUpdate or PublishSupersede
        public string Mode;
        public DateTime Utc;
    }

    public static class AppEvents
    {
        public static event Action<PublishResult> Published;

        public static void RaisePublished(PublishResult r)
        {
            Action<PublishResult> h = Published;
            if (h == null || r == null) return;
            try { h(r); }
            catch (Exception) { }
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Seams, so the engines run in tests on Linux
    // ---------------------------------------------------------------------------------------------------------------

    public sealed class HttpResult
    {
        // HTTP status, or 0 when the host could not be reached, -1 when the URL was refused, -2 when the hash did not match.
        public int Status;
        public string Text;
        public string Error;
        public string FinalUrl;
        public long Bytes;
        // Upper-case hex SHA256 of a download.
        public string Sha256;
        public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public bool Ok { get { return Status >= 200 && Status < 300; } }
    }

    // Plain HTTPS for GitHub, winget and PSADT. WP1 implements it as WebHttp (Net.Http.cs); tests use a fake.
    public interface IHttp
    {
        // Only hosts on the WebHttp allow-list. maxBytes caps the answer.
        HttpResult GetText(string url, IDictionary<string, string> headers, long maxBytes, CancellationToken cancel);
        // Any https host when expectedSha256 is given; otherwise only the allow-list. The file is deleted when the hash
        // does not match (Status -2) or the download fails.
        HttpResult Download(string url, string targetFile, string expectedSha256, long maxBytes, Action<long, long> progress, CancellationToken cancel);
    }

    // An IHttp that can keep a download whose hash did not match, so that it can be checked. The file is moved to
    // quarantineFile (Status -2, Sha256 is the real hash) instead of being deleted. The caller deletes it.
    public interface IQuarantineHttp : IHttp
    {
        HttpResult Download(string url, string targetFile, string expectedSha256, long maxBytes, Action<long, long> progress, CancellationToken cancel, string quarantineFile);
    }

    public sealed class GraphResponse
    {
        public int Status;
        // The body as a JSON object (Json.Parse), or null for an empty or non-JSON body.
        public Dictionary<string, object> Json;
        public string Text;
        public string Location;
        public string RequestId;

        public bool Ok { get { return Status >= 200 && Status < 300; } }
    }

    // Microsoft Graph with the token of the signed-in account. WP3 implements it; tests use a fake.
    public interface IGraphClient
    {
        string TenantId { get; }
        string Upn { get; }
        // pathOrUrl: "/beta/deviceAppManagement/mobileApps" or a full https://graph.microsoft.com URL (nextLink).
        // headers: extra request headers (ConsistencyLevel), or null. Retries 429/502/503/504 inside.
        // Throws GraphException (WP3) when Graph cannot be reached.
        GraphResponse Send(string method, string pathOrUrl, string jsonBody, IDictionary<string, string> headers, CancellationToken cancel);
    }

    // Azure Blob Storage block upload with the SAS URI Intune gives. WP3 implements it; tests use a fake.
    public interface IBlobTransport
    {
        // Put Block. Returns the HTTP status (201 when stored).
        int PutBlock(string sasUri, string blockId, byte[] buffer, int count, CancellationToken cancel);
        // Put Block List with the ids in order. Returns the HTTP status (201 when committed).
        int PutBlockList(string sasUri, IList<string> blockIds, CancellationToken cancel);
    }

    public enum RegHive { LocalMachine, Users, CurrentUser }

    // Reads a registry, here or on another PC. WP4 implements it (local, WMI StdRegProv, Remote Registry); tests use a fake.
    public interface IRegReader : IDisposable
    {
        // null for this PC
        string Computer { get; }
        // null when the key does not exist. view32: the 32-bit view (WOW6432Node) on a 64-bit Windows.
        string[] SubKeys(RegHive hive, string path, bool view32);
        // name -> string, int, long, string[] or byte[]; null when the key does not exist.
        Dictionary<string, object> Values(RegHive hive, string path, bool view32);
    }

    // The tables and summary of one MSI or MSI+MST. WP2 implements it over MsiDatabase; tests use a fake.
    public interface IMsiSource : IDisposable
    {
        string Path { get; }
        List<string> Tables();
        // Binary cells are BinaryMarker.Instance; use StreamHash for them.
        MsiTable Load(string table);
        SummaryInfo Summary();
        // SHA256 (hex) of a binary cell, or null when it cannot be read.
        string StreamHash(string table, object[] row, int column);
    }

    // Services that one package provides and others use, set at start-up by the providing package's hook class
    // (StartupHooks in Ui.Registry.cs). Callers must handle null: the provider may be missing in a test or a partial build.
    public static class Services
    {
        // WP1: WebHttp
        public static IHttp Http;
        // WP2 (PackageGuess.FromSetupFile): a package from the full path of an MSI, EXE or script, with name, publisher,
        // version, silent commands, MSI facts and a detection rule where one is known. Throws for an unreadable file.
        public static Func<string, AppPackage> GuessPackage;
        // WP4 (DetectionScript.ForRules): a PowerShell script that checks the rules like Intune does (exit 0 and output
        // when detected). Used by Publish to offer "Test detection on this PC" and by Library.
        public static Func<IList<AppRule>, string> DetectionScript;
    }
}
