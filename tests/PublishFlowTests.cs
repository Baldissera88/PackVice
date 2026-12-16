namespace PackVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;

    // The publish flow against a fake Graph and a fake blob store, with a fake clock.
    public static class PublishFlowTests
    {
        const string AppsPath = "/beta/deviceAppManagement/mobileApps";
        const string NewApp = "9a8b7c6d-5e4f-4a3b-8c2d-1e0f9a8b7c6d";
        const string OldApp = "3f2b8a10-5c4d-4e6f-9a7b-1c2d3e4f5a6b";
        const string Tenant = "0f9e8d7c-6b5a-4938-8271-a0b1c2d3e4f5";
        const string Sas1 = "https://examplestore.blob.core.windows.net/c/f1?sv=2020&sig=ONE";
        const string Sas2 = "https://examplestore.blob.core.windows.net/c/f1?sv=2020&sig=TWO";
        const int Mib6 = 6 * 1024 * 1024;

        sealed class Clock
        {
            public DateTime Now = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);
            public readonly List<int> Sleeps = new List<int>();
            public DateTime Read() { return Now; }
            public void Sleep(int ms) { Sleeps.Add(ms); Now = Now.AddMilliseconds(ms); }
        }

        sealed class TestJob : IJob
        {
            public readonly CancellationTokenSource Source = new CancellationTokenSource();
            public readonly List<string> Logs = new List<string>();
            public readonly List<int> Percents = new List<int>();
            public CancellationToken Cancel { get { return Source.Token; } }
            public void Log(string text) { Logs.Add(text); }
            public void Progress(int percent, string text) { Percents.Add(percent); }
        }

        // Behaves like the Intune endpoints that the flow uses.
        sealed class FakeGraph : IGraphClient
        {
            public readonly List<string> Calls = new List<string>();
            public readonly List<string> Bodies = new List<string>();
            public string Id = NewApp;
            public string AppType = "#microsoft.graph.win32LobApp";
            public bool AppMissing;
            public string ContentVersion = "1";
            public string CreateAnswer;                 // a Graph error for POST mobileApps: "400|message"
            public int UriPendingPolls = 2;             // polls that say pending before the upload address
            public int UriForever;                      // set 1: always pending
            public string UriState = "azureStorageUriRequestSuccess";
            public int RenewPendingPolls = 1;
            public int CommitPendingPolls = 2;
            public bool CommitForever;
            public string CommitState = "commitFileSuccess";
            public string AssignmentsJson = "{\"value\":[]}";
            public string PublishingState = "published";
            public Exception ThrowOnCall;               // thrown on a call that starts with this method and contains CallText
            public string ThrowOn;
            public string SecondUri = Sas2;

            int uriPolls, renewPolls, commitPolls;
            string phase = "new";                       // new, renew, commit
            public Clock Clock;

            public string TenantId { get { return Tenant; } }
            public string Upn { get { return "alex@example.onmicrosoft.com"; } }

            static GraphResponse R(int status, string json)
            {
                GraphResponse r = new GraphResponse();
                r.Status = status;
                r.Text = json;
                if (json != null) r.Json = Json.Parse(json) as Dictionary<string, object>;
                r.RequestId = "req-" + status;
                return r;
            }

            public GraphResponse Send(string method, string pathOrUrl, string jsonBody, IDictionary<string, string> headers, CancellationToken cancel)
            {
                string path = pathOrUrl;
                string call = method + " " + path;
                Calls.Add(call);
                Bodies.Add(jsonBody);
                if (ThrowOn != null && call.Contains(ThrowOn)) throw ThrowOnCall;
                string app = AppsPath + "/" + Id;
                string files = app + "/microsoft.graph.win32LobApp/contentVersions/" + ContentVersion + "/files";
                string file = files + "/f1";

                if (method == "POST" && path == AppsPath)
                {
                    if (CreateAnswer != null)
                    {
                        string[] p = CreateAnswer.Split('|');
                        return R(int.Parse(p[0]), "{\"error\":{\"code\":\"x\",\"message\":\"" + p[1] + "\"}}");
                    }
                    return R(201, "{\"id\":\"" + Id + "\"}");
                }
                if (method == "GET" && path.StartsWith(AppsPath + "/") && path.IndexOf('/', AppsPath.Length + 1) < 0)
                {
                    if (AppMissing || !path.StartsWith(AppsPath + "/" + Id) && !path.StartsWith(AppsPath + "/" + OldApp)) return R(404, "{\"error\":{\"message\":\"not found\"}}");
                    if (path.Contains("$select=publishingState")) return R(200, "{\"publishingState\":\"" + PublishingState + "\"}");
                    return R(200, "{\"@odata.type\":\"" + AppType + "\",\"id\":\"" + Id + "\"}");
                }
                if (method == "POST" && path == app + "/microsoft.graph.win32LobApp/contentVersions") return R(201, "{\"id\":\"" + ContentVersion + "\"}");
                if (method == "POST" && path == files) return R(201, "{\"id\":\"f1\"}");
                if (method == "GET" && path == file)
                {
                    if (phase == "commit")
                    {
                        if (CommitForever || commitPolls++ < CommitPendingPolls) return R(200, "{\"uploadState\":\"commitFilePending\"}");
                        return R(200, "{\"uploadState\":\"" + CommitState + "\"}");
                    }
                    if (phase == "renew")
                    {
                        if (renewPolls++ < RenewPendingPolls) return R(200, "{\"uploadState\":\"azureStorageUriRenewalPending\"}");
                        return R(200, "{\"uploadState\":\"azureStorageUriRenewalSuccess\",\"azureStorageUri\":\"" + SecondUri + "\"}");
                    }
                    if (UriForever == 1 || uriPolls++ < UriPendingPolls) return R(200, "{\"uploadState\":\"azureStorageUriRequestPending\"}");
                    if (UriState != "azureStorageUriRequestSuccess") return R(200, "{\"uploadState\":\"" + UriState + "\"}");
                    return R(200, "{\"uploadState\":\"azureStorageUriRequestSuccess\",\"azureStorageUri\":\"" + Sas1 + "\"}");
                }
                if (method == "POST" && path == file + "/renewUpload") { phase = "renew"; renewPolls = 0; return R(204, null); }
                if (method == "POST" && path == file + "/commit") { phase = "commit"; commitPolls = 0; return R(204, null); }
                if (method == "PATCH" && path == app) return R(204, null);
                if (method == "POST" && path == app + "/updateRelationships") return R(204, null);
                if (method == "GET" && path == app + "/assignments") return R(200, AssignmentsJson);
                if (method == "POST" && path == app + "/assign") return R(204, null);
                if (method == "DELETE" && path == app) return R(204, null);
                return R(500, "{\"error\":{\"message\":\"The fake does not know " + call + "\"}}");
            }
        }

        sealed class FakeBlob : IBlobTransport
        {
            public readonly List<string> Calls = new List<string>();
            public readonly List<string> Uris = new List<string>();
            public readonly List<int> Sizes = new List<int>();
            public readonly List<string> Ids = new List<string>();
            public readonly List<int> BlockStatuses = new List<int>();      // scripted statuses, used first
            public readonly MemoryStream Received = new MemoryStream();
            public IList<string> BlockList;
            public Clock Clock;
            public TimeSpan PerBlock = TimeSpan.Zero;
            public CancellationTokenSource CancelAfterFirst;
            public int ListStatus = 201;
            public int Attempts;

            public int PutBlock(string sasUri, string blockId, byte[] buffer, int count, CancellationToken cancel)
            {
                Attempts++;
                if (BlockStatuses.Count > 0)
                {
                    int s = BlockStatuses[0];
                    BlockStatuses.RemoveAt(0);
                    Calls.Add("block " + blockId + " -> " + s);
                    if (s != 201) return s;
                }
                Calls.Add("block " + blockId + " -> 201");
                Uris.Add(sasUri);
                Sizes.Add(count);
                Ids.Add(blockId);
                Received.Write(buffer, 0, count);
                if (Clock != null) Clock.Now = Clock.Now.Add(PerBlock);
                if (CancelAfterFirst != null) CancelAfterFirst.Cancel();
                return 201;
            }

            public int PutBlockList(string sasUri, IList<string> blockIds, CancellationToken cancel)
            {
                Calls.Add("blocklist");
                Uris.Add(sasUri);
                BlockList = new List<string>(blockIds);
                return ListStatus;
            }
        }

        // ---------- set-up ----------

        static byte[] Content(int length)
        {
            byte[] b = new byte[length];
            new Random(99).NextBytes(b);
            return b;
        }

        sealed class Rig
        {
            public Clock Clock = new Clock();
            public FakeGraph Graph = new FakeGraph();
            public FakeBlob Blob = new FakeBlob();
            public TestJob Job = new TestJob();
            public IntunePublisher Publisher;
            public byte[] Data;
            public List<string> Steps = new List<string>();

            public Rig(int length)
            {
                Graph.Clock = Clock;
                Blob.Clock = Clock;
                Data = Content(length);
                Publisher = new IntunePublisher(Graph, Blob, Clock.Read, Clock.Sleep);
                Publisher.ContentOpener = delegate (IntuneWinInfo i) { return new MemoryStream(Data); };
                Publisher.StepChanged = delegate (PublishStep s, PublishStepState st) { Steps.Add(s + ":" + st); };
            }

            public IntuneWinInfo Info()
            {
                IntuneWinInfo i = IntuneAppJsonTests.MsiInfo();
                i.EncryptedSize = Data.Length;
                return i;
            }

            public PublishRequest Request(string mode)
            {
                PublishRequest r = new PublishRequest();
                r.Package = IntuneAppJsonTests.MsiPackage();
                r.Info = Info();
                r.Mode = mode;
                if (mode != HandoffActions.PublishNew) r.TargetAppId = OldApp;
                return r;
            }
        }

        static int Index(List<string> l, string call)
        {
            for (int i = 0; i < l.Count; i++) if (l[i] == call) return i;
            return -1;
        }

        public static void Run()
        {
            RunnerTests();
            NewApp_();
            Renewal();
            BlockRetries();
            Failures();
            Cancel();
            UpdateMode();
            SupersedeMode();
            AssignMode();
            GraphErrorsAndNetwork();
            RealPackage();
            Validation();
        }

        // ---------- tests ----------

        static void NewApp_()
        {
            Rig rig = new Rig(2 * Mib6 + 1000);
            List<PublishResult> events = new List<PublishResult>();
            List<string> counters = new List<string>();
            Action<PublishResult> sub = delegate (PublishResult r) { events.Add(r); };
            Action<string> oldCounter = Usage.Counter;
            AppEvents.Published += sub;
            Usage.Counter = delegate (string n) { counters.Add(n); };
            PublishResult res;
            try { res = rig.Publisher.Publish(rig.Request(HandoffActions.PublishNew), rig.Job); }
            finally { AppEvents.Published -= sub; Usage.Counter = oldCounter; }

            string app = AppsPath + "/" + NewApp;
            string files = app + "/microsoft.graph.win32LobApp/contentVersions/1/files";
            string[] expected =
            {
                "POST " + AppsPath,
                "POST " + app + "/microsoft.graph.win32LobApp/contentVersions",
                "POST " + files,
                "GET " + files + "/f1", "GET " + files + "/f1", "GET " + files + "/f1",
                "POST " + files + "/f1/commit",
                "GET " + files + "/f1", "GET " + files + "/f1", "GET " + files + "/f1",
                "PATCH " + app
            };
            T.Equal(string.Join("\n", expected), string.Join("\n", rig.Graph.Calls.ToArray()), "new app: the calls to Graph, in order");
            T.Equal("block MDAwMA== -> 201,block MDAwMQ== -> 201,block MDAwMg== -> 201,blocklist", string.Join(",", rig.Blob.Calls.ToArray()), "blocks, then the block list");
            T.Check(rig.Blob.Sizes[0] == Mib6 && rig.Blob.Sizes[1] == Mib6 && rig.Blob.Sizes[2] == 1000, "6 MiB blocks and a short last block");
            T.Check(rig.Blob.Received.Length == rig.Data.Length && IsSame(rig.Blob.Received.ToArray(), rig.Data), "the blocks together are the content");
            T.Equal("MDAwMA==,MDAwMQ==,MDAwMg==", string.Join(",", rig.Blob.BlockList), "the block list has the ids in order");
            T.Check(rig.Blob.Uris.TrueForAll(delegate (string u) { return u == Sas1; }), "every call to the storage uses the address Intune gave");
            T.Check(rig.Graph.Calls.TrueForAll(delegate (string c) { return c.IndexOf("blob.core.windows.net", StringComparison.Ordinal) < 0; }), "the storage host is never called through Graph (no token goes there)");

            // Bodies
            T.Equal(IntuneAppJsonTests.CanonText(IntuneAppJson.ForCreate(rig.Request(HandoffActions.PublishNew).Package, rig.Info())), IntuneAppJsonTests.CanonText(rig.Graph.Bodies[0]), "the create body is the app");
            T.Equal("{}", rig.Graph.Bodies[1], "the content version body is empty");
            T.Equal(IntuneAppJsonTests.CanonText(IntuneAppJson.ContentFile(rig.Info())), IntuneAppJsonTests.CanonText(rig.Graph.Bodies[2]), "the file body has both sizes");
            string commit = rig.Graph.Bodies[6];
            T.Equal(IntuneAppJsonTests.CanonText(IntuneAppJson.Commit(rig.Info())), IntuneAppJsonTests.CanonText(commit), "the commit body is what Detection.xml says");
            T.Equal("{\"@odata.type\":\"#microsoft.graph.win32LobApp\",\"committedContentVersion\":\"1\"}", rig.Graph.Bodies[10], "the app points at content version 1");

            // Waiting
            T.Equal("2000,2000,5000,5000", string.Join(",", rig.Clock.Sleeps.ConvertAll<string>(delegate (int i) { return i.ToString(); }).ToArray()), "two polls of 2 s for the address and two of 5 s for the commit");

            // Result and events
            T.Check(res.AppId == NewApp && res.ContentVersion == "1" && res.TenantId == Tenant && res.Mode == HandoffActions.PublishNew && res.SupersededAppId == null, "result");
            T.Check(res.Package.IntuneAppId == NewApp && res.Package.TenantId == Tenant && res.Package.Name == "Example Notes", "the package in the result carries the app id and tenant");
            T.Equal(rig.Clock.Now, res.Utc, "the result has the time of the fake clock");
            T.Check(events.Count == 1 && events[0].AppId == NewApp, "AppEvents.Published was raised once");
            T.Equal("publish_new", string.Join(",", counters.ToArray()), "usage counter");
            T.Equal(NewApp, rig.Publisher.CreatedAppId, "the created app id is kept");
            T.Equal("CreateApp:Running,CreateApp:Done,CreateContentVersion:Running,CreateContentVersion:Done,CreateFile:Running,CreateFile:Done,WaitUploadUri:Running,WaitUploadUri:Done,Upload:Running,Upload:Done,Commit:Running,Commit:Done,WaitCommit:Running,WaitCommit:Done,SetContentVersion:Running,SetContentVersion:Done,Done:Running,Done:Done",
                string.Join(",", rig.Steps.ToArray()), "step states");
            T.Check(rig.Job.Percents.Count > 5 && rig.Job.Percents[rig.Job.Percents.Count - 1] == 100, "progress ends at 100");
            T.Check(IsAscending(rig.Job.Percents), "progress never goes back");
            T.Check(rig.Job.Logs.TrueForAll(delegate (string l) { return l.IndexOf("sig=", StringComparison.Ordinal) < 0; }), "no signature in the log");
            List<PublishStep> steps = IntunePublisher.StepsFor(HandoffActions.PublishNew, false);
            T.Check(steps[0] == PublishStep.CreateApp && steps[steps.Count - 1] == PublishStep.Done && steps.Contains(PublishStep.SetContentVersion) && !steps.Contains(PublishStep.UpdateApp) && !steps.Contains(PublishStep.Assign), "steps of a new app");
            T.Check(IntunePublisher.StepsFor(HandoffActions.PublishUpdate, true).Contains(PublishStep.UpdateApp) && IntunePublisher.StepsFor(HandoffActions.PublishSupersede, true).Contains(PublishStep.Supersede), "steps of update and supersede");
            T.Equal("Read the app", IntunePublisher.StepTitle(PublishStep.CreateApp, HandoffActions.PublishUpdate), "the first step of an update is reading the app");
        }

        static bool IsAscending(List<int> l)
        {
            for (int i = 1; i < l.Count; i++) if (l[i] < l[i - 1]) return false;
            return true;
        }

        static bool IsSame(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        static void Renewal()
        {
            // 4 minutes a block: the third block starts 8 minutes after the address was given, so it gets a new address.
            Rig rig = new Rig(3 * Mib6);
            rig.Blob.PerBlock = TimeSpan.FromMinutes(4);
            rig.Publisher.Publish(rig.Request(HandoffActions.PublishNew), rig.Job);
            T.Equal(Sas1 + "," + Sas1 + "," + Sas2 + "," + Sas2, string.Join(",", rig.Blob.Uris.ToArray()), "the third block and the list use the renewed address");
            string renew = "POST " + AppsPath + "/" + NewApp + "/microsoft.graph.win32LobApp/contentVersions/1/files/f1/renewUpload";
            int at = Index(rig.Graph.Calls, renew);
            T.Check(at > 0, "renewUpload was called");
            T.Equal("{}", rig.Graph.Bodies[at], "renewUpload body");
            T.Check(Index(rig.Graph.Calls, renew) == rig.Graph.Calls.LastIndexOf(renew), "renewed once");
            T.Check(rig.Graph.Calls[at + 1].StartsWith("GET ") && rig.Graph.Calls[at + 2].StartsWith("GET "), "after the renewal Graph is asked until the new address is there");

            // 3 minutes a block: 9 minutes in all, so the list needs a new address too, after the third block.
            Rig rig2 = new Rig(2 * Mib6);
            rig2.Blob.PerBlock = TimeSpan.FromMinutes(3.6);
            rig2.Publisher.Publish(rig2.Request(HandoffActions.PublishNew), rig2.Job);
            T.Equal(Sas1 + "," + Sas1 + "," + Sas2, string.Join(",", rig2.Blob.Uris.ToArray()), "the block list is sent to a renewed address when the old one is 7 minutes old");

            // Fast blocks: no renewal.
            Rig rig3 = new Rig(3 * Mib6);
            rig3.Publisher.Publish(rig3.Request(HandoffActions.PublishNew), rig3.Job);
            T.Check(Index(rig3.Graph.Calls, renew) < 0, "no renewal when the address is young");

            // A 403 from the storage renews once and sends the block again.
            Rig rig4 = new Rig(2 * Mib6);
            rig4.Blob.BlockStatuses.Add(403);
            rig4.Publisher.Publish(rig4.Request(HandoffActions.PublishNew), rig4.Job);
            T.Check(Index(rig4.Graph.Calls, renew) > 0, "403 renews the address");
            T.Equal("block MDAwMA== -> 403,block MDAwMA== -> 201,block MDAwMQ== -> 201,blocklist", string.Join(",", rig4.Blob.Calls.ToArray()), "403: the same block is sent again");
            T.Equal(Sas2, rig4.Blob.Uris[0], "with the new address");

            // A second 403 for the same block is an error.
            Rig rig5 = new Rig(2 * Mib6);
            rig5.Blob.BlockStatuses.Add(403);
            rig5.Blob.BlockStatuses.Add(403);
            PublishException ex = Expect(rig5, HandoffActions.PublishNew, "two 403 for one block");
            T.Check(ex != null && ex.Step == PublishStep.Upload && ex.Message.Contains("403") && ex.CanDelete, "a second 403 stops the upload and offers the delete");

            // Renewal that fails.
            Rig rig6 = new Rig(3 * Mib6);
            rig6.Blob.PerBlock = TimeSpan.FromMinutes(8);
            rig6.Graph.SecondUri = "https://evil.example.net/c/f1?sig=x";
            PublishException ex6 = Expect(rig6, HandoffActions.PublishNew, "a renewed address on another host");
            T.Check(ex6 != null && ex6.Message.Contains("not an Azure storage address"), "an address that is not Azure storage is refused");
        }

        static PublishException Expect(Rig rig, string mode, string what)
        {
            try
            {
                rig.Publisher.Publish(rig.Request(mode), rig.Job);
                T.Check(false, what + ": must stop");
                return null;
            }
            catch (PublishException ex) { return ex; }
            catch (Exception ex)
            {
                T.Check(false, what + ": wrong exception " + ex);
                return null;
            }
        }

        static void BlockRetries()
        {
            Rig rig = new Rig(Mib6 + 5);
            rig.Blob.BlockStatuses.Add(500);
            rig.Blob.BlockStatuses.Add(0);
            rig.Publisher.Publish(rig.Request(HandoffActions.PublishNew), rig.Job);
            T.Equal("2000,4000", string.Join(",", rig.Clock.Sleeps.GetRange(2, 2).ConvertAll<string>(delegate (int i) { return i.ToString(); }).ToArray()), "a failed block is tried again after 2 s and then 4 s (after the two 2 s waits for the address)");
            T.Check(rig.Blob.Ids.Count == 2 && rig.Blob.Ids[0] == "MDAwMA==" && rig.Blob.Ids[1] == "MDAwMQ==", "each block is stored once");
            T.Check(rig.Job.Logs.Exists(delegate (string l) { return l.Contains("Trying again"); }), "the retry is in the log");

            // Three more tries: 2, 4 and 8 s, then the error.
            Rig rig2 = new Rig(100);
            for (int i = 0; i < 5; i++) rig2.Blob.BlockStatuses.Add(503);
            PublishException ex = Expect(rig2, HandoffActions.PublishNew, "four failures of a block");
            T.Check(ex != null && ex.Step == PublishStep.Upload && ex.Message.Contains("block 1") && ex.Message.Contains("503") && ex.CanDelete && ex.AppId == NewApp, "after four tries the upload stops, naming the block and the status");
            T.Equal(4, rig2.Blob.Attempts, "one try and three more");
            List<int> tail = rig2.Clock.Sleeps.GetRange(2, rig2.Clock.Sleeps.Count - 2);
            T.Equal("2000,4000,8000", string.Join(",", tail.ConvertAll<string>(delegate (int i) { return i.ToString(); }).ToArray()), "waits of 2, 4 and 8 s");

            // A refusal that will not change is not tried again.
            Rig rig3 = new Rig(100);
            rig3.Blob.BlockStatuses.Add(400);
            PublishException ex3 = Expect(rig3, HandoffActions.PublishNew, "a 400 from the storage");
            T.Check(ex3 != null && rig3.Blob.Attempts == 1 && ex3.Message.Contains("400"), "400 is not tried again");

            // No answer from the storage host: the message says so and mentions the proxy.
            Rig rig4 = new Rig(100);
            for (int i = 0; i < 4; i++) rig4.Blob.BlockStatuses.Add(0);
            PublishException ex4 = Expect(rig4, HandoffActions.PublishNew, "no answer");
            T.Check(ex4 != null && ex4.Message.Contains("storage host") && ex4.Message.Contains("proxy"), "no answer: the proxy hint");

            // The block list is refused.
            Rig rig5 = new Rig(100);
            rig5.Blob.ListStatus = 400;
            PublishException ex5 = Expect(rig5, HandoffActions.PublishNew, "block list refused");
            T.Check(ex5 != null && ex5.Message.Contains("list of blocks"), "the block list error");

            // The size in Detection.xml does not match the content.
            Rig rig6 = new Rig(1000);
            PublishRequest r6 = rig6.Request(HandoffActions.PublishNew);
            r6.Info.EncryptedSize = 5000;
            try { rig6.Publisher.Publish(r6, rig6.Job); T.Check(false, "a wrong size must stop"); }
            catch (PublishException e6) { T.Check(e6.Message.Contains("size"), "a wrong size is said"); }
        }

        static void Failures()
        {
            // The address request fails.
            Rig rig = new Rig(100);
            rig.Graph.UriState = "azureStorageUriRequestFailed";
            PublishException ex = Expect(rig, HandoffActions.PublishNew, "address failed");
            T.Check(ex != null && ex.Step == PublishStep.WaitUploadUri && ex.Message.Contains("azureStorageUriRequestFailed") && ex.CanDelete && ex.AppId == NewApp, "a failed address request stops and offers the delete");
            T.Check(rig.Steps.Contains("WaitUploadUri:Failed"), "the step is marked failed");
            T.Equal(0, rig.Blob.Calls.Count, "nothing was uploaded");

            Rig rig1 = new Rig(100);
            rig1.Graph.UriState = "azureStorageUriRequestTimedOut";
            ex = Expect(rig1, HandoffActions.PublishNew, "address timed out");
            T.Check(ex != null && ex.Message.Contains("TimedOut"), "a timed out address request");

            // The address never comes: 5 minutes of 2 s polls.
            Rig rig2 = new Rig(100);
            rig2.Graph.UriForever = 1;
            ex = Expect(rig2, HandoffActions.PublishNew, "address never comes");
            T.Check(ex != null && ex.Step == PublishStep.WaitUploadUri && ex.Message.Contains("5 minutes"), "the wait for the address ends after 5 minutes: " + (ex == null ? "" : ex.Message));
            T.Check(rig2.Clock.Sleeps.Count >= 140 && rig2.Clock.Sleeps.Count <= 155 && rig2.Clock.Sleeps[0] == 2000, "polls every 2 s: " + rig2.Clock.Sleeps.Count);

            // The commit fails.
            Rig rig3 = new Rig(100);
            rig3.Graph.CommitState = "commitFileFailed";
            ex = Expect(rig3, HandoffActions.PublishNew, "commit failed");
            T.Check(ex != null && ex.Step == PublishStep.WaitCommit && ex.Message.Contains("Make the .intunewin again") && ex.CanDelete, "commitFileFailed tells the person to make the .intunewin again");
            T.Check(Index(rig3.Graph.Calls, "PATCH " + AppsPath + "/" + NewApp) < 0, "the app is not pointed at a file that failed");

            // The commit never finishes: 15 minutes of 5 s polls.
            Rig rig4 = new Rig(100);
            rig4.Graph.CommitForever = true;
            ex = Expect(rig4, HandoffActions.PublishNew, "commit never finishes");
            T.Check(ex != null && ex.Step == PublishStep.WaitCommit && ex.Message.Contains("15 minutes"), "the wait for the commit ends after 15 minutes: " + (ex == null ? "" : ex.Message));
            int fives = rig4.Clock.Sleeps.FindAll(delegate (int i) { return i == 5000; }).Count;
            T.Check(fives >= 175 && fives <= 185, "polls every 5 s: " + fives);

            Rig rig5 = new Rig(100);
            rig5.Graph.CommitState = "commitFileTimedOut";
            ex = Expect(rig5, HandoffActions.PublishNew, "commit timed out");
            T.Check(ex != null && ex.Message.Contains("commitFileTimedOut"), "commitFileTimedOut");

            // Deleting the app that was made.
            rig3.Publisher.DeleteApp(NewApp);
            T.Equal("DELETE " + AppsPath + "/" + NewApp, rig3.Graph.Calls[rig3.Graph.Calls.Count - 1], "the half-made app can be deleted");
            bool threw = false;
            try { rig3.Publisher.DeleteApp("not-a-guid"); } catch (ArgumentException) { threw = true; }
            T.Check(threw, "only a GUID is deleted");
        }

        static void Cancel()
        {
            Rig rig = new Rig(3 * Mib6);
            rig.Blob.CancelAfterFirst = rig.Job.Source;
            PublishException ex = Expect(rig, HandoffActions.PublishNew, "cancel");
            T.Check(ex != null && ex.Cancelled && ex.CanDelete && ex.AppId == NewApp && ex.Step == PublishStep.Upload, "cancel stops and offers the delete");
            T.Equal(1, rig.Blob.Ids.Count, "cancel stops after the current block");
            T.Check(rig.Blob.BlockList == null && Index(rig.Graph.Calls, "PATCH " + AppsPath + "/" + NewApp) < 0, "nothing was committed");

            // Cancel before anything was made.
            Rig rig2 = new Rig(100);
            rig2.Job.Source.Cancel();
            PublishException ex2 = Expect(rig2, HandoffActions.PublishNew, "cancel at the start");
            T.Check(ex2 != null && ex2.Cancelled && !ex2.CanDelete && ex2.AppId == null && rig2.Graph.Calls.Count == 0, "cancel before the first call: nothing to delete");

            // Cancel during the wait for the address.
            Rig rig3 = new Rig(100);
            rig3.Graph.UriForever = 1;
            rig3.Publisher = new IntunePublisher(rig3.Graph, rig3.Blob, rig3.Clock.Read, delegate (int ms) { rig3.Clock.Sleep(ms); rig3.Job.Source.Cancel(); });
            rig3.Publisher.ContentOpener = delegate (IntuneWinInfo i) { return new MemoryStream(rig3.Data); };
            PublishException ex3 = Expect(rig3, HandoffActions.PublishNew, "cancel while waiting");
            T.Check(ex3 != null && ex3.Cancelled && ex3.CanDelete, "cancel during a wait");

            // Cancel in update mode: the app was not made here, so no delete is offered.
            Rig rig4 = new Rig(3 * Mib6);
            rig4.Graph.Id = OldApp;
            rig4.Blob.CancelAfterFirst = rig4.Job.Source;
            PublishException ex4 = Expect(rig4, HandoffActions.PublishUpdate, "cancel an update");
            T.Check(ex4 != null && ex4.Cancelled && !ex4.CanDelete && ex4.AppId == OldApp, "an update that is cancelled does not offer to delete the app");
        }

        static void UpdateMode()
        {
            Rig rig = new Rig(Mib6 + 10);
            rig.Graph.Id = OldApp;
            rig.Graph.ContentVersion = "2";
            PublishRequest r = rig.Request(HandoffActions.PublishUpdate);
            r.Package.Name = "Example Notes";
            r.Package.Version = "4.3.0";
            PublishResult res = rig.Publisher.Publish(r, rig.Job);
            string app = AppsPath + "/" + OldApp;
            T.Equal("GET " + app, rig.Graph.Calls[0], "update: the app is read first");
            T.Check(!rig.Graph.Calls.Contains("POST " + AppsPath), "update: no new app is made");
            T.Equal("POST " + app + "/microsoft.graph.win32LobApp/contentVersions", rig.Graph.Calls[1], "update: then a new content version on that app");
            T.Equal("PATCH " + app, rig.Graph.Calls[rig.Graph.Calls.Count - 1], "update: one PATCH at the end");
            string patch = rig.Graph.Bodies[rig.Graph.Bodies.Count - 1];
            T.Equal(IntuneAppJsonTests.CanonText(IntuneAppJson.ForUpdate(r.Package, rig.Info(), "2")), IntuneAppJsonTests.CanonText(patch), "update: the PATCH body is ForUpdate with committedContentVersion 2");
            T.Check(patch.Contains("\"committedContentVersion\":\"2\"") && patch.Contains("\"displayVersion\":\"4.3.0\"") && !patch.Contains("largeIcon"), "update: committedContentVersion, the new version and no logo");
            T.Check(res.AppId == OldApp && res.Mode == HandoffActions.PublishUpdate && res.ContentVersion == "2", "update: result");
            T.Check(rig.Steps.Contains("UpdateApp:Done") && !rig.Steps.Contains("SetContentVersion:Running"), "update: the UpdateApp step, not SetContentVersion");

            // The app is gone.
            Rig rig2 = new Rig(100);
            rig2.Graph.Id = OldApp;
            rig2.Graph.AppMissing = true;
            PublishException ex = Expect(rig2, HandoffActions.PublishUpdate, "the app is gone");
            T.Equal("The app is no longer in Intune. Choose another app or publish a new one.", ex == null ? null : ex.Message, "update: 404 on the app");
            T.Check(ex != null && !ex.CanDelete, "update: nothing to delete");

            // Not a Win32 app.
            Rig rig3 = new Rig(100);
            rig3.Graph.Id = OldApp;
            rig3.Graph.AppType = "#microsoft.graph.webApp";
            PublishException ex3 = Expect(rig3, HandoffActions.PublishUpdate, "not a Win32 app");
            T.Check(ex3 != null && ex3.Message.Contains("not a Win32 app") && rig3.Graph.Calls.Count == 1, "update: an app that is not a Win32 app is refused after one call");

            // An error later: the app of the person is never offered for deletion.
            Rig rig4 = new Rig(100);
            rig4.Graph.Id = OldApp;
            rig4.Graph.CommitState = "commitFileFailed";
            PublishException ex4 = Expect(rig4, HandoffActions.PublishUpdate, "update commit failed");
            T.Check(ex4 != null && !ex4.CanDelete && ex4.AppId == OldApp && Index(rig4.Graph.Calls, "PATCH " + AppsPath + "/" + OldApp) < 0, "update: a failed commit leaves the app as it was");

            // A 404 on a later call means the app was deleted meanwhile.
            Rig rig5 = new Rig(100);
            rig5.Graph.Id = OldApp;
            rig5.Graph.ThrowOn = "never";
            rig5.Graph.ContentVersion = "2";
            // simulate: the files address answers 404 by changing the id after the first call
            rig5.Publisher = new IntunePublisher(new Late404Graph(rig5.Graph), rig5.Blob, rig5.Clock.Read, rig5.Clock.Sleep);
            rig5.Publisher.ContentOpener = delegate (IntuneWinInfo i) { return new MemoryStream(rig5.Data); };
            PublishException ex5 = Expect(rig5, HandoffActions.PublishUpdate, "the app is deleted meanwhile");
            T.Check(ex5 != null && ex5.Message.Contains("no longer in Intune"), "update: a 404 on a later call says the app is gone");
        }

        // Answers 404 from the second call on.
        sealed class Late404Graph : IGraphClient
        {
            readonly FakeGraph inner;
            int n;
            public Late404Graph(FakeGraph inner) { this.inner = inner; }
            public string TenantId { get { return inner.TenantId; } }
            public string Upn { get { return inner.Upn; } }
            public GraphResponse Send(string method, string pathOrUrl, string jsonBody, IDictionary<string, string> headers, CancellationToken cancel)
            {
                if (n++ >= 1)
                {
                    GraphResponse r = new GraphResponse();
                    r.Status = 404;
                    r.Text = "{\"error\":{\"message\":\"gone\"}}";
                    r.Json = Json.Parse(r.Text) as Dictionary<string, object>;
                    return r;
                }
                return inner.Send(method, pathOrUrl, jsonBody, headers, cancel);
            }
        }

        static void SupersedeMode()
        {
            Rig rig = new Rig(100);
            rig.Graph.Id = NewApp;
            // the old app is known to the fake by its own id
            PublishRequest r = rig.Request(HandoffActions.PublishSupersede);
            r.SupersedenceType = "replace";
            List<string> counters = new List<string>();
            Action<string> old = Usage.Counter;
            Usage.Counter = delegate (string n) { counters.Add(n); };
            PublishResult res;
            try { res = rig.Publisher.Publish(r, rig.Job); }
            finally { Usage.Counter = old; }
            string app = AppsPath + "/" + NewApp;
            T.Equal("GET " + AppsPath + "/" + OldApp + "?$select=id", rig.Graph.Calls[0], "supersede: the old app is looked up before anything is made");
            T.Equal("POST " + AppsPath, rig.Graph.Calls[1], "supersede: the new app is made");
            int patch = Index(rig.Graph.Calls, "PATCH " + app);
            int rel = Index(rig.Graph.Calls, "POST " + app + "/updateRelationships");
            T.Check(patch > 0 && rel == patch + 1 && rel == rig.Graph.Calls.Count - 1, "supersede: updateRelationships comes after the new app points at its content");
            T.Equal(IntuneAppJsonTests.CanonText(IntuneAppJson.Supersede(OldApp, "replace")), IntuneAppJsonTests.CanonText(rig.Graph.Bodies[rel]), "supersede: the body");
            T.Check(rig.Graph.Bodies[rel].Contains("\"supersedenceType\":\"replace\"") && rig.Graph.Bodies[rel].Contains(OldApp), "supersede: replace and the old app id");
            T.Check(res.AppId == NewApp && res.SupersededAppId == OldApp && res.Mode == HandoffActions.PublishSupersede, "supersede: result");
            T.Equal("publish_supersede", string.Join(",", counters.ToArray()), "supersede: usage counter");

            // The old app is not there: nothing is made.
            Rig rig2 = new Rig(100);
            rig2.Graph.Id = NewApp;
            PublishRequest r2 = rig2.Request(HandoffActions.PublishSupersede);
            r2.TargetAppId = "7e6d5c4b-3a29-4817-96a5-b4c3d2e1f009";
            try { rig2.Publisher.Publish(r2, rig2.Job); T.Check(false, "an old app that is not there must stop"); }
            catch (PublishException ex) { T.Check(ex.Message.Contains("no longer in Intune") && rig2.Graph.Calls.Count == 1 && !ex.CanDelete, "supersede: an old app that is gone stops before the new one is made"); }
        }

        static void AssignMode()
        {
            // New app: assign right after, without reading old assignments.
            Rig rig = new Rig(100);
            PublishRequest r = rig.Request(HandoffActions.PublishNew);
            AppAssignment a = new AppAssignment();
            a.GroupId = "11111111-1111-4111-8111-111111111111";
            r.Package.Assignments.Add(a);
            r.Assign = true;
            List<string> counters = new List<string>();
            Action<string> old = Usage.Counter;
            Usage.Counter = delegate (string n) { counters.Add(n); };
            try { rig.Publisher.Publish(r, rig.Job); }
            finally { Usage.Counter = old; }
            string app = AppsPath + "/" + NewApp;
            T.Equal("POST " + app + "/assign", rig.Graph.Calls[rig.Graph.Calls.Count - 1], "assign: the last call of a new app");
            T.Check(!rig.Graph.Calls.Exists(delegate (string c) { return c.EndsWith("/assignments"); }), "assign: a new app has no old assignments to read");
            T.Check(rig.Graph.Calls.Contains("GET " + app + "?$select=publishingState"), "assign: waits for the app to be published");
            T.Equal(IntuneAppJsonTests.CanonText(IntuneAppJson.Assign(r.Package.Assignments, null)), IntuneAppJsonTests.CanonText(rig.Graph.Bodies[rig.Graph.Bodies.Count - 1]), "assign: the body");
            T.Equal("publish_new,publish_assign", string.Join(",", counters.ToArray()), "assign: usage counters");
            T.Check(rig.Steps.Contains("Assign:Done"), "assign: step done");

            // Not asked for: no assign call.
            Rig rig1 = new Rig(100);
            PublishRequest r1 = rig1.Request(HandoffActions.PublishNew);
            r1.Package.Assignments.Add(a.Clone());
            r1.Assign = false;
            rig1.Publisher.Publish(r1, rig1.Job);
            T.Check(!rig1.Graph.Calls.Exists(delegate (string c) { return c.EndsWith("/assign"); }), "assign: not asked for, not called");

            // Update: the old assignments are read and sent with the new ones.
            Rig rig2 = new Rig(100);
            rig2.Graph.Id = OldApp;
            rig2.Graph.AssignmentsJson = IntuneAppJsonTests.Fixture("assignments-existing.json");
            PublishRequest r2 = rig2.Request(HandoffActions.PublishUpdate);
            AppAssignment n1 = new AppAssignment();
            n1.Intent = AssignmentIntent.Uninstall;
            n1.GroupId = "11111111-1111-4111-8111-111111111111";
            n1.Notifications = "showReboot";
            AppAssignment n2 = new AppAssignment();
            n2.Target = AssignmentTarget.AllDevices;
            AppAssignment n3 = new AppAssignment();
            n3.GroupId = "33333333-3333-4333-8333-333333333333";
            n3.Exclude = true;
            r2.Package.Assignments.Add(n1);
            r2.Package.Assignments.Add(n2);
            r2.Package.Assignments.Add(n3);
            r2.Assign = true;
            rig2.Publisher.Publish(r2, rig2.Job);
            string oapp = AppsPath + "/" + OldApp;
            int get = Index(rig2.Graph.Calls, "GET " + oapp + "/assignments");
            int post = Index(rig2.Graph.Calls, "POST " + oapp + "/assign");
            T.Check(get > 0 && post == get + 1, "assign on update: the old assignments are read, then everything is sent");
            T.Equal(IntuneAppJsonTests.CanonText(IntuneAppJsonTests.Fixture("assign-merged.json")), IntuneAppJsonTests.CanonText(rig2.Graph.Bodies[post]), "assign on update: the body is the merge of old and new");

            // An app that stays "processing" for long: the assignment is still tried.
            Rig rig3 = new Rig(100);
            rig3.Graph.PublishingState = "processing";
            PublishRequest r3 = rig3.Request(HandoffActions.PublishNew);
            r3.Package.Assignments.Add(a.Clone());
            r3.Assign = true;
            rig3.Publisher.Publish(r3, rig3.Job);
            T.Equal("POST " + app + "/assign", rig3.Graph.Calls[rig3.Graph.Calls.Count - 1], "assign: tried after two minutes of waiting");
        }

        static void GraphErrorsAndNetwork()
        {
            // Intune refuses the new app: the message of Intune, the step, and a log line without secrets.
            Rig rig = new Rig(100);
            rig.Graph.CreateAnswer = "400|The installCommandLine is not valid.";
            PublishRequest r = rig.Request(HandoffActions.PublishNew);
            AppRule script = new AppRule();
            script.Kind = RuleKind.Script;
            script.ScriptText = "Write-Output 'SECRETSCRIPT'";
            r.Package.Detection.Add(script);
            PublishException ex = null;
            try { rig.Publisher.Publish(r, rig.Job); } catch (PublishException e) { ex = e; }
            T.Check(ex != null && ex.Step == PublishStep.CreateApp && ex.Message.Contains("The installCommandLine is not valid.") && ex.Message.Contains("create the app"), "400: the message of Intune and what was tried");
            T.Check(!ex.CanDelete && ex.AppId == null, "400 on create: there is no app to delete");
            T.Check(rig.Job.Logs.Exists(delegate (string l) { return l.StartsWith("Request body: ") && l.Contains("<removed>") && !l.Contains(Convert.ToBase64String(Encoding.UTF8.GetBytes("Write-Output 'SECRETSCRIPT'"))); }), "400: the body is logged without the script");

            // 403 names the permission.
            Rig rig2 = new Rig(100);
            rig2.Graph.CreateAnswer = "403|Forbidden";
            PublishException ex2 = Expect(rig2, HandoffActions.PublishNew, "403");
            T.Check(ex2 != null && ex2.Message.Contains("DeviceManagementApps.ReadWrite.All") && ex2.Message.Contains("Intune role"), "403: the permission and the role");

            // 401 after the client retried.
            Rig rig3 = new Rig(100);
            rig3.Graph.CreateAnswer = "401|expired";
            PublishException ex3 = Expect(rig3, HandoffActions.PublishNew, "401");
            T.Check(ex3 != null && ex3.Message.Contains("Sign in again"), "401: sign in again");

            // 429 left over from the client.
            Rig rig4 = new Rig(100);
            rig4.Graph.CreateAnswer = "429|slow down";
            PublishException ex4 = Expect(rig4, HandoffActions.PublishNew, "429");
            T.Check(ex4 != null && ex4.Message.Contains("busy"), "429");

            // The network fails after the app was made.
            Rig rig5 = new Rig(100);
            rig5.Graph.ThrowOn = "/files";
            rig5.Graph.ThrowOnCall = new GraphException("Could not reach graph.microsoft.com. Check the network.");
            PublishException ex5 = Expect(rig5, HandoffActions.PublishNew, "network down");
            T.Check(ex5 != null && ex5.Message.Contains("graph.microsoft.com") && ex5.CanDelete && ex5.AppId == NewApp, "network: the message, and the app made so far can be deleted");

            // Any other exception becomes a plain sentence.
            Rig rig6 = new Rig(100);
            rig6.Publisher.ContentOpener = delegate (IntuneWinInfo i) { throw new IOException("The file is in use."); };
            PublishException ex6 = Expect(rig6, HandoffActions.PublishNew, "package cannot be read");
            T.Check(ex6 != null && ex6.Message.Contains("The file is in use.") && ex6.Message.Contains("Upload the file") && ex6.CanDelete, "an IO error on the package");
        }

        static void RealPackage()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pv-flow-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string src = Path.Combine(dir, "src");
                Directory.CreateDirectory(src);
                byte[] setup = new byte[400000];
                new Random(5).NextBytes(setup);
                File.WriteAllBytes(Path.Combine(src, "DemoViewerSetup.exe"), setup);
                string pkg = IntuneWin.Create(src, "DemoViewerSetup.exe", Path.Combine(dir, "out"), delegate (string s) { });
                IntuneWinInfo info = IntuneWinFile.Read(pkg);
                Rig rig = new Rig(10);
                rig.Publisher = new IntunePublisher(rig.Graph, rig.Blob, rig.Clock.Read, rig.Clock.Sleep);
                PublishRequest r = new PublishRequest();
                r.Package = IntuneAppJsonTests.ExePackage();
                r.Info = info;
                rig.Publisher.Publish(r, rig.Job);
                long length;
                byte[] expected;
                using (Stream s = IntuneWinFile.OpenContent(pkg, out length))
                using (MemoryStream ms = new MemoryStream())
                {
                    s.CopyTo(ms);
                    expected = ms.ToArray();
                }
                T.Check(rig.Blob.Received.Length == info.EncryptedSize && IsSame(rig.Blob.Received.ToArray(), expected), "a real .intunewin: the encrypted content goes up unchanged");
                T.Equal(1, rig.Blob.Ids.Count, "a small package is one block");
                string create = rig.Graph.Bodies[0];
                T.Check(create.Contains("\"fileName\":\"DemoViewerSetup.intunewin\"") && create.Contains("\"setupFilePath\":\"DemoViewerSetup.exe\""), "a real .intunewin: file name and setup file in the app");
                Dictionary<string, object> file = Json.Parse(rig.Graph.Bodies[2]) as Dictionary<string, object>;
                T.Check(Json.Long(file["size"]) == info.UnencryptedContentSize && Json.Long(file["sizeEncrypted"]) == info.EncryptedSize, "a real .intunewin: both sizes go to the file entry");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }

        static void Validation()
        {
            Rig rig = new Rig(100);
            PublishRequest r = rig.Request(HandoffActions.PublishUpdate);
            r.TargetAppId = null;
            bool threw = false;
            try { rig.Publisher.Publish(r, rig.Job); } catch (ArgumentException) { threw = true; }
            T.Check(threw, "update without a target app is refused");
            r = rig.Request(HandoffActions.PublishNew);
            r.Package.Name = "";
            threw = false;
            try { rig.Publisher.Publish(r, rig.Job); } catch (ArgumentException ex) { threw = ex.Message.Contains("name"); }
            T.Check(threw && rig.Graph.Calls.Count == 0, "a package with a missing name is refused before any call");
            r = rig.Request("something");
            threw = false;
            try { rig.Publisher.Publish(r, rig.Job); } catch (ArgumentException) { threw = true; }
            T.Check(threw, "an unknown mode is refused");
            threw = false;
            try { rig.Publisher.Publish(null, rig.Job); } catch (ArgumentException) { threw = true; }
            T.Check(threw, "no request is refused");
        }

        static void RunnerTests()
        {
            T.Equal(@"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", ProcessRunner.WindowsPowerShell(true, true, @"C:\Windows\System32", @"C:\Windows").Replace('/', '\\'), "64-bit process: System32");
            T.Equal(@"C:\Windows\Sysnative\WindowsPowerShell\v1.0\powershell.exe", ProcessRunner.WindowsPowerShell(true, false, @"C:\Windows\SysWOW64", @"C:\Windows").Replace('/', '\\'), "32-bit process on 64-bit Windows: Sysnative");
            T.Equal(@"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", ProcessRunner.WindowsPowerShell(false, false, @"C:\Windows\System32", @"C:\Windows").Replace('/', '\\'), "32-bit Windows: System32");
            T.Check(ProcessRunner.WindowsPowerShell().ToLowerInvariant().EndsWith("powershell.exe") && ProcessRunner.WindowsPowerShell().IndexOf("v1.0", StringComparison.Ordinal) > 0, "the real path is a full path to powershell.exe");

            if (Path.DirectorySeparatorChar != '/') return;
            RunResult r = ProcessRunner.Run("/bin/sh", "-c \"echo out1; echo err1 1>&2; exit 3\"", 20000);
            T.Check(r.Started && !r.TimedOut && r.ExitCode == 3 && r.Output.Trim() == "out1" && r.Error.Trim() == "err1", "exit code, output and error are read");

            // A lot on stderr does not block the program.
            r = ProcessRunner.Run("/bin/sh", "-c \"i=0; while [ $i -lt 4000 ]; do echo xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx 1>&2; i=$((i+1)); done; echo done\"", 20000);
            T.Check(!r.TimedOut && r.ExitCode == 0 && r.Output.Trim() == "done" && r.Error.Length > 200000, "much output on stderr does not block");

            // A program that never ends is stopped at the limit, with what it started.
            DateTime t0 = DateTime.UtcNow;
            r = ProcessRunner.Run("/bin/sh", "-c \"echo before; sleep 60\"", 800);
            double sec = (DateTime.UtcNow - t0).TotalSeconds;
            T.Check(r.TimedOut && sec < 15 && r.Output.Trim() == "before", "a program that does not end is stopped at the limit (" + sec.ToString("0.0") + " s, timed out " + r.TimedOut + ", output [" + r.Output + "])");

            r = ProcessRunner.Run("/nonexistent/program", "", 1000);
            T.Check(!r.Started && r.StartError != null, "a program that is not there gives a start error");
        }
    }
}
