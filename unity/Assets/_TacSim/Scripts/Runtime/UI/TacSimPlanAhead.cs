using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using Ref = TacSim.World.TacSimReference;

namespace TacSim.UI
{
    /// <summary>
    /// The filed plan and the new orders under "To file" together: what comes after both. Every window that adds orders asks it for room and for the
    /// port where they would run. A new order goes behind all of them, so the filed plan alone would give a wrong answer.
    /// </summary>
    internal sealed class TacSimPlanAhead
    {
        internal const string StillOut = "The orders before these are still on their way.";

        private readonly TacSimSailingPlan _plan;
        private readonly TacSimTradeAndShipState _trade;
        private readonly TacSimPlanDraft _draft;
        private static readonly List<TacSimDraftOrder> None = new List<TacSimDraftOrder>();

        /// <param name="draft">Null without one.</param>
        /// <param name="trade">Null while nobody knows the ship.</param>
        internal TacSimPlanAhead(TacSimSailingPlan plan, TacSimPlanDraft draft = null, TacSimTradeAndShipState trade = null) => (_plan, _draft, _trade) = (plan, draft, trade);

        internal static TacSimPlanAhead Of(TacSimHudController hud) => new TacSimPlanAhead(hud.SailingPlan, hud.PlanDraft, hud.Trade);

        private List<TacSimDraftOrder> New => _draft?.Orders ?? None;
        private static bool Departs(TacSimSailingStep step) => step.What.Str("kind") == "depart";
        private bool IsUnderWay => _trade != null && _trade.HasPassage;
        /// <summary>It lies at no berth, or is cleared to leave it. Where the player stands says nothing of the ship then.</summary>
        private bool IsAtSea => _trade != null && (_trade.HasPassage || !_trade.AtBerth);

        // ---- Room ---------------------------------------------------------------------------------------------------

        /// <summary>Why so many more orders cannot be added now, or null when they can.</summary>
        internal string WhyNot(int count) => _draft != null && _draft.IsOut ? StillOut : _plan.WhyNotFiled(count, New.Count);

        /// <summary>How many more fit behind the new ones, or null while nobody can say.</summary>
        internal int? Free => _plan.Free.HasValue ? System.Math.Max(0, _plan.Free.Value - New.Count) : (int?)null;

        // ---- Where --------------------------------------------------------------------------------------------------

        /// <summary>The port where the ship lies, or the one that the flight that goes on ends at. Null when nobody can say.</summary>
        private string Starts
        {
            get
            {
                if (_trade == null) return null;
                string port = _trade.HasPassage ? TacSimTradeAndShipState.VenueNamed(_trade.VoyageDestination, out _) : IsAtSea ? null : _trade.PlanningPort;
                return string.IsNullOrEmpty(port) ? null : port;
            }
        }

        /// <summary>The port where the filed plan leaves the ship, or null when nobody can say.</summary>
        private string FiledEndsAt
        {
            get
            {
                var last = _plan.Steps.LastOrDefault(Departs);
                if (last == null) return Starts;
                string port = TacSimTradeAndShipState.ResolveCanonicalVenuePortId(last.What["to"].Str("venue"));
                return string.IsNullOrEmpty(port) ? null : port;
            }
        }

        /// <summary>The port where the last order of both leaves the ship. Null when nobody can say.</summary>
        internal string EndsAt => PortAt(New.Count);

        /// <summary>The same, with <paramref name="here"/> for a ship that no departure is filed or new for.</summary>
        internal string EndsAfter(string here) => New.Exists(order => order.Kind == "depart") ? EndsAt : _plan.EndsAt(here);

        /// <summary>The port where a new order would run, or null when nobody can name it. The one after the last is the next to add.</summary>
        internal string PortAt(int draftIndex) =>
            New.Take(draftIndex).LastOrDefault(order => order.Kind == "depart") is { } departure ? TacSimTradeAndShipState.ResolveCanonicalVenuePortId(departure.To) : FiledEndsAt;

