using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using static TacSim.Tests.PricesFrames;

namespace TacSim.Tests
{
    /// <summary>The order book of a good: its rows and their order, and who stands behind each, which is joined from the board and said only when both agree.</summary>
    [TestFixture]
    internal sealed class TacSimPriceBookTests
    {
        private static MarketListingRow Ask(ulong id, long minor, int quantity, string party = "house", int? grade = null, bool whole = false) => new MarketListingRow { ListingId = id, GoodCode = Alloy, UnitPriceMinor = minor, Quantity = quantity, Party = party, Grade = grade, SoldWhole = whole };
        private static MarketListingRow Bid(ulong id, long minor, int quantity, long net, string party = "house") => new MarketListingRow { ListingId = id, GoodCode = Alloy, UnitPriceMinor = minor, Quantity = quantity, Party = party, NetUnitMinor = net, IsWantedBid = true };
        private static TacSimPriceBook.Board Of(ulong[] mine, params MarketListingRow[] rows) => new TacSimPriceBook.Board { Rows = rows.ToList(), Mine = new HashSet<ulong>(mine) };
        private static readonly ulong[] NoneMine = new ulong[0];

        private static string Read(TacSimKitTableRow row) => row.Says ?? (row.Group != null ? $"[{row.Group}]" : string.Join(" | ", row.Cells.Where(cell => cell != null).SelectMany(cell => new[] { cell.Words, cell.Second, cell.Tag?.Words.ToUpperInvariant() }).Where(words => !string.IsNullOrEmpty(words))));
        private static string[] Rows(JsonNode book, TacSimPriceBook.Board board = null, bool isKnown = true) => TacSimPriceBook.Rows(isKnown, book, board ?? TacSimPriceBook.Board.None, Alloy).Select(Read).ToArray();
        private static JsonNode Book(JsonNode asks, JsonNode lots, JsonNode bids) => PricesFrames.Book(Alloy, AlloyLabel, asks, lots, bids);

        [Test]
        public void TheSides_StandInTheirOrder_WithWholeLotsAmongTheOthers()
        {
            var book = Book(List(PricesFrames.Ask(45_000, 6_989), PricesFrames.Ask(46_050, 3, grade: 6)), List(PricesFrames.Lot(30_000, 20, 4), PricesFrames.Lot(45_000, 7)), List(PricesFrames.Bid(44_900, 10, 44_900), PricesFrames.Bid(44_800, 5, 43_008, more: 1_200), PricesFrames.Bid(50_000, 0, 50_000, more: 6_577)));
            CollectionAssert.AreEqual(new[]
            {
                "[Sellers]", "300 cr | 20 t | grade 4, a whole lot", "450 cr | 6,989 t", "450 cr | 7 t | a whole lot", "460.50 cr | 3 t | grade 6",
                "[Buyers]", "449 cr | 10 t", "448 cr | 5 t | wants 1,200 t more · 430.08 cr is left to the seller", "500 cr | 0 t | wants 6,577 t more",
            }, Rows(book));
            Assert.AreEqual(("a tonne · the lowest first", "a tonne · the highest first"), (TacSimPriceBook.Rows(true, book, TacSimPriceBook.Board.None, Alloy)[0].Aside, TacSimPriceBook.Rows(true, book, TacSimPriceBook.Board.None, Alloy)[5].Aside));
        }

        [Test]
        public void AnEmptySide_SaysSo_AndAGoodThatACutListLeavesOut_IsUnknown()
        {
            CollectionAssert.AreEqual(new[] { "[Sellers]", "Nobody sells it here.", "[Buyers]", "Nobody buys it here." }, Rows(null), "nobody deals in it");
            CollectionAssert.AreEqual(new[] { TacSimPriceBook.LeftOut }, Rows(null, isKnown: false));
            var depth = List(Book(List(), List(), List()));
            Assert.AreEqual((true, false), (TacSimPriceBook.Of(depth, Ice).IsKnown, TacSimPriceBook.Of(depth, Ice).Row != null));
            depth["truncated"] = Yes(true);
            Assert.IsFalse(TacSimPriceBook.Of(depth, Ice).IsKnown);
            Assert.IsTrue(TacSimPriceBook.Of(depth, Alloy).IsKnown, "its own row is there");
            Assert.IsFalse(TacSimPriceBook.Of(null, Alloy).IsKnown);
            // The server sends twelve rows a side.
            var cut = List(PricesFrames.Ask(45_000, 1));
            (cut["total"], cut["truncated"]) = (Num(4), Yes(true));
            CollectionAssert.Contains(Rows(Book(cut, List(), List())), "3 more not shown.");
            cut["total"] = JsonNode.Null;
            CollectionAssert.Contains(Rows(Book(cut, List(), List())), "There are more, which are not shown.");
            var odd = Book(List(JsonNode.Parse(@"{""unit_price_minor"":45000,""price_text"":""450.00cr""}"), JsonNode.Parse(@"{""unit_price_minor"":4,""price_text"":""4 marks"",""qty"":2}")), List(), List());
            CollectionAssert.IsSubsetOf(new[] { "450 cr | unknown", "4 marks | 2 t" }, Rows(odd), "what did not come is unknown, and another currency has the words of the server");
        }

