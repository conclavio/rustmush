using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>What the charter of the Co-op says, ready for its card.</summary>
    internal sealed class TacSimCharterSheet
    {
        /// <summary>The state in a word or two, for the pill.</summary>
        public string State;
        public TacSimKitTone Tone;
        /// <summary>One sentence behind it, or null.</summary>
        public string Line;
        /// <summary>It has figures and acts. One that is over, or that cannot be read, is its state and nothing else.</summary>
        public bool IsOpen;
        /// <summary>`23,493 of 90,000 cr · 26%`, and how full the bar is, or null when nobody told: the bar is dashed then.</summary>
        public string Saved;
        public float? Share;
        public string Buyout, Gap, Sales, Shares;
        /// <summary>The server said that nothing is left to save. That is not yet that the ship can be bought.</summary>
        public bool HasEnough;
        public TacSimAct Buy, Release;
        /// <summary>What handing the ship back leaves aboard, or null when it cannot be handed back.</summary>
        public string Leaves;
    }

    /// <summary>A row under the charter: what it is about, its words with a second line, what stands at the right end, and a reason under it.</summary>
    internal sealed class TacSimShipRow
    {
        public string Name, Words, Second, Right, Why;
        public bool IsBad;
        /// <summary>The words of a link at the right end, or null.</summary>
        public string Link;
    }

    /// <summary>
    /// What the page `Ship` of the dossier says of a ship of the player: its charter, its sailing plan and its berth, out of `hulls`, `coop` and
    /// `obligations`. It knows no window. What the server did not say is unknown, and never nothing or 0.
    /// </summary>
    internal static class TacSimShipRows
    {
        internal const string BuyId = "charter:buy", ReleaseId = "charter:release";
        internal const string NoShip = "You have no ship.", HasEnough = "You have enough for the buyout.", NoPlan = "You have filed none.", NotRead = "It cannot be read.", NotTold = "not told to you", NothingOwed = "nothing owed";
        internal const string OpenPlan = "Open the sailing plan", Pay = "Pay";
        private const string BuyLine = "+coop/buyout", ReleaseLine = "+coop/release";
        private const string Unknown = TacSimFeedWords.Unknown;
        private const long GameDay = 86_400L;

        private static long? Number(JsonNode row, string key) => TacSimBayDesk.Number(row, key);
        private static string Text(JsonNode row, string key) => row[key].Kind == JsonKind.String && row.Str(key).Length > 0 ? row.Str(key) : null;
        private static string Credits(long? minor) => minor is { } sum ? TacSimKitWords.Credits(sum) : Unknown;
        private static string Count(long number) => TacSimTradeWords.Count(number);
        internal static string IdOf(JsonNode row, string key = "hull_id") => TacSimTradeAndShipState.NormalizeHullRef(row.Str(key, null));

        // ---- The ships --------------------------------------------------------------------------------------------------

        /// <summary>The ships of the player by name, and two of one name by their marks.</summary>
        internal static List<JsonNode> ByName(JsonNode hulls) => TacSimFeedWords.Rows(hulls)
            .OrderBy(row => row.Str("hull_name", string.Empty), StringComparer.OrdinalIgnoreCase).ThenBy(row => row.Str("mark", string.Empty), StringComparer.Ordinal).ToList();

        internal static string NameOf(JsonNode row) => Text(row, "hull_name") ?? "A ship";

        /// <summary>`Dray · FPC-D-0403 · docked at Ceres Freeport`.</summary>
        internal static string Behind(JsonNode row, TacSimShipWhere where) => string.Join(" · ", new[] { Text(row, "class"), Text(row, "mark"), where.Words }.Where(words => !string.IsNullOrEmpty(words)));

        // ---- The charter ------------------------------------------------------------------------------------------------

        /// <param name="row">The section `coop`.</param>
        internal static TacSimCharterSheet CharterOf(JsonNode row)
        {
            TacSimCharterSheet Over(string state, TacSimKitTone tone, string line = null) => new TacSimCharterSheet { State = state, Tone = tone, Line = line };
            if (TacSimBayDesk.Is(row, "record_unreadable", true)) return Over("cannot be read", TacSimKitTone.Open);
            string status = Text(row, "status");
            switch (status)
            {
                case "active": break;
                case "buyout_pending": return Over("being entered", TacSimKitTone.Plain, "The buyout is being entered.");
                case "graduated":
                    return Over("bought out", TacSimKitTone.Plain, TacSimBayDesk.Is(row, "title_is_own", true) ? "The ship is yours." : TacSimBayDesk.Is(row, "title_is_own", false) ? "The ship is not yours any more." : null);
                case "revoked": return Over("ended", TacSimKitTone.Plain);
                case null: return Over(Unknown, TacSimKitTone.Open);
                default: return Over(status.Replace('_', ' '), TacSimKitTone.Open);
            }

            bool inForce = TacSimBayDesk.Is(row, "in_force", true), isOut = TacSimBayDesk.Is(row, "in_force", false);
            long? price = Number(row, "buyout_minor"), gap = Number(row, "buyout_gap_minor") is { } left ? Math.Max(0L, left) : (long?)null, sales = Number(row, "sales"), margin = Number(row, "margin_minor");
            bool isKnown = price > 0 && gap != null;
            // More than the price is never shown, and a share below the whole never reads as the whole.
            long saved = isKnown ? Math.Max(0L, price.Value - gap.Value) : 0L;
            string share = Text(row, "share_words");
            return new TacSimCharterSheet
            {
                State = inForce ? "in force" : isOut ? "not in force" : Unknown, Tone = inForce ? TacSimKitTone.Good : isOut ? TacSimKitTone.Plain : TacSimKitTone.Open, IsOpen = true,
                Line = share == null ? "What the Co-op takes of the trading margin is not told to you." : $"The Co-op takes {share} of the trading margin.",
                Saved = isKnown ? $"{Bare(saved)} of {Credits(price)} · {saved * 100L / price.Value}%" : null, Share = isKnown ? saved / (float)price.Value : (float?)null,
                Buyout = Credits(price), HasEnough = gap == 0, Gap = gap == 0 ? HasEnough : Credits(gap),
                Sales = sales == null ? Unknown : margin == null ? $"{Count(sales.Value)}, with an unknown margin" : $"{Count(sales.Value)}, with a margin of {Credits(margin)}",
                Shares = Credits(Number(row, "shares_minor")), Buy = BuyOf(row, price), Release = ReleaseOf(row), Leaves = LeavesOf(row),
            };
        }

        /// <summary>A sum without the word for its money, for one that has it behind the second one.</summary>
        private static string Bare(long minor)
        {
            const string unit = " cr";
            string words = Credits(minor);
            return words.EndsWith(unit, StringComparison.Ordinal) ? words.Substring(0, words.Length - unit.Length) : words;
        }

        /// <summary>On when the server says so, and never by a sum of this client.</summary>
        private static TacSimAct BuyOf(JsonNode row, long? price)
        {
            string ship = Text(row, "hull_name");
            var act = TacSimTreasury.Ends("Buy the ship", PortGateButton.From(row, "can_buy_out"), BuyLine, $"pays {Credits(price)} and takes the title of the {ship}.", price != null && ship != null);
            (act.Id, act.Price) = (BuyId, price == null ? null : Credits(price));
            return act;
        }

        private static TacSimAct ReleaseOf(JsonNode row)
        {
            string ship = Text(row, "hull_name");
            var left = row["release_forfeits"];
            long? mass = Number(left, "reaction_mass_t"), days = Number(left, "crew_days");
            var act = TacSimTreasury.Ends("Hand the ship back", PortGateButton.From(row, "can_release"), ReleaseLine,
                $"gives up the {ship}, with {(mass is { } t ? Count(t) : Unknown)} t of reaction mass and {(days is { } d ? Count(d) : Unknown)} crew-days of stores. Everybody aboard is put ashore, and the sailing plan stops.",
                ship != null && mass != null && days != null);
            (act.Id, act.Kind, act.Asks) = (ReleaseId, TacSimKitKind.Destructive, "Confirm hand back");
            return act;
        }

        private static string LeavesOf(JsonNode row)
        {
            var left = row["release_forfeits"];
            if (!left.IsObject) return TacSimBayDesk.IsNullIn(row, "release_forfeits") ? null : "What it leaves aboard is not told to you.";
            string mass = Number(left, "reaction_mass_t") is { } t ? $"{Count(t)} t" : "an unknown amount", days = Number(left, "crew_days") is { } d ? $"{Count(d)} crew-days" : "an unknown number of crew-days";
            return $"It leaves aboard: {mass} of reaction mass and {days}.";
        }

        // ---- The plan and the berth -------------------------------------------------------------------------------------

        /// <param name="row">A row of `hulls`.</param>
        /// <param name="nowUtc">When the server wrote it, for the times in its words.</param>
        internal static TacSimShipRow PlanOf(JsonNode row, long nowUtc)
        {
            var plan = row["orders_plan"];
            // The page of the plans shows that of the commanded ship alone.
            var says = new TacSimShipRow { Name = "Sailing plan", Link = TacSimBayDesk.Is(row, "is_commanded", true) ? OpenPlan : null };
            // Null is also what stands there for the plan of somebody else.
            if (TacSimBayDesk.IsNullIn(row, "orders_plan")) says.Words = NoPlan;
            else if (!plan.IsObject) says.Words = Unknown;
            else if (TacSimBayDesk.Is(plan, "record_unreadable", true)) says.Words = NotRead;
            else
            {
                string state = Text(plan, "state") ?? Unknown;
                says.Words = state.Replace('_', ' ');
                string One(string key) => Number(plan, key) is { } count ? Count(count) : Unknown;
                says.Second = $"{One("unfinished_step_count")} of {One("max_step_count")} steps";
                if (state == "held") says.Why = Text(plan["hold"], "reason") is { } reason ? TacSimOwnTime.Said(reason, nowUtc) : "Why is not told to you.";
            }
            return says;
        }

        /// <summary>
        /// What the ship owes for its berth, and what the berth costs. A debt names who it goes to and neither the port nor the ship, so its rate stands here
        /// only when there is one such debt and one ship that it can be about.
        /// </summary>
        /// <param name="hulls">The list of the ships, and <paramref name="debts"/> that of the debts.</param>
        internal static TacSimShipRow BerthOf(JsonNode row, JsonNode hulls, JsonNode debts)
        {
            var arrears = row["berth_arrears"];
            long? owed = Number(arrears, "total_minor");
            bool isBad = owed > 0;
            string owes = TacSimBayDesk.IsNullIn(row, "berth_arrears") ? NotTold : owed == null ? Unknown : isBad ? $"owed {Credits(owed)}" : NothingOwed;
            var says = new TacSimShipRow { Name = "Berth", IsBad = isBad, Link = isBad ? Pay : null };
            if (RateOf(row, hulls, debts) is { } debt)
            {
                (says.Words, says.Right) = ($"{Credits(Number(debt, "amount_minor"))} {Each(debt)}", owes);
                says.Second = Text(debt["counterparty"], "name") is { } to ? $"to {to}" : null;
            }
            else says.Words = owes;
            return says;
        }

        private static bool IsCut(JsonNode list) => list == null || !TacSimBayDesk.Is(list, "truncated", false);

        private static JsonNode RateOf(JsonNode row, JsonNode hulls, JsonNode debts)
        {
            if (IsCut(hulls) || IsCut(debts)) return null;
            // One without a repeat is arrears, and has its place already.
            var rents = TacSimFeedWords.Rows(debts).FindAll(debt => debt.Str("role") == "debtor" && debt.Str("cause") == "berth" && debt["repeat_ic_secs"].IsNumber);
            // The server tells the arrears to who owes for the ship, and to nobody else.
            var berthed = TacSimFeedWords.Rows(hulls).FindAll(ship => (ship.Str("berth_state") == "docked" || ship.Str("berth_state") == "settled") && ship["berth_arrears"].IsObject);
            return rents.Count == 1 && berthed.Count == 1 && IdOf(berthed[0]) == IdOf(row) && Number(rents[0], "amount_minor") != null ? rents[0] : null;
        }

        private static string Each(JsonNode debt) => debt.Long("repeat_ic_secs") == GameDay && TacSimIcRate.Now == 24.0 ? "each hour (each game day)" : TacSimMoneyRows.Rate(debt);
    }
}
