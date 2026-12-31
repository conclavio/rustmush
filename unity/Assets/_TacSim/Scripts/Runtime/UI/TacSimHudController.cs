using System;
using System.Collections.Generic;
using System.Text;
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
    public sealed partial class TacSimHudController : MonoBehaviour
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
        public event Action<string> OnCommandSubmitted;
        public event Action<bool> OnComposingChanged;
        public event Action OnRefreshTradeRequested;
        public event Action<ulong> OnLoadMoreTradeRequested;
        public event Action<MarketListingRow, int, bool> OnMarketSellRequested;
        public event Action<CameraRigMode> OnCameraModeRequested;
        public event Action OnStandFromHelmRequested;
        public event Action OnCycleTargetRequested;
        public event Action<int> OnCycleTargetDirectionRequested;
        public event Action OnCycleOrbitalCameraRequested;
        public event Action OnCycleBridgeHoloZoomRequested;
        public event Action OnSpaceQuickFireRequested;
        public event Action<string> OnSpaceCombatHotkeyRequested;
        public event Action OnCloseReplayRequested;
        /// <summary>Esc with no window open. True when it ended something, such as a walk; else it opens the menu.</summary>
        public event Func<bool> OnEscapePressedWithNoModal;
        /// <summary>The player has pressed twice to leave: to the list of characters (true), or out of the game.</summary>
        public event Action<bool> OnLeaveRequested;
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
        public TacSimRigProgress RigProgress { get; private set; }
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
        /// <summary>The panel bar at the top right, with the menu under it.</summary>
        public TacSimPanelBar PanelBar { get; private set; }
        /// <summary>Takes a new picture, unless a report lies under another window: then it comes to the front.</summary>
        internal void AskForBugReport() => WindowStack?.Press(TacSimWindowStack.BugReport, () => OnBugReportRequested?.Invoke());
        internal void AskToLeave(bool toCharacters) => OnLeaveRequested?.Invoke(toCharacters);
        internal void OpenMinds() => ResolveActiveMindTerminal()?.SetTerminalOpen(true);
        internal bool IsShipOnHerWay => _boundTradeState != null && (_boundTradeState.IsVoyageUnderWay || _boundTradeState.BerthState == "free_flight");
        public bool IsLoginOverlayVisible => _loginPanel != null && _loginPanel.activeSelf;

        internal TacSimMindTerminal ResolveActiveMindTerminal()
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
        /// `TacSimMindTerminal` puts its closed canvas below them then.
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
            Panels.Shown != null ||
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
            (QuestJournal != null && QuestJournal.HasAnyModalOpen) ||
            Panels.Wants(TacSimPanelFeeds.Board);

        internal TacSimBookedPassenger BookedPassenger => _bookedPassenger ??= new TacSimBookedPassenger(this);
        private TacSimBookedPassenger _bookedPassenger;

        /// <summary>Asks for the parts of the port feeds that the windows here show. It runs in every frame.</summary>
        public void FollowPortFeeds(PortFeedStore feeds)
        {
            EconomyPanels?.FollowFeeds(feeds, IsTradePanelOpen ? ActiveTradeTab : (TradeTerminalTab?)null);
            CharacterSheet?.FollowFeeds(feeds);
            GroundChart?.FollowFeeds(feeds);
            Overlays?.FollowFeeds(feeds);
            bool sheet = CharacterSheet != null && CharacterSheet.IsOpen;
            bool advisor = IsTradePanelOpen && ActiveTradeTab == TradeTerminalTab.Industry && EconomyPanels.IsProfitAdvisorOpen;
            bool charter = Panels.Wants(TacSimPanelFeeds.Charter);
            // What a sale from a chartered hold brings goes by the share in the papers, in the trade window as at the counter of a talk.
            bool sells = _boundTradeState != null && _boundTradeState.ShipHoldCharterLocked && (Panels.Wants(TacSimPanelFeeds.Board) ||
                IsTradePanelOpen && (ActiveTradeTab == TradeTerminalTab.Exchange || ActiveTradeTab == TradeTerminalTab.Sailing) || SolarMap != null && SolarMap.IsOpen);
            _boundTradeState?.Charter.Follow(feeds, sheet || advisor || charter || sells,
                sheet || advisor || (SolarMap != null && SolarMap.IsOpen) || (Overlays != null && Overlays.ShowsLicense) || Panels.Wants(TacSimPanelFeeds.License),
                _boundTradeState.KnownCreditsMinor, offer: charter);
            FollowRigOffers(feeds);
            QuestJournal?.FollowFeeds(feeds);
            if (RigProgress != null && RigProgress.FollowField(feeds)) Overlays?.RefreshSurfaceHud();
            RigProgress?.Step();
            BookedPassenger.Follow(feeds);
            // The loops of the other tabs go behind the filed plan too.
            bool trades = IsTradePanelOpen && (ActiveTradeTab == TradeTerminalTab.Sailing || ActiveTradeTab == TradeTerminalTab.Exchange || ActiveTradeTab == TradeTerminalTab.Industry);
            PlanDraft.Tick();
            // The chart says whether a departure leaves at once, and that goes by the plan.
            _hullsFeed.Follow(trades || (SolarMap?.IsOpen ?? false) || (CharacterSheet?.IsOpen ?? false) || (OpsDirectory?.IsOpen ?? false) || Panels.Wants(TacSimPanelFeeds.Hulls), feeds);
            if (Time.unscaledTime >= _drawLegsAt && IsTradePanelOpen && ActiveTradeTab == TradeTerminalTab.Sailing) RefreshSailingOutputBox();
            if (Time.unscaledTime < _askHullsAt) return;
            _askHullsAt = float.MaxValue;
            _hullsFeed.Refresh();
        }

        /// <summary>Takes in what the feeds have brought for the windows here.</summary>
        /// <param name="trade">Whether there is something new of `port.trade`.</param>
        public void ReadPortFeeds(bool trade)
        {
            if (trade) NoteShipAndPort();
            ReadHulls(_hullsFeed.View("hulls"));
            EconomyPanels?.ReadFeeds(trade);
            GroundChart?.ReadFeeds();
            Overlays?.ReadFeeds();
            SolarMap?.ReadLicense();
            QuestJournal?.ReadFeeds();
            BookedPassenger.Read();
            FollowCharterOnQuickBar();
            if (IsTradePanelOpen) RefreshTradeTerminal();
            Panels.Redraw();
        }

        private readonly PortFeedPane _hullsFeed = new PortFeedPane(TacSimSailingPlan.Feed, "hulls");
        /// <summary>The windows that do not follow the state of the ship by themselves.</summary>
        internal void DrawPassages()
        {
            if (CharacterSheet != null && CharacterSheet.IsOpen) CharacterSheet.RefreshContents();
            CommandPalette?.Redraw();
        }

        private PortSectionView _hullsView = PortSectionView.Loading;
        /// <summary>When a player who asked too often gets the forecasts of the plan again, or the end of a leg has passed.</summary>
        private float _askHullsAt = float.MaxValue;
        /// <summary>When the times of a passage read anew.</summary>
        private float _drawLegsAt = float.MaxValue;
        /// <summary>The filed sailing plan of the ship that the player commands.</summary>
        public TacSimSailingPlan SailingPlan { get; private set; } = new TacSimSailingPlan();

        internal void ReadHulls(PortSectionView view)
        {
            if (ReferenceEquals(view, _hullsView)) return;
            _hullsView = view;
            SailingPlan = TacSimSailingPlan.Read(view);
            double since = TacSimTravelFeeds.SecondsSince(view.Frame, Time.unscaledTime);
            double? leg = view.Data == null ? null : TacSimVoyageLegs.NextIn(view.Data, view.Frame) - since;
            _drawLegsAt = leg.HasValue ? Time.unscaledTime : float.MaxValue;
            _askHullsAt = !view.Old && SailingPlan.ForecastsInSecs is long secs ? Time.unscaledTime + secs : float.MaxValue;
            if (!view.Old && leg > 0) _askHullsAt = Math.Min(_askHullsAt, Time.unscaledTime + (float)leg.Value);
            if (EconomyPanels != null) EconomyPanels.SailingPlan = SailingPlan;
            CharacterSheet?.ShowSailingPlan(SailingPlan);
            OpsDirectory?.ShowSailingPlan(SailingPlan);
        }

        /// <summary>Sends an order of the player about the plan, and reads the plan again.</summary>
        private void ActOnPlan(string command)
        {
            _twice.Disarm();
            OnCommandSubmitted?.Invoke(command);
            if (_boundTradeState != null && command.StartsWith("+ship/order file ", StringComparison.Ordinal) && PlanDraft.Orders.Exists(order => order.Text.StartsWith("depart ", StringComparison.Ordinal)))
                _boundTradeState.Passages.ForgetPick();
            _hullsFeed.Refresh();
        }

        private TacSimPlanDraft _planDraft;
        /// <summary>The run of sailing orders that the player is about to file whole.</summary>
        public TacSimPlanDraft PlanDraft => _planDraft ??= new TacSimPlanDraft(ActOnPlan, () => Time.unscaledTime, DrawSailingPlan);

        /// <summary>Where she is bound: the quest's port, or the one picked, else the first that she can clear for. Null while nobody has said.</summary>
        internal string BoundPort
        {
            get
            {
                string quest = QuestJournal != null && QuestJournal.TryGetActiveDestinationPort(out var dest) ? dest.PortId : null;
                return _boundTradeState?.Passages.Bound(quest);
            }
        }

        /// <summary>The port that the sailing desk is on: the one picked, when she can clear for it, else the first. Null while nobody has said.</summary>
        private string SailTo => _boundTradeState?.Passages.Next(_boundTradeState.SelectedDestinationPort);
        private string SailVia => _boundTradeState?.Passages.Via(SailTo);
        /// <summary>The voyage as it is on the sailing desk.</summary>
        private TacSimPassage SailPassage => _boundTradeState.Passages.To(SailTo);

        /// <summary>The text of the place over the figures of that voyage. Null for a place without one, and while she is under way.</summary>
        private TacSimPlaceAbout SailAbout =>
            _boundTradeState == null || _boundTradeState.HasPassage ? null : _boundTradeState.Passages.Ports?.Find(at => at.Venue == SailTo)?.About;

        private List<(string Venue, string Name)> LegPorts =>
            SailingPlan.DepartPorts(_boundTradeState?.HasActiveVoyage == true, _boundTradeState?.Passages.Ports);
        /// <summary>Where the departure of the leg builder goes: the port of the desk, until the player picks another one.</summary>
        private string LegDest => LegPorts.Exists(port => port.Venue == _sailingLegDest) ? _sailingLegDest : SailTo;

        /// <summary>Files one more step, or says why it cannot be filed now.</summary>
        private bool FileStep(string command)
        {
            string why = SailingPlan.WhyNotFiled(1);
            if (why == null) ActOnPlan(command);
            else ShowTradeNote($"Not filed. {why}");
            return why == null;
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

        /// <summary>The window that the player sees before the others, or null. The studio covers them all.</summary>
        internal RectTransform WindowOnTop => ResolveActiveContentStudio() is { IsStudioOpen: true } studio ? studio.Window : WindowStack?.TopWindow;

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

        /// <summary>The run that sells all of the hold, or buys fuel and stores at the Exchange.</summary>
        public TacSimBatchCommandQueue BatchQueue { get; } = new TacSimBatchCommandQueue();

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
        private PlayerAvatarPreset _selectedAvatar = PlayerAvatarPreset.StellarTrooperFemale;
        private readonly List<Image> _avatarButtons = new List<Image>();

        public string CurrentServerUrlText => _urlInput != null ? _urlInput.text.Trim() : "https://dev1.conclav.io";
        public bool IsUpdateBannerVisibleForTests => (_loginUpdateBanner != null && _loginUpdateBanner.activeSelf) || (_updateChip != null && _updateChip.IsOn);
        public string UpdateBannerTextForTests => _loginUpdateText != null ? _loginUpdateText.text : string.Empty;

        // Top bar & HUD density chrome
        private GameObject _hudRoot;
        private bool _isCinematicHudActive;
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

        public string CurrentChatInputTextForTests => LineInTheField;
        public InputField ChatInputForTests => _chatInput;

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
        internal TacSimCommsLog CommsLog { get; private set; }
        private InputField _chatInput;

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

        /// <summary>
        /// Where AUTOPILOT takes her: the port of the passage that she is on or has left, which is not the one behind her. Without
        /// one, the port where the player was last.
        /// </summary>
        private string AutopilotPort =>
            _boundTradeState != null && TacSimTradeAndShipState.VenueNamed(_boundTradeState.VoyageDestination, out _) is { Length: > 0 } bound ? bound
            : string.IsNullOrEmpty(_activePortHint) ? "ceres" : _activePortHint;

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
            ResetQuestions();
            CoopDesk?.Forget();
            _activeHullRef = null;
            _activePortHint = null;
            _composingActive = false;

            CloseTradeTerminal();
            Panels.Reset();
            Talks?.Forget();
            if (_dockingPanel != null) _dockingPanel.SetActive(false);
            ResetPeople();
            if (_helmFlightBar != null) _helmFlightBar.SetActive(false);
            if (_bridgeHoloCtrlStrip != null) _bridgeHoloCtrlStrip.SetActive(false);

            ResetOffers();
            ResetPlace();
            ResetQuickBar();
            ResetNotices();
            ResetLog();
            if (_passwordInput != null) _passwordInput.text = string.Empty;

            foreach (var kv in _tabEchoLines)
                kv.Value.Clear();

            ResetSailing();
            _tradeHelp?.Forget();
            Exchange?.Reset();

            EconomyPanels?.ResetSessionState();
            Overlays?.ResetSessionState();
            SolarMap?.ResetSessionState();
            GroundChart?.ResetSessionState();
            CharacterSheet?.ResetSessionState();
            InventoryModal?.ResetSessionState();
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
            PanelBar?.Menu.SetOpen(false);
        }

        public void BuildHud()
        {
            ActiveInstance = this;
            _uiFont = TacSimFonts.Base;
            // Before the first window that is a side panel.
            Panels = new TacSimSidePanels();

            EnsureEventSystem();

            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                var ch = transform.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(ch);
                else DestroyImmediate(ch);
            }
            _avatarButtons.Clear();
            _destPortImages.Clear();
            if (Application.isPlaying && MushWsClient.LatestInstance != null && _boundWs == null)
                BindWsClient(MushWsClient.LatestInstance);

            var canvasGo = new GameObject("TacSimCanvas");
            canvasGo.transform.SetParent(transform, false);
            _canvas = canvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 20;

            TacSimScreenFit.Set(canvasGo.AddComponent<CanvasScaler>(), TacSimDisplayOptions.CurrentUiScale);
            canvasGo.AddComponent<GraphicRaycaster>();

            BuildActiveGameplayHud(canvasGo.transform);
            BuildLoginAndAvatarOverlay(canvasGo.transform);

            // Before the windows, whose buttons it watches.
            RigProgress = gameObject.GetComponent<TacSimRigProgress>() ?? gameObject.AddComponent<TacSimRigProgress>();
            RigProgress.BuildUi(_hudRoot.transform, _uiFont);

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
            InventoryModal.OnSellRequested += Sell;

            OpsDirectory = gameObject.GetComponent<TacSimOpsDirectory>() ?? gameObject.AddComponent<TacSimOpsDirectory>();
            OpsDirectory.BuildUi(_hudRoot.transform, _uiFont);

            BuildPanels(_hudRoot.transform);
            QuestJournal = gameObject.GetComponent<TacSimQuestJournal>() ?? gameObject.AddComponent<TacSimQuestJournal>();
            QuestJournal.BuildUi(_hudRoot.transform, _uiFont, Panels, () => WhyNothingGoes);
            BindJournal();
            BindTracker();
            Overlays?.BindQuestJournal(QuestJournal);
            GroundChart?.BindQuestJournal(QuestJournal);
            SolarMap?.BindQuestJournal(QuestJournal);
            OpsDirectory?.BindQuestJournal(QuestJournal);
            CharacterSheet?.BindQuestJournal(QuestJournal);
            QuestJournal.OnQuestsPanelUpdated += () =>
            {
                FollowTrip();
                RefreshSailingQuestGuidance();
                RefreshJournalBadge();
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
                Panels.Redraw();
            };

            SceneIntelModal = gameObject.GetComponent<TacSimSceneAndIntelModal>() ?? gameObject.AddComponent<TacSimSceneAndIntelModal>();
            SceneIntelModal.BuildUi(_hudRoot.transform, _uiFont);

            SocialModal = gameObject.GetComponent<TacSimSocialAndMailModal>() ?? gameObject.AddComponent<TacSimSocialAndMailModal>();
            SocialModal.BuildModal(_hudRoot.transform, _uiFont);
            SocialModal.OnUnreadMailCountChanged += PanelBar.ShowUnread;
            SocialModal.WhyNothingGoes = () => WhyNothingGoes;

            KeybindHelp = gameObject.GetComponent<TacSimKeybindHelp>() ?? gameObject.AddComponent<TacSimKeybindHelp>();
            KeybindHelp.BuildModal(_hudRoot.transform, _uiFont);

            CommandPalette = gameObject.GetComponent<TacSimCommandPalette>() ?? gameObject.AddComponent<TacSimCommandPalette>();
            CommandPalette.BuildModal(_hudRoot.transform, _uiFont);
            CommandPalette.BindQuestJournal(QuestJournal);

            DisplayOptions = gameObject.GetComponent<TacSimDisplayOptions>() ?? gameObject.AddComponent<TacSimDisplayOptions>();
            DisplayOptions.BuildModal(canvasGo.transform, _uiFont);
            DisplayOptions.OnHudDensityChanged -= ApplyHudDensityPreset;
            DisplayOptions.OnHudDensityChanged += ApplyHudDensityPreset;
            DisplayOptions.ApplyStartupPreferences();

            BugReportModal = gameObject.GetComponent<TacSimBugReportModal>() ?? gameObject.AddComponent<TacSimBugReportModal>();
            BugReportModal.BuildModal(canvasGo.transform, _uiFont);
            BugReportModal.OnReportSubmitted += msg =>
            {
                AppendLogLine(TacSimLogLine.Note("Bug report", MushProtocol.EscapeUnityRichText(msg)));
            };

            BuildRestoreChip(canvasGo.transform);

            var answer = CreatePanel(_hudRoot.transform, TacSimWindowRoom.AnswerStrip, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(14f, 6f), new Vector2(-116f, TacSimWindowRoom.AnswerTop), new Color(0.03f, 0.06f, 0.10f, 0.98f));
            _answerText = CreateText(answer.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.93f, 0.98f));
            TacSimEconomyPanels.MakeScrolling(answer, _answerText);
            answer.SetActive(false);
            Room = new TacSimWindowRoom(_hudRoot.transform, FloatingCallouts, Minimap);
            WindowStack = new TacSimWindowStack(this, Room);
            ApplyHudDensityPreset(TacSimDisplayOptions.CurrentHudDensity);

            IsInitialized = true;
            ShowLoginOverlay(true, "Sign in to mushd (e.g. https://dev1.conclav.io) to enter the 2350 Corridor.");
        }

        public bool IsCinematicHudActive => _isCinematicHudActive;
        internal TacSimWindowRoom Room { get; private set; }
        /// <summary>Which window lies on top, for the keys, the panel bar and Esc.</summary>
        internal TacSimWindowStack WindowStack { get; private set; }
        /// <summary>What the game answers to a press in a window that has no place for it and that covers the chat.</summary>
        private Text _answerText;
        private readonly List<string> _answerLines = new List<string>();
        private const int MaxAnswerLines = 60;

        private void ShowInAnswerStrip(string richLine, bool begins)
        {
            if (_answerText == null || string.IsNullOrWhiteSpace(richLine)) return;
            if (begins || !Room.Answered) _answerLines.Clear();
            _answerLines.Add(richLine);
            if (_answerLines.Count > MaxAnswerLines) _answerLines.RemoveAt(0);
            _answerText.text = string.Join("\n", _answerLines);
            if (begins) _answerText.rectTransform.anchoredPosition = Vector2.zero;
            Room.Answered = true;
        }

        public void ApplyHudDensityPreset(TacSimHudDensityPreset preset)
        {
            _isCinematicHudActive = preset == TacSimHudDensityPreset.Cinematic;
            bool showChrome = !_isCinematicHudActive;
            PanelBar?.SetHidden(_isCinematicHudActive);
            if (_commsPanelRect != null) _commsPanelRect.gameObject.SetActive(showChrome);
            UnitFrames?.SetHiddenByHudPreset(_isCinematicHudActive);
            Minimap?.SetHiddenByHudPreset(_isCinematicHudActive);
            if (RigProgress != null) RigProgress.IsHidden = _isCinematicHudActive;
            HidePlace(_isCinematicHudActive);
            HidePeople(_isCinematicHudActive);
            HideQuickBar(_isCinematicHudActive);
            HideNotices(_isCinematicHudActive);
            RefreshJournalBadge();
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

        // The parts of the HUD, each in a file of its own. A part that needs no such step has no body for it.
        partial void BuildBehind(Transform hud);
        partial void BuildColumnMap(Transform hud);
        partial void BuildTargetFrame(Transform hud);
        partial void FollowPlace();
        partial void FollowQuestions();
        partial void FollowOffers();
        partial void FollowPeople();
        partial void FollowQuickBar();
        partial void FollowNotices();
        partial void HidePlace(bool h);
        partial void HidePeople(bool h);
        partial void HideQuickBar(bool h);
        partial void HideNotices(bool h);
        partial void ResetLog();
        partial void ResetQuestions();
        partial void ResetOffers();
        partial void ResetPlace();
        partial void ResetPeople();
        partial void ResetQuickBar();
        partial void ResetNotices();

        private void BuildActiveGameplayHud(Transform root)
        {
            _hudRoot = CreatePanel(root, "GameplayHud", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.clear);

            // 0. Pooled 3D Screen-Space Tactical Brackets & Floating Callouts Layers (rendered behind HUD panels & modals)
            TacticalBrackets = gameObject.GetComponent<TacSimTacticalBrackets>() ?? gameObject.AddComponent<TacSimTacticalBrackets>();
            TacticalBrackets.BuildLayer(_hudRoot.transform, _uiFont);
            TacticalBrackets.OnDockAbortClicked += () => OnCommandSubmitted?.Invoke("ui:dock_abort");

            FloatingCallouts = gameObject.GetComponent<TacSimFloatingCallouts>() ?? gameObject.AddComponent<TacSimFloatingCallouts>();
            FloatingCallouts.BuildLayer(_hudRoot.transform, _uiFont);

            BuildBehind(_hudRoot.transform);

            var strip = BuildPlace();
            BuildColumnMap(_hudRoot.transform);

            BuildNotices();

            PanelBar = new TacSimPanelBar(_hudRoot.transform, _uiFont, this, strip);

            BuildTargetFrame(_hudRoot.transform);
            BuildPrompt();

            BuildQuickBar();

            BuildHelmFlightDeckBar(_hudRoot.transform);

            BuildLog();

            // 5. 60 Hz 6-DOF Bow Docking Collar HUD
            BuildDockingHudOverlay(_hudRoot.transform);

            // 6. Modal Inspector / NPC Conversation / Station Desk Window
            BuildModalInspector(_hudRoot.transform);

            // 7. The trade terminal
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

            _helmPlanPrimaryBtn = CreateButton(primaryBtnStrip.transform, "PLAN COURSE", new Color(0.16f, 0.40f, 0.56f), () => OnCommandSubmitted?.Invoke("ui:open_sailing"));
            _helmPlanPrimaryLbl = _helmPlanPrimaryBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_helmPlanPrimaryBtn);

            _helmDepartPrimaryBtn = CreateButton(primaryBtnStrip.transform, "DEPART -> STICKNEY", new Color(0.14f, 0.58f, 0.34f), () => OnCommandSubmitted?.Invoke("action:undock_selected"));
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
                string destShort = (destCode ?? trade?.SelectedDestinationPort ?? "a port").ToUpperInvariant();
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
                if (_helmPlanPrimaryLbl != null) _helmPlanPrimaryLbl.text = $"PLAN: {destShort}";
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

        private void BuildLoginAndAvatarOverlay(Transform root)
        {
            _loginPanel = CreatePanel(root, "LoginOverlay", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.02f, 0.04f, 0.07f, 0.90f));
            var loginOptionsBtn = CreateButton(_loginPanel.transform, "DISPLAY / OPTIONS", new Color(0.14f, 0.28f, 0.42f), () => DisplayOptions?.SetOpen(true));
            SetRect(loginOptionsBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-196f, -54f), new Vector2(-20f, -16f));
            // One press, because there is no ship and no unit to lose here. The menu does not open on this screen.
            var quitBtn = CreateButton(_loginPanel.transform, "QUIT", new Color(0.14f, 0.28f, 0.42f), () => AskToLeave(toCharacters: false));
            quitBtn.name = "LoginQuitButton";
            SetRect(quitBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-300f, -54f), new Vector2(-208f, -16f));
            var card = CreatePanel(_loginPanel.transform, "LoginCard", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-350f, -218f), new Vector2(350f, 218f), new Color(0.06f, 0.10f, 0.16f, 0.98f));

            var title = CreateText(card.transform, "RUSTMUSH // TACSIM 2350 — 3D CLIENT", 22, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.45f, 0.90f, 1f));
            SetRect(title.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(20f, -50f), new Vector2(-20f, -10f));

            _credentialsGroup = CreatePanel(card.transform, "CredentialsGroup", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.clear);

            string prefUrl = Application.isPlaying ? PlayerPrefs.GetString(PrefLastUrl, "https://dev1.conclav.io") : "https://dev1.conclav.io";
            string savedUrl = ResolveInitialServerUrl(
                Environment.GetCommandLineArgs(),
                Environment.GetEnvironmentVariable("TACSIM_SERVER_URL"),
                prefUrl);
            // The last account of this computer, and none on a new one.
            string savedAcct = Application.isPlaying ? PlayerPrefs.GetString(PrefLastAccount, string.Empty) : string.Empty;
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

        private void LateUpdate()
        {
            if (_hudRoot != null && Room != null)
            {
                LayOutChat();
                WindowStack.Follow();
                Panels.Follow(OnFoot);
                FollowTerminal();
                SolarMap?.Follow();
                Room.NoContacts = Overlays.ShownContactRows == 0;
                Room.SidePanel = Panels.Shown?.Root;
                Room.PanelIsFree = Panels.Shown != null && !HoldsControls;
                Room.SideWidth = SideWidth;
                Room.MindsAreBehind = ResolveActiveMindTerminal()?.IsBehind ?? false;
                Room.Arrange(Room.Writes(_chatInput.isFocused, Input.GetMouseButton(0)), ResolveActiveMindTerminal()?.Window, ResolveActiveContentStudio()?.Window, BugReportModal?.Window);
                FollowPlace();
                FollowQuestions();
                CoopDesk.Follow();
                FollowOffers();
                FollowPeople();
                FollowQuickBar();
                FollowNotices();
                Room.FitCard(DisplayOptions?.Card);
                SyncSailingUndockLabel();
                PanelBar.Refresh();
                NoteWhoHasTheKeys();
            }
        }

        /// <summary>
        /// Who had the keys when the last frame ended. Unity gives Enter and Esc to a field before `Update` runs here, and the field
        /// has let go of the keys by then. So the Esc that leaves the log would also close the window beside it, and the Enter that
        /// ends a line, in a window or in the log itself, would also put the cursor into the log.
        /// </summary>
        private bool _logHadKeys, _windowFieldHadKeys;
        /// <summary>Whether a field that the player sees had them, and the window that it stands in, or null for one in no window.</summary>
        private (bool HadKeys, RectTransform In) _fieldInFront;

        private bool LogHasKeys => _chatInput != null && _chatInput.isFocused || _commsSearchInput != null && _commsSearchInput.isFocused;

        internal void NoteWhoHasTheKeys()
        {
            _logHadKeys = LogHasKeys;
            _windowFieldHadKeys = !_logHadKeys && IsTextInputFocused;
            var field = _logHadKeys ? null : TacSimTextFields.Focused;
            var front = field != null ? WindowInFront : null;
            // One under another window can still have the keys. The player does not see it.
            _fieldInFront = (field != null && (front == null || field.transform.IsChildOf(front)), front);
        }

        /// <summary>The window over all others, which is the next that Esc closes, or null (<see cref="TryCloseTopmostModal"/>).</summary>
        private RectTransform WindowInFront =>
            PanelBar != null && PanelBar.Menu.IsOpen ? PanelBar.Menu.Window :
            ResolveActiveContentStudio() is { IsStudioOpen: true } studio ? studio.Window : WindowStack?.TopWindow;

        /// <summary>
        /// The first Esc in a field of any window: the field gives the keys back, its words stay (<see cref="TacSimPlainField"/>), and a first
        /// press waits no longer. The window closes with the next one.
        /// </summary>
        /// <returns>False when no field in front had the keys.</returns>
        private bool LeavesFieldInFront()
        {
            if (TacSimTextFields.AnyFocused) NoteWhoHasTheKeys();
            var (hadKeys, window) = _fieldInFront;
            if (!hadKeys || WindowInFront != window) return false;
            _fieldInFront = default;
            _windowFieldHadKeys = false;
            // The engine can have taken the keys away already. It keeps the field as the selected one, and Enter would open it again.
            TacSimTextFields.Focused?.DeactivateInputField();
            EventSystem.current?.SetSelectedGameObject(null);
            TacSimSecondPress.DropWaiting();
            // The palette takes the keys by itself when it opens. With nothing written, one Esc is enough to be rid of it.
            return CommandPalette == null || !CommandPalette.IsEmptyIn(window);
        }

        /// <summary>Esc leaves a field first, that of the log or of the window in front, then it closes a window, then it is for the world, and at last it opens the menu.</summary>
        internal void HandleEscape()
        {
            if (LogHasKeys || _logHadKeys)
            {
                _logHadKeys = false;
                _chatInput?.DeactivateInputField();
                _commsSearchInput?.DeactivateInputField();
                EventSystem.current?.SetSelectedGameObject(null);
            }
            else if (!LeavesFieldInFront() && !TryCloseTopmostModal() && !TacSimEscMenu.LeavesField() && OnEscapePressedWithNoModal?.Invoke() != true)
            {
                PanelBar?.Menu.SetOpen(true);
            }
        }

        /// <summary>The options, the bug report and the studio stand over the log. All other windows stand beside it.</summary>
        private bool IsLogCovered => DisplayOptions != null && DisplayOptions.IsOpen || BugReportModal != null && BugReportModal.IsOpen || (ResolveActiveContentStudio()?.IsStudioOpen ?? false);

        /// <summary>
        /// Closes ONLY what lies on top (`U-H30`): the menu, then the studio, then the window that was opened last
        /// (<see cref="TacSimWindowStack"/>), and at last the replay.
        /// </summary>
        public bool TryCloseTopmostModal()
        {
            if (PanelBar != null && PanelBar.Menu.IsOpen)
            {
                PanelBar.Menu.SetOpen(false);
                return true;
            }
            var studio = ResolveActiveContentStudio();
            if (studio != null && studio.IsStudioOpen)
            {
                studio.SetStudioOpen(false);
                return true;
            }
            if (WindowStack != null && WindowStack.CloseTop()) return true;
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
        /// The keys of the bridge, the same on all three clients: the tests press every key of
        /// `web/src/lib/fixtures/space/bridge_keys.json`. They work at the helm and outside a docking.
        /// </summary>
        public bool TryDispatchSpaceWeaponHotkey(KeyCode key)
        {
            if (Overlays == null || !Overlays.IsSpaceHelmCombatActive || IsDockingHudVisible)
                return false;
            if (_boundSpaceStage != null && _boundSpaceStage.IsDockingActive)
                return false;
            switch (key)
            {
                case KeyCode.Space:
                case KeyCode.F1:
                    OnSpaceQuickFireRequested?.Invoke();
                    return true;
                case KeyCode.T:
                case KeyCode.F2:
                    OnSpaceCombatHotkeyRequested?.Invoke("torp");
                    return true;
                case KeyCode.F:
                case KeyCode.F3:
                    OnSpaceCombatHotkeyRequested?.Invoke("railgun");
                    return true;
                case KeyCode.P:
                    OnSpaceCombatHotkeyRequested?.Invoke("pdc");
                    return true;
                case KeyCode.R:
                    OnSpaceCombatHotkeyRequested?.Invoke("scan");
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
                case KeyCode.W:
                    return Overlays.GiveThrottleByKey(1);
                case KeyCode.S:
                    return Overlays.GiveThrottleByKey(-1);
                case KeyCode.X:
                    return Overlays.ClickSpaceCutThrustForTests();
                case KeyCode.U:
                    return Overlays.ClickSpaceDecoupleForTests();
                case KeyCode.B:
                    return Overlays.ClickFlipRetrogradeForTests();
                case KeyCode.H:
                    return Overlays.GiveMatchByKey();
                case KeyCode.J:
                    return Overlays.ClickSpaceAimOrLeadForTests();
                case KeyCode.O:
                    return Overlays.ClickAlignProgradeForTests();
                case KeyCode.Y:
                    return Overlays.GiveApproachByKey();
                case KeyCode.K:
                    return Overlays.ClickSpaceEmconToggleForTests();
                default:
                    return false;
            }
        }

        private static readonly KeyCode[] BridgeKeys =
        {
            KeyCode.Space, KeyCode.F1, KeyCode.T, KeyCode.F2, KeyCode.F, KeyCode.F3, KeyCode.G, KeyCode.R, KeyCode.P,
            KeyCode.K, KeyCode.W, KeyCode.S, KeyCode.X, KeyCode.U, KeyCode.O, KeyCode.B, KeyCode.J, KeyCode.H, KeyCode.Y
        };

        /// <summary>An order key of the bridge. True when the key is taken.</summary>
        public bool PressBridgeKey(KeyCode key) =>
            TryDispatchSpaceWeaponHotkey(key) ||
            (Overlays != null && Overlays.IsSpaceHelmCombatActive && TryDispatchSpaceManeuverHotkey(key));

        /// <summary>At the helm F1 fires, so that the keys are on `?` alone. It still closes them.</summary>
        public bool F1ShowsTheKeys => Overlays == null || !Overlays.IsSpaceHelmCombatActive || IsDockingHudVisible || IsModalOpen;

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
                HandleEscape();
            }

            if ((Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) &&
                Input.GetKeyDown(KeyCode.K) &&
                (_loginPanel == null || !_loginPanel.activeSelf))
            {
                if (CommandPalette != null && CommandPalette.IsOpen)
                    WindowStack?.Press("CommandPaletteModal", CommandPalette.ToggleOpen);
                else if (!IsTextInputFocused)
                    CommandPalette?.SetOpen(true);
            }

            bool asksForKeys = Input.GetKeyDown(KeyCode.Slash) &&
                (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));
            bool togglesKeys = (asksForKeys || (Input.GetKeyDown(KeyCode.F1) && F1ShowsTheKeys)) &&
                (_loginPanel == null || !_loginPanel.activeSelf) &&
                (!IsTextInputFocused || (KeybindHelp != null && KeybindHelp.IsOpen && !KeybindHelp.IsAnyInputFocused));
            if (togglesKeys)
            {
                WindowStack?.Press("KeybindsAndMacrosModal", KeybindHelp.ToggleOpen);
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
                AskForBugReport();
            }

            if (Input.GetKeyDown(KeyCode.M) && !IsTextInputFocused &&
                !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl) &&
                (_loginPanel == null || !_loginPanel.activeSelf) &&
                ((SolarMap != null && SolarMap.IsOpen) || !ShouldSuppressModalHotkeyForCombat(KeyCode.M)))
            {
                WindowStack?.Press("SolarSystemMapOverlay", () => SolarMap.SetOpen(!SolarMap.IsOpen));
            }

            if (Input.GetKeyDown(KeyCode.G) && !IsTextInputFocused && !IsDockingHudVisible &&
                !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl) &&
                !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt) &&
                (_loginPanel == null || !_loginPanel.activeSelf) &&
                ((GroundChart != null && GroundChart.IsOpen) || !ShouldSuppressModalHotkeyForCombat(KeyCode.G)))
            {
                WindowStack?.Press("PlanetaryGroundChartModal", GroundChart.ToggleOpen);
            }

            if (Input.GetKeyDown(KeyCode.C) && !IsTextInputFocused &&
                !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl) &&
                !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt) &&
                (_loginPanel == null || !_loginPanel.activeSelf) &&
                ((CharacterSheet != null && CharacterSheet.IsOpen) || !ShouldSuppressModalHotkeyForCombat(KeyCode.C)))
            {
                WindowStack?.Press("CharacterShipSheetModal", CharacterSheet.ToggleOpen);
            }

            if (Input.GetKeyDown(KeyCode.I) && !IsTextInputFocused &&
                !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl) &&
                !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt) &&
                (_loginPanel == null || !_loginPanel.activeSelf) &&
                ((InventoryModal != null && InventoryModal.IsOpen) || !ShouldSuppressModalHotkeyForCombat(KeyCode.I)))
            {
                WindowStack?.Press("InventoryManifestModal", InventoryModal.ToggleOpen);
            }

            if (Input.GetKeyDown(KeyCode.N) && !IsTextInputFocused &&
                !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl) &&
                !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt) &&
                (_loginPanel == null || !_loginPanel.activeSelf) &&
                ((OpsDirectory != null && OpsDirectory.IsOpen) || !ShouldSuppressModalHotkeyForCombat(KeyCode.N)))
            {
                WindowStack?.Press("OpsDirectoryModal", OpsDirectory.ToggleOpen);
            }

            if (Input.GetKeyDown(KeyCode.O) && !IsTextInputFocused &&
                !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl) &&
                !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt) &&
                (_loginPanel == null || !_loginPanel.activeSelf) &&
                ((SocialModal != null && SocialModal.IsOpen) || !ShouldSuppressModalHotkeyForCombat(KeyCode.O)))
            {
                WindowStack?.Press("SocialMailCommsModal", SocialModal.ToggleOpen);
            }

            if (Input.GetKeyDown(KeyCode.J) && !IsTextInputFocused &&
                !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl) &&
                !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt) &&
                (_loginPanel == null || !_loginPanel.activeSelf) &&
                ((QuestJournal != null && QuestJournal.HasAnyModalOpen) || !ShouldSuppressModalHotkeyForCombat(KeyCode.J)))
            {
                WindowStack?.Press("QuestAndOpsJournalModal", QuestJournal.ToggleOpen);
            }

            if (Input.GetKeyDown(KeyCode.L) && !IsTextInputFocused &&
                !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl) &&
                !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt) &&
                (_loginPanel == null || !_loginPanel.activeSelf) &&
                ((SceneIntelModal != null && SceneIntelModal.IsOpen) || !ShouldSuppressModalHotkeyForCombat(KeyCode.L)))
            {
                WindowStack?.Press("SceneAndSignalIntelModal", SceneIntelModal.ToggleOpen);
            }

            // Quick command/chat focus hotkeys (`+`, `/`, `@`, and `Enter`).
            bool ctrlOrAltHeld = TacSimTypedLine.CtrlOrAltHeld;
            bool enterPressed = !ctrlOrAltHeld && (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter));
            string begins = ctrlOrAltHeld ? string.Empty : TacSimTypedLine.BeginsWith(Input.inputString, Input.GetKeyDown, TacSimTypedLine.ShiftHeld);
            bool activatedChatThisFrame = TryHandleChatActivationInput(begins, false, false, false, enterPressed);

            // Up/Down command history recall inside the chat input bar
            if (!activatedChatThisFrame && _chatInput != null && _chatInput.isFocused && _commandHistory.Count > 0)
            {
                if (Input.GetKeyDown(KeyCode.UpArrow))
                    RecallCommandHistory(-1);
                else if (Input.GetKeyDown(KeyCode.DownArrow))
                    RecallCommandHistory(+1);
            }

            if (CommsTakesPageKeys)
            {
                if (Input.GetKeyDown(KeyCode.PageUp)) CommsLog.Page(-1);
                else if (Input.GetKeyDown(KeyCode.PageDown)) CommsLog.Page(1);
            }

            // WoW/EQ 1-9 numbered Action Hotbar, F5-F8 Custom Macros & Tab target cycling when no modal, docking collar, or text box is active
            // The field of the log has the keys only at the end of the frame, and `@` is on the key of the second slot.
            bool gameplayHotkeysReady = !activatedChatThisFrame && !IsTextInputFocused &&
                !IsDockingHudVisible &&
                (_loginPanel == null || !_loginPanel.activeSelf) &&
                !HoldsControls;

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
                // An F1 that has just closed the keys does not fire, and a chord is no key of the bridge.
                else if (!togglesKeys && !ctrlOrAltHeld && Array.Exists(BridgeKeys, key => Input.GetKeyDown(key) && PressBridgeKey(key)))
                {
                    // Taken.
                }
                else if (Input.GetKeyDown(KeyCode.T))
                {
                    TacticalOverview?.ToggleVisible();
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
                else if (Input.GetKeyDown(KeyCode.F8) && !TacSimTypedLine.ShiftHeld)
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
            // It lies over the sign-in, on the buttons there. A clean view that was saved gets it when the player comes in.
            if (_cinematicRestoreChip != null) _cinematicRestoreChip.SetActive(_isCinematicHudActive && !visible);
            if (statusMessage != null && _loginStatusText != null)
                _loginStatusText.text = statusMessage;
        }

        public void SetLoginStatus(string statusMessage)
        {
            if (_loginStatusText != null) _loginStatusText.text = statusMessage;
        }

        public void SetConnectionBadge(MushWsConnectionState state)
        {
            PanelBar?.ShowConnection(state);
        }

        /// <summary>
        /// Why nothing can be sent now, or null. Every act that sends is off then and says this. A client that never tried to connect
        /// counts as connected.
        /// </summary>
        internal string WhyNothingGoes => _boundWs == null || _boundWs.CanEnqueueOutbound ? null
            : _boundWs.State == MushWsConnectionState.Reconnecting ? "Reconnecting. Nothing can be sent now."
            : "Not connected. Nothing can be sent now.";

        /// <summary>Where the player is, as the game tells it in each frame.</summary>
        internal TacSimActiveStage Stage { get; set; }
        /// <summary>The player walks, ashore or aboard. The parts of the frame that belong to the walk go by this alone.</summary>
        internal bool OnFoot => Stage == TacSimActiveStage.StationWalk || Stage == TacSimActiveStage.ShipInteriorWalk;

        private static void DestroySafe(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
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
                fired = TriggerQuickActionSlot(slotIndex);

            if (fired)
            {
                _lastTriggeredActionSlotIndex = slotIndex;
                _lastTriggeredActionSlotContext = stance;
                RefreshUnifiedFocusAndStanceFeedback();
            }
            return fired;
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
            RefreshJournalBadge();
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
            RigProgress?.BindTradeState(state);
            QuestJournal?.BindTradeState(state);
            Overlays?.BindTradeState(state);
            GroundChart?.BindTradeState(state);
            SolarMap?.BindTradeState(state);
            OpsDirectory?.BindTradeState(state);
            CharacterSheet?.BindTradeState(state);
            InventoryModal?.BindTradeState(state);
            if (_boundTradeState != null)
            {
                _boundTradeState.KnowRuns(BatchQueue, EconomyPanels?.BatchQueue, InventoryModal?.BatchQueue, GroundChart?.BatchQueue);
                _boundTradeState.OnStateChanged += HandleBoundTradeStateChanged;
                _boundTradeState.OnTradeDeltasDetected += HandleBoundTradeDeltasDetected;
            }
            SelectCustomTradeQuantity(1);
            SelectDestinationPort(state?.SelectedDestinationPort);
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
            sb.AppendFormat("Dampeners [X]: <b>{0}</b>  |  Guidance Assist: <b>{1}</b>\n",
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
            var t = TacSimFonts.CreateText(parent, "Text", _uiFont, content, size, style, align, color);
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
