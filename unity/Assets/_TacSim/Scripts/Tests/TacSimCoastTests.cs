using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>A ship that shuts her drive off and coasts (doc 54 unit DP.2), on the screens of her passage.</summary>
    public sealed class TacSimCoastTests
    {
        private const string Coasts = @"[{ ""kind"": ""burn"", ""until_ic_secs"": 105988 }, { ""kind"": ""coast"", ""until_ic_secs"": 585212 }, { ""kind"": ""brake"", ""until_ic_secs"": 691200 }]";
        private GameObject _root;

        [SetUp]
        public void SetUp() => _root = new GameObject("CoastTests");

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_root);

        private Transform Part(string name, Component of = null) => (of != null ? of : _root.transform).GetComponentsInChildren<Transform>(true).Single(one => one.name == name);

        private static JsonNode UnderWay(int permille, string phases) => JsonNode.Parse($@"{{ ""enabled"": true, ""ship"": {{
            ""hull_id"": ""#77"", ""docked"": false, ""berth_state"": ""under_way"",
            ""voyage"": {{ ""status"": ""under_way"", ""origin"": ""Ceres Freeport"", ""destination"": ""Stickney Yards"", ""leg"": 1, ""legs"": 1,
                ""eta_ic_days"": ""4.0"", ""eta_real_seconds"": 14400, ""progress_permille"": {permille}, ""phases"": {phases} }} }} }}");

        [Test]
        public void TheDriveIsDarkOnACoast_AndTheHelmSaysWhenSheBrakes()
        {
            var coord = _root.AddComponent<TacSimGameCoordinator>();
            coord.EnsureSubsystems();
            coord.Hud.ShowLoginOverlay(false);
            coord.Hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);

            void At(int permille, string phases, string words, OrbitalBurnPhase phase, bool burns)
            {
                coord.TradeState.ApplyPortTradeFeed(UnderWay(permille, phases));
                coord.SyncMmorpgHudFramesForTests(TacSimActiveStage.ShipHelmSeated);
                // The cockpit can tell of the thrust from before the coast.
                coord.SpaceStage.ApplyCockpitFeed(JsonNode.Parse(@"{ ""mode"": ""passage"", ""thrust_permille"": 1000 }"));
                Assert.AreEqual(burns, coord.SpaceStage.IsMainDrivePlumeActive, $"{words}, after a frame");
                coord.SpaceStage.StepDepartureAndCruise(0.05f);
                Assert.AreEqual(phase, coord.SpaceStage.CurrentOrbitalBurnPhase, words);
                Assert.AreEqual(burns, coord.SpaceStage.IsMainDrivePlumeActive, words);
                coord.Hud.UpdateVoyageTransitBar(coord.TradeState, isOrbitalCamera: true, unscaledTimeS: TacSim.Time.unscaledTime);
                StringAssert.Contains(words, coord.Hud.HelmPrimarySummarySnapshot);
            }
            At(10, Coasts, "Burn, drive off in 1h 08m", OrbitalBurnPhase.AccelBurn, true);
            At(500, Coasts, "Coast, brakes in 2h 46m", OrbitalBurnPhase.Coast, false);
            Assert.AreEqual("COAST", coord.Hud.UnitFrames.PlayerBar1Text);
            Assert.AreEqual(0.847f, Part("FlipMidpointTick", coord.Hud).GetComponent<RectTransform>().anchorMin.x + 0.005f, 0.001f, "the mark is where she begins to brake");
            At(870, Coasts, "Brake", OrbitalBurnPhase.BrakingBurn, true);
            At(500, "null", "FLIP TURNOVER", OrbitalBurnPhase.FlipTurnover, true);
            Assert.AreEqual(0.5f, Part("FlipMidpointTick", coord.Hud).GetComponent<RectTransform>().anchorMin.x + 0.005f, 0.001f);

            coord.Hud.UpdateBridgeHoloControlsStrip(true, 1f, "Holo", coord.TradeState);
            StringAssert.Contains("Flip @ 50%", coord.Hud.BridgeHoloReadoutSnapshot);
            coord.TradeState.ApplyPortTradeFeed(UnderWay(500, Coasts));
            coord.Hud.UpdateBridgeHoloControlsStrip(true, 1f, "Holo", coord.TradeState);
            StringAssert.Contains("Coast, brakes in 2h 4", coord.Hud.BridgeHoloReadoutSnapshot);
            StringAssert.DoesNotContain("Flip", coord.Hud.BridgeHoloReadoutSnapshot);
        }

        [Test]
        public void TheArcOfTheHolotankIsMarkedWhereSheBrakes()
        {
            var ship = _root.AddComponent<ShipInteriorController>();
            ship.BuildInterior(null, "Dray");
            float Mark(string phases)
            {
                ship.ApplyVoyageTransitToHolotank(true, "Ceres", "Stickney Yards", 0.3f, TacSimFlight.Read(JsonNode.Parse(phases)));
                Assert.IsTrue(ship.HasHoloFlipMidpointMarker);
                return Part("HoloTransitFlipPoint").localPosition.x;
            }
            float middle = Mark("null");
            Assert.AreEqual(0f, middle, 0.001f);
            Assert.AreEqual(-0.48f + 0.96f * 0.847f, Mark(Coasts), 0.002f, "the same progress, and another plan");
        }

        [Test]
        public void AFiledOrderHasItsHoursInThePlayersOwnTime()
        {
            TacSimOwnTime.ZoneMinutesForTests = -420;
            var depart = HullsFeed.Step(1, "depart for Ceres Freeport at 11:18 UTC today, to be there by 05:10 UTC tomorrow", HullsFeed.Depart("ceres"), "stickney");
            var plan = HullsFeed.Read("running", depart);
            StringAssert.Contains("at 04:18 (11:18 UTC) ", plan.Steps[0].Head);
            StringAssert.Contains("by 22:10 (05:10 UTC) ", plan.Steps[0].Head);

            var answer = TacSimPlanAnswer.Read(JsonNode.Parse(@"{ ""schema"": { ""id"": ""port.plan"", ""version"": 1 }, ""now_utc"": 1798280940, ""act_kind"": ""ending"", ""refused_count"": 1,
                ""orders"": [{ ""number"": 1, ""summary"": ""depart for Ceres Freeport at 11:18 UTC today"", ""refused_text"": ""The soonest is 13:45 UTC today."", ""forecast"": null,
                    ""what"": { ""kind"": ""depart"", ""when"": ""at"", ""not_before_utc"": 1798283880, ""arrive_utc"": 1798312680, ""fuel_t"": 30, ""via"": null, ""to"": { ""venue"": ""ceres"", ""port_name"": ""Ceres Freeport"" } } }] }"));
            Assert.AreEqual(("1. depart for Ceres Freeport at 04:18 (11:18 UTC) today", "The soonest is 06:45 (13:45 UTC) today.", true), answer.Rows[0]);
            Assert.AreEqual(("ceres", "+480m", 30, true), (answer.Leaves.To, answer.Leaves.Arrive, answer.Leaves.FuelT, answer.Leaves.HasHour));
        }
    }
}
