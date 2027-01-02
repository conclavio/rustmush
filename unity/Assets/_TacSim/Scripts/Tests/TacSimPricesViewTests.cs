using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;
using static TacSim.Tests.PricesFrames;

namespace TacSim.Tests
{
    /// <summary>The page with the prices of one good: which good stands there, the figures, the chart and the book, the other ports, and what it says without an answer.</summary>
    [TestFixture]
    internal sealed class TacSimPricesViewTests
    {
        private static void With(Action<PricesStage, TacSimPricesView> check, Action<ScreenStage> before = null, string room = "exchange")
        {
            using var stage = new PricesStage(TacSimPricesSection.Prices, before, room);
            check(stage, stage.Prices);
        }

        private static string[] Rows(TacSimPricesView view) => view.List.Table.Shown.ToArray();
        private static JsonNode NoQuest => JsonNode.Parse(@"{""schema"":1,""active"":[],""available"":[],""completed"":[]}");

        // ---- Which good -------------------------------------------------------------------------------------------------

        [Test]
        public void TheGoodOfTheQuest_StandsThereFirst_AndThenTheLastOneOfTheSession() => With((stage, view) =>
        {
            Assert.AreEqual("reaction mass", view.Box.Shown);
            stage.Open(TacSimPricesSection.Prices, Alloy);
            Assert.AreEqual(AlloyLabel, view.Box.Shown);
            stage.Open(TacSimPricesSection.Yours);
            stage.Open(TacSimPricesSection.Prices);
            stage.Hud.CloseTradeTerminal();
            stage.Hud.OpenPrices();
            stage.Settle();
            Assert.AreEqual(AlloyLabel, view.Box.Shown);
            // Another port: the good stays, and the book is that of the other port.
            stage.Stage.Server.Frames["port.trade"] = Stickney(stage.Server);
            AtPort(Finance(stage.Server), false);
            stage.Server.Asked.Clear();
            // The board is read again by a hint, and it is that of another port now.
            stage.Server.Change("port.trade/listings", "port.trade/ship");
            stage.Settle();
            stage.Settle();
            CollectionAssert.IsSubsetOf(new[] { "market_history of structural_alloys", "order_depth" }, stage.Asked);
            Assert.AreEqual((AlloyLabel, "at Stickney Yards"), (view.Box.Shown, view.Line));
        });

        private static JsonNode Stickney(RecordedPortServer server) => Put(Trade(server).Clone(), ("venue", Text("stickney")), ("port_name", Text("Stickney Yards")));

        [Test]
        public void WithoutAQuest_TheFirstGoodByName_StandsThere() => With((stage, view) => Assert.AreEqual("105 mm HE rounds", view.Box.Shown), stage =>
        {
            AtCeres(stage.Server);
            stage.Server.Frames["tacsim.quests"] = NoQuest;
        });

        /// <summary>The book of all goods came with the first question, so a pick asks for the past prices of that one alone.</summary>
        [Test]
        public void APick_AsksForItsPastPricesAlone_AndTheBookIsThereAtOnce() => With((stage, view) =>
        {
            stage.Server.Asked.Clear();
            view.Box.Button.onClick.Invoke();
            StringAssert.Contains(AlloyLabel, view.Picker.Shown);
            view.Picker.Root.GetComponentsInChildren<Button>(true).First(button => button.name.StartsWith(TacSimPricesView.PickerName) && button.name.EndsWith(Alloy)).onClick.Invoke();
            CollectionAssert.Contains(view.Book.Shown, "450 cr | 6,989 t | a house");
            stage.Settle();
            CollectionAssert.AreEqual(new[] { "market_history of structural_alloys" }, stage.Asked);
            StringAssert.Contains("1 of 30 goods here", stage.Words);
            CollectionAssert.IsEmpty(stage.Server.Commands);
        });

