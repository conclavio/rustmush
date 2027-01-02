using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// A pilot with a full hold finds the way on, from the playtest of 2026-12-27: what sells here and for how much, why a purchase
    /// does not work, and why the cargo stays aboard. The client runs against the recorded server.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
        private void OpenFullHold()
        {
            FullHoldFeed.Fill(_server);
            OpenTrade(TradeTerminalTab.Exchange);
        }

        private JsonNode TradeFrame => _server.Frames["port.trade"];

        /// <summary>The ship has this aboard now, and the game says so.</summary>
        private void Loads(int limit, params JsonNode[] lots)
        {
            FullHoldFeed.Load(TradeFrame, limit, lots);
            _server.Change("port.trade/ship");
            Follow();
        }

        private void HasMoney(long minor)
        {
            TradeFrame["balance_minor"] = JsonNode.FromLong(minor);
            TradeFrame["balance_text"] = JsonNode.FromString($"{minor / 100}.00cr");
            _server.Change("port.trade/balance");
            Follow();
        }

        /// <summary>The frames of the game go by, and an answer comes in each.</summary>
        private void Frames(int count)
        {
            for (int frame = 0; frame < count; frame++) Follow();
        }

        private static JsonNode Ore(int tonnes, string bid = FullHoldFeed.OreBid) => FullHoldFeed.Lot("metal_ore", "metal ore, run-of-mine", tonnes, "mined", bid);

        private static JsonNode Metals(int tonnes) => FullHoldFeed.Lot("metals", "metal concentrate", tonnes, "unknown", "null");

        /// <summary>What the view of the hold says of this good. The player goes there first.</summary>
        private string InHold(string good)
        {
            if (_coord.Hud.Exchange.View != TacSimTradeView.InHold) _coord.Hud.Exchange.Pick(TacSimTradeView.InHold);
            return Words(TacSimHoldView.RowName + good);
        }

        private string[] ButtonsInHold(string good) => Card(TacSimHoldView.RowName + good).GetComponentsInChildren<Button>().Select(Label).Where(label => label != null && !label.Contains(" cr, takes ")).ToArray();

        /// <summary>Presses a button of a lot, a moment after its row has come.</summary>
        private void Sells(string good, string label)
        {
            InHold(good);
            Time.unscaledTime += 0.6f;
            Card(TacSimHoldView.RowName + good).GetComponentsInChildren<Button>().Single(button => Label(button) == label).onClick.Invoke();
        }

        private Button RowButton(string row, string starts) =>
            Card(row).GetComponentsInChildren<Button>(true).FirstOrDefault(b => b.gameObject.activeSelf && Label(b).StartsWith(starts));

        // ---- Selling from the hold --------------------------------------------------------------------------

        [Test]
        public void AGoodThatSellsHereSaysSoInTheHoldOfTheBoard_AndIsSoldFromThere()
        {
            OpenFullHold();
            Assert.IsFalse(Trade.Listings.Any(row => row.GoodCode == "metal_ore"), "the bid is not on the page that was read");
            StringAssert.Contains("70 cr", InHold("metal_ore"));
            StringAssert.Contains("no buyer here", InHold("metals"));
            StringAssert.Contains("Stickney 280 cr, takes 2,142", InHold("metals").Replace("\n", " "));
            Sells("metal_ore", "Sell all");
            CollectionAssert.AreEqual(new[] { "+market/sell 1=all" }, _sent);
            Assert.AreEqual("Sent|Sent", string.Join("|", ButtonsInHold("metal_ore")), "one lot, so neither button sells it again");

            // The bid takes less than there is.
            Loads(86, Ore(51, FullHoldFeed.OreBid.Replace("240", "24")), Metals(35));
            Follow();
            _sent.Clear();
            StringAssert.Contains("takes 24 t", InHold("metal_ore"));
            Sells("metal_ore", "Sell 24");
            CollectionAssert.AreEqual(new[] { "+market/sell 1=all" }, _sent);
        }

        [Test]
        public void OnePressSellsTheWholeHold_AndLeavesOutWhatNoBidTakesAnyMore()
        {
            OpenFullHold();
            JsonNode Lot(string good, int listing) => FullHoldFeed.Lot(good, good, 10, "mined", listing == 0 ? "null" : FullHoldFeed.OreBid.Replace(@"""listing"":1,", $@"""listing"":{listing},").Replace("240", listing == 3 ? "4" : "240"));
            Loads(86, Ore(20), Lot("ice_ore", 2), Lot("carbon_ore", 3));
            _sent.Clear();
            InHold("metal_ore");
            for (int press = 0; press < 2; press++)
            {
                Time.unscaledTime += 0.6f;
                Assert.IsTrue(_coord.Hud.TriggerExchangeSellAllForTests());
            }
            CollectionAssert.AreEqual(new[] { "+market/sell 1=all" }, _sent);
            Loads(86, Lot("ice_ore", 0), Lot("carbon_ore", 3));
            Frames(2);
            CollectionAssert.AreEqual(new[] { "+market/sell 1=all", "+market/sell 3=all" }, _sent);
        }

        [Test]
        public void ABidThatTheServerDoesNotNameIsNoneToSellInto_AndAnOlderServerLeavesItToTheBoard()
        {
            OpenFullHold();
            Frames(2);
            Assert.IsTrue(Trade.Listings.Any(row => row.ListingId == 1));
            // It is on the board, and perhaps the player's own.
            Loads(86, Ore(51, "null"));
            StringAssert.Contains("no buyer here", InHold("metal_ore"));
            CollectionAssert.IsEmpty(ButtonsInHold("metal_ore"));
            Loads(86, Ore(51, null));
            StringAssert.Contains("70 cr", InHold("metal_ore"));
            CollectionAssert.AreEqual(new[] { "Sell 1", "Sell all" }, ButtonsInHold("metal_ore"));
        }

        [Test]
        public void ThePortWhereTheShipLiesIsNoOtherBuyer()
        {
            _server.Frames["port.trade"]["next_after"] = JsonNode.Null;
            FullHoldFeed.Load(_server.Frames["port.trade"], 86, Ore(51, null));
            OpenTrade(TradeTerminalTab.Exchange);
            StringAssert.Contains("no other buyer in the bulletin", InHold("metal_ore"));
        }

        [Test]
        public void TheCargoWindowSellsFromTheHoldToo()
        {
            FullHoldFeed.Fill(_server);
            OpenClient();
            Follow();
            _coord.Hud.InventoryModal.SetOpen(true);
            Follow();
            StringAssert.Contains("Sells here: 70.00cr/t", Words("InventoryItem_metal_ore"));
            Assert.IsNull(RowButton("InventoryItem_metals", "SELL"));
            _sent.Clear();
            RowButton("InventoryItem_metal_ore", "SELL 51 (+3123cr)").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+market/sell 1=all" }, _sent);
            Assert.IsFalse(RowButton("InventoryItem_metal_ore", TacSimHudController.SentLabel).interactable, "it goes out once");
        }

        // ---- The locker -------------------------------------------------------------------------------------

        [TestCase(false)]
        [TestCase(true)]
        public void CargoThatStaysAboardSaysWhy_AndIsSoldWhereItCouldBeStashed(bool open)
        {
            FullHoldFeed.Fill(_server);
            var locker = TradeFrame["locker"];
            locker["open"] = JsonNode.FromBool(open);
            if (open)
            {
                locker["vault_id"] = JsonNode.FromLong(77);
                locker["items"] = JsonNode.NewArray();
                locker["items"].Add(FullHoldFeed.Lot("volatiles", "water ice", 4, "purchased", null));
            }
            OpenClient();
            Follow();
            _coord.Hud.InventoryModal.SetOpen(true);
            _coord.Hud.InventoryModal.SetLockerViewOpen(true);
            Follow();
            var body = Card("PortLockerTransferBody");
            string[] Buttons() => body.GetComponentsInChildren<Button>().Select(Label).ToArray();
            Assert.AreEqual(FullHoldFeed.StaysAboard, Card("StaysAboard").GetComponent<Text>().text);
            CollectionAssert.DoesNotContain(Buttons(), "OPEN LOCKER");
            Assert.IsFalse(Buttons().Any(label => label.StartsWith("STASH") || label.StartsWith("STOW") || label.StartsWith("CHARTER") || label.StartsWith("NOTHING TO STOW")), string.Join("|", Buttons()));
            StringAssert.DoesNotContain("SELL ONLY", _coord.Hud.InventoryModal.LockerSummarySnapshot);
            CollectionAssert.Contains(Buttons(), "SELL 51 (+3123cr)");
            // What is in the locker can still go aboard.
            Assert.AreEqual(open, Buttons().Contains("<- LOAD"));
            _sent.Clear();
            RowButton("HoldTransfer_metal_ore", "SELL").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+market/sell 1=all" }, _sent);
        }

        [Test]
        public void CargoThatCanLeaveHasBothButtons_AndUnitsHaveNames()
        {
            FullHoldFeed.Fill(_server);
            var stowage = TradeFrame["ship"]["stowage"];
            stowage["stays_aboard"] = JsonNode.Null;
            stowage["charter_locked"] = JsonNode.FromBool(false);
            stowage["supplies"] = JsonNode.Parse(@"[{""good"":""provisions"",""label"":""voyage provisions"",""unit"":""crew_day"",""qty"":117,""movable_qty"":117}]");
            TradeFrame["locker"]["open"] = JsonNode.FromBool(true);
            TradeFrame["locker"]["vault_id"] = JsonNode.FromLong(77);
            OpenClient();
            Follow();
            _coord.Hud.InventoryModal.SetOpen(true);
            _coord.Hud.InventoryModal.SetLockerViewOpen(true);
            Follow();
            Assert.IsNotNull(RowButton("HoldTransfer_metal_ore", "SELL 51"));
            Assert.IsTrue(RowButton("HoldTransfer_metal_ore", "STASH ->").interactable);
            StringAssert.Contains("voyage provisions · 117 crew-days", Words("HoldTransfer_provisions"));
            StringAssert.DoesNotContain("crew_day", Words("PortLockerTransferBody"));
            Assert.IsTrue(Trade.TryEvaluateHaulPostReadiness(5, "metal_ore", "stickney", 100, out var haul));
            StringAssert.Contains("5t metal ore", haul.StatusText);
        }

        // ---- The whole board --------------------------------------------------------------------------------

        [Test]
        public void TheOpenBoardIsReadToItsEnd_OnePageAfterAnother()
        {
            OpenFullHold();
            var second = _server.Frames["port.trade after"];
            var pages = new System.Collections.Generic.Dictionary<long, JsonNode>();
            Assert.AreEqual((20, (ulong?)9), (Trade.Listings.Count, Trade.NextAfterListingId));
            Assert.AreEqual(20, ShownRows.Length);
            second["next_after"] = JsonNode.FromLong(1);
            Follow();
            CollectionAssert.AreEqual(new[] { @"port.trade {""after"":9,""sections"":[""listings""]}" }, _server.Asked);
            var last = second.Clone();
            last["listings"] = JsonNode.NewArray();
            last["next_after"] = JsonNode.Null;
            _server.Frames["port.trade after"] = last;
            Follow();
            CollectionAssert.AreEqual(new[] { @"port.trade {""after"":9,""sections"":[""listings""]}", @"port.trade {""after"":1,""sections"":[""listings""]}" }, _server.Asked);
            Assert.AreEqual((23, (ulong?)null), (Trade.Listings.Count, Trade.NextAfterListingId));
            Assert.AreEqual(23, ShownRows.Length);
            Frames(5);
            Assert.AreEqual(2, _server.Asked.Count, "all was read");
        }

        [Test]
        public void AChangeOfTheBoardReadsItOnceMore_AndAPageThatFailedIsLeftToThePlayer()
        {
            OpenFullHold();
            Frames(2);
            Assert.AreEqual(23, Trade.Listings.Count);
            // The first page ends elsewhere now. The page behind it goes, and the one that follows is read.
            TradeFrame["next_after"] = JsonNode.FromLong(11);
            _server.Asked.Clear();
            Press("Refresh");
            Frames(8);
            Assert.AreEqual(1, _server.Asked.Count(ask => ask.Contains(@"""after"":9")), "it was on the screen when the player asked");
            Assert.AreEqual(1, _server.Asked.Count(ask => ask.Contains(@"""after"":11")));
            Assert.AreEqual(23, Trade.Listings.Count);

            TradeFrame["next_after"] = JsonNode.FromLong(12);
            Press("Refresh");
            _server.Pass(AnsweredMs);
            _server.Refusal = "No more board.";
            _server.Asked.Clear();
            Frames(8);
            Assert.AreEqual(1, _server.Asked.Count(ask => ask.Contains(@"""after"":12")));
            StringAssert.Contains("No more board.\nLoad more\n", _coord.Hud.Sale.Words);
            Assert.AreEqual(20, ShownRows.Length);
        }

        [Test]
        public void ABoardOfMoreThanAHundredListingsIsNotReadToItsEnd()
        {
            FullHoldFeed.Fill(_server);
            var row = TradeFrame["listings"][0].Clone();
            var page = _server.Frames["port.trade after"];
            page["listings"] = JsonNode.NewArray();
            for (int id = 1001; id <= 1080; id++)
            {
                var other = row.Clone();
                other["id"] = JsonNode.FromLong(id);
                page["listings"].Add(other);
            }
            page["next_after"] = JsonNode.FromLong(1001);
            OpenTrade(TradeTerminalTab.Exchange);
            Frames(5);
            Assert.AreEqual((TacSimTradeAndShipState.BoardReadsUpTo, 1, (ulong?)1001), (Trade.Listings.Count, _server.Asked.Count, Trade.NextAfterListingId));
            Assert.AreEqual(100, ShownRows.Length);
            Time.unscaledTime += 0.6f;
            Press("Load more");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(2, _server.Asked.Count, "the player reads on");
        }

        [Test]
        public void OnlyTheBoardItselfIsReadOn()
        {
            FullHoldFeed.Fill(_server);
            OpenTrade(TradeTerminalTab.Prices);
            Frames(3);
            Assert.IsFalse(_server.Asked.Any(ask => ask.Contains("after")));
        }

        [Test]
        public void ABidForWhatIsInTheHoldHasAnAct_AndTheRestHaveNone()
        {
            OpenFullHold();
            Frames(2);
            Journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(FullHoldFeed.Quest()));
            _coord.Hud.RefreshTradeTerminal();
            Assert.AreEqual("Listing_63", RowsNow[0], "the quest buys it");
            _coord.Hud.Exchange.Pick(TacSimTradeView.Wanted);
            CollectionAssert.AreEqual(new[] { 1UL }, SaleRig.Ids(_coord.Hud).Where(id => Reads(id).Says != null), "it is in the hold");
            StringAssert.Contains(" | 51 t | ", SaleRig.Row(_coord.Hud, 1));
        }

        // ---- What is in the way -----------------------------------------------------------------------------

        private (string Says, bool IsOn) BuyMetals => Reads(63);

        private void WantsMetals()
        {
            Journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(FullHoldFeed.Quest()));
            _coord.Hud.RefreshTradeTerminal();
        }

        [Test]
        public void APurchaseThatCannotWorkIsOffAndSaysWhy()
        {
            OpenFullHold();
            WantsMetals();
            Assert.AreEqual(("Hold full", false), BuyMetals);

            // The ore is sold. The rest of the quest fits, and the money reaches.
            Loads(86, Metals(35));
            Assert.AreEqual(("Buy 25 5,000 cr", true), BuyMetals);

            // A part of it fits.
            Loads(50, Metals(35));
            _coord.Hud.SelectCustomTradeQuantity(20);
            Filter("ExchangeLot_25");
            Assert.AreEqual(("Room for 15 t", false), BuyMetals);

            Loads(100, Metals(0));
            HasMoney(100_000);
            Assert.AreEqual(("Short 4,000 cr 5,000 cr", false), BuyMetals);
            Presses(63);
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void AHullTakesNoRoomInTheHold()
        {
            FullHoldFeed.Fill(_server);
            var hull = TradeFrame["listings"].AsArray().First(row => row.Str("side") == "ask").Clone();
            hull["id"] = JsonNode.FromLong(500);
            hull["good"] = hull["good_label"] = JsonNode.FromString("hull.dray");
            hull["available_qty"] = JsonNode.FromLong(1);
            hull["unit_price_minor"] = JsonNode.FromLong(500_000);
            hull["supply_kind"] = JsonNode.FromString("asset");
            TradeFrame["listings"].Add(hull);
            OpenTrade(TradeTerminalTab.Exchange);
            Assert.AreEqual(("Buy 1 5,000 cr", true), Reads(500));
            StringAssert.StartsWith("Dray-class bulk hauler | 5,000 cr | 1 | ", SaleRig.Row(_coord.Hud, 500));
            Filter("ExchangeLot_Max");
            Assert.AreEqual(("Buy 1 5,000 cr", true), Reads(500));
            Assert.AreEqual(("Hold full", false), BuyMetals);
            HasMoney(400_000);
            Assert.AreEqual(("Short 1,000 cr 5,000 cr", false), Reads(500));
        }

        [Test]
        public void AFullShipAtAnotherPortIsInNobodysWay_AndALockerCanBeOpenedHere()
        {
            OpenFullHold();
            WantsMetals();
            TradeFrame["ship"]["port"] = JsonNode.FromString("stickney_yards");
            TradeFrame["locker"]["open"] = JsonNode.FromBool(false);
            _server.Change("port.trade/ship");
            _server.Change("port.trade/locker");
            Follow();
            Assert.AreEqual(("No locker", false), BuyMetals);
            StringAssert.StartsWith("No ship of yours is here. Buys need a locker. An empty one costs nothing. What lies in it costs 1 cr a started tonne each hour (each game day). | Open a locker\n", _coord.Hud.Sale.Words);

            _coord.Hud.InventoryModal.SetOpen(true);
            _coord.Hud.InventoryModal.SetLockerViewOpen(true);
            Follow();
            CollectionAssert.Contains(Card("PortLockerTransferBody").GetComponentsInChildren<Button>().Select(Label), "OPEN LOCKER");
        }

        [Test]
        public void TheShipSaysThatSheIsFullToThoseAboardToo()
        {
            OpenFullHold();
            WantsMetals();
            foreach (var page in new[] { TradeFrame, _server.Frames["port.trade after"] })
            {
                page["venue"] = page["port_name"] = JsonNode.Null;
                page["aboard_docked_port"] = JsonNode.FromString("Ceres Freeport");
            }
            _server.Change("port.trade/ship");
            Follow();
            Assert.IsEmpty(Trade.ActiveVenue);
            StringAssert.Contains("No room: 25 t more to buy, 0 t free.", Journal.TrackerDetailSnapshot);
        }

        [Test]
        public void WhatTheHoldBringsHereIsLessThePartOfThePort()
        {
            OpenFullHold();
            Loads(86, Ore(51, FullHoldFeed.OreBid.Replace(@"""net_unit_minor"":7000", @"""net_unit_minor"":6720")));
            var sale = TacSimHoldSales.Of(Trade, null).Single();
            // The Co-op takes a quarter of what the price is above its own, 35 cr. That is a guess, and it is said in whole credits.
            Assert.AreEqual((51, 51 * (6720L - 875L) / 100 * 100, true, (long?)sale.NetMinor), (sale.Takes, sale.NetMinor, sale.IsAbout, sale.GainMinor));
        }

        [Test]
        public void ARunWhoseGoodsAreNotForSaleHereHasNothingInTheWay()
        {
            OpenFullHold();
            var quest = FullHoldFeed.Quest();
            quest["active"][0]["checkpoints"][0]["checked"] = JsonNode.FromBool(true);
            Journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(quest));
            StringAssert.Contains("No room: 25 t more to buy", Journal.TrackerDetailSnapshot, "this port sells the metals");
            // At the buyer's, a part of the load is sold already.
            TradeFrame["listings"].AsArray().RemoveAll(row => row.Str("good") == "metals");
            Press("Refresh");
            Frames(3);
            StringAssert.DoesNotContain("No room", Journal.TrackerDetailSnapshot);
        }

        // ---- What a view and a search hide ------------------------------------------------------------------

        /// <summary>The rows of the view that is open.</summary>
        private string[] RowsNow => SaleRig.Ids(_coord.Hud).Select(id => $"Listing_{id}").ToArray();

        /// <summary>Those of what is for sale, and then those of what is wanted.</summary>
        private string[] ShownRows
        {
            get
            {
                var view = _coord.Hud.Exchange.View;
                var both = new[] { TacSimTradeView.ForSale, TacSimTradeView.Wanted }.SelectMany(one =>
                {
                    _coord.Hud.Exchange.Pick(one);
                    return RowsNow;
                }).ToArray();
                _coord.Hud.Exchange.Pick(view);
                return both;
            }
        }

        /// <summary>The line above the list, or nothing.</summary>
        private string HiddenLine => _coord.Hud.Sale.Words.Split('\n').FirstOrDefault(line => line.StartsWith("Showing only")) ?? string.Empty;

        private void Filter(string pill) => Card(pill).GetComponent<Button>().onClick.Invoke();

        private void OpensPlainly() => _coord.Hud.OpenTradeAndSailingModal("EXCHANGE", openSailingTab: false);

        /// <summary>All 23 listings are read, and nothing hides one.</summary>
        private void OpenWholeBoard()
        {
            OpenFullHold();
            Frames(2);
            Assert.AreEqual((TacSimTradeView.ForSale, 10, 23, ""), (_coord.Hud.Exchange.View, RowsNow.Length, ShownRows.Length, HiddenLine));
        }

        [Test]
        public void ABoardThatIsOpenedPlainlyShowsAllOfItsRows()
        {
            OpenWholeBoard();
            _coord.Hud.SetExchangeSearchQuery("ore");
            Assert.Less(RowsNow.Length, 10);
            Filter("ExchangeFilter_InHold");
            Assert.AreEqual(1, _coord.Hud.VisibleVendorHoldRowCount);
            CloseTrade();
            OpensPlainly();
            Assert.AreEqual((TacSimTradeView.ForSale, 23, "", string.Empty), (_coord.Hud.Exchange.View, ShownRows.Length, HiddenLine, _coord.Hud.ExchangeSearchInputForTests.text));

            // What a button of the cargo window opened ends with the window.
            CloseTrade();
            _coord.Hud.InventoryModal.SetOpen(true);
            Follow();
            _coord.Hud.InventoryModal.SelectItemByGoodId("metal_ore");
            Press("SELL HERE");
            Follow();
            Assert.AreEqual(TacSimTradeView.InHold, _coord.Hud.Exchange.View);
            CloseTrade();
            OpensPlainly();
            Assert.AreEqual((TacSimTradeView.ForSale, 23, ""), (_coord.Hud.Exchange.View, ShownRows.Length, HiddenLine));

            // And so does what the tab of the prices set.
            _coord.Hud.JumpFromHistoryToExchange("metals");
            Assert.AreEqual("Showing only what matches \"metals\". 9 offers are hidden. | Show all", HiddenLine);
            CloseTrade();
            OpensPlainly();
            Assert.AreEqual((23, ""), (ShownRows.Length, HiddenLine));
        }

        [Test]
        public void AViewEndsWhereThePlayerComesToAnotherPort()
        {
            OpenWholeBoard();
            void StandsAt(string venue)
            {
                foreach (var page in new[] { TradeFrame, _server.Frames["port.trade after"] }) page["venue"] = venue == null ? JsonNode.Null : JsonNode.FromString(venue);
                Press("Refresh");
                Frames(3);
                Assert.AreEqual(venue ?? string.Empty, Trade.ActiveVenue);
            }
            Filter("ExchangeFilter_Wanted");
            _coord.Hud.SetExchangeSearchQuery("ore");
            _coord.Hud.Exchange.SetLot(25);
            // Aboard there is no board, and back ashore at this port it is the same one.
            StandsAt(null);
            Assert.AreEqual(TacSimTradeView.Wanted, _coord.Hud.Exchange.View, "a step aboard moves nobody");
            StandsAt("ceres");
            Assert.AreEqual((TacSimTradeView.Wanted, "ore", 25), (_coord.Hud.Exchange.View, _coord.Hud.Exchange.Search, _coord.Hud.Exchange.Lot));
            StandsAt("stickney");
            Assert.AreEqual((TacSimTradeView.ForSale, "", 1, ""), (_coord.Hud.Exchange.View, _coord.Hud.Exchange.Search, _coord.Hud.Exchange.Lot, HiddenLine));
        }

        [Test]
        public void AViewThatAButtonOpensHoldsAtAPortWhoseBoardWasNotOpenYet()
        {
            OpenWholeBoard();
            CloseTrade();
            foreach (var page in new[] { TradeFrame, _server.Frames["port.trade after"] }) page["venue"] = JsonNode.FromString("stickney");
            _server.Change("port.trade/listings");
            Frames(3);
            Assert.AreEqual("stickney", Trade.ActiveVenue);
            _coord.Hud.InventoryModal.SetOpen(true);
            Frames(2);
            _coord.Hud.InventoryModal.SelectItemByGoodId("metal_ore");
            Press("SELL HERE");
            Frames(2);
            Assert.AreEqual(TacSimTradeView.InHold, _coord.Hud.Exchange.View);
        }

        [Test]
        public void ALineSaysWhatTheSearchHides_AndShowsItAgain()
        {
            OpenWholeBoard();
            Filter("ExchangeFilter_Wanted");
            Assert.AreEqual((13, ""), (RowsNow.Length, HiddenLine), "the other side is no hidden row");

            _coord.Hud.SetExchangeSearchQuery("ore");
            Assert.AreEqual((3, "Showing only what matches \"ore\". 10 bids are hidden. | Show all"), (RowsNow.Length, HiddenLine));
            Filter("ExchangeFilter_ForSale");
            Assert.AreEqual("Showing only what matches \"ore\". 8 offers are hidden. | Show all", HiddenLine, "the search stays with another view");
            // Nothing is found: the table says so, and has the way back.
            _coord.Hud.SetExchangeSearchQuery("hauler power");
            Assert.AreEqual((0, ""), (RowsNow.Length, HiddenLine));
            StringAssert.StartsWith("1 bid matches under Wanted. | Show\n", _coord.Hud.Sale.Words);
            StringAssert.Contains("No listings match the current search.\nShow all", _coord.Hud.Sale.Words);
            Time.unscaledTime += 0.6f;
            Press("Show");
            Assert.AreEqual((TacSimTradeView.Wanted, 1), (_coord.Hud.Exchange.View, RowsNow.Length));
            Time.unscaledTime += 0.6f;
            Press("Show all");
            Filter("ExchangeFilter_InHold");
            _coord.Hud.SetExchangeSearchQuery("ore");
            StringAssert.Contains("1 lot does not match \"ore\". [Show all]", _coord.Hud.HoldView.Words);
            _coord.Hud.SetExchangeSearchQuery("no such good");
            StringAssert.Contains("No lot matches \"no such good\".", _coord.Hud.HoldView.Words);
            Filter("ExchangeFilter_Wanted");
            _coord.Hud.SetExchangeSearchQuery(string.Empty);
            Assert.AreEqual((13, "", string.Empty), (RowsNow.Length, HiddenLine, _coord.Hud.ActiveExchangeSearchQuery));
        }

        [Test]
        public void TheRowOfTheQuestStandsFirst()
        {
            // Nobody pays more for metals than they cost here.
            TradeFrame["market_bulletins"]["by_good"]["metals"] = JsonNode.NewArray();
            OpenWholeBoard();
            WantsMetals();
            Assert.AreEqual(("Listing_63", 10), (RowsNow[0], RowsNow.Length));
            // A search hides it, and the line says so.
            _coord.Hud.SetExchangeSearchQuery("ice");
            CollectionAssert.DoesNotContain(RowsNow, "Listing_63");
            StringAssert.Contains(" are hidden.", HiddenLine);

            // The load is aboard for Stickney: this board sells none of it any more.
            Time.unscaledTime += 0.6f;
            Press("Show all");
            Loads(100, Metals(60));
            Press("Refresh");
            Frames(3);
            Assert.AreNotEqual("Listing_63", RowsNow[0]);
        }

        // ---- What only the server knows ---------------------------------------------------------------------

        /// <summary>A good whose cost is `mixed`, as the server sends it: so much in all, spread over all that is aboard.</summary>
        private static JsonNode Mixed(string good, int tonnes, long totalMinor)
        {
            var lot = FullHoldFeed.Lot(good, good, tonnes, "mixed", null);
            lot["avg_cost_minor"] = JsonNode.FromLong(totalMinor / tonnes);
            lot["total_cost_minor"] = JsonNode.FromLong(totalMinor);
            return lot;
        }

        /// <summary>The player's order of metals is in this state, and the hint of the orders says so.</summary>
        private void OrderOfMetalsIs(string state)
        {
            Rows("my_orders", BookFeed.Order(30, state, 41, "metal concentrate", 820_000));
            _server.Change("port.finance/my_orders");
            Follow();
        }

        /// <summary>The purchase settles, and the server books what the metals cost a little later. Only the orders are told of.</summary>
        private void MetalsSettle(int tonnes)
        {
            _server.Asked.Clear();
            OrderOfMetalsIs("settled");
            Frames(3);
            Assert.IsFalse(_server.Asked.Any(ask => ask.Contains("ship")), "the cost is not booked yet: " + string.Join("\n", _server.Asked));
            FullHoldFeed.Load(TradeFrame, 86, Mixed("metals", tonnes, tonnes * 20_000L));
            TradeFrame["ship"]["stowage"]["items"][0]["cost_source"] = JsonNode.FromString("purchased");
            Time.unscaledTime += 11f;
            Frames(2);
            StringAssert.Contains("200 cr", InHold("metals"));
            _server.Asked.Clear();
            Time.unscaledTime += 11f;
            Frames(2);
            CollectionAssert.IsEmpty(_server.Asked, "the cost is known");
        }

        [Test]
        public void TheCostOfAPartOfTheGoodsIsNotTheirCost()
        {
            Rows("my_orders", BookFeed.Order(30, "paid", 41, "metal concentrate", 820_000));
            OpenFullHold();
            // 35 t for 200 cr each are in the books, and 41 t came aboard since.
            Loads(86, Mixed("metals", 76, 700_000));
            Frames(2);
            string row = InHold("metals");
            StringAssert.Contains("not known yet", row);
            StringAssert.DoesNotContain("+", row);
            Assert.IsNull(Trade.EstimateCargoLotNetProfitMinor(Trade.CargoLots[0]));
            _coord.Hud.InventoryModal.SetOpen(true);
            _coord.Hud.InventoryModal.SelectItemByGoodId("metals");
            StringAssert.Contains("Cost not known yet", Words("InventoryItem_metals"));
            _coord.Hud.InventoryModal.SetOpen(false);
            OpensPlainly();
            // As many as before came aboard: the sum divides evenly, and is as wrong.
            Loads(86, Mixed("metals", 70, 700_000));
            StringAssert.Contains("not known yet", InHold("metals"));
            MetalsSettle(70);
        }

        [Test]
        public void TheCostOfAFirstPurchaseComesWhenItHasSettled()
        {
            OpenFullHold();
            Loads(86, Metals(60));
            Frames(2);
            StringAssert.Contains("not known", InHold("metals"));
            StringAssert.DoesNotContain("not known yet", InHold("metals"));
            OrderOfMetalsIs("paid");
            Frames(1);
            StringAssert.Contains("not known yet", InHold("metals"));
            // However long it takes, the hold is not read over and over.
            _server.Asked.Clear();
            Time.unscaledTime += 300f;
            Frames(3);
            CollectionAssert.IsEmpty(_server.Asked);
            MetalsSettle(60);
        }

        [Test]
        public void APurchaseThatSettledBehindAClosedWindowHasItsCostInTheNextOne()
        {
            OpenFullHold();
            Loads(86, Metals(60));
            CloseTrade();
            FullHoldFeed.Load(TradeFrame, 86, Mixed("metals", 60, 1_200_000));
            TradeFrame["ship"]["stowage"]["items"][0]["cost_source"] = JsonNode.FromString("purchased");
            OpensPlainly();
            Frames(2);
            StringAssert.Contains("200 cr", InHold("metals"));
        }

        [Test]
        public void GoodsThatCameAnotherWayPromiseNoCost()
        {
            OpenFullHold();
            // The stores of the last captain, and 10 days that were bought.
            var supplies = JsonNode.NewArray();
            supplies.Add(Mixed("provisions", 117, 5_000));
            TradeFrame["ship"]["stowage"]["supplies"] = supplies;
            Loads(86, Mixed("metals", 76, 700_000));
            Frames(2);
            StringAssert.Contains("of a part unknown", InHold("metals"));
            Assert.IsNull(Trade.SupplyLots.Single().UnitCostMinor);
            _server.Asked.Clear();
            for (int minute = 0; minute < 3; minute++)
            {
                Time.unscaledTime += 61f;
                Frames(2);
            }
            CollectionAssert.IsEmpty(_server.Asked);
        }

        [Test]
        public void OreThatWasPartlyBoughtHasAnAverageOfAll()
        {
            OpenFullHold();
            Loads(86, Mixed("metal_ore", 20, 60_000));
            StringAssert.Contains("30 cr", InHold("metal_ore"));
            StringAssert.Contains("partly mined", InHold("metal_ore"));
            Loads(86, Mixed("metal_ore", 21, 60_000));
            StringAssert.Contains("of a part unknown", InHold("metal_ore"));
        }
    }
}
