using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The purchase and the sale of the trade terminal: their words, their limits, what goes out, and how often.</summary>
    [TestFixture]
    public sealed class TacSimTradeActsTests
    {
        private static string Row(int id, string side = "ask", string good = "propellant", string label = "reaction mass", int qty = 5000, long minor = 4000, string more = "") =>
            $@"{{""id"":{id},""side"":""{side}"",""good"":""{good}"",""good_label"":""{label}"",""vendor_name"":""Occator Water & Propellant"",""funded"":true,""unit_price_minor"":{minor},""net_unit_minor"":{minor},""price_text"":""x"",""available_qty"":{qty}{more}}}";

        private static string Lot(string good, int qty, string unit = "t") => $@"{{""good"":""{good}"",""label"":""{good}"",""unit"":""{unit}"",""qty"":{qty},""movable_qty"":{qty}}}";

        /// <summary>At Ceres with 15,800 cr. The hold has room for 80 t, and the tank for 75 t.</summary>
        private static TacSimTradeAndShipState Port(string rows, string lots = "", string port = "ceres_port", string locker = null, long money = 1_580_000, int cargo = 20_000, bool charter = false, bool cleared = false)
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{""enabled"":true,""venue"":""ceres"",""port_name"":""Ceres Freeport"",""balance_minor"":{money},""next_after"":null,""listings"":[{rows}]{(locker == null ? "" : $@",""locker"":{locker}")},
                ""ship"":{(port == null ? "null" : $@"{{""hull_id"":""#412"",""docked"":true,""berth_state"":""docked"",""port"":""{port}"",""voyage"":{(cleared ? @"{""status"":""departing"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards""}" : "null")},""stowage"":{{""charter_locked"":{(charter ? "true" : "false")},
                ""cargo_kg"":{cargo},""cargo_limit_kg"":100000,""cargo_l"":10000,""cargo_limit_l"":120000,""tank_kg"":5000,""tank_limit_kg"":80000,""stores_days"":0,""stores_limit_days"":120,""items"":[{lots}],""supplies"":[]}}}}")}}}"));
            return trade;
        }

        private static string Reads(TacSimAct act) => string.Join(" | ", new[] { act.Label, act.Price, act.IsUnknown ? "?" : act.IsOn ? "on" : "off" }.Where(words => words != null));
        private static TacSimAct Buy(TacSimTradeAndShipState trade, int amount, int row = 0) => TacSimTradeActs.Buy(trade, trade.Listings[row], amount);

        // ---- What they say ------------------------------------------------------------------------------------

        [Test]
        public void APurchaseSaysWhatItBuysFromWhomAndForHowMuch()
        {
            var act = Buy(Port(Row(65)), 25);
            Assert.AreEqual(("#65:buy", "Buy 25", "1,000 cr", "+market/buy #65=25 go max=100000"), (act.Id, act.Label, act.Price, act.Command));
            Assert.AreEqual("buys 25 t of reaction mass from Occator Water & Propellant for 1,000 cr", act.Names);
            Assert.AreEqual("buys 2 × survey rover from Occator Water & Propellant for 80 cr", Buy(Port(Row(7, good: "survey_rover", label: "survey rover")), 2).Names);
            Assert.AreEqual("buys Dray from Occator Water & Propellant for 40 cr", Buy(Port(Row(8, good: "hull.dray", label: "Dray", qty: 1, more: @",""supply_kind"":""asset""")), 1).Names);
            Assert.AreEqual("Buy 40 | 1,600 cr | on", Reads(Buy(Port(Row(9, qty: 40, more: @",""is_exact_lot"":true")), 1)), "a lot that is sold whole");
        }

        private static readonly object[] Reasons =
        {
            new object[] { "Buy 75 | 3,000 cr | on", Row(1), 75, null },
            new object[] { "Room for 75 t | off", Row(1), 76, null },
            new object[] { "Hold full | off", Row(1, good: "metals", label: "metal concentrate"), 1, "full" },
            new object[] { "Room for 80 t | off", Row(1, good: "metals", label: "metal concentrate"), 81, null },
            new object[] { "Short 4,200 cr | 20,000 cr | off", Row(1, good: "strategic_ore", label: "strategic ore", minor: 80_000), 25, null },
            new object[] { "Sold out | off", Row(1, qty: 0), 1, null },
            new object[] { "Unknown | ?", Row(1, minor: 0), 1, null },
            new object[] { "Unknown | ?", Row(1).Replace(@",""available_qty"":5000", ""), 1, null },
            new object[] { "No locker | off", Row(1), 1, @"{""open"":false}" },
            new object[] { "Buy 5 | 200 cr | on", Row(1), 5, @"{""open"":true,""mass_kg"":3000}" },
            new object[] { "Room for 17 t | off", Row(1), 25, @"{""open"":true,""mass_kg"":3000}" },
            new object[] { "Locker full | off", Row(1), 1, @"{""open"":true,""mass_kg"":20000}" },
            new object[] { "Buy 5 | 200 cr | on", Row(1), 5, "null" },
            new object[] { "Buy 1 | 5,000 cr | on", Row(1, good: "hull.dray", label: "Dray", minor: 500_000, qty: 1, more: @",""supply_kind"":""asset"""), 1, @"{""open"":false}" },
        };

        [TestCaseSource(nameof(Reasons))]
        public void WhyAPurchaseIsOffStandsOnItsButton(string reads, string row, int amount, string at) =>
            Assert.AreEqual(reads, Reads(Buy(at == null ? Port(row) : at == "full" ? Port(row, cargo: 100_000) : Port(row, port: "stickney_port", locker: at == "null" ? null : at), amount)));

        [Test]
        public void ASaleSaysWhatThePlayerGets()
        {
            const string fittings = "industrial_parts";
            TacSimAct Sell(TacSimTradeAndShipState trade, int amount, bool all) => TacSimTradeActs.Sell(trade, trade.Listings[0], amount, all, "a:sell");
            string bid = Row(17, "bid", fittings, "yard fittings, crated", 60, 60_000, @",""reference_minor"":52000");
            var part = Sell(Port(bid, Lot(fittings, 20)), 5, false);
            Assert.AreEqual(("a:sell", "Sell 5", "+3,000 cr", "+market/sell 17=5", true, true, (string)null), (part.Id, part.Label, part.Price, part.Command, part.GoesOnce, part.IsIncome, part.Names));
            Assert.AreEqual("Sell all | +12,000 cr | on", Reads(Sell(Port(bid, Lot(fittings, 20)), 20, true)));
            Assert.AreEqual("+market/sell 17=all", Sell(Port(bid, Lot(fittings, 20)), 20, true).Command);
            Assert.AreEqual("Sell 12 | +7,200 cr | on", Reads(Sell(Port(bid.Replace("60}", "12}"), Lot(fittings, 20)), 12, true)), "the bid takes no more, and the line is =all");
            var chartered = Port(bid, Lot(fittings, 20), charter: true);
            Assert.AreEqual(TacSimTradeWords.Signed(chartered.NetOfSale(chartered.Listings[0], 20)), Sell(chartered, 20, true).Price);
            Assert.Less(chartered.NetOfSale(chartered.Listings[0], 20), 1_200_000L, "the Co-op takes its share");
            Assert.AreEqual("Unfunded | off", Reads(Sell(Port(bid.Replace(@"""funded"":true", @"""funded"":false"), Lot(fittings, 20)), 5, false)));
            Assert.AreEqual("No ship here | off", Reads(Sell(Port(bid, port: "stickney_port"), 5, false)));
            const string plant = "tacsim.part.plant.light_mk1";
            Assert.AreEqual(("Sell 1", "+market/sell 17=1"), (Sell(Port(Row(17, "bid", plant, "a plant"), Lot(plant, 4, "each")), 3, true) is var one ? one.Label : null, one.Command), "a part goes alone");
        }

        [Test]
        public void AShipThatIsClearedToLeaveNeitherLoadsNorSells()
        {
            const string fittings = "industrial_parts";
            string rows = string.Join(",", Row(65), Row(8, good: "hull.dray", label: "Dray", qty: 1, more: @",""supply_kind"":""asset"""), Row(17, "bid", fittings, "yard fittings", 60, 60_000));
            var trade = Port(rows, Lot(fittings, 20), cleared: true);
            Assert.AreEqual("Cleared to leave | off", Reads(Buy(trade, 5)));
            Assert.AreEqual("Buy 1 | 40 cr | on", Reads(Buy(trade, 1, 1)), "a hull passes by title");
            Assert.AreEqual("Cleared to leave | off", Reads(TacSimTradeActs.Sell(trade, trade.Listings[2], 20, true, "a:sell")));
            Assert.IsFalse(TacSimHoldSales.SellsNow(trade), "both views go by one rule");
            // Another ship of the player says nothing of the locker here.
            Assert.AreEqual("Buy 5 | 200 cr | on", Reads(Buy(Port(rows, port: "stickney_port", locker: @"{""open"":true,""mass_kg"":3000}", cleared: true), 5)));
        }

        [Test]
        public void MaxIsWhatIsThereAndHasRoomAndIsPaidFor_AndNeverNothing()
        {
            int Most(TacSimTradeAndShipState trade) => TacSimTradeActs.Most(trade, trade.Listings[0]);
            Assert.AreEqual(75, Most(Port(Row(1))), "the tank");
            Assert.AreEqual(12, Most(Port(Row(1, qty: 12))), "what is there");
            Assert.AreEqual(19, Most(Port(Row(1, good: "strategic_ore", minor: 80_000))), "the money");
            Assert.AreEqual(1, Most(Port(Row(1), money: 0)));
            Assert.AreEqual(17, Most(Port(Row(1), port: "stickney_port", locker: @"{""open"":true,""mass_kg"":3000}")), "the locker");
            Assert.AreEqual(40, Most(Port(Row(1, qty: 40, minor: 900_000, more: @",""is_exact_lot"":true"))), "sold whole");
            Assert.AreEqual(20, Most(Port(Row(1, "bid", "metals"), Lot("metals", 20))));
            Assert.AreEqual(12, Most(Port(Row(1, "bid", "metals", qty: 12), Lot("metals", 20))));
            Assert.AreEqual(1, Most(Port(Row(1, "bid", "metals"))));
        }

        // ---- What is one trade --------------------------------------------------------------------------------

        [TestCase("+market/sell 17=all", "+market/sell 17", 17)]
        [TestCase("+market/sell 17=20", "+market/sell 17", 17)]
        [TestCase("+market/sell 17=20 from=3", "+market/sell 17", 17)]
        [TestCase("+market/buy #65=5 go max=20000", "+market/buy #65", 65)]
        [TestCase("+market/accept 30=5", "+market/accept 30=5", 0)]
        [TestCase("", "", 0)]
        public void ATradeGoesByItsListing(string line, string trade, int id) => Assert.AreEqual((trade, (ulong)id), (TacSimTradeActs.ListingOf(line), TacSimTradeActs.NumberOf(line)));

        [Test]
        public void TheSameLotIsOneSaleInWhateverAmount_AndTwoOffersAreTwoPurchases()
        {
            var sent = new TacSimSentTrades();
            var board = new PortSectionView(PortSectionState.Data, JsonNode.Parse("[]"), JsonNode.Parse("{}"));
            sent.Send("+market/sell 17=20\n+market/buy #65=5 go max=20000", board);
            Assert.IsTrue(sent.IsSent("+market/sell 17=all", board));
            Assert.IsTrue(sent.IsSent("+market/buy #65=9 go max=36000", board));
            Assert.IsTrue(sent.IsSent("+market/buy #66=1 go max=4000\n+market/sell 17=1", board), "one of its lines is enough");
            Assert.IsFalse(sent.IsSent("+market/buy #66=5 go max=20000", board));
            Assert.IsFalse(sent.IsSent("+market/buy #17=5 go max=20000", board), "a purchase is no sale");
            Assert.IsFalse(sent.IsSent("+market/sell 1=all", board));
            Assert.IsFalse(sent.IsOut("+market/buy #65=9 go max=36000", board), "supplies wait in a queue, and go by the whole command");
        }

        // ---- What stays aboard, and the trip ------------------------------------------------------------------

        [Test]
        public void SellAllLeavesAboardWhatIsSoldByItself_AndWhatAQuestWants()
        {
            var trade = Port(string.Empty, string.Join(",", Lot("metals", 20), Lot("survey_rover", 1, "each"), Lot("tacsim.part.plant.light_mk1", 2, "each"), Lot("ammo_ap_30", 400, "round"), Lot("tacsim.hull_kit.tv_tender", 1, "each"), Lot("metal_ore", 9)));
            string Of(params string[] quests) => string.Join("|", TacSimHoldStays.Of(trade, quests).Select(one => $"{one.Lot.GoodId}: {one.Why}"));
            const string alone = "survey_rover: a find is sold by itself|tacsim.part.plant.light_mk1: sold one at a time|ammo_ap_30: munitions are sold by themselves|tacsim.hull_kit.tv_tender: a kit is sold by itself";
            Assert.AreEqual(alone, Of());
            Assert.AreEqual($"metals: for the quest|{alone}", Of("metals"));
            CollectionAssert.IsEmpty(TacSimHoldStays.Of(null, null));
        }
    }

    public sealed partial class TacSimPortFeedTests
    {
        /// <summary>What the desk of a view does: the second press sends in its own frame, with the number of the act.</summary>
        private TacSimKitDesk DeskOfAView => new TacSimKitDesk(_coord.Hud.SendTrade, () => _coord.Hud.WhyNothingGoes, () => _coord.Hud.Terminal.IsSeen);

        private static string BuyLine(int id, int amount, long minor) => $"+market/buy #{id}={amount} go max={minor}";

        [Test]
        public void TwoPurchasesOfOnePressGoOutInTurn_AndAreNotedOnce()
        {
            HasOnePageOfTheBoard();
            OpenTrade(TradeTerminalTab.Exchange);
            string lines = $"{BuyLine(65, 1, 4000)}\n{BuyLine(68, 1, 1000)}";
            var act = new TacSimAct { Id = "trip:top-up", Label = "Top up", Command = lines, Names = "buys both" };
            var desk = DeskOfAView;
            desk.Press(act);
            CollectionAssert.IsEmpty(_sent);
            desk.Press(act);
            Follow();
            CollectionAssert.AreEqual(new[] { BuyLine(65, 1, 4000) }, _sent);
            Assert.IsTrue(_coord.Hud.BatchQueue.Goes(lines) && _coord.Hud.BatchQueue.Goes(BuyLine(68, 1, 1000)));
            Assert.IsFalse(_coord.Hud.BatchQueue.Goes(BuyLine(68, 2, 2000)));
            // Nothing else goes meanwhile, and only what was sent says so.
            _coord.Hud.SendTrade(BuyLine(63, 1, 20000));
            Assert.AreEqual(1, _sent.Count);
            Assert.AreEqual((true, false), (Trade.IsSent(BuyLine(68, 9, 9000)), Trade.IsSent(BuyLine(63, 1, 20000))));
            Assert.AreEqual((true, true), (Trade.IsTradeOut(BuyLine(68, 9, 9000)), Trade.IsTradeOut(BuyLine(63, 1, 20000))));
            var other = TacSimTradeActs.Buy(Trade, Trade.Listings.Find(row => row.ListingId == 63), 1);
            Assert.AreEqual(("Buy 1", false, false), (other.Label, other.IsOut, other.IsOn), "it is off, and does not read as sent");
            Assert.IsTrue(TacSimTradeActs.Buy(Trade, Trade.Listings.Find(row => row.ListingId == 65), 3).IsOut);

            Settles(200);
            Follow();
            CollectionAssert.AreEqual(new[] { BuyLine(65, 1, 4000), BuyLine(68, 1, 1000) }, _sent);
            Settles(201);
            Follow();
            Follow();
            Assert.IsFalse(_coord.Hud.BatchQueue.IsInFlight);
            Assert.AreEqual(2, _sent.Count);
            Assert.IsFalse(Trade.IsTradeOut(BuyLine(63, 1, 20000)));
        }

        [Test]
        public void ALotThatIsPartlySoldIsNotSoldAgainByAnotherWindow_UntilTheBoardWasRead()
        {
            OpenTrade(TradeTerminalTab.Exchange);
            _coord.Hud.SendTrade("+market/sell 18=1");
            _coord.Hud.SendTrade("+market/sell 18=all");
            CollectionAssert.AreEqual(new[] { "+market/sell 18=1" }, _sent);
            _server.Pass(AnsweredMs);
            _coord.Hud.SendTrade("+market/sell 18=all");
            CollectionAssert.AreEqual(new[] { "+market/sell 18=1", "+market/sell 18=all" }, _sent);
        }

        [Test]
        public void MoreFuelCanBeBoughtBehindTheFirst()
        {
            OpenTrade(TradeTerminalTab.Exchange);
            _coord.Hud.SendTrade(BuyLine(65, 1, 4000));
            Assert.IsTrue(Trade.AreSuppliesOut(BuyLine(65, 1, 4000)));
            Assert.IsFalse(Trade.AreSuppliesOut(BuyLine(65, 9, 36000)), "the cargo window buys them in a queue");
        }

        [Test]
        public void WhatTheServerSaysAgainstATradeBelongsToItsRow_UntilTheNextPress()
        {
            OpenTrade(TradeTerminalTab.Exchange);
            var refusals = _coord.Hud.Exchange.Refusals;
            void Refuses(string words)
            {
                _server.Deliver("sys", $@"[{{""text"":{JsonNode.FromString(words).ToJson()},""tag"":""error""}}]");
                _server.Pass(0);
            }
            var desk = DeskOfAView;
            TacSimAct Sells(int id) => new TacSimAct { Id = $"#{id}:sell", Label = "Sell 1", Command = $"+market/sell {id}=1", GoesOnce = true };
            Refuses("Nobody asked.");
            Assert.IsNull(refusals.Last);

            desk.Press(Sells(18));
            Say("A word that is no refusal.");
            _server.Pass(0);
            Assert.IsNull(refusals.Last);
            Refuses("That offer is no longer open.");
            Refuses("A second one.");
            Assert.AreEqual(("#18:sell", "That offer is no longer open."), refusals.Last);
            Assert.AreEqual(("That offer is no longer open.", (string)null), (refusals.Of("#18:sell"), refusals.Of("#63:buy")));
            desk.Press(new TacSimAct { Id = "x", Label = "x", Local = () => { } });
            Assert.IsNull(refusals.Last, "the player goes on");

            // The first one was answered, so the next line is about the second. While two are on their way nobody knows, and a third changes nothing.
            desk.Press(Sells(17));
            Refuses("Nor that one.");
            Assert.AreEqual(("#17:sell", "Nor that one."), refusals.Last);
            _server.Pass(AnsweredMs);
            foreach (int id in new[] { 18, 17, 16 })
            {
                desk = DeskOfAView;
                desk.Press(Sells(id));
                Assert.AreEqual($"+market/sell {id}=1", _sent.Last());
            }
            Refuses("That offer is no longer open.");
            Assert.IsNull(refusals.Last);
            // The cargo window sells as well.
            _server.Pass(AnsweredMs);
            _server.Client.SendLine("+market/sell 15=1");
            Trade.NoteTradeSent("+market/sell 15=1");
            desk = DeskOfAView;
            desk.Press(Sells(17));
            Assert.AreEqual("+market/sell 17=1", _sent.Last());
            Refuses("That offer is no longer open.");
            Assert.IsNull(refusals.Last);

            // Another command went out, so nobody knows what the line is about.
            _server.Pass(AnsweredMs);
            desk = DeskOfAView;
            desk.Press(Sells(17));
            Assert.AreEqual("+market/sell 17=1", _sent.Last());
            _server.Client.SendLine("look");
            Refuses("You see nothing.");
            Assert.IsNull(refusals.Last);

            _server.Pass(AnsweredMs);
            desk.Press(Sells(16));
            Refuses("No.");
            Assert.IsNotNull(refusals.Last);
            _coord.Hud.Exchange.Pick(TacSimTradeView.Wanted);
            Assert.IsNull(refusals.Last, "another view");
        }

        [Test]
        public void ATripIsThatOfThePlayer_AndElseThatOfTheQuest_AndNeverAPortByItself()
        {
            HasOnePageOfTheBoard();
            HasEmptyTanks();
            OpenTrade(TradeTerminalTab.Exchange);
            ReadChart();
            Follow();
            Assert.IsNull(TacSimTradeTrip.Of(_coord.Hud), "nobody picked one");
            Trade.PickTrip("ceres");
            Assert.IsNull(TacSimTradeTrip.Of(_coord.Hud), "she lies there");
            Trade.PickTrip("stickney");
            TacSimTradeTrip.Of(_coord.Hud);
            Follow();
            var trip = TacSimTradeTrip.Of(_coord.Hud);
            Assert.AreEqual(("stickney", "Stickney Yards"), (trip.Port, trip.Name));
            Assert.AreEqual("Top up for Stickney Yards", trip.TopUp.Label);
            Assert.AreEqual((2, true, false), (trip.TopUp.Command.Split('\n').Length, trip.TopUp.Names.StartsWith("buys "), trip.TopUp.IsOut));
            Assert.AreEqual(TacSimKitWords.Credits(trip.CostMinor), trip.TopUp.Price);
            _coord.Hud.BatchQueue.Enqueue(trip.TopUp.Command.Split('\n'), _ => { });
            Assert.IsTrue(TacSimTradeTrip.Of(_coord.Hud).TopUp.IsOut, "its run goes, also when no board was there to note it on");
            _coord.Hud.BatchQueue.Stop(null);
            Assert.IsFalse(TacSimTradeTrip.Of(_coord.Hud).TopUp.IsOut);
            var desk = DeskOfAView;
            desk.Press(trip.TopUp);
            desk.Press(trip.TopUp);
            Follow();
            Assert.AreEqual(1, _sent.Count);
            Assert.IsTrue(TacSimTradeTrip.Of(_coord.Hud).TopUp.IsOut);
        }
    }
}
