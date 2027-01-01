using System;
using System.Linq;
using System.Text.RegularExpressions;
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
    /// <summary>The page Tonight of the tab Sailing plan: the ways in and out, the list of its runs, how it adds to the plan, and where its parts stand.</summary>
    [TestFixture]
    internal sealed class TacSimNightViewTests
    {
        private const string IceToStickney = NightRig.IceToStickney;
        private static TacSimRunsView RunsOf(NightRig rig) => (TacSimRunsView)rig.Hud.Sailing.ViewOf(TacSimSailingPage.Runs);

        // ---- The ways in and out --------------------------------------------------------------------------------------

        [Test]
        public void AnOpenedRunLeadsToItsNight_WithTheHourOfThePageRuns_AndBack()
        {
            using var rig = new NightRig();
            rig.Hud.Sailing.Show(TacSimSailingPage.Runs);
            var runs = RunsOf(rig);
            StringAssert.Contains(TacSimRunWords.NotOpened, runs.Words);
            runs.BackAt("11:40");
            StringAssert.Contains(TacSimRunWords.NotOpenedForNight, runs.Words);
            runs.Open(IceToStickney);
            NightRig.Wait();
            // Some minutes go by before the press.
            TacSimOwnTime.NowForTests = NightRig.Now + 300L;
            runs.Card.Frame.ButtonOf(TacSimRunCard.NightId).Button.onClick.Invoke();
            Assert.AreEqual(TacSimSailingPage.Tonight, rig.Hud.Sailing.Page);
            Assert.AreEqual((IceToStickney, "11:40", NightRig.Now + 8L * 3_600L + 660L), (rig.Night.RunKey, rig.Night.Hour, rig.Night.BackUtc));
            StringAssert.Contains("in 8 h 06 min", rig.Words);
            Assert.AreEqual("11:40", rig.Page.HourField.Input.text);
            rig.Press(TacSimNightView.BackName);
            Assert.AreEqual((TacSimSailingPage.Runs, IceToStickney), (rig.Hud.Sailing.Page, runs.Opened));
            CollectionAssert.IsEmpty(rig.Sent);
        }

        [Test]
        public void EachRunThatCanBePlannedLeadsThere_WhateverTimeIsPicked()
        {
            using var rig = new NightRig();
            rig.Hud.Sailing.Show(TacSimSailingPage.Runs);
            var runs = RunsOf(rig);
            runs.Open(IceToStickney);
            Assert.AreEqual(TacSimRunWords.PlanTheNight, runs.Card.Frame.ButtonOf(TacSimRunCard.NightId).Says);
            runs.Pick(TacSimRunTime.AnHour);
            Assert.IsNotNull(runs.Card.Frame.ButtonOf(TacSimRunCard.NightId));
            runs.Open("volatiles:ceres:deimos");
            Assert.IsNull(runs.Card.Frame.ButtonOf(TacSimRunCard.NightId), "no flight leads there");
        }

        [Test]
        public void ThePageOpensWithoutARun_AndPicksNone()
        {
            using var rig = new NightRig();
            Assert.IsNull(rig.Night.RunKey);
            StringAssert.Contains(TacSimNightWords.PickOne, rig.Words);
            Assert.IsFalse(rig.Page.Add.Root.gameObject.activeSelf);
            foreach (string part in new[] { "NightLoad", "NightField_Short", "NightField_Arrive", "NightField_OnArrival", "NightTable" }) Assert.IsFalse(rig.Part<Transform>(part).gameObject.activeSelf, part);
            rig.Hud.ResetSessionState();
            rig.Hud.OpenTonight(IceToStickney, "11:40", NightRig.Now + 500L);
            rig.Hud.ResetSessionState();
            Assert.AreEqual(((string)null, string.Empty, (long?)null), (rig.Night.RunKey, rig.Night.Hour, rig.Night.BackUtc), "another character plays");
        }

        // ---- The list of the runs ---------------------------------------------------------------------------------------

        [Test]
        public void TheListHasTheOrderAndTheFiguresOfThePageRuns_AndNoneIsMarked()
        {
            using var rig = new NightRig();
            rig.Press(TacSimNightView.RunsName);
            Assert.IsTrue(rig.Page.Picker.IsOpen);
            var rows = TacSimNightWords.Picks(rig.Look, false).Single().Rows;
            CollectionAssert.AreEqual(TacSimSpreads.Runs(rig.Trade, true, null, TacSimSpreadOrder.ByFlight).Select(run => run.Key), rows.Select(row => row.Id));
            Assert.IsFalse(rows.Exists(row => row.IsOfQuest || row.Ink != TacSimKitInk.Quiet || row.Word != null));
            var ice = rows.Single(row => row.Id == IceToStickney);
            Assert.AreEqual(("Stickney Yards · water ice", "buy at 100, sells at 200 · buyer takes 3,000 t", "5 h 21 min · 56 t", (string)null), (ice.Words, ice.Second, ice.Figure, ice.WhyOff));
            var far = rows.Single(row => row.Id == "volatiles:ceres:deimos");
            Assert.AreEqual(("No route from Ceres Freeport, so no flight and nothing to work out.", "no flight"), (far.Second, far.WhyOff));
            rig.Press($"NightRunList_{IceToStickney}");
            Assert.AreEqual((false, IceToStickney), (rig.Page.Picker.IsOpen, rig.Night.RunKey));
        }

        [Test]
        public void EscClosesTheList_ThenTheWindow()
        {
            using var rig = new NightRig();
            rig.Press(TacSimNightView.RunsName);
            rig.Hud.LeaveTradeTerminal();
            Assert.AreEqual((false, true, TacSimSailingPage.Tonight), (rig.Page.Picker.IsOpen, rig.Hud.IsTradePanelOpen, rig.Hud.Sailing.Page));
            rig.Hud.LeaveTradeTerminal();
            Assert.IsFalse(rig.Hud.IsTradePanelOpen);
            // It goes with the page too.
            rig.Hud.OpenTonight();
            NightRig.Wait();
            rig.Press(TacSimNightView.RunsName);
            rig.Hud.Sailing.Show(TacSimSailingPage.Departure);
            rig.Hud.OpenTonight();
            Assert.IsFalse(rig.Page.Picker.IsOpen);
        }

        [Test]
        public void AnHourThatPassedSinceThePageWasDrawnAddsNothing()
        {
            using var rig = new NightRig().Picks(hour: "11:40");
            rig.Arrives(TacSimNight.Back);
            NightRig.Wait();
            TacSimOwnTime.NowForTests = NightRig.Now + 9L * 3_600L;
            rig.Page.Add.Button.onClick.Invoke();
            Assert.AreEqual((0, TacSimSailingPage.Tonight), (rig.Hud.PlanDraft.Orders.Count, rig.Hud.Sailing.Page));
        }

        // ---- To the plan --------------------------------------------------------------------------------------------------

        [Test]
        public void OnePressPutsTheOrdersUnderToFile_OnceAndNotTwice_AndSendsNothing()
        {
            using var rig = new NightRig().Picks(hour: "11:40");
            rig.Arrives(TacSimNight.Back);
            string[] lines = rig.Lines, rows = rig.Page.List.Table.Shown.Skip(1).ToArray();
            for (int i = 0; i < 10; i++) rig.Hud.DrawTerminal();
            CollectionAssert.IsEmpty(rig.Hud.PlanDraft.Orders, "the page shows them with a draft of its own");
            var add = rig.Page.Add.Button;
            rig.AddIt();
            Assert.AreEqual((TacSimSailingPage.Plan, TacSimPlanDraft.Stage.Draft, "Tonight: water ice → Stickney Yards"), (rig.Hud.Sailing.Page, rig.Hud.PlanDraft.State, rig.Hud.PlanDraft.Label));
            CollectionAssert.AreEqual(lines.Select(line => "+ship/order " + line), PassageFeed.Added(rig.Hud));
            Assert.AreEqual(NightRig.Now + 8L * 3_600L + 660L, rig.Hud.PlanDraft.Orders[3].ArrivesUtc);
            // Each row read there as it reads here: the sentence, and where and when it runs.
            string Flat(string row) => Regex.Replace(row ?? string.Empty, @"\s+", " ");
            for (int i = 0; i < 5; i++) StringAssert.StartsWith(Flat(rows[i]).TrimEnd(' ', '|'), Flat(rig.Hud.RowOf($"new{i}")));
            add.onClick.Invoke();
            Assert.AreEqual(5, rig.Hud.PlanDraft.Orders.Count, "a double click");
            rig.Hud.OpenTonight();
            Assert.AreEqual(((string)null, "11:40"), (rig.Night.RunKey, rig.Night.Hour), "the hour stays");
            Assert.IsFalse(rig.Page.Add.Root.gameObject.activeSelf);
            CollectionAssert.IsEmpty(rig.Sent);
        }

        [Test]
        public void WhatCouldNotBeAddedStays()
        {
            using var rig = new NightRig().Picks();
            var add = rig.Page.Add.Button;
            NightRig.Wait();
            // The plan is full since the page was drawn.
            rig.Hud.ReadHulls(HullsFeed.With(HullsFeed.Plan("running", 0, Enumerable.Range(1, 14).Select(i => HullsFeed.Step(i, "buy", HullsFeed.Buy("metals", 1), "ceres")).ToArray())));
            add.onClick.Invoke();
            Assert.AreEqual((IceToStickney, 0, TacSimSailingPage.Tonight), (rig.Night.RunKey, rig.Hud.PlanDraft.Orders.Count, rig.Hud.Sailing.Page));
        }

        [Test]
        public void TheRunGoesWithTheShipAndThePort_AndTheHourStays()
        {
            using var rig = new NightRig().Picks(hour: "11:40");
            rig.Feed(Frame(Ship().Replace("#99", "#100"), venue: null, aboardAt: "ceres"));
            Assert.IsNull(rig.Night.RunKey, "another ship has another hold");
            Assert.AreEqual("11:40", rig.Night.Hour);
        }

        // ---- Where no night starts ------------------------------------------------------------------------------------------

        [Test]
        public void WhereNoRunStartsThePageSaysWhy_AndNothingElse()
        {
            using var rig = new NightRig();
            void Lies(string port, string state, string voyage = "null")
            {
                var frame = Frame(Ship(port, state: state), venue: null);
                frame["ship"]["berth_state"] = JsonNode.FromString(state);
                frame["ship"]["voyage"] = JsonNode.Parse(voyage);
                if (state == "settled") rig.Trade.StandAboard("#99", false, true, port);
                rig.Feed(frame);
            }
            string head = $"‹ Runs from here\n{TacSimNightWords.Title}\n{TacSimNightWords.About}\n";
            string Rest() => string.Join("\n", rig.Page.Words.Replace(head, string.Empty).Split('\n').OrderBy(line => line, StringComparer.Ordinal));
            Lies(null, "under_way", @"{""status"":""under_way"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards"",""eta_real_seconds"":7200}");
            Assert.AreEqual("Open the plan\nRuns start where the ship lies. It docks at 05:29 (12:29 UTC) today.", Rest());
            NightRig.Wait();
            rig.Page.Act.Button.onClick.Invoke();
            Assert.AreEqual(TacSimSailingPage.Plan, rig.Hud.Sailing.Page);
            rig.Hud.OpenTonight();
            Lies("ahuna_port", "settled");
            Assert.AreEqual($"Departure\n{TacSimRunWords.AtAPad}", Rest());

            using var bare = new NightRig(Frame("null"), isAboard: false);
            StringAssert.Contains(TacSimTreasury.NoCharter, bare.Words);
            NightRig.Wait();
            bare.Page.Act.Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "ui:open_coop_enrol" }, bare.Sent);

            using var poor = new NightRig();
            poor.Feed(Frame(Ship(), venue: null, aboardAt: "ceres", change: JsonNode.Parse(@"{""metals"":{""ceres"":{}},""volatiles"":{""ceres"":{}}}")));
            StringAssert.Contains(TacSimRunWords.NoGain, poor.Words);
        }

        [Test]
        public void WithoutAChartThePageAsksOnce_AndThePlayerCanAskAgain()
        {
            using var rig = new NightRig(charted: false).Picks();
            for (int i = 0; i < 20; i++)
            {
                Time.unscaledTime += 1.1f;
                rig.Page.Follow();
            }
            Assert.AreEqual(1, rig.Charts);
            StringAssert.Contains(TacSimSpreadsView.NoAnswer, rig.Words);
            NightRig.Wait();
            rig.Page.TryAgain.Button.onClick.Invoke();
            Assert.AreEqual(2, rig.Charts);
            rig.Chart();
            rig.Hud.DrawTerminal();
            StringAssert.DoesNotContain(TacSimKitList.TryAgain, rig.Words);
        }

        [Test]
        public void AWreckHasItsWordOnTheButton_AndTheFieldsStay()
        {
            using var rig = new NightRig().Picks();
            var space = new GameObject("Space").AddComponent<TacSim.Space.SpaceFlightController>();
            space.transform.SetParent(rig.Hud.transform, false);
            space.BuildSpaceStage(null);
            space.ApplyCockpitWithOrders(JsonNode.Parse(@"{""seated"":true,""hull_pct"":0}"));
            rig.Hud.BindSpaceStage(space);
            rig.Hud.DrawTerminal();
            Assert.AreEqual(("Hull wrecked", false), (rig.Page.Add.Says, rig.CanAdd));
            Assert.AreEqual("85", rig.Page.LoadField.Input.text);
        }

        // ---- How it stands ------------------------------------------------------------------------------------------------

        [Test]
        public void UnderTheBandOfTheQuestTheButtonStays_AndTheListScrolls()
        {
            using var rig = new NightRig(isAboard: false).Picks(hour: "11:40");
            rig.Files("held", HullsFeed.Step(1, "depart", HullsFeed.Depart("stickney"), "ceres"));
            Assert.AreEqual(6, rig.Lines.Length);
            foreach (var size in new[] { new Vector2(1066f, 617f), new Vector2(1066f, 563f) })
            {
                rig.Page.Draw(size);
                float room = size.y - 42f;
                Assert.AreEqual((536f, 530f), (rig.Page.Right.anchoredPosition.x, rig.Page.Right.sizeDelta.x));
                Rect Of(RectTransform part) => new Rect(part.anchoredPosition.x, -part.anchoredPosition.y, part.sizeDelta.x, part.sizeDelta.y);
                var add = Of(rig.Page.Add.Root);
                Assert.AreEqual(530f, add.width);
                float under = rig.Page.Right.GetComponentsInChildren<Text>().Where(text => text.text == TacSimNightWords.UnderAdd).Select(text => -text.rectTransform.offsetMin.y).Single();
                Assert.AreEqual(room, under, 0.5f, "the last line ends at the lower edge");
                Assert.Less(add.yMax, under);
                float list = rig.Part<RectTransform>("NightTable").sizeDelta.y;
                Assert.Greater(rig.Page.List.Needs, list, "the rows scroll");
                // Nothing of the words lies under the button.
                float words = rig.Page.Right.GetComponentsInChildren<Text>().Where(text => text.text == TacSimNightWords.NoLimit).Select(text => -text.rectTransform.offsetMin.y).Single();
                Assert.LessOrEqual(words, add.yMin);
            }
        }

        /// <summary>At the letters of the font, which the tests have not got: all six choices and the three fields beside each other have room.</summary>
        [Test]
        public void TheChoicesAndTheFieldsHaveRoomInTheirColumn()
        {
            var bold = new FontFile("IBMPlexSans-SemiBold");
            using var rig = new NightRig().Picks();
            var words = TacSimNightWords.Arrivals(rig.Look).Select(choice => choice.Words).ToList();
            Assert.AreEqual(6, words.Count);
            Assert.LessOrEqual(words.Sum(word => bold.Width(word, 13) + 22f) + 5f * 2f + 6f, 500f);
            var (run, load, limit) = (rig.Part<RectTransform>($"{TacSimNightView.RunsName}"), rig.Page.LoadField.Root, rig.Page.BuyLimitField.Root);
            Assert.AreEqual((0f, 240f, 248f, 92f, 348f, 152f), (run.anchoredPosition.x, run.sizeDelta.x, load.anchoredPosition.x, load.sizeDelta.x, limit.anchoredPosition.x, limit.sizeDelta.x));
        }

        [Test]
        public void TheWordsAreAboutTheShip_WithoutAnAdviceOrAPromise()
        {
            foreach (bool isAboard in new[] { true, false })
            {
                using var rig = new NightRig(isAboard: isAboard).Picks(hour: "06:00");
                rig.Press(TacSimNightView.RunsName);
                foreach (string word in new[] { "she", "her", "he", "his", "best", "spent", "spend", "weapon", "recommended", "should" }) StringAssert.DoesNotMatch($@"(?i)\b{word}\b", rig.Words);
                Assert.IsFalse(rig.Part<Transform>("NightView").GetComponentsInChildren<Graphic>(false).Any(one => one.color.Equals(TacSimPalette.Amber)), "a night is no step of a quest");
            }
        }

        [Test]
        public void ItIsDrawnAgainOnlyWhenAWordIsAnotherOne()
        {
            using var rig = new NightRig().Picks(hour: "11:40");
            rig.At(NightRig.Now + 1L);
            int drawn = rig.Page.List.Drawings;
            rig.At(NightRig.Now + 2L);
            Assert.AreEqual(drawn, rig.Page.List.Drawings);
            rig.At(NightRig.Now + 61L);
            Assert.Greater(rig.Page.List.Drawings, drawn);
            StringAssert.Contains("in 8 h 10 min", rig.Words);
        }

        [Test]
        public void InAMatchOfTheSimulatorItOpensAsTheOtherPagesDo()
        {
            var seat = ScreenPictures.All.First(one => one.Id == "cockpit-seat");
            using var stage = new ScreenStage(seat);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in seat.Go) way(stage);
            stage.Pass(ScreenStage.SettleMs);
            stage.Game.ExecutePlayerCommand("ui:open_tonight");
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual((true, TacSimSailingPage.Tonight), (stage.Hud.IsTradePanelOpen, stage.Hud.Sailing.Page));
            StringAssert.Contains(TacSimNightWords.PickOne, stage.Hud.NightPage.Words, "the ship lies at its berth meanwhile");
        }

        [Test]
        public void ThePaletteFindsIt()
        {
            using var stage = new ScreenStage(ScreenPictures.All.First(one => one.Id == "sailing-runs"));
            stage.Pass(ScreenStage.SettleMs);
            foreach (string typed in new[] { "tonight", "night", "log off", "away", "sleep" })
            {
                stage.Hud.CommandPalette.SetOpen(true);
                stage.Hud.CommandPalette.SetQuery(typed);
                CollectionAssert.Contains(stage.Hud.CommandPalette.GetFilteredTitlesSnapshot(), TacSimNightWords.Title, typed);
            }
            stage.Hud.CommandPalette.SetQuery("tonight");
            Assert.AreEqual(TacSimNightWords.Title, stage.Hud.CommandPalette.SelectedEntryTitle);
            Assert.IsTrue(stage.Hud.CommandPalette.ExecuteSelected());
            Assert.AreEqual((true, TacSimSailingPage.Tonight), (stage.Hud.IsTradePanelOpen, stage.Hud.Sailing.Page));
        }
    }
}
