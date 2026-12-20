using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave SP (PR 125): House Hull Pool Restocking & Private Ask TTL + Bay Work Ledger & Traced Part Provenance.
    /// </summary>
    public sealed class TacSimWaveSPHousePoolsAndPartProvenanceTests
    {
        private static TacSimTradeAndShipState BuildWaveSPTradeFixture(string venue = "ceres")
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
        public void HouseHullPoolAdvisor_ReportsTrustFloorFerryMarginAndAskCooldown()
        {
            var pool = TacSimEconomyParsers.BuildHouseHullPoolRulesAdvisor(BuildWaveSPTradeFixture());
            Assert.AreEqual("house_pool_rules_ready", pool.Status);
            Assert.AreEqual(2, pool.TrustFreeDrayFloor);
            Assert.AreEqual(1250, pool.FerryMarginPermille);
            Assert.AreEqual(120, pool.FerryAllowanceTonnes);
            Assert.AreEqual(4, pool.PassageAllowanceIcDays);
            Assert.AreEqual(600, pool.PlayerPrivateAskTtlSecs);
            Assert.AreEqual(8, pool.MaxHouseOrdersConcurrent);
            Assert.AreEqual(7, pool.OrderPipelinePhasesCount);
            Assert.IsTrue(pool.HouseFundHandsOverAtYardNoFerry);
            Assert.AreEqual(3, pool.Rules.Count);
            Assert.AreEqual("+yard", pool.CheckYardCommand);
            Assert.AreEqual("+coop", pool.CheckCoopCommand);
            Assert.AreEqual("+works", pool.CheckWorksCommand);
        }

        [Test]
        public void BayPartProvenanceAdvisor_ReportsOriginsHotGateAndReplayLedger()
        {
            var prov = TacSimEconomyParsers.BuildBayPartProvenanceRulesAdvisor(BuildWaveSPTradeFixture());
            Assert.AreEqual("bay_ledger_rules_ready", prov.Status);
            Assert.AreEqual(3, prov.MaxActRetryTries);
            Assert.AreEqual(16, prov.MaxRecentActsAuditTail);
            Assert.AreEqual(32, prov.MaxRowsPerAct);
            Assert.AreEqual(3, prov.PartOriginKindsCount);
            Assert.IsTrue(prov.OnlyStrippedPartsCanBeHot);
            Assert.IsTrue(prov.ProvenanceFollowsLotForLife);
            Assert.AreEqual(3, prov.Rules.Count);
            Assert.AreEqual("+bay ship", prov.CheckBayCommand);
            Assert.AreEqual("+salvage", prov.CheckSalvageCommand);
            Assert.AreEqual("+market", prov.CheckMarketCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveSPButtonsAndResetsState()
        {
            var root = new GameObject("WaveSPRoot");
            try
            {
                var trade = BuildWaveSPTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestHouseHullPoolRules);
                Assert.AreEqual("house_pool_rules_ready", panels.LatestHouseHullPoolRules.Status);
                Assert.IsNotNull(panels.LatestBayPartProvenanceRules);
                Assert.AreEqual("bay_ledger_rules_ready", panels.LatestBayPartProvenanceRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("house_pool_yard", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("house_pool_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("house_pool_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bay_ledger_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bay_ledger_salvage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bay_ledger_market", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+yard",
                        "+coop",
                        "+works",
                        "+bay ship",
                        "+salvage",
                        "+market"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestHouseHullPoolRules);
                Assert.IsNull(panels.LatestBayPartProvenanceRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
