using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave XO (PR 254): One-Step Market Purchase Routing + Core-Exchange Component Replacement.
    /// </summary>
    public sealed class TacSimWaveXOOneStepBuyAndCoreReplacementTests
    {
        private static TacSimTradeAndShipState BuildWaveXOTradeFixture(string venue = "ceres")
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
        public void MarketOneStepBuyRulesAdvisor_Exposes4PageScanNameRankingAndPriceCap()
        {
            var plan = TacSimEconomyParsers.BuildMarketOneStepBuyRulesAdvisor(BuildWaveXOTradeFixture());

            Assert.AreEqual("market_one_step_buy_routing_rules_ready", plan.Status);
            Assert.AreEqual(4, plan.MaxBoardPagesScanned);
            Assert.AreEqual(12, plan.MaxGoodNamesInRefusal);
            Assert.AreEqual(2, plan.NameMatchRankExact);
            Assert.AreEqual(1, plan.NameMatchRankWordOrTag);
            Assert.IsTrue(plan.ReusesAuthoritativeQuoteAndAcceptPath);
            Assert.IsTrue(plan.ExcludesSelfListingsAndForeignPrivateOffers);
            Assert.IsTrue(plan.SupportsAtomicListingIdPurchaseWithMaxPriceCap);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+market/vendors", plan.CheckVendorsCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
        }

        [Test]
        public void TacticsComponentReplacementRulesAdvisor_Exposes24RootsObjectFenceAndOpaquePatch()
        {
            var plan = TacSimEconomyParsers.BuildTacticsComponentReplacementRulesAdvisor(BuildWaveXOTradeFixture());

            Assert.AreEqual("tactics_component_replacement_participant_rules_ready", plan.Status);
            Assert.AreEqual(24, plan.MaxReplacementRoots);
            Assert.AreEqual(1, plan.ComponentsReplacedPerOperation);
            Assert.IsTrue(plan.RequiresThingKindNotGoingAndMatchingBindingVersion);
            Assert.IsTrue(plan.PolicyAuthorizesTargetAndIncomingOnly);
            Assert.IsTrue(plan.RequiresTrustedCompositionForCustodyFeeTitleAndOrder);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
            Assert.AreEqual("+works", plan.CheckWorksCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveXOButtonsAndResetsState()
        {
            var root = new GameObject("WaveXORoot");
            try
            {
                var trade = BuildWaveXOTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMarketOneStepBuyRules);
                Assert.AreEqual("market_one_step_buy_routing_rules_ready", panels.LatestMarketOneStepBuyRules.Status);
                Assert.IsNotNull(panels.LatestTacticsComponentReplacementRules);
                Assert.AreEqual("tactics_component_replacement_participant_rules_ready", panels.LatestTacticsComponentReplacementRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_buy_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_buy_vendors", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_buy_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_rep_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_rep_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_rep_works", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+market/vendors",
                        "+ship",
                        "+core",
                        "+bay ship",
                        "+works"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestMarketOneStepBuyRules);
                Assert.IsNull(panels.LatestTacticsComponentReplacementRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mkt_buy_market", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("tac_rep_core", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
