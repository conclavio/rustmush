using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave VX (PR 211): Authored Core Definitions + Compiled-In Content Catalog &amp; Extension Tiers.
    /// </summary>
    public sealed class TacSimWaveVXCoreDefsAndCompiledContentCatalogTests
    {
        private static TacSimTradeAndShipState BuildWaveVXTradeFixture(string venue = "ceres")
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
        public void AuthoredCoreDefinitionsAdvisor_ReportsThreeClassesTenKeyPayloadAndLiveCell()
        {
            var cor = TacSimEconomyParsers.BuildAuthoredCoreDefinitionsRulesAdvisor(BuildWaveVXTradeFixture());
            Assert.AreEqual("authored_core_definitions_rules_ready", cor.Status);
            Assert.AreEqual(3, cor.AuthoredCoreClassesCount);
            Assert.AreEqual(10, cor.ProfilePayloadKeysCount);
            Assert.AreEqual(3, cor.CoreCellMaxOrdinal);
            Assert.IsTrue(cor.ClassZeroRefusedAtLoadAsNoCore);
            Assert.IsTrue(cor.GovernedDefaultsTrueWhenOmitted);
            Assert.IsTrue(cor.LiveThinkReadsCoreClassCellNotPayload);
            Assert.AreEqual(3, cor.Rules.Count);
            Assert.AreEqual("+core", cor.CheckCoreCommand);
            Assert.AreEqual("+minds", cor.CheckMindsCommand);
            Assert.AreEqual("+bay ship", cor.CheckBayShipCommand);
        }

        [Test]
        public void CompiledContentCatalogAdvisor_ReportsUnifiedLoaderDedupElevenExtensionTablesAndToolDocs()
        {
            var cnt = TacSimEconomyParsers.BuildCompiledContentCatalogRulesAdvisor(BuildWaveVXTradeFixture());
            Assert.AreEqual("compiled_content_catalog_rules_ready", cnt.Status);
            Assert.AreEqual(11, cnt.FieldedExtensionTablesCount);
            Assert.AreEqual(3, cnt.CompiledToolDocsCount);
            Assert.IsTrue(cnt.UnifiedLoaderWithIdVersionDedup);
            Assert.IsTrue(cnt.BuiltInsStayOutOfOperatorPackLedger);
            Assert.IsTrue(cnt.DefinitionPacksVerifiedOnlyNeverApplied);
            Assert.AreEqual(3, cnt.Rules.Count);
            Assert.AreEqual("+market", cnt.CheckMarketCommand);
            Assert.AreEqual("+ship", cnt.CheckShipCommand);
            Assert.AreEqual("+sortie/plans", cnt.CheckSortiePlansCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveVXButtonsAndResetsState()
        {
            var root = new GameObject("WaveVXRoot");
            try
            {
                var trade = BuildWaveVXTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestAuthoredCoreDefinitionsRules);
                Assert.AreEqual("authored_core_definitions_rules_ready", panels.LatestAuthoredCoreDefinitionsRules.Status);
                Assert.IsNotNull(panels.LatestCompiledContentCatalogRules);
                Assert.AreEqual("compiled_content_catalog_rules_ready", panels.LatestCompiledContentCatalogRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_cor_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_cor_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_cor_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_cnt_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_cnt_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_cnt_plans", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+core",
                        "+minds",
                        "+bay ship",
                        "+market",
                        "+ship",
                        "+sortie/plans",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestAuthoredCoreDefinitionsRules);
                Assert.IsNull(panels.LatestCompiledContentCatalogRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
