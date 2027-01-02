using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using static TacSim.UI.TacSimMoneyRows;
using static TacSim.UI.TacSimTreasury;

namespace TacSim.UI
{
    /// <summary>
    /// The rows of the job board (board 11-1), from `board` of `port.jobs`. They keep the order of the server: what the player can take, then the time left, then the
    /// name. Nothing is sorted here, and no row is marked for its pay, its port or a quest.
    /// </summary>
    internal static class TacSimJobRows
    {
        internal const string NotAllTerms = "The server did not say all of its terms.", PickGuard = "Pick a ship or a rig.", UnknownGuards = "Which of your ships and rigs can go is unknown.", NoGuard = "You have no ship and no rig that can go.";
        internal const string PlanPort = "ends at the port of your plan", ForIsidis = "for the Isidis operation", ToBeAgreed = "to be agreed";
        private const string OnTheBond = "The bond comes back with the pay. It goes to whoever posted the job when it is not done.", IntoTheHold = "The goods go into the hold now.";
        private const string Unknown = TacSimFeedWords.Unknown, CanTake = "can_take", None = "none";

        internal static readonly IReadOnlyList<TacSimKitColumn> Columns = new[]
        {
            new TacSimKitColumn { Head = "Job, what you can take first, then by time left", Grows = true, Least = 220f }, new TacSimKitColumn { Head = "Pay", Least = 104f, IsRight = true }, new TacSimKitColumn { Head = "Bond", Least = 84f, IsRight = true },
            new TacSimKitColumn { Head = "Until", Least = 176f }, new TacSimKitColumn(),
        };
        /// <summary>A ship or a rig under an escort: whether it is picked, its name, and why it cannot go.</summary>
        internal static readonly IReadOnlyList<TacSimKitColumn> GuardColumns = new[] { new TacSimKitColumn { Least = 26f }, new TacSimKitColumn { Least = 150f }, new TacSimKitColumn { Grows = true }, new TacSimKitColumn() };

        /// <summary>Whether it stays with `Only what I can take`. Nobody judges a person who offers to work, so that row stays.</summary>
        internal static bool Stays(JsonNode row, bool onlyMine) => !onlyMine || !IsFalse(row, CanTake);

        internal static string NoneOf(string kind) => kind == "crew" ? "Nobody offers to work here." : $"No {(kind == null ? "job" : TacSimJobWords.NameOf(kind).ToLowerInvariant())} is posted here.";

        /// <param name="shown">The rows that are shown, in the order of the server.</param>
        /// <param name="all">All that came. Two that read the same have their numbers, also while only one of them is shown.</param>
        internal static List<TacSimKitTableRow> Board(IReadOnlyList<JsonNode> shown, IReadOnlyList<JsonNode> all, TacSimJobsLook look)
        {
            var rows = new List<TacSimKitTableRow>();
            for (int i = 0; i < shown.Count;)
            {
                string why = SharedReason(shown[i]);
                int to = i + 1;
                while (why != null && to < shown.Count && SharedReason(shown[to]) == why) to++;
                bool once = to - i > 1;
                // The words of the server, and how many rows they are about on a line of its own.
                if (once) rows.Add(new TacSimKitTableRow { Key = $"why:{TacSimJobWords.Key(shown[i])}", Says = $"{why}\nIt holds up the {to - i} jobs under it." });
                for (; i < to; i++) rows.AddRange(Job(shown[i], all, look, once));
            }
            return rows;
        }

        /// <summary>Why the server lets the player not take it, or null.</summary>
        private static string SharedReason(JsonNode row)
        {
            var gate = PortGateButton.From(row, CanTake);
            return gate.Offered && !gate.Interactable && !gate.IsUnknown ? gate.Reason : null;
        }

        private static IEnumerable<TacSimKitTableRow> Job(JsonNode job, IReadOnlyList<JsonNode> all, TacSimJobsLook look, bool reasonIsSaid)
        {
            string key = TacSimJobWords.Key(job), number = TacSimJobWords.Number(all, job);
            var row = new TacSimKitTableRow { Key = $"job:{key}", Cells = new[] { Name(job, number, Facts(job, look)), Pay(job), Bond(job), Until(job, look) } };
            var act = ActOf(job, number, look, out var guard);
            if (reasonIsSaid && act != null) act.Reason = null;
            look.Put(row, act);
            yield return row;
            foreach (var one in Guards(job, guard, look)) yield return one;
        }

        // ---- What a row says --------------------------------------------------------------------------------------------

        internal static TacSimKitCell Name(JsonNode job, string number, string facts) => new TacSimKitCell { Lead = TacSimJobWords.Kind(job), Words = $"· {TacSimJobWords.About(job)}{(number == null ? string.Empty : $" ({number})")}", Second = facts };

