using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;
using static TacSim.Tests.PricesFrames;

namespace TacSim.Tests
{
    /// <summary>The chart of past prices without a window: its lines and its axis, the weeks that nobody kept, and the words at its ends.</summary>
    [TestFixture]
    internal sealed class TacSimPriceScaleTests
    {
        private const long Week = 604_800L;
        private static JsonNode Frame(long week) => RecordedPortServer.Object(("history_period_ic_secs", Num(Week)), ("now_ic", Num(week * Week + 5_000L)));
        private static TacSimPriceRecord Record(long now, params (long Week, long? Ask, long? Bid)[] weeks)
        {
            var periods = JsonNode.NewArray();
            foreach (var (week, ask, bid) in weeks) periods.Add(Kept(week, ask, bid));
            return TacSimPriceRecord.Of(RecordedPortServer.Object(("periods", periods)), Frame(now));
        }

        private static (long, long?, long?)[] Flat(int count, long? ask, long? bid = null) => Enumerable.Range(0, count).Select(week => ((long)week, ask, bid)).ToArray();

        [TestCase(new[] { 46_200L, 43_000L, 45_000L }, new[] { 43_000L, 44_000L, 45_000L, 46_000L })]
        [TestCase(new[] { 45_000L }, new[] { 43_000L, 44_000L, 45_000L, 46_000L, 47_000L })]
        [TestCase(new[] { 100L }, new[] { 96L, 98L, 100L, 102L, 104L })]
        [TestCase(new[] { 1L }, new[] { 1L, 2L, 3L })]
        [TestCase(new[] { 9_000_000L }, new[] { 8_600_000L, 8_800_000L, 9_000_000L, 9_200_000L, 9_400_000L })]
        [TestCase(new[] { 400_000L, 1_450_000L }, new[] { 0L, 500_000L, 1_000_000L })]
        public void TheLinesStandAtRoundSteps(long[] prices, long[] lines) => CollectionAssert.AreEqual(lines, TacSimPriceScale.Of(prices).Lines);

        /// <summary>Over many ranges: three to five lines, a step of 1, 2 or 5, all prices and all lines within, and at least a tenth of the average.</summary>
        [Test]
        public void EveryScale_HasThreeToFiveLines_AndHoldsItsPrices()
        {
            for (long low = 1L; low < 20_000_000L; low = low * 7L / 4L + 1L)
                foreach (double up in new[] { 1d, 1.03, 1.11, 1.3, 1.72, 2.4, 3.9, 11d, 240d })
                {
                    long high = (long)(low * up);
                    var scale = TacSimPriceScale.Of(new[] { low, high });
                    string what = $"{low} to {high}: {string.Join(", ", scale.Lines)}";
                    Assert.That(scale.Lines.Count, Is.InRange(3, 5), what);
                    long step = scale.Lines[1] - scale.Lines[0];
                    CollectionAssert.Contains(new[] { "1", "2", "5" }, step.ToString().TrimEnd('0'), what);
                    Assert.IsTrue(scale.Lines.All(line => line % step == 0L && line >= 0L && scale.At(line) >= -1e-9 && scale.At(line) <= 1d + 1e-9), what);
                    Assert.LessOrEqual(scale.Lines[0], low, $"{what}: the chart says that it starts there");
                    Assert.IsTrue(scale.At(low) >= 0d && scale.At(high) <= 1d, what);
                    Assert.GreaterOrEqual(scale.High - scale.Low, (low + high) / 20d - 1e-6, what);
                }
        }

        [Test]
        public void AWeekStandsWhereItBegan_AndTheAxisEndsWithThisWeek()
        {
            var record = Record(23, Flat(24, 45_000L));
            Assert.AreEqual((0L, 23L), (record.First, record.Last));
            CollectionAssert.AreEqual(new[] { "23 weeks ago", "18", "12", "6", "this week" }, record.Marked.Select(record.WordsOf));
            // Six marks begin five weeks ago.
            var six = Record(5, Flat(6, 45_000L));
            CollectionAssert.AreEqual(new[] { "5 weeks ago", "this week" }, six.Marked.Select(six.WordsOf));
            var two = Record(1, Flat(2, 45_000L));
            CollectionAssert.AreEqual(new[] { "1 week ago", "this week" }, two.Marked.Select(two.WordsOf));
            var one = Record(0, Flat(1, 45_000L));
            CollectionAssert.AreEqual(new[] { "this week" }, one.Marked.Select(one.WordsOf));
            CollectionAssert.IsEmpty(one.Gaps);
        }