        /// <summary>A ship that is for sale has a row in the book of the server, and is no good of this page.</summary>
        [Test]
        public void AShipThatIsForSale_IsNotAmongTheGoods() => With((stage, view) =>
        {
            stage.Open(TacSimPricesSection.Prices, Alloy);
            view.Box.Button.onClick.Invoke();
            StringAssert.DoesNotContain("unknown good", view.Picker.Shown);
            StringAssert.Contains("1 of 30 goods here", stage.Words);
            view.Pick("hull.tacsim.unit.dray");
            Assert.AreEqual(AlloyLabel, view.Box.Shown);
        }, stage =>
        {
            AtCeres(stage.Server);
            var depth = Finance(stage.Server)["order_depth"];
            depth["rows"].Add(Book("hull.tacsim.unit.dray", "hull.tacsim.unit.dray", List(), List(PricesFrames.Lot(45_000_000, 1)), List()));
            depth["total"] = Num(31);
        });

        // ---- The figures ------------------------------------------------------------------------------------------------

        private static string[] Figures(PricesStage stage)
        {
            var words = stage.Words.Split('\n').ToList();
            int from = words.IndexOf("A HOUSE ASKS");
            return words.GetRange(from, words.Count - from).ToArray();
        }

        [Test]
        public void TheFigures_AreThoseOfNow() => With((stage, view) =>
        {
            stage.Open(TacSimPricesSection.Prices, Alloy);
            CollectionAssert.AreEqual(new[] { "A HOUSE ASKS", "450 cr", "a tonne", "A HOUSE PAYS", "449 cr", "a tonne", "LAST SALE", "450 cr", "a tonne", "TRADED", "about 4,500 cr", "in 7 real days" }, Figures(stage));
            stage.Open(TacSimPricesSection.Prices, Ice);
            CollectionAssert.AreEqual(new[] { "A HOUSE ASKS", "no house sells it now", "A HOUSE PAYS", "200 cr", "a tonne", "LAST SALE", "no sale in 7 real days", "TRADED", "no sale in 7 real days" }, Figures(stage));
        });

        /// <summary>The words at the end of the lines are those of now too, whatever the last week was.</summary>
        [Test]
        public void TheLastWeekIsNotTheLatestPrice() => With((stage, view) =>
        {
            stage.Open(TacSimPricesSection.Prices, Alloy);
            CollectionAssert.IsSubsetOf(new[] { "asks 447", TacSimPriceWords.NoBuyer }, view.Chart.Says);
            CollectionAssert.DoesNotContain(view.Chart.Says, "asks 450");
            CollectionAssert.IsSubsetOf(new[] { "447 cr", TacSimPriceWords.NoBuyer }, Figures(stage));
        }, stage =>
        {
            Invent24Weeks(stage.Server);
            Put(Made(stage, Alloy), ("latest_ask_minor", Num(44_700)), ("latest_bid_minor", JsonNode.Null));
        });

        private static JsonNode Made(ScreenStage stage, string good) => RowOf(stage.Server, "market_history", good);

        /// <summary>A figure is of the houses alone. A player who sells it stands in the book all the same.</summary>
        [Test]
        public void NoHouseSellsIt_AndAPlayerDoes() => With((stage, view) =>
        {
            stage.Open(TacSimPricesSection.Prices, Ice);
            CollectionAssert.Contains(Figures(stage), "no house sells it now");
            CollectionAssert.Contains(view.Book.Shown, "90 cr | 12 t | a whole lot | a player");
            CollectionAssert.DoesNotContain(view.Book.Shown, TacSimPriceBook.NobodySells);
        }, stage =>
        {
            AtCeres(stage.Server);
            ScreenPictures.SetBook(stage.Server, Book(Ice, "water ice", List(), List(PricesFrames.Lot(9_000, 12)), List()));
            Trade(stage.Server)["listings"].AsArray().RemoveAll(row => row.Str("good") == Ice);
            Trade(stage.Server)["listings"].Add(Put(PricesFrames.Offer(91, "ask", Ice, "water ice", 12, 9_000, "person"), ("is_exact_lot", Yes(true))));
        });

