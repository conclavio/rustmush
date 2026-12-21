using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave UP (PR 177): Mind Rating Order-Loss Probes + Unwarranted Registry Chronicle.
    /// </summary>
    public sealed class TacSimWaveUPMindOrderLossProbesAndUnwarrantedRegistryChronicleTests
    {
        private static TacSimTradeAndShipState BuildWaveUPTradeFixture(string venue = "ceres")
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
        public void MindOrderLossProbesAdvisor_ReportsFourPhasesSixtyFourThinksEightBitsAndExpiryBudget()
        {
            var lss = TacSimEconomyParsers.BuildMindOrderLossProbesRulesAdvisor(BuildWaveUPTradeFixture());
            Assert.AreEqual("mind_order_loss_probes_rules_ready", lss.Status);
            Assert.AreEqual(4, lss.ObservedPhasesCount);
            Assert.AreEqual(64, lss.MaximumThinksBudget);
            Assert.AreEqual(8, lss.TrackedFactBitsCount);
            Assert.IsTrue(lss.CreditsFactsOnlyAfterAnswerLands);
            Assert.IsTrue(lss.ExpiryBudgetCoversTtlPlusOneFullPass);
            Assert.AreEqual(3, lss.Rules.Count);
            Assert.AreEqual("+minds", lss.CheckMindsCommand);
            Assert.AreEqual("+core", lss.CheckCoreCommand);
            Assert.AreEqual("+sortie/plans", lss.CheckPlansCommand);
        }

        [Test]
        public void UnwarrantedRegistryChronicleAdvisor_ReportsOneSecondTickSixtyFourBatchAndAnonymousRedDiesCanon()
        {
            var unw = TacSimEconomyParsers.BuildUnwarrantedRegistryChronicleRulesAdvisor(BuildWaveUPTradeFixture());
            Assert.AreEqual("unwarranted_registry_chronicle_rules_ready", unw.Status);
            Assert.AreEqual(1, unw.TickIntervalSeconds);
            Assert.AreEqual(64, unw.HullsPerTickLimit);
            Assert.AreEqual(64, unw.FindsRetainedPerHull);
            Assert.AreEqual(65536, unw.MaxTrackedHulls);
            Assert.IsTrue(unw.PublicCanonLineNamesNobodyAndAdvancesRedDies);
            Assert.AreEqual(3, unw.Rules.Count);
            Assert.AreEqual("+minds", unw.CheckMindsCommand);
            Assert.AreEqual("+core", unw.CheckCoreCommand);
            Assert.AreEqual("+coop", unw.CheckCoopCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveUPButtonsAndResetsState()
        {
            var root = new GameObject("WaveUPRoot");
            try
            {
                var trade = BuildWaveUPTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMindOrderLossProbesRules);
                Assert.AreEqual("mind_order_loss_probes_rules_ready", panels.LatestMindOrderLossProbesRules.Status);
                Assert.IsNotNull(panels.LatestUnwarrantedRegistryChronicleRules);
                Assert.AreEqual("unwarranted_registry_chronicle_rules_ready", panels.LatestUnwarrantedRegistryChronicleRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_lss_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_lss_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_lss_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("reg_unw_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("reg_unw_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("reg_unw_coop", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+core",
                        "+sortie/plans",
                        "+minds",
                        "+core",
                        "+coop",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestMindOrderLossProbesRules);
                Assert.IsNull(panels.LatestUnwarrantedRegistryChronicleRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
