using System;
using System.Collections.Generic;
using System.Linq;

namespace TacSim.UI
{
    /// <summary>
    /// The acts of the filed plan and of its orders, and those of the orders under "To file". Each has its command byte for byte, and what its second
    /// press does. They are worked out anew at each draw.
    /// </summary>
    internal static class TacSimPlanActs
    {
        internal const string PauseId = "plan:pause", ResumeId = "plan:resume", ClearId = "plan:clear", FillsId = "plan:fills", BackId = "plan:back", AddId = "plan:add";
        private const string RunsAgain = "The plan runs again.";

        /// <summary>The reason that takes every act of the plan away, such as that the ship is out of reach. The foot says it once. Null when none does.</summary>
        internal static string ReachOf(TacSimSailingPlan plan) => plan.WhyNotFiled(0);

        /// <summary>Pause or Resume, and Clear. None without a plan.</summary>
        internal static List<TacSimAct> OfPlan(TacSimSailingPlan plan) => plan.Acts.ConvertAll(act =>
        {
            var it = Of(act, plan);
            switch (act.Label)
            {
                case "Pause": (it.Id, it.GoesOnce) = (PauseId, true); break;
                case "Resume": (it.Id, it.Names) = (ResumeId, "sets the sailing plan going again, and a departure on it leaves by itself"); break;
                default: (it.Id, it.Label, it.Kind) = (ClearId, "Clear the plan", TacSimKitKind.Destructive); break;
            }
            return it;
        });

        private static TacSimAct Of(TacSimAct act, TacSimSailingPlan plan)
        {
            var it = act.Copy();
            // One that goes at once ends the wait of another: the plan is another one then.
            it.After = TacSimSecondPress.DropWaiting;
            if (it.Reason == ReachOf(plan)) it.Reason = null;
            return it;
        }

        /// <summary>Up, Down, Skip and Strike of a filed order. An arrow that leads nowhere is off, and needs no reason.</summary>
        internal static TacSimAct[] OfFiled(TacSimSailingPlan plan, int at)
        {
            var step = plan.Steps[at];
            string key = KeyOf(plan, at);
            // The plan waits for the player at this order, and goes on when it is no longer the first.
            bool holds = plan.State == "held" && step.IsHeld;
            return step.Acts.Select(act =>
            {
                var it = Of(act, plan);
                switch (act.Label)
                {
                    case "Up":
                    case "Down":
                        bool up = act.Label == "Up";
                        (it.Id, it.Shape, it.GoesOnce) = (up ? $"{key}:up" : $"{key}:down", up ? TacSimPanelShape.ChevronUp : TacSimPanelShape.ChevronDown, true);
                        // The first and the second change places: the held one is the first.
                        var first = up && at == 1 ? step : !up && at == 0 && plan.Steps.Count > 1 ? plan.Steps[1] : null;
                        if (first == null || plan.State != "held" || !plan.Steps[0].IsHeld) break;
                        bool departs = first.What.Str("kind") == "depart";
                        it.Names = $"puts \"{first.Summary}\" first, and the plan runs again{(departs ? ": the ship leaves when it is due" : string.Empty)}";
                        break;
                    case "Skip":
                        (it.Id, it.Names) = ($"{key}:skip", $"passes over the step for good, and the one after it runs{(holds ? $". {RunsAgain}" : string.Empty)}");
                        break;
                    default:
                        (it.Id, it.Kind) = ($"{key}:strike", TacSimKitKind.Destructive);
                        if (holds) it.Names = $"{it.Names}. {RunsAgain}";
                        break;
                }
                return it;
            }).ToArray();
        }

        /// <summary>The number of a filed order, which never changes, or its place while the server gives none.</summary>
        internal static string KeyOf(TacSimSailingPlan plan, int at) => plan.Steps[at].Id?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? $"step{at}";

        internal static string KeyOfNew(int at) => $"new{at}";

        /// <summary>Up, Down and Remove of an order under "To file". They send nothing, and a new order never goes over a filed one.</summary>
        /// <param name="moved">Other rows lie under the mouse after this press.</param>
        internal static TacSimAct[] OfNew(TacSimPlanDraft draft, int at, Action moved)
        {
            bool isOut = draft.State == TacSimPlanDraft.Stage.Filing;
            TacSimAct Act(string word, string label, bool isOn, Action does, TacSimPanelShape? shape = null) => new TacSimAct
            {
                Id = $"{KeyOfNew(at)}:{word}", Label = label, Shape = shape,
                Local = isOut || !isOn ? (Action)null : () =>
                {
                    does();
                    moved?.Invoke();
                },
            };
            return new[]
            {
                Act("up", "Up", at > 0, () => draft.Move(at, -1), TacSimPanelShape.ChevronUp), Act("down", "Down", at < draft.Orders.Count - 1, () => draft.Move(at, 1), TacSimPanelShape.ChevronDown),
                Act("remove", "Remove", true, () => draft.Remove(at)),
            };
        }

        /// <summary>`Fuel and provisions for the departure`: puts what the first departure lacks in front of it.</summary>
        internal static TacSimAct Fills(TacSimHudController hud, Action moved)
        {
            const string Label = "Fuel and provisions for the departure";
            var draft = hud.PlanDraft;
            var ahead = hud.PlanAhead;
            TacSimAct Off(string why)
            {
                var off = TacSimAct.Off(Label, why);
                off.Id = FillsId;
                return off;
            }
            if (!draft.HasDeparture) return Off("Add a departure first.");
            if (!(ahead.Fills is { } fills)) return Off("Each departure has them.");
            if (ahead.PortAt(fills.At) is { } port && World.TacSimReference.IsSite(port)) return Off("A pad has no market.");
            string why = hud.WhyNotAdd(fills.Lacks.Count);
            if (why != null) return Off(why == hud.ShipStop ? null : why);
            return new TacSimAct
            {
                Id = FillsId, Label = Label,
                Local = () =>
                {
                    // Worked out once more: the plan can have been read since.
                    if (!(hud.PlanAhead.Fills is { } now)) return;
                    draft.Insert(now.At, now.Lacks.Select(good => TacSimDraftOrder.Of($"+ship/order buy {good} fill")).ToList());
                    moved?.Invoke();
                },
            };
        }

        /// <summary>`Load for the way back`: opens the list of what gains on it. Null when nothing does, or nobody can say.</summary>
        internal static TacSimAct WayBack(TacSimHudController hud, IReadOnlyList<TacSimWayBackRow> rows, Action opens)
        {
            if (rows == null || rows.Count == 0) return null;
            string stop = hud.ShipStop ?? (hud.Trade != null && hud.Trade.HasPassage ? "Under way" : null);
            string why = stop == null ? hud.WhyNotAdd(rows.Max(row => row.Orders.Count)) : null;
            return new TacSimAct { Id = BackId, Label = stop ?? "Load for the way back", Reason = why, Local = stop == null && why == null ? opens : null };
        }
    }
}
