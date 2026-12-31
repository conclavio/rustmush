using System;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>What the old chart says of the quest: the two buttons over the sky, the words on top of the card, and which place is the quest's.</summary>
    public sealed partial class TacSimSolarSystemMap
    {
        /// <summary>What the quest says of the chart, with all news read.</summary>
        private OldQuest QuestNow
        {
            get
            {
                Read(TacSimChartTab.Places);
                return _oldQuest;
            }
        }
        private sealed class OldQuest
        {
            public string PortId = string.Empty, PortLabel = string.Empty, MiningBody = string.Empty;
            public bool HighlightsGround, IsArrived;
        }
        private OldQuest _oldQuest = new OldQuest();
        public string QuestDestinationPortId => QuestNow.PortId;
        public string QuestDestinationPortLabel => QuestNow.PortLabel;
        public string QuestMiningBodyId => QuestNow.MiningBody;
        public string QuestFocusButtonLabelSnapshot => OldWords(TacSimChartTab.Places, _questFocusBtnLbl);
        public bool GroundChartQuestHighlighted => QuestNow.HighlightsGround;
        public string GroundChartButtonLabel => OldWords(TacSimChartTab.Places, _groundBtnLbl);
        public bool IsArrivedAtQuestDestination => QuestNow.IsArrived;

        private Button _groundBtn;
        private Image _groundBtnImg;
        private Text _groundBtnLbl;
        private Button _questFocusBtn;
        private Text _questFocusBtnLbl;
        private bool _needsRigRecovery;
        private bool _oreHoldReady;

        private void BuildOldQuickBar(Transform pane)
        {
            // Dedicated quick-jump row so longer quest/ground labels (`GROUND [G]: CARBON`, `QUEST [4/8]: AHUNA`) never wrap or clip.
            var quickBar = MakeOldRow(pane, "OrreryQuickBar", 0.95f, 1f);

            _groundBtn = CreateButton(quickBar.transform, "GROUND [G]", new Color(0.14f, 0.44f, 0.38f), () => OpenGroundChart(null, null));
            _groundBtnImg = _groundBtn.GetComponent<Image>();
            _groundBtnLbl = _groundBtn.GetComponentInChildren<Text>();
            _questFocusBtn = CreateButton(quickBar.transform, "QUEST", new Color(0.56f, 0.40f, 0.10f), () => FocusQuestDestinationPort());
            _questFocusBtnLbl = _questFocusBtn.GetComponentInChildren<Text>();
            _questFocusBtn.gameObject.SetActive(false);
        }

        private bool ComputeArrivedAtQuestDestination(QuestDestinationHint hint)
        {
            if (CurrentFrame?.Vantage == null || string.IsNullOrWhiteSpace(CurrentFrame.Vantage.Port))
                return false;
            if (_needsRigRecovery || IsAshoreBlocked())
                return false;
            var tracked = _questJournal?.GetTrackedActiveQuest();
            if (_questJournal != null &&
                _questJournal.TryGetActiveSurfaceMiningStatus(out _) &&
                (tracked == null || (!tracked.CanFinishNow && !tracked.ReadyToFinish)))
            {
                return false;
            }
            string rawPort = CurrentFrame.Vantage.Port.Trim().ToLowerInvariant();
            string pid = (hint.PortId ?? string.Empty).ToLowerInvariant();
            string plbl = (hint.PortLabel ?? string.Empty).ToLowerInvariant();
            return (!string.IsNullOrEmpty(pid) && (rawPort == pid || rawPort.Contains(pid, StringComparison.Ordinal))) ||
                   (!string.IsNullOrEmpty(plbl) && (rawPort == plbl || rawPort.Contains(plbl, StringComparison.Ordinal)));
        }

        private bool TryResolveQuestDestinationHint(out QuestDestinationHint hint)
        {
            var found = TacSimChartGoal.HintOf(_questJournal, CurrentFrame);
            hint = found ?? default;
            return found != null;
        }

        private void DrawOldQuest()
        {
            _oldQuest = new OldQuest();
            var tracked = _questJournal?.GetTrackedActiveQuest();
            int stepNo = TacSimQuestJournal.GuidedStepNumber(tracked?.Key);
            string holdSummary = string.Empty;
            bool hasHoldSummary = _questJournal != null && tracked != null &&
                _questJournal.TryGetQuestHoldReadinessSummary(tracked, out holdSummary, out _);
            _needsRigRecovery = hasHoldSummary && holdSummary.StartsWith("[RECOVER RIG FIRST]", StringComparison.Ordinal);
            _oreHoldReady = hasHoldSummary && holdSummary.StartsWith("[ORE HOLD READY]", StringComparison.Ordinal);

            if (TryResolveQuestDestinationHint(out var hint))
            {
                _oldQuest.PortId = hint.PortId;
                _oldQuest.PortLabel = hint.PortLabel;
                _oldQuest.IsArrived = ComputeArrivedAtQuestDestination(hint);
                if (_questFocusBtn != null)
                {
                    _questFocusBtn.gameObject.SetActive(true);
                    var qImg = _questFocusBtn.GetComponent<Image>();
                    if (qImg != null)
                    {
                        qImg.color = _needsRigRecovery
                            ? new Color(0.68f, 0.22f, 0.20f)
                            : ((_oldQuest.IsArrived || _oreHoldReady)
                                ? new Color(0.14f, 0.52f, 0.34f)
                                : new Color(0.56f, 0.40f, 0.10f));
                    }
                }
                if (_questFocusBtnLbl != null)
                {
                    if (_needsRigRecovery)
                    {
                        _questFocusBtnLbl.text = stepNo > 0 ? $"RECOVER RIG [{TacSimQuestJournal.StepOf(stepNo)}]" : "RECOVER RIG";
                    }
                    else
                    {
                        string prefix = _oldQuest.IsArrived
                            ? "ARRIVED"
                            : (_oreHoldReady ? "RETURN" : "QUEST");
                        _questFocusBtnLbl.text = stepNo > 0
                            ? $"{prefix} [{TacSimQuestJournal.StepOf(stepNo)}]: {hint.PortId.ToUpperInvariant()}"
                            : $"{prefix}: {hint.PortId.ToUpperInvariant()}";
                    }
                }
            }
            else
            {
                if (_questFocusBtn != null) _questFocusBtn.gameObject.SetActive(false);
            }

            QuestSurfaceMiningStatus qm = default;
            bool hasMining = _questJournal != null && _questJournal.TryGetActiveSurfaceMiningStatus(out qm) && !qm.MineDone;
            _oldQuest.HighlightsGround = hasMining;
            _oldQuest.MiningBody = hasMining
                ? (TacSimQuestJournal.InferStationPortFromRoomEntry(tracked?.NextRoomEntry) ?? "ceres")
                : string.Empty;
            if (_groundBtnImg != null)
                _groundBtnImg.color = hasMining ? new Color(0.62f, 0.44f, 0.12f) : new Color(0.14f, 0.44f, 0.38f);
            if (_groundBtnLbl != null)
                _groundBtnLbl.text = hasMining ? $"GROUND [G]: {qm.RecommendedFamily.ToUpperInvariant()}" : "GROUND [G]";
        }

        public bool FocusQuestDestinationPort()
        {
            if (_needsRigRecovery)
            {
                Send(TacSimRecoverRig.Command);
                return true;
            }
            if (!TryResolveQuestDestinationHint(out var hint))
                return false;
            FocusPort(hint.PortId);
            return true;
        }

        private bool IsQuestDestinationRoute(SolarChartRoute route)
        {
            return route != null &&
                   !string.IsNullOrEmpty(_oldQuest.PortId) &&
                   (string.Equals(route.To, _oldQuest.PortId, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(route.Venue, _oldQuest.PortId, StringComparison.OrdinalIgnoreCase));
        }

        private string OldQuestText()
        {
            string questHeader = string.Empty;
            int stepNo = TacSimQuestJournal.GuidedStepNumber(_questJournal?.GetTrackedActiveQuest()?.Key);
            string stepTag = TacSimQuestJournal.StepSuffix(stepNo);
            if (_needsRigRecovery && !string.IsNullOrEmpty(_oldQuest.PortLabel))
            {
                questHeader = $"<color=#FF7766><b>[RECOVER RIG FIRST] Stow mined ore ({TacSimRecoverRig.Command}) before returning to {MushProtocol.EscapeUnityRichText(_oldQuest.PortLabel)}{stepTag}</b></color>\n";
            }
            else if (_oldQuest.IsArrived && !string.IsNullOrEmpty(_oldQuest.PortLabel))
            {
                questHeader = $"<color=#55EE99><b>[QUEST ARRIVED] At {MushProtocol.EscapeUnityRichText(_oldQuest.PortLabel)}{stepTag}</b></color> — Step ashore (+ship/leave) or turn in.\n";
            }
            else if (!string.IsNullOrEmpty(_oldQuest.PortId) && _questJournal != null)
            {
                if (_oreHoldReady && !string.IsNullOrEmpty(_oldQuest.PortLabel))
                {
                    questHeader = $"<color=#55EE99><b>[ORE HOLD READY] Return to {MushProtocol.EscapeUnityRichText(_oldQuest.PortLabel)}{stepTag}</b></color>\n";
                }
                var trackedQ = _questJournal.GetTrackedActiveQuest();
                string vantagePort = !string.IsNullOrEmpty(CurrentFrame?.Vantage?.Port)
                    ? CurrentFrame.Vantage.Port
                    : CurrentFrame?.Vantage?.Body;
                bool hasPf = trackedQ != null
                    ? _questJournal.TryGetQuestPreflightReadinessSummary(trackedQ, out string pfSummary, out bool pfStocked)
                    : _questJournal.TryGetNextGuidedOfferPreflightSummary(vantagePort, out pfSummary, out pfStocked);
                if (hasPf)
                {
                    string pfCol = TacSimQuestJournal.PreflightColorHex(pfSummary);
                    questHeader += $"<color={pfCol}><b>{MushProtocol.EscapeUnityRichText(pfSummary)}</b></color>\n";
                    if (!pfStocked)
                    {
                        bool aboardBlocked = IsAshoreBlocked();
                        bool isAboardDocked = !aboardBlocked && _boundTradeState != null &&
                            !string.IsNullOrEmpty(_boundTradeState.AboardDockedPortHint);
                        QuestTradeNeed restockNeed = default;
                        bool hasRestock = !aboardBlocked && _questJournal.TryGetOriginPortRestockNeed(trackedQ, out restockNeed, vantagePort);
                        QuestSailingPreflightReadiness mapPf = default;
                        bool hasMapPf = _boundTradeState != null &&
                            _questJournal.TryGetSailingPreflightReadiness(_boundTradeState, out mapPf);
                        bool missingMinedOre = hasMapPf && !mapPf.CargoOk && !mapPf.CargoNeedsBuy;
                        bool buyCargoMissing = hasMapPf && !mapPf.CargoOk && mapPf.CargoNeedsBuy;
                        bool isSurfacePad = (_boundTradeState != null && _boundTradeState.IsOnPad) || TacSimQuestJournal.IsSurfaceLandingPadPort(vantagePort) ||
                            TacSimQuestJournal.IsSurfaceLandingPadPort(_boundTradeState?.ActiveVenue);
                        if (missingMinedOre && !hasRestock)
                        {
                            questHeader += $"<color=#FFD166>Stow or mine <b>{MushProtocol.EscapeUnityRichText(mapPf.CargoLabel)}</b> (<b>{TacSimRecoverRig.Command}</b> or <b>+chart/ground</b>) before undocking.</color>\n";
                        }
                        else if (isSurfacePad)
                        {
                            questHeader += $"<color=#FFD166>Surface pad has no market — return to <b>{MushProtocol.EscapeUnityRichText(_oldQuest.PortLabel)}</b> to restock.</color>\n";
                        }
                        else if (aboardBlocked)
                        {
                            string blockNote = _boundSpaceStage != null && _boundSpaceStage.IsHullWrecked
                                ? "Hull wrecked — drive offline."
                                : (_boundSpaceStage != null && _boundSpaceStage.IsDockingActive
                                    ? "6-DOF docking active — complete or abort dock first."
                                    : "Voyage under way — dock first to restock.");
                            questHeader += $"<color=#FF9977>{blockNote}</color>\n";
                        }
                        else if (isAboardDocked && hasRestock && !string.IsNullOrEmpty(restockNeed.RoomName))
                        {
                            questHeader += $"<color=#FFD166>Step ashore (<b>+ship/leave</b>) to restock {MushProtocol.EscapeUnityRichText(restockNeed.CommoditySlug)} at <b>{MushProtocol.EscapeUnityRichText(restockNeed.RoomName)}</b>.</color>\n";
                        }
                        else if (isAboardDocked)
                        {
                            questHeader += "<color=#FFD166>Step ashore (<b>+ship/leave</b>) to restock before undocking.</color>\n";
                        }
                        else if (hasRestock && !string.IsNullOrEmpty(restockNeed.RoomName))
                        {
                            questHeader += $"<color=#FFD166>Restock {MushProtocol.EscapeUnityRichText(restockNeed.CommoditySlug)} at <b>{MushProtocol.EscapeUnityRichText(restockNeed.RoomName)}</b> (<b>+market/list</b>).</color>\n";
                        }
                        else if (buyCargoMissing)
                        {
                            questHeader += "<color=#FFD166>Buy required quest cargo (<b>+market/list</b>) before undocking.</color>\n";
                        }
                        else
                        {
                            questHeader += "<color=#FFD166>Restock at a station Exchange (<b>+market/list</b>) before undocking.</color>\n";
                        }
                    }
                }
            }
            else if (_questJournal != null &&
                _questJournal.TryGetActiveSurfaceMiningStatus(out var solarMine) &&
                !solarMine.MineDone)
            {
                questHeader += $"<b>{MushProtocol.EscapeUnityRichText(solarMine.TargetOreSlug.Replace('_', ' '))}{stepTag}</b>: <color=#77DDFF>{MushProtocol.EscapeUnityRichText(_questJournal.PrepLine(solarMine))}</color>\n";
            }
            return questHeader;
        }
    }
}
