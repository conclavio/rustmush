using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>
    /// What the Squad window shows of the player's journey, the checkpoints and what they hold (doc 53 unit CL.57a), from
    /// `atlas.travel`, as `docs/interface/08-panel-feeds.md` describes it. **An order to wait says nothing of the other:**
    /// whether they travel, how far they are, or why the order ended is in no line here. The twins are
    /// `web/src/lib/tacsim/travelFeeds.ts` and the terminal's `squad_desk/travel.rs`.
    /// </summary>
    internal static class TacSimTravelFeeds
    {
        public const string Feed = "atlas.travel";
        private const string Unknown = TacSimFeedWords.Unknown;
        private static readonly Regex RxNumber = new Regex(@"^#[0-9]+$", RegexOptions.Compiled);
        private static readonly ConditionalWeakTable<JsonNode, StrongBox<double>> CameAt = new ConditionalWeakTable<JsonNode, StrongBox<double>>();

        private static string Of(JsonNode row, string key) => TacSimFeedWords.Of(row, key, Unknown);

        /// <summary>
        /// The seconds since an answer came. Its times are the server's, so the player's own clock counts only these.
        /// </summary>
        public static double SecondsSince(JsonNode frame, double now) =>
            frame == null ? 0 : Math.Max(0, now - CameAt.GetValue(frame, _ => new StrongBox<double>(now)).Value);

        /// <summary>The real seconds until a moment, both by one clock of the server.</summary>
        internal static double? SecondsTo(JsonNode at, JsonNode now, double rate, double passed) =>
            at.IsNumber && now.IsNumber ? (at.AsLong() - now.AsLong()) / rate - passed : (double?)null;

        private static string InTime(double? left)
        {
            if (left == null) return $"at an {Unknown} time";
            return left > 0 ? $"in about {TacSimSquadFeeds.Span((long)left.Value)}" : "now";
        }

        private static TacSimActCard Card(string title, IEnumerable<string> lines, params TacSimAct[] acts) =>
            new TacSimActCard(string.Join("\n", new[] { $"<b>{title}</b>" }.Concat(lines)), acts);

        private static TacSimActCard Card(string title, params string[] lines) => Card(title, lines, new TacSimAct[0]);

        // ---- The journey ------------------------------------------------------------------------------------

        public static TacSimActCard JourneyCard(JsonNode row, JsonNode frame, double passed)
        {
            // A road can have no name.
            bool named = !row.ContainsKey("way") || !row["way"].IsNull;
            string way = Of(row, "way");
            var lines = new List<string>();
            string title;
            switch (row.Str("kind"))
            {
                case "ship":
                    title = $"Aboard the {Of(row, "vehicle")}, under way";
                    lines.Add("+travel/status says where she is bound and when she arrives.");
                    lines.Add("She may have docked since. REFRESH looks again.");
                    break;
                case "stranded":
                    title = named ? $"Stopped on the {way}" : "Stopped on the way";
                    lines.Add(row.ContainsKey("at") && row["at"].IsNull ? "Where on the road is not known any more." : $"At {Of(row, "at")}.");
                    lines.Add("+travel lists the ends of the road that you can go to.");
                    break;
                case "vehicle":
                    title = $"Aboard the {Of(row, "vehicle")}{(named ? $", on the {way}" : string.Empty)}";
                    AddRoad(lines, row, frame, passed);
                    break;
                case "road":
                    title = named ? $"On the {way}" : "On the way";
                    AddRoad(lines, row, frame, passed);
                    break;
                default:
                    title = $"Your journey: {Unknown}";
                    break;
            }
            // None for a passenger: the journey is the vehicle's, and the server's reason for that is that they do not travel.
            if (row["can_cancel"].Kind == JsonKind.Bool && !row.Bool("can_cancel")) return Card(title, lines.ToArray());
            var act = Cancel(row);
            if (act.IsOn) lines.Add(row.Bool("turns_back") ? "TURN BACK takes you to the room you left." : "STOP HERE leaves you on the road, where you are.");
            return Card(title, lines, act);
        }

        private static TacSimAct Cancel(JsonNode row)
        {
            bool told = row["turns_back"].Kind == JsonKind.Bool;
            string label = told && !row.Bool("turns_back") ? "STOP HERE" : "TURN BACK";
            var gate = PortGateButton.From(row, "can_cancel");
            // Nobody stays on the road without having been told (Q-53-7).
            return gate.Interactable && !told
                ? TacSimAct.Off(label, "The server did not say whether it takes you back or leaves you on the road.")
                : TacSimAct.From(label, gate, TacSimTravelSeatsOrdersState.BuildTravelCancelCommand());
        }

        private static void AddRoad(List<string> lines, JsonNode row, JsonNode frame, double passed)
        {
            string at = Of(row, "at");
            var held = row["held"];
            if (!row.ContainsKey("held")) lines.Add($"Past {at}. Whether somebody stopped it: {Unknown}");
            else if (held.IsNull) lines.Add($"Past {at}.");
            else
            {
                double? left = SecondsTo(held["since_ic"], frame["now_ic"], TacSimVoidOffer.IcRate, passed);
                string ago = left == null ? $"at an {Unknown} time" : $"{TacSimSquadFeeds.Span((long)-left.Value)} ago";
                lines.Add($"<color=#FFCC66>Stopped at {at} by {Of(held, "by_name")}, {ago}.</color>");
            }
            // Nobody knows the hour of a journey that is held.
            string When(JsonNode moment) => InTime(SecondsTo(moment, frame["now_ic"], TacSimVoidOffer.IcRate, passed));
            var next = row["next"];
            if (!row.ContainsKey("next")) lines.Add($"Next: {Unknown}");
            else if (!next.IsNull) lines.Add($"Next is {Of(next, "name")}{(held.IsNull ? $", {When(next["due_ic"])}" : string.Empty)}.");
            if (held.IsNull) lines.Add($"Arrives {When(row["arrival_ic"])}.");
            if (!row.ContainsKey("destination")) lines.Add($"Where you go: {Unknown}");
            else if (!row["destination"].IsNull) lines.Add($"You go to {Of(row, "destination")}.");
        }

        // ---- The watch --------------------------------------------------------------------------------------

        /// <summary>
        /// What the player watches, the checkpoints that they could watch from here, the vehicle that stands here, whom they wait
        /// for and what they hold.
        /// </summary>
        public static List<TacSimActCard> WatchCards(JsonNode watch, JsonNode frame, double passed)
        {
            var cards = new List<TacSimActCard> { Watching(watch) };
            foreach (var row in TacSimFeedWords.Rows(watch["checkpoints"]))
            {
                string command = row["name"].Kind == JsonKind.String ? TacSimTravelSeatsOrdersState.BuildStakeoutStartCommand(row.Str("name")) : null;
                cards.Add(Card(Of(row, "name"), new[] { Ways(row) }, TacSimAct.From("WATCH", PortGateButton.From(row, "can_watch"), command)));
            }
            AddLine(cards, watch["checkpoints"], "No road out of here has a checkpoint you could watch.");

            var vehicle = watch["vehicle_here"];
            if (!watch.ContainsKey("vehicle_here")) cards.Add(Card($"A vehicle here: {Unknown}"));
            else if (vehicle.IsNull) cards.Add(Card("No vehicle stands here", "REFRESH looks again."));
            else cards.Add(Card($"{Of(vehicle, "name")} stands here", new[] { "Board it and it will take you.", "It may have left since. REFRESH looks again." },
                TacSimAct.From("HOLD VEHICLE", PortGateButton.From(vehicle, "can_hold"), TacSimTravelSeatsOrdersState.BuildInterceptCommand(Number(vehicle)))));

            var other = watch["waiting_for"];
            if (!watch.ContainsKey("waiting_for")) cards.Add(Card($"Whom you wait for: {Unknown}"));
            else if (other.IsNull) cards.Add(Card("You wait for nobody"));
            else cards.Add(Card($"You wait for {Of(other, "name")}", new[] { "If they come to where you are, you stop them." }, Release("STOP WAITING", other)));

            foreach (var row in TacSimFeedWords.Rows(watch["holding"]))
                cards.Add(Card($"You hold {Of(row, "name")} at {Of(row, "at")}", new[] { HoldEnds(row, frame, passed) }, Release("LET GO", row)));
            AddLine(cards, watch["holding"], "You hold nobody.");
            return cards;
        }

        private static TacSimActCard Watching(JsonNode watch)
        {
            var watching = watch["watching"];
            if (!watch.ContainsKey("watching")) return Card($"What you watch: {Unknown}");
            if (watching.IsNull) return Card("You watch no checkpoint");
            return Card($"You watch {Of(watching, "checkpoint")}", new[] { Ways(watching), "Whatever comes along stops in front of you." },
                TacSimAct.Free("END WATCH", TacSimTravelSeatsOrdersState.BuildStakeoutEndCommand()));
        }

        private static string Ways(JsonNode row) => row["ways"].IsArray
            ? $"On the {MushProtocol.EscapeUnityRichText(string.Join(", the ", row["ways"].AsArray().Select(way => way.AsString(Unknown))))}."
            : $"On: {Unknown}";

        /// <summary>What a list says beside its rows, in a card of its own.</summary>
        private static void AddLine(List<TacSimActCard> cards, JsonNode list, string empty)
        {
            string line = !list["rows"].IsArray ? TacSimFeedWords.UnknownList
                : TacSimFeedWords.CutLine(list) ?? (TacSimFeedWords.Rows(list).Count == 0 ? empty : null);
            if (line != null) cards.Add(new TacSimActCard(line));
        }

        /// <summary>The number of somebody or something for a command, or "".</summary>
        private static string Number(JsonNode who)
        {
            string id = who.Str("id", string.Empty);
            return RxNumber.IsMatch(id) ? id : string.Empty;
        }

        private static TacSimAct Release(string label, JsonNode who) =>
            TacSimAct.Free(label, TacSimTravelSeatsOrdersState.BuildInterceptReleaseCommand(Number(who)));

        private static string HoldEnds(JsonNode row, JsonNode frame, double passed)
        {
            string by = row.Str("by");
            if (by == "stakeout") return "It lasts as long as somebody stays at the checkpoint.";
            return $"It ends by itself {InTime(by == "intercept" ? SecondsTo(row["ends_utc"], frame["now_utc"], 1, passed) : null)}.";
        }

        /// <summary>
        /// What a typed name got: the one the player waits for, or a vehicle that they hold. `+intercept` takes a part of its name.
        /// </summary>
        public static List<string> InterceptedBy(string typed, JsonNode watch) =>
            new[] { watch["waiting_for"] }.Concat(TacSimFeedWords.Rows(watch["holding"]))
                .Where(who => who.Str("id") == typed || who.Str("name", string.Empty).IndexOf(typed, StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(who => who.Str("id")).ToList();
    }
}
