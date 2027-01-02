using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using static TacSim.UI.TacSimMoneyRows;
using static TacSim.UI.TacSimTreasury;

namespace TacSim.UI
{
    /// <summary>
    /// The jobs that the player posted or took (board 11-2), from `work` of `port.jobs`. The server sends them by kind, so they are put into an order here: by the time
    /// left, the soonest first. What the server says of a job stands whole.
    /// </summary>
    internal static class TacSimInHandRows
    {
        internal const string IsOver = "Its time is over.", None = "You have no job under way.";
        private const string Unknown = TacSimFeedWords.Unknown, Poster = "poster", Taker = "taker", Open = "open";
        /// <summary>Stages in which nothing is left to do in time: the work is done, or it has ended. The server settles the rest.</summary>
        private static readonly string[] Settled = { "delivered", "kept", "failed", "returning", "logged", "canceled", "ended" };

        internal static readonly IReadOnlyList<TacSimKitColumn> Columns = new[] { new TacSimKitColumn { Head = "Job, by time left", Grows = true, Least = 220f }, new TacSimKitColumn { Head = "State", Least = 200f }, new TacSimKitColumn { Head = "Time left", Least = 196f }, new TacSimKitColumn() };

        /// <summary>Nobody has taken it yet, and its time is the end of that wait.</summary>
        private static bool IsPosted(JsonNode job) => IsNullField(job, Taker);

        /// <summary>The end of a time that means something to the player, or null for none. A retrieval that nobody took can still be taken after its time, so then it has none (<see cref="TimeOf"/>).</summary>
        internal static JsonNode DeadlineOf(JsonNode job) => Array.IndexOf(Settled, job.Str("stage")) >= 0 ? JsonNode.Null : job["deadline_ic"];

        /// <summary>How long is left, in seconds of the game: not over 0 when it is over. Null for a job without a time.</summary>
        private static double? TimeOf(JsonNode job, TacSimJobsLook look)
        {
            var left = TacSimJobWords.LeftOf(TacSimJobWords.SecsTo(DeadlineOf(job), look.Frame), look.Passed);
            return left <= 0.0 && job.Str("kind") == "retrieval" && job.Str("stage") == Open ? null : left;
        }

