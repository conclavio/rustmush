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
    /// Wave PC: Ground Mining Prospector Hopper Cycle Planner & Fleet Custody / Bay Readiness Advisor.
    /// </summary>
    public sealed class TacSimWavePCMiningRigAndFleetReadinessTests
    {
        private static TacSimTradeAndShipState BuildTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 1000000,
                ""balance_text"": ""10,000.00cr"",
                ""listings"": [
                    { ""id"": 1801, ""side"": ""bid"", ""good"": ""metal_ore"", ""good_label"": ""Metal Ore"", ""available_qty"": 200, ""unit_price_minor"": 6000, ""price_text"": ""60.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true },
                    { ""id"": 1802, ""side"": ""bid"", ""good"": ""carbon_ore"", ""good_label"": ""Carbon Ore"", ""available_qty"": 200, ""unit_price_minor"": 5000, ""price_text"": ""50.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true },
                    { ""id"": 1803, ""side"": ""bid"", ""good"": ""strategic_ore"", ""good_label"": ""Strategic Ore"", ""available_qty"": 100, ""unit_price_minor"": 25000, ""price_text"": ""250.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true }
                ],
                ""ship"": {
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""docked"": true,
                    ""port"": ""ceres"",
                    ""stowage"": {
                        ""cargo_kg"": 0,
                        ""cargo_limit_kg"": 120000,
                        ""cargo_l"": 0,
                        ""cargo_limit_l"": 120000,
                        ""items"": []
                    }
                }
            }"));
            return trade;
        }

        private static readonly string[] CustodyEchoLines =
        {
            "#77 Phoenix — player [Active]",
            "#88 Hauler B — player [Active] FROZEN",
            "#501 Ceres Locker — owner player [Active]"
        };

        private static readonly string[] IndustryEchoLines =
        {
            "deposit#0123456789abcdef - strategic_ore at #55",
            "deposit#0123456789abcdef: grade band Rich | reserve band Large",
            "Rig 1 now holds GUARD.",
            "Your order does not reach Rig 2: the relay to it is jammed. It still holds RETURN.",
            "Occator offers rig 1 operational loans under the recorded agreement. Confirm with +tv/1/permissions go",
            "Phoenix (#77) stands in a workshop.",
            "Condition: operational.",
            "hull  damaged  300/400",
            "      cannon_105  intact  10/40 rounds",
            "armor hull  400.00cr  2h00",
            "rearm cannon_105 (30 rounds, 30 ammo_he_105)  7.50cr  0h30",
            "Sentinel is sealed aboard the Phoenix under license 12, at Class II.",
            "You hold loaner #605 on tier `Starter`, leased under contract #99."
        };

        [Test]
        public void BuildMiningRigCyclePlanner_ModelsProspectorHopperMassAndVolumeConstraints()
        {
            var trade = BuildTradeFixture();
            var extDesk = TacSimEconomyParsers.ParseExtractionDeskLines(IndustryEchoLines);
            var autoDesk = TacSimEconomyParsers.ParseAutonomyAndCaptivesLines(IndustryEchoLines);

            var plan = TacSimEconomyParsers.BuildMiningRigCyclePlanner(trade, extDesk, autoDesk);

            Assert.AreEqual(2, plan.TrackedRigCount);
            Assert.AreEqual(1, plan.JammedRigCount);
            Assert.AreEqual("+tv/1/permissions go", plan.PendingLoanOfferCommand);
            Assert.AreEqual("strategic_ore", plan.BestOreGood);
            Assert.AreEqual(300000L, plan.BestRigTripRevenueMinor);

            var carbon = plan.Ores.Find(o => o.OreGood == "carbon_ore");
            Assert.IsNotNull(carbon);
            Assert.AreEqual(11, carbon.RigHopperTonnes);
            Assert.AreEqual("volume", carbon.HopperConstraint);
            Assert.AreEqual(10, carbon.TripsToFillCarrier);

            var strat = plan.Ores.Find(o => o.OreGood == "strategic_ore");
            Assert.IsNotNull(strat);
            Assert.AreEqual(12, strat.RigHopperTonnes);
            Assert.AreEqual("mass", strat.HopperConstraint);
            Assert.AreEqual(10, strat.TripsToFillCarrier);
            Assert.AreEqual("@survey deposit#0123456789abcdef", strat.SurveyCommand);
            Assert.AreEqual("@extract/cycle deposit#0123456789abcdef", strat.CycleCommand);
        }

        [Test]
        public void BuildFleetBayReadinessAdvisor_AggregatesCustodyBayMindAndLoanerBlockers()
        {
            var custody = TacSimEconomyParsers.ParseFleetCustodyLines(CustodyEchoLines);
            var bay = TacSimEconomyParsers.ParseBayLines(IndustryEchoLines);
            var wrk = TacSimEconomyParsers.ParseWreckAndLedgerLines(IndustryEchoLines);
            var rec = TacSimEconomyParsers.ParseRecoveryAndContactsLines(IndustryEchoLines);

            var plan = TacSimEconomyParsers.BuildFleetBayReadinessAdvisor(custody, bay, wrk, rec, "#77");

            Assert.AreEqual(2, plan.TotalAssets);
            Assert.AreEqual(1, plan.FrozenAssetCount);
            Assert.AreEqual(1, plan.ActiveVaultCount);
            Assert.IsTrue(plan.HullDamaged);
            Assert.IsTrue(plan.OrdnanceShort);
            Assert.IsTrue(plan.ShipMindSealed);
            Assert.AreEqual("605", plan.ActiveRecoveryLoanerId);
            Assert.AreEqual("asset_frozen", plan.Verdict);
            Assert.AreEqual(0, plan.ReadinessScorePct);
            Assert.AreEqual("+ship/mind off go", plan.UnsealMindConfirmCommand);
            Assert.AreEqual("@recovery/return", plan.ReturnLoanerCommand);
            Assert.AreEqual("+bay/order #77=rearm", plan.RearmBayCommand);
        }

        [Test]
        public void EconomyPanels_WavePCAdvisorEmitsRigCycleAndFleetReadinessActionsWithConfirmGuards()
        {
            var root = new GameObject("WavePCRoot");
            try
            {
                var trade = BuildTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.IngestTabEchoLines(TradeTerminalTab.History, CustodyEchoLines);
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, IndustryEchoLines);
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMiningRigCyclePlanner);
                Assert.AreEqual("strategic_ore", panels.LatestMiningRigCyclePlanner.BestOreGood);
                Assert.IsNotNull(panels.LatestFleetBayReadiness);
                Assert.AreEqual(1, panels.LatestFleetBayReadiness.FrozenAssetCount);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_cycle_bay_out", string.Empty));
                Assert.AreEqual("+tv/bay out", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_cycle_survey", "strategic_ore"));
                Assert.AreEqual("@survey deposit#0123456789abcdef", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_cycle_run", "strategic_ore"));
                Assert.AreEqual("@extract/cycle deposit#0123456789abcdef", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fleet_rearm", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fleet_rearm", string.Empty));
                Assert.AreEqual("+bay/order #77=rearm", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fleet_unseal_preview", string.Empty));
                Assert.AreEqual("+ship/mind off", emitted[emitted.Count - 1]);

                // 2-click confirmation guard on unsealing ship mind:
                int beforeUnseal = emitted.Count;
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fleet_unseal_confirm", string.Empty));
                Assert.AreEqual(beforeUnseal, emitted.Count, "First click on UNSEAL must arm confirm only.");
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fleet_unseal_confirm", string.Empty));
                Assert.AreEqual("+ship/mind off go", emitted[emitted.Count - 1]);

                // 2-click confirmation guard on returning recovery loaner:
                int beforeLoaner = emitted.Count;
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fleet_return_loaner", string.Empty));
                Assert.AreEqual(beforeLoaner, emitted.Count, "First click on RET LOANER must arm confirm only.");
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fleet_return_loaner", string.Empty));
                Assert.AreEqual("@recovery/return", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
