using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using static TacSim.Tests.PricesFrames;

namespace TacSim.Tests
{
    /// <summary>The own listings, bids, orders and sales as rows: what each says in each of its states, what its button sends, and why it is off.</summary>
    [TestFixture]
    internal sealed class TacSimYoursTests
    {
        private static readonly JsonNode Frame = RecordedPortServer.Object(("now_utc", Num(292_883)));

        private static TacSimListingAsks Asks(string venue = "ceres", string aboard = "", long? credits = 2_500_000, double passed = 0d, bool isRunOut = false, string ship = "Salt Moth", string shipAt = "ceres", JsonNode hulls = null, bool? locker = true) => new TacSimListingAsks
        {
            Clock = _ => (Frame, passed), Venue = venue, AboardAt = aboard, CreditsMinor = credits, IsRunOut = isRunOut, Ship = (ship, shipAt), Hulls = hulls ?? List(), HasLockerHere = locker,
        };

        private static string Read(TacSimKitTableRow row)
        {
            if (row.Says != null) return row.Says;
            var words = row.Group != null ? new List<string> { $"[{row.Group}] {row.Aside}".Trim() } : row.Cells.Where(cell => cell != null).Select(cell => string.Join(" / ", new[] { cell.Words, cell.Second }.Where(says => says != null))).ToList();
            foreach (var act in row.Acts ?? Array.Empty<TacSimAct>()) words.Add($"<{act.Label}{(act.Price == null ? string.Empty : $" {act.Price}")}{(act.IsOn ? string.Empty : " off")}{(act.Reason == null ? string.Empty : $": {act.Reason}")}>");
            return string.Join(" | ", words);
        }

        private static JsonNode Listing(params (string, JsonNode)[] more) => Mine(null, 88, "ask", Alloy, AlloyLabel, 20, 30_000, new[] { ("grade", Num(4)) }.Concat(more).ToArray());
        private static JsonNode Bid(params (string, JsonNode)[] more) => Mine(null, 92, "bid", Ice, "water ice", 10, 20_000, more);

        [Test]
        public void AListingAndABid_SayWhatTheyAre()
        {
            Assert.AreEqual("Sells 20 t structural alloy stock, grade 4 / at 300 cr a tonne · at Ceres Freeport | open | 13 d 23 h left / in real days | <Withdraw>", Read(TacSimListingRows.Listing(Listing(), Asks())));
            Assert.AreEqual("Buys 10 t water ice / at 200 cr a tonne · at Ceres Freeport | open | 13 d 23 h left / in real days | <Withdraw>", Read(TacSimListingRows.Listing(Bid(), Asks())));
            Assert.AreEqual("Sells the Salt Moth / at 450,000 cr · at Ceres Freeport | open | 13 d 23 h left / in real days | <Withdraw>", Read(TacSimListingRows.Listing(Mine(null, 9, "ask", "hull.dray", "Dray", 1, 45_000_000, ("object_name", Text("Salt Moth"))), Asks())));
            Assert.AreEqual("Sells 2 × lost survey rover / at 9.50 cr each · at Ceres Freeport | open | 13 d 23 h left / in real days | <Withdraw>", Read(TacSimListingRows.Listing(Mine(null, 9, "ask", "survey_rover", "lost survey rover", 2, 950), Asks())));
            StringAssert.Contains("at Ceres Freeport · for Purser alone · of Larkline |", Read(TacSimListingRows.Listing(Listing(OfLarkline.Append(("private_to", JsonNode.Parse(@"{""name"":""Purser""}"))).ToArray()), Asks())));
            StringAssert.Contains("· of an organization that is hidden from you |", Read(TacSimListingRows.Listing(Listing(("is_personal", Yes(false)), ("organization_name", JsonNode.Null)), Asks())));
        }

        /// <summary>A listing counts real time and no game days, and never says more than there is.</summary>
        [Test]
        public void TheTime_CountsDown_AndNoHourIsHidden()
        {
            string Time(double passed, params (string, JsonNode)[] more) => Read(TacSimListingRows.Listing(Listing(more), Asks(passed: passed))).Split(new[] { " | " }, StringSplitOptions.None)[2];
            Assert.AreEqual("13 d 22 h left / in real days", Time(3_600d));
            Assert.AreEqual("23 h 59 min left", Time(1_209_312d - 86_340d));
            Assert.AreEqual("its time is over", Time(20 * 86_400d));
            Assert.AreEqual("unknown", Time(0d, ("expires_utc", JsonNode.Null)));
        }

