using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>The runs of the bulletin on the Exchange, and what they need of the sailing desk.</summary>
    public sealed partial class TacSimHudController
    {
        internal TacSimSpreadsView Spreads { get; private set; }

        /// <summary>The sky chart has the flights, and nothing else brings it again while she stays at a port.</summary>
        public event Action OnSkyChartWanted;

        internal void AskForSkyChart() => OnSkyChartWanted?.Invoke();

        /// <summary>Opens the runs from here to this port, from the solar chart, which closes. It is the list whose goods the chart has counted.</summary>
        /// <param name="portName">Its whole name.</param>
        internal void OpenSpreadsTo(string portName)
        {
            SolarMap?.SetOpen(false);
            OpenTerminal(TradeTerminalTab.Exchange, view: TacSimTradeView.Spreads);
            // In this order: the search of a window that opens is empty.
            Spreads.FromHereOnly = true;
            Exchange.Find(portName);
        }

        private void PutSpreads()
        {
            Spreads = new TacSimSpreadsView(this, Exchange.Into, Exchange.Row, _uiFont);
            Exchange.Tools = Spreads.Tools;
            Exchange.Put(Spreads, TacSimTradeView.Spreads);
        }

        /// <summary>Why a run of so many orders cannot be put behind the filed plan and the new orders now, or null.</summary>
        internal string WhyNoRun(int orders)
        {
            if ((BatchQueue.IsInFlight ? TacSimPlanAhead.StillOut : PlanAhead.WhyNot(orders)) is { } why) return why;
            // The run begins here, so the ship has to come back first, and not each port has a passage back.
            string here = TacSimSpreads.Here(_boundTradeState), ends = PlanAhead.EndsAfter(here);
            return string.IsNullOrEmpty(ends) || ends == here || TacSimReference.HasRoute(ends, here) ? null
                : $"The plan ends at {TacSimReference.PortName(ends)}, and no passage goes from there back to {TacSimReference.PortName(here)}.";
        }

        /// <summary>
        /// Puts a run of the view Spreads under "To file" on the sailing desk. The desk opens then, so a second click finds nothing here.
        /// The player has picked the trip with it: the desk and the supplies are for that flight.
        /// </summary>
        /// <param name="to">Where the first flight of the run goes.</param>
        internal bool LoadSpread(string to, string label, List<string> orders)
        {
            if (ActiveTradeTab != TradeTerminalTab.Exchange || WhyNothingGoes != null || ShipStop != null || orders.Count == 0 || WhyNoRun(orders.Count) != null) return false;
            return AddToPlan(label, orders, to);
        }

        // ---- The ways in of the older tests ---------------------------------------------------------------------

        private string SpreadAt(int index) => index >= 0 && index < Spreads.Runs.Count ? Spreads.Runs[index].Key : string.Empty;

        public bool TriggerBulletinSpreadLoadPlanForTests(int index) => Spreads.Press(SpreadAt(index));

        /// <summary>The port where the run sells, or the one where it buys. The port here opens the offers of the good.</summary>
        public bool TriggerBulletinSpreadActionForTests(int index, bool sellPort) =>
            sellPort ? Spreads.Open(SpreadAt(index), 2) : Spreads.Open(SpreadAt(index), 0) || SpreadAt(index).Length > 0 && Spreads.Open($"group:{Spreads.Runs[index].Good}", 0);

        public bool TriggerQueueBulletinRoundTripForTests() => Spreads.Trips.Count > 0 && Spreads.Press(Spreads.Trips[0].Key);

        public int VisibleBulletinSpreadCardCount => Exchange.View == TacSimTradeView.Spreads ? Spreads.Runs.Count : 0;

        /// <summary>The first run as it reads, behind the name of its good.</summary>
        public string FirstBulletinSpreadSummarySnapshot => VisibleBulletinSpreadCardCount == 0 ? string.Empty : $"{Spreads.Runs[0].GoodName} | {Spreads.List.Table.Shown.Skip(1).FirstOrDefault()}";

        public bool ExchangeSpreadsFromHereOnly => Spreads.FromHereOnly;

        public void SetExchangeSpreadsFromHereOnly(bool enabled) => Spreads.FromHereOnly = enabled;
    }
}
