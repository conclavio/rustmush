using System;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The strip of the quest over the bar of the older helm.</summary>
    public sealed partial class TacSimMissionOverlays
    {
        private bool TryResolvePostMineReturnPort(QuestSurfaceMiningStatus qm, out string portId, out string portLabel)
        {
            portId = string.Empty;
            portLabel = string.Empty;
            if (!qm.MineDone || _questJournal == null) return false;
            if (_questJournal.TryGetActiveDestinationPort(out var retDest))
            {
                portId = retDest.PortId;
                portLabel = retDest.PortLabel;
                return !string.IsNullOrEmpty(portId);
            }
            var tracked = _questJournal.GetTrackedActiveQuest();
            string inferred = TacSimQuestJournal.InferStationPortFromRoomEntry(tracked?.NextRoomEntry);
            if (string.IsNullOrEmpty(inferred)) inferred = "ceres";
            portId = inferred;
            portLabel = inferred switch
            {
                "stickney" => "Stickney Yards",
                "luna" => "Aitken Basin",
                "deimos" => "Voltaire Base",
                "titan" => "Ligeia Dock",
                _ => "Ceres Freeport"
            };
            return true;
        }

        private static bool MatchesOrbitalPort(string rawPort, string portId, string portLabel)
        {
            if (string.IsNullOrWhiteSpace(rawPort)) return false;
            string low = rawPort.Trim().ToLowerInvariant();
            string pid = (portId ?? string.Empty).Trim().ToLowerInvariant();
            string plbl = (portLabel ?? string.Empty).Trim().ToLowerInvariant();
            return (!string.IsNullOrEmpty(pid) && (low == pid || low.Contains(pid, StringComparison.Ordinal))) ||
                   (!string.IsNullOrEmpty(plbl) && (low == plbl || low.Contains(plbl, StringComparison.Ordinal)));
        }

        private void SetOrbitalQuestTheme(Color panelBg, Color accentCol, Color textCol, Color buttonCol)
        {
            if (_orbitalQuestStripImg != null) _orbitalQuestStripImg.color = panelBg;
            if (_orbitalQuestAccentImg != null) _orbitalQuestAccentImg.color = accentCol;
            if (_orbitalQuestText != null) _orbitalQuestText.color = textCol;
            if (_orbitalQuestBtn != null)
            {
                var img = _orbitalQuestBtn.GetComponent<Image>();
                if (img != null) img.color = buttonCol;
            }
        }

        private void RefreshOrbitalQuestStrip()
        {
            if (_orbitalQuestStrip == null) return;
            if (_isHelmQuiet)
            {
                _orbitalQuestStrip.SetActive(false);
                return;
            }
            string curPort = !string.IsNullOrEmpty(_tradeState?.ActiveVenue)
                ? _tradeState.ActiveVenue
                : _tradeState?.AboardDockedPortHint;
            string dockedPort = _tradeState?.AboardDockedPortHint ?? string.Empty;
            bool hasLiveStowage = _tradeState != null && !string.IsNullOrEmpty(_tradeState.ShipHullId);

            QuestDestinationHint hint = default;
            bool hasDest = _questJournal != null &&
                (_questJournal.TryGetActiveDestinationPort(out hint) ||
                 _questJournal.TryGetNextGuidedOfferDestination(curPort, out hint));
            QuestSurfaceMiningStatus activeQm = default;
            bool hasAnyMining = _questJournal != null &&
                _questJournal.TryGetActiveSurfaceMiningStatus(out activeQm);
            bool hasMiningStatus = !hasDest && hasAnyMining;

            var tracked = _questJournal?.GetTrackedActiveQuest();
            string stepSuffix = string.Empty;
            if (_questJournal != null)
            {
                int step = tracked != null ? TacSimQuestJournal.GuidedStepNumber(tracked.Key) : 0;
                if (step <= 0 && _questJournal.TryGetNextGuidedOffer(out var nextOffer))
                    step = nextOffer.Step;
                if (step > 0)
                    stepSuffix = $" {TacSimQuestJournal.StepTag(step)}";
            }

            int heldOre = hasLiveStowage && hasAnyMining && activeQm.MineDone
                ? _tradeState.GetHoldCommodityQuantity(activeQm.TargetOreSlug)
                : -1;
            bool recoverRigFirst = hasAnyMining && activeQm.RecoverRig && heldOre == 0;
            bool oreHoldReady = hasAnyMining && activeQm.MineDone && heldOre > 0;

            Color goldPanel = new Color(0.08f, 0.11f, 0.17f, 0.94f);
            Color goldAccent = new Color(1.0f, 0.80f, 0.28f, 0.96f);
            Color goldText = new Color(1.0f, 0.88f, 0.52f);
            Color goldBtn = new Color(0.56f, 0.40f, 0.12f);

            Color greenPanel = new Color(0.05f, 0.18f, 0.13f, 0.95f);
            Color greenAccent = new Color(0.33f, 0.93f, 0.60f, 1.0f);
            Color greenText = new Color(0.72f, 0.98f, 0.84f);
            Color greenBtn = new Color(0.14f, 0.52f, 0.34f);

            Color warnPanel = new Color(0.16f, 0.11f, 0.06f, 0.95f);
            Color warnAccent = new Color(1.0f, 0.68f, 0.24f, 1.0f);
            Color warnText = new Color(1.0f, 0.86f, 0.52f);
            Color warnBtn = new Color(0.64f, 0.28f, 0.12f);

            Color recoverPanel = new Color(0.24f, 0.08f, 0.09f, 0.96f);
            Color recoverAccent = new Color(1.0f, 0.47f, 0.40f, 1.0f);
            Color recoverText = new Color(1.0f, 0.72f, 0.68f);
            Color recoverBtn = new Color(0.68f, 0.22f, 0.20f);

            if (_questJournal != null && _questJournal.TryGetPadAct(out var padAct))
            {
                bool recover = padAct.Step == TacSimPadStep.Recover;
                _orbitalQuestCommand = padAct.Command;
                _orbitalQuestOpenGround = padAct.Command.Length == 0;
                if (_orbitalQuestText != null)
                    _orbitalQuestText.text = $"[QUEST] {activeQm.QuestTitle}{stepSuffix}{(padAct.Words.Length > 0 ? $" — {padAct.Words}" : string.Empty)}";
                if (_orbitalQuestBtnLbl != null)
                    _orbitalQuestBtnLbl.text = padAct.Command.Length == 0 ? "GROUND [G]" : padAct.Label.ToUpperInvariant();
                SetOrbitalQuestTheme(recover ? recoverPanel : goldPanel, recover ? recoverAccent : goldAccent, recover ? recoverText : goldText, recover ? recoverBtn : goldBtn);
                _orbitalQuestStrip.SetActive(true);
            }
            else if (recoverRigFirst)
            {
                _orbitalQuestCommand = TacSimRecoverRig.Command;
                _orbitalQuestOpenGround = false;
                string oreName = string.IsNullOrEmpty(activeQm.TargetOreSlug)
                    ? "ore"
                    : activeQm.TargetOreSlug.Replace('_', ' ');
                if (_orbitalQuestText != null)
                    _orbitalQuestText.text = $"[RECOVER RIG FIRST] Hold 0t {oreName} — {activeQm.QuestTitle}{stepSuffix}";
                if (_orbitalQuestBtnLbl != null)
                    _orbitalQuestBtnLbl.text = "RECOVER RIG";
                SetOrbitalQuestTheme(recoverPanel, recoverAccent, recoverText, recoverBtn);
                _orbitalQuestStrip.SetActive(true);
            }
            else if (hasDest)
            {
                bool arrivedAtDest = !string.IsNullOrEmpty(dockedPort) &&
                    MatchesOrbitalPort(dockedPort, hint.PortId, hint.PortLabel) &&
                    (!hasAnyMining || oreHoldReady || (tracked != null && (tracked.CanFinishNow || tracked.ReadyToFinish)));
                _orbitalQuestOpenGround = false;
                if (arrivedAtDest)
                {
                    _orbitalQuestCommand = "+ship/leave";
                    if (_orbitalQuestText != null)
                        _orbitalQuestText.text = $"[QUEST ARRIVED] At {hint.PortLabel.ToUpperInvariant()} — {hint.QuestTitle}{stepSuffix}";
                    if (_orbitalQuestBtnLbl != null)
                        _orbitalQuestBtnLbl.text = "LEAVE SHIP";
                    SetOrbitalQuestTheme(greenPanel, greenAccent, greenText, greenBtn);
                }
                else if (oreHoldReady)
                {
                    _orbitalQuestCommand = TacSimPassages.Command(_tradeState, "+ship/plan", hint.PortId);
                    bool isSurfacePad = TacSimQuestJournal.IsSurfaceLandingPadPort(curPort);
                    QuestSailingPreflightReadiness orePf = default;
                    bool orePfBlocked = hasLiveStowage &&
                        _questJournal != null &&
                        _questJournal.TryGetSailingPreflightReadiness(_tradeState, out orePf) &&
                        !orePf.Stocked;
                    string padWarn = orePfBlocked && isSurfacePad
                        ? $" · [CHECK HOLD] — Surface pad (no market); restock at {hint.PortLabel}"
                        : string.Empty;
                    if (_orbitalQuestText != null)
                        _orbitalQuestText.text = $"[ORE HOLD READY] Return: {hint.PortLabel.ToUpperInvariant()} — {hint.QuestTitle}{stepSuffix}{padWarn}";
                    if (_orbitalQuestBtnLbl != null)
                        _orbitalQuestBtnLbl.text = $"PLAN: {hint.PortId.ToUpperInvariant()}";
                    SetOrbitalQuestTheme(orePfBlocked && isSurfacePad ? warnPanel : greenPanel,
                        orePfBlocked && isSurfacePad ? warnAccent : greenAccent,
                        orePfBlocked && isSurfacePad ? warnText : greenText,
                        orePfBlocked && isSurfacePad ? warnBtn : greenBtn);
                }
                else
                {
                    _orbitalQuestCommand = TacSimPassages.Command(_tradeState, "+ship/plan", hint.PortId);
                    bool isSurfacePad = TacSimQuestJournal.IsSurfaceLandingPadPort(curPort);
                    string pfTag = string.Empty;
                    bool pfWarn = false;
                    QuestSailingPreflightReadiness pf = default;
                    bool hasPf = hasLiveStowage && _questJournal != null &&
                        _questJournal.TryGetSailingPreflightReadiness(_tradeState, out pf);
                    if (hasPf)
                    {
                        pfTag = $" · {pf.Tag}";
                        pfWarn = !pf.Stocked;
                    }
                    QuestTradeNeed originRestock = default;
                    bool hasOriginRestock = pfWarn &&
                        !string.IsNullOrEmpty(dockedPort) &&
                        _questJournal != null &&
                        _questJournal.TryGetOriginPortRestockNeed(tracked, out originRestock, dockedPort);
                    bool originBuyCargo = pfWarn &&
                        !hasOriginRestock &&
                        !string.IsNullOrEmpty(dockedPort) &&
                        !isSurfacePad &&
                        hasPf &&
                        !pf.CargoOk &&
                        pf.CargoNeedsBuy;
                    bool missingMinedOreOnly = pfWarn &&
                        !hasOriginRestock &&
                        !originBuyCargo &&
                        hasPf &&
                        !pf.CargoOk &&
                        !pf.CargoNeedsBuy;
                    string restockSuffix = hasOriginRestock
                        ? $" — Restock {originRestock.CommoditySlug} at {originRestock.RoomName} (+ship/leave)"
                        : (originBuyCargo
                            ? $" — Buy {pf.CargoLabel} at Exchange (+ship/leave)"
                            : (missingMinedOreOnly
                                ? $" — Stow/mine {pf.CargoLabel} ({TacSimRecoverRig.Command} | +chart/ground)"
                                : (pfWarn && isSurfacePad
                                    ? $" — Surface pad (no market); return to {hint.PortLabel} to restock"
                                    : string.Empty)));
                    if (hasOriginRestock || originBuyCargo)
                        _orbitalQuestCommand = "+ship/leave";
                    else if (missingMinedOreOnly)
                        _orbitalQuestCommand = TacSimRecoverRig.Command;
                    if (_orbitalQuestText != null)
                        _orbitalQuestText.text = $"[QUEST] Dest: {hint.PortLabel.ToUpperInvariant()} — {hint.QuestTitle}{stepSuffix}{pfTag}{restockSuffix}";
                    if (_orbitalQuestBtnLbl != null)
                        _orbitalQuestBtnLbl.text = (hasOriginRestock || originBuyCargo)
                            ? "STEP ASHORE"
                            : (missingMinedOreOnly ? "RECOVER RIG" : $"PLAN: {hint.PortId.ToUpperInvariant()}");
                    if (pfWarn)
                        SetOrbitalQuestTheme(warnPanel, warnAccent, warnText, warnBtn);
                    else
                        SetOrbitalQuestTheme(goldPanel, goldAccent, goldText, goldBtn);
                }
                _orbitalQuestStrip.SetActive(true);
            }
            else if (hasMiningStatus && !activeQm.MineDone)
            {
                QuestTradeNeed preRestock = default;
                bool hasPreRestock = hasLiveStowage &&
                    !string.IsNullOrEmpty(dockedPort) &&
                    _questJournal != null &&
                    tracked != null &&
                    _questJournal.TryGetOriginPortRestockNeed(tracked, out preRestock, dockedPort);
                if (hasPreRestock)
                {
                    _orbitalQuestCommand = "+ship/leave";
                    _orbitalQuestOpenGround = false;
                    if (_orbitalQuestText != null)
                        _orbitalQuestText.text = $"[QUEST] Surface Mining: {activeQm.TargetOreSlug} — {activeQm.QuestTitle}{stepSuffix} · [CHECK HOLD] — Restock {preRestock.CommoditySlug} at {preRestock.RoomName} (+ship/leave)";
                    if (_orbitalQuestBtnLbl != null)
                        _orbitalQuestBtnLbl.text = "STEP ASHORE";
                    SetOrbitalQuestTheme(warnPanel, warnAccent, warnText, warnBtn);
                }
                else
                {
                    _orbitalQuestCommand = string.Empty;
                    _orbitalQuestOpenGround = true;
                    if (_orbitalQuestText != null)
                        _orbitalQuestText.text = $"[QUEST] Surface Mining: {activeQm.TargetOreSlug} — {activeQm.QuestTitle}{stepSuffix}";
                    if (_orbitalQuestBtnLbl != null)
                        _orbitalQuestBtnLbl.text = $"GROUND [G]: {activeQm.RecommendedFamily.ToUpperInvariant()}";
                    SetOrbitalQuestTheme(goldPanel, goldAccent, goldText, goldBtn);
                }
                _orbitalQuestStrip.SetActive(true);
            }
            else if (hasMiningStatus && TryResolvePostMineReturnPort(activeQm, out string retPortId, out string retPortLabel))
            {
                bool arrivedReturn = !string.IsNullOrEmpty(dockedPort) &&
                    MatchesOrbitalPort(dockedPort, retPortId, retPortLabel) &&
                    (oreHoldReady || (tracked != null && (tracked.CanFinishNow || tracked.ReadyToFinish)));
                _orbitalQuestOpenGround = false;
                if (arrivedReturn)
                {
                    _orbitalQuestCommand = "+ship/leave";
                    if (_orbitalQuestText != null)
                        _orbitalQuestText.text = $"[QUEST ARRIVED] At {retPortLabel.ToUpperInvariant()} — {activeQm.QuestTitle}{stepSuffix}";
                    if (_orbitalQuestBtnLbl != null)
                        _orbitalQuestBtnLbl.text = "LEAVE SHIP";
                    SetOrbitalQuestTheme(greenPanel, greenAccent, greenText, greenBtn);
                }
                else
                {
                    _orbitalQuestCommand = TacSimPassages.Command(_tradeState, "+ship/plan", retPortId);
                    string tag = oreHoldReady ? "[ORE HOLD READY]" : "[QUEST]";
                    if (_orbitalQuestText != null)
                        _orbitalQuestText.text = $"{tag} Return: {retPortLabel.ToUpperInvariant()} — {activeQm.QuestTitle}{stepSuffix}";
                    if (_orbitalQuestBtnLbl != null)
                        _orbitalQuestBtnLbl.text = $"PLAN: {retPortId.ToUpperInvariant()}";
                    if (oreHoldReady)
                        SetOrbitalQuestTheme(greenPanel, greenAccent, greenText, greenBtn);
                    else
                        SetOrbitalQuestTheme(goldPanel, goldAccent, goldText, goldBtn);
                }
                _orbitalQuestStrip.SetActive(true);
            }
            else
            {
                _orbitalQuestCommand = string.Empty;
                _orbitalQuestOpenGround = false;
                _orbitalQuestStrip.SetActive(false);
            }
        }

        private bool TriggerOrbitalQuestAction()
        {
            if (_orbitalQuestOpenGround)
            {
                OnOpenGroundChartRequested?.Invoke();
                return true;
            }
            if (!string.IsNullOrEmpty(_orbitalQuestCommand))
            {
                OnCommandRequested?.Invoke(_orbitalQuestCommand);
                return true;
            }
            return false;
        }
    }
}
