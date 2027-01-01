using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;
using static TacSim.Tests.TacSimSpreadsTests;

namespace TacSim.Tests
{
    /// <summary>The view Spreads of the Exchange: its tools, its rows and their links, what a press sends, and what it says when something is missing.</summary>
    [TestFixture]
    internal sealed class TacSimSpreadsViewTests
    {
        private sealed class Desk : IDisposable
        {
            internal readonly GameObject Root = new GameObject("SpreadsRoot");
            internal readonly TacSimHudController Hud;
            internal readonly TacSimTradeAndShipState Trade = new TacSimTradeAndShipState();
            internal readonly List<string> Sent = new List<string>();
            internal int Charts, Refreshes;

            internal Desk(JsonNode frame = null, bool charted = true, bool planned = true)
            {
                Hud = Root.AddComponent<TacSimHudController>();
                Hud.BuildHud();
                Hud.ShowLoginOverlay(false);
                Hud.BindTradeState(Trade);
                Hud.OnCommandSubmitted += Sent.Add;
                Hud.OnSkyChartWanted += () => Charts++;
                Trade.ApplyPortTradeFeed(frame ?? Frame(Ship()));
                if (charted) Trade.ObserveSkyChart(ChartOfCeres());
                if (planned) Hud.ReadHulls(HullsFeed.With());
                Hud.OpenTerminal(TradeTerminalTab.Exchange, view: TacSimTradeView.Spreads);
                Hud.OnRefreshTradeRequested += () => Refreshes++;
                Sent.Clear();
                Time.unscaledTime += 0.6f;
            }

            internal TacSimSpreadsView View => Hud.Spreads;
            internal TacSimKitTable Table => View.List.Table;
            internal string Words => Hud.Exchange.Words;

            internal T Part<T>(string name) where T : Component => Hud.GetComponentsInChildren<T>(true).First(one => one.name == name);
            internal void Press(string name) => Part<Button>(name).onClick.Invoke();
            /// <summary>The rows that begin with these words.</summary>
            internal string Row(string begins) => Table.Shown.First(row => row.StartsWith(begins, StringComparison.Ordinal));

            public void Dispose()
            {
                TacSimSecondPress.DropWaiting();
                UnityEngine.Object.DestroyImmediate(Root);
            }
        }

        private const string Metals = "metals:ceres:stickney", Home = "loop:volatiles:stickney:industrial_parts";

        // ---- What stands there ----------------------------------------------------------------------------------

        [Test]
        public void ARunSaysItsPricesItsLoadItsFlightAndWhatIsLeft()
        {
            using var desk = new Desk(Frame(Ship(), credits: 1_580_000));
            Assert.AreEqual("Ceres → Stickney | 200 | 280 | +80 · 40% | 2,142 t | 79 t · cash | 5 h 21 min | 2,300 cr | +4,020 cr | +751 cr | " +
                "Refined first, as structural alloy stock, Stickney pays +79 cr a tonne more, before the works fee. It takes 10 t. | Add to the plan", desk.Row("Ceres → Stickney | 200"));
            StringAssert.EndsWith("| No route from Ceres Freeport, so no flight and nothing to work out.", desk.Row("Ceres → Voltaire"));
            StringAssert.EndsWith("| Flight not known from here. Times are known only from this port.", desk.Row("Ligeia → Aitken"));
            StringAssert.Contains(TacSimSpreadsView.Foot, desk.Words);
            StringAssert.Contains("\nstarts here\n", desk.Words);
            StringAssert.DoesNotContain("weapon", desk.Words.ToLowerInvariant());
        }

