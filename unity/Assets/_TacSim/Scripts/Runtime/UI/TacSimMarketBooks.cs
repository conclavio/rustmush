using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>
    /// What several windows read of the books of a trader as `port.finance` sends them: when a time in a list passes, which goods are
    /// paid for and not yet settled, and the credit line of the character sheet.
    /// The rules of the feed are in `docs/interface/08-panel-feeds.md`.
    /// </summary>
    internal static class TacSimMarketBooks
    {
        public const string Feed = "port.finance";
        public static string Money(long minor) => string.Format(CultureInfo.InvariantCulture, "{0:0.00}cr", minor / 100m);

        /// <summary>
        /// In how many real seconds a time in this list has passed that no hint tells of, or null: in `my_orders` the price of an
        /// open order runs out, in `my_listings` an open listing does, and the server takes a charge of `obligations` within a minute after it falls due.
        /// </summary>
        /// <param name="frame">The answer that the list came with.</param>
        public static double? NextTimeIn(JsonNode list, JsonNode frame)
        {
            var times = new List<double>();
            foreach (var row in TacSimFeedWords.Rows(list))
            {
                if ((row.Str("state") == "open" || row.Bool("is_open")) && row["expires_utc"].IsNumber) times.Add(row.Long("expires_utc") - frame.Long("now_utc"));
                string clock = row["due"].Str("clock");
                if (clock == "utc") times.Add(row["due"].Long("at") - frame.Long("now_utc") + 60);
                else if (clock == "ic") times.Add((row["due"].Long("at") - frame.Long("now_ic")) / TacSimIcRate.Now + 60);
            }
            times.RemoveAll(seconds => seconds <= 0);
            return times.Count > 0 ? times.Min() + 1 : (double?)null;
        }

        /// <summary>The goods in `my_orders` that are paid for and may be aboard, and whose purchase has not settled.</summary>
        public static IEnumerable<string> SettlingGoods(JsonNode orders) =>
            TacSimFeedWords.Rows(orders).Where(row => row.Str("state") == "paid").Select(row => QuestTradeNeed.NormalizeGoodSlug(row.Str("good")));

        /// <summary>The credit line of the character sheet, for a rich text label.</summary>
        public static string CreditLine(PortSectionView view)
        {
            const string label = "<color=#88E5B8><b>CREDIT LINE:</b></color> ";
            if (view.State == PortSectionState.NotHere) return "<color=#FFAA66><b>CREDIT LINE:</b></color> No credit account open";
            string line = view.Data == null
                ? string.Empty
                : $"Posted {TacSimFeedWords.Of(view.Data, "posted_text")} · Held {TacSimFeedWords.Of(view.Data, "held_text")} · Available <b>{TacSimFeedWords.Of(view.Data, "available_text")}</b>";
            if (view.Notice == null) return label + line;
            return label + line + (line.Length > 0 ? " " : string.Empty) + MushProtocol.EscapeUnityRichText(view.Notice);
        }
    }
}
