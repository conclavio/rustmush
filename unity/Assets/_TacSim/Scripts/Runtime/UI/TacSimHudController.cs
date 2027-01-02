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
            bool isWorks = IsTradePanelOpen && ActiveTradeTab == TradeTerminalTab.Industry;
            bool isPrices = IsTradePanelOpen && ActiveTradeTab == TradeTerminalTab.History && !IsHistoryOld;
            EconomyPanels?.FollowFeeds(feeds, IsTradePanelOpen && !isPrices ? ActiveTradeTab : (TradeTerminalTab?)null);
            Works?.FollowFeeds(isWorks, feeds);
            Money?.FollowFeeds(IsTradePanelOpen && ActiveTradeTab == TradeTerminalTab.Money, feeds);
            Prices?.FollowFeeds(isPrices, feeds);
            CharacterSheet?.FollowFeeds(feeds);
            GroundChart?.FollowFeeds(feeds);
            Overlays?.FollowFeeds(feeds);
            bool sheet = CharacterSheet != null && CharacterSheet.IsOpen;
            bool charter = Panels.Wants(TacSimPanelFeeds.Charter);
            // What a sale from a chartered hold brings goes by the share in the papers, in the trade window as at the counter of a talk.
            bool sells = _boundTradeState != null && _boundTradeState.ShipHoldCharterLocked && (Panels.Wants(TacSimPanelFeeds.Board) ||
                IsTradePanelOpen && (ActiveTradeTab == TradeTerminalTab.Exchange || ActiveTradeTab == TradeTerminalTab.Sailing) || SolarMap != null && SolarMap.IsOpen);
            _boundTradeState?.Charter.Follow(feeds, sheet || charter || sells,
                sheet || (SolarMap != null && SolarMap.IsOpen) || (Overlays != null && Overlays.ShowsLicense) || Panels.Wants(TacSimPanelFeeds.License),
                _boundTradeState.KnownCreditsMinor, offer: charter);
            FollowRigOffers(feeds);
            QuestJournal?.FollowFeeds(feeds);
            RigProgress?.FollowField(feeds);
            RigProgress?.Step();
            BookedPassenger.Follow(feeds);
            // The runs of the Exchange go behind the filed plan too.
            bool trades = IsTradePanelOpen && (ActiveTradeTab == TradeTerminalTab.Sailing || ActiveTradeTab == TradeTerminalTab.Exchange);
            PlanDraft.Tick();
            FollowHelmState();
            // Both charts add a departure behind the plan, and the one of the sky says whether it leaves at once.
            _hullsFeed.Follow(trades || (SolarMap?.IsOpen ?? false) || (GroundChart?.IsOpen ?? false) || (CharacterSheet?.IsOpen ?? false) || (OpsDirectory?.IsOpen ?? false) || Panels.Wants(TacSimPanelFeeds.Hulls) || HelmState.IsQuiet, feeds);
            if (Time.unscaledTime >= _drawLegsAt && IsTradePanelOpen && ActiveTradeTab == TradeTerminalTab.Sailing)
            {
                _drawLegsAt = Time.unscaledTime + 1f;
                DrawSailing();
            }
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
            Works?.Read();
            Money?.Read();
            Prices?.Read();
            GroundChart?.ReadFeeds();
            Overlays?.ReadFeeds();
            SolarMap?.ReadLicense();
            QuestJournal?.ReadFeeds();
            BookedPassenger.Read();
            FollowCharterOnQuickBar();
            if (IsTradePanelOpen) RefreshTradeTerminal();
            TouchHelm();
            Panels.Redraw();
        }
        /// <summary>The windows that do not follow the state of the ship by themselves.</summary>
        internal void DrawPassages()
        {
            if (CharacterSheet != null && CharacterSheet.IsOpen) CharacterSheet.RefreshContents();
            CommandPalette?.Redraw();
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
                _boundWs.OnCommandsOffered += HearOffer;
            }
        }

        private void UnbindWsClient()
        {
            if (_boundWs == null) return;
            _boundWs.OnRoomReceived -= HandleWsRoomReceived;
            _boundWs.OnFatalSessionEnded -= HandleWsFatalSessionEnded;
            _boundWs.OnCommandsOffered -= HearOffer;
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
            _roomHere = rv;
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
            _roomHere = null;
            if (_helmFlightBar != null) _helmFlightBar.SetActive(false);
            if (_bridgeHoloCtrlStrip != null) _bridgeHoloCtrlStrip.SetActive(false);

            ResetOffers();
            ResetPlace();
            ResetQuickBar();
            ResetHelm();
            ResetGround();
            ResetNotices();
            ResetLog();
            if (_passwordInput != null) _passwordInput.text = string.Empty;

            foreach (var kv in _tabEchoLines)
                kv.Value.Clear();

            Sailing?.Reset();
            Works?.Reset();
            Money?.Reset();
            Prices?.Reset();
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
                TouchHelm();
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
            BuildHelm();
            BuildGround();

            BuildLog();

            // 5. 60 Hz 6-DOF Bow Docking Collar HUD
            BuildDockingHudOverlay(_hudRoot.transform);

            // 6. Modal Inspector / NPC Conversation / Station Desk Window
            BuildModalInspector(_hudRoot.transform);

            // 7. The trade terminal
            BuildTradeAndSailingTerminal(_hudRoot.transform);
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
                // The line with the hold and the tank stays in sight over a panel, on foot and at the quiet helm.
                Panels.Follow(OnFoot || HelmState.IsQuiet);
                FollowTerminal();
                SolarMap?.Follow();
                Room.NoContacts = Overlays.ShownContactRows == 0;
                Room.SidePanel = Panels.Shown?.Root;
                Room.PanelIsFree = Panels.Shown != null && !HoldsControls;
                Room.SideWidth = SideWidth;
                Room.IsOnGround = IsOnGround;
                Room.MindsAreBehind = ResolveActiveMindTerminal()?.IsBehind ?? false;
                Room.Arrange(Room.Writes(_chatInput.isFocused, Input.GetMouseButton(0)), ResolveActiveMindTerminal()?.Window, ResolveActiveContentStudio()?.Window, BugReportModal?.Window);
                FollowPlace();
                FollowQuestions();
                CoopDesk.Follow();
                FollowOffers();
                FollowPeople();
                FollowQuickBar();
                FollowHelm();
                FollowGround();
                FollowNotices();
                Room.FitCard(DisplayOptions?.Card);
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
            else if (!LeavesFieldInFront() && !(Ops?.Leave() ?? false) && !(Helm?.Leaves() ?? false) && !(Ground?.Leaves() ?? false) && !TryCloseTopmostModal() && !TacSimEscMenu.LeavesField() && OnEscapePressedWithNoModal?.Invoke() != true)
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
        /// Space Helm pilots can fire Alpha Strike (G), Align Prograde (O), and Aim Nose (J), and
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
                    return HelmState.IsQuiet ? Ops.PressDecouple() : Overlays.ClickSpaceDecoupleForTests();
                case KeyCode.B:
                    return Overlays.ClickFlipRetrogradeForTests();
                case KeyCode.H:
                    return Overlays.GiveMatchByKey();
                case KeyCode.J:
                    return Overlays.TriggerSpaceAimNose();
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
            // What a number means has just changed: the strip with its windows gave way to a row with guns, or came back.
            FollowHelmState();
            if (Time.unscaledTime < HelmKeysRestUntil) return false;
            string stance = ActiveActionBarContext;
            bool fired = false;
            if (IsOnGround)
                fired = Ground.Press(slotIndex + 1);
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
            FollowHelmState();
            TouchHelm();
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
            if (_boundSpaceStage != null) _boundSpaceStage.OnSpaceTelemetryChanged -= TouchHelm;
            _boundSpaceStage = space;
            if (space != null) space.OnSpaceTelemetryChanged += TouchHelm;
            SolarMap?.BindSpaceStage(space);
            GroundChart?.BindSpaceStage(space);
            QuestJournal?.BindSpaceStage(space);
            InventoryModal?.BindSpaceStage(space);
            if (_lastQuickActionSeated.HasValue)
                RefreshContextualQuickActions(_lastQuickActionKey, _lastQuickActionSeated.Value);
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