        [Test]
        public void OneThatIsOver_IsWithdrawnWhileItsLotIsHeld_AndElseIsSold()
        {
            string Row(JsonNode row) => string.Join(" | ", Read(TacSimListingRows.Listing(row, Asks())).Split(new[] { " | " }, StringSplitOptions.None).Skip(1));
            Assert.AreEqual("run out, the lot is still held | <Withdraw>", Row(Listing(NotOpen(true))));
            Assert.AreEqual("sold, on its way | <Withdraw off: A buyer has paid for that one. It goes out by itself.>", Row(Listing(NotOpen(false))));
            Assert.AreEqual("run out, the money is still held | <Withdraw>", Row(Bid(NotOpen(true))));
            Assert.AreEqual("filled, on its way | <Withdraw off: A buyer has paid for that one. It goes out by itself.>", Row(Bid(NotOpen(false))));
            var odd = Listing();
            odd.AsObject().Remove("is_open");
            odd.AsObject().Remove("can_withdraw");
            StringAssert.StartsWith("unknown | <Withdraw off: The server did not say", Row(odd));
            // Whether it is sold stands in that one field. Without it nobody knows, and a player who lost the right to the store is told something else.
            odd = Listing(NotOpen(true));
            odd.AsObject().Remove("can_withdraw");
            StringAssert.StartsWith("over, whether it is sold is unknown | <Withdraw off: The server did not say", Row(odd));
            Assert.AreEqual("over, whether it is sold is unknown | <Withdraw off: No such listing.>", Row(Put(Listing(NotOpen(false)), ("withdraw_blocked_text", Text("No such listing.")))));
            StringAssert.Contains($"NO_SUCH_LISTING: &str = \"{TacSimListingRows.NoSuchListing}\"", ShippedLane.Rust("mush-market/src/api.rs"));
        }

        [Test]
        public void Withdraw_EndsIt_AndNamesWhatIsLost()
        {
            var act = TacSimListingRows.Listing(Listing(), Asks()).Acts[0];
            Assert.AreEqual(("yours:88:withdraw", "+market/withdraw 88", "it ends the listing and forfeits its fee", TacSimKitKind.Destructive, "Confirm withdraw"), (act.Id, act.Command, act.Names, act.Kind, act.Asks));
            act = TacSimListingRows.Listing(Bid(), Asks()).Acts[0];
            Assert.AreEqual(("+market/withdraw 92", "ends the bid. What it still holds of 2,000 cr comes back, the fee does not"), (act.Command, act.Names));
            Assert.IsNull(TacSimListingRows.Listing(Listing(("id", JsonNode.Null)), Asks()).Acts[0].Command, "without its number nobody can name it");
        }

        // ---- Orders -----------------------------------------------------------------------------------------------------

        private static string Order(JsonNode row, TacSimListingAsks asks) => Read(TacSimListingRows.Order(row, asks));

        [Test]
        public void AnOrder_IsPaidWhereItWasMade()
        {
            var order = PricesFrames.Order(null, 6, 1, 45_000);
            Assert.AreEqual("1 t structural alloy stock for 450 cr / offered at Ceres Freeport · the goods go into the Salt Moth | open | 54 min left | <Pay 450 cr>", Order(order, Asks()));
            StringAssert.EndsWith("<Pay 450 cr off: Pay it at Ceres Freeport.>", Order(order, Asks(venue: "stickney")));
            StringAssert.EndsWith("<Pay 450 cr off: Pay it at Ceres Freeport.>", Order(order, Asks(venue: "", aboard: "stickney")));
            StringAssert.EndsWith("<Pay 450 cr off: Step ashore to pay it.>", Order(order, Asks(venue: "", aboard: "ceres_port")));
            StringAssert.EndsWith("<Pay 450 cr off: Short 120 cr.>", Order(order, Asks(credits: 33_000)));
            StringAssert.EndsWith("<Pay 450 cr>", Order(order, Asks(credits: null)), "how much there is nobody has said, and the server answers");
            StringAssert.EndsWith("| its time is over | <Pay 450 cr off: Its price is no longer held.>", Order(order, Asks(passed: 3_600d)));
            var untold = PricesFrames.Order(null, 6, 1, 45_000);
            (untold["total_minor"], untold["total_text"]) = (JsonNode.Null, JsonNode.Null);
            StringAssert.EndsWith("<Pay unknown off: The server did not say all of its terms.>", Order(untold, Asks()));
            var act = TacSimListingRows.Order(order, Asks()).Acts[0];
            Assert.AreEqual(("order:6:pay", "+market/accept #6", "pays 450 cr for 1 t structural alloy stock. The goods go into the Salt Moth", "450 cr"), (act.Id, act.Command, act.Names, act.Price));
        }

