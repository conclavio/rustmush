using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>The page Departure of the tab Sailing plan and the band of the quest over all its pages, and what the tests press on both.</summary>
    public sealed partial class TacSimHudController
    {
        internal TacSimDepartureView Departure { get; private set; }
        internal TacSimSailingCall SailingCall { get; private set; }

        partial void PutDeparture() => Sailing.Put(TacSimSailingPage.Departure, Departure = new TacSimDepartureView(this, Sailing.Into, _uiFont));
        partial void PutSailingBand() => Sailing.Put(SailingCall = new TacSimSailingCall(this, Sailing.BandBox, _uiFont));

        // ---- For the tests ------------------------------------------------------------------------------------------

        /// <summary>The places that the ship can clear for. None while nobody has said which.</summary>
        public IReadOnlyList<TacSimDestination> SailingPorts => _boundTradeState?.Passages.Ports ?? new List<TacSimDestination>();

        /// <summary>The place of a port in that list, or -1.</summary>
        public int SailingPortIndex(string port) => SailingPorts.ToList().FindIndex(at => string.Equals(at.Venue, port, StringComparison.OrdinalIgnoreCase));

        /// <summary>All words of the page, a line each.</summary>
        public string SailingOutputSnapshot => Departure.Words;
        public bool IsSailingQuestBannerVisible => SailingCall.Call != null;
        public string SailingQuestBannerText => SailingCall.Words;
        public string SailingQuestActionLabelSnapshot => SailingCall.Button.Label;

        /// <summary>Does what the act of the band does, without the wait after a change.</summary>
        public bool TriggerSailingQuestAction()
        {
            if (!(SailingCall.Call?.Act is { IsOn: true } act)) return false;
            if (act.Local != null) act.Local();
            else SailingCall.Send(act.Command);
            return true;
        }

        private TacSimKitButton SailingAct(string id) => Departure.Card.IsNote ? null : Departure.Card.Card.ButtonOf(id);

        /// <summary>Presses it as the player does, when it is on.</summary>
        /// <returns>False when it is not there, or is off.</returns>
        private static bool Press(TacSimKitButton button)
        {
            if (button == null || !button.Button.interactable) return false;
            button.Button.onClick.Invoke();
            return true;
        }

        public bool IsSailingUndockShown => SailingAct(TacSimDepartureActs.UndockId) != null && !_boundTradeState.HasPassage;
        public bool IsSailingUndockInteractable => SailingAct(TacSimDepartureActs.UndockId) is { } button && button.Button.interactable;
        public string SailingUndockLabelSnapshot => SailingAct(TacSimDepartureActs.UndockId)?.Says ?? string.Empty;
        public bool TriggerSailingUndockForTests() => Press(SailingAct(TacSimDepartureActs.UndockId));
        public bool IsSailingQueueDepartInteractable => SailingAct(TacSimDepartureActs.AddId) is { } button && button.Button.interactable;
        /// <summary>Adds the departure to the plan, without the wait after a change.</summary>
        public bool TriggerSailingQueueDepartForTests()
        {
            if (!IsSailingQueueDepartInteractable) return false;
            Departure.Add.Local();
            return true;
        }

        private TacSimKitButton SailingSupplies => SailingAct(TacSimDepartureActs.SuppliesId) ?? SailingAct(TacSimDepartureActs.AshoreId) ?? SailingAct(TacSimDepartureActs.ExchangeId);
        public bool IsSailingQuickTopUpVisible => SailingSupplies != null;
        public string SailingQuickTopUpLabelSnapshot => SailingSupplies?.Says ?? string.Empty;
        public bool TriggerSailingQuickTopUpForTests() => Press(SailingSupplies);

        public bool IsSailingArrivalShown => Departure.Arrivals.IsShown;
        /// <summary>Picks the next arrival of the table, and after the last one the first, without the wait after a change.</summary>
        public void TriggerSailingArrivalForTests()
        {
            var keys = Departure.Arrivals.Table.Standing.Select(row => row.Key).ToList();
            string now = _boundTradeState.Passages.Arrive;
            int at = keys.IndexOf(now == null ? TacSimArrivalsTable.SoonestKey : TacSimArrivalsTable.IsHour(now) ? TacSimArrivalsTable.HourKey : now);
            string next = keys[(at + 1) % keys.Count];
            Departure.Arrivals.Pick(next == TacSimArrivalsTable.SoonestKey ? null : next == TacSimArrivalsTable.HourKey ? string.Empty : next);
        }

        public void TypeSailingHourForTests(string hour) => Departure.Arrivals.Type(hour);
        public bool IsSailingViaToggleVisible => Departure.HasRoute;
        public bool IsSailingThrottleShown => Departure.ThrottleButton.Says.Length > 0;
        public string SailingThrottleLabelSnapshot => Departure.ThrottleButton.Says;
        public bool TriggerSailingThrottleForTests() => Press(Departure.ThrottleButton);
    }
}
