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
    /// Wave PJ: Portfolio Net Worth & Working Capital Ledger + Bay Repair & Refit Cashflow Sequencer.
    /// </summary>
    public sealed class TacSimWavePJNetWorthAndRefitCashflowTests
    {
        private static TacSimTradeAndShipState BuildTradeWithCash(long creditsMinor)
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": {creditsMinor},
                ""balance_text"": ""{creditsMinor / 100.0:0.00}cr"",
                ""listings"": [],
                ""ship"": {{
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""ceres"",
                    ""stowage"": {{ ""cargo_kg"": 0, ""cargo_limit_kg"": 60000, ""cargo_l"": 0, ""cargo_limit_l"": 80000, ""items"": [] }}
                }}
            }}"));
            return trade;
        }


        [Test]
        public void BuildNetWorthAllocationAdvisor_ComputesNetWorthWithoutDoubleCountingLockerAndFlagsIdleCapital()
        {
            var trade = BuildTradeWithCash(500000L); // 5,000cr cash
            var cargoLiq = new CargoLiquidationPlan(); // 3t in the hold and 6t in the locker, worth 9,000cr together
            cargoLiq.Rows.Add(new CargoLiquidationRow { GoodId = "metals", HoldQty = 3, LockerQty = 6, TotalQty = 9, BestValueMinor = 900000L });
            var locker = new LockerEconomicsAdvisor { IsOpen = true, TotalLockerValueMinor = 600000L };
            var book = new PersonalOrderBookAdvisorPlan
            {
                ListingCount = 1,
                UndercutCount = 1,
                TotalAskInventoryMinor = 400000L,
                TotalEscrowedBidMinor = 100000L
            };
            book.Rows.Add(new PersonalListingAuditRow
            {
                ListingId = "77",
                Side = "ask",
                TotalExposureMinor = 400000L,
                Status = "undercut"
            });
            var debt = new DebtSolvencyPlan { DebtCount = 1, TotalDebtMinor = 100000L, TotalObligationsMinor = 100000L };
            var treasury = new TreasuryLiquidityAdvisorPlan { FreeLiquidCapitalMinor = 200000L };

            var nw = TacSimEconomyParsers.BuildNetWorthAllocationAdvisor(trade, cargoLiq, locker, book, debt, treasury, null);
            Assert.AreEqual(300000L, nw.HoldCargoMinor, "Hold cargo must subtract locker value to prevent double-counting.");
            Assert.AreEqual(600000L, nw.LockerCargoMinor);
            Assert.AreEqual(2100000L, nw.GrossAssetsMinor);
            Assert.AreEqual(2000000L, nw.NetWorthMinor);
            Assert.AreEqual(1000000L, nw.IdleCapitalMinor);
            Assert.AreEqual(48, nw.IdleCapitalPct);
            Assert.AreEqual("capital_trapped", nw.Status);
        }

        [Test]
        public void EconomyPanels_WavePJNetWorthAndRefitCashflowOrderBatchGuardTwoClickConfirm()
        {
            var root = new GameObject("WavePJRoot");
            try
            {
                var trade = BuildTradeWithCash(80000L);
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                BookFeed.Give(panels, TradeTerminalTab.Industry, ("bay", BookFeed.List(TacSimBayRows.Row(string.Empty,
                    TacSimBayRows.Job("rebuild:hull", 400), TacSimBayRows.Job("mend:drive", 300), TacSimBayRows.Job("rearm:autocannon", 250), TacSimBayRows.Job("mend:paint", 150)))));
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestNetWorthAllocation);
                Assert.AreEqual(80000L, panels.LatestNetWorthAllocation.NetWorthMinor);
                Assert.AreEqual("Fund 3/4 Now", panels.LatestRepairBudget.Label);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("net_worth_debts", string.Empty));
                BookFeed.AssertShows(hud, emitted);
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("net_worth_accounts", string.Empty));
                Assert.AreEqual("@account/list", emitted[emitted.Count - 1]);

                // 2-click confirm guard on max-affordable repair batch
                int beforeOrder = emitted.Count;
                const string order = "+bay/order #77=mend:drive,rearm:autocannon,mend:paint";
                panels.BayActForTests(order).onClick.Invoke();
                Assert.AreEqual(beforeOrder, emitted.Count, "First click on ORDER must arm confirm only.");
                panels.BayActForTests(order).onClick.Invoke();
                Assert.AreEqual(order, emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
