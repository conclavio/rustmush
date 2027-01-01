using System;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using static TacSim.Tests.TacSimSpreadsTests;

namespace TacSim.Tests
{
    /// <summary>What the page Tonight plans: its orders, which arrival the ship can keep, its hours, and what it says of them.</summary>
    [TestFixture]
    internal sealed class TacSimNightTests
    {
        private const long Hour = 3_600L;
        private const string IceToStickney = NightRig.IceToStickney;
        private static string Fill(string good) => $@"""kind"": ""buy"", ""good"": ""{good}"", ""qty"": ""fill""";

        // ---- The orders ---------------------------------------------------------------------------------------------

        [TestCase(TacSimNight.Soonest, TacSimNight.Hold, "105", "180", "buy volatiles 85 short=hold max=105", "depart stickney", "sell volatiles 85 short=partial min=180")]
        [TestCase("+8h", TacSimNight.Hold, "105", "180", "buy volatiles 85 short=hold max=105", "depart stickney arrive=+8h", "sell volatiles 85 short=partial min=180")]
        [TestCase(TacSimNight.Back, TacSimNight.Hold, "105", "180", "buy volatiles 85 short=hold max=105", "depart stickney arrive=18:40", "sell volatiles 85 short=partial min=180")]
        [TestCase(TacSimNight.Soonest, TacSimNight.Part, "99", "", "buy volatiles 85 short=partial max=99", "depart stickney", "sell volatiles 85 short=partial")]
        [TestCase(TacSimNight.Soonest, TacSimNight.Hold, "", "", "buy volatiles 85 short=hold", "depart stickney", "sell volatiles 85 short=partial")]
        public void ItWritesFiveOrders(string arrival, string onShort, string buyLimit, string saleLimit, string buy, string depart, string sell)
        {
            using var rig = new NightRig().Picks(hour: "11:40");
            (rig.Night.Arrival, rig.Night.Short) = (arrival, onShort);
            rig.Night.TypeBuyLimit(buyLimit);
            rig.Night.TypeSaleLimit(saleLimit);
            CollectionAssert.AreEqual(new[] { buy, "buy propellant fill short=partial", "buy provisions fill short=partial", depart, sell }, rig.Lines);
        }

        [Test]
        public void TheLimitsAreThoseOfARunOnThePageRuns_UntilThePlayerTypesThem()
        {
            using var rig = new NightRig().Picks();
            Assert.AreEqual(("85", "105", "180"), (rig.Look.Load, rig.Look.BuyLimit, rig.Look.SaleLimit));
            StringAssert.Contains("Today 100 cr. The limit is 5% over it, in whole credits.", rig.Words);
            StringAssert.Contains("Today 200 cr by the bulletin. The limit is 10% under it, in whole credits. What does not sell stays aboard, and the plan goes on. Then the ship waits at the berth.", rig.Words);
            NightRig.Type(rig.Page.LoadField, "60");
            NightRig.Type(rig.Page.BuyLimitField, "103");
            // A new bulletin changes what nobody typed, and nothing else.
            rig.Feed(Frame(Ship(), venue: null, aboardAt: "ceres", change: JsonNode.Parse(@"{""volatiles"":{""ceres"":{""ask"":[11000,900]},""stickney"":{""bid"":[30000,3000]}}}")));
            Assert.AreEqual(("60", "103", "270"), (rig.Look.Load, rig.Look.BuyLimit, rig.Look.SaleLimit));
            StringAssert.Contains("Today 110 cr. ", rig.Words);
            StringAssert.DoesNotContain("5% over it", rig.Words, "it is not any more");
            StringAssert.Contains("10% under it", rig.Words);
            NightRig.Type(rig.Page.SaleLimitField, "250");
            StringAssert.DoesNotContain("10% under it", rig.Words);
            // Another run fills them anew, and the same one does not.
            rig.Page.Pick(IceToStickney);
            Assert.AreEqual("60", rig.Look.Load);
            rig.Page.Pick(NightRig.MetalsToStickney);
            Assert.AreEqual(("100", "210", "252"), (rig.Look.Load, rig.Look.BuyLimit, rig.Look.SaleLimit));
        }

