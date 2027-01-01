using System;
using TacSim.Character;
using TacSim.Net;
using TacSim.Space;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The flight bar over the strip at the helm, with its drawer, and the strip of the holotank. They stand where the quiet helm does not.</summary>
    public sealed partial class TacSimHudController
    {
        private GameObject _helmFlightBar;
        private Text _helmStatusLabel;
        private Text _holoModeBtnLabel;
        private GameObject _bridgeHoloCtrlStrip;
        private Text _bridgeHoloReadoutText;
        private Text _bridgeHoloModeChipLabel;
        private Button _bridgeHoloZoomInBtn;
        private Button _bridgeHoloZoomOutBtn;
        private Button _bridgeHoloResetBtn;
        private GameObject _helmPrimaryRow;
        private GameObject _helmControlsRow;
        private Text _helmPrimarySummaryText;
        private GameObject _helmTransitProgressRoot;
        private RectTransform _helmTransitProgressFillRt;
        private Image _helmTransitProgressFillImg;
        private Image _helmTransitFlipMarkerImg;
        private Text _helmTransitFlipLabel;
        private Button _helmPlanPrimaryBtn;
        private Text _helmPlanPrimaryLbl;
        private Button _helmDepartPrimaryBtn;
        private Text _helmDepartPrimaryLbl;
        private Button _helmStepAshoreArrivalBtn;
        private Button _helmArrivalManifestBtn;
        private Button _helmTransitSimBtn;
        private Button _helmTransitMarketBtn;
        private Button _helmResupplyAshoreBtn;
        private Text _helmResupplyAshoreLbl;
        private Button _helmCameraToggleBtn;
        private Text _helmCameraToggleLbl;
        private Button _helmOpsToggleBtn;
        private Text _helmOpsToggleLbl;
        private Button _helmThrust0Btn;
        private Button _helmThrust35Btn;
        private Button _helmThrust70Btn;
        private Button _helmThrust100Btn;
        private Button _helmEmconGhostBtn;
        private Button _helmEmconPassiveBtn;
        private Button _helmEmconStdBtn;
        private Button _helmEmconCombatBtn;
        private Button _helmProgradeBtn;
        private Button _helmRetroBtn;
        private Button _helmInterceptBtn;
        private Button _helmMatchBtn;
        private Button _helmAutopilotBtn;
        private Button _helmRunPicketBtn;
        private Button _helmBattleBtn;
        private Button _helmSilentBtn;
        private Button _helmScanBtn;
        private Button _helmDecoupleBtn;
        private Button _helmDockBtn;
        private Text _helmDockBtnLbl;
        private bool _helmDockingActive;
        private bool _helmShowingOrbitalCam;
        public string HelmStatusSnapshot => _helmStatusLabel != null ? _helmStatusLabel.text : string.Empty;
        public bool IsHelmPrimaryFlightMode => _helmPrimaryRow != null && _helmPrimaryRow.activeSelf;
        public string HelmPrimarySummarySnapshot => _helmPrimarySummaryText != null ? _helmPrimarySummaryText.text : string.Empty;
        public string HelmCameraToggleLabelSnapshot => _helmCameraToggleLbl != null ? _helmCameraToggleLbl.text : string.Empty;
        public bool IsHelmDepartPrimaryVisible => _helmDepartPrimaryBtn != null && _helmDepartPrimaryBtn.gameObject.activeSelf;
        public bool IsHelmDepartPrimaryInteractable => _helmDepartPrimaryBtn != null && _helmDepartPrimaryBtn.gameObject.activeSelf && _helmDepartPrimaryBtn.interactable;
        public string HelmDepartPrimaryLabelSnapshot => _helmDepartPrimaryLbl != null ? _helmDepartPrimaryLbl.text : string.Empty;
        public Color HelmDepartPrimaryColorSnapshot =>
            _helmDepartPrimaryBtn != null && _helmDepartPrimaryBtn.GetComponent<Image>() != null
                ? _helmDepartPrimaryBtn.GetComponent<Image>().color
                : Color.clear;
        public bool IsHelmArrivalHandoffVisible => _helmStepAshoreArrivalBtn != null && _helmStepAshoreArrivalBtn.gameObject.activeSelf;
        public bool IsHelmTransitActivityVisible => _helmTransitSimBtn != null && _helmTransitSimBtn.gameObject.activeSelf;
        public void TriggerHelmTransitSimForTests() => _helmTransitSimBtn?.onClick.Invoke();
        public void TriggerHelmTransitMarketPrepForTests() => _helmTransitMarketBtn?.onClick.Invoke();
        public void TriggerHelmArrivalManifestForTests() => _helmArrivalManifestBtn?.onClick.Invoke();
        public bool IsHelmResupplyAshoreVisible => _helmResupplyAshoreBtn != null && _helmResupplyAshoreBtn.gameObject.activeSelf;
        public string HelmResupplyAshoreLabelSnapshot => _helmResupplyAshoreLbl != null ? _helmResupplyAshoreLbl.text : string.Empty;
        public void TriggerHelmResupplyAshoreForTests() => _helmResupplyAshoreBtn?.onClick.Invoke();
        public bool IsHelmTransitProgressVisible => _helmTransitProgressRoot != null && _helmTransitProgressRoot.activeSelf;
        public bool HasHelmTransitFlipMarker => _helmTransitFlipMarkerImg != null;
        public bool IsHelmPreflightLowFuelWarning { get; private set; }

        private void BuildHelmFlightDeckBar(Transform parent)
        {
            // Anchored strictly above ContextFocusStrip (`y = 68..92`) so `ACCEL BURN ->` never overlaps the focus line below!
            _helmFlightBar = CreatePanel(parent, "HelmFlightDeckBar", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(452f, 96f), new Vector2(-16f, 144f), new Color(0.03f, 0.09f, 0.15f, 0.94f));

            // ---- CLEAN PRIMARY FLIGHT / TRANSIT MODE (default when Ops drawer is collapsed) ----
            _helmPrimaryRow = CreatePanel(_helmFlightBar.transform, "HelmPrimaryFlightRow", Vector2.zero, Vector2.one, new Vector2(10f, 5f), new Vector2(-10f, -5f), Color.clear);

            _helmPrimarySummaryText = CreateText(_helmPrimaryRow.transform, "DOCKED  ·  READY FOR DEPARTURE", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.76f, 0.94f, 1f));
            _helmPrimarySummaryText.supportRichText = true;
            _helmPrimarySummaryText.resizeTextForBestFit = true;
            _helmPrimarySummaryText.resizeTextMinSize = 9;
            _helmPrimarySummaryText.resizeTextMaxSize = 12;
            SetRect(_helmPrimarySummaryText.rectTransform, new Vector2(0f, 0.34f), new Vector2(0.54f, 1f), new Vector2(2f, 0f), new Vector2(-6f, 0f));

            _helmTransitProgressRoot = CreatePanel(_helmPrimaryRow.transform, "TransitProgressBar", new Vector2(0f, 0.06f), new Vector2(0.53f, 0.28f), new Vector2(2f, 0f), new Vector2(-6f, 0f), new Color(0.07f, 0.14f, 0.22f, 0.95f));
            var progFill = CreatePanel(_helmTransitProgressRoot.transform, "Fill", Vector2.zero, new Vector2(0.05f, 1f), Vector2.zero, Vector2.zero, new Color(0.24f, 0.86f, 1f, 0.95f));
            _helmTransitProgressFillRt = progFill.GetComponent<RectTransform>();
            _helmTransitProgressFillImg = progFill.GetComponent<Image>();
            var flipTick = CreatePanel(_helmTransitProgressRoot.transform, "FlipMidpointTick", new Vector2(0.495f, 0f), new Vector2(0.505f, 1f), Vector2.zero, Vector2.zero, new Color(1f, 0.84f, 0.22f, 0.92f));
            _helmTransitFlipMarkerImg = flipTick.GetComponent<Image>();
            _helmTransitFlipLabel = CreateText(_helmTransitProgressRoot.transform, "turn and brake", 8, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(1f, 0.84f, 0.22f));
            _helmTransitFlipLabel.verticalOverflow = VerticalWrapMode.Overflow;
            SetRect(_helmTransitFlipLabel.rectTransform, new Vector2(0.505f, 0f), new Vector2(1f, 1f), new Vector2(4f, 0f), Vector2.zero);
            _helmTransitProgressRoot.SetActive(false);

            var primaryBtnStrip = CreatePanel(_helmPrimaryRow.transform, "PrimaryFlightBtns", new Vector2(0.55f, 0f), new Vector2(1f, 1f), new Vector2(4f, 0f), Vector2.zero, Color.clear);
            var phlg = primaryBtnStrip.AddComponent<HorizontalLayoutGroup>();
            phlg.spacing = 6f;
            phlg.childControlWidth = true;
            phlg.childControlHeight = true;
            phlg.childForceExpandWidth = true;

            _helmPlanPrimaryBtn = CreateButton(primaryBtnStrip.transform, "Plan", new Color(0.16f, 0.40f, 0.56f), () => OnCommandSubmitted?.Invoke("ui:open_sailing"));
            _helmPlanPrimaryLbl = _helmPlanPrimaryBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_helmPlanPrimaryBtn);

            _helmDepartPrimaryBtn = CreateButton(primaryBtnStrip.transform, "Depart", new Color(0.14f, 0.58f, 0.34f), () => OnCommandSubmitted?.Invoke("action:undock_selected"));
            _helmDepartPrimaryLbl = _helmDepartPrimaryBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_helmDepartPrimaryBtn);

            _helmStepAshoreArrivalBtn = CreateButton(primaryBtnStrip.transform, "STEP ASHORE", new Color(0.14f, 0.62f, 0.42f), () =>
            {
                if (IsAshoreBlocked(out _)) return;
                _boundTradeState?.ClearRecentArrival();
                OnCommandSubmitted?.Invoke("+ship/leave");
            });
            ConfigureTopStripButtonLabel(_helmStepAshoreArrivalBtn);
            _helmStepAshoreArrivalBtn.gameObject.SetActive(false);

            _helmArrivalManifestBtn = CreateButton(primaryBtnStrip.transform, "CARGO / BIDS", new Color(0.18f, 0.42f, 0.56f), () =>
            {
                _boundTradeState?.ClearRecentArrival();
                OnCommandSubmitted?.Invoke("ui:open_ship_hold");
            });
            ConfigureTopStripButtonLabel(_helmArrivalManifestBtn);
            _helmArrivalManifestBtn.gameObject.SetActive(false);

            // Wave L: In-Transit Living Bridge Activity Quick-Buttons (Onboard Sim & Dest Market Prep)
            _helmTransitSimBtn = CreateButton(primaryBtnStrip.transform, "WALK TO SIM BAY", new Color(0.54f, 0.36f, 0.10f), () =>
            {
                if (_boundSpaceStage != null && (_boundSpaceStage.IsHullWrecked || _boundSpaceStage.IsDockingActive))
                    return;
                OnCommandSubmitted?.Invoke("ui:goto_engineering");
            });
            ConfigureTopStripButtonLabel(_helmTransitSimBtn);
            _helmTransitSimBtn.gameObject.SetActive(false);

            _helmTransitMarketBtn = CreateButton(primaryBtnStrip.transform, "MARKET PREP", new Color(0.16f, 0.40f, 0.54f), () =>
            {
                OnCommandSubmitted?.Invoke("ui:open_exchange");
            });
            ConfigureTopStripButtonLabel(_helmTransitMarketBtn);
            _helmTransitMarketBtn.gameObject.SetActive(false);

            // Wave 173: Dedicated aboard-ship low-fuel/stores resupply handoff button (keeps Wave 166 arrival button state distinct)
            _helmResupplyAshoreBtn = CreateButton(primaryBtnStrip.transform, "RESUPPLY ASHORE", new Color(0.62f, 0.40f, 0.10f), () =>
            {
                if (IsAshoreBlocked(out _)) return;
                OnCommandSubmitted?.Invoke("+ship/leave");
            });
            _helmResupplyAshoreLbl = _helmResupplyAshoreBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_helmResupplyAshoreBtn);
            _helmResupplyAshoreBtn.gameObject.SetActive(false);

            _helmCameraToggleBtn = CreateButton(primaryBtnStrip.transform, "ORBITAL VIEW", new Color(0.16f, 0.36f, 0.52f), () =>
            {
                OnCameraModeRequested?.Invoke(_helmShowingOrbitalCam ? CameraRigMode.ShipBridgeHolo : CameraRigMode.OrbitalExterior);
            });
            _helmCameraToggleLbl = _helmCameraToggleBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_helmCameraToggleBtn);

            _helmOpsToggleBtn = CreateButton(primaryBtnStrip.transform, "OPS / TAC ▸", new Color(0.18f, 0.24f, 0.34f), () =>
            {
                Overlays?.ToggleOpsDrawer();
                SyncHelmBarMode();
            });
            _helmOpsToggleLbl = _helmOpsToggleBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_helmOpsToggleBtn);

            // ---- ADVANCED MANUAL THRUST / EMCON / DOCKING CONTROLS (shown when OPS / TAC expanded) ----
            _helmStatusLabel = CreateText(_helmFlightBar.transform, "TORCH 0% | EMCON STANDARD", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.45f, 0.92f, 1f));
            SetRect(_helmStatusLabel.rectTransform, new Vector2(0f, 0f), new Vector2(0.22f, 1f), new Vector2(12f, 0f), Vector2.zero);

            var controlsRow = CreatePanel(_helmFlightBar.transform, "HelmControlsRow", new Vector2(0.22f, 0f), new Vector2(1f, 1f), new Vector2(6f, 4f), new Vector2(-8f, -4f), Color.clear);
            _helmControlsRow = controlsRow;
            var cvlg = controlsRow.AddComponent<VerticalLayoutGroup>();
            cvlg.spacing = 4f;
            cvlg.childControlWidth = true;
            cvlg.childControlHeight = true;
            cvlg.childForceExpandWidth = true;
            cvlg.childForceExpandHeight = true;

            var controlsRowTop = CreatePanel(controlsRow.transform, "HelmControlsRowTop", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.clear);
            var hlgTop = controlsRowTop.AddComponent<HorizontalLayoutGroup>();
            hlgTop.spacing = 4f;
            hlgTop.childControlWidth = true;
            hlgTop.childControlHeight = true;
            hlgTop.childForceExpandWidth = true;

            var controlsRowBot = CreatePanel(controlsRow.transform, "HelmControlsRowBottom", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.clear);
            var hlgBot = controlsRowBot.AddComponent<HorizontalLayoutGroup>();
            hlgBot.spacing = 4f;
            hlgBot.childControlWidth = true;
            hlgBot.childControlHeight = true;
            hlgBot.childForceExpandWidth = true;

            Button AddOpsCtrlBtn(Transform rowParent, string text, Color col, Action onClick, float flexW = 1f)
            {
                var b = CreateButton(rowParent, text, col, onClick);
                var lbl = b.GetComponentInChildren<Text>();
                if (lbl != null)
                {
                    lbl.resizeTextForBestFit = true;
                    lbl.resizeTextMinSize = 7;
                    lbl.resizeTextMaxSize = 10;
                    lbl.horizontalOverflow = HorizontalWrapMode.Wrap;
                }
                var le = b.gameObject.AddComponent<LayoutElement>();
                le.flexibleWidth = flexW;
                return b;
            }

            _helmThrust0Btn = AddOpsCtrlBtn(controlsRowTop.transform, "0%", new Color(0.22f, 0.24f, 0.28f), () => OnCommandSubmitted?.Invoke("helm:thrust:0"), 0.72f);
            _helmThrust35Btn = AddOpsCtrlBtn(controlsRowTop.transform, "35%", new Color(0.14f, 0.36f, 0.48f), () => OnCommandSubmitted?.Invoke("helm:thrust:350"), 0.72f);
            _helmThrust70Btn = AddOpsCtrlBtn(controlsRowTop.transform, "70%", new Color(0.16f, 0.46f, 0.56f), () => OnCommandSubmitted?.Invoke("helm:thrust:700"), 0.72f);
            _helmThrust100Btn = AddOpsCtrlBtn(controlsRowTop.transform, "100%", new Color(0.58f, 0.34f, 0.12f), () => OnCommandSubmitted?.Invoke("helm:thrust:1000"), 0.80f);
            _helmEmconGhostBtn = AddOpsCtrlBtn(controlsRowTop.transform, "GHOST", new Color(0.18f, 0.28f, 0.42f), () => OnCommandSubmitted?.Invoke("+helm/emcon ghost"), 0.88f);
            _helmEmconPassiveBtn = AddOpsCtrlBtn(controlsRowTop.transform, "PASSIVE", new Color(0.16f, 0.30f, 0.40f), () => OnCommandSubmitted?.Invoke("+helm/emcon passive"), 0.94f);
            _helmEmconStdBtn = AddOpsCtrlBtn(controlsRowTop.transform, "STD", new Color(0.16f, 0.34f, 0.38f), () => OnCommandSubmitted?.Invoke("+helm/emcon standard"), 0.70f);
            _helmEmconCombatBtn = AddOpsCtrlBtn(controlsRowTop.transform, "COMBAT", new Color(0.48f, 0.22f, 0.18f), () => OnCommandSubmitted?.Invoke("+helm/emcon combat"), 0.94f);
            _helmProgradeBtn = AddOpsCtrlBtn(controlsRowTop.transform, "PROGRADE", new Color(0.16f, 0.36f, 0.46f), () => OnCommandSubmitted?.Invoke("+helm/guidance prograde"), 1.04f);
            _helmRetroBtn = AddOpsCtrlBtn(controlsRowTop.transform, "RETRO", new Color(0.20f, 0.32f, 0.44f), () => OnCommandSubmitted?.Invoke("+helm/guidance retrograde"), 0.82f);
            _helmInterceptBtn = AddOpsCtrlBtn(controlsRowTop.transform, "INTERCEPT", new Color(0.38f, 0.28f, 0.16f), () => OnCommandSubmitted?.Invoke(TacSimSpaceCombatTactics.InterceptCommand), 1.04f);

            _helmMatchBtn = AddOpsCtrlBtn(controlsRowBot.transform, "MATCH", new Color(0.18f, 0.38f, 0.42f), () => OnCommandSubmitted?.Invoke(TacSimSpaceCombatTactics.MatchCommand), 0.82f);
            _helmBattleBtn = AddOpsCtrlBtn(controlsRowBot.transform, "BATTLE", new Color(0.56f, 0.20f, 0.18f), () =>
            {
                foreach (var cmd in TacSimSpaceCombatTactics.BuildSpaceDoctrinePresetCommands("combat_ready"))
                    OnCommandSubmitted?.Invoke(cmd);
            }, 0.86f);
            _helmSilentBtn = AddOpsCtrlBtn(controlsRowBot.transform, "SILENT", new Color(0.16f, 0.24f, 0.42f), () =>
            {
                foreach (var cmd in TacSimSpaceCombatTactics.BuildSpaceDoctrinePresetCommands("silent_running"))
                    OnCommandSubmitted?.Invoke(cmd);
            }, 0.84f);
            _helmScanBtn = AddOpsCtrlBtn(controlsRowBot.transform, "SCAN", new Color(0.16f, 0.44f, 0.34f), () => OnCommandSubmitted?.Invoke("+tac/scan"), 0.76f);
            var holoBtn = AddOpsCtrlBtn(controlsRowBot.transform, "HOLO: AUTO", new Color(0.18f, 0.36f, 0.56f), () => OnCommandSubmitted?.Invoke("ui:cycle_holo"), 1.10f);
            _holoModeBtnLabel = holoBtn.GetComponentInChildren<Text>();
            _helmDecoupleBtn = AddOpsCtrlBtn(controlsRowBot.transform, "DECOUPLE", new Color(0.24f, 0.30f, 0.44f), () => OnCommandSubmitted?.Invoke("+helm/decouple"), 1.00f);
            _helmAutopilotBtn = AddOpsCtrlBtn(controlsRowBot.transform, "AUTOPILOT", new Color(0.14f, 0.42f, 0.46f), () => OnCommandSubmitted?.Invoke(TacSimSpaceCombatTactics.BuildAutopilotCommand(AutopilotPort)), 1.04f);
            _helmRunPicketBtn = AddOpsCtrlBtn(controlsRowBot.transform, "RUN PICKET", new Color(0.52f, 0.20f, 0.18f), () =>
            {
                if (_twice.Press("+helm/run", string.Empty, _helmRunPicketBtn, "RUN PICKET", "CONFIRM RUN"))
                    OnCommandSubmitted?.Invoke("+helm/run");
            }, 1.12f);
            _helmDockBtn = AddOpsCtrlBtn(controlsRowBot.transform, "6-DOF Dock", new Color(0.16f, 0.42f, 0.52f), () => OnCommandSubmitted?.Invoke(_helmDockingActive ? "+helm/dock abort" : ResolveDockCommand()), 1.12f);
            _helmDockBtnLbl = _helmDockBtn.GetComponentInChildren<Text>();
            AddOpsCtrlBtn(controlsRowBot.transform, "◀ HIDE OPS", new Color(0.62f, 0.22f, 0.20f), () =>
            {
                Overlays?.SetOpsDrawerExpanded(false);
                SyncHelmBarMode();
            }, 1.35f);

            _helmStatusLabel.gameObject.SetActive(false);
            _helmControlsRow.SetActive(false);
            _helmFlightBar.SetActive(false);

            // Wave 201: Compact 9-sliced Bridge Holo-Tank Zoom & Flip-Burn Telemetry Strip (shown in ShipBridgeHolo mode)
            _bridgeHoloCtrlStrip = CreatePanel(parent, "BridgeHoloControlsStrip", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(452f, 148f), new Vector2(-16f, 180f), new Color(0.03f, 0.08f, 0.14f, 0.92f));
            _bridgeHoloReadoutText = CreateText(_bridgeHoloCtrlStrip.transform, "Bridge Holo · 1.6x · Solar Table", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.55f, 0.92f, 1f));
            _bridgeHoloReadoutText.supportRichText = true;
            SetRect(_bridgeHoloReadoutText.rectTransform, new Vector2(0f, 0f), new Vector2(0.56f, 1f), new Vector2(12f, 0f), new Vector2(-6f, 0f));

            var holoBtnsRow = CreatePanel(_bridgeHoloCtrlStrip.transform, "BridgeHoloBtnsRow", new Vector2(0.56f, 0f), new Vector2(1f, 1f), new Vector2(4f, 4f), new Vector2(-8f, -4f), Color.clear);
            var bhHlg = holoBtnsRow.AddComponent<HorizontalLayoutGroup>();
            bhHlg.spacing = 5f;
            bhHlg.childControlWidth = true;
            bhHlg.childControlHeight = true;
            bhHlg.childForceExpandWidth = true;

            _bridgeHoloZoomInBtn = CreateButton(holoBtnsRow.transform, "Zoom +", new Color(0.14f, 0.42f, 0.56f), () => OnCommandSubmitted?.Invoke("ui:holo_zoom_in"));
            ConfigureTopStripButtonLabel(_bridgeHoloZoomInBtn);
            _bridgeHoloZoomOutBtn = CreateButton(holoBtnsRow.transform, "Zoom -", new Color(0.14f, 0.34f, 0.48f), () => OnCommandSubmitted?.Invoke("ui:holo_zoom_out"));
            ConfigureTopStripButtonLabel(_bridgeHoloZoomOutBtn);
            var modeChipBtn = CreateButton(holoBtnsRow.transform, "Holo: Auto", new Color(0.18f, 0.32f, 0.50f), () => OnCommandSubmitted?.Invoke("ui:cycle_holo"));
            _bridgeHoloModeChipLabel = modeChipBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(modeChipBtn);
            _bridgeHoloResetBtn = CreateButton(holoBtnsRow.transform, "Reset", new Color(0.24f, 0.28f, 0.38f), () => OnCommandSubmitted?.Invoke("ui:holo_reset"));
            ConfigureTopStripButtonLabel(_bridgeHoloResetBtn);
            _bridgeHoloCtrlStrip.SetActive(false);
        }

        public bool IsBridgeHoloControlsVisible => _bridgeHoloCtrlStrip != null && _bridgeHoloCtrlStrip.activeSelf;
        public string BridgeHoloReadoutSnapshot => _bridgeHoloReadoutText != null ? _bridgeHoloReadoutText.text : string.Empty;
        public bool IsBridgeHoloZoomInInteractable => _bridgeHoloZoomInBtn != null && _bridgeHoloZoomInBtn.interactable;
        public bool IsBridgeHoloZoomOutInteractable => _bridgeHoloZoomOutBtn != null && _bridgeHoloZoomOutBtn.interactable;
        public void ClickBridgeHoloZoomInForTests() => _bridgeHoloZoomInBtn?.onClick.Invoke();
        public void ClickBridgeHoloZoomOutForTests() => _bridgeHoloZoomOutBtn?.onClick.Invoke();
        public void ClickBridgeHoloResetForTests() => _bridgeHoloResetBtn?.onClick.Invoke();

        public void UpdateBridgeHoloControlsStrip(bool visible, float zoomFactor, string modeLabel, TacSimTradeAndShipState trade)
        {
            if (_bridgeHoloCtrlStrip == null) return;
            _bridgeHoloCtrlStrip.SetActive(visible && !HelmState.IsQuiet);
            if (!visible) return;
            float clampedZoom = Mathf.Clamp(zoomFactor, 1f, 6.5f);
            if (_bridgeHoloZoomOutBtn != null)
                _bridgeHoloZoomOutBtn.interactable = clampedZoom > 1.02f;
            if (_bridgeHoloZoomInBtn != null)
                _bridgeHoloZoomInBtn.interactable = clampedZoom < 6.48f;
            string safeMode = string.IsNullOrEmpty(modeLabel) ? "Holo: Auto" : modeLabel;
            if (_bridgeHoloModeChipLabel != null)
                _bridgeHoloModeChipLabel.text = safeMode;
            if (_bridgeHoloReadoutText != null)
            {
                string mag = $"{Mathf.Clamp(zoomFactor, 1f, 6.5f):F1}x";
                if (trade != null && trade.IsOnPassage)
                {
                    float prog = trade.GetVoyageProgress01();
                    int pct = Mathf.RoundToInt(prog * 100f);
                    string dest = MushProtocol.EscapeUnityRichText(trade.VoyageDestination ?? "Corridor");
                    string flipCue = trade.FormatFlipBurnCountdown(Time.unscaledTime);
                    string phase = trade.VoyageFlight != null ? flipCue : ShipInteriorController.ClassifyTransitBurnPhase(prog);
                    string flipPart = trade.VoyageFlight != null ? string.Empty : !string.IsNullOrEmpty(flipCue) ? $" · Flip @ 50% · {flipCue}" : " · Flip @ 50%";
                    _bridgeHoloReadoutText.text = $"<color=#77EEFF>Bridge Holo · {mag} [Z]</color> · <color=#FFCC55>{phase}</color> ({pct}% → {dest}{flipPart})";
                }
                else
                {
                    _bridgeHoloReadoutText.text = $"<color=#77EEFF>Bridge Holo · {mag} [Z]</color> · [Z] / Scroll / +/- to zoom · RMB orbit · Click planet to plan";
                }
            }
        }

        public void SyncHelmBarMode()
        {
            bool opsOpen = Overlays != null && Overlays.IsOpsDrawerExpanded;
            if (_helmFlightBar != null)
            {
                var rt = _helmFlightBar.GetComponent<RectTransform>();
                if (rt != null)
                    rt.offsetMax = new Vector2(-16f, opsOpen ? 168f : 144f);
            }
            if (_bridgeHoloCtrlStrip != null)
            {
                var brt = _bridgeHoloCtrlStrip.GetComponent<RectTransform>();
                if (brt != null)
                {
                    brt.offsetMin = new Vector2(452f, opsOpen ? 172f : 148f);
                    brt.offsetMax = new Vector2(-16f, opsOpen ? 204f : 180f);
                }
            }
            if (_helmPrimaryRow != null) _helmPrimaryRow.SetActive(!opsOpen);
            if (_helmStatusLabel != null) _helmStatusLabel.gameObject.SetActive(opsOpen);
            if (_helmControlsRow != null) _helmControlsRow.SetActive(opsOpen);
            if (_helmOpsToggleLbl != null)
                _helmOpsToggleLbl.text = opsOpen ? "HIDE OPS ▾" : "OPS / TAC ▸";
        }

        /// <summary>What the arrival card says, at the helm and on foot. Empty when she has not just come in.</summary>
        private static string ArrivalMarkup(TacSimTradeAndShipState trade)
        {
            if (string.IsNullOrEmpty(trade?.RecentArrivalPort)) return string.Empty;
            string arrivalSub = trade.TryEstimateDestinationCargoPayout(trade.RecentArrivalPort, out var arrivalPayout)
                ? $"<color=#FFEE88>Sell {MushProtocol.EscapeUnityRichText(arrivalPayout.ItemSummary)} (~{arrivalPayout.EstimatedGrossMinor / 100}cr) ashore</color>"
                : "Step ashore to trade or turn in";
            return $"<color=#55FFAA><b>ARRIVED</b></color>  ·  Docked at {MushProtocol.EscapeUnityRichText(trade.RecentArrivalPort)}  ·  {arrivalSub}";
        }

        public void UpdateVoyageTransitBar(TacSimTradeAndShipState trade, bool isOrbitalCamera, float unscaledTimeS, SpaceFlightController space = null)
        {
            _helmShowingOrbitalCam = isOrbitalCamera;
            RefreshTopBarShipVitals();
            if (_helmFlightBar == null || !_helmFlightBar.activeSelf) return;
            SyncHelmBarMode();

            var sp = space ?? _boundSpaceStage;
            bool spaceWrecked = sp != null && sp.IsHullWrecked;
            bool dockingActive = sp != null && sp.IsDockingActive;
            bool hasTorpThreat = sp != null && sp.IncomingTorpedoCount > 0;
            bool lockedIsDerelict = false;
            bool lockedNonThreat = sp != null && sp.IsLockedContactDerelictOrFriendly(out lockedIsDerelict);
            string lockThreatLabel = sp != null
                ? (sp.ActiveLock != null
                    ? (!string.IsNullOrEmpty(sp.ActiveLock.Label) ? sp.ActiveLock.Label : sp.ActiveLock.ShipId)
                    : (sp.LockedContactId ?? string.Empty))
                : string.Empty;

            if (_helmCameraToggleLbl != null)
                _helmCameraToggleLbl.text = isOrbitalCamera
                    ? ((hasTorpThreat && !spaceWrecked) ? "BATTLE STATIONS" : "BRIDGE VIEW")
                    : "ORBITAL VIEW";

            bool underWay = trade != null && trade.IsAwayOrCleared;
            bool onPassage = trade != null && trade.IsOnPassage;
            if (_helmTransitProgressRoot != null)
                _helmTransitProgressRoot.SetActive(onPassage);

            if (underWay)
            {
                IsHelmPreflightLowFuelWarning = false;
                float prog01 = trade.GetVoyageProgress01(unscaledTimeS);
                int pct = Mathf.RoundToInt(prog01 * 100f);
                var flight = trade.VoyageFlight;
                SpaceFlightController.ComputeFlipBurnTelemetry(false, prog01, out var burnPhase, out _, out _, flight);
                // The words of the plan say what comes next, too.
                string phaseTag = flight?.Words(prog01) ?? SpaceFlightController.FormatOrbitalBurnPhaseTag(burnPhase);
                float brakes01 = flight?.LastBrake01 ?? 0.5f;
                string phaseHex = burnPhase == OrbitalBurnPhase.FlipTurnover
                        ? "#FFCC44"
                        : burnPhase == OrbitalBurnPhase.BrakingBurn
                            ? "#FF9955"
                            : burnPhase == OrbitalBurnPhase.FinalApproach
                                ? "#55FFAA"
                                : "#66DDFF";
                if (_helmPrimarySummaryText != null)
                {
                    string flipCountdown = onPassage && flight == null && burnPhase == OrbitalBurnPhase.AccelBurn
                        ? trade.FormatFlipBurnCountdown(unscaledTimeS)
                        : string.Empty;
                    string flipNote = !string.IsNullOrEmpty(flipCountdown)
                        ? $"  ·  <color=#FFCC55>{flipCountdown}</color>"
                        : string.Empty;
                    string combatAlertNote = spaceWrecked
                        ? "  ·  <color=#FF5544><b>HULL WRECKED</b></color>"
                        : (hasTorpThreat
                            ? $"  ·  <color=#FF5544><b>INCOMING TORP ({sp.IncomingTorpedoCount}){(sp.MinTorpedoTtiSeconds >= 0 ? $" T-{sp.MinTorpedoTtiSeconds}s" : string.Empty)}</b></color>"
                            : (!string.IsNullOrEmpty(lockThreatLabel)
                                ? (lockedIsDerelict
                                    ? $"  ·  <color=#55EEAA><b>HULK: {MushProtocol.EscapeUnityRichText(lockThreatLabel)}</b></color>"
                                    : (lockedNonThreat
                                        ? $"  ·  <color=#66CCFF><b>ALLY: {MushProtocol.EscapeUnityRichText(lockThreatLabel)}</b></color>"
                                        : $"  ·  <color=#FFAA44><b>LOCK: {MushProtocol.EscapeUnityRichText(lockThreatLabel)}</b></color>"))
                                : string.Empty));
                    string phaseNote = onPassage ? $"<color={phaseHex}>{phaseTag}</color> <color=#A8C8DE>({pct}%)</color>  ·  " : string.Empty;
                    // The card of the ship says the leg and the fuel, and the sheet of the ship the cargo and the delay of the relay.
                    string where = onPassage ? TacSimVoyageStrip.ShortLine(trade, unscaledTimeS) : TacSimVoyageStrip.Line(trade, unscaledTimeS);
                    _helmPrimarySummaryText.text = $"{phaseNote}<b>{MushProtocol.EscapeUnityRichText(where)}</b>{combatAlertNote}{flipNote}";
                }
                if (_helmTransitProgressFillRt != null)
                {
                    float frac = Mathf.Clamp(prog01, 0.03f, 1f);
                    _helmTransitProgressFillRt.anchorMax = new Vector2(frac, 1f);
                }
                if (_helmTransitProgressFillImg != null)
                {
                    _helmTransitProgressFillImg.color = burnPhase == OrbitalBurnPhase.FlipTurnover
                        ? new Color(0.98f, 0.72f, 0.16f, 0.96f)
                        : burnPhase == OrbitalBurnPhase.BrakingBurn
                            ? new Color(0.98f, 0.56f, 0.24f, 0.95f)
                            : burnPhase == OrbitalBurnPhase.FinalApproach
                                ? new Color(0.24f, 0.90f, 0.58f, 0.95f)
                                : new Color(0.24f, 0.86f, 1f, 0.95f);
                }
                if (_helmTransitFlipMarkerImg != null)
                {
                    _helmTransitFlipMarkerImg.rectTransform.anchorMin = new Vector2(brakes01 - 0.005f, 0f);
                    _helmTransitFlipMarkerImg.rectTransform.anchorMax = new Vector2(brakes01 + 0.005f, 1f);
                    // Late on the bar the label has its room before the mark.
                    bool late = brakes01 > 0.6f;
                    _helmTransitFlipLabel.alignment = late ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft;
                    SetRect(_helmTransitFlipLabel.rectTransform, new Vector2(late ? 0f : brakes01 + 0.005f, 0f), new Vector2(late ? brakes01 - 0.005f : 1f, 1f),
                        new Vector2(late ? 0f : 4f, 0f), new Vector2(late ? -4f : 0f, 0f));
                    _helmTransitFlipMarkerImg.color = prog01 >= brakes01
                        ? new Color(1f, 1f, 1f, 0.92f)
                        : new Color(1f, 0.84f, 0.22f, 0.92f);
                    // Ahead of the ship only: behind her the bar is filled under the words.
                    _helmTransitFlipLabel.gameObject.SetActive(prog01 < (late ? 0.4f : brakes01));
                }
                if (_helmPlanPrimaryBtn != null) _helmPlanPrimaryBtn.gameObject.SetActive(false);
                if (_helmDepartPrimaryBtn != null) _helmDepartPrimaryBtn.gameObject.SetActive(false);
                if (_helmStepAshoreArrivalBtn != null) _helmStepAshoreArrivalBtn.gameObject.SetActive(false);
                if (_helmArrivalManifestBtn != null) _helmArrivalManifestBtn.gameObject.SetActive(false);
                if (_helmTransitSimBtn != null)
                {
                    _helmTransitSimBtn.gameObject.SetActive(true);
                    _helmTransitSimBtn.interactable = !(_boundSpaceStage != null && (_boundSpaceStage.IsHullWrecked || _boundSpaceStage.IsDockingActive));
                }
                if (_helmTransitMarketBtn != null) _helmTransitMarketBtn.gameObject.SetActive(true);
                if (_helmResupplyAshoreBtn != null) _helmResupplyAshoreBtn.gameObject.SetActive(false);
                if (_helmCameraToggleBtn != null) _helmCameraToggleBtn.gameObject.SetActive(true);
            }
            else
            {
                bool hasRecentArrival = trade != null && !string.IsNullOrEmpty(trade.RecentArrivalPort);
                string destCode = hasRecentArrival || trade == null || trade.HasActiveVoyage ? null : BoundPort;
                // Without a port that somebody picked both buttons lead to the sailing desk, and none of them names a port.
                string destShort = (destCode ?? DepartsFor)?.ToUpperInvariant();
                var voyage = destCode != null ? trade.Passages.To(destCode) : new TacSimPassage();
                IsHelmPreflightLowFuelWarning = voyage.IsShort;
                bool refused = voyage.CanDepart == false;

                if (_helmPrimarySummaryText != null)
                {
                    if (spaceWrecked)
                    {
                        _helmPrimarySummaryText.text = "<color=#FF5544><b>HULL WRECKED</b></color>  ·  Drive and departure offline";
                    }
                    else if (dockingActive)
                    {
                        _helmPrimarySummaryText.text = "<color=#55DDFF><b>6-DOF DOCKING ACTIVE</b></color>  ·  Complete or abort collar approach";
                    }
                    else if (hasRecentArrival)
                    {
                        _helmPrimarySummaryText.text = ArrivalMarkup(trade);
                    }
                    else if (trade != null && trade.IsOnPad && QuestJournal != null && QuestJournal.TryGetPadAct(out var padAct) && padAct.Words.Length > 0)
                    {
                        _helmPrimarySummaryText.text = $"<color=#66EEAA>{MushProtocol.EscapeUnityRichText($"{trade.VoyageLine}  ·  {padAct.Words}")}</color>";
                    }
                    else if (destCode != null)
                    {
                        _helmPrimarySummaryText.text = TacSimQuestJournal.DepartureMarkup(trade, destCode);
                    }
                    else
                    {
                        string holdTxt = trade != null
                            ? $"HOLD {trade.HoldMassTonnes}/{trade.HoldMassLimitTonnes}t · FUEL {trade.TankTonnes}/{trade.TankLimitTonnes}t · STORES {trade.StoresCrewDays}d"
                            : "DOCKED AT BERTH";
                        string where = trade != null ? MushProtocol.EscapeUnityRichText(trade.VoyageLine) + "  ·  " : string.Empty;
                        _helmPrimarySummaryText.text = $"<color=#66EEAA>{where}{holdTxt}</color>";
                    }
                }
                if (_helmStepAshoreArrivalBtn != null) _helmStepAshoreArrivalBtn.gameObject.SetActive(hasRecentArrival);
                if (_helmArrivalManifestBtn != null) _helmArrivalManifestBtn.gameObject.SetActive(hasRecentArrival);
                if (_helmTransitSimBtn != null) _helmTransitSimBtn.gameObject.SetActive(false);
                if (_helmTransitMarketBtn != null) _helmTransitMarketBtn.gameObject.SetActive(false);
                if (_helmResupplyAshoreBtn != null) _helmResupplyAshoreBtn.gameObject.SetActive(IsHelmPreflightLowFuelWarning && !trade.IsOnPad);
                if (_helmPlanPrimaryBtn != null) _helmPlanPrimaryBtn.gameObject.SetActive(true);
                if (_helmPlanPrimaryLbl != null) _helmPlanPrimaryLbl.text = destShort == null ? "Plan" : $"PLAN: {destShort}";
                if (_helmDepartPrimaryBtn != null)
                {
                    _helmDepartPrimaryBtn.gameObject.SetActive(true);
                    _helmDepartPrimaryBtn.interactable = !spaceWrecked && !dockingActive && !refused;
                    var departImg = _helmDepartPrimaryBtn.GetComponent<Image>();
                    if (departImg != null)
                    {
                        departImg.color = spaceWrecked
                            ? new Color(0.46f, 0.14f, 0.14f)
                            : (dockingActive
                                ? new Color(0.18f, 0.34f, 0.44f)
                                : (refused
                                    ? new Color(0.58f, 0.34f, 0.08f)
                                    : new Color(0.20f, 0.40f, 0.58f)));
                    }
                }
                if (_helmDepartPrimaryLbl != null)
                {
                    _helmDepartPrimaryLbl.text = spaceWrecked
                        ? "HULL WRECKED"
                        : (dockingActive
                            ? "DOCKING ACTIVE"
                            : (refused
                                ? $"{voyage.Tag} -> {destShort}"
                                : destShort == null ? "Depart"
                                : $"Depart -> {destShort}".ToUpperInvariant()));
                }
                if (_helmCameraToggleBtn != null) _helmCameraToggleBtn.gameObject.SetActive(false);
            }
        }

        public void UpdateBridgeHoloModeLabel(string modeLabel)
        {
            if (_holoModeBtnLabel != null)
                _holoModeBtnLabel.text = string.IsNullOrEmpty(modeLabel) ? "HOLO: AUTO" : modeLabel;
            if (_bridgeHoloModeChipLabel != null)
                _bridgeHoloModeChipLabel.text = string.IsNullOrEmpty(modeLabel) ? "Holo: Auto" : modeLabel;
        }

        public void UpdateHelmStatus(float throttlePermille, string emconPosture, SpaceFlightController space = null)
        {
            if (_helmStatusLabel == null) return;
            var sp = space ?? _boundSpaceStage;
            bool isWrecked = sp != null && sp.IsHullWrecked;
            int pct = isWrecked ? 0 : Mathf.RoundToInt(Mathf.Clamp(throttlePermille, 0f, 1000f) * 0.1f);
            string emNorm = string.IsNullOrEmpty(emconPosture) ? "standard" : emconPosture.Trim().ToLowerInvariant();
            string em = string.IsNullOrEmpty(emconPosture) ? "STD" : emconPosture.ToUpperInvariant();
            string etaPrefix = (_boundTradeState != null && _boundTradeState.IsAwayOrCleared)
                ? $"{_boundTradeState.VoyageLine} | "
                : string.Empty;
            bool isDryDv = sp != null && sp.HasDeltaV && sp.DeltaVMps <= 0;
            string drySuffix = isDryDv ? " | 0 dV" : string.Empty;
            // In a bubble the label gives the server's reason against INTERCEPT.
            string flightMode = sp != null ? sp.FlightMode : string.Empty;
            string noGuidance = flightMode == "bubble"
                ? MushProtocol.EscapeUnityRichText(sp.OrderGate(TacSimSpaceCombatTactics.InterceptCommand).Reason ?? string.Empty)
                : flightMode == "cluster" ? "NO GUIDANCE AT CLUSTER"
                : flightMode == "passage" ? "DECOUPLE FOR GUIDANCE"
                : string.Empty;
            string guidanceSuffix = noGuidance.Length > 0 ? $" | {noGuidance}" : string.Empty;
            _helmStatusLabel.text = isWrecked
                ? $"{etaPrefix}HULL WRECKED | SYSTEMS OFFLINE"
                : $"{etaPrefix}TORCH {pct}% | EMCON {em}{drySuffix}{guidanceSuffix}";

            bool isDocking = sp != null && sp.IsDockingActive;
            _helmDockingActive = isDocking;
            TacSimOrderButton.Show(_helmThrust0Btn, sp, "+helm/thrust 0", also: pct > 0 || (sp != null && sp.CanCutThrust), keepPlace: true);
            TacSimOrderButton.Show(_helmThrust35Btn, sp, "+helm/thrust 350", keepPlace: true);
            TacSimOrderButton.Show(_helmThrust70Btn, sp, "+helm/thrust 700", keepPlace: true);
            TacSimOrderButton.Show(_helmThrust100Btn, sp, "+helm/thrust 1000", keepPlace: true);
            TacSimOrderButton.Show(_helmProgradeBtn, sp, "+helm/guidance prograde");
            TacSimOrderButton.Show(_helmRetroBtn, sp, "+helm/guidance retrograde");
            TacSimOrderButton.Show(_helmInterceptBtn, sp, TacSimSpaceCombatTactics.InterceptCommand);
            TacSimOrderButton.Show(_helmMatchBtn, sp, TacSimSpaceCombatTactics.MatchCommand);
            TacSimOrderButton.Show(_helmBattleBtn, sp, TacSimSpaceCombatTactics.BuildSpaceDoctrinePresetCommands("combat_ready"));
            TacSimOrderButton.Show(_helmSilentBtn, sp, TacSimSpaceCombatTactics.BuildSpaceDoctrinePresetCommands("silent_running"));
            TacSimOrderButton.Show(_helmScanBtn, sp, "+tac/scan");
            TacSimOrderButton.Show(_helmDecoupleBtn, sp, "+helm/decouple");
            TacSimOrderButton.Show(_helmAutopilotBtn, sp, "+helm/autopilot");
            TacSimOrderButton.Show(_helmRunPicketBtn, sp, "+helm/run");
            if (_helmTransitSimBtn != null) _helmTransitSimBtn.interactable = !isWrecked && !isDocking;

            TacSimOrderButton.Show(_helmDockBtn, sp, isDocking ? "+helm/dock abort" : ResolveDockCommand());
            if (_helmDockBtnLbl != null)
                _helmDockBtnLbl.text = isDocking ? "ABORT DOCK" : (isWrecked ? "HULL WRECKED" : "6-DOF Dock");
            if (_helmDockBtn != null && _helmDockBtn.GetComponent<Image>() != null)
                _helmDockBtn.GetComponent<Image>().color = isDocking
                    ? new Color(0.68f, 0.20f, 0.18f)
                    : (isWrecked ? new Color(0.36f, 0.14f, 0.14f) : new Color(0.16f, 0.42f, 0.52f));

            void TintEmcon(Button btn, string posture, Color activeCol, Color idleCol)
            {
                if (btn == null) return;
                TacSimOrderButton.Show(btn, sp, "+helm/emcon " + posture, keepPlace: true);
                bool active = emNorm == posture || (emNorm == "std" && posture == "standard");
                var img = btn.GetComponent<Image>();
                if (img != null) img.color = (btn.interactable && active) ? activeCol : idleCol;
            }
            TintEmcon(_helmEmconGhostBtn, "ghost", new Color(0.28f, 0.56f, 0.82f), new Color(0.18f, 0.28f, 0.42f));
            TintEmcon(_helmEmconPassiveBtn, "passive", new Color(0.24f, 0.58f, 0.72f), new Color(0.16f, 0.30f, 0.40f));
            TintEmcon(_helmEmconStdBtn, "standard", new Color(0.22f, 0.62f, 0.66f), new Color(0.16f, 0.34f, 0.38f));
            TintEmcon(_helmEmconCombatBtn, "combat", new Color(0.76f, 0.28f, 0.20f), new Color(0.48f, 0.22f, 0.18f));
        }

        private Button ResolveHelmOpsButtonForTests(string key) => (key ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "0%" => _helmThrust0Btn,
            "35%" => _helmThrust35Btn,
            "70%" => _helmThrust70Btn,
            "100%" => _helmThrust100Btn,
            "ghost" => _helmEmconGhostBtn,
            "passive" => _helmEmconPassiveBtn,
            "std" => _helmEmconStdBtn,
            "combat" => _helmEmconCombatBtn,
            "prograde" => _helmProgradeBtn,
            "retro" => _helmRetroBtn,
            "intercept" => _helmInterceptBtn,
            "match" => _helmMatchBtn,
            "autopilot" => _helmAutopilotBtn,
            "run_picket" => _helmRunPicketBtn,
            "dock" => _helmDockBtn,
            "sim" => _helmTransitSimBtn,
            _ => null
        };

        public bool GetHelmOpsButtonInteractableForTests(string key)
        {
            var btn = ResolveHelmOpsButtonForTests(key);
            return btn != null && btn.interactable;
        }

        public string GetHelmOpsButtonLabelForTests(string key)
        {
            var btn = ResolveHelmOpsButtonForTests(key);
            var lbl = btn != null ? btn.GetComponentInChildren<Text>() : null;
            return lbl != null ? lbl.text : string.Empty;
        }

        public void ClickHelmOpsButtonForTests(string key)
        {
            var btn = ResolveHelmOpsButtonForTests(key);
            if (btn != null && btn.interactable)
                btn.onClick.Invoke();
        }
    }
}
