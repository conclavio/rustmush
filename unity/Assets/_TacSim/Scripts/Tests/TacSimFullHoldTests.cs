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

        private Button RowButton(string row, string starts) =>
            Card(row).GetComponentsInChildren<Button>(true).FirstOrDefault(b => b.gameObject.activeSelf && Label(b).StartsWith(starts));

        // ---- Selling from the hold --------------------------------------------------------------------------

        [Test]
        public void AGoodThatSellsHereSaysSoInTheHoldOfTheBoard_AndIsSoldFromThere()
        {
            OpenFullHold();
            Assert.IsFalse(Trade.Listings.Any(row => row.GoodCode == "metal_ore"), "the bid is not on the page that was read");
            StringAssert.Contains("Sells here: 70.00cr/t", Words("VendorHold_metal_ore"));
            StringAssert.DoesNotContain("Sells here", Words("VendorHold_metals"));
            StringAssert.Contains("Best: Stickney Yards", Words("VendorHold_metals"));
            RowButton("VendorHold_metal_ore", "SELL ALL (+3570cr)").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+market/sell 1=all" }, _sent);
            Assert.AreEqual(TacSimHudController.SentLabel, Label(Card("VendorHold_metal_ore").GetComponentsInChildren<Button>(true).Last()));

            // The bid takes less than there is.
            Loads(86, Ore(51, FullHoldFeed.OreBid.Replace("240", "24")), Metals(35));
            Follow();
            _sent.Clear();
            RowButton("VendorHold_metal_ore", "SELL 24 (+1680cr)").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+market/sell 1=all" }, _sent);
        }

        [Test]
        public void OnePressSellsTheWholeHold_AndLeavesOutWhatNoBidTakesAnyMore()
        {
            OpenFullHold();
            JsonNode Lot(string good, int listing) => FullHoldFeed.Lot(good, good, 10, "mined", listing == 0 ? "null" : FullHoldFeed.OreBid.Replace(@"""listing"":1,", $@"""listing"":{listing},").Replace("240", listing == 3 ? "4" : "240"));
            Loads(86, Ore(20), Lot("ice_ore", 2), Lot("carbon_ore", 3));
            _sent.Clear();
            Assert.IsTrue(_coord.Hud.TriggerExchangeSellAllForTests() && _coord.Hud.TriggerExchangeSellAllForTests());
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
            Assert.IsNull(RowButton("VendorHold_metal_ore", "SELL"));
            Loads(86, Ore(51, null));
            StringAssert.Contains("Sells here: 70.00cr/t", Words("VendorHold_metal_ore"));
            Assert.IsNotNull(RowButton("VendorHold_metal_ore", "SELL ALL (+3570cr)"));
        }

        [Test]
        public void TheBestPriceCanBeThatOfThisPort()
        {
            _server.Frames["port.trade"]["next_after"] = JsonNode.Null;
            FullHoldFeed.Load(_server.Frames["port.trade"], 86, Ore(51, null));
            OpenTrade(TradeTerminalTab.Exchange);
            StringAssert.Contains("Best: Ceres Freeport 70cr", Words("VendorHold_metal_ore"));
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
            RowButton("InventoryItem_metal_ore", "SELL 51 (+3570cr)").onClick.Invoke();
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
            CollectionAssert.Contains(Buttons(), "SELL 51 (+3570cr)");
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
            StringAssert.Contains("No more board.", Words("LoadMoreRow"));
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
            Press("LOAD MORE LISTINGS");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(2, _server.Asked.Count, "the player reads on");
        }

        [Test]
        public void OnlyTheBoardItselfIsReadOn()
        {
            FullHoldFeed.Fill(_server);
            OpenTrade(TradeTerminalTab.History);
            Frames(3);
            Assert.IsFalse(_server.Asked.Any(ask => ask.Contains("after")));
        }

        [Test]
        public void BidsForWhatIsInTheHoldStandUnderTheRowOfTheQuest()
        {
            OpenFullHold();
            Frames(2);
            Journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(FullHoldFeed.Quest()));
            _coord.Hud.RefreshTradeTerminal();
            Assert.AreEqual("Listing_63", RowsNow[0], "the quest buys it");
            _coord.Hud.Exchange.Pick(TacSimTradeView.Wanted);
            Assert.AreEqual("Listing_1", RowsNow[0], "it is in the hold");
        }

        // ---- What is in the way -----------------------------------------------------------------------------

        private Button BuyMetals => Card("Listing_63").GetComponentsInChildren<Button>(true)[0];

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
            Assert.AreEqual(("HOLD FULL", false), (Label(BuyMetals), BuyMetals.interactable));

            // The ore is sold. The rest of the quest fits, and the money reaches.
            Loads(86, Metals(35));
            Assert.AreEqual(("BUY 25\n(5000cr)", true), (Label(BuyMetals), BuyMetals.interactable));

            // A part of it fits.
            Loads(50, Metals(35));
            _coord.Hud.SelectCustomTradeQuantity(20);
            Filter("ExchangeLot_25");
            Assert.AreEqual(("Room for 15 t", false), (Label(BuyMetals), BuyMetals.interactable));

            Loads(100, Metals(0));
            HasMoney(100_000);
            Assert.AreEqual(("Short 4,000 cr", false), (Label(BuyMetals), BuyMetals.interactable));
            BuyMetals.onClick.Invoke();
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
            TradeFrame["listings"].Add(hull);
            OpenTrade(TradeTerminalTab.Exchange);
            Button Buy() => Card("Listing_500").GetComponentsInChildren<Button>(true)[0];
            Assert.AreEqual(("BUY 1\n(5000cr)", true), (Label(Buy()), Buy().interactable));
            StringAssert.DoesNotContain("Fits:", Words("Listing_500"));
            Filter("ExchangeLot_Max");
            Assert.AreEqual(("BUY 1\n(5000cr)", true), (Label(Buy()), Buy().interactable));
            Assert.AreEqual(("HOLD FULL", false), (Label(BuyMetals), BuyMetals.interactable));
            HasMoney(400_000);
            Assert.AreEqual(("Short 1,000 cr", false), (Label(Buy()), Buy().interactable));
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
            Assert.AreEqual(("BUY 25\n(5000cr)", true), (Label(BuyMetals), BuyMetals.interactable));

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
            Assert.IsTrue(Trade.TryEvaluateExchangeHoldLiquidation(out var sale));
            // The Co-op takes a quarter of what the price is above its own, 35 cr.
            Assert.AreEqual((51 * 7000L, true, 51 * (6720L - 875L)), (sale.TotalGrossMinor, sale.HasCostBasis, sale.EstRealizedNetPnlMinor));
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
        private string[] RowsNow => _coord.Hud.ListingsScrollRectForTests.content.Cast<Transform>().Where(card => card.gameObject.activeSelf && card.name.StartsWith("Listing_")).Select(card => card.name).ToArray();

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
        private string HiddenLine => Card("ExchangeHiddenBanner").gameObject.activeInHierarchy ? Card("ExchangeHiddenBanner").GetComponentInChildren<Text>().text : string.Empty;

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
            Filter("ExchangeFilter_InHold");
            _coord.Hud.SetExchangeSearchQuery("ore");
            Assert.Less(RowsNow.Length, 10);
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
            Assert.AreEqual((TacSimTradeView.InHold, ""), (_coord.Hud.Exchange.View, HiddenLine));
            CloseTrade();
            OpensPlainly();
            Assert.AreEqual((TacSimTradeView.ForSale, 23, ""), (_coord.Hud.Exchange.View, ShownRows.Length, HiddenLine));

            // And so does what the History tab set.
            _coord.Hud.JumpFromHistoryToExchange("metals");
            Assert.AreEqual("Showing only what matches \"metals\". 9 offers are hidden.", HiddenLine);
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

            Filter("ExchangeFilter_InHold");
            CollectionAssert.AreEquivalent(new[] { "Listing_1", "Listing_63", "Listing_65", "Listing_66" }, RowsNow, "both sides of what is aboard, with fuel and stores");
            _coord.Hud.SetExchangeSearchQuery("ore");
            Assert.AreEqual("Showing only what matches \"ore\". 3 rows are hidden.", HiddenLine);
            CollectionAssert.AreEqual(new[] { "Listing_1" }, RowsNow);
            _coord.Hud.SetExchangeSearchQuery("no such good");
            Assert.AreEqual((0, true), (RowsNow.Length, HiddenLine.EndsWith(" 4 rows are hidden.")));
            Filter("ExchangeFilter_Wanted");
            Assert.AreEqual((0, true), (RowsNow.Length, HiddenLine.EndsWith(" 13 bids are hidden.")), "the search stays with another view");
            Press("SHOW ALL");
            Assert.AreEqual((13, "", string.Empty), (RowsNow.Length, HiddenLine, _coord.Hud.ActiveExchangeSearchQuery));

            // The line stands above the list and covers none of it.
            float top = Card("ListingsViewport").GetComponent<RectTransform>().offsetMax.y;
            _coord.Hud.SetExchangeSearchQuery("ore");
            Assert.AreEqual(top - 36f, Card("ListingsViewport").GetComponent<RectTransform>().offsetMax.y);
            Assert.GreaterOrEqual(Card("ExchangeHiddenBanner").GetComponent<RectTransform>().offsetMin.y, top - 36f);
            // The runs between the ports are no rows of the board.
            Filter("ExchangeFilter_Spreads");
            Assert.IsEmpty(HiddenLine);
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
            Press("SHOW ALL");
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
            StringAssert.Contains("Paid 200cr", Words("VendorHold_metals"));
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
            string row = Words("VendorHold_metals");
            StringAssert.Contains("cost not known yet", row);
            StringAssert.DoesNotContain("Paid", row);
            StringAssert.DoesNotContain("(+", row.Split('\n').Single(line => line.Contains("cost ")));
            Assert.IsNull(Trade.EstimateCargoLotNetProfitMinor(Trade.CargoLots[0]));
            _coord.Hud.InventoryModal.SetOpen(true);
            _coord.Hud.InventoryModal.SelectItemByGoodId("metals");
            StringAssert.Contains("Cost not known yet", Words("InventoryItem_metals"));
            _coord.Hud.InventoryModal.SetOpen(false);
            OpensPlainly();
            // As many as before came aboard: the sum divides evenly, and is as wrong.
            Loads(86, Mixed("metals", 70, 700_000));
            StringAssert.Contains("cost not known yet", Words("VendorHold_metals"));
            MetalsSettle(70);
        }

        [Test]
        public void TheCostOfAFirstPurchaseComesWhenItHasSettled()
        {
            OpenFullHold();
            Loads(86, Metals(60));
            Frames(2);
            StringAssert.Contains("cost unknown", Words("VendorHold_metals"));
            OrderOfMetalsIs("paid");
            Frames(1);
            StringAssert.Contains("cost not known yet", Words("VendorHold_metals"));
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
            StringAssert.Contains("Paid 200cr", Words("VendorHold_metals"));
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
            StringAssert.Contains("cost of a part unknown", Words("VendorHold_metals"));
            StringAssert.Contains("cost of a part unknown", Words("VendorHold_provisions"));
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
            StringAssert.Contains("Paid 30cr", Words("VendorHold_metal_ore"));
            Loads(86, Mixed("metal_ore", 21, 60_000));
            StringAssert.Contains("cost of a part unknown", Words("VendorHold_metal_ore"));
        }
    }
}
