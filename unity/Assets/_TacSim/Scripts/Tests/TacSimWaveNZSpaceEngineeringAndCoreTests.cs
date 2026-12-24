using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Space;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimWaveNZSpaceEngineeringAndCoreTests
    {
        private GameObject _root;
        private SpaceFlightController _space;
        private TacSimMissionOverlays _overlays;
        private TacSimHudController _hud;
        private TacSimEconomyPanels _panels;
        private TacSimTradeAndShipState _trade;
        private readonly List<string> _spaceCmds = new List<string>();
        private readonly List<string> _hudCmds = new List<string>();

        [SetUp]
        public void SetUp()
        {
            _spaceCmds.Clear();
            _hudCmds.Clear();
            _root = new GameObject("WaveNZTestRoot");

            _space = _root.AddComponent<SpaceFlightController>();
            _space.BuildSpaceStage(null);

            _trade = new TacSimTradeAndShipState();
            _trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""stickney"",
                ""port_name"": ""Stickney Yards"",
                ""credits_minor"": 5000000,
                ""balance_text"": ""50,000.00cr"",
                ""ship"": {
                    ""hull_id"": ""#42"",
                    ""name"": ""Slack Water"",
                    ""hull_class"": ""Dray"",
                    ""docked"": true
                }
            }"));

            _hud = _root.AddComponent<TacSimHudController>();
            _hud.OnCommandSubmitted += cmd => _hudCmds.Add(cmd);
            _hud.BuildHud();
            _hud.BindTradeState(_trade);
            _hud.SwitchTradeTerminalTab(TradeTerminalTab.Industry, autoQuery: false);
            _panels = _hud.EconomyPanels;

            _overlays = _hud.Overlays;
            _overlays.BindControllers(null, null, _space);
            _overlays.SetHelmSeatedVisible(true);
            _overlays.OnCommandRequested += cmd => _spaceCmds.Add(cmd);
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.DestroyImmediate(_root);
        }

        [Test]
        public void SpaceFlightController_DecodesEngineeringTelemetry_AndResetsCleanly()
        {
            _space.ApplyCockpitWithOrders(JsonNode.Parse(@"{
                ""seated"": true,
                ""hull_pct"": 72,
                ""disabled"": false,
                ""hull_status"": ""operational"",
                ""heat_permille"": 820,
                ""delta_v_mps"": 320,
                ""propellant_kg"": 600,
                ""crits"": [""radiator"", ""pdc"", ""radiator""],
                ""decoys_remaining"": 3,
                ""active_decoy_ms"": 11200,
                ""pdc_mode"": ""AUTO""
            }"));

            Assert.IsTrue(_space.HasPropellantKg);
            Assert.AreEqual(600, _space.PropellantKg);
            Assert.IsTrue(_space.HasDecoysRemaining);
            Assert.AreEqual(3, _space.DecoysRemaining);
            Assert.AreEqual(11200, _space.ActiveDecoyMs);
            CollectionAssert.AreEqual(new[] { "radiator", "pdc" }, _space.ActiveSubsystemCrits);

            _space.ResetSessionState();
            Assert.IsFalse(_space.HasPropellantKg);
            Assert.AreEqual(0, _space.PropellantKg);
            Assert.IsFalse(_space.HasDecoysRemaining);
            Assert.AreEqual(0, _space.DecoysRemaining);
            Assert.AreEqual(0, _space.ActiveDecoyMs);
            Assert.AreEqual(0, _space.ActiveSubsystemCrits.Count);
        }

        [Test]
        public void MissionOverlays_SpaceEngineeringControls_FollowTheRowsOfTheirOrders()
        {
            _space.ApplyCockpitWithOrders(JsonNode.Parse(@"{
                ""seated"": true,
                ""hull_pct"": 68,
                ""disabled"": false,
                ""hull_status"": ""operational"",
                ""heat_permille"": 790,
                ""delta_v_mps"": 210,
                ""propellant_kg"": 600,
                ""crits"": [""radiator"", ""pdc""],
                ""decoys_remaining"": 2,
                ""active_decoy_ms"": 9500,
                ""pdc_mode"": ""AUTO"",
                ""fire"": { ""mounts"": [], ""lock_id"": null }
            }"));

            // Engineering seat: can repair & vent coolant, cannot launch decoys.
            const string notYours = "Your bridge station does not control that channel.";
            _space.ApplyBridgeState(JsonNode.Parse(@"{ ""bridge"": { ""seat"": ""engineering"", ""assigned"": true } }").WithOrders(("+tac/decoy", notYours)));
            _overlays.RefreshSpaceFireCard();
            Assert.IsTrue(
                _overlays.IsSpaceCritRepairInteractable,
                $"crits={_space.ActiveSubsystemCrits.Count} hasVitals={_space.HasHullVitals} hasFire={_space.HasAuthoritativeFireBlock} wrecked={_space.IsHullWrecked} dock={_space.IsDockingActive} seat='{_space.ActiveBridgeSeat}' cmd='{_overlays.SpaceCritRepairCommandSnapshot}' eng='{_overlays.SpaceEngineeringSummarySnapshot}'");
            Assert.IsTrue(_overlays.IsSpaceCoolantInteractable);
            Assert.IsFalse(_overlays.IsSpaceDecoyInteractable);
            Assert.AreEqual("+helm/repair radiator", _overlays.SpaceCritRepairCommandSnapshot);
            StringAssert.Contains("RADIATOR", _overlays.SpaceEngineeringSummarySnapshot);
            StringAssert.Contains("PROP 600 kg", _overlays.SpaceEngineeringSummarySnapshot);
            StringAssert.Contains("ECM ACTIVE 10s", _overlays.SpaceEngineeringSummarySnapshot);

            Assert.IsTrue(_overlays.TryTriggerSpaceCritRepair("pdc"));
            Assert.IsTrue(_overlays.TryTriggerSpaceCoolant());
            Assert.IsFalse(_overlays.TryTriggerSpaceDecoy());
            CollectionAssert.AreEqual(new[] { "+helm/repair pdc", "+helm/coolant" }, _spaceCmds);

            // EW seat: can deploy ECM decoy, cannot repair or vent coolant.
            _spaceCmds.Clear();
            _space.ApplyBridgeState(JsonNode.Parse(@"{ ""bridge"": { ""seat"": ""ew"", ""assigned"": true } }")
                .WithOrders(("+helm/repair", notYours), ("+helm/coolant", notYours)));
            _overlays.RefreshSpaceFireCard();
            Assert.IsTrue(_overlays.IsSpaceDecoyInteractable);
            Assert.IsFalse(_overlays.IsSpaceCritRepairInteractable || _overlays.IsSpaceCoolantInteractable);
            Assert.IsFalse(_overlays.TryTriggerSpaceCritRepair() || _overlays.TryTriggerSpaceCoolant());
            Assert.IsTrue(_overlays.TryTriggerSpaceDecoy());
            CollectionAssert.AreEqual(new[] { "+tac/decoy" }, _spaceCmds);

            // The server refuses coolant without propellant, and a decoy while one is up.
            _spaceCmds.Clear();
            _space.ApplyCockpitFeed(JsonNode.Parse(@"{
                ""seated"": true,
                ""bridge"": { ""seat"": ""command"", ""assigned"": true },
                ""hull_pct"": 80,
                ""heat_permille"": 650,
                ""propellant_kg"": 150,
                ""crits"": [""sensor""],
                ""decoys_remaining"": 2,
                ""active_decoy_ms"": 9000
            }").WithOrders(("+helm/coolant", "Coolant needs 250 kg of propellant."), ("+tac/decoy", "A decoy is up.")));
            _overlays.RefreshSpaceFireCard();
            Assert.IsFalse(_overlays.IsSpaceCoolantInteractable || _overlays.IsSpaceDecoyInteractable);
            Assert.IsFalse(_overlays.TryTriggerSpaceCoolant() || _overlays.TryTriggerSpaceDecoy());
            Assert.IsTrue(_overlays.IsSpaceCritRepairInteractable);
            Assert.IsTrue(_overlays.TryTriggerSpaceCritRepair());
            CollectionAssert.AreEqual(new[] { "+helm/repair sensor" }, _spaceCmds);
        }

    }
}
