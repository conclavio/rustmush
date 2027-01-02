using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.World;
using static TacSim.UI.TacSimTreasury;

namespace TacSim.UI
{
    /// <summary>
    /// How the tab Jobs &amp; crew writes a job, a person and a time, in one place for all its sections. The rows are those of `port.jobs`, and `custody` and the
    /// passengers have some of the same fields. A field that is not there is unknown, never zero.
    /// </summary>
    internal static class TacSimJobWords
    {
        internal const string NoWage = "no wage", You = "you";
        private const string Unknown = TacSimFeedWords.Unknown;
        private const double Day = 86_400.0, UsualRate = 24.0;

        private static readonly Dictionary<string, string> Kinds = new Dictionary<string, string>
        {
            { "haul", "Haul" }, { "escort", "Escort" }, { "retrieval", "Retrieval" }, { "survey", "Survey" }, { "passage", "Passage" }, { "crew", "Crew" },
        };

        /// <summary>A word of the server that this client does not know, without the signs of a code.</summary>
        internal static string Word(JsonNode row, string key) => IsText(row, key) ? row.Str(key).Replace('_', ' ') : Unknown;

        private static JsonNode AboutOf(JsonNode row) => row[row.Str("kind", string.Empty)];
        /// <summary>A name that is not told is unknown, whether it is null or not there.</summary>
        private static string Named(JsonNode row, string key) => Plain(row, key, Unknown);
        private static string PortOf(JsonNode port) => Named(port, "port_name");

        /// <summary>`mining, recovery and combat`</summary>
        private static string Joined(IReadOnlyList<string> words) => words.Count < 2 ? string.Concat(words) : $"{string.Join(", ", words.Take(words.Count - 1))} and {words[words.Count - 1]}";

        // ---- A job ------------------------------------------------------------------------------------------------------

        /// <summary>The kinds of jobs as the server calls them, in the order of the pills.</summary>
        internal static IReadOnlyList<string> AllKinds { get; } = Kinds.Keys.ToArray();
        /// <summary>What a pill reads: `Haul`, and `Job` for a kind that this client does not know.</summary>
        internal static string NameOf(string kind) => kind != null && Kinds.TryGetValue(kind, out string name) ? name : "Job";

        /// <summary>What a row begins with: `Haul`, `Escort in a field`, and `Job` for a kind that this client does not know.</summary>
        internal static string Kind(JsonNode row) => row.Str("kind") == "escort" && row["escort"]["journey"].Str("kind") == "field" ? "Escort in a field" : NameOf(row.Str("kind"));

        /// <summary>The kind with the word of the command, such as `haul:19`. Two kinds can have the same word.</summary>
        internal static string Key(JsonNode row) => $"{row.Str("kind")}:{Plain(row, "job")}";

        /// <summary>What a job is about, in a few words: `3 t of metal concentrate to Stickney Yards`. How far a survey is does not stand in it.</summary>
        internal static string About(JsonNode row)
        {
            var about = AboutOf(row);
            switch (row.Str("kind"))
            {
                case "haul": return $"{Goods(about)} to {PortOf(about["to"])}";
                case "escort": return $"{Plain(about, "hull_name", "whoever takes the haul")}, {Journey(about["journey"])}";
                case "retrieval": return $"{Named(about, "hull_name")} to {PortOf(about["to"])}";
                case "survey":
                    string block = $"block {Named(about, "block")} of {PortOf(about)}";
                    return about.ContainsKey("pockets_done") || !about["pocket_count"].IsNumber ? block : $"{block}, {TacSimTradeWords.Count(about.Long("pocket_count"))} pockets";
                case "passage": return $"{Named(about["traveler"], "name")} to {PortOf(about["to"])}";
                case "crew": return $"{Named(about["person"], "name")}, {Skills(about)}";
                default: return Named(row, "subject");
            }
        }

        /// <summary>The same in a sentence, behind what is done with it: `the haul of 3 t of metal concentrate to Stickney Yards`, `the escort of Poster Moth at Ahuna Flank`.</summary>
        internal static string The(JsonNode row)
        {
            string kind = NameOf(row.Str("kind")).ToLowerInvariant();
            if (row.Str("kind") != "escort") return $"the {kind} of {About(row)}";
            var about = AboutOf(row);
            var way = about["journey"];
            return $"the {kind} of {Plain(about, "hull_name", "whoever takes the haul")} {(way.Str("kind") == "passage" ? "from " : string.Empty)}{Journey(way)}";
        }

