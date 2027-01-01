using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The posture, the captives, the pilot's condition, the claims and the rigs on their windows against the recorded server
    /// (doc 53 unit CL.38b). What the lines say is in <see cref="TacSimFieldDeskTests"/>, and here is what is asked for and what
    /// a press does. The twin of `TacsimFieldDesk.test.ts`.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
        private void OpenPosture()
        {
            OpenTrade(TradeTerminalTab.Industry);
            Desk.SetPostureOpen(true);
            Follow();
            _sent.Clear();
        }

        [Test]
        public void ThePostureIsReadFromTheFeed_AndAnOrderGoesOutOnOnePress_AndOnce()
        {
            _server.Frames["port.fleet"]["hulls"]["rows"][0]["posture"] = JsonNode.FromString("guard");
            OpenPosture();
            StringAssert.Contains("a mind flies her on GUARD.", Desk.BayDeskTextForTests);
            StringAssert.Contains("You hold nobody aboard.", Desk.BayDeskTextForTests);
            PressBay("+ship/posture hold");
            PressBay("+ship/posture return");
            CollectionAssert.AreEqual(new[] { "+ship/posture hold" }, _sent);
            Follow();
            PressBay("+ship/posture return");
            Assert.AreEqual(2, _sent.Count);
        }

        [Test]
        public void ACaptiveIsReleasedOnTheSecondPress_WhichSaysWhereTheyAreLeft()
        {
            var held = Sample("port_fleet_captives.json");
            _server.Frames["port.fleet"]["captives"] = held["captives"];
            string id = held["captives"]["rows"][0].Str("person_id"), release = $"+ship/release {id}";
            OpenPosture();
            PressBay(release);
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains("Confirm: Release ", Desk.BayDeskTextForTests);
            PressBay(release);
            CollectionAssert.AreEqual(new[] { release }, _sent);
        }

        [Test]
        public void ARigIsLaunchedWithAMindOnTheSecondPress()
        {
            OpenPosture();
            Desk.SetAutonomyInputsForTests(rigSlot: 2, launchMind: "42", launchOrg: "house_kestrel");
            Assert.IsTrue(Desk.TriggerMindLaunchForTests());
            CollectionAssert.IsEmpty(_sent);
            Assert.IsTrue(Desk.TriggerMindLaunchForTests());
            CollectionAssert.AreEqual(new[] { "+tv/2/launch mind=filed:42 org=house_kestrel go" }, _sent);
        }

        [Test]
        public void TheRigsButtonOfThePosture_OpensTheWorldWindowOverTheTradeWindow_AndSendsNothing()
        {
            OpenPosture();
            Transform PartOfTheHud(string name) => _coord.Hud.GetComponentsInChildren<Transform>(true).Single(part => part.name == name);
            Transform trade = PartOfTheHud("TradeAndSailingTerminal"), world = PartOfTheHud("SceneAndSignalIntelModal");
            Assert.IsFalse(_coord.Hud.SceneIntelModal.IsOpen);
            Desk.IndustryTabBody.GetComponentsInChildren<Button>().Single(button => Label(button) == "Rigs & Cabs").onClick.Invoke();
            Assert.IsTrue(_coord.Hud.SceneIntelModal.IsOpen);
            Assert.AreEqual(SceneIntelTab.FieldRigs, _coord.Hud.SceneIntelModal.ActiveTab);
            Assert.IsTrue(trade.gameObject.activeInHierarchy);
            Assert.AreSame(trade.parent, world.parent);
            Assert.Greater(world.GetSiblingIndex(), trade.GetSiblingIndex());
            CollectionAssert.IsEmpty(_sent);
        }

        // Where a captive is set down goes by where the ship lies, and only the hint of `hulls` tells of that.
        [Test]
        public void TheCaptivesAreAskedForAgain_WhenTheShipHasChanged()
        {
            OpenPosture();
            _server.Asked.Clear();
            _server.Change("port.fleet/hulls");
            Follow();
            Follow();
            Assert.AreEqual(1, _server.Asked.Count(asked => asked.Contains(@"""captives""")));
        }

        private void IsHeld(long extractFromIc)
        {
            long now = _server.Frames["port.fleet"].Long("now_ic");
            _server.Frames["port.fleet"]["crew_status"] = JsonNode.Parse($@"{{ ""record_unreadable"":false, ""condition"":""fit"", ""in_custody"":true, ""extraction"":null, ""treatment"":null,
                ""location"":{{""kind"":""captured"",""carrier_id"":""#411"",""carrier_name"":""Salt Moth"",""captor_name"":""Vex"",""extract_from_ic"":{now + extractFromIc}}},
                ""can_extract"":{(extractFromIc > 0 ? "false" : "true")}, ""extract_blocked_text"":{(extractFromIc > 0 ? @"""Not yet.""" : "null")} }}");
        }

        private Button Extract => _coord.Hud.CharacterSheet.GetComponentsInChildren<Button>(true).Single(button => Label(button) == "EXTRACT");

        [Test]
        public void ACaptivePastTheBound_AsksForExtraction_OnTheSecondPress()
        {
            IsHeld(0);
            OpenClient();
            _coord.Hud.CharacterSheet.SetOpen(true);
            Follow();
            _coord.Hud.CharacterSheet.RefreshContents();
            _sent.Clear();
            StringAssert.Contains("You are held aboard the Salt Moth (#411), in the custody of Vex.", _coord.Hud.CharacterSheet.PilotSummarySnapshot);
            var extract = Extract;
            extract.onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            Assert.AreEqual("CONFIRM", Label(extract));
            StringAssert.Contains("Confirm: Ask a recovery service to negotiate your release", _coord.Hud.CharacterSheet.PilotSummarySnapshot);
            extract.onClick.Invoke();
            extract.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+sortie/extract" }, _sent);
        }

        [Test]
        public void ACaptiveBeforeTheBound_ReadsWhy_AndTheSheetAsksAgainWhenItPasses()
        {
            IsHeld(24 * 60);
            OpenClient();
            _coord.Hud.CharacterSheet.SetOpen(true);
            Follow();
            _coord.Hud.CharacterSheet.RefreshContents();
            Follow();
            Assert.IsFalse(Extract.interactable);
            StringAssert.Contains("Not yet.", _coord.Hud.CharacterSheet.PilotSummarySnapshot);
            _server.Asked.Clear();
            Time.unscaledTime += 30f;
            Follow();
            CollectionAssert.IsEmpty(_server.Asked.Where(asked => asked.Contains("crew_status")));
            Time.unscaledTime += 32f;
            Follow();
            Assert.AreEqual(1, _server.Asked.Count(asked => asked.Contains("crew_status")));
        }

        [Test]
        public void TheMedicalButton_ShowsTheSheetOverTheTradeWindow_AndSendsNothing()
        {
            OpenTrade(TradeTerminalTab.Jobs);
            var sheet = _coord.Hud.CharacterSheet;
            Transform sheetRoot = Extract.transform, trade = Desk.JobsTabBody.transform;
            while (!trade.IsChildOf(sheetRoot.parent)) sheetRoot = sheetRoot.parent;
            while (trade.parent != sheetRoot.parent) trade = trade.parent;
            Assert.Greater(trade.GetSiblingIndex(), sheetRoot.GetSiblingIndex(), "the trade window opened last");
            Desk.JobsTabBody.GetComponentsInChildren<Button>(true).Single(button => Label(button) == "Medical").onClick.Invoke();
            Assert.IsTrue(sheet.IsOpen && sheet.ActiveTab == CharacterSheetTab.Pilot);
            Assert.Greater(sheetRoot.GetSiblingIndex(), trade.GetSiblingIndex());
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void TheStakeButtonOfTheRig_OpensTheClaims_AndSendsNothing()
        {
            OpenClient();
            _coord.SurfaceStage.EnterSurfaceMode();
            _sent.Clear();
            Assert.IsTrue(_coord.Hud.Overlays.TriggerSurfaceActionSlot(3));
            CollectionAssert.IsEmpty(_sent);
            Assert.IsTrue(_coord.Hud.GroundChart.IsOpen && _coord.Hud.GroundChart.IsClaimsPaneOpen);
        }

        [Test]
        public void TheGroundChart_ShowsTheClaims_AndTheRegistryOfTheSiteThatIsPicked()
        {
            OpenClient();
            var chart = _coord.Hud.GroundChart;
            chart.ApplyGroundFrame(Sample("../site/body_ground.json"));
            chart.SetOpen(true);
            chart.SetClaimsPaneOpen(true);
            chart.SelectSite("ahuna", string.Empty);
            _server.Asked.Clear();
            Follow();
            Follow();
            CollectionAssert.AreEquivalent(new[] { @"port.operations {""own_claims_only"":true,""sections"":[""claims""]}", @"port.operations {""site"":""ahuna_port"",""sections"":[""claims""]}" },
                _server.Asked.Where(asked => asked.Contains("claims")).Distinct());
            StringAssert.Contains("Block C at Ahuna Flank", chart.ClaimRowsForTests.Shown);
            StringAssert.Contains("Rig 1 stands in block K at Ahuna Flank.", chart.ClaimRowsForTests.Shown);
            StringAssert.Contains("STAKE: You have no reading of your own of block K", chart.ClaimRowsForTests.Shown);
            StringAssert.Contains("Nobody claims", chart.RegistryRowsForTests.Shown);
        }

        [Test]
        public void ThePostureButton_AndThePlaceOfARig_ComeFromTheFeed()
        {
            OpenClient();
            _server.Frames["port.operations"]["rigs"] = ClaimsFeed.RigsAt(("#1", "ground"), ("#2", "bay"), ("#3", "away"));
            _coord.SurfaceStage.EnterSurfaceMode();
            string Rig(int slot, string mark, string cell) => $@"{{ ""slot"": {slot}, ""mark"": ""{mark}"", ""cell"": {cell}, ""charge_pct"": 80, ""hopper_kg"": 0, ""hopper_capacity_kg"": 6000, ""line"": ""Rig {slot}"" }}";
            void Map(string first) => _coord.SurfaceStage.ApplySiteMapFrame(JsonNode.Parse($@"{{ ""width"": 8, ""height"": 8, ""rows"": [""8."",""8."",""8."",""8."",""8."",""8."",""8."",""8.""], ""you"": [3, 3],
                ""site"": {{ ""site"": ""Ahuna Flank"", ""family_word"": ""carbon"", ""addressed"": 1, ""readings"": [], ""rigs"": [{first}, {Rig(2, "#2", "null")}, {Rig(3, "#3", "null")}] }} }}"));
            Map(Rig(1, "#1", "[3, 3]"));
            var overlays = _coord.Hud.Overlays;
            string Post() => _coord.Hud.GetComponentsInChildren<Button>(true).Select(Label).Single(label => label != null && (label == "POST" || label.StartsWith("POST:")));
            Assert.AreEqual("POST", Post(), "nothing is known yet");
            Follow();
            overlays.RefreshSurfaceHud();
            Assert.AreEqual("POST: GUARD", Post());
            StringAssert.Contains("BAY)", overlays.SurfaceRigButtonLabelsSnapshot);
            StringAssert.Contains("AWAY)", overlays.SurfaceRigButtonLabelsSnapshot);
            StringAssert.Contains("1 IN BAY", overlays.SurfaceFleetTriageSnapshot);
            Map(Rig(1, "#9", "[3, 3]"));
            overlays.RefreshSurfaceHud();
            Assert.AreEqual("POST", Post(), "another rig in the same slot");
        }

        [Test]
        public void TheSurfaceStage_ShowsWhatTheRigBegins_AndNotWhatALineSays()
        {
            OpenClient();
            _coord.SurfaceStage.EnterSurfaceMode();
            var begun = new System.Collections.Generic.List<string>();
            _coord.SurfaceStage.OnRigActBegun += begun.Add;
            void Map(string act, string run) => _coord.SurfaceStage.ApplySiteMapFrame(JsonNode.Parse($@"{{ ""width"": 8, ""height"": 8, ""rows"": [""8."",""8."",""8."",""8."",""8."",""8."",""8."",""8.""], ""you"": [3, 3],
                ""site"": {{ ""site"": ""Ahuna Flank"", ""addressed"": 1, ""readings"": [], ""rigs"": [{{ ""slot"": 1, ""mark"": ""#1"", ""cell"": [3, 3], ""act"": {act}, ""run"": {run} }}] }} }}"));
            Map(@"{""kind"":""scan"",""due_ic"":5}", "null");
            CollectionAssert.IsEmpty(begun, "it had begun before the stage saw it");
            Map("null", "null");
            Map(@"{""kind"":""sound"",""due_ic"":9}", "null");
            Map(@"{""kind"":""sound"",""due_ic"":9}", "null");
            Map("null", @"{""k"":0,""cycles"":3}");
            Map("null", @"{""k"":1,""cycles"":3}");
            Map("null", "null");
            _coord.SimulateServerSystemLineForTests("Rig 1 scanned 9 fields, and the hopper is loud with sounding.");
            CollectionAssert.AreEqual(new[] { "sound", "mine", "mine" }, begun);
        }

        [Test]
        public void ALoadBelowATonneIsNotEmpty_AndAFieldIsNoSoundedPocket()
        {
            OpenClient();
            var stage = _coord.SurfaceStage;
            stage.EnterSurfaceMode();
            void Map(string target, int kg) => stage.ApplySiteMapFrame(JsonNode.Parse($@"{{ ""width"": 8, ""height"": 8, ""rows"": [""8."",""8."",""8."",""8."",""8."",""8."",""8."",""8.""], ""you"": [3, 3],
                ""site"": {{ ""site"": ""Ahuna Flank"", ""addressed"": 1, ""readings"": [{{ ""target"": ""{target}"", ""grade"": ""fair"", ""grade_low"": ""lean"" }}],
                ""rigs"": [{{ ""slot"": 1, ""mark"": ""#1"", ""cell"": [3, 3], ""hopper_kg"": {kg}, ""hopper_capacity_kg"": 12000 }}] }} }}"));
            Map("F-SE", 400);
            Assert.AreEqual((1, 12, false), (stage.HopperLoadedTonnes, stage.HopperCapacityTonnes, stage.HasSoundedPocket));
            Map("G71", 0);
            Assert.AreEqual((0, true), (stage.HopperLoadedTonnes, stage.HasSoundedPocket));
        }

        [Test]
        public void TheLoansOfARigAreSignedForOnTheSecondPress_AndReadAgainWhenTheyHaveLanded()
        {
            var rig = _server.Frames["port.operations"]["rigs"]["rows"][0];
            rig["can_sign_loans"] = JsonNode.FromBool(true);
            rig["sign_loans_blocked_text"] = JsonNode.Null;
            OpenClient();
            var world = _coord.Hud.SceneIntelModal;
            world.SetOpen(true);
            world.SelectTab(SceneIntelTab.FieldRigs);
            Follow();
            Follow();
            _sent.Clear();
            Button Sign() => world.RigRowsForTests.Buttons("SIGN LOANS").Concat(world.RigRowsForTests.Buttons("CONFIRM SIGN LOANS")).Single();
            Sign().onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains($"signs for the equipment loans of rig 1 ({rig.Str("mark")})", world.RigRowsForTests.Shown);
            Sign().onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+tv/1/permissions go" }, _sent);
            Follow();
            _server.Asked.Clear();
            Time.unscaledTime += 2.1f;
            world.Update();
            Follow();
            Assert.AreEqual(1, _server.Asked.Count(asked => asked.Contains(@"""rigs""")));
        }
    }
}
