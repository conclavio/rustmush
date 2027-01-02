using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using static TacSim.Tests.PricesFrames;

namespace TacSim.Tests
{
    /// <summary>The sums, the sentences and the acts of the two forms: who pays, what is held, what the second press names, and why a form cannot be sent.</summary>
    [TestFixture]
    internal sealed class TacSimOfferTests
    {
        private static TacSimSaleThing Lot(string good = Alloy, long quantity = 20, string seller = "", string name = null, bool isChartered = false) => new TacSimSaleThing
        {
            Id = MyLot, IsLot = true, Words = $"{quantity} t structural alloy stock, grade 4", Good = good, Quantity = quantity, Seller = seller, SellerName = name, IsChartered = isChartered,
        };
        private static readonly TacSimSaleThing Ship = new TacSimSaleThing { Id = "#564", IsShip = true, Words = "the Salt Moth" }, Yard = new TacSimSaleThing { Id = "#570", Words = "Basin yard" };

        private static TacSimOfferDraft Draft(string what = null, string price = "", string days = "", string to = "", string amount = "") => new TacSimOfferDraft { What = what, Price = price, Days = days, To = to, Amount = amount };
        private static JsonNode Places(long open, params JsonNode[] rows) => Put(List(rows), ("open_listing_count", Num(open)), ("max_listings", Num(32)));
        private static TacSimOfferKnown Known(long? credits = 2_500_000, long open = 0, ulong? locker = 161, bool isRunOut = false, params JsonNode[] mine) => new TacSimOfferKnown { CreditsMinor = credits, Listings = Places(open, mine), Venue = "ceres", Locker = locker, IsRunOut = isRunOut };

        private static TacSimAct Ask(TacSimSaleThing thing, TacSimOfferDraft draft, TacSimOfferKnown known = null) => TacSimOfferForms.AskAct(thing, draft, known ?? Known());
        private static TacSimAct Bid(TacSimOfferDraft draft, TacSimOfferKnown known = null, string name = "water ice") => TacSimOfferForms.BidAct(draft, name, known ?? Known());

        // ---- An ask -----------------------------------------------------------------------------------------------------

        [Test]
        public void AnAsk_NamesAllOfIt_AndCarriesItsFee()
        {
            var act = Ask(Lot(), Draft(price: "300"));
            Assert.AreEqual(("offer:ask", "Post the ask", "60 cr", $"+market/post {MyLot} price=30000"), (act.Id, act.Label, act.Price, act.Command), "without days the server lists it for its own 14");
            Assert.AreEqual("lists 20 t structural alloy stock, grade 4, at 300 cr a tonne for 14 real days, for a listing fee of 60 cr", act.Names);
            act = Ask(Lot(), Draft(price: "450.50", days: "1", to: " Purser "));
            Assert.AreEqual($"+market/post {MyLot} price=45050 days=1 to=Purser", act.Command);
            Assert.AreEqual("lists 20 t structural alloy stock, grade 4, at 450.50 cr a tonne for 1 real day, for Purser alone, for a listing fee of 90.10 cr", act.Names);
            // The fee has a floor.
            Assert.AreEqual("10 cr", Ask(Lot(quantity: 2), Draft(price: "1")).Price);
        }

        [Test]
        public void AShip_GoesWithItsFuelAndStores_AndAFacilityDoesNot()
        {
            var act = Ask(Ship, Draft(price: "450000"));
            Assert.AreEqual(("+market/post #564 price=45000000", "lists the Salt Moth, with the fuel and the stores in it, at 450,000 cr for 14 real days, for a listing fee of 4,500 cr"), (act.Command, act.Names));
            Assert.AreEqual("for the whole ship", Ship.Per);
            CollectionAssert.Contains(TacSimOfferForms.AskSums(Ship, Draft()).Says, TacSimOfferForms.HoldEmpty);
            act = Ask(Yard, Draft(price: "450000"));
            Assert.AreEqual("lists Basin yard, at 450,000 cr for 14 real days, for a listing fee of 4,500 cr", act.Names);
            Assert.AreEqual("for the whole facility", Yard.Per);
            CollectionAssert.DoesNotContain(TacSimOfferForms.AskSums(Yard, Draft()).Says, TacSimOfferForms.HoldEmpty);
        }

