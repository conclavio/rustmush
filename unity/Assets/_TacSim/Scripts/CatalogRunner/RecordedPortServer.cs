#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.Tests
{
    /// <summary>
    /// A server for tests and fixture-backed screen sweeps of the windows that read the port feeds (doc 53 unit CL.20b),
    /// with a clock of its own. It answers each request from the server's sample files, which the web's tests read too, as
    /// `docs/interface/08-panel-feeds.md` says. The twin of `web/src/lib/fixtures/recordedServer.ts`.
    /// </summary>
    internal sealed class RecordedPortServer : IDisposable
    {
        /// <summary>How long an answer takes, unless a test makes it longer.</summary>
        public const int UsualLatencyMs = 20;
        private static readonly string[] TradeSections =
            { "listings", "open_quotes", "market_bulletins", "ship", "locker", "berth", "simulator", "simulator_history" };

        internal const string RigProgressCycle = @"{ ""kind"": ""mine"", ""started_ic"": 10000, ""due_ic"": 12400, ""k"": 2, ""cycles"": 4, ""ore"": ""carbon ore"" }";

        public readonly MushWsClient Client;
        /// <summary>Every command that went out, typed or hidden.</summary>
        public readonly List<string> Commands = new List<string>();
        /// <summary>Every request for a feed: its name and its parameters.</summary>
        public readonly List<string> Asked = new List<string>();
        /// <summary>The requests for passages, which every window sends that checks a departure.</summary>
        public readonly List<string> AskedForPassages = new List<string>();
        /// <summary>The id of each request on the wire.</summary>
        public readonly List<ulong> Ids = new List<ulong>();
        /// <summary>
        /// What each feed answers with: a frame with every section that a request may name. A frame that names no sections,
        /// as that of `intel`, is the answer whole. A request with a parameter gets the frame under the feed's name and the
        /// parameter's, such as `port.network faction`, when there is one.
        /// </summary>
        public readonly Dictionary<string, JsonNode> Frames = new Dictionary<string, JsonNode>();
        /// <summary>The same for a feed whose answer goes by the values of its parameters. Null gives the frame of <see cref="Frames"/>.</summary>
        public readonly Dictionary<string, Func<JsonNode, JsonNode>> FramesBy = new Dictionary<string, Func<JsonNode, JsonNode>>();
        public int LatencyMs = UsualLatencyMs;
        /// <summary>Leave requests without an answer.</summary>
        public bool Silent;
        /// <summary>Refuse every request with this line.</summary>
        public string Refusal;
        /// <summary>Put the numbers of the feed's own sections into the header of an answer. The sample's own never go out.</summary>
        public bool NumbersInHeader;
        public long StartedUtc = 1_797_967_200;
        /// <summary>How often each section has changed, as `panel.changed` counts it.</summary>
        public JsonNode Revisions = JsonNode.NewObject();
        /// <summary>
        /// What answers a message that asks for no port feed: it gets the message as it was sent, and gives the events that
        /// come back, each as it goes over the wire with `t` and `d`, or null.
        /// </summary>
        public Func<JsonNode, IEnumerable<JsonNode>> Other;

        private double _nowMs = 1000;
        private readonly List<(double at, ulong id, JsonNode inner)> _answers = new List<(double, ulong, JsonNode)>();
        private readonly List<(double at, JsonNode told)> _told = new List<(double, JsonNode)>();

        public RecordedPortServer()
        {
            // The passages come from here, and not from what a test without a server says.
            TacSim.World.TacSimPassages.AnswersForTests = null;
            foreach (string name in new[] { "industry", "finance", "fleet", "operations", "network", "jobs" })
                Frames["port." + name] = Sample($"port_{name}.json");
            Frames["party"] = Sample("party.json");
            Frames[PortFeedStore.PassageFeed] = Sample("port_passage.json");
            Frames["home"] = Sample("home.json");
            Frames["atlas.travel"] = Sample("atlas_travel.json");
            Frames["campaign"] = Sample("campaign.json");
            // This sample answers a request that named no section, so it does not say which it has.
            Frames["port.trade"] = Sample("port_trade.json");
            Frames["port.trade"]["params"] = Sections(TradeSections);
            // The last matches come only when they are named, and have a sample of their own.
            Frames["port.trade"]["simulator_history"] = Sample("port_trade_matches.json")["simulator_history"];
            Client = new MushWsClient(() => _nowMs);
            Login("#7");
            Pass(0);
        }

        public void Dispose() => Client.Dispose();

        /// <summary>One sample file, such as `port_fleet.json`.</summary>
        public static JsonNode Sample(string file) => InRepository($"web/src/lib/fixtures/port/{file}");

        /// <summary>A JSON file of the repository.</summary>
        public static JsonNode InRepository(string file) => JsonNode.Parse(TextInRepository(file));

        public static string TextInRepository(string file) => File.ReadAllText(Path.Combine(Root(file), file));

        /// <summary>
        /// The folder of the repository, which has this file. Checks <c>SCREENS_REPO_ROOT</c> first (used by
        /// standalone catalog players launched from TacSim Shot Studio), then walks up from cwd and app base dir.
        /// </summary>
        public static string Root(string file)
        {
            string explicitRoot = Environment.GetEnvironmentVariable("SCREENS_REPO_ROOT");
            if (!string.IsNullOrWhiteSpace(explicitRoot) && File.Exists(Path.Combine(explicitRoot, file)))
                return explicitRoot;

            foreach (string start in new[] { Directory.GetCurrentDirectory(), AppDomain.CurrentDomain.BaseDirectory })
            {
                if (string.IsNullOrWhiteSpace(start)) continue;
                for (string dir = Path.GetFullPath(start); !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
                {
                    if (File.Exists(Path.Combine(dir, file))) return dir;
                }
            }
            throw new FileNotFoundException($"{file} was not found above {Directory.GetCurrentDirectory()} (SCREENS_REPO_ROOT='{explicitRoot}')");
        }

        internal static JsonNode ListOfProposals()
        {
            var frame = Sample("build.json");
            foreach (string key in new[] { "pack", "changes", "findings", "questions", "feedback" })
                frame["proposals"]["rows"][0][key] = JsonNode.Null;
            return frame;
        }

        internal static JsonNode RigProgressStatus(int slot, string state, string doing, string run = "null", int hull = 411, string plan = "null") => JsonNode.Parse(
            $@"{{ ""rig"": {{ ""tv"": {hull * 10 + slot}, ""slot"": {slot}, ""hull"": {hull}, ""state"": ""{state}"", ""run"": {run}, ""doing"": {doing}, ""plan"": {plan} }} }}");

        public static JsonNode Sections(params string[] names)
        {
            var list = JsonNode.NewArray();
            foreach (string name in names) list.Add(JsonNode.FromString(name));
            return Object(("sections", list));
        }

        public static JsonNode Object(params (string key, JsonNode value)[] entries)
        {
            var made = JsonNode.NewObject();
            foreach (var (key, value) in entries) made[key] = value;
            return made;
        }

        public void Login(string id)
        {
            Deliver("hello", @"{""proto"":1,""server"":""test"",""features"":[],""panels"":[]}");
            Take(id);
        }

        /// <summary>The connection now plays this character.</summary>
        public void Take(string id) => Deliver("session_info",
            $@"{{""character"":{{""id"":""{id}"",""name"":""Ann"",""kind"":""player""}},""account"":""ann"",""connections"":1}}");

        /// <summary>Something changed these sections for the player, and `panel.changed` says so.</summary>
        public void Change(params string[] sections)
        {
            foreach (string key in sections) Revisions[key] = JsonNode.FromLong(Revisions.Long(key) + 1);
            Panel(PortFeedStore.PanelChangedFeed, "keyframe", Object(
                ("schema", JsonNode.Parse(@"{""id"":""panel.changed"",""version"":1,""retain"":""latest""}")),
                ("started_utc", JsonNode.FromLong(StartedUtc)),
                ("revisions", Revisions.Clone())));
            Client.PumpMainThread();
        }

        public void Panel(string feed, string kind, JsonNode data) =>
            Deliver("panel", PanelOf(feed, kind, data).ToJson());

        public void Reply(ulong id, JsonNode inner) =>
            Deliver("reply", Object(("id", JsonNode.FromULong(id)), ("event", inner)).ToJson());

        /// <summary>A reply to the last request, with this frame.</summary>
        public void ReplyToLast(string feed, JsonNode frame)
        {
            Reply(Ids[Ids.Count - 1], Object(("t", JsonNode.FromString("panel")), ("d", PanelOf(feed, "keyframe", frame))));
            Client.PumpMainThread();
        }

        public void Deliver(string type, string json, long sentMs = 1) => Client.InjectSyntheticEnvelope(
            MushProtocol.ParseEnvelope($@"{{""seq"":0,""ts"":{sentMs},""t"":""{type}"",""d"":{json}}}"));

        /// <summary>The client runs for this long, a frame each millisecond, or less often in a long time.</summary>
        public void Pass(double ms)
        {
            double step = Math.Max(1, Math.Floor(ms / 20_000));
            for (double end = _nowMs + ms; ;)
            {
                foreach (var (_, id, inner) in _answers.Where(answer => answer.at <= _nowMs)) Reply(id, inner);
                _answers.RemoveAll(answer => answer.at <= _nowMs);
                foreach (var (_, told) in _told.Where(told => told.at <= _nowMs)) Deliver(told.Str("t"), told["d"].ToJson());
                _told.RemoveAll(told => told.at <= _nowMs);
                Client.PumpMainThread();
                Read();
                if (_nowMs >= end) return;
                _nowMs = Math.Min(end, _nowMs + step);
            }
        }

        /// <summary>The client stands still for this long, as it does while a scene loads.</summary>
        public void Freeze(double ms)
        {
            _nowMs += ms;
            Pass(0);
        }

        private static JsonNode PanelOf(string feed, string kind, JsonNode data) => Object(
            ("feed", JsonNode.FromString(feed)), ("kind", JsonNode.FromString(kind)), ("data", data));

        private void Read()
        {
            while (Client.TryDequeueOutbound(out string raw))
            {
                var sent = JsonNode.Parse(raw);
                if (sent.Str("t") == "line") Commands.Add(sent.Str("d"));
                var told = Silent ? null : Other?.Invoke(sent);
                if (told != null)
                {
                    _told.AddRange(told.Select(one => (_nowMs + LatencyMs, one)));
                    continue;
                }
                var query = sent["d"]["q"];
                if (sent.Str("t") != "req" || query.Str("t") != "panel_subscribe") continue;
                string feed = query["d"].Str("feed");
                var queryParams = query["d"]["params"];
                (feed == PortFeedStore.PassageFeed ? AskedForPassages : Asked).Add($"{feed} {queryParams.ToJson()}");
                Ids.Add(sent["d"].ULong("id"));
                if (!Silent && Frames.ContainsKey(feed))
                    _answers.Add((_nowMs + LatencyMs, sent["d"].ULong("id"), AnswerTo(feed, queryParams)));
            }
        }

        private JsonNode AnswerTo(string feed, JsonNode queryParams)
        {
            var frame = Frames[feed];
            foreach (string name in queryParams.AsObject()?.Keys.ToList() ?? new List<string>())
                frame = Frames.TryGetValue($"{feed} {name}", out var named) ? named : frame;
            if (FramesBy.TryGetValue(feed, out var by)) frame = by(queryParams) ?? frame;
            if (Refusal == null && feed == PortFeedStore.PassageFeed)
            {
                var answer = frame.Clone();
                answer["params"] = queryParams;
                answer["started_utc"] = JsonNode.FromLong(StartedUtc);
                if (!queryParams.ContainsKey("to")) answer["passage"] = JsonNode.Parse("null");
                return Object(("t", JsonNode.FromString("panel")), ("d", PanelOf(feed, "keyframe", answer)));
            }
            if (Refusal == null && !frame["params"]["sections"].IsArray)
                return Object(("t", JsonNode.FromString("panel")), ("d", PanelOf(feed, "keyframe", frame)));
            var known = (frame["params"]["sections"].AsArray() ?? new List<JsonNode>()).Select(name => name.AsString()).ToList();
            var asked = (queryParams["sections"].AsArray() ?? new List<JsonNode>()).Select(name => name.AsString()).ToList();
            string refusal = Refusal ?? (asked.Except(known).Any() ? $"Invalid {feed.Replace('.', ' ')} query." : null);
            if (refusal != null)
            {
                var line = JsonNode.NewArray();
                line.Add(Object(("text", JsonNode.FromString(refusal))));
                return Object(("t", JsonNode.FromString("sys")), ("d", line));
            }
            var data = JsonNode.NewObject();
            foreach (var entry in frame.AsObject())
            {
                if (!known.Contains(entry.Key) || asked.Contains(entry.Key)) data[entry.Key] = entry.Value;
            }
            data["params"] = queryParams;
            data.RemoveKey("revisions");
            data.RemoveKey("started_utc");
            if (NumbersInHeader)
            {
                data["started_utc"] = JsonNode.FromLong(StartedUtc);
                var own = Revisions.AsObject().Where(pair => pair.Key.StartsWith(feed + "/", StringComparison.Ordinal));
                data["revisions"] = Object(own.Select(pair => (pair.Key, pair.Value)).ToArray());
            }
            return Object(("t", JsonNode.FromString("panel")), ("d", PanelOf(feed, "keyframe", data)));
        }
    }
}
#endif
