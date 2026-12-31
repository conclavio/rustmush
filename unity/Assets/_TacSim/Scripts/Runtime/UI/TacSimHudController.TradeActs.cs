using System.Collections.Generic;
using System.Globalization;
using TacSim.Net;
using TacSim.World;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>What the trade terminal sends: one order, several in a row, and a draft for the sailing plan.</summary>
    public sealed partial class TacSimHudController
    {
        /// <summary>
        /// Puts a run of sailing orders on the desk where it is checked and filed whole (Q-53-8): the player sees its price limits
        /// there, and the second press is there too.
        /// </summary>
        private bool DraftRun(string label, List<string> commands)
        {
            if (!HasRoomForRun(commands.Count)) return false;
            _twice.Disarm();
            if (ActiveTradeTab != TradeTerminalTab.Sailing) SwitchTradeTerminalTab(TradeTerminalTab.Sailing, autoQuery: false);
            PlanDraft.Start(label, commands);
            return true;
        }

        private bool PlotCorridorPortFromExchange(string portId)
        {
            if (IsSailingPlanBlocked(out _)) return false;
            if (!MushProtocol.TryValidateSafeCommandToken(portId, out string safePort, maxLen: 48))
                return false;
            SelectDestinationPort(safePort);
            SwitchTradeTerminalTab(TradeTerminalTab.Sailing, autoQuery: false);
            return true;
        }

        /// <summary>Until the board has been read again, a purchase is on its way, and its button says so.</summary>
        internal const string SentLabel = "SENT";

        private bool IsTradeOut(string sends) => _boundTradeState != null && _boundTradeState.IsTradeOut(sends);

        /// <summary>Call it after the command, which asks for the board again.</summary>
        private void NoteTradeSent(string sends) => _boundTradeState?.NoteTradeSent(sends);

        /// <summary>A sale goes out on one press, and once: until the board has been read again its button does nothing. The cargo window sells here too.</summary>
        private void Sell(MarketListingRow bid, int quantity, bool sellAll)
        {
            string sends = TacSimTradeAndShipState.SellCommandFor(bid, quantity, sellAll);
            if (IsTradeOut(sends)) return;
            OnMarketSellRequested?.Invoke(bid, quantity, sellAll);
            NoteTradeSent(sends);
            RefreshTradeTerminal();
        }

        /// <summary>
        /// Buys on the second press. The first one shows the total (Q-53-7). Several purchases go out in turn.
        /// </summary>
        private bool Spend(Text label, List<string> buys, long totalMinor)
        {
            buys.RemoveAll(string.IsNullOrEmpty);
            string sends = OneAfterAnother(buys);
            if (buys.Count == 0 || IsTradeOut(sends)) return false;
            if (!_twice.PressToPay(sends, FormatTotal(totalMinor), label)) return true;
            if (buys.Count == 1) OnCommandSubmitted?.Invoke(buys[0]);
            else BatchQueue.Enqueue(buys, cmd => OnCommandSubmitted?.Invoke(cmd), _ => OnRefreshTradeRequested?.Invoke());
            OnRefreshTradeRequested?.Invoke();
            NoteTradeSent(sends);
            RefreshTradeTerminal();
            return true;
        }

        /// <summary>A button that spends, after its label at rest was written.</summary>
        private void DrawSpending(Text label, List<string> buys, long totalMinor)
        {
            if (label == null) return;
            buys.RemoveAll(string.IsNullOrEmpty);
            string sends = OneAfterAnother(buys);
            if (IsTradeOut(sends)) label.text = SentLabel;
            else _twice.RedrawnToPay(sends, FormatTotal(totalMinor), label);
        }

        private static string OneAfterAnother(List<string> commands) => string.Join("\n", commands);
        private static string FormatTotal(long minor) => string.Format(CultureInfo.InvariantCulture, "{0:0.00}cr", minor / 100m);

        /// <summary>The purchases that fill what a passage needs.</summary>
        private List<string> TopUpBuys(RouteSupplyTopUpPlan plan, bool fuel, bool stores)
        {
            var buys = new List<string>(2);
            void Add(bool wanted, RouteSupplyTopUpItem item)
            {
                if (wanted && item.Ask != null && item.BuyQuantity > 0)
                    buys.Add(_boundTradeState.FormatOneClickAtomicBuyCommand(item.Ask.ListingId, item.BuyQuantity, item.Ask.UnitPriceMinor));
            }
            Add(fuel && plan.HasFuel, plan.Fuel);
            Add(stores && plan.HasStores, plan.Stores);
            return buys;
        }

        /// <summary>Whether a run of this many orders can be filed now. It says why when it cannot.</summary>
        private bool HasRoomForRun(int orders)
        {
            if (orders == 0) return false;
            // Orders on their way are not in the plan yet, so the port where it ends is not known.
            if (BatchQueue.IsInFlight)
            {
                ShowTradeNote("Not filed: the orders before these are still on their way. Try again in a moment.");
                return false;
            }
            // A plan that was never read is not an empty one: it can end at another port.
            string why = SailingPlan.WhyNotFiled(orders);
            if (why != null) ShowTradeNote($"Not filed. {why}");
            return why == null;
        }

        /// <param name="asks">
        /// It is the question before a second press, which waits for seconds only, or why a button beside the log is shut. The log
        /// shows its end then, on the tab with all lines and without a search.
        /// </param>
        public void ShowTradeNote(string text, bool asks = false)
        {
            string plain = MushProtocol.EscapeUnityRichText(text);
            string rich = $"<color=#FFCC66>{plain}</color>";
            AppendLogLine(asks ? $"<b>{plain}</b>" : plain);
            if (asks)
            {
                ShowWholeLog();
                CommsLog.ToEnd();
            }
            AppendModalResponseLine(rich);
            // No echo comes before a note of the client, and below a long answer nobody would see it.
            ShowInAnswerStrip(asks ? $"<size=16>{rich}</size>" : rich, begins: true);
        }
    }
}
