using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using static TacSim.Tests.TacSimSpreadsTests;

namespace TacSim.Tests
{
    /// <summary>
    /// What the solar chart is drawn from: the places of the feed and of the reference, the surveys of the ground, the passage of a picked place,
    /// and the words for all of it. The frame is the recorded one, in which the ports of Mars lie on its moons.
    /// </summary>
    [TestFixture]
    internal sealed class TacSimChartDataTests
    {
        internal static TacSimSolarChartFrame Recorded() => TacSimSolarChartFrame.FromJson(ScreenStage.Fixture("chart/sky_chart.json"));

        private static string Said(IEnumerable<SolarChartPlace> places) => string.Join(", ", places.Select(place => $"{place.Venue}{(place.Route == null ? string.Empty : "+")}"));

        // ---- The places -------------------------------------------------------------------------------------

        [TestCase("mars", "stickney+, deimos, isidis")]
        [TestCase("phobos", "stickney+, deimos, isidis")]
        [TestCase("earth", "luna+")]
        [TestCase("saturn", "titan")]
        [TestCase("vesta", "rheasilvia+")]
        [TestCase("ceres", "ceres, ahuna+, commons+, juling+, kerwan+, occator+, urvara+")]
        [TestCase("juno", "")]
        public void EachBodyHasThePlacesOfItsMoons_AndThoseWithoutAFlight(string body, string places) =>
            CollectionAssert.AreEquivalent(places.Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries), Said(Recorded().PlacesAt(body)).Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries));

        [Test]
        public void ASiteIsOneByTheReference_AndNotByItsName()
        {
            var frame = Recorded();
            CollectionAssert.AreEquivalent(TacSimReference.SiteIds, frame.Places.Where(place => place.IsSite).Select(place => place.Venue));
            Assert.AreEqual(TacSimReference.PortIds.Count, frame.Places.Count);
            CollectionAssert.AreEqual(new[] { "ceres" }, frame.Places.Where(place => place.IsHere).Select(place => place.Venue));
            // One whose name has no word of a site in it, and a port whose name has one.
            frame.Routes.Add(new SolarChartRoute { To = "Marcia Rim", Venue = "marcia", Body = "vesta", About = null });
            var planned = frame.FindPlace("marcia rim");
            Assert.AreEqual(("marcia", "Marcia Rim", "vesta", false), (planned.Venue, planned.Name, planned.Body, planned.IsSite));
            Assert.AreEqual(2, frame.PlacesAt("vesta").Count);
        }

        [Test]
        public void WhatAPlaceIsComesFromTheServerAlone()
        {
            var frame = Recorded();
            Assert.AreEqual("Shipyard on Phobos, Mars", frame.FindPlace("Stickney Yards").About.Kind);
            Assert.AreEqual("Belt trading port, Ceres", frame.FindPlace("ceres").About.Kind);
            // No route leads there, so it has a row of its own in the frame, without a figure.
            var isidis = frame.FindPlace("isidis");
            Assert.AreEqual(("Isidis Concession", "mars", "Treaty enclave on Mars", true), (isidis.Name, isidis.Body, isidis.About.Kind, isidis.Route == null));
            // A port that a builder added is not in the reference.
            frame.OtherPorts.Add(new SolarChartOtherPort { Venue = "marcia", Name = "Marcia Drift" });
            Assert.AreEqual(("marcia", "Marcia Drift", true), (frame.FindPlace("marcia").Venue, frame.FindPlace("Marcia Drift").Name, frame.FindPlace("marcia").About == null));
            Assert.IsNull(frame.FindPlace("Rim"), "a part of a name is no name");
            Assert.IsNull(frame.FindPlace("mars"));
        }

        [Test]
        public void AMoonStandsAtItsPlanet_AndABodyHasACapital()
        {
            var frame = Recorded();
            Assert.AreEqual(("mars", "earth", "saturn", "juno"), (frame.PrimaryBodyId("phobos"), frame.PrimaryBodyId("luna"), frame.PrimaryBodyId("titan"), frame.PrimaryBodyId("juno")));
            Assert.AreEqual(("Juno", "Kirkwood"), (frame.NameOf("juno"), frame.NameOf("kirkwood")));
            // Without the moon in the frame the reference says where it is.
            Assert.AreEqual("mars", new TacSimSolarChartFrame().PrimaryBodyId("phobos"));
        }

        [Test]
        public void TheFiguresThatWereDropped()
        {
            var frame = Recorded();
            Assert.AreEqual(100.0, frame.FindPlace("stickney").Route.FullCargoTonnes);
            Assert.IsTrue(frame.FindWindowForPort("Ahuna Flank").IsTheSameEveryDay);
            Assert.IsFalse(frame.FindWindowForPort("Stickney Yards").IsTheSameEveryDay);
            Assert.IsTrue(new SolarChartWindow { Now = new SolarChartPassage() }.IsTheSameEveryDay, "the sky stands still");
            var raw = ScreenStage.Fixture("chart/sky_chart.json");
            raw["chart"]["bodies"][0]["period_days"] = JsonNode.Null;
            Assert.IsNull(TacSimSolarChartFrame.FromJson(raw).Bodies[0].PeriodDays);
            Assert.IsNotNull(frame.Bodies[0].PeriodDays);
        }

        // ---- The words --------------------------------------------------------------------------------------

        [Test]
        public void TheOwnTimeStandsFirst()
        {
            Assert.AreEqual("5 h 21 min (5.4 game days)", TacSimChartWords.Flight(462_258));
            Assert.AreEqual(("2 h 08 min", "4 min", "1 min"), (TacSimChartWords.Span(184_320), TacSimChartWords.Span(5_610), TacSimChartWords.Span(60)));
            Assert.AreEqual(("1.6 game hours", "1 game minute", "3 game minutes", "1.0 game days"), (TacSimChartWords.Game(5_610), TacSimChartWords.Game(60), TacSimChartWords.Game(170), TacSimChartWords.Game(86_400)));
            var window = Recorded().FindWindowForPort("Stickney Yards");
            Assert.AreEqual("in 11 d 6 h (270 game days)", TacSimChartWords.OnDay(window.Fastest.OffsetDays));
            Assert.AreEqual("today", TacSimChartWords.OnDay(window.Worst.OffsetDays));
            Assert.AreEqual("in 1 h 00 min (1 game day)", TacSimChartWords.OnDay(1));
        }

        [Test]
        public void TheSignalAndTheOrbit()
        {
            var frame = Recorded();
            Assert.AreEqual("signal 1 min 17 s one way (30 min 46 s of game time)", TacSimChartWords.Signal(frame.FindBody("phobos").LagSeconds.Value));
            Assert.AreEqual("signal 3 min 26 s one way (1 h 22 min of game time)", TacSimChartWords.Signal(frame.FindBody("titan").LagSeconds.Value));
            Assert.AreEqual("signal 2 s one way (45 s of game time)", TacSimChartWords.Signal(45));
            Assert.AreEqual("One orbit in 66 d 12 h (1,596 game days).", TacSimChartWords.Orbit(frame.FindBody("juno").PeriodDays.Value));
            Assert.AreEqual("3.70 AU", TacSimChartWords.Far(frame.FindBody("phobos").FromHereAu.Value));
        }

        [Test]
        public void CountsHaveTheirWords_AndNoGoodIsNamed()
        {
            Assert.AreEqual(("1 crew-day", "6 crew-days"), (TacSimChartWords.CrewDays(1), TacSimChartWords.CrewDays(6)));
            Assert.AreEqual(("1 port", "2 ports · 1 site", "3 sites", "no port"), (TacSimChartWords.Places(1, 0), TacSimChartWords.Places(2, 1), TacSimChartWords.Places(0, 3), TacSimChartWords.Places(0, 0)));
            Assert.AreEqual(("2 goods gain there", "1 good gains there", "no gain there"), (TacSimChartWords.Gains(2), TacSimChartWords.Gains(1), TacSimChartWords.Gains(0)));
        }

        // ---- The passage ------------------------------------------------------------------------------------

        private static TacSimTradeAndShipState AtCeres(JsonNode passage)
        {
            TacSimPassages.AnswersForTests = (_, _) => passage;
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(Frame(Ship()));
            return trade;
        }

        [Test]
        public void TheWayHomeOfASiteStandsByItself()
        {
            var ahuna = AtCeres(RecordedPortServer.Sample("port_passage_site.json")).Passages.To("ahuna");
            Assert.AreEqual((1, 1, 3, 1, 1000), (ahuna.BurnT, ahuna.HomeBurnT, ahuna.TankNeededT, ahuna.HomeCrewDays, ahuna.ThrottlePermille));
            Assert.IsNull(ahuna.TankLeftT, "she is short of it");
            var port = AtCeres(RecordedPortServer.Sample("port_passage.json")).Passages.To("stickney");
            Assert.IsNull(port.HomeBurnT ?? port.HomeCrewDays);
            Assert.AreEqual(108 - 51, port.TankLeftT);
        }

        [Test]
        public void WhatIsPickedOnTheSailingDeskIsOfThatPortAlone()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(Frame(Ship()));
            trade.PickTrip("stickney");
            trade.SelectedDestinationPort = "stickney";
            Assert.IsNull(trade.Passages.PickedFor("stickney"));
            trade.Passages.Arrive = "+8h";
            Assert.AreEqual(("+8h", (string)null, 1000), trade.Passages.PickedFor("stickney"));
            Assert.IsNull(trade.Passages.PickedFor("luna"));
            Assert.IsNull(trade.Passages.PickedFor(null));
        }

        // ---- The surveys ------------------------------------------------------------------------------------

        private static JsonNode GroundOf(string body, params string[] venues)
        {
            var frame = ScreenStage.Fixture("site/body_ground.json");
            frame["ground"]["body"] = JsonNode.FromString(body);
            var row = frame["ground"]["sites"][0].Clone();
            frame["ground"]["sites"] = JsonNode.NewArray();
            foreach (string venue in venues)
            {
                var site = row.Clone();
                site["venue"] = JsonNode.FromString(venue);
                site["site"] = JsonNode.FromString(TacSimReference.PortName(venue));
                frame["ground"]["sites"].Add(site);
            }
            return frame;
        }

        private static JsonNode Refusal(string title) => RecordedPortServer.Object(("title", JsonNode.FromString(title)));

        [Test]
        public void ACardAsksOnce_AndAgainWhenTheAnswerIsOld()
        {
            var asked = new List<string>();
            var surveys = new TacSimSurveys { Ask = body => { asked.Add(body); return true; } };
            Assert.AreEqual(PortSectionState.Loading, surveys.SurveyOf("vesta").State);
            for (int i = 0; i < 3; i++) surveys.Want("Vesta");
            CollectionAssert.AreEqual(new[] { "vesta" }, asked);
            surveys.Want("ceres");
            CollectionAssert.AreEqual(new[] { "vesta" }, asked, "one at a time");
            Assert.IsFalse(surveys.Take(GroundOf("vesta", "rheasilvia"), "ceres"), "the ground chart shows another body");
            CollectionAssert.AreEqual(new[] { "vesta", "ceres" }, asked);
            Assert.AreEqual("16 open", surveys.SurveyOf("vesta").SiteOf("Rheasilvia").Tenure);
            Assert.IsNull(surveys.SurveyOf("vesta").SiteOf("ahuna"));
            surveys.Want("vesta");
            Assert.AreEqual(2, asked.Count);
            surveys.Take(GroundOf("ceres", "ahuna"), null);
            Time.unscaledTime += TacSimSurveys.OldAfter;
            surveys.Want("vesta");
            Assert.AreEqual(3, asked.Count);
            Assert.AreEqual(PortSectionState.Data, surveys.SurveyOf("vesta").State, "the old one stays in view");
        }

        [Test]
        public void ARefusalKeepsTheWordsOfTheServer_AndBelongsToTheQuestionThatIsOut()
        {
            var surveys = new TacSimSurveys { Ask = _ => true };
            int changes = 0;
            surveys.OnChanged += () => changes++;
            surveys.Want("juno");
            Assert.IsFalse(surveys.Take(Refusal("The Registry has no survey of Juno."), null));
            Assert.AreEqual((PortSectionState.Refused, "The Registry has no survey of Juno."), (surveys.SurveyOf("juno").State, surveys.SurveyOf("juno").Trouble));
            Assert.AreEqual(1, changes);
            surveys.ChartAsks(null);
            surveys.Want("vesta");
            Assert.IsTrue(surveys.Take(Refusal("The Registry's survey cannot be read right now."), null), "the ground chart had asked first");
            Assert.AreEqual(PortSectionState.Loading, surveys.SurveyOf("vesta").State);
        }

        [Test]
        public void NoAnswerIsSaid_AndALateOneStillCounts()
        {
            bool isOnline = true;
            var surveys = new TacSimSurveys { Ask = _ => isOnline };
            surveys.Want("vesta");
            surveys.Tick();
            Assert.AreEqual(PortSectionState.Loading, surveys.SurveyOf("vesta").State);
            Time.unscaledTime += TacSimSurveys.NoAnswerAfter;
            surveys.Tick();
            Assert.AreEqual((PortSectionState.NoAnswer, TacSimSurveys.NoAnswer), (surveys.SurveyOf("vesta").State, surveys.SurveyOf("vesta").Trouble));
            Assert.IsFalse(surveys.Take(GroundOf("vesta", "rheasilvia"), null));
            Assert.AreEqual(PortSectionState.Data, surveys.SurveyOf("vesta").State);
            isOnline = false;
            surveys.Want("ceres");
            Assert.AreEqual(PortSectionState.NoAnswer, surveys.SurveyOf("ceres").State);
        }

        private static ScreenStage Stage(Action<ScreenStage> before = null)
        {
            var stage = new ScreenStage(new ScreenPicture { Before = before });
            stage.Pass(1000);
            stage.Server.Asked.Clear();
            return stage;
        }

        private static List<string> GroundQuestions(ScreenStage stage)
        {
            stage.Pass(1);
            var asked = stage.Server.Asked.Where(line => line.StartsWith("body.ground", StringComparison.Ordinal)).ToList();
            stage.Server.Asked.Clear();
            return asked;
        }

        [Test]
        public void TheGroundChartOpensOnThePickedSite_AndGOpensItWhereTheShipLies()
        {
            using var stage = Stage(one => one.Server.Frames["body.ground body"] = GroundOf("vesta", "rheasilvia"));
            stage.Hud.GroundChart.OpenAt("vesta", "rheasilvia");
            CollectionAssert.AreEqual(new[] { @"body.ground {""family"":""volatiles"",""body"":""vesta""}" }, GroundQuestions(stage));
            stage.Pass(200);
            Assert.AreEqual(("vesta", "rheasilvia"), (stage.Hud.GroundChart.CurrentFrame.Body, stage.Hud.GroundChart.SelectedSiteVenue));
            Assert.IsNotNull(stage.Hud.SolarMap.Surveys.SurveyOf("vesta").SiteOf("rheasilvia"), "the cards of the solar chart read it too");
            stage.Hud.GroundChart.SetOpen(false);
            stage.Hud.GroundChart.SetOpen(true);
            StringAssert.DoesNotContain("body\":", GroundQuestions(stage).Single());
            stage.Pass(200);
            Assert.AreEqual("ceres", stage.Hud.GroundChart.CurrentFrame.Body, "its own question replaces what it showed");
            Assert.AreEqual(7, stage.Hud.GroundChart.CurrentFrame.Sites.Count + 1);
        }

        [Test]
        public void AnAnswerFromBeforeItWasOpenedForAnotherBodyDoesNotDropThePick()
        {
            using var stage = Stage(one => one.Server.Frames["body.ground body"] = GroundOf("vesta", "rheasilvia"));
            stage.Hud.GroundChart.SetOpen(true);
            stage.Hud.GroundChart.SetOpen(false);
            stage.Hud.GroundChart.OpenAt("vesta", "rheasilvia");
            stage.Hud.GroundChart.ApplyGroundFrame(ScreenStage.Fixture("site/body_ground.json"));
            Assert.IsNull(stage.Hud.GroundChart.CurrentFrame);
            Assert.AreEqual("rheasilvia", stage.Hud.GroundChart.SelectedSiteVenue);
            stage.Pass(200);
            Assert.AreEqual(("vesta", "rheasilvia"), (stage.Hud.GroundChart.CurrentFrame.Body, stage.Hud.GroundChart.SelectedSiteVenue));
        }

        [Test]
        public void ASurveyForACardLeavesTheGroundChartAlone()
        {
            using var stage = Stage(one => one.Server.Frames["body.ground body"] = GroundOf("vesta", "rheasilvia"));
            stage.Hud.GroundChart.SetOpen(true);
            stage.Pass(200);
            var shown = stage.Hud.GroundChart.CurrentFrame;
            stage.Hud.SolarMap.Surveys.Want("vesta");
            stage.Pass(200);
            Assert.AreEqual(PortSectionState.Data, stage.Hud.SolarMap.Surveys.SurveyOf("vesta").State);
            Assert.AreSame(shown, stage.Hud.GroundChart.CurrentFrame);
            // She lands at Vesta: the question of the ground chart has no body, and its answer replaces Ceres.
            stage.Server.Frames["body.ground"] = GroundOf("vesta", "rheasilvia");
            stage.Hud.GroundChart.SelectFamily("metals");
            stage.Pass(200);
            Assert.AreEqual("vesta", stage.Hud.GroundChart.CurrentFrame.Body);
        }

        [Test]
        public void TheBlocksOfASiteStandOneByOne()
        {
            var frame = GroundOf("ceres", "ahuna");
            var row = frame["ground"]["sites"][0];
            foreach (var (key, count) in new[] { ("open_block_count", 5), ("commons_block_count", 4), ("claimed_block_count", 3), ("held_block_count", 4) }) row[key] = JsonNode.FromLong(count);
            row["passage_loaded"] = JsonNode.FromBool(true);
            row["best_grade_low"] = JsonNode.FromString("lean");
            var site = GroundChartFrame.FromJson(frame).Sites[0];
            Assert.AreEqual((9, 5, 4, 3, 4, true, "lean"), (site.FreeBlockCount, site.OpenBlockCount, site.CommonsBlockCount, site.ClaimedBlockCount, site.HeldBlockCount, site.IsAtLoad, site.BestGradeLow));
        }

        // ---- What the open chart asks for, and the way to the runs ------------------------------------------

        [Test]
        public void TheOpenChartFollowsThePlanAndThePapers()
        {
            using var stage = Stage();
            Assert.IsTrue(stage.Hud.Trade.ShipHoldCharterLocked, "the recorded ship is on a charter");
            stage.Hud.SolarMap.SetOpen(true);
            stage.Pass(1000);
            CollectionAssert.Contains(stage.Server.Asked, @"port.fleet {""sections"":[""hulls""]}");
            Assert.IsTrue(stage.Server.Asked.Any(line => line.StartsWith("port.finance", StringComparison.Ordinal) && line.Contains("\"coop\"")), string.Join("\n", stage.Server.Asked));
        }

        [Test]
        public void TheWayToTheRunsShowsThoseFromHereToThatPort()
        {
            var root = new GameObject("ChartToSpreads");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                hud.BuildHud();
                hud.ShowLoginOverlay(false);
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(Frame(Ship()));
                trade.ObserveSkyChart(Recorded());
                hud.SolarMap.SetOpen(true);
                hud.OpenSpreadsTo("Stickney Yards");
                Assert.IsFalse(hud.SolarMap.IsOpen);
                Assert.IsTrue(hud.IsTradePanelOpen && hud.Exchange.View == TacSimTradeView.Spreads && hud.Spreads.FromHereOnly);
                CollectionAssert.IsNotEmpty(hud.Spreads.Runs);
                foreach (var run in hud.Spreads.Runs) Assert.AreEqual(("ceres", "stickney"), (run.From, run.To));
            }
            finally
            {
                TacSimSecondPress.DropWaiting();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
    }
}