        [Test]
        public void APlanThatEndsElsewhereBeginsWithTheWayBack()
        {
            using var rig = new NightRig().Picks();
            rig.Files("running", HullsFeed.Step(1, "depart", HullsFeed.Depart("stickney"), "ceres"));
            Assert.AreEqual(6, rig.Lines.Length);
            CollectionAssert.AreEqual(new[] { "depart ceres", "buy volatiles 85 short=hold max=105" }, rig.Lines.Take(2));
            Assert.IsTrue(rig.CanAdd);
            // Nothing in them fuels the ship for it, and it can lie there with an empty tank.
            StringAssert.Contains("No order buys fuel and provisions for the flight back to Ceres Freeport.", rig.Words);
            rig.Files("running", HullsFeed.Step(1, "depart", HullsFeed.Depart("stickney"), "ceres"), HullsFeed.Step(2, "fill", Fill("propellant"), "stickney"));
            StringAssert.Contains("No order buys provisions for the flight back", rig.Words);
            rig.Files("running", HullsFeed.Step(1, "depart", HullsFeed.Depart("stickney"), "ceres"), HullsFeed.Step(2, "fill", Fill("propellant"), "stickney"), HullsFeed.Step(3, "fill", Fill("provisions"), "stickney"));
            StringAssert.DoesNotContain("No order buys", rig.Words);
            // A departure under "To file" ends there, and what the filed plan fills is for that one.
            rig.Files("running", HullsFeed.Step(1, "fill", Fill("propellant"), "ceres"));
            rig.Hud.PlanDraft.Add("Out", new[] { "+ship/order buy provisions fill", "+ship/order depart stickney" });
            rig.Hud.DrawTerminal();
            Assert.AreEqual("depart ceres", rig.Lines[0]);
            StringAssert.Contains("No order buys fuel and provisions for the flight back to Ceres Freeport.", rig.Words);
            rig.Hud.PlanDraft.Add("Fill", new[] { "+ship/order buy propellant fill" });
            rig.Hud.DrawTerminal();
            StringAssert.Contains("No order buys provisions for the flight back", rig.Words);
            rig.Hud.PlanDraft.Close();
            rig.Files("running");
            StringAssert.DoesNotContain("No order buys", rig.Words, "the ship lies here");
            // No passage leads back from Aitken Highport.
            rig.Files("running", HullsFeed.Step(1, "depart", HullsFeed.Depart("luna"), "ceres"));
            Assert.IsFalse(rig.CanAdd);
            StringAssert.Contains("The plan ends at Aitken Highport, and no passage goes from there back to Ceres Freeport.", rig.Words);
        }

        // ---- The hour when the player is back -----------------------------------------------------------------------

        [Test]
        public void TheHourStaysThatMoment_AndIsSentInUtc()
        {
            using var rig = new NightRig().Picks(hour: "11:40");
            rig.Arrives(TacSimNight.Back);
            long back = NightRig.Now + 8L * Hour + 11L * 60L;
            long? There() => rig.Look.Orders[3].ArrivesUtc;
            Assert.AreEqual((back, "depart stickney arrive=18:40"), (There(), rig.Lines[3]));
            StringAssert.Contains("your time · in 8 h 11 min", rig.Words);
            rig.At(NightRig.Now + 4L * 60L);
            Assert.AreEqual((back, "depart stickney arrive=18:40"), (There(), rig.Lines[3]));
            StringAssert.Contains("your time · in 8 h 07 min", rig.Words);
        }

