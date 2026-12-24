using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimWaveOCOrbitalMiningTests
    {
        private GameObject _root;
        private TacSimHudController _hud;
        private SpaceFlightController _space;
        private TacSimTradeAndShipState _trade;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("WaveOCOrbitalMiningTestRoot");
            _space = _root.AddComponent<SpaceFlightController>();
            _space.BuildSpaceStage(null);
            _trade = new TacSimTradeAndShipState();
            _hud = _root.AddComponent<TacSimHudController>();
            _hud.BuildHud();
            _hud.Overlays.BindControllers(null, null, _space);
            _hud.Overlays.BindTradeState(_trade);
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null)
                Object.DestroyImmediate(_root);
        }

        [Test]
        public void SpaceFlightController_ParsesWaveOCClusterTelemetry_RockTenure_AndResetsCleanly()
        {
            var holo = JsonNode.Parse(@"{
                ""range_km"": 8.0,
                ""contacts"": [
                    { ""id"": ""ship.1"", ""kind"": ""ship"", ""you"": true, ""x_km"": 0.0, ""y_km"": 0.0, ""z_km"": 0.0, ""vx_kms"": 0.0, ""vy_kms"": 0.0, ""vz_kms"": 0.0 },
                    { ""id"": ""B"", ""kind"": ""rock"", ""spectral"": ""M-TYPE"", ""label"": ""ROCK B (M-TYPE)"", ""pinged"": true, ""tenure_kind"": ""held"", ""tenure_holder"": ""Rival Pilot"", ""contestable"": true, ""x_km"": 0.6, ""y_km"": 0.0, ""z_km"": 0.0, ""vx_kms"": 0.0, ""vy_kms"": 0.0, ""vz_kms"": 0.0 },
                    { ""id"": ""C"", ""kind"": ""rock"", ""spectral"": ""S-TYPE"", ""label"": ""ROCK C (S-TYPE)"", ""pinged"": false, ""tenure_kind"": ""open"", ""tenure_holder"": null, ""contestable"": false, ""x_km"": 2.4, ""y_km"": 0.0, ""z_km"": 0.0, ""vx_kms"": 0.0, ""vy_kms"": 0.0, ""vz_kms"": 0.0 }
                ]
            }");
            _space.ApplyHolotankFeed(holo);

            Assert.IsTrue(_space.TryGetOrbitalRockBlip("B", out var blipB));
            Assert.IsTrue(blipB.HasPinged);
            Assert.IsTrue(blipB.Pinged);
            Assert.AreEqual("held", blipB.TenureKind);
            Assert.AreEqual("Rival Pilot", blipB.TenureHolder);
            Assert.IsTrue(blipB.Contestable);

            Assert.IsTrue(_space.TryGetOrbitalRockBlip("C", out var blipC));
            Assert.IsTrue(blipC.HasPinged);
            Assert.IsFalse(blipC.Pinged);
            Assert.AreEqual("open", blipC.TenureKind);
            Assert.IsFalse(blipC.Contestable);

            var cockpit = JsonNode.Parse(@"{
                ""hull_pct"": 100,
                ""delta_v_mps"": 1200,
                ""mining"": {
                    ""cluster"": ""pallas_inclined_belt"",
                    ""cluster_label"": ""Pallas Inclined Belt"",
                    ""zone"": ""frontier"",
                    ""is_prospector"": false,
                    ""max_drones"": 4,
                    ""free_drone_slots"": 3,
                    ""frontier_bloom_heat"": 18,
                    ""hold_capacity_t"": 86,
                    ""matched_rock"": ""B"",
                    ""active_drones"": 1
                }
            }");
            _space.ApplyCockpitFeed(cockpit);

            Assert.IsTrue(_space.HasClusterMiningTelemetry);
            Assert.AreEqual("pallas_inclined_belt", _space.AuthoritativeMiningClusterId);
            Assert.AreEqual("Pallas Inclined Belt", _space.AuthoritativeMiningClusterLabel);
            Assert.AreEqual("frontier", _space.AuthoritativeMiningZone);
            Assert.IsTrue(_space.HasAuthoritativeProspectorFlag);
            Assert.IsFalse(_space.AuthoritativeIsProspector);
            Assert.AreEqual(4, _space.AuthoritativeMaxDrones);
            Assert.AreEqual(3, _space.AuthoritativeFreeDroneSlots);
            Assert.AreEqual(18, _space.AuthoritativeFrontierBloomHeat);
            Assert.AreEqual(86, _space.AuthoritativeMiningHoldCapacityTonnes);

            // Reset cleanly on refused frame.
            _space.ApplyCockpitFeed(JsonNode.Parse(@"{ ""refused"": true }"));
            Assert.IsFalse(_space.HasClusterMiningTelemetry);
            Assert.IsFalse(_space.HasAuthoritativeProspectorFlag);
            Assert.AreEqual(0, _space.AuthoritativeFrontierBloomHeat);
        }

        [Test]
        public void MissionOverlays_EnforcesProspectorDroneGuard_AndDispatchesClampedDroneCounts()
        {
            var sent = new List<string>();
            _hud.Overlays.OnCommandRequested += cmd => sent.Add(cmd);

            _space.ApplyHolotankFeed(JsonNode.Parse(@"{
                ""range_km"": 8.0,
                ""contacts"": [
                    { ""id"": ""ship.1"", ""kind"": ""ship"", ""you"": true, ""x_km"": 0.0, ""y_km"": 0.0, ""z_km"": 0.0 },
                    { ""id"": ""B"", ""kind"": ""rock"", ""spectral"": ""M-TYPE"", ""label"": ""ROCK B (M-TYPE)"", ""pinged"": true, ""tenure_kind"": ""held"", ""tenure_holder"": ""Rival Pilot"", ""contestable"": true, ""x_km"": 0.6, ""y_km"": 0.0, ""z_km"": 0.0 }
                ]
            }"));

            // Standard hull (`is_prospector: false`) blocks collector drone launches cleanly.
            _space.ApplyCockpitFeed(JsonNode.Parse(@"{
                ""hull_pct"": 100,
                ""delta_v_mps"": 1200,
                ""mining"": {
                    ""cluster"": ""pallas_inclined_belt"",
                    ""zone"": ""frontier"",
                    ""is_prospector"": false,
                    ""max_drones"": 4,
                    ""free_drone_slots"": 4,
                    ""frontier_bloom_heat"": 18,
                    ""matched_rock"": ""B"",
                    ""active_drones"": 0
                }
            }"));
            _hud.Overlays.SetHelmSeatedVisible(true);
            _hud.Overlays.UpdateOrbitalTargetReadout("B", "", matchedRockId: "B", rockRangeMeters: 600.0, rockRelSpeedMps: 0.5);

            Assert.IsTrue(_hud.Overlays.IsOrbitalProspectorRequired);
            Assert.IsFalse(_hud.Overlays.IsOrbitalCollarDronesInteractable);
            Assert.IsFalse(_hud.Overlays.IsOrbitalCollarFullDronesInteractable);
            Assert.IsFalse(_hud.Overlays.TriggerOrbitalCollarDronesForTests());
            Assert.IsEmpty(sent);

            // Prospector hull (`is_prospector: true`, 1 active drone -> 3 free slots) allows exact 1..3 count selection.
            _space.ApplyCockpitFeed(JsonNode.Parse(@"{
                ""hull_pct"": 100,
                ""delta_v_mps"": 1200,
                ""mining"": {
                    ""cluster"": ""pallas_inclined_belt"",
                    ""zone"": ""frontier"",
                    ""is_prospector"": true,
                    ""max_drones"": 4,
                    ""free_drone_slots"": 3,
                    ""matched_rock"": ""B"",
                    ""active_drones"": 1
                }
            }"));
            _hud.Overlays.UpdateOrbitalTargetReadout("B", "", matchedRockId: "B", rockRangeMeters: 600.0, rockRelSpeedMps: 0.5);

            Assert.IsFalse(_hud.Overlays.IsOrbitalProspectorRequired);
            Assert.IsTrue(_hud.Overlays.IsOrbitalCollarDronesInteractable);
            _hud.Overlays.SetCollectorDroneCount(2);
            Assert.AreEqual(2, _hud.Overlays.SelectedCollectorDroneCount);
            Assert.IsTrue(_hud.Overlays.TriggerOrbitalCollarDronesForTests());
            Assert.AreEqual("space:mine_drones:2", sent[sent.Count - 1]);

            // Requesting 4 clamps cleanly to 3 free bay slots and resolves to `+mine/drones B 3`.
            _hud.Overlays.SetCollectorDroneCount(4);
            Assert.AreEqual(3, _hud.Overlays.SelectedCollectorDroneCount);
            Assert.IsTrue(_hud.Overlays.TriggerOrbitalCollarDronesForTests());
            string uiAction = sent[sent.Count - 1];
            Assert.AreEqual("space:mine_drones:3", uiAction);
            string wire = TacSimGameCoordinator.ResolveOrbitalMiningCommand(uiAction, "B", true, "B", out string refusal);
            Assert.IsNull(refusal);
            Assert.AreEqual("+mine/drones B 3", wire);
        }

        [Test]
        public void TradeState_OrbitalOreHoldReturn_ComputesRawVsWorksMillingUplift()
        {
            _trade.ApplyStowageAmbient(new TacSimStowageAmbient
            {
                CargoKg = 20000L,
                CargoLimitKg = 86000L
            });
            _trade.CargoLots.Clear();
            _trade.CargoLots.Add(new HoldCargoLot
            {
                GoodId = "metal_ore",
                Label = "Metal Ore",
                Quantity = 20,
                UnitMassKg = 1000,
                TotalMassKg = 20000
            });

            Assert.IsTrue(_trade.TryEvaluateOrbitalOreHoldReturn(out var ret));
            Assert.AreEqual(140000L, ret.EstGrossMinor);
            Assert.AreEqual(224000L, ret.RefinedEstGrossMinor); // 8 t of metals at the 280 cr that Kasei posts
            Assert.AreEqual(84000L, ret.RefinedUpliftMinor);
            Assert.AreEqual("metals", ret.RecommendedWorksRecipeId);
            Assert.AreEqual(2, ret.RecommendedWorksBatches);
            Assert.AreEqual("Mill +840cr before works fee @ Works (2x metals)", ret.RecommendedWorksSummary);
            Assert.AreEqual("+works/quote metals 2", ret.RecommendedWorksCommand);
        }
    }
}
