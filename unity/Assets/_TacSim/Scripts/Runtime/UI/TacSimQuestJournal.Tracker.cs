using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The card of the quest that stands at the right of the HUD.</summary>
    public sealed partial class TacSimQuestJournal
    {
        // Right-edge Collapsible HUD Quest Tracker Card (docked below TacticalMinimap)
        private GameObject _trackerRoot;
        private RectTransform _trackerRect;
        private GameObject _trackerBody;
        private Text _trackerHeaderText;
        private Text _trackerDetailText;
        private Text _trackerCollapseLbl;
        private Button _trackerActionBtn;
        private Text _trackerActionLbl;
        private Button _trackerNavBtn;
        private Button _trackerCycleBtn;
        private Button _trackerReadyBtn;
        private Text _trackerReadyLbl;
        private bool _trackerCollapsed;

        /// <summary>The height of the card. It has room for eleven lines.</summary>
        private const float TrackerHeight = 204f;
        /// <summary>How far down it begins: under the figures of the ship while the player walks, and under the minimap where that has the corner.</summary>
        private const float TrackerTopOnFoot = 124f, TrackerTopUnderMap = 354f;
        private float _trackerTop = TrackerTopOnFoot;

        private void BuildPinnedTrackerCard(Transform hudRoot)
        {
            _trackerRoot = CreatePanel(
                hudRoot,
                "PinnedObjectiveTracker",
                new Vector2(1f, 1f),
                new Vector2(1f, 1f),
                new Vector2(-232f, -_trackerTop - TrackerHeight),
                new Vector2(-16f, -_trackerTop),
                new Color(0.03f, 0.06f, 0.11f, 0.94f));
            _trackerRect = _trackerRoot.GetComponent<RectTransform>();

            var hdrBar = CreatePanel(_trackerRoot.transform, "TrackerHeader", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -28f), Vector2.zero, new Color(0.16f, 0.22f, 0.28f, 0.97f));
            _trackerHeaderText = CreateText(hdrBar.transform, "OBJECTIVE [J]", 10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.86f, 0.44f));
            _trackerHeaderText.resizeTextForBestFit = true;
            _trackerHeaderText.resizeTextMinSize = 8;
            _trackerHeaderText.resizeTextMaxSize = 10;
            SetRect(_trackerHeaderText.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 0f), new Vector2(-82f, 0f));

            _trackerCycleBtn = CreateSmallButton(hdrBar.transform, "▸", new Color(0.24f, 0.32f, 0.44f), () => CycleTrackedQuest(), out _);
            SetRect(_trackerCycleBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-78f, 3f), new Vector2(-56f, -3f));
            _trackerCycleBtn.gameObject.SetActive(false);

            var openBtn = CreateSmallButton(hdrBar.transform, "J", new Color(0.16f, 0.38f, 0.50f), () => SetOpen(true), out _);
            SetRect(openBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-52f, 3f), new Vector2(-30f, -3f));

            var colBtn = CreateSmallButton(hdrBar.transform, "—", new Color(0.16f, 0.26f, 0.38f), ToggleTrackerCollapsed, out _trackerCollapseLbl);
            SetRect(colBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-26f, 3f), new Vector2(-4f, -3f));

            _trackerBody = CreatePanel(_trackerRoot.transform, "TrackerBody", Vector2.zero, Vector2.one, new Vector2(0f, 0f), new Vector2(0f, -28f), Color.clear);
            _trackerDetailText = CreateText(_trackerBody.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.88f, 0.95f, 1f));
            _trackerDetailText.supportRichText = true;
            _trackerDetailText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _trackerDetailText.verticalOverflow = VerticalWrapMode.Truncate;
            SetRect(_trackerDetailText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 28f), new Vector2(-10f, -6f));

            _trackerReadyBtn = CreateSmallButton(_trackerBody.transform, "READY", new Color(0.16f, 0.46f, 0.30f), GoHandIn, out _trackerReadyLbl);
            SetRect(_trackerReadyBtn.GetComponent<RectTransform>(), new Vector2(0f, 1f), Vector2.one, new Vector2(6f, -34f), new Vector2(-6f, -4f));
            _trackerReadyBtn.gameObject.SetActive(false);

            _trackerActionBtn = CreateSmallButton(_trackerBody.transform, "DIALOG", new Color(0.56f, 0.40f, 0.12f), TriggerTrackerQuickAction, out _trackerActionLbl);
            SetRect(_trackerActionBtn.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(6f, 5f), new Vector2(102f, 24f));
            _trackerActionBtn.gameObject.SetActive(false);

            _trackerNavBtn = CreateSmallButton(_trackerBody.transform, "NAV", new Color(0.62f, 0.46f, 0.10f), () => TriggerTrackerWayfinder(), out _);
            SetRect(_trackerNavBtn.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(106f, 5f), new Vector2(148f, 24f));
            _trackerNavBtn.gameObject.SetActive(false);

            var unpinBtn = CreateSmallButton(_trackerBody.transform, "UNPIN", new Color(0.36f, 0.16f, 0.18f), ClearPinnedObjective, out _);
            SetRect(unpinBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-62f, 5f), new Vector2(-6f, 24f));

            _trackerRoot.SetActive(false);
        }

        public void TrackQuest(string questKey)
        {
            TrackByHand(questKey);
            _manualPinActive = false;
            SyncStructuredTrackerCard();
            OnQuestsPanelUpdated?.Invoke();
        }

        public string CycleTrackedQuest()
        {
            var stops = LatestPanel == null ? new List<string>() : LatestPanel.Active.Select(quest => quest.Key).ToList();
            if (_tourStepWaits) stops.Add(string.Empty);
            if (stops.Count == 0)
            {
                TrackByHand(string.Empty);
                return string.Empty;
            }
            TrackByHand(stops[(Math.Max(0, stops.IndexOf(TrackedQuestKey)) + 1) % stops.Count]);
            _manualPinActive = false;
            SyncStructuredTrackerCard();
            OnQuestsPanelUpdated?.Invoke();
            return TrackedQuestKey;
        }

        public void PinActiveQuestSummary()
        {
            string title;
            string detail;
            if (LatestPanel != null && LatestPanel.Active.Count > 0)
            {
                var q = LatestPanel.Active[0];
                title = q.Title;
                detail = q.NextStep;
            }
            else
            {
                title = $"Check {QuestsTitle}";
                detail = "Open [J] or run +quest for live objectives.";
            }
            PinObjective(QuestsTitle, title, detail);
        }

        public void PinObjective(string category, string title, string detail)
        {
            _manualPinActive = true;
            PinnedCategory = (category ?? "OBJECTIVE").Trim().ToUpperInvariant();
            PinnedTitle = (title ?? string.Empty).Trim();
            PinnedDetail = (detail ?? string.Empty).Trim();
            if (_trackerHeaderText != null)
                _trackerHeaderText.text = string.IsNullOrEmpty(PinnedCategory) ? "OBJECTIVE [J]" : PinnedCategory;
            if (_trackerDetailText != null)
            {
                _trackerDetailText.text = $"<b><color=#66EEFF>{MushProtocol.EscapeUnityRichText(PinnedTitle)}</color></b>\n{MushProtocol.EscapeUnityRichText(PinnedDetail)}";
            }
            if (_trackerActionBtn != null) _trackerActionBtn.gameObject.SetActive(false);
            if (_trackerNavBtn != null) _trackerNavBtn.gameObject.SetActive(false);
        }

        public void ClearPinnedObjective()
        {
            _manualPinActive = false;
            TrackedQuestKey = string.Empty;
            PinnedCategory = string.Empty;
            PinnedTitle = string.Empty;
            PinnedDetail = string.Empty;
            if (_trackerNavBtn != null) _trackerNavBtn.gameObject.SetActive(false);
            if (_trackerRoot != null)
                _trackerRoot.SetActive(false);
        }

        public void ToggleTrackerCollapsed()
        {
            _trackerCollapsed = !_trackerCollapsed;
            if (_trackerBody != null) _trackerBody.SetActive(!_trackerCollapsed);
            if (_trackerCollapseLbl != null) _trackerCollapseLbl.text = _trackerCollapsed ? "+" : "—";
            PlaceTracker();
        }

        private void PlaceTracker()
        {
            if (_trackerRect == null) return;
            _trackerRect.offsetMin = new Vector2(-232f, -_trackerTop - (_trackerCollapsed ? 28f : TrackerHeight));
            _trackerRect.offsetMax = new Vector2(-16f, -_trackerTop);
        }

        public void SyncTrackerVisibility(TacSimActiveStage stage, bool rightCornerBusy)
        {
            if (_trackerRoot == null) return;
            float top = stage == TacSimActiveStage.StationWalk || stage == TacSimActiveStage.ShipInteriorWalk ? TrackerTopOnFoot : TrackerTopUnderMap;
            if (top != _trackerTop)
            {
                _trackerTop = top;
                PlaceTracker();
            }
            bool show = HasPinnedObjective &&
                        !rightCornerBusy &&
                        stage != TacSimActiveStage.SimulatorArena;
            if (_trackerRoot.activeSelf != show)
                _trackerRoot.SetActive(show);
        }

        private string _trackerRouteRoomName = string.Empty;
        private string _trackerRouteCommand = string.Empty;
        private int _trackerRouteHops;

        public string TrackerDetailSnapshot => _trackerDetailText != null ? _trackerDetailText.text : string.Empty;
        public string TrackerActionLabelSnapshot => _trackerActionLbl != null ? _trackerActionLbl.text : string.Empty;
        public string TrackerRouteRoomName => _trackerRouteRoomName;
        public string TrackerRouteCommand => _trackerRouteCommand;
        public int TrackerRouteHops => _trackerRouteHops;

        public void SetTrackerRouteBreadcrumb(string nextRoomName, string command, int hops)
        {
            string normName = hops > 0 && !string.IsNullOrWhiteSpace(nextRoomName) && !string.IsNullOrWhiteSpace(command)
                ? nextRoomName.Trim()
                : string.Empty;
            string normCmd = !string.IsNullOrEmpty(normName) ? command.Trim() : string.Empty;
            int normHops = !string.IsNullOrEmpty(normName) ? hops : 0;
            if (string.Equals(_trackerRouteRoomName, normName, StringComparison.Ordinal) &&
                string.Equals(_trackerRouteCommand, normCmd, StringComparison.Ordinal) &&
                _trackerRouteHops == normHops)
                return;

            _trackerRouteRoomName = normName;
            _trackerRouteCommand = normCmd;
            _trackerRouteHops = normHops;
            SyncStructuredTrackerCard();
        }

        private static string FormatTrackerRouteText(string roomName, string command, int hops)
        {
            if (string.Equals(command, "+ship/board", StringComparison.OrdinalIgnoreCase))
                return "+ship/board (Board Ship)";
            if (string.Equals(command, "+ship/leave", StringComparison.OrdinalIgnoreCase))
                return "+ship/leave (Cycle Ashore)";
            if (string.Equals(command, "+tv/bay in", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(command, "+tv/bay", StringComparison.OrdinalIgnoreCase))
                return $"{command} (Vehicle Bay)";
            return $"-> {roomName} ({RoomsAway(hops)})";
        }

        /// <summary>How far a room is, in words: "1 room" or "3 rooms".</summary>
        internal static string RoomsAway(int hops) => hops == 1 ? "1 room" : $"{hops} rooms";

        private static string FormatTrackerRouteButtonLabel(string command, int hops)
        {
            if (string.Equals(command, "+ship/board", StringComparison.OrdinalIgnoreCase))
                return "BOARD SHIP";
            if (string.Equals(command, "+ship/leave", StringComparison.OrdinalIgnoreCase))
                return "ASHORE";
            if (string.Equals(command, "+tv/bay in", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(command, "+tv/bay", StringComparison.OrdinalIgnoreCase))
                return "VEHICLE BAY";
            return $"WALK ({RoomsAway(hops)})";
        }

        private static bool IsRecoverRigFirst(string holdSummary)
            => !string.IsNullOrEmpty(holdSummary) &&
               holdSummary.IndexOf("[RECOVER RIG FIRST]", StringComparison.OrdinalIgnoreCase) >= 0;

        private static string HoldReadinessColorHex(string holdSummary, bool holdReady)
        {
            if (holdReady) return "#55EE99";
            if (IsRecoverRigFirst(holdSummary)) return "#FF7766";
            return "#FFDD44";
        }

        private string FormatLiveShipHoldTelemetryLine()
        {
            if (_boundTradeState == null || string.IsNullOrEmpty(_boundTradeState.ShipHullId))
                return string.Empty;
            int cargoT = Mathf.Max(0, _boundTradeState.HoldMassTonnes);
            int tankT = Mathf.Max(0, _boundTradeState.TankTonnes);
            int provD = Mathf.Max(0, _boundTradeState.StoresCrewDays);
            return $"Ship Hold: {cargoT}t cargo | {tankT}t propellant | {provD}d provisions";
        }

        /// <summary>What to do now at the works, under the open step that asks for it.</summary>
        private void AppendWorksLine(StringBuilder sb, MushActiveQuest quest, MushQuestCheckpoint step)
        {
            string words = step == NextStepOf(quest) ? WorksWords(step) : string.Empty;
            if (words.Length > 0) sb.Append($"<color=#FFDD44>  Next: {MushProtocol.EscapeUnityRichText(words)}</color>\n");
        }

        /// <summary>The card cuts off what does not fit, so this stands at its top.</summary>
        private void AppendOffersHere(StringBuilder sb)
        {
            int offers = LatestPanel.Available.Count;
            if (offers > 0) sb.Append($"<color=#FFDD44><b>[!] {offers} {(offers == 1 ? "offer" : "offers")} here</b></color>\n");
        }

        /// <summary>The quests besides the tracked one that can be turned in to a person in this room.</summary>
        private void AppendReadyHere(StringBuilder sb, MushActiveQuest tracked)
        {
            var ready = LatestPanel.Active.FindAll(quest => quest != tracked && quest.CanFinishNow && !QuestNeedsRigRecovery(quest));
            if (ready.Count == 0) return;
            string words = ready.Count == 1 ? $"Ready here: {MushProtocol.EscapeUnityRichText(ready[0].Title)}" : $"{ready.Count} ready to turn in here";
            sb.Append($"<color=#55EE99><b>[?] {words}</b></color>\n");
        }

        /// <summary>
        /// The quests besides the tracked one that wait for a person in another room, the steps of the tour first. A quest that is
        /// done is never out of sight.
        /// </summary>
        private List<MushActiveQuest> ReadyElsewhere()
        {
            var tracked = GetTrackedActiveQuest();
            return LatestPanel.Active.Where(quest => quest != tracked && !quest.CanFinishNow && !QuestNeedsRigRecovery(quest) &&
                    (quest.ReadyToFinish || (quest.Checkpoints.Count > 0 && NextStepOf(quest) == null)))
                .OrderBy(quest => IsOfTour(quest.Category, quest.Key) ? 0 : 1).ToList();
        }

        /// <summary>The line over the card that names such a quest. The card's text begins below it.</summary>
        private void SyncReadyLine()
        {
            if (_trackerReadyBtn == null) return;
            var ready = ReadyElsewhere();
            _trackerReadyBtn.gameObject.SetActive(ready.Count > 0);
            _trackerDetailText.rectTransform.offsetMax = new Vector2(-10f, ready.Count > 0 ? -38f : -6f);
            if (ready.Count > 0)
                _trackerReadyLbl.text = $"Ready to hand in: {ready[0].Title} ({ready[0].TurnInName}){(ready.Count > 1 ? $" and {ready.Count - 1} more" : string.Empty)}";
        }

        /// <summary>The player takes up the quest that waits to be handed in, and the way leads to who takes it.</summary>
        private void GoHandIn()
        {
            var ready = ReadyElsewhere();
            if (ready.Count == 0) return;
            TrackQuest(ready[0].Key);
            TriggerTrackerWayfinder();
        }

        /// <summary>The offer in this room that the tracker shows without a quest to track. The next step of the tour comes before any other.</summary>
        private MushAvailableQuest GetOfferToTrack()
        {
            var offer = GetPrioritizedAvailableOffer(LatestPanel);
            return offer != null && !IsOfTour(offer.Category, offer.Key) && TryGetNextGuidedOffer(out _) ? null : offer;
        }

        private void SyncStructuredTrackerCard()
        {
            _countsDown = false;
            if (LatestPanel == null) return;
            SyncReadyLine();
            if (_manualPinActive) return;
            bool hasTour = TryGetGuidedTourProgress(out int tourDone, out int tourTotal, out _, out bool tourAllDone);
            var active = GetTrackedActiveQuest();
            if (_trackerCycleBtn != null) _trackerCycleBtn.gameObject.SetActive(HasOtherToTrack);
            if (active != null)
            {
                int done = 0;
                var sb = new StringBuilder(192);
                string inTheWay = OpenStepIsBlockedBy(active);
                string works = WorksWords(NextStepOf(active));
                string nextStep = inTheWay.Length > 0 ? inTheWay
                    : works.Length > 0 ? works
                    : IsSaleSettling(active) ? TacSimQuestProgress.Count(OpenSteps(active).First(TacSimQuestProgress.IsSaleSettling))
                    : active.NextStep;
                AppendOffersHere(sb);
                for (int i = 0; i < active.Checkpoints.Count; i++)
                {
                    var cp = active.Checkpoints[i];
                    if (cp.Checked) done++;
                    bool hasLiveBadge = TryGetCheckpointLiveBadge(cp, out string liveBadge, out string liveCol);
                    string sym = cp.Checked ? "<color=#55EE99>[✓]</color>" : (cp.LiveReady ? "<color=#FFDD55>[◆]</color>" : "<color=#99BBCC>[ ]</color>");
                    sb.Append(sym).Append(' ').Append(MushProtocol.EscapeUnityRichText(cp.Title));
                    if (hasLiveBadge)
                        sb.Append(" <color=").Append(liveCol).Append("><b>").Append(MushProtocol.EscapeUnityRichText(liveBadge)).Append("</b></color>");
                    sb.Append('\n');
                }
                // The card cuts off what does not fit, so the next step comes before the lines about the ship.
                if (!string.IsNullOrEmpty(nextStep))
                    sb.Append("<color=#77DDFF>Next:</color> ").Append(MushProtocol.EscapeUnityRichText(nextStep)).Append('\n');
                bool onPad = TryGetPadAct(active, out var padAct);
                _countsDown = (onPad && padAct.Step == TacSimPadStep.Wait) || NextStepOf(active)?.Progress?.Stage == "working";
                if (onPad && padAct.Words.Length > 0)
                    sb.Append("<color=#FFDD44>").Append(MushProtocol.EscapeUnityRichText(padAct.Words)).Append("</color>\n");
                bool needsRigRecovery = false;
                bool hasPreflight = TryGetQuestPreflightReadinessSummary(active, out string pfSummary, out _);
                bool cargoMissing = hasPreflight && pfSummary.StartsWith(CargoMissing, StringComparison.Ordinal);
                // The card is narrow: here the line ends with what is missing, and it says the same as that of the hold.
                if (cargoMissing) pfSummary = pfSummary.Substring(0, pfSummary.IndexOf(" → ", StringComparison.Ordinal));
                if (TryGetQuestHoldReadinessSummary(active, out string holdSummary, out bool holdReady) && (!cargoMissing || IsRecoverRigFirst(holdSummary)))
                {
                    needsRigRecovery = IsRecoverRigFirst(holdSummary);
                    string holdHex = HoldReadinessColorHex(holdSummary, holdReady);
                    sb.Append("<color=").Append(holdHex).Append('>')
                      .Append(MushProtocol.EscapeUnityRichText(holdSummary))
                      .Append("</color>\n");
                }
                if (!needsRigRecovery && hasPreflight)
                {
                    string pfHex = PreflightColorHex(pfSummary);
                    sb.Append("<color=").Append(pfHex).Append('>')
                      .Append(MushProtocol.EscapeUnityRichText(pfSummary))
                      .Append("</color>\n");
                }
                if (((!active.CanFinishNow && !active.ReadyToFinish) || needsRigRecovery) &&
                    TryGetSurfaceMiningStatusForQuest(active, out var trkMining) &&
                    !onPad &&
                    !IsMiningOreStowed(trkMining))
                {
                    sb.Append("<color=#77DDFF>")
                      .Append(MushProtocol.EscapeUnityRichText(trkMining.FormatPrepHintLine()))
                      .Append("</color>\n");
                }
                bool showTrackerRoute = !string.IsNullOrEmpty(_trackerRouteRoomName) &&
                    _trackerRouteHops > 0 &&
                    !IsTrackerRouteSuppressed(_trackerRouteCommand);
                string activeRouteCmd = showTrackerRoute ? _trackerRouteCommand : string.Empty;
                if (((!active.CanFinishNow && !active.CanCheckNow) || needsRigRecovery) && showTrackerRoute)
                {
                    string routeCol = needsRigRecovery ? "#FF7766" : "#FFDD44";
                    sb.Append("<color=").Append(routeCol).Append(">Route:</color> ")
                      .Append(MushProtocol.EscapeUnityRichText(FormatTrackerRouteText(_trackerRouteRoomName, _trackerRouteCommand, _trackerRouteHops)))
                      .Append('\n');
                }
                AppendReadyHere(sb, active);

                string multiPrefix = string.Empty;
                if (LatestPanel.Active.Count > 1)
                {
                    int activeIdx = 0;
                    for (int i = 0; i < LatestPanel.Active.Count; i++)
                    {
                        if (LatestPanel.Active[i].Key == active.Key) { activeIdx = i; break; }
                    }
                    multiPrefix = $"[{activeIdx + 1}/{LatestPanel.Active.Count}] ";
                }
                int activeStepNo = GuidedStepNumber(active.Key);
                string tourSuffix = hasTour && activeStepNo > 0 ? $" · TOUR {tourDone}/{tourTotal}" : string.Empty;
                string activeStepSuffix = StepSuffix(activeStepNo);
                PinnedCategory = $"QUEST ({done}/{active.Checkpoints.Count}){tourSuffix} [J]";
                PinnedTitle = active.Title;
                PinnedDetail = nextStep;
                if (_trackerHeaderText != null) _trackerHeaderText.text = PinnedCategory;
                if (_trackerDetailText != null)
                {
                    _trackerDetailText.text = $"<b><color=#FFDF77>{multiPrefix}{MushProtocol.EscapeUnityRichText(active.Title)}{activeStepSuffix}</color></b>\n{sb.ToString().TrimEnd()}";
                }
                if (_trackerActionBtn != null)
                {
                    _trackerActionBtn.gameObject.SetActive(true);
                    if (_trackerActionLbl != null)
                    {
                        if (onPad && (needsRigRecovery || !(active.CanFinishNow || active.CanCheckNow)))
                            _trackerActionLbl.text = padAct.Command.Length == 0 ? "OPEN DIALOG"
                                : padAct.AtHelm && activeRouteCmd.Length > 0 ? FormatTrackerRouteButtonLabel(activeRouteCmd, _trackerRouteHops)
                                : padAct.Label.ToUpperInvariant();
                        else if (needsRigRecovery)
                        {
                            _trackerActionLbl.text = !string.IsNullOrEmpty(activeRouteCmd)
                                ? FormatTrackerRouteButtonLabel(activeRouteCmd, _trackerRouteHops)
                                : "RECOVER RIG [!]";
                        }
                        else if (active.CanFinishNow) _trackerActionLbl.text = "COMPLETE [?]";
                        else if (active.CanCheckNow)
                            _trackerActionLbl.text = active.TurnInHere ? "VERIFY & TURN IN" : "VERIFY OBJECTIVE";
                        else if (DeskHere(active, out string deskLabel, out _)) _trackerActionLbl.text = deskLabel;
                        else if (!string.IsNullOrEmpty(activeRouteCmd))
                            _trackerActionLbl.text = FormatTrackerRouteButtonLabel(activeRouteCmd, _trackerRouteHops);
                        else if (WayOf(active).Length > 0) _trackerActionLbl.text = "WAYFINDER";
                        else _trackerActionLbl.text = "OPEN DIALOG";
                    }
                }
                if (_trackerNavBtn != null)
                {
                    _trackerNavBtn.gameObject.SetActive(!string.IsNullOrEmpty(ResolveObjectiveRoomEntry(active)));
                }
                return;
            }

            var topOffer = GetOfferToTrack();
            if (topOffer != null)
            {
                int extraOffers = Mathf.Max(0, LatestPanel.Available.Count - 1);
                string extraSuffix = extraOffers > 0 ? $" (+{extraOffers} more)" : string.Empty;
                int offerStepNo = GuidedStepNumber(topOffer.Key);
                string tourSuffix = hasTour && offerStepNo > 0 ? $" · TOUR {tourDone}/{tourTotal}" : string.Empty;
                string offerStepSuffix = StepSuffix(offerStepNo);
                bool isGuided = string.Equals(topOffer.Category, "guided", StringComparison.OrdinalIgnoreCase) || offerStepNo > 0;
                PinnedCategory = $"QUEST AVAILABLE [!]{tourSuffix}";
                PinnedTitle = topOffer.Title;
                PinnedDetail = $"Speak with {topOffer.GiverName}";
                if (_trackerHeaderText != null) _trackerHeaderText.text = PinnedCategory;
                if (_trackerDetailText != null)
                {
                    string kindWord = isGuided ? "guided" : "optional";
                    var sb = new StringBuilder(160);
                    sb.Append($"<b><color=#FFDD44>[!] {MushProtocol.EscapeUnityRichText(topOffer.Title)}{extraSuffix}{offerStepSuffix}</color></b>\n");
                    AppendReadyHere(sb, null);
                    sb.Append($"{MushProtocol.EscapeUnityRichText(topOffer.GiverName)} has a {kindWord} quest.");
                    _trackerDetailText.text = sb.ToString();
                }
                if (_trackerActionBtn != null)
                {
                    _trackerActionBtn.gameObject.SetActive(true);
                    if (_trackerActionLbl != null)
                        _trackerActionLbl.text = !string.IsNullOrEmpty(topOffer.AcceptCmd) ? "ACCEPT [!]" : "OPEN DIALOG";
                }
                if (_trackerNavBtn != null) _trackerNavBtn.gameObject.SetActive(false);
                return;
            }

            if (TryGetNextGuidedOffer(out var nextOffer))
            {
                string tourSuffix = hasTour ? $" · TOUR {tourDone}/{tourTotal}" : string.Empty;
                string curPort = _boundTradeState != null
                    ? (!string.IsNullOrEmpty(_boundTradeState.ActiveVenue)
                        ? _boundTradeState.ActiveVenue
                        : _boundTradeState.AboardDockedPortHint)
                    : string.Empty;
                QuestDestinationHint sailDest = default;
                bool hasSailDest = !IsAboardSailBlocked &&
                    !string.IsNullOrEmpty(curPort) &&
                    TryGetNextGuidedOfferDestination(curPort, out sailDest);
                bool showNextRoute = !string.IsNullOrEmpty(_trackerRouteRoomName) &&
                    _trackerRouteHops > 0 &&
                    !IsTrackerRouteSuppressed(_trackerRouteCommand);
                string nextRouteCmd = showNextRoute ? _trackerRouteCommand : string.Empty;
                PinnedCategory = $"NEXT GUIDED ({StepOf(nextOffer.Step)}) [!]{tourSuffix}";
                PinnedTitle = nextOffer.ShortLabel;
                PinnedDetail = $"Speak with {nextOffer.GiverLabel} ({nextOffer.GiverRoomName})";
                if (_trackerHeaderText != null) _trackerHeaderText.text = PinnedCategory;
                if (_trackerDetailText != null)
                {
                    var sb = new StringBuilder(160);
                    sb.Append($"<b><color=#FFDD44>[!] {MushProtocol.EscapeUnityRichText(nextOffer.ShortLabel)}</color></b>\n");
                    AppendReadyHere(sb, null);
                    AppendOffersHere(sb);
                    sb.Append($"<color=#77DDFF>Speak:</color> {MushProtocol.EscapeUnityRichText(nextOffer.GiverLabel)} ({MushProtocol.EscapeUnityRichText(nextOffer.GiverRoomName)})");
                    if (showNextRoute)
                    {
                        sb.Append($"\n<color=#FFDD44>Route:</color> {MushProtocol.EscapeUnityRichText(FormatTrackerRouteText(_trackerRouteRoomName, _trackerRouteCommand, _trackerRouteHops))}");
                    }
                    if (hasSailDest)
                    {
                        sb.Append($"\n<color=#77DDFF>Sail:</color> +ship/plan {MushProtocol.EscapeUnityRichText(sailDest.PortId)} ({MushProtocol.EscapeUnityRichText(sailDest.PortLabel)})");
                    }
                    _trackerDetailText.text = sb.ToString();
                }
                if (_trackerActionBtn != null)
                {
                    _trackerActionBtn.gameObject.SetActive(true);
                    if (_trackerActionLbl != null)
                    {
                        if (!string.IsNullOrEmpty(nextRouteCmd))
                            _trackerActionLbl.text = FormatTrackerRouteButtonLabel(nextRouteCmd, _trackerRouteHops);
                        else if (hasSailDest)
                            _trackerActionLbl.text = $"SAIL {sailDest.PortId.ToUpperInvariant()}";
                        else
                            _trackerActionLbl.text = "WAYFINDER";
                    }
                }
                if (_trackerNavBtn != null) _trackerNavBtn.gameObject.SetActive(!string.IsNullOrEmpty(nextOffer.GiverRoomEntry));
                return;
            }

            if (hasTour && tourAllDone)
            {
                PinnedCategory = $"CORRIDOR CAPTAIN ({tourDone}/{tourTotal}) [J]";
                PinnedTitle = "Guided Tour Complete";
                PinnedDetail = $"{tourDone}/{tourTotal} Guided Quests Completed";
                if (_trackerHeaderText != null) _trackerHeaderText.text = PinnedCategory;
                if (_trackerDetailText != null)
                {
                    _trackerDetailText.text = $"<b><color=#55EE99>★ CORRIDOR CAPTAIN</color></b>\nGuided Tour Complete ({tourDone}/{tourTotal}).\n<color=#77DDFF>Jobs Board:</color> +market/jobs";
                }
                if (_trackerActionBtn != null)
                {
                    _trackerActionBtn.gameObject.SetActive(true);
                    if (_trackerActionLbl != null) _trackerActionLbl.text = "LOG [J]";
                }
                if (_trackerNavBtn != null) _trackerNavBtn.gameObject.SetActive(false);
                return;
            }

            PinnedCategory = string.Empty;
            PinnedTitle = string.Empty;
            PinnedDetail = string.Empty;
            if (_trackerActionBtn != null) _trackerActionBtn.gameObject.SetActive(false);
            if (_trackerNavBtn != null) _trackerNavBtn.gameObject.SetActive(false);
        }

        public string ResolveObjectiveRoomEntry(MushActiveQuest active)
        {
            if (active == null || IsSaleSettling(active)) return string.Empty;
            if (!active.ReadyToFinish && !active.CanFinishNow &&
                TryGetStowageObjectiveRoom(active, out string clearRoom))
            {
                return clearRoom;
            }
            if (!string.IsNullOrEmpty(active.NextRoomEntry))
                return WayOf(active);
            for (int i = 0; i < active.Checkpoints.Count; i++)
            {
                if (!active.Checkpoints[i].Checked && !string.IsNullOrEmpty(active.Checkpoints[i].RoomEntry))
                    return active.Checkpoints[i].RoomEntry;
            }
            return string.Empty;
        }

        public bool TriggerTrackerWayfinder()
        {
            var active = GetTrackedActiveQuest();
            string roomEntry = ResolveObjectiveRoomEntry(active);
            if (string.IsNullOrEmpty(roomEntry) && TryGetNextGuidedOffer(out var nextOffer))
                roomEntry = nextOffer.GiverRoomEntry;
            if (string.IsNullOrEmpty(roomEntry)) return false;
            OnWayfinderRoomRequested?.Invoke(roomEntry);
            return true;
        }

        public bool TriggerWayfinderToRoom(string roomEntry)
        {
            if (string.IsNullOrWhiteSpace(roomEntry))
                return TriggerTrackerWayfinder();
            OnWayfinderRoomRequested?.Invoke(roomEntry.Trim());
            return true;
        }

        public void TriggerTrackerQuickAction()
        {
            if (LatestPanel == null) return;
            var active = GetTrackedActiveQuest();
            if (active != null)
            {
                bool needsRigRecovery = QuestNeedsRigRecovery(active);
                if (TryGetPadAct(active, out var padAct) && (needsRigRecovery || !(active.CanFinishNow || active.CanCheckNow)))
                {
                    if (padAct.Command.Length == 0) OpenQuestDialogByKey(active.Key);
                    else OnCommandRequested?.Invoke(padAct.AtHelm && !IsTrackerRouteSuppressed(_trackerRouteCommand) ? _trackerRouteCommand : padAct.Command);
                    return;
                }
                if (needsRigRecovery)
                {
                    if (!string.IsNullOrEmpty(_trackerRouteCommand))
                        OnCommandRequested?.Invoke(_trackerRouteCommand);
                    else
                        OnCommandRequested?.Invoke(TacSimRecoverRig.Command);
                    return;
                }
                if (active.CanFinishNow && !string.IsNullOrEmpty(active.FinishCmd))
                {
                    ChainAfter(active, active.TurnInId);
                    OnCommandRequested?.Invoke(active.FinishCmd);
                    return;
                }
                if (active.CanCheckNow && !string.IsNullOrEmpty(active.CheckCmd))
                {
                    _pendingAutoFinishQuestKey = active.Key ?? string.Empty;
                    _pendingAutoFinishStepsRemaining = 4;
                    _pendingChainNpcId = active.TurnInId ?? string.Empty;
                    _pendingChainCompletedQuestKey = string.Empty;
                    OnCommandRequested?.Invoke(active.CheckCmd);
                    return;
                }
                if (DeskHere(active, out _, out string deskCommand))
                {
                    OnCommandRequested?.Invoke(deskCommand);
                    return;
                }
                if (!IsTrackerRouteSuppressed(_trackerRouteCommand))
                {
                    OnCommandRequested?.Invoke(_trackerRouteCommand);
                    return;
                }
                if (WayOf(active).Length > 0)
                {
                    OnWayfinderRoomRequested?.Invoke(WayOf(active));
                    return;
                }
                OpenQuestDialogByKey(active.Key);
                return;
            }
            var topOffer = GetOfferToTrack();
            if (topOffer != null)
            {
                if (!string.IsNullOrEmpty(topOffer.AcceptCmd))
                {
                    _manualPinActive = false;
                    OnCommandRequested?.Invoke(topOffer.AcceptCmd);
                    return;
                }
                OpenNpcQuestDialog(topOffer.GiverId);
                return;
            }
            if (TryGetNextGuidedOffer(out var nextOffer))
            {
                if (!IsTrackerRouteSuppressed(_trackerRouteCommand))
                {
                    OnCommandRequested?.Invoke(_trackerRouteCommand);
                    return;
                }
                string curPort = _boundTradeState != null
                    ? (!string.IsNullOrEmpty(_boundTradeState.ActiveVenue)
                        ? _boundTradeState.ActiveVenue
                        : _boundTradeState.AboardDockedPortHint)
                    : string.Empty;
                if (!IsAboardSailBlocked &&
                    !string.IsNullOrEmpty(curPort) &&
                    TryGetNextGuidedOfferDestination(curPort, out var sailDest))
                {
                    OnCommandRequested?.Invoke(TacSimPassages.Command(_boundTradeState, "+ship/plan", sailDest.PortId));
                    return;
                }
                if (!string.IsNullOrEmpty(nextOffer.GiverRoomEntry))
                {
                    OnWayfinderRoomRequested?.Invoke(nextOffer.GiverRoomEntry);
                    return;
                }
            }
            if (TryGetGuidedTourProgress(out _, out _, out _, out bool allDone) && allDone)
            {
                ActiveQuestSubTab = "completed";
                SetOpen(true);
            }
        }
    }
}