        [TestCase(99L, 0L, "t", "99|less than 10 t in 7 real days")]
        [TestCase(99L, 0L, "case", "99|less than 10 cases in 7 real days")]
        [TestCase(99L, 0L, "each", "99|less than 10 pieces in 7 real days")]
        [TestCase(99L, 4_500L, "t", "99|about 4,500 cr")]
        [TestCase(null, 0L, "t", "no sale in 7 real days|no sale in 7 real days")]
        public void LittleTrade_IsNever0(long? last, long traded, string unit, string says)
        {
            var depth = RecordedPortServer.Object(("window_utc_secs", Num(604_800)));
            var (sale, sum, _) = TacSimPricesView.Traded(true, Book(Ice, "water ice", List(), List(), List(), last * 100L, traded * 100L), depth, unit);
            Assert.AreEqual(says, $"{sale.Figure?.Replace(" cr", string.Empty) ?? sale.Words}|{sum.Figure ?? sum.Words}");
        }

        [Test]
        public void WhatTheServerDidNotSay_IsUnknown()
        {
            var depth = RecordedPortServer.Object(("window_utc_secs", Num(604_800)));
            Assert.AreEqual((TacSimFeedWords.Unknown, TacSimFeedWords.Unknown), (TacSimPricesView.Traded(false, null, depth, "t").Last.Words, TacSimPricesView.Traded(false, null, depth, "t").Sum.Words), "the list was cut");
            Assert.AreEqual(TacSimFeedWords.Unknown, TacSimPricesView.Traded(true, JsonNode.NewObject(), depth, "t").Last.Words);
            Assert.AreEqual("no sale in 7 real days", TacSimPricesView.Traded(true, null, depth, "t").Last.Words, "nobody deals in it");
        }

        // ---- The list under them ----------------------------------------------------------------------------------------

        [Test]
        public void TheOtherPorts_StandByTheTimeOfTheFlight_AndThoseWithoutARouteByName() => With((stage, view) =>
        {
            stage.Open(TacSimPricesSection.Prices, Alloy);
            var rows = Rows(view).SkipWhile(row => !row.StartsWith("Other ports")).ToArray();
            StringAssert.StartsWith("Other ports, by flight time | from the free bulletin, ", rows[0]);
            CollectionAssert.AreEqual(new[]
            {
                "Aitken Highport | 4 h 36 min | (4.6 game days) | asks 400 cr | has 3,120 t | nobody buys it there", "Stickney Yards | 5 h 21 min | (5.4 game days) | asks 450 cr | has 6,995 t | pays 449 cr | takes 10 t",
                "Isidis Concession | no route from here | The bulletin has nothing on it.", "Ligeia Terminal | no route from here | nobody sells it there | pays 760 cr | takes 720 t", "Voltaire Anchorage | no route from here | nobody sells it there | pays 460 cr | takes 2,400 t",
            }, rows.Skip(1));
            Assert.IsFalse(view.List.Table.Shown.Any(row => row.StartsWith("Ceres Freeport")), "the book here says it");
        });

        [Test]
        public void WithoutAChartOfTheSky_TheyStandByName() => With((stage, view) =>
        {
            var rows = Rows(view).SkipWhile(row => !row.StartsWith("Other ports")).ToArray();
            StringAssert.StartsWith("Other ports, by name", rows[0]);
            CollectionAssert.AreEqual(rows.Skip(1).OrderBy(row => row, StringComparer.OrdinalIgnoreCase), rows.Skip(1));
            StringAssert.DoesNotContain("no route", string.Join("\n", rows), "nobody has said that there is none");
        }, stage =>
        {
            AtCeres(stage.Server);
            stage.Server.Frames.Remove("sky.chart");
        });

        [Test]
        public void TheOwnRows_CanBePaidAndWithdrawnHere_AndTheSentenceIsInSight() => With((stage, view) =>
        {
            stage.Open(TacSimPricesSection.Prices, Alloy);
            CollectionAssert.IsEmpty(stage.Press("order:6:pay"));
            Assert.IsTrue(view.List.Deed is { } deed && deed.Says.Contains("pays 450 cr for 1 t structural alloy stock. The goods go into the Salt Moth"));
            Assert.LessOrEqual(view.List.Deed.Value.Needs, stage.Hud.Prices.Host.Into.GetComponentsInChildren<RectTransform>().First(part => part.name == TacSimPricesView.ListName).sizeDelta.y + 0.5f);
            CollectionAssert.AreEqual(new[] { "+market/accept #6" }, stage.Press("order:6:pay"));
            // The row under the chart waits for the same list as that of `Yours`.
            stage.Open(TacSimPricesSection.Yours);
            stage.Open(TacSimPricesSection.Prices);
            Assert.AreEqual("yours:88:withdraw", stage.ButtonOf("yours:88:withdraw").Id);
        });