        /// <summary>Whether the server said all that a player has to know before they take this job: what it is about, the pay, the bond and the time.</summary>
        internal static bool SaysItsTerms(JsonNode row)
        {
            bool IsNamed(JsonNode place) => IsText(place, "port_name");
            bool IsToldAbout()
            {
                var about = AboutOf(row);
                switch (row.Str("kind"))
                {
                    case "haul": return about["qty"].IsNumber && IsText(about, "good_label") && IsNamed(about["to"]);
                    case "escort":
                        var way = about["journey"];
                        return about.ContainsKey("hull_name") && (way.Str("kind") == "passage" ? IsNamed(way["from"]) && IsNamed(way["to"]) : way.Str("kind") == "field" && IsNamed(way));
                    case "retrieval": return IsText(about, "hull_name") && IsNamed(about["to"]);
                    case "survey": return IsText(about, "block") && IsNamed(about) && about["pocket_count"].IsNumber;
                    default: return false;
                }
            }
            var term = row["term"];
            bool hasTime = term.Str("kind") == "from_acceptance" ? term["term_ic_secs"].IsNumber : term.Str("kind") == "by" ? term["deadline_ic"].IsNumber : term.Str("kind") == "on_performance";
            return row["pay_minor"].IsNumber && (row["bond_minor"].IsNumber || IsNullField(row, "bond_minor")) && hasTime && IsToldAbout();
        }

        private static string Goods(JsonNode haul)
        {
            string name = Named(haul, "good_label"), good = haul.Str("good");
            if (!haul["qty"].IsNumber) return $"an unknown amount of {name}";
            return TacSimTradeWords.Goods(haul.Long("qty"), TacSimReference.HasGood(good) ? TacSimReference.Text("goods", good, "unit") : string.Empty, name);
        }

        private static string Journey(JsonNode way) => way.Str("kind") == "passage" ? $"{PortOf(way["from"])} to {PortOf(way["to"])}" : way.Str("kind") == "field" ? $"at {PortOf(way)}" : "on an unknown journey";

        /// <summary>Where the hull of a retrieval lies: `lies at Ahuna Flank`. Empty when it is not told any more, and for every other job.</summary>
        internal static string Lies(JsonNode row)
        {
            var about = row["retrieval"];
            if (!about.IsObject || IsNullField(about, "lies")) return string.Empty;
            var lies = about["lies"];
            switch (lies.Str("kind"))
            {
                case "site": return $"lies at {PortOf(lies)}";
                case "aboard": return IsText(lies, "carrier_name") ? $"lies aboard the {lies.Str("carrier_name")}" : "lies aboard an unknown ship";
                case "elsewhere": return "lies elsewhere";
                default: return "where it lies is unknown";
            }
        }

        /// <summary>Who has this part in a job in hand, `poster` or `taker`: `you`, a name, or null when nobody has it yet. An organization always has its name.</summary>
        internal static string Who(JsonNode row, string role)
        {
            if (IsNullField(row, role)) return null;
            bool isMine = row["roles"].AsArray()?.Exists(one => one.AsString() == role) == true;
            return isMine && row[role].Str("kind") != "organization" ? You : Named(row[role], "name");
        }

        /// <summary>The number of a job where another row of the list reads the same, such as `#19`, and else null.</summary>
        internal static string Number(IEnumerable<JsonNode> rows, JsonNode row) => Number(rows, row, one => $"{Kind(one)} {About(one)}", "job");

        /// <summary>The same for rows of another list.</summary>
        /// <param name="reads">What the player sees of a row.</param>
        /// <param name="key">The field that has the number.</param>
        internal static string Number(IEnumerable<JsonNode> rows, JsonNode row, Func<JsonNode, string> reads, string key)
        {
            string number = Plain(row, key), its = reads(row);
            if (!rows.Any(one => Plain(one, key) != number && reads(one) == its)) return null;
            return number.Length > 0 && number.All(char.IsDigit) ? "#" + number : number;
        }

        // ---- A person ---------------------------------------------------------------------------------------------------

        /// <summary>`officer`, and `unknown` when it is not there.</summary>
        internal static string Rank(JsonNode row) => Word(row, "rank");

        /// <summary>`mining and recovery`, and `no duty` for somebody without one.</summary>
        internal static string Duties(JsonNode row)
        {
            var duties = row["duties"].AsArray();
            return duties == null ? "unknown duties" : duties.Count == 0 ? "no duty" : Joined(duties.ConvertAll(duty => duty.AsString(Unknown).Replace('_', ' ')));
        }

        /// <summary>`a rating for mining and technician`</summary>
        internal static string Skills(JsonNode row)
        {
            string rank = Rank(row);
            return $"{(rank == Unknown ? "of unknown rank" : rank == "rating" ? "a rating" : rank == "officer" ? "an officer" : $"of the rank {rank}")} for {Duties(row)}";
        }