        /// <summary>A house in arrears writes no record. Then the last mark is not over this week, or a reader would take it for the price of today.</summary>
        [Test]
        public void AnOldRecord_EndsBeforeThisWeek_WithAGapBehindIt()
        {
            var record = Record(7, (3, 45_000L, 44_000L), (4, 45_000L, 44_000L), (5, 45_100L, 44_000L));
            Assert.AreEqual((3L, 7L), (record.First, record.Last));
            CollectionAssert.AreEqual(new[] { "no price kept, 2 weeks" }, record.Gaps.Select(gap => gap.Words), "both lines have the same one, which is said once");
            Assert.AreEqual((6L, 7L), (record.Gaps[0].From, record.Gaps[0].To));
        }

        [Test]
        public void AMissingWeek_IsAGap_AlsoOfOneLineAlone()
        {
            var record = Record(6, (0, 100L, 90L), (1, 100L, null), (2, 100L, null), (4, 100L, 90L), (5, 100L, 90L), (6, 100L, 90L));
            CollectionAssert.AreEqual(new[] { (3L, 3L) }, record.GapsOf(true).Select(gap => (gap.From, gap.To)));
            CollectionAssert.AreEqual(new[] { (1L, 3L) }, record.GapsOf(false).Select(gap => (gap.From, gap.To)));
            CollectionAssert.AreEqual(new[] { "no price kept, 3 weeks", "no price kept, 1 week" }, record.Gaps.Select(gap => gap.Words));
            // A line that never had a price has no gaps: it is not there.
            CollectionAssert.IsEmpty(Record(3, (0, 100L, null), (1, 100L, null), (2, 100L, null), (3, 100L, null)).GapsOf(false));
        }

        [Test]
        public void NothingKept_IsNoRecord()
        {
            Assert.IsNull(Record(4));
            Assert.IsNull(Record(4, (2, null, null)), "a week without any price");
            Assert.IsNull(Record(4, (9, 100L, null)), "a week to come");
            Assert.IsNull(TacSimPriceRecord.Of(null, Frame(3)));
            Assert.IsNull(TacSimPriceRecord.Of(JsonNode.Parse(@"{""periods"":[{""start_ic"":0,""ask_minor"":5,""bid_minor"":null}]}"), JsonNode.Null), "without the time nobody knows how old it is");
        }

        [Test]
        public void TheCaption_SaysTheUnit_WhatThePricesReachOver_AndWhereTheScaleStarts()
        {
            string Caption(TacSimPriceRecord record, string per, params long[] all) => TacSimPriceWords.Caption(record, TacSimPriceScale.Of(all), per, Frame(0)).Replace('\u00a0', ' ');
            var record = Record(2, (0, 44_000L, 43_000L), (1, 46_200L, 44_900L), (2, 45_100L, null));
            Assert.AreEqual("cr a tonne · asks 440 to 462, average 451 · pays 430 to 449, average 440 · the scale starts at 430 · one point a game week, which is 7 h", Caption(record, "a tonne", 43_000L, 46_200L));
            Assert.AreEqual("cr each · asks 90,000 · the scale starts at 86,000 · one point a game week, which is 7 h", Caption(Record(0, (0, 9_000_000L, null)), "each", 9_000_000L));
            Assert.AreEqual("cr · pays 1 · the scale starts at 0.96 · one point a game week, which is 7 h", Caption(Record(0, (0, null, 100L)), "", 100L), "a unit that the client does not know");
        }

        // ---- As it is drawn ---------------------------------------------------------------------------------------------

        private static TacSimKitPriceChart Draw(TacSimPriceRecord record, long? ask, long? bid, float width = 548f)
        {
            var board = (RectTransform)new GameObject("PriceChartTest", typeof(RectTransform)).transform;
            var chart = new TacSimKitPriceChart(board, "Chart", TacSimFonts.Base);
            var all = record.Weeks.SelectMany(week => new[] { week.Ask, week.Bid }).Concat(new[] { ask, bid }).Where(minor => minor != null).Select(minor => minor.Value).ToList();
            chart.Show(new TacSimPriceChartLook
            {
                Scale = TacSimPriceScale.Of(all), First = record.First, Last = record.Last, Axis = record.Marked.ConvertAll(week => (week, record.WordsOf(week))), Gaps = record.Gaps.ConvertAll(gap => (gap.From, gap.To, gap.Words)),
                Lines = new[]
                {
                    new TacSimPriceChartLine { End = ask == null ? "none" : $"asks {ask}", EndMinor = ask, Points = record.Weeks.Where(week => week.Ask != null).Select(week => (week.Week, week.Ask.Value)).ToList() },
                    new TacSimPriceChartLine { End = bid == null ? "none" : $"pays {bid}", EndMinor = bid, IsDashed = true, Points = record.Weeks.Where(week => week.Bid != null).Select(week => (week.Week, week.Bid.Value)).ToList() },
                },
            }, width);
            return chart;
        }