        [Test]
        public void WhatIsLeftToTheSeller_IsSaid_WithWhatGoesOffBefore()
        {
            var (sums, says) = TacSimOfferForms.AskSums(Lot(), Draft(price: "300"));
            CollectionAssert.AreEqual(new[] { ("It asks", "6,000 cr"), ("Listing fee", "60 cr") }, sums);
            CollectionAssert.AreEqual(new[] { "When a player buys it you get 5,760 cr: 180 cr go to the port and 60 cr are a levy." }, says);
            string Says(TacSimSaleThing thing) => TacSimOfferForms.AskSums(thing, Draft(price: "300")).Says.Last();
            StringAssert.EndsWith("levy. That is before the Co-op's share.", Says(Lot(isChartered: true)));
            StringAssert.EndsWith("levy. That is before an import duty, where the port takes one.", Says(Lot("metal_ore")));
            StringAssert.EndsWith("levy. That is before the Co-op's share and before an import duty, where the port takes one.", Says(Lot("metal_ore", isChartered: true)));
            CollectionAssert.IsEmpty(TacSimOfferForms.AskSums(null, Draft(price: "300")).Sums);
            CollectionAssert.IsEmpty(TacSimOfferForms.AskSums(Lot(), Draft()).Sums, "without a price there is no sum");
        }

        [Test]
        public void AnOrganization_PaysAndGetsTheMoney_AndThePlayersPlacesDoNotCount()
        {
            var lot = Lot(seller: "#30", name: "Larkline");
            var (_, says) = TacSimOfferForms.AskSums(lot, Draft(price: "300"));
            CollectionAssert.AreEqual(new[] { "Larkline pays the fee and gets the money.", "When a player buys it Larkline gets 5,760 cr: 180 cr go to the port and 60 cr are a levy." }, says);
            var act = Ask(lot, Draft(price: "300"), Known(credits: 0, open: 32));
            Assert.AreEqual($"+market/post {MyLot} price=30000 as=#30", act.Command, "the 32 places and the money of the player are not those of Larkline");
            StringAssert.EndsWith("for a listing fee of 60 cr that Larkline pays", act.Names);
            act = Ask(Lot(), Draft(price: "300"), Known(open: 32));
            Assert.AreEqual(((string)null, "32 of 32 places are used. Withdraw a listing first."), (act.Command, act.Reason));
            Assert.AreEqual($"+market/post {MyLot} price=30000 as=#0", Ask(Lot(seller: "#0", name: "Larkline"), Draft(price: "300")).Command, "the number of an organization can be 0");
        }

        [TestCase("", "", "", "Pick what to sell, and a price.")]
        [TestCase("0", "", "", "Type a price in credits, such as 300 or 0.50.")]
        [TestCase("1.234", "", "", "Type a price in credits, such as 300 or 0.50.")]
        [TestCase("much", "", "", "Type a price in credits, such as 300 or 0.50.")]
        [TestCase("300", "0", "", "Days are a whole number from 1 to 90.")]
        [TestCase("300", "91", "", "Days are a whole number from 1 to 90.")]
        [TestCase("300", "a week", "", "Days are a whole number from 1 to 90.")]
        [TestCase("300", "90", "Ann Bob", "A name with a space in it cannot be sent. Type the number of that player, such as #12.")]
        public void WhatCannotBeSent_SaysWhy(string price, string days, string to, string why)
        {
            var act = Ask(Lot(), Draft(price: price, days: days, to: to));
            Assert.AreEqual(((string)null, why), (act.Command, act.Reason));
            act = Bid(Draft(Ice, price, days, to, "10"));
            Assert.AreEqual(((string)null, price.Length == 0 ? TacSimOfferForms.PickBid : why), (act.Command, act.Reason));
        }

