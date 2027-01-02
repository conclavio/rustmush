using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>
    /// The prices that a chart reaches over, and its lines: three to five of them, at round steps of 1, 2 or 5 times a power of ten. It is at least a tenth of the
    /// average price high, so that a price that hardly moves is a flat line in the middle.
    /// </summary>
    internal sealed class TacSimPriceScale
    {
        private const int Fewest = 3, Most = 5;

        internal double Low { get; private set; }
        internal double High { get; private set; }
        /// <summary>In the smallest unit of money, from the lowest up. All of them lie within the scale.</summary>
        internal IReadOnlyList<long> Lines { get; private set; }

        /// <param name="prices">In the smallest unit of money, and at least one.</param>
        internal static TacSimPriceScale Of(IReadOnlyCollection<long> prices)
        {
            double low = prices.Min(), high = prices.Max(), least = prices.Average() / 10d;
            if (high - low < least) (low, high) = ((low + high - least) / 2d, (low + high + least) / 2d);
            // The lowest line is never over the lowest price, or the chart would not say where it starts.
            long LowestAt(long by) => Math.Min((long)Math.Ceiling(low / by), prices.Min() / by) * by;
            long step = 1;
            // 1, 2, 5, 10, 20, 50, ...
            for (int i = 0; (high - LowestAt(step)) / step >= Most; i++) step = (i % 3) switch { 0 => step * 2, 1 => step / 2 * 5, _ => step * 2 };
            long from = LowestAt(step);
            // With a step that just left four or five lines behind, two can be all that is left.
            high = Math.Max(high, from + (Fewest - 1L) * step);
            var lines = new List<long>();
            for (long at = from; at <= high; at += step) lines.Add(at);
            return new TacSimPriceScale { Low = Math.Min(low, from), High = high, Lines = lines };
        }

        /// <summary>0 at the lower edge, 1 at the upper one.</summary>
        internal double At(long minor) => (minor - Low) / (High - Low);
    }

    /// <summary>What a house asked and what a house paid in one week of the game. Null is a price that nobody has kept.</summary>
    internal readonly struct TacSimPriceWeek
    {
        /// <summary>Counted from the first week of the game.</summary>
        internal readonly long Week;
        internal readonly long? Ask, Bid;
        internal TacSimPriceWeek(long week, long? ask, long? bid) => (Week, Ask, Bid) = (week, ask, bid);
    }

    /// <summary>The weeks without a price of a line, one behind the other.</summary>
    internal readonly struct TacSimPriceGap
    {
        internal readonly long From, To;
        internal TacSimPriceGap(long from, long to) => (From, To) = (from, to);
        internal long Count => To - From + 1L;
        internal string Words => $"no price kept, {(Count == 1L ? "1 week" : $"{Count} weeks")}";
    }

    /// <summary>
    /// The kept prices of one good at one port, a row of `market_history`. A week stands at its `start_ic`, since one can be missing, and the axis goes from the
    /// first kept week to this one, also when the newest record is older: a house in arrears writes none.
    /// </summary>
    internal sealed class TacSimPriceRecord
    {
        internal IReadOnlyList<TacSimPriceWeek> Weeks { get; private set; }
        internal long First => Weeks[0].Week;
        /// <summary>This week of the game.</summary>
        internal long Last { get; private set; }

        /// <returns>Null when nothing is kept.</returns>
        internal static TacSimPriceRecord Of(JsonNode row, JsonNode frame)
        {
            long length = frame == null ? 0L : frame.Long("history_period_ic_secs");
            if (row == null || length <= 0L || !frame["now_ic"].IsNumber) return null;
            long now = frame.Long("now_ic") / length;
            long? Minor(JsonNode of, string key) => of[key].IsNumber ? of.Long(key) : (long?)null;
            var weeks = (row["periods"].AsArray() ?? new List<JsonNode>()).Where(one => one["start_ic"].IsNumber)
                .Select(one => new TacSimPriceWeek(one.Long("start_ic") / length, Minor(one, "ask_minor"), Minor(one, "bid_minor")))
                .Where(one => one.Week <= now && (one.Ask != null || one.Bid != null)).OrderBy(one => one.Week).ToList();
            return weeks.Count == 0 ? null : new TacSimPriceRecord { Weeks = weeks, Last = now };
        }

        /// <summary>The weeks without a price of one of the two lines, and none for a line that never had one.</summary>
        internal List<TacSimPriceGap> GapsOf(bool asks)
        {
            var gaps = new List<TacSimPriceGap>();
            var has = new HashSet<long>(Weeks.Where(week => (asks ? week.Ask : week.Bid) != null).Select(week => week.Week));
            if (has.Count == 0) return gaps;
            for (long week = First, from = First; week <= Last + 1L; week++)
            {
                if (week <= Last && !has.Contains(week)) continue;
                if (week > from) gaps.Add(new TacSimPriceGap(from, week - 1L));
                from = week + 1L;
            }
            return gaps;
        }

        /// <summary>The gaps of both lines. Two that are the same are said once.</summary>
        internal List<TacSimPriceGap> Gaps => GapsOf(true).Concat(GapsOf(false)).GroupBy(gap => (gap.From, gap.To)).Select(same => same.First()).OrderBy(gap => gap.From).ThenBy(gap => gap.To).ToList();

        /// <summary>Under this week of the axis.</summary>
        internal string WordsOf(long week)
        {
            long ago = Last - week;
            return ago == 0L ? "this week" : week != First ? ago.ToString(System.Globalization.CultureInfo.InvariantCulture) : ago == 1L ? "1 week ago" : $"{ago} weeks ago";
        }

        /// <summary>The weeks that have words under the axis: the first one, each sixth before this one, and this one. Where two have no room beside each other the chart leaves the one in the middle out.</summary>
        internal List<long> Marked
        {
            get
            {
                var marked = new List<long> { First };
                for (long week = Last - (Last - First - 1L) / 6L * 6L; week < Last && First < Last; week += 6L)
                    if (week > First) marked.Add(week);
                if (Last > First) marked.Add(Last);
                return marked;
            }
        }
    }

    /// <summary>The sentences of the chart of past prices.</summary>
    internal static class TacSimPriceWords
    {
        internal const string NotKept = "No price is kept here for it.", NoneAway = "Past prices are kept at a port. You stand at none.";
        internal const string NoSeller = "no house sells it now", NoBuyer = "no house buys it now", Asks = "a house asks", Pays = "a house pays";

        private static string Number(double minor) => TacSimTradeWords.Number(minor >= 100d * 100d ? (long)Math.Round(minor / 100d, MidpointRounding.AwayFromZero) * 100L : (long)Math.Round(minor, MidpointRounding.AwayFromZero));

        /// <summary>`asks 440 to 462, average 451`, and `asks 450` for a price that never moved. Null for a line that has no price.</summary>
        private static string Of(string verb, IReadOnlyList<long> prices)
        {
            if (prices.Count == 0) return null;
            long low = prices.Min(), high = prices.Max();
            return low == high ? $"{verb} {TacSimTradeWords.Number(low)}" : $"{verb} {TacSimTradeWords.Number(low)} to {TacSimTradeWords.Number(high)}, average {Number(prices.Average())}";
        }

        /// <summary>Under the chart: its unit, what the kept prices reach over, where the scale starts, and how long a week of the game is for the player.</summary>
        /// <param name="per">`a tonne`, or empty for a unit that this client does not know.</param>
        internal static string Caption(TacSimPriceRecord record, TacSimPriceScale scale, string per, JsonNode frame)
        {
            string week = TacSimChartWords.Span(frame.Long("history_period_ic_secs")).Replace(" 00 min", string.Empty);
            return string.Join(" · ", new[]
            {
                $"cr {per}".Trim(), Of("asks", record.Weeks.Where(one => one.Ask != null).Select(one => one.Ask.Value).ToList()), Of("pays", record.Weeks.Where(one => one.Bid != null).Select(one => one.Bid.Value).ToList()),
                $"the scale starts at {TacSimTradeWords.Number(scale.Lines[0])}", $"one point a game week, which is {week.Replace(' ', '\u00a0')}",
            }.Where(part => part != null));
        }
    }
}
