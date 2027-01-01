using TacSim.Core;
using TacSim.Net;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>What the quest says over the views of the Exchange, what its one act does, and the trip that the player picked.</summary>
    public sealed partial class TacSimHudController
    {
        private TacSimTradeCallView _tradeCall;

        private void PutCall()
        {
            _tradeCall = new TacSimTradeCallView(this, Exchange.CallBox, _uiFont, line => OnCommandSubmitted?.Invoke(line));
            Exchange.Call = _tradeCall;
        }

        // ---- The trip -----------------------------------------------------------------------------------------

        /// <summary>The player goes on about a trip to this port: the sailing desk is on it, and the supplies are for it.</summary>
        internal void PickTripTo(string port)
        {
            _boundTradeState?.PickTrip(port);
            SelectDestinationPort(port);
        }

        /// <summary>A trip that is over, or that was picked for another quest, holds no longer.</summary>
        private void FollowTrip()
        {
            string sailsTo = TryResolveSailingQuestDestination(out var quest) ? quest.PortId : null;
            _boundTradeState?.FollowTrip(PortOfTheQuest, sailsTo);
            if (IsTradePanelOpen && ActiveTradeTab == TradeTerminalTab.Sailing) PutThePortOfTheQuest(sailsTo);
        }

        /// <summary>The sailing desk shows the port of the quest while the player has picked none.</summary>
        private void PutThePortOfTheQuest(string port)
        {
            if (_boundTradeState != null && string.IsNullOrEmpty(_boundTradeState.SelectedDestinationPort) && _boundTradeState.Passages.CanClearFor(port)) _boundTradeState.PickForQuest(port);
        }

        /// <summary>The port where the quest goes on: the one that the journal knows, or else where its load is sold. Null without one.</summary>
        internal string PortOfTheQuest =>
            QuestJournal == null ? null
            : QuestJournal.TryGetActiveDestinationPort(out var port) ? port.PortId
            : _boundTradeState != null && TryResolveShopNeed(out var need, out _) && TryResolveExchangeHaulDestination(need, out var load) ? load.PortId : null;

        /// <summary>The port of the board: where the player stands, and aboard the berth where the ship lies. Nothing at sea and on a pad.</summary>
        internal string PortOfTheBoard => _boundTradeState == null ? string.Empty
            : _boundTradeState.ActiveVenue.Length > 0 ? TacSimTradeAndShipState.ResolveCanonicalVenuePortId(_boundTradeState.ActiveVenue)
            : _boundTradeState.IsOnPad || !_boundTradeState.AtBerth ? string.Empty : TacSimTradeAndShipState.ResolveCanonicalVenuePortId(_boundTradeState.AboardDockedPortHint);

        /// <summary>Whether a plan to this port can be made now. While nobody has said where she can go, the desk says so.</summary>
        internal bool CanPlanTo(string port)
        {
            var trade = _boundTradeState;
            return trade != null && !string.IsNullOrEmpty(port) && trade.ShipHullId.Length > 0 && !trade.HasActiveVoyage && !trade.IsOnPad && port != trade.PlanningPort &&
                !IsSailingPlanBlocked(out _) && (trade.Passages.Ports == null || trade.Passages.CanClearFor(port));
        }

        // ---- What the band does -------------------------------------------------------------------------------

        /// <summary>The amount that the quest still needs, on the list of what is for sale.</summary>
        internal void SetTheLotOfTheQuest()
        {
            ShowFor(TacSimTradeView.ForSale);
            ApplyQuestTradeQuantity();
        }

        /// <summary>The band is about one good, and a search for another one would hide it. A pill keeps the search.</summary>
        internal void ShowFor(TacSimTradeView view)
        {
            Exchange.Find(string.Empty);
            Exchange.Pick(view);
        }

        internal void OpenShopOfTheQuest(string shopId)
        {
            ShowFor(TacSimTradeView.ForSale);
            ShowShop(shopId);
        }

        /// <summary>The way on the floor begins outside of the window.</summary>
        internal void ShowTheWayTo(string roomEntry)
        {
            CloseTradeTerminal();
            QuestJournal?.TriggerWayfinderToRoom(roomEntry);
        }

        /// <summary>
        /// The act that walks to a room of this station and closes the window, or null when there is none: the player is in that room, it is at another
        /// port, or nobody knows the way. It goes by the entry of the room alone, since rooms of two stations can have one name.
        /// </summary>
        /// <param name="entry">As the server sends it, such as `room_entry` of a facility. Null for a place that is no room of a port.</param>
        /// <param name="name">What the button calls it.</param>
        internal TacSimAct WalkTo(string entry, string name)
        {
            if (string.IsNullOrEmpty(entry) || !(QuestJournal?.WayTo?.Invoke(entry) is { IsHere: false, Rooms: { } rooms }) || rooms <= 0) return null;
            return new TacSimAct
            {
                Id = $"walk:{entry}", Label = $"Walk to {name}", Local = () =>
                {
                    CloseTradeTerminal();
                    SendCommand($"{TacSimGameCoordinator.WalkToCommand} {entry}");
                },
            };
        }

        /// <summary>The page has the closing words and the last press. The window steps back behind it.</summary>
        internal void OpenQuestPage(MushActiveQuest quest)
        {
            if (!QuestJournal.OpenNpcQuestDialog(quest.TurnInId, quest.Key)) QuestJournal.OpenQuestDialogByKey(quest.Key);
        }

        public bool JumpFromExchangeToQuestSailing()
        {
            OpenSailing(TacSimSailingPage.Departure);
            return ApplyQuestDestinationPort();
        }

        public void JumpFromExchangeToRefitYard()
        {
            SwitchTradeTerminalTab(TradeTerminalTab.Industry, autoQuery: false);
            EconomyPanels?.ShowYard();
        }

        /// <summary>The desk that the button of the tracker opens.</summary>
        internal void ShowTheWorks()
        {
            SwitchTradeTerminalTab(TradeTerminalTab.Industry);
            EconomyPanels?.ShowWorks();
        }

        // ---- For the tests ------------------------------------------------------------------------------------

        public bool IsExchangeQuestBannerVisible => _tradeCall?.Call != null;
        /// <summary>What the band says, plain, without its button.</summary>
        public string ExchangeQuestBannerText => _tradeCall?.Call is { } call ? string.Join("\n", $"{call.Title} · {call.Words}", call.Trouble).TrimEnd() : string.Empty;
        /// <summary>Whether its act leads on, and does not set the lot.</summary>
        public bool IsExchangeSailJumpVisible => _tradeCall?.Call?.Act is { } act && act.Id != "call:lot";
        public string ExchangeSailJumpLabelSnapshot => IsExchangeSailJumpVisible ? _tradeCall.ActLabel : string.Empty;

        /// <summary>Does what the button does, without the wait after a change.</summary>
        private bool Press(TacSimTradeCallCase which)
        {
            if (!(_tradeCall?.Call is { Act: { } act } call) || call.Case != which || !act.IsOn) return false;
            if (act.Local != null) act.Local();
            else OnCommandSubmitted?.Invoke(act.Command);
            return true;
        }

        public bool TriggerExchangeQuestTurnIn() => Press(TacSimTradeCallCase.TurnIn) && QuestJournal.IsQuestDialogOpen;
        public bool TriggerExchangeQuestWayfinder() => _tradeCall?.Call?.Act?.Id == "call:way" && Press(_tradeCall.Call.Case);
        public bool TriggerExchangeQuestRecoverRig() => Press(TacSimTradeCallCase.RecoverRig);

        /// <summary>The supplies for the picked trip, in the foot of For sale.</summary>
        public bool IsExchangeRouteTopUpVisible => ExchangeRouteTopUpAllLabelSnapshot.Length > 0;
        /// <summary>What the button of the supplies reads.</summary>
        public string ExchangeRouteTopUpAllLabelSnapshot => IsTradePanelOpen && Sale?.Shown != null ? Sale.TopUp.Says : string.Empty;

        /// <summary>Presses it. True when it waits for the second press now, or the purchases go.</summary>
        public bool TriggerExchangeRouteTopUpAll()
        {
            if (!IsExchangeRouteTopUpVisible || !Sale.TopUp.Button.interactable) return false;
            var before = Sale.TopUp.State;
            Sale.TopUp.Button.onClick.Invoke();
            return Sale.TopUp.State != before;
        }
    }
}
