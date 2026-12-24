using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>
    /// What the Squad window shows of the relay foundry and of the relief cruiser (doc 53 unit CL.59), from `port.network`,
    /// as `docs/interface/08-panel-feeds.md` describes it. **How many private pairs there are is a secret, and where the
    /// other half of a pair stands is one too:** a player who is no official reads no count, and no line here says a word
    /// about a half that is not theirs. The twins are `web/src/lib/tacsim/foundryFeeds.ts` and the terminal's
    /// `squad_desk/foundry.rs`.
    /// </summary>
    internal static class TacSimFoundryFeeds
    {
        public const string Feed = "port.network";
        private const string Unknown = TacSimFeedWords.Unknown;
        private const string Good = "#66EEAA", Warns = "#FFCC66", Quiet = "#8EB0CA";

        private static string Of(JsonNode row, string key, string whenNull = "none") => TacSimFeedWords.Of(row, key, whenNull);

        /// <summary>One of two texts, or <paramref name="what"/> with "unknown" when the server did not say.</summary>
        private static string Whether(JsonNode row, string key, string yes, string no, string what) =>
            row[key].Kind != JsonKind.Bool ? $"{what}: {Unknown}" : row.Bool(key) ? yes : no;

        private static TacSimActCard Card(string title, string color, string state, IEnumerable<string> lines, params TacSimAct[] acts) =>
            new TacSimActCard(string.Join("\n", new[] { $"<b>{title}</b> <color={color}>[{state}]</color>" }.Concat(lines)), acts);

        /// <summary>A line of the window. Plain text, or null for none.</summary>
        private static void Say(List<TacSimActCard> cards, string line)
        {
            if (!string.IsNullOrEmpty(line)) cards.Add(new TacSimActCard(line));
        }

        // ---- The foundry --------------------------------------------------------------------------------

        /// <summary>The foundry, and below it the relief cruiser. They come in one answer, so its trouble is said once.</summary>
        public static List<TacSimActCard> Cards(PortSectionView foundry, PortSectionView fleet)
        {
            var cards = FoundryCards(foundry);
            cards.AddRange(FleetCards(fleet, fleet.Notice == foundry.Notice ? null : fleet.Notice));
            return cards;
        }

        /// <summary>The foundry, the player's own pairs, and the halves that stand installed where they are.</summary>
        private static List<TacSimActCard> FoundryCards(PortSectionView view)
        {
            var cards = new List<TacSimActCard>();
            if (view.Notice != null) Say(cards, MushProtocol.EscapeUnityRichText(view.Notice));
            if (view.Data == null) return cards;
            cards.Add(FoundryCard(view.Data));

            var pairs = view.Data["pairs"];
            foreach (var pair in TacSimFeedWords.Rows(pairs))
            {
                cards.Add(PairCard(pair));
                cards.AddRange((pair["halves"].AsArray() ?? new List<JsonNode>()).ConvertAll(HalfCard));
            }
            bool isUnread = pairs.Bool("record_unreadable");
            if (!pairs["rows"].IsArray) Say(cards, $"Your relay pairs: {TacSimFeedWords.UnknownList}");
            else if (isUnread) Say(cards, "A record cannot be read, so there can be more.");
            else if (TacSimFeedWords.Rows(pairs).Count == 0) Say(cards, "You have no relay pair.");
            Say(cards, TacSimFeedWords.CutLine(pairs));

            var mounts = view.Data["mounts_here"];
            cards.AddRange(TacSimFeedWords.Rows(mounts).ConvertAll(MountCard));
            if (!mounts["rows"].IsArray) Say(cards, $"Installed here: {TacSimFeedWords.UnknownList}");
            else if (TacSimFeedWords.Rows(mounts).Count == 0) Say(cards, "You see no installed relay half here.");
            Say(cards, TacSimFeedWords.CutLine(mounts));
            return cards;
        }

        private static TacSimActCard FoundryCard(JsonNode row)
        {
            string title = Of(row, "facility_name", "The lunar relay foundry");
            if (row["is_commissioned"].Kind == JsonKind.Bool && !row.Bool("is_commissioned"))
                return Card(title, Warns, "not commissioned yet", new string[0]);
            string color = row["is_ready"].Kind != JsonKind.Bool ? Quiet : row.Bool("is_ready") ? Good : Warns;
            string owner = row.ContainsKey("owner") ? Of(row["owner"], "name", "nobody") : Unknown;
            var lines = new List<string> { $"It stands at {Of(row, "place_name", "a place that is gone")}, and {owner} runs it." };
            lines.AddRange(CountLines(row));
            return Card(title, color, Whether(row, "is_ready", "in service", "needs repair", "state"), lines,
                TacSimAct.From("ISSUE STOCK", PortGateButton.From(row, "can_issue_stock"), TacSimRelayFoundryAndMusterState.BuildRelayPairStockCommand(),
                    "the foundry issues its starting blanks once."));
        }

        /// <summary>The counts are for an official who stands there. For everybody else they are null, and nothing stands here.</summary>
        private static string[] CountLines(JsonNode foundry)
        {
            if (foundry.ContainsKey("blanks") && foundry["blanks"].IsNull) return new string[0];
            var row = foundry["blanks"];
            if (row.Bool("record_unreadable")) return new[] { "The counts of the foundry cannot be read." };
            string limit = Of(row, "limit");
            return new[]
            {
                $"Blanks: {Of(row, "received")} received, {Of(row, "issued")} of {limit} issued.",
                $"Pairs made: {Of(row, "fabricated")} of {limit}.",
                Whether(row, "stock_issued", "The starting blanks are issued.", "The starting blanks are not issued yet.", "Whether the starting blanks are issued")
            };
        }

        /// <summary>The server sends null for `can_collect` once there is nothing left to collect.</summary>
        private static TacSimActCard PairCard(JsonNode pair)
        {
            bool waits = pair.Str("state") == "to_collect";
            return Card($"Pair {Of(pair, "work_order")}", waits ? Good : Quiet, waits ? "waits for you at the foundry" : Of(pair, "state"), new string[0],
                TacSimAct.From("COLLECT", PortGateButton.From(pair, "can_collect"), TacSimRelayFoundryAndMusterState.BuildRelayPairCollectCommand(pair.Str("work_order"))));
        }

        /// <summary>A half has the one act of where it is, and none while it stands installed.</summary>
        private static TacSimActCard HalfCard(JsonNode half)
        {
            bool isAboard = half.Bool("is_aboard"), isInstalled = half.Bool("is_installed");
            string place = Of(half, "place_name", "a place that is gone");
            var act = TacSimAct.From(isAboard ? "UNLOAD" : "LOAD", PortGateButton.From(half, isAboard ? "can_unload" : "can_load"),
                TacSimRelayFoundryAndMusterState.BuildRelayPairCargoCommand(!isAboard, half.Str("id")));
            return Card($"Your half {Of(half, "id")}", isInstalled ? Good : Quiet,
                Whether(half, "is_installed", "installed", isAboard ? "aboard" : "not installed", "installed"),
                new[] { isAboard ? $"Aboard the {place}." : $"At {place}." },
                isInstalled ? new TacSimAct[0] : new[] { act });
        }

        /// <summary>A half that stands installed where the player is, whoever's it is. Nothing here says whose.</summary>
        private static TacSimActCard MountCard(JsonNode mount) =>
            Card(Of(mount, "name", "A relay half"), Quiet, "installed here",
                new[]
                {
                    "Discover files what you see here as intelligence.",
                    "The first discovery of a pair also puts it in the public chronicle for good, with your name, and advances the Concord's campaign against private pairs."
                },
                TacSimAct.From("DISCOVER", PortGateButton.From(mount, "can_discover"), TacSimRelayFoundryAndMusterState.BuildRelayPairDiscoverCommand(mount.Str("half_id")),
                    "puts this pair in the public chronicle for good, with your name."));

        // ---- The relief cruiser -------------------------------------------------------------------------

        /// <summary>
        /// How far the program is, with a card for each act, so that each button has its room, and the whole pairs of the
        /// cruiser's commander.
        /// </summary>
        private static List<TacSimActCard> FleetCards(PortSectionView view, string notice)
        {
            var cards = new List<TacSimActCard>();
            if (view.State == PortSectionState.NotHere)
            {
                Say(cards, "There is no relief program.");
                return cards;
            }
            if (notice != null) Say(cards, MushProtocol.EscapeUnityRichText(notice));
            if (view.Data == null) return cards;
            var row = view.Data;
            string hull = Of(row, "hull_name");
            // For a line that is escaped when it is drawn.
            string plainHull = row.Str("hull_name", Unknown);
            var stands = row.ContainsKey("repair_text") && row["repair_text"].IsNull
                ? new string[0]
                : new[] { $"The program stands still: {Of(row, "repair_text")}" };
            cards.Add(Card($"A Half Afloat: the relief cruiser {hull}", Good, $"{Of(row, "steps_done")} of {Of(row, "step_count")} steps", stands));

            var payments = row["payments"];
            cards.Add(new TacSimActCard(
                $"Payments: {Of(payments, "made")} of {Of(payments, "needed")}, {Of(payments, "unit_text")} each.{NextPayment(payments, view.Frame)}",
                TacSimAct.From("FUND FLEET", PortGateButton.From(row, "can_fund"), TacSimRelayFoundryAndMusterState.BuildRelayFleetFundCommand(),
                    $"pledges {payments.Str("needed", Unknown)} payments of {payments.Str("unit_text", Unknown)} from the Fleet treasury, the first one now.")));
            cards.Add(new TacSimActCard(
                Whether(row, "consent_given", "The Postmaster has consented.", "The Postmaster has not consented yet.", "Whether the Postmaster has consented"),
                TacSimAct.From("POSTMASTER CONSENT", PortGateButton.From(row, "can_consent"), TacSimRelayFoundryAndMusterState.BuildRelayFleetConsentCommand(),
                    "records the Postmaster's consent for good.")));

            string pair = PairLine(row);
            // Null: whether she relays is not for this player.
            if (!row.ContainsKey("is_relaying") || !row["is_relaying"].IsNull)
                pair += "\n" + Whether(row, "is_relaying", "She relays now.", "She does not relay now.", "Whether she relays");
            cards.Add(new TacSimActCard(pair,
                TacSimAct.From("REMOVE PAIR", PortGateButton.From(row, "can_remove"), TacSimRelayFoundryAndMusterState.BuildRelayFleetRemoveCommand(),
                    $"takes the relay pair out of the {plainHull}, and she cannot relay until it is fitted again.")));

            foreach (var refit in TacSimFeedWords.Rows(row["refits"]))
            {
                // The first one that is fitted stays hers: she takes no other.
                string binds = row.Bool("is_refitted") ? null : $"binds pair {refit.Str("work_order", Unknown)} to the {plainHull} for good.";
                cards.Add(Card($"Pair {Of(refit, "work_order")}", Quiet, "both halves are yours", new string[0],
                    TacSimAct.From("REFIT", PortGateButton.From(refit, "can_refit"), TacSimRelayFoundryAndMusterState.BuildRelayFleetRefitCommand(refit.Str("work_order")), binds)));
            }
            if (!row["refits"]["rows"].IsArray) Say(cards, $"Your whole relay pairs: {Unknown}");
            Say(cards, TacSimFeedWords.CutLine(row["refits"]));
            return cards;
        }

        private static string PairLine(JsonNode row) => row.Bool("is_refitted")
            ? Whether(row, "is_mounted", "Her relay pair is mounted.", "Her relay pair has been taken out, and only that one can go back.", "Whether her relay pair is mounted")
            : Whether(row, "is_refitted", string.Empty, "No relay pair has been fitted to her yet.", "Whether a relay pair has been fitted to her");

        /// <summary>It is for those who act for the Fleet, and null for everybody else.</summary>
        private static string NextPayment(JsonNode payments, JsonNode frame)
        {
            if (!payments["next_ic"].IsNumber || !frame["now_ic"].IsNumber) return string.Empty;
            long left = payments.Long("next_ic") - frame.Long("now_ic");
            return left > 0 ? $" The next one is due in {TacSimSquadFeeds.Span((long)(left / TacSimVoidOffer.IcRate))}." : " The next one is due now.";
        }
    }
}