        /// <summary>Into a ship of the player that is docked at that port, also one that somebody else commands now, and else into the locker.</summary>
        [Test]
        public void WhereTheGoodsGo_IsTheShipAtThatPort_OrTheLocker()
        {
            var order = PricesFrames.Order(null, 6, 1, 45_000);
            Assert.AreEqual("into the Salt Moth", TacSimListingRows.WhereTo(order, Asks()));
            Assert.AreEqual("into your locker", TacSimListingRows.WhereTo(order, Asks(shipAt: "stickney")));
            Assert.AreEqual("into your locker", TacSimListingRows.WhereTo(order, Asks(ship: null, shipAt: null)));
            JsonNode Hull(string state, string port) => List(RecordedPortServer.Object(("hull_name", Text("Grey Tern")), ("berth_state", Text(state)), ("port", Text(port))));
            Assert.AreEqual("into the Grey Tern", TacSimListingRows.WhereTo(order, Asks(shipAt: "stickney", hulls: Hull("docked", "ceres_port"))));
            Assert.AreEqual("into your locker", TacSimListingRows.WhereTo(order, Asks(shipAt: "stickney", hulls: Hull("passage", "ceres_port"))));
            Assert.AreEqual("into your locker", TacSimListingRows.WhereTo(order, Asks(shipAt: "stickney", hulls: Hull("docked", "titan_port"))));
            // At another port no feed tells of a locker, and here nobody may have read it.
            Assert.AreEqual("into your locker there, if you have one", TacSimListingRows.WhereTo(order, Asks(venue: "stickney", shipAt: "stickney")));
            Assert.AreEqual("into your locker there, if you have one", TacSimListingRows.WhereTo(order, Asks(shipAt: "stickney", locker: null)));
            // While the ships are not all known one of them can lie there, and it would come first.
            Assert.IsNull(TacSimListingRows.WhereTo(order, Asks(shipAt: "stickney", hulls: Put(List(), ("record_unreadable", Yes(true))))));
        }

        /// <summary>The server refuses what has no place to go to. Without a ship there and without a locker the button is off, and nobody is told of a locker.</summary>
        [Test]
        public void WithoutAShipAndALockerHere_NothingIsPaid()
        {
            var order = PricesFrames.Order(null, 6, 1, 45_000);
            Assert.AreEqual("1 t structural alloy stock for 450 cr / offered at Ceres Freeport | open | 54 min left | <Pay 450 cr off: No ship of yours is docked here and you have no locker.>", Order(order, Asks(shipAt: "stickney", locker: false)));
            StringAssert.EndsWith("<Pay 450 cr>", Order(order, Asks(locker: false)), "the ship is here");
            StringAssert.EndsWith("<Pay 450 cr>", Order(order, Asks(shipAt: "stickney", locker: null)), "nobody has read it");
            StringAssert.EndsWith("<Pay 450 cr off: Pay it at Ceres Freeport.>", Order(order, Asks(venue: "stickney", shipAt: "stickney", locker: false)), "the locker of another port is not told");
            var unread = Asks(shipAt: "stickney", locker: false, hulls: Put(List(), ("truncated", Yes(true))));
            StringAssert.EndsWith("<Pay 450 cr>", Order(order, unread), "another ship can lie here");
            Assert.AreEqual("pays 450 cr for 1 t structural alloy stock", TacSimListingRows.Order(order, unread).Acts[0].Names);
            Assert.IsNull(TacSimListingRows.PayAll(List(order, PricesFrames.Order(null, 8, 1, 45_000)), Asks(shipAt: "stickney", locker: false)));
        }

