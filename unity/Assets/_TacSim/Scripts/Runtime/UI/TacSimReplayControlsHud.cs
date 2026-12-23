using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Arena;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    public enum ReplayRosterTeamFilter
    {
        All = 0,
        Red = 1,
        Blue = 2
    }

    public enum ReplayEventFilter
    {
        All = 0,
        HitsOnly = 1,
        FocusUnit = 2
    }

    /// <summary>
    /// Dedicated 3D Arena Match Replay Theater &amp; Live Staff Observer HUD.
    /// Renders cleanly without overlapping CommsDrawer (`x = 14..436`) or TopStrip (`y = -64..-10`):
    /// - Top-center scoreboard &amp; provenance bar (`Keyframe X of Y` vs `interpolated` vs `LIVE 1 Hz`)
    /// - Right-edge clickable Red/Blue unit focus roster (with ALL/RED/BLUE filter) &amp; clickable seek-to-event combat feed
    /// - Bottom-right transport bar with scrubber, Play/Pause, `0.5x/1x/2x/4x` speed, keyframe stepping, camera cycle, and Exit
    /// </summary>
    public sealed class TacSimReplayControlsHud : MonoBehaviour
    {
        public event Action OnCloseRequested;
        public event Action OnStopLiveWatchRequested;
        public event Action OnToggleCameraModeRequested;
        public event Action OnCycleOpticsRequested;
        public event Action OnFocusUnitChanged;

        private const int MaxRosterRows = 24;
        private const float RosterRowHeight = 22f;
        private const float RosterRowSpacing = 3f;
        private const int MaxTimelineMarkers = 32;
        private const int MaxClickableEventRows = 6;

        private sealed class PooledUnitRow
        {
            public GameObject Root;
            public Image Background;
            public Button Button;
            public Text Label;
            public int RosterIndex;
        }

        private sealed class PooledEventRow
        {
            public GameObject Root;
            public Image Background;
            public Button Button;
            public Text Label;
            public long EventTimeMs;
            public int FocusUnitIndex = -1;
        }

        private readonly struct ReplayFeedEntry
        {
            public readonly long TimeMs;
            public readonly bool IsWreck;
            public readonly bool IsHit;
            public readonly int FocusUnitIndex;
            public readonly string RichLabel;

            public ReplayFeedEntry(long timeMs, bool isWreck, bool isHit, int focusUnitIndex, string richLabel)
            {
                TimeMs = timeMs;
                IsWreck = isWreck;
                IsHit = isHit;
                FocusUnitIndex = focusUnitIndex;
                RichLabel = richLabel;
            }
        }

        private Font _font;
        private OocArenaController _arena;
        private GameObject _root;
        private Text _headerBannerText;
        private Text _provenanceLabelText;
        private Text _feedTitleText;
        private Text _eventFeedText;
        private Text _clockReadoutText;
        private Image _scrubberFill;
        private Button _playPauseBtn;
        private Text _playPauseLabel;
        private Text _speedBtnLabel;
        private Button _prevKfBtn;
        private Button _nextKfBtn;
        private Button _prevWreckBtn;
        private Button _prevEventBtn;
        private Button _nextEventBtn;
        private Button _nextWreckBtn;
        private Button _restartBtn;
        private Button _jumpEndBtn;
        private Button _back10Btn;
        private Button _fwd10Btn;
        private Button _speedBtn;
        private Image _speedBtnBg;
        private Button _unitFocusBtn;
        private Image _opticsBtnBg;
        private Text _opticsBtnLabel;
        private Button _closeBtn;
        private Text _closeBtnLabel;
        private Button _copyAarBtn;
        private Text _copyAarLabel;
        private Button _keysToggleBtn;
        private Image _keysToggleBg;
        private GameObject _keysLegendStrip;
        private Text _keysLegendText;
        private bool _showKeysLegend;
        private Button _topGunBtn;
        private Image _topGunBg;
        private Text _topGunLabel;
        private int _lastTopGunIdx = -1;
        private float _copiedAarUntil;
        private readonly Button[] _teamFilterBtns = new Button[3];
        private readonly Image[] _teamFilterBtnImages = new Image[3];
        private readonly Text[] _teamFilterBtnLabels = new Text[3];
        private ReplayRosterTeamFilter _teamFilter = ReplayRosterTeamFilter.All;
        private ReplayEventFilter _eventFilter = ReplayEventFilter.All;
        private Button _eventFilterBtn;
        private Text _eventFilterBtnLabel;
        private readonly List<PooledUnitRow> _rosterPool = new List<PooledUnitRow>(MaxRosterRows);
        private ScrollRect _rosterScroll;
        private int _rosterFocusInView = -1;
        private readonly List<PooledEventRow> _eventRowPool = new List<PooledEventRow>(MaxClickableEventRows);
        private readonly List<ReplayFeedEntry> _feedScratch = new List<ReplayFeedEntry>(24);
        private readonly List<(RectTransform rect, Image img)> _timelineMarkers = new List<(RectTransform, Image)>(MaxTimelineMarkers);
        private ulong _lastMarkerDocMatchId;
        private int _lastMarkerEventCount = -1;

        private float _nextUiRefreshAt;
        private static readonly float[] SpeedPresets = { 0.5f, 1f, 2f, 4f };

        public bool IsVisible => _root != null && _root.activeSelf;
        public ReplayRosterTeamFilter ActiveRosterTeamFilter => _teamFilter;
        public string GetTeamFilterButtonLabelForTests(int index) =>
            index >= 0 && index < _teamFilterBtnLabels.Length && _teamFilterBtnLabels[index] != null
                ? (_teamFilterBtnLabels[index].text ?? string.Empty)
                : string.Empty;
        public ReplayEventFilter ActiveEventFilter => _eventFilter;
        public string EventFilterButtonSnapshot => _eventFilterBtnLabel != null ? _eventFilterBtnLabel.text : string.Empty;
        public bool IsEventFilterButtonVisible => _eventFilterBtn != null && _eventFilterBtn.gameObject.activeSelf;
        public bool IsEventFilterInteractable => _eventFilterBtn != null && _eventFilterBtn.gameObject.activeSelf && _eventFilterBtn.interactable;
        public string ReplayEventFeedEmptyTextSnapshot =>
            _eventFeedText != null && _eventFeedText.gameObject.activeSelf ? (_eventFeedText.text ?? string.Empty) : string.Empty;
        public void CycleEventFilter()
        {
            _eventFilter = (ReplayEventFilter)(((int)_eventFilter + 1) % 3);
            UpdateEventFilterLabel();
            RefreshView();
        }
        public string HeaderBannerText => _headerBannerText != null ? _headerBannerText.text : string.Empty;
        public string ProvenanceText => _provenanceLabelText != null ? _provenanceLabelText.text : string.Empty;
        public string ClockText => _clockReadoutText != null ? _clockReadoutText.text : string.Empty;
        public string ReplayStatsSnapshot => _feedTitleText != null ? _feedTitleText.text : string.Empty;
        public string TopGunSummarySnapshot { get; private set; } = string.Empty;
        public string FocusUnitSummarySnapshot { get; private set; } = string.Empty;
        public string LastCopiedAarSummary { get; private set; } = string.Empty;
        public bool ClickCopyAarForTests() => CopyAfterActionReport();
        public string TopGunButtonSnapshot => _topGunLabel != null ? _topGunLabel.text : string.Empty;
        public bool ClickFocusTopGunForTests() => FocusTopGunUnit();
        public bool ClickJumpToEndForTests() => JumpToReplayEnd();
        public bool IsReplayPrevEventInteractable => _prevEventBtn != null && _prevEventBtn.interactable;
        public bool IsReplayNextEventInteractable => _nextEventBtn != null && _nextEventBtn.interactable;
        public bool IsReplayPrevWreckInteractable => _prevWreckBtn != null && _prevWreckBtn.interactable;
        public bool IsReplayNextWreckInteractable => _nextWreckBtn != null && _nextWreckBtn.interactable;
        public bool IsReplayUnitFocusInteractable => _unitFocusBtn != null && _unitFocusBtn.interactable;
        public bool IsReplayNonUnitSpeedSnapshot { get; private set; }
        public bool IsReplayFollowingTopGunSnapshot { get; private set; }
        public bool IsReplayKeysLegendVisible => _keysLegendStrip != null && _keysLegendStrip.activeSelf;
        public string ReplayKeysLegendText => _keysLegendText != null ? _keysLegendText.text : string.Empty;
        public void ToggleReplayKeysLegend()
        {
            _showKeysLegend = !_showKeysLegend;
            RefreshKeysLegendVisuals(_arena != null && _arena.IsLiveObserverActive);
        }
        public string ReplayOpticsButtonSnapshot => _opticsBtnLabel != null ? _opticsBtnLabel.text : string.Empty;
        public int VisibleClickableEventRowCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _eventRowPool.Count; i++)
                    if (_eventRowPool[i].Root != null && _eventRowPool[i].Root.activeSelf) n++;
                return n;
            }
        }
        public string GetClickableEventRowLabelForTests(int index)
        {
            if (index < 0 || index >= _eventRowPool.Count || _eventRowPool[index].Root == null || !_eventRowPool[index].Root.activeSelf)
                return string.Empty;
            return _eventRowPool[index].Label != null ? (_eventRowPool[index].Label.text ?? string.Empty) : string.Empty;
        }
        public bool ClickEventFeedRowForTests(int index) => HandleEventRowClick(index);
        public void SetRosterTeamFilter(ReplayRosterTeamFilter filter)
        {
            _teamFilter = filter;
            UpdateTeamFilterPillVisuals();
            RefreshView();
        }
        public string GetRosterRowSnapshotForTests(int index)
        {
            if (index < 0 || index >= _rosterPool.Count || _rosterPool[index].Label == null || !_rosterPool[index].Root.activeSelf)
                return string.Empty;
            return _rosterPool[index].Label.text ?? string.Empty;
        }
        public int VisibleTimelineMarkerCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _timelineMarkers.Count; i++)
                    if (_timelineMarkers[i].rect != null && _timelineMarkers[i].rect.gameObject.activeSelf) n++;
                return n;
            }
        }
        public bool IsReplayRestartInteractable => _restartBtn != null && _restartBtn.interactable;
        public bool IsReplayBack10Interactable => _back10Btn != null && _back10Btn.interactable;
        public bool IsReplayFwd10Interactable => _fwd10Btn != null && _fwd10Btn.interactable;
        public bool IsReplayJumpEndInteractable => _jumpEndBtn != null && _jumpEndBtn.interactable;
        public bool IsReplayPlayPauseInteractable => _playPauseBtn != null && _playPauseBtn.interactable;
        public bool IsReplaySpeedInteractable => _speedBtn != null && _speedBtn.interactable;
        public bool IsReplayTopGunInteractable => _topGunBtn != null && _topGunBtn.interactable;
        public bool IsReplayTeamFilterInteractableForTests(int index) =>
            index >= 0 && index < _teamFilterBtns.Length && _teamFilterBtns[index] != null && _teamFilterBtns[index].interactable;
        public void ClickPrevEventForTests()
        {
            _arena?.StepReplayToEvent(-1);
            RefreshView();
        }
        public void ClickNextEventForTests()
        {
            _arena?.StepReplayToEvent(+1);
            RefreshView();
        }
        public bool ClickPrevWreckForTests()
        {
            bool moved = _arena != null && _arena.StepReplayToWreck(-1);
            RefreshView();
            return moved;
        }
        public bool ClickNextWreckForTests()
        {
            bool moved = _arena != null && _arena.StepReplayToWreck(+1);
            RefreshView();
            return moved;
        }
        public void UpdateOpticsButton(int zoomLevel)
        {
            int lvl = Mathf.Clamp(zoomLevel, 0, 2);
            if (_opticsBtnLabel != null)
                _opticsBtnLabel.text = lvl == 2 ? "OPTICS 4x [Q]" : (lvl == 1 ? "OPTICS 2.5x [Q]" : "OPTICS 1x [Q]");
            if (_opticsBtnBg != null)
            {
                _opticsBtnBg.color = lvl == 2
                    ? new Color(0.14f, 0.56f, 0.68f, 0.98f)
                    : (lvl == 1 ? new Color(0.16f, 0.44f, 0.58f, 0.96f) : new Color(0.20f, 0.30f, 0.44f, 0.95f));
            }
        }
        public int VisibleRosterRowCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _rosterPool.Count; i++)
                {
                    if (_rosterPool[i].Root != null && _rosterPool[i].Root.activeSelf) n++;
                }
                return n;
            }
        }

        public void BuildHud(Transform gameplayHudRoot, Font sharedFont)
        {
            _font = sharedFont != null ? sharedFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _rosterPool.Clear();
            _eventRowPool.Clear();
            _timelineMarkers.Clear();
            _lastMarkerDocMatchId = 0;
            _lastMarkerEventCount = -1;
            _teamFilter = ReplayRosterTeamFilter.All;
            if (gameplayHudRoot == null) return;

            _root = CreatePanel(gameplayHudRoot, "ArenaReplayTheaterHud", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.clear);

            // 1. Top-Center Theater Header & Provenance Banner
            var topCard = CreatePanel(_root.transform, "ReplayTopBanner", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-390f, -132f), new Vector2(390f, -68f), new Color(0.03f, 0.06f, 0.11f, 0.94f));
            CreatePanel(topCard.transform, "TopAccent", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -3f), Vector2.zero, new Color(0.95f, 0.68f, 0.22f, 0.95f));

            _headerBannerText = CreateTxt(topCard.transform, "3D ARENA REPLAY THEATER", 15, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            _headerBannerText.supportRichText = true;
            SetRect(_headerBannerText.rectTransform, new Vector2(0f, 0.48f), new Vector2(1f, 1f), new Vector2(12f, 0f), new Vector2(-12f, -4f));

            _provenanceLabelText = CreateTxt(topCard.transform, "Waiting for replay document...", 11, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.76f, 0.88f, 0.96f));
            _provenanceLabelText.supportRichText = false;
            SetRect(_provenanceLabelText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0.48f), new Vector2(12f, 4f), new Vector2(-12f, 0f));

            // 2. Right-Edge Spectator Roster (with ALL/RED/BLUE filter) & Clickable Shot/Wreck Feed
            var sideCard = CreatePanel(_root.transform, "ReplayRosterAndFeed", new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-366f, -540f), new Vector2(-16f, -74f), new Color(0.03f, 0.06f, 0.11f, 0.92f));
            var rHdr = CreateTxt(sideCard.transform, "UNIT CAMERAS [TAB]", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.45f, 0.92f, 1f));
            SetRect(rHdr.rectTransform, new Vector2(0f, 1f), new Vector2(0.56f, 1f), new Vector2(10f, -26f), new Vector2(-4f, -4f));

            var filterRow = CreatePanel(sideCard.transform, "ReplayTeamFilterRow", new Vector2(0.57f, 1f), new Vector2(1f, 1f), new Vector2(0f, -26f), new Vector2(-8f, -4f), Color.clear);
            var fHlg = filterRow.AddComponent<HorizontalLayoutGroup>();
            fHlg.spacing = 3f; fHlg.childControlWidth = true; fHlg.childControlHeight = true; fHlg.childForceExpandWidth = true;
            string[] filterLabels = { "ALL", "RED", "BLUE" };
            for (int f = 0; f < 3; f++)
            {
                var captured = (ReplayRosterTeamFilter)f;
                var fb = CreateBtn(filterRow.transform, filterLabels[f], new Color(0.14f, 0.24f, 0.34f), () => SetRosterTeamFilter(captured));
                var fl = fb.GetComponentInChildren<Text>();
                if (fl != null) fl.fontSize = 9;
                _teamFilterBtns[f] = fb;
                _teamFilterBtnImages[f] = fb.GetComponent<Image>();
                _teamFilterBtnLabels[f] = fl;
            }
            UpdateTeamFilterPillVisuals();

            // About ten rows fit, and a 12v12 has 24, so the rows scroll inside a mask.
            var rosterViewport = CreatePanel(sideCard.transform, "ReplayRosterViewport", new Vector2(0f, 0.36f), new Vector2(1f, 1f), new Vector2(8f, 6f), new Vector2(-8f, -30f), Color.clear);
            rosterViewport.AddComponent<RectMask2D>();
            var rosterArea = CreatePanel(rosterViewport.transform, "ReplayRosterRows", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, Color.clear);
            var rosterContent = rosterArea.GetComponent<RectTransform>();
            rosterContent.pivot = new Vector2(0.5f, 1f);
            _rosterScroll = rosterViewport.AddComponent<ScrollRect>();
            _rosterScroll.viewport = rosterViewport.GetComponent<RectTransform>();
            _rosterScroll.content = rosterContent;
            _rosterScroll.horizontal = false;
            _rosterScroll.movementType = ScrollRect.MovementType.Clamped;
            _rosterScroll.scrollSensitivity = 28f;
            _rosterFocusInView = -1;
            var vlg = rosterArea.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = RosterRowSpacing;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            for (int i = 0; i < MaxRosterRows; i++)
            {
                var row = new PooledUnitRow { RosterIndex = i };
                var btn = CreateBtn(rosterArea.transform, string.Empty, new Color(0.12f, 0.18f, 0.26f, 0.92f), () =>
                {
                    if (_arena != null)
                    {
                        _arena.SelectReplayFocusUnit(row.RosterIndex);
                        OnFocusUnitChanged?.Invoke();
                        RefreshView();
                    }
                });
                btn.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, RosterRowHeight);
                var lbl = btn.GetComponentInChildren<Text>();
                if (lbl != null)
                {
                    lbl.fontSize = 11;
                    lbl.alignment = TextAnchor.MiddleLeft;
                    lbl.supportRichText = true;
                    SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 0f), new Vector2(-8f, 0f));
                }
                row.Root = btn.gameObject;
                row.Button = btn;
                row.Background = btn.GetComponent<Image>();
                row.Label = lbl;
                row.Root.SetActive(false);
                _rosterPool.Add(row);
            }

            _feedTitleText = CreateTxt(sideCard.transform, "SHOTS & WRECKS TIMELINE", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.78f, 0.38f));
            SetRect(_feedTitleText.rectTransform, new Vector2(0f, 0.31f), new Vector2(0.76f, 0.36f), new Vector2(10f, 0f), new Vector2(-4f, 0f));

            _eventFilterBtn = CreateBtn(sideCard.transform, "EV: ALL", new Color(0.16f, 0.26f, 0.38f), CycleEventFilter);
            SetRect(_eventFilterBtn.GetComponent<RectTransform>(), new Vector2(0.77f, 0.31f), new Vector2(1f, 0.36f), new Vector2(2f, 2f), new Vector2(-8f, -2f));
            _eventFilterBtnLabel = _eventFilterBtn.GetComponentInChildren<Text>();
            if (_eventFilterBtnLabel != null) _eventFilterBtnLabel.fontSize = 9;

            var feedBg = CreatePanel(sideCard.transform, "ReplayEventFeedBox", new Vector2(0f, 0f), new Vector2(1f, 0.31f), new Vector2(8f, 8f), new Vector2(-8f, -2f), new Color(0.02f, 0.04f, 0.08f, 0.90f));
            _eventFeedText = CreateTxt(feedBg.transform, "No shots yet.", 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.84f, 0.90f, 0.96f));
            _eventFeedText.supportRichText = true;
            _eventFeedText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_eventFeedText.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 6f), new Vector2(-8f, -6f));

            var evList = CreatePanel(feedBg.transform, "ReplayClickableEventsList", Vector2.zero, Vector2.one, new Vector2(4f, 4f), new Vector2(-4f, -4f), Color.clear);
            var evVlg = evList.AddComponent<VerticalLayoutGroup>();
            evVlg.spacing = 2f;
            evVlg.childControlWidth = true;
            evVlg.childControlHeight = false;
            evVlg.childForceExpandWidth = true;
            evVlg.childForceExpandHeight = false;

            for (int e = 0; e < MaxClickableEventRows; e++)
            {
                int capturedIdx = e;
                var evRow = new PooledEventRow();
                var eBtn = CreateBtn(evList.transform, string.Empty, new Color(0.08f, 0.12f, 0.18f, 0.90f), () => HandleEventRowClick(capturedIdx));
                eBtn.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 20f);
                var eLbl = eBtn.GetComponentInChildren<Text>();
                if (eLbl != null)
                {
                    eLbl.fontSize = 10;
                    eLbl.alignment = TextAnchor.MiddleLeft;
                    eLbl.supportRichText = true;
                    SetRect(eLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 0f), new Vector2(-6f, 0f));
                }
                evRow.Root = eBtn.gameObject;
                evRow.Button = eBtn;
                evRow.Background = eBtn.GetComponent<Image>();
                evRow.Label = eLbl;
                evRow.Root.SetActive(false);
                _eventRowPool.Add(evRow);
            }

            // 3. Bottom-Right Transport Bar (anchored strictly right of CommsDrawer x = 452..-16)
            var bar = CreatePanel(_root.transform, "ReplayTransportBar", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(452f, 16f), new Vector2(-16f, 114f), new Color(0.03f, 0.07f, 0.12f, 0.94f));

            // Top row inside transport bar: Timeline progress track + clock
            var trackRow = CreatePanel(bar.transform, "TimelineRow", new Vector2(0f, 0.56f), new Vector2(1f, 1f), new Vector2(10f, 2f), new Vector2(-10f, -6f), Color.clear);
            _clockReadoutText = CreateTxt(trackRow.transform, "0:00 / 0:00", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.65f, 0.94f, 1f));
            SetRect(_clockReadoutText.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(126f, 0f));

            // Clickable segmented seek scrubber (10 quick-jump bins across the track for reliable click-seek in both Unity & headless)
            var trackBg = CreatePanel(trackRow.transform, "ScrubberTrack", new Vector2(0f, 0.16f), new Vector2(1f, 0.84f), new Vector2(132f, 0f), new Vector2(-4f, 0f), new Color(0.08f, 0.14f, 0.22f, 0.95f));
            var fillGo = CreatePanel(trackBg.transform, "ScrubberFill", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, Vector2.zero, new Color(0.24f, 0.78f, 0.96f, 0.95f));
            _scrubberFill = fillGo.GetComponent<Image>();
            _scrubberFill.raycastTarget = false;

            // Pooled timeline highlight markers (crimson wrecks + gold hits plotted across scrubber track)
            for (int m = 0; m < MaxTimelineMarkers; m++)
            {
                var mGo = CreatePanel(trackBg.transform, $"TimelineMarker_{m}", new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(-1.5f, -2f), new Vector2(1.5f, 2f), new Color(1f, 0.78f, 0.24f, 0.95f));
                var mImg = mGo.GetComponent<Image>();
                mImg.raycastTarget = false;
                mGo.SetActive(false);
                _timelineMarkers.Add((mGo.GetComponent<RectTransform>(), mImg));
            }

            const int SeekBins = 20;
            for (int b = 0; b < SeekBins; b++)
            {
                float frac = (b + 0.5f) / SeekBins;
                var binGo = CreatePanel(trackBg.transform, $"SeekBin_{b}", new Vector2(b / (float)SeekBins, 0f), new Vector2((b + 1) / (float)SeekBins, 1f), Vector2.zero, Vector2.zero, new Color(1f, 1f, 1f, 0.001f));
                var binBtn = binGo.AddComponent<Button>();
                binBtn.targetGraphic = binGo.GetComponent<Image>();
                binBtn.onClick.AddListener(() =>
                {
                    if (_arena != null && _arena.IsReplayModeActive && _arena.ActiveReplayDoc != null && _arena.ActiveReplayDoc.EndMs > 0)
                    {
                        _arena.SeekReplayMs(_arena.ActiveReplayDoc.EndMs * frac);
                        RefreshView();
                    }
                });
            }

            // Bottom row inside transport bar: Playback & Camera Controls
            var ctrlRow = CreatePanel(bar.transform, "TransportControls", new Vector2(0f, 0f), new Vector2(1f, 0.54f), new Vector2(10f, 6f), new Vector2(-10f, -2f), Color.clear);
            var hlg = ctrlRow.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 5f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;

            _restartBtn = CreateBtn(ctrlRow.transform, "0:00 [R]", new Color(0.16f, 0.30f, 0.42f), () =>
            {
                _arena?.RestartReplayFromStart();
                RefreshView();
            });
            _prevKfBtn = CreateBtn(ctrlRow.transform, "<< KF", new Color(0.14f, 0.28f, 0.40f), () =>
            {
                _arena?.StepReplayKeyframe(-1);
                RefreshView();
            });
            _prevWreckBtn = CreateBtn(ctrlRow.transform, "<< WRECK", new Color(0.50f, 0.16f, 0.18f), () =>
            {
                _arena?.StepReplayToWreck(-1);
                RefreshView();
            });
            _prevEventBtn = CreateBtn(ctrlRow.transform, "<< EV", new Color(0.42f, 0.24f, 0.14f), () =>
            {
                _arena?.StepReplayToEvent(-1);
                RefreshView();
            });
            _back10Btn = CreateBtn(ctrlRow.transform, "-10s", new Color(0.14f, 0.28f, 0.40f), () =>
            {
                if (_arena != null) _arena.SeekReplayMs(_arena.ReplayCursorMs - 10000f);
                RefreshView();
            });
            _playPauseBtn = CreateBtn(ctrlRow.transform, "PAUSE [SPC]", new Color(0.16f, 0.48f, 0.36f), () =>
            {
                _arena?.ToggleReplayPlaying();
                RefreshView();
            });
            _playPauseLabel = _playPauseBtn.GetComponentInChildren<Text>();

            _fwd10Btn = CreateBtn(ctrlRow.transform, "+10s", new Color(0.14f, 0.28f, 0.40f), () =>
            {
                if (_arena != null) _arena.SeekReplayMs(_arena.ReplayCursorMs + 10000f);
                RefreshView();
            });
            _nextEventBtn = CreateBtn(ctrlRow.transform, "EV >>", new Color(0.46f, 0.26f, 0.14f), () =>
            {
                _arena?.StepReplayToEvent(+1);
                RefreshView();
            });
            _nextWreckBtn = CreateBtn(ctrlRow.transform, "WRECK >> [W]", new Color(0.56f, 0.16f, 0.18f), () =>
            {
                _arena?.StepReplayToWreck(+1);
                RefreshView();
            });
            _nextKfBtn = CreateBtn(ctrlRow.transform, "KF >>", new Color(0.14f, 0.28f, 0.40f), () =>
            {
                _arena?.StepReplayKeyframe(+1);
                RefreshView();
            });
            _jumpEndBtn = CreateBtn(ctrlRow.transform, "END", new Color(0.16f, 0.30f, 0.42f), () => JumpToReplayEnd());
            _speedBtn = CreateBtn(ctrlRow.transform, "1x", new Color(0.32f, 0.28f, 0.16f), CyclePlaybackSpeed);
            _speedBtnBg = _speedBtn.GetComponent<Image>();
            _speedBtnLabel = _speedBtn.GetComponentInChildren<Text>();

            _unitFocusBtn = CreateBtn(ctrlRow.transform, "UNIT [TAB]", new Color(0.18f, 0.34f, 0.48f), () =>
            {
                _arena?.CycleReplayFocusUnit(+1);
                OnFocusUnitChanged?.Invoke();
                RefreshView();
            });
            _topGunBtn = CreateBtn(ctrlRow.transform, "TOP GUN", new Color(0.42f, 0.34f, 0.12f), () => FocusTopGunUnit());
            _topGunBg = _topGunBtn.GetComponent<Image>();
            _topGunLabel = _topGunBtn.GetComponentInChildren<Text>();
            CreateBtn(ctrlRow.transform, "CAM [V]", new Color(0.24f, 0.28f, 0.46f), () => OnToggleCameraModeRequested?.Invoke());
            var optBtn = CreateBtn(ctrlRow.transform, "OPTICS 1x [Q]", new Color(0.20f, 0.30f, 0.44f), () => OnCycleOpticsRequested?.Invoke());
            _opticsBtnBg = optBtn.GetComponent<Image>();
            _opticsBtnLabel = optBtn.GetComponentInChildren<Text>();

            _copyAarBtn = CreateBtn(ctrlRow.transform, "COPY AAR", new Color(0.16f, 0.34f, 0.46f), () => CopyAfterActionReport());
            _copyAarLabel = _copyAarBtn.GetComponentInChildren<Text>();

            _keysToggleBtn = CreateBtn(ctrlRow.transform, "KEYS ?", new Color(0.16f, 0.26f, 0.38f), ToggleReplayKeysLegend);
            _keysToggleBg = _keysToggleBtn.GetComponent<Image>();

            _closeBtn = CreateBtn(ctrlRow.transform, "CLOSE [ESC]", new Color(0.50f, 0.18f, 0.20f), () =>
            {
                if (_arena != null && _arena.IsLiveObserverActive)
                    OnStopLiveWatchRequested?.Invoke();
                OnCloseRequested?.Invoke();
            });
            _closeBtnLabel = _closeBtn.GetComponentInChildren<Text>();

            // Collapsible Replay / Live Observer Keyboard Shortcut Legend Strip docked cleanly above ReplayTransportBar
            _keysLegendStrip = CreatePanel(_root.transform, "ReplayKeysLegendStrip", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(452f, 118f), new Vector2(-16f, 144f), new Color(0.03f, 0.08f, 0.14f, 0.94f));
            _keysLegendText = CreateTxt(_keysLegendStrip.transform, string.Empty, 11, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.76f, 0.94f, 1f));
            SetRect(_keysLegendText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-10f, 0f));
            _keysLegendStrip.SetActive(false);

            _root.SetActive(false);
        }

        public void BindArena(OocArenaController arena)
        {
            if (_arena != null) _arena.OnReplayStateChanged -= RefreshView;
            _arena = arena;
            if (_arena != null) _arena.OnReplayStateChanged += RefreshView;
            RefreshView();
        }

        private void OnDestroy()
        {
            if (_arena != null) _arena.OnReplayStateChanged -= RefreshView;
            _arena = null;
        }

        public void ResetSessionState()
        {
            _teamFilter = ReplayRosterTeamFilter.All;
            _eventFilter = ReplayEventFilter.All;
            _showKeysLegend = false;
            LastCopiedAarSummary = string.Empty;
            _lastTopGunIdx = -1;
            _copiedAarUntil = 0f;
            UpdateTeamFilterPillVisuals();
            UpdateEventFilterLabel();
            RefreshKeysLegendVisuals(false);
            if (_root != null) _root.SetActive(false);
        }

        private void RefreshKeysLegendVisuals(bool isLive)
        {
            if (_keysLegendStrip != null)
                _keysLegendStrip.SetActive(_showKeysLegend);
            if (_keysToggleBg != null)
                _keysToggleBg.color = _showKeysLegend ? new Color(0.20f, 0.50f, 0.66f) : new Color(0.16f, 0.26f, 0.38f);
            if (_keysLegendText != null)
            {
                _keysLegendText.text = isLive
                    ? "TAB/Shift+TAB Unit  ·  1–6 Unit  ·  V Camera  ·  Q Optics  ·  ESC Stop Live Watch"
                    : "SPC Play/Pause  ·  [ / ] Hit  ·  W/Shift+W Wreck  ·  ←/→ KF (Shift ±1s)  ·  - / + Speed  ·  0/R Start · Shift+R End  ·  G Top Gun  ·  1–6/TAB Unit  ·  V Cam  ·  ESC Close";
            }
        }

        private void UpdateEventFilterLabel()
        {
            if (_eventFilterBtnLabel == null) return;
            _eventFilterBtnLabel.text = _eventFilter == ReplayEventFilter.HitsOnly
                ? "EV: HITS"
                : (_eventFilter == ReplayEventFilter.FocusUnit ? "EV: FOCUS" : "EV: ALL");
        }

        private void UpdateTeamFilterPillVisuals()
        {
            Color[] activeCols =
            {
                new Color(0.20f, 0.50f, 0.66f, 1f),
                new Color(0.72f, 0.22f, 0.22f, 1f),
                new Color(0.20f, 0.48f, 0.84f, 1f)
            };
            for (int i = 0; i < _teamFilterBtnImages.Length; i++)
            {
                if (_teamFilterBtnImages[i] == null) continue;
                bool active = i == (int)_teamFilter;
                _teamFilterBtnImages[i].color = active ? activeCols[i] : new Color(0.12f, 0.18f, 0.26f, 0.90f);
            }
        }

        private bool HandleEventRowClick(int index)
        {
            if (_arena == null || !_arena.IsReplayModeActive || index < 0 || index >= _eventRowPool.Count)
                return false;
            var ev = _eventRowPool[index];
            if (ev?.Root == null || !ev.Root.activeSelf)
                return false;
            // Capture before SeekReplayMs triggers OnReplayStateChanged -> RefreshView(), which repools event rows
            long targetTimeMs = ev.EventTimeMs;
            int targetFocusIdx = ev.FocusUnitIndex;
            _arena.ReplayPlaying = false;
            _arena.SeekReplayMs(targetTimeMs);
            var doc = _arena.ActiveReplayDoc;
            if (doc != null && targetFocusIdx >= 0 && targetFocusIdx < doc.Roster.Count)
            {
                _arena.SelectReplayFocusUnit(targetFocusIdx);
                OnFocusUnitChanged?.Invoke();
            }
            RefreshView();
            return true;
        }

        private bool CopyAfterActionReport()
        {
            if (_arena == null || _arena.IsLiveObserverActive) return false;
            var doc = _arena.ActiveReplayDoc;
            if (doc == null) return false;
            var frame = _arena.LatestReplayFrame;
            var teamStats = TacSimArenaReplayModel.ComputeTeamReplaySummary(doc, _arena.ReplayCursorMs);
            string plainTopGun = string.IsNullOrEmpty(TopGunSummarySnapshot)
                ? string.Empty
                : System.Text.RegularExpressions.Regex.Replace(TopGunSummarySnapshot, "<[^>]+>", string.Empty);
            string aar = TacSimArenaReplayModel.FormatReplayAfterActionReport(doc, frame, teamStats, plainTopGun);
            if (string.IsNullOrEmpty(aar)) return false;
            aar = System.Text.RegularExpressions.Regex.Replace(aar, "<[^>]+>", string.Empty);
            LastCopiedAarSummary = aar;
            try { GUIUtility.systemCopyBuffer = aar; } catch { /* headless runtime */ }
            _copiedAarUntil = Time.unscaledTime + 1.8f;
            if (_copyAarLabel != null) _copyAarLabel.text = "COPIED";
            return true;
        }

        public void CyclePlaybackSpeed()
        {
            if (_arena == null || !_arena.IsReplayModeActive || _arena.ActiveReplayDoc == null || _arena.ActiveReplayDoc.EndMs <= 0) return;
            int idx = 1;
            for (int i = 0; i < SpeedPresets.Length; i++)
            {
                if (Mathf.Abs(_arena.ReplayPlaybackSpeed - SpeedPresets[i]) < 0.05f)
                {
                    idx = (i + 1) % SpeedPresets.Length;
                    break;
                }
            }
            _arena.SetReplaySpeed(SpeedPresets[idx]);
            RefreshView();
        }

        private void Update()
        {
            if (_arena == null || _root == null) return;
            bool show = _arena.IsReplayModeActive || _arena.IsLiveObserverActive;
            if (_root.activeSelf != show)
            {
                _root.SetActive(show);
                if (show) RefreshView();
            }
            if (!show) return;

            if (Time.unscaledTime >= _nextUiRefreshAt)
            {
                _nextUiRefreshAt = Time.unscaledTime + 0.12f;
                RefreshView();
            }
        }

        public void RefreshView()
        {
            if (_root == null) return;
            bool show = _arena != null && (_arena.IsReplayModeActive || _arena.IsLiveObserverActive) && !_arena.IsArenaActive;
            if (_root.activeSelf != show) _root.SetActive(show);
            if (!show) return;

            bool isLive = _arena.IsLiveObserverActive;
            var doc = _arena.ActiveReplayDoc;
            var frame = _arena.LatestReplayFrame;
            var obs = _arena.ActiveObserverPicture;

            if (isLive && obs != null)
            {
                string floorTxt = obs.FloorMs.HasValue ? $" · FLOOR {obs.FloorMs.Value}ms" : string.Empty;
                int redAlive = frame != null ? frame.RedAliveCount : 0;
                int blueAlive = frame != null ? frame.BlueAliveCount : 0;
                string liveLead = redAlive > blueAlive
                    ? $"  ·  <color=#FF8877>RED +{redAlive - blueAlive}</color>"
                    : (blueAlive > redAlive
                        ? $"  ·  <color=#77BBFF>BLUE +{blueAlive - redAlive}</color>"
                        : "  ·  <color=#CCDDEE>TIED</color>");
                _headerBannerText.text =
                    $"<color=#66FFAA>[LIVE OBSERVER]</color> MATCH #{obs.MatchId} [{MushProtocol.EscapeUnityRichText(obs.Tempo.ToUpperInvariant())}{floorTxt}]   |   " +
                    $"<color=#FF6655>RED {redAlive}</color> vs <color=#55AAFF>BLUE {blueAlive}</color>{liveLead}   |   IN FLIGHT: {obs.InFlight}";
                _provenanceLabelText.text = "Live: the arena's own positions, at most once an arena second.";
                _clockReadoutText.text = $"{TacSimArenaReplayModel.FormatClockText(obs.NowMs)} (LIVE)";
                if (_scrubberFill != null)
                    _scrubberFill.rectTransform.anchorMax = new Vector2(1f, 1f);
            }
            else if (doc != null)
            {
                string outcomeTxt = MushProtocol.EscapeUnityRichText(TacSimArenaReplayModel.FormatOutcomeWords(doc.Outcome, doc.Reason));
                string modeTag = !string.IsNullOrEmpty(doc.Mode) && !string.Equals(doc.Mode, "skirmish", StringComparison.OrdinalIgnoreCase)
                    ? $" [{MushProtocol.EscapeUnityRichText(doc.Mode.ToUpperInvariant())}]"
                    : string.Empty;
                int redAlive = frame != null ? frame.RedAliveCount : 0;
                int blueAlive = frame != null ? frame.BlueAliveCount : 0;
                string leadTag = redAlive > blueAlive
                    ? $"  ·  <color=#FF8877>RED +{redAlive - blueAlive}</color>"
                    : (blueAlive > redAlive
                        ? $"  ·  <color=#77BBFF>BLUE +{blueAlive - redAlive}</color>"
                        : "  ·  <color=#CCDDEE>TIED</color>");
                var teamStats = TacSimArenaReplayModel.ComputeTeamReplaySummary(doc, _arena.ReplayCursorMs);
                string redAcc = teamStats.RedShots > 0 ? $" ({teamStats.RedAccuracyPct}%)" : string.Empty;
                string blueAcc = teamStats.BlueShots > 0 ? $" ({teamStats.BlueAccuracyPct}%)" : string.Empty;
                string truncTag = (doc.Truncated || doc.Cut.Count > 0)
                    ? (doc.Cut.Count > 0
                        ? $"   <color=#FFAA44>[TRUNCATED: {MushProtocol.EscapeUnityRichText(string.Join(",", doc.Cut))}]</color>"
                        : "   <color=#FFAA44>[TRUNCATED]</color>")
                    : string.Empty;
                _headerBannerText.text =
                    $"<color=#FFCC55>[REPLAY]</color> MATCH #{doc.MatchId}{modeTag} — {outcomeTxt}   |   " +
                    $"<color=#FF6655>RED {redAlive}/{teamStats.RedTotal}{redAcc}</color> vs <color=#55AAFF>BLUE {blueAlive}/{teamStats.BlueTotal}{blueAcc}</color>{leadTag}{truncTag}";
                string baseProv = TacSimArenaReplayModel.FormatFrameSourceLabel(doc, frame);
                _provenanceLabelText.text = (doc.Truncated || doc.Cut.Count > 0)
                    ? $"{baseProv} (Tape truncated{(doc.Cut.Count > 0 ? $": {string.Join(", ", doc.Cut)}" : string.Empty)})"
                    : baseProv;
                long curMs = (long)Mathf.Round(_arena.ReplayCursorMs);
                float frac = doc.EndMs > 0 ? Mathf.Clamp01(_arena.ReplayCursorMs / doc.EndMs) : 0f;
                int pct = Mathf.RoundToInt(frac * 100f);
                long remSecTotal = doc.EndMs > 0 ? Math.Max(0L, (long)Mathf.Ceil((doc.EndMs - curMs) / 1000f)) : 0L;
                long remMin = remSecTotal / 60L;
                long remSec = remSecTotal % 60L;
                string kfPart = doc.Keyframes.Count > 0
                    ? $" · KF {(frame != null ? Mathf.Clamp(frame.BeforeKeyframeIndex + 1, 1, doc.Keyframes.Count) : 1)}/{doc.Keyframes.Count}"
                    : string.Empty;
                _clockReadoutText.text = doc.EndMs > 0
                    ? $"{TacSimArenaReplayModel.FormatClockText(curMs)} / {TacSimArenaReplayModel.FormatClockText(doc.EndMs)} ({pct}%) · -{remMin}:{remSec:00}{kfPart}"
                    : $"{TacSimArenaReplayModel.FormatClockText(curMs)} / {TacSimArenaReplayModel.FormatClockText(doc.EndMs)}{kfPart}";
                if (_scrubberFill != null)
                    _scrubberFill.rectTransform.anchorMax = new Vector2(frac, 1f);
            }
            else
            {
                _headerBannerText.text = $"<color=#FFCC55>[REPLAY]</color> MATCH #{_arena.ActiveSpectatorMatchId} — LOADING TAPE...";
                _provenanceLabelText.text = "Waiting for the replay document from mushd...";
                _clockReadoutText.text = "0:00 / 0:00";
                if (_scrubberFill != null)
                    _scrubberFill.rectTransform.anchorMax = new Vector2(0f, 1f);
            }

            bool hasDuration = !isLive && doc != null && doc.EndMs > 0;
            bool atStart = !isLive && doc != null && _arena.ReplayCursorMs <= 0.5f;
            bool atEnd = !isLive && doc != null && (!hasDuration || _arena.ReplayCursorMs >= doc.EndMs - 0.5f);
            if (_restartBtn != null) _restartBtn.interactable = !isLive && doc != null && !atStart;
            if (_jumpEndBtn != null) _jumpEndBtn.interactable = !isLive && doc != null && !atEnd;
            if (_prevKfBtn != null) _prevKfBtn.interactable = !isLive && doc != null && !atStart;
            if (_nextKfBtn != null) _nextKfBtn.interactable = !isLive && doc != null && !atEnd;
            if (_prevWreckBtn != null) _prevWreckBtn.interactable = hasDuration && TacSimArenaReplayModel.FindAdjacentWreckMs(doc, _arena.ReplayCursorMs, -1).HasValue;
            if (_prevEventBtn != null) _prevEventBtn.interactable = hasDuration && TacSimArenaReplayModel.FindAdjacentCombatHighlightMs(doc, _arena.ReplayCursorMs, -1).HasValue;
            if (_nextEventBtn != null) _nextEventBtn.interactable = hasDuration && TacSimArenaReplayModel.FindAdjacentCombatHighlightMs(doc, _arena.ReplayCursorMs, +1).HasValue;
            if (_nextWreckBtn != null) _nextWreckBtn.interactable = hasDuration && TacSimArenaReplayModel.FindAdjacentWreckMs(doc, _arena.ReplayCursorMs, +1).HasValue;
            if (_unitFocusBtn != null)
                _unitFocusBtn.interactable = (doc != null && doc.Roster.Count > 1) || (isLive && obs != null && obs.Units.Count > 1);
            RefreshKeysLegendVisuals(isLive);
            if (_back10Btn != null) _back10Btn.interactable = !isLive && doc != null && !atStart;
            if (_fwd10Btn != null) _fwd10Btn.interactable = !isLive && doc != null && !atEnd;
            if (_playPauseBtn != null) _playPauseBtn.interactable = hasDuration;
            if (_speedBtn != null) _speedBtn.interactable = hasDuration;
            if (_copyAarBtn != null) _copyAarBtn.interactable = !isLive && doc != null;
            if (_eventFilterBtn != null)
            {
                _eventFilterBtn.gameObject.SetActive(!isLive && doc != null);
                _eventFilterBtn.interactable = !isLive && doc != null &&
                    (doc.Shots.Count > 0 || doc.Destroyed.Count > 0 || _eventFilter != ReplayEventFilter.All);
            }
            if (_copyAarLabel != null)
                _copyAarLabel.text = _copiedAarUntil > 0f && Time.unscaledTime < _copiedAarUntil ? "COPIED" : "COPY AAR";

            if (_playPauseLabel != null)
                _playPauseLabel.text = isLive ? "LIVE 1Hz" : (_arena.ReplayPlaying ? "PAUSE [SPC]" : "PLAY [SPC]");
            if (_speedBtnLabel != null)
                _speedBtnLabel.text = isLive ? "LIVE" : $"{_arena.ReplayPlaybackSpeed:0.#}x";
            bool nonUnitSpeed = hasDuration && Mathf.Abs(_arena.ReplayPlaybackSpeed - 1f) > 0.05f;
            IsReplayNonUnitSpeedSnapshot = nonUnitSpeed;
            if (_speedBtnBg != null)
                _speedBtnBg.color = nonUnitSpeed ? new Color(0.56f, 0.36f, 0.12f) : new Color(0.32f, 0.28f, 0.16f);
            if (_closeBtnLabel != null)
                _closeBtnLabel.text = isLive ? "STOP WATCH [ESC]" : "CLOSE [ESC]";

            RefreshTimelineMarkers(doc, isLive);
            ComputeCumulativeUnitStats(doc, isLive, out int[] unitShots, out int[] unitHits, out int[] unitKills, out int topGunIdx);
            _lastTopGunIdx = topGunIdx;
            if (_topGunBtn != null)
            {
                bool hasTopGun = !isLive && doc != null && topGunIdx >= 0 && topGunIdx < doc.Roster.Count;
                bool following = hasTopGun && _arena != null && _arena.ReplayFocusUnitIndex == topGunIdx;
                _topGunBtn.interactable = hasTopGun && !following;
                if (_topGunLabel != null)
                    _topGunLabel.text = hasTopGun ? $"MVP: {doc.Roster[topGunIdx].Callsign}" : "TOP GUN";
                IsReplayFollowingTopGunSnapshot = following;
                if (_topGunBg != null)
                {
                    _topGunBg.color = following
                        ? new Color(0.68f, 0.52f, 0.14f, 1f)
                        : new Color(0.38f, 0.30f, 0.12f, 0.94f);
                }
            }
            RefreshRosterRows(doc, frame, obs, isLive, unitShots, unitHits, unitKills);
            RefreshEventFeed(doc, obs, isLive, unitShots, unitHits, unitKills, topGunIdx);
        }

        private bool FocusTopGunUnit()
        {
            if (_arena == null || !_arena.IsReplayModeActive || _arena.ActiveReplayDoc == null) return false;
            var doc = _arena.ActiveReplayDoc;
            if (_lastTopGunIdx < 0 || _lastTopGunIdx >= doc.Roster.Count) return false;
            _arena.SelectReplayFocusUnit(_lastTopGunIdx);
            OnFocusUnitChanged?.Invoke();
            RefreshView();
            return true;
        }

        private bool JumpToReplayEnd()
        {
            if (_arena == null || !_arena.IsReplayModeActive || _arena.ActiveReplayDoc == null || _arena.ActiveReplayDoc.EndMs <= 0) return false;
            _arena.ReplayPlaying = false;
            _arena.SeekReplayMs(_arena.ActiveReplayDoc.EndMs);
            RefreshView();
            return true;
        }

        private void ComputeCumulativeUnitStats(
            ArenaReplayDocument doc,
            bool isLive,
            out int[] unitShots,
            out int[] unitHits,
            out int[] unitKills,
            out int topGunIdx)
        {
            if (isLive || doc == null || _arena == null)
            {
                unitShots = Array.Empty<int>();
                unitHits = Array.Empty<int>();
                unitKills = Array.Empty<int>();
                topGunIdx = -1;
                return;
            }
            TacSimArenaReplayModel.ComputeUnitScorecard(
                doc,
                _arena.ReplayCursorMs,
                out unitShots,
                out unitHits,
                out unitKills,
                out topGunIdx);
        }

        private void RefreshTimelineMarkers(ArenaReplayDocument doc, bool isLive)
        {
            if (_timelineMarkers.Count == 0) return;
            if (isLive || doc == null || doc.EndMs <= 0)
            {
                _lastMarkerDocMatchId = 0;
                _lastMarkerEventCount = -1;
                for (int i = 0; i < _timelineMarkers.Count; i++)
                    if (_timelineMarkers[i].rect != null && _timelineMarkers[i].rect.gameObject.activeSelf)
                        _timelineMarkers[i].rect.gameObject.SetActive(false);
                return;
            }

            int eventSig = doc.Destroyed.Count * 10000 + doc.Shots.Count;
            if (_lastMarkerDocMatchId == doc.MatchId && _lastMarkerEventCount == eventSig)
                return;
            _lastMarkerDocMatchId = doc.MatchId;
            _lastMarkerEventCount = eventSig;

            int used = 0;
            // Prioritize wreck markers (crimson, taller), then hit shot markers (gold)
            for (int i = 0; i < doc.Destroyed.Count && used < _timelineMarkers.Count; i++)
            {
                float frac = Mathf.Clamp01(doc.Destroyed[i].TimeMs / (float)doc.EndMs);
                var m = _timelineMarkers[used++];
                m.rect.anchorMin = new Vector2(frac, 0f);
                m.rect.anchorMax = new Vector2(frac, 1f);
                m.rect.offsetMin = new Vector2(-1.8f, -3f);
                m.rect.offsetMax = new Vector2(1.8f, 3f);
                m.img.color = new Color(1.0f, 0.28f, 0.24f, 0.98f);
                m.rect.gameObject.SetActive(true);
            }
            for (int i = 0; i < doc.Shots.Count && used < _timelineMarkers.Count; i++)
            {
                if (!string.Equals(doc.Shots[i].Outcome, "hit", StringComparison.OrdinalIgnoreCase)) continue;
                float frac = Mathf.Clamp01(doc.Shots[i].TimeMs / (float)doc.EndMs);
                var m = _timelineMarkers[used++];
                m.rect.anchorMin = new Vector2(frac, 0.15f);
                m.rect.anchorMax = new Vector2(frac, 0.85f);
                m.rect.offsetMin = new Vector2(-1.2f, 0f);
                m.rect.offsetMax = new Vector2(1.2f, 0f);
                m.img.color = new Color(1.0f, 0.82f, 0.26f, 0.92f);
                m.rect.gameObject.SetActive(true);
            }
            for (int i = used; i < _timelineMarkers.Count; i++)
            {
                if (_timelineMarkers[i].rect != null && _timelineMarkers[i].rect.gameObject.activeSelf)
                    _timelineMarkers[i].rect.gameObject.SetActive(false);
            }
        }

        /// <summary>Sizes the scrolled list to its rows, and brings the followed unit's row into view when the
        /// player turns to another unit. Between those the list stays where the player scrolled it.</summary>
        private void FitRosterScroll(int shown, int focusRow, int focusUnit)
        {
            float pitch = RosterRowHeight + RosterRowSpacing;
            var content = _rosterScroll.content;
            content.sizeDelta = new Vector2(content.sizeDelta.x, shown * pitch);
            if (focusUnit == _rosterFocusInView) return;
            _rosterFocusInView = focusUnit;
            if (focusRow < 0) return;
            float top = focusRow * pitch;
            float lowest = Mathf.Max(0f, top + pitch - _rosterScroll.viewport.rect.height);
            content.anchoredPosition = new Vector2(content.anchoredPosition.x, Mathf.Clamp(content.anchoredPosition.y, lowest, top));
        }

        private void RefreshRosterRows(
            ArenaReplayDocument doc,
            ArenaReplaySampledFrame frame,
            ArenaObserverPicture obs,
            bool isLive,
            int[] unitShots,
            int[] unitHits,
            int[] unitKills)
        {
            int shown = 0;
            int focusRow = -1;
            int total = doc != null ? doc.Roster.Count : 0;
            int redCount = 0;
            int blueCount = 0;
            if (doc != null)
            {
                for (int ri = 0; ri < doc.Roster.Count; ri++)
                {
                    if (doc.Roster[ri].IsBlue) blueCount++;
                    else redCount++;
                }
            }
            if (_teamFilterBtnLabels[0] != null) _teamFilterBtnLabels[0].text = $"ALL ({total})";
            if (_teamFilterBtnLabels[1] != null) _teamFilterBtnLabels[1].text = $"RED ({redCount})";
            if (_teamFilterBtnLabels[2] != null) _teamFilterBtnLabels[2].text = $"BLUE ({blueCount})";
            if (_teamFilterBtns[0] != null) _teamFilterBtns[0].interactable = total > 0 || _teamFilter == ReplayRosterTeamFilter.All;
            if (_teamFilterBtns[1] != null) _teamFilterBtns[1].interactable = redCount > 0 || _teamFilter == ReplayRosterTeamFilter.Red;
            if (_teamFilterBtns[2] != null) _teamFilterBtns[2].interactable = blueCount > 0 || _teamFilter == ReplayRosterTeamFilter.Blue;
            for (int i = 0; i < total && shown < _rosterPool.Count; i++)
            {
                var r = doc.Roster[i];
                if (_teamFilter == ReplayRosterTeamFilter.Red && r.IsBlue) continue;
                if (_teamFilter == ReplayRosterTeamFilter.Blue && !r.IsBlue) continue;

                var slot = _rosterPool[shown++];
                bool focused = i == _arena.ReplayFocusUnitIndex;
                if (focused) focusRow = shown - 1;
                bool wrecked = frame != null && i < frame.IsWrecked.Length && frame.IsWrecked[i];
                ArenaReplayUnitPose? pose = frame != null && i < frame.Units.Length ? frame.Units[i] : null;

                string sideCol = r.IsBlue ? "#55AAFF" : "#FF6655";
                string where = wrecked
                    ? "<color=#AA6666>WRECK</color>"
                    : (pose.HasValue ? $"({Mathf.RoundToInt(pose.Value.CellX)},{Mathf.RoundToInt(pose.Value.CellY)}) {Mathf.RoundToInt(pose.Value.HeadingDeg):000}°" : "off-map");

                string combatSuffix = string.Empty;
                if (!isLive && unitShots != null && i < unitShots.Length && unitShots[i] > 0)
                {
                    combatSuffix = $" · <color=#99DDFF>{unitHits[i]}H/{unitShots[i]}S</color>";
                    if (unitKills != null && i < unitKills.Length && unitKills[i] > 0)
                        combatSuffix += $" <color=#FFCC44>{unitKills[i]}K</color>";
                }

                string staffSuffix = string.Empty;
                if (isLive && obs != null && i < obs.Units.Count)
                {
                    var ou = obs.Units[i];
                    string stateTag = ou.IsWreck
                        ? string.Empty
                        : (ou.IsStarting
                            ? " BOOT"
                            : (ou.IsHeld
                                ? " HELD"
                                : (!string.IsNullOrEmpty(ou.Flags) && ou.Flags.IndexOf('p') >= 0 ? string.Empty : " COLD")));
                    staffSuffix = $" #{ou.ObjectId} {(ou.IsMachine ? "AI" : "PILOT")}{stateTag}";
                }

                slot.RosterIndex = i;
                slot.Label.text = $"{(focused ? "<color=#FFEE55>>> </color>" : "")}<color={sideCol}><b>{MushProtocol.EscapeUnityRichText(r.Callsign)}</b></color>{combatSuffix}  {where}{staffSuffix}";
                slot.Background.color = focused
                    ? new Color(0.28f, 0.36f, 0.16f, 0.96f)
                    : (wrecked
                        ? new Color(0.14f, 0.13f, 0.14f, 0.85f)
                        : (r.IsBlue ? new Color(0.08f, 0.16f, 0.28f, 0.90f) : new Color(0.26f, 0.10f, 0.12f, 0.90f)));
                if (!slot.Root.activeSelf) slot.Root.SetActive(true);
            }
            for (int i = shown; i < _rosterPool.Count; i++)
            {
                if (_rosterPool[i].Root.activeSelf) _rosterPool[i].Root.SetActive(false);
            }
            if (_rosterScroll != null) FitRosterScroll(shown, focusRow, _arena != null ? _arena.ReplayFocusUnitIndex : -1);
        }

        private void HideAllClickableEventRows()
        {
            for (int i = 0; i < _eventRowPool.Count; i++)
            {
                if (_eventRowPool[i].Root != null && _eventRowPool[i].Root.activeSelf)
                    _eventRowPool[i].Root.SetActive(false);
            }
        }

        private void RefreshEventFeed(
            ArenaReplayDocument doc,
            ArenaObserverPicture obs,
            bool isLive,
            int[] unitShots,
            int[] unitHits,
            int[] unitKills,
            int topGunIdx)
        {
            TopGunSummarySnapshot = string.Empty;
            FocusUnitSummarySnapshot = string.Empty;
            if (_eventFeedText == null) return;
            if (isLive && obs != null)
            {
                HideAllClickableEventRows();
                if (!_eventFeedText.gameObject.activeSelf) _eventFeedText.gameObject.SetActive(true);
                if (_feedTitleText != null) _feedTitleText.text = "LIVE OBSERVER STATUS";
                string liveFocusLine = string.Empty;
                int liveFocusIdx = _arena != null ? _arena.ReplayFocusUnitIndex : -1;
                if (liveFocusIdx >= 0 && liveFocusIdx < obs.Units.Count)
                {
                    var ou = obs.Units[liveFocusIdx];
                    string statusWord = ou.IsWreck
                        ? "WRECKED"
                        : (ou.IsStarting
                            ? "STARTING"
                            : (ou.IsHeld
                                ? "HELD"
                                : (!string.IsNullOrEmpty(ou.Flags) && ou.Flags.IndexOf('p') >= 0 ? "ONLINE" : "COLD")));
                    string kindWord = ou.IsMachine ? "AI" : "PILOT";
                    string posPart = ou.IsWreck
                        ? string.Empty
                        : (ou.HasCell ? $" · ({ou.CellX},{ou.CellY}) {ou.HeadingDeg:000}°" : " · off-map");
                    FocusUnitSummarySnapshot = $"FOCUS: {ou.Callsign} (#{ou.ObjectId} {kindWord} · {statusWord})";
                    liveFocusLine = $"Focus: <b>{MushProtocol.EscapeUnityRichText(ou.Callsign)}</b> (#{ou.ObjectId} {kindWord} · <b>{statusWord}</b>){posPart}\n";
                }
                _eventFeedText.text =
                    $"Match #{obs.MatchId}  |  Tempo: <b>{MushProtocol.EscapeUnityRichText(obs.Tempo)}</b>\n" +
                    liveFocusLine +
                    $"Ordnance in flight: <b>{obs.InFlight}</b>\n" +
                    $"Arena grid: <b>{obs.Width}x{obs.Height}</b>\n" +
                    "Use <b>[RMB + Scroll]</b> to orbit 3D terrain.\n" +
                    "Press <b>[ESC]</b> or click <b>STOP WATCH</b> to exit.";
                return;
            }

            if (doc == null)
            {
                HideAllClickableEventRows();
                if (!_eventFeedText.gameObject.activeSelf) _eventFeedText.gameObject.SetActive(true);
                if (_feedTitleText != null) _feedTitleText.text = "SHOTS & WRECKS TIMELINE";
                _eventFeedText.text = "Waiting for match tape...";
                return;
            }

            float curMs = _arena.ReplayCursorMs;
            int shotsUpToNow = 0, hitsUpToNow = 0, wrecksUpToNow = 0;
            for (int i = 0; i < doc.Shots.Count; i++)
            {
                if (doc.Shots[i].TimeMs > curMs) continue;
                shotsUpToNow++;
                if (string.Equals(doc.Shots[i].Outcome, "hit", StringComparison.OrdinalIgnoreCase)) hitsUpToNow++;
            }
            for (int i = 0; i < doc.Destroyed.Count; i++)
            {
                if (doc.Destroyed[i].TimeMs <= curMs) wrecksUpToNow++;
            }
            if (topGunIdx >= 0 && topGunIdx < doc.Roster.Count && unitHits != null && unitKills != null &&
                topGunIdx < unitHits.Length && topGunIdx < unitKills.Length)
            {
                string tgCs = MushProtocol.EscapeUnityRichText(doc.Roster[topGunIdx].Callsign);
                TopGunSummarySnapshot = $"TOP GUN: {tgCs} ({unitHits[topGunIdx]}H/{unitKills[topGunIdx]}K)";
            }
            int focusIdx = _arena.ReplayFocusUnitIndex;
            if (focusIdx >= 0 && focusIdx < doc.Roster.Count && unitShots != null && unitHits != null && unitKills != null &&
                focusIdx < unitShots.Length && focusIdx < unitHits.Length && focusIdx < unitKills.Length)
            {
                string fCs = MushProtocol.EscapeUnityRichText(doc.Roster[focusIdx].Callsign);
                bool focusWrecked = false;
                for (int wi = 0; wi < doc.Destroyed.Count; wi++)
                {
                    if (doc.Destroyed[wi].RosterIndex == focusIdx && doc.Destroyed[wi].TimeMs <= curMs)
                    {
                        focusWrecked = true;
                        break;
                    }
                }
                string wreckedTag = focusWrecked ? " [WRECKED]" : string.Empty;
                if (unitShots[focusIdx] > 0)
                {
                    int fAcc = Mathf.RoundToInt((unitHits[focusIdx] * 100f) / unitShots[focusIdx]);
                    FocusUnitSummarySnapshot = $"FOCUS: {fCs} ({unitHits[focusIdx]}/{unitShots[focusIdx]} {fAcc}% · {unitKills[focusIdx]}K){wreckedTag}";
                }
                else
                {
                    FocusUnitSummarySnapshot = $"FOCUS: {fCs} (0 SHOTS){wreckedTag}";
                }
            }
            if (_feedTitleText != null)
            {
                int acc = shotsUpToNow > 0 ? Mathf.RoundToInt((hitsUpToNow * 100f) / shotsUpToNow) : 0;
                string tgPart = !string.IsNullOrEmpty(TopGunSummarySnapshot) ? $" · {TopGunSummarySnapshot}" : string.Empty;
                string focusPart = !string.IsNullOrEmpty(FocusUnitSummarySnapshot) ? $" · {FocusUnitSummarySnapshot}" : string.Empty;
                _feedTitleText.text = $"{shotsUpToNow} SHOTS ({hitsUpToNow} HITS {acc}%) · {wrecksUpToNow} WRECK{(wrecksUpToNow == 1 ? "" : "S")}{tgPart}{focusPart}";
            }

            _feedScratch.Clear();
            for (int i = 0; i < doc.Destroyed.Count; i++)
            {
                var w = doc.Destroyed[i];
                if (w.TimeMs > curMs) continue;
                if (_eventFilter == ReplayEventFilter.FocusUnit && w.RosterIndex != focusIdx) continue;
                string cs = w.RosterIndex >= 0 && w.RosterIndex < doc.Roster.Count ? doc.Roster[w.RosterIndex].Callsign : "?";
                string lbl = $"<color=#FF7766>{TacSimArenaReplayModel.FormatClockText(w.TimeMs)}  <b>{MushProtocol.EscapeUnityRichText(cs)}</b> WRECKED</color>";
                _feedScratch.Add(new ReplayFeedEntry(w.TimeMs, isWreck: true, isHit: false, w.RosterIndex, lbl));
            }
            for (int i = 0; i < doc.Shots.Count; i++)
            {
                var s = doc.Shots[i];
                if (s.TimeMs > curMs) continue;
                bool isHit = string.Equals(s.Outcome, "hit", StringComparison.OrdinalIgnoreCase);
                if (_eventFilter == ReplayEventFilter.HitsOnly && !isHit) continue;
                if (_eventFilter == ReplayEventFilter.FocusUnit && s.ShooterIndex != focusIdx && s.TargetIndex != focusIdx) continue;
                string sh = s.ShooterIndex >= 0 && s.ShooterIndex < doc.Roster.Count ? doc.Roster[s.ShooterIndex].Callsign : "?";
                string tg = s.TargetIndex >= 0 && s.TargetIndex < doc.Roster.Count ? doc.Roster[s.TargetIndex].Callsign : "?";
                string col = isHit ? "#FFCC55" : (s.Outcome == "flying" ? "#88DDFF" : "#99AABB");
                string lbl = $"<color={col}>{TacSimArenaReplayModel.FormatClockText(s.TimeMs)}  {MushProtocol.EscapeUnityRichText(sh)} -> {MushProtocol.EscapeUnityRichText(tg)}: {s.Outcome}</color>";
                _feedScratch.Add(new ReplayFeedEntry(s.TimeMs, isWreck: false, isHit: isHit, s.ShooterIndex, lbl));
            }

            _feedScratch.Sort((a, b) =>
            {
                int tc = b.TimeMs.CompareTo(a.TimeMs);
                if (tc != 0) return tc;
                if (a.IsWreck != b.IsWreck) return a.IsWreck ? -1 : 1;
                return a.IsHit == b.IsHit ? 0 : (a.IsHit ? -1 : 1);
            });

            int shown = Mathf.Min(_feedScratch.Count, _eventRowPool.Count);
            for (int i = 0; i < shown; i++)
            {
                var ev = _feedScratch[i];
                var slot = _eventRowPool[i];
                slot.EventTimeMs = ev.TimeMs;
                slot.FocusUnitIndex = ev.FocusUnitIndex;
                if (slot.Label != null) slot.Label.text = ev.RichLabel;
                if (slot.Background != null)
                {
                    slot.Background.color = ev.IsWreck
                        ? new Color(0.28f, 0.10f, 0.12f, 0.92f)
                        : (ev.IsHit ? new Color(0.22f, 0.18f, 0.08f, 0.88f) : new Color(0.08f, 0.12f, 0.18f, 0.86f));
                }
                if (slot.Root != null && !slot.Root.activeSelf) slot.Root.SetActive(true);
            }
            for (int i = shown; i < _eventRowPool.Count; i++)
            {
                if (_eventRowPool[i].Root != null && _eventRowPool[i].Root.activeSelf)
                    _eventRowPool[i].Root.SetActive(false);
            }

            if (_eventFeedText.gameObject.activeSelf != (shown == 0))
                _eventFeedText.gameObject.SetActive(shown == 0);
            if (shown == 0)
            {
                _eventFeedText.text = _eventFilter == ReplayEventFilter.HitsOnly
                    ? "No hits or wrecks up to current timestamp."
                    : (_eventFilter == ReplayEventFilter.FocusUnit
                        ? "No events for focused unit up to current timestamp."
                        : "No shots or wrecks up to current timestamp. Click events here to seek directly.");
            }
            if (_eventFilterBtnLabel != null)
            {
                string modeLabel = _eventFilter == ReplayEventFilter.HitsOnly
                    ? "EV: HITS"
                    : (_eventFilter == ReplayEventFilter.FocusUnit ? "EV: FOCUS" : "EV: ALL");
                _eventFilterBtnLabel.text = $"{modeLabel} ({_feedScratch.Count})";
            }
        }

        private static GameObject CreatePanel(Transform parent, string name, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, Color bg)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            SetRect(go.GetComponent<RectTransform>(), aMin, aMax, oMin, oMax);
            var img = go.GetComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(img, bg);
            return go;
        }

        private Text CreateTxt(Transform parent, string content, int size, FontStyle style, TextAnchor align, Color color)
        {
            var go = new GameObject("Txt", typeof(RectTransform), typeof(Text));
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

        private Button CreateBtn(Transform parent, string label, Color bg, Action onClick)
        {
            var go = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            var btn = go.GetComponent<Button>();
            TacSimUiTheme.ApplyButtonChrome(img, btn, bg, tintViaColorBlock: false);
            btn.onClick.AddListener(() => onClick?.Invoke());

            var txt = CreateTxt(go.transform, label, 11, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, new Vector2(3f, 2f), new Vector2(-3f, -2f));
            return btn;
        }

        private static void SetRect(RectTransform rt, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
        {
            rt.anchorMin = aMin;
            rt.anchorMax = aMax;
            rt.offsetMin = oMin;
            rt.offsetMax = oMax;
        }
    }
}