        [Test]
        public void ALossIsRedWithItsSign_AndNoRunIsMarked()
        {
            using var desk = new Desk(Frame(Ship(), change: JsonNode.Parse(@"{""metals"":{""luna"":{""bid"":[21500,800]}}}")));
            Color InkOf(string key, string words) => desk.Part<Transform>(key).GetComponentsInChildren<Text>().Single(text => text.text == words).color;
            Assert.AreEqual((TacSimPalette.Red, TacSimPalette.Red), (InkOf("metals:ceres:luna", "−510 cr"), InkOf("metals:ceres:luna", "−111 cr")));
            Assert.AreEqual(TacSimPalette.Green, InkOf(Metals, "+5,700 cr"));
            // The name of a run has one ink, whatever it brings and however long it takes.
            var names = desk.View.Runs.Select(run => desk.Part<Transform>(run.Key).GetComponentsInChildren<Text>().First(text => text.text == "→").color).Distinct();
            CollectionAssert.AreEqual(new[] { TacSimPalette.Text }, names);
            Assert.IsFalse(desk.View.List.Table.Shown.Any(row => row.Contains("best")));
            Assert.IsFalse(desk.Part<Transform>("SpreadsView").GetComponentsInChildren<Graphic>(true).Any(one => one.color.Equals(TacSimPalette.Amber)), "nothing here is about a quest");
        }

        [TestCase(1600f, 900f)]
        [TestCase(2133f, 900f)]
        [TestCase(1920f, 1080f)]
        public void TheToolsAndThePartsHaveRoomOnEveryScreen(float wide, float high)
        {
            using var desk = new Desk();
            ((RectTransform)desk.Hud.Terminal.Root.transform.parent).sizeDelta = new Vector2(wide, high);
            desk.Hud.Terminal.LayOut(new Vector2(wide, high));
            desk.Hud.DrawTerminal();
            (float From, float To) Across(string name)
            {
                var part = desk.Part<RectTransform>(name);
                return (part.anchoredPosition.x, part.anchoredPosition.x + part.sizeDelta.x);
            }
            var row = new[] { TacSimExchange.PillName, TacSimSpreadsView.FromHereName, TacSimExchange.SearchName, TacSimSpreadsView.OrderName }.Select(Across).ToList();
            for (int i = 1; i < row.Count; i++) Assert.GreaterOrEqual(row[i].From, row[i - 1].To + 5.9f, $"part {i} of the row");
            var size = desk.Hud.Exchange.Into.sizeDelta;
            Assert.AreEqual(size.x, row.Last().To, 0.01f);
            // The table ends where the foot begins, and the foot ends with the view.
            var table = desk.Part<RectTransform>("SpreadsTable");
            Assert.AreEqual(size.x, table.sizeDelta.x, 0.01f);
            Assert.AreEqual(-size.y + 47f, table.offsetMin.y, 24f);
            Assert.AreEqual(wide > 1600f, desk.Table.Shown.Any(line => line.StartsWith("Ceres Freeport → Stickney Yards |")), "a wide window has room for the whole names");
        }

        // ---- Add to the plan --------------------------------------------------------------------------------------

        [Test]
        public void OnePressPutsARunUnderToFile()
        {
            using var desk = new Desk();
            var button = desk.Table.ButtonOf(Metals).Button;
            button.onClick.Invoke();
            Assert.AreEqual(TradeTerminalTab.Sailing, desk.Hud.ActiveTradeTab);
            CollectionAssert.IsEmpty(desk.Sent);
            CollectionAssert.AreEqual(new[] { "+ship/order buy metals 100 short=hold max=210", "+ship/order depart stickney", "+ship/order sell metals 100 short=partial min=252" }, PassageFeed.Added(desk.Hud));
            // The second click of a double click comes after the window has gone to the other tab.
            button.onClick.Invoke();
            Assert.AreEqual((0, 3), (desk.Sent.Count, desk.Hud.PlanDraft.Orders.Count));
        }

