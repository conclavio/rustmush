using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TacSim.Net;
using TacSim.Space;
using TacSim.World;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// Interactive Solar System Holo-Orrery &amp; Astrogation Modal (`[M] STAR CHART`).
    /// Renders live `sky.chart` ephemeris keyframes with logarithmic orbital spacing, 3D tiltable/rotatable
    /// ecliptic projection, 3/6/12/24 light-minute rings, multi-leg trade corridor arcs, launch windows,
    /// and one-click authoritative navigation orders (`+ship/plan`, `+ship/order depart`, `+chart`).
    /// </summary>
    public sealed class TacSimSolarSystemMap : MonoBehaviour
    {
        public event Action OnRefreshChartRequested;
        public event Action<string> OnCommandRequested;
        public event Action<string> OnOpenSailingPlanRequested;
        public event Action OnOpenGroundChartRequested;
        public event Action<IReadOnlyList<string>> OnTurnaroundCommandsRequested;
        public event Action OnOpenExchangeRequested;

        public bool IsOpen => _overlay != null && _overlay.activeSelf;
        public TacSimSolarChartFrame CurrentFrame { get; private set; }
        public string SelectedBodyId { get; private set; }
        public string SelectedPortId { get; private set; }
        public enum OrbitalClusterZoneFilter
        {
            All = 0,
            Core = 1,
            Frontier = 2
        }

        public string SelectedClusterId { get; private set; } = string.Empty;
        public OrbitalClusterZoneFilter ClusterZoneFilter { get; private set; } = OrbitalClusterZoneFilter.All;
        public int VisibleClusterCountSnapshot => _cachedClusters.Count;
        public string BestBeltClusterIdSnapshot { get; private set; } = string.Empty;
        public string BestBeltRecommendationSnapshot { get; private set; } = string.Empty;
        public string ClusterZoneButtonLabelSnapshot => _clusterZoneBtnLbl != null ? _clusterZoneBtnLbl.text : string.Empty;
        public string OrbitalClustersSummarySnapshot { get; private set; } = string.Empty;
        public bool IsClusterAutopilotVisible => _clusterAutopilotBtn != null && _clusterAutopilotBtn.gameObject.activeSelf;
        public bool IsClusterAutopilotInteractable => _clusterAutopilotBtn != null && _clusterAutopilotBtn.gameObject.activeSelf && _clusterAutopilotBtn.interactable;
        public string ClusterAutopilotButtonLabelSnapshot => _clusterAutopilotBtnLbl != null ? _clusterAutopilotBtnLbl.text : string.Empty;
        public bool TriggerClusterAutopilotForTests()
        {
            if (_clusterAutopilotBtn == null || !_clusterAutopilotBtn.gameObject.activeSelf || !_clusterAutopilotBtn.interactable)
                return false;
            _clusterAutopilotBtn.onClick.Invoke();
            return true;
        }
        /// <summary>Review T-15: Selects the top-ranked cluster and invokes the live Belt Autopilot button.</summary>
        public bool TriggerBestBeltAutopilotForTests()
        {
            if (_cachedClusters.Count == 0) return false;
            SelectOrbitalCluster(_cachedClusters[0].ClusterId);
            return TriggerClusterAutopilotForTests();
        }
        public void SetClusterZoneFilter(OrbitalClusterZoneFilter filter)
        {
            ClusterZoneFilter = filter;
            RebuildSidebarList();
            RefreshSelectedDossier();
        }
        public OrbitalClusterZoneFilter CycleClusterZoneFilter()
        {
            var next = (OrbitalClusterZoneFilter)(((int)ClusterZoneFilter + 1) % 3);
            SetClusterZoneFilter(next);
            return ClusterZoneFilter;
        }
        public string ClusterLicenseStatusSnapshot { get; private set; } = string.Empty;
        public bool IsClusterLicenseButtonVisible => _clusterLicenseBtn != null && _clusterLicenseBtn.gameObject.activeSelf;
        public bool IsClusterLicenseButtonInteractable => _clusterLicenseBtn != null && _clusterLicenseBtn.gameObject.activeSelf && _clusterLicenseBtn.interactable;
        public string ClusterLicenseButtonLabelSnapshot => _clusterLicenseBtnLbl != null ? _clusterLicenseBtnLbl.text : string.Empty;
        public bool IsClusterLicenseArmed => _twice.IsArmed(_activeClusterLicenseCmd, _clusterLicenseState);
        public bool TriggerClusterLicenseForTests() => TriggerClusterLicenseAction();
        public bool IsTilted3D => _tiltDeg > 5f;
        public float Zoom => _zoom;
        public bool LastOrreryHasQuestDestinationRing { get; private set; }
        public string QuestDestinationPortId { get; private set; } = string.Empty;
        public string QuestDestinationPortLabel { get; private set; } = string.Empty;
        public string QuestMiningBodyId { get; private set; } = string.Empty;
        public string QuestFocusButtonLabelSnapshot => _questFocusBtnLbl != null ? _questFocusBtnLbl.text : string.Empty;
        public bool GroundChartQuestHighlighted { get; private set; }
        public string GroundChartButtonLabel => _groundBtnLbl != null ? _groundBtnLbl.text : string.Empty;
        public string FirstSidebarRouteLabelSnapshot { get; private set; } = string.Empty;
        public string BestSellRoutePortId { get; private set; } = string.Empty;
        public string SidebarRoutesSummarySnapshot { get; private set; } = string.Empty;
        public bool IsArrivedAtQuestDestination { get; private set; }
        public string DossierSnapshot => _dossierText != null ? _dossierText.text : string.Empty;
        public bool PreflightFuelReady { get; private set; }
        public bool PreflightStoresReady { get; private set; }
        public bool IsDepartButtonInteractable => _departBtn != null && _departBtn.interactable;
        public bool IsPlotCourseInteractable => _plotBtn != null && _plotBtn.interactable;
        public string DepartButtonLabelSnapshot => _departBtnLbl != null ? _departBtnLbl.text : string.Empty;
        public bool HasInlineTurnaroundFix => _pfFixBtn != null && _pfFixBtn.gameObject.activeSelf;
        public string InlineFixButtonLabelSnapshot => _pfFixBtnLbl != null ? _pfFixBtnLbl.text : string.Empty;
        public string PreflightDrawerSnapshot =>
            $"{(_pfFuelPillText != null ? _pfFuelPillText.text : string.Empty)} | " +
            $"{(_pfStoresPillText != null ? _pfStoresPillText.text : string.Empty)} | " +
            $"{(_pfHoldPillText != null ? _pfHoldPillText.text : string.Empty)}";

        private const int TexSize = 512;

        private Font _font;
        private TacSimQuestJournal _questJournal;
        private TacSimTradeAndShipState _boundTradeState;
        private SpaceFlightController _boundSpaceStage;
        private GameObject _overlay;
        private Text _headingText;
        private Text _captionText;
        private Text _dossierText;
        private RawImage _orreryImage;
        private RectTransform _orreryRect;
        private Transform _labelsLayer;
        private Transform _routeListRoot;
        private Texture2D _orreryTex;
        private Color32[] _pixels;

        private Image _tiltBtnImg;
        private Image _lagBtnImg;
        private Image _routesBtnImg;
        private Button _groundBtn;
        private Image _groundBtnImg;
        private Text _groundBtnLbl;
        private Button _clusterZoneBtn;
        private Image _clusterZoneBtnImg;
        private Text _clusterZoneBtnLbl;
        private Button _clusterAutopilotBtn;
        private Image _clusterAutopilotBtnImg;
        private Text _clusterAutopilotBtnLbl;
        private string _activeClusterAutopilotCmd = string.Empty;
        private Button _clusterLicenseBtn;
        private Image _clusterLicenseBtnImg;
        private Text _clusterLicenseBtnLbl;
        /// <summary>The second press of BUY LICENSE.</summary>
        private readonly TacSimSecondPress _twice = new TacSimSecondPress();
        private string _clusterLicenseState = string.Empty;
        private string _activeClusterLicenseCmd = string.Empty;
        private readonly List<TacSimTradeAndShipState.OrbitalMiningClusterSummary> _allClusters = new List<TacSimTradeAndShipState.OrbitalMiningClusterSummary>();
        private readonly List<TacSimTradeAndShipState.OrbitalMiningClusterSummary> _cachedClusters = new List<TacSimTradeAndShipState.OrbitalMiningClusterSummary>();
        private Button _questFocusBtn;
        private Text _questFocusBtnLbl;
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

        private readonly List<Text> _bodyLabelPool = new List<Text>();

        private float _tiltDeg = 38f;
        private float _yawDeg = -18f;
        private float _zoom = 1.0f;
        private Vector2 _panUv = Vector2.zero;
        private bool _showLagRings = true;
        private bool _showRoutes = true;
        private bool _dirty = true;
        // The chart selects a route by itself when it opens. An order to depart needs one that the player picked.
        private bool _routePicked;
        // The pick ends with the trip, so it goes when a voyage starts and when it is over.
        private bool _underWay;
        // The port that FocusPort was asked for. The frame at hand may be from before a trip, so the next one decides.
        private string _focusAwaitsFrame;
        // A trade update came while the chart was closed. It is drawn once, when the chart opens.
        private bool _staleWhileClosed;
        private bool _needsRigRecovery;
        private bool _oreHoldReady;
        private string _statusMessage;
        private float _pulsePhase;
        private float _nextAnimRedrawAt;

        private sealed class OrreryPointerRelay : MonoBehaviour, IPointerClickHandler, IDragHandler, IScrollHandler
        {
            public TacSimSolarSystemMap Owner;
            public void OnPointerClick(PointerEventData eventData) => Owner?.HandleOrreryClick(eventData);
            public void OnDrag(PointerEventData eventData) => Owner?.HandleOrreryDrag(eventData);
            public void OnScroll(PointerEventData eventData) => Owner?.HandleOrreryScroll(eventData);
        }

        public void BuildModal(Transform canvasRoot, Font sharedFont)
        {
            _font = sharedFont != null ? sharedFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (_overlay != null)
            {
                if (Application.isPlaying) Destroy(_overlay);
                else DestroyImmediate(_overlay);
                _overlay = null;
            }
            _bodyLabelPool.Clear();

            _overlay = CreatePanel(
                canvasRoot,
                "SolarSystemMapOverlay",
                Vector2.zero,
                Vector2.one,
                Vector2.zero,
                Vector2.zero,
                new Color(0.01f, 0.02f, 0.05f, 0.86f));

            var card = CreatePanel(
                _overlay.transform,
                "SolarSystemMapCard",
                new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f),
                new Vector2(-540f, -330f),
                new Vector2(540f, 330f),
                new Color(0.04f, 0.07f, 0.12f, 0.99f));

            _headingText = CreateText(card.transform, "SOLAR SYSTEM HOLO-ORRERY  //  WAITING FOR LIVE SKY CHART...", 18, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.45f, 0.92f, 1f));
            SetRect(_headingText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(20f, -44f), new Vector2(-240f, -8f));

            var refreshBtn = CreateButton(card.transform, "REFRESH SKY", new Color(0.14f, 0.40f, 0.50f), () => OnRefreshChartRequested?.Invoke());
            SetRect(refreshBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-236f, -42f), new Vector2(-124f, -10f));

            var closeBtn = CreateButton(card.transform, "CLOSE [ESC]", new Color(0.45f, 0.16f, 0.18f), () => SetOpen(false));
            SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-116f, -42f), new Vector2(-14f, -10f));

            // Left pane: Interactive 512x512 Holo-Orrery viewport + toolbar
            var leftPane = CreatePanel(card.transform, "OrreryPane", new Vector2(0f, 0f), new Vector2(0.58f, 1f), new Vector2(16f, 14f), new Vector2(-8f, -52f), new Color(0.02f, 0.04f, 0.07f, 0.96f));

            var toolbar = CreatePanel(leftPane.transform, "OrreryToolbar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -36f), new Vector2(-8f, -6f), Color.clear);
            var tbHlg = toolbar.AddComponent<HorizontalLayoutGroup>();
            tbHlg.spacing = 6f;
            tbHlg.childControlWidth = true;
            tbHlg.childControlHeight = true;
            tbHlg.childForceExpandWidth = true;

            _tiltBtnImg = CreateButton(toolbar.transform, "3D TILT", new Color(0.20f, 0.52f, 0.72f), ToggleTiltMode).GetComponent<Image>();
            _lagBtnImg = CreateButton(toolbar.transform, "LAG RINGS", new Color(0.20f, 0.52f, 0.72f), ToggleLagRings).GetComponent<Image>();
            _routesBtnImg = CreateButton(toolbar.transform, "ROUTES", new Color(0.20f, 0.52f, 0.72f), ToggleRoutes).GetComponent<Image>();
            CreateButton(toolbar.transform, "ZOOM -", new Color(0.14f, 0.26f, 0.38f), () => AdjustZoom(-0.25f));
            CreateButton(toolbar.transform, "ZOOM +", new Color(0.14f, 0.26f, 0.38f), () => AdjustZoom(+0.25f));
            CreateButton(toolbar.transform, "RESET", new Color(0.22f, 0.26f, 0.34f), ResetView);

            // Dedicated quick-jump row so longer quest/ground labels (`GROUND [G]: CARBON`, `QUEST [3/7]: STICKNEY`) never wrap or clip.
            var quickBar = CreatePanel(leftPane.transform, "OrreryQuickBar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -68f), new Vector2(-8f, -40f), Color.clear);
            var qbHlg = quickBar.AddComponent<HorizontalLayoutGroup>();
            qbHlg.spacing = 6f;
            qbHlg.childControlWidth = true;
            qbHlg.childControlHeight = true;
            qbHlg.childForceExpandWidth = true;

            _groundBtn = CreateButton(quickBar.transform, "GROUND [G]", new Color(0.14f, 0.44f, 0.38f), () => OnOpenGroundChartRequested?.Invoke());
            _groundBtnImg = _groundBtn.GetComponent<Image>();
            _groundBtnLbl = _groundBtn.GetComponentInChildren<Text>();
            _questFocusBtn = CreateButton(quickBar.transform, "QUEST", new Color(0.56f, 0.40f, 0.10f), () => FocusQuestDestinationPort());
            _questFocusBtnLbl = _questFocusBtn.GetComponentInChildren<Text>();
            _questFocusBtn.gameObject.SetActive(false);

            var viewportGo = new GameObject("OrreryViewport", typeof(RectTransform), typeof(RawImage));
            viewportGo.transform.SetParent(leftPane.transform, false);
            _orreryRect = viewportGo.GetComponent<RectTransform>();
            SetRect(_orreryRect, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(8f, 28f), new Vector2(-8f, -74f));

            _orreryTex = new Texture2D(TexSize, TexSize, TextureFormat.RGBA32, false)
            {
                name = "TacSimSolarOrreryTex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            _pixels = new Color32[TexSize * TexSize];
            _orreryImage = viewportGo.GetComponent<RawImage>();
            _orreryImage.texture = _orreryTex;
            _orreryImage.color = Color.white;
            _orreryImage.raycastTarget = true;

            var relay = viewportGo.AddComponent<OrreryPointerRelay>();
            relay.Owner = this;

            var labelsGo = new GameObject("BodyLabelsLayer", typeof(RectTransform));
            labelsGo.transform.SetParent(viewportGo.transform, false);
            SetRect(labelsGo.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _labelsLayer = labelsGo.transform;

            _captionText = CreateText(leftPane.transform, "Drag to orbit 3D holo | Scroll to zoom | Click any body to plot corridor passage", 11, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.58f, 0.76f, 0.88f));
            SetRect(_captionText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(8f, 4f), new Vector2(-8f, 26f));

            // Right pane: Cleared Routes / Bodies List + Dossier + One-Click Navigation Actions
            var rightPane = CreatePanel(card.transform, "AstrogationSidebar", new Vector2(0.58f, 0f), new Vector2(1f, 1f), new Vector2(8f, 14f), new Vector2(-16f, -52f), new Color(0.03f, 0.06f, 0.10f, 0.96f));

            var listHdr = CreateText(rightPane.transform, "CORRIDOR DESTINATIONS & SYSTEM BODIES", 13, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.74f, 0.88f, 0.98f));
            SetRect(listHdr.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -30f), new Vector2(-12f, -6f));

            var listViewport = CreatePanel(rightPane.transform, "DestinationsViewport", new Vector2(0f, 0.50f), new Vector2(1f, 1f), new Vector2(10f, 4f), new Vector2(-10f, -34f), new Color(0.02f, 0.04f, 0.07f, 0.92f));
            listViewport.AddComponent<RectMask2D>();
            var listScroll = listViewport.AddComponent<ScrollRect>();
            var contentGo = new GameObject("DestinationsContent", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            contentGo.transform.SetParent(listViewport.transform, false);
            var contentRt = contentGo.GetComponent<RectTransform>();
            contentRt.anchorMin = new Vector2(0f, 1f);
            contentRt.anchorMax = new Vector2(1f, 1f);
            contentRt.pivot = new Vector2(0.5f, 1f);
            contentRt.offsetMin = Vector2.zero;
            contentRt.offsetMax = Vector2.zero;
            var vlg = contentGo.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 4f;
            vlg.padding = new RectOffset(6, 6, 6, 6);
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            var fitter = contentGo.GetComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            listScroll.viewport = listViewport.GetComponent<RectTransform>();
            listScroll.content = contentRt;
            listScroll.horizontal = false;
            listScroll.vertical = true;
            listScroll.movementType = ScrollRect.MovementType.Clamped;
            listScroll.scrollSensitivity = 26f;
            _routeListRoot = contentGo.transform;

            var dossierBox = CreatePanel(rightPane.transform, "TargetDossierBox", new Vector2(0f, 0.255f), new Vector2(1f, 0.495f), new Vector2(10f, 4f), new Vector2(-10f, -4f), new Color(0.04f, 0.08f, 0.13f, 0.95f));
            _dossierText = CreateText(dossierBox.transform, "Press <b>REFRESH SKY</b> or wait for the server's live <i>sky.chart</i> ephemeris feed to inspect orbital bodies, light lag, and corridor launch windows.", 12, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.94f, 0.98f));
            _dossierText.supportRichText = true;
            _dossierText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _dossierText.verticalOverflow = VerticalWrapMode.Overflow;
            SetRect(_dossierText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 6f), new Vector2(-10f, -6f));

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
            var actRow1 = CreatePanel(rightPane.transform, "NavActionsRow1", new Vector2(0f, 0.08f), new Vector2(1f, 0.15f), new Vector2(10f, 2f), new Vector2(-10f, -2f), Color.clear);
            var a1Hlg = actRow1.AddComponent<HorizontalLayoutGroup>();
            a1Hlg.spacing = 6f;
            a1Hlg.childControlWidth = true;
            a1Hlg.childControlHeight = true;
            a1Hlg.childForceExpandWidth = true;

            _plotBtn = CreateButton(actRow1.transform, "PLOT COURSE", new Color(0.14f, 0.46f, 0.58f), DispatchPlotCourse);
            _departBtn = CreateButton(actRow1.transform, "QUEUE DEPART", new Color(0.16f, 0.54f, 0.40f), DispatchQueueDepart);
            _departBtnLbl = _departBtn.GetComponentInChildren<Text>();

            var actRow2 = CreatePanel(rightPane.transform, "NavActionsRow2", new Vector2(0f, 0.01f), new Vector2(1f, 0.08f), new Vector2(10f, 2f), new Vector2(-10f, -2f), Color.clear);
            var a2Hlg = actRow2.AddComponent<HorizontalLayoutGroup>();
            a2Hlg.spacing = 6f;
            a2Hlg.childControlWidth = true;
            a2Hlg.childControlHeight = true;
            a2Hlg.childForceExpandWidth = true;

            _windowBtn = CreateButton(actRow2.transform, "LAUNCH WINDOWS", new Color(0.24f, 0.34f, 0.52f), DispatchWindowScan);
            _sailingTabBtn = CreateButton(actRow2.transform, "OPEN SAILING PLAN", new Color(0.46f, 0.34f, 0.14f), DispatchOpenSailingPlan);
            _clusterZoneBtn = CreateButton(actRow2.transform, "BELTS: ALL", new Color(0.16f, 0.34f, 0.44f), () => CycleClusterZoneFilter());
            _clusterZoneBtnImg = _clusterZoneBtn.GetComponent<Image>();
            _clusterZoneBtnLbl = _clusterZoneBtn.GetComponentInChildren<Text>();
            _clusterZoneBtn.gameObject.SetActive(false);
            _clusterAutopilotBtn = CreateButton(actRow2.transform, "BELT AUTOPILOT", new Color(0.42f, 0.32f, 0.12f), () => TriggerSelectedClusterAutopilot());
            _clusterAutopilotBtnImg = _clusterAutopilotBtn.GetComponent<Image>();
            _clusterAutopilotBtnLbl = _clusterAutopilotBtn.GetComponentInChildren<Text>();
            _clusterAutopilotBtn.gameObject.SetActive(false);

            _clusterLicenseBtn = CreateButton(actRow2.transform, "CHECK LICENSE", new Color(0.18f, 0.42f, 0.52f), () => TriggerClusterLicenseAction());
            _clusterLicenseBtnImg = _clusterLicenseBtn.GetComponent<Image>();
            _clusterLicenseBtnLbl = _clusterLicenseBtn.GetComponentInChildren<Text>();
            _clusterLicenseBtn.gameObject.SetActive(false);

            RefreshToggleHighlights();
            RedrawOrreryTexture();
            _overlay.SetActive(false);
        }

        public void BindQuestJournal(TacSimQuestJournal journal)
        {
            if (_questJournal == journal) return;
            if (_questJournal != null)
                _questJournal.OnQuestsPanelUpdated -= RefreshQuestGuidance;
            _questJournal = journal;
            if (_questJournal != null)
                _questJournal.OnQuestsPanelUpdated += RefreshQuestGuidance;
            RefreshQuestGuidance();
        }

        public void BindTradeState(TacSimTradeAndShipState trade)
        {
            if (_boundTradeState == trade) return;
            if (_boundTradeState != null)
                _boundTradeState.OnStateChanged -= HandleTradeStateChanged;
            _boundTradeState = trade;
            if (_boundTradeState != null)
                _boundTradeState.OnStateChanged += HandleTradeStateChanged;
            RefreshQuestGuidance();
        }

        public void BindSpaceStage(SpaceFlightController space)
        {
            _boundSpaceStage = space;
            RefreshQuestGuidance();
        }

        private bool IsPlanBlocked() =>
            _boundSpaceStage != null && (_boundSpaceStage.IsHullWrecked || _boundSpaceStage.IsDockingActive);

        private bool IsAshoreBlocked() =>
            IsPlanBlocked() || (_boundTradeState != null && _boundTradeState.HasActiveVoyage);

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
            if (!_routePicked)
            {
                label = "PICK A ROUTE FIRST";
                return true;
            }
            label = "QUEUE DEPART";
            return false;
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
            hint = default;
            if (_questJournal == null) return false;
            if (_questJournal.TryGetActiveDestinationPort(out hint))
                return true;
            if (_questJournal.TryGetActiveSurfaceMiningStatus(out var qm) && qm.MineDone)
            {
                var tracked = _questJournal.GetTrackedActiveQuest();
                string inferred = TacSimQuestJournal.InferStationPortFromRoomEntry(tracked?.NextRoomEntry);
                if (string.IsNullOrEmpty(inferred)) inferred = "ceres";
                string lbl = inferred switch
                {
                    "stickney" => "Stickney Yards",
                    "luna" => "Aitken Basin",
                    "deimos" => "Voltaire Base",
                    "titan" => "Ligeia Dock",
                    _ => "Ceres Freeport"
                };
                hint = new QuestDestinationHint(qm.QuestTitle, inferred, lbl);
                return true;
            }
            string curVantage = !string.IsNullOrEmpty(CurrentFrame?.Vantage?.Port)
                ? CurrentFrame.Vantage.Port
                : CurrentFrame?.Vantage?.Body;
            return _questJournal.TryGetNextGuidedOfferDestination(curVantage, out hint);
        }

        public void RefreshQuestGuidance()
        {
            _staleWhileClosed = false;
            var tracked = _questJournal?.GetTrackedActiveQuest();
            int stepNo = TacSimQuestJournal.GuidedStepNumber(tracked?.Key);
            string holdSummary = string.Empty;
            bool hasHoldSummary = _questJournal != null && tracked != null &&
                _questJournal.TryGetQuestHoldReadinessSummary(tracked, out holdSummary, out _);
            _needsRigRecovery = hasHoldSummary && holdSummary.StartsWith("[RECOVER RIG FIRST]", StringComparison.Ordinal);
            _oreHoldReady = hasHoldSummary && holdSummary.StartsWith("[ORE HOLD READY]", StringComparison.Ordinal);

            if (TryResolveQuestDestinationHint(out var hint))
            {
                QuestDestinationPortId = hint.PortId;
                QuestDestinationPortLabel = hint.PortLabel;
                IsArrivedAtQuestDestination = ComputeArrivedAtQuestDestination(hint);
                if (_questFocusBtn != null)
                {
                    _questFocusBtn.gameObject.SetActive(true);
                    var qImg = _questFocusBtn.GetComponent<Image>();
                    if (qImg != null)
                    {
                        qImg.color = _needsRigRecovery
                            ? new Color(0.68f, 0.22f, 0.20f)
                            : ((IsArrivedAtQuestDestination || _oreHoldReady)
                                ? new Color(0.14f, 0.52f, 0.34f)
                                : new Color(0.56f, 0.40f, 0.10f));
                    }
                }
                if (_questFocusBtnLbl != null)
                {
                    if (_needsRigRecovery)
                    {
                        _questFocusBtnLbl.text = stepNo > 0 ? $"RECOVER RIG [{stepNo}/7]" : "RECOVER RIG";
                    }
                    else
                    {
                        string prefix = IsArrivedAtQuestDestination
                            ? "ARRIVED"
                            : (_oreHoldReady ? "RETURN" : "QUEST");
                        _questFocusBtnLbl.text = stepNo > 0
                            ? $"{prefix} [{stepNo}/7]: {hint.PortId.ToUpperInvariant()}"
                            : $"{prefix}: {hint.PortId.ToUpperInvariant()}";
                    }
                }
            }
            else
            {
                QuestDestinationPortId = string.Empty;
                QuestDestinationPortLabel = string.Empty;
                IsArrivedAtQuestDestination = false;
                if (_questFocusBtn != null) _questFocusBtn.gameObject.SetActive(false);
            }

            QuestSurfaceMiningStatus qm = default;
            bool hasMining = _questJournal != null && _questJournal.TryGetActiveSurfaceMiningStatus(out qm) && !qm.MineDone;
            GroundChartQuestHighlighted = hasMining;
            QuestMiningBodyId = hasMining
                ? (TacSimQuestJournal.InferStationPortFromRoomEntry(tracked?.NextRoomEntry) ?? "ceres")
                : string.Empty;
            if (_groundBtnImg != null)
                _groundBtnImg.color = hasMining ? new Color(0.62f, 0.44f, 0.12f) : new Color(0.14f, 0.44f, 0.38f);
            if (_groundBtnLbl != null)
                _groundBtnLbl.text = hasMining ? $"GROUND [G]: {qm.RecommendedFamily.ToUpperInvariant()}" : "GROUND [G]";

            RebuildSidebarList();
            RefreshSelectedDossier();
            _dirty = true;
            RedrawOrreryTexture();
        }

        private void HandleTradeStateChanged()
        {
            if (_underWay != _boundTradeState.HasActiveVoyage)
            {
                _underWay = !_underWay;
                _routePicked = false;
            }
            if (IsOpen) RefreshQuestGuidance();
            else _staleWhileClosed = true;
        }

        public bool FocusQuestDestinationPort()
        {
            if (_needsRigRecovery)
            {
                SetOpen(false);
                OnCommandRequested?.Invoke(TacSimRecoverRig.Command);
                return true;
            }
            if (!TryResolveQuestDestinationHint(out var hint))
                return false;
            FocusPort(hint.PortId);
            return true;
        }

        public void ResetSessionState()
        {
            CurrentFrame = null;
            SelectedBodyId = null;
            SelectedPortId = null;
            _focusAwaitsFrame = null;
            LastOrreryHasQuestDestinationRing = false;
            QuestDestinationPortId = string.Empty;
            QuestDestinationPortLabel = string.Empty;
            IsArrivedAtQuestDestination = false;
            _needsRigRecovery = false;
            _oreHoldReady = false;
            _statusMessage = null;
            QuestMiningBodyId = string.Empty;
            GroundChartQuestHighlighted = false;
            if (_groundBtnImg != null) _groundBtnImg.color = new Color(0.14f, 0.44f, 0.38f);
            if (_groundBtnLbl != null) _groundBtnLbl.text = "GROUND [G]";
            if (_questFocusBtn != null) _questFocusBtn.gameObject.SetActive(false);
            if (_overlay != null) _overlay.SetActive(false);
            if (_headingText != null) _headingText.text = "SOLAR SYSTEM HOLO-ORRERY  //  WAITING FOR LIVE SKY CHART...";
            if (_dossierText != null) _dossierText.text = "Press <b>REFRESH SKY</b> to query the server's live <i>sky.chart</i> ephemeris.";
            RebuildSidebarList();
            _dirty = true;
            RedrawOrreryTexture();
        }

        public void SetOpen(bool open)
        {
            if (_overlay == null) return;
            if (open)
            {
                _overlay.transform.SetAsLastSibling();
                _overlay.SetActive(true);
                if (_staleWhileClosed) RefreshQuestGuidance();
                else RedrawOrreryTexture();
                OnRefreshChartRequested?.Invoke();
            }
            else
            {
                _overlay.SetActive(false);
                _twice.Disarm();
            }
        }

        public void ApplyStatusMessage(string headingSuffix, string dossierMessage)
        {
            _statusMessage = dossierMessage ?? string.Empty;
            if (CurrentFrame == null)
            {
                if (_headingText != null && !string.IsNullOrEmpty(headingSuffix))
                    _headingText.text = $"SOLAR SYSTEM HOLO-ORRERY  //  {headingSuffix}";
                if (_dossierText != null && !string.IsNullOrEmpty(_statusMessage))
                    _dossierText.text = _statusMessage;
            }
        }

        public void ApplyChartFrame(TacSimSolarChartFrame frame)
        {
            if (frame == null) return;
            _statusMessage = null;
            CurrentFrame = frame;

            // Default selection: first cleared route's body/port, else the vantage body
            if (_focusAwaitsFrame != null)
            {
                PickPort(_focusAwaitsFrame);
                _focusAwaitsFrame = null;
            }
            else if (string.IsNullOrEmpty(SelectedBodyId) || frame.FindBody(SelectedBodyId) == null)
            {
                _routePicked = false;
                SelectedClusterId = string.Empty;
                if (frame.Routes.Count > 0)
                {
                    SelectedPortId = frame.Routes[0].PortId;
                    SelectedBodyId = !string.IsNullOrEmpty(frame.Routes[0].Body) ? frame.Routes[0].Body : frame.Routes[0].To;
                }
                else
                {
                    var here = frame.FindHereBody();
                    SelectedBodyId = here != null ? here.Id : (frame.Bodies.Count > 0 ? frame.Bodies[0].Id : null);
                    SelectedPortId = null;
                }
            }

            if (_headingText != null)
                _headingText.text = frame.BuildHeadingText();
            if (_captionText != null)
                _captionText.text = string.Format(
                    CultureInfo.InvariantCulture,
                    "Log scale past {0:0.0} AU (edge {1:0.0} AU) | Rings: 3/6/12/24 light-min | Drag to orbit, scroll to zoom, click body",
                    frame.ScaleR0Au,
                    frame.ScaleAuMax);

            RefreshSelectedDossier();
            RefreshQuestGuidance();
        }

        public void SelectBody(string bodyId, string explicitPortId = null)
        {
            if (CurrentFrame == null) return;
            _focusAwaitsFrame = null;
            SelectedClusterId = string.Empty;
            SelectedBodyId = bodyId;
            SelectedPortId = !string.IsNullOrEmpty(explicitPortId)
                ? explicitPortId
                : CurrentFrame.FindRouteForBodyOrPort(bodyId)?.PortId;
            _routePicked = SelectedPortId != null;
            RebuildSidebarList();
            RefreshSelectedDossier();
            _dirty = true;
            RedrawOrreryTexture();
        }

        public void FocusPort(string portSlug)
        {
            if (string.IsNullOrWhiteSpace(portSlug))
            {
                SetOpen(true);
                return;
            }
            _focusAwaitsFrame = portSlug.Trim().ToLowerInvariant();
            PickPort(_focusAwaitsFrame);
            SetOpen(true);
            RefreshSelectedDossier();
            _dirty = true;
            RedrawOrreryTexture();
        }

        private void PickPort(string slug)
        {
            SelectedClusterId = string.Empty;
            SelectedPortId = slug;
            var route = CurrentFrame?.FindRouteForBodyOrPort(slug);
            _routePicked = route != null;
            if (route != null)
            {
                SelectedBodyId = !string.IsNullOrEmpty(route.Body) ? route.Body : route.To;
                SelectedPortId = route.PortId;
            }
            else
            {
                var body = CurrentFrame?.FindBody(slug);
                if (body != null)
                    SelectedBodyId = body.Id;
            }
        }

        public void ToggleTiltMode()
        {
            _tiltDeg = _tiltDeg > 5f ? 0f : 38f;
            RefreshToggleHighlights();
            _dirty = true;
            RedrawOrreryTexture();
        }

        public void ToggleLagRings()
        {
            _showLagRings = !_showLagRings;
            RefreshToggleHighlights();
            _dirty = true;
            RedrawOrreryTexture();
        }

        public void ToggleRoutes()
        {
            _showRoutes = !_showRoutes;
            RefreshToggleHighlights();
            _dirty = true;
            RedrawOrreryTexture();
        }

        public void AdjustZoom(float delta)
        {
            _zoom = Mathf.Clamp(_zoom + delta, 0.70f, 3.0f);
            _dirty = true;
            RedrawOrreryTexture();
        }

        public void ResetView()
        {
            _tiltDeg = 38f;
            _yawDeg = -18f;
            _zoom = 1.0f;
            _panUv = Vector2.zero;
            RefreshToggleHighlights();
            _dirty = true;
            RedrawOrreryTexture();
        }

        private void Update()
        {
            if (!IsOpen || CurrentFrame == null) return;
            if (Time.unscaledTime >= _nextAnimRedrawAt)
            {
                _nextAnimRedrawAt = Time.unscaledTime + 0.08f; // crisp ~12 Hz pulse along plotted route
                _pulsePhase = (_pulsePhase + 0.03f) % 1.0f;
                _dirty = true;
            }
            if (_dirty)
            {
                RedrawOrreryTexture();
            }
        }

        private void OnDestroy()
        {
            if (_questJournal != null)
                _questJournal.OnQuestsPanelUpdated -= RefreshQuestGuidance;
            if (_boundTradeState != null)
            {
                _boundTradeState.OnStateChanged -= HandleTradeStateChanged;
                _boundTradeState = null;
            }
            if (_orreryTex != null)
            {
                if (Application.isPlaying) Destroy(_orreryTex);
                else DestroyImmediate(_orreryTex);
                _orreryTex = null;
            }
        }

        private void HandleOrreryClick(PointerEventData eventData)
        {
            if (CurrentFrame == null || _orreryRect == null || eventData == null) return;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_orreryRect, eventData.position, eventData.pressEventCamera, out Vector2 local))
                return;

            Rect r = _orreryRect.rect;
            if (r.width <= 1f || r.height <= 1f) return;
            Vector2 uv = new Vector2((local.x - r.x) / r.width, (local.y - r.y) / r.height);
            var hit = CurrentFrame.FindNearestPrimaryBody(uv, _zoom, _panUv, _tiltDeg, _yawDeg, maxDistUv: 0.075f);
            if (hit != null)
                SelectBody(hit.Id);
        }

        private void HandleOrreryDrag(PointerEventData eventData)
        {
            if (eventData == null) return;
            _yawDeg = (_yawDeg + eventData.delta.x * 0.45f) % 360f;
            _tiltDeg = Mathf.Clamp(_tiltDeg - eventData.delta.y * 0.35f, 0f, 65f);
            RefreshToggleHighlights();
            _dirty = true;
            RedrawOrreryTexture();
        }

        private void HandleOrreryScroll(PointerEventData eventData)
        {
            if (eventData == null) return;
            AdjustZoom(eventData.scrollDelta.y * 0.12f);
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
                OnCommandRequested?.Invoke($"+ship/plan {port}");
            else
                OnCommandRequested?.Invoke("+ship/plan");
        }

        public void DispatchQueueDepart()
        {
            if (IsDepartureBlocked(out _))
                return;
            if (TryResolveSelectedSafePort(out string port))
                OnCommandRequested?.Invoke($"+ship/order depart {port}");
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
            string port = TryResolveSelectedSafePort(out string safePort) ? safePort : string.Empty;
            SetOpen(false);
            OnOpenSailingPlanRequested?.Invoke(port);
        }

        private bool IsQuestDestinationRoute(SolarChartRoute route)
        {
            return route != null &&
                   !string.IsNullOrEmpty(QuestDestinationPortId) &&
                   (string.Equals(route.To, QuestDestinationPortId, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(route.Venue, QuestDestinationPortId, StringComparison.OrdinalIgnoreCase));
        }

        private bool IsQuestDestinationBody(SolarChartBody body)
        {
            if (body == null) return false;
            if (!string.IsNullOrEmpty(QuestMiningBodyId) &&
                string.Equals(body.Id, QuestMiningBodyId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (string.IsNullOrEmpty(QuestDestinationPortId)) return false;
            if (string.Equals(body.Id, QuestDestinationPortId, StringComparison.OrdinalIgnoreCase))
                return true;
            if (CurrentFrame != null)
            {
                for (int i = 0; i < CurrentFrame.Routes.Count; i++)
                {
                    var r = CurrentFrame.Routes[i];
                    if ((string.Equals(r.To, QuestDestinationPortId, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(r.Venue, QuestDestinationPortId, StringComparison.OrdinalIgnoreCase)) &&
                        string.Equals(r.Body, body.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private void RebuildSidebarList()
        {
            FirstSidebarRouteLabelSnapshot = string.Empty;
            BestSellRoutePortId = string.Empty;
            SidebarRoutesSummarySnapshot = string.Empty;
            if (_routeListRoot == null) return;
            for (int i = _routeListRoot.childCount - 1; i >= 0; i--)
            {
                var ch = _routeListRoot.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(ch);
                else DestroyImmediate(ch);
            }

            if (CurrentFrame == null) return;

            // 1. Cleared Passage Routes first (most actionable for captains), with active quest destination sorted first
            var orderedRoutes = new List<SolarChartRoute>(CurrentFrame.Routes.Count);
            var restRoutes = new List<SolarChartRoute>(CurrentFrame.Routes.Count);
            for (int i = 0; i < CurrentFrame.Routes.Count; i++)
            {
                var r = CurrentFrame.Routes[i];
                if (IsQuestDestinationRoute(r)) orderedRoutes.Add(r);
                else restRoutes.Add(r);
            }
            orderedRoutes.AddRange(restRoutes);

            // Wave LZ: Identify highest-paying cargo destination route across listed passages
            long bestRouteGrossMinor = 0;
            if (_boundTradeState != null)
            {
                for (int i = 0; i < orderedRoutes.Count; i++)
                {
                    var r = orderedRoutes[i];
                    string pId = r.PortId;
                    if (_boundTradeState.TryEstimateDestinationCargoPayout(pId, out var pay) &&
                        pay.EstimatedGrossMinor > bestRouteGrossMinor)
                    {
                        bestRouteGrossMinor = pay.EstimatedGrossMinor;
                        BestSellRoutePortId = pId;
                    }
                }
            }

            var sidebarSummary = new StringBuilder(256);
            for (int i = 0; i < orderedRoutes.Count; i++)
            {
                var r = orderedRoutes[i];
                string bodyId = !string.IsNullOrEmpty(r.Body) ? r.Body : r.To;
                string portId = r.PortId;
                bool isQuest = IsQuestDestinationRoute(r);
                bool isBestSell = !string.IsNullOrEmpty(BestSellRoutePortId) &&
                                  string.Equals(BestSellRoutePortId, portId, StringComparison.OrdinalIgnoreCase);
                string realEta = r.Loaded != null && r.Loaded.TotalSeconds > 0.0
                    ? TacSimTradeAndShipState.FormatRealTransitDuration(r.Loaded.TotalSeconds)
                    : string.Empty;
                string realSuffix = !string.IsNullOrEmpty(realEta) ? $" · {realEta}" : string.Empty;
                string tradeBadge = string.Empty;
                if (_boundTradeState != null)
                {
                    if (_boundTradeState.TryEstimateDestinationCargoNetPnl(portId, out var netPnl))
                    {
                        string bestTag = isBestSell ? "BEST SELL " : string.Empty;
                        tradeBadge = $"  [{bestTag}~{netPnl.Payout.EstimatedGrossMinor / 100}cr {netPnl.Label}]";
                    }
                    else if (_boundTradeState.TryFindBestOutboundArbitrageForPort(portId, out var arb))
                    {
                        tradeBadge = $"  [+{arb.UnitSpreadMinor / 100}cr/t {arb.ItemLabel}]";
                    }
                }
                string summary = r.Loaded != null
                    ? $"{r.To.ToUpperInvariant()}  ({TacSimSolarChartFrame.FormatHours(r.Loaded.TotalSeconds)}{realSuffix}, {r.Loaded.BurnTonnes:0.#}t){tradeBadge}"
                    : $"{r.To.ToUpperInvariant()}  (overweight){tradeBadge}";
                bool isSel = string.Equals(SelectedPortId, portId, StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(SelectedPortId, r.To, StringComparison.OrdinalIgnoreCase);
                Color col = isQuest
                    ? (isSel ? new Color(0.68f, 0.48f, 0.14f) : new Color(0.54f, 0.38f, 0.12f))
                    : (isBestSell
                        ? (isSel ? new Color(0.18f, 0.54f, 0.38f) : new Color(0.12f, 0.38f, 0.28f))
                        : (isSel ? new Color(0.22f, 0.56f, 0.72f) : new Color(0.14f, 0.28f, 0.40f)));
                string prefix = isQuest ? "[QUEST] ROUTE: " : "ROUTE: ";
                string labelText = prefix + summary;
                if (i == 0) FirstSidebarRouteLabelSnapshot = labelText;
                if (sidebarSummary.Length > 0) sidebarSummary.Append(" | ");
                sidebarSummary.Append(labelText);
                var btn = CreateButton(_routeListRoot, labelText, col, () => SelectBody(bodyId, portId));
                var le = btn.gameObject.AddComponent<LayoutElement>();
                le.minHeight = 30f;
                le.preferredHeight = 30f;
            }
            SidebarRoutesSummarySnapshot = sidebarSummary.ToString();

            // 2. All primary solar bodies sorted nearest-Sun first, bubbling quest destination body right after HERE
            var sorted = new List<SolarChartBody>();
            for (int i = 0; i < CurrentFrame.Bodies.Count; i++)
            {
                if (string.IsNullOrEmpty(CurrentFrame.Bodies[i].ParentId))
                    sorted.Add(CurrentFrame.Bodies[i]);
            }
            sorted.Sort((a, b) =>
            {
                int ra = a.Here ? 0 : (IsQuestDestinationBody(a) ? 1 : 2);
                int rb = b.Here ? 0 : (IsQuestDestinationBody(b) ? 1 : 2);
                if (ra != rb) return ra.CompareTo(rb);
                return a.RadiusAu.CompareTo(b.RadiusAu);
            });

            for (int i = 0; i < sorted.Count; i++)
            {
                var b = sorted[i];
                string bId = b.Id;
                bool isQuest = IsQuestDestinationBody(b);
                string tag = b.Here
                    ? "HERE"
                    : (b.LagSeconds.HasValue ? TacSimSolarChartFrame.FormatLightLag(b.LagSeconds.Value) : $"{b.RadiusAu:0.00} AU");
                bool isSel = string.Equals(SelectedBodyId, bId, StringComparison.OrdinalIgnoreCase);
                Color col = isQuest && !b.Here
                    ? new Color(0.48f, 0.36f, 0.12f)
                    : (b.Here
                        ? new Color(0.42f, 0.34f, 0.12f)
                        : (isSel ? new Color(0.18f, 0.44f, 0.58f) : new Color(0.10f, 0.17f, 0.25f)));
                string prefix = isQuest ? "[QUEST] " : string.Empty;
                var btn = CreateButton(_routeListRoot, $"{prefix}{b.Label}  —  {b.RadiusAu:0.00} AU  [{tag}]", col, () => SelectBody(bId));
                var le = btn.gameObject.AddComponent<LayoutElement>();
                le.minHeight = 26f;
                le.preferredHeight = 26f;
            }

            // 3. Wave MR + NP: Orbital Asteroid Mining Clusters with zone risk filter, syndicate risk flag, and Best-Belt recommender
            _allClusters.Clear();
            _cachedClusters.Clear();
            OrbitalClustersSummarySnapshot = string.Empty;
            BestBeltClusterIdSnapshot = string.Empty;
            BestBeltRecommendationSnapshot = string.Empty;
            int coreCount = 0;
            int frontierCount = 0;
            if (_boundTradeState != null)
            {
                var all = _boundTradeState.EvaluateOrbitalMiningClusters(
                    CurrentFrame?.Vantage?.Body ?? CurrentFrame?.Vantage?.Port,
                    CurrentFrame?.Routes);
                _allClusters.AddRange(all);
                for (int ci = 0; ci < all.Count; ci++)
                {
                    var cl = all[ci];
                    bool isCore = string.Equals(cl.Zone, "Core", StringComparison.OrdinalIgnoreCase);
                    if (isCore) coreCount++;
                    else frontierCount++;

                    bool matchesZone = ClusterZoneFilter == OrbitalClusterZoneFilter.All ||
                        (ClusterZoneFilter == OrbitalClusterZoneFilter.Core && isCore) ||
                        (ClusterZoneFilter == OrbitalClusterZoneFilter.Frontier && !isCore);
                    if (matchesZone)
                        _cachedClusters.Add(cl);
                }

                if (!string.IsNullOrEmpty(SelectedClusterId))
                {
                    bool stillVisible = false;
                    for (int i = 0; i < _cachedClusters.Count; i++)
                    {
                        if (string.Equals(_cachedClusters[i].ClusterId, SelectedClusterId, StringComparison.OrdinalIgnoreCase))
                        {
                            stillVisible = true;
                            break;
                        }
                    }
                    if (!stillVisible) SelectedClusterId = string.Empty;
                }

                if (_cachedClusters.Count > 0)
                {
                    var best = _cachedClusters[0];
                    BestBeltClusterIdSnapshot = best.ClusterId;
                    long bestCrPerT = (long)Math.Round(best.TopBidMinor / 100.0);
                    long bestHoldCr = (long)Math.Round(best.EstFullHoldMinor / 100.0);
                    string riskTag = best.IsSyndicateHeld
                        ? " · [SYNDICATE RISK]"
                        : (string.Equals(best.Zone, "Core", StringComparison.OrdinalIgnoreCase) ? " · [SAFE COMMONS]" : string.Empty);
                    BestBeltRecommendationSnapshot =
                        $"BEST BELT: {best.Label} ({best.Zone} · {best.TopOreLabel} {bestCrPerT:0}cr/t @ {best.BestPortLabel} · ~{bestHoldCr:0}cr / {best.FreeHoldTonnes}t free){riskTag}";
                }

                var cSb = new StringBuilder(256);
                for (int ci = 0; ci < _cachedClusters.Count; ci++)
                {
                    var cl = _cachedClusters[ci];
                    long crPerT = (long)Math.Round(cl.TopBidMinor / 100.0);
                    long holdCr = (long)Math.Round(cl.EstFullHoldMinor / 100.0);
                    string riskSuffix = cl.IsSyndicateHeld ? " · [SYNDICATE RISK]" : string.Empty;
                    string line = $"[BELT] {cl.Label} ({cl.Zone} · {cl.RockComposition} · {cl.TopOreLabel} {crPerT:0}cr/t · ~{holdCr:0}cr hold){riskSuffix}";
                    if (ci > 0) cSb.Append(" | ");
                    cSb.Append(line);
                    bool isSelCl = string.Equals(SelectedClusterId, cl.ClusterId, StringComparison.OrdinalIgnoreCase);
                    Color clCol = isSelCl
                        ? new Color(0.58f, 0.42f, 0.12f)
                        : (cl.HasMType ? new Color(0.28f, 0.22f, 0.10f) : new Color(0.12f, 0.20f, 0.26f));
                    string capturedId = cl.ClusterId;
                    var cBtn = CreateButton(_routeListRoot, line, clCol, () => SelectOrbitalCluster(capturedId));
                    var cLe = cBtn.gameObject.AddComponent<LayoutElement>();
                    cLe.minHeight = 28f;
                    cLe.preferredHeight = 28f;
                }
                OrbitalClustersSummarySnapshot = cSb.ToString();
            }
            if (_clusterZoneBtn != null)
            {
                bool showZone = _allClusters.Count > 0;
                _clusterZoneBtn.gameObject.SetActive(showZone);
                if (showZone && _clusterZoneBtnLbl != null)
                {
                    _clusterZoneBtnLbl.text = ClusterZoneFilter == OrbitalClusterZoneFilter.Core
                        ? $"BELTS: CORE ({coreCount})"
                        : (ClusterZoneFilter == OrbitalClusterZoneFilter.Frontier
                            ? $"BELTS: FRONTIER ({frontierCount})"
                            : $"BELTS: ALL ({_allClusters.Count})");
                }
                if (_clusterZoneBtnImg != null)
                {
                    _clusterZoneBtnImg.color = ClusterZoneFilter == OrbitalClusterZoneFilter.Core
                        ? new Color(0.14f, 0.48f, 0.36f)
                        : (ClusterZoneFilter == OrbitalClusterZoneFilter.Frontier
                            ? new Color(0.54f, 0.34f, 0.12f)
                            : new Color(0.16f, 0.34f, 0.44f));
                }
            }
            RefreshClusterAutopilotButton();
        }

        public void SelectOrbitalCluster(string clusterId)
        {
            _focusAwaitsFrame = null;
            _routePicked = true;
            SelectedClusterId = (clusterId ?? string.Empty).Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(SelectedClusterId))
            {
                for (int i = 0; i < _cachedClusters.Count; i++)
                {
                    if (string.Equals(_cachedClusters[i].ClusterId, SelectedClusterId, StringComparison.OrdinalIgnoreCase))
                    {
                        SelectedBodyId = _cachedClusters[i].AnchorBody;
                        SelectedPortId = string.Empty;
                        break;
                    }
                }
            }
            RebuildSidebarList();
            RefreshSelectedDossier();
            RedrawOrreryTexture();
        }

        private bool IsShipDockedForClusterAutopilot() =>
            _boundTradeState != null &&
            !string.IsNullOrEmpty(_boundTradeState.ShipDockedPort) &&
            !_boundTradeState.HasActiveVoyage;

        /// <summary>The server's chart for a player who is aboard can name a port where the ship is not.</summary>
        private bool IsShipAtVantagePort() =>
            _boundTradeState != null &&
            string.Equals(
                TacSimTradeAndShipState.FormatArrivalPortDisplayName(_boundTradeState.ShipDockedPort),
                TacSimTradeAndShipState.FormatArrivalPortDisplayName(CurrentFrame.Vantage.Port),
                StringComparison.OrdinalIgnoreCase);

        private void RefreshClusterAutopilotButton()
        {
            if (_clusterAutopilotBtn == null) return;
            _activeClusterAutopilotCmd = string.Empty;
            if (_cachedClusters.Count == 0)
            {
                _clusterAutopilotBtn.gameObject.SetActive(false);
                return;
            }
            var target = _cachedClusters[0];
            if (!string.IsNullOrEmpty(SelectedClusterId))
            {
                for (int i = 0; i < _cachedClusters.Count; i++)
                {
                    if (string.Equals(_cachedClusters[i].ClusterId, SelectedClusterId, StringComparison.OrdinalIgnoreCase))
                    {
                        target = _cachedClusters[i];
                        break;
                    }
                }
            }
            bool hullWrecked = _boundSpaceStage != null && _boundSpaceStage.IsHullWrecked;
            bool dockingActive = _boundSpaceStage != null && _boundSpaceStage.IsDockingActive;
            bool docked = IsShipDockedForClusterAutopilot();
            bool underway = _boundTradeState != null && _boundTradeState.HasActiveVoyage;
            // The server takes no autopilot from a berth or on a passage to a port (B-144): its row says so.
            TacSimOrderButton.Show(_clusterAutopilotBtn, _boundSpaceStage, target.AutopilotCommand, keepPlace: true);
            bool canAutopilot = _clusterAutopilotBtn.interactable;
            _activeClusterAutopilotCmd = canAutopilot ? target.AutopilotCommand : string.Empty;
            _clusterAutopilotBtn.gameObject.SetActive(true);
            if (_clusterAutopilotBtnLbl != null)
            {
                _clusterAutopilotBtnLbl.text = hullWrecked
                    ? "BELT: HULL WRECKED"
                    : dockingActive
                        ? "BELT: DOCKING"
                        : underway
                            ? "BELT: UNDER WAY"
                            : docked
                                ? "BELT: UNDOCK FIRST"
                                : $"AUTOPILOT: {target.Label.ToUpperInvariant()}";
            }
            if (_clusterAutopilotBtnImg != null)
            {
                _clusterAutopilotBtnImg.color = canAutopilot
                    ? new Color(0.56f, 0.42f, 0.12f)
                    : new Color(0.24f, 0.22f, 0.20f);
            }
            RefreshClusterLicenseReadiness();
        }

        private ParsedAccountStanding ResolveClusterLicenseStanding()
        {
            return _boundTradeState != null
                ? TacSimEconomyParsers.ParseAccountStandingLines(_boundTradeState.AccountStandingLines)
                : new ParsedAccountStanding();
        }

        private void RefreshClusterLicenseReadiness()
        {
            _activeClusterLicenseCmd = string.Empty;
            ClusterLicenseStatusSnapshot = string.Empty;
            if (_cachedClusters.Count == 0)
            {
                if (_clusterLicenseBtn != null) _clusterLicenseBtn.gameObject.SetActive(false);
                return;
            }

            var standing = ResolveClusterLicenseStanding();
            bool showBtn = true;
            bool interactable = true;
            string btnLabel = "CHECK LICENSE";
            Color btnCol = new Color(0.16f, 0.40f, 0.52f);

            if (!standing.HasLicense)
            {
                ClusterLicenseStatusSnapshot = "License: Unchecked (+license)";
                _activeClusterLicenseCmd = "+license";
                btnLabel = "CHECK LICENSE";
            }
            else if (string.Equals(standing.LicenseState, "active", StringComparison.OrdinalIgnoreCase))
            {
                string daysPart = standing.LicenseDaysLeft > 0 ? $" ({standing.LicenseDaysLeft}d left)" : string.Empty;
                ClusterLicenseStatusSnapshot = $"License: Active{daysPart}";
                showBtn = false;
            }
            else if (string.Equals(standing.LicenseState, "grace", StringComparison.OrdinalIgnoreCase))
            {
                ClusterLicenseStatusSnapshot = $"License: Grace — {standing.LicenseDetail}";
                _activeClusterLicenseCmd = "+license/buy go";
                btnLabel = "RENEW LICENSE";
                btnCol = new Color(0.58f, 0.42f, 0.10f);
            }
            else if (string.Equals(standing.LicenseState, "preview", StringComparison.OrdinalIgnoreCase))
            {
                string badge = !string.IsNullOrEmpty(standing.LicenseBadgeLabel) ? standing.LicenseBadgeLabel : "QUOTE";
                ClusterLicenseStatusSnapshot = $"License: {badge} — {standing.LicenseDetail}";
                _activeClusterLicenseCmd = "+license/buy go";
                btnLabel = $"BUY LICENSE ({TacSim.World.TacSimReference.LicenseFee})";
                btnCol = new Color(0.58f, 0.42f, 0.10f);
            }
            else if (string.Equals(standing.LicenseState, "suspended", StringComparison.OrdinalIgnoreCase))
            {
                ClusterLicenseStatusSnapshot = $"License: Suspended — {standing.LicenseDetail}";
                interactable = false;
                btnLabel = "LICENSE SUSPENDED";
                btnCol = new Color(0.42f, 0.16f, 0.16f);
            }
            else
            {
                string badge = !string.IsNullOrEmpty(standing.LicenseBadgeLabel) ? standing.LicenseBadgeLabel : "Required";
                ClusterLicenseStatusSnapshot = $"License: {badge} ({TacSim.World.TacSimReference.LicenseFee} / {TacSim.World.TacSimReference.LicenseTerm})";
                _activeClusterLicenseCmd = "+license/buy go";
                btnLabel = $"BUY LICENSE ({TacSim.World.TacSimReference.LicenseFee})";
                btnCol = new Color(0.56f, 0.24f, 0.14f);
            }

            bool isPaidBuy = string.Equals(_activeClusterLicenseCmd, "+license/buy go", StringComparison.OrdinalIgnoreCase);
            _clusterLicenseState = standing.LicenseState;
            if (isPaidBuy && IsClusterLicenseArmed)
            {
                btnLabel = string.Equals(standing.LicenseState, "grace", StringComparison.OrdinalIgnoreCase)
                    ? $"CONFIRM RENEW ({TacSim.World.TacSimReference.LicenseFee})"
                    : $"CONFIRM BUY ({TacSim.World.TacSimReference.LicenseFee})";
                btnCol = new Color(0.74f, 0.24f, 0.14f);
            }

            if (_clusterLicenseBtn != null)
            {
                _clusterLicenseBtn.gameObject.SetActive(showBtn);
                _clusterLicenseBtn.interactable = showBtn && interactable;
                if (_clusterLicenseBtnLbl != null) _clusterLicenseBtnLbl.text = btnLabel;
                if (_clusterLicenseBtnImg != null) _clusterLicenseBtnImg.color = btnCol;
            }
        }

        public bool TriggerClusterLicenseAction()
        {
            RefreshClusterLicenseReadiness();
            if (!IsClusterLicenseButtonVisible || !IsClusterLicenseButtonInteractable || string.IsNullOrEmpty(_activeClusterLicenseCmd))
                return false;
            // Review B-85: Require 2-click confirm before spending 2,500 cr on `+license/buy go`.
            bool isPaidBuy = string.Equals(_activeClusterLicenseCmd, "+license/buy go", StringComparison.OrdinalIgnoreCase);
            if (isPaidBuy && !_twice.Press(_activeClusterLicenseCmd, _clusterLicenseState, _ => RefreshClusterLicenseReadiness()))
                return false;
            OnCommandRequested?.Invoke(_activeClusterLicenseCmd);
            return true;
        }

        public bool TriggerSelectedClusterAutopilot()
        {
            // The press answers the label. If the ship or the list changed since, the label is drawn again and nothing is sent.
            string shown = _activeClusterAutopilotCmd;
            RefreshClusterAutopilotButton();
            if (!IsClusterAutopilotVisible || !IsClusterAutopilotInteractable || string.IsNullOrEmpty(shown) || shown != _activeClusterAutopilotCmd)
                return false;
            OnCommandRequested?.Invoke(shown);
            return true;
        }

        private void RefreshSelectedDossier()
        {
            if (_dossierText == null) return;
            if (CurrentFrame == null)
            {
                _dossierText.text = !string.IsNullOrEmpty(_statusMessage)
                    ? _statusMessage
                    : "No live <i>sky.chart</i> frame yet — press <b>REFRESH SKY</b>.";
                return;
            }
            var body = CurrentFrame.FindBody(SelectedBodyId) ?? CurrentFrame.FindHereBody();
            var route = !string.IsNullOrEmpty(SelectedPortId)
                ? CurrentFrame.FindRouteForBodyOrPort(SelectedPortId)
                : CurrentFrame.FindRouteForBodyOrPort(body?.Id);
            string questHeader = string.Empty;
            int stepNo = TacSimQuestJournal.GuidedStepNumber(_questJournal?.GetTrackedActiveQuest()?.Key);
            string stepTag = stepNo > 0 ? $" [Step {stepNo}/7]" : string.Empty;
            if (_needsRigRecovery && !string.IsNullOrEmpty(QuestDestinationPortLabel))
            {
                questHeader = $"<color=#FF7766><b>[RECOVER RIG FIRST] Stow mined ore ({TacSimRecoverRig.Command}) before returning to {MushProtocol.EscapeUnityRichText(QuestDestinationPortLabel)}{stepTag}</b></color>\n";
            }
            else if (IsArrivedAtQuestDestination && !string.IsNullOrEmpty(QuestDestinationPortLabel))
            {
                questHeader = $"<color=#55EE99><b>[QUEST ARRIVED] At {MushProtocol.EscapeUnityRichText(QuestDestinationPortLabel)}{stepTag}</b></color> — Step ashore (+ship/leave) or turn in.\n";
            }
            else if (!string.IsNullOrEmpty(QuestDestinationPortId) && _questJournal != null)
            {
                if (_oreHoldReady && !string.IsNullOrEmpty(QuestDestinationPortLabel))
                {
                    questHeader = $"<color=#55EE99><b>[ORE HOLD READY] Return to {MushProtocol.EscapeUnityRichText(QuestDestinationPortLabel)}{stepTag}</b></color>\n";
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
                        bool isSurfacePad = TacSimQuestJournal.IsSurfaceLandingPadPort(vantagePort) ||
                            TacSimQuestJournal.IsSurfaceLandingPadPort(_boundTradeState?.ActiveVenue);
                        if (missingMinedOre && !hasRestock)
                        {
                            questHeader += $"<color=#FFD166>Stow or mine <b>{MushProtocol.EscapeUnityRichText(mapPf.CargoLabel)}</b> (<b>{TacSimRecoverRig.Command}</b> or <b>+chart/ground</b>) before undocking.</color>\n";
                        }
                        else if (isSurfacePad)
                        {
                            questHeader += $"<color=#FFD166>Surface pad has no market — return to <b>{MushProtocol.EscapeUnityRichText(QuestDestinationPortLabel)}</b> to restock.</color>\n";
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
                var trackedQ = _questJournal.GetTrackedActiveQuest();
                string vantagePort = !string.IsNullOrEmpty(CurrentFrame?.Vantage?.Port)
                    ? CurrentFrame.Vantage.Port
                    : CurrentFrame?.Vantage?.Body;
                if (_boundTradeState != null && !string.IsNullOrEmpty(_boundTradeState.ShipHullId))
                {
                    int fuelT = Mathf.Max(0, _boundTradeState.TankTonnes);
                    int provD = Mathf.Max(0, _boundTradeState.StoresCrewDays);
                    bool pfStocked = fuelT > 0 && provD > 0;
                    string pfTag = TacSimQuestJournal.PreflightTag(pfStocked);
                    questHeader += $"<color=#FFD166><b>{pfTag} Fuel {fuelT}t | Provisions {provD}d → {MushProtocol.EscapeUnityRichText(solarMine.TargetOreSlug.Replace('_', ' '))}{stepTag}</b></color>\n";
                    if (!pfStocked && trackedQ != null)
                    {
                        bool aboardBlocked = IsAshoreBlocked();
                        bool isAboardDocked = !aboardBlocked && !string.IsNullOrEmpty(_boundTradeState.AboardDockedPortHint);
                        QuestTradeNeed restockNeed = default;
                        bool hasRestock = !aboardBlocked && _questJournal.TryGetOriginPortRestockNeed(trackedQ, out restockNeed, vantagePort);
                        if (aboardBlocked)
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
                    }
                }
            }
            // Wave 177: Real wall-clock ETA, live ship fuel/stores readiness, and destination cargo payout
            string liveRouteBlock = string.Empty;
            if (route != null)
            {
                var passage = route.Loaded ?? route.Empty;
                if (passage != null && (passage.TotalSeconds > 0.0 || passage.BurnTonnes > 0.0))
                {
                    var rsb = new StringBuilder(180);
                    string realEta = TacSimTradeAndShipState.FormatRealTransitDuration(passage.TotalSeconds);
                    int needFuelT = passage.BurnTonnes > 0.0 ? Mathf.CeilToInt((float)passage.BurnTonnes) : 0;
                    int needStoresD = passage.CrewDays > 0.0 ? Mathf.CeilToInt((float)passage.CrewDays) : 0;
                    int legCount = Math.Max(1, route.Legs.Count);
                    if (!string.IsNullOrEmpty(realEta))
                    {
                        rsb.Append($"<color=#66DDFF><b>Real transit:</b></color> {realEta} ({legCount} {(legCount == 1 ? "leg" : "legs")} · {needFuelT}t fuel · {needStoresD}d stores)\n");
                    }
                    if (_boundTradeState != null && !string.IsNullOrEmpty(_boundTradeState.ShipHullId))
                    {
                        bool lowFuel = needFuelT > 0 && _boundTradeState.TankTonnes < needFuelT;
                        bool lowStores = needStoresD > 0 && _boundTradeState.StoresCrewDays < needStoresD;
                        if (!lowFuel && !lowStores)
                        {
                            rsb.Append($"<color={TacSimQuestJournal.PreflightColorHex(TacSimQuestJournal.PreflightTag(true))}><b>{TacSimQuestJournal.PreflightTag(true)}</b></color> Empty hull: Fuel {_boundTradeState.TankTonnes}/{needFuelT}t · Stores {_boundTradeState.StoresCrewDays}/{needStoresD}d\n");
                        }
                        else
                        {
                            var shortParts = new List<string>(2);
                            if (lowFuel)
                                shortParts.Add($"Fuel {_boundTradeState.TankTonnes}/{needFuelT}t (+{needFuelT - _boundTradeState.TankTonnes}t)");
                            if (lowStores)
                                shortParts.Add($"Stores {_boundTradeState.StoresCrewDays}/{needStoresD}d (+{needStoresD - _boundTradeState.StoresCrewDays}d)");
                            rsb.Append($"<color=#FFAA44><b>[LOW SUPPLIES]</b></color> {string.Join(" · ", shortParts)}\n");
                        }
                        string portKey = route.PortId;
                        if (_boundTradeState.TryEstimateDestinationCargoNetPnl(portKey, out var netPnl))
                        {
                            var payout = netPnl.Payout;
                            bool isBestRoute = !string.IsNullOrEmpty(BestSellRoutePortId) &&
                                string.Equals(BestSellRoutePortId, portKey, StringComparison.OrdinalIgnoreCase);
                            string bestTag = isBestRoute ? " <color=#55EE99><b>[BEST SELL]</b></color>" : string.Empty;
                            long netCr = netPnl.NetPnlMinor / 100;
                            string netColor = netCr > 0 ? "#55EE99" : (netCr < 0 ? "#FF7766" : "#CCCCCC");
                            string netText = $" <color={netColor}>({netPnl.Label})</color>";
                            rsb.Append($"<color=#FFEE88><b>Cargo payout:</b></color> {MushProtocol.EscapeUnityRichText(payout.ItemSummary)} → Est. ~{payout.EstimatedGrossMinor / 100}cr{netText} at {MushProtocol.EscapeUnityRichText(payout.DestinationLabel)}{bestTag}\n");
                        }
                        if (_boundTradeState.TryFindBestOutboundArbitrageForPort(portKey, out var arb))
                        {
                            string qtyHint = arb.LoadableQty > 0
                                ? $", est. +{arb.EstTotalProfitMinor / 100}cr for {arb.LoadableQty}t"
                                : string.Empty;
                            rsb.Append($"<color=#66EEAA><b>Outbound trade:</b></color> Buy {MushProtocol.EscapeUnityRichText(arb.ItemLabel)} @ {arb.AskUnitMinor / 100}cr → Sell {MushProtocol.EscapeUnityRichText(arb.DestLabel)} @ {arb.DestBidMinor / 100}cr (+{arb.UnitSpreadMinor / 100}cr/t{qtyHint})\n");
                        }
                    }
                    liveRouteBlock = rsb.ToString();
                }
            }
            string clusterDossierBlock = string.Empty;
            if (!string.IsNullOrEmpty(SelectedClusterId))
            {
                for (int ci = 0; ci < _cachedClusters.Count; ci++)
                {
                    var cl = _cachedClusters[ci];
                    if (!string.Equals(cl.ClusterId, SelectedClusterId, StringComparison.OrdinalIgnoreCase)) continue;
                    long crPerT = (long)Math.Round(cl.TopBidMinor / 100.0);
                    long holdCr = (long)Math.Round(cl.EstFullHoldMinor / 100.0);
                    string dockNote = IsShipDockedForClusterAutopilot()
                        ? " <color=#FFBB55>(Undock first to autopilot)</color>"
                        : $" <color=#55EE99>({MushProtocol.EscapeUnityRichText(cl.AutopilotCommand)})</color>";
                    string licLine = string.Empty;
                    RefreshClusterLicenseReadiness();
                    if (!string.IsNullOrEmpty(ClusterLicenseStatusSnapshot))
                    {
                        var st = ResolveClusterLicenseStanding();
                        string licColor = !st.HasLicense
                            ? "#88CCEE"
                            : string.Equals(st.LicenseState, "active", StringComparison.OrdinalIgnoreCase)
                                ? "#55EE99"
                                : string.Equals(st.LicenseState, "grace", StringComparison.OrdinalIgnoreCase)
                                    ? "#FFDD66"
                                    : "#FF7766";
                        licLine = $"<color={licColor}><b>Prospecting {MushProtocol.EscapeUnityRichText(ClusterLicenseStatusSnapshot)}</b></color>\n";
                    }
                    clusterDossierBlock =
                        $"<color=#FFDD55><b>[ORBITAL CLUSTER] {MushProtocol.EscapeUnityRichText(cl.Label.ToUpperInvariant())}</b></color> ({MushProtocol.EscapeUnityRichText(cl.Zone)} · {MushProtocol.EscapeUnityRichText(cl.TenureSummary)} · Rocks {MushProtocol.EscapeUnityRichText(cl.RockComposition)})\n" +
                        $"<color=#66EECC><b>Top Ore:</b></color> {MushProtocol.EscapeUnityRichText(cl.TopOreLabel)} <b>{crPerT:0}cr/t</b> @ {MushProtocol.EscapeUnityRichText(cl.BestPortLabel)} · Full Hold ({cl.FreeHoldTonnes}t): ~<b>{holdCr:0}cr</b>{dockNote}\n" +
                        licLine;
                    break;
                }
            }
            _dossierText.text = clusterDossierBlock + questHeader + liveRouteBlock + CurrentFrame.BuildBodyAndRouteDossier(body, route);
            RefreshPreflightDrawer(route);

            bool hasPort = route != null && MushProtocol.TryValidateSafeCommandToken(route.PortId, out _, maxLen: 48);
            bool departBlocked = IsDepartureBlocked(out string departLabel);
            // Review B-208: Clarify that the port DEPART CTA targets the cluster's anchor port (not the belt itself).
            if (!departBlocked && !string.IsNullOrEmpty(SelectedClusterId))
            {
                if (hasPort)
                    departLabel = $"ANCHOR PORT ({route.PortId.ToUpperInvariant()})";
                else if (string.Equals(SelectedBodyId, CurrentFrame.Vantage.Body, StringComparison.OrdinalIgnoreCase) &&
                    IsShipAtVantagePort())
                    departLabel = "AT ANCHOR PORT";
            }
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
                if (_boundTradeState.IsTradeOut(sends)) return false;
                if (!_twice.PressToPay(sends, _inlineTurnaroundTotal, _pfFixBtnLbl)) return true;
                OnTurnaroundCommandsRequested?.Invoke(new List<string>(_inlineTurnaroundCmds));
                _boundTradeState.NoteTradeSent(sends);
                DrawInlineFixAsSent(sends);
                return true;
            }
            if (_inlineFixStepsAshore)
            {
                OnCommandRequested?.Invoke("+ship/leave");
                return true;
            }
            if (_inlineFixOpensExchange)
            {
                SetOpen(false);
                OnOpenExchangeRequested?.Invoke();
                return true;
            }
            return false;
        }

        private bool DrawInlineFixAsSent(string sends)
        {
            bool isOut = _boundTradeState.IsTradeOut(sends);
            if (isOut && _pfFixBtnLbl != null) _pfFixBtnLbl.text = TacSimHudController.SentLabel;
            if (_pfFixBtn != null) _pfFixBtn.interactable = !isOut;
            return isOut;
        }

        private void RefreshPreflightDrawer(SolarChartRoute route)
        {
            _inlineTurnaroundCmds.Clear();
            _inlineFixOpensExchange = false;
            _inlineFixStepsAshore = false;
            PreflightFuelReady = true;
            PreflightStoresReady = true;

            if (_preflightDrawerBar == null) return;
            if (_pfFixBtn != null) _pfFixBtn.interactable = true;

            Color okBg = new Color(0.08f, 0.32f, 0.22f, 0.95f);
            Color warnBg = new Color(0.46f, 0.20f, 0.12f, 0.96f);
            Color infoBg = new Color(0.08f, 0.18f, 0.28f, 0.94f);
            Color goldBg = new Color(0.38f, 0.28f, 0.08f, 0.95f);

            var passage = route?.Loaded ?? route?.Empty;
            int needFuelT = passage != null && passage.BurnTonnes > 0.0 ? Mathf.CeilToInt((float)passage.BurnTonnes) : 0;
            int needStoresD = passage != null && passage.CrewDays > 0.0 ? Mathf.CeilToInt((float)passage.CrewDays) : 0;
            bool hasHull = _boundTradeState != null && !string.IsNullOrEmpty(_boundTradeState.ShipHullId);

            if (!hasHull || route == null || (needFuelT <= 0 && needStoresD <= 0))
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

            int haveFuelT = Mathf.Max(0, _boundTradeState.TankTonnes);
            int haveStoresD = Mathf.Max(0, _boundTradeState.StoresCrewDays);
            PreflightFuelReady = needFuelT <= 0 || haveFuelT >= needFuelT;
            PreflightStoresReady = needStoresD <= 0 || haveStoresD >= needStoresD;

            if (_pfFuelPillBg != null) _pfFuelPillBg.color = PreflightFuelReady ? infoBg : warnBg;
            if (_pfFuelPillText != null)
            {
                _pfFuelPillText.text = PreflightFuelReady
                    ? $"FUEL {haveFuelT}/{needFuelT}t EMPTY"
                    : $"✗ FUEL {haveFuelT}/{needFuelT}t (+{needFuelT - haveFuelT}t)";
            }

            if (_pfStoresPillBg != null) _pfStoresPillBg.color = PreflightStoresReady ? infoBg : warnBg;
            if (_pfStoresPillText != null)
            {
                _pfStoresPillText.text = PreflightStoresReady
                    ? $"STORES {haveStoresD}/{needStoresD}d"
                    : $"✗ STORES {haveStoresD}/{needStoresD}d (+{needStoresD - haveStoresD}d)";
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

            bool needsFix = !PreflightFuelReady || !PreflightStoresReady;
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
                targetFuelTonnes: PreflightFuelReady ? -1 : needFuelT,
                targetStoresDays: PreflightStoresReady ? -1 : needStoresD);

            if (!PreflightFuelReady && plan.HasFuelBuy && !string.IsNullOrEmpty(plan.FuelBuyCommand))
                _inlineTurnaroundCmds.Add(plan.FuelBuyCommand);
            if (!PreflightStoresReady && plan.HasStoresBuy && !string.IsNullOrEmpty(plan.StoresBuyCommand))
                _inlineTurnaroundCmds.Add(plan.StoresBuyCommand);

            if (_inlineTurnaroundCmds.Count > 0)
            {
                if (_pfFixBtn != null) _pfFixBtn.gameObject.SetActive(true);
                bool both = _inlineTurnaroundCmds.Count == 2;
                bool fuel = !both && !PreflightFuelReady && plan.HasFuelBuy;
                _inlineTurnaroundTotal = $"{(both ? plan.TotalCostMinor : fuel ? plan.FuelBuy.CostMinor : plan.StoresBuy.CostMinor) / 100.0:0.00}cr";
                if (_pfFixBtnLbl != null)
                {
                    string what = both ? "FUEL & STORES" : fuel ? $"FUEL +{plan.FuelBuy.BuyQuantity}t" : $"STORES +{plan.StoresBuy.BuyQuantity}d";
                    _pfFixBtnLbl.text = $"TOP UP {what} ({_inlineTurnaroundTotal})";
                    string sends = string.Join("\n", _inlineTurnaroundCmds);
                    if (!DrawInlineFixAsSent(sends)) _twice.RedrawnToPay(sends, _inlineTurnaroundTotal, _pfFixBtnLbl);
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

        private void RefreshToggleHighlights()
        {
            Color on = new Color(0.20f, 0.56f, 0.76f, 1f);
            Color off = new Color(0.12f, 0.20f, 0.28f, 0.92f);
            if (_tiltBtnImg != null) _tiltBtnImg.color = IsTilted3D ? on : off;
            if (_lagBtnImg != null) _lagBtnImg.color = _showLagRings ? on : off;
            if (_routesBtnImg != null) _routesBtnImg.color = _showRoutes ? on : off;
        }

        private void RedrawOrreryTexture()
        {
            _dirty = false;
            LastOrreryHasQuestDestinationRing = false;
            if (_orreryTex == null || _pixels == null) return;

            // 1. Deep space radial gradient background
            Color32 bgOuter = new Color32(7, 11, 18, 255);
            Color32 bgInner = new Color32(15, 24, 38, 255);
            float half = TexSize * 0.5f;
            for (int y = 0; y < TexSize; y++)
            {
                float dy = (y - half) / half;
                int row = y * TexSize;
                for (int x = 0; x < TexSize; x++)
                {
                    float dx = (x - half) / half;
                    float t = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    t *= t;
                    _pixels[row + x] = new Color32(
                        (byte)(bgOuter.r + (bgInner.r - bgOuter.r) * t),
                        (byte)(bgOuter.g + (bgInner.g - bgOuter.g) * t),
                        (byte)(bgOuter.b + (bgInner.b - bgOuter.b) * t),
                        255);
                }
            }

            // Subtle azimuth crosshairs through Sun
            Color32 gridCol = new Color32(28, 44, 64, 255);
            if (CurrentFrame != null)
            {
                Vector2 sunUv = CurrentFrame.ProjectEclipticToUv(0.0, 0.0, 0.0, _zoom, _panUv, _tiltDeg, _yawDeg, out _);
                Vector2 pxSun = UvToPx(sunUv);

                for (int deg = 0; deg < 360; deg += 45)
                {
                    Vector2 outerUv = CurrentFrame.ProjectEclipticToUv(CurrentFrame.ScaleAuMax, deg, 0.0, _zoom, _panUv, _tiltDeg, _yawDeg, out _);
                    DrawLine(pxSun, UvToPx(outerUv), gridCol, dashed: true);
                }

                // 2. Planetary orbital rings
                Color32 orbitCol = new Color32(52, 72, 96, 255);
                for (int i = 0; i < CurrentFrame.Bodies.Count; i++)
                {
                    var b = CurrentFrame.Bodies[i];
                    if (!string.IsNullOrEmpty(b.ParentId) || b.RadiusAu <= 0.01) continue;
                    Color32 ringCol = string.Equals(b.Id, SelectedBodyId, StringComparison.OrdinalIgnoreCase)
                        ? new Color32(90, 175, 225, 255)
                        : (b.Here ? new Color32(140, 120, 58, 255) : orbitCol);
                    Vector2 prev = Vector2.zero;
                    const int Segs = 72;
                    for (int s = 0; s <= Segs; s++)
                    {
                        double lon = (360.0 * s) / Segs;
                        Vector2 uv = CurrentFrame.ProjectEclipticToUv(b.RadiusAu, lon, 0.0, _zoom, _panUv, _tiltDeg, _yawDeg, out _);
                        Vector2 p = UvToPx(uv);
                        if (s > 0) DrawLine(prev, p, ringCol, dashed: false);
                        prev = p;
                    }
                }

                // 3. Light-lag rings (3, 6, 12, 24 light-minutes from current body)
                if (_showLagRings)
                {
                    Color32 lagCol = new Color32(58, 122, 152, 255);
                    for (int r = 0; r < TacSimSolarChartFrame.LagRingMinutes.Length; r++)
                    {
                        var ring = CurrentFrame.ComputeLagRingUv(TacSimSolarChartFrame.LagRingMinutes[r], _zoom, _panUv, _tiltDeg, _yawDeg, steps: 80);
                        for (int k = 1; k < ring.Count; k++)
                            DrawLine(UvToPx(ring[k - 1]), UvToPx(ring[k]), lagCol, dashed: true);
                    }
                }

                // 4. Multi-leg corridor trade routes
                if (_showRoutes)
                {
                    for (int i = 0; i < CurrentFrame.Routes.Count; i++)
                    {
                        var route = CurrentFrame.Routes[i];
                        bool isQuestRoute = IsQuestDestinationRoute(route);
                        bool isSel = string.Equals(route.PortId, SelectedPortId, StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(route.Body, SelectedBodyId, StringComparison.OrdinalIgnoreCase);
                        bool highlight = isSel || isQuestRoute;
                        Color32 routeCol = isQuestRoute
                            ? new Color32(255, 224, 96, 255)
                            : (isSel ? new Color32(255, 212, 92, 255) : new Color32(165, 136, 76, 255));

                        var poly = CurrentFrame.ComputeRoutePolylineUv(route, _zoom, _panUv, _tiltDeg, _yawDeg);
                        for (int k = 1; k < poly.Count; k++)
                        {
                            Vector2 p0 = UvToPx(poly[k - 1]);
                            Vector2 p1 = UvToPx(poly[k]);
                            DrawLine(p0, p1, routeCol, dashed: !highlight);
                            if (highlight)
                            {
                                DrawLine(p0 + Vector2.up, p1 + Vector2.up, routeCol, dashed: false);
                                Vector2 pulse = Vector2.Lerp(p0, p1, _pulsePhase);
                                DrawFilledCircle(pulse, 3.5f, new Color32(255, 248, 190, 255));
                            }
                        }
                    }
                }

                // 5. Glowing Sun at center
                DrawFilledCircle(pxSun, 12f, new Color32(95, 72, 24, 255));
                DrawFilledCircle(pxSun, 8f, new Color32(215, 168, 62, 255));
                DrawFilledCircle(pxSun, 5f, new Color32(255, 240, 170, 255));

                // 6. Planetary bodies + 3D ecliptic inclination stems + selection reticles + labels
                int labelIdx = 0;
                for (int i = 0; i < CurrentFrame.Bodies.Count; i++)
                {
                    var b = CurrentFrame.Bodies[i];
                    if (!string.IsNullOrEmpty(b.ParentId)) continue;

                    Vector2 uv = CurrentFrame.ProjectBodyToUv(b, _zoom, _panUv, _tiltDeg, _yawDeg, out Vector2 footUv);
                    Vector2 p = UvToPx(uv);
                    Vector2 pf = UvToPx(footUv);

                    if (Vector2.Distance(p, pf) > 1.5f)
                    {
                        DrawLine(pf, p, new Color32(90, 130, 160, 255), dashed: false);
                        DrawFilledCircle(pf, 2f, new Color32(90, 130, 160, 255));
                    }

                    Color32 bodyCol = GetPlanetColor(b.Id, b.Here);
                    float radius = b.Here ? 6.5f : 5.0f;
                    DrawFilledCircle(p, radius, bodyCol);

                    if (b.Here)
                        DrawCircleOutline(p, 11.5f, new Color32(242, 201, 76, 255));

                    if (string.Equals(b.Id, SelectedBodyId, StringComparison.OrdinalIgnoreCase))
                        DrawCircleOutline(p, 14.5f, new Color32(92, 224, 255, 255));

                    bool isQuestBody = IsQuestDestinationBody(b);
                    if (isQuestBody)
                    {
                        DrawCircleOutline(p, 16.5f, new Color32(255, 220, 72, 255));
                        DrawCircleOutline(p, 18.0f, new Color32(255, 236, 130, 255));
                        LastOrreryHasQuestDestinationRing = true;
                    }

                    PositionBodyLabel(labelIdx++, b, uv, isQuestBody);
                }
                HideUnusedLabels(labelIdx);
            }
            else
            {
                // Clean standby Sun & concentric rings when awaiting first server frame
                Vector2 center = new Vector2(half, half);
                DrawCircleOutline(center, 60f, gridCol);
                DrawCircleOutline(center, 120f, gridCol);
                DrawCircleOutline(center, 185f, gridCol);
                DrawFilledCircle(center, 7f, new Color32(245, 211, 107, 255));
                HideUnusedLabels(0);
            }

            _orreryTex.SetPixels32(_pixels);
            _orreryTex.Apply(false, false);
        }

        private void PositionBodyLabel(int poolIndex, SolarChartBody body, Vector2 uv, bool isQuestTarget)
        {
            if (_labelsLayer == null) return;
            while (_bodyLabelPool.Count <= poolIndex)
            {
                var lbl = CreateText(_labelsLayer, "", 11, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                lbl.rectTransform.sizeDelta = new Vector2(130f, 20f);
                _bodyLabelPool.Add(lbl);
            }
            var t = _bodyLabelPool[poolIndex];
            t.gameObject.SetActive(true);
            string baseLabel = body.Here ? $"★ {body.Label}" : body.Label;
            t.text = isQuestTarget ? $"[!] {baseLabel}" : baseLabel;
            t.color = isQuestTarget
                ? new Color(1f, 0.88f, 0.34f)
                : (body.Here
                    ? new Color(0.96f, 0.82f, 0.34f)
                    : (string.Equals(body.Id, SelectedBodyId, StringComparison.OrdinalIgnoreCase)
                        ? new Color(0.45f, 0.94f, 1f)
                        : new Color(0.76f, 0.88f, 0.96f)));
            var rt = t.rectTransform;
            rt.anchorMin = uv;
            rt.anchorMax = uv;
            rt.pivot = new Vector2(0f, 0.5f);
            rt.anchoredPosition = new Vector2(10f, 2f);
        }

        private void HideUnusedLabels(int startIdx)
        {
            for (int i = startIdx; i < _bodyLabelPool.Count; i++)
            {
                if (_bodyLabelPool[i] != null)
                    _bodyLabelPool[i].gameObject.SetActive(false);
            }
        }

        private static Color32 GetPlanetColor(string id, bool here)
        {
            if (here) return new Color32(242, 201, 76, 255);
            string k = (id ?? string.Empty).ToLowerInvariant();
            if (k.Contains("mercury")) return new Color32(176, 168, 160, 255);
            if (k.Contains("venus")) return new Color32(232, 206, 146, 255);
            if (k.Contains("earth")) return new Color32(92, 174, 242, 255);
            if (k.Contains("mars")) return new Color32(218, 108, 72, 255);
            if (k.Contains("ceres")) return new Color32(116, 214, 232, 255);
            if (k.Contains("vesta")) return new Color32(198, 204, 214, 255);
            if (k.Contains("jupiter")) return new Color32(216, 166, 118, 255);
            if (k.Contains("saturn")) return new Color32(226, 202, 138, 255);
            return new Color32(160, 196, 216, 255);
        }

        private static Vector2 UvToPx(Vector2 uv)
        {
            return new Vector2(uv.x * (TexSize - 1), uv.y * (TexSize - 1));
        }

        private void Plot(int x, int y, Color32 col)
        {
            if ((uint)x >= TexSize || (uint)y >= TexSize) return;
            _pixels[y * TexSize + x] = col;
        }

        private void DrawFilledCircle(Vector2 center, float radius, Color32 col)
        {
            int cx = Mathf.RoundToInt(center.x);
            int cy = Mathf.RoundToInt(center.y);
            int r = Mathf.CeilToInt(radius);
            float rSq = radius * radius;
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (dx * dx + dy * dy <= rSq)
                        Plot(cx + dx, cy + dy, col);
                }
            }
        }

        private void DrawCircleOutline(Vector2 center, float radius, Color32 col)
        {
            int segs = Mathf.Clamp(Mathf.RoundToInt(radius * 4f), 24, 144);
            Vector2 prev = Vector2.zero;
            for (int i = 0; i <= segs; i++)
            {
                float a = (Mathf.PI * 2f * i) / segs;
                Vector2 p = new Vector2(center.x + Mathf.Cos(a) * radius, center.y + Mathf.Sin(a) * radius);
                if (i > 0) DrawLine(prev, p, col, dashed: false);
                prev = p;
            }
        }

        private void DrawLine(Vector2 a, Vector2 b, Color32 col, bool dashed)
        {
            int x0 = Mathf.RoundToInt(a.x);
            int y0 = Mathf.RoundToInt(a.y);
            int x1 = Mathf.RoundToInt(b.x);
            int y1 = Mathf.RoundToInt(b.y);
            int dx = Mathf.Abs(x1 - x0);
            int dy = Mathf.Abs(y1 - y0);
            int sx = x0 < x1 ? 1 : -1;
            int sy = y0 < y1 ? 1 : -1;
            int err = dx - dy;
            int step = 0;
            int guard = TexSize * 3;
            while (guard-- > 0)
            {
                if (!dashed || ((step / 4) % 2 == 0))
                    Plot(x0, y0, col);
                if (x0 == x1 && y0 == y1) break;
                int e2 = err * 2;
                if (e2 > -dy) { err -= dy; x0 += sx; }
                if (e2 < dx) { err += dx; y0 += sy; }
                step++;
            }
        }

        private GameObject CreatePanel(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax, Color bg)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            SetRect(go.GetComponent<RectTransform>(), anchorMin, anchorMax, offsetMin, offsetMax);
            var img = go.GetComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(img, bg);
            return go;
        }

        private Text CreateText(Transform parent, string content, int size, FontStyle style, TextAnchor align, Color color)
        {
            var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<Text>();
            t.font = _font;
            t.text = content;
            t.fontSize = size;
            t.fontStyle = style;
            t.alignment = align;
            t.color = color;
            t.supportRichText = false;
            t.raycastTarget = false;
            return t;
        }

        private Button CreateButton(Transform parent, string label, Color bg, Action onClick)
        {
            var go = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            var btn = go.GetComponent<Button>();
            TacSimUiTheme.ApplyButtonChrome(img, btn, bg, tintViaColorBlock: true);
            btn.onClick.AddListener(() => onClick?.Invoke());

            var txt = CreateText(go.transform, label, 12, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            txt.resizeTextForBestFit = true;
            txt.resizeTextMinSize = 9;
            txt.resizeTextMaxSize = 12;
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 2f), new Vector2(-6f, -2f));
            return btn;
        }

        private static void SetRect(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;
        }
    }
}
