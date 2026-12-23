using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave PP: Polity Customs & Duty Exposure Auditor + Emergency Stockout & Orbital Reach Premium Scanner.
    /// </summary>
    public sealed class TacSimWavePPCustomsDutyAndEmergencyPremiumTests
    {
        private static TacSimTradeAndShipState BuildWavePPTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 500000,
                ""balance_text"": ""5,000.00cr"",
                ""listings"": [
                    { ""id"": 1, ""side"": ""ask"", ""good"": ""provisions"", ""available_qty"": 200, ""unit_price_minor"": 1000, ""price_text"": ""10.00cr"", ""funded"": true },
                    { ""id"": 2, ""side"": ""ask"", ""good"": ""volatiles"", ""available_qty"": 200, ""unit_price_minor"": 10000, ""price_text"": ""100.00cr"", ""funded"": true }
                ],
                ""locker"": {
                    ""open"": true,
                    ""items"": [
                        { ""good"": ""volatiles"", ""label"": ""Volatiles"", ""qty"": 10 }
                    ]
                },
                ""ship"": {
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""ceres"",
                    ""stowage"": {
                        ""cargo_kg"": 12000,
                        ""cargo_limit_kg"": 60000,
                        ""cargo_l"": 5200,
                        ""cargo_limit_l"": 80000,
                        ""tank_kg"": 20000,
                        ""tank_limit_kg"": 80000,
                        ""stores_days"": 30,
                        ""stores_limit_days"": 120,
                        ""items"": [
                            { ""good"": ""metals"", ""label"": ""Metals"", ""qty"": 10, ""unit"": ""t"", ""unit_mass_kg"": 1000, ""unit_volume_l"": 400 },
                            { ""good"": ""strategic_ore"", ""label"": ""Strategic Ore"", ""qty"": 2, ""unit"": ""t"", ""unit_mass_kg"": 1000, ""unit_volume_l"": 600 }
                        ]
                    }
                },
                ""market_bulletins"": {
                    ""by_good"": {
                        ""volatiles"": [
                            { ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_ask_minor"": 10000, ""best_ask_qty"": 200 },
                            { ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 15000, ""best_bid_qty"": 100 }
                        ],
                        ""metals"": [
                            { ""port_id"": ""luna"", ""port_name"": ""Luna Port"", ""best_bid_minor"": 25000, ""best_bid_qty"": 50 }
                        ],
                        ""propellant"": [
                            { ""port_id"": ""titan"", ""port_name"": ""Titan Port"", ""best_bid_minor"": 5800, ""best_bid_qty"": 80 }
                        ]
                    }
                }
            }"));
            return trade.Charted();
        }

        [Test]
        public void BuildPolityCustomsDutyAdvisor_CalculatesKirkwoodTransitIsidisImportAndStrategicPapers()
        {
            var trade = BuildWavePPTradeFixture();

            // Unlicensed holder of strategic_ore is blocked
            var blocked = TacSimEconomyParsers.BuildPolityCustomsDutyAdvisor(trade, "none", null);
            Assert.AreEqual(12, blocked.HoldDutiableUnits);
            Assert.AreEqual(320000L, blocked.HoldDutiableCatalogMinor);
            Assert.AreEqual(6400L, blocked.KirkwoodTransitDutyMinor);
            // The 20 t in the tank are not cargo.
            Assert.AreEqual(12, blocked.IsidisDutiableUnits);
            Assert.AreEqual(11000L, blocked.IsidisImportDutyMinor);
            Assert.AreEqual(2, blocked.StrategicOreQty);
            Assert.AreEqual("blocked", blocked.RestrictedStatus);
            Assert.AreEqual("restricted_risk", blocked.Status);
            Assert.AreEqual("+territory", blocked.CheckTerritoryCommand);
            Assert.AreEqual("+law", blocked.CheckLawCommand);
            Assert.AreEqual("+license", blocked.CheckLicenseCommand);
            Assert.AreEqual("+claim", blocked.CheckClaimsCommand);

            // An active license and a claim on the ground: the claim is not one on a strategic rock.
            var claims = new ParsedClaimsPortfolio();
            claims.Claims.Add(new ParsedMiningClaim { Site = "ahuna_mons", Block = "A" });
            var claimed = TacSimEconomyParsers.BuildPolityCustomsDutyAdvisor(trade, "active", claims);
            Assert.AreEqual("verify_papers", claimed.RestrictedStatus);
            Assert.AreEqual("restricted_risk", claimed.Status);
            Assert.AreEqual("Claim Not Checked", claimed.StatusLabel);
            StringAssert.Contains("Only under Republic hold: Kirkwood transit duty ", blocked.AdvisoryNote);

            // Small dutiable hold hits 50.00cr (5,000 minor) Kirkwood floor
            var small = new TacSimTradeAndShipState();
            small.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true, ""venue"": ""ceres"",
                ""ship"": { ""stowage"": { ""items"": [ { ""good"": ""metals"", ""qty"": 1 } ] } }
            }"));
            var smallPlan = TacSimEconomyParsers.BuildPolityCustomsDutyAdvisor(small);
            Assert.AreEqual(5000L, smallPlan.KirkwoodTransitDutyMinor);
            StringAssert.StartsWith("If the Republic Holds: Kirkwood ", smallPlan.StatusLabel);
        }

        [Test]
        public void BuildEmergencyReachPremiumAdvisor_DetectsEmergencyCapTitanExceptionAndCalmSky()
        {
            var trade = BuildWavePPTradeFixture();
            var plan = TacSimEconomyParsers.BuildEmergencyReachPremiumAdvisor(trade);

            Assert.AreEqual("emergency_spike", plan.Status);
            Assert.AreEqual(1, plan.EmergencyCount);
            Assert.AreEqual(2, plan.ElevatedCount);
            Assert.IsNotNull(plan.TopOpportunity);
            Assert.AreEqual("stickney", plan.TopOpportunity.PortId);
            Assert.AreEqual("volatiles", plan.TopOpportunity.GoodSlug);
            Assert.AreEqual("emergency_cap", plan.TopOpportunity.Tier);
            Assert.AreEqual(500, plan.TopOpportunity.PremiumPermille);
            Assert.AreEqual(5000L, plan.TopOpportunity.UnitSpreadMinor);
            Assert.AreEqual(500000L, plan.TopOpportunity.EstimatedProfitMinor);
            Assert.AreEqual("+ship/plan stickney", plan.TopOpportunity.PlanRouteCommand);

            EmergencyReachPremiumRow titanProp = null;
            foreach (var r in plan.Rows)
                if (r.PortId == "titan" && r.GoodSlug == "propellant") titanProp = r;
            Assert.IsNotNull(titanProp);
            Assert.IsFalse(titanProp.IsEmergencyLifeSupport);
            Assert.AreEqual("elevated_premium", titanProp.Tier);

            var calm = TacSimEconomyParsers.BuildEmergencyReachPremiumAdvisor(new TacSimTradeAndShipState());
            Assert.AreEqual("calm_sky", calm.Status);
            Assert.AreEqual("+chart", calm.CheckChartCommand);
            Assert.AreEqual("+market", calm.RefreshBulletinCommand);
        }

        [Test]
        public void EconomyPanels_WavePPCustomsAndReachSpikeButtonsEmitVerifiedCommands()
        {
            var root = new GameObject("WavePPRoot");
            try
            {
                var trade = BuildWavePPTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestPolityCustomsDuty);
                Assert.AreEqual("restricted_risk", panels.LatestPolityCustomsDuty.Status);
                Assert.IsNotNull(panels.LatestEmergencyReachPremium);
                Assert.AreEqual("emergency_spike", panels.LatestEmergencyReachPremium.Status);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("customs_territory", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("customs_law", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("customs_license", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("customs_claims", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("reach_spike_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("reach_spike_bulletin", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("reach_spike_plan", string.Empty));

                Assert.Contains("+territory", emitted);
                Assert.Contains("+law", emitted);
                Assert.Contains("+license", emitted);
                Assert.Contains("+claim", emitted);
                Assert.Contains("+chart", emitted);
                Assert.Contains("+market", emitted);
                Assert.Contains("+ship/plan stickney", emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestPolityCustomsDuty);
                Assert.IsNull(panels.LatestEmergencyReachPremium);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
