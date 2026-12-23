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
    public enum CharacterSheetTab
    {
        Pilot = 0,
        ShipCargo = 1,
        SpaceFit = 2,
        GroundArena = 3,
        RulesetAndUnit = 4
    }

    /// <summary>
    /// WoW / EverQuest / EVE-style `[C]` Character, Ship, Stowage, Weapon Fit, Ruleset Sheet,
    /// Vitals &amp; Tactical Unit Chassis inspection sheet. Supports live 3D Ida Faber avatar swapping
    /// and authoritative `mushd` refresh queries (`Query::Sheet`, `*.vitals`, `*.unit`).
    /// </summary>
    public sealed class TacSimCharacterSheet : MonoBehaviour
    {
        public event Action<PlayerAvatarPreset> OnAvatarPresetSelected;
        public event Action<TacSimAvatarProfile> OnAvatarProfilePreviewed;
        public event Action<TacSimAvatarProfile> OnAvatarProfileSaved;
        public event Action OnAvatarProfileResetRequested;
        public event Action<string> OnCommandRequested;
        public event Action<string> OnArenaActionRequested;
        public event Action OnOpenTradeTerminalRequested;
        public event Action OnOpenInventoryRequested;
        public event Action OnOpenSailingPlanRequested;
        public event Action OnOpenSolarChartRequested;
        public event Action OnOpenQuestJournalRequested;
        public event Action OnRefreshSheetRequested;
        public event Action OnRefreshUnitAndVitalsRequested;

        private Font _font;
        private GameObject _modalRoot;
        private Text _titleText;
        private Text _subtitleText;
        private readonly List<Image> _tabImages = new List<Image>();
        private readonly GameObject[] _tabBodies = new GameObject[5];

        // Pilot & Avatar Customizer tab
        private Text _pilotSummaryText;
        private readonly List<Image> _avatarButtons = new List<Image>();
        private PlayerAvatarPreset _selectedAvatar = PlayerAvatarPreset.StellarTrooperFemale;
        private TacSimAvatarProfile _draftAvatar = TacSimAvatarProfile.CreateDefault();
        private TacSimAvatarProfile _committedAvatar = TacSimAvatarProfile.CreateDefault();
        private string _syncedAvatarWire = string.Empty;
        private TacSimAssetCatalog _assetCatalog;
        private TacSimAvatarPreviewStudio _previewStudio;
        private RawImage _previewRawImage;
        private Text _zoomToggleLabel;
        private int _customizerSubTab;
        private readonly List<Image> _subTabImages = new List<Image>();
        private readonly GameObject[] _subTabBodies = new GameObject[4];
        private Text _faceValueText;
        private Text _hairValueText;
        private Text _bangsValueText;
        private Text _eyesValueText;
        private Text _outfitValueText;
        private Text _avatarSyncStatusText;
        // What people read when they look at the player: the game's line about the saved look, and the player's own text.
        private Text _lookLineText;
        private InputField _descriptionInput;
        private Button _saveDescriptionBtn;
        private string _ownDescription = string.Empty;
        private readonly List<Image> _hairColorSwatches = new List<Image>();
        private readonly List<Image> _hairTipSwatches = new List<Image>();
        private GameObject _hairTipLabel;
        private GameObject _hairTipRow;
        private readonly List<Image> _primarySwatches = new List<Image>();
        private readonly List<Image> _accentSwatches = new List<Image>();
        private readonly Dictionary<AvatarGearFlags, Button> _gearToggleButtons = new Dictionary<AvatarGearFlags, Button>();
        private readonly Dictionary<AvatarGearFlags, Text> _gearToggleLabels = new Dictionary<AvatarGearFlags, Text>();
        private readonly Dictionary<AvatarGearFlags, Image> _gearToggleImages = new Dictionary<AvatarGearFlags, Image>();

        // Ship & Cargo tab
        private Text _shipIdentityText;
        private Image _massFill;
        private Text _massLabel;
        private Image _volFill;
        private Text _volLabel;
        private Image _tankFill;
        private Text _tankLabel;
        private Image _storesFill;
        private Text _storesLabel;
        private GameObject _coopBuyoutPanel;
        private Text _coopBuyoutHeaderText;
        private Image _coopBuyoutFill;
        private Text _coopBuyoutBarLabel;
        private Button _coopBuyoutBtn;
        private Text _coopBuyoutBtnLabel;
        private Button _coopReleaseBtn;
        private const string LicenseBuy = "+license/buy go";
        /// <summary>The second press of the buyout, the release and the license.</summary>
        private readonly TacSimSecondPress _twice = new TacSimSecondPress();
        private ParsedCoopStatement _lastCoopStatement;
        private ParsedAccountStanding _lastAccountStanding;
        private ParsedPilotCondition _lastPilotCondition;
        private Button _licenseCheckBtn;
        private Button _licenseActionBtn;
        private Text _licenseActionBtnLabel;
        private Button _conditionCheckBtn;
        private Button _extractActionBtn;
        private Text _shipOrdersText;

        // Space Fit tab
        private Text _spaceFitHeaderText;
        private Text _spaceMountsText;
        private Button _spaceTacScanBtn;
        private Button _spaceEmconGhostBtn;
        private Button _spaceEmconStdBtn;

        // Ground & Arena tab
        private Text _surfaceRigText;
        private Text _arenaRigText;
        private GameObject _standardGroundActionsRow;
        private GameObject _arenaRigActionsRow;
        private Button _arenaScanBtn;
        private Button _arenaEmconBtn;

        // Ruleset Sheet, Vitals & Tactical Unit Chassis tab (`*.sheet`, `*.vitals`, `*.unit`)
        private Text _rulesetSheetText;
        private Text _unitChassisText;
        public LiveSheetDocument LiveSheet { get; private set; }
        public LiveVitalsStore LiveVitals { get; } = new LiveVitalsStore();
        public LiveUnitChassisView LiveUnitChassis { get; private set; }

        // Bound live data sources
        private TacSimTradeAndShipState _trade;
        private SpaceFlightController _space;
        private SurfaceMiningController _surface;
        private OocArenaController _arena;
        private TacSimQuestJournal _questJournal;
        private TacSimSolarSystemMap _solarMap;

        public void BindSolarMap(TacSimSolarSystemMap map)
        {
            _solarMap = map;
        }

        private string _pilotName = "Unattached Pilot";
        private string _locationName = "Ceres Freeport";
        private string _hullBadge = "NO CHARTER";
        private TacSimActiveStage _activeStage = TacSimActiveStage.StationWalk;
        private float _nextAutoRefreshAt;

        public bool IsOpen => _modalRoot != null && _modalRoot.activeSelf;
        public CharacterSheetTab ActiveTab { get; private set; } = CharacterSheetTab.Pilot;
        public PlayerAvatarPreset SelectedAvatar => _selectedAvatar;
        public TacSimAvatarProfile CurrentAvatarProfile => _draftAvatar != null ? _draftAvatar.Clone() : TacSimAvatarProfile.CreateDefault(_selectedAvatar);
        public bool HasUnsavedAvatarChanges => _draftAvatar != null && !string.Equals(_draftAvatar.ToWireSpec(), _syncedAvatarWire, StringComparison.Ordinal);
        public TacSimAvatarPreviewStudio StudioPreview => _previewStudio;
        public string PilotSummarySnapshot => _pilotSummaryText != null ? _pilotSummaryText.text : string.Empty;
        public string ShipIdentitySnapshot => _shipIdentityText != null ? _shipIdentityText.text : string.Empty;
        public string ShipOrdersSnapshot => _shipOrdersText != null ? _shipOrdersText.text : string.Empty;
        public string CoopBuyoutProgressSnapshot => _coopBuyoutBarLabel != null ? _coopBuyoutBarLabel.text : string.Empty;
        public string CoopBuyoutForecastSnapshot { get; private set; } = string.Empty;
        public bool CoopCanBuyout => _lastCoopStatement != null && _lastCoopStatement.CanBuyout;
        public int CoopProgressPct => _lastCoopStatement != null ? _lastCoopStatement.ProgressPct : 0;
        public ParsedAccountStanding LastAccountStanding => _lastAccountStanding;
        public ParsedPilotCondition LastPilotCondition => _lastPilotCondition;
        /// <summary>Review T-15: Invokes live button `.onClick` handlers (honoring `.interactable` gates).</summary>
        public bool TriggerConditionCheckForTests()
        {
            if (_conditionCheckBtn == null || !_conditionCheckBtn.interactable) return false;
            _conditionCheckBtn.onClick.Invoke();
            return true;
        }
        public bool TriggerExtractForTests()
        {
            if (_extractActionBtn == null || !_extractActionBtn.interactable) return false;
            _extractActionBtn.onClick.Invoke();
            return true;
        }
        private void ShowLicenseWaits(bool waits)
        {
            if (_licenseActionBtnLabel == null) return;
            string state = _lastAccountStanding != null ? _lastAccountStanding.LicenseState : string.Empty;
            _licenseActionBtnLabel.text = waits ? "CONFIRM LICENSE"
                : state == "active" || state == "grace" ? "EXTEND LIC"
                : "BUY LICENSE";
        }
        public bool TriggerCheckLicenseForTests()
        {
            if (_licenseCheckBtn == null || !_licenseCheckBtn.interactable) return false;
            _licenseCheckBtn.onClick.Invoke();
            return true;
        }
        public bool TriggerBuyOrExtendLicenseForTests()
        {
            if (_licenseActionBtn == null || !_licenseActionBtn.interactable) return false;
            _licenseActionBtn.onClick.Invoke();
            return true;
        }
        public bool TriggerCoopBuyoutForTests()
        {
            if (_coopBuyoutBtn == null || !_coopBuyoutBtn.interactable) return false;
            _coopBuyoutBtn.onClick.Invoke();
            return true;
        }
        public string CoopBuyoutLabelSnapshot => _coopBuyoutBtn != null ? _coopBuyoutBtn.GetComponentInChildren<Text>().text : string.Empty;
        public string CoopHeaderSnapshot => _coopBuyoutHeaderText != null ? _coopBuyoutHeaderText.text : string.Empty;
        public bool TriggerCoopReleaseForTests()
        {
            if (_coopReleaseBtn == null || !_coopReleaseBtn.interactable) return false;
            _coopReleaseBtn.onClick.Invoke();
            return true;
        }
        public string SpaceFitHeaderSnapshot => _spaceFitHeaderText != null ? _spaceFitHeaderText.text : string.Empty;
        public string SpaceMountsSnapshot => _spaceMountsText != null ? _spaceMountsText.text : string.Empty;
        public bool IsSpaceTacScanInteractable => _spaceTacScanBtn != null && _spaceTacScanBtn.interactable;
        public bool IsSpaceEmconGhostInteractable => _spaceEmconGhostBtn != null && _spaceEmconGhostBtn.interactable;
        public bool IsSpaceEmconStandardInteractable => _spaceEmconStdBtn != null && _spaceEmconStdBtn.interactable;
        public string ArenaRigDossierSnapshot => _arenaRigText != null ? _arenaRigText.text : string.Empty;
        public bool IsArenaScanInteractable => _arenaScanBtn != null && _arenaScanBtn.interactable;
        public bool IsArenaEmconInteractable => _arenaEmconBtn != null && _arenaEmconBtn.interactable;
        public string RulesetSheetSnapshot => _rulesetSheetText != null ? _rulesetSheetText.text : string.Empty;
        public string UnitChassisSnapshot => _unitChassisText != null ? _unitChassisText.text : string.Empty;

        public void BuildModal(Transform parent, Font sharedFont)
        {
            _font = sharedFont != null ? sharedFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _tabImages.Clear();
            _avatarButtons.Clear();

            _modalRoot = CreatePanel(
                parent,
                "CharacterShipSheetModal",
                new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f),
                new Vector2(-460f, -295f),
                new Vector2(460f, 295f),
                new Color(0.03f, 0.06f, 0.11f, 0.985f));

            // Top border accent
            CreatePanel(
                _modalRoot.transform,
                "TopAccent",
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
                new Vector2(0f, -3f),
                Vector2.zero,
                new Color(0.28f, 0.82f, 0.98f, 0.95f));

            _titleText = CreateText(_modalRoot.transform, "PILOT & VESSEL DOSSIER [C]", 19, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.45f, 0.92f, 1f));
            SetRect(_titleText.rectTransform, new Vector2(0f, 1f), new Vector2(0.65f, 1f), new Vector2(20f, -42f), new Vector2(0f, -8f));

            _subtitleText = CreateText(_modalRoot.transform, "STAGE: STATION WALK", 12, FontStyle.Bold, TextAnchor.MiddleRight, new Color(0.72f, 0.86f, 0.95f));
            SetRect(_subtitleText.rectTransform, new Vector2(0.50f, 1f), new Vector2(1f, 1f), Vector2.zero, new Vector2(-132f, -8f));

            var closeBtn = CreateButton(_modalRoot.transform, "CLOSE [ESC]", new Color(0.46f, 0.16f, 0.18f), () => SetOpen(false));
            SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-120f, -40f), new Vector2(-14f, -10f));

            // Mode Tabs
            var tabStrip = CreatePanel(_modalRoot.transform, "SheetTabs", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(16f, -82f), new Vector2(-16f, -48f), Color.clear);
            var tabHlg = tabStrip.AddComponent<HorizontalLayoutGroup>();
            tabHlg.spacing = 6f;
            tabHlg.childControlWidth = true;
            tabHlg.childControlHeight = true;
            tabHlg.childForceExpandWidth = true;

            string[] tabLabels = { "PILOT & AVATAR", "SHIP & CARGO", "SPACE TACTICAL FIT", "GROUND & ARENA RIGS", "SHEET & CHASSIS" };
            for (int i = 0; i < tabLabels.Length; i++)
            {
                var captured = (CharacterSheetTab)i;
                var tb = CreateButton(tabStrip.transform, tabLabels[i], new Color(0.12f, 0.24f, 0.36f), () => SelectTab(captured));
                _tabImages.Add(tb.GetComponent<Image>());
            }

            BuildPilotTab(_modalRoot.transform);
            BuildShipCargoTab(_modalRoot.transform);
            BuildSpaceFitTab(_modalRoot.transform);
            BuildGroundArenaTab(_modalRoot.transform);
            BuildRulesetAndUnitTab(_modalRoot.transform);

            SelectTab(CharacterSheetTab.Pilot);
            _modalRoot.SetActive(false);
        }

        private void BuildPilotTab(Transform parent)
        {
            var body = CreatePanel(parent, "TabPilot", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(16f, 14f), new Vector2(-16f, -92f), new Color(0.04f, 0.08f, 0.13f, 0.85f));
            _tabBodies[0] = body;

            // Left Column: 3D Avatar Preview Studio + Compact Pilot Dossier
            var leftPane = CreatePanel(body.transform, "PilotLeftPane", new Vector2(0f, 0f), new Vector2(0.39f, 1f), new Vector2(10f, 64f), new Vector2(-6f, -10f), Color.clear);

            var previewFrame = CreatePanel(leftPane.transform, "AvatarPreviewFrame", new Vector2(0f, 0.42f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, new Color(0.03f, 0.06f, 0.11f, 0.96f));
            var previewGo = new GameObject("AvatarPreviewRawImage");
            previewGo.transform.SetParent(previewFrame.transform, false);
            var previewRt = previewGo.AddComponent<RectTransform>();
            previewRt.anchorMin = new Vector2(0f, 0f);
            previewRt.anchorMax = new Vector2(1f, 1f);
            previewRt.offsetMin = new Vector2(4f, 36f);
            previewRt.offsetMax = new Vector2(-4f, -4f);
            _previewRawImage = previewGo.AddComponent<RawImage>();
            _previewRawImage.color = Color.white;

            _previewStudio = gameObject.GetComponent<TacSimAvatarPreviewStudio>();
            if (_previewStudio == null)
                _previewStudio = gameObject.AddComponent<TacSimAvatarPreviewStudio>();
            _previewStudio.EnsureInitialized();
            if (_previewStudio.PreviewTexture != null)
                _previewRawImage.texture = _previewStudio.PreviewTexture;

            var drag = previewGo.AddComponent<AvatarPreviewDragOrbit>();
            drag.Studio = _previewStudio;

            var studioBar = CreatePanel(previewFrame.transform, "StudioControlBar", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(4f, 4f), new Vector2(-4f, 32f), Color.clear);
            var studioHlg = studioBar.AddComponent<HorizontalLayoutGroup>();
            studioHlg.spacing = 4f;
            studioHlg.childControlWidth = true;
            studioHlg.childControlHeight = true;
            studioHlg.childForceExpandWidth = true;

            CreateButton(studioBar.transform, "< TURN", new Color(0.14f, 0.24f, 0.34f), () => _previewStudio?.RotateYaw(-35f));
            CreateButton(studioBar.transform, "TURN >", new Color(0.14f, 0.24f, 0.34f), () => _previewStudio?.RotateYaw(35f));
            var zoomBtn = CreateButton(studioBar.transform, "FACE ZOOM", new Color(0.18f, 0.34f, 0.48f), () =>
            {
                if (_previewStudio == null) return;
                bool nextZoom = !_previewStudio.IsPortraitZoom;
                _previewStudio.SetPortraitZoom(nextZoom);
                if (_zoomToggleLabel != null)
                    _zoomToggleLabel.text = nextZoom ? "FULL BODY" : "FACE ZOOM";
            });
            _zoomToggleLabel = zoomBtn.GetComponentInChildren<Text>();
            CreateButton(studioBar.transform, "RANDOM", new Color(0.32f, 0.22f, 0.48f), () =>
            {
                _draftAvatar.Randomize();
                NotifyDraftPreviewChanged();
            });

            var dossierBox = CreatePanel(leftPane.transform, "PilotDossierBox", new Vector2(0f, 0f), new Vector2(1f, 0.40f), Vector2.zero, Vector2.zero, new Color(0.05f, 0.10f, 0.16f, 0.92f));
            _pilotSummaryText = CreateText(dossierBox.transform, "Loading pilot telemetry...", 12, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.94f, 0.99f));
            _pilotSummaryText.supportRichText = true;
            SetRect(_pilotSummaryText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 6f), new Vector2(-10f, -6f));

            // Right Column: 6-Archetype Wardrobe & Server-Synced Customizer
            var rightPane = CreatePanel(body.transform, "AvatarCustomizerPane", new Vector2(0.40f, 0f), new Vector2(1f, 1f), new Vector2(6f, 64f), new Vector2(-10f, -10f), new Color(0.05f, 0.09f, 0.15f, 0.92f));

            var avHdr = CreateText(rightPane.transform, "CHARACTER CUSTOMIZER — 6 PLAYABLE IDA FABER RIGS (SERVER-SYNCED)", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.55f, 0.90f, 1f));
            SetRect(avHdr.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -28f), new Vector2(-12f, -6f));

            string[] avLabels = { "Trooper (M)", "Trooper (F)", "Street Fighter (M)", "Street Fighter (F)", "Astra", "Celeste" };
            var archRow1 = CreatePanel(rightPane.transform, "ArchetypeRow1", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -64f), new Vector2(-10f, -32f), Color.clear);
            var hlg1 = archRow1.AddComponent<HorizontalLayoutGroup>();
            hlg1.spacing = 6f; hlg1.childControlWidth = true; hlg1.childControlHeight = true; hlg1.childForceExpandWidth = true;

            var archRow2 = CreatePanel(rightPane.transform, "ArchetypeRow2", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -100f), new Vector2(-10f, -68f), Color.clear);
            var hlg2 = archRow2.AddComponent<HorizontalLayoutGroup>();
            hlg2.spacing = 6f; hlg2.childControlWidth = true; hlg2.childControlHeight = true; hlg2.childForceExpandWidth = true;

            for (int i = 0; i < avLabels.Length; i++)
            {
                var preset = (PlayerAvatarPreset)i;
                Transform rowParent = i < 3 ? archRow1.transform : archRow2.transform;
                var btn = CreateButton(rowParent, avLabels[i], new Color(0.14f, 0.25f, 0.36f), () => ApplyAvatarChoice(preset, notify: true));
                _avatarButtons.Add(btn.GetComponent<Image>());
            }

            // Customizer sub-tabs
            var subTabRow = CreatePanel(rightPane.transform, "CustomizerSubTabs", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -136f), new Vector2(-10f, -106f), Color.clear);
            var subHlg = subTabRow.AddComponent<HorizontalLayoutGroup>();
            subHlg.spacing = 6f; subHlg.childControlWidth = true; subHlg.childControlHeight = true; subHlg.childForceExpandWidth = true;
            string[] subNames = { "HAIR & FACE", "GEAR & OUTFIT", "SUIT COLORS", "WHAT PEOPLE READ" };
            for (int i = 0; i < subNames.Length; i++)
            {
                int captured = i;
                var sbBtn = CreateButton(subTabRow.transform, subNames[i], new Color(0.12f, 0.22f, 0.32f), () => SelectCustomizerSubTab(captured));
                _subTabImages.Add(sbBtn.GetComponent<Image>());
            }

            BuildCustomizerHairFaceSubTab(rightPane.transform);
            BuildCustomizerGearOutfitSubTab(rightPane.transform);
            BuildCustomizerSuitColorsSubTab(rightPane.transform);
            BuildCustomizerWordsSubTab(rightPane.transform);
            SelectCustomizerSubTab(0);

            // Sync footer bar inside right pane
            var syncBar = CreatePanel(rightPane.transform, "AvatarSyncBar", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(10f, 8f), new Vector2(-10f, 44f), new Color(0.06f, 0.12f, 0.19f, 0.96f));
            _avatarSyncStatusText = CreateText(syncBar.transform, "READY TO SYNC", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.60f, 0.90f, 0.78f));
            SetRect(_avatarSyncStatusText.rectTransform, new Vector2(0f, 0f), new Vector2(0.46f, 1f), new Vector2(10f, 0f), new Vector2(-4f, 0f));

            var saveBtn = CreateButton(syncBar.transform, "SAVE & SYNC LOOK", new Color(0.14f, 0.52f, 0.38f), SaveAndSyncCurrentAvatar);
            SetRect(saveBtn.GetComponent<RectTransform>(), new Vector2(0.47f, 0.10f), new Vector2(0.79f, 0.90f), Vector2.zero, Vector2.zero);

            var resetBtn = CreateButton(syncBar.transform, "RESET", new Color(0.42f, 0.22f, 0.24f), ResetCurrentAvatarToDefault);
            SetRect(resetBtn.GetComponent<RectTransform>(), new Vector2(0.81f, 0.10f), new Vector2(0.98f, 0.90f), Vector2.zero, Vector2.zero);

            var actRow = CreatePanel(body.transform, "PilotActionsRow", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(10f, 10f), new Vector2(-10f, 52f), Color.clear);
            var actHlg = actRow.AddComponent<HorizontalLayoutGroup>();
            actHlg.spacing = 6f;
            actHlg.childControlWidth = true;
            actHlg.childControlHeight = true;
            actHlg.childForceExpandWidth = true;

            CreateButton(actRow.transform, "CREDITS", new Color(0.16f, 0.44f, 0.38f), () => OnCommandRequested?.Invoke("+credit"));
            _licenseCheckBtn = CreateButton(actRow.transform, "LICENSE", new Color(0.22f, 0.42f, 0.50f), () => OnCommandRequested?.Invoke("+license"));
            _licenseActionBtn = CreateButton(actRow.transform, "BUY LICENSE", new Color(0.46f, 0.34f, 0.14f), () =>
                // The first press asks the server for its price, and the sheet shows the answer.
                OnCommandRequested?.Invoke(_twice.Press(LicenseBuy, string.Empty, ShowLicenseWaits) ? LicenseBuy : "+license/buy"));
            _licenseActionBtnLabel = _licenseActionBtn.GetComponentInChildren<Text>();
            _conditionCheckBtn = CreateButton(actRow.transform, "CONDITION", new Color(0.24f, 0.36f, 0.48f), () => OnCommandRequested?.Invoke("+sortie/condition"));
            _extractActionBtn = CreateButton(actRow.transform, "EXTRACT", new Color(0.54f, 0.18f, 0.18f), () => OnCommandRequested?.Invoke("+sortie/extract"));
            _extractActionBtn.interactable = false;
            CreateButton(actRow.transform, "CO-OP LEDGER", new Color(0.18f, 0.38f, 0.54f), () => OnCommandRequested?.Invoke("+coop/statement"));
            CreateButton(actRow.transform, "PORT EXCHANGE", new Color(0.20f, 0.46f, 0.52f), () =>
            {
                SetOpen(false);
                OnOpenTradeTerminalRequested?.Invoke();
            });
            CreateButton(actRow.transform, "SOLAR CHART", new Color(0.18f, 0.34f, 0.58f), () =>
            {
                SetOpen(false);
                OnOpenSolarChartRequested?.Invoke();
            });
            CreateButton(actRow.transform, "QUESTS [J]", new Color(0.56f, 0.40f, 0.12f), () =>
            {
                SetOpen(false);
                OnOpenQuestJournalRequested?.Invoke();
            });
            CreateButton(actRow.transform, "STEP OOC (+ooc)", new Color(0.32f, 0.24f, 0.46f), () =>
            {
                SetOpen(false);
                OnCommandRequested?.Invoke("+ooc");
            });
            CreateButton(actRow.transform, "RETURN IC (+ic)", new Color(0.18f, 0.46f, 0.32f), () =>
            {
                SetOpen(false);
                OnCommandRequested?.Invoke("+ic");
            });
        }

        private void BuildCustomizerHairFaceSubTab(Transform parent)
        {
            var pane = CreatePanel(parent, "SubTabHairFace", Vector2.zero, Vector2.one, new Vector2(10f, 52f), new Vector2(-10f, -142f), Color.clear);
            _subTabBodies[0] = pane;

            _faceValueText = BuildCycleRow(pane.transform, "FACE / SKIN", 0, () => CycleFace(-1), () => CycleFace(1));
            _hairValueText = BuildCycleRow(pane.transform, "HAIRSTYLE", 1, () => CycleHair(-1), () => CycleHair(1));
            _bangsValueText = BuildCycleRow(pane.transform, "BANGS / FRINGE", 2, () => CycleBangs(-1), () => CycleBangs(1));
            _eyesValueText = BuildCycleRow(pane.transform, "EYE STYLE", 3, () => CycleEyes(-1), () => CycleEyes(1));

            var hcLbl = CreateText(pane.transform, "HAIR COLOR", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.68f, 0.86f, 0.96f));
            SetRect(hcLbl.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(4f, -158f), new Vector2(-4f, -138f));

            var hcRow = CreatePanel(pane.transform, "HairColorSwatches", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(4f, -188f), new Vector2(-4f, -160f), Color.clear);
            var hcHlg = hcRow.AddComponent<HorizontalLayoutGroup>();
            hcHlg.spacing = 4f; hcHlg.childControlWidth = true; hcHlg.childControlHeight = true; hcHlg.childForceExpandWidth = true;
            for (int i = 0; i < TacSimAvatarProfile.HairSwatches.Length; i++)
            {
                int captured = i;
                var btn = CreateSwatchButton(hcRow.transform, TacSimAvatarProfile.HairSwatches[i].Color, () => SetHairColor(captured));
                _hairColorSwatches.Add(btn.GetComponent<Image>());
            }

            var htLbl = CreateText(pane.transform, "HAIR TIP / OMBRE TINT (MATCH ROOT OR PICK ACCENT)", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.68f, 0.86f, 0.96f));
            SetRect(htLbl.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(4f, -214f), new Vector2(-4f, -194f));
            _hairTipLabel = htLbl.gameObject;

            var htRow = CreatePanel(pane.transform, "HairTipSwatches", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(4f, -244f), new Vector2(-4f, -216f), Color.clear);
            _hairTipRow = htRow;
            var htHlg = htRow.AddComponent<HorizontalLayoutGroup>();
            htHlg.spacing = 4f; htHlg.childControlWidth = true; htHlg.childControlHeight = true; htHlg.childForceExpandWidth = true;
            var matchBtn = CreateButton(htRow.transform, "MATCH", new Color(0.18f, 0.28f, 0.38f), () => SetHairTipColor(0));
            _hairTipSwatches.Add(matchBtn.GetComponent<Image>());
            for (int i = 0; i < TacSimAvatarProfile.HairSwatches.Length; i++)
            {
                int captured = i + 1;
                var btn = CreateSwatchButton(htRow.transform, TacSimAvatarProfile.HairSwatches[i].Color, () => SetHairTipColor(captured));
                _hairTipSwatches.Add(btn.GetComponent<Image>());
            }
        }

        private void BuildCustomizerGearOutfitSubTab(Transform parent)
        {
            var pane = CreatePanel(parent, "SubTabGearOutfit", Vector2.zero, Vector2.one, new Vector2(10f, 52f), new Vector2(-10f, -142f), Color.clear);
            _subTabBodies[1] = pane;

            _outfitValueText = BuildCycleRow(pane.transform, "OUTFIT PALETTE", 0, () => CycleOutfit(-1), () => CycleOutfit(1));

            var gearHdr = CreateText(pane.transform, "MODULAR GEAR & LAYERS (AUTO-FITS HAIR UNDER HELMET / HOOD / MASK)", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.68f, 0.86f, 0.96f));
            SetRect(gearHdr.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(4f, -64f), new Vector2(-4f, -42f));

            AvatarGearFlags[] flags =
            {
                AvatarGearFlags.Headgear,
                AvatarGearFlags.Visor,
                AvatarGearFlags.Backpack,
                AvatarGearFlags.OuterLayer,
                AvatarGearFlags.Accessories,
                AvatarGearFlags.Weathered
            };

            for (int i = 0; i < flags.Length; i++)
            {
                var captured = flags[i];
                int row = i / 2;
                int col = i % 2;
                float top = -70f - row * 44f;
                var btn = CreateButton(pane.transform, captured.ToString(), new Color(0.14f, 0.24f, 0.34f), () => ToggleGear(captured));
                var rt = btn.GetComponent<RectTransform>();
                rt.anchorMin = new Vector2(col == 0 ? 0f : 0.51f, 1f);
                rt.anchorMax = new Vector2(col == 0 ? 0.49f : 1f, 1f);
                rt.offsetMin = new Vector2(4f, top - 36f);
                rt.offsetMax = new Vector2(-4f, top);
                _gearToggleButtons[captured] = btn;
                _gearToggleLabels[captured] = btn.GetComponentInChildren<Text>();
                _gearToggleImages[captured] = btn.GetComponent<Image>();
            }
        }

        private void BuildCustomizerSuitColorsSubTab(Transform parent)
        {
            var pane = CreatePanel(parent, "SubTabSuitColors", Vector2.zero, Vector2.one, new Vector2(10f, 52f), new Vector2(-10f, -142f), Color.clear);
            _subTabBodies[2] = pane;

            var note = CreateText(pane.transform, "Picking a custom suit or accent swatch switches Outfit Palette to Custom Trim (drives Ida Faber MatID shaders in Unity & suit colors in Web 3D).", 11, FontStyle.Italic, TextAnchor.UpperLeft, new Color(0.72f, 0.84f, 0.92f));
            SetRect(note.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(4f, -38f), new Vector2(-4f, -4f));

            var pLbl = CreateText(pane.transform, "PRIMARY SUIT COLOR", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.68f, 0.86f, 0.96f));
            SetRect(pLbl.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(4f, -66f), new Vector2(-4f, -46f));

            var pRow = CreatePanel(pane.transform, "PrimarySuitSwatches", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(4f, -104f), new Vector2(-4f, -70f), Color.clear);
            var pHlg = pRow.AddComponent<HorizontalLayoutGroup>();
            pHlg.spacing = 6f; pHlg.childControlWidth = true; pHlg.childControlHeight = true; pHlg.childForceExpandWidth = true;
            for (int i = 0; i < TacSimAvatarProfile.PrimarySwatches.Length; i++)
            {
                string hex = TacSimAvatarProfile.PrimarySwatches[i].Hex;
                var btn = CreateSwatchButton(pRow.transform, TacSimAvatarProfile.PrimarySwatches[i].Color, () => SetPrimarySuitHex(hex));
                _primarySwatches.Add(btn.GetComponent<Image>());
            }

            var aLbl = CreateText(pane.transform, "VISOR & ACCENT GLOW", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.68f, 0.86f, 0.96f));
            SetRect(aLbl.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(4f, -134f), new Vector2(-4f, -114f));

            var aRow = CreatePanel(pane.transform, "AccentGlowSwatches", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(4f, -172f), new Vector2(-4f, -138f), Color.clear);
            var aHlg = aRow.AddComponent<HorizontalLayoutGroup>();
            aHlg.spacing = 6f; aHlg.childControlWidth = true; aHlg.childControlHeight = true; aHlg.childForceExpandWidth = true;
            for (int i = 0; i < TacSimAvatarProfile.AccentSwatches.Length; i++)
            {
                string hex = TacSimAvatarProfile.AccentSwatches[i].Hex;
                var btn = CreateSwatchButton(aRow.transform, TacSimAvatarProfile.AccentSwatches[i].Color, () => SetAccentGlowHex(hex));
                _accentSwatches.Add(btn.GetComponent<Image>());
            }
        }

        private void BuildCustomizerWordsSubTab(Transform parent)
        {
            var pane = CreatePanel(parent, "SubTabWords", Vector2.zero, Vector2.one, new Vector2(10f, 52f), new Vector2(-10f, -142f), Color.clear);
            _subTabBodies[3] = pane;
            var label = new Color(0.68f, 0.86f, 0.96f);

            var lineLbl = CreateText(pane.transform, "FIRST, THE GAME'S LINE ABOUT YOUR SAVED LOOK", 11, FontStyle.Bold, TextAnchor.MiddleLeft, label);
            SetRect(lineLbl.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(4f, -22f), new Vector2(-4f, -2f));
            _lookLineText = CreateText(pane.transform, string.Empty, 12, FontStyle.Normal, TextAnchor.UpperLeft, Color.white);
            _lookLineText.supportRichText = false;
            SetRect(_lookLineText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(4f, -88f), new Vector2(-4f, -24f));

            var ownLbl = CreateText(pane.transform, "BELOW IT, YOUR OWN DESCRIPTION", 11, FontStyle.Bold, TextAnchor.MiddleLeft, label);
            SetRect(ownLbl.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(4f, -112f), new Vector2(-4f, -92f));

            var go = new GameObject("DescriptionInput", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(pane.transform, false);
            SetRect(go.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(4f, 36f), new Vector2(-4f, -114f));
            TacSimUiTheme.ApplyInputChrome(go.GetComponent<Image>(), new Color(0.02f, 0.05f, 0.09f, 0.98f));
            var none = CreateText(go.transform, "You have written none.", 12, FontStyle.Italic, TextAnchor.UpperLeft, new Color(0.50f, 0.62f, 0.72f));
            SetRect(none.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 6f), new Vector2(-8f, -6f));
            var text = CreateText(go.transform, string.Empty, 12, FontStyle.Normal, TextAnchor.UpperLeft, Color.white);
            text.supportRichText = false;
            SetRect(text.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 6f), new Vector2(-8f, -6f));
            _descriptionInput = TacSimTextFields.AddTo(go);
            _descriptionInput.targetGraphic = go.GetComponent<Image>();
            _descriptionInput.textComponent = text;
            _descriptionInput.placeholder = none;
            _descriptionInput.lineType = InputField.LineType.MultiLineNewline;
            _descriptionInput.characterLimit = 8000;
            _descriptionInput.onValueChanged.AddListener(_ => RefreshDescriptionButton());

            _saveDescriptionBtn = CreateButton(pane.transform, "SAVE DESCRIPTION", new Color(0.14f, 0.52f, 0.38f), SaveDescription);
            SetRect(_saveDescriptionBtn.GetComponent<RectTransform>(), new Vector2(0.60f, 0f), new Vector2(1f, 0f), new Vector2(0f, 4f), new Vector2(-4f, 32f));
            ClearLookParts();
        }

        private Text BuildCycleRow(Transform parent, string label, int rowIndex, Action onPrev, Action onNext)
        {
            float top = -4f - rowIndex * 33f;
            var row = CreatePanel(parent, $"CycleRow_{label}", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(4f, top - 29f), new Vector2(-4f, top), new Color(0.07f, 0.13f, 0.21f, 0.90f));
            var lbl = CreateText(row.transform, label, 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.62f, 0.86f, 0.98f));
            SetRect(lbl.rectTransform, new Vector2(0f, 0f), new Vector2(0.36f, 1f), new Vector2(8f, 0f), Vector2.zero);

            var prevBtn = CreateButton(row.transform, "<", new Color(0.14f, 0.28f, 0.40f), onPrev);
            SetRect(prevBtn.GetComponent<RectTransform>(), new Vector2(0.37f, 0.08f), new Vector2(0.46f, 0.92f), Vector2.zero, Vector2.zero);

            var valTxt = CreateText(row.transform, "—", 12, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            SetRect(valTxt.rectTransform, new Vector2(0.47f, 0f), new Vector2(0.89f, 1f), Vector2.zero, Vector2.zero);

            var nextBtn = CreateButton(row.transform, ">", new Color(0.14f, 0.28f, 0.40f), onNext);
            SetRect(nextBtn.GetComponent<RectTransform>(), new Vector2(0.90f, 0.08f), new Vector2(0.99f, 0.92f), Vector2.zero, Vector2.zero);
            return valTxt;
        }

        private Button CreateSwatchButton(Transform parent, Color swatchColor, Action onClick)
        {
            var go = new GameObject("Swatch");
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.color = swatchColor;
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => onClick?.Invoke());
            return btn;
        }

        public void BindAssetCatalog(TacSimAssetCatalog catalog)
        {
            _assetCatalog = catalog;
            if (_previewStudio != null && IsOpen && ActiveTab == CharacterSheetTab.Pilot)
                _previewStudio.ApplyProfile(_assetCatalog, _draftAvatar);
        }

        /// <summary>The game's line about the saved look, or null when none is saved.</summary>
        public void SetLookLine(string line)
        {
            if (_lookLineText != null)
                _lookLineText.text = string.IsNullOrEmpty(line) ? "None, as you have no saved look." : line;
        }

        /// <summary>The player's own description as the server holds it. An edit that is not saved stays in the box.</summary>
        public void SetOwnDescription(string own)
        {
            if (_descriptionInput == null) return;
            bool edited = TypedDescription != _ownDescription;
            _ownDescription = own ?? string.Empty;
            if (!edited) _descriptionInput.text = _ownDescription;
            RefreshDescriptionButton();
        }

        /// <summary>The next character on this connection starts with neither part.</summary>
        public void ClearLookParts()
        {
            SetLookLine(null);
            if (_descriptionInput != null) _descriptionInput.text = string.Empty;
            _ownDescription = string.Empty;
            RefreshDescriptionButton();
        }

        // A command is one line, so a line break in the box is a space in the description.
        private string TypedDescription =>
            _descriptionInput.text == _ownDescription
                ? _ownDescription
                : System.Text.RegularExpressions.Regex.Replace(_descriptionInput.text, @"\s*[\r\n]+\s*", " ").Trim();

        public void SaveDescription()
        {
            if (TypedDescription != _ownDescription)
                OnCommandRequested?.Invoke("@desc me=" + TypedDescription);
        }

        private void RefreshDescriptionButton()
        {
            if (_saveDescriptionBtn != null)
                _saveDescriptionBtn.interactable = TypedDescription != _ownDescription;
        }

        public void SelectCustomizerSubTab(int index)
        {
            _customizerSubTab = Mathf.Clamp(index, 0, _subTabBodies.Length - 1);
            for (int i = 0; i < _subTabBodies.Length; i++)
            {
                if (_subTabBodies[i] != null)
                    _subTabBodies[i].SetActive(i == _customizerSubTab);
            }
            for (int i = 0; i < _subTabImages.Count; i++)
            {
                _subTabImages[i].color = (i == _customizerSubTab)
                    ? new Color(0.20f, 0.56f, 0.78f, 1f)
                    : new Color(0.11f, 0.20f, 0.30f, 0.95f);
            }
        }

        /// <summary>The look the player last saved, or the server's. The draft may hold an edit on top of it.</summary>
        public TacSimAvatarProfile CommittedAvatarProfile => _committedAvatar;
        /// <summary>The committed look was picked here, and the server has not held it.</summary>
        public bool HasUnsentAvatar => _committedAvatar.ToWireSpec() != _syncedAvatarWire;
        public bool IsEditingAvatar => IsOpen && _draftAvatar.ToWireSpec() != _committedAvatar.ToWireSpec();

        /// <summary>False when the player is in the middle of an edit: the draft stays until Save or close.</summary>
        public bool AdoptServerAvatar(TacSimAvatarProfile look, string storedWire)
        {
            _syncedAvatarWire = storedWire;
            if (IsEditingAvatar)
            {
                _committedAvatar = look.Clone();
                RefreshAvatarCustomizerControls();
                return false;
            }
            SetAvatarProfile(look, markSynced: false);
            return true;
        }

        public void SetAvatarProfile(TacSimAvatarProfile profile, bool markSynced)
        {
            _draftAvatar = profile != null ? profile.Clone() : TacSimAvatarProfile.CreateDefault(_selectedAvatar);
            _draftAvatar.ClampForArchetype();
            _committedAvatar = _draftAvatar.Clone();
            _selectedAvatar = _draftAvatar.Archetype;
            if (markSynced)
                _syncedAvatarWire = _draftAvatar.ToWireSpec();
            RefreshAvatarCustomizerControls();
            if (_previewStudio != null && IsOpen && ActiveTab == CharacterSheetTab.Pilot)
                _previewStudio.ApplyProfile(_assetCatalog, _draftAvatar);
        }

        public void CycleFace(int delta)
        {
            int max = TacSimAvatarProfile.GetMaxFaceIndex(_draftAvatar.Archetype) + 1;
            _draftAvatar.Face = ((_draftAvatar.Face + delta) % max + max) % max;
            NotifyDraftPreviewChanged();
        }

        public void CycleHair(int delta)
        {
            int max = TacSimAvatarProfile.GetMaxHairIndex(_draftAvatar.Archetype) + 1;
            _draftAvatar.Hair = ((_draftAvatar.Hair + delta) % max + max) % max;
            NotifyDraftPreviewChanged();
        }

        public void CycleBangs(int delta)
        {
            int max = TacSimAvatarProfile.GetMaxBangsIndex(_draftAvatar.Archetype) + 1;
            if (max <= 1) return;
            _draftAvatar.Bangs = ((_draftAvatar.Bangs + delta) % max + max) % max;
            NotifyDraftPreviewChanged();
        }

        public void CycleEyes(int delta)
        {
            int max = TacSimAvatarProfile.MaxEyeIndex + 1;
            _draftAvatar.Eyes = ((_draftAvatar.Eyes + delta) % max + max) % max;
            NotifyDraftPreviewChanged();
        }

        public void CycleOutfit(int delta)
        {
            int max = TacSimAvatarProfile.MaxOutfitIndex + 1;
            _draftAvatar.Outfit = ((_draftAvatar.Outfit + delta) % max + max) % max;
            NotifyDraftPreviewChanged();
        }

        public void SetHairColor(int swatchIndex)
        {
            _draftAvatar.HairColor = Mathf.Clamp(swatchIndex, 0, TacSimAvatarProfile.MaxHairColorIndex);
            NotifyDraftPreviewChanged();
        }

        public void SetHairTipColor(int tipIndex)
        {
            _draftAvatar.HairTip = Mathf.Clamp(tipIndex, 0, TacSimAvatarProfile.MaxHairTipIndex);
            NotifyDraftPreviewChanged();
        }

        public void ToggleGear(AvatarGearFlags flag)
        {
            if (TacSimAvatarProfile.GetGearLabel(_draftAvatar.Archetype, flag) == null) return;
            _draftAvatar.SetGear(flag, !_draftAvatar.HasGear(flag));
            NotifyDraftPreviewChanged();
        }

        public void SetPrimarySuitHex(string hex)
        {
            _draftAvatar.PrimaryHex = TacSimAvatarProfile.SanitizeHex6(hex, _draftAvatar.PrimaryHex);
            _draftAvatar.Outfit = TacSimAvatarProfile.MaxOutfitIndex; // Switch to Custom Trim so primary hex shows cleanly
            NotifyDraftPreviewChanged();
        }

        public void SetAccentGlowHex(string hex)
        {
            _draftAvatar.AccentHex = TacSimAvatarProfile.SanitizeHex6(hex, _draftAvatar.AccentHex);
            _draftAvatar.Outfit = TacSimAvatarProfile.MaxOutfitIndex;
            NotifyDraftPreviewChanged();
        }

        public void SaveAndSyncCurrentAvatar()
        {
            _draftAvatar.ClampForArchetype();
            _committedAvatar = _draftAvatar.Clone();
            _syncedAvatarWire = _draftAvatar.ToWireSpec();
            _draftAvatar.SaveLocal();
            RefreshAvatarCustomizerControls();
            OnAvatarProfileSaved?.Invoke(_draftAvatar.Clone());
        }

        public void ResetCurrentAvatarToDefault()
        {
            _draftAvatar = TacSimAvatarProfile.CreateDefault(_draftAvatar.Archetype);
            _committedAvatar = _draftAvatar.Clone();
            _syncedAvatarWire = string.Empty;
            NotifyDraftPreviewChanged();
            OnAvatarProfileResetRequested?.Invoke();
        }

        private void NotifyDraftPreviewChanged()
        {
            _draftAvatar.ClampForArchetype();
            _selectedAvatar = _draftAvatar.Archetype;
            RefreshAvatarCustomizerControls();
            if (_previewStudio != null && IsOpen && ActiveTab == CharacterSheetTab.Pilot)
                _previewStudio.ApplyProfile(_assetCatalog, _draftAvatar);
            OnAvatarProfilePreviewed?.Invoke(_draftAvatar.Clone());
        }

        private void RefreshAvatarCustomizerControls()
        {
            for (int i = 0; i < _avatarButtons.Count; i++)
            {
                _avatarButtons[i].color = (i == (int)_draftAvatar.Archetype)
                    ? new Color(0.22f, 0.64f, 0.86f, 1f)
                    : new Color(0.13f, 0.22f, 0.32f, 0.94f);
            }
            if (_faceValueText != null)
                _faceValueText.text = TacSimAvatarProfile.GetFaceLabel(_draftAvatar.Archetype, _draftAvatar.Face);
            if (_hairValueText != null)
                _hairValueText.text = TacSimAvatarProfile.GetHairLabel(_draftAvatar.Archetype, _draftAvatar.Hair);
            if (_bangsValueText != null)
                _bangsValueText.text = TacSimAvatarProfile.GetBangsLabel(_draftAvatar.Archetype, _draftAvatar.Bangs);
            if (_eyesValueText != null)
                _eyesValueText.text = TacSimAvatarProfile.EyeNames[Mathf.Clamp(_draftAvatar.Eyes, 0, TacSimAvatarProfile.EyeNames.Length - 1)];
            if (_outfitValueText != null)
                _outfitValueText.text = TacSimAvatarProfile.OutfitNames[Mathf.Clamp(_draftAvatar.Outfit, 0, TacSimAvatarProfile.OutfitNames.Length - 1)];

            foreach (var kv in _gearToggleButtons)
            {
                string lbl = TacSimAvatarProfile.GetGearLabel(_draftAvatar.Archetype, kv.Key);
                bool supported = !string.IsNullOrEmpty(lbl);
                kv.Value.gameObject.SetActive(supported);
                if (!supported) continue;
                bool active = _draftAvatar.HasGear(kv.Key);
                if (_gearToggleLabels.TryGetValue(kv.Key, out var txt) && txt != null)
                    txt.text = $"{lbl}: {(active ? "ON" : "OFF")}";
                if (_gearToggleImages.TryGetValue(kv.Key, out var img) && img != null)
                    img.color = active ? new Color(0.18f, 0.54f, 0.44f, 1f) : new Color(0.13f, 0.21f, 0.30f, 0.92f);
            }

            for (int i = 0; i < _hairColorSwatches.Count; i++)
                _hairColorSwatches[i].rectTransform.localScale = i == _draftAvatar.HairColor ? new Vector3(1.06f, 1.18f, 1f) : Vector3.one;
            bool tips = TacSimAvatarProfile.HasHairTips(_draftAvatar.Archetype);
            if (_hairTipLabel != null) _hairTipLabel.SetActive(tips);
            if (_hairTipRow != null) _hairTipRow.SetActive(tips);
            for (int i = 0; i < _hairTipSwatches.Count; i++)
                _hairTipSwatches[i].rectTransform.localScale = i == _draftAvatar.HairTip ? new Vector3(1.06f, 1.18f, 1f) : Vector3.one;
            for (int i = 0; i < _primarySwatches.Count; i++)
                _primarySwatches[i].rectTransform.localScale = string.Equals(TacSimAvatarProfile.PrimarySwatches[i].Hex, _draftAvatar.PrimaryHex, StringComparison.OrdinalIgnoreCase)
                    ? new Vector3(1.06f, 1.18f, 1f) : Vector3.one;
            for (int i = 0; i < _accentSwatches.Count; i++)
                _accentSwatches[i].rectTransform.localScale = string.Equals(TacSimAvatarProfile.AccentSwatches[i].Hex, _draftAvatar.AccentHex, StringComparison.OrdinalIgnoreCase)
                    ? new Vector3(1.06f, 1.18f, 1f) : Vector3.one;

            if (_avatarSyncStatusText != null)
            {
                bool unsaved = HasUnsavedAvatarChanges;
                _avatarSyncStatusText.text = unsaved ? "UNSAVED — CLICK SAVE TO SYNC" : "SYNCED WITH SERVER";
                _avatarSyncStatusText.color = unsaved ? new Color(1.0f, 0.84f, 0.42f) : new Color(0.45f, 0.95f, 0.72f);
            }
        }

        private void BuildShipCargoTab(Transform parent)
        {
            var body = CreatePanel(parent, "TabShipCargo", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(16f, 14f), new Vector2(-16f, -92f), new Color(0.04f, 0.08f, 0.13f, 0.85f));
            _tabBodies[1] = body;

            _shipIdentityText = CreateText(body.transform, "HULL: UNCHARTERED", 14, FontStyle.Bold, TextAnchor.UpperLeft, new Color(0.86f, 0.94f, 1f));
            _shipIdentityText.supportRichText = true;
            SetRect(_shipIdentityText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(16f, -64f), new Vector2(-16f, -12f));

            var gauges = CreatePanel(body.transform, "ShipSheetGauges", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(14f, -134f), new Vector2(-14f, -70f), new Color(0.05f, 0.10f, 0.16f, 0.95f));
            BuildGaugeCell(gauges.transform, 0, "HOLD MASS", "0 / 100 t", new Color(0.22f, 0.72f, 0.95f), out _massFill, out _massLabel);
            BuildGaugeCell(gauges.transform, 1, "PACKED VOL", "0.0 / 120 m³", new Color(0.32f, 0.85f, 0.65f), out _volFill, out _volLabel);
            BuildGaugeCell(gauges.transform, 2, "REACTION TANK", "0 / 80 t", new Color(0.92f, 0.58f, 0.18f), out _tankFill, out _tankLabel);
            BuildGaugeCell(gauges.transform, 3, "CREW STORES", "0 / 120 d", new Color(0.68f, 0.55f, 0.95f), out _storesFill, out _storesLabel);

            // Wave F: Visual Co-op Charter & Buyout Progress Meter
            _coopBuyoutPanel = CreatePanel(body.transform, "CoopBuyoutMeterPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(14f, -214f), new Vector2(-14f, -140f), new Color(0.05f, 0.12f, 0.19f, 0.96f));
            _coopBuyoutHeaderText = CreateText(_coopBuyoutPanel.transform, "CO-OP CHARTER STATEMENT", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.55f, 0.92f, 1f));
            _coopBuyoutHeaderText.supportRichText = true;
            SetRect(_coopBuyoutHeaderText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -26f), new Vector2(-280f, -4f));

            var barBg = CreatePanel(_coopBuyoutPanel.transform, "CoopBuyoutTrack", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(10f, 8f), new Vector2(-280f, 36f), new Color(0.02f, 0.05f, 0.09f, 0.96f));
            var fillGo = CreatePanel(barBg.transform, "CoopBuyoutFill", Vector2.zero, new Vector2(0f, 1f), Vector2.zero, Vector2.zero, new Color(0.18f, 0.72f, 0.54f, 0.92f));
            _coopBuyoutFill = fillGo.GetComponent<Image>();
            _coopBuyoutBarLabel = CreateText(barBg.transform, "Run Statement (+coop/statement) to sync buyout progress", 11, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            SetRect(_coopBuyoutBarLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 0f), new Vector2(-6f, 0f));

            _coopBuyoutBtn = CreateButton(_coopBuyoutPanel.transform, "BUY OUT HULL", new Color(0.14f, 0.56f, 0.36f), () =>
            {
                if (!CoopCanBuyout) return;
                string pays = _lastCoopStatement.BuyoutText;
                if (_twice.Press("+coop/buyout", pays, _coopBuyoutBtn, "BUY OUT HULL", $"CONFIRM: PAY {pays}"))
                    OnCommandRequested?.Invoke("+coop/buyout");
            });
            _coopBuyoutBtnLabel = _coopBuyoutBtn.GetComponentInChildren<Text>();
            if (_coopBuyoutBtnLabel != null) _coopBuyoutBtnLabel.fontSize = 11;
            SetRect(_coopBuyoutBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-272f, 8f), new Vector2(-150f, -8f));

            var refreshStmtBtn = CreateButton(_coopBuyoutPanel.transform, "STATEMENT", new Color(0.16f, 0.34f, 0.52f), () => OnCommandRequested?.Invoke("+coop/statement"));
            var rsTxt = refreshStmtBtn.GetComponentInChildren<Text>();
            if (rsTxt != null) rsTxt.fontSize = 10;
            SetRect(refreshStmtBtn.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 1f), new Vector2(-144f, 2f), new Vector2(-8f, -6f));

            _coopReleaseBtn = CreateButton(_coopBuyoutPanel.transform, "RELEASE CHARTER", new Color(0.42f, 0.18f, 0.20f), () =>
            {
                string hull = _lastCoopStatement != null ? _lastCoopStatement.HullName : string.Empty;
                bool second = _twice.Press("+coop/release", hull, waits =>
                {
                    var label = _coopReleaseBtn != null ? _coopReleaseBtn.GetComponentInChildren<Text>() : null;
                    if (label != null) label.text = waits ? "CONFIRM RELEASE" : "RELEASE CHARTER";
                    ShowCoopReleaseWarning();
                });
                if (second) OnCommandRequested?.Invoke("+coop/release");
            });
            var relTxt = _coopReleaseBtn.GetComponentInChildren<Text>();
            if (relTxt != null) relTxt.fontSize = 10;
            SetRect(_coopReleaseBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 0.5f), new Vector2(-144f, 6f), new Vector2(-8f, -2f));
            _coopBuyoutPanel.SetActive(false);

            _shipOrdersText = CreateText(body.transform, "No queued sailing orders.", 13, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.80f, 0.90f, 0.96f));
            _shipOrdersText.supportRichText = true;
            SetRect(_shipOrdersText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(16f, 66f), new Vector2(-16f, -144f));

            var actRow = CreatePanel(body.transform, "ShipActionsRow", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(16f, 14f), new Vector2(-16f, 56f), Color.clear);
            var hlg = actRow.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 8f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;

            CreateButton(actRow.transform, "SHIP STATUS (+ship)", new Color(0.16f, 0.42f, 0.54f), () => OnCommandRequested?.Invoke("+ship"));
            CreateButton(actRow.transform, "CARGO MANIFEST [I]", new Color(0.18f, 0.48f, 0.42f), () =>
            {
                SetOpen(false);
                if (OnOpenInventoryRequested != null) OnOpenInventoryRequested.Invoke();
                else OnCommandRequested?.Invoke("+ship/hold");
            });
            CreateButton(actRow.transform, "SAILING ORDERS", new Color(0.46f, 0.32f, 0.14f), () => OnCommandRequested?.Invoke("+ship/orders"));
            CreateButton(actRow.transform, "SAILING PLANNER", new Color(0.18f, 0.36f, 0.58f), () =>
            {
                SetOpen(false);
                OnOpenSailingPlanRequested?.Invoke();
            });
        }

        private void BuildSpaceFitTab(Transform parent)
        {
            var body = CreatePanel(parent, "TabSpaceFit", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(16f, 14f), new Vector2(-16f, -92f), new Color(0.04f, 0.08f, 0.13f, 0.85f));
            _tabBodies[2] = body;

            _spaceFitHeaderText = CreateText(body.transform, "ORBITAL FIRE CONTROL & HELM TELEMETRY", 14, FontStyle.Bold, TextAnchor.UpperLeft, new Color(1f, 0.82f, 0.44f));
            _spaceFitHeaderText.supportRichText = true;
            SetRect(_spaceFitHeaderText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(16f, -72f), new Vector2(-16f, -12f));

            _spaceMountsText = CreateText(body.transform, "Seat at the Bridge Helm in space to inspect live mount readiness, magazines, and lock solutions.", 13, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.84f, 0.92f, 0.98f));
            _spaceMountsText.supportRichText = true;
            SetRect(_spaceMountsText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(16f, 66f), new Vector2(-16f, -80f));

            var actRow = CreatePanel(body.transform, "SpaceFitActions", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(16f, 14f), new Vector2(-16f, 56f), Color.clear);
            var hlg = actRow.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 8f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;

            _spaceTacScanBtn = CreateButton(actRow.transform, "TAC SCAN (+tac/scan)", new Color(0.16f, 0.46f, 0.40f), () => DispatchSpaceFitAction("scan"));
            _spaceEmconGhostBtn = CreateButton(actRow.transform, "EMCON GHOST", new Color(0.18f, 0.28f, 0.46f), () => DispatchSpaceFitAction("ghost"));
            _spaceEmconStdBtn = CreateButton(actRow.transform, "EMCON STANDARD", new Color(0.16f, 0.36f, 0.42f), () => DispatchSpaceFitAction("standard"));
            CreateButton(actRow.transform, "SOLAR CHART [M]", new Color(0.22f, 0.34f, 0.56f), () =>
            {
                SetOpen(false);
                OnOpenSolarChartRequested?.Invoke();
            });
        }

        public bool ClickSpaceFitActionForTests(string actionKey) => DispatchSpaceFitAction(actionKey);

        private bool DispatchSpaceFitAction(string actionKey)
        {
            if (_space != null && (_space.IsHullWrecked || _space.IsDockingActive))
                return false;
            string k = (actionKey ?? string.Empty).Trim().ToLowerInvariant();
            switch (k)
            {
                case "scan":
                    OnCommandRequested?.Invoke("+tac/scan");
                    return true;
                case "ghost":
                    OnCommandRequested?.Invoke("+helm/emcon ghost");
                    return true;
                case "standard":
                    OnCommandRequested?.Invoke("+helm/emcon standard");
                    return true;
                default:
                    return false;
            }
        }

        private void BuildGroundArenaTab(Transform parent)
        {
            var body = CreatePanel(parent, "TabGroundArena", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(16f, 14f), new Vector2(-16f, -92f), new Color(0.04f, 0.08f, 0.13f, 0.85f));
            _tabBodies[3] = body;

            var leftCard = CreatePanel(body.transform, "SurfaceRigCard", new Vector2(0f, 0f), new Vector2(0.49f, 1f), new Vector2(12f, 66f), new Vector2(-6f, -12f), new Color(0.05f, 0.10f, 0.15f, 0.92f));
            _surfaceRigText = CreateText(leftCard.transform, "SURFACE ROVER STATUS", 13, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.94f, 0.96f));
            _surfaceRigText.supportRichText = true;
            SetRect(_surfaceRigText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 10f), new Vector2(-12f, -10f));

            var rightCard = CreatePanel(body.transform, "ArenaRigCard", new Vector2(0.51f, 0f), new Vector2(1f, 1f), new Vector2(6f, 66f), new Vector2(-12f, -12f), new Color(0.06f, 0.09f, 0.15f, 0.92f));
            _arenaRigText = CreateText(rightCard.transform, "OOC ARENA COMBAT RIG", 13, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.92f, 0.90f, 0.96f));
            _arenaRigText.supportRichText = true;
            SetRect(_arenaRigText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 10f), new Vector2(-12f, -10f));

            _standardGroundActionsRow = CreatePanel(body.transform, "GroundArenaActions", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(12f, 14f), new Vector2(-12f, 56f), Color.clear);
            var hlg = _standardGroundActionsRow.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 8f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;

            CreateButton(_standardGroundActionsRow.transform, "ROVER STATUS (+tv)", new Color(0.44f, 0.34f, 0.14f), () =>
            {
                int slot = _surface != null ? Mathf.Max(1, _surface.AddressedRigSlot) : 1;
                OnCommandRequested?.Invoke($"+tv/{slot}");
            });
            CreateButton(_standardGroundActionsRow.transform, "ROVER SCAN", new Color(0.16f, 0.44f, 0.52f), () => OnCommandRequested?.Invoke("surface:scan"));
            CreateButton(_standardGroundActionsRow.transform, "ARENA STATUS", new Color(0.46f, 0.20f, 0.24f), () => OnCommandRequested?.Invoke("status"));
            CreateButton(_standardGroundActionsRow.transform, "SIM LOBBY", new Color(0.24f, 0.34f, 0.52f), () => OnCommandRequested?.Invoke("sim status"));

            _arenaRigActionsRow = CreatePanel(body.transform, "ArenaRigActions", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(12f, 14f), new Vector2(-12f, 56f), Color.clear);
            var ahlg = _arenaRigActionsRow.AddComponent<HorizontalLayoutGroup>();
            ahlg.spacing = 8f;
            ahlg.childControlWidth = true;
            ahlg.childControlHeight = true;
            ahlg.childForceExpandWidth = true;

            _arenaScanBtn = CreateButton(_arenaRigActionsRow.transform, "SCAN SECTOR", new Color(0.14f, 0.44f, 0.52f), () => DispatchArenaDossierAction("scan"));
            _arenaEmconBtn = CreateButton(_arenaRigActionsRow.transform, "EMCON TOGGLE", new Color(0.32f, 0.24f, 0.50f), () => DispatchArenaDossierAction("emcon"));
            CreateButton(_arenaRigActionsRow.transform, "MIND CARD", new Color(0.16f, 0.42f, 0.36f), () => DispatchArenaDossierAction("mind_card"));
            CreateButton(_arenaRigActionsRow.transform, "STATUS", new Color(0.46f, 0.22f, 0.22f), () => DispatchArenaDossierAction("status"));
            CreateButton(_arenaRigActionsRow.transform, "MATCH HISTORY", new Color(0.24f, 0.34f, 0.48f), () => OnCommandRequested?.Invoke("sim history"));
            _arenaRigActionsRow.SetActive(false);
        }

        public bool ClickArenaDossierActionForTests(string actionKey) => DispatchArenaDossierAction(actionKey);

        private bool DispatchArenaDossierAction(string actionKey)
        {
            string k = (actionKey ?? string.Empty).Trim().ToLowerInvariant();
            bool arenaWreck = _arena?.State != null && _arena.State.IsWreck;
            switch (k)
            {
                case "scan":
                    if (arenaWreck) return false;
                    OnArenaActionRequested?.Invoke("scan");
                    return true;
                case "emcon":
                    if (arenaWreck || (_arena?.State != null && !_arena.State.HasEcm)) return false;
                    bool silent = _arena?.State != null && _arena.State.EmconSilent;
                    OnArenaActionRequested?.Invoke(silent ? "emcon on" : "emcon off");
                    return true;
                case "mind_card":
                    OnArenaActionRequested?.Invoke("MIND CARD");
                    return true;
                case "status":
                    OnArenaActionRequested?.Invoke("status");
                    return true;
                default:
                    return false;
            }
        }

        private void BuildRulesetAndUnitTab(Transform parent)
        {
            var body = CreatePanel(parent, "TabRulesetAndUnit", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(16f, 14f), new Vector2(-16f, -92f), new Color(0.04f, 0.08f, 0.13f, 0.85f));
            _tabBodies[4] = body;

            var leftCard = CreatePanel(body.transform, "RulesetSheetCard", new Vector2(0f, 0f), new Vector2(0.49f, 1f), new Vector2(12f, 66f), new Vector2(-6f, -12f), new Color(0.05f, 0.09f, 0.15f, 0.94f));
            _rulesetSheetText = CreateText(leftCard.transform, "RULESET CHARACTER SHEET\nWaiting for live `*.sheet` frame...", 12, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.88f, 0.94f, 0.98f));
            _rulesetSheetText.supportRichText = true;
            SetRect(_rulesetSheetText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 10f), new Vector2(-12f, -10f));

            var rightCard = CreatePanel(body.transform, "UnitChassisCard", new Vector2(0.51f, 0f), new Vector2(1f, 1f), new Vector2(6f, 66f), new Vector2(-12f, -12f), new Color(0.05f, 0.10f, 0.14f, 0.94f));
            _unitChassisText = CreateText(rightCard.transform, "TACTICAL UNIT CHASSIS & VITALS\nWaiting for live `*.unit` / `*.vitals` frames...", 12, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.90f, 0.94f, 0.98f));
            _unitChassisText.supportRichText = true;
            SetRect(_unitChassisText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 10f), new Vector2(-12f, -10f));

            var actRow = CreatePanel(body.transform, "RulesetUnitActions", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(12f, 14f), new Vector2(-12f, 56f), Color.clear);
            var hlg = actRow.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 8f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;

            CreateButton(actRow.transform, "REFRESH SHEET", new Color(0.16f, 0.44f, 0.56f), () => OnRefreshSheetRequested?.Invoke());
            CreateButton(actRow.transform, "REFRESH UNIT & VITALS", new Color(0.18f, 0.48f, 0.40f), () => OnRefreshUnitAndVitalsRequested?.Invoke());
        }

        public bool ApplySheetPanel(JsonNode raw)
        {
            if (raw == null || raw.IsNull)
            {
                LiveSheet = null;
                RefreshRulesetAndUnitTab();
                return true;
            }
            if (!LiveSheetDocument.TryDecode(raw, out var doc))
                return false;
            LiveSheet = doc;
            RefreshRulesetAndUnitTab();
            return true;
        }

        public bool ApplyVitalsPanel(string feed, JsonNode raw)
        {
            bool ok = LiveVitals.Apply(feed, raw);
            if (ok)
            {
                RefreshPilotTab();
                RefreshRulesetAndUnitTab();
            }
            return ok;
        }

        public void ResetVitalsWatermarks()
        {
            LiveVitals.ResetWatermarks();
        }

        public bool ApplyUnitChassisPanel(JsonNode raw)
        {
            if (raw == null || raw.IsNull)
            {
                LiveUnitChassis = null;
                RefreshRulesetAndUnitTab();
                return true;
            }
            if (!LiveUnitChassisView.TryDecode(raw, out var view))
                return false;
            LiveUnitChassis = view;
            RefreshRulesetAndUnitTab();
            return true;
        }

        public void BindTradeState(TacSimTradeAndShipState trade)
        {
            _trade = trade;
            if (IsOpen)
            {
                RefreshPilotTab();
                RefreshShipCargoTab();
            }
        }

        public void BindSources(
            TacSimTradeAndShipState trade,
            SpaceFlightController space,
            SurfaceMiningController surface,
            OocArenaController arena)
        {
            _trade = trade;
            _space = space;
            _surface = surface;
            _arena = arena;
            RefreshContents();
        }

        public void BindQuestJournal(TacSimQuestJournal journal)
        {
            if (_questJournal == journal) return;
            if (_questJournal != null)
                _questJournal.OnQuestsPanelUpdated -= HandleQuestsUpdated;
            _questJournal = journal;
            if (_questJournal != null)
                _questJournal.OnQuestsPanelUpdated += HandleQuestsUpdated;
            if (IsOpen) RefreshPilotTab();
        }

        private void HandleQuestsUpdated()
        {
            if (IsOpen)
            {
                RefreshPilotTab();
                RefreshShipCargoTab();
            }
        }

        private void OnDestroy()
        {
            if (_questJournal != null)
                _questJournal.OnQuestsPanelUpdated -= HandleQuestsUpdated;
        }

        public void SetPilotContext(
            string pilotName,
            string locationName,
            string hullBadge,
            TacSimActiveStage stage,
            PlayerAvatarPreset? currentAvatar = null)
        {
            if (!string.IsNullOrWhiteSpace(pilotName)) _pilotName = pilotName.Trim();
            if (!string.IsNullOrWhiteSpace(locationName)) _locationName = locationName.Trim();
            if (!string.IsNullOrWhiteSpace(hullBadge)) _hullBadge = hullBadge.Trim();
            _activeStage = stage;
            if (currentAvatar.HasValue)
                ApplyAvatarChoice(currentAvatar.Value, notify: false);
            if (IsOpen)
                RefreshContents();
        }

        public void SetOpen(bool open)
        {
            if (_modalRoot == null) return;
            _modalRoot.SetActive(open);
            if (!open)
            {
                _twice.Disarm();
                _previewStudio?.SetActive(false);
                // Review B-54: Revert unsaved draft avatar preview back to the last committed profile on close.
                if (_committedAvatar != null &&
                    (_draftAvatar == null || !string.Equals(_draftAvatar.ToWireSpec(), _committedAvatar.ToWireSpec(), StringComparison.Ordinal)))
                {
                    _draftAvatar = _committedAvatar.Clone();
                    _draftAvatar.ClampForArchetype();
                    _selectedAvatar = _draftAvatar.Archetype;
                    RefreshAvatarCustomizerControls();
                    OnAvatarProfilePreviewed?.Invoke(_committedAvatar.Clone());
                }
                return;
            }
            if (ActiveTab == CharacterSheetTab.Pilot &&
                (_activeStage == TacSimActiveStage.SimulatorArena || _activeStage == TacSimActiveStage.PlanetarySurface))
            {
                SelectTab(CharacterSheetTab.GroundArena);
                return;
            }
            UpdatePreviewStudioVisibility();
            RefreshContents();
        }

        public void ToggleOpen() => SetOpen(!IsOpen);

        public void ResetSessionState()
        {
            _pilotName = "Unattached Pilot";
            _locationName = "Ceres Freeport";
            _hullBadge = "NO CHARTER";
            _activeStage = TacSimActiveStage.StationWalk;
            LiveSheet = null;
            LiveUnitChassis = null;
            LiveVitals.Clear();
            ClearLookParts();
            SetOpen(false);
        }

        public void SelectTab(CharacterSheetTab tab)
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
                _tabImages[i].color = (i == idx)
                    ? new Color(0.20f, 0.56f, 0.78f, 1f)
                    : new Color(0.11f, 0.20f, 0.30f, 0.95f);
            }
            UpdatePreviewStudioVisibility();
            RefreshContents();
        }

        private void UpdatePreviewStudioVisibility()
        {
            if (_previewStudio == null) return;
            bool show = IsOpen && ActiveTab == CharacterSheetTab.Pilot;
            _previewStudio.SetActive(show);
            if (show)
            {
                if (_previewRawImage != null && _previewStudio.PreviewTexture != null)
                    _previewRawImage.texture = _previewStudio.PreviewTexture;
                _previewStudio.ApplyProfile(_assetCatalog, _draftAvatar);
                RefreshAvatarCustomizerControls();
            }
        }

        public void ApplyAvatarChoice(PlayerAvatarPreset preset, bool notify)
        {
            _selectedAvatar = preset;
            if (_draftAvatar == null)
                _draftAvatar = TacSimAvatarProfile.CreateDefault(preset);
            else
                _draftAvatar.SwitchArchetype(preset);
            RefreshAvatarCustomizerControls();
            if (_previewStudio != null && IsOpen && ActiveTab == CharacterSheetTab.Pilot)
                _previewStudio.ApplyProfile(_assetCatalog, _draftAvatar);
            if (notify)
            {
                OnAvatarPresetSelected?.Invoke(preset);
                OnAvatarProfilePreviewed?.Invoke(_draftAvatar.Clone());
            }
        }

        private void Update()
        {
            if (!IsOpen) return;
            if (Time.unscaledTime < _nextAutoRefreshAt) return;
            _nextAutoRefreshAt = Time.unscaledTime + 0.35f;
            RefreshContents();
        }

        public void RefreshContents()
        {
            if (_subtitleText != null)
                _subtitleText.text = $"STAGE: {FormatStageLabel(_activeStage)}";

            RefreshPilotTab();
            RefreshShipCargoTab();
            RefreshSpaceFitTab();
            RefreshGroundArenaTab();
            RefreshRulesetAndUnitTab();
        }

        private void RefreshPilotTab()
        {
            if (_pilotSummaryText == null) return;
            string credits = _trade != null ? _trade.CreditsText : "— cr";
            string venue = _trade != null && !string.IsNullOrEmpty(_trade.ActiveVenue) ? _trade.ActiveVenue : _locationName;
            string hullRef = _trade != null && !string.IsNullOrEmpty(_trade.ShipHullId) ? _trade.ShipHullId : "—";

            var sb = new StringBuilder(384);
            sb.AppendFormat("<color=#66EEFF><b>PILOT:</b></color> <b>{0}</b>\n", MushProtocol.EscapeUnityRichText(_pilotName));
            sb.AppendFormat("<color=#66EEFF><b>LOCATION:</b></color> {0}\n", MushProtocol.EscapeUnityRichText(venue));
            sb.AppendFormat("<color=#66EEFF><b>ACTIVE STAGE:</b></color> {0}\n", FormatStageLabel(_activeStage));
            sb.AppendFormat("<color=#66EEFF><b>CHARTER / HULL:</b></color> {0}  (Ref: {1})\n",
                MushProtocol.EscapeUnityRichText(_hullBadge),
                MushProtocol.EscapeUnityRichText(hullRef));
            sb.AppendFormat("<color=#66FFAA><b>AVAILABLE CREDITS:</b></color> <b>{0}</b>\n", MushProtocol.EscapeUnityRichText(credits));
            var standing = _trade != null
                ? TacSimEconomyParsers.ParseAccountStandingLines(_trade.AccountStandingLines)
                : new ParsedAccountStanding();
            _lastAccountStanding = standing;
            if (standing.HasCredit)
            {
                if (standing.HasCreditAccount)
                {
                    sb.AppendFormat("<color=#88E5B8><b>CREDIT LINE:</b></color> Posted {0} · Held {1} · Available <b>{2}</b>\n",
                        MushProtocol.EscapeUnityRichText(standing.PostedText),
                        MushProtocol.EscapeUnityRichText(standing.HeldText),
                        MushProtocol.EscapeUnityRichText(standing.AvailableText));
                }
                else
                {
                    sb.Append("<color=#FFAA66><b>CREDIT LINE:</b></color> No credit account open\n");
                }
            }
            if (standing.HasLicense)
            {
                string licHex = standing.LicenseState == "active" ? "#55EE99"
                    : (standing.LicenseState == "grace" || standing.LicenseState == "preview") ? "#FFDD66"
                    : "#FF7766";
                sb.AppendFormat("<color={0}><b>PROSPECTING LICENSE:</b></color> <b>[{1}]</b> — {2}\n",
                    licHex,
                    MushProtocol.EscapeUnityRichText(standing.LicenseBadgeLabel),
                    MushProtocol.EscapeUnityRichText(standing.LicenseDetail));
            }
            if (_licenseActionBtn != null)
            {
                _licenseActionBtn.interactable = standing.LicenseState != "suspended";
                ShowLicenseWaits(_twice.IsArmed(LicenseBuy));
            }
            var cond = _trade != null
                ? TacSimSortieParsers.ParsePilotConditionLines(_trade.PilotConditionLines)
                : new ParsedPilotCondition();
            _lastPilotCondition = cond;
            if (cond.HasStatus)
            {
                string condHex = cond.Severity == "fit" ? "#55EE99"
                    : (cond.Severity == "injured" || cond.Severity == "processing") ? "#FFDD66"
                    : "#FF7766";
                string extra = !string.IsNullOrEmpty(cond.TreatmentPort)
                    ? $" · Treatment at {cond.TreatmentPort}{(cond.InMedicalRoom ? "'s medical room" : string.Empty)} ({cond.TreatmentHoursText})"
                    : (cond.NeedsPortForTreatment ? " · Stand at an IC port medical room to treat" : string.Empty);
                string extExtra = !string.IsNullOrEmpty(cond.ExtractionPort)
                    ? $" · Extraction to {cond.ExtractionPort} ({cond.ExtractionHoursText})"
                    : string.Empty;
                sb.AppendFormat("<color={0}><b>MEDICAL / CONDITION:</b></color> <b>[{1}]</b> {2}{3}{4}\n",
                    condHex,
                    MushProtocol.EscapeUnityRichText(cond.BadgeLabel),
                    MushProtocol.EscapeUnityRichText(cond.LocationText),
                    MushProtocol.EscapeUnityRichText(extra),
                    MushProtocol.EscapeUnityRichText(extExtra));
            }
            if (_extractActionBtn != null)
                _extractActionBtn.interactable = cond.CanRequestExtract;
            string vitalsCompact = LiveVitals.FormatRichSummary(compact: true);
            if (!string.IsNullOrEmpty(vitalsCompact))
                sb.Append(vitalsCompact).Append('\n');

            var qPanel = _questJournal?.LatestPanel;
            if (qPanel != null)
            {
                string tourSnap = _questJournal.GuidedTourProgressSnapshot;
                if (!string.IsNullOrEmpty(tourSnap))
                {
                    bool allDone = _questJournal.TryGetGuidedTourProgress(out _, out _, out _, out bool doneAll) && doneAll;
                    string tourCol = allDone ? "#55EE99" : "#FFDD44";
                    sb.AppendFormat("<color={0}><b>GUIDED TOUR:</b></color> <b>{1}</b>\n", tourCol, MushProtocol.EscapeUnityRichText(tourSnap));
                }
                string roadmapSnap = _questJournal.GuidedTourRoadmapSnapshot;
                if (!string.IsNullOrEmpty(roadmapSnap))
                {
                    sb.AppendFormat("<color=#99CCEE>{0}</color>\n", MushProtocol.EscapeUnityRichText(roadmapSnap));
                }
                var activeQuest = _questJournal.GetTrackedActiveQuest();
                if (activeQuest != null)
                {
                    int done = 0;
                    for (int i = 0; i < activeQuest.Checkpoints.Count; i++)
                    {
                        if (activeQuest.Checkpoints[i].Checked || activeQuest.Checkpoints[i].LiveReady)
                            done++;
                    }
                    int stepNo = TacSimQuestJournal.GuidedStepNumber(activeQuest.Key);
                    string stepTag = stepNo > 0 ? $" [Step {stepNo}/7]" : string.Empty;
                    string prog = activeQuest.Checkpoints.Count > 0 ? $" ({done}/{activeQuest.Checkpoints.Count})" : string.Empty;
                    bool hasHold = _questJournal.TryGetQuestHoldReadinessSummary(activeQuest, out string holdSummary, out bool holdReady);
                    bool recoverRigFirst = hasHold && holdSummary.StartsWith("[RECOVER RIG FIRST]", StringComparison.Ordinal);
                    string readyTag = recoverRigFirst
                        ? " <color=#FF7766>[RECOVER RIG FIRST]</color>"
                        : ((activeQuest.CanFinishNow || activeQuest.ReadyToFinish) ? " [READY]" : string.Empty);
                    string activeHeaderHex = recoverRigFirst ? "#FF7766" : "#FFDD44";
                    string next = !string.IsNullOrEmpty(activeQuest.NextStep) ? $" — {MushProtocol.EscapeUnityRichText(activeQuest.NextStep)}" : string.Empty;
                    sb.AppendFormat("<color={0}><b>ACTIVE QUEST:</b></color> <b>{1}</b>{2}{3}{4}{5}  |  Completed: {6}\n",
                        activeHeaderHex,
                        MushProtocol.EscapeUnityRichText(activeQuest.Title),
                        stepTag,
                        prog,
                        readyTag,
                        next,
                        qPanel.Completed.Count);
                    if (hasHold)
                    {
                        string holdHex = holdReady
                            ? "#55EE99"
                            : (recoverRigFirst ? "#FF7766" : "#FFDD44");
                        sb.AppendFormat("<color={0}><b>{1}</b></color>\n", holdHex, MushProtocol.EscapeUnityRichText(holdSummary));
                    }
                    if (!recoverRigFirst && _questJournal.TryGetQuestPreflightReadinessSummary(activeQuest, out string pfSummary, out _))
                    {
                        string pfHex = TacSimQuestJournal.PreflightColorHex(pfSummary);
                        sb.AppendFormat("<color={0}><b>{1}</b></color>\n", pfHex, MushProtocol.EscapeUnityRichText(pfSummary));
                    }
                    if (activeQuest.CanFinishNow && !recoverRigFirst)
                    {
                        sb.Append("<color=#55EE99><b>[?] READY TO TURN IN HERE</b></color> — Press <b>[J]</b>\n");
                    }
                    else if (_questJournal.TryGetStowageAwareSuggestedCommand(activeQuest, out string sugLbl, out string sugCmd) &&
                             !IsPilotNextCommandBlocked(sugCmd))
                    {
                        string cleanCmd = (sugCmd ?? string.Empty).Trim();
                        string displayAction = !string.IsNullOrEmpty(cleanCmd) &&
                                               sugLbl.IndexOf(cleanCmd, StringComparison.OrdinalIgnoreCase) >= 0
                            ? sugLbl
                            : $"{sugLbl} ({cleanCmd})";
                        string cmdHex = recoverRigFirst ? "#FF7766" : "#77DDFF";
                        sb.AppendFormat("<color={0}><b>NEXT CMD:</b></color> {1}  <color=#88AAC8>[J]</color>\n",
                            cmdHex,
                            MushProtocol.EscapeUnityRichText(displayAction));
                    }

                    int otherReadyCount = 0;
                    string firstOtherReadyTitle = string.Empty;
                    for (int i = 0; i < qPanel.Active.Count; i++)
                    {
                        var other = qPanel.Active[i];
                        bool otherRecoverRig = other != null &&
                            _questJournal.TryGetQuestHoldReadinessSummary(other, out string otherHold, out _) &&
                            otherHold.StartsWith("[RECOVER RIG FIRST]", StringComparison.Ordinal);
                        if (other != null && other.Key != activeQuest.Key && other.CanFinishNow && !otherRecoverRig)
                        {
                            if (otherReadyCount == 0)
                                firstOtherReadyTitle = other.Title;
                            otherReadyCount++;
                        }
                    }
                    if (otherReadyCount == 1)
                    {
                        sb.AppendFormat("<color=#55EE99><b>[?] READY HERE:</b></color> <b>{0}</b> [J]\n",
                            MushProtocol.EscapeUnityRichText(firstOtherReadyTitle));
                    }
                    else if (otherReadyCount > 1)
                    {
                        sb.AppendFormat("<color=#55EE99><b>[?] READY HERE:</b></color> <b>{0} quests ready to turn in</b> [J]\n",
                            otherReadyCount);
                    }
                    if (qPanel.Available.Count > 0)
                    {
                        sb.AppendFormat("<color=#FFDD44><b>[!] {0} {1} HERE</b></color> [J]\n",
                            qPanel.Available.Count,
                            qPanel.Available.Count == 1 ? "OFFER" : "OFFERS");
                    }
                }
                else if (qPanel.Available.Count > 0)
                {
                    var topOffer = _questJournal.GetPrioritizedAvailableOffer() ?? qPanel.Available[0];
                    int offerStepNo = TacSimQuestJournal.GuidedStepNumber(topOffer.Key);
                    string offerStepTag = offerStepNo > 0 ? $" [Step {offerStepNo}/7]" : string.Empty;
                    string extraTag = qPanel.Available.Count > 1 ? $" (+{qPanel.Available.Count - 1} more)" : string.Empty;
                    sb.AppendFormat("<color=#FFDD44><b>QUEST AVAILABLE:</b></color> <b>{0}</b>{1}{2}  |  Completed: {3}\n",
                        MushProtocol.EscapeUnityRichText(topOffer.Title),
                        extraTag,
                        offerStepTag,
                        qPanel.Completed.Count);
                }
                else if (_questJournal.TryGetNextGuidedOffer(out var nextOffer))
                {
                    sb.AppendFormat("<color=#FFDD44><b>NEXT GUIDED ({0}/7):</b></color> <b>{1}</b> — speak with {2} ({3})  |  Completed: {4}\n",
                        nextOffer.Step,
                        MushProtocol.EscapeUnityRichText(nextOffer.ShortLabel),
                        MushProtocol.EscapeUnityRichText(nextOffer.GiverLabel),
                        MushProtocol.EscapeUnityRichText(nextOffer.GiverRoomName),
                        qPanel.Completed.Count);
                    string curPort = _trade != null && !string.IsNullOrEmpty(_trade.AboardDockedPortHint)
                        ? _trade.AboardDockedPortHint
                        : (_trade != null && !string.IsNullOrEmpty(_trade.ActiveVenue) ? _trade.ActiveVenue : _locationName);
                    bool spaceSailBlocked = _space != null && (_space.IsHullWrecked || _space.IsDockingActive);
                    if (!spaceSailBlocked && _questJournal.TryGetNextGuidedOfferDestination(curPort, out var nextDest))
                    {
                        sb.AppendFormat("<color=#77DDFF><b>SAIL TO NEXT GIVER:</b></color> +ship/plan {0} ({1})  <color=#88AAC8>[J]</color>\n",
                            MushProtocol.EscapeUnityRichText(nextDest.PortId),
                            MushProtocol.EscapeUnityRichText(nextDest.PortLabel));
                        if (_questJournal.TryGetNextGuidedOfferPreflightSummary(curPort, out string pfSum, out _))
                        {
                            string pfCol = TacSimQuestJournal.PreflightColorHex(pfSum);
                            sb.AppendFormat("<color={0}><b>{1}</b></color>\n", pfCol, MushProtocol.EscapeUnityRichText(pfSum));
                        }
                    }
                }
                else if (_questJournal.TryGetGuidedTourProgress(out int tourDone, out int tourTotal, out _, out bool allTourDone) && allTourDone)
                {
                    string jobsPart = IsAboardAshoreBlocked ? string.Empty : "  |  <color=#77DDFF>Jobs Board:</color> +market/jobs";
                    sb.AppendFormat("<color=#55EE99><b>★ CORRIDOR CAPTAIN ({0}/{1})</b></color> — Guided Tour Complete{2}  |  Completed: {3}\n",
                        tourDone,
                        tourTotal,
                        jobsPart,
                        qPanel.Completed.Count);
                }
                else if (qPanel.Completed.Count > 0)
                {
                    sb.AppendFormat("<color=#66FFAA><b>QUESTS COMPLETED:</b></color> {0}\n", qPanel.Completed.Count);
                }
            }

            if (_arena != null && _arena.TournamentDrills != null && _arena.TournamentDrills.Count > 0)
            {
                var simCareer = TacSimMissionOverlays.ComputeShipSimCareerSummary(_arena.TournamentDrills);
                if (simCareer != null)
                {
                    string headCol = simCareer.AllAce ? "#55EEFF" : "#FFE066";
                    string nextPart = _arena.IsShipSimBay && !string.IsNullOrEmpty(simCareer.RecommendedActionLabel)
                        ? $"  |  <color=#77EEFF>Next:</color> {MushProtocol.EscapeUnityRichText(simCareer.RecommendedActionLabel)}"
                        : string.Empty;
                    sb.AppendFormat("<color={0}><b>SIMULATOR HONORS:</b></color> {1}{2}\n",
                        headCol,
                        MushProtocol.EscapeUnityRichText(simCareer.PlainSummaryText),
                        nextPart);
                }
            }

            sb.Append("<color=#88AAC8>Shortcuts: [Ctrl+K] Palette  [F1] Keys/Macros  [J] Quests  [C] Sheet  [M] Chart  [G] Ground  [N] Nav</color>");
            _pilotSummaryText.text = sb.ToString();
        }

        private void RefreshRulesetAndUnitTab()
        {
            if (_rulesetSheetText != null)
            {
                _rulesetSheetText.text = LiveSheet != null
                    ? LiveSheet.FormatRichSummary()
                    : "<color=#66EEFF><b>RULESET CHARACTER SHEET</b></color>\n\nNo live `*.sheet` payload received for this world yet.\nClick <b>REFRESH SHEET</b> to query the server.";
            }

            if (_unitChassisText != null)
            {
                var sb = new StringBuilder(512);
                if (LiveUnitChassis != null)
                {
                    sb.AppendLine(LiveUnitChassis.FormatRichSummary());
                }
                else
                {
                    sb.AppendLine("<color=#FFCC66><b>TACTICAL UNIT CHASSIS</b></color>");
                    sb.AppendLine("No tactical unit active: take a station or click <b>REFRESH UNIT &amp; VITALS</b>.");
                }

                string vitalsFull = LiveVitals.FormatRichSummary(compact: false);
                if (!string.IsNullOrEmpty(vitalsFull))
                {
                    sb.AppendLine();
                    sb.Append(vitalsFull);
                }
                _unitChassisText.text = sb.ToString().TrimEnd();
            }
        }

        /// <summary>While RELEASE CHARTER waits for its second press, the header names what the release gives up.</summary>
        private void ShowCoopReleaseWarning()
        {
            string hull = _lastCoopStatement != null ? _lastCoopStatement.HullName : string.Empty;
            if (_coopBuyoutHeaderText != null && _twice.IsArmed("+coop/release", hull))
                _coopBuyoutHeaderText.text =
                    $"<color=#FFCC66><b>Ends the charter and gives up {MushProtocol.EscapeUnityRichText(hull)}, with the fuel and stores aboard. The stake stays yours.</b></color>";
        }

        private void RefreshShipCargoTab()
        {
            if (_shipIdentityText == null) return;
            string hullRef = _trade != null && !string.IsNullOrEmpty(_trade.ShipHullId) ? _trade.ShipHullId : "None";
            string portHint = _trade != null && !string.IsNullOrEmpty(_trade.AboardDockedPortHint) ? _trade.AboardDockedPortHint : "Undocked / Unknown";
            bool shipWrecked = _space != null && _space.IsHullWrecked;
            bool shipDocking = _space != null && _space.IsDockingActive;
            string shipStatusTag =
                (shipWrecked ? "   <color=#FF6655><b>[HULL WRECKED]</b></color>" : string.Empty) +
                (shipDocking ? "   <color=#66DDFF><b>[DOCKING]</b></color>" : string.Empty);
            _shipIdentityText.text =
                $"<color=#66EEFF><b>ACTIVE HULL:</b></color> <b>{MushProtocol.EscapeUnityRichText(_hullBadge)}</b>{shipStatusTag}   |   <b>DBREF:</b> {MushProtocol.EscapeUnityRichText(hullRef)}\n" +
                $"<color=#66EEFF><b>BERTH / PORT:</b></color> {MushProtocol.EscapeUnityRichText(portHint)}   |   <b>CREDITS:</b> {MushProtocol.EscapeUnityRichText(_trade?.CreditsText ?? "— cr")}";

            if (_trade != null)
            {
                SetGauge(_massFill, _massLabel, _trade.HoldMassTonnes, Mathf.Max(1, _trade.HoldMassLimitTonnes), $"{_trade.HoldMassTonnes} / {_trade.HoldMassLimitTonnes} t");
                SetGauge(_volFill, _volLabel, _trade.HoldVolumeM3, Mathf.Max(1f, _trade.HoldVolumeLimitM3), $"{_trade.HoldVolumeM3:0.0} / {_trade.HoldVolumeLimitM3:0} m³");
                SetGauge(_tankFill, _tankLabel, _trade.TankTonnes, Mathf.Max(1, _trade.TankLimitTonnes), $"{_trade.TankTonnes} / {_trade.TankLimitTonnes} t");
                SetGauge(_storesFill, _storesLabel, _trade.StoresCrewDays, Mathf.Max(1, _trade.StoresLimitCrewDays), $"{_trade.StoresCrewDays} / {_trade.StoresLimitCrewDays} d");
            }

            // Wave F: Refresh Co-op Charter & Buyout Progress Meter
            CoopBuyoutForecastSnapshot = string.Empty;
            _lastCoopStatement = _trade != null && _trade.CoopStatementLines.Count > 0
                ? TacSimEconomyParsers.ParseCoopStatementLines(_trade.CoopStatementLines)
                : null;
            bool showCoopMeter = _lastCoopStatement != null && _lastCoopStatement.HasStatement;
            if (_coopBuyoutPanel != null)
            {
                _coopBuyoutPanel.SetActive(showCoopMeter);
                if (showCoopMeter)
                {
                    if (_trade != null &&
                        _trade.TryEvaluateCoopBuyoutForecast(
                            _lastCoopStatement.CharterStatus,
                            _lastCoopStatement.ShortfallMinor,
                            _lastCoopStatement.SharePermille,
                            out var buyoutForecast))
                    {
                        CoopBuyoutForecastSnapshot = buyoutForecast.SummaryText;
                    }
                    string statusHex = _lastCoopStatement.CharterStatus == "bought_out" ? "#55FF99"
                        : (_lastCoopStatement.CanBuyout ? "#66FFAA"
                        : (_lastCoopStatement.CharterStatus == "in_force" ? "#66DDFF" : "#FFAA55"));
                    if (_coopBuyoutHeaderText != null)
                    {
                        string forecastSuffix = !string.IsNullOrEmpty(CoopBuyoutForecastSnapshot)
                            ? $"  ·  <color=#66EECC>{MushProtocol.EscapeUnityRichText(CoopBuyoutForecastSnapshot)}</color>"
                            : string.Empty;
                        _coopBuyoutHeaderText.text =
                            $"<b>{MushProtocol.EscapeUnityRichText(_lastCoopStatement.HullName)} ({MushProtocol.EscapeUnityRichText(_lastCoopStatement.Mark)})</b> " +
                            $"<color={statusHex}>[{MushProtocol.EscapeUnityRichText(_lastCoopStatement.CharterStatusLabel.ToUpperInvariant())}]</color>  ·  " +
                            $"Sales: {_lastCoopStatement.SalesCount} · Lay {_lastCoopStatement.SharePermille}‰ · Paid {MushProtocol.EscapeUnityRichText(_lastCoopStatement.SharePaidText)}{forecastSuffix}";
                    }
                    ShowCoopReleaseWarning();
                    if (_coopBuyoutFill != null)
                    {
                        float ratio = Mathf.Clamp01(_lastCoopStatement.ProgressPct / 100f);
                        _coopBuyoutFill.rectTransform.anchorMax = new Vector2(ratio, 1f);
                        _coopBuyoutFill.color = _lastCoopStatement.CharterStatus == "bought_out" || _lastCoopStatement.CanBuyout
                            ? new Color(0.16f, 0.78f, 0.48f, 0.94f)
                            : new Color(0.18f, 0.56f, 0.82f, 0.92f);
                    }
                    if (_coopBuyoutBarLabel != null)
                    {
                        _coopBuyoutBarLabel.text = _lastCoopStatement.CharterStatus == "bought_out"
                            ? "100% — BOUGHT OUT · HULL OWNED"
                            : _lastCoopStatement.CanBuyout
                                ? $"{_lastCoopStatement.ProgressPct}% — {_lastCoopStatement.CashAvailableText} / {_lastCoopStatement.BuyoutText} (READY TO BUY OUT)"
                                : $"{_lastCoopStatement.ProgressPct}% — {_lastCoopStatement.CashAvailableText} / {_lastCoopStatement.BuyoutText} ({_lastCoopStatement.ShortfallMinor / 100.0:0.00}cr remaining)";
                    }
                    if (_coopBuyoutBtn != null)
                    {
                        _coopBuyoutBtn.interactable = _lastCoopStatement.CanBuyout;
                        var bImg = _coopBuyoutBtn.GetComponent<Image>();
                        if (bImg != null)
                            bImg.color = _lastCoopStatement.CanBuyout ? new Color(0.14f, 0.58f, 0.36f) : new Color(0.20f, 0.24f, 0.30f);
                    }
                    if (_coopReleaseBtn != null)
                        _coopReleaseBtn.gameObject.SetActive(_lastCoopStatement.CharterStatus == "in_force");
                }
            }
            if (_shipOrdersText != null)
            {
                _shipOrdersText.rectTransform.offsetMax = new Vector2(-16f, showCoopMeter ? -222f : -144f);
            }

            if (_shipOrdersText != null)
            {
                var sb = new StringBuilder(512);
                if (!string.IsNullOrEmpty(CoopBuyoutForecastSnapshot))
                {
                    sb.AppendLine($"<color=#66EECC><b>BUYOUT FORECAST:</b> {MushProtocol.EscapeUnityRichText(CoopBuyoutForecastSnapshot)}</color>");
                }
                if (_questJournal != null)
                {
                    var activeQ = _questJournal.GetTrackedActiveQuest();
                    if (activeQ != null)
                    {
                        bool hasHold = _questJournal.TryGetQuestHoldReadinessSummary(activeQ, out string qHold, out bool qHoldReady);
                        bool recoverRigFirst = hasHold && qHold.StartsWith("[RECOVER RIG FIRST]", StringComparison.Ordinal);
                        string qPf = string.Empty;
                        bool hasPf = !recoverRigFirst && _questJournal.TryGetQuestPreflightReadinessSummary(activeQ, out qPf, out _);
                        if (hasHold || hasPf)
                        {
                            int stepNo = TacSimQuestJournal.GuidedStepNumber(activeQ.Key);
                            string stepTag = stepNo > 0 ? $" [Step {stepNo}/7]" : string.Empty;
                            sb.AppendFormat("<color=#FFDD44><b>QUEST LOGISTICS{0}:</b></color> <b>{1}</b>\n",
                                stepTag,
                                MushProtocol.EscapeUnityRichText(activeQ.Title));
                            if (hasHold)
                            {
                                string holdHex = qHoldReady
                                    ? "#55EE99"
                                    : (qHold.StartsWith("[RECOVER RIG FIRST]", StringComparison.Ordinal) ? "#FF7766" : "#FFDD44");
                                sb.AppendFormat("• <color={0}><b>{1}</b></color>\n", holdHex, MushProtocol.EscapeUnityRichText(qHold));
                            }
                            if (hasPf)
                            {
                                string pfHex = TacSimQuestJournal.PreflightColorHex(qPf);
                                sb.AppendFormat("• <color={0}><b>{1}</b></color>\n", pfHex, MushProtocol.EscapeUnityRichText(qPf));
                            }
                            sb.AppendLine();
                        }
                    }
                    else if (_questJournal.TryGetNextGuidedOffer(out var nextOffer))
                    {
                        string curPort = _trade != null && !string.IsNullOrEmpty(_trade.AboardDockedPortHint)
                            ? _trade.AboardDockedPortHint
                            : (_trade != null && !string.IsNullOrEmpty(_trade.ActiveVenue) ? _trade.ActiveVenue : _locationName);
                        if (!shipWrecked && !shipDocking && _questJournal.TryGetNextGuidedOfferDestination(curPort, out var nextDest))
                        {
                            sb.AppendFormat("<color=#FFDD44><b>NEXT GUIDED ({0}/7):</b></color> Sail to <b>{1}</b> (+ship/plan {2}) — {3}\n\n",
                                nextOffer.Step,
                                MushProtocol.EscapeUnityRichText(nextDest.PortLabel),
                                MushProtocol.EscapeUnityRichText(nextDest.PortId),
                                MushProtocol.EscapeUnityRichText(nextOffer.GiverLabel));
                        }
                    }
                }
                if (_trade != null && !string.IsNullOrEmpty(_trade.ShipHullId))
                {
                    if (_trade.HasActiveVoyage)
                    {
                        string destName = !string.IsNullOrWhiteSpace(_trade.VoyageDestination)
                            ? _trade.VoyageDestination
                            : "Destination";
                        string etaTxt = _trade.FormatCompactVoyageEta();
                        string etaPart = !string.IsNullOrEmpty(etaTxt) ? $" · {MushProtocol.EscapeUnityRichText(etaTxt)}" : string.Empty;
                        string haulPart = _trade.TryEstimateDestinationCargoPayout(destName, out var haulPayout)
                            ? $" · <color=#FFEE88>Hauling {MushProtocol.EscapeUnityRichText(haulPayout.ItemSummary)} (~{haulPayout.EstimatedGrossMinor / 100}cr)</color>"
                            : string.Empty;
                        sb.AppendFormat("<color=#66EEFF><b>Voyage Under Way:</b></color> → <b>{0}</b>{1}{2}\n\n",
                            MushProtocol.EscapeUnityRichText(destName),
                            etaPart,
                            haulPart);
                    }
                    else
                    {
                        string curPort = !string.IsNullOrEmpty(_trade.AboardDockedPortHint)
                            ? _trade.AboardDockedPortHint
                            : _trade.ActiveVenue;
                        string destCode = !string.IsNullOrWhiteSpace(_trade.SelectedDestinationPort)
                            ? _trade.SelectedDestinationPort
                            : "stickney";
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
                            int haveFuelT = _trade.TankTonnes;
                            int haveStoresD = _trade.StoresCrewDays;
                            bool lowFuel = needFuelT > 0 && haveFuelT < needFuelT;
                            bool lowStores = needStoresD > 0 && haveStoresD < needStoresD;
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
                                if (lowFuel) defs.Add($"Low fuel {haveFuelT}/{needFuelT}t (+{needFuelT - haveFuelT}t)");
                                if (lowStores) defs.Add($"Low stores {haveStoresD}/{needStoresD}d (+{needStoresD - haveStoresD}d)");
                                sb.AppendFormat("<color=#FFBB44><b>Corridor Readiness → {0}:</b></color> {1}{2}{3}\n\n",
                                    MushProtocol.EscapeUnityRichText(destLabel),
                                    string.Join(" · ", defs),
                                    etaPart,
                                    cargoPart);
                            }
                            else
                            {
                                sb.AppendFormat($"<color={TacSimQuestJournal.PreflightColorHex(TacSimQuestJournal.PreflightTag(true))}><b>{TacSimQuestJournal.PreflightTag(true)} → {{0}}:</b></color> Empty hull: Fuel {{1}}/{{2}}t · Stores {{3}}/{{4}}d{{5}}{{6}}\n\n",
                                    MushProtocol.EscapeUnityRichText(destLabel),
                                    haveFuelT,
                                    needFuelT,
                                    haveStoresD,
                                    needStoresD,
                                    etaPart,
                                    cargoPart);
                            }
                        }
                    }
                }
                sb.AppendLine("<color=#66DDFF><b>ACTIVE SAILING PLAN & BERTH REGISTRY</b></color>");
                if (_trade != null && _trade.SailingOrderLines.Count > 0)
                {
                    int max = Mathf.Min(_trade.SailingOrderLines.Count, 7);
                    for (int i = 0; i < max; i++)
                        sb.AppendLine("• " + MushProtocol.EscapeUnityRichText(_trade.SailingOrderLines[i]));
                }
                else
                {
                    sb.AppendLine("• No queued sailing orders. Open Sailing Planner or Solar Chart [M] to dry-run burn & depart.");
                }

                if (_trade != null && _trade.BerthDockedHulls.Count > 0)
                {
                    sb.AppendLine();
                    sb.AppendFormat("<color=#FFCC66><b>LOCAL BERTH HULLS ({0}):</b></color> ", _trade.BerthDockedHulls.Count);
                    int shown = Mathf.Min(5, _trade.BerthDockedHulls.Count);
                    for (int i = 0; i < shown; i++)
                    {
                        if (i > 0) sb.Append("  |  ");
                        sb.Append(MushProtocol.EscapeUnityRichText(_trade.BerthDockedHulls[i].Name));
                    }
                }
                _shipOrdersText.text = sb.ToString();
            }
        }

        private bool IsAboardShipContext =>
            _activeStage == TacSimActiveStage.ShipInteriorWalk ||
            _activeStage == TacSimActiveStage.ShipHelmSeated ||
            (_trade != null && !string.IsNullOrEmpty(_trade.AboardDockedPortHint));

        private bool IsAboardSailBlocked =>
            _space != null && (_space.IsHullWrecked || _space.IsDockingActive);

        private bool IsAboardAshoreBlocked =>
            IsAboardShipContext && (IsAboardSailBlocked || (_trade != null && _trade.HasActiveVoyage));

        private bool IsPilotNextCommandBlocked(string rawCmd)
        {
            if (string.IsNullOrWhiteSpace(rawCmd)) return false;
            string cmd = rawCmd.Trim();
            if (IsAboardSailBlocked &&
                (cmd.StartsWith("+ship/plan", StringComparison.OrdinalIgnoreCase) ||
                 cmd.StartsWith("+ship/undock", StringComparison.OrdinalIgnoreCase) ||
                 cmd.StartsWith("+ship/order depart", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(cmd, "sim", StringComparison.OrdinalIgnoreCase) ||
                 cmd.StartsWith("sim ", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
            if (IsAboardAshoreBlocked &&
                (cmd.StartsWith("+ship/undock", StringComparison.OrdinalIgnoreCase) ||
                 cmd.StartsWith("+ship/order depart", StringComparison.OrdinalIgnoreCase) ||
                 cmd.StartsWith("+ship/leave", StringComparison.OrdinalIgnoreCase) ||
                 cmd.StartsWith("+market/", StringComparison.OrdinalIgnoreCase) ||
                 cmd.StartsWith("+tv/bay", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
            return false;
        }

        private void RefreshSpaceFitTab()
        {
            if (_spaceFitHeaderText == null || _spaceMountsText == null) return;
            if (_space == null)
            {
                _spaceFitHeaderText.text = "ORBITAL SPACE STAGE UNAVAILABLE";
                _spaceMountsText.text = string.Empty;
                return;
            }

            bool hullWrecked = _space.IsHullWrecked;
            bool dockingActive = _space.IsDockingActive;
            bool spaceActionsBlocked = hullWrecked || dockingActive;
            bool dryDv = _space.HasDeltaV && _space.DeltaVMps <= 0;
            ApplyActionButtonState(_spaceTacScanBtn, !spaceActionsBlocked, new Color(0.16f, 0.46f, 0.40f));
            ApplyActionButtonState(_spaceEmconGhostBtn, !spaceActionsBlocked, new Color(0.18f, 0.28f, 0.46f));
            ApplyActionButtonState(_spaceEmconStdBtn, !spaceActionsBlocked, new Color(0.16f, 0.36f, 0.42f));

            string emcon = string.IsNullOrEmpty(_space.EmconPosture) ? "STANDARD" : _space.EmconPosture.ToUpperInvariant();
            int throttlePct = Mathf.RoundToInt(Mathf.Clamp01(_space.ThrottlePermille / 1000f) * 100f);
            string lockStr = _space.ActiveLock != null && !string.IsNullOrEmpty(_space.ActiveLock.ShipId)
                ? (spaceActionsBlocked
                    ? $"<color=#FF7766><b>{MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(_space.ActiveLock.Label) ? _space.ActiveLock.ShipId : _space.ActiveLock.Label)}</b></color> ({_space.ActiveLock.RangeM / 1000.0:0.0} km)"
                    : $"<color=#FF7766><b>{MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(_space.ActiveLock.Label) ? _space.ActiveLock.ShipId : _space.ActiveLock.Label)}</b></color> ({_space.ActiveLock.RangeM / 1000.0:0.0} km, {_space.ActiveLock.Facet.ToUpperInvariant()})")
                : (!string.IsNullOrEmpty(_space.SelectedRockId)
                    ? $"<color=#FFCC55>ASTEROID {MushProtocol.EscapeUnityRichText(_space.SelectedRockId)}</color>"
                    : "NONE");

            string statusTags =
                (hullWrecked ? "   <color=#FF6655><b>[HULL WRECKED]</b></color>" : string.Empty) +
                (dockingActive ? "   <color=#66DDFF><b>[DOCKING]</b></color>" : string.Empty) +
                (!hullWrecked && dryDv ? "   <color=#FFBB44><b>[0 dV]</b></color>" : string.Empty);

            _spaceFitHeaderText.text =
                $"TORCH: <b>{throttlePct}%</b>   |   EMCON: <b>{MushProtocol.EscapeUnityRichText(emcon)}</b>   |   CONTACTS: <b>{_space.RadarBlips.Count}</b>   |   TORPEDOES: <b>{_space.LiveTorpedoCount}</b>{statusTags}\n" +
                $"HELD LOCK / TARGET: {lockStr}";

            var sb = new StringBuilder(512);
            sb.AppendLine("<color=#66DDFF><b>SHIP WEAPON MOUNTS & FIRE-CONTROL TELEMETRY</b></color>");
            if (_space.FireMounts.Count == 0)
            {
                sb.AppendLine("• No live weapon mount frames received yet. Sit at the bridge helm and run `+tac/scan` or undock.");
            }
            else
            {
                for (int i = 0; i < _space.FireMounts.Count; i++)
                {
                    var m = _space.FireMounts[i];
                    bool mountDry = m.RoundsMax > 0 && m.Rounds == 0;
                    bool mountInop = m.State == "down" || m.State == "empty" || mountDry;
                    string stLabel = hullWrecked
                        ? "WRECKED"
                        : (mountDry && m.State != "down" ? "EMPTY" : m.State.ToUpperInvariant());
                    string stCol = hullWrecked
                        ? "#FF6655"
                        : (mountInop ? "#FF6655" : (m.State == "ready" ? "#66FF99" : "#FFCC55"));
                    string ammo = m.Rounds >= 0 ? (m.RoundsMax > 0 ? $" | AMMO {m.Rounds}/{m.RoundsMax}" : $" | AMMO {m.Rounds}") : string.Empty;
                    string lockEst = (spaceActionsBlocked || mountInop)
                        ? string.Empty
                        : (m.DamageAtLock >= 0 ? $" | DMG@LOCK {m.DamageAtLock}" : (m.FlightMsAtLock >= 0 ? $" | TOF {m.FlightMsAtLock}ms" : string.Empty));
                    string cd = !hullWrecked && !mountInop && m.ReadyInMs > 0 ? $" ({m.ReadyInMs / 1000f:0.0}s)" : string.Empty;
                    sb.AppendFormat("• <b>{0}</b> [{1}] — <color={2}><b>{3}{4}</b></color>{5}{6}\n",
                        MushProtocol.EscapeUnityRichText(m.Id.ToUpperInvariant()),
                        MushProtocol.EscapeUnityRichText(m.Family.ToUpperInvariant()),
                        stCol,
                        MushProtocol.EscapeUnityRichText(stLabel),
                        cd,
                        ammo,
                        lockEst);
                }
            }
            _spaceMountsText.text = sb.ToString();
        }

        private void RefreshGroundArenaTab()
        {
            if (_surfaceRigText != null)
            {
                var sb = new StringBuilder(320);
                sb.AppendLine("<color=#FFCC66><b>SURFACE PROSPECTOR ROVER (+tv)</b></color>");
                if (_surface != null)
                {
                    sb.AppendFormat("Site: <b>{0}</b>\n", MushProtocol.EscapeUnityRichText(_surface.ActiveSiteTitle));
                    sb.AppendFormat("Rig Slot: <b>#{0}</b>  |  State: <b>{1}</b>\n",
                        _surface.AddressedRigSlot,
                        MushProtocol.EscapeUnityRichText((_surface.RigStateWord ?? "bay").ToUpperInvariant()));
                    sb.AppendFormat("Grid Cell: <b>({0}, {1})</b>  |  Hdg: <b>{2:000}°</b>\n",
                        _surface.AuthoritativeSiteCellX,
                        _surface.AuthoritativeSiteCellY,
                        (_surface.RoverHeadingDeg % 360f + 360f) % 360f);
                    sb.AppendFormat("Hopper: <b>{0} / {1} t</b>  |  Battery: <b>{2}%</b>\n",
                        _surface.HopperLoadedTonnes,
                        _surface.HopperCapacityTonnes,
                        _surface.BatteryPct);
                    sb.AppendFormat("Ore Filter: <b>{0}</b>  |  Hold Free: <b>{1} t</b>\n\n",
                        MushProtocol.EscapeUnityRichText(_surface.ActiveOreFamily.ToUpperInvariant()),
                        _surface.HoldUnreservedTonnes);
                    sb.Append(MushProtocol.EscapeUnityRichText(_surface.StatusSummaryLine));
                }
                else
                {
                    sb.Append("Surface Rover module inactive.");
                }
                _surfaceRigText.text = sb.ToString();
            }

            bool arenaLive = _arena != null && _arena.IsArenaActive && _arena.State != null;
            if (_standardGroundActionsRow != null) _standardGroundActionsRow.SetActive(!arenaLive);
            if (_arenaRigActionsRow != null) _arenaRigActionsRow.SetActive(arenaLive);

            bool arenaWreck = _arena?.State != null && _arena.State.IsWreck;
            bool arenaPowerCold = !arenaWreck && _arena != null && _arena.IsPowerNotOnline;
            bool arenaPowerStarting = arenaPowerCold && string.Equals(_arena.State?.Power, "starting", StringComparison.OrdinalIgnoreCase);
            bool arenaUnarmed = !arenaWreck && _arena != null && _arena.IsUnarmedHull;
            bool arenaAllDry = !arenaWreck && !arenaUnarmed && _arena != null && _arena.AreAllArenaWeaponsDry();
            bool arenaWeaponOffline = arenaWreck || arenaPowerCold || arenaUnarmed || arenaAllDry;
            bool arenaHasEcm = _arena?.State != null && _arena.State.HasEcm;
            ApplyActionButtonState(_arenaScanBtn, !arenaWreck, new Color(0.14f, 0.44f, 0.52f));
            ApplyActionButtonState(_arenaEmconBtn, !arenaWreck && arenaHasEcm, new Color(0.32f, 0.24f, 0.50f));

            if (_arenaRigText != null)
            {
                var sb = new StringBuilder(640);
                sb.AppendLine(arenaWreck
                    ? "<color=#FF6655><b>OOC SIMULATOR COMBAT RIG [WRECKED]</b></color>"
                    : (arenaPowerCold
                        ? $"<color=#FFBB44><b>OOC SIMULATOR COMBAT RIG [{(arenaPowerStarting ? "BOOT" : "COLD")}]</b></color>"
                        : (arenaUnarmed
                            ? "<color=#88CCEE><b>OOC SIMULATOR COMBAT RIG [UNARMED]</b></color>"
                            : (arenaAllDry
                                ? "<color=#FFBB44><b>OOC SIMULATOR COMBAT RIG [ALL DRY]</b></color>"
                                : "<color=#FF7766><b>OOC SIMULATOR COMBAT RIG</b></color>"))));
                if (_arena != null && _arena.State != null)
                {
                    var st = _arena.State;
                    var ti = _arena.CurrentTerrainIntel;
                    string clockTxt = st.ArenaClockMs > 0 ? $" · {TacSimArenaReplayModel.FormatClockText(st.ArenaClockMs)}" : string.Empty;
                    string matchTag = st.MatchId > 0 ? $"MATCH #{st.MatchId}{clockTxt}  |  " : string.Empty;
                    sb.AppendFormat("{0}Callsign: <b>{1}</b> ({2})  |  Unit: <b>{3}</b>\n",
                        matchTag,
                        MushProtocol.EscapeUnityRichText(st.Callsign),
                        MushProtocol.EscapeUnityRichText(st.Party),
                        MushProtocol.EscapeUnityRichText((st.UnitType ?? string.Empty).Replace("tacsim.unit.", string.Empty)));

                    int shots = st.MatchHits + st.MatchMisses;
                    int accPct = shots > 0 ? Mathf.RoundToInt((st.MatchHits * 100f) / shots) : 0;
                    sb.AppendFormat("Mode: <b>{0}</b> (RED {1} vs BLUE {2})  |  Posture: <b>{3}</b>\n",
                        MushProtocol.EscapeUnityRichText((st.Mode ?? "skirmish").ToUpperInvariant()),
                        st.RedAliveCount,
                        st.BlueAliveCount,
                        MushProtocol.EscapeUnityRichText((st.Posture ?? "return").ToUpperInvariant()));
                    sb.AppendFormat("Power: <b>{0}</b>  |  Heat: <b>{1}/{2}</b>  |  Score: <b>{3}K</b> {4}/{5}H ({6}%)\n",
                        MushProtocol.EscapeUnityRichText((st.Power ?? "online").ToUpperInvariant()),
                        st.Heat,
                        st.HeatMax,
                        st.MatchKills,
                        st.MatchHits,
                        shots,
                        accPct);

                    string ecmTxt = !st.HasEcm
                        ? "NO ECM"
                        : (st.EmconSilent ? "ECM POD: SILENT" : $"ECM POD: ACTIVE ({st.EcmRadiusMeters:0}m)");
                    string rcvrTxt = st.HasReceiver ? $"  |  RCVR {st.ReceiverReachPercent}%" : string.Empty;
                    string coverTxt = !string.IsNullOrEmpty(ti.CoverLabel) ? ti.CoverLabel : "OPEN";
                    string losTxt = ti.HasTargetSample
                        ? (ti.IsLineOfSightObstructed ? $" · {ti.LineOfSightStatus} LOS" : " · CLEAR LOS")
                        : string.Empty;
                    sb.AppendFormat("Sensors: <b>{0:0}m</b> ({1})  |  {2}{3}\n",
                        st.SightMeters,
                        MushProtocol.EscapeUnityRichText((st.Scope ?? "clear").ToUpperInvariant()),
                        ecmTxt,
                        rcvrTxt);
                    sb.AppendFormat("Terrain: <b>{0}</b>{1}\n",
                        MushProtocol.EscapeUnityRichText(coverTxt),
                        MushProtocol.EscapeUnityRichText(losTxt));
                    sb.AppendFormat("Armor: <b>F {0}%</b> | <b>L {1}%</b> | <b>R {2}%</b> | <b>B {3}%</b> | <b>INT {4}%</b>\n",
                        st.ArmorFrontPct, st.ArmorLeftPct, st.ArmorRightPct, st.ArmorRearPct, st.InternalsPct);
                    if (!string.IsNullOrEmpty(st.LockedDesignator))
                    {
                        if (arenaWeaponOffline)
                            sb.AppendFormat("Locked Target: <color=#FFCC55><b>{0}</b></color> ({1:0} m)\n",
                                MushProtocol.EscapeUnityRichText(st.LockedDesignator), st.LockRangeM);
                        else
                            sb.AppendFormat("Locked Target: <color=#FFCC55><b>{0}</b></color> ({1:0} m, {2}% hit)\n",
                                MushProtocol.EscapeUnityRichText(st.LockedDesignator), st.LockRangeM, st.LockHitPercent);
                    }

                    if (st.Mind != null)
                    {
                        string mindTitle = string.IsNullOrWhiteSpace(st.Mind.Name) ? "OWN MIND" : st.Mind.Name;
                        string prof = string.IsNullOrWhiteSpace(st.Mind.ActiveProfileName) ? "DEFAULT" : st.Mind.ActiveProfileName;
                        sb.AppendFormat("Mind: <b>{0}</b> [Profile: <b>{1}</b> · Rules: {2}]\n",
                            MushProtocol.EscapeUnityRichText(mindTitle),
                            MushProtocol.EscapeUnityRichText(prof),
                            st.Rules.Count);
                    }

                    if (st.Weapons.Count > 0)
                    {
                        sb.AppendLine("\n<color=#88DDFF><b>WEAPONS:</b></color>");
                        int count = Mathf.Min(st.Weapons.Count, 4);
                        for (int i = 0; i < count; i++)
                        {
                            var w = st.Weapons[i];
                            bool wDry = w.RoundsMax > 0 && w.Rounds <= 0;
                            string rdy = arenaWreck
                                ? "WRECKED"
                                : (arenaPowerCold
                                    ? (arenaPowerStarting ? "STARTING" : "OFFLINE")
                                    : (wDry ? "DRY" : (w.Ready ? "RDY" : $"{w.ReadyInMs / 1000f:0.0}s")));
                            string hitPart = (arenaWeaponOffline || wDry) ? string.Empty : $" | Hit {w.HitPercent}%";
                            string bandInfo = w.MaxRangeM > 1f ? $" · {w.MaxRangeM:0}m" : string.Empty;
                            sb.AppendFormat("• {0}: {1} | Ammo {2}/{3}{4}{5}\n",
                                MushProtocol.EscapeUnityRichText(w.Id ?? $"W{i + 1}"), rdy, w.Rounds, w.RoundsMax, hitPart, bandInfo);
                        }
                    }
                    else if (arenaUnarmed)
                    {
                        sb.AppendLine("\n<color=#88CCEE><b>WEAPONS:</b></color> None mounted (unarmed hull)");
                    }
                }
                else
                {
                    sb.Append("OOC Arena simulator inactive.");
                }
                _arenaRigText.text = sb.ToString();
            }
        }

        private static void ApplyActionButtonState(Button btn, bool enabled, Color activeColor)
        {
            if (btn == null) return;
            btn.interactable = enabled;
            var img = btn.GetComponent<Image>();
            if (img != null)
                img.color = enabled ? activeColor : new Color(0.18f, 0.22f, 0.28f, 0.85f);
        }

        private static string FormatStageLabel(TacSimActiveStage stage)
        {
            switch (stage)
            {
                case TacSimActiveStage.StationWalk: return "STATION WALK";
                case TacSimActiveStage.ShipInteriorWalk: return "SHIP DECKS";
                case TacSimActiveStage.ShipHelmSeated: return "ORBITAL HELM";
                case TacSimActiveStage.PlanetarySurface: return "SURFACE ROVER";
                case TacSimActiveStage.SimulatorArena: return "OOC ARENA";
                default: return "ACTIVE";
            }
        }

        private void BuildGaugeCell(Transform parent, int index, string title, string initialValue, Color fillColor, out Image fillImg, out Text valText)
        {
            float x0 = index * 0.25f;
            float x1 = x0 + 0.25f;
            var cell = CreatePanel(parent, "Gauge_" + title, new Vector2(x0, 0f), new Vector2(x1, 1f), new Vector2(8f, 6f), new Vector2(-8f, -6f), new Color(0.03f, 0.06f, 0.10f, 0.9f));

            var hdr = CreateText(cell.transform, title, 10, FontStyle.Bold, TextAnchor.UpperLeft, new Color(0.68f, 0.82f, 0.92f));
            SetRect(hdr.rectTransform, new Vector2(0f, 0.56f), new Vector2(1f, 1f), new Vector2(8f, 0f), new Vector2(-8f, -3f));

            var barBg = CreatePanel(cell.transform, "BarBg", new Vector2(0f, 0f), new Vector2(1f, 0.52f), new Vector2(8f, 5f), new Vector2(-8f, -2f), new Color(0.10f, 0.14f, 0.20f, 1f));
            var barFill = CreatePanel(barBg.transform, "BarFill", Vector2.zero, new Vector2(0.01f, 1f), Vector2.zero, Vector2.zero, fillColor);
            fillImg = barFill.GetComponent<Image>();

            valText = CreateText(barBg.transform, initialValue, 11, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            SetRect(valText.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        }

        private static void SetGauge(Image fillImg, Text valText, float current, float max, string label)
        {
            if (fillImg != null)
            {
                float frac = Mathf.Clamp01(max > 0f ? current / max : 0f);
                fillImg.rectTransform.anchorMax = new Vector2(Mathf.Max(0.01f, frac), 1f);
            }
            if (valText != null)
                valText.text = label;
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

            var txt = CreateText(go.transform, label, 12, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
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