        /// <summary>The name of that port, or null.</summary>
        internal string PortNameAt(int draftIndex) => PortAt(draftIndex) is { } port ? Ref.PortName(port) : null;

        private bool DepartsBefore(int draftIndex) => New.Take(draftIndex).Any(order => order.Kind == "depart");

        /// <summary>The next departure from this berth, with no departure and no stop before it. Only for this one the server has figures.</summary>
        internal bool IsNextDeparture(int draftIndex) => IsNext(draftIndex) && draftIndex >= 0 && draftIndex < New.Count && New[draftIndex].Kind == "depart";

        /// <summary>The same for a departure that is not added yet: whether it would be the next one.</summary>
        internal bool IsNext(int draftIndex) => !IsAtSea && Starts != null && !_plan.Steps.Exists(step => Departs(step) || step.What.Str("kind") == "stop") &&
            !New.Take(draftIndex).Any(order => order.Kind == "depart" || order.Kind == "stop");

        /// <summary>The places that a departure can name there: those that the ship can clear for now, and every one behind another departure. The server checks the route.</summary>
        internal IReadOnlyList<(string Venue, string Name)> PlacesFor(int draftIndex) => _plan.DepartPorts(_trade?.HasActiveVoyage == true || DepartsBefore(draftIndex), _trade?.Passages.Ports);

        // ---- When ---------------------------------------------------------------------------------------------------

        /// <summary>What a new order waits for, in a few words.</summary>
        internal string WaitsWords(int draftIndex)
        {
            const string Resumes = "waits for Resume after the stop";
            if (draftIndex > 0) return New[draftIndex - 1].Kind == "stop" ? Resumes : "waits for the order before";
            var last = _plan.Steps.LastOrDefault();
            if (last != null) return last.What.Str("kind") == "stop" ? Resumes : last.Id.HasValue ? $"waits for order {last.Id}" : "waits for the order before";
            if (_plan.State == "paused" || _plan.State == "held") return "waits for Resume";
            if (IsAtSea) return "waits for the docking";
            return draftIndex < New.Count && New[draftIndex].HasHour ? "waits for its hour of departure" : "runs as soon as it is filed";
        }

        /// <summary>
        /// The second in UTC before which a new order cannot run for sure: the latest hour that a departure before it is fixed to, or the end of the
        /// flight that goes on. Null when nothing fixes it. The number is that of the departure on the plan, and null for a new one and for the flight.
        /// </summary>
        internal (long Utc, int? Order)? NotBefore(int draftIndex)
        {
            (long Utc, int? Order)? latest = null;
            void Later(long? utc, int? order)
            {
                if (utc is long at && !(latest?.Utc >= at)) latest = (at, order);
            }
            if (IsUnderWay && _trade.VoyageEtaRealSeconds > 0) Later(TacSimOwnTime.Now + _trade.GetRemainingRealSeconds(TacSim.Time.unscaledTime), null);
            foreach (var step in _plan.Steps.Where(Departs)) Later(step.What["not_before_utc"].IsNumber ? step.What.Long("not_before_utc") : (long?)null, step.Id);
            foreach (var order in New.Take(draftIndex)) Later(order.LeavesUtc, null);
            return latest;
        }

        /// <summary>The number that a new order gets on the plan, or null without a plan, and when the server's next number is not over those that are there.</summary>
        internal int? NumberOf(int draftIndex) =>
            _plan.NextStepId is int next && !_plan.Steps.Exists(step => step.Id >= next) ? next + draftIndex : (int?)null;

        // ---- The supplies -------------------------------------------------------------------------------------------

        /// <summary>Where fuel and provisions for a departure go in, and which of them it lacks. Null when each new departure has them, and without one.</summary>
        internal (int At, IReadOnlyList<string> Lacks)? Fills =>
            _draft?.DepartureWithoutFill(_plan.Steps.Skip(_plan.Steps.FindLastIndex(Departs) + 1).Where(step => step.What.Str("kind") == "buy" && step.What.Str("qty") == "fill").Select(step => step.What.Str("good")));
    }
}
