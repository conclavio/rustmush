using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Choosing a passage (doc 53 unit CL.34). The same file of cases and words is read by the web's `passage.test.ts` and by
    /// the terminal's `passage/tests.rs`.
    /// </summary>
    public sealed class TacSimPassageTests
    {
        private const string Feed = PortFeedStore.PassageFeed;
        private RecordedPortServer _server;
        private TacSimTradeAndShipState _trade;

        [SetUp]
        public void SetUp()
        {
            _server = new RecordedPortServer();
            _trade = new TacSimTradeAndShipState();
            _trade.ApplyPortTradeFeed(JsonNode.Parse(@"{ ""enabled"": true, ""venue"": ""stickney"", ""ship"": { ""hull_id"": ""#77"", ""docked"": true, ""port"": ""stickney"" } }"));
        }

        [TearDown]
        public void TearDown()
        {
            _server.Dispose();
            TacSimOwnTime.ZoneMinutesForTests = 0;
        }

        internal static JsonNode Words(string file) =>
            JsonNode.Parse(File.ReadAllText(TacSimDeadControlTests.RepoPath("web/src/lib/fixtures/" + file)));

        internal static JsonNode Sampled(JsonNode one)
        {
            var frame = RecordedPortServer.Sample(one.Str("sample") + ".json");
            JsonNode At(string pointer, out string last)
            {
                var keys = pointer.Split('/').Skip(1).ToList();
                last = keys.Last();
                var node = frame;
                foreach (string key in keys.Take(keys.Count - 1)) node = node[key];
                return node;
            }
            foreach (var change in one["set"].AsObject() ?? new Dictionary<string, JsonNode>()) At(change.Key, out string key)[key] = change.Value;
            foreach (var pointer in one["drop"].AsArray() ?? new List<JsonNode>()) At(pointer.AsString(), out string key).AsObject().Remove(key);
            return frame;
        }

        private static TacSimPassage Read(JsonNode frame) => TacSimPassage.Read(new PortSectionView(PortSectionState.Data, frame, frame));

        /// <summary>The player is at the zone of the entry, or else of the file. One at 0 reads the words of the terminal.</summary>
        private static void PutAt(JsonNode one, bool own) =>
            TacSimOwnTime.ZoneMinutesForTests = own ? one.Int("zone_minutes", Words("passage.json").Int("zone_minutes")) : 0;

        [TestCase(false)]
        [TestCase(true)]
        public void SaysTheWordsThatEveryClientSays(bool own)
        {
            foreach (var one in Words("passage.json")["cases"].AsArray())
            {
                PutAt(one, own);
                var it = Read(Sampled(one));
                var says = one["says"];
                if (own)
                    foreach (var word in one["own_says"].AsObject() ?? new Dictionary<string, JsonNode>()) says[word.Key] = word.Value;
                string name = one.Str("name");
                Assert.AreEqual(says.Str("tag"), it.Tag, name);
                Assert.AreEqual(says.Str("supplies"), it.Supplies, name);
                Assert.AreEqual(says.Str("time"), it.Time, name);
                Assert.AreEqual(says.Str("reason"), it.Reason, name);
                Assert.AreEqual(says.Str("advice"), it.Advice, name);
                Assert.AreEqual(says["short"].ToJson(), $"[{it.TankShortT?.ToString() ?? "null"},{it.StoresShortDays?.ToString() ?? "null"}]", name);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SaysBeforeSheLeaves_WhatTheVoyageTakes(bool own)
        {
            var cases = Words("passage.json")["cases"].AsArray().Where(one => one.ContainsKey("leaves")).ToList();
            Assert.Greater(cases.Count, 5);
            foreach (var one in cases)
            {
                PutAt(one, own);
                Assert.AreEqual(one.Str(own && one.ContainsKey("own_leaves") ? "own_leaves" : "leaves"),
                    Read(Sampled(one)).LeavingWords(one.Long("now_utc"), one.Bool("has_hour"), !one.ContainsKey("at_once") || one.Bool("at_once")), one.Str("name"));
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SaysTheArrivalsToChooseFrom_AndWhatALaterOneSaves(bool own)
        {
            foreach (var one in Words("passage.json")["choices"].AsArray())
            {
                PutAt(one, own);
                var passage = Read(Sampled(one));
                CollectionAssert.AreEqual(one[own ? "own_rows" : "rows"].AsArray().Select(row => row.AsString()), passage.Arrivals.Select(row => row.Words(one.Long("now_utc"))), one.Str("name"));
                foreach (var saves in one["saves"].AsArray())
                {
                    var after = saves.AsArray()[0].IsNull ? null : passage.Arrivals[saves.AsArray()[0].AsInt()];
                    Assert.AreEqual(saves.AsArray()[1].AsString(),
                        TacSimArrival.SavesWords(passage.Arrivals, after?.IcSecs ?? passage.IcSecs, after?.BurnT ?? passage.BurnT), $"{one.Str("name")} {saves.ToJson()}");
                }
            }
            CollectionAssert.AreEqual(Words("passage.json")["later_arrivals"].AsArray().Select(row => row.AsArray()[0].AsString()), TacSimArrival.Later);
            foreach (var row in Words("passage.json")["later_arrivals"].AsArray().Concat(Words("passage.json")["spans"].AsArray()))
                Assert.AreEqual(row.AsArray()[1].AsString(), TacSimArrival.SpanName(row.AsArray()[0].AsString()));
            Assert.AreEqual("Soonest", TacSimArrival.SpanName(null));
        }

        [Test]
        public void SaysTheHoursOfTheServerInThePlayersOwnTime_AndTakesThemSo()
        {
            foreach (var one in Words("passage.json")["lines"].AsArray())
            {
                PutAt(one, true);
                Assert.AreEqual(one.Str("own"), TacSimOwnTime.Said(one.Str("line"), one.Long("now_utc")));
            }
            foreach (var one in Words("passage.json")["typed_hours"].AsArray())
            {
                PutAt(one, true);
                Assert.AreEqual(one["arrive"].IsNull ? null : one.Str("arrive"), TacSimOwnTime.TypedAsUtc(one.Str("typed"), one.Long("now_utc")), one.ToJson());
            }
            TacSimOwnTime.ZoneMinutesForTests = null;
            long summer = 1_782_000_000L;
            Assert.AreEqual((long)System.TimeZoneInfo.Local.GetUtcOffset(System.DateTimeOffset.FromUnixTimeSeconds(summer)).TotalMinutes == 0,
                !TacSimOwnTime.Clock(summer).Contains("("), "the zone is that of this computer");
        }

        [Test]
        public void SaysWhatTheDriveDoes_AndWhatComesNext()
        {
            foreach (var one in Words("passage.json")["flights"].AsArray())
            {
                var phases = JsonNode.NewArray();
                foreach (var part in one["phases"].AsArray() ?? new List<JsonNode>())
                {
                    var row = JsonNode.NewObject();
                    (row["kind"], row["until_ic_secs"]) = (part.AsArray()[0], part.AsArray()[1]);
                    phases.Add(row);
                }
                var flight = TacSimFlight.Read(one["phases"].IsNull ? one["phases"] : phases);
                float progress = one.Int("progress_permille") / 1000f;
                Assert.AreEqual(one["words"].IsNull ? null : one.Str("words"), flight?.Words(progress), one.Str("name"));
                TacSim.Space.SpaceFlightController.ComputeFlipBurnTelemetry(false, progress, out var phase, out _, out float plume, flight);
                Assert.AreEqual(one.Bool("drive"), plume > 0f, one.Str("name"));
                Assert.AreEqual(one.Bool("drive"), phase != TacSim.Space.OrbitalBurnPhase.Coast, one.Str("name"));
            }
        }

        [Test]
        public void TurnsInTheLastTenthOfACoast_AndOnceInEachLeg()
        {
            float Yaw(TacSimFlight flight, float progress)
            {
                TacSim.Space.SpaceFlightController.ComputeFlipBurnTelemetry(false, progress, out _, out float yaw, out _, flight);
                return yaw;
            }
            TacSimFlight Of(params (string, int)[] parts) => TacSimFlight.Read(JsonNode.Parse("[" + string.Join(",", parts.Select(part => $@"{{""kind"":""{part.Item1}"",""until_ic_secs"":{part.Item2}}}")) + "]"));
            var coasts = Of(("burn", 100), ("coast", 900), ("brake", 1000));
            Assert.AreEqual((0f, 0f, 90f, 180f), (Yaw(coasts, 0.05f), Yaw(coasts, 0.81f), Mathf.Round(Yaw(coasts, 0.86f)), Yaw(coasts, 0.91f)));
            Assert.AreEqual(0.9f, coasts.LastBrake01, 0.001f);
            var twice = Of(("burn", 200), ("brake", 400), ("burn", 700), ("brake", 1000));
            Assert.AreEqual((0f, 90f, 180f, 0f, 90f, 180f), (Yaw(twice, 0.1f), Mathf.Round(Yaw(twice, 0.2f)), Yaw(twice, 0.3f), Yaw(twice, 0.5f), Mathf.Round(Yaw(twice, 0.7f)), Yaw(twice, 0.8f)));
        }

        [Test]
        public void KnowsTheVoyageThatALineBegins()
        {
            (string, string, int, bool, bool)? Of(string line) =>
                TacSimDeparting.Of(line) is TacSimDeparting it ? (it.To, it.Via, it.Throttle, it.HasHour, it.Filed) : ((string, string, int, bool, bool)?)null;
            Assert.AreEqual(("ceres", (string)null, 1000, false, false), Of("+ship/undock ceres"));
            Assert.AreEqual(("ceres", "kirkwood", 750, false, false), Of(" +SHIP/LIFT Ceres via=kirkwood throttle=750"));
            Assert.AreEqual(("ceres", (string)null, 1000, true, true), Of("+ship/order depart ceres at=daily 20:00"));
            foreach (string line in new[] { "+ship/undock", "+ship/plan ceres", "+ship/order skip 2", "+ship/order depart", "+helm/autopilot ceres", "" })
                Assert.IsNull(Of(line), line);
        }

        [Test]
        public void KnowsTheArrivalAndTheFuelThatALineNames()
        {
            foreach (var one in Words("passage.json")["voyages"].AsArray())
            {
                var it = TacSimDeparting.Of(one.Str("line"));
                Assert.AreEqual((one.Str("to"), one["arrive"].IsNull ? null : one.Str("arrive"), one["fuel"].IsNull ? (int?)null : one.Int("fuel"), one.Bool("has_hour"), one.Bool("filed")),
                    (it.To, it.Arrive, it.FuelT, it.HasHour, it.Filed), one.Str("line"));
            }
        }

        [Test]
        public void KnowsTheArrivalOfAnOrderInAFeed()
        {
            string Arrives(string rest) => TacSimDeparting.Of(JsonNode.Parse($@"{{ ""kind"": ""depart"", ""to"": {{ ""venue"": ""ceres"" }}, ""via"": null, ""throttle_permille"": null, {rest} }}")).Arrive;
            Assert.AreEqual("+8h", Arrives(@"""when"": ""now"", ""not_before_utc"": null, ""arrive_utc"": null, ""arrive_after_utc_secs"": 28800"));
            Assert.AreEqual("10:29", Arrives(@"""when"": ""now"", ""not_before_utc"": null, ""arrive_utc"": 1798280940, ""arrive_after_utc_secs"": null"));
            Assert.AreEqual("+90m", Arrives(@"""when"": ""at"", ""not_before_utc"": 1798275540, ""arrive_utc"": 1798280940, ""arrive_after_utc_secs"": null"));
            Assert.IsNull(Arrives(@"""when"": ""now"", ""not_before_utc"": null"));
        }

        [Test]
        public void HoldsBackTheLegHomeFromAMiningSite_AsTheServerCountsIt()
        {
            var frame = RecordedPortServer.Sample("port_passage_site.json");
            var site = Read(frame);
            Assert.AreEqual(frame["passage"].Int("tank_needed_t"), site.TankNeededT);
            Assert.Greater(site.TankNeededT.Value, site.BurnT.Value);
        }

        private void Pass(double ms)
        {
            for (; ms > 0; ms -= 50)
            {
                _trade.Passages.Follow(_server.Client.PortFeeds);
                _server.Pass(50);
            }
        }

        private List<string> Asked => _server.AskedForPassages;

        [Test]
        public void AsksOnceForAPortThatTwoCardsShow_AndTakesThePortsAndTheWaysFromTheServer()
        {
            _trade.Passages.Follow(_server.Client.PortFeeds);
            Assert.AreEqual("The server was asked for the passage.", _trade.Passages.To("ceres").Reason);
            _trade.Passages.To("Ceres");
            Assert.IsNull(_trade.Passages.Ports);
            Pass(300);
            CollectionAssert.AreEquivalent(new[] { $@"{Feed} {{""to"":""ceres""}}", $"{Feed} {{}}" }, Asked);
            Assert.AreEqual(RecordedPortServer.Sample("port_passage.json")["passage"].Int("tank_needed_t"), _trade.Passages.To("ceres").TankNeededT);
            Assert.AreEqual("stickney", _trade.Passages.From);
            CollectionAssert.AreEqual(new[] { "ceres", "isidis" }, _trade.Passages.Ports.Select(port => port.Venue));
            Assert.AreEqual("Kirkwood Depot", _trade.Passages.Ports[0].Via[0].Label);
            Assert.AreEqual("isidis", _trade.Passages.Next(" Isidis"));
            Assert.AreEqual("ceres", _trade.Passages.Next("stickney"));
            Pass(5_000);
            Assert.AreEqual(2, Asked.Count);
        }

        [Test]
        public void ADepartureForThePlan_HasTheFiguresOfThisBerth_OnlyWhenItIsTheNextOne()
        {
            _trade.Passages.Follow(_server.Client.PortFeeds);
            string Said(string line, TacSimSailingPlan plan) => _trade.Passages.Leaving(TacSimDeparting.Of(line), plan.LeavesAtOnce);
            var free = TacSimSailingPlan.Read(HullsFeed.With());
            Assert.IsEmpty(Said("+ship/undock ceres", free), "nothing was answered yet");
            Pass(300);
            var leaves = HullsFeed.Read("running", HullsFeed.Step(1, "", HullsFeed.Depart("isidis"), "stickney"));
            StringAssert.StartsWith("Ceres Freeport: ", Said("+ship/order depart ceres", free));
            StringAssert.Contains("there about", Said("+ship/order depart ceres", HullsFeed.Read("running")));
            foreach (var later in new[] { HullsFeed.Read("paused"), HullsFeed.Read("running", HullsFeed.Step(1, "", HullsFeed.Buy("metals", 2), "stickney")) })
            {
                StringAssert.StartsWith("At her load now: Ceres Freeport: ", Said("+ship/order depart ceres", later));
                StringAssert.DoesNotContain("there about", Said("+ship/order depart ceres", later), "nobody can say when she leaves");
                StringAssert.Contains("there about", Said("+ship/undock ceres", later));
            }
            var second = TacSimDeparting.Of("+ship/order depart ceres");
            second.First = false;
            StringAssert.StartsWith("At her load now: ", _trade.Passages.Leaving(second, free.LeavesAtOnce));
            var old = TacSimSailingPlan.Read(HullsFeed.With().AsOld(0, null));
            Assert.IsEmpty(Said("+ship/order depart ceres", old), "a departure may have been filed since");
            StringAssert.StartsWith("Ceres Freeport: ", Said("+ship/undock ceres", leaves));
            Assert.IsEmpty(Said("+ship/order depart ceres", leaves));
            Assert.IsEmpty(Said("+ship/order depart ceres", new TacSimSailingPlan()), "the plan was not read yet");
            Assert.IsEmpty(Said("+ship/order resume", free));
        }

        /// <summary>The quest said FUEL SHORT for the soonest arrival while the desk said READY TO LEAVE for the one that was picked.</summary>
        [Test]
        public void EveryCardAsksForTheArrivalAndTheWayOfTheSailingDesk_ForThePortThatItIsOn()
        {
            _trade.SelectedDestinationPort = "ceres";
            _trade.Passages.Follow(_server.Client.PortFeeds);
            Assert.IsNull(_trade.Passages.Ports);
            Pass(300);
            Asked.Clear();
            _trade.Passages.Arrive = "+8h";
            _trade.PreferredVia = "kirkwood_depot";
            _trade.Passages.To("Ceres");
            _trade.Passages.To("isidis");
            Pass(300);
            CollectionAssert.AreEquivalent(
                new[] { $@"{Feed} {{""to"":""ceres"",""via"":""kirkwood_depot"",""arrive"":""+8h""}}", $@"{Feed} {{""to"":""isidis""}}" }, Asked);
            Assert.AreEqual("+ship/undock ceres via=kirkwood_depot arrive=+8h", _trade.Passages.Command("+ship/undock", "ceres"));
            Assert.AreEqual("+ship/undock isidis", _trade.Passages.Command("+ship/undock", "isidis"));

            // Another port, and the next voyage, begin with the soonest arrival.
            _trade.SelectedDestinationPort = "isidis";
            Assert.IsNull(_trade.Passages.Arrive);
            _trade.SelectedDestinationPort = "ceres";
            Assert.IsNull(_trade.Passages.Arrive, "the desk was on another port meanwhile");
            _trade.Passages.Arrive = "+8h";
            _trade.ApplyPortTradeFeed(JsonNode.Parse(@"{ ""enabled"": true, ""ship"": { ""hull_id"": ""#77"", ""docked"": false, ""voyage"": { ""destination"": ""Ceres"", ""status"": ""under_way"", ""leg"": 1, ""legs"": 1 } } }"));
            Pass(50);
            Assert.IsNull(_trade.Passages.Arrive);
        }

        [Test]
        public void TheQuestionBeforeSheLeaves_AsksForTheArrivalAndTheFuelOfTheLine()
        {
            _trade.Passages.Follow(_server.Client.PortFeeds);
            _trade.Passages.Leaving(TacSimDeparting.Of("+ship/undock ceres arrive=+8h fuel=30"), null);
            Pass(300);
            CollectionAssert.AreEqual(new[] { $@"{Feed} {{""to"":""ceres"",""arrive"":""+8h"",""fuel"":30}}" }, Asked);
        }

        [Test]
        public void AsksAgainWhenTheShipOrTheMoneyHasChanged_AndNotForAShipThatHasLeft()
        {
            _trade.Passages.Follow(_server.Client.PortFeeds);
            _trade.Passages.To("ceres");
            Pass(300);
            int times = 1;
            foreach (var (section, again) in new[] { ("port.trade/ship", 1), ("port.finance/credit", 0), ("port.fleet/hulls", 1), ("port.trade/balance", 1) })
            {
                _server.Change(section);
                Pass(300);
                Assert.AreEqual(times += again, Asked.Count, section);
            }
            _trade.ApplyPortTradeFeed(JsonNode.Parse(@"{ ""enabled"": true, ""ship"": { ""hull_id"": ""#77"", ""docked"": false,
                ""voyage"": { ""destination"": ""Ceres"", ""status"": ""under_way"", ""leg"": 1, ""legs"": 1 } } }"));
            Assert.IsTrue(_trade.HasActiveVoyage);
            _server.Change("port.trade/ship");
            Pass(300);
            Assert.AreEqual(times, Asked.Count);
        }

        [Test]
        public void WaitsAsLongAsTheServerSays_AndKeepsWhatItHolds()
        {
            _trade.Passages.Follow(_server.Client.PortFeeds);
            _trade.Passages.To("ceres");
            Pass(300);
            var held = _server.Frames[Feed];
            var wait = held.Clone();
            wait["passage"] = JsonNode.Parse("null");
            wait["refused_text"] = JsonNode.FromString("You ask too often.");
            wait["ask_again_utc"] = JsonNode.FromLong(held.Long("now_utc") + 3);
            _server.Frames[Feed] = wait;
            _server.Change("port.trade/ship");
            Pass(300);
            Assert.AreEqual(2, Asked.Count);
            Assert.AreEqual("[READY TO LEAVE]", _trade.Passages.To("ceres").Tag);
            _server.Frames[Feed] = held;
            Pass(2_000);
            Assert.AreEqual(2, Asked.Count);
            Pass(1_500);
            Assert.AreEqual(3, Asked.Count);
        }

        private PortSectionView View => _server.Client.PortFeeds.View(Feed, PortFeedStore.WholeFrame, JsonNode.Parse(@"{ ""to"": ""ceres"" }"));

        private JsonNode ToldToWait(int secs)
        {
            var wait = _server.Frames[Feed].Clone();
            wait["passage"] = JsonNode.Parse("null");
            wait["refused_text"] = JsonNode.FromString("You ask too often.");
            wait["ask_again_utc"] = JsonNode.FromLong(wait.Long("now_utc") + secs);
            return wait;
        }

        private void AnswersWith(JsonNode frame, int latencyMs)
        {
            _server.Frames[Feed] = frame;
            _server.LatencyMs = latencyMs;
        }

        // The three clients have this story and the next two.
        [Test]
        public void ShowsAnOlderAnswer_AfterANewerRequestWasToldToWait_AndSaysThatItIsOld()
        {
            const int Late = 4 * PortFeedStore.GatherMs;
            var passage = _server.Frames[Feed];
            _trade.Passages.Follow(_server.Client.PortFeeds);
            _trade.Passages.To("ceres");
            _server.LatencyMs = Late;
            Pass(PortFeedStore.GatherMs);
            AnswersWith(ToldToWait(5), RecordedPortServer.UsualLatencyMs);
            _server.Change("port.trade/ship");
            Pass(300);
            Assert.AreEqual("You ask too often.", _trade.Passages.To("ceres").Reason);
            Pass(Late);
            Assert.AreEqual("[READY TO LEAVE]", _trade.Passages.To("ceres").Tag);
            Assert.AreEqual((true, (string)null), (View.Old, View.Trouble));
            // It has the number of the newer request still, so a hint for something else asks nothing.
            _server.Change("port.finance/credit");
            Pass(300);
            Assert.AreEqual(2, Asked.Count);
            AnswersWith(passage, RecordedPortServer.UsualLatencyMs);
            Pass(5_000);
            Assert.AreEqual(3, Asked.Count);
            Assert.AreEqual((false, (string)null), (View.Old, View.Trouble));
        }

        [Test]
        public void TakesNoWordToWaitForATrouble_AndNoneAtAllAfterANewerRequest()
        {
            const int Late = 4 * PortFeedStore.GatherMs;
            var passage = _server.Frames[Feed];
            var wait = ToldToWait(600);
            _trade.Passages.Follow(_server.Client.PortFeeds);
            _trade.Passages.To("ceres");
            Pass(300);
            _server.Refusal = "Not now.";
            _trade.Passages.Refresh();
            Pass(300);
            Assert.AreEqual((true, "Not now."), (View.Old, View.Trouble));
            _server.Refusal = null;
            AnswersWith(wait, RecordedPortServer.UsualLatencyMs);
            _trade.Passages.Refresh();
            Pass(300);
            Assert.AreEqual((true, (string)null), (View.Old, View.Trouble));
            _server.Frames[Feed] = passage;
            wait = ToldToWait(1);
            foreach (string refusal in new[] { "Not now.", null })
            {
                _server.Refusal = null;
                AnswersWith(wait, Late);
                _trade.Passages.Refresh();
                Pass(PortFeedStore.GatherMs);
                AnswersWith(passage, RecordedPortServer.UsualLatencyMs);
                _server.Refusal = refusal;
                _trade.Passages.Refresh();
                foreach (int time in new[] { 300, Late })
                {
                    Pass(time);
                    Assert.AreEqual((refusal != null, refusal), (View.Old, View.Trouble));
                }
            }
            Pass(60_000);
            Assert.AreEqual(7, Asked.Count);
        }

        [Test]
        public void ComparesAPassageFromBeforeTheFirstHint_ByTheStartThatItTells()
        {
            _trade.Passages.Follow(_server.Client.PortFeeds);
            _trade.Passages.To("ceres");
            Pass(300);
            // The server was restarted, and the numbers agree.
            _server.StartedUtc += 60;
            foreach (bool old in new[] { true, false })
            {
                _server.Change();
                Assert.AreEqual(old, View.Old);
                Pass(300);
                Assert.AreEqual(2, Asked.Count);
            }
        }

        /// <summary>53a B-336: the port's part of a sale and a duty are in `net_unit_minor`, and only the server knows them.</summary>
        [Test]
        public void WhatASaleBringsIsWhatTheServerSays()
        {
            foreach (var (net, brings) in new[] { (@"""net_unit_minor"": 19200,", 2 * 19_200L), (string.Empty, 2 * 20_000L) })
            {
                var trade = new TacSimTradeAndShipState();
                trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{ ""enabled"": true, ""venue"": ""ceres"",
                    ""listings"": [{{ ""id"": 7, ""side"": ""bid"", ""good"": ""metals"", ""good_label"": ""Metals"", ""available_qty"": 9, ""unit_price_minor"": 20000, {net} ""is_personal"": true, ""funded"": true }}],
                    ""ship"": {{ ""hull_id"": ""#77"", ""docked"": true, ""stowage"": {{ ""cargo_kg"": 2000, ""cargo_limit_kg"": 100000,
                        ""items"": [{{ ""good"": ""metals"", ""label"": ""Metals"", ""qty"": 2, ""avg_cost_minor"": 10000, ""total_cost_minor"": 20000, ""cost_source"": ""purchased"" }}] }} }} }}"));
                Assert.IsTrue(trade.TryComputeBidProfitPreview(trade.Listings[0], 2, out long gross, out long profit, out _, out bool hasBasis));
                Assert.AreEqual((40_000L, true, brings - 20_000L), (gross, hasBasis, profit));
            }
        }

        /// <summary>The loaded ship of 53a B-574: 42 t of fuel, and a voyage to Ceres that takes 59 t.</summary>
        private static JsonNode LoadedShip() => JsonNode.Parse(@"{
            ""enabled"": true, ""venue"": ""stickney"", ""port_name"": ""Stickney Yards"", ""credits_minor"": 2500000,
            ""listings"": [{ ""id"": 42, ""side"": ""ask"", ""good"": ""propellant"", ""good_label"": ""Reaction Mass"", ""available_qty"": 200, ""unit_price_minor"": 4000, ""vendor_name"": ""Yard Fuel"", ""funded"": true }],
            ""ship"": { ""hull_id"": ""#77"", ""hull_name"": ""Lark"", ""docked"": true, ""port"": ""stickney"",
                ""stowage"": { ""cargo_kg"": 45000, ""cargo_limit_kg"": 100000, ""tank_kg"": 42000, ""tank_limit_kg"": 80000, ""stores_days"": 146, ""stores_limit_days"": 180, ""items"": [] } } }");

        /// <summary>The fuel is taken at the clearance, so the empty tank of a ship on her way is not short.</summary>
        [Test]
        public void AShipOnHerWayIsShortOfNothing_AndTheDeskSaysWhenSheArrives()
        {
            PassageFeed.Reset();
            PassageFeed.Need("ceres", 59, 10, 356_451);
            var root = new GameObject("ShipOnHerWay");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState { SelectedDestinationPort = "ceres" };
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(LoadedShip());
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{ ""active"": [{
                    ""key"": ""return_cargo"", ""title"": ""Return Cargo"",
                    ""checkpoints"": [{ ""id"": ""return_to_ceres"", ""title"": ""Return to Ceres Freeport (+ship/plan ceres)"", ""checked"": false }] }] }")));
                hud.OpenTradeAndSailingModal("STICKNEY", openSailingTab: true);
                StringAssert.Contains("[FUEL SHORT]", hud.SailingOutputSnapshot);
                StringAssert.Contains("[FUEL SHORT]", hud.SailingQuestBannerText);
                Assert.IsTrue(hud.IsSailingUndockShown);

                var away = LoadedShip();
                away["venue"] = JsonNode.FromString(string.Empty);
                away["ship"]["docked"] = JsonNode.FromBool(false);
                away["ship"]["berth_state"] = JsonNode.FromString("under_way");
                away["ship"]["stowage"]["tank_kg"] = JsonNode.FromLong(0);
                away["ship"]["voyage"] = JsonNode.Parse(@"{ ""status"": ""under_way"", ""destination"": ""Ceres Freeport"", ""leg"": 1, ""legs"": 1, ""eta_real_seconds"": 21342 }");
                trade.ApplyPortTradeFeed(away);
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Sailing);
                StringAssert.Contains("Under way for Ceres Freeport", hud.SailingOutputSnapshot);
                StringAssert.Contains("arrives in 05:55:4", hud.SailingOutputSnapshot);
                StringAssert.Contains(TacSimPassages.FuelIsSpent, hud.SailingOutputSnapshot);
                StringAssert.Contains("[IN TRANSIT]", hud.SailingQuestBannerText);
                foreach (string words in new[] { hud.SailingOutputSnapshot, hud.SailingQuestBannerText, TacSimQuestJournal.DepartureMarkup(trade, "ceres") })
                {
                    StringAssert.DoesNotContain("SHORT", words);
                    StringAssert.DoesNotContain("before departing", words);
                }
                Assert.IsFalse(hud.IsSailingUndockShown);

                // Bound for another port than the quest's: no card says that she is on her way to the quest's.
                away["ship"]["voyage"]["destination"] = JsonNode.FromString("Aitken Highport");
                trade.ApplyPortTradeFeed(away);
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Sailing);
                Assert.IsTrue(hud.QuestJournal.TryGetQuestPreflightReadinessSummary(hud.QuestJournal.GetTrackedActiveQuest(), out string tracker, out _));
                foreach (string words in new[] { tracker, hud.SailingQuestBannerText, TacSimQuestJournal.DepartureMarkup(trade, "ceres") })
                    StringAssert.Contains("Under way for Aitken Highport", words);
                foreach (string words in new[] { tracker, TacSimQuestJournal.DepartureMarkup(trade, "ceres") })
                    StringAssert.DoesNotContain("Ceres", words);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void EveryCardSays59TonnesOfTheLoadedShip()
        {
            PassageFeed.Reset();
            PassageFeed.Need("ceres", 59, 10, 356_451);
            var root = new GameObject("LoadedShip");
            try
            {
                var sent = new List<string>();
                var hud = root.AddComponent<TacSimHudController>();
                hud.OnCommandSubmitted += sent.Add;
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState { SelectedDestinationPort = "ceres" };
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(LoadedShip());
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{ ""active"": [{
                    ""key"": ""return_cargo"", ""title"": ""Return Cargo"",
                    ""checkpoints"": [{ ""id"": ""return_to_ceres"", ""title"": ""Return to Ceres Freeport (+ship/plan ceres)"", ""checked"": false }] }] }")));

                const string Says = "[FUEL SHORT] Fuel 42/59 t (17 t short) · Provisions 146/10 d";
                Assert.IsTrue(hud.QuestJournal.TryGetQuestPreflightReadinessSummary(hud.QuestJournal.GetTrackedActiveQuest(), out string tracker, out bool stocked));
                StringAssert.StartsWith(Says, tracker);
                Assert.IsFalse(stocked);
                Assert.IsTrue(hud.QuestJournal.TryGetSailingPreflightReadiness(trade, out var strip));
                StringAssert.StartsWith(Says, strip.FormatInlineSummary());
                StringAssert.Contains(Says, TacSimQuestJournal.DepartureMarkup(trade, hud.BoundPort));

                hud.OpenTradeAndSailingModal("STICKNEY", openSailingTab: true);
                StringAssert.Contains(Says, hud.SailingOutputSnapshot);
                Assert.IsFalse(hud.IsSailingUndockInteractable);
                hud.TriggerSailingUndockForTests();
                Assert.IsFalse(sent.Exists(line => line.StartsWith("+ship/undock")));

                hud.SwitchTradeTerminalTab(TradeTerminalTab.Exchange);
                Assert.IsTrue(trade.TryComputeRouteSupplyTopUps(trade.Passages.To("ceres").TankNeededT.Value, 10, "ceres", out var topUp));
                Assert.AreEqual(17, topUp.Fuel.BuyQuantity);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
