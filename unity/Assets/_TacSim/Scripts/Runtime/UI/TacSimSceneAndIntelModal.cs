using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Arena;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    public enum SceneIntelTab
    {
        RpScene = 0,
        SignalContacts = 1,
        FactionsClocks = 2,
        TerritoryChronicle = 3,
        RecordTickets = 4,
        NpcIntel = 5,
        FieldRigs = 6,
        SiteBuilder = 7
    }

    public sealed class SignalContactLedgerRow
    {
        public string Id = string.Empty;
        public string Gen = string.Empty;
        public string Rev = string.Empty;
        public string State = string.Empty;
        public string Age = string.Empty;
        public string Band = string.Empty;
        public string Source = string.Empty;
    }

    public sealed class ActiveRpSceneState
    {
        public long Id;
        public string Title = string.Empty;
        public string Kind = string.Empty;
        public string Mode = string.Empty;
        public string Status = string.Empty;
        public int Round;
        public int Turn;
        public MushObjRef CurrentActor;
        public MushObjRef Facilitator;
        public MushObjRef Anchor;
        public readonly List<MushObjRef> Participants = new List<MushObjRef>();
        public readonly List<MushObjRef> Observers = new List<MushObjRef>();
        public bool HasFullKeyframe;
    }

    /// <summary>
    /// Live RP Scene Tracker Banner &amp; `[L]` 4-Tab World Affairs, RP Scene &amp; Signal Intel Desk:
    /// - Tab 0 (`RP SCENE`): consumes live `scenes` panel &amp; `RoomView.ambient["scene"]`, tracks turn order,
    ///   highlights when it is the local pilot's turn, and dispatches verified `+timestop` / `+scene` / `+recap` verbs.
    /// - Tab 1 (`SIGNAL CONTACTS`): consumes live `tactics.contacts` propagation ledger (or Arena tactical intel).
    /// - Tab 2 (`FACTIONS &amp; CLOCKS`): Wave O visual faction standing gauges, clickable dossier + standing receipts,
    ///   and segmented progress clock pip cards (`+factions`, `+standing`, `+clocks`).
    /// - Tab 3 (`TERRITORY &amp; CHRONICLE`): Wave O Isidis Concession operation brief with tank farm progress meter,
    ///   1-click Accept Haul/Escort buttons, corridor territory control cards, and paginated Corridor Chronicle.
    /// </summary>
    public sealed class TacSimSceneAndIntelModal : MonoBehaviour
    {
        public event Action<string> OnCommandRequested;
        public event Action OnRefreshScenesRequested;
        public event Action OnRefreshContactsRequested;
        public event Action<string> OnLocalPlayerTurnStarted; // scene title

        private const int TabCount = 8;
        private const int MaxVisibleContactRows = 8;
        private const int MaxVisibleFactionRows = 8;
        private const int MaxVisibleClockRows = 6;
        private const int MaxClockPips = 12;
        private const int MaxVisibleTerritoryRows = 7;
        private const int MaxVisibleOpWorkButtons = 2;
        private const int MaxVisibleTicketRows = 4;

        private sealed class PooledTicketRow
        {
            public GameObject Root;
            public Image Background;
            public Button Button;
            public Text Label;
            public string TicketId;
        }

        private sealed class PooledContactRow
        {
            public GameObject Root;
            public Image Background;
            public Button Button;
            public Text Label;
            public string ContactId;
        }

        private sealed class PooledFactionRow
        {
            public GameObject Root;
            public Image Background;
            public Button Button;
            public Text Label;
            public RectTransform MeterFill;
            public Image MeterFillImage;
            public string FactionName;
        }

        private sealed class PooledClockRow
        {
            public GameObject Root;
            public Image Background;
            public Text Label;
            public readonly Image[] Pips = new Image[MaxClockPips];
        }

        private sealed class PooledTerritoryRow
        {
            public GameObject Root;
            public Image Background;
            public Text Label;
        }

        private sealed class PooledOpWorkButton
        {
            public GameObject Root;
            public Button Button;
            public Text Label;
            public OperationWorkOffer BoundOffer;
        }

        private Font _font;
        private GameObject _sceneBannerRoot;
        private Image _sceneBannerBg;
        private Text _sceneBannerText;

        private GameObject _modalRoot;
        private readonly Image[] _tabImages = new Image[TabCount];
        private readonly GameObject[] _tabBodies = new GameObject[TabCount];

        // Tab 0: RP Scene
        private Text _sceneTitleText;
        private Text _sceneMetaText;
        private Text _sceneRosterText;
        private Button _nextTurnBtn;
        private Button _pauseResumeBtn;
        private Text _pauseResumeLabel;
        private Button _leaveBtn;
        private Button _endBtn;

        // Tab 1: Signal Contacts (IC `tactics.contacts` OR live Arena Signal & Detachment Briefing)
        private Text _contactsHeaderText;
        private Text _contactDetailText;
        private Text _contactsEmptyText;
        private Button _arenaMindCardBtn;
        private Button _ordersOrScanBtn;
        private Text _ordersOrScanBtnLabel;
        private Button _refreshOrEmconBtn;
        private Text _refreshOrEmconBtnLabel;
        private readonly List<PooledContactRow> _contactRowPool = new List<PooledContactRow>(MaxVisibleContactRows);
        private readonly List<SignalContactLedgerRow> _contacts = new List<SignalContactLedgerRow>(32);
        private readonly List<ArenaContactState> _arenaSortedContacts = new List<ArenaContactState>(24);
        private bool _contactsTruncated;
        private string _selectedContactId = string.Empty;
        private readonly List<string> _contactInspectLines = new List<string>(12);
        private bool _capturingContactInspect;
        private float _contactInspectExpiresAt;

        // Tab 2: Factions & Clocks (Wave O)
        private readonly TacSimWorldAffairsState _worldAffairs = new TacSimWorldAffairsState();
        private Text _factionsHeaderText;
        private Text _factionsEmptyText;
        private Text _clocksEmptyText;
        private Text _factionDossierText;
        private readonly List<PooledFactionRow> _factionRowPool = new List<PooledFactionRow>(MaxVisibleFactionRows);
        private readonly List<PooledClockRow> _clockRowPool = new List<PooledClockRow>(MaxVisibleClockRows);

        // Tab 3: Territory, Operation & Chronicle (Wave O)
        private Text _operationSummaryText;
        private GameObject _tankFarmMeterRoot;
        private RectTransform _tankFarmFill;
        private Text _tankFarmLabel;
        private readonly List<PooledOpWorkButton> _opWorkPool = new List<PooledOpWorkButton>(MaxVisibleOpWorkButtons);
        private readonly List<PooledTerritoryRow> _territoryRowPool = new List<PooledTerritoryRow>(MaxVisibleTerritoryRows);
        private Text _territoryEmptyText;
        private Text _chronicleHeaderText;
        private Text _chronicleBodyText;
        private Button _chronicleNewerBtn;

        // Tab 4: Wave R Legal Record, Class III End-User Registry & Support Tickets
        private readonly TacSimComplianceAndTicketsState _compliance = new TacSimComplianceAndTicketsState();
        private Text _recordSummaryText;
        private Button _payFirstFineBtn;
        private Text _payFirstFineBtnLabel;
        private string _firstUnpaidFineId = string.Empty;
        private Text _endUserSummaryText;
        private Button _endUserActionBtn;
        private Text _endUserActionBtnLabel;
        private InputField _reqTitleInput;
        private InputField _reqBodyInput;
        private Text _ticketsEmptyText;
        private readonly List<PooledTicketRow> _ticketRowPool = new List<PooledTicketRow>(MaxVisibleTicketRows);
        private Text _ticketDetailText;
        private InputField _ticketReplyInput;

        // Tab 5: Wave T Informant Intel Log & Private NPC Relationship/Lore (+intel, +npc/*)
        private readonly TacSimSceneAndNpcIntelState _sceneNpcIntel = new TacSimSceneAndNpcIntelState();
        private InputField _intelFilterInput;
        private Text _intelLogText;
        private Button _clearIntelBtn;
        private InputField _npcTargetInput;
        private Text _npcRelationshipText;
        private InputField _npcLoreTopicInput;
        private Text _npcLoreText;

        // Tab 6: Wave V Tactical Ground Field ROE & Dray-P Terrain Rig Bay (+field, +tv)
        private readonly TacSimFieldAndRigsState _fieldRigs = new TacSimFieldAndRigsState();
        private Text _fieldSummaryText;
        private Button _fieldVoidBtn;
        private string _selectedBearing = "n";
        private string _selectedPartyLetter = "B";
        private int _selectedRigSlot = 1;
        private Text _fieldSelectionText;
        private Text _rigsSummaryText;
        private Button _rigSignLeaseBtn;
        private Button _rigConfirmReturnBtn;
        private Button _rigQuietBtn;
        private Text _rigQuietBtnLabel;
        private Button _rigSlotCycleBtn;
        private Text _rigSlotCycleBtnLabel;
        private Text _rigBoardBtnLabel;
        private Text _rigLeaveBtnLabel;
        private Text _rigReturnBtnLabel;
        private Button _rigBayOutBtn;

        private const float AutoRefreshCooldownSeconds = 2.5f;
        private readonly float[] _lastAutoRefreshAt = { -100f, -100f, -100f, -100f, -100f, -100f, -100f, -100f };

        // Tab 7: Wave W Worldgen Site Builder (+build/*)
        private readonly TacSimWorldgenBuilderState _siteBuilder = new TacSimWorldgenBuilderState();
        private InputField _buildKindInput;
        private InputField _buildProseInput;
        private Text _buildListText;
        private Text _buildDetailText;
        private InputField _buildAnswerInput;
        private string _buildAnswerFor = string.Empty;
        private Button _buildGoBtn;
        private Button _buildWithdrawBtn;

        private OocArenaController _arena;
        private TacSimActiveStage _activeStage = TacSimActiveStage.StationWalk;
        private float _nextArenaIntelRefreshAt;

        private ActiveRpSceneState _scene;
        private string _localCharId = string.Empty;
        private string _localCharName = string.Empty;
        private string _activeHullId = string.Empty;
        private long _lastTurnAlertKey = -1;
        private bool _bannerHiddenByStageOrPreset;

        public bool IsOpen => _modalRoot != null && _modalRoot.activeSelf;
        public bool IsSceneBannerVisible => _sceneBannerRoot != null && _sceneBannerRoot.activeSelf;
        public bool IsArenaSignalModeActive => _activeStage == TacSimActiveStage.SimulatorArena && _arena != null && _arena.IsArenaActive;
        public SceneIntelTab ActiveTab { get; private set; } = SceneIntelTab.RpScene;
        public ActiveRpSceneState ActiveScene => _scene;
        public WorldAffairsSnapshot WorldAffairs => _worldAffairs.Snapshot;
        public ComplianceAndTicketsSnapshot ComplianceState => _compliance.Snapshot;
        public SceneAndNpcIntelSnapshot SceneNpcIntelState => _sceneNpcIntel.Snapshot;
        public FieldAndRigsSnapshot FieldRigsState => _fieldRigs.Snapshot;
        public void NoteRigsAsked(string command) => _fieldRigs.Asked(command);
        public WorldgenBuilderSnapshot SiteBuilderState => _siteBuilder.Snapshot;
        public string BuildDetailSnapshot => _buildDetailText != null ? _buildDetailText.text : string.Empty;
        public bool TriggerBuildGoForTests()
        {
            if (_siteBuilder.Snapshot.Selected == null) return false;
            string cmd = TacSimWorldgenBuilderState.BuildGoCommand(_siteBuilder.Snapshot.Selected.Id);
            if (string.IsNullOrEmpty(cmd)) return false;
            OnCommandRequested?.Invoke(cmd);
            return true;
        }
        public string FieldSummarySnapshot => _fieldSummaryText != null ? _fieldSummaryText.text : string.Empty;
        public string RigsSummarySnapshot => _rigsSummaryText != null ? _rigsSummaryText.text : string.Empty;
        public bool TriggerFieldVoidForTests()
        {
            OnCommandRequested?.Invoke(TacSimFieldAndRigsState.BuildFieldVoidCommand());
            return true;
        }
        public string IntelLogSnapshot => _intelLogText != null ? _intelLogText.text : string.Empty;
        public string NpcRelationshipSnapshot => _npcRelationshipText != null ? _npcRelationshipText.text : string.Empty;
        public string NpcLoreSnapshot => _npcLoreText != null ? _npcLoreText.text : string.Empty;
        public bool QueryNpcRelationshipForTests(string npcName)
        {
            string cmd = TacSimSceneAndNpcIntelState.BuildNpcRelationshipCommand(npcName);
            if (string.IsNullOrEmpty(cmd)) return false;
            _sceneNpcIntel.PrepareRelationshipQuery(npcName);
            OnCommandRequested?.Invoke(cmd);
            return true;
        }
        public bool QueryNpcLoreForTests(string npcName, string topic)
        {
            string cmd = TacSimSceneAndNpcIntelState.BuildNpcLoreCommand(npcName, topic);
            if (string.IsNullOrEmpty(cmd)) return false;
            _sceneNpcIntel.PrepareLoreQuery(npcName, topic);
            OnCommandRequested?.Invoke(cmd);
            return true;
        }
        public string RecordSummarySnapshot => _recordSummaryText != null ? _recordSummaryText.text : string.Empty;
        public string EndUserSummarySnapshot => _endUserSummaryText != null ? _endUserSummaryText.text : string.Empty;
        public string TicketDetailSnapshot => _ticketDetailText != null ? _ticketDetailText.text : string.Empty;
        public int VisibleTicketRowCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _ticketRowPool.Count; i++)
                    if (_ticketRowPool[i].Root != null && _ticketRowPool[i].Root.activeSelf) n++;
                return n;
            }
        }
        public bool ClickTicketRowForTests(int index)
        {
            if (index < 0 || index >= _ticketRowPool.Count || _ticketRowPool[index].Root == null || !_ticketRowPool[index].Root.activeSelf)
                return false;
            string cmd = TacSimComplianceAndTicketsState.BuildTicketReadCommand(_ticketRowPool[index].TicketId);
            if (string.IsNullOrEmpty(cmd)) return false;
            OnCommandRequested?.Invoke(cmd);
            return true;
        }
        /// <summary>Review T-15: Invokes the live `_payFirstFineBtn.onClick` handler (enforcing B-28 2-click confirm).</summary>
        public bool ClickPayFirstFineForTests()
        {
            if (_payFirstFineBtn == null || !_payFirstFineBtn.gameObject.activeSelf || !_payFirstFineBtn.interactable)
                return false;
            _payFirstFineBtn.onClick.Invoke();
            return true;
        }
        public void ClickEndUserActionForTests() => HandleEndUserActionClicked();
        public int SignalContactCount => IsArenaSignalModeActive ? (_arena.State != null ? _arena.State.Contacts.Count : 0) : _contacts.Count;
        public string ContactsHeaderSnapshot => _contactsHeaderText != null ? _contactsHeaderText.text : string.Empty;
        public string ContactDetailSnapshot => _contactDetailText != null ? _contactDetailText.text : string.Empty;
        public bool IsIntelPrimaryActionInteractable => _ordersOrScanBtn != null && _ordersOrScanBtn.interactable;
        public bool IsIntelSecondaryActionInteractable => _refreshOrEmconBtn != null && _refreshOrEmconBtn.interactable;
        public string FactionDossierSnapshot => _factionDossierText != null ? _factionDossierText.text : string.Empty;
        public string OperationSummarySnapshot => _operationSummaryText != null ? _operationSummaryText.text : string.Empty;
        public string ChronicleSnapshot => _chronicleBodyText != null ? _chronicleBodyText.text : string.Empty;

        public int VisibleFactionRowCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _factionRowPool.Count; i++)
                    if (_factionRowPool[i].Root != null && _factionRowPool[i].Root.activeSelf) n++;
                return n;
            }
        }

        public int VisibleClockRowCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _clockRowPool.Count; i++)
                    if (_clockRowPool[i].Root != null && _clockRowPool[i].Root.activeSelf) n++;
                return n;
            }
        }

        public int VisibleTerritoryRowCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _territoryRowPool.Count; i++)
                    if (_territoryRowPool[i].Root != null && _territoryRowPool[i].Root.activeSelf) n++;
                return n;
            }
        }

        public int VisibleOpWorkButtonCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _opWorkPool.Count; i++)
                    if (_opWorkPool[i].Root != null && _opWorkPool[i].Root.activeSelf) n++;
                return n;
            }
        }

        public bool ClickFactionRowForTests(int index)
        {
            if (index < 0 || index >= _factionRowPool.Count || _factionRowPool[index].Root == null || !_factionRowPool[index].Root.activeSelf)
                return false;
            InspectFactionByName(_factionRowPool[index].FactionName);
            return true;
        }

        public bool ClickOpWorkButtonForTests(int index)
        {
            if (index < 0 || index >= _opWorkPool.Count || _opWorkPool[index].Root == null || !_opWorkPool[index].Root.activeSelf)
                return false;
            AcceptOperationWork(_opWorkPool[index]);
            return true;
        }

        public string GetContactRowSnapshotForTests(int index)
        {
            if (index < 0 || index >= _contactRowPool.Count || _contactRowPool[index].Root == null || !_contactRowPool[index].Root.activeSelf)
                return string.Empty;
            return _contactRowPool[index].Label != null ? (_contactRowPool[index].Label.text ?? string.Empty) : string.Empty;
        }

        public bool ClickContactRowForTests(int index)
        {
            if (index < 0 || index >= _contactRowPool.Count || _contactRowPool[index].Root == null || !_contactRowPool[index].Root.activeSelf)
                return false;
            HandleContactRowClicked(_contactRowPool[index].ContactId);
            return true;
        }

        public void ClickPrimaryIntelActionForTests() => HandlePrimaryIntelAction();
        public void ClickSecondaryIntelActionForTests() => HandleSecondaryIntelAction();
        public void ClickArenaMindCardForTests()
        {
            if (IsArenaSignalModeActive)
                OnCommandRequested?.Invoke("mind");
        }

        public int VisibleContactRowCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _contactRowPool.Count; i++)
                {
                    if (_contactRowPool[i].Root != null && _contactRowPool[i].Root.activeSelf) n++;
                }
                return n;
            }
        }

        public bool IsLocalPlayersTurn
        {
            get
            {
                if (_scene?.CurrentActor == null) return false;
                if (!string.IsNullOrEmpty(_localCharId) &&
                    string.Equals(_scene.CurrentActor.Id, _localCharId, StringComparison.OrdinalIgnoreCase))
                    return true;
                return !string.IsNullOrEmpty(_localCharName) &&
                       string.Equals(_scene.CurrentActor.Name, _localCharName, StringComparison.OrdinalIgnoreCase);
            }
        }

        public void BindArena(OocArenaController arena)
        {
            _arena = arena;
            RefreshContactsUi();
        }

        public void SetActiveStage(TacSimActiveStage stage)
        {
            if (_activeStage == stage) return;
            _activeStage = stage;
            RefreshContactsUi();
        }

        public void SetLocalCharacter(string id, string name)
        {
            _localCharId = id ?? string.Empty;
            _localCharName = name ?? string.Empty;
            RefreshSceneUi();
        }

        public void SetActiveHullId(string hullId)
        {
            _activeHullId = hullId ?? string.Empty;
        }

        public void BuildUi(Transform gameplayHudRoot, Font sharedFont)
        {
            _font = sharedFont != null ? sharedFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _contactRowPool.Clear();
            _factionRowPool.Clear();
            _clockRowPool.Clear();
            _territoryRowPool.Clear();
            _opWorkPool.Clear();
            _ticketRowPool.Clear();
            if (gameplayHudRoot == null) return;

            // 1. Live Floating RP Scene Banner (top-center beneath TopStrip; hidden when no scene active or during Arena/Cinematic)
            _sceneBannerRoot = CreatePanel(
                gameplayHudRoot,
                "ActiveRpSceneBanner",
                new Vector2(0.5f, 1f),
                new Vector2(0.5f, 1f),
                new Vector2(-310f, -104f),
                new Vector2(310f, -70f),
                new Color(0.05f, 0.11f, 0.18f, 0.93f));
            _sceneBannerBg = _sceneBannerRoot.GetComponent<Image>();

            _sceneBannerText = CreateText(_sceneBannerRoot.transform, "RP SCENE ACTIVE", 12, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
            _sceneBannerText.supportRichText = true;
            SetRect(_sceneBannerText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(12f, 2f), new Vector2(-102f, -2f));

            var openBtn = CreateButton(_sceneBannerRoot.transform, "SCENE [L]", new Color(0.16f, 0.42f, 0.56f), () =>
            {
                SelectTab(SceneIntelTab.RpScene);
                SetOpen(true);
            });
            SetRect(openBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-96f, 4f), new Vector2(-6f, -4f));
            _sceneBannerRoot.SetActive(false);

            // 2. `[L]` World Affairs, RP Scene & Signal Intel Desk
            _modalRoot = CreatePanel(
                gameplayHudRoot,
                "SceneAndSignalIntelModal",
                new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f),
                new Vector2(-470f, -305f),
                new Vector2(470f, 305f),
                new Color(0.03f, 0.06f, 0.11f, 0.985f));

            CreatePanel(_modalRoot.transform, "TopAccent", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -3f), Vector2.zero, new Color(0.36f, 0.92f, 0.78f, 0.95f));

            var hdr = CreateText(_modalRoot.transform, "WORLD AFFAIRS, RP SCENE & SIGNAL INTEL [L]", 17, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.48f, 0.94f, 0.88f));
            SetRect(hdr.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(18f, -42f), new Vector2(-128f, -8f));

            var closeBtn = CreateButton(_modalRoot.transform, "CLOSE [ESC]", new Color(0.45f, 0.16f, 0.18f), () => SetOpen(false));
            SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-118f, -40f), new Vector2(-14f, -10f));

            // 4-Tab Strip
            var tabStrip = CreatePanel(_modalRoot.transform, "SceneIntelTabs", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(18f, -78f), new Vector2(-18f, -46f), Color.clear);
            var tHlg = tabStrip.AddComponent<HorizontalLayoutGroup>();
            tHlg.spacing = 6f; tHlg.childControlWidth = true; tHlg.childControlHeight = true; tHlg.childForceExpandWidth = true;

            var t0 = CreateButton(tabStrip.transform, "RP SCENE", new Color(0.14f, 0.30f, 0.42f), () => SelectTab(SceneIntelTab.RpScene));
            var t1 = CreateButton(tabStrip.transform, "CONTACTS", new Color(0.14f, 0.30f, 0.42f), () => SelectTab(SceneIntelTab.SignalContacts));
            var t2 = CreateButton(tabStrip.transform, "FACTIONS", new Color(0.14f, 0.30f, 0.42f), () => SelectTab(SceneIntelTab.FactionsClocks));
            var t3 = CreateButton(tabStrip.transform, "CHRONICLE", new Color(0.14f, 0.30f, 0.42f), () => SelectTab(SceneIntelTab.TerritoryChronicle));
            var t4 = CreateButton(tabStrip.transform, "RECORD", new Color(0.14f, 0.30f, 0.42f), () => SelectTab(SceneIntelTab.RecordTickets));
            var t5 = CreateButton(tabStrip.transform, "INTEL & NPC", new Color(0.14f, 0.30f, 0.42f), () => SelectTab(SceneIntelTab.NpcIntel));
            var t6 = CreateButton(tabStrip.transform, "FIELD & RIGS", new Color(0.14f, 0.30f, 0.42f), () => SelectTab(SceneIntelTab.FieldRigs));
            var t7 = CreateButton(tabStrip.transform, "BUILD", new Color(0.14f, 0.30f, 0.42f), () => SelectTab(SceneIntelTab.SiteBuilder));
            _tabImages[0] = t0.GetComponent<Image>();
            _tabImages[1] = t1.GetComponent<Image>();
            _tabImages[2] = t2.GetComponent<Image>();
            _tabImages[3] = t3.GetComponent<Image>();
            _tabImages[4] = t4.GetComponent<Image>();
            _tabImages[5] = t5.GetComponent<Image>();
            _tabImages[6] = t6.GetComponent<Image>();
            _tabImages[7] = t7.GetComponent<Image>();

            string[] bodyNames = { "RpSceneTabBody", "SignalContactsTabBody", "FactionsClocksTabBody", "TerritoryChronicleTabBody", "RecordTicketsTabBody", "NpcIntelTabBody", "FieldRigsTabBody", "SiteBuilderTabBody" };
            for (int i = 0; i < TabCount; i++)
            {
                _tabBodies[i] = CreatePanel(_modalRoot.transform, bodyNames[i], new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(18f, 14f), new Vector2(-18f, -86f), Color.clear);
            }

            BuildRpSceneTab(_tabBodies[0].transform);
            BuildSignalContactsTab(_tabBodies[1].transform);
            BuildFactionsClocksTab(_tabBodies[2].transform);
            BuildTerritoryChronicleTab(_tabBodies[3].transform);
            BuildRecordTicketsTab(_tabBodies[4].transform);
            BuildNpcIntelTab(_tabBodies[5].transform);
            BuildFieldRigsTab(_tabBodies[6].transform);
            BuildSiteBuilderTab(_tabBodies[7].transform);

            SelectTab(SceneIntelTab.RpScene);
            _modalRoot.SetActive(false);
        }

        private Button _fieldOpenFireBtn;
        private Button _fieldMarkHostileBtn;
        private readonly List<Button> _partyMarkBtns = new List<Button>();
        /// <summary>The second press of every button in this window that spends or ends something.</summary>
        private readonly TacSimSecondPress _twice = new TacSimSecondPress();

        public Button PayFirstFineButtonForTests => _payFirstFineBtn;
        public Button LeaveSceneButtonForTests => _leaveBtn;
        public Button EndSceneButtonForTests => _endBtn;
        public Button FieldOpenFireButtonForTests => _fieldOpenFireBtn;
        public Button FieldMarkHostileButtonForTests => _fieldMarkHostileBtn;
        public TacSimComplianceAndTicketsState ComplianceStateForTests => _compliance;
        public TacSimFieldAndRigsState FieldRigsStateForTests => _fieldRigs;

        private void BuildRpSceneTab(Transform body)
        {
            var infoCard = CreatePanel(body, "SceneSummaryCard", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -74f), Vector2.zero, new Color(0.05f, 0.10f, 0.16f, 0.94f));
            _sceneTitleText = CreateText(infoCard.transform, "NO ACTIVE RP SCENE IN THIS ROOM", 15, FontStyle.Bold, TextAnchor.UpperLeft, new Color(0.90f, 0.96f, 1f));
            _sceneTitleText.supportRichText = true;
            SetRect(_sceneTitleText.rectTransform, new Vector2(0f, 0.48f), new Vector2(1f, 1f), new Vector2(12f, 2f), new Vector2(-12f, -6f));

            _sceneMetaText = CreateText(infoCard.transform, "Click START TIMESTOP to freeze the room into a structured turn-based scene.", 12, FontStyle.Normal, TextAnchor.LowerLeft, new Color(0.72f, 0.86f, 0.94f));
            _sceneMetaText.supportRichText = true;
            SetRect(_sceneMetaText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0.48f), new Vector2(12f, 6f), new Vector2(-12f, -2f));

            var rosterCard = CreatePanel(body, "SceneRosterCard", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0f, 94f), new Vector2(0f, -82f), new Color(0.02f, 0.05f, 0.09f, 0.92f));
            _sceneRosterText = CreateText(rosterCard.transform, "No participants currently in initiative order.", 13, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.92f, 0.98f));
            _sceneRosterText.supportRichText = true;
            _sceneRosterText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_sceneRosterText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 8f), new Vector2(-12f, -8f));

            // Row 1: Turn / Lifecycle Actions (clean non-CLI labels)
            var row1 = CreatePanel(body, "SceneActionRow1", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 48f), new Vector2(0f, 86f), Color.clear);
            var h1 = row1.AddComponent<HorizontalLayoutGroup>();
            h1.spacing = 6f; h1.childControlWidth = true; h1.childControlHeight = true; h1.childForceExpandWidth = true;

            CreateButton(row1.transform, "START TIMESTOP", new Color(0.14f, 0.48f, 0.40f), () => OnCommandRequested?.Invoke("+timestop"));
            _nextTurnBtn = CreateButton(row1.transform, "NEXT TURN", new Color(0.16f, 0.42f, 0.56f), () => OnCommandRequested?.Invoke("+timestop/next"));
            _pauseResumeBtn = CreateButton(row1.transform, "PAUSE", new Color(0.46f, 0.34f, 0.14f), () =>
            {
                bool paused = _scene != null && string.Equals(_scene.Status, "paused", StringComparison.OrdinalIgnoreCase);
                OnCommandRequested?.Invoke(paused ? "+timestop/resume" : "+timestop/pause");
            });
            _pauseResumeLabel = _pauseResumeBtn.GetComponentInChildren<Text>();
            CreateButton(row1.transform, "REWIND", new Color(0.32f, 0.26f, 0.46f), () => OnCommandRequested?.Invoke("+timestop/rewind"));

            // Row 2: Logs, Recap & Exit
            var row2 = CreatePanel(body, "SceneActionRow2", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 4f), new Vector2(0f, 42f), Color.clear);
            var h2 = row2.AddComponent<HorizontalLayoutGroup>();
            h2.spacing = 6f; h2.childControlWidth = true; h2.childControlHeight = true; h2.childForceExpandWidth = true;

            CreateButton(row2.transform, "REFRESH SCENE", new Color(0.14f, 0.30f, 0.44f), () =>
            {
                OnRefreshScenesRequested?.Invoke();
                OnCommandRequested?.Invoke("+scene");
            });
            CreateButton(row2.transform, "TIMELINE", new Color(0.16f, 0.34f, 0.46f), () => OnCommandRequested?.Invoke("+timestop/log"));
            CreateButton(row2.transform, "RECAP", new Color(0.18f, 0.36f, 0.42f), () => OnCommandRequested?.Invoke("+recap"));
            _leaveBtn = CreateButton(row2.transform, "LEAVE SCENE", new Color(0.44f, 0.26f, 0.18f), () =>
            {
                if (!_twice.Press("+timestop/leave", _scene?.Title ?? string.Empty, _leaveBtn, "LEAVE SCENE", "CONFIRM LEAVE"))
                    return;
                OnCommandRequested?.Invoke("+timestop/leave");
            });
            _endBtn = CreateButton(row2.transform, "END SCENE", new Color(0.52f, 0.18f, 0.20f), () =>
            {
                if (!_twice.Press("+timestop/end", _scene?.Title ?? string.Empty, _endBtn, "END SCENE", "CONFIRM END"))
                    return;
                OnCommandRequested?.Invoke("+timestop/end");
            });
        }

        private void BuildSignalContactsTab(Transform body)
        {
            var topBar = CreatePanel(body, "ContactsTopBar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -34f), Vector2.zero, new Color(0.05f, 0.10f, 0.16f, 0.94f));
            _contactsHeaderText = CreateText(topBar.transform, "SIGNAL PROPAGATION CONTACTS: 0  (CLICK ROW TO INSPECT)", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.55f, 0.92f, 1f));
            SetRect(_contactsHeaderText.rectTransform, new Vector2(0f, 0f), new Vector2(0.56f, 1f), new Vector2(10f, 0f), Vector2.zero);

            _arenaMindCardBtn = CreateButton(topBar.transform, "MIND CARD", new Color(0.24f, 0.28f, 0.50f), () =>
            {
                if (IsArenaSignalModeActive)
                    OnCommandRequested?.Invoke("mind");
            });
            SetRect(_arenaMindCardBtn.GetComponent<RectTransform>(), new Vector2(0.57f, 0f), new Vector2(0.69f, 1f), new Vector2(2f, 3f), new Vector2(-2f, -3f));
            _arenaMindCardBtn.gameObject.SetActive(false);

            _ordersOrScanBtn = CreateButton(topBar.transform, "ORDERS", new Color(0.16f, 0.34f, 0.46f), HandlePrimaryIntelAction);
            _ordersOrScanBtnLabel = _ordersOrScanBtn.GetComponentInChildren<Text>();
            SetRect(_ordersOrScanBtn.GetComponent<RectTransform>(), new Vector2(0.70f, 0f), new Vector2(0.84f, 1f), new Vector2(2f, 3f), new Vector2(-2f, -3f));

            _refreshOrEmconBtn = CreateButton(topBar.transform, "REFRESH", new Color(0.14f, 0.44f, 0.40f), HandleSecondaryIntelAction);
            _refreshOrEmconBtnLabel = _refreshOrEmconBtn.GetComponentInChildren<Text>();
            SetRect(_refreshOrEmconBtn.GetComponent<RectTransform>(), new Vector2(0.85f, 0f), new Vector2(1f, 1f), new Vector2(2f, 3f), new Vector2(-6f, -3f));

            var listBox = CreatePanel(body, "ContactsLedgerBox", new Vector2(0f, 0.30f), new Vector2(1f, 1f), new Vector2(0f, 6f), new Vector2(0f, -40f), new Color(0.02f, 0.05f, 0.09f, 0.90f));
            var vlg = listBox.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 4f;
            vlg.padding = new RectOffset(6, 6, 6, 6);
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            for (int i = 0; i < MaxVisibleContactRows; i++)
            {
                var row = new PooledContactRow();
                var btn = CreateButton(listBox.transform, string.Empty, new Color(0.08f, 0.15f, 0.22f, 0.94f), () =>
                {
                    HandleContactRowClicked(row.ContactId);
                });
                btn.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 28f);
                var lbl = btn.GetComponentInChildren<Text>();
                if (lbl != null)
                {
                    lbl.fontSize = 11;
                    lbl.alignment = TextAnchor.MiddleLeft;
                    lbl.supportRichText = true;
                    SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-10f, 0f));
                }
                row.Root = btn.gameObject;
                row.Button = btn;
                row.Background = btn.GetComponent<Image>();
                row.Label = lbl;
                row.Root.SetActive(false);
                _contactRowPool.Add(row);
            }

            _contactsEmptyText = CreateText(listBox.transform, "No propagation contacts currently held by your platform sensors.", 12, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.62f, 0.74f, 0.84f));
            _contactsEmptyText.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 28f);

            var detailBox = CreatePanel(body, "ContactDetailBox", new Vector2(0f, 0f), new Vector2(1f, 0.29f), new Vector2(0f, 4f), new Vector2(0f, -2f), new Color(0.04f, 0.08f, 0.13f, 0.94f));
            _contactDetailText = CreateText(detailBox.transform, "Select a contact row above to inspect its full light-delay sensor provenance.", 12, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.84f, 0.92f, 0.98f));
            _contactDetailText.supportRichText = true;
            _contactDetailText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_contactDetailText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 6f), new Vector2(-10f, -6f));
        }

        private void BuildFactionsClocksTab(Transform body)
        {
            var topBar = CreatePanel(body, "FactionsTopBar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -34f), Vector2.zero, new Color(0.05f, 0.10f, 0.16f, 0.94f));
            _factionsHeaderText = CreateText(topBar.transform, "CORRIDOR FACTIONS, STANDING & PROGRESS CLOCKS  (CLICK FACTION FOR DOSSIER)", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.55f, 0.92f, 1f));
            SetRect(_factionsHeaderText.rectTransform, new Vector2(0f, 0f), new Vector2(0.82f, 1f), new Vector2(10f, 0f), Vector2.zero);

            var refreshBtn = CreateButton(topBar.transform, "REFRESH", new Color(0.14f, 0.44f, 0.40f), RequestFactionsAndClocksRefresh);
            SetRect(refreshBtn.GetComponent<RectTransform>(), new Vector2(0.84f, 0f), new Vector2(1f, 1f), new Vector2(4f, 3f), new Vector2(-6f, -3f));

            // Left pane: Factions & Reputation Standing Meters
            var leftPane = CreatePanel(body, "FactionsListPane", new Vector2(0f, 0f), new Vector2(0.49f, 1f), new Vector2(0f, 4f), new Vector2(-4f, -40f), new Color(0.02f, 0.05f, 0.09f, 0.90f));
            var leftTitle = CreateText(leftPane.transform, "FACTIONS & REPUTATION STANDING", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.48f, 0.88f, 0.94f));
            SetRect(leftTitle.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -24f), new Vector2(-8f, -4f));

            var facList = CreatePanel(leftPane.transform, "FactionsListBody", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(6f, 6f), new Vector2(-6f, -26f), Color.clear);
            var fvlg = facList.AddComponent<VerticalLayoutGroup>();
            fvlg.spacing = 5f;
            fvlg.childControlWidth = true;
            fvlg.childControlHeight = false;
            fvlg.childForceExpandWidth = true;
            fvlg.childForceExpandHeight = false;

            for (int i = 0; i < MaxVisibleFactionRows; i++)
            {
                var row = new PooledFactionRow();
                var btn = CreateButton(facList.transform, string.Empty, new Color(0.07f, 0.14f, 0.22f, 0.94f), () =>
                {
                    InspectFactionByName(row.FactionName);
                });
                btn.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 44f);
                var lbl = btn.GetComponentInChildren<Text>();
                if (lbl != null)
                {
                    lbl.fontSize = 11;
                    lbl.alignment = TextAnchor.UpperLeft;
                    lbl.supportRichText = true;
                    SetRect(lbl.rectTransform, new Vector2(0f, 0.34f), Vector2.one, new Vector2(9f, 0f), new Vector2(-9f, -4f));
                }

                var track = CreatePanel(btn.transform, "StandingMeterTrack", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(9f, 6f), new Vector2(-9f, 13f), new Color(0.03f, 0.06f, 0.10f, 0.96f));
                var fillGo = CreatePanel(track.transform, "StandingMeterFill", Vector2.zero, new Vector2(0.5f, 1f), Vector2.zero, Vector2.zero, new Color(0.36f, 0.88f, 0.68f, 0.95f));
                var midTick = CreatePanel(track.transform, "StandingMeterMid", new Vector2(0.5f, 0f), new Vector2(0.5f, 1f), new Vector2(-0.5f, 0f), new Vector2(0.5f, 0f), new Color(1f, 1f, 1f, 0.30f));
                midTick.GetComponent<Image>().raycastTarget = false;
                fillGo.GetComponent<Image>().raycastTarget = false;
                track.GetComponent<Image>().raycastTarget = false;

                row.Root = btn.gameObject;
                row.Button = btn;
                row.Background = btn.GetComponent<Image>();
                row.Label = lbl;
                row.MeterFill = fillGo.GetComponent<RectTransform>();
                row.MeterFillImage = fillGo.GetComponent<Image>();
                row.Root.SetActive(false);
                _factionRowPool.Add(row);
            }

            _factionsEmptyText = CreateText(facList.transform, "No public factions loaded yet. Click REFRESH to pull standings.", 12, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.62f, 0.74f, 0.84f));
            _factionsEmptyText.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 34f);

            // Right-top pane: Segmented Progress Clocks
            var clocksPane = CreatePanel(body, "ClocksPane", new Vector2(0.51f, 0.44f), new Vector2(1f, 1f), new Vector2(4f, 4f), new Vector2(0f, -40f), new Color(0.02f, 0.05f, 0.09f, 0.90f));
            var clkTitle = CreateText(clocksPane.transform, "ACTIVE FACTION PROGRESS CLOCKS", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.48f, 0.88f, 0.94f));
            SetRect(clkTitle.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -24f), new Vector2(-8f, -4f));

            var clkList = CreatePanel(clocksPane.transform, "ClocksListBody", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(6f, 6f), new Vector2(-6f, -26f), Color.clear);
            var cvlg = clkList.AddComponent<VerticalLayoutGroup>();
            cvlg.spacing = 4f;
            cvlg.childControlWidth = true;
            cvlg.childControlHeight = false;
            cvlg.childForceExpandWidth = true;
            cvlg.childForceExpandHeight = false;

            for (int i = 0; i < MaxVisibleClockRows; i++)
            {
                var row = new PooledClockRow();
                var card = CreatePanel(clkList.transform, "ClockCard_" + i, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.07f, 0.13f, 0.21f, 0.94f));
                card.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 34f);

                var lbl = CreateText(card.transform, string.Empty, 11, FontStyle.Bold, TextAnchor.UpperLeft, Color.white);
                lbl.supportRichText = true;
                SetRect(lbl.rectTransform, new Vector2(0f, 0.42f), Vector2.one, new Vector2(8f, 0f), new Vector2(-8f, -2f));

                var pipStrip = CreatePanel(card.transform, "PipStrip", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(8f, 5f), new Vector2(-8f, 13f), Color.clear);
                var phlg = pipStrip.AddComponent<HorizontalLayoutGroup>();
                phlg.spacing = 3f; phlg.childControlWidth = true; phlg.childControlHeight = true; phlg.childForceExpandWidth = true; phlg.childForceExpandHeight = true;

                for (int p = 0; p < MaxClockPips; p++)
                {
                    var pipGo = CreatePanel(pipStrip.transform, "Pip_" + p, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.09f, 0.16f, 0.24f, 0.92f));
                    var img = pipGo.GetComponent<Image>();
                    img.raycastTarget = false;
                    pipGo.SetActive(false);
                    row.Pips[p] = img;
                }

                row.Root = card;
                row.Background = card.GetComponent<Image>();
                row.Label = lbl;
                row.Root.SetActive(false);
                _clockRowPool.Add(row);
            }

            _clocksEmptyText = CreateText(clkList.transform, "No active faction progress clocks are visible to you.", 11, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.62f, 0.74f, 0.84f));
            _clocksEmptyText.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 28f);

            // Right-bottom pane: Selected Faction Dossier & Standing Receipts
            var dossierPane = CreatePanel(body, "FactionDossierPane", new Vector2(0.51f, 0f), new Vector2(1f, 0.43f), new Vector2(4f, 4f), new Vector2(0f, -4f), new Color(0.04f, 0.08f, 0.13f, 0.94f));
            _factionDossierText = CreateText(dossierPane.transform, "Select any faction on the left to inspect its charter, known members, holdings, and recent standing receipts.", 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.84f, 0.92f, 0.98f));
            _factionDossierText.supportRichText = true;
            _factionDossierText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_factionDossierText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 6f), new Vector2(-10f, -6f));
        }

        private void BuildTerritoryChronicleTab(Transform body)
        {
            // Top-left: Isidis Concession Operation Card
            var opPane = CreatePanel(body, "OperationPane", new Vector2(0f, 0.42f), new Vector2(0.52f, 1f), new Vector2(0f, 4f), new Vector2(-4f, 0f), new Color(0.04f, 0.08f, 0.14f, 0.94f));
            var opTitle = CreateText(opPane.transform, "ISIDIS CONCESSION OPERATION", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.98f, 0.80f, 0.42f));
            SetRect(opTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.75f, 1f), new Vector2(10f, -24f), new Vector2(-6f, -4f));

            var opRefreshBtn = CreateButton(opPane.transform, "REFRESH", new Color(0.14f, 0.44f, 0.40f), RequestTerritoryAndChronicleRefresh);
            SetRect(opRefreshBtn.GetComponent<RectTransform>(), new Vector2(0.76f, 1f), new Vector2(1f, 1f), new Vector2(2f, -24f), new Vector2(-6f, -4f));

            _operationSummaryText = CreateText(opPane.transform, "Click REFRESH to inspect the Isidis Concession operation, clocks, and import duty terms.", 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.93f, 0.98f));
            _operationSummaryText.supportRichText = true;
            _operationSummaryText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_operationSummaryText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(10f, 76f), new Vector2(-10f, -28f));

            _tankFarmMeterRoot = CreatePanel(opPane.transform, "TankFarmMeter", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(10f, 44f), new Vector2(-10f, 72f), new Color(0.02f, 0.05f, 0.09f, 0.95f));
            _tankFarmLabel = CreateText(_tankFarmMeterRoot.transform, "Occator Tank Farm", 10, FontStyle.Bold, TextAnchor.UpperLeft, new Color(0.70f, 0.94f, 0.84f));
            SetRect(_tankFarmLabel.rectTransform, new Vector2(0f, 0.46f), Vector2.one, new Vector2(6f, 0f), new Vector2(-6f, -2f));
            var tfTrack = CreatePanel(_tankFarmMeterRoot.transform, "TankFarmTrack", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(6f, 4f), new Vector2(-6f, 12f), new Color(0.06f, 0.11f, 0.18f, 0.95f));
            var tfFillGo = CreatePanel(tfTrack.transform, "TankFarmFill", Vector2.zero, new Vector2(0f, 1f), Vector2.zero, Vector2.zero, new Color(0.32f, 0.86f, 0.62f, 0.95f));
            _tankFarmFill = tfFillGo.GetComponent<RectTransform>();
            _tankFarmMeterRoot.SetActive(false);

            var opWorkRow = CreatePanel(opPane.transform, "OpWorkRow", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(10f, 6f), new Vector2(-10f, 38f), Color.clear);
            var owhlg = opWorkRow.AddComponent<HorizontalLayoutGroup>();
            owhlg.spacing = 6f; owhlg.childControlWidth = true; owhlg.childControlHeight = true; owhlg.childForceExpandWidth = true;

            for (int i = 0; i < MaxVisibleOpWorkButtons; i++)
            {
                var slot = new PooledOpWorkButton();
                var btn = CreateButton(opWorkRow.transform, "ACCEPT WORK", new Color(0.14f, 0.48f, 0.38f), () =>
                {
                    AcceptOperationWork(slot);
                });
                slot.Root = btn.gameObject;
                slot.Button = btn;
                slot.Label = btn.GetComponentInChildren<Text>();
                slot.Root.SetActive(false);
                _opWorkPool.Add(slot);
            }

            // Top-right: Corridor Territory Holdings
            var terrPane = CreatePanel(body, "TerritoryPane", new Vector2(0.53f, 0.42f), new Vector2(1f, 1f), new Vector2(4f, 4f), Vector2.zero, new Color(0.02f, 0.05f, 0.09f, 0.92f));
            var terrTitle = CreateText(terrPane.transform, "CORRIDOR TERRITORY HOLDINGS", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.48f, 0.88f, 0.94f));
            SetRect(terrTitle.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -24f), new Vector2(-8f, -4f));

            var terrList = CreatePanel(terrPane.transform, "TerritoryList", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(6f, 6f), new Vector2(-6f, -26f), Color.clear);
            var tvlg = terrList.AddComponent<VerticalLayoutGroup>();
            tvlg.spacing = 4f;
            tvlg.childControlWidth = true;
            tvlg.childControlHeight = false;
            tvlg.childForceExpandWidth = true;
            tvlg.childForceExpandHeight = false;

            for (int i = 0; i < MaxVisibleTerritoryRows; i++)
            {
                var row = new PooledTerritoryRow();
                var card = CreatePanel(terrList.transform, "TerrRow_" + i, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.07f, 0.13f, 0.21f, 0.94f));
                card.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 34f);
                var lbl = CreateText(card.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.88f, 0.94f, 0.99f));
                lbl.supportRichText = true;
                lbl.horizontalOverflow = HorizontalWrapMode.Wrap;
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 2f), new Vector2(-8f, -2f));
                row.Root = card;
                row.Background = card.GetComponent<Image>();
                row.Label = lbl;
                row.Root.SetActive(false);
                _territoryRowPool.Add(row);
            }

            _territoryEmptyText = CreateText(terrList.transform, "No corridor territory holdings mapped yet.", 11, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.62f, 0.74f, 0.84f));
            _territoryEmptyText.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 28f);

            // Bottom: Corridor Chronicle Timeline + Archive Pagination
            var chronPane = CreatePanel(body, "ChroniclePane", new Vector2(0f, 0f), new Vector2(1f, 0.41f), new Vector2(0f, 4f), new Vector2(0f, -4f), new Color(0.03f, 0.06f, 0.11f, 0.95f));
            _chronicleHeaderText = CreateText(chronPane.transform, "CORRIDOR CHRONICLE (RECENT)", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.48f, 0.92f, 0.88f));
            SetRect(_chronicleHeaderText.rectTransform, new Vector2(0f, 1f), new Vector2(0.56f, 1f), new Vector2(10f, -26f), new Vector2(-6f, -4f));

            var chronNav = CreatePanel(chronPane.transform, "ChronNav", new Vector2(0.56f, 1f), new Vector2(1f, 1f), new Vector2(4f, -26f), new Vector2(-8f, -4f), Color.clear);
            var chlg = chronNav.AddComponent<HorizontalLayoutGroup>();
            chlg.spacing = 4f; chlg.childControlWidth = true; chlg.childControlHeight = true; chlg.childForceExpandWidth = true;

            CreateButton(chronNav.transform, "RECENT", new Color(0.14f, 0.34f, 0.46f), () => OnCommandRequested?.Invoke("+chronicle"));
            _chronicleNewerBtn = CreateButton(chronNav.transform, "NEWER PAGE", new Color(0.14f, 0.30f, 0.42f), () =>
            {
                int prev = _worldAffairs.Snapshot.ChronicleArchivePage - 1;
                if (prev >= 0) OnCommandRequested?.Invoke($"+chronicle/archive {prev}");
            });
            _chronicleNewerBtn.gameObject.SetActive(false);
            CreateButton(chronNav.transform, "OLDER ARCHIVE", new Color(0.18f, 0.32f, 0.46f), () =>
            {
                int next = _worldAffairs.Snapshot.ChronicleArchivePage < 0 ? 0 : _worldAffairs.Snapshot.ChronicleArchivePage + 1;
                OnCommandRequested?.Invoke($"+chronicle/archive {next}");
            });

            _chronicleBodyText = CreateText(chronPane.transform, "No chronicle events loaded yet. Click RECENT to view Corridor history.", 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.93f, 0.98f));
            _chronicleBodyText.supportRichText = true;
            _chronicleBodyText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_chronicleBodyText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 6f), new Vector2(-10f, -30f));
        }

        private void RequestFactionsAndClocksRefresh()
        {
            OnCommandRequested?.Invoke("+factions");
            OnCommandRequested?.Invoke("+standing");
            OnCommandRequested?.Invoke("+clocks");
        }

        private void RequestTerritoryAndChronicleRefresh()
        {
            OnCommandRequested?.Invoke("+territory");
            OnCommandRequested?.Invoke("+operation");
            OnCommandRequested?.Invoke("+chronicle");
        }

        private void BuildRecordTicketsTab(Transform body)
        {
            // Top-left: Legal Record & Registry Impounds (+record)
            var recPane = CreatePanel(body, "RecordPane", new Vector2(0f, 0.54f), new Vector2(0.51f, 1f), new Vector2(0f, 4f), new Vector2(-4f, 0f), new Color(0.03f, 0.06f, 0.11f, 0.94f));
            var recTitle = CreateText(recPane.transform, "LEGAL RECORD & REGISTRY IMPOUNDS", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.98f, 0.76f, 0.42f));
            SetRect(recTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.74f, 1f), new Vector2(10f, -24f), new Vector2(-4f, -4f));
            var recRefBtn = CreateButton(recPane.transform, "REFRESH", new Color(0.14f, 0.40f, 0.48f), RequestComplianceAndTicketsRefresh);
            SetRect(recRefBtn.GetComponent<RectTransform>(), new Vector2(0.76f, 1f), new Vector2(1f, 1f), new Vector2(2f, -24f), new Vector2(-6f, -4f));

            _recordSummaryText = CreateText(recPane.transform, "Click REFRESH to inspect proven offenses, restrictions, and impounds.", 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.93f, 0.98f));
            _recordSummaryText.supportRichText = true;
            _recordSummaryText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_recordSummaryText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 38f), new Vector2(-10f, -28f));

            _payFirstFineBtn = CreateButton(recPane.transform, "PAY UNPAID FINE", new Color(0.16f, 0.48f, 0.36f), () =>
            {
                string fid = _firstUnpaidFineId;
                string cmd = TacSimComplianceAndTicketsState.BuildPayFineCommand(fid);
                if (string.IsNullOrEmpty(cmd)) return;
                string amount = FineAmount(fid);
                if (amount.Length > 0)
                {
                    if (!_twice.Press(cmd, amount, _payFirstFineBtn, $"PAY FINE #{fid} ({amount})", $"CONFIRM PAY #{fid} ({amount})"))
                        return;
                    OnCommandRequested?.Invoke(cmd);
                }
                RequestComplianceAndTicketsRefresh();
            });
            _payFirstFineBtnLabel = _payFirstFineBtn.GetComponentInChildren<Text>();
            SetRect(_payFirstFineBtn.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(10f, 6f), new Vector2(-10f, 34f));
            _payFirstFineBtn.gameObject.SetActive(false);

            // Top-right: Class III End-User Registry (+enduser) + File New Request (+request)
            var euPane = CreatePanel(body, "EndUserAndRequestPane", new Vector2(0.52f, 0.54f), new Vector2(1f, 1f), new Vector2(4f, 4f), Vector2.zero, new Color(0.03f, 0.06f, 0.11f, 0.94f));
            var euTitle = CreateText(euPane.transform, "CLASS III END-USER REGISTRY", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.48f, 0.92f, 0.88f));
            SetRect(euTitle.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -24f), new Vector2(-8f, -4f));

            _endUserSummaryText = CreateText(euPane.transform, "Checking Class III end-user standing...", 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.93f, 0.98f));
            _endUserSummaryText.supportRichText = true;
            _endUserSummaryText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_endUserSummaryText.rectTransform, new Vector2(0f, 0.54f), Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -26f));

            _endUserActionBtn = CreateButton(euPane.transform, "CHECK ELIGIBILITY", new Color(0.14f, 0.44f, 0.42f), HandleEndUserActionClicked);
            _endUserActionBtnLabel = _endUserActionBtn.GetComponentInChildren<Text>();
            SetRect(_endUserActionBtn.GetComponent<RectTransform>(), new Vector2(0f, 0.40f), new Vector2(1f, 0.54f), new Vector2(10f, 2f), new Vector2(-10f, -2f));
            _endUserActionBtn.gameObject.SetActive(false);

            _reqTitleInput = CreateInputField(euPane.transform, "New request title...", new Vector2(0f, 0f), new Vector2(0.38f, 0f), new Vector2(8f, 6f), new Vector2(-2f, 34f));
            _reqBodyInput = CreateInputField(euPane.transform, "Describe support request...", new Vector2(0.39f, 0f), new Vector2(0.78f, 0f), new Vector2(2f, 6f), new Vector2(-2f, 34f));
            var submitReqBtn = CreateButton(euPane.transform, "FILE REQ", new Color(0.14f, 0.46f, 0.38f), SubmitNewSupportRequest);
            SetRect(submitReqBtn.GetComponent<RectTransform>(), new Vector2(0.79f, 0f), new Vector2(1f, 0f), new Vector2(2f, 6f), new Vector2(-8f, 34f));

            // Bottom-left: Open Support Tickets (+jobs)
            var tListPane = CreatePanel(body, "TicketsListPane", new Vector2(0f, 0f), new Vector2(0.49f, 0.52f), new Vector2(0f, 4f), new Vector2(-4f, -4f), new Color(0.02f, 0.05f, 0.09f, 0.92f));
            var tlTitle = CreateText(tListPane.transform, "SUPPORT TICKETS & REQUESTS", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.55f, 0.88f, 0.98f));
            SetRect(tlTitle.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -24f), new Vector2(-8f, -4f));

            var tlBody = CreatePanel(tListPane.transform, "TicketsListBody", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(6f, 6f), new Vector2(-6f, -26f), Color.clear);
            var tvlg = tlBody.AddComponent<VerticalLayoutGroup>();
            tvlg.spacing = 4f; tvlg.childControlWidth = true; tvlg.childControlHeight = false; tvlg.childForceExpandWidth = true; tvlg.childForceExpandHeight = false;

            for (int i = 0; i < MaxVisibleTicketRows; i++)
            {
                var row = new PooledTicketRow();
                var btn = CreateButton(tlBody.transform, string.Empty, new Color(0.07f, 0.14f, 0.22f, 0.94f), () =>
                {
                    string cmd = TacSimComplianceAndTicketsState.BuildTicketReadCommand(row.TicketId);
                    if (!string.IsNullOrEmpty(cmd)) OnCommandRequested?.Invoke(cmd);
                });
                btn.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 32f);
                var lbl = btn.GetComponentInChildren<Text>();
                if (lbl != null)
                {
                    lbl.fontSize = 10;
                    lbl.alignment = TextAnchor.MiddleLeft;
                    lbl.supportRichText = true;
                    SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 0f), new Vector2(-8f, 0f));
                }
                row.Root = btn.gameObject;
                row.Button = btn;
                row.Background = btn.GetComponent<Image>();
                row.Label = lbl;
                row.Root.SetActive(false);
                _ticketRowPool.Add(row);
            }
            _ticketsEmptyText = CreateText(tlBody.transform, "No open support tickets.", 11, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.62f, 0.74f, 0.84f));
            _ticketsEmptyText.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 26f);

            // Bottom-right: Selected Ticket Thread & Reply (+job / +job/comment)
            var tDetailPane = CreatePanel(body, "TicketDetailPane", new Vector2(0.51f, 0f), new Vector2(1f, 0.52f), new Vector2(4f, 4f), new Vector2(0f, -4f), new Color(0.03f, 0.06f, 0.11f, 0.94f));
            _ticketDetailText = CreateText(tDetailPane.transform, "Select a support ticket on the left to inspect its comment trail.", 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.93f, 0.98f));
            _ticketDetailText.supportRichText = true;
            _ticketDetailText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_ticketDetailText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 40f), new Vector2(-10f, -8f));

            _ticketReplyInput = CreateInputField(tDetailPane.transform, "Reply to selected ticket...", new Vector2(0f, 0f), new Vector2(0.78f, 0f), new Vector2(8f, 6f), new Vector2(-4f, 34f));
            var replyBtn = CreateButton(tDetailPane.transform, "REPLY", new Color(0.14f, 0.46f, 0.42f), SubmitTicketReply);
            SetRect(replyBtn.GetComponent<RectTransform>(), new Vector2(0.80f, 0f), new Vector2(1f, 0f), new Vector2(2f, 6f), new Vector2(-8f, 34f));
        }

        private void BuildNpcIntelTab(Transform body)
        {
            // Left: Informant Intel Log (+intel, +intel <subject>, +intel/clear)
            var intelPane = CreatePanel(body, "InformantIntelPane", new Vector2(0f, 0f), new Vector2(0.51f, 1f), new Vector2(0f, 4f), new Vector2(-4f, 0f), new Color(0.03f, 0.06f, 0.11f, 0.94f));
            var iTitle = CreateText(intelPane.transform, "INFORMANT INTEL LOG", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.48f, 0.92f, 0.84f));
            SetRect(iTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.46f, 1f), new Vector2(10f, -26f), new Vector2(-4f, -4f));
            var iRefBtn = CreateButton(intelPane.transform, "REFRESH", new Color(0.14f, 0.38f, 0.48f), RequestNpcIntelRefresh);
            SetRect(iRefBtn.GetComponent<RectTransform>(), new Vector2(0.47f, 1f), new Vector2(0.70f, 1f), new Vector2(2f, -26f), new Vector2(-2f, -4f));
            _clearIntelBtn = CreateButton(intelPane.transform, "CLEAR MINE", new Color(0.48f, 0.18f, 0.20f), HandleClearIntelClicked);
            SetRect(_clearIntelBtn.GetComponent<RectTransform>(), new Vector2(0.71f, 1f), new Vector2(1f, 1f), new Vector2(2f, -26f), new Vector2(-8f, -4f));

            _intelLogText = CreateText(intelPane.transform, "Click REFRESH to debrief your NPC informants and readable faction intel pools.", 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.93f, 0.98f));
            _intelLogText.supportRichText = true;
            _intelLogText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_intelLogText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 42f), new Vector2(-10f, -30f));

            _intelFilterInput = CreateInputField(intelPane.transform, "Filter by subject...", new Vector2(0f, 0f), new Vector2(0.76f, 0f), new Vector2(8f, 6f), new Vector2(-4f, 34f));
            var filterBtn = CreateButton(intelPane.transform, "FILTER", new Color(0.16f, 0.42f, 0.54f), RequestNpcIntelRefresh);
            SetRect(filterBtn.GetComponent<RectTransform>(), new Vector2(0.78f, 0f), new Vector2(1f, 0f), new Vector2(2f, 6f), new Vector2(-8f, 34f));

            // Right: Private NPC Relationship & Authored Lore (+npc/relationship, +npc/lore)
            var npcPane = CreatePanel(body, "NpcDossierPane", new Vector2(0.52f, 0f), new Vector2(1f, 1f), new Vector2(4f, 4f), Vector2.zero, new Color(0.03f, 0.06f, 0.11f, 0.94f));
            var nTitle = CreateText(npcPane.transform, "PRIVATE NPC RELATIONSHIP & LORE", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.96f, 0.80f, 0.44f));
            SetRect(nTitle.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -26f), new Vector2(-10f, -4f));

            _npcTargetInput = CreateInputField(npcPane.transform, "Present NPC name...", new Vector2(0f, 1f), new Vector2(0.66f, 1f), new Vector2(8f, -60f), new Vector2(-4f, -32f));
            var relBtn = CreateButton(npcPane.transform, "RELATIONSHIP", new Color(0.14f, 0.48f, 0.38f), SubmitNpcRelationshipQuery);
            SetRect(relBtn.GetComponent<RectTransform>(), new Vector2(0.68f, 1f), new Vector2(1f, 1f), new Vector2(2f, -60f), new Vector2(-8f, -32f));

            _npcRelationshipText = CreateText(npcPane.transform, "Enter a present NPC name to privately inspect Familiarity, Trust, Disposition, and Faction Standing.", 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.93f, 0.98f));
            _npcRelationshipText.supportRichText = true;
            _npcRelationshipText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_npcRelationshipText.rectTransform, new Vector2(0f, 0.48f), new Vector2(1f, 1f), new Vector2(10f, 6f), new Vector2(-10f, -66f));

            _npcLoreTopicInput = CreateInputField(npcPane.transform, "Exact lore topic...", new Vector2(0f, 0.40f), new Vector2(0.72f, 0.40f), new Vector2(8f, -14f), new Vector2(-4f, 14f));
            var loreBtn = CreateButton(npcPane.transform, "ASK LORE", new Color(0.32f, 0.34f, 0.56f), SubmitNpcLoreQuery);
            SetRect(loreBtn.GetComponent<RectTransform>(), new Vector2(0.74f, 0.40f), new Vector2(1f, 0.40f), new Vector2(2f, -14f), new Vector2(-8f, 14f));

            _npcLoreText = CreateText(npcPane.transform, "Enter a present NPC name and exact lore topic to query public or trust-gated facts.", 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.84f, 0.92f, 0.98f));
            _npcLoreText.supportRichText = true;
            _npcLoreText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_npcLoreText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0.36f), new Vector2(10f, 8f), new Vector2(-10f, -6f));
        }

        private void RequestNpcIntelRefresh()
        {
            string filter = _intelFilterInput != null ? _intelFilterInput.text : string.Empty;
            OnCommandRequested?.Invoke(TacSimSceneAndNpcIntelState.BuildIntelQueryCommand(filter));
        }

        private void HandleClearIntelClicked()
        {
            string cmd = TacSimSceneAndNpcIntelState.BuildIntelClearCommand();
            if (!_twice.Press(cmd, string.Empty, _clearIntelBtn, "CLEAR MINE", "CONFIRM")) return;
            OnCommandRequested?.Invoke(cmd);
            RequestNpcIntelRefresh();
        }

        private void SubmitNpcRelationshipQuery()
        {
            if (_npcTargetInput == null) return;
            string cmd = TacSimSceneAndNpcIntelState.BuildNpcRelationshipCommand(_npcTargetInput.text);
            if (string.IsNullOrEmpty(cmd)) return;
            _sceneNpcIntel.PrepareRelationshipQuery(_npcTargetInput.text);
            OnCommandRequested?.Invoke(cmd);
        }

        private void SubmitNpcLoreQuery()
        {
            if (_npcTargetInput == null || _npcLoreTopicInput == null) return;
            string cmd = TacSimSceneAndNpcIntelState.BuildNpcLoreCommand(_npcTargetInput.text, _npcLoreTopicInput.text);
            if (string.IsNullOrEmpty(cmd)) return;
            _sceneNpcIntel.PrepareLoreQuery(_npcTargetInput.text, _npcLoreTopicInput.text);
            OnCommandRequested?.Invoke(cmd);
        }

        private void BuildFieldRigsTab(Transform body)
        {
            // Left: Tactical Ground Field & ROE (+field, /mark, /fire, /void)
            var fPane = CreatePanel(body, "FieldRoePane", new Vector2(0f, 0f), new Vector2(0.49f, 1f), new Vector2(0f, 4f), new Vector2(-4f, 0f), new Color(0.03f, 0.06f, 0.11f, 0.94f));
            var fTitle = CreateText(fPane.transform, "TACTICAL GROUND FIELD & ROE", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.96f, 0.72f, 0.44f));
            SetRect(fTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.54f, 1f), new Vector2(10f, -26f), new Vector2(-4f, -4f));
            var fRefBtn = CreateButton(fPane.transform, "REFRESH", new Color(0.14f, 0.38f, 0.48f), () => RequestFieldAndRigsRefresh(force: true));
            SetRect(fRefBtn.GetComponent<RectTransform>(), new Vector2(0.55f, 1f), new Vector2(0.75f, 1f), new Vector2(2f, -26f), new Vector2(-2f, -4f));
            _fieldVoidBtn = CreateButton(fPane.transform, "VOID FF", new Color(0.56f, 0.18f, 0.22f), () => { OnCommandRequested?.Invoke(TacSimFieldAndRigsState.BuildFieldVoidCommand()); RequestFieldAndRigsRefresh(force: true); });
            SetRect(_fieldVoidBtn.GetComponent<RectTransform>(), new Vector2(0.76f, 1f), new Vector2(1f, 1f), new Vector2(2f, -26f), new Vector2(-8f, -4f));

            _fieldSummaryText = CreateText(fPane.transform, "Click REFRESH to inspect tactical field status and party ROE marks.", 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.93f, 0.98f));
            _fieldSummaryText.supportRichText = true;
            _fieldSummaryText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_fieldSummaryText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 136f), new Vector2(-10f, -30f));

            _fieldSelectionText = CreateText(fPane.transform, "Bearing: N  |  Party: B", 10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.60f, 0.92f, 0.98f));
            SetRect(_fieldSelectionText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(10f, 112f), new Vector2(-10f, 134f));

            var brgRow = CreatePanel(fPane.transform, "BearingRow", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(8f, 78f), new Vector2(-8f, 108f), Color.clear);
            var bhlg = brgRow.AddComponent<HorizontalLayoutGroup>();
            bhlg.spacing = 3f; bhlg.childControlWidth = true; bhlg.childControlHeight = true; bhlg.childForceExpandWidth = true;
            string[] brgs = { "n", "ne", "e", "se", "s", "sw", "w", "nw" };
            for (int i = 0; i < brgs.Length; i++)
            {
                string captured = brgs[i];
                CreateButton(brgRow.transform, captured.ToUpperInvariant(), new Color(0.14f, 0.26f, 0.38f), () => { _selectedBearing = captured; RefreshFieldRigsUi(); });
            }

            var engRow = CreatePanel(fPane.transform, "EngageRow", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(8f, 42f), new Vector2(-8f, 72f), Color.clear);
            var ehlg = engRow.AddComponent<HorizontalLayoutGroup>();
            ehlg.spacing = 4f; ehlg.childControlWidth = true; ehlg.childControlHeight = true; ehlg.childForceExpandWidth = true;
            _fieldMarkHostileBtn = CreateButton(engRow.transform, "MARK HOSTILE", new Color(0.56f, 0.38f, 0.14f), () =>
            {
                string cmd = TacSimFieldAndRigsState.BuildFieldMarkContactCommand(_selectedBearing);
                if (!_twice.Press(cmd, string.Empty, _fieldMarkHostileBtn, "MARK HOSTILE", $"CONFIRM: OPEN FIELD {_selectedBearing.ToUpperInvariant()}"))
                    return;
                OnCommandRequested?.Invoke(cmd);
                RequestFieldAndRigsRefresh();
            });
            _fieldOpenFireBtn = CreateButton(engRow.transform, "OPEN FIRE", new Color(0.56f, 0.18f, 0.22f), () =>
            {
                string brg = _selectedBearing;
                string cmd = TacSimFieldAndRigsState.BuildFieldFireContactCommand(brg);
                if (string.IsNullOrEmpty(cmd)) return;
                if (!_twice.Press(cmd, string.Empty, _fieldOpenFireBtn, "OPEN FIRE", $"CONFIRM FIRE {brg.ToUpperInvariant()}"))
                    return;
                // Review B-162: Do NOT immediately fire `+field`/`+tv` behind `+field/fire` —
                // if friendly fire occurs, the server pushes VOID_OFFERED unsolicited and any
                // follow-up command expires the void offer before the player can accept it.
                OnCommandRequested?.Invoke(cmd);
            });

            var ptyRow = CreatePanel(fPane.transform, "PartyRoeRow", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(8f, 6f), new Vector2(-8f, 36f), Color.clear);
            var phlg = ptyRow.AddComponent<HorizontalLayoutGroup>();
            phlg.spacing = 3f; phlg.childControlWidth = true; phlg.childControlHeight = true; phlg.childForceExpandWidth = true;
            CreateButton(ptyRow.transform, "CYCLE PTY", new Color(0.16f, 0.30f, 0.42f), () =>
            {
                char next = _selectedPartyLetter.Length > 0 ? (char)(_selectedPartyLetter[0] + 1) : 'A';
                if (next > 'F') next = 'A';
                _selectedPartyLetter = next.ToString();
                RefreshFieldRigsUi();
            });
            _partyMarkBtns.Add(CreateButton(ptyRow.transform, "HOSTILE", new Color(0.54f, 0.18f, 0.20f), () => { OnCommandRequested?.Invoke(TacSimFieldAndRigsState.BuildFieldMarkPartyCommand(_selectedPartyLetter, "hostile")); RequestFieldAndRigsRefresh(); }));
            _partyMarkBtns.Add(CreateButton(ptyRow.transform, "FRIENDLY", new Color(0.14f, 0.46f, 0.36f), () => { OnCommandRequested?.Invoke(TacSimFieldAndRigsState.BuildFieldMarkPartyCommand(_selectedPartyLetter, "friendly")); RequestFieldAndRigsRefresh(); }));
            _partyMarkBtns.Add(CreateButton(ptyRow.transform, "CLEAR", new Color(0.22f, 0.30f, 0.38f), () => { OnCommandRequested?.Invoke(TacSimFieldAndRigsState.BuildFieldMarkPartyCommand(_selectedPartyLetter, "clear")); RequestFieldAndRigsRefresh(); }));

            // Right: Dray-P Terrain Vehicle Rig Bay (+tv)
            var rPane = CreatePanel(body, "TvRigBayPane", new Vector2(0.50f, 0f), new Vector2(1f, 1f), new Vector2(4f, 4f), Vector2.zero, new Color(0.03f, 0.06f, 0.11f, 0.94f));
            var rTitle = CreateText(rPane.transform, "DRAY-P RIG BAY", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.48f, 0.92f, 0.84f));
            SetRect(rTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.36f, 1f), new Vector2(10f, -26f), new Vector2(-4f, -4f));
            _rigQuietBtn = CreateButton(rPane.transform, "MUTE SND", new Color(0.22f, 0.32f, 0.44f), () =>
            {
                OnCommandRequested?.Invoke(TacSimFieldAndRigsState.BuildTvQuietCommand(!_fieldRigs.Snapshot.QuietSoundings));
            });
            _rigQuietBtnLabel = _rigQuietBtn.GetComponentInChildren<Text>();
            SetRect(_rigQuietBtn.GetComponent<RectTransform>(), new Vector2(0.37f, 1f), new Vector2(0.58f, 1f), new Vector2(2f, -26f), new Vector2(-2f, -4f));
            var bayInBtn = CreateButton(rPane.transform, "BAY IN", new Color(0.14f, 0.40f, 0.50f), () => OnCommandRequested?.Invoke(TacSimFieldAndRigsState.BuildTvBayCommand(true)));
            SetRect(bayInBtn.GetComponent<RectTransform>(), new Vector2(0.59f, 1f), new Vector2(0.79f, 1f), new Vector2(2f, -26f), new Vector2(-2f, -4f));
            // Review B-184: Expose `+tv/bay out` alongside `BAY IN` so pilots can deploy out of the bay.
            _rigBayOutBtn = CreateButton(rPane.transform, "BAY OUT", new Color(0.18f, 0.46f, 0.38f), () => OnCommandRequested?.Invoke(TacSimFieldAndRigsState.BuildTvBayCommand(false)));
            SetRect(_rigBayOutBtn.GetComponent<RectTransform>(), new Vector2(0.80f, 1f), new Vector2(1f, 1f), new Vector2(2f, -26f), new Vector2(-8f, -4f));

            _rigsSummaryText = CreateText(rPane.transform, "Click REFRESH to inspect your Dray-P's terrain vehicles, charge, lease terms, and hoppers.", 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.93f, 0.98f));
            _rigsSummaryText.supportRichText = true;
            _rigsSummaryText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_rigsSummaryText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 114f), new Vector2(-10f, -30f));

            var leaseRow = CreatePanel(rPane.transform, "LeaseRow", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(8f, 78f), new Vector2(-8f, 108f), Color.clear);
            var lhlg = leaseRow.AddComponent<HorizontalLayoutGroup>();
            lhlg.spacing = 4f; lhlg.childControlWidth = true; lhlg.childControlHeight = true; lhlg.childForceExpandWidth = true;
            // Review B-184: Rig slot selector (1..4) so rigs in bay slots #2-#4 are controllable.
            _rigSlotCycleBtn = CreateButton(leaseRow.transform, "SLOT #1", new Color(0.16f, 0.30f, 0.44f), () =>
            {
                _selectedRigSlot = (_selectedRigSlot % 4) + 1;
                RefreshFieldRigsUi();
            });
            _rigSlotCycleBtnLabel = _rigSlotCycleBtn.GetComponentInChildren<Text>();
            CreateButton(leaseRow.transform, "LEASE RIG", new Color(0.14f, 0.44f, 0.36f), () => OnCommandRequested?.Invoke(TacSimFieldAndRigsState.BuildTvLeaseCommand(false, false)));
            CreateButton(leaseRow.transform, "ESCORT TANK", new Color(0.52f, 0.36f, 0.14f), () => OnCommandRequested?.Invoke(TacSimFieldAndRigsState.BuildTvLeaseCommand(true, false)));
            _rigSignLeaseBtn = CreateButton(leaseRow.transform, "SIGN LEASE", new Color(0.18f, 0.56f, 0.42f), () =>
            {
                if (!string.IsNullOrEmpty(_fieldRigs.Snapshot.PendingLeasePreviewCmd))
                {
                    OnCommandRequested?.Invoke(_fieldRigs.Snapshot.PendingLeasePreviewCmd);
                    RequestFieldAndRigsRefresh();
                }
            });

            var rigActRow = CreatePanel(rPane.transform, "RigActRow", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(8f, 42f), new Vector2(-8f, 72f), Color.clear);
            var ahlg = rigActRow.AddComponent<HorizontalLayoutGroup>();
            ahlg.spacing = 4f; ahlg.childControlWidth = true; ahlg.childControlHeight = true; ahlg.childForceExpandWidth = true;
            var boardBtn = CreateButton(rigActRow.transform, "BOARD #1", new Color(0.14f, 0.46f, 0.38f), () => OnCommandRequested?.Invoke(TacSimFieldAndRigsState.BuildTvBoardCommand(_selectedRigSlot, true)));
            _rigBoardBtnLabel = boardBtn.GetComponentInChildren<Text>();
            var leaveBtn = CreateButton(rigActRow.transform, "LEAVE #1", new Color(0.24f, 0.34f, 0.44f), () => OnCommandRequested?.Invoke(TacSimFieldAndRigsState.BuildTvBoardCommand(_selectedRigSlot, false)));
            _rigLeaveBtnLabel = leaveBtn.GetComponentInChildren<Text>();
            var retBtn = CreateButton(rigActRow.transform, "RET #1", new Color(0.46f, 0.20f, 0.22f), () => OnCommandRequested?.Invoke(TacSimFieldAndRigsState.BuildTvReturnCommand(_selectedRigSlot, false)));
            _rigReturnBtnLabel = retBtn.GetComponentInChildren<Text>();
            _rigConfirmReturnBtn = CreateButton(rigActRow.transform, "SIGN RET", new Color(0.58f, 0.16f, 0.20f), () =>
            {
                int slot = _fieldRigs.Snapshot.PendingReturnSlot;
                if (slot > 0)
                {
                    OnCommandRequested?.Invoke(TacSimFieldAndRigsState.BuildTvReturnCommand(slot, true));
                    RequestFieldAndRigsRefresh();
                }
            });

            var postRow = CreatePanel(rPane.transform, "PostureRow", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(8f, 6f), new Vector2(-8f, 36f), Color.clear);
            var pohlg = postRow.AddComponent<HorizontalLayoutGroup>();
            pohlg.spacing = 4f; pohlg.childControlWidth = true; pohlg.childControlHeight = true; pohlg.childForceExpandWidth = true;
            CreateButton(postRow.transform, "POST: RETURN", new Color(0.16f, 0.36f, 0.46f), () => OnCommandRequested?.Invoke(TacSimFieldAndRigsState.BuildTvPostureCommand(_selectedRigSlot, "return")));
            CreateButton(postRow.transform, "POST: GUARD", new Color(0.50f, 0.34f, 0.14f), () => OnCommandRequested?.Invoke(TacSimFieldAndRigsState.BuildTvPostureCommand(_selectedRigSlot, "guard")));
            CreateButton(postRow.transform, "POST: HOLD", new Color(0.24f, 0.30f, 0.40f), () => OnCommandRequested?.Invoke(TacSimFieldAndRigsState.BuildTvPostureCommand(_selectedRigSlot, "hold")));
            CreateButton(postRow.transform, "CLR PLAN", new Color(0.32f, 0.24f, 0.34f), () => OnCommandRequested?.Invoke(TacSimFieldAndRigsState.BuildTvPlanClearCommand(_selectedRigSlot)));
        }

        public int SelectedRigSlotSnapshot => _selectedRigSlot;
        public Button RigSlotCycleButtonForTests => _rigSlotCycleBtn;
        public Button RigBayOutButtonForTests => _rigBayOutBtn;
        public void SelectRigSlotForTests(int slot)
        {
            _selectedRigSlot = Mathf.Clamp(slot, 1, 4);
            RefreshFieldRigsUi();
        }

        /// <summary>True while the server holds a void offer open for this player.</summary>
        public bool HoldsVoidOffer => _fieldRigs.Snapshot.FriendlyFireVoidPending;

        /// <summary>The server drops a void offer at the player's next command (Q-53-9).</summary>
        public void CloseVoidOffer()
        {
            if (!HoldsVoidOffer) return;
            _fieldRigs.Snapshot.FriendlyFireVoidPending = false;
            _fieldRigs.Snapshot.FriendlyFireAlert = string.Empty;
            RefreshFieldRigsUi();
        }

        private void RequestFieldAndRigsRefresh(bool force = false)
        {
            // Review B-162: Server expires a pending friendly-fire void offer on the next command;
            // skip automatic `+field`/`+tv` refreshes while a void offer is armed unless forced.
            if (!force && _fieldRigs.Snapshot.FriendlyFireVoidPending)
                return;
            OnCommandRequested?.Invoke("+field");
            OnCommandRequested?.Invoke("+tv");
        }

        private void BuildSiteBuilderTab(Transform body)
        {
            var left = CreatePanel(body, "SiteProposalsPane", new Vector2(0f, 0f), new Vector2(0.47f, 1f), new Vector2(0f, 4f), new Vector2(-4f, 0f), new Color(0.03f, 0.06f, 0.11f, 0.94f));
            var lTitle = CreateText(left.transform, "SITE BUILDER PROPOSALS", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.48f, 0.92f, 0.84f));
            SetRect(lTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.68f, 1f), new Vector2(10f, -26f), new Vector2(-4f, -4f));
            var bRefBtn = CreateButton(left.transform, "REFRESH", new Color(0.14f, 0.38f, 0.48f), RequestSiteBuilderRefresh);
            SetRect(bRefBtn.GetComponent<RectTransform>(), new Vector2(0.70f, 1f), new Vector2(1f, 1f), new Vector2(2f, -26f), new Vector2(-8f, -4f));

            _buildListText = CreateText(left.transform, "Click REFRESH to view your site build proposals, or submit a new brief below.", 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.93f, 0.98f));
            _buildListText.supportRichText = true;
            _buildListText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_buildListText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 82f), new Vector2(-10f, -30f));

            _buildKindInput = CreateInputField(left.transform, "Kind (shop/park)...", new Vector2(0f, 0f), new Vector2(0.36f, 0f), new Vector2(8f, 42f), new Vector2(-2f, 70f));
            var showLatestBtn = CreateButton(left.transform, "INSPECT LATEST", new Color(0.18f, 0.36f, 0.48f), () => OnCommandRequested?.Invoke("+build/show"));
            SetRect(showLatestBtn.GetComponent<RectTransform>(), new Vector2(0.38f, 0f), new Vector2(1f, 0f), new Vector2(2f, 42f), new Vector2(-8f, 70f));

            _buildProseInput = CreateInputField(left.transform, "Describe the site to propose...", new Vector2(0f, 0f), new Vector2(0.74f, 0f), new Vector2(8f, 6f), new Vector2(-2f, 34f));
            var propBtn = CreateButton(left.transform, "PROPOSE", new Color(0.14f, 0.48f, 0.38f), SubmitNewSiteProposal);
            SetRect(propBtn.GetComponent<RectTransform>(), new Vector2(0.76f, 0f), new Vector2(1f, 0f), new Vector2(2f, 6f), new Vector2(-8f, 34f));

            var right = CreatePanel(body, "SiteDetailPane", new Vector2(0.48f, 0f), new Vector2(1f, 1f), new Vector2(4f, 4f), Vector2.zero, new Color(0.03f, 0.06f, 0.11f, 0.94f));
            var rTitle = CreateText(right.transform, "PROPOSAL BLUEPRINT, Q&A & BUILD", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.96f, 0.80f, 0.44f));
            SetRect(rTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.54f, 1f), new Vector2(10f, -26f), new Vector2(-4f, -4f));
            _buildGoBtn = CreateButton(right.transform, "BUILD GO", new Color(0.14f, 0.50f, 0.36f), () =>
            {
                if (_siteBuilder.Snapshot.Selected == null) return;
                string cmd = TacSimWorldgenBuilderState.BuildGoCommand(_siteBuilder.Snapshot.Selected.Id);
                if (!string.IsNullOrEmpty(cmd)) { OnCommandRequested?.Invoke(cmd); RequestSiteBuilderRefresh(); }
            });
            SetRect(_buildGoBtn.GetComponent<RectTransform>(), new Vector2(0.55f, 1f), new Vector2(0.77f, 1f), new Vector2(2f, -26f), new Vector2(-2f, -4f));
            _buildWithdrawBtn = CreateButton(right.transform, "WITHDRAW", new Color(0.50f, 0.18f, 0.20f), HandleBuildWithdrawClicked);
            SetRect(_buildWithdrawBtn.GetComponent<RectTransform>(), new Vector2(0.78f, 1f), new Vector2(1f, 1f), new Vector2(2f, -26f), new Vector2(-8f, -4f));

            _buildDetailText = CreateText(right.transform, "Click INSPECT LATEST to view proposal details, validator findings, and questions.", 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.93f, 0.98f));
            _buildDetailText.supportRichText = true;
            _buildDetailText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_buildDetailText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 42f), new Vector2(-10f, -30f));

            _buildAnswerInput = CreateInputField(right.transform, "Answer next Q or send feedback...", new Vector2(0f, 0f), new Vector2(0.58f, 0f), new Vector2(8f, 6f), new Vector2(-2f, 34f));
            _buildAnswerBtn = CreateButton(right.transform, "ANSWER", new Color(0.14f, 0.46f, 0.40f), SubmitBuildAnswerNext);
            SetRect(_buildAnswerBtn.GetComponent<RectTransform>(), new Vector2(0.59f, 0f), new Vector2(0.78f, 0f), new Vector2(2f, 6f), new Vector2(-2f, 34f));
            var fbBtn = CreateButton(right.transform, "FEEDBACK", new Color(0.24f, 0.34f, 0.48f), SubmitBuildFeedback);
            SetRect(fbBtn.GetComponent<RectTransform>(), new Vector2(0.79f, 0f), new Vector2(1f, 0f), new Vector2(2f, 6f), new Vector2(-8f, 34f));
        }

        private void RequestSiteBuilderRefresh()
        {
            OnCommandRequested?.Invoke("+build/status");
        }

        private void SubmitNewSiteProposal()
        {
            if (_buildKindInput == null || _buildProseInput == null) return;
            string kind = string.IsNullOrWhiteSpace(_buildKindInput.text) ? "shop" : _buildKindInput.text;
            string cmd = TacSimWorldgenBuilderState.BuildPlaceCommand(kind, null, _buildProseInput.text);
            if (string.IsNullOrEmpty(cmd)) return;
            _buildProseInput.text = string.Empty;
            OnCommandRequested?.Invoke(cmd);
            RequestSiteBuilderRefresh();
        }

        private Button _buildAnswerBtn;
        public Button BuildAnswerButtonForTests => _buildAnswerBtn;
        public void SetBuildAnswerInputForTests(string text)
        {
            if (_buildAnswerInput != null) _buildAnswerInput.text = text ?? string.Empty;
        }

        private void SubmitBuildAnswerNext()
        {
            var sel = _siteBuilder.Snapshot.Selected;
            if (sel == null || _buildAnswerInput == null) return;
            // Review B-46: Never fall back to question 1 when no unanswered question remains.
            int qNum = -1;
            for (int i = 0; i < sel.Questions.Count; i++)
            {
                if (sel.Questions[i].IsUnanswered) { qNum = sel.Questions[i].Number; break; }
            }
            if (qNum <= 0) return;
            string cmd = TacSimWorldgenBuilderState.BuildAnswerCommand(sel.Id, qNum, _buildAnswerInput.text);
            if (string.IsNullOrEmpty(cmd)) return;
            _buildAnswerInput.text = string.Empty;
            OnCommandRequested?.Invoke(cmd);
            OnCommandRequested?.Invoke(TacSimWorldgenBuilderState.BuildShowCommand(sel.Id));
        }

        private void SubmitBuildFeedback()
        {
            var sel = _siteBuilder.Snapshot.Selected;
            if (sel == null || _buildAnswerInput == null) return;
            string cmd = TacSimWorldgenBuilderState.BuildFeedbackCommand(sel.Id, _buildAnswerInput.text);
            if (string.IsNullOrEmpty(cmd)) return;
            _buildAnswerInput.text = string.Empty;
            OnCommandRequested?.Invoke(cmd);
            OnCommandRequested?.Invoke(TacSimWorldgenBuilderState.BuildShowCommand(sel.Id));
        }

        private void HandleBuildWithdrawClicked()
        {
            var sel = _siteBuilder.Snapshot.Selected;
            if (sel == null) return;
            string cmd = TacSimWorldgenBuilderState.BuildWithdrawCommand(sel.Id);
            if (!_twice.Press(cmd, string.Empty, _buildWithdrawBtn, "WITHDRAW", "CONFIRM")) return;
            OnCommandRequested?.Invoke(cmd);
            RequestSiteBuilderRefresh();
        }

        private void RequestComplianceAndTicketsRefresh()
        {
            _compliance.PrepareFreshRecordQuery();
            OnCommandRequested?.Invoke("+record");
            OnCommandRequested?.Invoke("+enduser");
            OnCommandRequested?.Invoke("+jobs");
        }

        private void HandleEndUserActionClicked()
        {
            var snap = _compliance.Snapshot;
            if (snap.EndUserStatus != EndUserRegistryStatus.Unlisted) return;
            bool confirm = snap.EndUserPreviewArmed;
            OnCommandRequested?.Invoke(TacSimComplianceAndTicketsState.BuildEndUserApplyCommand(confirm));
            if (confirm)
                OnCommandRequested?.Invoke("+enduser");
        }

        private void SubmitNewSupportRequest()
        {
            if (_reqTitleInput == null || _reqBodyInput == null) return;
            string cmd = TacSimComplianceAndTicketsState.BuildNewRequestCommand(_reqTitleInput.text, _reqBodyInput.text);
            if (string.IsNullOrEmpty(cmd)) return;
            _reqTitleInput.text = string.Empty;
            _reqBodyInput.text = string.Empty;
            OnCommandRequested?.Invoke(cmd);
            OnCommandRequested?.Invoke("+jobs");
        }

        private void SubmitTicketReply()
        {
            if (_ticketReplyInput == null || _compliance.Snapshot.SelectedTicket == null) return;
            string tid = _compliance.Snapshot.SelectedTicket.Id;
            string cmd = TacSimComplianceAndTicketsState.BuildTicketCommentCommand(tid, _ticketReplyInput.text);
            if (string.IsNullOrEmpty(cmd)) return;
            _ticketReplyInput.text = string.Empty;
            OnCommandRequested?.Invoke(cmd);
            OnCommandRequested?.Invoke($"+job #{tid}");
        }

        public void InspectFactionByName(string factionName)
        {
            string safe = TacSimWorldAffairsState.SanitizeFactionName(factionName);
            if (string.IsNullOrEmpty(safe)) return;
            _worldAffairs.BeginFactionInspect(safe);
            RefreshWorldAffairsUi();
            string facCmd = TacSimWorldAffairsState.BuildFactionInspectCommand(safe);
            string standCmd = TacSimWorldAffairsState.BuildStandingInspectCommand(safe);
            if (!string.IsNullOrEmpty(facCmd)) OnCommandRequested?.Invoke(facCmd);
            if (!string.IsNullOrEmpty(standCmd)) OnCommandRequested?.Invoke(standCmd);
        }

        private void AcceptOperationWork(PooledOpWorkButton slot)
        {
            string cmd = TacSimWorldAffairsState.BuildOperationAcceptCommand(slot.BoundOffer, _activeHullId);
            if (string.IsNullOrEmpty(cmd)) return;
            // A haul or an escort: the first press shows the server's preview, the second takes the job.
            // A bid has no preview: the sale goes out on the second press.
            bool isBid = slot.BoundOffer.Kind == "bid";
            string go = OpWorkGoCommand(slot.BoundOffer);
            bool second = _twice.Press(go, slot.BoundOffer.Pay, waits => ShowOpWorkLabel(slot, waits));
            if (isBid && !second) return;
            OnCommandRequested?.Invoke(second ? go : cmd);
        }

        /// <summary>What takes the work: the sale into a bid, or the job's own command with `go`.</summary>
        private string OpWorkGoCommand(OperationWorkOffer offer)
        {
            string cmd = TacSimWorldAffairsState.BuildOperationAcceptCommand(offer, _activeHullId);
            return string.IsNullOrEmpty(cmd) || offer.Kind == "bid" ? cmd : cmd + " go";
        }

        private static void ShowOpWorkLabel(PooledOpWorkButton slot, bool waits)
        {
            if (slot.Label == null) return;
            var offer = slot.BoundOffer;
            string act = offer.Kind == "haul" ? "ACCEPT HAUL" : offer.Kind == "bid" ? "SELL BID" : "ACCEPT ESCORT";
            slot.Label.text = $"{(waits ? "CONFIRM" : act)} #{offer.JobId} ({offer.Pay})";
        }

        private void HandlePrimaryIntelAction()
        {
            if (IsArenaSignalModeActive)
            {
                if (_arena?.State != null && _arena.State.IsWreck) return;
                OnCommandRequested?.Invoke("scan");
                return;
            }
            OnCommandRequested?.Invoke("+orders");
        }

        private void HandleSecondaryIntelAction()
        {
            if (IsArenaSignalModeActive)
            {
                if (_arena?.State != null && (_arena.State.IsWreck || !_arena.State.HasEcm)) return;
                OnCommandRequested?.Invoke("emcon");
                return;
            }
            OnRefreshContactsRequested?.Invoke();
            OnCommandRequested?.Invoke("+contacts");
        }

        private void HandleContactRowClicked(string rawContactId)
        {
            if (IsArenaSignalModeActive)
            {
                if (!MushProtocol.TryValidateSafeCommandToken(rawContactId, out string safeDesig, maxLen: 24))
                    return;
                _selectedContactId = safeDesig;
                RefreshContactsUi();
                var st = _arena != null ? _arena.State : null;
                if (st == null || st.IsWreck)
                    return;
                for (int i = 0; i < st.Contacts.Count; i++)
                {
                    var c = st.Contacts[i];
                    if (c != null && string.Equals(c.Designator, safeDesig, StringComparison.OrdinalIgnoreCase))
                    {
                        if (c.Friendly || c.IsWreck)
                            return;
                        break;
                    }
                }
                OnCommandRequested?.Invoke($"lock {safeDesig}");
                return;
            }
            InspectContactById(rawContactId);
        }

        private void Update()
        {
            if (IsOpen && IsArenaSignalModeActive && Time.unscaledTime >= _nextArenaIntelRefreshAt)
            {
                _nextArenaIntelRefreshAt = Time.unscaledTime + 0.25f;
                RefreshContactsUi();
            }
        }

        private bool ConsumeAutoRefreshSlot(SceneIntelTab tab)
        {
            int idx = (int)tab;
            if (idx < 0 || idx >= _lastAutoRefreshAt.Length) return true;
            float now = Time.unscaledTime;
            if (now - _lastAutoRefreshAt[idx] < AutoRefreshCooldownSeconds)
                return false;
            _lastAutoRefreshAt[idx] = now;
            return true;
        }

        private void TriggerTabAutoRefresh(SceneIntelTab tab)
        {
            if (!ConsumeAutoRefreshSlot(tab)) return;
            if (tab == SceneIntelTab.RpScene) OnRefreshScenesRequested?.Invoke();
            else if (tab == SceneIntelTab.SignalContacts && !IsArenaSignalModeActive) OnRefreshContactsRequested?.Invoke();
            else if (tab == SceneIntelTab.FactionsClocks) RequestFactionsAndClocksRefresh();
            else if (tab == SceneIntelTab.TerritoryChronicle) RequestTerritoryAndChronicleRefresh();
            else if (tab == SceneIntelTab.RecordTickets) RequestComplianceAndTicketsRefresh();
            else if (tab == SceneIntelTab.NpcIntel) RequestNpcIntelRefresh();
            else if (tab == SceneIntelTab.FieldRigs) RequestFieldAndRigsRefresh(force: false);
            else if (tab == SceneIntelTab.SiteBuilder) RequestSiteBuilderRefresh();
        }

        public void SelectTab(SceneIntelTab tab)
        {
            _twice.Disarm();
            ActiveTab = tab;
            for (int i = 0; i < TabCount; i++)
            {
                bool active = i == (int)tab;
                if (_tabBodies[i] != null) _tabBodies[i].SetActive(active);
                if (_tabImages[i] != null)
                    _tabImages[i].color = active ? new Color(0.18f, 0.52f, 0.62f, 1f) : new Color(0.12f, 0.20f, 0.30f, 0.92f);
            }
            if (IsOpen)
            {
                TriggerTabAutoRefresh(tab);
                RefreshContactsUi();
                RefreshWorldAffairsUi();
                RefreshComplianceUi();
                RefreshNpcIntelUi();
                RefreshFieldRigsUi();
                RefreshSiteBuilderUi();
            }
        }

        public void SetOpen(bool open)
        {
            if (_modalRoot == null) return;
            if (!open) _twice.Disarm();
            _modalRoot.SetActive(open);
            if (open)
            {
                _modalRoot.transform.SetAsLastSibling();
                if (IsArenaSignalModeActive)
                    SelectTab(SceneIntelTab.SignalContacts);
                else
                    TriggerTabAutoRefresh(ActiveTab);
                RefreshSceneUi();
                RefreshContactsUi();
                RefreshWorldAffairsUi();
                RefreshComplianceUi();
                RefreshNpcIntelUi();
                RefreshFieldRigsUi();
                RefreshSiteBuilderUi();
            }
        }

        public void ToggleOpen() => SetOpen(!IsOpen);

        public void SetBannerSuppressed(bool suppressed)
        {
            _bannerHiddenByStageOrPreset = suppressed;
            RefreshSceneBannerVisibility();
        }

        public void ResetSessionState()
        {
            _scene = null;
            _contacts.Clear();
            _contactsTruncated = false;
            _selectedContactId = string.Empty;
            _contactInspectLines.Clear();
            _capturingContactInspect = false;
            _lastTurnAlertKey = -1;
            _activeHullId = string.Empty;
            _firstUnpaidFineId = string.Empty;
            _selectedRigSlot = 1;
            for (int i = 0; i < _lastAutoRefreshAt.Length; i++) _lastAutoRefreshAt[i] = -100f;
            _twice.Disarm();
            _worldAffairs.Reset();
            _compliance.Reset();
            _sceneNpcIntel.Reset();
            _fieldRigs.Reset();
            _siteBuilder.Reset();
            if (_modalRoot != null) _modalRoot.SetActive(false);
            if (_sceneBannerRoot != null) _sceneBannerRoot.SetActive(false);
            RefreshSceneUi();
            RefreshContactsUi();
            RefreshWorldAffairsUi();
            RefreshComplianceUi();
            RefreshNpcIntelUi();
            RefreshFieldRigsUi();
            RefreshSiteBuilderUi();
        }

        /// <summary>
        /// Applies the full `scenes` panel keyframe (or `null` when the player is no longer in any scene).
        /// </summary>
        public void ApplyScenesPanel(JsonNode data)
        {
            if (data == null || data.IsNull || !data.IsObject || !data.ContainsKey("id"))
            {
                _scene = null;
                _lastTurnAlertKey = -1;
                RefreshSceneUi();
                return;
            }

            var st = new ActiveRpSceneState
            {
                Id = data.Long("id", 0),
                Title = data.Str("title", string.Empty),
                Kind = data.Str("kind", string.Empty),
                Mode = data.Str("mode", string.Empty),
                Status = data.Str("status", "active"),
                Round = data.Int("round", 1),
                Turn = data.Int("turn", 0),
                CurrentActor = MushProtocol.ParseObjRef(data["current_actor"]),
                Facilitator = MushProtocol.ParseObjRef(data["facilitator"]),
                Anchor = MushProtocol.ParseObjRef(data["anchor"]),
                HasFullKeyframe = true
            };

            ParseObjRefArray(data["participants"].AsArray(), st.Participants);
            ParseObjRefArray(data["observers"].AsArray(), st.Observers);

            _scene = st;
            CheckLocalTurnTransition();
            RefreshSceneUi();
        }

        /// <summary>
        /// Applies the lightweight `RoomView.ambient["scene"]` glance when walking into a room with an active scene.
        /// Never overwrites a full `scenes` keyframe of the same scene ID.
        /// </summary>
        public void ApplyRoomSceneGlance(MushSceneAmbient glance)
        {
            if (glance == null)
            {
                if (_scene != null && !_scene.HasFullKeyframe)
                {
                    _scene = null;
                    RefreshSceneUi();
                }
                return;
            }

            if (_scene != null && _scene.HasFullKeyframe && _scene.Id == glance.Id)
            {
                _scene.Status = glance.Status;
                _scene.Round = glance.Round;
                _scene.Turn = glance.Turn;
                _scene.CurrentActor = glance.CurrentActor;
            }
            else
            {
                _scene = new ActiveRpSceneState
                {
                    Id = glance.Id,
                    Title = glance.Title,
                    Kind = glance.Kind,
                    Mode = glance.Mode,
                    Status = glance.Status,
                    Round = glance.Round,
                    Turn = glance.Turn,
                    CurrentActor = glance.CurrentActor,
                    HasFullKeyframe = false
                };
            }

            CheckLocalTurnTransition();
            RefreshSceneUi();
        }

        /// <summary>
        /// Applies the live `tactics.contacts` signal-propagation ledger panel frame.
        /// </summary>
        public void ApplySignalContactsPanel(JsonNode data)
        {
            _contacts.Clear();
            _contactsTruncated = false;
            if (data != null && data.IsObject)
            {
                _contactsTruncated = data.Bool("truncated", false);
                var rows = data["rows"].AsArray();
                if (rows != null)
                {
                    int cap = Math.Min(rows.Count, 256);
                    for (int i = 0; i < cap; i++)
                    {
                        var r = rows[i];
                        if (!r.IsObject) continue;
                        string id = r.Str("id", string.Empty);
                        if (string.IsNullOrEmpty(id)) continue;
                        _contacts.Add(new SignalContactLedgerRow
                        {
                            Id = id,
                            Gen = r["gen"].Kind == JsonKind.String ? r.Str("gen", "0") : r.Int("gen", 0).ToString(),
                            Rev = r["rev"].Kind == JsonKind.String ? r.Str("rev", "0") : r.Int("rev", 0).ToString(),
                            State = r.Str("state", string.Empty),
                            Age = r.Str("age", string.Empty),
                            Band = r.Str("band", string.Empty),
                            Source = r.Str("source", string.Empty)
                        });
                    }
                }
            }
            RefreshContactsUi();
        }

        public void InspectContactById(string rawContactId)
        {
            if (!MushProtocol.TryValidateSafeCommandToken(rawContactId, out string safeId, maxLen: 24))
                return;
            _selectedContactId = safeId;
            _contactInspectLines.Clear();
            _capturingContactInspect = true;
            _contactInspectExpiresAt = Time.unscaledTime + 2.5f;
            if (_contactDetailText != null)
                _contactDetailText.text = $"Querying light-delay contact dossier for <b>{MushProtocol.EscapeUnityRichText(safeId)}</b>...";
            RefreshContactsUi();
            OnCommandRequested?.Invoke($"+contact {safeId}");
        }

        public bool IngestRecapLineOnly(string plainLine)
        {
            if (string.IsNullOrWhiteSpace(plainLine)) return false;
            if (_sceneNpcIntel.IngestOutput(plainLine))
            {
                RefreshNpcIntelUi();
                return true;
            }
            return false;
        }

        public bool IngestServerOutputScoped(
            string plainLine,
            string richMarkup,
            bool allowWorldAffairs,
            bool allowCompliance,
            bool allowSceneNpcIntel,
            bool allowFieldRigs,
            bool allowSiteBuilder)
        {
            return IngestServerOutputScoped(
                plainLine, richMarkup,
                allowWorldAffairs, false,
                allowCompliance, false,
                allowSceneNpcIntel, false,
                allowFieldRigs, false,
                allowSiteBuilder, false,
                out _, out _);
        }

        /// <summary>
        /// Review B-165 &amp; B-189: Tracks per-family silent-query consumption (preventing cross-family
        /// suppression) and reports whether the line was consumed by a player-authored Sys stream
        /// (`+jobs`/`+job` or `+intel`/`+recap`) so chat-offer scraping stays fenced.
        /// </summary>
        public bool IngestServerOutputScoped(
            string plainLine,
            string richMarkup,
            bool allowWorldAffairs, bool silentWorldAffairs,
            bool allowCompliance, bool silentCompliance,
            bool allowSceneNpcIntel, bool silentSceneNpcIntel,
            bool allowFieldRigs, bool silentFieldRigs,
            bool allowSiteBuilder, bool silentSiteBuilder,
            out bool consumedBySilent,
            out bool consumedByPlayerAuthored)
        {
            consumedBySilent = false;
            consumedByPlayerAuthored = false;
            if (string.IsNullOrWhiteSpace(plainLine)) return false;

            bool consumed = false;
            if (allowWorldAffairs && _worldAffairs.IngestOutput(plainLine))
            {
                RefreshWorldAffairsUi();
                consumed = true;
                if (silentWorldAffairs) consumedBySilent = true;
            }
            if (allowCompliance)
            {
                bool wasPlayerAuthored = _compliance.IsInPlayerAuthoredStream;
                if (_compliance.IngestOutput(plainLine))
                {
                    RefreshComplianceUi();
                    consumed = true;
                    if (silentCompliance) consumedBySilent = true;
                    if (wasPlayerAuthored || _compliance.IsInPlayerAuthoredStream)
                        consumedByPlayerAuthored = true;
                }
            }
            if (allowSceneNpcIntel)
            {
                bool wasPlayerAuthored = _sceneNpcIntel.IsInPlayerAuthoredStream;
                if (_sceneNpcIntel.IngestOutput(plainLine))
                {
                    RefreshNpcIntelUi();
                    consumed = true;
                    if (silentSceneNpcIntel) consumedBySilent = true;
                    if (wasPlayerAuthored || _sceneNpcIntel.IsInPlayerAuthoredStream)
                        consumedByPlayerAuthored = true;
                }
            }
            if (allowFieldRigs && _fieldRigs.IngestOutput(plainLine))
            {
                RefreshFieldRigsUi();
                consumed = true;
                if (silentFieldRigs) consumedBySilent = true;
            }
            if (allowSiteBuilder && _siteBuilder.IngestOutput(plainLine))
            {
                RefreshSiteBuilderUi();
                consumed = true;
                if (silentSiteBuilder) consumedBySilent = true;
            }

            if (!_capturingContactInspect) return consumed;
            if (Application.isPlaying && Time.unscaledTime > _contactInspectExpiresAt)
            {
                _capturingContactInspect = false;
                return consumed;
            }
            string formatted = !string.IsNullOrEmpty(richMarkup) ? richMarkup : MushProtocol.EscapeUnityRichText(plainLine);
            _contactInspectLines.Add(formatted);
            while (_contactInspectLines.Count > 6)
                _contactInspectLines.RemoveAt(0);
            if (_contactDetailText != null)
                _contactDetailText.text = string.Join("\n", _contactInspectLines);
            return true;
        }

        public void IngestServerOutput(string plainLine, string richMarkup)
        {
            IngestServerOutputScoped(plainLine, richMarkup, true, true, true, true, true);
        }

        private void RefreshSiteBuilderUi()
        {
            var snap = _siteBuilder.Snapshot;
            if (_buildListText != null)
            {
                if (snap.Proposals.Count == 0)
                {
                    _buildListText.text = !string.IsNullOrEmpty(snap.StatusNotice)
                        ? MushProtocol.EscapeUnityRichText(snap.StatusNotice)
                        : "No active site proposals yet. Enter a kind & brief below to start one.";
                }
                else
                {
                    var sb = new StringBuilder(256);
                    int lim = Math.Min(snap.Proposals.Count, 8);
                    for (int i = 0; i < lim; i++)
                    {
                        var p = snap.Proposals[i];
                        sb.AppendLine($"• <b>#{MushProtocol.EscapeUnityRichText(p.Id)}</b> <color=#66EECC>[{MushProtocol.EscapeUnityRichText(p.Status)}]</color> — {MushProtocol.EscapeUnityRichText(p.Summary)}");
                    }
                    _buildListText.text = sb.ToString().TrimEnd();
                }
            }

            var sel = snap.Selected;
            if (sel != null && sel.Id != _buildAnswerFor)
            {
                // One box serves every proposal: words for the last one must not go to this one.
                if (_buildAnswerFor.Length > 0 && _buildAnswerInput != null) _buildAnswerInput.text = string.Empty;
                _buildAnswerFor = sel.Id;
            }
            if (_buildDetailText != null)
            {
                if (sel == null)
                {
                    _buildDetailText.text = "Click INSPECT LATEST to view proposal details, validator findings, and agent questions.";
                }
                else
                {
                    var sb = new StringBuilder(384);
                    sb.AppendLine($"<b>Proposal #{MushProtocol.EscapeUnityRichText(sel.Id)}</b> <color=#FFE28A>[{MushProtocol.EscapeUnityRichText(sel.Status)}]</color> — {MushProtocol.EscapeUnityRichText(sel.Meta)}");
                    if (!string.IsNullOrEmpty(sel.Brief)) sb.AppendLine(MushProtocol.EscapeUnityRichText(sel.Brief));
                    if (!string.IsNullOrEmpty(sel.PackLine)) sb.AppendLine($"<color=#88DDFF>{MushProtocol.EscapeUnityRichText(sel.PackLine)}</color>");
                    if (sel.Questions.Count > 0)
                    {
                        sb.AppendLine("<color=#66EEAA><b>QUESTIONS:</b></color>");
                        for (int i = 0; i < sel.Questions.Count; i++)
                        {
                            var q = sel.Questions[i];
                            sb.AppendLine($"  {q.Number}. {MushProtocol.EscapeUnityRichText(q.Text)} — {MushProtocol.EscapeUnityRichText(q.Answer)}");
                        }
                    }
                    if (sel.Findings.Count > 0)
                        sb.AppendLine($"<color=#FFAA66>Findings ({sel.BlockingFindings} blocking): {MushProtocol.EscapeUnityRichText(sel.Findings[0])}</color>");
                    _buildDetailText.text = sb.ToString().TrimEnd();
                }
            }
            if (_buildGoBtn != null)
                _buildGoBtn.interactable = sel != null && string.Equals(sel.Status, "ready", StringComparison.OrdinalIgnoreCase);
            if (_buildWithdrawBtn != null)
                _buildWithdrawBtn.interactable = sel != null;
        }

        private void RefreshFieldRigsUi()
        {
            var snap = _fieldRigs.Snapshot;

            if (_fieldSelectionText != null)
                _fieldSelectionText.text = $"Bearing: {_selectedBearing.ToUpperInvariant()}  |  Party: {_selectedPartyLetter}";

            if (_fieldSummaryText != null)
            {
                var sb = new StringBuilder(256);
                if (snap.InField)
                {
                    sb.AppendLine($"<color=#FFCC66><b>FIELD #{MushProtocol.EscapeUnityRichText(snap.FieldOrdinal)} OPEN</b></color> on <b>{MushProtocol.EscapeUnityRichText(snap.FieldSite)}</b>");
                    if (!string.IsNullOrEmpty(snap.MyPartyLetter))
                        sb.AppendLine($"Your party: <b>{MushProtocol.EscapeUnityRichText(snap.MyPartyLetter)}</b> · Parties on ground: <b>{snap.PartiesCount}</b>");
                }
                else
                {
                    sb.AppendLine(!string.IsNullOrEmpty(snap.FieldNotice)
                        ? MushProtocol.EscapeUnityRichText(snap.FieldNotice)
                        : "No active tactical ground field holds a party of yours.");
                }
                if (snap.FriendlyFireVoidPending)
                    sb.AppendLine($"<color=#FF6E7A><b>FRIENDLY FIRE ALERT:</b> {MushProtocol.EscapeUnityRichText(snap.FriendlyFireAlert)}</color>");
                if (snap.PartyMarks.Count > 0)
                {
                    sb.Append("Marks: ");
                    for (int i = 0; i < snap.PartyMarks.Count; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        var m = snap.PartyMarks[i];
                        sb.Append($"{MushProtocol.EscapeUnityRichText(m.PartyLetter)}={MushProtocol.EscapeUnityRichText(m.Mark)}");
                    }
                    sb.AppendLine();
                }
                _fieldSummaryText.text = sb.ToString().TrimEnd();
            }
            if (_fieldVoidBtn != null)
                _fieldVoidBtn.interactable = snap.FriendlyFireVoidPending;
            // These two open a field. Inside one the server refuses the fire, and reads N, E, S and W as parties.
            if (_fieldMarkHostileBtn != null) _fieldMarkHostileBtn.interactable = !snap.InField;
            if (_fieldOpenFireBtn != null) _fieldOpenFireBtn.interactable = !snap.InField;
            // These mark a party of the field. Outside one the server reads E as east, and HOSTILE opens a field.
            foreach (var btn in _partyMarkBtns) btn.interactable = snap.InField;

            if (_rigsSummaryText != null)
            {
                var sb = new StringBuilder(384);
                if (snap.Rigs.Count == 0)
                {
                    sb.AppendLine(!string.IsNullOrEmpty(snap.RigsNotice)
                        ? MushProtocol.EscapeUnityRichText(snap.RigsNotice)
                        : "No Dray-P terrain rigs detected. Dock a Dray-P or click REFRESH.");
                }
                else
                {
                    for (int i = 0; i < snap.Rigs.Count; i++)
                    {
                        var r = snap.Rigs[i];
                        string selTag = r.Slot == _selectedRigSlot ? "<color=#FFEE66>▸</color> " : "• ";
                        if (r.IsEmpty)
                            sb.AppendLine($"{selTag}<b>Rig {r.Slot}:</b> <color=#8EB0CA>Empty slot</color>");
                        else if (r.LeaseStatus == "relay_cargo")
                            sb.AppendLine($"• <b>{MushProtocol.EscapeUnityRichText(r.Mark)}</b> <color=#66CCFF>[CARGO]</color> · {MushProtocol.EscapeUnityRichText(r.LeaseDetail)}");
                        else if (r.LeaseStatus == "unlisted")
                            sb.AppendLine($"• <b>Rig ?: {MushProtocol.EscapeUnityRichText(r.Mark)}</b> <color=#FFAA55>[UNLISTED]</color> · {MushProtocol.EscapeUnityRichText(r.Where)} · {MushProtocol.EscapeUnityRichText(r.LeaseDetail)}");
                        else
                            sb.AppendLine($"{selTag}<b>Rig {r.Slot}: {MushProtocol.EscapeUnityRichText(r.Mark)}</b> <color=#66EEAA>[{r.ChargePct}%]</color> · {MushProtocol.EscapeUnityRichText(r.Where)} · {MushProtocol.EscapeUnityRichText(r.LeaseDetail)} · Hopper: {MushProtocol.EscapeUnityRichText(r.Hopper)}");
                    }
                }
                if (!string.IsNullOrEmpty(snap.PendingLeasePreviewText))
                    sb.AppendLine($"<color=#FFEE88>Lease preview: {MushProtocol.EscapeUnityRichText(snap.PendingLeasePreviewText)}</color>");
                if (!string.IsNullOrEmpty(snap.PendingReturnPreviewText))
                    sb.AppendLine($"<color=#FF9999>Return preview: {MushProtocol.EscapeUnityRichText(snap.PendingReturnPreviewText)}</color>");
                _rigsSummaryText.text = sb.ToString().TrimEnd();
            }
            if (_rigSlotCycleBtnLabel != null)
                _rigSlotCycleBtnLabel.text = $"SLOT #{_selectedRigSlot}";
            if (_rigBoardBtnLabel != null)
                _rigBoardBtnLabel.text = $"BOARD #{_selectedRigSlot}";
            if (_rigLeaveBtnLabel != null)
                _rigLeaveBtnLabel.text = $"LEAVE #{_selectedRigSlot}";
            if (_rigReturnBtnLabel != null)
                _rigReturnBtnLabel.text = $"RET #{_selectedRigSlot}";
            if (_rigSignLeaseBtn != null)
                _rigSignLeaseBtn.interactable = !string.IsNullOrEmpty(snap.PendingLeasePreviewCmd);
            if (_rigConfirmReturnBtn != null)
                _rigConfirmReturnBtn.interactable = snap.PendingReturnSlot > 0;
            if (_rigQuietBtnLabel != null)
                _rigQuietBtnLabel.text = snap.QuietSoundings ? "UNMUTE" : "MUTE SND";
        }

        private void RefreshNpcIntelUi()
        {
            var snap = _sceneNpcIntel.Snapshot;

            if (_intelLogText != null)
            {
                if (snap.IntelRecords.Count == 0)
                {
                    _intelLogText.text = !string.IsNullOrEmpty(snap.IntelNotice)
                        ? MushProtocol.EscapeUnityRichText(snap.IntelNotice)
                        : "Click REFRESH to debrief your NPC informants and readable faction intel pools.";
                }
                else
                {
                    var sb = new StringBuilder(384);
                    if (!string.IsNullOrEmpty(snap.IntelHeader))
                        sb.AppendLine($"<color=#66EECC><b>{MushProtocol.EscapeUnityRichText(snap.IntelHeader)}</b></color>");
                    int lim = Math.Min(snap.IntelRecords.Count, 8);
                    for (int i = 0; i < lim; i++)
                    {
                        var r = snap.IntelRecords[i];
                        string roomPart = !string.IsNullOrEmpty(r.Room) ? $" in {MushProtocol.EscapeUnityRichText(r.Room)}" : string.Empty;
                        string poolPart = !string.IsNullOrEmpty(r.FactionPool) ? $" <color=#66EEAA>[to {MushProtocol.EscapeUnityRichText(r.FactionPool)}]</color>" : string.Empty;
                        sb.AppendLine($"• <color=#8EB0CA>{MushProtocol.EscapeUnityRichText(r.Ago)} ago</color> <b>{MushProtocol.EscapeUnityRichText(r.Subject)}</b> [{MushProtocol.EscapeUnityRichText(r.Kind)}]{roomPart}: {MushProtocol.EscapeUnityRichText(r.Detail)} <color=#88AABB>({MushProtocol.EscapeUnityRichText(r.Provenance)})</color>{poolPart}");
                    }
                    _intelLogText.text = sb.ToString().TrimEnd();
                }
            }

            if (_npcRelationshipText != null)
            {
                var rel = snap.Relationship;
                if (!rel.HasData)
                {
                    _npcRelationshipText.text = !string.IsNullOrEmpty(rel.Notice)
                        ? MushProtocol.EscapeUnityRichText(rel.Notice)
                        : "Enter a present NPC name to privately inspect Familiarity, Trust, Disposition, and Faction Standing.";
                }
                else
                {
                    var sb = new StringBuilder(256);
                    string who = !string.IsNullOrEmpty(rel.TargetNpc) ? rel.TargetNpc : "Present NPC";
                    sb.AppendLine($"<b>{MushProtocol.EscapeUnityRichText(who)}</b>");
                    sb.AppendLine($"• Familiarity: <color=#66EECC><b>{MushProtocol.EscapeUnityRichText(rel.Familiarity)}</b></color>");
                    sb.AppendLine($"• Trust: <color=#66EEAA><b>{MushProtocol.EscapeUnityRichText(rel.Trust)}</b></color>");
                    sb.AppendLine($"• Disposition: <color=#FFCC66><b>{MushProtocol.EscapeUnityRichText(rel.Disposition)}</b></color>");
                    if (!string.IsNullOrEmpty(rel.FactionName))
                        sb.AppendLine($"• Standing ({MushProtocol.EscapeUnityRichText(rel.FactionName)}): <b>{MushProtocol.EscapeUnityRichText(rel.FactionStandingBand)}</b>");
                    if (!string.IsNullOrEmpty(rel.Notice))
                        sb.AppendLine($"<color=#8EB0CA>{MushProtocol.EscapeUnityRichText(rel.Notice)}</color>");
                    _npcRelationshipText.text = sb.ToString().TrimEnd();
                }
            }

            if (_npcLoreText != null)
            {
                if (!string.IsNullOrEmpty(snap.LoreNotice))
                {
                    _npcLoreText.text = MushProtocol.EscapeUnityRichText(snap.LoreNotice);
                }
                else if (snap.LoreLines.Count > 0)
                {
                    var sb = new StringBuilder(256);
                    for (int i = 0; i < snap.LoreLines.Count; i++)
                        sb.AppendLine(MushProtocol.EscapeUnityRichText(snap.LoreLines[i]));
                    _npcLoreText.text = sb.ToString().TrimEnd();
                }
                else
                {
                    _npcLoreText.text = "Enter a present NPC name and exact lore topic to query public or trust-gated facts.";
                }
            }
        }

        private void RefreshWorldAffairsUi()
        {
            var snap = _worldAffairs.Snapshot;

            if (_factionsHeaderText != null)
            {
                _factionsHeaderText.text = $"CORRIDOR FACTIONS: {snap.Factions.Count}  |  ACTIVE CLOCKS: {snap.Clocks.Count}  (CLICK FACTION FOR DOSSIER)";
            }

            // 1. Factions & Standing rows
            int shownFac = Mathf.Min(snap.Factions.Count, _factionRowPool.Count);
            for (int i = 0; i < shownFac; i++)
            {
                var fac = snap.Factions[i];
                var slot = _factionRowPool[i];
                bool selected = !string.IsNullOrEmpty(snap.SelectedFactionName) &&
                                string.Equals(snap.SelectedFactionName, fac.Name, StringComparison.OrdinalIgnoreCase);

                string memberBadge = fac.IsMember
                    ? $" <color=#66EEAA>[{MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(fac.MemberTitle) ? "Member" : fac.MemberTitle)}]</color>"
                    : string.Empty;
                string countPart = fac.KnownMembers > 0 ? $" <color=#88AABB>({fac.KnownMembers})</color>" : string.Empty;
                string standPart;
                float fillRatio;
                Color fillCol;
                if (fac.HasStanding)
                {
                    string hex = TacSimWorldAffairsState.StandingColorHex(fac.StandingScore, fac.StandingBand);
                    string signed = fac.StandingScore >= 0 ? $"+{fac.StandingScore}" : fac.StandingScore.ToString();
                    standPart = $"  —  <color={hex}><b>{MushProtocol.EscapeUnityRichText(fac.StandingBand)} ({signed})</b></color>";
                    fillRatio = TacSimWorldAffairsState.NormalizeStandingRatio(fac.StandingScore);
                    if (!ColorUtility.TryParseHtmlString(hex, out fillCol))
                        fillCol = new Color(0.45f, 0.85f, 0.90f, 1f);
                }
                else
                {
                    standPart = "  —  <color=#88A0B8>Standing unknown</color>";
                    fillRatio = 0.5f;
                    fillCol = new Color(0.42f, 0.54f, 0.66f, 0.85f);
                }

                slot.FactionName = fac.Name;
                slot.Label.text = $"<b>{MushProtocol.EscapeUnityRichText(fac.Name)}</b>{countPart}{memberBadge}{standPart}";
                if (slot.MeterFill != null)
                    slot.MeterFill.anchorMax = new Vector2(Mathf.Clamp01(fillRatio), 1f);
                if (slot.MeterFillImage != null)
                    slot.MeterFillImage.color = fillCol;
                slot.Background.color = selected
                    ? new Color(0.16f, 0.36f, 0.48f, 0.98f)
                    : new Color(0.07f, 0.14f, 0.22f, 0.94f);
                if (!slot.Root.activeSelf) slot.Root.SetActive(true);
            }
            for (int i = shownFac; i < _factionRowPool.Count; i++)
            {
                if (_factionRowPool[i].Root.activeSelf) _factionRowPool[i].Root.SetActive(false);
            }
            if (_factionsEmptyText != null)
                _factionsEmptyText.gameObject.SetActive(shownFac == 0);

            // 2. Segmented Progress Clocks
            int shownClk = Mathf.Min(snap.Clocks.Count, _clockRowPool.Count);
            for (int i = 0; i < shownClk; i++)
            {
                var clk = snap.Clocks[i];
                var slot = _clockRowPool[i];
                float ratio = clk.Ratio;
                Color pipFill = clk.Completed || ratio >= 0.75f
                    ? new Color(0.95f, 0.38f, 0.42f, 1f)
                    : (ratio >= 0.50f ? new Color(0.96f, 0.74f, 0.28f, 1f) : new Color(0.32f, 0.86f, 0.92f, 1f));
                string countHex = clk.Completed || ratio >= 0.75f ? "#FF7782" : (ratio >= 0.50f ? "#FFD066" : "#66EEFF");

                slot.Label.text = $"<b>{MushProtocol.EscapeUnityRichText(clk.Title)}</b>  <color={countHex}><b>{clk.Filled}/{clk.Segments}</b></color>  <color=#8FB2CC>— {MushProtocol.EscapeUnityRichText(clk.Faction)}</color>";
                int segs = Mathf.Clamp(clk.Segments, 1, MaxClockPips);
                for (int p = 0; p < MaxClockPips; p++)
                {
                    bool vis = p < segs;
                    if (slot.Pips[p].gameObject.activeSelf != vis)
                        slot.Pips[p].gameObject.SetActive(vis);
                    if (vis)
                        slot.Pips[p].color = p < clk.Filled ? pipFill : new Color(0.08f, 0.14f, 0.22f, 0.92f);
                }
                if (!slot.Root.activeSelf) slot.Root.SetActive(true);
            }
            for (int i = shownClk; i < _clockRowPool.Count; i++)
            {
                if (_clockRowPool[i].Root.activeSelf) _clockRowPool[i].Root.SetActive(false);
            }
            if (_clocksEmptyText != null)
                _clocksEmptyText.gameObject.SetActive(shownClk == 0);

            // 3. Selected Faction Dossier + Standing Cause Receipts
            if (_factionDossierText != null)
            {
                if (string.IsNullOrEmpty(snap.SelectedFactionName))
                {
                    _factionDossierText.text = "Select any faction on the left to inspect its charter, known members, holdings, and recent standing receipts.";
                }
                else
                {
                    var sb = new StringBuilder(384);
                    sb.AppendLine($"<color=#66EECC><b>{MushProtocol.EscapeUnityRichText(snap.SelectedFactionName.ToUpperInvariant())} — DOSSIER</b></color>");
                    if (snap.SelectedFactionDossierLines.Count == 0)
                    {
                        sb.AppendLine("Fetching faction dossier...");
                    }
                    else
                    {
                        int lim = Math.Min(snap.SelectedFactionDossierLines.Count, 7);
                        for (int i = 0; i < lim; i++)
                            sb.AppendLine(MushProtocol.EscapeUnityRichText(snap.SelectedFactionDossierLines[i]));
                    }

                    if (snap.SelectedFactionReceipts.Count > 0)
                    {
                        sb.AppendLine("<color=#FFCC66><b>RECENT STANDING RECEIPTS:</b></color>");
                        int rlim = Math.Min(snap.SelectedFactionReceipts.Count, 5);
                        for (int i = 0; i < rlim; i++)
                        {
                            var r = snap.SelectedFactionReceipts[i];
                            string dc = r.Delta >= 0 ? "#66EEAA" : "#FF6E7A";
                            string ds = r.Delta >= 0 ? $"+{r.Delta}" : r.Delta.ToString();
                            string vt = r.Voided ? " <color=#8899AA>(voided)</color>" : string.Empty;
                            sb.AppendLine($"  <color={dc}><b>{ds}</b></color> {MushProtocol.EscapeUnityRichText(r.Reason)} <color=#88AABB>[{MushProtocol.EscapeUnityRichText(r.Cause)}]</color>{vt}");
                        }
                    }
                    _factionDossierText.text = sb.ToString().TrimEnd();
                }
            }

            // 4. Isidis Operation Card + Tank Farm Progress Bar + 1-click Operation Work
            var op = snap.Operation;
            if (_operationSummaryText != null)
            {
                if (!op.HasData)
                {
                    _operationSummaryText.text = "Click REFRESH to inspect the Isidis Concession operation, clocks, and import duty terms.";
                }
                else
                {
                    var sb = new StringBuilder(384);
                    string badge = op.IsActive
                        ? $"<color=#FF7782><b>[LIVE OPERATION #{MushProtocol.EscapeUnityRichText(op.OperationId)}]</b></color>"
                        : "<color=#88CCEE><b>[STANDBY]</b></color>";
                    sb.AppendLine($"{badge} {MushProtocol.EscapeUnityRichText(op.Headline)}");
                    if (!string.IsNullOrEmpty(op.WindowLine))
                        sb.AppendLine($"<color=#FFEE88>{MushProtocol.EscapeUnityRichText(op.WindowLine)}</color>");
                    if (!string.IsNullOrEmpty(op.Stake))
                        sb.AppendLine(MushProtocol.EscapeUnityRichText(op.Stake));
                    for (int i = 0; i < op.Clocks.Count; i++)
                    {
                        var oc = op.Clocks[i];
                        sb.AppendLine($"• <b>{MushProtocol.EscapeUnityRichText(oc.Title)}</b> ({MushProtocol.EscapeUnityRichText(oc.Faction)}): <color=#66EEFF><b>{oc.Filled}/{oc.Segments}</b></color>");
                    }
                    if (!string.IsNullOrEmpty(op.HolderLine))
                        sb.AppendLine($"<color=#99C2DC>{MushProtocol.EscapeUnityRichText(op.HolderLine)}</color>");
                    _operationSummaryText.text = sb.ToString().TrimEnd();
                }
            }

            if (_tankFarmMeterRoot != null)
            {
                bool showTank = op.HasData && op.TankFarmThresholdT > 0;
                _tankFarmMeterRoot.SetActive(showTank);
                if (showTank)
                {
                    float frac = op.TankFarmCurrentT >= 0
                        ? Mathf.Clamp01((float)op.TankFarmCurrentT / op.TankFarmThresholdT)
                        : 0f;
                    if (_tankFarmFill != null) _tankFarmFill.anchorMax = new Vector2(frac, 1f);
                    if (_tankFarmLabel != null)
                    {
                        string curTxt = op.TankFarmCurrentT >= 0 ? op.TankFarmCurrentT.ToString() : "—";
                        _tankFarmLabel.text = $"OCCATOR TANK FARM ({op.TankFarmGood.ToUpperInvariant()}): {curTxt} / {op.TankFarmThresholdT} t";
                    }
                }
            }

            int shownWork = Mathf.Min(op.OpenWork.Count, _opWorkPool.Count);
            for (int i = 0; i < shownWork; i++)
            {
                var offer = op.OpenWork[i];
                var slot = _opWorkPool[i];
                slot.BoundOffer = offer;
                ShowOpWorkLabel(slot, false);
                _twice.Redrawn(OpWorkGoCommand(offer), offer.Pay, waits => ShowOpWorkLabel(slot, waits));
                if (!slot.Root.activeSelf) slot.Root.SetActive(true);
            }
            for (int i = shownWork; i < _opWorkPool.Count; i++)
            {
                if (_opWorkPool[i].Root.activeSelf) _opWorkPool[i].Root.SetActive(false);
            }

            // 5. Corridor Territory Holdings
            int shownTerr = Mathf.Min(snap.Territories.Count, _territoryRowPool.Count);
            for (int i = 0; i < shownTerr; i++)
            {
                var region = snap.Territories[i];
                var slot = _territoryRowPool[i];
                bool contested = region.IsContested;
                string statusText;
                if (region.IsUnclaimed)
                {
                    statusText = "<color=#889EB2>Unclaimed</color>";
                }
                else
                {
                    var parts = new List<string>(region.Holdings.Count);
                    for (int h = 0; h < region.Holdings.Count; h++)
                    {
                        var hd = region.Holdings[h];
                        string kTxt = string.IsNullOrEmpty(hd.Kind) ? string.Empty : $" ({MushProtocol.EscapeUnityRichText(hd.Kind)})";
                        string cTxt = hd.ContestedBy.Count > 0
                            ? $" <color=#FFAA55><b>[CONTESTED: {MushProtocol.EscapeUnityRichText(string.Join(", ", hd.ContestedBy))}]</b></color>"
                            : string.Empty;
                        parts.Add($"{MushProtocol.EscapeUnityRichText(hd.Holder)}{kTxt}{cTxt}");
                    }
                    statusText = string.Join("; ", parts);
                }

                slot.Label.text = $"<b>{MushProtocol.EscapeUnityRichText(region.Name)}</b> — {statusText}";
                slot.Background.color = contested
                    ? new Color(0.24f, 0.16f, 0.10f, 0.96f)
                    : new Color(0.07f, 0.13f, 0.21f, 0.94f);
                if (!slot.Root.activeSelf) slot.Root.SetActive(true);
            }
            for (int i = shownTerr; i < _territoryRowPool.Count; i++)
            {
                if (_territoryRowPool[i].Root.activeSelf) _territoryRowPool[i].Root.SetActive(false);
            }
            if (_territoryEmptyText != null)
                _territoryEmptyText.gameObject.SetActive(shownTerr == 0);

            // 6. Corridor Chronicle Timeline
            if (_chronicleHeaderText != null)
            {
                _chronicleHeaderText.text = snap.ChronicleArchivePage < 0
                    ? $"CORRIDOR CHRONICLE (RECENT · {snap.Chronicle.Count})"
                    : $"CORRIDOR CHRONICLE (ARCHIVE PAGE {snap.ChronicleArchivePage} · {snap.Chronicle.Count})";
            }
            if (_chronicleNewerBtn != null)
                _chronicleNewerBtn.gameObject.SetActive(snap.ChronicleArchivePage > 0);

            if (_chronicleBodyText != null)
            {
                if (snap.Chronicle.Count == 0)
                {
                    _chronicleBodyText.text = !string.IsNullOrEmpty(snap.ChronicleNotice)
                        ? MushProtocol.EscapeUnityRichText(snap.ChronicleNotice)
                        : "No chronicle events loaded yet. Click RECENT to view Corridor history.";
                }
                else
                {
                    var sb = new StringBuilder(512);
                    if (!string.IsNullOrEmpty(snap.ChronicleNotice))
                        sb.AppendLine($"<color=#88CCEE>{MushProtocol.EscapeUnityRichText(snap.ChronicleNotice)}</color>");
                    int lim = Math.Min(snap.Chronicle.Count, 8);
                    for (int i = 0; i < lim; i++)
                    {
                        var ev = snap.Chronicle[i];
                        string ent = ev.Entities.Count > 0
                            ? $" <color=#88BBCC>[{MushProtocol.EscapeUnityRichText(string.Join(", ", ev.Entities))}]</color>"
                            : string.Empty;
                        if (ev.Retconned)
                            sb.AppendLine($"• <color=#788C9E>{MushProtocol.EscapeUnityRichText(ev.Summary)} (retconned)</color>{ent}");
                        else
                            sb.AppendLine($"• {MushProtocol.EscapeUnityRichText(ev.Summary)}{ent}");
                    }
                    _chronicleBodyText.text = sb.ToString().TrimEnd();
                }
            }
        }

        /// <summary>What a fine costs. The offense's own line on the same record names it. Empty when it was not read.</summary>
        private string FineAmount(string fineId)
        {
            var lines = _compliance.Snapshot.Offenses.ConvertAll(o => $"{o.Polity}: {o.Detail}");
            var fine = TacSimEconomyParsers.ParseDebtLines(lines, out _).Find(d => d.Id == fineId);
            return fine != null ? fine.AmountText : string.Empty;
        }

        private void RefreshComplianceUi()
        {
            var snap = _compliance.Snapshot;
            _firstUnpaidFineId = string.Empty;

            if (_recordSummaryText != null)
            {
                if (!snap.HasRecordData)
                {
                    _recordSummaryText.text = "Click REFRESH to inspect proven offenses, restrictions, and impounds.";
                }
                else
                {
                    var sb = new StringBuilder(384);
                    for (int i = 0; i < snap.ImpoundedHulls.Count; i++)
                        sb.AppendLine($"<color=#FF6674><b>[IMPOUNDED CORE]</b></color> {MushProtocol.EscapeUnityRichText(snap.ImpoundedHulls[i])}");
                    for (int i = 0; i < snap.Restrictions.Count; i++)
                    {
                        var r = snap.Restrictions[i];
                        if (string.IsNullOrEmpty(_firstUnpaidFineId) && r.UnpaidFineIds.Count > 0)
                            _firstUnpaidFineId = r.UnpaidFineIds[0];
                        sb.AppendLine($"<color=#FFAA55><b>[RESTRICTED: {MushProtocol.EscapeUnityRichText(r.Polity)}]</b></color> {MushProtocol.EscapeUnityRichText(r.Detail)}");
                    }
                    for (int i = 0; i < Math.Min(snap.Offenses.Count, 3); i++)
                    {
                        var o = snap.Offenses[i];
                        sb.AppendLine($"• <b>{MushProtocol.EscapeUnityRichText(o.Polity)}:</b> {MushProtocol.EscapeUnityRichText(o.Detail)}");
                    }
                    if (snap.Offenses.Count == 0 && snap.Restrictions.Count == 0 && snap.ImpoundedHulls.Count == 0)
                        sb.AppendLine("<color=#66EEAA><b>CLEAN RECORD</b></color> — No proven offenses or restrictions in force.");
                    _recordSummaryText.text = sb.ToString().TrimEnd();
                }
            }

            if (_payFirstFineBtn != null)
            {
                bool hasFine = !string.IsNullOrEmpty(_firstUnpaidFineId);
                _payFirstFineBtn.gameObject.SetActive(hasFine);
                string amount = hasFine ? FineAmount(_firstUnpaidFineId) : string.Empty;
                if (hasFine && _payFirstFineBtnLabel != null &&
                    !_twice.IsArmed(TacSimComplianceAndTicketsState.BuildPayFineCommand(_firstUnpaidFineId), amount))
                    _payFirstFineBtnLabel.text = amount.Length > 0
                        ? $"PAY FINE #{_firstUnpaidFineId} ({amount})"
                        : $"READ FINE #{_firstUnpaidFineId}";
            }

            if (_endUserSummaryText != null)
            {
                string badge = snap.EndUserStatus == EndUserRegistryStatus.Registered
                    ? $"<color=#66EEAA><b>[REGISTERED #{MushProtocol.EscapeUnityRichText(snap.EndUserAccountId)}]</b></color> "
                    : (snap.EndUserStatus == EndUserRegistryStatus.Suspended
                        ? "<color=#FF6674><b>[SUSPENDED]</b></color> "
                        : (snap.EndUserStatus == EndUserRegistryStatus.Unlisted ? "<color=#FFCC66><b>[UNLISTED]</b></color> " : string.Empty));
                string msg = string.IsNullOrEmpty(snap.EndUserMessage)
                    ? "Required to build or take delivery of a Class III core."
                    : MushProtocol.EscapeUnityRichText(snap.EndUserMessage);
                _endUserSummaryText.text = badge + msg;
            }
            if (_endUserActionBtn != null)
            {
                bool showApply = snap.EndUserStatus == EndUserRegistryStatus.Unlisted;
                _endUserActionBtn.gameObject.SetActive(showApply);
                if (showApply && _endUserActionBtnLabel != null)
                    _endUserActionBtnLabel.text = snap.EndUserPreviewArmed
                        ? $"CONFIRM REGISTRATION ({snap.EndUserFeeText})"
                        : "CHECK CLASS III ELIGIBILITY";
            }

            int shownTickets = Mathf.Min(snap.Tickets.Count, _ticketRowPool.Count);
            for (int i = 0; i < shownTickets; i++)
            {
                var t = snap.Tickets[i];
                var slot = _ticketRowPool[i];
                bool sel = snap.SelectedTicket != null && string.Equals(snap.SelectedTicket.Id, t.Id, StringComparison.Ordinal);
                slot.TicketId = t.Id;
                slot.Label.text = $"<b>#{MushProtocol.EscapeUnityRichText(t.Id)}</b> [{MushProtocol.EscapeUnityRichText(t.Queue)}] <color=#66EECC>{MushProtocol.EscapeUnityRichText(t.Status)}</color> · {MushProtocol.EscapeUnityRichText(t.Title)}";
                slot.Background.color = sel ? new Color(0.18f, 0.38f, 0.50f, 0.98f) : new Color(0.07f, 0.14f, 0.22f, 0.94f);
                if (!slot.Root.activeSelf) slot.Root.SetActive(true);
            }
            for (int i = shownTickets; i < _ticketRowPool.Count; i++)
                if (_ticketRowPool[i].Root.activeSelf) _ticketRowPool[i].Root.SetActive(false);
            if (_ticketsEmptyText != null)
            {
                _ticketsEmptyText.text = !string.IsNullOrEmpty(snap.TicketsNotice) ? snap.TicketsNotice : "No open support tickets.";
                _ticketsEmptyText.gameObject.SetActive(shownTickets == 0);
            }

            if (_ticketDetailText != null)
            {
                var sel = snap.SelectedTicket;
                if (sel == null)
                {
                    _ticketDetailText.text = "Select a support ticket on the left to inspect its comment trail.";
                }
                else
                {
                    var sb = new StringBuilder(384);
                    sb.AppendLine($"<color=#66EECC><b>TICKET #{MushProtocol.EscapeUnityRichText(sel.Id)} [{MushProtocol.EscapeUnityRichText(sel.Queue)}]</b></color> — <b>{MushProtocol.EscapeUnityRichText(sel.Title)}</b>");
                    sb.AppendLine($"Status: <b>{MushProtocol.EscapeUnityRichText(sel.Status)}</b> · Opener: {MushProtocol.EscapeUnityRichText(sel.Opener)} · Assignee: {MushProtocol.EscapeUnityRichText(sel.Assignee)}");
                    if (sel.Comments.Count == 0)
                    {
                        sb.AppendLine("<i>No comments yet.</i>");
                    }
                    else
                    {
                        int start = Math.Max(0, sel.Comments.Count - 4);
                        for (int i = start; i < sel.Comments.Count; i++)
                        {
                            var c = sel.Comments[i];
                            sb.AppendLine($"• <b>{MushProtocol.EscapeUnityRichText(c.Author)}</b> ({MushProtocol.EscapeUnityRichText(c.Age)}): {MushProtocol.EscapeUnityRichText(c.Text)}");
                        }
                    }
                    _ticketDetailText.text = sb.ToString().TrimEnd();
                }
            }
        }

        private void CheckLocalTurnTransition()
        {
            if (_scene == null || !IsLocalPlayersTurn) return;
            long key = (_scene.Id * 100000L) + (_scene.Round * 1000L) + _scene.Turn;
            if (key != _lastTurnAlertKey)
            {
                _lastTurnAlertKey = key;
                OnLocalPlayerTurnStarted?.Invoke(string.IsNullOrEmpty(_scene.Title) ? $"Scene #{_scene.Id}" : _scene.Title);
            }
        }

        private void RefreshSceneBannerVisibility()
        {
            if (_sceneBannerRoot == null) return;
            bool show = _scene != null && !_bannerHiddenByStageOrPreset;
            if (_sceneBannerRoot.activeSelf != show)
                _sceneBannerRoot.SetActive(show);
        }

        private void RefreshSceneUi()
        {
            RefreshSceneBannerVisibility();

            if (_scene == null)
            {
                if (_sceneTitleText != null) _sceneTitleText.text = "NO ACTIVE RP SCENE IN THIS ROOM";
                if (_sceneMetaText != null) _sceneMetaText.text = "Click START TIMESTOP to freeze the room into a structured turn-based scene.";
                if (_sceneRosterText != null) _sceneRosterText.text = "No participants currently in initiative order.";
                if (_nextTurnBtn != null) _nextTurnBtn.interactable = false;
                if (_pauseResumeBtn != null) _pauseResumeBtn.interactable = false;
                if (_leaveBtn != null) _leaveBtn.interactable = false;
                if (_endBtn != null) _endBtn.interactable = false;
                return;
            }

            string title = string.IsNullOrEmpty(_scene.Title) ? $"Scene #{_scene.Id}" : _scene.Title;
            string safeTitle = MushProtocol.EscapeUnityRichText(title);
            string safeStatus = MushProtocol.EscapeUnityRichText((_scene.Status ?? "active").ToUpperInvariant());
            string actorName = _scene.CurrentActor != null && !string.IsNullOrEmpty(_scene.CurrentActor.Name)
                ? MushProtocol.EscapeUnityRichText(_scene.CurrentActor.Name)
                : "—";
            bool myTurn = IsLocalPlayersTurn;

            if (_sceneBannerText != null)
            {
                string turnBadge = myTurn
                    ? "<color=#55FF99><b>YOUR TURN!</b></color>"
                    : $"TURN: <color=#88DDFF><b>{actorName}</b></color>";
                _sceneBannerText.text = $"<color=#FFCC55>[SCENE #{_scene.Id}]</color> <b>{safeTitle}</b> · R{_scene.Round} [{safeStatus}] · {turnBadge}";
            }
            if (_sceneBannerBg != null)
            {
                _sceneBannerBg.color = myTurn
                    ? new Color(0.08f, 0.28f, 0.20f, 0.95f)
                    : new Color(0.05f, 0.11f, 0.18f, 0.93f);
            }

            if (_sceneTitleText != null)
                _sceneTitleText.text = $"SCENE #{_scene.Id}: <b>{safeTitle}</b>  <color=#FFCC55>[{safeStatus}]</color>";
            if (_sceneMetaText != null)
            {
                string fac = _scene.Facilitator != null ? MushProtocol.EscapeUnityRichText(_scene.Facilitator.Name) : "—";
                string anc = _scene.Anchor != null ? MushProtocol.EscapeUnityRichText(_scene.Anchor.Name) : "Current Room";
                _sceneMetaText.text =
                    $"Round <b>{_scene.Round}</b> · Turn <b>{_scene.Turn + 1}</b> · Current Actor: <b>{actorName}</b>{(myTurn ? " <color=#55FF99>[YOU]</color>" : "")} · Facilitator: <b>{fac}</b> · Anchor: <b>{anc}</b>";
            }

            if (_sceneRosterText != null)
            {
                var sb = new StringBuilder(256);
                sb.AppendLine("<color=#66EECC><b>TURN ORDER PARTICIPANTS</b></color>");
                if (_scene.Participants.Count == 0)
                {
                    sb.AppendLine($"  Current Turn: <b>{actorName}</b> (click REFRESH SCENE for full turn roster)");
                }
                else
                {
                    for (int i = 0; i < _scene.Participants.Count; i++)
                    {
                        var p = _scene.Participants[i];
                        bool isCur = _scene.CurrentActor != null && string.Equals(p.Id, _scene.CurrentActor.Id, StringComparison.OrdinalIgnoreCase);
                        bool isMe = !string.IsNullOrEmpty(_localCharId) && string.Equals(p.Id, _localCharId, StringComparison.OrdinalIgnoreCase);
                        string marker = isCur ? "<color=#55FF99>>> </color>" : "   ";
                        string youTag = isMe ? " <color=#FFEE66>[YOU]</color>" : string.Empty;
                        sb.AppendLine($"{marker}{i + 1}. <b>{MushProtocol.EscapeUnityRichText(p.Name)}</b>{youTag}{(isCur ? "  <color=#55FF99>[ACTIVE TURN]</color>" : "")}");
                    }
                }
                if (_scene.Observers.Count > 0)
                {
                    sb.Append("\n<color=#99BBCC><b>OBSERVERS:</b> ");
                    for (int i = 0; i < _scene.Observers.Count; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        sb.Append(MushProtocol.EscapeUnityRichText(_scene.Observers[i].Name));
                    }
                    sb.Append("</color>");
                }
                _sceneRosterText.text = sb.ToString();
            }

            bool paused = string.Equals(_scene.Status, "paused", StringComparison.OrdinalIgnoreCase);
            if (_nextTurnBtn != null) _nextTurnBtn.interactable = true;
            if (_pauseResumeBtn != null) _pauseResumeBtn.interactable = true;
            if (_pauseResumeLabel != null) _pauseResumeLabel.text = paused ? "RESUME" : "PAUSE";
            if (_leaveBtn != null) _leaveBtn.interactable = true;
            if (_endBtn != null) _endBtn.interactable = true;
        }

        private void RefreshContactsUi()
        {
            if (IsArenaSignalModeActive)
            {
                RefreshArenaSignalIntelUi();
                return;
            }

            if (_arenaMindCardBtn != null && _arenaMindCardBtn.gameObject.activeSelf)
                _arenaMindCardBtn.gameObject.SetActive(false);
            if (_ordersOrScanBtn != null) _ordersOrScanBtn.interactable = true;
            if (_refreshOrEmconBtn != null) _refreshOrEmconBtn.interactable = true;
            if (_ordersOrScanBtnLabel != null) _ordersOrScanBtnLabel.text = "ORDERS";
            if (_refreshOrEmconBtnLabel != null) _refreshOrEmconBtnLabel.text = "REFRESH";

            if (_contactsHeaderText != null)
            {
                string trunc = _contactsTruncated ? " (TRUNCATED)" : string.Empty;
                _contactsHeaderText.text = $"SIGNAL PROPAGATION CONTACTS: {_contacts.Count}{trunc}  (CLICK ROW TO INSPECT)";
            }

            int shown = Mathf.Min(_contacts.Count, _contactRowPool.Count);
            for (int i = 0; i < shown; i++)
            {
                var c = _contacts[i];
                var slot = _contactRowPool[i];
                bool selected = string.Equals(c.Id, _selectedContactId, StringComparison.OrdinalIgnoreCase);
                string stateCol = c.State.IndexOf("live", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  c.State.IndexOf("active", StringComparison.OrdinalIgnoreCase) >= 0
                    ? "#55FF99"
                    : (c.State.IndexOf("stale", StringComparison.OrdinalIgnoreCase) >= 0 ? "#FFBB55" : "#99BBCC");
                slot.ContactId = c.Id;
                slot.Label.text =
                    $"<b>{MushProtocol.EscapeUnityRichText(c.Id)}</b>  [g{MushProtocol.EscapeUnityRichText(c.Gen)}.r{MushProtocol.EscapeUnityRichText(c.Rev)}]  " +
                    $"<color={stateCol}><b>{MushProtocol.EscapeUnityRichText(c.State.ToUpperInvariant())}</b></color>  " +
                    $"AGE: {MushProtocol.EscapeUnityRichText(c.Age)}  |  BAND: {MushProtocol.EscapeUnityRichText(c.Band)}  |  SRC: {MushProtocol.EscapeUnityRichText(c.Source)}";
                slot.Background.color = selected
                    ? new Color(0.18f, 0.36f, 0.48f, 0.96f)
                    : new Color(0.08f, 0.14f, 0.22f, 0.92f);
                if (!slot.Root.activeSelf) slot.Root.SetActive(true);
            }
            for (int i = shown; i < _contactRowPool.Count; i++)
            {
                if (_contactRowPool[i].Root.activeSelf) _contactRowPool[i].Root.SetActive(false);
            }
            if (_contactsEmptyText != null)
            {
                _contactsEmptyText.text = "No propagation contacts currently held by your platform sensors.";
                _contactsEmptyText.gameObject.SetActive(shown == 0);
            }
        }

        private void RefreshArenaSignalIntelUi()
        {
            var st = _arena != null ? _arena.State : null;
            if (st == null) return;

            bool arenaWreck = st.IsWreck;
            bool arenaPowerCold = !arenaWreck && _arena != null && _arena.IsPowerNotOnline;
            bool arenaPowerStarting = arenaPowerCold && string.Equals(st.Power, "starting", StringComparison.OrdinalIgnoreCase);
            bool arenaUnarmed = !arenaWreck && _arena != null && _arena.IsUnarmedHull;
            bool arenaAllDry = !arenaWreck && !arenaUnarmed && _arena != null && _arena.AreAllArenaWeaponsDry();
            bool suppressOdds = arenaWreck || arenaPowerCold || arenaUnarmed || arenaAllDry;

            if (_arenaMindCardBtn != null && !_arenaMindCardBtn.gameObject.activeSelf)
                _arenaMindCardBtn.gameObject.SetActive(true);
            if (_ordersOrScanBtn != null) _ordersOrScanBtn.interactable = !arenaWreck;
            if (_refreshOrEmconBtn != null) _refreshOrEmconBtn.interactable = !arenaWreck && st.HasEcm;
            if (_ordersOrScanBtnLabel != null) _ordersOrScanBtnLabel.text = "SCAN";
            if (_refreshOrEmconBtnLabel != null) _refreshOrEmconBtnLabel.text = st.EmconSilent ? "ECM ON" : "EMCON";

            if (_contactsHeaderText != null)
            {
                string scopeTag = string.IsNullOrEmpty(st.Scope) ? "CLEAR" : st.Scope.ToUpperInvariant();
                string rigStateTag = arenaWreck
                    ? " [WRECKED]"
                    : (arenaPowerCold
                        ? (arenaPowerStarting ? " [BOOT]" : " [COLD]")
                        : (arenaUnarmed
                            ? " [UNARMED]"
                            : (arenaAllDry ? " [ALL DRY]" : string.Empty)));
                _contactsHeaderText.text = $"ARENA #{st.MatchId}{rigStateTag} SIGNAL & DETACHMENT INTEL  |  SCOPE: {scopeTag}  |  SIGHT: {st.SightMeters:0}m  |  CONTACTS: {st.Contacts.Count}";
            }

            _arenaSortedContacts.Clear();
            for (int i = 0; i < st.Contacts.Count; i++)
            {
                if (st.Contacts[i] != null && !string.IsNullOrEmpty(st.Contacts[i].Designator))
                    _arenaSortedContacts.Add(st.Contacts[i]);
            }
            _arenaSortedContacts.Sort((a, b) =>
            {
                int wa = a.IsWreck ? 2 : (a.Friendly ? 1 : 0);
                int wb = b.IsWreck ? 2 : (b.Friendly ? 1 : 0);
                int cmp = wa.CompareTo(wb);
                if (cmp != 0) return cmp;
                return a.RangeM.CompareTo(b.RangeM);
            });

            ArenaContactState focusContact = null;
            string focusDesig = !string.IsNullOrEmpty(_selectedContactId) ? _selectedContactId : st.LockedDesignator;
            int shown = Mathf.Min(_arenaSortedContacts.Count, _contactRowPool.Count);
            for (int i = 0; i < shown; i++)
            {
                var c = _arenaSortedContacts[i];
                var slot = _contactRowPool[i];
                bool isLocked = !string.IsNullOrEmpty(st.LockedDesignator) &&
                                string.Equals(st.LockedDesignator, c.Designator, StringComparison.OrdinalIgnoreCase);
                bool isSelected = !string.IsNullOrEmpty(focusDesig) &&
                                  string.Equals(focusDesig, c.Designator, StringComparison.OrdinalIgnoreCase);
                if (isSelected) focusContact = c;

                string relCol = c.IsWreck ? "#888899" : (c.Friendly ? "#55CCFF" : (string.Equals(c.Relation, "hostile", StringComparison.OrdinalIgnoreCase) ? "#FF6655" : "#FFCC55"));
                string aspUpper = string.IsNullOrEmpty(c.Aspect) ? "FRONT" : c.Aspect.ToUpperInvariant();
                string aspCol = aspUpper == "REAR" ? "#FFEE55" : (aspUpper == "LEFT" || aspUpper == "RIGHT" || aspUpper == "FLANK" ? "#FFAA44" : "#99BBCC");
                string oddsPart = !suppressOdds && !c.Friendly && !c.IsWreck && c.HitOddsPct > 0 ? $"  |  ODDS: <color=#88FFAA><b>{c.HitOddsPct}%</b></color>" : string.Empty;
                string movePart = c.Moving ? " ▶" : string.Empty;
                string agePart = c.AgeMs >= 1000 ? $"  ({c.AgeMs / 1000f:0.0}s)" : string.Empty;
                string lockTag = isLocked ? "<color=#FFEE55>[LOCKED] </color>" : string.Empty;
                string healthTxt = string.IsNullOrEmpty(c.HealthWord) ? (c.IsWreck ? "WRECK" : "INTACT") : c.HealthWord.ToUpperInvariant();

                slot.ContactId = c.Designator;
                slot.Label.text =
                    $"{lockTag}<color={relCol}><b>{MushProtocol.EscapeUnityRichText(c.Designator)}</b></color>{movePart}  " +
                    $"{MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(c.ClassLabel) ? c.UnitType : c.ClassLabel)}  |  " +
                    $"<b>{c.RangeM:0}m</b> {c.BearingDeg:000}°  |  <color={aspCol}><b>{aspUpper}</b></color>{oddsPart}  |  {MushProtocol.EscapeUnityRichText(healthTxt)}{agePart}";
                slot.Background.color = isLocked
                    ? new Color(0.36f, 0.24f, 0.12f, 0.96f)
                    : (isSelected ? new Color(0.18f, 0.34f, 0.46f, 0.96f) : new Color(0.08f, 0.14f, 0.22f, 0.92f));
                if (!slot.Root.activeSelf) slot.Root.SetActive(true);
            }
            for (int i = shown; i < _contactRowPool.Count; i++)
            {
                if (_contactRowPool[i].Root.activeSelf) _contactRowPool[i].Root.SetActive(false);
            }
            if (_contactsEmptyText != null)
            {
                _contactsEmptyText.text = "No Arena contacts currently on scope — click SCAN to pulse active sensors.";
                _contactsEmptyText.gameObject.SetActive(shown == 0);
            }

            if (_contactDetailText != null)
            {
                var sb = new StringBuilder(320);
                string ecmTxt = !st.HasEcm
                    ? "NONE"
                    : (st.EmconSilent ? "<color=#88CCFF>SILENT (EMCON)</color>" : $"<color=#CC88FF>JAMMING ({st.EcmRadiusMeters:0}m)</color>");
                string rxTxt = st.HasReceiver
                    ? $"<b>{st.ReceiverReachPercent}%</b> ({st.ReceiverBudget}/{st.ReceiverBudgetMax})"
                    : "NONE";
                sb.AppendLine(
                    $"<color=#66EECC><b>SENSORS:</b></color> Sight <b>{st.SightMeters:0}m</b> · Mast <b>{st.SensorHeightM:0.0}m</b> · " +
                    $"ECM: {ecmTxt} · Receiver: {rxTxt}");

                if (st.Detachment != null)
                {
                    sb.Append($"<color=#FFCC55><b>DETACHMENT #{MushProtocol.EscapeUnityRichText(st.Detachment.Id)}</b></color> ({st.Detachment.Slots.Count} units): ");
                    for (int i = 0; i < st.Detachment.Slots.Count; i++)
                    {
                        var sl = st.Detachment.Slots[i];
                        if (i > 0) sb.Append(", ");
                        bool isLeader = st.Detachment.LeaderSlot.HasValue && st.Detachment.LeaderSlot.Value == sl.Slot;
                        string ctrlTag = sl.Controller == "player" ? "P" : (sl.Controller == "npc" ? "NPC" : "AI");
                        sb.Append($"{(isLeader ? "*" : "")}{MushProtocol.EscapeUnityRichText(sl.Callsign)}[{ctrlTag}]");
                    }
                    if (st.Detachment.MyOrder != null)
                    {
                        sb.Append($"  |  <color=#FFEE66>ORDER ({MushProtocol.EscapeUnityRichText(st.Detachment.MyOrder.From)}): {MushProtocol.EscapeUnityRichText(st.Detachment.MyOrder.Objective)}</color>");
                    }
                    sb.AppendLine();
                }
                else if (st.StandingOrder != null && !string.IsNullOrEmpty(st.StandingOrder.Objective))
                {
                    sb.AppendLine(
                        $"<color=#FFCC55><b>STANDING ORDER [{MushProtocol.EscapeUnityRichText(st.StandingOrder.Squad)}]:</b></color> " +
                        $"{MushProtocol.EscapeUnityRichText(st.StandingOrder.Objective)} {MushProtocol.EscapeUnityRichText(st.StandingOrder.Target)}");
                }
                else
                {
                    sb.AppendLine(
                        $"<color=#99CCEE><b>POSTURE:</b></color> {MushProtocol.EscapeUnityRichText(st.Posture.ToUpperInvariant())} · " +
                        $"Squad: <b>{MushProtocol.EscapeUnityRichText(st.SquadPosture)}</b> · Power: <b>{MushProtocol.EscapeUnityRichText(st.Power.ToUpperInvariant())}</b>");
                }

                if (focusContact != null)
                {
                    string cond = string.IsNullOrEmpty(focusContact.ConditionBands)
                        ? (string.IsNullOrEmpty(focusContact.HealthWord) ? "intact" : focusContact.HealthWord)
                        : focusContact.ConditionBands;
                    string detailOddsPart = !suppressOdds && !focusContact.Friendly && !focusContact.IsWreck && focusContact.HitOddsPct > 0
                        ? $" · Odds <b>{focusContact.HitOddsPct}%</b>"
                        : string.Empty;
                    sb.Append(
                        $"<color=#FFEE66><b>TARGET {MushProtocol.EscapeUnityRichText(focusContact.Designator)}</b></color> " +
                        $"({MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(focusContact.ClassLabel) ? focusContact.UnitType : focusContact.ClassLabel)}) · " +
                        $"{focusContact.RangeM:0}m brg {focusContact.BearingDeg:000}° · Aspect <b>{(focusContact.Aspect ?? "front").ToUpperInvariant()}</b>" +
                        $"{detailOddsPart} · Cond: {MushProtocol.EscapeUnityRichText(cond)}");
                }
                else if (st.Mind != null)
                {
                    string mName = string.IsNullOrEmpty(st.Mind.Name) ? "OWN MIND" : st.Mind.Name;
                    string prof = st.Mind.IsOff ? "OFF" : (string.IsNullOrEmpty(st.Mind.ActiveProfileName) ? st.Posture : st.Mind.ActiveProfileName);
                    string chans = st.Mind.Channels.Count > 0 ? string.Join(", ", st.Mind.Channels) : "none";
                    sb.Append($"<color=#88DDFF><b>MIND:</b></color> {MushProtocol.EscapeUnityRichText(mName)} [<b>{MushProtocol.EscapeUnityRichText(prof.ToUpperInvariant())}</b>] · Channels: {MushProtocol.EscapeUnityRichText(chans)}");
                }
                else
                {
                    sb.Append("Click any Arena contact above to lock and inspect its full telemetry.");
                }

                _contactDetailText.text = sb.ToString();
            }
        }

        private static void ParseObjRefArray(List<JsonNode> arr, List<MushObjRef> dest)
        {
            if (arr == null) return;
            int cap = Math.Min(arr.Count, 48);
            for (int i = 0; i < cap; i++)
            {
                var o = MushProtocol.ParseObjRef(arr[i]);
                if (o != null) dest.Add(o);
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

        private Text CreateText(Transform parent, string content, int size, FontStyle style, TextAnchor align, Color color)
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

        private InputField CreateInputField(Transform parent, string placeholder, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
        {
            var go = CreatePanel(parent, "IntelInput", aMin, aMax, oMin, oMax, new Color(0.08f, 0.14f, 0.22f, 0.96f));
            TacSimUiTheme.ApplyInputChrome(go.GetComponent<Image>(), new Color(0.08f, 0.14f, 0.22f, 0.96f));
            var input = TacSimTextFields.AddTo(go);
            var ph = CreateText(go.transform, placeholder, 10, FontStyle.Italic, TextAnchor.MiddleLeft, new Color(0.52f, 0.66f, 0.78f));
            SetRect(ph.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 2f), new Vector2(-6f, -2f));
            var val = CreateText(go.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
            SetRect(val.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 2f), new Vector2(-6f, -2f));
            input.placeholder = ph;
            input.textComponent = val;
            return input;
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
