using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>What a row of For sale and of Wanted says, how much it is for, and in which order the rows stand. No window is open here.</summary>
    [TestFixture]
    public sealed class TacSimSaleBoardTests
    {
        private static JsonNode Recorded => RecordedPortServer.Sample("port_trade.json");

        private static TacSimTradeAndShipState Port(JsonNode frame)
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(frame);
            return trade;
        }

        private static string Row(int id, string side = "ask", string good = "propellant", string label = "reaction mass", int qty = 5000, long minor = 4000, string shop = null, string more = "") =>
            $@"{{""id"":{id},""side"":""{side}"",""good"":""{good}"",""good_label"":""{label}"",""vendor_name"":""A house"",""funded"":true,""unit_price_minor"":{minor},""net_unit_minor"":{minor},""price_text"":""x"",
                ""available_qty"":{qty},""shop"":{(shop == null ? "null" : $"\"{shop}\"")}{more}}}";

        private static string Lot(string good, int qty, string more = "") => $@"{{""good"":""{good}"",""label"":""{good}"",""unit"":""t"",""qty"":{qty},""movable_qty"":{qty}{more}}}";

        private static string Quote(string port, string name, long bid, int takes = 100, bool here = false) =>
            $@"{{""venue"":""{port}"",""port_id"":""{port}"",""port_name"":""{name}"",""best_bid_minor"":{(bid == 0 ? "null" : bid.ToString())},""best_bid_qty"":{takes},""is_current_port"":{(here ? "true" : "false")}}}";

        /// <summary>At Ceres with 15,800 cr and a hold for 80 t more.</summary>
        private static JsonNode Frame(string rows, string lots = "", string port = "ceres_port", string locker = null, long money = 1_580_000, string quotes = "", string shops = "", bool charter = false, string next = "null", int cargoL = 10_000) =>
            JsonNode.Parse($@"{{""enabled"":true,""venue"":""ceres"",""port_name"":""Ceres Freeport"",""balance_minor"":{money},""next_after"":{next},""listings"":[{rows}],""shops"":[{shops}]{(locker == null ? "" : $@",""locker"":{locker}")},
                ""market_bulletins"":{{""published_ic_day"":3,""by_good"":{{{quotes}}}}},
                ""ship"":{(port == null ? "null" : $@"{{""hull_id"":""#412"",""docked"":true,""berth_state"":""docked"",""port"":""{port}"",""port_name"":""Stickney Yards"",""voyage"":null,""stowage"":{{""charter_locked"":{(charter ? "true" : "false")},
                ""cargo_kg"":20000,""cargo_limit_kg"":100000,""cargo_l"":{cargoL},""cargo_limit_l"":120000,""tank_kg"":5000,""tank_limit_kg"":80000,""stores_days"":0,""stores_limit_days"":120,""items"":[{lots}],""supplies"":[]}}}}")}}}");

        private static string Shop(string id, string name, bool ownList = false) =>
            $@"{{""id"":""{id}"",""name"":""{name}"",""keeper_id"":""#1"",""keeper_name"":""Keeper of {id}"",""own_list"":{(ownList ? "true" : "false")},""rooms"":[{{""room_entry"":""r"",""room_name"":""Hall""}}]}}";

        private static TacSimSaleBoard Board(TacSimTradeAndShipState trade, TacSimTradeView view = TacSimTradeView.ForSale, Action<TacSimSaleAsk> more = null)
        {
            var ask = new TacSimSaleAsk { View = view };
            more?.Invoke(ask);
            return TacSimSaleBoard.Of(trade, ask);
        }

        /// <summary>A row in short: the heads of the shops, and the number of each listing.</summary>
        private static string Order(TacSimSaleBoard board) => string.Join(" ", board.Rows.Select(row => row.Group ?? row.Key.Substring(TacSimSaleBoard.RowName.Length)));
        private static string Reads(TacSimAct act) => act == null ? "none" : string.Join(" | ", new[] { act.Label, act.Price, act.IsUnknown ? "?" : act.IsOn ? "on" : "off" }.Where(words => words != null));
        private static string Act(TacSimSaleBoard board, int at = 0) => Reads(board.Rows.Where(row => row.Group == null).ElementAt(at).Acts?[0]);

        // ---- The order ----------------------------------------------------------------------------------------

        [Test]
        public void TheRowsStandByShopAndNameAndPrice_InWhateverOrderTheyCame()
        {
            const string sale = "Metals and ore 71 63 72 Ice and fuel 65 64 Ship's stores 66 Arms and parts 69 67 68 70";
            const string wanted = "Ship's stores 18 Arms and parts 9 13 17 12 14 11 15 10 16";
            var random = new Random(7);
            for (int i = 0; i < 10; i++)
            {
                var frame = Recorded;
                if (i > 0)
                {
                    var rows = frame["listings"].AsArray().OrderBy(_ => random.Next()).ToList();
                    frame["listings"] = JsonNode.NewArray();
                    foreach (var row in rows) frame["listings"].Add(row);
                }
                var trade = Port(frame);
                Assert.AreEqual((sale, wanted), (Order(Board(trade)), Order(Board(trade, TacSimTradeView.Wanted))));
            }
        }

        [Test]
        public void TheShopOfTheQuestComesFirst_AndInItTheRowOfTheQuest()
        {
            var board = Board(Port(Recorded), more: ask => ask.OfQuest = row => row.GoodCode == "volatiles" ? "for the quest: 5 t to buy" : null);
            StringAssert.StartsWith("Ice and fuel 64 65 Metals and ore 71 ", Order(board));
            Assert.AreEqual(1, board.OfQuest);
            var marked = board.Rows.Single(row => row.IsOfQuest);
            Assert.AreEqual(("Listing_64", true), (marked.Key, marked.Second.StartsWith("for the quest: 5 t to buy · Occator Water & Propellant · ")));
        }

        [Test]
        public void OfOneGoodTheCheaperOfferComesFirst_ThenTheOlderOne_AndRowsWithoutAShopStandLast()
        {
            var trade = Port(Frame(string.Join(",", Row(9, minor: 5000, shop: "ice"), Row(4, minor: 4000), Row(8, minor: 4000, shop: "ice"), Row(7, minor: 4000, shop: "ice")), shops: Shop("ice", "Ice and fuel")));
            Assert.AreEqual("Ice and fuel 7 8 9 Other offers 4", Order(Board(trade)));
            Assert.AreEqual("7 8 9 4", Order(Board(Port(Frame(string.Join(",", Row(9, minor: 5000), Row(4, minor: 5100), Row(8), Row(7)))))), "an older server has no shops");
        }

        [Test]
        public void NothingInItCallsARowBetterThanAnother()
        {
            var trade = Port(Recorded);
            foreach (var view in new[] { TacSimTradeView.ForSale, TacSimTradeView.Wanted })
                foreach (var row in Board(trade, view).Rows)
                    foreach (string word in new[] { "best", "profit", "good deal", "top " })
                        StringAssert.DoesNotContain(word, string.Join(" ", new[] { row.Group, row.Aside, row.Second, row.Under, row.Then }.Concat(row.Cells?.Select(cell => cell.Words) ?? new string[0])).ToLowerInvariant());
        }

        // ---- What a row says ----------------------------------------------------------------------------------

        [TestCase("", "A house · #1")]
        [TestCase("stickney", "A house · Stickney 280, takes 2,142 · #1")]
        [TestCase("stickney,luna,deimos,isidis,titan,ceres", "A house · Aitken 270, takes 100 · Isidis 90.50, takes 100 · Ligeia 95, takes 100 · Stickney 280, takes 2,142 · Voltaire 260, takes 100 · #1")]
        public void EveryOtherPortThatBuysTheGoodIsNamed(string ports, string says)
        {
            var quotes = new Dictionary<string, string>
            {
                ["stickney"] = Quote("stickney", "Stickney Yards", 28_000, 2142), ["luna"] = Quote("luna", "Aitken Highport", 27_000), ["deimos"] = Quote("deimos", "Voltaire Anchorage", 26_000),
                ["isidis"] = Quote("isidis", "Isidis Concession", 9_050), ["titan"] = Quote("titan", "Ligeia Terminal", 9_500), ["ceres"] = Quote("ceres", "Ceres Freeport", 30_000, here: true),
            };
            string of = ports.Length == 0 ? "" : $@"""metals"":[{string.Join(",", ports.Split(',').Select(port => quotes[port]))}]";
            Assert.AreEqual(says, Board(Port(Frame(Row(1, good: "metals", label: "metal concentrate"), quotes: of))).Rows[0].Second);
        }

        [Test]
        public void APortThatTakesNothingIsNoBuyer_AndTheNearestStandsFirst()
        {
            var trade = Port(Frame(Row(1, good: "metals"), quotes: $@"""metals"":[{Quote("stickney", "Stickney Yards", 28_000)},{Quote("luna", "Aitken Highport", 27_000)},{Quote("titan", "Ligeia Terminal", 90_000, takes: 0)},{Quote("deimos", "Voltaire Anchorage", 0)}]"));
            Assert.AreEqual("Aitken 270, takes 100|Stickney 280, takes 100", string.Join("|", TacSimSaleBoard.Elsewhere(trade, "metals")), "no flight is known, so they go by name");
            trade.ObserveSkyChart(TacSim.Space.TacSimSolarChartFrame.FromJson(JsonNode.Parse(@"{""chart"":{""vantage"":{""body"":""ceres"",""port"":""Ceres Freeport""},""bodies"":[{""id"":""ceres"",""label"":""Ceres"",""r_au"":2.77,""here"":true},{""id"":""phobos"",""label"":""Phobos"",""r_au"":1.52}],
                ""routes"":[{""to"":""stickney"",""venue"":""stickney"",""body"":""phobos"",""full"":{""total_s"":356451,""burn_t"":50,""crew_days"":5}}]}}")));
            Assert.AreEqual("Stickney 280, takes 100|Aitken 270, takes 100", string.Join("|", TacSimSaleBoard.Elsewhere(trade, "metals")), "one whose flight nobody knows stands last");
        }

        [Test]
        public void TheLineUnderARowSaysWhatIsSpecialAboutTheLot()
        {
            string Of(string more, string lots = "", string port = "ceres_port", string locker = null, string good = "metals", int cargoL = 10_000) =>
                Board(Port(Frame(Row(1, good: good, qty: 40, more: more), lots, port, locker, cargoL: cargoL))).Rows[0].Second;
            Assert.AreEqual("A house · sold whole · offered to you · #1", Of(@",""is_exact_lot"":true,""is_private"":true"));
            Assert.AreEqual("A house · you hold 20 t · #1", Of("", Lot("metals", 20)));
            Assert.AreEqual("A house · you hold 5 t · #1", Of("", good: "propellant"), "what is in the tank");
            Assert.AreEqual("A house · in your locker: 3 t · you hold 20 t aboard, at Stickney Yards · #1", Of("", Lot("metals", 20), "stickney_port", $@"{{""open"":true,""items"":[{Lot("metals", 3)}]}}"));
            Assert.AreEqual("A house · 1.4 m³ a tonne · #1", Of("", good: "volatiles", cargoL: 90_000), "the hold gets full before it is heavy");
            Assert.AreEqual("A house · #1", Of("", good: "volatiles", port: "stickney_port", cargoL: 90_000));
        }

        [Test]
        public void ThePriceHasTheUnitOfTheGood_AndAGoodThatNobodyKnowsHasThePriceAlone()
        {
            var trade = Port(Frame(string.Join(",", Row(1), Row(2, good: "provisions", label: "provisions", qty: 2400, minor: 1000), Row(3, good: "ammo_ball_762", label: "7.62 mm ball, boxed", qty: 1, minor: 2550),
                Row(4, good: "tacsim.part.plant.light_mk1", label: "light power plant", qty: 4, minor: 300_000), Row(5, good: "moon_cheese", label: "moon cheese", qty: 7), Row(6, good: "hull.dray", label: "hull.dray", qty: 1, more: @",""supply_kind"":""asset"""),
                Row(7, minor: 0).Replace(@"""available_qty"":5000,", ""), Row(8, good: "zz.weapon", label: "zz.weapon", qty: 2))));
            var rows = Board(trade).Rows.ToDictionary(row => row.Key, row => string.Join(" | ", row.Cells.Select(cell => $"{cell.Words} {cell.Unit}".Trim())));
            Assert.AreEqual("reaction mass | 40 cr a tonne | 5,000 t", rows["Listing_1"]);
            Assert.AreEqual("voyage provisions | 10 cr a crew-day | 2,400 crew-days", rows["Listing_2"]);
            Assert.AreEqual("7.62 mm ball, boxed | 25.50 cr a box | 1 box", rows["Listing_3"]);
            Assert.AreEqual("light power plant | 3,000 cr each | 4", rows["Listing_4"]);
            Assert.AreEqual("moon cheese | 40 cr | 7", rows["Listing_5"]);
            Assert.AreEqual("Dray-class bulk hauler | 40 cr | 1", rows["Listing_6"]);
            Assert.AreEqual("reaction mass | unknown | unknown", rows["Listing_7"]);
            Assert.AreEqual("unknown good #8 | 40 cr | 2", rows["Listing_8"], "the code of a good is never shown");
        }

        [Test]
        public void ABidSaysHowMuchItTakesOfWhatWasWanted_AndWhatThePlayerHas()
        {
            string Of(string row, string lots = "", string port = "ceres_port", string locker = null) =>
                string.Join(" | ", Board(Port(Frame(row, lots, port, locker)), TacSimTradeView.Wanted).Rows[0].Cells.Skip(2).Select(cell => $"{cell.Words}{(cell.Second == null ? "" : $" ({cell.Second})")}"));
            string bid = Row(1, "bid", "metals", qty: 5166, more: @",""wanted_qty"":5400");
            Assert.AreEqual("5,166 of 5,400 t | A house | none", Of(bid));
            Assert.AreEqual("0 of 7,000 t | A house | none", Of(Row(1, "bid", "metals", qty: 7000, more: @",""wanted_qty"":7000").Replace(@"""funded"":true", @"""funded"":false")));
            Assert.AreEqual("40 t | A house | none", Of(Row(1, "bid", "metals", qty: 40, more: @",""wanted_qty"":40")));
            Assert.AreEqual("40 t | A house | 20 t (5 t going out)", Of(Row(1, "bid", "metals", qty: 40), Lot("metals", 20, @",""handing_over_qty"":5")), "an older server says no more");
            Assert.AreEqual("40 t | A house | 3 t (in your locker)", Of(Row(1, "bid", "metals", qty: 40), "", "stickney_port", $@"{{""open"":true,""items"":[{Lot("metals", 3)}]}}"));
            Assert.AreEqual("40 t | A house | 20 t (aboard, at Stickney Yards)", Of(Row(1, "bid", "metals", qty: 40), Lot("metals", 20), "stickney_port", @"{""open"":false}"));
        }

        // ---- The button ---------------------------------------------------------------------------------------

        private static readonly object[] Sales =
        {
            new object[] { "none", Row(1, "bid", "metals"), "", "ceres_port", 5, false },
            new object[] { "Sell 5 | +200 cr | on", Row(1, "bid", "metals"), Lot("metals", 20), "ceres_port", 5, false },
            new object[] { "Sell 20 | +800 cr | on", Row(1, "bid", "metals"), Lot("metals", 20), "ceres_port", 25, false },
            new object[] { "Sell all | +800 cr | on", Row(1, "bid", "metals"), Lot("metals", 20), "ceres_port", 5, true },
            new object[] { "Sell 12 | +480 cr | on", Row(1, "bid", "metals", qty: 12), Lot("metals", 20), "ceres_port", 5, true },
            new object[] { "Sell 15 | +600 cr | on", Row(1, "bid", "metals"), Lot("metals", 20, @",""handing_over_qty"":5"), "ceres_port", 25, false },
            new object[] { "Sold already | off", Row(1, "bid", "metals"), Lot("metals", 20, @",""handing_over_qty"":20"), "ceres_port", 5, false },
            new object[] { "Sealed lot | off", Row(1, "bid", "metals"), Lot("metals", 20).Replace(@"""movable_qty"":20", @"""movable_qty"":0"), "ceres_port", 5, false },
            new object[] { "No ship here | off", Row(1, "bid", "metals"), Lot("metals", 20), "stickney_port", 5, false },
            new object[] { "Unfunded | off", Row(1, "bid", "metals").Replace(@"""funded"":true", @"""funded"":false"), Lot("metals", 20), "ceres_port", 5, false },
            new object[] { "Unknown | ?", Row(1, "bid", "metals", minor: 0), Lot("metals", 20), "ceres_port", 5, false },
            new object[] { "Unknown | ?", Row(1, "bid", "metals").Replace(@"""available_qty"":5000,", ""), Lot("metals", 20), "ceres_port", 5, false },
        };

        [TestCaseSource(nameof(Sales))]
        public void ASaleSaysWhatItBrings_OrWhyItIsOff(string reads, string row, string lots, string port, int lot, bool max) =>
            Assert.AreEqual(reads, Act(Board(Port(Frame(row.Replace("\n", ""), lots, port)), TacSimTradeView.Wanted, ask => (ask.Lot, ask.IsMax) = (lot, max))));

        [Test]
        public void WhatTheServerSaysAgainstASaleNowStandsUnderTheRow_AndTheButtonIsOff()
        {
            const string why = "The buyer's desk opens again when your last sale has settled.";
            string told = $@",""bid_here"":{{""listing"":1,""unit_price_minor"":4000,""price_text"":""40.00cr"",""qty"":100,""can_sell"":false,""sell_blocked_text"":""{why}""}}";
            var trade = Port(Frame(string.Join(",", Row(1, "bid", "metals"), Row(2, "bid", "metals")), Lot("metals", 20, told)));
            var rows = Board(trade, TacSimTradeView.Wanted, ask => ask.Lot = 5).Rows;
            Assert.AreEqual(("Sell 5 | +200 cr | off", why), (Reads(rows[0].Acts[0]), rows[0].Acts[0].Reason));
            Assert.AreEqual("Sell 5 | +200 cr | on", Reads(rows[1].Acts[0]), "it is about that bid alone");
        }

        [TestCase("ceres_port", null, "Buy 5 | 200 cr | on", true)]
        [TestCase("stickney_port", @"{""open"":true,""mass_kg"":17000}", "Room for 3 t | off", true)]
        [TestCase("stickney_port", @"{""open"":false}", "No locker | off", false)]
        [TestCase(null, @"{""open"":false}", "No locker | off", false)]
        [TestCase(null, null, "Buy 5 | 200 cr | on", true, Description = "nobody has read the locker, and the server decides")]
        public void APurchaseNeedsAShipHereOrAnOpenLocker(string port, string locker, string reads, bool box)
        {
            var board = Board(Port(Frame(Row(1), port: port, locker: locker)), more: ask => ask.Lot = 5);
            Assert.AreEqual((reads, box), (Act(board), board.Rows[0].Part != null));
        }

        // ---- How much -----------------------------------------------------------------------------------------

        [Test]
        public void TheAmountOfTheRowGoesBeforeThatOfTheQuest_AndThatBeforeTheLot()
        {
            var trade = Port(Frame(Row(1)));
            string Of(int typed, int quest, bool max = false) => Act(Board(trade, more: ask =>
            {
                (ask.Lot, ask.IsMax, ask.QuestAmount) = (25, max, _ => quest);
                if (typed > 0) ask.Typed = new Dictionary<string, int> { [TacSimSaleBoard.KeyOf(1)] = typed };
            }));
            Assert.AreEqual("Buy 25 | 1,000 cr | on", Of(0, 0));
            Assert.AreEqual("Buy 40 | 1,600 cr | on", Of(0, 40));
            Assert.AreEqual("Buy 3 | 120 cr | on", Of(3, 40));
            Assert.AreEqual("Buy 40 | 1,600 cr | on", Of(0, 40, max: true));
            Assert.AreEqual("Buy 75 | 3,000 cr | on", Of(0, 0, max: true), "the tank takes no more");
        }

        [Test]
        public void MaxCountsTheMoney_AndALotThatIsMoreThanThereIsBuysAllOfIt()
        {
            string Max(long money) => Act(Board(Port(Frame(Row(1, good: "strategic_ore", minor: 80_000), money: money)), more: ask => ask.IsMax = true));
            Assert.AreEqual("Buy 19 | 15,200 cr | on", Max(1_580_000));
            Assert.AreEqual("Short 799 cr | 800 cr | off", Max(100), "one is the least");
            Assert.AreEqual("Buy 12 | 480 cr | on", Act(Board(Port(Frame(Row(1, qty: 12))), more: ask => ask.Lot = 25)));
        }

        [Test]
        public void WhereThereIsNothingToChooseThereIsNoBox()
        {
            bool Box(string row, TacSimTradeView view = TacSimTradeView.ForSale) => Board(Port(Frame(row, Lot("metals", 1) + "," + Lot("tacsim.part.plant.light_mk1", 4))), view).Rows[0].Part != null;
            Assert.IsTrue(Box(Row(1)));
            Assert.IsFalse(Box(Row(1, more: @",""is_exact_lot"":true")), "sold whole");
            Assert.IsFalse(Box(Row(1, qty: 1)));
            Assert.IsFalse(Box(Row(1, minor: 0)));
            Assert.IsFalse(Box(Row(1, "bid", "metals"), TacSimTradeView.Wanted), "one unit is aboard");
            Assert.IsFalse(Box(Row(1, "bid", "tacsim.part.plant.light_mk1"), TacSimTradeView.Wanted), "a part goes alone");
        }

        // ---- What follows a purchase --------------------------------------------------------------------------

        [Test]
        public void APurchaseThatLeavesTooLittleForThePickedTripSaysSo_ButNotForFuel()
        {
            var trip = new TacSimTradeTrip { Port = "stickney", Name = "Stickney Yards", FuelMissing = 51, StoresMissing = 10, CostMinor = 214_000 };
            string Then(string row, int lot, TacSimTradeTrip of, string port = "ceres_port") => Board(Port(Frame(row, port: port, locker: @"{""open"":true}")), more: ask => (ask.Lot, ask.Trip) = (lot, of)).Rows[0].Then;
            string metals = Row(1, good: "metals", minor: 20_000);
            Assert.AreEqual("Then 1,800 cr stay; fuel and stores for Stickney Yards cost 2,140 cr as the ship is loaded now.", Then(metals, 70, trip));
            Assert.IsNull(Then(metals, 60, trip), "3,800 cr are enough");
            Assert.IsNull(Then(metals, 80, trip), "it cannot be bought");
            Assert.IsNull(Then(metals, 70, null));
            Assert.IsNull(Then(Row(1, minor: 20_000), 70, trip), "that is the fuel");
            Assert.IsNull(Then(metals, 15, trip, "stickney_port"), "the ship is not here");
            Assert.AreEqual("Then 1,800 cr stay; fuel for Stickney Yards costs 2,040 cr as the ship is loaded now.", Then(metals, 70, new TacSimTradeTrip { Name = "Stickney Yards", FuelMissing = 51, CostMinor = 204_000 }));
        }

        // ---- The search, and the shop with a list of its own --------------------------------------------------

        [TestCase("ORE", "Metals and ore 71 72", 8, 0)]
        [TestCase("belt carriers", "Ship's stores 66 Arms and parts 69 67 68 70", 5, 1)]
        [TestCase("#65", "Ice and fuel 65", 9, 0)]
        [TestCase("hauler power", "", 10, 1)]
        [TestCase("metals", "Metals and ore 63", 9, 0, Description = "History looks by the code of the good")]
        public void TheSearchFindsAGoodASellerOrANumber(string search, string order, int hidden, int other)
        {
            var board = Board(Port(Recorded), more: ask => ask.Search = search);
            Assert.AreEqual((order, hidden, other), (Order(board), board.Hidden, board.FoundInOther));
        }

        [Test]
        public void TheWordsOfTheSearchCountRight()
        {
            Assert.AreEqual("Showing only what matches \"ore\". 1 offer is hidden.", TacSimSaleBoard.HiddenWords("ore", 1, false));
            Assert.AreEqual("Showing only what matches \"ore\". 1,020 bids are hidden.", TacSimSaleBoard.HiddenWords("ore", 1020, true));
            Assert.AreEqual(("1 bid matches under Wanted.", "2 bids match under Wanted.", "2 offers match under For sale."), (TacSimSaleBoard.FoundWords(1, false), TacSimSaleBoard.FoundWords(2, false), TacSimSaleBoard.FoundWords(2, true)));
        }

        [Test]
        public void AShopWithAListOfItsOwnHasOneLine_WithWhatIsAboardUnderIt()
        {
            string rows = string.Join(",", Row(1, "bid", "star_iron_ore", "star iron", shop: "assay"), Row(2, "bid", "rust_cake_ore", "rust cake", shop: "assay"), Row(3, "bid", "metals", shop: "ore"));
            string shops = Shop("assay", "Minerals and finds", ownList: true) + "," + Shop("ore", "Metals and ore");
            var opened = new List<string>();
            TacSimSaleBoard Of(string lots, string next = "null", string search = "") => Board(Port(Frame(rows, lots, shops: shops, next: next)), TacSimTradeView.Wanted, ask => (ask.Search, ask.OpenShop) = (search, opened.Add));
            var none = Of("");
            Assert.AreEqual(("Minerals and finds Metals and ore 3", "2 bids at the Hall"), (Order(none), none.Rows[0].Aside));
            none.Rows[0].Acts[0].Local();
            CollectionAssert.AreEqual(new[] { "assay" }, opened);
            var some = Of(Lot("star_iron_ore", 5));
            Assert.AreEqual(("Minerals and finds 1 Metals and ore 3", "1 more bid at the Hall"), (Order(some), some.Rows[0].Aside));
            Assert.AreEqual("2+ bids at the Hall", Of("", "7").Rows[0].Aside, "there are pages that nobody has read");
            Assert.AreEqual("1 bid at the Hall", Of("", search: "rust").Rows.Single().Aside);

            var trade = Port(Frame(rows, shops: shops));
            trade.OpenShopId = "assay";
            Assert.AreEqual("2 1", Order(Board(trade, TacSimTradeView.Wanted)), "the shop itself has all of them");
        }

        [Test]
        public void TheHeadSaysWhatTheLotIs()
        {
            string Head(TacSimTradeView view, int lot, bool max, bool byShop = true) => string.Join("|", TacSimSaleBoard.ColumnsOf(view, lot, max, byShop).Select(column => column.Head));
            Assert.AreEqual("For sale, by shop|Price|On offer|Lot of 25", Head(TacSimTradeView.ForSale, 25, false));
            Assert.AreEqual("For sale|Price|On offer|Lot, as much as fits", Head(TacSimTradeView.ForSale, 25, true, byShop: false));
            Assert.AreEqual("Wanted, by shop|Pays|Takes|Buyer|You hold|Lot, all that it takes", Head(TacSimTradeView.Wanted, 1, true));
            foreach (var view in new[] { TacSimTradeView.ForSale, TacSimTradeView.Wanted })
                Assert.AreEqual(1066f, TacSimSaleBoard.ColumnsOf(view, 1, false, true).Sum(column => column.Least));
        }

        /// <summary>A name of two lines makes the row higher, and fewer rows fit.</summary>
        [Test]
        public void ABuyerOfTheLaneAndALongGoodStandOnOneLine()
        {
            var columns = TacSimSaleBoard.ColumnsOf(TacSimTradeView.Wanted, 1, false, true);
            float Room(string head) => columns.First(column => column.Head == head).Least - 2f * TacSimKitTable.Side;
            foreach (string buyer in new[] { "Occator Water & Propellant", "Belt Carriers' Cooperative", "Freeport Exchange", "Freeport Works" })
                Assert.LessOrEqual(new FontFile("IBMPlexSans-Regular").Width(buyer, 13) + 1f, Room("Buyer"), buyer);
            Assert.LessOrEqual(new FontFile("IBMPlexSans-SemiBold").Width("counter-jamming pod, mark 1", 13) + 1f, Room("Wanted, by shop"));
        }
    }
}
