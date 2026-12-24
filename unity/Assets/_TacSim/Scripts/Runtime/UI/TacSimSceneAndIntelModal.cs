using System;
using System.Collections.Generic;
using System.Globalization;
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

    public sealed class ActiveRpSceneState
    {
        public long Id;
        public string Title = string.Empty;
        public string Kind = string.Empty;
        public string Mode = string.Empty;
        public string Status = string.Empty;
        /// <summary>-1 when the server did not say it, and so with the turn.</summary>
        public int Round;
        public int Turn;
        public MushObjRef CurrentActor;
        public MushObjRef Facilitator;
        public MushObjRef Anchor;
        public readonly List<MushObjRef> Participants = new List<MushObjRef>();
        public readonly List<MushObjRef> Observers = new List<MushObjRef>();
        /// <summary>Why it stands still, who is asked to pass, and the consent record: rich text, a line each.</summary>
        public readonly List<string> Notes = new List<string>();
        /// <summary>What stands for the one whose turn it is when nobody is named: somebody whom the player may not see.</summary>
        public string UnnamedActor = "—";
        public bool HasFullKeyframe;
        /// <summary>Its last frame goes to everybody who was in it. It is only read: people still answer how it ended.</summary>
        public bool IsOver => string.Equals(Status, "closed", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The live scene banner, and the World window `[L]`. A scene, the contacts, the factions, the regions, the fines, the
    /// tickets and the intel are rows of the server's feeds: a tab asks for its sections when it opens, the server says
    /// when they changed, and no line of text is read for them. The Isidis operation (`+operation`), the end-user register
    /// (`+enduser`), the field, the rigs and the site builder still read what their commands print, until their own units.
    /// The clocks, the chronicle, a recap, the legal record, a relationship and an NPC's lore are only read: a press asks
    /// for each, and its pane shows the server's words.
    /// </summary>
    public sealed class TacSimSceneAndIntelModal : MonoBehaviour
    {
        public event Action<string> OnCommandRequested;
        /// <summary>The player wants the desk of orders, which is in the Squad window.</summary>
        public event Action OnOrdersDeskRequested;
        public event Action<string> OnLocalPlayerTurnStarted; // scene title

        private const int TabCount = 8;
        private const int MaxVisibleOpWorkButtons = 2;

        private sealed class PooledTicketRow
        {
            public GameObject Root;
            public Image Background;
            public Button Button;
            public Text Label;
            public long TicketId;
        }

        private sealed class PooledFineRow
        {
            public Button Button;
            public Text Label;
            /// <summary>FINE or CHARGE, by the server's word for it.</summary>
            public string Cause;
            /// <summary>Its number and its amount.</summary>
            public string Debt;
            public string Command;
            public PortGateButton Gate;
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

        private sealed class PooledOpWorkButton
        {
            public GameObject Root;
            public Button Button;
            public Text Label;
            public OperationWorkOffer BoundOffer;
        }

        // What the window asks the feeds for. Each part is open while it is on the screen.
        private readonly PortFeedPane _factionsFeed = new PortFeedPane("port.network", "factions", "my_memberships", "regions", "stances");
        private readonly PortFeedPane _dossierFeed = new PortFeedPane("port.network", "factions");
        private readonly PortFeedPane _regionsFeed = new PortFeedPane("port.network", "regions");
        private readonly PortFeedPane _finesFeed = new PortFeedPane("port.finance", "obligations");
        private readonly PortFeedPane _ticketsFeed = new PortFeedPane("port.operations", "tickets");
        private readonly PortFeedPane _threadFeed = new PortFeedPane("port.operations", "tickets");
        private readonly PortFeedPane _intelFeed = new PortFeedPane("intel", PortFeedStore.WholeFrame);
        private readonly PortFeedPane _contactsFeed = new PortFeedPane("tactics.contacts", PortFeedStore.WholeFrame);
        /// <summary>Always open, for the banner outside the window. The server pushes it too.</summary>
        private readonly PortFeedPane _sceneFeed = new PortFeedPane("scenes", PortFeedStore.WholeFrame);
        private PortSectionView _sceneSeen;
        private MushWsClient _ws;

        private Font _font;
        private GameObject _sceneBannerRoot;
        private Image _sceneBannerBg;
        private Text _sceneBannerText;

        private GameObject _modalRoot;
        private readonly Image[] _tabImages = new Image[TabCount];
        private readonly GameObject[] _tabBodies = new GameObject[TabCount];
        /// <summary>What the server answers to <see cref="Act"/>, a refusal too.</summary>
        private TacSimReadingPane _answerPane;

        // Tab 0: RP Scene
        private Text _sceneTitleText;
        private Text _sceneMetaText;
        private TacSimReadingPane _sceneRosterPane;
        private TacSimReadingPane _recapPane;
        private Button _startBtn;
        private Button _rewindBtn;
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
        private RectTransform _contactRows;
        private readonly List<PooledContactRow> _contactRowPool = new List<PooledContactRow>();
        private readonly List<ArenaContactState> _arenaSortedContacts = new List<ArenaContactState>(24);
        private string _selectedContactId = string.Empty;
        private GameObject _reportRow;
        private InputField _reportRecipientInput;
        private Button _reportBtn;

        // Tab 2: Factions & Clocks (Wave O)
        private readonly TacSimWorldAffairsState _worldAffairs = new TacSimWorldAffairsState();
        private Text _factionsHeaderText;
        private Text _factionsEmptyText;
        private TacSimReadingPane _clocksPane;
        private TacSimReadingPane _dossierPane;
        /// <summary>The words of the server, for what the feed does not have, and back.</summary>
        private Button _dossierReadBtn;
        private Text _dossierReadBtnLabel;
        private RectTransform _factionRows;
        private readonly List<PooledFactionRow> _factionRowPool = new List<PooledFactionRow>();
        private string _selectedFaction = string.Empty;

        // Tab 3: Territory, Operation & Chronicle (Wave O)
        private Text _operationSummaryText;
        private GameObject _tankFarmMeterRoot;
        private RectTransform _tankFarmFill;
        private Text _tankFarmLabel;
        private readonly List<PooledOpWorkButton> _opWorkPool = new List<PooledOpWorkButton>(MaxVisibleOpWorkButtons);
        private TacSimReadingPane _territoryPane;
        private TacSimReadingPane _chroniclePane;
        private Button _chronicleNewerBtn;
        /// <summary>The archive page last asked for. -1 is the newest part.</summary>
        private int _chroniclePage = -1;

        // Tab 4: Wave R Legal Record, Class III End-User Registry & Support Tickets
        private readonly TacSimComplianceAndTicketsState _compliance = new TacSimComplianceAndTicketsState();
        private TacSimReadingPane _recordPane;
        private RectTransform _fineRows;
        private readonly List<PooledFineRow> _fineRowPool = new List<PooledFineRow>();
        private Text _finesEmptyText;
        private Text _endUserSummaryText;
        private Button _endUserActionBtn;
        private Text _endUserActionBtnLabel;
        private InputField _reqTitleInput;
        private InputField _reqBodyInput;
        private Text _ticketsEmptyText;
        private RectTransform _ticketRows;
        private readonly List<PooledTicketRow> _ticketRowPool = new List<PooledTicketRow>();
        /// <summary>The ticket whose thread is on the screen, or 0.</summary>
        private long _selectedTicket;
        private TacSimReadingPane _threadPane;
        private InputField _ticketReplyInput;
        /// <summary>The server can refuse a reply: no hint says that somebody closed the ticket meanwhile.</summary>
        private readonly TacSimSentWords _sentReply = new TacSimSentWords(CommentsWith);
        private Button _ticketReplyBtn;
        private readonly TacSimSentWords _sentRequest = new TacSimSentWords((title, tickets) =>
            TacSimFeedWords.Rows(tickets).FindAll(t => t.Str("title") == title).ConvertAll(t => t.Str("id")));
        private Button _requestBtn;

        // Tab 5: Wave T Informant Intel Log & Private NPC Relationship/Lore (+intel, +npc/*)
        private InputField _intelFilterInput;
        private TacSimReadingPane _intelPane;
        private Button _clearIntelBtn;
        private InputField _npcTargetInput;
        private TacSimReadingPane _npcRelationshipPane;
        private InputField _npcLoreTopicInput;
        private TacSimReadingPane _npcLorePane;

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
        public string AnswerSnapshot => _answerPane.Shown;
        public string IntelLogSnapshot => _intelPane.Shown;
        public string SceneRosterSnapshot => _sceneRosterPane.Shown;
        public string SceneMetaSnapshot => _sceneMetaText.text;
        public void FilterIntelForTests(string subject)
        {
            _intelFilterInput.text = subject;
            RefreshNpcIntelUi();
        }
        public string RecapSnapshot => _recapPane.Shown;
        public string ClocksSnapshot => _clocksPane.Shown;
        public string NpcRelationshipSnapshot => _npcRelationshipPane.Shown;
        public string NpcLoreSnapshot => _npcLorePane.Shown;
        public bool QueryNpcRelationshipForTests(string npcName)
        {
            _npcTargetInput.text = npcName;
            SubmitNpcRelationshipQuery();
            return true;
        }
        public bool QueryNpcLoreForTests(string npcName, string topic)
        {
            _npcTargetInput.text = npcName;
            _npcLoreTopicInput.text = topic;
            SubmitNpcLoreQuery();
            return true;
        }
        public string RecordSummarySnapshot => _recordPane.Shown;
        public string EndUserSummarySnapshot => _endUserSummaryText != null ? _endUserSummaryText.text : string.Empty;
        public string TicketDetailSnapshot => _threadPane.Shown;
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
            _ticketRowPool[index].Button.onClick.Invoke();
            return true;
        }
        public void ReplyToTicketForTests(string text)
        {
            _ticketReplyInput.text = text;
            if (_ticketReplyBtn.interactable) _ticketReplyBtn.onClick.Invoke();
        }
        public void ClickEndUserActionForTests() => HandleEndUserActionClicked();
        public int SignalContactCount => IsArenaSignalModeActive ? (_arena.State != null ? _arena.State.Contacts.Count : 0) : TacSimFeedWords.Rows(ContactsView.Data).Count;
        public string ContactsHeaderSnapshot => _contactsHeaderText != null ? _contactsHeaderText.text : string.Empty;
        public string ContactDetailSnapshot => _contactDetailText != null ? _contactDetailText.text : string.Empty;
        public bool IsIntelPrimaryActionInteractable => _ordersOrScanBtn != null && _ordersOrScanBtn.interactable;
        public bool IsIntelSecondaryActionInteractable => _refreshOrEmconBtn != null && _refreshOrEmconBtn.interactable;
        public string FactionDossierSnapshot => _dossierPane.Shown;
        public string TerritorySnapshot => _territoryPane.Shown;
        public string FactionRowSnapshot(int index) => _factionRowPool[index].Label.text;
        public string OperationSummarySnapshot => _operationSummaryText != null ? _operationSummaryText.text : string.Empty;
        public string ChronicleSnapshot => _chroniclePane.Shown;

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
            _factionRowPool[index].Button.onClick.Invoke();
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

        /// <summary>The connection that the feeds come over.</summary>
        public void BindFeeds(MushWsClient ws)
        {
            if (_ws != null) _ws.PortFeeds.OnViewsChanged -= HandleViewsChanged;
            _ws = ws;
            _ws.PortFeeds.OnViewsChanged += HandleViewsChanged;
            _sceneFeed.Show(_ws.PortFeeds);
            ShowFeeds();
        }

        private void HandleViewsChanged()
        {
            if (_ws.ActiveCharacter != null)
            {
                _localCharId = _ws.ActiveCharacter.Id ?? string.Empty;
                _localCharName = _ws.ActiveCharacter.Name ?? string.Empty;
            }
            var scene = _sceneFeed.View(PortFeedStore.WholeFrame);
            if (!ReferenceEquals(scene, _sceneSeen))
            {
                // A frame that is pushed while an answer is on the way counts as old, and the answer can be that there is no
                // scene any more. So each frame is taken once, whatever its age.
                bool fresh = scene.Data != null && !ReferenceEquals(scene.Data, _sceneSeen?.Data);
                _sceneSeen = scene;
                // Without a frame the scene of the last one goes. What the room itself said of a scene stays, and so does one
                // that is over: no answer has it, and the consent to its end is there to read until another begins.
                bool ended = scene.State == PortSectionState.NotHere && _scene != null && _scene.IsOver;
                bool drop = scene.Data == null && _scene != null && _scene.HasFullKeyframe && !ended;
                if (drop || fresh) ApplyScenesPanel(scene.Data ?? JsonNode.Null);
                else RefreshSceneUi();
            }
            if (!IsOpen) return;
            RefreshContactsUi();
            RefreshFactionsUi();
            RefreshTerritoryUi();
            RefreshFinesUi();
            RefreshTicketsUi();
            RefreshNpcIntelUi();
        }

        /// <summary>
        /// Opens the parts of the tab that is on the screen, and closes the others. The parts of an open tab ask anew each
        /// time, so it runs when a tab opens and at no other time.
        /// </summary>
        private void ShowFeeds()
        {
            foreach (var feed in new[] { _factionsFeed, _dossierFeed, _regionsFeed, _finesFeed, _ticketsFeed, _threadFeed, _intelFeed, _contactsFeed })
                feed.Close();
            if (!IsOpen || _ws == null) return;
            var store = _ws.PortFeeds;
            switch (ActiveTab)
            {
                case SceneIntelTab.RpScene:
                    _sceneFeed.Refresh();
                    break;
                case SceneIntelTab.SignalContacts:
                    if (!IsArenaSignalModeActive) _contactsFeed.Show(store);
                    break;
                case SceneIntelTab.FactionsClocks:
                    _factionsFeed.Show(store);
                    ShowDossier();
                    break;
                case SceneIntelTab.TerritoryChronicle:
                    _regionsFeed.Show(store);
                    break;
                case SceneIntelTab.RecordTickets:
                    _finesFeed.Show(store);
                    var all = JsonNode.NewObject();
                    all["include_closed_tickets"] = JsonNode.FromBool(true);
                    _ticketsFeed.Show(store, all);
                    ShowThread();
                    break;
                case SceneIntelTab.NpcIntel:
                    _intelFeed.Show(store);
                    break;
            }
        }

        /// <summary>
        /// Sends what a press in a desk of this window does. The answer shows at the bottom of the window, a refusal too.
        /// </summary>
        private void Act(string command)
        {
            _twice.Disarm();
            _answerPane.Ask(command, OnCommandRequested);
        }

        /// <summary>The members of a scene are told what became of it. Staff are not, so ask.</summary>
        private void ActOnScene(string command)
        {
            Act(command);
            _sceneFeed.Refresh();
        }

        public void SetActiveStage(TacSimActiveStage stage)
        {
            if (_activeStage == stage) return;
            _activeStage = stage;
            ShowFeeds();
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
            _fineRowPool.Clear();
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
                new Vector2(-470f, -349f),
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
                _tabBodies[i] = CreatePanel(_modalRoot.transform, bodyNames[i], new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(18f, 58f), new Vector2(-18f, -86f), Color.clear);
            }
            _answerPane = CreateReadingPane(_modalRoot.transform, "AnswerPane", Vector2.zero, new Vector2(1f, 0f), new Vector2(18f, 10f), new Vector2(-18f, 52f), "When you act on a scene, a report, a fine, a ticket or your intel, the game's answer shows here.");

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

        public Button PayFirstFineButtonForTests =>
            _fineRowPool.Count > 0 && _fineRowPool[0].Button.gameObject.activeSelf ? _fineRowPool[0].Button : null;
        public Button ShareReportButtonForTests => _reportBtn;
        public void SetReportRecipientForTests(string who) => _reportRecipientInput.text = who;
        public Button LeaveSceneButtonForTests => _leaveBtn;
        public Button EndSceneButtonForTests => _endBtn;
        public Button FieldOpenFireButtonForTests => _fieldOpenFireBtn;
        public Button FieldMarkHostileButtonForTests => _fieldMarkHostileBtn;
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

            _sceneRosterPane = CreateReadingPane(body, "SceneRosterCard", new Vector2(0f, 0.5f), new Vector2(1f, 1f), new Vector2(0f, 4f), new Vector2(0f, -82f), "No participants currently in initiative order.");

            _recapPane = CreateReadingPane(body, "RecapPane", new Vector2(0f, 0f), new Vector2(1f, 0.5f), new Vector2(0f, 94f), Vector2.zero, "Press RECAP to read what your character has seen of this scene, or TIMELINE to read its events.");

            // Row 1: Turn / Lifecycle Actions (clean non-CLI labels)
            var row1 = CreatePanel(body, "SceneActionRow1", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 48f), new Vector2(0f, 86f), Color.clear);
            var h1 = row1.AddComponent<HorizontalLayoutGroup>();
            h1.spacing = 6f; h1.childControlWidth = true; h1.childControlHeight = true; h1.childForceExpandWidth = true;

            _startBtn = CreateButton(row1.transform, "START TIMESTOP", new Color(0.14f, 0.48f, 0.40f), () => ActOnScene("+timestop"));
            _nextTurnBtn = CreateButton(row1.transform, "NEXT TURN", new Color(0.16f, 0.42f, 0.56f), () => ActOnScene("+timestop/next"));
            _pauseResumeBtn = CreateButton(row1.transform, "PAUSE", new Color(0.46f, 0.34f, 0.14f), () =>
            {
                bool paused = _scene != null && string.Equals(_scene.Status, "paused", StringComparison.OrdinalIgnoreCase);
                ActOnScene(paused ? "+timestop/resume" : "+timestop/pause");
            });
            _pauseResumeLabel = _pauseResumeBtn.GetComponentInChildren<Text>();
            _rewindBtn = CreateButton(row1.transform, "REWIND", new Color(0.32f, 0.26f, 0.46f), () => ActOnScene("+timestop/rewind"));

            // Row 2: Logs, Recap & Exit
            var row2 = CreatePanel(body, "SceneActionRow2", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 4f), new Vector2(0f, 42f), Color.clear);
            var h2 = row2.AddComponent<HorizontalLayoutGroup>();
            h2.spacing = 6f; h2.childControlWidth = true; h2.childControlHeight = true; h2.childForceExpandWidth = true;

            CreateButton(row2.transform, "REFRESH SCENE", new Color(0.14f, 0.30f, 0.44f), _sceneFeed.Refresh);
            CreateButton(row2.transform, "TIMELINE", new Color(0.16f, 0.34f, 0.46f), () => Read(_recapPane, "+timestop/log"));
            CreateButton(row2.transform, "RECAP", new Color(0.18f, 0.36f, 0.42f), () => Read(_recapPane, TacSimSceneCommands.BuildRecapCommand()));
            _leaveBtn = CreateButton(row2.transform, "LEAVE SCENE", new Color(0.44f, 0.26f, 0.18f), () =>
            {
                if (!_twice.Press("+timestop/leave", _scene?.Title ?? string.Empty, _leaveBtn, "LEAVE SCENE", "CONFIRM LEAVE"))
                    return;
                ActOnScene("+timestop/leave");
            });
            _endBtn = CreateButton(row2.transform, "END SCENE", new Color(0.52f, 0.18f, 0.20f), () =>
            {
                if (!_twice.Press("+timestop/end", _scene?.Title ?? string.Empty, _endBtn, "END SCENE", "CONFIRM END"))
                    return;
                ActOnScene("+timestop/end");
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

            _contactRows = CreateRows(body, "ContactsLedgerBox", new Vector2(0f, 0.30f), new Vector2(1f, 1f), new Vector2(0f, 6f), new Vector2(0f, -40f), 4f);
            _contactsEmptyText = CreateListLine(_contactRows, 28f);

            var detailBox = CreatePanel(body, "ContactDetailBox", new Vector2(0f, 0f), new Vector2(1f, 0.29f), new Vector2(0f, 4f), new Vector2(0f, -2f), new Color(0.04f, 0.08f, 0.13f, 0.94f));
            _contactDetailText = CreateText(detailBox.transform, NoContactPicked, 12, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.84f, 0.92f, 0.98f));
            _contactDetailText.supportRichText = true;
            _contactDetailText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_contactDetailText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 40f), new Vector2(-10f, -6f));

            _reportRow = CreatePanel(detailBox.transform, "ContactReportRow", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(8f, 6f), new Vector2(-8f, 34f), Color.clear);
            _reportRecipientInput = CreateInputField(_reportRow.transform, "Recipient", Vector2.zero, new Vector2(0.70f, 1f), Vector2.zero, new Vector2(-2f, 0f));
            _reportBtn = CreateButton(_reportRow.transform, "SHARE REPORT", new Color(0.16f, 0.46f, 0.38f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatOrderReportCommand(_reportRecipientInput.text, _selectedContactId);
                if (_twice.Press(cmd, string.Empty, _reportBtn, "SHARE REPORT", "CONFIRM SEND")) Act(cmd);
            });
            SetRect(_reportBtn.GetComponent<RectTransform>(), new Vector2(0.70f, 0f), Vector2.one, new Vector2(2f, 0f), Vector2.zero);
        }

        private PooledContactRow ContactRow(int index)
        {
            while (_contactRowPool.Count <= index)
            {
                var row = new PooledContactRow();
                row.Button = CreateRowButton(_contactRows, 28f, () => HandleContactRowClicked(row.ContactId), out row.Label);
                row.Root = row.Button.gameObject;
                row.Background = row.Button.GetComponent<Image>();
                _contactRowPool.Add(row);
            }
            _contactsEmptyText.transform.SetAsLastSibling();
            return _contactRowPool[index];
        }

        private void BuildFactionsClocksTab(Transform body)
        {
            var topBar = CreatePanel(body, "FactionsTopBar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -34f), Vector2.zero, new Color(0.05f, 0.10f, 0.16f, 0.94f));
            _factionsHeaderText = CreateText(topBar.transform, FactionsTitle, 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.55f, 0.92f, 1f));
            SetRect(_factionsHeaderText.rectTransform, new Vector2(0f, 0f), new Vector2(0.82f, 1f), new Vector2(10f, 0f), Vector2.zero);

            var refreshBtn = CreateButton(topBar.transform, "REFRESH", new Color(0.14f, 0.44f, 0.40f), _factionsFeed.Refresh);
            SetRect(refreshBtn.GetComponent<RectTransform>(), new Vector2(0.84f, 0f), new Vector2(1f, 1f), new Vector2(4f, 3f), new Vector2(-6f, -3f));

            // Left pane: Factions & Reputation Standing Meters
            var leftPane = CreatePanel(body, "FactionsListPane", new Vector2(0f, 0f), new Vector2(0.49f, 1f), new Vector2(0f, 4f), new Vector2(-4f, -40f), new Color(0.02f, 0.05f, 0.09f, 0.90f));
            var leftTitle = CreateText(leftPane.transform, "FACTIONS & REPUTATION STANDING", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.48f, 0.88f, 0.94f));
            SetRect(leftTitle.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -24f), new Vector2(-8f, -4f));

            _factionRows = CreateRows(leftPane.transform, "FactionsListBody", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(6f, 6f), new Vector2(-6f, -26f), 5f);
            _factionsEmptyText = CreateListLine(_factionRows, 34f);

            // Right-top pane: Faction Clocks (+clocks), only read
            var clocksPane = CreatePanel(body, "ClocksPane", new Vector2(0.51f, 0.44f), new Vector2(1f, 1f), new Vector2(4f, 4f), new Vector2(0f, -40f), new Color(0.02f, 0.05f, 0.09f, 0.90f));
            var clkTitle = CreateText(clocksPane.transform, "FACTION CLOCKS", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.48f, 0.88f, 0.94f));
            SetRect(clkTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.68f, 1f), new Vector2(10f, -26f), new Vector2(-8f, -4f));
            var clkBtn = CreateButton(clocksPane.transform, "READ CLOCKS", new Color(0.14f, 0.44f, 0.48f), () => Read(_clocksPane, "+clocks"));
            SetRect(clkBtn.GetComponent<RectTransform>(), new Vector2(0.70f, 1f), new Vector2(1f, 1f), new Vector2(2f, -26f), new Vector2(-6f, -4f));
            _clocksPane = CreateReadingPane(clocksPane.transform, "ClocksReading", Vector2.zero, Vector2.one, new Vector2(4f, 6f), new Vector2(-4f, -30f), "Press READ CLOCKS to read the faction clocks you know of.");

            // Right-bottom pane: Selected Faction Dossier & Standing Receipts
            _dossierReadBtn = CreateButton(body, string.Empty, new Color(0.14f, 0.34f, 0.46f), ReadFactionInWords);
            SetRect(_dossierReadBtn.GetComponent<RectTransform>(), new Vector2(0.51f, 0.43f), new Vector2(1f, 0.43f), new Vector2(4f, -26f), new Vector2(0f, -2f));
            _dossierReadBtnLabel = _dossierReadBtn.GetComponentInChildren<Text>();
            _dossierPane = CreateReadingPane(body, "FactionDossierPane", new Vector2(0.51f, 0f), new Vector2(1f, 0.43f), new Vector2(4f, 4f), new Vector2(0f, -30f), NoFactionPicked);
        }

        private PooledFactionRow FactionRow(int index)
        {
            while (_factionRowPool.Count <= index)
            {
                var row = new PooledFactionRow();
                row.Button = CreateRowButton(_factionRows, 44f, () => InspectFactionByName(row.FactionName), out row.Label);
                row.Label.alignment = TextAnchor.UpperLeft;
                SetRect(row.Label.rectTransform, new Vector2(0f, 0.34f), Vector2.one, new Vector2(9f, 0f), new Vector2(-9f, -4f));

                var track = CreatePanel(row.Button.transform, "StandingMeterTrack", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(9f, 6f), new Vector2(-9f, 13f), new Color(0.03f, 0.06f, 0.10f, 0.96f));
                var fillGo = CreatePanel(track.transform, "StandingMeterFill", Vector2.zero, new Vector2(0.5f, 1f), Vector2.zero, Vector2.zero, new Color(0.36f, 0.88f, 0.68f, 0.95f));
                var midTick = CreatePanel(track.transform, "StandingMeterMid", new Vector2(0.5f, 0f), new Vector2(0.5f, 1f), new Vector2(-0.5f, 0f), new Vector2(0.5f, 0f), new Color(1f, 1f, 1f, 0.30f));
                midTick.GetComponent<Image>().raycastTarget = false;
                fillGo.GetComponent<Image>().raycastTarget = false;
                track.GetComponent<Image>().raycastTarget = false;

                row.Root = row.Button.gameObject;
                row.Background = row.Button.GetComponent<Image>();
                row.MeterFill = fillGo.GetComponent<RectTransform>();
                row.MeterFillImage = fillGo.GetComponent<Image>();
                _factionRowPool.Add(row);
            }
            _factionsEmptyText.transform.SetAsLastSibling();
            return _factionRowPool[index];
        }

        private void BuildTerritoryChronicleTab(Transform body)
        {
            // Top-left: Isidis Concession Operation Card
            var opPane = CreatePanel(body, "OperationPane", new Vector2(0f, 0.42f), new Vector2(0.52f, 1f), new Vector2(0f, 4f), new Vector2(-4f, 0f), new Color(0.04f, 0.08f, 0.14f, 0.94f));
            var opTitle = CreateText(opPane.transform, "ISIDIS CONCESSION OPERATION", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.98f, 0.80f, 0.42f));
            SetRect(opTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.75f, 1f), new Vector2(10f, -24f), new Vector2(-6f, -4f));

            var opRefreshBtn = CreateButton(opPane.transform, "REFRESH", new Color(0.14f, 0.44f, 0.40f), () =>
            {
                _regionsFeed.Refresh();
                OnCommandRequested?.Invoke("+operation");
            });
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

            _territoryPane = CreateReadingPane(terrPane.transform, "TerritoryList", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(6f, 6f), new Vector2(-6f, -26f), string.Empty);

            // Bottom: Corridor Chronicle (+chronicle), only read, with the pages of its archive
            var chronPane = CreatePanel(body, "ChroniclePane", new Vector2(0f, 0f), new Vector2(1f, 0.41f), new Vector2(0f, 4f), new Vector2(0f, -4f), new Color(0.03f, 0.06f, 0.11f, 0.95f));
            var chronTitle = CreateText(chronPane.transform, "CORRIDOR CHRONICLE", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.48f, 0.92f, 0.88f));
            SetRect(chronTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.56f, 1f), new Vector2(10f, -26f), new Vector2(-6f, -4f));

            var chronNav = CreatePanel(chronPane.transform, "ChronNav", new Vector2(0.56f, 1f), new Vector2(1f, 1f), new Vector2(4f, -26f), new Vector2(-8f, -4f), Color.clear);
            var chlg = chronNav.AddComponent<HorizontalLayoutGroup>();
            chlg.spacing = 4f; chlg.childControlWidth = true; chlg.childControlHeight = true; chlg.childForceExpandWidth = true;

            CreateButton(chronNav.transform, "RECENT", new Color(0.14f, 0.34f, 0.46f), () => ReadChronicle(-1));
            _chronicleNewerBtn = CreateButton(chronNav.transform, "NEWER PAGE", new Color(0.14f, 0.30f, 0.42f), () => ReadChronicle(_chroniclePage - 1));
            _chronicleNewerBtn.gameObject.SetActive(false);
            CreateButton(chronNav.transform, "OLDER ARCHIVE", new Color(0.18f, 0.32f, 0.46f), () => ReadChronicle(_chroniclePage + 1));

            _chroniclePane = CreateReadingPane(chronPane.transform, "ChronicleReading", Vector2.zero, Vector2.one, new Vector2(4f, 6f), new Vector2(-4f, -30f), "Press RECENT to read what happened in the Corridor.");
        }

        /// <summary>Asks for what this window only reads. The pane shows the answer as it came.</summary>
        private void Read(TacSimReadingPane pane, string command)
        {
            _twice.Disarm();
            pane.Ask(command, OnCommandRequested);
        }

        /// <summary>A page of the chronicle's archive, or its newest part for -1.</summary>
        private void ReadChronicle(int page)
        {
            _chroniclePage = page;
            _chronicleNewerBtn.gameObject.SetActive(page > 0);
            Read(_chroniclePane, page < 0 ? "+chronicle" : $"+chronicle/archive {page}");
        }

        public void ShowInReadingPanes(string richLine, bool begins)
        {
            foreach (var pane in ReadingPanes) pane?.Show(richLine, begins);
            _answerPane?.ShowLast(richLine, begins);
        }

        private TacSimReadingPane[] ReadingPanes =>
            new[] { _recapPane, _clocksPane, _dossierPane, _chroniclePane, _recordPane, _threadPane, _npcRelationshipPane, _npcLorePane };

        private TacSimReadingPane CreateReadingPane(Transform parent, string name, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, string intro)
        {
            var viewport = CreatePanel(parent, name, aMin, aMax, oMin, oMax, new Color(0.02f, 0.05f, 0.09f, 0.90f));
            return new TacSimReadingPane(viewport, at => CreateText(at, string.Empty, 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.93f, 0.98f)), intro);
        }

        /// <summary>A list that scrolls. Its rows are as high as they say themselves.</summary>
        private RectTransform CreateRows(Transform parent, string name, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, float spacing)
        {
            var viewport = CreatePanel(parent, name, aMin, aMax, oMin, oMax, new Color(0.02f, 0.05f, 0.09f, 0.90f));
            return TacSimReadingPane.AddColumn(viewport, spacing, rowsHaveOwnHeight: true);
        }

        /// <summary>The line of a list that says why there are no rows, or not all of them.</summary>
        private Text CreateListLine(Transform rows, float height)
        {
            var line = CreateText(rows, "Loading...", 11, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.62f, 0.74f, 0.84f));
            line.horizontalOverflow = HorizontalWrapMode.Wrap;
            line.rectTransform.sizeDelta = new Vector2(0f, height);
            return line;
        }

        private static void ShowListLine(Text line, string words)
        {
            line.text = words ?? string.Empty;
            line.gameObject.SetActive(words != null);
        }

        private Button CreateRowButton(Transform rows, float height, Action onClick, out Text label)
        {
            var btn = CreateButton(rows, string.Empty, new Color(0.07f, 0.14f, 0.22f, 0.94f), onClick);
            btn.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, height);
            label = btn.GetComponentInChildren<Text>();
            label.alignment = TextAnchor.MiddleLeft;
            label.supportRichText = true;
            SetRect(label.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-10f, 0f));
            return btn;
        }

        private void BuildRecordTicketsTab(Transform body)
        {
            // Top-left: Legal Record & Registry Impounds (+record)
            var recPane = CreatePanel(body, "RecordPane", new Vector2(0f, 0.54f), new Vector2(0.51f, 1f), new Vector2(0f, 4f), new Vector2(-4f, 0f), new Color(0.03f, 0.06f, 0.11f, 0.94f));
            var recTitle = CreateText(recPane.transform, "LEGAL RECORD & REGISTRY IMPOUNDS", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.98f, 0.76f, 0.42f));
            SetRect(recTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.74f, 1f), new Vector2(10f, -24f), new Vector2(-4f, -4f));
            var recRefBtn = CreateButton(recPane.transform, "READ RECORD", new Color(0.14f, 0.40f, 0.48f), ReadRecord);
            SetRect(recRefBtn.GetComponent<RectTransform>(), new Vector2(0.76f, 1f), new Vector2(1f, 1f), new Vector2(2f, -24f), new Vector2(-6f, -4f));

            _recordPane = CreateReadingPane(recPane.transform, "RecordReading", Vector2.zero, Vector2.one, new Vector2(4f, 72f), new Vector2(-4f, -28f), "Press READ RECORD to read what is proven against you, and what restrictions are in force.");

            _fineRows = CreateRows(recPane.transform, "FinesList", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(4f, 6f), new Vector2(-4f, 68f), 3f);
            _finesEmptyText = CreateListLine(_fineRows, 26f);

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
            _requestBtn = CreateButton(euPane.transform, "FILE REQ", new Color(0.14f, 0.46f, 0.38f), SubmitNewSupportRequest);
            SetRect(_requestBtn.GetComponent<RectTransform>(), new Vector2(0.79f, 0f), new Vector2(1f, 0f), new Vector2(2f, 6f), new Vector2(-8f, 34f));

            // Bottom-left: Open Support Tickets (+jobs)
            var tListPane = CreatePanel(body, "TicketsListPane", new Vector2(0f, 0f), new Vector2(0.49f, 0.52f), new Vector2(0f, 4f), new Vector2(-4f, -4f), new Color(0.02f, 0.05f, 0.09f, 0.92f));
            var tlTitle = CreateText(tListPane.transform, "SUPPORT TICKETS & REQUESTS", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.55f, 0.88f, 0.98f));
            SetRect(tlTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.50f, 1f), new Vector2(10f, -24f), new Vector2(-2f, -4f));
            // The list below has the player's own. Staff read the rest of their queues here.
            var tlQueuesBtn = CreateButton(tListPane.transform, "READ QUEUES", new Color(0.14f, 0.34f, 0.46f), () => Read(_threadPane, "+jobs"));
            SetRect(tlQueuesBtn.GetComponent<RectTransform>(), new Vector2(0.50f, 1f), new Vector2(0.75f, 1f), new Vector2(2f, -24f), new Vector2(-2f, -4f));
            var tlRefBtn = CreateButton(tListPane.transform, "REFRESH", new Color(0.14f, 0.40f, 0.48f), () =>
            {
                _finesFeed.Refresh();
                _ticketsFeed.Refresh();
                OnCommandRequested?.Invoke("+enduser");
            });
            SetRect(tlRefBtn.GetComponent<RectTransform>(), new Vector2(0.76f, 1f), new Vector2(1f, 1f), new Vector2(2f, -24f), new Vector2(-6f, -4f));

            _ticketRows = CreateRows(tListPane.transform, "TicketsListBody", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(6f, 6f), new Vector2(-6f, -26f), 4f);
            _ticketsEmptyText = CreateListLine(_ticketRows, 26f);

            // Bottom-right: the thread of the selected ticket, and a reply (+job/comment)
            var tDetailPane = CreatePanel(body, "TicketDetailPane", new Vector2(0.51f, 0f), new Vector2(1f, 0.52f), new Vector2(4f, 4f), new Vector2(0f, -4f), new Color(0.03f, 0.06f, 0.11f, 0.94f));
            _threadPane = CreateReadingPane(tDetailPane.transform, "TicketThread", Vector2.zero, Vector2.one, new Vector2(4f, 40f), new Vector2(-4f, -4f), NoTicketPicked);

            _ticketReplyInput = CreateInputField(tDetailPane.transform, "Reply to selected ticket...", new Vector2(0f, 0f), new Vector2(0.78f, 0f), new Vector2(8f, 6f), new Vector2(-4f, 34f));
            _ticketReplyBtn = CreateButton(tDetailPane.transform, "REPLY", new Color(0.14f, 0.46f, 0.42f), SubmitTicketReply);
            SetRect(_ticketReplyBtn.GetComponent<RectTransform>(), new Vector2(0.80f, 0f), new Vector2(1f, 0f), new Vector2(2f, 6f), new Vector2(-8f, 34f));
        }

        private PooledFineRow FineRow(int index)
        {
            while (_fineRowPool.Count <= index)
            {
                var row = new PooledFineRow();
                row.Button = CreateRowButton(_fineRows, 26f, () => PayFine(row), out row.Label);
                _fineRowPool.Add(row);
            }
            _finesEmptyText.transform.SetAsLastSibling();
            return _fineRowPool[index];
        }

        private PooledTicketRow TicketRow(int index)
        {
            while (_ticketRowPool.Count <= index)
            {
                var row = new PooledTicketRow();
                row.Button = CreateRowButton(_ticketRows, 32f, () => InspectTicket(row.TicketId), out row.Label);
                row.Root = row.Button.gameObject;
                row.Background = row.Button.GetComponent<Image>();
                _ticketRowPool.Add(row);
            }
            _ticketsEmptyText.transform.SetAsLastSibling();
            return _ticketRowPool[index];
        }

        private void BuildNpcIntelTab(Transform body)
        {
            // Left: Informant Intel Log, and +intel/clear
            var intelPane = CreatePanel(body, "InformantIntelPane", new Vector2(0f, 0f), new Vector2(0.51f, 1f), new Vector2(0f, 4f), new Vector2(-4f, 0f), new Color(0.03f, 0.06f, 0.11f, 0.94f));
            var iTitle = CreateText(intelPane.transform, "INFORMANT INTEL LOG", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.48f, 0.92f, 0.84f));
            SetRect(iTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.46f, 1f), new Vector2(10f, -26f), new Vector2(-4f, -4f));
            var iRefBtn = CreateButton(intelPane.transform, "REFRESH", new Color(0.14f, 0.38f, 0.48f), _intelFeed.Refresh);
            SetRect(iRefBtn.GetComponent<RectTransform>(), new Vector2(0.47f, 1f), new Vector2(0.70f, 1f), new Vector2(2f, -26f), new Vector2(-2f, -4f));
            _clearIntelBtn = CreateButton(intelPane.transform, "CLEAR MINE", new Color(0.48f, 0.18f, 0.20f), HandleClearIntelClicked);
            SetRect(_clearIntelBtn.GetComponent<RectTransform>(), new Vector2(0.71f, 1f), new Vector2(1f, 1f), new Vector2(2f, -26f), new Vector2(-8f, -4f));

            _intelPane = CreateReadingPane(intelPane.transform, "IntelLog", Vector2.zero, Vector2.one, new Vector2(4f, 42f), new Vector2(-4f, -30f), string.Empty);

            _intelFilterInput = CreateInputField(intelPane.transform, "Filter by subject...", new Vector2(0f, 0f), new Vector2(0.76f, 0f), new Vector2(8f, 6f), new Vector2(-4f, 34f));
            var filterBtn = CreateButton(intelPane.transform, "FILTER", new Color(0.16f, 0.42f, 0.54f), RefreshNpcIntelUi);
            SetRect(filterBtn.GetComponent<RectTransform>(), new Vector2(0.78f, 0f), new Vector2(1f, 0f), new Vector2(2f, 6f), new Vector2(-8f, 34f));

            // Right: Private NPC Relationship & Authored Lore (+npc/relationship, +npc/lore)
            var npcPane = CreatePanel(body, "NpcDossierPane", new Vector2(0.52f, 0f), new Vector2(1f, 1f), new Vector2(4f, 4f), Vector2.zero, new Color(0.03f, 0.06f, 0.11f, 0.94f));
            var nTitle = CreateText(npcPane.transform, "PRIVATE NPC RELATIONSHIP & LORE", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.96f, 0.80f, 0.44f));
            SetRect(nTitle.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -26f), new Vector2(-10f, -4f));

            _npcTargetInput = CreateInputField(npcPane.transform, "Present NPC name...", new Vector2(0f, 1f), new Vector2(0.66f, 1f), new Vector2(8f, -60f), new Vector2(-4f, -32f));
            var relBtn = CreateButton(npcPane.transform, "RELATIONSHIP", new Color(0.14f, 0.48f, 0.38f), SubmitNpcRelationshipQuery);
            SetRect(relBtn.GetComponent<RectTransform>(), new Vector2(0.68f, 1f), new Vector2(1f, 1f), new Vector2(2f, -60f), new Vector2(-8f, -32f));

            _npcRelationshipPane = CreateReadingPane(npcPane.transform, "RelationshipReading", new Vector2(0f, 0.48f), new Vector2(1f, 1f), new Vector2(4f, 6f), new Vector2(-4f, -66f), "Enter the name of an NPC who is here to read how they stand with you.");

            _npcLoreTopicInput = CreateInputField(npcPane.transform, "Exact lore topic...", new Vector2(0f, 0.40f), new Vector2(0.72f, 0.40f), new Vector2(8f, -14f), new Vector2(-4f, 14f));
            var loreBtn = CreateButton(npcPane.transform, "ASK LORE", new Color(0.32f, 0.34f, 0.56f), SubmitNpcLoreQuery);
            SetRect(loreBtn.GetComponent<RectTransform>(), new Vector2(0.74f, 0.40f), new Vector2(1f, 0.40f), new Vector2(2f, -14f), new Vector2(-8f, 14f));

            _npcLorePane = CreateReadingPane(npcPane.transform, "LoreReading", new Vector2(0f, 0f), new Vector2(1f, 0.36f), new Vector2(4f, 8f), new Vector2(-4f, -6f), "Enter the name of an NPC who is here and an exact topic to read what they tell of it.");
        }

        private void HandleClearIntelClicked()
        {
            const string cmd = "+intel/clear";
            if (!_twice.Press(cmd, string.Empty, _clearIntelBtn, "CLEAR MINE", "CONFIRM")) return;
            Act(cmd);
            _intelFeed.Refresh();
        }

        private void SubmitNpcRelationshipQuery()
        {
            if (_npcTargetInput == null) return;
            Read(_npcRelationshipPane, TacSimSceneCommands.BuildNpcRelationshipCommand(_npcTargetInput.text));
        }

        private void SubmitNpcLoreQuery()
        {
            if (_npcTargetInput == null || _npcLoreTopicInput == null) return;
            Read(_npcLorePane, TacSimSceneCommands.BuildNpcLoreCommand(_npcTargetInput.text, _npcLoreTopicInput.text));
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

        private void ReadRecord() => Read(_recordPane, "+record");

        private static string FineLabel(PooledFineRow row, bool waits)
        {
            string label = $"{(waits ? "CONFIRM PAY" : $"PAY {row.Cause}")} {row.Debt}";
            return row.Gate.Reason == null ? label : $"{label} — <color=#FFCC66>{MushProtocol.EscapeUnityRichText(row.Gate.Reason)}</color>";
        }

        private void PayFine(PooledFineRow row)
        {
            if (!_twice.Press(row.Command, row.Debt, waits => row.Label.text = FineLabel(row, waits))) return;
            Act(row.Command);
            _finesFeed.Refresh();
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
            string title = _reqTitleInput.text, body = _reqBodyInput.text;
            string cmd = TacSimComplianceAndTicketsState.BuildNewRequestCommand(title, body);
            if (string.IsNullOrEmpty(cmd)) return;
            Act(cmd);
            _ticketsFeed.Refresh();
            _sentRequest.Send(cmd.Substring("+request ".Length, cmd.IndexOf('=') - "+request ".Length), _ticketsFeed.View("tickets"), () =>
            {
                if (_reqTitleInput.text == title && _reqBodyInput.text == body) _reqTitleInput.text = _reqBodyInput.text = string.Empty;
            });
            RefreshTicketsUi();
        }

        private void InspectTicket(long id)
        {
            // One box serves every ticket: words for the last one must not go to this one.
            if (id != _selectedTicket)
            {
                _ticketReplyInput.text = string.Empty;
                _sentReply.Forget();
            }
            _selectedTicket = id;
            ShowThread();
            RefreshTicketsUi();
        }

        private void ShowThread()
        {
            _threadFeed.Close();
            if (_threadPane.Reads) _threadPane.Clear();
            if (_selectedTicket == 0) return;
            var one = JsonNode.NewObject();
            one["ticket_id"] = JsonNode.FromLong(_selectedTicket);
            _threadFeed.Show(_ws?.PortFeeds, one);
        }

        private void SubmitTicketReply()
        {
            string body = _ticketReplyInput.text;
            string cmd = TacSimComplianceAndTicketsState.BuildTicketCommentCommand(_selectedTicket.ToString(), body);
            if (string.IsNullOrEmpty(cmd)) return;
            Act(cmd);
            // The list and the thread: both are the section `tickets`.
            _ticketsFeed.Refresh();
            _sentReply.Send(TacSimSentWords.Of(cmd), _threadFeed.View("tickets"), () =>
            {
                if (_ticketReplyInput.text == body) _ticketReplyInput.text = string.Empty;
            });
            RefreshTicketsUi();
        }

        /// <summary>The places of the comments with these words in the whole thread. The newest comes after the first.</summary>
        private static List<string> CommentsWith(string words, JsonNode tickets)
        {
            var comments = tickets["rows"][0]["comments"];
            var rows = TacSimFeedWords.Rows(comments);
            var places = new List<string>();
            for (int i = 0; i < rows.Count; i++)
                if (rows[i].Str("text") == words) places.Add(CommentPlace(comments, i).ToString());
            return places;
        }

        /// <summary>Its place in the whole thread, as `+job` numbers them.</summary>
        private static long CommentPlace(JsonNode comments, int row) =>
            row == 0 ? 1 : Math.Max(TacSimFeedWords.Rows(comments).Count, comments.Long("total")) - row + 1;

        private void InspectFactionByName(string factionName)
        {
            _selectedFaction = factionName;
            ShowDossier();
            RefreshFactionsUi();
        }

        /// <summary>
        /// `+faction`: the end of a long charter and the accounts of the faction are in no feed. The next press shows the
        /// dossier again.
        /// </summary>
        private void ReadFactionInWords()
        {
            if (_dossierPane.Reads) _dossierPane.Clear();
            else Read(_dossierPane, "+faction " + _selectedFaction);
            RefreshFactionsUi();
        }

        private void ShowDossier()
        {
            _dossierFeed.Close();
            if (_dossierPane.Reads) _dossierPane.Clear();
            if (_selectedFaction.Length == 0) return;
            var one = JsonNode.NewObject();
            one["faction"] = JsonNode.FromString(_selectedFaction);
            _dossierFeed.Show(_ws?.PortFeeds, one);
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
            OnOrdersDeskRequested?.Invoke();
        }

        private void HandleSecondaryIntelAction()
        {
            if (IsArenaSignalModeActive)
            {
                if (_arena?.State != null && (_arena.State.IsWreck || !_arena.State.HasEcm)) return;
                OnCommandRequested?.Invoke("emcon");
                return;
            }
            _contactsFeed.Refresh();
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
            _selectedContactId = rawContactId;
            _twice.Disarm();
            RefreshContactsUi();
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
            if (tab == SceneIntelTab.TerritoryChronicle) OnCommandRequested?.Invoke("+operation");
            else if (tab == SceneIntelTab.RecordTickets) OnCommandRequested?.Invoke("+enduser");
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
                ShowFeeds();
                RefreshUi();
            }
        }

        private void RefreshUi()
        {
            RefreshSceneUi();
            RefreshContactsUi();
            RefreshFactionsUi();
            RefreshTerritoryUi();
            RefreshOperationUi();
            RefreshFinesUi();
            RefreshEndUserUi();
            RefreshTicketsUi();
            RefreshNpcIntelUi();
            RefreshFieldRigsUi();
            RefreshSiteBuilderUi();
        }

        public void SetOpen(bool open)
        {
            if (_modalRoot == null) return;
            if (!open)
            {
                _twice.Disarm();
                ShowInReadingPanes(string.Empty, begins: true);
            }
            _modalRoot.SetActive(open);
            if (open)
            {
                _modalRoot.transform.SetAsLastSibling();
                SelectTab(IsArenaSignalModeActive ? SceneIntelTab.SignalContacts : ActiveTab);
            }
            else
            {
                ShowFeeds();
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
            _selectedContactId = string.Empty;
            _selectedFaction = string.Empty;
            _selectedTicket = 0;
            _lastTurnAlertKey = -1;
            _activeHullId = string.Empty;
            _chroniclePage = -1;
            if (_chronicleNewerBtn != null) _chronicleNewerBtn.gameObject.SetActive(false);
            foreach (var pane in ReadingPanes) pane?.Clear();
            _answerPane?.Clear();
            _sentReply.Forget();
            _sentRequest.Forget();
            _selectedRigSlot = 1;
            for (int i = 0; i < _lastAutoRefreshAt.Length; i++) _lastAutoRefreshAt[i] = -100f;
            _twice.Disarm();
            _worldAffairs.Reset();
            _compliance.Reset();
            _fieldRigs.Reset();
            _siteBuilder.Reset();
            if (_modalRoot != null) _modalRoot.SetActive(false);
            if (_sceneBannerRoot != null) _sceneBannerRoot.SetActive(false);
            ShowFeeds();
            RefreshUi();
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
                Status = data.Str("status", TacSimFeedWords.Unknown),
                Round = data.Int("round", -1),
                Turn = data.Int("turn", -1),
                CurrentActor = MushProtocol.ParseObjRef(data["current_actor"]),
                Facilitator = MushProtocol.ParseObjRef(data["facilitator"]),
                Anchor = MushProtocol.ParseObjRef(data["anchor"]),
                HasFullKeyframe = true
            };

            ParseObjRefArray(data["participants"].AsArray(), st.Participants);
            ParseObjRefArray(data["observers"].AsArray(), st.Observers);
            if (!data.ContainsKey("current_actor")) st.UnnamedActor = TacSimFeedWords.Unknown;
            else if (st.Participants.Count > 0) st.UnnamedActor = "Someone";
            AddSceneNotes(data, st);

            _scene = st;
            CheckLocalTurnTransition();
            RefreshSceneUi();
        }

        private static void AddSceneNotes(JsonNode data, ActiveRpSceneState st)
        {
            if (string.Equals(st.Status, "paused", StringComparison.OrdinalIgnoreCase))
            {
                switch (data.Str("pause_reason"))
                {
                    case "facilitator": st.Notes.Add("(paused by the facilitator)"); break;
                    case "server_restart": st.Notes.Add("(paused by a server restart — the facilitator must +timestop/resume)"); break;
                    default: st.Notes.Add($"(why it is paused: {TacSimFeedWords.Unknown})"); break;
                }
            }
            if (data["nudge_after_s"].IsNumber && !st.IsOver)
                st.Notes.Add($"Nudge: the current actor is asked to pass or hold after {data.Long("nudge_after_s") / 60} min on their turn.");

            // The counts go to everybody, and who gave which answer to the facilitator and staff alone.
            var asked = data["consent"].AsObject();
            if (!data.ContainsKey("consent")) st.Notes.Add("Consent record: unknown");
            if (asked == null || asked.Count == 0) return;
            st.Notes.Add("<color=#66EECC><b>CONSENT RECORD</b></color>");
            foreach (var about in asked)
            {
                var counts = new List<string>();
                foreach (var choice in about.Value.AsObject() ?? new Dictionary<string, JsonNode>())
                    counts.Add($"{choice.Value.AsString(TacSimFeedWords.Unknown)} {choice.Key}");
                st.Notes.Add(MushProtocol.EscapeUnityRichText($"  {about.Key}: {string.Join(", ", counts)}"));
                foreach (var vote in data["votes"].AsArray() ?? new List<JsonNode>())
                {
                    if (vote.Str("about") != about.Key) continue;
                    string who = !vote.ContainsKey("who") ? TacSimFeedWords.Unknown : vote["who"].IsNull ? "Someone" : TacSimFeedWords.Of(vote["who"], "name");
                    st.Notes.Add($"    {who} — {TacSimFeedWords.Of(vote, "choice")} (round {TacSimFeedWords.Of(vote, "round")})");
                }
            }
        }

        /// <summary>
        /// Applies the lightweight `RoomView.ambient["scene"]` glance when walking into a room with an active scene.
        /// Never overwrites a full `scenes` keyframe of the same scene ID.
        /// </summary>
        public void ApplyRoomSceneGlance(MushSceneAmbient glance)
        {
            // Members of a scene and staff in its room are told when it changes. Nobody tells staff who walk in or out, so ask
            // when they come to another one, and when they leave it.
            bool holds = _scene != null && _scene.HasFullKeyframe && !_scene.IsOver;
            if (glance == null ? holds : _scene == null || _scene.Id != glance.Id) _sceneFeed.Refresh();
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
        /// The desks of this window that still read text. The families say which replies are awaited, and which of those the
        /// window asked for by itself, so that a silent query of one hides no line of another (reviews B-165 and B-189).
        /// </summary>
        public void IngestServerOutputScoped(
            string plainLine,
            bool allowWorldAffairs, bool silentWorldAffairs,
            bool allowCompliance, bool silentCompliance,
            bool allowFieldRigs, bool silentFieldRigs,
            bool allowSiteBuilder, bool silentSiteBuilder,
            out bool consumedBySilent)
        {
            consumedBySilent = false;
            if (string.IsNullOrWhiteSpace(plainLine)) return;

            if (allowWorldAffairs && _worldAffairs.IngestOutput(plainLine))
            {
                RefreshOperationUi();
                consumedBySilent |= silentWorldAffairs;
            }
            if (allowCompliance && _compliance.IngestOutput(plainLine))
            {
                RefreshEndUserUi();
                consumedBySilent |= silentCompliance;
            }
            if (allowFieldRigs && _fieldRigs.IngestOutput(plainLine))
            {
                RefreshFieldRigsUi();
                consumedBySilent |= silentFieldRigs;
            }
            if (allowSiteBuilder && _siteBuilder.IngestOutput(plainLine))
            {
                RefreshSiteBuilderUi();
                consumedBySilent |= silentSiteBuilder;
            }
        }

        public void IngestServerOutput(string plainLine) =>
            IngestServerOutputScoped(plainLine, true, false, true, false, true, false, true, false, out _);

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
            if (_intelPane == null) return;
            var view = _intelFeed.View(PortFeedStore.WholeFrame);
            var lines = new List<string>();
            if (view.Notice != null) lines.Add($"<i>{MushProtocol.EscapeUnityRichText(view.Notice)}</i>");
            if (view.Data != null)
            {
                string filter = _intelFilterInput.text.Trim();
                var records = view.Data["records"].AsArray();
                var shown = records?.FindAll(r => r.Str("subject", string.Empty).IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0);
                string about = MushProtocol.EscapeUnityRichText(filter);
                if (shown == null) lines.Add(TacSimFeedWords.UnknownList);
                else if (shown.Count == 0) lines.Add(filter.Length == 0 ? "You have no intel on file. Your informants report here when they have something to tell you." : $"No intel on file about {about}.");
                else lines.Add($"<color=#66EECC><b>{(filter.Length == 0 ? "Your intel log" : $"Intel about {about}")} — {shown.Count} {(shown.Count == 1 ? "record" : "records")}, newest first:</b></color>");
                // This feed is older than the port feeds and does not say what time it is.
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                foreach (var r in shown ?? new List<JsonNode>())
                {
                    string room = TacSimFeedWords.Of(r, "room", string.Empty);
                    if (room.Length > 0) room = $" in {room}";
                    string pool = TacSimFeedWords.Of(r, "for", string.Empty);
                    if (pool.Length > 0) pool = $" <color=#66EEAA>[to {pool}]</color>";
                    lines.Add($"• <color=#8EB0CA>{TacSimFeedWords.Ago(r["ts"], now)} ago</color> <b>{TacSimFeedWords.Of(r, "subject")}</b> [{TacSimFeedWords.Of(r, "kind")}]{room}: {TacSimFeedWords.Of(r, "detail")} <color=#88AABB>({TacSimFeedWords.Of(r, "provenance")})</color>{pool}");
                }
            }
            _intelPane.Say(string.Join("\n", lines));
        }

        private const string FactionsTitle = "CORRIDOR FACTIONS & STANDING  (CLICK FACTION FOR DOSSIER)";
        private const string NoFactionPicked = "Select any faction on the left to inspect its charter, known members, holdings, and recent standing receipts.";

        private void RefreshFactionsUi()
        {
            if (_factionRows == null) return;
            var view = _factionsFeed.View("factions");
            var rows = TacSimFeedWords.Rows(view.Data);
            _factionsHeaderText.text = view.Data == null
                ? FactionsTitle
                : $"CORRIDOR FACTIONS: {TacSimFeedWords.Of(view.Data, "total", TacSimFeedWords.Unknown)}  (CLICK FACTION FOR DOSSIER)";

            for (int i = 0; i < rows.Count; i++)
            {
                var fac = rows[i];
                var slot = FactionRow(i);
                slot.FactionName = fac.Str("name", string.Empty);
                string badge = string.Empty;
                if (!fac.ContainsKey("is_member")) badge = " <color=#88A0B8>[Member: unknown]</color>";
                else if (fac.Bool("is_member"))
                {
                    string title = MembershipIn(slot.FactionName).Str("title");
                    badge = $" <color=#66EEAA>[{(string.IsNullOrEmpty(title) ? "Member" : MushProtocol.EscapeUnityRichText(title))}]</color>";
                }
                // Only staff are told. The mark keeps them from naming it in public.
                if (fac.Bool("is_hidden")) badge += " <color=#FF9955>[HIDDEN]</color>";

                var standing = fac["standing"];
                // A faction that keeps itself hidden tells nobody where they stand with it.
                bool tells = !fac.ContainsKey("standing") || !standing.IsNull;
                string stands = tells ? "  —  <color=#88A0B8>Standing unknown</color>" : string.Empty;
                float fillRatio = 0.5f;
                var fillCol = new Color(0.42f, 0.54f, 0.66f, 0.85f);
                if (standing["score"].IsNumber)
                {
                    int score = standing.Int("score");
                    string hex = TacSimWorldAffairsState.StandingColorHex(score, standing.Str("band"));
                    stands = $"  —  <color={hex}><b>{TacSimFeedWords.Capital(TacSimFeedWords.Of(standing, "band"))} ({Signed(score)})</b></color>";
                    fillRatio = TacSimWorldAffairsState.NormalizeStandingRatio(score);
                    if (!ColorUtility.TryParseHtmlString(hex, out fillCol)) fillCol = new Color(0.45f, 0.85f, 0.90f, 1f);
                }

                slot.Label.text = $"<b>{TacSimFeedWords.Of(fac, "name")}</b>{badge}{stands}";
                slot.MeterFill.parent.gameObject.SetActive(tells);
                slot.MeterFill.anchorMax = new Vector2(Mathf.Clamp01(fillRatio), 1f);
                slot.MeterFillImage.color = fillCol;
                slot.Background.color = slot.FactionName == _selectedFaction
                    ? new Color(0.16f, 0.36f, 0.48f, 0.98f)
                    : new Color(0.07f, 0.14f, 0.22f, 0.94f);
                slot.Root.SetActive(true);
            }
            for (int i = rows.Count; i < _factionRowPool.Count; i++) _factionRowPool[i].Root.SetActive(false);
            ShowListLine(_factionsEmptyText, TacSimFeedWords.ListLine(view, "No factions are known."));
            _dossierReadBtn.gameObject.SetActive(_selectedFaction.Length > 0);
            _dossierReadBtnLabel.text = _dossierPane.Reads ? "BACK TO THE DOSSIER" : "READ CHARTER & ACCOUNTS";
            if (!_dossierPane.Reads) _dossierPane.Say(_selectedFaction.Length == 0 ? NoFactionPicked : DossierWords());
        }

        private static string Signed(int n) => n >= 0 ? $"+{n}" : n.ToString();

        private JsonNode MembershipIn(string faction) =>
            TacSimFeedWords.Rows(_factionsFeed.View("my_memberships").Data).Find(m => m.Str("faction_name") == faction) ?? JsonNode.Null;

        /// <summary>
        /// What `+faction` and `+standing` print of one faction. What the server sent as `null` is not for this player, and
        /// the dossier does not name it.
        /// </summary>
        private string DossierWords()
        {
            var lines = new List<string> { $"<color=#66EECC><b>{MushProtocol.EscapeUnityRichText(_selectedFaction.ToUpperInvariant())} — DOSSIER</b></color>" };
            var view = _dossierFeed.View("factions");
            if (view.Notice != null) lines.Add($"<i>{MushProtocol.EscapeUnityRichText(view.Notice)}</i>");
            var f = view.Data != null ? view.Data["rows"][0] : JsonNode.Null;
            if (view.Data != null && f.IsNull) lines.Add("No such faction.");
            if (f.IsNull) return string.Join("\n", lines);

            string name = f.Str("name", string.Empty);
            var aliases = Words(f["aliases"]);
            lines.Add(TacSimFeedWords.Of(f, "name") + (aliases.Count > 0 ? $"  (also known as {string.Join(", ", aliases)})" : string.Empty));
            string charter = TacSimFeedWords.Of(f, "charter", string.Empty);
            if (!f.ContainsKey("charter")) lines.Add($"Charter: {TacSimFeedWords.Unknown}");
            else if (charter.Length > 0) lines.Add(charter + (f.Bool("charter_truncated") ? "…" : string.Empty));
            foreach (var edge in f["edges"].AsArray() ?? new List<JsonNode>())
                lines.Add($"{TacSimFeedWords.Capital(TacSimFeedWords.Of(edge, "kind"))} {TacSimFeedWords.Of(edge, "to_faction_name")}.");

            if (!f.ContainsKey("members")) lines.Add($"Known members: {TacSimFeedWords.Unknown}");
            var members = TacSimFeedWords.Rows(f["members"]);
            if (members.Count > 0) lines.Add($"Known members ({TacSimFeedWords.Of(f["members"], "total", TacSimFeedWords.Unknown)}):");
            foreach (var m in members)
            {
                string title = TacSimFeedWords.Of(m, "title", string.Empty);
                string level = TacSimFeedWords.Of(m, "level", string.Empty);
                lines.Add($"  {TacSimFeedWords.Of(m, "name")}{(title.Length > 0 ? $", {title}" : string.Empty)}{(level.Length > 0 ? $" [level {level}]" : string.Empty)}");
            }
            string others = TacSimFeedWords.CutLine(f["members"]);
            if (others != null) lines.Add($"  {others}");
            if (!f.ContainsKey("voices")) lines.Add($"Voice of the faction: {TacSimFeedWords.Unknown}");
            foreach (string voice in Words(f["voices"])) lines.Add($"Voice of the faction: {voice}");
            if (!f.ContainsKey("resources")) lines.Add($"Resource: {TacSimFeedWords.Unknown}");
            foreach (var pool in f["resources"].AsArray() ?? new List<JsonNode>())
                lines.Add($"Resource: {TacSimFeedWords.Of(pool, "kind")} = {TacSimFeedWords.Of(pool, "amount")}");

            var regions = _factionsFeed.View("regions");
            if (regions.Data == null) lines.Add($"Holdings: {MushProtocol.EscapeUnityRichText(regions.Notice)}");
            foreach (var region in TacSimFeedWords.Rows(regions.Data))
            {
                foreach (var hold in region["control"].AsArray() ?? new List<JsonNode>())
                {
                    if (hold.Str("faction_name") == name)
                        lines.Add($"Holds {TacSimFeedWords.Of(region, "name")} ({TacSimFeedWords.Of(hold, "kind")}).");
                }
            }

            if (regions.Data != null && regions.Data.Bool("truncated")) lines.Add("The game did not send every region, so it can hold more.");

            var mine = MembershipIn(name);
            if (mine.IsObject)
            {
                string title = TacSimFeedWords.Of(mine, "title", string.Empty);
                string covert = mine.Str("visibility") == "covert" ? "  (covert — only you and staff know)" : string.Empty;
                lines.Add($"Your membership: level {TacSimFeedWords.Of(mine, "level")}{(title.Length > 0 ? $", {title}" : string.Empty)}{covert}");
            }

            var stances = _factionsFeed.View("stances");
            if (stances.Data == null) lines.Add($"Stances: {MushProtocol.EscapeUnityRichText(stances.Notice)}");
            AddStances(lines, TacSimFeedWords.Rows(stances.Data), name);
            if (stances.Data != null && stances.Data.Bool("truncated")) lines.Add("The game did not send every stance, so there can be more.");

            var standing = f["standing"];
            if (f.ContainsKey("standing") && standing.IsNull) return string.Join("\n", lines);
            lines.Add("<color=#FFCC66><b>RECENT STANDING RECEIPTS:</b></color>");
            if (!standing["receipts"]["rows"].IsArray) lines.Add($"  {TacSimFeedWords.Unknown}");
            else if (standing["receipts"]["rows"].Count == 0) lines.Add($"  No recorded standing receipts yet for {TacSimFeedWords.Of(f, "name")}.");
            foreach (var r in TacSimFeedWords.Rows(standing["receipts"]))
            {
                bool known = r["delta"].IsNumber;
                string color = !known ? "#88A0B8" : r.Int("delta") >= 0 ? "#66EEAA" : "#FF6E7A";
                string voided = r.Bool("is_voided") ? " <color=#8899AA>(voided)</color>" : string.Empty;
                lines.Add($"  <color={color}><b>{(known ? Signed(r.Int("delta")) : TacSimFeedWords.Unknown)}</b></color> {TacSimFeedWords.Of(r, "reason")} <color=#88AABB>[{TacSimFeedWords.Of(r, "cause")}]</color>{voided}");
            }
            return string.Join("\n", lines);
        }

        private static List<string> Words(JsonNode list) =>
            (list.AsArray() ?? new List<JsonNode>()).ConvertAll(word => MushProtocol.EscapeUnityRichText(word.AsString(TacSimFeedWords.Unknown)));

        /// <summary>The stances that name the faction, as `+faction` says them: a mutual one once, from its own side.</summary>
        private static void AddStances(List<string> lines, List<JsonNode> stances, string faction)
        {
            bool Same(JsonNode a, JsonNode b) => a.Str("kind") == b.Str("kind") && a.Str("name") == b.Str("name");
            foreach (var row in stances)
            {
                bool own = row["from"].Str("kind") == "faction" && row["from"].Str("name") == faction;
                if (!own && !(row["to"].Str("kind") == "faction" && row["to"].Str("name") == faction)) continue;
                bool mutual = stances.Exists(back => Same(back["from"], row["to"]) && Same(back["to"], row["from"]) && back.Str("stance") == row.Str("stance"));
                if (!own && mutual) continue;
                string suffix = mutual ? " (mutual)" : row.Str("stance") == "allied" ? " (unreciprocated)" : string.Empty;
                string stance = TacSimFeedWords.Of(row, "stance") + suffix;
                lines.Add(own
                    ? $"Stance toward {TacSimFeedWords.Of(row["to"], "name")}: {stance}."
                    : $"{TacSimFeedWords.Of(row["from"], "name")} stands {stance} toward it.");
            }
        }

        private void RefreshTerritoryUi()
        {
            if (_territoryPane == null) return;
            var view = _regionsFeed.View("regions");
            var lines = new List<string>();
            foreach (var region in TacSimFeedWords.Rows(view.Data))
            {
                var holders = new List<string>();
                foreach (var hold in region["control"].AsArray() ?? new List<JsonNode>())
                {
                    var against = (hold["contested_by"].AsArray() ?? new List<JsonNode>()).ConvertAll(c => TacSimFeedWords.Of(c, "faction_name"));
                    string contest = !hold.ContainsKey("contested_by") ? $" [Contested: {TacSimFeedWords.Unknown}]"
                        : against.Count > 0 ? $" <color=#FFAA55><b>[CONTESTED: {string.Join(", ", against)}]</b></color>" : string.Empty;
                    holders.Add($"{TacSimFeedWords.Of(hold, "faction_name")} ({TacSimFeedWords.Of(hold, "kind")} since {TacSimFeedWords.Of(hold, "since_date_text")}){contest}");
                }
                string held = !region["control"].IsArray ? TacSimFeedWords.Unknown
                    : holders.Count == 0 ? "<color=#889EB2>Unclaimed</color>" : string.Join("; ", holders);
                lines.Add($"<b>{TacSimFeedWords.Of(region, "name")}</b> — {held}");
                var at = region["footprint"];
                if (!region.ContainsKey("footprint")) lines.Add($"   Map: {TacSimFeedWords.Unknown}");
                else if (at.IsObject)
                    lines.Add($"   <color=#88AABB>{TacSimFeedWords.Of(at, "kind")} {TacSimFeedWords.Of(at, "name")}, {Meters(at, "width_m")} m × {Meters(at, "height_m")} m at ({Meters(at, "x_m")}, {Meters(at, "y_m")})</color>");
            }
            string note = TacSimFeedWords.ListLine(view, "No territory is mapped.");
            if (note != null) lines.Add($"<i>{MushProtocol.EscapeUnityRichText(note)}</i>");
            _territoryPane.Say(string.Join("\n", lines));
        }

        private static string Meters(JsonNode place, string key) =>
            place[key].IsNumber ? place.Double(key).ToString("0", CultureInfo.InvariantCulture) : TacSimFeedWords.Unknown;

        private void RefreshOperationUi()
        {
            var snap = _worldAffairs.Snapshot;

            // Isidis Operation Card + Tank Farm Progress Bar + 1-click Operation Work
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

        }

        /// <summary>A charge that repeats is taken from the account by itself, so nobody pays it here.</summary>
        private static bool IsFine(JsonNode debt) =>
            debt.Str("role") == "debtor" && debt.Bool("is_personal", true) && !debt.Bool("repeats") && (debt.Str("cause") == "fine" || debt.Str("cause") == "charge");

        /// <summary>
        /// What the player owes for an offense. The record above names each fine by its number. The server calls a port's fine
        /// a charge, like a transit duty and what a rig lease costs, so those have a button here as well.
        /// </summary>
        private void RefreshFinesUi()
        {
            if (_fineRows == null) return;
            var view = _finesFeed.View("obligations");
            var fines = TacSimFeedWords.Rows(view.Data).FindAll(IsFine);
            for (int i = 0; i < fines.Count; i++)
            {
                var debt = fines[i];
                var slot = FineRow(i);
                slot.Cause = debt.Str("cause").ToUpperInvariant();
                slot.Debt = $"#{TacSimFeedWords.Of(debt, "id")} ({TacSimFeedWords.Of(debt, "amount_text")})";
                slot.Command = TacSimComplianceAndTicketsState.BuildPayFineCommand(debt.Str("id"));
                slot.Gate = PortGateButton.From(debt, "can_pay");
                // Nobody pays what they were not told (Q-53-7).
                if (!debt.ContainsKey("amount_text")) slot.Gate = slot.Gate.Off("The server did not say how much it is.");
                slot.Button.interactable = slot.Gate.Interactable;
                slot.Label.text = FineLabel(slot, false);
                _twice.Redrawn(slot.Command, slot.Debt, waits => slot.Label.text = FineLabel(slot, waits));
                slot.Button.gameObject.SetActive(slot.Gate.Offered);
            }
            for (int i = fines.Count; i < _fineRowPool.Count; i++) _fineRowPool[i].Button.gameObject.SetActive(false);
            string note = view.Notice;
            if (note == null && !view.Data["rows"].IsArray) note = TacSimFeedWords.UnknownList;
            if (note == null && view.Data.Bool("truncated")) note = "The game did not send every debt, so there can be more.";
            // The record names the fines of an organization too, for those who fly its ships.
            if (note == null) note = (fines.Count == 0 ? "You owe no fine and no charge. " : string.Empty) + "What an organization owes is in the treasury.";
            ShowListLine(_finesEmptyText, note);
        }

        private void RefreshEndUserUi()
        {
            var snap = _compliance.Snapshot;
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

        }

        private const string NoTicketPicked = "Select a support ticket on the left to inspect its comment trail.";

        private static string TicketStatus(JsonNode ticket)
        {
            string status = TacSimFeedWords.Of(ticket, "status");
            return status == TacSimFeedWords.Unknown ? status : TacSimFeedWords.Capital(status.Replace('_', ' '));
        }

        /// <summary>The server takes no comment on such a ticket. Without a status nobody knows, and the server says it.</summary>
        private static bool IsClosed(JsonNode ticket) => ticket.Str("status") == "resolved" || ticket.Str("status") == "denied";

        private void RefreshTicketsUi()
        {
            if (_ticketRows == null) return;
            var view = _ticketsFeed.View("tickets");
            _sentRequest.Settle(view);
            _requestBtn.interactable = !_sentRequest.IsOut(view);
            var rows = TacSimFeedWords.Rows(view.Data);
            for (int i = 0; i < rows.Count; i++)
            {
                var t = rows[i];
                var slot = TicketRow(i);
                slot.TicketId = t.Long("id");
                slot.Label.text = $"<b>#{TacSimFeedWords.Of(t, "id")}</b> [{TacSimFeedWords.Of(t, "queue")}] <color=#66EECC>{TicketStatus(t)}</color> · {TacSimFeedWords.Of(t, "title")}";
                slot.Background.color = slot.TicketId == _selectedTicket ? new Color(0.18f, 0.38f, 0.50f, 0.98f) : new Color(0.07f, 0.14f, 0.22f, 0.94f);
                slot.Root.SetActive(true);
            }
            for (int i = rows.Count; i < _ticketRowPool.Count; i++) _ticketRowPool[i].Root.SetActive(false);
            ShowListLine(_ticketsEmptyText, TacSimFeedWords.ListLine(view, "You have opened no ticket, and none is assigned to you."));

            var thread = _threadFeed.View("tickets");
            var ticket = _selectedTicket != 0 && thread.Data != null ? thread.Data["rows"][0] : JsonNode.Null;
            _sentReply.Settle(thread);
            _ticketReplyBtn.interactable = ticket.IsObject && !IsClosed(ticket) && !_sentReply.IsOut(thread);
            if (!_threadPane.Reads) _threadPane.Say(_selectedTicket == 0 ? NoTicketPicked : ThreadWords(thread, ticket, _selectedTicket));
        }

        /// <summary>
        /// The thread as it was written: what was asked, and then the replies. The server sends the newest reply first,
        /// because a cut takes the oldest ones.
        /// </summary>
        private static string ThreadWords(PortSectionView view, JsonNode ticket, long asked)
        {
            var lines = new List<string>();
            if (view.Notice != null) lines.Add($"<i>{MushProtocol.EscapeUnityRichText(view.Notice)}</i>");
            if (view.Data != null && ticket.IsNull) lines.Add($"You have no ticket #{asked}.");
            if (ticket.IsNull) return string.Join("\n", lines);

            lines.Add($"<color=#66EECC><b>TICKET #{TacSimFeedWords.Of(ticket, "id")} [{TacSimFeedWords.Of(ticket, "queue")}]</b></color> — <b>{TacSimFeedWords.Of(ticket, "title")}</b>");
            lines.Add($"Status: <b>{TicketStatus(ticket)}</b> · Opener: {TacSimFeedWords.Of(ticket, "opener_name")} · Assignee: {TacSimFeedWords.Of(ticket, "assignee_name", "(none)")}");
            long now = view.Frame.Long("now_utc");
            lines.Add($"Opened: {TacSimFeedWords.Ago(ticket["opened_utc"], now)} ago · Updated: {TacSimFeedWords.Ago(ticket["updated_utc"], now)} ago");
            var tags = Words(ticket["tags"]);
            if (tags.Count > 0) lines.Add($"Tags: {string.Join(", ", tags)}");
            var comments = ticket["comments"]["rows"].AsArray();
            if (comments == null) lines.Add($"<i>Comments: {TacSimFeedWords.Unknown}</i>");
            else if (comments.Count == 0) lines.Add("<i>No comments.</i>");
            else
            {
                string Said(JsonNode c, int row) =>
                    $"{CommentPlace(ticket["comments"], row)}. <b>{TacSimFeedWords.Of(c, "who_name")}</b> ({TacSimFeedWords.Ago(c["at_utc"], now)} ago): {TacSimFeedWords.Of(c, "text")}";
                lines.Add(Said(comments[0], 0));
                string cut = TacSimFeedWords.CutLine(ticket["comments"]);
                if (cut != null) lines.Add($"<i>{cut}</i>");
                for (int i = comments.Count - 1; i > 0; i--) lines.Add(Said(comments[i], i));
            }
            if (IsClosed(ticket)) lines.Add("<i>This ticket is closed and takes no reply. File a new request if you need more.</i>");
            return string.Join("\n", lines);
        }

        private void CheckLocalTurnTransition()
        {
            if (_scene == null || _scene.IsOver || !IsLocalPlayersTurn) return;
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
            bool show = _scene != null && !_scene.IsOver && !_bannerHiddenByStageOrPreset;
            if (_sceneBannerRoot.activeSelf != show)
                _sceneBannerRoot.SetActive(show);
        }

        private void RefreshSceneUi()
        {
            RefreshSceneBannerVisibility();

            var view = _sceneFeed.View(PortFeedStore.WholeFrame);
            string notice = view.Notice;
            // Without an answer nobody knows whether the player is in a scene. The answer to that is `null`.
            bool known = view.State == PortSectionState.NotHere;
            if (_scene == null)
            {
                if (_sceneTitleText != null) _sceneTitleText.text = known ? "YOU ARE NOT IN A SCENE" : "RP SCENE";
                if (_sceneMetaText != null)
                    _sceneMetaText.text = known
                        ? "Click START TIMESTOP to freeze the room into a structured turn-based scene."
                        : MushProtocol.EscapeUnityRichText(notice);
                _sceneRosterPane?.Clear();
                OfferSceneActs(drives: false, leaves: false);
                return;
            }

            string title = string.IsNullOrEmpty(_scene.Title) ? $"Scene #{_scene.Id}" : _scene.Title;
            string safeTitle = MushProtocol.EscapeUnityRichText(title);
            string safeStatus = MushProtocol.EscapeUnityRichText((_scene.Status ?? "active").ToUpperInvariant());
            string actorName = _scene.CurrentActor != null && !string.IsNullOrEmpty(_scene.CurrentActor.Name)
                ? MushProtocol.EscapeUnityRichText(_scene.CurrentActor.Name)
                : _scene.UnnamedActor;
            bool over = _scene.IsOver;
            bool myTurn = IsLocalPlayersTurn && !over;
            // The room shows its scene to everybody who looks. Nobody tells those who are not in it how it goes on.
            bool outside = known && !_scene.HasFullKeyframe;
            string round = _scene.Round < 0 ? TacSimFeedWords.Unknown : _scene.Round.ToString();
            string turn = _scene.Turn < 0 ? TacSimFeedWords.Unknown : (_scene.Turn + 1).ToString();

            if (_sceneBannerText != null)
            {
                string turnBadge = outside ? "<color=#99BBCC>when you last looked</color>"
                    : myTurn ? "<color=#55FF99><b>YOUR TURN!</b></color>"
                    : $"TURN: <color=#88DDFF><b>{actorName}</b></color>";
                _sceneBannerText.text = $"<color=#FFCC55>[SCENE #{_scene.Id}]</color> <b>{safeTitle}</b> · R{round} [{safeStatus}] · {turnBadge}";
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
                string whose = over ? string.Empty : $" · Turn <b>{turn}</b> · Current Actor: <b>{actorName}</b>{(myTurn ? " <color=#55FF99>[YOU]</color>" : "")}";
                _sceneMetaText.text =
                    $"Round <b>{round}</b>{whose} · Facilitator: <b>{fac}</b> · Anchor: <b>{anc}</b>";
            }

            if (_sceneRosterPane != null)
            {
                var lines = new List<string>();
                if (notice != null && !known) lines.Add($"<i>{MushProtocol.EscapeUnityRichText(notice)}</i>");
                lines.Add(outside
                    ? "You are not in the scene of this room. The room showed it when you last looked, and it can be over by now."
                    : "<color=#66EECC><b>TURN ORDER PARTICIPANTS</b></color>");
                if (_scene.Participants.Count == 0 && !outside)
                {
                    lines.Add(_scene.HasFullKeyframe
                        ? "  No participants."
                        : $"  Current Turn: <b>{actorName}</b> (click REFRESH SCENE for full turn roster)");
                }
                else
                {
                    for (int i = 0; i < _scene.Participants.Count; i++)
                    {
                        var p = _scene.Participants[i];
                        bool isCur = !over && _scene.CurrentActor != null && string.Equals(p.Id, _scene.CurrentActor.Id, StringComparison.OrdinalIgnoreCase);
                        bool isMe = !string.IsNullOrEmpty(_localCharId) && string.Equals(p.Id, _localCharId, StringComparison.OrdinalIgnoreCase);
                        string marker = isCur ? "<color=#55FF99>>> </color>" : "   ";
                        string youTag = isMe ? " <color=#FFEE66>[YOU]</color>" : string.Empty;
                        lines.Add($"{marker}{i + 1}. <b>{MushProtocol.EscapeUnityRichText(p.Name)}</b>{youTag}{(isCur ? "  <color=#55FF99>[ACTIVE TURN]</color>" : "")}");
                    }
                }
                if (_scene.Observers.Count > 0)
                {
                    var watching = _scene.Observers.ConvertAll(o => MushProtocol.EscapeUnityRichText(o.Name));
                    lines.Add($"\n<color=#99BBCC><b>OBSERVERS:</b> {string.Join(", ", watching)}</color>");
                }
                lines.AddRange(_scene.Notes);
                _sceneRosterPane.Say(string.Join("\n", lines));
            }

            bool paused = string.Equals(_scene.Status, "paused", StringComparison.OrdinalIgnoreCase);
            // The feed has the scene for its members and for staff in its room. It has no gate, so the server answers whether
            // they can drive it. Nobody leaves a scene that they are not in, and the facilitator ends it.
            bool goes = !over && !outside;
            bool IsMe(MushObjRef who) => string.Equals(who?.Id, _localCharId, StringComparison.OrdinalIgnoreCase);
            OfferSceneActs(goes, goes && !IsMe(_scene.Facilitator) && (_scene.Participants.Exists(IsMe) || _scene.Observers.Exists(IsMe)));
            if (_pauseResumeLabel != null) _pauseResumeLabel.text = paused ? "RESUME" : "PAUSE";
        }

        /// <summary>Which buttons of the scene are on. One can be started only while none goes on.</summary>
        private void OfferSceneActs(bool drives, bool leaves)
        {
            if (_startBtn == null) return;
            _startBtn.interactable = !drives;
            foreach (var act in new[] { _nextTurnBtn, _pauseResumeBtn, _rewindBtn, _endBtn }) act.interactable = drives;
            _leaveBtn.interactable = leaves;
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

            var view = ContactsView;
            var contacts = view.Data != null ? view.Data["rows"].AsArray() ?? new List<JsonNode>() : new List<JsonNode>();
            if (_contactsHeaderText != null)
            {
                string count = view.Data == null ? string.Empty : $": {contacts.Count}";
                _contactsHeaderText.text = $"SIGNAL PROPAGATION CONTACTS{count}  (CLICK ROW TO INSPECT)";
            }
            if (_contactRows == null) return;

            for (int i = 0; i < contacts.Count; i++)
            {
                var c = contacts[i];
                var slot = ContactRow(i);
                slot.ContactId = c.Str("id", string.Empty);
                slot.Label.text =
                    $"<b>{TacSimFeedWords.Of(c, "id")}</b>  [g{TacSimFeedWords.Of(c, "gen")}.r{TacSimFeedWords.Of(c, "rev")}]  " +
                    $"<color={(c.Str("state") == "held" ? "#55FF99" : "#99BBCC")}><b>{TacSimFeedWords.Of(c, "state").ToUpperInvariant()}</b></color>  " +
                    $"AGE: {TacSimFeedWords.Of(c, "age")}  |  BAND: {TacSimFeedWords.Of(c, "band")}  |  SRC: {TacSimFeedWords.Of(c, "source")}";
                slot.Background.color = slot.ContactId == _selectedContactId
                    ? new Color(0.18f, 0.36f, 0.48f, 0.96f)
                    : new Color(0.08f, 0.14f, 0.22f, 0.92f);
                slot.Root.SetActive(true);
            }
            for (int i = contacts.Count; i < _contactRowPool.Count; i++) _contactRowPool[i].Root.SetActive(false);
            string line = view.Notice;
            if (line == null && !view.Data["rows"].IsArray) line = TacSimFeedWords.UnknownList;
            if (line == null) line = TacSimFeedWords.CutLine(view.Data) ?? (contacts.Count == 0 ? "You hold no contacts." : null);
            ShowListLine(_contactsEmptyText, line);

            var picked = contacts.Find(c => c.Str("id") == _selectedContactId);
            _reportRow.SetActive(true);
            _reportBtn.interactable = picked != null;
            if (picked != null)
                _contactDetailText.text =
                    $"<color=#66EECC><b>CONTACT {TacSimFeedWords.Of(picked, "id")}</b></color> — <b>{TacSimFeedWords.Of(picked, "state").ToUpperInvariant()}</b>\n" +
                    $"Generation {TacSimFeedWords.Of(picked, "gen")} · Revision {TacSimFeedWords.Of(picked, "rev")} · Age {TacSimFeedWords.Of(picked, "age")}\n" +
                    $"Band: {TacSimFeedWords.Of(picked, "band")} · Source: {TacSimFeedWords.Of(picked, "source")}";
            else
                _contactDetailText.text = _selectedContactId.Length > 0 && view.Data != null ? "No such contact." : NoContactPicked;
        }

        private const string NoContactPicked = "Select a contact row above to inspect its full light-delay sensor provenance.";

        private PortSectionView ContactsView => _contactsFeed.View(PortFeedStore.WholeFrame);

        private void RefreshArenaSignalIntelUi()
        {
            var st = _arena != null ? _arena.State : null;
            if (st == null) return;
            if (_reportRow != null) _reportRow.SetActive(false);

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
            int shown = _contactRows != null ? _arenaSortedContacts.Count : 0;
            for (int i = 0; i < shown; i++)
            {
                var c = _arenaSortedContacts[i];
                var slot = ContactRow(i);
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
