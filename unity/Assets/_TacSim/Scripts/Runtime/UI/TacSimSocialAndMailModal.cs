using System;
using System.Collections.Generic;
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
        private const int MaxPartyRows = 3;
        private const int MaxInviteRows = 2;
        private const int MaxLawRows = 4;
        private const int MaxNoteRows = 4;
        private const int MaxBilletRows = 4;
        private const int MaxRelayLinkRows = 4;
        private const int MaxRouteRows = 4;
        private const int MaxCheckpointRows = 3;
        private const int MaxSeatRows = 4;
        private const int MaxEnvelopeRows = 4;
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
            public bool BoundCanAck;
        }

        private sealed class PooledBilletRow
        {
            public GameObject Root;
            public Text Label;
            public Button ActionBtn;
            public Text ActionBtnLabel;
            public string BoundUnit;
            public string BoundStation;
            public bool BoundFocused;
            public bool BoundProxy;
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

        private sealed class PooledPartyCard
        {
            public GameObject Root;
            public Image Bg;
            public Text Label;
            public Button SelectBtn;
            public Text SelectBtnLabel;
            public Button LeaveBtn;
            public Button DisbandBtn;
            public string BoundPartyId;
        }

        private sealed class PooledInviteCard
        {
            public GameObject Root;
            public Text Label;
            public Button AcceptBtn;
            public Button DeclineBtn;
            public string BoundPartyId;
        }

        private sealed class PooledLawRow
        {
            public GameObject Root;
            public Text Label;
            public Button PreviewBtn;
            public string BoundQuoteId;
        }

        private sealed class PooledNoteRow
        {
            public GameObject Root;
            public Text Label;
            public Button DeleteBtn;
            public string BoundCategory;
        }

        private sealed class PooledMailRow
        {
            public GameObject Root;
            public Image Bg;
            public Text Label;
            public Button ReadBtn;
            public Button DeleteBtn;
            public int BoundIndex;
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

        private Font _font;
        private GameObject _modalRoot;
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

        // Tab 3 & 4: Wave P Party/Squad, Black Box, Law Receipts & Captain's Notes
        private readonly TacSimSquadAndLogState _squadState = new TacSimSquadAndLogState();
        private string _activeHullId = string.Empty;
        private InputField _partyCreateInput;
        private InputField _partyInviteInput;
        private InputField _partyRoleWhoInput;
        private InputField _partyRoleLabelInput;
        private Text _partyEmptyText;
        private readonly List<PooledInviteCard> _invitePool = new List<PooledInviteCard>(MaxInviteRows);
        private readonly List<PooledPartyCard> _partyPool = new List<PooledPartyCard>(MaxPartyRows);

        private Text _blackBoxText;
        private Text _lawEmptyText;
        private GameObject _lawPreviewBanner;
        private Text _lawPreviewText;
        private readonly List<PooledLawRow> _lawPool = new List<PooledLawRow>(MaxLawRows);
        private InputField _noteCatInput;
        private InputField _noteBodyInput;
        private Text _notesEmptyText;
        private readonly List<PooledNoteRow> _notePool = new List<PooledNoteRow>(MaxNoteRows);

        // Tab 5: Wave Q Quarters, Control Billets & Corridor Relay Network
        private readonly TacSimQuartersAndRelayState _quartersRelay = new TacSimQuartersAndRelayState();
        private Text _homeSummaryText;
        private InputField _homeGuestInput;
        private Button _homeLeaveBtn;
        private Text _homeLeaveBtnLabel;
        private bool _armedHomeLeave;
        private Text _billetsEmptyText;
        private readonly List<PooledBilletRow> _billetPool = new List<PooledBilletRow>(MaxBilletRows);
        private Text _relayBoardText;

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
        private Text _standingOrdersText;
        private InputField _orderRecipientInput;
        private InputField _orderBodyInput;
        private Text _envelopesEmptyText;
        private readonly List<PooledEnvelopeRow> _envelopePool = new List<PooledEnvelopeRow>(MaxEnvelopeRows);

        // Wave U: Lunar Relay Foundry (+relaypair), Mobile Relay Fleet (+relayfleet) & Operation Muster (+muster)
        private readonly TacSimRelayFoundryAndMusterState _relayFoundryMuster = new TacSimRelayFoundryAndMusterState();
        private InputField _musterOpInput;
        private Text _musterSummaryText;
        private Button _musterLockBtn;
        private Text _musterLockBtnLabel;
        private bool _armedMusterLock;

        public bool IsOpen => _modalRoot != null && _modalRoot.activeSelf;
        public SocialModalTab ActiveTab { get; private set; } = SocialModalTab.OnlineWho;
        public int UnreadMailCount { get; private set; }
        public int OnlinePilotCount => _whoEntries.Count;
        public int MailEntryCount => _mailEntries.Count;
        public int ChannelCount => _channels.Count;
        public string ActiveMailFolder => _activeMailFolder;
        public string SelectedChannelName => _selectedChannelName;
        public SquadAndLogSnapshot SquadState => _squadState.Snapshot;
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
        public bool ClickRouteDepartForTests(int index)
        {
            if (index < 0 || index >= _routePool.Count || _routePool[index].Root == null || !_routePool[index].Root.activeSelf)
                return false;
            var slot = _routePool[index];
            string cmd = TacSimTravelSeatsOrdersState.BuildTravelDepartCommand(slot.BoundPlace, slot.BoundStranded ? null : slot.BoundMode);
            if (string.IsNullOrEmpty(cmd)) return false;
            OnCommandRequested?.Invoke(cmd);
            return true;
        }
        public bool ClickCheckpointWatchForTests(int index)
        {
            if (index < 0 || index >= _checkpointPool.Count || _checkpointPool[index].Root == null || !_checkpointPool[index].Root.activeSelf)
                return false;
            string cmd = TacSimTravelSeatsOrdersState.BuildStakeoutStartCommand(_checkpointPool[index].BoundCheckpoint);
            if (string.IsNullOrEmpty(cmd)) return false;
            OnCommandRequested?.Invoke(cmd);
            return true;
        }
        public bool ClickSeatPrimaryForTests(int index)
        {
            if (index < 0 || index >= _seatPool.Count || _seatPool[index].Root == null || !_seatPool[index].Root.activeSelf)
                return false;
            var slot = _seatPool[index];
            string cmd = slot.BoundTaken
                ? TacSimTravelSeatsOrdersState.BuildSeatActivateCommand(slot.BoundOpId, slot.BoundSeatId)
                : TacSimTravelSeatsOrdersState.BuildSeatAcceptCommand(slot.BoundOpId, slot.BoundSeatId);
            if (string.IsNullOrEmpty(cmd)) return false;
            OnCommandRequested?.Invoke(cmd);
            return true;
        }
        public bool ClickEnvelopeAckForTests(int index)
        {
            if (index < 0 || index >= _envelopePool.Count || _envelopePool[index].Root == null || !_envelopePool[index].Root.activeSelf)
                return false;
            var slot = _envelopePool[index];
            if (!slot.BoundCanAck) return false;
            string cmd = TacSimTravelSeatsOrdersState.BuildOrderAckCommand(slot.BoundEnvelopeId);
            if (string.IsNullOrEmpty(cmd)) return false;
            OnCommandRequested?.Invoke(cmd);
            return true;
        }
        public string HomeSummarySnapshot => _homeSummaryText != null ? _homeSummaryText.text : string.Empty;
        public string RelayBoardSnapshot => _relayBoardText != null ? _relayBoardText.text : string.Empty;
        public int VisibleBilletRowCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _billetPool.Count; i++)
                    if (_billetPool[i].Root != null && _billetPool[i].Root.activeSelf) n++;
                return n;
            }
        }
        public bool ClickBilletActionForTests(int index)
        {
            if (index < 0 || index >= _billetPool.Count || _billetPool[index].Root == null || !_billetPool[index].Root.activeSelf)
                return false;
            var slot = _billetPool[index];
            string cmd = slot.BoundFocused
                ? TacSimQuartersAndRelayState.BuildReleaseFocusCommand(slot.BoundProxy)
                : TacSimQuartersAndRelayState.BuildFocusCommand(slot.BoundUnit, slot.BoundStation);
            if (string.IsNullOrEmpty(cmd)) return false;
            OnCommandRequested?.Invoke(cmd);
            return true;
        }
        public bool TriggerHomeLeaveClickForTests()
        {
            HandleHomeLeaveClicked();
            return true;
        }
        public string BlackBoxSnapshot => _blackBoxText != null ? _blackBoxText.text : string.Empty;
        public bool IsLawPreviewVisible => _lawPreviewBanner != null && _lawPreviewBanner.activeSelf;

        public int VisiblePartyCardCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _partyPool.Count; i++)
                    if (_partyPool[i].Root != null && _partyPool[i].Root.activeSelf) n++;
                return n;
            }
        }

        public int VisibleInviteCardCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _invitePool.Count; i++)
                    if (_invitePool[i].Root != null && _invitePool[i].Root.activeSelf) n++;
                return n;
            }
        }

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
            string cmd = TacSimSquadAndLogState.BuildPartyInviteCommand(_whoPool[index].BoundName);
            if (string.IsNullOrEmpty(cmd)) return false;
            OnCommandRequested?.Invoke(cmd);
            return true;
        }

        public bool ClickInviteAcceptForTests(int index)
        {
            if (index < 0 || index >= _invitePool.Count || _invitePool[index].Root == null || !_invitePool[index].Root.activeSelf)
                return false;
            string cmd = TacSimSquadAndLogState.BuildPartyAcceptCommand(_invitePool[index].BoundPartyId);
            if (string.IsNullOrEmpty(cmd)) return false;
            OnCommandRequested?.Invoke(cmd);
            return true;
        }

        public bool ClickLawPreviewForTests(int index)
        {
            if (index < 0 || index >= _lawPool.Count || _lawPool[index].Root == null || !_lawPool[index].Root.activeSelf)
                return false;
            string cmd = TacSimSquadAndLogState.BuildLawReportCommand(_lawPool[index].BoundQuoteId, confirm: false);
            if (string.IsNullOrEmpty(cmd)) return false;
            _squadState.PrepareLawReportPreview(_lawPool[index].BoundQuoteId);
            OnCommandRequested?.Invoke(cmd);
            return true;
        }

        public bool ClickLawConfirmForTests()
        {
            string cmd = TacSimSquadAndLogState.BuildLawReportCommand(_squadState.Snapshot.PendingReportPreviewQuote, confirm: true);
            if (string.IsNullOrEmpty(cmd)) return false;
            OnCommandRequested?.Invoke(cmd);
            return true;
        }

        public bool ClickNoteDeleteForTests(int index)
        {
            if (index < 0 || index >= _notePool.Count || _notePool[index].Root == null || !_notePool[index].Root.activeSelf)
                return false;
            string cmd = TacSimSquadAndLogState.BuildNoteDeleteCommand("me", _notePool[index].BoundCategory);
            if (string.IsNullOrEmpty(cmd)) return false;
            OnCommandRequested?.Invoke(cmd);
            return true;
        }

        public void SetActiveHullId(string hullId)
        {
            _activeHullId = hullId ?? string.Empty;
        }

        public bool IsAnyInputFocused
        {
            get
            {
                if (!IsOpen) return false;
                return (_mailToInput != null && _mailToInput.isFocused) ||
                       (_mailSubjInput != null && _mailSubjInput.isFocused) ||
                       (_mailBodyInput != null && _mailBodyInput.isFocused) ||
                       (_chanSpeakInput != null && _chanSpeakInput.isFocused) ||
                       (_chanJoinAliasInput != null && _chanJoinAliasInput.isFocused) ||
                       (_chanJoinNameInput != null && _chanJoinNameInput.isFocused) ||
                       (_partyCreateInput != null && _partyCreateInput.isFocused) ||
                       (_partyInviteInput != null && _partyInviteInput.isFocused) ||
                       (_partyRoleWhoInput != null && _partyRoleWhoInput.isFocused) ||
                       (_partyRoleLabelInput != null && _partyRoleLabelInput.isFocused) ||
                       (_noteCatInput != null && _noteCatInput.isFocused) ||
                       (_noteBodyInput != null && _noteBodyInput.isFocused) ||
                       (_homeGuestInput != null && _homeGuestInput.isFocused) ||
                       (_interceptTargetInput != null && _interceptTargetInput.isFocused) ||
                       (_orderRecipientInput != null && _orderRecipientInput.isFocused) ||
                       (_orderBodyInput != null && _orderBodyInput.isFocused) ||
                       (_musterOpInput != null && _musterOpInput.isFocused);
            }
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

        public void BuildModal(Transform parent, Font sharedFont)
        {
            _font = sharedFont != null ? sharedFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _tabImages.Clear();
            _whoPool.Clear();
            _mailPool.Clear();
            _chanPool.Clear();
            _invitePool.Clear();
            _partyPool.Clear();
            _lawPool.Clear();
            _notePool.Clear();
            _billetPool.Clear();
            _routePool.Clear();
            _checkpointPool.Clear();
            _seatPool.Clear();
            _envelopePool.Clear();

            _modalRoot = CreatePanel(
                parent,
                "SocialMailCommsModal",
                new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f),
                new Vector2(-470f, -305f),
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

            SelectTab(SocialModalTab.OnlineWho, autoRefresh: false);
            _modalRoot.SetActive(false);
        }

        private void BuildWhoTab(Transform parent)
        {
            var body = CreatePanel(parent, "TabOnlineWho", Vector2.zero, Vector2.one, new Vector2(16f, 14f), new Vector2(-16f, -88f), new Color(0.04f, 0.08f, 0.13f, 0.88f));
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
                    string cmd = TacSimSquadAndLogState.BuildPartyInviteCommand(row.BoundName);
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
            var body = CreatePanel(parent, "TabMail", Vector2.zero, Vector2.one, new Vector2(16f, 14f), new Vector2(-16f, -88f), new Color(0.04f, 0.08f, 0.13f, 0.88f));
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
                    if (row.BoundIndex <= 0) return;
                    _mailReaderLines.Clear();
                    _mailCaptureUntilUnscaled = Time.unscaledTime + 4.0f;
                    OnCommandRequested?.Invoke($"@mail {row.BoundIndex}");
                    OnRefreshMailRequested?.Invoke(_activeMailFolder);
                });
                SetRect(row.ReadBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-98f, 2f), new Vector2(-50f, -2f));

                row.DeleteBtn = CreateButton(rowGo.transform, "DEL", new Color(0.44f, 0.18f, 0.20f), () =>
                {
                    if (row.BoundIndex <= 0) return;
                    OnCommandRequested?.Invoke($"@mail/delete {row.BoundIndex}");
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
            var body = CreatePanel(parent, "TabChannels", Vector2.zero, Vector2.one, new Vector2(16f, 14f), new Vector2(-16f, -88f), new Color(0.04f, 0.08f, 0.13f, 0.88f));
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
            var body = CreatePanel(parent, "TabPartySquad", Vector2.zero, Vector2.one, new Vector2(16f, 14f), new Vector2(-16f, -88f), new Color(0.04f, 0.08f, 0.13f, 0.88f));
            _tabBodies[3] = body;

            // Top bar: Form Party + Refresh
            _partyCreateInput = CreateInputField(body.transform, "New party / convoy name (e.g. Stickney Escort)...", new Vector2(0f, 1f), new Vector2(0.68f, 1f), new Vector2(10f, -38f), new Vector2(-4f, -8f));
            var createBtn = CreateButton(body.transform, "FORM PARTY", new Color(0.14f, 0.48f, 0.38f), SubmitCreateParty);
            SetRect(createBtn.GetComponent<RectTransform>(), new Vector2(0.69f, 1f), new Vector2(0.84f, 1f), new Vector2(2f, -38f), new Vector2(-2f, -8f));
            var refBtn = CreateButton(body.transform, "REFRESH", new Color(0.14f, 0.36f, 0.48f), RequestPartyRefresh);
            SetRect(refBtn.GetComponent<RectTransform>(), new Vector2(0.85f, 1f), new Vector2(1f, 1f), new Vector2(2f, -38f), new Vector2(-10f, -8f));

            // Middle: Pending Invitations + Active Parties
            var listPane = CreatePanel(body.transform, "PartyListPane", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(10f, 86f), new Vector2(-10f, -44f), new Color(0.02f, 0.05f, 0.09f, 0.90f));
            var vlg = listPane.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 6f;
            vlg.padding = new RectOffset(8, 8, 8, 8);
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            for (int i = 0; i < MaxInviteRows; i++)
            {
                var card = new PooledInviteCard();
                var go = CreatePanel(listPane.transform, "InviteCard_" + i, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.08f, 0.22f, 0.26f, 0.95f));
                go.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 40f);
                var lbl = CreateText(go.transform, string.Empty, 12, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                lbl.supportRichText = true;
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-168f, -2f));
                card.AcceptBtn = CreateButton(go.transform, "ACCEPT", new Color(0.14f, 0.50f, 0.38f), () =>
                {
                    string cmd = TacSimSquadAndLogState.BuildPartyAcceptCommand(card.BoundPartyId);
                    if (!string.IsNullOrEmpty(cmd))
                    {
                        OnCommandRequested?.Invoke(cmd);
                        RequestPartyRefresh();
                    }
                });
                SetRect(card.AcceptBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-160f, 5f), new Vector2(-84f, -5f));
                card.DeclineBtn = CreateButton(go.transform, "DECLINE", new Color(0.48f, 0.18f, 0.20f), () =>
                {
                    string cmd = TacSimSquadAndLogState.BuildPartyDeclineCommand(card.BoundPartyId);
                    if (!string.IsNullOrEmpty(cmd))
                    {
                        OnCommandRequested?.Invoke(cmd);
                        RequestPartyRefresh();
                    }
                });
                SetRect(card.DeclineBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-80f, 5f), new Vector2(-6f, -5f));
                card.Root = go;
                card.Label = lbl;
                go.SetActive(false);
                _invitePool.Add(card);
            }

            for (int i = 0; i < MaxPartyRows; i++)
            {
                var card = new PooledPartyCard();
                var go = CreatePanel(listPane.transform, "PartyCard_" + i, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.06f, 0.13f, 0.21f, 0.95f));
                go.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 64f);
                var lbl = CreateText(go.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                lbl.supportRichText = true;
                lbl.horizontalOverflow = HorizontalWrapMode.Wrap;
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 4f), new Vector2(-240f, -4f));
                card.SelectBtn = CreateButton(go.transform, "SELECT", new Color(0.14f, 0.34f, 0.46f), () =>
                {
                    if (!string.IsNullOrEmpty(card.BoundPartyId))
                    {
                        _selectedPartyId = card.BoundPartyId;
                        RefreshUi();
                    }
                });
                card.SelectBtnLabel = card.SelectBtn.GetComponentInChildren<Text>();
                SetRect(card.SelectBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-234f, 14f), new Vector2(-164f, -14f));
                card.LeaveBtn = CreateButton(go.transform, "LEAVE", new Color(0.36f, 0.28f, 0.14f), () =>
                {
                    string pid = card.BoundPartyId;
                    string cmd = TacSimSquadAndLogState.BuildPartyLeaveCommand(pid);
                    if (string.IsNullOrEmpty(cmd)) return;
                    if (!ConsumeOrArmConfirm($"party_leave:{pid}", card.LeaveBtn, "LEAVE", "CONFIRM LEAVE"))
                        return;
                    OnCommandRequested?.Invoke(cmd);
                    RequestPartyRefresh();
                });
                SetRect(card.LeaveBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-160f, 14f), new Vector2(-86f, -14f));
                card.DisbandBtn = CreateButton(go.transform, "DISBAND", new Color(0.50f, 0.18f, 0.20f), () =>
                {
                    string pid = card.BoundPartyId;
                    string cmd = TacSimSquadAndLogState.BuildPartyDisbandCommand(pid);
                    if (string.IsNullOrEmpty(cmd)) return;
                    if (!ConsumeOrArmConfirm($"party_disband:{pid}", card.DisbandBtn, "DISBAND", "CONFIRM DISBAND"))
                        return;
                    OnCommandRequested?.Invoke(cmd);
                    RequestPartyRefresh();
                });
                SetRect(card.DisbandBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-82f, 14f), new Vector2(-6f, -14f));
                card.Root = go;
                card.Bg = go.GetComponent<Image>();
                card.Label = lbl;
                go.SetActive(false);
                _partyPool.Add(card);
            }

            _partyEmptyText = CreateText(listPane.transform, "You are not currently in a party. Form a squadron above or accept an invitation.", 12, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.65f, 0.78f, 0.88f));
            _partyEmptyText.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 34f);

            // Bottom bar: Invite Pilot & Assign Role
            var ctrlBar = CreatePanel(body.transform, "PartyControlBar", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(10f, 8f), new Vector2(-10f, 80f), new Color(0.05f, 0.10f, 0.16f, 0.94f));
            _partyInviteInput = CreateInputField(ctrlBar.transform, "Pilot name to invite or kick...", new Vector2(0f, 0.52f), new Vector2(0.56f, 1f), new Vector2(8f, 3f), new Vector2(-4f, -4f));
            _partyInviteBtn = CreateButton(ctrlBar.transform, "INVITE", new Color(0.14f, 0.48f, 0.38f), SubmitInvitePilot);
            SetRect(_partyInviteBtn.GetComponent<RectTransform>(), new Vector2(0.57f, 0.52f), new Vector2(0.71f, 1f), new Vector2(2f, 3f), new Vector2(-2f, -4f));
            _partyUninviteBtn = CreateButton(ctrlBar.transform, "UNINVITE", new Color(0.32f, 0.28f, 0.40f), SubmitUninvitePilot);
            SetRect(_partyUninviteBtn.GetComponent<RectTransform>(), new Vector2(0.72f, 0.52f), new Vector2(0.86f, 1f), new Vector2(2f, 3f), new Vector2(-2f, -4f));
            _partyKickBtn = CreateButton(ctrlBar.transform, "KICK", new Color(0.48f, 0.18f, 0.20f), SubmitKickPilot);
            SetRect(_partyKickBtn.GetComponent<RectTransform>(), new Vector2(0.87f, 0.52f), new Vector2(1f, 1f), new Vector2(2f, 3f), new Vector2(-8f, -4f));

            _partyRoleWhoInput = CreateInputField(ctrlBar.transform, "Member name...", new Vector2(0f, 0f), new Vector2(0.38f, 0.48f), new Vector2(8f, 4f), new Vector2(-4f, -3f));
            _partyRoleLabelInput = CreateInputField(ctrlBar.transform, "Role label (blank clears)...", new Vector2(0.39f, 0f), new Vector2(0.78f, 0.48f), new Vector2(2f, 4f), new Vector2(-4f, -3f));
            _partyRoleBtn = CreateButton(ctrlBar.transform, "SET ROLE", new Color(0.16f, 0.38f, 0.50f), SubmitAssignRole);
            SetRect(_partyRoleBtn.GetComponent<RectTransform>(), new Vector2(0.79f, 0f), new Vector2(1f, 0.48f), new Vector2(2f, 4f), new Vector2(-8f, -3f));
        }

        private void BuildLogAndLawTab(Transform parent)
        {
            var body = CreatePanel(parent, "TabLogAndLaw", Vector2.zero, Vector2.one, new Vector2(16f, 14f), new Vector2(-16f, -88f), new Color(0.04f, 0.08f, 0.13f, 0.88f));
            _tabBodies[4] = body;

            // Top-left: Hull Black Box Flight Recorder
            var boxPane = CreatePanel(body.transform, "BlackBoxPane", new Vector2(0f, 0.48f), new Vector2(0.50f, 1f), new Vector2(8f, 4f), new Vector2(-4f, -8f), new Color(0.02f, 0.05f, 0.09f, 0.92f));
            var boxTitle = CreateText(boxPane.transform, "HULL BLACK BOX FLIGHT RECORDER", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.48f, 0.90f, 0.96f));
            SetRect(boxTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.68f, 1f), new Vector2(8f, -26f), new Vector2(-4f, -4f));
            var boxBtn = CreateButton(boxPane.transform, "READ BOX", new Color(0.14f, 0.44f, 0.48f), RequestBlackBoxRefresh);
            SetRect(boxBtn.GetComponent<RectTransform>(), new Vector2(0.70f, 1f), new Vector2(1f, 1f), new Vector2(2f, -26f), new Vector2(-6f, -4f));
            _blackBoxText = CreateText(boxPane.transform, "Click READ BOX to inspect your active hull's sealed flight recorder.", 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.84f, 0.92f, 0.98f));
            _blackBoxText.supportRichText = true;
            _blackBoxText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_blackBoxText.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 6f), new Vector2(-8f, -30f));

            // Top-right: Customs & Law Receipts
            var lawPane = CreatePanel(body.transform, "LawPane", new Vector2(0.51f, 0.48f), new Vector2(1f, 1f), new Vector2(4f, 4f), new Vector2(-8f, -8f), new Color(0.02f, 0.05f, 0.09f, 0.92f));
            var lawTitle = CreateText(lawPane.transform, "CUSTOMS & RESTRICTED-GOODS RECEIPTS", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.96f, 0.78f, 0.44f));
            SetRect(lawTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.76f, 1f), new Vector2(8f, -26f), new Vector2(-4f, -4f));
            var lawRefBtn = CreateButton(lawPane.transform, "REFRESH", new Color(0.16f, 0.36f, 0.48f), () => OnCommandRequested?.Invoke("+law"));
            SetRect(lawRefBtn.GetComponent<RectTransform>(), new Vector2(0.77f, 1f), new Vector2(1f, 1f), new Vector2(2f, -26f), new Vector2(-6f, -4f));

            var lawList = CreatePanel(lawPane.transform, "LawList", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(6f, 42f), new Vector2(-6f, -30f), Color.clear);
            var lvlg = lawList.AddComponent<VerticalLayoutGroup>();
            lvlg.spacing = 4f; lvlg.childControlWidth = true; lvlg.childControlHeight = false; lvlg.childForceExpandWidth = true; lvlg.childForceExpandHeight = false;

            for (int i = 0; i < MaxLawRows; i++)
            {
                var row = new PooledLawRow();
                var go = CreatePanel(lawList.transform, "LawRow_" + i, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.08f, 0.14f, 0.22f, 0.94f));
                go.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 28f);
                var lbl = CreateText(go.transform, string.Empty, 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                lbl.supportRichText = true;
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 2f), new Vector2(-92f, -2f));
                row.PreviewBtn = CreateButton(go.transform, "PREVIEW", new Color(0.50f, 0.34f, 0.14f), () =>
                {
                    string cmd = TacSimSquadAndLogState.BuildLawReportCommand(row.BoundQuoteId, confirm: false);
                    if (!string.IsNullOrEmpty(cmd))
                    {
                        _squadState.PrepareLawReportPreview(row.BoundQuoteId);
                        OnCommandRequested?.Invoke(cmd);
                    }
                });
                SetRect(row.PreviewBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-88f, 3f), new Vector2(-4f, -3f));
                row.Root = go;
                row.Label = lbl;
                go.SetActive(false);
                _lawPool.Add(row);
            }
            _lawEmptyText = CreateText(lawList.transform, "No restricted-goods private sale receipts held.", 11, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.62f, 0.74f, 0.84f));
            _lawEmptyText.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 26f);

            _lawPreviewBanner = CreatePanel(lawPane.transform, "LawPreviewBanner", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(6f, 4f), new Vector2(-6f, 38f), new Color(0.36f, 0.12f, 0.16f, 0.96f));
            _lawPreviewText = CreateText(_lawPreviewBanner.transform, string.Empty, 10, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(1f, 0.90f, 0.90f));
            SetRect(_lawPreviewText.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 2f), new Vector2(-114f, -2f));
            var confirmLawBtn = CreateButton(_lawPreviewBanner.transform, "FILE REPORT", new Color(0.62f, 0.20f, 0.24f), () =>
            {
                string cmd = TacSimSquadAndLogState.BuildLawReportCommand(_squadState.Snapshot.PendingReportPreviewQuote, confirm: true);
                if (!string.IsNullOrEmpty(cmd))
                {
                    OnCommandRequested?.Invoke(cmd);
                    OnCommandRequested?.Invoke("+law");
                }
            });
            SetRect(confirmLawBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-108f, 4f), new Vector2(-4f, -4f));
            _lawPreviewBanner.SetActive(false);

            // Bottom: Captain's Character Notes
            var notesPane = CreatePanel(body.transform, "NotesPane", new Vector2(0f, 0f), new Vector2(1f, 0.46f), new Vector2(8f, 8f), new Vector2(-8f, -4f), new Color(0.02f, 0.05f, 0.09f, 0.92f));
            var notesTitle = CreateText(notesPane.transform, "CAPTAIN'S CHARACTER NOTES", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.48f, 0.92f, 0.82f));
            SetRect(notesTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.80f, 1f), new Vector2(8f, -24f), new Vector2(-4f, -4f));
            var notesRefBtn = CreateButton(notesPane.transform, "REFRESH", new Color(0.16f, 0.36f, 0.48f), () => OnCommandRequested?.Invoke("+notes"));
            SetRect(notesRefBtn.GetComponent<RectTransform>(), new Vector2(0.84f, 1f), new Vector2(1f, 1f), new Vector2(2f, -24f), new Vector2(-6f, -4f));

            var notesList = CreatePanel(notesPane.transform, "NotesList", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(6f, 40f), new Vector2(-6f, -28f), Color.clear);
            var nvlg = notesList.AddComponent<VerticalLayoutGroup>();
            nvlg.spacing = 4f; nvlg.childControlWidth = true; nvlg.childControlHeight = false; nvlg.childForceExpandWidth = true; nvlg.childForceExpandHeight = false;

            for (int i = 0; i < MaxNoteRows; i++)
            {
                var row = new PooledNoteRow();
                var go = CreatePanel(notesList.transform, "NoteRow_" + i, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.06f, 0.12f, 0.20f, 0.94f));
                go.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 28f);
                var lbl = CreateText(go.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                lbl.supportRichText = true;
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 2f), new Vector2(-78f, -2f));
                row.DeleteBtn = CreateButton(go.transform, "DELETE", new Color(0.48f, 0.18f, 0.20f), () =>
                {
                    string cat = row.BoundCategory;
                    string cmd = TacSimSquadAndLogState.BuildNoteDeleteCommand("me", cat);
                    if (string.IsNullOrEmpty(cmd)) return;
                    if (!ConsumeOrArmConfirm($"note_del:{cat}", row.DeleteBtn, "DELETE", "CONFIRM DEL"))
                        return;
                    OnCommandRequested?.Invoke(cmd);
                    OnCommandRequested?.Invoke("+notes");
                });
                SetRect(row.DeleteBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-72f, 3f), new Vector2(-4f, -3f));
                row.Root = go;
                row.Label = lbl;
                go.SetActive(false);
                _notePool.Add(row);
            }
            _notesEmptyText = CreateText(notesList.transform, "No character notes recorded yet. Add one below.", 11, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.62f, 0.74f, 0.84f));
            _notesEmptyText.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 26f);

            _noteCatInput = CreateInputField(notesPane.transform, "Category (e.g. route)", new Vector2(0f, 0f), new Vector2(0.24f, 0f), new Vector2(8f, 6f), new Vector2(-4f, 34f));
            _noteBodyInput = CreateInputField(notesPane.transform, "Write a personal operational note...", new Vector2(0.25f, 0f), new Vector2(0.84f, 0f), new Vector2(2f, 6f), new Vector2(-4f, 34f));
            var saveNoteBtn = CreateButton(notesPane.transform, "SAVE NOTE", new Color(0.14f, 0.48f, 0.38f), SubmitSaveNote);
            SetRect(saveNoteBtn.GetComponent<RectTransform>(), new Vector2(0.85f, 0f), new Vector2(1f, 0f), new Vector2(2f, 6f), new Vector2(-8f, 34f));
        }

        private void BuildQuartersAndRelayTab(Transform parent)
        {
            var body = CreatePanel(parent, "TabQuartersRelay", Vector2.zero, Vector2.one, new Vector2(16f, 14f), new Vector2(-16f, -88f), new Color(0.04f, 0.08f, 0.13f, 0.88f));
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
            SetRect(_homeSummaryText.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 42f), new Vector2(-8f, -28f));

            _homeGuestInput = CreateInputField(homePane.transform, "Guest name...", new Vector2(0f, 0f), new Vector2(0.42f, 0f), new Vector2(6f, 6f), new Vector2(-2f, 34f));
            var addGuestBtn = CreateButton(homePane.transform, "ADD", new Color(0.14f, 0.48f, 0.38f), () => SubmitGuestChange(add: true));
            SetRect(addGuestBtn.GetComponent<RectTransform>(), new Vector2(0.43f, 0f), new Vector2(0.58f, 0f), new Vector2(2f, 6f), new Vector2(-2f, 34f));
            var remGuestBtn = CreateButton(homePane.transform, "REMOVE", new Color(0.38f, 0.28f, 0.16f), () => SubmitGuestChange(add: false));
            SetRect(remGuestBtn.GetComponent<RectTransform>(), new Vector2(0.59f, 0f), new Vector2(0.77f, 0f), new Vector2(2f, 6f), new Vector2(-2f, 34f));
            _homeLeaveBtn = CreateButton(homePane.transform, "MOVE OUT", new Color(0.50f, 0.18f, 0.20f), HandleHomeLeaveClicked);
            _homeLeaveBtnLabel = _homeLeaveBtn.GetComponentInChildren<Text>();
            SetRect(_homeLeaveBtn.GetComponent<RectTransform>(), new Vector2(0.78f, 0f), new Vector2(1f, 0f), new Vector2(2f, 6f), new Vector2(-6f, 34f));

            // Top-right: Control Billets & Foreground Focus (+stations / +focus)
            var bilPane = CreatePanel(body.transform, "BilletsPane", new Vector2(0.51f, 0.48f), new Vector2(1f, 1f), new Vector2(4f, 4f), new Vector2(-8f, -8f), new Color(0.02f, 0.05f, 0.09f, 0.92f));
            var bilTitle = CreateText(bilPane.transform, "CONTROL BILLETS & FOCUS", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.55f, 0.88f, 0.98f));
            SetRect(bilTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.72f, 1f), new Vector2(8f, -24f), new Vector2(-4f, -4f));
            var bilRefBtn = CreateButton(bilPane.transform, "REFRESH", new Color(0.14f, 0.38f, 0.48f), () => OnCommandRequested?.Invoke("+stations"));
            SetRect(bilRefBtn.GetComponent<RectTransform>(), new Vector2(0.74f, 1f), new Vector2(1f, 1f), new Vector2(2f, -24f), new Vector2(-6f, -4f));

            var bilList = CreatePanel(bilPane.transform, "BilletsList", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(6f, 6f), new Vector2(-6f, -28f), Color.clear);
            var bvlg = bilList.AddComponent<VerticalLayoutGroup>();
            bvlg.spacing = 4f; bvlg.childControlWidth = true; bvlg.childControlHeight = false; bvlg.childForceExpandWidth = true; bvlg.childForceExpandHeight = false;

            for (int i = 0; i < MaxBilletRows; i++)
            {
                var slot = new PooledBilletRow();
                var go = CreatePanel(bilList.transform, "BilletRow_" + i, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.07f, 0.14f, 0.22f, 0.94f));
                go.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 30f);
                var lbl = CreateText(go.transform, string.Empty, 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                lbl.supportRichText = true;
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 2f), new Vector2(-92f, -2f));
                slot.ActionBtn = CreateButton(go.transform, "FOCUS", new Color(0.14f, 0.46f, 0.38f), () =>
                {
                    string cmd = slot.BoundFocused
                        ? TacSimQuartersAndRelayState.BuildReleaseFocusCommand(slot.BoundProxy)
                        : TacSimQuartersAndRelayState.BuildFocusCommand(slot.BoundUnit, slot.BoundStation);
                    if (!string.IsNullOrEmpty(cmd))
                    {
                        OnCommandRequested?.Invoke(cmd);
                        OnCommandRequested?.Invoke("+stations");
                    }
                });
                slot.ActionBtnLabel = slot.ActionBtn.GetComponentInChildren<Text>();
                SetRect(slot.ActionBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-88f, 3f), new Vector2(-4f, -3f));
                slot.Root = go;
                slot.Label = lbl;
                go.SetActive(false);
                _billetPool.Add(slot);
            }
            _billetsEmptyText = CreateText(bilList.transform, "No active control billets held.", 11, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.62f, 0.74f, 0.84f));
            _billetsEmptyText.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 26f);

            // Bottom: Corridor Relay Network & Arrived Traffic Receipts (+relay, +relay/receipts)
            var relayPane = CreatePanel(body.transform, "RelayPane", new Vector2(0f, 0f), new Vector2(1f, 0.46f), new Vector2(8f, 8f), new Vector2(-8f, -4f), new Color(0.02f, 0.05f, 0.09f, 0.92f));
            var relayTitle = CreateText(relayPane.transform, "CORRIDOR RELAY BOARD, FOUNDRY & MOBILE FLEET", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.96f, 0.80f, 0.44f));
            SetRect(relayTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.48f, 1f), new Vector2(8f, -24f), new Vector2(-4f, -4f));
            // Review B-188: Refresh only the affected relay subsystem on action buttons instead of bursting all 4 relay queries.
            var stockBtn = CreateButton(relayPane.transform, "STOCK", new Color(0.20f, 0.34f, 0.46f), () => { OnCommandRequested?.Invoke(TacSimRelayFoundryAndMusterState.BuildRelayPairStockCommand()); OnCommandRequested?.Invoke("+relaypair"); });
            SetRect(stockBtn.GetComponent<RectTransform>(), new Vector2(0.49f, 1f), new Vector2(0.61f, 1f), new Vector2(2f, -24f), new Vector2(-2f, -4f));
            var fundBtn = CreateButton(relayPane.transform, "FUND FLEET", new Color(0.14f, 0.46f, 0.38f), () => { OnCommandRequested?.Invoke(TacSimRelayFoundryAndMusterState.BuildRelayFleetFundCommand()); OnCommandRequested?.Invoke("+relayfleet"); });
            SetRect(fundBtn.GetComponent<RectTransform>(), new Vector2(0.62f, 1f), new Vector2(0.76f, 1f), new Vector2(2f, -24f), new Vector2(-2f, -4f));
            var consentBtn = CreateButton(relayPane.transform, "CONSENT", new Color(0.52f, 0.36f, 0.14f), () => { OnCommandRequested?.Invoke(TacSimRelayFoundryAndMusterState.BuildRelayFleetConsentCommand()); OnCommandRequested?.Invoke("+relayfleet"); });
            SetRect(consentBtn.GetComponent<RectTransform>(), new Vector2(0.77f, 1f), new Vector2(0.88f, 1f), new Vector2(2f, -24f), new Vector2(-2f, -4f));
            var relayRefBtn = CreateButton(relayPane.transform, "REFRESH", new Color(0.14f, 0.38f, 0.48f), RequestRelayRefresh);
            SetRect(relayRefBtn.GetComponent<RectTransform>(), new Vector2(0.89f, 1f), new Vector2(1f, 1f), new Vector2(2f, -24f), new Vector2(-6f, -4f));

            _relayBoardText = CreateText(relayPane.transform, "Click REFRESH to pull live Corridor Relay tariffs, link status, and arrived receipts.", 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.93f, 0.98f));
            _relayBoardText.supportRichText = true;
            _relayBoardText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_relayBoardText.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 6f), new Vector2(-8f, -28f));
        }

        private void BuildTravelWatchTab(Transform parent)
        {
            var body = CreatePanel(parent, "TabTravelWatch", Vector2.zero, Vector2.one, new Vector2(16f, 14f), new Vector2(-16f, -88f), new Color(0.04f, 0.08f, 0.13f, 0.88f));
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
            var body = CreatePanel(parent, "TabSeatsOrders", Vector2.zero, Vector2.one, new Vector2(16f, 14f), new Vector2(-16f, -88f), new Color(0.04f, 0.08f, 0.13f, 0.88f));
            _tabBodies[7] = body;

            // Left: Proxy Seats (+seat/list, +seat/accept, +seat/decline, +seat/activate, +seat/leave)
            var seatPane = CreatePanel(body.transform, "ProxySeatsPane", new Vector2(0f, 0f), new Vector2(0.46f, 1f), new Vector2(8f, 8f), new Vector2(-4f, -8f), new Color(0.02f, 0.05f, 0.09f, 0.92f));
            var sTitle = CreateText(seatPane.transform, "PROXY SEATS & CREW CALL", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.55f, 0.88f, 0.98f));
            SetRect(sTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.62f, 1f), new Vector2(8f, -24f), new Vector2(-4f, -4f));
            var sRefBtn = CreateButton(seatPane.transform, "REFRESH", new Color(0.14f, 0.38f, 0.48f), RequestSeatsAndOrdersRefresh);
            SetRect(sRefBtn.GetComponent<RectTransform>(), new Vector2(0.64f, 1f), new Vector2(1f, 1f), new Vector2(2f, -24f), new Vector2(-6f, -4f));

            _activeSeatBannerText = CreateText(seatPane.transform, "Not currently driving a proxy seat.", 10, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.86f, 0.93f, 0.98f));
            _activeSeatBannerText.supportRichText = true;
            SetRect(_activeSeatBannerText.rectTransform, new Vector2(0f, 1f), new Vector2(0.70f, 1f), new Vector2(8f, -56f), new Vector2(-4f, -28f));
            _leaveSeatBtn = CreateButton(seatPane.transform, "LEAVE SEAT", new Color(0.52f, 0.18f, 0.20f), () =>
            {
                OnCommandRequested?.Invoke(TacSimTravelSeatsOrdersState.BuildSeatLeaveCommand());
                RequestSeatsAndOrdersRefresh();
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
                        RequestSeatsAndOrdersRefresh();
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
                        RequestSeatsAndOrdersRefresh();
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
            _musterLockBtn = CreateButton(seatPane.transform, "LOCK", new Color(0.50f, 0.18f, 0.20f), HandleMusterLockClicked);
            _musterLockBtnLabel = _musterLockBtn.GetComponentInChildren<Text>();
            SetRect(_musterLockBtn.GetComponent<RectTransform>(), new Vector2(0.74f, 0f), new Vector2(1f, 0f), new Vector2(2f, 6f), new Vector2(-6f, 34f));

            // Right: Standing Orders & Command Envelopes (+orders, +orders/ack, +order)
            var ordPane = CreatePanel(body.transform, "OrdersPane", new Vector2(0.47f, 0f), new Vector2(1f, 1f), new Vector2(4f, 8f), new Vector2(-8f, -8f), new Color(0.02f, 0.05f, 0.09f, 0.92f));
            var oTitle = CreateText(ordPane.transform, "STANDING ORDERS & ENVELOPES", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.96f, 0.80f, 0.44f));
            SetRect(oTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0.72f, 1f), new Vector2(8f, -24f), new Vector2(-4f, -4f));
            var oRefBtn = CreateButton(ordPane.transform, "REFRESH", new Color(0.14f, 0.38f, 0.48f), RequestSeatsAndOrdersRefresh);
            SetRect(oRefBtn.GetComponent<RectTransform>(), new Vector2(0.74f, 1f), new Vector2(1f, 1f), new Vector2(2f, -24f), new Vector2(-6f, -4f));

            _standingOrdersText = CreateText(ordPane.transform, "No standing orders on file.", 10, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.90f, 0.96f, 0.99f));
            _standingOrdersText.supportRichText = true;
            _standingOrdersText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_standingOrdersText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -80f), new Vector2(-8f, -28f));

            var envList = CreatePanel(ordPane.transform, "EnvelopesList", Vector2.zero, Vector2.one, new Vector2(6f, 44f), new Vector2(-6f, -84f), Color.clear);
            var evlg = envList.AddComponent<VerticalLayoutGroup>();
            evlg.spacing = 4f; evlg.childControlWidth = true; evlg.childControlHeight = false; evlg.childForceExpandWidth = true; evlg.childForceExpandHeight = false;

            for (int i = 0; i < MaxEnvelopeRows; i++)
            {
                var slot = new PooledEnvelopeRow();
                var go = CreatePanel(envList.transform, "EnvelopeRow_" + i, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.07f, 0.14f, 0.22f, 0.94f));
                go.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 38f);
                var lbl = CreateText(go.transform, string.Empty, 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                lbl.supportRichText = true;
                lbl.horizontalOverflow = HorizontalWrapMode.Wrap;
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 2f), new Vector2(-72f, -2f));
                slot.AckBtn = CreateButton(go.transform, "ACK", new Color(0.14f, 0.50f, 0.36f), () =>
                {
                    if (!slot.BoundCanAck) return;
                    string cmd = TacSimTravelSeatsOrdersState.BuildOrderAckCommand(slot.BoundEnvelopeId);
                    if (!string.IsNullOrEmpty(cmd))
                    {
                        OnCommandRequested?.Invoke(cmd);
                        RequestSeatsAndOrdersRefresh();
                    }
                });
                SetRect(slot.AckBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-68f, 4f), new Vector2(-4f, -4f));
                slot.Root = go;
                slot.Label = lbl;
                go.SetActive(false);
                _envelopePool.Add(slot);
            }
            _envelopesEmptyText = CreateText(envList.transform, "No command envelope traffic yet.", 11, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.62f, 0.74f, 0.84f));
            _envelopesEmptyText.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 26f);

            _orderRecipientInput = CreateInputField(ordPane.transform, "Recipient...", new Vector2(0f, 0f), new Vector2(0.30f, 0f), new Vector2(6f, 6f), new Vector2(-2f, 34f));
            _orderBodyInput = CreateInputField(ordPane.transform, "Order instructions...", new Vector2(0.31f, 0f), new Vector2(0.80f, 0f), new Vector2(2f, 6f), new Vector2(-2f, 34f));
            var issueBtn = CreateButton(ordPane.transform, "ISSUE", new Color(0.14f, 0.48f, 0.38f), SubmitIssueOrder);
            SetRect(issueBtn.GetComponent<RectTransform>(), new Vector2(0.81f, 0f), new Vector2(1f, 0f), new Vector2(2f, 6f), new Vector2(-6f, 34f));
        }

        private void RequestTravelRefresh()
        {
            OnCommandRequested?.Invoke("+travel/status");
            OnCommandRequested?.Invoke("+travel");
            OnCommandRequested?.Invoke("+stakeout");
        }

        private void RequestSeatsAndOrdersRefresh()
        {
            OnCommandRequested?.Invoke("+seat/list");
            _travelSeatsOrders.PrepareFreshOrdersQuery();
            OnCommandRequested?.Invoke("+orders");
        }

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
            string cmd = TacSimTravelSeatsOrdersState.BuildOrderIssueCommand(_orderRecipientInput.text, _orderBodyInput.text);
            if (string.IsNullOrEmpty(cmd)) return;
            _orderBodyInput.text = string.Empty;
            OnCommandRequested?.Invoke(cmd);
            RequestSeatsAndOrdersRefresh();
        }

        private void SubmitMusterCheck()
        {
            if (_musterOpInput == null) return;
            _armedMusterLock = false;
            if (_musterLockBtnLabel != null) _musterLockBtnLabel.text = "LOCK";
            string cmd = TacSimRelayFoundryAndMusterState.BuildMusterCommand(_musterOpInput.text, lockRoster: false);
            if (!string.IsNullOrEmpty(cmd))
                OnCommandRequested?.Invoke(cmd);
        }

        private void HandleMusterLockClicked()
        {
            string op = !string.IsNullOrEmpty(_relayFoundryMuster.Snapshot.MusterOperationId)
                ? _relayFoundryMuster.Snapshot.MusterOperationId
                : (_musterOpInput != null ? _musterOpInput.text : string.Empty);
            string cmd = TacSimRelayFoundryAndMusterState.BuildMusterCommand(op, lockRoster: true);
            if (string.IsNullOrEmpty(cmd)) return;
            if (!_armedMusterLock)
            {
                _armedMusterLock = true;
                if (_musterLockBtnLabel != null) _musterLockBtnLabel.text = "CONFIRM";
                return;
            }
            _armedMusterLock = false;
            if (_musterLockBtnLabel != null) _musterLockBtnLabel.text = "LOCK";
            OnCommandRequested?.Invoke(cmd);
        }

        private void RequestHomeRefresh()
        {
            _armedHomeLeave = false;
            _quartersRelay.PrepareFreshHomeQuery();
            OnCommandRequested?.Invoke("+home");
        }

        private void RequestRelayRefresh()
        {
            _quartersRelay.PrepareFreshRelayReceiptsQuery();
            OnCommandRequested?.Invoke("+relay");
            OnCommandRequested?.Invoke("+relay/receipts");
            OnCommandRequested?.Invoke("+relaypair");
            OnCommandRequested?.Invoke("+relayfleet");
        }

        private string PrimaryOwnedTenancyId()
        {
            var list = _quartersRelay.Snapshot.Tenancies;
            for (int i = 0; i < list.Count; i++)
                if (!list[i].IsGuestOnly && !string.IsNullOrEmpty(list[i].TenancyId))
                    return list[i].TenancyId;
            return null;
        }

        private void SubmitGuestChange(bool add)
        {
            if (_homeGuestInput == null) return;
            string tid = PrimaryOwnedTenancyId();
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
            string tid = PrimaryOwnedTenancyId();
            if (string.IsNullOrEmpty(tid)) return;
            if (!_armedHomeLeave)
            {
                _armedHomeLeave = true;
                if (_homeLeaveBtnLabel != null) _homeLeaveBtnLabel.text = "CONFIRM";
                return;
            }
            _armedHomeLeave = false;
            if (_homeLeaveBtnLabel != null) _homeLeaveBtnLabel.text = "MOVE OUT";
            OnCommandRequested?.Invoke(TacSimQuartersAndRelayState.BuildHomeLeaveCommand(tid));
            RequestHomeRefresh();
        }

        private void RequestBlackBoxRefresh()
        {
            string cmd = TacSimSquadAndLogState.BuildBlackBoxCommand(_activeHullId, 24);
            if (string.IsNullOrEmpty(cmd))
            {
                if (_blackBoxText != null)
                    _blackBoxText.text = "No active titled or leased hull detected yet.";
                return;
            }
            _squadState.PrepareFreshBlackBoxQuery();
            OnCommandRequested?.Invoke(cmd);
        }

        private void RequestPartyRefresh()
        {
            // Review B-186: Clear `_stream` before each `+party` so an invitations-only reply
            // clears any stale party card from a previous query.
            _squadState.PrepareFreshPartyQuery();
            OnCommandRequested?.Invoke("+party");
        }

        private void SubmitCreateParty()
        {
            if (_partyCreateInput == null) return;
            string cmd = TacSimSquadAndLogState.BuildPartyCreateCommand(_partyCreateInput.text);
            if (string.IsNullOrEmpty(cmd)) return;
            _partyCreateInput.text = string.Empty;
            OnCommandRequested?.Invoke(cmd);
            RequestPartyRefresh();
        }

        private string _selectedPartyId = string.Empty;
        private Button _partyInviteBtn;
        private Button _partyUninviteBtn;
        private Button _partyKickBtn;
        private Button _partyRoleBtn;

        public string SelectedPartyIdSnapshot => ResolveTargetPartyId() ?? string.Empty;
        public Button PartyInviteButtonForTests => _partyInviteBtn;
        public Button PartyUninviteButtonForTests => _partyUninviteBtn;
        public Button PartyKickButtonForTests => _partyKickBtn;
        public Button PartyRoleButtonForTests => _partyRoleBtn;

        private string _armedConfirmKey = string.Empty;
        private Text _armedConfirmLabel;
        private string _armedConfirmOriginalText = string.Empty;

        private void DisarmConfirmButtons()
        {
            if (_armedConfirmLabel != null && !string.IsNullOrEmpty(_armedConfirmOriginalText))
                _armedConfirmLabel.text = _armedConfirmOriginalText;
            _armedConfirmKey = string.Empty;
            _armedConfirmLabel = null;
            _armedConfirmOriginalText = string.Empty;
        }

        private bool ConsumeOrArmConfirm(string key, Button btn, string baseLabel, string armedLabel)
        {
            if (string.Equals(_armedConfirmKey, key, StringComparison.Ordinal))
            {
                DisarmConfirmButtons();
                return true;
            }
            DisarmConfirmButtons();
            _armedConfirmKey = key;
            _armedConfirmOriginalText = baseLabel;
            _armedConfirmLabel = btn != null ? btn.GetComponentInChildren<Text>() : null;
            if (_armedConfirmLabel != null)
                _armedConfirmLabel.text = armedLabel;
            return false;
        }

        public Button GetPartySelectButtonForTests(int index)
        {
            return index >= 0 && index < _partyPool.Count ? _partyPool[index].SelectBtn : null;
        }

        public Button GetPartyLeaveButtonForTests(int index)
        {
            return index >= 0 && index < _partyPool.Count ? _partyPool[index].LeaveBtn : null;
        }

        public Button GetPartyDisbandButtonForTests(int index)
        {
            return index >= 0 && index < _partyPool.Count ? _partyPool[index].DisbandBtn : null;
        }

        public void SelectPartyForTests(string partyId)
        {
            _selectedPartyId = (partyId ?? string.Empty).Trim();
            RefreshUi();
        }

        public void SetPartyInputsForTests(string inviteWho, string roleWho = null, string roleLabel = null)
        {
            if (_partyInviteInput != null && inviteWho != null) _partyInviteInput.text = inviteWho;
            if (_partyRoleWhoInput != null && roleWho != null) _partyRoleWhoInput.text = roleWho;
            if (_partyRoleLabelInput != null && roleLabel != null) _partyRoleLabelInput.text = roleLabel;
        }

        private string ResolveTargetPartyId()
        {
            var parties = _squadState.Snapshot.Parties;
            if (parties == null || parties.Count == 0)
            {
                _selectedPartyId = string.Empty;
                return null;
            }
            if (!string.IsNullOrEmpty(_selectedPartyId))
            {
                for (int i = 0; i < parties.Count; i++)
                {
                    if (string.Equals(parties[i].Id, _selectedPartyId, StringComparison.OrdinalIgnoreCase))
                        return parties[i].Id;
                }
            }
            _selectedPartyId = parties[0].Id;
            return _selectedPartyId;
        }

        private void SubmitInvitePilot()
        {
            if (_partyInviteInput == null) return;
            string pid = ResolveTargetPartyId();
            string cmd = TacSimSquadAndLogState.BuildPartyInviteCommand(_partyInviteInput.text, pid);
            if (string.IsNullOrEmpty(cmd)) return;
            _partyInviteInput.text = string.Empty;
            OnCommandRequested?.Invoke(cmd);
            RequestPartyRefresh();
        }

        private void SubmitUninvitePilot()
        {
            if (_partyInviteInput == null) return;
            string pid = ResolveTargetPartyId();
            string cmd = TacSimSquadAndLogState.BuildPartyUninviteCommand(_partyInviteInput.text, pid);
            if (string.IsNullOrEmpty(cmd)) return;
            _partyInviteInput.text = string.Empty;
            OnCommandRequested?.Invoke(cmd);
            RequestPartyRefresh();
        }

        private void SubmitKickPilot()
        {
            if (_partyInviteInput == null) return;
            string pid = ResolveTargetPartyId();
            string cmd = TacSimSquadAndLogState.BuildPartyKickCommand(_partyInviteInput.text, pid);
            if (string.IsNullOrEmpty(cmd)) return;
            if (!ConsumeOrArmConfirm($"party_kick:{pid}:{_partyInviteInput.text.Trim()}", _partyKickBtn, "KICK", "CONFIRM KICK"))
                return;
            _partyInviteInput.text = string.Empty;
            OnCommandRequested?.Invoke(cmd);
            RequestPartyRefresh();
        }

        private void SubmitAssignRole()
        {
            if (_partyRoleWhoInput == null) return;
            string pid = ResolveTargetPartyId();
            string role = _partyRoleLabelInput != null ? _partyRoleLabelInput.text : string.Empty;
            string cmd = TacSimSquadAndLogState.BuildPartyRoleCommand(_partyRoleWhoInput.text, role, pid);
            if (string.IsNullOrEmpty(cmd)) return;
            _partyRoleWhoInput.text = string.Empty;
            if (_partyRoleLabelInput != null) _partyRoleLabelInput.text = string.Empty;
            OnCommandRequested?.Invoke(cmd);
            RequestPartyRefresh();
        }

        private void SubmitSaveNote()
        {
            if (_noteCatInput == null || _noteBodyInput == null) return;
            string cmd = TacSimSquadAndLogState.BuildNoteWriteCommand("me", _noteCatInput.text, _noteBodyInput.text);
            if (string.IsNullOrEmpty(cmd)) return;
            _noteCatInput.text = string.Empty;
            _noteBodyInput.text = string.Empty;
            OnCommandRequested?.Invoke(cmd);
            OnCommandRequested?.Invoke("+notes");
        }

        public void SetOpen(bool open, SocialModalTab? tabOverride = null)
        {
            if (_modalRoot == null) return;
            _modalRoot.SetActive(open);
            if (open)
            {
                if (tabOverride.HasValue)
                    SelectTab(tabOverride.Value, autoRefresh: true);
                else
                    RefreshCurrentTabFromServer();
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
            _armedHomeLeave = false;
            for (int i = 0; i < _lastAutoRefreshAt.Length; i++) _lastAutoRefreshAt[i] = -100f;
            DisarmConfirmButtons();
            _squadState.Reset();
            _quartersRelay.Reset();
            _travelSeatsOrders.Reset();
            _relayFoundryMuster.Reset();
            _armedMusterLock = false;
            SetUnreadCount(0);
            SetOpen(false);
        }

        public void SelectTab(SocialModalTab tab, bool autoRefresh = false)
        {
            DisarmConfirmButtons();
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
                case SocialModalTab.PartySquad: RequestPartyRefresh(); break;
                case SocialModalTab.LogAndLaw:
                    OnCommandRequested?.Invoke("+law");
                    OnCommandRequested?.Invoke("+notes");
                    if (!string.IsNullOrEmpty(_activeHullId))
                        RequestBlackBoxRefresh();
                    break;
                case SocialModalTab.QuartersRelay:
                    RequestHomeRefresh();
                    OnCommandRequested?.Invoke("+stations");
                    // Only pull core relay board & receipts on auto-tab-open; foundry/fleet pull via manual REFRESH.
                    _quartersRelay.PrepareFreshRelayReceiptsQuery();
                    OnCommandRequested?.Invoke("+relay");
                    OnCommandRequested?.Invoke("+relay/receipts");
                    break;
                case SocialModalTab.TravelWatch:
                    RequestTravelRefresh();
                    break;
                case SocialModalTab.SeatsOrders:
                    RequestSeatsAndOrdersRefresh();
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
            bool allowSquadAndLog,
            bool allowQuartersAndRelay,
            bool allowTravelSeatsOrders,
            bool allowRelayFoundryMuster)
        {
            return IngestSystemLineScoped(
                plain, rich,
                allowSquadAndLog, false,
                allowQuartersAndRelay, false,
                allowTravelSeatsOrders, false,
                allowRelayFoundryMuster, false,
                out _, out _);
        }

        /// <summary>
        /// Review B-165 &amp; B-189: Reports exact per-family silent consumption and whether the line
        /// was consumed by a player-authored Sys stream (`+party`/`+notes`) so chat-offer scraping stays fenced.
        /// </summary>
        public bool IngestSystemLineScoped(
            string plain,
            string rich,
            bool allowSquadAndLog, bool silentSquadAndLog,
            bool allowQuartersAndRelay, bool silentQuartersAndRelay,
            bool allowTravelSeatsOrders, bool silentTravelSeatsOrders,
            bool allowRelayFoundryMuster, bool silentRelayFoundryMuster,
            out bool consumedBySilent,
            out bool consumedByPlayerAuthored)
        {
            consumedBySilent = false;
            consumedByPlayerAuthored = false;
            if (string.IsNullOrWhiteSpace(plain)) return false;
            bool consumed = false;
            if (allowSquadAndLog)
            {
                bool wasPlayerAuthored = _squadState.IsInPlayerAuthoredStream;
                if (_squadState.IngestOutput(plain))
                {
                    RefreshSquadAndLogUi();
                    consumed = true;
                    if (silentSquadAndLog) consumedBySilent = true;
                    if (wasPlayerAuthored || _squadState.IsInPlayerAuthoredStream)
                        consumedByPlayerAuthored = true;
                }
            }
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
                RefreshQuartersAndRelayUi();
                RefreshTravelSeatsOrdersUi();
                consumed = true;
                if (silentRelayFoundryMuster) consumedBySilent = true;
            }
            AppendMailReaderLineOnly(plain, rich);
            return consumed;
        }

        public void IngestMailReadOutput(string plain, string rich)
        {
            IngestSystemLineScoped(plain, rich, true, true, true, true);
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
            RefreshSquadAndLogUi();
            RefreshQuartersAndRelayUi();
            RefreshTravelSeatsOrdersUi();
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

            if (_standingOrdersText != null)
            {
                if (snap.StandingOrders.Count == 0)
                {
                    _standingOrdersText.text = !string.IsNullOrEmpty(snap.OrdersNotice)
                        ? MushProtocol.EscapeUnityRichText(snap.OrdersNotice)
                        : "No standing orders on file.";
                }
                else
                {
                    var sb = new StringBuilder(256);
                    for (int i = 0; i < snap.StandingOrders.Count; i++)
                    {
                        var o = snap.StandingOrders[i];
                        sb.AppendLine($"<color=#66EECC><b>Standing Rev {o.Revision}</b></color> ({MushProtocol.EscapeUnityRichText(o.Source)}): \"{MushProtocol.EscapeUnityRichText(o.Payload)}\"");
                    }
                    _standingOrdersText.text = sb.ToString().TrimEnd();
                }
            }

            int shownEnv = Mathf.Min(snap.Envelopes.Count, _envelopePool.Count);
            for (int i = 0; i < shownEnv; i++)
            {
                var e = snap.Envelopes[i];
                var slot = _envelopePool[i];
                slot.BoundEnvelopeId = e.Id;
                slot.BoundCanAck = e.CanAcknowledge;
                string dir = e.IsOutbound ? "OUT" : "IN";
                string col = e.CanAcknowledge ? "#FFCC66" : (string.Equals(e.State, "Acknowledged", StringComparison.OrdinalIgnoreCase) ? "#66EEAA" : "#8EB0CA");
                slot.Label.text = $"<b>{dir} #{MushProtocol.EscapeUnityRichText(e.Id)}</b> rev {e.Revision} <color={col}>[{MushProtocol.EscapeUnityRichText(e.State)}]</color> {MushProtocol.EscapeUnityRichText(e.Source)}: \"{MushProtocol.EscapeUnityRichText(e.Payload)}\"";
                if (slot.AckBtn != null) slot.AckBtn.gameObject.SetActive(e.CanAcknowledge);
                if (!slot.Root.activeSelf) slot.Root.SetActive(true);
            }
            for (int i = shownEnv; i < _envelopePool.Count; i++)
                if (_envelopePool[i].Root.activeSelf) _envelopePool[i].Root.SetActive(false);
            if (_envelopesEmptyText != null)
                _envelopesEmptyText.gameObject.SetActive(shownEnv == 0);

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
            if (_musterLockBtn != null)
            {
                var rfm = _relayFoundryMuster.Snapshot;
                _musterLockBtn.interactable = !rfm.RosterLocked;
            }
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
                _homeLeaveBtn.interactable = !string.IsNullOrEmpty(PrimaryOwnedTenancyId());
                if (_homeLeaveBtnLabel != null && !_armedHomeLeave)
                    _homeLeaveBtnLabel.text = "MOVE OUT";
            }

            int shownBil = Mathf.Min(snap.Billets.Count, _billetPool.Count);
            for (int i = 0; i < shownBil; i++)
            {
                var b = snap.Billets[i];
                var slot = _billetPool[i];
                slot.BoundUnit = b.UnitName;
                slot.BoundStation = b.StationId;
                slot.BoundFocused = b.IsFocused;
                slot.BoundProxy = b.IsProxySeat;
                string focTag = b.IsFocused ? " <color=#55FF99><b>[FOCUSED]</b></color>" : string.Empty;
                slot.Label.text = $"<b>{MushProtocol.EscapeUnityRichText(b.UnitName)}</b> · {MushProtocol.EscapeUnityRichText(b.StationId)} <color=#8EB0CA>({MushProtocol.EscapeUnityRichText(b.Role)})</color>{focTag}";
                if (slot.ActionBtnLabel != null)
                    slot.ActionBtnLabel.text = b.IsFocused ? (b.IsProxySeat ? "LEAVE SEAT" : "RELEASE") : "FOCUS";
                if (!slot.Root.activeSelf) slot.Root.SetActive(true);
            }
            for (int i = shownBil; i < _billetPool.Count; i++)
                if (_billetPool[i].Root.activeSelf) _billetPool[i].Root.SetActive(false);
            if (_billetsEmptyText != null)
            {
                _billetsEmptyText.text = !string.IsNullOrEmpty(snap.BilletsNotice)
                    ? snap.BilletsNotice
                    : "No active control billets held.";
                _billetsEmptyText.gameObject.SetActive(shownBil == 0);
            }

            if (_relayBoardText != null)
            {
                var rfm = _relayFoundryMuster.Snapshot;
                if (string.IsNullOrEmpty(snap.RelayBoardHeader) && snap.RelayLinks.Count == 0 && snap.RelayReceipts.Count == 0 && !rfm.HasFoundryData && !rfm.HasFleetData)
                {
                    _relayBoardText.text = !string.IsNullOrEmpty(snap.RelayNotice)
                        ? MushProtocol.EscapeUnityRichText(snap.RelayNotice)
                        : "Click REFRESH to pull live Corridor Relay tariffs, link status, foundry, and mobile fleet.";
                }
                else
                {
                    var sb = new StringBuilder(512);
                    if (rfm.HasFleetData)
                    {
                        sb.AppendLine($"<color=#66EECC><b>A Half Afloat ({rfm.FleetProgress}/{rfm.FleetProgressMax})</b></color> · Hull #{MushProtocol.EscapeUnityRichText(rfm.FleetHullId)} · Treasury {rfm.TreasuryPayments}/{rfm.TreasuryPaymentsMax} · Consent {(rfm.PostmasterConsent ? "Yes" : "No")} · Refit {(rfm.RefitDone ? "Done" : "Pending")} · Mounted {(rfm.Mounted ? "Yes" : "No")}");
                    }
                    if (rfm.HasFoundryData)
                    {
                        sb.AppendLine($"<color=#FFE28A><b>Lunar Foundry #{MushProtocol.EscapeUnityRichText(rfm.FacilityId)}</b></color> · Blanks {rfm.BlanksIssued}/{rfm.InstallableLimit} · Receipts {rfm.ReceiptsCount}/{rfm.InstallableLimit}");
                    }
                    if (!string.IsNullOrEmpty(snap.RelayTariffLine))
                        sb.AppendLine($"<color=#FFEE88>{MushProtocol.EscapeUnityRichText(snap.RelayTariffLine)}</color>");
                    else if (!string.IsNullOrEmpty(snap.RelayBoardHeader))
                        sb.AppendLine(MushProtocol.EscapeUnityRichText(snap.RelayBoardHeader));
                    int lim = Math.Min(snap.RelayLinks.Count, MaxRelayLinkRows);
                    for (int i = 0; i < lim; i++)
                    {
                        var l = snap.RelayLinks[i];
                        string svcCol = string.Equals(l.ServiceState, "Served", StringComparison.OrdinalIgnoreCase)
                            ? "#66EEAA"
                            : (string.Equals(l.ServiceState, "Throttled", StringComparison.OrdinalIgnoreCase) ? "#FFCC66" : "#FF6E7A");
                        sb.AppendLine($"• <color={svcCol}><b>[{MushProtocol.EscapeUnityRichText(l.ServiceState.ToUpperInvariant())}]</b></color> {MushProtocol.EscapeUnityRichText(l.ScheduleDetail)}  <color=#88BBCC>(class: {MushProtocol.EscapeUnityRichText(l.UserClass)})</color>");
                    }
                    if (snap.RelayReceipts.Count > 0)
                    {
                        sb.AppendLine("<color=#66EEFF><b>ARRIVED RECEIPTS:</b></color>");
                        int rlim = Math.Min(snap.RelayReceipts.Count, 3);
                        for (int i = 0; i < rlim; i++)
                        {
                            var r = snap.RelayReceipts[i];
                            sb.AppendLine($"  {MushProtocol.EscapeUnityRichText(r.Pair)} {MushProtocol.EscapeUnityRichText(r.Kind)} [{MushProtocol.EscapeUnityRichText(r.TrafficClass)}] ({r.Units}u) — {MushProtocol.EscapeUnityRichText(r.Timing)}");
                        }
                    }
                    _relayBoardText.text = sb.ToString().TrimEnd();
                }
            }
        }

        private void RefreshSquadAndLogUi()
        {
            var snap = _squadState.Snapshot;

            // 1. Invitations
            int shownInv = Mathf.Min(snap.Invitations.Count, _invitePool.Count);
            for (int i = 0; i < shownInv; i++)
            {
                var inv = snap.Invitations[i];
                var slot = _invitePool[i];
                slot.BoundPartyId = inv.PartyId;
                slot.Label.text = $"<color=#66FFCC><b>INVITE #{MushProtocol.EscapeUnityRichText(inv.PartyId)}</b></color> <b>{MushProtocol.EscapeUnityRichText(inv.PartyName)}</b>  — from {MushProtocol.EscapeUnityRichText(inv.FromLeader)}";
                if (!slot.Root.activeSelf) slot.Root.SetActive(true);
            }
            for (int i = shownInv; i < _invitePool.Count; i++)
                if (_invitePool[i].Root.activeSelf) _invitePool[i].Root.SetActive(false);

            // 2. Active Parties
            string activePartyId = ResolveTargetPartyId();
            int shownParties = Mathf.Min(snap.Parties.Count, _partyPool.Count);
            for (int i = 0; i < shownParties; i++)
            {
                var p = snap.Parties[i];
                var slot = _partyPool[i];
                slot.BoundPartyId = p.Id;
                bool isSelected = !string.IsNullOrEmpty(activePartyId) &&
                                  string.Equals(p.Id, activePartyId, StringComparison.OrdinalIgnoreCase);
                if (slot.Bg != null)
                    slot.Bg.color = isSelected ? new Color(0.10f, 0.24f, 0.36f, 0.98f) : new Color(0.06f, 0.13f, 0.21f, 0.95f);
                if (slot.SelectBtnLabel != null)
                    slot.SelectBtnLabel.text = isSelected ? "TARGET" : "SELECT";
                var membersSb = new StringBuilder(128);
                for (int m = 0; m < p.Members.Count; m++)
                {
                    if (m > 0) membersSb.Append(", ");
                    membersSb.Append(MushProtocol.EscapeUnityRichText(p.Members[m].Name));
                    if (!string.IsNullOrEmpty(p.Members[m].Role))
                        membersSb.Append($" <color=#66EECC>[{MushProtocol.EscapeUnityRichText(p.Members[m].Role)}]</color>");
                }
                string invPart = p.Invited.Count > 0
                    ? $"\n<color=#FFCC66>Invited:</color> {MushProtocol.EscapeUnityRichText(string.Join(", ", p.Invited))}"
                    : string.Empty;
                string statusCol = p.IsLocked ? "#FFBB55" : "#66EEAA";
                slot.Label.text =
                    $"<b>#{MushProtocol.EscapeUnityRichText(p.Id)} {MushProtocol.EscapeUnityRichText(p.Name)}</b>  <color={statusCol}>[{MushProtocol.EscapeUnityRichText(p.Status.ToUpperInvariant())}]</color> · Lead: <b>{MushProtocol.EscapeUnityRichText(p.Leader)}</b>\n" +
                    $"Roster: {(membersSb.Length > 0 ? membersSb.ToString() : "(nobody)")}{invPart}";
                slot.LeaveBtn.interactable = !p.IsLocked;
                slot.DisbandBtn.interactable = !p.IsLocked;
                if (!slot.Root.activeSelf) slot.Root.SetActive(true);
            }
            for (int i = shownParties; i < _partyPool.Count; i++)
                if (_partyPool[i].Root.activeSelf) _partyPool[i].Root.SetActive(false);

            if (_partyEmptyText != null)
            {
                _partyEmptyText.text = !string.IsNullOrEmpty(snap.PartyNotice)
                    ? snap.PartyNotice
                    : "You are not currently in a party. Form a squadron above or accept an invitation.";
                _partyEmptyText.gameObject.SetActive(shownParties == 0 && shownInv == 0);
            }

            // 3. Hull Black Box
            if (_blackBoxText != null)
            {
                if (snap.BlackBoxTrips.Count == 0)
                {
                    _blackBoxText.text = !string.IsNullOrEmpty(snap.BlackBoxNotice)
                        ? MushProtocol.EscapeUnityRichText(snap.BlackBoxNotice)
                        : "Click READ BOX to inspect your active hull's sealed flight recorder.";
                }
                else
                {
                    var sb = new StringBuilder(384);
                    int start = Math.Max(0, snap.BlackBoxTrips.Count - 7);
                    for (int i = start; i < snap.BlackBoxTrips.Count; i++)
                    {
                        var t = snap.BlackBoxTrips[i];
                        string dirTag = string.Equals(t.Direction, "out", StringComparison.Ordinal)
                            ? "<color=#55E6FF><b>[OUT]</b></color>"
                            : "<color=#66EEAA><b>[IN]</b></color>";
                        sb.AppendLine($"{dirTag} <color=#99BBCC>{MushProtocol.EscapeUnityRichText(t.Timestamp)}</color> {MushProtocol.EscapeUnityRichText(t.Headline)}");
                        if (!string.IsNullOrEmpty(t.SealDetail))
                        {
                            string sealCol = t.Ungoverned ? "#FF8877" : "#88BBD4";
                            sb.AppendLine($"   <color={sealCol}>{MushProtocol.EscapeUnityRichText(t.SealDetail)}</color>");
                        }
                    }
                    if (!string.IsNullOrEmpty(snap.BlackBoxFooter))
                        sb.Append($"<color=#99AABB><i>{MushProtocol.EscapeUnityRichText(snap.BlackBoxFooter)}</i></color>");
                    _blackBoxText.text = sb.ToString().TrimEnd();
                }
            }

            // 4. Law Receipts & Preview Confirmation
            int shownLaw = Mathf.Min(snap.LawReceipts.Count, _lawPool.Count);
            for (int i = 0; i < shownLaw; i++)
            {
                var r = snap.LawReceipts[i];
                var slot = _lawPool[i];
                slot.BoundQuoteId = r.QuoteId;
                string repTag = r.Reported ? " <color=#77EEAA>[REPORTED]</color>" : string.Empty;
                slot.Label.text = $"<b>#{MushProtocol.EscapeUnityRichText(r.QuoteId)}</b> {MushProtocol.EscapeUnityRichText(r.Side)} {MushProtocol.EscapeUnityRichText(r.Units)} {MushProtocol.EscapeUnityRichText(r.Good)} @ {MushProtocol.EscapeUnityRichText(r.Venue)}{repTag}";
                slot.PreviewBtn.gameObject.SetActive(!r.Reported);
                if (!slot.Root.activeSelf) slot.Root.SetActive(true);
            }
            for (int i = shownLaw; i < _lawPool.Count; i++)
                if (_lawPool[i].Root.activeSelf) _lawPool[i].Root.SetActive(false);

            if (_lawEmptyText != null)
            {
                _lawEmptyText.text = !string.IsNullOrEmpty(snap.LawNotice)
                    ? snap.LawNotice
                    : "No restricted-goods private sale receipts held.";
                _lawEmptyText.gameObject.SetActive(shownLaw == 0);
            }
            if (_lawPreviewBanner != null)
            {
                bool showPrev = !string.IsNullOrEmpty(snap.PendingReportPreviewQuote);
                _lawPreviewBanner.SetActive(showPrev);
                if (showPrev && _lawPreviewText != null)
                    _lawPreviewText.text = snap.PendingReportPreviewText;
            }

            // 5. Captain's Notes
            int shownNotes = Mathf.Min(snap.Notes.Count, _notePool.Count);
            for (int i = 0; i < shownNotes; i++)
            {
                var n = snap.Notes[i];
                var slot = _notePool[i];
                slot.BoundCategory = n.Category;
                string statusTag = n.Approved ? "<color=#66EEAA>[APPROVED]</color>" : "<color=#FFCC66>[UNAPPROVED]</color>";
                slot.Label.text = $"<b>{MushProtocol.EscapeUnityRichText(n.Category)}</b> {statusTag}  {MushProtocol.EscapeUnityRichText(n.Text)}";
                if (!slot.Root.activeSelf) slot.Root.SetActive(true);
            }
            for (int i = shownNotes; i < _notePool.Count; i++)
                if (_notePool[i].Root.activeSelf) _notePool[i].Root.SetActive(false);

            if (_notesEmptyText != null)
            {
                _notesEmptyText.text = !string.IsNullOrEmpty(snap.NotesNotice)
                    ? snap.NotesNotice
                    : "No character notes recorded yet. Add one below.";
                _notesEmptyText.gameObject.SetActive(shownNotes == 0);
            }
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
                    row.BoundIndex = e.Index;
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
                    row.BoundIndex = 0;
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
            var input = go.AddComponent<InputField>();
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