        private static List<TacSimChartLines.Line> Strokes(TacSimKitPriceChart chart, bool isDashed) =>
            chart.Lines.Where(line => line.Width == 2f && line.IsWhole != isDashed).ToList();

        /// <summary>A line goes over the weeks that follow each other, and never over a gap. Each week has its mark, and one week alone is a mark without a line.</summary>
        [Test]
        public void NoLineIsDrawnOverAGap_AndEachWeekHasItsMark()
        {
            var chart = Draw(Record(6, (0, 100L, 90L), (1, 101L, 90L), (2, 102L, null), (4, 100L, 91L), (5, 100L, 90L), (6, 100L, 90L)), 100L, 90L);
            CollectionAssert.AreEqual(new[] { 3, 3 }, Strokes(chart, false).Select(line => line.Points.Length));
            CollectionAssert.AreEqual(new[] { 2, 3 }, Strokes(chart, true).Select(line => line.Points.Length));
            Assert.AreEqual(6, chart.Lines.Count(line => line.Width == 5f), "squares");
            Assert.AreEqual(5, chart.Lines.Count(line => line.Width == 1.25f), "rings");
            var (from, to) = chart.Plot;
            var ask = Strokes(chart, false);
            Assert.AreEqual(from, ask[0].Points[0].x, 0.01f);
            Assert.AreEqual(to, ask[1].Points[2].x, 0.01f);
            Assert.AreEqual(from + (to - from) * 4f / 6f, ask[1].Points[0].x, 0.01f, "by its own week, and not by its number in the list");
            Assert.Less(ask[0].Points[1].y, ask[0].Points[0].y, "a higher price stands higher");

            var one = Draw(Record(0, (0, 45_000L, 44_900L)), 45_000L, 44_900L);
            CollectionAssert.IsEmpty(Strokes(one, false).Concat(Strokes(one, true)));
            Assert.AreEqual((1, 1), (one.Lines.Count(line => line.Width == 5f), one.Lines.Count(line => line.Width == 1.25f)));
        }

        [Test]
        public void AnOldRecord_HasNoMarkOverThisWeek()
        {
            var chart = Draw(Record(7, (3, 100L, null), (4, 100L, null), (5, 100L, null)), 100L, null);
            Assert.Less(Strokes(chart, false)[0].Points.Max(point => point.x), chart.Plot.To - 40f);
            CollectionAssert.Contains(chart.Says, "no price kept, 2 weeks");
        }

        /// <summary>The words at the end are those of now, each at the height of its price, and never one over the other.</summary>
        [Test]
        public void TheWordsAtTheEnd_AreThoseOfNow_AndNeverOverlap()
        {
            var chart = Draw(Record(1, (0, 46_000L, 43_000L), (1, 46_000L, 43_000L)), 45_000L, 44_900L);
            var words = chart.Root.GetComponentsInChildren<UnityEngine.UI.Text>().Where(text => text.text.StartsWith("asks") || text.text.StartsWith("pays")).OrderBy(text => -text.rectTransform.offsetMax.y).ToList();
            CollectionAssert.AreEqual(new[] { "asks 45000", "pays 44900" }, words.Select(text => text.text));
            Assert.GreaterOrEqual(-words[1].rectTransform.offsetMax.y + words[0].rectTransform.offsetMax.y, 15.99f);
            Assert.IsTrue(words.All(text => text.rectTransform.offsetMin.x > chart.Plot.To));
        }

        /// <summary>Words that have no room beside the others under the axis are left out in the middle. The first and the last stay.</summary>
        [Test]
        public void ANarrowChart_KeepsTheFirstAndTheLastWordsOfItsAxis()
        {
            string[] Axis(float width) => Draw(Record(23, Flat(24, 45_000L)), 45_000L, null, width).Says.Where(words => words == "18" || words == "12" || words == "6" || words.EndsWith("ago") || words == "this week").ToArray();
            CollectionAssert.AreEqual(new[] { "23 weeks ago", "18", "12", "6", "this week" }, Axis(1_100f));
            CollectionAssert.AreEqual(new[] { "23 weeks ago", "this week" }, Axis(330f));
        }
    }
}
