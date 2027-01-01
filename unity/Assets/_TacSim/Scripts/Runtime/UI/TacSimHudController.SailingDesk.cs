using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>The tab Sailing plan: its desk, every way in, and the one way by which an order comes under "To file".</summary>
    public sealed partial class TacSimHudController
    {
        internal TacSimSailingDesk Sailing { get; private set; }

        private void BuildSailingTab()
        {
            _sailingTabBody = new GameObject("SailingTabBody", typeof(RectTransform));
            var body = (RectTransform)_sailingTabBody.transform;
            Terminal.Seat(body);
            Sailing = new TacSimSailingDesk(this, body, _uiFont);
            // Each page and the band put themselves in, from a file of their own.
            PutRuns();
            PutDeparture();
            PutPlan();
            PutNight();
            PutSailingBand();
        }

        /// <summary>Draws the tab when it can be seen.</summary>
        private void DrawSailing() => Sailing?.Draw();

        /// <summary>Asks the server anew for what a page shows.</summary>
        internal void AskAgainFor(TacSimSailingPage page)
        {
            if (page == TacSimSailingPage.Departure) _boundTradeState?.Passages.Refresh();
            else if (page == TacSimSailingPage.Plan) _hullsFeed.Refresh();
            else
            {
                AskForTrade();
                AskForSkyChart();
            }
        }

        private TacSimMarketAsk _marketAsk;
        /// <summary>Asks for an old bulletin or chart once, for whichever page shows the runs.</summary>
        internal TacSimMarketAsk MarketAsk => _marketAsk ??= new TacSimMarketAsk(this);

        private TacSimKitDesk _planActs;
        /// <summary>The desk of all acts on the page with the orders, the form too. Each add holds its presses for a moment, so that a double click adds once.</summary>
        internal TacSimKitDesk PlanActs => _planActs ??= new TacSimKitDesk(ActOnPlan, () => WhyNothingGoes, () => Terminal.IsSeen && Sailing.Page == TacSimSailingPage.Plan, () => _hullsView);
        /// <summary>The section of `port.fleet` with the filed plan and the ships of the player, for the page that shows it.</summary>
        internal PortSectionView HullsView => _hullsView;

        // ---- The ways in ----------------------------------------------------------------------------------------

        /// <summary>Opens the tab on one of its pages, from everywhere.</summary>
        /// <param name="port">The trip that the player picks with it, or null.</param>
        /// <param name="opensPlaces">With the list of the places open.</param>
        internal void OpenSailing(TacSimSailingPage page, string port = null, bool opensPlaces = false)
        {
            if (Terminal == null) return;
            if (!string.IsNullOrEmpty(port)) PickTripTo(port);
            if (IsTradePanelOpen)
            {
                // It can lie behind the window that the press was in.
                Terminal.SetOpen(true);
                Sailing.Turn(page);
                SwitchTradeTerminalTab(TradeTerminalTab.Sailing, autoQuery: false);
            }
            else OpenTerminal(TradeTerminalTab.Sailing, page: page);
            if (opensPlaces) (Sailing.ViewOf(page) as ITacSimSailingPlaces)?.OpenPlaces();
        }

        // ---- To file --------------------------------------------------------------------------------------------

        /// <summary>Why so many more orders cannot come under "To file" now: a word for the button, or a sentence. Null when they can.</summary>
        internal string WhyNotAdd(int orders)
        {
            if (ShipStop is { } stop) return stop;
            if (BatchQueue.IsInFlight) return TacSimPlanAhead.StillOut;
            string why = PlanAhead.WhyNot(orders);
            // A run begins at the port where the plan ends. One order goes in also from a window that is open without the plan.
            return why == TacSimSailingPlan.NotRead && orders == 1 ? null : why;
        }

        /// <summary>
        /// Puts orders behind those under "To file" and opens the page that has them. It is the one way in, also for a single order (ruled on
        /// 2026-12-31). Nothing is sent: the player checks and files there.
        /// </summary>
        /// <param name="label">What they are, such as `Ceres Freeport → Stickney Yards`.</param>
        /// <param name="trip">The port that the player picks with them, or null.</param>
        /// <returns>False when they cannot come in. A note says why: the button should have been off.</returns>
        internal bool AddToPlan(string label, IReadOnlyList<TacSimDraftOrder> orders, string trip = null)
        {
            if (orders == null || orders.Count == 0) return false;
            string why = WhyNotAdd(orders.Count);
            int first = PlanDraft.Orders.Count;
            if (why == null && !PlanDraft.Add(label, orders)) why = TacSimPlanAhead.StillOut;
            if (why != null)
            {
                ShowTradeNote($"Not added. {why.TrimEnd('.')}.");
                return false;
            }
            TacSimSecondPress.DropWaiting();
            (Sailing?.ViewOf(TacSimSailingPage.Plan) as ITacSimSailingOrders)?.ShowNew(first);
            OpenSailing(TacSimSailingPage.Plan, trip);
            // Another button can lie under the mouse now, or the same one again.
            PlanActs.RowsMoved();
            return true;
        }

        /// <summary>The same for orders that are only text, such as `+ship/order buy propellant fill`. An hour of the clock in one becomes the next such hour.</summary>
        internal bool AddToPlan(string label, IReadOnlyList<string> orders, string trip = null) => AddToPlan(label, orders?.Select(order => TacSimDraftOrder.Of(order)).ToList(), trip);

        /// <summary>
        /// Takes a line of the server's command language that would file a new order, such as the next step of a quest, and puts that order under
        /// "To file". A typed line is not taken: it is a command of the player.
        /// </summary>
        /// <returns>Whether the line was such an order. Then nothing is to be sent, also when it could not be added and a note says why.</returns>
        internal bool TakesNewOrder(string line)
        {
            if (SendsTypedLine || !TacSimPlanDraft.IsNewOrder(line)) return false;
            string order = line.Trim();
            if (TacSimDraftOrder.Of(order).To is { Length: > 0 } venue) AddDeparture(order, venue);
            else AddToPlan(order.Substring(TacSimPlanDraft.OrderVerb.Length).Trim(), new[] { order });
            return true;
        }

        internal const string NoHourTyped = "The hour of arrival that is typed under Departure cannot be read.", HourOfALaterOne = "An hour of arrival goes only with the next departure from here.";

        /// <summary>An hour of arrival is picked for this voyage, and what the player typed for it is none. Then the soonest arrival is not what they want.</summary>
        internal bool IsNoHourTyped(string venue) => _boundTradeState != null && Departure?.Arrivals.HourSays?.Tone == TacSimKitLine.Tone.Refused && SailTo == venue;

        /// <summary>The line with which the helm and the quick bar leave at once, or null: nobody picked a port, or its hour cannot be read. Then they open the departure.</summary>
        internal string UndockLine => DepartsFor is { } venue && !IsNoHourTyped(venue) ? _boundTradeState.Passages.Command("+ship/undock", venue) : null;

        /// <summary>
        /// Why this departure cannot come under "To file" now, for every window that offers one. An hour of arrival goes only with the next departure
        /// from this berth: for a later one the server would take the next such hour after the filing, and the ship could burn all its fuel for it.
        /// </summary>
        internal string WhyNotAddDeparture(string order, string venue) => WhyNotAdd(1)
            ?? (IsNoHourTyped(venue) ? NoHourTyped : TacSimDraftOrder.Of(order) is { ArrivesUtc: { }, HasHour: false } && !PlanAhead.IsNext(PlanDraft.Orders.Count) ? HourOfALaterOne : null);

        /// <summary>A departure from the sailing desk, and from a window beside the terminal such as a chart.</summary>
        internal bool AddDeparture(string order, string venue)
        {
            if (WhyNotAddDeparture(order, venue) is { } why)
            {
                ShowTradeNote($"Not added. {why.TrimEnd('.')}.");
                return false;
            }
            return AddToPlan($"Depart for {TacSimTradeAndShipState.FormatArrivalPortDisplayName(venue)}", new[] { order }, venue);
        }
    }
}
