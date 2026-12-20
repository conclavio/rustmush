using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave SJ (PR 119): Space Combat Custody & Separate Spent Magazines + Kirkwood Customs Picket Ruling Queue.
    /// </summary>
    public sealed class TacSimWaveSJSpaceCustodyAndPicketRulingTests
    {
        private static TacSimTradeAndShipState BuildWaveSJTradeFixture(string venue = "ceres")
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
        public void SpaceCombatCustodyAdvisor_ReportsSeparateMagazinesCritsAndSalvageWindow()
        {
            var custody = TacSimEconomyParsers.BuildSpaceCombatCustodyRulesAdvisor(BuildWaveSJTradeFixture());
            Assert.AreEqual("space_custody_rules_ready", custody.Status);
            Assert.AreEqual(4, custody.PersistedSubsystemCritsCount);
            Assert.AreEqual(3, custody.PersistedWeaponMagazineGroupsCount);
            Assert.IsTrue(custody.RepairClearsSubsystemsNotMagazines);
            Assert.IsTrue(custody.FullMagazinesCarryZeroRecordBytes);
            Assert.IsTrue(custody.SpaceSalvageSharesGroundClaimWindow);
            Assert.AreEqual(3, custody.Rules.Count);
            Assert.AreEqual("+bay ship", custody.CheckBayCommand);
            Assert.AreEqual("+ship", custody.CheckShipCommand);
            Assert.AreEqual("+salvage", custody.CheckSalvageCommand);
        }

        [Test]
        public void PicketCustomsRulingAdvisor_ReportsFourFindingsQueueAndAtomicSeizure()
        {
            var picket = TacSimEconomyParsers.BuildPicketCustomsRulingRulesAdvisor(BuildWaveSJTradeFixture());
            Assert.AreEqual("picket_ruling_rules_ready", picket.Status);
            Assert.AreEqual(4, picket.RulingFindingsCount);
            Assert.AreEqual(16, picket.MaxLandedRulingsPerHull);
            Assert.AreEqual(32, picket.MaxPendingRulingsWorld);
            Assert.AreEqual(3, picket.RetryAfterTicks);
            Assert.AreEqual(3, picket.MaxRetryAttempts);
            Assert.IsTrue(picket.SeizureMovesOreInSameTxn);
            Assert.IsTrue(picket.UncollectedFineOrLapseDeniesClearance);
            Assert.AreEqual(3, picket.Rules.Count);
            Assert.AreEqual("+ship", picket.CheckShipCommand);
            Assert.AreEqual("+chart", picket.CheckChartCommand);
            Assert.AreEqual("+market", picket.CheckMarketCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveSJButtonsAndResetsState()
        {
            var root = new GameObject("WaveSJRoot");
            try
            {
                var trade = BuildWaveSJTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSpaceCombatCustodyRules);
                Assert.AreEqual("space_custody_rules_ready", panels.LatestSpaceCombatCustodyRules.Status);
                Assert.IsNotNull(panels.LatestPicketCustomsRulingRules);
                Assert.AreEqual("picket_ruling_rules_ready", panels.LatestPicketCustomsRulingRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_custody_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_custody_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_custody_salvage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("picket_ruling_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("picket_ruling_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("picket_ruling_market", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+bay ship",
                        "+ship",
                        "+salvage",
                        "+ship",
                        "+chart",
                        "+market"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSpaceCombatCustodyRules);
                Assert.IsNull(panels.LatestPicketCustomsRulingRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
