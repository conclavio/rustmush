using System;
using System.Collections.Generic;
using System.Globalization;
using TacSim.Space;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// Interactive Solar System Holo-Orrery &amp; Astrogation Modal (`[M] STAR CHART`).
    /// Renders live `sky.chart` ephemeris keyframes with logarithmic orbital spacing, 3D tiltable/rotatable
    /// ecliptic projection, 3/6/12/24 light-minute rings, multi-leg trade corridor arcs, launch windows,
    /// and one-click authoritative navigation orders (`+ship/plan`, `+ship/order depart`, `+chart`).
    /// </summary>
    public sealed partial class TacSimSolarSystemMap : MonoBehaviour
    {
        public event Action OnRefreshChartRequested;
        public event Action<string> OnCommandRequested;
        public event Action<string> OnOpenSailingPlanRequested;
        /// <summary>The body and the site, or two nulls for the ground where the ship lies.</summary>
        public event Action<string, string> OnOpenGroundChartRequested;
        public event Action<IReadOnlyList<string>> OnTurnaroundCommandsRequested;
        public event Action OnOpenExchangeRequested;

        public bool IsOpen => _overlay != null && _overlay.activeSelf;
        public TacSimSolarChartFrame CurrentFrame { get; private set; }
        public string SelectedBodyId { get; private set; }
        public string SelectedPortId { get; private set; }
        /// <summary>The surveys of the ground, by body.</summary>
        internal TacSimSurveys Surveys { get; } = new TacSimSurveys();

        private Font _font;
        private TacSimQuestJournal _questJournal;
        private TacSimTradeAndShipState _boundTradeState;
        private SpaceFlightController _boundSpaceStage;
        private GameObject _overlay;
        private Text _headingText;
        private Text _captionText;

        private bool _dirty = true;
        // The chart selects a route by itself when it opens. An order to depart needs one that the player picked.
        private bool _routePicked;
        // The pick ends with the trip, so it goes when a voyage starts and when it is over.
        private bool _underWay;
        // The port that FocusPort was asked for. The frame at hand may be from before a trip, so the next one decides.
        private string _focusAwaitsFrame;
        // A trade update came while the chart was closed. It is drawn once, when the chart opens.
        private bool _staleWhileClosed;
        private string _statusMessage;

        public void BuildModal(Transform canvasRoot, Font sharedFont)
        {
            _font = sharedFont != null ? sharedFont : TacSimFonts.Base;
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
                Color.clear); // It dims nothing: the log beside the chart is read and written in while it is open.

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

            BuildOldSky(card);

            // Right pane: Cleared Routes / Bodies List + Dossier + One-Click Navigation Actions
            var rightPane = CreatePanel(card.transform, "AstrogationSidebar", new Vector2(0.58f, 0f), new Vector2(1f, 1f), new Vector2(8f, 14f), new Vector2(-16f, -52f), new Color(0.03f, 0.06f, 0.10f, 0.96f));

            BuildOldList(rightPane);
            BuildOldCard(rightPane);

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
            Surveys.Forget();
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
            ShowDossierFromTop();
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
            ShowDossierFromTop();
            SetOpen(true);
            RefreshSelectedDossier();
            _dirty = true;
            RedrawOrreryTexture();
        }

        /// <summary>The text of what is picked begins with what the place is.</summary>
        private void ShowDossierFromTop()
        {
            if (_dossierText != null) _dossierText.rectTransform.anchoredPosition = Vector2.zero;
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
            var t = TacSimFonts.CreateText(parent, "Text", _font, content, size, style, align, color);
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
