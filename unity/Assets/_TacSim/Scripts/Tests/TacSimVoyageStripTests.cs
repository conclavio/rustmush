using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Space;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// The strip of a voyage (doc 53c unit CL.32). The web and the terminal read the same file of frames and words.
    /// </summary>
    public sealed class TacSimVoyageStripTests
    {
        private static List<JsonNode> Cases()
        {
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "web", "src"))) dir = dir.Parent;
            Assert.IsNotNull(dir);
            string path = Path.Combine(dir.FullName, "web", "src", "lib", "fixtures", "voyage_strip.json");
            return JsonNode.Parse(File.ReadAllText(path))["cases"].AsArray().ToList();
        }

        internal static JsonNode ShipOf(string name) => Cases().Single(one => one.Str("name") == name)["ship"];

        private static void Says(TacSimTradeAndShipState trade, JsonNode ship)
        {
            var frame = JsonNode.NewObject();
            frame["enabled"] = JsonNode.FromBool(true);
            frame["ship"] = ship;
            trade.ApplyPortTradeFeed(frame);
        }

        [Test]
        public void EveryRecordedShip_HasTheWordsOfAllThreeClients()
        {
            var cases = Cases();
            Assert.Greater(cases.Count, 15);
            foreach (var one in cases)
            {
                var trade = new TacSimTradeAndShipState();
                Says(trade, one["ship"]);
                float now = trade.VoyageCapturedAtUnscaledTime + one.Int("elapsed_secs", 0);
                Assert.AreEqual(one.Str("line"), TacSimVoyageStrip.Line(trade, now), one.Str("name"));
                if (one["progress_permille"].IsNumber)
                    Assert.AreEqual(one.Int("progress_permille", 0), Mathf.RoundToInt(trade.GetVoyageProgress01(now) * 1000f), one.Str("name"));
            }
        }

        [Test]
        public void AShipThatStopped_IsNoArrival_AndTheOneThatIsTowedInIs()
        {
            var trade = new TacSimTradeAndShipState();
            string own = ShipOf("on the first leg").Str("hull_id");
            trade.StandAboard(own, docked: false, settledPad: false, port: string.Empty);
            Says(trade, ShipOf("on the first leg"));
            var stopped = ShipOf("stopped on the way");
            stopped["hull_id"] = JsonNode.FromString(own);
            Says(trade, stopped);
            Assert.AreEqual(("Stopped, at no port and on no passage", string.Empty), (trade.VoyageLine, trade.RecentArrivalPort));
            Assert.IsFalse(trade.AtBerth);
            Says(trade, ShipOf("docked"));
            Assert.AreEqual(("Docked at Stickney Yards", "Stickney Yards"), (trade.VoyageLine, trade.RecentArrivalPort));
            Says(trade, ShipOf("on the first leg"));
            Assert.AreEqual(string.Empty, trade.RecentArrivalPort);
            // A pad is no port to trade in.
            Says(trade, ShipOf("on a pad"));
            Assert.AreEqual(("Settled on the pad at Ahuna Flank", string.Empty), (trade.VoyageLine, trade.RecentArrivalPort));
        }

        [Test]
        public void TheStripIsOfTheShipThatThePlayerIsAboard_AndNotOfTheirOwnAtABerth()
        {
            var trade = new TacSimTradeAndShipState();
            var own = ShipOf("docked");
            own["hull_id"] = JsonNode.FromString("#99");
            Says(trade, own);
            Assert.AreEqual("Docked at Stickney Yards", trade.VoyageLine);
            // They step aboard a ship in flight. Until the answer comes, nobody has said where she is.
            trade.StandAboard("#411", docked: false, settledPad: false, port: string.Empty);
            Assert.AreEqual("Where she is: unknown", trade.VoyageLine);
            // An answer that was asked for before still has their own ship.
            Says(trade, own);
            Assert.AreEqual(("Where she is: unknown", string.Empty, false), (trade.VoyageLine, trade.RecentArrivalPort, trade.AtBerth));
            Says(trade, ShipOf("on the first leg"));
            StringAssert.StartsWith("Under way for Stickney Yards", trade.VoyageLine);
        }

        /// <summary>The whole client: the view turns when she leaves and when she comes to a berth, and nothing flies her there.</summary>
        [Test]
        public void ARecordedVoyage_TurnsTheViewAndEndsTheFlight()
        {
            var root = new GameObject("VoyageStrip");
            try
            {
                var coord = root.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                // The camera outlives the client of a test, and the last one can have left it outside a ship.
                coord.CameraRig.SetMode(TacSim.Character.CameraRigMode.ThirdPersonWalk);
                var follow = typeof(TacSimGameCoordinator).GetMethod("FollowShip", Private);
                var docked = typeof(TacSimGameCoordinator).GetField("_hullIsDocked", Private);
                typeof(TacSimGameCoordinator).GetField("_isAboardShip", Private).SetValue(coord, true);
                string own = ShipOf("cleared").Str("hull_id");
                coord.TradeState.StandAboard(own, docked: true, settledPad: false, port: "ceres_port");
                bool Outside() => coord.CameraRig.Mode == TacSim.Character.CameraRigMode.OrbitalExterior;
                void Turns(string name, int permille = -1)
                {
                    bool was = (bool)docked.GetValue(coord);
                    var ship = ShipOf(name);
                    if (permille >= 0) ship["voyage"]["progress_permille"] = JsonNode.FromLong(permille);
                    ship["hull_id"] = JsonNode.FromString(own);
                    Says(coord.TradeState, ship);
                    docked.SetValue(coord, coord.TradeState.AtBerth);
                    follow.Invoke(coord, new object[] { was, true });
                }

                Turns("cleared");
                Turns("held");
                Assert.IsFalse(Outside(), "a clearance is no departure");
                Turns("stopped on the way");
                Assert.IsFalse(Outside(), "staff took her from her berth");
                Turns("docked");
                Turns("on the first leg");
                Assert.IsTrue(Outside());

                // She stops short of the port. The view stays outside, and the picture of the passage ends.
                var space = coord.SpaceStage;
                (bool, bool, OrbitalBurnPhase) Passage() =>
                    (space.IsInOrbitalCruiseMode, space.IsDestinationApproachActive, space.CurrentOrbitalBurnPhase);
                void Frame() => typeof(TacSimGameCoordinator).GetMethod("SyncMmorpgHudFramesAndMinimap", Private)
                    .Invoke(coord, new object[] { TacSimActiveStage.ShipHelmSeated });
                Turns("on the second leg", 950);
                space.StepDepartureAndCruise(11f);
                Frame();
                Assert.AreEqual((true, true, OrbitalBurnPhase.FinalApproach), Passage());
                Material Near() => space.GetComponentsInChildren<Transform>(true).Single(one => one.name == "CeresGlobe").GetComponent<MeshRenderer>().sharedMaterial;
                var ceres = Near();
                Turns("stopped on the way");
                Frame();
                Assert.AreEqual((false, false, OrbitalBurnPhase.Idle), Passage());
                Assert.AreSame(ceres, Near(), "she did not come to the body ahead");
                Assert.IsTrue(Outside());
                typeof(TacSimGameCoordinator).GetMethod("SitAtBridgeHelm", Private).Invoke(coord, null);
                Assert.IsFalse(space.IsInOrbitalCruiseMode, "to take the helm of a ship that stopped starts no burn");
                Turns("on the second leg");
                Frame();
                Assert.IsTrue(space.IsInOrbitalCruiseMode);

                coord.SpaceStage.ApplyBridgeState(JsonNode.Parse(@"{ ""mode"": ""free_flight"", ""clamp"": { ""contact_id"": ""D-1"" },
                    ""bridge"": { ""seat"": ""helm"", ""assigned"": true, ""guidance"": ""prograde"", ""autopilot"": ""Stickney Yards"" } }"));
                var overlays = coord.Hud.Overlays;
                overlays.TakeSpaceCombatRows(JsonNode.Parse(CombatFrame));
                Assert.IsNotEmpty(overlays.SpaceCombatTallySnapshot);
                Turns("docked");
                Assert.IsFalse(Outside());
                Assert.AreNotSame(ceres, Near(), "she is at Stickney Yards, over Mars");
                Assert.AreEqual(("docked", "", "", "", ""),
                    (space.FlightMode, space.GuidanceMode, space.AutopilotDestination, space.ClampedContactId, overlays.SpaceCombatTallySnapshot));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void WhenSheLeaves_TheSailingDeskCloses_AndTheClientSaysWhenSheArrives(bool theRoomTellsFirst)
        {
            var root = new GameObject("Departure");
            try
            {
                var coord = root.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                var hud = coord.Hud;
                void Follow(bool wasDocked) => typeof(TacSimGameCoordinator).GetMethod("FollowShip", Private).Invoke(coord, new object[] { wasDocked, true });
                typeof(TacSimGameCoordinator).GetField("_isAboardShip", Private).SetValue(coord, true);
                var cleared = ShipOf("cleared");
                string own = cleared.Str("hull_id");
                coord.TradeState.StandAboard(own, docked: true, settledPad: false, port: "ceres_port");
                Says(coord.TradeState, cleared);
                hud.OpenTradeAndSailingModal("CERES", openSailingTab: true);
                Follow(true);
                Assert.IsTrue(hud.IsTradePanelOpen, "a clearance is no departure");

                typeof(TacSimGameCoordinator).GetField("_hullIsDocked", Private).SetValue(coord, false);
                if (theRoomTellsFirst)
                {
                    coord.TradeState.StandAboard(own, docked: false, settledPad: false, port: string.Empty);
                    Follow(true);
                    Assert.IsFalse(hud.IsTradePanelOpen);
                    Assert.AreEqual("DEPARTED FOR STICKNEY YARDS", hud.FloatingCallouts.LastShownText);
                }
                var away = ShipOf("on the first leg");
                away["hull_id"] = JsonNode.FromString(own);
                Says(coord.TradeState, away);
                Follow(!theRoomTellsFirst);
                Assert.IsFalse(hud.IsTradePanelOpen);
                StringAssert.StartsWith("DEPARTED FOR STICKNEY YARDS · ARRIVES IN ", hud.FloatingCallouts.LastShownText);

                // It is told once, and a desk that is opened on the way stays.
                hud.FloatingCallouts.ResetSessionState();
                hud.OpenTradeAndSailingModal("CERES", openSailingTab: true);
                Follow(false);
                Assert.IsTrue(hud.IsTradePanelOpen);
                Assert.IsEmpty(hud.FloatingCallouts.LastShownText);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private const string CombatFrame = @"{ ""callsign"": ""Salt Moth"", ""combat"": [ { ""seq"": 1, ""kind"": ""hit"", ""arm"": ""laser"", ""count"": 1,
            ""shooter"": { ""id"": ""hull.7"", ""name"": ""Salt Moth"", ""you"": true }, ""target"": { ""id"": ""raider_1"", ""name"": ""Raider"", ""you"": false },
            ""section"": null, ""stopped_by"": null, ""text"": ""A laser shot from your ship hit Raider."" } ] }";
        private const System.Reflection.BindingFlags Private = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
    }

#if !UNITY_5_3_OR_NEWER
    public sealed partial class TacSimPortFeedTests
    {
        /// <summary>CL.32: something on the way can hold her, and no hint says so. So the ship is asked for once when her time has passed.</summary>
        [Test]
        public void AShipThatShouldBeThere_IsAskedForOnce()
        {
            OpenClient();
            float was = Time.unscaledTime;
            try
            {
                var ship = TacSimVoyageStripTests.ShipOf("on the first leg");
                _server.Frames["port.trade"]["ship"] = ship;
                _server.Change("port.trade/ship");
                Follow();
                StringAssert.EndsWith("arrives in 01:22", Trade.VoyageLine);
                _server.Asked.Clear();
                Time.unscaledTime += 80f;
                Follow();
                CollectionAssert.IsEmpty(_server.Asked);
                ship["voyage"]["eta_real_seconds"] = JsonNode.FromLong(0);
                Time.unscaledTime += 4f;
                // The windows are followed in every frame, and the answer takes its time.
                _server.LatencyMs = 1_500;
                Follow();
                Follow();
                Follow(1_500);
                CollectionAssert.AreEqual(new[] { @"port.trade {""sections"":[""ship""]}" }, _server.Asked);
                StringAssert.EndsWith("due now", Trade.VoyageLine);
                Time.unscaledTime += 600f;
                Follow();
                Assert.AreEqual(1, _server.Asked.Count);
            }
            finally
            {
                Time.unscaledTime = was;
            }
        }
    }
#endif
}
