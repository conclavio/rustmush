using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Arena;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.Surface;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>
    /// Review PR 5 comprehensive tests covering `B-167`–`B-170`, `B-192`–`B-197`, `B-208`–`B-210`,
    /// `T-20` (blessed JSON fixtures in Unity), `T-21` (replay scorecard), `T-23` (parity), and `T-25`
    /// (`PrefabFittingHelper` + windowed `TacSimTacticalMinimap`).
    /// </summary>
    public sealed class TacSimReviewPR5Tests
    {
        private static string FindRepoRoot()
        {
            string dir = TestContext.CurrentContext.TestDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                if (Directory.Exists(Path.Combine(dir, "web", "src", "lib", "fixtures")) &&
                    Directory.Exists(Path.Combine(dir, "unity", "Assets", "_TacSim")))
                {
                    return dir;
                }
                dir = Path.GetDirectoryName(dir);
            }
            Assert.Fail("Could not locate repository root from TestDirectory: " + TestContext.CurrentContext.TestDirectory);
            return string.Empty;
        }

        [Test]
        public void T20_BlessedServerJsonFixtures_DecodeCleanlyAcrossUnityModels()
        {
            string root = FindRepoRoot();

            // 1. port_trade.json -> TacSimTradeAndShipState
            string portTradeJson = File.ReadAllText(Path.Combine(root, "web", "src", "lib", "fixtures", "port", "port_trade.json"));
            var tradeState = new TacSimTradeAndShipState();
            tradeState.ApplyPortTradeFeed(JsonNode.Parse(portTradeJson));
            // Each value under the key that the server sends it by (B-355).
            Assert.AreEqual("ceres", tradeState.ActiveVenue);
            Assert.AreEqual("25000.00cr", tradeState.CreditsText);
            // The client can also read the sum out of its text, so the number is checked without the text.
            var numberOnly = new TacSimTradeAndShipState();
            numberOnly.ApplyPortTradeFeed(JsonNode.Parse(portTradeJson.Replace(@"""balance_text"": ""25000.00cr""", @"""balance_text"": """"")));
            Assert.AreEqual(2_500_000L, numberOnly.CreditsMinor);
            Assert.AreEqual("#411", tradeState.ShipHullId);
            Assert.AreEqual("Salt Moth", tradeState.ShipHullName);
            Assert.AreEqual("Dray", tradeState.ShipHullClass);
            Assert.AreEqual("ceres_port", tradeState.ShipDockedPort);
            Assert.AreEqual(100, tradeState.HoldMassLimitTonnes);
            var held = tradeState.CargoLots.Single();
            Assert.AreEqual(("metals", 3, 3000L), (held.GoodId, held.Quantity, held.TotalMassKg));
            Assert.AreEqual(20, tradeState.Listings.Count);
            Assert.AreEqual(9UL, tradeState.NextAfterListingId);
            var ask = tradeState.Listings.Single(l => l.ListingId == 63);
            Assert.AreEqual(("metals", 4000, 20_000L, false, true), (ask.GoodCode, ask.Quantity, ask.UnitPriceMinor, ask.IsWantedBid, ask.IsFunded));
            Assert.IsTrue(tradeState.Listings.Single(l => l.ListingId == 18).IsWantedBid);
            var quotes = (HashSet<ulong>)typeof(TacSimTradeAndShipState)
                .GetField("_knownOpenQuoteIds", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(tradeState);
            CollectionAssert.AreEqual(new[] { 1UL }, quotes);
            Assert.AreEqual(11, tradeState.BerthDockedHulls.Count);
            Assert.AreEqual("#411 FPC-D-0401 Salt Moth", $"{tradeState.BerthDockedHulls[0].Id} {tradeState.BerthDockedHulls[0].Mark} {tradeState.BerthDockedHulls[0].Name}");

            // 2. replay.json -> TacSimArenaReplayModel
            string replayJson = File.ReadAllText(Path.Combine(root, "web", "src", "lib", "fixtures", "replay", "replay.json"));
            Assert.IsTrue(TacSimArenaReplayModel.TryDecodeReplayDocument(JsonNode.Parse(replayJson), out var replayDoc));
            Assert.AreEqual(7UL, replayDoc.MatchId);
            Assert.AreEqual(4, replayDoc.Roster.Count);
            Assert.AreEqual(1, replayDoc.Destroyed.Count);

            // The recorded match that all three clients are held to (doc 53 unit CL.16): this client prints
            // the server's score, which the rows of the document do not add up to.
            string scoreJson = File.ReadAllText(Path.Combine(root, "web", "src", "lib", "fixtures", "replay", "replay_score.json"));
            Assert.IsTrue(TacSimArenaReplayModel.TryDecodeReplayDocument(JsonNode.Parse(scoreJson), out var scored));
            CollectionAssert.AreEqual(
                new[] { "5/9 shots hit (55%), 1 kill", "1/2 shots hit (50%), 1 kill", "1/4 shots hit (25%), 0 kills", "no shots" },
                scored.Score.Units);
            Assert.AreEqual("Red: 6/11 shots hit (54%), 2 kills", scored.Score.Red);
            Assert.AreEqual("Blue: 1/4 shots hit (25%), 0 kills", scored.Score.Blue);
            Assert.AreEqual("Top Gun: RA, 5/9 shots hit (55%), 1 kill", scored.Score.Best);
            Assert.AreEqual(0, scored.Score.BestUnit);
            Assert.AreEqual(
                "Match 7 [hold]: red won (blue eliminated). Red, 2 of 2 left: 6/11 shots hit (54%), 2 kills. " +
                "Blue, 1 of 2 left: 1/4 shots hit (25%), 0 kills. Top Gun: RA, 5/9 shots hit (55%), 1 kill.",
                scored.Score.Report);
            Assert.IsTrue(TacSimArenaReplayModel.TryDecodeReplayDocument(
                JsonNode.Parse(scoreJson.Replace("\"best_unit\": 0", "\"best_unit\": null")), out var nobody));
            Assert.AreEqual(-1, nobody.Score.BestUnit);

            // 3. cockpit_frame.json -> OocArenaController
            string cockpitJson = File.ReadAllText(Path.Combine(root, "web", "src", "lib", "fixtures", "cockpit", "cockpit_frame.json"));
            var arenaGo = new GameObject("T20_Arena");
            try
            {
                var arena = arenaGo.AddComponent<OocArenaController>();
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(cockpitJson));
                Assert.IsFalse(string.IsNullOrEmpty(arena.State.Callsign), "cockpit_frame.json must hydrate Callsign");
                // One frame of the match is enough, so a client opened again shows the same score (CL.16).
                Assert.AreEqual("2/3 shots hit (66%), 0 kills", arena.State.ScoreText);
            }
            finally
            {
                Object.DestroyImmediate(arenaGo);
            }

            // 4. body_ground.json + site_map_512_drive.json + site_map_512_site.json
            string bodyGroundJson = File.ReadAllText(Path.Combine(root, "web", "src", "lib", "fixtures", "site", "body_ground.json"));
            Assert.IsTrue(JsonNode.Parse(bodyGroundJson).IsObject);

            string driveJson = File.ReadAllText(Path.Combine(root, "unity", "Assets", "_TacSim", "Scripts", "Tests", "Fixtures~", "site_map_512_drive.json"));
            var driveGrid = TacSimTerrainDecoder.DecodeSiteMapFrame(JsonNode.Parse(driveJson));
            Assert.IsNotNull(driveGrid);
            Assert.AreEqual(242, driveGrid.OriginCellX);
            Assert.AreEqual(238, driveGrid.OriginCellY);
            Assert.AreEqual(1, driveGrid.SpanCells);

            string siteJson = File.ReadAllText(Path.Combine(root, "unity", "Assets", "_TacSim", "Scripts", "Tests", "Fixtures~", "site_map_512_site.json"));
            var siteGrid = TacSimTerrainDecoder.DecodeSiteMapFrame(JsonNode.Parse(siteJson));
            Assert.IsNotNull(siteGrid);
            Assert.AreEqual(0, siteGrid.OriginCellX);
            Assert.AreEqual(0, siteGrid.OriginCellY);
            Assert.AreEqual(16, siteGrid.SpanCells);
        }

        [Test]
        public void B169_T25_SurfaceMinimapWindowedOriginAndSpan_ProjectsAndClicksExactSiteCells()
        {
            string root = FindRepoRoot();
            string driveJson = File.ReadAllText(Path.Combine(root, "unity", "Assets", "_TacSim", "Scripts", "Tests", "Fixtures~", "site_map_512_drive.json"));
            string siteJson = File.ReadAllText(Path.Combine(root, "unity", "Assets", "_TacSim", "Scripts", "Tests", "Fixtures~", "site_map_512_site.json"));

            var rootGo = new GameObject("B169_SurfaceMinimap");
            try
            {
                var surface = rootGo.AddComponent<SurfaceMiningController>();
                var minimap = rootGo.AddComponent<TacSimTacticalMinimap>();
                minimap.BuildMinimap(rootGo.transform, null);
                minimap.BindWorldSources(null, null, null, surface, null);

                int clickedX = -1, clickedY = -1;
                minimap.OnSurfaceCellClicked += (x, y) => { clickedX = x; clickedY = y; };

                // 1. Windowed 29x29 drive map: origin=(242, 238), span=1, rig=(256, 252)
                surface.ApplySiteMapFrame(JsonNode.Parse(driveJson));
                minimap.SyncMinimap(TacSimActiveStage.PlanetarySurface, Vector3.zero, 0f, false, forceRedraw: true);
                Assert.IsTrue(minimap.HandleClickAtUv(new Vector2(0.5f, 0.5f)));
                Assert.AreEqual(256, clickedX, "Windowed drive map center click must resolve to site X=256 (not raw 14)");
                Assert.AreEqual(252, clickedY, "Windowed drive map center click must resolve to site Y=252 (not raw 14)");

                // 2. Full-site 32x32 map with span=16: origin=(0, 0), covers [0..511]
                surface.ApplySiteMapFrame(JsonNode.Parse(siteJson));
                minimap.SyncMinimap(TacSimActiveStage.PlanetarySurface, Vector3.zero, 0f, false, forceRedraw: true);
                Assert.IsTrue(minimap.HandleClickAtUv(new Vector2(0.5f, 0.5f)));
                Assert.AreEqual(256, clickedX, "Span-16 site map center click must resolve to site X=256");
                Assert.AreEqual(256, clickedY, "Span-16 site map center click must resolve to site Y=256");
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void B167_B168_B195_B196_SpaceBubbleFlagResetRefusedAndNeutralLabels()
        {
            var rootGo = new GameObject("B167_Space");
            try
            {
                var space = rootGo.AddComponent<SpaceFlightController>();
                space.BuildSpaceStage(null);
                var overlays = rootGo.AddComponent<TacSimMissionOverlays>();
                overlays.BindControllers(null, null, space);
                overlays.BuildOverlays(rootGo.transform, null);
                overlays.SetHelmSeatedVisible(true);

                // B-167: Tier-1 asteroid cluster has non-empty holotank.title + rock contacts, NO fire block -> NOT in combat bubble!
                space.ApplyHolotankFeed(JsonNode.Parse(@"{
                    ""title"": ""DRAY-01 (CERES HALO)"",
                    ""range_km"": 100,
                    ""contacts"": [
                        { ""id"": ""self"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""A"", ""kind"": ""rock"", ""label"": ""Rock A [S-TYPE]"", ""x_km"": 3, ""y_km"": 0, ""z_km"": 0, ""vx_kms"": 0.015, ""vy_kms"": 0, ""vz_kms"": 0 }
                    ]
                }"));
                space.ApplyCockpitFeed(JsonNode.Parse(@"{
                    ""seated"": true, ""hull_pct"": 90, ""disabled"": false, ""hull_status"": ""operational"",
                    ""delta_v_mps"": 250, ""speed_mps"": 12,
                    ""mining"": { ""cluster"": ""ceres_halo"", ""approaching_rock"": ""A"", ""active_drones"": 1, ""laser"": { ""rock"": ""A"", ""family"": ""metals"" } }
                }"));
                Assert.IsFalse(space.IsInActiveSpaceBubble(), "B-167: Tier-1 cluster with title + rocks must NOT flag active combat bubble");
                Assert.IsTrue(space.TryGetRockRelSpeedMps("A", out double rockSpd));
                Assert.AreEqual(15.0, rockSpd, 0.2, "B-196: Rock relative speed must compute from blip velocity");

                space.ApplyBridgeState(JsonNode.Parse(@"{ ""mode"": ""free_flight"" }"));
                var sent = new List<string>();
                overlays.OnCommandRequested += c => sent.Add(c);
                Assert.IsTrue(overlays.ClickSpaceEvadeUpForTests());
                CollectionAssert.AreEqual(new[] { "+helm/burn 0,0,5 10" }, sent, "B-167: Decoupled Tier-1 cluster must emit +helm/burn");

                // B-168: Disabled hull + mining wing telemetry must clear cleanly on ResetSessionState()
                space.ApplyCockpitFeed(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 40, ""disabled"": true, ""hull_status"": ""disabled"" }"));
                Assert.IsTrue(space.IsHullWrecked);
                space.ResetSessionState();
                Assert.IsFalse(space.HasExplicitHullDisabled);
                Assert.IsFalse(space.IsExplicitHullDisabled);
                Assert.IsFalse(space.IsHullWrecked, "B-168: ResetSessionState must clear explicit hull disabled state");
                Assert.AreEqual(string.Empty, space.AuthoritativeMiningLaserRockId);
                Assert.AreEqual(0, space.AuthoritativeActiveDroneCount);

                // B-195: refused holotank clears stale blips & BubbleTitle; refused cockpit clears fire block
                space.ApplyHolotankFeed(JsonNode.Parse(@"{
                    ""title"": ""INTERDICTION"",
                    ""range_km"": 100,
                    ""contacts"": [
                        { ""id"": ""self"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""cust_1"", ""label"": ""Customs"", ""kind"": ""ship"", ""relation"": ""neutral"", ""locked"": true, ""x_km"": 8, ""y_km"": 0, ""z_km"": 0 }
                    ]
                }"));
                space.ApplyCockpitFeed(JsonNode.Parse(@"{
                    ""seated"": true, ""mode"": ""bubble"", ""hull_pct"": 100, ""delta_v_mps"": 300,
                    ""fire"": { ""lock_id"": ""cust_1"", ""lock"": { ""id"": ""cust_1"", ""label"": ""Customs"", ""range_m"": 8000, ""facet"": ""front"" }, ""mounts"": [] }
                }"));
                Assert.IsTrue(space.IsInActiveSpaceBubble());
                Assert.AreEqual("neutral", space.LockTetherState, "B-196: Neutral lock tether must be neutral, not hostile/weapons_hot");

                // B-196: Neutral lock labels in SpaceFireCard & AlphaStrike
                overlays.RefreshSpaceFireCard();
                StringAssert.Contains("[NEUTRAL]", overlays.SpaceLockSummaryText);
                StringAssert.DoesNotContain("[FRIENDLY]", overlays.SpaceLockSummaryText);

                // B-196: B-31 hull.<N> normalization
                Assert.AreEqual("+helm/tow #42", TacSimSpaceCombatTactics.BuildSalvageTowCommand("hull.42", release: false));

                // B-196: B-30 BridgeSeatHasChannel permissions
                Assert.IsTrue(TacSimSpaceCombatTactics.BridgeSeatHasChannel("helm", "movement"));
                Assert.IsFalse(TacSimSpaceCombatTactics.BridgeSeatHasChannel("helm", "fire"));
                Assert.IsTrue(TacSimSpaceCombatTactics.BridgeSeatHasChannel("tactical", "fire"));
                Assert.IsFalse(TacSimSpaceCombatTactics.BridgeSeatHasChannel("tactical", "movement"));

                // B-195: refused clears stale holotank & cockpit
                space.ApplyHolotankFeed(JsonNode.Parse(@"{ ""refused"": true }"));
                Assert.AreEqual(0, space.RadarBlips.Count);
                Assert.AreEqual(string.Empty, space.BubbleTitle);
                space.ApplyCockpitFeed(JsonNode.Parse(@"{ ""refused"": true }"));
                Assert.IsFalse(space.HasAuthoritativeFireBlock);
                Assert.AreEqual(string.Empty, space.LockedContactId);
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void B170_B195_ShipInteriorHolotank_TorpedoRelationNeutralLockAndReset()
        {
            var rootGo = new GameObject("B170_ShipInterior");
            try
            {
                var ship = rootGo.AddComponent<ShipInteriorController>();
                ship.BuildInterior(null, null);

                // Feed hostile torpedo aimed at wingman + locked neutral ship inside PDC range
                ship.PopulateHoloBlips(JsonNode.Parse(@"{
                    ""range_km"": 100,
                    ""pdc_range_km"": 15,
                    ""lock"": ""cust_1"",
                    ""contacts"": [
                        { ""id"": ""self"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""cust_1"", ""label"": ""Customs"", ""kind"": ""ship"", ""relation"": ""neutral"", ""locked"": true, ""x_km"": 8, ""y_km"": 0, ""z_km"": 0 }
                    ],
                    ""torpedoes"": [
                        { ""id"": ""t1"", ""relation"": ""hostile"", ""x_km"": 10, ""y_km"": 0, ""z_km"": 0, ""target_x_km"": 40, ""target_y_km"": 0, ""target_z_km"": 0, ""tti_s"": 7 },
                        { ""id"": ""t2"", ""x_km"": 12, ""y_km"": 0, ""z_km"": 0, ""target_x_km"": 12, ""target_y_km"": 0, ""target_z_km"": 0, ""tti_s"": 11 },
                        { ""id"": ""t3"", ""relation"": ""friendly"", ""x_km"": 14, ""y_km"": 4, ""z_km"": 0, ""target_x_km"": 50, ""target_y_km"": 4, ""target_z_km"": 0, ""tti_s"": 15 }
                    ]
                }"));
                Assert.AreEqual("neutral", ship.HoloLockTetherState);
                Assert.IsFalse(ship.IsHoloLockedContactInPdc, "B-170: Neutral ship must not trigger [IN PDC]");
                Assert.AreEqual(2, ship.HoloInboundTorpedoCount, "B-170: Hostile wingman torp + undetected torp must count as inbound");
                Assert.AreEqual(ShipAlertLevel.RedAlert, ship.ActiveAlertLevel);

                // B-195: ResetSessionState clears wrecked holotank & remote avatars
                ship.SetHoloHullWrecked(true);
                ship.ApplyRemoteAvatar("#88", TacSimAvatarProfile.CreateDefault());
                Assert.AreEqual(1, ship.RemoteAvatarCountForTests);
                ship.ResetSessionState();
                Assert.AreEqual(0, ship.RemoteAvatarCountForTests);
                Assert.AreEqual(ShipAlertLevel.Normal, ship.ActiveAlertLevel);
                StringAssert.DoesNotContain("HULL WRECKED", ship.HoloStatusBannerText);
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void B194_B197_B208_T25_MinimapHeatGuardClusterRankingAndPrefabFittingHelper()
        {
            // B-197 / B-40: Heat guard allows firing when runningHeat + heat == HeatMax
            var st = new ArenaCockpitState
            {
                Heat = 60,
                HeatMax = 100,
                Overheated = false,
                LockedDesignator = "B1"
            };
            st.Weapons.Add(new ArenaWeaponSlotState { Id = "w1", Ready = true, Rounds = 10, RoundsMax = 20, HitPercent = 75, HeatPerShot = 40, MaxRangeM = 500f });
            var volley = TacSimGroundCombatTactics.EvaluateGroundVolleyPlan(st, 200f);
            Assert.AreEqual(1, volley.SafeCount, "B-197/B-40: Exact heat == heat_max must remain safe to fire");

            // B-194: Minimap sub-10 km rings decimal formatting & neutral lock badge & sparse floor stepping
            var rootGo = new GameObject("B194_Minimap");
            try
            {
                var space = rootGo.AddComponent<SpaceFlightController>();
                space.BuildSpaceStage(null);
                space.ApplyHolotankFeed(JsonNode.Parse(@"{
                    ""range_km"": 8,
                    ""pdc_range_km"": 5,
                    ""lock"": ""cust_1"",
                    ""contacts"": [
                        { ""id"": ""self"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""cust_1"", ""label"": ""Customs"", ""kind"": ""ship"", ""relation"": ""neutral"", ""locked"": true, ""x_km"": 3, ""y_km"": 0, ""z_km"": 0 }
                    ]
                }"));
                var minimap = rootGo.AddComponent<TacSimTacticalMinimap>();
                minimap.BuildMinimap(rootGo.transform, null);
                minimap.BindWorldSources(null, null, space, null, null);
                minimap.SyncMinimap(TacSimActiveStage.ShipHelmSeated, Vector3.zero, 0f, false, forceRedraw: true);
                StringAssert.Contains("[NEUTRAL]", minimap.HeaderText);
                StringAssert.DoesNotContain("[ALLY]", minimap.HeaderText);
                StringAssert.DoesNotContain("[IN PDC]", minimap.HeaderText);
                Assert.IsFalse(minimap.LastSpaceMinimapSpinalOnBore, "B-194: Neutral lock must not turn boresight emerald");
                StringAssert.Contains("2.8/", minimap.SpaceRadarRingsScaleSnapshot, "B-194: Sub-10 km rings preserve decimal");
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
            }

            // B-208: Unity distance-aware cluster ranking mirrors Web twin
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""ship"": { ""hull_id"": ""#10"", ""hull_name"": ""Dray"", ""stowage"": { ""cargo_kg"": 0, ""cargo_limit_kg"": 100000 } },
                ""market_bulletins"": {
                    ""published_ic_day"": 5,
                    ""by_good"": {
                        ""metal_ore"": [{ ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 15000, ""best_bid_qty"": 100 }],
                        ""strategic_ore"": [{ ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 15000, ""best_bid_qty"": 100 }]
                    }
                }
            }"));
            var routes = new List<SolarChartRoute>
            {
                new SolarChartRoute { To = "ceres", Body = "ceres", Loaded = new SolarChartPassage { TotalSeconds = 18000, BurnTonnes = 40 } },
                new SolarChartRoute { To = "pallas", Body = "pallas", Loaded = new SolarChartPassage { TotalSeconds = 20000, BurnTonnes = 45 } }
            };
            var fromTitan = trade.EvaluateOrbitalMiningClusters("titan", routes);
            Assert.AreEqual("saturn_b_ring_edge", fromTitan[0].ClusterId, "B-208: From Titan with high transit fuel, local Saturn B-Ring Edge ranks #1");

            // T-25: PrefabFittingHelper SpawnGrounded, SpawnCentered, collider stripping, and TryComputeRendererBounds
            var prefab = GameObject.CreatePrimitive(PrimitiveType.Cube);
            prefab.GetComponent<MeshRenderer>().bounds = new Bounds(Vector3.zero, Vector3.one);
            var parentGo = new GameObject("T25_Parent");
            try
            {
                var grounded = PrefabFittingHelper.SpawnGrounded(prefab, parentGo.transform, "GroundedBox", new Vector3(10f, 2f, -5f), Quaternion.identity, targetHeightM: 2f, keepColliders: false);
                Assert.IsNotNull(grounded);
                Assert.IsFalse(grounded.GetComponent<Collider>().enabled, "T-25: keepColliders=false must disable collider");
                Assert.IsTrue(PrefabFittingHelper.TryComputeRendererBounds(grounded, out _));

                var centered = PrefabFittingHelper.SpawnCentered(prefab, parentGo.transform, "CenteredBox", new Vector3(0f, 5f, 0f), Quaternion.Euler(0f, 45f, 0f), maxDimensionM: 4f, keepColliders: true);
                Assert.IsNotNull(centered);
                Assert.IsTrue(centered.GetComponent<Collider>().enabled, "T-25: keepColliders=true must preserve collider");
                PrefabFittingHelper.ClearCache();
            }
            finally
            {
                Object.DestroyImmediate(parentGo);
                Object.DestroyImmediate(prefab);
            }
        }
    }
}