        /// <summary>A ship or a facility comes with its title. It goes into no hold and no locker, and the server sends its code for a name.</summary>
        [Test]
        public void AShipOrAFacility_ComesByItsTitle()
        {
            JsonNode Of(string code, string state) => Put(PricesFrames.Order(null, 6, 1, 45_000_000, state: state), ("good", Text(code)), ("good_label", Text(code)));
            const string dray = "hull.tacsim.unit.dray";
            var away = Asks(credits: null, shipAt: "stickney", locker: false);
            Assert.AreEqual("A Dray-class bulk hauler for 450,000 cr / offered at Ceres Freeport · its title comes to you with the sale | open | 54 min left | <Pay 450,000 cr>", Order(Of(dray, "open"), away));
            Assert.AreEqual("pays 450,000 cr for a Dray-class bulk hauler. It is yours once the sale has settled", TacSimListingRows.Order(Of(dray, "open"), away).Acts[0].Names);
            Assert.AreEqual("A Dray-class bulk hauler for 450,000 cr / bought at Ceres Freeport | paid, the sale has not settled yet", Order(Of(dray, "paid"), Asks()));
            Assert.AreEqual("A Dray-class bulk hauler for 450,000 cr / bought at Ceres Freeport | settled", Order(Of(dray, "settled"), Asks()));
            StringAssert.StartsWith("A yard for 450,000 cr", Order(Of("facility.yard", "open"), away));
            StringAssert.StartsWith("An Escort line tank for 450,000 cr", Order(Of("hull.tacsim.unit.tv_escort", "open"), away));
            StringAssert.StartsWith("A ship for 450,000 cr", Order(Of("hull.a_new_one", "open"), away));
            StringAssert.StartsWith("A facility for 450,000 cr", Order(Of("facility.mine", "open"), away));
        }

        [Test]
        public void APaidAndASettledOrder_HaveNoButton()
        {
            Assert.AreEqual("1 t structural alloy stock for 450 cr / bought at Ceres Freeport | paid, the goods are on their way", Order(PricesFrames.Order(null, 5, 1, 45_000, state: "paid"), Asks()));
            Assert.AreEqual("1 t structural alloy stock for 450 cr / bought at Ceres Freeport | settled", Order(PricesFrames.Order(null, 4, 1, 45_000, state: "settled"), Asks()));
            StringAssert.EndsWith("| in review", Order(PricesFrames.Order(null, 4, 1, 45_000, state: "in_review"), Asks()), "a word that the client does not know");
            StringAssert.DoesNotContain("bought", Order(PricesFrames.Order(null, 4, 1, 45_000, state: "in_review"), Asks()));
        }

        /// <summary>It counts only what can be paid here and now, and is off when that is more than there is.</summary>
        [Test]
        public void PayAll_TakesTheOrdersOfThisPort_FromTwoUp()
        {
            TacSimAct All(TacSimListingAsks asks, params JsonNode[] orders) => TacSimListingRows.PayAll(List(orders), asks);
            JsonNode Of(int id, bool isCeres = true, string state = "open") => PricesFrames.Order(null, id, 1, 45_000, isCeres, state);
            Assert.IsNull(All(Asks(), Of(6)));
            Assert.IsNull(All(Asks(), Of(6), Of(7, isCeres: false), Of(8, state: "paid")), "one here, one elsewhere, one paid");
            var act = All(Asks(), Of(6), Of(7, isCeres: false), Of(8));
            Assert.AreEqual(("orders:pay", "Pay all 2", "900 cr", "+market/accept #6\n+market/accept #8", "pays 2 orders, 900 cr in all"), (act.Id, act.Label, act.Price, act.Command, act.Names));
            act = All(Asks(credits: 89_900), Of(6), Of(8));
            Assert.AreEqual(((string)null, "Short 1 cr."), (act.Command, act.Reason), "each alone could be paid");
            var untold = Of(9);
            untold["total_minor"] = JsonNode.Null;
            Assert.AreEqual(((string)null, TacSimListingRows.NotAllSaid), (All(Asks(), Of(6), untold).Command, All(Asks(), Of(6), untold).Reason));
            Assert.IsNull(All(Asks(passed: 3_600d), Of(6), Of(8)), "their prices are no longer held");
            Assert.IsNull(All(Asks(venue: "", aboard: "ceres"), Of(6), Of(8)));
        }

        // ---- Sales, and all of it ---------------------------------------------------------------------------------------

        private static JsonNode SaleRow => AtPort(RecordedPortServer.Sample("port_finance.json")["my_sales"]["rows"].AsArray()[0], true);

        [Test]
        public void ASale_AsksAgain_WithTheLineOfTheServer()
        {
            Assert.AreEqual("1 t metal concentrate for 280 cr / sold at Ceres Freeport | waits for its goods | <Ask again>", Read(TacSimListingRows.Sale(SaleRow, Asks())));
            var act = TacSimListingRows.Sale(SaleRow, Asks()).Acts[0];
            Assert.AreEqual(("sale:7:again", "+market/accept 7", "asks for the goods again. It pays nothing"), (act.Id, act.Command, act.Names));
            StringAssert.EndsWith("<Ask again off: Wait a moment.>", Read(TacSimListingRows.Sale(Put(SaleRow, ("can_ask_again", Yes(false)), ("ask_again_blocked_text", Text("Wait a moment."))), Asks())));
        }