        private static string Facts(JsonNode job, TacSimJobsLook look)
        {
            string kind = job.Str("kind"), end = EndOf(job);
            // These two are about somebody who posted them, and has the name in the row already.
            bool isNamed = kind == "passage" || kind == "crew";
            return Joined(isNamed ? null : $"from {TacSimJobWords.Who(job, "poster") ?? Unknown}", Loads(job), TacSimJobWords.Lies(job), kind == "crew" && IsTrue(job, "is_negotiable") ? ToBeAgreed : null,
                end != null && look.PlanPorts.Contains(end) ? PlanPort : null, job["for_operation"].IsNumber ? ForIsidis : null);
        }

        /// <summary>`loads at Ceres Freeport, 3 t and 1.2 m³`, and null for what is no haul.</summary>
        internal static string Loads(JsonNode job) => job.Str("kind") != "haul" ? null
            : $"loads at {Plain(job["haul"]["from"], "port_name", Unknown)}, {Thousandths(job["haul"]["mass_kg"], "t", "mass")} and {Thousandths(job["haul"]["volume_l"], "m³", "volume")}";

        /// <summary>Tonnes of kilograms, and cubic meters of liters, to the last one.</summary>
        private static string Thousandths(JsonNode many, string unit, string what) => many.IsNumber ? $"{(many.AsLong() / 1000m).ToString("#,##0.###", CultureInfo.InvariantCulture)} {unit}" : $"an unknown {what}";

        /// <summary>The port where a job ends, by the word that a plan has for it, or null for one without.</summary>
        private static string EndOf(JsonNode job)
        {
            var about = job[job.Str("kind", string.Empty)];
            var to = job.Str("kind") == "escort" ? about["journey"]["to"] : about["to"];
            return IsText(to, "venue") ? to.Str("venue") : null;
        }

        private static TacSimKitCell Pay(JsonNode job)
        {
            if (!job["pay_minor"].IsNumber) return new TacSimKitCell { Words = Unknown, Ink = TacSimKitInk.Quiet };
            string pay = TacSimKitWords.Credits(job.Long("pay_minor"));
            // The player would pay this one, and every other one pays the player.
            if (job.Str("side") == "offered") return new TacSimKitCell { Words = $"asks {pay}", IsWhole = true, Second = TacSimJobWords.IsDayAnHour ? "you pay it, by the hour" : "you pay it, by the game day" };
            var rate = job.Str("kind") == "haul" ? job["haul"]["pay_per_tonne_minor"] : JsonNode.Null;
            return new TacSimKitCell { Words = pay, IsFigure = true, Second = rate.IsNumber ? $"{TacSimKitWords.Credits(rate.AsLong())} a tonne" : IsTrue(job, "is_negotiable") ? ToBeAgreed : null };
        }

        private static TacSimKitCell Bond(JsonNode job)
        {
            if (job["bond_minor"].IsNumber) return new TacSimKitCell { Words = TacSimKitWords.Credits(job.Long("bond_minor")), IsFigure = true };
            if (!IsNullField(job, "bond_minor")) return new TacSimKitCell { Words = Unknown, Ink = TacSimKitInk.Quiet };
            return job.Str("side") == "offered" ? null : new TacSimKitCell { Words = None, Ink = TacSimKitInk.Quiet };
        }

        private static TacSimKitCell Until(JsonNode job, TacSimJobsLook look)
        {
            var term = job["term"];
            TacSimKitCell Time(double icSecs, string then)
            {
                var (real, game) = TacSimJobWords.Term(icSecs);
                return real == null ? new TacSimKitCell { Words = $"{game} {then}" } : new TacSimKitCell { Words = real, IsFigure = true, Unit = then, UnitIsWords = true, Second = $"({game})" };
            }
            switch (term.Str("kind"))
            {
                case "from_acceptance" when term["term_ic_secs"].IsNumber: return Time(term.Long("term_ic_secs"), "after taking it");
                case "by" when TacSimJobWords.LeftOf(TacSimJobWords.SecsTo(term["deadline_ic"], look.Frame), look.Passed) is { } left: return left > 0.0 ? Time(left, "left") : new TacSimKitCell { Words = TacSimInHandRows.IsOver };
                case "on_performance": return new TacSimKitCell { Words = "paid on arrival" };
                case "daily": return null;
                default: return new TacSimKitCell { Words = Unknown, Ink = TacSimKitInk.Quiet };
            }
        }

        // ---- The act ----------------------------------------------------------------------------------------------------

        /// <summary>`job:haul:19:take`</summary>
        internal static string IdOf(JsonNode job, string does) => $"job:{TacSimJobWords.Key(job)}:{does}";