        /// <summary>Over first, then the soonest, and what has no time last. The same time goes by name.</summary>
        internal static List<JsonNode> Sorted(IEnumerable<JsonNode> jobs, TacSimJobsLook look) => jobs.OrderBy(job => TimeOf(job, look) ?? double.MaxValue).ThenBy(TacSimJobWords.Kind, StringComparer.OrdinalIgnoreCase)
            .ThenBy(TacSimJobWords.About, StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>Whether a time of them runs.</summary>
        internal static bool Counts(IEnumerable<JsonNode> jobs, TacSimJobsLook look) => jobs.Any(job => TimeOf(job, look) > 0.0);

        internal static List<TacSimKitTableRow> Of(IReadOnlyList<JsonNode> jobs, TacSimJobsLook look) => Sorted(jobs, look).ConvertAll(job =>
        {
            var time = TimeOf(job, look);
            var row = new TacSimKitTableRow { Key = $"job:{TacSimJobWords.Key(job)}", Part = PartOf(job, time), Cells = new[] { TacSimJobRows.Name(job, TacSimJobWords.Number(jobs, job), Facts(job)), State(job, time), TimeLeft(job, time, look) } };
            look.Put(row, Deliver(job), End(job, TacSimJobWords.Number(jobs, job)));
            return row;
        });

        // ---- What a row says --------------------------------------------------------------------------------------------

        /// <summary>Whether the player has this part in it. While nobody has said, the flag of an act alone decides.</summary>
        private static bool Plays(JsonNode job, string role) => job["roles"].AsArray()?.Exists(one => one.AsString() == role) ?? true;

        private static string Facts(JsonNode job)
        {
            string pay = job["pay_minor"].IsNumber ? TacSimKitWords.Credits(job.Long("pay_minor")) : Unknown, kind = job.Str("kind"), taker = TacSimJobWords.Who(job, Taker);
            string poster = TacSimJobWords.Who(job, Poster) ?? Unknown, bond = job["bond_minor"].IsNumber ? TacSimKitWords.Credits(job.Long("bond_minor")) : IsNullField(job, "bond_minor") ? null : Unknown;
            bool isMine = job["roles"].AsArray() != null && Plays(job, Poster);
            // Whose money the fee is the server does not say: a member can post for an organization, and is named alone.
            string first = isMine ? $"posted by {poster}" : $"from {poster}", fee = isMine ? $"the fee of {pay} is held" : $"pays {pay}";
            return Joined(first, fee, bond == null ? null : $"{(taker == TacSimJobWords.You ? "your bond" : "a bond of")} {bond}", taker == null || taker == TacSimJobWords.You && !isMine ? null : $"taken by {taker}",
                kind == "haul" && job.Str("stage") != "aboard" && Array.IndexOf(Settled, job.Str("stage")) < 0 ? TacSimJobRows.Loads(job) : null, TacSimJobWords.Lies(job),
                kind == "survey" && ShowsPockets(job) ? Plain(job, "stage_text", Unknown) : null);
        }

        /// <summary>A survey that goes on shows how far it is, and the words of its state stand behind the other facts.</summary>
        private static bool ShowsPockets(JsonNode job) => Array.IndexOf(Settled, job.Str("stage")) < 0;

        private static object PartOf(JsonNode job, double? time)
        {
            if (time <= 0.0) return new TacSimJobStateOf("over", TacSimKitTone.Bad);
            if (IsPosted(job)) return new TacSimJobStateOf("posted", TacSimKitTone.Open);
            return job.Str("kind") == "survey" && ShowsPockets(job) ? Pockets(job["survey"]) : (object)null;
        }

        private static TacSimJobStateOf Pockets(JsonNode survey) => new TacSimJobStateOf(NumberOf(survey, "pockets_done"), NumberOf(survey, "pocket_count"));
        private static long? NumberOf(JsonNode row, string key) => row[key].IsNumber ? row.Long(key) : (long?)null;

        private static TacSimKitCell State(JsonNode job, double? time)
        {
            string says = Plain(job, "stage_text", Unknown), pockets = job.Str("kind") == "survey" ? Pockets(job["survey"]).Says : null;
            if (time <= 0.0) return new TacSimKitCell { Words = IsOver, Second = pockets ?? says };
            return pockets != null && ShowsPockets(job) && !IsPosted(job) ? null : new TacSimKitCell { Words = says, Second = pockets };
        }

        private static TacSimKitCell TimeLeft(JsonNode job, double? time, TacSimJobsLook look)
        {
            var deadline = DeadlineOf(job);
            // The server says that it has none, or it is over.
            if (time <= 0.0 || deadline.IsNull && (job.ContainsKey("deadline_ic") || Array.IndexOf(Settled, job.Str("stage")) >= 0)) return null;
            if (time == null) return deadline.IsNumber && TacSimJobWords.SecsTo(deadline, look.Frame) != null ? null : new TacSimKitCell { Words = Unknown, Ink = TacSimKitInk.Quiet };
            var (real, game) = TacSimJobWords.Term(time.Value);
            string until = TacSimJobWords.Until(TacSimJobWords.SecsTo(deadline, look.Frame), look.Frame, look.Passed);
            // Where it wraps, the hour of UTC stays with its name.
            if (until != null) until = (IsPosted(job) ? "waits " : string.Empty) + until.Replace(" UTC", "\u00a0UTC");
            return real == null ? new TacSimKitCell { Words = game } : new TacSimKitCell { Words = real, IsFigure = true, Unit = $"({game})", UnitIsWords = true, Second = until };
        }

        // ---- The acts ---------------------------------------------------------------------------------------------------

        /// <summary>Handing the goods over is for the pilot alone. Whoever posted the haul has no such act.</summary>
        private static TacSimAct Deliver(JsonNode job)
        {
            if (job.Str("kind") != "haul" || !Plays(job, Taker)) return null;
            var act = TacSimAct.From("Deliver", PortGateButton.From(job, "can_deliver"), WordOf(job) is { } word ? $"+haul/deliver {word} go" : null);
            (act.Id, act.GoesOnce) = (TacSimJobRows.IdOf(job, "deliver"), true);
            return act.Offered ? act : null;
        }

        /// <summary>A haul and an escort are withdrawn by whoever posted them, and a survey is given up by its pilot. For a retrieval there is no command.</summary>
        private static TacSimAct End(JsonNode job, string number)
        {
            string kind = job.Str("kind"), word = WordOf(job), what = $"{TacSimJobWords.The(job)}{(number == null ? string.Empty : $" ({number})")}";
            var gate = PortGateButton.From(job, "can_withdraw");
            bool isSurvey = kind == "survey";
            if (!gate.Offered || !isSurvey && ((kind != "haul" && kind != "escort") || !Plays(job, Poster))) return null;
            string names = isSurvey ? $"gives up {what}. Its pay goes back to {Plain(job["poster"], "name", "whoever posted it")}."
                : $"withdraws {what}. The fee {(job["pay_minor"].IsNumber ? $"of {TacSimKitWords.Credits(job.Long("pay_minor"))} " : string.Empty)}goes back to the account that it came from.";
            return Red(TacSimAct.From(isSurvey ? "Give up" : "Withdraw", gate, word == null ? null : isSurvey ? $"+survey/cancel {word} go" : $"+{kind}/withdraw {word} go", names), TacSimJobRows.IdOf(job, "withdraw"));
        }

        private static string WordOf(JsonNode job) => IsText(job, "job") ? job.Str("job") : null;
    }
}