        [Test]
        public void OverMidnightAndOverAChangeOfTheClockItIsStillThatMoment()
        {
            // 23:30 on the evening before the clock goes back an hour, at 02:00 for a player who is 7 h behind UTC until then.
            long evening = 20_000L * 86_400L + 6L * Hour + 30L * 60L;
            var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
                TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 1), TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), DateTimeOffset.FromUnixTimeSeconds(20_000L * 86_400L).Month, DateTimeOffset.FromUnixTimeSeconds(20_000L * 86_400L).Day));
            using var rig = new NightRig();
            (TacSimOwnTime.ZoneMinutesForTests, TacSimOwnTime.ZoneForTests) = (null, TimeZoneInfo.CreateCustomTimeZone("sample", TimeSpan.FromHours(-8), "sample", "sample", "sample", new[] { rule }));
            TacSimOwnTime.NowForTests = evening;
            rig.Picks(hour: "07:30");
            rig.Arrives(TacSimNight.Back);
            // Nine hours later by the clock of this computer, and not eight.
            long back = evening + 9L * Hour;
            Assert.AreEqual(back, rig.Look.BackUtc);
            StringAssert.Contains("in 9 h 00 min · tomorrow", rig.Words);
            rig.At(evening + 2L * Hour);
            Assert.AreEqual((back, "depart stickney arrive=15:30"), (rig.Look.Orders[3].ArrivesUtc, rig.Lines[3]));
            StringAssert.DoesNotContain("tomorrow", rig.Words, "it is that day now");
        }

        [Test]
        public void AnHourThatHasPassed_OrNearlyHas_IsNotThatOfTomorrow()
        {
            using var rig = new NightRig().Picks(hour: "03:30");
            StringAssert.Contains(TacSimRunWords.HourIsOver, rig.Words, "an order for it would be refused on the next page");
            Assert.IsFalse(rig.IsOn(TacSimNight.Back));
            Assert.IsTrue(rig.CanAdd, "the soonest arrival needs no hour");
            NightRig.Type(rig.Page.HourField, "11:40");
            rig.Arrives(TacSimNight.Back);
            Assert.IsTrue(rig.CanAdd);
            rig.At(NightRig.Now + 9L * Hour);
            StringAssert.Contains(TacSimRunWords.HourIsOver, rig.Words);
            Assert.IsFalse(rig.CanAdd, "the picked arrival is gone, and nothing takes its place");
            Assert.AreEqual(TacSimNight.Back, rig.Night.Arrival);
            NightRig.Type(rig.Page.HourField, "7");
            StringAssert.Contains(TacSimRunWords.NoHour, rig.Words);
        }

        [Test]
        public void TheHourOfThePageRunsComesWithItsMoment()
        {
            using var rig = new NightRig();
            rig.Hud.OpenTonight(IceToStickney, "03:40", NightRig.Now + 11L * 60L);
            StringAssert.Contains("in 11 min", rig.Words);
            TacSimOwnTime.NowForTests = NightRig.Now + 20L * 60L;
            rig.Hud.OpenTonight(IceToStickney, "03:40", NightRig.Now + 11L * 60L);
            StringAssert.Contains(TacSimRunWords.HourIsOver, rig.Words, "and not tomorrow at 03:40");
        }

        // ---- Which arrival the ship can keep --------------------------------------------------------------------------

        [Test]
        public void WhatIsShorterThanTheFlightWithWhatIsAboardIsOff_AndTheReasonStandsUnderTheSegments()
        {
            using var rig = new NightRig().Picks(hour: "08:20");
            // 4 h 10 min with what is aboard, 5 h 21 min with a full hold, and the player is back in 4 h 51 min.
            CollectionAssert.AreEqual(new[] { true, false, true, true, true, true }, new[] { TacSimNight.Soonest, "+4h", "+6h", "+8h", "+10h", TacSimNight.Back }.Select(rig.IsOn));
            Assert.AreEqual(("4 h", "When I am back"), (rig.ArrivalWord("+4h"), rig.ArrivalWord(TacSimNight.Back)));
            StringAssert.Contains("4 h is too short: with what is aboard now the flight takes 4 h 10 min.", rig.Words);
            rig.Arrives(TacSimNight.Back);
            StringAssert.Contains("With a full hold the soonest takes 5 h 21 min. If the ship leaves too late for 08:20, it sails as soon as it can and may burn all the fuel that it can spare.", rig.Words);
            Assert.IsTrue(rig.CanAdd);
            rig.Arrives("+6h");
            StringAssert.DoesNotContain("With a full hold the soonest", rig.Words);
            // A second too early for any flight.
            NightRig.Type(rig.Page.HourField, "07:10");
            Assert.IsFalse(rig.IsOn(TacSimNight.Back));
            StringAssert.Contains("The ship cannot be at Stickney Yards by 07:10 (14:10 UTC) today. With a full hold the soonest is about 08:50 (15:50 UTC) today.", rig.Words);
        }

        [Test]
        public void AnArrivalBetweenTheTwoTimesIsOn_AndSaysWhatItCanCost()
        {
            using var rig = new NightRig().Picks();
            // Less is aboard, so that 4 h lie between the two flights.
            var chart = TacSim.Space.TacSimSolarChartFrame.FromJson(JsonNode.Parse(@"{""vantage"":{""port"":""Ceres Freeport"",""body"":""ceres"",""load"":""aboard""},""bodies"":[],""routes"":[{""to"":""Stickney Yards"",""venue"":""stickney"",""body"":""phobos"",""loaded"":{""total_s"":300000,""burn_t"":30,""crew_days"":4},""full"":{""total_s"":462258,""burn_t"":56,""crew_days"":6}}]}"));
            rig.Hud.SolarMap.ApplyChartFrame(chart);
            rig.Trade.ObserveSkyChart(chart);
            rig.Hud.DrawTerminal();
            rig.Arrives("+4h");
            Assert.IsTrue(rig.CanAdd);
            StringAssert.Contains("With a full hold the soonest takes 5 h 21 min. If the ship cannot be there in time, it goes as fast as it can, and that can take all the fuel that it can spare.", rig.Words);
            StringAssert.Contains("It docks there about 08:50 (15:50 UTC) today, after 5 h 21 min", rig.Words, "with this load it cannot be there in 4 h");
        }

        [Test]
        public void WithOrdersBeforeIt_AndWithoutTheOwnLoad_NoSpanGoesOff()
        {
            using var rig = new NightRig().Picks();
            Assert.IsFalse(rig.IsOn("+4h"));
            rig.Files("running", HullsFeed.Step(1, "sell metals", HullsFeed.Sell("metals"), "ceres"));
            Assert.IsTrue(rig.IsOn("+4h"), "the load of that departure is not known");
            StringAssert.DoesNotContain("too short", rig.Words);
            using var far = new NightRig(isOwnLoad: false).Picks();
            Assert.IsTrue(far.IsOn("+4h"), "the chart has the flight of a full hold in the place of the load aboard");
        }

        [Test]
        public void WhatIsPickedStaysPicked_AndTheButtonWaitsForThePlayer()
        {
            using var rig = new NightRig(isOwnLoad: false).Picks();
            rig.Arrives("+4h");
            Assert.IsTrue(rig.CanAdd);
            rig.Chart();
            rig.Hud.DrawTerminal();
            Assert.AreEqual(("+4h", false), (rig.Night.Arrival, rig.CanAdd));
            Assert.IsTrue(TacSimNightWords.OfArrival(rig.Look, false).Exists(line => line.Words.StartsWith("4 h is too short", StringComparison.Ordinal) && line.Tone == TacSimKitLine.Tone.Refused));
            Assert.IsNull(rig.Look.Gate.Why, "it is said once, at the arrival");
        }

        [Test]
        public void ThereIsNoArrivalMoreThanADayAfterTheShipLeaves()
        {
            using var rig = new NightRig().Picks();
            rig.Night.TakeHour("04:20", NightRig.Now + 24L * Hour + 51L * 60L);
            rig.Hud.DrawTerminal();
            Assert.IsFalse(rig.IsOn(TacSimNight.Back), "the server would take the same hour of today");
            StringAssert.Contains(TacSimNightWords.TooFar, rig.Words);
        }

        // ---- What the night is ----------------------------------------------------------------------------------------

        [Test]
        public void ALongFlightIsOnAsEveryOtherOne_AlsoWhenThePlayerIsBackBeforeItEnds()
        {
            using var rig = new NightRig().Picks(hour: "06:40");
            rig.Arrives("+10h");
            Assert.IsTrue(rig.CanAdd);
            StringAssert.Contains("The Starling buys 85 t of water ice and what fuel and provisions the flight still needs, and leaves for Stickney Yards once they are aboard. It docks there about 13:29 (20:29 UTC) today, after 10 h 00 min (10.0 game days), " +
                "and offers the water ice at no less than 180 cr a tonne. You are back at 06:40 (13:40 UTC) today.", rig.Words);
            var back = TacSimNightWords.Comparison(rig.Look);
            Assert.AreEqual("You are back 6 h 49 min before the ship docks.", back);
            StringAssert.Contains(back, rig.Words);
        }

        [TestCase(5, null)]
        [TestCase(-5, null)]
        [TestCase(10, "The ship then waits 10 min at the berth. A later arrival can take less fuel, and it takes more provisions.")]
        [TestCase(-10, "You are back 10 min before the ship docks.")]
        public void HoursThatAreOnlyAboutAreNotComparedWhenTheyAreNear(int minutesAfter, string says)
        {
            using var rig = new NightRig().Picks();
            rig.Night.Arrival = "+6h";
            rig.Night.TakeHour("hour", NightRig.Now + 6L * Hour + minutesAfter * 60L);
            Assert.AreEqual(says, TacSimNightWords.Comparison(rig.Look));
        }

        [Test]
        public void TheSoonestSaysThatItIsThatOfAFullHold_AndWithoutAFlightThereIsNoHourAndNo0()
        {
            using var rig = new NightRig().Picks(hour: "11:40");
            StringAssert.Contains("after 5 h 21 min (5.4 game days), the soonest with a full hold, and offers", rig.Words);
            using var unread = new NightRig(charted: false).Picks(hour: "11:40");
            StringAssert.Contains($"{TacSimNightWords.UnknownFlight} There it offers the water ice at no less than 180 cr a tonne. You are back at 11:40", unread.Words);
            StringAssert.Contains("The flight is being read.", unread.Words);
            StringAssert.DoesNotContain("docks there", unread.Words);
            StringAssert.DoesNotContain("The soonest burns", unread.Words);
            StringAssert.DoesNotMatch(@"\b0 (t|min|h)\b", unread.Words);
            StringAssert.Contains("The soonest burns about 56 t of fuel with a full hold.", rig.Words);
            Assert.IsNull(TacSimNightWords.Comparison(unread.Look));
            Assert.IsTrue(unread.CanAdd, "the orders need no flight of the chart");
        }

        [Test]
        public void TheWordsFollowWhatThePlayerPicks()
        {
            using var rig = new NightRig().Picks();
            rig.Press("NightShort_partial");
            StringAssert.Contains("buys up to 85 t of water ice", rig.Words);
            StringAssert.Contains(TacSimNightWords.PartHint, rig.Words);
            rig.Night.TypeSaleLimit(string.Empty);
            rig.Hud.DrawTerminal();
            StringAssert.Contains("and sells the water ice at what is bid then.", rig.Words);
            StringAssert.DoesNotContain("You are back", rig.Words, "no hour is typed");
            StringAssert.Contains(TacSimNightWords.TypeTheHour, rig.Words);
        }

        [Test]
        public void AshoreNothingSaysWhenTheShipDocks_AndTheBuysAreNamed()
        {
            using var rig = new NightRig(isAboard: false).Picks(hour: "11:40");
            StringAssert.Contains($"{TacSimNightWords.Ashore} {TacSimNightWords.BuysAshore}", rig.Words);
            StringAssert.Contains("and leaves for Stickney Yards once you are aboard. There it offers", rig.Words);
            StringAssert.DoesNotContain("docks there", rig.Words);
            rig.Arrives(TacSimNight.Back);
            StringAssert.DoesNotContain("docks there", rig.Words);
            Assert.IsNull(TacSimNightWords.Comparison(rig.Look));
            Assert.IsTrue(rig.CanAdd);
            using var aboard = new NightRig().Picks(hour: "11:40");
            StringAssert.DoesNotContain("ashore", aboard.Words);
        }

        /// <summary>No ship leaves without the player, so what stands behind a departure, a stop or a held plan is not reached.</summary>
        [Test]
        public void AshoreTheBuysAreMadeOnlyWhereNothingBeforeThemWaitsForThePlayer()
        {
            using var rig = new NightRig(isAboard: false).Picks();
            void Says(bool buys, string when)
            {
                StringAssert.Contains(TacSimNightWords.Ashore, rig.Words, when);
                Assert.AreEqual(buys, rig.Words.Contains(TacSimNightWords.BuysAshore), when);
            }
            Says(true, "nothing before them");
            rig.Files("running", HullsFeed.Step(1, "sell metals", HullsFeed.Sell("metals"), "ceres"));
            Says(true, "a sale before them");
            rig.Files("held", HullsFeed.Step(1, "sell metals", HullsFeed.Sell("metals"), "ceres"));
            Says(false, "a held plan");
            rig.Files("paused");
            Says(false, "a paused plan");
            rig.Files("running", HullsFeed.Step(1, "depart", HullsFeed.Depart("stickney"), "ceres"));
            Assert.AreEqual((6, "depart ceres"), (rig.Lines.Length, rig.Lines[0]));
            Says(false, "the way back before them");
            rig.Files("running", HullsFeed.Step(1, "depart", HullsFeed.Depart("stickney"), "ceres"), HullsFeed.Step(2, "depart", HullsFeed.Depart("ceres"), "stickney"));
            Assert.AreEqual(5, rig.Lines.Length);
            Says(false, "filed departures before them");
            rig.Files("running");
            Says(true, "nothing again");
            rig.Hud.PlanDraft.Add("Stop", new[] { "+ship/order stop" });
            rig.Hud.DrawTerminal();
            Says(false, "a stop under To file");
            using var unread = new NightRig(isAboard: false, planned: false).Picks();
            StringAssert.DoesNotContain(TacSimNightWords.BuysAshore, unread.Words, "nobody has said what is filed");
            using var dear = new NightRig(isAboard: false).Picks();
            NightRig.Type(dear.Page.BuyLimitField, "90");
            StringAssert.DoesNotContain(TacSimNightWords.BuysAshore, dear.Words, "the plan holds at the first of them");
        }

        // ---- What stands before the night -------------------------------------------------------------------------------

        [Test]
        public void BehindAPurchaseThereIsNoHourOfLeaving_ButTheShipCanBeToldWhenToDock()
        {
            using var rig = new NightRig().Picks(hour: "11:40");
            rig.Files("running", HullsFeed.Step(1, "sell metals", HullsFeed.Sell("metals"), "ceres"));
            StringAssert.Contains(TacSimNightWords.Before, rig.Words);
            StringAssert.Contains("Open the plan", rig.Words);
            StringAssert.DoesNotContain("docks there", rig.Words);
            StringAssert.DoesNotContain("You are back", rig.Words);
            Assert.IsTrue(rig.IsOn(TacSimNight.Back));
            rig.Files("running", HullsFeed.Step(1, "depart", HullsFeed.Depart("stickney"), "ceres"), HullsFeed.Step(2, "depart", HullsFeed.Depart("ceres"), "stickney"));
            Assert.IsFalse(rig.IsOn(TacSimNight.Back), "the hour would be one of the first departure");
            StringAssert.Contains(TacSimNightWords.OnlyNext, rig.Words);
        }

        [TestCase("running", true, "Order 1 is a stop. The plan pauses there, and these orders run only after you press Resume.")]
        [TestCase("held", false, "Order 1 is held, and these orders run only after you press Resume.")]
        [TestCase("paused", false, "The plan is paused, and these orders run only after you press Resume.")]
        public void APlanThatWaitsForThePlayerSaysSo(string state, bool isStop, string says)
        {
            using var rig = new NightRig().Picks(hour: "11:40");
            rig.Files(state, HullsFeed.Step(1, "first", isStop ? HullsFeed.Stop : HullsFeed.Sell("metals"), "ceres"));
            StringAssert.Contains(says, rig.Words);
            StringAssert.DoesNotContain("docks there", rig.Words);
        }

        [Test]
        public void WhileNobodyHasSaidWhatIsFiledThereIsNoHourOfDocking()
        {
            using var rig = new NightRig(planned: false).Picks(hour: "11:40");
            StringAssert.DoesNotContain("docks there", rig.Words);
            StringAssert.DoesNotContain(TacSimNightWords.Before, rig.Words, "nobody knows that either");
            StringAssert.Contains("There it offers", rig.Words);
            rig.Files("paused");
            StringAssert.Contains("The plan is paused, and these orders run only after you press Resume.", rig.Words);
            StringAssert.DoesNotContain("docks there", rig.Words);
        }

        [Test]
        public void AStopUnderToFileSaysSoToo()
        {
            using var rig = new NightRig().Picks(hour: "11:40");
            rig.Hud.PlanDraft.Add("Stop", new[] { "+ship/order stop" });
            rig.Hud.DrawTerminal();
            StringAssert.Contains(TacSimPlanFoot.AfterAStop, rig.Words);
            StringAssert.DoesNotContain("docks there", rig.Words);
            Assert.IsFalse(rig.IsOn(TacSimNight.Back));
        }

        // ---- The load -----------------------------------------------------------------------------------------------------

        [TestCase(2_500_000L, 900, "90", "105", "The hold takes 85 t now.")]
        [TestCase(2_500_000L, 40, "60", "105", "Only 40 t are for sale here at that price.")]
        [TestCase(500_000L, 900, "80", "105", "The money buys about 50 t, after fuel and provisions.")]
        [TestCase(2_500_000L, 40, "90", "99", "The price is 100 cr now, over your limit.")]
        public void ALoadThatCannotBeHadSaysWhatBecomesOfTheNight(long credits, int stock, string load, string limit, string why)
        {
            string change = $@"{{""volatiles"":{{""ceres"":{{""ask"":[10000,{stock}]}}}}}}";
            using var rig = new NightRig(Frame(Ship(), venue: null, credits: credits, aboardAt: "ceres", change: JsonNode.Parse(change))).Picks();
            NightRig.Type(rig.Page.LoadField, load);
            NightRig.Type(rig.Page.BuyLimitField, limit);
            NightRig.Type(rig.Page.HourField, "11:40");
            StringAssert.Contains($"{why} The plan would hold here.", rig.Words);
            // The words at the right are of the same press: no hour of docking for a ship that stays.
            StringAssert.Contains("As things stand the plan holds at the purchase of the water ice, and the Starling stays at the berth until you press Resume.", rig.Words);
            StringAssert.DoesNotContain("docks there", rig.Words);
            StringAssert.DoesNotContain("The ship then waits", rig.Words);
            StringAssert.DoesNotContain("may stay aboard", rig.Words);
            rig.Press("NightShort_partial");
            StringAssert.Contains($"{why} {(limit == "99" ? "None of it would be bought." : "The ship would take the part.")}", rig.Words);
            StringAssert.Contains(limit == "99" ? "The Starling buys none of the water ice, only what fuel and provisions the flight still needs, and leaves for Stickney Yards once they are aboard. " +
                "It docks there about 07:38 (14:38 UTC) today, after 4 h 10 min (4.2 game days), the soonest with what is aboard now. You are back" : "the soonest with a full hold, and offers the water ice", rig.Words);
            Assert.IsTrue(rig.CanAdd, "the player can want it so");
            // Behind other orders nobody knows the hold and the money.
            rig.Files("running", HullsFeed.Step(1, "sell metals", HullsFeed.Sell("metals"), "ceres"));
            StringAssert.DoesNotContain(why, rig.Words);
            StringAssert.Contains("The Starling buys up to", rig.Words);
            rig.Press("NightShort_hold");
            StringAssert.DoesNotContain("As things stand", rig.Words, "what can be had then is not known");
        }

        [TestCase("100")]
        [TestCase("")]
        public void ALimitAtThePriceOrNoneKeepsNothingBack(string limit)
        {
            using var rig = new NightRig().Picks();
            NightRig.Type(rig.Page.BuyLimitField, limit);
            StringAssert.DoesNotContain("over your limit", rig.Words);
            StringAssert.Contains("docks there", rig.Words);
        }

        [Test]
        public void WithoutTheLoadTheShipFliesAsItIsNow()
        {
            using var rig = new NightRig().Picks(hour: "08:20");
            NightRig.Type(rig.Page.BuyLimitField, "90");
            rig.Press("NightShort_partial");
            rig.Arrives(TacSimNight.Back);
            StringAssert.Contains("It docks there about 08:20 (15:20 UTC) today", rig.Words, "a full hold would be later");
            StringAssert.DoesNotContain("With a full hold the soonest takes", rig.Words);
            using var far = new NightRig(isOwnLoad: false).Picks();
            NightRig.Type(far.Page.BuyLimitField, "90");
            far.Press("NightShort_partial");
            StringAssert.Contains("It docks there about 08:50 (15:50 UTC) today, after 5 h 21 min (5.4 game days), the soonest with a full hold.", far.Words, "the other flight is not known");
        }

        /// <summary>The server keeps back what the picked arrival needs, and only that of the soonest is known here.</summary>
        [Test]
        public void TheMoneyForTheFlightIsTakenOffOnlyWhereItIsKnown()
        {
            JsonNode Poor() => Frame(Ship(hold: EmptyHold.Replace(@"""tank_kg"":60000", @"""tank_kg"":30000")), venue: null, credits: 500_000, aboardAt: "ceres");
            using var rig = new NightRig(Poor()).Picks();
            int load = rig.Look.Run.Load.Value;
            StringAssert.Contains(TacSimNightWords.AllTheMoney, rig.Words);
            NightRig.Type(rig.Page.LoadField, "50");
            StringAssert.Contains($"The money buys about {load} t, after fuel and provisions. The plan would hold here.", rig.Words);
            rig.Arrives("+8h");
            StringAssert.DoesNotContain("The money buys about", rig.Words, "a later arrival can need less");
            StringAssert.DoesNotContain(TacSimNightWords.MoreForLater, rig.Words, "it is more already");
            StringAssert.Contains("docks there", rig.Words);
            NightRig.Type(rig.Page.LoadField, $"{load}");
            StringAssert.Contains(TacSimNightWords.MoreForLater, rig.Words);
            StringAssert.DoesNotContain(TacSimNightWords.AllTheMoney, rig.Words);
            NightRig.Type(rig.Page.LoadField, "51");
            StringAssert.Contains("The money buys about 50 t. The plan would hold here.", rig.Words);
            using var unread = new NightRig(Poor(), charted: false).Picks();
            Assert.AreEqual("50", unread.Look.Load);
            StringAssert.Contains(TacSimNightWords.UnknownNeeds, unread.Words, "what nobody knows costs not nothing");
            NightRig.Type(unread.Page.LoadField, "60");
            StringAssert.Contains("The money buys about 50 t. The plan would hold here.", unread.Words);
        }

        [TestCase(@"""tank_kg"":60000,")]
        [TestCase(@"""stores_days"":40,")]
        public void ATankOrStoresThatNobodyHasReadAreNotEnough(string without)
        {
            using var rig = new NightRig(Frame(Ship(hold: EmptyHold.Replace(without, string.Empty)), venue: null, credits: 500_000, aboardAt: "ceres")).Picks();
            StringAssert.Contains(TacSimNightWords.UnknownNeeds, rig.Words);
            StringAssert.DoesNotContain(TacSimNightWords.AllTheMoney, rig.Words);
        }

        [Test]
        public void MoneyForNoneOfItSaysSo_AndOneThatNeedsNothingMoreTakesAllOfItAtAnyArrival()
        {
            using var rig = new NightRig(Frame(Ship(), venue: null, credits: 500_000, aboardAt: "ceres")).Picks();
            rig.Arrives("+8h");
            StringAssert.Contains(TacSimNightWords.AllTheMoney, rig.Words);
            using var none = new NightRig(Frame(Ship(), venue: null, credits: 5_000, aboardAt: "ceres")).Picks();
            NightRig.Type(none.Page.LoadField, "5");
            StringAssert.Contains("The money buys none of it. The plan would hold here.", none.Words);
        }

        [Test]
        public void ThePageSaysThatMissingFuelHoldsTheShipAlsoWithAPart()
        {
            using var rig = new NightRig().Picks();
            foreach (string choice in new[] { TacSimNight.Hold, TacSimNight.Part })
            {
                rig.Press($"NightShort_{choice}");
                StringAssert.Contains("Fuel and provisions have no price limit. If the ship cannot get enough, it waits at the berth until you press Resume. Any cargo is paid by then.", rig.Words);
            }
            StringAssert.DoesNotContain("the ship leaves with what it got", rig.Words);
            StringAssert.Contains("What another arrival still needs of fuel and provisions stands at Check on the next page.", rig.Words);
        }

        [TestCase("abc")]
        [TestCase("0")]
        [TestCase("1.5")]
        public void ASaleLimitThatCannotBeSentIsNotRepeated(string limit)
        {
            using var rig = new NightRig().Picks();
            NightRig.Type(rig.Page.SaleLimitField, limit);
            string says = TacSimNightWords.Sentence(rig.Look);
            StringAssert.EndsWith("the soonest with a full hold.", says);
            StringAssert.DoesNotContain("offers", says);
            using var unread = new NightRig(charted: false).Picks();
            NightRig.Type(unread.Page.SaleLimitField, limit);
            StringAssert.EndsWith(TacSimNightWords.UnknownFlight, TacSimNightWords.Sentence(unread.Look));
        }

        [Test]
        public void ALoadOfAllTheMoneySaysSo_AndABuyerWithLittleRoom()
        {
            using var rig = new NightRig(Frame(Ship(), venue: null, credits: 500_000, aboardAt: "ceres", change: JsonNode.Parse(@"{""volatiles"":{""stickney"":{""bid"":[20000,20]}}}"))).Picks();
            Assert.AreEqual("20", rig.Look.Load, "the buyer limits it");
            StringAssert.DoesNotContain(TacSimNightWords.AllTheMoney, rig.Words);
            NightRig.Type(rig.Page.LoadField, "30");
            StringAssert.Contains("By the bulletin, Stickney Yards takes 20 t at that price. 10 t of the load may stay aboard.", rig.Words);
            // Of 90 t the hold takes 85, and the money 50.
            NightRig.Type(rig.Page.LoadField, "90");
            StringAssert.DoesNotContain("may stay aboard", rig.Words, "the ship does not leave");
            rig.Press("NightShort_partial");
            StringAssert.Contains("30 t of the load may stay aboard.", rig.Words);
            using var poor = new NightRig(Frame(Ship(), venue: null, credits: 500_000, aboardAt: "ceres")).Picks();
            StringAssert.Contains(TacSimNightWords.AllTheMoney, poor.Words);
            Assert.AreEqual((50L, 50), (poor.Look.MoneyBuys, poor.Look.Run.Load));
            // The server keeps the money for the fuel back, and buys no cargo with it.
            using var dry = new NightRig(Frame(Ship(hold: EmptyHold.Replace(@"""tank_kg"":60000", @"""tank_kg"":30000")), venue: null, credits: 500_000, aboardAt: "ceres")).Picks();
            Assert.Less(dry.Look.Run.Load, 50);
            Assert.AreEqual(dry.Look.Run.Load, dry.Look.MoneyBuys);
        }

        [Test]
        public void AnUnknownLoadIsNot0_AndThePlayerCanTypeIt()
        {
            using var rig = new NightRig().Picks();
            rig.Feed(Frame(Ship(hold: "{}"), venue: null, aboardAt: "ceres"));
            Assert.AreEqual(string.Empty, rig.Look.Load);
            StringAssert.Contains(TacSimNightWords.UnknownLoad, rig.Words);
            StringAssert.Contains("Type an amount.", rig.Words);
            Assert.IsFalse(rig.CanAdd);
            NightRig.Type(rig.Page.LoadField, "70");
            Assert.IsTrue(rig.CanAdd);
            Assert.AreEqual("buy volatiles 70 short=hold max=105", rig.Lines[0]);
            Assert.AreEqual("load unknown", TacSimNightWords.Picks(rig.Look, false)[0].Rows.Single(row => row.Id == IceToStickney).WhyOff);
        }

        [Test]
        public void APortWithoutFuelSaysSo_OnlyOnceItsBoardWasRead()
        {
            // A board with nothing on it.
            using var rig = new NightRig(isAboard: false).Picks();
            StringAssert.Contains("No fuel is for sale at Ceres Freeport now. The ship leaves only if the 60 t aboard are enough for the arrival you picked.", rig.Words);
            StringAssert.Contains("No provisions are for sale at Ceres Freeport now. The ship leaves only if the 40 crew-days aboard are enough for the arrival you picked.", rig.Words);
            Assert.AreEqual(2, rig.Lines.Count(line => line.Contains(" fill ")), "with enough aboard both buy nothing, and the plan goes on");
            var more = Frame(Ship());
            more["next_after"] = JsonNode.FromLong(7);
            more["market_bulletins"]["by_good"]["propellant"] = JsonNode.Parse(@"[{""port_id"":""ceres"",""venue"":""ceres"",""port_name"":""Ceres Freeport"",""best_ask_minor"":4000,""best_ask_qty"":400}]");
            more["market_bulletins"]["by_good"]["provisions"] = JsonNode.Parse(@"[{""port_id"":""ceres"",""venue"":""ceres"",""port_name"":""Ceres Freeport"",""best_ask_minor"":900,""best_ask_qty"":400}]");
            rig.Feed(more);
            StringAssert.DoesNotContain("for sale at", rig.Words, "the board goes on, and the bulletin has both");
            // One of the two alone.
            more["market_bulletins"]["by_good"]["propellant"] = JsonNode.Parse("[]");
            rig.Feed(more);
            StringAssert.Contains("No fuel is for sale at", rig.Words);
            StringAssert.DoesNotContain("No provisions are", rig.Words);
        }

        // ---- What the button waits for ------------------------------------------------------------------------------------

        [Test]
        public void TheButtonSaysWhatItWaitsFor_OneThingAfterTheOther()
        {
            using var rig = new NightRig(planned: false);
            Assert.AreEqual("Pick a run.", rig.Look.Gate.Why);
            rig.Picks();
            NightRig.Type(rig.Page.LoadField, string.Empty);
            StringAssert.Contains("Type an amount.", rig.Words);
            NightRig.Type(rig.Page.LoadField, "0");
            StringAssert.Contains("An amount is a whole number from 1 to 100,000.", rig.Words);
            NightRig.Type(rig.Page.LoadField, "20");
            NightRig.Type(rig.Page.SaleLimitField, "1.5");
            StringAssert.Contains("A price limit is a whole number of credits, or nothing.", rig.Words);
            NightRig.Type(rig.Page.SaleLimitField, "150");
            StringAssert.Contains(TacSimSailingPlan.NotRead, rig.Words);
            Assert.IsFalse(rig.CanAdd);
            rig.Files("running", Enumerable.Range(1, 12).Select(i => HullsFeed.Step(i, "buy", HullsFeed.Buy("metals", 1), "ceres")).ToArray());
            StringAssert.Contains("The sailing plan has room for 4 more, and this needs 5.", rig.Words);
            StringAssert.Contains("5 of 4 free places", rig.Words);
            rig.Hud.ReadHulls(HullsFeed.With());
            rig.Hud.DrawTerminal();
            StringAssert.Contains("5 of 16 free places", rig.Words);
            Assert.IsTrue(rig.CanAdd);
            var view = HullsFeed.With();
            view.Data["rows"][0]["may_trade_hold"] = JsonNode.FromBool(false);
            rig.Hud.ReadHulls(view);
            rig.Hud.DrawTerminal();
            StringAssert.Contains("You may fly this ship, but not trade from its hold.", rig.Words);
            Assert.IsFalse(rig.CanAdd);
        }
    }
}
