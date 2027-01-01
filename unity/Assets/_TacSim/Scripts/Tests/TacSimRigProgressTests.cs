using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>The bar for what a rig does, and the buttons that wait for it. The frames are those of `doing` in `docs/interface/08-panel-feeds.md`.</summary>
    public sealed class TacSimRigProgressTests
    {
        internal const string Cycle = @"{ ""kind"": ""mine"", ""started_ic"": 10000, ""due_ic"": 12400, ""k"": 2, ""cycles"": 4, ""ore"": ""carbon ore"" }";

        private static string Act(string kind, long from = 10_000, long due = 12_400) => $@"{{ ""kind"": ""{kind}"", ""started_ic"": {from}, ""due_ic"": {due} }}";

        internal static JsonNode Status(int slot, string state, string doing, string run = "null", int hull = 411, string plan = "null", string site = "ahuna_port") => JsonNode.Parse(
            $@"{{ ""rig"": {{ ""tv"": {hull * 10 + slot}, ""slot"": {slot}, ""hull"": {hull}, ""state"": ""{state}"",{(state == "bay" ? "" : $@" ""site"": ""{site}"",")} ""run"": {run}, ""doing"": {doing}, ""plan"": {plan} }} }}");

        /// <summary>A charge that nobody told is unknown: not 100, and not that of the rig before.</summary>
        [Test]
        public void AChargeThatNobodyTold_IsUnknown()
        {
            var root = new GameObject("Charge");
            try
            {
                var game = root.AddComponent<TacSimGameCoordinator>();
                game.EnsureSubsystems();
                var surface = game.SurfaceStage;
                surface.EnterSurfaceMode();
                Assert.IsNull(surface.ChargePct);
                void Map(string one, string two) => surface.ApplySiteMapFrame(JsonNode.Parse($@"{{""width"":2,""height"":2,""rows"":["".."",""..""],""site"":{{""site"":""Occator Ridge"",""family"":""strategic"",""addressed"":1,
                    ""grid"":{{""x0"":0,""y0"":0,""span"":2,""cell_cm"":1000}},""hold"":{{""room_t"":80}},""readings"":[],""rigs"":[{{""slot"":1,""cell"":[1,1],""hopper_kg"":0,""hopper_capacity_kg"":6000{one}}},{{""slot"":2,""cell"":null,""hopper_kg"":0,""hopper_capacity_kg"":6000{two}}}]}}}}"));
                Map(@",""charge_pct"":71", @",""charge_pct"":20");
                Assert.AreEqual(((int?)71, (int?)71, (int?)20), (surface.ChargePct, surface.OwnedRigs[0].ChargePct, surface.OwnedRigs[1].ChargePct));
                Assert.IsTrue(surface.OwnedRigs[1].IsLowBattery);
                // The status of a rig has no such key, so the word of the map stands.
                surface.ApplyTvStatusFrame(Status(1, "out", "null"));
                Assert.AreEqual(71, surface.ChargePct);

                Map(string.Empty, string.Empty);
                Assert.IsNull(surface.ChargePct, "a map without the key");
                Map(@",""charge_pct"":71", string.Empty);
                Map(@",""charge_pct"":null", string.Empty);
                Assert.AreEqual(((int?)null, (int?)null, (int?)null), (surface.ChargePct, surface.OwnedRigs[0].ChargePct, surface.OwnedRigs[1].ChargePct));
                Assert.IsFalse(surface.OwnedRigs[1].IsLowBattery || surface.OwnedRigs[1].NeedsAttention);
                game.Hud.Overlays.RefreshSurfaceHud();
                StringAssert.Contains("BATTERY: ?%", string.Join("\n", game.Hud.GetComponentsInChildren<Text>(true).Select(text => text.text)));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        // ---- The words and the time -------------------------------------------------------------------------

        [TestCase("launch", "Going down the ramp")]
        [TestCase("drive", "Driving")]
        [TestCase("scan", "Scanning")]
        [TestCase("sound", "Sounding")]
        [TestCase("recover", "Coming back to the bay")]
        [TestCase("unload", "Unloading into the hold")]
        [TestCase("dump", "Emptying the hopper")]
        [TestCase("polish", "polish")]
        public void EachActHasItsWords(string kind, string words)
        {
            var doing = TacSimRigDoing.Read(Status(1, "out", Act(kind))["rig"]);
            Assert.AreEqual((words, $"{words}, 1:40"), (doing.Words, doing.OnButton(10_000)));
        }

        [TestCase(1, 1, "null", "Mining carbon ore", "Mining")]
        [TestCase(2, 4, "null", "Mining carbon ore, cycle 2 of 4", "Mining")]
        [TestCase(1, 1, @"{ ""blind"": true }", "Coring", "Coring")]
        public void ARunSaysItsOreAndItsCycle(int k, int cycles, string run, string words, string onButton)
        {
            var doing = TacSimRigDoing.Read(Status(1, "out", $@"{{ ""kind"": ""mine"", ""started_ic"": 0, ""due_ic"": 1680, ""k"": {k}, ""cycles"": {cycles}, ""ore"": ""carbon ore"" }}", run)["rig"]);
            Assert.AreEqual((words, $"{onButton}, 1:10", $"Rig 3: {words}, 1:10 left"), (doing.Words, doing.OnButton(0), doing.Line(3, 0)));
        }

        [TestCase(1.0, "0:01 left")]
        [TestCase(69.2, "1:10 left")]
        [TestCase(3599.0, "59:59 left")]
        [TestCase(3600.0, "1 h 00 m left")]
        [TestCase(3900.0, "1 h 05 m left")]
        [TestCase(0.0, "finishing")]
        [TestCase(-4.0, "finishing")]
        public void TheTimeIsRealTime(double seconds, string says) =>
            Assert.AreEqual(says, TacSimRigDoing.Read(Status(1, "out", Act("drive", 0, 240_000))["rig"]).TimeLeft(240_000 - seconds * 24));

        // ---- The clock --------------------------------------------------------------------------------------

        [Test]
        public void TheClockIsRightWithinASecond_AnHourAfterTheLastRoom()
        {
            float was = Time.unscaledTime;
            try
            {
                var clock = new TacSimGameClock();
                Assert.IsNull(clock.Now);
                double game = 5_000_000;
                long server = 1_790_000_000_000;
                void Pass(float seconds) { Time.unscaledTime += seconds; game += seconds * 24; server += (long)(seconds * 1000); }
                double Off() => Math.Abs(clock.Now.Value - game) / 24;
                clock.Read(game, server);
                for (int frame = 0; frame < 3600 * 4; frame++) Pass(0.25f);
                Assert.Less(Off(), 1.0, "it runs at the rate of the game");
                // A frame that waited eight seconds while a scene was loading does not set it back.
                clock.Read(game - 8 * 24, server - 8_000);
                Assert.Less(Off(), 1.0);
                // And after one that came late, the next act that begins puts it right, and so does the next frame.
                clock.Clear();
                clock.Read(game - 8 * 24, server - 8_000);
                Assert.Greater(Off(), 7.0);
                clock.AtLeast(game - 12);
                Assert.Less(Off(), 1.0);
                clock.AtLeast(game - 90_000);
                Assert.Less(Off(), 1.0, "an act that began long ago says nothing of now");
                clock.Read(game, server);
                Assert.Less(Off(), 1.0);
            }
            finally
            {
                Time.unscaledTime = was;
            }
        }

        [TestCase(5)]
        [TestCase(10)]
        [TestCase(29)]
        [TestCase(600)]
        public void AClockThatIsSetBackIsTakenAtOnce_AndALateFrameFromBeforeIsNot(int seconds)
        {
            float was = Time.unscaledTime;
            try
            {
                var clock = new TacSimGameClock();
                const long server = 1_790_000_000_000;
                double game = 5_000_000;
                clock.Read(game, server);
                Time.unscaledTime += 60;
                // The server has started again, and its clock runs on from where it stopped.
                game += (60 - seconds) * 24;
                clock.Read(game, server + 60_000);
                Assert.Less(Math.Abs(clock.Now.Value - game) / 24, 1.0);
                clock.Read(5_000_000 + 24 * 20, server + 20_000);
                Assert.Less(Math.Abs(clock.Now.Value - game) / 24, 1.0, "the map that was sent before");
                // The server says whole seconds, and that alone does not make the time jump.
                clock.Read(game - 24, server + 60_000);
                Assert.Less(Math.Abs(clock.Now.Value - game) / 24, 0.1);
            }
            finally
            {
                Time.unscaledTime = was;
            }
        }

        // ---- What the server refuses --------------------------------------------------------------------------

        [TestCase("launch go", "scan drive mine")]
        [TestCase("launch mind=house go", "scan mine")]
        [TestCase("recover go", "scan drive mine")]
        [TestCase("dump go", "scan mine")]
        [TestCase("unload go", "scan mine")]
        [TestCase("mine carbon 2 go", "scan mine")]
        [TestCase("mine", "scan mine")]
        [TestCase("scan go", "scan sound drive unload")]
        [TestCase("sound quiet go", "scan recover")]
        [TestCase("drive C117 go", "scan mine")]
        [TestCase("drive C117", "scan")]
        [TestCase("tow #42 go", "scan mine")]
        [TestCase("tow #42", "")]
        [TestCase("scrap go", "drive mine")]
        [TestCase("mine stop", "")]
        [TestCase("map", "")]
        [TestCase("plan C117,C118 go", "")]
        [TestCase("plan clear", "")]
        [TestCase("posture guard", "")]
        [TestCase("release go", "")]
        [TestCase("board", "")]
        [TestCase("", "")]
        public void OnlyTheOrdersThatTheServerRefusesWait(string order, string during)
        {
            foreach (string kind in new[] { "scan", "sound", "drive", "mine", "recover", "unload" })
            {
                var rigs = new TacSimRigBoard();
                rigs.ReadRoom(new[] { (1, "out"), (2, "bay") });
                rigs.ReadStatus(Status(1, "out", Act(kind))["rig"]);
                bool refused = rigs.Refuses($"+tv/1 {order}") != null;
                if (during.Split(' ').Contains(kind)) Assert.IsTrue(refused, $"{order} during {kind}");
                else if (during.Length == 0 || (kind == "mine" && order.StartsWith("s") && !order.StartsWith("scrap")) || (kind == "mine" && order == "drive C117")) Assert.IsFalse(refused, $"{order} during {kind}");
                Assert.AreEqual(refused, rigs.Refuses($"+tv/1/{order}") != null);
                Assert.IsNull(rigs.Refuses($"+tv/2 {order}"), "the other rig is free");
                rigs.ReadStatus(Status(1, "out", "null")["rig"]);
                Assert.IsNull(rigs.Refuses($"+tv/1 {order}"));
            }
            Assert.IsNull(new TacSimRigBoard().Refuses("+tv"));
        }

        [TestCase("live", Cycle, "off: Mining, 1:40")]
        [TestCase("live", "null", "off: Working a plan")]
        [TestCase("parking", "null", "off: Working a plan")]
        public void ARigWithALivePlanTakesNoOrderByHand(string plan, string doing, string says)
        {
            var rigs = new TacSimRigBoard();
            rigs.Clock.Read(10_000, 0);
            string Says(string order) => rigs.Refuses($"+tv/1 {order}") is { } rig ? $"off: {rig.OnButton}" : "on";
            rigs.ReadStatus(Status(1, "out", doing, plan: $@"{{ ""state"": ""{plan}"" }}")["rig"]);
            foreach (string order in new[] { "scan go", "sound go", "sound quiet go", "drive C117", "drive C117 go", "mine", "mine stop", "dump go", "unload go" })
                Assert.AreEqual(says, Says(order), order);
            foreach (string order in new[] { "plan clear", "plan show", "tow #42", "map", "" }) Assert.AreEqual("on", Says(order), order);
            Assert.AreEqual(doing == "null" ? "on" : says, Says("recover go"), "from a rig that has left a field");
            var pad = TacSimPadRule.Next(new QuestSurfaceMiningStatus(), rigs, null, "+ship/plan");
            Assert.AreEqual((TacSimPadStep.Wait, rigs.Rigs.Single().Line + "."), (pad.Step, pad.Line));
            // The map says it too, and then the plan has ended.
            string own = doing == "null" ? "on" : says;
            rigs.ReadMap(JsonNode.Parse($@"{{ ""rigs"": [{{ ""slot"": 1, ""act"": null, ""doing"": {doing}, ""plan"": {{ ""state"": ""ended"" }} }}] }}"), 0);
            Assert.AreEqual(("on", "on", "on", own), (Says("scan go"), Says("drive C117"), Says("mine stop"), Says("mine")));
            rigs.ReadMap(JsonNode.Parse($@"{{ ""rigs"": [{{ ""slot"": 1, ""act"": null, ""doing"": {doing}, ""plan"": {{ ""state"": ""{plan}"" }} }}] }}"), 0);
            Assert.AreEqual(says, Says("scan go"));
        }

        // ---- Whose rig it is --------------------------------------------------------------------------------

        [Test]
        public void ARigOfAnotherShipIsNotTheRig1OfThisOne_AndACrewMemberKeepsTheirs()
        {
            var rigs = new TacSimRigBoard();
            string Doing() => string.Join(",", rigs.Rigs.Select(rig => $"{rig.Slot} {rig.Doing?.Kind}"));
            // At a login the server says what each rig does, and then in which room the player is.
            rigs.ReadStatus(Status(1, "out", Act("scan"))["rig"]);
            rigs.ReadStatus(Status(2, "out", Cycle, hull: 412)["rig"]);
            Assert.AreEqual("1 scan,2 mine", Doing());
            rigs.ReadRoom(new[] { (1, "out"), (2, "bay") }, "#411");
            Assert.AreEqual("1 scan,2 ", Doing());
            rigs.ReadStatus(Status(1, "out", Cycle, hull: 412)["rig"]);
            Assert.AreEqual("1 scan,2 ", Doing(), "the ship where the player is not");
            // The room tells a crew member nothing of the rigs, and the server still tells them what theirs does.
            rigs.ReadRoom(null, "#411");
            Assert.AreEqual(("1 scan", false), (Doing(), rigs.IsKnown));
            rigs.ReadRoom(null, "#412");
            Assert.AreEqual("1 mine,2 mine", Doing(), "what was heard of the other ship before");
            rigs.ReadStatus(Status(1, "out", Act("scan"), hull: 412)["rig"]);
            rigs.ReadRoom(null);
            Assert.AreEqual(string.Empty, Doing(), "ashore");
            rigs.ReadRoom(null, "#412");
            Assert.AreEqual("1 scan,2 mine", Doing(), "aboard again");
            rigs.Clear();
            rigs.ReadRoom(null, "#412");
            Assert.AreEqual(string.Empty, Doing(), "another session");
        }

        [Test]
        public void TheRig1OfTwoShips_BothHeardBeforeTheFirstRoom()
        {
            var rigs = new TacSimRigBoard();
            rigs.ReadStatus(Status(1, "out", Cycle)["rig"]);
            rigs.ReadStatus(Status(1, "bay", "null", hull: 412)["rig"]);
            rigs.ReadRoom(new[] { (1, "out") }, "#411");
            var rig = rigs.Rigs.Single();
            Assert.AreEqual(("mine", "out", string.Empty), (rig.Doing?.Kind, rig.State, rig.LastAct));
        }

        [Test]
        public void AnOlderServerStillSaysWhatARigDoes_AndHasNoBar()
        {
            var rigs = new TacSimRigBoard();
            rigs.ReadRoom(new[] { (1, "out") });
            rigs.ReadMap(JsonNode.Parse(@"{ ""rigs"": [{ ""slot"": 1, ""act"": { ""kind"": ""sound"", ""due_ic"": 900 }, ""run"": null }] }"), 0);
            var doing = rigs.Rigs.Single().Doing;
            Assert.AreEqual(("Sounding, finishing", (long?)null), (doing.OnButton(900), doing.StartedIc));
            // With `doing`, the run of older clients counts no more.
            rigs.ReadMap(JsonNode.Parse(@"{ ""rigs"": [{ ""slot"": 1, ""act"": null, ""run"": { ""due_ic"": 900 }, ""doing"": null }] }"), 0);
            Assert.IsNull(rigs.Rigs.Single().Doing);
        }

        /// <summary>The captain leases the rig, and a hired pilot works it. Only the map tells the captain, and it tells no end.</summary>
        [Test]
        public void ARigThatSomebodyElseWorksIsBusy_WithoutABar_UntilItIsDue()
        {
            float was = Time.unscaledTime;
            try
            {
                var rigs = new TacSimRigBoard();
                rigs.Clock.Read(300, 0);
                rigs.ReadRoom(new[] { (1, "out") });
                rigs.ReadMap(JsonNode.Parse(@"{ ""rigs"": [{ ""slot"": 1, ""act"": { ""kind"": ""scan"", ""due_ic"": 900 }, ""run"": null, ""doing"": null }] }"), 0);
                var rig = rigs.Rigs.Single();
                Assert.AreEqual((true, "Scanning, 0:25", (long?)null), (rig.AtWork, rigs.Refuses("+tv/1 recover go")?.OnButton, rig.Doing.StartedIc));
                var quest = new QuestSurfaceMiningStatus();
                TacSimPadStep Next() => TacSimPadRule.Next(quest, rigs, null, "+ship/plan").Step;
                Assert.AreEqual(TacSimPadStep.Wait, Next());
                Time.unscaledTime += 26;
                Assert.AreEqual((false, true, TacSimPadStep.Scan), (rig.AtWork, rigs.Refuses("+tv/1 recover go") == null, Next()));
            }
            finally
            {
                Time.unscaledTime = was;
            }
        }

        [Test]
        public void TheFramesOfTwoRigsThatWaitTogetherAreBothRead()
        {
            string Key(int slot, int hull = 411) => MushWsClient.TryGetReplaceableTelemetryKey(MushProtocol.ParseEnvelope(
                $@"{{""seq"":0,""ts"":1,""t"":""panel"",""d"":{{""feed"":""tv.status"",""kind"":""keyframe"",""data"":{Status(slot, "out", "null", hull: hull).ToJson()}}}}}"), out string key) ? key : null;
            Assert.AreEqual(Key(1), Key(1), "only the newest of one rig counts");
            Assert.AreNotEqual(Key(1), Key(2));
            Assert.AreNotEqual(Key(1), Key(1, 412), "each ship has a rig 1");
        }
    }

