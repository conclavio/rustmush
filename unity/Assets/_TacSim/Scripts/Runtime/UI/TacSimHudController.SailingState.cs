using System;
using System.Collections.Generic;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>What every page of the tab Sailing plan reads: the filed plan, the draft, the port that is picked, and what stops the ship.</summary>
    public sealed partial class TacSimHudController
    {
        private readonly PortFeedPane _hullsFeed = new PortFeedPane(TacSimSailingPlan.Feed, "hulls");

        private PortSectionView _hullsView = PortSectionView.Loading;
        /// <summary>When a player who asked too often gets the forecasts of the plan again, or the end of a leg has passed.</summary>
        private float _askHullsAt = float.MaxValue;
        /// <summary>When the times of a passage read anew.</summary>
        private float _drawLegsAt = float.MaxValue;
        /// <summary>The filed sailing plan of the ship that the player commands.</summary>
        public TacSimSailingPlan SailingPlan { get; private set; } = new TacSimSailingPlan();

        internal void ReadHulls(PortSectionView view)
        {
            if (ReferenceEquals(view, _hullsView)) return;
            _hullsView = view;
            SailingPlan = TacSimSailingPlan.Read(view);
            if (view.State == PortSectionState.Data)
            {
                PlanDraft.OfShip(SailingPlan.HullId);
                PlanDraft.SeenRevision(SailingPlan.Rev);
            }
            double since = TacSimTravelFeeds.SecondsSince(view.Frame, Time.unscaledTime);
            double? leg = view.Data == null ? null : TacSimVoyageLegs.NextIn(view.Data, view.Frame) - since;
            _drawLegsAt = leg.HasValue ? Time.unscaledTime : float.MaxValue;
            _askHullsAt = !view.Old && SailingPlan.ForecastsInSecs is long secs ? Time.unscaledTime + secs : float.MaxValue;
            if (!view.Old && leg > 0) _askHullsAt = Math.Min(_askHullsAt, Time.unscaledTime + (float)leg.Value);
            if (EconomyPanels != null) EconomyPanels.SailingPlan = SailingPlan;
            CharacterSheet?.ShowSailingPlan(SailingPlan);
            OpsDirectory?.ShowSailingPlan(SailingPlan);
        }

        /// <summary>Sends an order of the player about the plan, and reads the plan again.</summary>
        private void ActOnPlan(string command)
        {
            _twice.Disarm();
            OnCommandSubmitted?.Invoke(command);
            if (_boundTradeState != null && command.StartsWith("+ship/order file ", StringComparison.Ordinal) && PlanDraft.Orders.Exists(order => order.Text.StartsWith("depart ", StringComparison.Ordinal)))
                _boundTradeState.Passages.ForgetPick();
            _hullsFeed.Refresh();
        }

        private TacSimPlanDraft _planDraft;
        /// <summary>The sailing orders under "To file".</summary>
        public TacSimPlanDraft PlanDraft => _planDraft ??= new TacSimPlanDraft(ActOnPlan, () => Time.unscaledTime, DrawSailingPlan, () => WhyNothingGoes ?? SailingPlan.WhyNotFiled(_planDraft.Orders.Count));
        /// <summary>The filed plan with those orders behind it.</summary>
        internal TacSimPlanAhead PlanAhead => TacSimPlanAhead.Of(this);

        /// <summary>Where she is bound: the quest's port, or the one picked, or the only one. Null while nobody has said, and while nobody has picked one of several.</summary>
        internal string BoundPort
        {
            get
            {
                string quest = QuestJournal != null && QuestJournal.TryGetActiveDestinationPort(out var dest) ? dest.PortId : null;
                return _boundTradeState?.Passages.Bound(quest);
            }
        }

        /// <summary>The port that a press on Depart leaves for, or null: then it opens the sailing desk. While nobody has said where she can go, the picked port stands.</summary>
        internal string DepartsFor => _boundTradeState == null ? null
            : BoundPort ?? (_boundTradeState.Passages.Ports == null && !string.IsNullOrEmpty(_boundTradeState.SelectedDestinationPort) ? _boundTradeState.SelectedDestinationPort : null);

        /// <summary>The port that the sailing desk is on: the one picked, when she can clear for it, or the only one. Null while nobody has said, and without a pick.</summary>
        private string SailTo => _boundTradeState?.Passages.Next(_boundTradeState.SelectedDestinationPort);
        private string SailVia => _boundTradeState?.Passages.Via(SailTo);
        /// <summary>The voyage as it is on the sailing desk.</summary>
        private TacSimPassage SailPassage => _boundTradeState.Passages.To(SailTo);

        /// <summary>The text of the place over the figures of that voyage. Null for a place without one, and while she is under way.</summary>
        private TacSimPlaceAbout SailAbout =>
            _boundTradeState == null || _boundTradeState.HasPassage ? null : _boundTradeState.Passages.Ports?.Find(at => at.Venue == SailTo)?.About;

        private List<(string Venue, string Name)> LegPorts =>
            SailingPlan.DepartPorts(_boundTradeState?.HasActiveVoyage == true, _boundTradeState?.Passages.Ports);
        /// <summary>Where the departure of the leg builder goes: the port of the desk, until the player picks another one.</summary>
        private string LegDest => LegPorts.Exists(port => port.Venue == _sailingLegDest) ? _sailingLegDest : SailTo;

        /// <summary>Files one more step, or says why it cannot be filed now.</summary>
        private bool FileStep(string command)
        {
            string why = SailingPlan.WhyNotFiled(1);
            if (why == null) ActOnPlan(command);
            else ShowTradeNote($"Not filed. {why}");
            return why == null;
        }

        private bool IsSailingPlanBlocked(out string blockedLabel)
        {
            if (_boundSpaceStage != null && _boundSpaceStage.IsHullWrecked)
            {
                blockedLabel = "Hull Wrecked";
                return true;
            }
            if (_boundSpaceStage != null && _boundSpaceStage.IsDockingActive)
            {
                blockedLabel = "Docking Active";
                return true;
            }
            blockedLabel = string.Empty;
            return false;
        }

        private bool IsSailingUndockBlocked(out string blockedLabel)
        {
            if (IsSailingPlanBlocked(out blockedLabel))
                return true;
            if (_boundTradeState != null && _boundTradeState.HasActiveVoyage)
            {
                blockedLabel = "Under Way";
                return true;
            }
            blockedLabel = string.Empty;
            return false;
        }

        private string ResolveCurrentOriginPortForSailing()
        {
            if (!string.IsNullOrEmpty(_boundTradeState?.ActiveVenue))
                return _boundTradeState.ActiveVenue;
            if (!string.IsNullOrEmpty(_boundTradeState?.AboardDockedPortHint))
                return _boundTradeState.AboardDockedPortHint;
            return SolarMap?.CurrentFrame?.Vantage?.Port ?? string.Empty;
        }

        private void SelectDestinationPort(string portCode)
        {
            if (_boundTradeState != null)
            {
                _boundTradeState.SelectedDestinationPort = portCode;
                _boundTradeState.PreferredVia = null;
            }
            RefreshDestinationPortButtons();
            // The text begins with what the port is, so it shows from its first line.
            if (_sailingPlanOutputText != null) _sailingPlanOutputText.rectTransform.anchoredPosition = Vector2.zero;
            RefreshSailingOutputBox();
            EconomyPanels?.RefreshJobsHaulReadiness(_boundTradeState);
        }

        private bool TryResolveSailingQuestDestination(out QuestDestinationHint hint)
        {
            hint = default;
            if (QuestJournal == null) return false;
            if (QuestJournal.TryGetActiveDestinationPort(out hint))
                return true;
            string curPort = !string.IsNullOrEmpty(_boundTradeState?.ActiveVenue)
                ? _boundTradeState.ActiveVenue
                : (!string.IsNullOrEmpty(_boundTradeState?.AboardDockedPortHint)
                    ? _boundTradeState.AboardDockedPortHint
                    : SolarMap?.CurrentFrame?.Vantage?.Port);
            if (QuestJournal.TryGetNextGuidedOfferDestination(curPort, out hint))
                return true;
            if (QuestJournal.TryGetActiveSurfaceMiningStatus(out var mining))
            {
                if (!mining.MineDone) return false;
                var tracked = QuestJournal.GetTrackedActiveQuest();
                string retSlug = TacSimQuestJournal.InferStationPortFromRoomEntry(tracked?.NextRoomEntry);
                if (string.IsNullOrEmpty(retSlug)) retSlug = "ceres";
                string retLabel = string.Equals(retSlug, "stickney", StringComparison.OrdinalIgnoreCase)
                    ? "Stickney Yards"
                    : "Ceres Freeport";
                hint = new QuestDestinationHint(mining.QuestTitle, retSlug, retLabel);
                return true;
            }
            return false;
        }

        public bool ApplyQuestDestinationPort()
        {
            if (!TryResolveSailingQuestDestination(out var hint))
                return false;
            PickTripTo(hint.PortId);
            RefreshSailingQuestGuidance();
            return true;
        }
    }
}
