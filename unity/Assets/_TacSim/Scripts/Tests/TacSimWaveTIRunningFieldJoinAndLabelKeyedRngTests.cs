using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave TI (PR 144): Running-Field Unit Join &amp; Atomic Swap + Label-Keyed Deterministic Arena RNG.
    /// </summary>
    public sealed class TacSimWaveTIRunningFieldJoinAndLabelKeyedRngTests
    {
        private static TacSimTradeAndShipState BuildWaveTITradeFixture(string venue = "ceres")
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
        public void RunningFieldJoinAdvisor_ReportsIcHostOnlyRingSpreadAndAtomicCopySwap()
        {
            var join = TacSimEconomyParsers.BuildRunningFieldJoinRulesAdvisor(BuildWaveTITradeFixture());
            Assert.AreEqual("running_field_join_rules_ready", join.Status);
            Assert.IsTrue(join.IcHostFieldsOnlyNoOocJoin);
            Assert.IsTrue(join.RefusesSquadsAndSourcelessScriptedMinds);
            Assert.IsTrue(join.OccupiedCellSpreadsNearestChebyshevRing);
            Assert.IsTrue(join.AllOrNothingCopySwapOnRefusal);
            Assert.IsTrue(join.PreservesExistingUnitCallsigns);
            Assert.AreEqual(3, join.Rules.Count);
            Assert.AreEqual("+sortie/plans", join.CheckSortiePlansCommand);
            Assert.AreEqual("+sortie/crew", join.CheckSortieCrewCommand);
            Assert.AreEqual("+chart/ground", join.CheckGroundChartCommand);
        }

        [Test]
        public void LabelKeyedRngAdvisor_ReportsSevenPinnedLabelsAndStatelessDeterminism()
        {
            var rng = TacSimEconomyParsers.BuildLabelKeyedRngRulesAdvisor(BuildWaveTITradeFixture());
            Assert.AreEqual("label_keyed_rng_rules_ready", rng.Status);
            Assert.AreEqual(7, rng.PinnedDrawLabelKindsCount);
            Assert.IsTrue(rng.NoStreamStateAddingDrawNeverShiftsOthers);
            Assert.IsTrue(rng.ImpactRevalidationReusesSameHitDraw);
            Assert.IsTrue(rng.PlatformAndPulseCountIndependent);
            Assert.AreEqual(3, rng.Rules.Count);
            Assert.AreEqual("+minds", rng.CheckMindsCommand);
            Assert.AreEqual("+sortie/plans", rng.CheckSortiePlansCommand);
            Assert.AreEqual("+core", rng.CheckCoreCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveTIButtonsAndResetsState()
        {
            var root = new GameObject("WaveTIRoot");
            try
            {
                var trade = BuildWaveTITradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestRunningFieldJoinRules);
                Assert.AreEqual("running_field_join_rules_ready", panels.LatestRunningFieldJoinRules.Status);
                Assert.IsNotNull(panels.LatestLabelKeyedRngRules);
                Assert.AreEqual("label_keyed_rng_rules_ready", panels.LatestLabelKeyedRngRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_join_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_join_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_join_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ar_rng_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ar_rng_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ar_rng_core", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/plans",
                        "+sortie/crew",
                        "+chart/ground",
                        "+minds",
                        "+sortie/plans",
                        "+core"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestRunningFieldJoinRules);
                Assert.IsNull(panels.LatestLabelKeyedRngRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
