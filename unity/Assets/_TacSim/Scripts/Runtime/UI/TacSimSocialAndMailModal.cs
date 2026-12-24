using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    public enum SocialModalTab
    {
        OnlineWho = 0,
        Mail = 1,
        Channels = 2,
        PartySquad = 3,
        LogAndLaw = 4,
        QuartersRelay = 5,
        TravelWatch = 6,
        SeatsOrders = 7
    }

    public sealed class MailFolderSummary
    {
        public string Name = "inbox";
        public int Count;
        public int Unread;
    }

    public sealed class MailInboxEntry
    {
        public int Index;
        public long Id;
        public string FromName = string.Empty;
        public string Subject = string.Empty;
        public string Status = "read"; // "urgent" | "unread" | "read"
        public string Delivery = string.Empty;
    }

    public sealed class ComsysChannelInfo
    {
        public string Name = string.Empty;
        public string Alias = string.Empty;
        public string Title = string.Empty;
        public bool Gagged;
        public bool IsIc;
        public bool Logged;
        public int UnreadCount;
        public ulong LastSeq;
        public bool BacklogLoaded;
        public string ColorHex = string.Empty;
        public readonly List<string> RecentLines = new List<string>();
    }

    /// <summary>
    /// Live MMORPG `[O]` Social, Online Pilots (`WHO`), IC Mail (`@mail` / `mail.list`),
    /// and Comsys Channels (`comsys` / `channel_backlog` / `clist` / `addcom`) window.
    /// Zero offline fake entries: every list is driven directly by authoritative `mushd` frames.
    /// </summary>
    public sealed class TacSimSocialAndMailModal : MonoBehaviour
    {
        public event Action<string> OnCommandRequested;
        public event Action<string> OnPrefillChatRequested;
        public event Action OnRefreshWhoRequested;
        public event Action<string> OnRefreshMailRequested;
        public event Action OnRefreshComsysRequested;
        public event Action<string> OnChannelBacklogRequested;
        public event Action<int> OnUnreadMailCountChanged;

        private const int MaxWhoRows = 14;
        private const int MaxMailRows = 10;
        private const int MaxChannelRows = 10;
        private const int MaxRouteRows = 4;
        private const int MaxCheckpointRows = 3;
        private const int MaxSeatRows = 4;
        private const float AutoRefreshCooldownSeconds = 2.5f;
        private readonly float[] _lastAutoRefreshAt = { -100f, -100f, -100f, -100f, -100f, -100f, -100f, -100f };

        private sealed class PooledRouteRow
        {
            public GameObject Root;
            public Text Label;
            public Button DepartBtn;
            public string BoundPlace;
            public string BoundMode;
            public bool BoundStranded;
        }

        private sealed class PooledCheckpointRow
        {
            public GameObject Root;
            public Text Label;
            public Button WatchBtn;
            public string BoundCheckpoint;
        }

        private sealed class PooledSeatRow
        {
            public GameObject Root;
            public Text Label;
            public Button PrimaryBtn;
            public Text PrimaryBtnLabel;
            public Button DeclineBtn;
            public string BoundOpId;
            public string BoundSeatId;
            public bool BoundTaken;
        }

        private sealed class PooledEnvelopeRow
        {
            public GameObject Root;
            public Text Label;
            public Button AckBtn;
            public string BoundEnvelopeId;
        }

        private sealed class PooledWhoRow
        {
            public GameObject Root;
            public Text Label;
            public Button InviteBtn;
            public Button PageBtn;
            public Button MailBtn;
            public string BoundName;
        }

        private sealed class PooledLawRow
        {
            public GameObject Root;
            public Text Label;
            public Button ReportBtn;
            public Text ReportBtnLabel;
            public string Command;
            /// <summary>What the report does. Plain text.</summary>
            public string Names;
        }

        private sealed class PooledNoteRow
        {
            public GameObject Root;
            public Text Label;
            public Button EditBtn;
            public Button DeleteBtn;
            public Text DeleteBtnLabel;
            public string Category;
            public string Words;
        }

        private sealed class PooledMailRow
        {
            public GameObject Root;
            public Image Bg;
            public Text Label;
            public Button ReadBtn;
            public Button DeleteBtn;
            public long BoundId;
        }

        private sealed class PooledChannelRow
        {
            public GameObject Root;
            public Image Bg;
            public Text Label;
            public Button SelectBtn;
            public Button GagBtn;
            public Text GagBtnLabel;
            public string BoundName;
            public string BoundAlias;
            public bool BoundGagged;
        }

        // What the window asks the feeds for. Each part is open while it is on the screen.
        private readonly PortFeedPane _relaysFeed = new PortFeedPane("port.network", "relays");
        private readonly PortFeedPane _ordersFeed = new PortFeedPane("port.network", "envelopes");
        private readonly PortFeedPane _salesFeed = new PortFeedPane("port.network", "law_receipts");
        private readonly PortFeedPane _notesFeed = new PortFeedPane("port.operations", "notes");
        private readonly PortFeedPane _partyFeed = new PortFeedPane(TacSimSquadFeeds.PartyFeed, "parties", "invitations");
        private readonly PortFeedPane _billetsFeed = new PortFeedPane(TacSimSquadFeeds.OperationsFeed, "stations");
        private MushWsClient _ws;

        private Font _font;
        private GameObject _modalRoot;
        /// <summary>What the server answers to a press in a desk of this window, a refusal too.</summary>
        private TacSimReadingPane _answerPane;
        private Text _headerText;
        private readonly List<Image> _tabImages = new List<Image>();
        private readonly GameObject[] _tabBodies = new GameObject[8];

        // Tab 0: WHO
        private Text _whoSummaryText;
        private readonly List<PooledWhoRow> _whoPool = new List<PooledWhoRow>(MaxWhoRows);
        private readonly List<MushWhoEntry> _whoEntries = new List<MushWhoEntry>();

        // Tab 1: Mail
        private Text _mailFolderStatusText;
        private Text _mailReaderText;
        private InputField _mailToInput;
        private InputField _mailSubjInput;
        private InputField _mailBodyInput;
        private readonly List<PooledMailRow> _mailPool = new List<PooledMailRow>(MaxMailRows);
        private readonly List<MailFolderSummary> _mailFolders = new List<MailFolderSummary>();
        private readonly List<MailInboxEntry> _mailEntries = new List<MailInboxEntry>();
        private readonly List<string> _mailReaderLines = new List<string>();
        private string _activeMailFolder = "inbox";
        private string _mailQuotaLabel = string.Empty;
        private float _mailCaptureUntilUnscaled;

        // Tab 2: Channels
        private Text _channelTranscriptText;
        private Text _activeChanHeaderText;
        private InputField _chanSpeakInput;
        private InputField _chanJoinAliasInput;
        private InputField _chanJoinNameInput;
        private readonly List<PooledChannelRow> _chanPool = new List<PooledChannelRow>(MaxChannelRows);
        private readonly List<ComsysChannelInfo> _channels = new List<ComsysChannelInfo>();
        private string _selectedChannelName = string.Empty;

        // Tab 3 & 4: Party/Squad, Black Box, Law Receipts & Captain's Notes
        private string _activeHullId = string.Empty;
        private InputField _partyCreateInput;
        private InputField _partyInviteInput;
        private InputField _partyRoleWhoInput;
        private InputField _partyRoleLabelInput;
        private Button _partyCreateBtn;
        private TacSimActRows _partyRows;
        /// <summary>The server can refuse a name, and somebody who is not found.</summary>
        private readonly TacSimSentWords _sentParty = new TacSimSentWords(TacSimSquadFeeds.CreatedParties);
        private readonly TacSimSentWords _sentInvite = new TacSimSentWords(TacSimSquadFeeds.InvitedPeople);
        private readonly TacSimSentWords _sentRole = new TacSimSentWords(TacSimSquadFeeds.GivenRoles, nameTheirRow: true);
        /// <summary>The answers whose invitations were reckoned, and when the next of them runs out.</summary>
        private (JsonNode Parties, JsonNode Invitations) _partyTimesOf;
        private float _askPartyAt = float.MaxValue;

        private TacSimReadingPane _blackBoxPane;
        private Text _lawEmptyText;
        private GameObject _lawPreviewBanner;
        private Text _lawPreviewText;
        private RectTransform _lawRows;
        private readonly List<PooledLawRow> _lawPool = new List<PooledLawRow>();
        /// <summary>The place where the player stands.</summary>
        private string _roomId;
        private InputField _noteCatInput;
        private InputField _noteBodyInput;
        private Button _noteSaveBtn;
        /// <summary>The server can refuse a note that is too long, or one more than it keeps.</summary>
        private readonly TacSimSentWords _sentNote = new TacSimSentWords((words, notes) => TacSimFeedWords.Rows(notes)
            .FindAll(n => $"{n.Str("category")}={n.Str("text")}" == words).ConvertAll(n => n.Str("category")), nameTheirRow: true);
        private Text _notesEmptyText;
        private RectTransform _noteRows;
        private readonly List<PooledNoteRow> _notePool = new List<PooledNoteRow>();

        // Tab 5: Wave Q Quarters, Control Billets & Corridor Relay Network
        private readonly TacSimQuartersAndRelayState _quartersRelay = new TacSimQuartersAndRelayState();
        private Text _homeSummaryText;
        private InputField _homeGuestInput;
        private Button _homeLeaveBtn;
        private Button _homePickBtn;
        private Text _homePickBtnLabel;
        private Button _homeGuestAddBtn;
        private Button _homeGuestRemoveBtn;
        private string _selectedTenancyId = string.Empty;
        private TacSimActRows _billetRows;
        private TacSimReadingPane _relayPane;
        private TacSimReadingPane _relayReceiptsPane;

        // Tab 6 & 7: Wave S Atlas Travel/Stakeout, Proxy Seats & Standing Orders
        private readonly TacSimTravelSeatsOrdersState _travelSeatsOrders = new TacSimTravelSeatsOrdersState();
        private Text _travelStatusText;
        private Button _travelCancelBtn;
        private Text _routesEmptyText;
        private readonly List<PooledRouteRow> _routePool = new List<PooledRouteRow>(MaxRouteRows);
        private Text _watchStatusText;
        private Button _watchEndBtn;
        private Text _checkpointsEmptyText;
        private readonly List<PooledCheckpointRow> _checkpointPool = new List<PooledCheckpointRow>(MaxCheckpointRows);
        private InputField _interceptTargetInput;
        private Text _interceptStatusText;
        private Text _activeSeatBannerText;
        private Button _leaveSeatBtn;
        private Text _seatsEmptyText;
        private readonly List<PooledSeatRow> _seatPool = new List<PooledSeatRow>(MaxSeatRows);
        private TacSimReadingPane _standingOrdersPane;
        private InputField _orderRecipientInput;
        private InputField _orderBodyInput;
        /// <summary>The recipient is typed by hand, so a refusal is likely.</summary>
        private readonly TacSimSentWords _sentOrder = new TacSimSentWords((words, envelopes) => TacSimFeedWords.Rows(envelopes)
            .FindAll(e => e.Str("direction") == "outgoing" && e.Str("player_text") == words).ConvertAll(e => e.Str("id")));
        private Button _orderBtn;
        private Text _envelopesEmptyText;
        private RectTransform _envelopeRows;
        private readonly List<PooledEnvelopeRow> _envelopePool = new List<PooledEnvelopeRow>();

        // Wave U: Lunar Relay Foundry (+relaypair), Mobile Relay Fleet (+relayfleet) & Operation Muster (+muster)
        private readonly TacSimRelayFoundryAndMusterState _relayFoundryMuster = new TacSimRelayFoundryAndMusterState();
        private InputField _musterOpInput;
        private Text _musterSummaryText;
        private Button _musterLockBtn;

        public bool IsOpen => _modalRoot != null && _modalRoot.activeSelf;
        public SocialModalTab ActiveTab { get; private set; } = SocialModalTab.OnlineWho;
        public int UnreadMailCount { get; private set; }
        public int OnlinePilotCount => _whoEntries.Count;
        public int MailEntryCount => _mailEntries.Count;
        public int ChannelCount => _channels.Count;
        public string ActiveMailFolder => _activeMailFolder;
        public string SelectedChannelName => _selectedChannelName;
        public QuartersAndRelaySnapshot QuartersRelayState => _quartersRelay.Snapshot;
        public TravelSeatsOrdersSnapshot TravelSeatsOrdersState => _travelSeatsOrders.Snapshot;
        public RelayFoundryAndMusterSnapshot RelayFoundryMusterState => _relayFoundryMuster.Snapshot;
        public string MusterSnapshot => _musterSummaryText != null ? _musterSummaryText.text : string.Empty;
        public bool CheckMusterForTests(string opId)
        {
            string cmd = TacSimRelayFoundryAndMusterState.BuildMusterCommand(opId, lockRoster: false);
            if (string.IsNullOrEmpty(cmd)) return false;
            OnCommandRequested?.Invoke(cmd);
            return true;
        }
        public int VisibleRouteRowCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _routePool.Count; i++)
                    if (_routePool[i].Root != null && _routePool[i].Root.activeSelf) n++;
                return n;
            }
        }
        public int VisibleCheckpointRowCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _checkpointPool.Count; i++)
                    if (_checkpointPool[i].Root != null && _checkpointPool[i].Root.activeSelf) n++;
                return n;
            }
        }
        public int VisibleSeatRowCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _seatPool.Count; i++)
                    if (_seatPool[i].Root != null && _seatPool[i].Root.activeSelf) n++;
                return n;
            }
        }
        public int VisibleEnvelopeRowCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _envelopePool.Count; i++)
                    if (_envelopePool[i].Root != null && _envelopePool[i].Root.activeSelf) n++;
                return n;
            }
        }
        /// <summary>Review T-15: All row action test helpers invoke the live pooled Button `.onClick` handlers.</summary>
        public bool ClickRouteDepartForTests(int index)
        {
            if (index < 0 || index >= _routePool.Count || _routePool[index].Root == null || !_routePool[index].Root.activeSelf)
                return false;
            var btn = _routePool[index].DepartBtn;
            if (btn == null || !btn.gameObject.activeSelf || !btn.interactable) return false;
            btn.onClick.Invoke();
            return true;
        }
        public bool ClickCheckpointWatchForTests(int index)
        {
            if (index < 0 || index >= _checkpointPool.Count || _checkpointPool[index].Root == null || !_checkpointPool[index].Root.activeSelf)
                return false;
            var btn = _checkpointPool[index].WatchBtn;
            if (btn == null || !btn.gameObject.activeSelf || !btn.interactable) return false;
            btn.onClick.Invoke();
            return true;
        }
        public bool ClickSeatPrimaryForTests(int index)
        {
            if (index < 0 || index >= _seatPool.Count || _seatPool[index].Root == null || !_seatPool[index].Root.activeSelf)
                return false;
            var btn = _seatPool[index].PrimaryBtn;
            if (btn == null || !btn.gameObject.activeSelf || !btn.interactable) return false;
            btn.onClick.Invoke();
            return true;
        }
        public bool ClickEnvelopeAckForTests(int index)
        {
            if (index < 0 || index >= _envelopePool.Count || _envelopePool[index].Root == null || !_envelopePool[index].Root.activeSelf)
                return false;
            var btn = _envelopePool[index].AckBtn;
            if (btn == null || !btn.gameObject.activeSelf || !btn.interactable) return false;
            btn.onClick.Invoke();
            return true;
        }
        public string HomeSummarySnapshot => _homeSummaryText != null ? _homeSummaryText.text : string.Empty;
        public string RelayBoardSnapshot => _relayPane.Shown;
        public string AnswerSnapshot => _answerPane.Shown;
        public string StandingOrdersSnapshot => _standingOrdersPane.Shown;
        public string EnvelopeRowSnapshot(int index) => _envelopePool[index].Label.text;
        public Button EnvelopeAckButtonForTests(int index) => _envelopePool[index].AckBtn;
        public void IssueOrderForTests(string recipient, string words)
        {
            _orderRecipientInput.text = recipient;
            _orderBodyInput.text = words;
            SubmitIssueOrder();
        }
        public bool TriggerHomeLeaveClickForTests()
        {
            HandleHomeLeaveClicked();
            return true;
        }
        internal TacSimActRows PartyRowsForTests => _partyRows;
        internal TacSimActRows BilletRowsForTests => _billetRows;
        public string BlackBoxSnapshot => _blackBoxPane.Shown;
        public string RelayReceiptsSnapshot => _relayReceiptsPane.Shown;
        /// <summary>What the next press of a report sends, and "" while none waits.</summary>
        public string LawPreviewSnapshot => _lawPreviewBanner.activeSelf ? _lawPreviewText.text : string.Empty;
        public string LawRowSnapshot(int index) => _lawPool[index].Label.text;
        public Button LawReportButtonForTests(int index) => _lawPool[index].ReportBtn;
        public string NoteRowSnapshot(int index) => _notePool[index].Label.text;

        public int VisibleLawReceiptCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _lawPool.Count; i++)
                    if (_lawPool[i].Root != null && _lawPool[i].Root.activeSelf) n++;
                return n;
            }
        }

        public int VisibleNoteRowCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _notePool.Count; i++)
                    if (_notePool[i].Root != null && _notePool[i].Root.activeSelf) n++;
                return n;
            }
        }

        public bool ClickWhoInviteForTests(int index)
        {
            if (index < 0 || index >= _whoPool.Count || _whoPool[index].Root == null || !_whoPool[index].Root.activeSelf)
                return false;
            var btn = _whoPool[index].InviteBtn;
            if (btn == null || !btn.gameObject.activeSelf || !btn.interactable) return false;
            btn.onClick.Invoke();
            return true;
        }

        public void SetActiveHullId(string hullId)
        {
            _activeHullId = hullId ?? string.Empty;
        }

        /// <summary>A sale is reported at its own port, and no hint says that the player came to it.</summary>
        public void ApplyRoom(string roomId)
        {
            if (roomId == _roomId) return;
            _roomId = roomId;
            _salesFeed.Refresh();
            // Nor that they came to another console.
            _billetsFeed.Refresh();
        }

        public static string FormatDurationShort(int seconds)
        {
            if (seconds < 60) return $"{Mathf.Max(0, seconds)}s";
            if (seconds < 3600) return $"{seconds / 60}m";
            int hrs = seconds / 3600;
            int mins = (seconds % 3600) / 60;
            return $"{hrs}h{mins:00}m";
        }

        public static bool TryBuildQuickMailCommand(string rawTo, string rawSubject, string rawBody, out string command, out string error)
        {
            command = null;
            error = null;
            string to = MushProtocol.StripControlChars(rawTo ?? string.Empty).Trim();
            string subj = MushProtocol.StripControlChars(rawSubject ?? string.Empty).Trim();
            string body = MushProtocol.StripControlChars(rawBody ?? string.Empty).Trim();

            if (string.IsNullOrEmpty(to) || to.IndexOf('=') >= 0)
            {
                error = "Enter a valid recipient name without '='.";
                return false;
            }
            if (string.IsNullOrEmpty(subj) || subj.IndexOf('/') >= 0)
            {
                error = "Enter a subject without '/'.";
                return false;
            }
            if (string.IsNullOrEmpty(body))
            {
                error = "Enter a message body.";
                return false;
            }
            command = $"@mail/quick {to}={subj}/{body}";
            return true;
        }

        /// <summary>The connection that the feeds come over.</summary>
        public void BindFeeds(MushWsClient ws)
        {
            if (_ws != null) _ws.PortFeeds.OnViewsChanged -= HandleViewsChanged;
            _ws = ws;
            _ws.PortFeeds.OnViewsChanged += HandleViewsChanged;
            ShowFeeds();
        }

        private void HandleViewsChanged()
        {
            if (!IsOpen) return;
            RefreshRelayUi();
            RefreshOrdersUi();
            RefreshSalesUi();
            RefreshNotesUi();
            RefreshPartyUi();
            RefreshBilletsUi();
        }

        /// <summary>
        /// A hint comes a minute after an invitation has run out, so the window asks once by itself when the time passes.
        /// </summary>
        internal void Update()
        {
            if (!_partyFeed.IsShown || Time.unscaledTime < _askPartyAt) return;
            _askPartyAt = float.MaxValue;
            _partyFeed.Refresh();
        }

        /// <summary>Opens the parts of the tab that is on the screen, which asks for them, and closes the others.</summary>
        private void ShowFeeds()
        {
            _relaysFeed.Close();
            _ordersFeed.Close();
            _salesFeed.Close();
            _notesFeed.Close();
            _partyFeed.Close();
            _billetsFeed.Close();
            if (!IsOpen) return;
            if (ActiveTab == SocialModalTab.PartySquad) _partyFeed.Show(_ws?.PortFeeds);
            else if (ActiveTab == SocialModalTab.QuartersRelay)
            {
                _relaysFeed.Show(_ws?.PortFeeds);
                _billetsFeed.Show(_ws?.PortFeeds);
            }
            else if (ActiveTab == SocialModalTab.SeatsOrders)
            {
                var all = JsonNode.NewObject();
                all["include_terminal_envelopes"] = JsonNode.FromBool(true);
                _ordersFeed.Show(_ws?.PortFeeds, all);
            }
            else if (ActiveTab == SocialModalTab.LogAndLaw)
            {
                _salesFeed.Show(_ws?.PortFeeds);
                _notesFeed.Show(_ws?.PortFeeds);
            }
        }

        public void BuildModal(Transform parent, Font sharedFont)
        {
            _font = sharedFont != null ? sharedFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _tabImages.Clear();
            _whoPool.Clear();
            _mailPool.Clear();
            _chanPool.Clear();
            _lawPool.Clear();
            _notePool.Clear();
            _routePool.Clear();
            _checkpointPool.Clear();
            _seatPool.Clear();
            _envelopePool.Clear();

            _modalRoot = CreatePanel(
                parent,
                "SocialMailCommsModal",
                new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f),
                new Vector2(-470f, -349f),
                new Vector2(470f, 305f),
                new Color(0.03f, 0.06f, 0.11f, 0.985f));

            CreatePanel(_modalRoot.transform, "TopAccent", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -3f), Vector2.zero, new Color(0.32f, 0.92f, 0.78f, 0.95f));

            _headerText = CreateText(_modalRoot.transform, "SOCIAL, MAIL, CHANNELS, SQUAD & CAPTAIN'S LOG [O]", 17, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.45f, 0.94f, 0.88f));
            SetRect(_headerText.rectTransform, new Vector2(0f, 1f), new Vector2(0.80f, 1f), new Vector2(18f, -42f), new Vector2(0f, -8f));

            var closeBtn = CreateButton(_modalRoot.transform, "CLOSE [ESC]", new Color(0.46f, 0.16f, 0.18f), () => SetOpen(false));
            SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-118f, -40f), new Vector2(-14f, -10f));

            // Tabs
            var tabStrip = CreatePanel(_modalRoot.transform, "SocialTabs", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(16f, -80f), new Vector2(-16f, -46f), Color.clear);
            var hlg = tabStrip.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 6f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;

            string[] labels = { "PILOTS", "MAIL", "CHANNELS", "PARTY", "LOG/LAW", "QUARTERS", "TRAVEL", "ORDERS" };
            for (int i = 0; i < labels.Length; i++)
            {
                var tab = (SocialModalTab)i;
                var tb = CreateButton(tabStrip.transform, labels[i], new Color(0.11f, 0.22f, 0.34f), () => SelectTab(tab, autoRefresh: true));
                _tabImages.Add(tb.GetComponent<Image>());
            }

            BuildWhoTab(_modalRoot.transform);
            BuildMailTab(_modalRoot.transform);
            BuildChannelsTab(_modalRoot.transform);
            BuildPartySquadTab(_modalRoot.transform);
            BuildLogAndLawTab(_modalRoot.transform);
            BuildQuartersAndRelayTab(_modalRoot.transform);
            BuildTravelWatchTab(_modalRoot.transform);
            BuildSeatsOrdersTab(_modalRoot.transform);

            _answerPane = CreateReadingPane(_modalRoot.transform, "AnswerPane", Vector2.zero, new Vector2(1f, 0f), new Vector2(16f, 10f), new Vector2(-16f, 52f), "What the game answers to an order shows here.");

            SelectTab(SocialModalTab.OnlineWho, autoRefresh: false);
            _modalRoot.SetActive(false);
        }

        private void BuildWhoTab(Transform parent)
        {
            var body = CreatePanel(parent, "TabOnlineWho", Vector2.zero, Vector2.one, new Vector2(16f, 58f), new Vector2(-16f, -88f), new Color(0.04f, 0.08f, 0.13f, 0.88f));
            _tabBodies[0] = body;

            _whoSummaryText = CreateText(body.transform, "0 pilots online — click REFRESH WHO to poll live roster.", 13, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.75f, 0.90f, 0.98f));
            SetRect(_whoSummaryText.rectTransform, new Vector2(0f, 1f), new Vector2(0.76f, 1f), new Vector2(12f, -34f), new Vector2(0f, -6f));

            var refBtn = CreateButton(body.transform, "REFRESH WHO", new Color(0.14f, 0.42f, 0.52f), () => OnRefreshWhoRequested?.Invoke());
            SetRect(refBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-132f, -34f), new Vector2(-12f, -6f));

            var listArea = CreatePanel(body.transform, "WhoListArea", Vector2.zero, Vector2.one, new Vector2(12f, 10f), new Vector2(-12f, -40f), new Color(0.02f, 0.05f, 0.09f, 0.90f));
            var vlg = listArea.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 4f;
            vlg.padding = new RectOffset(6, 6, 6, 6);
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            for (int i = 0; i < MaxWhoRows; i++)
            {
                var rowGo = CreatePanel(listArea.transform, $"WhoRow_{i}", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, new Vector2(0f, 29f), new Color(0.06f, 0.12f, 0.19f, 0.92f));
                rowGo.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 29f);
                var lbl = CreateText(rowGo.transform, string.Empty, 12, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.90f, 0.96f, 1f));
                lbl.supportRichText = true;
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-222f, 0f));

                var row = new PooledWhoRow { Root = rowGo, Label = lbl };
                row.InviteBtn = CreateButton(rowGo.transform, "INVITE", new Color(0.16f, 0.44f, 0.38f), () =>
                {
                    string cmd = TacSimSquadAndLogCommands.BuildPartyInviteCommand(row.BoundName);
                    if (!string.IsNullOrEmpty(cmd)) OnCommandRequested?.Invoke(cmd);
                });
                SetRect(row.InviteBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-214f, 3f), new Vector2(-148f, -3f));

                row.PageBtn = CreateButton(rowGo.transform, "PAGE", new Color(0.16f, 0.42f, 0.50f), () =>
                {
                    if (string.IsNullOrEmpty(row.BoundName)) return;
                    SetOpen(false);
                    OnPrefillChatRequested?.Invoke($"page {row.BoundName}=");
                });
                SetRect(row.PageBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-144f, 3f), new Vector2(-78f, -3f));

                row.MailBtn = CreateButton(rowGo.transform, "MAIL", new Color(0.20f, 0.46f, 0.36f), () =>
                {
                    if (string.IsNullOrEmpty(row.BoundName)) return;
                    SelectTab(SocialModalTab.Mail, autoRefresh: true);
                    if (_mailToInput != null)
                        _mailToInput.text = row.BoundName;
                });
                SetRect(row.MailBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-72f, 3f), new Vector2(-6f, -3f));

                rowGo.SetActive(false);
                _whoPool.Add(row);
            }
        }

        private void BuildMailTab(Transform parent)
        {
            var body = CreatePanel(parent, "TabMail", Vector2.zero, Vector2.one, new Vector2(16f, 58f), new Vector2(-16f, -88f), new Color(0.04f, 0.08f, 0.13f, 0.88f));
            _tabBodies[1] = body;

            // Folder bar
            var fBar = CreatePanel(body.transform, "MailFolderBar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -36f), new Vector2(-12f, -6f), Color.clear);
            var fHlg = fBar.AddComponent<HorizontalLayoutGroup>();
            fHlg.spacing = 6f;
            fHlg.childControlWidth = true;
            fHlg.childControlHeight = true;
            fHlg.childForceExpandWidth = true;

            CreateButton(fBar.transform, "INBOX", new Color(0.14f, 0.38f, 0.50f), () => SwitchMailFolder("inbox"));
            CreateButton(fBar.transform, "SENT", new Color(0.14f, 0.28f, 0.40f), () => SwitchMailFolder("sent"));
            CreateButton(fBar.transform, "ARCHIVE", new Color(0.14f, 0.28f, 0.40f), () => SwitchMailFolder("archive"));
            CreateButton(fBar.transform, "REFRESH", new Color(0.16f, 0.46f, 0.38f), () => OnRefreshMailRequested?.Invoke(_activeMailFolder));
            CreateButton(fBar.transform, "PURGE TRASH", new Color(0.46f, 0.20f, 0.22f), () =>
            {
                OnCommandRequested?.Invoke("@mail/purge");
                OnRefreshMailRequested?.Invoke(_activeMailFolder);
            });

            _mailFolderStatusText = CreateText(body.transform, "Folder: INBOX — All mail travels in character.", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.74f, 0.88f, 0.96f));
            SetRect(_mailFolderStatusText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(14f, -60f), new Vector2(-14f, -38f));

            // Left: Inbox list (top-left)
            var listBox = CreatePanel(body.transform, "MailListBox", new Vector2(0f, 0.32f), new Vector2(0.55f, 1f), new Vector2(12f, 4f), new Vector2(-6f, -64f), new Color(0.02f, 0.05f, 0.09f, 0.92f));
            var vlg = listBox.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 3f;
            vlg.padding = new RectOffset(5, 5, 5, 5);
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            for (int i = 0; i < MaxMailRows; i++)
            {
                var rowGo = CreatePanel(listBox.transform, $"MailRow_{i}", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, new Vector2(0f, 26f), new Color(0.06f, 0.12f, 0.18f, 0.92f));
                rowGo.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 26f);
                var lbl = CreateText(rowGo.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                lbl.supportRichText = true;
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 0f), new Vector2(-104f, 0f));

                var row = new PooledMailRow { Root = rowGo, Bg = rowGo.GetComponent<Image>(), Label = lbl };
                row.ReadBtn = CreateButton(rowGo.transform, "READ", new Color(0.16f, 0.44f, 0.56f), () =>
                {
                    if (row.BoundId <= 0) return;
                    _mailReaderLines.Clear();
                    _mailCaptureUntilUnscaled = Time.unscaledTime + 4.0f;
                    OnCommandRequested?.Invoke($"@mail id:{row.BoundId}");
                    OnRefreshMailRequested?.Invoke(_activeMailFolder);
                });
                SetRect(row.ReadBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-98f, 2f), new Vector2(-50f, -2f));

                row.DeleteBtn = CreateButton(rowGo.transform, "DEL", new Color(0.44f, 0.18f, 0.20f), () =>
                {
                    if (row.BoundId <= 0) return;
                    OnCommandRequested?.Invoke($"@mail/delete id:{row.BoundId}");
                    OnRefreshMailRequested?.Invoke(_activeMailFolder);
                });
                SetRect(row.DeleteBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-46f, 2f), new Vector2(-4f, -2f));

                rowGo.SetActive(false);
                _mailPool.Add(row);
            }

            // Right: Message Reader pane
            var readBox = CreatePanel(body.transform, "MailReaderBox", new Vector2(0.55f, 0.32f), new Vector2(1f, 1f), new Vector2(6f, 4f), new Vector2(-12f, -64f), new Color(0.02f, 0.05f, 0.09f, 0.92f));
            _mailReaderText = CreateText(readBox.transform, "<color=#88AAC8>Select a message and click READ to inspect IC mail contents.</color>", 12, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.88f, 0.94f, 0.98f));
            _mailReaderText.supportRichText = true;
            _mailReaderText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _mailReaderText.verticalOverflow = VerticalWrapMode.Truncate;
            SetRect(_mailReaderText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 8f), new Vector2(-10f, -8f));

            // Bottom: One-Shot Quick Mail Composer (@mail/quick)
            var compBox = CreatePanel(body.transform, "MailComposeBox", new Vector2(0f, 0f), new Vector2(1f, 0.31f), new Vector2(12f, 10f), new Vector2(-12f, -4f), new Color(0.05f, 0.10f, 0.16f, 0.95f));
            var cHdr = CreateText(compBox.transform, "QUICK IC MAIL DISPATCH (@mail/quick)", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.85f, 0.45f));
            SetRect(cHdr.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -22f), new Vector2(-10f, -2f));

            _mailToInput = CreateInputField(compBox.transform, "Recipient pilot...", new Vector2(0f, 1f), new Vector2(0.32f, 1f), new Vector2(10f, -54f), new Vector2(-4f, -24f));
            _mailSubjInput = CreateInputField(compBox.transform, "Subject (no '/')...", new Vector2(0.32f, 1f), new Vector2(1f, 1f), new Vector2(4f, -54f), new Vector2(-10f, -24f));
            _mailBodyInput = CreateInputField(compBox.transform, "Message body...", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(10f, 10f), new Vector2(-132f, -60f));

            var sendBtn = CreateButton(compBox.transform, "SEND IC MAIL", new Color(0.14f, 0.50f, 0.38f), SubmitQuickMail);
            SetRect(sendBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-124f, 10f), new Vector2(-10f, -60f));
        }

        private void BuildChannelsTab(Transform parent)
        {
            var body = CreatePanel(parent, "TabChannels", Vector2.zero, Vector2.one, new Vector2(16f, 58f), new Vector2(-16f, -88f), new Color(0.04f, 0.08f, 0.13f, 0.88f));
            _tabBodies[2] = body;

            // Left: Joined Channels list + Join bar
            var leftPane = CreatePanel(body.transform, "ChannelListPane", new Vector2(0f, 0f), new Vector2(0.38f, 1f), new Vector2(12f, 10f), new Vector2(-6f, -10f), new Color(0.02f, 0.05f, 0.09f, 0.92f));
            var cTop = CreatePanel(leftPane.transform, "ChanTopActs", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(6f, -34f), new Vector2(-6f, -6f), Color.clear);
            var ctHlg = cTop.AddComponent<HorizontalLayoutGroup>();
            ctHlg.spacing = 5f;
            ctHlg.childControlWidth = true;
            ctHlg.childControlHeight = true;
            ctHlg.childForceExpandWidth = true;
            CreateButton(cTop.transform, "REFRESH", new Color(0.14f, 0.40f, 0.52f), () => OnRefreshComsysRequested?.Invoke());
            CreateButton(cTop.transform, "LIST ALL (clist)", new Color(0.18f, 0.34f, 0.48f), () => OnCommandRequested?.Invoke("clist"));

            var listArea = CreatePanel(leftPane.transform, "JoinedChanRows", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(4f, 68f), new Vector2(-4f, -38f), Color.clear);
            var vlg = listArea.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 4f;
            vlg.padding = new RectOffset(4, 4, 4, 4);
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            for (int i = 0; i < MaxChannelRows; i++)
            {
                var rowGo = CreatePanel(listArea.transform, $"ChanRow_{i}", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, new Vector2(0f, 28f), new Color(0.07f, 0.13f, 0.20f, 0.92f));
                rowGo.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 28f);
                var img = rowGo.GetComponent<Image>();
                img.raycastTarget = true;
                var selBtn = rowGo.AddComponent<Button>();
                selBtn.targetGraphic = img;

                var lbl = CreateText(rowGo.transform, string.Empty, 11, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                lbl.supportRichText = true;
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 0f), new Vector2(-62f, 0f));

                var row = new PooledChannelRow { Root = rowGo, Bg = img, Label = lbl, SelectBtn = selBtn };
                selBtn.onClick.AddListener(() => SelectChannel(row.BoundName));

                row.GagBtn = CreateButton(rowGo.transform, "GAG", new Color(0.32f, 0.24f, 0.14f), () =>
                {
                    if (string.IsNullOrEmpty(row.BoundAlias)) return;
                    OnCommandRequested?.Invoke(row.BoundGagged ? $"@channel/ungag {row.BoundAlias}" : $"@channel/gag {row.BoundAlias}");
                    OnRefreshComsysRequested?.Invoke();
                });
                SetRect(row.GagBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-58f, 3f), new Vector2(-4f, -3f));
                row.GagBtnLabel = row.GagBtn.GetComponentInChildren<Text>();

                rowGo.SetActive(false);
                _chanPool.Add(row);
            }

            // Bottom of left pane: Join channel (`addcom <alias>=<channel>`)
            _chanJoinAliasInput = CreateInputField(leftPane.transform, "alias", new Vector2(0f, 0f), new Vector2(0.34f, 0f), new Vector2(6f, 36f), new Vector2(-2f, 62f));
            _chanJoinNameInput = CreateInputField(leftPane.transform, "channel name...", new Vector2(0.34f, 0f), new Vector2(1f, 0f), new Vector2(2f, 36f), new Vector2(-6f, 62f));
            var joinBtn = CreateButton(leftPane.transform, "JOIN CHANNEL (addcom)", new Color(0.16f, 0.44f, 0.38f), SubmitJoinChannel);
            SetRect(joinBtn.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(6f, 6f), new Vector2(-6f, 32f));

            // Right: Selected Channel Transcript & Speak Bar
            var rightPane = CreatePanel(body.transform, "ChannelTranscriptPane", new Vector2(0.38f, 0f), new Vector2(1f, 1f), new Vector2(6f, 10f), new Vector2(-12f, -10f), new Color(0.02f, 0.05f, 0.09f, 0.92f));
            _activeChanHeaderText = CreateText(rightPane.transform, "Select a channel on the left to read & speak.", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.50f, 0.92f, 1f));
            SetRect(_activeChanHeaderText.rectTransform, new Vector2(0f, 1f), new Vector2(0.62f, 1f), new Vector2(10f, -32f), new Vector2(0f, -4f));

            var recallChanBtn = CreateButton(rightPane.transform, "RECALL", new Color(0.14f, 0.42f, 0.46f), () =>
            {
                if (!string.IsNullOrEmpty(_selectedChannelName))
                    OnChannelBacklogRequested?.Invoke(_selectedChannelName);
            });
            SetRect(recallChanBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-174f, -30f), new Vector2(-96f, -6f));

            var whoChanBtn = CreateButton(rightPane.transform, "MEMBERS", new Color(0.16f, 0.36f, 0.50f), () =>
            {
                if (!string.IsNullOrEmpty(_selectedChannelName))
                    OnCommandRequested?.Invoke($"@channel/who {_selectedChannelName}");
            });
            SetRect(whoChanBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-92f, -30f), new Vector2(-8f, -6f));

            _channelTranscriptText = CreateText(rightPane.transform, "<color=#88AAC8>Live channel traffic appears here as messages arrive.</color>", 12, FontStyle.Normal, TextAnchor.LowerLeft, new Color(0.88f, 0.94f, 0.98f));
            _channelTranscriptText.supportRichText = true;
            _channelTranscriptText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _channelTranscriptText.verticalOverflow = VerticalWrapMode.Truncate;
            SetRect(_channelTranscriptText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 44f), new Vector2(-10f, -36f));

            _chanSpeakInput = CreateInputField(rightPane.transform, "Transmit on selected channel...", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(8f, 8f), new Vector2(-88f, 38f));
            _chanSpeakInput.onSubmit.AddListener(_ => SubmitChannelMessage());
            var sendChanBtn = CreateButton(rightPane.transform, "SEND", new Color(0.14f, 0.46f, 0.54f), SubmitChannelMessage);
            SetRect(sendChanBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-82f, 8f), new Vector2(-8f, 38f));
        }

        private void BuildPartySquadTab(Transform parent)
        {
            var body = CreatePanel(parent, "TabPartySquad", Vector2.zero, Vector2.one, new Vector2(16f, 58f), new Vector2(-16f, -88f), new Color(0.04f, 0.08f, 0.13f, 0.88f));
            _tabBodies[3] = body;

            // Top bar: Form Party + Refresh
            _partyCreateInput = CreateInputField(body.transform, "New party / convoy name (e.g. Stickney Escort)...", new Vector2(0f, 1f), new Vector2(0.68f, 1f), new Vector2(10f, -38f), new Vector2(-4f, -8f));
            _partyCreateBtn = CreateButton(body.transform, "FORM PARTY", new Color(0.14f, 0.48f, 0.38f), SubmitCreateParty);
            SetRect(_partyCreateBtn.GetComponent<RectTransform>(), new Vector2(0.69f, 1f), new Vector2(0.84f, 1f), new Vector2(2f, -38f), new Vector2(-2f, -8f));
            var refBtn = CreateButton(body.transform, "REFRESH", new Color(0.14f, 0.36f, 0.48f), _partyFeed.Refresh);
            SetRect(refBtn.GetComponent<RectTransform>(), new Vector2(0.85f, 1f), new Vector2(1f, 1f), new Vector2(2f, -38f), new Vector2(-10f, -8f));

            // Middle: Pending Invitations + Active Parties
            var listPane = CreatePanel(body.transform, "PartyListPane", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(10f, 86f), new Vector2(-10f, -44f), new Color(0.02f, 0.05f, 0.09f, 0.90f));
            _partyRows = CreateActRows(listPane, 110, command => Act(command, _partyFeed), () => _partyFeed.View("parties"));

            // Bottom bar: Invite Pilot & Assign Role, in the party that is the target
            var ctrlBar = CreatePanel(body.transform, "PartyControlBar", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(10f, 8f), new Vector2(-10f, 80f), new Color(0.05f, 0.10f, 0.16f, 0.94f));
            _partyInviteInput = CreateInputField(ctrlBar.transform, "Pilot name to invite...", new Vector2(0f, 0.52f), new Vector2(0.78f, 1f), new Vector2(8f, 3f), new Vector2(-4f, -4f));
            _partyInviteBtn = CreateButton(ctrlBar.transform, "INVITE", new Color(0.14f, 0.48f, 0.38f), SubmitInvitePilot);
            SetRect(_partyInviteBtn.GetComponent<RectTransform>(), new Vector2(0.79f, 0.52f), new Vector2(1f, 1f), new Vector2(2f, 3f), new Vector2(-8f, -4f));

            _partyRoleWhoInput = CreateInputField(ctrlBar.transform, "Member name...", new Vector2(0f, 0f), new Vector2(0.38f, 0.48f), new Vector2(8f, 4f), new Vector2(-4f, -3f));
            _partyRoleLabelInput = CreateInputField(ctrlBar.transform, "Role label (blank clears)...", new Vector2(0.39f, 0f), new Vector2(0.78f, 0.48f), new Vector2(2f, 4f), new Vector2(-4f, -3f));
            _partyRoleBtn = CreateButton(ctrlBar.transform, "SET ROLE", new Color(0.16f, 0.38f, 0.50f), SubmitAssignRole);
            SetRect(_partyRoleBtn.GetComponent<RectTransform>(), new Vector2(0.79f, 0f), new Vector2(1f, 0.48f), new Vector2(2f, 4f), new Vector2(-8f, -3f));
        }

        private void BuildLogAndLawTab(Transform parent)
        {
            var body = CreatePanel(parent, "TabLogAndLaw", Vector2.zero, Vector2.one, new Vector2(16f, 58f), new Vector2(-16f, -88f), new Color(0.04f, 0.08f, 0.13f, 0.88f));
            _tabBodies[4] = body;

            // Top-left: Hull Black Box Flight Recorder
            var boxPane = CreatePanel(body.transform, "BlackBoxPane", new Vector2(0f, 0.48f), new Vector2(0.50f, 1f), new Vector2(8f, 4f), new Vector2(-4f, -8f), new Color(0.02f, 0.05f, 0.09f, 0.92f));
            var boxTitle = CreateText(boxPane.transform, "HULL BLACK BOX FLIGHT RECORDER", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.48f, 0.90f, 0.96f));
            SetRect(boxTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.68f, 1f), new Vector2(8f, -26f), new Vector2(-4f, -4f));
            var boxBtn = CreateButton(boxPane.transform, "READ BOX", new Color(0.14f, 0.44f, 0.48f), ReadBlackBox);
            SetRect(boxBtn.GetComponent<RectTransform>(), new Vector2(0.70f, 1f), new Vector2(1f, 1f), new Vector2(2f, -26f), new Vector2(-6f, -4f));
            _blackBoxPane = CreateReadingPane(boxPane.transform, "BlackBoxReading", Vector2.zero, Vector2.one, new Vector2(4f, 6f), new Vector2(-4f, -30f), "Press READ BOX to read the sealed flight recorder of your hull.");

            // Top-right: Customs & Law Receipts
            var lawPane = CreatePanel(body.transform, "LawPane", new Vector2(0.51f, 0.48f), new Vector2(1f, 1f), new Vector2(4f, 4f), new Vector2(-8f, -8f), new Color(0.02f, 0.05f, 0.09f, 0.92f));
            var lawTitle = CreateText(lawPane.transform, "CUSTOMS & RESTRICTED-GOODS RECEIPTS", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.96f, 0.78f, 0.44f));
            SetRect(lawTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.76f, 1f), new Vector2(8f, -26f), new Vector2(-4f, -4f));
            var lawRefBtn = CreateButton(lawPane.transform, "REFRESH", new Color(0.16f, 0.36f, 0.48f), _salesFeed.Refresh);
            SetRect(lawRefBtn.GetComponent<RectTransform>(), new Vector2(0.77f, 1f), new Vector2(1f, 1f), new Vector2(2f, -26f), new Vector2(-6f, -4f));

            var lawList = CreatePanel(lawPane.transform, "LawList", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(6f, 42f), new Vector2(-6f, -30f), Color.clear);
            _lawRows = TacSimReadingPane.AddColumn(lawList, 4f, rowsHaveOwnHeight: true);
            _lawEmptyText = CreateText(_lawRows, "Loading...", 11, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.62f, 0.74f, 0.84f));
            _lawEmptyText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _lawEmptyText.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 26f);

            _lawPreviewBanner = CreatePanel(lawPane.transform, "LawPreviewBanner", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(6f, 4f), new Vector2(-6f, 38f), new Color(0.36f, 0.12f, 0.16f, 0.96f));
            _lawPreviewText = CreateText(_lawPreviewBanner.transform, string.Empty, 10, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(1f, 0.90f, 0.90f));
            _lawPreviewText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_lawPreviewText.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 2f), new Vector2(-6f, -2f));
            _lawPreviewBanner.SetActive(false);

            // Bottom: Captain's Character Notes
            var notesPane = CreatePanel(body.transform, "NotesPane", new Vector2(0f, 0f), new Vector2(1f, 0.46f), new Vector2(8f, 8f), new Vector2(-8f, -4f), new Color(0.02f, 0.05f, 0.09f, 0.92f));
            var notesTitle = CreateText(notesPane.transform, "CAPTAIN'S CHARACTER NOTES", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.48f, 0.92f, 0.82f));
            SetRect(notesTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.80f, 1f), new Vector2(8f, -24f), new Vector2(-4f, -4f));
            var notesRefBtn = CreateButton(notesPane.transform, "REFRESH", new Color(0.16f, 0.36f, 0.48f), _notesFeed.Refresh);
            SetRect(notesRefBtn.GetComponent<RectTransform>(), new Vector2(0.84f, 1f), new Vector2(1f, 1f), new Vector2(2f, -24f), new Vector2(-6f, -4f));

            var notesList = CreatePanel(notesPane.transform, "NotesList", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(6f, 40f), new Vector2(-6f, -28f), Color.clear);
            _noteRows = TacSimReadingPane.AddColumn(notesList, 4f, rowsHaveOwnHeight: true);
            _notesEmptyText = CreateText(_noteRows, "Loading...", 11, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.62f, 0.74f, 0.84f));
            _notesEmptyText.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 26f);

            _noteCatInput = CreateInputField(notesPane.transform, "Category (e.g. route)", new Vector2(0f, 0f), new Vector2(0.24f, 0f), new Vector2(8f, 6f), new Vector2(-4f, 34f));
            _noteBodyInput = CreateInputField(notesPane.transform, "Write a personal operational note...", new Vector2(0.25f, 0f), new Vector2(0.84f, 0f), new Vector2(2f, 6f), new Vector2(-4f, 34f));
            _noteSaveBtn = CreateButton(notesPane.transform, "SAVE NOTE", new Color(0.14f, 0.48f, 0.38f), SubmitSaveNote);
            SetRect(_noteSaveBtn.GetComponent<RectTransform>(), new Vector2(0.85f, 0f), new Vector2(1f, 0f), new Vector2(2f, 6f), new Vector2(-8f, 34f));
        }

        private void BuildQuartersAndRelayTab(Transform parent)
        {
            var body = CreatePanel(parent, "TabQuartersRelay", Vector2.zero, Vector2.one, new Vector2(16f, 58f), new Vector2(-16f, -88f), new Color(0.04f, 0.08f, 0.13f, 0.88f));
            _tabBodies[5] = body;

            // Top-left: Quarters & Guest Access (+home / +guest)
            var homePane = CreatePanel(body.transform, "QuartersPane", new Vector2(0f, 0.48f), new Vector2(0.50f, 1f), new Vector2(8f, 4f), new Vector2(-4f, -8f), new Color(0.02f, 0.05f, 0.09f, 0.92f));
            var homeTitle = CreateText(homePane.transform, "QUARTERS & GUEST ACCESS", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.48f, 0.92f, 0.84f));
            SetRect(homeTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.68f, 1f), new Vector2(8f, -24f), new Vector2(-4f, -4f));
            var homeRefBtn = CreateButton(homePane.transform, "REFRESH", new Color(0.14f, 0.38f, 0.48f), RequestHomeRefresh);
            SetRect(homeRefBtn.GetComponent<RectTransform>(), new Vector2(0.70f, 1f), new Vector2(1f, 1f), new Vector2(2f, -24f), new Vector2(-6f, -4f));

            _homeSummaryText = CreateText(homePane.transform, "Click REFRESH to inspect your residence tenancy and guest list.", 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.93f, 0.98f));
            _homeSummaryText.supportRichText = true;
            _homeSummaryText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_homeSummaryText.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 72f), new Vector2(-8f, -28f));

            _homeGuestInput = CreateInputField(homePane.transform, "Guest name...", new Vector2(0f, 0f), new Vector2(0.58f, 0f), new Vector2(6f, 6f), new Vector2(-2f, 34f));
            _homeGuestAddBtn = CreateButton(homePane.transform, "ADD", new Color(0.14f, 0.48f, 0.38f), () => SubmitGuestChange(add: true));
            SetRect(_homeGuestAddBtn.GetComponent<RectTransform>(), new Vector2(0.59f, 0f), new Vector2(0.77f, 0f), new Vector2(2f, 6f), new Vector2(-2f, 34f));
            _homeGuestRemoveBtn = CreateButton(homePane.transform, "REMOVE", new Color(0.38f, 0.28f, 0.16f), () => SubmitGuestChange(add: false));
            SetRect(_homeGuestRemoveBtn.GetComponent<RectTransform>(), new Vector2(0.78f, 0f), new Vector2(1f, 0f), new Vector2(2f, 6f), new Vector2(-6f, 34f));
            _homePickBtn = CreateButton(homePane.transform, "NO HOME", new Color(0.14f, 0.38f, 0.48f), PickNextTenancy);
            _homePickBtnLabel = _homePickBtn.GetComponentInChildren<Text>();
            SetRect(_homePickBtn.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0.42f, 0f), new Vector2(6f, 38f), new Vector2(-2f, 66f));
            _homeLeaveBtn = CreateButton(homePane.transform, "MOVE OUT", new Color(0.50f, 0.18f, 0.20f), HandleHomeLeaveClicked);
            SetRect(_homeLeaveBtn.GetComponent<RectTransform>(), new Vector2(0.43f, 0f), new Vector2(1f, 0f), new Vector2(2f, 38f), new Vector2(-6f, 66f));

            // Top-right: Control Billets & Foreground Focus (+stations / +focus)
            var bilPane = CreatePanel(body.transform, "BilletsPane", new Vector2(0.51f, 0.48f), new Vector2(1f, 1f), new Vector2(4f, 4f), new Vector2(-8f, -8f), new Color(0.02f, 0.05f, 0.09f, 0.92f));
            var bilTitle = CreateText(bilPane.transform, "CONTROL BILLETS & FOCUS", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.55f, 0.88f, 0.98f));
            SetRect(bilTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.72f, 1f), new Vector2(8f, -24f), new Vector2(-4f, -4f));
            var bilRefBtn = CreateButton(bilPane.transform, "REFRESH", new Color(0.14f, 0.38f, 0.48f), _billetsFeed.Refresh);
            SetRect(bilRefBtn.GetComponent<RectTransform>(), new Vector2(0.74f, 1f), new Vector2(1f, 1f), new Vector2(2f, -24f), new Vector2(-6f, -4f));

            var bilList = CreatePanel(bilPane.transform, "BilletsList", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(6f, 6f), new Vector2(-6f, -28f), Color.clear);
            _billetRows = CreateActRows(bilList, 60, command => Act(command, _billetsFeed), () => _billetsFeed.View("stations"));

            // Bottom: Corridor Relay Network, and the receipts of arrived traffic (+relay/receipts), which are only read
            var relayPane = CreatePanel(body.transform, "RelayPane", new Vector2(0f, 0f), new Vector2(1f, 0.46f), new Vector2(8f, 8f), new Vector2(-8f, -4f), new Color(0.02f, 0.05f, 0.09f, 0.92f));
            var relayTitle = CreateText(relayPane.transform, "CORRIDOR RELAY BOARD, FOUNDRY & MOBILE FLEET", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.96f, 0.80f, 0.44f));
            SetRect(relayTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.48f, 1f), new Vector2(8f, -24f), new Vector2(-4f, -4f));
            // Review B-188: Refresh only the affected relay subsystem on action buttons instead of bursting all 4 relay queries.
            // The foundry issues its starting blanks once, so the button says so and asks first (53a B-028).
            _relayStockIssueBtn = CreateButton(relayPane.transform, "ISSUE STOCK", new Color(0.20f, 0.34f, 0.46f), () =>
            {
                string issue = TacSimRelayFoundryAndMusterState.BuildRelayPairStockCommand();
                if (!_twice.Press(issue, string.Empty, _relayStockIssueBtn, "ISSUE STOCK", "CONFIRM")) return;
                OnCommandRequested?.Invoke(issue);
                OnCommandRequested?.Invoke("+relaypair");
            });
            SetRect(_relayStockIssueBtn.GetComponent<RectTransform>(), new Vector2(0.49f, 1f), new Vector2(0.61f, 1f), new Vector2(2f, -24f), new Vector2(-2f, -4f));
            // It pledges six payments of 10,000cr from the Fleet treasury, so the button names the sum and asks first.
            Button fundBtn = null;
            fundBtn = CreateButton(relayPane.transform, "FUND FLEET", new Color(0.14f, 0.46f, 0.38f), () =>
            {
                string fund = TacSimRelayFoundryAndMusterState.BuildRelayFleetFundCommand();
                if (!_twice.Press(fund, string.Empty, fundBtn, "FUND FLEET", "PAY 60,000cr?")) return;
                OnCommandRequested?.Invoke(fund);
                OnCommandRequested?.Invoke("+relayfleet");
            });
            SetRect(fundBtn.GetComponent<RectTransform>(), new Vector2(0.62f, 1f), new Vector2(0.76f, 1f), new Vector2(2f, -24f), new Vector2(-2f, -4f));
            var consentBtn = CreateButton(relayPane.transform, "CONSENT", new Color(0.52f, 0.36f, 0.14f), () => { OnCommandRequested?.Invoke(TacSimRelayFoundryAndMusterState.BuildRelayFleetConsentCommand()); OnCommandRequested?.Invoke("+relayfleet"); });
            SetRect(consentBtn.GetComponent<RectTransform>(), new Vector2(0.77f, 1f), new Vector2(0.88f, 1f), new Vector2(2f, -24f), new Vector2(-2f, -4f));
            var relayRefBtn = CreateButton(relayPane.transform, "REFRESH", new Color(0.14f, 0.38f, 0.48f), RequestRelayRefresh);
            SetRect(relayRefBtn.GetComponent<RectTransform>(), new Vector2(0.89f, 1f), new Vector2(1f, 1f), new Vector2(2f, -24f), new Vector2(-6f, -4f));

            _relayPane = CreateReadingPane(relayPane.transform, "RelayBoard", Vector2.zero, new Vector2(0.6f, 1f), new Vector2(4f, 6f), new Vector2(-4f, -28f), string.Empty);

            var receiptsBtn = CreateButton(relayPane.transform, "READ RECEIPTS", new Color(0.14f, 0.44f, 0.48f), () => _relayReceiptsPane.Ask("+relay/receipts", OnCommandRequested));
            SetRect(receiptsBtn.GetComponent<RectTransform>(), new Vector2(0.6f, 1f), new Vector2(1f, 1f), new Vector2(2f, -50f), new Vector2(-6f, -28f));
            _relayReceiptsPane = CreateReadingPane(relayPane.transform, "RelayReceiptsReading", new Vector2(0.6f, 0f), Vector2.one, new Vector2(2f, 6f), new Vector2(-6f, -54f), "Press READ RECEIPTS to read what reached you over the relay.");
        }

        private TacSimActRows CreateActRows(GameObject viewport, int across, Action<string> send, Func<PortSectionView> view)
        {
            var rows = TacSimReadingPane.AddColumn(viewport, 4f, rowsHaveOwnHeight: true);
            var line = CreateText(rows, "Loading...", 11, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.62f, 0.74f, 0.84f));
            line.horizontalOverflow = HorizontalWrapMode.Wrap;
            line.rectTransform.sizeDelta = new Vector2(0f, 30f);
            return new TacSimActRows(rows, line, across,
                at => CreatePanel(at, "ActRow", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.07f, 0.14f, 0.22f, 0.94f)),
                at => CreateText(at, string.Empty, 11, FontStyle.Normal, TextAnchor.UpperLeft, Color.white),
                (at, press) => CreateButton(at, string.Empty, new Color(0.14f, 0.38f, 0.48f), press),
                _twice, send, view);
        }

        private TacSimReadingPane CreateReadingPane(Transform parent, string name, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, string intro)
        {
            var viewport = CreatePanel(parent, name, aMin, aMax, oMin, oMax, new Color(0.02f, 0.05f, 0.09f, 0.90f));
            return new TacSimReadingPane(viewport, at => CreateText(at, string.Empty, 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.93f, 0.98f)), intro);
        }

        public void ShowInReadingPanes(string richLine, bool begins)
        {
            _blackBoxPane?.Show(richLine, begins);
            _relayReceiptsPane?.Show(richLine, begins);
            _answerPane?.ShowLast(richLine, begins);
        }

        private void BuildTravelWatchTab(Transform parent)
        {
            var body = CreatePanel(parent, "TabTravelWatch", Vector2.zero, Vector2.one, new Vector2(16f, 58f), new Vector2(-16f, -88f), new Color(0.04f, 0.08f, 0.13f, 0.88f));
            _tabBodies[6] = body;

            // Left: Journey Status & Atlas Routes (+travel, +travel/status, +travel/cancel)
            var routePane = CreatePanel(body.transform, "TravelRoutesPane", new Vector2(0f, 0f), new Vector2(0.51f, 1f), new Vector2(8f, 8f), new Vector2(-4f, -8f), new Color(0.02f, 0.05f, 0.09f, 0.92f));
            var rTitle = CreateText(routePane.transform, "ATLAS TRAVEL & ROUTES", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.48f, 0.92f, 0.84f));
            SetRect(rTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.56f, 1f), new Vector2(8f, -24f), new Vector2(-4f, -4f));
            var rRefBtn = CreateButton(routePane.transform, "REFRESH", new Color(0.14f, 0.38f, 0.48f), RequestTravelRefresh);
            SetRect(rRefBtn.GetComponent<RectTransform>(), new Vector2(0.57f, 1f), new Vector2(0.78f, 1f), new Vector2(2f, -24f), new Vector2(-2f, -4f));
            _travelCancelBtn = CreateButton(routePane.transform, "CANCEL", new Color(0.52f, 0.18f, 0.20f), () =>
            {
                OnCommandRequested?.Invoke(TacSimTravelSeatsOrdersState.BuildTravelCancelCommand());
                RequestTravelRefresh();
            });
            SetRect(_travelCancelBtn.GetComponent<RectTransform>(), new Vector2(0.79f, 1f), new Vector2(1f, 1f), new Vector2(2f, -24f), new Vector2(-6f, -4f));

            _travelStatusText = CreateText(routePane.transform, "Checking journey status...", 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.93f, 0.98f));
            _travelStatusText.supportRichText = true;
            _travelStatusText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_travelStatusText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -72f), new Vector2(-8f, -28f));

            var routeList = CreatePanel(routePane.transform, "RoutesList", Vector2.zero, Vector2.one, new Vector2(6f, 8f), new Vector2(-6f, -76f), Color.clear);
            var rvlg = routeList.AddComponent<VerticalLayoutGroup>();
            rvlg.spacing = 4f; rvlg.childControlWidth = true; rvlg.childControlHeight = false; rvlg.childForceExpandWidth = true; rvlg.childForceExpandHeight = false;

            for (int i = 0; i < MaxRouteRows; i++)
            {
                var slot = new PooledRouteRow();
                var go = CreatePanel(routeList.transform, "RouteRow_" + i, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.07f, 0.14f, 0.22f, 0.94f));
                go.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 36f);
                var lbl = CreateText(go.transform, string.Empty, 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                lbl.supportRichText = true;
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 2f), new Vector2(-82f, -2f));
                slot.DepartBtn = CreateButton(go.transform, "DEPART", new Color(0.14f, 0.48f, 0.38f), () =>
                {
                    string cmd = TacSimTravelSeatsOrdersState.BuildTravelDepartCommand(slot.BoundPlace, slot.BoundStranded ? null : slot.BoundMode);
                    if (!string.IsNullOrEmpty(cmd))
                    {
                        OnCommandRequested?.Invoke(cmd);
                        RequestTravelRefresh();
                    }
                });
                SetRect(slot.DepartBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-78f, 4f), new Vector2(-4f, -4f));
                slot.Root = go;
                slot.Label = lbl;
                go.SetActive(false);
                _routePool.Add(slot);
            }
            _routesEmptyText = CreateText(routeList.transform, "No road routes listed from here.", 11, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.62f, 0.74f, 0.84f));
            _routesEmptyText.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 26f);

            // Right: Checkpoint Watch & Interception (+stakeout, +intercept)
            var watchPane = CreatePanel(body.transform, "WatchInterceptPane", new Vector2(0.52f, 0f), new Vector2(1f, 1f), new Vector2(4f, 8f), new Vector2(-8f, -8f), new Color(0.02f, 0.05f, 0.09f, 0.92f));
            var wTitle = CreateText(watchPane.transform, "CHECKPOINT WATCH & INTERCEPT", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.96f, 0.80f, 0.44f));
            SetRect(wTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.68f, 1f), new Vector2(8f, -24f), new Vector2(-4f, -4f));
            _watchEndBtn = CreateButton(watchPane.transform, "END WATCH", new Color(0.52f, 0.18f, 0.20f), () =>
            {
                OnCommandRequested?.Invoke(TacSimTravelSeatsOrdersState.BuildStakeoutEndCommand());
                RequestTravelRefresh();
            });
            SetRect(_watchEndBtn.GetComponent<RectTransform>(), new Vector2(0.70f, 1f), new Vector2(1f, 1f), new Vector2(2f, -24f), new Vector2(-6f, -4f));

            _watchStatusText = CreateText(watchPane.transform, "No active checkpoint watch.", 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.93f, 0.98f));
            _watchStatusText.supportRichText = true;
            _watchStatusText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_watchStatusText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -58f), new Vector2(-8f, -28f));

            var cpList = CreatePanel(watchPane.transform, "CheckpointsList", Vector2.zero, Vector2.one, new Vector2(6f, 78f), new Vector2(-6f, -62f), Color.clear);
            var cvlg = cpList.AddComponent<VerticalLayoutGroup>();
            cvlg.spacing = 4f; cvlg.childControlWidth = true; cvlg.childControlHeight = false; cvlg.childForceExpandWidth = true; cvlg.childForceExpandHeight = false;

            for (int i = 0; i < MaxCheckpointRows; i++)
            {
                var slot = new PooledCheckpointRow();
                var go = CreatePanel(cpList.transform, "CheckpointRow_" + i, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.07f, 0.14f, 0.22f, 0.94f));
                go.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 34f);
                var lbl = CreateText(go.transform, string.Empty, 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                lbl.supportRichText = true;
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 2f), new Vector2(-78f, -2f));
                slot.WatchBtn = CreateButton(go.transform, "WATCH", new Color(0.56f, 0.38f, 0.12f), () =>
                {
                    string cmd = TacSimTravelSeatsOrdersState.BuildStakeoutStartCommand(slot.BoundCheckpoint);
                    if (!string.IsNullOrEmpty(cmd))
                    {
                        OnCommandRequested?.Invoke(cmd);
                        RequestTravelRefresh();
                    }
                });
                SetRect(slot.WatchBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-74f, 4f), new Vector2(-4f, -4f));
                slot.Root = go;
                slot.Label = lbl;
                go.SetActive(false);
                _checkpointPool.Add(slot);
            }
            _checkpointsEmptyText = CreateText(cpList.transform, "No watchable checkpoints out of here.", 11, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.62f, 0.74f, 0.84f));
            _checkpointsEmptyText.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 26f);

            _interceptStatusText = CreateText(watchPane.transform, "Intercept or hold an arriving traveler or standing vehicle.", 10, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.75f, 0.86f, 0.95f));
            _interceptStatusText.supportRichText = true;
            SetRect(_interceptStatusText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(8f, 40f), new Vector2(-8f, 70f));

            _interceptTargetInput = CreateInputField(watchPane.transform, "Traveler or vehicle...", new Vector2(0f, 0f), new Vector2(0.52f, 0f), new Vector2(6f, 6f), new Vector2(-2f, 34f));
            var intBtn = CreateButton(watchPane.transform, "HOLD", new Color(0.56f, 0.38f, 0.12f), () => SubmitInterceptAction(release: false));
            SetRect(intBtn.GetComponent<RectTransform>(), new Vector2(0.53f, 0f), new Vector2(0.75f, 0f), new Vector2(2f, 6f), new Vector2(-2f, 34f));
            var relBtn = CreateButton(watchPane.transform, "RELEASE", new Color(0.18f, 0.34f, 0.46f), () => SubmitInterceptAction(release: true));
            SetRect(relBtn.GetComponent<RectTransform>(), new Vector2(0.76f, 0f), new Vector2(1f, 0f), new Vector2(2f, 6f), new Vector2(-6f, 34f));
        }

        private void BuildSeatsOrdersTab(Transform parent)
        {
            var body = CreatePanel(parent, "TabSeatsOrders", Vector2.zero, Vector2.one, new Vector2(16f, 58f), new Vector2(-16f, -88f), new Color(0.04f, 0.08f, 0.13f, 0.88f));
            _tabBodies[7] = body;

            // Left: Proxy Seats (+seat/list, +seat/accept, +seat/decline, +seat/activate, +seat/leave)
            var seatPane = CreatePanel(body.transform, "ProxySeatsPane", new Vector2(0f, 0f), new Vector2(0.46f, 1f), new Vector2(8f, 8f), new Vector2(-4f, -8f), new Color(0.02f, 0.05f, 0.09f, 0.92f));
            var sTitle = CreateText(seatPane.transform, "PROXY SEATS & CREW CALL", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.55f, 0.88f, 0.98f));
            SetRect(sTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.62f, 1f), new Vector2(8f, -24f), new Vector2(-4f, -4f));
            var sRefBtn = CreateButton(seatPane.transform, "REFRESH", new Color(0.14f, 0.38f, 0.48f), RequestSeatsRefresh);
            SetRect(sRefBtn.GetComponent<RectTransform>(), new Vector2(0.64f, 1f), new Vector2(1f, 1f), new Vector2(2f, -24f), new Vector2(-6f, -4f));

            _activeSeatBannerText = CreateText(seatPane.transform, "Not currently driving a proxy seat.", 10, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.86f, 0.93f, 0.98f));
            _activeSeatBannerText.supportRichText = true;
            SetRect(_activeSeatBannerText.rectTransform, new Vector2(0f, 1f), new Vector2(0.70f, 1f), new Vector2(8f, -56f), new Vector2(-4f, -28f));
            _leaveSeatBtn = CreateButton(seatPane.transform, "LEAVE SEAT", new Color(0.52f, 0.18f, 0.20f), () =>
            {
                OnCommandRequested?.Invoke(TacSimTravelSeatsOrdersState.BuildSeatLeaveCommand());
                RequestSeatsRefresh();
            });
            SetRect(_leaveSeatBtn.GetComponent<RectTransform>(), new Vector2(0.72f, 1f), new Vector2(1f, 1f), new Vector2(2f, -54f), new Vector2(-6f, -28f));

            var seatList = CreatePanel(seatPane.transform, "SeatsList", Vector2.zero, Vector2.one, new Vector2(6f, 114f), new Vector2(-6f, -60f), Color.clear);
            var svlg = seatList.AddComponent<VerticalLayoutGroup>();
            svlg.spacing = 4f; svlg.childControlWidth = true; svlg.childControlHeight = false; svlg.childForceExpandWidth = true; svlg.childForceExpandHeight = false;

            for (int i = 0; i < MaxSeatRows; i++)
            {
                var slot = new PooledSeatRow();
                var go = CreatePanel(seatList.transform, "SeatRow_" + i, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.07f, 0.14f, 0.22f, 0.94f));
                go.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 36f);
                var lbl = CreateText(go.transform, string.Empty, 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                lbl.supportRichText = true;
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 2f), new Vector2(-132f, -2f));
                slot.PrimaryBtn = CreateButton(go.transform, "ACCEPT", new Color(0.14f, 0.48f, 0.38f), () =>
                {
                    string cmd = slot.BoundTaken
                        ? TacSimTravelSeatsOrdersState.BuildSeatActivateCommand(slot.BoundOpId, slot.BoundSeatId)
                        : TacSimTravelSeatsOrdersState.BuildSeatAcceptCommand(slot.BoundOpId, slot.BoundSeatId);
                    if (!string.IsNullOrEmpty(cmd))
                    {
                        OnCommandRequested?.Invoke(cmd);
                        RequestSeatsRefresh();
                    }
                });
                slot.PrimaryBtnLabel = slot.PrimaryBtn.GetComponentInChildren<Text>();
                SetRect(slot.PrimaryBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-128f, 4f), new Vector2(-66f, -4f));
                slot.DeclineBtn = CreateButton(go.transform, "DECLINE", new Color(0.46f, 0.18f, 0.20f), () =>
                {
                    string cmd = TacSimTravelSeatsOrdersState.BuildSeatDeclineCommand(slot.BoundOpId, slot.BoundSeatId);
                    if (!string.IsNullOrEmpty(cmd))
                    {
                        OnCommandRequested?.Invoke(cmd);
                        RequestSeatsRefresh();
                    }
                });
                SetRect(slot.DeclineBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-62f, 4f), new Vector2(-4f, -4f));
                slot.Root = go;
                slot.Label = lbl;
                go.SetActive(false);
                _seatPool.Add(slot);
            }
            _seatsEmptyText = CreateText(seatList.transform, "No proxy seats offered to you.", 11, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.62f, 0.74f, 0.84f));
            _seatsEmptyText.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 26f);

            // Bottom of Left Pane: Operation Muster & Roster Lock (+muster, +muster/lock)
            _musterSummaryText = CreateText(seatPane.transform, "Enter an operation id (e.g. op12) to inspect muster & vacancies.", 10, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.93f, 0.98f));
            _musterSummaryText.supportRichText = true;
            _musterSummaryText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_musterSummaryText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(8f, 40f), new Vector2(-8f, 110f));

            _musterOpInput = CreateInputField(seatPane.transform, "Op id (op12)...", new Vector2(0f, 0f), new Vector2(0.46f, 0f), new Vector2(6f, 6f), new Vector2(-2f, 34f));
            var musterBtn = CreateButton(seatPane.transform, "MUSTER", new Color(0.14f, 0.44f, 0.50f), SubmitMusterCheck);
            SetRect(musterBtn.GetComponent<RectTransform>(), new Vector2(0.47f, 0f), new Vector2(0.73f, 0f), new Vector2(2f, 6f), new Vector2(-2f, 34f));
            _musterOpInput.onValueChanged.AddListener(_ => RefreshMusterLockButton());
            _musterLockBtn = CreateButton(seatPane.transform, "LOCK", new Color(0.50f, 0.18f, 0.20f), HandleMusterLockClicked);
            SetRect(_musterLockBtn.GetComponent<RectTransform>(), new Vector2(0.74f, 0f), new Vector2(1f, 0f), new Vector2(2f, 6f), new Vector2(-6f, 34f));

            // Right: Standing Orders & Command Envelopes (+orders, +orders/ack, +order)
            var ordPane = CreatePanel(body.transform, "OrdersPane", new Vector2(0.47f, 0f), new Vector2(1f, 1f), new Vector2(4f, 8f), new Vector2(-8f, -8f), new Color(0.02f, 0.05f, 0.09f, 0.92f));
            var oTitle = CreateText(ordPane.transform, "STANDING ORDERS & ENVELOPES", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.96f, 0.80f, 0.44f));
            SetRect(oTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.72f, 1f), new Vector2(8f, -24f), new Vector2(-4f, -4f));
            var oRefBtn = CreateButton(ordPane.transform, "REFRESH", new Color(0.14f, 0.38f, 0.48f), _ordersFeed.Refresh);
            SetRect(oRefBtn.GetComponent<RectTransform>(), new Vector2(0.74f, 1f), new Vector2(1f, 1f), new Vector2(2f, -24f), new Vector2(-6f, -4f));

            _standingOrdersPane = CreateReadingPane(ordPane.transform, "StandingOrders", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(6f, -84f), new Vector2(-6f, -28f), string.Empty);

            var envList = CreatePanel(ordPane.transform, "EnvelopesList", Vector2.zero, Vector2.one, new Vector2(6f, 44f), new Vector2(-6f, -88f), new Color(0.02f, 0.05f, 0.09f, 0.90f));
            _envelopeRows = TacSimReadingPane.AddColumn(envList, 4f, rowsHaveOwnHeight: true);
            _envelopesEmptyText = CreateText(_envelopeRows, "Loading...", 11, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.62f, 0.74f, 0.84f));
            _envelopesEmptyText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _envelopesEmptyText.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 30f);

            _orderRecipientInput = CreateInputField(ordPane.transform, "Recipient...", new Vector2(0f, 0f), new Vector2(0.30f, 0f), new Vector2(6f, 6f), new Vector2(-2f, 34f));
            _orderBodyInput = CreateInputField(ordPane.transform, "Order instructions...", new Vector2(0.31f, 0f), new Vector2(0.80f, 0f), new Vector2(2f, 6f), new Vector2(-2f, 34f));
            _orderBtn = CreateButton(ordPane.transform, "ISSUE", new Color(0.14f, 0.48f, 0.38f), SubmitIssueOrder);
            SetRect(_orderBtn.GetComponent<RectTransform>(), new Vector2(0.81f, 0f), new Vector2(1f, 0f), new Vector2(2f, 6f), new Vector2(-6f, 34f));
        }

        private PooledEnvelopeRow EnvelopeRow(int index)
        {
            while (_envelopePool.Count <= index)
            {
                var slot = new PooledEnvelopeRow();
                var go = CreatePanel(_envelopeRows, "EnvelopeRow_" + _envelopePool.Count, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.07f, 0.14f, 0.22f, 0.94f));
                go.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 44f);
                var lbl = CreateText(go.transform, string.Empty, 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                lbl.supportRichText = true;
                lbl.horizontalOverflow = HorizontalWrapMode.Wrap;
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 2f), new Vector2(-72f, -2f));
                slot.AckBtn = CreateButton(go.transform, "ACK", new Color(0.14f, 0.50f, 0.36f), () =>
                    Act(TacSimTravelSeatsOrdersState.BuildOrderAckCommand(slot.BoundEnvelopeId), _ordersFeed));
                SetRect(slot.AckBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-68f, 4f), new Vector2(-4f, -4f));
                slot.Root = go;
                slot.Label = lbl;
                _envelopePool.Add(slot);
            }
            _envelopesEmptyText.transform.SetAsLastSibling();
            return _envelopePool[index];
        }

        private PooledLawRow LawRow(int index)
        {
            while (_lawPool.Count <= index)
            {
                var row = new PooledLawRow();
                row.Root = FeedRow(_lawRows, "LawRow_" + _lawPool.Count, 10, 104f, out row.Label);
                row.ReportBtn = CreateButton(row.Root.transform, "FILE REPORT", new Color(0.50f, 0.34f, 0.14f), () => FileReport(row));
                row.ReportBtnLabel = row.ReportBtn.GetComponentInChildren<Text>();
                SetRect(row.ReportBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-100f, 4f), new Vector2(-4f, -4f));
                _lawPool.Add(row);
            }
            _lawEmptyText.transform.SetAsLastSibling();
            return _lawPool[index];
        }

        private PooledNoteRow NoteRow(int index)
        {
            while (_notePool.Count <= index)
            {
                var row = new PooledNoteRow();
                row.Root = FeedRow(_noteRows, "NoteRow_" + _notePool.Count, 11, 150f, out row.Label);
                row.EditBtn = CreateButton(row.Root.transform, "EDIT", new Color(0.16f, 0.36f, 0.48f), () => EditNote(row));
                SetRect(row.EditBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-146f, 3f), new Vector2(-92f, -3f));
                row.DeleteBtn = CreateButton(row.Root.transform, "DELETE", new Color(0.48f, 0.18f, 0.20f), () => DeleteNote(row));
                row.DeleteBtnLabel = row.DeleteBtn.GetComponentInChildren<Text>();
                SetRect(row.DeleteBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-88f, 3f), new Vector2(-4f, -3f));
                _notePool.Add(row);
            }
            _notesEmptyText.transform.SetAsLastSibling();
            return _notePool[index];
        }

        /// <summary>A row of a scrolling list, with its words on the left and room for buttons on the right.</summary>
        private GameObject FeedRow(RectTransform rows, string name, int size, float buttons, out Text label)
        {
            var go = CreatePanel(rows, name, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.07f, 0.14f, 0.22f, 0.94f));
            label = CreateText(go.transform, string.Empty, size, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
            label.supportRichText = true;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(label.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 2f), new Vector2(-buttons, -2f));
            return go;
        }

        private void FileReport(PooledLawRow row)
        {
            if (_twice.Press(row.Command, row.Names, waits => ShowReportWaits(row, waits))) Act(row.Command, _salesFeed);
        }

        /// <summary>The first press shows what the report does and sends nothing.</summary>
        private void ShowReportWaits(PooledLawRow row, bool waits)
        {
            row.ReportBtnLabel.text = waits ? "CONFIRM REPORT" : "FILE REPORT";
            _lawPreviewBanner.SetActive(waits);
            if (waits) _lawPreviewText.text = $"Press again to send: {row.Names} {row.Command}";
        }

        private void EditNote(PooledNoteRow row)
        {
            _noteCatInput.text = row.Category;
            _noteBodyInput.text = TacSimSquadAndLogCommands.OneLine(row.Words);
        }

        private void DeleteNote(PooledNoteRow row)
        {
            string cmd = TacSimSquadAndLogCommands.BuildNoteDeleteCommand(row.Category);
            if (_twice.Press(cmd, row.Category, waits => ShowDeleteWaits(row, waits))) Act(cmd, _notesFeed);
        }

        private static void ShowDeleteWaits(PooledNoteRow row, bool waits) =>
            row.DeleteBtnLabel.text = waits ? "CONFIRM DELETE" : "DELETE";

        /// <summary>
        /// Sends it, shows the answer at the bottom of the window, a refusal too, and asks again for what it changes.
        /// </summary>
        private void Act(string command, PortFeedPane changes)
        {
            if (string.IsNullOrEmpty(command)) return;
            _twice.Disarm();
            _answerPane.Ask(command, OnCommandRequested);
            changes.Refresh();
        }

        private void RequestTravelRefresh()
        {
            OnCommandRequested?.Invoke("+travel/status");
            OnCommandRequested?.Invoke("+travel");
            OnCommandRequested?.Invoke("+stakeout");
        }

        private void RequestSeatsRefresh() => OnCommandRequested?.Invoke("+seat/list");

        private void SubmitInterceptAction(bool release)
        {
            string target = _interceptTargetInput != null ? _interceptTargetInput.text : string.Empty;
            if (release && string.IsNullOrWhiteSpace(target))
            {
                var snap = _travelSeatsOrders.Snapshot;
                target = !string.IsNullOrEmpty(snap.HeldTarget) ? snap.HeldTarget : snap.PendingInterceptTarget;
            }
            string cmd = release
                ? TacSimTravelSeatsOrdersState.BuildInterceptReleaseCommand(target)
                : TacSimTravelSeatsOrdersState.BuildInterceptCommand(target);
            if (string.IsNullOrEmpty(cmd)) return;
            if (_interceptTargetInput != null) _interceptTargetInput.text = string.Empty;
            OnCommandRequested?.Invoke(cmd);
            RequestTravelRefresh();
        }

        private void SubmitIssueOrder()
        {
            if (_orderRecipientInput == null || _orderBodyInput == null) return;
            string body = _orderBodyInput.text;
            string cmd = TacSimTravelSeatsOrdersState.BuildOrderIssueCommand(_orderRecipientInput.text, body);
            if (string.IsNullOrEmpty(cmd)) return;
            Act(cmd, _ordersFeed);
            _sentOrder.Send(TacSimSentWords.Of(cmd), _ordersFeed.View("envelopes"), () =>
            {
                if (_orderBodyInput.text == body) _orderBodyInput.text = string.Empty;
            });
            RefreshOrdersUi();
        }

        private void SubmitMusterCheck()
        {
            if (_musterOpInput == null) return;
            string cmd = TacSimRelayFoundryAndMusterState.BuildMusterCommand(_musterOpInput.text, lockRoster: false);
            if (!string.IsNullOrEmpty(cmd))
                OnCommandRequested?.Invoke(cmd);
        }

        /// <summary>The id in the box is what the player means. The operation checked last counts only for an empty box.</summary>
        private string MusterLockOperation() => TacSimTravelSeatsOrdersState.NormalizeOperationId(
            _musterOpInput != null && !string.IsNullOrWhiteSpace(_musterOpInput.text)
                ? _musterOpInput.text
                : _relayFoundryMuster.Snapshot.MusterOperationId);

        private void RefreshMusterLockButton()
        {
            var rfm = _relayFoundryMuster.Snapshot;
            if (_musterLockBtn != null)
                _musterLockBtn.interactable = !rfm.RosterLocked ||
                    MusterLockOperation() != TacSimTravelSeatsOrdersState.NormalizeOperationId(rfm.MusterOperationId);
        }

        private void HandleMusterLockClicked()
        {
            string op = MusterLockOperation();
            string cmd = TacSimRelayFoundryAndMusterState.BuildMusterCommand(op, lockRoster: true);
            if (string.IsNullOrEmpty(cmd)) return;
            string named = op.ToUpperInvariant();
            if (!_twice.Press(cmd, named, _musterLockBtn, "LOCK", $"CONFIRM {named}")) return;
            OnCommandRequested?.Invoke(cmd);
        }

        private void RequestHomeRefresh()
        {
            _quartersRelay.PrepareFreshHomeQuery();
            OnCommandRequested?.Invoke("+home");
        }

        private void RequestRelayRefresh()
        {
            _relaysFeed.Refresh();
            OnCommandRequested?.Invoke("+relaypair");
            OnCommandRequested?.Invoke("+relayfleet");
        }

        private List<HomeTenancyEntry> OwnedTenancies()
        {
            var owned = new List<HomeTenancyEntry>();
            var list = _quartersRelay.Snapshot.Tenancies;
            for (int i = 0; i < list.Count; i++)
                if (!list[i].IsGuestOnly && !string.IsNullOrEmpty(list[i].TenancyId))
                    owned.Add(list[i]);
            return owned;
        }

        /// <summary>The home these buttons act on: the only lease, or the one the player chose of several.</summary>
        private HomeTenancyEntry ChosenTenancy()
        {
            var owned = OwnedTenancies();
            if (owned.Count == 1) return owned[0];
            return owned.Find(t => string.Equals(t.TenancyId, _selectedTenancyId, StringComparison.Ordinal));
        }

        private void PickNextTenancy()
        {
            var owned = OwnedTenancies();
            if (owned.Count == 0) return;
            int at = owned.FindIndex(t => string.Equals(t.TenancyId, _selectedTenancyId, StringComparison.Ordinal));
            _selectedTenancyId = owned[(at + 1) % owned.Count].TenancyId;
            _twice.Disarm();
            RefreshQuartersAndRelayUi();
        }

        private static string HomeName(HomeTenancyEntry home) => $"{home.PropertyName} #{home.TenancyId}";

        private void SubmitGuestChange(bool add)
        {
            if (_homeGuestInput == null) return;
            string tid = ChosenTenancy()?.TenancyId;
            if (tid == null && OwnedTenancies().Count > 1) return;
            string cmd = add
                ? TacSimQuartersAndRelayState.BuildGuestAddCommand(_homeGuestInput.text, tid)
                : TacSimQuartersAndRelayState.BuildGuestRemoveCommand(_homeGuestInput.text, tid);
            if (string.IsNullOrEmpty(cmd)) return;
            _homeGuestInput.text = string.Empty;
            OnCommandRequested?.Invoke(cmd);
            RequestHomeRefresh();
        }

        private void HandleHomeLeaveClicked()
        {
            var home = ChosenTenancy();
            if (home == null) return;
            string cmd = TacSimQuartersAndRelayState.BuildHomeLeaveCommand(home.TenancyId);
            string name = HomeName(home);
            if (!_twice.Press(cmd, name, _homeLeaveBtn, "MOVE OUT", $"CONFIRM: LEAVE {name}")) return;
            OnCommandRequested?.Invoke(cmd);
            RequestHomeRefresh();
        }

        private void ReadBlackBox()
        {
            string cmd = TacSimSquadAndLogCommands.BuildBlackBoxCommand(_activeHullId, 24);
            if (cmd.Length == 0) _blackBoxPane.Say("No active titled or leased hull detected yet.");
            else _blackBoxPane.Ask(cmd, OnCommandRequested);
        }

        /// <summary>Sends the words of a box. They stay in it until the parties have them, and go out once.</summary>
        private void SendWords(TacSimSentWords sent, string command, string words, params InputField[] boxes)
        {
            if (string.IsNullOrEmpty(command) || sent.IsOut(_partyFeed.View("parties"))) return;
            var typed = boxes.Select(box => box.text).ToArray();
            Act(command, _partyFeed);
            sent.Send(words, _partyFeed.View("parties"), () =>
            {
                if (!boxes.Select(box => box.text).SequenceEqual(typed)) return;
                foreach (var box in boxes) box.text = string.Empty;
            });
            RefreshPartyUi();
        }

        private void SubmitCreateParty()
        {
            if (!_partyCreateBtn.interactable) return;
            string name = _partyCreateInput.text.Trim();
            SendWords(_sentParty, TacSimSquadAndLogCommands.BuildPartyCreateCommand(name), name, _partyCreateInput);
        }

        private string _selectedPartyId = string.Empty;
        private Button _partyInviteBtn;
        private Button _partyRoleBtn;

        public Button PartyInviteButtonForTests => _partyInviteBtn;
        public Button PartyRoleButtonForTests => _partyRoleBtn;
        public Button PartyCreateButtonForTests => _partyCreateBtn;

        private Button _relayStockIssueBtn;
        public Button RelayStockIssueButtonForTests => _relayStockIssueBtn;

        /// <summary>The second press of every button in this window that ends something.</summary>
        private readonly TacSimSecondPress _twice = new TacSimSecondPress();

        public string PartyInputsForTests => $"{_partyCreateInput.text}|{_partyInviteInput.text}|{_partyRoleWhoInput.text}|{_partyRoleLabelInput.text}";

        public void SetPartyInputsForTests(string inviteWho, string roleWho = null, string roleLabel = null, string newName = null)
        {
            if (newName != null) _partyCreateInput.text = newName;
            if (_partyInviteInput != null && inviteWho != null) _partyInviteInput.text = inviteWho;
            if (_partyRoleWhoInput != null && roleWho != null) _partyRoleWhoInput.text = roleWho;
            if (_partyRoleLabelInput != null && roleLabel != null) _partyRoleLabelInput.text = roleLabel;
        }

        /// <summary>The party that the boxes act on: the one that was chosen, or the first.</summary>
        private JsonNode TargetParty()
        {
            var rows = TacSimFeedWords.Rows(_partyFeed.View("parties").Data);
            return rows.Find(party => party.Str("id") == _selectedPartyId) ?? rows.FirstOrDefault() ?? JsonNode.Null;
        }

        private void SubmitInvitePilot()
        {
            if (!_partyInviteBtn.interactable) return;
            string cmd = TacSimSquadAndLogCommands.BuildPartyInviteCommand(_partyInviteInput.text, TargetParty().Str("id"));
            if (cmd.Length > 0) SendWords(_sentInvite, cmd, cmd.Substring("+party/invite ".Length), _partyInviteInput);
        }

        private void SubmitAssignRole()
        {
            if (!_partyRoleBtn.interactable) return;
            string cmd = TacSimSquadAndLogCommands.BuildPartyRoleCommand(_partyRoleWhoInput.text, _partyRoleLabelInput.text, TargetParty().Str("id"));
            if (cmd.Length > 0) SendWords(_sentRole, cmd, cmd.Substring("+party/role ".Length), _partyRoleWhoInput, _partyRoleLabelInput);
        }

        private void SubmitSaveNote()
        {
            if (_noteCatInput == null || _noteBodyInput == null) return;
            string category = _noteCatInput.text;
            string words = _noteBodyInput.text;
            string cmd = TacSimSquadAndLogCommands.BuildNoteWriteCommand(category, words);
            if (string.IsNullOrEmpty(cmd)) return;
            Act(cmd, _notesFeed);
            _sentNote.Send(cmd.Substring("+note me/".Length), _notesFeed.View("notes"), () =>
            {
                if (_noteCatInput.text != category || _noteBodyInput.text != words) return;
                _noteCatInput.text = string.Empty;
                _noteBodyInput.text = string.Empty;
            });
            RefreshNotesUi();
        }

        public void SetOpen(bool open, SocialModalTab? tabOverride = null)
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
                if (tabOverride.HasValue) SelectTab(tabOverride.Value, autoRefresh: true);
                else
                {
                    RefreshCurrentTabFromServer();
                    ShowFeeds();
                    RefreshUi();
                }
            }
            else
            {
                ShowFeeds();
            }
        }

        public void ToggleOpen() => SetOpen(!IsOpen);

        public void OpenComposeMailTo(string recipientName)
        {
            SetOpen(true, SocialModalTab.Mail);
            if (_mailToInput != null)
            {
                _mailToInput.text = MushProtocol.StripControlChars(recipientName ?? string.Empty).Trim();
                _mailToInput.Select();
                _mailToInput.ActivateInputField();
            }
        }

        public void ResetSessionState()
        {
            _whoEntries.Clear();
            _mailFolders.Clear();
            _mailEntries.Clear();
            _mailReaderLines.Clear();
            _channels.Clear();
            _activeMailFolder = "inbox";
            _selectedChannelName = string.Empty;
            _selectedPartyId = string.Empty;
            _mailQuotaLabel = string.Empty;
            _activeHullId = string.Empty;
            _selectedTenancyId = string.Empty;
            for (int i = 0; i < _lastAutoRefreshAt.Length; i++) _lastAutoRefreshAt[i] = -100f;
            _twice.Disarm();
            _quartersRelay.Reset();
            _travelSeatsOrders.Reset();
            _relayFoundryMuster.Reset();
            _blackBoxPane?.Clear();
            _relayReceiptsPane?.Clear();
            _answerPane?.Clear();
            _sentOrder.Forget();
            _sentNote.Forget();
            _sentParty.Forget();
            _sentInvite.Forget();
            _sentRole.Forget();
            _partyRows?.Forget();
            _billetRows?.Forget();
            // A note of the last character must not be saved as one of the next.
            if (_noteCatInput != null) _noteCatInput.text = string.Empty;
            if (_noteBodyInput != null) _noteBodyInput.text = string.Empty;
            SetUnreadCount(0);
            SetOpen(false);
        }

        public void SelectTab(SocialModalTab tab, bool autoRefresh = false)
        {
            _twice.Disarm();
            ActiveTab = tab;
            int idx = (int)tab;
            for (int i = 0; i < _tabBodies.Length; i++)
            {
                if (_tabBodies[i] != null)
                    _tabBodies[i].SetActive(i == idx);
            }
            for (int i = 0; i < _tabImages.Count; i++)
            {
                _tabImages[i].color = i == idx
                    ? new Color(0.20f, 0.58f, 0.74f, 1f)
                    : new Color(0.10f, 0.20f, 0.30f, 0.94f);
            }
            if (autoRefresh)
                RefreshCurrentTabFromServer();
            ShowFeeds();
            RefreshUi();
        }

        private bool ConsumeAutoRefreshSlot(SocialModalTab tab)
        {
            int idx = (int)tab;
            if (idx < 0 || idx >= _lastAutoRefreshAt.Length) return true;
            float now = Time.unscaledTime;
            if (now - _lastAutoRefreshAt[idx] < AutoRefreshCooldownSeconds)
                return false;
            _lastAutoRefreshAt[idx] = now;
            return true;
        }

        private void RefreshCurrentTabFromServer()
        {
            // Review B-188: Throttle automatic open/tab-switch refreshes per tab so rapid clicks
            // never burst into the server's rate limiter.
            if (!ConsumeAutoRefreshSlot(ActiveTab)) return;
            switch (ActiveTab)
            {
                case SocialModalTab.OnlineWho: OnRefreshWhoRequested?.Invoke(); break;
                case SocialModalTab.Mail: OnRefreshMailRequested?.Invoke(_activeMailFolder); break;
                case SocialModalTab.Channels: OnRefreshComsysRequested?.Invoke(); break;
                case SocialModalTab.QuartersRelay:
                    RequestHomeRefresh();
                    // The foundry and the fleet wait for a press of REFRESH.
                    break;
                case SocialModalTab.TravelWatch:
                    RequestTravelRefresh();
                    break;
                case SocialModalTab.SeatsOrders:
                    RequestSeatsRefresh();
                    break;
            }
        }

        private void SwitchMailFolder(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder)) return;
            _activeMailFolder = folder.Trim().ToLowerInvariant();
            OnCommandRequested?.Invoke($"@mail/folder {_activeMailFolder}");
            OnRefreshMailRequested?.Invoke(_activeMailFolder);
            RefreshMailUi();
        }

        public void ApplyWhoEntries(List<MushWhoEntry> entries)
        {
            _whoEntries.Clear();
            if (entries != null)
                _whoEntries.AddRange(entries);
            RefreshWhoUi();
        }

        public void ApplyMailNotice(int unread)
        {
            SetUnreadCount(Mathf.Max(0, unread));
        }

        public void ApplyMailPanel(JsonNode data)
        {
            if (data == null || !data.IsObject) return;
            string folder = data.Str("folder", string.Empty);
            if (!string.IsNullOrEmpty(folder))
                _activeMailFolder = folder.Trim().ToLowerInvariant();

            _mailFolders.Clear();
            int inboxUnread = UnreadMailCount;
            var fArr = data["folders"].AsArray();
            if (fArr != null)
            {
                for (int i = 0; i < fArr.Count; i++)
                {
                    var f = fArr[i];
                    if (!f.IsObject) continue;
                    var item = new MailFolderSummary
                    {
                        Name = f.Str("name", "inbox"),
                        Count = f.Int("count", 0),
                        Unread = f.Int("unread", 0)
                    };
                    _mailFolders.Add(item);
                    if (string.Equals(item.Name, "inbox", StringComparison.OrdinalIgnoreCase))
                        inboxUnread = item.Unread;
                }
            }
            SetUnreadCount(inboxUnread);

            _mailEntries.Clear();
            var eArr = data["entries"].AsArray();
            if (eArr != null)
            {
                for (int i = 0; i < eArr.Count; i++)
                {
                    var e = eArr[i];
                    if (!e.IsObject) continue;
                    var fromObj = e["from"];
                    string fromName = fromObj.IsObject ? fromObj.Str("name", "?") : e.Str("from", "?");
                    _mailEntries.Add(new MailInboxEntry
                    {
                        Index = e.Int("index", i + 1),
                        Id = e.Long("id", 0),
                        FromName = fromName,
                        Subject = e.Str("subject", "(no subject)"),
                        Status = e.Str("status", "read"),
                        Delivery = e.Str("delivery", string.Empty)
                    });
                }
            }

            var q = data["quota"];
            _mailQuotaLabel = q.IsObject ? $"Quota: {q.Int("used", 0)}/{q.Int("max", 0)}" : "Quota: Staff/Exempt";
            RefreshMailUi();
        }

        public void AppendMailReaderLineOnly(string plain, string rich)
        {
            if (string.IsNullOrWhiteSpace(plain)) return;
            if (!IsOpen || ActiveTab != SocialModalTab.Mail) return;
            if (Time.unscaledTime > _mailCaptureUntilUnscaled) return;

            string line = !string.IsNullOrWhiteSpace(rich) ? rich : MushProtocol.EscapeUnityRichText(plain);
            _mailReaderLines.Add(line);
            while (_mailReaderLines.Count > 24)
                _mailReaderLines.RemoveAt(0);
            if (_mailReaderText != null)
                _mailReaderText.text = string.Join("\n", _mailReaderLines);
        }

        public bool IngestSystemLineScoped(
            string plain,
            string rich,
            bool allowQuartersAndRelay,
            bool allowTravelSeatsOrders,
            bool allowRelayFoundryMuster)
        {
            return IngestSystemLineScoped(
                plain, rich,
                allowQuartersAndRelay, false,
                allowTravelSeatsOrders, false,
                allowRelayFoundryMuster, false,
                out _);
        }

        /// <summary>Review B-189: Reports exact per-family silent consumption.</summary>
        public bool IngestSystemLineScoped(
            string plain,
            string rich,
            bool allowQuartersAndRelay, bool silentQuartersAndRelay,
            bool allowTravelSeatsOrders, bool silentTravelSeatsOrders,
            bool allowRelayFoundryMuster, bool silentRelayFoundryMuster,
            out bool consumedBySilent)
        {
            consumedBySilent = false;
            if (string.IsNullOrWhiteSpace(plain)) return false;
            bool consumed = false;
            if (allowQuartersAndRelay && _quartersRelay.IngestOutput(plain))
            {
                RefreshQuartersAndRelayUi();
                consumed = true;
                if (silentQuartersAndRelay) consumedBySilent = true;
            }
            if (allowTravelSeatsOrders && _travelSeatsOrders.IngestOutput(plain))
            {
                RefreshTravelSeatsOrdersUi();
                consumed = true;
                if (silentTravelSeatsOrders) consumedBySilent = true;
            }
            if (allowRelayFoundryMuster && _relayFoundryMuster.IngestOutput(plain))
            {
                RefreshRelayUi();
                RefreshTravelSeatsOrdersUi();
                consumed = true;
                if (silentRelayFoundryMuster) consumedBySilent = true;
            }
            AppendMailReaderLineOnly(plain, rich);
            return consumed;
        }

        public void IngestMailReadOutput(string plain, string rich)
        {
            IngestSystemLineScoped(plain, rich, true, true, true);
        }

        public void ApplyComsysPanel(JsonNode data)
        {
            if (data == null || !data.IsObject) return;

            // Delta frame carrying channel backlog slice (`comsys.backlog` -> `data.backlog`)
            var backlog = data["backlog"];
            if (backlog != null && backlog.IsObject)
            {
                ApplyChannelBacklog(backlog);
                return;
            }

            var arr = data["channels"].AsArray();
            if (arr == null) return;

            var oldLogs = new Dictionary<string, (List<string> lines, bool loaded)>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _channels.Count; i++)
                oldLogs[_channels[i].Name] = (new List<string>(_channels[i].RecentLines), _channels[i].BacklogLoaded);

            _channels.Clear();
            for (int i = 0; i < arr.Count; i++)
            {
                var c = arr[i];
                if (!c.IsObject) continue;
                string name = c.Str("name", string.Empty).Trim();
                if (string.IsNullOrEmpty(name)) continue;
                var info = new ComsysChannelInfo
                {
                    Name = name,
                    Alias = c.Str("alias", name).Trim(),
                    Title = c.Str("title", string.Empty).Trim(),
                    Gagged = c.Bool("gagged", false),
                    IsIc = c.Bool("ic", false),
                    Logged = c.Bool("logged", false),
                    UnreadCount = Mathf.Max(0, c.Int("unread", 0)),
                    LastSeq = c.ULong("seq", 0),
                    ColorHex = c["color"].IsObject ? c["color"].Str("web_hex", string.Empty) : string.Empty
                };
                if (oldLogs.TryGetValue(name, out var preserved))
                {
                    info.RecentLines.AddRange(preserved.lines);
                    info.BacklogLoaded = preserved.loaded;
                }
                _channels.Add(info);
            }
            if (string.IsNullOrEmpty(_selectedChannelName) && _channels.Count > 0)
                _selectedChannelName = _channels[0].Name;

            var active = FindChannel(_selectedChannelName);
            if (active != null && active.Logged && !active.BacklogLoaded)
                OnChannelBacklogRequested?.Invoke(active.Name);

            RefreshChannelsUi();
        }

        private void ApplyChannelBacklog(JsonNode backlog)
        {
            string chanName = backlog.Str("channel", string.Empty).Trim();
            if (string.IsNullOrEmpty(chanName)) return;

            var target = FindChannel(chanName);
            if (target == null)
            {
                target = new ComsysChannelInfo { Name = chanName, Alias = chanName, Logged = true };
                _channels.Add(target);
                if (string.IsNullOrEmpty(_selectedChannelName))
                    _selectedChannelName = target.Name;
            }

            var msgs = backlog["messages"].AsArray();
            var formatted = new List<string>(msgs != null ? msgs.Count : 0);
            if (msgs != null)
            {
                // `comsys.backlog` delivers messages newest-first; reverse into chronological display order.
                for (int i = msgs.Count - 1; i >= 0; i--)
                {
                    var m = msgs[i];
                    if (!m.IsObject) continue;
                    string actor = m["actor"].IsObject ? m["actor"].Str("name", "Pilot") : "Pilot";
                    string title = m.Str("title", string.Empty).Trim();
                    string kind = m.Str("kind", "say");
                    string rich = MushProtocol.RenderRichTextToUnityMarkup(m["text"]);
                    if (string.IsNullOrEmpty(rich))
                        rich = MushProtocol.EscapeUnityRichText(MushProtocol.FlattenRichText(m["text"]));

                    string prefix = !string.IsNullOrEmpty(title)
                        ? $"<color=#88CCEE>[{MushProtocol.EscapeUnityRichText(title)}]</color> "
                        : string.Empty;
                    string safeActor = MushProtocol.EscapeUnityRichText(actor);
                    string line = string.Equals(kind, "pose", StringComparison.OrdinalIgnoreCase)
                        ? $"{prefix}<b>{safeActor}</b> {rich}"
                        : (string.Equals(kind, "emit", StringComparison.OrdinalIgnoreCase)
                            ? $"{prefix}{rich}"
                            : $"{prefix}<b>{safeActor}:</b> {rich}");
                    formatted.Add(line);
                }
            }

            target.RecentLines.Clear();
            target.RecentLines.AddRange(formatted);
            while (target.RecentLines.Count > 40)
                target.RecentLines.RemoveAt(0);
            target.BacklogLoaded = true;
            if (string.Equals(target.Name, _selectedChannelName, StringComparison.OrdinalIgnoreCase))
                target.UnreadCount = 0;

            RefreshChannelsUi();
        }

        public void IngestChannelMessage(MushChannelEvent ch)
        {
            if (ch == null || string.IsNullOrWhiteSpace(ch.Channel)) return;
            ComsysChannelInfo target = FindChannel(ch.Channel);
            if (target == null)
            {
                target = new ComsysChannelInfo { Name = ch.Channel.Trim(), Alias = ch.Channel.Trim() };
                _channels.Add(target);
                if (string.IsNullOrEmpty(_selectedChannelName))
                    _selectedChannelName = target.Name;
            }
            string actor = ch.Actor != null && !string.IsNullOrEmpty(ch.Actor.Name) ? ch.Actor.Name : "Pilot";
            string body = !string.IsNullOrEmpty(ch.RichMarkup) ? ch.RichMarkup : MushProtocol.EscapeUnityRichText(ch.Text);
            target.RecentLines.Add($"<b>{MushProtocol.EscapeUnityRichText(actor)}:</b> {body}");
            while (target.RecentLines.Count > 40)
                target.RecentLines.RemoveAt(0);
            bool viewingNow = IsOpen && ActiveTab == SocialModalTab.Channels &&
                              string.Equals(target.Name, _selectedChannelName, StringComparison.OrdinalIgnoreCase);
            if (!viewingNow)
                target.UnreadCount++;
            if (IsOpen && ActiveTab == SocialModalTab.Channels)
                RefreshChannelsUi();
        }

        public void SelectChannel(string channelName)
        {
            if (string.IsNullOrWhiteSpace(channelName)) return;
            _selectedChannelName = channelName.Trim();
            var active = FindChannel(_selectedChannelName);
            if (active != null)
            {
                active.UnreadCount = 0;
                if (active.Logged && !active.BacklogLoaded)
                    OnChannelBacklogRequested?.Invoke(active.Name);
            }
            RefreshChannelsUi();
        }

        public int GetChannelLineCount(string channelName)
        {
            var ch = FindChannel(channelName);
            return ch != null ? ch.RecentLines.Count : 0;
        }

        public void SubmitQuickMail()
        {
            string to = _mailToInput != null ? _mailToInput.text : string.Empty;
            string subj = _mailSubjInput != null ? _mailSubjInput.text : string.Empty;
            string body = _mailBodyInput != null ? _mailBodyInput.text : string.Empty;
            if (!TryBuildQuickMailCommand(to, subj, body, out string cmd, out string err))
            {
                if (_mailReaderText != null)
                    _mailReaderText.text = $"<color=#FF7766>{MushProtocol.EscapeUnityRichText(err)}</color>";
                return;
            }
            if (_mailSubjInput != null) _mailSubjInput.text = string.Empty;
            if (_mailBodyInput != null) _mailBodyInput.text = string.Empty;
            OnCommandRequested?.Invoke(cmd);
            OnRefreshMailRequested?.Invoke(_activeMailFolder);
            if (_mailReaderText != null)
                _mailReaderText.text = $"<color=#66FFAA>Dispatched IC mail to <b>{MushProtocol.EscapeUnityRichText(to.Trim())}</b>.</color>";
        }

        private void SubmitChannelMessage()
        {
            if (_chanSpeakInput == null || string.IsNullOrWhiteSpace(_chanSpeakInput.text)) return;
            var ch = FindChannel(_selectedChannelName);
            if (ch == null || string.IsNullOrWhiteSpace(ch.Alias)) return;
            string msg = MushProtocol.StripControlChars(_chanSpeakInput.text).Trim();
            _chanSpeakInput.text = string.Empty;
            if (string.IsNullOrEmpty(msg)) return;
            OnCommandRequested?.Invoke($"{ch.Alias} {msg}");
            _chanSpeakInput.ActivateInputField();
        }

        private void SubmitJoinChannel()
        {
            string alias = MushProtocol.StripControlChars(_chanJoinAliasInput != null ? _chanJoinAliasInput.text : string.Empty).Trim();
            string chan = MushProtocol.StripControlChars(_chanJoinNameInput != null ? _chanJoinNameInput.text : string.Empty).Trim();
            if (!MushProtocol.TryValidateSafeCommandToken(alias, out string safeAlias) ||
                !MushProtocol.TryValidateSafeKeywordOrName(chan, out string safeChan))
            {
                return;
            }
            if (_chanJoinAliasInput != null) _chanJoinAliasInput.text = string.Empty;
            if (_chanJoinNameInput != null) _chanJoinNameInput.text = string.Empty;
            OnCommandRequested?.Invoke($"addcom {safeAlias}={safeChan}");
            OnRefreshComsysRequested?.Invoke();
        }

        private ComsysChannelInfo FindChannel(string name)
        {
            for (int i = 0; i < _channels.Count; i++)
            {
                if (string.Equals(_channels[i].Name, name, StringComparison.OrdinalIgnoreCase))
                    return _channels[i];
            }
            return null;
        }

        private void SetUnreadCount(int count)
        {
            if (UnreadMailCount == count) return;
            UnreadMailCount = count;
            OnUnreadMailCountChanged?.Invoke(count);
        }

        private void RefreshUi()
        {
            RefreshWhoUi();
            RefreshMailUi();
            RefreshChannelsUi();
            RefreshPartyUi();
            RefreshBilletsUi();
            RefreshQuartersAndRelayUi();
            RefreshRelayUi();
            RefreshTravelSeatsOrdersUi();
            RefreshOrdersUi();
            RefreshSalesUi();
            RefreshNotesUi();
        }

        private void RefreshTravelSeatsOrdersUi()
        {
            var snap = _travelSeatsOrders.Snapshot;

            if (_travelStatusText != null)
            {
                string statusLine = !string.IsNullOrEmpty(snap.TravelStatusText)
                    ? MushProtocol.EscapeUnityRichText(snap.TravelStatusText)
                    : "Click REFRESH to inspect routes and journey status.";
                if (!string.IsNullOrEmpty(snap.StandingVehicle))
                    statusLine += $"\n<color=#FFE28A>Standing vehicle: {MushProtocol.EscapeUnityRichText(snap.StandingVehicle)}</color>";
                _travelStatusText.text = statusLine;
            }
            if (_travelCancelBtn != null)
                _travelCancelBtn.interactable = snap.IsTraveling && !snap.IsAboardCarrier;

            int shownRoutes = Mathf.Min(snap.Routes.Count, _routePool.Count);
            for (int i = 0; i < shownRoutes; i++)
            {
                var r = snap.Routes[i];
                var slot = _routePool[i];
                slot.BoundPlace = r.Place;
                slot.BoundMode = r.Mode;
                slot.BoundStranded = r.IsStrandedEnd;
                string extra = !string.IsNullOrEmpty(r.LeavesFrom) ? $" (from {MushProtocol.EscapeUnityRichText(r.LeavesFrom)})" : string.Empty;
                slot.Label.text = $"<b>{MushProtocol.EscapeUnityRichText(r.Place)}</b> <color=#66EECC>[{MushProtocol.EscapeUnityRichText(r.Mode)} · {MushProtocol.EscapeUnityRichText(r.Eta)}]</color>\n<color=#8EB0CA>via {MushProtocol.EscapeUnityRichText(r.Way)}{extra}</color>";
                if (slot.DepartBtn != null) slot.DepartBtn.interactable = !snap.IsTraveling;
                if (!slot.Root.activeSelf) slot.Root.SetActive(true);
            }
            for (int i = shownRoutes; i < _routePool.Count; i++)
                if (_routePool[i].Root.activeSelf) _routePool[i].Root.SetActive(false);
            if (_routesEmptyText != null)
            {
                _routesEmptyText.text = !string.IsNullOrEmpty(snap.TravelNotice)
                    ? snap.TravelNotice
                    : "No road routes listed from here.";
                _routesEmptyText.gameObject.SetActive(shownRoutes == 0);
            }

            if (_watchStatusText != null)
            {
                _watchStatusText.text = !string.IsNullOrEmpty(snap.ActiveWatchCheckpoint)
                    ? $"<color=#66EEAA><b>WATCHING:</b></color> {MushProtocol.EscapeUnityRichText(snap.ActiveWatchCheckpoint)} along the {MushProtocol.EscapeUnityRichText(snap.ActiveWatchWay)}"
                    : (!string.IsNullOrEmpty(snap.WatchNotice) ? MushProtocol.EscapeUnityRichText(snap.WatchNotice) : "No active checkpoint watch.");
            }
            if (_watchEndBtn != null)
                _watchEndBtn.interactable = !string.IsNullOrEmpty(snap.ActiveWatchCheckpoint);

            int shownCps = Mathf.Min(snap.Checkpoints.Count, _checkpointPool.Count);
            for (int i = 0; i < shownCps; i++)
            {
                var cp = snap.Checkpoints[i];
                var slot = _checkpointPool[i];
                slot.BoundCheckpoint = cp.Name;
                slot.Label.text = $"<b>{MushProtocol.EscapeUnityRichText(cp.Name)}</b> <color=#8EB0CA>on the {MushProtocol.EscapeUnityRichText(cp.Way)}</color>";
                if (slot.WatchBtn != null) slot.WatchBtn.interactable = !snap.IsTraveling;
                if (!slot.Root.activeSelf) slot.Root.SetActive(true);
            }
            for (int i = shownCps; i < _checkpointPool.Count; i++)
                if (_checkpointPool[i].Root.activeSelf) _checkpointPool[i].Root.SetActive(false);
            if (_checkpointsEmptyText != null)
                _checkpointsEmptyText.gameObject.SetActive(shownCps == 0);

            if (_interceptStatusText != null)
            {
                if (!string.IsNullOrEmpty(snap.HeldTarget))
                    _interceptStatusText.text = $"<color=#FFCC66><b>HOLDING:</b></color> {MushProtocol.EscapeUnityRichText(snap.HeldTarget)}";
                else if (!string.IsNullOrEmpty(snap.PendingInterceptTarget))
                    _interceptStatusText.text = $"<color=#66EEFF><b>WAITING FOR:</b></color> {MushProtocol.EscapeUnityRichText(snap.PendingInterceptTarget)}";
                else if (!string.IsNullOrEmpty(snap.InterceptNotice))
                    _interceptStatusText.text = MushProtocol.EscapeUnityRichText(snap.InterceptNotice);
                else
                    _interceptStatusText.text = "Intercept or hold an arriving traveler or standing vehicle.";
            }

            if (_activeSeatBannerText != null)
            {
                _activeSeatBannerText.text = !string.IsNullOrEmpty(snap.ActiveSeatId)
                    ? $"<color=#66EEAA><b>DRIVING {MushProtocol.EscapeUnityRichText(snap.ActiveSeatId)}:</b></color> {MushProtocol.EscapeUnityRichText(snap.ActiveSeatNpc)} at {MushProtocol.EscapeUnityRichText(snap.ActiveSeatStation)}"
                    : "Not currently driving a proxy seat.";
            }
            if (_leaveSeatBtn != null)
                _leaveSeatBtn.interactable = !string.IsNullOrEmpty(snap.ActiveSeatId);

            int shownSeats = Mathf.Min(snap.Seats.Count, _seatPool.Count);
            for (int i = 0; i < shownSeats; i++)
            {
                var s = snap.Seats[i];
                var slot = _seatPool[i];
                slot.BoundOpId = s.OperationId;
                slot.BoundSeatId = s.SeatId;
                slot.BoundTaken = s.IsTaken;
                string badge = s.IsAcceptedByMe ? "<color=#FFCC66>[DORMANT]</color>" : (s.IsTaken ? "<color=#99BBCC>[TAKEN]</color>" : "<color=#66EEAA>[OPEN]</color>");
                slot.Label.text = $"<b>{MushProtocol.EscapeUnityRichText(s.SeatId)}</b> · {MushProtocol.EscapeUnityRichText(s.OperationId)} ({MushProtocol.EscapeUnityRichText(s.Station)}) {badge}";
                if (slot.PrimaryBtnLabel != null)
                    slot.PrimaryBtnLabel.text = s.IsTaken ? "ACTIVATE" : "ACCEPT";
                if (slot.DeclineBtn != null)
                    slot.DeclineBtn.gameObject.SetActive(!s.IsTaken);
                if (!slot.Root.activeSelf) slot.Root.SetActive(true);
            }
            for (int i = shownSeats; i < _seatPool.Count; i++)
                if (_seatPool[i].Root.activeSelf) _seatPool[i].Root.SetActive(false);
            if (_seatsEmptyText != null)
            {
                _seatsEmptyText.text = !string.IsNullOrEmpty(snap.SeatsNotice)
                    ? snap.SeatsNotice
                    : "No proxy seats offered to you.";
                _seatsEmptyText.gameObject.SetActive(shownSeats == 0);
            }

            if (_musterSummaryText != null)
            {
                var rfm = _relayFoundryMuster.Snapshot;
                if (!rfm.HasMusterData)
                {
                    _musterSummaryText.text = "Enter an operation id (e.g. op12) to inspect muster & vacancies.";
                }
                else
                {
                    var sb = new StringBuilder(200);
                    string lockTag = rfm.RosterLocked ? "<color=#FFCC66>[LOCKED]</color>" : "<color=#66EEAA>[OPEN]</color>";
                    sb.AppendLine($"<b>Muster {MushProtocol.EscapeUnityRichText(rfm.MusterOperationId)}</b> {lockTag} · Vacancies: <b>{rfm.Vacancies}</b>");
                    int lim = Math.Min(rfm.MusterSlots.Count, 3);
                    for (int i = 0; i < lim; i++)
                    {
                        var sl = rfm.MusterSlots[i];
                        string fc = sl.IsVacant ? "#FF6E7A" : "#88DDFF";
                        sb.AppendLine($"• {MushProtocol.EscapeUnityRichText(sl.UnitName)} ({MushProtocol.EscapeUnityRichText(sl.Station)}): <color={fc}>{MushProtocol.EscapeUnityRichText(sl.FillLabel)}</color>");
                    }
                    _musterSummaryText.text = sb.ToString().TrimEnd();
                }
            }
            RefreshMusterLockButton();
        }

        /// <summary>
        /// The orders the player is under, and below them all orders and reports. An order's words are another player's: they
        /// are shown and nothing is read from them.
        /// </summary>
        private void RefreshOrdersUi()
        {
            if (_envelopeRows == null) return;
            var view = _ordersFeed.View("envelopes");
            _sentOrder.Settle(view);
            _orderBtn.interactable = !_sentOrder.IsOut(view);
            var rows = TacSimFeedWords.Rows(view.Data);
            var standing = rows.FindAll(e => e.Bool("standing"));
            if (view.Data == null) _standingOrdersPane.Say(MushProtocol.EscapeUnityRichText(view.Notice));
            else if (!view.Data["rows"].IsArray) _standingOrdersPane.Say(TacSimFeedWords.UnknownList);
            else if (standing.Count == 0) _standingOrdersPane.Say("No standing orders on file.");
            else _standingOrdersPane.Say(string.Join("\n", standing.ConvertAll(o =>
                $"<color=#66EECC><b>Standing Rev {TacSimFeedWords.Of(o, "revision")}</b></color> ({TacSimFeedWords.Of(o, "issuer_name", UnknownSender)}): {EnvelopeWords(o)}")));

            for (int i = 0; i < rows.Count; i++)
            {
                var e = rows[i];
                var slot = EnvelopeRow(i);
                slot.BoundEnvelopeId = e.Str("id");
                string state = TacSimFeedWords.Capital(TacSimFeedWords.Of(e, "state"));
                string dir = e.Str("direction") == "outgoing" ? "OUT" : e.Str("direction") == "incoming" ? "IN" : TacSimFeedWords.Unknown;
                // Only what arrived and has no answer yet can be answered; the server never says so of the player's own order.
                // Whether the answer can go now is the server's gate.
                bool waits = e.Str("state") == "delivered";
                var ack = PortGateButton.From(e, "can_acknowledge");
                slot.AckBtn.gameObject.SetActive(waits && ack.Offered);
                slot.AckBtn.interactable = ack.Interactable;
                string why = waits && ack.Reason != null ? $"\n<color=#FFCC66>{MushProtocol.EscapeUnityRichText(ack.Reason)}</color>" : string.Empty;
                string col = waits ? "#FFCC66" : e.Str("state") == "acknowledged" ? "#66EEAA" : "#8EB0CA";
                string age = Age(e, view.Frame);
                // Staff alone read who gets it.
                string to = dir == "OUT" ? TacSimFeedWords.Of(e, "recipient_name", string.Empty) : string.Empty;
                if (to.Length > 0) to = $" to {to}";
                slot.Label.text = $"<b>{dir} #{TacSimFeedWords.Of(e, "id")}</b> rev {TacSimFeedWords.Of(e, "revision")} <color={col}>[{state}]</color> {age} · {TacSimFeedWords.Of(e, "issuer_name", UnknownSender)}{to}: {EnvelopeWords(e)}{why}";
                // A long order makes its row higher: some 65 characters go on a line.
                int lines = 1 + (EnvelopeWords(e).Length + 76) / 65 + (why.Length > 0 ? 1 : 0);
                slot.Root.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, Mathf.Max(44f, 8f + 12f * lines));
                slot.Root.SetActive(true);
            }
            for (int i = rows.Count; i < _envelopePool.Count; i++) _envelopePool[i].Root.SetActive(false);
            ShowListLine(_envelopesEmptyText, TacSimFeedWords.ListLine(view, "No traffic."));
        }

        private const string UnknownSender = "an unidentified sender";

        /// <summary>How long ago it was sent, by the IC clock of the answer.</summary>
        private static string Age(JsonNode envelope, JsonNode frame) =>
            frame["now_ic"].IsNumber && envelope["issued_ic"].IsNumber
                ? $"{TacSimFeedWords.Ago(envelope["issued_ic"], frame.Long("now_ic"))} ago (IC)"
                : $"age {TacSimFeedWords.Unknown}";

        /// <summary>What an order says, or the contact that a report hands over.</summary>
        private static string EnvelopeWords(JsonNode e)
        {
            if (e.Str("kind") != "report") return $"\"{TacSimFeedWords.Of(e, "player_text")}\"";
            // `+contacts` shows the first 12 characters, and `+contact` takes them.
            string contact = e.Str("contact");
            return $"report of contact {(contact == null || contact.Length <= 12 ? TacSimFeedWords.Of(e, "contact") : MushProtocol.EscapeUnityRichText(contact.Substring(0, 12)))}";
        }

        /// <summary>
        /// The relay board of `port.network`, below what the foundry and the fleet last answered to their own commands.
        /// </summary>
        private void RefreshRelayUi()
        {
            if (_relayPane == null) return;
            var lines = new List<string>();
            var rfm = _relayFoundryMuster.Snapshot;
            if (rfm.HasFleetData)
                lines.Add($"<color=#66EECC><b>A Half Afloat ({rfm.FleetProgress}/{rfm.FleetProgressMax})</b></color> · Hull #{MushProtocol.EscapeUnityRichText(rfm.FleetHullId)} · Treasury {rfm.TreasuryPayments}/{rfm.TreasuryPaymentsMax} · Consent {(rfm.PostmasterConsent ? "Yes" : "No")} · Refit {(rfm.RefitDone ? "Done" : "Pending")} · Mounted {(rfm.Mounted ? "Yes" : "No")}");
            if (rfm.HasFoundryData)
                lines.Add($"<color=#FFE28A><b>Lunar Foundry #{MushProtocol.EscapeUnityRichText(rfm.FacilityId)}</b></color> · Blanks {rfm.BlanksIssued}/{rfm.InstallableLimit} · Receipts {rfm.ReceiptsCount}/{rfm.InstallableLimit}");

            var view = _relaysFeed.View("relays");
            if (view.Notice != null) lines.Add($"<i>{MushProtocol.EscapeUnityRichText(view.Notice)}</i>");
            if (view.Data != null) AddRelayBoard(lines, view.Data);
            _relayPane.Say(string.Join("\n", lines));
        }

        private static void AddRelayBoard(List<string> lines, JsonNode board)
        {
            var tariff = board["tariff"];
            if (!board.ContainsKey("tariff")) lines.Add($"Retail tariff: {TacSimFeedWords.Unknown}");
            else if (tariff.IsNull) lines.Add("No paid service composed; operator grants only, no payment charged.");
            else
            {
                if (!tariff.ContainsKey("is_on_sale")) lines.Add($"Paid purchases: {TacSimFeedWords.Unknown}");
                else if (!tariff.Bool("is_on_sale")) lines.Add("Exchange charter capitalization pending; paid purchases unavailable.");
                lines.Add($"<color=#FFEE88>Retail tariff: Standard {TacSimFeedWords.Of(tariff, "standard_text")} / Priority {TacSimFeedWords.Of(tariff, "priority_text")} per {TacSimFeedWords.Of(tariff, "unit_bytes")}-byte unit per recipient copy. New traffic defaults to free Deferred.</color>");
            }

            var speaksFor = board["representation"];
            if (!board.ContainsKey("representation")) lines.Add($"You speak for: {TacSimFeedWords.Unknown}");
            if (speaksFor.IsObject)
            {
                lines.Add($"You speak for {TacSimFeedWords.Of(speaksFor, "organization_name", "an organization")}.");
                if (!speaksFor.Bool("valid", true)) lines.Add($"<color=#FF6E7A>{TacSimFeedWords.Of(speaksFor, "blocked_text", TacSimFeedWords.Unknown)}</color>");
            }

            var links = board["pairs"]["rows"].AsArray();
            if (links == null) lines.Add(TacSimFeedWords.UnknownList);
            else if (links.Count == 0) lines.Add("No public relay service.");
            foreach (var link in links ?? new List<JsonNode>())
            {
                string service = TacSimFeedWords.Of(link, "service", TacSimFeedWords.Unknown);
                string color = service == "served" ? "#66EEAA" : service == "throttled" ? "#FFCC66" : service == TacSimFeedWords.Unknown ? "#8EB0CA" : "#FF6E7A";
                string use = !link.ContainsKey("can_use") ? $" · Whether you can send over this link: {TacSimFeedWords.Unknown}" : link.Bool("can_use") ? string.Empty : " · <color=#FF6E7A>You cannot send over this link.</color>";
                var s = link["schedule"];
                string opens = TacSimFeedWords.Of(s, "window_start_ic_secs");
                string closes = s["window_start_ic_secs"].IsNumber && s["window_duration_ic_secs"].IsNumber
                    ? (s.Long("window_start_ic_secs") + s.Long("window_duration_ic_secs")).ToString()
                    : TacSimFeedWords.Unknown;
                string now = s["window_open"].IsNull ? TacSimFeedWords.Unknown : s.Bool("window_open") ? "open" : "closed";
                lines.Add($"• <color={color}><b>[{service.ToUpperInvariant()}]</b></color> <b>{TacSimFeedWords.Of(link, "pair")}</b> {TacSimFeedWords.Of(link, "state")} <color=#88BBCC>(class: {TacSimFeedWords.Of(link, "service_class", "unavailable")})</color>{use}");
                lines.Add(
                    $"   schedule v{TacSimFeedWords.Of(s, "revision")}; Standard admission {TacSimFeedWords.Of(s, "standard_delay_ic_secs")} IC seconds once per operator; Deferred admission {TacSimFeedWords.Of(s, "deferred_min_ic_secs")}, " +
                    $"window {opens}..{closes} / {TacSimFeedWords.Of(s, "window_period_ic_secs")}, now {now}; aging {TacSimFeedWords.Of(s, "aging_ic_secs")}; maximum {TacSimFeedWords.Of(s, "max_bytes")} bytes; " +
                    $"rate {TacSimFeedWords.Of(s, "rate")} units/IC second; burst {TacSimFeedWords.Of(s, "burst")} units.");
                string why = TacSimFeedWords.Of(link, "service_text", string.Empty);
                if (why.Length > 0) lines.Add($"   <color=#FFCC66>{why}</color>");
            }
            string cut = TacSimFeedWords.CutLine(board["pairs"]);
            if (cut != null) lines.Add(cut);
        }

        private void RefreshQuartersAndRelayUi()
        {
            var snap = _quartersRelay.Snapshot;

            if (_homeSummaryText != null)
            {
                if (snap.Tenancies.Count == 0)
                {
                    _homeSummaryText.text = !string.IsNullOrEmpty(snap.HomeNotice)
                        ? MushProtocol.EscapeUnityRichText(snap.HomeNotice)
                        : "Click REFRESH to inspect your residence tenancy and guest list.";
                }
                else
                {
                    var sb = new StringBuilder(256);
                    for (int i = 0; i < snap.Tenancies.Count; i++)
                    {
                        var t = snap.Tenancies[i];
                        if (t.IsGuestOnly)
                        {
                            sb.AppendLine($"• <b>{MushProtocol.EscapeUnityRichText(t.PropertyName)}</b> <color=#88CCEE>[GUEST]</color>");
                        }
                        else
                        {
                            sb.AppendLine($"• <b>{MushProtocol.EscapeUnityRichText(t.PropertyName)}</b> <color=#66EEAA>[#{t.TenancyId} · {MushProtocol.EscapeUnityRichText(t.Status.ToUpperInvariant())}]</color>");
                            if (t.Tenants.Count > 0)
                                sb.AppendLine($"   Tenants: {MushProtocol.EscapeUnityRichText(string.Join(", ", t.Tenants))}");
                            sb.AppendLine($"   Guests: {(t.Guests.Count > 0 ? MushProtocol.EscapeUnityRichText(string.Join(", ", t.Guests)) : "none")}");
                            if (!string.IsNullOrEmpty(t.PendingNotice))
                                sb.AppendLine($"   <color=#FFCC66>Notice: {MushProtocol.EscapeUnityRichText(t.PendingNotice)}</color>");
                        }
                    }
                    _homeSummaryText.text = sb.ToString().TrimEnd();
                }
            }
            if (_homeLeaveBtn != null)
            {
                int leases = OwnedTenancies().Count;
                var home = ChosenTenancy();
                _homeLeaveBtn.interactable = home != null;
                _homeGuestAddBtn.interactable = home != null || leases == 0;
                _homeGuestRemoveBtn.interactable = home != null || leases == 0;
                _homePickBtn.interactable = leases > 1;
                _homePickBtnLabel.text = home != null ? HomeName(home) : (leases > 1 ? $"CHOOSE A HOME ({leases})" : "NO HOME");
            }

        }

        /// <summary>The stations that the player has a seat at.</summary>
        private void RefreshBilletsUi()
        {
            var view = _billetsFeed.View("stations");
            _billetRows?.Draw(TacSimSquadFeeds.BilletCards(view.Data), TacSimSquadFeeds.ListLine(view, "You hold no billets."));
        }

        private void RefreshPartyUi()
        {
            if (_partyRows == null) return;
            var parties = _partyFeed.View("parties");
            var invitations = _partyFeed.View("invitations");
            _sentParty.Settle(parties);
            _sentInvite.Settle(parties);
            _sentRole.Settle(parties);

            var cards = TacSimSquadFeeds.InvitationCards(invitations);
            // `+party` says nothing of invitations when there is none.
            string line = invitations.Data != null && invitations.Data["rows"].IsArray ? TacSimFeedWords.CutLine(invitations.Data) : TacSimSquadFeeds.ListLine(invitations, null);
            if (line != null && parties.Data != null) cards.Add(new TacSimActCard($"Invitations: {MushProtocol.EscapeUnityRichText(line)}"));

            var target = TargetParty();
            cards.AddRange(TacSimSquadFeeds.PartyCards(parties, target.Str("id", string.Empty), id =>
            {
                _selectedPartyId = id;
                RefreshPartyUi();
            }));
            var create = parties.Frame != null ? PortGateButton.From(parties.Frame, "can_create") : default;
            if (create.Reason != null) cards.Add(new TacSimActCard($"Form Party: {MushProtocol.EscapeUnityRichText(create.Reason)}"));
            _partyRows.Draw(cards, TacSimSquadFeeds.ListLine(parties, "You are not in a party."));

            _partyCreateBtn.interactable = create.Interactable && !_sentParty.IsOut(parties);
            _partyInviteBtn.interactable = TacSimSquadFeeds.Invite(target).IsOn && !_sentInvite.IsOut(parties);
            _partyRoleBtn.interactable = TacSimSquadFeeds.SetRole(target).IsOn && !_sentRole.IsOut(parties);

            // An answer tells the time at which it was made, so its times are reckoned once, when it comes.
            if (parties.Frame == null || invitations.Frame == null) return;
            if (ReferenceEquals(parties.Frame, _partyTimesOf.Parties) && ReferenceEquals(invitations.Frame, _partyTimesOf.Invitations)) return;
            _partyTimesOf = (parties.Frame, invitations.Frame);
            // The newer of the two answers has the clock of now.
            var newer = parties.Frame.Long("now_utc") > invitations.Frame.Long("now_utc") ? parties.Frame : invitations.Frame;
            double? next = TacSimSquadFeeds.NextExpiry(parties.Data, invitations.Data, newer);
            _askPartyAt = next.HasValue ? Time.unscaledTime + (float)next.Value : float.MaxValue;
        }

        /// <summary>The receipts of the player's private sales, and a report of the other side from its gate.</summary>
        private void RefreshSalesUi()
        {
            if (_lawRows == null) return;
            var view = _salesFeed.View("law_receipts");
            var rows = TacSimFeedWords.Rows(view.Data);
            _lawPreviewBanner.SetActive(false);
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                var slot = LawRow(i);
                string role = r.Str("role");
                string did = role == "buyer" ? "Bought" : role == "seller" ? "Sold" : "Unknown";
                string id = TacSimFeedWords.Of(r, "quote_id");
                string other = r["counterparty"].Str("name");
                bool toldPrice = !string.IsNullOrEmpty(other) && r["hands_over_goods"].Kind == JsonKind.Bool;
                slot.Command = TacSimSquadAndLogCommands.BuildLawReportCommand(r.Str("quote_id"));
                slot.Names = $"reports {other} for sale #{id}.{(r.Bool("hands_over_goods") ? " You hand over the goods you bought." : string.Empty)}";

                var report = PortGateButton.From(r, "can_report");
                // Nobody gives up what they were not told of (Q-53-7).
                if (report.Interactable && !toldPrice) report = report.Off("The server did not say what the report does.");
                slot.ReportBtn.gameObject.SetActive(report.Offered);
                slot.ReportBtn.interactable = report.Interactable;
                slot.ReportBtnLabel.text = "FILE REPORT";
                _twice.Redrawn(slot.Command, slot.Names, waits => ShowReportWaits(slot, waits));

                string good = TacSimFeedWords.Of(r, "good").Replace('_', ' ');
                string reported = r.Bool("is_reported") ? " <color=#77EEAA>[REPORTED]</color>" : string.Empty;
                string port = TacSimFeedWords.Of(r, "port_name", TacSimFeedWords.Of(r, "venue"));
                string age = view.Frame["now_ic"].IsNumber && r["at_ic"].IsNumber
                    ? $"{TacSimFeedWords.Ago(r["at_ic"], view.Frame.Long("now_ic"))} (IC)"
                    : TacSimFeedWords.Unknown;
                slot.Label.text = $"<b>Sale #{id}</b> — {did} {TacSimFeedWords.Of(r, "quantity")} {good}{reported}\nAt {port} · Age {age}{Why(report.Reason)}";
                SetRowHeight(slot.Root, 2 + LinesOf(report.Reason, 55));
                slot.Root.SetActive(true);
            }
            for (int i = rows.Count; i < _lawPool.Count; i++) _lawPool[i].Root.SetActive(false);
            ShowListLine(_lawEmptyText, TacSimFeedWords.ListLine(view, "You hold no receipts of private sales of restricted goods."));
        }

        /// <summary>
        /// The player's notes. Staff can have written the words of one: they are shown, and nothing is read from them.
        /// </summary>
        private void RefreshNotesUi()
        {
            if (_noteRows == null) return;
            var view = _notesFeed.View("notes");
            _sentNote.Settle(view);
            _noteSaveBtn.interactable = !_sentNote.IsOut(view);
            var rows = TacSimFeedWords.Rows(view.Data);
            for (int i = 0; i < rows.Count; i++)
            {
                var n = rows[i];
                var slot = NoteRow(i);
                slot.Category = n.Str("category");
                slot.Words = n.Str("text");
                var edit = PortGateButton.From(n, "can_edit");
                // A new text takes the place of the old one, so nobody writes over what they cannot read.
                if (edit.Interactable && n["text"].Kind != JsonKind.String) edit = edit.Off("The server did not say what is in it.");
                var erase = PortGateButton.From(n, "can_delete");
                slot.EditBtn.gameObject.SetActive(edit.Offered);
                slot.EditBtn.interactable = edit.Interactable;
                slot.DeleteBtn.gameObject.SetActive(erase.Offered);
                slot.DeleteBtn.interactable = erase.Interactable;
                ShowDeleteWaits(slot, false);
                _twice.Redrawn(TacSimSquadAndLogCommands.BuildNoteDeleteCommand(slot.Category), slot.Category, waits => ShowDeleteWaits(slot, waits));

                string approval = n["is_approved"].Kind != JsonKind.Bool ? "<color=#8EB0CA>[APPROVAL UNKNOWN]</color>"
                    : n.Bool("is_approved") ? "<color=#66EEAA>[APPROVED]</color>" : "<color=#FFCC66>[UNAPPROVED]</color>";
                string words = TacSimFeedWords.Of(n, "text");
                if (words.Length > NoteCharsShown) words = words.Substring(0, NoteCharsShown) + "…";
                string eraseReason = erase.Reason == edit.Reason ? null : erase.Reason;
                slot.Label.text = $"<b>{TacSimFeedWords.Of(n, "category")}</b> {approval}  {words}{Why(edit.Reason)}{Why(eraseReason)}";
                SetRowHeight(slot.Root, LinesOf(words, 115) + LinesOf(edit.Reason, 115) + LinesOf(eraseReason, 115));
                slot.Root.SetActive(true);
            }
            for (int i = rows.Count; i < _notePool.Count; i++) _notePool[i].Root.SetActive(false);
            ShowListLine(_notesEmptyText, TacSimFeedWords.ListLine(view, "You have no notes."));
        }

        /// <summary>One label draws some 16,000 characters. EDIT puts all of a longer note into the box.</summary>
        private const int NoteCharsShown = 12000;

        /// <summary>Why a button is off, in a line of its own.</summary>
        private static string Why(string reason) =>
            reason == null ? string.Empty : $"\n<color=#FFCC66>{MushProtocol.EscapeUnityRichText(reason)}</color>";

        /// <summary>About how many lines it takes, when so many characters go on one.</summary>
        private static int LinesOf(string text, int across) =>
            text == null ? 0 : text.Split('\n').Sum(line => 1 + line.Length / across);

        private static void SetRowHeight(GameObject row, int lines) =>
            row.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, Mathf.Max(30f, 8f + 13f * lines));

        private static void ShowListLine(Text label, string line)
        {
            label.text = line ?? string.Empty;
            label.gameObject.SetActive(line != null);
        }

        private void RefreshWhoUi()
        {
            if (_whoSummaryText != null)
                _whoSummaryText.text = $"{_whoEntries.Count} pilot{(_whoEntries.Count == 1 ? "" : "s")} connected on grid";

            for (int i = 0; i < _whoPool.Count; i++)
            {
                var row = _whoPool[i];
                if (i < _whoEntries.Count)
                {
                    var e = _whoEntries[i];
                    row.BoundName = e.Name;
                    string alias = !string.IsNullOrEmpty(e.Alias) ? $" ({MushProtocol.EscapeUnityRichText(e.Alias)})" : string.Empty;
                    string doing = !string.IsNullOrEmpty(e.Doing) ? $"  <color=#88B8D8>— {MushProtocol.EscapeUnityRichText(e.Doing)}</color>" : string.Empty;
                    row.Label.text = $"<b>{MushProtocol.EscapeUnityRichText(e.Name)}</b>{alias}  <color=#66EEAA>[On {FormatDurationShort(e.ConnSeconds)} · Idle {FormatDurationShort(e.IdleSeconds)}]</color>{doing}";
                    row.Root.SetActive(true);
                }
                else
                {
                    row.BoundName = null;
                    row.Root.SetActive(false);
                }
            }
        }

        private void RefreshMailUi()
        {
            if (_mailFolderStatusText != null)
            {
                string unreadBadge = UnreadMailCount > 0 ? $"  |  <color=#FFCC55>{UnreadMailCount} UNREAD</color>" : string.Empty;
                _mailFolderStatusText.supportRichText = true;
                _mailFolderStatusText.text = $"FOLDER: <b>{_activeMailFolder.ToUpperInvariant()}</b> ({_mailEntries.Count}){unreadBadge}  |  {_mailQuotaLabel}";
            }

            for (int i = 0; i < _mailPool.Count; i++)
            {
                var row = _mailPool[i];
                if (i < _mailEntries.Count)
                {
                    var e = _mailEntries[i];
                    row.BoundId = e.Id;
                    bool unread = !string.Equals(e.Status, "read", StringComparison.OrdinalIgnoreCase);
                    bool urgent = string.Equals(e.Status, "urgent", StringComparison.OrdinalIgnoreCase);
                    row.Bg.color = unread
                        ? new Color(0.11f, 0.22f, 0.34f, 0.96f)
                        : new Color(0.05f, 0.10f, 0.16f, 0.90f);
                    string prefix = urgent ? "<color=#FF6655>[!]</color> " : (unread ? "<color=#66FFAA>[NEW]</color> " : "");
                    row.Label.text = $"{prefix}<b>#{e.Index}</b> {MushProtocol.EscapeUnityRichText(e.FromName)}: {MushProtocol.EscapeUnityRichText(e.Subject)}";
                    row.Root.SetActive(true);
                }
                else
                {
                    row.BoundId = 0;
                    row.Root.SetActive(false);
                }
            }
        }

        private void RefreshChannelsUi()
        {
            for (int i = 0; i < _chanPool.Count; i++)
            {
                var row = _chanPool[i];
                if (i < _channels.Count)
                {
                    var c = _channels[i];
                    row.BoundName = c.Name;
                    row.BoundAlias = c.Alias;
                    row.BoundGagged = c.Gagged;
                    bool selected = string.Equals(c.Name, _selectedChannelName, StringComparison.OrdinalIgnoreCase);
                    row.Bg.color = selected
                        ? new Color(0.16f, 0.44f, 0.60f, 0.98f)
                        : new Color(0.06f, 0.12f, 0.19f, 0.90f);
                    string scopeTag = c.IsIc ? "<color=#66FFAA>[IC]</color>" : "<color=#88CCFF>[OOC]</color>";
                    string unreadTag = c.UnreadCount > 0 ? $" <color=#FFCC55>({c.UnreadCount})</color>" : string.Empty;
                    string gagTag = c.Gagged ? " <color=#FF7766>(GAGGED)</color>" : string.Empty;
                    row.Label.text = $"{scopeTag} {MushProtocol.EscapeUnityRichText(c.Name)} ({MushProtocol.EscapeUnityRichText(c.Alias)}){unreadTag}{gagTag}";
                    if (row.GagBtnLabel != null)
                        row.GagBtnLabel.text = c.Gagged ? "UNGAG" : "GAG";
                    row.Root.SetActive(true);
                }
                else
                {
                    row.BoundName = null;
                    row.BoundAlias = null;
                    row.Root.SetActive(false);
                }
            }

            var active = FindChannel(_selectedChannelName);
            if (_activeChanHeaderText != null)
            {
                string logBadge = active != null && active.Logged ? " · LOGGED" : string.Empty;
                _activeChanHeaderText.text = active != null
                    ? $"{(active.IsIc ? "IC" : "OOC")} CHANNEL: {active.Name.ToUpperInvariant()}  (verb: {active.Alias}{logBadge})"
                    : "No channels joined — click LIST ALL (clist) or join below.";
            }
            if (_channelTranscriptText != null)
            {
                if (active != null && active.RecentLines.Count > 0)
                    _channelTranscriptText.text = string.Join("\n", active.RecentLines);
                else
                    _channelTranscriptText.text = active != null
                        ? $"<color=#88AAC8>Connected to {MushProtocol.EscapeUnityRichText(active.Name)}. Type below to transmit via '{MushProtocol.EscapeUnityRichText(active.Alias)}'.</color>"
                        : "<color=#88AAC8>Join a channel via addcom to start talking.</color>";
            }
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

        private InputField CreateInputField(Transform parent, string placeholder, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
        {
            var go = CreatePanel(parent, "SocialInput", aMin, aMax, oMin, oMax, new Color(0.08f, 0.14f, 0.22f, 0.96f));
            TacSimUiTheme.ApplyInputChrome(go.GetComponent<Image>(), new Color(0.08f, 0.14f, 0.22f, 0.96f));
            var input = TacSimTextFields.AddTo(go);
            var ph = CreateText(go.transform, placeholder, 11, FontStyle.Italic, TextAnchor.MiddleLeft, new Color(0.50f, 0.64f, 0.76f));
            SetRect(ph.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 2f), new Vector2(-8f, -2f));
            var val = CreateText(go.transform, string.Empty, 12, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
            SetRect(val.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 2f), new Vector2(-8f, -2f));
            input.placeholder = ph;
            input.textComponent = val;
            return input;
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
