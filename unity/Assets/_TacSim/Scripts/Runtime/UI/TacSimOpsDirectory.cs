using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Arena;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.Surface;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    public enum OpsDirectoryTab
    {
        DeckDirectory = 0,
        RoomPresence = 1,
        ActiveOps = 2
    }

    /// <summary>
    /// WoW / EverQuest-style `[N]` Station &amp; Ship Directory, Live Room Cast/Presence Roster,
    /// Active Ops/Orders Tracker, and Compact Top-Center 3D Wayfinder Compass Banner.
    /// Drives `TacSimWayfinder3D` holographic trails and authoritative `mushd` navigation/social verbs.
    /// </summary>
    public sealed class TacSimOpsDirectory : MonoBehaviour
    {
        public event Action<string, bool> OnPlotStationRoomRequested;    // (roomEntryId, autoWalk)
        public event Action<string, bool> OnPlotShipCompartmentRequested; // (compId, autoWalk)
        public event Action OnStepWayfinderWalkRequested;
        public event Action OnClearWayfinderRequested;
        public event Action<string, string, bool> OnPresenceTargetRequested; // (id, name, isPlayer)
        public event Action<string> OnPrefillChatRequested;
        public event Action<string> OnCommandRequested;
        public event Action<string> OnArenaActionRequested;
        public event Action<string> OnOpenNpcQuestDialogRequested;

        private const int MaxDirectoryRows = 24;
        private const int MaxPresenceRows = 16;

        private sealed class PooledDirectoryRow
        {
            public GameObject Root;
            public Image Background;
            public Text Label;
            public Button TrailButton;
            public Text TrailButtonLabel;
            public Button WalkButton;
            public Text WalkButtonLabel;
            public string BoundId;
            public bool BoundIsShip;
            public bool BoundIsArenaSpot;
            public bool BoundIsSpaceContact;
            public bool BoundIsSpaceRock;
            public bool BoundIsSpaceDerelict;
        }

        private sealed class PooledPresenceRow
        {
            public GameObject Root;
            public Image Background;
            public Text Label;
            public Button TargetButton;
            public Button LookButton;
            public Button TalkButton;
            public Text TalkButtonLabel;
            public Image TalkButtonBg;
            public string BoundId;
            public string BoundName;
            public bool BoundIsPlayer;
            public bool BoundHasQuestDialog;
        }

        private Font _font;

        // Top-Center Compact 3D Wayfinder Compass Banner
        private GameObject _bannerRoot;
        private Image _bannerAccent;
        private Text _bannerText;

        // [N] Modal
        private GameObject _modalRoot;
        private Text _modalTitleText;
        private Text _modalMetaText;
        private readonly List<Image> _tabImages = new List<Image>();
        private readonly GameObject[] _tabBodies = new GameObject[3];

        // Tab 0: Deck Directory
        private readonly List<PooledDirectoryRow> _dirPool = new List<PooledDirectoryRow>(MaxDirectoryRows);
        private Text _dirEmptyText;

        // Tab 1: Room Cast & Presence
        private readonly List<PooledPresenceRow> _presPool = new List<PooledPresenceRow>(MaxPresenceRows);
        private Text _presEmptyText;

        // Tab 2: Active Ops & Orders
        private Text _opsSummaryText;
        private GameObject _standardOpsActionsRow;
        private GameObject _arenaOpsActionsRow;
        private GameObject _spaceOpsActionsRow;
        private Button _arenaScanOpsBtn;
        private Button _spaceCutThrustOpsBtn;
        private readonly List<Button> _spaceOpsButtons = new List<Button>(5);

        // Bound live data sources
        private StationWorldController _station;
        private ShipInteriorController _ship;
        private TacSimWayfinder3D _wayfinder;
        private TacSimTradeAndShipState _trade;
        private SpaceFlightController _space;
        private SurfaceMiningController _surface;
        private OocArenaController _arena;
        private TacSimQuestJournal _questJournal;
        private TacSimSolarSystemMap _solarMap;
        private MushRoomView _lastRoomView;

        public void BindSolarMap(TacSimSolarSystemMap map)
        {
            _solarMap = map;
        }
        private TacSimActiveStage _activeStage = TacSimActiveStage.StationWalk;

        public bool IsOpen => _modalRoot != null && _modalRoot.activeSelf;
        public bool IsWayfinderBannerVisible => _bannerRoot != null && _bannerRoot.activeSelf;
        public string WayfinderBannerText => _bannerText != null ? _bannerText.text : string.Empty;
        public OpsDirectoryTab ActiveTab { get; private set; } = OpsDirectoryTab.DeckDirectory;
        public int VisibleDirectoryRowCount { get; private set; }
        public int VisiblePresenceRowCount { get; private set; }
        public int HighlightedQuestDirectoryRowIndex { get; private set; } = -1;
        public string HighlightedQuestDirectoryRoomId { get; private set; } = string.Empty;
        public int HighlightedQuestPresenceRowCount { get; private set; }
        public string FirstPresenceRowLabel => _presPool.Count > 0 && _presPool[0].Root.activeSelf && _presPool[0].Label != null ? _presPool[0].Label.text : string.Empty;
        public string FirstPresenceRowButtonLabel => _presPool.Count > 0 && _presPool[0].Root.activeSelf && _presPool[0].TalkButtonLabel != null ? _presPool[0].TalkButtonLabel.text : string.Empty;
        public string ModalMetaSnapshot => _modalMetaText != null ? _modalMetaText.text : string.Empty;
        public string OpsSummarySnapshot => _opsSummaryText != null ? _opsSummaryText.text : string.Empty;
        public bool IsArenaScanOpsInteractable => _arenaScanOpsBtn != null && _arenaScanOpsBtn.gameObject.activeSelf && _arenaScanOpsBtn.interactable;
        public bool IsSpaceOpsActionsVisible => _spaceOpsActionsRow != null && _spaceOpsActionsRow.activeSelf;
        public bool IsSpaceCutThrustOpsInteractable => _spaceCutThrustOpsBtn != null && _spaceCutThrustOpsBtn.gameObject.activeSelf && _spaceCutThrustOpsBtn.interactable;
        public bool IsSpaceOpsActionInteractableForTests(int index)
        {
            if (_spaceOpsActionsRow == null || !_spaceOpsActionsRow.activeSelf || index < 0 || index >= _spaceOpsButtons.Count)
                return false;
            var btn = _spaceOpsButtons[index];
            return btn != null && btn.gameObject.activeSelf && btn.interactable;
        }
        public bool ClickSpaceOpsActionForTests(int index)
        {
            if (_spaceOpsActionsRow == null || !_spaceOpsActionsRow.activeSelf || index < 0 || index >= _spaceOpsButtons.Count)
                return false;
            var btn = _spaceOpsButtons[index];
            if (btn == null || !btn.gameObject.activeSelf || !btn.interactable)
                return false;
            btn.onClick.Invoke();
            return true;
        }

        public void BindTradeState(TacSimTradeAndShipState trade)
        {
            if (_trade != null)
                _trade.OnStateChanged -= HandleTradeStateChanged;
            _trade = trade;
            if (_trade != null)
                _trade.OnStateChanged += HandleTradeStateChanged;
        }

        private void HandleTradeStateChanged()
        {
            SyncWayfinderBanner(_activeStage);
            if (IsOpen) RefreshModalContents();
        }

        public void BuildUi(Transform hudRoot, Font sharedFont)
        {
            _font = sharedFont != null ? sharedFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _tabImages.Clear();
            _dirPool.Clear();
            _presPool.Clear();

            BuildWayfinderBanner(hudRoot);
            BuildDirectoryModal(hudRoot);
        }

        private void BuildWayfinderBanner(Transform parent)
        {
            // Sits cleanly top-center below TopStrip (-64..-10) and between UnitFrames (left) and Minimap (right)
            _bannerRoot = CreatePanel(
                parent,
                "WayfinderCompassBanner",
                new Vector2(0.5f, 1f),
                new Vector2(0.5f, 1f),
                new Vector2(-276f, -104f),
                new Vector2(276f, -70f),
                new Color(0.03f, 0.09f, 0.14f, 0.92f));

            _bannerAccent = CreatePanel(_bannerRoot.transform, "Accent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 0f), new Color(0.24f, 0.94f, 0.96f, 0.95f)).GetComponent<Image>();

            _bannerText = CreateText(_bannerRoot.transform, "WAYFINDER ACTIVE", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.76f, 0.96f, 1f));
            SetRect(_bannerText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(12f, 0f), new Vector2(-132f, 0f));

            var walkBtn = CreateButton(_bannerRoot.transform, "WALK", new Color(0.14f, 0.46f, 0.42f), () => OnStepWayfinderWalkRequested?.Invoke());
            SetRect(walkBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-124f, 4f), new Vector2(-46f, -4f));

            var clearBtn = CreateButton(_bannerRoot.transform, "×", new Color(0.42f, 0.16f, 0.18f), () => OnClearWayfinderRequested?.Invoke());
            SetRect(clearBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-40f, 4f), new Vector2(-6f, -4f));

            _bannerRoot.SetActive(false);
        }

        private void BuildDirectoryModal(Transform parent)
        {
            _modalRoot = CreatePanel(
                parent,
                "OpsDirectoryModal",
                new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f),
                new Vector2(-460f, -295f),
                new Vector2(460f, 295f),
                new Color(0.03f, 0.06f, 0.11f, 0.985f));

            CreatePanel(_modalRoot.transform, "TopAccent", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -3f), Vector2.zero, new Color(0.24f, 0.92f, 0.86f, 0.95f));

            _modalTitleText = CreateText(_modalRoot.transform, "NAV DIRECTORY, ROOM ROSTER & ACTIVE OPS [N]", 18, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.42f, 0.95f, 0.92f));
            SetRect(_modalTitleText.rectTransform, new Vector2(0f, 1f), new Vector2(0.68f, 1f), new Vector2(18f, -42f), new Vector2(0f, -8f));

            _modalMetaText = CreateText(_modalRoot.transform, "CERES FREEPORT", 12, FontStyle.Bold, TextAnchor.MiddleRight, new Color(0.72f, 0.86f, 0.96f));
            SetRect(_modalMetaText.rectTransform, new Vector2(0.55f, 1f), new Vector2(1f, 1f), Vector2.zero, new Vector2(-130f, -8f));

            var closeBtn = CreateButton(_modalRoot.transform, "CLOSE [ESC]", new Color(0.46f, 0.16f, 0.18f), () => SetOpen(false));
            SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-118f, -40f), new Vector2(-14f, -10f));

            var tabStrip = CreatePanel(_modalRoot.transform, "OpsTabs", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(16f, -82f), new Vector2(-16f, -48f), Color.clear);
            var hlg = tabStrip.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 6f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;

            string[] labels = { "DECK DIRECTORY (3D TRAIL)", "ROOM CAST & PRESENCE", "ACTIVE OPS & ORDERS" };
            for (int i = 0; i < labels.Length; i++)
            {
                var captured = (OpsDirectoryTab)i;
                var tb = CreateButton(tabStrip.transform, labels[i], new Color(0.12f, 0.24f, 0.36f), () => SelectTab(captured));
                _tabImages.Add(tb.GetComponent<Image>());
            }

            BuildDeckDirectoryTab(_modalRoot.transform);
            BuildPresenceTab(_modalRoot.transform);
            BuildActiveOpsTab(_modalRoot.transform);

            SelectTab(OpsDirectoryTab.DeckDirectory);
            _modalRoot.SetActive(false);
        }

        private void BuildDeckDirectoryTab(Transform parent)
        {
            var body = CreatePanel(parent, "TabDeckDirectory", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(16f, 14f), new Vector2(-16f, -92f), new Color(0.04f, 0.08f, 0.13f, 0.85f));
            _tabBodies[0] = body;

            var hint = CreateText(body.transform, "Pick any deck/compartment to project a live 3D holographic floor ribbon (`3D TRAIL`) or step there automatically (`WALK`).", 12, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.74f, 0.88f, 0.96f));
            SetRect(hint.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -30f), new Vector2(-12f, -4f));

            var scrollContent = CreateScrollList(body.transform, "DirectoryScroll", new Vector2(10f, 10f), new Vector2(-10f, -34f));

            _dirEmptyText = CreateText(scrollContent, "No station or ship deck map loaded.", 13, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.65f, 0.76f, 0.86f));
            _dirEmptyText.rectTransform.sizeDelta = new Vector2(0f, 34f);

            for (int i = 0; i < MaxDirectoryRows; i++)
            {
                var row = new PooledDirectoryRow();
                var go = CreatePanel(scrollContent, $"DirRow_{i}", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, new Vector2(0f, 34f), new Color(0.07f, 0.12f, 0.19f, 0.92f));
                go.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 34f);
                row.Root = go;
                row.Background = go.GetComponent<Image>();

                row.Label = CreateText(go.transform, string.Empty, 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.88f, 0.95f, 1f));
                row.Label.supportRichText = true;
                SetRect(row.Label.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(10f, 0f), new Vector2(-202f, 0f));

                row.TrailButton = CreateButton(go.transform, "3D TRAIL", new Color(0.14f, 0.36f, 0.52f), () =>
                {
                    if (string.IsNullOrEmpty(row.BoundId)) return;
                    if (row.BoundIsSpaceContact)
                    {
                        bool needsDv = row.BoundIsSpaceRock || row.BoundIsSpaceDerelict;
                        if (_space != null && (_space.IsHullWrecked || _space.IsDockingActive || (needsDv && _space.HasDeltaV && _space.DeltaVMps <= 0)))
                            return;
                        SetOpen(false);
                        if (MushProtocol.TryValidateSafeCommandToken(row.BoundId, out string safeId, maxLen: 48))
                        {
                            // Review B-09: Server `+helm/match` accepts only asteroid pockets (A/B/C), never ships/derelicts.
                            if (row.BoundIsSpaceRock)
                                OnCommandRequested?.Invoke($"+helm/match {safeId}");
                            else if (row.BoundIsSpaceDerelict)
                                OnCommandRequested?.Invoke($"+helm/approach {safeId}");
                            else
                                OnCommandRequested?.Invoke($"+tac/hail {safeId}");
                        }
                    }
                    else if (row.BoundIsArenaSpot)
                    {
                        if (_arena?.State != null && _arena.State.IsWreck)
                            return;
                        SetOpen(false);
                        if (MushProtocol.TryValidateSafeCommandToken(row.BoundId, out string safeSpot, maxLen: 16))
                            OnArenaActionRequested?.Invoke($"{ResolveArenaAllOrderPrefix()}advance {safeSpot}");
                    }
                    else if (row.BoundIsShip)
                    {
                        if (_space != null && _space.IsDockingActive)
                            return;
                        SetOpen(false);
                        OnPlotShipCompartmentRequested?.Invoke(row.BoundId, false);
                    }
                    else
                    {
                        SetOpen(false);
                        OnPlotStationRoomRequested?.Invoke(row.BoundId, false);
                    }
                });
                row.TrailButtonLabel = row.TrailButton.GetComponentInChildren<Text>();
                SetRect(row.TrailButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-194f, 4f), new Vector2(-102f, -4f));

                row.WalkButton = CreateButton(go.transform, "WALK", new Color(0.14f, 0.48f, 0.38f), () =>
                {
                    if (string.IsNullOrEmpty(row.BoundId)) return;
                    if (row.BoundIsSpaceContact)
                    {
                        // An approach to the rock that is matched already costs 12 m/s and the match (B-321).
                        if (_space != null && (_space.IsHullWrecked || _space.IsDockingActive ||
                            (row.BoundIsSpaceRock && ((_space.HasDeltaV && _space.DeltaVMps <= 0) || _space.IsVelocityMatchedToRock(row.BoundId)))))
                            return;
                        SetOpen(false);
                        if (MushProtocol.TryValidateSafeCommandToken(row.BoundId, out string safeId, maxLen: 48))
                            OnCommandRequested?.Invoke(row.BoundIsSpaceRock ? $"+helm/approach {safeId}" : $"+tac/lock {safeId}");
                    }
                    else if (row.BoundIsArenaSpot)
                    {
                        if (_arena != null && ((_arena.State != null && (_arena.State.IsWreck || _arena.State.Immobile)) || _arena.IsPowerNotOnline))
                            return;
                        SetOpen(false);
                        if (MushProtocol.TryValidateSafeCommandToken(row.BoundId, out string safeSpot, maxLen: 16))
                            OnArenaActionRequested?.Invoke($"drive {safeSpot}");
                    }
                    else if (row.BoundIsShip)
                    {
                        if (_space != null && _space.IsDockingActive)
                            return;
                        SetOpen(false);
                        OnPlotShipCompartmentRequested?.Invoke(row.BoundId, true);
                    }
                    else
                    {
                        SetOpen(false);
                        OnPlotStationRoomRequested?.Invoke(row.BoundId, true);
                    }
                });
                row.WalkButtonLabel = row.WalkButton.GetComponentInChildren<Text>();
                SetRect(row.WalkButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-96f, 4f), new Vector2(-8f, -4f));

                go.SetActive(false);
                _dirPool.Add(row);
            }
        }

        private void BuildPresenceTab(Transform parent)
        {
            var body = CreatePanel(parent, "TabPresence", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(16f, 14f), new Vector2(-16f, -92f), new Color(0.04f, 0.08f, 0.13f, 0.85f));
            _tabBodies[1] = body;

            var hdr = CreateText(body.transform, "LIVE ROOM PRESENCE — CLICK TO TARGET, EXAMINE, OR OPEN DIRECT COMMS", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.55f, 0.92f, 0.82f));
            SetRect(hdr.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -30f), new Vector2(-124f, -4f));

            var whoBtn = CreateButton(body.transform, "Who Online", new Color(0.16f, 0.34f, 0.48f), () => OnCommandRequested?.Invoke("WHO"));
            SetRect(whoBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-118f, -30f), new Vector2(-10f, -4f));

            var scrollContent = CreateScrollList(body.transform, "PresenceScroll", new Vector2(10f, 10f), new Vector2(-10f, -36f));

            _presEmptyText = CreateText(scrollContent, "No other pilots or cast members detected in this room.", 13, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.65f, 0.76f, 0.86f));
            _presEmptyText.rectTransform.sizeDelta = new Vector2(0f, 34f);

            for (int i = 0; i < MaxPresenceRows; i++)
            {
                var row = new PooledPresenceRow();
                var go = CreatePanel(scrollContent, $"PresRow_{i}", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, new Vector2(0f, 34f), new Color(0.07f, 0.12f, 0.19f, 0.92f));
                go.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 34f);
                row.Root = go;
                row.Background = go.GetComponent<Image>();

                row.Label = CreateText(go.transform, string.Empty, 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.90f, 0.96f, 1f));
                row.Label.supportRichText = true;
                SetRect(row.Label.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(10f, 0f), new Vector2(-248f, 0f));

                row.TargetButton = CreateButton(go.transform, "TARGET", new Color(0.16f, 0.40f, 0.56f), () =>
                {
                    if (!string.IsNullOrEmpty(row.BoundName))
                        OnPresenceTargetRequested?.Invoke(row.BoundId, row.BoundName, row.BoundIsPlayer);
                });
                SetRect(row.TargetButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-242f, 4f), new Vector2(-166f, -4f));

                row.LookButton = CreateButton(go.transform, "LOOK", new Color(0.18f, 0.34f, 0.44f), () =>
                {
                    if (!string.IsNullOrEmpty(row.BoundName))
                    {
                        SetOpen(false);
                        OnCommandRequested?.Invoke($"look {row.BoundName}");
                    }
                });
                SetRect(row.LookButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-160f, 4f), new Vector2(-92f, -4f));

                row.TalkButton = CreateButton(go.transform, "COMMS", new Color(0.14f, 0.48f, 0.38f), () =>
                {
                    if (row.BoundHasQuestDialog && !string.IsNullOrEmpty(row.BoundId))
                    {
                        SetOpen(false);
                        OnOpenNpcQuestDialogRequested?.Invoke(row.BoundId);
                    }
                    else if (!string.IsNullOrEmpty(row.BoundName))
                    {
                        SetOpen(false);
                        string prefix = row.BoundIsPlayer ? $"page {row.BoundName}=" : $"say {row.BoundName}, ";
                        OnPrefillChatRequested?.Invoke(prefix);
                    }
                });
                row.TalkButtonLabel = row.TalkButton.GetComponentInChildren<Text>();
                row.TalkButtonBg = row.TalkButton.GetComponent<Image>();
                SetRect(row.TalkButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-86f, 4f), new Vector2(-8f, -4f));

                go.SetActive(false);
                _presPool.Add(row);
            }
        }

        private void BuildActiveOpsTab(Transform parent)
        {
            var body = CreatePanel(parent, "TabActiveOps", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(16f, 14f), new Vector2(-16f, -92f), new Color(0.04f, 0.08f, 0.13f, 0.85f));
            _tabBodies[2] = body;

            _opsSummaryText = CreateText(body.transform, "No active operations logged.", 13, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.94f, 0.98f));
            _opsSummaryText.supportRichText = true;
            SetRect(_opsSummaryText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(16f, 64f), new Vector2(-16f, -14f));

            _standardOpsActionsRow = CreatePanel(body.transform, "OpsActionsRow", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(14f, 12f), new Vector2(-14f, 54f), Color.clear);
            var hlg = _standardOpsActionsRow.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 8f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;

            CreateButton(_standardOpsActionsRow.transform, "JOBS (+jobs)", new Color(0.16f, 0.42f, 0.54f), () => OnCommandRequested?.Invoke("+jobs"));
            CreateButton(_standardOpsActionsRow.transform, "Escorts (+escort)", new Color(0.24f, 0.38f, 0.54f), () => OnCommandRequested?.Invoke("+escort"));
            CreateButton(_standardOpsActionsRow.transform, "Ship Orders", new Color(0.16f, 0.46f, 0.40f), () => OnCommandRequested?.Invoke("+ship/orders"));
            CreateButton(_standardOpsActionsRow.transform, "Co-op Ledger", new Color(0.42f, 0.32f, 0.14f), () => OnCommandRequested?.Invoke("+coop/statement"));
            CreateButton(_standardOpsActionsRow.transform, "Who Online", new Color(0.22f, 0.30f, 0.44f), () => OnCommandRequested?.Invoke("WHO"));

            _arenaOpsActionsRow = CreatePanel(body.transform, "ArenaOpsActionsRow", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(14f, 12f), new Vector2(-14f, 54f), Color.clear);
            var ahlg = _arenaOpsActionsRow.AddComponent<HorizontalLayoutGroup>();
            ahlg.spacing = 8f;
            ahlg.childControlWidth = true;
            ahlg.childControlHeight = true;
            ahlg.childForceExpandWidth = true;

            _arenaScanOpsBtn = CreateButton(_arenaOpsActionsRow.transform, "SCAN SECTOR", new Color(0.14f, 0.44f, 0.52f), () =>
            {
                SetOpen(false);
                OnArenaActionRequested?.Invoke("scan");
            });
            CreateButton(_arenaOpsActionsRow.transform, "SIM STATUS", new Color(0.18f, 0.38f, 0.52f), () => OnCommandRequested?.Invoke("sim status"));
            CreateButton(_arenaOpsActionsRow.transform, "MATCH HISTORY", new Color(0.26f, 0.34f, 0.50f), () => OnCommandRequested?.Invoke("sim history"));
            CreateButton(_arenaOpsActionsRow.transform, "WHO ONLINE", new Color(0.22f, 0.30f, 0.44f), () => OnCommandRequested?.Invoke("WHO"));
            _arenaOpsActionsRow.SetActive(false);

            _spaceOpsButtons.Clear();
            _spaceOpsActionsRow = CreatePanel(body.transform, "SpaceOpsActionsRow", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(14f, 12f), new Vector2(-14f, 54f), Color.clear);
            var shlg = _spaceOpsActionsRow.AddComponent<HorizontalLayoutGroup>();
            shlg.spacing = 8f;
            shlg.childControlWidth = true;
            shlg.childControlHeight = true;
            shlg.childForceExpandWidth = true;
            shlg.childForceExpandHeight = true;
            _spaceOpsButtons.Add(CreateButton(_spaceOpsActionsRow.transform, "TACTICAL SCAN", new Color(0.14f, 0.44f, 0.52f), () =>
            {
                if (_space != null && _space.IsHullWrecked) return;
                OnCommandRequested?.Invoke("+tac/scan");
            }));
            _spaceOpsButtons.Add(CreateButton(_spaceOpsActionsRow.transform, "PDC AUTO", new Color(0.18f, 0.42f, 0.36f), () =>
            {
                if (_space != null && _space.IsHullWrecked) return;
                OnCommandRequested?.Invoke("+tac/pdc auto");
            }));
            _spaceOpsButtons.Add(CreateButton(_spaceOpsActionsRow.transform, "PDC MANUAL", new Color(0.46f, 0.24f, 0.18f), () =>
            {
                if (_space != null && _space.IsHullWrecked) return;
                OnCommandRequested?.Invoke("+tac/pdc manual");
            }));
            _spaceCutThrustOpsBtn = CreateButton(_spaceOpsActionsRow.transform, "CUT THRUST (0%)", new Color(0.44f, 0.30f, 0.14f), () =>
            {
                if (_space != null && (_space.IsHullWrecked || _space.IsDockingActive)) return;
                OnCommandRequested?.Invoke("+helm/thrust 0");
            });
            _spaceOpsButtons.Add(_spaceCutThrustOpsBtn);
            _spaceOpsButtons.Add(CreateButton(_spaceOpsActionsRow.transform, "HELM STATUS", new Color(0.22f, 0.30f, 0.44f), () => OnCommandRequested?.Invoke("+helm/status")));
            _spaceOpsActionsRow.SetActive(false);
        }

        public void BindSources(
            StationWorldController station,
            ShipInteriorController ship,
            TacSimWayfinder3D wayfinder,
            TacSimTradeAndShipState trade,
            SpaceFlightController space,
            SurfaceMiningController surface,
            OocArenaController arena)
        {
            _station = station;
            _ship = ship;
            _wayfinder = wayfinder;
            _trade = trade;
            _space = space;
            _surface = surface;
            _arena = arena;
            SyncWayfinderBanner(_activeStage);
            if (IsOpen) RefreshModalContents();
        }

        public void BindQuestJournal(TacSimQuestJournal journal)
        {
            if (_questJournal == journal) return;
            if (_questJournal != null)
                _questJournal.OnQuestsPanelUpdated -= HandleQuestsUpdated;
            _questJournal = journal;
            if (_questJournal != null)
                _questJournal.OnQuestsPanelUpdated += HandleQuestsUpdated;
            if (IsOpen) RefreshModalContents();
        }

        private void HandleQuestsUpdated()
        {
            if (IsOpen) RefreshModalContents();
        }

        private void OnDestroy()
        {
            if (_questJournal != null)
                _questJournal.OnQuestsPanelUpdated -= HandleQuestsUpdated;
        }

        public bool TriggerPresenceTalkButton(int rowIndex)
        {
            if (rowIndex < 0 || rowIndex >= VisiblePresenceRowCount || rowIndex >= _presPool.Count)
                return false;
            var btn = _presPool[rowIndex].TalkButton;
            if (btn == null) return false;
            btn.onClick.Invoke();
            return true;
        }

        public void UpdateLiveRoom(MushRoomView roomView, TacSimActiveStage stage)
        {
            _lastRoomView = roomView;
            _activeStage = stage;
            SyncWayfinderBanner(stage);
            if (IsOpen) RefreshModalContents();
        }

        public Color WayfinderBannerColor => _bannerText != null ? _bannerText.color : Color.clear;

        public void SyncWayfinderBanner(TacSimActiveStage stage)
        {
            _activeStage = stage;
            if (_bannerRoot == null) return;
            bool show = _wayfinder != null &&
                        _wayfinder.HasActiveRoute &&
                        stage != TacSimActiveStage.SimulatorArena &&
                        ((_wayfinder.Scope == WayfinderScope.Station && stage == TacSimActiveStage.StationWalk) ||
                         (_wayfinder.Scope == WayfinderScope.Ship && stage == TacSimActiveStage.ShipInteriorWalk));
            _bannerRoot.SetActive(show);
            if (show && _bannerText != null)
            {
                bool isQuest = _wayfinder.IsQuestTrail;
                int hops = Mathf.Max(1, _wayfinder.RemainingHops);
                bool recoverRig = false;
                bool oreReady = false;
                if (isQuest && _questJournal != null)
                {
                    var tracked = _questJournal.GetTrackedActiveQuest();
                    if (tracked != null &&
                        _questJournal.TryGetQuestHoldReadinessSummary(tracked, out string holdSummary, out _))
                    {
                        recoverRig = holdSummary.StartsWith("[RECOVER RIG FIRST]", StringComparison.Ordinal);
                        oreReady = holdSummary.StartsWith("[ORE HOLD READY]", StringComparison.Ordinal);
                    }
                }
                string prefix = recoverRig
                    ? "[RECOVER RIG FIRST] → "
                    : oreReady
                        ? "[ORE HOLD READY] → "
                        : isQuest
                            ? "[QUEST] → "
                            : "→ ";
                _bannerText.text =
                    $"{prefix}{_wayfinder.TargetDisplayName.ToUpperInvariant()} [{_wayfinder.TargetDeckLabel}] · {_wayfinder.DistanceMeters:0} m · {hops} HOP{(hops == 1 ? "" : "S")}";
                if (recoverRig)
                {
                    _bannerText.color = new Color(1f, 0.50f, 0.44f);
                    if (_bannerAccent != null)
                        _bannerAccent.color = new Color(0.96f, 0.34f, 0.30f, 0.98f);
                }
                else if (oreReady)
                {
                    _bannerText.color = new Color(0.46f, 0.98f, 0.70f);
                    if (_bannerAccent != null)
                        _bannerAccent.color = new Color(0.20f, 0.88f, 0.54f, 0.98f);
                }
                else
                {
                    _bannerText.color = isQuest ? new Color(1f, 0.90f, 0.44f) : new Color(0.76f, 0.96f, 1f);
                    if (_bannerAccent != null)
                        _bannerAccent.color = isQuest ? new Color(1f, 0.84f, 0.24f, 0.98f) : new Color(0.24f, 0.94f, 0.96f, 0.95f);
                }
            }
        }

        public void SetOpen(bool open)
        {
            if (_modalRoot == null) return;
            _modalRoot.SetActive(open);
            if (open) RefreshModalContents();
        }

        public void ToggleOpen() => SetOpen(!IsOpen);

        public void SelectTab(OpsDirectoryTab tab)
        {
            ActiveTab = tab;
            int idx = (int)tab;
            for (int i = 0; i < _tabBodies.Length; i++)
            {
                if (_tabBodies[i] != null)
                    _tabBodies[i].SetActive(i == idx);
            }
            for (int i = 0; i < _tabImages.Count; i++)
            {
                _tabImages[i].color = (i == idx)
                    ? new Color(0.18f, 0.56f, 0.74f, 1f)
                    : new Color(0.11f, 0.20f, 0.30f, 0.95f);
            }
            RefreshModalContents();
        }

        public void ResetSessionState()
        {
            _lastRoomView = null;
            _activeStage = TacSimActiveStage.StationWalk;
            if (_bannerRoot != null) _bannerRoot.SetActive(false);
            SetOpen(false);
        }

        public void RefreshModalContents()
        {
            RefreshDirectoryTab();
            RefreshPresenceTab();
            RefreshActiveOpsTab();
        }

        public string GetDirectoryRowLabel(int index) =>
            (index >= 0 && index < VisibleDirectoryRowCount && index < _dirPool.Count && _dirPool[index].Label != null)
                ? (_dirPool[index].Label.text ?? string.Empty)
                : string.Empty;

        public bool GetDirectoryRowInteractableForTests(int index, bool secondary = false)
        {
            if (index < 0 || index >= VisibleDirectoryRowCount || index >= _dirPool.Count)
                return false;
            var row = _dirPool[index];
            var btn = secondary ? row.TrailButton : row.WalkButton;
            return row.Root != null && row.Root.activeSelf && btn != null && btn.interactable;
        }

        public bool TriggerDirectoryRowAction(int index, bool secondary = false)
        {
            if (index < 0 || index >= VisibleDirectoryRowCount || index >= _dirPool.Count)
                return false;
            var row = _dirPool[index];
            var btn = secondary ? row.TrailButton : row.WalkButton;
            if (btn == null || !btn.interactable || !row.Root.activeSelf)
                return false;
            btn.onClick.Invoke();
            return true;
        }

        private string ResolveArenaAllOrderPrefix()
        {
            var det = _arena?.State?.Detachment;
            if (det != null && !_arena.State.DetachmentProjectionInvalid && !string.IsNullOrEmpty(det.AllOrderPrefill))
                return det.AllOrderPrefill;
            return "order all ";
        }

        private void RefreshDirectoryTab()
        {
            bool inArena = _activeStage == TacSimActiveStage.SimulatorArena && _arena != null && _arena.TerrainGrid != null;
            bool inSpaceContacts = _activeStage == TacSimActiveStage.ShipHelmSeated &&
                                   _space != null &&
                                   _space.RadarBlips != null &&
                                   _space.RadarBlips.Count > 0;
            bool aboardShip = _activeStage == TacSimActiveStage.ShipInteriorWalk || _activeStage == TacSimActiveStage.ShipHelmSeated;
            int used = 0;

            if (inArena)
            {
                string arenaName = !string.IsNullOrEmpty(_arena.TerrainGrid.DisplayName)
                    ? _arena.TerrainGrid.DisplayName
                    : (!string.IsNullOrEmpty(_arena.TerrainGrid.Id) ? _arena.TerrainGrid.Id : "BATTLEFIELD");
                if (_modalMetaText != null) _modalMetaText.text = $"ARENA SECTOR: {arenaName.ToUpperInvariant()}";

                var spots = _arena.TerrainGrid.KeySpots;
                if (spots != null)
                {
                    string activeHold = _arena.State != null && _arena.State.HasDynamicObjective ? _arena.State.ObjectiveLetter : string.Empty;
                    Vector3 ownLocal = _arena.PlayerVehicleTransform != null
                        ? _arena.PlayerVehicleTransform.position - OocArenaController.ArenaStageOrigin
                        : (_arena.State != null ? _arena.ArenaWorldMetersToLocalPos(_arena.State.Xm, _arena.State.Zm) : Vector3.zero);

                    for (int i = 0; i < spots.Count && used < MaxDirectoryRows; i++)
                    {
                        var sp = spots[i];
                        if (sp == null || string.IsNullOrWhiteSpace(sp.Letter)) continue;
                        bool isObj = !string.IsNullOrEmpty(activeHold) &&
                                     string.Equals(sp.Letter, activeHold, StringComparison.OrdinalIgnoreCase);
                        Vector3 spotLocal = _arena.TerrainGrid.SiteCellToLocalPos(sp.CellX, sp.CellY, 0f);
                        float distM = Vector2.Distance(new Vector2(ownLocal.x, ownLocal.z), new Vector2(spotLocal.x, spotLocal.z));

                        var row = _dirPool[used++];
                        row.BoundId = sp.Letter.Trim();
                        row.BoundIsShip = false;
                        row.BoundIsArenaSpot = true;
                        row.BoundIsSpaceContact = false;
                        row.BoundIsSpaceRock = false;
                        string objTag = isObj ? " <color=#FFDD55>[OBJECTIVE]</color>" : string.Empty;
                        string spotTitle = string.IsNullOrWhiteSpace(sp.Name) ? $"Sector {row.BoundId}" : sp.Name;
                        row.Label.text = $"<color=#66EEFF>[{MushProtocol.EscapeUnityRichText(row.BoundId)}]</color> <b>{MushProtocol.EscapeUnityRichText(spotTitle)}</b>{objTag}   <color=#99CCEE>({sp.CellX},{sp.CellY}) · {distM:0}m</color>";
                        row.Background.color = isObj ? new Color(0.24f, 0.20f, 0.08f, 0.96f) : new Color(0.07f, 0.12f, 0.19f, 0.92f);
                        bool arenaWrecked = _arena.State != null && _arena.State.IsWreck;
                        bool arenaImmobile = _arena.State != null && _arena.State.Immobile;
                        bool arenaPowerNotOnline = _arena.IsPowerNotOnline;
                        if (row.TrailButtonLabel != null) row.TrailButtonLabel.text = "SQUAD ADV";
                        if (row.WalkButtonLabel != null) row.WalkButtonLabel.text = "DRIVE";
                        row.TrailButton.interactable = !arenaWrecked;
                        row.WalkButton.interactable = !arenaWrecked && !arenaImmobile && !arenaPowerNotOnline;
                        row.Root.SetActive(true);
                    }
                }
            }
            else if (inSpaceContacts)
            {
                bool spaceWrecked = _space.IsHullWrecked;
                bool spaceDocking = _space.IsDockingActive;
                bool dryDv = _space.HasDeltaV && _space.DeltaVMps <= 0;
                if (_modalMetaText != null)
                {
                    string metaTags =
                        (spaceWrecked ? " [HULL WRECKED]" : string.Empty) +
                        (spaceDocking ? " [DOCKING]" : string.Empty) +
                        (!spaceWrecked && dryDv ? " [0 dV]" : string.Empty);
                    _modalMetaText.text = $"ORBITAL SECTOR CONTACTS{metaTags}";
                }
                double pdcRangeKm = _space.PdcRangeKm;
                var blips = _space.RadarBlips;
                for (int i = 0; i < blips.Count && used < MaxDirectoryRows; i++)
                {
                    var b = blips[i];
                    if (b.IsTorpedo || !MushProtocol.TryValidateSafeCommandToken(b.Id, out string safeId, maxLen: 48))
                        continue;
                    var row = _dirPool[used++];
                    row.BoundId = safeId;
                    row.BoundIsShip = false;
                    row.BoundIsArenaSpot = false;
                    row.BoundIsSpaceContact = true;
                    row.BoundIsSpaceRock = b.IsRock;
                    row.BoundIsSpaceDerelict = b.IsDerelict;

                    string roleTag = b.IsRock
                        ? "<color=#FFCC55>[ROCK]</color>"
                        : (b.IsDerelict
                            ? "<color=#55EEAA>[DERELICT]</color>"
                            : (b.IsHostile
                                ? "<color=#FF6655>[HOSTILE]</color>"
                                : (b.IsFriendly ? "<color=#66CCFF>[ALLY]</color>" : "<color=#AACCEE>[SHIP]</color>")));
                    string lbl = MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(b.Label) ? safeId : b.Label);
                    bool inPdc = !spaceWrecked && !b.IsRock && !b.IsDerelict && !b.IsFriendly && pdcRangeKm > 0.0 && b.RangeKm <= pdcRangeKm;
                    string pdcTag = inPdc ? " <color=#FF7755>[IN PDC]</color>" : string.Empty;
                    string closeTag = b.HasClosingSpeed && b.ClosingMps != 0
                        ? (b.ClosingMps > 0 ? $" · +{b.ClosingMps}m/s" : $" · {b.ClosingMps}m/s")
                        : string.Empty;
                    string lockTag = b.IsLocked ? " <color=#FFDD55>[LOCK]</color>" : string.Empty;

                    row.Label.text = $"{roleTag} <b>{lbl}</b>{lockTag}{pdcTag}   <color=#99CCEE>{b.RangeKm:0.0} km{closeTag}</color>";
                    row.Background.color = b.IsLocked
                        ? new Color(0.28f, 0.14f, 0.14f, 0.96f)
                        : (b.IsHostile ? new Color(0.18f, 0.09f, 0.12f, 0.92f) : new Color(0.07f, 0.12f, 0.19f, 0.92f));
                    if (row.TrailButtonLabel != null)
                        row.TrailButtonLabel.text = b.IsRock ? "MATCH" : (b.IsDerelict ? "APPROACH" : "HAIL");
                    if (row.WalkButtonLabel != null) row.WalkButtonLabel.text = b.IsRock ? "APPROACH" : "LOCK";
                    bool trailNeedsDv = b.IsRock || b.IsDerelict;
                    row.TrailButton.interactable = !spaceWrecked && !spaceDocking && (!trailNeedsDv || !dryDv);
                    row.WalkButton.interactable = !spaceWrecked && !spaceDocking && (!b.IsRock || (!dryDv && !_space.IsVelocityMatchedToRock(safeId)));
                    row.Root.SetActive(true);
                }
            }
            else if (aboardShip && _ship?.Template != null)
            {
                bool shipDocking = _space != null && _space.IsDockingActive;
                bool shipWrecked = _space != null && _space.IsHullWrecked;
                string shipMetaTags =
                    (shipWrecked ? " [WRECK]" : string.Empty) +
                    (shipDocking ? " [DOCKING]" : string.Empty);
                if (_modalMetaText != null) _modalMetaText.text = $"SHIP DECKS ({_ship.LoadedUnitId.ToUpperInvariant()}){shipMetaTags}";
                string questComp = string.Empty;
                if (_questJournal != null)
                {
                    bool settledPad = _lastRoomView?.TacSim?.SettledPad == true;
                    string dockedHint = !settledPad
                        ? (!string.IsNullOrEmpty(_lastRoomView?.TacSim?.Port)
                            ? _lastRoomView.TacSim.Port
                            : _trade?.AboardDockedPortHint)
                        : null;
                    if (_questJournal.TryGetActiveShipTargetCompartment(dockedHint, out string rawComp, settledPad: settledPad))
                    {
                        questComp = !_ship.Template.Compartments.ContainsKey(rawComp) &&
                                    string.Equals(rawComp, "bay", StringComparison.OrdinalIgnoreCase) &&
                                    _ship.Template.Compartments.ContainsKey("hold")
                            ? "hold"
                            : rawComp;
                    }
                }

                var comps = new List<ShipCompartmentDef>(_ship.Template.Compartments.Values);
                comps.Sort((a, b) =>
                {
                    int qa = !string.IsNullOrEmpty(questComp) && string.Equals(a.Id, questComp, StringComparison.OrdinalIgnoreCase) ? 0 : 1;
                    int qb = !string.IsNullOrEmpty(questComp) && string.Equals(b.Id, questComp, StringComparison.OrdinalIgnoreCase) ? 0 : 1;
                    if (qa != qb) return qa.CompareTo(qb);
                    return string.Compare(a.Id, b.Id, StringComparison.OrdinalIgnoreCase);
                });

                HighlightedQuestDirectoryRowIndex = -1;
                HighlightedQuestDirectoryRoomId = string.Empty;
                for (int i = 0; i < comps.Count && used < MaxDirectoryRows; i++)
                {
                    var c = comps[i];
                    bool isHere = string.Equals(c.Id, _ship.ActiveCompartmentId, StringComparison.OrdinalIgnoreCase);
                    int hops = isHere ? 0 : _ship.FindExitPath(_ship.ActiveCompartmentId, c.Id).Count;
                    bool isQuestComp = !string.IsNullOrEmpty(questComp) &&
                                       string.Equals(c.Id, questComp, StringComparison.OrdinalIgnoreCase);
                    int rowIdx = used;
                    var row = _dirPool[used++];
                    row.BoundId = c.Id;
                    row.BoundIsShip = true;
                    row.BoundIsArenaSpot = false;
                    row.BoundIsSpaceContact = false;
                    row.BoundIsSpaceRock = false;
                    if (isQuestComp)
                    {
                        HighlightedQuestDirectoryRowIndex = rowIdx;
                        HighlightedQuestDirectoryRoomId = c.Id;
                    }
                    string questBadge = isQuestComp ? " <color=#FFDD44>[QUEST !]</color>" : string.Empty;
                    string tag = isHere ? "<color=#66FFAA>[HERE]</color>" : $"<color=#88CCFF>{hops} hop{(hops == 1 ? "" : "s")}</color>";
                    row.Label.text = $"[DECK] <b>{MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(c.Name) ? c.Id.ToUpperInvariant() : c.Name)}</b>{questBadge}   {tag}";
                    row.Background.color = isQuestComp
                        ? (isHere ? new Color(0.18f, 0.28f, 0.14f, 0.96f) : new Color(0.24f, 0.19f, 0.07f, 0.96f))
                        : (isHere ? new Color(0.10f, 0.24f, 0.22f, 0.95f) : new Color(0.07f, 0.12f, 0.19f, 0.92f));
                    if (row.TrailButtonLabel != null) row.TrailButtonLabel.text = "3D TRAIL";
                    if (row.WalkButtonLabel != null) row.WalkButtonLabel.text = "WALK";
                    row.TrailButton.interactable = !isHere && hops > 0 && !shipDocking;
                    row.WalkButton.interactable = !isHere && hops > 0 && !shipDocking;
                    row.Root.SetActive(true);
                }
            }
            else if (_station?.Pack != null)
            {
                if (_modalMetaText != null) _modalMetaText.text = (_station.Pack.Name ?? "STATION").ToUpperInvariant();
                string questRoomEntry = string.Empty;
                bool questTurnIn = false;
                bool questIsBoarding = false;
                if (_questJournal != null)
                {
                    bool hasObjective = _questJournal.TryGetMinimapObjective(out string rawQuestRoom, out bool rawTurnIn, out _);
                    bool needsOriginProcurement = _questJournal.NeedsOriginPortProcurement(_trade);
                    bool needsExpedition = _questJournal.NeedsSurfaceExpeditionBoarding();
                    if ((hasObjective || needsExpedition) &&
                        _station.TryResolveLocalQuestRoom(rawQuestRoom, needsOriginProcurement, needsExpedition, out string localRoom, out bool isBoarding))
                    {
                        questRoomEntry = localRoom;
                        questIsBoarding = isBoarding;
                        bool redirected = !string.Equals(localRoom, rawQuestRoom, StringComparison.OrdinalIgnoreCase);
                        questTurnIn = rawTurnIn && !redirected && !isBoarding;
                    }
                }

                var rooms = new List<AtlasRoomDef>(_station.Pack.Rooms.Values);
                rooms.Sort((a, b) =>
                {
                    int qa = !string.IsNullOrEmpty(questRoomEntry) && string.Equals(a.EntryId, questRoomEntry, StringComparison.OrdinalIgnoreCase) ? 0 : 1;
                    int qb = !string.IsNullOrEmpty(questRoomEntry) && string.Equals(b.EntryId, questRoomEntry, StringComparison.OrdinalIgnoreCase) ? 0 : 1;
                    if (qa != qb) return qa.CompareTo(qb);
                    int f = a.FloorIndex.CompareTo(b.FloorIndex);
                    return f != 0 ? f : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                });

                HighlightedQuestDirectoryRowIndex = -1;
                HighlightedQuestDirectoryRoomId = string.Empty;
                for (int i = 0; i < rooms.Count && used < MaxDirectoryRows; i++)
                {
                    var r = rooms[i];
                    bool isHere = string.Equals(r.EntryId, _station.ActiveRoomEntryId, StringComparison.OrdinalIgnoreCase);
                    int hops = isHere ? 0 : _station.FindExitPath(_station.ActiveRoomEntryId, r.EntryId).Count;
                    if (!isHere && hops == 0) continue; // Hide unreachable restricted rooms

                    bool isQuestRoom = !string.IsNullOrEmpty(questRoomEntry) &&
                                       string.Equals(r.EntryId, questRoomEntry, StringComparison.OrdinalIgnoreCase);
                    int rowIdx = used;
                    var row = _dirPool[used++];
                    row.BoundId = r.EntryId;
                    row.BoundIsShip = false;
                    row.BoundIsArenaSpot = false;
                    row.BoundIsSpaceContact = false;
                    row.BoundIsSpaceRock = false;
                    if (isQuestRoom)
                    {
                        HighlightedQuestDirectoryRowIndex = rowIdx;
                        HighlightedQuestDirectoryRoomId = r.EntryId;
                    }
                    string roleBadge = ClassifyRoomBadge(r.EntryId, r.Kind);
                    string questBadge = isQuestRoom
                        ? (questIsBoarding
                            ? " <color=#FFDD44>[BOARD !]</color>"
                            : (questTurnIn ? " <color=#FFDD44>[QUEST ?]</color>" : " <color=#FFDD44>[QUEST !]</color>"))
                        : string.Empty;
                    string hopStr = isHere ? "<color=#66FFAA>[HERE]</color>" : $"<color=#88CCFF>{hops} hop{(hops == 1 ? "" : "s")}</color>";
                    row.Label.text = $"<color=#FFCC66>[FL {r.FloorIndex + 1}]</color> <b>{MushProtocol.EscapeUnityRichText(r.Name ?? r.EntryId)}</b> {roleBadge}{questBadge}   {hopStr}";
                    row.Background.color = isQuestRoom
                        ? (isHere ? new Color(0.18f, 0.28f, 0.14f, 0.96f) : new Color(0.24f, 0.19f, 0.07f, 0.96f))
                        : (isHere ? new Color(0.10f, 0.24f, 0.22f, 0.95f) : new Color(0.07f, 0.12f, 0.19f, 0.92f));
                    if (row.TrailButtonLabel != null) row.TrailButtonLabel.text = "3D TRAIL";
                    if (row.WalkButtonLabel != null) row.WalkButtonLabel.text = "WALK";
                    row.TrailButton.interactable = !isHere;
                    row.WalkButton.interactable = !isHere;
                    row.Root.SetActive(true);
                }
            }

            VisibleDirectoryRowCount = used;
            for (int i = used; i < _dirPool.Count; i++)
                _dirPool[i].Root.SetActive(false);
            if (_dirEmptyText != null) _dirEmptyText.gameObject.SetActive(used == 0);
        }

        private MushNpcQuestMarker FindQuestMarkerForNpc(string npcId, string npcName, out int distinctQuestCount)
        {
            distinctQuestCount = 0;
            var marks = _questJournal?.RoomMarkers;
            if (marks == null) return null;
            MushNpcQuestMarker best = null;
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int maxReportedCount = 0;
            for (int i = 0; i < marks.Count; i++)
            {
                var m = marks[i];
                if (m == null) continue;
                bool matches = (!string.IsNullOrEmpty(npcId) && string.Equals(m.NpcId, npcId, StringComparison.Ordinal)) ||
                               (!string.IsNullOrEmpty(npcName) && string.Equals(m.NpcName, npcName, StringComparison.OrdinalIgnoreCase));
                if (!matches) continue;
                string qKey = !string.IsNullOrEmpty(m.QuestKey) ? m.QuestKey : $"{m.Marker}:{m.QuestTitle}";
                keys.Add(qKey);
                if (m.QuestCount > maxReportedCount) maxReportedCount = m.QuestCount;
                if (best == null || TacSimQuestJournal.CompareQuestMarkers(m, best) < 0)
                    best = m;
            }
            distinctQuestCount = Math.Max(maxReportedCount, keys.Count);
            return best;
        }

        private void RefreshPresenceTab()
        {
            int used = 0;
            HighlightedQuestPresenceRowCount = 0;
            if (_lastRoomView != null && _lastRoomView.Contents != null)
            {
                var candidates = new List<(MushObjRef obj, bool isPlayer, bool isDormant, MushNpcQuestMarker marker, int questCount, int origIdx)>();
                for (int i = 0; i < _lastRoomView.Contents.Count; i++)
                {
                    var obj = _lastRoomView.Contents[i];
                    if (obj == null || string.IsNullOrWhiteSpace(obj.Name)) continue;

                    bool isPlayer = !string.IsNullOrEmpty(obj.Id) && _lastRoomView.PlayerIds.Contains(obj.Id);
                    bool isNpc = !string.IsNullOrEmpty(obj.Id) && _lastRoomView.NpcIds.Contains(obj.Id);
                    bool isDormant = !string.IsNullOrEmpty(obj.Id) && _lastRoomView.DormantNpcIds.Contains(obj.Id);
                    if (!isPlayer && !isNpc && !isDormant) continue;

                    int questCount = 0;
                    var marker = !isPlayer ? FindQuestMarkerForNpc(obj.Id ?? string.Empty, obj.Name.Trim(), out questCount) : null;
                    candidates.Add((obj, isPlayer, isDormant, marker, questCount, i));
                }

                candidates.Sort((a, b) =>
                {
                    int cmp = TacSimQuestJournal.CompareQuestMarkers(a.marker, b.marker);
                    if (cmp != 0) return cmp;
                    return a.origIdx.CompareTo(b.origIdx);
                });

                for (int i = 0; i < candidates.Count && used < MaxPresenceRows; i++)
                {
                    var entry = candidates[i];
                    var obj = entry.obj;
                    bool isPlayer = entry.isPlayer;
                    bool isDormant = entry.isDormant;
                    var marker = entry.marker;

                    var row = _presPool[used++];
                    row.BoundId = obj.Id ?? string.Empty;
                    row.BoundName = obj.Name.Trim();
                    row.BoundIsPlayer = isPlayer;

                    if (marker != null && marker.IsQuestMarker)
                    {
                        bool isTurnIn = string.Equals(marker.Marker, "turn_in", StringComparison.OrdinalIgnoreCase);
                        bool isAvailable = string.Equals(marker.Marker, "available", StringComparison.OrdinalIgnoreCase);
                        bool recoverRig = false;
                        if (isTurnIn && _questJournal != null)
                        {
                            var activeList = _questJournal.LatestPanel?.Active;
                            if (activeList != null)
                            {
                                for (int ai = 0; ai < activeList.Count; ai++)
                                {
                                    var aq = activeList[ai];
                                    if (aq != null &&
                                        (string.IsNullOrEmpty(marker.QuestKey) ||
                                         string.Equals(aq.Key, marker.QuestKey, StringComparison.OrdinalIgnoreCase)) &&
                                        _questJournal.TryGetQuestHoldReadinessSummary(aq, out string mHold, out _) &&
                                        mHold.StartsWith("[RECOVER RIG FIRST]", StringComparison.Ordinal))
                                    {
                                        recoverRig = true;
                                        break;
                                    }
                                }
                            }
                        }
                        bool isGold = !recoverRig && (isAvailable || isTurnIn);
                        string sym = !string.IsNullOrEmpty(marker.Symbol)
                            ? marker.Symbol
                            : (isAvailable ? "!" : "?");
                        string qBadge = recoverRig
                            ? "<color=#FF7766>[! RECOVER RIG]</color>"
                            : (isGold
                                ? $"<color=#FFDD44>[{MushProtocol.EscapeUnityRichText(sym)} QUEST]</color>"
                                : $"<color=#C8D6E4>[{MushProtocol.EscapeUnityRichText(sym)} QUEST]</color>");
                        int stepNo = TacSimQuestJournal.GuidedStepNumber(marker.QuestKey);
                        string stepTag = stepNo > 0 ? $" <color=#66EEAA>[Step {stepNo}/7]</color>" : string.Empty;
                        int extra = Math.Max(0, entry.questCount - 1);
                        string moreTag = extra > 0 ? $" <color=#AACCDE>(+{extra} more)</color>" : string.Empty;
                        row.Label.text = $"{qBadge} <b>{MushProtocol.EscapeUnityRichText(row.BoundName)}</b>{stepTag}{moreTag}";
                        row.Background.color = recoverRig
                            ? new Color(0.28f, 0.11f, 0.12f, 0.96f)
                            : (isGold
                                ? new Color(0.24f, 0.19f, 0.07f, 0.96f)
                                : new Color(0.10f, 0.15f, 0.22f, 0.94f));
                        row.BoundHasQuestDialog = true;
                        if (row.TalkButtonLabel != null)
                            row.TalkButtonLabel.text = recoverRig ? "RECOVER RIG" : (isTurnIn ? "TURN IN" : (isAvailable ? "OFFER" : "JOURNAL"));
                        if (row.TalkButtonBg != null)
                            row.TalkButtonBg.color = recoverRig
                                ? new Color(0.68f, 0.22f, 0.20f)
                                : (isGold ? new Color(0.56f, 0.40f, 0.12f) : new Color(0.22f, 0.34f, 0.48f));
                        HighlightedQuestPresenceRowCount++;
                    }
                    else
                    {
                        string badge = isPlayer
                            ? "<color=#66FFAA>[PILOT]</color>"
                            : (isDormant ? "<color=#99AABB>[CAST · IDLE]</color>" : "<color=#66CCFF>[NPC CAST]</color>");
                        string line = string.Empty;
                        if (marker != null)
                        {
                            // A passenger or a person for hire: the server's line, and no quest.
                            badge = $"<color={(marker.IsPassenger ? "#66FFAA" : "#66CCFF")}>[{MushProtocol.EscapeUnityRichText(marker.Symbol)}]</color>";
                            line = $" — {MushProtocol.EscapeUnityRichText(marker.QuestTitle)}";
                        }
                        row.Label.text = $"{badge} <b>{MushProtocol.EscapeUnityRichText(row.BoundName)}</b>{line}";
                        row.Background.color = isPlayer ? new Color(0.08f, 0.18f, 0.16f, 0.94f) : new Color(0.07f, 0.12f, 0.19f, 0.92f);
                        row.BoundHasQuestDialog = false;
                        if (row.TalkButtonLabel != null) row.TalkButtonLabel.text = "COMMS";
                        if (row.TalkButtonBg != null) row.TalkButtonBg.color = new Color(0.14f, 0.48f, 0.38f);
                    }
                    row.Root.SetActive(true);
                }
            }

            VisiblePresenceRowCount = used;
            for (int i = used; i < _presPool.Count; i++)
                _presPool[i].Root.SetActive(false);
            if (_presEmptyText != null) _presEmptyText.gameObject.SetActive(used == 0);
        }

        private void RefreshActiveOpsTab()
        {
            if (_opsSummaryText == null) return;
            var sb = new StringBuilder(640);

            bool inArena = _arena != null && _arena.IsArenaActive && _arena.State != null;
            bool inSimLobby = _lastRoomView != null &&
                              _lastRoomView.Atlas != null &&
                              string.Equals(_lastRoomView.Atlas.Entry, "room.simulator_lobby", StringComparison.OrdinalIgnoreCase);

            bool inSpaceHelm = !inArena && _activeStage == TacSimActiveStage.ShipHelmSeated && _space != null;
            bool spaceWrecked = inSpaceHelm && _space.IsHullWrecked;
            bool spaceDocking = inSpaceHelm && _space.IsDockingActive;
            if (_standardOpsActionsRow != null) _standardOpsActionsRow.SetActive(!inArena && !inSimLobby && !inSpaceHelm);
            if (_arenaOpsActionsRow != null) _arenaOpsActionsRow.SetActive(inArena || inSimLobby);
            if (_spaceOpsActionsRow != null) _spaceOpsActionsRow.SetActive(inSpaceHelm);
            for (int i = 0; i < _spaceOpsButtons.Count; i++)
            {
                var btn = _spaceOpsButtons[i];
                if (btn == null) continue;
                if (btn == _spaceCutThrustOpsBtn)
                    btn.interactable = inSpaceHelm && !spaceWrecked && !spaceDocking && _space.CanCutThrust;
                else if (i <= 2)
                    btn.interactable = inSpaceHelm && !spaceWrecked;
                else
                    btn.interactable = inSpaceHelm;
            }
            if (_arenaScanOpsBtn != null)
            {
                _arenaScanOpsBtn.gameObject.SetActive(inArena);
                _arenaScanOpsBtn.interactable = inArena && !_arena.State.IsWreck;
            }

            if (inArena)
            {
                var st = _arena.State;
                var ti = _arena.CurrentTerrainIntel;
                int shots = st.MatchHits + st.MatchMisses;
                int accPct = shots > 0 ? Mathf.RoundToInt((st.MatchHits * 100f) / shots) : 0;
                bool arenaPowerOff = string.Equals(st.Power, "off", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(st.Power, "offline", StringComparison.OrdinalIgnoreCase);
                bool arenaPowerStarting = string.Equals(st.Power, "starting", StringComparison.OrdinalIgnoreCase);
                bool arenaUnarmed = !st.IsWreck && _arena.IsUnarmedHull;
                bool arenaAllDry = !st.IsWreck && !arenaUnarmed && _arena.AreAllArenaWeaponsDry();
                bool arenaWeaponsOffline = st.IsWreck || _arena.IsPowerNotOnline || arenaUnarmed || arenaAllDry;
                string lockDesc = !string.IsNullOrEmpty(st.LockedDesignator)
                    ? (arenaWeaponsOffline
                        ? $"LOCK {MushProtocol.EscapeUnityRichText(st.LockedDesignator)} · {st.LockRangeM:0}m"
                        : $"LOCK {MushProtocol.EscapeUnityRichText(st.LockedDesignator)} · {st.LockRangeM:0}m · {st.LockHitPercent}%")
                    : "NO LOCK";
                string coverDesc = !string.IsNullOrEmpty(ti.CoverLabel) ? ti.CoverLabel : "OPEN";
                string losDesc = ti.HasTargetSample && ti.IsLineOfSightObstructed && !string.IsNullOrEmpty(ti.LineOfSightStatus)
                    ? $" · {ti.LineOfSightStatus} LOS"
                    : (ti.HasTargetSample ? " · CLEAR LOS" : string.Empty);

                string arenaHdrTag = st.IsWreck
                    ? " [WRECKED]"
                    : (arenaPowerOff
                        ? " [COLD]"
                        : (arenaPowerStarting
                            ? " [BOOT]"
                            : (arenaUnarmed
                                ? " [UNARMED]"
                                : (arenaAllDry ? " [ALL DRY]" : string.Empty))));
                sb.AppendLine(st.IsWreck
                    ? $"<color=#FF6655><b>ACTIVE ARENA BATTLEFIELD INTEL{arenaHdrTag}</b></color>"
                    : $"<color=#FF7766><b>ACTIVE ARENA BATTLEFIELD INTEL{arenaHdrTag}</b></color>");
                sb.AppendFormat("• MATCH #{0} — <b>{1}</b> ({2})  |  RED {3} vs BLUE {4}\n",
                    st.MatchId,
                    MushProtocol.EscapeUnityRichText(st.Callsign ?? "R1"),
                    MushProtocol.EscapeUnityRichText((st.Mode ?? "skirmish").ToUpperInvariant()),
                    st.RedAliveCount,
                    st.BlueAliveCount);
                sb.AppendFormat("• Combat: <b>{0}</b> kills · <b>{1}/{2}</b> hits ({3}%)  |  {4}\n",
                    st.MatchKills, st.MatchHits, shots, accPct, lockDesc);
                sb.AppendFormat("• Terrain &amp; Sensors: Cover <b>{0}</b>{1} · Sight {2:0}m · Scope {3}\n",
                    MushProtocol.EscapeUnityRichText(coverDesc),
                    MushProtocol.EscapeUnityRichText(losDesc),
                    st.SightMeters,
                    MushProtocol.EscapeUnityRichText((st.Scope ?? "clear").ToUpperInvariant()));

                if (st.StandingOrder != null)
                {
                    string ordTarget = !string.IsNullOrEmpty(st.StandingOrder.Target)
                        ? $" -> {MushProtocol.EscapeUnityRichText(st.StandingOrder.Target)}"
                        : (st.StandingOrder.HasToCell ? $" -> ({st.StandingOrder.ToCellX},{st.StandingOrder.ToCellY})" : string.Empty);
                    sb.AppendFormat("• Standing Order: <b>{0}</b> {1}{2}\n",
                        MushProtocol.EscapeUnityRichText((st.StandingOrder.Squad ?? "UNIT").ToUpperInvariant()),
                        MushProtocol.EscapeUnityRichText((st.StandingOrder.Objective ?? "HOLD").ToUpperInvariant()),
                        ordTarget);
                }
                if (st.Mind != null)
                {
                    string mindTitle = string.IsNullOrWhiteSpace(st.Mind.Name) ? "OWN MIND" : st.Mind.Name;
                    string prof = string.IsNullOrWhiteSpace(st.Mind.ActiveProfileName) ? "DEFAULT" : st.Mind.ActiveProfileName;
                    sb.AppendFormat("• Mind Doctrine: <b>{0}</b> (Profile: <b>{1}</b> · Rules: {2})\n",
                        MushProtocol.EscapeUnityRichText(mindTitle),
                        MushProtocol.EscapeUnityRichText(prof),
                        st.Rules.Count);
                }
                sb.AppendLine();
            }
            else if (_activeStage == TacSimActiveStage.ShipHelmSeated && _space != null)
            {
                int heatPct = Mathf.Clamp(Mathf.RoundToInt(_space.HeatPermille / 10f), 0, 100);
                string dvStr = _space.HasDeltaV ? $"{_space.DeltaVMps} m/s" : "—";
                string emconStr = string.IsNullOrEmpty(_space.EmconPosture) ? "STD" : _space.EmconPosture.ToUpperInvariant();
                string pdcStr = string.IsNullOrEmpty(_space.PdcModeLabel) ? "AUTO" : _space.PdcModeLabel.ToUpperInvariant();

                int foes = 0;
                int hulks = 0;
                var blips = _space.RadarBlips;
                for (int i = 0; blips != null && i < blips.Count; i++)
                {
                    if (blips[i].IsTorpedo || blips[i].IsRock) continue;
                    if (blips[i].IsDerelict) hulks++;
                    else if (blips[i].IsHostile) foes++;
                }

                string lockDesc = "NO LOCK";
                if (_space.ActiveLock != null && !string.IsNullOrEmpty(_space.ActiveLock.ShipId))
                {
                    var lk = _space.ActiveLock;
                    string lkName = MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(lk.Label) ? lk.ShipId : lk.Label);
                    double rangeKm = lk.RangeM / 1000.0;
                    bool lockNonThreat = _space.IsLockedContactDerelictOrFriendly(out bool lockIsDerelict);
                    bool spaceLockBlocked = _space.IsHullWrecked || _space.IsDockingActive;
                    bool inPdc = !spaceLockBlocked && !lockNonThreat && _space.PdcRangeKm > 0.0 && lk.RangeM <= _space.PdcRangeKm * 1000.0;
                    string pdcTag = inPdc ? " [IN PDC]" : string.Empty;
                    string rolePart = lockNonThreat
                        ? (lockIsDerelict ? "SALVAGE HULK" : "FRIENDLY")
                        : (spaceLockBlocked ? string.Empty : (lk.Facet ?? "front").ToUpperInvariant());
                    lockDesc = string.IsNullOrEmpty(rolePart)
                        ? $"LOCK {lkName} · {rangeKm:0.0} km{pdcTag}"
                        : $"LOCK {lkName} · {rangeKm:0.0} km · {rolePart}{pdcTag}";
                }

                string torpDesc = _space.IncomingTorpedoCount > 0
                    ? (_space.MinTorpedoTtiSeconds > 0
                        ? $"<color=#FF6644><b>{_space.IncomingTorpedoCount} IN T-{_space.MinTorpedoTtiSeconds}s</b></color>"
                        : $"<color=#FF6644><b>{_space.IncomingTorpedoCount} INBOUND</b></color>")
                    : "0 IN";
                if (_space.OutboundTorpedoCount > 0)
                    torpDesc += $" / {_space.OutboundTorpedoCount} OUT";

                var beam = TacSimSpaceCombatTactics.SummarizeBeamReadiness(_space.FireMounts);
                var spinal = TacSimSpaceCombatTactics.SummarizeSpinalInventory(_space.FireMounts);
                var tubes = TacSimSpaceCombatTactics.SummarizeTorpedoInventory(_space.FireMounts);
                string beamTxt = !string.IsNullOrEmpty(beam.BadgeLabel) ? $"Beams {beam.BadgeLabel}" : "Beams —";
                string railTxt = !string.IsNullOrEmpty(spinal.BadgeLabel) ? $" · Rail {spinal.BadgeLabel}" : string.Empty;
                string tubeTxt = tubes.HasTubes
                    ? (tubes.IsDry
                        ? " · Torps DRY"
                        : (tubes.HasMagazineCount
                            ? $" · Torps {tubes.TotalRounds}/{tubes.TotalRoundsMax}"
                            : $" · Torps {tubes.ReadyTubeCount}/{tubes.TubeCount}"))
                    : string.Empty;

                string navalStatusTags =
                    (_space.IsHullWrecked ? " <color=#FF6655><b>[HULL WRECKED]</b></color>" : string.Empty) +
                    (_space.IsDockingActive ? " <color=#66DDFF><b>[DOCKING]</b></color>" : string.Empty) +
                    (!_space.IsHullWrecked && _space.HasDeltaV && _space.DeltaVMps <= 0 ? " <color=#FFBB44><b>[0 dV]</b></color>" : string.Empty);
                sb.AppendLine($"<color=#66DDFF><b>ACTIVE NAVAL COMBAT INTEL</b></color>{navalStatusTags}");
                sb.AppendFormat("• Hull <b>{0}%</b> · Heat <b>{1}%</b> · dV <b>{2}</b>  |  EMCON <b>{3}</b> · PDC <b>{4}</b>\n",
                    _space.HullIntegrityPct, heatPct, dvStr,
                    MushProtocol.EscapeUnityRichText(emconStr),
                    MushProtocol.EscapeUnityRichText(pdcStr));
                sb.AppendFormat("• Target: <b>{0}</b>\n", lockDesc);
                sb.AppendFormat("• Bubble: <b>{0}</b> Foes · <b>{1}</b> Derelicts  |  Torpedoes: {2}\n", foes, hulks, torpDesc);
                sb.AppendFormat("• Ordnance: {0}{1}{2}\n",
                    MushProtocol.EscapeUnityRichText(beamTxt),
                    MushProtocol.EscapeUnityRichText(railTxt),
                    MushProtocol.EscapeUnityRichText(tubeTxt));
                sb.AppendLine();
            }
            else if (inSimLobby)
            {
                sb.AppendLine("<color=#FFCC66><b>OOC SIMULATOR POD BAY</b></color>");
                sb.AppendLine("• Use the Sim Console (`sim status`, `sim history`) or step into a pod (`board`) to deploy.\n");
            }

            if (_questJournal != null && _questJournal.LatestPanel != null)
            {
                var tracked = _questJournal.GetTrackedActiveQuest();
                if (tracked != null)
                {
                    int done = 0;
                    for (int i = 0; i < tracked.Checkpoints.Count; i++)
                    {
                        if (tracked.Checkpoints[i].Checked) done++;
                    }
                    int stepNo = TacSimQuestJournal.GuidedStepNumber(tracked.Key);
                    string stepTag = stepNo > 0 ? $" <color=#66EEAA>[Step {stepNo}/7]</color>" : string.Empty;
                    bool hasHoldSummary = _questJournal.TryGetQuestHoldReadinessSummary(tracked, out string holdSummary, out bool holdReady);
                    bool recoverRigFirst = hasHoldSummary && holdSummary.StartsWith("[RECOVER RIG FIRST]", StringComparison.Ordinal);
                    string readyTag = recoverRigFirst
                        ? " <color=#FF7766>[RECOVER RIG FIRST]</color>"
                        : ((tracked.ReadyToFinish || tracked.CanFinishNow)
                            ? " <color=#66FFAA>[READY TO TURN IN]</color>"
                            : string.Empty);
                    sb.AppendLine("<color=#FFDD44><b>ACTIVE GUIDED QUEST</b></color>");
                    sb.AppendFormat("• <b>{0}</b>{1} ({2}/{3}){4}\n",
                        MushProtocol.EscapeUnityRichText(tracked.Title),
                        stepTag,
                        done,
                        tracked.Checkpoints.Count,
                        readyTag);
                    if (!string.IsNullOrEmpty(tracked.NextStep))
                        sb.AppendFormat("• Next: {0}\n", MushProtocol.EscapeUnityRichText(tracked.NextStep));
                    if (hasHoldSummary)
                    {
                        string holdHex = holdReady ? "#66FFAA" : (recoverRigFirst ? "#FF7766" : "#FFDD55");
                        sb.AppendFormat("• <color={0}><b>{1}</b></color>\n",
                            holdHex,
                            MushProtocol.EscapeUnityRichText(holdSummary));
                    }
                    if (_questJournal.TryGetQuestPreflightReadinessSummary(tracked, out string pfSummary, out _))
                    {
                        string pfHex = TacSimQuestJournal.PreflightColorHex(pfSummary);
                        sb.AppendFormat("• <color={0}><b>{1}</b></color>\n",
                            pfHex,
                            MushProtocol.EscapeUnityRichText(pfSummary));
                    }
                    sb.AppendFormat("• Completed: {0}  |  Open <b>[J]</b> for full quest journal.\n\n",
                        _questJournal.CompletedQuestCount);
                }
                else if (_questJournal.AvailableQuestCount > 0)
                {
                    var offer = _questJournal.LatestPanel.Available[0];
                    int offerStep = TacSimQuestJournal.GuidedStepNumber(offer.Key);
                    string offerStepTag = offerStep > 0 ? $" <color=#66EEAA>[Step {offerStep}/7]</color>" : string.Empty;
                    sb.AppendLine("<color=#FFDD44><b>ACTIVE GUIDED QUEST</b></color>");
                    sb.AppendFormat("• <color=#FFDD44>[!]</color> <b>{0}</b>{1} — speak with {2} (Completed: {3})\n\n",
                        MushProtocol.EscapeUnityRichText(offer.Title),
                        offerStepTag,
                        MushProtocol.EscapeUnityRichText(offer.GiverName),
                        _questJournal.CompletedQuestCount);
                }
                else if (_questJournal.TryGetNextGuidedOffer(out var nextOffer))
                {
                    sb.AppendLine("<color=#FFDD44><b>NEXT GUIDED STEP</b></color>");
                    sb.AppendFormat("• <color=#FFDD44>[!]</color> <b>Step {0}/7: {1}</b> — visit {2} at <b>{3}</b> ({4})\n",
                        nextOffer.Step,
                        MushProtocol.EscapeUnityRichText(nextOffer.ShortLabel),
                        MushProtocol.EscapeUnityRichText(nextOffer.GiverLabel),
                        MushProtocol.EscapeUnityRichText(nextOffer.GiverRoomName),
                        MushProtocol.EscapeUnityRichText(nextOffer.LocationLabel));
                    string curPort = !string.IsNullOrEmpty(_trade?.ActiveVenue)
                        ? _trade.ActiveVenue
                        : (!string.IsNullOrEmpty(_trade?.AboardDockedPortHint)
                            ? _trade.AboardDockedPortHint
                            : (!string.IsNullOrEmpty(_lastRoomView?.TacSim?.Port)
                                ? _lastRoomView.TacSim.Port
                                : TacSimQuestJournal.InferStationPortFromRoomEntry(_lastRoomView?.Atlas?.Entry)));
                    bool opsSailBlocked = _space != null && (_space.IsHullWrecked || _space.IsDockingActive);
                    if (!opsSailBlocked && !string.IsNullOrEmpty(curPort) &&
                        _questJournal.TryGetNextGuidedOfferDestination(curPort, out var sailDest))
                    {
                        sb.AppendFormat("• <color=#77DDFF>Sail:</color> <b>+ship/plan {0}</b> ({1})\n",
                            MushProtocol.EscapeUnityRichText(sailDest.PortId),
                            MushProtocol.EscapeUnityRichText(sailDest.PortLabel));
                        if (_questJournal.TryGetNextGuidedOfferPreflightSummary(curPort, out string pfSum, out _))
                        {
                            string pfCol = TacSimQuestJournal.PreflightColorHex(pfSum);
                            sb.AppendFormat("• <color={0}><b>{1}</b></color>\n", pfCol, MushProtocol.EscapeUnityRichText(pfSum));
                        }
                    }
                    sb.AppendLine();
                }
                else if (_questJournal.TryGetGuidedTourProgress(out _, out _, out _, out bool allTourDone) && allTourDone)
                {
                    bool aboardOps = _activeStage == TacSimActiveStage.ShipInteriorWalk ||
                        _activeStage == TacSimActiveStage.ShipHelmSeated ||
                        !string.IsNullOrEmpty(_trade?.AboardDockedPortHint);
                    bool ashoreBlocked = aboardOps &&
                        ((_space != null && (_space.IsHullWrecked || _space.IsDockingActive)) ||
                         (_trade != null && _trade.HasActiveVoyage));
                    sb.AppendLine("<color=#66FFAA><b>★ CORRIDOR CAPTAIN (7/7)</b></color>");
                    sb.AppendLine(ashoreBlocked
                        ? "• Guided Corridor Tour Complete — press <b>[J]</b> to review Journal.\n"
                        : "• Guided Corridor Tour Complete — open Jobs Board (<b>+market/jobs</b>) or press <b>[J]</b>.\n");
                }
            }

            sb.AppendLine("<color=#66EEFF><b>ACTIVE WAYFINDER TRAIL</b></color>");
            if (_wayfinder != null && _wayfinder.HasActiveRoute)
            {
                sb.AppendFormat("• Destination: <b>{0}</b> [{1}] — {2:0} m ({3} hop{4} remaining)\n\n",
                    MushProtocol.EscapeUnityRichText(_wayfinder.TargetDisplayName),
                    MushProtocol.EscapeUnityRichText(_wayfinder.TargetDeckLabel),
                    _wayfinder.DistanceMeters,
                    _wayfinder.RemainingHops,
                    _wayfinder.RemainingHops == 1 ? "" : "s");
            }
            else
            {
                sb.AppendLine("• No active 3D wayfinder trail. Use the Deck Directory tab or click any room on the minimap.\n");
            }

            sb.AppendLine("<color=#FFCC66><b>SAILING PLAN &amp; CORRIDOR ORDERS</b></color>");
            if (_trade != null && !string.IsNullOrEmpty(_trade.ShipHullId))
            {
                if (_trade.HasActiveVoyage)
                {
                    string destName = !string.IsNullOrWhiteSpace(_trade.VoyageDestination) ? _trade.VoyageDestination : "Destination";
                    string etaTxt = _trade.FormatCompactVoyageEta();
                    string etaPart = !string.IsNullOrEmpty(etaTxt) ? $" · {MushProtocol.EscapeUnityRichText(etaTxt)}" : string.Empty;
                    string haulPart = _trade.TryEstimateDestinationCargoPayout(destName, out var haulPayout)
                        ? $" · <color=#FFEE88>Hauling {MushProtocol.EscapeUnityRichText(haulPayout.ItemSummary)} (~{haulPayout.EstimatedGrossMinor / 100}cr)</color>"
                        : string.Empty;
                    sb.AppendFormat("• <color=#66EEFF><b>Voyage Under Way → {0}</b></color>{1}{2}\n",
                        MushProtocol.EscapeUnityRichText(destName),
                        etaPart,
                        haulPart);
                }
                else
                {
                    string curPort = !string.IsNullOrEmpty(_trade.ActiveVenue)
                        ? _trade.ActiveVenue
                        : (!string.IsNullOrEmpty(_trade.AboardDockedPortHint)
                            ? _trade.AboardDockedPortHint
                            : (!string.IsNullOrEmpty(_lastRoomView?.TacSim?.Port)
                                ? _lastRoomView.TacSim.Port
                                : TacSimQuestJournal.InferStationPortFromRoomEntry(_lastRoomView?.Atlas?.Entry)));
                    bool aboardPaydayBlocked = (_activeStage == TacSimActiveStage.ShipInteriorWalk ||
                        _activeStage == TacSimActiveStage.ShipHelmSeated ||
                        !string.IsNullOrEmpty(_trade.AboardDockedPortHint)) &&
                        _space != null && (_space.IsHullWrecked || _space.IsDockingActive);
                    if (!aboardPaydayBlocked && !string.IsNullOrEmpty(curPort) &&
                        _trade.TryEstimateDestinationCargoPayout(curPort, out var localSell) &&
                        localSell.EstimatedGrossMinor > 0)
                    {
                        sb.AppendFormat("• <color=#66FFAA><b>Local Cargo Payday:</b></color> Sell {0} (~{1}cr) at Exchange\n",
                            MushProtocol.EscapeUnityRichText(localSell.ItemSummary),
                            localSell.EstimatedGrossMinor / 100);
                    }
                    string destCode = !string.IsNullOrWhiteSpace(_trade.SelectedDestinationPort) ? _trade.SelectedDestinationPort : "stickney";
                    if (_questJournal != null &&
                        _questJournal.TryGetActiveDestinationPort(out var qDest) &&
                        !string.IsNullOrEmpty(qDest.PortId))
                    {
                        destCode = qDest.PortId;
                    }
                    if (!string.IsNullOrEmpty(curPort) &&
                        string.Equals(destCode, curPort, StringComparison.OrdinalIgnoreCase))
                    {
                        destCode = string.Equals(curPort, "stickney", StringComparison.OrdinalIgnoreCase) ? "ceres" : "stickney";
                    }
                    var route = _solarMap?.CurrentFrame?.FindRouteForBodyOrPort(destCode);
                    var passage = route != null ? (route.Loaded ?? route.Empty) : null;
                    if (passage != null && (passage.BurnTonnes > 0.0 || passage.CrewDays > 0.0))
                    {
                        string destLabel = !string.IsNullOrWhiteSpace(route.To)
                            ? route.To
                            : TacSimTradeAndShipState.FormatArrivalPortDisplayName(destCode);
                        int needFuelT = passage.BurnTonnes > 0.0 ? Mathf.CeilToInt((float)passage.BurnTonnes) : 0;
                        int needStoresD = passage.CrewDays > 0.0 ? Mathf.CeilToInt((float)passage.CrewDays) : 0;
                        bool lowFuel = needFuelT > 0 && _trade.TankTonnes < needFuelT;
                        bool lowStores = needStoresD > 0 && _trade.StoresCrewDays < needStoresD;
                        string realEta = passage.TotalSeconds > 0.0
                            ? TacSimTradeAndShipState.FormatRealTransitDuration(passage.TotalSeconds)
                            : string.Empty;
                        string etaPart = passage.TotalSeconds > 0.0
                            ? (!string.IsNullOrEmpty(realEta)
                                ? $" · {realEta} (~{passage.TotalSeconds / 86400.0:0.0}d)"
                                : $" · ~{passage.TotalSeconds / 86400.0:0.0}d")
                            : string.Empty;
                        string cargoPart = _trade.TryEstimateDestinationCargoPayout(destCode, out var cargoPayout)
                            ? $" · <color=#FFEE88>Cargo ~{cargoPayout.EstimatedGrossMinor / 100}cr</color>"
                            : string.Empty;
                        if (lowFuel || lowStores)
                        {
                            var defs = new List<string>(2);
                            if (lowFuel) defs.Add($"Low fuel {_trade.TankTonnes}/{needFuelT}t (+{needFuelT - _trade.TankTonnes}t)");
                            if (lowStores) defs.Add($"Low stores {_trade.StoresCrewDays}/{needStoresD}d (+{needStoresD - _trade.StoresCrewDays}d)");
                            sb.AppendFormat("• <color=#FFBB44><b>Check Supplies → {0}:</b></color> {1}{2}{3}\n",
                                MushProtocol.EscapeUnityRichText(destLabel),
                                string.Join(" · ", defs),
                                etaPart,
                                cargoPart);
                        }
                        else
                        {
                            sb.AppendFormat($"• <color={TacSimQuestJournal.PreflightColorHex(TacSimQuestJournal.PreflightTag(true))}><b>{TacSimQuestJournal.PreflightTag(true)} → {{0}}:</b></color> Empty hull: Fuel {{1}}/{{2}}t · Stores {{3}}/{{4}}d{{5}}{{6}}\n",
                                MushProtocol.EscapeUnityRichText(destLabel),
                                _trade.TankTonnes,
                                needFuelT,
                                _trade.StoresCrewDays,
                                needStoresD,
                                etaPart,
                                cargoPart);
                        }
                    }
                }
            }
            if (_trade != null && _trade.SailingOrderLines.Count > 0)
            {
                int n = Mathf.Min(_trade.SailingOrderLines.Count, 6);
                for (int i = 0; i < n; i++)
                    sb.AppendLine("• " + MushProtocol.EscapeUnityRichText(_trade.SailingOrderLines[i]));
            }
            else
            {
                sb.AppendLine("• No active sailing orders. Open Solar Chart [M] or Sailing Planner to plot a corridor leg.");
            }

            sb.AppendLine("\n<color=#66FFAA><b>TACTICAL &amp; FIELD TELEMETRY</b></color>");
            if (_space != null && (_space.ActiveLock != null || !string.IsNullOrEmpty(_space.SelectedRockId)))
            {
                string lockDesc = _space.ActiveLock != null
                    ? $"Lock: {_space.ActiveLock.Label} ({_space.ActiveLock.RangeM / 1000.0:0.0} km)"
                    : $"Rock {_space.SelectedRockId}";
                sb.AppendLine("• Orbital Helm: " + MushProtocol.EscapeUnityRichText(lockDesc));
            }
            if (_surface != null && _surface.IsExcursionActive)
                sb.AppendFormat("• Surface Excursion: {0} — Rig #{1} ({2}/{3} t hopper, {4}% battery)\n",
                    MushProtocol.EscapeUnityRichText(_surface.ActiveSiteTitle),
                    _surface.AddressedRigSlot,
                    _surface.HopperLoadedTonnes,
                    _surface.HopperCapacityTonnes,
                    _surface.BatteryPct);
            if (!inArena && _arena != null && _arena.IsSpectatorTheaterActive)
                sb.AppendFormat("• Spectator Replay / Observer: Match #{0} active\n", _arena.ActiveSpectatorMatchId);

            _opsSummaryText.text = sb.ToString();
        }

        private static string ClassifyRoomBadge(string entryId, string kind)
        {
            string s = ((entryId ?? string.Empty) + " " + (kind ?? string.Empty)).ToLowerInvariant();
            if (s.Contains("exchange") || s.Contains("market") || s.Contains("chandl")) return "<color=#66FFAA>[TRADE]</color>";
            if (s.Contains("berth") || s.Contains("dock") || s.Contains("airlock")) return "<color=#66CCFF>[BERTH]</color>";
            if (s.Contains("sim")) return "<color=#FF7766>[ARENA]</color>";
            if (s.Contains("yard") || s.Contains("works") || s.Contains("foundry")) return "<color=#FFBB55>[YARD]</color>";
            if (s.Contains("arrival") || s.Contains("customs")) return "<color=#AADDFF>[HUB]</color>";
            return string.Empty;
        }

        private Transform CreateScrollList(Transform parent, string name, Vector2 offMin, Vector2 offMax)
        {
            var vp = CreatePanel(parent, name, Vector2.zero, Vector2.one, offMin, offMax, new Color(0.02f, 0.05f, 0.09f, 0.85f));
            vp.AddComponent<RectMask2D>();
            var scroll = vp.AddComponent<ScrollRect>();

            var content = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            content.transform.SetParent(vp.transform, false);
            var crt = content.GetComponent<RectTransform>();
            crt.anchorMin = new Vector2(0f, 1f);
            crt.anchorMax = new Vector2(1f, 1f);
            crt.pivot = new Vector2(0.5f, 1f);
            crt.offsetMin = Vector2.zero;
            crt.offsetMax = Vector2.zero;

            var vlg = content.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 4f;
            vlg.padding = new RectOffset(6, 6, 6, 6);
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            var csf = content.GetComponent<ContentSizeFitter>();
            csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            scroll.viewport = vp.GetComponent<RectTransform>();
            scroll.content = crt;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 28f;
            return content.transform;
        }

        private GameObject CreatePanel(Transform parent, string name, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, Color bg)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            SetRect(go.GetComponent<RectTransform>(), aMin, aMax, oMin, oMax);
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
            TacSimUiTheme.ApplyButtonChrome(img, btn, bg, tintViaColorBlock: false);
            btn.onClick.AddListener(() => onClick?.Invoke());

            var txt = CreateText(go.transform, label, 11, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 2f), new Vector2(-4f, -2f));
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