        [Test]
        public void TooLittleMoney_AndARunThatGoesOut_TakeTheActAway()
        {
            Assert.AreEqual("Short 10 cr.", Ask(Lot(), Draft(price: "300"), Known(credits: 5_000)).Reason);
            Assert.IsNotNull(Ask(Lot(), Draft(price: "300"), Known(credits: null)).Command, "nobody has said how much there is");
            Assert.AreEqual(((string)null, TacSimListingRows.RunOut), (Ask(Lot(), Draft(price: "300"), Known(isRunOut: true)).Command, Ask(Lot(), Draft(price: "300"), Known(isRunOut: true)).Reason));
            Assert.IsNull(Bid(Draft(Ice, "200", amount: "10"), Known(isRunOut: true)).Command);
            Assert.IsNull(Ask(Lot(quantity: long.MaxValue), Draft(price: "300")).Command, "more than anybody can count");
        }

        // ---- A bid ------------------------------------------------------------------------------------------------------

        [Test]
        public void ABid_HoldsTheSum_AndPaysAFee()
        {
            var act = Bid(Draft(Ice, "200", amount: "10"));
            Assert.AreEqual(("offer:bid", "Post the bid", "2,020 cr", "+market/bid tacsim:volatiles qty=10 price=20000 into=161"), (act.Id, act.Label, act.Price, act.Command));
            Assert.AreEqual("holds 2,000 cr for 10 t water ice at 200 cr a tonne for 14 real days, and pays a listing fee of 20 cr", act.Names);
            CollectionAssert.AreEqual(new[] { ("It holds at once", "2,000 cr"), ("Fee", "20 cr"), ("The goods come", "into the locker here") }, TacSimOfferForms.BidSums(Draft(Ice, "200", amount: "10"), Known()));
            Assert.AreEqual("+market/bid tacsim:volatiles qty=1200 price=50 into=161 days=30 to=#12", Bid(Draft(Ice, "0.50", "30", "#12", "1,200")).Command);
            Assert.AreEqual("Short 20 cr.", Bid(Draft(Ice, "200", amount: "10"), Known(credits: 200_000)).Reason, "the fee counts too");
            Assert.AreEqual("An amount is a whole number.", Bid(Draft(Ice, "200", amount: "2.5")).Reason);
        }

        /// <summary>The catalog lists the parts of a hull as lots as well, and their codes have dots.</summary>
        [Test]
        public void APart_CanBeBidFor_ByItsCode()
        {
            var act = Bid(Draft("tacsim.part.sensor.ecm_mk1", "14000", amount: "2"), Known(credits: null), "ECM set");
            Assert.AreEqual("+market/bid tacsim:tacsim.part.sensor.ecm_mk1 qty=2 price=1400000 into=161", act.Command);
            StringAssert.StartsWith("holds 28,000 cr for 2 × ECM set at 14,000 cr each for 14 real days", act.Names);
            CollectionAssert.IsSubsetOf(new[] { "tacsim.part.sensor.ecm_mk1", Ice, "wire_gold_ore", "a_new_one" }, TacSimGoodsHere.ToBidFor(List(RecordedPortServer.Object(("good", Text("a_new_one"))))));
        }

