using System.Globalization;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>
    /// The two acts that a quest sends the player to and that need no desk of their own: the prospecting license and the lease of a rig.
    /// They have the rules and the commands of the treasury and of the rigs, and the words and prices of the kit. Each takes a second
    /// press. The first one sends nothing: what it costs stands on the button already.
    /// </summary>
    internal static class TacSimPortActs
    {
        internal const string LicenseId = "license:buy", LeaseId = "rig:lease";

        /// <param name="view">`license` of `port.operations`.</param>
        internal static TacSimAct License(PortSectionView view, string label)
        {
            if (view.Data == null) return Unread(view, label, LicenseId);
            var row = view.Data;
            var act = TacSimTreasury.LicenseAct(row);
            act.Label = label;
            act.Id = LicenseId;
            act.Price = Money(row, "fee_minor");
            if (act.Command != null) act.Names = $"pays {act.Price} for {Term(row["term_ic_days"])} of the prospecting license.";
            return act;
        }

        /// <param name="rigs">`rigs` of `port.operations`.</param>
        /// <param name="termEnded">
        /// The term of a rig has ended since that was read (<see cref="TacSimHudController.RigTermEnded"/>). Occator takes more then than the
        /// act names, so it is off.
        /// </param>
        internal static TacSimAct Lease(PortSectionView rigs, string label, bool termEnded)
        {
            if (rigs.Data == null) return Unread(rigs, label, LeaseId);
            var row = Prospector(rigs);
            if (row == null) return new TacSimAct { Id = LeaseId, Label = label, IsUnknown = true, Reason = "The server did not say what Occator leases." };
            var act = TacSimSquadFeeds.LeaseAct(rigs.Data, row, termEnded);
            act.Label = label;
            act.Id = LeaseId;
            act.Price = Money(row, "fee_minor");
            if (act.Command == null) return act;
            act.Total = TacSimKitWords.Credits(row.Long("fee_minor") + row.Long("deposit_minor"));
            act.Names = $"leases a surface rig into your bay for {act.Price} for {Term(row["term_ic_days"])}, and holds {Money(row, "deposit_minor")} as a deposit that you get back.{TacSimSquadFeeds.Settles(rigs.Data)}";
            return act;
        }

        /// <summary>`5,000 cr`, which goes out beside the fee of the lease, or null while it is not known.</summary>
        internal static string DepositOf(PortSectionView rigs) => Prospector(rigs) is { } row ? Money(row, "deposit_minor") : null;

        /// <summary>The rig that every player begins with. The others have the name of a design.</summary>
        internal static JsonNode Prospector(PortSectionView rigs)
        {
            if (rigs.Data == null || !rigs.Data["lease_offers"].IsArray) return null;
            foreach (var row in rigs.Data["lease_offers"].AsArray())
                if (row.ContainsKey("design") && row["design"].IsNull) return row;
            return null;
        }

        private static TacSimAct Unread(PortSectionView view, string label, string id) => new TacSimAct
        {
            Id = id, Label = label, Reason = view.Notice, IsUnknown = view.State != PortSectionState.NotHere,
        };

        private static string Money(JsonNode row, string key) => row[key].IsNumber ? TacSimKitWords.Credits(row.Long(key)) : null;

        /// <summary>`7 days (168 game days)`: the player's own time first.</summary>
        internal static string Term(JsonNode gameDays) => gameDays.IsNumber ? $"{OwnDays(gameDays.AsLong())} ({GameDays(gameDays.AsLong())})" : TacSimFeedWords.Unknown;

        /// <summary>`6 d 23 h left (167 game days)`, of the seconds of the game that are left.</summary>
        internal static string Left(long gameSeconds)
        {
            var (real, game) = SpanOf(gameSeconds);
            return $"{real} left {game}";
        }

        /// <summary>The same in two parts, `6 d 23 h` and `(167 game days)`, for a row that has a name of its own.</summary>
        internal static (string Real, string Game) SpanOf(long gameSeconds) =>
            (TacSimJournalRows.Span((long)(gameSeconds / TacSimIcRate.Now)), $"({(gameSeconds >= Day ? GameDays(gameSeconds / Day) : $"{gameSeconds / 3_600L} game hours")})");

        private const long Day = 86_400L;

        internal static string OwnDays(long gameDays)
        {
            string own = (gameDays / TacSimIcRate.Now).ToString("0.#", CultureInfo.InvariantCulture);
            return $"{own} {(own == "1" ? "day" : "days")}";
        }

        private static string GameDays(long days) => $"{days} {(days == 1L ? "game day" : "game days")}";
    }
}