        /// <param name="guard">For an escort: the id of the ship or the rig that goes, or null while none is picked.</param>
        private static TacSimAct ActOf(JsonNode job, string number, TacSimJobsLook look, out string guard)
        {
            guard = null;
            // The word of the command. It goes out as it came.
            string word = IsText(job, "job") ? job.Str("job") : null;
            var gate = PortGateButton.From(job, CanTake);
            switch (job.Str("kind"))
            {
                case "haul": return Take(job, number, gate, string.Empty, word == null ? null : $"+haul/accept {word} go", IntoTheHold);
                case "survey": return Take(job, number, gate, string.Empty, word == null ? null : $"+survey/accept {word} go");
                case "retrieval": return Take(job, number, gate, string.Empty, word == null ? null : $"+salvage/accept {word} go");
                case "escort":
                    string with = string.Empty;
                    if (gate.Interactable) gate = WhoGoes(job, gate, look, ref guard, ref with);
                    return Take(job, number, gate, with, word == null ? null : $"+escort/accept {word} with={guard} go");
                case "passage":
                    var asks = TacSimAct.From("Ask for a fare", gate, word == null ? null : $"+passage/offer {word}");
                    (asks.Id, asks.GoesOnce) = (IdOf(job, "ask"), true);
                    return asks;
                case "crew":
                    string who = IsText(job["poster"], "name") ? job["poster"].Str("name") : null;
                    return who == null ? null : new TacSimAct { Id = IdOf(job, "write"), Label = $"Write to {who}", Local = () => look.Write(who) };
                default: return null;
            }
        }

        private static TacSimAct Take(JsonNode job, string number, PortGateButton gate, string with, string command, string after = null)
        {
            if (gate.Interactable && !TacSimJobWords.SaysItsTerms(job)) gate = gate.Off(NotAllTerms);
            bool hasBond = job["bond_minor"].IsNumber;
            string names = $"takes {TacSimJobWords.The(job)}{(number == null ? string.Empty : $" ({number})")}{with}{(job.Str("kind") == "survey" ? "," : string.Empty)} for {TacSimKitWords.Credits(job.Long("pay_minor"))}{(hasBond ? $", and leaves a bond of {TacSimKitWords.Credits(job.Long("bond_minor"))}" : string.Empty)}.";
            if (after != null) names += $" {after}";
            if (hasBond) names += $" {OnTheBond}";
            var act = TacSimAct.From("Take", gate, command, names);
            act.Id = IdOf(job, "take");
            return act;
        }

        // ---- Who goes with an escort ------------------------------------------------------------------------------------

        private static List<JsonNode> GuardsOf(JsonNode job) => job["escort"]["with"].AsArray();

        /// <summary>The one that the player picked, as long as it can go. Without a pick the only one that can, and never one of several.</summary>
        private static PortGateButton WhoGoes(JsonNode job, PortGateButton gate, TacSimJobsLook look, ref string guard, ref string with)
        {
            var all = GuardsOf(job);
            if (all == null) return gate.Off(UnknownGuards);
            var can = all.FindAll(one => IsTrue(one, CanTake) && IsText(one, "hull_id"));
            if (can.Count == 0) return gate.Off(NoGuard);
            string picked = look.GuardOf(TacSimJobWords.Key(job));
            var goes = can.Find(one => one.Str("hull_id") == picked) ?? (can.Count == 1 ? can[0] : null);
            if (goes == null) return gate.Off(PickGuard);
            guard = goes.Str("hull_id");
            with = $" with {NameOf(goes, all)}";
            return gate;
        }

        private static string NameOf(JsonNode guard, List<JsonNode> all)
        {
            string number = TacSimJobWords.Number(all, guard, one => one.Str("hull_name"), "hull_id");
            return $"the {Plain(guard, "hull_name", "ship or rig without a name")}{(number == null ? string.Empty : $" ({number})")}";
        }

        private static IEnumerable<TacSimKitTableRow> Guards(JsonNode job, string goes, TacSimJobsLook look)
        {
            var all = job.Str("kind") == "escort" ? GuardsOf(job) : null;
            if (all == null) yield break;
            string key = TacSimJobWords.Key(job), said = SharedReason(job);
            foreach (var guard in all)
            {
                var gate = PortGateButton.From(guard, CanTake);
                string id = IsText(guard, "hull_id") ? guard.Str("hull_id") : null;
                bool can = gate.Interactable && id != null;
                // When none can go the button has the reason of one of them.
                if (!can && said != null && gate.Reason == said) continue;
                yield return new TacSimKitTableRow
                {
                    Key = $"job:{key}:with:{id}", Set = 1, Radio = can ? id == goes : (bool?)null, Open = can && id != goes ? () => look.PickGuard(key, id) : (Action)null,
                    Cells = new[] { null, new TacSimKitCell { Words = $"with {NameOf(guard, all)}", IsWhole = true, Ink = can ? TacSimKitInk.Plain : TacSimKitInk.Second }, can ? null : new TacSimKitCell { Words = gate.Reason ?? PortGateButton.NotSaid, Ink = TacSimKitInk.Quiet, Span = 2 } },
                };
            }
        }
    }
}
