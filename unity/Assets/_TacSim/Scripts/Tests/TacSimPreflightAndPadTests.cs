using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.Surface;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>
    /// The fit-out before the first flight, and the work of the rig on a landing pad, by the words of the shipped pack.
    /// </summary>
    public sealed class TacSimPreflightAndPadTests
    {
        private const string Pack = "tacsim.quests.guided_onboarding";
        internal const string FitOut = "quest.guide_08_preflight";
        internal const string Mining = "quest.guide_06_surface_mining";
        private static readonly string[] Decks = { "airlock", "hold", "bay", "bridge", "crew", "passage", "engineering" };

        private GameObject _root;
        private TacSimHudController _hud;
        private TacSimTradeAndShipState _trade;
        private SurfaceMiningController _surface;
        private readonly List<string> _sent = new List<string>();

        private TacSimQuestJournal Journal => _hud.QuestJournal;
        private MushActiveQuest Quest => Journal.LatestPanel.Active[0];

        [SetUp]
        public void Open()
        {
            _sent.Clear();
            _root = new GameObject("PreflightAndPad");
            _hud = _root.AddComponent<TacSimHudController>();
            _hud.BuildHud();
            _hud.ShowLoginOverlay(false);
            _hud.OnCommandSubmitted += _sent.Add;
            Journal.OnCommandRequested += _sent.Add;
            _trade = new TacSimTradeAndShipState();
            _hud.BindTradeState(_trade);
            _surface = new GameObject("Surface").AddComponent<SurfaceMiningController>();
            _surface.transform.SetParent(_root.transform);
            Journal.BindSurface(_surface);
        }

        [TearDown]
        public void Close()
        {
            Journal.ObserveRoomRigs(null);
            Object.DestroyImmediate(_root);
        }

        /// <summary>A quest of the shipped pack as the feed sends it, with so many of its steps met.</summary>
        /// <param name="old">As a server without `objective` sends it.</param>
        internal static MushQuestsPanel PanelOf(string entry, int met, bool old = false)
        {
            var pack = JsonNode.Parse(File.ReadAllText(TacSimDeadControlTests.RepoPath("crates/tacsim/content/quests/guided_onboarding.json")));
            var def = pack["entries"][entry]["def"];
            var quest = JsonNode.NewObject();
            foreach (string key in new[] { "title", "introduction", "category", "checkpoints" }) quest[key] = def[key].Clone();
            quest["key"] = JsonNode.FromString($"{Pack}/{entry}");
            var steps = quest["checkpoints"].AsArray();
            for (int i = 0; i < steps.Count; i++)
            {
                steps[i]["live_ready"] = JsonNode.FromBool(i < met);
                if (old) steps[i]["objective"] = JsonNode.Null;
            }
            // The server names the room of the first step that is not met, and after the last one the room to turn it in.
            quest["next_room_entry"] = JsonNode.FromString(met < steps.Count ? steps[met].Str("room_entry") : "room.c07_exchange");
            quest["ready_to_finish"] = JsonNode.FromBool(met == steps.Count);
            var panel = JsonNode.Parse(@"{ ""schema"": 1, ""available"": [], ""completed"": [], ""active"": [] }");
            panel["active"].AsArray().Add(quest);
            return MushProtocol.ParseQuestsPanel(panel);
        }

        private void Ship(string berth, string port, int stores = 0, int tank = 0, string voyage = "null") => _trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
            ""enabled"": true, ""venue"": """", ""aboard_docked_port"": ""{port}"", ""listings"": [], ""ship"": {{ ""hull_id"": ""#411"", ""unit"": ""tacsim.unit.dray_p"",
            ""docked"": {(berth == "under_way" ? "false" : "true")}, ""berth_state"": ""{berth}"", ""port"": ""{port}"", ""voyage"": {voyage},
            ""stowage"": {{ ""cargo_kg"": 0, ""cargo_limit_kg"": 86000, ""tank_kg"": {tank * 1000}, ""tank_limit_kg"": 80000, ""stores_days"": {stores}, ""stores_limit_days"": 120, ""items"": [] }} }} }}"));

        private void OnThePad(params (int Slot, string State)[] rigs)
        {
            _trade.StandAboard("#411", docked: true, settledPad: true, port: "ahuna_port");
            Ship("settled", "ahuna_port", stores: 9, tank: 4);
            Journal.ObserveRoomRigs(rigs);
        }

        private void Status(string state, string act = "null", int slot = 1) =>
            Journal.ObserveRigStatus(JsonNode.Parse($@"{{ ""rig"": {{ ""slot"": {slot}, ""state"": ""{state}"", ""act"": {act} }} }}"));

        /// <summary>The map around the rig, as the server answers for an ore. Each reading is `target grade metres`, nearest first.</summary>
        private void Map(string family, params string[] readings)
        {
            _surface.SetQuestMiningTarget("carbon_ore", "carbon");
            string rows = string.Join(",", readings.Select(reading => reading.Split(' ')).OrderBy(word => int.Parse(word[2])).Select(word =>
                $@"{{ ""target"": ""{word[0]}"", ""grade"": ""{word[1]}"", ""grade_low"": ""{word[1]}"", ""family"": ""{family}"", ""m"": {word[2]}, ""cell"": [100, 100] }}"));
            _surface.TakeQuestReadings(JsonNode.Parse($@"{{ ""you"": null, ""site"": {{ ""view"": ""drive"", ""addressed"": 1, ""family_word"": ""{family}"", ""readings"": [{rows}] }} }}"));
        }

        private string Destination => Journal.TryGetActiveDestinationPort(out var port) ? port.PortId : null;

        /// <summary>Every button of the action bar on every deck and at the helm: what they say, and what they send.</summary>
        private List<string> EveryButtonAboard()
        {
            var labels = new List<string>();
            foreach (string deck in Decks)
            {
                _hud.RefreshContextualQuickActions($"interior:{deck}", false);
                for (int slot = 0; slot < _hud.QuickActionSlotCount; slot++) labels.Add(_hud.GetQuickActionLabelForTests(slot));
                for (int slot = 0; slot < _hud.QuickActionSlotCount; slot++) _hud.TriggerQuickActionSlot(slot);
            }
            return labels;
        }

        // ---- The fit-out ----------------------------------------------------------------------------------

        [TestCase(0, "Buy License", "+license/buy", "room.c07_exchange")]
        [TestCase(1, "Lease Rig", "+tv/lease", "room.c07_exchange")]
        [TestCase(2, "Market Board", "+market/list", "room.c08_chandlery")]
        [TestCase(3, "Market Board", "+market/list", "room.c07_exchange")]
        public void TheFitOutGoesStepByStep(int met, string label, string command, string room)
        {
            Ship("docked", "ceres_port");
            Journal.ApplyQuestsPanel(PanelOf(FitOut, met));
            Assert.IsTrue(Journal.TryGetSuggestedCommand(Quest, out string says, out string sends));
            Assert.AreEqual((label, command), (says, sends));
            Assert.AreEqual(room, Journal.ResolveObjectiveRoomEntry(Quest), "nobody goes for stores before the license");
            Assert.IsNull(Destination, "there is nowhere to fly before it is done");
            Assert.AreEqual(met == 0, Journal.Wants(TacSimQuestJournal.LicenseStep));
            Assert.AreEqual(met <= 1, Journal.Wants(TacSimQuestJournal.RigStep));
        }

        [Test]
        public void TheHallOffersTheLicenseAndTheLeaseOnlyWhileTheyAreMissing()
        {
            string[] Hall(int met)
            {
                Journal.ApplyQuestsPanel(PanelOf(FitOut, met));
                _hud.RefreshContextualQuickActions("room.c07_exchange", isSeatedAtHelm: false);
                return Enumerable.Range(0, _hud.QuickActionSlotCount).Select(_hud.GetQuickActionLabelForTests).Where(label => label.Contains(" rig") || label.Contains("license") || label.Contains("License")).ToArray();
            }
            CollectionAssert.AreEqual(new[] { "[Q] Buy license", "[Q] Lease rig" }, Hall(0));
            CollectionAssert.AreEqual(new[] { "[Q] Lease rig" }, Hall(1));
            CollectionAssert.IsEmpty(Hall(2));
            // A ship that can carry a rig and has none is offered one without a quest too. Ashore no room says which rigs she
            // has, so what was heard aboard holds.
            void AshoreAfter(params (int, string)[] rigs)
            {
                Journal.ObserveRoomRigs(rigs);
                _trade.StandAboard("#411", docked: true, settledPad: false, port: "ceres_port");
                Journal.ObserveRoomRigs(null);
                _trade.StandAshore();
            }
            Ship("docked", "ceres_port");
            CollectionAssert.IsEmpty(Hall(2), "nobody has said");
            AshoreAfter();
            CollectionAssert.AreEqual(new[] { "License and rig" }, Hall(2));
            AshoreAfter((1, "bay"));
            CollectionAssert.IsEmpty(Hall(2));
            AshoreAfter();
            _trade.NoteLease();
            CollectionAssert.IsEmpty(Hall(2), "she has one since then");
        }

        [Test]
        public void TheTrackerOpensTheWindowWithTheTwoButtons_ForTheLeaseOnlyInTheHall()
        {
            Journal.ObserveRoom("#7", "room.c03_arrivals");
            Journal.ApplyQuestsPanel(PanelOf(FitOut, 0));
            Assert.AreEqual("Buy license", Journal.TrackerActionLabelSnapshot);
            Journal.TriggerTrackerQuickAction();
            CollectionAssert.AreEqual(new[] { TacSimQuestJournal.OpenFitOut }, _sent);
            Journal.ApplyQuestsPanel(PanelOf(FitOut, 1));
            Assert.AreEqual("Show route", Journal.TrackerActionLabelSnapshot);
            Journal.ObserveRoom("#9", "room.c07_exchange");
            Journal.ApplyQuestsPanel(PanelOf(FitOut, 1));
            Assert.AreEqual("Lease rig", Journal.TrackerActionLabelSnapshot);
        }

        [Test]
        public void WhoIsPastTheFitOutHasDoneIt()
        {
            (int Done, int Total, GuidedTourStepStatus FitOut) Tour(string completed, string active)
            {
                string Rows(string steps) => string.Join(",", steps.Split(' ').Where(step => step.Length > 0).Select(step => $@"{{ ""key"": ""{Pack}/quest.guide_{step}"", ""title"": ""T"" }}"));
                Journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse($@"{{ ""schema"": 1, ""available"": [], ""completed"": [{Rows(completed)}], ""active"": [{Rows(active)}] }}")));
                var steps = new List<GuidedTourRoadmapStep>();
                Assert.IsTrue(Journal.TryGetGuidedTourRoadmap(steps));
                Assert.IsTrue(Journal.TryGetGuidedTourProgress(out int done, out int total, out _, out _));
                Assert.AreEqual(done, steps.Count(step => step.Status == GuidedTourStepStatus.Completed));
                return (done, total, steps[2].Status);
            }
            Assert.AreEqual((2, 8, GuidedTourStepStatus.Upcoming), Tour("01_coop_enroll 05_refit_prospector", ""));
            Assert.IsTrue(Journal.TryGetNextGuidedOffer(out var next));
            Assert.AreEqual((3, "Pre-flight", "room.c07_exchange"), (next.Step, next.ShortLabel, next.GiverRoomEntry));
            Assert.AreEqual((2, 8, GuidedTourStepStatus.Active), Tour("01_coop_enroll 05_refit_prospector", "08_preflight"));
            Assert.AreEqual((3, 8, GuidedTourStepStatus.Completed), Tour("01_coop_enroll 05_refit_prospector", "06_surface_mining"));
            Assert.AreEqual((4, 8, GuidedTourStepStatus.Completed), Tour("01_coop_enroll 05_refit_prospector 06_surface_mining", ""));
            Assert.IsTrue(Journal.TryGetNextGuidedOffer(out next));
            Assert.AreEqual("Sell Mined Ore", next.ShortLabel);
            Assert.AreEqual((8, 8, GuidedTourStepStatus.Completed), Tour("01_coop_enroll 05_refit_prospector 06_surface_mining 07_sell_mined_ore 02_provisions_fuel 03_metals_delivery 04_return_haul", ""));
        }

        // ---- The flight -----------------------------------------------------------------------------------

        [TestCase(false)]
        [TestCase(true)]
        public void TheMiningQuestGoesToItsSite_ThenNowhere_ThenHome(bool old)
        {
            for (int met = 0; met < 3; met++)
            {
                _trade.StandAboard("#411", docked: true, settledPad: false, port: "ceres_port");
                Ship("docked", "ceres_port", stores: 10, tank: 5);
                Journal.ApplyQuestsPanel(PanelOf(Mining, met, old));
                Assert.AreEqual("ahuna", Destination, $"at Ceres with {met} steps met");
                Assert.IsTrue(Journal.TryGetStowageAwareSuggestedCommand(Quest, out string label, out string command));
                Assert.AreEqual(("Plan Ahuna Flank", "+ship/plan ahuna"), (label, command));

                Ship("under_way", "", stores: 10, tank: 4, voyage: @"{ ""status"": ""under_way"", ""origin"": ""Ceres Freeport"", ""destination"": ""Ahuna Flank"", ""eta_real_seconds"": 90 }");
                Assert.IsNull(Destination, "she is on her way");
                Assert.IsFalse(Journal.TryGetStowageAwareSuggestedCommand(Quest, out _, out _));

                OnThePad((1, "bay"));
                Assert.IsNull(Destination, "the ore is here");
            }
            Journal.ApplyQuestsPanel(PanelOf(Mining, 3, old));
            Assert.AreEqual("ceres", Destination);
        }

        [Test]
        public void AQuestFromBeforeTheSiteWasNamedGoesToTheCommons()
        {
            Ship("docked", "ceres_port", stores: 10, tank: 5);
            var panel = PanelOf(Mining, 0);
            foreach (var step in panel.Active[0].Checkpoints) step.Instructions = "Return to Ceres Exchange Hall with +ship/plan ceres.";
            Journal.ApplyQuestsPanel(panel);
            Assert.AreEqual("commons", Destination);
        }

        [Test]
        public void TheFlightCheckWarnsOfASiteWithoutARig()
        {
            Ship("docked", "ceres_port", stores: 10, tank: 5);
            string To(string port) => TacSimQuestJournal.DepartureLine(_trade, port);
            StringAssert.DoesNotContain("No rig", To("ahuna"), "nobody has said");
            Journal.ObserveRoomRigs(new (int, string)[0]);
            StringAssert.Contains(TacSimPadRule.NoRigForSite, To("ahuna"));
            StringAssert.DoesNotContain("No rig", To("stickney"));
            Journal.ObserveRoomRigs(new[] { (1, "bay") });
            StringAssert.DoesNotContain("No rig", To("ahuna"));
        }

        // ---- The pad --------------------------------------------------------------------------------------

        private static IEnumerable<TestCaseData> PadRows()
        {
            TestCaseData Row(string name, int met, string state, string last, string[] map, string label, string command) =>
                new TestCaseData(met, state, last, map, label, command).SetName($"OnThePad_{name}");
            var none = new string[0];
            yield return Row("NoRig", 0, null, null, null, "Fly Home for a Rig", "+ship/plan ceres");
            yield return Row("MinedAndOut", 3, "out", null, null, "Recover Rig", "+tv/1 recover go");
            yield return Row("MinedAndIn", 3, "bay", null, null, "Fly Home", "+ship/plan ceres");
            yield return Row("MinedAndHandedBack", 3, null, null, null, "Fly Home", "+ship/plan ceres");
            yield return Row("FirstScanFromTheBay", 0, "bay", null, null, "Launch and Scan", "+tv/1 scan go");
            yield return Row("FirstScan", 0, "out", null, new[] { "C-N rich 0" }, "Scan Site", "+tv/1 scan go");
            yield return Row("AnotherFieldIsBetter", 1, "out", "scan", new[] { "C-N lean 40", "C-NW rich 320", "C-W rich 640" }, "Drive to Carbon", "+tv/1 drive C-NW go");
            yield return Row("OnTheBestField", 1, "out", "drive", new[] { "C-NW rich 40", "C-W rich 320", "C-N lean 0" }, "Sound Pockets", "+tv/1 sound go");
            yield return Row("BesideTheBestField", 1, "out", "drive", new[] { "C-NW rich 50" }, "Drive to Carbon", "+tv/1 drive C-NW go");
            yield return Row("NoCarbonRead", 1, "out", "scan", new[] { "C-NW barren 0" }, "Drive On and Scan", "+tv/1 drive ne 300 go");
            yield return Row("NoCarbonReadAndDrivenOn", 1, "out", "drive", none, "Scan Site", "+tv/1 scan go");
            yield return Row("ScannedWithoutAMap", 1, "out", null, null, "Sound Pockets", "+tv/1 sound go");
            yield return Row("PocketFarOff", 2, "out", "sound", new[] { "C-NW rich 0", "C117 lean 20", "C118 rich 30" }, "Drive to C117", "+tv/1 drive C117 go");
            yield return Row("OnThePocket", 2, "out", "drive", new[] { "C-NW rich 0", "C117 lean 10", "C118 rich 30" }, "Mine Carbon", "+tv/1 mine carbon 1 go");
            yield return Row("PocketAtTheRamp", 2, "bay", null, new[] { "C117 lean 10" }, "Drive to C117", "+tv/1 drive C117 go");
            yield return Row("NoCarbonPocket", 2, "out", "sound", new[] { "C-NW rich 0", "C117 barren 0" }, "Drive On and Sound", "+tv/1 drive ne 300 go");
            yield return Row("NoCarbonPocketAndDrivenOn", 2, "out", "drive", new[] { "C-NW rich 0" }, "Sound Pockets", "+tv/1 sound go");
        }

        [TestCaseSource(nameof(PadRows))]
        public void EveryWindowOffersTheSameActOnThePad(int met, string state, string last, string[] map, string label, string command)
        {
            OnThePad(state == null ? new (int, string)[0] : new[] { (1, state) });
            Journal.ApplyQuestsPanel(PanelOf(Mining, met));
            if (last != null)
            {
                Status(state, $@"{{ ""kind"": ""{last}"", ""due_ic"": 5 }}");
                Status(state);
            }
            if (map != null) Map("carbon", map);

            Assert.IsTrue(Journal.TryGetPadAct(out var act));
            Assert.AreEqual((label, command), (act.Label, act.Command));
            Assert.AreEqual(met == 3 ? "ceres" : null, Destination);
            Assert.IsTrue(Journal.TryGetStowageAwareSuggestedCommand(Quest, out string says, out string sends));
            Assert.AreEqual((label, command), (says, sends), "the palette and the journal");
            Assert.AreEqual(label.ToLowerInvariant(), Journal.TrackerActionLabelSnapshot.ToLowerInvariant());
            Journal.TriggerTrackerQuickAction();
            Assert.AreEqual(command, _sent.Single(), "the tracker");
            _hud.GroundChart.SetOpen(true);
            StringAssert.Contains(act.Words, _hud.GroundChart.QuestMiningBannerText);
            Assert.AreEqual(label.ToUpperInvariant(), _hud.GroundChart.QuestBannerButtonLabelSnapshot);
            Assert.IsTrue(Journal.TryGetActiveShipTargetCompartment(null, out string deck, settledPad: true));
            Assert.AreEqual(act.AtHelm ? "bridge" : "bay", deck);

            _sent.Clear();
            var labels = EveryButtonAboard();
            Assert.GreaterOrEqual(labels.Count(one => one.EndsWith($"] {label}", StringComparison.OrdinalIgnoreCase)), 4, string.Join(", ", labels));
            CollectionAssert.Contains(_sent, command);
            CollectionAssert.DoesNotContain(_sent, "+ship/leave");
            foreach (string wrong in new[] { "ashore", "Ashore", "Disembark", "Refuel", "Restock", "Orbital view", "Lease", "License" })
                Assert.IsFalse(labels.Any(one => one.Contains(wrong)), wrong);
        }

        [Test]
        public void OnThePad_TheBarOfADeckTurnsToTheNextActByItself()
        {
            OnThePad((1, "bay"));
            Journal.ApplyQuestsPanel(PanelOf(Mining, 0));
            _hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: false);
            string[] Labels() => Enumerable.Range(0, _hud.QuickActionSlotCount).Select(_hud.GetQuickActionLabelForTests).ToArray();
            CollectionAssert.AreEqual(new[] { "[Q] Launch and scan", "Take helm", "Sailing plan", "Go to vehicle bay" }, Labels());
            _hud.TriggerQuickActionSlot(3);
            Assert.AreEqual("action:goto_bay", _sent.Single());
            Journal.ApplyQuestsPanel(PanelOf(Mining, 3));
            Assert.AreEqual("[Q] Fly home", Labels()[0]);
            _hud.ShipHasBay = () => false;
            _hud.RefreshContextualQuickActions("interior:airlock", isSeatedAtHelm: false);
            CollectionAssert.AreEqual(new[] { "[Q] Fly home", "Go to bridge", "Ship status" }, Labels());
        }

        [Test]
        public void ALandingTurnsTheBarWithoutAFrameOfTheRoom()
        {
            _trade.StandAboard("#411", docked: false, settledPad: false, port: string.Empty);
            Journal.ObserveRoomRigs(new[] { (1, "bay") });
            Journal.ApplyQuestsPanel(PanelOf(Mining, 0));
            _hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: false);
            Ship("settled", "ahuna_port", stores: 9, tank: 4);
            Assert.AreEqual("[Q] Launch and scan", _hud.GetQuickActionLabelForTests(0));
        }

        [Test]
        public void WhileTheRigWorksNothingIsOffered_AndTheTimeIsSaid()
        {
            OnThePad((1, "out"));
            Journal.ApplyQuestsPanel(PanelOf(Mining, 1));
            _trade.Rigs.Clock.Read(1_000, 0);
            Status("out", @"{ ""kind"": ""drive"", ""due_ic"": 3400 }");
            Assert.IsTrue(Journal.TryGetPadAct(out var act));
            Assert.AreEqual((TacSimPadStep.Wait, string.Empty, "Rig 1: Driving, 1:40 left."), (act.Step, act.Command, act.Words));
            StringAssert.Contains("Rig 1: Driving, 1:40 left.", Journal.TrackerDetailSnapshot);
            Assert.IsFalse(Journal.TryGetStowageAwareSuggestedCommand(Quest, out _, out _));
            EveryButtonAboard();
            Assert.IsFalse(_sent.Any(command => command.StartsWith("+tv/1 ")), string.Join(", ", _sent));
            // A run of drilling is an act too.
            Journal.ObserveRigStatus(JsonNode.Parse(@"{ ""rig"": { ""slot"": 1, ""state"": ""out"", ""run"": { ""k"": 1, ""cycles"": 1, ""due_ic"": 900 } } }"));
            Assert.IsTrue(Journal.TryGetPadAct(out act));
            Assert.AreEqual("Rig 1: Mining, finishing.", act.Words);
        }

        /// <summary>No frame tells the captain that the pilot of their rig is done.</summary>
        [Test]
        public void TheTrackerGoesOnWhenTheActOfAnotherPilotIsDue()
        {
            float was = Time.unscaledTime;
            try
            {
                OnThePad((1, "out"));
                Journal.ApplyQuestsPanel(PanelOf(Mining, 0));
                _trade.Rigs.Clock.Read(1_000, 0);
                Journal.ObserveSiteRigs(JsonNode.Parse(@"{ ""site"": { ""rigs"": [{ ""slot"": 1, ""act"": { ""kind"": ""drive"", ""due_ic"": 3400 }, ""run"": null, ""queued"": null, ""doing"": null }] } }"), 0);
                StringAssert.Contains("Rig 1: Driving, 1:40 left.", Journal.TrackerDetailSnapshot);
                int told = 0;
                Journal.OnQuestsPanelUpdated += () => told++;
                Time.unscaledTime += 99;
                Journal.FollowFeeds(null);
                Assert.AreEqual(0, told);
                StringAssert.Contains("0:01 left", Journal.TrackerDetailSnapshot);
                Time.unscaledTime += 2;
                Journal.FollowFeeds(null);
                Assert.AreEqual(1, told, "the action bar and the windows offer the next act");
                StringAssert.DoesNotContain("Driving", Journal.TrackerDetailSnapshot);
            }
            finally
            {
                Time.unscaledTime = was;
            }
        }

        [Test]
        public void SheDoesNotFlyHomeWhileTheRigUnloads()
        {
            OnThePad((1, "out"));
            Journal.ApplyQuestsPanel(PanelOf(Mining, 3));
            _trade.Rigs.Clock.Read(10, 0);
            TacSimPadAct Act() => Journal.TryGetPadAct(out var act) ? act : default;
            Status("bay", @"{ ""kind"": ""unload"", ""due_ic"": 5 }");
            Assert.AreEqual((TacSimPadStep.Wait, string.Empty, "Rig 1: Unloading into the hold, finishing."), (Act().Step, Act().Command, Act().Words));
            Status("bay");
            Assert.AreEqual("Fly Home", Act().Label);
            // The rig is in, and its ore waits for the same.
            Journal.ObserveSiteRigs(JsonNode.Parse(@"{ ""site"": { ""rigs"": [{ ""slot"": 1, ""act"": null, ""run"": null, ""queued"": ""Unloads its hopper into the hold next."" }] } }"), 0);
            Assert.AreEqual("Rig 1 unloads next.", Act().Words);
            Journal.ObserveSiteRigs(JsonNode.Parse(@"{ ""site"": { ""rigs"": [{ ""slot"": 1, ""act"": null, ""run"": null, ""queued"": null }] } }"), 0);
            Assert.AreEqual("Fly Home", Act().Label);
        }

        [Test]
        public void TheGroundChartMarksTheSiteOfTheQuest_OnTheWayAndOnItsPadToo()
        {
            void Chart(bool here) => _hud.GroundChart.ApplyGroundFrame(JsonNode.Parse($@"{{ ""width"": 8, ""height"": 4, ""title"": ""Ceres"", ""rows"": [""8."", ""8."", ""8."", ""8.""], ""ground"": {{
                ""body"": ""ceres"", ""name"": ""Ceres"", ""family"": ""carbon"", ""family_word"": ""carbon"", ""families"": [""carbon""], ""ports"": [], ""lines"": [], ""sites"": [
                {{ ""letter"": ""A"", ""site"": ""Ahuna Flank"", ""venue"": ""ahuna"", ""lat_mdeg"": -10000, ""lon_mdeg"": 316000, ""tenure"": ""open"", ""here"": {(here ? "true" : "false")} }},
                {{ ""letter"": ""C"", ""site"": ""Freeport Commons"", ""venue"": ""commons"", ""lat_mdeg"": 1000, ""lon_mdeg"": 12000, ""tenure"": ""open"", ""here"": false, ""best_line"": ""carbon_ore rich"", ""best_family"": ""carbon"", ""best_grade"": ""rich"", ""best_grade_low"": ""rich"" }}] }} }}"));
            void Marks(string plan)
            {
                Assert.IsTrue(_hud.GroundChart.TryGetRecommendedQuestSite(out var site));
                Assert.AreEqual("ahuna", site.Venue);
                StringAssert.DoesNotContain("Commons", _hud.GroundChart.QuestMiningBannerText);
                _hud.GroundChart.SelectSite("commons", "C");
                StringAssert.DoesNotContain("QUEST TARGET", _hud.GroundChart.DossierTextSnapshot);
                _hud.GroundChart.SelectSite("ahuna", "A");
                StringAssert.Contains($"Recommended for carbon_ore{plan}</color>", _hud.GroundChart.DossierTextSnapshot);
            }
            Journal.ApplyQuestsPanel(PanelOf(Mining, 0));
            Ship("docked", "ceres_port", stores: 10, tank: 5);
            Chart(here: false);
            Marks(" (+ship/plan ahuna)");
            Ship("under_way", "", stores: 10, tank: 4, voyage: @"{ ""status"": ""under_way"", ""origin"": ""Ceres Freeport"", ""destination"": ""Ahuna Flank"", ""eta_real_seconds"": 90 }");
            Chart(here: false);
            StringAssert.Contains("Site: [!]Ahuna Flank</color>", _hud.GroundChart.QuestMiningBannerText);
            Marks(string.Empty);
            OnThePad((1, "bay"));
            Chart(here: true);
            Marks(string.Empty);
        }

        [Test]
        public void NobodyHearsOfRigsThatTheRoomDoesNotSay()
        {
            var said = MushProtocol.ParseRoomView(JsonNode.Parse(@"{ ""id"": ""#4"", ""ambient"": { ""tacsim"": { ""mode"": ""interior"", ""settled_pad"": true, ""rigs"": [{ ""slot"": 2, ""state"": ""parked"" }] } } }"));
            CollectionAssert.AreEqual(new[] { (2, "parked") }, said.TacSim.Rigs);
            Assert.IsNull(MushProtocol.ParseRoomView(JsonNode.Parse(@"{ ""id"": ""#4"", ""ambient"": { ""tacsim"": { ""mode"": ""interior"" } } }")).TacSim.Rigs);
            OnThePad((2, "out"));
            Journal.ApplyQuestsPanel(PanelOf(Mining, 0));
            Assert.IsTrue(Journal.TryGetPadAct(out var act));
            Assert.AreEqual("+tv/2 scan go", act.Command);
            Journal.ObserveRoomRigs(null);
            Assert.IsTrue(Journal.TryGetPadAct(out act));
            Assert.AreEqual((string.Empty, string.Empty), (act.Command, act.Words));
            Assert.IsNull(TacSimRecoverRig.Slot);
            Journal.ObserveRoomRigs(new (int, string)[0]);
            Journal.TryGetPadAct(out act);
            Assert.AreEqual(TacSimPadRule.NoRigLine, act.Words);
        }

        [Test]
        public void TheOreOfTheQuestIsPickedOnce_AndReadWhicheverOreThePlayerLooksAt()
        {
            Assert.AreEqual("volatiles", _surface.ActiveOreFamily);
            Map("carbon", "C117 rich 30");
            Assert.AreEqual("carbon", _surface.ActiveOreFamily);
            _surface.SetOreFamilyFilter("metals");
            Map("metals", "C200 rich 0");
            Assert.AreEqual("metals", _surface.ActiveOreFamily, "the player looks at another ore");
            Assert.AreEqual("C117", _surface.QuestReadings().NearestPocket.Value.Target);
            Map("carbon", "C118 rich 10");
            Assert.AreEqual("C118", _surface.QuestReadings().NearestPocket.Value.Target);
            Assert.AreEqual("metals", _surface.ActiveOreFamily);
            // Such a frame is not drawn over the ore that the player looks at, and one of that ore is.
            var frame = JsonNode.Parse(@"{ ""you"": [1, 1], ""site"": { ""family_word"": ""carbon"", ""readings"": [] } }");
            Assert.IsTrue(_surface.TakeQuestReadings(frame));
            _surface.SetOreFamilyFilter("carbon");
            Assert.IsFalse(_surface.TakeQuestReadings(frame));
            _surface.ForgetSite();
            Assert.IsNull(_surface.QuestReadings());
        }

        /// <summary>The studio writes the two kinds back with nothing beside them, and counts them as work in the field.</summary>
        [Test]
        public void TheStudioKeepsTheObjectivesOfTheFitOut()
        {
            var doc = JsonNode.Parse(File.ReadAllText(TacSimDeadControlTests.RepoPath("crates/tacsim/content/quests/guided_onboarding.json")));
            var quest = TacSimContentStudioModel.ExtractQuestModels(doc).Single(one => one.EntryId == FitOut);
            quest.Title = "Fit Out";
            foreach (var step in quest.Checkpoints) CollectionAssert.Contains(TacSimContentStudioModel.ValidObjectiveKinds, step.Objective.Kind);
            var written = TacSimContentStudioModel.ApplyQuestModelToDoc(doc, quest)["entries"][FitOut]["def"]["checkpoints"].AsArray();
            Assert.AreEqual(@"{""kind"":""prospecting_license""}", written[0]["objective"].ToJson());
            Assert.AreEqual(@"{""kind"":""rig_aboard""}", written[1]["objective"].ToJson());
        }

        [Test]
        public void ThePadHasAName()
        {
            Assert.AreEqual("Ahuna Flank", TacSimTradeAndShipState.FormatArrivalPortDisplayName("ahuna_port"));
            _trade.StandAboard("#411", docked: true, settledPad: true, port: "ahuna_port");
            Assert.AreEqual(("Ahuna Flank", "Ahuna Flank"), (_trade.ShipPortName, _trade.PortHereName));
            Assert.AreEqual("You are on the pad at Ahuna Flank. The crew stays aboard. Work the rig from the vehicle bay.", TacSimPadRule.LockLine(_trade.ShipPortName, true));
            Assert.AreEqual("You are on the pad at Ahuna Flank. The crew stays aboard.", TacSimPadRule.LockLine(_trade.ShipPortName, false));
        }
    }

#if !UNITY_5_3_OR_NEWER
    /// <summary>The same in a whole client, against the recorded server.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private void Aboard(string deck, string berth, string rigs = @"[{ ""slot"": 1, ""state"": ""bay"" }]") =>
            _coord.SimulateServerRoomViewForTests(MushProtocol.ParseRoomView(JsonNode.Parse($@"{{ ""id"": ""#50{deck.Length}"", ""name"": ""{deck}"", ""ambient"": {{ ""tacsim"": {{
                ""mode"": ""interior"", ""room"": ""{deck}"", ""hull_id"": ""#411"", ""hull_name"": ""Salt Moth"", ""unit"": ""tacsim.unit.dray_p"", ""rigs"": {rigs},
                ""docked"": {(berth == "way" ? "false" : "true")}, ""settled_pad"": {(berth == "pad" ? "true" : "false")}, ""port"": {(berth == "pad" ? @"""ahuna_port""" : berth == "way" ? "null" : @"""ceres_port""")} }} }} }}")));

        private void ShipSays(string name, long? eta = null)
        {
            var ship = TacSimVoyageStripTests.ShipOf(name).Clone();
            ship["hull_id"] = JsonNode.FromString("#411");
            if (eta != null)
            {
                ship["voyage"]["destination"] = JsonNode.FromString("Ahuna Flank");
                ship["voyage"]["eta_real_seconds"] = JsonNode.FromLong(eta.Value);
            }
            _server.Frames["port.trade"]["ship"] = ship;
        }

        private void Uses(TacSim.World.InteractableKind kind)
        {
            var thing = new GameObject("Thing").AddComponent<TacSim.World.WorldInteractable>();
            thing.kind = kind;
            _coord.TriggerWorldInteractableForTests(thing);
            Object.DestroyImmediate(thing.gameObject);
        }

        [Test]
        public void TheLockOnAPadSaysWhereTheWorkIs_AndSendsNobodyOut()
        {
            OpenClient();
            Aboard("airlock", "pad");
            _sent.Clear();
            Uses(TacSim.World.InteractableKind.AirlockDisembark);
            StringAssert.Contains("You are on the pad at Ahuna Flank. The crew stays aboard. Work the rig from the vehicle bay.", _coord.Hud.DetailModalBodySnapshot);
            // What stands over the lock says the same as its window.
            var prompt = _coord.GetComponentsInChildren<TacSim.World.WorldInteractable>(true).Concat(_coord.ShipInterior.GetComponentsInChildren<TacSim.World.WorldInteractable>(true))
                .First(one => one.kind == TacSim.World.InteractableKind.AirlockDisembark);
            StringAssert.StartsWith($"Look\n{prompt.promptTitle}\n", _coord.Hud.DetailModalBodySnapshot);
            StringAssert.Contains(prompt.promptSubtitle, _coord.Hud.DetailModalBodySnapshot);
            Assert.IsNotNull(_coord.Hud.DetailModalButton("Go to Vehicle Bay"));
            Assert.IsNotNull(_coord.Hud.DetailModalButton("Go to Bridge"));
            CollectionAssert.IsEmpty(_sent);
            Assert.IsTrue(PressInPanel("Go to Vehicle Bay"));
            Assert.IsFalse(_coord.Hud.IsDetailModalOpen);
            Assert.AreEqual("bay", _coord.Wayfinder.TargetId);
            // A command that somebody types goes to the server, and its answer says the same.
            _coord.ExecutePlayerCommand("+ship/leave");
            Assert.AreEqual("+ship/leave", _sent.Last());

            Aboard("airlock", "dock");
            _sent.Clear();
            Uses(TacSim.World.InteractableKind.AirlockDisembark);
            CollectionAssert.AreEqual(new[] { "+ship/leave" }, _sent);
        }

        [Test]
        public void TheVehicleBayHasTheActOfThePad_AndTheLeaseOnlyAtAStation()
        {
            OpenClient();
            _coord.Hud.QuestJournal.ApplyQuestsPanel(TacSimPreflightAndPadTests.PanelOf(TacSimPreflightAndPadTests.Mining, 0));
            bool Has(string label) => _coord.Hud.DetailModalButton(label) != null;
            Aboard("bay", "pad");
            OpenVehicleBay();
            Assert.IsTrue(Has("Launch and Scan"));
            Assert.IsTrue(Has("Launch down the stern ramp"));
            Assert.IsFalse(Has("Lease a surface rig") || Has("prospecting license"));
            StringAssert.DoesNotContain("+tv/lease", _coord.Hud.DetailModalBodySnapshot);
            StringAssert.DoesNotContain("+license", _coord.Hud.DetailModalBodySnapshot);

            Aboard("bay", "pad", rigs: "[]");
            OpenVehicleBay();
            Assert.IsTrue(Has("Fly Home for a Rig"));
            Assert.IsFalse(Has("Launch down the stern ramp"));
            StringAssert.Contains(TacSimPadRule.NoRigLine, _coord.Hud.DetailModalBodySnapshot);

            Aboard("bay", "dock");
            OpenVehicleBay();
            Assert.IsTrue(Has("Lease a surface rig") && Has("prospecting license"));
            Assert.IsFalse(Has("Launch down the stern ramp"));
            Assert.IsTrue(Has("Plan Ahuna Flank"));
        }

        /// <summary>The rig that every player begins with.</summary>
        private JsonNode LeaseOffer => Section("port.operations", "rigs")["lease_offers"].AsArray().First(row => row["design"].IsNull);

        [Test]
        public void TheWindowOfTheFitOutAsksForASecondPress()
        {
            OpenClient();
            _sent.Clear();
            _coord.ExecutePlayerCommand(TacSimQuestJournal.OpenFitOut);
            Assert.IsNotNull(_coord.Hud.DetailModalButton("prospecting license"));
            Assert.IsNull(_coord.Hud.DetailModalButton("Lease a surface rig"), "nobody has said that she has none");
            _coord.Hud.QuestJournal.ApplyQuestsPanel(TacSimPreflightAndPadTests.PanelOf(TacSimPreflightAndPadTests.FitOut, 1));
            _coord.ExecutePlayerCommand(TacSimQuestJournal.OpenFitOut);
            Set(LeaseOffer, @"{""can_lease"":true,""lease_blocked_text"":null}");
            Section("port.operations", "rigs")["rows"] = JsonNode.NewArray();
            Hint("rigs", "port.operations");
            Follow();
            _sent.Clear();
            Assert.IsTrue(PressInPanel("Lease a surface rig"));
            CollectionAssert.IsEmpty(_sent, "what it costs stands on the button already");
            Assert.IsTrue(PressInPanel("Lease a surface rig"));
            CollectionAssert.AreEqual(new[] { "+tv/lease go" }, _sent);
        }

        [Test]
        public void TheWayAboardLeadsToADeck_AndNotToARoomOfTheStation()
        {
            OpenClient();
            Aboard("airlock", "pad");
            _coord.Hud.QuestJournal.ApplyQuestsPanel(TacSimPreflightAndPadTests.PanelOf(TacSimPreflightAndPadTests.Mining, 0));
            Assert.IsTrue(_coord.Hud.QuestJournal.TriggerTrackerWayfinder());
            Assert.AreEqual("bay", _coord.Wayfinder.TargetId);
        }

        [Test]
        public void OnThePadTheMapIsAskedForTheOreOfTheQuest_WhileTheRigIsStillInTheBay()
        {
            OpenClient();
            _server.Deliver("hello", @"{""proto"":1,""server"":""test"",""features"":[],""panels"":[""site.map""]}");
            _coord.Hud.QuestJournal.ApplyQuestsPanel(TacSimPreflightAndPadTests.PanelOf(TacSimPreflightAndPadTests.Mining, 0));
            Aboard("bay", "way");
            const string asked = @"site.map {""view"":""drive"",""rig"":1,""family"":""carbon""}";
            string[] Asked()
            {
                // The same question goes out once in a second.
                UnityEngine.Time.unscaledTime += TacSimSiteAsks.Again + 0.1f;
                _coord.FollowGround();
                _server.Pass(0);
                var maps = _server.Asked.Where(ask => ask.StartsWith("site.map")).ToArray();
                _server.Asked.Clear();
                return maps;
            }
            Asked();
            Aboard("bay", "pad");
            CollectionAssert.AreEqual(new[] { asked }, Asked());
            void Map(string you)
            {
                _server.Panel("site.map", "keyframe", JsonNode.Parse($@"{{ ""width"": 2, ""height"": 2, ""rows"": [[["","", 2]], [["","", 2]]], ""you"": {you}, ""site"": {{ ""view"": ""drive"",
                    ""family_word"": ""carbon"", ""addressed"": 1, ""grid"": {{ ""x0"": 0, ""y0"": 0, ""span"": 1, ""cell_cm"": 1000 }}, ""log"": [""An old line.""],
                    ""readings"": [{{ ""target"": ""C-NW"", ""family"": ""carbon"", ""grade"": ""rich"", ""grade_low"": ""fair"", ""m"": 320, ""cell"": [132, 100] }}] }} }}"));
                _server.Client.PumpMainThread();
            }
            Map("null");
            Assert.AreEqual(320, _coord.SurfaceStage.QuestReadings().Best.Value.Metres);
            Assert.IsNull(_coord.SurfaceStage.TerrainGrid, "nobody is on the ground");
            _server.Panel("tv.status", "keyframe", JsonNode.Parse(@"{ ""rig"": { ""slot"": 1, ""state"": ""bay"" } }"));
            CollectionAssert.AreEqual(new[] { asked }, Asked());
            Aboard("bay", "way");
            Assert.IsNull(_coord.SurfaceStage.QuestReadings(), "she left the site");
            Aboard("bay", "pad", rigs: "[]");
            CollectionAssert.IsEmpty(Asked(), "without a rig there is no map");
        }

        /// <summary>The server says it when an act begins and when it ends. No line of the log makes the client ask for the map.</summary>
        [Test]
        public void TheServerSaysThatAScanOrASoundingHasBegun()
        {
            OpenClient();
            _server.Deliver("hello", @"{""proto"":1,""server"":""test"",""features"":[],""panels"":[""site.map""]}");
            Aboard("bay", "pad");
            void Steps(int met) => _coord.Hud.QuestJournal.ApplyQuestsPanel(TacSimPreflightAndPadTests.PanelOf(TacSimPreflightAndPadTests.Mining, met));
            Steps(0);
            string Next() => _coord.Hud.QuestJournal.TryGetPadAct(out var act) ? act.Label + act.Words : null;
            bool Asked()
            {
                UnityEngine.Time.unscaledTime += TacSimSiteAsks.Again + 0.1f;
                _coord.FollowGround();
                _server.Pass(0);
                bool asked = _server.Asked.Any(ask => ask.StartsWith("site.map"));
                _server.Asked.Clear();
                return asked;
            }
            // The answer goes to the request, as on the wire.
            void Map(string family = "carbon") => _server.Reply(99, JsonNode.Parse($@"{{ ""t"": ""panel"", ""d"": {{ ""feed"": ""site.map"", ""kind"": ""keyframe"", ""data"": {{ ""width"": 2, ""height"": 2,
                ""rows"": [[["","", 2]], [["","", 2]]], ""you"": null, ""site"": {{ ""view"": ""drive"", ""family_word"": ""{family}"", ""addressed"": 1, ""readings"": [],
                ""grid"": {{ ""x0"": 0, ""y0"": 0, ""span"": 1, ""cell_cm"": 1000 }}, ""rigs"": [{{ ""slot"": 1, ""act"": null, ""run"": null, ""queued"": null, ""doing"": null }}] }} }} }} }}"));
            void Status(string state, string doing) => _server.Panel("tv.status", "keyframe", JsonNode.Parse($@"{{ ""rig"": {{ ""slot"": 1, ""state"": ""{state}"", ""doing"": {doing} }} }}"));
            void Begins(string line, string kind, string state)
            {
                Asked();
                _coord.SimulateServerSystemLineForTests(line);
                _coord.SimulateServerSystemLineForTests("Done.");
                Assert.IsFalse(Asked(), "a line of the log asks for nothing");
                Status(state, $@"{{ ""kind"": ""{kind}"", ""started_ic"": 300, ""due_ic"": 900 }}");
                _server.Client.PumpMainThread();
            }
            Map();
            _server.Client.PumpMainThread();
            StringAssert.StartsWith("Launch and Scan", Next());
            Begins("Rig 1 starts down the stern ramp to scan: done IC 12:00.", "scan", "bay");
            Assert.AreEqual("Rig 1: Scanning, 0:25 left.", Next());
            _coord.SurfaceStage.SetOreFamilyFilter("metals");
            Asked();
            Status("out", "null");
            Assert.IsTrue(Asked(), "what it has read is on the map");
            Steps(1);
            StringAssert.StartsWith("Drive On and Scan", Next());
            Begins("Rig 1 starts its sounding: done IC 12:20.", "sound", "out");
            StringAssert.StartsWith("Rig 1: Sounding", Next());

            // Two answers that wait together are both read, and the map of the ore that the player looks at is drawn.
            Assert.IsNull(_coord.SurfaceStage.TerrainGrid);
            Map("metals");
            Map();
            _server.Client.PumpMainThread();
            Assert.IsNotNull(_coord.SurfaceStage.TerrainGrid);
        }

        /// <summary>A lease that is signed ends what was heard of an empty bay, so nobody is offered a second one.</summary>
        [Test]
        public void ASignedLeaseEndsTheOfferOfTheHall()
        {
            OpenClient();
            ShipSays("docked");
            _server.Change("port.trade/ship");
            Follow();
            Aboard("airlock", "dock", rigs: "[]");
            Trade.StandAshore();
            Assert.IsTrue(Trade.IsBayEmpty);
            _server.Client.SendLine("+tv/lease");
            Assert.IsTrue(Trade.IsBayEmpty, "that reads the terms");
            _server.Client.SendLine("+tv/lease go");
            Assert.IsFalse(Trade.IsBayEmpty);
        }

        /// <summary>The server says that she has settled a moment after the crew hears it, and from then on nothing says that she is due.</summary>
        [Test]
        public void WhenSheHasSettledTheStripSaysSo_AndTheFlightIsOver()
        {
            OpenClient();
            float was = Time.unscaledTime;
            try
            {
                Aboard("bridge", "way");
                ShipSays("on the first leg", eta: 5);
                _server.Change("port.trade/ship");
                Follow();
                _coord.SpaceStage.ApplyBridgeState(JsonNode.Parse(@"{ ""mode"": ""cruise"" }"));
                // She is due, she is asked for, and she is not there yet.
                ShipSays("on the first leg", eta: 0);
                Time.unscaledTime += 7f;
                Follow();
                Follow();
                StringAssert.EndsWith("due now", Trade.VoyageLine);
                Assert.AreEqual("cruise", _coord.SpaceStage.FlightMode);

                ShipSays("on a pad");
                _server.Change("port.trade/ship");
                Follow();
                Assert.AreEqual("Settled on the pad at Ahuna Flank", Trade.VoyageLine);
                Assert.IsTrue(Trade.IsOnPad);
                Assert.AreEqual("docked", _coord.SpaceStage.FlightMode);
                Assert.IsFalse(_coord.SpaceStage.IsInOrbitalCruiseMode);
            }
            finally
            {
                Time.unscaledTime = was;
            }
        }
    }
#endif
}
