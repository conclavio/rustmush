using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave VM (PR 200 MILESTONE): Frozen Quest Catalog Bounds + 1:1 Wall-Time Space Combat Mounts.
    /// </summary>
    public sealed class TacSimWaveVMQuestCatalogBoundsAndSpaceWeaponsMountsTests
    {
        private static TacSimTradeAndShipState BuildWaveVMTradeFixture(string venue = "ceres")
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true,
                ""venue"": ""{venue}"",
                ""credits_minor"": 500000,
                ""balance_text"": ""5,000.00cr"",
                ""listings"": [],
                ""ship"": {{
                    ""hull_id"": ""#12"",
                    ""hull_name"": ""Salt Moth"",
                    ""hull_class"": ""corvette"",
                    ""docked"": true,
                    ""port"": ""{venue}""
                }}
            }}"));
            return trade;
        }

        [Test]
        public void FrozenQuestCatalogBoundsAdvisor_ReportsQuestCapsCheckpointsRestartsRevisionAndObjectives()
        {
            var qst = TacSimEconomyParsers.BuildFrozenQuestCatalogBoundsRulesAdvisor(BuildWaveVMTradeFixture());
            Assert.AreEqual("frozen_quest_catalog_bounds_rules_ready", qst.Status);
            Assert.AreEqual(1, qst.SchemaVersion);
            Assert.AreEqual(128, qst.MaxQuests);
            Assert.AreEqual(8, qst.MaxQuestsPerNpc);
            Assert.AreEqual(8, qst.MaxCheckpoints);
            Assert.AreEqual(32, qst.MaxRestarts);
            Assert.AreEqual(330, qst.MaxRevision);
            Assert.AreEqual(65536, qst.MaxQuestCatalogBytes);
            Assert.AreEqual(24576, qst.MaxRecordBytes);
            Assert.AreEqual(12, qst.ClosedObjectiveKindsCount);
            Assert.AreEqual(3, qst.ClosedPrerequisiteVariantsCount);
            Assert.AreEqual(3, qst.Rules.Count);
            Assert.AreEqual("+quest", qst.CheckQuestCommand);
            Assert.AreEqual("+market", qst.CheckMarketCommand);
            Assert.AreEqual("+passage", qst.CheckPassageCommand);
        }

        [Test]
        public void SpaceWeaponsMountsAdvisor_ReportsFourFamiliesWallTimeLaserModeFloorTorpedoAndPdcDefaults()
        {
            var wpn = TacSimEconomyParsers.BuildSpaceWeaponsMountsRulesAdvisor(BuildWaveVMTradeFixture());
            Assert.AreEqual("space_weapons_mounts_rules_ready", wpn.Status);
            Assert.AreEqual(4, wpn.MountFamiliesCount);
            Assert.AreEqual(2, wpn.LaserModesCount);
            Assert.AreEqual(90000, wpn.DefaultTorpedoMaxFlightMs);
            Assert.AreEqual(100, wpn.DefaultTorpedoIntegrity);
            Assert.AreEqual(500, wpn.DefaultPdcCooldownMs);
            Assert.AreEqual(50, wpn.DefaultPdcDamagePerBurst);
            Assert.IsTrue(wpn.RunsOnOneToOneWallTime);
            Assert.IsTrue(wpn.LaserSwitchPreservesOffenseCycleFloor);
            Assert.AreEqual(3, wpn.Rules.Count);
            Assert.AreEqual("+ship", wpn.CheckShipCommand);
            Assert.AreEqual("+bay ship", wpn.CheckBayShipCommand);
            Assert.AreEqual("+minds", wpn.CheckMindsCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveVMButtonsAndResetsState()
        {
            var root = new GameObject("WaveVMRoot");
            try
            {
                var trade = BuildWaveVMTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestFrozenQuestCatalogBoundsRules);
                Assert.AreEqual("frozen_quest_catalog_bounds_rules_ready", panels.LatestFrozenQuestCatalogBoundsRules.Status);
                Assert.IsNotNull(panels.LatestSpaceWeaponsMountsRules);
                Assert.AreEqual("space_weapons_mounts_rules_ready", panels.LatestSpaceWeaponsMountsRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("qst_mdl_quest", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("qst_mdl_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("qst_mdl_passage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("spc_wpn_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("spc_wpn_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("spc_wpn_minds", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+quest",
                        "+market",
                        "+passage",
                        "+ship",
                        "+bay ship",
                        "+minds",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestFrozenQuestCatalogBoundsRules);
                Assert.IsNull(panels.LatestSpaceWeaponsMountsRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
