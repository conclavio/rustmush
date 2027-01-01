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
    /// <summary>The page Runs from here: its list by flight time, the groups of the time that the player has, the opened run, and how it adds to the plan.</summary>
    [TestFixture]
    internal sealed class TacSimRunsTests
    {
        private const string MetalsToStickney = "metals:ceres:stickney", MetalsToLuna = "metals:ceres:luna", IceToLuna = "volatiles:ceres:luna", IceToStickney = "volatiles:ceres:stickney", IceToDeimos = "volatiles:ceres:deimos";
        /// <summary>13:00 in UTC.</summary>
        private const long Now = 20_000L * 86_400L + 13L * 3_600L;

        private sealed class Desk : IDisposable
        {
            internal readonly GameObject Root = new GameObject("RunsRoot");
            internal readonly TacSimHudController Hud;
            internal readonly TacSimTradeAndShipState Trade = new TacSimTradeAndShipState();
            internal readonly List<string> Sent = new List<string>();
            internal int Charts;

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
                Hud.OpenTerminal(TradeTerminalTab.Sailing);
                Sent.Clear();
                Wait();
            }

            internal static void Wait() => Time.unscaledTime += TacSimKitDesk.HoldSeconds + 0.1f;

            internal TacSimRunsView View => (TacSimRunsView)Hud.Sailing.ViewOf(TacSimSailingPage.Runs);
            internal TacSimKitTable Table => View.List.Table;
            internal string Words => View.Words;
            /// <summary>The keys of all rows from the top, the heads of the groups too.</summary>
            internal string[] Keys => Table.Standing.Select(row => row.Key).ToArray();
            internal string Row(string key) => Table.Shown[Array.IndexOf(Keys, key)];

            internal T Part<T>(string name) where T : Component => Hud.GetComponentsInChildren<T>(true).First(one => one.name == name);
            internal T Part<T>(string of, string words) where T : Text => Part<Transform>(of).GetComponentsInChildren<T>().First(text => text.text == words);
            internal void Press(string name) => Part<Button>(name).onClick.Invoke();
            internal void Press(TacSimRunTime time) => Press($"{TacSimRunsView.TimesName}_{time}");
            internal void PressRow(string key)
            {
                Wait();
                Table.OpenOf(key).onClick.Invoke();
            }

            internal void PressCard(string id)
            {
                Wait();
                View.Card.Frame.ButtonOf(id).Button.onClick.Invoke();
            }

            public void Dispose()
            {
                TacSimSecondPress.DropWaiting();
                UnityEngine.Object.DestroyImmediate(Root);
            }
        }

        private static readonly string[] ByFlight = { MetalsToLuna, IceToLuna, MetalsToStickney, IceToStickney, IceToDeimos };

        // ---- The list ---------------------------------------------------------------------------------------------

        [Test]
        public void TheTabOpensOnTheRunsByTheirFlightTime_AndNothingIsPickedOrOpened()
        {
            using var desk = new Desk();
            Assert.AreEqual(TacSimSailingPage.Runs, desk.Hud.Sailing.Page);
            CollectionAssert.AreEqual(ByFlight, desk.Keys, "metal concentrate stands before water ice by its name alone, though it brings less");
            Assert.IsTrue(desk.View.PickedTime == null && desk.View.Opened == null);
            Assert.IsFalse(desk.View.Card.IsShown);
            StringAssert.EndsWith(TacSimRunWords.NotOpened, desk.Words);
            StringAssert.StartsWith(TacSimRunsView.Question, desk.Words);
            StringAssert.Contains("Flight and fuel: with a full hold, at the soonest arrival. What is left is before the berth, the duty and the Co-op's share.", desk.Words);
            CollectionAssert.IsEmpty(desk.Sent);
            foreach (string word in new[] { "best", "she", "her", "weapon", "top" })
                StringAssert.DoesNotMatch($@"(?i)\b{word}\b", desk.Words);
            Assert.IsFalse(desk.Part<Transform>("RunsView").GetComponentsInChildren<Graphic>(false).Any(one => one.color.Equals(TacSimPalette.Amber)), "nothing here is about a quest");
        }

        [Test]
        public void ARowHasItsPricesItsLoadItsFlightAndWhatIsLeft_AsSpreadsHasThem()
        {
            using var desk = new Desk(Frame(Ship(), credits: 1_580_000, change: JsonNode.Parse(@"{""metals"":{""luna"":{""bid"":[21500,800]}}}")));
            Assert.AreEqual("Stickney Yards · metal concentrate | buy at 200, sells at 280 · buyer takes 2,142 t | 79 t | cash | 5 h 21 min | 56 t | +4,020 cr | +751 cr", Flat(desk.Row(MetalsToStickney)));
            StringAssert.EndsWith("| −825 cr | −180 cr", desk.Row(MetalsToLuna), "a loss stands there as the others do");
            StringAssert.EndsWith("No route from Ceres Freeport, so no flight and nothing to work out.", desk.Row(IceToDeimos));
            Color InkOf(string key, string words) => desk.Part<Transform>(key).GetComponentsInChildren<Text>().Single(text => text.text == words).color;
            Assert.AreEqual((TacSimPalette.Red, TacSimPalette.Green), (InkOf(MetalsToLuna, "−825 cr"), InkOf(MetalsToStickney, "+4,020 cr")));
            // The same runs with the same figures as in the view Spreads.
            string Said(TacSimSpreadRun run) => $"{run.Key} {run.Load} {run.Limit} {run.Seconds} {run.CostMinor} {run.LeftMinor} {run.HourMinor}";
            CollectionAssert.AreEquivalent(TacSimSpreads.Runs(desk.Trade, true, null, TacSimSpreadOrder.ByGood).Select(Said), desk.View.Runs.Select(Said));
        }

        /// <summary>The second line of a cell stands behind its words, whatever is between them.</summary>
        private static string Flat(string row) => System.Text.RegularExpressions.Regex.Replace(row, @"\s+", " ");

        [Test]
        public void TheColumnsHaveTheWidthsOfTheBoard_AndTheCardIsBesideThem()
        {
            using var desk = new Desk();
            desk.PressRow(IceToLuna);
            var table = desk.Part<RectTransform>("RunsTable");
            var card = desk.View.Card.Frame.Root;
            Assert.AreEqual((0f, 690f), (table.offsetMin.x, table.sizeDelta.x));
            Assert.AreEqual((714f, 352f, -52f), (card.offsetMin.x, card.sizeDelta.x, card.offsetMax.y));
            CollectionAssert.AreEqual(new[] { 306f, 92f, 104f, 96f, 92f, 0f }, desk.Table.Columns.Select(column => column.Least));
        }

        [Test]
        public void ThePortIsALinkToItsDeparture_OnlyWhereTheShipCanClearForIt()
        {
            PassageFeed.ClearsOnlyFor("stickney");
            using var desk = new Desk();
            Assert.IsNull(desk.Table.LinkOf(MetalsToLuna, "Aitken Highport"));
            desk.Table.LinkOf(MetalsToStickney, "Stickney Yards").onClick.Invoke();
            Assert.AreEqual((TacSimSailingPage.Departure, "stickney"), (desk.Hud.Sailing.Page, desk.Trade.PickedTrip));
            Assert.IsNull(desk.View.Opened, "the link opens no run");
            CollectionAssert.IsEmpty(desk.Sent);
        }

        // ---- The time that the player has -----------------------------------------------------------------------------

        [Test]
        public void ATimeOnlySetsHeadsOfGroupsBetweenTheRuns()
        {
            using var desk = new Desk();
            desk.Press(TacSimRunTime.Night);
            CollectionAssert.AreEqual(new[] { "group:within", MetalsToLuna, IceToLuna, MetalsToStickney, IceToStickney, "group:none", IceToDeimos }, desk.Keys);
            Assert.AreEqual(("Within 10 h, one way", TacSimRunWords.NoFlight), (desk.Row("group:within"), desk.Row("group:none")));
            // The second press takes it away.
            desk.Press(TacSimRunTime.Night);
            CollectionAssert.AreEqual(ByFlight, desk.Keys);
            Assert.IsNull(desk.View.PickedTime);
        }

        [TestCase(TacSimRunTime.AnHour)]
        [TestCase(TacSimRunTime.Evening)]
        public void WhenNothingIsSoShortTheLineSaysIt_AndAllRowsStayWhole(TacSimRunTime time)
        {
            using var desk = new Desk();
            string[] before = desk.Table.Shown.ToArray();
            desk.Press(time);
            StringAssert.Contains("\nNo trade run fits. The shortest is Aitken Highport, 4 h 35 min one way.\n", desk.Words);
            CollectionAssert.AreEqual(before, desk.Table.Shown);
        }

        [Test]
        public void AnHourOfTheClockMakesTheTwoGroups_AndTakesTheChoiceAway()
        {
            TacSimOwnTime.NowForTests = Now;
            TacSimOwnTime.ZoneMinutesForTests = -420;
            using var desk = new Desk();
            desk.Press(TacSimRunTime.Evening);
            // It is 06:00 there. The Moon is 4 h 35 min away, and Stickney 5 h 21 min.
            desk.View.HourField.Input.onValueChanged.Invoke("11:00");
            Assert.IsNull(desk.View.PickedTime);
            CollectionAssert.AreEqual(new[] { "group:within", MetalsToLuna, IceToLuna, "group:beyond", MetalsToStickney, IceToStickney, "group:none", IceToDeimos }, desk.Keys);
            Assert.AreEqual(("There by 11:00 (18:00 UTC)", "There later"), (desk.Row("group:within"), desk.Row("group:beyond")));
            // Time goes on, and the Moon is too far for that hour.
            TacSimOwnTime.NowForTests = Now + 30 * 60;
            Time.unscaledTime += 2f;
            desk.View.Follow();
            StringAssert.Contains("No trade run fits.", desk.Words);
            // It stays the hour of that day, and is not the next one by itself.
            TacSimOwnTime.NowForTests = Now + 6 * 3_600;
            Time.unscaledTime += 2f;
            desk.View.Follow();
            StringAssert.Contains(TacSimRunWords.HourIsOver, desk.Words);
            CollectionAssert.AreEqual(ByFlight, desk.Keys);
            // A choice empties the field.
            desk.Press(TacSimRunTime.Night);
            Assert.AreEqual(string.Empty, desk.View.HourField.Input.text);
            Assert.AreEqual(TacSimRunTime.Night, desk.View.PickedTime);
        }

        [Test]
        public void AnHourBehindMidnightIsThatOfTomorrow_AndWordsThatAreNoneSaySo()
        {
            TacSimOwnTime.NowForTests = Now + 10 * 3_600;
            TacSimOwnTime.ZoneMinutesForTests = 0;
            using var desk = new Desk();
            desk.View.BackAt("04:00");
            Assert.AreEqual("There by 04:00 UTC", desk.Row("group:within"));
            CollectionAssert.AreEqual(new[] { "group:within", MetalsToLuna, IceToLuna, "group:beyond" }, desk.Keys.Take(4), "five hours from 23:00 on");
            foreach (string typed in new[] { "25:00", "7", "ab" })
            {
                desk.View.BackAt(typed);
                StringAssert.Contains($"\n{TacSimRunWords.NoHour}\n", desk.Words);
                CollectionAssert.AreEqual(ByFlight, desk.Keys);
            }
            desk.View.BackAt(string.Empty);
            StringAssert.DoesNotContain(TacSimRunWords.NoHour, desk.Words);
        }

        // ---- The opened run -------------------------------------------------------------------------------------------

        [Test]
        public void APressOnARowOpensIt_AndTheNextOneClosesIt()
        {
            using var desk = new Desk(Frame(Ship(), credits: 1_580_000));
            desk.PressRow(MetalsToStickney);
            Assert.AreEqual(MetalsToStickney, desk.View.Opened);
            Assert.AreEqual("Opened run · Phobos\nStickney Yards · metal concentrate\nBuy here at 200 cr a tonne\nSells there at, the highest bid 280 cr a tonne\nLoad 79 t, the money limits it\nThe buyer takes 2,142 t\n" +
                "Flight, the soonest with a full hold 5 h 21 min\nFuel and provisions for it 56 t · 6 crew-days\nThey cost 2,300 cr\nIs left +4,020 cr\nAn hour of flight +751 cr\n" +
                "Refined first, as structural alloy stock, Stickney Yards pays +79 cr a tonne more, before the works fee. It takes 10 t.\n" + TacSimRunWords.Limits + "\nAdd to the plan\nDeparture\nPlan the night", desk.View.Card.Frame.Shown);
            desk.PressRow(IceToLuna);
            StringAssert.Contains("Aitken Highport · water ice", desk.View.Card.Frame.Shown);
            desk.PressRow(IceToLuna);
            Assert.IsFalse(desk.View.Card.IsShown);
            CollectionAssert.IsEmpty(desk.Sent);
        }

        [Test]
        public void OnePressPutsTheRunUnderToFile_AndTheSecondRunStartsWhereTheFirstEnds()
        {
            using var desk = new Desk();
            desk.PressRow(IceToStickney);
            desk.PressCard(TacSimRunCard.AddId);
            Assert.AreEqual((TacSimSailingPage.Plan, "stickney", 0), (desk.Hud.Sailing.Page, desk.Trade.PickedTrip, desk.Sent.Count));
            CollectionAssert.AreEqual(new[] { "+ship/order buy volatiles 85 short=hold max=105", "+ship/order depart stickney", "+ship/order sell volatiles 85 short=partial min=180" }, PassageFeed.Added(desk.Hud));
            desk.Hud.Sailing.Show(TacSimSailingPage.Runs);
            desk.PressRow(MetalsToStickney);
            desk.PressCard(TacSimRunCard.AddId);
            CollectionAssert.AreEqual(new[] { "+ship/order depart ceres", "+ship/order buy metals 100 short=hold max=210", "+ship/order depart stickney", "+ship/order sell metals 100 short=partial min=252" }, PassageFeed.Added(desk.Hud).Skip(3));
            CollectionAssert.IsEmpty(desk.Sent, "nothing is checked and nothing is filed by itself");
        }

        [Test]
        public void WhereThePlanEndsWithoutAWayBackNoOtherRunCanFollow()
        {
            using var desk = new Desk();
            desk.PressRow(IceToLuna);
            desk.PressCard(TacSimRunCard.AddId);
            desk.Hud.Sailing.Show(TacSimSailingPage.Runs);
            desk.PressRow(MetalsToStickney);
            const string why = "The plan ends at Aitken Highport, and no passage goes from there back to Ceres Freeport.";
            StringAssert.Contains($"\n{why}\n", desk.View.Card.Frame.Shown);
            Assert.IsFalse(desk.View.Card.Frame.ButtonOf(TacSimRunCard.AddId).Button.interactable);
            desk.Hud.OpenTerminal(TradeTerminalTab.Exchange, view: TacSimTradeView.Spreads);
            StringAssert.Contains(why, desk.Hud.Exchange.Words);
            Assert.IsFalse(desk.Hud.Spreads.Press(MetalsToStickney));
        }

        [Test]
        public void TheActIsOffWithItsReason_AndNotThereWhereNoPlanCanCarryTheRun()
        {
            using var desk = new Desk(planned: false);
            desk.PressRow(MetalsToStickney);
            var add = desk.View.Card.Frame.ButtonOf(TacSimRunCard.AddId);
            Assert.IsFalse(add.Button.interactable);
            StringAssert.Contains("\nThe sailing plan was not read yet.\n", desk.View.Card.Frame.Shown);
            desk.Hud.ReadHulls(HullsFeed.With(HullsFeed.Plan("running", 0, Enumerable.Range(1, 14).Select(i => HullsFeed.Step(i, "", HullsFeed.Buy("metals", 1), "ceres")).ToArray())));
            desk.Hud.DrawTerminal();
            StringAssert.Contains("\nThe sailing plan has room for 2 more, and this needs 3.\n", desk.View.Card.Frame.Shown);
            desk.PressRow(IceToDeimos);
            Assert.IsNull(desk.View.Card.Frame.ButtonOf(TacSimRunCard.AddId));
            StringAssert.Contains("No route from Ceres Freeport, so no flight and nothing to work out.", desk.View.Card.Frame.Shown);
        }

        [Test]
        public void AWreckHasNoActAndNoLink()
        {
            using var desk = new Desk();
            desk.PressRow(MetalsToStickney);
            var space = new GameObject("Space").AddComponent<TacSim.Space.SpaceFlightController>();
            space.transform.SetParent(desk.Root.transform, false);
            space.BuildSpaceStage(null);
            space.ApplyCockpitWithOrders(JsonNode.Parse(@"{""seated"":true,""hull_pct"":0}"));
            desk.Hud.BindSpaceStage(space);
            desk.Hud.DrawTerminal();
            var add = desk.View.Card.Frame.ButtonOf(TacSimRunCard.AddId);
            Assert.AreEqual(("Hull wrecked", false), (add.Says, add.Button.interactable));
            Assert.IsNull(desk.Table.LinkOf(MetalsToStickney, "Stickney Yards"));
        }

        // ---- What the hull takes ----------------------------------------------------------------------------------------

        private static JsonNode WithMoreGoods(string hullClass)
        {
            var frame = Frame(Ship().Replace(@"""class"":""Dray""", $@"""class"":""{hullClass}"""));
            foreach (string good in new[] { "strategic_ore", "relay_blank" })
                frame["market_bulletins"]["by_good"][good] = JsonNode.Parse(@"[{""port_id"":""ceres"",""port_name"":""Ceres Freeport"",""best_ask_minor"":1000,""best_ask_qty"":40},{""port_id"":""luna"",""port_name"":""Aitken Highport"",""best_bid_minor"":9000,""best_bid_qty"":40}]");
            return frame;
        }

        [Test]
        public void AGoodThatTheHullHasNoPlaceForHasNoRun_InNoWindow()
        {
            using var dray = new Desk(WithMoreGoods("Dray"));
            CollectionAssert.AreEqual(ByFlight, dray.Keys);
            Assert.IsFalse(TacSimSpreads.Runs(dray.Trade, false, null, TacSimSpreadOrder.ByGood).Exists(run => run.Good == "strategic_ore" || run.Good == "relay_blank"));
            using var prospector = new Desk(WithMoreGoods("Dray-P"));
            CollectionAssert.Contains(prospector.Keys, "strategic_ore:ceres:luna");
            CollectionAssert.DoesNotContain(prospector.Keys, "relay_blank:ceres:luna", "no hull has a place for a kit");
            using var unknown = new Desk(WithMoreGoods(string.Empty));
            CollectionAssert.Contains(unknown.Keys, "relay_blank:ceres:luna");
        }

        private static TacSim.Space.TacSimSolarChartFrame ChartWithSites() => Chart("ceres", "Dray-P",
            ("stickney", @"{""total_s"":462258,""burn_t"":56,""crew_days"":6}"), ("ahuna", @"{""total_s"":5610,""burn_t"":1,""crew_days"":1}"), ("juling", @"{""total_s"":5610,""burn_t"":1,""crew_days"":1}"), ("rheasilvia", @"{""total_s"":530593,""burn_t"":75,""crew_days"":7}"));

        [Test]
        public void TheLandingSitesStandAmongTheRunsByTheirFlight_OnlyForAHullWithABay()
        {
            using var desk = new Desk(WithMoreGoods("Dray-P"), charted: false);
            desk.Trade.ObserveSkyChart(ChartWithSites());
            desk.Hud.DrawTerminal();
            CollectionAssert.AreEqual(new[] { "sites:ceres", MetalsToStickney, IceToStickney, "sites:vesta" }, desk.Keys.Take(4));
            Assert.AreEqual("2 landing sites on Ceres · mining ground | 4 min · 1 t", Flat(desk.Row("sites:ceres")));
            StringAssert.StartsWith("1 landing site on Vesta", desk.Row("sites:vesta"));
            desk.Press(TacSimRunTime.AnHour);
            StringAssert.Contains("No trade run fits. The shortest is Stickney Yards, 5 h 21 min one way.", desk.Words);
            CollectionAssert.AreEqual(new[] { "group:within", "sites:ceres", "group:beyond" }, desk.Keys.Take(3), "a landing site is so near");
            Desk.Wait();
            desk.Table.LinkOf("sites:ceres", "2 landing sites on Ceres").onClick.Invoke();
            Assert.AreEqual(TacSimSailingPage.Departure, desk.Hud.Sailing.Page);

            using var dray = new Desk(charted: false);
            dray.Trade.ObserveSkyChart(ChartWithSites());
            dray.Hud.DrawTerminal();
            Assert.IsFalse(dray.Keys.Any(key => key.StartsWith("sites:", StringComparison.Ordinal)));
        }

        // ---- What is missing ------------------------------------------------------------------------------------------

        [Test]
        public void WithoutAShipTheListHasNoLoadAndNothingIsLeft()
        {
            using var desk = new Desk(Frame("null"));
            StringAssert.Contains("\nYou hold no charter.\nOpen the Co-op desk\n", desk.Words);
            Assert.AreEqual("Stickney Yards · metal concentrate | buy at 200, sells at 280 · buyer takes 2,142 t | 5 h 21 min | 56 t", Flat(desk.Row(MetalsToStickney)).Replace(" | |", " |").TrimEnd(' ', '|'));
            desk.PressRow(MetalsToStickney);
            StringAssert.DoesNotContain("Load ", desk.View.Card.Frame.Shown);
            StringAssert.DoesNotContain("Is left", desk.View.Card.Frame.Shown);
            StringAssert.Contains("They cost 2,300 cr", desk.View.Card.Frame.Shown);
            Assert.IsNull(desk.View.Card.Frame.ButtonOf(TacSimRunCard.AddId));
            Desk.Wait();
            desk.View.Act.Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "ui:open_coop_enrol" }, desk.Sent);
        }

        [Test]
        public void UnderWayAndOnAPadNoRunStarts_AndThePageSaysWhere()
        {
            TacSimOwnTime.NowForTests = Now;
            using var desk = new Desk();
            void Lies(string port, string state, string voyage = "null")
            {
                var frame = Frame(Ship(port, state: state), venue: null, aboardAt: null);
                frame["ship"]["berth_state"] = JsonNode.FromString(state);
                frame["ship"]["voyage"] = JsonNode.Parse(voyage);
                if (state == "settled") desk.Trade.StandAboard("#99", false, true, port);
                desk.Trade.ApplyPortTradeFeed(frame);
                desk.Hud.DrawTerminal();
            }
            Lies(null, "under_way", @"{""status"":""under_way"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards"",""eta_real_seconds"":7200}");
            Assert.AreEqual("Runs start where the ship lies. It docks at 15:00 UTC today.\nOpen the plan", desk.Words);
            desk.View.OpenPlan.Button.onClick.Invoke();
            Assert.AreEqual(TacSimSailingPage.Plan, desk.Hud.Sailing.Page);
            desk.Hud.Sailing.Show(TacSimSailingPage.Runs);
            Lies(null, "free_flight");
            Assert.AreEqual(TacSimRunWords.InFreeFlight, desk.Words);
            Lies("ahuna_port", "settled");
            Assert.AreEqual($"{TacSimRunWords.AtAPad}\nDeparture", desk.Words);
            Desk.Wait();
            desk.View.Act.Button.onClick.Invoke();
            Assert.AreEqual(TacSimSailingPage.Departure, desk.Hud.Sailing.Page);
        }

        [Test]
        public void NoBulletinNoGainAndNoChartEachHaveTheirWords()
        {
            using var desk = new Desk();
            desk.Trade.ApplyPortTradeFeed(Frame(Ship(), change: JsonNode.Parse(@"{""metals"":{""ceres"":{}},""volatiles"":{""ceres"":{}}}")));
            desk.Hud.DrawTerminal();
            StringAssert.Contains(TacSimRunWords.NoGain, desk.Words);
            StringAssert.DoesNotContain(TacSimRunWords.NotOpened, desk.Words);
            var bare = Frame(Ship());
            bare["market_bulletins"]["by_good"] = JsonNode.NewObject();
            desk.Trade.ApplyPortTradeFeed(bare);
            desk.Hud.DrawTerminal();
            StringAssert.Contains(TacSimRunWords.NoPrices, desk.Words);

            using var unread = new Desk(charted: false);
            StringAssert.EndsWith("The flight is being read.", unread.Row(MetalsToStickney));
            for (int i = 0; i < 20; i++)
            {
                Time.unscaledTime += 1.1f;
                unread.View.Follow();
            }
            Assert.AreEqual(1, unread.Charts, "asked for again once");
            StringAssert.Contains($"\n{TacSimSpreadsView.NoAnswer}\nTry again\n", unread.Words);
            Desk.Wait();
            unread.View.Act.Button.onClick.Invoke();
            Assert.AreEqual(2, unread.Charts);
            StringAssert.DoesNotContain("Try again", unread.Words);
        }

        [Test]
        public void AnotherCharacterFindsNothingPicked()
        {
            using var desk = new Desk();
            desk.Press(TacSimRunTime.Night);
            desk.PressRow(MetalsToStickney);
            desk.View.Reset();
            desk.Hud.DrawTerminal();
            Assert.IsTrue(desk.View.PickedTime == null && desk.View.Opened == null);
            CollectionAssert.AreEqual(ByFlight, desk.Keys);
        }

        // ---- The way in from the Exchange -------------------------------------------------------------------------------

        [Test]
        public void EachViewOfTheExchangeHasTheLinkToTheRuns()
        {
            using var desk = new Desk();
            foreach (var view in new[] { TacSimTradeView.ForSale, TacSimTradeView.Wanted, TacSimTradeView.InHold, TacSimTradeView.Spreads })
            {
                desk.Hud.OpenTerminal(TradeTerminalTab.Exchange, view: view);
                var link = desk.Part<RectTransform>(TacSimExchange.RunsName);
                Assert.IsTrue(link.gameObject.activeInHierarchy);
                // It lies over no tool of the row.
                float from = link.anchoredPosition.x, to = from + link.sizeDelta.x;
                bool isInRow = -link.anchoredPosition.y < TacSimKitPills.Height;
                foreach (string name in new[] { TacSimExchange.PillName, TacSimExchange.SearchName })
                {
                    var tool = desk.Part<RectTransform>(name);
                    if (isInRow) Assert.IsTrue(to <= tool.anchoredPosition.x || from >= tool.anchoredPosition.x + tool.sizeDelta.x, $"{view} and {name}");
                }
                if (!isInRow) Assert.AreEqual(desk.Hud.Terminal.BodyWidth, to, 0.01f);
                link.GetComponent<Button>().onClick.Invoke();
                Assert.AreEqual((TradeTerminalTab.Sailing, TacSimSailingPage.Runs), (desk.Hud.ActiveTradeTab, desk.Hud.Sailing.Page));
            }
        }

        /// <summary>A window that is too narrow for the row stands for longer words in it, such as the name of a port in `From Stickney only`.</summary>
        [Test]
        public void WhereTheRowHasNoRoomTheLinkStandsUnderIt_AndOverNothing()
        {
            using var desk = new Desk();
            var screen = new Vector2(1380f, 900f);
            ((RectTransform)desk.Hud.Terminal.Root.transform.parent).sizeDelta = screen;
            desk.Hud.Terminal.LayOut(screen);
            var link = desk.Part<RectTransform>(TacSimExchange.RunsName);
            float under = -desk.Part<RectTransform>("ExchangeRow").offsetMax.y;
            foreach (var view in new[] { TacSimTradeView.Spreads, TacSimTradeView.ForSale })
            {
                desk.Hud.OpenTerminal(TradeTerminalTab.Exchange, view: view);
                float top = under - link.anchoredPosition.y, into = -desk.Hud.Exchange.Into.offsetMax.y;
                Assert.AreEqual(desk.Hud.Terminal.BodyWidth, link.anchoredPosition.x + link.sizeDelta.x, 0.01f);
                if (view == TacSimTradeView.ForSale)
                {
                    Assert.AreEqual(0f, desk.Hud.Exchange.LineTaken);
                    Assert.GreaterOrEqual(into, top + link.sizeDelta.y, "the list begins under it");
                    continue;
                }
                Assert.AreEqual(into, top, 1.5f, "in the first line of the view");
                var legend = desk.Part<Text>("SpreadsView", "starts here").rectTransform;
                Assert.Less(legend.offsetMax.x, link.anchoredPosition.x);
            }
        }

        /// <summary>At 1600x900, with the letters of the font: the act is wider than it was, and the first column gave the room.</summary>
        [Test]
        public void NoNameOfARunWrapsInSpreads_ThoughTheActHasMoreRoom()
        {
            using var desk = new Desk();
            desk.Hud.OpenTerminal(TradeTerminalTab.Exchange, view: TacSimTradeView.Spreads);
            var columns = desk.Hud.Spreads.List.Table.Columns;
            var bold = new FontFile("IBMPlexSans-SemiBold");
            float longest = TacSimReference.MarketPortIds.SelectMany(from => TacSimReference.MarketPortIds.Where(to => to != from).Select(to =>
                bold.Width($"{TacSimTradeWords.ShortPort(from, null, TacSimReference.MarketPortIds)} → {TacSimTradeWords.ShortPort(to, null, TacSimReference.MarketPortIds)}", 13))).Max();
            Assert.LessOrEqual(longest + 22f, columns[0].Least - 2f * TacSimKitTable.Side, "the disk before it takes 22");
            Assert.LessOrEqual(new FontFile("IBMPlexSans-SemiBold").Width(TacSimRunWords.Add, 12) + 16f, columns[10].Least - 2f * TacSimKitTable.Side);
            Assert.AreEqual(1066f, columns.Sum(column => column.Least));
        }
    }
}