#if !UNITY_5_3_OR_NEWER
    /// <summary>The same in a whole client, against the recorded server.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private string Bars => _coord.Hud.RigProgress.Snapshot;

        /// <summary>The clock runs on, and the client draws a frame.</summary>
        private void After(float seconds)
        {
            Time.unscaledTime += seconds;
            _coord.Hud.RigProgress.Step();
        }

        private void RigSays(int slot, string state, string doing, string run = "null")
        {
            _server.Panel("tv.status", "keyframe", TacSimRigProgressTests.Status(slot, state, doing, run));
            _server.Client.PumpMainThread();
            After(0f);
        }

        private void OnThePadWithTwoRigs()
        {
            OpenClient();
            Aboard("bay", "pad", rigs: @"[{ ""slot"": 1, ""state"": ""out"" }, { ""slot"": 2, ""state"": ""bay"" }]");
            Trade.Rigs.Clock.Clear();
            Trade.Rigs.Clock.Read(10_000, 0);
        }

        private const string Unloads = @"{ ""kind"": ""unload"", ""started_ic"": 10600, ""due_ic"": 11200 }";

        [Test]
        public void ACradleOfTheBayHoldsOnlyARigThatIsThere()
        {
            OpenClient();
            string Shown() => string.Join(" ", _coord.ShipInterior.GetComponentsInChildren<Transform>(true).Where(part => part.name.StartsWith("Rover_RIG") && part.gameObject.activeSelf).Select(part => part.name.Substring(6)));
            Aboard("bay", "pad", rigs: "[]");
            Assert.AreEqual("", Shown(), "nobody flies out in the belief that there is one");
            Aboard("bay", "pad");
            Assert.AreEqual("RIG 1", Shown());
            RigSays(1, "out", TacSimRigProgressTests.Cycle);
            Assert.AreEqual("", Shown());
            RigSays(1, "bay", "null");
            Assert.AreEqual("RIG 1", Shown());
        }

        [Test]
        public void WhoWalksToAnotherDeckStaysThere_UntilTheNextOrderToARig()
        {
            OnThePadWithTwoRigs();
            void Map() => _server.Reply(99, JsonNode.Parse($@"{{ ""t"": ""panel"", ""d"": {{ ""feed"": ""site.map"", ""kind"": ""keyframe"", ""data"": {TacSimEditModeTests.ReadRustFixtureJson("site_map_512_drive.json")} }} }}"));
            void MapComes() { Map(); _server.Client.PumpMainThread(); }
            MapComes();
            Assert.IsTrue(_coord.SurfaceStage.IsExcursionActive, "the rig is out, and nobody has walked away");
            Aboard("bridge", "pad", rigs: @"[{ ""slot"": 1, ""state"": ""out"" }, { ""slot"": 2, ""state"": ""bay"" }]");
            Assert.IsFalse(_coord.SurfaceStage.IsExcursionActive);
            RigSays(1, "out", TacSimRigProgressTests.Cycle);
            MapComes();
            Assert.IsFalse(_coord.SurfaceStage.IsExcursionActive, "a frame does not take the player from the bridge");
            _coord.ExecutePlayerCommand("+tv/1 scan go");
            MapComes();
            Assert.IsTrue(_coord.SurfaceStage.IsExcursionActive, "their own order does");
        }

        [Test]
        public void EachRigThatWorksHasABar_ThatFillsByItself_OnEveryDeck()
        {
            float was = Time.unscaledTime;
            try
            {
                OnThePadWithTwoRigs();
                After(0f);
                Assert.IsEmpty(Bars, "nothing is done");
                RigSays(1, "out", TacSimRigProgressTests.Cycle);
                Assert.AreEqual("Rig 1: Mining carbon ore, cycle 2 of 4 | 1:40 left | 0.00", Bars);
                After(25f);
                Assert.AreEqual("Rig 1: Mining carbon ore, cycle 2 of 4 | 1:15 left | 0.25", Bars, "without a frame");
                RigSays(2, "bay", Unloads);
                Assert.AreEqual("Rig 1: Mining carbon ore, cycle 2 of 4 | 1:15 left | 0.25\nRig 2: Unloading into the hold | 0:25 left | 0.00", Bars);
                foreach (string deck in new[] { "airlock", "hold", "bridge", "crew", "passage", "engineering", "bay" })
                {
                    Aboard(deck, "pad", rigs: @"[{ ""slot"": 1, ""state"": ""out"" }, { ""slot"": 2, ""state"": ""bay"" }]");
                    After(0f);
                    Assert.AreEqual(2, Bars.Split('\n').Length, deck);
                }
                // The end is there before the server has seen it.
                After(27f);
                StringAssert.EndsWith("Rig 2: Unloading into the hold | finishing | 1.00", Bars);
                After(4f);
                StringAssert.EndsWith("Rig 2: Unloading into the hold | finishing | 1.00", Bars);
                RigSays(2, "bay", "null");
                Assert.AreEqual("Rig 1: Mining carbon ore, cycle 2 of 4 | 0:44 left | 0.56", Bars);
                // A clock that is set back does not empty the bar, and the next cycle does.
                Trade.Rigs.Clock.Clear();
                Trade.Rigs.Clock.Read(10_100, 0);
                After(0f);
                StringAssert.EndsWith("| 0.56", Bars);
                RigSays(1, "out", @"{ ""kind"": ""mine"", ""started_ic"": 12400, ""due_ic"": 14800, ""k"": 3, ""cycles"": 4, ""ore"": ""carbon ore"" }");
                Assert.AreEqual("Rig 1: Mining carbon ore, cycle 3 of 4 | 1:40 left | 0.00", Bars);
                _coord.Hud.DisplayOptions.SetHudDensityPreset(TacSimHudDensityPreset.Cinematic, save: false);
                After(0f);
                Assert.IsEmpty(Bars, "the clean view");
                _coord.Hud.DisplayOptions.SetHudDensityPreset(TacSimHudDensityPreset.Standard, save: false);
                After(0f);
                Assert.IsNotEmpty(Bars);
                Trade.StandAshore();
                After(0f);
                Assert.IsEmpty(Bars);
            }
            finally
            {
                Time.unscaledTime = was;
            }
        }

        [Test]
        public void AfterARestartOfTheServerTheRoomSetsTheClock()
        {
            float was = Time.unscaledTime;
            try
            {
                OpenClient();
                Trade.Rigs.Clock.Clear();
                void Room(long ic, long sentMs)
                {
                    _server.Deliver("room", $@"{{ ""id"": ""#501"", ""name"": ""bay"", ""ambient"": {{ ""ic_time"": {{ ""unix"": {ic} }} }} }}", sentMs);
                    _server.Client.PumpMainThread();
                }
                Room(10_000, 1_790_000_000_000);
                Time.unscaledTime += 100;
                Room(10_000 + 80 * 24, 1_790_000_100_000);
                Assert.AreEqual(10_000 + 80 * 24, Trade.Rigs.Clock.Now.Value, 1.0, "it stood still for twenty seconds");
                // The answer to a request says the time too.
                Time.unscaledTime += 100;
                _server.Deliver("reply", $@"{{ ""id"": 99, ""event"": {{ ""t"": ""panel"", ""d"": {{ ""feed"": ""site.map"", ""kind"": ""keyframe"", ""data"": {{ ""site"": {{ ""clock"": {{ ""now_ic"": {10_000 + 160 * 24} }}, ""rigs"": [] }} }} }} }} }}", 1_790_000_200_000);
                _server.Client.PumpMainThread();
                Assert.AreEqual(10_000 + 160 * 24, Trade.Rigs.Clock.Now.Value, 1.0);
            }
            finally
            {
                Time.unscaledTime = was;
            }
        }

        private Button Surface(string name) => _coord.Hud.GetComponentsInChildren<Button>(true).First(one => one.name == name);
        private static string Says(Button button) => (button.interactable ? string.Empty : "off: ") + button.GetComponentInChildren<Text>(true).text;

        private void SurfaceMap(string rig, int hopper = 0) => _server.Panel("site.map", "keyframe", JsonNode.Parse($@"{{ ""width"": 8, ""height"": 8, ""rows"": [""8."",""8."",""8."",""8."",""8."",""8."",""8."",""8.""], ""you"": [3, 3],
            ""site"": {{ ""site"": ""Ahuna Flank"", ""addressed"": 1, ""readings"": [], ""rigs"": [{{ ""slot"": 1, ""mark"": ""#1"", ""cell"": [3, 3], ""charge_pct"": 90,
            ""hopper_kg"": {hopper}, ""hopper_capacity_kg"": 12000, ""act"": null, {rig} }}] }} }}"));

        [Test]
        public void TheButtonsOnTheGroundWaitWhileTheRigWorks_ButForWhatTheServerTakes()
        {
            float was = Time.unscaledTime;
            try
            {
                OnThePadWithTwoRigs();
                string run = @"""run"": { ""k"": 2, ""cycles"": 4, ""text"": ""drilling"" }, ""doing"": " + TacSimRigProgressTests.Cycle;
                SurfaceMap(run);
                RigSays(1, "out", TacSimRigProgressTests.Cycle);
                Assert.IsTrue(_coord.SurfaceStage.IsExcursionActive);
                After(1f);
                foreach (string name in new[] { "CORE / DRILL", "UNLOAD HOPPER", "RECOVER RAMP", "RETURN TO BAY", "4. DRILL", "5. RECOVER", "3. DRIVE" })
                    Assert.AreEqual("off: Mining, 1:39", Says(Surface($"Btn_{name}")), name);
                foreach (string name in new[] { "SCAN 9 FIELDS", "SOUND POCKETS", "QUIET SND", "PLAN" })
                    Assert.AreEqual(name, Says(Surface($"Btn_{name}")));
                Assert.IsTrue(_coord.Hud.Overlays.IsSurfaceStopRunInteractable, "the run can be stopped");
                // The card is drawn again meanwhile, and the button still says what the rig does.
                _coord.Hud.Overlays.RefreshSurfaceHud();
                After(0f);
                Assert.AreEqual("off: Mining, 1:39", Says(Surface("Btn_CORE / DRILL")));
                _sent.Clear();
                for (int key = 2; key < 8; key++) if (key != 3 && key != 6) _coord.Hud.Overlays.TriggerSurfaceActionSlot(key);
                CollectionAssert.IsEmpty(_sent, "the keys press the same buttons");

                // A scan from the drilling rig: nothing else goes until it is done.
                RigSays(1, "out", @"{ ""kind"": ""scan"", ""started_ic"": 10024, ""due_ic"": 10624 }", @"{ ""k"": 2 }");
                foreach (string name in new[] { "SCAN 9 FIELDS", "SOUND POCKETS", "CORE / DRILL", "QUIET SND" })
                    Assert.AreEqual("off: Scanning, 0:25", Says(Surface($"Btn_{name}")), name);
                Assert.IsTrue(_coord.Hud.Overlays.IsSurfaceStopRunInteractable);

                // A plan works the rig: it is cleared first, and that also stops the run.
                const string plan = @"{ ""state"": ""live"", ""step"": 1, ""steps"": 2, ""text"": ""Plan 1"" }";
                SurfaceMap(run + $@", ""plan"": {plan}");
                _server.Panel("tv.status", "keyframe", TacSimRigProgressTests.Status(1, "out", TacSimRigProgressTests.Cycle, plan: plan));
                _server.Client.PumpMainThread();
                After(0f);
                foreach (string name in new[] { "Btn_SCAN 9 FIELDS", "Btn_SOUND POCKETS", "Btn_QUIET SND", "SurfaceStopRunBtn" })
                    Assert.AreEqual("off: Mining, 1:39", Says(Surface(name)), name);
                Assert.IsTrue(Surface("SurfaceAutoPlanBtn").interactable);

                // It is done, and the hopper is full.
                SurfaceMap(@"""run"": null, ""doing"": null", hopper: 12000);
                RigSays(1, "out", "null");
                Assert.AreEqual("SCAN 9 FIELDS", Says(Surface("Btn_SCAN 9 FIELDS")));
                Assert.AreEqual("RECOVER RAMP", Says(Surface("Btn_RECOVER RAMP")));
                Assert.AreEqual("off: CORE / DRILL", Says(Surface("Btn_CORE / DRILL")), "it is off for a reason of its own");
            }
            finally
            {
                Time.unscaledTime = was;
            }
        }

        [Test]
        public void AFieldThatIsOpenHereIsSaidOnTheCard_AndTheButtonsWaitUntilItSettles()
        {
            const string line = "Field 1 is being fought on Ahuna Flank. Surface work there waits until it settles.";
            void Open(string at)
            {
                _server.Frames["port.operations"]["open_fields"]["rows"] = JsonNode.Parse($@"[{{ ""ordinal"": 1, ""site"": ""x"", ""port_name"": ""{at}"" }}]");
                _server.Change("port.operations/open_fields");
                Follow();
                // The answer is read in the next frame.
                Follow();
            }
            bool CardSays() => _coord.Hud.GetComponentsInChildren<Text>(true).Any(text => text.text.Contains(line));
            _server.Frames["port.operations"]["aboard_docked_port_name"] = JsonNode.FromString("Ahuna Flank");
            OnThePadWithTwoRigs();
            Open("Occator Rim");
            SurfaceMap(@"""run"": null, ""doing"": null");
            RigSays(1, "out", "null");
            Follow();
            Assert.AreEqual((false, "CORE / DRILL"), (CardSays(), Says(Surface("Btn_CORE / DRILL"))));

            Open("Ahuna Flank");
            Assert.IsTrue(CardSays());
            foreach (string name in new[] { "SCAN 9 FIELDS", "SOUND POCKETS", "CORE / DRILL", "UNLOAD HOPPER", "3. DRIVE" })
                Assert.AreEqual("off: Field 1 is open", Says(Surface($"Btn_{name}")), name);
            Assert.AreEqual("RECOVER RAMP", Says(Surface("Btn_RECOVER RAMP")), "a rig that has left the field comes home");
            Assert.AreEqual(line, _coord.Hud.RigProgress.WhyNot("+tv/1 drive 4,5 go"));

            Open("Occator Rim");
            Assert.AreEqual((false, "CORE / DRILL"), (CardSays(), Says(Surface("Btn_CORE / DRILL"))));
        }

        [Test]
        public void APressOrAClickForABusyRigSaysWhatItDoes_AndATypedOrderGoesToTheServer()
        {
            float was = Time.unscaledTime;
            try
            {
                OnThePadWithTwoRigs();
                _server.Client.ConnectToRecordedServer();
                SurfaceMap(@"""run"": null, ""doing"": null");
                RigSays(1, "out", @"{ ""kind"": ""drive"", ""started_ic"": 10000, ""due_ic"": 12400 }");
                var click = typeof(TacSim.Surface.SurfaceMiningController).GetField("OnTerrainCellDriveClicked", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                void Drive() => ((Action<int, int>)click.GetValue(_coord.SurfaceStage))(4, 5);
                List<string> Sent()
                {
                    _server.Pass(0);
                    var sent = _server.Commands.Where(command => command.StartsWith("+tv")).ToList();
                    _server.Commands.Clear();
                    return sent;
                }
                Sent();
                var callouts = _coord.Hud.FloatingCallouts;
                Drive();
                Assert.AreEqual("Rig 1: Driving, 1:40 left", callouts.LastShownText);
                callouts.ResetSessionState();
                Drive();
                Assert.IsEmpty(callouts.LastShownText, "a key that is held down says it once");
                Assert.IsFalse(_coord.Hud.Overlays.TriggerSurfaceActionSlot(5));
                CollectionAssert.IsEmpty(Sent());

                _coord.Hud.ChatInputForTests.text = "+tv/1 recover go";
                typeof(TacSimHudController).GetMethod("SubmitChatInput", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(_coord.Hud, null);
                CollectionAssert.AreEqual(new[] { "+tv/1 recover go" }, Sent(), "the server answers what a player types");

                RigSays(1, "out", "null");
                Drive();
                CollectionAssert.AreEqual(new[] { "+tv/1 drive 4,5 go" }, Sent());
            }
            finally
            {
                Time.unscaledTime = was;
            }
        }

        [Test]
        public void TheWindowsAboardWaitForTheRigToo()
        {
            float was = Time.unscaledTime;
            try
            {
                OpenClient();
                Aboard("bay", "pad");
                Trade.Rigs.Clock.Clear();
                Trade.Rigs.Clock.Read(10_000, 0);
                var journal = _coord.Hud.QuestJournal;
                journal.ApplyQuestsPanel(TacSimPreflightAndPadTests.PanelOf(TacSimPreflightAndPadTests.Mining, 0));
                OpenVehicleBay();
                bool IsOn(string label) => _coord.Hud.DetailModalButton(label).interactable;
                const string launch = "Launch down the stern ramp", scan = "Launch and Scan";
                Assert.AreEqual((true, true), (IsOn(launch), IsOn(scan)));
                RigSays(1, "bay", @"{ ""kind"": ""scan"", ""started_ic"": 10000, ""due_ic"": 10900 }");
                _coord.Hud.Talks.Panel.Redraw();
                Assert.AreEqual((false, true), (IsOn(launch), _coord.Hud.DetailModalButton(scan) == null), "the quest waits for the rig, too");
                StringAssert.Contains(_coord.Hud.RigProgress.WhyNot("+tv/1 scan go"), _coord.Hud.DetailModalBodySnapshot);
                int slot = Enumerable.Range(0, _coord.Hud.QuickActionSlotCount).Single(at => _coord.Hud.GetQuickActionLabelForTests(at) == "Scanning, 0:38");
                _sent.Clear();
                Assert.IsFalse(_coord.Hud.TriggerQuickActionSlot(slot), "the bar of the bay");
                CollectionAssert.IsEmpty(_sent);
                RigSays(1, "out", "null");
                _coord.Hud.Talks.Panel.Redraw();
                Assert.IsTrue(IsOn(launch));

                // The ore is mined, and the rig is on its way in.
                ShipSays("on a pad");
                _server.Change("port.trade/ship");
                Follow();
                journal.ApplyQuestsPanel(TacSimPreflightAndPadTests.PanelOf(TacSimPreflightAndPadTests.Mining, 3));
                Assert.IsTrue(journal.OpenQuestDialogByKey(journal.LatestPanel.Active[0].Key));
                After(1f);
                Assert.AreEqual("Recover rig", Says(journal.QuestPanel.ButtonOf("Recover rig")));
                RigSays(1, "out", @"{ ""kind"": ""recover"", ""started_ic"": 10024, ""due_ic"": 10504 }");
                journal.QuestPanel.Redraw();
                Assert.AreEqual("off: Recover rig", Says(journal.QuestPanel.ButtonOf("Recover rig")));
                StringAssert.Contains("0:20", journal.DialogBodySnapshot, "why it is off");
                After(1f);
                journal.QuestPanel.Redraw();
                StringAssert.Contains("0:19", journal.DialogBodySnapshot, "the time runs");
                journal.TriggerPrimaryDialogAction();
                CollectionAssert.DoesNotContain(_sent, "+tv/1 recover go");
            }
            finally
            {
                Time.unscaledTime = was;
            }
        }

        [Test]
        public void TheEndOfAnActIsSaidOnce()
        {
            OnThePadWithTwoRigs();
            SurfaceMap(@"""run"": null, ""doing"": null");
            const string line = "Rig 1 arrives at C117.";
            var status = TacSimRigProgressTests.Status(1, "out", "null");
            status["rig"]["log"] = JsonNode.Parse($@"[{{ ""at_ic"": 1, ""text"": ""{line}"" }}]");
            _server.Panel("tv.status", "keyframe", status);
            _server.Client.PumpMainThread();
            _coord.SimulateServerSystemLineForTests(line);
            Assert.AreEqual(1, _coord.Hud.GetRecentCommsLogLines(50).Count(said => said.Contains(line)));
            Assert.AreEqual(line, _coord.SurfaceStage.StatusSummaryLine, "the card of the quarry says it");
        }
    }
#endif

    /// <summary>Where the bars stand on the smallest screen.</summary>
    [TestFixture]
    internal sealed class TacSimRigProgressPlaceTests
    {
        [Test]
        public void FourBarsCoverNothing_OnADeckAndOnTheGround_AndAtTheHelmThePanelHasThem()
        {
            using var stage = new ScreenStage(ScreenPictures.All.First(one => one.Id == "rig-progress"));
            stage.Pass(ScreenStage.SettleMs);
            ScreenPictures.TwoRigsAtWork(stage);
            for (int slot = 3; slot <= 4; slot++) stage.Push("tv.status", TacSimRigProgressTests.Status(slot, "out", TacSimRigProgressTests.Cycle, hull: 200));
            var room = stage.Hud.Room;
            RectTransform Part(string name) => stage.Hud.GetComponentsInChildren<RectTransform>(true).FirstOrDefault(one => one.name == name && one.gameObject.activeInHierarchy);
            Rect? first = null;
            void Check(string where)
            {
                stage.Pass(ScreenStage.SettleMs);
                Assert.AreEqual(TacSimRigProgress.MostRigs, stage.Hud.RigProgress.Snapshot.Split('\n').Length, $"{where}: {stage.Hud.RigProgress.Snapshot}");
                foreach (var screen in new[] { new Vector2(1280f, 720f), new Vector2(1920f, 1080f) })
                {
                    room.Arrange(screen, false);
                    var bars = room.Place(room.Named(TacSimRigProgress.PanelName), screen);
                    Assert.AreEqual(first ??= bars, bars, "it stays in one place");
                    foreach (string name in TacSimWindowRoom.PartNames.Concat(TacSimWindowRoom.RightCards).Concat(new[] { "SurfaceRoverActions" }).Except(new[] { TacSimRigProgress.PanelName }))
                        if (Part(name) is { } part) Assert.IsFalse(bars.Overlaps(room.Place(part, screen)), $"{name} {where} at {screen.x}");
                }
            }
            Check("on a deck");
            stage.Game.ExecutePlayerCommand("seat:helm");
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual((TacSimActiveStage.ShipHelmSeated, TacSimHelmBoard.Pad), (stage.Game.ActiveStage, stage.Hud.HelmState.Board));
            Assert.IsNull(Part(TacSimRigProgress.PanelName), "the panel of the helm has a row for each of them");
            for (int slot = 1; slot <= TacSimRigProgress.MostRigs; slot++) StringAssert.Contains($"Rig {slot}: ", stage.Hud.Helm.Words);
            stage.OnSite(OnTheGround(), OnTheGround());
            // The question for the map of the last rig that reported goes out.
            ScreenStage.AMoment();
            stage.Pass(ScreenStage.SettleMs);
            stage.Push("site.map", OnTheGround());
            Check("on the ground");
            Assert.AreEqual(TacSimActiveStage.PlanetarySurface, stage.Game.ActiveStage);
        }

        private static JsonNode OnTheGround()
        {
            var map = ScreenStage.AroundTheRig("site/site_map.json");
            map["site"]["rigs"][0]["doing"] = JsonNode.Parse(TacSimRigProgressTests.Cycle);
            return map;
        }
    }
}
