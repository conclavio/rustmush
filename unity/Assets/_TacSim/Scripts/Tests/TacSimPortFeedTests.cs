using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.Tests
{
    /// <summary>
    /// A server for tests of the windows that read the port feeds (doc 53 unit CL.20b), with a clock of its own.
    /// It answers each request from the server's sample files, which the web's tests read too, as
    /// `docs/interface/08-panel-feeds.md` says. It notes every command that goes out: a window that has moved
    /// onto a feed sends none when it opens. The twin of `web/src/lib/fixtures/recordedServer.ts`.
    /// </summary>
    internal sealed class RecordedPortServer : IDisposable
    {
        /// <summary>How long an answer takes, unless a test makes it longer.</summary>
        public const int UsualLatencyMs = 20;
        private static readonly string[] TradeSections =
            { "listings", "open_quotes", "market_bulletins", "ship", "locker", "berth", "simulator", "simulator_history" };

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

        /// <summary>The folder of the repository, which has this file. The tests run in a folder below it, and so does the editor.</summary>
        public static string Root(string file)
        {
            for (string dir = Directory.GetCurrentDirectory(); !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
            {
                if (File.Exists(Path.Combine(dir, file))) return dir;
            }
            throw new FileNotFoundException($"{file} was not found above {Directory.GetCurrentDirectory()}");
        }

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

    /// <summary>
    /// The request layer of the port feeds (doc 53 unit CL.20b) against a recorded server. Every window that moves
    /// onto a feed gets a test here: open it, and expect no command from it. The twin of
    /// `web/src/lib/stores/portFeeds.test.ts`.
    /// </summary>
    [TestFixture]
    public sealed partial class TacSimPortFeedTests
    {
        private const int GatherMs = PortFeedStore.GatherMs;
        private const int AnswerMs = PortFeedStore.AnswerMs;
        private const int AnsweredMs = GatherMs + RecordedPortServer.UsualLatencyMs;
        private const string TooFast = "You're doing that too fast.";

        private RecordedPortServer _server;

        [SetUp]
        public void SetUp() => _server = new RecordedPortServer();

        [TearDown]
        public void TearDown() => _server.Dispose();

        private PortFeedStore Feeds => _server.Client.PortFeeds;

        private Action Show(string feed, params string[] sections) => Feeds.Show(feed, sections);

        private PortSectionState State(string feed, string section) => Feeds.View(feed, section).State;

        /// <summary>The section as data, or a failed test.</summary>
        private PortSectionView Data(string feed, string section, JsonNode queryParams = null)
        {
            var view = Feeds.View(feed, section, queryParams);
            Assert.AreEqual(PortSectionState.Data, view.State, $"{feed} {section}: {view.Trouble}");
            return view;
        }

        private static JsonNode Sample(string file) => RecordedPortServer.Sample(file);

        private static JsonNode With(JsonNode frame, string key, JsonNode value)
        {
            var changed = frame.Clone();
            changed[key] = value;
            return changed;
        }

        private static JsonNode Finished() => JsonNode.Parse(@"{""include_completed_passengers"":true}");

        // ---- Asking -----------------------------------------------------------------------------------------

        [Test]
        public void AsksOnceForEachFeed_ForAllSectionsOnTheScreen_AndSendsNoCommand()
        {
            Show("port.fleet", "hulls");
            Show("port.finance", "credit");
            _server.Pass(GatherMs - 1);
            Show("port.fleet", "passengers");
            CollectionAssert.IsEmpty(_server.Asked);
            Assert.AreEqual("Loading...", Feeds.View("port.fleet", "hulls").Notice);

            _server.Pass(1);
            CollectionAssert.AreEqual(new[]
            {
                @"port.fleet {""sections"":[""hulls"",""passengers""]}",
                @"port.finance {""sections"":[""credit""]}"
            }, _server.Asked);
            _server.Pass(RecordedPortServer.UsualLatencyMs);
            var fleet = Sample("port_fleet.json");
            var hulls = Data("port.fleet", "hulls");
            Assert.AreEqual(fleet["hulls"].ToJson(), hulls.Data.ToJson());
            Assert.AreEqual(fleet.Long("now_utc"), hulls.Frame.Long("now_utc"));
            Assert.IsFalse(hulls.Old);
            Assert.IsNull(hulls.Notice);
            CollectionAssert.IsEmpty(_server.Commands);
        }

        [Test]
        public void ReadsEverySectionOfEverySampleFile()
        {
            foreach (var feed in _server.Frames.Where(feed => feed.Key != PortFeedStore.PassageFeed))
            {
                string[] sections = feed.Value["params"]["sections"].AsArray().Select(name => name.AsString()).ToArray();
                Show(feed.Key, sections);
                _server.Pass(AnsweredMs);
                foreach (string section in sections)
                {
                    var sent = feed.Value[section];
                    if (sent.IsNull) Assert.AreEqual(PortSectionState.NotHere, State(feed.Key, section), $"{feed.Key} {section}");
                    else Assert.AreEqual(sent.ToJson(), Data(feed.Key, section).Data.ToJson());
                }
            }
        }

        [Test]
        public void KeepsTwoWindowsFilled_ThatAskOneFeedForDifferentSections_OrInDifferentWays()
        {
            Show("port.fleet", "hulls");
            _server.Pass(AnsweredMs);
            Show("port.fleet", "passengers");
            _server.Pass(AnsweredMs);
            Assert.IsFalse(Data("port.fleet", "hulls").Old);
            Assert.IsFalse(Data("port.fleet", "passengers").Old);

            var fleet = Sample("port_fleet.json");
            var held = With(Sample("port_fleet_held.json"), "params", fleet["params"]);
            _server.Frames["port.fleet"] = held;
            Feeds.Show("port.fleet", new[] { "passengers" }, Finished());
            _server.Pass(AnsweredMs);
            Assert.AreEqual(fleet["passengers"].ToJson(), Data("port.fleet", "passengers").Data.ToJson());
            Assert.AreEqual(held["passengers"].ToJson(), Data("port.fleet", "passengers", Finished()).Data.ToJson());
        }

        [Test]
        public void SendsSectionsWithOtherParametersInARequestOfTheirOwn()
        {
            Show("port.fleet", "hulls", "passengers");
            Feeds.Show("port.fleet", new[] { "passengers" }, Finished());
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[]
            {
                @"port.fleet {""sections"":[""hulls"",""passengers""]}",
                @"port.fleet {""include_completed_passengers"":true,""sections"":[""passengers""]}"
            }, _server.Asked);
        }

        [Test]
        public void AsksNothingByItself_AndNothingForAWindowThatClosed()
        {
            var close = Show("port.fleet", "hulls");
            _server.Pass(AnsweredMs);
            _server.Pass(3_600_000);
            Assert.AreEqual(1, _server.Asked.Count);

            close();
            Feeds.Refresh("port.fleet", "hulls");
            Show("port.fleet", "passengers")();
            _server.Pass(AnsweredMs);
            Assert.AreEqual(1, _server.Asked.Count);
            Assert.IsTrue(Data("port.fleet", "hulls").Old);
        }

        [Test]
        public void AsksAfterThePlayersOwnAct_ForThatSectionAlone_AndShowsTheOldOneMeanwhile()
        {
            Show("port.industry", "orders", "recipes");
            _server.Pass(AnsweredMs);
            Feeds.Refresh("port.industry", "orders");
            Assert.IsTrue(Data("port.industry", "orders").Old);
            _server.Pass(AnsweredMs);
            Assert.AreEqual(@"port.industry {""sections"":[""orders""]}", _server.Asked.Last());
            Assert.IsFalse(Data("port.industry", "orders").Old);
        }

        // ---- No answer --------------------------------------------------------------------------------------

        [Test]
        public void GivesUpAfterFiveSeconds_AsksOnceMore_AndThenSaysSo()
        {
            _server.Silent = true;
            Show("port.fleet", "hulls");
            _server.Pass(GatherMs + AnswerMs - 1);
            Assert.AreEqual(1, _server.Asked.Count);
            _server.Pass(1);
            Assert.AreEqual(2, _server.Asked.Count);
            Assert.AreEqual(_server.Asked[0], _server.Asked[1]);
            Assert.AreEqual(PortSectionState.Loading, State("port.fleet", "hulls"));
            _server.Pass(AnswerMs);
            var view = Feeds.View("port.fleet", "hulls");
            Assert.AreEqual(PortSectionState.NoAnswer, view.State);
            Assert.AreEqual("No answer from the game.", view.Notice);
            Assert.IsNull(view.Data, "a lost answer is no list");
            _server.Pass(3_600_000);
            Assert.AreEqual(2, _server.Asked.Count);

            _server.Silent = false;
            Feeds.Refresh("port.fleet", "hulls");
            Assert.AreEqual(PortSectionState.Loading, State("port.fleet", "hulls"));
            _server.Pass(AnsweredMs);
            Assert.IsNull(Data("port.fleet", "hulls").Notice);
        }

        [Test]
        public void TakesTheAnswerToTheFirstRequest_AfterItAskedASecondTime()
        {
            _server.LatencyMs = AnswerMs + 100;
            Show("port.fleet", "hulls");
            _server.Pass(GatherMs + _server.LatencyMs);
            Assert.AreEqual(2, _server.Asked.Count);
            Assert.IsFalse(Data("port.fleet", "hulls").Old);
        }

        [Test]
        public void ReadsWhatArrivedWhileTheClientStoodStill_BeforeItGivesUp()
        {
            Show("port.fleet", "hulls");
            _server.Pass(GatherMs);
            _server.Freeze(AnswerMs + 1000);
            Assert.IsFalse(Data("port.fleet", "hulls").Old);
            Assert.AreEqual(1, _server.Asked.Count);
        }

        [Test]
        public void ShowsARefusalInTheServersWords_AndKeepsItOutOfTheLog()
        {
            var log = new List<string>();
            _server.Client.OnSystemLineReceived += log.Add;
            Show("port.fleet", "no_such_section");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(PortSectionState.Refused, State("port.fleet", "no_such_section"));
            Assert.AreEqual("Invalid port fleet query.", Feeds.View("port.fleet", "no_such_section").Notice);
            CollectionAssert.IsEmpty(log);
        }

        [Test]
        public void TakesARefusalForTheAnswer_UntilTheSectionChanges()
        {
            _server.Refusal = "Not now.";
            _server.Change("port.fleet/hulls");
            Show("port.fleet", "hulls");
            _server.Pass(AnsweredMs);
            _server.Change("port.finance/credit");
            _server.Pass(2 * AnswerMs);
            Assert.AreEqual(1, _server.Asked.Count);
            _server.Change("port.fleet/hulls");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(2, _server.Asked.Count);
        }

        [Test]
        public void ShowsNoRefusalWhileANewerRequestIsOut()
        {
            _server.LatencyMs = 2 * GatherMs;
            _server.Refusal = "Not now.";
            Show("port.fleet", "hulls");
            _server.Pass(GatherMs);
            _server.Refusal = null;
            Feeds.Refresh("port.fleet", "hulls");
            _server.Pass(_server.LatencyMs);
            Assert.AreEqual(2, _server.Asked.Count);
            Assert.AreEqual(PortSectionState.Loading, State("port.fleet", "hulls"));
            _server.Pass(GatherMs);
            Assert.IsFalse(Data("port.fleet", "hulls").Old);
        }

        [TestCase(null)]
        [TestCase("Not now.")]
        public void TakesNoAnswerToAnEarlierRequest_ForTheOneThatIsDueWhileNoWindowShowsIt(string refusal)
        {
            var close = Show("port.fleet", "hulls");
            _server.Pass(AnsweredMs);
            _server.LatencyMs = 2 * GatherMs;
            _server.Refusal = refusal;
            Feeds.Refresh("port.fleet", "hulls");
            _server.Pass(GatherMs);
            Feeds.Refresh("port.fleet", "hulls");
            close();
            _server.Pass(3 * GatherMs);
            Assert.AreEqual(2, _server.Asked.Count);
            _server.LatencyMs = RecordedPortServer.UsualLatencyMs;
            _server.Refusal = null;
            Show("port.fleet", "hulls");
            var held = Data("port.fleet", "hulls");
            Assert.IsTrue(held.Old);
            Assert.IsNull(held.Trouble);
            _server.Pass(AnsweredMs);
            Assert.IsFalse(Data("port.fleet", "hulls").Old);
        }

        // The three stores have this story and the next.
        [Test]
        public void TakesAnOlderAnswerAfterANewerRefusal_ButSaysThatItIsOld_AndWhy()
        {
            _server.LatencyMs = 4 * GatherMs;
            Show("port.operations", "notes");
            _server.Pass(GatherMs);
            _server.LatencyMs = RecordedPortServer.UsualLatencyMs;
            _server.Refusal = TooFast;
            _server.Change("port.operations/notes");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(PortSectionState.Refused, State("port.operations", "notes"));
            _server.Pass(4 * GatherMs);
            var notes = Data("port.operations", "notes");
            Assert.AreEqual(Sample("port_operations.json")["notes"].ToJson(), notes.Data.ToJson());
            Assert.AreEqual((true, TooFast), (notes.Old, notes.Trouble));
            // It has the number of the refusal still, so a hint for something else asks nothing.
            _server.Change("port.finance/credit");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(2, _server.Asked.Count);
            _server.Refusal = null;
            Feeds.Refresh("port.operations", "notes");
            _server.Pass(AnsweredMs);
            notes = Data("port.operations", "notes");
            Assert.AreEqual((false, (string)null), (notes.Old, notes.Trouble));
        }

        // The trouble that stood there as the act went out is not news of it, whichever answer brings it again.
        [Test]
        public void AnOlderAnswerAfterARefusal_GivesNoButtonBack_AndTheLossOfItsOwnReadDoes()
        {
            PortSectionView Notes() => Feeds.View("port.operations", "notes");
            Show("port.operations", "notes");
            _server.Pass(AnsweredMs);
            _server.LatencyMs = 8 * GatherMs;
            Feeds.Refresh("port.operations", "notes");
            _server.Pass(GatherMs);
            _server.LatencyMs = RecordedPortServer.UsualLatencyMs;
            _server.Refusal = TooFast;
            _server.Change("port.operations/notes");
            _server.Pass(AnsweredMs);
            _server.Silent = true;
            var sent = new TacSim.UI.TacSimSentWords((_, _) => new List<string>());
            Feeds.Refresh("port.operations", "notes");
            var before = Notes();
            Assert.AreEqual(TooFast, before.Trouble);
            sent.Send("words", before, () => { });
            _server.Pass(8 * GatherMs);
            Assert.AreNotSame(before, Notes(), "the older answer came");
            Assert.AreEqual(TooFast, Notes().Trouble);
            sent.Settle(Notes());
            Assert.IsTrue(sent.IsOut(Notes()));
            _server.Pass(2 * AnswerMs);
            Assert.IsFalse(sent.IsOut(Notes()));

            // The next one is lost with the same line.
            Feeds.Refresh("port.operations", "notes");
            sent.Send("words", Notes(), () => { });
            Assert.IsTrue(sent.IsOut(Notes()));
            _server.Pass(GatherMs + 2 * AnswerMs);
            Assert.IsFalse(sent.IsOut(Notes()));
        }

        [Test]
        public void DropsAnOlderAnswerAfterANewerOne()
        {
            _server.Frames["port.operations"]["now_utc"] = JsonNode.FromLong(1);
            _server.LatencyMs = 4 * GatherMs;
            Show("port.operations", "notes");
            _server.Pass(GatherMs);
            _server.Frames["port.operations"]["now_utc"] = JsonNode.FromLong(2);
            _server.LatencyMs = RecordedPortServer.UsualLatencyMs;
            Feeds.Refresh("port.operations", "notes");
            _server.Pass(AnsweredMs);
            for (int i = 0; i < 2; i++)
            {
                var notes = Data("port.operations", "notes");
                Assert.AreEqual((2L, false, (string)null), (notes.Frame.Long("now_utc"), notes.Old, notes.Trouble));
                _server.Pass(4 * GatherMs);
            }
        }

        [TestCase("true")]
        [TestCase("false")]
        public void AsksAgainAtOnceAfterAResumedConnection_OnWhichTheLastRequestIsNeverAnswered(string replayed)
        {
            _server.Silent = true;
            Show("port.fleet", "hulls");
            _server.Pass(GatherMs);
            _server.Silent = false;
            _server.Deliver("resumed", $@"{{""replayed"":{replayed}}}");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(2, _server.Asked.Count);
            Assert.IsFalse(Data("port.fleet", "hulls").Old);
        }

        [Test]
        public void DoesNotAskASecondTimeForAWindowThatClosed()
        {
            _server.Silent = true;
            var close = Show("port.fleet", "hulls");
            _server.Pass(GatherMs);
            close();
            _server.Pass(2 * AnswerMs);
            Assert.AreEqual(1, _server.Asked.Count);
        }

        [Test]
        public void KeepsWhatItHolds_Marked_WhenTheNextAnswerIsRefusedOrLost()
        {
            Show("port.fleet", "hulls");
            _server.Pass(AnsweredMs);
            string hulls = Sample("port_fleet.json")["hulls"].ToJson();

            _server.Refusal = TooFast;
            Feeds.Refresh("port.fleet", "hulls");
            _server.Pass(AnsweredMs);
            var refused = Data("port.fleet", "hulls");
            Assert.AreEqual((hulls, true, TooFast), (refused.Data.ToJson(), refused.Old, refused.Trouble));

            _server.Silent = true;
            Feeds.Refresh("port.fleet", "hulls");
            _server.Pass(GatherMs + 2 * AnswerMs);
            var lost = Data("port.fleet", "hulls");
            Assert.AreEqual((hulls, true), (lost.Data.ToJson(), lost.Old));
            Assert.AreEqual("This may be out of date. No answer from the game.", lost.Notice);
        }

        [Test]
        public void TakesNoAnswerToAnotherQuestion_NoUnknownVersion_AndNoSectionThatWasLeftOut()
        {
            _server.Silent = true;
            var fleet = Sample("port_fleet.json");
            var asked = With(fleet, "params", RecordedPortServer.Sections("hulls"));
            Show("port.fleet", "hulls");
            _server.Pass(GatherMs);
            _server.ReplyToLast("port.fleet", With(fleet, "params", JsonNode.Parse(@"{""sections"":[""hulls""],""hull_id"":""#9""}")));
            Assert.AreEqual(PortSectionState.Loading, State("port.fleet", "hulls"));
            _server.Pass(AnswerMs);
            _server.ReplyToLast("port.fleet", With(asked, "schema", JsonNode.Parse(@"{""id"":""port.finance"",""version"":1}")));
            _server.Pass(AnswerMs);
            Assert.AreEqual(PortSectionState.NoAnswer, State("port.fleet", "hulls"));
            Show("port.fleet", "hulls");
            _server.Pass(GatherMs);
            _server.ReplyToLast("port.fleet", asked);
            Assert.AreEqual(fleet["hulls"].ToJson(), Data("port.fleet", "hulls").Data.ToJson());

            Show("port.fleet", "passengers");
            _server.Pass(GatherMs);
            _server.ReplyToLast("port.fleet", With(fleet, "schema", JsonNode.Parse(@"{""id"":""port.fleet"",""version"":2}")));
            Assert.AreEqual(PortSectionState.Refused, State("port.fleet", "passengers"));

            Show("port.fleet", "crew_status");
            _server.Pass(GatherMs);
            var without = With(fleet, "params", RecordedPortServer.Sections("crew_status"));
            without.RemoveKey("crew_status");
            _server.ReplyToLast("port.fleet", without);
            Assert.AreEqual(PortSectionState.NoAnswer, State("port.fleet", "crew_status"));
        }

        [Test]
        public void SaysThatNothingIsHereWhenTheGameIsOff()
        {
            _server.Silent = true;
            Show("port.fleet", "hulls");
            _server.Pass(GatherMs);
            _server.ReplyToLast("port.fleet", JsonNode.Parse(@"{""schema"":{""id"":""port.fleet"",""version"":1},""enabled"":false}"));
            Assert.AreEqual(PortSectionState.NotHere, State("port.fleet", "hulls"));
            Assert.AreEqual("There is nothing here for you.", Feeds.View("port.fleet", "hulls").Notice);
        }

        // ---- panel.changed ----------------------------------------------------------------------------------

        [TestCase(true)]
        [TestCase(false)]
        public void AsksForWhatIsOnTheScreen_AndMarksTheRestOld(bool numbersInHeader)
        {
            _server.NumbersInHeader = numbersInHeader;
            _server.Change();
            var close = Show("port.fleet", "passengers");
            Show("port.fleet", "hulls");
            Show("port.finance", "credit");
            _server.Pass(AnsweredMs);
            close();
            _server.Asked.Clear();

            _server.Change("port.fleet/hulls", "port.fleet/passengers");
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { @"port.fleet {""sections"":[""hulls""]}" }, _server.Asked);
            Assert.IsFalse(Data("port.fleet", "hulls").Old);
            Assert.IsTrue(Data("port.fleet", "passengers").Old);

            // The same numbers again, and one of a section that nobody has opened.
            _server.Change("port.jobs/work");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(1, _server.Asked.Count);
        }

        [Test]
        public void DoesNotAskAgainOnTheHintForAChangeThatTheAnswerAlreadyHad()
        {
            _server.NumbersInHeader = true;
            _server.Change();
            Show("port.fleet", "hulls");
            _server.Pass(AnsweredMs);
            _server.Revisions["port.fleet/hulls"] = JsonNode.FromLong(1);
            Feeds.Refresh("port.fleet", "hulls");
            _server.Pass(AnsweredMs);
            _server.Change();
            _server.Pass(AnsweredMs);
            Assert.AreEqual(2, _server.Asked.Count);
        }

        [Test]
        public void AsksAgainWhenAChangeComesWhileAnAnswerIsOnItsWay()
        {
            _server.Change();
            Show("port.fleet", "hulls");
            _server.Pass(GatherMs);
            _server.Change("port.fleet/hulls");
            _server.Pass(RecordedPortServer.UsualLatencyMs);
            Assert.IsTrue(Data("port.fleet", "hulls").Old);
            _server.Pass(AnsweredMs);
            Assert.AreEqual(2, _server.Asked.Count);
            Assert.IsFalse(Data("port.fleet", "hulls").Old);
        }

        [Test]
        public void DoesNotAskTwiceForOneChange_WhenAFrameComesForSomethingElse()
        {
            _server.Change("port.fleet/hulls");
            Show("port.fleet", "hulls");
            _server.Pass(GatherMs);
            _server.Change("port.finance/credit");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(1, _server.Asked.Count);
        }

        [Test]
        public void DropsEverythingWhenTheServerCountsAnew_EvenWhereTheNumbersAgree()
        {
            _server.Change("port.fleet/hulls", "port.fleet/passengers");
            var close = Show("port.fleet", "passengers");
            Show("port.fleet", "hulls");
            _server.Pass(AnsweredMs);
            close();
            _server.Asked.Clear();

            _server.StartedUtc += 60;
            _server.Change();
            Assert.AreEqual(PortSectionState.Loading, State("port.fleet", "hulls"));
            Assert.AreEqual(PortSectionState.Loading, State("port.fleet", "passengers"));
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { @"port.fleet {""sections"":[""hulls""]}" }, _server.Asked);
            Assert.IsFalse(Data("port.fleet", "hulls").Old);
        }

        [TestCase(60)]
        [TestCase(0)]
        public void ComparesAnAnswerFromBeforeTheFirstHint_ByTheStartThatItTells(int laterSecs)
        {
            _server.NumbersInHeader = true;
            Show("port.operations", "notes");
            _server.Pass(AnsweredMs);
            // The numbers agree.
            _server.StartedUtc += laterSecs;
            for (int i = 0; i < 2; i++)
            {
                _server.Change();
                Assert.AreEqual(laterSecs > 0 && i == 0, Data("port.operations", "notes").Old);
                _server.Pass(AnsweredMs);
                Assert.AreEqual(laterSecs > 0 ? 2 : 1, _server.Asked.Count);
                var notes = Data("port.operations", "notes");
                Assert.AreEqual((false, _server.StartedUtc), (notes.Old, notes.Frame.Long("started_utc")));
            }
            // After a login all is asked for anyway, so the hint finds that request out and asks for no other.
            _server.Asked.Clear();
            _server.StartedUtc += 60;
            _server.Login("#7");
            _server.Pass(GatherMs);
            _server.Change();
            _server.Pass(AnsweredMs);
            Assert.AreEqual(1, _server.Asked.Count);
        }

        // ---- A new connection -------------------------------------------------------------------------------

        [Test]
        public void TakesWhatItHoldsForOldAfterALogin_AndAsksForWhatIsOnTheScreen()
        {
            _server.Change("port.fleet/hulls");
            var close = Show("port.fleet", "passengers");
            Show("port.fleet", "hulls");
            _server.Pass(AnsweredMs);
            close();
            _server.Asked.Clear();
            _server.Login("#7");
            _server.Pass(0);
            Assert.IsTrue(Data("port.fleet", "hulls").Old);
            Assert.IsTrue(Data("port.fleet", "passengers").Old);
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { @"port.fleet {""sections"":[""hulls""]}" }, _server.Asked);
            // The first count of a connection is a start: nothing has changed since the answer.
            _server.StartedUtc += 60;
            _server.Revisions = JsonNode.NewObject();
            _server.Change();
            Assert.IsFalse(Data("port.fleet", "hulls").Old);
        }

        [Test]
        public void ShowsAnotherCharacterNothingOfTheLastOnes_NotEvenAnAnswerOnItsWay()
        {
            var panels = new List<string>();
            _server.Client.OnPanelUpdated += (feed, _) => panels.Add(feed);
            var close = Show("port.finance", "credit");
            _server.Pass(AnsweredMs);
            Feeds.Refresh("port.finance", "credit");
            _server.Pass(GatherMs);
            close();
            _server.Take("#8");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(PortSectionState.Loading, State("port.finance", "credit"));
            CollectionAssert.IsEmpty(panels);

            Show("port.finance", "credit");
            _server.Pass(AnsweredMs);
            Assert.IsFalse(Data("port.finance", "credit").Old);
        }

        [Test]
        public void DropsEverythingAtOnceWhenThePlayerPicksACharacter()
        {
            Show("port.finance", "credit");
            _server.Pass(AnsweredMs);
            Assert.IsFalse(Data("port.finance", "credit").Old);
            // Without credentials it goes no further than that.
            Assert.ThrowsAsync<InvalidOperationException>(() => _server.Client.ConnectAsync(null, "8"));
            Assert.AreEqual(PortSectionState.Loading, State("port.finance", "credit"));
        }

        // ---- The client -------------------------------------------------------------------------------------

        [Test]
        public void GivesAnAnswerToTheStoreAlone_AlsoOneThatComesTooLate()
        {
            var panels = new List<string>();
            var log = new List<string>();
            _server.Client.OnPanelUpdated += (feed, _) => panels.Add(feed);
            _server.Client.OnSystemLineReceived += log.Add;
            Show("port.trade", "ship");
            _server.Pass(AnsweredMs);
            Assert.IsFalse(Data("port.trade", "ship").Old);

            // Half of `port.trade` would empty the market for everything that reads the whole feed.
            _server.LatencyMs = 3 * AnswerMs;
            Feeds.Refresh("port.trade", "ship");
            _server.Pass(GatherMs + 2 * AnswerMs);
            _server.Refusal = TooFast;
            Feeds.Refresh("port.trade", "ship");
            _server.Pass(GatherMs + 5 * AnswerMs);
            Assert.AreEqual(5, _server.Asked.Count);
            CollectionAssert.IsEmpty(panels);
            CollectionAssert.IsEmpty(log);
            Assert.IsTrue(_server.Client.GetPanelFeed("port.trade").IsNull);

            // What others ask for still goes to them.
            _server.Refusal = null;
            _server.LatencyMs = RecordedPortServer.UsualLatencyMs;
            _server.Client.SendPanelSubscribe("port.trade", RecordedPortServer.Sections("ship"));
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { "port.trade" }, panels);
        }

        [TestCase(null)]
        [TestCase(TooFast)]
        public void GivesAnAnswerToTheStoreAlone_WhenTheRequestWentOutBeforeHello(string refusal)
        {
            var panels = new List<string>();
            var log = new List<string>();
            _server.Client.OnPanelUpdated += (feed, _) => panels.Add(feed);
            _server.Client.OnSystemLineReceived += log.Add;
            // The socket is open while the server still attaches the player, so a request can go out first.
            _server.Refusal = refusal;
            Show("port.trade", "ship");
            _server.Pass(GatherMs);
            _server.Login("#7");
            _server.Pass(RecordedPortServer.UsualLatencyMs);
            Assert.AreEqual(1, _server.Asked.Count);
            CollectionAssert.IsEmpty(panels);
            CollectionAssert.IsEmpty(log);
            Assert.AreEqual(PortSectionState.Loading, State("port.trade", "ship"));

            _server.Refusal = null;
            _server.Pass(AnsweredMs);
            Assert.AreEqual(2, _server.Asked.Count);
            Assert.IsFalse(Data("port.trade", "ship").Old);
            CollectionAssert.IsEmpty(panels);
        }

        [Test]
        public void ATabInALineGoesOutAsASpace_AndALineBreakDoesNotGoOut()
        {
            _server.Client.SendLine("+scene/pose one\ttwo");
            _server.Client.SendLine("+scene/pose one\ntwo");
            _server.Pass(0);
            CollectionAssert.AreEqual(new[] { "+scene/pose one two" }, _server.Commands);
        }

        [Test]
        public void TakesAFeedWithoutSectionsWhole_AndAPushOfItWithoutAsking()
        {
            _server.Frames["scenes"] = JsonNode.Parse(@"{""id"":19,""title"":""Broker Dispute""}");
            Show("scenes", PortFeedStore.WholeFrame);
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { "scenes {}" }, _server.Asked);
            Assert.AreEqual(19, Data("scenes", PortFeedStore.WholeFrame).Data.Long("id"));

            _server.Panel("scenes", "keyframe", JsonNode.Parse(@"{""id"":20}"));
            _server.Pass(AnsweredMs);
            Assert.AreEqual(20, Data("scenes", PortFeedStore.WholeFrame).Data.Long("id"));
            // The player left it: the server sends `null`, and that is an answer.
            _server.Panel("scenes", "keyframe", JsonNode.Parse("null"));
            _server.Pass(AnsweredMs);
            Assert.AreEqual(PortSectionState.NotHere, State("scenes", PortFeedStore.WholeFrame));
            Assert.AreEqual(1, _server.Asked.Count);

            _server.Refusal = "NPC agents are not loaded.";
            _server.Frames["intel"] = JsonNode.Parse(@"{""count"":0,""records"":[]}");
            Show("intel", PortFeedStore.WholeFrame);
            _server.Pass(AnsweredMs);
            Assert.AreEqual("NPC agents are not loaded.", Feeds.View("intel", PortFeedStore.WholeFrame).Notice);
            _server.Refusal = null;
            _server.Frames["intel"]["schema"] = JsonNode.Parse(@"{""id"":""intel"",""version"":2}");
            Feeds.Refresh("intel", PortFeedStore.WholeFrame);
            _server.Pass(AnsweredMs);
            Assert.AreEqual(PortSectionState.Refused, State("intel", PortFeedStore.WholeFrame), "a version that this client does not know");
        }

        [Test]
        public void ADeltaDoesNotAskForAWholePortFeed()
        {
            _server.Deliver("hello", @"{""proto"":1,""server"":""test"",""features"":[],""panels"":[""port.trade"",""port.fleet"",""tacsim.quests""]}");
            _server.Panel("port.trade", "delta", JsonNode.NewObject());
            _server.Panel("port.fleet", "delta", JsonNode.NewObject());
            _server.Panel("tacsim.quests", "delta", JsonNode.NewObject());
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { "tacsim.quests null" }, _server.Asked);
        }

        // ---- A window ---------------------------------------------------------------------------------------

        /// <summary>A window for these tests. It shows the sections it is told to, as a desk does.</summary>
        private sealed class Window
        {
            private readonly PortFeedStore _feeds;
            private readonly string[] _sections;
            private readonly Action _close;
            private readonly Dictionary<string, string> _drawn = new Dictionary<string, string>();
            public int Draws { get; private set; }

            public Window(PortFeedStore feeds, params string[] sections)
            {
                _feeds = feeds;
                _sections = sections;
                _close = feeds.Show("port.fleet", sections);
                feeds.OnViewsChanged += Draw;
            }

            public string this[string section] => _drawn[section];

            public void Close()
            {
                _feeds.OnViewsChanged -= Draw;
                _close();
            }

            private void Draw()
            {
                Draws++;
                foreach (string section in _sections)
                {
                    var view = _feeds.View("port.fleet", section);
                    _drawn[section] = view.Notice + (view.Data != null ? "|" + view.Data.ToJson() : string.Empty);
                }
            }
        }

        [Test]
        public void AWindowStaysFilledBesideAnotherOneOfTheSameFeed_AndStopsAskingWhenItCloses()
        {
            var fleet = Sample("port_fleet.json");
            var one = new Window(Feeds, "hulls");
            _server.Pass(1);
            Assert.AreEqual("Loading...", one["hulls"]);
            _server.Pass(AnsweredMs);
            var two = new Window(Feeds, "passengers");
            _server.Pass(AnsweredMs);
            _server.Change("port.fleet/hulls");
            _server.Pass(AnsweredMs);
            Assert.AreEqual("|" + fleet["hulls"].ToJson(), one["hulls"]);
            Assert.AreEqual("|" + fleet["passengers"].ToJson(), two["passengers"]);
            CollectionAssert.AreEqual(new[]
            {
                @"port.fleet {""sections"":[""hulls""]}",
                @"port.fleet {""sections"":[""passengers""]}",
                @"port.fleet {""sections"":[""hulls""]}"
            }, _server.Asked);

            // It is drawn only when something changed.
            int draws = two.Draws;
            _server.Pass(AnswerMs);
            Assert.AreEqual(draws, two.Draws);

            one.Close();
            _server.Change("port.fleet/hulls");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(3, _server.Asked.Count);
            CollectionAssert.IsEmpty(_server.Commands);
        }

        [Test]
        public void AWindowSaysThatNobodyAnswered_AndShowsNoEmptyList()
        {
            _server.Silent = true;
            var window = new Window(Feeds, "passengers");
            _server.Pass(GatherMs + 2 * AnswerMs);
            Assert.AreEqual("No answer from the game.", window["passengers"]);

            _server.Silent = false;
            Feeds.Refresh("port.fleet", "passengers");
            _server.Pass(AnsweredMs);
            Assert.AreEqual("|" + Sample("port_fleet.json")["passengers"].ToJson(), window["passengers"]);
        }

        [Test]
        public void AWindowShowsARefusal_AndKeepsTheListThatItHasBesideIt()
        {
            // Somebody who is held reads no list of captives: the server sends null.
            _server.Frames["port.fleet"]["captives"] = JsonNode.Parse("null");
            _server.Refusal = TooFast;
            var window = new Window(Feeds, "hulls", "captives");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(TooFast, window["hulls"]);

            _server.Refusal = null;
            Feeds.Refresh("port.fleet", "hulls", "captives");
            _server.Pass(AnsweredMs);
            Assert.AreEqual("There is nothing here for you.", window["captives"]);
            string filled = window["hulls"];
            Assert.AreEqual("|" + Sample("port_fleet.json")["hulls"].ToJson(), filled);

            _server.Refusal = TooFast;
            _server.Change("port.fleet/hulls");
            _server.Pass(AnsweredMs);
            Assert.AreEqual($"This may be out of date. {TooFast}{filled}", window["hulls"]);
        }

        // ---- A button from its gate -------------------------------------------------------------------------

        [Test]
        public void AButtonIsOffWithTheServersReason_GoneWhenItIsNotForThePlayer_AndNeverOnByAGuess()
        {
            var industry = Sample("port_industry.json");
            var order = industry["orders"]["rows"][0];
            var cancel = PortGateButton.From(order, "can_cancel");
            Assert.AreEqual((true, true), (cancel.Offered, cancel.Interactable));
            Assert.IsNull(cancel.Reason);
            var collect = PortGateButton.From(order, "can_collect");
            Assert.AreEqual((true, false), (collect.Offered, collect.Interactable));
            Assert.IsNotEmpty(collect.Reason);
            Assert.AreEqual(order.Str("collect_blocked_text"), collect.Reason);
            Assert.IsFalse(PortGateButton.From(industry["facilities"]["works"], "may_order_for_operator").Offered);
            var unknown = PortGateButton.From(JsonNode.NewObject(), "can_cancel");
            Assert.AreEqual((true, false), (unknown.Offered, unknown.Interactable));
            StringAssert.Contains("did not say", unknown.Reason);
        }
    }
}