        /// <summary>Where a hire is, from `location`. Of a captive it says nothing but that.</summary>
        internal static string Place(JsonNode location)
        {
            switch (location.Str("kind"))
            {
                case "port": return $"in port at {PortOf(location)}";
                case "ship": return IsText(location, "hull_name") ? $"aboard the {location.Str("hull_name")}" : "aboard an unknown ship";
                case "unit": return IsText(location, "unit_name") ? $"in {location.Str("unit_name")}" : "in an unknown rig";
                case "captured": return "captured";
                case "elsewhere": return "elsewhere";
                default: return Unknown;
            }
        }

        /// <summary>A game day is an hour of the player.</summary>
        internal static bool IsDayAnHour => !TacSimIcRate.IsStopped && TacSimIcRate.Now == UsualRate;

        /// <summary>
        /// The wage of a person: `20 cr an hour (game day)`, and under it `480 cr a real day`. At another rate of the clock `20 cr a game day` alone.
        /// <see cref="NoWage"/> when the port has nobody to pay it to.
        /// </summary>
        internal static (string Words, string Under) Wage(JsonNode row)
        {
            if (IsNullField(row, "payee") || IsNullField(row, "daily_wage_minor")) return (NoWage, null);
            if (!row["daily_wage_minor"].IsNumber) return (Unknown, null);
            long daily = row.Long("daily_wage_minor");
            return IsDayAnHour ? ($"{TacSimKitWords.Credits(daily)} an hour (game day)", $"{TacSimKitWords.Credits(daily * (long)UsualRate)} a real day") : ($"{TacSimKitWords.Credits(daily)} a game day", null);
        }

        // ---- Times ------------------------------------------------------------------------------------------------------

        /// <summary>`28 game days`, and `22.1 game days` when they are not whole.</summary>
        private static string Game(double icSecs)
        {
            if (icSecs < Day || icSecs % Day != 0.0) return TacSimChartWords.Game(icSecs);
            return icSecs == Day ? "1 game day" : $"{TacSimTradeWords.Count((long)(icSecs / Day))} game days";
        }

        /// <summary>A length of time that is fixed, such as the term of a job: `1 d 4 h` and `28 game days`. While the clock of the game stands nobody knows the first, and it is null.</summary>
        internal static (string Real, string Game) Term(double icSecs) => (TacSimIcRate.IsStopped ? null : TacSimMoneyWords.Span(icSecs / TacSimIcRate.Now), Game(icSecs));

        /// <summary>How long it was to a moment of the game, such as `deadline_ic`, when the answer was made, in seconds of the game. Null when nobody has said.</summary>
        internal static double? SecsTo(JsonNode deadlineIc, JsonNode frame) => deadlineIc.IsNumber && frame != null && frame["now_ic"].IsNumber ? deadlineIc.AsLong() - frame.Long("now_ic") : (double?)null;

        /// <summary>The same now. Not over 0 when it has passed.</summary>
        /// <param name="passed">How many real seconds ago the answer came.</param>
        internal static double? LeftOf(double? icSecs, double passed) => icSecs - (TacSimIcRate.IsStopped ? 0.0 : Math.Max(0.0, passed) * TacSimIcRate.Now);

        /// <summary>How long is still left: `22 h 05 min (22.1 game days)`. It never says more than there is. Empty when it has passed, and null when nobody has said.</summary>
        /// <param name="icSecs">In seconds of the game, as of the answer.</param>
        /// <param name="passed">How many real seconds ago the answer came.</param>
        internal static string Left(double? icSecs, double passed)
        {
            if (!(LeftOf(icSecs, passed) is { } left)) return null;
            if (left <= 0.0) return string.Empty;
            var (real, game) = Term(left);
            return real == null ? game : $"{real} ({game})";
        }

        /// <summary>The hour when it is over, in the player's own time: `until 05:39 (12:39 UTC)`, `until tomorrow 01:34 (08:34 UTC)`, and `until Tue 5 Jan, 21:30` for a day further off. Null when nobody knows it, and when it has passed.</summary>
        /// <param name="frame">The answer, for its `now_utc`.</param>
        internal static string Until(double? icSecs, JsonNode frame, double passed)
        {
            if (!(LeftOf(icSecs, passed) > 0.0) || TacSimIcRate.IsStopped || frame == null || !frame["now_utc"].IsNumber) return null;
            long then = frame.Long("now_utc"), now = then + (long)Math.Max(0.0, passed), at = then + (long)Math.Floor(icSecs.Value / TacSimIcRate.Now);
            string day = TacSimOwnTime.Day(at, now);
            return day == "today" ? $"until {TacSimOwnTime.Clock(at)}" : day == "tomorrow" ? $"until tomorrow {TacSimOwnTime.Clock(at)}" : $"until {TacSimOwnTime.DayAndHour(at)}";
        }
    }
}
