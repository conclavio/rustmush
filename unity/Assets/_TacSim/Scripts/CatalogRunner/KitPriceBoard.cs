#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The chart of past prices of the kit with what a good can have: many weeks with a gap in one line, one week alone, one line alone, an old record, a price that never moved, and prices of 1 cr and 90,000 cr. All of it is a sample.</summary>
    internal static class KitPriceBoard
    {
        internal const string Title = "The chart of past prices";

        internal static void Prices(ScreenStage stage)
        {
            var board = KitBoard.Screen(stage, Title);
            void Put(string caption, float x, float y, float width, long now, string per, long? askNow, long? bidNow, params (int Week, double? Ask, double? Bid)[] weeks)
            {
                var text = TacSimBarParts.Word(board, TacSimFonts.Base, caption.ToUpperInvariant(), 11, FontStyle.Bold, TextAnchor.UpperLeft, TacSimPalette.TextOff);
                TacSimFonts.Wear(text, TacSimFace.Label);
                TacSimKitWords.Stand(text.rectTransform, x, y, width, 14f);
                long? Minor(double? credits) => credits is { } price ? (long)(price * 100d) : (long?)null;
                var periods = JsonNode.NewArray();
                foreach (var (week, ask, bid) in weeks) periods.Add(PricesFrames.Kept(week, Minor(ask), Minor(bid)));
                var frame = RecordedPortServer.Object(("history_period_ic_secs", JsonNode.FromLong(604_800)), ("now_ic", JsonNode.FromLong(now * 604_800L + 1_000L)));
                var record = TacSimPriceRecord.Of(RecordedPortServer.Object(("periods", periods)), frame);
                var chart = new TacSimKitPriceChart(board, $"KitPrices_{x:0}_{y:0}", TacSimFonts.Base);
                var all = record.Weeks.SelectMany(week => new[] { week.Ask, week.Bid }).Concat(new[] { askNow, bidNow }).Where(minor => minor != null).Select(minor => minor.Value).ToList();
                var scale = TacSimPriceScale.Of(all);
                var lines = new List<TacSimPriceChartLine>();
                if (record.Weeks.Any(week => week.Ask != null)) lines.Add(new TacSimPriceChartLine { Words = TacSimPriceWords.Asks, End = askNow is { } asks ? $"asks {TacSimTradeWords.Number(asks)}" : TacSimPriceWords.NoSeller, EndMinor = askNow, Points = record.Weeks.Where(week => week.Ask != null).Select(week => (week.Week, week.Ask.Value)).ToList() });
                if (record.Weeks.Any(week => week.Bid != null)) lines.Add(new TacSimPriceChartLine { Words = TacSimPriceWords.Pays, End = bidNow is { } pays ? $"pays {TacSimTradeWords.Number(pays)}" : TacSimPriceWords.NoBuyer, EndMinor = bidNow, IsDashed = true, Points = record.Weeks.Where(week => week.Bid != null).Select(week => (week.Week, week.Bid.Value)).ToList() });
                TacSimKitChoices.Place(chart.Root, x, y + 22f, width, TacSimKitPriceChart.Height);
                chart.Show(new TacSimPriceChartLook { Scale = scale, First = record.First, Last = record.Last, Axis = record.Marked.ConvertAll(week => (week, record.WordsOf(week))), Gaps = record.Gaps.ConvertAll(gap => (gap.From, gap.To, gap.Words)), Lines = lines }, width);
                var under = TacSimBarParts.Word(board, TacSimFonts.Base, TacSimPriceWords.Caption(record, scale, per, frame), 12, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.TextMuted);
                under.horizontalOverflow = HorizontalWrapMode.Wrap;
                TacSimKitWords.Stand(under.rectTransform, x, y + 234f, width, 34f);
            }
            var many = Enumerable.Range(0, 24).Select(week => (week, (double?)(450 + 12 * Mathf.Cos(week / 4f)), week >= 4 && week <= 6 || week == 15 ? (double?)null : 438 + 10 * Mathf.Sin(week / 3f))).ToArray();
            Put("24 weeks, two gaps in one line", 32f, 96f, 740f, 23, "a tonne", 45_000, 44_900, many);
            Put("One week alone", 828f, 96f, 740f, 0, "a tonne", 45_000, 44_900, (0, 450d, 449d));
            Put("One line, and nobody sells it now", 32f, 372f, 480f, 5, "a case", null, null, (0, 98d, null), (1, 98d, null), (2, 99d, null), (4, 99d, null), (5, 100d, null));
            Put("The newest record is two weeks old", 560f, 372f, 480f, 9, "a tonne", 45_000, null, (4, 440d, 430d), (5, 445d, 431d), (6, 452d, 436d), (7, 450d, 436d));
            Put("A price that never moved", 1088f, 372f, 480f, 12, "each", 9_000_000, null, Enumerable.Range(0, 13).Select(week => (week, (double?)90_000d, (double?)null)).ToArray());
            Put("Prices of 1 cr", 32f, 640f, 480f, 7, "a round", 100, 90, Enumerable.Range(0, 8).Select(week => (week, (double?)1d, (double?)0.9d)).ToArray());
            Put("Prices that leap", 560f, 640f, 1008f, 11, "each", 1_440_000, 320_000, Enumerable.Range(0, 12).Select(week => (week, (double?)(4_000 + 950 * week), (double?)(800 + 220 * week))).ToArray());
        }
    }
}
#endif
