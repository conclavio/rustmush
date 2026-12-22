using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// Staff Content Studio modal for the Unity 3D client (`[F8]`, Command Palette "Content Studio").
    /// Brings Unity to parity with Web's `ContentStudio.svelte` over `InvokeRequest::ContentStudio`
    /// (`catalog`, `read`, `check`, `publish`, `assist`) and `InvokeRequest::UnitDesign`, with
    /// bounded Undo/Redo, multi-file Workspace staging, live ballistics/stowage calculators,
    /// structured NPC/Quest/Component/Corridor/Room editors, and a toggleable canonical Raw JSON view.
    /// </summary>
    public sealed class TacSimContentStudioModal : MonoBehaviour
    {
        private const int SortingOrderHiddenBehindLogin = 15;
        private const int SortingOrderActiveOnline = 23;
        public const int MaxPendingRequests = 64;
        public const float PendingRequestTimeoutSec = 30f;
        // The server's model call may take 60 s, and one repair call as long again.
        public const float PendingAssistTimeoutSec = 150f;

        public static TacSimContentStudioModal ActiveInstance { get; private set; }
        private static readonly List<TacSimContentStudioModal> LiveModals = new List<TacSimContentStudioModal>();

        public static bool IsAnyInputFocused
        {
            get
            {
                for (int i = 0; i < LiveModals.Count; i++)
                {
                    var m = LiveModals[i];
                    if (m != null && m.HasFocusedInput) return true;
                }
                return false;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void EnsureRuntimeInstance()
        {
            if (FindAnyObjectByType<TacSimContentStudioModal>() != null)
                return;
            var go = new GameObject("TacSimContentStudioModal");
            DontDestroyOnLoad(go);
            var modal = go.AddComponent<TacSimContentStudioModal>();
            modal.BuildStudioUi();
            if (MushWsClient.LatestInstance != null)
                modal.BindClient(MushWsClient.LatestInstance);
        }

        public bool IsStudioOpen => _windowRoot != null && _windowRoot.activeSelf;

        public bool HasFocusedInput =>
            IsStudioOpen && (
                (_fieldAInput != null && _fieldAInput.isFocused) ||
                (_fieldBInput != null && _fieldBInput.isFocused) ||
                (_fieldCInput != null && _fieldCInput.isFocused) ||
                (_bodyInput != null && _bodyInput.isFocused) ||
                (_assistBriefInput != null && _assistBriefInput.isFocused) ||
                (_rawJsonInput != null && _rawJsonInput.isFocused) ||
                (_packList != null && _packList.Filter.isFocused) ||
                (_entryList != null && _entryList.Filter.isFocused) ||
                (_wizardNameInput != null && _wizardNameInput.isFocused) ||
                (_wizardSlugInput != null && _wizardSlugInput.isFocused) ||
                (_stationLayoutView != null && _stationLayoutView.HasFocusedInput));

        public bool CanOpenViaHotkey =>
            _ws != null &&
            _ws.State == MushWsConnectionState.Online &&
            !IsLoginOverlayBlocking();

        public ContentStudioTab ActiveTab { get; private set; } = ContentStudioTab.Npcs;
        public ContentStudioCatalog Catalog { get; private set; } = ContentStudioCatalog.Empty();
        public StudioDocumentHistory History { get; } = new StudioDocumentHistory(50);
        public ContentWorkspaceChangeSet Workspace { get; } = new ContentWorkspaceChangeSet();

        public string SelectedDocumentId { get; private set; } = string.Empty;
        public string SelectedRepoPath { get; private set; } = string.Empty;
        public string SelectedEntryId { get; private set; } = string.Empty;
        public int? LatchedVersion { get; private set; }
        public bool IsRetired { get; private set; }
        public JsonNode BaselineDocument { get; private set; }
        public JsonNode ActiveDocument { get; private set; }
        public string ComputedDigest { get; private set; } = string.Empty;
        public int UncheckedStagedCount
        {
            get
            {
                var files = Workspace.GetAllFiles();
                int count = 0;
                for (int i = 0; i < files.Count; i++)
                {
                    if (!files[i].IsChecked || files[i].Refusals.Count > 0)
                        count++;
                }
                return count;
            }
        }
        public string ActiveCheckStatusKind
        {
            get
            {
                if (_pending.Count > 0 && !string.IsNullOrEmpty(SelectedDocumentId))
                {
                    foreach (var p in _pending.Values)
                        if (p.Op == PendingOp.Check &&
                            string.Equals(p.TargetId, SelectedDocumentId, StringComparison.Ordinal))
                            return "checking";
                }
                var staged = !string.IsNullOrEmpty(SelectedDocumentId) ? Workspace.Get(SelectedDocumentId) : null;
                int refCount = _refusals.Count > 0 ? _refusals.Count : (staged != null ? staged.Refusals.Count : 0);
                if (refCount > 0) return "refused";
                if (staged != null && !staged.IsChecked) return "unchecked";
                string digest = !string.IsNullOrEmpty(ComputedDigest)
                    ? ComputedDigest
                    : (staged != null ? staged.Digest : string.Empty);
                if ((staged != null && staged.IsChecked) || !string.IsNullOrEmpty(digest)) return "checked";
                return "clean";
            }
        }
        public string ActiveCheckStatusLabel
        {
            get
            {
                string kind = ActiveCheckStatusKind;
                if (kind == "checking") return "Checking...";
                var staged = !string.IsNullOrEmpty(SelectedDocumentId) ? Workspace.Get(SelectedDocumentId) : null;
                int refCount = _refusals.Count > 0 ? _refusals.Count : (staged != null ? staged.Refusals.Count : 0);
                if (kind == "refused") return $"Refusals ({refCount})";
                if (kind == "unchecked") return "Modified · Unchecked";
                if (kind == "checked")
                {
                    string digest = !string.IsNullOrEmpty(ComputedDigest)
                        ? ComputedDigest
                        : (staged != null ? staged.Digest : string.Empty);
                    return !string.IsNullOrEmpty(digest)
                        ? $"Server Checked ({digest.Substring(0, Math.Min(8, digest.Length))})"
                        : "Server Checked";
                }
                return "Clean";
            }
        }
        public bool ShowRawJson { get; private set; }
        public bool RelocateSelectedNpcLive { get; private set; }
        public string StatusMessage { get; private set; } = "Ready. Press Refresh Catalog or select a document.";
        public string ErrorMessage { get; private set; } = string.Empty;
        public IReadOnlyList<string> LastRefusals => _refusals;
        public IReadOnlyList<CascadePackEntry> LastCascade => _cascadePacks;
        public int CascadePackCount => _cascadePacks.Count;
        public bool HasUnsignedCascadePacks
        {
            get
            {
                var files = Workspace.GetAllFiles();
                for (int i = 0; i < files.Count; i++)
                {
                    if (files[i].IsCascade && (!files[i].IsChecked || files[i].Refusals.Count > 0))
                        return true;
                }
                return false;
            }
        }
        public string WorkspaceStatusFilter { get; private set; } = "all";
        public string WorkspaceFilterQuery { get; private set; } = string.Empty;
        public bool WorkspaceDiffChangesOnly { get; private set; }
        public string WorkspaceDiffSearchQuery { get; private set; } = string.Empty;
        public string FocusedWorkspacePackId { get; private set; } = string.Empty;
        public int PendingRequestCount => _pending.Count;
        public MushWsClient BoundClient => _ws;
        public TacSimHudController BoundHud => _explicitHud;
        public string InspectorSummaryText => _inspectorSummaryText != null ? _inspectorSummaryText.text : string.Empty;
        public string BannerText => _bannerText != null ? _bannerText.text : string.Empty;
        public TacSimStationLayoutView StationLayoutView => _stationLayoutView;
        public TacSimUnitDesignerView UnitDesignerView => _unitDesignerView;
        public TacSimLookStudioView LookStudioView => _lookStudioView;
        public TacSimComponentStudioView ComponentStudioView => _componentStudioView;
        public TacSimQuestNpcView QuestNpcView => _questNpcView;
        public TacSimCorridorView CorridorView => _corridorView;
        public TacSimStudio3DPreviewBridge Preview3D => _preview3D;
        public MushRoomView LastLiveRoom { get; private set; }
        public StudioInworldEditContext LastInworldContext { get; private set; }
        public bool ShowQuestNpcGraph { get; private set; } = true;
        public bool ShowCorridorVisuals { get; private set; } = true;

        public event Action<ContentStudioCatalog> OnCatalogUpdated;
        public event Action<string, JsonNode> OnDocumentLoaded;
        public event Action<string, JsonNode> OnDocumentEdited;

        private enum PendingOp
        {
            Catalog,
            Read,
            Check,
            Publish,
            Assist,
            // The repository's text of a pack whose live text was read.
            ReadRepository
        }

        private sealed class PendingStudioRequest
        {
            public PendingOp Op;
            public string TargetId;
            public string AssistFamily;
            public string AssistScope;
            // The NPC or quest that the draft was asked for.
            public string AssistEntryId;
            public float SentAtRealtime;
            // The workspace's edit count of TargetId when the request left.
            public long Revision;
            // Set for a read of the repository's text: the live text that the pack was loaded as.
            public JsonNode Baseline;
            // Sent by Check & Sign All, which goes on with what is still unsigned after the last reply.
            public bool CheckAll;
            // Set for a read that a tool asked for. The pack is not opened.
            public SideLoad Side;
            // Set for a read of one gun pack. It gets the answer, or null when none came.
            public Action<JsonNode> GunPackRead;
        }

        // What the server has of a pack that a tool changes without opening it.
        private sealed class LoadedPack
        {
            // Null when the server has no such pack.
            public JsonNode Doc;
            public JsonNode Baseline;
            public int? LatchedVersion;
        }

        private sealed class SideLoad
        {
            public string Purpose;
            public int Waiting;
            public bool Failed;
            public Dictionary<string, LoadedPack> Packs;
            public Action<Dictionary<string, LoadedPack>> Then;
        }

        // In front of an id, it asks for the repository's text (REPOSITORY_ID_PREFIX in mush-proto).
        private const string RepositoryIdPrefix = "repository/";

        private MushWsClient _ws;
        private TacSimHudController _explicitHud;
        private Font _font;
        private Canvas _canvas;
        private GameObject _windowRoot;

        private readonly Dictionary<ulong, PendingStudioRequest> _pending = new Dictionary<ulong, PendingStudioRequest>();
        private readonly HashSet<string> _checkAllFailed = new HashSet<string>(StringComparer.Ordinal);
        private int _checkAllPassesLeft;
        private readonly List<string> _refusals = new List<string>();
        private readonly List<CascadePackEntry> _cascadePacks = new List<CascadePackEntry>();
        private readonly List<string> _relocateNpcIds = new List<string>();

        private readonly List<Image> _tabImages = new List<Image>();
        private TacSimStudioScrollList _packList;
        private TacSimStudioScrollList _entryList;

        private Text _docHeaderText;
        private Text _bannerText;
        private Text _inspectorTitleText;
        private Text _inspectorSummaryText;
        private Text _fieldALabel;
        private Text _fieldBLabel;
        private Text _fieldCLabel;
        private Text _bodyLabel;
        private InputField _fieldAInput;
        private InputField _fieldBInput;
        private InputField _fieldCInput;
        private InputField _bodyInput;
        private InputField _assistBriefInput;
        private InputField _rawJsonInput;
        private GameObject _rawJsonPanel;
        private GameObject _structuredPanel;
        private TacSimStationLayoutView _stationLayoutView;
        private TacSimUnitDesignerView _unitDesignerView;
        private TacSimLookStudioView _lookStudioView;
        private TacSimComponentStudioView _componentStudioView;
        private TacSimQuestNpcView _questNpcView;
        private TacSimCorridorView _corridorView;
        private readonly TacSimStudio3DPreviewBridge _preview3D = new TacSimStudio3DPreviewBridge();
        private Button _preview3DBtn;
        private Text _preview3DBtnLabel;
        private string _pendingEntryFocusId = string.Empty;
        private Button _undoBtn;
        private Button _redoBtn;
        private Button _checkBtn;
        private Button _publishBtn;
        private Button _rawToggleBtn;
        private Button _applyFieldBtn;
        private Button _addEntryBtn;
        private Text _addEntryBtnLabel;
        private Button _assistBtn;
        private Button _relocateToggleBtn;
        private Text _relocateToggleLabel;
        private RectTransform _packPane;
        private RectTransform _entryPane;
        private GameObject _preview3DPane;
        private RawImage _preview3DImage;
        private Button _showVisualsBtn;
        private Text _showVisualsLabel;
        private Button _revertBtn;
        private Text _revertBtnLabel;
        private Button _unstageBtn;
        private Text _unstageBtnLabel;
        private Button _checkAllBtn;
        // The press that the next one confirms: the button, the file and its edit count.
        private string _dropAsked = string.Empty;
        private Button _wizardBtn;
        private Text _wizardBtnLabel;
        private GameObject _wizardPanel;
        private Text _wizardTitleText;
        private Text _wizardNoteText;
        private InputField _wizardNameInput;
        private InputField _wizardSlugInput;
        private Button _wizardKindBtn;
        private Text _wizardKindLabel;
        private ContentStudioTab _wizardTab;
        // Counts the forms opened, so that late reads of one form stage nothing under the next.
        private int _wizardFormNo;
        private string _wizardKind = string.Empty;
        private string _prBaseUrl = "http://127.0.0.1:8080";
        private bool _prBaseUrlExplicit;
        private bool _prSubmitInFlight;
        private bool _prConfirmArmed;
        private string _latestReadTargetId = string.Empty;
        private string _workspacePrSlug = string.Empty;
        private string _workspacePrTitle = string.Empty;
        private string _workspacePrToken = string.Empty;
        private bool _workspaceFormDirty;
        public ContentPrPreflightResponse LastPreflightResult { get; private set; }
        // The files that the last answer refused because the base branch has moved on from their baseline.
        private readonly List<ContentPrPreflightFileReport> _driftedFiles = new List<ContentPrPreflightFileReport>();
        public bool IsPrSubmitInFlight => _prSubmitInFlight;
        public bool IsPrConfirmArmed => _prConfirmArmed;

        private void Awake()
        {
            ActiveInstance = this;
            MushWsClient.OnInstanceCreated += HandleClientCreated;
            if (!LiveModals.Contains(this))
                LiveModals.Add(this);
        }

        private void OnDestroy()
        {
            if (ActiveInstance == this)
                ActiveInstance = null;
            LiveModals.Remove(this);
            MushWsClient.OnInstanceCreated -= HandleClientCreated;
            _preview3D.Dispose();
            UnbindClient();
        }

        private void HandleClientCreated(MushWsClient client)
        {
            BindClient(client);
        }

        public void BindClient(MushWsClient client)
        {
            if (_ws == client) return;
            UnbindClient();
            _ws = client;
            if (_ws != null)
            {
                _ws.OnInvokeResultReceived += HandleInvokeResult;
                _ws.OnFatalSessionEnded += HandleFatalSessionEnded;
                _ws.OnRoomReceived += HandleRoomReceived;
            }
        }

        private void UnbindClient()
        {
            if (_ws == null) return;
            _ws.OnInvokeResultReceived -= HandleInvokeResult;
            _ws.OnFatalSessionEnded -= HandleFatalSessionEnded;
            _ws.OnRoomReceived -= HandleRoomReceived;
            _ws = null;
        }

        private void HandleRoomReceived(MushRoomView room)
        {
            if (room != null) LastLiveRoom = room;
        }

        public void BindHud(TacSimHudController hud)
        {
            _explicitHud = hud;
        }

        private TacSimHudController ResolveActiveHud()
        {
            if (_explicitHud != null) return _explicitHud;
            var active = TacSimHudController.ActiveInstance;
            if (active == null) return null;
            if (Application.isPlaying) return active;
            if (_ws != null && ReferenceEquals(active.BoundWsClient, _ws)) return active;
            return null;
        }

        private bool IsLoginOverlayBlocking()
        {
            var hud = ResolveActiveHud();
            return hud != null && hud.IsLoginOverlayVisible;
        }

        private void HandleFatalSessionEnded(string _)
        {
            // B-116: preserve staged workspace across network disconnects so edits are not lost.
            ResetSessionState(clearWorkspace: false);
        }

        public void ResetSessionState(bool clearWorkspace = true)
        {
            _pending.Clear();
            _refusals.Clear();
            _cascadePacks.Clear();
            _relocateNpcIds.Clear();
            _latestReadTargetId = string.Empty;
            _prConfirmArmed = false;
            LastPreflightResult = null;
            Catalog = ContentStudioCatalog.Empty();
            History.Clear();
            if (clearWorkspace)
                Workspace.Clear();
            SelectedDocumentId = string.Empty;
            SelectedRepoPath = string.Empty;
            SelectedEntryId = string.Empty;
            LatchedVersion = null;
            IsRetired = false;
            BaselineDocument = null;
            ActiveDocument = null;
            ComputedDigest = string.Empty;
            ShowRawJson = false;
            RelocateSelectedNpcLive = false;
            _dropAsked = string.Empty;
            if (_wizardPanel != null) _wizardPanel.SetActive(false);
            ErrorMessage = string.Empty;
            StatusMessage = "Ready.";
            if (_windowRoot != null) _windowRoot.SetActive(false);
            if (_canvas != null) _canvas.sortingOrder = SortingOrderHiddenBehindLogin;
            LastLiveRoom = null;
            RefreshAllViews();
        }

        private void Update()
        {
            if (!Application.isPlaying) return;
            PruneExpiredPending(Time.realtimeSinceStartup);

            var hud = ResolveActiveHud();
            bool otherInputFocused = hud != null && hud.IsTextInputFocused && !HasFocusedInput;
            bool shiftHeld = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            // B-119: Shift+F8 toggles Content Studio so plain F8 stays dedicated to HUD Macro Slot 3.
            if (shiftHeld && Input.GetKeyDown(KeyCode.F8) && !otherInputFocused && !IsLoginOverlayBlocking())
            {
                ToggleStudio();
            }
            else if (IsStudioOpen && Input.GetKeyDown(KeyCode.Escape) && !HasFocusedInput)
            {
                SetStudioOpen(false);
            }
            else if (IsStudioOpen && !HasFocusedInput && !otherInputFocused)
            {
                bool mod = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
                if (mod)
                {
                    bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                    if (Input.GetKeyDown(KeyCode.S) && ActiveDocument != null)
                        RequestCheck(true);
                    else if (Input.GetKeyDown(KeyCode.Z) && !shift && CanUndoEdit)
                        UndoEdit();
                    else if (((Input.GetKeyDown(KeyCode.Z) && shift) || Input.GetKeyDown(KeyCode.Y)) && History.CanRedo)
                        RedoEdit();
                }
            }
            if (IsStudioOpen && _preview3D.IsEnabled)
            {
                _preview3D.StepTurntable(Time.unscaledDeltaTime);
            }
        }

        private bool TabHas3DPreview => ActiveTab == ContentStudioTab.Stations || ActiveTab == ContentStudioTab.Units;

        /// <summary>
        /// Turn the 3D preview on or off. Only the Stations and Units tabs have one. It goes off by itself
        /// when the studio closes, the session ends or another tab opens.
        /// </summary>
        public void Set3DPreviewEnabled(bool enabled)
        {
            enabled = enabled && IsStudioOpen && TabHas3DPreview;
            _preview3D.SetEnabled(enabled);
            Sync3DPreview();
            if (_preview3DPane == null) return;
            _preview3DBtnLabel.text = enabled ? "3D: On" : "3D: Off";
            _preview3DImage.texture = _preview3D.Texture;
            _preview3DPane.SetActive(enabled);
            // The lists make room, so that the preview covers nothing.
            SetRect(_packPane, new Vector2(0f, enabled ? 0.69f : 0.52f), new Vector2(0.28f, 1f), Vector2.zero, new Vector2(-6f, 0f));
            SetRect(_entryPane, new Vector2(0f, enabled ? 0.36f : 0f), new Vector2(0.28f, enabled ? 0.67f : 0.50f), Vector2.zero, new Vector2(-6f, 0f));
        }

        public void Toggle3DPreview()
        {
            Set3DPreviewEnabled(!_preview3D.IsEnabled);
        }

        public bool OpenToCurrentRoom()
        {
            SetStudioOpen(true);
            var target = TacSimInWorldShortcutResolver.ResolveRoomShortcut(LastLiveRoom, Catalog);
            if (target == null)
            {
                SelectTab(ContentStudioTab.Stations);
                StatusMessage = "Opened Stations tab (enter a station room for direct jump).";
                RefreshBanner();
                return false;
            }
            ActiveTab = ContentStudioTab.Stations;
            _pendingEntryFocusId = target.EntryId;
            SelectedEntryId = target.EntryId;
            if (!string.Equals(SelectedDocumentId, target.PackId, StringComparison.Ordinal))
                RequestRead(target.PackId);
            StatusMessage = $"Jumped to current room {target.Label} ({target.Subtitle}).";
            RefreshAllViews();
            return true;
        }

        public bool OpenToNearbyNpc()
        {
            SetStudioOpen(true);
            var targets = TacSimInWorldShortcutResolver.ResolveNearbyNpcShortcuts(LastLiveRoom, Catalog, 1);
            if (targets.Count == 0)
            {
                SelectTab(ContentStudioTab.Npcs);
                StatusMessage = "Opened NPCs & Cast tab (no catalog NPC detected in current room).";
                RefreshBanner();
                return false;
            }
            var target = targets[0];
            ActiveTab = ContentStudioTab.Npcs;
            _pendingEntryFocusId = target.EntryId;
            SelectedEntryId = target.EntryId;
            if (!string.Equals(SelectedDocumentId, target.PackId, StringComparison.Ordinal))
                RequestRead(target.PackId);
            StatusMessage = $"Jumped to nearby NPC {target.Label} ({target.Subtitle}).";
            RefreshAllViews();
            return true;
        }

        public bool OpenToUnit(string unitQuery)
        {
            SetStudioOpen(true);
            var target = TacSimInWorldShortcutResolver.ResolveUnitShortcut(unitQuery, Catalog);
            if (target == null)
            {
                SelectTab(ContentStudioTab.Units);
                return false;
            }
            ActiveTab = ContentStudioTab.Units;
            _pendingEntryFocusId = target.EntryId;
            SelectedEntryId = target.EntryId;
            if (!string.Equals(SelectedDocumentId, target.PackId, StringComparison.Ordinal))
                RequestRead(target.PackId);
            StatusMessage = $"Jumped to unit design {target.Label} ({target.Subtitle}).";
            RefreshAllViews();
            return true;
        }

        public StudioInworldEditContext InspectLiveWorldContext(string activeUnitQuery = null)
        {
            var stagedIds = new List<string>();
            var files = Workspace.GetAllFiles();
            for (int i = 0; i < files.Count; i++)
                stagedIds.Add(files[i].Id);
            LastInworldContext = TacSimInWorldShortcutResolver.ResolveInworldEditContext(
                LastLiveRoom,
                Catalog,
                activeUnitQuery,
                stagedIds);
            return LastInworldContext;
        }

        public bool OpenToCurrentPort()
        {
            SetStudioOpen(true);
            var ctx = InspectLiveWorldContext();
            if (ctx.PortTarget == null)
            {
                SelectTab(ContentStudioTab.Corridor);
                StatusMessage = "Opened Corridor tab (no docked port matched current station).";
                RefreshBanner();
                return false;
            }
            ActiveTab = ContentStudioTab.Corridor;
            _pendingEntryFocusId = ctx.PortTarget.EntryId;
            SelectedEntryId = ctx.PortTarget.EntryId;
            if (!string.Equals(SelectedDocumentId, ctx.PortTarget.PackId, StringComparison.Ordinal))
                RequestRead(ctx.PortTarget.PackId);
            StatusMessage = $"Jumped to docked port {ctx.PortTarget.Label} ({ctx.PortTarget.Subtitle}).";
            RefreshAllViews();
            return true;
        }

        public bool OpenToBoundUnitLook(string unitQuery)
        {
            SetStudioOpen(true);
            var ctx = InspectLiveWorldContext(unitQuery);
            if (ctx.LookTarget == null)
            {
                SelectTab(ContentStudioTab.Looks);
                StatusMessage = "Opened Looks tab (no bound pixel look found for unit).";
                RefreshBanner();
                return false;
            }
            ActiveTab = ContentStudioTab.Looks;
            _pendingEntryFocusId = ctx.LookTarget.EntryId;
            SelectedEntryId = ctx.LookTarget.EntryId;
            if (!string.Equals(SelectedDocumentId, ctx.LookTarget.PackId, StringComparison.Ordinal))
                RequestRead(ctx.LookTarget.PackId);
            StatusMessage = $"Jumped to bound unit look {ctx.LookTarget.Label} ({ctx.LookTarget.Subtitle}).";
            RefreshAllViews();
            return true;
        }

        public void OpenToWorkspace()
        {
            SetStudioOpen(true);
            SelectTab(ContentStudioTab.Workspace);
        }

        public void OpenPackInEditor(string packId)
        {
            if (string.IsNullOrWhiteSpace(packId)) return;
            var staged = Workspace.Get(packId);
            ActiveTab = Catalog.InferTabForPack(packId, staged != null ? staged.RepoPath : string.Empty);
            RequestRead(packId);
            RefreshAllViews();
        }

        public void SetActivePreserveHistorical(bool preserve)
        {
            if (string.IsNullOrWhiteSpace(SelectedDocumentId)) return;
            Workspace.SetPreserveHistorical(SelectedDocumentId, preserve);
            RefreshAllViews();
        }

        public JsonNode BuildPreflightPayload(string baseBranch = "main")
        {
            return TacSimContentPrCoordinator.BuildPreflightRequestPayload(Workspace, baseBranch);
        }

        public string BuildCombinedWorkspaceDiff()
        {
            return TacSimContentPrCoordinator.BuildCombinedUnifiedDiff(Workspace);
        }

        public void SetWorkspaceFilters(string statusFilter = "all", string query = "", bool diffChangesOnly = false, string diffSearchQuery = "")
        {
            WorkspaceStatusFilter = string.IsNullOrWhiteSpace(statusFilter) ? "all" : statusFilter.Trim().ToLowerInvariant();
            WorkspaceFilterQuery = query ?? string.Empty;
            WorkspaceDiffChangesOnly = diffChangesOnly;
            WorkspaceDiffSearchQuery = diffSearchQuery ?? string.Empty;
        }

        public List<StagedContentFile> GetFilteredWorkspaceFiles()
        {
            return TacSimContentPrCoordinator.FilterStagedFiles(Workspace.GetAllFiles(), WorkspaceFilterQuery, WorkspaceStatusFilter);
        }

        public string GetFilteredWorkspaceDiff(string packId = null)
        {
            string targetId = !string.IsNullOrWhiteSpace(packId)
                ? packId.Trim()
                : (!string.IsNullOrWhiteSpace(FocusedWorkspacePackId) ? FocusedWorkspacePackId : SelectedDocumentId);
            var staged = !string.IsNullOrEmpty(targetId) ? Workspace.Get(targetId) : null;
            if (staged == null)
            {
                var filtered = GetFilteredWorkspaceFiles();
                if (filtered.Count > 0) staged = filtered[0];
            }
            if (staged == null || staged.CurrentDoc == null) return string.Empty;
            string before = !string.IsNullOrEmpty(staged.BaselinePrettyJson)
                ? TacSimContentPrCoordinator.FormatBaselineContent(staged.RepoPath, staged.BaselinePrettyJson)
                : string.Empty;
            string after = TacSimContentPrCoordinator.FormatStagedFileContent(staged.RepoPath, staged.SignedDoc ?? staged.CurrentDoc);
            var diff = TacSimContentPrCoordinator.ComputeUnifiedDiff(before, after, staged.RepoPath);
            return TacSimContentPrCoordinator.FilterUnifiedDiffText(diff.UnifiedText, WorkspaceDiffChangesOnly, WorkspaceDiffSearchQuery);
        }

        public bool ReviewCascadeInWorkspace()
        {
            string firstCascadeId = string.Empty;
            if (_cascadePacks.Count > 0 && !string.IsNullOrEmpty(_cascadePacks[0].Id))
            {
                firstCascadeId = _cascadePacks[0].Id;
            }
            else
            {
                var staged = Workspace.GetAllFiles();
                for (int i = 0; i < staged.Count; i++)
                {
                    if (staged[i].IsCascade)
                    {
                        firstCascadeId = staged[i].Id;
                        break;
                    }
                }
            }
            if (string.IsNullOrEmpty(firstCascadeId)) return false;
            FocusedWorkspacePackId = firstCascadeId;
            WorkspaceStatusFilter = "cascade";
            SelectTab(ContentStudioTab.Workspace);
            StatusMessage = $"Reviewing cascade dependent pack {firstCascadeId} in Workspace.";
            RefreshBanner();
            return true;
        }

        public List<(string id, string repoPath, string snippet)> GetNewPackRegistrationSnippets()
        {
            return TacSimContentPrCoordinator.BuildNewPackRegistrationSummary(Workspace.GetAllFiles());
        }

        public void ClearWorkspace()
        {
            var active = !string.IsNullOrEmpty(SelectedDocumentId) ? Workspace.Get(SelectedDocumentId) : null;
            Workspace.Clear();
            InvalidateWorkspacePrState();
            if (active != null && !string.IsNullOrEmpty(active.BaselinePrettyJson))
            {
                ActiveDocument = JsonNode.Parse(active.BaselinePrettyJson);
                BaselineDocument = ActiveDocument.Clone();
            }
            ComputedDigest = string.Empty;
            _refusals.Clear();
            StatusMessage = "Cleared all staged workspace files.";
            RefreshAllViews();
        }

        private void AskRevertStagedFile()
        {
            string id = SelectedEntryId;
            if (!AskedTwice("revert", id, "Revert", "Its text goes back to the baseline, and its edits are lost.")) return;
            if (!string.Equals(SelectedDocumentId, id, StringComparison.Ordinal)) RequestRead(id);
            // Undo can bring the edits back while the file stays open.
            string also = AlsoChangedBy(() => ApplyDocumentEdit(BaselineDocument), id);
            StatusMessage = $"Reverted {SelectedRepoPath}. Undo brings the edits back until you open another file.{also}";
            RefreshBanner();
        }

        // Names the other files that change when one leaves the workspace.
        private string AlsoChangedBy(Action takeOut, string id)
        {
            var others = new List<StagedContentFile>();
            foreach (var f in Workspace.GetAllFiles())
                if (f.Id != id) others.Add(f);
            var signed = others.FindAll(f => f.IsChecked);
            takeOut();
            var left = others.FindAll(f => Workspace.Get(f.Id) == null);
            var unsigned = signed.FindAll(f => Workspace.Get(f.Id) != null && !f.IsChecked);
            string text = string.Empty;
            if (left.Count > 0)
                text += $" These only followed its new version and left too: {string.Join(", ", left.ConvertAll(f => f.RepoPath))}.";
            if (unsigned.Count > 0)
                text += $" These must be signed again: {string.Join(", ", unsigned.ConvertAll(f => f.RepoPath))}.";
            return text;
        }

        private void AskUnstageFile()
        {
            string id = SelectedEntryId;
            if (!AskedTwice("unstage", id, "Unstage", "It leaves the workspace, and its edits are lost.")) return;
            string path = Workspace.Get(id).RepoPath;
            string also = AlsoChangedBy(() => Workspace.Remove(id), id);
            InvalidateWorkspacePrState();
            if (string.Equals(SelectedDocumentId, id, StringComparison.Ordinal))
            {
                SelectedDocumentId = string.Empty;
                SelectedRepoPath = string.Empty;
                LatchedVersion = null;
                IsRetired = false;
                BaselineDocument = null;
                ActiveDocument = null;
                ComputedDigest = string.Empty;
                _refusals.Clear();
                _cascadePacks.Clear();
                History.Clear();
            }
            ErrorMessage = string.Empty;
            StatusMessage = $"Unstaged {path}.{also}";
            RefreshAllViews();
        }

        // Whether this press confirms the last one. An edit of the file, or another file, asks anew.
        private bool AskedTwice(string act, string id, string label, string loss)
        {
            var staged = Workspace.Get(id);
            if (staged == null) return false;
            string ask = $"{act}|{id}|{Workspace.RevisionOf(id)}";
            bool confirmed = string.Equals(_dropAsked, ask, StringComparison.Ordinal);
            _dropAsked = confirmed ? string.Empty : ask;
            if (confirmed) return true;
            ErrorMessage = string.Empty;
            StatusMessage = $"{label} {staged.RepoPath}? {loss} Press {label} again to confirm.";
            RefreshBanner();
            RefreshWorkspaceFileButtons();
            return false;
        }

        private void RefreshWorkspaceFileButtons()
        {
            if (_revertBtn == null) return;
            bool here = ActiveTab == ContentStudioTab.Workspace;
            _assistBriefInput.gameObject.SetActive(!here);
            _assistBtn.gameObject.SetActive(!here);
            _revertBtn.gameObject.SetActive(here);
            _unstageBtn.gameObject.SetActive(here);
            _checkAllBtn.gameObject.SetActive(here);
            _checkAllBtn.interactable = Workspace.Count > 0;
            var staged = here ? Workspace.Get(SelectedEntryId) : null;
            string file = staged != null ? $"|{staged.Id}|{Workspace.RevisionOf(staged.Id)}" : string.Empty;
            if (staged == null || !_dropAsked.EndsWith(file, StringComparison.Ordinal)) _dropAsked = string.Empty;
            // A new file has no baseline to go back to.
            _revertBtn.interactable = staged != null && TryParseBaselineObject(staged.BaselinePrettyJson) != null;
            _unstageBtn.interactable = staged != null;
            _revertBtnLabel.text = _dropAsked == "revert" + file ? "Revert: sure?" : "Revert File";
            _unstageBtnLabel.text = _dropAsked == "unstage" + file ? "Unstage: sure?" : "Unstage File";
        }

        private bool HasExistingPackOrPath(string id, string repoPath)
        {
            string normPath = TacSimContentPrCoordinator.FullRepoPath(repoPath ?? string.Empty);
            if (Catalog != null && Catalog.Packs != null)
            {
                for (int i = 0; i < Catalog.Packs.Count; i++)
                {
                    var pk = Catalog.Packs[i];
                    if (string.Equals(pk.Id, id, StringComparison.Ordinal) ||
                        string.Equals(TacSimContentPrCoordinator.FullRepoPath(pk.RepoPath), normPath, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }
            var staged = Workspace.GetAllFiles();
            for (int i = 0; i < staged.Count; i++)
            {
                var f = staged[i];
                if (string.Equals(f.Id, id, StringComparison.Ordinal) ||
                    string.Equals(TacSimContentPrCoordinator.FullRepoPath(f.RepoPath), normPath, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private void InvalidateWorkspacePrState()
        {
            LastPreflightResult = null;
            _prConfirmArmed = false;
            _driftedFiles.Clear();
        }

        public bool ApplyWizardResult(WizardResult result, bool allowPatchExisting = false)
        {
            return ApplyWizardResult(result, allowPatchExisting, null);
        }

        // What an edit of a pack that a tool changes starts from: the staged baseline, that of the open
        // document, or the one that was read for the tool.
        private JsonNode BaselineForTool(string packId, Dictionary<string, LoadedPack> loaded, out int? latched)
        {
            var staged = Workspace.Get(packId);
            if (staged != null)
            {
                latched = staged.LatchedVersion;
                return TryParseBaselineObject(staged.BaselinePrettyJson);
            }
            if (string.Equals(SelectedDocumentId, packId, StringComparison.Ordinal))
            {
                latched = LatchedVersion;
                return BaselineDocument;
            }
            LoadedPack read = null;
            loaded?.TryGetValue(packId, out read);
            latched = read?.LatchedVersion;
            return read?.Baseline;
        }

        private bool ApplyWizardResult(WizardResult result, bool allowPatchExisting, Dictionary<string, LoadedPack> loaded)
        {
            if (result == null || result.Primary == null || result.Primary.Doc == null) return false;
            if (!allowPatchExisting)
            {
                // B-68: refuse overwriting an existing catalog pack or staged workspace file.
                if (HasExistingPackOrPath(result.Primary.Id, result.Primary.RepoPath))
                {
                    ErrorMessage = $"Refused: \"{result.Primary.Id}\" ({TacSimContentPrCoordinator.FullRepoPath(result.Primary.RepoPath)}) already exists in catalog or workspace. Choose a unique slug.";
                    RefreshBanner();
                    return false;
                }
                for (int i = 0; i < result.Companions.Count; i++)
                {
                    var c = result.Companions[i];
                    if (c != null && HasExistingPackOrPath(c.Id, c.RepoPath))
                    {
                        ErrorMessage = $"Refused: \"{c.Id}\" ({TacSimContentPrCoordinator.FullRepoPath(c.RepoPath)}) already exists in catalog or workspace. Choose a unique slug.";
                        RefreshBanner();
                        return false;
                    }
                }
            }
            JsonNode primaryBase = BaselineForTool(result.Primary.Id, loaded, out int? primaryLatch);
            Workspace.StageEdit(
                result.Primary.Id,
                result.Primary.RepoPath,
                primaryBase,
                result.Primary.Doc,
                primaryLatch);
            for (int i = 0; i < result.Companions.Count; i++)
            {
                var c = result.Companions[i];
                if (c != null && c.Doc != null)
                {
                    JsonNode compBase = BaselineForTool(c.Id, loaded, out int? compLatch);
                    Workspace.StageEdit(
                        c.Id,
                        c.RepoPath,
                        compBase,
                        c.Doc,
                        compLatch);
                }
            }
            InvalidateWorkspacePrState();
            ActiveTab = result.Primary.Tab;
            SelectedDocumentId = result.Primary.Id;
            SelectedRepoPath = result.Primary.RepoPath;
            LatchedVersion = primaryLatch;
            IsRetired = false;
            BaselineDocument = primaryBase != null ? primaryBase.Clone() : null;
            ActiveDocument = result.Primary.Doc.Clone();
            SelectedEntryId = string.Empty;
            History.Clear();
            ErrorMessage = string.Empty;
            StatusMessage = result.Summary;
            if (_wizardPanel != null) _wizardPanel.SetActive(false);
            RefreshAllViews();
            return true;
        }

        public void CreateNewStationFromWizard(string slug = "vesta_outpost", string name = "Vesta Outpost", string archetype = "orbital_hub", int decks = 2, bool includeRegionPack = true)
        {
            ApplyWizardResult(TacSimContentWizardModel.BuildNewStationDraft(slug, name, archetype, decks, true, includeRegionPack));
        }

        public void CreateNewUnitFromWizard(string slug = "clipper_mk1", string label = "Clipper Fast Hauler", string archetype = "corvette")
        {
            ApplyWizardResult(TacSimContentWizardModel.BuildNewUnitDraft(slug, label, archetype));
        }

        public void CreateNewComponentFromWizard(string slug = "rail_75", string label = "75 mm railgun", string archetype = "weapon")
        {
            ApplyWizardResult(TacSimContentWizardModel.BuildNewComponentDraft(slug, label, archetype));
        }

        public void CreateNewCorridorFromWizard(
            string slug = "vesta_ceres_spur",
            string label = "Vesta-Ceres Trade Spur",
            string archetype = "belt_trade_spur",
            string originName = null,
            string terminusName = null,
            bool includeMiningSite = true)
        {
            ApplyWizardResult(TacSimContentWizardModel.BuildNewCorridorDraft(
                slug,
                label,
                archetype,
                originName,
                terminusName,
                includeMiningSite));
        }

        public void CreateNewQuestPackFromWizard(
            string slug = "freeport_dispatch",
            string label = "Freeport Dispatch",
            string archetype = "station_onboarding",
            string stationPackId = null,
            string roomEntry = null,
            string giverNpc = null,
            string giverNpcPack = null,
            string destination = null)
        {
            ApplyWizardResult(TacSimContentWizardModel.BuildNewQuestPackDraft(
                slug,
                label,
                archetype,
                stationPackId,
                roomEntry,
                giverNpc,
                giverNpcPack,
                destination));
        }

        public void CreateNewArenaFromWizard(
            string slug = "dust_basin",
            string label = "Dust Basin",
            string archetype = "crossroads_skirmish",
            string unitId = null,
            int? holdSeconds = null)
        {
            ApplyWizardResult(TacSimContentWizardModel.BuildNewArenaDraft(
                slug,
                label,
                archetype,
                unitId,
                holdSeconds));
        }

        public void CreateNewEncounterFromWizard(
            string slug = "belt_raiders",
            string label = "Belt Raiders",
            string archetype = "frontier_skirmish",
            string sitePortId = null,
            string carrierUnit = null,
            string primaryHullUnit = null,
            string heavyHullUnit = null)
        {
            ApplyWizardResult(TacSimContentWizardModel.BuildNewEncounterDraft(
                slug,
                label,
                archetype,
                sitePortId,
                carrierUnit,
                primaryHullUnit,
                heavyHullUnit));
        }

        public void CreateNewCastPackFromWizard(
            string slug = "vesta_hub",
            string label = "Vesta Hub",
            string archetype = "station_operations",
            string stationPackId = null,
            string primaryRoom = null,
            string secondaryRoom = null)
        {
            ApplyWizardResult(TacSimContentWizardModel.BuildNewCastPackDraft(
                slug,
                label,
                archetype,
                stationPackId,
                primaryRoom,
                secondaryRoom));
        }

        public void CreateNewRegionBiomeFromWizard(
            string slug = "vesta_basin",
            string label = "Vesta Basin",
            string archetype = "regolith_crater_basin",
            string body = null,
            int? groundResolutionCm = null)
        {
            ApplyWizardResult(TacSimContentWizardModel.BuildNewRegionBiomeDraft(
                slug,
                label,
                archetype,
                body,
                groundResolutionCm));
        }

        public void CreateNewMindDoctrineFromWizard(
            string slug = "iron_picket",
            string label = "Iron Picket",
            string archetype = "skirmish_picket",
            string publisher = "house")
        {
            ApplyWizardResult(TacSimContentWizardModel.BuildNewMindDoctrineDraft(
                slug,
                label,
                archetype,
                publisher));
        }

        public void CreateNewLookFromWizard(
            string slug = "vanguard_tank",
            string label = "Vanguard Tank",
            string unitId = null,
            string shortCode = null,
            IReadOnlyList<string> sections = null,
            IReadOnlyList<string> weaponSlots = null,
            string spriteKind = "vehicle",
            bool includeStarterSprites = true)
        {
            ApplyWizardResult(TacSimContentWizardModel.BuildNewLookDraft(
                slug,
                label,
                unitId,
                shortCode,
                sections,
                weaponSlots,
                spriteKind,
                includeStarterSprites));
        }

        /// <summary>
        /// Stage a storefront on the station, its cast and the lane pack. Packs that are neither staged
        /// nor open are read from the server first: then this returns false, and the bundle is staged
        /// when the last answer is in.
        /// </summary>
        public bool CreateStorefrontBundleFromWizard(
            string stationSlug,
            string portId,
            string roomId,
            string vendorSlug,
            string orgName,
            string clerkName,
            int capitalMajor,
            string faction,
            IReadOnlyList<StorefrontGoodSpec> goods)
        {
            return CreateStorefrontBundle(stationSlug, portId, roomId, vendorSlug, orgName, clerkName, capitalMajor, faction, goods, 0, null);
        }

        private bool CreateStorefrontBundle(
            string stationSlug,
            string portId,
            string roomId,
            string vendorSlug,
            string orgName,
            string clerkName,
            int capitalMajor,
            string faction,
            IReadOnlyList<StorefrontGoodSpec> goods,
            int formNo,
            Dictionary<string, LoadedPack> loaded)
        {
            if (formNo > 0 && loaded != null && (!_wizardPanel.activeSelf || formNo != _wizardFormNo))
            {
                StatusMessage = "The storefront was not staged, because its form was closed first.";
                RefreshBanner();
                return false;
            }
            // Two at once would both patch the lane, and could add the same vendor twice.
            if (loaded == null && IsSideLoading())
            {
                ErrorMessage = "The packs of the last storefront bundle are still being read. Try again when it is staged.";
                RefreshBanner();
                return false;
            }
            var validation = TacSimStorefrontBundleModel.Validate(
                stationSlug,
                roomId,
                vendorSlug,
                orgName,
                clerkName,
                capitalMajor,
                goods);
            if (!validation.Ok)
            {
                ErrorMessage = string.Join("; ", validation.Errors);
                RefreshBanner();
                return false;
            }

            string st = TacSimContentWizardModel.SanitizeSlug(stationSlug, "ceres_freeport");
            string stationPackId = "neighborhood." + st;
            string castPackId = "tacsim.cast." + st;
            const string lanePackId = "tacsim.lane.ceres_phobos";

            JsonNode existingStation = ResolveExistingDocForBundle(stationPackId, loaded);
            JsonNode existingCast = ResolveExistingDocForBundle(castPackId, loaded);
            JsonNode existingLane = ResolveExistingDocForBundle(lanePackId, loaded);

            // B-68, B-050: only the server can say that a pack does not exist, so that a new one may be
            // started. The catalog lists none that was published live and never merged.
            // This runs again after the reads: a pack that was open or staged before them may not be now.
            bool mustRead(string packId, JsonNode doc) => doc == null && (loaded == null || !loaded.ContainsKey(packId));
            var unread = new List<string>();
            if (mustRead(stationPackId, existingStation)) unread.Add(stationPackId);
            if (mustRead(castPackId, existingCast)) unread.Add(castPackId);
            if (mustRead(lanePackId, existingLane)) unread.Add(lanePackId);
            if (unread.Count > 0)
            {
                LoadPacks("The storefront bundle", unread, loaded, packs => CreateStorefrontBundle(
                    stationSlug, portId, roomId, vendorSlug, orgName, clerkName, capitalMajor, faction, goods, formNo, packs));
                return false;
            }
            // The form makes a new shop. Another caller may run it again over its own.
            string taken = formNo > 0
                ? TacSimStorefrontBundleModel.TakenBy(stationSlug, vendorSlug, existingStation, existingCast, existingLane)
                : string.Empty;
            if (taken.Length > 0)
            {
                ErrorMessage = $"Refused: {taken} already exists. Choose a unique slug.";
                RefreshBanner();
                return false;
            }

            return ApplyWizardResult(TacSimStorefrontBundleModel.BuildBundle(
                stationSlug,
                portId,
                roomId,
                vendorSlug,
                orgName,
                clerkName,
                capitalMajor,
                faction,
                goods,
                existingStation,
                existingCast,
                existingLane), true, loaded);
        }

        private bool IsSideLoading()
        {
            PruneExpiredPending(Time.realtimeSinceStartup);
            foreach (var waiting in _pending.Values)
                if (waiting.Side != null && !waiting.Side.Failed) return true;
            return false;
        }

        // Read packs that a tool needs without opening them, then go on with `then`, which also gets
        // those read before. If one cannot be read, the author is told and nothing is changed.
        private void LoadPacks(string purpose, List<string> packIds, Dictionary<string, LoadedPack> before, Action<Dictionary<string, LoadedPack>> then)
        {
            PruneExpiredPending(Time.realtimeSinceStartup);
            var load = new SideLoad
            {
                Purpose = purpose,
                Waiting = packIds.Count * 2,
                Packs = before ?? new Dictionary<string, LoadedPack>(StringComparer.Ordinal),
                Then = then,
            };
            ErrorMessage = string.Empty;
            StatusMessage = $"{purpose} reads {string.Join(", ", packIds)} first...";
            for (int i = 0; i < packIds.Count && !load.Failed; i++)
            {
                load.Packs[packIds[i]] = new LoadedPack();
                SendSideRead(load, PendingOp.Read, packIds[i], packIds[i]);
                SendSideRead(load, PendingOp.ReadRepository, packIds[i], RepositoryIdPrefix + packIds[i]);
            }
            RefreshBanner();
        }

        private void SendSideRead(SideLoad load, PendingOp op, string packId, string documentId)
        {
            var req = new PendingStudioRequest
            {
                Op = op,
                TargetId = packId,
                SentAtRealtime = Time.realtimeSinceStartup,
                Side = load,
            };
            ulong id = _ws != null && _ws.CanEnqueueOutbound
                ? _ws.SendContentStudioInvoke(MushProtocol.BuildContentStudioReadRequest(documentId))
                : 0;
            if (id != 0) _pending[id] = req;
            else TakeSideRead(req, null, "not connected to the server");
        }

        private void TakeSideRead(PendingStudioRequest req, JsonNode result, string failure = "")
        {
            var load = req.Side;
            if (load.Failed) return;
            string status = result != null ? result.Str("status", string.Empty) : string.Empty;
            bool absent = status == "error" && result.Str("code", string.Empty) == "not_found";
            if (status != "document" && !absent)
            {
                load.Failed = true;
                string reason = result != null ? result.Str("message", "no document in the answer") : failure;
                ErrorMessage = $"{load.Purpose} was not staged: {req.TargetId} could not be read ({reason}).";
                StatusMessage = string.Empty;
                return;
            }
            if (!absent)
            {
                var pack = load.Packs[req.TargetId];
                if (req.Op == PendingOp.ReadRepository)
                {
                    pack.Baseline = result["content"].Clone();
                }
                else
                {
                    pack.Doc = result["content"].Clone();
                    pack.Baseline = pack.Baseline ?? pack.Doc;
                    pack.LatchedVersion = LatchedVersionIn(result);
                }
            }
            if (--load.Waiting == 0) load.Then(load.Packs);
        }

        // Read the server's gun, ammunition and space mount packs one after another without opening them, so
        // that the gun tools use the server's figures. The packs read before stay in use until the last one
        // is in.
        private void ReadGunPacks(ContentStudioCatalog catalog, int from, List<JsonNode> docs)
        {
            void Finish(bool failed)
            {
                catalog.GunPacks.Clear();
                catalog.GunPacks.AddRange(docs);
                catalog.GunPacksUnread = failed;
                catalog.GunPacksFailed = failed;
                if (UsesGunPacks(ActiveTab)) RefreshAllViews(keepTypedText: true);
            }

            int at = catalog.Packs.FindIndex(from, p =>
                p.RepoPath.StartsWith("weapons/", StringComparison.Ordinal) ||
                p.RepoPath.StartsWith("ammunition/", StringComparison.Ordinal) ||
                p.RepoPath == "space/mounts.json");
            if (at < 0)
            {
                Finish(false);
                return;
            }
            ulong id = _ws != null && _ws.CanEnqueueOutbound
                ? _ws.SendContentStudioInvoke(MushProtocol.BuildContentStudioReadRequest(catalog.Packs[at].Id))
                : 0;
            if (id == 0)
            {
                Finish(true);
                return;
            }
            _pending[id] = new PendingStudioRequest
            {
                Op = PendingOp.Read,
                TargetId = catalog.Packs[at].Id,
                SentAtRealtime = Time.realtimeSinceStartup,
                GunPackRead = answer =>
                {
                    if (!ReferenceEquals(catalog, Catalog)) return;
                    if (answer == null || !answer.IsObject || answer.Str("status", string.Empty) != "document")
                    {
                        Finish(true);
                        return;
                    }
                    docs.Add(answer["content"].Clone());
                    ReadGunPacks(catalog, at + 1, docs);
                },
            };
        }

        private static bool UsesGunPacks(ContentStudioTab tab) =>
            tab == ContentStudioTab.Units || tab == ContentStudioTab.Components || tab == ContentStudioTab.Workspace;

        // The packs that the gun tools judge by: the server's, then the staged ones, then the open one.
        private GunCatalog GunsForViews()
        {
            var docs = new List<JsonNode>();
            foreach (var file in Workspace.GetAllFiles()) docs.Add(file.CurrentDoc);
            docs.Add(ActiveDocument);
            return TacSimGunCatalogModel.ForStudio(Catalog, docs);
        }

        // The doctrine texts that a picket's pins can be compared with.
        private Dictionary<string, string> StagedDoctrineSources()
        {
            var docs = new List<JsonNode>();
            foreach (var file in Workspace.GetAllFiles()) docs.Add(file.CurrentDoc);
            return TacSimEncounterStudioModel.DoctrineSourcesOf(docs);
        }

        private static int? LatchedVersionIn(JsonNode result)
        {
            return result.ContainsKey("latched_version") && !result["latched_version"].IsNull
                ? (int?)result.Int("latched_version", 1)
                : null;
        }

        private JsonNode ResolveExistingDocForBundle(string packId, Dictionary<string, LoadedPack> loaded)
        {
            var staged = Workspace.Get(packId);
            if (staged != null && staged.CurrentDoc != null) return staged.CurrentDoc;
            if (string.Equals(SelectedDocumentId, packId, StringComparison.Ordinal) && ActiveDocument != null)
                return ActiveDocument;
            return loaded != null && loaded.TryGetValue(packId, out LoadedPack read) ? read.Doc : null;
        }

        public StudioCloneVerificationReport LastCloneVerification { get; private set; }

        public StudioCloneVerificationReport PreviewActiveCloneVerification(
            string newSlug,
            string newLabel = "",
            bool autoHeal = true)
        {
            if (ActiveDocument == null || string.IsNullOrWhiteSpace(newSlug)) return null;
            var staged = Workspace != null ? Workspace.GetAllFiles() : null;
            if (autoHeal)
            {
                LastCloneVerification = TacSimPackClonerModel.CloneAndHealDocumentWithNewSlug(
                    ActiveDocument, SelectedDocumentId, SelectedRepoPath, newSlug, newLabel, Catalog, staged).AfterVerification;
            }
            else
            {
                var raw = TacSimPackClonerModel.CloneDocumentWithNewSlug(
                    ActiveDocument, SelectedDocumentId, SelectedRepoPath, newSlug, newLabel);
                LastCloneVerification = TacSimPackClonerModel.VerifyClonedPack(
                    ActiveDocument, SelectedDocumentId, SelectedRepoPath, raw, Catalog, staged);
            }
            return LastCloneVerification;
        }

        public bool CloneActiveDocument(string newSlug, string newLabel = "")
        {
            if (ActiveDocument == null || string.IsNullOrWhiteSpace(newSlug)) return false;
            var res = TacSimPackClonerModel.CloneDocumentWithNewSlug(
                ActiveDocument,
                SelectedDocumentId,
                SelectedRepoPath,
                newSlug,
                newLabel);
            return ApplyWizardResult(res, allowPatchExisting: false);
        }

        public StudioVerifiedCloneResult CloneAndHealActiveDocument(string newSlug, string newLabel = "")
        {
            if (ActiveDocument == null || string.IsNullOrWhiteSpace(newSlug)) return null;
            var staged = Workspace != null ? Workspace.GetAllFiles() : null;
            var verified = TacSimPackClonerModel.CloneAndHealDocumentWithNewSlug(
                ActiveDocument,
                SelectedDocumentId,
                SelectedRepoPath,
                newSlug,
                newLabel,
                Catalog,
                staged);
            LastCloneVerification = verified.AfterVerification;
            if (!verified.AfterVerification.PackIdCollision)
            {
                ApplyWizardResult(verified.Result, allowPatchExisting: false);
            }
            return verified;
        }

        public StudioVariantFamilyBatchResult LastVariantFamilyBatch { get; private set; }

        public StudioVariantFamilyBatchResult CloneVariantFamilyFromActiveDocument(string rawCsvSpecs)
        {
            return CloneVariantFamilyFromActiveDocument(TacSimPackClonerModel.ParseVariantFamilySpecs(rawCsvSpecs));
        }

        public StudioVariantFamilyBatchResult CloneVariantFamilyFromActiveDocument(
            IReadOnlyList<StudioVariantCloneSpec> specs)
        {
            if (ActiveDocument == null || specs == null || specs.Count == 0) return null;
            var staged = Workspace != null ? Workspace.GetAllFiles() : null;
            var batch = TacSimPackClonerModel.CloneVariantFamilyBatch(
                ActiveDocument,
                SelectedDocumentId,
                SelectedRepoPath,
                specs,
                Catalog,
                staged);
            LastVariantFamilyBatch = batch;
            if (batch.CombinedWizardResult != null)
            {
                ApplyWizardResult(batch.CombinedWizardResult, allowPatchExisting: false);
            }
            return batch;
        }

        public string BuildWorkspacePrMarkdownSummary()
        {
            return TacSimSemanticDiffModel.BuildPrMarkdownSummary(Workspace.GetAllFiles());
        }

        public TacSimSemanticDiffModel.StudioWorkspaceBreakingChangeReport LastBreakingChangeReport { get; private set; }
        public PrPayloadVerificationReport LastPrPayloadReport { get; private set; }

        public PrPayloadVerificationReport RunPrPayloadVerification()
        {
            var staged = Workspace.GetAllFiles();
            var entries = new List<PrPayloadFileEntry>();
            for (int i = 0; i < staged.Count; i++)
            {
                var f = staged[i];
                var effectiveDoc = f.SignedDoc ?? f.CurrentDoc;
                if (effectiveDoc == null) continue;
                entries.Add(new PrPayloadFileEntry
                {
                    Path = TacSimContentPrCoordinator.FullRepoPath(f.RepoPath),
                    Content = TacSimContentPrCoordinator.FormatStagedFileContent(f.RepoPath, effectiveDoc),
                });
                if (f.PreserveHistorical && f.LatchedVersion.HasValue && !string.IsNullOrEmpty(f.BaselinePrettyJson))
                {
                    string snapPath = TacSimContentPrCoordinator.HistoricalSnapshotPath(f.RepoPath, f.HistoricalVersion);
                    entries.Add(new PrPayloadFileEntry
                    {
                        Path = TacSimContentPrCoordinator.FullRepoPath(snapPath),
                        Content = TacSimContentPrCoordinator.FormatBaselineContent(f.RepoPath, f.BaselinePrettyJson),
                    });
                }
            }
            LastPrPayloadReport = TacSimContentPrCoordinator.VerifyPrFilePayloads(entries);
            return LastPrPayloadReport;
        }

        public TacSimSemanticDiffModel.StudioWorkspaceBreakingChangeReport RunWorkspaceBreakingChangeAudit()
        {
            LastBreakingChangeReport = TacSimSemanticDiffModel.ClassifyWorkspaceBreakingChanges(Workspace.GetAllFiles());
            return LastBreakingChangeReport;
        }

        public string ExportWorkspaceMigrationMarkdown()
        {
            var rep = RunWorkspaceBreakingChangeAudit();
            return TacSimSemanticDiffModel.FormatWorkspaceMigrationMarkdown(rep);
        }

        public TacSimIntegrityAuditModel.StudioLiveWorldDriftSyncPlan LastDriftSyncPlan { get; private set; }

        public TacSimIntegrityAuditModel.StudioLiveWorldDriftSyncPlan RunLiveDriftSyncPlan()
        {
            var audit = TacSimIntegrityAuditModel.EvaluateProjectAudit(Catalog, Workspace);
            LastDriftSyncPlan = TacSimIntegrityAuditModel.PlanLiveWorldDriftSync(audit, Workspace.GetAllFiles());
            return LastDriftSyncPlan;
        }

        public TacSimIntegrityAuditModel.StudioLiveWorldDriftReconcileResult TriggerReconcileStagedDrift()
        {
            var audit = TacSimIntegrityAuditModel.EvaluateProjectAudit(Catalog, Workspace);
            var res = TacSimIntegrityAuditModel.ReconcileStagedDriftVersions(audit, Workspace.GetAllFiles());
            LastDriftSyncPlan = res.AfterPlan;
            for (int i = 0; i < res.Updates.Count; i++)
            {
                var u = res.Updates[i];
                var existing = Workspace.Get(u.Id);
                if (existing != null)
                {
                    existing.CurrentDoc = u.NextDoc;
                    existing.SignedDoc = null;
                    existing.IsChecked = false;
                    existing.PreserveHistorical = u.PreserveHistorical;
                }
            }
            if (res.ReconciledCount > 0)
                StatusMessage = $"Reconciled {res.ReconciledCount} drifted staged pack(s) -> {res.AfterPlan.Summary}";
            return res;
        }

        public List<StudioGlobalSearchHit> SearchCatalog(string query, string kindFilter = "all", int limit = 40)
        {
            return TacSimGlobalSearchModel.SearchCatalog(Catalog, query, kindFilter, limit);
        }

        public Dictionary<string, int> CountCatalogSearchHits(string query)
        {
            return TacSimGlobalSearchModel.CountCatalogHitsByKind(Catalog, query);
        }

        public bool JumpToSearchHit(StudioGlobalSearchHit hit)
        {
            if (hit == null || string.IsNullOrEmpty(hit.PackId)) return false;
            SetStudioOpen(true);
            ActiveTab = hit.Tab;
            bool focusEntry = hit.Kind == "room"
                || hit.Kind == "item"
                || hit.Kind == "npc"
                || hit.Kind == "lore"
                || hit.Kind == "port"
                || hit.Kind == "good"
                || hit.Kind == "cluster";
            if (focusEntry && !string.IsNullOrEmpty(hit.EntityId))
            {
                _pendingEntryFocusId = hit.EntityId;
                SelectedEntryId = hit.EntityId;
            }
            if (!string.Equals(SelectedDocumentId, hit.PackId, StringComparison.Ordinal))
                RequestRead(hit.PackId);
            StatusMessage = $"Opened {hit.Title} ({hit.PackId}) from Global Search.";
            RefreshAllViews();
            return true;
        }

        public StudioEntityReferenceReport InspectEntityImpact(string entityId)
        {
            return TacSimGlobalSearchModel.FindEntityReferences(entityId, Catalog);
        }

        public StudioCatalogOrphanReport LastOrphanAudit { get; private set; }
        public StudioWorkspaceRefactorPreview LastRefactorPreview { get; private set; }

        public StudioWorkspaceRefactorPreview PreviewWorkspaceFindReplace(StudioWorkspaceRefactorSpec spec)
        {
            var staged = Workspace != null ? Workspace.GetAllFiles() : new List<StagedContentFile>();
            LastRefactorPreview = TacSimGlobalSearchModel.PreviewWorkspaceFindReplace(staged, spec, Catalog);
            return LastRefactorPreview;
        }

        public StudioWorkspaceRefactorPreview ApplyWorkspaceFindReplace(StudioWorkspaceRefactorSpec spec)
        {
            var preview = PreviewWorkspaceFindReplace(spec);
            if (preview.TotalReplacements == 0 || Workspace == null) return preview;
            if (preview.SafetyVerdict == "blocked")
            {
                ErrorMessage = $"Blocked: {string.Join("; ", TacSimGlobalSearchModel.RefactorBlockedReasons(preview))}.";
                RefreshBanner();
                return preview;
            }
            StageBatch(() => StageUpdatedDocs(preview.UpdatedDocs));
            ErrorMessage = string.Empty;
            StatusMessage = preview.Summary;
            RefreshAllViews();
            return preview;
        }

        /// <summary>One batch edit, with the text of each pack before and after it.</summary>
        private sealed class BatchStep
        {
            public readonly Dictionary<string, string> Before = new Dictionary<string, string>(StringComparer.Ordinal);
            public readonly Dictionary<string, string> After = new Dictionary<string, string>(StringComparer.Ordinal);
        }

        private readonly List<BatchStep> _batchSteps = new List<BatchStep>();

        public bool CanUndoEdit
        {
            get
            {
                var step = NextBatch();
                return History.CanUndo || (step != null && ChangedSinceBatch(step).Count == 0);
            }
        }

        /// <summary>Run an edit of many staged packs so that one Undo takes all of it back.</summary>
        private void StageBatch(Action stage)
        {
            var before = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var f in Workspace.GetAllFiles())
                if (f.CurrentDoc != null) before[f.Id] = f.CurrentDoc.ToJson();
            stage();
            var step = new BatchStep();
            foreach (var f in Workspace.GetAllFiles())
            {
                if (f.CurrentDoc == null || !before.TryGetValue(f.Id, out string was)) continue;
                string now = f.CurrentDoc.ToJson();
                if (now == was) continue;
                step.Before[f.Id] = was;
                step.After[f.Id] = now;
            }
            if (step.After.Count == 0) return;
            _batchSteps.Add(step);
            // The open document gets a step also when the batch did not touch it: Undo goes back in order.
            History.Record(ActiveDocument, batch: true);
            if (step.After.ContainsKey(SelectedDocumentId ?? string.Empty))
            {
                ActiveDocument = Workspace.Get(SelectedDocumentId).CurrentDoc.Clone();
                ComputedDigest = string.Empty;
            }
            InvalidateWorkspacePrState();
        }

        private void StageUpdatedDocs(IReadOnlyList<TacSimPrReadinessModel.StudioWorkspaceDocUpdate> updates)
        {
            foreach (var u in updates)
            {
                var existing = Workspace.Get(u.Id);
                if (existing != null)
                    Workspace.StageEdit(u.Id, existing.RepoPath, TryParseBaselineObject(existing.BaselinePrettyJson), u.NextDoc, existing.LatchedVersion);
            }
        }

        /// <summary>The last batch edit, unless the open document has newer edits: Undo takes those back first.</summary>
        private BatchStep NextBatch()
        {
            if (_batchSteps.Count == 0 || (History.CanUndo && !History.AtBatch)) return null;
            return _batchSteps[_batchSteps.Count - 1];
        }

        /// <summary>The packs of a batch edit that something other than a check has changed since.</summary>
        private List<string> ChangedSinceBatch(BatchStep step)
        {
            var changed = new List<string>();
            foreach (var kv in step.After)
            {
                var now = Workspace.Get(kv.Key)?.CurrentDoc;
                if (now == null ||
                    ContentWorkspaceChangeSet.TextApartFromSigning(now) !=
                    ContentWorkspaceChangeSet.TextApartFromSigning(JsonNode.Parse(kv.Value)))
                    changed.Add(kv.Key);
            }
            return changed;
        }

        /// <summary>Forget the last batch edit together with its step in the history.</summary>
        private void DropBatchStep()
        {
            _batchSteps.RemoveAt(_batchSteps.Count - 1);
            if (!History.AtBatch) return;
            History.Undo(ActiveDocument);
            History.DropRedo();
        }

        /// <summary>Take a batch edit back in all of its packs: half of a rename would break the references.</summary>
        private void UndoBatch(BatchStep step)
        {
            DropBatchStep();
            foreach (var kv in step.Before)
            {
                var existing = Workspace.Get(kv.Key);
                var before = JsonNode.Parse(kv.Value);
                Workspace.StageEdit(kv.Key, existing.RepoPath, TryParseBaselineObject(existing.BaselinePrettyJson), before, existing.LatchedVersion);
                if (!string.Equals(SelectedDocumentId, kv.Key, StringComparison.Ordinal)) continue;
                History.DropRedo();
                ActiveDocument = before.Clone();
                ComputedDigest = string.Empty;
            }
            InvalidateWorkspacePrState();
            ErrorMessage = string.Empty;
            StatusMessage = $"Took back the batch edit in {step.Before.Count} pack(s).";
            RefreshAllViews();
        }

        public StudioCatalogOrphanReport RunCatalogOrphanAudit()
        {
            LastOrphanAudit = TacSimGlobalSearchModel.AuditCatalogOrphans(Catalog);
            return LastOrphanAudit;
        }

        public bool JumpToOrphanItem(StudioCatalogOrphanItem item)
        {
            if (item == null || string.IsNullOrEmpty(item.PackId)) return false;
            SetStudioOpen(true);
            ActiveTab = item.Tab;
            if (!string.Equals(SelectedDocumentId, item.PackId, StringComparison.Ordinal))
                RequestRead(item.PackId);
            StatusMessage = $"Opened orphan {item.Title} ({item.PackId}) from Orphan Auditor.";
            RefreshAllViews();
            return true;
        }

        public string ExportWorkspaceSnapshot()
        {
            return Workspace.ExportSnapshotJson();
        }

        public StudioBatchMacroPreview PreviewBatchRebalanceMacro(StudioBatchMacroSpec spec)
        {
            return TacSimBatchRebalanceModel.PreviewBatchMacro(Workspace.GetAllFiles(), spec);
        }

        public TacSimBatchRebalanceModel.StudioBatchSafetyGuardReport EvaluateBatchMacroSafety(StudioBatchMacroSpec spec)
        {
            var preview = TacSimBatchRebalanceModel.PreviewBatchMacro(Workspace.GetAllFiles(), spec);
            return TacSimBatchRebalanceModel.EvaluateBatchSafetyGuard(Workspace.GetAllFiles(), preview.AffectedFiles, Catalog);
        }

        public TacSimBatchRebalanceModel.StudioBatchApplyWithHealResult TriggerApplyBatchMacroWithAutoHeal(StudioBatchMacroSpec spec)
        {
            var files = Workspace.GetAllFiles();
            var preview = TacSimBatchRebalanceModel.PreviewBatchMacro(files, spec);
            var res = TacSimBatchRebalanceModel.ApplyBatchWithRegressionHeal(files, preview.AffectedFiles, Catalog);
            if (res.FinalUpdates.Count > 0)
            {
                StageBatch(() =>
                {
                    foreach (var u in res.FinalUpdates)
                    {
                        var existing = Workspace.Get(u.Id);
                        Workspace.StageEdit(u.Id, u.RepoPath, TryParseBaselineObject(existing?.BaselinePrettyJson), u.NextDoc, existing?.LatchedVersion);
                    }
                });
                LastPreflightResult = null;
                _prConfirmArmed = false;
                StatusMessage = res.Summary;
                RefreshAllViews();
            }
            return res;
        }

        public StudioPackDependencyDagReport AnalyzeWorkspaceDependencyDag()
        {
            return TacSimPackDependencyDagModel.BuildDag(Workspace.GetAllFiles(), Catalog?.Packs);
        }

        public StudioPackNodeImpact InspectWorkspacePackImpact(string packId)
        {
            return TacSimPackDependencyDagModel.InspectNodeImpact(AnalyzeWorkspaceDependencyDag(), packId);
        }

        public string ExportWorkspaceDagSummary()
        {
            return TacSimPackDependencyDagModel.FormatDagSummary(AnalyzeWorkspaceDependencyDag());
        }

        public TacSimPackDependencyDagModel.StudioPackReleaseWavePlan LastPackReleaseWavePlan { get; private set; }
        public TacSimPackDependencyDagModel.StudioWorkspaceBlastRadiusReport LastBlastRadiusReport { get; private set; }

        public TacSimPackDependencyDagModel.StudioPackReleaseWavePlan PlanWorkspaceReleaseWaves()
        {
            LastPackReleaseWavePlan = TacSimPackDependencyDagModel.PlanReleaseWaves(Workspace.GetAllFiles(), Catalog?.Packs);
            return LastPackReleaseWavePlan;
        }

        public TacSimPackDependencyDagModel.StudioWorkspaceBlastRadiusReport AnalyzeWorkspaceBlastRadius()
        {
            LastBlastRadiusReport = TacSimPackDependencyDagModel.AnalyzeWorkspaceBlastRadius(Workspace.GetAllFiles(), Catalog?.Packs);
            return LastBlastRadiusReport;
        }

        public string ExportWorkspaceBlastRadiusMarkdown()
        {
            return AnalyzeWorkspaceBlastRadius().MarkdownMatrix;
        }

        public string ExportWorkspaceReleaseChecklist()
        {
            return TacSimPackDependencyDagModel.FormatReleaseWaveChecklist(PlanWorkspaceReleaseWaves());
        }

        public int HealWorkspaceReleaseGraph(
            out TacSimPackDependencyDagModel.StudioPackReleaseHealResult result,
            bool pruneMissing = true)
        {
            int count = TacSimPackDependencyDagModel.HealReleaseGraph(Workspace, Catalog?.Packs, out result, pruneMissing);
            LastPackReleaseWavePlan = TacSimPackDependencyDagModel.PlanReleaseWaves(Workspace.GetAllFiles(), Catalog?.Packs);
            if (count > 0)
            {
                LastPreflightResult = null;
                _prConfirmArmed = false;
                StatusMessage = result.Summary;
                RefreshAllViews();
            }
            return count;
        }

        public StudioPrReadinessReport EvaluateWorkspacePrReadiness()
        {
            var cb = CollectCodeBoundNpcIds();
            return TacSimPrReadinessModel.Evaluate(Workspace.GetAllFiles(), Catalog?.Packs, cb, LastPreflightResult);
        }

        public StudioPrReleaseImpactReport AnalyzeWorkspacePrImpact()
        {
            var cb = CollectCodeBoundNpcIds();
            return TacSimPrReadinessModel.AnalyzeReleaseImpact(Workspace.GetAllFiles(), Catalog?.Packs, cb, LastPreflightResult);
        }

        public TacSimPrReadinessModel.StudioWorkspaceReleasePrepReport LastWorkspaceReleasePrep { get; private set; }
        public TacSimPrReadinessModel.StudioWorkspacePrWavePlanReport LastPrWavePlan { get; private set; }
        public TacSimPrReadinessModel.StudioWorkspacePrWaveStackExportReport LastPrWaveStackExport { get; private set; }
        public StudioWorkspaceQualityRollupReport LastWorkspaceQualityRollup { get; private set; }
        public TacSimWorkspaceQualityRollupModel.StudioWorkspaceQualityDeltaReport LastWorkspaceQualityDelta { get; private set; }
        public TacSimWorkspaceQualityRollupModel.StudioWorkspaceReleasePipelineResult LastWorkspaceReleasePipeline { get; private set; }
        public TacSimWorkspaceQualityRollupModel.StudioWorkspaceCatalogExecutiveMatrixReport LastWorkspaceExecutiveMatrix { get; private set; }
        public TacSimWorkspaceQualityRollupModel.StudioWorkspaceExecutiveMatrixDeltaReport LastWorkspaceExecutiveDelta { get; private set; }
        public TacSimStagedCatalogOverlayModel.StudioWorkspaceCrossPackAuditReport LastCrossPackAudit { get; private set; }
        public StudioWorkspaceReleaseDossier LastReleaseDossier { get; private set; }
        public StudioReleaseDossierSnapshot PinnedBaselineDossier { get; private set; }
        public StudioReleaseDossierDiffReport LastReleaseDossierDiff { get; private set; }

        public StudioWorkspaceReleaseDossier BuildWorkspaceReleaseDossier(
            string titleOverride = "",
            string branchSlugOverride = "")
        {
            LastReleaseDossier = TacSimReleaseDossierModel.BuildWorkspaceReleaseDossier(
                Workspace.GetAllFiles(),
                Catalog,
                Catalog != null ? Catalog.Packs : null,
                null,
                null,
                titleOverride,
                branchSlugOverride);
            return LastReleaseDossier;
        }

        public StudioReleaseDossierSnapshot PinCurrentDossierAsBaseline(
            string titleOverride = "",
            string branchSlugOverride = "")
        {
            var dossier = BuildWorkspaceReleaseDossier(titleOverride, branchSlugOverride);
            PinnedBaselineDossier = TacSimReleaseDossierModel.ToSnapshot(dossier);
            return PinnedBaselineDossier;
        }

        public StudioReleaseDossierDiffReport CompareWithPinnedDossier(
            string titleOverride = "",
            string branchSlugOverride = "")
        {
            if (PinnedBaselineDossier == null) return null;
            var candidate = BuildWorkspaceReleaseDossier(titleOverride, branchSlugOverride);
            LastReleaseDossierDiff = TacSimReleaseDossierModel.CompareReleaseDossiers(
                PinnedBaselineDossier,
                TacSimReleaseDossierModel.ToSnapshot(candidate));
            return LastReleaseDossierDiff;
        }

        public StudioReleaseDossierDiffReport CompareReleaseDossierManifestJson(
            string baselineAuditManifestJson,
            string titleOverride = "",
            string branchSlugOverride = "")
        {
            var baseline = TacSimReleaseDossierModel.ParseReleaseDossierManifest(baselineAuditManifestJson);
            if (baseline == null) return null;
            var candidate = BuildWorkspaceReleaseDossier(titleOverride, branchSlugOverride);
            LastReleaseDossierDiff = TacSimReleaseDossierModel.CompareReleaseDossiers(
                baseline,
                TacSimReleaseDossierModel.ToSnapshot(candidate));
            return LastReleaseDossierDiff;
        }

        public string ExportReleaseDossierMarkdown() => BuildWorkspaceReleaseDossier().ReleaseNotesMarkdown;
        public string ExportReleaseDossierJson() => BuildWorkspaceReleaseDossier().AuditManifestJson;

        public StudioStorefrontBundleEconomicsReport AnalyzeStorefrontBundleSpec(StudioStorefrontBundleSpec spec)
        {
            return TacSimStorefrontBundleModel.AnalyzeBundleEconomics(spec, Catalog);
        }

        public StudioStorefrontBundleAutoTuneResult AutoTuneStorefrontBundleSpec(StudioStorefrontBundleSpec spec)
        {
            return TacSimStorefrontBundleModel.AutoTuneBundleSpec(spec, Catalog);
        }

        public TacSimStagedCatalogOverlayModel.StudioWorkspaceCrossPackAuditReport AnalyzeWorkspaceCrossPackRefs()
        {
            LastCrossPackAudit = TacSimStagedCatalogOverlayModel.AuditCrossPackRefs(Workspace.GetAllFiles(), Catalog);
            return LastCrossPackAudit;
        }

        /// <summary>`choices` holds the author's target for a finding with candidates, by the finding's key.</summary>
        public TacSimStagedCatalogOverlayModel.StudioWorkspaceCrossPackSyncResult TriggerSyncWorkspaceCrossPackRefs(
            IReadOnlyDictionary<string, string> choices = null)
        {
            var res = TacSimStagedCatalogOverlayModel.SyncCrossPackRefs(Workspace.GetAllFiles(), Catalog, choices);
            if (res.Synced)
            {
                StageBatch(() => StageUpdatedDocs(res.UpdatedDocs));
                LastPreflightResult = null;
                _prConfirmArmed = false;
                LastCrossPackAudit = TacSimStagedCatalogOverlayModel.AuditCrossPackRefs(Workspace.GetAllFiles(), Catalog);
                StatusMessage = res.Summary;
                RefreshAllViews();
            }
            return res;
        }

        public StudioWorkspaceQualityRollupReport AnalyzeWorkspaceQualityRollup()
        {
            LastWorkspaceQualityRollup = TacSimWorkspaceQualityRollupModel.AnalyzeRollup(Workspace.GetAllFiles(), Catalog);
            return LastWorkspaceQualityRollup;
        }

        public TacSimWorkspaceQualityRollupModel.StudioWorkspaceCatalogExecutiveMatrixReport AuditWorkspaceExecutiveMatrix()
        {
            LastWorkspaceExecutiveMatrix = TacSimWorkspaceQualityRollupModel.AuditWorkspaceCatalogExecutiveMatrix(
                Workspace.GetAllFiles(),
                Catalog);
            StatusMessage = LastWorkspaceExecutiveMatrix.Summary;
            return LastWorkspaceExecutiveMatrix;
        }

        public string ExportWorkspaceExecutiveDossierMarkdown()
        {
            return AuditWorkspaceExecutiveMatrix().MarkdownDossier;
        }

        public TacSimWorkspaceQualityRollupModel.StudioWorkspaceExecutiveMatrixDeltaReport AuditWorkspaceExecutiveMatrixDelta()
        {
            LastWorkspaceExecutiveDelta = TacSimWorkspaceQualityRollupModel.AuditWorkspaceExecutiveMatrixDelta(
                Workspace.GetAllFiles(),
                Catalog);
            StatusMessage = LastWorkspaceExecutiveDelta.Summary;
            return LastWorkspaceExecutiveDelta;
        }

        public string ExportWorkspaceExecutiveDeltaMarkdown()
        {
            return AuditWorkspaceExecutiveMatrixDelta().MarkdownDeltaReport;
        }

        public TacSimWorkspaceQualityRollupModel.StudioWorkspaceQualityDeltaReport AnalyzeWorkspaceQualityDelta()
        {
            LastWorkspaceQualityDelta = TacSimWorkspaceQualityRollupModel.AnalyzeQualityDelta(Workspace.GetAllFiles(), Catalog);
            return LastWorkspaceQualityDelta;
        }

        public TacSimWorkspaceQualityRollupModel.StudioWorkspaceReleasePipelineResult TriggerRunWorkspaceReleasePipeline()
        {
            var cb = CollectCodeBoundNpcIds();
            var res = TacSimWorkspaceQualityRollupModel.RunWorkspaceReleasePipeline(
                Workspace.GetAllFiles(),
                Catalog,
                Catalog?.Packs,
                cb,
                LastPreflightResult);
            LastWorkspaceReleasePipeline = res;
            if (res.Changed)
            {
                for (int i = 0; i < res.PrunedIds.Count; i++)
                    Workspace.Remove(res.PrunedIds[i]);
                for (int i = 0; i < res.UpdatedDocs.Count; i++)
                {
                    var u = res.UpdatedDocs[i];
                    var existing = Workspace.Get(u.Id);
                    if (existing != null)
                    {
                        JsonNode baseDoc = null;
                        if (!string.IsNullOrEmpty(existing.BaselinePrettyJson))
                        {
                            try { baseDoc = JsonNode.Parse(existing.BaselinePrettyJson); } catch { baseDoc = null; }
                        }
                        Workspace.StageEdit(u.Id, existing.RepoPath, baseDoc, u.NextDoc, existing.LatchedVersion);
                    }
                }
                for (int i = 0; i < res.SnapshotsEnabledIds.Count; i++)
                    Workspace.SetPreserveHistorical(res.SnapshotsEnabledIds[i], true);

                LastPreflightResult = null;
                _prConfirmArmed = false;
                LastWorkspaceQualityRollup = TacSimWorkspaceQualityRollupModel.AnalyzeRollup(Workspace.GetAllFiles(), Catalog);
                LastWorkspaceQualityDelta = TacSimWorkspaceQualityRollupModel.AnalyzeQualityDelta(Workspace.GetAllFiles(), Catalog);
                LastWorkspaceReleasePrep = TacSimPrReadinessModel.AnalyzeReleasePrep(Workspace.GetAllFiles(), Catalog?.Packs);
                StatusMessage = res.Summary;
                RefreshAllViews();
            }
            return res;
        }

        public StudioWorkspaceBatchHealResult TriggerHealAllStagedPacks()
        {
            var res = TacSimWorkspaceQualityRollupModel.HealStagedPacks(Workspace.GetAllFiles(), Catalog);
            if (res.Healed)
            {
                StageBatch(() =>
                {
                    foreach (var hf in res.HealedFiles)
                    {
                        var existing = Workspace.Get(hf.Id);
                        if (existing != null)
                            Workspace.StageEdit(hf.Id, existing.RepoPath, TryParseBaselineObject(existing.BaselinePrettyJson), hf.NextDoc, existing.LatchedVersion);
                    }
                });
                LastPreflightResult = null;
                _prConfirmArmed = false;
                LastWorkspaceQualityRollup = TacSimWorkspaceQualityRollupModel.AnalyzeRollup(Workspace.GetAllFiles(), Catalog);
                StatusMessage = res.Summary;
                RefreshAllViews();
            }
            return res;
        }

        public TacSimPrReadinessModel.StudioWorkspaceReleasePrepReport AnalyzeWorkspaceReleasePrep()
        {
            LastWorkspaceReleasePrep = TacSimPrReadinessModel.AnalyzeReleasePrep(Workspace.GetAllFiles(), Catalog?.Packs);
            return LastWorkspaceReleasePrep;
        }

        public TacSimPrReadinessModel.StudioWorkspacePrWavePlanReport PlanWorkspacePrWaves(
            int maxFilesPerWave = 6,
            int maxBytesPerWave = 512 * 1024,
            string baseBranch = "main",
            bool splitByDomain = true)
        {
            LastPrWavePlan = TacSimPrReadinessModel.PlanWorkspacePrWaves(
                Workspace.GetAllFiles(),
                maxFilesPerWave,
                maxBytesPerWave,
                baseBranch,
                splitByDomain);
            StatusMessage = LastPrWavePlan.Summary;
            return LastPrWavePlan;
        }

        public TacSimPrReadinessModel.StudioWorkspacePrWaveStackExportReport BuildWorkspacePrWaveStackExport(
            int maxFilesPerWave = 6,
            int maxBytesPerWave = 512 * 1024,
            string baseBranch = "main",
            bool splitByDomain = true,
            string remoteName = "origin",
            bool draftPr = false)
        {
            LastPrWaveStackExport = TacSimPrReadinessModel.BuildWorkspacePrWaveStackExport(
                Workspace.GetAllFiles(),
                maxFilesPerWave,
                maxBytesPerWave,
                baseBranch,
                splitByDomain,
                remoteName,
                draftPr);
            StatusMessage = LastPrWaveStackExport.Summary;
            return LastPrWaveStackExport;
        }

        public TacSimPrReadinessModel.StudioWorkspaceReleasePrepResult TriggerPrepareWorkspaceForPr()
        {
            var res = TacSimPrReadinessModel.PrepareWorkspaceForPr(Workspace.GetAllFiles(), Catalog?.Packs);
            if (res.Prepared)
            {
                for (int i = 0; i < res.PrunedIds.Count; i++)
                    Workspace.Remove(res.PrunedIds[i]);
                for (int i = 0; i < res.UpdatedDocs.Count; i++)
                {
                    var u = res.UpdatedDocs[i];
                    var existing = Workspace.Get(u.Id);
                    if (existing != null)
                    {
                        JsonNode baseDoc = null;
                        if (!string.IsNullOrEmpty(existing.BaselinePrettyJson))
                        {
                            try { baseDoc = JsonNode.Parse(existing.BaselinePrettyJson); } catch { baseDoc = null; }
                        }
                        Workspace.StageEdit(u.Id, existing.RepoPath, baseDoc, u.NextDoc, existing.LatchedVersion);
                    }
                }
                for (int i = 0; i < res.SnapshotsEnabledIds.Count; i++)
                    Workspace.SetPreserveHistorical(res.SnapshotsEnabledIds[i], true);

                LastPreflightResult = null;
                _prConfirmArmed = false;
                LastWorkspaceReleasePrep = TacSimPrReadinessModel.AnalyzeReleasePrep(Workspace.GetAllFiles(), Catalog?.Packs);
                StatusMessage = res.Summary;
                RefreshAllViews();
            }
            return res;
        }

        private List<string> CollectCodeBoundNpcIds()
        {
            var cb = new List<string>();
            if (Catalog != null && Catalog.Npcs != null)
            {
                for (int i = 0; i < Catalog.Npcs.Count; i++)
                {
                    if (Catalog.Npcs[i].CodeBound) cb.Add(Catalog.Npcs[i].EntryId);
                }
            }
            return cb;
        }

        public string ComposeWorkspacePrReleaseNotes()
        {
            var files = Workspace.GetAllFiles();
            var impact = AnalyzeWorkspacePrImpact();
            var rollup = TacSimWorkspaceQualityRollupModel.AnalyzeRollup(files, Catalog);
            var delta = TacSimWorkspaceQualityRollupModel.AnalyzeQualityDelta(files, Catalog);
            string qualityMd = TacSimWorkspaceQualityRollupModel.BuildPrQualitySectionMarkdown(rollup, delta);
            return TacSimPrReadinessModel.ComposeStructuredPrBody(files, impact.Readiness, impact, qualityMd);
        }

        public string ComposeWorkspaceVerificationCommands()
        {
            var impact = AnalyzeWorkspacePrImpact();
            return string.Join("\n", impact.RecommendedCommands);
        }

        public int AutoRemediateWorkspacePrIssues(out int enabledSnapshots, out int prunedFiles, out int syncedPins)
        {
            enabledSnapshots = 0;
            prunedFiles = 0;
            syncedPins = 0;
            var impact = AnalyzeWorkspacePrImpact();
            if (impact == null) return 0;

            for (int i = 0; i < impact.LatchedMissingSnapshotIds.Count; i++)
            {
                Workspace.SetPreserveHistorical(impact.LatchedMissingSnapshotIds[i], true);
                enabledSnapshots++;
            }
            for (int i = 0; i < impact.Readiness.UnchangedFileIds.Count; i++)
            {
                if (Workspace.Remove(impact.Readiness.UnchangedFileIds[i]))
                    prunedFiles++;
            }
            TacSimPackDependencyDagModel.SyncStagedRequiresVersions(Workspace, Catalog?.Packs, out syncedPins);

            int total = enabledSnapshots + prunedFiles + syncedPins;
            if (total > 0)
            {
                LastPreflightResult = null;
                _prConfirmArmed = false;
                StatusMessage = $"Auto-remediated workspace ({enabledSnapshots} snapshot(s), {prunedFiles} pruned, {syncedPins} pin(s) synced).";
                RefreshAllViews();
            }
            return total;
        }

        public StudioSuggestedPrMetadata SuggestWorkspacePrMetadata()
        {
            return TacSimPrReadinessModel.SuggestPrMetadata(Workspace.GetAllFiles());
        }

        public int PruneUnchangedStagedFiles()
        {
            var report = EvaluateWorkspacePrReadiness();
            if (report == null || report.UnchangedFileIds.Count == 0) return 0;
            int pruned = 0;
            for (int i = 0; i < report.UnchangedFileIds.Count; i++)
            {
                if (Workspace.Remove(report.UnchangedFileIds[i]))
                    pruned++;
            }
            if (pruned > 0)
            {
                LastPreflightResult = null;
                _prConfirmArmed = false;
                StatusMessage = $"Pruned {pruned} unchanged file(s) from Workspace.";
                RefreshAllViews();
            }
            return pruned;
        }

        public int SyncWorkspaceDependencyPins(out int syncedPins)
        {
            int count = TacSimPackDependencyDagModel.SyncStagedRequiresVersions(Workspace, Catalog?.Packs, out syncedPins);
            if (count > 0)
            {
                StatusMessage = $"Synchronized {syncedPins} requires pin(s) across {count} staged pack(s).";
                RefreshAllViews();
            }
            return count;
        }

        public StudioBatchBundlePreview LastBatchBundlePreview { get; private set; }

        public StudioBatchBundlePreview PreviewBatchRebalanceBundle(string bundleId, string filterText = "")
        {
            LastBatchBundlePreview = TacSimBatchRebalanceModel.PreviewBatchBundle(Workspace.GetAllFiles(), bundleId, filterText);
            return LastBatchBundlePreview;
        }

        public int ApplyBatchRebalanceBundle(string bundleId, string filterText, out StudioBatchBundlePreview preview)
        {
            int count = 0;
            StudioBatchBundlePreview applied = null;
            StageBatch(() => count = TacSimBatchRebalanceModel.ApplyBatchBundleToWorkspace(Workspace, bundleId, filterText, out applied));
            LastBatchBundlePreview = preview = applied;
            if (count > 0)
            {
                StatusMessage = preview != null ? "Balance bundle staged: " + preview.Summary : $"Balance bundle staged across {count} file(s).";
                RefreshAllViews();
            }
            return count;
        }

        public int ApplyBatchRebalanceMacro(StudioBatchMacroSpec spec, out StudioBatchMacroPreview preview)
        {
            int count = 0;
            StudioBatchMacroPreview applied = null;
            StageBatch(() => count = TacSimBatchRebalanceModel.ApplyBatchToWorkspace(Workspace, spec, out applied));
            preview = applied;
            if (count > 0)
            {
                StatusMessage = preview != null ? "Batch rebalance staged: " + preview.Summary : $"Batch rebalance staged across {count} file(s).";
                RefreshAllViews();
            }
            return count;
        }

        public bool RestoreWorkspaceSnapshot(string rawJson)
        {
            if (!Workspace.ImportSnapshotJson(rawJson, out int count, out string err))
            {
                ErrorMessage = err;
                RefreshBanner();
                return false;
            }
            if (!string.IsNullOrEmpty(SelectedDocumentId))
            {
                var restored = Workspace.Get(SelectedDocumentId);
                if (restored != null && restored.CurrentDoc != null)
                {
                    ActiveDocument = restored.CurrentDoc.Clone();
                    LatchedVersion = restored.LatchedVersion ?? LatchedVersion;
                    ComputedDigest = restored.Digest ?? string.Empty;
                    _refusals.Clear();
                    _refusals.AddRange(restored.Refusals);
                }
            }
            ErrorMessage = string.Empty;
            StatusMessage = $"Restored {count} staged file(s) from workspace snapshot.";
            RefreshAllViews();
            return true;
        }

        private const string NoWizardReason = "No wizard makes a workspace. Open another tab.";

        /// <summary>
        /// The wizards whose files belong to a tab. Those in UnofferedWizards are left out, because the
        /// server refuses what they make.
        /// </summary>
        public static string[] WizardsOf(ContentStudioTab tab)
        {
            switch (tab)
            {
                case ContentStudioTab.Stations: return new[] { "station" };
                case ContentStudioTab.Npcs: return new[] { "cast" };
                case ContentStudioTab.Quests: return new[] { "quest" };
                case ContentStudioTab.Units: return new[] { "unit" };
                case ContentStudioTab.Looks: return new[] { "look" };
                case ContentStudioTab.Components: return new[] { "component", "arena", "mind" };
                case ContentStudioTab.Corridor: return new[] { "storefront", "region" };
                default: return Array.Empty<string>();
            }
        }

        private static string WizardNote(string kind)
        {
            switch (kind)
            {
                case "station": return "An orbital hub with two decks, its cast and its region.";
                case "region": return "A crater basin on Vesta.";
                case "cast": return "The people who run a station, placed at Ceres Freeport.";
                case "quest": return "A first quest at Ceres Freeport, given by Petrossian.";
                case "unit": return "A corvette.";
                case "look": return "A look for a vehicle, with starter sprites.";
                case "component": return "A gun.";
                case "arena": return "A crossroads ground with a spot to hold.";
                case "mind": return "A picket's script, its controls and its manifest. They go out by pull request only.";
                case "storefront": return "A shop that sells structural alloys at the first port with rooms. It changes that station, its cast and the trade lane.";
                default: return string.Empty;
            }
        }

        private void BuildWizardForm(Transform parent)
        {
            _wizardPanel = CreatePanel(parent, "WizardForm", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.05f, 0.08f, 0.13f, 1f), TacSimUiTheme.ChromeKind.Card);
            var form = _wizardPanel.transform;
            _wizardTitleText = CreateText(form, string.Empty, 14, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.88f, 0.94f, 1f));
            SetRect(_wizardTitleText.rectTransform, new Vector2(0f, 1f), new Vector2(0.60f, 1f), new Vector2(14f, -40f), new Vector2(0f, -12f));
            _wizardKindBtn = CreateButton(form, "Another Kind", new Color(0.20f, 0.24f, 0.34f), NextWizardKind);
            SetRect(_wizardKindBtn.GetComponent<RectTransform>(), new Vector2(0.62f, 1f), new Vector2(1f, 1f), new Vector2(0f, -40f), new Vector2(-14f, -12f));
            _wizardKindLabel = _wizardKindBtn.GetComponentInChildren<Text>();
            _wizardNoteText = CreateText(form, string.Empty, 12, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.78f, 0.88f, 0.96f));
            SetRect(_wizardNoteText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(14f, -84f), new Vector2(-14f, -48f));

            var nameLabel = CreateText(form, "Name", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.65f, 0.78f, 0.90f));
            SetRect(nameLabel.rectTransform, new Vector2(0f, 1f), new Vector2(0.49f, 1f), new Vector2(14f, -110f), new Vector2(0f, -90f));
            _wizardNameInput = CreateInputField(form, "WizardNameInput", "Vesta Outpost", false);
            SetRect(_wizardNameInput.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0.49f, 1f), new Vector2(14f, -140f), new Vector2(0f, -112f));
            var slugLabel = CreateText(form, "Slug, for the file name and the ids", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.65f, 0.78f, 0.90f));
            SetRect(slugLabel.rectTransform, new Vector2(0.51f, 1f), new Vector2(1f, 1f), new Vector2(0f, -110f), new Vector2(-14f, -90f));
            _wizardSlugInput = CreateInputField(form, "WizardSlugInput", "Blank: made from the name", false);
            SetRect(_wizardSlugInput.GetComponent<RectTransform>(), new Vector2(0.51f, 1f), new Vector2(1f, 1f), new Vector2(0f, -140f), new Vector2(-14f, -112f));

            var createBtn = CreateButton(form, "Create Draft", new Color(0.16f, 0.36f, 0.24f), SubmitWizardForm);
            SetRect(createBtn.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0.24f, 1f), new Vector2(14f, -180f), new Vector2(0f, -150f));
            var cancelBtn = CreateButton(form, "Cancel", new Color(0.20f, 0.24f, 0.34f), () => _wizardPanel.SetActive(false));
            SetRect(cancelBtn.GetComponent<RectTransform>(), new Vector2(0.25f, 1f), new Vector2(0.40f, 1f), new Vector2(0f, -180f), new Vector2(0f, -150f));
            _wizardPanel.SetActive(false);
        }

        private void OpenWizardForm()
        {
            var kinds = WizardsOf(ActiveTab);
            if (kinds.Length == 0) return;
            _wizardTab = ActiveTab;
            _wizardFormNo++;
            _wizardNameInput.SetTextWithoutNotify(string.Empty);
            _wizardSlugInput.SetTextWithoutNotify(string.Empty);
            ShowWizardKind(kinds[0]);
            _wizardPanel.SetActive(true);
        }

        private void NextWizardKind()
        {
            var kinds = WizardsOf(_wizardTab);
            ShowWizardKind(kinds[(Array.IndexOf(kinds, _wizardKind) + 1) % kinds.Length]);
        }

        private void ShowWizardKind(string kind)
        {
            var kinds = WizardsOf(_wizardTab);
            _wizardKind = kind;
            _wizardTitleText.text = "New " + kind;
            _wizardNoteText.text = WizardNote(kind);
            _wizardKindBtn.gameObject.SetActive(kinds.Length > 1);
            _wizardKindLabel.text = "Kind: " + string.Join(" / ", Array.ConvertAll(kinds, k => k == kind ? $"[{k}]" : k));
        }

        private void SubmitWizardForm()
        {
            string name = _wizardNameInput.text.Trim();
            string slug = TacSimContentWizardModel.SanitizeSlug(
                string.IsNullOrWhiteSpace(_wizardSlugInput.text) ? name : _wizardSlugInput.text, string.Empty);
            if (name.Length == 0 || slug.Length == 0)
            {
                ErrorMessage = name.Length == 0
                    ? $"Give the new {_wizardKind} a name first."
                    : "The slug needs a letter from a to z or a digit.";
                RefreshBanner();
                return;
            }
            ErrorMessage = string.Empty;
            // The form closes when the draft is staged. A refusal leaves it open, so that the slug can be changed.
            RunWizard(_wizardKind, slug, name);
        }

        private void RunWizard(string kind, string slug, string name)
        {
            if (kind == "station") CreateNewStationFromWizard(slug, name);
            else if (kind == "region") CreateNewRegionBiomeFromWizard(slug, name);
            else if (kind == "cast") CreateNewCastPackFromWizard(slug, name, primaryRoom: "room.c04_concourse", secondaryRoom: "room.c07_exchange");
            else if (kind == "quest") CreateNewQuestPackFromWizard(slug, name);
            else if (kind == "unit") CreateNewUnitFromWizard(slug, name);
            else if (kind == "look") CreateNewLookFromWizard(slug, name);
            else if (kind == "component") CreateNewComponentFromWizard(slug, name);
            else if (kind == "arena") CreateNewArenaFromWizard(slug, name);
            else if (kind == "mind") CreateNewMindDoctrineFromWizard(slug, name);
            else if (kind == "storefront")
            {
                string stationSlug = "ceres_freeport";
                string portId = "ceres_port";
                string roomId = "room.c10_slack_line";
                // A mining site has no rooms, and the server refuses a vendor there.
                var firstPort = Catalog?.Ports.Find(p => p.Rooms.ContainsKey("spine"));
                if (firstPort != null)
                {
                    if (!string.IsNullOrEmpty(firstPort.Id)) portId = firstPort.Id;
                    if (!string.IsNullOrEmpty(firstPort.Area) && firstPort.Area.StartsWith("neighborhood.", StringComparison.Ordinal))
                        stationSlug = firstPort.Area.Substring("neighborhood.".Length);
                    else if (!string.IsNullOrEmpty(firstPort.Location))
                        stationSlug = firstPort.Location;
                }
                if (Catalog != null)
                {
                    string targetPack = "neighborhood." + stationSlug;
                    for (int i = 0; i < Catalog.Stations.Count; i++)
                    {
                        var st = Catalog.Stations[i];
                        if (string.Equals(st.PackId, targetPack, StringComparison.Ordinal) && st.Rooms.Count > 0)
                        {
                            roomId = st.Rooms[0].Id;
                            break;
                        }
                    }
                }
                CreateStorefrontBundle(
                    stationSlug,
                    portId,
                    roomId,
                    slug,
                    name,
                    "Factor Clerk " + (Workspace.Count + 1),
                    60000,
                    "company",
                    new[] { new StorefrontGoodSpec { Good = "structural_alloys", AskPriceMajor = 720, StockQty = 240 } },
                    _wizardFormNo,
                    null);
            }
        }

        private void Sync3DPreview()
        {
            if (!_preview3D.IsEnabled) return;
            if (!IsStudioOpen || !TabHas3DPreview)
            {
                Set3DPreviewEnabled(false);
                return;
            }
            if (ActiveTab == ContentStudioTab.Stations && ActiveDocument != null)
            {
                var bp = TacSimStationLayoutModel.ParseBlueprint(ActiveDocument);
                _preview3D.RebuildStationBlockout(bp, SelectedEntryId);
            }
            else if (ActiveTab == ContentStudioTab.Units && ActiveDocument != null)
            {
                var unit = TacSimUnitDesignerModel.Parse(ActiveDocument);
                string selSec = _unitDesignerView != null ? _unitDesignerView.SelectedSectionId : string.Empty;
                _preview3D.RebuildUnitTurntable(unit, selSec);
            }
            else
            {
                _preview3D.ClearMeshes();
            }
        }

        public void ToggleStudio()
        {
            SetStudioOpen(!IsStudioOpen);
        }

        public void SetStudioOpen(bool open)
        {
            if (_windowRoot == null)
                BuildStudioUi();
            if (open && IsLoginOverlayBlocking())
                open = false;

            if (_windowRoot != null)
                _windowRoot.SetActive(open);
            if (_canvas != null)
                _canvas.sortingOrder = open ? SortingOrderActiveOnline : SortingOrderHiddenBehindLogin;

            if (open && Catalog.Packs.Count == 0 && _ws != null && _ws.CanEnqueueOutbound)
            {
                RequestCatalog();
            }
            RefreshAllViews();
        }

        public void SelectTab(ContentStudioTab tab)
        {
            ActiveTab = tab;
            SelectedEntryId = string.Empty;
            if (tab != ContentStudioTab.Workspace)
            {
                var packs = Catalog.BuildTabPackList(tab, Workspace);
                bool currentMatches = false;
                for (int i = 0; i < packs.Count; i++)
                {
                    if (string.Equals(packs[i].Id, SelectedDocumentId, StringComparison.Ordinal))
                    {
                        currentMatches = true;
                        break;
                    }
                }
                if (!currentMatches && packs.Count > 0 &&
                    (Workspace.Get(packs[0].Id) != null || (_ws != null && _ws.CanEnqueueOutbound)))
                {
                    RequestRead(packs[0].Id);
                }
            }
            RefreshAllViews();
        }

        public void SetRawJsonVisible(bool visible)
        {
            ShowRawJson = visible;
            UpdateRightPaneVisibility();
            if (visible && _rawJsonInput != null && ActiveDocument != null)
                ShowFieldText(_rawJsonInput, SelectedDocumentId, ActiveDocument.ToPrettyJson());
        }

        public void SetQuestNpcGraphVisible(bool visible)
        {
            ShowQuestNpcGraph = visible;
            UpdateRightPaneVisibility();
            RefreshInspector();
        }

        public void SetCorridorVisualsVisible(bool visible)
        {
            ShowCorridorVisuals = visible;
            UpdateRightPaneVisibility();
            RefreshInspector();
        }

        private void UpdateRightPaneVisibility()
        {
            bool showStationBlueprint = !ShowRawJson && ActiveTab == ContentStudioTab.Stations && ActiveDocument != null;
            bool showUnitDesigner = !ShowRawJson && ActiveTab == ContentStudioTab.Units && ActiveDocument != null;
            bool showLookStudio = !ShowRawJson && ActiveTab == ContentStudioTab.Looks && ActiveDocument != null;
            bool showComponentStudio = !ShowRawJson && ActiveTab == ContentStudioTab.Components && ActiveDocument != null;
            bool showQuestNpcGraph = !ShowRawJson && ShowQuestNpcGraph &&
                (ActiveTab == ContentStudioTab.Quests || ActiveTab == ContentStudioTab.Npcs) &&
                ActiveDocument != null;
            bool showCorridorVisuals = !ShowRawJson && ShowCorridorVisuals && ActiveTab == ContentStudioTab.Corridor && ActiveDocument != null;
            if (_rawJsonPanel != null) _rawJsonPanel.SetActive(ShowRawJson);
            if (_wizardPanel != null && ActiveTab != _wizardTab) _wizardPanel.SetActive(false);
            if (_stationLayoutView != null) _stationLayoutView.SetVisible(showStationBlueprint);
            if (_unitDesignerView != null) _unitDesignerView.SetVisible(showUnitDesigner);
            if (_lookStudioView != null) _lookStudioView.SetVisible(showLookStudio);
            if (_componentStudioView != null) _componentStudioView.SetVisible(showComponentStudio);
            if (_questNpcView != null) _questNpcView.SetVisible(showQuestNpcGraph);
            if (_corridorView != null) _corridorView.SetVisible(showCorridorVisuals);
            if (_structuredPanel != null) _structuredPanel.SetActive(!ShowRawJson && !showStationBlueprint && !showUnitDesigner && !showLookStudio && !showComponentStudio && !showQuestNpcGraph && !showCorridorVisuals);
        }

        // ---- Server RPC Requests ----

        public ulong RequestCatalog()
        {
            if (_ws == null || !_ws.CanEnqueueOutbound)
            {
                ErrorMessage = "Not connected to server.";
                RefreshBanner();
                return 0;
            }
            PruneExpiredPending(Time.realtimeSinceStartup);
            if (_pending.Count >= MaxPendingRequests)
            {
                ErrorMessage = "Too many pending Content Studio requests.";
                RefreshBanner();
                return 0;
            }
            ulong id = _ws.SendContentStudioInvoke(MushProtocol.BuildContentStudioCatalogRequest());
            if (id == 0)
            {
                ErrorMessage = "Failed to enqueue catalog request.";
                RefreshBanner();
                return 0;
            }
            _pending[id] = new PendingStudioRequest
            {
                Op = PendingOp.Catalog,
                SentAtRealtime = Time.realtimeSinceStartup,
            };
            ErrorMessage = string.Empty;
            StatusMessage = "Fetching live Content Studio catalog...";
            RefreshBanner();
            return id;
        }

        public ulong RequestRead(string documentId)
        {
            if (string.IsNullOrWhiteSpace(documentId)) return 0;
            _latestReadTargetId = documentId;
            var staged = Workspace.Get(documentId);
            if (staged != null && staged.CurrentDoc != null)
            {
                SelectedDocumentId = staged.Id;
                SelectedRepoPath = staged.RepoPath;
                StudioPackSummary catMatch = null;
                for (int i = 0; i < Catalog.Packs.Count; i++)
                {
                    if (string.Equals(Catalog.Packs[i].Id, staged.Id, StringComparison.Ordinal))
                    {
                        catMatch = Catalog.Packs[i];
                        break;
                    }
                }
                LatchedVersion = staged.LatchedVersion ?? (catMatch != null ? catMatch.LatchedVersion : null);
                IsRetired = catMatch != null && catMatch.Retired;
                BaselineDocument = TryParseBaselineObject(staged.BaselinePrettyJson);
                ActiveDocument = (staged.SignedDoc ?? staged.CurrentDoc).Clone();
                ComputedDigest = staged.Digest ?? string.Empty;
                _refusals.Clear();
                _refusals.AddRange(staged.Refusals);
                SelectedEntryId = _pendingEntryFocusId;
                _pendingEntryFocusId = string.Empty;
                History.Clear();
                StatusMessage = $"Loaded staged workspace draft {staged.RepoPath}.";
                ErrorMessage = string.Empty;
                RefreshAllViews();
                return 0;
            }
            if (_ws == null || !_ws.CanEnqueueOutbound)
            {
                ErrorMessage = "Not connected to server.";
                RefreshBanner();
                return 0;
            }
            PruneExpiredPending(Time.realtimeSinceStartup);
            ulong id = _ws.SendContentStudioInvoke(MushProtocol.BuildContentStudioReadRequest(documentId));
            if (id == 0) return 0;
            _pending[id] = new PendingStudioRequest
            {
                Op = PendingOp.Read,
                TargetId = documentId,
                SentAtRealtime = Time.realtimeSinceStartup,
            };
            ErrorMessage = string.Empty;
            StatusMessage = $"Loading {documentId}...";
            RefreshBanner();
            return id;
        }

        public string PrBaseUrl
        {
            get
            {
                if (!_prBaseUrlExplicit && _ws != null && !string.IsNullOrWhiteSpace(_ws.ActiveBaseHttpUrl))
                    return TacSimContentPrCoordinator.DeriveHttpBaseUrl(_ws.ActiveBaseHttpUrl);
                return _prBaseUrl;
            }
            set
            {
                _prBaseUrl = string.IsNullOrWhiteSpace(value) ? "http://127.0.0.1:8080" : value.Trim();
                _prBaseUrlExplicit = true;
            }
        }
        public string LastPrUrl { get; private set; } = string.Empty;
        public string LastPrBranch { get; private set; } = string.Empty;

        public int RequestCheckAllStaged()
        {
            // Signing one pack can raise a pin in another that is signed already, so passes repeat until
            // every pack is signed or refused. Each pack is raised once at most, which bounds them; the
            // limit is for an author who goes on editing.
            _checkAllPassesLeft = Workspace.Count + 1;
            _checkAllFailed.Clear();
            return SendCheckAllPass(onlyUnsigned: false);
        }

        private void ContinueCheckAll(PendingStudioRequest answered, bool failed)
        {
            if (!answered.CheckAll) return;
            if (failed) _checkAllFailed.Add(answered.TargetId);
            foreach (var waiting in _pending.Values)
                if (waiting.CheckAll) return;
            if (_checkAllPassesLeft <= 0) return;
            _checkAllPassesLeft--;
            SendCheckAllPass(onlyUnsigned: true);
        }

        private int SendCheckAllPass(bool onlyUnsigned)
        {
            var staged = Workspace.GetAllFiles();
            // B-69: dispatch checks in topological publish order so upstream packs precede dependents.
            var dag = TacSimPackDependencyDagModel.BuildDag(staged, Catalog?.Packs);
            var orderedIds = new List<string>(staged.Count);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < dag.PublishOrder.Count; i++)
            {
                string id = dag.PublishOrder[i];
                if (Workspace.Get(id) != null && seen.Add(id))
                    orderedIds.Add(id);
            }
            for (int i = 0; i < staged.Count; i++)
            {
                if (seen.Add(staged[i].Id))
                    orderedIds.Add(staged[i].Id);
            }
            int sent = 0;
            for (int i = 0; i < orderedIds.Count; i++)
            {
                var f = Workspace.Get(orderedIds[i]);
                if (f == null || f.CurrentDoc == null) continue;
                if (onlyUnsigned && (f.IsChecked || f.Refusals.Count > 0 || _checkAllFailed.Contains(f.Id))) continue;
                ulong id = RequestCheckForDocument(f.Id, f.CurrentDoc, liveCheck: true);
                if (id == 0) continue;
                _pending[id].CheckAll = true;
                sent++;
            }
            if (sent > 0)
            {
                StatusMessage = $"Checking & signing {sent} staged document(s)...";
                RefreshBanner();
            }
            return sent;
        }

        public async Task<ContentPrPreflightResponse> RunWorkspacePreflightAsync(string bearerToken, string baseBranch = "main")
        {
            string baseUrl = PrBaseUrl;
            if (!TacSimContentPrCoordinator.IsSafePrEndpoint(baseUrl, out string endpointErr))
            {
                ErrorMessage = endpointErr;
                RefreshBanner();
                return new ContentPrPreflightResponse { Ok = false, Error = endpointErr };
            }
            var payload = TacSimContentPrCoordinator.BuildPreflightRequestPayload(Workspace, baseBranch);
            var resp = await TacSimContentPrCoordinator.RunPreflightAsync(baseUrl, bearerToken, payload);
            TakePreflightResponse(resp);
            return resp;
        }

        public void TakePreflightResponse(ContentPrPreflightResponse resp)
        {
            // `ok` is also false when the check ran and found something to mend.
            bool answered = string.IsNullOrEmpty(resp.Error);
            LastPreflightResult = answered ? resp : null;
            _driftedFiles.Clear();
            ErrorMessage = string.Empty;
            if (!answered)
            {
                ErrorMessage = "Preflight failed: " + resp.Error;
            }
            else if (resp.HasConflicts)
            {
                _driftedFiles.AddRange(resp.Files.FindAll(f => f.Status == "upstream_drift"));
                ErrorMessage = $"Upstream drift detected against {resp.BaseBranch} @ {resp.BaseSha}. {CompareWithBaseHint}";
            }
            else if (!resp.Ok)
            {
                var refused = resp.Files.Find(f => f.Status == "invalid");
                ErrorMessage = $"Preflight refused {refused?.Path}: {refused?.Detail}";
            }
            else
            {
                StatusMessage = $"Preflight clean against {resp.BaseBranch} @ {resp.BaseSha}.";
            }
            RefreshBanner();
        }

        private const string CompareWithBaseHint =
            "This also happens after your own pull request is merged. Click Apply on the Workspace tab to compare your text with what the base branch has now.";

        // The base branch has moved on from the text the edits started from, and the server can read out
        // only the text it was built with. So the refusal carries what the base branch has.
        private void CompareWithBaseBranch()
        {
            var adopted = new List<string>();
            var missed = new List<string>();
            var same = new List<string>();
            for (int i = 0; i < _driftedFiles.Count; i++)
            {
                string id = Workspace.Rebase(_driftedFiles[i].Path, _driftedFiles[i].BaseContent);
                if (id != null && string.Equals(id, SelectedDocumentId, StringComparison.Ordinal))
                    BaselineDocument = TryParseBaselineObject(Workspace.Get(id).BaselinePrettyJson);
                (id == null ? missed : Workspace.RemoveIfUnchanged(id) ? same : adopted).Add(_driftedFiles[i].Path);
            }
            InvalidateWorkspacePrState();
            ErrorMessage = missed.Count > 0
                ? $"Not a staged document: {string.Join(", ", missed)}. If it is a kept -vN copy, switch that off."
                : string.Empty;
            StatusMessage = same.Count > 0
                ? $"The base branch has the same text already, so these are not staged any more: {string.Join(", ", same)}. "
                : string.Empty;
            StatusMessage += adopted.Count > 0
                ? $"Now compared with the base branch: {string.Join(", ", adopted)}. Your text is unchanged. The diff shows as removed what the base branch has and your text has not, so put back what should stay, then click Apply again."
                : string.Empty;
            RefreshAllViews();
        }

        private static JsonNode TryParseBaselineObject(string baselinePrettyJson)
        {
            if (string.IsNullOrWhiteSpace(baselinePrettyJson)) return null;
            try
            {
                var parsed = JsonNode.Parse(baselinePrettyJson);
                return parsed != null && parsed.IsObject ? parsed : null;
            }
            catch
            {
                return null;
            }
        }

        public string BuildCurrentPrBundleJson(string branchSlug = "content-update", string title = "feat(content): Content Studio update")
        {
            return TacSimContentPrCoordinator.BuildOfflineBundleJson(
                Workspace,
                branchSlug,
                title,
                "Authored in Unity Content Studio.",
                "main");
        }

        public EvaluatedAuditReport RunProjectAudit()
        {
            return TacSimIntegrityAuditModel.EvaluateProjectAudit(Catalog, Workspace);
        }

        public List<StudioAuditFinding> FilterProjectAuditFindings(string severity = "all", string pillar = "all", string query = "")
        {
            return TacSimIntegrityAuditModel.FilterFindings(RunProjectAudit(), severity, pillar, query);
        }

        public string ExportProjectAuditMarkdown()
        {
            var audit = RunProjectAudit();
            var dash = RunExecutiveDashboard();
            return TacSimIntegrityAuditModel.FormatAuditMarkdownReport(audit, dash);
        }

        public StudioExecutiveDashboardReport LastExecutiveDashboard { get; private set; }
        public StudioReleaseScorecard LastReleaseScorecard { get; private set; }
        public StudioLiveCommandCenterReport LastLiveCommandCenter { get; private set; }
        public StudioAuthoringBacklogPlan LastAuthoringBacklogPlan { get; private set; }
        public StudioCatalogDomainCoverageReport LastCatalogDomainCoverage { get; private set; }

        public StudioExecutiveDashboardReport RunExecutiveDashboard()
        {
            LastExecutiveDashboard = TacSimStudioHealthDashboardModel.Build(Catalog, Workspace);
            return LastExecutiveDashboard;
        }

        public StudioReleaseScorecard RunReleaseTriageScorecard()
        {
            LastReleaseScorecard = TacSimStudioHealthDashboardModel.BuildTriageQueue(Catalog, Workspace);
            LastExecutiveDashboard = LastReleaseScorecard.Dashboard;
            return LastReleaseScorecard;
        }

        public StudioLiveCommandCenterReport RunLiveCommandCenter()
        {
            LastLiveCommandCenter = TacSimStudioHealthDashboardModel.BuildLiveCommandCenter(Catalog, Workspace);
            LastReleaseScorecard = LastLiveCommandCenter.Scorecard;
            LastExecutiveDashboard = LastReleaseScorecard.Dashboard;
            LastAuthoringBacklogPlan = TacSimStudioHealthDashboardModel.BuildAuthoringBacklogPlan(Catalog, Workspace);
            LastCatalogDomainCoverage = TacSimStudioHealthDashboardModel.AuditCatalogDomainCoverage(Catalog, Workspace);
            return LastLiveCommandCenter;
        }

        public StudioAuthoringBacklogPlan BuildAuthoringBacklogPlan()
        {
            LastAuthoringBacklogPlan = TacSimStudioHealthDashboardModel.BuildAuthoringBacklogPlan(Catalog, Workspace);
            return LastAuthoringBacklogPlan;
        }

        public StudioCatalogDomainCoverageReport AuditCatalogDomainCoverage()
        {
            LastCatalogDomainCoverage = TacSimStudioHealthDashboardModel.AuditCatalogDomainCoverage(Catalog, Workspace);
            return LastCatalogDomainCoverage;
        }

        public StudioLiveOneClickFixResult TriggerLiveCommandCenterOneClickFix()
        {
            var res = TacSimStudioHealthDashboardModel.ExecuteLiveOneClickFix(Catalog, Workspace);
            if (res.Applied && Workspace != null)
            {
                StageBatch(() => StageUpdatedDocs(res.UpdatedDocs));
            }
            LastLiveCommandCenter = res.AfterReport;
            LastReleaseScorecard = res.AfterReport.Scorecard;
            LastExecutiveDashboard = res.AfterReport.Scorecard.Dashboard;
            StatusMessage = res.Summary;
            RefreshBanner();
            return res;
        }

        public string ExportReleaseTriageMarkdown()
        {
            var scorecard = RunReleaseTriageScorecard();
            return scorecard.MarkdownSummary;
        }

        public ulong RequestCheck(bool liveCheck = true)
        {
            if (string.IsNullOrWhiteSpace(SelectedDocumentId) || ActiveDocument == null)
                return 0;
            // A live publish that was never merged differs from the repository without an edit here.
            if (Workspace.Get(SelectedDocumentId) == null && BaselineDocument != null &&
                !string.Equals(ActiveDocument.ToPrettyJson(), BaselineDocument.ToPrettyJson(), StringComparison.Ordinal))
                SyncActiveDocumentWithWorkspace();
            ulong id = RequestCheckForDocument(SelectedDocumentId, ActiveDocument, liveCheck);
            if (id > 0)
            {
                ErrorMessage = string.Empty;
                StatusMessage = $"Checking & signing {SelectedDocumentId}...";
                RefreshBanner();
            }
            return id;
        }

        private ulong RequestCheckForDocument(string documentId, JsonNode doc, bool liveCheck)
        {
            if (string.IsNullOrWhiteSpace(documentId) || doc == null)
                return 0;
            if (_ws == null || !_ws.CanEnqueueOutbound)
            {
                ErrorMessage = "Not connected to server.";
                RefreshBanner();
                return 0;
            }
            PruneExpiredPending(Time.realtimeSinceStartup);
            ulong id = _ws.SendContentStudioInvoke(
                MushProtocol.BuildContentStudioCheckRequest(documentId, doc, liveCheck));
            if (id == 0)
            {
                ErrorMessage = "Document exceeds wire frame limit or client offline.";
                RefreshBanner();
                return 0;
            }
            _pending[id] = new PendingStudioRequest
            {
                Op = PendingOp.Check,
                TargetId = documentId,
                SentAtRealtime = Time.realtimeSinceStartup,
                Revision = Workspace.RevisionOf(documentId),
            };
            return id;
        }

        public ulong RequestPublish()
        {
            if (string.IsNullOrWhiteSpace(SelectedDocumentId) || ActiveDocument == null)
                return 0;
            if (_ws == null || !_ws.CanEnqueueOutbound)
            {
                ErrorMessage = "Not connected to server.";
                RefreshBanner();
                return 0;
            }
            PruneExpiredPending(Time.realtimeSinceStartup);
            ulong id = _ws.SendContentStudioInvoke(
                MushProtocol.BuildContentStudioPublishRequest(SelectedDocumentId, ActiveDocument, _relocateNpcIds));
            if (id == 0)
            {
                ErrorMessage = "Publish payload exceeds wire limit or client offline.";
                RefreshBanner();
                return 0;
            }
            _pending[id] = new PendingStudioRequest
            {
                Op = PendingOp.Publish,
                TargetId = SelectedDocumentId,
                SentAtRealtime = Time.realtimeSinceStartup,
                Revision = Workspace.RevisionOf(SelectedDocumentId),
            };
            ErrorMessage = string.Empty;
            StatusMessage = $"Publishing {SelectedDocumentId} to live world...";
            RefreshBanner();
            return id;
        }

        public ulong RequestAssist(string family, string scope, string brief, JsonNode context)
        {
            if (_ws == null || !_ws.CanEnqueueOutbound)
            {
                ErrorMessage = "Not connected to server.";
                RefreshBanner();
                return 0;
            }
            PruneExpiredPending(Time.realtimeSinceStartup);
            ulong id = _ws.SendContentStudioInvoke(
                MushProtocol.BuildContentStudioAssistRequest(family, scope, brief, context));
            if (id == 0) return 0;
            _pending[id] = new PendingStudioRequest
            {
                Op = PendingOp.Assist,
                TargetId = SelectedDocumentId,
                AssistFamily = family,
                AssistScope = scope,
                AssistEntryId = AssistEntryOf(family),
                SentAtRealtime = Time.realtimeSinceStartup,
            };
            ErrorMessage = string.Empty;
            StatusMessage = $"Running Content Assist ({family}/{scope})...";
            RefreshBanner();
            return id;
        }

        public void PruneExpiredPending(float nowRealtime)
        {
            if (_pending.Count == 0) return;
            List<ulong> stale = null;
            foreach (var kv in _pending)
            {
                float limit = kv.Value.Op == PendingOp.Assist ? PendingAssistTimeoutSec : PendingRequestTimeoutSec;
                if (nowRealtime - kv.Value.SentAtRealtime >= limit)
                {
                    if (stale == null) stale = new List<ulong>();
                    stale.Add(kv.Key);
                }
            }
            if (stale == null) return;
            for (int i = 0; i < stale.Count; i++)
            {
                if (!_pending.TryGetValue(stale[i], out PendingStudioRequest req)) continue;
                _pending.Remove(stale[i]);
                if (req.Side != null)
                {
                    TakeSideRead(req, null, "no answer from the server");
                }
                else if (req.GunPackRead != null)
                {
                    req.GunPackRead(null);
                }
                else if (req.Op != PendingOp.ReadRepository)
                {
                    StatusMessage = string.Empty;
                    ErrorMessage = $"No answer from the server: {req.Op} {req.TargetId}. Try again.";
                    ContinueCheckAll(req, failed: true);
                }
            }
            RefreshBanner();
        }

        // ---- Response Handling ----

        private void HandleInvokeResult(ulong requestId, string service, JsonNode result)
        {
            if (!string.Equals(service, "content_studio", StringComparison.Ordinal))
                return;

            // Without its request, a late reply cannot tell whether the pack was edited meanwhile.
            if (!_pending.TryGetValue(requestId, out PendingStudioRequest req)) return;
            _pending.Remove(requestId);

            if (req.GunPackRead != null)
            {
                req.GunPackRead(result);
                return;
            }
            if (result == null || !result.IsObject)
                return;

            if (req.Side != null)
            {
                TakeSideRead(req, result);
                RefreshBanner();
                return;
            }
            if (req.Op == PendingOp.ReadRepository)
            {
                TakeRepositoryText(req, result);
                return;
            }

            string status = result.Str("status", string.Empty);
            switch (status)
            {
                case "error":
                    ErrorMessage = result.Str("message", "Content Studio request failed.");
                    StatusMessage = string.Empty;
                    break;

                case "catalog":
                    var gunPacks = Catalog.GunPacks;
                    Catalog = ContentStudioCatalog.Parse(result["catalog"]);
                    Catalog.GunPacks.AddRange(gunPacks);
                    Catalog.GunPacksUnread = true;
                    ErrorMessage = string.Empty;
                    StatusMessage = $"Catalog loaded: {Catalog.Packs.Count} packs, {Catalog.Stations.Count} stations, {Catalog.Npcs.Count} NPCs.";
                    OnCatalogUpdated?.Invoke(Catalog);
                    if (string.IsNullOrEmpty(SelectedDocumentId))
                    {
                        var initialPacks = Catalog.FilterPacksForTab(ActiveTab);
                        if (initialPacks.Count > 0 && _ws != null && _ws.CanEnqueueOutbound)
                            RequestRead(initialPacks[0].Id);
                    }
                    ReadGunPacks(Catalog, 0, new List<JsonNode>());
                    break;

                case "document":
                {
                    string docId = result.Str("id", string.Empty);
                    // B-72: drop stale read replies when the user already switched to another document.
                    if (!string.IsNullOrEmpty(_latestReadTargetId) &&
                        !string.IsNullOrEmpty(docId) &&
                        !string.Equals(docId, _latestReadTargetId, StringComparison.Ordinal))
                    {
                        break;
                    }
                    if (Workspace.Get(docId)?.CurrentDoc != null)
                    {
                        // Staged while the read was on its way: the server's text is older.
                        RequestRead(docId);
                        return;
                    }
                    SelectedDocumentId = docId;
                    SelectedRepoPath = result.Str("repo_path", string.Empty);
                    LatchedVersion = LatchedVersionIn(result);
                    IsRetired = result.Bool("retired", false);
                    ActiveDocument = result["content"].IsObject ? result["content"].Clone() : JsonNode.NewObject();
                    BaselineDocument = ActiveDocument.Clone();
                    RequestRepositoryText(docId, BaselineDocument);
                    SelectedEntryId = _pendingEntryFocusId;
                    _pendingEntryFocusId = string.Empty;
                    ComputedDigest = string.Empty;
                    _refusals.Clear();
                    _cascadePacks.Clear();
                    _relocateNpcIds.Clear();
                    RelocateSelectedNpcLive = false;
                    History.Clear();
                    ErrorMessage = string.Empty;
                    StatusMessage = $"Loaded {SelectedRepoPath} ({SelectedDocumentId}).";
                    OnDocumentLoaded?.Invoke(SelectedDocumentId, ActiveDocument);
                    break;
                }

                case "checked":
                {
                    var checkedRefusals = new List<string>();
                    ContentStudioCatalog.ReadStringList(result["refusals"], checkedRefusals);
                    var checkedCascade = new List<CascadePackEntry>();
                    var casArr = result["cascade"].AsArray();
                    if (casArr != null)
                    {
                        for (int i = 0; i < casArr.Count; i++)
                        {
                            var c = casArr[i];
                            if (!c.IsObject) continue;
                            checkedCascade.Add(new CascadePackEntry
                            {
                                Id = c.Str("id", string.Empty),
                                RepoPath = c.Str("repo_path", string.Empty),
                                Version = c.Int("version", 1),
                                Digest = c.Str("digest", string.Empty),
                                Pack = c["pack"].IsObject ? c["pack"].Clone() : null,
                                Baseline = c["baseline"].IsObject ? c["baseline"].Clone() : null,
                            });
                        }
                    }
                    string checkedId = result.Str("id", req.TargetId);
                    string checkedRepo = result.Str("repo_path", SelectedRepoPath);
                    string dig = result.ContainsKey("digest") && !result["digest"].IsNull ? result.Str("digest", string.Empty) : string.Empty;
                    JsonNode signedPack = result["pack"].IsObject ? result["pack"].Clone() : null;
                    if (!Workspace.MarkChecked(checkedId, checkedRepo, signedPack, dig, checkedRefusals, checkedCascade, req.Revision))
                    {
                        ErrorMessage = string.Empty;
                        StatusMessage = $"{checkedId} changed while it was checked, so it is not signed. Check it again.";
                        break;
                    }

                    bool isStaged = Workspace.Get(checkedId) != null;
                    bool isActive = string.Equals(checkedId, SelectedDocumentId, StringComparison.Ordinal);
                    if (isActive)
                    {
                        _refusals.Clear();
                        _refusals.AddRange(checkedRefusals);
                        _cascadePacks.Clear();
                        if (isStaged) _cascadePacks.AddRange(checkedCascade);
                        ComputedDigest = dig;
                    }
                    ShowActiveStagedCopy();

                    if (checkedRefusals.Count > 0)
                    {
                        ErrorMessage = $"Validation refused ({checkedRefusals.Count}): {checkedRefusals[0]}";
                        StatusMessage = string.Empty;
                    }
                    else if (!isStaged)
                    {
                        ErrorMessage = string.Empty;
                        StatusMessage = $"{checkedRepo} passed the check. It has no edits, so nothing was staged.";
                    }
                    else
                    {
                        ErrorMessage = string.Empty;
                        string shortDig = dig.Length >= 12 ? dig.Substring(0, 12) + "..." : dig;
                        StatusMessage = string.IsNullOrEmpty(shortDig)
                            ? $"Validated {checkedRepo}."
                            : $"Signed {checkedRepo} (digest {shortDig}).";
                    }
                    break;
                }

                case "published":
                {
                    var pubRefusals = new List<string>();
                    ContentStudioCatalog.ReadStringList(result["refusals"], pubRefusals);
                    string pubId = result.Str("id", req.TargetId);
                    JsonNode pubPack = result["pack"].IsObject ? result["pack"].Clone() : null;
                    bool kept = pubPack != null && !Workspace.MarkPublished(pubId, pubPack, req.Revision);

                    // B-72: only update active editor fields when publish reply matches the selected document.
                    if (string.Equals(pubId, SelectedDocumentId, StringComparison.Ordinal))
                    {
                        _refusals.Clear();
                        _refusals.AddRange(pubRefusals);
                        if (pubPack != null && !kept)
                        {
                            ActiveDocument = pubPack.Clone();
                            ComputedDigest = Workspace.Get(pubId)?.Digest ?? string.Empty;
                        }
                        if (_refusals.Count > 0)
                        {
                            ErrorMessage = $"Publish refused: {_refusals[0]}";
                            StatusMessage = result.Str("summary", string.Empty);
                        }
                        else
                        {
                            ErrorMessage = string.Empty;
                            StatusMessage = result.Str("summary", $"Published {pubId}.") +
                                (kept ? " Your later edits are kept and are not published yet." : string.Empty);
                        }
                    }
                    break;
                }

                case "assisted":
                {
                    bool? applied = string.Equals(req.TargetId, SelectedDocumentId, StringComparison.Ordinal)
                        ? ApplyAssistPatch(req.AssistFamily, req.AssistEntryId, result["patch"])
                        : null;
                    if (applied != true)
                    {
                        StatusMessage = string.Empty;
                        ErrorMessage = applied == null
                            ? $"The Content Assist draft for {req.AssistEntryId} in {req.TargetId} came after that was closed, so it was dropped. Ask again."
                            : $"The Content Assist draft for {req.AssistEntryId} held nothing that this editor can use. Nothing was changed.";
                        break;
                    }
                    string modelName = result.Str("model", "llm");
                    string hash = result.Str("prompt_hash", string.Empty);
                    string shortHash = hash.Length >= 8 ? hash.Substring(0, 8) : hash;
                    ErrorMessage = string.Empty;
                    StatusMessage = $"Content Assist applied ({modelName}, prompt {shortHash}).";
                    break;
                }
            }

            ContinueCheckAll(req, string.Equals(status, "error", StringComparison.Ordinal));
            RefreshAllViews(keepTypedText: !string.Equals(status, "document", StringComparison.Ordinal));
        }

        // A pull request is compared with the repository, which a live publish is not in. The two texts
        // come in two replies, because together they can be too large for one.
        private void RequestRepositoryText(string documentId, JsonNode liveText)
        {
            if (_ws == null || !_ws.CanEnqueueOutbound) return;
            ulong id = _ws.SendContentStudioInvoke(
                MushProtocol.BuildContentStudioReadRequest(RepositoryIdPrefix + documentId));
            if (id == 0) return;
            _pending[id] = new PendingStudioRequest
            {
                Op = PendingOp.ReadRepository,
                TargetId = documentId,
                SentAtRealtime = Time.realtimeSinceStartup,
                Baseline = liveText,
            };
        }

        // An error here means that the repository holds no other text, or that a pull request will be
        // refused and offer the base branch's.
        private void TakeRepositoryText(PendingStudioRequest req, JsonNode result)
        {
            if (result.Str("status", string.Empty) != "document" || !result["content"].IsObject) return;
            string live = req.Baseline.ToPrettyJson();
            var staged = Workspace.Get(req.TargetId);
            if (staged != null && string.Equals(staged.BaselinePrettyJson, live, StringComparison.Ordinal))
            {
                staged.BaselinePrettyJson = result["content"].ToPrettyJson();
                InvalidateWorkspacePrState();
            }
            if (!string.Equals(SelectedDocumentId, req.TargetId, StringComparison.Ordinal) ||
                BaselineDocument == null ||
                !string.Equals(BaselineDocument.ToPrettyJson(), live, StringComparison.Ordinal))
                return;
            BaselineDocument = result["content"].Clone();
            if (staged == null)
            {
                StatusMessage = $"Loaded {SelectedRepoPath} ({SelectedDocumentId}). This is the live text; the repository's differs. Check & Sign stages it.";
                RefreshBanner();
            }
        }

        // Show the staged copy of the open document after a reply changed it, also when it is only a
        // dependent of the pack that was checked.
        private void ShowActiveStagedCopy()
        {
            var staged = Workspace.Get(SelectedDocumentId);
            if (staged == null || staged.CurrentDoc == null) return;
            ActiveDocument = staged.CurrentDoc.Clone();
            ComputedDigest = staged.Digest ?? string.Empty;
        }

        private string AssistEntryOf(string family)
        {
            if (ActiveDocument == null) return string.Empty;
            return (string.Equals(family, "quest", StringComparison.Ordinal)
                ? FindSelectedQuest(TacSimContentStudioModel.ExtractQuestModels(ActiveDocument))?.EntryId
                : FindSelectedNpc(TacSimContentStudioModel.ExtractNpcModels(ActiveDocument))?.EntryId) ?? string.Empty;
        }

        // Apply a draft to the entry it was asked for, which the author may have left for another.
        // Returns whether it held anything to apply, or null when that entry is no longer there.
        private bool? ApplyAssistPatch(string family, string entryId, JsonNode patch)
        {
            if (ActiveDocument == null) return null;
            if (patch == null || !patch.IsObject) return false;
            if (string.Equals(family, "npc", StringComparison.Ordinal))
            {
                var npcs = TacSimContentStudioModel.ExtractNpcModels(ActiveDocument);
                var target = npcs.Find(n => string.Equals(n.EntryId, entryId, StringComparison.Ordinal));
                if (target == null) return null;
                if (!TacSimContentStudioModel.ApplyAssistPatchToNpc(target, patch, Catalog)) return false;
                ApplyDocumentEdit(TacSimContentStudioModel.ApplyNpcModelToDoc(ActiveDocument, target, Catalog));
            }
            else if (string.Equals(family, "quest", StringComparison.Ordinal))
            {
                var quests = TacSimContentStudioModel.ExtractQuestModels(ActiveDocument);
                var target = quests.Find(q => string.Equals(q.EntryId, entryId, StringComparison.Ordinal));
                if (target == null) return null;
                if (!patch.ContainsKey("title") && !patch.ContainsKey("introduction") && !patch.ContainsKey("completion")) return false;
                if (patch.ContainsKey("title")) target.Title = patch.Str("title", target.Title);
                if (patch.ContainsKey("introduction")) target.Introduction = patch.Str("introduction", target.Introduction);
                if (patch.ContainsKey("completion")) target.Completion = patch.Str("completion", target.Completion);
                ApplyDocumentEdit(TacSimContentStudioModel.ApplyQuestModelToDoc(ActiveDocument, target, Catalog));
            }
            return true;
        }

        // ---- Document Mutations & Undo/Redo ----

        public void ApplyDocumentEdit(JsonNode nextDoc)
        {
            if (nextDoc == null || !nextDoc.IsObject) return;
            if (ActiveDocument != null)
                History.Record(ActiveDocument);
            ActiveDocument = nextDoc.Clone();
            ComputedDigest = string.Empty;
            ErrorMessage = string.Empty;
            _refusals.Clear();
            SyncActiveDocumentWithWorkspace();
            OnDocumentEdited?.Invoke(SelectedDocumentId, ActiveDocument);
            RefreshAllViews();
        }

        public bool ApplyRawJsonText(string rawText)
        {
            try
            {
                var parsed = JsonNode.Parse(rawText);
                if (parsed == null || !parsed.IsObject)
                {
                    ErrorMessage = "JSON root must be an object.";
                    RefreshBanner();
                    return false;
                }
                ApplyDocumentEdit(parsed);
                StatusMessage = "Applied raw JSON edits.";
                RefreshBanner();
                return true;
            }
            catch (Exception ex)
            {
                ErrorMessage = $"JSON syntax error: {ex.Message}";
                RefreshBanner();
                return false;
            }
        }

        private void SyncActiveDocumentWithWorkspace()
        {
            if (string.IsNullOrWhiteSpace(SelectedDocumentId) || ActiveDocument == null) return;
            Workspace.StageEdit(SelectedDocumentId, SelectedRepoPath, BaselineDocument, ActiveDocument, LatchedVersion);
            // B-70: a pack that is back at the text it was loaded as is not an edit.
            if (Workspace.RemoveIfUnchanged(SelectedDocumentId)) _cascadePacks.Clear();
            InvalidateWorkspacePrState();
        }

        public void UndoEdit()
        {
            var batch = NextBatch();
            var changed = batch != null ? ChangedSinceBatch(batch) : null;
            if (batch != null && changed.Count == 0)
            {
                UndoBatch(batch);
                return;
            }
            if (batch != null && History.AtBatch)
            {
                if (batch.After.ContainsKey(SelectedDocumentId ?? string.Empty))
                {
                    ErrorMessage = $"Undo cannot take the batch edit back: {string.Join(", ", changed)} changed after it, and the other packs of the batch must go back together with it.";
                    RefreshBanner();
                    return;
                }
                // The batch did not touch the open document, whose own older edits can still go back.
                // The step before it can be another batch, so Undo starts over.
                DropBatchStep();
                StatusMessage = $"Left the last batch edit in place: {string.Join(", ", changed)} changed after it.";
                RefreshAllViews();
                UndoEdit();
                return;
            }
            if (ActiveDocument == null) return;
            var prev = History.Undo(ActiveDocument);
            if (prev == null) return;
            ActiveDocument = prev;
            ComputedDigest = string.Empty;
            SyncActiveDocumentWithWorkspace();
            StatusMessage = "Undid last edit.";
            RefreshAllViews();
        }

        public void RedoEdit()
        {
            if (ActiveDocument == null) return;
            var next = History.Redo(ActiveDocument);
            if (next == null) return;
            ActiveDocument = next;
            ComputedDigest = string.Empty;
            SyncActiveDocumentWithWorkspace();
            StatusMessage = "Redid edit.";
            RefreshAllViews();
        }

        public void ToggleRelocateNpc(string entryId)
        {
            if (string.IsNullOrWhiteSpace(entryId)) return;
            if (_relocateNpcIds.Contains(entryId))
                _relocateNpcIds.Remove(entryId);
            else
                _relocateNpcIds.Add(entryId);
            RelocateSelectedNpcLive = _relocateNpcIds.Contains(entryId);
            RefreshInspector();
        }

        // ---- Structured Form Actions ----

        private StudioNpcModel FindSelectedNpc(List<StudioNpcModel> npcs)
        {
            for (int i = 0; i < npcs.Count; i++)
            {
                if (string.Equals(npcs[i].EntryId, SelectedEntryId, StringComparison.Ordinal))
                    return npcs[i];
            }
            return npcs.Count > 0 ? npcs[0] : null;
        }

        private StudioQuestModel FindSelectedQuest(List<StudioQuestModel> quests)
        {
            for (int i = 0; i < quests.Count; i++)
            {
                if (string.Equals(quests[i].EntryId, SelectedEntryId, StringComparison.Ordinal))
                    return quests[i];
            }
            return quests.Count > 0 ? quests[0] : null;
        }

        public bool TryValidateWorkspacePrSubmission(out string blockReason)
        {
            blockReason = string.Empty;
            if (_prSubmitInFlight)
            {
                blockReason = "A PR submission is already in flight.";
                return false;
            }
            var staged = Workspace.GetAllFiles();
            if (staged.Count == 0)
            {
                blockReason = "No staged files in workspace to open a PR.";
                return false;
            }
            int unsignedCount = 0;
            int refusedCount = 0;
            for (int i = 0; i < staged.Count; i++)
            {
                if (staged[i].Refusals.Count > 0) refusedCount++;
                else if (!staged[i].IsChecked) unsignedCount++;
            }
            if (refusedCount > 0)
            {
                blockReason = $"Resolve {refusedCount} refused file(s) before opening a PR.";
                return false;
            }
            if (unsignedCount > 0)
            {
                blockReason = $"Check & Sign all {unsignedCount} unsigned file(s) before opening a PR.";
                return false;
            }
            var readiness = EvaluateWorkspacePrReadiness();
            if (readiness.BlockCount > 0)
            {
                blockReason = readiness.Gates.Count > 0
                    ? $"PR blocked by readiness gate ({readiness.BlockCount} block(s))."
                    : "PR blocked by readiness gate.";
                for (int i = 0; i < readiness.Gates.Count; i++)
                {
                    if (readiness.Gates[i].Status == "block")
                    {
                        blockReason = $"{readiness.Gates[i].Label}: {readiness.Gates[i].Detail}";
                        break;
                    }
                }
                return false;
            }
            if (!TacSimContentPrCoordinator.IsSafePrEndpoint(PrBaseUrl, out string endpointErr))
            {
                blockReason = endpointErr;
                return false;
            }
            return true;
        }

        private void ApplyActiveInspectorEdits()
        {
            if (ActiveDocument == null && ActiveTab != ContentStudioTab.Workspace) return;
            string a = _fieldAInput != null ? _fieldAInput.text : string.Empty;
            string b = _fieldBInput != null ? _fieldBInput.text : string.Empty;
            string c = _fieldCInput != null ? _fieldCInput.text : string.Empty;
            string body = _bodyInput != null ? _bodyInput.text : string.Empty;

            switch (ActiveTab)
            {
                case ContentStudioTab.Workspace:
                {
                    if (Workspace.Count == 0)
                    {
                        ErrorMessage = "No staged files in workspace to bundle or open a PR.";
                        RefreshBanner();
                        return;
                    }
                    string slug = string.IsNullOrWhiteSpace(a) ? "content-update" : a.Trim();
                    string prTitle = string.IsNullOrWhiteSpace(b) ? "feat(content): Content Studio update" : b.Trim();
                    string token = (c ?? string.Empty).Trim();
                    _workspacePrSlug = slug;
                    _workspacePrTitle = prTitle;
                    _workspacePrToken = token;
                    _workspaceFormDirty = true;
                    if (string.IsNullOrEmpty(token))
                    {
                        GUIUtility.systemCopyBuffer = BuildCurrentPrBundleJson(slug, prTitle);
                        StatusMessage = $"Copied multi-file PR bundle ({Workspace.Count} file(s)) to clipboard. Provide PR token in Field C to submit to {PrBaseUrl}/api/content-studio/pr.";
                        RefreshBanner();
                        return;
                    }
                    if (_driftedFiles.Count > 0)
                    {
                        CompareWithBaseBranch();
                        return;
                    }
                    // B-115: enforce readiness/signing gate, endpoint TLS safety, two-click confirm, and double-click lock.
                    if (!TryValidateWorkspacePrSubmission(out string blockReason))
                    {
                        _prConfirmArmed = false;
                        ErrorMessage = blockReason;
                        RefreshBanner();
                        return;
                    }
                    if (!_prConfirmArmed)
                    {
                        _prConfirmArmed = true;
                        ErrorMessage = string.Empty;
                        StatusMessage = $"PR ready ({Workspace.Count} signed file(s)) -> {PrBaseUrl}/api/content-studio/pr. Click Apply again to confirm.";
                        RefreshBanner();
                        return;
                    }
                    _prConfirmArmed = false;
                    var payload = TacSimContentPrCoordinator.BuildPrRequestPayload(
                        Workspace,
                        slug,
                        prTitle,
                        "Authored in Unity Content Studio.",
                        "main",
                        dryRun: false);
                    StatusMessage = $"Submitting PR ({Workspace.Count} file(s)) to {PrBaseUrl}/api/content-studio/pr...";
                    RefreshBanner();
                    SubmitWorkspacePrAsync(token, payload);
                    return;
                }

                case ContentStudioTab.Npcs:
                {
                    var npcs = TacSimContentStudioModel.ExtractNpcModels(ActiveDocument);
                    var npc = FindSelectedNpc(npcs);
                    if (npc == null) return;
                    npc.Name = a.Trim();
                    npc.RoomPack = b.Trim();
                    npc.Room = c.Trim();
                    npc.Persona = body;
                    var bounds = TacSimContentStudioModel.ValidateNpcBounds(npc);
                    if (bounds.Count > 0)
                    {
                        ErrorMessage = bounds[0];
                        RefreshBanner();
                        return;
                    }
                    SelectedEntryId = npc.EntryId;
                    ApplyDocumentEdit(TacSimContentStudioModel.ApplyNpcModelToDoc(ActiveDocument, npc, Catalog));
                    StatusMessage = $"Updated NPC {npc.Name} ({npc.EntryId}).";
                    RefreshBanner();
                    break;
                }

                case ContentStudioTab.Quests:
                {
                    var quests = TacSimContentStudioModel.ExtractQuestModels(ActiveDocument);
                    var quest = FindSelectedQuest(quests);
                    if (quest == null) return;
                    quest.Title = a.Trim();
                    if (quest.Npc != b.Trim())
                        quest.NpcPack = TacSimContentStudioModel.QuestPackOfNpc(Catalog, b.Trim(), quest.NpcPack);
                    quest.Npc = b.Trim();
                    quest.Destination = c.Trim();
                    quest.Introduction = body;
                    SelectedEntryId = quest.EntryId;
                    ApplyDocumentEdit(TacSimContentStudioModel.ApplyQuestModelToDoc(ActiveDocument, quest, Catalog));
                    StatusMessage = $"Updated Quest {quest.Title} ({quest.EntryId}).";
                    RefreshBanner();
                    break;
                }

                case ContentStudioTab.Components:
                {
                    var shape = TacSimContentStudioModel.DetectComponentDocShape(ActiveDocument);
                    if (shape == ComponentDocShape.GoodsTable)
                    {
                        double price = ParseDoubleOr(b, 100.0);
                        double massKg = ParseDoubleOr(c, 1000.0);
                        var next = TacSimContentStudioModel.UpdateGoodRow(ActiveDocument, SelectedEntryId, row =>
                        {
                            row["label"] = JsonNode.FromString(a.Trim());
                            row["reference_major"] = JsonNode.FromDouble(Math.Max(1.0, price));
                            if (!row["measures"].IsObject) row["measures"] = JsonNode.NewObject();
                            row["measures"]["si.mass_kg"] = JsonNode.FromDouble(Math.Max(1.0, massKg));
                        });
                        ApplyDocumentEdit(next);
                        StatusMessage = $"Updated good {SelectedEntryId}.";
                    }
                    else if (shape == ComponentDocShape.RulesPack && !string.IsNullOrEmpty(SelectedEntryId))
                    {
                        var entry = ActiveDocument["entries"][SelectedEntryId];
                        if (!entry.IsObject) return;
                        var def = entry["def"].IsObject ? entry["def"].Clone() : JsonNode.NewObject();
                        string kind = entry.Str("kind", string.Empty);
                        def["label"] = JsonNode.FromString(a.Trim());
                        if (kind == "weapon")
                        {
                            def["cycle_ms"] = JsonNode.FromLong(Math.Max(1000L, ParseLongOr(b, 6000L)));
                            def["heat_per_shot"] = JsonNode.FromLong(Math.Max(0L, ParseLongOr(c, 0L)));
                        }
                        else if (kind == "ammunition")
                        {
                            def["damage"] = JsonNode.FromLong(Math.Max(1L, ParseLongOr(b, 20L)));
                            def["count_per_load"] = JsonNode.FromLong(Math.Max(1L, ParseLongOr(c, 40L)));
                        }
                        else if (kind == "sensor")
                        {
                            def["max_range_cells"] = JsonNode.FromLong(Math.Max(1L, ParseLongOr(b, 60L)));
                            def["max_attenuation"] = JsonNode.FromLong(Math.Max(0L, ParseLongOr(c, 40L)));
                        }
                        if (!string.IsNullOrEmpty(body))
                            def["note"] = JsonNode.FromString(body);
                        ApplyDocumentEdit(TacSimContentStudioModel.UpdateRulesPackEntryDef(ActiveDocument, SelectedEntryId, def));
                        StatusMessage = $"Updated {kind} {SelectedEntryId}.";
                    }
                    RefreshBanner();
                    break;
                }

                case ContentStudioTab.Stations:
                case ContentStudioTab.Corridor:
                {
                    if (string.IsNullOrEmpty(SelectedEntryId) || !ActiveDocument["entries"].IsObject) return;
                    var entry = ActiveDocument["entries"][SelectedEntryId];
                    if (!entry.IsObject) return;
                    string kind = entry.Str("kind", string.Empty);
                    if (kind == "body")
                    {
                        ErrorMessage = "JPL Horizons ephemeris bodies are read-only.";
                        RefreshBanner();
                        return;
                    }
                    var def = entry["def"].IsObject ? entry["def"].Clone() : JsonNode.NewObject();
                    if (kind == "room")
                    {
                        def["name"] = JsonNode.FromString(a.Trim());
                        def["short_desc"] = JsonNode.FromString(b.Trim());
                        if (!string.IsNullOrWhiteSpace(c))
                            def = TacSimContentStudioModel.UpsertRoomDetail(def, c.Trim(), body);
                        else
                            def["desc"] = JsonNode.FromString(body);
                    }
                    else if (kind == "port")
                    {
                        def["venue"] = JsonNode.FromString(a.Trim());
                        def["location"] = JsonNode.FromString(b.Trim());
                        def["area"] = JsonNode.FromString(c.Trim());
                    }
                    else
                    {
                        def["label"] = JsonNode.FromString(a.Trim());
                    }
                    ApplyDocumentEdit(TacSimContentStudioModel.UpdateRulesPackEntryDef(ActiveDocument, SelectedEntryId, def));
                    StatusMessage = $"Updated {kind} {SelectedEntryId}.";
                    RefreshBanner();
                    break;
                }
            }
        }

        public void TakePrResponse(ContentPrResponse resp)
        {
            _driftedFiles.Clear();
            _driftedFiles.AddRange(resp.DriftedFiles);
            if (!resp.Ok)
            {
                ErrorMessage = "PR submission failed: " + resp.Error +
                    (_driftedFiles.Count > 0 ? " " + CompareWithBaseHint : string.Empty);
                StatusMessage = string.Empty;
            }
            else
            {
                ErrorMessage = string.Empty;
                LastPrBranch = resp.Branch;
                LastPrUrl = resp.PrUrl;
                StatusMessage = !string.IsNullOrEmpty(resp.PrUrl)
                    ? $"Opened PR on {resp.Branch}: {resp.PrUrl}"
                    : $"Committed {resp.FilesChanged.Count} file(s) to branch {resp.Branch} ({resp.CommitSha}).";
            }
        }

        private async void SubmitWorkspacePrAsync(string token, JsonNode payload)
        {
            if (_prSubmitInFlight) return;
            _prSubmitInFlight = true;
            if (_applyFieldBtn != null) _applyFieldBtn.interactable = false;
            try
            {
                TakePrResponse(await TacSimContentPrCoordinator.SubmitPrAsync(PrBaseUrl, token, payload));
            }
            catch (Exception ex)
            {
                ErrorMessage = "PR coordinator error: " + ex.Message;
            }
            finally
            {
                _prSubmitInFlight = false;
                if (_applyFieldBtn != null) _applyFieldBtn.interactable = true;
                RefreshBanner();
            }
        }

        private void AddEntryForActiveTab()
        {
            if (ActiveDocument == null) return;
            switch (ActiveTab)
            {
                case ContentStudioTab.Stations:
                    if (_stationLayoutView != null)
                        _stationLayoutView.TriggerAddRoom();
                    return;

                case ContentStudioTab.Npcs:
                {
                    string entryId = TacSimContentStudioModel.NextUniqueEntryId(ActiveDocument, "npc", "specialist");
                    string slug = entryId.StartsWith("npc.", StringComparison.Ordinal) ? entryId.Substring(4) : entryId;
                    var npc = new StudioNpcModel
                    {
                        Slug = slug,
                        EntryId = entryId,
                        Name = "New Corridor Specialist",
                        Tier = "minor",
                        RoomPack = "neighborhood.ceres_freeport",
                        Room = "room.c10_slack_line",
                        Persona = "Practical corridor hand with steady nerves and clean logbooks.",
                        Background = "Worked Freeport drydocks and Belt hauler maintenance watches.",
                        SpeechStyle = "Clipped, direct, and unhurried.",
                        Role = "station",
                    };
                    npc.Goals.Add("Keep the watch bill square and hulls sealed.");
                    npc.Knows.Add("Ceres Freeport berth schedules and repair yards.");
                    npc.DoesNotKnow.Add("Classified fleet cipher keys.");
                    npc.Fallback.Add("Check back after the watch bell clears.");
                    npc.Tags.Add("corridor_trade");
                    npc.Tags.Add("port_ceres");
                    SelectedEntryId = npc.EntryId;
                    ApplyDocumentEdit(TacSimContentStudioModel.ApplyNpcModelToDoc(ActiveDocument, npc, Catalog));
                    StatusMessage = $"Added NPC {npc.EntryId}.";
                    break;
                }

                case ContentStudioTab.Quests:
                {
                    string entryId = TacSimContentStudioModel.NextUniqueEntryId(ActiveDocument, "quest", "quest");
                    var quest = new StudioQuestModel
                    {
                        EntryId = entryId,
                        Title = "New Corridor Invitation",
                        Npc = "npc.oduya",
                        NpcPack = "neighborhood.ceres_freeport",
                        Destination = "ceres",
                        Introduction = "If this piece of corridor work suits your schedule, bring the record back to my desk.",
                        Completion = "The captain completed the work and returned to account for it.",
                    };
                    quest.Checkpoints.Add(new StudioQuestCheckpoint
                    {
                        Id = "step_1",
                        Title = "Check the Registry desk",
                        RoomPack = "neighborhood.ceres_freeport",
                        RoomEntry = "room.c05_registry",
                        Detail = "hull registry board",
                        Instructions = "Visit the Registry desk and verify your standing.",
                    });
                    SelectedEntryId = quest.EntryId;
                    ApplyDocumentEdit(TacSimContentStudioModel.ApplyQuestModelToDoc(ActiveDocument, quest, Catalog));
                    StatusMessage = $"Added Quest {quest.EntryId}.";
                    break;
                }

                case ContentStudioTab.Components:
                {
                    if (_componentStudioView != null)
                        _componentStudioView.TriggerDuplicateActiveEntry();
                    return;
                }

                case ContentStudioTab.Corridor:
                {
                    if (!string.IsNullOrEmpty(SelectedEntryId) && ActiveDocument["entries"].IsObject)
                    {
                        var entry = ActiveDocument["entries"][SelectedEntryId];
                        if (entry.IsObject && entry.Str("kind", string.Empty) == "port")
                        {
                            var nextDef = TacSimContentStudioModel.AddPortOrg(entry["def"]);
                            ApplyDocumentEdit(TacSimContentStudioModel.UpdateRulesPackEntryDef(ActiveDocument, SelectedEntryId, nextDef));
                            StatusMessage = $"Added organization to port {SelectedEntryId}.";
                        }
                    }
                    break;
                }
            }
            RefreshAllViews();
        }

        // ---- UI Construction ----

        public void BuildStudioUi()
        {
            if (_windowRoot != null) return;
            _font = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "DejaVu Sans", "Arial" }, 13);

            var canvasGo = new GameObject("ContentStudioCanvas");
            canvasGo.transform.SetParent(transform, false);
            _canvas = canvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = SortingOrderHiddenBehindLogin;
            canvasGo.AddComponent<CanvasScaler>();
            canvasGo.AddComponent<GraphicRaycaster>();

            _windowRoot = CreatePanel(
                canvasGo.transform,
                "ContentStudioWindow",
                new Vector2(0.04f, 0.05f),
                new Vector2(0.96f, 0.95f),
                Vector2.zero,
                Vector2.zero,
                new Color(0.03f, 0.05f, 0.09f, 0.975f),
                TacSimUiTheme.ChromeKind.Panel);

            // Top accent line
            CreatePanel(_windowRoot.transform, "TopAccent", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -3f), Vector2.zero, new Color(0.32f, 0.84f, 0.96f, 0.95f));

            // Title bar
            var titleText = CreateText(_windowRoot.transform, "CONTENT STUDIO [Shift+F8]  —  STATION, NPC, SHIP, UNIT & SOURCE WORKBENCH", 16, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.55f, 0.92f, 1f));
            SetRect(titleText.rectTransform, new Vector2(0f, 1f), new Vector2(0.78f, 1f), new Vector2(14f, -36f), new Vector2(0f, -6f));

            var closeBtn = CreateButton(_windowRoot.transform, "Close [Esc]", new Color(0.45f, 0.16f, 0.18f), () => SetStudioOpen(false));
            SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-116f, -34f), new Vector2(-12f, -8f));

            _preview3DBtn = CreateButton(_windowRoot.transform, "3D: Off", new Color(0.18f, 0.28f, 0.42f), Toggle3DPreview);
            SetRect(_preview3DBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-216f, -34f), new Vector2(-122f, -8f));
            _preview3DBtnLabel = _preview3DBtn.GetComponentInChildren<Text>();

            _wizardBtn = CreateButton(_windowRoot.transform, "New Wizard", new Color(0.16f, 0.36f, 0.24f), OpenWizardForm);
            SetRect(_wizardBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-380f, -34f), new Vector2(-222f, -8f));
            _wizardBtnLabel = _wizardBtn.GetComponentInChildren<Text>();

            // Sub-tab bar
            var tabBar = CreatePanel(_windowRoot.transform, "SubTabBar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -70f), new Vector2(-12f, -40f), Color.clear);
            string[] tabLabels = { "Stations", "NPCs & Cast", "Quests", "Ships & Units", "Looks & Dolls", "Components", "Corridor", "Workspace" };
            float tabW = 1f / tabLabels.Length;
            _tabImages.Clear();
            for (int i = 0; i < tabLabels.Length; i++)
            {
                ContentStudioTab captured = (ContentStudioTab)i;
                var btn = CreateButton(tabBar.transform, tabLabels[i], new Color(0.11f, 0.16f, 0.24f), () => SelectTab(captured), tintViaColorBlock: false);
                SetRect(btn.GetComponent<RectTransform>(), new Vector2(i * tabW, 0f), new Vector2((i + 1) * tabW, 1f), new Vector2(2f, 0f), new Vector2(-2f, 0f));
                _tabImages.Add(btn.GetComponent<Image>());
            }

            // Action toolbar
            var toolBar = CreatePanel(_windowRoot.transform, "ActionToolbar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -106f), new Vector2(-12f, -74f), new Color(0.06f, 0.09f, 0.14f, 0.92f), TacSimUiTheme.ChromeKind.Card);
            _docHeaderText = CreateText(toolBar.transform, "No document loaded", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.84f, 0.9f, 0.96f));
            SetRect(_docHeaderText.rectTransform, new Vector2(0f, 0f), new Vector2(0.42f, 1f), new Vector2(10f, 0f), Vector2.zero);

            var refreshBtn = CreateButton(toolBar.transform, "Refresh", new Color(0.14f, 0.22f, 0.30f), () => RequestCatalog());
            SetRect(refreshBtn.GetComponent<RectTransform>(), new Vector2(0.43f, 0.12f), new Vector2(0.51f, 0.88f), Vector2.zero, Vector2.zero);

            _undoBtn = CreateButton(toolBar.transform, "Undo", new Color(0.14f, 0.20f, 0.28f), UndoEdit);
            SetRect(_undoBtn.GetComponent<RectTransform>(), new Vector2(0.515f, 0.12f), new Vector2(0.575f, 0.88f), Vector2.zero, Vector2.zero);

            _redoBtn = CreateButton(toolBar.transform, "Redo", new Color(0.14f, 0.20f, 0.28f), RedoEdit);
            SetRect(_redoBtn.GetComponent<RectTransform>(), new Vector2(0.58f, 0.12f), new Vector2(0.64f, 0.88f), Vector2.zero, Vector2.zero);

            _checkBtn = CreateButton(toolBar.transform, "Check & Sign", new Color(0.16f, 0.34f, 0.44f), () => RequestCheck(true));
            SetRect(_checkBtn.GetComponent<RectTransform>(), new Vector2(0.645f, 0.12f), new Vector2(0.755f, 0.88f), Vector2.zero, Vector2.zero);

            _publishBtn = CreateButton(toolBar.transform, "Publish Live", new Color(0.16f, 0.42f, 0.28f), () => RequestPublish(), accent: true);
            SetRect(_publishBtn.GetComponent<RectTransform>(), new Vector2(0.76f, 0.12f), new Vector2(0.88f, 0.88f), Vector2.zero, Vector2.zero);

            _rawToggleBtn = CreateButton(toolBar.transform, "Raw JSON", new Color(0.20f, 0.18f, 0.28f), () => SetRawJsonVisible(!ShowRawJson));
            SetRect(_rawToggleBtn.GetComponent<RectTransform>(), new Vector2(0.885f, 0.12f), new Vector2(0.992f, 0.88f), Vector2.zero, Vector2.zero);

            // Status / Refusal banner
            var bannerPanel = CreatePanel(_windowRoot.transform, "Banner", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -138f), new Vector2(-12f, -110f), new Color(0.07f, 0.11f, 0.16f, 0.9f), TacSimUiTheme.ChromeKind.Card);
            _bannerText = CreateText(bannerPanel.transform, "Ready.", 12, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.74f, 0.92f, 0.78f));
            SetRect(_bannerText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-10f, 0f));

            // Main body split: Left (packs + entries), Right (inspector / raw JSON)
            var bodyRoot = CreatePanel(_windowRoot.transform, "BodySplit", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(12f, 12f), new Vector2(-12f, -144f), Color.clear);

            // Left column top: Pack selector list
            var packPane = CreatePanel(bodyRoot.transform, "PackPane", new Vector2(0f, 0.52f), new Vector2(0.28f, 1f), Vector2.zero, new Vector2(-6f, 0f), new Color(0.05f, 0.08f, 0.13f, 0.92f), TacSimUiTheme.ChromeKind.Card);
            var packHdr = CreateText(packPane.transform, "DOCUMENTS / PACKS", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.6f, 0.8f, 0.96f));
            SetRect(packHdr.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -24f), new Vector2(-8f, -4f));
            _packPane = packPane.GetComponent<RectTransform>();
            _packList = CreateScrollList(packPane.transform, "PackList", -26f, id => RequestRead(id));

            // Left column bottom: Entry list inside active document
            var entryPane = CreatePanel(bodyRoot.transform, "EntryPane", new Vector2(0f, 0f), new Vector2(0.28f, 0.50f), Vector2.zero, new Vector2(-6f, 0f), new Color(0.05f, 0.08f, 0.13f, 0.92f), TacSimUiTheme.ChromeKind.Card);
            var entryHdr = CreateText(entryPane.transform, "ENTRIES IN DOCUMENT", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.6f, 0.8f, 0.96f));
            SetRect(entryHdr.rectTransform, new Vector2(0f, 1f), new Vector2(0.66f, 1f), new Vector2(8f, -26f), new Vector2(0f, -4f));
            _addEntryBtn = CreateButton(entryPane.transform, "Add Entry", new Color(0.14f, 0.30f, 0.22f), AddEntryForActiveTab);
            SetRect(_addEntryBtn.GetComponent<RectTransform>(), new Vector2(0.66f, 1f), new Vector2(1f, 1f), new Vector2(0f, -26f), new Vector2(-6f, -4f));
            _addEntryBtnLabel = _addEntryBtn.GetComponentInChildren<Text>();
            _entryPane = entryPane.GetComponent<RectTransform>();
            _entryList = CreateScrollList(entryPane.transform, "EntryList", -28f, SelectEntry);

            // Left column, below the lists while the 3D preview is on
            _preview3DPane = CreatePanel(bodyRoot.transform, "Preview3DPane", new Vector2(0f, 0f), new Vector2(0.28f, 0.34f), Vector2.zero, new Vector2(-6f, 0f), new Color(0.05f, 0.08f, 0.13f, 0.92f), TacSimUiTheme.ChromeKind.Card);
            var previewGo = new GameObject("Preview3DImage");
            previewGo.transform.SetParent(_preview3DPane.transform, false);
            SetRect(previewGo.AddComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(6f, 6f), new Vector2(-6f, -6f));
            _preview3DImage = previewGo.AddComponent<RawImage>();
            _preview3DPane.SetActive(false);

            // Right column: Inspector & Raw JSON
            var rightPane = CreatePanel(bodyRoot.transform, "RightPane", new Vector2(0.285f, 0f), new Vector2(1f, 1f), new Vector2(4f, 0f), Vector2.zero, new Color(0.05f, 0.08f, 0.13f, 0.92f), TacSimUiTheme.ChromeKind.Card);

            _structuredPanel = CreatePanel(rightPane.transform, "StructuredInspector", Vector2.zero, Vector2.one, new Vector2(10f, 10f), new Vector2(-10f, -10f), Color.clear);

            _inspectorTitleText = CreateText(_structuredPanel.transform, "Select a document and entry to inspect.", 14, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.88f, 0.94f, 1f));
            SetRect(_inspectorTitleText.rectTransform, new Vector2(0f, 1f), new Vector2(0.72f, 1f), new Vector2(0f, -28f), Vector2.zero);

            _relocateToggleBtn = CreateButton(_structuredPanel.transform, "Relocate Live: Off", new Color(0.18f, 0.22f, 0.30f), () => ToggleRelocateNpc(SelectedEntryId));
            SetRect(_relocateToggleBtn.GetComponent<RectTransform>(), new Vector2(0.73f, 1f), new Vector2(1f, 1f), new Vector2(0f, -28f), Vector2.zero);
            _relocateToggleLabel = _relocateToggleBtn.GetComponentInChildren<Text>();

            // The way back from the form to the view that its `Form` button hid
            _showVisualsBtn = CreateButton(_structuredPanel.transform, "Graph View", new Color(0.20f, 0.24f, 0.34f), () =>
            {
                if (ActiveTab == ContentStudioTab.Corridor) SetCorridorVisualsVisible(true);
                else SetQuestNpcGraphVisible(true);
            });
            SetRect(_showVisualsBtn.GetComponent<RectTransform>(), new Vector2(0.51f, 1f), new Vector2(0.72f, 1f), new Vector2(0f, -28f), Vector2.zero);
            _showVisualsLabel = _showVisualsBtn.GetComponentInChildren<Text>();

            // Summary / live calculator / DAG / digest box
            var summaryBox = CreatePanel(_structuredPanel.transform, "SummaryBox", new Vector2(0f, 0.68f), new Vector2(1f, 1f), new Vector2(0f, 4f), new Vector2(0f, -34f), new Color(0.03f, 0.05f, 0.09f, 0.94f), TacSimUiTheme.ChromeKind.Input);
            _inspectorSummaryText = CreateText(summaryBox.transform, string.Empty, 12, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.78f, 0.88f, 0.96f));
            SetRect(_inspectorSummaryText.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 6f), new Vector2(-8f, -6f));

            // 3 compact single-line fields + 1 multiline body editor
            _fieldALabel = CreateText(_structuredPanel.transform, "Field A", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.65f, 0.78f, 0.90f));
            SetRect(_fieldALabel.rectTransform, new Vector2(0f, 0.60f), new Vector2(0.32f, 0.66f), Vector2.zero, Vector2.zero);
            _fieldAInput = CreateInputField(_structuredPanel.transform, "FieldAInput", string.Empty, false);
            SetRect(_fieldAInput.GetComponent<RectTransform>(), new Vector2(0f, 0.53f), new Vector2(0.32f, 0.60f), Vector2.zero, Vector2.zero);
            _fieldAInput.onValueChanged.AddListener(v =>
            {
                if (ActiveTab == ContentStudioTab.Workspace) { _workspacePrSlug = v ?? string.Empty; _workspaceFormDirty = true; _prConfirmArmed = false; }
            });

            _fieldBLabel = CreateText(_structuredPanel.transform, "Field B", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.65f, 0.78f, 0.90f));
            SetRect(_fieldBLabel.rectTransform, new Vector2(0.34f, 0.60f), new Vector2(0.66f, 0.66f), Vector2.zero, Vector2.zero);
            _fieldBInput = CreateInputField(_structuredPanel.transform, "FieldBInput", string.Empty, false);
            SetRect(_fieldBInput.GetComponent<RectTransform>(), new Vector2(0.34f, 0.53f), new Vector2(0.66f, 0.60f), Vector2.zero, Vector2.zero);
            _fieldBInput.onValueChanged.AddListener(v =>
            {
                if (ActiveTab == ContentStudioTab.Workspace) { _workspacePrTitle = v ?? string.Empty; _workspaceFormDirty = true; _prConfirmArmed = false; }
            });

            _fieldCLabel = CreateText(_structuredPanel.transform, "Field C", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.65f, 0.78f, 0.90f));
            SetRect(_fieldCLabel.rectTransform, new Vector2(0.68f, 0.60f), new Vector2(1f, 0.66f), Vector2.zero, Vector2.zero);
            _fieldCInput = CreateInputField(_structuredPanel.transform, "FieldCInput", string.Empty, false);
            SetRect(_fieldCInput.GetComponent<RectTransform>(), new Vector2(0.68f, 0.53f), new Vector2(1f, 0.60f), Vector2.zero, Vector2.zero);
            _fieldCInput.onValueChanged.AddListener(v =>
            {
                if (ActiveTab == ContentStudioTab.Workspace) { _workspacePrToken = v ?? string.Empty; _workspaceFormDirty = true; _prConfirmArmed = false; }
            });

            _bodyLabel = CreateText(_structuredPanel.transform, "Prose / Persona / Description", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.65f, 0.78f, 0.90f));
            SetRect(_bodyLabel.rectTransform, new Vector2(0f, 0.46f), new Vector2(0.65f, 0.52f), Vector2.zero, Vector2.zero);

            _applyFieldBtn = CreateButton(_structuredPanel.transform, "Apply Structured Edits", new Color(0.16f, 0.36f, 0.46f), ApplyActiveInspectorEdits);
            SetRect(_applyFieldBtn.GetComponent<RectTransform>(), new Vector2(0.66f, 0.465f), new Vector2(1f, 0.52f), Vector2.zero, Vector2.zero);

            _bodyInput = CreateInputField(_structuredPanel.transform, "BodyInput", string.Empty, true);
            SetRect(_bodyInput.GetComponent<RectTransform>(), new Vector2(0f, 0.12f), new Vector2(1f, 0.455f), Vector2.zero, Vector2.zero);

            // LLM Assist bar at bottom of inspector
            _assistBriefInput = CreateInputField(_structuredPanel.transform, "AssistBriefInput", "Describe an NPC or quest change for LLM Assist...", false);
            SetRect(_assistBriefInput.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0.76f, 0.095f), Vector2.zero, Vector2.zero);
            _assistBtn = CreateButton(_structuredPanel.transform, "LLM Assist Draft", new Color(0.28f, 0.22f, 0.46f), TriggerActiveAssist);
            SetRect(_assistBtn.GetComponent<RectTransform>(), new Vector2(0.775f, 0f), new Vector2(1f, 0.095f), Vector2.zero, Vector2.zero);

            // In the place of the assist bar on the Workspace tab, for the file whose diff is shown
            _revertBtn = CreateButton(_structuredPanel.transform, "Revert File", new Color(0.40f, 0.30f, 0.14f), AskRevertStagedFile);
            SetRect(_revertBtn.GetComponent<RectTransform>(), new Vector2(0.54f, 0f), new Vector2(0.76f, 0.095f), Vector2.zero, Vector2.zero);
            _revertBtnLabel = _revertBtn.GetComponentInChildren<Text>();
            _unstageBtn = CreateButton(_structuredPanel.transform, "Unstage File", new Color(0.45f, 0.16f, 0.18f), AskUnstageFile);
            SetRect(_unstageBtn.GetComponent<RectTransform>(), new Vector2(0.775f, 0f), new Vector2(1f, 0.095f), Vector2.zero, Vector2.zero);
            _unstageBtnLabel = _unstageBtn.GetComponentInChildren<Text>();
            _checkAllBtn = CreateButton(_structuredPanel.transform, "Check & Sign All", new Color(0.16f, 0.34f, 0.44f), () => RequestCheckAllStaged());
            SetRect(_checkAllBtn.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0.30f, 0.095f), Vector2.zero, Vector2.zero);

            // Raw JSON panel
            _rawJsonPanel = CreatePanel(rightPane.transform, "RawJsonPanel", Vector2.zero, Vector2.one, new Vector2(10f, 10f), new Vector2(-10f, -10f), Color.clear);
            var rawHdr = CreateText(_rawJsonPanel.transform, "CANONICAL PACK / TABLE JSON", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.7f, 0.88f, 1f));
            SetRect(rawHdr.rectTransform, new Vector2(0f, 1f), new Vector2(0.65f, 1f), new Vector2(0f, -26f), Vector2.zero);
            var applyRawBtn = CreateButton(_rawJsonPanel.transform, "Apply Raw JSON", new Color(0.16f, 0.36f, 0.46f), () => ApplyRawJsonText(_rawJsonInput != null ? _rawJsonInput.text : string.Empty));
            SetRect(applyRawBtn.GetComponent<RectTransform>(), new Vector2(0.68f, 1f), new Vector2(0.84f, 1f), new Vector2(0f, -26f), Vector2.zero);
            var copyRawBtn = CreateButton(_rawJsonPanel.transform, "Copy JSON", new Color(0.18f, 0.24f, 0.34f), CopyActiveJsonToClipboard);
            SetRect(copyRawBtn.GetComponent<RectTransform>(), new Vector2(0.85f, 1f), new Vector2(1f, 1f), new Vector2(0f, -26f), Vector2.zero);

            _rawJsonInput = CreateInputField(_rawJsonPanel.transform, "RawJsonInput", "{}", true);
            SetRect(_rawJsonInput.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, Vector2.zero, new Vector2(0f, -32f));
            _rawJsonPanel.SetActive(false);

            // Visual 2D Station Blueprint View (mounted inside rightPane when Stations tab is active)
            _stationLayoutView = new TacSimStationLayoutView(
                rightPane.transform,
                _font,
                (updatedDoc, msg) =>
                {
                    ApplyDocumentEdit(updatedDoc);
                    StatusMessage = msg;
                    RefreshBanner();
                },
                (roomId) =>
                {
                    SelectedEntryId = roomId;
                    RefreshEntryList();
                },
                (packId, repoPath, companionDoc, baseline, msg) =>
                {
                    int? latched = Catalog.Packs.Find(p => string.Equals(p.Id, packId, StringComparison.Ordinal))?.LatchedVersion;
                    Workspace.StageEdit(packId, repoPath, baseline, companionDoc, latched);
                    Workspace.RemoveIfUnchanged(packId);
                    InvalidateWorkspacePrState();
                    StatusMessage = msg;
                    RefreshBanner();
                },
                Workspace.Get);

            // Visual Ship & Combat Unit Designer View (mounted inside rightPane when Units tab is active)
            _unitDesignerView = new TacSimUnitDesignerView(
                rightPane.transform,
                _font,
                (updatedDoc, msg) =>
                {
                    ApplyDocumentEdit(updatedDoc);
                    StatusMessage = msg;
                    RefreshBanner();
                });

            // Visual Unit Look & Paper-Doll Pixel Painter View (Looks tab)
            _lookStudioView = new TacSimLookStudioView(
                rightPane.transform,
                _font,
                (updatedDoc, msg) =>
                {
                    ApplyDocumentEdit(updatedDoc);
                    StatusMessage = msg;
                    RefreshBanner();
                });

            // Visual Component, Ballistics, Space Mount/Fit & Industry BOM View (Components tab)
            _componentStudioView = new TacSimComponentStudioView(
                rightPane.transform,
                _font,
                (updatedDoc, msg) =>
                {
                    ApplyDocumentEdit(updatedDoc);
                    StatusMessage = msg;
                    RefreshBanner();
                },
                (entryId) =>
                {
                    SelectedEntryId = entryId;
                    RefreshEntryList();
                    RefreshInspector();
                });

            // Visual Quest DAG & NPC Station Roster Network View (Quests / NPCs tabs)
            _questNpcView = new TacSimQuestNpcView(
                rightPane.transform,
                _font,
                (updatedDoc, msg) =>
                {
                    ApplyDocumentEdit(updatedDoc);
                    StatusMessage = msg;
                    RefreshBanner();
                },
                (entryId) =>
                {
                    SelectedEntryId = entryId;
                    RefreshEntryList();
                    RefreshInspector();
                },
                () => SetQuestNpcGraphVisible(false));

            // Visual Solar Corridor Map, Arbitrage Matrix & 4x4 Claim Heatmap (Corridor tab)
            _corridorView = new TacSimCorridorView(
                rightPane.transform,
                _font,
                (updatedDoc, msg) =>
                {
                    ApplyDocumentEdit(updatedDoc);
                    StatusMessage = msg;
                    RefreshBanner();
                },
                (entryId) =>
                {
                    SelectedEntryId = entryId;
                    RefreshEntryList();
                    RefreshInspector();
                },
                () => SetCorridorVisualsVisible(false));

            BuildWizardForm(rightPane.transform);

            _windowRoot.SetActive(false);
            RefreshAllViews();
        }

        private void TriggerActiveAssist()
        {
            string brief = _assistBriefInput != null ? _assistBriefInput.text : string.Empty;
            if (string.IsNullOrWhiteSpace(brief))
            {
                ErrorMessage = "Enter a brief before running LLM Assist.";
                RefreshBanner();
                return;
            }
            string family = ActiveTab == ContentStudioTab.Quests ? "quest" : "npc";
            var ctx = JsonNode.NewObject();
            ctx["entry_id"] = JsonNode.FromString(SelectedEntryId ?? string.Empty);
            ctx["pack_id"] = JsonNode.FromString(SelectedDocumentId ?? string.Empty);
            RequestAssist(family, "full", brief.Trim(), ctx);
        }

        private void CopyActiveJsonToClipboard()
        {
            if (ActiveDocument == null) return;
            GUIUtility.systemCopyBuffer = ActiveDocument.ToPrettyJson() + "\n";
            StatusMessage = $"Copied canonical JSON for {SelectedRepoPath} to clipboard.";
            RefreshBanner();
        }

        // ---- UI Refresh ----

        /// <summary>
        /// Refresh everything shown. With <paramref name="keepTypedText"/>, for a server reply that the
        /// author did not wait for, text typed in a field but not applied yet stays in it.
        /// </summary>
        private void RefreshAllViews(bool keepTypedText = false)
        {
            _keepTypedText = keepTypedText;
            RefreshTabsAndToolbar();
            RefreshBanner();
            RefreshPackList();
            RefreshEntryList();
            UpdateRightPaneVisibility();
            RefreshInspector();
            Sync3DPreview();
            if (ShowRawJson && _rawJsonInput != null && ActiveDocument != null)
                ShowFieldText(_rawJsonInput, SelectedDocumentId, ActiveDocument.ToPrettyJson());
            _keepTypedText = false;
        }

        // What each input was last given and for which entry, to tell typed text from shown text.
        private readonly Dictionary<InputField, (string subject, string text)> _shownFieldText =
            new Dictionary<InputField, (string subject, string text)>();
        private bool _keepTypedText;

        private void ShowFieldText(InputField field, string subject, string text)
        {
            if (field == null) return;
            bool typed = _keepTypedText &&
                _shownFieldText.TryGetValue(field, out var shown) &&
                string.Equals(shown.subject, subject, StringComparison.Ordinal) &&
                !string.Equals(shown.text, field.text, StringComparison.Ordinal);
            _shownFieldText[field] = (subject, text ?? string.Empty);
            if (!typed)
                field.SetTextWithoutNotify(text ?? string.Empty);
        }

        private void RefreshTabsAndToolbar()
        {
            for (int i = 0; i < _tabImages.Count; i++)
            {
                bool active = (int)ActiveTab == i;
                _tabImages[i].color = active
                    ? new Color(0.16f, 0.42f, 0.56f, 1f)
                    : new Color(0.10f, 0.14f, 0.21f, 1f);
            }
            if (_docHeaderText != null)
            {
                if (string.IsNullOrEmpty(SelectedDocumentId))
                {
                    _docHeaderText.text = $"Workspace: {Workspace.Count} staged file(s)";
                }
                else
                {
                    string latch = LatchedVersion.HasValue ? $" [Live v{LatchedVersion.Value}]" : string.Empty;
                    string ret = IsRetired ? " [RETIRED]" : string.Empty;
                    string staged = Workspace.Get(SelectedDocumentId) != null ? " [STAGED]" : string.Empty;
                    _docHeaderText.text = $"{SelectedRepoPath}{latch}{ret}{staged}";
                }
            }
            if (_undoBtn != null) _undoBtn.interactable = CanUndoEdit;
            if (_redoBtn != null) _redoBtn.interactable = History.CanRedo;
            if (_checkBtn != null) _checkBtn.interactable = ActiveDocument != null;
            if (_publishBtn != null) _publishBtn.interactable = ActiveDocument != null;
            if (_preview3DBtn != null) _preview3DBtn.interactable = TabHas3DPreview;
            if (_wizardBtn != null)
            {
                bool hasWizard = WizardsOf(ActiveTab).Length > 0;
                _wizardBtn.interactable = hasWizard;
                _wizardBtnLabel.text = hasWizard ? "New Wizard" : NoWizardReason;
                _wizardBtnLabel.fontSize = hasWizard ? 12 : 10;
            }
        }

        private void RefreshBanner()
        {
            if (_bannerText == null) return;
            if (!string.IsNullOrEmpty(ErrorMessage))
            {
                _bannerText.color = new Color(1f, 0.55f, 0.50f);
                _bannerText.text = ErrorMessage;
            }
            else if (_refusals.Count > 0)
            {
                _bannerText.color = new Color(1f, 0.72f, 0.42f);
                _bannerText.text = $"Refusals ({_refusals.Count}): " + string.Join(" | ", _refusals);
            }
            else if (Catalog.GunPacksFailed && UsesGunPacks(ActiveTab))
            {
                _bannerText.color = new Color(1f, 0.72f, 0.42f);
                _bannerText.text = "The server's gun, ammunition and space mount packs could not all be read. A gun may be scored with its shipped figures, and a reference that leads nowhere is not marked. Press Refresh to read them again.";
            }
            else
            {
                _bannerText.color = new Color(0.68f, 0.94f, 0.76f);
                string cas = _cascadePacks.Count > 0 ? $"  |  Cascade re-signed: {_cascadePacks.Count} dependent pack(s)" : string.Empty;
                string statusPill = !string.IsNullOrEmpty(SelectedDocumentId) ? $"[{ActiveCheckStatusLabel}] " : string.Empty;
                _bannerText.text = statusPill + (StatusMessage ?? "Ready.") + cas;
            }
        }

        private void RefreshPackList()
        {
            if (_packList == null) return;
            var items = new List<(string id, string label)>();
            foreach (var pk in Catalog.BuildTabPackList(ActiveTab, Workspace))
            {
                bool staged = Workspace.Get(pk.Id) != null;
                string verTag = pk.Version > 0 ? $" (v{pk.Version})" : " [new]";
                items.Add((pk.Id, $"{(staged ? "* " : string.Empty)}{pk.RepoPath}{verTag}"));
            }
            _packList.Show(ActiveTab.ToString(), items, SelectedDocumentId);
        }

        private void RefreshEntryList()
        {
            if (_entryList == null) return;
            var items = new List<(string id, string label)>();

            if (ActiveTab == ContentStudioTab.Workspace)
            {
                var staged = Workspace.GetAllFiles();
                for (int i = 0; i < staged.Count; i++)
                {
                    var f = staged[i];
                    string tag = f.Refusals.Count > 0 ? "ERR" : (f.IsChecked ? "OK" : "MOD");
                    items.Add((f.Id, $"[{tag}] {f.RepoPath}"));
                }
                // The marked row is the file whose diff is shown, and the one that Revert and Unstage take.
                if (Workspace.Get(SelectedDocumentId) != null) SelectedEntryId = SelectedDocumentId;
            }
            else if (ActiveDocument != null)
            {
                if (ActiveTab == ContentStudioTab.Npcs)
                {
                    var npcs = TacSimContentStudioModel.ExtractNpcModels(ActiveDocument);
                    for (int i = 0; i < npcs.Count; i++)
                        items.Add((npcs[i].EntryId, $"{npcs[i].Name} ({npcs[i].Role})"));
                }
                else if (ActiveTab == ContentStudioTab.Quests)
                {
                    var quests = TacSimContentStudioModel.ExtractQuestModels(ActiveDocument);
                    for (int i = 0; i < quests.Count; i++)
                        items.Add((quests[i].EntryId, $"{quests[i].Title} ({quests[i].Checkpoints.Count} steps)"));
                }
                else if (ActiveTab == ContentStudioTab.Components)
                {
                    var shape = TacSimContentStudioModel.DetectComponentDocShape(ActiveDocument);
                    if (shape == ComponentDocShape.GoodsTable && ActiveDocument["goods"].IsArray)
                    {
                        var goods = ActiveDocument["goods"].AsArray();
                        for (int i = 0; i < goods.Count; i++)
                            items.Add((goods[i].Str("id", string.Empty), $"{goods[i].Str("label", string.Empty)} ({goods[i].Str("stowage", string.Empty)})"));
                    }
                    else if (shape == ComponentDocShape.RulesPack && ActiveDocument["entries"].IsObject)
                    {
                        foreach (var kv in ActiveDocument["entries"].AsObject())
                        {
                            string lbl = kv.Value["def"].IsObject ? kv.Value["def"].Str("label", kv.Key) : kv.Key;
                            items.Add((kv.Key, $"{lbl} [{kv.Value.Str("kind", "entry")}]"));
                        }
                    }
                    else if (shape == ComponentDocShape.CabTemplates && ActiveDocument["templates"].IsObject)
                    {
                        foreach (var kv in ActiveDocument["templates"].AsObject())
                            items.Add((kv.Key, $"{kv.Key} [cab template]"));
                    }
                    else if (shape == ComponentDocShape.WorkshopTariff)
                    {
                        items.Add(("tariff", "Workshop Tariff Schedule"));
                    }
                    else if (shape == ComponentDocShape.ToolDef)
                    {
                        items.Add((ActiveDocument.Str("id", "tool"), ActiveDocument.Str("label", "Mining Tool")));
                    }
                    else if (shape == ComponentDocShape.ResourceTable && ActiveDocument["resources"].IsArray)
                    {
                        var resArr = ActiveDocument["resources"].AsArray();
                        for (int i = 0; i < resArr.Count; i++)
                            items.Add((resArr[i].Str("id", string.Empty), $"{resArr[i].Str("code", string.Empty)} - {resArr[i].Str("label", string.Empty)}"));
                    }
                }
                else
                {
                    var entries = TacSimContentStudioModel.ExtractCorridorEntries(ActiveDocument);
                    for (int i = 0; i < entries.Count; i++)
                        items.Add((entries[i].Id, $"{entries[i].Label} [{entries[i].Kind}]"));
                }
            }

            if (items.Count > 0)
            {
                bool found = false;
                for (int i = 0; i < items.Count; i++)
                {
                    if (string.Equals(items[i].id, SelectedEntryId, StringComparison.Ordinal))
                    {
                        found = true;
                        break;
                    }
                }
                if (!found)
                    SelectedEntryId = items[0].id;
            }
            else if (string.IsNullOrEmpty(_pendingEntryFocusId))
            {
                SelectedEntryId = string.Empty;
            }

            _entryList.Show(
                ActiveTab == ContentStudioTab.Workspace ? "Workspace" : $"{ActiveTab}|{SelectedDocumentId}",
                items,
                SelectedEntryId);

            if (_addEntryBtnLabel != null)
            {
                switch (ActiveTab)
                {
                    case ContentStudioTab.Stations: _addEntryBtnLabel.text = "Add Room"; break;
                    case ContentStudioTab.Npcs: _addEntryBtnLabel.text = "Add NPC"; break;
                    case ContentStudioTab.Quests: _addEntryBtnLabel.text = "Add Quest"; break;
                    case ContentStudioTab.Components: _addEntryBtnLabel.text = "Dup Entry"; break;
                    case ContentStudioTab.Corridor: _addEntryBtnLabel.text = "Add Org"; break;
                    default: _addEntryBtnLabel.text = "New Entry"; break;
                }
            }
        }

        public void SelectEntry(string entryId)
        {
            if (string.IsNullOrEmpty(entryId)) return;
            SelectedEntryId = entryId;
            if (ActiveTab == ContentStudioTab.Workspace)
                RequestRead(SelectedEntryId);
            else
            {
                RefreshEntryList();
                RefreshInspector();
            }
        }

        private void RefreshInspector()
        {
            if (_inspectorTitleText == null || _inspectorSummaryText == null) return;

            if (_relocateToggleBtn != null)
                _relocateToggleBtn.gameObject.SetActive(ActiveTab == ContentStudioTab.Npcs && !string.IsNullOrEmpty(SelectedEntryId));
            RefreshWorkspaceFileButtons();
            if (_showVisualsBtn != null)
            {
                bool corridor = ActiveTab == ContentStudioTab.Corridor;
                bool hidden = corridor
                    ? !ShowCorridorVisuals
                    : (ActiveTab == ContentStudioTab.Quests || ActiveTab == ContentStudioTab.Npcs) && !ShowQuestNpcGraph;
                _showVisualsBtn.gameObject.SetActive(hidden);
                _showVisualsLabel.text = corridor ? "Map View" : "Graph View";
                SetRect(_inspectorTitleText.rectTransform, new Vector2(0f, 1f), new Vector2(hidden ? 0.50f : 0.72f, 1f), new Vector2(0f, -28f), Vector2.zero);
            }

            // B-147: mask PR Bearer Token as Password on Workspace tab, Standard on all other tabs.
            if (_fieldCInput != null)
            {
                _fieldCInput.contentType = ActiveTab == ContentStudioTab.Workspace
                    ? InputField.ContentType.Password
                    : InputField.ContentType.Standard;
            }

            if (ActiveTab == ContentStudioTab.Workspace)
            {
                var auditReport = RunProjectAudit();
                var execDash = RunExecutiveDashboard();
                var prReadiness = EvaluateWorkspacePrReadiness();
                var suggestedMeta = SuggestWorkspacePrMetadata();
                _inspectorTitleText.text = $"Source Tree Workspace & Audit ({Workspace.Count} staged | PR {prReadiness.Verdict} {prReadiness.Score}% | Health {execDash.OverallScore}%)";
                var sb = new StringBuilder();
                sb.AppendLine(auditReport.FormatCompactSummary());
                sb.AppendLine(execDash.FormatCompactDashboard());
                sb.AppendLine($"PR Readiness: {prReadiness.Verdict} ({prReadiness.Score}%, risk={prReadiness.HighestRisk}, {prReadiness.PayloadFileCount} file(s))");
                sb.AppendLine(Workspace.BuildDigestPinSummary());
                if (!string.IsNullOrEmpty(LastPrBranch))
                    sb.AppendLine($"Last PR Branch: {LastPrBranch}" + (!string.IsNullOrEmpty(LastPrUrl) ? $"  |  {LastPrUrl}" : string.Empty));
                string diffText = string.Empty;
                var activeStaged = !string.IsNullOrEmpty(SelectedDocumentId) ? Workspace.Get(SelectedDocumentId) : null;
                if (activeStaged == null)
                {
                    var all = Workspace.GetAllFiles();
                    if (all.Count > 0) activeStaged = all[0];
                }
                if (activeStaged != null && activeStaged.CurrentDoc != null)
                {
                    string rawBefore = activeStaged.BaselinePrettyJson ?? string.Empty;
                    var baseNode = TryParseBaselineObject(rawBefore);
                    var effectiveDoc = activeStaged.SignedDoc ?? activeStaged.CurrentDoc;
                    string beforeStr = baseNode != null && !baseNode.IsNull
                        ? TacSimContentPrCoordinator.FormatStagedFileContent(activeStaged.RepoPath, baseNode)
                        : rawBefore;
                    string afterStr = TacSimContentPrCoordinator.FormatStagedFileContent(activeStaged.RepoPath, effectiveDoc);
                    var diff = TacSimContentPrCoordinator.ComputeUnifiedDiff(beforeStr, afterStr, activeStaged.RepoPath);
                    var sem = TacSimSemanticDiffModel.Compute(baseNode, effectiveDoc, 24);
                    sb.AppendLine($"Diff ({activeStaged.RepoPath}): +{diff.Added} / -{diff.Removed} lines  |  Semantic: +{sem.AddedCount} / ~{sem.ChangedCount} / -{sem.RemovedCount}");
                    diffText = string.IsNullOrEmpty(diff.UnifiedText) ? afterStr : diff.UnifiedText;
                }
                _inspectorSummaryText.text = sb.ToString().TrimEnd();
                SetFieldLabels("Branch Slug", "PR Title", "PR Bearer Token (blank=Copy Bundle)", "Unified Diff Preview");
                string defaultSlug = Workspace.Count > 0 && !string.IsNullOrWhiteSpace(suggestedMeta.BranchSlug)
                    ? suggestedMeta.BranchSlug
                    : "content-update";
                string defaultTitle = Workspace.Count > 0 && !string.IsNullOrWhiteSpace(suggestedMeta.Title)
                    ? suggestedMeta.Title
                    : "feat(content): Content Studio update";
                // B-147: preserve user-edited PR slug, title, and token across refreshes.
                string shownSlug = _workspaceFormDirty && !string.IsNullOrEmpty(_workspacePrSlug) ? _workspacePrSlug : defaultSlug;
                string shownTitle = _workspaceFormDirty && !string.IsNullOrEmpty(_workspacePrTitle) ? _workspacePrTitle : defaultTitle;
                SetFieldValues(shownSlug, shownTitle, _workspacePrToken, diffText);
                return;
            }

            if (ActiveDocument == null)
            {
                _inspectorTitleText.text = "No document loaded. Click Refresh or pick a pack on the left.";
                _inspectorSummaryText.text = $"Catalog holds {Catalog.Packs.Count} packs, {Catalog.Stations.Count} stations, {Catalog.Npcs.Count} NPCs, {Catalog.Goods.Count} goods.";
                return;
            }

            if (ActiveTab == ContentStudioTab.Stations && ActiveDocument != null && _stationLayoutView != null)
            {
                _stationLayoutView.Refresh(ActiveDocument, Catalog, SelectedEntryId);
            }
            else if (ActiveTab == ContentStudioTab.Units && ActiveDocument != null && _unitDesignerView != null)
            {
                _unitDesignerView.Refresh(ActiveDocument, Catalog.Units, GunsForViews());
            }
            else if (ActiveTab == ContentStudioTab.Looks && ActiveDocument != null && _lookStudioView != null)
            {
                _lookStudioView.Refresh(ActiveDocument, Catalog);
            }
            else if ((ActiveTab == ContentStudioTab.Quests || ActiveTab == ContentStudioTab.Npcs) && ActiveDocument != null && _questNpcView != null && ShowQuestNpcGraph)
            {
                _questNpcView.Refresh(ActiveTab, SelectedDocumentId, ActiveDocument, SelectedEntryId, Catalog);
            }
            else if (ActiveTab == ContentStudioTab.Corridor && ActiveDocument != null && _corridorView != null && ShowCorridorVisuals)
            {
                _corridorView.Refresh(ActiveDocument, SelectedEntryId, Catalog);
            }

            switch (ActiveTab)
            {
                case ContentStudioTab.Npcs:
                {
                    var npcs = TacSimContentStudioModel.ExtractNpcModels(ActiveDocument);
                    var npc = FindSelectedNpc(npcs);
                    if (npc == null)
                    {
                        _inspectorTitleText.text = "No NPC entries in this pack.";
                        _inspectorSummaryText.text = "Click Add NPC to author a new station cast, crew, or passenger NPC.";
                        return;
                    }
                    SelectedEntryId = npc.EntryId;
                    RelocateSelectedNpcLive = _relocateNpcIds.Contains(npc.EntryId);
                    if (_relocateToggleLabel != null)
                        _relocateToggleLabel.text = RelocateSelectedNpcLive ? "Relocate Live: ON" : "Relocate Live: Off";

                    bool codeBound = false;
                    for (int i = 0; i < Catalog.Npcs.Count; i++)
                    {
                        if (string.Equals(Catalog.Npcs[i].EntryId, npc.EntryId, StringComparison.Ordinal))
                        {
                            codeBound = Catalog.Npcs[i].CodeBound;
                            break;
                        }
                    }

                    _inspectorTitleText.text = $"{npc.Name} ({npc.EntryId}) [{npc.Tier}/{npc.Role}]{(codeBound ? " [CODE-BOUND]" : string.Empty)}";
                    _inspectorSummaryText.text =
                        $"Room: {npc.RoomPack} :: {npc.Room}  |  Interfaces: {string.Join(", ", npc.Interfaces)}\n" +
                        $"Commands: {string.Join(", ", npc.CommandRefs)}  |  Tags: {string.Join(", ", npc.Tags)}\n" +
                        $"Goals: {npc.Goals.Count}  |  Knows: {npc.Knows.Count}  |  Fallback: {npc.Fallback.Count}  |  Lore: {npc.Lore.Count}";
                    SetFieldLabels("NPC Name", "Room Pack", "Room Entry", "Persona (UTF-8 <= 8 KiB)");
                    SetFieldValues(npc.Name, npc.RoomPack, npc.Room, npc.Persona);
                    break;
                }

                case ContentStudioTab.Quests:
                {
                    var quests = TacSimContentStudioModel.ExtractQuestModels(ActiveDocument);
                    var quest = FindSelectedQuest(quests);
                    if (quest == null)
                    {
                        _inspectorTitleText.text = "No quest entries in this pack.";
                        _inspectorSummaryText.text = "Click Add Quest to create a quest invitation.";
                        return;
                    }
                    SelectedEntryId = quest.EntryId;
                    var edges = TacSimContentStudioModel.BuildQuestDagEdges(SelectedDocumentId, quests);
                    var sb = new StringBuilder();
                    sb.AppendLine($"Giver: {quest.NpcPack} :: {quest.Npc}  |  Prerequisite: {quest.PrerequisiteKind} {quest.PrerequisiteQuest}");
                    sb.AppendLine($"Checkpoints ({quest.Checkpoints.Count}/{TacSimContentStudioModel.MaxQuestCheckpoints})  |  DAG edges: {edges.Count}");
                    for (int i = 0; i < quest.Checkpoints.Count; i++)
                    {
                        var cp = quest.Checkpoints[i];
                        sb.AppendLine($"  {i + 1}. {cp.Title} [{cp.Objective.Kind}] @ {cp.RoomEntry}");
                    }
                    _inspectorTitleText.text = $"{quest.Title} ({quest.EntryId})";
                    _inspectorSummaryText.text = sb.ToString().TrimEnd();
                    SetFieldLabels("Quest Title", "Giver NPC", "Destination Port", "Introduction Prose");
                    SetFieldValues(quest.Title, quest.Npc, quest.Destination, quest.Introduction);
                    break;
                }

                case ContentStudioTab.Components:
                {
                    if (_componentStudioView != null)
                    {
                        _componentStudioView.DoctrineSources = StagedDoctrineSources();
                        _componentStudioView.Refresh(
                            ActiveDocument, SelectedEntryId, Catalog, GunsForViews(),
                            TacSimStagedCatalogOverlayModel.HullUnits(Workspace.GetAllFiles(), Catalog));
                        return;
                    }
                    var shape = TacSimContentStudioModel.DetectComponentDocShape(ActiveDocument);
                    if (shape == ComponentDocShape.GoodsTable && ActiveDocument["goods"].IsArray)
                    {
                        JsonNode good = null;
                        var goods = ActiveDocument["goods"].AsArray();
                        for (int i = 0; i < goods.Count; i++)
                        {
                            if (string.Equals(goods[i].Str("id", string.Empty), SelectedEntryId, StringComparison.Ordinal))
                            {
                                good = goods[i];
                                break;
                            }
                        }
                        if (good == null && goods.Count > 0) good = goods[0];
                        if (good == null) return;
                        SelectedEntryId = good.Str("id", string.Empty);
                        double massKg = good["measures"].IsObject ? good["measures"].Double("si.mass_kg", 1000.0) : 1000.0;
                        double volL = good["measures"].IsObject ? good["measures"].Double("si.volume_l", 1000.0) : 1000.0;
                        string stow = good.Str("stowage", "stow.bulk");
                        var calc = TacSimContentStudioModel.ComputeHoldStowage(massKg, volL, stow);
                        _inspectorTitleText.text = $"{good.Str("label", SelectedEntryId)} ({SelectedEntryId})";
                        _inspectorSummaryText.text =
                            $"Stowage: {stow}  |  Mass: {massKg:0.#} kg  |  Volume: {volL:0.#} L\n" +
                            $"Dray (100t / 120m3): {calc.DrayMaxUnits} units ({calc.DrayLimitingFactor})\n" +
                            $"Dray-P (86t / 103.2m3): {calc.DrayPMaxUnits} units ({calc.DrayPLimitingFactor})";
                        SetFieldLabels("Good Label", "Reference Price (cr)", "Mass kg (si.mass_kg)", "Ledger / Quote Notes");
                        SetFieldValues(
                            good.Str("label", string.Empty),
                            good.Double("reference_major", 100.0).ToString("0.##", CultureInfo.InvariantCulture),
                            massKg.ToString("0.##", CultureInfo.InvariantCulture),
                            $"Ledger unit: {good.Str("ledger_unit", "t")} | Quote unit: {good.Str("quote_unit", "t")}");
                    }
                    else if (shape == ComponentDocShape.RulesPack && !string.IsNullOrEmpty(SelectedEntryId))
                    {
                        var entry = ActiveDocument["entries"][SelectedEntryId];
                        if (!entry.IsObject) return;
                        string kind = entry.Str("kind", "entry");
                        var def = entry["def"];
                        _inspectorTitleText.text = $"{def.Str("label", SelectedEntryId)} ({SelectedEntryId}) [{kind}]";
                        if (kind == "weapon")
                        {
                            var b = TacSimContentStudioModel.ComputeWeaponBallistics(def);
                            var sb = new StringBuilder();
                            sb.AppendLine($"Max Range: {b.MaxRangeM:0.#} m  |  Rate of Fire: {b.RoundsPerMinute:0.#} rds/min  |  Delivery: {def.Str("delivery", "direct")}");
                            for (int i = 0; i < b.Bands.Count; i++)
                            {
                                var band = b.Bands[i];
                                sb.AppendLine($"  Band #{band.BandIndex}: <= {band.MaxRangeM:0.#} m | {band.DispersionMrad:0.#} mrad (1-sigma = {band.DispersionRadiusM:0.##} m) | Flight {band.FlightTimeS:0.##} s");
                            }
                            _inspectorSummaryText.text = sb.ToString().TrimEnd();
                            SetFieldLabels("Weapon Label", "Cycle ms (>= 1000)", "Heat per Shot", "Designer Note");
                            SetFieldValues(def.Str("label", string.Empty), def.Long("cycle_ms", 6000).ToString(CultureInfo.InvariantCulture), def.Long("heat_per_shot", 0).ToString(CultureInfo.InvariantCulture), def.Str("note", string.Empty));
                        }
                        else if (kind == "ammunition")
                        {
                            _inspectorSummaryText.text = $"Penetration: {def.Str("penetration_class", "he")}  |  Damage: {def.Long("damage", 20)}  |  Load: {def.Long("count_per_load", 40)}";
                            SetFieldLabels("Ammo Label", "Damage per Hit", "Count per Load", "Designer Note");
                            SetFieldValues(def.Str("label", string.Empty), def.Long("damage", 20).ToString(CultureInfo.InvariantCulture), def.Long("count_per_load", 40).ToString(CultureInfo.InvariantCulture), def.Str("note", string.Empty));
                        }
                        else
                        {
                            _inspectorSummaryText.text = $"Entry kind: {kind}  |  Pack: {SelectedDocumentId}";
                            SetFieldLabels("Label", "Max Range Cells", "Max Attenuation", "Designer Note");
                            SetFieldValues(def.Str("label", SelectedEntryId), def.Long("max_range_cells", 60).ToString(CultureInfo.InvariantCulture), def.Long("max_attenuation", 40).ToString(CultureInfo.InvariantCulture), def.Str("note", string.Empty));
                        }
                    }
                    break;
                }

                default:
                {
                    var entries = TacSimContentStudioModel.ExtractCorridorEntries(ActiveDocument);
                    CorridorEntrySummary active = null;
                    for (int i = 0; i < entries.Count; i++)
                    {
                        if (string.Equals(entries[i].Id, SelectedEntryId, StringComparison.Ordinal))
                        {
                            active = entries[i];
                            break;
                        }
                    }
                    if (active == null && entries.Count > 0) active = entries[0];
                    if (active == null) return;
                    SelectedEntryId = active.Id;
                    _inspectorTitleText.text = $"{active.Label} ({active.Id}) [{active.Kind}]";

                    if (active.Kind == "room")
                    {
                        var rm = TacSimContentStudioModel.ExtractStationRoom(active.Def);
                        var sb = new StringBuilder();
                        sb.AppendLine($"Room Kind: {rm.Kind}  |  Details ({rm.Details.Count}): {string.Join(", ", rm.Details.Keys)}");
                        sb.AppendLine($"Short Desc: {rm.ShortDesc}");
                        _inspectorSummaryText.text = sb.ToString().TrimEnd();
                        SetFieldLabels("Room Name", "Short Description", "Detail Keyword (optional upsert)", "Room Description / Detail Prose");
                        SetFieldValues(rm.Name, rm.ShortDesc, string.Empty, rm.Desc);
                    }
                    else if (active.Kind == "port")
                    {
                        var orgs = TacSimContentStudioModel.ExtractPortOrgs(active.Def);
                        var vendors = TacSimContentStudioModel.ExtractPortVendors(active.Def);
                        var sb = new StringBuilder();
                        sb.AppendLine($"Orgs ({orgs.Count}):  Vendors ({vendors.Count})");
                        for (int i = 0; i < vendors.Count; i++)
                            sb.AppendLine($"  Vendor {vendors[i].Org}: storefront={vendors[i].Storefront} sig={vendors[i].Signatory} (stock={vendors[i].StockCount}, asks={vendors[i].AskCount}, bids={vendors[i].BidCount})");
                        _inspectorSummaryText.text = sb.ToString().TrimEnd();
                        SetFieldLabels("Port Venue", "Location Ref", "Area Neighborhood", "Port Notes / Raw Summary");
                        SetFieldValues(active.Def.Str("venue", string.Empty), active.Def.Str("location", string.Empty), active.Def.Str("area", string.Empty), active.Subtitle);
                    }
                    else
                    {
                        _inspectorSummaryText.text = active.Subtitle;
                        SetFieldLabels("Label", "Entry ID", "Kind", "Raw Entry JSON");
                        SetFieldValues(active.Label, active.Id, active.Kind, active.Def != null ? active.Def.ToPrettyJson() : string.Empty);
                    }
                    break;
                }
            }
        }

        private void SetFieldLabels(string a, string b, string c, string body)
        {
            if (_fieldALabel != null) _fieldALabel.text = a;
            if (_fieldBLabel != null) _fieldBLabel.text = b;
            if (_fieldCLabel != null) _fieldCLabel.text = c;
            if (_bodyLabel != null) _bodyLabel.text = body;
        }

        private void SetFieldValues(string a, string b, string c, string body)
        {
            string subject = $"{ActiveTab}|{SelectedDocumentId}|{SelectedEntryId}";
            ShowFieldText(_fieldAInput, subject, a);
            ShowFieldText(_fieldBInput, subject, b);
            ShowFieldText(_fieldCInput, subject, c);
            ShowFieldText(_bodyInput, subject, body);
        }

        private static double ParseDoubleOr(string raw, double fallback)
        {
            return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && !double.IsNaN(v) && !double.IsInfinity(v)
                ? v
                : fallback;
        }

        private static long ParseLongOr(string raw, long fallback)
        {
            return long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : fallback;
        }

        // A list that fills its pane below `top`, with its filter box above it.
        private TacSimStudioScrollList CreateScrollList(Transform pane, string name, float top, Action<string> onPick)
        {
            var filter = CreateInputField(pane, name + "Filter", string.Empty, false);
            SetRect(filter.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(6f, top - 24f), new Vector2(-6f, top));
            var view = CreatePanel(pane, name, Vector2.zero, Vector2.one, new Vector2(6f, 6f), new Vector2(-6f, top - 28f), Color.clear);
            return new TacSimStudioScrollList(
                view,
                filter,
                (rows, onClick) => CreateButton(rows, string.Empty, new Color(0.09f, 0.13f, 0.20f), onClick, tintViaColorBlock: false),
                onPick);
        }

        private static void SetRect(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            if (rt == null) return;
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;
        }

        private GameObject CreatePanel(
            Transform parent,
            string name,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 offsetMin,
            Vector2 offsetMax,
            Color bg,
            TacSimUiTheme.ChromeKind kind = TacSimUiTheme.ChromeKind.Panel)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            SetRect(rt, anchorMin, anchorMax, offsetMin, offsetMax);
            var img = go.AddComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(img, bg, kind);
            return go;
        }

        private Text CreateText(Transform parent, string text, int fontSize, FontStyle style, TextAnchor align, Color color)
        {
            var go = new GameObject("Text");
            go.transform.SetParent(parent, false);
            go.AddComponent<RectTransform>();
            var t = go.AddComponent<Text>();
            t.font = _font;
            t.text = text;
            t.fontSize = fontSize;
            t.fontStyle = style;
            t.alignment = align;
            t.color = color;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }

        private Button CreateButton(
            Transform parent,
            string label,
            Color bg,
            Action onClick,
            bool tintViaColorBlock = true,
            bool accent = false)
        {
            var go = new GameObject("Btn_" + label);
            go.transform.SetParent(parent, false);
            go.AddComponent<RectTransform>();
            var img = go.AddComponent<Image>();
            var btn = go.AddComponent<Button>();
            TacSimUiTheme.ApplyButtonChrome(img, btn, bg, tintViaColorBlock, accent);
            if (onClick != null)
                btn.onClick.AddListener(() => onClick());
            var txt = CreateText(go.transform, label, 12, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.92f, 0.96f, 1f));
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 0f), new Vector2(-6f, 0f));
            return btn;
        }

        private InputField CreateInputField(Transform parent, string name, string placeholder, bool multiline)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<RectTransform>();
            var img = go.AddComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(img, new Color(0.03f, 0.05f, 0.09f, 0.96f), TacSimUiTheme.ChromeKind.Input);
            var input = go.AddComponent<InputField>();
            input.lineType = multiline ? InputField.LineType.MultiLineNewline : InputField.LineType.SingleLine;

            var txt = CreateText(go.transform, string.Empty, 12, FontStyle.Normal, multiline ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft, new Color(0.92f, 0.96f, 1f));
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 4f), new Vector2(-6f, -4f));
            input.textComponent = txt;

            var ph = CreateText(go.transform, placeholder, 11, FontStyle.Italic, multiline ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft, new Color(0.48f, 0.56f, 0.66f));
            SetRect(ph.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 4f), new Vector2(-6f, -4f));
            input.placeholder = ph;
            return input;
        }
    }
}
