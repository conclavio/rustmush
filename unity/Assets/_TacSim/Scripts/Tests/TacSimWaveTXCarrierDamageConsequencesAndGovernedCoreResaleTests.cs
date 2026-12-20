using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave TX (PR 159): Carrier Damage Consequences & 500‰ Tug Floor + Governed Core Private Resale.
    /// </summary>
    public sealed class TacSimWaveTXCarrierDamageConsequencesAndGovernedCoreResaleTests
    {
        private static TacSimTradeAndShipState BuildWaveTXTradeFixture(string venue = "ceres")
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
        public void CarrierDamageConsequenceAdvisor_ReportsTwoRolesFourLossesFiveHundredTugFloorAndFailClosedGate()
        {
            var dmg = TacSimEconomyParsers.BuildCarrierDamageConsequenceRulesAdvisor(BuildWaveTXTradeFixture());
            Assert.AreEqual("carrier_damage_consequence_rules_ready", dmg.Status);
            Assert.AreEqual(2, dmg.CarrierPartsCount);
            Assert.AreEqual(4, dmg.CarrierLossKindsCount);
            Assert.AreEqual(500, dmg.TugSharePermille);
            Assert.IsTrue(dmg.HullLossWrecksBayRigsAndStrandsCrew);
            Assert.IsTrue(dmg.UnknownSchemaFailsClosedRefusingLift);
            Assert.AreEqual(3, dmg.Rules.Count);
            Assert.AreEqual("+ship", dmg.CheckShipCommand);
            Assert.AreEqual("+bay ship", dmg.CheckBayCommand);
            Assert.AreEqual("+salvage", dmg.CheckSalvageCommand);
        }

        [Test]
        public void GovernedCoreResaleAdvisor_ReportsTwentyEightDayOfferFeeSplitAtomicUnionAndSameRoomDelivery()
        {
            var rsl = TacSimEconomyParsers.BuildGovernedCoreResaleRulesAdvisor(BuildWaveTXTradeFixture());
            Assert.AreEqual("governed_core_resale_rules_ready", rsl.Status);
            Assert.AreEqual(28, rsl.OfferValidityIcDays);
            Assert.AreEqual(3, rsl.VenueCutPercent);
            Assert.AreEqual(1, rsl.RegistryLevyPercent);
            Assert.IsTrue(rsl.AtomicThreeLegAcceptUnion);
            Assert.IsTrue(rsl.StoredCoreRequiresSameRoomLocalDelivery);
            Assert.AreEqual(3, rsl.Rules.Count);
            Assert.AreEqual("+core", rsl.CheckCoreCommand);
            Assert.AreEqual("+ship", rsl.CheckShipCommand);
            Assert.AreEqual("+market", rsl.CheckMarketCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveTXButtonsAndResetsState()
        {
            var root = new GameObject("WaveTXRoot");
            try
            {
                var trade = BuildWaveTXTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestCarrierDamageConsequenceRules);
                Assert.AreEqual("carrier_damage_consequence_rules_ready", panels.LatestCarrierDamageConsequenceRules.Status);
                Assert.IsNotNull(panels.LatestGovernedCoreResaleRules);
                Assert.AreEqual("governed_core_resale_rules_ready", panels.LatestGovernedCoreResaleRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("car_dmg_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("car_dmg_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("car_dmg_salvage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cor_rsl_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cor_rsl_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cor_rsl_market", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+bay ship",
                        "+salvage",
                        "+core",
                        "+ship",
                        "+market",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestCarrierDamageConsequenceRules);
                Assert.IsNull(panels.LatestGovernedCoreResaleRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