        [Test]
        public void ARoundTripIsAPlanOfSixOrders()
        {
            using var desk = new Desk();
            StringAssert.StartsWith("Ceres → Stickney → Ceres | Out with 100 t of metal concentrate, back with 73 t of structural alloy stock", desk.Row("Ceres → Stickney → Ceres"));
            Assert.AreEqual(4, desk.View.Trips.Count, "all of them, and none is picked");
            desk.Table.ButtonOf(Home).Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+ship/order buy volatiles 85", "+ship/order depart stickney", "+ship/order sell volatiles 85", "+ship/order buy industrial_parts 52", "+ship/order depart ceres", "+ship/order sell industrial_parts 52" },
                PassageFeed.Added(desk.Hud).Select(order => string.Join(" ", order.Split(' ').Take(order.Contains("depart") ? 3 : 4))));
        }

        /// <summary>At 1600x900, with the letters of the font. Two lines are as high as the row of the board.</summary>
        [Test]
        public void TheSentenceOfARoundTripHasTwoLines_AndTheOneUnderARunHasOne()
        {
            using var desk = new Desk();
            var letters = new FontFile("IBMPlexSans-Regular");
            var columns = desk.Table.Columns;
            float Room(int from, int span) => columns.Skip(from).Take(span).Sum(column => column.Least) - 2f * TacSimKitTable.Side;
            var trip = desk.View.RowOf(Home);
            Assert.Less(trip.Cells[0].Span, 4);
            const string longest = "Out with 100 t of metal concentrate, back with 100 t of structural alloy stock: +15,360 and +12,660, 28,020 cr before fuel and the Co-op's share. The way back has no flight time yet.";
            float room = Room(3, trip.Cells[3].Span), line = 0f;
            int lines = 1;
            foreach (string word in longest.Split(' '))
            {
                float wide = letters.Width(word + " ", 12);
                if (line + wide > room) (lines, line) = (lines + 1, 0f);
                line += wide;
            }
            Assert.AreEqual(2, lines);
            // `Hull wrecked` is the widest word on a button here and takes 12 of the room.
            Assert.LessOrEqual(letters.Width("Keeps 12,300 cr for the fuel and stores still to buy. Refined first, as structural alloy stock, Stickney pays +179 cr a tonne more, before the works fee. It takes 10 t.", 12),
                Room(0, 10) - 22f - 12f);
        }

