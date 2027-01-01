using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>
    /// The rows of the page with the plan, in one list: the filed orders, the head "To file" with the new ones behind them, and the passages of the
    /// player's other ships. They are made anew at each draw.
    /// </summary>
    internal sealed class TacSimPlanRows
    {
        internal const string ToFile = "group:new", OtherShips = "group:ships", Rule = "rule";
        internal const string NewRule = "New orders go behind the filed ones, all or none. A plan runs from its first order as soon as it is filed. Orders before the next departure run at this port, those after it at the next one. A ship leaves by itself only with its captain aboard, awake or not.";
        internal const string NoneYet = "Orders that you add stand here until you file them.";
        /// <summary>The widest pill of a filed order (`at the counter`), and of a new one (`not checked`), in the real letters.</summary>
        private const float FiledPill = 112f, NewPill = 93f, Number = 37f, Near = 5f;
        /// <summary>The room for a limit of five figures behind `not under`.</summary>
        internal const float LimitWidth = 126f;
        private const int WithLimit = 2;

        /// <summary>The columns of the filed orders, and those of the new ones without and with a limit. All have the same number and the same acts at their right end.</summary>
        internal static TacSimKitColumn[] Columns => Of(FiledPill);
        internal static IReadOnlyList<TacSimKitColumn>[] MoreColumns => new IReadOnlyList<TacSimKitColumn>[] { Of(NewPill), Of(NewPill) };

        private static TacSimKitColumn[] Of(float pill) => new[]
        {
            new TacSimKitColumn { Least = Number, IsRight = true, Air = Near }, new TacSimKitColumn { Grows = true, Air = Near }, new TacSimKitColumn { Least = pill + 2f * Near, Air = Near }, new TacSimKitColumn { Air = Near },
        };

        private readonly TacSimHudController _hud;
        private readonly Func<TacSimDeparting, TacSimPassage> _passageOf;
        private readonly Action _moved, _opensWayBack;

        /// <param name="passageOf">The passage of a departure for the load now, or null.</param>
        /// <param name="moved">Rows are others after this press.</param>
        internal TacSimPlanRows(TacSimHudController hud, Func<TacSimDeparting, TacSimPassage> passageOf, Action moved, Action opensWayBack) => (_hud, _passageOf, _moved, _opensWayBack) = (hud, passageOf, moved, opensWayBack);

        /// <summary>All of them, for a section that was read, and without one the new orders alone.</summary>
        internal List<TacSimKitTableRow> All(IReadOnlyList<TacSimWayBackRow> wayBack)
        {
            var (plan, draft) = (_hud.SailingPlan, _hud.PlanDraft);
            var rows = new List<TacSimKitTableRow>();
            for (int i = 0; i < plan.Steps.Count; i++) rows.Add(Filed(plan, i));
            bool any = draft.IsOpen;
            // Where nothing can be filed now there is nothing to begin with either. Orders that stand there already stay.
            if (any || plan.WhyNotFiled(0) == null)
            {
                rows.Add(new TacSimKitTableRow
                {
                    Key = ToFile, Group = "To file", Aside = !any ? null : draft.Orders.Count == 1 ? "1 order" : $"{draft.Orders.Count} orders",
                    Acts = new[] { TacSimPlanActs.Fills(_hud, _moved), TacSimPlanActs.WayBack(_hud, wayBack, _opensWayBack) }.Where(act => act != null).ToArray(),
                });
                rows.Add(new TacSimKitTableRow { Key = Rule, Says = any ? NewRule : NoneYet });
                var ahead = _hud.PlanAhead;
                long now = TacSimOwnTime.Now;
                for (int i = 0; i < draft.Orders.Count; i++) rows.Add(New(draft, ahead, i, now));
            }
            rows.AddRange(Ships(_hud.HullsView, Time.unscaledTime));
            return rows;
        }

        // ---- The filed orders ---------------------------------------------------------------------------------------

        private static TacSimKitTableRow Order(string key, string number, string says, string where, string forecast, (string, TacSimKitTone)? pill, TacSimAct[] acts) => new TacSimKitTableRow
        {
            Key = key, FromTop = true, LineFrom = 1, Acts = acts,
            Cells = new[]
            {
                string.IsNullOrEmpty(number) ? null : new TacSimKitCell { Words = number, IsFigure = true, Ink = TacSimKitInk.Quiet },
                new TacSimKitCell { Words = says, IsStrong = true, Second = where, Third = string.IsNullOrEmpty(forecast) ? null : forecast },
                pill == null ? null : new TacSimKitCell { Tag = pill },
            },
        };

        private static TacSimKitTableRow Filed(TacSimSailingPlan plan, int at)
        {
            var step = plan.Steps[at];
            var tone = step.IsHeld ? TacSimKitTone.Bad : step.IsAtCounter || step.State == "next" ? TacSimKitTone.Live : TacSimKitTone.Plain;
            return Order($"order{TacSimPlanActs.KeyOf(plan, at)}", step.Id?.ToString(), step.Summary, $"{step.Where} · {step.Waits}", step.Forecast, step.State.Length == 0 ? ((string, TacSimKitTone)?)null : (step.State, tone), TacSimPlanActs.OfFiled(plan, at));
        }

        // ---- To file ------------------------------------------------------------------------------------------------

        /// <summary>Under a new order, `at Ceres Freeport · waits for the order before`.</summary>
        internal static string WhereAndWhen(TacSimPlanAhead ahead, int at) => $"{(ahead.PortNameAt(at) is { } port ? $"at {port}" : "at a port that nobody can name yet")} · {ahead.WaitsWords(at)}";

        private TacSimKitTableRow New(TacSimPlanDraft draft, TacSimPlanAhead ahead, int at, long now)
        {
            var order = draft.Orders[at];
            var told = draft.Answer != null && at < draft.Answer.Parts.Count ? draft.Answer.Parts[at] : null;
            bool isChecked = draft.State == TacSimPlanDraft.Stage.Checked || draft.State == TacSimPlanDraft.Stage.Filing;
            bool isRefused = told?.IsRefused == true;
            // A refused order has no sentence of the server, so that of the client stays.
            // A set that is refused as a whole was not looked at order by order.
            bool isLookedAt = isChecked && (draft.Answer?.Good == true || draft.Answer?.Parts.Exists(part => part.IsRefused) == true);
            string says = isChecked && told?.Summary.Length > 0 ? told.Summary : TacSimOrderWords.SentenceOf(order, _hud.Trade, now);
            var pill = draft.HasBadLimit ? ((string, TacSimKitTone)?)null
                : !isLookedAt || told == null ? ("not checked", TacSimKitTone.Open) : isRefused ? ("refused", TacSimKitTone.Bad) : ("checked", TacSimKitTone.Good);
            string key = TacSimPlanActs.KeyOfNew(at);
            var row = Order(key, ahead.NumberOf(at)?.ToString(), says, WhereAndWhen(ahead, at), told?.Forecast, pill, TacSimPlanActs.OfNew(draft, at, _moved));
            row.IsNew = true;
            row.Set = 1;
            if (order.LimitWord.Length > 0)
            {
                row.Set = WithLimit;
                row.Part = new TacSimKitFieldWords { Id = key, Before = order.LimitWord == "max" ? "not over" : "not under", Unit = "cr", Words = order.Limit, IsWrong = !TacSimDraftOrder.IsGoodLimit(order.Limit) };
            }
            string not = draft.WhyNot(at);
            if (not != null || isRefused) (row.Under, row.IsRefused) = (not ?? told.Refused, true);
            else if (ahead.IsNextDeparture(at))
            {
                var figure = TacSimPlanFigures.Departure(_passageOf(order.Voyage(now)), _hud.Trade.RigWarning(order.To));
                (row.Under, row.IsRefused) = (figure.Words, figure.IsWrong);
            }
            return row;
        }

        // ---- The other ships ----------------------------------------------------------------------------------------

        /// <summary>The ships of the player that are on a passage or stopped on one. The one that they command is not here: its flight is on the page Departure.</summary>
        internal static List<TacSimKitTableRow> Ships(PortSectionView view, float unscaledNow)
        {
            var rows = new List<TacSimKitTableRow>();
            if (view.State != PortSectionState.Data) return rows;
            double passed = TacSimTravelFeeds.SecondsSince(view.Frame, unscaledNow);
            foreach (var hull in TacSimBayDesk.ListOf(view.Data) ?? new List<JsonNode>())
            {
                if (hull.Bool("is_commanded")) continue;
                var on = TacSimPassageNow.Of(hull, view.Frame, passed);
                if (!on.IsStopped && on.Legs.Count == 0) continue;
                var row = Order($"ship{on.HullId}", null, on.HullName, string.Join("\n", on.Legs.Select((_, leg) => $"{on.LegName(leg)}: {on.LegSays(leg)}")), null,
                    on.IsStopped ? ("stopped", TacSimKitTone.Bad) : ("under way", TacSimKitTone.Live), Array.Empty<TacSimAct>());
                if (on.IsStopped) (row.Under, row.IsRefused) = (string.Join("\n", on.StoppedWords), true);
                rows.Add(row);
            }
            if (rows.Count > 0) rows.Insert(0, new TacSimKitTableRow { Key = OtherShips, Group = "Your other ships" });
            return rows;
        }
    }
}
