using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using TacSim.Character;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.World;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TacSim.UI
{
    public enum ChatLogTab
    {
        All = 0,
        Local = 1,
        Comms = 2,
        Combat = 3,
        System = 4
    }

    /// <summary>
    /// Self-constructing diegetic Sci-Fi HUD using built-in uGUI.
    /// Always rebuilds runtime listeners on Play Mode entry (IsInitialized is non-serialized) so
    /// saved scene hierarchies never suffer from stripped runtime UnityEvent closures.
    /// </summary>
    public sealed class TacSimHudController : MonoBehaviour
    {
        private const string PrefLastUrl = "TacSim.LastServerUrl";
        private const string PrefLastAccount = "TacSim.LastAccount";
        private const string PrefLastCharacter = "TacSim.LastCharacter";
        private const string PrefLastAvatar = "TacSim.LastAvatarPreset";

        public static string ResolveInitialServerUrl(string[] cliArgs, string envServerUrl, string savedPrefUrl)
        {
            if (cliArgs != null)
            {
                for (int i = 0; i < cliArgs.Length; i++)
                {
                    string arg = cliArgs[i];
                    if (string.IsNullOrEmpty(arg)) continue;
                    if ((string.Equals(arg, "--server", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(arg, "-server", StringComparison.OrdinalIgnoreCase)) &&
                        i + 1 < cliArgs.Length && !string.IsNullOrWhiteSpace(cliArgs[i + 1]))
                    {
                        return cliArgs[i + 1].Trim().TrimEnd('/');
                    }
                    if (arg.StartsWith("--server=", StringComparison.OrdinalIgnoreCase))
                    {
                        string val = arg.Substring("--server=".Length).Trim().TrimEnd('/');
                        if (!string.IsNullOrEmpty(val)) return val;
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(envServerUrl))
                return envServerUrl.Trim().TrimEnd('/');
            if (!string.IsNullOrWhiteSpace(savedPrefUrl))
                return savedPrefUrl.Trim().TrimEnd('/');
            return "https://dev1.conclav.io";
        }

        public event Action<string, string, string, string, bool, PlayerAvatarPreset> OnAuthSubmitted;
        public event Action<MushAuthSession, MushCharacterSlot, PlayerAvatarPreset> OnCharacterSelected;
        public bool IsSubmittingTypedChat { get; private set; }
        public event Action<string> OnCommandSubmitted;
        public event Action<bool> OnComposingChanged;
        public event Action OnRefreshTradeRequested;
        public event Action<ulong> OnLoadMoreTradeRequested;
        public event Action<MarketListingRow, int, bool> OnMarketBuyRequested;
        public event Action<MarketListingRow, int, bool> OnMarketSellRequested;
        public event Action<MushServerRequest, string> OnRequestChoiceSubmitted;
        public event Action<CameraRigMode> OnCameraModeRequested;
        public event Action OnStandFromHelmRequested;
        public event Action OnCycleTargetRequested;
        public event Action<int> OnCycleTargetDirectionRequested;
        public event Action OnCycleOrbitalCameraRequested;
        public event Action OnCycleBridgeHoloZoomRequested;
        public event Action OnSpaceQuickFireRequested;
        public event Action<string, bool> OnSpaceCombatHotkeyRequested;
        public event Action OnCloseReplayRequested;
        public event Action OnEscapePressedWithNoModal;
        public event Action OnBugReportRequested;
        public event Action OnClientUpdateInstallRequested;
        public event Action<ulong?> OnNarrativeBacklogRequested;

        public static TacSimHudController ActiveInstance { get; private set; }

        /// <summary>
        /// Non-serialized flag: always false when entering Play Mode from a saved scene so BuildHud()
        /// wires fresh runtime Button.onClick closures and InputField references.
        /// </summary>
        public bool IsInitialized { get; private set; }
        public TacSimMissionOverlays Overlays { get; private set; }
        public TacSimEconomyPanels EconomyPanels { get; private set; }
        public TacSimDisplayOptions DisplayOptions { get; private set; }
        public TacSimSolarSystemMap SolarMap { get; private set; }
        public TacSimGroundChartModal GroundChart { get; private set; }
        public TacSimUnitFrames UnitFrames { get; private set; }
        public TacSimTacticalMinimap Minimap { get; private set; }
        public TacSimCharacterSheet CharacterSheet { get; private set; }
        public TacSimInventoryModal InventoryModal { get; private set; }
        public TacSimTacticalBrackets TacticalBrackets { get; private set; }
        public TacSimOpsDirectory OpsDirectory { get; private set; }
        public TacSimFloatingCallouts FloatingCallouts { get; private set; }
        public TacSimCommandPalette CommandPalette { get; private set; }
        public TacSimKeybindHelp KeybindHelp { get; private set; }
        public TacSimSocialAndMailModal SocialModal { get; private set; }
        public TacSimQuestJournal QuestJournal { get; private set; }
        public TacSimTacticalOverview TacticalOverview { get; private set; }
        public TacSimReplayControlsHud ReplayHud { get; private set; }
        public TacSimSceneAndIntelModal SceneIntelModal { get; private set; }
        public TacSimBugReportModal BugReportModal { get; private set; }
        public ChatLogTab ActiveChatTab { get; private set; } = ChatLogTab.All;
        public int QuickActionSlotCount => _quickSlotActions.Count;
        public string GetQuickActionSlotLabel(int index) =>
            (index >= 0 && index < _quickSlotLabels.Count) ? _quickSlotLabels[index] : string.Empty;
        public bool IsDockingHudVisible => _dockingPanel != null && _dockingPanel.activeSelf;
        public string DockingTelemetrySnapshot => _dockingTelemetryText != null ? _dockingTelemetryText.text : string.Empty;
        public TradeTerminalTab ActiveTradeTab { get; private set; } = TradeTerminalTab.Exchange;
        public string ActiveHullRef => _activeHullRef;
        public string ActivePortHint => _activePortHint;
        public MushWsClient BoundWsClient => _boundWs;
        public bool IsLoginOverlayVisible => _loginPanel != null && _loginPanel.activeSelf;

        private TacSimMindTerminal ResolveActiveMindTerminal()
        {
            var term = TacSimMindTerminal.ActiveInstance;
            if (term == null) return null;
            if (Application.isPlaying) return term;
            if (ReferenceEquals(term.BoundHud, this)) return term;
            if (_boundWs != null && ReferenceEquals(term.BoundClient, _boundWs)) return term;
            return null;
        }

        /// <summary>
        /// True when any modal hosted inside `TacSimCanvas` (sortingOrder 20) is open.
        /// Used by `TacSimMindTerminal` so its top-right `[F10]` launcher pill never floats over
        /// another modal's `CLOSE [ESC]` button.
        /// </summary>
        public bool HasHudCanvasModalOpen =>
            (_modalPanel != null && _modalPanel.activeSelf) ||
            (_tradePanel != null && _tradePanel.activeSelf) ||
            (SolarMap != null && SolarMap.IsOpen) ||
            (GroundChart != null && GroundChart.IsOpen) ||
            (CharacterSheet != null && CharacterSheet.IsOpen) ||
            (InventoryModal != null && InventoryModal.IsOpen) ||
            (OpsDirectory != null && OpsDirectory.IsOpen) ||
            (CommandPalette != null && CommandPalette.IsOpen) ||
            (KeybindHelp != null && KeybindHelp.IsOpen) ||
            (SocialModal != null && SocialModal.IsOpen) ||
            (QuestJournal != null && QuestJournal.HasAnyModalOpen) ||
            (SceneIntelModal != null && SceneIntelModal.IsOpen) ||
            (DisplayOptions != null && DisplayOptions.IsOpen) ||
            (BugReportModal != null && BugReportModal.IsOpen) ||
            (Overlays != null && Overlays.IsLobbyModalOpen);

        /// <summary>Whether a window is open that compares prices or shows the locker.</summary>
        public bool ShowsPrices =>
            IsTradePanelOpen ||
            (InventoryModal != null && InventoryModal.IsOpen) ||
            (SolarMap != null && SolarMap.IsOpen) ||
            (GroundChart != null && GroundChart.IsOpen) ||
            (CharacterSheet != null && CharacterSheet.IsOpen) ||
            (OpsDirectory != null && OpsDirectory.IsOpen) ||
            (CommandPalette != null && CommandPalette.IsOpen) ||
            (QuestJournal != null && QuestJournal.HasAnyModalOpen);

        internal TacSimCoopOffer CoopOffer => _coopOffer ??= new TacSimCoopOffer(this);
        private TacSimCoopOffer _coopOffer;
        internal TacSimDetailLicense DetailLicense => _detailLicense ??= new TacSimDetailLicense(this, () => _boundTradeState?.Charter);
        private TacSimDetailLicense _detailLicense;

        /// <summary>Asks for the parts of the port feeds that the windows here show. It runs in every frame.</summary>
        public void FollowPortFeeds(PortFeedStore feeds)
        {
            EconomyPanels?.FollowFeeds(feeds, IsTradePanelOpen ? ActiveTradeTab : (TradeTerminalTab?)null);
            CharacterSheet?.FollowFeeds(feeds);
            Overlays?.FollowFeeds(feeds);
            bool sheet = CharacterSheet != null && CharacterSheet.IsOpen;
            bool advisor = IsTradePanelOpen && ActiveTradeTab == TradeTerminalTab.Industry && EconomyPanels.IsProfitAdvisorOpen;
            _boundTradeState?.Charter.Follow(feeds, sheet || advisor,
                sheet || advisor || (SolarMap != null && SolarMap.IsOpen) || (Overlays != null && Overlays.ShowsLicense) || DetailLicense.IsOpen);
            CoopOffer.Follow(feeds);
        }

        /// <summary>Takes in what the feeds have brought for the windows here.</summary>
        /// <param name="trade">Whether there is something new of `port.trade`.</param>
        public void ReadPortFeeds(bool trade)
        {
            if (trade) NoteShipAndPort();
            EconomyPanels?.ReadFeeds(trade);
            Overlays?.RefreshSimHistory();
            SolarMap?.ReadLicense();
            CoopOffer.Draw();
            DetailLicense.Draw();
            if (IsTradePanelOpen) RefreshTradeTerminal();
        }

        private TacSimContentStudioModal ResolveActiveContentStudio()
        {
            var studio = TacSimContentStudioModal.ActiveInstance;
            if (studio == null) return null;
            if (Application.isPlaying) return studio;
            if (ReferenceEquals(studio.BoundHud, this)) return studio;
            if (_boundWs != null && ReferenceEquals(studio.BoundClient, _boundWs)) return studio;
            return null;
        }

        public bool IsModalOpen
        {
            get
            {
                var term = ResolveActiveMindTerminal();
                var studio = ResolveActiveContentStudio();
                return HasHudCanvasModalOpen ||
                       (term != null && term.IsTerminalOpen) ||
                       (studio != null && studio.IsStudioOpen);
            }
        }

        public bool IsTextInputFocused
        {
            get
            {
                var studio = ResolveActiveContentStudio();
                return TacSimTextFields.AnyFocused ||
                       (studio != null && studio.HasFocusedInput) ||
                       (Application.isPlaying && TacSimContentStudioModal.IsAnyInputFocused) ||
                       (_loginPanel != null && _loginPanel.activeSelf);
            }
        }

        private const string PrefShowCommsTimestamps = "TacSim.ShowCommsTimestamps";

        public bool ShowCommsTimestamps { get; private set; }
        // Review B-154: Commit-paced sequential batch queue for Exchange Sell All & Fuel+Stores Top Up All.
        public TacSimBatchCommandQueue BatchQueue { get; } = new TacSimBatchCommandQueue();
        public bool IsCommsSearchOpen => _commsSearchRow != null && _commsSearchRow.activeSelf;
        public string CommsSearchQuery => _commsSearchQuery ?? string.Empty;
        public int VisibleFilteredLineCount { get; private set; }
        public int NarrativeBacklogLoadedCount => _seenBacklogSeqs.Count;
        public ulong? OldestNarrativeBacklogSeq => _oldestNarrativeBacklogSeq;
        public bool HasMoreNarrativeBacklog => _hasMoreNarrativeBacklog;

        private Font _uiFont;
        private Canvas _canvas;
        private MushWsClient _boundWs;
        private string _activeHullRef;
        private string _activePortHint;

        // Login / Avatar panel
        private GameObject _loginPanel;
        private GameObject _credentialsGroup;
        private GameObject _charSelectGroup;
        private Transform _charSelectListRoot;
        private InputField _urlInput;
        private InputField _accountInput;
        private InputField _passwordInput;
        private InputField _charNameInput;
        private Text _loginStatusText;
        private GameObject _loginUpdateBanner;
        private Text _loginUpdateText;
        private Button _loginUpdateNowBtn;
        private Button _topUpdateBtn;
        private Text _topUpdateBtnLabel;
        private GameObject _hudUpdateProgressBanner;
        private Text _hudUpdateProgressText;
        private PlayerAvatarPreset _selectedAvatar = PlayerAvatarPreset.StellarTrooperFemale;
        private readonly List<Image> _avatarButtons = new List<Image>();

        public string CurrentServerUrlText => _urlInput != null ? _urlInput.text.Trim() : "https://dev1.conclav.io";
        public bool IsUpdateBannerVisibleForTests => (_loginUpdateBanner != null && _loginUpdateBanner.activeSelf) || (_topUpdateBtn != null && _topUpdateBtn.gameObject.activeSelf);
        public string UpdateBannerTextForTests => _loginUpdateText != null ? _loginUpdateText.text : string.Empty;

        // Top bar & HUD density chrome
        private GameObject _hudRoot;
        private GameObject _topStripPanel;
        private GameObject _topRightClockPill;
        private GameObject _cinematicRestoreChip;
        private bool _isCinematicHudActive;
        private Text _locationText;
        private Text _netBadgeText;
        private Text _shipAndClockText;
        private Text _socialTopBtnLabel;
        private Image _socialTopBtnImage;
        private Text _logTopBtnLabel;
        private Image _logTopBtnImage;
        private Button _roomQuestBannerBtn;
        private Text _roomQuestBannerLabel;
        private Image _roomQuestBannerBg;
        private string _roomQuestBannerNpcId = string.Empty;
        private string _roomQuestBannerKey = string.Empty;
        private bool _roomQuestBannerIsRecoverRig;

        // Composing typing indicator debounce
        private bool _composingActive;
        private float _composingIdleAt;

        // [E] Interaction prompt
        private GameObject _interactBanner;
        private Text _interactTitleText;
        private Text _interactSubText;

        // Contextual Quick Actions strip (WoW/EQ 1-8 Unified Action Hotbar) & Bridge Helm Flight Deck bar
        private GameObject _quickActionsStripPanel;
        private Image _quickActionsContextBadgeBg;
        private Text _quickActionsContextBadgeText;
        private GameObject _contextFocusStripPanel;
        private Text _contextFocusStripText;
        private string _lastAnnouncedActionBarContext;
        private string _lastStanceTransitionNotice = string.Empty;
        private int _lastTriggeredActionSlotIndex = -1;
        private string _lastTriggeredActionSlotContext = string.Empty;
        private float _stancePulseUntilTime = -1f;
        private Transform _quickActionsContainer;
        private readonly List<Action> _quickSlotActions = new List<Action>();
        private readonly List<string> _quickSlotLabels = new List<string>();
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

        // Cold-arrival orientation welcome banner (Ceres Freeport Arrivals only, 0 active & 0 completed quests)
        private GameObject _arrivalWelcomeCard;
        private Button _arrivalWelcomeStartBtn;
        private bool _arrivalWelcomeDismissed;
        private string _arrivalWelcomeNpcId = string.Empty;
        private string _arrivalWelcomeQuestKey = string.Empty;
        public bool IsArrivalWelcomeVisibleForTests => _arrivalWelcomeCard != null && _arrivalWelcomeCard.activeSelf;
        public void TriggerArrivalWelcomeStartForTests() => HandleArrivalWelcomeStartClicked();
        public void DismissArrivalWelcomeForTests()
        {
            _arrivalWelcomeDismissed = true;
            if (_arrivalWelcomeCard != null) _arrivalWelcomeCard.SetActive(false);
        }

        // Tabbed Comms / Combat Log, Search Filter, Timestamps, Narrative Scrollback & Command History
        private RectTransform _commsPanelRect;
        private RectTransform _commsViewportRect;
        private bool _commsExpanded;
        private Text _commsExpandLabel;
        private Image _commsTimeBtnImg;
        private Image _commsFindBtnImg;
        private Button _commsHistoryBtn;
        private GameObject _commsSearchRow;
        private InputField _commsSearchInput;
        private Text _commsSearchCountText;
        private string _commsSearchQuery = string.Empty;
        private readonly HashSet<ulong> _seenBacklogSeqs = new HashSet<ulong>();
        private ulong? _oldestNarrativeBacklogSeq;
        private bool _hasMoreNarrativeBacklog = true;
        private readonly List<(ChatLogTab tab, string line)> _categorizedLogEntries = new List<(ChatLogTab, string)>();
        private readonly List<Image> _chatTabImages = new List<Image>();
        private readonly bool[] _chatTabUnread = new bool[5];
        private readonly List<string> _commandHistory = new List<string>();
        private int _commandHistoryCursor = -1;
        private int _pendingChatCaretToEndFrames;
        private const int MaxCommandHistory = 40;

        // Wave 213: Dynamic Room NPC Quick-Address Chips & Live Thinking Indicators
        private const int MaxRoomNpcQuickChips = 4;
        private GameObject _roomNpcAddressRow;
        private readonly List<Button> _roomNpcChipButtons = new List<Button>();
        private readonly List<Text> _roomNpcChipLabels = new List<Text>();
        private readonly List<Image> _roomNpcChipImages = new List<Image>();
        private readonly List<string> _roomNpcNames = new List<string>();
        private readonly List<string> _roomAllActorNames = new List<string>();
        private readonly HashSet<string> _thinkingNpcNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Chat Offer Bar (passage quotes, crew hiring, quest offers, survey/core/market confirms). A chip only
        // fills the input line; the player sends it (Q-53-6).
        private const int MaxChatOfferChips = 2;
        private struct ChatOfferChip
        {
            public string Key;
            public string TargetNpcId;
            public string Label;
            public string Command;
            public bool IsSecondary;
            public bool HasSignedToken;
        }
        private GameObject _chatOfferRow;
        private RectTransform _chatOfferRowRect;
        private RectTransform _modalViewportRect;
        private GameObject _modalOfferRow;
        private readonly List<Button> _modalOfferButtons = new List<Button>();
        private readonly List<Text> _modalOfferLabels = new List<Text>();
        private readonly List<Image> _modalOfferImages = new List<Image>();
        private readonly List<int> _modalOfferSlotIndices = new List<int>();
        private bool _hasPendingBoardOffer;
        private ChatOfferChip _pendingBoardOffer;
        public bool IsModalOfferRowVisible => _modalOfferRow != null && _modalOfferRow.activeSelf;
        public int VisibleModalOfferCount { get; private set; }
        private readonly List<Button> _chatOfferButtons = new List<Button>();
        private readonly List<Text> _chatOfferLabels = new List<Text>();
        private readonly List<Image> _chatOfferImages = new List<Image>();
        private Button _chatOfferDismissBtn;
        private readonly List<ChatOfferChip> _activeChatOffers = new List<ChatOfferChip>();
        private readonly Dictionary<string, string> _knownOfferActorNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static readonly Regex OfferActorHeaderRegex = new Regex(
            @"^([^:()\r\n]{2,60}?)\s+\(#(\d+)\):",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex OfferPassageTokenRegex = new Regex(
            @"\+passage/accept\s+#(\d+)=(\d+)\.(\d+)\.([0-9a-fA-F]{12,64})\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex OfferPassageShortRegex = new Regex(
            @"\+passage/accept\s+#(\d+)(?!=)\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex OfferPassageBoardRegex = new Regex(
            @"\+passage/board\s+#(\d+)\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex OfferCrewHireRegex = new Regex(
            @"\+sortie/hire\s+#(\d+)(?:=([0-9a-fA-F]{64}))?\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex OfferCrewBoardRegex = new Regex(
            @"\+sortie/board\s+#(\d+)\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex OfferQuestAcceptRegex = new Regex(
            @"\+quest/accept\s+#(\d+)=(\d+)\.([0-9a-fA-F]{12,64})\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex OfferQuestDeclineRegex = new Regex(
            @"\+quest/decline\s+#(\d+)=(\d+)\.([0-9a-fA-F]{12,64})\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex OfferSurveyAcceptRegex = new Regex(
            @"^\+survey/accept\s+([A-Za-z0-9_#-]+)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex OfferCoreAcceptRegex = new Regex(
            @"^\+core/accept\s+#(\d+)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        // The total on the server's own quote line, `Quote #42: 5 × 10.00 cr = 50.00 cr — good until ...`, or on
        // its price refusal, `Price moved: quote #42 priced at 50.00 cr (above your ...`.
        private static readonly Regex OfferQuoteTotalRegex = new Regex(
            @"^\s*(?:Quote #\d+: .+? = (?<total>.+?) — good until |Price moved: quote #\d+ priced at (?<total>.+?) \(above your )",
            RegexOptions.Compiled);
        private static readonly Regex OfferMarketAcceptRegex = new Regex(
            @"\+market/accept\s+#?(\d+)\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public bool IsChatOfferBarVisible => _chatOfferRow != null && _chatOfferRow.activeSelf;
        public IReadOnlyList<string> VisibleChatOfferLabelsForTests
        {
            get
            {
                var list = new List<string>();
                for (int i = 0; i < _activeChatOffers.Count && i < MaxChatOfferChips; i++)
                    list.Add(_activeChatOffers[i].Label);
                return list;
            }
        }
        public IReadOnlyList<string> VisibleChatOfferCommandsForTests
        {
            get
            {
                var list = new List<string>();
                for (int i = 0; i < _activeChatOffers.Count && i < MaxChatOfferChips; i++)
                    list.Add(_activeChatOffers[i].Command);
                return list;
            }
        }
        public bool ClickChatOfferForTests(int index)
        {
            if (index < 0 || index >= _chatOfferButtons.Count || _chatOfferButtons[index] == null || !_chatOfferButtons[index].gameObject.activeSelf)
                return false;
            _chatOfferButtons[index].onClick.Invoke();
            return true;
        }
        public void DismissChatOffersForTests()
        {
            if (_chatOfferDismissBtn != null)
                _chatOfferDismissBtn.onClick.Invoke();
            else
                ClearChatOffers();
        }

        public bool IsRoomNpcAddressBarVisible => _roomNpcAddressRow != null && _roomNpcAddressRow.activeSelf;
        public IReadOnlyList<string> VisibleRoomNpcChipLabelsForTests
        {
            get
            {
                var list = new List<string>();
                for (int i = 0; i < _roomNpcChipButtons.Count; i++)
                {
                    if (_roomNpcChipButtons[i] != null && _roomNpcChipButtons[i].gameObject.activeSelf && i < _roomNpcChipLabels.Count && _roomNpcChipLabels[i] != null)
                        list.Add(_roomNpcChipLabels[i].text);
                }
                return list;
            }
        }
        public string CurrentChatInputTextForTests => _chatInput != null ? _chatInput.text : string.Empty;
        public bool ClickRoomNpcAddressChipForTests(int index)
        {
            if (index < 0 || index >= _roomNpcChipButtons.Count) return false;
            var btn = _roomNpcChipButtons[index];
            if (btn == null || !btn.gameObject.activeSelf) return false;
            btn.onClick.Invoke();
            return true;
        }

        // Slice 1C: Visual Commodity Exchange, Dual Hold Bars & Sailing Plan Terminal
        private GameObject _tradePanel;
        private TacSimTradeAndShipState _boundTradeState;
        private SpaceFlightController _boundSpaceStage;
        private bool _tradeSailingTabActive;
        private Text _tradeHeaderText;
        private Text _tradeCreditsText;
        private Image _massBarFill;
        private Text _massBarLabel;
        private Image _volBarFill;
        private Text _volBarLabel;
        private Image _tankBarFill;
        private Text _tankBarLabel;
        private Image _storesBarFill;
        private Text _storesBarLabel;
        private GameObject _exchangeTabBody;
        private GameObject _sailingTabBody;
        private readonly List<Image> _tradeTabBtnImages = new List<Image>();
        private Text _tradeHelpBtnLabel;
        private GameObject _tradeHelpView;
        private Text _tradeHelpTitle;
        private ScrollRect _tradeHelpScroll;
        private bool _askingForTradeHelp;
        private Transform _listingsContentRoot;
        private ScrollRect _listingsScrollRect;
        private Scrollbar _listingsScrollbar;
        private readonly List<Image> _qtyPresetImages = new List<Image>();
        private readonly List<Image> _exchangeFilterImages = new List<Image>();
        private readonly List<Text> _exchangeFilterLabels = new List<Text>();
        private readonly List<Image> _destPortImages = new List<Image>();
        private readonly List<Text> _destPortTexts = new List<Text>();

        public enum ExchangeListingFilter
        {
            All = 0,
            BuyAsks = 1,
            SellBids = 2,
            Spreads = 3
        }

        private ExchangeListingFilter _exchangeListingFilter = ExchangeListingFilter.All;
        private InputField _exchangeSearchInput;
        private Button _exchangeSearchClearBtn;
        private Button _exchangeQuickInHoldBtn;
        private Image _exchangeQuickInHoldImg;
        private Button _exchangeQuickProfitableBtn;
        private Image _exchangeQuickProfitableImg;
        private Button _exchangeSpreadsFromHereBtn;
        private Image _exchangeSpreadsFromHereImg;
        private string _exchangeSearchQuery = string.Empty;
        private bool _exchangeOnlyInHold;
        private bool _exchangeOnlyProfitable;
        private bool _exchangeSpreadsFromHereOnly;
        private int _chatFocusArmedFrame = -10;
        private string _chatFocusArmedPrefix;

        private sealed class PooledSpreadCard
        {
            public GameObject Root;
            public Image Background;
            public Image IconImage;
            public Text TitleText;
            public Text SubText;
            public Button PrimaryButton;
            public Image PrimaryButtonBg;
            public Text PrimaryButtonLabel;
            public Action OnPrimaryClick;
            public Button SellPlotButton;
            public Image SellPlotButtonBg;
            public Text SellPlotButtonLabel;
            public Action OnSellPlotClick;
            // Wave NY: 2-click armed Load Plan into Sailing Plan (`+ship/order buy/depart/sell`)
            public Button LoadPlanButton;
            public Image LoadPlanButtonBg;
            public Text LoadPlanButtonLabel;
            public Action OnLoadPlanClick;
        }

        private bool _exchangeSpreadSortByNetPerDay;
        public bool ExchangeSpreadSortByNetPerDay => _exchangeSpreadSortByNetPerDay;
        public void SetExchangeSpreadSortByNetPerDayForTests(bool sortByNetPerDay)
        {
            _exchangeSpreadSortByNetPerDay = sortByNetPerDay;
            RebuildListingCards();
        }
        public bool TriggerBulletinSpreadLoadPlanForTests(int index)
        {
            if (index < 0 || index >= _spreadCardPool.Count) return false;
            var slot = _spreadCardPool[index];
            if (slot == null || slot.Root == null || !slot.Root.activeSelf || slot.LoadPlanButton == null || !slot.LoadPlanButton.gameObject.activeSelf || !slot.LoadPlanButton.interactable)
                return false;
            slot.LoadPlanButton.onClick.Invoke();
            return true;
        }

        private readonly List<PooledSpreadCard> _spreadCardPool = new List<PooledSpreadCard>();

        public ScrollRect ListingsScrollRectForTests => _listingsScrollRect;
        public Scrollbar ListingsScrollbarForTests => _listingsScrollbar;
        public ExchangeListingFilter ActiveExchangeListingFilter => _exchangeListingFilter;
        public string ActiveExchangeSearchQuery => _exchangeSearchQuery;
        public bool ExchangeOnlyInHold => _exchangeOnlyInHold;
        public bool ExchangeOnlyProfitable => _exchangeOnlyProfitable;
        public bool ExchangeSpreadsFromHereOnly => _exchangeSpreadsFromHereOnly;
        public InputField ExchangeSearchInputForTests => _exchangeSearchInput;
        public int VisibleExchangeListingCardCount { get; private set; }
        public int VisibleBulletinSpreadCardCount { get; private set; }
        public string FirstBulletinSpreadSummarySnapshot { get; private set; } = string.Empty;
        public bool IsBulletinRoundTripVisible => _bulletinRoundTripBanner != null && _bulletinRoundTripBanner.activeSelf;
        public bool IsBulletinRoundTripInteractable => _bulletinRoundTripBtn != null && _bulletinRoundTripBtn.gameObject.activeSelf && _bulletinRoundTripBtn.interactable;
        public string BulletinRoundTripSummarySnapshot { get; private set; } = string.Empty;
        public string BulletinRoundTripButtonLabelSnapshot => _bulletinRoundTripBtnLbl != null ? _bulletinRoundTripBtnLbl.text : string.Empty;
        public bool TriggerQueueBulletinRoundTripForTests() => TriggerQueueBulletinRoundTrip();
        public InputField ChatInputForTests => _chatInput;

        /// <summary>
        /// The Ceres-Phobos lane's 12 venue words (crates/tacsim/content/lane/ceres_phobos.json),
        /// labelled with the port name and its body. These are the only words `+ship/plan`,
        /// `+ship/order depart`, `+ship/undock` and `+helm/dock` accept as a destination.
        /// </summary>
        public static readonly (string code, string label)[] CorridorDestinations =
        {
            ("ceres", "Ceres Freeport (Ceres)"),
            ("stickney", "Stickney Yards (Phobos)"),
            ("luna", "Aitken Highport (Luna)"),
            ("deimos", "Voltaire Anchorage (Deimos)"),
            ("titan", "Ligeia Terminal (Titan)"),
            ("commons", "Freeport Commons (Ceres)"),
            ("kerwan", "Kerwan Floor (Ceres)"),
            ("ahuna", "Ahuna Flank (Ceres)"),
            ("juling", "Juling Shadow (Ceres)"),
            ("occator", "Occator Rim (Ceres)"),
            ("rheasilvia", "Rheasilvia Commons (Vesta)"),
            ("urvara", "Urvara Reach (Ceres)")
        };

        private Text _sailingPlanOutputText;
        // Wave E: Interactive Sailing Plan Order Cards + Bulletin Arbitrage Plot button
        private Button _exchangeProfitPlotBtn;
        private Text _exchangeProfitPlotBtnLbl;
        private Button _exchangeProfitLoopBtn;
        private Text _exchangeProfitLoopBtnLbl;
        private GameObject _sailingOrdersCardsPanel;
        private RectTransform _sailingOrdersCardsRt;
        private Text _sailingPlanHeaderText;
        private Button _sailingPlanPauseBtn;
        private Text _sailingPlanPauseBtnLbl;
        private Button _sailingTopLoopBtn;
        private Text _sailingTopLoopBtnLbl;
        private TacSimTradeAndShipState.BulletinCommoditySpreadRow _cachedTopSailingLoop;
        private bool _hasTopSailingLoop;
        private Button _sailingBackhaulBtn;
        private Text _sailingBackhaulBtnLbl;
        private TacSimTradeAndShipState.DestinationBackhaulBrief _cachedDestBackhaul;
        private bool _hasDestBackhaul;
        private Transform _sailingOrderCardsContent;
        private ParsedSailingPlan _lastParsedSailingPlan;

        private sealed class PooledSailingOrderRow
        {
            public GameObject Root;
            public Image Background;
            public Text Label;
            public Button MoveUpButton;
            public Button MoveDownButton;
            public Button SkipButton;
            public Button StrikeButton;
            public Action OnMoveUp;
            public Action OnMoveDown;
            public Action OnSkip;
            public Action OnStrike;
        }

        private readonly List<PooledSailingOrderRow> _sailingOrderRowPool = new List<PooledSailingOrderRow>();

        public int ParsedSailingOrderCount => _lastParsedSailingPlan != null ? _lastParsedSailingPlan.Orders.Count : 0;
        public int SailingPlanRemainingSlots => _lastParsedSailingPlan != null ? _lastParsedSailingPlan.RemainingSlots : ParsedSailingPlan.MaxOrders;
        public int ActiveSailingOrderCount => _lastParsedSailingPlan != null ? _lastParsedSailingPlan.ActiveOrderCount : 0;
        public bool IsSailingPlanQueueFull => _lastParsedSailingPlan != null && _lastParsedSailingPlan.IsQueueFull;
        public int RenderedSailingOrderCardCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _sailingOrderRowPool.Count; i++)
                    if (_sailingOrderRowPool[i].Root != null && _sailingOrderRowPool[i].Root.activeSelf) n++;
                return n;
            }
        }
        public Button SailingLegActionButtonForTests => _sailingLegActionBtn;
        public Button SailingClearQueueButtonForTests => _sailingClearQueueBtn;
        public string SailingPlanHeaderSnapshot => _sailingPlanHeaderText != null ? _sailingPlanHeaderText.text : string.Empty;
        public string SailingPlanStateSnapshot => _lastParsedSailingPlan != null ? _lastParsedSailingPlan.PlanState : string.Empty;
        public string SailingPlanPnlSnapshot { get; private set; } = string.Empty;
        public string TopBulletinLoopLabelSnapshot => _sailingTopLoopBtnLbl != null ? _sailingTopLoopBtnLbl.text : string.Empty;
        public bool IsTopBulletinLoopInteractable => _sailingTopLoopBtn != null && _sailingTopLoopBtn.gameObject.activeSelf && _sailingTopLoopBtn.interactable;
        public bool TriggerQueueTopBulletinLoopForTests() => TriggerQueueTopBulletinLoop();
        public string SailingBackhaulSummarySnapshot { get; private set; } = string.Empty;
        public bool IsSailingBackhaulButtonVisible => _sailingBackhaulBtn != null && _sailingBackhaulBtn.gameObject.activeSelf;
        public bool IsSailingBackhaulButtonInteractable => _sailingBackhaulBtn != null && _sailingBackhaulBtn.gameObject.activeSelf && _sailingBackhaulBtn.interactable;
        public string SailingBackhaulButtonLabelSnapshot => _sailingBackhaulBtnLbl != null ? _sailingBackhaulBtnLbl.text : string.Empty;
        public bool TriggerQueueDestinationBackhaulForTests() => TriggerQueueDestinationBackhaul();
        public bool TriggerExchangeProfitLoadPlotForTests() => TriggerExchangeProfitLoadPlot();
        public bool TriggerExchangeProfitLoadQueueLoopForTests(bool includeConsumableFill = false) =>
            TriggerExchangeProfitLoadQueueLoop(includeConsumableFill);
        public bool TriggerQueueSailingOrderLegForTests(
            string action,
            string goodSlug = null,
            int qty = 1,
            string qtyMode = "count",
            int priceLimitMajor = 0,
            string shortPolicy = "partial",
            string destPortId = null,
            bool viaKirkwood = false,
            int awaitRigSlot = 0,
            int awaitUntilIcHours = 0)
        {
            if (IsSailingPlanQueueFull) return false;
            string cmd = TacSimEconomyParsers.FormatSailingOrderLegCommand(
                action, goodSlug, qty, qtyMode, priceLimitMajor, shortPolicy, destPortId, viaKirkwood, awaitRigSlot, awaitUntilIcHours);
            if (string.IsNullOrEmpty(cmd)) return false;
            OnCommandSubmitted?.Invoke(cmd);
            return true;
        }
        public bool TriggerStrikeSailingOrderForTests(int orderId)
        {
            if (_lastParsedSailingPlan == null) return false;
            var found = _lastParsedSailingPlan.Orders.Find(o => o.OrderId == orderId);
            if (found == null || found.IsInflight || string.IsNullOrEmpty(found.StrikeCommand)) return false;
            _sailingOrderRowPool[_lastParsedSailingPlan.Orders.IndexOf(found)].StrikeButton.onClick.Invoke();
            return true;
        }
        public bool CanMoveSailingOrderForTests(int orderId, bool moveUp)
        {
            if (_lastParsedSailingPlan == null) return false;
            var found = _lastParsedSailingPlan.Orders.Find(o => o.OrderId == orderId);
            if (found == null) return false;
            return moveUp ? found.CanMoveUp : found.CanMoveDown;
        }
        public bool TriggerMoveSailingOrderForTests(int orderId, bool moveUp)
        {
            if (_lastParsedSailingPlan == null) return false;
            var found = _lastParsedSailingPlan.Orders.Find(o => o.OrderId == orderId);
            if (found == null) return false;
            string cmd = moveUp ? found.MoveUpCommand : found.MoveDownCommand;
            if (string.IsNullOrEmpty(cmd)) return false;
            OnCommandSubmitted?.Invoke(cmd);
            OnCommandSubmitted?.Invoke("+ship/orders");
            return true;
        }
        public bool TriggerToggleSailingPlanPauseForTests() => TriggerToggleSailingPlanPause();
        private const int MaxTabEchoLines = 64;
        private readonly Dictionary<TradeTerminalTab, List<string>> _tabEchoLines = new Dictionary<TradeTerminalTab, List<string>>
        {
            { TradeTerminalTab.Exchange, new List<string>() },
            { TradeTerminalTab.History, new List<string>() },
            { TradeTerminalTab.Jobs, new List<string>() },
            { TradeTerminalTab.Industry, new List<string>() },
            { TradeTerminalTab.Sailing, new List<string>() },
        };

        private sealed class PooledListingCard
        {
            public GameObject Root;
            public Image Background;
            public Image IconFrame;
            public Image IconImage;
            public Text Description;
            public Button ActionButton;
            public Image ActionButtonBg;
            public Text ActionButtonLabel;
            public Button DecButton;
            public Button IncButton;
            public Button MaxButton;
            public Text QtyStepText;
            public Action OnActionClick;
            public Action OnDecClick;
            public Action OnIncClick;
            public Action OnMaxClick;
        }

        private sealed class PooledVendorHoldRow
        {
            public GameObject Root;
            public Image Background;
            public Image IconFrame;
            public Image IconImage;
            public Text InfoText;
            public Button SellOneButton;
            public Text SellOneLabel;
            public Button SellAllButton;
            public Text SellAllLabel;
            public Action OnSellOne;
            public Action OnSellAll;
        }

        private readonly List<PooledListingCard> _listingCardPool = new List<PooledListingCard>();
        private readonly Dictionary<ulong, int> _listingRowQuantities = new Dictionary<ulong, int>();
        private readonly List<PooledVendorHoldRow> _vendorHoldRowPool = new List<PooledVendorHoldRow>();
        private RectTransform _vendorHoldPaneRect;
        private Transform _vendorHoldContentRoot;
        private Text _vendorHoldHeaderText;
        private GameObject _vendorHoldEmptyRow;
        private Text _vendorHoldEmptyText;
        public int VisibleVendorHoldRowCount { get; private set; }
        public string VendorHoldSummarySnapshot { get; private set; } = string.Empty;
        private GameObject _emptyListingsRow;
        private Text _emptyListingsText;
        private GameObject _loadMoreListingsRow;
        private GameObject _exchangeQuestBanner;
        private Image _exchangeQuestBannerImg;
        private Text _exchangeQuestBannerText;
        private Button _exchangeQuestQtyBtn;
        private Text _exchangeQuestQtyBtnLbl;
        private Button _exchangeSailJumpBtn;
        private Text _exchangeSailJumpBtnLbl;
        private Button _exchangeRefitClearBtn;
        private Text _exchangeRefitClearBtnLbl;
        private MarketListingRow _exchangeRefitClearRow;
        private int _exchangeRefitClearQty;
        private GameObject _exchangeProfitLoadBanner;
        private RectTransform _exchangeProfitLoadBannerRt;
        private Text _exchangeProfitLoadText;
        private Button _exchangeProfitLoadBtn;
        private Text _exchangeProfitLoadBtnLbl;
        private bool _hasExchangeProfitLoadPlan;
        private ProfitableCorridorLoadPlan _exchangeProfitLoadPlan;

        private GameObject _exchangeRouteTopUpBanner;
        private RectTransform _exchangeRouteTopUpBannerRt;
        private Text _exchangeRouteTopUpText;
        private Button _exchangeRouteTopUpAllBtn;
        private Text _exchangeRouteTopUpAllBtnLbl;
        private Button _exchangeRouteTopUpFuelBtn;
        private Text _exchangeRouteTopUpFuelBtnLbl;
        private Button _exchangeRouteTopUpStoresBtn;
        private Text _exchangeRouteTopUpStoresBtnLbl;
        private bool _hasExchangeRouteTopUpPlan;
        private RouteSupplyTopUpPlan _exchangeRouteTopUpPlan;

        private GameObject _exchangeSellCargoBanner;
        private RectTransform _exchangeSellCargoBannerRt;
        private Text _exchangeSellCargoText;
        private Button _exchangeSellCargoBtn;
        private Text _exchangeSellCargoBtnLbl;
        private Button _exchangeSellAllBtn;
        private Image _exchangeSellAllBtnBg;
        private Text _exchangeSellAllBtnLbl;
        private string _exchangeSellAllRestLabel = string.Empty;
        private readonly List<SellableCargoOffer> _exchangeLiquidationOffers = new List<SellableCargoOffer>();
        private bool _hasExchangeSellCargoOffer;
        private SellableCargoOffer _exchangeSellCargoOffer;
        private GameObject _bulletinRoundTripBanner;
        private Text _bulletinRoundTripText;
        private Button _bulletinRoundTripBtn;
        private Image _bulletinRoundTripBtnBg;
        private Text _bulletinRoundTripBtnLbl;
        private bool _hasBulletinRoundTrip;
        private TacSimTradeAndShipState.BulletinRoundTripLoop _boundBulletinRoundTrip;
        private enum ExchangeQuestJumpMode { Sail, RefitYard, TurnInNow, TurnInWayfinder, RecoverRig }
        private ExchangeQuestJumpMode _exchangeJumpMode;
        private string _exchangeTurnInCmd = string.Empty;
        private string _exchangeWayfinderRoomEntry = string.Empty;
        private RectTransform _listingsViewportRect;
        private GameObject _sailingQuestBanner;
        private Image _sailingQuestBannerImg;
        private Image _sailingQuestAccentImg;
        private Text _sailingQuestBannerText;
        private Button _sailingExchangeJumpBtn;
        private Text _sailingExchangeJumpBtnLbl;
        private bool _sailingExchangeJumpIsStepAshore;
        private bool _sailingExchangeJumpIsRecoverRig;
        private Button _sailingQuestActionBtn;
        private Text _sailingQuestActionBtnLbl;
        private enum SailingQuestActionMode { SelectPort, StepAshore, OpenExchange, TurnInNow, Wayfinder, RecoverRig }
        private SailingQuestActionMode _sailingActionMode;
        private string _sailingTurnInCmd = string.Empty;
        private RectTransform _sailingOrderRow1Rect;
        private RectTransform _sailingOrderRow2Rect;
        private RectTransform _sailingOrderRow3Rect;
        private RectTransform _sailingLegPreviewRect;
        private GameObject _sailingLegPreviewStrip;
        private Image _sailingLegPreviewBg;
        private Text _sailingLegPreviewLabel;
        private Button _sailingLegClampBtn;
        private Text _sailingLegClampBtnLbl;
        private Button _sailingLegActionBtn;
        private Text _sailingLegActionBtnLbl;
        private Button _sailingLegGoodBtn;
        private Text _sailingLegGoodBtnLbl;
        private Button _sailingLegQtyModeBtn;
        private Text _sailingLegQtyModeBtnLbl;
        private InputField _sailingLegQtyInput;
        private InputField _sailingLegLimitInput;
        private Button _sailingLegQueueBtn;
        private Text _sailingLegQueueBtnLbl;
        private Button _sailingClearQueueBtn;
        private Text _sailingClearQueueBtnLbl;
        /// <summary>The second press of every button here that spends or ends something. Closing the trade window drops it.</summary>
        private TacSimSecondPress _twiceHere;
        private TacSimSecondPress _twice => _twiceHere ??= new TacSimSecondPress(() => IsTradePanelOpen);
        private bool _sailingLegIsBuy = true;
        private string _sailingLegAction = "buy";
        private string _sailingLegSavedQtyText = "10";
        private string _sailingLegSavedAwaitHoursText = string.Empty;
        private int _sailingAwaitRigSlot;
        private int _sailingAwaitUntilHours;
        private int _sailingDepartAtIndex;
        private int _sailingDepartThrottleIndex;
        private string _sailingDepartAtCustom = string.Empty;
        private string _sailingDepartUntilCustom = string.Empty;
        private string _sailingDepartDestOverride = string.Empty;
        private bool _sailingDepartViaOverride;
        private int _sailingLegGoodIndex;
        private string _sailingLegQtyMode = "count";
        private int _sailingLegClampQty;
        private string _sailingLegPreviewCmd = string.Empty;
        private static readonly int[] SailingAwaitHourPresets = { 0, 12, 24, 48, 72 };
        // Review B-90: Only real shipped goods from `crates/tacsim/content/market/goods.json`.
        private static readonly string[] SailingLegGoods =
        {
            "metals", "volatiles", "structural_alloys", "industrial_parts",
            "carbon_feedstock", "instrument_boards", "propellant", "provisions",
            "carbon_ore", "metal_ore", "ice_ore"
        };
        private RectTransform _sailingOutputViewportRect;
        private RectTransform _sailingTextScrollViewportRect;
        private Button _sailingViaToggleBtn;
        private Text _sailingViaToggleLbl;
        private Button _sailingPlanBtn;
        private Text _sailingPlanBtnLbl;
        private Button _sailingUndockBtn;
        private Text _sailingUndockBtnLbl;
        private Button _sailingDepartBtn;
        private Text _sailingDepartBtnLbl;
        private Button _sailingQuickTopUpBtn;
        private Text _sailingQuickTopUpLbl;
        private bool _sailingQuickTopUpIsStepAshore;
        private bool _hasSailingQuickTopUpPlan;
        private RouteSupplyTopUpPlan _sailingQuickTopUpPlan;
        private Action _loadMoreAction;
        private string _lastListingsSignature;

        public int HighlightedQuestListingCount { get; private set; }
        public ulong FirstExchangeListingIdSnapshot { get; private set; }
        public string FirstExchangeListingTextSnapshot { get; private set; } = string.Empty;
        public bool IsExchangeQuestBannerVisible => _exchangeQuestBanner != null && _exchangeQuestBanner.activeSelf;
        public string ExchangeQuestBannerText => _exchangeQuestBannerText != null ? _exchangeQuestBannerText.text : string.Empty;
        public Color ExchangeQuestBannerColorSnapshot => _exchangeQuestBannerImg != null ? _exchangeQuestBannerImg.color : Color.clear;
        public bool IsExchangeSailJumpVisible => _exchangeSailJumpBtn != null && _exchangeSailJumpBtn.gameObject.activeSelf;
        public string ExchangeSailJumpLabelSnapshot => _exchangeSailJumpBtnLbl != null ? _exchangeSailJumpBtnLbl.text : string.Empty;
        public bool IsExchangeRefitClearVisible => _exchangeRefitClearBtn != null && _exchangeRefitClearBtn.gameObject.activeSelf;
        public string ExchangeRefitClearLabelSnapshot => _exchangeRefitClearBtnLbl != null ? _exchangeRefitClearBtnLbl.text : string.Empty;
        public bool TriggerExchangeRefitClearForTests()
        {
            if (_exchangeRefitClearRow == null || _exchangeRefitClearQty <= 0) return false;
            Sell(_exchangeRefitClearRow, _exchangeRefitClearQty, false);
            return true;
        }
        public bool IsExchangeRouteTopUpVisible => _exchangeRouteTopUpBanner != null && _exchangeRouteTopUpBanner.activeSelf;
        public string ExchangeRouteTopUpTextSnapshot => _exchangeRouteTopUpText != null ? _exchangeRouteTopUpText.text : string.Empty;
        public RectTransform ExchangeRouteTopUpBannerRectForTests => _exchangeRouteTopUpBannerRt;
        public bool IsExchangeRouteTopUpAllVisible => _exchangeRouteTopUpAllBtn != null && _exchangeRouteTopUpAllBtn.gameObject.activeSelf;
        public string ExchangeRouteTopUpAllLabelSnapshot => _exchangeRouteTopUpAllBtnLbl != null ? _exchangeRouteTopUpAllBtnLbl.text : string.Empty;
        public bool IsExchangeRouteTopUpFuelVisible => _exchangeRouteTopUpFuelBtn != null && _exchangeRouteTopUpFuelBtn.gameObject.activeSelf;
        public string ExchangeRouteTopUpFuelLabelSnapshot => _exchangeRouteTopUpFuelBtnLbl != null ? _exchangeRouteTopUpFuelBtnLbl.text : string.Empty;
        public bool IsExchangeRouteTopUpStoresVisible => _exchangeRouteTopUpStoresBtn != null && _exchangeRouteTopUpStoresBtn.gameObject.activeSelf;
        public string ExchangeRouteTopUpStoresLabelSnapshot => _exchangeRouteTopUpStoresBtnLbl != null ? _exchangeRouteTopUpStoresBtnLbl.text : string.Empty;

        public bool IsExchangeProfitLoadVisible => _exchangeProfitLoadBanner != null && _exchangeProfitLoadBanner.activeSelf;
        public string ExchangeProfitLoadTextSnapshot => _exchangeProfitLoadText != null ? _exchangeProfitLoadText.text : string.Empty;
        public string ExchangeProfitLoadButtonLabelSnapshot => _exchangeProfitLoadBtnLbl != null ? _exchangeProfitLoadBtnLbl.text : string.Empty;
        public RectTransform ExchangeProfitLoadBannerRectForTests => _exchangeProfitLoadBannerRt;

        public bool IsExchangeSellCargoVisible => _exchangeSellCargoBanner != null && _exchangeSellCargoBanner.activeSelf;
        public string ExchangeSellCargoTextSnapshot => _exchangeSellCargoText != null ? _exchangeSellCargoText.text : string.Empty;
        public string ExchangeSellCargoButtonLabelSnapshot => _exchangeSellCargoBtnLbl != null ? _exchangeSellCargoBtnLbl.text : string.Empty;
        public bool IsExchangeSellAllVisible => _exchangeSellAllBtn != null && _exchangeSellAllBtn.gameObject.activeSelf;
        public bool IsExchangeSellAllInteractable => _exchangeSellAllBtn != null && _exchangeSellAllBtn.gameObject.activeSelf && _exchangeSellAllBtn.interactable;
        public bool IsExchangeSellAllArmed => _twice.IsArmed(SellAllCommands(), _exchangeSellAllRestLabel);
        public string ExchangeSellAllButtonLabelSnapshot => _exchangeSellAllBtnLbl != null ? _exchangeSellAllBtnLbl.text : string.Empty;
        public string ExchangeHoldLiquidationSummarySnapshot { get; private set; } = string.Empty;
        public bool TriggerExchangeSellAllForTests() => TriggerExchangeSellAll();
        public RectTransform ExchangeSellCargoBannerRectForTests => _exchangeSellCargoBannerRt;
        public bool TriggerExchangeProfitLoadForTests() => TriggerExchangeProfitLoadBuy();
        public bool IsSailingQuestBannerVisible => _sailingQuestBanner != null && _sailingQuestBanner.activeSelf;
        public string SailingQuestBannerText => _sailingQuestBannerText != null ? _sailingQuestBannerText.text : string.Empty;
        public string SailingOutputSnapshot => _sailingPlanOutputText != null ? _sailingPlanOutputText.text : string.Empty;
        public bool IsSailingViaToggleVisible => _sailingViaToggleBtn != null && _sailingViaToggleBtn.gameObject.activeSelf;
        public string SailingViaToggleLabelSnapshot => _sailingViaToggleLbl != null ? _sailingViaToggleLbl.text : string.Empty;
        public void ToggleSailingViaModeForTests() => ToggleSailingViaKirkwood();
        public void TriggerSailingPlanForTests() => InvokeSailingCorridorCommand("+ship/plan");
        public void TriggerSailingUndockForTests() => InvokeSailingCorridorCommand("+ship/undock");
        public void TriggerSailingQueueDepartForTests() => InvokeSailingCorridorCommand("+ship/order depart");
        public bool IsSailingPlanInteractable => _sailingPlanBtn != null && _sailingPlanBtn.interactable;
        public string SailingPlanLabelSnapshot => _sailingPlanBtnLbl != null ? _sailingPlanBtnLbl.text : string.Empty;
        public bool IsSailingUndockInteractable => _sailingUndockBtn != null && _sailingUndockBtn.interactable;
        public string SailingUndockLabelSnapshot => _sailingUndockBtnLbl != null ? _sailingUndockBtnLbl.text : string.Empty;
        public bool IsSailingQueueDepartInteractable => _sailingDepartBtn != null && _sailingDepartBtn.interactable;
        public string SailingQueueDepartLabelSnapshot => _sailingDepartBtnLbl != null ? _sailingDepartBtnLbl.text : string.Empty;
        public bool IsSailingLegPreviewVisible => _sailingLegPreviewStrip != null && _sailingLegPreviewStrip.activeSelf;
        public string SailingLegPreviewSummarySnapshot => _sailingLegPreviewLabel != null ? _sailingLegPreviewLabel.text : string.Empty;
        public string SailingLegPreviewCommandSnapshot => _sailingLegPreviewCmd;
        public int SailingLegClampQtySnapshot => _sailingLegClampQty;
        public bool IsSailingLegClampVisible => _sailingLegClampBtn != null && _sailingLegClampBtn.gameObject.activeSelf;
        public string SailingLegClampLabelSnapshot => _sailingLegClampBtnLbl != null ? _sailingLegClampBtnLbl.text : string.Empty;
        public bool IsSailingLegQueueInteractable => _sailingLegQueueBtn != null && _sailingLegQueueBtn.interactable;
        public string SailingLegQueueButtonLabelSnapshot => _sailingLegQueueBtnLbl != null ? _sailingLegQueueBtnLbl.text : string.Empty;
        public bool IsSailingClearArmed => _twice.IsArmed("+ship/order clear", SailingPlanName);
        public string SailingClearButtonLabelSnapshot => _sailingClearQueueBtnLbl != null ? _sailingClearQueueBtnLbl.text : string.Empty;
        public bool TriggerSailingClearQueueForTests() => TriggerSailingClearQueue();
        public void SetSailingAwaitLegForTests(int rigSlot = 0, int untilIcHours = 0)
        {
            _sailingLegAction = "await";
            _sailingLegIsBuy = false;
            _sailingAwaitRigSlot = Mathf.Clamp(rigSlot, 0, TacSimEconomyParsers.MaxBayRigSlots);
            _sailingAwaitUntilHours = untilIcHours > 0
                ? Mathf.Clamp(untilIcHours, 1, TacSimEconomyParsers.MaxAwaitRigIcHours)
                : 0;
            if (_sailingLegQtyInput != null)
                _sailingLegQtyInput.text = _sailingAwaitUntilHours > 0
                    ? _sailingAwaitUntilHours.ToString(CultureInfo.InvariantCulture)
                    : string.Empty;
            RefreshSailingLegPreview();
        }
        public void SetSailingDepartLegForTests(
            string destPort,
            string departAt = "",
            string departUntil = "",
            int? throttlePermille = null,
            bool viaKirkwood = false)
        {
            _sailingLegAction = "depart";
            _sailingLegIsBuy = false;
            _sailingDepartDestOverride = (destPort ?? string.Empty).Trim().ToLowerInvariant();
            _sailingDepartAtCustom = (departAt ?? string.Empty).Trim();
            _sailingDepartUntilCustom = (departUntil ?? string.Empty).Trim();
            _sailingDepartViaOverride = viaKirkwood;
            int tIdx = Array.IndexOf(TacSimEconomyParsers.DepartThrottlePresets, throttlePermille);
            _sailingDepartThrottleIndex = tIdx >= 0 ? tIdx : 0;
            if (_sailingLegQtyInput != null) _sailingLegQtyInput.text = _sailingDepartAtCustom;
            if (_sailingLegLimitInput != null) _sailingLegLimitInput.text = _sailingDepartUntilCustom;
            RefreshSailingLegPreview();
        }
        public void SetSailingLegDraftForTests(bool isBuy, string goodSlug, int qty, string qtyMode = "count", int priceLimitMajor = 0)
        {
            _sailingLegIsBuy = isBuy;
            _sailingLegAction = isBuy ? "buy" : "sell";
            if (!string.IsNullOrWhiteSpace(goodSlug))
            {
                string want = goodSlug.Trim().ToLowerInvariant();
                for (int i = 0; i < SailingLegGoods.Length; i++)
                {
                    if (string.Equals(SailingLegGoods[i], want, StringComparison.OrdinalIgnoreCase))
                    {
                        _sailingLegGoodIndex = i;
                        break;
                    }
                }
            }
            _sailingLegQtyMode = string.IsNullOrWhiteSpace(qtyMode) ? "count" : qtyMode.Trim().ToLowerInvariant();
            if (_sailingLegQtyInput != null && qty > 0)
                _sailingLegQtyInput.text = qty.ToString(CultureInfo.InvariantCulture);
            if (_sailingLegLimitInput != null)
                _sailingLegLimitInput.text = priceLimitMajor > 0 ? priceLimitMajor.ToString(CultureInfo.InvariantCulture) : string.Empty;
            RefreshSailingLegPreview();
        }
        public bool TriggerClampSailingLegQtyForTests()
        {
            if (_sailingLegClampQty <= 0) return false;
            _sailingLegQtyMode = "count";
            if (_sailingLegQtyInput != null)
                _sailingLegQtyInput.text = _sailingLegClampQty.ToString(CultureInfo.InvariantCulture);
            RefreshSailingLegPreview();
            return true;
        }
        public bool TriggerQueueCustomSailingLegForTests()
        {
            if (IsSailingPlanQueueFull || string.IsNullOrEmpty(_sailingLegPreviewCmd)) return false;
            _twice.Disarm();
            OnCommandSubmitted?.Invoke(_sailingLegPreviewCmd);
            OnCommandSubmitted?.Invoke("+ship/orders");
            return true;
        }
        public Color SailingUndockColorSnapshot =>
            _sailingUndockBtn != null && _sailingUndockBtn.GetComponent<Image>() != null
                ? _sailingUndockBtn.GetComponent<Image>().color
                : Color.clear;
        public bool IsSailingQuickTopUpVisible => _sailingQuickTopUpBtn != null && _sailingQuickTopUpBtn.gameObject.activeSelf;
        public string SailingQuickTopUpLabelSnapshot => _sailingQuickTopUpLbl != null ? _sailingQuickTopUpLbl.text : string.Empty;
        public bool TriggerSailingQuickTopUpForTests() => TriggerSailingQuickTopUp();
        public string SailingPreflightSummarySnapshot { get; private set; } = string.Empty;
        public bool IsSailingExchangeJumpVisible => _sailingExchangeJumpBtn != null && _sailingExchangeJumpBtn.gameObject.activeSelf;
        public string SailingExchangeJumpLabelForTests => _sailingExchangeJumpBtnLbl != null ? _sailingExchangeJumpBtnLbl.text : string.Empty;
        public string SailingQuestActionLabelSnapshot => _sailingQuestActionBtnLbl != null ? _sailingQuestActionBtnLbl.text : string.Empty;
        public Color SailingQuestBannerAccentColorSnapshot => _sailingQuestAccentImg != null ? _sailingQuestAccentImg.color : Color.clear;
        public Color SailingQuestActionColorSnapshot =>
            _sailingQuestActionBtn != null && _sailingQuestActionBtn.GetComponent<Image>() != null
                ? _sailingQuestActionBtn.GetComponent<Image>().color
                : Color.clear;
        public int HighlightedQuestPortIndex { get; private set; } = -1;
        public int CurrentVenuePortIndex { get; private set; } = -1;
        public string QuestHighlightedPortLabelSnapshot =>
            HighlightedQuestPortIndex >= 0 && HighlightedQuestPortIndex < _destPortTexts.Count && _destPortTexts[HighlightedQuestPortIndex] != null
                ? _destPortTexts[HighlightedQuestPortIndex].text
                : string.Empty;
        public string CurrentVenuePortLabelSnapshot =>
            CurrentVenuePortIndex >= 0 && CurrentVenuePortIndex < _destPortTexts.Count && _destPortTexts[CurrentVenuePortIndex] != null
                ? _destPortTexts[CurrentVenuePortIndex].text
                : string.Empty;

        // Modal dialog
        private GameObject _modalPanel;
        private Text _modalHeaderText;
        private Text _modalBodyText;
        private ScrollRect _modalScrollRect;
        private Transform _modalButtonsRoot;
        private InputField _npcSayInput;
        private Text _npcSayPlaceholderText;
        private string _activeNpcTargetName;
        private bool _modalNpcThinking;
        private string _modalCommandPrefix;
        private MushServerRequest _activeServerRequest;
        private string _modalBaseIntro = string.Empty;
        private readonly List<string> _modalResponseLines = new List<string>();
        public bool IsNpcModalThinking => _modalNpcThinking;

        // 6-DOF Docking Telemetry Panel
        private GameObject _dockingPanel;
        private Text _dockingTelemetryText;
        private readonly Image[] _gatePills = new Image[5];
        private readonly Text[] _gateLabels = new Text[5];
        private Button _dockBrakeBtn;
        private Button _dockDampBtn;
        private Text _dockDampLbl;
        private Button _dockAssistBtn;
        private Text _dockAssistLbl;
        private Button _dockAbortBtn;

        // Comms drawer
        private Text _commsLogText;
        private ScrollRect _commsScrollRect;
        private InputField _chatInput;
        private readonly Queue<string> _logLines = new Queue<string>();
        private const int MaxLogLines = 45;

        private void Awake()
        {
            ActiveInstance = this;
            MushWsClient.OnInstanceCreated += HandleWsClientCreated;
            if (MushWsClient.LatestInstance != null)
                BindWsClient(MushWsClient.LatestInstance);
        }

        private void OnDestroy()
        {
            if (ActiveInstance == this)
                ActiveInstance = null;
            MushWsClient.OnInstanceCreated -= HandleWsClientCreated;
            UnbindWsClient();
            if (_boundTradeState != null)
            {
                _boundTradeState.OnStateChanged -= HandleBoundTradeStateChanged;
                _boundTradeState.OnTradeDeltasDetected -= HandleBoundTradeDeltasDetected;
                _boundTradeState = null;
            }
        }

        private void HandleWsClientCreated(MushWsClient client)
        {
            BindWsClient(client);
        }

        public void BindWsClient(MushWsClient client)
        {
            if (_boundWs == client) return;
            UnbindWsClient();
            _boundWs = client;
            if (_boundWs != null)
            {
                _boundWs.OnRoomReceived += HandleWsRoomReceived;
                _boundWs.OnFatalSessionEnded += HandleWsFatalSessionEnded;
            }
        }

        private void UnbindWsClient()
        {
            if (_boundWs == null) return;
            _boundWs.OnRoomReceived -= HandleWsRoomReceived;
            _boundWs.OnFatalSessionEnded -= HandleWsFatalSessionEnded;
            _boundWs = null;
        }

        private void HandleWsFatalSessionEnded(string _)
        {
            ResetSessionState();
        }

        /// <summary>`port.trade` has said anew which ship is the player's, and where they stand.</summary>
        private void NoteShipAndPort()
        {
            if (_boundTradeState.ShipView.State == PortSectionState.Data || _boundTradeState.ShipView.State == PortSectionState.NotHere)
                _activeHullRef = _boundTradeState.ShipHullId.Length > 0 ? _boundTradeState.ShipHullId : null;
            foreach (string named in new[] { _boundTradeState.ActiveVenue, _boundTradeState.AboardDockedPortHint, _boundTradeState.ShipDockedPort })
            {
                string port = CanonicalizeCorridorPort(named);
                if (string.IsNullOrEmpty(port)) continue;
                _activePortHint = port;
                return;
            }
        }

        private void HandleWsRoomReceived(MushRoomView rv)
        {
            if (rv == null) return;
            if (rv.TacSim != null)
            {
                string candidateHull = !string.IsNullOrEmpty(rv.TacSim.HullId) ? rv.TacSim.HullId : rv.TacSim.OwnHull;
                if (TacSimEconomyPanels.IsValidHullDbref(candidateHull))
                    _activeHullRef = candidateHull.Trim();

                string p = CanonicalizeCorridorPort(rv.TacSim.Port);
                if (string.IsNullOrEmpty(p))
                    p = CanonicalizeCorridorPort(rv.TacSim.PortEntry);
                if (!string.IsNullOrEmpty(p))
                    _activePortHint = p;
            }
            if (rv.Atlas != null)
            {
                string packPort = CanonicalizeCorridorPort(rv.Atlas.Pack);
                if (string.IsNullOrEmpty(packPort))
                    packPort = CanonicalizeCorridorPort(rv.Atlas.NeighborhoodPack);
                if (!string.IsNullOrEmpty(packPort))
                    _activePortHint = packPort;
            }
        }

        public void SetActiveHullRef(string hullRef)
        {
            _activeHullRef = TacSimEconomyPanels.IsValidHullDbref(hullRef) ? hullRef.Trim() : null;
        }

        public void SetActivePortHint(string portCode)
        {
            _activePortHint = CanonicalizeCorridorPort(portCode);
        }

        public static string CanonicalizeCorridorPort(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string s = raw.Trim().ToLowerInvariant();
            if (s == "stickney" || s.Contains("stickney") || s.Contains("phobos")) return "stickney";
            if (s == "luna" || s.Contains("luna") || s.Contains("aitken")) return "luna";
            if (s == "deimos" || s.Contains("deimos") || s.Contains("voltaire")) return "deimos";
            if (s == "titan" || s.Contains("titan") || s.Contains("ligeia")) return "titan";
            if (s == "rheasilvia" || s.Contains("rheasilvia") || s.Contains("vesta")) return "rheasilvia";
            if (s == "kerwan" || s.Contains("kerwan")) return "kerwan";
            if (s == "ahuna" || s.Contains("ahuna")) return "ahuna";
            if (s == "juling" || s.Contains("juling")) return "juling";
            if (s == "occator" || s.Contains("occator")) return "occator";
            if (s == "urvara" || s.Contains("urvara")) return "urvara";
            if (s == "commons" || s.Contains("commons")) return "commons";
            if (s == "ceres" || s.Contains("ceres") || s.Contains("freeport")) return "ceres";
            return null;
        }

        public string ResolveDockTarget()
        {
            if (_boundTradeState != null)
            {
                string sel = CanonicalizeCorridorPort(_boundTradeState.SelectedDestinationPort);
                if (!string.IsNullOrEmpty(sel)) return sel;
            }
            if (!string.IsNullOrEmpty(_activePortHint))
                return _activePortHint;
            return "ceres";
        }

        public string ResolveDockCommand() => $"+helm/dock {ResolveDockTarget()}";

        public void ResetSessionState()
        {
            TacSimSecondPress.DropWaiting();
            _activeServerRequest = null;
            _activeNpcTargetName = null;
            _modalNpcThinking = false;
            _modalCommandPrefix = null;
            RefreshModalOfferRow();
            _modalBaseIntro = string.Empty;
            _modalResponseLines.Clear();
            _activeHullRef = null;
            _activePortHint = null;
            _lastListingsSignature = null;
            _composingActive = false;

            if (_tradePanel != null) _tradePanel.SetActive(false);
            if (_modalPanel != null) _modalPanel.SetActive(false);
            if (_dockingPanel != null) _dockingPanel.SetActive(false);
            if (_interactBanner != null) _interactBanner.SetActive(false);
            if (_helmFlightBar != null) _helmFlightBar.SetActive(false);
            if (_bridgeHoloCtrlStrip != null) _bridgeHoloCtrlStrip.SetActive(false);

            _logLines.Clear();
            _categorizedLogEntries.Clear();
            ClearChatOffers(clearKnownActors: true);
            _seenBacklogSeqs.Clear();
            _oldestNarrativeBacklogSeq = null;
            _hasMoreNarrativeBacklog = true;
            _commsSearchQuery = string.Empty;
            VisibleFilteredLineCount = 0;
            if (_commsSearchInput != null) _commsSearchInput.SetTextWithoutNotify(string.Empty);
            if (_commsSearchRow != null) _commsSearchRow.SetActive(false);
            UpdateCommsViewportInsets();
            _commandHistoryCursor = _commandHistory.Count;
            for (int i = 0; i < _chatTabUnread.Length; i++) _chatTabUnread[i] = false;
            ActiveChatTab = ChatLogTab.All;
            RefreshChatTabHighlights();
            if (_commsLogText != null) _commsLogText.text = string.Empty;
            if (_chatInput != null) _chatInput.text = string.Empty;
            if (_npcSayInput != null) _npcSayInput.text = string.Empty;
            if (_passwordInput != null) _passwordInput.text = string.Empty;

            foreach (var kv in _tabEchoLines)
                kv.Value.Clear();

            if (_sailingPlanOutputText != null)
                _sailingPlanOutputText.text = "Select a corridor destination above to dry-run burn/stores (+ship/plan) or queue automated captain's orders (+ship/order).";
            ResetSailingLegBuilder();
            _exchangeListingFilter = ExchangeListingFilter.All;
            ResetExchangeSearchFilters(rebuild: false);
            RefreshExchangeFilterVisuals();

            EconomyPanels?.ResetSessionState();
            Overlays?.ResetSessionState();
            SolarMap?.ResetSessionState();
            GroundChart?.ResetSessionState();
            CharacterSheet?.ResetSessionState();
            InventoryModal?.ResetSessionState();
            _listingRowQuantities.Clear();
            OpsDirectory?.ResetSessionState();
            CommandPalette?.ResetSessionState();
            KeybindHelp?.ResetSessionState();
            SocialModal?.ResetSessionState();
            QuestJournal?.ResetSessionState();
            SceneIntelModal?.ResetSessionState();
            TacticalOverview?.ResetSessionState();
            ReplayHud?.ResetSessionState();
            TacticalBrackets?.ResetSessionState();
            FloatingCallouts?.ResetSessionState();
            UnitFrames?.ResetSessionState();
            Minimap?.ResetSessionState();
            ResolveActiveMindTerminal()?.ResetSessionState();
        }

        public void BuildHud()
        {
            ActiveInstance = this;
            _uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (_uiFont == null)
                _uiFont = Font.CreateDynamicFontFromOSFont("Consolas", 14);

            EnsureEventSystem();

            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                var ch = transform.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(ch);
                else DestroyImmediate(ch);
            }
            _avatarButtons.Clear();
            _qtyPresetImages.Clear();
            _destPortImages.Clear();
            _tradeTabBtnImages.Clear();
            _chatTabImages.Clear();
            _quickSlotActions.Clear();
            _quickSlotLabels.Clear();
            _listingCardPool.Clear();
            _listingRowQuantities.Clear();
            _vendorHoldRowPool.Clear();
            _vendorHoldPaneRect = null;
            _vendorHoldContentRoot = null;
            _vendorHoldHeaderText = null;
            _vendorHoldEmptyRow = null;
            _vendorHoldEmptyText = null;
            _emptyListingsRow = null;
            _emptyListingsText = null;
            _loadMoreListingsRow = null;
            _loadMoreAction = null;
            _lastListingsSignature = null;
            _lastQuickActionKey = null;
            _lastQuickActionSeated = null;
            _lastQuickActionUnderWay = null;
            _lastQuickActionHullWrecked = null;
            _lastQuickActionDockingActive = null;
            _lastQuickActionRefitBlocked = null;
            _lastQuickActionNeedsRigRecovery = null;
            _lastQuickActionOreHoldReady = null;
            _lastQuickActionOriginRestockBlocked = null;
            _lastQuickActionDockedBeforeSurface = null;
            _lastQuickActionStepAshoreReason = DockedStepAshoreReason.None;
            _lastQuickActionSecondaryTurnInKey = null;
            _lastQuickActionBerthLowSupplies = null;
            _lastQuickActionBerthLowFuel = null;
            _lastQuickActionBerthReady = null;
            _lastQuickActionInteriorSellCr = -1;
            _lastQuickActionInteriorFuelAdd = -1;
            _lastQuickActionInteriorStoresAdd = -1;
            BerthBoardingSummarySnapshot = string.Empty;
            IsBerthLowSuppliesWarning = false;
            if (Application.isPlaying && MushWsClient.LatestInstance != null && _boundWs == null)
                BindWsClient(MushWsClient.LatestInstance);

            var canvasGo = new GameObject("TacSimCanvas");
            canvasGo.transform.SetParent(transform, false);
            _canvas = canvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 20;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = TacSimDisplayOptions.ComputeScaledReferenceResolution(TacSimDisplayOptions.CurrentUiScale);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            BuildActiveGameplayHud(canvasGo.transform);
            BuildLoginAndAvatarOverlay(canvasGo.transform);

            Overlays = gameObject.GetComponent<TacSimMissionOverlays>() ?? gameObject.AddComponent<TacSimMissionOverlays>();
            Overlays.BuildOverlays(_hudRoot.transform, _uiFont);

            ReplayHud = gameObject.GetComponent<TacSimReplayControlsHud>() ?? gameObject.AddComponent<TacSimReplayControlsHud>();
            ReplayHud.BuildHud(_hudRoot.transform, _uiFont);

            UnitFrames = gameObject.GetComponent<TacSimUnitFrames>() ?? gameObject.AddComponent<TacSimUnitFrames>();
            UnitFrames.BuildFrames(_hudRoot.transform, _uiFont);

            Minimap = gameObject.GetComponent<TacSimTacticalMinimap>() ?? gameObject.AddComponent<TacSimTacticalMinimap>();
            Minimap.BuildMinimap(_hudRoot.transform, _uiFont);

            TacticalOverview = gameObject.GetComponent<TacSimTacticalOverview>() ?? gameObject.AddComponent<TacSimTacticalOverview>();
            TacticalOverview.BuildDrawer(_hudRoot.transform, _uiFont);

            SolarMap = gameObject.GetComponent<TacSimSolarSystemMap>() ?? gameObject.AddComponent<TacSimSolarSystemMap>();
            SolarMap.BuildModal(_hudRoot.transform, _uiFont);

            GroundChart = gameObject.GetComponent<TacSimGroundChartModal>() ?? gameObject.AddComponent<TacSimGroundChartModal>();
            GroundChart.BuildModal(_hudRoot.transform, _uiFont);

            CharacterSheet = gameObject.GetComponent<TacSimCharacterSheet>() ?? gameObject.AddComponent<TacSimCharacterSheet>();
            CharacterSheet.BuildModal(_hudRoot.transform, _uiFont);

            InventoryModal = gameObject.GetComponent<TacSimInventoryModal>() ?? gameObject.AddComponent<TacSimInventoryModal>();
            InventoryModal.BuildModal(_hudRoot.transform, _uiFont);

            OpsDirectory = gameObject.GetComponent<TacSimOpsDirectory>() ?? gameObject.AddComponent<TacSimOpsDirectory>();
            OpsDirectory.BuildUi(_hudRoot.transform, _uiFont);

            QuestJournal = gameObject.GetComponent<TacSimQuestJournal>() ?? gameObject.AddComponent<TacSimQuestJournal>();
            QuestJournal.BuildUi(_hudRoot.transform, _uiFont);
            Overlays?.BindQuestJournal(QuestJournal);
            GroundChart?.BindQuestJournal(QuestJournal);
            SolarMap?.BindQuestJournal(QuestJournal);
            QuestJournal?.BindSolarMap(SolarMap);
            OpsDirectory?.BindQuestJournal(QuestJournal);
            OpsDirectory?.BindSolarMap(SolarMap);
            CharacterSheet?.BindQuestJournal(QuestJournal);
            CharacterSheet?.BindSolarMap(SolarMap);
            QuestJournal.OnQuestsPanelUpdated += () =>
            {
                _lastListingsSignature = null;
                RefreshSailingQuestGuidance();
                RefreshQuestTopBadgeAndRoomBanner();
                RefreshEconomyPanelsQuestGuidance();
                if (_quickActionsContainer != null && _lastQuickActionKey != null && _lastQuickActionSeated.HasValue)
                {
                    string key = _lastQuickActionKey;
                    bool seated = _lastQuickActionSeated.Value;
                    _lastQuickActionKey = null;
                    RefreshContextualQuickActions(key, seated);
                }
                if (_tradePanel != null && _tradePanel.activeSelf)
                    RefreshTradeTerminal();
            };

            SceneIntelModal = gameObject.GetComponent<TacSimSceneAndIntelModal>() ?? gameObject.AddComponent<TacSimSceneAndIntelModal>();
            SceneIntelModal.BuildUi(_hudRoot.transform, _uiFont);

            SocialModal = gameObject.GetComponent<TacSimSocialAndMailModal>() ?? gameObject.AddComponent<TacSimSocialAndMailModal>();
            SocialModal.BuildModal(_hudRoot.transform, _uiFont);
            SocialModal.OnUnreadMailCountChanged += UpdateSocialMailBadge;

            KeybindHelp = gameObject.GetComponent<TacSimKeybindHelp>() ?? gameObject.AddComponent<TacSimKeybindHelp>();
            KeybindHelp.BuildModal(_hudRoot.transform, _uiFont);

            CommandPalette = gameObject.GetComponent<TacSimCommandPalette>() ?? gameObject.AddComponent<TacSimCommandPalette>();
            CommandPalette.BuildModal(_hudRoot.transform, _uiFont);
            CommandPalette.BindQuestJournal(QuestJournal);
            CommandPalette.BindSolarMap(SolarMap);

            DisplayOptions = gameObject.GetComponent<TacSimDisplayOptions>() ?? gameObject.AddComponent<TacSimDisplayOptions>();
            DisplayOptions.BuildModal(canvasGo.transform, _uiFont);
            DisplayOptions.OnHudDensityChanged -= ApplyHudDensityPreset;
            DisplayOptions.OnHudDensityChanged += ApplyHudDensityPreset;
            DisplayOptions.ApplyStartupPreferences();

            BugReportModal = gameObject.GetComponent<TacSimBugReportModal>() ?? gameObject.AddComponent<TacSimBugReportModal>();
            BugReportModal.BuildModal(canvasGo.transform, _uiFont);
            BugReportModal.OnReportSubmitted += msg =>
            {
                AppendLogLine($"<color=#55FFAA>[BUG REPORT]</color> {MushProtocol.EscapeUnityRichText(msg)}");
            };

            var restoreBtn = CreateButton(canvasGo.transform, "[F9] RESTORE HUD", new Color(0.08f, 0.16f, 0.24f, 0.78f), () => DisplayOptions?.ToggleCinematicHudMode());
            restoreBtn.name = "CinematicRestoreChip";
            SetRect(restoreBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-156f, -38f), new Vector2(-14f, -10f));
            _cinematicRestoreChip = restoreBtn.gameObject;
            _cinematicRestoreChip.SetActive(false);

            if (_modalPanel != null) _modalPanel.transform.SetAsLastSibling();
            if (_tradePanel != null) _tradePanel.transform.SetAsLastSibling();
            ApplyHudDensityPreset(TacSimDisplayOptions.CurrentHudDensity);

            IsInitialized = true;
            ShowLoginOverlay(true, "Sign in to mushd (e.g. https://dev1.conclav.io) to enter the 2350 Corridor.");
        }

        public bool IsCinematicHudActive => _isCinematicHudActive;

        public void ApplyHudDensityPreset(TacSimHudDensityPreset preset)
        {
            _isCinematicHudActive = preset == TacSimHudDensityPreset.Cinematic;
            bool showChrome = !_isCinematicHudActive;
            if (_topStripPanel != null) _topStripPanel.SetActive(showChrome);
            if (_topRightClockPill != null) _topRightClockPill.SetActive(showChrome);
            if (_commsPanelRect != null) _commsPanelRect.gameObject.SetActive(showChrome);
            if (_quickActionsStripPanel != null && _isCinematicHudActive)
                _quickActionsStripPanel.SetActive(false);
            UnitFrames?.SetHiddenByHudPreset(_isCinematicHudActive);
            Minimap?.SetHiddenByHudPreset(_isCinematicHudActive);
            if (_cinematicRestoreChip != null)
                _cinematicRestoreChip.SetActive(_isCinematicHudActive && !IsLoginOverlayVisible);
            RefreshQuestTopBadgeAndRoomBanner();
        }

        private static EventSystem EnsureEventSystem()
        {
            var es = FindAnyObjectByType<EventSystem>();
            if (es == null)
            {
                var esGo = new GameObject("EventSystem");
                es = esGo.AddComponent<EventSystem>();
            }
            if (es.GetComponent<BaseInputModule>() == null)
            {
                es.gameObject.AddComponent<StandaloneInputModule>();
            }
            // A clicked button stays selected, and Unity presses the selected button again on Space or Enter
            // and moves the selection on W, A, S and D. Those keys fire and drive here. A focused text field reads
            // its own keys. Enter does not focus a field again once it has sent its line, so a field that is
            // written to line after line takes the focus back itself.
            es.sendNavigationEvents = false;
            return es;
        }

        private void BuildActiveGameplayHud(Transform root)
        {
            _hudRoot = CreatePanel(root, "GameplayHud", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.clear);

            // 0. Pooled 3D Screen-Space Tactical Brackets & Floating Callouts Layers (rendered behind HUD panels & modals)
            TacticalBrackets = gameObject.GetComponent<TacSimTacticalBrackets>() ?? gameObject.AddComponent<TacSimTacticalBrackets>();
            TacticalBrackets.BuildLayer(_hudRoot.transform, _uiFont);
            TacticalBrackets.OnDockAbortClicked += () => OnCommandSubmitted?.Invoke("ui:dock_abort");

            FloatingCallouts = gameObject.GetComponent<TacSimFloatingCallouts>() ?? gameObject.AddComponent<TacSimFloatingCallouts>();
            FloatingCallouts.BuildLayer(_hudRoot.transform, _uiFont);

            // 1. Top Telemetry Strip
            var topBar = CreatePanel(_hudRoot.transform, "TopStrip", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(16f, -64f), new Vector2(-16f, -10f), new Color(0.04f, 0.07f, 0.11f, 0.86f));
            _topStripPanel = topBar;
            _locationText = CreateText(topBar.transform, "CERES FREEPORT — PORT WATCH ARRIVALS [PUBLIC DECK]", 18, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.82f, 0.94f, 1f));
            _locationText.resizeTextForBestFit = true;
            _locationText.resizeTextMinSize = 11;
            _locationText.resizeTextMaxSize = 18;
            SetRect(_locationText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(18f, 0f), new Vector2(-824f, 0f));

            // 1a. Dedicated dark-backed Top-Right Clock & Network Status Card (docked cleanly above TacticalMinimap at x = -232..-16)
            // Keeps IC clock, ship state, and [ONLINE] badge high-contrast and completely clear of TopStrip buttons at every UI scale!
            _topRightClockPill = CreatePanel(_hudRoot.transform, "TopRightClockPill", new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-232f, -108f), new Vector2(-16f, -68f), new Color(0.03f, 0.06f, 0.11f, 0.95f));
            _netBadgeText = CreateText(_topRightClockPill.transform, "[DISCONNECTED]", 10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.62f, 0.72f, 0.82f));
            _netBadgeText.resizeTextForBestFit = true;
            _netBadgeText.resizeTextMinSize = 8;
            _netBadgeText.resizeTextMaxSize = 10;
            SetRect(_netBadgeText.rectTransform, new Vector2(0f, 0.56f), new Vector2(1f, 1f), new Vector2(8f, 0f), new Vector2(-8f, -2f));

            _shipAndClockText = CreateText(_topRightClockPill.transform, "IC 08:00 UTC | HULL: UNCHARTERED", 10, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.74f, 0.90f, 1f));
            _shipAndClockText.resizeTextForBestFit = true;
            _shipAndClockText.resizeTextMinSize = 8;
            _shipAndClockText.resizeTextMaxSize = 11;
            _shipAndClockText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_shipAndClockText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0.60f), new Vector2(8f, 2f), new Vector2(-8f, 0f));

            _topUpdateBtn = CreateButton(topBar.transform, "UPDATE!", new Color(0.14f, 0.56f, 0.36f), () => OnClientUpdateInstallRequested?.Invoke());
            _topUpdateBtn.name = "TopUpdateAvailableButton";
            SetRect(_topUpdateBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-896f, 6f), new Vector2(-824f, -6f));
            ConfigureTopStripButtonLabel(_topUpdateBtn);
            _topUpdateBtnLabel = _topUpdateBtn.GetComponentInChildren<Text>();
            _topUpdateBtn.gameObject.SetActive(false);

            var cargoTopBtn = CreateButton(topBar.transform, "[I] CARGO", new Color(0.16f, 0.44f, 0.42f), () => InventoryModal?.ToggleOpen());
            cargoTopBtn.name = "TopCargoButton";
            SetRect(cargoTopBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-820f, 6f), new Vector2(-754f, -6f));
            ConfigureTopStripButtonLabel(cargoTopBtn);

            _hudUpdateProgressBanner = CreatePanel(_hudRoot.transform, "HudUpdateProgressBanner", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-240f, -104f), new Vector2(240f, -70f), new Color(0.06f, 0.24f, 0.18f, 0.96f));
            _hudUpdateProgressText = CreateText(_hudUpdateProgressBanner.transform, string.Empty, 13, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.75f, 1f, 0.86f));
            SetRect(_hudUpdateProgressText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-10f, 0f));
            _hudUpdateProgressBanner.SetActive(false);

            var bugTopBtn = CreateButton(topBar.transform, "[BUG]", new Color(0.56f, 0.22f, 0.20f), () => OnBugReportRequested?.Invoke());
            bugTopBtn.name = "TopBugReportButton";
            SetRect(bugTopBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-748f, 6f), new Vector2(-700f, -6f));
            ConfigureTopStripButtonLabel(bugTopBtn);

            var keysTopBtn = CreateButton(topBar.transform, "[F1]", new Color(0.14f, 0.30f, 0.42f), () => KeybindHelp?.ToggleOpen());
            SetRect(keysTopBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-694f, 6f), new Vector2(-654f, -6f));
            ConfigureTopStripButtonLabel(keysTopBtn);

            var socTopBtn = CreateButton(topBar.transform, "[O] SOC", new Color(0.14f, 0.38f, 0.40f), () => SocialModal?.ToggleOpen());
            SetRect(socTopBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-648f, 6f), new Vector2(-584f, -6f));
            _socialTopBtnLabel = socTopBtn.GetComponentInChildren<Text>();
            _socialTopBtnImage = socTopBtn.GetComponent<Image>();
            ConfigureTopStripButtonLabel(socTopBtn);

            var logTopBtn = CreateButton(topBar.transform, "[J] LOG", new Color(0.32f, 0.28f, 0.14f), () => QuestJournal?.ToggleOpen());
            SetRect(logTopBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-578f, 6f), new Vector2(-512f, -6f));
            _logTopBtnLabel = logTopBtn.GetComponentInChildren<Text>();
            _logTopBtnImage = logTopBtn.GetComponent<Image>();
            ConfigureTopStripButtonLabel(logTopBtn);

            // 1b. Center-Top Contextual Room Quest Action Banner (click to open NPC Quest Dialog directly)
            // Docked strictly between TargetUnitFrame (`x = 16..562`) and TacticalMinimap (`x = -232..-16`) so zero overlap at any UI scale.
            _roomQuestBannerBtn = CreateButton(_hudRoot.transform, "[!] QUEST AVAILABLE", new Color(0.56f, 0.39f, 0.10f, 0.94f), HandleRoomQuestBannerClicked);
            _roomQuestBannerBtn.name = "RoomQuestActionBanner";
            SetRect(_roomQuestBannerBtn.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(572f, -106f), new Vector2(-244f, -70f));
            _roomQuestBannerLabel = _roomQuestBannerBtn.GetComponentInChildren<Text>();
            if (_roomQuestBannerLabel != null)
            {
                _roomQuestBannerLabel.fontSize = 13;
                _roomQuestBannerLabel.resizeTextForBestFit = true;
                _roomQuestBannerLabel.resizeTextMinSize = 10;
                _roomQuestBannerLabel.resizeTextMaxSize = 13;
                _roomQuestBannerLabel.fontStyle = FontStyle.Bold;
                _roomQuestBannerLabel.color = new Color(1f, 0.96f, 0.80f);
            }
            _roomQuestBannerBg = _roomQuestBannerBtn.GetComponent<Image>();
            _roomQuestBannerBtn.gameObject.SetActive(false);

            var navTopBtn = CreateButton(topBar.transform, "[N] NAV", new Color(0.14f, 0.38f, 0.44f), () => OpsDirectory?.ToggleOpen());
            SetRect(navTopBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-506f, 6f), new Vector2(-444f, -6f));
            ConfigureTopStripButtonLabel(navTopBtn);

            var sheetTopBtn = CreateButton(topBar.transform, "[C] SHEET", new Color(0.16f, 0.36f, 0.44f), () => CharacterSheet?.ToggleOpen());
            SetRect(sheetTopBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-438f, 6f), new Vector2(-362f, -6f));
            ConfigureTopStripButtonLabel(sheetTopBtn);

            var chartTopBtn = CreateButton(topBar.transform, "[M] MAP", new Color(0.16f, 0.34f, 0.48f), () => SolarMap?.SetOpen(!(SolarMap != null && SolarMap.IsOpen)));
            SetRect(chartTopBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-356f, 6f), new Vector2(-290f, -6f));
            ConfigureTopStripButtonLabel(chartTopBtn);

            var optionsTopBtn = CreateButton(topBar.transform, "OPTIONS", new Color(0.14f, 0.26f, 0.38f), () => DisplayOptions?.SetOpen(true));
            SetRect(optionsTopBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-284f, 6f), new Vector2(-210f, -6f));
            ConfigureTopStripButtonLabel(optionsTopBtn);

            // 2. Center-Bottom [E] Contextual Interaction Banner (strictly clear of CommsDrawer `x=14..436` and Right Quest Tracker `x=-232..-16`)
            _interactBanner = CreatePanel(_hudRoot.transform, "InteractBanner", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(452f, 100f), new Vector2(-244f, 168f), new Color(0.05f, 0.12f, 0.18f, 0.94f));
            _interactTitleText = CreateText(_interactBanner.transform, "[E] Inspect", 18, FontStyle.Bold, TextAnchor.UpperCenter, new Color(0.35f, 0.95f, 0.72f));
            SetRect(_interactTitleText.rectTransform, new Vector2(0f, 0.45f), new Vector2(1f, 1f), new Vector2(12f, -6f), new Vector2(-12f, 0f));
            _interactSubText = CreateText(_interactBanner.transform, "", 14, FontStyle.Normal, TextAnchor.LowerCenter, new Color(0.78f, 0.88f, 0.95f));
            SetRect(_interactSubText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0.5f), new Vector2(12f, 6f), new Vector2(-12f, 0f));
            _interactBanner.SetActive(false);

            // 2b. Cold-Arrival Welcome Banner (Ceres Arrivals, fresh pilot with 0 active/completed quests)
            // Anchored strictly right of CommsDrawer (`x = 452`) and left of PinnedObjectiveTracker (`x = -244`) so never hidden beneath chat!
            _arrivalWelcomeCard = CreatePanel(_hudRoot.transform, "ArrivalWelcomeCard", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(452f, 100f), new Vector2(-244f, 164f), new Color(0.04f, 0.11f, 0.17f, 0.95f));
            var awText = CreateText(_arrivalWelcomeCard.transform, "<b>WELCOME TO CERES FREEPORT</b>\nStart the optional 7-step Guided Tour with Maren Halvorsen, or explore freely.", 12, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.86f, 0.95f, 1f));
            awText.supportRichText = true;
            awText.resizeTextForBestFit = true;
            awText.resizeTextMinSize = 10;
            awText.resizeTextMaxSize = 12;
            SetRect(awText.rectTransform, new Vector2(0f, 0f), new Vector2(0.62f, 1f), new Vector2(12f, 4f), new Vector2(-6f, -4f));
            _arrivalWelcomeStartBtn = CreateButton(_arrivalWelcomeCard.transform, "START TOUR", new Color(0.14f, 0.54f, 0.34f), HandleArrivalWelcomeStartClicked);
            SetRect(_arrivalWelcomeStartBtn.GetComponent<RectTransform>(), new Vector2(0.63f, 0.16f), new Vector2(0.83f, 0.84f), Vector2.zero, Vector2.zero);
            ConfigureTopStripButtonLabel(_arrivalWelcomeStartBtn);
            var awDismissBtn = CreateButton(_arrivalWelcomeCard.transform, "DISMISS", new Color(0.20f, 0.26f, 0.34f), DismissArrivalWelcomeForTests);
            SetRect(awDismissBtn.GetComponent<RectTransform>(), new Vector2(0.84f, 0.16f), new Vector2(0.98f, 0.84f), Vector2.zero, Vector2.zero);
            ConfigureTopStripButtonLabel(awDismissBtn);
            _arrivalWelcomeCard.SetActive(false);

            // 3. Bottom-Right Diegetic Unified Context Action Strip + Seated Bridge Flight Strip
            // Anchored strictly to the right of CommsDrawer (`x = 452 .. -16`) so narrow aspect ratios (e.g. 1100x756) never overlap!
            _quickActionsStripPanel = CreatePanel(_hudRoot.transform, "QuickActionStrip", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(452f, 16f), new Vector2(-16f, 64f), new Color(0.04f, 0.07f, 0.11f, 0.90f));
            var badgeGo = CreatePanel(_quickActionsStripPanel.transform, "ContextStanceBadge", new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(8f, 8f), new Vector2(116f, -8f), new Color(0.10f, 0.42f, 0.58f, 0.96f));
            _quickActionsContextBadgeBg = badgeGo.GetComponent<Image>();
            TacSimUiTheme.ApplySlotChrome(_quickActionsContextBadgeBg, _quickActionsContextBadgeBg.color);
            _quickActionsContextBadgeText = CreateText(badgeGo.transform, "Station Walk", 10, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.92f, 0.98f, 1f));
            SetRect(_quickActionsContextBadgeText.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 0f), new Vector2(-4f, 0f));

            var slotsRow = CreatePanel(_quickActionsStripPanel.transform, "QuickActionSlots", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(124f, 0f), Vector2.zero, Color.clear);
            var hlg = slotsRow.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 7f;
            hlg.padding = new RectOffset(0, 10, 7, 7);
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            _quickActionsContainer = slotsRow.transform;

            // Wave 194: Unified 5-Stance Focus / Target Telemetry & Stance-Swap Readout Strip
            _contextFocusStripPanel = CreatePanel(_hudRoot.transform, "ContextFocusStrip", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(452f, 68f), new Vector2(-16f, 92f), new Color(0.05f, 0.11f, 0.17f, 0.88f));
            _contextFocusStripText = CreateText(_contextFocusStripPanel.transform, "Station Walk | Ready", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.76f, 0.92f, 1f));
            SetRect(_contextFocusStripText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-10f, 0f));

            BuildHelmFlightDeckBar(_hudRoot.transform);

            // 4. Bottom-Left Tabbed Comms & Combat Log Drawer (WoW/EQ tabs + history recall + search filter + timestamps + quick-prefix pills + expand toggle + Up/Down history)
            if (Application.isPlaying)
                ShowCommsTimestamps = PlayerPrefs.GetInt(PrefShowCommsTimestamps, 0) != 0;

            var commsPanel = CreatePanel(_hudRoot.transform, "CommsDrawer", new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(14f, 16f), new Vector2(436f, 282f), new Color(0.03f, 0.05f, 0.08f, 0.96f));
            _commsPanelRect = commsPanel.GetComponent<RectTransform>();
            _commsExpanded = false;

            var chatTabStrip = CreatePanel(commsPanel.transform, "CommsTabStrip", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -26f), new Vector2(-118f, -4f), Color.clear);
            var ctHlg = chatTabStrip.AddComponent<HorizontalLayoutGroup>();
            ctHlg.spacing = 3f;
            ctHlg.childControlWidth = true;
            ctHlg.childControlHeight = true;
            ctHlg.childForceExpandWidth = true;
            string[] chatTabLabels = { "ALL", "LOCAL", "COMMS", "COMBAT", "SYS" };
            for (int i = 0; i < chatTabLabels.Length; i++)
            {
                var capturedTab = (ChatLogTab)i;
                var tb = CreateButton(chatTabStrip.transform, chatTabLabels[i], new Color(0.10f, 0.18f, 0.26f), () => SelectChatLogTab(capturedTab));
                var tTxt = tb.GetComponentInChildren<Text>();
                if (tTxt != null) tTxt.fontSize = 9;
                _chatTabImages.Add(tb.GetComponent<Image>());
            }

            _commsHistoryBtn = CreateButton(commsPanel.transform, "<<", new Color(0.12f, 0.24f, 0.34f), RequestEarlierNarrativeBacklog);
            SetRect(_commsHistoryBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-114f, -26f), new Vector2(-88f, -4f));
            var histLbl = _commsHistoryBtn.GetComponentInChildren<Text>();
            if (histLbl != null) histLbl.fontSize = 10;

            var findBtn = CreateButton(commsPanel.transform, "?", new Color(0.12f, 0.24f, 0.34f), ToggleCommsSearch);
            SetRect(findBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-86f, -26f), new Vector2(-62f, -4f));
            _commsFindBtnImg = findBtn.GetComponent<Image>();
            var findLbl = findBtn.GetComponentInChildren<Text>();
            if (findLbl != null) findLbl.fontSize = 10;

            var timeBtn = CreateButton(commsPanel.transform, "T", new Color(0.12f, 0.24f, 0.34f), () => SetShowCommsTimestamps(!ShowCommsTimestamps));
            SetRect(timeBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-60f, -26f), new Vector2(-36f, -4f));
            _commsTimeBtnImg = timeBtn.GetComponent<Image>();
            var timeLbl = timeBtn.GetComponentInChildren<Text>();
            if (timeLbl != null) timeLbl.fontSize = 10;

            var expBtn = CreateButton(commsPanel.transform, "^", new Color(0.14f, 0.24f, 0.34f), ToggleCommsExpanded);
            SetRect(expBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-34f, -26f), new Vector2(-8f, -4f));
            _commsExpandLabel = expBtn.GetComponentInChildren<Text>();
            if (_commsExpandLabel != null) _commsExpandLabel.fontSize = 11;

            _commsSearchRow = CreatePanel(commsPanel.transform, "CommsSearchRow", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -52f), new Vector2(-8f, -28f), new Color(0.05f, 0.10f, 0.16f, 0.96f));
            _commsSearchInput = CreateInputField(_commsSearchRow.transform, "Filter log (plain text)...", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(2f, 1f), new Vector2(-78f, -1f));
            _commsSearchInput.onValueChanged.AddListener(SetCommsSearchQuery);
            _commsSearchCountText = CreateText(_commsSearchRow.transform, "", 10, FontStyle.Bold, TextAnchor.MiddleRight, new Color(0.62f, 0.86f, 0.98f));
            SetRect(_commsSearchCountText.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-76f, 0f), new Vector2(-24f, 0f));
            var clearSearchBtn = CreateButton(_commsSearchRow.transform, "X", new Color(0.32f, 0.14f, 0.16f), () => { SetCommsSearchQuery(string.Empty); ToggleCommsSearch(); });
            SetRect(clearSearchBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-22f, 1f), new Vector2(-2f, -1f));
            _commsSearchRow.SetActive(false);

            RefreshChatTabHighlights();
            RefreshCommsToolbarVisuals();

            var commsViewport = CreatePanel(commsPanel.transform, "CommsViewport", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(12f, 64f), new Vector2(-12f, -32f), Color.clear);
            _commsViewportRect = commsViewport.GetComponent<RectTransform>();
            commsViewport.AddComponent<RectMask2D>();
            _commsScrollRect = commsViewport.AddComponent<ScrollRect>();

            _commsLogText = CreateText(commsViewport.transform, "<color=#66BBFF>[COMMS]</color> Welcome to Ceres Freeport, 2350.", 13, FontStyle.Normal, TextAnchor.LowerLeft, new Color(0.84f, 0.90f, 0.95f));
            _commsLogText.supportRichText = true;
            _commsLogText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _commsLogText.verticalOverflow = VerticalWrapMode.Overflow;
            var commsFitter = _commsLogText.gameObject.AddComponent<ContentSizeFitter>();
            commsFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            commsFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _commsLogText.rectTransform.anchorMin = new Vector2(0f, 0f);
            _commsLogText.rectTransform.anchorMax = new Vector2(1f, 0f);
            _commsLogText.rectTransform.pivot = new Vector2(0.5f, 0f);
            _commsLogText.rectTransform.offsetMin = Vector2.zero;
            _commsLogText.rectTransform.offsetMax = Vector2.zero;

            _commsScrollRect.viewport = commsViewport.GetComponent<RectTransform>();
            _commsScrollRect.content = _commsLogText.rectTransform;
            _commsScrollRect.horizontal = false;
            _commsScrollRect.vertical = true;
            _commsScrollRect.movementType = ScrollRect.MovementType.Clamped;
            _commsScrollRect.scrollSensitivity = 28f;

            // Wave 213: Dynamic Room NPC Quick-Address Bar (auto-hidden when 0 active NPCs are in room)
            _roomNpcAddressRow = CreatePanel(commsPanel.transform, "RoomNpcAddressBar", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(10f, 62f), new Vector2(-10f, 80f), new Color(0.05f, 0.11f, 0.18f, 0.90f));
            var npcRowHlg = _roomNpcAddressRow.AddComponent<HorizontalLayoutGroup>();
            npcRowHlg.spacing = 4f;
            npcRowHlg.padding = new RectOffset(4, 4, 1, 1);
            npcRowHlg.childControlWidth = true;
            npcRowHlg.childControlHeight = true;
            npcRowHlg.childForceExpandWidth = false;
            var npcTag = CreateText(_roomNpcAddressRow.transform, "TALK:", 10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.56f, 0.86f, 0.98f));
            var npcTagLe = npcTag.gameObject.AddComponent<LayoutElement>();
            npcTagLe.preferredWidth = 36f;
            npcTagLe.flexibleWidth = 0f;
            _roomNpcChipButtons.Clear();
            _roomNpcChipLabels.Clear();
            _roomNpcChipImages.Clear();
            for (int c = 0; c < MaxRoomNpcQuickChips; c++)
            {
                int slotIdx = c;
                var chipBtn = CreateButton(_roomNpcAddressRow.transform, "NPC", new Color(0.11f, 0.28f, 0.38f, 0.95f), () => HandleRoomNpcQuickChipClicked(slotIdx));
                var le = chipBtn.gameObject.AddComponent<LayoutElement>();
                le.flexibleWidth = 1f;
                le.minWidth = 48f;
                var lbl = chipBtn.GetComponentInChildren<Text>();
                if (lbl != null)
                {
                    lbl.fontSize = 10;
                    lbl.fontStyle = FontStyle.Bold;
                    lbl.resizeTextForBestFit = true;
                    lbl.resizeTextMinSize = 8;
                    lbl.resizeTextMaxSize = 11;
                }
                chipBtn.gameObject.SetActive(false);
                _roomNpcChipButtons.Add(chipBtn);
                _roomNpcChipLabels.Add(lbl);
                _roomNpcChipImages.Add(chipBtn.GetComponent<Image>());
            }
            _roomNpcAddressRow.SetActive(false);

            // Chat Offer Bar (auto-hidden when no actionable offer is present)
            _chatOfferRow = CreatePanel(commsPanel.transform, "ChatOfferActionBar", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(10f, 82f), new Vector2(-10f, 106f), new Color(0.04f, 0.16f, 0.15f, 0.95f));
            _chatOfferRowRect = _chatOfferRow.GetComponent<RectTransform>();
            var offerHlg = _chatOfferRow.AddComponent<HorizontalLayoutGroup>();
            offerHlg.spacing = 4f;
            offerHlg.padding = new RectOffset(5, 4, 2, 2);
            offerHlg.childControlWidth = true;
            offerHlg.childControlHeight = true;
            offerHlg.childForceExpandWidth = false;
            var offerTag = CreateText(_chatOfferRow.transform, "OFFER:", 10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.42f, 0.98f, 0.72f));
            var offerTagLe = offerTag.gameObject.AddComponent<LayoutElement>();
            offerTagLe.preferredWidth = 42f;
            offerTagLe.flexibleWidth = 0f;
            _chatOfferButtons.Clear();
            _chatOfferLabels.Clear();
            _chatOfferImages.Clear();
            for (int c = 0; c < MaxChatOfferChips; c++)
            {
                int slotIdx = c;
                var offerBtn = CreateButton(_chatOfferRow.transform, "Accept", new Color(0.11f, 0.44f, 0.30f, 0.98f), () => HandleChatOfferClicked(slotIdx));
                var le = offerBtn.gameObject.AddComponent<LayoutElement>();
                le.flexibleWidth = 1f;
                le.minWidth = 72f;
                var lbl = offerBtn.GetComponentInChildren<Text>();
                if (lbl != null)
                {
                    lbl.fontSize = 10;
                    lbl.fontStyle = FontStyle.Bold;
                    lbl.resizeTextForBestFit = true;
                    lbl.resizeTextMinSize = 8;
                    lbl.resizeTextMaxSize = 11;
                }
                offerBtn.gameObject.SetActive(false);
                _chatOfferButtons.Add(offerBtn);
                _chatOfferLabels.Add(lbl);
                _chatOfferImages.Add(offerBtn.GetComponent<Image>());
            }
            _chatOfferDismissBtn = CreateButton(_chatOfferRow.transform, "X", new Color(0.24f, 0.14f, 0.16f, 0.94f), () => ClearChatOffers());
            var dismissLe = _chatOfferDismissBtn.gameObject.AddComponent<LayoutElement>();
            dismissLe.preferredWidth = 22f;
            dismissLe.flexibleWidth = 0f;
            var dismissLbl = _chatOfferDismissBtn.GetComponentInChildren<Text>();
            if (dismissLbl != null)
            {
                dismissLbl.fontSize = 10;
                dismissLbl.fontStyle = FontStyle.Bold;
                dismissLbl.color = new Color(0.95f, 0.74f, 0.74f);
            }
            _chatOfferRow.SetActive(false);

            // Quick-Comms Prefix Bar (`SAY` | `POSE` | `PAGE` | `WHO` | `CTRL+K`)
            var prefixBar = CreatePanel(commsPanel.transform, "QuickCommsPrefixBar", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(10f, 41f), new Vector2(-10f, 60f), Color.clear);
            var pfHlg = prefixBar.AddComponent<HorizontalLayoutGroup>();
            pfHlg.spacing = 4f;
            pfHlg.childControlWidth = true;
            pfHlg.childControlHeight = true;
            pfHlg.childForceExpandWidth = true;
            AddCommsPrefixChip(prefixBar.transform, "SAY", () => PrefillChatInput("say "));
            AddCommsPrefixChip(prefixBar.transform, "POSE", () => PrefillChatInput(":"));
            AddCommsPrefixChip(prefixBar.transform, "PAGE", () => PrefillChatInput("page "));
            AddCommsPrefixChip(prefixBar.transform, "WHO", () => OnCommandSubmitted?.Invoke("WHO"));
            AddCommsPrefixChip(prefixBar.transform, "CTRL+K", () => CommandPalette?.SetOpen(true));

            _chatInput = CreateInputField(commsPanel.transform, "Enter command (+coop, look, say hi)...", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(10f, 8f), new Vector2(-78f, 38f));
            _chatInput.onSubmit.AddListener(_ => SubmitChatInput());
            _chatInput.onValueChanged.AddListener(HandleChatInputValueChanged);

            var sendBtn = CreateButton(commsPanel.transform, "SEND", new Color(0.14f, 0.44f, 0.52f), SubmitChatInput);
            SetRect(sendBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-72f, 8f), new Vector2(-10f, 38f));

            // 5. 60 Hz 6-DOF Bow Docking Collar HUD
            BuildDockingHudOverlay(_hudRoot.transform);

            // 6. Modal Inspector / NPC Conversation / Station Desk Window
            BuildModalInspector(_hudRoot.transform);

            // 7. Slice 1C: Visual Commodity Exchange, Dual Hold Capacity Bars & Sailing Plan Builder
            BuildTradeAndSailingTerminal(_hudRoot.transform);
        }

        private void BuildHelmFlightDeckBar(Transform parent)
        {
            // Anchored strictly above ContextFocusStrip (`y = 68..92`) so `ACCEL BURN ->` never overlaps the focus line below!
            _helmFlightBar = CreatePanel(parent, "HelmFlightDeckBar", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(452f, 96f), new Vector2(-16f, 144f), new Color(0.03f, 0.09f, 0.15f, 0.94f));

            // ---- CLEAN PRIMARY FLIGHT / TRANSIT MODE (default when Ops drawer is collapsed) ----
            _helmPrimaryRow = CreatePanel(_helmFlightBar.transform, "HelmPrimaryFlightRow", Vector2.zero, Vector2.one, new Vector2(10f, 5f), new Vector2(-10f, -5f), Color.clear);

            _helmPrimarySummaryText = CreateText(_helmPrimaryRow.transform, "DOCKED  ·  READY FOR DEPARTURE", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.76f, 0.94f, 1f));
            _helmPrimarySummaryText.supportRichText = true;
            SetRect(_helmPrimarySummaryText.rectTransform, new Vector2(0f, 0.34f), new Vector2(0.54f, 1f), new Vector2(2f, 0f), new Vector2(-6f, 0f));

            _helmTransitProgressRoot = CreatePanel(_helmPrimaryRow.transform, "TransitProgressBar", new Vector2(0f, 0.06f), new Vector2(0.53f, 0.28f), new Vector2(2f, 0f), new Vector2(-6f, 0f), new Color(0.07f, 0.14f, 0.22f, 0.95f));
            var progFill = CreatePanel(_helmTransitProgressRoot.transform, "Fill", Vector2.zero, new Vector2(0.05f, 1f), Vector2.zero, Vector2.zero, new Color(0.24f, 0.86f, 1f, 0.95f));
            _helmTransitProgressFillRt = progFill.GetComponent<RectTransform>();
            _helmTransitProgressFillImg = progFill.GetComponent<Image>();
            var flipTick = CreatePanel(_helmTransitProgressRoot.transform, "FlipMidpointTick", new Vector2(0.495f, 0f), new Vector2(0.505f, 1f), Vector2.zero, Vector2.zero, new Color(1f, 0.84f, 0.22f, 0.92f));
            _helmTransitFlipMarkerImg = flipTick.GetComponent<Image>();
            _helmTransitProgressRoot.SetActive(false);

            var primaryBtnStrip = CreatePanel(_helmPrimaryRow.transform, "PrimaryFlightBtns", new Vector2(0.55f, 0f), new Vector2(1f, 1f), new Vector2(4f, 0f), Vector2.zero, Color.clear);
            var phlg = primaryBtnStrip.AddComponent<HorizontalLayoutGroup>();
            phlg.spacing = 6f;
            phlg.childControlWidth = true;
            phlg.childControlHeight = true;
            phlg.childForceExpandWidth = true;

            _helmPlanPrimaryBtn = CreateButton(primaryBtnStrip.transform, "PLAN COURSE", new Color(0.16f, 0.40f, 0.56f), () => OnCommandSubmitted?.Invoke("ui:open_sailing"));
            _helmPlanPrimaryLbl = _helmPlanPrimaryBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_helmPlanPrimaryBtn);

            _helmDepartPrimaryBtn = CreateButton(primaryBtnStrip.transform, "DEPART -> STICKNEY", new Color(0.14f, 0.58f, 0.34f), () => OnCommandSubmitted?.Invoke("action:undock_selected"));
            _helmDepartPrimaryLbl = _helmDepartPrimaryBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_helmDepartPrimaryBtn);

            _helmStepAshoreArrivalBtn = CreateButton(primaryBtnStrip.transform, "STEP ASHORE", new Color(0.14f, 0.62f, 0.42f), () =>
            {
                if (IsSailingUndockBlocked(out _)) return;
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
            _helmTransitSimBtn = CreateButton(primaryBtnStrip.transform, "SIM DRILL", new Color(0.54f, 0.36f, 0.10f), () =>
            {
                if (_boundSpaceStage != null && (_boundSpaceStage.IsHullWrecked || _boundSpaceStage.IsDockingActive))
                    return;
                OnCommandSubmitted?.Invoke("ui:open_ship_sim");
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
                if (IsSailingUndockBlocked(out _)) return;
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
            _helmAutopilotBtn = AddOpsCtrlBtn(controlsRowBot.transform, "AUTOPILOT", new Color(0.14f, 0.42f, 0.46f), () => OnCommandSubmitted?.Invoke(TacSimSpaceCombatTactics.BuildAutopilotCommand(string.IsNullOrEmpty(_activePortHint) ? "ceres" : _activePortHint)), 1.04f);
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
            _bridgeHoloCtrlStrip.SetActive(visible);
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
                if (trade != null && trade.HasActiveVoyage)
                {
                    float prog = trade.GetVoyageProgress01();
                    int pct = Mathf.RoundToInt(prog * 100f);
                    string phase = ShipInteriorController.ClassifyTransitBurnPhase(prog);
                    string dest = MushProtocol.EscapeUnityRichText(trade.VoyageDestination ?? "Corridor");
                    string flipCue = trade.FormatFlipBurnCountdown(Time.unscaledTime);
                    string flipPart = !string.IsNullOrEmpty(flipCue) ? $"Flip @ 50% · {flipCue}" : "Flip @ 50%";
                    _bridgeHoloReadoutText.text = $"<color=#77EEFF>Bridge Holo · {mag} [Z]</color> · <color=#FFCC55>{phase}</color> ({pct}% → {dest} · {flipPart})";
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

            bool underWay = trade != null && trade.HasActiveVoyage;
            if (_helmTransitProgressRoot != null)
                _helmTransitProgressRoot.SetActive(underWay);

            if (underWay)
            {
                IsHelmPreflightLowFuelWarning = false;
                string dest = string.IsNullOrEmpty(trade.VoyageDestination) ? "Corridor" : trade.VoyageDestination;
                string eta = trade.FormatCompactVoyageEta(unscaledTimeS);
                float prog01 = trade.GetVoyageProgress01();
                int pct = Mathf.RoundToInt(prog01 * 100f);
                string legTag = trade.VoyageTotalLegs > 0 ? $"Leg {trade.VoyageLeg}/{trade.VoyageTotalLegs} · " : string.Empty;
                SpaceFlightController.ComputeFlipBurnTelemetry(trade.IsVoyageDeparting, prog01, out var burnPhase, out _, out _);
                string phaseTag = SpaceFlightController.FormatOrbitalBurnPhaseTag(burnPhase);
                string phaseHex = burnPhase == OrbitalBurnPhase.Departing
                    ? "#66EEAA"
                    : burnPhase == OrbitalBurnPhase.FlipTurnover
                        ? "#FFCC44"
                        : burnPhase == OrbitalBurnPhase.BrakingBurn
                            ? "#FF9955"
                            : burnPhase == OrbitalBurnPhase.FinalApproach
                                ? "#55FFAA"
                                : "#66DDFF";
                if (_helmPrimarySummaryText != null)
                {
                    string cargoNote = trade.TryEstimateDestinationCargoPayout(dest, out var transitPayout)
                        ? $"  ·  <color=#88FFBB>Hauling {MushProtocol.EscapeUnityRichText(transitPayout.ItemSummary)} (~{transitPayout.EstimatedGrossMinor / 100}cr)</color>"
                        : string.Empty;
                    string fuelNote = trade.TankTonnes > 0
                        ? $"  ·  <color=#99CBE8>Fuel {trade.TankTonnes}t</color>"
                        : string.Empty;
                    string flipCountdown = burnPhase == OrbitalBurnPhase.AccelBurn
                        ? trade.FormatFlipBurnCountdown(unscaledTimeS)
                        : string.Empty;
                    string flipNote = !string.IsNullOrEmpty(flipCountdown)
                        ? $"  ·  <color=#FFCC55>{flipCountdown}</color>"
                        : string.Empty;
                    string lagText = TacSimTradeAndShipState.FormatLightLagText(
                        TacSimTradeAndShipState.ComputeCorridorLightLagSeconds(trade.VoyageOrigin, dest, prog01));
                    string lagNote = $"  ·  <color=#C4B5FD>Relay {lagText}</color>";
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
                    string originPrefix = !string.IsNullOrEmpty(trade.VoyageOrigin)
                        ? $"{MushProtocol.EscapeUnityRichText(trade.VoyageOrigin)} "
                        : string.Empty;
                    _helmPrimarySummaryText.text = burnPhase == OrbitalBurnPhase.Departing
                        ? $"<color={phaseHex}>{phaseTag}</color> {originPrefix}→ <b>{MushProtocol.EscapeUnityRichText(dest)}</b>{combatAlertNote}{cargoNote}{fuelNote}"
                        : $"<color={phaseHex}>{phaseTag}</color> {originPrefix}→ <b>{MushProtocol.EscapeUnityRichText(dest)}</b>  <color=#A8C8DE>({legTag}{pct}%)</color>  ·  <color=#FFEE88>{MushProtocol.EscapeUnityRichText(eta)}</color>{combatAlertNote}{flipNote}{lagNote}{cargoNote}{fuelNote}";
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
                    _helmTransitFlipMarkerImg.color = prog01 >= 0.5f
                        ? new Color(1f, 1f, 1f, 0.92f)
                        : new Color(1f, 0.84f, 0.22f, 0.92f);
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
                string destCode = trade != null && !string.IsNullOrEmpty(trade.SelectedDestinationPort)
                    ? trade.SelectedDestinationPort
                    : "stickney";
                if (QuestJournal != null && QuestJournal.TryGetActiveDestinationPort(out var qDest) && !string.IsNullOrEmpty(qDest.PortId))
                    destCode = qDest.PortId;
                string destShort = destCode.ToUpperInvariant();

                SolarChartPassage routePassage = null;
                var route = SolarMap?.CurrentFrame?.FindRouteForBodyOrPort(destCode);
                if (route != null)
                    routePassage = route.Loaded ?? route.Empty;

                int needFuelT = routePassage != null && routePassage.BurnTonnes > 0.0 ? Mathf.CeilToInt((float)routePassage.BurnTonnes) : 0;
                int needStoresD = routePassage != null && routePassage.CrewDays > 0.0 ? Mathf.CeilToInt((float)routePassage.CrewDays) : 0;
                bool lowFuel = trade != null && needFuelT > 0 && trade.TankTonnes < needFuelT;
                bool lowStores = trade != null && needStoresD > 0 && trade.StoresCrewDays < needStoresD;
                IsHelmPreflightLowFuelWarning = !hasRecentArrival && (lowFuel || lowStores);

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
                        string arrivalSub = trade.TryEstimateDestinationCargoPayout(trade.RecentArrivalPort, out var arrivalPayout)
                            ? $"<color=#FFEE88>Sell {MushProtocol.EscapeUnityRichText(arrivalPayout.ItemSummary)} (~{arrivalPayout.EstimatedGrossMinor / 100}cr) ashore</color>"
                            : "Step ashore to trade or turn in";
                        _helmPrimarySummaryText.text = $"<color=#55FFAA><b>ARRIVED AT {MushProtocol.EscapeUnityRichText(trade.RecentArrivalPort.ToUpperInvariant())}</b></color>  ·  {arrivalSub}";
                    }
                    else if (trade != null && (lowFuel || lowStores))
                    {
                        var missingParts = new List<string>(2);
                        if (lowFuel)
                            missingParts.Add($"FUEL {trade.TankTonnes}/{needFuelT}t (need +{needFuelT - trade.TankTonnes}t)");
                        if (lowStores)
                            missingParts.Add($"STORES {trade.StoresCrewDays}/{needStoresD}d (need +{needStoresD - trade.StoresCrewDays}d)");
                        _helmPrimarySummaryText.text = $"<color=#FFAA44>CHECK SUPPLIES → {destShort}</color>  ·  {string.Join(" · ", missingParts)}";
                    }
                    else if (trade != null && needFuelT > 0)
                    {
                        string realEta = routePassage != null && routePassage.TotalSeconds > 0.0
                            ? TacSimTradeAndShipState.FormatRealTransitDuration(routePassage.TotalSeconds)
                            : string.Empty;
                        string transitNote = routePassage != null && routePassage.TotalSeconds > 0.0
                            ? (!string.IsNullOrEmpty(realEta)
                                ? $" · {realEta} (~{routePassage.TotalSeconds / 86400.0:0.0}d)"
                                : $" · ~{routePassage.TotalSeconds / 86400.0:0.0}d")
                            : string.Empty;
                        bool hasCargoPayout = trade.TryEstimateDestinationCargoPayout(destCode, out var cargoPayout);
                        bool isEmptyCorridorHold = !hasCargoPayout && trade.HoldMassTonnes <= 0 &&
                            (string.Equals(destCode, "stickney", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(destCode, "ceres", StringComparison.OrdinalIgnoreCase)) &&
                            !(QuestJournal != null && QuestJournal.TryGetActiveSurfaceMiningStatus(out var qmEmpty) && !qmEmpty.MineDone) &&
                            !(QuestJournal != null && QuestJournal.TryGetRefitHoldReadiness(trade, out _));
                        string cargoNote = hasCargoPayout
                            ? $" · <color=#FFEE88>Cargo ~{cargoPayout.EstimatedGrossMinor / 100}cr</color>"
                            : (isEmptyCorridorHold ? " · <color=#BBD4E6>Hold empty</color>" : string.Empty);
                        _helmPrimarySummaryText.text = $"<color={TacSimQuestJournal.PreflightColorHex(TacSimQuestJournal.PreflightTag(true))}>{TacSimQuestJournal.PreflightTag(true)} → {destShort}</color>  ·  Empty hull: FUEL {trade.TankTonnes}/{needFuelT}t · STORES {trade.StoresCrewDays}/{needStoresD}d{transitNote}{cargoNote}";
                    }
                    else
                    {
                        string holdTxt = trade != null
                            ? $"HOLD {trade.HoldMassTonnes}/{trade.HoldMassLimitTonnes}t · FUEL {trade.TankTonnes}/{trade.TankLimitTonnes}t · STORES {trade.StoresCrewDays}d"
                            : "DOCKED AT BERTH";
                        _helmPrimarySummaryText.text = $"<color=#66EEAA>DOCKED</color>  ·  {holdTxt}";
                    }
                }
                if (_helmStepAshoreArrivalBtn != null) _helmStepAshoreArrivalBtn.gameObject.SetActive(hasRecentArrival);
                if (_helmArrivalManifestBtn != null) _helmArrivalManifestBtn.gameObject.SetActive(hasRecentArrival);
                if (_helmTransitSimBtn != null) _helmTransitSimBtn.gameObject.SetActive(false);
                if (_helmTransitMarketBtn != null) _helmTransitMarketBtn.gameObject.SetActive(false);
                if (_helmResupplyAshoreBtn != null) _helmResupplyAshoreBtn.gameObject.SetActive(IsHelmPreflightLowFuelWarning);
                if (_helmPlanPrimaryBtn != null) _helmPlanPrimaryBtn.gameObject.SetActive(true);
                if (_helmPlanPrimaryLbl != null) _helmPlanPrimaryLbl.text = $"PLAN: {destShort}";
                if (_helmDepartPrimaryBtn != null)
                {
                    _helmDepartPrimaryBtn.gameObject.SetActive(true);
                    _helmDepartPrimaryBtn.interactable = !spaceWrecked && !dockingActive;
                    var departImg = _helmDepartPrimaryBtn.GetComponent<Image>();
                    if (departImg != null)
                    {
                        departImg.color = spaceWrecked
                            ? new Color(0.46f, 0.14f, 0.14f)
                            : (dockingActive
                                ? new Color(0.18f, 0.34f, 0.44f)
                                : (IsHelmPreflightLowFuelWarning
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
                            : (IsHelmPreflightLowFuelWarning
                                ? (lowFuel ? $"Low fuel -> {destShort}".ToUpperInvariant() : $"Low stores -> {destShort}".ToUpperInvariant())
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

        private void BuildTradeAndSailingTerminal(Transform parent)
        {
            _tradePanel = CreatePanel(parent, "TradeAndSailingTerminal", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-520f, -310f), new Vector2(520f, 310f), new Color(0.03f, 0.07f, 0.12f, 0.99f));

            _tradeHeaderText = CreateText(_tradePanel.transform, "CERES PORT EXCHANGE & SHIP LOGISTICS", 19, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.42f, 0.92f, 1f));
            SetRect(_tradeHeaderText.rectTransform, new Vector2(0f, 1f), new Vector2(0.62f, 1f), new Vector2(20f, -44f), new Vector2(0f, -8f));

            _tradeCreditsText = CreateText(_tradePanel.transform, "CREDITS: — cr", 16, FontStyle.Bold, TextAnchor.MiddleRight, new Color(0.45f, 1.0f, 0.72f));
            SetRect(_tradeCreditsText.rectTransform, new Vector2(0.62f, 1f), new Vector2(1f, 1f), new Vector2(0f, -44f), new Vector2(-132f, -8f));

            var closeBtn = CreateButton(_tradePanel.transform, "CLOSE [ESC]", new Color(0.45f, 0.16f, 0.18f), () =>
            {
                _tradePanel.SetActive(false);
                EconomyPanels?.DisarmConfirm();
                _twice.Disarm();
                EconomyPanels?.BatchQueue.Clear();
                BatchQueue.Clear();
            });
            SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-118f, -42f), new Vector2(-16f, -10f));

            // Dual Dray Hold Mass / Volume + Tank + Stores Gauges Strip
            var gaugesStrip = CreatePanel(_tradePanel.transform, "HoldGaugesStrip", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(16f, -106f), new Vector2(-16f, -48f), new Color(0.05f, 0.11f, 0.17f, 0.96f));
            BuildGaugeCell(gaugesStrip.transform, 0, "HOLD MASS", "0 / 100 t", new Color(0.22f, 0.72f, 0.95f), out _massBarFill, out _massBarLabel);
            BuildGaugeCell(gaugesStrip.transform, 1, "PACKED VOL", "0.0 / 120 m³", new Color(0.32f, 0.85f, 0.65f), out _volBarFill, out _volBarLabel);
            BuildGaugeCell(gaugesStrip.transform, 2, "REACTION TANK", "0 / 80 t", new Color(0.92f, 0.58f, 0.18f), out _tankBarFill, out _tankBarLabel);
            BuildGaugeCell(gaugesStrip.transform, 3, "CREW STORES", "0 / 120 d", new Color(0.68f, 0.55f, 0.95f), out _storesBarFill, out _storesBarLabel);

            // Mode Tabs: [0] Exchange | [1] 24w History | [2] Jobs & Crew | [3] Works & Yard | [4] Sailing Plan
            var tabStrip = CreatePanel(_tradePanel.transform, "TerminalTabs", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(16f, -146f), new Vector2(-16f, -112f), Color.clear);
            var tabHlg = tabStrip.AddComponent<HorizontalLayoutGroup>();
            tabHlg.spacing = 6f;
            tabHlg.childControlWidth = true;
            tabHlg.childControlHeight = true;
            tabHlg.childForceExpandWidth = true;

            (TradeTerminalTab tab, string label)[] tabs =
            {
                (TradeTerminalTab.Exchange, "EXCHANGE BOOK"),
                (TradeTerminalTab.History, "24W HISTORY"),
                (TradeTerminalTab.Jobs, "JOBS & CREW"),
                (TradeTerminalTab.Industry, "WORKS & YARD"),
                (TradeTerminalTab.Sailing, "SAILING PLAN")
            };
            for (int i = 0; i < tabs.Length; i++)
            {
                var capturedTab = tabs[i].tab;
                var tb = CreateButton(tabStrip.transform, tabs[i].label, new Color(0.14f, 0.34f, 0.46f), () => SwitchTradeTerminalTab(capturedTab, autoQuery: true));
                _tradeTabBtnImages.Add(tb.GetComponent<Image>());
            }
            var helpBtn = CreateButton(tabStrip.transform, string.Empty, new Color(0.18f, 0.26f, 0.34f), () =>
            {
                _askingForTradeHelp = true;
                try { OnCommandSubmitted?.Invoke($"help {TacSimEconomyPanels.HelpPageFor(ActiveTradeTab)}"); }
                finally { _askingForTradeHelp = false; }
            });
            helpBtn.name = "TradeHelpBtn";
            _tradeHelpBtnLabel = helpBtn.GetComponentInChildren<Text>();
            RefreshTradeHelpLabel();

            // ---- TAB 1: EXCHANGE & CHANDLERY ----
            _exchangeTabBody = CreatePanel(_tradePanel.transform, "ExchangeTabBody", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(16f, 14f), new Vector2(-16f, -154f), Color.clear);

            var qtyStrip = CreatePanel(_exchangeTabBody.transform, "QuantitySelectorBar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -38f), Vector2.zero, new Color(0.05f, 0.10f, 0.16f, 0.9f));
            var qLabel = CreateText(qtyStrip.transform, "LOT QTY:", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.75f, 0.88f, 0.96f));
            SetRect(qLabel.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(10f, 0f), new Vector2(78f, 0f));

            int[] presets = { 1, 5, 10, 25, -1 };
            string[] presetLabels = { "1", "5", "10", "25", "MAX FIT / ALL" };
            float cursorX = 82f;
            for (int i = 0; i < presets.Length; i++)
            {
                int capturedIdx = i;
                int val = presets[i];
                float w = (i == 4) ? 120f : 44f;
                var qb = CreateButton(qtyStrip.transform, presetLabels[i], new Color(0.14f, 0.26f, 0.38f), () => SelectTradeQuantityPreset(capturedIdx, val));
                SetRect(qb.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(cursorX, 4f), new Vector2(cursorX + w, -4f));
                ConfigureTopStripButtonLabel(qb);
                _qtyPresetImages.Add(qb.GetComponent<Image>());
                cursorX += w + 4f;
            }

            // Side filter pills (`ALL`, `BUY`, `SELL`, `SPREADS`) so players can isolate buyable asks,
            // funded bids, or scan system-wide multi-port Daily Bulletin arbitrage spreads.
            (ExchangeListingFilter filter, string label, float width)[] filterSpecs =
            {
                (ExchangeListingFilter.All, "ALL", 74f),
                (ExchangeListingFilter.BuyAsks, "BUY", 96f),
                (ExchangeListingFilter.SellBids, "SELL", 96f),
                (ExchangeListingFilter.Spreads, "SPREADS", 112f),
            };
            float filterX = 408f;
            for (int i = 0; i < filterSpecs.Length; i++)
            {
                var capturedFilter = filterSpecs[i].filter;
                float fw = filterSpecs[i].width;
                var fb = CreateButton(qtyStrip.transform, filterSpecs[i].label, new Color(0.13f, 0.24f, 0.35f), () => SelectExchangeListingFilter(capturedFilter));
                fb.name = $"ExchangeFilter_{capturedFilter}";
                SetRect(fb.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(filterX, 4f), new Vector2(filterX + fw, -4f));
                ConfigureTopStripButtonLabel(fb);
                _exchangeFilterImages.Add(fb.GetComponent<Image>());
                _exchangeFilterLabels.Add(fb.GetComponentInChildren<Text>());
                filterX += fw + 5f;
            }
            RefreshExchangeFilterVisuals();

            var refreshBtn = CreateButton(qtyStrip.transform, "REFRESH BOARD", new Color(0.15f, 0.42f, 0.48f), () => OnRefreshTradeRequested?.Invoke());
            SetRect(refreshBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-152f, 4f), new Vector2(-6f, -4f));
            ConfigureTopStripButtonLabel(refreshBtn);

            // Wave LU: Instant commodity/vendor search + In Hold / Profitable quick filter strip
            var searchStrip = CreatePanel(_exchangeTabBody.transform, "ExchangeSearchBar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -70f), new Vector2(0f, -42f), new Color(0.04f, 0.09f, 0.14f, 0.94f));
            _exchangeSearchInput = CreateInputField(searchStrip.transform, "Filter listings by commodity, vendor, or #id...", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(6f, 2f), new Vector2(-260f, -2f));
            _exchangeSearchInput.name = "ExchangeSearchInput";
            _exchangeSearchInput.onValueChanged.AddListener(SetExchangeSearchQuery);

            _exchangeSearchClearBtn = CreateButton(searchStrip.transform, "X", new Color(0.32f, 0.18f, 0.20f), () => SetExchangeSearchQuery(string.Empty));
            _exchangeSearchClearBtn.name = "ExchangeSearchClearBtn";
            SetRect(_exchangeSearchClearBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-254f, 2f), new Vector2(-226f, -2f));
            ConfigureTopStripButtonLabel(_exchangeSearchClearBtn);
            _exchangeSearchClearBtn.gameObject.SetActive(false);

            _exchangeQuickInHoldBtn = CreateButton(searchStrip.transform, "IN HOLD", new Color(0.11f, 0.21f, 0.31f), () => SetExchangeOnlyInHold(!_exchangeOnlyInHold));
            _exchangeQuickInHoldBtn.name = "ExchangeQuickInHoldBtn";
            SetRect(_exchangeQuickInHoldBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-220f, 2f), new Vector2(-120f, -2f));
            ConfigureTopStripButtonLabel(_exchangeQuickInHoldBtn);
            _exchangeQuickInHoldImg = _exchangeQuickInHoldBtn.GetComponent<Image>();

            _exchangeQuickProfitableBtn = CreateButton(searchStrip.transform, "PROFITABLE", new Color(0.11f, 0.21f, 0.31f), () => SetExchangeOnlyProfitable(!_exchangeOnlyProfitable));
            _exchangeQuickProfitableBtn.name = "ExchangeQuickProfitableBtn";
            SetRect(_exchangeQuickProfitableBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 2f), new Vector2(-6f, -2f));
            ConfigureTopStripButtonLabel(_exchangeQuickProfitableBtn);
            _exchangeQuickProfitableImg = _exchangeQuickProfitableBtn.GetComponent<Image>();

            _exchangeSpreadsFromHereBtn = CreateButton(searchStrip.transform, "BUY FROM HERE", new Color(0.11f, 0.21f, 0.31f), () => SetExchangeSpreadsFromHereOnly(!_exchangeSpreadsFromHereOnly));
            _exchangeSpreadsFromHereBtn.name = "ExchangeSpreadsFromHereBtn";
            SetRect(_exchangeSpreadsFromHereBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-220f, 2f), new Vector2(-6f, -2f));
            ConfigureTopStripButtonLabel(_exchangeSpreadsFromHereBtn);
            _exchangeSpreadsFromHereImg = _exchangeSpreadsFromHereBtn.GetComponent<Image>();
            _exchangeSpreadsFromHereBtn.gameObject.SetActive(false);
            RefreshExchangeQuickFilterVisuals();

            _exchangeQuestBanner = CreatePanel(_exchangeTabBody.transform, "ExchangeQuestNeedBanner", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -106f), new Vector2(0f, -74f), new Color(0.24f, 0.18f, 0.05f, 0.96f));
            _exchangeQuestBannerImg = _exchangeQuestBanner.GetComponent<Image>();
            _exchangeQuestBannerText = CreateText(_exchangeQuestBanner.transform, string.Empty, 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.88f, 0.44f));
            _exchangeQuestBannerText.supportRichText = true;
            SetRect(_exchangeQuestBannerText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 0f), new Vector2(-176f, 0f));
            _exchangeSailJumpBtn = CreateButton(_exchangeQuestBanner.transform, "SAIL TO BUYER", new Color(0.14f, 0.50f, 0.32f), () =>
            {
                if (_exchangeJumpMode == ExchangeQuestJumpMode.RecoverRig) TriggerExchangeQuestRecoverRig();
                else if (_exchangeJumpMode == ExchangeQuestJumpMode.RefitYard) JumpFromExchangeToRefitYard();
                else if (_exchangeJumpMode == ExchangeQuestJumpMode.TurnInNow) TriggerExchangeQuestTurnIn();
                else if (_exchangeJumpMode == ExchangeQuestJumpMode.TurnInWayfinder) TriggerExchangeQuestWayfinder();
                else JumpFromExchangeToQuestSailing();
            });
            SetRect(_exchangeSailJumpBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-318f, 3f), new Vector2(-174f, -3f));
            _exchangeSailJumpBtnLbl = _exchangeSailJumpBtn.GetComponentInChildren<Text>();
            _exchangeSailJumpBtn.gameObject.SetActive(false);
            _exchangeQuestQtyBtn = CreateButton(_exchangeQuestBanner.transform, "SET QUEST QTY", new Color(0.64f, 0.46f, 0.12f), () => ApplyQuestTradeQuantity());
            SetRect(_exchangeQuestQtyBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-168f, 3f), new Vector2(-6f, -3f));
            _exchangeQuestQtyBtnLbl = _exchangeQuestQtyBtn.GetComponentInChildren<Text>();
            _exchangeRefitClearBtn = CreateButton(_exchangeQuestBanner.transform, "SELL LEFTOVER", new Color(0.56f, 0.34f, 0.10f), () =>
            {
                if (_exchangeRefitClearRow != null && _exchangeRefitClearQty > 0)
                    Sell(_exchangeRefitClearRow, _exchangeRefitClearQty, false);
            });
            SetRect(_exchangeRefitClearBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-236f, 3f), new Vector2(-6f, -3f));
            _exchangeRefitClearBtnLbl = _exchangeRefitClearBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_exchangeRefitClearBtn);
            _exchangeRefitClearBtn.gameObject.SetActive(false);
            _exchangeQuestBanner.SetActive(false);

            // Wave 174: 1-click `[ROUTE TOP-UP]` Exchange banner from live sky.chart fuel/stores requirements
            _exchangeRouteTopUpBanner = CreatePanel(_exchangeTabBody.transform, "ExchangeRouteTopUpBanner", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -74f), new Vector2(0f, -42f), new Color(0.05f, 0.16f, 0.24f, 0.96f));
            _exchangeRouteTopUpBannerRt = _exchangeRouteTopUpBanner.GetComponent<RectTransform>();
            CreatePanel(_exchangeRouteTopUpBanner.transform, "RouteTopUpAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 0f), new Color(0.30f, 0.84f, 0.98f, 1f));
            _exchangeRouteTopUpText = CreateText(_exchangeRouteTopUpBanner.transform, "[ROUTE TOP-UP]", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.86f, 0.96f, 1f));
            _exchangeRouteTopUpText.supportRichText = true;
            _exchangeRouteTopUpText.resizeTextForBestFit = true;
            _exchangeRouteTopUpText.resizeTextMinSize = 9;
            _exchangeRouteTopUpText.resizeTextMaxSize = 12;
            SetRect(_exchangeRouteTopUpText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 0f), new Vector2(-460f, 0f));

            _exchangeRouteTopUpAllBtn = CreateButton(_exchangeRouteTopUpBanner.transform, "Top Up All", new Color(0.66f, 0.48f, 0.12f), () => TriggerExchangeRouteTopUpAll());
            SetRect(_exchangeRouteTopUpAllBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-452f, 3f), new Vector2(-286f, -3f));
            _exchangeRouteTopUpAllBtnLbl = _exchangeRouteTopUpAllBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_exchangeRouteTopUpAllBtn);
            _exchangeRouteTopUpAllBtn.gameObject.SetActive(false);

            _exchangeRouteTopUpFuelBtn = CreateButton(_exchangeRouteTopUpBanner.transform, "Top Up Fuel", new Color(0.14f, 0.50f, 0.64f), () => TriggerExchangeRouteTopUpFuel());
            SetRect(_exchangeRouteTopUpFuelBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-280f, 3f), new Vector2(-144f, -3f));
            _exchangeRouteTopUpFuelBtnLbl = _exchangeRouteTopUpFuelBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_exchangeRouteTopUpFuelBtn);
            _exchangeRouteTopUpFuelBtn.gameObject.SetActive(false);

            _exchangeRouteTopUpStoresBtn = CreateButton(_exchangeRouteTopUpBanner.transform, "Top Up Stores", new Color(0.28f, 0.42f, 0.66f), () => TriggerExchangeRouteTopUpStores());
            SetRect(_exchangeRouteTopUpStoresBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-138f, 3f), new Vector2(-6f, -3f));
            _exchangeRouteTopUpStoresBtnLbl = _exchangeRouteTopUpStoresBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_exchangeRouteTopUpStoresBtn);
            _exchangeRouteTopUpStoresBtn.gameObject.SetActive(false);

            _exchangeRouteTopUpBanner.SetActive(false);

            // Wave 172: 1-click arrival `[SELL CARGO]` payday strip for held cargo matching funded Port Bids
            _exchangeSellCargoBanner = CreatePanel(_exchangeTabBody.transform, "ExchangeSellCargoBanner", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -74f), new Vector2(0f, -42f), new Color(0.24f, 0.17f, 0.05f, 0.96f));
            _exchangeSellCargoBannerRt = _exchangeSellCargoBanner.GetComponent<RectTransform>();
            CreatePanel(_exchangeSellCargoBanner.transform, "SellCargoAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 0f), new Color(0.98f, 0.76f, 0.22f, 1f));
            _exchangeSellCargoText = CreateText(_exchangeSellCargoBanner.transform, "[SELL CARGO]", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.95f, 0.78f));
            _exchangeSellCargoText.supportRichText = true;
            _exchangeSellCargoText.resizeTextForBestFit = true;
            _exchangeSellCargoText.resizeTextMinSize = 9;
            _exchangeSellCargoText.resizeTextMaxSize = 12;
            SetRect(_exchangeSellCargoText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 0f), new Vector2(-248f, 0f));
            _exchangeSellAllBtn = CreateButton(_exchangeSellCargoBanner.transform, "SELL ALL", new Color(0.16f, 0.50f, 0.36f), () => TriggerExchangeSellAll());
            SetRect(_exchangeSellAllBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-450f, 3f), new Vector2(-246f, -3f));
            _exchangeSellAllBtnBg = _exchangeSellAllBtn.GetComponent<Image>();
            _exchangeSellAllBtnLbl = _exchangeSellAllBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_exchangeSellAllBtn);
            _exchangeSellAllBtn.gameObject.SetActive(false);
            _exchangeSellCargoBtn = CreateButton(_exchangeSellCargoBanner.transform, "SELL CARGO", new Color(0.68f, 0.46f, 0.10f), () => TriggerExchangeSellCargo());
            SetRect(_exchangeSellCargoBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-240f, 3f), new Vector2(-6f, -3f));
            _exchangeSellCargoBtnLbl = _exchangeSellCargoBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_exchangeSellCargoBtn);
            _exchangeSellCargoBanner.SetActive(false);

            // Wave 171: Fuel-safe profitable corridor cargo loader strip (reserves credits for missing route fuel/stores)
            _exchangeProfitLoadBanner = CreatePanel(_exchangeTabBody.transform, "ExchangeProfitLoadBanner", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -74f), new Vector2(0f, -42f), new Color(0.06f, 0.22f, 0.16f, 0.96f));
            _exchangeProfitLoadBannerRt = _exchangeProfitLoadBanner.GetComponent<RectTransform>();
            CreatePanel(_exchangeProfitLoadBanner.transform, "ProfitAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 0f), new Color(0.28f, 0.94f, 0.62f, 1f));
            _exchangeProfitLoadText = CreateText(_exchangeProfitLoadBanner.transform, "[CORRIDOR CARGO]", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.84f, 0.98f, 0.90f));
            _exchangeProfitLoadText.supportRichText = true;
            _exchangeProfitLoadText.resizeTextForBestFit = true;
            _exchangeProfitLoadText.resizeTextMinSize = 9;
            _exchangeProfitLoadText.resizeTextMaxSize = 12;
            SetRect(_exchangeProfitLoadText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 0f), new Vector2(-478f, 0f));
            _exchangeProfitLoopBtn = CreateButton(_exchangeProfitLoadBanner.transform, "QUEUE LOOP", new Color(0.42f, 0.30f, 0.56f), () => TriggerExchangeProfitLoadQueueLoop(includeConsumableFill: false));
            SetRect(_exchangeProfitLoopBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-472f, 3f), new Vector2(-364f, -3f));
            _exchangeProfitLoopBtnLbl = _exchangeProfitLoopBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_exchangeProfitLoopBtn);
            _exchangeProfitPlotBtn = CreateButton(_exchangeProfitLoadBanner.transform, "PLOT ROUTE", new Color(0.14f, 0.40f, 0.56f), () => TriggerExchangeProfitLoadPlot());
            SetRect(_exchangeProfitPlotBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-358f, 3f), new Vector2(-246f, -3f));
            _exchangeProfitPlotBtnLbl = _exchangeProfitPlotBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_exchangeProfitPlotBtn);
            _exchangeProfitLoadBtn = CreateButton(_exchangeProfitLoadBanner.transform, "LOAD CARGO", new Color(0.14f, 0.56f, 0.36f), () => TriggerExchangeProfitLoadBuy());
            SetRect(_exchangeProfitLoadBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-240f, 3f), new Vector2(-6f, -3f));
            _exchangeProfitLoadBtnLbl = _exchangeProfitLoadBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_exchangeProfitLoadBtn);
            _exchangeProfitLoadBanner.SetActive(false);

            // Split-Pane Vendor Shop: Left Pane = Vendor Stock Listings (`ListingsViewport`, kept as direct child of ExchangeTabBody)
            var listViewport = CreatePanel(_exchangeTabBody.transform, "ListingsViewport", new Vector2(0f, 0f), new Vector2(0.655f, 1f), new Vector2(0f, 0f), new Vector2(-4f, -78f), new Color(0.02f, 0.05f, 0.09f, 0.85f));
            _listingsViewportRect = listViewport.GetComponent<RectTransform>();
            listViewport.AddComponent<RectMask2D>();
            var listScroll = listViewport.AddComponent<ScrollRect>();
            _listingsScrollRect = listScroll;

            var contentGo = new GameObject("ListingsContent", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            contentGo.transform.SetParent(listViewport.transform, false);
            var contentRt = contentGo.GetComponent<RectTransform>();
            contentRt.anchorMin = new Vector2(0f, 1f);
            contentRt.anchorMax = new Vector2(1f, 1f);
            contentRt.pivot = new Vector2(0.5f, 1f);
            contentRt.offsetMin = Vector2.zero;
            contentRt.offsetMax = Vector2.zero;

            var vlg = contentGo.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 6f;
            vlg.padding = new RectOffset(8, 22, 8, 8);
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            var csf = contentGo.GetComponent<ContentSizeFitter>();
            csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var scrollbarGo = CreatePanel(listViewport.transform, "ListingsScrollbar", new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-14f, 4f), new Vector2(-2f, -4f), new Color(0.08f, 0.14f, 0.20f, 0.92f));
            var slidingArea = new GameObject("SlidingArea", typeof(RectTransform));
            slidingArea.transform.SetParent(scrollbarGo.transform, false);
            SetRect(slidingArea.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(1f, 2f), new Vector2(-1f, -2f));
            var handleGo = CreatePanel(slidingArea.transform, "Handle", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.28f, 0.72f, 0.92f, 0.95f));
            var scrollbar = scrollbarGo.AddComponent<Scrollbar>();
            scrollbar.handleRect = handleGo.GetComponent<RectTransform>();
            scrollbar.targetGraphic = handleGo.GetComponent<Image>();
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            scrollbar.size = 0.35f;
            scrollbar.value = 1f;
            _listingsScrollbar = scrollbar;

            listScroll.viewport = listViewport.GetComponent<RectTransform>();
            listScroll.content = contentRt;
            listScroll.horizontal = false;
            listScroll.vertical = true;
            listScroll.movementType = ScrollRect.MovementType.Clamped;
            listScroll.scrollSensitivity = 36f;
            listScroll.verticalScrollbar = scrollbar;
            listScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
            listScroll.verticalNormalizedPosition = 1f;
            _listingsContentRoot = contentGo.transform;

            // Wave MP: Best Two-Leg Round-Trip Trade Loop banner (shown at top of Spreads view)
            _bulletinRoundTripBanner = CreatePanel(_listingsContentRoot, "BulletinRoundTripLoopBanner", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, new Vector2(0f, 46f), new Color(0.06f, 0.20f, 0.18f, 0.96f));
            var rtLe = _bulletinRoundTripBanner.AddComponent<LayoutElement>();
            rtLe.minHeight = 46f;
            rtLe.preferredHeight = 46f;
            CreatePanel(_bulletinRoundTripBanner.transform, "RoundTripAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 0f), new Color(0.98f, 0.80f, 0.24f, 1f));
            _bulletinRoundTripText = CreateText(_bulletinRoundTripBanner.transform, string.Empty, 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.90f, 0.98f, 0.92f));
            _bulletinRoundTripText.supportRichText = true;
            _bulletinRoundTripText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_bulletinRoundTripText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-196f, -2f));
            _bulletinRoundTripBtn = CreateButton(_bulletinRoundTripBanner.transform, "QUEUE ROUND-TRIP", new Color(0.56f, 0.42f, 0.10f), () => TriggerQueueBulletinRoundTrip());
            _bulletinRoundTripBtnBg = _bulletinRoundTripBtn.GetComponent<Image>();
            _bulletinRoundTripBtnLbl = _bulletinRoundTripBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_bulletinRoundTripBtn);
            SetRect(_bulletinRoundTripBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-188f, 6f), new Vector2(-6f, -6f));
            _bulletinRoundTripBanner.SetActive(false);

            // Split-Pane Right Pane: Live Your Cargo Hold & Supplies (updates live as you buy/sell!)
            var holdPane = CreatePanel(_exchangeTabBody.transform, "VendorHoldPane", new Vector2(0.66f, 0f), new Vector2(1f, 1f), new Vector2(4f, 0f), new Vector2(0f, -78f), new Color(0.03f, 0.07f, 0.12f, 0.94f));
            _vendorHoldPaneRect = holdPane.GetComponent<RectTransform>();

            var holdHdr = CreatePanel(holdPane.transform, "VendorHoldHeader", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -34f), Vector2.zero, new Color(0.06f, 0.13f, 0.20f, 0.96f));
            _vendorHoldHeaderText = CreateText(holdHdr.transform, "YOUR HOLD & SUPPLIES", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.50f, 0.94f, 1f));
            _vendorHoldHeaderText.supportRichText = true;
            SetRect(_vendorHoldHeaderText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-106f, 0f));

            var inspectHoldBtn = CreateButton(holdHdr.transform, "INSPECT [I]", new Color(0.16f, 0.44f, 0.48f), () =>
            {
                _tradePanel.SetActive(false);
                InventoryModal?.SetOpen(true);
            });
            SetRect(inspectHoldBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-100f, 4f), new Vector2(-6f, -4f));
            ConfigureTopStripButtonLabel(inspectHoldBtn);

            var holdViewport = CreatePanel(holdPane.transform, "VendorHoldViewport", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(4f, 4f), new Vector2(-4f, -36f), new Color(0.02f, 0.05f, 0.09f, 0.88f));
            holdViewport.AddComponent<RectMask2D>();
            var holdScroll = holdViewport.AddComponent<ScrollRect>();

            var holdContentGo = new GameObject("VendorHoldContent", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            holdContentGo.transform.SetParent(holdViewport.transform, false);
            var holdContentRt = holdContentGo.GetComponent<RectTransform>();
            holdContentRt.anchorMin = new Vector2(0f, 1f);
            holdContentRt.anchorMax = new Vector2(1f, 1f);
            holdContentRt.pivot = new Vector2(0.5f, 1f);
            holdContentRt.offsetMin = Vector2.zero;
            holdContentRt.offsetMax = Vector2.zero;
            var holdVlg = holdContentGo.GetComponent<VerticalLayoutGroup>();
            holdVlg.spacing = 5f;
            holdVlg.padding = new RectOffset(5, 5, 5, 5);
            holdVlg.childControlWidth = true;
            holdVlg.childControlHeight = true;
            holdVlg.childForceExpandWidth = true;
            holdVlg.childForceExpandHeight = false;
            var holdCsf = holdContentGo.GetComponent<ContentSizeFitter>();
            holdCsf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            holdCsf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            holdScroll.viewport = holdViewport.GetComponent<RectTransform>();
            holdScroll.content = holdContentRt;
            holdScroll.horizontal = false;
            holdScroll.vertical = true;
            holdScroll.movementType = ScrollRect.MovementType.Clamped;
            holdScroll.scrollSensitivity = 32f;
            _vendorHoldContentRoot = holdContentGo.transform;

            _vendorHoldEmptyRow = CreatePanel(_vendorHoldContentRoot, "VendorHoldEmpty", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, new Color(0.05f, 0.10f, 0.16f, 0.9f));
            var vheLe = _vendorHoldEmptyRow.AddComponent<LayoutElement>();
            vheLe.minHeight = 64f;
            vheLe.preferredHeight = 64f;
            _vendorHoldEmptyText = CreateText(_vendorHoldEmptyRow.transform, "Hold empty — click BUY on the left to watch items appear here live.", 11, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.72f, 0.86f, 0.95f));
            SetRect(_vendorHoldEmptyText.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 4f), new Vector2(-8f, -4f));
            _vendorHoldEmptyRow.SetActive(false);

            // ---- TAB 2: SAILING PLAN & CORRIDOR ROUTE BUILDER ----
            _sailingTabBody = CreatePanel(_tradePanel.transform, "SailingTabBody", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(16f, 14f), new Vector2(-16f, -154f), Color.clear);

            var portStrip = CreatePanel(_sailingTabBody.transform, "CorridorPortBar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -40f), Vector2.zero, new Color(0.05f, 0.10f, 0.16f, 0.9f));
            var pLbl = CreateText(portStrip.transform, "CORRIDOR PORT:", 13, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.75f, 0.88f, 0.96f));
            SetRect(pLbl.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(12f, 0f), new Vector2(142f, 0f));

            // 12 venues share the strip right of the label: each button takes 1/12 of it, and its
            // text shrinks to fit (best fit) instead of overflowing.
            var portButtons = CreatePanel(portStrip.transform, "CorridorPortButtons", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(148f, 4f), new Vector2(-4f, -4f), Color.clear);
            var ports = CorridorDestinations;
            for (int i = 0; i < ports.Length; i++)
            {
                int idx = i;
                string pCode = ports[i].code;
                float a0 = (float)i / ports.Length;
                float a1 = (float)(i + 1) / ports.Length;
                var pb = CreateButton(portButtons.transform, ports[i].label, new Color(0.14f, 0.26f, 0.38f), () => SelectDestinationPort(idx, pCode));
                SetRect(pb.GetComponent<RectTransform>(), new Vector2(a0, 0f), new Vector2(a1, 1f), new Vector2(2f, 0f), new Vector2(-2f, 0f));
                var pbText = pb.GetComponentInChildren<Text>();
                if (pbText != null)
                {
                    pbText.horizontalOverflow = HorizontalWrapMode.Wrap;
                    pbText.resizeTextForBestFit = true;
                    pbText.resizeTextMinSize = 8;
                    pbText.resizeTextMaxSize = 13;
                }
                _destPortImages.Add(pb.GetComponent<Image>());
                _destPortTexts.Add(pbText);
            }

            // Golden active quest corridor destination banner (shown only when a quest targets a corridor port)
            _sailingQuestBanner = CreatePanel(_sailingTabBody.transform, "SailingQuestBanner", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -72f), new Vector2(0f, -44f), new Color(0.24f, 0.18f, 0.05f, 0.96f));
            _sailingQuestBannerImg = _sailingQuestBanner.GetComponent<Image>();
            _sailingQuestAccentImg = CreatePanel(_sailingQuestBanner.transform, "QuestAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 0f), new Color(1f, 0.84f, 0.24f, 1f)).GetComponent<Image>();
            _sailingQuestBannerText = CreateText(_sailingQuestBanner.transform, "[QUEST] Destination", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.90f, 0.45f));
            _sailingQuestBannerText.resizeTextForBestFit = true;
            _sailingQuestBannerText.resizeTextMinSize = 9;
            _sailingQuestBannerText.resizeTextMaxSize = 12;
            SetRect(_sailingQuestBannerText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(10f, 0f), new Vector2(-180f, 0f));
            _sailingExchangeJumpBtn = CreateButton(_sailingQuestBanner.transform, "EXCHANGE", new Color(0.20f, 0.44f, 0.56f), () => HandleSailingExchangeJumpClicked());
            SetRect(_sailingExchangeJumpBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-264f, 3f), new Vector2(-178f, -3f));
            _sailingExchangeJumpBtnLbl = _sailingExchangeJumpBtn.GetComponentInChildren<Text>();
            _sailingExchangeJumpBtn.gameObject.SetActive(false);
            _sailingQuestActionBtn = CreateButton(_sailingQuestBanner.transform, "SELECT QUEST PORT", new Color(0.56f, 0.40f, 0.10f), () => TriggerSailingQuestAction());
            SetRect(_sailingQuestActionBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-172f, 3f), new Vector2(-6f, -3f));
            _sailingQuestActionBtnLbl = _sailingQuestActionBtn.GetComponentInChildren<Text>();
            _sailingQuestBanner.SetActive(false);

            // 2 rows of 1-click Captain's Standing Order & Passage Actions (exact crates/tacsim/src/port/orders.rs syntax)
            var row1 = CreatePanel(_sailingTabBody.transform, "OrderRow1", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -88f), new Vector2(0f, -46f), Color.clear);
            _sailingOrderRow1Rect = row1.GetComponent<RectTransform>();
            var r1Hlg = row1.AddComponent<HorizontalLayoutGroup>();
            r1Hlg.spacing = 8f; r1Hlg.childControlWidth = true; r1Hlg.childControlHeight = true; r1Hlg.childForceExpandWidth = true;

            _sailingPlanBtn = CreateButton(row1.transform, "Preview Route", new Color(0.14f, 0.42f, 0.54f), () =>
                InvokeSailingCorridorCommand("+ship/plan"));
            _sailingPlanBtnLbl = _sailingPlanBtn.GetComponentInChildren<Text>();
            _sailingUndockBtn = CreateButton(row1.transform, "Clear & Undock", new Color(0.14f, 0.54f, 0.34f), () =>
                InvokeSailingCorridorCommand("+ship/undock"));
            _sailingUndockBtnLbl = _sailingUndockBtn.GetComponentInChildren<Text>();
            _sailingQuickTopUpBtn = CreateButton(row1.transform, "Top Up Supplies", new Color(0.14f, 0.48f, 0.64f), () =>
                TriggerSailingQuickTopUp());
            _sailingQuickTopUpLbl = _sailingQuickTopUpBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_sailingQuickTopUpBtn);
            _sailingQuickTopUpBtn.gameObject.SetActive(false);
            CreateButton(row1.transform, "+ Bunker Fuel (fill)", new Color(0.48f, 0.32f, 0.12f), () =>
            {
                _twice.Disarm();
                OnCommandSubmitted?.Invoke("+ship/order buy propellant fill");
            });
            CreateButton(row1.transform, "+ Provisions (fill)", new Color(0.32f, 0.26f, 0.48f), () =>
            {
                _twice.Disarm();
                OnCommandSubmitted?.Invoke("+ship/order buy provisions fill");
            });
            CreateButton(row1.transform, "+ Buy Metals", new Color(0.14f, 0.44f, 0.36f), () =>
            {
                _twice.Disarm();
                OnCommandSubmitted?.Invoke($"+ship/order buy metals {GetOrderTradeQty()}");
            });

            var row2 = CreatePanel(_sailingTabBody.transform, "OrderRow2", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -136f), new Vector2(0f, -94f), Color.clear);
            _sailingOrderRow2Rect = row2.GetComponent<RectTransform>();
            var r2Hlg = row2.AddComponent<HorizontalLayoutGroup>();
            r2Hlg.spacing = 8f; r2Hlg.childControlWidth = true; r2Hlg.childControlHeight = true; r2Hlg.childForceExpandWidth = true;

            _sailingViaToggleBtn = CreateButton(row2.transform, "Route: Direct", new Color(0.16f, 0.36f, 0.52f), () => ToggleSailingViaKirkwood());
            _sailingViaToggleLbl = _sailingViaToggleBtn.GetComponentInChildren<Text>();
            _sailingViaToggleBtn.gameObject.SetActive(false);
            CreateButton(row2.transform, "+ Sell Volatiles (all)", new Color(0.46f, 0.34f, 0.14f), () =>
            {
                _twice.Disarm();
                OnCommandSubmitted?.Invoke("+ship/order sell volatiles all");
            });
            CreateButton(row2.transform, "+ Sell Alloys (all)", new Color(0.46f, 0.34f, 0.14f), () =>
            {
                _twice.Disarm();
                OnCommandSubmitted?.Invoke("+ship/order sell structural_alloys all");
            });
            _sailingDepartBtn = CreateButton(row2.transform, "+ Queue Depart", new Color(0.16f, 0.50f, 0.42f), () =>
            {
                _twice.Disarm();
                InvokeSailingCorridorCommand("+ship/order depart");
            });
            _sailingDepartBtnLbl = _sailingDepartBtn.GetComponentInChildren<Text>();
            _sailingTopLoopBtn = CreateButton(row2.transform, "Queue Top Loop", new Color(0.14f, 0.54f, 0.36f), () => TriggerQueueTopBulletinLoop());
            _sailingTopLoopBtnLbl = _sailingTopLoopBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_sailingTopLoopBtn);
            _sailingTopLoopBtn.gameObject.SetActive(false);
            _sailingBackhaulBtn = CreateButton(row2.transform, "Queue Backhaul", new Color(0.16f, 0.46f, 0.56f), () => TriggerQueueDestinationBackhaul());
            _sailingBackhaulBtnLbl = _sailingBackhaulBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_sailingBackhaulBtn);
            _sailingBackhaulBtn.gameObject.SetActive(false);
            CreateButton(row2.transform, "Standing Orders", new Color(0.16f, 0.32f, 0.44f), () =>
            {
                _twice.Disarm();
                OnCommandSubmitted?.Invoke("+ship/orders");
            });
            _sailingClearQueueBtn = CreateButton(row2.transform, "Clear Queue", new Color(0.44f, 0.18f, 0.20f), () =>
                TriggerSailingClearQueue());
            _sailingClearQueueBtnLbl = _sailingClearQueueBtn.GetComponentInChildren<Text>();
            // Review B-181: Disable Clear Queue on an empty sailing plan.
            _sailingClearQueueBtn.interactable = false;

            // Wave NO / NT: Custom Sailing Order Leg Builder row (Buy / Sell / Await Rigs) + live Preview strip
            var row3 = CreatePanel(_sailingTabBody.transform, "OrderRow3", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -176f), new Vector2(0f, -140f), Color.clear);
            _sailingOrderRow3Rect = row3.GetComponent<RectTransform>();
            var r3Hlg = row3.AddComponent<HorizontalLayoutGroup>();
            r3Hlg.spacing = 6f; r3Hlg.childControlWidth = true; r3Hlg.childControlHeight = true; r3Hlg.childForceExpandWidth = true;

            _sailingLegActionBtn = CreateButton(row3.transform, "LEG: BUY", new Color(0.14f, 0.44f, 0.56f), () =>
            {
                if (_sailingLegAction == "buy")
                {
                    _sailingLegAction = "sell";
                    _sailingLegIsBuy = false;
                    if (_sailingLegQtyMode == "fill") _sailingLegQtyMode = "all";
                }
                else if (_sailingLegAction == "sell")
                {
                    // Review B-177: Preserve buy/sell qty separately so default "10" never leaks into `until=10h`.
                    if (_sailingLegQtyInput != null)
                    {
                        _sailingLegSavedQtyText = _sailingLegQtyInput.text;
                        _sailingLegQtyInput.text = _sailingLegSavedAwaitHoursText;
                    }
                    _sailingLegAction = "await";
                    _sailingLegIsBuy = false;
                }
                else
                {
                    if (_sailingLegQtyInput != null)
                    {
                        if (_sailingLegAction == "await")
                            _sailingLegSavedAwaitHoursText = _sailingLegQtyInput.text;
                        else if (_sailingLegAction == "depart")
                            _sailingDepartAtCustom = _sailingLegQtyInput.text;
                        _sailingLegQtyInput.text = string.IsNullOrWhiteSpace(_sailingLegSavedQtyText)
                            ? "10"
                            : _sailingLegSavedQtyText;
                    }
                    if (_sailingLegLimitInput != null && _sailingLegAction == "depart")
                    {
                        _sailingDepartUntilCustom = _sailingLegLimitInput.text;
                        _sailingLegLimitInput.text = string.Empty;
                    }
                    _sailingLegAction = "buy";
                    _sailingLegIsBuy = true;
                    if (_sailingLegQtyMode == "all") _sailingLegQtyMode = "count";
                }
                RefreshSailingLegPreview();
            });
            _sailingLegActionBtnLbl = _sailingLegActionBtn.GetComponentInChildren<Text>();
            _sailingLegGoodBtn = CreateButton(row3.transform, "Good: metals", new Color(0.16f, 0.34f, 0.44f), () =>
            {
                if (_sailingLegAction == "await")
                {
                    _sailingAwaitRigSlot = (_sailingAwaitRigSlot + 1) % (TacSimEconomyParsers.MaxBayRigSlots + 1);
                }
                else if (_sailingLegAction == "depart")
                {
                    _sailingDepartAtIndex = (_sailingDepartAtIndex + 1) % TacSimEconomyParsers.DepartAtPresets.Length;
                    _sailingDepartAtCustom = TacSimEconomyParsers.DepartAtPresets[_sailingDepartAtIndex];
                    if (_sailingLegQtyInput != null) _sailingLegQtyInput.text = _sailingDepartAtCustom;
                }
                else
                {
                    _sailingLegGoodIndex = (_sailingLegGoodIndex + 1) % SailingLegGoods.Length;
                    string g = SailingLegGoods[_sailingLegGoodIndex];
                    if (_sailingLegQtyMode == "fill" && g != "propellant" && g != "provisions")
                        _sailingLegQtyMode = "count";
                }
                RefreshSailingLegPreview();
            });
            _sailingLegGoodBtnLbl = _sailingLegGoodBtn.GetComponentInChildren<Text>();
            _sailingLegQtyModeBtn = CreateButton(row3.transform, "Mode: Qty", new Color(0.18f, 0.30f, 0.40f), () =>
            {
                if (_sailingLegAction == "await")
                {
                    int curIdx = Array.IndexOf(SailingAwaitHourPresets, _sailingAwaitUntilHours);
                    int nextIdx = (curIdx + 1) % SailingAwaitHourPresets.Length;
                    _sailingAwaitUntilHours = SailingAwaitHourPresets[nextIdx];
                    if (_sailingLegQtyInput != null)
                    {
                        _sailingLegSavedAwaitHoursText = _sailingAwaitUntilHours > 0
                            ? _sailingAwaitUntilHours.ToString(CultureInfo.InvariantCulture)
                            : string.Empty;
                        _sailingLegQtyInput.text = _sailingLegSavedAwaitHoursText;
                    }
                }
                else if (_sailingLegAction == "depart")
                {
                    _sailingDepartThrottleIndex = (_sailingDepartThrottleIndex + 1) % TacSimEconomyParsers.DepartThrottlePresets.Length;
                }
                else
                {
                    string g = SailingLegGoods[_sailingLegGoodIndex];
                    bool isCons = g == "propellant" || g == "provisions";
                    if (_sailingLegIsBuy)
                        _sailingLegQtyMode = (_sailingLegQtyMode == "count" && isCons) ? "fill" : "count";
                    else
                        _sailingLegQtyMode = _sailingLegQtyMode == "count" ? "all" : "count";
                }
                RefreshSailingLegPreview();
            });
            _sailingLegQtyModeBtnLbl = _sailingLegQtyModeBtn.GetComponentInChildren<Text>();
            _sailingLegQtyInput = CreateInputField(row3.transform, "Qty", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _sailingLegQtyInput.text = "10";
            _sailingLegQtyInput.onValueChanged.AddListener(_ => RefreshSailingLegPreview());
            _sailingLegLimitInput = CreateInputField(row3.transform, "Max/Min cr", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _sailingLegLimitInput.onValueChanged.AddListener(_ => RefreshSailingLegPreview());
            _sailingLegQueueBtn = CreateButton(row3.transform, "+ Queue Leg", new Color(0.14f, 0.54f, 0.38f), () => TriggerQueueCustomSailingLegForTests());
            _sailingLegQueueBtnLbl = _sailingLegQueueBtn.GetComponentInChildren<Text>();
            CreateButton(row3.transform, "Sched Depart", new Color(0.16f, 0.42f, 0.48f), () =>
            {
                if (_sailingLegAction != "depart")
                {
                    if (_sailingLegQtyInput != null)
                    {
                        if (_sailingLegAction == "await")
                            _sailingLegSavedAwaitHoursText = _sailingLegQtyInput.text;
                        else
                            _sailingLegSavedQtyText = _sailingLegQtyInput.text;
                    }
                    _sailingLegAction = "depart";
                    _sailingLegIsBuy = false;
                    if (_sailingLegQtyInput != null) _sailingLegQtyInput.text = _sailingDepartAtCustom;
                    if (_sailingLegLimitInput != null) _sailingLegLimitInput.text = _sailingDepartUntilCustom;
                }
                else
                {
                    if (_sailingLegQtyInput != null)
                    {
                        _sailingDepartAtCustom = _sailingLegQtyInput.text;
                        _sailingLegQtyInput.text = string.IsNullOrWhiteSpace(_sailingLegSavedQtyText) ? "10" : _sailingLegSavedQtyText;
                    }
                    if (_sailingLegLimitInput != null)
                    {
                        _sailingDepartUntilCustom = _sailingLegLimitInput.text;
                        _sailingLegLimitInput.text = string.Empty;
                    }
                    _sailingLegAction = "buy";
                    _sailingLegIsBuy = true;
                }
                RefreshSailingLegPreview();
            });

            _sailingLegPreviewStrip = CreatePanel(_sailingTabBody.transform, "OrderLegPreviewStrip", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -212f), new Vector2(0f, -180f), new Color(0.05f, 0.14f, 0.22f, 0.96f));
            _sailingLegPreviewRect = _sailingLegPreviewStrip.GetComponent<RectTransform>();
            _sailingLegPreviewBg = _sailingLegPreviewStrip.GetComponent<Image>();
            CreatePanel(_sailingLegPreviewStrip.transform, "OrderLegPreviewAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 0f), new Color(0.32f, 0.86f, 0.96f, 1f));
            _sailingLegPreviewLabel = CreateText(_sailingLegPreviewStrip.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
            _sailingLegPreviewLabel.supportRichText = true;
            _sailingLegPreviewLabel.resizeTextForBestFit = true;
            _sailingLegPreviewLabel.resizeTextMinSize = 9;
            _sailingLegPreviewLabel.resizeTextMaxSize = 11;
            SetRect(_sailingLegPreviewLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(-146f, -2f));
            _sailingLegClampBtn = CreateButton(_sailingLegPreviewStrip.transform, "CLAMP QTY", new Color(0.56f, 0.36f, 0.12f), () => TriggerClampSailingLegQtyForTests());
            _sailingLegClampBtnLbl = _sailingLegClampBtn.GetComponentInChildren<Text>();
            if (_sailingLegClampBtnLbl != null) _sailingLegClampBtnLbl.fontSize = 10;
            SetRect(_sailingLegClampBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-138f, 3f), new Vector2(-8f, -3f));
            _sailingLegClampBtn.gameObject.SetActive(false);
            _sailingLegPreviewStrip.SetActive(false);

            var sailViewport = CreatePanel(_sailingTabBody.transform, "SailingOutputViewport", new Vector2(0f, 0f), new Vector2(1f, 1f), Vector2.zero, new Vector2(0f, -218f), new Color(0.02f, 0.05f, 0.09f, 0.90f));
            _sailingOutputViewportRect = sailViewport.GetComponent<RectTransform>();
            sailViewport.AddComponent<RectMask2D>();

            // Wave E: Interactive Filed Sailing Plan Order Cards panel docked at top of SailingOutputViewport
            _sailingOrdersCardsPanel = CreatePanel(sailViewport.transform, "SailingOrdersCardsPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -124f), new Vector2(-8f, -6f), new Color(0.04f, 0.09f, 0.14f, 0.96f));
            _sailingOrdersCardsRt = _sailingOrdersCardsPanel.GetComponent<RectTransform>();
            _sailingPlanHeaderText = CreateText(_sailingOrdersCardsPanel.transform, "FILED SAILING PLAN", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.55f, 0.94f, 0.80f));
            _sailingPlanHeaderText.supportRichText = true;
            SetRect(_sailingPlanHeaderText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -26f), new Vector2(-118f, -2f));
            _sailingPlanPauseBtn = CreateButton(_sailingOrdersCardsPanel.transform, "PAUSE PLAN", new Color(0.52f, 0.36f, 0.12f), () => TriggerToggleSailingPlanPause());
            _sailingPlanPauseBtnLbl = _sailingPlanPauseBtn.GetComponentInChildren<Text>();
            if (_sailingPlanPauseBtnLbl != null) _sailingPlanPauseBtnLbl.fontSize = 10;
            SetRect(_sailingPlanPauseBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-112f, -24f), new Vector2(-6f, -4f));

            // Review B-160: Scrollable order card viewport so all 16 standing orders remain rendered & interactive.
            var ordViewport = CreatePanel(_sailingOrdersCardsPanel.transform, "SailingOrderCardsViewport", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(6f, 4f), new Vector2(-6f, -28f), Color.clear);
            ordViewport.AddComponent<RectMask2D>();
            var ordScroll = ordViewport.AddComponent<ScrollRect>();
            var ordListGo = new GameObject("SailingOrderCardsContent", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            ordListGo.transform.SetParent(ordViewport.transform, false);
            var ordListRt = ordListGo.GetComponent<RectTransform>();
            ordListRt.anchorMin = new Vector2(0f, 1f);
            ordListRt.anchorMax = new Vector2(1f, 1f);
            ordListRt.pivot = new Vector2(0.5f, 1f);
            ordListRt.offsetMin = Vector2.zero;
            ordListRt.offsetMax = Vector2.zero;
            var oVlg = ordListGo.GetComponent<VerticalLayoutGroup>();
            oVlg.spacing = 4f;
            oVlg.childControlWidth = true;
            oVlg.childControlHeight = true;
            oVlg.childForceExpandWidth = true;
            oVlg.childForceExpandHeight = false;
            var oCsf = ordListGo.GetComponent<ContentSizeFitter>();
            oCsf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            oCsf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            ordScroll.viewport = ordViewport.GetComponent<RectTransform>();
            ordScroll.content = ordListRt;
            ordScroll.horizontal = false;
            ordScroll.vertical = true;
            ordScroll.movementType = ScrollRect.MovementType.Clamped;
            _sailingOrderCardsContent = ordListGo.transform;
            _sailingOrdersCardsPanel.SetActive(false);

            var sailTextViewport = CreatePanel(sailViewport.transform, "SailingTextScrollViewport", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.clear);
            _sailingTextScrollViewportRect = sailTextViewport.GetComponent<RectTransform>();
            sailTextViewport.AddComponent<RectMask2D>();
            var sailScroll = sailTextViewport.AddComponent<ScrollRect>();
            _sailingPlanOutputText = CreateText(sailTextViewport.transform, "Select a corridor destination above to preview burn & stores or queue captain's standing orders.", 14, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.94f, 1f));
            _sailingPlanOutputText.supportRichText = true;
            _sailingPlanOutputText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _sailingPlanOutputText.verticalOverflow = VerticalWrapMode.Overflow;
            var sFitter = _sailingPlanOutputText.gameObject.AddComponent<ContentSizeFitter>();
            sFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            sFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _sailingPlanOutputText.rectTransform.anchorMin = new Vector2(0f, 1f);
            _sailingPlanOutputText.rectTransform.anchorMax = new Vector2(1f, 1f);
            _sailingPlanOutputText.rectTransform.pivot = new Vector2(0.5f, 1f);
            _sailingPlanOutputText.rectTransform.offsetMin = new Vector2(12f, 0f);
            _sailingPlanOutputText.rectTransform.offsetMax = new Vector2(-12f, 0f);
            sailScroll.viewport = _sailingTextScrollViewportRect;
            sailScroll.content = _sailingPlanOutputText.rectTransform;
            sailScroll.horizontal = false;
            sailScroll.vertical = true;
            sailScroll.movementType = ScrollRect.MovementType.Clamped;

            EconomyPanels = new TacSimEconomyPanels(
                _uiFont,
                cmd =>
                {
                    if (!ShowMovedDesk(cmd)) OnCommandSubmitted?.Invoke(cmd);
                },
                () => _boundTradeState != null && !string.IsNullOrEmpty(_boundTradeState.SelectedDestinationPort)
                    ? _boundTradeState.SelectedDestinationPort
                    : "stickney",
                () => _activeHullRef,
                // `+escort/post` takes only `#<dbref>`; prefer structured `port.trade` ship.hull_id, falling back to HUD active hull ref.
                () => _boundTradeState != null && !string.IsNullOrEmpty(_boundTradeState.ShipHullId)
                    ? _boundTradeState.ShipHullId
                    : _activeHullRef,
                () => _boundTradeState);
            EconomyPanels.FillInputLine = line =>
            {
                _tradePanel.SetActive(false);
                FillChatInput(line);
            };
            EconomyPanels.BuildSubPanels(_tradePanel.transform);
            EconomyPanels.OnIndustryQuestTurnInDispatched += () =>
            {
                if (_tradePanel != null) _tradePanel.SetActive(false);
            };
            EconomyPanels.OnIndustryQuestWayfinderRequested += () =>
            {
                if (_tradePanel != null) _tradePanel.SetActive(false);
                QuestJournal?.TriggerTrackerWayfinder();
            };
            EconomyPanels.OnIndustryQuestClearHoldRequested += () =>
            {
                SwitchTradeTerminalTab(TradeTerminalTab.Exchange, autoQuery: false);
                OnRefreshTradeRequested?.Invoke();
            };
            EconomyPanels.OnJumpToExchangeRequested += (goodCode, preferSellBids) =>
            {
                JumpFromHistoryToExchange(goodCode, preferSellBids);
            };
            EconomyPanels.OnBoardRefreshRequested += () => OnRefreshTradeRequested?.Invoke();
            EconomyPanels.OnTreasuryRequested += () =>
            {
                SwitchTradeTerminalTab(TradeTerminalTab.History);
                EconomyPanels.SetTreasuryDeskOpen(true);
            };

            _sailingTabBody.SetActive(false);
            BuildTradeHelpView();
            _tradePanel.SetActive(false);
        }

        /// <summary>The help page of the trade terminal. It lies over the open tab until it is closed.</summary>
        private void BuildTradeHelpView()
        {
            _tradeHelpView = CreatePanel(_tradePanel.transform, "TradeHelpView", Vector2.zero, Vector2.one, new Vector2(16f, 14f), new Vector2(-16f, -154f), new Color(0.03f, 0.07f, 0.12f, 1f));
            _tradeHelpTitle = CreateText(_tradeHelpView.transform, string.Empty, 15, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.42f, 0.92f, 1f));
            SetRect(_tradeHelpTitle.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -34f), new Vector2(-130f, -2f));
            var closeBtn = CreateButton(_tradeHelpView.transform, "CLOSE HELP", new Color(0.45f, 0.16f, 0.18f), () => _tradeHelpView.SetActive(false));
            SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-122f, -34f), new Vector2(-4f, -2f));

            var viewport = CreatePanel(_tradeHelpView.transform, "TradeHelpViewport", Vector2.zero, Vector2.one, Vector2.zero, new Vector2(0f, -38f), new Color(0.02f, 0.05f, 0.09f, 0.85f));
            viewport.AddComponent<RectMask2D>();
            _tradeHelpScroll = viewport.AddComponent<ScrollRect>();
            var content = new GameObject("TradeHelpContent", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            content.transform.SetParent(viewport.transform, false);
            var contentRt = content.GetComponent<RectTransform>();
            contentRt.pivot = new Vector2(0.5f, 1f);
            SetRect(contentRt, new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);
            var vlg = content.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 12f;
            vlg.padding = new RectOffset(12, 12, 8, 8);
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            content.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _tradeHelpScroll.viewport = viewport.GetComponent<RectTransform>();
            _tradeHelpScroll.content = contentRt;
            _tradeHelpScroll.horizontal = false;
            _tradeHelpScroll.movementType = ScrollRect.MovementType.Clamped;
            _tradeHelpScroll.scrollSensitivity = 36f;
            _tradeHelpView.SetActive(false);
        }

        /// <summary>
        /// Shows a help page if this line is one and the trade terminal is open. `help` sends a page as one line
        /// with headings in it, right after a line with its title. The page never goes into the tab's log: that
        /// log is short, and the tab draws its cards from it.
        /// </summary>
        public bool TryShowTradeHelp(string plainLine)
        {
            if (_tradePanel == null || !_tradePanel.activeSelf || plainLine == null ||
                plainLine.IndexOf("\n## ", StringComparison.Ordinal) < 0)
                return false;
            var tabLines = _tabEchoLines[ActiveTradeTab];
            int last = tabLines.Count - 1;
            _tradeHelpTitle.text = last >= 0 ? TacSimEconomyPanels.StripRichTags(tabLines[last]) : string.Empty;
            if (last >= 0) tabLines.RemoveAt(last);
            ShowTabLines(tabLines);

            // One text for each section: Unity cuts a single text at about 16,000 characters.
            var content = _tradeHelpScroll.content;
            for (int i = content.childCount - 1; i >= 0; i--)
                DestroySafe(content.GetChild(i).gameObject);
            foreach (string section in plainLine.Replace("\r", string.Empty).Replace("\n## ", "\0## ").Split('\0'))
            {
                var text = CreateText(content, section.Trim(), 13, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.88f, 0.93f, 0.97f));
                text.horizontalOverflow = HorizontalWrapMode.Wrap;
                text.verticalOverflow = VerticalWrapMode.Overflow;
            }
            _tradeHelpView.SetActive(true);
            LayoutRebuilder.ForceRebuildLayoutImmediate(content);
            _tradeHelpScroll.verticalNormalizedPosition = 1f;
            return true;
        }

        private void BuildGaugeCell(Transform strip, int index, string title, string initialVal, Color barColor, out Image fillImg, out Text valText)
        {
            float a0 = index * 0.25f;
            float a1 = (index + 1) * 0.25f;
            var cell = CreatePanel(strip, $"Gauge_{title}", new Vector2(a0, 0f), new Vector2(a1, 1f), new Vector2(8f, 6f), new Vector2(-8f, -6f), Color.clear);

            var hdr = CreateText(cell.transform, title, 11, FontStyle.Bold, TextAnchor.UpperLeft, new Color(0.68f, 0.82f, 0.92f));
            SetRect(hdr.rectTransform, new Vector2(0f, 0.5f), new Vector2(0.52f, 1f), Vector2.zero, Vector2.zero);

            valText = CreateText(cell.transform, initialVal, 12, FontStyle.Bold, TextAnchor.UpperRight, Color.white);
            SetRect(valText.rectTransform, new Vector2(0.48f, 0.5f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);

            var track = CreatePanel(cell.transform, "BarTrack", new Vector2(0f, 0f), new Vector2(1f, 0.42f), new Vector2(0f, 2f), new Vector2(0f, -2f), new Color(0.08f, 0.14f, 0.20f, 1f));
            var fillGo = CreatePanel(track.transform, "BarFill", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, Vector2.zero, barColor);
            fillImg = fillGo.GetComponent<Image>();
        }

        private void BuildDockingHudOverlay(Transform parent)
        {
            _dockingPanel = CreatePanel(parent, "DockingHud", new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-460f, -380f), new Vector2(-16f, -76f), new Color(0.03f, 0.08f, 0.13f, 0.92f));
            var hdr = CreateText(_dockingPanel.transform, "60 Hz 6-DOF BOW COLLAR ALIGNMENT", 16, FontStyle.Bold, TextAnchor.UpperLeft, new Color(0.35f, 0.95f, 0.78f));
            SetRect(hdr.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(14f, -34f), new Vector2(-14f, -8f));

            string[] names = { "LAT", "ATT", "ROLL", "CLOS", "RNG" };
            for (int i = 0; i < 5; i++)
            {
                float x0 = 14f + i * 84f;
                var pill = CreatePanel(_dockingPanel.transform, $"Gate_{i}", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x0, -72f), new Vector2(x0 + 78f, -40f), new Color(0.45f, 0.28f, 0.08f, 0.95f));
                _gatePills[i] = pill.GetComponent<Image>();
                _gateLabels[i] = CreateText(pill.transform, names[i], 13, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
                SetRect(_gateLabels[i].rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            }

            _dockingTelemetryText = CreateText(_dockingPanel.transform, "", 14, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.95f, 1.0f));
            _dockingTelemetryText.supportRichText = true;
            SetRect(_dockingTelemetryText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(14f, 46f), new Vector2(-14f, -82f));

            var dockActionRow = CreatePanel(_dockingPanel.transform, "DockingActionRow", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(14f, 10f), new Vector2(-14f, 38f), Color.clear);
            var dhlg = dockActionRow.AddComponent<HorizontalLayoutGroup>();
            dhlg.spacing = 6f;
            dhlg.childControlWidth = true;
            dhlg.childControlHeight = true;
            dhlg.childForceExpandWidth = true;

            _dockBrakeBtn = CreateButton(dockActionRow.transform, "BRAKE [F]", new Color(0.58f, 0.28f, 0.14f), () => OnCommandSubmitted?.Invoke("ui:dock_brake"));
            ConfigureTopStripButtonLabel(_dockBrakeBtn);
            _dockDampBtn = CreateButton(dockActionRow.transform, "DAMP: ON", new Color(0.16f, 0.42f, 0.54f), () => OnCommandSubmitted?.Invoke("ui:dock_dampeners"));
            _dockDampLbl = _dockDampBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_dockDampBtn);
            _dockAssistBtn = CreateButton(dockActionRow.transform, "ASSIST: OFF", new Color(0.16f, 0.36f, 0.46f), () => OnCommandSubmitted?.Invoke("ui:dock_assist"));
            _dockAssistLbl = _dockAssistBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_dockAssistBtn);
            _dockAbortBtn = CreateButton(dockActionRow.transform, "ABORT", new Color(0.62f, 0.18f, 0.18f), () => OnCommandSubmitted?.Invoke("ui:dock_abort"));
            ConfigureTopStripButtonLabel(_dockAbortBtn);

            _dockingPanel.SetActive(false);
        }

        private void BuildModalInspector(Transform parent)
        {
            _modalPanel = CreatePanel(parent, "ModalInspector", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-390f, -255f), new Vector2(390f, 265f), new Color(0.04f, 0.08f, 0.13f, 0.99f));
            _modalHeaderText = CreateText(_modalPanel.transform, "TERMINAL", 20, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.42f, 0.90f, 1.0f));
            SetRect(_modalHeaderText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(20f, -46f), new Vector2(-120f, -10f));

            var closeBtn = CreateButton(_modalPanel.transform, "CLOSE [ESC]", new Color(0.45f, 0.16f, 0.18f), () => CloseDetailModal(cancelServerRequest: true));
            SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-115f, -44f), new Vector2(-14f, -10f));

            var modalViewport = CreatePanel(_modalPanel.transform, "ModalViewport", new Vector2(0f, 0.28f), new Vector2(1f, 1f), new Vector2(20f, 8f), new Vector2(-20f, -54f), new Color(0f, 0f, 0f, 0.02f));
            _modalViewportRect = modalViewport.GetComponent<RectTransform>();
            modalViewport.AddComponent<RectMask2D>();
            _modalScrollRect = modalViewport.AddComponent<ScrollRect>();

            _modalBodyText = CreateText(modalViewport.transform, "", 14, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.88f, 0.93f, 0.97f));
            _modalBodyText.supportRichText = true;
            _modalBodyText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _modalBodyText.verticalOverflow = VerticalWrapMode.Overflow;
            var modalFitter = _modalBodyText.gameObject.AddComponent<ContentSizeFitter>();
            modalFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            modalFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _modalBodyText.rectTransform.anchorMin = new Vector2(0f, 1f);
            _modalBodyText.rectTransform.anchorMax = new Vector2(1f, 1f);
            _modalBodyText.rectTransform.pivot = new Vector2(0.5f, 1f);
            _modalBodyText.rectTransform.offsetMin = Vector2.zero;
            _modalBodyText.rectTransform.offsetMax = Vector2.zero;

            _modalScrollRect.viewport = _modalViewportRect;
            _modalScrollRect.content = _modalBodyText.rectTransform;
            _modalScrollRect.horizontal = false;
            _modalScrollRect.vertical = true;
            _modalScrollRect.movementType = ScrollRect.MovementType.Clamped;
            _modalScrollRect.scrollSensitivity = 28f;

            _modalOfferRow = CreatePanel(_modalPanel.transform, "ModalOfferActionBar", new Vector2(0f, 0.28f), new Vector2(1f, 0.355f), new Vector2(20f, 2f), new Vector2(-20f, -2f), new Color(0.04f, 0.16f, 0.15f, 0.96f));
            var modalOfferHlg = _modalOfferRow.AddComponent<HorizontalLayoutGroup>();
            modalOfferHlg.spacing = 6f;
            modalOfferHlg.padding = new RectOffset(8, 8, 3, 3);
            modalOfferHlg.childControlWidth = true;
            modalOfferHlg.childControlHeight = true;
            modalOfferHlg.childForceExpandWidth = false;
            var modalOfferTag = CreateText(_modalOfferRow.transform, "OFFER:", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.42f, 0.98f, 0.72f));
            var modalTagLe = modalOfferTag.gameObject.AddComponent<LayoutElement>();
            modalTagLe.minWidth = 48f;
            modalTagLe.preferredWidth = 48f;
            modalTagLe.flexibleWidth = 0f;
            _modalOfferButtons.Clear();
            _modalOfferLabels.Clear();
            _modalOfferImages.Clear();
            _modalOfferSlotIndices.Clear();
            for (int i = 0; i < MaxChatOfferChips; i++)
            {
                int modalIdx = i;
                var mBtn = CreateButton(_modalOfferRow.transform, "Accept", new Color(0.11f, 0.44f, 0.30f, 0.98f), () => HandleModalOfferClicked(modalIdx));
                var mLbl = mBtn.GetComponentInChildren<Text>();
                if (mLbl != null)
                {
                    mLbl.fontSize = 12;
                    mLbl.resizeTextForBestFit = true;
                    mLbl.resizeTextMinSize = 9;
                    mLbl.resizeTextMaxSize = 12;
                }
                var mLe = mBtn.gameObject.AddComponent<LayoutElement>();
                mLe.flexibleWidth = 1f;
                mBtn.gameObject.SetActive(false);
                _modalOfferButtons.Add(mBtn);
                _modalOfferLabels.Add(mLbl);
                _modalOfferImages.Add(mBtn.GetComponent<Image>());
            }
            _modalOfferRow.SetActive(false);

            _npcSayInput = CreateInputField(_modalPanel.transform, "Speak directly to NPC (Enter)...", new Vector2(0f, 0.18f), new Vector2(1f, 0.27f), new Vector2(20f, 0f), new Vector2(-20f, 0f));
            _npcSayPlaceholderText = _npcSayInput.placeholder as Text;
            _npcSayInput.onSubmit.AddListener(_ => SubmitNpcInput());
            _npcSayInput.onValueChanged.AddListener(val => HandleInputComposingEdited(val, isNpcSayBox: true));

            var btnBar = CreatePanel(_modalPanel.transform, "ModalActionButtons", new Vector2(0f, 0f), new Vector2(1f, 0.16f), new Vector2(16f, 12f), new Vector2(-16f, -2f), Color.clear);
            var hlg = btnBar.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 10f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            _modalButtonsRoot = btnBar.transform;

            _modalPanel.SetActive(false);
        }

        private void BuildLoginAndAvatarOverlay(Transform root)
        {
            _loginPanel = CreatePanel(root, "LoginOverlay", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.02f, 0.04f, 0.07f, 0.90f));
            var loginOptionsBtn = CreateButton(_loginPanel.transform, "DISPLAY / OPTIONS", new Color(0.14f, 0.28f, 0.42f), () => DisplayOptions?.SetOpen(true));
            SetRect(loginOptionsBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-196f, -54f), new Vector2(-20f, -16f));
            var card = CreatePanel(_loginPanel.transform, "LoginCard", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-350f, -218f), new Vector2(350f, 218f), new Color(0.06f, 0.10f, 0.16f, 0.98f));

            var title = CreateText(card.transform, "RUSTMUSH // TACSIM 2350 — 3D CLIENT", 22, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.45f, 0.90f, 1f));
            SetRect(title.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(20f, -50f), new Vector2(-20f, -10f));

            _credentialsGroup = CreatePanel(card.transform, "CredentialsGroup", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.clear);

            string prefUrl = Application.isPlaying ? PlayerPrefs.GetString(PrefLastUrl, "https://dev1.conclav.io") : "https://dev1.conclav.io";
            string savedUrl = ResolveInitialServerUrl(
                Environment.GetCommandLineArgs(),
                Environment.GetEnvironmentVariable("TACSIM_SERVER_URL"),
                prefUrl);
            string savedAcct = Application.isPlaying ? PlayerPrefs.GetString(PrefLastAccount, "nick") : "nick";
            string savedChar = Application.isPlaying ? PlayerPrefs.GetString(PrefLastCharacter, string.Empty) : string.Empty;
            int savedAvatarInt = Application.isPlaying ? PlayerPrefs.GetInt(PrefLastAvatar, (int)PlayerAvatarPreset.StellarTrooperFemale) : (int)PlayerAvatarPreset.StellarTrooperFemale;
            PlayerAvatarPreset initialAvatar = (savedAvatarInt >= 0 && savedAvatarInt <= (int)PlayerAvatarPreset.StellarGirlCeleste)
                ? (PlayerAvatarPreset)savedAvatarInt
                : PlayerAvatarPreset.StellarTrooperFemale;

            _urlInput = CreateInputField(_credentialsGroup.transform, "Server URL (e.g. https://dev1.conclav.io)", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(28f, -98f), new Vector2(-28f, -58f));
            _urlInput.text = savedUrl;

            _accountInput = CreateInputField(_credentialsGroup.transform, "Account Name", new Vector2(0f, 1f), new Vector2(0.5f, 1f), new Vector2(28f, -146f), new Vector2(-8f, -106f));
            _accountInput.text = savedAcct;

            _passwordInput = CreateInputField(_credentialsGroup.transform, "Password", new Vector2(0.5f, 1f), new Vector2(1f, 1f), new Vector2(8f, -146f), new Vector2(-28f, -106f));
            _passwordInput.contentType = InputField.ContentType.Password;
            _passwordInput.text = "";
            _passwordInput.onSubmit.AddListener(_ =>
            {
                if (!string.IsNullOrEmpty(_passwordInput.text))
                    SubmitAuth(isRegister: false);
            });

            _charNameInput = CreateInputField(_credentialsGroup.transform, "Character Name (optional for Login; required for Register)", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(28f, -194f), new Vector2(-28f, -154f));
            _charNameInput.text = savedChar;

            var avHdr = CreateText(_credentialsGroup.transform, "SELECT 3RD-PERSON PLAYER AVATAR (CUSTOMIZE FULL LOOK IN [C] SHEET)", 13, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.72f, 0.86f, 0.96f));
            SetRect(avHdr.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(28f, -228f), new Vector2(-28f, -204f));

            string[] avNames = { "Trooper (M)", "Trooper (F)", "Street Fighter (M)", "Street Fighter (F)", "Astra", "Celeste" };
            var avRow = CreatePanel(_credentialsGroup.transform, "LoginAvatarRow", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(28f, -278f), new Vector2(-28f, -234f), Color.clear);
            var avHlg = avRow.AddComponent<HorizontalLayoutGroup>();
            avHlg.spacing = 6f;
            avHlg.childControlWidth = true;
            avHlg.childControlHeight = true;
            avHlg.childForceExpandWidth = true;
            for (int i = 0; i < avNames.Length; i++)
            {
                int captured = i;
                var btn = CreateButton(avRow.transform, avNames[i], new Color(0.14f, 0.25f, 0.36f), () => SelectAvatar((PlayerAvatarPreset)captured));
                ConfigureTopStripButtonLabel(btn);
                _avatarButtons.Add(btn.GetComponent<Image>());
            }
            SelectAvatar(initialAvatar);

            var loginBtn = CreateButton(_credentialsGroup.transform, "LOGIN TO MUSHD", new Color(0.14f, 0.52f, 0.40f), () => SubmitAuth(isRegister: false));
            SetRect(loginBtn.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0.5f, 1f), new Vector2(28f, -342f), new Vector2(-8f, -294f));

            var regBtn = CreateButton(_credentialsGroup.transform, "REGISTER ACCOUNT", new Color(0.16f, 0.40f, 0.62f), () => SubmitAuth(isRegister: true));
            SetRect(regBtn.GetComponent<RectTransform>(), new Vector2(0.5f, 1f), new Vector2(1f, 1f), new Vector2(8f, -342f), new Vector2(-28f, -294f));

            // Character selection view (shown if an account has multiple characters)
            _charSelectGroup = CreatePanel(card.transform, "CharacterSelectGroup", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.clear);
            var csHdr = CreateText(_charSelectGroup.transform, "SELECT CHARACTER TO ATTACH", 17, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.75f, 0.92f, 1f));
            SetRect(csHdr.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(28f, -92f), new Vector2(-28f, -58f));

            var listPanel = CreatePanel(_charSelectGroup.transform, "CharacterButtons", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(40f, -292f), new Vector2(-40f, -100f), Color.clear);
            var vlg = listPanel.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 10f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            _charSelectListRoot = listPanel.transform;

            var backBtn = CreateButton(_charSelectGroup.transform, "<- BACK TO LOGIN", new Color(0.28f, 0.22f, 0.26f), () =>
            {
                _charSelectGroup.SetActive(false);
                _credentialsGroup.SetActive(true);
            });
            SetRect(backBtn.GetComponent<RectTransform>(), new Vector2(0.25f, 1f), new Vector2(0.75f, 1f), new Vector2(0f, -342f), new Vector2(0f, -298f));
            _charSelectGroup.SetActive(false);

            _loginStatusText = CreateText(card.transform, "", 14, FontStyle.Normal, TextAnchor.MiddleCenter, new Color(0.95f, 0.85f, 0.55f));
            _loginStatusText.supportRichText = true;
            SetRect(_loginStatusText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(28f, 10f), new Vector2(-28f, -352f));

            var buildVer = TacSimBuildInfo.LoadCurrent();
            var buildLabel = CreateText(_loginPanel.transform, $"Client Build: {buildVer.ShortDisplayLabel}", 12, FontStyle.Normal, TextAnchor.LowerLeft, new Color(0.52f, 0.68f, 0.80f));
            SetRect(buildLabel.rectTransform, new Vector2(0f, 0f), new Vector2(0.45f, 0f), new Vector2(16f, 12f), new Vector2(0f, 34f));

            _loginUpdateBanner = CreatePanel(_loginPanel.transform, "ClientUpdateBanner", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-350f, -278f), new Vector2(350f, -226f), new Color(0.06f, 0.22f, 0.16f, 0.98f));
            _loginUpdateText = CreateText(_loginUpdateBanner.transform, "Update available", 13, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.75f, 1f, 0.86f));
            _loginUpdateText.resizeTextForBestFit = true;
            _loginUpdateText.resizeTextMinSize = 10;
            _loginUpdateText.resizeTextMaxSize = 13;
            SetRect(_loginUpdateText.rectTransform, Vector2.zero, Vector2.one, new Vector2(14f, 4f), new Vector2(-216f, -4f));

            _loginUpdateNowBtn = CreateButton(_loginUpdateBanner.transform, "UPDATE NOW", new Color(0.14f, 0.58f, 0.38f), () => OnClientUpdateInstallRequested?.Invoke());
            _loginUpdateNowBtn.name = "LoginUpdateNowButton";
            SetRect(_loginUpdateNowBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-208f, 8f), new Vector2(-92f, -8f));

            var dismissUpdateBtn = CreateButton(_loginUpdateBanner.transform, "LATER", new Color(0.24f, 0.28f, 0.34f), () => _loginUpdateBanner.SetActive(false));
            SetRect(dismissUpdateBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-84f, 8f), new Vector2(-10f, -8f));
            _loginUpdateBanner.SetActive(false);
        }

        public void ShowClientUpdateAvailable(ClientUpdateCheckResult result)
        {
            if (result == null || !result.HasUpdateAvailable)
                return;
            string summary = result.FormatSummary();
            if (_loginUpdateText != null)
                _loginUpdateText.text = summary;
            if (_loginUpdateBanner != null)
                _loginUpdateBanner.SetActive(true);
            if (_topUpdateBtn != null)
            {
                _topUpdateBtn.gameObject.SetActive(true);
                if (_topUpdateBtnLabel != null) _topUpdateBtnLabel.text = "UPDATE!";
                if (_locationText != null)
                    SetRect(_locationText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(18f, 0f), new Vector2(-834f, 0f));
            }
        }

        public void SetClientUpdateProgress(float progress01, string statusMessage, bool inProgress)
        {
            string msg = statusMessage ?? string.Empty;
            if (_loginUpdateText != null && !string.IsNullOrEmpty(msg))
                _loginUpdateText.text = msg;
            if (_loginUpdateNowBtn != null)
                _loginUpdateNowBtn.interactable = !inProgress;
            if (_topUpdateBtn != null)
                _topUpdateBtn.interactable = !inProgress;
            if (_topUpdateBtnLabel != null && inProgress)
                _topUpdateBtnLabel.text = $"{Mathf.RoundToInt(Mathf.Clamp01(progress01) * 100f)}%";
            if (_hudUpdateProgressBanner != null && _hudUpdateProgressText != null)
            {
                bool showInHud = (_loginPanel == null || !_loginPanel.activeSelf) && !string.IsNullOrEmpty(msg);
                _hudUpdateProgressBanner.SetActive(showInHud);
                _hudUpdateProgressText.text = msg;
            }
        }

        private void SubmitAuth(bool isRegister)
        {
            string url = _urlInput != null ? _urlInput.text.Trim() : "https://dev1.conclav.io";
            string acct = _accountInput != null ? _accountInput.text.Trim() : "";
            string pass = _passwordInput != null ? _passwordInput.text : "";
            string cname = _charNameInput != null ? _charNameInput.text.Trim() : "";

            // Immediately scrub plaintext password from the uGUI input widget (`U-H12`).
            if (_passwordInput != null)
                _passwordInput.text = string.Empty;

            if (Application.isPlaying)
            {
                PlayerPrefs.SetString(PrefLastUrl, MushAuthClient.SanitizeUrlForDisplayOrStorage(url));
                PlayerPrefs.SetString(PrefLastAccount, acct);
                if (!string.IsNullOrEmpty(cname))
                    PlayerPrefs.SetString(PrefLastCharacter, cname);
                PlayerPrefs.SetInt(PrefLastAvatar, (int)_selectedAvatar);
                PlayerPrefs.Save();
            }

            OnAuthSubmitted?.Invoke(url, acct, pass, cname, isRegister, _selectedAvatar);
        }

        public void ShowCharacterPicker(MushAuthSession session)
        {
            if (_credentialsGroup == null || _charSelectGroup == null) return;
            _credentialsGroup.SetActive(false);
            _charSelectGroup.SetActive(true);

            for (int i = _charSelectListRoot.childCount - 1; i >= 0; i--)
                DestroySafe(_charSelectListRoot.GetChild(i).gameObject);

            foreach (var slot in session.Characters)
            {
                var captured = slot;
                var btn = CreateButton(_charSelectListRoot, $"ENTER WORLD AS  {captured.Name.ToUpperInvariant()}  (#{captured.Key})", new Color(0.14f, 0.46f, 0.42f), () =>
                {
                    ResetSessionState();
                    OnCharacterSelected?.Invoke(session, captured, _selectedAvatar);
                });
                btn.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 46f);
            }

            SetLoginStatus($"Authenticated as <b>{MushProtocol.EscapeUnityRichText(session.Account)}</b> ({session.Characters.Count} characters available).");
        }

        internal PlayerAvatarPreset LoginAvatarPick => _selectedAvatar;

        internal void SelectAvatar(PlayerAvatarPreset preset)
        {
            _selectedAvatar = preset;
            for (int i = 0; i < _avatarButtons.Count; i++)
            {
                _avatarButtons[i].color = (i == (int)preset)
                    ? new Color(0.22f, 0.65f, 0.88f, 1f)
                    : new Color(0.14f, 0.22f, 0.30f, 0.92f);
            }
        }

        private static void ConfigureTopStripButtonLabel(Button btn)
        {
            if (btn == null) return;
            var lbl = btn.GetComponentInChildren<Text>();
            if (lbl == null) return;
            lbl.resizeTextForBestFit = true;
            lbl.resizeTextMinSize = 10;
            lbl.resizeTextMaxSize = 13;
        }

        public void PrefillChatInput(string prefixText)
        {
            if (_chatInput == null) return;
            string value = prefixText ?? string.Empty;
            if (value.Length == 1 && (value[0] == '+' || value[0] == '/' || value[0] == '@'))
            {
                _chatFocusArmedFrame = Time.frameCount;
                _chatFocusArmedPrefix = value;
            }
            else
            {
                _chatFocusArmedPrefix = null;
            }
            _chatInput.SetTextWithoutNotify(value);
            _chatInput.Select();
            _chatInput.ActivateInputField();
            MoveChatCaretToEnd();
            // Unity's InputField defers ActivateInputFieldInternal() -> SelectAll() to LateUpdate on the next frame;
            // re-apply MoveChatCaretToEnd() in LateUpdate for 2 frames so typing appends instead of overwriting "say ".
            _pendingChatCaretToEndFrames = 2;
            HandleInputComposingEdited(value, isNpcSayBox: false);
        }

        private static readonly HashSet<string> NpcAddressStopwords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "the", "a", "an", "of", "and", "dr", "mr", "ms", "mrs", "miss", "sir", "lady", "lord",
            "capt", "captain", "chief", "officer", "clerk", "steward", "pilot", "doctor", "master",
            "old", "young", "other"
        };

        private static string PrimaryObjectName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            int semi = raw.IndexOf(';');
            return (semi >= 0 ? raw.Substring(0, semi) : raw).Trim();
        }

        private static string TryExtractQuotedNickname(string primaryName)
        {
            if (string.IsNullOrEmpty(primaryName)) return string.Empty;
            for (int i = 0; i < primaryName.Length; i++)
            {
                char q = primaryName[i];
                if (q != '"' && q != '\'') continue;
                int close = primaryName.IndexOf(q, i + 1);
                if (close > i + 1)
                {
                    string nick = primaryName.Substring(i + 1, close - i - 1).Trim();
                    if (nick.Length >= 2 && nick.IndexOf(' ') < 0 && !NpcAddressStopwords.Contains(nick))
                        return nick;
                }
            }
            return string.Empty;
        }

        private static List<string> ExtractDistinctiveNameTokens(string primaryName)
        {
            var tokens = new List<string>();
            if (string.IsNullOrWhiteSpace(primaryName)) return tokens;
            string nick = TryExtractQuotedNickname(primaryName);
            if (!string.IsNullOrEmpty(nick)) tokens.Add(nick);

            string[] parts = primaryName.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string clean = parts[i].Trim('"', '\'', ',', '.', ':', ';', '(', ')');
                if (clean.Length >= 2 && !NpcAddressStopwords.Contains(clean))
                {
                    tokens.Add(clean);
                    if (clean.IndexOf('-') >= 0)
                    {
                        foreach (string seg in clean.Split('-'))
                        {
                            if (seg.Length >= 3 && !NpcAddressStopwords.Contains(seg))
                                tokens.Add(seg);
                        }
                    }
                }
            }
            return tokens;
        }

        /// <summary>
        /// Wave 213: Resolves the shortest unambiguous address token for an NPC in the current room
        /// (quoted nickname &gt; unique first name &gt; full primary name), mirroring server direct-address rules.
        /// </summary>
        public static string ResolveUnambiguousNpcAddressName(string targetName, IReadOnlyList<string> roomActorNames)
        {
            string primary = PrimaryObjectName(targetName);
            if (string.IsNullOrEmpty(primary)) return string.Empty;

            var otherTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (roomActorNames != null)
            {
                for (int i = 0; i < roomActorNames.Count; i++)
                {
                    string otherPrimary = PrimaryObjectName(roomActorNames[i]);
                    if (string.IsNullOrEmpty(otherPrimary) || string.Equals(otherPrimary, primary, StringComparison.OrdinalIgnoreCase))
                        continue;
                    otherTokens.Add(otherPrimary);
                    foreach (string tok in ExtractDistinctiveNameTokens(otherPrimary))
                        otherTokens.Add(tok);
                }
            }

            string nick = TryExtractQuotedNickname(primary);
            if (!string.IsNullOrEmpty(nick) && !otherTokens.Contains(nick))
                return nick;

            string[] words = primary.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length >= 2)
            {
                string first = words[0].Trim('"', '\'', ',', '.', ':', ';', '(', ')');
                if (first.Length >= 2 && !NpcAddressStopwords.Contains(first) && !otherTokens.Contains(first))
                    return first;
            }
            return primary;
        }

        /// <summary>
        /// Wave 213: Builds or cleanly swaps a `say &lt;Npc&gt;, ...` chat line without losing already-typed speech.
        /// </summary>
        public static string ApplyNpcAddressPrefill(string currentInput, string targetName, IReadOnlyList<string> roomActorNames)
        {
            string addr = ResolveUnambiguousNpcAddressName(targetName, roomActorNames);
            if (string.IsNullOrEmpty(addr)) return "say ";
            string prefix = $"say {addr}, ";
            string raw = currentInput ?? string.Empty;
            string trimmed = raw.TrimStart();
            if (string.IsNullOrWhiteSpace(trimmed))
                return prefix;

            if (trimmed.StartsWith("say ", StringComparison.OrdinalIgnoreCase))
            {
                string afterSay = trimmed.Substring(4).TrimStart();
                if (string.IsNullOrEmpty(afterSay))
                    return prefix;
                int sep = afterSay.IndexOfAny(new[] { ',', ':' });
                if (sep > 0 && sep <= 64 && afterSay.Substring(0, sep).IndexOf('"') < 0)
                {
                    string remainder = afterSay.Substring(sep + 1).TrimStart();
                    return string.IsNullOrEmpty(remainder) ? prefix : $"{prefix}{remainder}";
                }
                return $"{prefix}{afterSay}";
            }

            if (trimmed.StartsWith("+", StringComparison.Ordinal) ||
                trimmed.StartsWith("@", StringComparison.Ordinal) ||
                trimmed.StartsWith("/", StringComparison.Ordinal) ||
                trimmed.StartsWith(":", StringComparison.Ordinal) ||
                trimmed.StartsWith("page ", StringComparison.OrdinalIgnoreCase))
                return prefix;

            return $"{prefix}{trimmed}";
        }

        public void SetRoomNpcAddressTargets(IReadOnlyList<string> npcNames, IReadOnlyList<string> allRoomActorNames = null)
        {
            _roomNpcNames.Clear();
            _roomAllActorNames.Clear();
            if (npcNames != null)
            {
                for (int i = 0; i < npcNames.Count; i++)
                {
                    string n = PrimaryObjectName(npcNames[i]);
                    if (!string.IsNullOrEmpty(n) && !_roomNpcNames.Contains(n))
                        _roomNpcNames.Add(n);
                }
            }
            if (allRoomActorNames != null && allRoomActorNames.Count > 0)
            {
                for (int i = 0; i < allRoomActorNames.Count; i++)
                {
                    string n = PrimaryObjectName(allRoomActorNames[i]);
                    if (!string.IsNullOrEmpty(n))
                        _roomAllActorNames.Add(n);
                }
            }
            else
            {
                _roomAllActorNames.AddRange(_roomNpcNames);
            }
            _thinkingNpcNames.RemoveWhere(name => !_roomNpcNames.Exists(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)));
            RefreshRoomNpcAddressBarVisuals();
        }

        public void SetRoomNpcThinking(string npcName, bool thinking)
        {
            string clean = PrimaryObjectName(npcName);
            if (string.IsNullOrEmpty(clean)) return;
            bool changed = thinking ? _thinkingNpcNames.Add(clean) : _thinkingNpcNames.Remove(clean);
            if (changed)
                RefreshRoomNpcAddressBarVisuals();
        }

        public void PrefillAddressToNpc(string npcName)
        {
            string current = _chatInput != null ? _chatInput.text : string.Empty;
            string next = ApplyNpcAddressPrefill(current, npcName, _roomAllActorNames.Count > 0 ? _roomAllActorNames : _roomNpcNames);
            PrefillChatInput(next);
        }

        private void HandleRoomNpcQuickChipClicked(int slotIdx)
        {
            if (slotIdx < 0 || slotIdx >= _roomNpcNames.Count) return;
            PrefillAddressToNpc(_roomNpcNames[slotIdx]);
        }

        private void RefreshRoomNpcAddressBarVisuals()
        {
            if (_roomNpcAddressRow == null) return;
            int visibleCount = Math.Min(MaxRoomNpcQuickChips, _roomNpcNames.Count);
            bool show = visibleCount > 0;
            _roomNpcAddressRow.SetActive(show);
            IReadOnlyList<string> roomPool = _roomAllActorNames.Count > 0 ? _roomAllActorNames : _roomNpcNames;
            for (int i = 0; i < _roomNpcChipButtons.Count; i++)
            {
                bool active = i < visibleCount;
                _roomNpcChipButtons[i].gameObject.SetActive(active);
                if (!active) continue;
                string fullName = _roomNpcNames[i];
                string shortAddr = ResolveUnambiguousNpcAddressName(fullName, roomPool);
                bool thinking = _thinkingNpcNames.Contains(fullName) || _thinkingNpcNames.Contains(shortAddr);
                if (i < _roomNpcChipLabels.Count && _roomNpcChipLabels[i] != null)
                {
                    _roomNpcChipLabels[i].text = thinking ? $"{shortAddr}…" : shortAddr;
                    _roomNpcChipLabels[i].color = thinking ? new Color(1f, 0.88f, 0.48f) : new Color(0.84f, 0.96f, 1f);
                }
                if (i < _roomNpcChipImages.Count && _roomNpcChipImages[i] != null)
                {
                    _roomNpcChipImages[i].color = thinking
                        ? new Color(0.36f, 0.25f, 0.08f, 0.96f)
                        : new Color(0.11f, 0.28f, 0.38f, 0.95f);
                }
            }
            RefreshCommsBottomBarLayout();
            RefreshModalOfferRow();
        }

        public void ClearChatOffers(bool clearKnownActors = false)
        {
            _activeChatOffers.Clear();
            _hasPendingBoardOffer = false;
            _pendingBoardOffer = default;
            if (clearKnownActors)
                _knownOfferActorNames.Clear();
            RefreshChatOfferBarVisuals();
        }

        public int ActiveChatOfferCount => _activeChatOffers.Count;

        /// <summary>
        /// Folds one event into the offer chips. An NPC's speech (`signedOnly`) gives a chip only for a signed
        /// offer; a system line gives one only for the commands in `serverOffers`.
        /// </summary>
        public void ObserveChatOfferLine(
            string plainLine,
            string speakerName = null,
            bool signedOnly = false,
            IReadOnlyList<string> serverOffers = null)
        {
            if (string.IsNullOrWhiteSpace(plainLine)) return;

            string[] subLines = plainLine.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            bool changed = false;
            for (int i = 0; i < subLines.Length; i++)
            {
                string line = subLines[i].Trim();
                if (string.IsNullOrEmpty(line)) continue;

                // Remember crew/NPC name headers like "Tomas Lindholm (#802): unit operator; ..."
                Match hdr = OfferActorHeaderRegex.Match(line);
                if (hdr.Success)
                {
                    string actorName = PrimaryObjectName(hdr.Groups[1].Value);
                    string actorId = "#" + hdr.Groups[2].Value;
                    if (!string.IsNullOrEmpty(actorName))
                        _knownOfferActorNames[actorId] = actorName;
                }

                // Keep/re-surface pending passage/crew board button if sent before contract activation
                if (!signedOnly && _hasPendingBoardOffer)
                {
                    if (line.IndexOf("must be booked and its fare reserved before boarding", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        UpsertChatOffer(_pendingBoardOffer);
                        changed = true;
                        continue;
                    }
                    if (line.IndexOf("contract #", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        line.IndexOf("is active", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        var readyChip = _pendingBoardOffer;
                        if (readyChip.Label.IndexOf("(Ready)", StringComparison.OrdinalIgnoreCase) < 0)
                            readyChip.Label += " (Ready)";
                        _pendingBoardOffer = readyChip;
                        UpsertChatOffer(readyChip);
                        changed = true;
                        continue;
                    }
                    if (line.IndexOf("comes aboard", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        line.IndexOf("steps aboard", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        line.IndexOf("welcome aboard", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        line.IndexOf("boards the ", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        line.IndexOf("is aboard", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        _activeChatOffers.RemoveAll(o => string.Equals(o.Key, _pendingBoardOffer.Key, StringComparison.OrdinalIgnoreCase));
                        _hasPendingBoardOffer = false;
                        _pendingBoardOffer = default;
                        changed = true;
                        continue;
                    }
                }
            }

            IReadOnlyList<string> readable = signedOnly ? subLines : (serverOffers ?? Array.Empty<string>());
            for (int i = 0; i < readable.Count; i++)
            {
                string line = readable[i].Trim();

                // 1. Passage quote with exact signed token: +passage/accept #801=30000.1796226491.<hash>
                Match passTok = OfferPassageTokenRegex.Match(line);
                if (passTok.Success)
                {
                    string npcId = "#" + passTok.Groups[1].Value;
                    string fareRaw = passTok.Groups[2].Value;
                    string untilRaw = passTok.Groups[3].Value;
                    string hashRaw = passTok.Groups[4].Value;
                    RememberOfferActor(npcId, speakerName);
                    string who = FormatOfferActorShortName(npcId, speakerName);
                    string fareLabel = long.TryParse(fareRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long minor)
                        ? $"{(minor / 100m).ToString("0.00", CultureInfo.InvariantCulture)}cr"
                        : string.Empty;
                    string lbl = !string.IsNullOrEmpty(fareLabel)
                        ? $"Accept Passage ({fareLabel} · {who})"
                        : $"Accept Passage ({who})";
                    UpsertChatOffer(new ChatOfferChip
                    {
                        Key = $"passage:{npcId}",
                        TargetNpcId = npcId,
                        Label = lbl,
                        Command = $"+passage/accept {npcId}={fareRaw}.{untilRaw}.{hashRaw}",
                        IsSecondary = false,
                        HasSignedToken = true
                    });
                    changed = true;
                    continue;
                }

                // 2. Short passage accept hint (only when no full-token offer is already active for this NPC; B-29: sys lines only)
                Match passShort = !signedOnly ? OfferPassageShortRegex.Match(line) : Match.Empty;
                if (passShort.Success)
                {
                    string npcId = "#" + passShort.Groups[1].Value;
                    RememberOfferActor(npcId, speakerName);
                    string key = $"passage:{npcId}";
                    int existingIdx = _activeChatOffers.FindIndex(o => string.Equals(o.Key, key, StringComparison.OrdinalIgnoreCase));
                    if (existingIdx < 0 || !_activeChatOffers[existingIdx].HasSignedToken)
                    {
                        string who = FormatOfferActorShortName(npcId, speakerName);
                        UpsertChatOffer(new ChatOfferChip
                        {
                            Key = key,
                            TargetNpcId = npcId,
                            Label = $"Accept Passage ({who})",
                            Command = $"+passage/accept {npcId}",
                            IsSecondary = false,
                            HasSignedToken = false
                        });
                        changed = true;
                    }
                    continue;
                }

                // 3. Passage boarding invite: +passage/board #801 (B-29: sys lines only)
                Match passBoard = !signedOnly ? OfferPassageBoardRegex.Match(line) : Match.Empty;
                if (passBoard.Success)
                {
                    string npcId = "#" + passBoard.Groups[1].Value;
                    RememberOfferActor(npcId, speakerName);
                    string who = FormatOfferActorShortName(npcId, speakerName);
                    var boardChip = new ChatOfferChip
                    {
                        Key = $"passage:{npcId}",
                        TargetNpcId = npcId,
                        Label = $"Invite {who} Aboard",
                        Command = $"+passage/board {npcId}",
                        IsSecondary = false,
                        HasSignedToken = false
                    };
                    UpsertChatOffer(boardChip);
                    _pendingBoardOffer = boardChip;
                    _hasPendingBoardOffer = true;
                    changed = true;
                    continue;
                }

                // 4. Crew hire from +sortie/crew: +sortie/hire #802[=<64-hex>]
                Match crewHire = OfferCrewHireRegex.Match(line);
                if (crewHire.Success)
                {
                    string npcId = "#" + crewHire.Groups[1].Value;
                    string hash = crewHire.Groups[2].Success ? crewHire.Groups[2].Value : string.Empty;
                    if (signedOnly && string.IsNullOrEmpty(hash)) continue;
                    string who = FormatOfferActorShortName(npcId, speakerName);
                    UpsertChatOffer(new ChatOfferChip
                    {
                        Key = $"crew:{npcId}",
                        TargetNpcId = npcId,
                        Label = $"Hire Crew ({who})",
                        Command = string.IsNullOrEmpty(hash) ? $"+sortie/hire {npcId}" : $"+sortie/hire {npcId}={hash}",
                        IsSecondary = false,
                        HasSignedToken = !string.IsNullOrEmpty(hash)
                    });
                    changed = true;
                    continue;
                }

                // 5. Crew boarding invite: +sortie/board #802 (B-29: sys lines only)
                Match crewBoard = !signedOnly ? OfferCrewBoardRegex.Match(line) : Match.Empty;
                if (crewBoard.Success)
                {
                    string npcId = "#" + crewBoard.Groups[1].Value;
                    string who = FormatOfferActorShortName(npcId, speakerName);
                    var crewBoardChip = new ChatOfferChip
                    {
                        Key = $"crew:{npcId}",
                        TargetNpcId = npcId,
                        Label = $"Board Crew ({who})",
                        Command = $"+sortie/board {npcId}",
                        IsSecondary = false,
                        HasSignedToken = false
                    };
                    UpsertChatOffer(crewBoardChip);
                    _pendingBoardOffer = crewBoardChip;
                    _hasPendingBoardOffer = true;
                    changed = true;
                    continue;
                }

                // 6. Quest accept / decline offers in chat
                Match qAccept = OfferQuestAcceptRegex.Match(line);
                if (qAccept.Success)
                {
                    string npcId = "#" + qAccept.Groups[1].Value;
                    RememberOfferActor(npcId, speakerName);
                    string who = FormatOfferActorShortName(npcId, speakerName);
                    UpsertChatOffer(new ChatOfferChip
                    {
                        Key = $"quest_accept:{npcId}",
                        TargetNpcId = npcId,
                        Label = $"Accept Quest ({who})",
                        Command = $"+quest/accept {npcId}={qAccept.Groups[2].Value}.{qAccept.Groups[3].Value}",
                        IsSecondary = false,
                        HasSignedToken = true
                    });
                    changed = true;
                    continue;
                }

                Match qDecline = OfferQuestDeclineRegex.Match(line);
                if (qDecline.Success)
                {
                    string npcId = "#" + qDecline.Groups[1].Value;
                    RememberOfferActor(npcId, speakerName);
                    string who = FormatOfferActorShortName(npcId, speakerName);
                    UpsertChatOffer(new ChatOfferChip
                    {
                        Key = $"quest_decline:{npcId}",
                        TargetNpcId = npcId,
                        Label = $"Decline ({who})",
                        Command = $"+quest/decline {npcId}={qDecline.Groups[2].Value}.{qDecline.Groups[3].Value}",
                        IsSecondary = true,
                        HasSignedToken = true
                    });
                    changed = true;
                    continue;
                }

                // 7. Survey / Core / Market explicit accept commands (B-29: the server's own marked offers only, never speech)
                if (signedOnly) continue;
                Match surveyAcc = OfferSurveyAcceptRegex.Match(line);
                if (surveyAcc.Success)
                {
                    string sid = surveyAcc.Groups[1].Value;
                    UpsertChatOffer(new ChatOfferChip
                    {
                        Key = $"survey:{sid}",
                        TargetNpcId = sid,
                        // The server states the terms and files nothing until the player adds `go`.
                        Label = $"Review Survey {sid}",
                        Command = $"+survey/accept {sid}",
                        IsSecondary = false,
                        HasSignedToken = false
                    });
                    changed = true;
                    continue;
                }

                Match coreAcc = OfferCoreAcceptRegex.Match(line);
                if (coreAcc.Success)
                {
                    string cid = "#" + coreAcc.Groups[1].Value;
                    UpsertChatOffer(new ChatOfferChip
                    {
                        Key = $"core:{cid}",
                        TargetNpcId = cid,
                        // The server states the price and takes nothing until the player adds `=go`.
                        Label = $"Review Core {cid}",
                        Command = $"+core/accept {cid}",
                        IsSecondary = false,
                        HasSignedToken = false
                    });
                    changed = true;
                    continue;
                }

                Match mktAcc = OfferMarketAcceptRegex.Match(line);
                if (mktAcc.Success)
                {
                    string qid = mktAcc.Groups[1].Value;
                    Match total = OfferQuoteTotalRegex.Match(plainLine);
                    UpsertChatOffer(new ChatOfferChip
                    {
                        Key = $"market:{qid}",
                        TargetNpcId = qid,
                        Label = total.Success ? $"Accept Quote #{qid} ({total.Groups["total"].Value})" : $"Accept Quote #{qid}",
                        Command = $"+market/accept {qid}",
                        IsSecondary = false,
                        HasSignedToken = false
                    });
                    changed = true;
                }
            }

            if (changed)
                RefreshChatOfferBarVisuals();
        }

        private void RememberOfferActor(string npcId, string speakerName)
        {
            string clean = PrimaryObjectName(speakerName);
            if (!string.IsNullOrEmpty(npcId) && !string.IsNullOrEmpty(clean))
                _knownOfferActorNames[npcId] = clean;
        }

        private string FormatOfferActorShortName(string npcId, string speakerName)
        {
            string full = PrimaryObjectName(speakerName);
            if (string.IsNullOrEmpty(full) && !string.IsNullOrEmpty(npcId))
                _knownOfferActorNames.TryGetValue(npcId, out full);
            if (string.IsNullOrEmpty(full))
                return npcId;
            IReadOnlyList<string> roomPool = _roomAllActorNames.Count > 0 ? _roomAllActorNames : _roomNpcNames;
            return roomPool.Count > 0
                ? ResolveUnambiguousNpcAddressName(full, roomPool)
                : ResolveUnambiguousNpcAddressName(full, new[] { full });
        }

        /// <summary>
        /// Adds or replaces a chip. On a full bar the oldest one goes, but a review chip never pushes out an offer
        /// the server signed: that one runs out, and the player cannot ask for it again.
        /// </summary>
        private void UpsertChatOffer(ChatOfferChip chip)
        {
            int idx = _activeChatOffers.FindIndex(o => string.Equals(o.Key, chip.Key, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                _activeChatOffers[idx] = chip;
            }
            else
            {
                if (_activeChatOffers.Count >= MaxChatOfferChips)
                {
                    bool review = chip.Key.StartsWith("survey:", StringComparison.Ordinal) || chip.Key.StartsWith("core:", StringComparison.Ordinal);
                    int goes = review ? _activeChatOffers.FindIndex(o => !o.HasSignedToken) : 0;
                    if (goes < 0) return;
                    _activeChatOffers.RemoveAt(goes);
                }
                _activeChatOffers.Add(chip);
            }
        }

        /// <summary>
        /// Puts the chip's command in the input line and sends nothing. The line that was there goes to the
        /// history, so Up brings it back.
        /// </summary>
        private void HandleChatOfferClicked(int slotIdx)
        {
            if (slotIdx < 0 || slotIdx >= _activeChatOffers.Count || _chatInput == null) return;
            FillChatInput(_activeChatOffers[slotIdx].Command);
        }

        /// <summary>Puts a command in the input line and sends nothing (Q-53-6). What was typed there goes to the history.</summary>
        private void FillChatInput(string command)
        {
            if (_chatInput == null) return;
            string typed = _chatInput.text.Trim();
            if (!string.Equals(typed, command, StringComparison.Ordinal))
                RecordCommandHistory(typed);
            // The cinematic view hides the input line, but not the offers in an open talk window.
            if (_isCinematicHudActive) DisplayOptions?.ToggleCinematicHudMode();
            PrefillChatInput(command);
        }

        /// <summary>A chip leaves the bar when its own command is sent.</summary>
        public void ChatOfferSent(string line)
        {
            int sentIdx = _activeChatOffers.FindIndex(o => string.Equals(o.Command, line?.Trim(), StringComparison.Ordinal));
            if (sentIdx < 0) return;
            var chosen = _activeChatOffers[sentIdx];
            if (!string.IsNullOrEmpty(chosen.Command) &&
                (chosen.Command.StartsWith("+passage/board", StringComparison.OrdinalIgnoreCase) ||
                 chosen.Command.StartsWith("+sortie/board", StringComparison.OrdinalIgnoreCase)))
            {
                _pendingBoardOffer = chosen;
                _hasPendingBoardOffer = true;
            }
            if (chosen.Key.StartsWith("quest_", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(chosen.TargetNpcId))
            {
                _activeChatOffers.RemoveAll(o =>
                    o.Key.StartsWith("quest_", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(o.TargetNpcId, chosen.TargetNpcId, StringComparison.OrdinalIgnoreCase));
            }
            else
            {
                _activeChatOffers.RemoveAt(sentIdx);
            }
            RefreshChatOfferBarVisuals();
        }

        private void HandleModalOfferClicked(int modalSlotIdx)
        {
            if (modalSlotIdx < 0 || modalSlotIdx >= _modalOfferSlotIndices.Count) return;
            HandleChatOfferClicked(_modalOfferSlotIndices[modalSlotIdx]);
        }

        public bool TriggerModalOfferButtonForTests(int modalSlotIdx = 0)
        {
            if (modalSlotIdx < 0 || modalSlotIdx >= _modalOfferSlotIndices.Count) return false;
            HandleModalOfferClicked(modalSlotIdx);
            return true;
        }

        private bool ChatOfferMatchesActiveNpc(ChatOfferChip offer, string activeNpcName)
        {
            if (string.IsNullOrWhiteSpace(activeNpcName)) return false;
            string cleanNpc = PrimaryObjectName(activeNpcName);
            if (!string.IsNullOrEmpty(offer.TargetNpcId) &&
                _knownOfferActorNames.TryGetValue(offer.TargetNpcId, out string knownName) &&
                NpcNamesMatch(knownName, cleanNpc))
            {
                return true;
            }
            if (!string.IsNullOrEmpty(offer.Label))
            {
                if (offer.Label.IndexOf(cleanNpc, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
                int sp = cleanNpc.IndexOf(' ');
                string firstName = sp > 0 ? cleanNpc.Substring(0, sp) : cleanNpc;
                if (firstName.Length >= 2 && offer.Label.IndexOf(firstName, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private void RefreshModalOfferRow()
        {
            VisibleModalOfferCount = 0;
            _modalOfferSlotIndices.Clear();
            if (_modalOfferRow == null) return;
            bool modalOpenForNpc = _modalPanel != null && _modalPanel.activeSelf && !string.IsNullOrWhiteSpace(_activeNpcTargetName);
            if (modalOpenForNpc)
            {
                for (int i = 0; i < _activeChatOffers.Count && _modalOfferSlotIndices.Count < _modalOfferButtons.Count; i++)
                {
                    if (ChatOfferMatchesActiveNpc(_activeChatOffers[i], _activeNpcTargetName))
                        _modalOfferSlotIndices.Add(i);
                }
            }
            VisibleModalOfferCount = _modalOfferSlotIndices.Count;
            bool show = VisibleModalOfferCount > 0;
            _modalOfferRow.SetActive(show);
            for (int i = 0; i < _modalOfferButtons.Count; i++)
            {
                bool active = i < VisibleModalOfferCount;
                _modalOfferButtons[i].gameObject.SetActive(active);
                if (!active) continue;
                var offer = _activeChatOffers[_modalOfferSlotIndices[i]];
                if (i < _modalOfferLabels.Count && _modalOfferLabels[i] != null)
                {
                    _modalOfferLabels[i].text = offer.Label;
                    _modalOfferLabels[i].color = offer.IsSecondary
                        ? new Color(0.84f, 0.88f, 0.92f)
                        : new Color(0.92f, 1f, 0.94f);
                }
                if (i < _modalOfferImages.Count && _modalOfferImages[i] != null)
                {
                    _modalOfferImages[i].color = offer.IsSecondary
                        ? new Color(0.20f, 0.24f, 0.30f, 0.95f)
                        : new Color(0.10f, 0.44f, 0.30f, 0.98f);
                }
            }
            if (_modalViewportRect != null)
                _modalViewportRect.anchorMin = new Vector2(0f, show ? 0.365f : 0.28f);
        }

        private void RefreshChatOfferBarVisuals()
        {
            if (_chatOfferRow == null) return;
            int visibleCount = Math.Min(MaxChatOfferChips, _activeChatOffers.Count);
            bool show = visibleCount > 0;
            _chatOfferRow.SetActive(show);
            for (int i = 0; i < _chatOfferButtons.Count; i++)
            {
                bool active = i < visibleCount;
                _chatOfferButtons[i].gameObject.SetActive(active);
                if (!active) continue;
                var offer = _activeChatOffers[i];
                if (i < _chatOfferLabels.Count && _chatOfferLabels[i] != null)
                {
                    _chatOfferLabels[i].text = offer.Label;
                    _chatOfferLabels[i].color = offer.IsSecondary
                        ? new Color(0.84f, 0.88f, 0.92f)
                        : new Color(0.92f, 1f, 0.94f);
                }
                if (i < _chatOfferImages.Count && _chatOfferImages[i] != null)
                {
                    _chatOfferImages[i].color = offer.IsSecondary
                        ? new Color(0.20f, 0.24f, 0.30f, 0.95f)
                        : new Color(0.10f, 0.44f, 0.30f, 0.98f);
                }
            }
            RefreshCommsBottomBarLayout();
            RefreshModalOfferRow();
        }

        private void RefreshCommsBottomBarLayout()
        {
            bool showNpc = _roomNpcAddressRow != null && _roomNpcAddressRow.activeSelf;
            bool showOffer = _chatOfferRow != null && _chatOfferRow.activeSelf;
            if (_chatOfferRowRect != null)
            {
                float offerBottom = showNpc ? 82f : 62f;
                _chatOfferRowRect.offsetMin = new Vector2(10f, offerBottom);
                _chatOfferRowRect.offsetMax = new Vector2(-10f, offerBottom + 24f);
            }
            if (_commsViewportRect != null)
            {
                Vector2 offMin = _commsViewportRect.offsetMin;
                offMin.y = showOffer ? (showNpc ? 110f : 90f) : (showNpc ? 84f : 64f);
                _commsViewportRect.offsetMin = offMin;
            }
        }

        private void MoveChatCaretToEnd()
        {
            if (_chatInput == null) return;
            int len = _chatInput.text != null ? _chatInput.text.Length : 0;
            _chatInput.caretPosition = len;
            _chatInput.selectionAnchorPosition = len;
            _chatInput.selectionFocusPosition = len;
        }

        private void LateUpdate()
        {
            if (_pendingChatCaretToEndFrames > 0)
            {
                _pendingChatCaretToEndFrames--;
                if (_chatInput != null && _chatInput.isFocused)
                    MoveChatCaretToEnd();
            }
        }

        private void HandleChatInputValueChanged(string val)
        {
            if (!string.IsNullOrEmpty(_chatFocusArmedPrefix) && _chatFocusArmedPrefix.Length == 1)
            {
                if (Time.frameCount <= _chatFocusArmedFrame + 1 &&
                    string.Equals(val, _chatFocusArmedPrefix + _chatFocusArmedPrefix, StringComparison.Ordinal))
                {
                    string single = _chatFocusArmedPrefix;
                    _chatFocusArmedPrefix = null;
                    _chatInput.SetTextWithoutNotify(single);
                    MoveChatCaretToEnd();
                    HandleInputComposingEdited(single, isNpcSayBox: false);
                    return;
                }
                if (Time.frameCount > _chatFocusArmedFrame + 1 || !string.Equals(val, _chatFocusArmedPrefix, StringComparison.Ordinal))
                    _chatFocusArmedPrefix = null;
            }
            HandleInputComposingEdited(val, isNpcSayBox: false);
        }

        /// <summary>
        /// Activates the command/chat input box when the player presses `+`, `/`, `@`, or `Enter`
        /// outside of an already-focused text box. Works even while the Trade terminal is open so
        /// players can type `+market/buy ...` without clicking into the chat box.
        /// </summary>
        public bool TryHandleChatActivationInput(string typedInput, bool plusKeyDown, bool slashKeyDown, bool atKeyDown, bool enterKeyDown)
        {
            if (_chatInput == null || IsTextInputFocused)
                return false;
            if (_loginPanel != null && _loginPanel.activeSelf)
                return false;
            if (_hudRoot != null && !_hudRoot.activeSelf)
                return false;
            if (ResolveActiveMindTerminal()?.IsTerminalOpen ?? false)
                return false;
            if (CommandPalette != null && CommandPalette.IsOpen)
                return false;

            bool hasPlus = plusKeyDown || (!string.IsNullOrEmpty(typedInput) && typedInput.IndexOf('+') >= 0);
            if (hasPlus)
            {
                PrefillChatInput("+");
                return true;
            }

            bool hasSlash = slashKeyDown || (!string.IsNullOrEmpty(typedInput) && typedInput.IndexOf('/') >= 0);
            if (hasSlash)
            {
                PrefillChatInput("/");
                return true;
            }

            bool hasAt = atKeyDown || (!string.IsNullOrEmpty(typedInput) && typedInput.IndexOf('@') >= 0);
            if (hasAt)
            {
                PrefillChatInput("@");
                return true;
            }

            if (enterKeyDown && !IsModalOpen)
            {
                PrefillChatInput(_chatInput.text);
                return true;
            }

            return false;
        }

        private void UpdateSocialMailBadge(int unread)
        {
            if (_socialTopBtnLabel != null)
                _socialTopBtnLabel.text = unread > 0 ? $"MAIL({unread})" : "[O] SOC";
            if (_socialTopBtnImage != null)
                _socialTopBtnImage.color = unread > 0 ? new Color(0.72f, 0.46f, 0.14f, 1f) : Color.white;
        }

        public string QuestTopButtonLabelForTests => _logTopBtnLabel != null ? _logTopBtnLabel.text : string.Empty;
        public Color QuestTopButtonColorForTests => _logTopBtnImage != null ? _logTopBtnImage.color : Color.clear;
        public bool IsRoomQuestBannerVisible => _roomQuestBannerBtn != null && _roomQuestBannerBtn.gameObject.activeSelf;
        public string RoomQuestBannerLabelForTests => _roomQuestBannerLabel != null ? _roomQuestBannerLabel.text : string.Empty;
        public string RoomQuestBannerPrefillForTests => _chatInput != null ? _chatInput.text : string.Empty;

        public bool TriggerRoomQuestBannerForTests()
        {
            if (!IsRoomQuestBannerVisible) return false;
            HandleRoomQuestBannerClicked();
            return true;
        }

        private void HandleRoomQuestBannerClicked()
        {
            if (QuestJournal == null) return;
            if (_roomQuestBannerIsRecoverRig)
            {
                PrefillChatInput("+tv/1 recover go");
                return;
            }
            if (!string.IsNullOrEmpty(_roomQuestBannerNpcId) && QuestJournal.OpenNpcQuestDialog(_roomQuestBannerNpcId))
                return;
            if (!string.IsNullOrEmpty(_roomQuestBannerKey))
                QuestJournal.OpenQuestDialogByKey(_roomQuestBannerKey);
            else if (QuestJournal.ActiveQuestCount == 0 && QuestJournal.TryGetNextGuidedOffer(out _))
            {
                QuestJournal.SetOpen(true);
                QuestJournal.SelectQuestSubTab("completed");
            }
            else
                QuestJournal.ToggleOpen();
        }

        private void RefreshQuestTopBadgeAndRoomBanner()
        {
            if (QuestJournal == null) return;
            int activeCount = QuestJournal.ActiveQuestCount;
            bool hasRoomAction = QuestJournal.TryGetTopRoomQuestAction(
                out string sym,
                out string npcName,
                out string questTitle,
                out string npcId,
                out string questKey,
                out bool isTurnIn);
            bool hasStep6Recover = QuestJournal.HasActiveStep6RigRecovery(out var recoverQuest);

            if (hasRoomAction && isTurnIn)
            {
                _roomQuestBannerIsRecoverRig = false;
                _roomQuestBannerNpcId = npcId;
                _roomQuestBannerKey = questKey;
                if (_logTopBtnLabel != null)
                    _logTopBtnLabel.text = "[J] ?";
                if (_logTopBtnImage != null)
                    _logTopBtnImage.color = new Color(0.16f, 0.56f, 0.36f, 1f);

                if (_roomQuestBannerBtn != null)
                {
                    string titleSuffix = string.IsNullOrEmpty(questTitle) ? string.Empty : $": {questTitle}";
                    int stepNo = TacSimQuestJournal.GuidedStepNumber(questKey);
                    string stepSuffix = stepNo > 0 ? $" [Step {stepNo}/7]" : string.Empty;
                    int extraRoomQuests = Math.Max(0, QuestJournal.CountActionableRoomQuests() - 1);
                    string moreSuffix = extraRoomQuests > 0 ? $" (+{extraRoomQuests} more)" : string.Empty;
                    string who = string.IsNullOrEmpty(npcName) ? "Quest Contact" : npcName;
                    if (_roomQuestBannerLabel != null)
                        _roomQuestBannerLabel.text = $"[{sym}] {who} — TURN IN{titleSuffix}{stepSuffix}{moreSuffix}";
                    if (_roomQuestBannerBg != null)
                        _roomQuestBannerBg.color = new Color(0.12f, 0.44f, 0.28f, 0.94f);
                    _roomQuestBannerBtn.gameObject.SetActive(!_isCinematicHudActive);
                }
            }
            else if (hasStep6Recover)
            {
                _roomQuestBannerIsRecoverRig = true;
                _roomQuestBannerNpcId = string.Empty;
                _roomQuestBannerKey = recoverQuest?.Key ?? string.Empty;
                int stepNo = TacSimQuestJournal.GuidedStepNumber(_roomQuestBannerKey);
                string stepSuffix = stepNo > 0 ? $" [Step {stepNo}/7]" : string.Empty;
                if (_logTopBtnLabel != null)
                    _logTopBtnLabel.text = stepNo > 0 ? $"[J] ! {stepNo}/7" : "[J] !";
                if (_logTopBtnImage != null)
                    _logTopBtnImage.color = new Color(0.76f, 0.28f, 0.22f, 1f);
                if (_roomQuestBannerBtn != null)
                {
                    if (_roomQuestBannerLabel != null)
                        _roomQuestBannerLabel.text = $"[!] RECOVER RIG FIRST — +tv/1 recover go{stepSuffix}";
                    if (_roomQuestBannerBg != null)
                        _roomQuestBannerBg.color = new Color(0.56f, 0.20f, 0.16f, 0.94f);
                    _roomQuestBannerBtn.gameObject.SetActive(!_isCinematicHudActive);
                }
            }
            else if (hasRoomAction)
            {
                _roomQuestBannerIsRecoverRig = false;
                _roomQuestBannerNpcId = npcId;
                _roomQuestBannerKey = questKey;
                if (_logTopBtnLabel != null)
                    _logTopBtnLabel.text = "[J] !";
                if (_logTopBtnImage != null)
                    _logTopBtnImage.color = new Color(0.76f, 0.52f, 0.12f, 1f);

                if (_roomQuestBannerBtn != null)
                {
                    string titleSuffix = string.IsNullOrEmpty(questTitle) ? string.Empty : $": {questTitle}";
                    int stepNo = TacSimQuestJournal.GuidedStepNumber(questKey);
                    string stepSuffix = stepNo > 0 ? $" [Step {stepNo}/7]" : string.Empty;
                    int extraRoomQuests = Math.Max(0, QuestJournal.CountActionableRoomQuests() - 1);
                    string moreSuffix = extraRoomQuests > 0 ? $" (+{extraRoomQuests} more)" : string.Empty;
                    string who = string.IsNullOrEmpty(npcName) ? "Quest Contact" : npcName;
                    if (_roomQuestBannerLabel != null)
                        _roomQuestBannerLabel.text = $"[{sym}] {who} — OFFER{titleSuffix}{stepSuffix}{moreSuffix}";
                    if (_roomQuestBannerBg != null)
                        _roomQuestBannerBg.color = new Color(0.56f, 0.39f, 0.10f, 0.94f);
                    _roomQuestBannerBtn.gameObject.SetActive(!_isCinematicHudActive);
                }
            }
            else if (activeCount == 0 && QuestJournal.TryGetNextGuidedOffer(out var nextOffer))
            {
                _roomQuestBannerIsRecoverRig = false;
                _roomQuestBannerNpcId = string.Empty;
                _roomQuestBannerKey = string.Empty;
                if (_logTopBtnLabel != null)
                    _logTopBtnLabel.text = $"[J] ! {nextOffer.Step}/7";
                if (_logTopBtnImage != null)
                    _logTopBtnImage.color = new Color(0.66f, 0.46f, 0.12f, 1f);
                if (_roomQuestBannerBtn != null)
                {
                    if (_roomQuestBannerLabel != null)
                        _roomQuestBannerLabel.text = $"[!] NEXT STEP {nextOffer.Step}/7: {nextOffer.GiverLabel} — {nextOffer.GiverRoomName} ([J])";
                    if (_roomQuestBannerBg != null)
                        _roomQuestBannerBg.color = new Color(0.46f, 0.34f, 0.10f, 0.94f);
                    _roomQuestBannerBtn.gameObject.SetActive(!_isCinematicHudActive);
                }
            }
            else if (activeCount == 0 &&
                     QuestJournal.TryGetGuidedTourProgress(out _, out _, out _, out bool allTourDone) &&
                     allTourDone)
            {
                _roomQuestBannerIsRecoverRig = false;
                _roomQuestBannerNpcId = string.Empty;
                _roomQuestBannerKey = string.Empty;
                if (_logTopBtnLabel != null)
                    _logTopBtnLabel.text = "[J] ★ 7/7";
                if (_logTopBtnImage != null)
                    _logTopBtnImage.color = new Color(0.14f, 0.52f, 0.32f, 1f);
                if (_roomQuestBannerBtn != null)
                    _roomQuestBannerBtn.gameObject.SetActive(false);
            }
            else
            {
                _roomQuestBannerIsRecoverRig = false;
                _roomQuestBannerNpcId = string.Empty;
                _roomQuestBannerKey = string.Empty;
                if (_logTopBtnLabel != null)
                    _logTopBtnLabel.text = activeCount > 0 ? $"[J] Q({activeCount})" : "[J] LOG";
                if (_logTopBtnImage != null)
                    _logTopBtnImage.color = activeCount > 0
                        ? new Color(0.46f, 0.36f, 0.14f, 1f)
                        : new Color(0.32f, 0.28f, 0.14f, 1f);
                if (_roomQuestBannerBtn != null)
                    _roomQuestBannerBtn.gameObject.SetActive(false);
            }
            RefreshArrivalWelcomeCard();
        }

        private void HandleArrivalWelcomeStartClicked()
        {
            _arrivalWelcomeDismissed = true;
            if (_arrivalWelcomeCard != null) _arrivalWelcomeCard.SetActive(false);
            if (QuestJournal == null) return;
            if (!string.IsNullOrEmpty(_arrivalWelcomeNpcId))
                QuestJournal.OpenNpcQuestDialog(_arrivalWelcomeNpcId);
            else if (!string.IsNullOrEmpty(_arrivalWelcomeQuestKey))
                QuestJournal.OpenQuestDialogByKey(_arrivalWelcomeQuestKey);
            else
                QuestJournal.ToggleOpen();
        }

        private void RefreshArrivalWelcomeCard()
        {
            if (_arrivalWelcomeCard == null) return;
            if (_isCinematicHudActive || _arrivalWelcomeDismissed || QuestJournal == null)
            {
                _arrivalWelcomeCard.SetActive(false);
                return;
            }
            bool inArrivals = string.Equals(_lastQuickActionKey, "room.c03_arrivals", StringComparison.OrdinalIgnoreCase);
            if (!inArrivals || QuestJournal.ActiveQuestCount > 0 || QuestJournal.CompletedQuestCount > 0)
            {
                _arrivalWelcomeCard.SetActive(false);
                return;
            }

            _arrivalWelcomeNpcId = string.Empty;
            _arrivalWelcomeQuestKey = string.Empty;
            if (QuestJournal.TryGetTopRoomQuestAction(out _, out _, out _, out string npcId, out string questKey, out bool isTurnIn) && !isTurnIn)
            {
                _arrivalWelcomeNpcId = npcId ?? string.Empty;
                _arrivalWelcomeQuestKey = questKey ?? string.Empty;
            }
            else if (QuestJournal.LatestPanel?.Available != null)
            {
                for (int i = 0; i < QuestJournal.LatestPanel.Available.Count; i++)
                {
                    var av = QuestJournal.LatestPanel.Available[i];
                    if (av == null) continue;
                    if (!string.IsNullOrEmpty(av.AcceptCmd) || (!string.IsNullOrEmpty(av.Key) && av.Key.IndexOf("guide_01", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        _arrivalWelcomeNpcId = av.GiverId ?? string.Empty;
                        _arrivalWelcomeQuestKey = av.Key ?? string.Empty;
                        break;
                    }
                }
            }

            bool hasOffer = !string.IsNullOrEmpty(_arrivalWelcomeNpcId) || !string.IsNullOrEmpty(_arrivalWelcomeQuestKey);
            _arrivalWelcomeCard.SetActive(hasOffer);
        }

        /// <summary>
        /// Closes ONLY the topmost active modal layer in deterministic priority order (`U-H30`):
        /// MindTerminal &gt; Detail/Request Modal &gt; Trade Terminal &gt; Arena Lobby.
        /// </summary>
        public bool TryCloseTopmostModal()
        {
            var studio = ResolveActiveContentStudio();
            if (studio != null && studio.IsStudioOpen)
            {
                studio.SetStudioOpen(false);
                return true;
            }
            if (BugReportModal != null && BugReportModal.IsOpen)
            {
                BugReportModal.SetOpen(false);
                return true;
            }
            if (DisplayOptions != null && DisplayOptions.IsOpen)
            {
                DisplayOptions.SetOpen(false);
                return true;
            }
            if (CommandPalette != null && CommandPalette.IsOpen)
            {
                CommandPalette.SetOpen(false);
                return true;
            }
            if (KeybindHelp != null && KeybindHelp.IsOpen)
            {
                KeybindHelp.SetOpen(false);
                return true;
            }
            if (SocialModal != null && SocialModal.IsOpen)
            {
                SocialModal.SetOpen(false);
                return true;
            }
            if (QuestJournal != null && QuestJournal.IsQuestDialogOpen)
            {
                QuestJournal.CloseQuestDialog();
                return true;
            }
            if (QuestJournal != null && QuestJournal.IsOpen)
            {
                QuestJournal.SetOpen(false);
                return true;
            }
            if (SceneIntelModal != null && SceneIntelModal.IsOpen)
            {
                SceneIntelModal.SetOpen(false);
                return true;
            }
            if (SolarMap != null && SolarMap.IsOpen)
            {
                SolarMap.SetOpen(false);
                return true;
            }
            if (GroundChart != null && GroundChart.IsOpen)
            {
                GroundChart.SetOpen(false);
                return true;
            }
            if (CharacterSheet != null && CharacterSheet.IsOpen)
            {
                CharacterSheet.SetOpen(false);
                return true;
            }
            if (InventoryModal != null && InventoryModal.IsOpen)
            {
                InventoryModal.SetOpen(false);
                return true;
            }
            if (OpsDirectory != null && OpsDirectory.IsOpen)
            {
                OpsDirectory.SetOpen(false);
                return true;
            }
            var term = ResolveActiveMindTerminal();
            if (term != null && term.IsTerminalOpen)
            {
                term.SetTerminalOpen(false);
                return true;
            }
            if (_modalPanel != null && _modalPanel.activeSelf)
            {
                CloseDetailModal(cancelServerRequest: true);
                return true;
            }
            if (_tradePanel != null && _tradePanel.activeSelf)
            {
                _tradePanel.SetActive(false);
                EconomyPanels?.DisarmConfirm();
                _twice.Disarm();
                EconomyPanels?.BatchQueue.Clear();
                BatchQueue.Clear();
                return true;
            }
            if (Overlays != null && Overlays.IsLobbyModalOpen)
            {
                Overlays.ShowArenaLobbyModal(false);
                return true;
            }
            if (ReplayHud != null && ReplayHud.IsVisible)
            {
                OnCloseReplayRequested?.Invoke();
                return true;
            }
            return false;
        }

        /// <summary>
        /// Cycles focus cleanly across the login credential fields (`Server URL -> Account -> Password -> Character Name`)
        /// on Tab / Shift+Tab while the login overlay is active. Returns true if focus moved.
        /// </summary>
        public bool TryHandleLoginTabCycling(bool tabKeyDown, bool shiftHeld)
        {
            if (!tabKeyDown || _loginPanel == null || !_loginPanel.activeSelf)
                return false;
            if (_credentialsGroup == null || !_credentialsGroup.activeSelf)
                return false;
            if (DisplayOptions != null && DisplayOptions.IsOpen)
                return false;

            InputField[] fields = { _urlInput, _accountInput, _passwordInput, _charNameInput };
            int current = -1;
            var selectedGo = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            for (int i = 0; i < fields.Length; i++)
            {
                if (fields[i] == null) continue;
                if (fields[i].isFocused || (selectedGo != null && selectedGo == fields[i].gameObject))
                {
                    current = i;
                    break;
                }
            }

            int next = current < 0
                ? (shiftHeld ? fields.Length - 1 : 0)
                : (current + (shiftHeld ? fields.Length - 1 : 1)) % fields.Length;

            var target = fields[next];
            if (target == null) return false;
            if (EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(target.gameObject);
            target.Select();
            target.ActivateInputField();
            int len = target.text != null ? target.text.Length : 0;
            target.caretPosition = len;
            target.selectionAnchorPosition = 0;
            target.selectionFocusPosition = len;
            return true;
        }

        /// <summary>
        /// Wave IF: Suppresses non-combat modal hotkeys that collide with live combat controls so
        /// Space Helm pilots can fire Alpha Strike (G), Align Prograde (O), and Aim/Lead (J), and
        /// Ground Arena pilots can Volley (G), EMCON (M), Active Scan (N), and Auto-Lock (L) without
        /// popping modals over the viewport.
        /// </summary>
        public bool ShouldSuppressModalHotkeyForCombat(KeyCode key)
        {
            if (IsDockingHudVisible)
            {
                return key == KeyCode.G || key == KeyCode.M || key == KeyCode.C ||
                       key == KeyCode.I || key == KeyCode.N || key == KeyCode.O ||
                       key == KeyCode.J || key == KeyCode.L;
            }
            if (Overlays == null) return false;
            if (Overlays.IsArenaLiveCombatActive)
            {
                return key == KeyCode.G || key == KeyCode.M || key == KeyCode.N || key == KeyCode.L;
            }
            if (Overlays.IsSpaceHelmCombatActive)
            {
                return key == KeyCode.G || key == KeyCode.O || key == KeyCode.J;
            }
            return false;
        }

        /// <summary>
        /// Wave IK: Dispatches Space Helm weapon combat hotkeys (`Space` beam, `T`/`F2` torpedo salvo,
        /// `F`/`F3` spinal railgun, `P` PDC, `R` scan, `G` alpha strike) strictly when seated at the
        /// Space Helm and not in 6-DOF docking, achieving 1:1 parity with Web and `[F1]` Keybind Help.
        /// </summary>
        public bool TryDispatchSpaceWeaponHotkey(KeyCode key, bool shiftHeld = false)
        {
            if (Overlays == null || !Overlays.IsSpaceHelmCombatActive || IsDockingHudVisible)
                return false;
            if (_boundSpaceStage != null && _boundSpaceStage.IsDockingActive)
                return false;
            switch (key)
            {
                case KeyCode.Space:
                    OnSpaceQuickFireRequested?.Invoke();
                    return true;
                case KeyCode.T:
                case KeyCode.F2:
                    OnSpaceCombatHotkeyRequested?.Invoke("torp", shiftHeld);
                    return true;
                case KeyCode.F:
                case KeyCode.F3:
                    OnSpaceCombatHotkeyRequested?.Invoke("railgun", shiftHeld);
                    return true;
                case KeyCode.P:
                    OnSpaceCombatHotkeyRequested?.Invoke("pdc", shiftHeld);
                    return true;
                case KeyCode.R:
                    OnSpaceCombatHotkeyRequested?.Invoke("scan", shiftHeld);
                    return true;
                case KeyCode.G:
                    return Overlays.TriggerSpaceAlphaStrike();
                default:
                    return false;
            }
        }

        public bool TryDispatchSpaceManeuverHotkey(KeyCode key)
        {
            if (Overlays == null || IsDockingHudVisible) return false;
            if (_boundSpaceStage != null && _boundSpaceStage.IsDockingActive)
                return false;
            switch (key)
            {
                case KeyCode.X:
                    return Overlays.ClickSpaceCutThrustForTests();
                case KeyCode.U:
                    return Overlays.ClickSpaceDecoupleForTests();
                case KeyCode.B:
                    return Overlays.ClickSpaceFlipRetroForTests();
                case KeyCode.H:
                    return Overlays.ClickSpaceMatchLockForTests();
                case KeyCode.J:
                    return Overlays.ClickSpaceAimOrLeadForTests();
                case KeyCode.O:
                    return Overlays.ClickSpaceAlignProForTests();
                case KeyCode.Y:
                    return Overlays.ClickSpaceApproachLockForTests();
                case KeyCode.K:
                    return Overlays.ClickSpaceEmconToggleForTests();
                default:
                    return false;
            }
        }

        private void Update()
        {
            if (_composingActive && Time.unscaledTime >= _composingIdleAt)
            {
                SetComposingState(false);
            }

            if (Input.GetKeyDown(KeyCode.Tab))
            {
                bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                if (TryHandleLoginTabCycling(tabKeyDown: true, shiftHeld: shift))
                    return;
            }

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (_chatInput != null && _chatInput.isFocused)
                {
                    _chatInput.DeactivateInputField();
                    EventSystem.current?.SetSelectedGameObject(null);
                }
                else if (!TryCloseTopmostModal())
                {
                    OnEscapePressedWithNoModal?.Invoke();
                }
            }

            if ((Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) &&
                Input.GetKeyDown(KeyCode.K) &&
                (_loginPanel == null || !_loginPanel.activeSelf))
            {
                if (CommandPalette != null && CommandPalette.IsOpen)
                    CommandPalette.SetOpen(false);
                else if (!IsTextInputFocused)
                    CommandPalette?.SetOpen(true);
            }

            if (Input.GetKeyDown(KeyCode.F1) &&
                (_loginPanel == null || !_loginPanel.activeSelf) &&
                (!IsTextInputFocused || (KeybindHelp != null && KeybindHelp.IsOpen && !KeybindHelp.IsAnyInputFocused)))
            {
                KeybindHelp?.ToggleOpen();
            }

            if (Input.GetKeyDown(KeyCode.F9) && !IsTextInputFocused &&
                (_loginPanel == null || !_loginPanel.activeSelf))
            {
                DisplayOptions?.ToggleCinematicHudMode();
            }

            if (Input.GetKeyDown(KeyCode.F11) && !IsTextInputFocused)
            {
                DisplayOptions?.ToggleBorderlessFullscreen();
            }

            if (Input.GetKeyDown(KeyCode.F12) && !IsTextInputFocused &&
                (_loginPanel == null || !_loginPanel.activeSelf))
            {
                OnBugReportRequested?.Invoke();
            }

            if (Input.GetKeyDown(KeyCode.M) && !IsTextInputFocused &&
                !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl) &&
                (_loginPanel == null || !_loginPanel.activeSelf) &&
                ((SolarMap != null && SolarMap.IsOpen) || !ShouldSuppressModalHotkeyForCombat(KeyCode.M)))
            {
                SolarMap?.SetOpen(!(SolarMap != null && SolarMap.IsOpen));
            }

            if (Input.GetKeyDown(KeyCode.G) && !IsTextInputFocused && !IsDockingHudVisible &&
                !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl) &&
                !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt) &&
                (_loginPanel == null || !_loginPanel.activeSelf) &&
                ((GroundChart != null && GroundChart.IsOpen) || !ShouldSuppressModalHotkeyForCombat(KeyCode.G)))
            {
                GroundChart?.ToggleOpen();
            }

            if (Input.GetKeyDown(KeyCode.C) && !IsTextInputFocused &&
                !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl) &&
                !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt) &&
                (_loginPanel == null || !_loginPanel.activeSelf) &&
                ((CharacterSheet != null && CharacterSheet.IsOpen) || !ShouldSuppressModalHotkeyForCombat(KeyCode.C)))
            {
                CharacterSheet?.ToggleOpen();
            }

            if (Input.GetKeyDown(KeyCode.I) && !IsTextInputFocused &&
                !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl) &&
                !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt) &&
                (_loginPanel == null || !_loginPanel.activeSelf) &&
                ((InventoryModal != null && InventoryModal.IsOpen) || !ShouldSuppressModalHotkeyForCombat(KeyCode.I)))
            {
                InventoryModal?.ToggleOpen();
            }

            if (Input.GetKeyDown(KeyCode.N) && !IsTextInputFocused &&
                !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl) &&
                !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt) &&
                (_loginPanel == null || !_loginPanel.activeSelf) &&
                ((OpsDirectory != null && OpsDirectory.IsOpen) || !ShouldSuppressModalHotkeyForCombat(KeyCode.N)))
            {
                OpsDirectory?.ToggleOpen();
            }

            if (Input.GetKeyDown(KeyCode.O) && !IsTextInputFocused &&
                !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl) &&
                !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt) &&
                (_loginPanel == null || !_loginPanel.activeSelf) &&
                ((SocialModal != null && SocialModal.IsOpen) || !ShouldSuppressModalHotkeyForCombat(KeyCode.O)))
            {
                SocialModal?.ToggleOpen();
            }

            if (Input.GetKeyDown(KeyCode.J) && !IsTextInputFocused &&
                !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl) &&
                !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt) &&
                (_loginPanel == null || !_loginPanel.activeSelf) &&
                ((QuestJournal != null && QuestJournal.HasAnyModalOpen) || !ShouldSuppressModalHotkeyForCombat(KeyCode.J)))
            {
                QuestJournal?.ToggleOpen();
            }

            if (Input.GetKeyDown(KeyCode.L) && !IsTextInputFocused &&
                !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl) &&
                !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt) &&
                (_loginPanel == null || !_loginPanel.activeSelf) &&
                ((SceneIntelModal != null && SceneIntelModal.IsOpen) || !ShouldSuppressModalHotkeyForCombat(KeyCode.L)))
            {
                SceneIntelModal?.ToggleOpen();
            }

            // Quick command/chat focus hotkeys (`+`, `/`, `@`, and `Enter` when no modal is open).
            bool shiftHeld = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            bool ctrlOrAltHeld = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) ||
                                 Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            bool plusPressed = !ctrlOrAltHeld && (
                Input.GetKeyDown(KeyCode.Plus) ||
                Input.GetKeyDown(KeyCode.KeypadPlus) ||
                (shiftHeld && Input.GetKeyDown(KeyCode.Equals)));
            bool slashPressed = !ctrlOrAltHeld && !shiftHeld && Input.GetKeyDown(KeyCode.Slash);
            bool atPressed = !ctrlOrAltHeld && (
                Input.GetKeyDown(KeyCode.At) ||
                (shiftHeld && Input.GetKeyDown(KeyCode.Alpha2)));
            bool enterPressed = !ctrlOrAltHeld && (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter));
            bool activatedChatThisFrame = TryHandleChatActivationInput(
                ctrlOrAltHeld ? string.Empty : Input.inputString,
                plusPressed,
                slashPressed,
                atPressed,
                enterPressed);

            // Up/Down command history recall inside the chat input bar
            if (!activatedChatThisFrame && _chatInput != null && _chatInput.isFocused && _commandHistory.Count > 0)
            {
                if (Input.GetKeyDown(KeyCode.UpArrow))
                    RecallCommandHistory(-1);
                else if (Input.GetKeyDown(KeyCode.DownArrow))
                    RecallCommandHistory(+1);
            }

            // WoW/EQ 1-9 numbered Action Hotbar, F5-F8 Custom Macros & Tab target cycling when no modal, docking collar, or text box is active
            bool gameplayHotkeysReady = !IsTextInputFocused &&
                !IsDockingHudVisible &&
                (_loginPanel == null || !_loginPanel.activeSelf) &&
                (_modalPanel == null || !_modalPanel.activeSelf) &&
                (_tradePanel == null || !_tradePanel.activeSelf) &&
                (SolarMap == null || !SolarMap.IsOpen) &&
                (GroundChart == null || !GroundChart.IsOpen) &&
                (CharacterSheet == null || !CharacterSheet.IsOpen) &&
                (InventoryModal == null || !InventoryModal.IsOpen) &&
                (OpsDirectory == null || !OpsDirectory.IsOpen) &&
                (CommandPalette == null || !CommandPalette.IsOpen) &&
                (KeybindHelp == null || !KeybindHelp.IsOpen) &&
                (SocialModal == null || !SocialModal.IsOpen) &&
                (QuestJournal == null || !QuestJournal.HasAnyModalOpen) &&
                (SceneIntelModal == null || !SceneIntelModal.IsOpen) &&
                (DisplayOptions == null || !DisplayOptions.IsOpen) &&
                (BugReportModal == null || !BugReportModal.IsOpen) &&
                !(ResolveActiveMindTerminal()?.IsTerminalOpen ?? false) &&
                !(ResolveActiveContentStudio()?.IsStudioOpen ?? false) &&
                !(Overlays?.IsLobbyModalOpen ?? false);

            if (gameplayHotkeysReady)
            {
                if (Input.GetKeyDown(KeyCode.Tab))
                {
                    int dir = (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) ? -1 : 1;
                    if (OnCycleTargetDirectionRequested != null)
                        OnCycleTargetDirectionRequested.Invoke(dir);
                    else
                        OnCycleTargetRequested?.Invoke();
                }
                else if (Input.GetKeyDown(KeyCode.V))
                {
                    OnCycleOrbitalCameraRequested?.Invoke();
                }
                else if (Input.GetKeyDown(KeyCode.Z))
                {
                    OnCycleBridgeHoloZoomRequested?.Invoke();
                }
                else if (Input.GetKeyDown(KeyCode.T))
                {
                    if (!TryDispatchSpaceWeaponHotkey(KeyCode.T, shiftHeld))
                        TacticalOverview?.ToggleVisible();
                }
                else if (Input.GetKeyDown(KeyCode.F) && Overlays != null && Overlays.IsSpaceHelmCombatActive && !IsDockingHudVisible)
                {
                    TryDispatchSpaceWeaponHotkey(KeyCode.F, shiftHeld);
                }
                else if (Input.GetKeyDown(KeyCode.Space))
                {
                    OnSpaceQuickFireRequested?.Invoke();
                }
                else if (Input.GetKeyDown(KeyCode.F2))
                {
                    OnSpaceCombatHotkeyRequested?.Invoke("torp", shiftHeld);
                }
                else if (Input.GetKeyDown(KeyCode.F3))
                {
                    OnSpaceCombatHotkeyRequested?.Invoke("railgun", shiftHeld);
                }
                else if (Input.GetKeyDown(KeyCode.P))
                {
                    OnSpaceCombatHotkeyRequested?.Invoke("pdc", shiftHeld);
                }
                else if (Input.GetKeyDown(KeyCode.R))
                {
                    OnSpaceCombatHotkeyRequested?.Invoke("scan", shiftHeld);
                }
                else if (Input.GetKeyDown(KeyCode.G) && Overlays != null && Overlays.IsSpaceHelmCombatActive && !IsDockingHudVisible)
                {
                    Overlays.TriggerSpaceAlphaStrike();
                }
                else if (Input.GetKeyDown(KeyCode.X) && Overlays != null && Overlays.IsSpaceHelmCombatActive && !IsDockingHudVisible)
                {
                    TryDispatchSpaceManeuverHotkey(KeyCode.X);
                }
                else if (Input.GetKeyDown(KeyCode.U) && Overlays != null && Overlays.IsSpaceHelmCombatActive && !IsDockingHudVisible)
                {
                    TryDispatchSpaceManeuverHotkey(KeyCode.U);
                }
                else if (Input.GetKeyDown(KeyCode.B) && Overlays != null && Overlays.IsSpaceHelmCombatActive && !IsDockingHudVisible)
                {
                    TryDispatchSpaceManeuverHotkey(KeyCode.B);
                }
                else if (Input.GetKeyDown(KeyCode.H) && Overlays != null && Overlays.IsSpaceHelmCombatActive && !IsDockingHudVisible)
                {
                    TryDispatchSpaceManeuverHotkey(KeyCode.H);
                }
                else if (Input.GetKeyDown(KeyCode.J) && Overlays != null && Overlays.IsSpaceHelmCombatActive && !IsDockingHudVisible)
                {
                    TryDispatchSpaceManeuverHotkey(KeyCode.J);
                }
                else if (Input.GetKeyDown(KeyCode.O) && Overlays != null && Overlays.IsSpaceHelmCombatActive && !IsDockingHudVisible)
                {
                    TryDispatchSpaceManeuverHotkey(KeyCode.O);
                }
                else if (Input.GetKeyDown(KeyCode.Y) && Overlays != null && Overlays.IsSpaceHelmCombatActive && !IsDockingHudVisible)
                {
                    TryDispatchSpaceManeuverHotkey(KeyCode.Y);
                }
                else if (Input.GetKeyDown(KeyCode.K) && Overlays != null && Overlays.IsSpaceHelmCombatActive && !IsDockingHudVisible)
                {
                    TryDispatchSpaceManeuverHotkey(KeyCode.K);
                }
                else if (Input.GetKeyDown(KeyCode.F5))
                {
                    KeybindHelp?.TriggerMacroSlot(0);
                }
                else if (Input.GetKeyDown(KeyCode.F6))
                {
                    KeybindHelp?.TriggerMacroSlot(1);
                }
                else if (Input.GetKeyDown(KeyCode.F7))
                {
                    KeybindHelp?.TriggerMacroSlot(2);
                }
                else if (Input.GetKeyDown(KeyCode.F8) && !shiftHeld)
                {
                    KeybindHelp?.TriggerMacroSlot(3);
                }
                else
                {
                    for (int s = 0; s < 9; s++)
                    {
                        if (Input.GetKeyDown(KeyCode.Alpha1 + s))
                        {
                            if (TriggerContextActionSlot(s))
                                break;
                        }
                    }
                }
            }

            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
            {
                // Pressing Enter on Login screen submits auth directly (never when MindTerminal is open).
                var term = ResolveActiveMindTerminal();
                if (_loginPanel != null && _loginPanel.activeSelf &&
                    _credentialsGroup != null && _credentialsGroup.activeSelf &&
                    !(term != null && term.IsTerminalOpen))
                {
                    if ((_passwordInput != null && !string.IsNullOrEmpty(_passwordInput.text)) &&
                        (_accountInput != null && !string.IsNullOrWhiteSpace(_accountInput.text)))
                    {
                        SubmitAuth(isRegister: false);
                    }
                }
                // Note: `_npcSayInput` and `_chatInput` already submit via Unity `InputField.onSubmit`,
                // preventing double-submit (`U-H30`) and cross-modal Enter leaks into EconomyPanels / Rhai editor.
            }
        }

        private void HandleInputComposingEdited(string rawValue, bool isNpcSayBox)
        {
            if (isNpcSayBox && (!string.IsNullOrEmpty(_modalCommandPrefix) || _activeServerRequest != null))
                return;

            string trimmed = rawValue != null ? rawValue.TrimStart() : string.Empty;
            bool shouldCompose = !string.IsNullOrEmpty(trimmed) &&
                (isNpcSayBox || (trimmed[0] != '+' && trimmed[0] != '@' && trimmed[0] != '/'));

            if (shouldCompose)
            {
                _composingIdleAt = Time.unscaledTime + 4.0f;
                SetComposingState(true);
            }
            else if (_composingActive)
            {
                SetComposingState(false);
            }
        }

        private void SetComposingState(bool active)
        {
            if (_composingActive == active) return;
            _composingActive = active;
            OnComposingChanged?.Invoke(active);
        }

        public bool IsTradePanelOpen => _tradePanel != null && _tradePanel.activeSelf;

        public string GetModalInputValue() => _npcSayInput != null ? _npcSayInput.text.Trim() : string.Empty;

        public void SetModalInputValue(string value)
        {
            if (_npcSayInput != null)
                _npcSayInput.text = value ?? string.Empty;
        }

        public void SubmitNpcInput()
        {
            if (_npcSayInput == null || string.IsNullOrWhiteSpace(_npcSayInput.text)) return;
            string spoken = _npcSayInput.text.Trim();
            // Always clear input BEFORE dispatch so single Enter can never double-submit (`U-H30`).
            _npcSayInput.text = string.Empty;
            SetComposingState(false);

            if (_activeServerRequest != null)
            {
                var req = _activeServerRequest;
                _activeServerRequest = null;
                if (_modalPanel != null) _modalPanel.SetActive(false);
                OnRequestChoiceSubmitted?.Invoke(req, spoken);
                return;
            }

            string cleanSpoken = MushProtocol.StripControlChars(spoken).Trim();
            if (string.IsNullOrEmpty(cleanSpoken)) return;

            if (!string.IsNullOrEmpty(_modalCommandPrefix))
                OnCommandSubmitted?.Invoke($"{_modalCommandPrefix} {cleanSpoken}");
            else if (MushProtocol.TryValidateSafeKeywordOrName(_activeNpcTargetName, out string safeNpcTarget))
                OnCommandSubmitted?.Invoke($"say {safeNpcTarget}, {cleanSpoken}");
            else
                OnCommandSubmitted?.Invoke($"say {cleanSpoken}");
            _npcSayInput.ActivateInputField();
        }

        private void SubmitChatInput()
        {
            if (_chatInput == null || string.IsNullOrWhiteSpace(_chatInput.text)) return;
            string line = _chatInput.text.Trim();
            RecordCommandHistory(line);
            _chatInput.text = string.Empty;
            SetComposingState(false);
            IsSubmittingTypedChat = true;
            try
            {
                OnCommandSubmitted?.Invoke(line);
            }
            finally
            {
                IsSubmittingTypedChat = false;
            }
        }

        public List<string> GetRecentCommsLogLines(int maxCount = 25)
        {
            var result = new List<string>();
            if (maxCount <= 0 || _categorizedLogEntries.Count == 0)
                return result;
            int start = Math.Max(0, _categorizedLogEntries.Count - maxCount);
            for (int i = start; i < _categorizedLogEntries.Count; i++)
            {
                string raw = _categorizedLogEntries[i].line ?? string.Empty;
                // Strip Unity rich-text tags so server-queued log excerpts stay clean plain text
                string plain = System.Text.RegularExpressions.Regex.Replace(raw, "<[^>]+>", string.Empty).Trim();
                if (!string.IsNullOrEmpty(plain))
                    result.Add(plain);
            }
            return result;
        }

        public void RecordCommandHistory(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            if (_commandHistory.Count == 0 || !string.Equals(_commandHistory[_commandHistory.Count - 1], line, StringComparison.Ordinal))
                _commandHistory.Add(line);
            while (_commandHistory.Count > MaxCommandHistory)
                _commandHistory.RemoveAt(0);
            _commandHistoryCursor = _commandHistory.Count;
        }

        public string RecallCommandHistory(int delta)
        {
            if (_commandHistory.Count == 0) return string.Empty;
            _commandHistoryCursor = Mathf.Clamp(_commandHistoryCursor + delta, 0, _commandHistory.Count);
            string recalled = _commandHistoryCursor < _commandHistory.Count ? _commandHistory[_commandHistoryCursor] : string.Empty;
            if (_chatInput != null)
                _chatInput.text = recalled;
            return recalled;
        }

        public static ChatLogTab ClassifyLogCategory(string richLine)
        {
            if (string.IsNullOrEmpty(richLine)) return ChatLogTab.System;
            if (richLine.IndexOf("[TAC]", StringComparison.OrdinalIgnoreCase) >= 0 ||
                richLine.IndexOf("[ARENA]", StringComparison.OrdinalIgnoreCase) >= 0 ||
                richLine.IndexOf("[COMBAT]", StringComparison.OrdinalIgnoreCase) >= 0 ||
                richLine.IndexOf("[HELM]", StringComparison.OrdinalIgnoreCase) >= 0 ||
                richLine.IndexOf("[MINING]", StringComparison.OrdinalIgnoreCase) >= 0 ||
                richLine.IndexOf("[SURFACE]", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return ChatLogTab.Combat;
            }
            if (richLine.IndexOf("[NET]", StringComparison.OrdinalIgnoreCase) >= 0 ||
                richLine.IndexOf("[PACK SYNC]", StringComparison.OrdinalIgnoreCase) >= 0 ||
                richLine.IndexOf("[AUDIO]", StringComparison.OrdinalIgnoreCase) >= 0 ||
                richLine.IndexOf("[SYS]", StringComparison.OrdinalIgnoreCase) >= 0 ||
                richLine.IndexOf("[QUOTE", StringComparison.OrdinalIgnoreCase) >= 0 ||
                richLine.IndexOf("[PRICE", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return ChatLogTab.System;
            }
            if (richLine.IndexOf("[COMMS]", StringComparison.OrdinalIgnoreCase) >= 0 ||
                richLine.IndexOf("[CH:", StringComparison.OrdinalIgnoreCase) >= 0 ||
                richLine.IndexOf("[PUBLIC]", StringComparison.OrdinalIgnoreCase) >= 0 ||
                richLine.IndexOf("[OOC]", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return ChatLogTab.Comms;
            }
            return ChatLogTab.Local;
        }

        public void SelectChatLogTab(ChatLogTab tab)
        {
            ActiveChatTab = tab;
            int idx = (int)tab;
            if (idx >= 0 && idx < _chatTabUnread.Length)
                _chatTabUnread[idx] = false;
            RefreshChatTabHighlights();
            RebuildVisibleCommsLog();
        }

        public void ToggleCommsExpanded()
        {
            _commsExpanded = !_commsExpanded;
            if (_commsPanelRect != null)
                _commsPanelRect.offsetMax = new Vector2(436f, _commsExpanded ? 430f : 282f);
            if (_commsExpandLabel != null)
                _commsExpandLabel.text = _commsExpanded ? "v" : "^";
        }

        private void AddCommsPrefixChip(Transform parent, string label, Action onClick)
        {
            var btn = CreateButton(parent, label, new Color(0.09f, 0.17f, 0.25f, 0.94f), onClick);
            var txt = btn.GetComponentInChildren<Text>();
            if (txt != null) txt.fontSize = 10;
        }

        private void RefreshChatTabHighlights()
        {
            for (int i = 0; i < _chatTabImages.Count; i++)
            {
                if (_chatTabImages[i] == null) continue;
                bool active = i == (int)ActiveChatTab;
                bool unread = !active && i < _chatTabUnread.Length && _chatTabUnread[i];
                _chatTabImages[i].color = active
                    ? new Color(0.20f, 0.56f, 0.74f, 1f)
                    : (unread ? new Color(0.56f, 0.38f, 0.14f, 0.96f) : new Color(0.09f, 0.16f, 0.24f, 0.92f));
            }
        }

        public static string StripUnityRichTextTags(string richLine)
        {
            if (string.IsNullOrEmpty(richLine)) return string.Empty;
            var sb = new StringBuilder(richLine.Length);
            bool inTag = false;
            for (int i = 0; i < richLine.Length; i++)
            {
                char c = richLine[i];
                if (c == '<')
                {
                    inTag = true;
                    continue;
                }
                if (inTag)
                {
                    if (c == '>') inTag = false;
                    continue;
                }
                sb.Append(c);
            }
            return sb.ToString();
        }

        private static string FormatTimestampPrefix(long? unixMs = null)
        {
            DateTime dt = unixMs.HasValue && unixMs.Value > 0
                ? DateTimeOffset.FromUnixTimeMilliseconds(unixMs.Value).ToLocalTime().DateTime
                : DateTime.Now;
            return $"<color=#5C7B96>[{dt:HH:mm}]</color> ";
        }

        public void ToggleCommsSearch()
        {
            if (_commsSearchRow == null) return;
            bool next = !_commsSearchRow.activeSelf;
            _commsSearchRow.SetActive(next);
            UpdateCommsViewportInsets();
            RefreshCommsToolbarVisuals();
            if (next && _commsSearchInput != null)
            {
                _commsSearchInput.Select();
                _commsSearchInput.ActivateInputField();
            }
            else if (!next)
            {
                if (_commsSearchInput != null)
                {
                    _commsSearchInput.SetTextWithoutNotify(string.Empty);
                    _commsSearchInput.DeactivateInputField();
                }
                if (!string.IsNullOrEmpty(_commsSearchQuery))
                {
                    _commsSearchQuery = string.Empty;
                    RebuildVisibleCommsLog();
                }
            }
        }

        public void SetCommsSearchQuery(string query)
        {
            _commsSearchQuery = query != null ? query.Trim() : string.Empty;
            RebuildVisibleCommsLog();
        }

        public void SetShowCommsTimestamps(bool show, bool persist = true)
        {
            ShowCommsTimestamps = show;
            if (persist && Application.isPlaying)
            {
                PlayerPrefs.SetInt(PrefShowCommsTimestamps, show ? 1 : 0);
                PlayerPrefs.Save();
            }
            RefreshCommsToolbarVisuals();
            RebuildVisibleCommsLog();
        }

        public void RequestEarlierNarrativeBacklog()
        {
            if (!_hasMoreNarrativeBacklog && _oldestNarrativeBacklogSeq.HasValue)
                return;
            OnNarrativeBacklogRequested?.Invoke(_oldestNarrativeBacklogSeq);
        }

        public void ApplyNarrativeBacklog(JsonNode data)
        {
            if (data == null || !data.IsObject) return;
            var backlog = data["backlog"];
            if (backlog == null || !backlog.IsObject) return;

            _hasMoreNarrativeBacklog = backlog.Bool("more", false);
            var linesArr = backlog["lines"].AsArray();
            var prepended = new List<(ChatLogTab tab, string line)>();

            if (linesArr != null)
            {
                // `narrative_backlog_reply` returns lines newest-first; iterate backwards for chronological order.
                for (int i = linesArr.Count - 1; i >= 0; i--)
                {
                    var item = linesArr[i];
                    if (!item.IsObject) continue;
                    ulong seq = item.ULong("seq", 0);
                    if (seq > 0)
                    {
                        if (!_oldestNarrativeBacklogSeq.HasValue || seq < _oldestNarrativeBacklogSeq.Value)
                            _oldestNarrativeBacklogSeq = seq;
                        if (!_seenBacklogSeqs.Add(seq))
                            continue;
                    }

                    string kind = item.Str("kind", "emit");
                    var actorNode = item["actor"];
                    string speaker = actorNode != null && actorNode.IsObject
                        ? MushProtocol.EscapeUnityRichText(actorNode.Str("name", string.Empty))
                        : string.Empty;
                    string rich = MushProtocol.RenderRichTextToUnityMarkup(item["text"]);
                    if (string.IsNullOrEmpty(rich))
                        rich = MushProtocol.EscapeUnityRichText(MushProtocol.FlattenRichText(item["text"]));
                    if (string.IsNullOrEmpty(rich)) continue;

                    string formatted = string.Equals(kind, "say", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(speaker)
                        ? $"<b>{speaker}</b> says, \"{rich}\""
                        : (!string.IsNullOrEmpty(speaker) ? $"<b>{speaker}</b> {rich}" : rich);

                    long ts = item.Long("ts", 0);
                    string tsPrefix = ShowCommsTimestamps && ts > 0 ? FormatTimestampPrefix(ts) : string.Empty;
                    string tinted = $"{tsPrefix}<color=#9AB4CA>{formatted}</color>";
                    prepended.Add((ClassifyLogCategory(tinted), tinted));
                }
            }

            if (prepended.Count > 0)
            {
                var mergedQueue = new List<string>(prepended.Count + _logLines.Count);
                for (int i = 0; i < prepended.Count; i++)
                    mergedQueue.Add(prepended[i].line);
                foreach (string existing in _logLines)
                    mergedQueue.Add(existing);
                _logLines.Clear();
                int qStart = Mathf.Max(0, mergedQueue.Count - MaxLogLines);
                for (int i = qStart; i < mergedQueue.Count; i++)
                    _logLines.Enqueue(mergedQueue[i]);

                _categorizedLogEntries.InsertRange(0, prepended);
                while (_categorizedLogEntries.Count > MaxLogLines * 2)
                    _categorizedLogEntries.RemoveAt(_categorizedLogEntries.Count - 1);
            }

            RefreshCommsToolbarVisuals();
            RebuildVisibleCommsLog();
        }

        private void UpdateCommsViewportInsets()
        {
            if (_commsViewportRect == null) return;
            float topInset = IsCommsSearchOpen ? -56f : -32f;
            _commsViewportRect.offsetMax = new Vector2(-12f, topInset);
        }

        private void RefreshCommsToolbarVisuals()
        {
            if (_commsFindBtnImg != null)
                _commsFindBtnImg.color = IsCommsSearchOpen ? new Color(0.20f, 0.56f, 0.74f, 1f) : new Color(0.12f, 0.24f, 0.34f, 0.94f);
            if (_commsTimeBtnImg != null)
                _commsTimeBtnImg.color = ShowCommsTimestamps ? new Color(0.20f, 0.56f, 0.74f, 1f) : new Color(0.12f, 0.24f, 0.34f, 0.94f);
            if (_commsHistoryBtn != null)
                _commsHistoryBtn.interactable = _hasMoreNarrativeBacklog || !_oldestNarrativeBacklogSeq.HasValue;
        }

        private void RebuildVisibleCommsLog()
        {
            if (_commsLogText == null) return;
            string q = _commsSearchQuery ?? string.Empty;
            bool hasQuery = !string.IsNullOrEmpty(q);
            int totalInTab = 0;
            var visible = new List<string>();

            if (ActiveChatTab == ChatLogTab.All)
            {
                foreach (string line in _logLines)
                {
                    totalInTab++;
                    if (!hasQuery || StripUnityRichTextTags(line).IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                        visible.Add(line);
                }
            }
            else
            {
                for (int i = 0; i < _categorizedLogEntries.Count; i++)
                {
                    if (_categorizedLogEntries[i].tab != ActiveChatTab) continue;
                    totalInTab++;
                    string line = _categorizedLogEntries[i].line;
                    if (!hasQuery || StripUnityRichTextTags(line).IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                        visible.Add(line);
                }
            }

            VisibleFilteredLineCount = visible.Count;
            if (_commsSearchCountText != null)
                _commsSearchCountText.text = hasQuery ? $"{visible.Count}/{totalInTab}" : string.Empty;

            if (visible.Count > 0)
                _commsLogText.text = string.Join("\n", visible);
            else if (hasQuery)
                _commsLogText.text = $"<color=#6888A0>No matches for \"{MushProtocol.EscapeUnityRichText(q)}\" in {ActiveChatTab}.</color>";
            else
                _commsLogText.text = $"<color=#6888A0>No {ActiveChatTab.ToString().ToLowerInvariant()} entries yet.</color>";

            LayoutRebuilder.ForceRebuildLayoutImmediate(_commsLogText.rectTransform);
            if (_commsScrollRect != null)
                _commsScrollRect.verticalNormalizedPosition = 0f;
        }

        public bool TriggerQuickActionSlot(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= _quickSlotActions.Count)
                return false;
            _quickSlotActions[slotIndex]?.Invoke();
            return true;
        }

        public string GetQuickActionLabelForTests(int slotIndex)
        {
            if (_quickActionsContainer == null || slotIndex < 0 || slotIndex >= _quickActionsContainer.childCount)
                return string.Empty;
            var txt = _quickActionsContainer.GetChild(slotIndex).GetComponentInChildren<Text>();
            return txt != null ? txt.text : string.Empty;
        }

        public Color GetQuickActionColorForTests(int slotIndex)
        {
            if (_quickActionsContainer == null || slotIndex < 0 || slotIndex >= _quickActionsContainer.childCount)
                return Color.clear;
            var btn = _quickActionsContainer.GetChild(slotIndex).GetComponent<Button>();
            if (btn != null) return btn.colors.normalColor;
            var img = _quickActionsContainer.GetChild(slotIndex).GetComponent<Image>();
            return img != null ? img.color : Color.clear;
        }

        public void ShowLoginOverlay(bool visible, string statusMessage = null)
        {
            if (visible)
                ResetSessionState();
            if (_loginPanel != null) _loginPanel.SetActive(visible);
            if (visible && _credentialsGroup != null && _charSelectGroup != null)
            {
                _credentialsGroup.SetActive(true);
                _charSelectGroup.SetActive(false);
            }
            if (_hudRoot != null) _hudRoot.SetActive(!visible);
            if (statusMessage != null && _loginStatusText != null)
                _loginStatusText.text = statusMessage;
        }

        public void SetLoginStatus(string statusMessage)
        {
            if (_loginStatusText != null) _loginStatusText.text = statusMessage;
        }

        public void SetConnectionBadge(MushWsConnectionState state)
        {
            if (_netBadgeText == null) return;
            switch (state)
            {
                case MushWsConnectionState.Online:
                    _netBadgeText.text = "[ONLINE]";
                    _netBadgeText.color = new Color(0.36f, 0.96f, 0.68f);
                    break;
                case MushWsConnectionState.Connecting:
                    _netBadgeText.text = "[CONNECTING…]";
                    _netBadgeText.color = new Color(0.55f, 0.85f, 1.0f);
                    break;
                case MushWsConnectionState.Reconnecting:
                    _netBadgeText.text = "[RECONNECTING…]";
                    _netBadgeText.color = new Color(1.0f, 0.78f, 0.35f);
                    break;
                case MushWsConnectionState.SessionEnded:
                    _netBadgeText.text = "[SESSION ENDED]";
                    _netBadgeText.color = new Color(1.0f, 0.45f, 0.42f);
                    break;
                default:
                    _netBadgeText.text = "[DISCONNECTED]";
                    _netBadgeText.color = new Color(0.62f, 0.72f, 0.82f);
                    break;
            }
        }

        private string _lastTopBarClockAndHullLabel = string.Empty;
        public string TopBarShipAndClockSnapshot => _shipAndClockText != null ? (_shipAndClockText.text ?? string.Empty) : string.Empty;

        public void UpdateTopBar(string locationLabel, string clockAndHullLabel)
        {
            if (_locationText != null) _locationText.text = locationLabel;
            _lastTopBarClockAndHullLabel = clockAndHullLabel ?? string.Empty;
            RefreshTopBarShipVitals();
        }

        public static string NormalizeHullBadgeForVoyage(string badge, bool hasActiveVoyage)
        {
            if (string.IsNullOrEmpty(badge) || !hasActiveVoyage)
                return badge ?? string.Empty;
            string result = badge.Replace("— DOCKED", "— UNDER WAY").Replace("— SETTLED PAD", "— UNDER WAY");
            if (result.IndexOf("— DOCKED", StringComparison.OrdinalIgnoreCase) >= 0)
                result = result.Replace("— docked", "— UNDER WAY");
            return result;
        }

        private void RefreshTopBarShipVitals()
        {
            if (_shipAndClockText == null) return;
            bool hasVoyage = _boundTradeState != null && _boundTradeState.HasActiveVoyage;
            string prefix = NormalizeHullBadgeForVoyage(_lastTopBarClockAndHullLabel, hasVoyage);
            string suffix = string.Empty;
            if (hasVoyage)
            {
                suffix = $" | {_boundTradeState.FormatCompactVoyageEta(Time.unscaledTime)}";
            }
            else if (_boundTradeState != null && !string.IsNullOrEmpty(_boundTradeState.ShipHullId))
            {
                suffix = $" | Fuel {_boundTradeState.TankTonnes}/{_boundTradeState.TankLimitTonnes}t · Stores {_boundTradeState.StoresCrewDays}d · Hold {_boundTradeState.HoldMassTonnes}/{_boundTradeState.HoldMassLimitTonnes}t";
            }
            _shipAndClockText.text = prefix + suffix;
        }

        public string InteractBannerTitleText => _interactTitleText != null ? (_interactTitleText.text ?? string.Empty) : string.Empty;
        public Color InteractBannerTitleColor => _interactTitleText != null ? _interactTitleText.color : Color.clear;

        public void SetFocusedInteractable(WorldInteractable wi)
        {
            if (_interactBanner == null) return;
            if (wi == null || _lastQuickActionSeated == true)
            {
                _interactBanner.SetActive(false);
                return;
            }
            _interactBanner.SetActive(true);
            string title = wi.promptTitle ?? string.Empty;
            _interactTitleText.text = $"[E]  {title}";
            _interactSubText.text = wi.promptSubtitle ?? string.Empty;

            var bg = _interactBanner.GetComponent<Image>();
            if (title.IndexOf("Recover Rig", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (bg != null) bg.color = new Color(0.24f, 0.06f, 0.07f, 0.94f);
                _interactTitleText.color = new Color(1.0f, 0.48f, 0.42f);
                _interactSubText.color = new Color(1.0f, 0.80f, 0.76f);
            }
            else if (title.StartsWith("[?]", StringComparison.Ordinal) &&
                     title.IndexOf("Turn In", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (bg != null) bg.color = new Color(0.05f, 0.16f, 0.12f, 0.94f);
                _interactTitleText.color = new Color(0.35f, 0.95f, 0.72f);
                _interactSubText.color = new Color(0.80f, 0.96f, 0.88f);
            }
            else if (title.StartsWith("[!]", StringComparison.Ordinal))
            {
                if (bg != null) bg.color = new Color(0.16f, 0.12f, 0.04f, 0.94f);
                _interactTitleText.color = new Color(1.0f, 0.84f, 0.24f);
                _interactSubText.color = new Color(0.96f, 0.90f, 0.72f);
            }
            else if (title.StartsWith("[$]", StringComparison.Ordinal))
            {
                if (bg != null) bg.color = new Color(0.04f, 0.17f, 0.11f, 0.94f);
                _interactTitleText.color = new Color(0.32f, 0.96f, 0.58f);
                _interactSubText.color = new Color(0.80f, 0.96f, 0.86f);
            }
            else if (title.StartsWith("[#]", StringComparison.Ordinal))
            {
                if (bg != null) bg.color = new Color(0.05f, 0.14f, 0.20f, 0.94f);
                _interactTitleText.color = new Color(0.36f, 0.88f, 1.0f);
                _interactSubText.color = new Color(0.80f, 0.92f, 0.98f);
            }
            else
            {
                if (bg != null) bg.color = new Color(0.05f, 0.12f, 0.18f, 0.92f);
                _interactTitleText.color = new Color(0.35f, 0.95f, 0.72f);
                _interactSubText.color = new Color(0.78f, 0.88f, 0.95f);
            }
        }

        public string ChatLogSnapshot => string.Join("\n", _logLines);

        public void AppendLogLine(string richLine)
        {
            if (string.IsNullOrWhiteSpace(richLine)) return;
            ChatLogTab cat = ClassifyLogCategory(richLine);
            string displayLine = ShowCommsTimestamps ? FormatTimestampPrefix() + richLine : richLine;
            _logLines.Enqueue(displayLine);
            while (_logLines.Count > MaxLogLines) _logLines.Dequeue();

            _categorizedLogEntries.Add((cat, displayLine));
            while (_categorizedLogEntries.Count > MaxLogLines * 2)
                _categorizedLogEntries.RemoveAt(0);

            if (ActiveChatTab != ChatLogTab.All && ActiveChatTab != cat)
            {
                int ci = (int)cat;
                if (ci >= 0 && ci < _chatTabUnread.Length)
                    _chatTabUnread[ci] = true;
                RefreshChatTabHighlights();
            }

            RebuildVisibleCommsLog();
        }

        private enum QuickActionTone { Default, Quest, Ready, Warn, Recover }

        /// <summary>The color of an act that a quest asks for, in the action bar and in a talk window.</summary>
        private static readonly Color QuestActionColor = new Color(0.42f, 0.30f, 0.08f, 0.98f);

        private string _lastQuickActionKey;
        private bool? _lastQuickActionSeated;
        private bool? _lastQuickActionUnderWay;
        private bool? _lastQuickActionHullWrecked;
        private bool? _lastQuickActionDockingActive;
        private bool? _lastQuickActionRefitBlocked;
        private bool? _lastQuickActionNeedsRigRecovery;
        private bool? _lastQuickActionOreHoldReady;
        private bool? _lastQuickActionOriginRestockBlocked;
        private enum DockedStepAshoreReason { None, ClearHold, BuyCargo, Refit, Arrived }
        private bool? _lastQuickActionDockedBeforeSurface;
        private DockedStepAshoreReason _lastQuickActionStepAshoreReason;
        private string _lastQuickActionSecondaryTurnInKey;
        private bool? _lastQuickActionBerthLowSupplies;
        private bool? _lastQuickActionBerthLowFuel;
        private bool? _lastQuickActionBerthReady;
        private int _lastQuickActionInteriorSellCr = -1;
        private int _lastQuickActionInteriorFuelAdd = -1;
        private int _lastQuickActionInteriorStoresAdd = -1;
        private string _questBreadcrumbLabel = string.Empty;
        private string _questBreadcrumbCommand = string.Empty;

        private void ComputeDockedInteriorCommercialCues(
            out int localSellCr,
            out int routeFuelAdd,
            out int routeStoresAdd)
        {
            localSellCr = 0;
            routeFuelAdd = 0;
            routeStoresAdd = 0;
            if (_boundTradeState == null ||
                string.IsNullOrEmpty(_boundTradeState.ShipHullId) ||
                _boundTradeState.HasActiveVoyage)
            {
                return;
            }
            string dockedPort = (_boundTradeState.AboardDockedPortHint ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(dockedPort) || TacSimQuestJournal.IsSurfaceLandingPadPort(dockedPort))
                return;
            bool isStation =
                string.Equals(dockedPort, "ceres", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(dockedPort, "stickney", StringComparison.OrdinalIgnoreCase);
            if (!isStation) return;

            ComputeStep6MiningReadiness(out bool needsRigRecovery, out _);
            if (needsRigRecovery) return;
            var activeQuest = QuestJournal?.GetTrackedActiveQuest();
            if (activeQuest != null &&
                QuestJournal.TryGetSuggestedCommand(activeQuest, out _, out string sugCmd) &&
                sugCmd.StartsWith("+coop/refit", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (_boundTradeState.TryEstimateDestinationCargoPayout(dockedPort, out var localPayout) &&
                localPayout.EstimatedGrossMinor > 0)
            {
                localSellCr = (int)(localPayout.EstimatedGrossMinor / 100);
                return;
            }

            string destCode = !string.IsNullOrWhiteSpace(_boundTradeState.SelectedDestinationPort)
                ? _boundTradeState.SelectedDestinationPort
                : "stickney";
            if (QuestJournal != null && QuestJournal.TryGetActiveDestinationPort(out var qDest) && !string.IsNullOrEmpty(qDest.PortId))
                destCode = qDest.PortId;
            if (string.Equals(destCode, dockedPort, StringComparison.OrdinalIgnoreCase))
                destCode = string.Equals(dockedPort, "stickney", StringComparison.OrdinalIgnoreCase) ? "ceres" : "stickney";

            var route = SolarMap?.CurrentFrame?.FindRouteForBodyOrPort(destCode);
            var passage = route != null ? (route.Loaded ?? route.Empty) : null;
            if (passage == null) return;
            int needFuelT = passage.BurnTonnes > 0.0 ? Mathf.CeilToInt((float)passage.BurnTonnes) : 0;
            int needStoresD = passage.CrewDays > 0.0 ? Mathf.CeilToInt((float)passage.CrewDays) : 0;
            if (needFuelT > 0 && _boundTradeState.TankTonnes < needFuelT)
                routeFuelAdd = needFuelT - _boundTradeState.TankTonnes;
            else if (needStoresD > 0 && _boundTradeState.StoresCrewDays < needStoresD)
                routeStoresAdd = needStoresD - _boundTradeState.StoresCrewDays;
        }

        public string BerthBoardingSummarySnapshot { get; private set; } = string.Empty;
        public bool IsBerthLowSuppliesWarning { get; private set; }

        private void ComputeBerthBoardingReadiness(
            string roomOrModeKey,
            out bool lowSupplies,
            out bool lowFuel,
            out bool ready,
            out string summary)
        {
            lowSupplies = false;
            lowFuel = false;
            ready = false;
            summary = string.Empty;
            bool isBerthRoom =
                string.Equals(roomOrModeKey, "room.c01_berth_gallery", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(roomOrModeKey, "room.p01_berth_gallery", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(roomOrModeKey, "room.l01_berth_gallery", StringComparison.OrdinalIgnoreCase);
            if (!isBerthRoom ||
                _boundTradeState == null ||
                string.IsNullOrEmpty(_boundTradeState.ShipHullId) ||
                _boundTradeState.HasActiveVoyage ||
                !string.IsNullOrEmpty(_boundTradeState.RecentArrivalPort))
            {
                return;
            }
            ComputeStep6MiningReadiness(out bool needsRigRecovery, out _);
            if (needsRigRecovery) return;
            var activeQuest = QuestJournal?.GetTrackedActiveQuest();
            if (activeQuest != null &&
                QuestJournal.TryGetSuggestedCommand(activeQuest, out _, out string sugCmd) &&
                sugCmd.StartsWith("+coop/refit", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            string curPort = TacSimQuestJournal.InferStationPortFromRoomEntry(roomOrModeKey);
            string destCode = !string.IsNullOrWhiteSpace(_boundTradeState.SelectedDestinationPort)
                ? _boundTradeState.SelectedDestinationPort
                : "stickney";
            string destLabel = string.Empty;
            if (QuestJournal != null && QuestJournal.TryGetActiveDestinationPort(out var qDest) && !string.IsNullOrEmpty(qDest.PortId))
            {
                destCode = qDest.PortId;
                destLabel = qDest.PortLabel;
            }
            if (!string.IsNullOrEmpty(curPort) &&
                string.Equals(destCode, curPort, StringComparison.OrdinalIgnoreCase))
            {
                destCode = string.Equals(curPort, "stickney", StringComparison.OrdinalIgnoreCase) ? "ceres" : "stickney";
                destLabel = string.Empty;
            }
            var chartRoute = SolarMap?.CurrentFrame?.FindRouteForBodyOrPort(destCode);
            var passage = chartRoute != null ? (chartRoute.Loaded ?? chartRoute.Empty) : null;
            if (passage == null || (passage.BurnTonnes <= 0.0 && passage.CrewDays <= 0.0))
                return;
            if (chartRoute != null && !string.IsNullOrWhiteSpace(chartRoute.To))
                destLabel = chartRoute.To;
            if (string.IsNullOrWhiteSpace(destLabel))
                destLabel = TacSimTradeAndShipState.FormatArrivalPortDisplayName(destCode);

            int needFuelT = passage.BurnTonnes > 0.0 ? Mathf.CeilToInt((float)passage.BurnTonnes) : 0;
            int needStoresD = passage.CrewDays > 0.0 ? Mathf.CeilToInt((float)passage.CrewDays) : 0;
            int haveFuelT = _boundTradeState.TankTonnes;
            int haveStoresD = _boundTradeState.StoresCrewDays;
            lowFuel = needFuelT > 0 && haveFuelT < needFuelT;
            bool lowStores = needStoresD > 0 && haveStoresD < needStoresD;
            lowSupplies = lowFuel || lowStores;
            ready = !lowSupplies;

            if (lowSupplies)
            {
                var missing = new List<string>(2);
                if (lowFuel)
                    missing.Add($"Low fuel {haveFuelT}/{needFuelT}t (+{needFuelT - haveFuelT}t)");
                if (lowStores)
                    missing.Add($"Low stores {haveStoresD}/{needStoresD}d (+{needStoresD - haveStoresD}d)");
                summary = $"Berth Check → {destLabel}: {string.Join(" · ", missing)}";
            }
            else
            {
                string realEta = passage.TotalSeconds > 0.0
                    ? TacSimTradeAndShipState.FormatRealTransitDuration(passage.TotalSeconds)
                    : string.Empty;
                string etaPart = passage.TotalSeconds > 0.0
                    ? (!string.IsNullOrEmpty(realEta)
                        ? $" · {realEta} (~{passage.TotalSeconds / 86400.0:0.0}d)"
                        : $" · ~{passage.TotalSeconds / 86400.0:0.0}d")
                    : string.Empty;
                bool hasCargo = _boundTradeState.TryEstimateDestinationCargoPayout(destCode, out var cargoPayout);
                bool isEmptyCorridorHold = !hasCargo && _boundTradeState.HoldMassTonnes <= 0 &&
                    !(QuestJournal != null && QuestJournal.TryGetActiveSurfaceMiningStatus(out var qm) && !qm.MineDone);
                string cargoPart = hasCargo
                    ? $" · Cargo ~{cargoPayout.EstimatedGrossMinor / 100}cr"
                    : (isEmptyCorridorHold ? " · Hold empty" : string.Empty);
                summary = $"{TacSimQuestJournal.PreflightTag(true)} → {destLabel}: Empty hull: Fuel {haveFuelT}/{needFuelT}t · Stores {haveStoresD}/{needStoresD}d{etaPart}{cargoPart}";
            }
        }

        private bool ComputeRegistryRefitHoldBlocked()
        {
            var activeQuest = QuestJournal?.GetTrackedActiveQuest();
            if (activeQuest == null ||
                _boundTradeState == null ||
                string.IsNullOrEmpty(_boundTradeState.ShipHullId))
            {
                return false;
            }
            return QuestJournal.TryGetSuggestedCommand(activeQuest, out _, out string suggestedCmd) &&
                   suggestedCmd.StartsWith("+coop/refit", StringComparison.OrdinalIgnoreCase) &&
                   QuestJournal.TryGetRefitHoldReadiness(_boundTradeState, out var regRefit) &&
                   !regRefit.Ready;
        }

        private void ComputeStep6MiningReadiness(out bool needsRigRecovery, out bool oreHoldReady)
        {
            needsRigRecovery = false;
            oreHoldReady = false;
            if (QuestJournal == null ||
                _boundTradeState == null ||
                string.IsNullOrEmpty(_boundTradeState.ShipHullId))
            {
                return;
            }
            if (QuestJournal.TryGetActiveSurfaceMiningStatus(out var mining) && mining.MineDone)
            {
                int oreQty = _boundTradeState.GetHoldCommodityQuantity(mining.TargetOreSlug);
                needsRigRecovery = mining.RecoverRig && oreQty == 0;
                oreHoldReady = oreQty > 0;
            }
        }

        private void ComputeOriginPortDockedQuickActionState(
            out bool originRestockBlocked,
            out bool dockedStationBeforeSurface,
            out DockedStepAshoreReason stepAshoreReason)
        {
            originRestockBlocked = false;
            dockedStationBeforeSurface = false;
            stepAshoreReason = DockedStepAshoreReason.None;
            if (QuestJournal == null ||
                _boundTradeState == null ||
                string.IsNullOrEmpty(_boundTradeState.ShipHullId))
            {
                return;
            }
            string dockedPort = (_boundTradeState.AboardDockedPortHint ?? string.Empty).Trim();
            if (TacSimQuestJournal.IsSurfaceLandingPadPort(dockedPort))
                return;
            bool atStationPort =
                string.Equals(dockedPort, "ceres", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(dockedPort, "stickney", StringComparison.OrdinalIgnoreCase) ||
                dockedPort.IndexOf("freeport", StringComparison.OrdinalIgnoreCase) >= 0 ||
                dockedPort.IndexOf("phobos", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!atStationPort) return;

            var activeQuest = QuestJournal.GetTrackedActiveQuest();
            if (QuestJournal.TryGetOriginPortRestockNeed(activeQuest, out _, dockedPort))
            {
                originRestockBlocked = true;
                return;
            }
            if (QuestJournal.TryGetActiveCoopAction(out _, out _, out string coopCmd) &&
                coopCmd.StartsWith("+coop/refit", StringComparison.OrdinalIgnoreCase))
            {
                stepAshoreReason = ComputeRegistryRefitHoldBlocked()
                    ? DockedStepAshoreReason.ClearHold
                    : DockedStepAshoreReason.Refit;
                return;
            }
            if (QuestJournal.TryGetActiveShipTargetCompartment(dockedPort, out string targetComp, settledPad: false) &&
                string.Equals(targetComp, "airlock", StringComparison.OrdinalIgnoreCase))
            {
                stepAshoreReason = QuestJournal.NeedsOriginPortProcurement(_boundTradeState)
                    ? DockedStepAshoreReason.BuyCargo
                    : DockedStepAshoreReason.Arrived;
                return;
            }
            if (activeQuest != null &&
                !activeQuest.ReadyToFinish &&
                !activeQuest.CanFinishNow &&
                QuestJournal.TryGetActiveSurfaceMiningStatus(out var qMine) &&
                !qMine.MineDone)
            {
                dockedStationBeforeSurface = true;
            }
        }

        private void AddDockedStepAshoreQuickBtn(DockedStepAshoreReason reason)
        {
            switch (reason)
            {
                case DockedStepAshoreReason.ClearHold:
                    AddQuickBtn("[!] Step Ashore (Clear Hold)", () => OnCommandSubmitted?.Invoke("+ship/leave"), isQuestHighlight: true, tone: QuickActionTone.Warn);
                    break;
                case DockedStepAshoreReason.BuyCargo:
                    AddQuickBtn("[!] Step Ashore (Buy Cargo)", () => OnCommandSubmitted?.Invoke("+ship/leave"), isQuestHighlight: true, tone: QuickActionTone.Warn);
                    break;
                case DockedStepAshoreReason.Refit:
                    AddQuickBtn("[Q] Step Ashore (Refit Dray-P)", () => OnCommandSubmitted?.Invoke("+ship/leave"), isQuestHighlight: true, tone: QuickActionTone.Ready);
                    break;
                case DockedStepAshoreReason.Arrived:
                    AddQuickBtn("[Q] Step Ashore (+ship/leave)", () => OnCommandSubmitted?.Invoke("+ship/leave"), isQuestHighlight: true, tone: QuickActionTone.Ready);
                    break;
            }
        }

        public string QuestExitBreadcrumbLabel => _questBreadcrumbLabel;
        public string QuestExitBreadcrumbCommand => _questBreadcrumbCommand;
        public int HighlightedQuestQuickActionCount { get; private set; }

        /// <summary>
        /// The station room whose own buttons in the action bar carry a [Q] now, or empty. The way to another room
        /// is no act at this one's desk.
        /// </summary>
        public string QuestDeskRoom { get; private set; } = string.Empty;
        public event Action<string> OnQuestDeskRoomChanged;

        private void SetQuestDeskRoom(string roomEntryId)
        {
            if (string.Equals(QuestDeskRoom, roomEntryId, StringComparison.Ordinal)) return;
            QuestDeskRoom = roomEntryId;
            OnQuestDeskRoomChanged?.Invoke(roomEntryId);
        }

        public void SetQuestExitBreadcrumb(string nextRoomName, string command, int hops)
        {
            string trimmedCmd = !string.IsNullOrWhiteSpace(command) ? command.Trim() : string.Empty;
            string nextLabel = string.Empty;
            if (!string.IsNullOrWhiteSpace(nextRoomName) && !string.IsNullOrEmpty(trimmedCmd) && hops > 0)
            {
                if (string.Equals(trimmedCmd, "+ship/board", StringComparison.OrdinalIgnoreCase))
                    nextLabel = "[Q] Board Ship";
                else if (string.Equals(trimmedCmd, "+ship/leave", StringComparison.OrdinalIgnoreCase))
                    nextLabel = "[Q] Cycle Ashore";
                else if (string.Equals(trimmedCmd, "+tv/bay in", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(trimmedCmd, "+tv/bay", StringComparison.OrdinalIgnoreCase))
                    nextLabel = "[Q] Enter Vehicle Bay";
                else
                    nextLabel = $"[Q] -> {nextRoomName.Trim()} ({hops}h)";
            }
            string nextCmd = !string.IsNullOrEmpty(nextLabel) ? trimmedCmd : string.Empty;
            if (string.Equals(_questBreadcrumbLabel, nextLabel, StringComparison.Ordinal) &&
                string.Equals(_questBreadcrumbCommand, nextCmd, StringComparison.Ordinal))
                return;

            _questBreadcrumbLabel = nextLabel;
            _questBreadcrumbCommand = nextCmd;
            if (_quickActionsContainer != null && _lastQuickActionKey != null && _lastQuickActionSeated.HasValue)
            {
                string key = _lastQuickActionKey;
                bool seated = _lastQuickActionSeated.Value;
                _lastQuickActionKey = null;
                RefreshContextualQuickActions(key, seated);
            }
        }

        private static void DestroySafe(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }

        public bool IsWalkQuickActionsVisible => _quickActionsStripPanel != null && _quickActionsStripPanel.activeSelf;

        /// <summary>
        /// Wave 191: Unified WoW-style active stance badge across Station Walk, Ship Deck, Space Helm,
        /// Surface Rig, and Ground Combat.
        /// </summary>
        public string ActiveActionBarContext
        {
            get
            {
                if (Overlays != null && Overlays.IsArenaActionBarActive) return "Ground Combat";
                if (Overlays != null && Overlays.IsSurfaceActionBarActive) return "Surface Rig";
                if ((_lastQuickActionSeated ?? false) || (Overlays != null && Overlays.IsSpaceHelmActionBarActive)) return "Space Helm";
                string k = _lastQuickActionKey ?? string.Empty;
                if (k.StartsWith("interior:", StringComparison.OrdinalIgnoreCase)) return "Ship Deck";
                return "Station Walk";
            }
        }

        public string WalkContextBadgeLabelSnapshot => _quickActionsContextBadgeText != null ? _quickActionsContextBadgeText.text : string.Empty;
        public string ActiveFocusSummarySnapshot => _contextFocusStripText != null ? _contextFocusStripText.text : string.Empty;
        public string LastStanceTransitionNotice => _lastStanceTransitionNotice;
        public int LastTriggeredActionSlotIndex => _lastTriggeredActionSlotIndex;
        public string LastTriggeredActionSlotContext => _lastTriggeredActionSlotContext;
        public bool IsStancePulseActive => Time.unscaledTime <= _stancePulseUntilTime;

        /// <summary>
        /// Wave 194: Refreshes the unified 5-stance Focus/Target readout strip and triggers
        /// stance-swap transition feedback whenever the active stance changes.
        /// </summary>
        public void RefreshUnifiedFocusAndStanceFeedback(string explicitFocusLabel = null)
        {
            string stance = ActiveActionBarContext;
            if (!string.IsNullOrEmpty(_lastAnnouncedActionBarContext) &&
                !string.Equals(_lastAnnouncedActionBarContext, stance, StringComparison.Ordinal))
            {
                _lastStanceTransitionNotice = $"Stance -> {stance} ([1]-[8] Hotbar Ready)";
                _stancePulseUntilTime = Time.unscaledTime + 0.60f;
            }
            _lastAnnouncedActionBarContext = stance;

            string detail;
            if (!string.IsNullOrWhiteSpace(explicitFocusLabel))
            {
                detail = explicitFocusLabel.Trim();
            }
            else if (stance == "Ground Combat")
            {
                string lockLbl = Overlays != null ? Overlays.LockBestHostileButtonSnapshot : string.Empty;
                detail = !string.IsNullOrWhiteSpace(lockLbl) ? $"Target: {lockLbl}" : "Scope Active · Press [3] Lock";
            }
            else if (stance == "Surface Rig")
            {
                string site = Overlays != null && Overlays.IsSurfaceReturnPortButtonVisible
                    ? "Ore Stowed · Return Ready"
                    : "Surface Prospector Rig Active";
                detail = site;
            }
            else if (stance == "Space Helm")
            {
                string dest = _boundTradeState != null && !string.IsNullOrWhiteSpace(_boundTradeState.SelectedDestinationPort)
                    ? _boundTradeState.SelectedDestinationPort
                    : "stickney";
                detail = (_boundTradeState != null && _boundTradeState.HasActiveVoyage)
                    ? $"Voyage Active -> {dest}"
                    : $"Route -> {dest}";
            }
            else if (stance == "Ship Deck")
            {
                string port = !string.IsNullOrWhiteSpace(_activePortHint) ? _activePortHint.ToUpperInvariant() : "DOCKED";
                detail = _boundTradeState != null && _boundTradeState.HasActiveVoyage
                    ? "Ship Deck · Under Way"
                    : $"Ship Deck · {port}";
            }
            else
            {
                string focusTitle = _interactBanner != null && _interactBanner.activeSelf && _interactTitleText != null
                    ? _interactTitleText.text
                    : string.Empty;
                detail = !string.IsNullOrWhiteSpace(focusTitle)
                    ? $"Focus: {focusTitle} [E]"
                    : $"Room: {(_lastQuickActionKey ?? "Station")}";
            }

            if (_contextFocusStripText != null)
            {
                _contextFocusStripText.text = $"{stance} | {detail}";
            }
        }

        /// <summary>
        /// Wave 191 + 194: Unified `[1]`–`[8]` hotkey trigger routing cleanly to whichever stance bar
        /// is currently active while recording slot feedback telemetry.
        /// </summary>
        public bool TriggerContextActionSlot(int slotIndex)
        {
            if (slotIndex < 0) return false;
            if (Overlays != null && Overlays.IsArenaLiveCombatActive && TacSim.Arena.OocArenaController.IsThrottleKey(KeyCode.Alpha1 + slotIndex))
                return false;
            string stance = ActiveActionBarContext;
            bool fired = false;
            if (Overlays != null && Overlays.IsSurfaceActionBarActive)
                fired = Overlays.TriggerSurfaceActionSlot(slotIndex);
            else if (Overlays != null && Overlays.IsSpaceHelmActionBarActive)
                fired = Overlays.TriggerSpaceHelmActionSlot(slotIndex);
            else if (Overlays != null && Overlays.IsArenaActionBarActive)
                fired = Overlays.TriggerArenaActionSlot(slotIndex);
            else if (IsWalkQuickActionsVisible && slotIndex < _quickSlotActions.Count)
            {
                TriggerQuickActionSlot(slotIndex);
                fired = true;
            }

            if (fired)
            {
                _lastTriggeredActionSlotIndex = slotIndex;
                _lastTriggeredActionSlotContext = stance;
                RefreshUnifiedFocusAndStanceFeedback();
            }
            return fired;
        }

        public void SetWalkQuickActionsVisible(bool visible)
        {
            if (_quickActionsStripPanel != null && _quickActionsStripPanel.activeSelf != visible)
                _quickActionsStripPanel.SetActive(visible);
            if (_contextFocusStripPanel != null && _contextFocusStripPanel.activeSelf != visible)
                _contextFocusStripPanel.SetActive(visible);
        }

        public void RefreshContextualQuickActions(string roomOrModeKey, bool isSeatedAtHelm)
        {
            if (_quickActionsContainer == null) return;
            string normalizedKey = roomOrModeKey ?? string.Empty;
            bool isUnderWayNow = _boundTradeState != null && _boundTradeState.HasActiveVoyage;
            bool hullWreckedNow = _boundSpaceStage != null && _boundSpaceStage.IsHullWrecked;
            bool dockingActiveNow = _boundSpaceStage != null && _boundSpaceStage.IsDockingActive;
            bool ashoreBlockedNow = hullWreckedNow || dockingActiveNow || isUnderWayNow;
            bool sailBlockedNow = hullWreckedNow || dockingActiveNow;
            bool refitHoldBlockedNow = ComputeRegistryRefitHoldBlocked();
            ComputeStep6MiningReadiness(out bool needsRigRecoveryNow, out bool oreHoldReadyNow);
            ComputeOriginPortDockedQuickActionState(out bool originRestockBlockedNow, out bool dockedStationBeforeSurfaceNow, out var stepAshoreReasonNow);
            if (ashoreBlockedNow)
            {
                originRestockBlockedNow = false;
                stepAshoreReasonNow = DockedStepAshoreReason.None;
            }
            MushActiveQuest secondaryReadyNow = QuestJournal?.FindSecondaryReadyTurnInQuest();
            string secondaryKeyNow = secondaryReadyNow != null ? (secondaryReadyNow.Key ?? string.Empty) : string.Empty;
            ComputeBerthBoardingReadiness(
                normalizedKey,
                out bool berthLowSuppliesNow,
                out bool berthLowFuelNow,
                out bool berthReadyNow,
                out string berthSummaryNow);
            ComputeDockedInteriorCommercialCues(
                out int interiorSellCrNow,
                out int interiorFuelAddNow,
                out int interiorStoresAddNow);
            if (ashoreBlockedNow)
            {
                interiorSellCrNow = 0;
                interiorFuelAddNow = 0;
                interiorStoresAddNow = 0;
            }
            BerthBoardingSummarySnapshot = berthSummaryNow;
            IsBerthLowSuppliesWarning = berthLowSuppliesNow;
            if (_lastQuickActionKey == normalizedKey &&
                _lastQuickActionSeated == isSeatedAtHelm &&
                _lastQuickActionUnderWay == isUnderWayNow &&
                _lastQuickActionHullWrecked == hullWreckedNow &&
                _lastQuickActionDockingActive == dockingActiveNow &&
                _lastQuickActionRefitBlocked == refitHoldBlockedNow &&
                _lastQuickActionNeedsRigRecovery == needsRigRecoveryNow &&
                _lastQuickActionOreHoldReady == oreHoldReadyNow &&
                _lastQuickActionOriginRestockBlocked == originRestockBlockedNow &&
                _lastQuickActionDockedBeforeSurface == dockedStationBeforeSurfaceNow &&
                _lastQuickActionStepAshoreReason == stepAshoreReasonNow &&
                _lastQuickActionBerthLowSupplies == berthLowSuppliesNow &&
                _lastQuickActionBerthLowFuel == berthLowFuelNow &&
                _lastQuickActionBerthReady == berthReadyNow &&
                _lastQuickActionInteriorSellCr == interiorSellCrNow &&
                _lastQuickActionInteriorFuelAdd == interiorFuelAddNow &&
                _lastQuickActionInteriorStoresAdd == interiorStoresAddNow &&
                string.Equals(_lastQuickActionSecondaryTurnInKey ?? string.Empty, secondaryKeyNow, StringComparison.Ordinal))
            {
                if (_helmFlightBar != null)
                    _helmFlightBar.SetActive(isSeatedAtHelm);
                if (!isSeatedAtHelm && _bridgeHoloCtrlStrip != null)
                    _bridgeHoloCtrlStrip.SetActive(false);
                Overlays?.SetHelmSeatedVisible(isSeatedAtHelm);
                return;
            }
            _lastQuickActionKey = normalizedKey;
            _lastQuickActionSeated = isSeatedAtHelm;
            _lastQuickActionUnderWay = isUnderWayNow;
            _lastQuickActionHullWrecked = hullWreckedNow;
            _lastQuickActionDockingActive = dockingActiveNow;
            _lastQuickActionRefitBlocked = refitHoldBlockedNow;
            _lastQuickActionNeedsRigRecovery = needsRigRecoveryNow;
            _lastQuickActionOreHoldReady = oreHoldReadyNow;
            _lastQuickActionOriginRestockBlocked = originRestockBlockedNow;
            _lastQuickActionDockedBeforeSurface = dockedStationBeforeSurfaceNow;
            _lastQuickActionStepAshoreReason = stepAshoreReasonNow;
            _lastQuickActionSecondaryTurnInKey = secondaryKeyNow;
            _lastQuickActionBerthLowSupplies = berthLowSuppliesNow;
            _lastQuickActionBerthLowFuel = berthLowFuelNow;
            _lastQuickActionBerthReady = berthReadyNow;
            _lastQuickActionInteriorSellCr = interiorSellCrNow;
            _lastQuickActionInteriorFuelAdd = interiorFuelAddNow;
            _lastQuickActionInteriorStoresAdd = interiorStoresAddNow;

            for (int i = _quickActionsContainer.childCount - 1; i >= 0; i--)
                DestroySafe(_quickActionsContainer.GetChild(i).gameObject);
            _quickSlotActions.Clear();
            _quickSlotLabels.Clear();
            HighlightedQuestQuickActionCount = 0;

            bool isShipDeck = normalizedKey.StartsWith("interior:", StringComparison.OrdinalIgnoreCase);
            if (_quickActionsContextBadgeText != null)
                _quickActionsContextBadgeText.text = isShipDeck ? "Ship Deck" : "Station Walk";
            if (_quickActionsContextBadgeBg != null)
                _quickActionsContextBadgeBg.color = isShipDeck
                    ? new Color(0.60f, 0.40f, 0.08f, 0.96f)
                    : new Color(0.10f, 0.42f, 0.58f, 0.96f);

            if (_helmFlightBar != null)
                _helmFlightBar.SetActive(isSeatedAtHelm);
            Overlays?.SetHelmSeatedVisible(isSeatedAtHelm);
            RefreshUnifiedFocusAndStanceFeedback();

            var activeQuest = QuestJournal?.GetTrackedActiveQuest();
            string suggestedCmd = string.Empty;
            bool hasSuggested = activeQuest != null && QuestJournal.TryGetSuggestedCommand(activeQuest, out _, out suggestedCmd);
            bool questWantsEnroll = hasSuggested && suggestedCmd.StartsWith("+coop/enroll", StringComparison.OrdinalIgnoreCase);
            bool questWantsRefit = hasSuggested && suggestedCmd.StartsWith("+coop/refit", StringComparison.OrdinalIgnoreCase);
            bool questWantsLease = hasSuggested && suggestedCmd.StartsWith("+tv/lease", StringComparison.OrdinalIgnoreCase);
            bool questWantsTrade = !needsRigRecoveryNow && QuestJournal != null && QuestJournal.TryResolveContextualTradeNeed(_boundTradeState, out _, out _);
            // A captain who stands in the port that the quest names does not sail for it, unless they have
            // still to fetch the goods that they sell there.
            bool questWantsSailing = !needsRigRecoveryNow && QuestJournal != null && QuestJournal.TryGetActiveDestinationPort(out var questPort) &&
                (!string.Equals(questPort.PortId, TacSimQuestJournal.InferStationPortFromRoomEntry(roomOrModeKey), StringComparison.OrdinalIgnoreCase) ||
                 (QuestJournal.TryGetActiveTradeNeed(out var questGoods) && questGoods.WantsSell && questGoods.QuestTitle == questPort.QuestTitle &&
                  (_boundTradeState?.GetHoldCommodityQuantity(questGoods.CommoditySlug) ?? 0) < questGoods.TargetQuantity));
            bool questWantsMining = QuestJournal != null && QuestJournal.TryGetActiveSurfaceMiningStatus(out var activeMining) && !activeMining.MineDone;

            if (isSeatedAtHelm)
            {
                SetQuestDeskRoom(string.Empty);
                if (_interactBanner != null)
                    _interactBanner.SetActive(false);
                RefreshArrivalWelcomeCard();
                SyncHelmBarMode();
                bool hasStepAshoreNow = !needsRigRecoveryNow && !originRestockBlockedNow && stepAshoreReasonNow != DockedStepAshoreReason.None;
                bool sailQ = !needsRigRecoveryNow && !originRestockBlockedNow && !hasStepAshoreNow && (questWantsSailing || questWantsMining || oreHoldReadyNow);
                bool isUnderWay = _boundTradeState != null && _boundTradeState.HasActiveVoyage;
                AddQuickBtn("Stand Up", () => OnStandFromHelmRequested?.Invoke());
                if (needsRigRecoveryNow)
                    AddQuickBtn("[!] Recover Rig 1", () => OnCommandSubmitted?.Invoke("+tv/1 recover go"), tone: QuickActionTone.Recover);
                else if (originRestockBlockedNow)
                    AddQuickBtn("[!] Step Ashore (Restock)", () => OnCommandSubmitted?.Invoke("+ship/leave"), isQuestHighlight: true, tone: QuickActionTone.Warn);
                else if (hasStepAshoreNow)
                    AddDockedStepAshoreQuickBtn(stepAshoreReasonNow);
                if (!isUnderWay)
                {
                    AddQuickBtn(
                        sailQ ? "[Q] Sailing Plan" : "Sailing Plan",
                        () => OnCommandSubmitted?.Invoke("ui:open_sailing"),
                        sailQ,
                        oreHoldReadyNow ? QuickActionTone.Ready : (sailQ ? QuickActionTone.Quest : QuickActionTone.Default));
                    if (!sailBlockedNow)
                        AddQuickBtn("Depart / Undock", () => OnCommandSubmitted?.Invoke("action:undock_selected"), isQuestHighlight: sailQ, tone: QuickActionTone.Ready);
                }
                else
                {
                    AddQuickBtn("Solar Map [M]", () => OnCommandSubmitted?.Invoke("ui:open_map"));
                    AddQuickBtn("Sailing Plan", () => OnCommandSubmitted?.Invoke("ui:open_sailing"));
                    if (!sailBlockedNow)
                        AddQuickBtn("Eng Sim Bay", () => OnCommandSubmitted?.Invoke("ui:goto_engineering"), tone: QuickActionTone.Ready);
                }
                if (!dockingActiveNow)
                    AddQuickBtn("Orbital View", () => OnCameraModeRequested?.Invoke(CameraRigMode.OrbitalExterior));
                AddQuickBtn("Bridge Holo", () => OnCameraModeRequested?.Invoke(CameraRigMode.ShipBridgeHolo));
                return;
            }

            bool suppressCrumb = isShipDeck &&
                (sailBlockedNow || (ashoreBlockedNow && string.Equals(_questBreadcrumbCommand, "+ship/leave", StringComparison.OrdinalIgnoreCase)));
            if (!suppressCrumb && !string.IsNullOrEmpty(_questBreadcrumbLabel) && !string.IsNullOrEmpty(_questBreadcrumbCommand))
            {
                string crumbCmd = _questBreadcrumbCommand;
                AddQuickBtn(_questBreadcrumbLabel, () => OnCommandSubmitted?.Invoke(crumbCmd), isQuestHighlight: true);
            }
            if (secondaryReadyNow != null &&
                !normalizedKey.StartsWith("interior:", StringComparison.OrdinalIgnoreCase))
            {
                string secFinishCmd = secondaryReadyNow.FinishCmd;
                AddQuickBtn($"[?] Turn In: {secondaryReadyNow.Title}", () => OnCommandSubmitted?.Invoke(secFinishCmd), isQuestHighlight: true, tone: QuickActionTone.Ready);
            }

            bool crumbIsBoard = string.Equals(_questBreadcrumbCommand, "+ship/board", StringComparison.OrdinalIgnoreCase);
            bool crumbIsLeave = string.Equals(_questBreadcrumbCommand, "+ship/leave", StringComparison.OrdinalIgnoreCase);
            bool crumbIsBay = string.Equals(_questBreadcrumbCommand, "+tv/bay in", StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(_questBreadcrumbCommand, "+tv/bay", StringComparison.OrdinalIgnoreCase);

            int firstRoomSlot = _quickSlotLabels.Count;
            switch (roomOrModeKey)
            {
                case "room.welcome_hall":
                    AddQuickBtn("Simulator Annexe", () => OnCommandSubmitted?.Invoke("simulator"));
                    AddQuickBtn("Tutorial East", () => OnCommandSubmitted?.Invoke("east"));
                    AddQuickBtn("OOC Lounge", () => OnCommandSubmitted?.Invoke("south"));
                    AddQuickBtn("Return to Station", () => OnCommandSubmitted?.Invoke("+ic"));
                    break;
                case "room.simulator_lobby":
                    AddQuickBtn("Simulator Console", () => Overlays?.ShowArenaLobbyModal(true));
                    AddQuickBtn("Red Bay (North)", () => OnCommandSubmitted?.Invoke("red"));
                    AddQuickBtn("Blue Bay (South)", () => OnCommandSubmitted?.Invoke("blue"));
                    AddQuickBtn("Sim Status", () => OnCommandSubmitted?.Invoke("sim status"));
                    AddQuickBtn("Match History", () => OnCommandSubmitted?.Invoke("sim history"));
                    AddQuickBtn("Start Match", () => OnCommandSubmitted?.Invoke("sim start"));
                    AddQuickBtn("Return to Station", () => OnCommandSubmitted?.Invoke("+ic"));
                    break;
                case "room.sim_red":
                case "room.sim_blue":
                    AddQuickBtn("Board Sim Pod", () => OnCommandSubmitted?.Invoke("board"));
                    AddQuickBtn("Simulator Console", () => Overlays?.ShowArenaLobbyModal(true));
                    AddQuickBtn("Sim Status", () => OnCommandSubmitted?.Invoke("sim status"));
                    AddQuickBtn("Match History", () => OnCommandSubmitted?.Invoke("sim history"));
                    AddQuickBtn("Back to Lobby", () => OnCommandSubmitted?.Invoke("lobby"));
                    AddQuickBtn("Return to Station", () => OnCommandSubmitted?.Invoke("+ic"));
                    break;
                case "room.p11_service":
                    AddQuickBtn("Shipyard", () => OnCommandSubmitted?.Invoke("+yard"));
                    AddQuickBtn("Shipyard Bay", () => OnCommandSubmitted?.Invoke("+bay ship"));
                    AddQuickBtn(questWantsTrade ? "[Q] Visual Trade Board" : "Visual Trade Board", () => OnCommandSubmitted?.Invoke("ui:open_exchange"), questWantsTrade);
                    AddQuickBtn("Ship Status", () => OnCommandSubmitted?.Invoke("+ship"));
                    break;
                case "room.c05_registry":
                    bool refitHoldBlocked = refitHoldBlockedNow;
                    AddQuickBtn("Co-op Terms", () => OnCommandSubmitted?.Invoke("+coop"));
                    AddQuickBtn(questWantsEnroll ? "[Q] Enroll Charter Hull" : "Enrol Charter Hull", () => OnCommandSubmitted?.Invoke("ui:open_coop_enrol"), questWantsEnroll);
                    if (refitHoldBlocked)
                    {
                        AddQuickBtn("[Q] Clear Hold (Exchange)", () => OnCommandSubmitted?.Invoke("ui:open_exchange"), isQuestHighlight: true, tone: QuickActionTone.Warn);
                        AddQuickBtn("Refit Dray-P", () => OnCommandSubmitted?.Invoke("+coop/refit prospector"));
                    }
                    else
                    {
                        AddQuickBtn(
                            questWantsRefit ? "[Q] Refit Dray-P" : "Refit Dray-P",
                            () => OnCommandSubmitted?.Invoke("+coop/refit prospector"),
                            questWantsRefit,
                            questWantsRefit ? QuickActionTone.Ready : QuickActionTone.Default);
                    }
                    AddQuickBtn("Statement", () => OnCommandSubmitted?.Invoke("+coop/statement"));
                    break;
                case "room.l05_registry":
                    AddQuickBtn("Co-op Terms", () => OnCommandSubmitted?.Invoke("+coop"));
                    AddQuickBtn(questWantsEnroll ? "[Q] Enroll Charter Hull" : "Enrol Charter Hull", () => OnCommandSubmitted?.Invoke("ui:open_coop_enrol"), questWantsEnroll);
                    AddQuickBtn("Statement", () => OnCommandSubmitted?.Invoke("+coop/statement"));
                    break;
                case "room.c07_exchange":
                    if (needsRigRecoveryNow)
                        AddQuickBtn("[!] Recover Rig 1", () => OnCommandSubmitted?.Invoke("+tv/1 recover go"), tone: QuickActionTone.Recover);
                    AddQuickBtn(questWantsTrade ? "[Q] Visual Trade Board" : "Visual Trade Board", () => OnCommandSubmitted?.Invoke("ui:open_exchange"), questWantsTrade);
                    if (questWantsMining || questWantsLease)
                    {
                        // A number key presses these, so they ask for the price and spend nothing (Q-53-7).
                        AddQuickBtn("[Q] Buy License", () => OnCommandSubmitted?.Invoke("+license/buy"), isQuestHighlight: true);
                        AddQuickBtn("[Q] Lease Rig", () => OnCommandSubmitted?.Invoke("+tv/lease"), isQuestHighlight: true);
                    }
                    else
                    {
                        AddQuickBtn("Lease Rig Preview", () => OnCommandSubmitted?.Invoke("+tv/lease"), false);
                    }
                    AddQuickBtn("Credits", () => OnCommandSubmitted?.Invoke("+credit"));
                    AddQuickBtn("Ship Hold", () => OnCommandSubmitted?.Invoke("+ship/hold"));
                    break;
                case "room.c08_chandlery":
                case "room.p07_receiving":
                case "room.p08_exchange":
                case "room.p09_commissary":
                case "room.l07_exchange":
                    AddQuickBtn(questWantsTrade ? "[Q] Visual Trade Board" : "Visual Trade Board", () => OnCommandSubmitted?.Invoke("ui:open_exchange"), questWantsTrade);
                    AddQuickBtn("Credits", () => OnCommandSubmitted?.Invoke("+credit"));
                    AddQuickBtn("Ship Hold", () => OnCommandSubmitted?.Invoke("+ship/hold"));
                    break;
                case "room.c14_dockmaster":
                case "room.p05_harbourmaster":
                case "room.l12_dockmaster":
                    AddQuickBtn((questWantsSailing || questWantsMining || oreHoldReadyNow) ? "[Q] Sailing & Route Plan" : "Sailing & Route Plan", () => OnCommandSubmitted?.Invoke("ui:open_sailing"), questWantsSailing || questWantsMining || oreHoldReadyNow, oreHoldReadyNow ? QuickActionTone.Ready : QuickActionTone.Default);
                    AddQuickBtn(questWantsTrade ? "[Q] Visual Trade Board" : "Visual Trade Board", () => OnCommandSubmitted?.Invoke("ui:open_exchange"), questWantsTrade);
                    AddQuickBtn("Ship Status", () => OnCommandSubmitted?.Invoke("+ship"));
                    break;
                case "room.c01_berth_gallery":
                case "room.p01_berth_gallery":
                case "room.l01_berth_gallery":
                    if (!needsRigRecoveryNow && berthLowSuppliesNow)
                    {
                        AddQuickBtn("[!] Top Up Supplies (Exchange)", () => OnCommandSubmitted?.Invoke("ui:open_exchange"), tone: QuickActionTone.Warn);
                    }
                    if (!crumbIsBoard)
                    {
                        if (needsRigRecoveryNow)
                            AddQuickBtn("[!] Board Ship (Recover)", () => OnCommandSubmitted?.Invoke("+ship/board"), tone: QuickActionTone.Recover);
                        else if (berthLowSuppliesNow)
                            AddQuickBtn(berthLowFuelNow ? "Board Ship (Low Fuel)" : "Board Ship (Low Stores)", () => OnCommandSubmitted?.Invoke("+ship/board"), tone: QuickActionTone.Warn);
                        else
                            AddQuickBtn("Board Ship", () => OnCommandSubmitted?.Invoke("+ship/board"));
                    }
                    AddQuickBtn("Ship Status", () => OnCommandSubmitted?.Invoke("+ship"));
                    AddQuickBtn((questWantsSailing || questWantsMining || oreHoldReadyNow) ? "[Q] Sailing Plan" : "Sailing Plan", () => OnCommandSubmitted?.Invoke("ui:open_sailing"), questWantsSailing || questWantsMining || oreHoldReadyNow, oreHoldReadyNow ? QuickActionTone.Ready : QuickActionTone.Default);
                    break;
                case "interior:airlock":
                    if (!crumbIsLeave && !ashoreBlockedNow)
                    {
                        if (!needsRigRecoveryNow && originRestockBlockedNow)
                            AddQuickBtn("[!] Step Ashore (Restock)", () => OnCommandSubmitted?.Invoke("+ship/leave"), isQuestHighlight: true, tone: QuickActionTone.Warn);
                        else if (!needsRigRecoveryNow && stepAshoreReasonNow != DockedStepAshoreReason.None)
                            AddDockedStepAshoreQuickBtn(stepAshoreReasonNow);
                        else if (!needsRigRecoveryNow && interiorSellCrNow > 0)
                            AddQuickBtn($"Step Ashore — Sell ~{interiorSellCrNow}cr", () => OnCommandSubmitted?.Invoke("+ship/leave"), tone: QuickActionTone.Ready);
                        else if (!needsRigRecoveryNow && interiorFuelAddNow > 0)
                            AddQuickBtn($"Step Ashore (Refuel +{interiorFuelAddNow}t)", () => OnCommandSubmitted?.Invoke("+ship/leave"), tone: QuickActionTone.Warn);
                        else if (!needsRigRecoveryNow && interiorStoresAddNow > 0)
                            AddQuickBtn($"Step Ashore (Restock +{interiorStoresAddNow}d)", () => OnCommandSubmitted?.Invoke("+ship/leave"), tone: QuickActionTone.Warn);
                        else
                            AddQuickBtn("Cycle Ashore", () => OnCommandSubmitted?.Invoke("+ship/leave"));
                    }
                    AddQuickBtn("Go to Bridge", () => OnCommandSubmitted?.Invoke("action:goto_bridge"));
                    AddQuickBtn("Ship Status", () => OnCommandSubmitted?.Invoke("+ship"));
                    break;
                case "interior:hold":
                    if (!needsRigRecoveryNow && !oreHoldReadyNow && originRestockBlockedNow)
                        AddQuickBtn("[!] Step Ashore (Restock)", () => OnCommandSubmitted?.Invoke("+ship/leave"), isQuestHighlight: true, tone: QuickActionTone.Warn);
                    else if (!needsRigRecoveryNow && stepAshoreReasonNow != DockedStepAshoreReason.None)
                        AddDockedStepAshoreQuickBtn(stepAshoreReasonNow);
                    else if (!needsRigRecoveryNow && !oreHoldReadyNow && dockedStationBeforeSurfaceNow)
                        AddQuickBtn("[Q] Sailing Plan", () => OnCommandSubmitted?.Invoke("ui:open_sailing"), isQuestHighlight: true, tone: QuickActionTone.Ready);
                    else if (!needsRigRecoveryNow && !oreHoldReadyNow && interiorSellCrNow > 0)
                        AddQuickBtn($"Step Ashore — Sell ~{interiorSellCrNow}cr", () => OnCommandSubmitted?.Invoke("+ship/leave"), tone: QuickActionTone.Ready);
                    else if (!needsRigRecoveryNow && !oreHoldReadyNow && interiorFuelAddNow > 0)
                        AddQuickBtn($"Step Ashore (Refuel +{interiorFuelAddNow}t)", () => OnCommandSubmitted?.Invoke("+ship/leave"), tone: QuickActionTone.Warn);
                    else if (!needsRigRecoveryNow && !oreHoldReadyNow && interiorStoresAddNow > 0)
                        AddQuickBtn($"Step Ashore (Restock +{interiorStoresAddNow}d)", () => OnCommandSubmitted?.Invoke("+ship/leave"), tone: QuickActionTone.Warn);
                    AddQuickBtn("Hold Manifest", () => OnCommandSubmitted?.Invoke("ui:open_ship_hold"), tone: QuickActionTone.Ready);
                    AddQuickBtn("Hold Load Cells", () => OnCommandSubmitted?.Invoke("+ship/hold"));
                    AddQuickBtn(questWantsTrade ? "[Q] Trade Summary" : "Trade Summary", () => OnCommandSubmitted?.Invoke("ui:open_exchange"), questWantsTrade);
                    if (needsRigRecoveryNow)
                        AddQuickBtn("[!] Vehicle Bay (Recover)", () => OnCommandSubmitted?.Invoke("+tv/bay in"), tone: QuickActionTone.Recover);
                    else if (!crumbIsBay)
                    {
                        bool highlightBay = questWantsMining && !originRestockBlockedNow && !dockedStationBeforeSurfaceNow && stepAshoreReasonNow == DockedStepAshoreReason.None;
                        AddQuickBtn(highlightBay ? "[Q] Vehicle Bay" : "Vehicle Bay", () => OnCommandSubmitted?.Invoke("+tv/bay in"), highlightBay);
                    }
                    if (oreHoldReadyNow && stepAshoreReasonNow == DockedStepAshoreReason.None)
                        AddQuickBtn("[Q] Sailing Plan", () => OnCommandSubmitted?.Invoke("ui:open_sailing"), tone: QuickActionTone.Ready);
                    break;
                case "interior:bay":
                    if (needsRigRecoveryNow)
                    {
                        AddQuickBtn("[!] Recover Rig 1", () => OnCommandSubmitted?.Invoke("+tv/1 recover go"), tone: QuickActionTone.Recover);
                        AddQuickBtn("Rig Status", () => OnCommandSubmitted?.Invoke("+tv"));
                        AddQuickBtn("Back to Hold", () => OnCommandSubmitted?.Invoke("+tv/bay out"));
                    }
                    else if (originRestockBlockedNow)
                    {
                        AddQuickBtn("[!] Step Ashore (Restock)", () => OnCommandSubmitted?.Invoke("+ship/leave"), isQuestHighlight: true, tone: QuickActionTone.Warn);
                        AddQuickBtn("Back to Hold", () => OnCommandSubmitted?.Invoke("+tv/bay out"));
                        AddQuickBtn("Rig Status", () => OnCommandSubmitted?.Invoke("+tv"));
                        AddQuickBtn("Launch Rig 1", () => OnCommandSubmitted?.Invoke("surface:launch"));
                    }
                    else if (stepAshoreReasonNow != DockedStepAshoreReason.None)
                    {
                        AddDockedStepAshoreQuickBtn(stepAshoreReasonNow);
                        AddQuickBtn("Back to Hold", () => OnCommandSubmitted?.Invoke("+tv/bay out"));
                        AddQuickBtn("Rig Status", () => OnCommandSubmitted?.Invoke("+tv"));
                    }
                    else if (oreHoldReadyNow)
                    {
                        AddQuickBtn("[Q] Back to Hold", () => OnCommandSubmitted?.Invoke("+tv/bay out"), tone: QuickActionTone.Ready);
                        AddQuickBtn("Rig Status", () => OnCommandSubmitted?.Invoke("+tv"));
                        AddQuickBtn("Launch Rig 1", () => OnCommandSubmitted?.Invoke("surface:launch"));
                    }
                    else if (dockedStationBeforeSurfaceNow)
                    {
                        if (!sailBlockedNow)
                            AddQuickBtn("[Q] Plan: Freeport Commons", () => OnCommandSubmitted?.Invoke("+ship/plan commons"), isQuestHighlight: true, tone: QuickActionTone.Ready);
                        AddQuickBtn("Back to Hold", () => OnCommandSubmitted?.Invoke("+tv/bay out"));
                        AddQuickBtn("Rig Status", () => OnCommandSubmitted?.Invoke("+tv"));
                        AddQuickBtn("Launch Rig 1", () => OnCommandSubmitted?.Invoke("surface:launch"));
                    }
                    else
                    {
                        AddQuickBtn(questWantsMining ? "[Q] Launch Rig 1" : "Launch Rig 1", () => OnCommandSubmitted?.Invoke("surface:launch"), questWantsMining);
                        AddQuickBtn("Rig Status", () => OnCommandSubmitted?.Invoke("+tv"));
                        AddQuickBtn("Back to Hold", () => OnCommandSubmitted?.Invoke("+tv/bay out"));
                    }
                    break;
                case "interior:bridge":
                    if (needsRigRecoveryNow)
                        AddQuickBtn("[!] Recover Rig 1", () => OnCommandSubmitted?.Invoke("+tv/1 recover go"), tone: QuickActionTone.Recover);
                    else if (originRestockBlockedNow)
                        AddQuickBtn("[!] Step Ashore (Restock)", () => OnCommandSubmitted?.Invoke("+ship/leave"), isQuestHighlight: true, tone: QuickActionTone.Warn);
                    else if (stepAshoreReasonNow != DockedStepAshoreReason.None)
                        AddDockedStepAshoreQuickBtn(stepAshoreReasonNow);
                    else if (!oreHoldReadyNow && interiorSellCrNow > 0)
                        AddQuickBtn($"Step Ashore — Sell ~{interiorSellCrNow}cr", () => OnCommandSubmitted?.Invoke("+ship/leave"), tone: QuickActionTone.Ready);
                    else if (!oreHoldReadyNow && interiorFuelAddNow > 0)
                        AddQuickBtn($"Step Ashore (Refuel +{interiorFuelAddNow}t)", () => OnCommandSubmitted?.Invoke("+ship/leave"), tone: QuickActionTone.Warn);
                    else if (!oreHoldReadyNow && interiorStoresAddNow > 0)
                        AddQuickBtn($"Step Ashore (Restock +{interiorStoresAddNow}d)", () => OnCommandSubmitted?.Invoke("+ship/leave"), tone: QuickActionTone.Warn);
                    bool bridgeFlightQ = !needsRigRecoveryNow && !originRestockBlockedNow && stepAshoreReasonNow == DockedStepAshoreReason.None && (questWantsSailing || questWantsMining);
                    AddQuickBtn(bridgeFlightQ ? "[Q] Take Helm" : "Take Helm", () => OnCommandSubmitted?.Invoke("seat:helm"), bridgeFlightQ);
                    AddQuickBtn((bridgeFlightQ || (oreHoldReadyNow && stepAshoreReasonNow == DockedStepAshoreReason.None)) ? "[Q] Sailing & Route Plan" : "Sailing & Route Plan", () => OnCommandSubmitted?.Invoke("ui:open_sailing"), bridgeFlightQ || (oreHoldReadyNow && stepAshoreReasonNow == DockedStepAshoreReason.None), (oreHoldReadyNow && stepAshoreReasonNow == DockedStepAshoreReason.None) ? QuickActionTone.Ready : QuickActionTone.Default);
                    if (!sailBlockedNow)
                    {
                        AddQuickBtn("Preview Route", () => OnCommandSubmitted?.Invoke("+ship/plan"));
                        var bridgeSimCareer = Overlays?.BoundArena != null
                            ? TacSimMissionOverlays.ComputeShipSimCareerSummary(Overlays.BoundArena.TournamentDrills)
                            : null;
                        string engSimLabel = bridgeSimCareer != null
                            ? $"Eng Sim Bay ({(bridgeSimCareer.AllAce ? "All Ace" : $"{bridgeSimCareer.ClearedDrills}/{bridgeSimCareer.TotalDrills}")})"
                            : "Eng Sim Bay";
                        if (_boundTradeState != null && _boundTradeState.HasActiveVoyage)
                            AddQuickBtn(engSimLabel, () => OnCommandSubmitted?.Invoke("ui:goto_engineering"), tone: QuickActionTone.Ready);
                        else
                            AddQuickBtn(engSimLabel, () => OnCommandSubmitted?.Invoke("ui:goto_engineering"));
                    }
                    break;
                case "interior:crew":
                    var crewSimCareer = Overlays?.BoundArena != null
                        ? TacSimMissionOverlays.ComputeShipSimCareerSummary(Overlays.BoundArena.TournamentDrills)
                        : null;
                    string crewEngSimLabel = crewSimCareer != null
                        ? $"Eng Sim Bay ({(crewSimCareer.AllAce ? "All Ace" : $"{crewSimCareer.ClearedDrills}/{crewSimCareer.TotalDrills}")})"
                        : "Eng Sim Bay";
                    AddQuickBtn("Ship Log & Board", () => OnCommandSubmitted?.Invoke("ui:open_ship_log"), tone: QuickActionTone.Ready);
                    AddQuickBtn("Async Leaderboard", () => OnCommandSubmitted?.Invoke("sim tournament"));
                    if (!sailBlockedNow)
                        AddQuickBtn(crewEngSimLabel, () => OnCommandSubmitted?.Invoke("ui:goto_engineering"), tone: (_boundTradeState != null && _boundTradeState.HasActiveVoyage) ? QuickActionTone.Ready : QuickActionTone.Default);
                    AddQuickBtn("Ship Status", () => OnCommandSubmitted?.Invoke("+ship"));
                    break;
                case "interior:passage":
                    var passageSimCareer = Overlays?.BoundArena != null
                        ? TacSimMissionOverlays.ComputeShipSimCareerSummary(Overlays.BoundArena.TournamentDrills)
                        : null;
                    string passageEngSimLabel = passageSimCareer != null
                        ? $"Eng Sim Bay ({(passageSimCareer.AllAce ? "All Ace" : $"{passageSimCareer.ClearedDrills}/{passageSimCareer.TotalDrills}")})"
                        : "Eng Sim Bay";
                    AddQuickBtn("Look Around", () => OnCommandSubmitted?.Invoke("look"));
                    AddQuickBtn("Ship Status", () => OnCommandSubmitted?.Invoke("+ship"));
                    AddQuickBtn("Ship Hold", () => OnCommandSubmitted?.Invoke("+ship/hold"));
                    if (!sailBlockedNow)
                        AddQuickBtn(passageEngSimLabel, () => OnCommandSubmitted?.Invoke("ui:goto_engineering"), tone: (_boundTradeState != null && _boundTradeState.HasActiveVoyage) ? QuickActionTone.Ready : QuickActionTone.Default);
                    break;
                case "interior:engineering":
                    // Wave 196 + Wave 207: Engineering houses the hull-isolated Combat Simulator Bay
                    // and surfaces live career medal progress + 1-click recommended next drill on slot [2].
                    if (!sailBlockedNow)
                    {
                        var engSimCareer = Overlays?.BoundArena != null
                            ? TacSimMissionOverlays.ComputeShipSimCareerSummary(Overlays.BoundArena.TournamentDrills)
                            : null;
                        string simBayBtnLabel = engSimCareer != null
                            ? $"Combat Sim Bay ({(engSimCareer.AllAce ? "All Ace" : $"{engSimCareer.ClearedDrills}/{engSimCareer.TotalDrills}")})"
                            : "Combat Sim Bay";
                        AddQuickBtn(simBayBtnLabel, () => OnCommandSubmitted?.Invoke("ui:open_ship_sim"), isQuestHighlight: true, tone: QuickActionTone.Ready);
                        if (engSimCareer != null && !string.IsNullOrEmpty(engSimCareer.RecommendedDrillId))
                        {
                            string recId = engSimCareer.RecommendedDrillId;
                            AddQuickBtn(engSimCareer.RecommendedActionLabel, () => OnCommandSubmitted?.Invoke($"sim drill {recId}"), tone: QuickActionTone.Quest);
                        }
                    }
                    else
                    {
                        AddQuickBtn("Drill: Gunnery", () => OnCommandSubmitted?.Invoke("sim drill gunnery"));
                    }
                    AddQuickBtn("Async Leaderboard", () => OnCommandSubmitted?.Invoke("sim tournament"));
                    AddQuickBtn("Ship Status", () => OnCommandSubmitted?.Invoke("+ship"));
                    AddQuickBtn("Ship Hold", () => OnCommandSubmitted?.Invoke("+ship/hold"));
                    break;
                default:
                    AddQuickBtn("Look Around", () => OnCommandSubmitted?.Invoke("look"));
                    AddQuickBtn("Ship Status", () => OnCommandSubmitted?.Invoke("+ship"));
                    AddQuickBtn("Credits", () => OnCommandSubmitted?.Invoke("+credit"));
                    AddQuickBtn("OOC Portal (ooc)", () => OnCommandSubmitted?.Invoke("ooc"));
                    break;
            }
            bool questAtDesk = !isShipDeck &&
                _quickSlotLabels.FindIndex(firstRoomSlot, l => l.StartsWith("[Q]", StringComparison.Ordinal)) >= 0;
            SetQuestDeskRoom(questAtDesk ? roomOrModeKey : string.Empty);
            RefreshArrivalWelcomeCard();
        }

        public void UpdateHelmStatus(float throttlePermille, string emconPosture, SpaceFlightController space = null)
        {
            if (_helmStatusLabel == null) return;
            var sp = space ?? _boundSpaceStage;
            bool isWrecked = sp != null && sp.IsHullWrecked;
            int pct = isWrecked ? 0 : Mathf.RoundToInt(Mathf.Clamp(throttlePermille, 0f, 1000f) * 0.1f);
            string emNorm = string.IsNullOrEmpty(emconPosture) ? "standard" : emconPosture.Trim().ToLowerInvariant();
            string em = string.IsNullOrEmpty(emconPosture) ? "STD" : emconPosture.ToUpperInvariant();
            string etaPrefix = (_boundTradeState != null && _boundTradeState.HasActiveVoyage)
                ? $"{_boundTradeState.FormatCompactVoyageEta()} | "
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

        private Button ResolveDockingButtonForTests(string key) => (key ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "brake" => _dockBrakeBtn,
            "damp" => _dockDampBtn,
            "assist" => _dockAssistBtn,
            "abort" => _dockAbortBtn,
            _ => null
        };

        public bool GetDockingButtonInteractableForTests(string key)
        {
            var btn = ResolveDockingButtonForTests(key);
            return btn != null && btn.interactable;
        }

        public string GetDockingButtonLabelForTests(string key)
        {
            var btn = ResolveDockingButtonForTests(key);
            var lbl = btn != null ? btn.GetComponentInChildren<Text>() : null;
            return lbl != null ? lbl.text : string.Empty;
        }

        public void ClickDockingButtonForTests(string key)
        {
            var btn = ResolveDockingButtonForTests(key);
            if (btn != null && btn.interactable)
                btn.onClick.Invoke();
        }

        private void HandleBoundTradeStateChanged()
        {
            RefreshTradeTerminal();
            RefreshQuestTopBadgeAndRoomBanner();
            if (_quickActionsContainer != null && _lastQuickActionKey != null && _lastQuickActionSeated.HasValue)
            {
                RefreshContextualQuickActions(_lastQuickActionKey, _lastQuickActionSeated.Value);
            }
        }

        public void BindTradeState(TacSimTradeAndShipState state)
        {
            if (_boundTradeState != null)
            {
                _boundTradeState.OnStateChanged -= HandleBoundTradeStateChanged;
                _boundTradeState.OnTradeDeltasDetected -= HandleBoundTradeDeltasDetected;
            }
            _boundTradeState = state;
            QuestJournal?.BindTradeState(state);
            Overlays?.BindTradeState(state);
            GroundChart?.BindTradeState(state);
            SolarMap?.BindTradeState(state);
            OpsDirectory?.BindTradeState(state);
            CharacterSheet?.BindTradeState(state);
            InventoryModal?.BindTradeState(state);
            _lastListingsSignature = null;
            _listingRowQuantities.Clear();
            if (_boundTradeState != null)
            {
                _boundTradeState.OnStateChanged += HandleBoundTradeStateChanged;
                _boundTradeState.OnTradeDeltasDetected += HandleBoundTradeDeltasDetected;
            }
            SelectTradeQuantityPreset(0, 1);
            SelectDestinationPort(CorridorDestinationIndex("stickney"), "stickney");
        }

        public void BindSpaceStage(SpaceFlightController space)
        {
            _boundSpaceStage = space;
            SolarMap?.BindSpaceStage(space);
            GroundChart?.BindSpaceStage(space);
            QuestJournal?.BindSpaceStage(space);
            InventoryModal?.BindSpaceStage(space);
            if (_lastQuickActionSeated.HasValue)
                RefreshContextualQuickActions(_lastQuickActionKey, _lastQuickActionSeated.Value);
        }

        private bool IsSailingPlanBlocked(out string blockedLabel)
        {
            if (_boundSpaceStage != null && _boundSpaceStage.IsHullWrecked)
            {
                blockedLabel = "Hull Wrecked";
                return true;
            }
            if (_boundSpaceStage != null && _boundSpaceStage.IsDockingActive)
            {
                blockedLabel = "Docking Active";
                return true;
            }
            blockedLabel = string.Empty;
            return false;
        }

        private bool IsSailingUndockBlocked(out string blockedLabel)
        {
            if (IsSailingPlanBlocked(out blockedLabel))
                return true;
            if (_boundTradeState != null && _boundTradeState.HasActiveVoyage)
            {
                blockedLabel = "Under Way";
                return true;
            }
            blockedLabel = string.Empty;
            return false;
        }

        private void HandleBoundTradeDeltasDetected(IReadOnlyList<TradeStateDelta> deltas)
        {
            if (deltas == null || deltas.Count == 0 || FloatingCallouts == null)
                return;
            int shown = Math.Min(deltas.Count, 5);
            for (int i = 0; i < shown; i++)
            {
                var d = deltas[i];
                Color col;
                if (d.Kind == TradeStateDeltaKind.Credits)
                    col = d.IsPositive ? new Color(0.38f, 1.0f, 0.64f, 1f) : new Color(1.0f, 0.72f, 0.36f, 1f);
                else if (d.Kind == TradeStateDeltaKind.Cargo)
                    col = d.IsPositive ? new Color(0.45f, 0.92f, 1.0f, 1f) : new Color(0.95f, 0.76f, 0.45f, 1f);
                else
                    col = d.IsPositive ? new Color(0.68f, 0.98f, 0.72f, 1f) : new Color(0.92f, 0.68f, 0.42f, 1f);
                FloatingCallouts.ShowCallout(d.FormattedText, col, durationSec: 2.5f);
            }
        }

        public void OpenTradeAndSailingModal(string header, bool openSailingTab)
        {
            if (_tradePanel == null) return;
            CloseDetailModal(cancelServerRequest: true);
            _tradePanel.SetActive(true);
            _tradePanel.transform.SetAsLastSibling();
            if (_tradeHeaderText != null && !string.IsNullOrEmpty(header))
                _tradeHeaderText.text = header;
            _lastListingsSignature = null;
            if (!openSailingTab && _boundTradeState != null && QuestJournal != null &&
                QuestJournal.TryResolveContextualTradeNeed(_boundTradeState, out var qNeed, out _) &&
                qNeed.WantsBuy && qNeed.TargetQuantity > 0)
            {
                int held = _boundTradeState.GetHoldCommodityQuantity(qNeed.CommoditySlug);
                int remaining = Mathf.Max(1, qNeed.TargetQuantity - held);
                if (remaining > 0)
                    SelectCustomTradeQuantity(remaining);
            }
            SwitchTradeTab(openSailingTab);
            RefreshTradeTerminal();
            if (!openSailingTab && _listingsScrollRect != null)
                _listingsScrollRect.verticalNormalizedPosition = 1f;
        }

        /// <summary>
        /// Opens the Exchange directly from a vendor NPC interaction, pre-filtering to BUY/SELL
        /// and pre-selecting the exact needed lot quantity so the player hits BUY once and is done.
        /// </summary>
        public void OpenVendorShopModal(string vendorHeader, ExchangeListingFilter defaultFilter, int suggestedQty = 0)
        {
            if (_tradePanel == null) return;
            CloseDetailModal(cancelServerRequest: true);
            _tradePanel.SetActive(true);
            _tradePanel.transform.SetAsLastSibling();
            if (_tradeHeaderText != null && !string.IsNullOrEmpty(vendorHeader))
                _tradeHeaderText.text = vendorHeader;
            _lastListingsSignature = null;
            if (suggestedQty > 0)
                SelectCustomTradeQuantity(suggestedQty);
            ResetExchangeSearchFilters(rebuild: false);
            SelectExchangeListingFilter(defaultFilter);
            SwitchTradeTab(sailingTab: false);
            RefreshTradeTerminal();
            if (_listingsScrollRect != null)
                _listingsScrollRect.verticalNormalizedPosition = 1f;
        }

        public void SelectCustomTradeQuantity(int qty)
        {
            int safeQty = Mathf.Max(1, qty);
            int matchedIdx = safeQty == 1 ? 0 : (safeQty == 5 ? 1 : (safeQty == 10 ? 2 : (safeQty == 25 ? 3 : -1)));
            SelectTradeQuantityPreset(matchedIdx, safeQty);
        }

        private void SwitchTradeTab(bool sailingTab)
        {
            SwitchTradeTerminalTab(sailingTab ? TradeTerminalTab.Sailing : TradeTerminalTab.Exchange, autoQuery: false);
        }

        private string ResolveActiveQuestStepTag()
        {
            if (QuestJournal == null) return string.Empty;
            var tracked = QuestJournal.GetTrackedActiveQuest();
            int step = tracked != null ? TacSimQuestJournal.GuidedStepNumber(tracked.Key) : 0;
            if (step <= 0 && QuestJournal.TryGetNextGuidedOffer(out var nextOffer))
                step = nextOffer.Step;
            return step > 0 ? $"[Step {step}/7]" : string.Empty;
        }

        private void RefreshEconomyPanelsQuestGuidance()
        {
            if (EconomyPanels == null || QuestJournal == null) return;
            string tradeSlug = string.Empty;
            string tradeTitle = string.Empty;
            if (QuestJournal.TryResolveContextualTradeNeed(_boundTradeState, out var need, out _))
            {
                tradeSlug = need.CommoditySlug;
                tradeTitle = need.QuestTitle;
            }
            string coopLabel = string.Empty;
            string coopCmd = string.Empty;
            string refitSummary = string.Empty;
            bool refitReady = false;
            var active = QuestJournal.GetTrackedActiveQuest();
            if (active != null &&
                QuestJournal.TryGetSuggestedCommand(active, out string sugLbl, out string sugCmd) &&
                sugCmd.StartsWith("+coop/refit", StringComparison.OrdinalIgnoreCase))
            {
                coopLabel = sugLbl;
                coopCmd = sugCmd;
                QuestJournal.TryGetQuestHoldReadinessSummary(active, out refitSummary, out refitReady);
            }
            bool hasMining = QuestJournal.TryGetActiveSurfaceMiningStatus(out var miningStatus);
            bool needsRigRecovery = active != null &&
                QuestJournal.TryGetQuestHoldReadinessSummary(active, out string activeHoldSummary, out _) &&
                activeHoldSummary.StartsWith("[RECOVER RIG FIRST]", StringComparison.Ordinal);
            string recoverRigSummary = string.Empty;
            if (needsRigRecovery)
            {
                string oreName = hasMining && !string.IsNullOrEmpty(miningStatus.TargetOreSlug)
                    ? miningStatus.TargetOreSlug.Replace('_', ' ')
                    : "ore";
                recoverRigSummary = $"[RECOVER RIG FIRST] Stow mined {oreName} before turn-in (+tv/1 recover go)";
            }
            string destPortLabel = QuestJournal.TryGetActiveDestinationPort(out var destHint)
                ? destHint.PortLabel
                : string.Empty;
            string readyTurnInSummary = string.Empty;
            string readyTurnInCommand = string.Empty;
            bool readyTurnInWayfinder = false;
            string readyTurnInStepTag = null;
            if (!needsRigRecovery && string.IsNullOrEmpty(coopCmd) && active != null && (active.CanFinishNow || active.ReadyToFinish))
            {
                string npcName = string.IsNullOrEmpty(active.TurnInName) ? "quest contact" : active.TurnInName;
                if (active.CanFinishNow && !string.IsNullOrEmpty(active.FinishCmd))
                {
                    readyTurnInSummary = $"[QUEST READY] {active.Title} — Ready to turn in to {npcName} here";
                    readyTurnInCommand = active.FinishCmd;
                }
                else
                {
                    string roomPart = string.IsNullOrEmpty(active.NextRoomName) ? string.Empty : $" ({active.NextRoomName})";
                    readyTurnInSummary = $"[QUEST READY] {active.Title} — Return to {npcName}{roomPart}";
                    readyTurnInWayfinder = true;
                }
            }
            else if (!needsRigRecovery && string.IsNullOrEmpty(coopCmd))
            {
                var secReady = QuestJournal.FindSecondaryReadyTurnInQuest();
                if (secReady != null)
                {
                    string npcName = string.IsNullOrEmpty(secReady.TurnInName) ? "quest contact" : secReady.TurnInName;
                    readyTurnInSummary = $"[QUEST READY] {secReady.Title} — Ready to turn in to {npcName} here";
                    readyTurnInCommand = secReady.FinishCmd;
                    int secStep = TacSimQuestJournal.GuidedStepNumber(secReady.Key);
                    readyTurnInStepTag = secStep > 0 ? $"[Step {secStep}/7]" : string.Empty;
                }
            }
            bool tourMastered = QuestJournal.TryGetGuidedTourProgress(out _, out _, out _, out bool allDone) && allDone;
            EconomyPanels.ApplyQuestGuidance(
                tradeSlug,
                tradeTitle,
                coopLabel,
                coopCmd,
                refitSummary,
                refitReady,
                questDestPortLabel: destPortLabel,
                hasSurfaceMiningQuest: hasMining,
                questStepTag: ResolveActiveQuestStepTag(),
                readyTurnInSummary: readyTurnInSummary,
                readyTurnInCommand: readyTurnInCommand,
                readyTurnInWayfinder: readyTurnInWayfinder,
                guidedTourMastered: tourMastered,
                recoverRigSummary: recoverRigSummary,
                readyTurnInStepTag: readyTurnInStepTag);
        }

        private void RefreshTradeHelpLabel()
        {
            if (_tradeHelpBtnLabel != null)
                _tradeHelpBtnLabel.text = $"HELP: {TacSimEconomyPanels.HelpPageFor(ActiveTradeTab).ToUpperInvariant()}";
        }

        public void SwitchTradeTerminalTab(TradeTerminalTab tab, bool autoQuery = true)
        {
            ActiveTradeTab = tab;
            RefreshTradeHelpLabel();
            if (_tradeHelpView != null) _tradeHelpView.SetActive(false);
            _tradeSailingTabActive = tab == TradeTerminalTab.Sailing;
            EconomyPanels?.DisarmConfirm();
            _twice.Disarm();
            RefreshEconomyPanelsQuestGuidance();
            if (_exchangeTabBody != null) _exchangeTabBody.SetActive(tab == TradeTerminalTab.Exchange);
            if (EconomyPanels?.HistoryTabBody != null) EconomyPanels.HistoryTabBody.SetActive(tab == TradeTerminalTab.History);
            if (EconomyPanels?.JobsTabBody != null) EconomyPanels.JobsTabBody.SetActive(tab == TradeTerminalTab.Jobs);
            if (EconomyPanels?.IndustryTabBody != null) EconomyPanels.IndustryTabBody.SetActive(tab == TradeTerminalTab.Industry);
            if (_sailingTabBody != null) _sailingTabBody.SetActive(tab == TradeTerminalTab.Sailing);

            for (int i = 0; i < _tradeTabBtnImages.Count; i++)
            {
                if (_tradeTabBtnImages[i] == null) continue;
                _tradeTabBtnImages[i].color = ((int)tab == i)
                    ? new Color(0.20f, 0.58f, 0.74f, 1f)
                    : new Color(0.11f, 0.22f, 0.32f, 0.9f);
            }

            if (autoQuery)
            {
                if (tab == TradeTerminalTab.History)
                    EconomyPanels?.SelectQuestHistoryCommodityIfAvailable();
                else if (tab == TradeTerminalTab.Jobs)
                    OnCommandSubmitted?.Invoke("+market/jobs");
                else if (tab == TradeTerminalTab.Industry)
                    OnCommandSubmitted?.Invoke("+works");
                else if (tab == TradeTerminalTab.Sailing)
                    OnCommandSubmitted?.Invoke("+ship/orders");
            }

            if (tab == TradeTerminalTab.History || tab == TradeTerminalTab.Jobs || tab == TradeTerminalTab.Industry)
            {
                EconomyPanels?.IngestTabEchoLines(tab, _tabEchoLines[tab]);
                if (tab == TradeTerminalTab.History)
                    EconomyPanels?.RefreshHistoryLiveStrip(_boundTradeState);
                else if (tab == TradeTerminalTab.Jobs)
                    EconomyPanels?.RefreshJobsHaulReadiness(_boundTradeState);
                else if (tab == TradeTerminalTab.Industry)
                    EconomyPanels?.RefreshIndustryMarginStrip(_boundTradeState);
            }
            else if (tab == TradeTerminalTab.Sailing)
            {
                if (TryResolveSailingQuestDestination(out var sailingHint))
                {
                    int qIdx = CorridorDestinationIndex(sailingHint.PortId);
                    if (qIdx >= 0)
                        SelectDestinationPort(qIdx, CorridorDestinations[qIdx].code);
                }
                RefreshSailingQuestGuidance();
                RefreshSailingOutputBox();
            }
            if (tab == TradeTerminalTab.Exchange)
                _lastListingsSignature = null;
            RefreshTradeTerminal();
            if (tab == TradeTerminalTab.Exchange && _listingsScrollRect != null)
                _listingsScrollRect.verticalNormalizedPosition = 1f;
        }

        public void SelectExchangeListingFilter(ExchangeListingFilter filter)
        {
            _exchangeListingFilter = filter;
            RefreshExchangeFilterVisuals();
            _lastListingsSignature = null;
            if (_tradePanel != null && _tradePanel.activeSelf)
                RebuildListingCards();
            else if (_boundTradeState != null)
                RebuildListingCards();
            if (_listingsScrollRect != null)
                _listingsScrollRect.verticalNormalizedPosition = 1f;
        }

        /// <summary>
        /// The advisor names these commands on its buttons. Their desks read the feeds now, so the button opens the desk and sends
        /// nothing.
        /// </summary>
        private bool ShowMovedDesk(string command)
        {
            var words = (command ?? string.Empty).Split(' ');
            switch (words[0])
            {
                case "+debts":
                case "+market/mine":
                case "+market/orders":
                    break;
                case "+market/history":
                case "+market/depth":
                    if (words.Length < 2) return false;
                    EconomyPanels.SelectDepthVenue(words.Length > 2 && words[2].StartsWith("market=", StringComparison.Ordinal) ? words[2].Substring(7) : string.Empty);
                    EconomyPanels.ShowGood(words[1].StartsWith("tacsim:", StringComparison.Ordinal) ? words[1].Substring(7) : words[1]);
                    break;
                default:
                    return false;
            }
            SwitchTradeTerminalTab(TradeTerminalTab.History, autoQuery: false);
            return true;
        }

        public void JumpFromHistoryToExchange(string goodCode, bool preferSellBids = false)
        {
            string normalized = (goodCode ?? string.Empty).Trim();
            _exchangeOnlyInHold = false;
            _exchangeOnlyProfitable = false;
            _exchangeSpreadsFromHereOnly = false;
            RefreshExchangeQuickFilterVisuals();
            SwitchTradeTerminalTab(TradeTerminalTab.Exchange, autoQuery: false);
            SelectExchangeListingFilter(preferSellBids ? ExchangeListingFilter.SellBids : ExchangeListingFilter.BuyAsks);
            SetExchangeSearchQuery(normalized);
        }

        public void SetExchangeSearchQuery(string query)
        {
            string normalized = (query ?? string.Empty).Trim();
            _exchangeSearchQuery = normalized;
            if (_exchangeSearchInput != null && _exchangeSearchInput.text != (query ?? string.Empty))
                _exchangeSearchInput.SetTextWithoutNotify(query ?? string.Empty);
            if (_exchangeSearchClearBtn != null)
                _exchangeSearchClearBtn.gameObject.SetActive(!string.IsNullOrEmpty(normalized));
            _lastListingsSignature = null;
            if (_boundTradeState != null)
                RebuildListingCards();
            if (_listingsScrollRect != null)
                _listingsScrollRect.verticalNormalizedPosition = 1f;
        }

        public void SetExchangeOnlyInHold(bool enabled)
        {
            _exchangeOnlyInHold = enabled;
            RefreshExchangeQuickFilterVisuals();
            _lastListingsSignature = null;
            if (_boundTradeState != null)
                RebuildListingCards();
            if (_listingsScrollRect != null)
                _listingsScrollRect.verticalNormalizedPosition = 1f;
        }

        public void SetExchangeOnlyProfitable(bool enabled)
        {
            _exchangeOnlyProfitable = enabled;
            RefreshExchangeQuickFilterVisuals();
            _lastListingsSignature = null;
            if (_boundTradeState != null)
                RebuildListingCards();
            if (_listingsScrollRect != null)
                _listingsScrollRect.verticalNormalizedPosition = 1f;
        }

        public void SetExchangeSpreadsFromHereOnly(bool enabled)
        {
            _exchangeSpreadsFromHereOnly = enabled;
            RefreshExchangeQuickFilterVisuals();
            _lastListingsSignature = null;
            if (_boundTradeState != null)
                RebuildListingCards();
            if (_listingsScrollRect != null)
                _listingsScrollRect.verticalNormalizedPosition = 1f;
        }

        public void ResetExchangeSearchFilters(bool rebuild = true)
        {
            _exchangeSearchQuery = string.Empty;
            _exchangeOnlyInHold = false;
            _exchangeOnlyProfitable = false;
            _exchangeSpreadsFromHereOnly = false;
            if (_exchangeSearchInput != null)
                _exchangeSearchInput.SetTextWithoutNotify(string.Empty);
            if (_exchangeSearchClearBtn != null)
                _exchangeSearchClearBtn.gameObject.SetActive(false);
            RefreshExchangeQuickFilterVisuals();
            _lastListingsSignature = null;
            if (rebuild && _boundTradeState != null)
                RebuildListingCards();
        }

        private void RefreshExchangeQuickFilterVisuals()
        {
            bool spreadsActive = _exchangeListingFilter == ExchangeListingFilter.Spreads;
            if (_exchangeQuickInHoldBtn != null)
                _exchangeQuickInHoldBtn.gameObject.SetActive(!spreadsActive);
            if (_exchangeQuickProfitableBtn != null)
                _exchangeQuickProfitableBtn.gameObject.SetActive(!spreadsActive);
            if (_exchangeSpreadsFromHereBtn != null)
                _exchangeSpreadsFromHereBtn.gameObject.SetActive(spreadsActive);
            if (_exchangeQuickInHoldImg != null)
                _exchangeQuickInHoldImg.color = _exchangeOnlyInHold
                    ? new Color(0.18f, 0.50f, 0.68f, 1f)
                    : new Color(0.11f, 0.21f, 0.31f, 0.92f);
            if (_exchangeQuickProfitableImg != null)
                _exchangeQuickProfitableImg.color = _exchangeOnlyProfitable
                    ? new Color(0.14f, 0.54f, 0.36f, 1f)
                    : new Color(0.11f, 0.21f, 0.31f, 0.92f);
            if (_exchangeSpreadsFromHereImg != null)
                _exchangeSpreadsFromHereImg.color = _exchangeSpreadsFromHereOnly
                    ? new Color(0.14f, 0.54f, 0.36f, 1f)
                    : new Color(0.11f, 0.21f, 0.31f, 0.92f);
        }

        private bool MatchesExchangeSearchAndQuickFilters(MarketListingRow row)
        {
            if (row == null || _boundTradeState == null) return false;
            if (!string.IsNullOrEmpty(_exchangeSearchQuery))
            {
                string q = _exchangeSearchQuery;
                string idToken = "#" + row.ListingId.ToString();
                bool textHit =
                    (!string.IsNullOrEmpty(row.ItemName) && row.ItemName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (!string.IsNullOrEmpty(row.GoodCode) && row.GoodCode.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (!string.IsNullOrEmpty(row.VendorName) && row.VendorName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (!string.IsNullOrEmpty(row.Venue) && row.Venue.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    idToken.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    row.ListingId.ToString().IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
                if (!textHit) return false;
            }
            if (_exchangeOnlyInHold)
            {
                int held = Math.Max(
                    _boundTradeState.GetHoldCommodityQuantity(row.GoodCode),
                    _boundTradeState.GetHoldCommodityQuantity(row.ItemName));
                if (held <= 0) return false;
            }
            if (_exchangeOnlyProfitable)
            {
                if (!row.IsWantedBid)
                {
                    string venueForHint = !string.IsNullOrEmpty(_boundTradeState.ActiveVenue) ? _boundTradeState.ActiveVenue : row.Venue;
                    if (!_boundTradeState.TryComputeAskResaleProfit(venueForHint, row, 1, out long projMinor, out _) || projMinor <= 0)
                        return false;
                }
                else
                {
                    if (!row.IsFunded) return false;
                    int held = Math.Max(
                        _boundTradeState.GetHoldCommodityQuantity(row.GoodCode),
                        _boundTradeState.GetHoldCommodityQuantity(row.ItemName));
                    if (held <= 0) return false;
                    if (!_boundTradeState.TryComputeBidProfitPreview(row, 1, out _, out long netMinor, out _, out bool hasBasis) ||
                        !hasBasis || netMinor <= 0)
                        return false;
                }
            }
            return true;
        }

        private void RefreshExchangeFilterVisuals()
        {
            for (int i = 0; i < _exchangeFilterImages.Count; i++)
            {
                if (_exchangeFilterImages[i] == null) continue;
                bool active = i == (int)_exchangeListingFilter;
                Color activeColor = i == (int)ExchangeListingFilter.BuyAsks
                    ? new Color(0.14f, 0.52f, 0.36f, 1f)
                    : (i == (int)ExchangeListingFilter.SellBids
                        ? new Color(0.56f, 0.36f, 0.12f, 1f)
                        : (i == (int)ExchangeListingFilter.Spreads
                            ? new Color(0.14f, 0.48f, 0.58f, 1f)
                            : new Color(0.20f, 0.58f, 0.74f, 1f)));
                _exchangeFilterImages[i].color = active ? activeColor : new Color(0.11f, 0.21f, 0.31f, 0.92f);
            }
            RefreshExchangeQuickFilterVisuals();
        }

        private void UpdateExchangeFilterCounts(int totalCount, int askCount, int bidCount, int spreadCount)
        {
            if (_exchangeFilterLabels.Count >= 3)
            {
                if (_exchangeFilterLabels[0] != null) _exchangeFilterLabels[0].text = $"ALL ({totalCount})";
                if (_exchangeFilterLabels[1] != null) _exchangeFilterLabels[1].text = $"BUY ({askCount})";
                if (_exchangeFilterLabels[2] != null) _exchangeFilterLabels[2].text = $"SELL ({bidCount})";
            }
            if (_exchangeFilterLabels.Count >= 4 && _exchangeFilterLabels[3] != null)
            {
                _exchangeFilterLabels[3].text = $"SPREADS ({spreadCount})";
            }
        }

        private bool PlotCorridorPortFromExchange(string portId)
        {
            if (IsSailingPlanBlocked(out _)) return false;
            if (!MushProtocol.TryValidateSafeCommandToken(portId, out string safePort, maxLen: 48))
                return false;
            int idx = CorridorDestinationIndex(safePort);
            if (idx >= 0) SelectDestinationPort(idx, CorridorDestinations[idx].code);
            else if (_boundTradeState != null) _boundTradeState.SelectedDestinationPort = safePort;
            SwitchTradeTerminalTab(TradeTerminalTab.Sailing, autoQuery: false);
            OnCommandSubmitted?.Invoke($"+ship/plan {safePort}");
            return true;
        }

        public bool TriggerBulletinSpreadActionForTests(int index, bool sellPort)
        {
            if (index < 0 || index >= _spreadCardPool.Count) return false;
            var slot = _spreadCardPool[index];
            if (slot == null || slot.Root == null || !slot.Root.activeSelf) return false;
            var btn = sellPort ? slot.SellPlotButton : slot.PrimaryButton;
            if (btn == null || !btn.gameObject.activeSelf || !btn.interactable) return false;
            btn.onClick.Invoke();
            return true;
        }

        private PooledSpreadCard GetOrCreatePooledSpreadCard(int index)
        {
            while (_spreadCardPool.Count <= index)
            {
                var card = CreatePanel(_listingsContentRoot, $"PooledSpreadCard_{_spreadCardPool.Count}", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, new Color(0.05f, 0.14f, 0.19f, 0.95f));
                var cardRt = card.GetComponent<RectTransform>();
                cardRt.pivot = new Vector2(0.5f, 1f);
                cardRt.sizeDelta = new Vector2(0f, 62f);
                var cardLe = card.AddComponent<LayoutElement>();
                cardLe.minHeight = 62f;
                cardLe.preferredHeight = 62f;
                cardLe.flexibleHeight = 0f;

                var slot = new PooledSpreadCard
                {
                    Root = card,
                    Background = card.GetComponent<Image>()
                };

                var iconObj = new GameObject("Icon", typeof(RectTransform), typeof(Image));
                iconObj.transform.SetParent(card.transform, false);
                SetRect(iconObj.GetComponent<RectTransform>(), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10f, -18f), new Vector2(46f, 18f));
                slot.IconImage = iconObj.GetComponent<Image>();

                slot.TitleText = CreateText(card.transform, string.Empty, 13, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.92f, 0.97f, 1f));
                slot.TitleText.supportRichText = true;
                SetRect(slot.TitleText.rectTransform, new Vector2(0f, 0.5f), new Vector2(1f, 1f), new Vector2(54f, 2f), new Vector2(-334f, -2f));

                slot.SubText = CreateText(card.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.70f, 0.86f, 0.94f));
                slot.SubText.supportRichText = true;
                SetRect(slot.SubText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0.5f), new Vector2(54f, 4f), new Vector2(-334f, -1f));

                slot.LoadPlanButton = CreateButton(card.transform, "LOAD PLAN", new Color(0.18f, 0.48f, 0.42f), () => slot.OnLoadPlanClick?.Invoke());
                SetRect(slot.LoadPlanButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-328f, 10f), new Vector2(-230f, -10f));
                ConfigureTopStripButtonLabel(slot.LoadPlanButton);
                slot.LoadPlanButtonBg = slot.LoadPlanButton.GetComponent<Image>();
                slot.LoadPlanButtonLabel = slot.LoadPlanButton.GetComponentInChildren<Text>();
                slot.LoadPlanButton.gameObject.SetActive(false);

                slot.PrimaryButton = CreateButton(card.transform, "PLOT BUY", new Color(0.14f, 0.50f, 0.36f), () => slot.OnPrimaryClick?.Invoke());
                SetRect(slot.PrimaryButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-224f, 10f), new Vector2(-118f, -10f));
                ConfigureTopStripButtonLabel(slot.PrimaryButton);
                slot.PrimaryButtonBg = slot.PrimaryButton.GetComponent<Image>();
                slot.PrimaryButtonLabel = slot.PrimaryButton.GetComponentInChildren<Text>();

                slot.SellPlotButton = CreateButton(card.transform, "PLOT SELL", new Color(0.18f, 0.44f, 0.62f), () => slot.OnSellPlotClick?.Invoke());
                SetRect(slot.SellPlotButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-112f, 10f), new Vector2(-8f, -10f));
                ConfigureTopStripButtonLabel(slot.SellPlotButton);
                slot.SellPlotButtonBg = slot.SellPlotButton.GetComponent<Image>();
                slot.SellPlotButtonLabel = slot.SellPlotButton.GetComponentInChildren<Text>();

                card.SetActive(false);
                _spreadCardPool.Add(slot);
            }
            return _spreadCardPool[index];
        }

        private void SelectTradeQuantityPreset(int index, int val)
        {
            _listingRowQuantities.Clear();
            if (_boundTradeState != null)
            {
                if (val <= 0)
                {
                    _boundTradeState.SelectedSellAll = true;
                }
                else
                {
                    _boundTradeState.SelectedSellAll = false;
                    _boundTradeState.SelectedTradeQuantity = val;
                }
            }
            for (int i = 0; i < _qtyPresetImages.Count; i++)
            {
                _qtyPresetImages[i].color = (i == index)
                    ? new Color(0.22f, 0.66f, 0.88f, 1f)
                    : new Color(0.13f, 0.24f, 0.35f, 0.92f);
            }
            _lastListingsSignature = null;
            if (_tradePanel != null && _tradePanel.activeSelf)
                RebuildListingCards();
        }

        /// <summary>Index of a venue word in <see cref="CorridorDestinations"/>, or -1.</summary>
        public static int CorridorDestinationIndex(string portCode)
        {
            for (int i = 0; i < CorridorDestinations.Length; i++)
            {
                if (string.Equals(CorridorDestinations[i].code, portCode, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            return -1;
        }

        private string ResolveCurrentOriginPortForSailing()
        {
            if (!string.IsNullOrEmpty(_boundTradeState?.ActiveVenue))
                return _boundTradeState.ActiveVenue;
            if (!string.IsNullOrEmpty(_boundTradeState?.AboardDockedPortHint))
                return _boundTradeState.AboardDockedPortHint;
            return SolarMap?.CurrentFrame?.Vantage?.Port ?? string.Empty;
        }

        private void ToggleSailingViaKirkwood()
        {
            if (_boundTradeState == null) return;
            string origin = ResolveCurrentOriginPortForSailing();
            if (!TacSimTradeAndShipState.SupportsKirkwoodViaOption(origin, _boundTradeState.SelectedDestinationPort))
            {
                _boundTradeState.PreferViaKirkwood = false;
            }
            else
            {
                _boundTradeState.PreferViaKirkwood = !_boundTradeState.PreferViaKirkwood;
            }
            RefreshSailingOutputBox();
        }

        private void InvokeSailingCorridorCommand(string verb)
        {
            if ((string.Equals(verb, "+ship/undock", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(verb, "+ship/order depart", StringComparison.OrdinalIgnoreCase)) &&
                IsSailingUndockBlocked(out _))
                return;
            if (string.Equals(verb, "+ship/plan", StringComparison.OrdinalIgnoreCase) &&
                IsSailingPlanBlocked(out _))
                return;
            string dest = _boundTradeState != null && !string.IsNullOrWhiteSpace(_boundTradeState.SelectedDestinationPort)
                ? _boundTradeState.SelectedDestinationPort
                : "stickney";
            bool via = _boundTradeState != null && _boundTradeState.PreferViaKirkwood;
            string origin = ResolveCurrentOriginPortForSailing();
            OnCommandSubmitted?.Invoke(TacSimTradeAndShipState.FormatCorridorSailCommand(verb, dest, via, origin));
        }

        private void SelectDestinationPort(int index, string portCode)
        {
            if (_boundTradeState != null)
            {
                _boundTradeState.SelectedDestinationPort = portCode;
                if (!TacSimTradeAndShipState.SupportsKirkwoodViaOption(ResolveCurrentOriginPortForSailing(), portCode))
                    _boundTradeState.PreferViaKirkwood = false;
            }
            RefreshDestinationPortButtons(index);
            RefreshSailingOutputBox();
            EconomyPanels?.RefreshJobsHaulReadiness(_boundTradeState);
        }

        private int ResolveCurrentVenuePortIndex()
        {
            string curPort = !string.IsNullOrEmpty(_boundTradeState?.ActiveVenue)
                ? _boundTradeState.ActiveVenue
                : (!string.IsNullOrEmpty(_boundTradeState?.AboardDockedPortHint)
                    ? _boundTradeState.AboardDockedPortHint
                    : SolarMap?.CurrentFrame?.Vantage?.Port);
            if (string.IsNullOrWhiteSpace(curPort)) return -1;
            string low = curPort.Trim().ToLowerInvariant();
            for (int i = 0; i < CorridorDestinations.Length; i++)
            {
                if (low == CorridorDestinations[i].code ||
                    low.Contains(CorridorDestinations[i].code, StringComparison.Ordinal) ||
                    CorridorDestinations[i].label.ToLowerInvariant().Contains(low, StringComparison.Ordinal))
                {
                    return i;
                }
            }
            return -1;
        }

        private void RefreshDestinationPortButtons(int selectedIdx)
        {
            CurrentVenuePortIndex = ResolveCurrentVenuePortIndex();
            for (int i = 0; i < _destPortImages.Count; i++)
            {
                if (i == selectedIdx)
                    _destPortImages[i].color = new Color(0.22f, 0.66f, 0.88f, 1f);
                else if (i == HighlightedQuestPortIndex)
                    _destPortImages[i].color = new Color(0.58f, 0.42f, 0.12f, 1f);
                else if (i == CurrentVenuePortIndex)
                    _destPortImages[i].color = new Color(0.16f, 0.36f, 0.46f, 0.96f);
                else
                    _destPortImages[i].color = new Color(0.13f, 0.24f, 0.35f, 0.92f);

                if (i < _destPortTexts.Count && _destPortTexts[i] != null && i < CorridorDestinations.Length)
                {
                    string qPrefix = i == HighlightedQuestPortIndex ? "[Q] " : string.Empty;
                    string hereSuffix = i == CurrentVenuePortIndex ? " [HERE]" : string.Empty;
                    _destPortTexts[i].text = qPrefix + CorridorDestinations[i].label + hereSuffix;
                }
            }
        }

        private bool TryResolveSailingQuestDestination(out QuestDestinationHint hint)
        {
            hint = default;
            if (QuestJournal == null) return false;
            if (QuestJournal.TryGetActiveDestinationPort(out hint))
                return true;
            string curPort = !string.IsNullOrEmpty(_boundTradeState?.ActiveVenue)
                ? _boundTradeState.ActiveVenue
                : (!string.IsNullOrEmpty(_boundTradeState?.AboardDockedPortHint)
                    ? _boundTradeState.AboardDockedPortHint
                    : SolarMap?.CurrentFrame?.Vantage?.Port);
            if (QuestJournal.TryGetNextGuidedOfferDestination(curPort, out hint))
                return true;
            if (QuestJournal.TryGetActiveSurfaceMiningStatus(out var mining))
            {
                if (!mining.MineDone)
                {
                    string ore = string.IsNullOrEmpty(mining.TargetOreSlug)
                        ? "ore"
                        : mining.TargetOreSlug.Replace('_', ' ');
                    hint = new QuestDestinationHint($"Surface Extraction ({ore})", "commons", "Freeport Commons");
                    return true;
                }
                var tracked = QuestJournal.GetTrackedActiveQuest();
                string retSlug = TacSimQuestJournal.InferStationPortFromRoomEntry(tracked?.NextRoomEntry);
                if (string.IsNullOrEmpty(retSlug)) retSlug = "ceres";
                string retLabel = string.Equals(retSlug, "stickney", StringComparison.OrdinalIgnoreCase)
                    ? "Stickney Yards"
                    : "Ceres Freeport";
                hint = new QuestDestinationHint(mining.QuestTitle, retSlug, retLabel);
                return true;
            }
            return false;
        }

        public bool ApplyQuestDestinationPort()
        {
            if (!TryResolveSailingQuestDestination(out var hint))
                return false;
            int idx = CorridorDestinationIndex(hint.PortId);
            if (idx < 0) return false;
            SelectDestinationPort(idx, CorridorDestinations[idx].code);
            RefreshSailingQuestGuidance();
            return true;
        }

        public void JumpFromSailingToExchange()
        {
            SwitchTradeTerminalTab(TradeTerminalTab.Exchange, autoQuery: false);
        }

        public bool TriggerSailingExchangeJumpForTests()
        {
            if (!IsSailingExchangeJumpVisible) return false;
            HandleSailingExchangeJumpClicked();
            return true;
        }

        private void HandleSailingExchangeJumpClicked()
        {
            if (_sailingExchangeJumpIsRecoverRig)
            {
                if (_tradePanel != null) _tradePanel.SetActive(false);
                OnCommandSubmitted?.Invoke("+tv/1 recover go");
                return;
            }
            if (_sailingExchangeJumpIsStepAshore)
            {
                if (IsSailingUndockBlocked(out _)) return;
                if (_tradePanel != null) _tradePanel.SetActive(false);
                OnCommandSubmitted?.Invoke("+ship/leave");
                return;
            }
            JumpFromSailingToExchange();
        }

        public bool TriggerSailingQuestAction()
        {
            switch (_sailingActionMode)
            {
                case SailingQuestActionMode.StepAshore:
                    if (IsSailingUndockBlocked(out _)) return false;
                    if (_tradePanel != null) _tradePanel.SetActive(false);
                    OnCommandSubmitted?.Invoke("+ship/leave");
                    return true;
                case SailingQuestActionMode.OpenExchange:
                    JumpFromSailingToExchange();
                    return true;
                case SailingQuestActionMode.TurnInNow:
                    if (string.IsNullOrEmpty(_sailingTurnInCmd)) return false;
                    string finishCmd = _sailingTurnInCmd;
                    if (_tradePanel != null) _tradePanel.SetActive(false);
                    OnCommandSubmitted?.Invoke(finishCmd);
                    return true;
                case SailingQuestActionMode.Wayfinder:
                    if (_tradePanel != null) _tradePanel.SetActive(false);
                    return QuestJournal != null && QuestJournal.TriggerTrackerWayfinder();
                case SailingQuestActionMode.RecoverRig:
                    if (_tradePanel != null) _tradePanel.SetActive(false);
                    OnCommandSubmitted?.Invoke("+tv/1 recover go");
                    return true;
                default:
                    return ApplyQuestDestinationPort();
            }
        }

        private bool TryResolveExchangeHaulDestination(QuestTradeNeed questNeed, out QuestDestinationHint haulDest)
        {
            haulDest = default;
            if (_boundTradeState == null || QuestJournal == null) return false;
            if (questNeed.WantsBuy || !questNeed.WantsSell) return false;
            if (_boundTradeState.GetHoldCommodityQuantity(questNeed.CommoditySlug) < Mathf.Max(1, questNeed.TargetQuantity))
                return false;
            if (!QuestJournal.TryGetActiveDestinationPort(out haulDest) || string.IsNullOrEmpty(haulDest.PortId))
                return false;
            string curPort = !string.IsNullOrEmpty(_boundTradeState.ActiveVenue)
                ? _boundTradeState.ActiveVenue
                : (!string.IsNullOrEmpty(_boundTradeState.AboardDockedPortHint)
                    ? _boundTradeState.AboardDockedPortHint
                    : _activePortHint);
            int curIdx = CorridorDestinationIndex(curPort);
            int destIdx = CorridorDestinationIndex(haulDest.PortId);
            return curIdx >= 0 && destIdx >= 0 && curIdx != destIdx;
        }

        public bool JumpFromExchangeToQuestSailing()
        {
            SwitchTradeTerminalTab(TradeTerminalTab.Sailing, autoQuery: false);
            return ApplyQuestDestinationPort();
        }

        public void JumpFromExchangeToRefitYard()
        {
            SwitchTradeTerminalTab(TradeTerminalTab.Industry, autoQuery: false);
        }

        public bool TriggerExchangeQuestTurnIn()
        {
            if (_exchangeJumpMode != ExchangeQuestJumpMode.TurnInNow || string.IsNullOrEmpty(_exchangeTurnInCmd))
                return false;
            string cmd = _exchangeTurnInCmd;
            if (_tradePanel != null) _tradePanel.SetActive(false);
            OnCommandSubmitted?.Invoke(cmd);
            return true;
        }

        public bool TriggerExchangeQuestWayfinder()
        {
            if (_exchangeJumpMode != ExchangeQuestJumpMode.TurnInWayfinder || QuestJournal == null)
                return false;
            string roomEntry = _exchangeWayfinderRoomEntry;
            if (_tradePanel != null) _tradePanel.SetActive(false);
            return QuestJournal.TriggerWayfinderToRoom(roomEntry);
        }

        public bool TriggerExchangeQuestRecoverRig()
        {
            if (_exchangeJumpMode != ExchangeQuestJumpMode.RecoverRig)
                return false;
            if (_tradePanel != null) _tradePanel.SetActive(false);
            OnCommandSubmitted?.Invoke("+tv/1 recover go");
            return true;
        }

        private bool IsRestockAsk(MarketListingRow row, bool showSailJump)
        {
            if (!showSailJump || row == null || row.IsWantedBid || _boundTradeState == null)
                return false;
            bool fuelMissing = _boundTradeState.TankTonnes <= 0;
            bool storesMissing = _boundTradeState.StoresCrewDays <= 0;
            if (!fuelMissing && !storesMissing) return false;
            string gCode = row.GoodCode ?? string.Empty;
            string iName = row.ItemName ?? string.Empty;
            if (storesMissing &&
                (gCode.IndexOf("provisions", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 iName.IndexOf("provisions", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                return true;
            }
            if (fuelMissing &&
                (gCode.IndexOf("propellant", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 iName.IndexOf("propellant", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 iName.IndexOf("reaction mass", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                return true;
            }
            return false;
        }

        private bool IsRefitClearBid(MarketListingRow row, QuestRefitHoldReadiness refit)
        {
            if (row == null || !row.IsWantedBid || refit.Ready || _boundTradeState == null)
                return false;
            string gCode = row.GoodCode ?? string.Empty;
            string iName = row.ItemName ?? string.Empty;
            if (gCode.IndexOf("provisions", StringComparison.OrdinalIgnoreCase) >= 0 ||
                gCode.IndexOf("propellant", StringComparison.OrdinalIgnoreCase) >= 0 ||
                iName.IndexOf("provisions", StringComparison.OrdinalIgnoreCase) >= 0 ||
                iName.IndexOf("propellant", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            if (!refit.CargoEmpty)
            {
                if (!string.IsNullOrEmpty(gCode) && _boundTradeState.GetHoldCommodityQuantity(gCode) > 0)
                    return true;
                if (!string.IsNullOrEmpty(iName) && _boundTradeState.GetHoldCommodityQuantity(iName) > 0)
                    return true;
            }
            return false;
        }

        private void RefreshSailingQuestGuidance()
        {
            QuestDestinationHint hint = default;
            bool hasDest = TryResolveSailingQuestDestination(out hint);
            HighlightedQuestPortIndex = hasDest ? CorridorDestinationIndex(hint.PortId) : -1;

            string curPort = _boundTradeState != null && !string.IsNullOrEmpty(_boundTradeState.ActiveVenue)
                ? _boundTradeState.ActiveVenue
                : (_boundTradeState != null && !string.IsNullOrEmpty(_boundTradeState.AboardDockedPortHint)
                    ? _boundTradeState.AboardDockedPortHint
                    : _activePortHint);
            int curPortIdx = CorridorDestinationIndex(curPort);
            bool isAboardDocked = _boundTradeState != null && !string.IsNullOrEmpty(_boundTradeState.AboardDockedPortHint);
            string aboardAshoreBlockedLabel = string.Empty;
            bool aboardAshoreBlocked = isAboardDocked && IsSailingUndockBlocked(out aboardAshoreBlockedLabel);
            var tracked = QuestJournal?.GetTrackedActiveQuest();
            bool miningPending = QuestJournal != null &&
                QuestJournal.TryGetActiveSurfaceMiningStatus(out var qMine) && !qMine.MineDone;
            string holdSummary = string.Empty;
            bool hasHoldSummary = QuestJournal != null && tracked != null &&
                QuestJournal.TryGetQuestHoldReadinessSummary(tracked, out holdSummary, out _);
            bool needsRigRecovery = hasHoldSummary && holdSummary.StartsWith("[RECOVER RIG FIRST]", StringComparison.Ordinal);
            bool oreHoldReady = hasHoldSummary && holdSummary.StartsWith("[ORE HOLD READY]", StringComparison.Ordinal);
            bool arrivedAtDest = hasDest && curPortIdx >= 0 && curPortIdx == HighlightedQuestPortIndex && !miningPending && !needsRigRecovery && !aboardAshoreBlocked;

            _sailingActionMode = SailingQuestActionMode.SelectPort;
            _sailingTurnInCmd = string.Empty;
            QuestSailingPreflightReadiness preflight = default;
            bool hasPreflight = !arrivedAtDest && !needsRigRecovery && hasDest && _boundTradeState != null &&
                QuestJournal.TryGetSailingPreflightReadiness(_boundTradeState, out preflight);
            SailingPreflightSummarySnapshot = hasPreflight ? preflight.FormatInlineSummary() : string.Empty;

            bool isSurfacePad = TacSimQuestJournal.IsSurfaceLandingPadPort(curPort);
            bool preflightBlocked = !arrivedAtDest && !needsRigRecovery && hasPreflight && !preflight.Stocked;
            bool missingMinedOreOnly = preflightBlocked &&
                !preflight.CargoOk &&
                !preflight.CargoNeedsBuy &&
                preflight.PropellantOk &&
                preflight.ProvisionsOk;
            bool showExchangeJump = preflightBlocked && (!isSurfacePad || (!preflight.CargoOk && !preflight.CargoNeedsBuy)) && !(isAboardDocked && !missingMinedOreOnly && aboardAshoreBlocked);
            _sailingExchangeJumpIsRecoverRig = showExchangeJump && missingMinedOreOnly;
            _sailingExchangeJumpIsStepAshore = showExchangeJump && !missingMinedOreOnly && isAboardDocked;
            if (_sailingExchangeJumpBtn != null)
                _sailingExchangeJumpBtn.gameObject.SetActive(showExchangeJump);
            if (_sailingExchangeJumpBtnLbl != null)
                _sailingExchangeJumpBtnLbl.text = _sailingExchangeJumpIsRecoverRig
                    ? "RECOVER RIG"
                    : (_sailingExchangeJumpIsStepAshore ? "STEP ASHORE" : "EXCHANGE");

            if (_sailingQuestBanner != null)
                _sailingQuestBanner.SetActive(hasDest);
            if (hasDest)
            {
                Color panelBg;
                Color accentCol;
                Color textCol;
                Color btnCol;
                if (needsRigRecovery)
                {
                    panelBg = new Color(0.34f, 0.10f, 0.10f, 0.96f);
                    accentCol = new Color(1.0f, 0.47f, 0.40f, 1f);
                    textCol = new Color(1.0f, 0.72f, 0.68f);
                    btnCol = new Color(0.68f, 0.22f, 0.20f);
                }
                else if (arrivedAtDest || oreHoldReady)
                {
                    panelBg = new Color(0.06f, 0.24f, 0.16f, 0.96f);
                    accentCol = new Color(0.33f, 0.93f, 0.60f, 1f);
                    textCol = new Color(0.72f, 0.98f, 0.84f);
                    btnCol = new Color(0.14f, 0.52f, 0.34f);
                }
                else
                {
                    panelBg = new Color(0.24f, 0.18f, 0.05f, 0.96f);
                    accentCol = new Color(1f, 0.84f, 0.24f, 1f);
                    textCol = new Color(1f, 0.90f, 0.45f);
                    btnCol = new Color(0.56f, 0.40f, 0.10f);
                }
                if (_sailingQuestBannerImg != null) _sailingQuestBannerImg.color = panelBg;
                if (_sailingQuestAccentImg != null) _sailingQuestAccentImg.color = accentCol;
                if (_sailingQuestBannerText != null) _sailingQuestBannerText.color = textCol;
                if (_sailingQuestActionBtn != null)
                {
                    var actImg = _sailingQuestActionBtn.GetComponent<Image>();
                    if (actImg != null) actImg.color = btnCol;
                }
            }
            if (hasDest && _sailingQuestBannerText != null)
            {
                SetRect(_sailingQuestBannerText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f),
                    new Vector2(10f, 0f), new Vector2(showExchangeJump ? -270f : -180f, 0f));
                string stepTag = ResolveActiveQuestStepTag();
                string stepSuffix = string.IsNullOrEmpty(stepTag) ? string.Empty : $" {stepTag}";
                if (needsRigRecovery)
                {
                    _sailingActionMode = SailingQuestActionMode.RecoverRig;
                    if (_sailingQuestActionBtnLbl != null) _sailingQuestActionBtnLbl.text = "RECOVER RIG";
                    _sailingQuestBannerText.text = $"[RECOVER RIG FIRST] Stow mined ore (+tv/1 recover go) before returning to {hint.PortLabel.ToUpperInvariant()}{stepSuffix}";
                }
                else if (arrivedAtDest)
                {
                    if (isAboardDocked)
                    {
                        _sailingActionMode = SailingQuestActionMode.StepAshore;
                        if (_sailingQuestActionBtnLbl != null) _sailingQuestActionBtnLbl.text = "STEP ASHORE";
                        _sailingQuestBannerText.text = $"[QUEST ARRIVED] DOCKED AT {hint.PortLabel.ToUpperInvariant()} — Step ashore (+ship/leave){stepSuffix}";
                    }
                    else if (tracked != null && tracked.CanFinishNow && !string.IsNullOrEmpty(tracked.FinishCmd))
                    {
                        _sailingActionMode = SailingQuestActionMode.TurnInNow;
                        _sailingTurnInCmd = tracked.FinishCmd;
                        string npc = string.IsNullOrEmpty(tracked.TurnInName) ? "quest contact" : tracked.TurnInName;
                        if (_sailingQuestActionBtnLbl != null) _sailingQuestActionBtnLbl.text = "TURN IN (?)";
                        _sailingQuestBannerText.text = $"[QUEST ARRIVED] AT {hint.PortLabel.ToUpperInvariant()} — Turn in to {npc} here{stepSuffix}";
                    }
                    else if (tracked != null && tracked.ReadyToFinish)
                    {
                        _sailingActionMode = SailingQuestActionMode.Wayfinder;
                        string npc = string.IsNullOrEmpty(tracked.TurnInName) ? "quest contact" : tracked.TurnInName;
                        string roomPart = string.IsNullOrEmpty(tracked.NextRoomName) ? string.Empty : $" ({tracked.NextRoomName})";
                        if (_sailingQuestActionBtnLbl != null) _sailingQuestActionBtnLbl.text = "WAYFINDER";
                        _sailingQuestBannerText.text = $"[QUEST ARRIVED] AT {hint.PortLabel.ToUpperInvariant()} — Return to {npc}{roomPart}{stepSuffix}";
                    }
                    else if (QuestJournal != null && QuestJournal.TryResolveContextualTradeNeed(_boundTradeState, out var need, out _))
                    {
                        _sailingActionMode = SailingQuestActionMode.OpenExchange;
                        string verb = need.WantsSell ? "Sell" : "Buy";
                        string itemLabel = need.CommoditySlug.Replace('_', ' ').ToUpperInvariant();
                        if (_sailingQuestActionBtnLbl != null) _sailingQuestActionBtnLbl.text = "OPEN EXCHANGE";
                        _sailingQuestBannerText.text = $"[QUEST ARRIVED] AT {hint.PortLabel.ToUpperInvariant()} — {verb} {need.TargetQuantity} × {itemLabel} at Exchange{stepSuffix}";
                    }
                    else
                    {
                        _sailingActionMode = SailingQuestActionMode.Wayfinder;
                        if (_sailingQuestActionBtnLbl != null) _sailingQuestActionBtnLbl.text = "WAYFINDER";
                        _sailingQuestBannerText.text = $"[QUEST ARRIVED] AT {hint.PortLabel.ToUpperInvariant()} — {hint.QuestTitle}{stepSuffix}";
                    }
                }
                else
                {
                    if (_sailingQuestActionBtnLbl != null) _sailingQuestActionBtnLbl.text = "SELECT QUEST PORT";
                    string leadTag = oreHoldReady ? "[ORE HOLD READY] Return" : "[QUEST] Dest";
                    string restockSuffix = string.Empty;
                    if (preflightBlocked)
                    {
                        QuestTradeNeed originRestock = default;
                        bool hasOriginRestock = QuestJournal != null &&
                            QuestJournal.TryGetOriginPortRestockNeed(tracked, out originRestock, curPort);
                        if (!preflight.CargoOk && !preflight.CargoNeedsBuy && !hasOriginRestock)
                        {
                            restockSuffix = $"  |  Stow/mine {preflight.CargoLabel} (+tv/1 recover go or +chart/ground)";
                        }
                        else if (isSurfacePad)
                        {
                            restockSuffix = $"  |  Surface pad (no market) — return to {hint.PortLabel} to restock";
                        }
                        else if (isAboardDocked)
                        {
                            if (aboardAshoreBlocked)
                            {
                                restockSuffix = $"  |  {aboardAshoreBlockedLabel} — restock unavailable";
                            }
                            else
                            {
                                restockSuffix = hasOriginRestock && !string.IsNullOrEmpty(originRestock.RoomName)
                                    ? $"  |  Step ashore (+ship/leave) -> {originRestock.RoomName}"
                                    : (!preflight.CargoOk
                                        ? $"  |  Step ashore (+ship/leave) -> buy {preflight.CargoLabel}"
                                        : "  |  Step ashore (+ship/leave) to restock");
                            }
                        }
                        else if (hasOriginRestock && !string.IsNullOrEmpty(originRestock.RoomName))
                        {
                            restockSuffix = $"  |  Restock {originRestock.CommoditySlug} at {originRestock.RoomName}";
                        }
                        else if (!preflight.CargoOk)
                        {
                            restockSuffix = $"  |  Buy {preflight.CargoLabel} before undocking";
                        }
                    }
                    _sailingQuestBannerText.text = hasPreflight
                        ? $"{leadTag}: {hint.PortLabel.ToUpperInvariant()}  |  {SailingPreflightSummarySnapshot}{restockSuffix}{stepSuffix}"
                        : (oreHoldReady
                            ? $"[ORE HOLD READY] Return: {hint.PortLabel.ToUpperInvariant()} — {hint.QuestTitle}{stepSuffix}"
                            : $"[QUEST] Destination: {hint.PortLabel.ToUpperInvariant()} — {hint.QuestTitle}{stepSuffix}");
                }
            }

            float shift = hasDest ? -32f : 0f;
            if (_sailingOrderRow1Rect != null)
            {
                _sailingOrderRow1Rect.offsetMin = new Vector2(0f, -88f + shift);
                _sailingOrderRow1Rect.offsetMax = new Vector2(0f, -46f + shift);
            }
            if (_sailingOrderRow2Rect != null)
            {
                _sailingOrderRow2Rect.offsetMin = new Vector2(0f, -136f + shift);
                _sailingOrderRow2Rect.offsetMax = new Vector2(0f, -94f + shift);
            }
            if (_sailingOrderRow3Rect != null)
            {
                _sailingOrderRow3Rect.offsetMin = new Vector2(0f, -176f + shift);
                _sailingOrderRow3Rect.offsetMax = new Vector2(0f, -140f + shift);
            }
            bool showLegPrev = _sailingLegPreviewStrip != null && _sailingLegPreviewStrip.activeSelf;
            if (_sailingLegPreviewRect != null)
            {
                _sailingLegPreviewRect.offsetMin = new Vector2(0f, -212f + shift);
                _sailingLegPreviewRect.offsetMax = new Vector2(0f, -180f + shift);
            }
            if (_sailingOutputViewportRect != null)
            {
                _sailingOutputViewportRect.offsetMax = new Vector2(0f, (showLegPrev ? -218f : -182f) + shift);
            }

            int selIdx = _boundTradeState != null ? CorridorDestinationIndex(_boundTradeState.SelectedDestinationPort) : -1;
            RefreshDestinationPortButtons(selIdx);
        }

        private int GetOrderTradeQty()
        {
            if (_boundTradeState == null) return 25;
            return _boundTradeState.SelectedSellAll ? 50 : Mathf.Max(5, _boundTradeState.SelectedTradeQuantity);
        }

        public string TradeStowageQuestSummarySnapshot { get; private set; } = string.Empty;

        public void RefreshTradeTerminal()
        {
            RefreshTopBarShipVitals();
            RefreshEconomyPanelsQuestGuidance();
            EconomyPanels?.RefreshHistoryLiveStrip(_boundTradeState);
            EconomyPanels?.RefreshJobsHaulReadiness(_boundTradeState);
            EconomyPanels?.RefreshIndustryMarginStrip(_boundTradeState);
            EconomyPanels?.RefreshIndustryCards();
            if (EconomyPanels != null && EconomyPanels.IsPersonalBidOpen) EconomyPanels.RefreshPersonalBidEscrowPreview();
            RefreshSailingLegPreview();
            if (_quickActionsContainer != null &&
                _lastQuickActionKey != null &&
                _lastQuickActionSeated.HasValue)
            {
                ComputeStep6MiningReadiness(out bool curNeedsRec, out bool curOreReady);
                ComputeOriginPortDockedQuickActionState(out bool curRestockBlocked, out bool curDockedBeforeSurf, out var curStepAshore);
                ComputeBerthBoardingReadiness(
                    _lastQuickActionKey,
                    out bool curBerthLowSupplies,
                    out bool curBerthLowFuel,
                    out bool curBerthReady,
                    out string curBerthSummary);
                ComputeDockedInteriorCommercialCues(
                    out int curIntSellCr,
                    out int curIntFuelAdd,
                    out int curIntStoresAdd);
                BerthBoardingSummarySnapshot = curBerthSummary;
                IsBerthLowSuppliesWarning = curBerthLowSupplies;
                if (_lastQuickActionRefitBlocked != ComputeRegistryRefitHoldBlocked() ||
                    _lastQuickActionNeedsRigRecovery != curNeedsRec ||
                    _lastQuickActionOreHoldReady != curOreReady ||
                    _lastQuickActionOriginRestockBlocked != curRestockBlocked ||
                    _lastQuickActionDockedBeforeSurface != curDockedBeforeSurf ||
                    _lastQuickActionStepAshoreReason != curStepAshore ||
                    _lastQuickActionBerthLowSupplies != curBerthLowSupplies ||
                    _lastQuickActionBerthLowFuel != curBerthLowFuel ||
                    _lastQuickActionBerthReady != curBerthReady ||
                    _lastQuickActionInteriorSellCr != curIntSellCr ||
                    _lastQuickActionInteriorFuelAdd != curIntFuelAdd ||
                    _lastQuickActionInteriorStoresAdd != curIntStoresAdd)
                {
                    RefreshContextualQuickActions(_lastQuickActionKey, _lastQuickActionSeated.Value);
                }
            }
            if (_boundTradeState == null || _tradePanel == null || !_tradePanel.activeSelf)
                return;

            if (_tradeCreditsText != null)
                _tradeCreditsText.text = $"CREDITS: {_boundTradeState.CreditsText}";

            QuestTradeNeed qNeed = default;
            bool hasQuestNeed = QuestJournal != null && QuestJournal.TryResolveContextualTradeNeed(_boundTradeState, out qNeed, out _);
            string qGaugeKind = string.Empty;
            int qCurQty = 0;
            int qTargetQty = 1;
            bool qReady = false;
            if (hasQuestNeed)
            {
                qTargetQty = Mathf.Max(1, qNeed.TargetQuantity);
                qCurQty = _boundTradeState.GetHoldCommodityQuantity(qNeed.CommoditySlug);
                qReady = qCurQty >= qTargetQty;
                qGaugeKind = string.Equals(qNeed.CommoditySlug, "propellant", StringComparison.OrdinalIgnoreCase)
                    ? "propellant"
                    : (string.Equals(qNeed.CommoditySlug, "provisions", StringComparison.OrdinalIgnoreCase)
                        ? "provisions"
                        : "cargo");
                string unit = qGaugeKind == "propellant" ? "t" : (qGaugeKind == "provisions" ? "d" : "u");
                string tag = qReady ? "[READY]" : "[QUEST]";
                string itemLabel = qNeed.CommoditySlug.Replace('_', ' ').ToUpperInvariant();
                TradeStowageQuestSummarySnapshot = $"{tag} {itemLabel}: {qCurQty}/{qTargetQty} {unit}";
            }
            else
            {
                TradeStowageQuestSummarySnapshot = string.Empty;
            }

            Color qHighlight = qReady ? new Color(0.26f, 0.90f, 0.58f) : new Color(0.98f, 0.80f, 0.22f);
            string qTagShort = qReady ? " [READY]" : " [Q]";

            string massText = _boundTradeState.HoldMassText +
                (qGaugeKind == "cargo" ? $"{qTagShort} {qCurQty}/{qTargetQty}" : string.Empty);
            UpdateGaugeBar(_massBarFill, _massBarLabel,
                _boundTradeState.HoldMassTonnes / (float)Mathf.Max(1, _boundTradeState.HoldMassLimitTonnes),
                massText,
                qGaugeKind == "cargo" ? qHighlight : new Color(0.22f, 0.72f, 0.95f));

            UpdateGaugeBar(_volBarFill, _volBarLabel,
                _boundTradeState.HoldVolumeM3 / Mathf.Max(1f, _boundTradeState.HoldVolumeLimitM3),
                _boundTradeState.HoldVolumeText,
                new Color(0.32f, 0.85f, 0.65f));

            string tankText = _boundTradeState.TankText +
                (qGaugeKind == "propellant" ? $"{qTagShort} {qCurQty}/{qTargetQty}" : string.Empty);
            UpdateGaugeBar(_tankBarFill, _tankBarLabel,
                _boundTradeState.TankTonnes / (float)Mathf.Max(1, _boundTradeState.TankLimitTonnes),
                tankText,
                qGaugeKind == "propellant" ? qHighlight : new Color(0.92f, 0.58f, 0.18f));

            string storesText = _boundTradeState.StoresText +
                (qGaugeKind == "provisions" ? $"{qTagShort} {qCurQty}/{qTargetQty}" : string.Empty);
            UpdateGaugeBar(_storesBarFill, _storesBarLabel,
                _boundTradeState.StoresCrewDays / (float)Mathf.Max(1, _boundTradeState.StoresLimitCrewDays),
                storesText,
                qGaugeKind == "provisions" ? qHighlight : new Color(0.68f, 0.55f, 0.95f));

            if (!_tradeSailingTabActive)
                RebuildListingCards();
            else
            {
                RefreshSailingQuestGuidance();
                RefreshSailingOutputBox();
            }
        }

        private static void UpdateGaugeBar(Image fill, Text label, float ratio, string text, Color normalColor)
        {
            float clamped = Mathf.Clamp01(ratio);
            if (fill != null)
            {
                fill.rectTransform.anchorMax = new Vector2(clamped, 1f);
                fill.color = clamped >= 0.99f ? new Color(0.95f, 0.28f, 0.24f)
                           : clamped >= 0.80f ? new Color(0.95f, 0.72f, 0.20f)
                           : normalColor;
            }
            if (label != null) label.text = text;
        }

        private int ComputeFreeUnitsForGood(GoodItemDef good)
        {
            if (_boundTradeState == null) return 0;
            if (good == null) return Mathf.Max(0, _boundTradeState.SelectedTradeQuantity);

            if (good.Stowage == "stow.propellant")
                return Mathf.Max(0, _boundTradeState.TankLimitTonnes - _boundTradeState.TankTonnes);
            if (good.Stowage == "stow.provisions")
                return Mathf.Max(0, _boundTradeState.StoresLimitCrewDays - _boundTradeState.StoresCrewDays);

            int freeKg = Mathf.Max(0, (_boundTradeState.HoldMassLimitTonnes - _boundTradeState.HoldMassTonnes) * 1000);
            int freeL = Mathf.Max(0, Mathf.RoundToInt((_boundTradeState.HoldVolumeLimitM3 - _boundTradeState.HoldVolumeM3) * 1000f));

            int byMass = good.MassKgPerUnit > 0 ? freeKg / good.MassKgPerUnit : 999;
            int byVol = good.VolumeLPerUnit > 0 ? freeL / good.VolumeLPerUnit : 999;
            return Mathf.Max(0, Mathf.Min(byMass, byVol));
        }

        private bool TriggerExchangeProfitLoadBuy()
        {
            if (!_hasExchangeProfitLoadPlan || _boundTradeState == null || _exchangeProfitLoadPlan.Ask == null || _exchangeProfitLoadPlan.Quantity <= 0)
                return false;
            return Spend(_exchangeProfitLoadBtnLbl, new List<string> { ProfitLoadBuy() }, _exchangeProfitLoadPlan.TotalCostMinor);
        }

        private string ProfitLoadBuy() => _boundTradeState.FormatOneClickAtomicBuyCommand(
            _exchangeProfitLoadPlan.Ask.ListingId, _exchangeProfitLoadPlan.Quantity, _exchangeProfitLoadPlan.Ask.UnitPriceMinor);

        /// <summary>Until the board has been read again, a purchase is on its way, and its button says so.</summary>
        internal const string SentLabel = "SENT";

        private bool IsTradeOut(string sends) => _boundTradeState != null && _boundTradeState.IsTradeOut(sends);

        /// <summary>Call it after the command, which asks for the board again.</summary>
        private void NoteTradeSent(string sends) => _boundTradeState?.NoteTradeSent(sends);

        /// <summary>A sale goes out on one press, and once: until the board has been read again its button does nothing.</summary>
        private void Sell(MarketListingRow bid, int quantity, bool sellAll)
        {
            string sends = TacSimTradeAndShipState.SellCommandFor(bid, quantity, sellAll);
            if (IsTradeOut(sends)) return;
            OnMarketSellRequested?.Invoke(bid, quantity, sellAll);
            NoteTradeSent(sends);
            RefreshTradeTerminal();
        }

        /// <summary>
        /// Buys on the second press. The first one shows the total (Q-53-7). Several purchases go out in turn, and a refusal
        /// stops the rest.
        /// </summary>
        private bool Spend(Text label, List<string> buys, long totalMinor)
        {
            buys.RemoveAll(string.IsNullOrEmpty);
            string sends = OneAfterAnother(buys);
            if (buys.Count == 0 || IsTradeOut(sends)) return false;
            if (!_twice.PressToPay(sends, FormatTotal(totalMinor), label)) return true;
            if (buys.Count == 1) OnCommandSubmitted?.Invoke(buys[0]);
            else BatchQueue.Enqueue(buys, cmd => OnCommandSubmitted?.Invoke(cmd),
                onComplete: () => OnRefreshTradeRequested?.Invoke(),
                onAbort: (_, _) => OnRefreshTradeRequested?.Invoke());
            OnRefreshTradeRequested?.Invoke();
            NoteTradeSent(sends);
            RefreshTradeTerminal();
            return true;
        }

        /// <summary>A button that spends, after its label at rest was written.</summary>
        private void DrawSpending(Text label, List<string> buys, long totalMinor)
        {
            if (label == null) return;
            buys.RemoveAll(string.IsNullOrEmpty);
            string sends = OneAfterAnother(buys);
            if (IsTradeOut(sends)) label.text = SentLabel;
            else _twice.RedrawnToPay(sends, FormatTotal(totalMinor), label);
        }

        private static string OneAfterAnother(List<string> commands) => string.Join("\n", commands);
        private static string FormatTotal(long minor) => string.Format(CultureInfo.InvariantCulture, "{0:0.00}cr", minor / 100m);

        /// <summary>The purchases that fill what a passage needs.</summary>
        private List<string> TopUpBuys(RouteSupplyTopUpPlan plan, bool fuel, bool stores)
        {
            var buys = new List<string>(2);
            void Add(bool wanted, RouteSupplyTopUpItem item)
            {
                if (wanted && item.Ask != null && item.BuyQuantity > 0)
                    buys.Add(_boundTradeState.FormatOneClickAtomicBuyCommand(item.Ask.ListingId, item.BuyQuantity, item.Ask.UnitPriceMinor));
            }
            Add(fuel && plan.HasFuel, plan.Fuel);
            Add(stores && plan.HasStores, plan.Stores);
            return buys;
        }

        private bool TriggerExchangeProfitLoadPlot()
        {
            if (!_hasExchangeProfitLoadPlan || _boundTradeState == null)
                return false;
            string destId = !string.IsNullOrEmpty(_exchangeProfitLoadPlan.DestinationPortId)
                ? _exchangeProfitLoadPlan.DestinationPortId
                : "stickney";
            int idx = CorridorDestinationIndex(destId);
            if (idx >= 0) SelectDestinationPort(idx, CorridorDestinations[idx].code);
            else _boundTradeState.SelectedDestinationPort = destId;
            SwitchTradeTerminalTab(TradeTerminalTab.Sailing, autoQuery: false);
            OnCommandSubmitted?.Invoke($"+ship/plan {destId}");
            return true;
        }

        private bool TriggerExchangeProfitLoadQueueLoop(bool includeConsumableFill)
        {
            if (!TacSimFeatureSwitches.TradeLoops || !_hasExchangeProfitLoadPlan || _boundTradeState == null || _exchangeProfitLoadPlan.Ask == null)
                return false;
            string destId = !string.IsNullOrEmpty(_exchangeProfitLoadPlan.DestinationPortId)
                ? _exchangeProfitLoadPlan.DestinationPortId
                : "stickney";
            string here = ResolveCurrentOriginPortForSailing();
            var cmds = TacSimEconomyParsers.BuildArbitrageLoopCommands(
                _exchangeProfitLoadPlan.Ask.GoodCode,
                _exchangeProfitLoadPlan.Quantity,
                _exchangeProfitLoadPlan.Ask.UnitPriceMinor,
                destId,
                _exchangeProfitLoadPlan.RemoteUnitBidMinor,
                includeConsumableFill: includeConsumableFill,
                viaKirkwood: false,
                preDepartPortId: TacSimEconomyParsers.DepartureToBuyPort(CurrentSailingPlan(), here, here));
            if (!HasRoomForRun(cmds.Count)) return false;
            int idx = CorridorDestinationIndex(destId);
            if (idx >= 0) SelectDestinationPort(idx, CorridorDestinations[idx].code);
            else _boundTradeState.SelectedDestinationPort = destId;
            SwitchTradeTerminalTab(TradeTerminalTab.Sailing, autoQuery: false);
            return FileSailingOrders(cmds);
        }

        private ParsedSailingPlan CurrentSailingPlan()
        {
            var lines = new List<string>();
            if (_boundTradeState != null)
            {
                lines.AddRange(_boundTradeState.SailingPlanMetaLines);
                lines.AddRange(_boundTradeState.SailingOrderLines);
            }
            lines.AddRange(_tabEchoLines[TradeTerminalTab.Sailing]);
            return TacSimEconomyParsers.ParseSailingPlanLines(lines);
        }

        /// <summary>Whether a run of this many orders can be filed now. It says why when it cannot.</summary>
        private bool HasRoomForRun(int orders)
        {
            if (orders == 0) return false;
            // Orders on their way are not in the plan yet, so the port where it ends is not known.
            if (BatchQueue.IsInFlight)
            {
                ShowTradeNote("Not filed: the orders before these are still on their way. Try again in a moment.");
                return false;
            }
            // A plan that was never read is not an empty one: it can end at another port.
            if (_boundTradeState == null || !_boundTradeState.SailingPlanRead)
            {
                OnCommandSubmitted?.Invoke("+ship/orders");
                ShowTradeNote("Not filed: your sailing plan was not read yet. Try again when it is here.");
                return false;
            }
            int free = CurrentSailingPlan().RemainingSlots;
            if (free >= orders) return true;
            ShowTradeNote($"Not filed: this run needs {orders} orders, and the plan has room for {free}.");
            return false;
        }

        /// <summary>
        /// Files the orders of one press. Each waits until the server has filed the one before it, and a
        /// refusal stops the rest.
        /// </summary>
        private bool FileSailingOrders(List<string> commands)
        {
            if (!HasRoomForRun(commands.Count)) return false;
            BatchQueue.Enqueue(commands, cmd => OnCommandSubmitted?.Invoke(cmd),
                onComplete: () => OnCommandSubmitted?.Invoke("+ship/orders"),
                onAbort: (reason, dropped) =>
                {
                    ShowTradeNote($"Stopped: {reason} Not sent: {dropped}.");
                    OnCommandSubmitted?.Invoke("+ship/orders");
                });
            return true;
        }

        /// <summary>The second press of an entry in the detail window. Closing the window drops it.</summary>
        private TacSimSecondPress _detailTwice;

        /// <summary>The first press asks the server for its price. The second one takes the offer.</summary>
        public void QuoteThenGo(string quote)
        {
            _detailTwice ??= new TacSimSecondPress(() => _modalPanel != null && _modalPanel.activeSelf);
            string go = quote + " go";
            bool second = _detailTwice.Press(go);
            OnCommandSubmitted?.Invoke(second ? go : quote);
            if (!second) ShowTradeNote($"Press again to send: {go}");
        }

        /// <summary>
        /// A purchase or a sale at the price that its button names. The first press says so again, and the second one trades
        /// (Q-53-7).
        /// </summary>
        public void TradeOnSecondPress(string sends, string says, Action trade)
        {
            _detailTwice ??= new TacSimSecondPress(() => _modalPanel != null && _modalPanel.activeSelf);
            if (IsTradeOut(sends)) ShowTradeNote("That is on its way already.");
            else if (!_detailTwice.Press(sends, says)) ShowTradeNote(says);
            else
            {
                trade();
                NoteTradeSent(sends);
            }
        }

        public void ShowTradeNote(string text)
        {
            string rich = $"<color=#FFCC66>{MushProtocol.EscapeUnityRichText(text)}</color>";
            AppendLogLine(rich);
            AppendModalResponseLine(rich);
        }

        private bool TriggerToggleSailingPlanPause()
        {
            if (_lastParsedSailingPlan == null) return false;
            _twice.Disarm();
            bool pausedOrHeld = string.Equals(_lastParsedSailingPlan.PlanState, "paused", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(_lastParsedSailingPlan.PlanState, "held", StringComparison.OrdinalIgnoreCase);
            OnCommandSubmitted?.Invoke(pausedOrHeld ? "+ship/order resume" : "+ship/order pause");
            return true;
        }

        public bool TriggerExchangeRouteTopUpFuel() =>
            _hasExchangeRouteTopUpPlan && _boundTradeState != null &&
            Spend(_exchangeRouteTopUpFuelBtnLbl, TopUpBuys(_exchangeRouteTopUpPlan, true, false), _exchangeRouteTopUpPlan.Fuel.CostMinor);

        public bool TriggerExchangeRouteTopUpStores() =>
            _hasExchangeRouteTopUpPlan && _boundTradeState != null &&
            Spend(_exchangeRouteTopUpStoresBtnLbl, TopUpBuys(_exchangeRouteTopUpPlan, false, true), _exchangeRouteTopUpPlan.Stores.CostMinor);

        public bool TriggerExchangeRouteTopUpAll() =>
            _hasExchangeRouteTopUpPlan && _exchangeRouteTopUpPlan.CanBuyAll && _boundTradeState != null &&
            Spend(_exchangeRouteTopUpAllBtnLbl, TopUpBuys(_exchangeRouteTopUpPlan, true, true), _exchangeRouteTopUpPlan.TotalCostMinor);

        public bool TriggerSailingQuickTopUp()
        {
            if (_sailingQuickTopUpIsStepAshore)
            {
                if (IsSailingUndockBlocked(out _)) return false;
                if (_tradePanel != null) _tradePanel.SetActive(false);
                OnCommandSubmitted?.Invoke("+ship/leave");
                return true;
            }
            if (!_hasSailingQuickTopUpPlan || _boundTradeState == null)
                return false;
            return Spend(_sailingQuickTopUpLbl, SailingTopUpBuys(out long totalMinor), totalMinor);
        }

        /// <summary>Both supplies when the money is there for both, else the first that is short.</summary>
        private List<string> SailingTopUpBuys(out long totalMinor)
        {
            var plan = _sailingQuickTopUpPlan;
            bool fuel = plan.HasFuel, both = plan.CanBuyAll;
            totalMinor = both ? plan.TotalCostMinor : fuel ? plan.Fuel.CostMinor : plan.Stores.CostMinor;
            return TopUpBuys(plan, fuel, both || !fuel);
        }

        private void ResolveExchangeRouteNeeds(
            out string destCode,
            out string destLabel,
            out int needFuelT,
            out int needStoresD)
        {
            destCode = _boundTradeState != null && !string.IsNullOrWhiteSpace(_boundTradeState.SelectedDestinationPort)
                ? _boundTradeState.SelectedDestinationPort
                : "stickney";
            destLabel = string.Empty;
            if (QuestJournal != null && QuestJournal.TryGetActiveDestinationPort(out var qDest) && !string.IsNullOrEmpty(qDest.PortId))
            {
                destCode = qDest.PortId;
                destLabel = qDest.PortLabel;
            }
            var chartRoute = SolarMap?.CurrentFrame?.FindRouteForBodyOrPort(destCode);
            var chartPassage = chartRoute != null ? (chartRoute.Loaded ?? chartRoute.Empty) : null;
            if (chartRoute != null && !string.IsNullOrWhiteSpace(chartRoute.To))
                destLabel = chartRoute.To;
            if (string.IsNullOrWhiteSpace(destLabel))
                destLabel = TacSimTradeAndShipState.FormatArrivalPortDisplayName(destCode);
            needFuelT = chartPassage != null && chartPassage.BurnTonnes > 0.0
                ? Mathf.CeilToInt((float)chartPassage.BurnTonnes)
                : 0;
            needStoresD = chartPassage != null && chartPassage.CrewDays > 0.0
                ? Mathf.CeilToInt((float)chartPassage.CrewDays)
                : 0;
        }

        public bool TriggerExchangeSellCargo()
        {
            if (!_hasExchangeSellCargoOffer || _exchangeSellCargoOffer.Bid == null || _exchangeSellCargoOffer.SellQuantity <= 0)
                return false;
            Sell(
                _exchangeSellCargoOffer.Bid,
                _exchangeSellCargoOffer.SellQuantity,
                _exchangeSellCargoOffer.SellAll);
            return true;
        }

        private static string SellCommand(SellableCargoOffer o) =>
            $"+market/sell {o.Bid.ListingId}={(o.SellAll ? "all" : o.SellQuantity.ToString(CultureInfo.InvariantCulture))}";

        private string SellAllCommands()
        {
            var lines = new List<string>(_exchangeLiquidationOffers.Count);
            foreach (var o in _exchangeLiquidationOffers)
                if (o.Bid != null && o.SellQuantity > 0) lines.Add(SellCommand(o));
            return string.Join("\n", lines);
        }

        private void ShowSellAllWaits(bool waits)
        {
            if (_exchangeSellAllBtnLbl != null)
                _exchangeSellAllBtnLbl.text = waits ? $"CONFIRM SELL ALL ({_exchangeLiquidationOffers.Count})" : _exchangeSellAllRestLabel;
            if (_exchangeSellAllBtnBg != null)
                _exchangeSellAllBtnBg.color = waits ? new Color(0.76f, 0.24f, 0.14f, 1f) : new Color(0.16f, 0.50f, 0.36f, 0.96f);
        }

        public bool TriggerExchangeSellAll()
        {
            if (!IsExchangeSellAllVisible || !IsExchangeSellAllInteractable || _exchangeLiquidationOffers.Count < 2)
                return false;
            bool blocked = (_boundSpaceStage != null && (_boundSpaceStage.IsHullWrecked || _boundSpaceStage.IsDockingActive)) ||
                           (_boundTradeState != null && _boundTradeState.HasActiveVoyage);
            if (blocked) return false;
            string sends = SellAllCommands();
            bool second = _twice.Press(sends, _exchangeSellAllRestLabel, ShowSellAllWaits);
            if (!second) return !string.IsNullOrEmpty(sends);
            // Review B-154: Pace multi-lot Sell All authoritative commands sequentially on server commits.
            var sellCmds = new List<string>(_exchangeLiquidationOffers.Count);
            var offerByCmd = new Dictionary<string, SellableCargoOffer>(StringComparer.Ordinal);
            for (int i = 0; i < _exchangeLiquidationOffers.Count; i++)
            {
                var o = _exchangeLiquidationOffers[i];
                if (o.Bid != null && o.SellQuantity > 0)
                {
                    string key = SellCommand(o);
                    if (!offerByCmd.ContainsKey(key))
                    {
                        offerByCmd[key] = o;
                        sellCmds.Add(key);
                    }
                }
            }
            if (sellCmds.Count == 0) return false;
            BatchQueue.Enqueue(sellCmds, cmd =>
            {
                if (offerByCmd.TryGetValue(cmd, out var offer))
                    OnMarketSellRequested?.Invoke(offer.Bid, offer.SellQuantity, offer.SellAll);
            });
            return true;
        }

        private void ShowRoundTripWaits(bool waits)
        {
            long totalCr = (long)Math.Round(_boundBulletinRoundTrip.CombinedProfitMinor / 100.0, MidpointRounding.AwayFromZero);
            if (_bulletinRoundTripBtnLbl != null)
                _bulletinRoundTripBtnLbl.text = $"{(waits ? "CONFIRM" : "QUEUE")} ROUND-TRIP (+{totalCr}cr)";
            if (_bulletinRoundTripBtnBg != null)
                _bulletinRoundTripBtnBg.color = waits ? new Color(0.72f, 0.28f, 0.14f) : new Color(0.56f, 0.42f, 0.10f);
        }

        public bool TriggerQueueBulletinRoundTrip()
        {
            if (!_hasBulletinRoundTrip || !IsBulletinRoundTripVisible || !IsBulletinRoundTripInteractable)
                return false;
            if (IsSailingPlanBlocked(out _))
                return false;

            var lp = _boundBulletinRoundTrip;
            if (!lp.StartsAtCurrentPort)
                return false;

            var commands = RoundTripCommands();
            if (!HasRoomForRun(commands.Count)) return false;
            if (!_twice.Press(string.Join("\n", commands), string.Empty, ShowRoundTripWaits)) return true;
            SwitchTradeTerminalTab(TradeTerminalTab.Sailing, autoQuery: false);
            return FileSailingOrders(commands);
        }

        /// <summary>Both legs, or nothing when one of them cannot be ordered.</summary>
        private List<string> RoundTripCommands()
        {
            var lp = _boundBulletinRoundTrip;
            var outCmds = TacSimEconomyParsers.BuildArbitrageLoopCommands(
                lp.OutGoodSlug,
                lp.OutQty,
                lp.OutBuyAskMinor,
                lp.PortBId,
                lp.OutSellBidMinor,
                includeConsumableFill: false,
                preDepartPortId: TacSimEconomyParsers.DepartureToBuyPort(CurrentSailingPlan(), lp.PortAId, lp.PortAId));
            var backCmds = TacSimEconomyParsers.BuildArbitrageLoopCommands(
                lp.BackGoodSlug,
                lp.BackQty,
                lp.BackBuyAskMinor,
                lp.PortAId,
                lp.BackSellBidMinor,
                includeConsumableFill: false);
            if (outCmds.Count == 0 || backCmds.Count == 0) return new List<string>();
            outCmds.AddRange(backCmds);
            return outCmds;
        }

        public bool ApplyQuestTradeQuantity()
        {
            if (_boundTradeState == null || QuestJournal == null)
                return false;
            QuestTradeNeed need = default;
            bool hasNeed = QuestJournal.TryResolveContextualTradeNeed(_boundTradeState, out need, out _);
            if (!hasNeed)
            {
                var tracked = QuestJournal.GetTrackedActiveQuest();
                hasNeed = QuestJournal.TryGetOriginPortRestockNeed(tracked, out need);
            }
            if (!hasNeed)
                return false;
            _listingRowQuantities.Clear();
            _boundTradeState.SelectedSellAll = false;
            _boundTradeState.SelectedTradeQuantity = Mathf.Max(1, need.TargetQuantity);
            int[] presets = { 1, 5, 10, 25 };
            int matchIdx = -1;
            for (int i = 0; i < presets.Length; i++)
            {
                if (presets[i] == _boundTradeState.SelectedTradeQuantity)
                {
                    matchIdx = i;
                    break;
                }
            }
            for (int i = 0; i < _qtyPresetImages.Count; i++)
            {
                _qtyPresetImages[i].color = (i == matchIdx)
                    ? new Color(0.22f, 0.66f, 0.88f, 1f)
                    : new Color(0.13f, 0.24f, 0.35f, 0.92f);
            }
            _lastListingsSignature = null;
            if (_tradePanel != null && _tradePanel.activeSelf)
                RebuildListingCards();
            return true;
        }

        private string BuildListingsSignature()
        {
            if (_boundTradeState == null) return string.Empty;
            var sb = new StringBuilder(256);
            sb.Append(_boundTradeState.BoardNotice).Append(_boundTradeState.TradesOut).Append('|')
              .Append(_boundTradeState.Listings.Count).Append('|')
              .Append((int)_exchangeListingFilter).Append('|')
              .Append(_exchangeSearchQuery ?? string.Empty).Append('|')
              .Append(_exchangeOnlyInHold ? '1' : '0').Append('|')
              .Append(_exchangeOnlyProfitable ? '1' : '0').Append('|')
              .Append(_exchangeSpreadsFromHereOnly ? '1' : '0').Append('|')
              .Append(_boundTradeState.BulletinByGood.Count).Append('|')
              .Append(IsSailingPlanBlocked(out _) ? '1' : '0').Append('|')
              .Append(_boundTradeState.SelectedSellAll).Append('|')
              .Append(_boundTradeState.SelectedTradeQuantity).Append('|')
              .Append(_boundTradeState.HoldMassTonnes).Append('/')
              .Append(_boundTradeState.HoldMassLimitTonnes).Append('|')
              .Append(_boundTradeState.HoldVolumeM3.ToString("0.0")).Append('/')
              .Append(_boundTradeState.HoldVolumeLimitM3.ToString("0.0")).Append('|')
              .Append(_boundTradeState.TankTonnes).Append('/')
              .Append(_boundTradeState.TankLimitTonnes).Append('|')
              .Append(_boundTradeState.StoresCrewDays).Append('/')
              .Append(_boundTradeState.StoresLimitCrewDays).Append('|')
              .Append(_boundTradeState.CreditsMinor).Append('|')
              .Append(_boundTradeState.NextAfterListingId ?? 0UL).Append('|')
              .Append(_boundTradeState.ActiveVenue ?? string.Empty).Append('|')
              .Append(_boundTradeState.AboardDockedPortHint ?? string.Empty).Append('|')
              .Append(_activePortHint ?? string.Empty).Append('|')
              .Append(_boundTradeState.CargoLots.Count).Append(':').Append(_boundTradeState.SupplyLots.Count).Append('|')
              .Append(_boundTradeState.BulletinPublishedIcDay);
            foreach (var rq in _listingRowQuantities)
                sb.Append("|RQ:").Append(rq.Key).Append('=').Append(rq.Value);
            for (int cIdx = 0; cIdx < _boundTradeState.CargoLots.Count; cIdx++)
            {
                var lot = _boundTradeState.CargoLots[cIdx];
                if (lot == null) continue;
                sb.Append("|H:").Append(lot.GoodId).Append('=').Append(lot.Quantity)
                  .Append(':').Append(lot.UnitCostMinor ?? -1L);
            }
            sb.Append(_boundTradeState.IsShipDockedHere ? "|HERE" : "|AWAY");
            foreach (var lot in _boundTradeState.DeskStock)
                if (lot != null) sb.Append("|D:").Append(lot.GoodId).Append('=').Append(lot.SellableQuantity);
            ResolveExchangeRouteNeeds(out string sigDestCode, out _, out int sigNeedFuel, out int sigNeedStores);
            sb.Append("|RT:").Append(sigDestCode).Append(':').Append(sigNeedFuel).Append(':').Append(sigNeedStores);
            if (QuestJournal != null && QuestJournal.TryResolveContextualTradeNeed(_boundTradeState, out var qNeed, out var qAllNeeds))
            {
                sb.Append("|Q:").Append(qNeed.CommoditySlug).Append(':').Append(qNeed.TargetQuantity)
                  .Append(':').Append(qNeed.WantsBuy ? 'B' : '-').Append(qNeed.WantsSell ? 'S' : '-')
                  .Append(':').Append(qNeed.QuestTitle).Append(':').Append(qAllNeeds.Count);
            }
            else if (QuestJournal != null && QuestJournal.TryGetRefitHoldReadiness(_boundTradeState, out var qRefit))
            {
                sb.Append("|R:").Append(qRefit.Ready ? '1' : '0')
                  .Append(':').Append(qRefit.CargoTonnes)
                  .Append(':').Append(qRefit.ProvisionsDays);
            }
            else if (QuestJournal != null)
            {
                var qReady = QuestJournal.GetTrackedActiveQuest();
                if (qReady != null &&
                    QuestJournal.TryGetQuestHoldReadinessSummary(qReady, out string sigHold, out _) &&
                    sigHold.StartsWith("[RECOVER RIG FIRST]", StringComparison.Ordinal))
                {
                    sb.Append("|REC:").Append(qReady.Key);
                }
                else if (qReady != null && (qReady.CanFinishNow || qReady.ReadyToFinish))
                {
                    sb.Append("|F:").Append(qReady.Key)
                      .Append(':').Append(qReady.CanFinishNow ? '1' : '0')
                      .Append(':').Append(qReady.FinishCmd ?? string.Empty)
                      .Append(':').Append(qReady.NextRoomName ?? string.Empty);
                }
            }
            var qSecReady = QuestJournal?.FindSecondaryReadyTurnInQuest();
            if (qSecReady != null)
            {
                sb.Append("|SEC:").Append(qSecReady.Key).Append(':').Append(qSecReady.FinishCmd ?? string.Empty);
            }
            for (int i = 0; i < _boundTradeState.Listings.Count; i++)
            {
                var r = _boundTradeState.Listings[i];
                sb.Append(';').Append(r.ListingId).Append(':')
                  .Append(r.Quantity).Append(':')
                  .Append(r.UnitPriceMinor).Append(':')
                  .Append(r.IsWantedBid ? 'B' : 'A').Append(':')
                  .Append(r.IsFunded ? '1' : '0').Append(':')
                  .Append(r.UnitPriceText);
            }
            return sb.ToString();
        }

        public int GetListingEffectiveQuantityForTests(ulong listingId)
        {
            if (_boundTradeState == null) return 1;
            if (_listingRowQuantities.TryGetValue(listingId, out int custom) && custom > 0)
                return custom;
            return Mathf.Max(1, _boundTradeState.SelectedTradeQuantity);
        }

        public void StepListingQuantityForTests(ulong listingId, int delta)
        {
            if (_boundTradeState == null) return;
            var row = _boundTradeState.Listings.Find(r => r.ListingId == listingId);
            int maxQty = ComputeMaxStepperQuantity(row);
            int cur = GetListingEffectiveQuantityForTests(listingId);
            int next = Mathf.Clamp(cur + delta, 1, Mathf.Max(1, maxQty));
            _listingRowQuantities[listingId] = next;
            _lastListingsSignature = null;
            RebuildListingCards();
        }

        public void SetListingMaxQuantityForTests(ulong listingId)
        {
            if (_boundTradeState == null) return;
            var row = _boundTradeState.Listings.Find(r => r.ListingId == listingId);
            int maxQty = ComputeMaxStepperQuantity(row);
            _listingRowQuantities[listingId] = Mathf.Max(1, maxQty);
            _lastListingsSignature = null;
            RebuildListingCards();
        }

        private int ComputeMaxStepperQuantity(MarketListingRow row)
        {
            if (row == null || _boundTradeState == null) return 1;
            if (!row.IsWantedBid)
            {
                var good = _boundTradeState.FindGoodByNameOrCode(row.GoodCode);
                int maxUnits = row.Quantity > 0 ? row.Quantity : 1;
                int freeUnits = ComputeFreeUnitsForGood(good);
                if (freeUnits > 0) maxUnits = Mathf.Min(maxUnits, freeUnits);
                long unitMinor = row.UnitPriceMinor > 0 ? row.UnitPriceMinor : (long)Math.Round(row.UnitPriceMajor * 100m);
                // Review B-199: 0 credits with a known balance clamps stepper max to 1 instead of full listing stock.
                if (_boundTradeState.HasCreditBalance && unitMinor > 0)
                {
                    int afford = (int)Math.Min(int.MaxValue, Math.Max(0L, _boundTradeState.CreditsMinor) / unitMinor);
                    maxUnits = Mathf.Min(maxUnits, Mathf.Max(1, afford));
                }
                return Mathf.Max(1, maxUnits);
            }
            return Mathf.Max(1, Mathf.Min(_boundTradeState.SellableInto(row) ?? 0, row.Quantity));
        }

        private PooledListingCard GetOrCreatePooledListingCard(int index)
        {
            while (_listingCardPool.Count <= index)
            {
                var card = CreatePanel(_listingsContentRoot, $"PooledListingCard_{_listingCardPool.Count}", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, new Color(0.06f, 0.12f, 0.18f, 0.94f));
                var cardRt = card.GetComponent<RectTransform>();
                cardRt.pivot = new Vector2(0.5f, 1f);
                cardRt.sizeDelta = new Vector2(0f, 58f);
                var cardLe = card.AddComponent<LayoutElement>();
                cardLe.minHeight = 58f;
                cardLe.preferredHeight = 58f;
                cardLe.flexibleHeight = 0f;

                var slot = new PooledListingCard
                {
                    Root = card,
                    Background = card.GetComponent<Image>()
                };

                // IMPORTANT: Create primary ActionButton FIRST in child order so GetComponentInChildren<Button>(true)
                // always resolves the BUY / SELL / HOLD FULL button (preserving U-M12 test invariants).
                slot.ActionButton = CreateButton(card.transform, "BUY", new Color(0.14f, 0.52f, 0.36f), () => slot.OnActionClick?.Invoke());
                SetRect(slot.ActionButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-128f, 8f), new Vector2(-8f, -8f));
                slot.ActionButtonBg = slot.ActionButton.GetComponent<Image>();
                slot.ActionButtonLabel = slot.ActionButton.GetComponentInChildren<Text>();
                if (slot.ActionButtonLabel != null)
                {
                    slot.ActionButtonLabel.fontSize = 11;
                    slot.ActionButtonLabel.resizeTextForBestFit = true;
                    slot.ActionButtonLabel.resizeTextMinSize = 9;
                    slot.ActionButtonLabel.resizeTextMaxSize = 12;
                }

                // Inline WoW / Starfield per-row amount stepper: [- ] [ qty ] [ + ] [MAX]
                slot.DecButton = CreateButton(card.transform, "-", new Color(0.13f, 0.24f, 0.36f), () => slot.OnDecClick?.Invoke());
                slot.DecButton.name = "QtyDecBtn";
                SetRect(slot.DecButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-246f, 12f), new Vector2(-222f, -12f));

                var qtyWell = CreatePanel(card.transform, "QtyWell", new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-220f, 12f), new Vector2(-186f, -12f), new Color(0.03f, 0.07f, 0.11f, 0.96f));
                TacSimUiTheme.ApplyInputChrome(qtyWell.GetComponent<Image>(), qtyWell.GetComponent<Image>().color);
                slot.QtyStepText = CreateText(qtyWell.transform, "1", 12, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.92f, 0.98f, 1f));
                SetRect(slot.QtyStepText.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

                slot.IncButton = CreateButton(card.transform, "+", new Color(0.13f, 0.24f, 0.36f), () => slot.OnIncClick?.Invoke());
                slot.IncButton.name = "QtyIncBtn";
                SetRect(slot.IncButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-184f, 12f), new Vector2(-160f, -12f));

                slot.MaxButton = CreateButton(card.transform, "M", new Color(0.16f, 0.32f, 0.44f), () => slot.OnMaxClick?.Invoke());
                slot.MaxButton.name = "QtyMaxBtn";
                SetRect(slot.MaxButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-158f, 12f), new Vector2(-132f, -12f));
                var maxLbl = slot.MaxButton.GetComponentInChildren<Text>();
                if (maxLbl != null) maxLbl.fontSize = 10;

                // Framed commodity icon (`Item Frame.png` + Kalamona Sci-Fi Icon)
                var iconFrameGo = CreatePanel(card.transform, "IconFrame", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(8f, -20f), new Vector2(48f, 20f), new Color(0.09f, 0.17f, 0.26f, 0.96f));
                slot.IconFrame = iconFrameGo.GetComponent<Image>();
                TacSimUiTheme.ApplyItemFrameChrome(slot.IconFrame, slot.IconFrame.color);
                slot.IconFrame.raycastTarget = false;
                var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
                iconGo.transform.SetParent(iconFrameGo.transform, false);
                slot.IconImage = iconGo.GetComponent<Image>();
                slot.IconImage.raycastTarget = false;
                SetRect(slot.IconImage.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 4f), new Vector2(-4f, -4f));

                var txt = CreateText(card.transform, string.Empty, 12, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                txt.supportRichText = true;
                SetRect(txt.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(56f, 2f), new Vector2(-252f, -2f));
                slot.Description = txt;

                card.SetActive(false);
                _listingCardPool.Add(slot);
            }
            return _listingCardPool[index];
        }

        private PooledVendorHoldRow GetOrCreateVendorHoldRow(int index)
        {
            while (_vendorHoldRowPool.Count <= index)
            {
                var row = CreatePanel(_vendorHoldContentRoot, $"VendorHoldRow_{_vendorHoldRowPool.Count}", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, new Color(0.05f, 0.11f, 0.17f, 0.95f));
                var le = row.AddComponent<LayoutElement>();
                le.minHeight = 52f;
                le.preferredHeight = 52f;
                le.flexibleHeight = 0f;

                var slot = new PooledVendorHoldRow
                {
                    Root = row,
                    Background = row.GetComponent<Image>()
                };

                var iconFrameGo = CreatePanel(row.transform, "HoldIconFrame", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(6f, -18f), new Vector2(42f, 18f), new Color(0.09f, 0.17f, 0.26f, 0.96f));
                slot.IconFrame = iconFrameGo.GetComponent<Image>();
                TacSimUiTheme.ApplyItemFrameChrome(slot.IconFrame, slot.IconFrame.color);
                slot.IconFrame.raycastTarget = false;
                var iconGo = new GameObject("HoldIcon", typeof(RectTransform), typeof(Image));
                iconGo.transform.SetParent(iconFrameGo.transform, false);
                slot.IconImage = iconGo.GetComponent<Image>();
                slot.IconImage.raycastTarget = false;
                SetRect(slot.IconImage.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 4f), new Vector2(-4f, -4f));

                slot.InfoText = CreateText(row.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                slot.InfoText.supportRichText = true;
                SetRect(slot.InfoText.rectTransform, Vector2.zero, Vector2.one, new Vector2(48f, 2f), new Vector2(-104f, -2f));

                slot.SellOneButton = CreateButton(row.transform, "SELL 1", new Color(0.56f, 0.36f, 0.12f), () => slot.OnSellOne?.Invoke());
                SetRect(slot.SellOneButton.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 1f), new Vector2(-100f, 2f), new Vector2(-6f, -4f));
                slot.SellOneLabel = slot.SellOneButton.GetComponentInChildren<Text>();
                if (slot.SellOneLabel != null) slot.SellOneLabel.fontSize = 10;

                slot.SellAllButton = CreateButton(row.transform, "SELL ALL", new Color(0.66f, 0.42f, 0.10f), () => slot.OnSellAll?.Invoke());
                SetRect(slot.SellAllButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 0.5f), new Vector2(-100f, 4f), new Vector2(-6f, -2f));
                slot.SellAllLabel = slot.SellAllButton.GetComponentInChildren<Text>();
                if (slot.SellAllLabel != null)
                {
                    slot.SellAllLabel.fontSize = 10;
                    slot.SellAllLabel.resizeTextForBestFit = true;
                    slot.SellAllLabel.resizeTextMinSize = 8;
                    slot.SellAllLabel.resizeTextMaxSize = 10;
                }

                row.SetActive(false);
                _vendorHoldRowPool.Add(slot);
            }
            return _vendorHoldRowPool[index];
        }

        private void RebuildVendorHoldPane()
        {
            if (_vendorHoldContentRoot == null || _boundTradeState == null) return;
            var allHeld = _boundTradeState.GetAllStowedItems();
            VisibleVendorHoldRowCount = allHeld.Count;

            if (_vendorHoldHeaderText != null)
            {
                _vendorHoldHeaderText.text = $"YOUR HOLD ({allHeld.Count}) · <color=#77FFBB>{MushProtocol.EscapeUnityRichText(_boundTradeState.CreditsText)}</color>";
            }

            if (allHeld.Count == 0)
            {
                for (int i = 0; i < _vendorHoldRowPool.Count; i++)
                    _vendorHoldRowPool[i].Root.SetActive(false);
                if (_vendorHoldEmptyRow != null) _vendorHoldEmptyRow.SetActive(true);
                VendorHoldSummarySnapshot = "EMPTY";
                return;
            }

            if (_vendorHoldEmptyRow != null) _vendorHoldEmptyRow.SetActive(false);
            var sumSb = new StringBuilder(160);
            for (int i = 0; i < allHeld.Count; i++)
            {
                var lot = allHeld[i];
                var slot = GetOrCreateVendorHoldRow(i);
                slot.Root.name = $"VendorHold_{lot.GoodId}";
                slot.Background.color = lot.IsSupply
                    ? new Color(0.07f, 0.10f, 0.17f, 0.94f)
                    : new Color(0.05f, 0.12f, 0.18f, 0.95f);

                var iconSprite = TacSimUiTheme.GetCommodityIcon(lot.GoodId, out var iconTint);
                slot.IconImage.sprite = iconSprite;
                slot.IconImage.color = iconTint;

                string unitWord = string.Equals(lot.Unit, "crew_day", StringComparison.OrdinalIgnoreCase) ? "d" : (string.IsNullOrEmpty(lot.Unit) ? "t" : lot.Unit);
                string safeName = MushProtocol.EscapeUnityRichText((lot.Label ?? lot.GoodId).ToUpperInvariant());
                string paidPart = !lot.UnitCostMinor.HasValue
                    ? $"{lot.TotalMassKg / 1000.0:0.0}t · cost unknown"
                    : lot.CostSource == "mined" ? "Mined" : $"Paid {lot.UnitCostMinor.Value / 100.0:0}cr";

                // Find best funded local bid at this vendor/port so player can sell straight from their hold!
                MarketListingRow matchingBid = null;
                string wantCanon = TacSimTradeAndShipState.CanonicalGoodSlug(lot.GoodId);
                for (int b = 0; b < _boundTradeState.Listings.Count; b++)
                {
                    var cand = _boundTradeState.Listings[b];
                    if (cand == null || !cand.IsWantedBid || !cand.IsFunded || cand.Quantity <= 0) continue;
                    string candCanon = TacSimTradeAndShipState.CanonicalGoodSlug(cand.GoodCode);
                    if (string.IsNullOrEmpty(candCanon)) candCanon = TacSimTradeAndShipState.CanonicalGoodSlug(cand.ItemName);
                    if (candCanon != wantCanon) continue;
                    if (matchingBid == null || cand.UnitPriceMinor > matchingBid.UnitPriceMinor)
                        matchingBid = cand;
                }

                string bidSuffix;
                if (matchingBid != null)
                {
                    int previewQty = Mathf.Max(1, Mathf.Min(lot.SellableQuantity, matchingBid.Quantity));
                    string pnlPart = string.Empty;
                    if (_boundTradeState.TryComputeBidProfitPreview(matchingBid, previewQty, out long grossMinor, out long netMinor, out string src, out bool hasBasis) && hasBasis)
                    {
                        if (string.Equals(src, "mined", StringComparison.OrdinalIgnoreCase))
                            pnlPart = $" <color=#66EEAA>(+{grossMinor / 100.0:0}cr net)</color>";
                        else if (netMinor > 0)
                            pnlPart = $" <color=#66EEAA>(+{netMinor / 100.0:0}cr)</color>";
                        else if (netMinor < 0)
                            pnlPart = $" <color=#FF8877>(-{Math.Abs(netMinor) / 100.0:0}cr)</color>";
                    }
                    bidSuffix = $" · <color=#FFCC66>Bid {matchingBid.UnitPriceMinor / 100.0:0}cr</color>{pnlPart}";
                }
                else if (!lot.IsSupply && _boundTradeState.TryGetBestBulletinBid(lot.GoodId, out var bestRemote, excludeCurrentPort: true, qty: lot.Quantity) &&
                         bestRemote.BestBidMinor.HasValue && bestRemote.BestBidMinor.Value > 0)
                {
                    long remoteBidMinor = bestRemote.BestBidMinor.Value;
                    string remotePnl = string.Empty;
                    if (lot.UnitCostMinor.HasValue)
                    {
                        long delta = (remoteBidMinor - lot.UnitCostMinor.Value) *
                                     Mathf.Min(lot.Quantity, bestRemote.BidQuantity);
                        if (delta > 0) remotePnl = $" (+{delta / 100.0:0}cr)";
                        else if (delta < 0) remotePnl = $" (-{Math.Abs(delta) / 100.0:0}cr)";
                    }
                    bidSuffix = $" · <color=#66EEAA>Best: {MushProtocol.EscapeUnityRichText(bestRemote.PortName)} {remoteBidMinor / 100.0:0}cr{remotePnl}</color>";
                }
                else
                {
                    bidSuffix = string.Empty;
                }
                slot.InfoText.text = $"<b>{safeName}</b>  <color=#77FFBB><b>×{lot.Quantity}{MushProtocol.EscapeUnityRichText(unitWord)}</b></color>\n<color=#99B8CC>{paidPart}{bidSuffix}</color>";

                if (sumSb.Length > 0) sumSb.Append(", ");
                sumSb.Append(lot.GoodId).Append('=').Append(lot.Quantity);

                if (matchingBid != null && _boundTradeState.IsShipDockedHere && !lot.IsSupply && lot.SellableQuantity > 0)
                {
                    SetRect(slot.InfoText.rectTransform, Vector2.zero, Vector2.one, new Vector2(48f, 2f), new Vector2(-104f, -2f));
                    slot.SellOneButton.gameObject.SetActive(true);
                    slot.SellAllButton.gameObject.SetActive(true);
                    var capturedBid = matchingBid;
                    int sellAllQty = Mathf.Min(lot.SellableQuantity, matchingBid.Quantity);
                    bool sellAllExact = sellAllQty >= lot.Quantity;
                    long sellAllGrossMinor = matchingBid.UnitPriceMinor * sellAllQty;
                    slot.SellOneLabel.text = $"SELL 1 (+{matchingBid.UnitPriceMinor / 100.0:0}cr)";
                    if (slot.SellAllLabel != null)
                        slot.SellAllLabel.text = sellAllGrossMinor > 0
                            ? $"SELL ALL (+{sellAllGrossMinor / 100.0:0}cr)"
                            : "SELL ALL";
                    if (IsTradeOut(TacSimTradeAndShipState.SellCommandFor(capturedBid, 1, false))) slot.SellOneLabel.text = SentLabel;
                    if (slot.SellAllLabel != null && IsTradeOut(TacSimTradeAndShipState.SellCommandFor(capturedBid, sellAllQty, sellAllExact))) slot.SellAllLabel.text = SentLabel;
                    slot.OnSellOne = () => Sell(capturedBid, 1, false);
                    slot.OnSellAll = () => Sell(capturedBid, sellAllQty, sellAllExact);
                }
                else
                {
                    SetRect(slot.InfoText.rectTransform, Vector2.zero, Vector2.one, new Vector2(48f, 2f), new Vector2(-8f, -2f));
                    slot.SellOneButton.gameObject.SetActive(false);
                    slot.SellAllButton.gameObject.SetActive(false);
                    slot.OnSellOne = null;
                    slot.OnSellAll = null;
                }

                if (!slot.Root.activeSelf) slot.Root.SetActive(true);
            }
            for (int i = allHeld.Count; i < _vendorHoldRowPool.Count; i++)
            {
                if (_vendorHoldRowPool[i].Root.activeSelf) _vendorHoldRowPool[i].Root.SetActive(false);
            }
            VendorHoldSummarySnapshot = sumSb.ToString();
        }

        private void EnsureEmptyAndLoadMoreRows()
        {
            if (_emptyListingsRow == null)
            {
                _emptyListingsRow = CreatePanel(_listingsContentRoot, "EmptyNotice", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, new Color(0.06f, 0.11f, 0.17f, 0.9f));
                var emptyRt = _emptyListingsRow.GetComponent<RectTransform>();
                emptyRt.pivot = new Vector2(0.5f, 1f);
                emptyRt.sizeDelta = new Vector2(0f, 58f);
                var emptyLe = _emptyListingsRow.AddComponent<LayoutElement>();
                emptyLe.minHeight = 58f;
                emptyLe.preferredHeight = 58f;
                emptyLe.flexibleHeight = 0f;
                _emptyListingsText = CreateText(_emptyListingsRow.transform, string.Empty, 14, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.75f, 0.88f, 0.98f));
                _emptyListingsText.supportRichText = true;
                SetRect(_emptyListingsText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 0f), new Vector2(-12f, 0f));
                _emptyListingsRow.SetActive(false);
            }
            if (_loadMoreListingsRow == null)
            {
                _loadMoreListingsRow = CreatePanel(_listingsContentRoot, "LoadMoreRow", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, new Color(0.08f, 0.16f, 0.24f, 0.94f));
                var moreRt = _loadMoreListingsRow.GetComponent<RectTransform>();
                moreRt.pivot = new Vector2(0.5f, 1f);
                moreRt.sizeDelta = new Vector2(0f, 42f);
                var moreLe = _loadMoreListingsRow.AddComponent<LayoutElement>();
                moreLe.minHeight = 42f;
                moreLe.preferredHeight = 42f;
                moreLe.flexibleHeight = 0f;
                var moreBtn = CreateButton(_loadMoreListingsRow.transform, "LOAD MORE LISTINGS", new Color(0.16f, 0.42f, 0.58f), () => _loadMoreAction?.Invoke());
                SetRect(moreBtn.GetComponent<RectTransform>(), new Vector2(0.25f, 0f), new Vector2(0.75f, 1f), new Vector2(0f, 4f), new Vector2(0f, -4f));
                _loadMoreListingsRow.SetActive(false);
            }
        }

        private static void ApplyButtonNormalColor(Button btn, Color bg)
        {
            if (btn == null) return;
            var colors = btn.colors;
            colors.normalColor = bg;
            colors.highlightedColor = new Color(Mathf.Clamp01(bg.r * 1.38f + 0.06f), Mathf.Clamp01(bg.g * 1.38f + 0.06f), Mathf.Clamp01(bg.b * 1.38f + 0.06f), 1f);
            colors.pressedColor = new Color(Mathf.Clamp01(bg.r * 0.65f), Mathf.Clamp01(bg.g * 0.65f), Mathf.Clamp01(bg.b * 0.65f), 1f);
            colors.selectedColor = new Color(Mathf.Clamp01(bg.r * 1.25f + 0.04f), Mathf.Clamp01(bg.g * 1.25f + 0.04f), Mathf.Clamp01(bg.b * 1.25f + 0.04f), 1f);
            btn.colors = colors;
        }

        private void RebuildListingCards()
        {
            if (_listingsContentRoot == null || _boundTradeState == null) return;
            string sig = BuildListingsSignature();
            if (sig == _lastListingsSignature)
                return;
            _lastListingsSignature = sig;

            EnsureEmptyAndLoadMoreRows();

            QuestTradeNeed questNeed = default;
            List<QuestTradeNeed> allQuestNeeds = null;
            bool hasQuestNeed = QuestJournal != null && QuestJournal.TryResolveContextualTradeNeed(_boundTradeState, out questNeed, out allQuestNeeds);
            QuestDestinationHint haulDest = default;
            bool showSailJump = hasQuestNeed && TryResolveExchangeHaulDestination(questNeed, out haulDest);
            QuestRefitHoldReadiness refitReadiness = default;
            bool hasRefitPrep = !hasQuestNeed && QuestJournal != null && QuestJournal.TryGetRefitHoldReadiness(_boundTradeState, out refitReadiness);
            MushActiveQuest trackedExchangeQuest = (!hasQuestNeed && !hasRefitPrep && QuestJournal != null) ? QuestJournal.GetTrackedActiveQuest() : null;
            QuestTradeNeed preExpRestock = default;
            bool hasPreExpRestock = trackedExchangeQuest != null &&
                TacSimQuestJournal.TryGetSurfaceMiningStatusForQuest(trackedExchangeQuest, out var exPreQm) &&
                !exPreQm.MineDone &&
                QuestJournal.TryGetOriginPortRestockNeed(trackedExchangeQuest, out preExpRestock);
            bool allowRestockAsks = showSailJump || hasPreExpRestock;
            bool hasRestockAskHere = false;
            if (allowRestockAsks)
            {
                for (int rIdx = 0; rIdx < _boundTradeState.Listings.Count; rIdx++)
                {
                    if (IsRestockAsk(_boundTradeState.Listings[rIdx], true))
                    {
                        hasRestockAskHere = true;
                        break;
                    }
                }
            }
            bool hasRigRecovery = !hasPreExpRestock &&
                trackedExchangeQuest != null &&
                QuestJournal.TryGetQuestHoldReadinessSummary(trackedExchangeQuest, out string exHoldSummary, out _) &&
                exHoldSummary.StartsWith("[RECOVER RIG FIRST]", StringComparison.Ordinal);
            MushActiveQuest secondaryReadyQuest = QuestJournal?.FindSecondaryReadyTurnInQuest();
            bool isSecondaryReady = false;
            MushActiveQuest readyQuest = null;
            if (!hasRigRecovery && !hasPreExpRestock)
            {
                if (trackedExchangeQuest != null && (trackedExchangeQuest.CanFinishNow || trackedExchangeQuest.ReadyToFinish))
                {
                    readyQuest = trackedExchangeQuest;
                }
                else if (secondaryReadyQuest != null)
                {
                    readyQuest = secondaryReadyQuest;
                    isSecondaryReady = true;
                }
            }
            bool hasReadyTurnIn = readyQuest != null && (readyQuest.CanFinishNow || readyQuest.ReadyToFinish);
            bool showBanner = hasQuestNeed || hasRefitPrep || hasPreExpRestock || hasRigRecovery || hasReadyTurnIn;
            _exchangeJumpMode = ExchangeQuestJumpMode.Sail;
            _exchangeTurnInCmd = string.Empty;
            _exchangeWayfinderRoomEntry = string.Empty;
            _exchangeRefitClearRow = null;
            _exchangeRefitClearQty = 0;
            if (_exchangeRefitClearBtn != null)
                _exchangeRefitClearBtn.gameObject.SetActive(false);
            Color exchangeBannerBg = new Color(0.24f, 0.18f, 0.05f, 0.96f);
            Color exchangeJumpBtnBg = new Color(0.14f, 0.50f, 0.32f);
            if (_exchangeQuestBanner != null)
            {
                _exchangeQuestBanner.SetActive(showBanner);
                if (hasQuestNeed)
                {
                    if (_exchangeQuestQtyBtn != null)
                        _exchangeQuestQtyBtn.gameObject.SetActive(true);
                    string verb = questNeed.WantsBuy && questNeed.WantsSell
                        ? "BUY / SELL"
                        : (questNeed.WantsSell ? "SELL" : "BUY");
                    string itemLabel = questNeed.CommoditySlug.Replace('_', ' ').ToUpperInvariant();
                    if (_exchangeQuestBannerText != null)
                    {
                        string holdPart = !string.IsNullOrEmpty(TradeStowageQuestSummarySnapshot)
                            ? $"  |  <color={(TradeStowageQuestSummarySnapshot.StartsWith("[READY]", StringComparison.Ordinal) ? "#55EE99" : "#FFDD44")}>{MushProtocol.EscapeUnityRichText(TradeStowageQuestSummarySnapshot)}</color>"
                            : string.Empty;
                        string extraPart = string.Empty;
                        if (allQuestNeeds != null && allQuestNeeds.Count > 1)
                        {
                            var esb = new StringBuilder(64);
                            for (int eIdx = 0; eIdx < allQuestNeeds.Count; eIdx++)
                            {
                                var ex = allQuestNeeds[eIdx];
                                if (string.Equals(ex.CommoditySlug, questNeed.CommoditySlug, StringComparison.OrdinalIgnoreCase))
                                    continue;
                                bool exOk = _boundTradeState.GetHoldCommodityQuantity(ex.CommoditySlug) >= Mathf.Max(1, ex.TargetQuantity);
                                string exLabel = ex.CommoditySlug.Replace('_', ' ').ToUpperInvariant();
                                esb.Append(esb.Length == 0 ? "  |  <color=#A9C6DA>Also: " : ", ");
                                esb.Append($"{ex.TargetQuantity} {MushProtocol.EscapeUnityRichText(exLabel)}{(exOk ? " [OK]" : string.Empty)}");
                            }
                            if (esb.Length > 0)
                            {
                                esb.Append("</color>");
                                extraPart = esb.ToString();
                            }
                        }
                        if (showSailJump || TradeStowageQuestSummarySnapshot.StartsWith("[READY]", StringComparison.Ordinal))
                            exchangeBannerBg = new Color(0.06f, 0.24f, 0.16f, 0.96f);
                        bool hasListingMatch = false;
                        for (int mIdx = 0; mIdx < _boundTradeState.Listings.Count; mIdx++)
                        {
                            if (questNeed.MatchesListing(_boundTradeState.Listings[mIdx]))
                            {
                                hasListingMatch = true;
                                break;
                            }
                        }
                        string missingDeskLabel = (!showSailJump && _boundTradeState.Listings.Count > 0 && !hasListingMatch)
                            ? questNeed.FormatVenueHint()
                            : string.Empty;
                        bool showMissingDeskWayfinder = !string.IsNullOrEmpty(missingDeskLabel);
                        bool showSecondaryTurnInBtn = !showSailJump && !showMissingDeskWayfinder && secondaryReadyQuest != null;
                        bool showSecondBtn = showSailJump || showMissingDeskWayfinder || showSecondaryTurnInBtn;
                        if (showMissingDeskWayfinder)
                        {
                            _exchangeJumpMode = ExchangeQuestJumpMode.TurnInWayfinder;
                            _exchangeWayfinderRoomEntry = questNeed.ResolveVenueRoomEntry();
                        }
                        else if (showSecondaryTurnInBtn)
                        {
                            _exchangeJumpMode = ExchangeQuestJumpMode.TurnInNow;
                            _exchangeTurnInCmd = secondaryReadyQuest.FinishCmd;
                        }
                        if (_exchangeSailJumpBtn != null)
                        {
                            _exchangeSailJumpBtn.gameObject.SetActive(showSecondBtn);
                            SetRect(_exchangeSailJumpBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-318f, 3f), new Vector2(-174f, -3f));
                        }
                        if (showSailJump && _exchangeSailJumpBtnLbl != null)
                            _exchangeSailJumpBtnLbl.text = $"SAIL: {haulDest.PortId.ToUpperInvariant()}";
                        else if (showMissingDeskWayfinder && _exchangeSailJumpBtnLbl != null)
                            _exchangeSailJumpBtnLbl.text = "WAYFINDER";
                        else if (showSecondaryTurnInBtn && _exchangeSailJumpBtnLbl != null)
                            _exchangeSailJumpBtnLbl.text = "TURN IN (?)";
                        SetRect(_exchangeQuestBannerText.rectTransform, Vector2.zero, Vector2.one,
                            new Vector2(12f, 0f), new Vector2(showSecondBtn ? -324f : -176f, 0f));

                        string haulPart = string.Empty;
                        if (showSailJump)
                        {
                            bool fuelMissing = _boundTradeState.TankTonnes <= 0;
                            bool storesMissing = _boundTradeState.StoresCrewDays <= 0;
                            string topupSuffix = fuelMissing && storesMissing
                                ? " | Top up Fuel & Stores first"
                                : (fuelMissing ? " | Top up Fuel first" : (storesMissing ? " | Top up Stores first" : string.Empty));
                            string restockDeskSuffix = string.Empty;
                            if (!hasRestockAskHere &&
                                (fuelMissing || storesMissing) &&
                                QuestJournal != null &&
                                QuestJournal.TryGetOriginPortRestockNeed(QuestJournal.GetTrackedActiveQuest(), out var restockNeed) &&
                                !string.IsNullOrEmpty(restockNeed.RoomName))
                            {
                                restockDeskSuffix = $"  |  <color=#FFCC66>Restock at {MushProtocol.EscapeUnityRichText(restockNeed.RoomName)}</color>";
                            }
                            haulPart = $"  |  <color=#55EE99>Haul → {MushProtocol.EscapeUnityRichText(haulDest.PortLabel)} (do not sell here{topupSuffix})</color>{restockDeskSuffix}";
                        }
                        else if (showMissingDeskWayfinder)
                        {
                            haulPart = $"  |  <color=#FFCC66>Not listed here — try {MushProtocol.EscapeUnityRichText(missingDeskLabel)}</color>";
                        }
                        string stepTag = ResolveActiveQuestStepTag();
                        string stepSuffix = string.IsNullOrEmpty(stepTag) ? string.Empty : $" <color=#FFDD44>{stepTag}</color>";
                        string secPart = secondaryReadyQuest != null
                            ? $"  |  <color=#55EE99><b>[? READY HERE]</b> {MushProtocol.EscapeUnityRichText(secondaryReadyQuest.Title)}</color>"
                            : string.Empty;
                        _exchangeQuestBannerText.text = $"<color=#FFDD44>[QUEST]</color> {verb} <b>{questNeed.TargetQuantity}</b> × <b>{MushProtocol.EscapeUnityRichText(itemLabel)}</b>  <color=#BBD4E6>— {MushProtocol.EscapeUnityRichText(questNeed.QuestTitle)}</color>{holdPart}{extraPart}{haulPart}{stepSuffix}{secPart}";
                    }
                    if (_exchangeQuestQtyBtnLbl != null)
                        _exchangeQuestQtyBtnLbl.text = $"SET QUEST QTY ({questNeed.TargetQuantity})";
                }
                else if (hasRefitPrep)
                {
                    if (_exchangeQuestQtyBtn != null)
                        _exchangeQuestQtyBtn.gameObject.SetActive(false);
                    bool showRefitJump = refitReadiness.Ready;
                    if (refitReadiness.Ready)
                        exchangeBannerBg = new Color(0.06f, 0.24f, 0.16f, 0.96f);
                    _exchangeJumpMode = showRefitJump ? ExchangeQuestJumpMode.RefitYard : ExchangeQuestJumpMode.Sail;
                    if (_exchangeSailJumpBtn != null)
                    {
                        _exchangeSailJumpBtn.gameObject.SetActive(showRefitJump);
                        SetRect(_exchangeSailJumpBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-176f, 3f), new Vector2(-6f, -3f));
                    }
                    if (showRefitJump && _exchangeSailJumpBtnLbl != null)
                        _exchangeSailJumpBtnLbl.text = "WORKS & REFIT";
                    if (!refitReadiness.Ready && _boundTradeState != null && _boundTradeState.IsShipDockedHere && _exchangeRefitClearBtn != null)
                    {
                        for (int bIdx = 0; bIdx < _boundTradeState.Listings.Count; bIdx++)
                        {
                            var cand = _boundTradeState.Listings[bIdx];
                            if (!IsRefitClearBid(cand, refitReadiness) || !cand.IsFunded || cand.Quantity <= 0)
                                continue;
                            int sellQty = Mathf.Min(_boundTradeState.SellableInto(cand) ?? 0, cand.Quantity);
                            if (sellQty <= 0) continue;
                            _exchangeRefitClearRow = cand;
                            _exchangeRefitClearQty = sellQty;
                            long unitMinor = cand.UnitPriceMinor > 0 ? cand.UnitPriceMinor : (long)Math.Round(cand.UnitPriceMajor * 100m);
                            string itemShort = (cand.ItemName ?? cand.GoodCode ?? "LOT").ToUpperInvariant();
                            string revSuffix = unitMinor > 0 ? $" (+{(unitMinor * (long)sellQty / 100.0):0}cr)" : string.Empty;
                            if (_exchangeRefitClearBtnLbl != null)
                                _exchangeRefitClearBtnLbl.text = $"SELL {sellQty} {itemShort}{revSuffix}";
                            _exchangeRefitClearBtn.gameObject.SetActive(true);
                            break;
                        }
                    }
                    bool hasDirectRefitClear = _exchangeRefitClearBtn != null && _exchangeRefitClearBtn.gameObject.activeSelf;
                    if (_exchangeQuestBannerText != null)
                    {
                        SetRect(_exchangeQuestBannerText.rectTransform, Vector2.zero, Vector2.one,
                            new Vector2(12f, 0f), new Vector2(showRefitJump ? -184f : (hasDirectRefitClear ? -244f : -12f), 0f));
                        string stepTag = ResolveActiveQuestStepTag();
                        string stepSuffix = string.IsNullOrEmpty(stepTag) ? string.Empty : $" <color=#FFDD44>{stepTag}</color>";
                        if (refitReadiness.Ready)
                        {
                            _exchangeQuestBannerText.text = $"<color=#FFDD44>[QUEST]</color> <color=#55EE99><b>[REFIT HOLD CLEAR]</b></color> Cargo empty (tank & stores OK) — Ready for <b>+coop/refit prospector</b>{stepSuffix}";
                        }
                        else
                        {
                            string rem = $"Cargo {refitReadiness.CargoTonnes}t";
                            _exchangeQuestBannerText.text = $"<color=#FFDD44>[QUEST]</color> <b>[REFIT PREP] EMPTY HOLD BEFORE REFIT</b> — {rem} remaining (tank & stores OK) · Sell stowed lots below before +coop/refit prospector{stepSuffix}";
                        }
                    }
                }
                else if (hasPreExpRestock)
                {
                    if (_exchangeQuestQtyBtn != null)
                        _exchangeQuestQtyBtn.gameObject.SetActive(true);
                    if (_exchangeQuestQtyBtnLbl != null)
                        _exchangeQuestQtyBtnLbl.text = $"SET QUEST QTY ({preExpRestock.TargetQuantity})";
                    if (_exchangeSailJumpBtn != null)
                        _exchangeSailJumpBtn.gameObject.SetActive(false);
                    if (_exchangeQuestBannerText != null)
                    {
                        SetRect(_exchangeQuestBannerText.rectTransform, Vector2.zero, Vector2.one,
                            new Vector2(12f, 0f), new Vector2(-176f, 0f));
                        string itemLabel = preExpRestock.CommoditySlug.Replace('_', ' ').ToUpperInvariant();
                        string deskSuffix = !hasRestockAskHere && !string.IsNullOrEmpty(preExpRestock.RoomName)
                            ? $" at {MushProtocol.EscapeUnityRichText(preExpRestock.RoomName)}"
                            : string.Empty;
                        string stepTag = ResolveActiveQuestStepTag();
                        string stepSuffix = string.IsNullOrEmpty(stepTag) ? string.Empty : $" <color=#FFDD44>{stepTag}</color>";
                        _exchangeQuestBannerText.text = $"<color=#FFDD44><b>[RESTOCK]</b></color> BUY <b>{MushProtocol.EscapeUnityRichText(itemLabel)}</b>  <color=#BBD4E6>— {MushProtocol.EscapeUnityRichText(preExpRestock.QuestTitle)} · Top up before surface expedition{deskSuffix}</color>{stepSuffix}";
                    }
                }
                else if (hasRigRecovery)
                {
                    if (_exchangeQuestQtyBtn != null)
                        _exchangeQuestQtyBtn.gameObject.SetActive(false);
                    _exchangeJumpMode = ExchangeQuestJumpMode.RecoverRig;
                    exchangeBannerBg = new Color(0.34f, 0.10f, 0.10f, 0.96f);
                    exchangeJumpBtnBg = new Color(0.68f, 0.22f, 0.20f);
                    if (_exchangeSailJumpBtn != null)
                    {
                        _exchangeSailJumpBtn.gameObject.SetActive(true);
                        SetRect(_exchangeSailJumpBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-176f, 3f), new Vector2(-6f, -3f));
                    }
                    if (_exchangeSailJumpBtnLbl != null)
                        _exchangeSailJumpBtnLbl.text = "RECOVER RIG";
                    if (_exchangeQuestBannerText != null)
                    {
                        SetRect(_exchangeQuestBannerText.rectTransform, Vector2.zero, Vector2.one,
                            new Vector2(12f, 0f), new Vector2(-184f, 0f));
                        string oreName = QuestJournal != null && QuestJournal.TryGetActiveSurfaceMiningStatus(out var qm) && !string.IsNullOrEmpty(qm.TargetOreSlug)
                            ? qm.TargetOreSlug.Replace('_', ' ')
                            : "ore";
                        string stepTag = ResolveActiveQuestStepTag();
                        string stepSuffix = string.IsNullOrEmpty(stepTag) ? string.Empty : $" <color=#FF9988>{stepTag}</color>";
                        _exchangeQuestBannerText.text = $"<color=#FF7766><b>[RECOVER RIG FIRST]</b></color> Stow mined <b>{MushProtocol.EscapeUnityRichText(oreName)}</b> before turn-in (+tv/1 recover go){stepSuffix}";
                    }
                }
                else if (hasReadyTurnIn)
                {
                    if (_exchangeQuestQtyBtn != null)
                        _exchangeQuestQtyBtn.gameObject.SetActive(false);
                    bool canFinishHere = readyQuest.CanFinishNow && !string.IsNullOrEmpty(readyQuest.FinishCmd);
                    if (canFinishHere)
                        exchangeBannerBg = new Color(0.06f, 0.24f, 0.16f, 0.96f);
                    _exchangeJumpMode = canFinishHere ? ExchangeQuestJumpMode.TurnInNow : ExchangeQuestJumpMode.TurnInWayfinder;
                    _exchangeTurnInCmd = canFinishHere ? readyQuest.FinishCmd : string.Empty;
                    if (_exchangeSailJumpBtn != null)
                    {
                        _exchangeSailJumpBtn.gameObject.SetActive(true);
                        SetRect(_exchangeSailJumpBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-176f, 3f), new Vector2(-6f, -3f));
                    }
                    if (_exchangeSailJumpBtnLbl != null)
                        _exchangeSailJumpBtnLbl.text = canFinishHere ? "TURN IN (?)" : "WAYFINDER";
                    if (_exchangeQuestBannerText != null)
                    {
                        SetRect(_exchangeQuestBannerText.rectTransform, Vector2.zero, Vector2.one,
                            new Vector2(12f, 0f), new Vector2(-184f, 0f));
                        string stepTag;
                        if (isSecondaryReady)
                        {
                            int secStep = TacSimQuestJournal.GuidedStepNumber(readyQuest.Key);
                            stepTag = secStep > 0 ? $"[Step {secStep}/7]" : string.Empty;
                        }
                        else
                        {
                            stepTag = ResolveActiveQuestStepTag();
                        }
                        string stepSuffix = string.IsNullOrEmpty(stepTag) ? string.Empty : $" <color=#FFDD44>{stepTag}</color>";
                        string safeTitle = MushProtocol.EscapeUnityRichText(readyQuest.Title);
                        string safeNpc = MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(readyQuest.TurnInName) ? "quest contact" : readyQuest.TurnInName);
                        if (canFinishHere)
                        {
                            _exchangeQuestBannerText.text = $"<color=#55EE99><b>[QUEST READY]</b></color> <b>{safeTitle}</b>  <color=#BBD4E6>— Ready to turn in to {safeNpc} here</color>{stepSuffix}";
                        }
                        else
                        {
                            string roomPart = string.IsNullOrEmpty(readyQuest.NextRoomName)
                                ? string.Empty
                                : $" ({MushProtocol.EscapeUnityRichText(readyQuest.NextRoomName)})";
                            _exchangeQuestBannerText.text = $"<color=#FFDD44><b>[QUEST READY]</b></color> <b>{safeTitle}</b>  <color=#BBD4E6>— Return to {safeNpc}{roomPart}</color>{stepSuffix}";
                        }
                    }
                }
                else if (_exchangeSailJumpBtn != null)
                {
                    _exchangeSailJumpBtn.gameObject.SetActive(false);
                }
                if (_exchangeQuestBannerImg != null)
                    _exchangeQuestBannerImg.color = exchangeBannerBg;
                if (_exchangeSailJumpBtn != null)
                {
                    var jImg = _exchangeSailJumpBtn.GetComponent<Image>();
                    if (jImg != null) jImg.color = exchangeJumpBtnBg;
                }
            }

            // Wave 174: 1-click `[ROUTE TOP-UP]` fuel & provisions banner from live sky.chart
            // (suppressed during Step 5 Refit hold-clearing, which requires empty cargo & 0 stores)
            _hasExchangeRouteTopUpPlan = false;
            _exchangeRouteTopUpPlan = default;
            float bannerCursorTop = showBanner ? -110f : -74f;
            ResolveExchangeRouteNeeds(out _, out string routeDestLabel, out int needFuelT, out int needStoresD);
            if (!hasRefitPrep && _boundTradeState != null && _exchangeRouteTopUpBanner != null &&
                (needFuelT > 0 || needStoresD > 0))
            {
                if (_boundTradeState.TryComputeRouteSupplyTopUps(needFuelT, needStoresD, routeDestLabel, out var topUpPlan))
                {
                    _hasExchangeRouteTopUpPlan = true;
                    _exchangeRouteTopUpPlan = topUpPlan;
                    var tsb = new StringBuilder(160);
                    tsb.Append("<color=#4CE0FF><b>[ROUTE TOP-UP]</b></color> <b>")
                       .Append(MushProtocol.EscapeUnityRichText(topUpPlan.DestinationLabel))
                       .Append(":</b> ");
                    if (topUpPlan.HasFuel)
                    {
                        tsb.Append($"Fuel {topUpPlan.Fuel.HaveQuantity}/{topUpPlan.Fuel.NeedQuantity}t (+{topUpPlan.Fuel.BuyQuantity}t)");
                    }
                    if (topUpPlan.HasFuel && topUpPlan.HasStores)
                        tsb.Append(" · ");
                    if (topUpPlan.HasStores)
                    {
                        tsb.Append($"Stores {topUpPlan.Stores.HaveQuantity}/{topUpPlan.Stores.NeedQuantity}d (+{topUpPlan.Stores.BuyQuantity}d)");
                    }
                    if (_exchangeRouteTopUpText != null)
                        _exchangeRouteTopUpText.text = tsb.ToString();

                    float rightEdge = -6f;
                    bool bothShown = topUpPlan.HasFuel && topUpPlan.HasStores;
                    if (_exchangeRouteTopUpStoresBtn != null)
                    {
                        _exchangeRouteTopUpStoresBtn.gameObject.SetActive(topUpPlan.HasStores);
                        if (topUpPlan.HasStores)
                        {
                            float w = bothShown ? 148f : 236f;
                            SetRect(_exchangeRouteTopUpStoresBtn.GetComponent<RectTransform>(),
                                new Vector2(1f, 0f), new Vector2(1f, 1f),
                                new Vector2(rightEdge - w, 3f), new Vector2(rightEdge, -3f));
                            if (_exchangeRouteTopUpStoresBtnLbl != null)
                            {
                                _exchangeRouteTopUpStoresBtnLbl.text = bothShown
                                    ? $"Stores +{topUpPlan.Stores.BuyQuantity}d ({topUpPlan.Stores.CostMinor / 100.0:0.00}cr)"
                                    : $"Top Up +{topUpPlan.Stores.BuyQuantity}d Stores ({topUpPlan.Stores.CostMinor / 100.0:0.00}cr)";
                                DrawSpending(_exchangeRouteTopUpStoresBtnLbl, TopUpBuys(topUpPlan, false, true), topUpPlan.Stores.CostMinor);
                            }
                            rightEdge -= (w + 6f);
                        }
                    }
                    if (_exchangeRouteTopUpFuelBtn != null)
                    {
                        _exchangeRouteTopUpFuelBtn.gameObject.SetActive(topUpPlan.HasFuel);
                        if (topUpPlan.HasFuel)
                        {
                            float w = bothShown ? 148f : 236f;
                            SetRect(_exchangeRouteTopUpFuelBtn.GetComponent<RectTransform>(),
                                new Vector2(1f, 0f), new Vector2(1f, 1f),
                                new Vector2(rightEdge - w, 3f), new Vector2(rightEdge, -3f));
                            if (_exchangeRouteTopUpFuelBtnLbl != null)
                            {
                                _exchangeRouteTopUpFuelBtnLbl.text = bothShown
                                    ? $"Fuel +{topUpPlan.Fuel.BuyQuantity}t ({topUpPlan.Fuel.CostMinor / 100.0:0.00}cr)"
                                    : $"Top Up +{topUpPlan.Fuel.BuyQuantity}t Fuel ({topUpPlan.Fuel.CostMinor / 100.0:0.00}cr)";
                                DrawSpending(_exchangeRouteTopUpFuelBtnLbl, TopUpBuys(topUpPlan, true, false), topUpPlan.Fuel.CostMinor);
                            }
                            rightEdge -= (w + 6f);
                        }
                    }
                    if (_exchangeRouteTopUpAllBtn != null)
                    {
                        _exchangeRouteTopUpAllBtn.gameObject.SetActive(topUpPlan.CanBuyAll);
                        if (topUpPlan.CanBuyAll)
                        {
                            float w = 172f;
                            SetRect(_exchangeRouteTopUpAllBtn.GetComponent<RectTransform>(),
                                new Vector2(1f, 0f), new Vector2(1f, 1f),
                                new Vector2(rightEdge - w, 3f), new Vector2(rightEdge, -3f));
                            if (_exchangeRouteTopUpAllBtnLbl != null)
                            {
                                _exchangeRouteTopUpAllBtnLbl.text =
                                    $"Top Up All ({topUpPlan.TotalCostMinor / 100.0:0.00}cr)";
                                DrawSpending(_exchangeRouteTopUpAllBtnLbl, TopUpBuys(topUpPlan, true, true), topUpPlan.TotalCostMinor);
                            }
                            rightEdge -= (w + 6f);
                        }
                    }
                    if (_exchangeRouteTopUpText != null)
                    {
                        SetRect(_exchangeRouteTopUpText.rectTransform, Vector2.zero, Vector2.one,
                            new Vector2(12f, 0f), new Vector2(rightEdge - 4f, 0f));
                    }
                    if (_exchangeRouteTopUpBannerRt != null)
                    {
                        _exchangeRouteTopUpBannerRt.offsetMax = new Vector2(0f, bannerCursorTop);
                        _exchangeRouteTopUpBannerRt.offsetMin = new Vector2(0f, bannerCursorTop - 32f);
                    }
                    bannerCursorTop -= 36f;
                }
            }
            if (_exchangeRouteTopUpBanner != null)
                _exchangeRouteTopUpBanner.SetActive(_hasExchangeRouteTopUpPlan);

            // Wave 172 + Wave MO: Update 1-click `[SELL CARGO]` arrival payday & bulk multi-lot liquidation banner (suppressed during Step 5 Refit hold-clearing)
            _hasExchangeSellCargoOffer = false;
            _exchangeSellCargoOffer = default;
            _exchangeLiquidationOffers.Clear();
            ExchangeHoldLiquidationSummarySnapshot = string.Empty;
            bool showSellAllBtn = false;
            if (!hasRefitPrep && _boundTradeState != null && _exchangeSellCargoBanner != null)
            {
                if (_boundTradeState.TryEvaluateExchangeHoldLiquidation(out var liq) && liq.Offers != null && liq.Offers.Count > 0)
                {
                    var sellOffer = liq.Offers[0];
                    _hasExchangeSellCargoOffer = true;
                    _exchangeSellCargoOffer = sellOffer;
                    _exchangeLiquidationOffers.AddRange(liq.Offers);
                    string itemShort = string.IsNullOrEmpty(sellOffer.Bid.ItemName)
                        ? sellOffer.Bid.GoodCode
                        : sellOffer.Bid.ItemName;
                    string vendorPart = string.IsNullOrEmpty(sellOffer.Bid.VendorName)
                        ? string.Empty
                        : $" → {MushProtocol.EscapeUnityRichText(sellOffer.Bid.VendorName)}";
                    string capPart = sellOffer.SellAll
                        ? string.Empty
                        : $" · {sellOffer.SellQuantity} of {sellOffer.HeldQuantity} {sellOffer.Unit} aboard";
                    string grossTxt = $"{sellOffer.GrossMinor / 100.0:0.00}cr";

                    var plainSb = new StringBuilder(160);
                    plainSb.Append($"All {liq.TotalLotCount} lots: +{Math.Round(liq.TotalGrossMinor / 100.0):0}cr");
                    string pnlRich = string.Empty;
                    if (liq.HasCostBasis)
                    {
                        string sign = liq.EstRealizedNetPnlMinor >= 0 ? "+" : "-";
                        long absPnlCr = (long)Math.Round(Math.Abs(liq.EstRealizedNetPnlMinor) / 100.0);
                        string pnlCol = liq.EstRealizedNetPnlMinor >= 0 ? "#66FFAA" : "#FF8877";
                        pnlRich = $" · <color={pnlCol}>Net {sign}{absPnlCr:0}cr</color>";
                        plainSb.Append($" · Net {sign}{absPnlCr:0}cr");
                    }
                    if (liq.HasUnknownCost)
                    {
                        string unknown = liq.HasCostBasis ? " · some cost unknown" : " · cost unknown";
                        pnlRich += $"<color=#AABBCC>{unknown}</color>";
                        plainSb.Append(unknown);
                    }
                    string multiLotRich = liq.TotalLotCount >= 2
                        ? $" · <color=#99EEFF>All {liq.TotalLotCount} lots: +{Math.Round(liq.TotalGrossMinor / 100.0):0}cr</color>"
                        : string.Empty;
                    string holdBackRich = string.Empty;
                    if (liq.HoldBackCount > 0 && !string.IsNullOrEmpty(liq.TopHoldBackItemLabel))
                    {
                        long extraCr = (long)Math.Round(liq.TopHoldBackExtraMinor / 100.0);
                        holdBackRich = $" · <color=#FFAA55>[HOLD BACK: {MushProtocol.EscapeUnityRichText(liq.TopHoldBackItemLabel)} +{extraCr:0}cr @ {MushProtocol.EscapeUnityRichText(liq.TopHoldBackPortLabel)}]</color>";
                        plainSb.Append($" · HOLD BACK: {liq.TopHoldBackItemLabel} +{extraCr:0}cr @ {liq.TopHoldBackPortLabel}");
                    }
                    ExchangeHoldLiquidationSummarySnapshot = plainSb.ToString();

                    showSellAllBtn = liq.TotalLotCount >= 2;
                    if (_exchangeSellCargoText != null)
                    {
                        SetRect(_exchangeSellCargoText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 0f), new Vector2(showSellAllBtn ? -456f : -248f, 0f));
                        _exchangeSellCargoText.text =
                            $"<color=#FFCC44><b>[SELL CARGO]</b></color> <b>{sellOffer.SellQuantity} {sellOffer.Unit} {MushProtocol.EscapeUnityRichText(itemShort)}</b>{vendorPart}  <color=#88FFAA>(+{grossTxt}{capPart})</color>{pnlRich}{multiLotRich}{holdBackRich}";
                    }
                    if (_exchangeSellCargoBtnLbl != null)
                    {
                        _exchangeSellCargoBtnLbl.text =
                            $"SELL {sellOffer.SellQuantity} {sellOffer.Unit} (+{grossTxt})";
                    }
                    if (_exchangeSellAllBtn != null)
                    {
                        bool hullWreckedSell = _boundSpaceStage != null && _boundSpaceStage.IsHullWrecked;
                        bool dockingSell = _boundSpaceStage != null && _boundSpaceStage.IsDockingActive;
                        bool underWaySell = _boundTradeState != null && _boundTradeState.HasActiveVoyage;
                        bool sellAllBlocked = hullWreckedSell || dockingSell || underWaySell;
                        _exchangeSellAllBtn.gameObject.SetActive(showSellAllBtn);
                        if (showSellAllBtn)
                        {
                            _exchangeSellAllBtn.interactable = !sellAllBlocked;
                            if (_exchangeSellAllBtnLbl != null)
                            {
                                _exchangeSellAllRestLabel = $"SELL ALL {liq.TotalLotCount} LOTS (+{Math.Round(liq.TotalGrossMinor / 100.0):0}cr)";
                                _exchangeSellAllBtnLbl.text = hullWreckedSell
                                    ? "HULL WRECKED"
                                    : dockingSell
                                        ? "DOCKING"
                                        : underWaySell
                                            ? "UNDER WAY"
                                            : _exchangeSellAllRestLabel;
                            }
                            if (_exchangeSellAllBtnBg != null)
                            {
                                _exchangeSellAllBtnBg.color = sellAllBlocked
                                    ? new Color(0.26f, 0.22f, 0.22f, 0.88f)
                                    : new Color(0.16f, 0.50f, 0.36f, 0.96f);
                            }
                            if (!sellAllBlocked) _twice.Redrawn(SellAllCommands(), _exchangeSellAllRestLabel, ShowSellAllWaits);
                        }
                    }
                    if (_exchangeSellCargoBannerRt != null)
                    {
                        _exchangeSellCargoBannerRt.offsetMax = new Vector2(0f, bannerCursorTop);
                        _exchangeSellCargoBannerRt.offsetMin = new Vector2(0f, bannerCursorTop - 32f);
                    }
                    bannerCursorTop -= 36f;
                }
            }
            if (_exchangeSellAllBtn != null && !showSellAllBtn)
                _exchangeSellAllBtn.gameObject.SetActive(false);
            if (_exchangeSellCargoBanner != null)
                _exchangeSellCargoBanner.SetActive(_hasExchangeSellCargoOffer);

            // Wave 171: Update fuel-safe profitable corridor cargo loader banner (suppressed during Step 5 Refit hold-clearing)
            _hasExchangeProfitLoadPlan = false;
            _exchangeProfitLoadPlan = default;
            if (!hasRefitPrep && _boundTradeState != null && _exchangeProfitLoadBanner != null)
            {
                long reserveMinor = _boundTradeState.EstimateRouteSupplyReserveMinor(needFuelT, needStoresD);

                if (_boundTradeState.TryComputeProfitableCorridorLoad(reserveMinor, out var profitPlan))
                {
                    _hasExchangeProfitLoadPlan = true;
                    _exchangeProfitLoadPlan = profitPlan;
                    long estProfitCr = profitPlan.EstimatedProfitMinor / 100;
                    string itemShort = string.IsNullOrEmpty(profitPlan.Ask.ItemName)
                        ? profitPlan.Ask.GoodCode
                        : profitPlan.Ask.ItemName;
                    string reserveNote = profitPlan.ReservedFuelMinor > 0
                        ? $" · reserving {profitPlan.ReservedFuelMinor / 100}cr for fuel/stores"
                        : string.Empty;
                    if (_exchangeProfitLoadText != null)
                    {
                        string badge = profitPlan.IsBulletinBacked ? "[BULLETIN TRADE RUN]" : "[CORRIDOR CARGO]";
                        string bidNote = profitPlan.IsBulletinBacked && profitPlan.RemoteUnitBidMinor > 0
                            ? $" @ {profitPlan.RemoteUnitBidMinor / 100.0:0}cr bid"
                            : string.Empty;
                        _exchangeProfitLoadText.text =
                            $"<color=#55EE99><b>{badge}</b></color> <b>{profitPlan.Quantity} {MushProtocol.EscapeUnityRichText(itemShort)}</b> → {MushProtocol.EscapeUnityRichText(profitPlan.DestinationLabel)}{bidNote}  <color=#FFEE88>(Est. +{estProfitCr}cr profit{reserveNote})</color>";
                    }
                    if (_exchangeProfitPlotBtnLbl != null)
                    {
                        string destBtnTag = !string.IsNullOrEmpty(profitPlan.DestinationPortId)
                            ? profitPlan.DestinationPortId.ToUpperInvariant()
                            : "ROUTE";
                        _exchangeProfitPlotBtnLbl.text = $"PLOT → {destBtnTag}";
                    }
                    if (_exchangeProfitLoadBtnLbl != null)
                    {
                        _exchangeProfitLoadBtnLbl.text =
                            $"LOAD {profitPlan.Quantity} {itemShort.ToUpperInvariant()} ({profitPlan.TotalCostMinor / 100.0:0.00}cr)";
                        DrawSpending(_exchangeProfitLoadBtnLbl, new List<string> { ProfitLoadBuy() }, profitPlan.TotalCostMinor);
                    }
                    if (_exchangeProfitLoadBannerRt != null)
                    {
                        _exchangeProfitLoadBannerRt.offsetMax = new Vector2(0f, bannerCursorTop);
                        _exchangeProfitLoadBannerRt.offsetMin = new Vector2(0f, bannerCursorTop - 32f);
                    }
                    bannerCursorTop -= 36f;
                }
            }
            if (_exchangeProfitLoadBanner != null)
                _exchangeProfitLoadBanner.SetActive(_hasExchangeProfitLoadPlan);
            if (_exchangeProfitLoopBtn != null)
                _exchangeProfitLoopBtn.gameObject.SetActive(TacSimFeatureSwitches.TradeLoops);

            if (_listingsViewportRect != null)
            {
                _listingsViewportRect.offsetMax = new Vector2(-4f, bannerCursorTop - 4f);
            }
            if (_vendorHoldPaneRect != null)
            {
                _vendorHoldPaneRect.offsetMax = new Vector2(0f, bannerCursorTop - 4f);
            }
            RebuildVendorHoldPane();

            HighlightedQuestListingCount = 0;
            FirstExchangeListingIdSnapshot = 0;
            FirstExchangeListingTextSnapshot = string.Empty;
            VisibleExchangeListingCardCount = 0;
            VisibleBulletinSpreadCardCount = 0;
            FirstBulletinSpreadSummarySnapshot = string.Empty;

            int totalListingCount = _boundTradeState.Listings.Count;
            int askListingCount = 0;
            int bidListingCount = 0;
            for (int i = 0; i < totalListingCount; i++)
            {
                if (_boundTradeState.Listings[i].IsWantedBid) bidListingCount++;
                else askListingCount++;
            }
            Func<string, string, (double days, double burnTonnes)?> liveChartLookup = (originPort, destPort) =>
            {
                string curOrigin = (_boundTradeState.ActiveVenue ?? string.Empty).Trim().ToLowerInvariant();
                if (string.IsNullOrEmpty(curOrigin) || !string.Equals(curOrigin, originPort, StringComparison.OrdinalIgnoreCase))
                    return null;
                var route = SolarMap?.CurrentFrame?.FindRouteForBodyOrPort(destPort);
                var passage = route != null ? (route.Loaded ?? route.Empty) : null;
                return passage != null && passage.CrewDays > 0.0
                    ? ((double days, double burnTonnes)?)(passage.CrewDays, passage.BurnTonnes)
                    : null;
            };
            var allBulletinSpreads = _boundTradeState.ComputeBulletinSpreadMatrix(
                searchQuery: null,
                onlyFromCurrentPort: false,
                sortByNetPerDay: _exchangeSpreadSortByNetPerDay,
                liveChartLookup: liveChartLookup);
            UpdateExchangeFilterCounts(totalListingCount, askListingCount, bidListingCount, allBulletinSpreads.Count);

            var contentRt = _listingsContentRoot.GetComponent<RectTransform>();
            if (_exchangeListingFilter == ExchangeListingFilter.Spreads)
            {
                for (int i = 0; i < _listingCardPool.Count; i++)
                    _listingCardPool[i].Root.SetActive(false);
                _loadMoreListingsRow.SetActive(false);

                var visibleSpreads = (!string.IsNullOrEmpty(_exchangeSearchQuery) || _exchangeSpreadsFromHereOnly)
                    ? _boundTradeState.ComputeBulletinSpreadMatrix(_exchangeSearchQuery, _exchangeSpreadsFromHereOnly, _exchangeSpreadSortByNetPerDay, liveChartLookup)
                    : allBulletinSpreads;
                VisibleBulletinSpreadCardCount = visibleSpreads.Count;

                if (visibleSpreads.Count == 0)
                {
                    if (_bulletinRoundTripBanner != null && _bulletinRoundTripBanner.activeSelf)
                _bulletinRoundTripBanner.SetActive(false);
            for (int i = 0; i < _spreadCardPool.Count; i++)
                        _spreadCardPool[i].Root.SetActive(false);
                    _emptyListingsText.text = allBulletinSpreads.Count > 0
                        ? $"No bulletin spreads match the current search/filter ({allBulletinSpreads.Count} system-wide corridors available)."
                        : "No profitable multi-port bulletin spreads cached yet — click <b>REFRESH BOARD</b> to pull the Daily Port Bulletin.";
                    _emptyListingsRow.SetActive(true);
                    if (contentRt != null)
                    {
                        contentRt.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 74f);
                        LayoutRebuilder.ForceRebuildLayoutImmediate(contentRt);
                    }
                    return;
                }

                _emptyListingsRow.SetActive(false);
                bool planBlocked = IsSailingPlanBlocked(out string planBlockedLabel);

                // Wave MP: Two-Leg Round-Trip Trade Loop Finder (A -> B -> A)
                _hasBulletinRoundTrip = false;
                _boundBulletinRoundTrip = default;
                BulletinRoundTripSummarySnapshot = string.Empty;
                var rtLoops = TacSimFeatureSwitches.TradeLoops
                    ? _boundTradeState.ComputeBestRoundTripBulletinLoops(_exchangeSpreadsFromHereOnly)
                    : null;
                bool showRtBanner = rtLoops != null && rtLoops.Count > 0;
                if (showRtBanner && _bulletinRoundTripBanner != null)
                {
                    var lp = rtLoops[0];
                    _hasBulletinRoundTrip = true;
                    _boundBulletinRoundTrip = lp;
                    long outCr = (long)Math.Round(lp.OutProfitMinor / 100.0);
                    long backCr = (long)Math.Round(lp.BackProfitMinor / 100.0);
                    long totalCr = (long)Math.Round(lp.CombinedProfitMinor / 100.0);
                    BulletinRoundTripSummarySnapshot =
                        $"ROUND-TRIP LOOP: {lp.PortAName} -> {lp.PortBName} -> {lp.PortAName} | Out {lp.OutQty}t {lp.OutGoodLabel} (+{outCr}cr) · Back {lp.BackQty}t {lp.BackGoodLabel} (+{backCr}cr) · Total +{totalCr}cr";
                    if (_bulletinRoundTripText != null)
                    {
                        _bulletinRoundTripText.text =
                            $"<color=#FFDD55><b>[ROUND-TRIP LOOP]</b></color> <b>{MushProtocol.EscapeUnityRichText(lp.PortAName)} → {MushProtocol.EscapeUnityRichText(lp.PortBName)} → {MushProtocol.EscapeUnityRichText(lp.PortAName)}</b> · Out {lp.OutQty}t {MushProtocol.EscapeUnityRichText(lp.OutGoodLabel)} (+{outCr}cr) · Back {lp.BackQty}t {MushProtocol.EscapeUnityRichText(lp.BackGoodLabel)} (+{backCr}cr) · <color=#66FFAA><b>Total +{totalCr}cr</b></color>";
                    }
                    if (_bulletinRoundTripBtn != null)
                    {
                        bool canQueueHere = !planBlocked && lp.StartsAtCurrentPort;
                        _bulletinRoundTripBtn.interactable = canQueueHere;
                        if (_bulletinRoundTripBtnLbl != null)
                        {
                            _bulletinRoundTripBtnLbl.text = planBlocked
                                ? planBlockedLabel
                                : (!lp.StartsAtCurrentPort
                                    ? $"STARTS AT {lp.PortAName.ToUpperInvariant()}"
                                    : $"QUEUE ROUND-TRIP (+{totalCr}cr)");
                        }
                        if (_bulletinRoundTripBtnBg != null)
                        {
                            _bulletinRoundTripBtnBg.color = !canQueueHere
                                ? new Color(0.24f, 0.24f, 0.28f)
                                : new Color(0.56f, 0.42f, 0.10f);
                        }
                        if (canQueueHere)
                            _twice.Redrawn(string.Join("\n", RoundTripCommands()), string.Empty, ShowRoundTripWaits);
                    }
                    _bulletinRoundTripBanner.SetActive(true);
                }
                else if (_bulletinRoundTripBanner != null)
                {
                    _bulletinRoundTripBanner.SetActive(false);
                }

                for (int i = 0; i < visibleSpreads.Count; i++)
                {
                    var sp = visibleSpreads[i];
                    var slot = GetOrCreatePooledSpreadCard(i);
                    slot.Root.name = $"Spread_{sp.GoodSlug}";
                    slot.Background.color = sp.IsBuyAtCurrentPort
                        ? new Color(0.06f, 0.22f, 0.17f, 0.96f)
                        : new Color(0.05f, 0.13f, 0.20f, 0.95f);
                    if (slot.IconImage != null)
                    {
                        var icon = TacSimUiTheme.GetCommodityIcon(sp.GoodSlug, out var tint);
                        slot.IconImage.sprite = icon;
                        slot.IconImage.color = tint;
                    }
                    string hereBadge = sp.IsBuyAtCurrentPort ? "<color=#55EE99><b>[BUY HERE]</b></color> " : string.Empty;
                    string titleLine = $"{hereBadge}<b>{MushProtocol.EscapeUnityRichText(sp.GoodLabel.ToUpperInvariant())}</b>  <color=#66EEAA>+{sp.UnitSpreadMinor / 100.0:0}cr/t (+{sp.RoiPercent:0}%)</color>";
                    string holdPart = sp.HoldLoadQty > 0
                        ? $"  |  <color=#FFEE88>Hold {sp.HoldLoadQty}t → Est. +{sp.EstLoadProfitMinor / 100.0:0}cr</color>"
                        : $"  |  <color=#99B8CC>Book {sp.BookDepthQty}t</color>";
                    string netPart = sp.RouteDays > 0.0
                        ? $"  |  ~{sp.RouteDays:0.0}d (-{sp.EstTripCostMinor / 100.0:0}cr fuel/stores) → Net {(sp.EstNetLoadProfitMinor >= 0 ? "+" : string.Empty)}{sp.EstNetLoadProfitMinor / 100.0:0}cr ({(sp.NetProfitPerDayMinor >= 0 ? "+" : string.Empty)}{sp.NetProfitPerDayMinor / 100.0:0}cr/d)"
                        : string.Empty;
                    string refinePart = !string.IsNullOrEmpty(sp.RefinedProductLabel) && sp.RefinedExtraPerInputMinor > 0L
                        ? $"  |  Refine → {MushProtocol.EscapeUnityRichText(sp.RefinedProductLabel)} (+{sp.RefinedExtraPerInputMinor / 100.0:0}cr/t {TacSimTradeAndShipState.BeforeWorksFee})"
                        : string.Empty;
                    string subLine = $"Buy {MushProtocol.EscapeUnityRichText(sp.BuyPortName)} @ {sp.BuyAskMinor / 100.0:0}cr → Sell {MushProtocol.EscapeUnityRichText(sp.SellPortName)} @ {sp.SellBidMinor / 100.0:0}cr{holdPart}{netPart}{refinePart}";
                    slot.TitleText.text = titleLine;
                    slot.SubText.text = subLine;
                    if (i == 0)
                        FirstBulletinSpreadSummarySnapshot = $"{sp.GoodLabel} | Buy {sp.BuyPortName} @ {sp.BuyAskMinor / 100}cr -> Sell {sp.SellPortName} @ {sp.SellBidMinor / 100}cr | +{sp.UnitSpreadMinor / 100}cr/t (+{sp.RoiPercent:0}%) | Hold {sp.HoldLoadQty}t -> +{sp.EstLoadProfitMinor / 100}cr{(sp.NetProfitPerDayMinor.HasValue ? $" | Net {(sp.NetProfitPerDayMinor >= 0 ? "+" : string.Empty)}{sp.NetProfitPerDayMinor / 100}cr/d" : string.Empty)}";

                    var capturedSp = sp;
                    bool showLoadPlan = TacSimFeatureSwitches.TradeLoops && sp.IsBuyAtCurrentPort && sp.HoldLoadQty > 0;
                    if (slot.LoadPlanButton != null)
                    {
                        slot.LoadPlanButton.gameObject.SetActive(showLoadPlan);
                        if (showLoadPlan)
                        {
                            // The filed plan can change while the row stays as it is, so each press works the run out again.
                            Func<List<string>> run = () => TacSimEconomyParsers.BuildArbitrageLoopCommands(
                                capturedSp.GoodSlug,
                                capturedSp.HoldLoadQty,
                                capturedSp.BuyAskMinor,
                                capturedSp.SellPortId,
                                capturedSp.SellBidMinor,
                                includeConsumableFill: false,
                                preDepartPortId: TacSimEconomyParsers.DepartureToBuyPort(CurrentSailingPlan(), capturedSp.BuyPortId, capturedSp.BuyPortId));
                            Action<bool> show = waits =>
                            {
                                if (slot.LoadPlanButtonLabel == null) return;
                                slot.LoadPlanButtonLabel.text = waits ? "CONFIRM PLAN" : "LOAD PLAN";
                                ApplyButtonNormalColor(slot.LoadPlanButton, waits ? new Color(0.72f, 0.28f, 0.14f) : new Color(0.18f, 0.48f, 0.42f));
                            };
                            slot.LoadPlanButton.interactable = !planBlocked;
                            show(false);
                            if (planBlocked)
                            {
                                slot.LoadPlanButtonLabel.text = planBlockedLabel;
                                ApplyButtonNormalColor(slot.LoadPlanButton, new Color(0.24f, 0.24f, 0.28f));
                            }
                            else
                            {
                                _twice.Redrawn(string.Join("\n", run()), string.Empty, show);
                            }
                            slot.OnLoadPlanClick = planBlocked ? null : (Action)(() =>
                            {
                                var commands = run();
                                if (HasRoomForRun(commands.Count) && _twice.Press(string.Join("\n", commands), string.Empty, show))
                                    FileSailingOrders(commands);
                            });
                        }
                        else
                        {
                            slot.OnLoadPlanClick = null;
                        }
                    }
                    if (sp.IsBuyAtCurrentPort)
                    {
                        slot.PrimaryButtonLabel.text = "FILTER BUY";
                        ApplyButtonNormalColor(slot.PrimaryButton, new Color(0.14f, 0.54f, 0.36f));
                        slot.PrimaryButton.interactable = true;
                        slot.OnPrimaryClick = () =>
                        {
                            _exchangeOnlyInHold = false;
                            _exchangeOnlyProfitable = false;
                            _exchangeSearchQuery = capturedSp.GoodLabel;
                            if (_exchangeSearchInput != null)
                                _exchangeSearchInput.SetTextWithoutNotify(capturedSp.GoodLabel);
                            if (_exchangeSearchClearBtn != null)
                                _exchangeSearchClearBtn.gameObject.SetActive(true);
                            SelectExchangeListingFilter(ExchangeListingFilter.BuyAsks);
                        };
                    }
                    else
                    {
                        slot.PrimaryButtonLabel.text = $"PLOT {sp.BuyPortId.ToUpperInvariant()}";
                        ApplyButtonNormalColor(slot.PrimaryButton, planBlocked ? new Color(0.24f, 0.24f, 0.28f) : new Color(0.14f, 0.44f, 0.56f));
                        slot.PrimaryButton.interactable = !planBlocked;
                        slot.OnPrimaryClick = planBlocked ? null : (Action)(() => PlotCorridorPortFromExchange(capturedSp.BuyPortId));
                    }

                    slot.SellPlotButtonLabel.text = $"SELL {sp.SellPortId.ToUpperInvariant()}";
                    ApplyButtonNormalColor(slot.SellPlotButton, planBlocked ? new Color(0.24f, 0.24f, 0.28f) : new Color(0.56f, 0.36f, 0.12f));
                    slot.SellPlotButton.interactable = !planBlocked;
                    slot.OnSellPlotClick = planBlocked ? null : (Action)(() => PlotCorridorPortFromExchange(capturedSp.SellPortId));

                    if (!slot.Root.activeSelf) slot.Root.SetActive(true);
                }
                for (int i = visibleSpreads.Count; i < _spreadCardPool.Count; i++)
                {
                    if (_spreadCardPool[i].Root.activeSelf)
                        _spreadCardPool[i].Root.SetActive(false);
                }
                if (contentRt != null)
                {
                    float rtExtra = (_bulletinRoundTripBanner != null && _bulletinRoundTripBanner.activeSelf) ? 52f : 0f;
                    float computedHeight = 16f + rtExtra + visibleSpreads.Count * 62f + Math.Max(0, visibleSpreads.Count - 1) * 6f;
                    contentRt.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, computedHeight);
                    LayoutRebuilder.ForceRebuildLayoutImmediate(contentRt);
                }
                if (_listingsScrollbar != null && _listingsViewportRect != null && contentRt != null)
                {
                    float vpH = _listingsViewportRect.rect.height > 1f ? _listingsViewportRect.rect.height : 350f;
                    float ctH = Math.Max(vpH, contentRt.sizeDelta.y);
                    _listingsScrollbar.size = Mathf.Clamp(vpH / ctH, 0.12f, 1f);
                }
                return;
            }

            if (_bulletinRoundTripBanner != null && _bulletinRoundTripBanner.activeSelf)
                _bulletinRoundTripBanner.SetActive(false);
            for (int i = 0; i < _spreadCardPool.Count; i++)
            {
                if (_spreadCardPool[i].Root.activeSelf)
                    _spreadCardPool[i].Root.SetActive(false);
            }

            if (totalListingCount == 0)
            {
                for (int i = 0; i < _listingCardPool.Count; i++)
                    _listingCardPool[i].Root.SetActive(false);
                _loadMoreListingsRow.SetActive(false);

                string safePortHint = MushProtocol.EscapeUnityRichText(_boundTradeState.AboardDockedPortHint);
                string boardNotice = _boundTradeState.BoardNotice;
                _emptyListingsText.text = boardNotice != null
                    ? MushProtocol.EscapeUnityRichText(boardNotice)
                    : !string.IsNullOrEmpty(safePortHint)
                    ? $"You are aboard your hull at <b>{safePortHint}</b> — step ashore (<b>+ship/leave</b>) to trade on the port exchange."
                    : _boundTradeState.ActiveVenue.Length > 0
                    ? "Nothing is for sale."
                    : "No cached listings yet — visit a port exchange/chandlery or click <b>REFRESH BOARD</b>.";
                _emptyListingsRow.SetActive(true);
                if (contentRt != null)
                {
                    contentRt.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 74f);
                    LayoutRebuilder.ForceRebuildLayoutImmediate(contentRt);
                }
                return;
            }

            int count = totalListingCount;
            List<MarketListingRow> orderedListings;
            if (hasQuestNeed)
            {
                orderedListings = new List<MarketListingRow>(count);
                var restListings = new List<MarketListingRow>(count);
                for (int i = 0; i < count; i++)
                {
                    var candidate = _boundTradeState.Listings[i];
                    if (questNeed.MatchesListing(candidate) || IsRestockAsk(candidate, showSailJump)) orderedListings.Add(candidate);
                    else restListings.Add(candidate);
                }
                orderedListings.AddRange(restListings);
            }
            else if (hasRefitPrep && !refitReadiness.Ready)
            {
                orderedListings = new List<MarketListingRow>(count);
                var restListings = new List<MarketListingRow>(count);
                for (int i = 0; i < count; i++)
                {
                    var candidate = _boundTradeState.Listings[i];
                    if (IsRefitClearBid(candidate, refitReadiness)) orderedListings.Add(candidate);
                    else restListings.Add(candidate);
                }
                orderedListings.AddRange(restListings);
            }
            else if (hasPreExpRestock)
            {
                orderedListings = new List<MarketListingRow>(count);
                var restListings = new List<MarketListingRow>(count);
                for (int i = 0; i < count; i++)
                {
                    var candidate = _boundTradeState.Listings[i];
                    if (IsRestockAsk(candidate, true)) orderedListings.Add(candidate);
                    else restListings.Add(candidate);
                }
                orderedListings.AddRange(restListings);
            }
            else
            {
                orderedListings = _boundTradeState.Listings;
            }

            bool hasSearchOrQuickFilter = !string.IsNullOrEmpty(_exchangeSearchQuery) || _exchangeOnlyInHold || _exchangeOnlyProfitable;
            List<MarketListingRow> visibleListings;
            if (_exchangeListingFilter == ExchangeListingFilter.All && !hasSearchOrQuickFilter)
            {
                visibleListings = orderedListings;
            }
            else
            {
                bool filterBySide = _exchangeListingFilter != ExchangeListingFilter.All;
                bool wantBids = _exchangeListingFilter == ExchangeListingFilter.SellBids;
                visibleListings = new List<MarketListingRow>(orderedListings.Count);
                for (int i = 0; i < orderedListings.Count; i++)
                {
                    var cand = orderedListings[i];
                    if (filterBySide && cand.IsWantedBid != wantBids) continue;
                    if (hasSearchOrQuickFilter && !MatchesExchangeSearchAndQuickFilters(cand)) continue;
                    visibleListings.Add(cand);
                }
            }

            int visibleCount = visibleListings.Count;
            VisibleExchangeListingCardCount = visibleCount;
            if (visibleCount == 0)
            {
                for (int i = 0; i < _listingCardPool.Count; i++)
                    _listingCardPool[i].Root.SetActive(false);
                _loadMoreListingsRow.SetActive(false);
                if (hasSearchOrQuickFilter)
                {
                    _emptyListingsText.text = $"No listings match the current search/filter ({totalListingCount} total at this desk) — clear the filter bar to show all.";
                }
                else
                {
                    _emptyListingsText.text = _exchangeListingFilter == ExchangeListingFilter.BuyAsks
                        ? "No <b>BUY (ASK)</b> listings at this desk — click <b>ALL</b> or <b>SELL</b> to view bids."
                        : "No <b>SELL (BID)</b> listings at this desk — click <b>ALL</b> or <b>BUY</b> to view asks.";
                }
                _emptyListingsRow.SetActive(true);
                if (contentRt != null)
                {
                    contentRt.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 74f);
                    LayoutRebuilder.ForceRebuildLayoutImmediate(contentRt);
                }
                return;
            }

            _emptyListingsRow.SetActive(false);
            for (int i = 0; i < visibleCount; i++)
            {
                var row = visibleListings[i];
                if (i == 0) FirstExchangeListingIdSnapshot = row.ListingId;
                var good = _boundTradeState.FindGoodByNameOrCode(row.GoodCode);
                var slot = GetOrCreatePooledListingCard(i);
                bool isTradeMatch = hasQuestNeed && questNeed.MatchesListing(row);
                bool isRestockAsk = !isTradeMatch && IsRestockAsk(row, allowRestockAsks);
                bool isRefitClear = hasRefitPrep && IsRefitClearBid(row, refitReadiness);
                bool isQuestMatch = isTradeMatch || isRestockAsk || isRefitClear;
                if (isQuestMatch) HighlightedQuestListingCount++;

                slot.Root.name = $"Listing_{row.ListingId}";
                slot.Background.color = isQuestMatch
                    ? new Color(0.24f, 0.19f, 0.06f, 0.96f)
                    : (row.IsWantedBid
                        ? new Color(0.13f, 0.10f, 0.06f, 0.94f)
                        : new Color(0.06f, 0.12f, 0.18f, 0.94f));

                if (slot.IconImage != null)
                {
                    var itemIcon = TacSimUiTheme.GetCommodityIcon(!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName, out var iconTint);
                    slot.IconImage.sprite = itemIcon;
                    slot.IconImage.color = iconTint;
                }

                bool hasRowOverride = _listingRowQuantities.TryGetValue(row.ListingId, out int rowStepQty) && rowStepQty > 0;
                int desiredQty = row.SoldWhole ? row.Quantity : hasRowOverride ? rowStepQty : Mathf.Max(1, _boundTradeState.SelectedTradeQuantity);
                bool useMaxMode = !row.SoldWhole && !hasRowOverride && _boundTradeState.SelectedSellAll;
                long unitMinor = row.UnitPriceMinor > 0 ? row.UnitPriceMinor : (long)Math.Round(row.UnitPriceMajor * 100m);

                int ownedQty = Math.Max(
                    _boundTradeState.GetHoldCommodityQuantity(row.GoodCode),
                    _boundTradeState.GetHoldCommodityQuantity(row.ItemName));

                int freeUnits = !row.IsWantedBid ? ComputeFreeUnitsForGood(good) : 0;
                int buyQty = !row.IsWantedBid
                    ? (useMaxMode ? Mathf.Min(row.Quantity, freeUnits) : Mathf.Min(row.Quantity, desiredQty))
                    : 0;
                bool sellAll = row.IsWantedBid && useMaxMode;
                int maxSellQty = row.IsWantedBid ? ComputeMaxStepperQuantity(row) : 0;
                int sellQty = row.IsWantedBid ? Mathf.Clamp(desiredQty, 1, maxSellQty) : 0;

                string questPrefix = isRefitClear
                    ? "<color=#FFDD44><b>[REFIT CLEAR]</b></color> "
                    : (isRestockAsk
                        ? "<color=#FFDD44><b>[RESTOCK]</b></color> "
                        : (isTradeMatch ? "<color=#FFDD44><b>[QUEST]</b></color> " : string.Empty));
                string badge = row.IsWantedBid ? $"<color=#FFBB55>[BID #{row.ListingId}]</color>" : $"<color=#55DDFF>[ASK #{row.ListingId}]</color>";
                string measureInfo = string.Empty;
                if (good != null && good.Stowage == "stow.bulk")
                    measureInfo = $" <color=#7799B5>({good.VolumeLPerUnit / 1000f:0.0} m³/t)</color>";
                else if (good != null && good.Stowage == "stow.propellant")
                    measureInfo = " <color=#DDA055>(tank)</color>";
                else if (good != null && good.Stowage == "stow.provisions")
                    measureInfo = " <color=#B599EE>(stores)</color>";

                string rawVendor = string.IsNullOrEmpty(row.VendorName) ? row.Venue : row.VendorName;
                string vendorClause = MushProtocol.EscapeUnityRichText(rawVendor);
                string safeItem = MushProtocol.EscapeUnityRichText((row.ItemName ?? string.Empty).ToUpperInvariant());
                string safePrice = MushProtocol.EscapeUnityRichText(row.UnitPriceText);

                string ownedBadge = ownedQty > 0
                    ? $"  <color=#55EEFF><b>[Owned: {ownedQty}]</b></color>"
                    : "  <color=#6E8799>[Owned: 0]</color>";

                string askGuidance = string.Empty;
                if (!row.IsWantedBid)
                {
                    string venueForHint = !string.IsNullOrEmpty(_boundTradeState.ActiveVenue) ? _boundTradeState.ActiveVenue : row.Venue;
                    string marginHint = _boundTradeState.FormatBulletinResaleHint(venueForHint, row.GoodCode, row.UnitPriceMinor);
                    if (!string.IsNullOrEmpty(marginHint))
                        askGuidance += $"  <color=#66EEAA>{MushProtocol.EscapeUnityRichText(marginHint)}</color>";
                    if (buyQty > 1 && _boundTradeState.TryComputeAskResaleProfit(venueForHint, row, buyQty, out long projProfitMinor, out _) && projProfitMinor > 0)
                        askGuidance += $"  <color=#66EEAA>[Est. +{projProfitMinor / 100.0:0}cr total]</color>";
                    if (!string.IsNullOrEmpty(_boundTradeState.ShipHullId))
                    {
                        if (freeUnits >= 0)
                        {
                            askGuidance += buyQty > freeUnits
                                ? $"  <color=#FFAA55>(Fits: {freeUnits} · Tight)</color>"
                                : $"  <color=#88CCDD>(Fits: {freeUnits})</color>";
                        }
                    }
                    if (unitMinor > 0 && buyQty > 0 && _boundTradeState.CreditsMinor >= 0 &&
                        !string.Equals(_boundTradeState.CreditsText, "— cr", StringComparison.Ordinal))
                    {
                        long lineCostMinor = unitMinor * (long)buyQty;
                        if (lineCostMinor > _boundTradeState.CreditsMinor)
                        {
                            long shortMinor = lineCostMinor - _boundTradeState.CreditsMinor;
                            askGuidance += $"  <color=#FF8877>[Short {shortMinor / 100.0:0}cr]</color>";
                        }
                    }
                }
                else if (ownedQty > 0 && _boundTradeState.IsShipDockedHere)
                {
                    // The cost is the hold's, so a sale from the locker shows no profit.
                    int previewSellQty = sellAll ? maxSellQty : sellQty;
                    if (_boundTradeState.TryComputeBidProfitPreview(row, previewSellQty, out long grossMinor, out long netProfitMinor, out string costSrc, out bool hasBasis))
                    {
                        if (!hasBasis)
                            askGuidance += "  <color=#AABBCC>[Cost unknown]</color>";
                        else if (string.Equals(costSrc, "mined", StringComparison.OrdinalIgnoreCase))
                            askGuidance += $"  <color=#66EEAA>[Mined: +{grossMinor / 100.0:0}cr net]</color>";
                        else if (netProfitMinor > 0)
                            askGuidance += $"  <color=#66EEAA>[Est. +{netProfitMinor / 100.0:0}cr profit]</color>";
                        else if (netProfitMinor < 0)
                            askGuidance += $"  <color=#FF8877>[Est. -{Math.Abs(netProfitMinor) / 100.0:0}cr loss]</color>";
                        else
                            askGuidance += "  <color=#AABBCC>[Break-even]</color>";
                    }
                }
                string lotNote = row.IsWantedBid && !row.IsFunded
                    ? "  <color=#CC8877>(unfunded)</color>"
                    : row.SoldWhole ? "  <color=#FFCC66>(sold whole)</color>" : string.Empty;
                slot.Description.text = $"{questPrefix}{badge} <b>{safeItem}</b>{measureInfo}{ownedBadge}\n<b>{(row.QuantityUnknown ? TacSimFeedWords.Unknown : row.Quantity.ToString(CultureInfo.InvariantCulture))}</b> × <color=#77FFBB>{safePrice}</color> <color=#99B8CC>[{vendorClause}]</color>{askGuidance}{lotNote}";
                if (i == 0) FirstExchangeListingTextSnapshot = slot.Description.text;

                ulong capturedId = row.ListingId;
                slot.OnDecClick = () => StepListingQuantityForTests(capturedId, -1);
                slot.OnIncClick = () => StepListingQuantityForTests(capturedId, +1);
                slot.OnMaxClick = () => SetListingMaxQuantityForTests(capturedId);
                slot.DecButton.interactable = slot.IncButton.interactable = slot.MaxButton.interactable = !row.SoldWhole;

                if (!row.IsWantedBid)
                {
                    bool canBuy = row.Quantity > 0 && (!useMaxMode || freeUnits > 0) && buyQty > 0 && unitMinor > 0;
                    var capturedRow = row;
                    int capturedQty = buyQty;
                    bool capturedMaxFit = useMaxMode;

                    if (slot.QtyStepText != null)
                        slot.QtyStepText.text = useMaxMode ? (buyQty > 0 ? buyQty.ToString() : "0") : desiredQty.ToString();

                    string costSuffix = unitMinor > 0 ? $"\n({(unitMinor * (long)buyQty / 100.0):0}cr)" : string.Empty;

                    slot.ActionButtonLabel.text = !canBuy
                        ? (row.QuantityUnknown || unitMinor <= 0 ? "UNKNOWN" : row.Quantity <= 0 ? "SOLD OUT" : "HOLD FULL")
                        : $"BUY {buyQty}{costSuffix}";
                    ApplyButtonNormalColor(slot.ActionButton, canBuy ? new Color(0.14f, 0.52f, 0.36f) : new Color(0.25f, 0.25f, 0.28f));
                    string buyCmd = canBuy ? _boundTradeState.FormatOneClickAtomicBuyCommand(row.ListingId, buyQty, unitMinor) : null;
                    string buyTotal = FormatTotal(unitMinor * buyQty);
                    var buyLabel = slot.ActionButtonLabel;
                    if (canBuy && IsTradeOut(buyCmd))
                    {
                        canBuy = false;
                        buyLabel.text = SentLabel;
                    }
                    slot.ActionButton.interactable = canBuy;
                    _twice.RedrawnToPay(buyCmd, buyTotal, buyLabel);
                    slot.OnActionClick = canBuy
                        ? (Action)(() =>
                        {
                            if (!_twice.PressToPay(buyCmd, buyTotal, buyLabel)) return;
                            OnMarketBuyRequested?.Invoke(capturedRow, capturedQty, capturedMaxFit);
                            NoteTradeSent(buyCmd);
                            RefreshTradeTerminal();
                        })
                        : null;
                }
                else
                {
                    if (slot.QtyStepText != null)
                        slot.QtyStepText.text = sellAll ? "ALL" : sellQty.ToString();
                    string revSuffix = string.Empty;
                    int? sellable = _boundTradeState.SellableInto(row);
                    bool canSell = row.IsFunded && sellable.HasValue;
                    if (unitMinor > 0)
                    {
                        if (sellAll && sellable > 0)
                        {
                            revSuffix = $"\n(+{(unitMinor * (long)maxSellQty / 100.0):0}cr)";
                        }
                        else if (!sellAll)
                        {
                            revSuffix = $"\n(+{(unitMinor * (long)sellQty / 100.0):0}cr)";
                        }
                    }
                    string btnLbl = row.QuantityUnknown ? "UNKNOWN" : !row.IsFunded ? "UNFUNDED" : !canSell ? "NO SHIP HERE" : (sellAll ? $"SELL ALL{revSuffix}" : $"SELL {sellQty}{revSuffix}");
                    var capturedRow = row;
                    if (canSell && IsTradeOut(TacSimTradeAndShipState.SellCommandFor(row, sellQty, sellAll)))
                    {
                        canSell = false;
                        btnLbl = SentLabel;
                    }
                    slot.ActionButtonLabel.text = btnLbl;
                    ApplyButtonNormalColor(slot.ActionButton, canSell ? new Color(0.56f, 0.36f, 0.12f) : new Color(0.25f, 0.25f, 0.28f));
                    slot.ActionButton.interactable = canSell;
                    slot.OnActionClick = canSell
                        ? (Action)(() => Sell(capturedRow, sellQty, sellAll))
                        : null;
                }

                if (!slot.Root.activeSelf) slot.Root.SetActive(true);
            }

            for (int i = visibleCount; i < _listingCardPool.Count; i++)
            {
                if (_listingCardPool[i].Root.activeSelf)
                    _listingCardPool[i].Root.SetActive(false);
            }

            bool showLoadMore = _boundTradeState.NextAfterListingId.HasValue;
            if (showLoadMore)
            {
                ulong afterId = _boundTradeState.NextAfterListingId.Value;
                _loadMoreAction = () => OnLoadMoreTradeRequested?.Invoke(afterId);
                _loadMoreListingsRow.SetActive(true);
                _loadMoreListingsRow.transform.SetAsLastSibling();
            }
            else
            {
                _loadMoreAction = null;
                _loadMoreListingsRow.SetActive(false);
            }

            if (contentRt != null)
            {
                // A board that may be out of date says so above its rows.
                string stale = _boundTradeState.BoardNotice;
                if (stale != null)
                {
                    _emptyListingsText.text = MushProtocol.EscapeUnityRichText(stale);
                    _emptyListingsRow.SetActive(true);
                    _emptyListingsRow.transform.SetAsFirstSibling();
                }
                float computedHeight = 16f + (stale != null ? 64f : 0f) + visibleCount * 58f + Math.Max(0, visibleCount - 1) * 6f + (showLoadMore ? 48f : 0f);
                contentRt.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, computedHeight);
                LayoutRebuilder.ForceRebuildLayoutImmediate(contentRt);
            }
            if (_listingsScrollbar != null && _listingsViewportRect != null && contentRt != null)
            {
                float vpH = _listingsViewportRect.rect.height > 1f ? _listingsViewportRect.rect.height : 350f;
                float ctH = Math.Max(vpH, contentRt.sizeDelta.y);
                _listingsScrollbar.size = Mathf.Clamp(vpH / ctH, 0.12f, 1f);
            }
        }

        private string SailingPlanName =>
            _lastParsedSailingPlan != null ? $"revision {_lastParsedSailingPlan.Revision}, {ParsedSailingOrderCount} orders" : string.Empty;

        private void ShowSailingClearWaits(bool waits)
        {
            if (_sailingClearQueueBtnLbl != null) _sailingClearQueueBtnLbl.text = waits ? "Confirm Clear?" : "Clear Queue";
            var img = _sailingClearQueueBtn != null ? _sailingClearQueueBtn.GetComponent<Image>() : null;
            if (img != null) img.color = waits ? new Color(0.76f, 0.16f, 0.18f) : new Color(0.44f, 0.18f, 0.20f);
        }

        private bool TriggerSailingClearQueue()
        {
            if (ParsedSailingOrderCount <= 0) return false;
            if (!_twice.Press("+ship/order clear", SailingPlanName, ShowSailingClearWaits)) return false;
            OnCommandSubmitted?.Invoke("+ship/order clear");
            OnCommandSubmitted?.Invoke("+ship/orders");
            return true;
        }

        /// <summary>Puts the leg builder back to what it opens with.</summary>
        private void ResetSailingLegBuilder()
        {
            _sailingLegAction = "buy";
            _sailingLegIsBuy = true;
            _sailingLegGoodIndex = 0;
            _sailingLegQtyMode = "count";
            _sailingLegSavedQtyText = "10";
            _sailingLegSavedAwaitHoursText = string.Empty;
            _sailingAwaitRigSlot = 0;
            _sailingAwaitUntilHours = 0;
            _sailingDepartAtIndex = 0;
            _sailingDepartThrottleIndex = 0;
            _sailingDepartAtCustom = string.Empty;
            _sailingDepartUntilCustom = string.Empty;
            if (_sailingLegQtyInput != null) _sailingLegQtyInput.text = _sailingLegSavedQtyText;
            if (_sailingLegLimitInput != null) _sailingLegLimitInput.text = string.Empty;
            RefreshSailingLegPreview();
        }

        private void RefreshSailingLegPreview()
        {
            bool queueFull = IsSailingPlanQueueFull;
            if (_sailingLegAction == "depart")
            {
                string destPort = !string.IsNullOrEmpty(_sailingDepartDestOverride)
                    ? _sailingDepartDestOverride
                    : (_boundTradeState != null && !string.IsNullOrEmpty(_boundTradeState.SelectedDestinationPort)
                        ? _boundTradeState.SelectedDestinationPort
                        : "stickney");
                string atTok = _sailingLegQtyInput != null && !string.IsNullOrWhiteSpace(_sailingLegQtyInput.text)
                    ? _sailingLegQtyInput.text.Trim()
                    : _sailingDepartAtCustom;
                string untilTok = _sailingLegLimitInput != null && !string.IsNullOrWhiteSpace(_sailingLegLimitInput.text)
                    ? _sailingLegLimitInput.text.Trim()
                    : _sailingDepartUntilCustom;
                int th = TacSimEconomyParsers.DepartThrottlePresets[Mathf.Clamp(_sailingDepartThrottleIndex, 0, TacSimEconomyParsers.DepartThrottlePresets.Length - 1)];
                bool viaK = _sailingDepartViaOverride || (_boundTradeState != null && _boundTradeState.PreferViaKirkwood);
                if (_sailingLegActionBtnLbl != null)
                    _sailingLegActionBtnLbl.text = "LEG: DEPART";
                if (_sailingLegGoodBtnLbl != null)
                    _sailingLegGoodBtnLbl.text = string.IsNullOrEmpty(atTok) ? "At: Now" : $"At: {atTok}";
                if (_sailingLegQtyModeBtnLbl != null)
                    _sailingLegQtyModeBtnLbl.text = $"Thr: {th / 10}%";
                _sailingLegPreviewCmd = TacSimEconomyParsers.FormatSailingOrderLegCommand(
                    "depart",
                    destPortId: destPort,
                    viaKirkwood: viaK,
                    departAt: atTok,
                    departUntil: untilTok,
                    throttlePermille: th);
                _sailingLegClampQty = 0;
                if (_sailingLegQueueBtn != null) _sailingLegQueueBtn.interactable = !queueFull && !string.IsNullOrEmpty(_sailingLegPreviewCmd);
                if (_sailingLegQueueBtnLbl != null)
                    _sailingLegQueueBtnLbl.text = queueFull ? $"QUEUE FULL ({ActiveSailingOrderCount}/{ParsedSailingPlan.MaxOrders})" : "+ Queue Leg";
                if (_sailingLegPreviewStrip != null && _sailingLegPreviewLabel != null)
                {
                    bool invalid = string.IsNullOrEmpty(_sailingLegPreviewCmd);
                    string departTag = queueFull
                        ? "<color=#FFAA55><b>[QUEUE FULL]</b></color>"
                        : (invalid ? "<color=#FF7766><b>[INVALID SCHEDULE]</b></color>" : "<color=#55EECC><b>[SCHEDULED DEPART]</b></color>");
                    _sailingLegPreviewLabel.text = invalid
                        ? $"{departTag} Check at= (now|HH:MM|daily HH:MM|+Nh|+Nm) and until= (+Nh|+Nm <= 24h)"
                        : $"{departTag} {MushProtocol.EscapeUnityRichText(_sailingLegPreviewCmd)}";
                    SetRect(_sailingLegPreviewLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(-12f, -2f));
                    if (_sailingLegPreviewBg != null)
                        _sailingLegPreviewBg.color = (queueFull || invalid) ? new Color(0.24f, 0.13f, 0.08f, 0.96f) : new Color(0.05f, 0.16f, 0.22f, 0.96f);
                    if (_sailingLegClampBtn != null) _sailingLegClampBtn.gameObject.SetActive(false);
                    _sailingLegPreviewStrip.SetActive(true);
                }
                return;
            }
            if (_sailingLegAction == "await")
            {
                int untilH = _sailingAwaitUntilHours;
                if (_sailingLegQtyInput != null && !string.IsNullOrWhiteSpace(_sailingLegQtyInput.text))
                {
                    if (int.TryParse(_sailingLegQtyInput.text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedH) && parsedH > 0)
                        untilH = Mathf.Clamp(parsedH, 1, TacSimEconomyParsers.MaxAwaitRigIcHours);
                }
                if (_sailingLegActionBtnLbl != null)
                    _sailingLegActionBtnLbl.text = "LEG: AWAIT TV";
                if (_sailingLegGoodBtnLbl != null)
                    _sailingLegGoodBtnLbl.text = _sailingAwaitRigSlot > 0 ? $"Rig #{_sailingAwaitRigSlot}" : "All Rigs";
                if (_sailingLegQtyModeBtnLbl != null)
                    _sailingLegQtyModeBtnLbl.text = untilH > 0 ? $"Cap: {untilH}h" : $"Cap: {TacSimEconomyParsers.MaxAwaitRigIcHours}h";
                _sailingLegPreviewCmd = TacSimEconomyParsers.FormatSailingOrderLegCommand(
                    "await",
                    awaitRigSlot: _sailingAwaitRigSlot,
                    awaitUntilIcHours: untilH);
                _sailingLegClampQty = 0;
                if (_sailingLegQueueBtn != null) _sailingLegQueueBtn.interactable = !queueFull && !string.IsNullOrEmpty(_sailingLegPreviewCmd);
                if (_sailingLegQueueBtnLbl != null)
                    _sailingLegQueueBtnLbl.text = queueFull ? $"QUEUE FULL ({ActiveSailingOrderCount}/{ParsedSailingPlan.MaxOrders})" : "+ Queue Leg";
                if (_sailingLegPreviewStrip != null && _sailingLegPreviewLabel != null)
                {
                    string targetLabel = _sailingAwaitRigSlot > 0 ? $"Rig #{_sailingAwaitRigSlot}" : "all surface rigs";
                    int capH = untilH > 0 ? untilH : TacSimEconomyParsers.MaxAwaitRigIcHours;
                    string queueClause = queueFull ? $" · QUEUE FULL ({ActiveSailingOrderCount}/{ParsedSailingPlan.MaxOrders})" : string.Empty;
                    string awaitTag = queueFull ? "<color=#FFAA55><b>[QUEUE FULL]</b></color>" : "<color=#55EEAA><b>[MINING BRIDGE]</b></color>";
                    _sailingLegPreviewLabel.text = $"{awaitTag} Await {targetLabel} parked in bay (cap {capH} IC h) before next leg{queueClause}";
                    SetRect(_sailingLegPreviewLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(-12f, -2f));
                    if (_sailingLegPreviewBg != null)
                        _sailingLegPreviewBg.color = queueFull ? new Color(0.24f, 0.13f, 0.08f, 0.96f) : new Color(0.05f, 0.18f, 0.20f, 0.96f);
                    if (_sailingLegClampBtn != null) _sailingLegClampBtn.gameObject.SetActive(false);
                    _sailingLegPreviewStrip.SetActive(true);
                }
                return;
            }

            string good = SailingLegGoods[Mathf.Clamp(_sailingLegGoodIndex, 0, SailingLegGoods.Length - 1)];
            bool isCons = good == "propellant" || good == "provisions";
            if (_sailingLegIsBuy && _sailingLegQtyMode == "all") _sailingLegQtyMode = "count";
            if (_sailingLegIsBuy && _sailingLegQtyMode == "fill" && !isCons) _sailingLegQtyMode = "count";
            if (!_sailingLegIsBuy && _sailingLegQtyMode == "fill") _sailingLegQtyMode = "all";

            if (_sailingLegActionBtnLbl != null)
                _sailingLegActionBtnLbl.text = _sailingLegIsBuy ? "LEG: BUY" : "LEG: SELL";
            if (_sailingLegGoodBtnLbl != null)
                _sailingLegGoodBtnLbl.text = $"Good: {good}";
            if (_sailingLegQtyModeBtnLbl != null)
                _sailingLegQtyModeBtnLbl.text = _sailingLegQtyMode == "fill"
                    ? "Mode: Fill"
                    : (_sailingLegQtyMode == "all" ? "Mode: All" : "Mode: Qty");

            int qty = 10;
            if (_sailingLegQtyInput != null && int.TryParse(_sailingLegQtyInput.text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedQty) && parsedQty > 0)
                qty = parsedQty;
            int limitCr = 0;
            if (_sailingLegLimitInput != null && int.TryParse(_sailingLegLimitInput.text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedLim) && parsedLim > 0)
                limitCr = parsedLim;

            string qtyTok = _sailingLegQtyMode == "fill" ? "fill" : (_sailingLegQtyMode == "all" ? "all" : qty.ToString(CultureInfo.InvariantCulture));
            string actTok = _sailingLegIsBuy ? "buy" : "sell";
            string limTok = limitCr > 0 ? (_sailingLegIsBuy ? $" max={limitCr}" : $" min={limitCr}") : string.Empty;
            _sailingLegPreviewCmd = $"+ship/order {actTok} {good} {qtyTok}{limTok} short=partial";

            if (_sailingLegQueueBtn != null) _sailingLegQueueBtn.interactable = !queueFull && !string.IsNullOrEmpty(_sailingLegPreviewCmd);
            if (_sailingLegQueueBtnLbl != null)
                _sailingLegQueueBtnLbl.text = queueFull ? $"QUEUE FULL ({ActiveSailingOrderCount}/{ParsedSailingPlan.MaxOrders})" : "+ Queue Leg";

            if (_sailingLegPreviewStrip == null || _sailingLegPreviewLabel == null || _boundTradeState == null)
            {
                _sailingLegClampQty = 0;
                if (_sailingLegPreviewStrip != null) _sailingLegPreviewStrip.SetActive(false);
                return;
            }

            string destCode = string.IsNullOrWhiteSpace(_boundTradeState.SelectedDestinationPort)
                ? "stickney"
                : _boundTradeState.SelectedDestinationPort.Trim();
            if (!_boundTradeState.TryEvaluateSailingOrderLegPreview(_sailingLegIsBuy, good, _sailingLegQtyMode, qty, limitCr, destCode, out var p))
            {
                _sailingLegClampQty = 0;
                _sailingLegPreviewStrip.SetActive(false);
                return;
            }

            _sailingLegClampQty = p.RecommendedClampQty;
            bool warn = p.ExceedsCapacity || p.ShortCredits || p.NotHeld || p.ExceedsHold || p.CapMismatch || (p.IsBuy && p.DestBidMinor > 0L && p.UnitMarginMinor < 0L);
            string tag = warn
                ? "<color=#FFAA55><b>[LEG CHECK]</b></color>"
                : "<color=#55EEAA><b>[LEG FIT]</b></color>";
            _sailingLegPreviewLabel.text = $"{tag} {MushProtocol.EscapeUnityRichText(p.SummaryText)}";
            bool hasClamp = _sailingLegClampQty > 0;
            SetRect(_sailingLegPreviewLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(hasClamp ? -146f : -12f, -2f));
            if (_sailingLegPreviewBg != null)
            {
                _sailingLegPreviewBg.color = warn
                    ? new Color(0.24f, 0.13f, 0.08f, 0.96f)
                    : new Color(0.05f, 0.16f, 0.22f, 0.96f);
            }
            if (_sailingLegClampBtn != null)
            {
                _sailingLegClampBtn.gameObject.SetActive(hasClamp);
                if (hasClamp && _sailingLegClampBtnLbl != null)
                    _sailingLegClampBtnLbl.text = $"CLAMP {_sailingLegClampQty}";
            }
            _sailingLegPreviewStrip.SetActive(true);
            if (_sailingOutputViewportRect != null)
            {
                float shift = IsSailingQuestBannerVisible ? -32f : 0f;
                _sailingOutputViewportRect.offsetMax = new Vector2(0f, -218f + shift);
            }
        }

        private void RefreshSailingOutputBox()
        {
            RefreshSailingLegPreview();
            if (_sailingPlanOutputText == null || _boundTradeState == null) return;
            string origin = ResolveCurrentOriginPortForSailing();
            string destCode = string.IsNullOrWhiteSpace(_boundTradeState.SelectedDestinationPort)
                ? "stickney"
                : _boundTradeState.SelectedDestinationPort.Trim();
            bool allowsKirkwood = TacSimTradeAndShipState.SupportsKirkwoodViaOption(origin, destCode);
            bool viaKirkwood = allowsKirkwood && _boundTradeState.PreferViaKirkwood;
            if (!allowsKirkwood && _boundTradeState.PreferViaKirkwood)
                _boundTradeState.PreferViaKirkwood = false;

            if (_sailingViaToggleBtn != null)
            {
                _sailingViaToggleBtn.gameObject.SetActive(allowsKirkwood);
                if (_sailingViaToggleLbl != null)
                    _sailingViaToggleLbl.text = viaKirkwood ? "Route: Via Kirkwood" : "Route: Direct Torch";
                var img = _sailingViaToggleBtn.GetComponent<Image>();
                if (img != null)
                    img.color = viaKirkwood ? new Color(0.50f, 0.36f, 0.12f) : new Color(0.16f, 0.38f, 0.54f);
            }

            var sb = new StringBuilder(640);
            string safeDest = MushProtocol.EscapeUnityRichText(destCode.ToUpperInvariant());
            string modeBadge = allowsKirkwood
                ? (viaKirkwood ? "VIA KIRKWOOD DEPOT (2 legs · customs picket)" : "DIRECT TORCH (1 leg · faster)")
                : "STANDARD CORRIDOR";
            sb.AppendFormat("<color=#66DDFF><b>SELECTED CORRIDOR DESTINATION:</b></color> {0}  <color=#88CCEE>[{1}]</color>\n", safeDest, modeBadge);

            var route = SolarMap?.CurrentFrame?.FindRouteForBodyOrPort(destCode);
            var passage = route != null ? (route.Loaded ?? route.Empty) : null;
            bool sailingLowFuel = false;
            bool sailingLowStores = false;
            int sailingNeedFuel = 0;
            int sailingNeedStores = 0;
            if (passage != null && (passage.TotalSeconds > 0.0 || passage.BurnTonnes > 0.0))
            {
                string realEta = TacSimTradeAndShipState.FormatRealTransitDuration(passage.TotalSeconds);
                double icDays = passage.TotalSeconds / 86400.0;
                sailingNeedFuel = Mathf.CeilToInt((float)passage.BurnTonnes);
                sailingNeedStores = Mathf.CeilToInt((float)passage.CrewDays);
                bool fuelOk = sailingNeedFuel <= 0 || _boundTradeState.TankTonnes >= sailingNeedFuel;
                bool storesOk = sailingNeedStores <= 0 || _boundTradeState.StoresCrewDays >= sailingNeedStores;
                sailingLowFuel = !fuelOk;
                sailingLowStores = !storesOk;
                string fuelTag = fuelOk
                    ? $"FUEL {_boundTradeState.TankTonnes}/{sailingNeedFuel}t"
                    : $"<color=#FFAA44>FUEL {_boundTradeState.TankTonnes}/{sailingNeedFuel}t [LOW +{sailingNeedFuel - _boundTradeState.TankTonnes}t]</color>";
                string storesTag = storesOk
                    ? $"STORES {_boundTradeState.StoresCrewDays}/{sailingNeedStores}d"
                    : $"<color=#FFAA44>STORES {_boundTradeState.StoresCrewDays}/{sailingNeedStores}d [LOW +{sailingNeedStores - _boundTradeState.StoresCrewDays}d]</color>";
                sb.AppendFormat("<color=#FFEE88><b>LIVE ROUTE PREVIEW:</b></color> {0} ({1:0.0}d IC)  ·  Empty hull: {2}  ·  {3}\n",
                    MushProtocol.EscapeUnityRichText(realEta), icDays, fuelTag, storesTag);
                if (fuelOk && storesOk)
                    sb.AppendLine($"<color={TacSimQuestJournal.PreflightColorHex(TacSimQuestJournal.PreflightTag(true))}><b>{TacSimQuestJournal.PreflightTag(true)}</b></color>");
            }

            // Wave 180: Guard Clear & Undock when route fuel/stores are short & surface 1-click inline top-up / step-ashore button
            bool sailingLowSupplies = sailingLowFuel || sailingLowStores;
            bool sailingPlanBlocked = IsSailingPlanBlocked(out string sailingPlanBlockedLabel);
            bool sailingUndockBlocked = IsSailingUndockBlocked(out string sailingUndockBlockedLabel);
            if (_sailingPlanBtn != null)
                _sailingPlanBtn.interactable = !sailingPlanBlocked;
            if (_sailingPlanBtnLbl != null)
                _sailingPlanBtnLbl.text = sailingPlanBlocked ? sailingPlanBlockedLabel : "Preview Route";
            if (_sailingDepartBtn != null)
                _sailingDepartBtn.interactable = !sailingUndockBlocked;
            if (_sailingDepartBtnLbl != null)
                _sailingDepartBtnLbl.text = sailingUndockBlocked ? sailingUndockBlockedLabel : "+ Queue Depart";
            if (_sailingUndockBtn != null)
            {
                _sailingUndockBtn.interactable = !sailingUndockBlocked;
                var uImg = _sailingUndockBtn.GetComponent<Image>();
                if (uImg != null)
                {
                    uImg.color = sailingUndockBlocked
                        ? new Color(0.38f, 0.16f, 0.16f)
                        : (sailingLowSupplies
                            ? new Color(0.58f, 0.34f, 0.08f)
                            : new Color(0.14f, 0.54f, 0.34f));
                }
            }
            if (_sailingUndockBtnLbl != null)
            {
                _sailingUndockBtnLbl.text = sailingUndockBlocked
                    ? sailingUndockBlockedLabel
                    : (sailingLowSupplies
                        ? (sailingLowFuel ? "Low Fuel — Undock" : "Low Stores — Undock")
                        : "Clear & Undock");
            }

            _sailingQuickTopUpIsStepAshore = false;
            _hasSailingQuickTopUpPlan = false;
            _sailingQuickTopUpPlan = default;
            bool showQuickTopUp = false;
            bool isRefitHoldClear = QuestJournal != null && QuestJournal.TryGetRefitHoldReadiness(_boundTradeState, out _);
            if (sailingLowSupplies && !isRefitHoldClear)
            {
                bool isAboardDocked = !string.IsNullOrEmpty(_boundTradeState.AboardDockedPortHint);
                if (isAboardDocked)
                {
                    if (!sailingUndockBlocked)
                    {
                        _sailingQuickTopUpIsStepAshore = true;
                        showQuickTopUp = true;
                        if (_sailingQuickTopUpLbl != null)
                            _sailingQuickTopUpLbl.text = "Step Ashore (Refuel)";
                        sb.AppendLine("<color=#FFAA44><b>Resupply:</b></color> Step ashore (+ship/leave) to top up supplies before undocking.");
                    }
                    else
                    {
                        sb.AppendFormat("<color=#FF7766><b>Resupply:</b></color> {0} — restock unavailable.\n",
                            MushProtocol.EscapeUnityRichText(sailingUndockBlockedLabel));
                    }
                }
                else if (_boundTradeState.TryComputeRouteSupplyTopUps(sailingNeedFuel, sailingNeedStores, destCode, out var sailTopUp))
                {
                    _hasSailingQuickTopUpPlan = true;
                    _sailingQuickTopUpPlan = sailTopUp;
                    showQuickTopUp = true;
                    if (_sailingQuickTopUpLbl != null)
                    {
                        if (sailTopUp.CanBuyAll)
                            _sailingQuickTopUpLbl.text = $"Top Up All ({sailTopUp.TotalCostMinor / 100.0:0.00}cr)";
                        else if (sailTopUp.HasFuel)
                            _sailingQuickTopUpLbl.text = $"Top Up +{sailTopUp.Fuel.BuyQuantity}t Fuel ({sailTopUp.Fuel.CostMinor / 100.0:0.00}cr)";
                        else
                            _sailingQuickTopUpLbl.text = $"Top Up +{sailTopUp.Stores.BuyQuantity}d Stores ({sailTopUp.Stores.CostMinor / 100.0:0.00}cr)";
                        DrawSpending(_sailingQuickTopUpLbl, SailingTopUpBuys(out long topUpMinor), topUpMinor);
                    }
                    var tParts = new List<string>(2);
                    if (sailTopUp.HasFuel)
                        tParts.Add($"Fuel +{sailTopUp.Fuel.BuyQuantity}t ({sailTopUp.Fuel.CostMinor / 100.0:0.00}cr)");
                    if (sailTopUp.HasStores)
                        tParts.Add($"Stores +{sailTopUp.Stores.BuyQuantity}d ({sailTopUp.Stores.CostMinor / 100.0:0.00}cr)");
                    sb.AppendFormat("<color=#4CE0FF><b>1-click top-up ready:</b></color> {0}\n", string.Join(" · ", tParts));
                }
            }
            if (_sailingQuickTopUpBtn != null)
                _sailingQuickTopUpBtn.gameObject.SetActive(showQuickTopUp);

            // Wave MB: Round-trip fuel reserve check, fuel/stores burn-adjusted trip margin, and empty-hold outbound trade tip
            var tripEcon = _boundTradeState.EvaluateSailingTripEconomics(destCode, sailingNeedFuel, sailingNeedStores);
            if (sailingNeedFuel > 0 && !sailingLowFuel && !tripEcon.RoundTripFuelReady)
            {
                sb.AppendFormat("<color=#FFCC66><b>ROUND-TRIP RESERVE:</b></color> Round trip short ({0}/{1}t — refuel +{2}t at destination)\n",
                    _boundTradeState.TankTonnes, tripEcon.RoundTripFuelTonnes, tripEcon.RoundTripFuelDeficit);
            }

            if (tripEcon.HasCargoPayout)
            {
                var destCargoPayout = tripEcon.CargoNetPnl.Payout;
                long netCr = tripEcon.CargoNetPnl.NetPnlMinor / 100;
                string nCol = netCr > 0 ? "#66EEAA" : (netCr < 0 ? "#FF8877" : "#AABBCC");
                string netTag = $" <color={nCol}>({tripEcon.CargoNetPnl.Label})</color>";
                sb.AppendFormat("<color=#66EEAA><b>CARGO PAYOUT:</b></color> {0} → Est. ~{1}cr{2} at {3}\n",
                    MushProtocol.EscapeUnityRichText(destCargoPayout.ItemSummary),
                    destCargoPayout.EstimatedGrossMinor / 100,
                    netTag,
                    MushProtocol.EscapeUnityRichText(destCargoPayout.DestinationLabel));
                if (tripEcon.TotalBurnCostMinor > 0)
                {
                    long burnCr = tripEcon.TotalBurnCostMinor / 100;
                    long tripNetCr = tripEcon.NetTripProfitMinor / 100;
                    string marginCol = tripNetCr > 0 ? "#66EEAA" : (tripNetCr < 0 ? "#FF8877" : "#FFCC66");
                    string marginLabel = tripEcon.CargoNetPnl.HasCostBasis ? "Net Trip" : "Gross − Burn";
                    sb.AppendFormat("<color=#FFEE88><b>TRIP MARGIN:</b></color> Burn ~{0}cr ({1}t fuel + {2}d stores) → <color={3}><b>{4} {5}{6}cr</b></color>\n",
                        burnCr,
                        tripEcon.NeedFuelTonnes,
                        tripEcon.NeedStoresDays,
                        marginCol,
                        marginLabel,
                        tripNetCr > 0 ? "+" : string.Empty,
                        tripNetCr);
                }
            }
            else if (_boundTradeState.HoldMassTonnes <= 0 &&
                     (_boundTradeState.CargoLots == null || _boundTradeState.CargoLots.Count == 0) &&
                     !(QuestJournal != null && QuestJournal.TryGetRefitHoldReadiness(_boundTradeState, out _)))
            {
                bool blockedForLoad = sailingUndockBlocked || !string.IsNullOrEmpty(_boundTradeState.AboardDockedPortHint);
                if (!blockedForLoad && _boundTradeState.TryFindBestOutboundArbitrageForPort(destCode, out var emptyArb))
                {
                    string qtyHint = emptyArb.LoadableQty > 0
                        ? $", est. +{emptyArb.EstTotalProfitMinor / 100}cr for {emptyArb.LoadableQty}t"
                        : string.Empty;
                    sb.AppendFormat("<color=#66EEAA><b>EMPTY HOLD TIP:</b></color> Load {0} @ {1}cr → Sell {2} @ {3}cr (+{4}cr/t{5}) before departing.\n",
                        MushProtocol.EscapeUnityRichText(emptyArb.ItemLabel),
                        emptyArb.AskUnitMinor / 100,
                        MushProtocol.EscapeUnityRichText(emptyArb.DestLabel),
                        emptyArb.DestBidMinor / 100,
                        emptyArb.UnitSpreadMinor / 100,
                        qtyHint);
                }
                else if (allowsKirkwood)
                {
                    sb.AppendFormat("<color=#AABBCC><b>CARGO HOLD:</b></color> Empty (0/{0}t) — consider loading corridor cargo at Exchange before departing.\n",
                        _boundTradeState.HoldMassLimitTonnes);
                }
            }
            // Wave MV: Destination Market Top Bids & Best Backhaul Brief (prevents empty return deadheading)
            SailingBackhaulSummarySnapshot = string.Empty;
            _hasDestBackhaul = false;
            _cachedDestBackhaul = default;
            if (_boundTradeState.TryEvaluateDestinationBackhaulBrief(destCode, out var destBrief))
            {
                _cachedDestBackhaul = destBrief;
                // The bids stand on their own; the run back has no route behind it.
                _hasDestBackhaul = TacSimFeatureSwitches.TradeLoops && destBrief.HasBackhaul;
                var bhSb = new System.Text.StringBuilder(192);
                if (!string.IsNullOrEmpty(destBrief.TopBidsSummary))
                {
                    sb.AppendFormat("<color=#66DDFF><b>DEST TOP BIDS ({0}):</b></color> {1}\n",
                        MushProtocol.EscapeUnityRichText(destBrief.DestPortName),
                        MushProtocol.EscapeUnityRichText(destBrief.TopBidsSummary));
                    bhSb.Append($"TOP BIDS ({destBrief.DestPortName}): {destBrief.TopBidsSummary}");
                }
                if (_hasDestBackhaul)
                {
                    sb.AppendFormat("<color=#77FFBB><b>BACKHAUL FROM {0}:</b></color> {1}\n",
                        MushProtocol.EscapeUnityRichText(destBrief.DestPortName.ToUpperInvariant()),
                        MushProtocol.EscapeUnityRichText(destBrief.BackhaulSummary));
                    if (bhSb.Length > 0) bhSb.Append(" | ");
                    bhSb.Append($"BACKHAUL: {destBrief.BackhaulSummary}");
                }
                SailingBackhaulSummarySnapshot = bhSb.ToString();
            }
            if (_sailingBackhaulBtn != null)
            {
                _sailingBackhaulBtn.gameObject.SetActive(_hasDestBackhaul);
                if (_hasDestBackhaul)
                {
                    bool blocked = IsSailingUndockBlocked(out string blockedLbl);
                    _sailingBackhaulBtn.interactable = !blocked;
                    if (_sailingBackhaulBtnLbl != null)
                    {
                        _sailingBackhaulBtnLbl.text = blocked
                            ? blockedLbl
                            : $"Queue Backhaul (+{Math.Round(_cachedDestBackhaul.EstProfitMinor / 100.0, MidpointRounding.AwayFromZero):0}cr)";
                    }
                    if (!blocked)
                        _twice.Redrawn(string.Join("\n", BackhaulCommands()), string.Empty, ShowBackhaulWaits);
                }
            }
            if (_boundTradeState.SailingOrderLines.Count > 0)
            {
                sb.AppendLine("<color=#88EEAA><b>QUEUED STANDING ORDERS:</b></color>");
                for (int i = 0; i < _boundTradeState.SailingOrderLines.Count; i++)
                    sb.AppendLine("  " + MushProtocol.EscapeUnityRichText(_boundTradeState.SailingOrderLines[i]));
            }
            var sailingLines = _tabEchoLines[TradeTerminalTab.Sailing];
            if (sailingLines.Count > 0)
            {
                sb.AppendLine("\n<color=#AADDFF><b>PORT / HELM TELEMETRY:</b></color>");
                for (int i = 0; i < sailingLines.Count; i++)
                    sb.AppendLine(sailingLines[i]);
            }
            _sailingPlanOutputText.text = sb.ToString();
            RefreshSailingOrderCards();
            LayoutRebuilder.ForceRebuildLayoutImmediate(_sailingPlanOutputText.rectTransform);
        }

        private bool TriggerQueueTopBulletinLoop()
        {
            if (!_hasTopSailingLoop || _boundTradeState == null || IsSailingUndockBlocked(out _))
                return false;
            var s = _cachedTopSailingLoop;
            if (s.HoldLoadQty <= 0 || string.IsNullOrEmpty(s.GoodSlug) || string.IsNullOrEmpty(s.SellPortId))
                return false;
            var cmds = TacSimEconomyParsers.BuildArbitrageLoopCommands(
                s.GoodSlug,
                s.HoldLoadQty,
                s.BuyAskMinor,
                s.SellPortId,
                s.SellBidMinor,
                includeConsumableFill: false,
                viaKirkwood: false,
                preDepartPortId: TacSimEconomyParsers.DepartureToBuyPort(CurrentSailingPlan(), s.BuyPortId, s.BuyPortId));
            _twice.Disarm();
            return FileSailingOrders(cmds);
        }

        private bool TriggerQueueDestinationBackhaul()
        {
            if (!_hasDestBackhaul || _boundTradeState == null || IsSailingUndockBlocked(out _))
                return false;
            var b = _cachedDestBackhaul;
            if (b.LoadableQty <= 0 || string.IsNullOrEmpty(b.GoodSlug) || string.IsNullOrEmpty(b.SellPortId))
                return false;
            var commands = BackhaulCommands();
            if (!HasRoomForRun(commands.Count)) return false;
            if (!_twice.Press(string.Join("\n", commands), string.Empty, ShowBackhaulWaits)) return true;
            return FileSailingOrders(commands);
        }

        private bool BackhaulNeedsDeparture => TacSimEconomyParsers.DepartureToBuyPort(
            CurrentSailingPlan(), ResolveCurrentOriginPortForSailing(), _cachedDestBackhaul.DestPortId) != null;

        private void ShowBackhaulWaits(bool waits)
        {
            if (_sailingBackhaulBtnLbl == null) return;
            long cr = (long)Math.Round(_cachedDestBackhaul.EstProfitMinor / 100.0, MidpointRounding.AwayFromZero);
            string what = waits && BackhaulNeedsDeparture ? "Depart + Backhaul" : "Backhaul";
            _sailingBackhaulBtnLbl.text = $"{(waits ? "Confirm" : "Queue")} {what} (+{cr}cr)";
        }

        private List<string> BackhaulCommands()
        {
            var b = _cachedDestBackhaul;
            string originPort = ResolveCurrentOriginPortForSailing();
            bool needsPreDepart = BackhaulNeedsDeparture;
            bool viaKirkwood = needsPreDepart &&
                TacSimTradeAndShipState.SupportsKirkwoodViaOption(originPort, b.DestPortId) &&
                _boundTradeState.PreferViaKirkwood;
            return TacSimEconomyParsers.BuildArbitrageLoopCommands(
                b.GoodSlug,
                b.LoadableQty,
                b.BuyAskMinor,
                b.SellPortId,
                b.SellBidMinor,
                includeConsumableFill: false,
                viaKirkwood: false,
                preDepartPortId: needsPreDepart ? b.DestPortId : null,
                preDepartViaKirkwood: viaKirkwood);
        }

        private void RefreshSailingOrderCards()
        {
            if (_sailingOrdersCardsPanel == null || _boundTradeState == null) return;
            SailingPlanPnlSnapshot = string.Empty;
            _hasTopSailingLoop = false;
            if (_sailingTopLoopBtn != null)
            {
                var spreads = TacSimFeatureSwitches.TradeLoops
                    ? _boundTradeState.ComputeBulletinSpreadMatrix(onlyFromCurrentPort: true)
                    : new List<TacSimTradeAndShipState.BulletinCommoditySpreadRow>();
                for (int i = 0; i < spreads.Count; i++)
                {
                    if (spreads[i].HoldLoadQty > 0 && spreads[i].EstLoadProfitMinor > 0)
                    {
                        _cachedTopSailingLoop = spreads[i];
                        _hasTopSailingLoop = true;
                        break;
                    }
                }
                _sailingTopLoopBtn.gameObject.SetActive(_hasTopSailingLoop);
                if (_hasTopSailingLoop)
                {
                    bool blocked = IsSailingUndockBlocked(out string blockedLbl);
                    _sailingTopLoopBtn.interactable = !blocked;
                    if (_sailingTopLoopBtnLbl != null)
                    {
                        _sailingTopLoopBtnLbl.text = blocked
                            ? blockedLbl
                            : $"Queue Top Loop: {_cachedTopSailingLoop.HoldLoadQty}t {_cachedTopSailingLoop.GoodLabel} -> {_cachedTopSailingLoop.SellPortName} (+{Math.Round(_cachedTopSailingLoop.EstLoadProfitMinor / 100.0):0}cr)";
                    }
                }
            }

            _lastParsedSailingPlan = CurrentSailingPlan();

            int count = _lastParsedSailingPlan.Orders.Count;
            int activeCount = _lastParsedSailingPlan.ActiveOrderCount;
            // Review B-181: Disable Clear Queue whenever the sailing plan is empty.
            if (_sailingClearQueueBtn != null) _sailingClearQueueBtn.interactable = count > 0;
            ShowSailingClearWaits(IsSailingClearArmed);
            if (count == 0)
            {
                for (int i = 0; i < _sailingOrderRowPool.Count; i++)
                    _sailingOrderRowPool[i].Root.SetActive(false);
                _sailingOrdersCardsPanel.SetActive(false);
                if (_sailingTextScrollViewportRect != null)
                    _sailingTextScrollViewportRect.offsetMax = Vector2.zero;
                if (_sailingPlanOutputText != null)
                    _sailingPlanOutputText.rectTransform.offsetMax = new Vector2(-12f, 0f);
                RefreshSailingLegPreview();
                return;
            }

            if (_sailingTopLoopBtn != null && _hasTopSailingLoop && _lastParsedSailingPlan.RemainingSlots < 3)
            {
                _sailingTopLoopBtn.interactable = false;
                if (_sailingTopLoopBtnLbl != null)
                    _sailingTopLoopBtnLbl.text = $"Need 3 Slots ({activeCount}/{ParsedSailingPlan.MaxOrders})";
            }
            if (_sailingBackhaulBtn != null && _hasDestBackhaul)
            {
                int bhSlotsNeeded = BackhaulNeedsDeparture ? 4 : 3;
                if (_lastParsedSailingPlan.RemainingSlots < bhSlotsNeeded)
                {
                    _sailingBackhaulBtn.interactable = false;
                    if (_sailingBackhaulBtnLbl != null)
                        _sailingBackhaulBtnLbl.text = $"Need {bhSlotsNeeded} Slots ({activeCount}/{ParsedSailingPlan.MaxOrders})";
                }
            }

            var legInputs = new List<TacSimTradeAndShipState.SailingOrderLegInput>(count);
            for (int i = 0; i < count; i++)
            {
                var o = _lastParsedSailingPlan.Orders[i];
                legInputs.Add(new TacSimTradeAndShipState.SailingOrderLegInput
                {
                    Summary = o.Summary,
                    PortLabel = o.PortLabel,
                    IsTerminal = o.IsTerminal
                });
            }
            if (_boundTradeState.TryEvaluateSailingPlanPnl(legInputs, out var planPnl))
                SailingPlanPnlSnapshot = planPnl.SummaryText;

            bool pausedOrHeld = string.Equals(_lastParsedSailingPlan.PlanState, "paused", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(_lastParsedSailingPlan.PlanState, "held", StringComparison.OrdinalIgnoreCase);
            string stBadge = !string.IsNullOrEmpty(_lastParsedSailingPlan.PlanState)
                ? _lastParsedSailingPlan.PlanState.ToUpperInvariant()
                : "ACTIVE";
            string duePart = !string.IsNullOrEmpty(_lastParsedSailingPlan.NextDue)
                ? $" · Next: {MushProtocol.EscapeUnityRichText(_lastParsedSailingPlan.NextDue)}"
                : string.Empty;
            string pnlPart = !string.IsNullOrEmpty(SailingPlanPnlSnapshot)
                ? $"  ·  <color=#66EECC>{MushProtocol.EscapeUnityRichText(SailingPlanPnlSnapshot)}</color>"
                : string.Empty;
            string capTag = _lastParsedSailingPlan.IsQueueFull
                ? $" <color=#FF9955>[QUEUE FULL]</color>"
                : string.Empty;
            string doneSuffix = count > activeCount ? $" · {count - activeCount} done" : string.Empty;
            if (_sailingPlanHeaderText != null)
                _sailingPlanHeaderText.text = $"<color=#66EEAA><b>SAILING PLAN [{stBadge}]</b></color> ({activeCount}/{ParsedSailingPlan.MaxOrders} {(activeCount == 1 ? "leg" : "legs")}{doneSuffix}){capTag}{duePart}{pnlPart}";
            if (_sailingPlanPauseBtnLbl != null)
                _sailingPlanPauseBtnLbl.text = pausedOrHeld ? "RESUME PLAN" : "PAUSE PLAN";

            // Review B-160: Render all standing order cards (up to 16) in the scrollable viewport instead of truncating at 4.
            int shown = count;
            float panelHeight = 32f + Math.Min(shown, 5) * 30f;
            if (_sailingOrdersCardsRt != null)
                _sailingOrdersCardsRt.offsetMin = new Vector2(8f, -(panelHeight + 6f));
            if (_sailingTextScrollViewportRect != null)
                _sailingTextScrollViewportRect.offsetMax = new Vector2(0f, -(panelHeight + 12f));
            if (_sailingPlanOutputText != null)
                _sailingPlanOutputText.rectTransform.offsetMax = new Vector2(-12f, 0f);

            for (int i = 0; i < shown; i++)
            {
                var ord = _lastParsedSailingPlan.Orders[i];
                var row = GetOrCreateSailingOrderRow(i);
                string portTag = !string.IsNullOrEmpty(ord.PortLabel) ? $" @ {MushProtocol.EscapeUnityRichText(ord.PortLabel)}" : string.Empty;
                string statusCol = ord.IsNext ? "#55FF99" : (ord.Status == "held" ? "#FF8866" : (ord.IsTerminal ? "#8899AA" : "#88CCFF"));
                row.Label.text = $"<b>#{ord.OrderId}</b> {MushProtocol.EscapeUnityRichText(ord.Summary)}{portTag}  <color={statusCol}>[{ord.Status.ToUpperInvariant()}]</color>";
                row.Background.color = ord.IsNext
                    ? new Color(0.08f, 0.24f, 0.22f, 0.96f)
                    : new Color(0.05f, 0.11f, 0.18f, 0.94f);
                string upCmd = ord.MoveUpCommand;
                string downCmd = ord.MoveDownCommand;
                string skipCmd = ord.SkipCommand;
                string strikeCmd = ord.StrikeCommand;
                row.OnMoveUp = () =>
                {
                    if (string.IsNullOrEmpty(upCmd)) return;
                    _twice.Disarm();
                    OnCommandSubmitted?.Invoke(upCmd);
                    OnCommandSubmitted?.Invoke("+ship/orders");
                };
                row.OnMoveDown = () =>
                {
                    if (string.IsNullOrEmpty(downCmd)) return;
                    _twice.Disarm();
                    OnCommandSubmitted?.Invoke(downCmd);
                    OnCommandSubmitted?.Invoke("+ship/orders");
                };
                row.OnSkip = () =>
                {
                    _twice.Disarm();
                    OnCommandSubmitted?.Invoke(skipCmd);
                    OnCommandSubmitted?.Invoke("+ship/orders");
                };
                void ShowStrikeWaits(bool waits)
                {
                    var label = row.StrikeButton.GetComponentInChildren<Text>();
                    if (label != null) label.text = waits ? "CONFIRM" : "STRIKE";
                }
                ShowStrikeWaits(false);
                _twice.Redrawn(strikeCmd, ord.Summary, ShowStrikeWaits);
                row.OnStrike = () =>
                {
                    if (_twice.Press(strikeCmd, ord.Summary, ShowStrikeWaits)) OnCommandSubmitted?.Invoke(strikeCmd);
                };
                bool editable = !ord.IsTerminal && !ord.IsInflight;
                row.MoveUpButton.gameObject.SetActive(editable);
                row.MoveUpButton.interactable = ord.CanMoveUp;
                row.MoveDownButton.gameObject.SetActive(editable);
                row.MoveDownButton.interactable = ord.CanMoveDown;
                row.SkipButton.gameObject.SetActive(editable);
                row.StrikeButton.gameObject.SetActive(editable);
                row.Root.SetActive(true);
            }
            for (int i = shown; i < _sailingOrderRowPool.Count; i++)
                _sailingOrderRowPool[i].Root.SetActive(false);

            _sailingOrdersCardsPanel.SetActive(true);
            RefreshSailingLegPreview();
        }

        private PooledSailingOrderRow GetOrCreateSailingOrderRow(int index)
        {
            while (_sailingOrderRowPool.Count <= index)
            {
                var go = CreatePanel(_sailingOrderCardsContent, $"SailingOrderCard_{_sailingOrderRowPool.Count}", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, new Color(0.05f, 0.11f, 0.18f, 0.94f));
                var le = go.AddComponent<LayoutElement>();
                le.minHeight = 26f;
                le.preferredHeight = 26f;
                var slot = new PooledSailingOrderRow { Root = go, Background = go.GetComponent<Image>() };
                slot.Label = CreateText(go.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                slot.Label.supportRichText = true;
                SetRect(slot.Label.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 0f), new Vector2(-204f, 0f));

                slot.MoveUpButton = CreateButton(go.transform, "UP", new Color(0.18f, 0.34f, 0.44f), () => slot.OnMoveUp?.Invoke());
                var upTxt = slot.MoveUpButton.GetComponentInChildren<Text>();
                if (upTxt != null) upTxt.fontSize = 10;
                SetRect(slot.MoveUpButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-198f, 2f), new Vector2(-166f, -2f));

                slot.MoveDownButton = CreateButton(go.transform, "DN", new Color(0.18f, 0.34f, 0.44f), () => slot.OnMoveDown?.Invoke());
                var dnTxt = slot.MoveDownButton.GetComponentInChildren<Text>();
                if (dnTxt != null) dnTxt.fontSize = 10;
                SetRect(slot.MoveDownButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-162f, 2f), new Vector2(-130f, -2f));

                slot.SkipButton = CreateButton(go.transform, "SKIP", new Color(0.32f, 0.34f, 0.44f), () => slot.OnSkip?.Invoke());
                var skTxt = slot.SkipButton.GetComponentInChildren<Text>();
                if (skTxt != null) skTxt.fontSize = 10;
                SetRect(slot.SkipButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-126f, 2f), new Vector2(-70f, -2f));

                slot.StrikeButton = CreateButton(go.transform, "STRIKE", new Color(0.50f, 0.18f, 0.20f), () => slot.OnStrike?.Invoke());
                var stTxt = slot.StrikeButton.GetComponentInChildren<Text>();
                if (stTxt != null) stTxt.fontSize = 10;
                SetRect(slot.StrikeButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-66f, 2f), new Vector2(-4f, -2f));

                go.SetActive(false);
                _sailingOrderRowPool.Add(slot);
            }
            return _sailingOrderRowPool[index];
        }

        private void AddQuickBtn(string label, Action onClick, bool isQuestHighlight = false, QuickActionTone tone = QuickActionTone.Default)
        {
            int slotNum = _quickSlotActions.Count + 1;
            _quickSlotActions.Add(onClick);
            _quickSlotLabels.Add(label ?? string.Empty);
            if (tone == QuickActionTone.Default && isQuestHighlight)
                tone = QuickActionTone.Quest;
            if (tone != QuickActionTone.Default)
                HighlightedQuestQuickActionCount++;
            Color bg;
            Color badgeColor;
            switch (tone)
            {
                case QuickActionTone.Recover:
                    bg = new Color(0.46f, 0.12f, 0.12f, 0.98f);
                    badgeColor = new Color(1f, 0.56f, 0.50f, 0.98f);
                    break;
                case QuickActionTone.Ready:
                    bg = new Color(0.08f, 0.36f, 0.24f, 0.98f);
                    badgeColor = new Color(0.42f, 0.98f, 0.70f, 0.98f);
                    break;
                case QuickActionTone.Warn:
                    bg = new Color(0.44f, 0.24f, 0.06f, 0.98f);
                    badgeColor = new Color(1f, 0.84f, 0.44f, 0.98f);
                    break;
                case QuickActionTone.Quest:
                    bg = QuestActionColor;
                    badgeColor = new Color(1f, 0.92f, 0.48f, 0.98f);
                    break;
                default:
                    bg = new Color(0.11f, 0.24f, 0.34f, 0.95f);
                    badgeColor = new Color(0.55f, 0.92f, 1f, 0.92f);
                    break;
            }
            var btn = CreateButton(_quickActionsContainer, label, bg, onClick);
            if (slotNum <= 9)
            {
                var badge = CreateText(btn.transform, slotNum.ToString(), 10, FontStyle.Bold, TextAnchor.UpperLeft, badgeColor);
                SetRect(badge.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(4f, -15f), new Vector2(18f, -1f));
            }
        }

        public void CloseDetailModal(bool cancelServerRequest = true)
        {
            if (_modalPanel != null)
                _modalPanel.SetActive(false);
            _activeNpcTargetName = null;
            _modalNpcThinking = false;
            _modalCommandPrefix = null;
            RefreshModalOfferRow();
            if (cancelServerRequest) CancelPendingServerRequest();
            else _activeServerRequest = null;
        }

        /// <summary>The server waits on each prompt it sends, so one that leaves the screen is answered.</summary>
        private void CancelPendingServerRequest()
        {
            var pending = _activeServerRequest;
            _activeServerRequest = null;
            if (pending != null) OnRequestChoiceSubmitted?.Invoke(pending, "__cancel__");
        }

        public void ShowDetailModal(
            string header,
            string body,
            List<(string label, Action action)> actions = null,
            string npcName = null,
            string commandPrefix = null,
            string defaultInputValue = null)
        {
            if (_modalPanel == null) return;
            if (_tradePanel != null) _tradePanel.SetActive(false);
            CancelPendingServerRequest();
            _modalPanel.SetActive(true);
            _modalPanel.transform.SetAsLastSibling();
            _modalHeaderText.text = header;
            _modalBaseIntro = body ?? string.Empty;
            _modalResponseLines.Clear();
            _modalNpcThinking = false;
            _modalBodyText.text = _modalBaseIntro;
            LayoutRebuilder.ForceRebuildLayoutImmediate(_modalBodyText.rectTransform);
            if (_modalScrollRect != null)
                _modalScrollRect.verticalNormalizedPosition = 1f;
            _activeNpcTargetName = npcName;
            _modalCommandPrefix = commandPrefix;
            bool showInput = !string.IsNullOrEmpty(npcName) || !string.IsNullOrEmpty(commandPrefix);
            _npcSayInput.gameObject.SetActive(showInput);
            if (showInput)
            {
                if (_npcSayPlaceholderText != null)
                    _npcSayPlaceholderText.text = !string.IsNullOrEmpty(commandPrefix) ? "Enter value (Enter to submit)..." : "Speak directly to NPC (Enter)...";
                _npcSayInput.text = defaultInputValue ?? string.Empty;
            }

            for (int i = _modalButtonsRoot.childCount - 1; i >= 0; i--)
            {
                // The game destroys at the end of the frame. Nobody may find the old button before that.
                var old = _modalButtonsRoot.GetChild(i);
                old.SetParent(null, false);
                DestroysModalButton(old.gameObject);
            }

            if (!string.IsNullOrWhiteSpace(npcName) && QuestJournal != null && QuestJournal.LatestPanel != null)
            {
                TryAddNpcQuestModalButtons(npcName.Trim());
            }

            if (actions != null)
            {
                foreach (var item in actions)
                {
                    var act = item.action;
                    string label = item.label ?? string.Empty;
                    bool quest = label.StartsWith("[Q]", StringComparison.Ordinal) || label.StartsWith("[QUEST", StringComparison.Ordinal);
                    bool questTrade = quest && !label.StartsWith("[Q]", StringComparison.Ordinal);
                    Button btn = null;
                    btn = CreateButton(_modalButtonsRoot, label, quest ? QuestActionColor : new Color(0.14f, 0.38f, 0.48f), () =>
                    {
                        act?.Invoke();
                        // What the quest asked for is bought or sold once. The window opens again with what is left.
                        if (questTrade && !(_detailTwice != null && _detailTwice.Waits)) btn.gameObject.SetActive(false);
                    });
                }
            }
            RefreshModalOfferRow();
            DetailLicense.Open();
        }

        private static bool NpcNamesMatch(string candidate, string target)
        {
            if (string.IsNullOrWhiteSpace(candidate) || string.IsNullOrWhiteSpace(target)) return false;
            string a = candidate.Trim();
            string b = target.Trim();
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase) ||
                   a.IndexOf(b, StringComparison.OrdinalIgnoreCase) >= 0 ||
                   b.IndexOf(a, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static int NpcQuestMarkerPriority(MushNpcQuestMarker m)
        {
            if (m == null) return 3;
            if (string.Equals(m.Marker, "turn_in", StringComparison.OrdinalIgnoreCase)) return 0;
            if (string.Equals(m.Marker, "available", StringComparison.OrdinalIgnoreCase)) return 1;
            return 2;
        }

        /// <summary>Sends what the mark over a passenger or a person for hire leads to.</summary>
        public void SendServiceMark(MushNpcQuestMarker mark)
        {
            // A quote names only the id. With the name known, its Accept button shows in their talk window.
            if (mark.IsPassenger) RememberOfferActor(mark.NpcId, mark.NpcName);
            OnCommandSubmitted?.Invoke(mark.Command);
        }

        private void TryAddNpcQuestModalButtons(string npcName)
        {
            var qp = QuestJournal.LatestPanel;
            var distinctKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            MushNpcQuestMarker marker = null;
            MushNpcQuestMarker serviceMarker = null;
            for (int i = 0; i < QuestJournal.RoomMarkers.Count; i++)
            {
                var cand = QuestJournal.RoomMarkers[i];
                if (cand == null || !NpcNamesMatch(cand.NpcName, npcName)) continue;
                if (!cand.IsQuestMarker)
                {
                    if (serviceMarker == null) serviceMarker = cand;
                    continue;
                }
                distinctKeys.Add(!string.IsNullOrEmpty(cand.QuestKey) ? cand.QuestKey : $"{cand.Marker}:{cand.QuestTitle}");
                if (marker == null || NpcQuestMarkerPriority(cand) < NpcQuestMarkerPriority(marker))
                    marker = cand;
            }

            if (serviceMarker != null && !string.IsNullOrEmpty(serviceMarker.Command))
            {
                CreateButton(_modalButtonsRoot, serviceMarker.IsPassenger ? "[$] Ask for a fare" : "[#] Crew terms",
                    serviceMarker.IsPassenger ? new Color(0.16f, 0.56f, 0.34f) : new Color(0.12f, 0.36f, 0.48f),
                    () => SendServiceMark(serviceMarker));
            }

            MushAvailableQuest offer = null;
            for (int i = 0; i < qp.Available.Count; i++)
            {
                var av = qp.Available[i];
                if ((marker != null && !string.IsNullOrEmpty(marker.NpcId) && av.GiverId == marker.NpcId) ||
                    NpcNamesMatch(av.GiverName, npcName))
                {
                    if (!string.IsNullOrEmpty(av.Key)) distinctKeys.Add(av.Key);
                    if (offer == null) offer = av;
                }
            }

            MushActiveQuest active = null;
            for (int i = 0; i < qp.Active.Count; i++)
            {
                var q = qp.Active[i];
                if ((marker != null && !string.IsNullOrEmpty(marker.NpcId) && (q.TurnInId == marker.NpcId || q.GiverId == marker.NpcId)) ||
                    NpcNamesMatch(q.TurnInName, npcName) ||
                    NpcNamesMatch(q.GiverName, npcName))
                {
                    if (!string.IsNullOrEmpty(q.Key)) distinctKeys.Add(q.Key);
                    bool qReady = q.CanFinishNow || q.ReadyToFinish;
                    bool curReady = active != null && (active.CanFinishNow || active.ReadyToFinish);
                    if (active == null || (qReady && !curReady))
                        active = q;
                }
            }

            if (marker == null && offer == null && active == null)
                return;

            bool recoverRigFirst = active != null &&
                QuestJournal.TryGetQuestHoldReadinessSummary(active, out string preHoldSummary, out _) &&
                preHoldSummary.StartsWith("[RECOVER RIG FIRST]", StringComparison.Ordinal);
            bool turnInUrgent = !recoverRigFirst &&
                ((marker != null && string.Equals(marker.Marker, "turn_in", StringComparison.OrdinalIgnoreCase)) ||
                (active != null && (active.CanFinishNow || active.ReadyToFinish)));

            string title;
            if (turnInUrgent)
            {
                title = (marker != null && string.Equals(marker.Marker, "turn_in", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(marker.QuestTitle))
                    ? marker.QuestTitle
                    : (active != null && !string.IsNullOrEmpty(active.Title) ? active.Title : (marker?.QuestTitle ?? string.Empty));
            }
            else
            {
                title = marker != null && !string.IsNullOrEmpty(marker.QuestTitle)
                    ? marker.QuestTitle
                    : (offer != null ? offer.Title : (active != null ? active.Title : string.Empty));
            }

            string targetNpcId = marker != null && !string.IsNullOrEmpty(marker.NpcId)
                ? marker.NpcId
                : (turnInUrgent && active != null && !string.IsNullOrEmpty(active.TurnInId)
                    ? active.TurnInId
                    : (offer != null && !string.IsNullOrEmpty(offer.GiverId)
                        ? offer.GiverId
                        : (active != null && !string.IsNullOrEmpty(active.TurnInId) ? active.TurnInId : active?.GiverId)));
            string targetKey = turnInUrgent
                ? (active != null ? active.Key : marker?.QuestKey)
                : (offer != null ? offer.Key : (active != null ? active.Key : marker?.QuestKey));

            int extraQuests = Math.Max(0, distinctKeys.Count - 1);
            string moreSuffix = extraQuests > 0 ? $" (+{extraQuests} more)" : string.Empty;
            int targetStep = TacSimQuestJournal.GuidedStepNumber(targetKey);
            string stepSuffix = targetStep > 0 ? $" [Step {targetStep}/7]" : string.Empty;
            string titleSuffix = !string.IsNullOrEmpty(title) ? $": {title}" : string.Empty;
            string dlgLabel;
            if (turnInUrgent)
                dlgLabel = $"[?] TURN IN QUEST{titleSuffix}{moreSuffix}{stepSuffix}";
            else if ((marker != null && string.Equals(marker.Marker, "available", StringComparison.OrdinalIgnoreCase)) || offer != null)
                dlgLabel = $"[!] QUEST DIALOG{titleSuffix}{moreSuffix}{stepSuffix}";
            else
                dlgLabel = $"[?] QUEST DIALOG{titleSuffix}{moreSuffix}{stepSuffix}";

            CreateButton(_modalButtonsRoot, dlgLabel, new Color(0.68f, 0.48f, 0.12f), () =>
            {
                if (_modalPanel != null) _modalPanel.SetActive(false);
                if (!string.IsNullOrEmpty(targetNpcId) && QuestJournal.OpenNpcQuestDialog(targetNpcId))
                    return;
                if (!string.IsNullOrEmpty(targetKey))
                    QuestJournal.OpenQuestDialogByKey(targetKey);
            });

            if (recoverRigFirst)
            {
                CreateButton(_modalButtonsRoot, "RECOVER RIG (+tv/1 recover go)", new Color(0.68f, 0.22f, 0.20f), () =>
                {
                    OnCommandSubmitted?.Invoke("+tv/1 recover go");
                    if (_modalPanel != null) _modalPanel.SetActive(false);
                });
            }
            else if (active != null && active.CanFinishNow && !string.IsNullOrEmpty(active.FinishCmd))
            {
                string cmd = active.FinishCmd;
                CreateButton(_modalButtonsRoot, "[?] COMPLETE NOW", new Color(0.16f, 0.56f, 0.34f), () =>
                {
                    OnCommandSubmitted?.Invoke(cmd);
                    if (_modalPanel != null) _modalPanel.SetActive(false);
                });
            }
            else if (active != null && active.CanCheckNow && !string.IsNullOrEmpty(active.CheckCmd))
            {
                string cmd = active.CheckCmd;
                CreateButton(_modalButtonsRoot, "[◆] VERIFY STEP", new Color(0.16f, 0.52f, 0.40f), () =>
                {
                    OnCommandSubmitted?.Invoke(cmd);
                    if (_modalPanel != null) _modalPanel.SetActive(false);
                });
            }
            else if (offer != null && !string.IsNullOrEmpty(offer.AcceptCmd))
            {
                string cmd = offer.AcceptCmd;
                CreateButton(_modalButtonsRoot, "[!] ACCEPT NOW", new Color(0.16f, 0.56f, 0.34f), () =>
                {
                    OnCommandSubmitted?.Invoke(cmd);
                    if (_modalPanel != null) _modalPanel.SetActive(false);
                });
            }

            var briefSb = new StringBuilder(160);
            if (active != null && (turnInUrgent || recoverRigFirst || offer == null))
            {
                if (!string.IsNullOrWhiteSpace(active.NextStep))
                    briefSb.Append($"\n<color=#77DDFF><b>NEXT:</b></color> {MushProtocol.EscapeUnityRichText(active.NextStep)}");
                if (QuestJournal.TryGetQuestHoldReadinessSummary(active, out string holdSummary, out bool holdReady))
                {
                    string holdHex = holdReady ? "#55EE99" : (recoverRigFirst ? "#FF7766" : "#FFDD44");
                    briefSb.Append($"\n<color={holdHex}><b>{MushProtocol.EscapeUnityRichText(holdSummary)}</b></color>");
                }
            }
            else if (offer != null)
            {
                if (offer.Checkpoints != null && offer.Checkpoints.Count > 0 && !string.IsNullOrWhiteSpace(offer.Checkpoints[0].Title))
                    briefSb.Append($"\n<color=#77DDFF><b>OBJECTIVE:</b></color> {MushProtocol.EscapeUnityRichText(offer.Checkpoints[0].Title)}");
                if (!string.IsNullOrWhiteSpace(offer.RewardSummary))
                    briefSb.Append($"\n<color=#FFDF77><b>REWARD:</b></color> {MushProtocol.EscapeUnityRichText(offer.RewardSummary)}");
            }
            if (briefSb.Length > 0)
            {
                _modalBaseIntro = string.IsNullOrEmpty(_modalBaseIntro)
                    ? briefSb.ToString().TrimStart('\n')
                    : $"{_modalBaseIntro}\n{briefSb}";
                if (_modalBodyText != null)
                {
                    _modalBodyText.text = _modalBaseIntro;
                    LayoutRebuilder.ForceRebuildLayoutImmediate(_modalBodyText.rectTransform);
                }
            }
        }

        /// <summary>The words above the buttons of the detail window, for a window that a feed fills.</summary>
        internal void SetDetailModalWords(string words)
        {
            if (_modalBaseIntro == words) return;
            _modalBaseIntro = words;
            float scrolled = _modalScrollRect != null ? _modalScrollRect.verticalNormalizedPosition : 0f;
            RenderModalBodyText();
            if (_modalScrollRect != null) _modalScrollRect.verticalNormalizedPosition = scrolled;
        }

        internal string DetailModalWords => _modalBaseIntro;

        internal void SendCommand(string command) => OnCommandSubmitted?.Invoke(command);

        internal bool IsDetailModalOpen => _modalPanel != null && _modalPanel.activeSelf;

        internal bool IsDetailModalOpenFor(string commandPrefix) => IsDetailModalOpen && _modalCommandPrefix == commandPrefix;

        /// <summary>A test replaces it, to keep the old buttons until later as the running game does.</summary>
        internal Action<UnityEngine.Object> DestroysModalButton = DestroySafe;

        internal Button DetailModalButton(string label)
        {
            for (int i = 0; i < _modalButtonsRoot.childCount; i++)
            {
                var button = _modalButtonsRoot.GetChild(i).GetComponent<Button>();
                if (button != null && button.GetComponentInChildren<Text>(true).text == label) return button;
            }
            return null;
        }

        internal void OnDetailModalInput(Action changed) => _npcSayInput.onValueChanged.AddListener(_ => changed());

        public string DetailModalBodySnapshot => _modalBodyText != null ? _modalBodyText.text : string.Empty;

        public bool TriggerDetailModalButtonContaining(string labelFragment)
        {
            if (_modalButtonsRoot == null || string.IsNullOrEmpty(labelFragment)) return false;
            for (int i = 0; i < _modalButtonsRoot.childCount; i++)
            {
                var ch = _modalButtonsRoot.GetChild(i);
                if (!ch.gameObject.activeSelf) continue;
                var lbl = ch.GetComponentInChildren<Text>();
                var btn = ch.GetComponent<Button>();
                if (lbl != null && btn != null &&
                    lbl.text.IndexOf(labelFragment, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    btn.onClick.Invoke();
                    return true;
                }
            }
            return false;
        }

        public void SetNpcModalThinking(string npcName, bool thinking)
        {
            if (_modalPanel == null || !_modalPanel.activeSelf || string.IsNullOrWhiteSpace(_activeNpcTargetName))
                return;
            if (!string.IsNullOrWhiteSpace(npcName) &&
                !string.Equals(npcName.Trim(), _activeNpcTargetName.Trim(), StringComparison.OrdinalIgnoreCase))
                return;
            if (_modalNpcThinking == thinking) return;
            _modalNpcThinking = thinking;
            RenderModalBodyText();
        }

        private void RenderModalBodyText()
        {
            if (_modalBodyText == null) return;
            string body = _modalResponseLines.Count == 0
                ? _modalBaseIntro
                : $"{_modalBaseIntro}\n\n{string.Join("\n", _modalResponseLines)}";
            if (_modalNpcThinking && !string.IsNullOrWhiteSpace(_activeNpcTargetName))
            {
                string safeNpc = MushProtocol.EscapeUnityRichText(_activeNpcTargetName);
                body = $"{body}\n\n<color=#FFCC66><i>{safeNpc} is thinking...</i></color>";
            }
            _modalBodyText.text = body;
            LayoutRebuilder.ForceRebuildLayoutImmediate(_modalBodyText.rectTransform);
            if (_modalScrollRect != null)
                _modalScrollRect.verticalNormalizedPosition = 0f;
        }

        /// <summary>
        /// The mind terminal saves by RPC, so no line of the server says it. The mind desk of the Industry tab gets
        /// the words that `@mind/save` prints, and gives up the revision that it read before (53a B-093).
        /// </summary>
        public void ObserveMindSaved(long revision, string digest)
        {
            var lines = _tabEchoLines[TradeTerminalTab.Industry];
            lines.Add($"Saved revision {revision} ({digest})");
            EconomyPanels?.IngestTabEchoLines(TradeTerminalTab.Industry, lines);
        }

        /// <summary>
        /// Adds a line to the open modal's reply log. `playerText` marks words another player may have written
        /// (speech, a mail, a recap, a note): they are shown, but never reach the trade terminal's tab logs,
        /// because the panels build cards with buttons from those. `serverOffers` are the commands the server
        /// marked as its own offers in this line. `unasked` marks what is no answer to the player's last
        /// command (speech, a mail, a notice, the answer to a query that a window sent by itself): the panes that show
        /// what a player asked to read leave it out.
        /// </summary>
        public void AppendModalResponseLine(
            string richLine,
            bool resetPreviousResponses = false,
            bool playerText = false,
            IReadOnlyList<string> serverOffers = null,
            bool unasked = false)
        {
            if (!unasked)
            {
                SceneIntelModal?.ShowInReadingPanes(richLine, resetPreviousResponses);
                SocialModal?.ShowInReadingPanes(richLine, resetPreviousResponses);
            }
            // The echo of the help button clears nothing: the tab's cards are drawn from its lines.
            bool helpEcho = resetPreviousResponses && _askingForTradeHelp;
            if (_tradePanel != null && _tradePanel.activeSelf && !helpEcho)
            {
                if (!playerText)
                {
                    var tabLines = _tabEchoLines[ActiveTradeTab];
                    if (resetPreviousResponses && !(EconomyPanels != null && EconomyPanels.IsAskingForPreview))
                        tabLines.Clear();
                    if (!string.IsNullOrWhiteSpace(richLine))
                    {
                        foreach (string sub in richLine.Split('\n'))
                        {
                            if (string.IsNullOrWhiteSpace(sub)) continue;
                            string clean = sub.TrimEnd('\r');
                            if (TacSimEconomyParsers.IsUnofferedJobLine(clean, serverOffers)) continue;
                            tabLines.Add(clean);
                        }
                        // The card of a first press stays: its line is not dropped while the press waits.
                        while (tabLines.Count > MaxTabEchoLines && !(EconomyPanels != null && EconomyPanels.WaitsForSecondPress))
                            tabLines.RemoveAt(0);
                    }
                    ShowTabLines(tabLines);
                }
            }

            if (_modalPanel == null || !_modalPanel.activeSelf || _modalBodyText == null)
                return;
            if (resetPreviousResponses)
                _modalResponseLines.Clear();

            // The answer to a look at a thing is often the text that the window opened with.
            if (!string.IsNullOrWhiteSpace(richLine) &&
                !string.Equals(StripUnityRichTextTags(richLine).Trim(), StripUnityRichTextTags(_modalBaseIntro).Trim(), StringComparison.Ordinal))
            {
                if (_modalNpcThinking && !string.IsNullOrWhiteSpace(_activeNpcTargetName) &&
                    richLine.IndexOf(_activeNpcTargetName, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    _modalNpcThinking = false;
                }
                foreach (string sub in richLine.Split('\n'))
                {
                    if (string.IsNullOrWhiteSpace(sub)) continue;
                    _modalResponseLines.Add(sub.TrimEnd('\r'));
                }
                while (_modalResponseLines.Count > 30)
                    _modalResponseLines.RemoveAt(0);
            }

            RenderModalBodyText();
        }

        private void ShowTabLines(List<string> tabLines)
        {
            if (ActiveTradeTab == TradeTerminalTab.Sailing)
                RefreshSailingOutputBox();
            else if (ActiveTradeTab == TradeTerminalTab.History ||
                     ActiveTradeTab == TradeTerminalTab.Jobs ||
                     ActiveTradeTab == TradeTerminalTab.Industry)
                EconomyPanels?.IngestTabEchoLines(ActiveTradeTab, tabLines);
        }

        public void ShowServerRequestModal(MushServerRequest req)
        {
            if (req == null) return;
            bool isConfirm = string.Equals(req.Kind, "confirm", StringComparison.OrdinalIgnoreCase);
            bool isText = string.Equals(req.Kind, "text", StringComparison.OrdinalIgnoreCase);
            bool isTarget = string.Equals(req.Kind, "target", StringComparison.OrdinalIgnoreCase);
            bool needsTextInput = isText || isTarget || (!isConfirm && (req.Options == null || req.Options.Count == 0));

            var btns = new List<(string, Action)>();
            if (req.Options != null && req.Options.Count > 0)
            {
                foreach (var opt in req.Options)
                {
                    string key = opt.Key;
                    string label = opt.Label;
                    if (isConfirm &&
                        string.Equals(key, "false", StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(label, "Cancel", StringComparison.OrdinalIgnoreCase))
                    {
                        label = "Decline";
                    }
                    btns.Add((label, () =>
                    {
                        _activeServerRequest = null;
                        if (_modalPanel != null) _modalPanel.SetActive(false);
                        OnRequestChoiceSubmitted?.Invoke(req, key);
                    }));
                }
            }
            else if (isConfirm)
            {
                btns.Add(("Confirm", () =>
                {
                    _activeServerRequest = null;
                    if (_modalPanel != null) _modalPanel.SetActive(false);
                    OnRequestChoiceSubmitted?.Invoke(req, "true");
                }));
                btns.Add(("Decline", () =>
                {
                    _activeServerRequest = null;
                    if (_modalPanel != null) _modalPanel.SetActive(false);
                    OnRequestChoiceSubmitted?.Invoke(req, "false");
                }));
            }

            if (needsTextInput)
            {
                btns.Add(("SUBMIT", () => SubmitNpcInput()));
            }

            btns.Add(("CANCEL", () => CloseDetailModal(cancelServerRequest: true)));

            // `MushProtocol.ParseRequest` already escapes untrusted span text via `RenderRichTextToUnityMarkup`
            // and wraps only allowlisted `<color>`/`<b>`/`<i>` markup; preserve it without double-escaping.
            // The same prompt sent again is drawn again: it is still open, so it is not canceled.
            if (_activeServerRequest != null && _activeServerRequest.Id == req.Id &&
                string.Equals(_activeServerRequest.Epoch, req.Epoch, StringComparison.Ordinal))
                _activeServerRequest = null;
            ShowDetailModal("PORT / SYSTEM REQUEST", req.Prompt ?? string.Empty, btns);
            _activeServerRequest = req;

            if (_npcSayInput != null)
            {
                _npcSayInput.gameObject.SetActive(needsTextInput);
                if (needsTextInput)
                {
                    if (_npcSayPlaceholderText != null)
                        _npcSayPlaceholderText.text = isTarget
                            ? "Enter target name or #id (Enter to submit)..."
                            : "Enter response text (Enter to submit)...";
                    _npcSayInput.text = string.Empty;
                }
            }
        }

        public void UpdateDockingHud(DockingClientSession session, bool assistOn)
        {
            if (_dockingPanel == null) return;
            if (session == null)
            {
                _dockingPanel.SetActive(false);
                return;
            }
            _dockingPanel.SetActive(true);
            bool dockHullWrecked = _boundSpaceStage != null && _boundSpaceStage.IsHullWrecked;
            var gates = session.EvaluateGates();
            bool[] ok = { gates.LateralOk, gates.AttitudeOk, gates.RollOk, gates.ClosureOk, gates.RangeOk };
            bool overSpeed = !dockHullWrecked && session.VzMmps > DockingClientSession.GateClosureMaxMmps;
            for (int i = 0; i < 5; i++)
            {
                if (dockHullWrecked)
                {
                    _gatePills[i].color = new Color(0.28f, 0.16f, 0.18f, 0.92f);
                }
                else if (i == 3 && overSpeed)
                {
                    _gatePills[i].color = new Color(0.76f, 0.16f, 0.16f, 0.96f);
                }
                else
                {
                    _gatePills[i].color = ok[i]
                        ? new Color(0.12f, 0.62f, 0.34f, 0.95f)
                        : new Color(0.55f, 0.32f, 0.08f, 0.95f);
                }
            }

            var sb = new StringBuilder(380);
            float remainSec = Mathf.Max(0f, (session.EffectiveMaxFrames - session.FramesStepped) / 60f);
            if (dockHullWrecked)
            {
                sb.Append("<color=#FF5544><b>HULL WRECKED · RCS OFFLINE</b></color>\n");
                sb.AppendFormat("Target: <b>{0}</b>   [<color=#FF5544><b>THRUSTERS OFFLINE</b></color>]  ({1:0.0}s left)\n",
                    MushProtocol.EscapeUnityRichText(session.TargetLabel), remainSec);
            }
            else
            {
                string captureReadyBadge = gates.AllGreen ? " <color=#66FFAA><b>· CAPTURE READY</b></color>" : string.Empty;
                sb.AppendFormat("Target: <b>{0}</b>   [{1}/5 GATES GREEN{2}]  ({3:0.0}s left)\n",
                    MushProtocol.EscapeUnityRichText(session.TargetLabel), gates.GreenCount, captureReadyBadge, remainSec);
                string closureAlert = TacSimSpaceCombatTactics.FormatDockingClosureAlert(session.VzMmps, session.DzMm);
                if (!string.IsNullOrEmpty(closureAlert))
                {
                    sb.AppendFormat("<color=#FF5544><b>[!] {0}</b></color>\n", closureAlert);
                }
                string dockGuidance = TacSimSpaceCombatTactics.FormatDockingGuidanceHint(
                    gates.LateralOk, gates.AttitudeOk, gates.RollOk, gates.ClosureOk, gates.AllGreen, session.VzMmps, session.DzMm);
                if (!string.IsNullOrEmpty(dockGuidance))
                {
                    string guideCol = gates.AllGreen ? "#66FFAA" : "#77EEFF";
                    sb.AppendFormat("<color={0}><b>{1}</b></color>\n", guideCol, dockGuidance);
                }
            }
            if (QuestJournal != null)
            {
                bool hasDest = QuestJournal.TryGetActiveDestinationPort(out var qDest);
                if (!hasDest && QuestJournal.TryGetActiveSurfaceMiningStatus(out var qMine) && qMine.MineDone)
                {
                    var trackedMine = QuestJournal.GetTrackedActiveQuest();
                    string retSlug = TacSimQuestJournal.InferStationPortFromRoomEntry(trackedMine?.NextRoomEntry);
                    if (string.IsNullOrEmpty(retSlug)) retSlug = "ceres";
                    string retLabel = retSlug switch
                    {
                        "stickney" => "Stickney Yards",
                        "luna" => "Aitken Basin",
                        "deimos" => "Voltaire Base",
                        "titan" => "Ligeia Dock",
                        _ => "Ceres Freeport"
                    };
                    qDest = new QuestDestinationHint(qMine.QuestTitle, retSlug, retLabel);
                    hasDest = true;
                }
                if (!hasDest)
                    hasDest = QuestJournal.TryGetNextGuidedOfferDestination(_activePortHint, out qDest);
                if (hasDest && !string.IsNullOrEmpty(qDest.PortLabel))
                {
                    var tracked = QuestJournal.GetTrackedActiveQuest();
                    string stepSuffix = tracked != null && !string.IsNullOrEmpty(tracked.NextStep)
                        ? $" · {MushProtocol.EscapeUnityRichText(tracked.NextStep)}"
                        : string.Empty;
                    string dockStepTag = ResolveActiveQuestStepTag();
                    string dockStepPart = string.IsNullOrEmpty(dockStepTag) ? string.Empty : $" <color=#FFDD44>{dockStepTag}</color>";
                    sb.AppendFormat(
                        "<color=#FFDD44>[QUEST DOCK]</color>{0} <b>{1}</b> — {2}{3}\n",
                        dockStepPart,
                        MushProtocol.EscapeUnityRichText(qDest.PortLabel),
                        MushProtocol.EscapeUnityRichText(qDest.QuestTitle),
                        stepSuffix);
                    if (tracked != null && QuestJournal.TryGetQuestHoldReadinessSummary(tracked, out string dockHoldSummary, out bool dockHoldReady))
                    {
                        string holdHex = dockHoldReady
                            ? "#66FFAA"
                            : (dockHoldSummary.IndexOf("RECOVER RIG", StringComparison.OrdinalIgnoreCase) >= 0 ? "#FF7766" : "#FFDD55");
                        sb.AppendFormat("<color={0}><b>{1}</b></color>\n", holdHex, MushProtocol.EscapeUnityRichText(dockHoldSummary));
                    }
                }
            }
            sb.AppendFormat("Range Z: <b>{0} mm</b> (<= 500)   Closure: <b>{1} mm/s</b> (100..800)\n", session.DzMm, session.VzMmps);
            sb.AppendFormat("Lateral: X {0:+#;-#;0} mm ({1:+#;-#;0} mm/s) | Y {2:+#;-#;0} mm ({3:+#;-#;0} mm/s)\n",
                session.DxMm, session.VxMmps, session.DyMm, session.VyMmps);
            sb.AppendFormat("Attitude: P {0:0.0} deg | Y {1:0.0} deg | R {2:0.0} deg\n",
                session.PitchMdeg / 1000f, session.YawMdeg / 1000f, session.RollMdeg / 1000f);
            sb.AppendFormat("Dampeners [X]: <b>{0}</b>  |  Guidance Assist [G]: <b>{1}</b>\n",
                dockHullWrecked ? "OFFLINE" : (session.DampenersOn ? "COUPLED" : "FREE"),
                dockHullWrecked ? "OFF" : (assistOn ? "ENGAGED" : "MANUAL"));
            sb.Append("<color=#88CCFF>[WASD] Trans  [R/F] Closure  [Arrows] Pitch/Yaw  [Q/E] Roll  [Bksp] Abort</color>");
            _dockingTelemetryText.text = sb.ToString();

            if (_dockBrakeBtn != null)
            {
                TacSimOrderButton.Show(_dockBrakeBtn, _boundSpaceStage, "+helm/dock abort", also: session.VzMmps > 0, keepPlace: true);
                var brakeImg = _dockBrakeBtn.GetComponent<Image>();
                if (brakeImg != null)
                    brakeImg.color = dockHullWrecked
                        ? new Color(0.32f, 0.14f, 0.14f)
                        : (overSpeed
                            ? new Color(0.82f, 0.18f, 0.16f)
                            : new Color(0.58f, 0.28f, 0.14f));
            }
            TacSimOrderButton.Show(_dockDampBtn, _boundSpaceStage, "+helm/dock abort", keepPlace: true);
            if (_dockDampLbl != null)
                _dockDampLbl.text = dockHullWrecked ? "RCS OFFLINE" : (session.DampenersOn ? "DAMP: ON" : "DAMP: OFF");
            if (_dockDampBtn != null && _dockDampBtn.GetComponent<Image>() != null)
                _dockDampBtn.GetComponent<Image>().color = dockHullWrecked
                    ? new Color(0.26f, 0.16f, 0.18f)
                    : (session.DampenersOn
                        ? new Color(0.14f, 0.54f, 0.44f)
                        : new Color(0.36f, 0.28f, 0.16f));
            TacSimOrderButton.Show(_dockAssistBtn, _boundSpaceStage, "+helm/dock abort", keepPlace: true);
            if (_dockAssistLbl != null)
                _dockAssistLbl.text = dockHullWrecked ? "ASSIST: OFF" : (assistOn ? "ASSIST: ON" : "ASSIST: OFF");
            if (_dockAssistBtn != null && _dockAssistBtn.GetComponent<Image>() != null)
                _dockAssistBtn.GetComponent<Image>().color = (!dockHullWrecked && assistOn)
                    ? new Color(0.18f, 0.56f, 0.68f)
                    : new Color(0.16f, 0.30f, 0.42f);
            TacSimOrderButton.Show(_dockAbortBtn, _boundSpaceStage, "+helm/dock abort",
                also: _boundSpaceStage == null || !_boundSpaceStage.IsDockingTapeWithServer, keepPlace: true);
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
            t.font = _uiFont;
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

            var txt = CreateText(go.transform, label, 13, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 2f), new Vector2(-6f, -2f));
            return btn;
        }

        private InputField CreateInputField(Transform parent, string placeholder, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            var go = CreatePanel(parent, "InputField", anchorMin, anchorMax, offsetMin, offsetMax, new Color(0.08f, 0.13f, 0.20f, 0.95f));
            TacSimUiTheme.ApplyInputChrome(go.GetComponent<Image>(), new Color(0.08f, 0.13f, 0.20f, 0.95f));
            var input = TacSimTextFields.AddTo(go);

            var ph = CreateText(go.transform, placeholder, 13, FontStyle.Italic, TextAnchor.MiddleLeft, new Color(0.5f, 0.62f, 0.72f));
            SetRect(ph.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));

            var val = CreateText(go.transform, "", 14, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
            SetRect(val.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));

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