        /// <summary>The row of an act can be the last one in sight. Then the list brings the sentence of its second press up.</summary>
        [Test]
        public void TheSentenceOfTheLastRowInSight_IsBroughtUp() => With((stage, view) =>
        {
            stage.Open(TacSimPricesSection.Prices, Alloy);
            float high = stage.Hud.Prices.Host.Into.GetComponentsInChildren<RectTransform>().First(part => part.name == TacSimPricesView.ListName).sizeDelta.y;
            foreach (int id in Enumerable.Range(100, 8))
            {
                stage.Press($"yours:{id}:withdraw");
                Assert.LessOrEqual(view.List.Deed.Value.Needs, high + 0.5f, $"{id}");
            }
            Assert.Greater(view.List.Down, 0f);
        }, stage =>
        {
            AtCeres(stage.Server);
            Finance(stage.Server)["my_listings"] = Put(List(Enumerable.Range(100, 8).Select(id => Mine(stage.Server, id, "ask", Alloy, AlloyLabel, 20, 30_000)).ToArray()), ("open_listing_count", Num(8)), ("max_listings", Num(32)));
        });

        [Test]
        public void OnTheExchange_OpensItWithTheGood_AndSendsNothing() => With((stage, view) =>
        {
            stage.Open(TacSimPricesSection.Prices, Alloy);
            CollectionAssert.IsEmpty(stage.Press("prices:exchange"));
            Assert.AreEqual((TradeTerminalTab.Exchange, AlloyLabel), (stage.Hud.ActiveTradeTab, stage.Hud.Exchange.Search));
        });

        // ---- Away from a port -------------------------------------------------------------------------------------------

        private static void AtSea(ScreenStage stage)
        {
            NoMarket(stage.Server);
            stage.AtSea("port_fleet_under_way.json", "The Salt Moth is under way; a passage is planned at a berth.");
            stage.Server.Frames["tacsim.quests"] = NoQuest;
        }

        [Test]
        public void UnderWay_InANewSession_TheBulletinFillsThePage() => With((stage, view) =>
        {
            Assert.AreEqual("105 mm HE rounds", view.Box.Shown);
            CollectionAssert.AreEqual(new[] { TacSimPriceWords.NoneAway }, Rows(view).Take(1));
            Assert.AreEqual(6, Rows(view).SkipWhile(row => !row.StartsWith("Other ports, by name")).Skip(1).Count());
            StringAssert.Contains("goods in the bulletin", stage.Words);
            StringAssert.DoesNotContain("A HOUSE ASKS", stage.Words);
            Assert.IsNull(view.Chart, "no chart and no book");
            CollectionAssert.DoesNotContain(stage.Asked, "order_depth");
            Assert.IsFalse(stage.Asked.Any(ask => ask.StartsWith("market_history")));
            stage.Open(TacSimPricesSection.Prices, "metals");
            StringAssert.Contains("Stickney Yards | nobody sells it there | pays 280 cr | takes 2,142 t", string.Join("\n", Rows(view)));
            Assert.IsNull(view.Line);
        }, AtSea, "bridge");

        [Test]
        public void UnderWay_WithoutABulletin_ThePageSaysThat_AndIsNotEmpty() => With((stage, view) =>
        {
            StringAssert.Contains(TacSimPricesView.NoBulletinYet, stage.Words);
            WorksOrdersStage.Wait(TacSimPricesView.GivesUpAfter + 1f);
            // No frame is drawn in CI.
            view.Follow();
            StringAssert.Contains(TacSimPricesView.NoneKnown, stage.Words);
            StringAssert.Contains(TacSimKitList.TryAgain, stage.Words);
            Assert.IsFalse(view.Box.Button.interactable);
        }, stage =>
        {
            AtSea(stage);
            Trade(stage.Server)["market_bulletins"] = JsonNode.Null;
            Trade(stage.Server)["ship"]["stowage"]["items"] = JsonNode.NewArray();
        }, "bridge");

