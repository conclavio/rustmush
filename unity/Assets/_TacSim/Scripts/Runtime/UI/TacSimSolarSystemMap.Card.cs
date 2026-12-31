using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Net;
using TacSim.Space;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The old card of what is picked: its text, the three pills under it, the top-up and the orders.</summary>
    public sealed partial class TacSimSolarSystemMap
    {
        public bool PreflightFuelReady
        {
            get
            {
                Read(TacSimChartTab.Places);
                return _hasFuel;
            }
        }
        public bool PreflightStoresReady
        {
            get
            {
                Read(TacSimChartTab.Places);
                return _hasStores;
            }
        }
        private bool _hasFuel, _hasStores;
        public bool IsDepartButtonInteractable => IsOldOn(TacSimChartTab.Places, _departBtn);
        public bool IsPlotCourseInteractable => IsOldOn(TacSimChartTab.Places, _plotBtn);
        public string DepartButtonLabelSnapshot => OldWords(TacSimChartTab.Places, _departBtnLbl);
        public bool HasInlineTurnaroundFix => IsOldShown(TacSimChartTab.Places, _pfFixBtn);
        public string InlineFixButtonLabelSnapshot => OldWords(TacSimChartTab.Places, _pfFixBtnLbl);
        public string PreflightDrawerSnapshot => string.Join(" | ", OldWords(TacSimChartTab.Places, _pfFuelPillText), OldWords(TacSimChartTab.Places, _pfStoresPillText), OldWords(TacSimChartTab.Places, _pfHoldPillText));
        /// <summary>The second press of the supplies.</summary>
        private readonly TacSimSecondPress _twiceSupplies = new TacSimSecondPress();
        /// <summary>The player has picked a port that a flight goes to.</summary>
        private bool IsOldRoutePicked => Picked.Place?.Route != null;

        private Text _dossierText;
        private Button _plotBtn;
        private Button _departBtn;
        private Text _departBtnLbl;
        private Button _windowBtn;
        private Button _sailingTabBtn;

        // Wave C (P3): Map-First 3-Icon Route & Preflight Drawer Strip
        private GameObject _preflightDrawerBar;
        private Image _pfFuelPillBg;
        private Text _pfFuelPillText;
        private Image _pfStoresPillBg;
        private Text _pfStoresPillText;
        private Image _pfHoldPillBg;
        private Text _pfHoldPillText;
        private Button _pfFixBtn;
        private Text _pfFixBtnLbl;
        private List<string> _inlineTurnaroundCmds = new List<string>();
        private string _inlineTurnaroundTotal = string.Empty;
        private bool _inlineFixOpensExchange;
        private bool _inlineFixStepsAshore;

        private void BuildOldCard(GameObject rightPane)
        {
            _dossierText = MakeOldText(rightPane.transform, 0.255f, 0.595f);

            // Wave C (P3): Map-First 3-Icon Route & Preflight Drawer Strip
            _preflightDrawerBar = CreatePanel(rightPane.transform, "PreflightDrawerBar", new Vector2(0f, 0.155f), new Vector2(1f, 0.25f), new Vector2(10f, 2f), new Vector2(-10f, -2f), new Color(0.04f, 0.09f, 0.14f, 0.96f));
            var pfPillsRow = CreatePanel(_preflightDrawerBar.transform, "PreflightPillsRow", new Vector2(0f, 0.44f), new Vector2(1f, 1f), new Vector2(6f, 2f), new Vector2(-6f, -3f), Color.clear);
            var pfHlg = pfPillsRow.AddComponent<HorizontalLayoutGroup>();
            pfHlg.spacing = 4f;
            pfHlg.childControlWidth = true;
            pfHlg.childControlHeight = true;
            pfHlg.childForceExpandWidth = true;

            var fuelPill = CreatePanel(pfPillsRow.transform, "PreflightFuelPill", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.08f, 0.18f, 0.26f, 0.94f));
            _pfFuelPillBg = fuelPill.GetComponent<Image>();
            _pfFuelPillText = CreateText(fuelPill.transform, "FUEL —", 10, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.84f, 0.94f, 0.98f));
            SetRect(_pfFuelPillText.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 1f), new Vector2(-4f, -1f));

            var storesPill = CreatePanel(pfPillsRow.transform, "PreflightStoresPill", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.08f, 0.18f, 0.26f, 0.94f));
            _pfStoresPillBg = storesPill.GetComponent<Image>();
            _pfStoresPillText = CreateText(storesPill.transform, "STORES —", 10, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.84f, 0.94f, 0.98f));
            SetRect(_pfStoresPillText.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 1f), new Vector2(-4f, -1f));

            var holdPill = CreatePanel(pfPillsRow.transform, "PreflightHoldPill", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.08f, 0.18f, 0.26f, 0.94f));
            _pfHoldPillBg = holdPill.GetComponent<Image>();
            _pfHoldPillText = CreateText(holdPill.transform, "HOLD —", 10, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.98f, 0.88f, 0.48f));
            SetRect(_pfHoldPillText.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 1f), new Vector2(-4f, -1f));

            _pfFixBtn = CreateButton(_preflightDrawerBar.transform, "TOP UP SUPPLIES", new Color(0.62f, 0.36f, 0.10f), () => TriggerInlineTurnaroundFix());
            SetRect(_pfFixBtn.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(1f, 0.42f), new Vector2(6f, 3f), new Vector2(-6f, -1f));
            _pfFixBtnLbl = _pfFixBtn.GetComponentInChildren<Text>();
            if (_pfFixBtnLbl != null) _pfFixBtnLbl.fontSize = 10;
            _pfFixBtn.gameObject.SetActive(false);

            // One-click astrogation actions
            var actRow1 = MakeOldRow(rightPane.transform, "NavActionsRow1", 0.08f, 0.15f);
            _plotBtn = CreateButton(actRow1.transform, "PLOT COURSE", new Color(0.14f, 0.46f, 0.58f), DispatchPlotCourse);
            _departBtn = CreateButton(actRow1.transform, "QUEUE DEPART", new Color(0.16f, 0.54f, 0.40f), DispatchQueueDepart);
            _departBtnLbl = _departBtn.GetComponentInChildren<Text>();

            var actRow2 = MakeOldRow(rightPane.transform, "NavActionsRow2", 0.01f, 0.08f);
            _windowBtn = CreateButton(actRow2.transform, "LAUNCH WINDOWS", new Color(0.24f, 0.34f, 0.52f), DispatchWindowScan);
            _sailingTabBtn = CreateButton(actRow2.transform, "OPEN SAILING PLAN", new Color(0.46f, 0.34f, 0.14f), DispatchOpenSailingPlan);
        }

        private bool IsPlanBlocked() =>
            _boundSpaceStage != null && (_boundSpaceStage.IsHullWrecked || _boundSpaceStage.IsDockingActive);

        private bool IsAshoreBlocked() =>
            IsPlanBlocked() || (_boundTradeState != null && (_boundTradeState.HasActiveVoyage || _boundTradeState.IsOnPad));

        private bool IsDepartureBlocked(out string label)
        {
            if (_boundSpaceStage != null && _boundSpaceStage.IsHullWrecked)
            {
                label = "HULL WRECKED";
                return true;
            }
            if (_boundSpaceStage != null && _boundSpaceStage.IsDockingActive)
            {
                label = "DOCKING ACTIVE";
                return true;
            }
            if (_boundTradeState != null && _boundTradeState.HasActiveVoyage)
            {
                label = "UNDER WAY";
                return true;
            }
            if (_needsRigRecovery)
            {
                label = "RECOVER RIG FIRST";
                return true;
            }
            if (!IsOldRoutePicked)
            {
                label = "PICK A ROUTE FIRST";
                return true;
            }
            label = "QUEUE DEPART";
            return false;
        }

        private bool TryResolveSelectedSafePort(out string safePort)
        {
            safePort = null;
            string raw = !string.IsNullOrEmpty(SelectedPortId)
                ? SelectedPortId
                : CurrentFrame?.FindRouteForBodyOrPort(SelectedBodyId)?.PortId;
            if (string.IsNullOrEmpty(raw)) return false;
            return MushProtocol.TryValidateSafeCommandToken(raw, out safePort, maxLen: 48);
        }

        public void DispatchPlotCourse()
        {
            if (IsPlanBlocked())
                return;
            if (TryResolveSelectedSafePort(out string port))
                OnCommandRequested?.Invoke(TacSimPassages.Command(_boundTradeState, "+ship/plan", port));
            else
                OnCommandRequested?.Invoke("+ship/plan");
        }

        public void DispatchQueueDepart()
        {
            if (IsDepartureBlocked(out _))
                return;
            if (TryResolveSelectedSafePort(out string port))
                OnCommandRequested?.Invoke(TacSimPassages.Command(_boundTradeState, "+ship/order depart", port));
        }

        public void DispatchWindowScan()
        {
            if (TryResolveSelectedSafePort(out string port))
                OnCommandRequested?.Invoke($"+chart {port}");
            else
                OnCommandRequested?.Invoke("+chart");
        }

        public void DispatchOpenSailingPlan()
        {
            OpenSailingPlan(TryResolveSelectedSafePort(out string safePort) ? safePort : string.Empty);
        }

        /// <summary>
        /// What the port or site is that is picked. Without a route it is the port where the ship lies, when its body is picked. A
        /// belt is no place with a text.
        /// </summary>
        private string PlaceBlock(SolarChartRoute route, SolarChartBody body)
        {
            var here = CurrentFrame.Vantage;
            bool isHere = route == null && body != null && string.Equals(body.Id, here.Body, StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrEmpty(SelectedPortId) || string.Equals(SelectedPortId, body.Id, StringComparison.OrdinalIgnoreCase));
            var about = route != null ? route.About : isHere ? here.About : null;
            if (about == null) return string.Empty;
            return $"<color=#FFDD66><b>{MushProtocol.EscapeUnityRichText(route != null ? route.To : here.Port)}</b></color>\n{about.MarkupWithKind}\n";
        }

        /// <summary>The text of what is picked begins with what the place is.</summary>
        private (TacSimChartPicks, string, string) _drawnPick;

        private void RefreshSelectedDossier()
        {
            if (_dossierText == null) return;
            if (CurrentFrame == null)
            {
                _dossierText.text = MushProtocol.EscapeUnityRichText(_places.View.Notice);
                return;
            }
            var body = CurrentFrame.FindBody(SelectedBodyId) ?? CurrentFrame.FindHereBody();
            var route = !string.IsNullOrEmpty(SelectedPortId)
                ? CurrentFrame.FindRouteForBodyOrPort(SelectedPortId)
                : CurrentFrame.FindRouteForBodyOrPort(body?.Id);
            string questHeader = OldQuestText();
            // Wave 177: Real wall-clock ETA, live ship fuel/stores readiness, and destination cargo payout
            string liveRouteBlock = string.Empty;
            if (route != null)
            {
                if (route.Loaded != null || route.Full != null)
                {
                    var rsb = new StringBuilder(180);
                    int legCount = Math.Max(1, route.Legs.Count);
                    string Takes(SolarChartPassage it) => $"{RealTime(it)}, {it.BurnTonnes:0.#}t fuel and {it.CrewDays:0.#}d stores";
                    var takes = new List<string>();
                    if (route.Loaded != null) takes.Add($"{LoadWords} {Takes(route.Loaded)}");
                    if (route.Full != null && CurrentFrame.Vantage.IsAboard) takes.Add($"with a full hold {Takes(route.Full)}");
                    if (takes.Count > 0)
                        rsb.Append($"<color=#66DDFF><b>Real transit:</b></color> {string.Join("; ", takes)} ({legCount} {(legCount == 1 ? "leg" : "legs")})\n");
                    if (_boundTradeState != null && !string.IsNullOrEmpty(_boundTradeState.ShipHullId))
                    {
                        rsb.AppendLine(TacSimQuestJournal.DepartureMarkup(_boundTradeState, route.PortId));
                        string portKey = route.PortId;
                        if (_boundTradeState.TryEstimateDestinationCargoNetPnl(portKey, out var netPnl))
                        {
                            var payout = netPnl.Payout;
                            long netCr = netPnl.NetPnlMinor / 100;
                            string netColor = netCr > 0 ? "#55EE99" : (netCr < 0 ? "#FF7766" : "#CCCCCC");
                            string netText = $" <color={netColor}>({netPnl.Label})</color>";
                            rsb.Append($"<color=#FFEE88><b>Cargo payout:</b></color> {MushProtocol.EscapeUnityRichText(payout.ItemSummary)} → Est. ~{payout.EstimatedGrossMinor / 100}cr{netText} at {MushProtocol.EscapeUnityRichText(payout.DestinationLabel)}\n");
                        }
                        if (_boundTradeState.TryFindBestOutboundArbitrageForPort(portKey, out var arb))
                        {
                            string qtyHint = arb.LoadableQty > 0
                                ? $", est. +{arb.EstTotalProfitMinor / 100}cr for {arb.LoadableQty}t, before fuel"
                                : string.Empty;
                            rsb.Append($"<color=#66EEAA><b>Outbound trade:</b></color> Buy {MushProtocol.EscapeUnityRichText(arb.ItemLabel)} @ {arb.AskUnitMinor / 100}cr → Sell {MushProtocol.EscapeUnityRichText(arb.DestLabel)} @ {arb.DestBidMinor / 100}cr (+{arb.UnitSpreadMinor / 100}cr/t{qtyHint})\n");
                        }
                    }
                    liveRouteBlock = rsb.ToString();
                }
            }
            _dossierText.text = PlaceBlock(route, body) + questHeader + liveRouteBlock + CurrentFrame.BuildBodyAndRouteDossier(body, route);
            if (_drawnPick != (Picked.Kind, Picked.Port, Picked.Body)) _dossierText.rectTransform.anchoredPosition = Vector2.zero;
            _drawnPick = (Picked.Kind, Picked.Port, Picked.Body);
            RefreshPreflightDrawer(route);

            bool hasPort = route != null && MushProtocol.TryValidateSafeCommandToken(route.PortId, out _, maxLen: 48);
            bool departBlocked = IsDepartureBlocked(out string departLabel);
            if (_departBtn != null) _departBtn.interactable = hasPort && !departBlocked;
            if (_departBtnLbl != null) _departBtnLbl.text = departLabel;
            if (_plotBtn != null) _plotBtn.interactable = !IsPlanBlocked();
            if (_windowBtn != null) _windowBtn.interactable = true;
            if (_sailingTabBtn != null) _sailingTabBtn.interactable = true;
        }

        public bool TriggerInlineTurnaroundFix()
        {
            if (IsAshoreBlocked())
            {
                return false;
            }
            if (_inlineTurnaroundCmds.Count > 0)
            {
                string sends = string.Join("\n", _inlineTurnaroundCmds);
                if (_boundTradeState.AreSuppliesOut(sends)) return false;
                if (!_twiceSupplies.PressToPay(sends, _inlineTurnaroundTotal, _pfFixBtnLbl)) return true;
                OnTurnaroundCommandsRequested?.Invoke(new List<string>(_inlineTurnaroundCmds));
                _boundTradeState.NoteTradeSent(sends);
                DrawInlineFixAsSent(sends);
                return true;
            }
            if (_inlineFixStepsAshore)
            {
                // The character walks to the airlock, and does not while a window is open.
                Send("+ship/leave");
                return true;
            }
            if (_inlineFixOpensExchange)
            {
                OpenExchange();
                return true;
            }
            return false;
        }

        private bool DrawInlineFixAsSent(string sends)
        {
            bool isOut = _boundTradeState.AreSuppliesOut(sends);
            if (isOut && _pfFixBtnLbl != null) _pfFixBtnLbl.text = TacSimHudController.SentLabel;
            if (_pfFixBtn != null) _pfFixBtn.interactable = !isOut;
            return isOut;
        }

        private void RefreshPreflightDrawer(SolarChartRoute route)
        {
            _inlineTurnaroundCmds.Clear();
            _inlineFixOpensExchange = false;
            _inlineFixStepsAshore = false;
            _hasFuel = true;
            _hasStores = true;

            if (_preflightDrawerBar == null) return;
            if (_pfFixBtn != null) _pfFixBtn.interactable = true;

            Color okBg = new Color(0.08f, 0.32f, 0.22f, 0.95f);
            Color warnBg = new Color(0.46f, 0.20f, 0.12f, 0.96f);
            Color infoBg = new Color(0.08f, 0.18f, 0.28f, 0.94f);
            Color goldBg = new Color(0.38f, 0.28f, 0.08f, 0.95f);

            bool hasHull = _boundTradeState != null && !string.IsNullOrEmpty(_boundTradeState.ShipHullId);
            var passage = hasHull && route != null ? _boundTradeState.Passages.To(route.PortId) : null;

            if (passage?.TankNeededT == null)
            {
                if (_pfFuelPillBg != null) _pfFuelPillBg.color = infoBg;
                if (_pfFuelPillText != null) _pfFuelPillText.text = hasHull ? $"FUEL {_boundTradeState.TankTonnes}t" : "FUEL —";
                if (_pfStoresPillBg != null) _pfStoresPillBg.color = infoBg;
                if (_pfStoresPillText != null) _pfStoresPillText.text = hasHull ? $"STORES {_boundTradeState.StoresCrewDays}d" : "STORES —";
                if (_pfHoldPillBg != null) _pfHoldPillBg.color = infoBg;
                if (_pfHoldPillText != null) _pfHoldPillText.text = hasHull ? $"HOLD {_boundTradeState.HoldMassTonnes}/{_boundTradeState.HoldMassLimitTonnes}t" : "SELECT ROUTE";
                if (_pfFixBtn != null) _pfFixBtn.gameObject.SetActive(false);
                return;
            }

            _hasFuel = !(passage.TankShortT > 0);
            _hasStores = !(passage.StoresShortDays > 0);

            if (_pfFuelPillBg != null) _pfFuelPillBg.color = _hasFuel ? infoBg : warnBg;
            if (_pfFuelPillText != null)
            {
                _pfFuelPillText.text = PreflightFuelReady
                    ? $"FUEL {passage.TankT}/{passage.TankNeededT}t"
                    : $"✗ FUEL {passage.TankT}/{passage.TankNeededT}t (+{passage.TankShortT}t)";
            }

            if (_pfStoresPillBg != null) _pfStoresPillBg.color = _hasStores ? infoBg : warnBg;
            if (_pfStoresPillText != null)
            {
                _pfStoresPillText.text = PreflightStoresReady
                    ? $"STORES {passage.StoresDays}/{passage.StoresNeededDays}d"
                    : $"✗ STORES {passage.StoresDays}/{passage.StoresNeededDays}d (+{passage.StoresShortDays}d)";
            }

            string portKey = route.PortId;
            if (_boundTradeState.TryEstimateDestinationCargoNetPnl(portKey, out var netPnl))
            {
                if (_pfHoldPillBg != null) _pfHoldPillBg.color = goldBg;
                if (_pfHoldPillText != null) _pfHoldPillText.text = $"★ CARGO ~{netPnl.Payout.EstimatedGrossMinor / 100}cr ({netPnl.Label})";
            }
            else if (_boundTradeState.TryFindBestOutboundArbitrageForPort(portKey, out var arb))
            {
                if (_pfHoldPillBg != null) _pfHoldPillBg.color = okBg;
                if (_pfHoldPillText != null) _pfHoldPillText.text = $"★ TRADE {arb.ItemLabel} +{arb.UnitSpreadMinor / 100}cr/t";
            }
            else
            {
                if (_pfHoldPillBg != null) _pfHoldPillBg.color = infoBg;
                if (_pfHoldPillText != null) _pfHoldPillText.text = $"HOLD {_boundTradeState.HoldMassTonnes}/{_boundTradeState.HoldMassLimitTonnes}t";
            }

            bool needsFix = !_hasFuel || !_hasStores;
            string vantagePort = !string.IsNullOrEmpty(CurrentFrame?.Vantage?.Port)
                ? CurrentFrame.Vantage.Port
                : CurrentFrame?.Vantage?.Body;
            bool isSurfacePad = TacSimQuestJournal.IsSurfaceLandingPadPort(vantagePort) ||
                TacSimQuestJournal.IsSurfaceLandingPadPort(_boundTradeState.ActiveVenue);

            if (!needsFix || isSurfacePad || IsAshoreBlocked())
            {
                if (_pfFixBtn != null) _pfFixBtn.gameObject.SetActive(false);
                return;
            }

            var plan = _boundTradeState.ComputeDockedTurnaroundPlan(
                targetFuelTonnes: _hasFuel ? -1 : _boundTradeState.FuelForVoyage(passage).Value,
                targetStoresDays: _hasStores ? -1 : passage.StoresNeededDays.Value);

            if (!_hasFuel && plan.HasFuelBuy && !string.IsNullOrEmpty(plan.FuelBuyCommand))
                _inlineTurnaroundCmds.Add(plan.FuelBuyCommand);
            if (!_hasStores && plan.HasStoresBuy && !string.IsNullOrEmpty(plan.StoresBuyCommand))
                _inlineTurnaroundCmds.Add(plan.StoresBuyCommand);

            if (_inlineTurnaroundCmds.Count > 0)
            {
                if (_pfFixBtn != null) _pfFixBtn.gameObject.SetActive(true);
                bool both = _inlineTurnaroundCmds.Count == 2;
                bool fuel = !both && !_hasFuel && plan.HasFuelBuy;
                _inlineTurnaroundTotal = $"{(both ? plan.TotalCostMinor : fuel ? plan.FuelBuy.CostMinor : plan.StoresBuy.CostMinor) / 100.0:0.00}cr";
                if (_pfFixBtnLbl != null)
                {
                    string what = both ? "FUEL & STORES" : fuel ? $"FUEL +{plan.FuelBuy.BuyQuantity}t" : $"STORES +{plan.StoresBuy.BuyQuantity}d";
                    _pfFixBtnLbl.text = $"TOP UP {what} ({_inlineTurnaroundTotal})";
                    string sends = string.Join("\n", _inlineTurnaroundCmds);
                    if (!DrawInlineFixAsSent(sends)) _twiceSupplies.RedrawnToPay(sends, _inlineTurnaroundTotal, _pfFixBtnLbl);
                }
            }
            else if (!string.IsNullOrEmpty(_boundTradeState.AboardDockedPortHint))
            {
                _inlineFixStepsAshore = true;
                if (_pfFixBtn != null) _pfFixBtn.gameObject.SetActive(true);
                if (_pfFixBtnLbl != null) _pfFixBtnLbl.text = "STEP ASHORE TO RESTOCK";
            }
            else
            {
                _inlineFixOpensExchange = true;
                if (_pfFixBtn != null) _pfFixBtn.gameObject.SetActive(true);
                if (_pfFixBtnLbl != null) _pfFixBtnLbl.text = "OPEN EXCHANGE TO RESTOCK";
            }
        }
    }
}