        /// <summary>The book of a port has a row for a ship that is for sale. Nobody can bid for one, and it has no past prices, so neither box has it.</summary>
        [Test]
        public void AShipOnTheBoard_IsNoGood()
        {
            JsonNode One(string good) => RecordedPortServer.Object(("good", Text(good)), ("good_label", Text(good)));
            var depth = List(One("hull.tacsim.unit.dray"), One(Ice), One("facility.yard"));
            CollectionAssert.DoesNotContain(TacSimGoodsHere.ToBidFor(depth), "hull.tacsim.unit.dray");
            CollectionAssert.DoesNotContain(TacSimGoodsHere.ToBidFor(depth), "facility.yard");
            CollectionAssert.AreEqual(new[] { Ice }, TacSimGoodsHere.Of(null, depth, "hull.tacsim.unit.dray"));
            Assert.AreEqual("1 good here", TacSimGoodsHere.Many(depth));
            (depth["total"], depth["truncated"]) = (Num(70), Yes(true));
            Assert.AreEqual("more than 1 good here", TacSimGoodsHere.Many(depth));
        }

        /// <summary>What did not come is unknown, and never none.</summary>
        [Test]
        public void AListThatIsNotWhole_SaysWhatCanBeMissing()
        {
            PortSectionView Whole(JsonNode data) => new PortSectionView(PortSectionState.Data, data, JsonNode.NewObject());
            CollectionAssert.IsEmpty(TacSimOfferForms.LeftOut(Whole(List()), Whole(List())));
            var unread = Put(List(), ("record_unreadable", Yes(true)));
            CollectionAssert.AreEqual(new[] { "Lots: A record cannot be read, so there can be more.", "Ships and facilities: 3 more not shown." }, TacSimOfferForms.LeftOut(Whole(unread), Whole(Put(List(), ("total", Num(3)), ("truncated", Yes(true))))));
            CollectionAssert.AreEqual(new[] { $"Lots: {TacSimFeedWords.UnknownList}", $"Ships and facilities: {PortSectionView.Loading.Notice}" }, TacSimOfferForms.LeftOut(Whole(JsonNode.NewObject()), PortSectionView.Loading));
        }

        [Test]
        public void WithoutALocker_TheBidSaysWhatComesFirst_AndAnUnreadOneIsNoMissingOne()
        {
            Assert.AreEqual(TacSimOfferForms.NoLocker, Bid(Draft(Ice, "200", amount: "10"), Known(locker: 0)).Reason);
            Assert.AreEqual(TacSimTradeAndShipState.LockerUnreadText, Bid(Draft(Ice, "200", amount: "10"), new TacSimOfferKnown { Listings = Places(0), Venue = "ceres", Locker = null }).Reason);
            Assert.AreEqual(2, TacSimOfferForms.BidSums(Draft(Ice, "200", amount: "10"), Known(locker: 0)).Count, "where the goods come is not known then");
        }

        [Test]
        public void ASecondBidForTheSameGoodHere_IsOff()
        {
            JsonNode Row(params (string, JsonNode)[] more) => Mine(null, 92, "bid", Ice, "water ice", 10, 20_000, more);
            string Why(JsonNode row) => Bid(Draft(Ice, "200", amount: "10"), Known(mine: row)).Reason;
            Assert.AreEqual(TacSimOfferForms.Twice, Why(Row()));
            Assert.IsNull(Why(Row(("venue", Text("stickney")))), "another port");
            Assert.IsNull(Why(Row(("good", Text("metals")))));
            Assert.IsNull(Why(Row(("side", Text("ask")))));
            Assert.IsNull(Why(Row(("is_open", Yes(false)))), "one that has run out is no longer live");
            Assert.IsNull(Why(Row(OfLarkline)), "that of an organization");
        }

        // ---- The price buttons ------------------------------------------------------------------------------------------

