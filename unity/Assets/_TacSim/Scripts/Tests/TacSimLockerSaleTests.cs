using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The sale out of the locker under Wanted: for which bids it stands, how much it is for, what it brings, and what goes out.</summary>
    [TestFixture]
    internal sealed class TacSimLockerSaleTests
    {
        private const ulong Bid = 18UL;
        private static JsonNode Trade(ScreenStage stage) => stage.Server.Frames["port.trade"];
        private static JsonNode Row(ScreenStage stage, ulong id = Bid) => Trade(stage)["listings"].AsArray().First(row => row.Long("id") == (long)id);
        private static JsonNode Lot(int tonnes, int going = 0, int? movable = null)
        {
            var lot = FullHoldFeed.Lot("industrial_parts", "yard fittings, crated", tonnes, "purchased", null);
            lot["handing_over_qty"] = JsonNode.FromLong(going);
            if (movable is { } free) lot["movable_qty"] = JsonNode.FromLong(free);
            return lot;
        }

        /// <summary>So much of the fittings aboard and so much in the locker, at Ceres, and #18 is the bid of a person at 100 cr, who takes 10.</summary>
        private static void Lies(ScreenStage stage, JsonNode aboard, JsonNode locker, string party = "person", bool charter = false)
        {
            FullHoldFeed.Load(Trade(stage), 100, aboard == null ? new JsonNode[0] : new[] { aboard });
            var stowage = Trade(stage)["ship"]["stowage"];
            stowage["charter_locked"] = JsonNode.FromBool(charter);
            stowage["stays_aboard"] = charter ? JsonNode.FromString(FullHoldFeed.StaysAboard) : JsonNode.Null;
            var box = Trade(stage)["locker"];
            box["open"] = JsonNode.FromBool(true);
            box["venue"] = JsonNode.FromString("ceres");
            box["vault_id"] = JsonNode.FromLong(77);
            box["items"] = JsonNode.NewArray();
            if (locker != null) box["items"].Add(locker);
            var row = Row(stage);
            row["party"] = JsonNode.FromString(party);
            row["is_personal"] = JsonNode.FromBool(party != "house");
            row["available_qty"] = row["wanted_qty"] = JsonNode.FromLong(10);
            row["unit_price_minor"] = JsonNode.FromLong(10_000);
            row["net_unit_minor"] = JsonNode.FromLong(9_800);
        }

        private static JsonNode Listed(long id, string side, string organization = null) => JsonNode.Parse(
            $@"{{""id"":{id},""side"":""{side}"",""good"":""industrial_parts"",""is_open"":true,""is_personal"":{(organization == null ? "true" : "false")},""organization_name"":{(organization == null ? "null" : $"\"{organization}\"")}}}");

        private static void Lists(ScreenStage stage, params JsonNode[] rows)
        {
            var list = stage.Server.Frames["port.finance"]["my_listings"]["rows"] = JsonNode.NewArray();
            foreach (var row in rows) list.Add(row);
        }

        private static readonly List<string> Sent = new List<string>();

        /// <summary>Wanted, with a lot of 25 and no quest.</summary>
        private static void With(Action<ScreenStage> before, Action<ScreenStage> check, int lot = 25)
        {
            using var stage = new ScreenStage(new ScreenPicture { Id = "sale", Before = before });
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            stage.Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{""schema"":1,""available"":[],""completed"":[],""active"":[]}")));
            stage.Hud.OpenTerminal(TradeTerminalTab.Exchange, view: TacSimTradeView.Wanted);
            if (lot == 0) stage.Hud.Exchange.SetMax();
            else stage.Hud.Exchange.SetLot(lot);
            stage.Pass(ScreenStage.SettleMs);
            Frame(stage);
            Sent.Clear();
            stage.Game.OnCommandDispatched += Sent.Add;
            check(stage);
        }

        private static void Frame(ScreenStage stage)
        {
            ((RectTransform)stage.Hud.Terminal.Root.transform.parent).sizeDelta = new Vector2(1600f, 900f);
            typeof(TacSimHudController).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(stage.Hud, null);
        }

        private static (string, bool) Hold(ScreenStage stage, ulong id = Bid) => SaleRig.Reads(stage.Hud, id);
        private static (string, bool) Locker(ScreenStage stage, ulong id = Bid) => SaleRig.Reads(stage.Hud, id, locker: true);
        private static readonly (string, bool) None = (null, false);

        [Test]
        public void WithTheShipHereAndNoneAboard_OneRowHasTheSale_AndTheBidItselfNone() => With(stage => Lies(stage, null, Lot(4)), stage =>
        {
            Assert.AreEqual(None, Hold(stage));
            StringAssert.Contains(" | 4 t | in your locker | ", SaleRig.Row(stage.Hud, Bid));
            Assert.AreEqual("from your locker | 4 t there | Sell 4 from the locker +392 cr", SaleRig.Row(stage.Hud, Bid, locker: true));
            CollectionAssert.AreEqual(new[] { Bid }, SaleRig.Ids(stage.Hud).Where(id => SaleRig.Row(stage.Hud, id, locker: true) != null), "no bid for another good has one");
            SaleRig.Press(stage.Hud, Bid, locker: true);
            CollectionAssert.AreEqual(new[] { "+market/sell 18=4 from=77" }, Sent.Where(TacSimTradeActs.IsTrade), "one press");
        });

        [Test]
        public void WithTheGoodInBoth_EachRowHasItsOwnAmount_AndBothAreOneTrade() => With(stage => Lies(stage, Lot(20), Lot(6)), stage =>
        {
            Assert.AreEqual((("Sell 10 +980 cr", true), ("Sell 6 from the locker +588 cr", true)), (Hold(stage), Locker(stage)));
            string inHold = TacSimSaleBoard.KeyOf(Bid), inLocker = TacSimSaleBoard.KeyOf(Bid, fromLocker: true);
            stage.Hud.Sale.SetAmount(inHold, 3);
            stage.Hud.Sale.SetAmount(inLocker, 2);
            Assert.AreEqual((("Sell 3 +294 cr", true), ("Sell 2 from the locker +196 cr", true)), (Hold(stage), Locker(stage)));
            stage.Hud.Sale.Type(inLocker);
            Assert.IsTrue(stage.Hud.Sale.Field.Root.IsChildOf(SaleRig.Amount(stage.Hud, Bid, locker: true).Root));
            stage.Hud.Sale.Field.Input.text = "50";
            Assert.AreEqual(("Sell 6 from the locker +588 cr", true), Locker(stage), "more than lies there is what lies there");
            Assert.AreEqual(("Sell 3 +294 cr", true), Hold(stage));
            SaleRig.Press(stage.Hud, Bid, locker: true);
            CollectionAssert.AreEqual(new[] { "+market/sell 18=6 from=77" }, Sent.Where(TacSimTradeActs.IsTrade));
            Assert.AreEqual((("Sent", false), ("Sent", false)), (Hold(stage), Locker(stage)));
        });

        [Test]
        public void TheLotOfAllTakesAllThatTheBidTakes() => With(stage => Lies(stage, null, Lot(4)), stage =>
        {
            SaleRig.Press(stage.Hud, Bid, locker: true);
            CollectionAssert.AreEqual(new[] { "+market/sell 18=all from=77" }, Sent.Where(TacSimTradeActs.IsTrade));
        }, lot: 0);

        [TestCase("house", false)]
        [TestCase("organization", true)]
        [TestCase("person", true)]
        public void AHouseOfThePortBuysOnlyOutOfAHold(string party, bool sells) => With(stage => Lies(stage, null, Lot(4), party), stage => Assert.AreEqual(sells, Locker(stage).Item1 != null));

        [TestCase(null)]
        [TestCase("Larkline")]
        public void AnOwnBidReadsYours_AndNothingIsSoldIntoIt(string organization) => With(stage =>
        {
            Lies(stage, Lot(20), Lot(4));
            Lists(stage, Listed((long)Bid, "bid", organization));
        }, stage =>
        {
            StringAssert.Contains(" | yours · ", SaleRig.Row(stage.Hud, Bid));
            Assert.AreEqual((None, None), (Hold(stage), Locker(stage)));
        });

        [Test]
        public void AnAskOfThePlayerWithThatNumberIsNoBid() => With(stage =>
        {
            Lies(stage, null, Lot(4));
            Lists(stage, Listed((long)Bid, "ask"));
        }, stage => Assert.IsTrue(Locker(stage).Item2));

        [Test]
        public void BeforeTheOwnListingsAreReadThereIsNoSaleOutOfTheLocker_AndWhenTheyFailThereIs()
        {
            var trade = new TacSimTradeAndShipState();
            bool? isOwn = null;
            With(stage => Lies(stage, null, Lot(4)), stage =>
            {
                TacSimKitTableRow[] Rows(bool? own) => TacSimSaleBoard.Of(stage.Hud.Trade, new TacSimSaleAsk { View = TacSimTradeView.Wanted, IsOwn = _ => own }).Rows.Where(row => row.Key.StartsWith("Listing_18")).ToArray();
                Assert.AreEqual((1, 2, 1), (Rows(isOwn).Length, Rows(false).Length, Rows(true).Length));
                StringAssert.DoesNotContain("yours", Rows(null)[0].Second);
            });
            With(stage =>
            {
                Lies(stage, null, Lot(4));
                stage.Server.Frames["port.finance"]["my_listings"] = JsonNode.Null;
            }, stage => Assert.IsTrue(Locker(stage).Item2, "the server answers it"));
        }

        [Test]
        public void TheOwnListingsAreAskedForOnlyUnderWantedAndByWhoHasGoodsHere()
        {
            int Asked(ScreenStage stage) => stage.Server.Asked.Count(ask => ask.Contains("my_listings"));
            With(stage => Lies(stage, null, Lot(4)), stage => Assert.AreEqual(1, Asked(stage), "once"));
            With(stage => Lies(stage, null, null), stage => Assert.AreEqual(0, Asked(stage), "nothing to sell"));
            With(stage => Lies(stage, null, Lot(4)), stage =>
            {
                stage.Hud.Exchange.Pick(TacSimTradeView.ForSale);
                stage.Pass(ScreenStage.SettleMs);
                stage.Server.Asked.Clear();
                stage.Server.Change("port.finance/my_listings");
                stage.Pass(ScreenStage.SettleMs);
                Assert.AreEqual(0, Asked(stage), "For sale does not need them");
            });
        }

        /// <summary>What is sold lies there until it is handed over. It is not offered twice.</summary>
        [TestCase(4, 4, null)]
        [TestCase(6, 4, "from your locker | 2 t there | 4 t going out | Sell 2 from the locker +196 cr")]
        [TestCase(6, 0, "from your locker | 6 t there | Sell 6 from the locker +588 cr")]
        public void WhatIsSoldAndStillLiesThereIsNotOffered(int there, int going, string reads) =>
            With(stage => Lies(stage, null, Lot(there, going)), stage => Assert.AreEqual(reads, SaleRig.Row(stage.Hud, Bid, locker: true)));

        [TestCase("funded")]
        [TestCase("available_qty")]
        public void ABidThatTakesNothingHasNone(string key) => With(stage =>
        {
            Lies(stage, null, Lot(4));
            Row(stage)[key] = key == "funded" ? JsonNode.FromBool(false) : JsonNode.FromLong(0);
        }, stage => Assert.AreEqual(None, Locker(stage)));

        /// <summary>The Co-op takes its share out of a chartered hold, and the same good out of the locker pays none.</summary>
        [Test]
        public void OnACharterTheSaleOutOfTheLockerHasNoShare() => With(stage =>
        {
            Lies(stage, Lot(20), Lot(10), charter: true);
            Row(stage)["unit_price_minor"] = JsonNode.FromLong(200_000);
            Row(stage)["net_unit_minor"] = JsonNode.FromLong(196_000);
        }, stage =>
        {
            Assert.Greater(stage.Hud.Trade.CharterSharePermille, 0);
            var bid = stage.Hud.Trade.Listings.Single(row => row.ListingId == Bid);
            Assert.Less(stage.Hud.Trade.NetOfSale(bid, 10), 1_960_000);
            Assert.AreEqual(("Sell 10 from the locker +19,600 cr", true), Locker(stage));
            Assert.AreNotEqual("Sell 10 +19,600 cr", Hold(stage).Item1);
        });

        [Test]
        public void WhileTheShipIsClearedToSail_TheLockerSells_AndTheHoldDoesNot() => With(stage =>
        {
            Lies(stage, Lot(20), Lot(4));
            Trade(stage)["ship"]["voyage"] = JsonNode.Parse(@"{""status"":""departing"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards""}");
        }, stage => Assert.AreEqual(((TacSimTradeActs.Cleared, false), ("Sell 4 from the locker +392 cr", true)), (Hold(stage), Locker(stage))));

        [Test]
        public void WithTheShipElsewhereTheBidItselfSellsOutOfTheLocker_AsBefore() => With(stage =>
        {
            Lies(stage, null, Lot(4));
            Trade(stage)["ship"]["port"] = JsonNode.FromString("stickney_port");
        }, stage => Assert.AreEqual((("Sell 4 +392 cr", true), None), (Hold(stage), Locker(stage))));

        [TestCase("open")]
        [TestCase("venue")]
        [TestCase("locker")]
        public void WithoutAnOpenLockerOfThisPortThereIsNone(string what) => With(stage =>
        {
            Lies(stage, null, Lot(4));
            if (what == "open") Trade(stage)["locker"]["open"] = JsonNode.FromBool(false);
            else if (what == "venue") Trade(stage)["locker"]["venue"] = JsonNode.FromString("stickney");
            else Trade(stage)["locker"] = JsonNode.Null;
        }, stage => Assert.AreEqual(None, Locker(stage)));

        [Test]
        public void ARefusalStandsUnderTheRowOfItsOwnAct() => With(stage => Lies(stage, Lot(20), Lot(4)), stage =>
        {
            SaleRig.Press(stage.Hud, Bid, locker: true);
            stage.Tell("sys", JsonNode.Parse(@"[{""text"":""That bid is your own."",""tag"":""error""}]"));
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.EndsWith(" | That bid is your own.", SaleRig.Row(stage.Hud, Bid, locker: true));
            StringAssert.DoesNotContain("your own", SaleRig.Row(stage.Hud, Bid));
        });

        [Test]
        public void APartGoesAlone_AndHasNoBox() => With(stage =>
        {
            Lies(stage, null, FullHoldFeed.Lot("tacsim.part.plant.light_mk1", "light plant", 3, "purchased", null));
            var row = Row(stage);
            row["good"] = JsonNode.FromString("tacsim.part.plant.light_mk1");
            row["good_label"] = JsonNode.FromString("light plant");
        }, stage =>
        {
            Assert.AreEqual("from your locker | 1 there | Sell 1 from the locker +98 cr", SaleRig.Row(stage.Hud, Bid, locker: true));
            Assert.IsNull(SaleRig.Amount(stage.Hud, Bid, locker: true) is { IsShown: true } box ? box : null);
            SaleRig.Press(stage.Hud, Bid, locker: true);
            CollectionAssert.AreEqual(new[] { "+market/sell 18=1 from=77" }, Sent.Where(TacSimTradeActs.IsTrade));
        }, lot: 0);

        /// <summary>The whole port lists the bids of such a shop in one line while nothing of them is aboard. One that the locker can serve stands there by itself.</summary>
        [Test]
        public void ABidThatTheWholePortFoldsStandsThereWhenTheLockerHasTheGood() => With(stage =>
        {
            Lies(stage, null, FullHoldFeed.Lot("star_iron_ore", "star iron", 3, "mined", null));
            foreach (var shop in Trade(stage)["shops"].AsArray().Where(shop => shop.Str("id") == "assay")) shop["own_list"] = JsonNode.FromBool(true);
            var row = Row(stage);
            row["good"] = JsonNode.FromString("star_iron_ore");
            row["good_label"] = JsonNode.FromString("star iron");
            row["shop"] = JsonNode.FromString("assay");
        }, stage =>
        {
            Assert.IsTrue(stage.Hud.Trade.IsFolded(stage.Hud.Trade.Listings.Single(row => row.ListingId == Bid)));
            Assert.AreEqual(("Sell 3 from the locker +294 cr", true), Locker(stage));
        });
    }
}