        [TestCase(Metals, null)]
        [TestCase(Metals, "luna")]
        [TestCase(Home, "luna")]
        public void ARunOnThePlanPicksTheTrip_SoTheDeskAndTheSuppliesAreForThatFlight(string run, string pickedBefore)
        {
            PassageFeed.Need("stickney", 56, 6);
            PassageFeed.Need("luna", 49, 5);
            var frame = Frame(Ship(hold: EmptyHold.Replace(@"""tank_kg"":60000", @"""tank_kg"":10000")));
            frame["listings"] = JsonNode.Parse(@"[{""id"":65,""side"":""ask"",""good"":""propellant"",""good_label"":""reaction mass"",""available_qty"":5000,""unit_price_minor"":4000,""price_text"":""40.00cr"",""funded"":true}]");
            using var desk = new Desk(frame);
            // The quest goes to the Moon.
            desk.Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse($@"{{""schema"":1,""available"":[],""completed"":[],""active"":[{TradeCallStage.Quest(
                TradeCallStage.Step("trade", "metals", 20, @"""origin"":""ceres"",""destination"":""luna""", @"{""have"":0,""need"":20,""stage"":""sell""}").Replace(@"""instructions"":""""", @"""instructions"":""+ship/plan luna"""))}]}}")));
            desk.Trade.PickTrip(pickedBefore);
            desk.Hud.DrawTerminal();
            Assert.AreEqual("luna", TacSimTradeTrip.Of(desk.Hud).Port);
            Assert.IsTrue(desk.View.Press(run));
            Assert.AreEqual((TradeTerminalTab.Sailing, "stickney", "stickney"), (desk.Hud.ActiveTradeTab, desk.Trade.PickedTrip, desk.Trade.SelectedDestinationPort));
            desk.Hud.OpenTerminal(TradeTerminalTab.Exchange, view: TacSimTradeView.ForSale);
            StringAssert.StartsWith("Fuel for Stickney Yards", desk.Hud.ExchangeRouteTopUpAllLabelSnapshot);
        }

        [Test]
        public void ThePlanSaysOnceOverTheTableWhyNothingCanBeLoaded()
        {
            using var desk = new Desk(planned: false);
            Assert.AreEqual(1, desk.Words.Split('\n').Count(line => line == "The sailing plan was not read yet."));
            Assert.IsFalse(desk.Table.ButtonOf(Metals).Button.interactable);
            desk.Table.ButtonOf(Metals).Button.onClick.Invoke();
            CollectionAssert.IsEmpty(desk.Sent);
            desk.Hud.ReadHulls(HullsFeed.With());
            desk.Hud.DrawTerminal();
            StringAssert.DoesNotContain("not read yet", desk.Words);
            Assert.IsTrue(desk.Table.ButtonOf(Metals).Button.interactable);

            // 12 of 16 steps are filed: a run of three orders still fits, and a round trip of six does not.
            void Files(int steps)
            {
                desk.Hud.ReadHulls(HullsFeed.With(HullsFeed.Plan("running", 0, Enumerable.Range(1, steps).Select(i => HullsFeed.Step(i, "", HullsFeed.Buy("metals", 1), "ceres")).ToArray())));
                desk.Hud.DrawTerminal();
            }
            Files(12);
            Assert.AreEqual((true, false), (desk.Table.ButtonOf(Metals).Button.interactable, desk.Table.ButtonOf(Home).Button.interactable));
            Assert.AreEqual($"{TacSimSpreadsView.OutAndBack} | The sailing plan has room for 4 more, and this needs 6.", desk.Row(TacSimSpreadsView.OutAndBack));
            Files(14);
            Assert.AreEqual((false, false), (desk.Table.ButtonOf(Metals).Button.interactable, desk.Table.ButtonOf(Home).Button.interactable));
            Assert.AreEqual(1, desk.Words.Split('\n').Count(line => line.Contains("The sailing plan has room for")), "once, and not in each row");
        }

        [Test]
        public void AWreckHasNoLinkAndItsButtonSaysWhy()
        {
            using var desk = new Desk();
            Assert.IsNotNull(desk.Table.LinkOf(Metals, "Stickney"));
            var space = new GameObject("Space").AddComponent<TacSim.Space.SpaceFlightController>();
            space.transform.SetParent(desk.Root.transform, false);
            space.BuildSpaceStage(null);
            space.ApplyCockpitWithOrders(JsonNode.Parse(@"{""seated"":true,""hull_pct"":0}"));
            desk.Hud.BindSpaceStage(space);
            desk.Hud.DrawTerminal();
            StringAssert.EndsWith("| Hull wrecked", desk.Row("Ceres → Stickney"));
            Assert.IsNull(desk.Table.LinkOf(Metals, "Stickney"));
            desk.Table.ButtonOf(Metals).Button.onClick.Invoke();
            Assert.AreEqual((TradeTerminalTab.Exchange, 0), (desk.Hud.ActiveTradeTab, desk.Sent.Count));
        }

        [Test]
        public void WithoutAConnectionTheRunsStayAndNoPlanIsLoaded()
        {
            using var stage = Stage();
            var view = stage.Hud.Spreads;
            string row = view.List.Table.Shown[1];
            stage.SetConnection(MushWsConnectionState.Reconnecting, 5.0);
            stage.Hud.DrawTerminal();
            Assert.AreEqual(row, view.List.Table.Shown[1]);
            Assert.IsFalse(view.List.Table.ButtonOf(Metals).Button.interactable);
            Assert.AreEqual(1, view.List.Shown.Split('\n').Count(line => line == "Reconnecting. Nothing can be sent now."));
            Assert.IsFalse(view.Press(Metals));
            stage.SetConnection(MushWsConnectionState.Online, 0.0);
            stage.Hud.DrawTerminal();
            Assert.IsTrue(view.List.Table.ButtonOf(Metals).Button.interactable);
        }

        // ---- The links ----------------------------------------------------------------------------------------------

        [Test]
        public void APortLeadsToTheSailingDesk_OnlyWhereSheCanClearForIt()
        {
            PassageFeed.ClearsOnlyFor("stickney");
            using var desk = new Desk();
            Assert.IsNull(desk.Table.LinkOf(Metals, "Ceres"), "she lies there");
            Assert.IsNull(desk.Table.LinkOf("metals:ceres:luna", "Aitken"), "the desk would open on another port");
            desk.Trade.SelectedDestinationPort = "luna";
            desk.Table.LinkOf("structural_alloys:stickney:ceres", "Stickney").onClick.Invoke();
            Assert.AreEqual((TradeTerminalTab.Sailing, "stickney", 0), (desk.Hud.ActiveTradeTab, desk.Trade.SelectedDestinationPort, desk.Sent.Count));
        }

        [Test]
        public void AGoodLeadsToItsOffers_OnlyWhereThePlayerCanBuyIt()
        {
            var frame = Frame(Ship());
            frame["listings"] = JsonNode.Parse(@"[{""id"":65,""side"":""ask"",""good"":""metals"",""good_label"":""metal concentrate"",""available_qty"":4000,""unit_price_minor"":20000,""price_text"":""200.00cr"",""funded"":true}]");
            using var desk = new Desk(frame);
            Assert.IsNull(desk.Table.LinkOf("group:volatiles", "water ice"), "nobody offers it here");
            Assert.AreEqual("metal concentrate | for sale here", desk.Row("metal concentrate"));
            desk.Table.LinkOf("group:metals", "metal concentrate").onClick.Invoke();
            Assert.AreEqual((TacSimTradeView.ForSale, "metal concentrate"), (desk.Hud.Exchange.View, desk.Hud.Exchange.Search));
        }

        // ---- What the player picks --------------------------------------------------------------------------------

        [Test]
        public void ThePillAndTheOrderChangeTheTable_WhichBeginsAtItsTopThen()
        {
            using var desk = new Desk();
            var content = desk.Part<RectTransform>("SpreadsTable").GetComponentsInChildren<RectTransform>(true).First(one => one.name == "ListContent");
            void Scroll() => content.anchoredPosition = new Vector2(content.anchoredPosition.x, 100f);
            Scroll();
            desk.Press(TacSimSpreadsView.FromHereName + "_on");
            Assert.AreEqual((true, 5, 0f), (desk.View.FromHereOnly, desk.View.Runs.Count, desk.View.List.Down));
            desk.Press(TacSimSpreadsView.FromHereName + "_on");
            Assert.AreEqual((false, 16), (desk.View.FromHereOnly, desk.View.Runs.Count));

            Scroll();
            desk.Press(TacSimSpreadsView.OrderName + "_ByHour");
            Assert.AreEqual(("water ice", 0f, "Good · run, by cr an hour"), (desk.Table.Shown[0].Split('|')[0].Trim(), desk.View.List.Down, desk.Table.Columns[0].Head));
            Scroll();
            desk.Hud.Exchange.Find("fittings");
            Assert.AreEqual((1, 2, 0f), (desk.View.Runs.Count, desk.View.Trips.Count, desk.View.List.Down));
            // A feed moves nobody.
            desk.Hud.Exchange.Find(string.Empty);
            Scroll();
            desk.Trade.ApplyPortTradeFeed(Frame(Ship()));
            desk.Hud.DrawTerminal();
            Assert.AreEqual(100f, desk.View.List.Down);
        }

        [Test]
        public void TheToolsGoWithTheView_AndWhatWasPickedGoesWithThePort()
        {
            using var desk = new Desk();
            desk.View.Order = TacSimSpreadOrder.ByHour;
            desk.View.FromHereOnly = true;
            desk.Hud.Exchange.Pick(TacSimTradeView.ForSale);
            foreach (string tool in new[] { TacSimSpreadsView.OrderName, TacSimSpreadsView.FromHereName }) Assert.IsFalse(desk.Part<Transform>(tool).gameObject.activeSelf, tool);
            desk.Hud.Exchange.Pick(TacSimTradeView.Spreads);
            Assert.AreEqual((TacSimSpreadOrder.ByHour, true), (desk.View.Order, desk.View.FromHereOnly), "a look at another view changes nothing");
            desk.Trade.ApplyPortTradeFeed(Frame(Ship("stickney_port"), "stickney"));
            desk.Hud.DrawTerminal();
            Assert.AreEqual((TacSimSpreadOrder.ByGood, false), (desk.View.Order, desk.View.FromHereOnly));
        }

        [Test]
        public void WithTheShipElsewhereItSaysWhereTheRunsStart()
        {
            using var desk = new Desk(Frame(Ship("stickney_port")), charted: false);
            StringAssert.Contains("starts at Stickney, where your ship lies", desk.Words);
            Assert.AreEqual("From Stickney only", desk.Part<Transform>(TacSimSpreadsView.FromHereName).GetComponentInChildren<Text>().text);
            StringAssert.Contains("| Flight not known. Times are known only from Stickney, where your ship lies.", desk.Row("Ceres → Stickney"));
        }

        // ---- What is missing ----------------------------------------------------------------------------------------

        [Test]
        public void NothingToShowHasAReason_AndAWayOut()
        {
            using var desk = new Desk();
            desk.Hud.Exchange.Find("moonbeams");
            StringAssert.Contains("No good or port matches \"moonbeams\".", desk.Words);
            Time.unscaledTime += 0.6f;
            desk.Part<Transform>("SpreadsTable").GetComponentsInChildren<Button>().Single(one => one.GetComponentInChildren<Text>().text == "Show all").onClick.Invoke();
            Assert.AreEqual((string.Empty, 16), (desk.Hud.Exchange.Search, desk.View.Runs.Count));

            desk.View.FromHereOnly = true;
            desk.Trade.ApplyPortTradeFeed(Frame(Ship(), change: JsonNode.Parse(@"{""metals"":{""ceres"":{}},""volatiles"":{""ceres"":{}}}")));
            desk.Hud.DrawTerminal();
            StringAssert.Contains("No run from Ceres Freeport sells for more than it costs today.", desk.Words);

            var bare = Frame(Ship());
            bare["market_bulletins"]["by_good"] = JsonNode.NewObject();
            desk.Trade.ApplyPortTradeFeed(bare);
            desk.Hud.DrawTerminal();
            StringAssert.Contains("No bulletin has been published yet.", desk.Words);
        }

        [Test]
        public void AHoldThatNobodyHasToldOfHasNoLoadAndNoPlan()
        {
            using var desk = new Desk(Frame(Ship(hold: "{}")));
            StringAssert.Contains("| unknown | 5 h 21 min | 2,300 cr", desk.Row("Ceres → Stickney"));
            Assert.IsNull(desk.Table.ButtonOf(Metals));
        }

        [Test]
        public void TheRunsAreDrawnAgainWhenTheChartComes()
        {
            using var desk = new Desk(charted: false);
            StringAssert.Contains("| 100 t · hold | The flight is being read.", desk.Row("Ceres → Stickney"));
            desk.Trade.ObserveSkyChart(ChartOfCeres());
            desk.Hud.RefreshTradeTerminal();
            StringAssert.Contains("| 5 h 21 min |", desk.Row("Ceres → Stickney"));
        }

        [Test]
        public void AChartThatDoesNotComeIsAskedForOnce_AndThenItSaysSo()
        {
            using var desk = new Desk(charted: false);
            void After(float secs)
            {
                Time.unscaledTime += secs;
                desk.View.Look();
            }
            After(3f);
            Assert.AreEqual(0, desk.Charts, "the client has just asked for it by itself");
            After(3f);
            After(3f);
            Assert.AreEqual(1, desk.Charts);
            After(10f);
            StringAssert.Contains(TacSimSpreadsView.NoAnswer, desk.Row("Ceres → Stickney"));
            After(600f);
            Assert.AreEqual(1, desk.Charts);
        }

        [Test]
        public void WhatIsOldIsAskedForAgainOnce_AndTheAgeRunsOn()
        {
            using var desk = new Desk();
            const double published = 864_000.0;
            desk.Trade.Rigs.Clock.Read(published + 35 * 60 * 24, 1_000);
            desk.View.Look();
            StringAssert.Contains("35 minutes old", desk.Words);
            Time.unscaledTime += 60f;
            desk.View.Look();
            StringAssert.Contains("36 minutes old", desk.Words, "no feed has come");
            Assert.AreEqual((0, 0), (desk.Refreshes, desk.Charts));
            for (int i = 0; i < 4; i++)
            {
                Time.unscaledTime += 1_800f;
                desk.View.Look();
            }
            Assert.AreEqual((1, 1), (desk.Refreshes, desk.Charts), "once for what is there, however long it stays");

            // Another window lies over it: nobody reads it.
            desk.Trade.ObserveSkyChart(ChartOfCeres());
            desk.Hud.CloseTradeTerminal();
            Time.unscaledTime += 4_000f;
            desk.View.Look();
            Assert.AreEqual((1, 1), (desk.Refreshes, desk.Charts));
        }

        // ---- A whole client -----------------------------------------------------------------------------------------

        private static ScreenStage Stage(string id = "trade-spreads")
        {
            var picture = ScreenPictures.All.First(one => one.Id == id);
            var stage = new ScreenStage(picture);
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in picture.Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            ScreenStage.AMoment();
            return stage;
        }

        /// <summary>The words that the pictures wait for do not say the order: the head of the table has other ones in a wide window.</summary>
        [Test]
        public void ThePictureOfTheOrderByAnHourHasThatOrder_InBothSizes()
        {
            using var stage = Stage("trade-spreads-hour");
            var view = stage.Hud.Spreads;
            foreach (var (wide, head) in new[] { (1600f, "Good · run, by cr an hour"), (2133f, "Good · run, by what is left an hour") })
            {
                ((RectTransform)stage.Hud.Terminal.Root.transform.parent).sizeDelta = new Vector2(wide, 900f);
                stage.Hud.Terminal.LayOut(new Vector2(wide, 900f));
                stage.Hud.DrawTerminal();
                Assert.AreEqual((TacSimSpreadOrder.ByHour, head), (view.Order, view.List.Table.Columns[0].Head));
                StringAssert.StartsWith("water ice", view.List.Table.Shown[0]);
            }
        }

        [Test]
        public void TheClientAsksForTheChartWhenTheViewWantsIt()
        {
            using var stage = Stage();
            int before = stage.Server.Asked.Count(feed => feed.StartsWith("sky.chart"));
            stage.Hud.AskForSkyChart();
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(before + 1, stage.Server.Asked.Count(feed => feed.StartsWith("sky.chart")));
        }

        [Test]
        public void ASlowOrSilentServerLeavesNoEmptyTable()
        {
            var picture = ScreenPictures.All.First(one => one.Id == "trade-exchange-loading");
            using var stage = new ScreenStage(picture);
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            stage.Hud.OpenTerminal(TradeTerminalTab.Exchange, view: TacSimTradeView.Spreads);
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.Contains("Loading...", stage.Hud.Exchange.Words);
            stage.Pass(12_000);
            StringAssert.Contains("No answer from the game.", stage.Hud.Exchange.Words);
        }
    }
}
