using System;
using System.Collections.Generic;
using System.Linq;

namespace TacSim.UI
{
    /// <summary>The runs of the bulletin on the Exchange, and what they need of the sailing desk.</summary>
    public sealed partial class TacSimHudController
    {
        internal TacSimSpreadsView Spreads { get; private set; }

        /// <summary>The sky chart has the flights, and nothing else brings it again while she stays at a port.</summary>
        public event Action OnSkyChartWanted;

        internal void AskForSkyChart() => OnSkyChartWanted?.Invoke();

        partial void PutSpreads()
        {
            Spreads = new TacSimSpreadsView(this, Exchange.Into, Exchange.Row, _uiFont);
            Exchange.Tools = Spreads.Tools;
            Exchange.Put(Spreads, TacSimTradeView.Spreads);
        }

        /// <summary>The word on a button that writes on the sailing plan while she cannot sail at all, or null.</summary>
        internal string SailingBlocked => IsSailingPlanBlocked(out _) ? _boundSpaceStage.IsHullWrecked ? "Hull wrecked" : "Docking" : null;

        /// <summary>Why a run of so many orders cannot be put behind the filed plan now, or null.</summary>
        internal string WhyNoRun(int orders) =>
            BatchQueue.IsInFlight || PlanDraft.State == TacSimPlanDraft.Stage.Filing ? "The orders before these are still on their way." : SailingPlan.WhyNotFiled(orders);

        /// <summary>Puts a run on the sailing desk, where the server checks it and the second press files it. The desk opens then, so a second click finds nothing here.</summary>
        internal bool LoadSpread(string label, List<string> orders) =>
            ActiveTradeTab == TradeTerminalTab.Exchange && WhyNothingGoes == null && SailingBlocked == null && WhyNoRun(orders.Count) == null && DraftRun(label, orders);

        /// <summary>Opens the sailing desk on this port.</summary>
        internal bool PlotPort(string port) => PlotCorridorPortFromExchange(port);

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
