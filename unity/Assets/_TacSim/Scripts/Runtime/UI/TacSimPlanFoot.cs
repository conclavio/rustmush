using System.Collections.Generic;
using System.Linq;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>
    /// What stands under the list of orders: how the new ones stand, and Check, File and Drop. It is worked out anew at each draw and holds nothing.
    /// Plain text.
    /// </summary>
    internal sealed class TacSimPlanFoot
    {
        internal const string CheckId = "plan:check", FileId = "plan:file", DropId = "plan:drop";
        private const string NothingFiled = "Nothing is filed yet.", AfterResume = "these orders run only after you press Resume.";

        /// <summary>That the orders are filed, or nothing.</summary>
        internal string Verdict = string.Empty;
        internal readonly List<(string Words, TacSimKitLine.Tone Tone)> Lines = new List<(string, TacSimKitLine.Tone)>();
        /// <summary>Null without new orders.</summary>
        internal TacSimAct Check, File, Drop;
        /// <summary>How many more orders fit, or nothing while nobody can say.</summary>
        internal string Room = string.Empty;

        /// <param name="moved">The rows of the list are others after this press.</param>
        internal static TacSimPlanFoot Of(TacSimPlanDraft draft, TacSimSailingPlan plan, TacSimPlanAhead ahead, System.Action moved = null)
        {
            var foot = new TacSimPlanFoot { Room = ahead.Free is int free && !plan.IsUnread ? $"The sailing plan has room for {free} more." : string.Empty };
            if (draft.State == TacSimPlanDraft.Stage.Filed)
            {
                foot.Verdict = FiledWords(draft.Answer);
                return foot;
            }
            if (!draft.IsOpen)
            {
                // Why the plan cannot be changed now, once, for the acts of all its rows. What is in the title stands there already.
                string reach = plan.WhyNotFiled(0);
                if (reach != null && reach != plan.Title && !plan.IsNotReadYet) foot.Say(reach, TacSimKitLine.Tone.Reason);
                return foot;
            }
            foot.SayHowItStands(draft, plan, ahead);
            bool checks = draft.State == TacSimPlanDraft.Stage.Checking, files = draft.State == TacSimPlanDraft.Stage.Filing;
            int count = draft.Orders.Count;
            foot.Check = Local(CheckId, "Check", draft.CanCheck, draft.Check);
            (foot.Check.IsOut, foot.Check.OutWords) = (checks, "Check");
            foot.File = Local(FileId, count == 1 ? "File 1 order" : $"File all {count}", draft.CanFile, draft.File);
            foot.File.IsOut = files;
            foot.Drop = Local(DropId, "Drop", !files, () =>
            {
                draft.Close();
                moved?.Invoke();
            });
            return foot;
        }

        /// <summary>One without a reason of its own: the sentence over the buttons has it.</summary>
        private static TacSimAct Local(string id, string label, bool isOn, System.Action does) => new TacSimAct { Id = id, Label = label, Local = isOn ? does : null };

        private void Say(string words, TacSimKitLine.Tone tone)
        {
            if (!string.IsNullOrEmpty(words)) Lines.Add((words, tone));
        }

        private void SayHowItStands(TacSimPlanDraft draft, TacSimSailingPlan plan, TacSimPlanAhead ahead)
        {
            const TacSimKitLine.Tone Gray = TacSimKitLine.Tone.Reason, Red = TacSimKitLine.Tone.Refused;
            string stops = draft.Stops;
            switch (draft.State)
            {
                case TacSimPlanDraft.Stage.Checking:
                case TacSimPlanDraft.Stage.Filing:
                    Say(draft.Words, Gray);
                    return;
                case TacSimPlanDraft.Stage.NoAnswer:
                    Say(draft.Words, Red);
                    break;
                case TacSimPlanDraft.Stage.Checked:
                    if (draft.MayBeLost) Say(TacSimPlanDraft.MayBeFiled, Red);
                    if (draft.Answer == null) break;
                    if (!draft.Answer.Good) Say(draft.Answer.Summary, Red);
                    else if (stops == null) Say(Summary(draft, plan), TacSimKitLine.Tone.Deed);
                    break;
                default:
                    // What is wrong with one order stands under its row.
                    if (stops == null) Say(draft.IsOutdated ? TacSimPlanDraft.HasChanged : draft.MayBeLost ? draft.Words : NothingFiled, draft.MayBeLost && !draft.IsOutdated ? Red : Gray);
                    break;
            }
            // Only for want of room the player has something to take back. Everything else is told and passes.
            bool isRoom = plan.WhyNotFiled(0) == null && stops == plan.WhyNotFiled(draft.Orders.Count);
            Say(stops, isRoom ? Red : Gray);
        }

        // ---- A good check -------------------------------------------------------------------------------------------

        /// <summary>What the orders can cost, and then the one thing that decides when they run.</summary>
        private static string Summary(TacSimPlanDraft draft, TacSimSailingPlan plan)
        {
            string says = TacSimTripActs.Joined(draft.Answer.Spend, WhenTheyRun(draft, plan), draft.Answer.ForecastsInSecs.HasValue ? "The forecasts come again in a moment." : null);
            return says.Length > 0 ? says : "The game takes these orders as they are.";
        }

        /// <summary>The same for new orders behind a stop that is under "To file" as well.</summary>
        internal const string AfterAStop = "The plan pauses at the stop, and what follows it runs only after you press Resume.";

        /// <summary>That the filed plan goes no further without the player, so that new orders behind it wait for a press on Resume. Null when it goes on by itself.</summary>
        internal static string WaitsForResume(TacSimSailingPlan plan)
        {
            string Order(int? id) => id.HasValue ? $"Order {id}" : "An order before these";
            if (plan.StopStep is { } stop) return $"{Order(stop.Id)} is a stop. The plan pauses there, and {AfterResume}";
            if (plan.State == "held") return $"{Order(plan.Hold?.StepId)} is held, and {AfterResume}";
            return plan.State == "paused" ? $"The plan is paused, and {AfterResume}" : null;
        }

        private static string WhenTheyRun(TacSimPlanDraft draft, TacSimSailingPlan plan)
        {
            if (WaitsForResume(plan) is { } waits) return waits;
            int departs = draft.Orders.FindIndex(order => order.Kind == "depart"), stops = draft.Orders.FindIndex(order => order.Kind == "stop");
            if (stops >= 0 && stops < draft.Orders.Count - 1 && (departs < 0 || stops < departs)) return AfterAStop;
            if (departs < 0) return null;
            string port = TacSimTradeAndShipState.ResolveCanonicalVenuePortId(draft.Orders[departs].To);
            string name = draft.Answer.Leaves?.Name is { Length: > 0 } told ? told : TacSimReference.HasPort(port) ? TacSimReference.PortName(port) : null;
            return $"The ship leaves{(name == null ? string.Empty : $" for {name}")} by itself when it is due, also while you are logged off.";
        }

        // ---- Filed --------------------------------------------------------------------------------------------------

        /// <summary>`Filed: orders 3 to 5 are on the plan.`, by the numbers that the server gave them.</summary>
        private static string FiledWords(TacSimPlanAnswer answer)
        {
            var ids = answer?.Ids ?? new List<int>();
            if (ids.Count == 0) return "Filed on the sailing plan.";
            if (ids.Count == 1) return $"Filed: order {ids[0]} is on the plan.";
            bool isRow = ids.Count > 2 && ids.Select((id, at) => id - at).Distinct().Count() == 1;
            string which = isRow ? $"{ids[0]} to {ids[ids.Count - 1]}" : $"{string.Join(", ", ids.Take(ids.Count - 1))} and {ids[ids.Count - 1]}";
            return $"Filed: orders {which} are on the plan.";
        }
    }
}