        private static List<string> All(JsonNode listings, JsonNode orders, JsonNode sales, TacSimListingAsks asks = null) => TacSimListingRows.All(listings, orders, sales, asks ?? Asks()).ConvertAll(Read);

        [Test]
        public void TheGroups_SaySoWhenTheyAreEmpty_AndSettledOrdersStandLast()
        {
            var none = Put(List(), ("open_listing_count", Num(0)), ("max_listings", Num(32)));
            CollectionAssert.AreEqual(new[] { "[Listings and bids] 0 of 32 places used", "You have nothing listed.", "[Orders]", "You have bought nothing that is still on its way." }, All(none, List(), List()));
            var rows = All(none, List(PricesFrames.Order(null, 4, 1, 45_000, state: "settled"), PricesFrames.Order(null, 6, 1, 45_000), PricesFrames.Order(null, 5, 1, 45_000, state: "paid")), List(SaleRow));
            StringAssert.Contains("| open |", rows[3]);
            StringAssert.Contains("| paid, the goods", rows[4]);
            StringAssert.EndsWith("| settled", rows[5]);
            StringAssert.StartsWith("[Sales]", rows[6]);
            CollectionAssert.AreEqual(new[] { "[Listings and bids]", "What is in this list is unknown.", "[Orders]", "You have bought nothing that is still on its way.", "[Sales] what a buyer has paid for and you still have", "What is in this list is unknown." }, All(JsonNode.NewObject(), List(), JsonNode.Null), "what did not come is not empty");
            var cut = List(Listing());
            (cut["total"], cut["truncated"]) = (Num(4), Yes(true));
            CollectionAssert.Contains(All(cut, List(), List()), "3 more not shown.");
        }

        [Test]
        public void WhileARunGoesOut_EveryActIsOff_AndItIsSaidOnce()
        {
            var rows = TacSimListingRows.All(List(Listing()), List(PricesFrames.Order(null, 6, 1, 45_000), PricesFrames.Order(null, 8, 1, 45_000)), List(SaleRow), Asks(isRunOut: true));
            Assert.AreEqual(TacSimListingRows.RunOut, rows[0].Says);
            var acts = rows.Where(row => row.Acts != null).SelectMany(row => row.Acts).ToList();
            Assert.AreEqual(5, acts.Count);
            Assert.IsTrue(acts.TrueForAll(act => !act.IsOn && act.Reason == null));
        }

        [Test]
        public void TheCount_IsOfWhatIsOpen_AndNoneBeforeTheAnswer()
        {
            var orders = List(PricesFrames.Order(null, 6, 1, 45_000), PricesFrames.Order(null, 5, 1, 45_000, state: "paid"), PricesFrames.Order(null, 4, 1, 45_000, state: "settled"));
            Assert.AreEqual(5, TacSimListingRows.CountOf(List(Listing(), Bid(), Listing(NotOpen(true))), orders, List(SaleRow)));
            Assert.AreEqual(0, TacSimListingRows.CountOf(List(), List(), List()));
            Assert.IsNull(TacSimListingRows.CountOf(null, orders, List()));
            Assert.IsNull(TacSimListingRows.CountOf(List(), orders, JsonNode.Null));
            orders["truncated"] = Yes(true);
            Assert.IsNull(TacSimListingRows.CountOf(List(), orders, List()), "a list that was cut");
        }

        [Test]
        public void UnderThePricesOfAGood_StandItsOwnRowsAlone()
        {
            var rows = TacSimListingRows.Of(Alloy, List(Listing(), Bid(), Mine(null, 9, "ask", Alloy, "x", 1, 5, ("object_name", Text("Salt Moth")))), List(PricesFrames.Order(null, 6, 1, 45_000), PricesFrames.Order(null, 4, 1, 45_000, state: "settled")), List(SaleRow), Asks());
            CollectionAssert.AreEqual(new[] { "listing:88", "order:6" }, rows.Select(row => row.Key), "no settled one, and no ship");
            Assert.AreEqual(1, TacSimListingRows.Of("metals", List(Listing()), List(), List(SaleRow), Asks()).Count);
        }
    }
}
