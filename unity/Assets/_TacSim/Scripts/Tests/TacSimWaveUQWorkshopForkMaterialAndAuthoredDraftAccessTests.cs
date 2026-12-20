using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave UQ (PR 178): Workshop Fork-Material Reader + Authored Draft Connection-Bound Access.
    /// </summary>
    public sealed class TacSimWaveUQWorkshopForkMaterialAndAuthoredDraftAccessTests
    {
        private static TacSimTradeAndShipState BuildWaveUQTradeFixture(string venue = "ceres")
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
        public void WorkshopForkMaterialReaderAdvisor_ReportsRollOnlyRequesterSelfPrincipalAndBuilderDigestRecheck()
        {
            var frk = TacSimEconomyParsers.BuildWorkshopForkMaterialReaderRulesAdvisor(BuildWaveUQTradeFixture());
            Assert.AreEqual("workshop_fork_material_reader_rules_ready", frk.Status);
            Assert.AreEqual("roll", frk.AllowedRequesterOwner);
            Assert.IsTrue(frk.RequiresActorSelfObjectPrincipal);
            Assert.IsTrue(frk.RejectsPublicQueriesAndEditableSourceParams);
            Assert.IsTrue(frk.BuilderRepeatsFullRevisionAndEnvelopeDigestCheck);
            Assert.IsTrue(frk.SharesTacsimManifestOwnerReadValidator);
            Assert.AreEqual(3, frk.Rules.Count);
            Assert.AreEqual("+minds", frk.CheckMindsCommand);
            Assert.AreEqual("+core", frk.CheckCoreCommand);
            Assert.AreEqual("+market", frk.CheckMarketCommand);
        }

        [Test]
        public void WorkshopAuthoredDraftAccessAdvisor_ReportsThreeModesSavedEditRefusalConnLeaseAndFreshJobReads()
        {
            var acs = TacSimEconomyParsers.BuildWorkshopAuthoredDraftAccessRulesAdvisor(BuildWaveUQTradeFixture());
            Assert.AreEqual("workshop_authored_draft_access_rules_ready", acs.Status);
            Assert.AreEqual(3, acs.AccessModesCount);
            Assert.IsTrue(acs.SavedRevisionEditAlwaysRefused);
            Assert.IsTrue(acs.MarkedDraftsBoundToSameDispatchConnLease);
            Assert.IsTrue(acs.MarkedRefusalNeverFallsBackToOriginalAccess);
            Assert.IsTrue(acs.AsyncJobsResolveFreshOperationReadAtCompletion);
            Assert.AreEqual(3, acs.Rules.Count);
            Assert.AreEqual("+minds", acs.CheckMindsCommand);
            Assert.AreEqual("+core", acs.CheckCoreCommand);
            Assert.AreEqual("+sortie/plans", acs.CheckPlansCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveUQButtonsAndResetsState()
        {
            var root = new GameObject("WaveUQRoot");
            try
            {
                var trade = BuildWaveUQTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestWorkshopForkMaterialReaderRules);
                Assert.AreEqual("workshop_fork_material_reader_rules_ready", panels.LatestWorkshopForkMaterialReaderRules.Status);
                Assert.IsNotNull(panels.LatestWorkshopAuthoredDraftAccessRules);
                Assert.AreEqual("workshop_authored_draft_access_rules_ready", panels.LatestWorkshopAuthoredDraftAccessRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("wrk_frk_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("wrk_frk_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("wrk_frk_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("wrk_acs_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("wrk_acs_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("wrk_acs_plans", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+core",
                        "+market",
                        "+minds",
                        "+core",
                        "+sortie/plans",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestWorkshopForkMaterialReaderRules);
                Assert.IsNull(panels.LatestWorkshopAuthoredDraftAccessRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
