using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The pilot's condition, the claims and the rigs on their windows against the recorded server
    /// (doc 53 unit CL.38b). What the lines say is in <see cref="TacSimFieldDeskTests"/>, and here is what is asked for and what
    /// a press does. The posture and the captives are held by <see cref="TacSimPostureViewTests"/>. The twin of `TacsimFieldDesk.test.ts`.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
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
        public void ALoadBelowATonneIsNotEmpty()
        {
            OpenClient();
            var stage = _coord.SurfaceStage;
            stage.EnterSurfaceMode();
            void Map(string target, int kg) => stage.ApplySiteMapFrame(JsonNode.Parse($@"{{ ""width"": 8, ""height"": 8, ""rows"": [""8."",""8."",""8."",""8."",""8."",""8."",""8."",""8.""], ""you"": [3, 3],
                ""site"": {{ ""site"": ""Ahuna Flank"", ""addressed"": 1, ""readings"": [{{ ""target"": ""{target}"", ""grade"": ""fair"", ""grade_low"": ""lean"" }}],
                ""rigs"": [{{ ""slot"": 1, ""mark"": ""#1"", ""cell"": [3, 3], ""hopper_kg"": {kg}, ""hopper_capacity_kg"": 12000 }}] }} }}"));
            Map("F-SE", 400);
            Assert.AreEqual((1, 12), (stage.HopperLoadedTonnes, stage.HopperCapacityTonnes));
            Map("G71", 0);
            Assert.AreEqual(0, stage.HopperLoadedTonnes);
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
