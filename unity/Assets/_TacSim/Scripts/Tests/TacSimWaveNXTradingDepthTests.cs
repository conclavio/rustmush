using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimWaveNXTradingDepthTests
    {
        private GameObject _root;
        private TacSimHudController _hud;
        private TacSimEconomyPanels _panels;
        private TacSimInventoryModal _inventory;
        private TacSimTradeAndShipState _trade;
        private readonly List<string> _dispatched = new List<string>();

        [SetUp]
        public void SetUp()
        {
            _dispatched.Clear();
            _root = new GameObject("WaveNXTestRoot");
            _trade = new TacSimTradeAndShipState();
            _trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""port_name"": ""Ceres Freeport"",
                ""credits_minor"": 500000,
                ""balance_text"": ""5,000.00cr"",
                ""ship"": {
                    ""hull_id"": ""#42"",
                    ""name"": ""Slack Water"",
                    ""hull_class"": ""Dray"",
                    ""docked"": true,
                    ""stowage"": {
                        ""vault_id"": 101,
                        ""cargo_kg"": 12000,
                        ""cargo_max_kg"": 100000,
                        ""cargo_l"": 8000,
                        ""cargo_max_l"": 120000,
                        ""propellant_kg"": 40000,
                        ""propellant_max_kg"": 80000,
                        ""provisions_days"": 30,
                        ""provisions_max_days"": 120,
                        ""cargo"": [
                            { ""good"": ""metals"", ""label"": ""Refined Metals"", ""qty"": 12, ""movable_qty"": 12, ""unit"": ""t"", ""mass_kg"": 12000 }
                        ]
                    }
                },
                ""locker"": {
                    ""open"": true,
                    ""venue"": ""ceres"",
                    ""vault_id"": 202,
                    ""mass_kg"": 8000,
                    ""mass_limit_kg"": 50000,
                    ""volume_l"": 4000,
                    ""volume_limit_l"": 60000,
                    ""rate_minor"": 500,
                    ""rate_text"": ""5.00cr/day"",
                    ""arrears_minor"": 0,
                    ""arrears_text"": ""0.00cr"",
                    ""items"": [
                        { ""good"": ""metals"", ""label"": ""Refined Metals"", ""qty"": 8, ""movable_qty"": 8, ""unit"": ""t"", ""mass_kg"": 8000 }
                    ]
                },
                ""listings"": [
                    {
                        ""id"": 77,
                        ""side"": ""bid"",
                        ""good"": ""metals"",
                        ""good_label"": ""Refined Metals"",
                        ""vendor_name"": ""Occator Smelter"",
                        ""venue"": ""ceres"",
                        ""available_qty"": 25,
                        ""unit"": ""t"",
                        ""unit_price_minor"": 24000,
                        ""price_text"": ""240.00cr"",
                        ""is_personal"": true,
                        ""funded"": true
                    }
                ]
            }"));

            _hud = _root.AddComponent<TacSimHudController>();
            _hud.OnCommandSubmitted += cmd => _dispatched.Add(cmd);
            _hud.BuildHud();
            _hud.BindTradeState(_trade);
            _hud.SwitchTradeTerminalTab(TradeTerminalTab.History, autoQuery: false);
            _panels = _hud.EconomyPanels;

            _inventory = _root.AddComponent<TacSimInventoryModal>();
            _inventory.BuildModal(_root.transform, null);
            _inventory.BindTradeState(_trade);
            _inventory.OnTransferCommandRequested += cmd => _dispatched.Add(cmd);
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.DestroyImmediate(_root);
        }

        [Test]
        public void Formatters_EmitExactServerCommands_ForBidOtcOrgLotsAndLockerSell()
        {
            Assert.AreEqual(
                "+market/post lot#0123456789abcdef price=25000 days=14 to=Vex as=house_kestrel market=stickney",
                TacSimEconomyParsers.FormatPersonalPostCommand(
                    "lot#0123456789abcdef", 250m, 14, "Vex", "house_kestrel", "stickney"));

            Assert.AreEqual(
                "+market/bid tacsim:metal_ore qty=20 price=6500 into=202 days=5 to=#19 market=ceres",
                TacSimEconomyParsers.FormatPersonalBidCommand(
                    "metal_ore", 20, 65m, 202UL, 5, "#19", "ceres"));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatPersonalBidCommand("metals", 0, 100m, 202UL));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatPersonalBidCommand("metals", 5, 100m, 0UL));

            Assert.AreEqual("@inv/lots 101 metals", TacSimEconomyParsers.FormatInvLotsCommand(101UL, "tacsim:metals"));
            Assert.AreEqual("@inv/lot lot#0123456789abcdef", TacSimEconomyParsers.FormatInvLotInspectCommand("0123456789abcdef"));
            Assert.AreEqual("@inv/split lot#0123456789abcdef=4", TacSimEconomyParsers.FormatInvSplitCommand("lot#0123456789abcdef", 4));
            Assert.AreEqual(
                "@inv/merge lot#0123456789abcdef,lot#fedcba9876543210",
                TacSimEconomyParsers.FormatInvMergeCommand(new[] { "lot#0123456789abcdef", "fedcba9876543210" }));
            Assert.AreEqual("@inv/dissolve lot#0123456789abcdef", TacSimEconomyParsers.FormatInvDissolveCommand("lot#0123456789abcdef"));
            Assert.AreEqual("@inv/crystallize 101/metals=6/80", TacSimEconomyParsers.FormatInvCrystallizeCommand(101UL, "metals", 6, 80));
            Assert.AreEqual("@inv/crystallize 101/metals=6", TacSimEconomyParsers.FormatInvCrystallizeCommand(101UL, "metals", 6, 0));

            Assert.AreEqual("+market/sell 77=5 from=202", TacSimTradeAndShipState.FormatOneClickSellCommand(77UL, 5, false, 202UL));
            Assert.AreEqual("+market/sell 77=all from=202", TacSimTradeAndShipState.FormatOneClickSellCommand(77UL, 5, true, 202UL));
            Assert.AreEqual("+market/sell 77=all", TacSimTradeAndShipState.FormatOneClickSellCommand(77UL, 5, true));
        }

        [Test]
        public void Parsers_DecodeInventoryLotsLineage_MarketShowAndVendors_AndPersonalMetadata()
        {
            var lotsView = TacSimEconomyParsers.ParseInventoryLotsLines(new[]
            {
                "Lots at vault#101:",
                "  lot#0123456789abcdef — 10 metals (grade 75)",
                "  lot#fedcba9876543210 — 4 metals (grade 75)",
                "  … 64 records visited and more remain; continue with @inv/lots 101 after=cursor99",
                "lot#0123456789abcdef — 10 metals (grade 75) at vault#101, lineage depth 2",
                "  origin: tacsim/extract/abcd1234",
            });
            Assert.AreEqual(101UL, lotsView.VaultId);
            Assert.AreEqual(2, lotsView.Lots.Count);
            Assert.AreEqual("lot#0123456789abcdef", lotsView.Lots[0].LotId);
            Assert.AreEqual(10, lotsView.Lots[0].Quantity);
            Assert.AreEqual(75, lotsView.Lots[0].Grade);
            Assert.AreEqual("@inv/lots 101 after=cursor99", lotsView.ContinuationCommand);
            Assert.IsNotNull(lotsView.InspectedDetail);
            Assert.AreEqual(2, lotsView.InspectedDetail.LineageDepth);
            Assert.AreEqual(1, lotsView.InspectedDetail.LineageLines.Count);

            var dirView = TacSimEconomyParsers.ParseMarketDirectoryLines(new[]
            {
                "#77 Refined Metals — wanted 25 × 240.00cr [ceres] at Occator Smelter (private offer)",
                "  supply: a standing bid, escrowed; the bidder buys this",
                "#12 Occator Smelter — ceres",
                "#15 Stickney Yard Factor — stickney",
            });
            Assert.IsNotNull(dirView.ListingDetail);
            Assert.IsTrue(dirView.ListingDetail.IsBid);
            Assert.IsTrue(dirView.ListingDetail.IsPrivate);
            Assert.AreEqual("Occator Smelter", dirView.ListingDetail.ShopName);
            Assert.AreEqual("a standing bid, escrowed; the bidder buys this", dirView.ListingDetail.SupplyText);
            Assert.AreEqual(2, dirView.Vendors.Count);
            Assert.AreEqual("Stickney Yard Factor", dirView.Vendors[1].Name);

            var desk = TacSimEconomyParsers.ParsePersonalMarketLines(new[]
            {
                "Your listings:",
                "#901 Refined Metals — 10 × 250.00cr [ceres] (private offer)",
                "You hold 1 of the 8 listings a seller may.",
                "Listed as House Kestrel:",
                "#902 Structural Alloys — 5 × 420.00cr [stickney]",
            });
            Assert.AreEqual(2, desk.Listings.Count);
            Assert.IsTrue(desk.Listings[0].IsPrivate);
            Assert.AreEqual("+market/show 901", desk.Listings[0].InspectCommand);
            Assert.AreEqual("House Kestrel", desk.Listings[1].OrgLabel);
        }

        [Test]
        public void PanelsAndLocker_DispatchLiveBuyBid_LotOperations_Directory_AndDirectLockerSell()
        {
            // 1. Player Buy Bid composer: live escrow preview + 2-click armed confirm
            _panels.SetPersonalBidDraftForTests("metal_ore", 10, 80m, days: 5, privateTo: "Sera", marketVenue: "ceres");
            StringAssert.Contains("800.00cr into vault#202", _panels.BidEscrowHintSnapshot);
            StringAssert.Contains("AFFORDABLE", _panels.BidEscrowHintSnapshot);
            _dispatched.Clear();
            Assert.IsTrue(_panels.TriggerPersonalBidSubmitForTests());
            Assert.AreEqual(0, _dispatched.Count, "First click arms 2-click confirm");
            Assert.IsTrue(_panels.TriggerPersonalBidSubmitForTests());
            Assert.AreEqual(1, _dispatched.Count);
            Assert.AreEqual("+market/bid tacsim:metal_ore qty=10 price=8000 into=202 days=5 to=Sera market=ceres", _dispatched[0]);

            // Unaffordable bid disables submit button
            _panels.SetPersonalBidDraftForTests("metals", 100, 100m); // 10,000cr > 5,000cr
            StringAssert.Contains("INSUFFICIENT CREDITS", _panels.BidEscrowHintSnapshot);
            Assert.IsFalse(_panels.TriggerPersonalBidSubmitForTests());

            // 2. Lot Inspector: Query, Crystallize, Use for Post Ask, Lineage, Split, Merge, 2-click Dissolve
            _dispatched.Clear();
            Assert.IsTrue(_panels.TriggerInvLotsQueryForTests(lockerVault: false));
            Assert.AreEqual("@inv/lots 101", _dispatched[0]);
            Assert.IsTrue(_panels.TriggerInvLotsQueryForTests(lockerVault: true));
            Assert.AreEqual("@inv/lots 202", _dispatched[1]);
            Assert.IsTrue(_panels.TriggerCrystallizeForTests("metals", 6, grade: 80, useLockerVault: false));
            Assert.AreEqual("@inv/crystallize 101/metals=6/80", _dispatched[2]);

            _panels.IngestTabEchoLines(TradeTerminalTab.History, new[]
            {
                "Lots at vault#101:",
                "  lot#0123456789abcdef — 10 metals (grade 75)",
                "  lot#fedcba9876543210 — 4 metals (grade 75)",
            });
            Assert.AreEqual(2, _panels.ParsedInventoryLotCount);
            _dispatched.Clear();

            Assert.IsTrue(_panels.TriggerUseLotForAskForTests("lot#0123456789abcdef"));
            Assert.IsTrue(_panels.IsPersonalPostOpen);
            _panels.SetPersonalPostTargetAndPriceForTests("lot#0123456789abcdef", 235m, 7, "Vex", "house_kestrel", "ceres");
            Assert.IsTrue(_panels.TriggerPersonalPostSubmitForTests());
            Assert.AreEqual("+market/post lot#0123456789abcdef price=23500 days=7 to=Vex as=house_kestrel market=ceres", _dispatched[0]);

            _dispatched.Clear();
            Assert.IsTrue(_panels.TriggerInspectLotForTests("lot#0123456789abcdef"));
            Assert.AreEqual("@inv/lot lot#0123456789abcdef", _dispatched[0]);

            Assert.IsTrue(_panels.TriggerSplitLotForTests("lot#0123456789abcdef"));
            Assert.AreEqual("@inv/split lot#0123456789abcdef=5", _dispatched[1]);

            Assert.IsTrue(_panels.TriggerToggleMergeLotForTests("lot#0123456789abcdef"));
            Assert.IsFalse(_panels.TriggerMergeSelectedLotsForTests(), "Need 2+ lots selected to merge");
            Assert.IsTrue(_panels.TriggerToggleMergeLotForTests("lot#fedcba9876543210"));
            Assert.IsTrue(_panels.TriggerMergeSelectedLotsForTests());
            Assert.AreEqual("@inv/merge lot#0123456789abcdef,lot#fedcba9876543210", _dispatched[2]);

            // 2-click armed Dissolve
            _dispatched.Clear();
            Assert.IsTrue(_panels.TriggerDissolveLotForTests("lot#0123456789abcdef"));
            Assert.AreEqual(0, _dispatched.Count);
            Assert.IsTrue(_panels.TriggerDissolveLotForTests("lot#0123456789abcdef"));
            Assert.AreEqual("@inv/dissolve lot#0123456789abcdef", _dispatched[0]);

            // 3. Listing Detail (`+market/show`) & Vendor Directory (`+market/vendors`)
            _dispatched.Clear();
            Assert.IsTrue(_panels.TriggerMarketVendorsForTests());
            Assert.AreEqual("+market/vendors", _dispatched[0]);
            _panels.IngestTabEchoLines(TradeTerminalTab.History, new[]
            {
                "Your listings:",
                "#901 Refined Metals — 10 × 250.00cr [ceres]",
                "#901 Refined Metals — 10 × 250.00cr [ceres] (private offer)",
                "  supply: held stock, reserved for this listing",
                "#12 Occator Smelter — ceres",
            });
            Assert.AreEqual(1, _panels.ParsedMarketVendorCount);
            StringAssert.Contains("held stock, reserved for this listing", _panels.MarketDirectorySnapshot);
            StringAssert.Contains("Occator Smelter", _panels.MarketDirectorySnapshot);
            _dispatched.Clear();
            Assert.IsTrue(_panels.TriggerListingShowForTests("901"));
            Assert.AreEqual("+market/show 901", _dispatched[0]);

            // 4. Direct Sell from Port Locker (`+market/sell 77=all from=202`) in Inventory Modal
            _inventory.SetLockerViewOpen(true);
            _inventory.RefreshContents();
            _dispatched.Clear();
            Assert.IsTrue(_inventory.TriggerLockerDirectSellForTests("metals"));
            Assert.AreEqual(1, _dispatched.Count);
            Assert.AreEqual("+market/sell 77=all from=202", _dispatched[0]);
        }
    }
}