        [Test]
        public void ThePriceButtons_WriteAPriceOfTheBook_AndSendNothing()
        {
            string written = null;
            List<TacSimAct> Acts(long? ask, long? bid, bool isKnown = true) => TacSimOfferForms.PriceActs(ask, bid, isKnown, price => written = price);
            string Press(TacSimAct act)
            {
                written = null;
                act.Local();
                return written;
            }
            var acts = Acts(45_050, 44_900);
            CollectionAssert.AreEqual(new[] { "1 under the ask", "as the ask", "as the bid" }, acts.Select(act => act.Label));
            CollectionAssert.AreEqual(new[] { "449.50", "450.50", "449" }, acts.Select(Press), "exactly one credit, and no percent");
            Assert.IsTrue(acts.TrueForAll(act => act.Command == null && act.Names == null));
            Assert.IsNull(TacSimOfferForms.WhyOff(acts));

            acts = Acts(null, 44_900);
            CollectionAssert.AreEqual(new[] { false, false, true }, acts.Select(act => act.IsOn));
            Assert.AreEqual("1 under the ask, as the ask: nobody sells it here.", TacSimOfferForms.WhyOff(acts));
            Assert.AreEqual("As the bid: nobody buys it here.", TacSimOfferForms.WhyOff(Acts(45_000, null)));
            acts = Acts(100, null);
            CollectionAssert.AreEqual(new[] { false, true, false }, acts.Select(act => act.IsOn), "1 under 1 cr is nothing");
            Assert.AreEqual("0.01", Press(Acts(101, null)[0]));
            Assert.AreEqual("1 under the ask, as the ask, as the bid: the book has not come yet.", TacSimOfferForms.WhyOff(Acts(null, null, isKnown: false)));
        }

        // ---- What can be sold -------------------------------------------------------------------------------------------

        [Test]
        public void WhatIsForSale_StandsByItsStore_AndShipsAndFacilitiesAfterThat()
        {
            var lots = List(
                LotRow("lot#00000000000000a1", "metals", "metal concentrate", 4, 4, 167, "FPC-D-0401 hold"), LotRow("lot#00000000000000a2", Alloy, AlloyLabel, 20, 0, 167, "FPC-D-0401 hold"),
                LotRow("lot#00000000000000a3", "metals", "metal concentrate", 9, 0, 190, "Larkline stores", OfLarkline), LotRow("lot#00000000000000a4", "metals", "metal concentrate", 9, 0, 190, "Larkline stores", ("is_listed", Yes(true))),
                LotRow("lot#00000000000000a5", "metals", "metal concentrate", 9, 0, 190, "x", ("is_personal", JsonNode.Null)));
            var assets = List(Asset("#570", "facility", "Basin yard"), Asset("#564", "ship", "Grey Tern"), Asset("#1", "other", "sextant"), Put(Asset("#2", "ship", "Lent one"), ("is_personal", Yes(false)), ("encumbrances", JsonNode.Null)), Put(Asset("#3", "ship", "Frozen one"), ("is_frozen", Yes(true))));
            var vaults = List(JsonNode.Parse(@"{""vault_id"":167,""kind"":""hold"",""hull_id"":""#412"",""hull_name"":""Salt Moth"",""vault_name"":""FPC-D-0401 hold""}"));
            using var server = new RecordedPortServer();
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(Trade(server));
            var things = TacSimOfferForms.Things(lots, assets, vaults, null, trade);
            CollectionAssert.AreEqual(new[]
            {
                "Larkline stores: 9 t metal concentrate of Larkline", "The hold of the Salt Moth: 20 t structural alloy stock", "The hold of the Salt Moth: 4 t metal concentrate, grade 4",
                "Ships and facilities: The Grey Tern", "Ships and facilities: Basin yard",
            }, TacSimOfferForms.Groups(things).SelectMany(group => group.Rows.Select(row => $"{group.Head}: {row.Words}{(row.Aside == null ? string.Empty : $" {row.Aside}")}")).OrderBy(words => words.StartsWith("Ships")).ThenBy(words => words.EndsWith("yard")).ToArray());
            CollectionAssert.AreEqual(new[] { false, true, true, false, false }, things.Select(thing => thing.IsChartered), "the hold of the ship is on charter");
            Assert.AreEqual(("#30", "Larkline", false), (things[0].Seller, things[0].SellerName, things[0].IsOwn));
        }
    }
}
