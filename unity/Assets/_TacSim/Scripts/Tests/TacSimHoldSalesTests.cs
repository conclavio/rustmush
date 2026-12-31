using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>What is aboard, what it brings here after the Co-op's share, who else buys it, and what the sale of the whole hold leaves aboard.</summary>
    [TestFixture]
    internal sealed class TacSimHoldSalesTests
    {
        private static readonly Dictionary<string, (TacSimHoldNote Note, string Port)> None = new Dictionary<string, (TacSimHoldNote Note, string Port)>();

        /// <summary>The recorded ship is on a charter at Ceres.</summary>
        private static JsonNode Frame(params JsonNode[] lots)
        {
            var trade = RecordedPortServer.Sample("port_trade.json");
            FullHoldFeed.Load(trade, 200, lots);
            return trade;
        }

        private static TacSimTradeAndShipState Trade(JsonNode frame)
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(frame);
            return trade;
        }

        private static List<TacSimHoldRow> Rows(JsonNode frame, Dictionary<string, (TacSimHoldNote Note, string Port)> wants = null) => TacSimHoldSales.Of(Trade(frame), wants);

        private static TacSimQuestJournal Journal(JsonNode quests, Action<TacSimQuestJournal> check)
        {
            var root = new UnityEngine.GameObject("Quests");
            try
            {
                var journal = root.AddComponent<TacSimQuestJournal>();
                typeof(TacSimQuestJournal).GetProperty(nameof(TacSimQuestJournal.LatestPanel)).SetValue(journal, MushProtocol.ParseQuestsPanel(quests));
                check(journal);
                return journal;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // ---- What a sale brings -------------------------------------------------------------------------------

        [Test]
        public void TheHoldOfTheBoardSaysWhatThePlayerGets_AndWhatTheyGain()
        {
            var rows = Rows(Frame(FullHoldFeed.FourLots()));
            CollectionAssert.AreEqual(new[] { "yard fittings, crated", "water ice", "carbon ore, run-of-mine", "metal concentrate" }, rows.Select(row => row.Name), "the order of the server");
            // Of the 80 cr over the price of the program the Co-op takes a quarter. The board of the design had left that out.
            Assert.AreEqual((1_160_000L, (long?)120_000L, true), (rows[0].NetMinor, rows[0].GainMinor, rows[0].IsAbout));
            Assert.AreEqual((97_000L, (long?)-3_000L), (rows[1].NetMinor, rows[1].GainMinor));
            // The cost is not known, so neither is a gain. What it brings is.
            Assert.AreEqual((90_000L, (long?)null, "not known"), (rows[2].NetMinor, rows[2].GainMinor, rows[2].CostWords));
            Assert.AreEqual((true, false, false), (rows[3].Bid == null, rows[3].Sells, rows[3].InSellAll));
            Assert.AreEqual(1_160_000L + 97_000L + 90_000L, TacSimHoldSales.NetOf(rows.Where(row => row.InSellAll)));
        }

        /// <summary>The four goods whose price in the program of the Co-op is not that of the table. The lot aboard names the one of the table.</summary>
        [TestCase("industrial_parts", 20, 52_000, 60_000, 0, 1_160_000, 120_000)]
        [TestCase("industrial_parts", 20, 52_000, 60_000, 300, 1_152_000, 112_000)]
        [TestCase("structural_alloys", 40, 45_000, 52_000, 0, 2_010_000, 210_000)]
        [TestCase("structural_alloys", 7, 45_000, 52_000, 0, 351_700, 36_700, Description = "3,517.50 cr: the half credit is a guess")]
        [TestCase("strategic_ore", 12, 80_000, 70_000, 0, 840_000, -120_000)]
        [TestCase("carbon_ore", 18, 5_000, 5_500, 0, 99_000, 9_000)]
        public void TheShareOfTheCoopComesOff(string good, int quantity, long cost, long price, int share, long gets, long gains)
        {
            var trade = Trade(Frame(FullHoldFeed.Held(good, quantity, cost, FullHoldFeed.Bid(5, price, 500))));
            if (share > 0) CharterFeed.Give(trade, charter: $@"{{""share_permille"":{share}}}");
            var row = TacSimHoldSales.Of(trade, None).Single();
            Assert.AreEqual((gets, (long?)gains), (row.NetMinor, row.GainMinor));
            Assert.AreEqual(TacSimTradeWords.Signed(row.NetMinor), TacSimTradeActs.Sell(trade, row.Bid, quantity, all: true, "x").Price, "the one figure of every window");
        }

        [Test]
        public void WithoutACharterNothingIsAGuess_AndWhatThePortTakesIs()
        {
            JsonNode Of(string bid)
            {
                var frame = Frame(FullHoldFeed.Held("metals", 30, 20_000, bid));
                frame["ship"]["stowage"]["charter_locked"] = JsonNode.FromBool(false);
                return frame;
            }
            var row = Rows(Of(FullHoldFeed.Bid(5, 28_000, 60))).Single();
            Assert.AreEqual((840_000L, false), (row.NetMinor, row.IsAbout));
            // 8,092.80 cr as the counter of a talk says it: about, and in whole credits.
            row = Rows(Of(FullHoldFeed.Bid(5, 28_100, 60, netMinor: 26_976))).Single();
            Assert.AreEqual((809_200L, true, (long?)209_200L), (row.NetMinor, row.IsAbout, row.GainMinor));
        }

        // ---- What can be sold of a lot ------------------------------------------------------------------------

        [Test]
        public void EachLotSaysWhatCanBeSoldOfIt()
        {
            string Of(string good) => Rows(Frame(FullHoldFeed.TwelveLots())).Single(row => row.Good == good) is { } row
                ? $"{row.Takes}/{row.Free}/{row.GoingOut}/{row.Aboard}{(row.IsPart ? " part" : "")}{(row.IsFind ? " find" : "")}{(row.IsSealed ? " sealed" : "")}{(row.IsSold ? " sold" : "")}{(row.BlockedText != null ? " blocked" : "")}{(row.Waits ? " waits" : "")}" : null;
            Assert.AreEqual("15/15/5/20", Of("industrial_parts"), "5 t are sold already");
            Assert.AreEqual("0/35/0/35", Of("metals"), "nobody here buys it");
            Assert.AreEqual("24/51/0/51", Of("metal_ore"), "the bid takes 24 t");
            Assert.AreEqual("12/12/0/12 blocked", Of("structural_alloys"));
            Assert.AreEqual("9/9/0/9 blocked waits", Of("strategic_ore"));
            Assert.AreEqual("6/6/0/10", Of("volatiles"), "4 t are not loose");
            Assert.AreEqual("1/1/0/2 part", Of("tacsim.part.weapon.autocannon_30"), "a part goes alone");
            Assert.AreEqual("1/1/0/1 find", Of("survey_rover"));
            Assert.AreEqual("0/0/0/10 sealed", Of("star_iron_ore"));
            Assert.AreEqual("0/0/8/8 sold", Of("boot_clay_ore"));
        }

        [Test]
        public void APartOfWhichTheLastIsHandedOverIsSold()
        {
            TacSimHoldRow Of(int quantity, int goingOut) => Rows(Frame(FullHoldFeed.Held("tacsim.part.weapon.autocannon_30", quantity, null, FullHoldFeed.Bid(7, 420_000, 1), goingOut: goingOut))).Single();
            Assert.AreEqual((1, false), (Of(2, 1).Takes, Of(2, 1).IsSold));
            Assert.AreEqual((0, true, false), (Of(1, 1).Takes, Of(1, 1).IsSold, Of(1, 1).Sells));
        }

        [Test]
        public void FuelAndStoresAreNoCargo_AndAGoodWithoutANameHasNoCode()
        {
            var unknown = FullHoldFeed.Lot("tacsim.part.weapon.never_seen", "tacsim.part.weapon.never_seen", 1, "unknown", "null");
            var rows = Rows(Frame(FullHoldFeed.Held("propellant", 5, 4_000), FullHoldFeed.Held("provisions", 5, 1_000), unknown));
            Assert.AreEqual("unknown good", rows.Single().Name);
        }

        // ---- The sale of all of it ----------------------------------------------------------------------------

        private static Dictionary<string, (TacSimHoldNote Note, string Port)> Wants => new Dictionary<string, (TacSimHoldNote Note, string Port)>
        {
            ["metals"] = (TacSimHoldNote.SellThere, "stickney"), ["metal_ore"] = (TacSimHoldNote.TheWorksNeedsIt, "ceres"), ["carbon_ore"] = (TacSimHoldNote.SellsHere, "ceres"),
        };

        [Test]
        public void TheSaleOfAllLeavesAboardWhatAQuestWants_AndPartsFindsAndMunitions()
        {
            var lots = FullHoldFeed.TwelveLots().Append(FullHoldFeed.Held("ammo_ap_30", 500, 1_200, FullHoldFeed.Bid(40, 1_300, 5_000))).ToArray();
            string[] Goes(Dictionary<string, (TacSimHoldNote Note, string Port)> wants) => Rows(Frame(lots), wants).Where(row => row.InSellAll).Select(row => row.Good).ToArray();
            CollectionAssert.AreEqual(new[] { "industrial_parts", "carbon_ore", "strategic_ore", "volatiles" }, Goes(Wants), "what waits goes along, and what the server does not take stays");
            CollectionAssert.AreEqual(new[] { "industrial_parts", "metal_ore", "carbon_ore", "strategic_ore", "volatiles" }, Goes(null), "without a quest the ore goes too");
            // Metals that sell here are kept as well while a quest wants them elsewhere.
            var metals = FullHoldFeed.Held("metals", 35, 20_000, FullHoldFeed.Bid(6, 21_000, 60));
            Assert.IsFalse(Rows(Frame(metals), Wants).Single().InSellAll);
            Assert.IsTrue(Rows(Frame(metals), None).Single().InSellAll);
        }

        [Test]
        public void AnOlderServerNamesNoBidWithTheGoods_SoEachLotIsSoldByItself()
        {
            var lot = FullHoldFeed.Held("industrial_parts", 20, 52_000);
            lot.RemoveKey("bid_here");
            var row = Rows(Frame(lot)).Single();
            Assert.AreEqual((18UL, 20, true, false), (row.Bid.ListingId, row.Takes, row.Sells, row.InSellAll), "the bid of the board");
        }

        [Test]
        public void TheWordsBeforeTheSaleNameWhatGoes_WhatItBrings_AndWhatStays()
        {
            Assert.AreEqual("sells 20 t of yard fittings, 10 t of water ice and 18 t of carbon ore here. You get about 13,470 cr. The metal concentrate stays aboard.", TacSimHoldSales.Deed(Rows(Frame(FullHoldFeed.FourLots()))));
            Assert.AreEqual("sells 15 t of yard fittings, 18 t of carbon ore, 9 t of strategic ore and 6 t of water ice here. You get about 15,582 cr. " +
                "The metal concentrate, metal ore, structural alloy stock, 30 mm autocannon mount, lost survey rover, star iron and anti-armor missiles stay aboard.", TacSimHoldSales.Deed(Rows(Frame(FullHoldFeed.TwelveLots()), Wants)));
            var frame = Frame(FullHoldFeed.Held("metal_ore", 51, 0, FullHoldFeed.Bid(1, 7_000, 24), source: "mined"), FullHoldFeed.Held("relay_blank", 2, null, FullHoldFeed.Bid(2, 10_000, 4)));
            frame["ship"]["stowage"]["charter_locked"] = JsonNode.FromBool(false);
            Assert.AreEqual("sells 24 t of metal ore and 2 × relay blanks here. You get 1,880 cr. A buyer that takes more by then gets more, and the rest stays aboard.", TacSimHoldSales.Deed(Rows(frame)));
        }

        [Test]
        public void WhatStaysIsTheSameForTheCallout()
        {
            var trade = Trade(Frame(FullHoldFeed.TwelveLots()));
            CollectionAssert.AreEquivalent(new[] { "metals", "metal_ore" }, TacSimHoldStays.KeptOf(Wants, trade), "what the quest sells here is not kept");
            CollectionAssert.AreEqual(new[] { "metal concentrate: for the quest", "metal ore, run-of-mine: for the quest", "30 mm autocannon mount: sold one at a time", "lost survey rover: a find is sold by itself", "anti-armor missiles, canistered: munitions are sold by themselves" },
                TacSimHoldStays.Of(trade, TacSimHoldStays.KeptOf(Wants, trade)).Select(one => $"{one.Lot.Label}: {one.Why}"));
            // The server says the class of a good that this build has never seen.
            var kit = FullHoldFeed.Lot("tacsim.hull_kit.new", "a new kit", 1, "unknown", "null");
            kit["category"] = JsonNode.FromString("kit");
            Assert.AreEqual("a kit is sold by itself", TacSimHoldStays.Of(Trade(Frame(kit)), null).Single().Why);
        }

        // ---- Who else buys it ---------------------------------------------------------------------------------

        private static string[] Buyers(TacSimTradeAndShipState trade, string good) => TacSimHoldSales.Of(trade, None).Single(row => row.Good == good).Elsewhere
            .Select(one => $"{one.Name} {one.PriceMinor / 100} {one.Takes}{(one.IsWhereTheShipLies ? " here" : "")}").ToArray();

        [Test]
        public void EveryOtherBuyerIsNamed_TheNearestFirst_AndNeverTheBestFirst()
        {
            var trade = Trade(Frame(FullHoldFeed.FourLots()));
            CollectionAssert.AreEqual(new[] { "Aitken 195 4100", "Stickney 200 3000", "Voltaire 190 900" }, Buyers(trade, "volatiles"), "by name while no flight is known");
            CollectionAssert.IsEmpty(Buyers(trade, "industrial_parts"), "this port is no other buyer");
            trade.ObserveSkyChart(TacSimSolarChartFrame.FromJson(JsonNode.Parse(@"{""chart"":{""vantage"":{""body"":""ceres"",""port"":""ceres""},""routes"":[
                {""to"":""Voltaire Anchorage"",""venue"":""deimos"",""legs"":[],""full"":{""burn_t"":50,""crew_days"":5,""total_s"":1000}},{""to"":""Stickney Yards"",""venue"":""stickney"",""legs"":[],""full"":{""burn_t"":50,""crew_days"":5,""total_s"":2000}}]}}")));
            CollectionAssert.AreEqual(new[] { "Voltaire 190 900", "Stickney 200 3000", "Aitken 195 4100" }, Buyers(trade, "volatiles"), "the flight that nobody knows stands last");
        }

        [Test]
        public void AboardThePortWhereSheLiesIsOneOfTheBuyers()
        {
            var frame = Frame(FullHoldFeed.FourLots());
            FullHoldFeed.StepAboard(frame);
            var trade = Trade(frame);
            CollectionAssert.AreEqual(new[] { "Ceres 600 5166 here" }, Buyers(trade, "industrial_parts"));
            CollectionAssert.AreEqual(new[] { "Ceres 50 120 here", "Ligeia 55 120", "Stickney 60 20" }, Buyers(trade, "carbon_ore"));
            CollectionAssert.IsEmpty(TacSimHoldSales.Of(trade, None).Where(row => row.Sells || row.InSellAll));
        }

        [Test]
        public void WithTheShipElsewhereOrClearedToLeaveNothingIsSold()
        {
            var frame = Frame(FullHoldFeed.FourLots());
            frame["ship"]["port"] = JsonNode.FromString("stickney_port");
            var trade = Trade(frame);
            CollectionAssert.IsEmpty(TacSimHoldSales.Of(trade, None).Where(row => row.Bid != null));
            CollectionAssert.AreEqual(new[] { "Stickney 60 20 here", "Ceres 50 120", "Ligeia 55 120" }, Buyers(trade, "carbon_ore"));
            frame = Frame(FullHoldFeed.FourLots());
            frame["ship"]["voyage"] = JsonNode.Parse(@"{""status"":""departing"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards""}");
            Assert.IsFalse(TacSimHoldSales.SellsNow(Trade(frame)));
            CollectionAssert.IsEmpty(TacSimHoldSales.Of(Trade(frame), None).Where(row => row.Sells));
        }

        // ---- What the quests want -----------------------------------------------------------------------------

        private static JsonNode Quests(params string[] objectives) => JsonNode.Parse($@"{{""schema"":1,""available"":[],""completed"":[],""active"":[{string.Join(",", objectives.Select((objective, at) =>
            $@"{{""key"":""q{at}"",""title"":""Quest {at}"",""checkpoints"":[{{""id"":""s"",""title"":""A step"",""instructions"":""Sell the metals"",""checked"":false,""live_ready"":false,{objective}}}]}}"))}]}}");

        private const string Haul = @"""objective"":{""kind"":""trade"",""origin"":""ceres"",""destination"":""stickney"",""commodity"":""metals"",""quantity"":60}";
        private const string Sale = @"""objective"":{""kind"":""market_sale"",""market"":""ceres"",""commodity"":""metals"",""quantity"":20}";
        private const string Works = @"""objective"":{""kind"":""works_order"",""market"":""ceres"",""recipe"":""structural_alloys"",""runs"":4}";

        private static string Progress(int have, int need, int pending, string stage) => $@",""progress"":{{""have"":{have},""need"":{need},""pending"":{pending},""stage"":""{stage}""}}";

        private static readonly object[] Steps =
        {
            new object[] { "metals SellThere stickney", Haul, "ceres" },
            new object[] { "metals SellThere stickney", Haul, "ceres_port" },
            new object[] { "metals SellThere stickney", Haul, null },
            new object[] { "metals SellsHere stickney", Haul, "stickney" },
            new object[] { "metals SellThere ceres", Sale, "stickney" },
            new object[] { "metals SellsHere ceres", Sale, "ceres" },
            new object[] { "metals TheWorksNeedsIt ceres", Works, "ceres" },
            new object[] { "metals TheWorksNeedsIt ceres", Works, "stickney" },
            // All of it is bought for the quest or on its way, and none of it is sold.
            new object[] { "metals SellThere stickney", Haul + Progress(40, 60, 20, "buy"), "ceres" },
            new object[] { "", Haul + Progress(40, 60, 20, "sell"), "ceres" },
            new object[] { "metals SellThere stickney", Haul + Progress(20, 60, 20, "sell"), "ceres" },
            // What lay aboard before the quest does not count, neither here nor where the quest sells it.
            new object[] { "", Haul + Progress(0, 60, 0, "buy"), "stickney" },
            new object[] { "metals SellsHere stickney", Haul + Progress(10, 60, 0, "buy"), "stickney" },
            new object[] { "", Haul + Progress(0, 60, 0, "buy"), "ceres" },
            // What was agreed is on its way aboard.
            new object[] { "metals SellThere stickney", Haul + Progress(0, 60, 20, "buy"), "ceres" },
            new object[] { "metals TheWorksNeedsIt ceres", Works + Progress(0, 4, 0, "order"), "ceres" },
            new object[] { "metals TheWorksNeedsIt ceres", Works + Progress(0, 4, 4, "supply"), "ceres" },
            new object[] { "metals TheWorksNeedsIt ceres", Works + Progress(0, 4, 2, "collect"), "ceres" },
            new object[] { "", Works + Progress(0, 4, 4, "working"), "ceres" },
            new object[] { "", Works + Progress(0, 4, 4, "collect"), "ceres" },
            new object[] { "", @"""objective"":{""kind"":""surface_mine"",""commodity"":""metals"",""quantity"":1}", "ceres" },
            new object[] { "", @"""objective"":{""kind"":""works_order"",""market"":""ceres"",""recipe"":""of_a_later_build"",""runs"":4}", "ceres" },
            new object[] { "", @"""objective"":null", "ceres" },
        };

        [TestCaseSource(nameof(Steps))]
        public void AStepSaysByItsFieldsWhatItWantsOfTheHold(string wants, string step, string here) => Journal(Quests(step), journal =>
            Assert.AreEqual(wants, string.Join("|", journal.CargoOfTheQuests(here).Select(one => $"{one.Key} {one.Value.Note} {one.Value.Port}"))));

        [Test]
        public void OfTwoQuestsTheOneThatKeepsItAboardCounts_AndWhatIsDoneWantsNothing()
        {
            foreach (var steps in new[] { new[] { Sale, Works, Haul }, new[] { Haul, Works, Sale } })
                Journal(Quests(steps), journal => Assert.AreEqual((TacSimHoldNote.SellThere, "stickney"), journal.CargoOfTheQuests("ceres")["metals"]));
            Journal(Quests(Sale, Works), journal => Assert.AreEqual(TacSimHoldNote.TheWorksNeedsIt, journal.CargoOfTheQuests("ceres")["metals"].Note));
            foreach (string done in new[] { "checked", "live_ready" })
            {
                var quests = Quests(Haul);
                quests["active"][0]["checkpoints"][0][done] = JsonNode.FromBool(true);
                Journal(quests, journal => CollectionAssert.IsEmpty(journal.CargoOfTheQuests("ceres")));
            }
        }

        [Test]
        public void TheOreOfAStepAtTheWorksIsKept() => Journal(FullHoldFeed.ThreeWants(), journal => CollectionAssert.AreEquivalent(
            new[] { "metals SellThere", "metal_ore TheWorksNeedsIt", "carbon_ore SellsHere" }, journal.CargoOfTheQuests("ceres").Select(one => $"{one.Key} {one.Value.Note}")));
    }
}