        /// <summary>The parts and the whole lots are two lists of twelve. Together the twelve lowest stand there, since behind them one that was not sent could stand between two others.</summary>
        [Test]
        public void TheSellers_AreTheTwelveLowest_AndOneLineCountsTheRest()
        {
            var asks = List(Enumerable.Range(0, 12).Select(i => PricesFrames.Ask(10_000 + 200 * i, 1)).ToArray());
            var lots = List(Enumerable.Range(0, 12).Select(i => PricesFrames.Lot(10_100 + 200 * i, 2)).ToArray());
            (asks["total"], asks["truncated"], lots["total"], lots["truncated"]) = (Num(14), Yes(true), Num(13), Yes(true));
            var rows = Rows(Book(asks, lots, List()));
            CollectionAssert.AreEqual(Enumerable.Range(0, 12).Select(i => $"{100 + i} cr"), rows.Skip(1).Take(12).Select(row => row.Split('|')[0].Trim()));
            CollectionAssert.AreEqual(new[] { "15 more not shown.", "[Buyers]" }, rows.Skip(13).Take(2));
        }

        [Test]
        public void WhoItIs_StandsThere_WhenBoardAndBookAgree()
        {
            var book = Book(List(PricesFrames.Ask(45_000, 6_989), PricesFrames.Ask(46_000, 9, 3)), List(PricesFrames.Lot(30_000, 20, 4)), List(PricesFrames.Bid(44_900, 10, 44_900)));
            var board = Of(new ulong[] { 88 }, Ask(73, 45_000, 6_989), Ask(88, 30_000, 20, "person", 4, whole: true), Bid(74, 44_900, 10, 44_900), Ask(80, 46_000, 3), Ask(81, 46_000, 3, "person"), Ask(82, 46_000, 3, "organization"));
            CollectionAssert.AreEqual(new[] { "[Sellers]", "300 cr | 20 t | grade 4, a whole lot | YOURS", "450 cr | 6,989 t | a house", "460 cr | 9 t | a house, an organization, a player", "[Buyers]", "449 cr | 10 t | a house" }, Rows(book, board));
            // The own one in a row with others: both words.
            board.Mine.Add(81);
            CollectionAssert.Contains(Rows(book, board), "460 cr | 9 t | a house, an organization | YOURS");
        }

        /// <summary>Of a bid of a person the port takes more, so one price has two rows, and each has its own word.</summary>
        [Test]
        public void AHouseAndAPlayerAtOnePrice_AreTwoRows_WithTheirOwnWords()
        {
            var book = Book(List(), List(), List(PricesFrames.Bid(44_900, 10, 44_900), PricesFrames.Bid(44_900, 5, 43_104)));
            var board = Of(new ulong[] { 5 }, Bid(1, 44_900, 10, 44_900), Bid(5, 44_900, 5, 43_104, "person"));
            CollectionAssert.AreEqual(new[] { "449 cr | 10 t | a house", "449 cr | 5 t | 431.04 cr is left to the seller | YOURS" }, Rows(book, board).Skip(3));
            // At one net they are one row with both.
            CollectionAssert.Contains(Rows(Book(List(), List(), List(PricesFrames.Bid(44_900, 15, 44_900, listings: 2))), Of(new ulong[] { 5 }, Bid(1, 44_900, 10, 44_900), Bid(5, 44_900, 5, 44_900, "person"))), "449 cr | 15 t | a house | YOURS");
        }

        [Test]
        public void APartAndAWholeLotAtOnePrice_AreNotMixedUp()
        {
            var book = Book(List(PricesFrames.Ask(45_000, 100)), List(PricesFrames.Lot(45_000, 20)), List());
            CollectionAssert.AreEqual(new[] { "450 cr | 100 t | a house", "450 cr | 20 t | a whole lot | a player" }, Rows(book, Of(NoneMine, Ask(1, 45_000, 100), Ask(2, 45_000, 20, "person", whole: true))).Skip(1).Take(2));
            // A lot of one that is sold whole can be bought like any other, and the server has it among the parts.
            CollectionAssert.Contains(Rows(Book(List(PricesFrames.Ask(45_000, 101, listings: 2)), List(), List()), Of(NoneMine, Ask(1, 45_000, 100), Ask(2, 45_000, 1, "person", whole: true))), "450 cr | 101 t | a house, a player");
        }

