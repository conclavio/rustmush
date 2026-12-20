using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave RI: Field Tender On-Site Repair/Unjam/Rearm Support Rules + Arena Wreck Cover, Symmetric Slope & Thermal Dissipation.
    /// </summary>
    public sealed class TacSimWaveRIFieldTenderAndWreckCoverSlopeTests
    {
        private static TacSimTradeAndShipState BuildWaveRITradeFixture(string venue = "ceres")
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
                    ""hull_class"": ""dray_p"",
                    ""docked"": true,
                    ""port"": ""{venue}""
                }}
            }}"));
            return trade;
        }

        [Test]
        public void FieldTenderSupportAdvisor_ReportsThreeXTimeScaleZeroFeeAndFieldPause()
        {
            var tender = TacSimEconomyParsers.BuildFieldTenderSupportAdvisor(BuildWaveRITradeFixture());
            Assert.AreEqual("field_tender_rules_ready", tender.Status);
            Assert.AreEqual(1, tender.WorkshopTimeFactor);
            Assert.AreEqual(2, tender.CarrierBayTimeFactor);
            Assert.AreEqual(3, tender.TenderTimeFactor);
            Assert.AreEqual(1, tender.TendReachCells);
            Assert.AreEqual(1, tender.BaleOpenTonnesPerLine);
            Assert.AreEqual(4, tender.TendVerbCount);
            Assert.IsFalse(tender.ChargesCreditsForTend);
            Assert.IsTrue(tender.PausesOnPromotedField);
            Assert.IsFalse(tender.AllowsTendingInTow);
            Assert.AreEqual(3, tender.Rules.Count);
            Assert.AreEqual("+tv", tender.CheckTvCommand);
            Assert.AreEqual("+bay ship", tender.CheckBayCommand);
            Assert.AreEqual("+market", tender.CheckMarketCommand);
        }

        [Test]
        public void ArenaWreckCoverSlopeHeatAdvisor_ReportsWallCoverSymmetricSlopeAndMilliCooling()
        {
            var arena = TacSimEconomyParsers.BuildArenaWreckCoverSlopeHeatAdvisor(BuildWaveRITradeFixture());
            Assert.AreEqual("arena_physics_rules_ready", arena.Status);
            Assert.AreEqual(10, arena.ArenaCellEdgeM);
            Assert.AreEqual(250, arena.SubstepMaxMs);
            Assert.AreEqual(1410, arena.DiagonalRunPermille);
            Assert.AreEqual(1000, arena.HeatCarryMilliScale);
            Assert.IsTrue(arena.WreckReadsAsWall);
            Assert.IsTrue(arena.SlopeRefusalSymmetric);
            Assert.IsTrue(arena.UphillSurchargeOnly);
            Assert.IsTrue(arena.DamagedPlantScalesHeatCeiling);
            Assert.IsTrue(arena.RefusesShotBeforeCrossingCeiling);
            Assert.AreEqual(3, arena.Rules.Count);
            Assert.AreEqual("+chart/ground", arena.CheckGroundChartCommand);
            Assert.AreEqual("+sortie/crew", arena.CheckCrewCommand);
            Assert.AreEqual("+sortie/plans", arena.CheckPlansCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveRIButtonsAndResetsState()
        {
            var root = new GameObject("WaveRIRoot");
            try
            {
                var trade = BuildWaveRITradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestFieldTenderSupport);
                Assert.AreEqual("field_tender_rules_ready", panels.LatestFieldTenderSupport.Status);
                Assert.IsNotNull(panels.LatestArenaWreckCoverSlope);
                Assert.AreEqual("arena_physics_rules_ready", panels.LatestArenaWreckCoverSlope.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tender_support_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tender_support_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tender_support_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("wreck_cover_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("wreck_cover_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("wreck_cover_plans", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+tv",
                        "+bay ship",
                        "+market",
                        "+chart/ground",
                        "+sortie/crew",
                        "+sortie/plans"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestFieldTenderSupport);
                Assert.IsNull(panels.LatestArenaWreckCoverSlope);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