        // ---- Without an answer ------------------------------------------------------------------------------------------

        [Test]
        public void BeforeTheAnswer_OneListStandsOverThePage([Values] TacSimPricesSection section, [Values("Too many requests.", "Loading...")] string words)
        {
            using var stage = new PricesStage(section, then: server => (server.Refusal, server.Silent) = (words == "Loading..." ? null : words, words == "Loading..."));
            Assert.AreEqual(1, TacSimOnPage.Count(stage.Words, words), stage.Words);
            Assert.IsFalse(stage.Buttons.Any(button => button.Id.Contains(":") && !button.Id.StartsWith("call:") && !button.Id.StartsWith("trade:")), "no form and no row: " + string.Join(", ", stage.Buttons.Select(button => button.Id)));
            Assert.AreEqual(words == "Loading..." ? 0 : 1, TacSimOnPage.Count(stage.Words, TacSimKitList.TryAgain));
            if (words == "Loading...") return;
            // Once more, and it is there.
            stage.Server.Refusal = null;
            stage.Hud.Prices.Host.Into.GetComponentsInChildren<Button>().First(button => button.GetComponentInChildren<Text>()?.text == TacSimKitList.TryAgain).onClick.Invoke();
            stage.Settle();
            StringAssert.DoesNotContain(words, stage.Words);
        }

        /// <summary>The smaller half of the page says it in its own place, and the book stays.</summary>
        [Test]
        public void WithoutPastPrices_TheBookStays_AndTheChartSaysSo() => With((stage, view) =>
        {
            stage.Server.Refusal = "You ask too fast.";
            stage.Open(TacSimPricesSection.Prices, Alloy);
            StringAssert.Contains(TacSimPricesView.NoHistory, stage.Words);
            StringAssert.Contains("You ask too fast.", stage.Words);
            CollectionAssert.Contains(view.Book.Shown, "450 cr | 6,989 t | a house");
            stage.Server.Refusal = null;
            stage.Server.Asked.Clear();
            stage.Hud.Prices.Host.Into.GetComponentsInChildren<Button>().First(button => button.name == TacSimPagePen.LinkName).onClick.Invoke();
            stage.Settle();
            CollectionAssert.Contains(stage.Asked, "market_history of structural_alloys");
            CollectionAssert.Contains(view.Chart.Says, "asks 450");
        });

        [Test]
        public void AnOldAnswer_TakesTheActsAway_AndIsSaidOnce() => With((stage, view) =>
        {
            stage.Open(TacSimPricesSection.Prices, Alloy);
            Assert.IsTrue(stage.ButtonOf("yours:88:withdraw").Button.interactable);
            stage.Server.Refusal = "You ask too fast.";
            stage.Server.Change("port.finance/my_listings", "port.finance/my_orders", "port.finance/order_depth");
            stage.Settle();
            Assert.IsFalse(stage.ButtonOf("yours:88:withdraw").Button.interactable);
            Assert.IsFalse(stage.ButtonOf("order:6:pay").Button.interactable);
            Assert.AreEqual(1, TacSimOnPage.Count(stage.Words, "This may be out of date."), stage.Words);
        });

        [Test]
        public void NothingKept_IsSaid_AndTheBookStays() => With((stage, view) =>
        {
            stage.Open(TacSimPricesSection.Prices, Alloy);
            StringAssert.Contains(TacSimPriceWords.NotKept, stage.Words);
            CollectionAssert.Contains(view.Book.Shown, "450 cr | 6,989 t | a house");
        }, stage =>
        {
            AtCeres(stage.Server);
            Made(stage, Alloy)["periods"] = JsonNode.NewArray();
        });

        [Test]
        public void AnotherCharacter_FindsNothingOfTheLastOne() => With((stage, view) =>
        {
            stage.Open(TacSimPricesSection.Prices, Alloy);
            stage.Hud.Prices.Reset();
            stage.Hud.OpenPrices(TacSimPricesSection.Prices);
            stage.Settle();
            Assert.AreEqual("reaction mass", view.Box.Shown);
        });
    }
}