        [Test]
        public void TwoWholeLotsAlike_TakeOneEach()
        {
            var book = Book(List(), List(PricesFrames.Lot(28_000, 4, 4), PricesFrames.Lot(28_000, 4, 4)), List());
            var board = Of(new ulong[] { 8 }, Ask(8, 28_000, 4, "person", 4, true), Ask(9, 28_000, 4, "organization", 4, true));
            CollectionAssert.AreEqual(new[] { "280 cr | 4 t | grade 4, a whole lot | YOURS", "280 cr | 4 t | grade 4, a whole lot | an organization" }, Rows(book, board).Skip(1).Take(2));
            board.Rows.RemoveAt(1);
            CollectionAssert.AreEqual(new[] { "280 cr | 4 t | grade 4, a whole lot", "280 cr | 4 t | grade 4, a whole lot" }, Rows(book, board).Skip(1).Take(2), "one is missing, and nobody knows which");
        }

        /// <summary>One listing too many or too few, another grade or another price: then nobody knows who it is, and no word stands there.</summary>
        [Test]
        public void WithoutAnExactMatch_NoWordStandsThere()
        {
            var book = Book(List(PricesFrames.Ask(45_000, 100, listings: 2, grade: 4)), List(), List());
            string Row(params MarketListingRow[] rows) => Rows(book, Of(NoneMine, rows))[1];
            const string bare = "450 cr | 100 t | grade 4";
            Assert.AreEqual($"{bare} | a house", Row(Ask(1, 45_000, 50, grade: 4), Ask(2, 45_000, 50, grade: 4)));
            Assert.AreEqual(bare, Row(Ask(1, 45_000, 50, grade: 4)), "one too few");
            Assert.AreEqual(bare, Row(Ask(1, 45_000, 50, grade: 4), Ask(2, 45_000, 50, grade: 4), Ask(3, 45_000, 50, grade: 4)), "one too many");
            Assert.AreEqual(bare, Row(Ask(1, 45_000, 50, grade: 4), Ask(2, 45_000, 50)), "another grade");
            Assert.AreEqual(bare, Row(Ask(1, 45_000, 50, grade: 4), Ask(2, 45_000, 50, null, 4)), "the server did not say whose");
            var silent = PricesFrames.Ask(45_000, 100);
            silent.AsObject().Remove("listing_count");
            Assert.AreEqual("450 cr | 100 t", Rows(Book(List(silent), List(), List()), Of(NoneMine, Ask(1, 45_000, 100)))[1], "the book did not say how many");
        }

        private static TacSimPriceBook.Board BoardOf(Action<JsonNode> change = null, string venue = "ceres", Action<JsonNode> mine = null)
        {
            using var server = new RecordedPortServer();
            AtCeres(server);
            change?.Invoke(Trade(server));
            var listings = Finance(server)["my_listings"];
            mine?.Invoke(listings);
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(Trade(server));
            return TacSimPriceBook.Board.Of(trade, venue, Alloy, listings);
        }

        [Test]
        public void TheBoard_IsReadOfThisPort_AndOnlyWhenItIsWhole()
        {
            var board = BoardOf();
            CollectionAssert.AreEquivalent(new ulong[] { 73, 88, 74 }, board.Rows.Select(row => row.ListingId));
            CollectionAssert.AreEqual(new ulong[] { 88 }, board.Mine);
            Assert.AreEqual((4, (int?)null), (board.Rows.Find(row => row.ListingId == 88).Grade, board.Rows.Find(row => row.ListingId == 73).Grade), "the board says 0 for goods without a grade");
            Assert.IsNull(BoardOf(trade => trade["next_after"] = Num(9)).Rows, "there are further pages");
            Assert.IsNull(BoardOf(venue: "stickney").Rows, "the book is of another port");
            Assert.IsNull(BoardOf(venue: "").Rows);
            Assert.IsNull(BoardOf(mine: list => list["truncated"] = Yes(true)).Rows, "whether one is the player's is not known");
            Assert.AreEqual(2, BoardOf(trade => trade["listings"].AsArray().Find(row => row.Long("id") == 73)["is_private"] = Yes(true)).Rows.Count, "a private one is not in the book");
        }

        // ---- The prices for the form ------------------------------------------------------------------------------------

        private static JsonNode MyAsk(long minor, long quantity, int grade = 0) => JsonNode.Parse($@"{{""id"":1,""side"":""ask"",""is_open"":true,""private_to"":null,""venue"":""ceres"",""good"":""{Alloy}"",""unit_price_minor"":{minor},""quantity"":{quantity},""grade"":{grade}}}");
        private static JsonNode MyBid(long minor) => JsonNode.Parse($@"{{""id"":1,""side"":""bid"",""is_open"":true,""private_to"":null,""venue"":""ceres"",""good"":""{Alloy}"",""unit_price_minor"":{minor},""quantity"":5,""grade"":null}}");

        [Test]
        public void ThePricesForTheForm_AreThoseOfOthers()
        {
            var book = Book(List(PricesFrames.Ask(45_000, 100), PricesFrames.Ask(44_000, 1)), List(PricesFrames.Lot(30_000, 20, 4), PricesFrames.Lot(41_000, 3)), List(PricesFrames.Bid(44_900, 5, 43_104), PricesFrames.Bid(44_800, 9, 44_800), PricesFrames.Bid(50_000, 0, 50_000)));
            long? Low(params JsonNode[] mine) => TacSimPriceBook.LowestAsk(book, List(mine), "ceres", Alloy);
            long? High(params JsonNode[] mine) => TacSimPriceBook.HighestBid(book, List(mine), "ceres", Alloy);
            Assert.AreEqual((30_000L, 44_900L), (Low(), High()), "a whole lot counts, and a bid that can pay for nothing does not");
            Assert.AreEqual(41_000L, Low(MyAsk(30_000, 20, 4)), "the own lot is no price to go by");
            Assert.AreEqual(30_000L, Low(MyAsk(30_000, 20, 3)), "that one is another");
            Assert.AreEqual(44_000L, Low(MyAsk(30_000, 20, 4), MyAsk(41_000, 3)));
            Assert.AreEqual(45_000L, Low(MyAsk(30_000, 20, 4), MyAsk(41_000, 3), MyAsk(44_000, 1)), "an own lot of one stands among the parts");
            Assert.AreEqual(44_800L, High(MyBid(44_900)));
            Assert.AreEqual(44_900L, High(MyBid(44_800)), "that one is a house's: nothing of it is taken");
            Assert.AreEqual(30_000L, TacSimPriceBook.LowestAsk(book, List(MyAsk(30_000, 20, 4)), "stickney", Alloy), "listed at another port");
            Assert.AreEqual(((long?)null, (long?)null), (TacSimPriceBook.LowestAsk(null, List(), "ceres", Alloy), TacSimPriceBook.HighestBid(Book(List(), List(), List(PricesFrames.Bid(50_000, 0, 50_000))), List(), "ceres", Alloy)));
        }

        // ---- The box of the goods ---------------------------------------------------------------------------------------

        [Test]
        public void TheGoods_StandInThreeGroups_EachByName()
        {
            var groups = TacSimGoodsHere.Groups(new[] { ("structural_alloys", "structural alloy stock"), ("volatiles", "water ice"), ("metal_ore", "metal ore, run-of-mine"), ("wire_gold_ore", "wire gold"), ("survey_rover", "lost survey rover"), ("tacsim.part.sensor.ecm_mk1", "ECM set"), ("new_good", "a good of tomorrow") });
            CollectionAssert.AreEqual(new[] { "Common goods: a good of tomorrow, metal ore, run-of-mine, structural alloy stock, water ice", "Minerals and finds: lost survey rover, wire gold", "Parts: ECM set" }, groups.Select(group => $"{group.Head}: {string.Join(", ", group.Rows.Select(row => row.Words))}"));
            Assert.IsTrue(groups.All(group => group.Aside == "by name" && group.Rows.All(row => !row.IsOfQuest && row.Figure == null && row.Word == null)), "nothing is marked");
            Assert.AreEqual("new_good", TacSimGoodsHere.First(new[] { ("structural_alloys", "structural alloy stock"), ("new_good", "a good of tomorrow"), ("tacsim.part.sensor.ecm_mk1", "ECM set") }));
            Assert.IsNull(TacSimGoodsHere.First(new (string, string)[0]));
        }

        [Test]
        public void AtAPort_TheBoxHasItsBoard_AndAwayTheBulletin()
        {
            using var server = new RecordedPortServer();
            AtCeres(server);
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(Trade(server));
            var depth = List(Book(List(), List(), List()));
            CollectionAssert.AreEquivalent(new[] { Alloy, "metals" }, TacSimGoodsHere.Of(trade, depth, null), "the book, and the metals in the hold here");
            CollectionAssert.AreEquivalent(new[] { Alloy, "metals", Ice }, TacSimGoodsHere.Of(trade, depth, Ice), "the one on the page stays");
            var away = TacSimGoodsHere.Of(trade, null, null);
            CollectionAssert.IsSubsetOf(new[] { "ammo_ap_30", "propellant", "metals", "tacsim.part.plant.hauler_mk1" }, away);
            CollectionAssert.DoesNotContain(away, string.Empty);
        }
    }
}
