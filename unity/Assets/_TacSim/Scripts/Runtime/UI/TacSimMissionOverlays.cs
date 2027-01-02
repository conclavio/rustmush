using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
    /// <summary>
    /// Modular uGUI overlays for:
    /// - Vertical Slice 2: Zero-G Asteroid Mining &amp; Space Tactical Fire Control Bar (seated at Helm)
    /// - Vertical Slice 3: Planetary Surface Rover &amp; Quarry `site.map` HUD (when excursion active)
    /// - OOC Simulator Arena: Diegetic Simulator Selector Console GUI (`sim team`, `sim unit`, `sim ai`,
    ///   `sim mode`, `sim start`, `board`, `sim status`, `sim leave`, `+ic`) &amp; Pooled 3D Cockpit HUD.
    /// Zero standalone/offline bypass buttons.
    /// </summary>
    public sealed partial class TacSimMissionOverlays : MonoBehaviour
    {
        public event Action<string> OnCommandRequested;
        public event Action<string> OnArenaCockpitVerbRequested;
        public event Action<string> OnPrefillChatRequested;
        public event Action<string> OnSimReceiptCopied;
        public event Action OnToggleVehicleCameraViewRequested;
        public event Action OnCycleArenaOpticsRequested;

        private Font _font;
        private SurfaceMiningController _surface;
        internal SurfaceMiningController Surface => _surface;
        private OocArenaController _arena;
        private SpaceFlightController _space;
        private TacSimQuestJournal _questJournal;
        private TacSimTradeAndShipState _tradeState;
        private bool _seatedAtHelm;

        /// <summary>Takes in what the feeds have brought.</summary>
        public void ReadFeeds()
        {
            RefreshSimHistory();
        }
        /// <summary>The second press of every button on these bars that spends or ends something.</summary>
        private readonly TacSimSecondPress _twice = new TacSimSecondPress();
        public bool IsOrbitalCollarVisible => _orbitalCollarBar != null && _orbitalCollarBar.activeSelf;
        public bool OrbitalCollarInEnvelope { get; private set; }
        public string OrbitalCollarSnapshot => _orbitalCollarText != null ? _orbitalCollarText.text : string.Empty;
        public string OrbitalCollarPrimaryLabel => _orbitalCollarPrimaryBtnLbl != null ? _orbitalCollarPrimaryBtnLbl.text : string.Empty;
        public bool IsOrbitalCollarPrimaryInteractable => _orbitalCollarPrimaryBtn != null && _orbitalCollarPrimaryBtn.interactable;
        public bool IsOrbitalCollarDronesVisible => _orbitalCollarDronesBtn != null && _orbitalCollarDronesBtn.gameObject.activeSelf;
        public bool IsOrbitalCollarDronesInteractable => _orbitalCollarDronesBtn != null && _orbitalCollarDronesBtn.gameObject.activeSelf && _orbitalCollarDronesBtn.interactable;
        public string SelectedOrbitalMineFamily => _selectedOrbitalMineFamily;
        public string OrbitalMineFamilyOptionsSnapshot { get; private set; } = string.Empty;
        public bool IsOrbitalCollarTargetBestVisible => _orbitalCollarTargetBestBtn != null && _orbitalCollarTargetBestBtn.gameObject.activeSelf;
        public bool IsOrbitalCollarTargetBestInteractable => _orbitalCollarTargetBestBtn != null && _orbitalCollarTargetBestBtn.gameObject.activeSelf && _orbitalCollarTargetBestBtn.interactable;
        public string OrbitalCollarTargetBestLabelSnapshot => _orbitalCollarTargetBestBtnLbl != null ? _orbitalCollarTargetBestBtnLbl.text : string.Empty;
        public const int MaxCollectorDroneSlots = 4;
        public const double DroneLaunchStandoffMeters = 250.0;
        public bool IsOrbitalCollarFullDronesVisible => _orbitalCollarFullDronesBtn != null && _orbitalCollarFullDronesBtn.gameObject.activeSelf;
        public bool IsOrbitalCollarFullDronesInteractable => _orbitalCollarFullDronesBtn != null && _orbitalCollarFullDronesBtn.gameObject.activeSelf && _orbitalCollarFullDronesBtn.interactable;
        public string OrbitalCollarFullDronesLabelSnapshot => _orbitalCollarFullDronesBtnLbl != null ? _orbitalCollarFullDronesBtnLbl.text : string.Empty;
        public int OrbitalFreeDroneSlots { get; private set; } = MaxCollectorDroneSlots;
        public bool IsOrbitalDroneBayFull { get; private set; }
        public bool IsOrbitalDroneStandoffBlocked { get; private set; }
        public bool IsOrbitalStationHeldByDrones { get; private set; }
        public bool IsOrbitalProspectorRequired { get; private set; }
        private int _selectedCollectorDroneCount = 1;
        public int SelectedCollectorDroneCount => ResolveClampedCollectorDroneCount();
        public int ResolveClampedCollectorDroneCount()
        {
            int cap = (_space != null && _space.AuthoritativeMaxDrones > 0)
                ? Math.Min(MaxCollectorDroneSlots, _space.AuthoritativeMaxDrones)
                : MaxCollectorDroneSlots;
            int free = OrbitalFreeDroneSlots > 0 ? Math.Min(cap, OrbitalFreeDroneSlots) : 1;
            return Mathf.Clamp(_selectedCollectorDroneCount, 1, Math.Max(1, free));
        }
        public void SetCollectorDroneCount(int count)
        {
            _selectedCollectorDroneCount = Mathf.Clamp(count, 1, MaxCollectorDroneSlots);
            if (!string.IsNullOrEmpty(_lastCollarActiveRock))
            {
                RefreshOrbitalCollarHud(
                    _lastCollarActiveRock,
                    _lastCollarMatchedRock,
                    _lastCollarApproachingRock,
                    _lastCollarExplicitRangeM,
                    _lastCollarRelSpeedMps);
            }
        }
        public int CycleCollectorDroneCountForTests()
        {
            int maxAvail = Math.Max(1, Math.Min(MaxCollectorDroneSlots, OrbitalFreeDroneSlots > 0 ? OrbitalFreeDroneSlots : MaxCollectorDroneSlots));
            int next = (ResolveClampedCollectorDroneCount() % maxAvail) + 1;
            SetCollectorDroneCount(next);
            return SelectedCollectorDroneCount;
        }
        public string OrbitalLaserTelemetrySnapshot { get; private set; } = string.Empty;
        public string OrbitalDroneWingSnapshot { get; private set; } = string.Empty;
        public bool IsOrbitalStandoffResetVisible => _orbitalCollarStandoffResetBtn != null && _orbitalCollarStandoffResetBtn.gameObject.activeSelf;
        public bool IsOrbitalStandoffResetInteractable => _orbitalCollarStandoffResetBtn != null && _orbitalCollarStandoffResetBtn.gameObject.activeSelf && _orbitalCollarStandoffResetBtn.interactable;
        public bool TriggerOrbitalStandoffResetForTests()
        {
            if (!IsOrbitalStandoffResetInteractable || string.IsNullOrEmpty(_lastCollarActiveRock)) return false;
            // The order itself: a click on the matched rock is refused, but this button means to drop the match.
            return GiveSpaceOrder($"+helm/approach {_lastCollarActiveRock}");
        }
        public bool TriggerOrbitalCollarDronesForTests()
        {
            if (!IsOrbitalCollarDronesInteractable) return false;
            int count = ResolveClampedCollectorDroneCount();
            string cmd;
            if (count <= 1)
            {
                cmd = string.IsNullOrEmpty(_selectedOrbitalMineFamily)
                    ? "space:mine_drones"
                    : $"space:mine_drones:1:{_selectedOrbitalMineFamily}";
            }
            else
            {
                cmd = string.IsNullOrEmpty(_selectedOrbitalMineFamily)
                    ? $"space:mine_drones:{count}"
                    : $"space:mine_drones:{count}:{_selectedOrbitalMineFamily}";
            }
            OnCommandRequested?.Invoke(cmd);
            return true;
        }
        public bool TriggerOrbitalCollarFullDronesForTests()
        {
            if (!IsOrbitalCollarFullDronesInteractable) return false;
            int count = Mathf.Clamp(_orbitalCollarBulkDroneCount, 1, MaxCollectorDroneSlots);
            string cmd;
            if (count >= MaxCollectorDroneSlots)
            {
                cmd = string.IsNullOrEmpty(_selectedOrbitalMineFamily)
                    ? "space:mine_drones_full"
                    : $"space:mine_drones:4:{_selectedOrbitalMineFamily}";
            }
            else
            {
                cmd = string.IsNullOrEmpty(_selectedOrbitalMineFamily)
                    ? $"space:mine_drones:{count}"
                    : $"space:mine_drones:{count}:{_selectedOrbitalMineFamily}";
            }
            OnCommandRequested?.Invoke(cmd);
            return true;
        }
        public bool TriggerOrbitalCollarTargetBestForTests()
        {
            if (!IsOrbitalCollarTargetBestVisible || string.IsNullOrEmpty(_orbitalCollarBestFamilyToken)) return false;
            SelectOrbitalMineFamily(
                string.Equals(_selectedOrbitalMineFamily, _orbitalCollarBestFamilyToken, StringComparison.OrdinalIgnoreCase)
                    ? string.Empty
                    : _orbitalCollarBestFamilyToken);
            return true;
        }
        public void SelectOrbitalMineFamily(string familyToken)
        {
            _selectedOrbitalMineFamily = (familyToken ?? string.Empty).Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(_lastCollarActiveRock))
            {
                RefreshOrbitalCollarHud(
                    _lastCollarActiveRock,
                    _lastCollarMatchedRock,
                    _lastCollarApproachingRock,
                    _lastCollarExplicitRangeM,
                    _lastCollarRelSpeedMps);
            }
        }
        public string SpaceNextRockLabelForTests => _spaceNextRockBtnLbl != null ? _spaceNextRockBtnLbl.text : string.Empty;
        public string SpaceRockButtonsSnapshot { get; private set; } = string.Empty;
        public bool IsSpaceTopOreRockVisible => _spaceTopOreRockBtn != null && _spaceTopOreRockBtn.gameObject.activeSelf;
        public bool IsSpaceTopOreRockInteractable => _spaceTopOreRockBtn != null && _spaceTopOreRockBtn.gameObject.activeSelf && _spaceTopOreRockBtn.interactable;
        public string SpaceTopOreRockButtonLabelSnapshot => _spaceTopOreRockBtnLbl != null ? _spaceTopOreRockBtnLbl.text : string.Empty;
        public string SpaceTopOreRockSummarySnapshot { get; private set; } = string.Empty;
        public string OrbitalAssaySummarySnapshot { get; private set; } = string.Empty;
        public string OrbitalBestAssaySummarySnapshot { get; private set; } = string.Empty;
        public bool IsActiveRockDepleted { get; private set; }
        public bool IsSpaceBestAssayVisible => _spaceBestAssayBtn != null && _spaceBestAssayBtn.gameObject.activeSelf;
        public bool IsSpaceBestAssayInteractable => _spaceBestAssayBtn != null && _spaceBestAssayBtn.gameObject.activeSelf && _spaceBestAssayBtn.interactable;
        public string SpaceBestAssayLabelSnapshot => _spaceBestAssayBtnLbl != null ? _spaceBestAssayBtnLbl.text : string.Empty;
        public bool TriggerSpaceBestAssayForTests()
        {
            if (!IsSpaceBestAssayInteractable || string.IsNullOrEmpty(_spaceBestAssayRockId)) return false;
            OnCommandRequested?.Invoke($"space:rock:{_spaceBestAssayRockId}");
            return true;
        }
        public bool IsSpaceMineStatusInteractable => _spaceMineStatusBtn != null && _spaceMineStatusBtn.interactable;
        public string OrbitalLicenseStatusSnapshot { get; private set; } = string.Empty;
        public bool IsSpaceLicenseButtonVisible => _spaceLicenseBtn != null && _spaceLicenseBtn.gameObject.activeSelf;
        public bool IsSpaceLicenseButtonInteractable => _spaceLicenseBtn != null && _spaceLicenseBtn.gameObject.activeSelf && _spaceLicenseBtn.interactable;
        public string SpaceLicenseButtonLabelSnapshot => _spaceLicenseBtnLbl != null ? _spaceLicenseBtnLbl.text : string.Empty;
        public bool IsSpaceLicenseArmed => _license != null && _license.Act != null && _twice.IsArmed(_license.Act.Command, _license.Act.Names);
        /// <summary>Whether the row of the mining buttons is on the screen, with the license in it.</summary>
        internal bool ShowsLicense => _orbitalOpsBar != null && _orbitalOpsBar.activeSelf && _zeroGMiningRow != null && _zeroGMiningRow.activeSelf;
        public bool TriggerSpaceLicenseForTests()
        {
            return HandleSpaceLicenseClick();
        }
        private bool HandleSpaceLicenseClick()
        {
            RefreshOrbitalLicenseReadiness(out _);
            return _license != null && _license.Press(() => RefreshOrbitalLicenseReadiness(out _));
        }
        public bool TriggerSpaceMineStatusForTests()
        {
            if (!IsSpaceMineStatusInteractable) return false;
            OnCommandRequested?.Invoke("space:mine_status");
            return true;
        }
        public bool TriggerSpaceTopOreRockForTests()
        {
            if (!IsSpaceTopOreRockInteractable || string.IsNullOrEmpty(_spaceTopOreRockId)) return false;
            OnCommandRequested?.Invoke($"space:rock:{_spaceTopOreRockId}");
            return true;
        }
        public bool IsOrbitalOreReturnBarVisible => _orbitalOreReturnBar != null && _orbitalOreReturnBar.activeSelf;
        public string OrbitalOreReturnSnapshot => _orbitalOreReturnText != null ? _orbitalOreReturnText.text : string.Empty;
        public bool IsOrbitalOreReturnPlanInteractable => _orbitalOreReturnPlanBtn != null && _orbitalOreReturnPlanBtn.interactable;
        public string OrbitalOreReturnPlanLabelSnapshot => _orbitalOreReturnPlanLbl != null ? _orbitalOreReturnPlanLbl.text : string.Empty;
        public bool ClickOrbitalOreReturnPlanForTests()
        {
            if (!IsOrbitalOreReturnBarVisible || !IsOrbitalOreReturnPlanInteractable || string.IsNullOrEmpty(_orbitalOreReturnPlanCmd))
                return false;
            OnCommandRequested?.Invoke(_orbitalOreReturnPlanCmd);
            return true;
        }
        public bool IsSpaceNextRockInteractable => _spaceNextRockBtn != null && _spaceNextRockBtn.interactable;
        public bool TriggerSpaceNextRockForTests()
        {
            if (!IsSpaceNextRockInteractable || string.IsNullOrEmpty(_spaceNextRockId)) return false;
            OnCommandRequested?.Invoke($"space:rock:{_spaceNextRockId}");
            return true;
        }

        public void BindQuestJournal(TacSimQuestJournal journal)
        {
            _questJournal = journal;
        }

        public void BindTradeState(TacSimTradeAndShipState trade)
        {
            _tradeState = trade;
        }

        // Slice 2: Orbital Ops Bar (Mining + Space Tactical) & Doc 49 (`CC.9`) Fire-Control Card
        private GameObject _orbitalOpsBar;
        private Image _orbitalOpsBarBg;
        private RectTransform _orbitalOpsBarRt;
        private GameObject _zeroGMiningRow;
        private GameObject _navalTacticalRow;
        public bool IsOpsDrawerExpanded { get; private set; }
        public bool IsZeroGMiningRowVisible => _zeroGMiningRow != null && _zeroGMiningRow.activeSelf;
        public bool IsNavalTacticalRowVisible => _navalTacticalRow != null && _navalTacticalRow.activeSelf;
        public event Action<bool> OnOpsDrawerToggled;
        private Text _orbitalTargetLabel;
        private GameObject _orbitalCollarBar;
        private RectTransform _orbitalCollarBarRt;
        private Image _orbitalCollarAccentImg;
        private Image _orbitalCollarFillImg;
        private Text _orbitalCollarText;
        private Button _orbitalCollarPrimaryBtn;
        private Image _orbitalCollarPrimaryBtnImg;
        private Text _orbitalCollarPrimaryBtnLbl;
        private Button _orbitalCollarDronesBtn;
        private Text _orbitalCollarDronesBtnLbl;
        private Button _orbitalCollarFullDronesBtn;
        private Text _orbitalCollarFullDronesBtnLbl;
        private Button _orbitalCollarStandoffResetBtn;
        private Text _orbitalCollarStandoffResetBtnLbl;
        private int _orbitalCollarBulkDroneCount = 4;
        private Button _orbitalCollarTargetBestBtn;
        private Image _orbitalCollarTargetBestBtnImg;
        private Text _orbitalCollarTargetBestBtnLbl;
        private string _selectedOrbitalMineFamily = string.Empty;
        private string _orbitalCollarBestFamilyToken = string.Empty;
        private string _lastCollarActiveRock = string.Empty;
        private string _lastCollarMatchedRock = string.Empty;
        private string _lastCollarApproachingRock = string.Empty;
        private double _lastCollarExplicitRangeM = -1.0;
        private double _lastCollarRelSpeedMps = -1.0;
        private RectTransform _orbitalCollarTrackRt;
        private string _orbitalCollarPrimaryCmd = string.Empty;
        private GameObject _orbitalOreReturnBar;
        private RectTransform _orbitalOreReturnBarRt;
        private Image _orbitalOreReturnAccentImg;
        private Text _orbitalOreReturnText;
        private Button _orbitalOreReturnPlanBtn;
        private Image _orbitalOreReturnPlanBtnImg;
        private Text _orbitalOreReturnPlanLbl;
        private string _orbitalOreReturnPlanCmd = string.Empty;
        private GameObject _spaceFireCard;
        private Text _spaceFireHeaderText;
        private RectTransform _spaceManeuvers;
        private const float ManeuverHeight = 22f;
        private GameObject _spaceVitalsBar;
        private Text _spaceVitalsText;
        private Button _spacePdcToggleBtn;
        private Image _spacePdcToggleBg;
        private Text _spacePdcToggleLabel;
        private Button _spaceEmconToggleBtn;
        private Image _spaceEmconToggleBg;
        private Text _spaceEmconToggleLabel;
        private RectTransform _spaceHullBarFillRect;
        private Image _spaceHullBarFill;
        private RectTransform _spaceHeatBarFillRect;
        private Image _spaceHeatBarFill;
        private GameObject _spaceTorpedoAlertBar;
        private Text _spaceTorpedoAlertText;
        private Button _spaceTorpDefBtn;
        private Image _spaceTorpDefBg;
        private Button _spaceTorpAutoBtn;
        private Image _spaceTorpAutoBg;
        private Button _spaceTorpEvadeBtn;
        private GameObject _spacePicketAlertBar;
        private Text _spacePicketAlertText;
        private GameObject _spaceCriticalAlertBar;
        private RectTransform _spaceCriticalAlertRect;
        private Text _spaceCriticalAlertText;
        private Button _spaceCutThrustBtn;
        private Button _spaceManeuverCutThrustBtn;
        private Image _spaceManeuverCutThrustBg;
        private Text _spaceManeuverCutThrustLabel;
        private Image _spaceRollNeg90Bg;
        private Image _spaceRoll0Bg;
        private Image _spaceRollPos90Bg;
        private Image _spaceRoll180Bg;
        private Button _spaceAlignProBtn;
        private Image _spaceAlignProBg;
        private Button _spaceFlipRetroBtn;
        private Image _spaceFlipRetroBg;
        private readonly List<Button> _spaceCombatBurnBtns = new List<Button>(6);
        private Text _spaceAheadLabel;
        private Text _spaceBrakeLabel;
        private readonly List<Button> _spaceAttitudeBtns = new List<Button>(8);
        private Button _spaceDoctrineBattleBtn;
        private Image _spaceDoctrineBattleBg;
        private Button _spaceDoctrineSilentBtn;
        private Image _spaceDoctrineSilentBg;
        private Button _spaceDecoupleBtn;
        private Image _spaceDecoupleBg;
        private Text _spaceDecoupleLabel;
        private Image _spaceTowBg;
        private Text _spaceTowLabel;
        private Image _spaceRelTowBg;
        private Button _spaceSeatCycleBtn;
        private Image _spaceSeatCycleBg;
        private Text _spaceSeatCycleLabel;
        private Button _spaceSeatVacateBtn;
        private Button _spaceRowTacSubmitPicketBtn;
        private Button _spaceRowTacRunPicketBtn;
        private Button _spacePicketSubmitBtn;
        private string SpaceTowTarget => _space != null ? _space.ActiveTowTargetId : string.Empty;
        private string SpaceBridgeSeat => _space != null ? _space.ActiveBridgeSeat : string.Empty;
        private bool SpaceFliesFree => _space != null && _space.IsInFreeFlight;
        // Wave NZ: Space Engineering & Countermeasures strip (+helm/repair, +helm/coolant, +tac/decoy)
        private GameObject _spaceEngineeringBar;
        private RectTransform _spaceMountsAreaRect;
        private Text _spaceEngineeringText;
        private Button _spaceCritRepairBtn;
        private Text _spaceCritRepairLabel;
        private Button _spaceCoolantBtn;
        private Text _spaceCoolantLabel;
        private Image _spaceCoolantBg;
        private Button _spaceDecoyBtn;
        private Text _spaceDecoyLabel;
        private Image _spaceDecoyBg;
        private string _boundSpaceCritRepairCmd = string.Empty;
        private Text _spaceLockSummaryText;
        private Text _spaceBandDiagramText;
        private Button _spaceSalvoToggleBtn;
        private Text _spaceSalvoToggleLabel;
        private Button _spaceBeamSlotBtn;
        private Text _spaceBeamSlotLabel;
        private Button _spaceRailgunSlotBtn;
        private Text _spaceRailgunSlotLabel;
        private Button _spaceTorpedoSlotBtn;
        private Text _spaceTorpedoSlotLabel;
        private Button _spaceLaserOffSlotBtn;
        private Image _spaceLaserOffSlotBg;
        private Text _spaceLaserOffSlotLabel;
        private Button _spaceLaserDefSlotBtn;
        private Image _spaceLaserDefSlotBg;
        private Text _spaceLaserDefSlotLabel;
        private Button _spacePdcAutoSlotBtn;
        private Image _spacePdcAutoSlotBg;
        private Text _spacePdcAutoSlotLabel;
        private Button _spaceScanSlotBtn;
        private Button _spacePingRocksBtn;
        private Button _spaceMineStatusBtn;
        private Button _spaceLicenseBtn;
        private TacSimActButton _license;
        private Text _spaceLicenseBtnLbl;
        private Button _spaceRockABtn;
        private Button _spaceRockBBtn;
        private Button _spaceRockCBtn;
        private Button _spaceNextRockBtn;
        private Text _spaceNextRockBtnLbl;
        private string _spaceNextRockId = string.Empty;
        private Button _spaceTopOreRockBtn;
        private Image _spaceTopOreRockBtnImg;
        private Text _spaceTopOreRockBtnLbl;
        private string _spaceTopOreRockId = string.Empty;
        private Button _spaceBestAssayBtn;
        private Image _spaceBestAssayBtnImg;
        private Text _spaceBestAssayBtnLbl;
        private string _spaceBestAssayRockId = string.Empty;
        private Button _spaceMatchVelBtn;
        private Button _spaceMiningLaserBtn;
        private Button _spaceDroneSortieBtn;
        private Button _spaceStakeClaimBtn;
        private Button _spaceContestClaimBtn;
        private Button _spaceClearLockBtn;
        private Button _spaceNextHostileBtn;
        private Text _spaceNextHostileLabel;
        private Button _spaceHailLockBtn;
        private Button _spaceAimNoseBtn;
        private Text _spaceAimNoseLabel;
        private Button _spaceAlphaStrikeBtn;
        private Text _spaceAlphaStrikeLabel;
        private Button _spaceAdvisoryBtn;
        private Text _spaceAdvisoryLabel;
        private string _boundSpaceAdvisoryCmd = string.Empty;
        private Button _spaceSlewLockBtn;
        private string _boundSpaceSlewLockCmd = string.Empty;
        private Button _spaceLockFoeBtn;
        private Image _spaceLockFoeBg;
        private Button _spaceLockHulkBtn;
        private Image _spaceLockHulkBg;
        private Button _spaceApproachBtn;
        private Button _spaceMatchBtn;
        private Button _spaceDockBtn;
        private Image _spaceDockBg;
        private Text _spaceDockLabel;
        private Button _spaceTowBtn;
        private Button _spaceRelTowBtn;
        private Text _spaceCombatLogText;
        private Button _spaceCopyLogBtn;
        private Text _spaceCopyLogLabel;
        private Button _spaceLogLockBtn;
        private Text _spaceLogLockLabel;
        private string _boundSpaceLogLockTarget = string.Empty;
        private string _spaceLogFilter = "all";
        private readonly Button[] _spaceLogFilterBtns = new Button[4];
        private readonly Image[] _spaceLogFilterBgs = new Image[4];
        private readonly Text[] _spaceLogFilterLabels = new Text[4];
        private Button _spacePicketStopBtn;
        private Button _spacePicketRunBtn;
        private readonly List<SpaceCombatEventItem> _spaceCombatLog = new List<SpaceCombatEventItem>(12);
        private SpaceCombatTally _spaceTally;
        // The number of the last combat row counted, by ship.
        private readonly Dictionary<string, long> _lastCombatRow = new Dictionary<string, long>(StringComparer.Ordinal);
        private int _spaceTorpedoSalvoCount = 1;
        private static readonly int[] SpaceTorpedoSalvoPresets = { 1, 2, 4 };

        private sealed class PooledSpaceMountRow
        {
            public GameObject Root;
            public Image Background;
            public Button PrimaryButton;
            public Text Label;
            public Button ModeToggleButton;
            public Text ModeToggleLabel;
            public GameObject MagBarTrack;
            public Image MagBarFill;
            public RectTransform MagBarFillRect;
            public GameObject CooldownTrack;
            public Image CooldownFill;
            public RectTransform CooldownFillRect;
            public string BoundPrimaryCmd = string.Empty;
            public string BoundModeCmd = string.Empty;
        }
        private readonly Dictionary<string, int> _spaceMountMaxCooldownMs = new Dictionary<string, int>(8, StringComparer.OrdinalIgnoreCase);

        public int SpaceTorpedoSalvoCount => _spaceTorpedoSalvoCount;
        public string SpaceSalvoToggleLabelSnapshot => _spaceSalvoToggleLabel != null ? _spaceSalvoToggleLabel.text : string.Empty;
        public string SpaceBeamSlotLabelSnapshot => _spaceBeamSlotLabel != null ? _spaceBeamSlotLabel.text : string.Empty;
        public string SpaceRailgunSlotLabelSnapshot => _spaceRailgunSlotLabel != null ? _spaceRailgunSlotLabel.text : string.Empty;
        public string SpaceTorpedoSlotLabelSnapshot => _spaceTorpedoSlotLabel != null ? _spaceTorpedoSlotLabel.text : string.Empty;
        public bool IsSpaceBeamSlotInteractable => _spaceBeamSlotBtn != null && _spaceBeamSlotBtn.interactable;
        public bool IsSpaceRailgunSlotInteractable => _spaceRailgunSlotBtn != null && _spaceRailgunSlotBtn.interactable;
        public bool IsSpaceTorpedoSlotInteractable => _spaceTorpedoSlotBtn != null && _spaceTorpedoSlotBtn.interactable;
        public string SpaceLaserOffenseSlotLabelSnapshot => _spaceLaserOffSlotLabel != null ? _spaceLaserOffSlotLabel.text : string.Empty;
        public string SpaceLaserDefenseSlotLabelSnapshot => _spaceLaserDefSlotLabel != null ? _spaceLaserDefSlotLabel.text : string.Empty;
        public string SpacePdcAutoSlotLabelSnapshot => _spacePdcAutoSlotLabel != null ? _spacePdcAutoSlotLabel.text : string.Empty;
        public bool IsSpaceLaserModeSlotsInteractable => _spaceLaserOffSlotBtn != null && _spaceLaserOffSlotBtn.interactable;
        public bool IsSpaceScanSlotInteractable => _spaceScanSlotBtn != null && _spaceScanSlotBtn.interactable;
        public bool IsSpacePdcAutoSlotInteractable => _spacePdcAutoSlotBtn != null && _spacePdcAutoSlotBtn.interactable;
        public bool IsSpacePingRocksInteractable => _spacePingRocksBtn != null && _spacePingRocksBtn.interactable;
        public bool IsSpaceRockApproachInteractable => _spaceRockABtn != null && _spaceRockABtn.interactable;
        public bool IsSpaceMatchVelInteractable => _spaceMatchVelBtn != null && _spaceMatchVelBtn.interactable;
        public bool IsSpaceMiningLaserInteractable => _spaceMiningLaserBtn != null && _spaceMiningLaserBtn.interactable;
        public bool IsSpaceDroneSortieInteractable => _spaceDroneSortieBtn != null && _spaceDroneSortieBtn.interactable;
        public bool IsSpaceStakeClaimInteractable => _spaceStakeClaimBtn != null && _spaceStakeClaimBtn.interactable;
        public bool IsSpaceContestClaimInteractable => _spaceContestClaimBtn != null && _spaceContestClaimBtn.interactable;
        public string ActiveSpaceLaserPostureSnapshot { get; private set; } = string.Empty;
        public bool IsSpaceNearestFoeLockedSnapshot { get; private set; }
        public bool IsSpaceNearestHulkLockedSnapshot { get; private set; }
        public bool IsSpaceTorpedoAlertVisible => _spaceTorpedoAlertBar != null && _spaceTorpedoAlertBar.activeSelf;
        public string SpaceTorpedoAlertSnapshot => _spaceTorpedoAlertText != null ? _spaceTorpedoAlertText.text : string.Empty;
        public bool IsSpaceTorpDefInteractable => _spaceTorpDefBtn != null && _spaceTorpDefBtn.interactable;
        public bool IsSpaceTorpAutoInteractable => _spaceTorpAutoBtn != null && _spaceTorpAutoBtn.interactable;
        public bool IsSpaceTorpEvadeInteractable => _spaceTorpEvadeBtn != null && _spaceTorpEvadeBtn.interactable;
        public bool IsSpaceEmconToggleInteractable => _spaceEmconToggleBtn != null && _spaceEmconToggleBtn.interactable;
        public bool IsSpacePdcToggleInteractable => _spacePdcToggleBtn != null && _spacePdcToggleBtn.interactable;
        public bool IsSpaceAttitudeControlsInteractable => _spaceAttitudeBtns.Count > 0 && _spaceAttitudeBtns[0] != null && _spaceAttitudeBtns[0].interactable;
        public bool IsSpaceDecoupleInteractable => _spaceDecoupleBtn != null && _spaceDecoupleBtn.interactable;
        public bool IsSpaceDoctrineBattleInteractable => _spaceDoctrineBattleBtn != null && _spaceDoctrineBattleBtn.interactable;
        public bool IsSpaceDoctrineSilentInteractable => _spaceDoctrineSilentBtn != null && _spaceDoctrineSilentBtn.interactable;
        public bool IsSpacePicketAlertVisible => _spacePicketAlertBar != null && _spacePicketAlertBar.activeSelf;
        public bool IsSpaceCriticalAlertVisible => _spaceCriticalAlertBar != null && _spaceCriticalAlertBar.activeSelf;
        public bool IsSpaceAlertCutThrustInteractable => _spaceCutThrustBtn != null && _spaceCutThrustBtn.gameObject.activeSelf && _spaceCutThrustBtn.interactable;
        public string SpaceCriticalAlertSnapshot => _spaceCriticalAlertText != null ? _spaceCriticalAlertText.text : string.Empty;
        public string SpaceAdvisoryButtonLabelSnapshot => _spaceFireCard != null && _spaceFireCard.activeSelf && _spaceAdvisoryBtn != null && _spaceAdvisoryBtn.gameObject.activeSelf && _spaceAdvisoryLabel != null ? _spaceAdvisoryLabel.text : string.Empty;
        public bool IsSpaceAdvisoryInteractable => _spaceFireCard != null && _spaceFireCard.activeSelf && _spaceAdvisoryBtn != null && _spaceAdvisoryBtn.gameObject.activeSelf && _spaceAdvisoryBtn.interactable;
        public bool ClickSpaceAdvisoryActionForTests()
        {
            if (_spaceFireCard == null || !_spaceFireCard.activeSelf || _spaceAdvisoryBtn == null || !_spaceAdvisoryBtn.gameObject.activeSelf || !_spaceAdvisoryBtn.interactable || string.IsNullOrEmpty(_boundSpaceAdvisoryCmd))
                return false;
            OnCommandRequested?.Invoke(_boundSpaceAdvisoryCmd);
            return true;
        }
        public bool IsSpaceLogLockVisible => _spaceLogLockBtn != null && _spaceLogLockBtn.gameObject.activeSelf;
        public bool IsSpaceLogLockInteractable => _spaceLogLockBtn != null && _spaceLogLockBtn.gameObject.activeSelf && _spaceLogLockBtn.interactable;
        public string SpaceLogLockTargetSnapshot => _boundSpaceLogLockTarget;
        public string SpaceLogLockLabelSnapshot => _spaceLogLockLabel != null ? _spaceLogLockLabel.text : string.Empty;
        public bool IsSpaceLogLockTargetAlreadyLocked { get; private set; }
        public bool ClickSpaceLogLockForTests()
        {
            if (_spaceLogLockBtn == null || !_spaceLogLockBtn.gameObject.activeSelf || string.IsNullOrEmpty(_boundSpaceLogLockTarget))
                return false;
            return GiveSpaceOrder($"+tac/lock {_boundSpaceLogLockTarget}");
        }
        public bool IsSpaceSlewLockButtonVisible => _spaceFireCard != null && _spaceFireCard.activeSelf && _spaceSlewLockBtn != null && _spaceSlewLockBtn.gameObject.activeSelf;
        public bool ClickSpaceSlewLockForTests()
        {
            if (!IsSpaceSlewLockButtonVisible || string.IsNullOrEmpty(_boundSpaceSlewLockCmd))
                return false;
            return GiveSpaceOrder(_boundSpaceSlewLockCmd);
        }
        public Button SpaceAimNoseButtonForTests => _spaceAimNoseBtn;
        public Button SpaceAlphaStrikeButtonForTests => _spaceAlphaStrikeBtn;
        public Button SpaceNextHostileButtonForTests => _spaceNextHostileBtn;

        public bool ClickSpaceNextHostileForTests() => TriggerSpaceNextHostile();
        public bool TriggerSpaceNextHostile()
        {
            if (_space == null) return false;
            string curLock = !string.IsNullOrEmpty(_space.LockedContactId)
                ? _space.LockedContactId
                : (_space.ActiveLock != null ? _space.ActiveLock.ShipId : string.Empty);
            string nextId = TacSimSpaceCombatTactics.PickNextSpaceHostileId(_space.RadarBlips, curLock, +1);
            if (string.IsNullOrEmpty(nextId) ||
                string.Equals(nextId, curLock, StringComparison.OrdinalIgnoreCase) ||
                !MushProtocol.TryValidateSafeCommandToken(nextId, out string safeId))
                return false;
            return GiveSpaceOrder($"+tac/lock {safeId}");
        }
        public string SpaceAimNoseButtonLabelSnapshot => _spaceAimNoseLabel != null ? _spaceAimNoseLabel.text : string.Empty;
        public bool ClickAimNoseLockedForTests() => TriggerSpaceAimNose();
        public bool TriggerSpaceAimNose()
        {
            if (_space == null || !_space.TryGetLockedContactBearingPitchDeg(out int brg, out int pit)) return false;
            return GiveSpaceOrder(TacSimSpaceCombatTactics.BuildAttitudeSlewCommand(brg, pit));
        }
        public string SpaceAlphaStrikeLabelSnapshot => _spaceAlphaStrikeLabel != null ? _spaceAlphaStrikeLabel.text : string.Empty;
        public bool IsSpaceAlphaStrikeInteractable => _spaceAlphaStrikeBtn != null && _spaceAlphaStrikeBtn.interactable;
        public bool IsSpaceClearLockInteractable => _spaceClearLockBtn != null && _spaceClearLockBtn.interactable;
        public bool ClickSpaceAlphaStrikeForTests() => TriggerSpaceAlphaStrike();
        public bool TriggerSpaceAlphaStrike()
        {
            if (_space == null) return false;
            var alpha = TacSimSpaceCombatTactics.EvaluateSpaceAlphaStrike(_space.FireMounts, SpaceLockId, _spaceTorpedoSalvoCount);
            // The orders that are on. With none of them, the lasers' row says why.
            var open = Array.FindAll(alpha.Commands ?? Array.Empty<string>(), line => SpaceOrder(line).Interactable);
            if (open.Length == 0)
            {
                _space.MayOrder("+tac/beam");
                return false;
            }
            return GiveSpaceOrder(open);
        }
        public bool ClickFlipRetrogradeForTests()
        {
            if (_space == null || !_space.HasProgradeVector || _space.ShipSpeedMps < 5f) return false;
            return GiveSpaceOrder(TacSimSpaceCombatTactics.BuildProgradeSlewCommand(
                _space.ProgradeBearingDeg, _space.ProgradePitchDeg, retrograde: true));
        }
        public bool ClickAlignProgradeForTests()
        {
            if (_space == null || !_space.HasProgradeVector || _space.ShipSpeedMps < 5f) return false;
            return GiveSpaceOrder(TacSimSpaceCombatTactics.BuildProgradeSlewCommand(
                _space.ProgradeBearingDeg, _space.ProgradePitchDeg, retrograde: false));
        }
        public bool ClickLockNearestHostileForTests()
        {
            if (_space == null || !_space.TryGetNearestHostileContactId(out string cid)) return false;
            if (!MushProtocol.TryValidateSafeCommandToken(cid, out string safeId)) return false;
            return GiveSpaceOrder($"+tac/lock {safeId}");
        }
        public bool ClickLockNearestDerelictForTests()
        {
            if (_space == null || !_space.TryGetNearestDerelictContact(out string dId, out _, out _)) return false;
            if (!MushProtocol.TryValidateSafeCommandToken(dId, out string safeId)) return false;
            return GiveSpaceOrder($"+tac/lock {safeId}");
        }
        public string SpaceCutThrustButtonLabelSnapshot => _spaceManeuverCutThrustLabel != null ? _spaceManeuverCutThrustLabel.text : string.Empty;
        public bool IsSpaceCutThrustInteractable => _spaceManeuverCutThrustBtn != null && _spaceManeuverCutThrustBtn.interactable;
        public bool IsSpaceSalvoToggleInteractable => _spaceSalvoToggleBtn != null && _spaceSalvoToggleBtn.interactable;
        public string ActiveSpaceRollPresetSnapshot { get; private set; } = string.Empty;
        public string ActiveSpaceVectorAlignmentSnapshot { get; private set; } = string.Empty;
        public string ActiveSpaceDoctrinePresetSnapshot { get; private set; } = string.Empty;
        public string SpaceTowButtonLabelSnapshot => _spaceTowLabel != null ? _spaceTowLabel.text : string.Empty;
        public string SpaceDecoupleButtonLabelSnapshot => _spaceDecoupleLabel != null ? _spaceDecoupleLabel.text : string.Empty;
        public string SpaceEngineeringSummarySnapshot => _spaceEngineeringText != null ? _spaceEngineeringText.text : string.Empty;
        public string SpaceCritRepairCommandSnapshot => _boundSpaceCritRepairCmd;
        public bool IsSpaceCritRepairInteractable => _spaceCritRepairBtn != null && _spaceCritRepairBtn.gameObject.activeSelf && _spaceCritRepairBtn.interactable;
        public bool IsSpaceCoolantInteractable => _spaceCoolantBtn != null && _spaceCoolantBtn.gameObject.activeSelf && _spaceCoolantBtn.interactable;
        public bool IsSpaceDecoyInteractable => _spaceDecoyBtn != null && _spaceDecoyBtn.gameObject.activeSelf && _spaceDecoyBtn.interactable;
        public string SpaceDecoyButtonLabelSnapshot => _spaceDecoyLabel != null ? _spaceDecoyLabel.text : string.Empty;
        public static string FormatSubsystemCritLabel(string slug)
        {
            switch ((slug ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "radiator": return "RADIATOR";
                case "drive": return "DRIVE";
                case "pdc": return "PDC";
                case "sensor": return "SENSORS";
                default: return string.IsNullOrWhiteSpace(slug) ? "SUBSYSTEM" : slug.Trim().ToUpperInvariant();
            }
        }
        public bool TryTriggerSpaceCritRepair(string explicitSlug = null)
        {
            if (_space == null) return false;
            string slug = !string.IsNullOrWhiteSpace(explicitSlug)
                ? explicitSlug.Trim().ToLowerInvariant()
                : (_space.RepairableSubsystems() is { Count: > 0 } open ? open[0] : string.Empty);
            if (string.IsNullOrEmpty(slug) || !_space.RepairableSubsystems().Contains(slug) || !MushProtocol.TryValidateSafeCommandToken(slug, out string safeSlug))
                return false;
            return GiveSpaceOrder($"+helm/repair {safeSlug}");
        }
        public bool TryTriggerSpaceCoolant() => GiveSpaceOrder("+helm/coolant");
        public bool TryTriggerSpaceDecoy() => GiveSpaceOrder("+tac/decoy");
        private void RefreshSpaceFlightState()
        {
            if (_spaceDecoupleBg != null)
                _spaceDecoupleBg.color = SpaceFliesFree ? new Color(0.14f, 0.56f, 0.56f) : new Color(0.20f, 0.30f, 0.44f);
            if (_spaceDecoupleLabel != null)
                _spaceDecoupleLabel.text = SpaceFliesFree ? "DECOUPLED" : "DECOUPLE";
            bool hasTow = !string.IsNullOrEmpty(SpaceTowTarget);
            if (_spaceTowBg != null)
                _spaceTowBg.color = hasTow ? new Color(0.12f, 0.62f, 0.46f) : new Color(0.14f, 0.42f, 0.34f);
            if (_spaceTowLabel != null)
                _spaceTowLabel.text = hasTow ? $"TOW {SpaceTowTarget}" : "TOW";
            if (_spaceRelTowBg != null)
                _spaceRelTowBg.color = hasTow ? new Color(0.66f, 0.28f, 0.16f) : new Color(0.32f, 0.22f, 0.22f);
            RefreshSpaceBridgeSeatButtons();
        }

        /// <summary>The control of an order of the bridge (Q-53-1).</summary>
        private PortGateButton SpaceOrder(string line) =>
            _space != null ? _space.OrderGate(line) : TacSimSpaceOrders.Gate(null, line);

        /// <summary>Gives orders of the bridge, or says why one of them is off and sends nothing.</summary>
        private bool GiveSpaceOrder(params string[] lines)
        {
            if (_space == null) return false;
            foreach (string line in lines)
                if (!_space.MayOrder(line)) return false;
            foreach (string line in lines)
                OnCommandRequested?.Invoke(line);
            return true;
        }

        private string SpaceLockId => _space == null ? string.Empty
            : _space.ActiveLock != null && !string.IsNullOrEmpty(_space.ActiveLock.ShipId) ? _space.ActiveLock.ShipId
            : _space.LockedContactId ?? string.Empty;

        /// <summary>What approach and dock are for: the locked contact, or the nearest derelict.</summary>
        private string SpaceManeuverTarget
        {
            get
            {
                string id = SpaceLockId;
                if (id.Length == 0 && _space != null && _space.TryGetNearestDerelictContact(out string hulk, out _, out _)) id = hulk;
                return MushProtocol.TryValidateSafeCommandToken(id, out string safe) ? safe : string.Empty;
            }
        }

        private string SpaceBrakeOrder => SpaceFliesFree
            ? SpaceManeuverBurn("brake")
            : TacSimSpaceCombatTactics.BuildBubbleBrakeCommand(_space.OwnVelocityUnityMps);

        /// <summary>
        /// Every button of the bridge follows the row of its order (Q-53-1). What `also` holds is no rule of the
        /// server: there is nothing to aim at, or the order would change nothing.
        /// </summary>
        private void RefreshSpaceOrderButtons()
        {
            if (_space == null) return;
            // A button that is one of a row goes away when there is no such order. `Fixed` keeps its place.
            void Show(Button button, string line, bool also = true) => TacSimOrderButton.Show(button, _space, line, also);
            void Fixed(Button button, string line, bool also = true) => TacSimOrderButton.Show(button, _space, line, also, keepPlace: true);

            string lockId = SpaceLockId;
            var mounts = _space.FireMounts;
            bool hasLasers = mounts.Count == 0 || TacSimSpaceCombatTactics.SummarizeLaserPosture(mounts).TotalLasers > 0;
            Fixed(_spaceScanSlotBtn, "+tac/scan");
            Fixed(_spaceBeamSlotBtn, "+tac/beam");
            Fixed(_spaceRailgunSlotBtn, "+tac/railgun");
            Fixed(_spaceTorpedoSlotBtn, "+tac/torp");
            Fixed(_spaceLaserOffSlotBtn, "+tac/pdc offense", hasLasers);
            Fixed(_spaceLaserDefSlotBtn, "+tac/pdc point", hasLasers);
            Fixed(_spacePdcAutoSlotBtn, "+tac/pdc auto");
            Fixed(_spaceTorpDefBtn, "+tac/pdc point", hasLasers);
            Fixed(_spaceTorpAutoBtn, "+tac/pdc auto");
            Fixed(_spaceTorpEvadeBtn, SpaceManeuverBurn("port"));
            Fixed(_spacePdcToggleBtn, "+tac/pdc auto");
            Fixed(_spaceEmconToggleBtn, "+helm/emcon standard");
            for (int i = 0; i < mounts.Count && i < _spaceMountRowPool.Count; i++)
            {
                var m = mounts[i];
                var slot = _spaceMountRowPool[i];
                bool answers = m.State != "down" && m.State != "empty" && m.Rounds != 0;
                bool fires = !string.Equals(m.Family, "point_defence", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(m.Mode, "defense", StringComparison.OrdinalIgnoreCase);
                bool holds = fires && (m.State == "cycling" || m.State == "too_hot" || m.State == "past_reach");
                if (!string.IsNullOrEmpty(slot.BoundPrimaryCmd)) Fixed(slot.PrimaryButton, slot.BoundPrimaryCmd, answers && !holds);
                if (!string.IsNullOrEmpty(slot.BoundModeCmd)) Fixed(slot.ModeToggleButton, slot.BoundModeCmd, m.State != "down");
            }

            var volley = TacSimSpaceCombatTactics.EvaluateSpaceAlphaStrike(mounts, lockId, _spaceTorpedoSalvoCount).Commands;
            string open = volley != null ? Array.Find(volley, line => SpaceOrder(line).Interactable) : null;
            Show(_spaceAlphaStrikeBtn, open ?? "+tac/beam", open != null);
            Show(_spaceHailLockBtn, "+tac/hail", lockId.Length > 0);
            Show(_spaceClearLockBtn, "+tac/lock off");
            string nextFoe = TacSimSpaceCombatTactics.PickNextSpaceHostileId(_space.RadarBlips, lockId, +1);
            Show(_spaceNextHostileBtn, "+tac/lock", IsAnotherContact(nextFoe));
            _space.TryGetNearestHostileContactId(out string foe);
            Show(_spaceLockFoeBtn, "+tac/lock", IsAnotherContact(foe));
            _space.TryGetNearestDerelictContact(out string hulk, out _, out _);
            Show(_spaceLockHulkBtn, "+tac/lock", IsAnotherContact(hulk));
            Fixed(_spaceLogLockBtn, "+tac/lock", IsAnotherContact(_boundSpaceLogLockTarget));
            bool IsAnotherContact(string id) =>
                !string.IsNullOrEmpty(id) && !string.Equals(id, lockId, StringComparison.OrdinalIgnoreCase);

            // The first four roll her, and the others turn her nose.
            for (int i = 0; i < _spaceAttitudeBtns.Count; i++)
                Show(_spaceAttitudeBtns[i], i < 4 ? "+helm/roll" : "+helm/heading");
            Show(_spaceAimNoseBtn, "+helm/heading", _space.TryGetLockedContactBearingPitchDeg(out _, out _));
            Fixed(_spaceSlewLockBtn, "+helm/heading");
            bool hasCourse = _space.HasProgradeVector && _space.ShipSpeedMps >= 5f;
            Show(_spaceAlignProBtn, "+helm/heading", hasCourse);
            Show(_spaceFlipRetroBtn, "+helm/heading", hasCourse);
            for (int i = 0; i < _spaceCombatBurnBtns.Count; i++)
                Show(_spaceCombatBurnBtns[i], i == 1 ? SpaceBrakeOrder : SpaceManeuverBurn("ahead"));
            Show(_spaceManeuverCutThrustBtn, "+helm/thrust 0", _space.CanCutThrust);
            Fixed(_spacePicketStopBtn, "+helm/thrust 0", _space.CanCutThrust);
            Fixed(_spaceCutThrustBtn, "+helm/thrust 0", _space.CanCutThrust);
            Show(_spaceDecoupleBtn, "+helm/decouple");
            TacSimOrderButton.Show(_spaceDoctrineBattleBtn, _space, TacSimSpaceCombatTactics.BuildSpaceDoctrinePresetCommands("combat_ready"));
            TacSimOrderButton.Show(_spaceDoctrineSilentBtn, _space, TacSimSpaceCombatTactics.BuildSpaceDoctrinePresetCommands("silent_running"));
            if (!string.IsNullOrEmpty(_boundSpaceAdvisoryCmd))
                Fixed(_spaceAdvisoryBtn, _boundSpaceAdvisoryCmd, _boundSpaceAdvisoryCmd != "+helm/thrust 0" || _space.CanCutThrust);

            string target = SpaceManeuverTarget;
            Show(_spaceApproachBtn, $"+helm/approach {target}", target.Length > 0);
            Show(_spaceMatchBtn, "+helm/match", IsClusterAsteroidPocketId(_space.SelectedRockId));
            Show(_spaceDockBtn, $"+helm/dock {target}", target.Length > 0);
            Show(_spaceTowBtn, "+helm/tow");
            Show(_spaceRelTowBtn, "+helm/tow release");
            Show(_spaceSeatCycleBtn, "+helm/station");
            Show(_spaceSeatVacateBtn, "+helm/station off");
            Show(_spaceRowTacSubmitPicketBtn, "+helm/submit");
            Show(_spaceRowTacRunPicketBtn, "+helm/run");
            Fixed(_spacePicketSubmitBtn, "+helm/submit");
            Fixed(_spacePicketRunBtn, "+helm/run");
            Fixed(_spaceCritRepairBtn, "+helm/repair");
            Show(_spaceCoolantBtn, "+helm/coolant");
            Fixed(_spaceDecoyBtn, "+tac/decoy");
        }

        /// <summary>The same for the mining bar and the collar.</summary>
        private void RefreshSpaceMiningButtons()
        {
            if (_space == null) return;
            void Fixed(Button button, string line, bool also = true) => TacSimOrderButton.Show(button, _space, line, also, keepPlace: true);
            string matched = _space.AuthoritativeMatchedRockId, near = _space.AuthoritativeApproachingRockId;
            bool Is(string rock, string id) => string.Equals(rock, id, StringComparison.OrdinalIgnoreCase);
            // An approach to the rock that is matched already costs 12 m/s and the match (B-321).
            bool ToAnother(string id) => !string.IsNullOrEmpty(id) && !Is(matched, id);
            bool ore = !IsActiveRockDepleted;
            Fixed(_spacePingRocksBtn, "+mine/ping");
            Fixed(_spaceMineStatusBtn, "+mine/status");
            Fixed(_spaceRockABtn, "+helm/approach A", ToAnother("A"));
            Fixed(_spaceRockBBtn, "+helm/approach B", ToAnother("B"));
            Fixed(_spaceRockCBtn, "+helm/approach C", ToAnother("C"));
            Fixed(_spaceNextRockBtn, "+helm/approach", !string.IsNullOrEmpty(_spaceNextRockId));
            Fixed(_spaceTopOreRockBtn, "+helm/approach", ToAnother(_spaceTopOreRockId) && !Is(near, _spaceTopOreRockId));
            Fixed(_spaceBestAssayBtn, "+helm/approach", ToAnother(_spaceBestAssayRockId) && !Is(near, _spaceBestAssayRockId));
            Fixed(_spaceMatchVelBtn, "+helm/match");
            Fixed(_spaceMiningLaserBtn, "+mine/laser", ore);
            Fixed(_spaceDroneSortieBtn, "+mine/drones", ore);
            Fixed(_spaceStakeClaimBtn, "+mine/stake", _rockMayBeStaked);
            Fixed(_spaceContestClaimBtn, "+mine/contest", _rockMayBeContested);
            Fixed(_orbitalCollarPrimaryBtn, SpaceMiningOrder(_orbitalCollarPrimaryCmd),
                !string.IsNullOrEmpty(_orbitalCollarPrimaryCmd) && (ore || _orbitalCollarPrimaryCmd == "space:helm_match"));
            Fixed(_orbitalCollarDronesBtn, "+mine/drones", ore);
            Fixed(_orbitalCollarFullDronesBtn, "+mine/drones", ore);
            Fixed(_orbitalCollarStandoffResetBtn, "+helm/approach");
        }

        /// <summary>The order behind one of the bar's own words, such as `space:mine_drones:2:metals`.</summary>
        private static string SpaceMiningOrder(string word) =>
            word == "space:helm_match" ? "+helm/match"
            : word != null && word.StartsWith("space:mine_drones", StringComparison.Ordinal) ? "+mine/drones"
            : "+mine/laser";

        public string SpaceBridgeSeatButtonLabelSnapshot => _spaceSeatCycleLabel != null ? _spaceSeatCycleLabel.text : string.Empty;
        public bool IsSpaceVacateSeatInteractable => _spaceSeatVacateBtn != null && _spaceSeatVacateBtn.interactable;
        public bool IsSpaceRowTacSubmitPicketInteractable => _spaceRowTacSubmitPicketBtn != null && _spaceRowTacSubmitPicketBtn.interactable;
        public bool IsSpaceRowTacRunPicketInteractable => _spaceRowTacRunPicketBtn != null && _spaceRowTacRunPicketBtn.interactable;
        public bool IsSpacePicketSubmitInteractable => _spacePicketSubmitBtn != null && _spacePicketSubmitBtn.interactable;

        public void ClickCycleBridgeSeatForTests()
        {
            string nextSeat = TacSimSpaceCombatTactics.NextSpaceBridgeSeat(SpaceBridgeSeat);
            GiveSpaceOrder($"+helm/station {nextSeat}");
        }

        public void ClickVacateBridgeSeatForTests() => GiveSpaceOrder("+helm/station off");

        private void RefreshSpaceBridgeSeatButtons()
        {
            string shortSeat = TacSimSpaceCombatTactics.FormatBridgeSeatShortLabel(SpaceBridgeSeat);
            bool hasSeat = !string.IsNullOrEmpty(shortSeat);
            if (_spaceSeatCycleLabel != null)
                _spaceSeatCycleLabel.text = hasSeat ? $"SEAT:{shortSeat}" : "SEAT";
            if (_spaceSeatCycleBg != null)
                _spaceSeatCycleBg.color = hasSeat ? new Color(0.14f, 0.44f, 0.54f) : new Color(0.18f, 0.28f, 0.40f);
        }
        public bool IsSpaceLockInPdcRangeSnapshot { get; private set; }
        public bool IsSpaceNextHostileInteractable => _spaceNextHostileBtn != null && _spaceNextHostileBtn.interactable;
        public string SpaceNextHostileLabelSnapshot => _spaceNextHostileLabel != null ? _spaceNextHostileLabel.text : string.Empty;
        public bool IsSpaceLockFoeInteractable => _spaceLockFoeBtn != null && _spaceLockFoeBtn.interactable;
        public bool IsSpaceLockHulkInteractable => _spaceLockHulkBtn != null && _spaceLockHulkBtn.interactable;
        public bool IsSpaceApproachInteractable => _spaceApproachBtn != null && _spaceApproachBtn.interactable;
        public bool IsSpaceMatchInteractable => _spaceMatchBtn != null && _spaceMatchBtn.interactable;
        public bool IsSpaceDockInteractable => _spaceFireCard != null && _spaceFireCard.activeSelf && _spaceDockBtn != null && _spaceDockBtn.interactable;
        public string SpaceDockButtonLabelSnapshot => _spaceDockLabel != null ? _spaceDockLabel.text : string.Empty;
        public bool IsSpaceTowInteractable => _spaceTowBtn != null && _spaceTowBtn.interactable;
        public bool IsSpaceRelTowInteractable => _spaceRelTowBtn != null && _spaceRelTowBtn.interactable;
        public bool IsSpaceAlignProInteractable => _spaceAlignProBtn != null && _spaceAlignProBtn.interactable;
        public bool IsSpaceFlipRetroInteractable => _spaceFlipRetroBtn != null && _spaceFlipRetroBtn.interactable;
        public bool IsSpaceCombatBurnsInteractable => _spaceCombatBurnBtns.Count > 0 && _spaceCombatBurnBtns[0] != null && _spaceCombatBurnBtns[0].interactable;
        public bool IsSpaceAimNoseAligned { get; private set; }
        public bool ClickSpaceInvertRollForTests()
        {
            return GiveSpaceOrder(TacSimSpaceCombatTactics.BuildRollManeuverCommand(180));
        }
        /// <summary>The order for a push along the ship's own nose, side or top.</summary>
        private string SpaceManeuverBurn(string way) => TacSimSpaceCombatTactics.BuildSpaceManeuverCommand(way, SpaceFliesFree);

        public bool ClickSpaceEvadeUpForTests()
        {
            return GiveSpaceOrder(SpaceManeuverBurn("up"));
        }
        public bool ClickSpaceEvadeDownForTests()
        {
            return GiveSpaceOrder(SpaceManeuverBurn("down"));
        }
        public bool ClickSpacePitchDownForTests()
        {
            if (_space == null) return false;
            int yaw = Mathf.RoundToInt(_space.ShipYawDeg);
            int pitch = Mathf.RoundToInt(_space.ShipPitchDeg) - 10;
            return GiveSpaceOrder(TacSimSpaceCombatTactics.BuildAttitudeSlewCommand(yaw, pitch));
        }
        public bool ClickSpacePitchUpForTests()
        {
            if (_space == null) return false;
            int yaw = Mathf.RoundToInt(_space.ShipYawDeg);
            int pitch = Mathf.RoundToInt(_space.ShipPitchDeg) + 10;
            return GiveSpaceOrder(TacSimSpaceCombatTactics.BuildAttitudeSlewCommand(yaw, pitch));
        }
        public bool ClickSpaceBrakeBurnForTests()
        {
            if (_space == null) return false;
            return GiveSpaceOrder(SpaceBrakeOrder);
        }
        public bool ClickSpaceEvadeStbdForTests()
        {
            return GiveSpaceOrder(SpaceManeuverBurn("starboard"));
        }

        /// <summary>W and S: one step more or less thrust, while the pilot flies her by hand.</summary>
        public bool GiveThrottleByKey(int dir)
        {
            if (_space == null || !_space.IsFlownByHand) return false;
            string order = TacSimSpaceCombatTactics.ThrottleStepCommand(_space.ThrottlePermille, dir);
            return order != null && GiveSpaceOrder(order);
        }

        public bool ClickSpaceCutThrustForTests()
        {
            return GiveSpaceOrder("+helm/thrust 0");
        }
        public bool ClickTorpedoEvadeForTests()
        {
            if (_spaceTorpedoAlertBar == null || !_spaceTorpedoAlertBar.activeSelf) return false;
            return GiveSpaceOrder(SpaceManeuverBurn("port"));
        }
        public bool ClickTowNearestDerelictForTests()
        {
            if (_space == null || !_space.TryGetNearestDerelictContact(out string dId, out _, out _)) return false;
            return GiveSpaceOrder(TacSimSpaceCombatTactics.BuildSalvageTowCommand(dId, release: false));
        }
        /// <summary>The server puts only the derelict in the collar on the line (B-30).</summary>
        public bool ClickSpaceTowButtonForTests() =>
            _space != null && GiveSpaceOrder(TacSimSpaceCombatTactics.BuildSalvageTowCommand(_space.ClampedContactId, release: false));
        public bool ClickDockSalvageTargetForTests() =>
            SpaceManeuverTarget.Length > 0 && GiveSpaceOrder($"+helm/dock {SpaceManeuverTarget}");
        public bool ClickSpaceApproachLockForTests() =>
            SpaceManeuverTarget.Length > 0 && GiveSpaceOrder($"+helm/approach {SpaceManeuverTarget}");
        private static bool IsClusterAsteroidPocketId(string id)
        {
            string s = (id ?? string.Empty).Trim().ToUpperInvariant();
            return s == "A" || s == "B" || s == "C";
        }

        public bool ClickSpaceMatchLockForTests()
        {
            if (_space == null) return false;
            // Review B-09: Server `+helm/match` accepts only asteroid pockets A/B/C inside a cluster (never ships or derelicts).
            return GiveRockOrder("match");
        }
        /// <summary>An order for the selected rock. She pays for a burn to the rock she is matched to already,
        /// and an approach drops the match (B-321), so then it only says so. Too near that rock for a drone
        /// launch, the approach is what the server asks for, so it goes out.</summary>
        private bool GiveRockOrder(string verb)
        {
            string rockId = (_space.SelectedRockId ?? string.Empty).Trim().ToUpperInvariant();
            if (!IsClusterAsteroidPocketId(rockId))
                return false;
            double rangeM = RockRangeMeters(rockId);
            bool standsOff = verb == "approach" && rangeM >= 0.0 && rangeM < DroneLaunchStandoffMeters;
            if (!_space.IsVelocityMatchedToRock(rockId) || standsOff)
                return GiveSpaceOrder($"+helm/{verb} {rockId}");
            _space.TellRefusal($"Already matched to rock {rockId}.");
            return false;
        }
        /// <summary>H: in an encounter she matches her lock (Q-53-15), and in a cluster the rock.</summary>
        public bool GiveMatchByKey() => _space != null && (_space.IsInActiveSpaceBubble()
            ? GiveSpaceOrder(TacSimSpaceCombatTactics.MatchCommand)
            : ClickSpaceMatchLockForTests());

        /// <summary>Y: she approaches the derelict on her lock or the rock, and intercepts any other lock.</summary>
        public bool GiveApproachByKey()
        {
            if (_space == null) return false;
            if (_space.IsLockedContactDerelictOrFriendly(out bool derelict) && derelict)
                return MushProtocol.TryValidateSafeCommandToken(SpaceLockId, out string hulk) && GiveSpaceOrder($"+helm/approach {hulk}");
            if (IsClusterAsteroidPocketId(_space.SelectedRockId))
                return GiveRockOrder("approach");
            return _space.IsInActiveSpaceBubble() && GiveSpaceOrder(TacSimSpaceCombatTactics.InterceptCommand);
        }

        public bool ClickSpaceDecoupleForTests() => GiveSpaceOrder("+helm/decouple");
        public bool ClickSpaceFlipRetroForTests()
        {
            if (_space == null || !_space.HasProgradeVector) return false;
            return GiveSpaceOrder(TacSimSpaceCombatTactics.BuildProgradeSlewCommand(_space.ProgradeBearingDeg, _space.ProgradePitchDeg, retrograde: true));
        }
        public bool ClickSpaceAlignProForTests()
        {
            if (_space == null || !_space.HasProgradeVector) return false;
            return GiveSpaceOrder(TacSimSpaceCombatTactics.BuildProgradeSlewCommand(_space.ProgradeBearingDeg, _space.ProgradePitchDeg, retrograde: false));
        }
        public bool ClickSpaceEmconAdvisoryForTests()
        {
            if (_space == null) return false;
            var tally = TacSimSpaceCombatTactics.SummarizeSpaceForces(_space.RadarBlips);
            bool hasLock = _space.ActiveLock != null || !string.IsNullOrEmpty(_space.LockedContactId);
            bool hasThreatLock = hasLock && !_space.IsLockedContactDerelictOrFriendly(out _);
            var adv = TacSimSpaceCombatTactics.EvaluateSpaceEmconAdvisory(
                _space.EmconPosture, tally.Hostiles, _space.IncomingTorpedoCount, hasThreatLock);
            if (!adv.Valid || string.IsNullOrEmpty(adv.ActionCommand)) return false;
            return GiveSpaceOrder(adv.ActionCommand);
        }
        public bool TriggerSpaceDoctrinePreset(string preset)
        {
            return GiveSpaceOrder(TacSimSpaceCombatTactics.BuildSpaceDoctrinePresetCommands(preset));
        }
        public bool IsSpaceVitalsVisible => _spaceVitalsBar != null && _spaceVitalsBar.activeSelf;
        public string SpaceVitalsSnapshot => _spaceVitalsText != null ? _spaceVitalsText.text : string.Empty;
        public string SpacePdcToggleLabelSnapshot => _spacePdcToggleLabel != null ? _spacePdcToggleLabel.text : string.Empty;
        public bool ClickSpacePdcToggleForTests() => HandleSpacePdcToggleClick();
        public string SpaceEmconToggleLabelSnapshot => _spaceEmconToggleLabel != null ? _spaceEmconToggleLabel.text : string.Empty;
        public bool ClickSpaceEmconToggleForTests() => HandleSpaceEmconToggleClick();

        private bool HandleSpaceEmconToggleClick()
        {
            if (_space == null || !_space.HasHullVitals || string.IsNullOrEmpty(_space.EmconPosture))
                return false;
            string next = TacSimSpaceCombatTactics.NextSpaceEmconPosture(_space.EmconPosture);
            return GiveSpaceOrder($"+helm/emcon {next}");
        }

        private bool HandleSpacePdcToggleClick()
        {
            if (_space == null || !_space.HasHullVitals || string.IsNullOrEmpty(_space.PdcModeLabel))
                return false;
            bool isAuto = string.Equals(_space.PdcModeLabel, "AUTO", StringComparison.OrdinalIgnoreCase);
            return GiveSpaceOrder(isAuto ? "+tac/pdc manual" : "+tac/pdc auto");
        }
        public string SpaceBandDiagramSnapshot => _spaceBandDiagramText != null ? _spaceBandDiagramText.text : string.Empty;
        public string SpaceCombatLogSnapshot => _spaceCombatLogText != null ? _spaceCombatLogText.text : string.Empty;
        public string SpaceCombatLogFilterSnapshot => _spaceLogFilter;
        public string GetSpaceLogFilterLabelForTests(int index) =>
            index >= 0 && index < _spaceLogFilterLabels.Length && _spaceLogFilterLabels[index] != null
                ? (_spaceLogFilterLabels[index].text ?? string.Empty)
                : string.Empty;
        public bool IsSpaceLogFilterInteractableForTests(int index) =>
            index >= 0 && index < _spaceLogFilterBtns.Length && _spaceLogFilterBtns[index] != null && _spaceLogFilterBtns[index].interactable;
        public bool IsSpacePicketStopInteractable => _spacePicketStopBtn != null && _spacePicketStopBtn.interactable;
        public bool IsSpacePicketRunInteractable => _spacePicketRunBtn != null && _spacePicketRunBtn.interactable;
        public void SetSpaceCombatLogFilter(string filter)
        {
            string norm = (filter ?? "all").Trim().ToLowerInvariant();
            _spaceLogFilter = (norm == "weapons" || norm == "pdc" || norm == "alerts") ? norm : "all";
            RefreshSpaceLogFilterVisuals();
            RefreshSpaceCombatLogDisplay();
        }
        private void RefreshSpaceLogFilterVisuals()
        {
            string[] keys = { "all", "weapons", "pdc", "alerts" };
            for (int i = 0; i < _spaceLogFilterBgs.Length && i < keys.Length; i++)
            {
                if (_spaceLogFilterBgs[i] == null) continue;
                _spaceLogFilterBgs[i].color = _spaceLogFilter == keys[i]
                    ? new Color(0.20f, 0.56f, 0.76f)
                    : new Color(0.11f, 0.19f, 0.28f);
            }
        }
        private static bool MatchesSpaceLogFilter(SpaceCombatEventItem ev, string filter)
        {
            if (string.IsNullOrEmpty(filter) || filter == "all") return true;
            string k = (ev.Kind ?? string.Empty).Trim().ToLowerInvariant();
            if (filter == "weapons")
                return k == "beam" || k == "railgun" || k == "torpedo" || k == "impact";
            if (filter == "pdc")
                return k == "pdc" || k == "pdc_mode";
            return k != "beam" && k != "railgun" && k != "torpedo" && k != "impact" && k != "pdc" && k != "pdc_mode";
        }
        public string SpaceCombatTallySnapshot => TacSimSpaceCombatTactics.FormatSpaceCombatTallyRich(_spaceTally);
        /// <summary>The fight is over when she comes to a berth.</summary>
        public void ClearSpaceCombatTally()
        {
            _spaceTally = default;
            RefreshSpaceCombatLogDisplay();
        }
        public string LastCopiedSpaceEngagementLog { get; private set; } = string.Empty;
        public bool ClickCopySpaceLogForTests() => HandleCopySpaceLogClick();
        public void ClearSpaceCombatLogForTests()
        {
            _spaceCombatLog.Clear();
            RefreshSpaceCombatLogDisplay();
        }

        private bool HandleCopySpaceLogClick()
        {
            if (_spaceCombatLog.Count == 0 && _spaceTally.ToString().Length == 0)
                return false;
            string report = TacSimSpaceCombatTactics.FormatSpaceEngagementReport(
                _space != null ? _space.BubbleTitle : string.Empty,
                _spaceTally,
                _spaceCombatLog);
            if (string.IsNullOrEmpty(report)) return false;
            LastCopiedSpaceEngagementLog = report;
            try { GUIUtility.systemCopyBuffer = report; } catch { }
            if (_spaceCopyLogLabel != null)
                _spaceCopyLogLabel.text = "COPIED";
            return true;
        }

        private JsonNode _lastLogFrame;
        public void AppendSpaceCombatEvent(SpaceCombatEventItem ev)
        {
            if (string.IsNullOrWhiteSpace(ev.Summary)) return;
            _spaceCombatLog.Add(ev);
            while (_spaceCombatLog.Count > 12)
                _spaceCombatLog.RemoveAt(0);
            RefreshSpaceCombatLogDisplay();
        }

        /// <summary>
        /// Logs what a `space.cockpit` frame tells: what changed since the one before, and each combat row once,
        /// whatever frames were lost. Gives the events to show and sound: none for the rows of a ship's first frame,
        /// because they may be old.
        /// </summary>
        public List<SpaceCombatEventItem> TakeSpaceCombatRows(JsonNode frame)
        {
            if (frame == null || !frame.IsObject) return new List<SpaceCombatEventItem>();
            var fresh = TacSimSpaceCombatTactics.CockpitChanges(_lastLogFrame, frame);
            _lastLogFrame = frame;
            fresh.ForEach(AppendSpaceCombatEvent);
            string ship = frame.Str("callsign", string.Empty);
            bool known = _lastCombatRow.TryGetValue(ship, out long last);
            foreach (var row in SpaceCombatRow.Read(frame))
            {
                if (row.Seq <= last) continue;
                last = row.Seq;
                _spaceTally.Add(row);
                var ev = row.ToEvent();
                AppendSpaceCombatEvent(ev);
                if (known) fresh.Add(ev);
            }
            _lastCombatRow[ship] = last;
            return fresh;
        }

        private void RefreshSpaceLogLockVisual()
        {
            bool hasTarget = !string.IsNullOrEmpty(_boundSpaceLogLockTarget);
            string currentLock = _space != null
                ? (!string.IsNullOrEmpty(_space.LockedContactId)
                    ? _space.LockedContactId
                    : (_space.ActiveLock != null ? _space.ActiveLock.ShipId : string.Empty))
                : string.Empty;
            bool alreadyLocked = hasTarget && !string.IsNullOrEmpty(currentLock) &&
                string.Equals(_boundSpaceLogLockTarget, currentLock, StringComparison.OrdinalIgnoreCase);
            IsSpaceLogLockTargetAlreadyLocked = alreadyLocked;
            if (_spaceLogLockBtn != null)
            {
                _spaceLogLockBtn.gameObject.SetActive(hasTarget);
                var bg = _spaceLogLockBtn.GetComponent<Image>();
                if (bg != null)
                    bg.color = alreadyLocked ? new Color(0.14f, 0.56f, 0.40f) : new Color(0.18f, 0.42f, 0.56f);
            }
            if (_spaceLogLockLabel != null && hasTarget)
            {
                string shortTgt = _boundSpaceLogLockTarget.Length > 6 ? _boundSpaceLogLockTarget.Substring(0, 6) : _boundSpaceLogLockTarget;
                _spaceLogLockLabel.text = alreadyLocked
                    ? $"LOCKED {shortTgt.ToUpperInvariant()}"
                    : $"LOCK {shortTgt.ToUpperInvariant()}";
            }
        }

        private void RefreshSpaceCombatLogDisplay()
        {
            if (_spaceCombatLogText == null) return;
            int cAll = _spaceCombatLog.Count;
            int cWpn = 0, cPdc = 0, cAlrt = 0;
            for (int ci = 0; ci < _spaceCombatLog.Count; ci++)
            {
                var ev = _spaceCombatLog[ci];
                if (MatchesSpaceLogFilter(ev, "weapons")) cWpn++;
                else if (MatchesSpaceLogFilter(ev, "pdc")) cPdc++;
                else cAlrt++;
            }
            string[] baseLbls = { "ALL", "WPN", "PDC", "ALRT" };
            string[] filterKeys = { "all", "weapons", "pdc", "alerts" };
            int[] cnts = { cAll, cWpn, cPdc, cAlrt };
            for (int fi = 0; fi < 4; fi++)
            {
                if (_spaceLogFilterLabels[fi] != null)
                    _spaceLogFilterLabels[fi].text = cnts[fi] > 0 ? $"{baseLbls[fi]} ({cnts[fi]})" : baseLbls[fi];
                if (_spaceLogFilterBtns[fi] != null)
                    _spaceLogFilterBtns[fi].interactable = fi == 0 || cnts[fi] > 0 || string.Equals(_spaceLogFilter, filterKeys[fi], StringComparison.Ordinal);
            }
            if (_spaceCopyLogBtn != null)
                _spaceCopyLogBtn.gameObject.SetActive(_spaceCombatLog.Count > 0);
            if (_spaceCopyLogLabel != null && _spaceCombatLog.Count > 0)
                _spaceCopyLogLabel.text = "COPY";
            if (_spaceCombatLog.Count == 0)
            {
                _boundSpaceLogLockTarget = string.Empty;
                RefreshSpaceLogLockVisual();
                _spaceCombatLogText.text = "<color=#667E94>ENGAGEMENT LOG: STANDBY</color>";
                return;
            }
            var sb = new StringBuilder(220);
            string tallyLine = SpaceCombatTallySnapshot;
            if (!string.IsNullOrEmpty(tallyLine))
                sb.Append(tallyLine);
            int shown = 0;
            string latestLockTarget = string.Empty;
            for (int i = _spaceCombatLog.Count - 1; i >= 0 && shown < 3; i--)
            {
                var e = _spaceCombatLog[i];
                if (!MatchesSpaceLogFilter(e, _spaceLogFilter)) continue;
                if (string.IsNullOrEmpty(latestLockTarget) &&
                    MushProtocol.TryValidateSafeCommandToken(e.TargetId, out string safeTgt, maxLen: 48))
                {
                    latestLockTarget = safeTgt;
                }
                if (sb.Length > 0) sb.Append('\n');
                string safeTag = MushProtocol.EscapeUnityRichText(e.Tag ?? "TAC");
                string safeSummary = MushProtocol.EscapeUnityRichText(e.Summary ?? string.Empty);
                string hex = string.IsNullOrEmpty(e.ToneHex) ? "#99CCEE" : e.ToneHex;
                sb.Append($"<color={hex}><b>[{safeTag}]</b></color> {safeSummary}");
                shown++;
            }
            _boundSpaceLogLockTarget = latestLockTarget;
            RefreshSpaceLogLockVisual();
            if (shown == 0)
            {
                if (sb.Length > 0) sb.Append('\n');
                sb.Append("<color=#7799B2>No matching engagement events.</color>");
            }
            _spaceCombatLogText.text = sb.ToString();
        }
        public void CycleSpaceSalvoForTests() => CycleSpaceTorpedoSalvo();
        public string GetSpaceMountRowLabelForTests(int index)
        {
            if (index < 0 || index >= _spaceMountRowPool.Count) return string.Empty;
            var slot = _spaceMountRowPool[index];
            return slot.Root != null && slot.Root.activeSelf && slot.Label != null ? (slot.Label.text ?? string.Empty) : string.Empty;
        }
        public bool IsSpaceMountRowInteractableForTests(int index)
        {
            if (index < 0 || index >= _spaceMountRowPool.Count) return false;
            var slot = _spaceMountRowPool[index];
            return slot.Root != null && slot.Root.activeSelf && slot.PrimaryButton != null && slot.PrimaryButton.interactable;
        }
        public bool ClickSpaceMountRowForTests(int index)
        {
            if (index < 0 || index >= _spaceMountRowPool.Count) return false;
            var slot = _spaceMountRowPool[index];
            if (slot.Root == null || !slot.Root.activeSelf || (slot.PrimaryButton != null && !slot.PrimaryButton.interactable) || string.IsNullOrEmpty(slot.BoundPrimaryCmd)) return false;
            OnCommandRequested?.Invoke(slot.BoundPrimaryCmd);
            return true;
        }
        public bool ClickSpaceMountModeToggleForTests(int index)
        {
            if (index < 0 || index >= _spaceMountRowPool.Count) return false;
            var slot = _spaceMountRowPool[index];
            if (slot.Root == null || !slot.Root.activeSelf || (slot.ModeToggleButton != null && !slot.ModeToggleButton.interactable) || string.IsNullOrEmpty(slot.BoundModeCmd)) return false;
            OnCommandRequested?.Invoke(slot.BoundModeCmd);
            return true;
        }
        public bool IsSpaceMountCooldownVisibleForTests(int index) =>
            index >= 0 && index < _spaceMountRowPool.Count && _spaceMountRowPool[index].CooldownTrack != null && _spaceMountRowPool[index].CooldownTrack.activeSelf;

        private const int MaxPooledSpaceMountRows = 8;
        private readonly List<PooledSpaceMountRow> _spaceMountRowPool = new List<PooledSpaceMountRow>(MaxPooledSpaceMountRows);

        // Wave 203: WoW-style slot readiness badge + bottom cooldown sweep chrome for every overlay hotkey button
        private sealed class OverlaySlotChrome
        {
            public Button Button;
            public Text StatusBadgeText;
            public Image CooldownSweepImage;
            public RectTransform CooldownSweepRect;
            public Text Number;
            public string LastStatusBadge = string.Empty;
            public float LastCooldownFrac;
        }
        private readonly List<Action> _arenaSlotActions = new List<Action>(8);
        private readonly List<string> _arenaSlotLabels = new List<string>(8);
        private readonly List<OverlaySlotChrome> _arenaSlotChrome = new List<OverlaySlotChrome>(8);

        public string GetOverlayActionSlotLabel(string context, int slotIndex)
        {
            List<string> labels = context == "Space Helm" ? _spaceHelmSlotLabels
                : context == "Ground Combat" ? _arenaSlotLabels
                : null;
            if (labels == null || slotIndex < 0 || slotIndex >= labels.Count) return string.Empty;
            return labels[slotIndex] ?? string.Empty;
        }
        public bool IsSpaceFireCardVisible => _spaceFireCard != null && _spaceFireCard.activeSelf;
        public string SpaceLockSummaryText => _spaceLockSummaryText != null ? _spaceLockSummaryText.text : string.Empty;
        public string SpaceFireHeaderSnapshot => _spaceFireHeaderText != null ? _spaceFireHeaderText.text : string.Empty;
        public int VisibleSpaceMountRowCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _spaceMountRowPool.Count; i++)
                {
                    if (_spaceMountRowPool[i].Root != null && _spaceMountRowPool[i].Root.activeSelf)
                        n++;
                }
                return n;
            }
        }

        public string GetSpaceMountRowText(int index)
        {
            if (index < 0 || index >= _spaceMountRowPool.Count || _spaceMountRowPool[index].Label == null)
                return string.Empty;
            return _spaceMountRowPool[index].Label.text ?? string.Empty;
        }

        public bool IsSpaceMountPrimaryInteractableForTests(int index)
        {
            if (index < 0 || index >= _spaceMountRowPool.Count || _spaceMountRowPool[index].PrimaryButton == null)
                return false;
            return _spaceMountRowPool[index].PrimaryButton.interactable;
        }

        public bool IsSpaceMountModeToggleInteractableForTests(int index)
        {
            if (index < 0 || index >= _spaceMountRowPool.Count || _spaceMountRowPool[index].ModeToggleButton == null)
                return false;
            return _spaceMountRowPool[index].ModeToggleButton.gameObject.activeSelf &&
                   _spaceMountRowPool[index].ModeToggleButton.interactable;
        }

        public void BuildOverlays(Transform gameplayHudRoot, Font sharedFont)
        {
            _font = sharedFont != null ? sharedFont : TacSimFonts.Base;
            _teamBtnImages.Clear();
            _unitBtnImages.Clear();
            _aiFillBtnImages.Clear();
            _aiFillButtons.Clear();
            _aiClassBtnImages.Clear();
            _modeBtnImages.Clear();
            _contactRowPool.Clear();
            _spaceMountRowPool.Clear();
            _spaceCombatBurnBtns.Clear();
            _detachmentSlotPool.Clear();
            _weaponSlotPool.Clear();
            _mindProfilePool.Clear();
            _postureButtons.Clear();
            _combatFeedLines.Clear();
            _ruleChipPool.Clear();
            _spaceHelmSlotActions.Clear();
            _spaceHelmSlotLabels.Clear();
            _spaceHelmSlotChrome.Clear();
            _arenaSlotActions.Clear();
            _arenaSlotLabels.Clear();
            _arenaSlotChrome.Clear();

            if (gameplayHudRoot == null) return;

            // 1. Slice 2 Orbital Mining, Space Tactical Bar & Doc 49 (`CC.9`) Fire-Control Card
            BuildSlice2OrbitalOpsBar(gameplayHudRoot);
            BuildSpaceFireControlCard(gameplayHudRoot);

            // 2. Diegetic OOC Simulator Selector Console GUI & Pooled 3D Cockpit HUD
            BuildArenaLobbyModal(gameplayHudRoot);
            BuildArenaBattleCockpitHud(gameplayHudRoot);
        }

        public void BindControllers(
            SurfaceMiningController surface,
            OocArenaController arena,
            SpaceFlightController space = null)
        {
            if (_arena != null) _arena.OnArenaStateUpdated -= RefreshArenaHud;
            if (_space != null) _space.OnSpaceTelemetryChanged -= RefreshSpaceFireCard;

            _surface = surface;
            _arena = arena;
            _space = space;

            if (_arena != null) _arena.OnArenaStateUpdated += RefreshArenaHud;
            if (_space != null) _space.OnSpaceTelemetryChanged += RefreshSpaceFireCard;

            RefreshLobbySelectionHighlights();
            RefreshArenaHud();
            RefreshSpaceFireCard();
        }

        private void OnDestroy()
        {
            if (_arena != null) _arena.OnArenaStateUpdated -= RefreshArenaHud;
            if (_space != null) _space.OnSpaceTelemetryChanged -= RefreshSpaceFireCard;
            _surface = null;
            _arena = null;
            _space = null;
            _questJournal = null;
            _tradeState = null;
            if (_arenaArmorDollTex != null)
            {
                if (Application.isPlaying) Destroy(_arenaArmorDollTex);
                else DestroyImmediate(_arenaArmorDollTex);
                _arenaArmorDollTex = null;
            }
            if (_targetArmorDollTex != null)
            {
                if (Application.isPlaying) Destroy(_targetArmorDollTex);
                else DestroyImmediate(_targetArmorDollTex);
                _targetArmorDollTex = null;
            }
        }

        public void ResetSessionState()
        {
            _seatedAtHelm = false;
            _selectedAdvanceSpot = null;
            _lastKeySpotsSignature = string.Empty;
            _keySpotDriveButtons.Clear();
            _lastArmorDollSignature = string.Empty;
            _lastTargetDollSignature = string.Empty;
            ActiveArmorDollUnitType = string.Empty;
            _dismissedDebriefMatchId = 0;
            _dismissedDebriefNoMatch = false;
            _lastDebriefCopyMatchId = 0;
            LastCopiedDebriefSummary = string.Empty;
            if (_orbitalOpsBar != null) _orbitalOpsBar.SetActive(false);
            _boundTargetBestWeaponId = string.Empty;
            _boundTargetVolleyCommands = Array.Empty<string>();
            IsSpaceLockInPdcRangeSnapshot = false;
            IsSpaceNearestFoeLockedSnapshot = false;
            IsSpaceNearestHulkLockedSnapshot = false;
            IsArenaAllStopActiveSnapshot = false;
            IsArenaInterceptingLockedTarget = false;
            ArenaBestWeaponSlotIdSnapshot = string.Empty;
            ActiveSpaceLaserPostureSnapshot = string.Empty;
            ArenaReceiverJammingSnapshot = string.Empty;
            ArenaObjectiveStatusSnapshot = string.Empty;
            _boundSpaceSlewLockCmd = string.Empty;
            if (_spaceSlewLockBtn != null) _spaceSlewLockBtn.gameObject.SetActive(false);
            _spaceCombatLog.Clear();
            if (_space != null) _space.ApplyBridgeState(null);
            _twice.Disarm();
            RefreshSpaceFlightState();
            if (_spaceTowBg != null) _spaceTowBg.color = new Color(0.14f, 0.42f, 0.34f);
            if (_spaceTowLabel != null) _spaceTowLabel.text = "TOW";
            if (_spaceRelTowBg != null) _spaceRelTowBg.color = new Color(0.32f, 0.22f, 0.22f);
            _spaceLogFilter = "all";
            RefreshSpaceLogFilterVisuals();
            RefreshSpaceCombatLogDisplay();
            _arenaCombatFeedFilter = "all";
            RefreshArenaCombatFeedFilterVisuals();
            string[] resetArenaFilterLabels = { "ALL", "HITS", "INC", "WARN" };
            for (int rfi = 0; rfi < _combatFeedFilterLabels.Length && rfi < resetArenaFilterLabels.Length; rfi++)
            {
                if (_combatFeedFilterLabels[rfi] != null)
                    _combatFeedFilterLabels[rfi].text = resetArenaFilterLabels[rfi];
                if (_combatFeedFilterBtns[rfi] != null)
                    _combatFeedFilterBtns[rfi].interactable = true;
            }
            _spaceTally = default;
            _lastCombatRow.Clear();
            LastCopiedSpaceEngagementLog = string.Empty;
            RefreshSpaceCombatLogDisplay();
            if (_spacePicketAlertBar != null) _spacePicketAlertBar.SetActive(false);
            if (_spaceCriticalAlertBar != null) _spaceCriticalAlertBar.SetActive(false);
            if (_spaceFireCard != null) _spaceFireCard.SetActive(false);
            if (_arenaLobbyModal != null) _arenaLobbyModal.SetActive(false);
            if (_arenaBattleHudRoot != null) _arenaBattleHudRoot.SetActive(false);
            if (_detachmentBar != null) _detachmentBar.SetActive(false);
            DetachmentRosterSnapshot = string.Empty;
            if (_targetInspectCard != null) _targetInspectCard.SetActive(false);
            if (_mindStrip != null) _mindStrip.SetActive(false);
            if (_combatFeedPanel != null) _combatFeedPanel.SetActive(false);
            if (_arenaDebriefCard != null) _arenaDebriefCard.SetActive(false);
            if (_rulesDrawer != null) _rulesDrawer.SetActive(false);
            _rulesDrawerOpen = false;
            _recommendedDrillId = string.Empty;
            _selectedTournamentFilter = string.Empty;
            _selectedTournamentScope = TournamentBoardScope.All;
            _selectedLobbyAiClassIdx = -1;
            _selectedLobbyAiMindIdx = 0;
            _selectedLobbyOwnMindIdx = -1;
            if (_lobbyAiMindCycleLabel != null) _lobbyAiMindCycleLabel.text = "AI MIND: LINE";
            if (_lobbyOwnMindCycleLabel != null) _lobbyOwnMindCycleLabel.text = "MY MIND: DEFAULT";
            HighlightPillGroup(_aiClassBtnImages, -1, new Color(0.24f, 0.62f, 0.84f));
            if (_arenaLobbyStartBtn != null) _arenaLobbyStartBtn.interactable = true;
            if (_arenaLobbyRangeButton != null) _arenaLobbyRangeButton.interactable = true;
            RefreshTournamentLeaderboardDisplay();
            if (_arenaLobbyLiveRosterText != null) _arenaLobbyLiveRosterText.text = DefaultLobbyRosterHint;
        }

        public void SetOpsDrawerExpanded(bool expanded)
        {
            if (IsOpsDrawerExpanded == expanded) return;
            IsOpsDrawerExpanded = expanded;
            RefreshOrbitalOpsVisibility();
            OnOpsDrawerToggled?.Invoke(IsOpsDrawerExpanded);
        }

        public void ToggleOpsDrawer()
        {
            SetOpsDrawerExpanded(!IsOpsDrawerExpanded);
        }

        public bool IsArenaLiveCombatActive => _arena != null && _arena.IsArenaActive;

        public bool IsSpaceHelmCombatActive => _seatedAtHelm &&
                                               (_surface == null || !_surface.IsExcursionActive) &&
                                               (_arena == null || !_arena.IsArenaActive);

        public void SetHelmSeatedVisible(bool seatedAtHelm)
        {
            _seatedAtHelm = seatedAtHelm;
            if (!seatedAtHelm)
                IsOpsDrawerExpanded = false;
            RefreshOrbitalOpsVisibility();
            RefreshSpaceFireCard();
        }

        private void RefreshOrbitalLicenseReadiness(out string collarLicenseTag)
        {
            var view = _tradeState?.Charter.License ?? PortSectionView.Loading;
            var row = view.Data;
            // One that is in force needs no button here. The character sheet has it.
            _license?.Show(row == null || row.Str("status") == "in_force" ? null : TacSimTreasury.LicenseAct(row));
            string line = _license != null ? _license.Line : string.Empty;
            OrbitalLicenseStatusSnapshot = TacSimTreasury.LicenseLine(view) + (line.Length > 0 ? $" — {line}" : string.Empty);
            collarLicenseTag = $" · {MushProtocol.EscapeUnityRichText(OrbitalLicenseStatusSnapshot)}";
        }

        private void RefreshOrbitalOpsBarInteractivity()
        {
            bool hullWrecked = _space != null && _space.IsHullWrecked;
            bool dockingActive = _space != null && _space.IsDockingActive;
            bool hasBurnDv = _space == null || !_space.HasDeltaV || _space.DeltaVMps > 0;

            RefreshOrbitalLicenseReadiness(out _);
            string activeMatchedRock = _space != null ? _space.AuthoritativeMatchedRockId : string.Empty;
            string activeApproachRock = _space != null ? _space.AuthoritativeApproachingRockId : string.Empty;
            bool canApproachRock = SpaceOrder("+helm/approach").Interactable;
            // Wave MD: Label Rock A/B/C buttons with live spectral class & range + highlight active/M-type rocks
            SpaceRockButtonsSnapshot = string.Empty;
            var rockBtns = new (Button btn, string id)[]
            {
                (_spaceRockABtn, "A"),
                (_spaceRockBBtn, "B"),
                (_spaceRockCBtn, "C")
            };
            var rockBtnSb = new StringBuilder(128);
            for (int rbi = 0; rbi < rockBtns.Length; rbi++)
            {
                var b = rockBtns[rbi].btn;
                if (b == null) continue;
                string rid = rockBtns[rbi].id;
                string lbl = $"ROCK {rid}";
                Color col = new Color(0.16f, 0.34f, 0.30f);
                if (_space != null && _space.TryGetOrbitalRockBlip(rid, out var rkBlip))
                {
                    string specShort = !string.IsNullOrEmpty(rkBlip.SpectralClass)
                        ? rkBlip.SpectralClass.Replace("-TYPE", string.Empty)
                        : string.Empty;
                    string distShort = rkBlip.RangeKm >= 1.0
                        ? $"{rkBlip.RangeKm:0.0}km"
                        : $"{Math.Round(rkBlip.RangeKm * 1000.0):0}m";
                    lbl = !string.IsNullOrEmpty(specShort)
                        ? $"ROCK {rid} [{specShort} · {distShort}]"
                        : $"ROCK {rid} ({distShort})";
                    bool isSel = string.Equals(activeMatchedRock, rid, StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(activeApproachRock, rid, StringComparison.OrdinalIgnoreCase);
                    if (isSel)
                        col = new Color(0.16f, 0.56f, 0.42f);
                    else if (string.Equals(specShort, "M", StringComparison.OrdinalIgnoreCase))
                        col = new Color(0.46f, 0.36f, 0.12f);
                }
                var bTxt = b.GetComponentInChildren<Text>();
                if (bTxt != null) bTxt.text = lbl;
                var bImg = b.GetComponent<Image>();
                if (bImg != null) bImg.color = col;
                if (rockBtnSb.Length > 0) rockBtnSb.Append(" | ");
                rockBtnSb.Append(lbl);
            }
            SpaceRockButtonsSnapshot = rockBtnSb.ToString();
            if (_spaceNextRockBtn != null)
            {
                string curRock = _space != null ? _space.SelectedRockId : string.Empty;
                string nextId = string.Empty;
                double nextKm = 0.0;
                int rockCount = 0;
                bool hasNextRock = _space != null && _space.TryGetNextOrbitalRockId(curRock, out nextId, out nextKm, out rockCount);
                _spaceNextRockId = hasNextRock ? nextId : string.Empty;
                if (_spaceNextRockBtnLbl != null)
                {
                    _spaceNextRockBtnLbl.text = hasNextRock
                        ? (nextKm >= 10.0 ? $"NEXT: {nextId} ({nextKm:0.0}km)" : $"NEXT: {nextId}")
                        : (rockCount > 0 ? "ONLY ROCK" : "NEXT ROCK");
                }
            }
            // Wave MM: Cluster Top-Value Ore Rock recommendation & guarded 1-click approach
            SpaceTopOreRockSummarySnapshot = string.Empty;
            _spaceTopOreRockId = string.Empty;
            if (_spaceTopOreRockBtn != null)
            {
                string bestRockId = string.Empty;
                double bestRockKm = double.MaxValue;
                TacSimTradeAndShipState.SpectralOreValuation bestRockVal = default;
                bool foundTopOre = false;
                if (_space != null && _tradeState != null)
                {
                    var detectedRocks = _space.GetDetectedOrbitalRocks();
                    for (int ri = 0; ri < detectedRocks.Count; ri++)
                    {
                        var rk = detectedRocks[ri];
                        if (string.IsNullOrEmpty(rk.Id) || string.IsNullOrEmpty(rk.SpectralClass))
                            continue;
                        if (!_tradeState.TryResolveSpectralOreMarket(rk.SpectralClass, out var val) || val.BestBidMinor <= 0)
                            continue;
                        bool better = !foundTopOre ||
                            val.BestBidMinor > bestRockVal.BestBidMinor ||
                            (val.BestBidMinor == bestRockVal.BestBidMinor && rk.RangeKm < bestRockKm);
                        if (better)
                        {
                            foundTopOre = true;
                            bestRockId = rk.Id.Trim().ToUpperInvariant();
                            bestRockKm = rk.RangeKm;
                            bestRockVal = val;
                        }
                    }
                }
                if (foundTopOre)
                {
                    _spaceTopOreRockId = bestRockId;
                    long topCrPerT = bestRockVal.BestBidMinor / 100;
                    SpaceTopOreRockSummarySnapshot =
                        $"TOP ORE: ROCK {bestRockId} ({bestRockVal.SpectralCode} · {bestRockVal.TopOreLabel} {topCrPerT}cr/t @ {bestRockVal.BestPortLabel})";
                    bool onTopRock =
                        string.Equals(activeMatchedRock, bestRockId, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(activeApproachRock, bestRockId, StringComparison.OrdinalIgnoreCase);
                    bool canApproachTop = canApproachRock && !onTopRock;
                    _spaceTopOreRockBtn.gameObject.SetActive(true);
                    if (_spaceTopOreRockBtnLbl != null)
                    {
                        if (onTopRock)
                            _spaceTopOreRockBtnLbl.text = $"TOP ORE: {bestRockId} (ACTIVE)";
                        else if (hullWrecked)
                            _spaceTopOreRockBtnLbl.text = "HULL WRECKED";
                        else if (dockingActive)
                            _spaceTopOreRockBtnLbl.text = "DOCKING";
                        else if (!hasBurnDv)
                            _spaceTopOreRockBtnLbl.text = "0 dV";
                        else
                            _spaceTopOreRockBtnLbl.text = $"TOP ORE: {bestRockId} ({topCrPerT}cr/t)";
                    }
                    if (_spaceTopOreRockBtnImg != null)
                    {
                        _spaceTopOreRockBtnImg.color = onTopRock
                            ? new Color(0.14f, 0.50f, 0.36f)
                            : (canApproachTop ? new Color(0.58f, 0.44f, 0.10f) : new Color(0.24f, 0.22f, 0.20f));
                    }
                }
                else
                {
                    _spaceTopOreRockBtn.gameObject.SetActive(false);
                }
            }
            // Wave ND: Live +mine/ping Cluster Assay Ranker & Safe Best-Rock Approach CTA
            OrbitalBestAssaySummarySnapshot = string.Empty;
            _spaceBestAssayRockId = string.Empty;
            if (_spaceBestAssayBtn != null)
            {
                if (_tradeState != null && _tradeState.TryPickBestAssayedRock(out var bestAssay))
                {
                    _spaceBestAssayRockId = bestAssay.RockId;
                    long estCr = (long)Math.Round(bestAssay.EstValueMinor / 100.0);
                    string tenureBit = !string.IsNullOrEmpty(bestAssay.TenureLabel) ? $" · {bestAssay.TenureLabel}" : string.Empty;
                    string riskBit = bestAssay.IsBloomRisk ? " · +18 Bloom Risk" : string.Empty;
                    OrbitalBestAssaySummarySnapshot =
                        $"BEST ASSAY: Rock {bestAssay.RockId} (~{estCr:0}cr · {bestAssay.TotalReserveTonnes}t{tenureBit}{riskBit})";
                    bool onBestAssay =
                        string.Equals(activeMatchedRock, bestAssay.RockId, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(activeApproachRock, bestAssay.RockId, StringComparison.OrdinalIgnoreCase);
                    bool canApproachAssay = canApproachRock && !onBestAssay;
                    _spaceBestAssayBtn.gameObject.SetActive(true);
                    if (_spaceBestAssayBtnLbl != null)
                    {
                        if (onBestAssay)
                            _spaceBestAssayBtnLbl.text = $"ON BEST ASSAY: {bestAssay.RockId}";
                        else if (hullWrecked)
                            _spaceBestAssayBtnLbl.text = "HULL WRECKED";
                        else if (dockingActive)
                            _spaceBestAssayBtnLbl.text = "DOCKING";
                        else if (!hasBurnDv)
                            _spaceBestAssayBtnLbl.text = "0 dV";
                        else
                            _spaceBestAssayBtnLbl.text = estCr > 0
                                ? $"BEST ASSAY: {bestAssay.RockId} (~{estCr:0}cr)"
                                : $"BEST ASSAY: {bestAssay.RockId} ({bestAssay.TotalReserveTonnes}t)";
                    }
                    if (_spaceBestAssayBtnImg != null)
                    {
                        _spaceBestAssayBtnImg.color = onBestAssay
                            ? new Color(0.14f, 0.52f, 0.36f)
                            : (canApproachAssay ? new Color(0.16f, 0.50f, 0.44f) : new Color(0.24f, 0.22f, 0.20f));
                    }
                }
                else
                {
                    _spaceBestAssayBtn.gameObject.SetActive(false);
                }
            }
            string activeAssayRock = !string.IsNullOrEmpty(_lastCollarActiveRock)
                ? _lastCollarActiveRock
                : activeMatchedRock;
            bool activeDepletedNow = _tradeState != null &&
                !string.IsNullOrEmpty(activeAssayRock) &&
                _tradeState.TryGetOrbitalRockAssay(activeAssayRock, out var opsAssay) &&
                opsAssay != null &&
                opsAssay.TotalReserveTonnes <= 0;
            IsActiveRockDepleted = activeDepletedNow;
            IsOrbitalProspectorRequired = _space != null && _space.HasAuthoritativeProspectorFlag && !_space.AuthoritativeIsProspector;
            OrbitalAssaySummarySnapshot = _tradeState != null ? _tradeState.FormatOrbitalAssaySummary() : string.Empty;
            string tenureRockId = !string.IsNullOrEmpty(_lastCollarActiveRock)
                ? _lastCollarActiveRock
                : (!string.IsNullOrEmpty(activeMatchedRock)
                    ? activeMatchedRock
                    : (!string.IsNullOrEmpty(activeApproachRock)
                        ? activeApproachRock
                        : (_space != null ? _space.SelectedRockId : string.Empty)));
            ApplySpaceTenureButtonGuards(tenureRockId);
            RefreshSpaceMiningButtons();
            RefreshOrbitalOreReturnBar();
        }

        private void RefreshOrbitalOreReturnBar()
        {
            if (_orbitalOreReturnBar == null) return;
            if (_tradeState == null ||
                !string.IsNullOrEmpty(_tradeState.ShipDockedPort) ||
                !_tradeState.TryEvaluateOrbitalOreHoldReturn(out var ret))
            {
                _orbitalOreReturnBar.SetActive(false);
                _orbitalOreReturnPlanCmd = string.Empty;
                return;
            }

            bool hullWrecked = _space != null && _space.IsHullWrecked;
            bool dockingActive = _space != null && _space.IsDockingActive;
            bool isUnderWay = _tradeState.IsVoyageUnderWay;
            bool hasBurnDv = _space == null || !_space.HasDeltaV || _space.DeltaVMps > 0;
            bool canPlan = !hullWrecked && !dockingActive && !isUnderWay && hasBurnDv && !string.IsNullOrEmpty(ret.PlanCommand);

            string holdPrefix = ret.HoldMaxTonnes > 0
                ? (ret.IsHoldFull
                    ? $"[HOLD FULL] {ret.HoldUsedTonnes}/{ret.HoldMaxTonnes}t ({ret.HoldFillPercent}%)"
                    : $"ORE HOLD: {ret.HoldUsedTonnes}/{ret.HoldMaxTonnes}t ({ret.HoldFillPercent}%)")
                : $"ORE HOLD: {ret.OreTonnes}t";
            long grossCr = (long)Math.Round(ret.EstGrossMinor / 100.0);
            string splitClause = !string.IsNullOrEmpty(ret.SplitPortSummary) ? $" · {ret.SplitPortSummary}" : string.Empty;
            string worksClause = !string.IsNullOrEmpty(ret.RecommendedWorksSummary) ? $" · {ret.RecommendedWorksSummary}" : string.Empty;
            if (_orbitalOreReturnText != null)
            {
                _orbitalOreReturnText.text = $"{holdPrefix} · {ret.OreSummary} · Best Return: {ret.BestPortLabel} (~{grossCr:0}cr){splitClause}{worksClause}";
            }

            Color accent = ret.IsHoldNearlyFull
                ? new Color(0.28f, 0.96f, 0.62f, 0.98f)
                : new Color(0.32f, 0.80f, 0.98f, 0.95f);
            if (_orbitalOreReturnAccentImg != null) _orbitalOreReturnAccentImg.color = accent;

            string btnLbl;
            Color btnCol;
            if (hullWrecked)
            {
                btnLbl = "HULL WRECKED";
                btnCol = new Color(0.28f, 0.14f, 0.14f, 0.88f);
            }
            else if (dockingActive)
            {
                btnLbl = "DOCKING";
                btnCol = new Color(0.22f, 0.24f, 0.28f, 0.85f);
            }
            else if (isUnderWay)
            {
                btnLbl = "UNDER WAY";
                btnCol = new Color(0.20f, 0.28f, 0.36f, 0.88f);
            }
            else if (!hasBurnDv)
            {
                btnLbl = "0 dV";
                btnCol = new Color(0.26f, 0.22f, 0.20f, 0.88f);
            }
            else
            {
                btnLbl = $"PLAN RETURN -> {ret.BestPortLabel.ToUpperInvariant()}";
                btnCol = ret.IsHoldNearlyFull
                    ? new Color(0.12f, 0.56f, 0.36f, 0.96f)
                    : new Color(0.14f, 0.44f, 0.58f, 0.96f);
            }

            _orbitalOreReturnPlanCmd = canPlan ? ret.PlanCommand : string.Empty;
            if (_orbitalOreReturnPlanBtn != null) _orbitalOreReturnPlanBtn.interactable = canPlan;
            if (_orbitalOreReturnPlanLbl != null) _orbitalOreReturnPlanLbl.text = btnLbl;
            if (_orbitalOreReturnPlanBtnImg != null) _orbitalOreReturnPlanBtnImg.color = btnCol;

            if (_orbitalOreReturnBarRt != null)
            {
                float yMin = 4f;
                if (_orbitalCollarBar != null && _orbitalCollarBar.activeSelf) yMin += 36f;
                _orbitalOreReturnBarRt.offsetMin = new Vector2(0f, yMin);
                _orbitalOreReturnBarRt.offsetMax = new Vector2(0f, yMin + 30f);
            }
            _orbitalOreReturnBar.SetActive(true);
        }

        public void UpdateOrbitalTargetReadout(
            string rockId,
            string contactId,
            string matchedRockId = null,
            string approachingRockId = null,
            string lockFacet = null,
            double rockRangeMeters = -1.0,
            double rockRelSpeedMps = -1.0)
        {
            if (_orbitalTargetLabel != null)
            {
                string r = string.IsNullOrEmpty(rockId) ? "NONE" : MushProtocol.EscapeUnityRichText(rockId);
                string rState = string.Empty;
                if (!string.IsNullOrEmpty(rockId))
                {
                    if (string.Equals(rockId, matchedRockId, StringComparison.OrdinalIgnoreCase))
                        rState = " <color=#55FF99>[MATCHED]</color>";
                    else if (string.Equals(rockId, approachingRockId, StringComparison.OrdinalIgnoreCase))
                        rState = " <color=#FFCC55>[APPROACH]</color>";
                    else if (matchedRockId != null || approachingRockId != null)
                        rState = " <color=#FF8866>[UNMATCHED]</color>";
                }
                string c = string.IsNullOrEmpty(contactId) ? "NONE" : MushProtocol.EscapeUnityRichText(contactId);
                string bandTag = !string.IsNullOrEmpty(lockFacet)
                    ? $" <color=#FFBB55>[{MushProtocol.EscapeUnityRichText(lockFacet.ToUpperInvariant())} BAND]</color>"
                    : string.Empty;
                _orbitalTargetLabel.text = $"ROCK: <b>{r}</b>{rState} | LOCK: <b>{c}</b>{bandTag}";
            }
            RefreshOrbitalOpsVisibility();
            RefreshOrbitalCollarHud(rockId, matchedRockId, approachingRockId, rockRangeMeters, rockRelSpeedMps);
            RefreshOrbitalOreReturnBar();
            RefreshSpaceFireCard();
        }

        public bool TriggerOrbitalCollarPrimaryAction()
        {
            if (!IsOrbitalCollarVisible || !IsOrbitalCollarPrimaryInteractable || string.IsNullOrEmpty(_orbitalCollarPrimaryCmd))
                return false;
            OnCommandRequested?.Invoke(_orbitalCollarPrimaryCmd);
            return true;
        }

        /// <summary>How far the rock is on the radar, or -1 when it is not there.</summary>
        private double RockRangeMeters(string rockId)
        {
            if (_space == null || _space.RadarBlips == null) return -1.0;
            foreach (var b in _space.RadarBlips)
                if (b.IsRock && string.Equals(b.Id, rockId, StringComparison.OrdinalIgnoreCase))
                    return Math.Max(0.0, b.RangeKm * 1000.0);
            return -1.0;
        }

        private void RefreshOrbitalCollarHud(
            string rockId,
            string matchedRockId,
            string approachingRockId,
            double explicitRangeMeters,
            double relSpeedMps)
        {
            if (_orbitalCollarBar == null) return;
            string activeRock = !string.IsNullOrEmpty(rockId)
                ? rockId.Trim().ToUpperInvariant()
                : (!string.IsNullOrEmpty(matchedRockId)
                    ? matchedRockId.Trim().ToUpperInvariant()
                    : (!string.IsNullOrEmpty(approachingRockId)
                        ? approachingRockId.Trim().ToUpperInvariant()
                        : string.Empty));
            if (string.IsNullOrEmpty(activeRock))
            {
                _orbitalCollarBar.SetActive(false);
                OrbitalCollarInEnvelope = false;
                _orbitalCollarPrimaryCmd = string.Empty;
                _selectedOrbitalMineFamily = string.Empty;
                _orbitalCollarBestFamilyToken = string.Empty;
                OrbitalMineFamilyOptionsSnapshot = string.Empty;
                _lastCollarActiveRock = string.Empty;
                return;
            }
            if (!string.Equals(_lastCollarActiveRock, activeRock, StringComparison.OrdinalIgnoreCase))
            {
                _selectedOrbitalMineFamily = string.Empty;
            }
            _lastCollarActiveRock = activeRock;
            _lastCollarMatchedRock = matchedRockId ?? string.Empty;
            _lastCollarApproachingRock = approachingRockId ?? string.Empty;
            _lastCollarExplicitRangeM = explicitRangeMeters;
            _lastCollarRelSpeedMps = relSpeedMps;

            double rangeM = explicitRangeMeters < 0.0 ? RockRangeMeters(activeRock) : explicitRangeMeters;
            // Review B-196 / B-21 / B-91: Fall back to live rock relative speed from SpaceFlightController when unset.
            if (relSpeedMps < 0.0 && _space != null && _space.TryGetRockRelSpeedMps(activeRock, out double liveRockSpeed))
                relSpeedMps = liveRockSpeed;

            bool isMatched = !string.IsNullOrEmpty(matchedRockId) &&
                string.Equals(activeRock, matchedRockId.Trim(), StringComparison.OrdinalIgnoreCase);
            string activeLaserRock = _space != null ? (_space.AuthoritativeMiningLaserRockId ?? string.Empty).Trim().ToUpperInvariant() : string.Empty;
            bool anyLaserActive = _space != null && (_space.IsAuthoritativeMiningLaserActive || !string.IsNullOrEmpty(activeLaserRock));
            bool isLaserActive = anyLaserActive &&
                (string.IsNullOrEmpty(activeLaserRock) || string.Equals(activeLaserRock, activeRock, StringComparison.OrdinalIgnoreCase));
            bool laserBusyOtherRock = anyLaserActive && !isLaserActive && !string.IsNullOrEmpty(activeLaserRock);
            bool inRangeCollar = isMatched || (rangeM >= 0.0 && rangeM <= 2000.0);
            bool speedOk = isMatched || relSpeedMps < 0.0 || relSpeedMps < 5.0;
            OrbitalCollarInEnvelope = inRangeCollar && speedOk;

            float fillFrac;
            if (isMatched)
                fillFrac = 1f;
            else if (rangeM >= 0.0)
                fillFrac = Mathf.Clamp01(1f - (float)(Math.Max(0.0, rangeM - 2000.0) / 18000.0));
            else
                fillFrac = !string.IsNullOrEmpty(approachingRockId) ? 0.55f : 0.25f;

            string rangeTxt = rangeM >= 0.0
                ? (rangeM >= 10000.0 ? $"{rangeM / 1000.0:0.0} km" : $"{Math.Round(rangeM):0} m")
                : "RANGE SCANNING";
            string speedTxt = relSpeedMps >= 0.0 ? $" · {relSpeedMps:0.0} m/s" : string.Empty;
            string etaTxt = string.Empty;
            if (!isMatched && rangeM >= 0.0 && relSpeedMps >= 1.0)
            {
                if (rangeM > 2000.0)
                {
                    int etaS = Mathf.Max(1, Mathf.RoundToInt((float)((rangeM - 2000.0) / relSpeedMps)));
                    etaTxt = etaS >= 60 ? $" · ETA {etaS / 60}m {etaS % 60}s" : $" · ETA {etaS}s";
                }
                else if (!string.IsNullOrEmpty(approachingRockId) && rangeM > 600.0)
                {
                    int etaS = Mathf.Max(1, Mathf.RoundToInt((float)((rangeM - 600.0) / relSpeedMps)));
                    etaTxt = etaS >= 60 ? $" · ETA {etaS / 60}m {etaS % 60}s" : $" · ETA {etaS}s";
                }
            }
            int effectiveMaxDrones = (_space != null && _space.AuthoritativeMaxDrones > 0)
                ? Math.Min(MaxCollectorDroneSlots, _space.AuthoritativeMaxDrones)
                : MaxCollectorDroneSlots;
            int activeDrones = _space != null ? Math.Max(0, _space.AuthoritativeActiveDroneCount) : 0;
            int freeDroneSlots = Math.Max(0, effectiveMaxDrones - activeDrones);
            bool prospectorRequired = _space != null && _space.HasAuthoritativeProspectorFlag && !_space.AuthoritativeIsProspector;
            bool droneBayFull = freeDroneSlots <= 0;
            bool dronesTooClose = isMatched && rangeM >= 0.0 && rangeM < DroneLaunchStandoffMeters;
            bool stationHeldByDrones = activeDrones > 0;
            OrbitalFreeDroneSlots = freeDroneSlots;
            IsOrbitalProspectorRequired = prospectorRequired;
            IsOrbitalDroneBayFull = droneBayFull;
            IsOrbitalDroneStandoffBlocked = dronesTooClose;
            IsOrbitalStationHeldByDrones = stationHeldByDrones;
            _orbitalCollarBulkDroneCount = freeDroneSlots > 0 ? freeDroneSlots : effectiveMaxDrones;
            string dronesTxt = activeDrones > 0
                ? (droneBayFull
                    ? $" · Drones: {activeDrones}/{effectiveMaxDrones} (Bay Full · Station Held)"
                    : $" · Drones: {activeDrones}/{effectiveMaxDrones} (Station Held)")
                : (prospectorRequired ? " · [DRAY-P REQ FOR DRONES]" : string.Empty);
            string standoffTxt = dronesTooClose
                ? " · [STAND OFF <250m — APPROACH TO RESET]"
                : string.Empty;

            // Wave NK: Live mining laser yield/valuation telemetry & per-slot collector drone wing summary
            OrbitalLaserTelemetrySnapshot = string.Empty;
            OrbitalDroneWingSnapshot = string.Empty;
            string laserTelemetryTxt = string.Empty;
            string droneWingTxt = string.Empty;
            if (isLaserActive && _space != null)
            {
                int laserYield = _space.AuthoritativeLaserYieldTonnes;
                string laserFam = _space.AuthoritativeLaserFamily;
                long durSec = (_space.AuthoritativeLaserDueIc > _space.AuthoritativeLaserStartedIc && _space.AuthoritativeLaserStartedIc > 0)
                    ? (_space.AuthoritativeLaserDueIc - _space.AuthoritativeLaserStartedIc)
                    : 0L;
                string valPart = string.Empty;
                if (laserYield > 0 && !string.IsNullOrEmpty(laserFam) && _tradeState != null &&
                    _tradeState.TryResolveWashFamilyOreMarket(laserFam, out var lq) && lq.BestBidMinor > 0)
                {
                    long estCr = (long)Math.Round((lq.BestBidMinor * Math.Min(laserYield, lq.BestBidQty)) / 100.0);
                    string portPart = !string.IsNullOrEmpty(lq.BestPortLabel) ? $" @ {lq.BestPortLabel}" : string.Empty;
                    valPart = $" (~{estCr:0}cr{portPart})";
                }
                string durPart = durSec > 0 ? $" · {durSec}s" : string.Empty;
                if (laserYield > 0 || !string.IsNullOrEmpty(laserFam))
                {
                    string famWord = !string.IsNullOrEmpty(laserFam) ? $" {laserFam}" : string.Empty;
                    string yieldWord = laserYield > 0 ? $"{laserYield}t" : "Active";
                    OrbitalLaserTelemetrySnapshot = $"Laser: {yieldWord}{famWord}{valPart}{durPart}";
                    laserTelemetryTxt = $" · {OrbitalLaserTelemetrySnapshot}";
                }
            }
            if (_space != null && _space.AuthoritativeDroneWing != null && _space.AuthoritativeDroneWing.Count > 0)
            {
                var wingParts = new List<string>(_space.AuthoritativeDroneWing.Count);
                for (int wi = 0; wi < _space.AuthoritativeDroneWing.Count; wi++)
                {
                    var w = _space.AuthoritativeDroneWing[wi];
                    string shortFam = string.IsNullOrEmpty(w.FamilyLabel)
                        ? string.Empty
                        : "·" + w.FamilyLabel.Split(' ')[0];
                    wingParts.Add($"#{w.Slot} {w.RockId}{shortFam}");
                }
                OrbitalDroneWingSnapshot = "Wing: " + string.Join(", ", wingParts);
                droneWingTxt = $" · {OrbitalDroneWingSnapshot}";
            }
            bool holdFull = false;
            int freeT = 0;
            string holdTxt = string.Empty;
            if (_tradeState != null && _tradeState.HoldMassLimitTonnes > 0)
            {
                freeT = Math.Max(0, _tradeState.HoldMassLimitTonnes - _tradeState.HoldMassTonnes);
                holdFull = freeT <= 0;
                holdTxt = holdFull
                    ? $" · HOLD FULL ({_tradeState.HoldMassTonnes}/{_tradeState.HoldMassLimitTonnes}t)"
                    : $" · Hold: {freeT}/{_tradeState.HoldMassLimitTonnes}t free";
            }

            Color accentCol;
            Color btnCol;
            string statusTag;
            string btnLabel;
            if (isLaserActive && isMatched)
            {
                accentCol = new Color(0.28f, 0.96f, 0.68f, 1f);
                btnCol = new Color(0.12f, 0.56f, 0.40f, 1f);
                statusTag = "EXTRACTING ORE";
                bool canDeployDronePrimary = !prospectorRequired && !droneBayFull && !dronesTooClose;
                if (canDeployDronePrimary)
                {
                    int selDroneQty = ResolveClampedCollectorDroneCount();
                    btnLabel = selDroneQty > 1 ? $"DEPLOY {selDroneQty}x DRONES" : "DEPLOY DRONE";
                    _orbitalCollarPrimaryCmd = selDroneQty > 1 ? $"space:mine_drones:{selDroneQty}" : "space:mine_drones";
                }
                else
                {
                    int ly = _space != null ? _space.AuthoritativeLaserYieldTonnes : 0;
                    btnLabel = ly > 0 ? $"LASER CYCLING ({ly}t)" : "LASER CYCLING";
                    _orbitalCollarPrimaryCmd = string.Empty;
                }
            }
            else if (isMatched)
            {
                accentCol = new Color(0.28f, 0.96f, 0.68f, 1f);
                btnCol = new Color(0.12f, 0.60f, 0.38f, 1f);
                statusTag = "VELOCITY MATCHED · READY TO EXTRACT";
                btnLabel = "EXTRACT ORE";
                _orbitalCollarPrimaryCmd = "space:mine_laser";
            }
            else if (OrbitalCollarInEnvelope)
            {
                accentCol = new Color(0.32f, 0.95f, 0.72f, 1f);
                btnCol = new Color(0.14f, 0.58f, 0.46f, 1f);
                statusTag = "IN COLLAR (≤2000m) · MATCH VELOCITY";
                btnLabel = "MATCH VELOCITY";
                _orbitalCollarPrimaryCmd = "space:helm_match";
            }
            else
            {
                accentCol = new Color(0.96f, 0.76f, 0.26f, 1f);
                btnCol = new Color(0.20f, 0.46f, 0.60f, 1f);
                statusTag = "CLOSING TO 2000m COLLAR";
                btnLabel = "MATCH VELOCITY";
                _orbitalCollarPrimaryCmd = "space:helm_match";
            }
            if (holdFull)
                accentCol = new Color(0.98f, 0.56f, 0.22f, 1f);

            bool hullWrecked = _space != null && _space.IsHullWrecked;
            bool dockingActive = _space != null && _space.IsDockingActive;
            bool collarNeedsDv = string.Equals(_orbitalCollarPrimaryCmd, "space:helm_match", StringComparison.Ordinal);
            bool collarIsExtract = string.Equals(_orbitalCollarPrimaryCmd, "space:mine_laser", StringComparison.Ordinal) ||
                                   string.Equals(_orbitalCollarPrimaryCmd, "space:mine_drones", StringComparison.Ordinal);
            bool collarBlockedByLaserCycling = (isLaserActive && isMatched && string.IsNullOrEmpty(_orbitalCollarPrimaryCmd)) ||
                                               (laserBusyOtherRock && isMatched);
            bool hasCollarDv = _space == null || !_space.HasDeltaV || _space.DeltaVMps > 0;
            bool collarRockDepleted = false;
            if (_tradeState != null &&
                _tradeState.TryGetOrbitalRockAssay(activeRock, out var preAssay) &&
                preAssay != null)
            {
                if (preAssay.TotalReserveTonnes <= 0)
                {
                    collarRockDepleted = true;
                }
                else if (!string.IsNullOrEmpty(_selectedOrbitalMineFamily) &&
                         preAssay.Reserves != null && preAssay.Reserves.Count > 0)
                {
                    string selFam = _selectedOrbitalMineFamily.Trim().ToLowerInvariant();
                    string selGood = selFam == "metals" || selFam == "metal_ore" ? "metal_ore"
                        : selFam == "volatiles" || selFam == "ice_ore" ? "ice_ore"
                        : selFam == "carbon_feedstock" || selFam == "carbon" || selFam == "carbon_ore" ? "carbon_ore"
                        : selFam == "strategic_elements" || selFam == "strategic" || selFam == "strategic_ore" ? "strategic_ore"
                        : string.Empty;
                    if (!string.IsNullOrEmpty(selGood))
                    {
                        bool foundFamOre = false;
                        for (int ri = 0; ri < preAssay.Reserves.Count; ri++)
                        {
                            if (string.Equals(preAssay.Reserves[ri].GoodId, selGood, StringComparison.OrdinalIgnoreCase) &&
                                preAssay.Reserves[ri].Tonnes > 0)
                            {
                                foundFamOre = true;
                                break;
                            }
                        }
                        if (!foundFamOre) collarRockDepleted = true;
                    }
                }
            }
            IsActiveRockDepleted = collarRockDepleted;
            bool collarBlockedByFullHold = holdFull && (collarIsExtract || collarBlockedByLaserCycling);
            bool collarBlockedByDepleted = collarRockDepleted && (collarIsExtract || collarBlockedByLaserCycling);
            if (hullWrecked)
            {
                btnLabel = "HULL WRECKED";
                btnCol = new Color(0.26f, 0.14f, 0.14f, 0.88f);
            }
            else if (dockingActive)
            {
                btnLabel = collarNeedsDv ? "DOCKING — MATCH" : "DOCKING — LASER";
                btnCol = new Color(0.22f, 0.24f, 0.28f, 0.85f);
            }
            else if (collarBlockedByDepleted)
            {
                btnLabel = "ROCK DEPLETED";
                btnCol = new Color(0.54f, 0.18f, 0.16f, 0.92f);
            }
            else if (collarBlockedByFullHold)
            {
                btnLabel = "HOLD FULL — RETURN";
                btnCol = new Color(0.58f, 0.30f, 0.12f, 0.92f);
            }
            else if (collarBlockedByLaserCycling)
            {
                if (laserBusyOtherRock) btnLabel = $"LASER BUSY (ROCK {activeLaserRock})";
                btnCol = new Color(0.16f, 0.34f, 0.30f, 0.88f);
            }
            else if (collarNeedsDv && !hasCollarDv)
            {
                btnLabel = "0 dV — MATCH";
                btnCol = new Color(0.22f, 0.24f, 0.28f, 0.85f);
            }

            bool showCollarDrones = isMatched;
            string spectralTxt = string.Empty;
            string upsideOrAlertTxt = string.Empty;
            string targetFamilyTxt = string.Empty;
            OrbitalMineFamilyOptionsSnapshot = string.Empty;
            _orbitalCollarBestFamilyToken = string.Empty;
            TacSimTradeAndShipState.SpectralOreFamilyOption selectedFamOpt = default;
            bool hasSelectedFamOpt = false;
            TacSimTradeAndShipState.SpectralOreFamilyOption topFamOpt = default;
            bool hasMultiFamilyRock = false;

            if (_space != null && _space.TryGetOrbitalRockBlip(activeRock, out var activeRkBlip) &&
                !string.IsNullOrEmpty(activeRkBlip.SpectralClass))
            {
                if (_tradeState != null && _tradeState.TryResolveSpectralOreMarket(activeRkBlip.SpectralClass, out var specVal))
                {
                    spectralTxt = $" [{specVal.SpectralCode}: {specVal.CompositionSummary} · {specVal.TopOreLabel} {specVal.BestBidMinor / 100}cr/t @ {specVal.BestPortLabel}]";
                    if (!holdFull && freeT > 0 && specVal.BestBidMinor > 0)
                    {
                        long estUpsideCr = (long)Math.Round((Math.Min(freeT, specVal.WantedQty) * (double)specVal.BestBidMinor) / 100.0);
                        upsideOrAlertTxt = $" · Free Hold Upside: ~{estUpsideCr:0}cr";
                    }
                }
                else
                {
                    spectralTxt = $" [{activeRkBlip.SpectralClass}]";
                }
                if (_tradeState != null)
                {
                    var famOpts = _tradeState.GetSpectralOreFamilyOptions(activeRkBlip.SpectralClass);
                    if (famOpts.Count > 0)
                    {
                        var fSb = new StringBuilder(96);
                        for (int fi = 0; fi < famOpts.Count; fi++)
                        {
                            var fo = famOpts[fi];
                            if (fi > 0) fSb.Append(" | ");
                            fSb.Append($"{fo.OreLabel} ({fo.BidLabel})");
                            if (fo.IsTopValue)
                            {
                                fSb.Append(" [BEST]");
                                topFamOpt = fo;
                                _orbitalCollarBestFamilyToken = fo.FamilyToken;
                            }
                            if (!string.IsNullOrEmpty(_selectedOrbitalMineFamily) &&
                                string.Equals(fo.FamilyToken, _selectedOrbitalMineFamily, StringComparison.OrdinalIgnoreCase))
                            {
                                selectedFamOpt = fo;
                                hasSelectedFamOpt = true;
                            }
                        }
                        OrbitalMineFamilyOptionsSnapshot = fSb.ToString();
                        hasMultiFamilyRock = famOpts.Count >= 2;
                    }
                }
            }
            if (!hasSelectedFamOpt && !string.IsNullOrEmpty(_selectedOrbitalMineFamily))
            {
                _selectedOrbitalMineFamily = string.Empty;
            }

            if (hasSelectedFamOpt && isMatched)
            {
                if (!isLaserActive)
                {
                    _orbitalCollarPrimaryCmd = $"space:mine_laser:{selectedFamOpt.FamilyToken}";
                    // Review B-207: Preserve `"LASER BUSY (ROCK X)"` label while the single mining laser is cycling on another rock.
                    if (!hullWrecked && !dockingActive && !holdFull && !collarRockDepleted && !collarBlockedByLaserCycling)
                        btnLabel = $"EXTRACT {selectedFamOpt.OreLabel.ToUpperInvariant()}";
                }
                else if (!string.IsNullOrEmpty(_orbitalCollarPrimaryCmd))
                {
                    int selDroneQty = ResolveClampedCollectorDroneCount();
                    _orbitalCollarPrimaryCmd = $"space:mine_drones:{selDroneQty}:{selectedFamOpt.FamilyToken}";
                }
                targetFamilyTxt = $" · Target: {selectedFamOpt.OreLabel} ({selectedFamOpt.BidLabel})";
            }

            bool showCollarTargetBest = isMatched && hasMultiFamilyRock && !string.IsNullOrEmpty(_orbitalCollarBestFamilyToken);
            bool showCollarFullDrones = isMatched;
            float textRightInset = showCollarTargetBest
                ? -488f
                : (showCollarDrones ? -356f : -188f);

            if (holdFull && (isMatched || isLaserActive))
            {
                upsideOrAlertTxt = " · [HOLD FULL — RETURN TO PORT]";
            }
            string assayTxt = string.Empty;
            string bloomHeatTxt = string.Empty;
            string assayRiskOrDepletedTxt = string.Empty;
            string effectiveZone = _tradeState != null && !string.IsNullOrEmpty(_tradeState.OrbitalAssayZone)
                ? _tradeState.OrbitalAssayZone
                : (_space != null ? _space.AuthoritativeMiningZone : string.Empty);
            bool hasAssayForRock = false;
            if (_tradeState != null)
            {
                OrbitalAssaySummarySnapshot = _tradeState.FormatOrbitalAssaySummary();
                if (_tradeState.TryGetOrbitalRockAssay(activeRock, out var rockAssay))
                {
                    hasAssayForRock = true;
                    string compactAssay = _tradeState.FormatOrbitalRockAssayCompact(rockAssay);
                    if (!string.IsNullOrEmpty(compactAssay))
                        assayTxt = $" · Assay: {compactAssay}";
                    if (rockAssay.TotalReserveTonnes <= 0)
                        assayRiskOrDepletedTxt = " · [ROCK DEPLETED — SWITCH ROCK]";
                    else if (TacSimTradeAndShipState.IsOrbitalRockBloomRisk(effectiveZone, rockAssay.TenureKind))
                        assayRiskOrDepletedTxt = " · [+18 BLOOM HEAT RISK]";
                }
            }
            if (!hasAssayForRock && _space != null && _space.TryGetOrbitalRockBlip(activeRock, out var liveRkBlip) &&
                !string.IsNullOrEmpty(liveRkBlip.TenureKind))
            {
                var blipTenureKind = TacSimTradeAndShipState.RockTenureKind(liveRkBlip.TenureKind);
                string tLbl = FormatLiveRockTenureLabel(blipTenureKind, liveRkBlip.TenureHolder, liveRkBlip.Contestable);
                if (!string.IsNullOrEmpty(tLbl))
                    assayTxt = $" · Tenure: {tLbl}";
                if (TacSimTradeAndShipState.IsOrbitalRockBloomRisk(effectiveZone, blipTenureKind))
                    assayRiskOrDepletedTxt = " · [+18 BLOOM HEAT RISK]";
            }
            int liveBloomHeat = _space != null ? _space.AuthoritativeFrontierBloomHeat : 0;
            int bloomPermille = _space != null ? _space.MiningBloomPermille : -1;
            if (bloomPermille > 0)
                bloomHeatTxt = $" · Mining Bloom: {Mathf.RoundToInt(bloomPermille / 10f)}%";
            else if (bloomPermille < 0 && liveBloomHeat > 0)
                bloomHeatTxt = $" · Bloom Heat: {liveBloomHeat}";
            string cycleForecastTxt = string.Empty;
            if (isMatched && !holdFull && !collarRockDepleted && freeT > 0)
            {
                int cyclesToFill = (int)Math.Ceiling(freeT / 4.0);
                cycleForecastTxt = $" · ~{cyclesToFill} laser cycles (~{cyclesToFill}m IC to fill)";
            }
            RefreshOrbitalLicenseReadiness(out string licenseCollarTxt);
            ApplySpaceTenureButtonGuards(activeRock);
            if (_orbitalCollarText != null)
            {
                SetRect(_orbitalCollarText.rectTransform, new Vector2(0f, 0.34f), new Vector2(1f, 1f), new Vector2(10f, 0f), new Vector2(textRightInset, -2f));
                _orbitalCollarText.text = $"COLLAR: ROCK {activeRock}{spectralTxt} · {rangeTxt}{speedTxt}{etaTxt} · {statusTag}{laserTelemetryTxt}{dronesTxt}{droneWingTxt}{standoffTxt}{holdTxt}{cycleForecastTxt}{targetFamilyTxt}{assayTxt}{assayRiskOrDepletedTxt}{bloomHeatTxt}{licenseCollarTxt}{upsideOrAlertTxt}";
            }
            if (_orbitalCollarTrackRt != null)
            {
                SetRect(_orbitalCollarTrackRt, new Vector2(0f, 0.10f), new Vector2(1f, 0.30f), new Vector2(10f, 0f), new Vector2(textRightInset, 0f));
            }
            if (_orbitalCollarDronesBtn != null)
            {
                _orbitalCollarDronesBtn.gameObject.SetActive(showCollarDrones);
                if (_orbitalCollarDronesBtnLbl != null)
                {
                    int selDroneQty = ResolveClampedCollectorDroneCount();
                    if (prospectorRequired)
                        _orbitalCollarDronesBtnLbl.text = "DRAY-P REQ";
                    else if (selDroneQty > 1)
                        _orbitalCollarDronesBtnLbl.text = $"DRONES x{selDroneQty}";
                    else
                        _orbitalCollarDronesBtnLbl.text = activeDrones > 0 ? $"DRONES ({activeDrones}/{effectiveMaxDrones})" : "DRONES";
                }
            }
            if (_orbitalCollarFullDronesBtn != null)
            {
                _orbitalCollarFullDronesBtn.gameObject.SetActive(showCollarFullDrones);
                if (_orbitalCollarFullDronesBtnLbl != null)
                {
                    if (prospectorRequired)
                        _orbitalCollarFullDronesBtnLbl.text = "DRAY-P REQ";
                    else if (dronesTooClose)
                        _orbitalCollarFullDronesBtnLbl.text = "STAND OFF <250m";
                    else if (droneBayFull)
                        _orbitalCollarFullDronesBtnLbl.text = $"BAY FULL ({activeDrones}/{effectiveMaxDrones})";
                    else if (activeDrones > 0)
                        _orbitalCollarFullDronesBtnLbl.text = $"{freeDroneSlots}x REMAINING";
                    else
                        _orbitalCollarFullDronesBtnLbl.text = $"{effectiveMaxDrones}x DRONES";
                }
            }
            if (_orbitalCollarStandoffResetBtn != null)
            {
                bool showStandoffReset = dronesTooClose;
                _orbitalCollarStandoffResetBtn.gameObject.SetActive(showStandoffReset);
                if (_orbitalCollarStandoffResetBtnLbl != null && showStandoffReset)
                {
                    _orbitalCollarStandoffResetBtnLbl.text = stationHeldByDrones
                        ? "DRONES OUT"
                        : (!hasCollarDv ? "0 dV" : "RESET 600m");
                }
            }
            if (_orbitalCollarTargetBestBtn != null)
            {
                _orbitalCollarTargetBestBtn.gameObject.SetActive(showCollarTargetBest);
                bool isBestSelected = showCollarTargetBest &&
                    string.Equals(_selectedOrbitalMineFamily, _orbitalCollarBestFamilyToken, StringComparison.OrdinalIgnoreCase);
                if (_orbitalCollarTargetBestBtnLbl != null && showCollarTargetBest)
                {
                    _orbitalCollarTargetBestBtnLbl.text = isBestSelected
                        ? $"TARGET: {topFamOpt.OreLabel.ToUpperInvariant()} ★"
                        : $"TARGET {topFamOpt.OreLabel.ToUpperInvariant()}";
                }
                if (_orbitalCollarTargetBestBtnImg != null)
                {
                    _orbitalCollarTargetBestBtnImg.color = isBestSelected
                        ? new Color(0.14f, 0.56f, 0.36f)
                        : new Color(0.58f, 0.44f, 0.10f);
                }
            }
            // Highlight the next step in the Zero-G Mining Row pipeline
            if (_spaceMatchVelBtn != null)
            {
                var img = _spaceMatchVelBtn.GetComponent<Image>();
                if (img != null) img.color = (!isMatched && OrbitalCollarInEnvelope) ? new Color(0.64f, 0.48f, 0.12f) : new Color(0.18f, 0.46f, 0.56f);
            }
            if (_spaceMiningLaserBtn != null)
            {
                var img = _spaceMiningLaserBtn.GetComponent<Image>();
                if (img != null) img.color = (isMatched && !isLaserActive) ? new Color(0.16f, 0.66f, 0.42f) : new Color(0.12f, 0.50f, 0.44f);
            }
            if (_spaceDroneSortieBtn != null)
            {
                var img = _spaceDroneSortieBtn.GetComponent<Image>();
                if (img != null) img.color = (isMatched && isLaserActive && activeDrones == 0) ? new Color(0.68f, 0.50f, 0.12f) : new Color(0.46f, 0.36f, 0.12f);
            }
            if (_orbitalCollarAccentImg != null)
                _orbitalCollarAccentImg.color = accentCol;
            if (_orbitalCollarFillImg != null)
            {
                _orbitalCollarFillImg.color = accentCol;
                _orbitalCollarFillImg.rectTransform.anchorMax = new Vector2(fillFrac, 1f);
            }
            if (_orbitalCollarPrimaryBtnLbl != null)
                _orbitalCollarPrimaryBtnLbl.text = btnLabel;
            if (_orbitalCollarPrimaryBtnImg != null)
                _orbitalCollarPrimaryBtnImg.color = btnCol;

            if (_orbitalCollarBarRt != null)
            {
                const float yMin = 4f;
                _orbitalCollarBarRt.offsetMin = new Vector2(0f, yMin);
                _orbitalCollarBarRt.offsetMax = new Vector2(0f, yMin + 32f);
            }
            _orbitalCollarBar.SetActive(true);
            RefreshSpaceMiningButtons();
        }

        private static string FormatLiveRockTenureLabel(
            TacSimTradeAndShipState.OrbitalRockTenureKind kind,
            string holder,
            bool contestable)
        {
            string baseLbl = TacSimTradeAndShipState.RockTenureLabel(kind, holder);
            return contestable && baseLbl.Length > 0 ? $"{baseLbl} [Contestable]" : baseLbl;
        }

        private bool _rockMayBeStaked = true;
        private bool _rockMayBeContested = true;

        private void ApplySpaceTenureButtonGuards(string rockId)
        {
            TacSimTradeAndShipState.OrbitalRockAssayRecord assay = null;
            if (_tradeState != null && !string.IsNullOrEmpty(rockId))
                _tradeState.TryGetOrbitalRockAssay(rockId, out assay);

            var kind = assay != null ? assay.TenureKind : TacSimTradeAndShipState.OrbitalRockTenureKind.Unknown;
            bool hasLiveBlip = false;
            bool liveContestable = false;
            if (kind == TacSimTradeAndShipState.OrbitalRockTenureKind.Unknown &&
                _space != null &&
                !string.IsNullOrEmpty(rockId) &&
                _space.TryGetOrbitalRockBlip(rockId, out var rkBlip) &&
                !string.IsNullOrEmpty(rkBlip.TenureKind))
            {
                hasLiveBlip = true;
                kind = TacSimTradeAndShipState.RockTenureKind(rkBlip.TenureKind);
                liveContestable = rkBlip.Contestable;
            }
            _rockMayBeStaked = kind == TacSimTradeAndShipState.OrbitalRockTenureKind.Unknown ||
                               kind == TacSimTradeAndShipState.OrbitalRockTenureKind.Open;
            _rockMayBeContested = kind == TacSimTradeAndShipState.OrbitalRockTenureKind.Unknown ||
                                  (kind == TacSimTradeAndShipState.OrbitalRockTenureKind.Held && (!hasLiveBlip || liveContestable));
            bool stakeAllowed = _rockMayBeStaked && SpaceOrder("+mine/stake").Interactable;
            bool contestAllowed = _rockMayBeContested && SpaceOrder("+mine/contest").Interactable;

            if (_spaceStakeClaimBtn != null)
            {
                var img = _spaceStakeClaimBtn.GetComponent<Image>();
                if (img != null)
                {
                    img.color = (stakeAllowed && kind == TacSimTradeAndShipState.OrbitalRockTenureKind.Open)
                        ? new Color(0.16f, 0.56f, 0.34f)
                        : (stakeAllowed ? new Color(0.24f, 0.42f, 0.26f) : new Color(0.20f, 0.22f, 0.24f));
                }
            }
            if (_spaceContestClaimBtn != null)
            {
                var img = _spaceContestClaimBtn.GetComponent<Image>();
                if (img != null)
                {
                    img.color = (contestAllowed && kind == TacSimTradeAndShipState.OrbitalRockTenureKind.Held)
                        ? new Color(0.62f, 0.34f, 0.14f)
                        : (contestAllowed ? new Color(0.46f, 0.26f, 0.16f) : new Color(0.20f, 0.22f, 0.24f));
                }
            }
        }

        // ---- SLICE 2: ORBITAL MINING, NAVAL TACTICAL BAR & DOC 49 FIRE-CONTROL CARD ----

        private void BuildSlice2OrbitalOpsBar(Transform parent)
        {
            // Anchored strictly right of CommsDrawer (`x = 452..-16`) and above HelmFlightDeckBar (`y = 96..144`).
            _orbitalOpsBar = CreatePanel(parent, "OrbitalMiningAndTacBar", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(452f, 148f), new Vector2(-16f, 228f), new Color(0.03f, 0.08f, 0.14f, 0.92f));
            _orbitalOpsBarBg = _orbitalOpsBar.GetComponent<Image>();
            _orbitalOpsBarRt = _orbitalOpsBar.GetComponent<RectTransform>();

            var rowMine = CreatePanel(_orbitalOpsBar.transform, "ZeroGMiningRow", new Vector2(0f, 0.5f), new Vector2(1f, 1f), new Vector2(8f, 2f), new Vector2(-8f, -4f), Color.clear);
            _zeroGMiningRow = rowMine;
            var mHlg = rowMine.AddComponent<HorizontalLayoutGroup>();
            mHlg.spacing = 5f; mHlg.childControlWidth = true; mHlg.childControlHeight = true; mHlg.childForceExpandWidth = true;

            _orbitalTargetLabel = CreateTxt(rowMine.transform, "ROCK: <b>NONE</b> | LOCK: <b>NONE</b>", 11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.55f, 0.95f, 0.85f));
            _orbitalTargetLabel.supportRichText = true;

            _spacePingRocksBtn = CreateBtn(rowMine.transform, "PING ROCKS", new Color(0.12f, 0.38f, 0.44f), () => OnCommandRequested?.Invoke("space:mine_ping"));
            _spaceMineStatusBtn = CreateBtn(rowMine.transform, "MINE STATUS", new Color(0.14f, 0.32f, 0.44f), () => OnCommandRequested?.Invoke("space:mine_status"));
            _spaceLicenseBtn = CreateBtn(rowMine.transform, "CHECK LICENSE", new Color(0.16f, 0.38f, 0.50f), () => HandleSpaceLicenseClick());
            _license = new TacSimActButton(_spaceLicenseBtn, _twice, () => _tradeState?.Charter.License ?? PortSectionView.Loading, command =>
            {
                OnCommandRequested?.Invoke(command);
                _tradeState?.Charter.AskLicense();
            });
            _spaceLicenseBtnLbl = _spaceLicenseBtn.GetComponentInChildren<Text>();
            _spaceLicenseBtn.gameObject.SetActive(false);
            _spaceRockABtn = CreateBtn(rowMine.transform, "ROCK A", new Color(0.16f, 0.34f, 0.30f), () => OnCommandRequested?.Invoke("space:rock:A"));
            _spaceRockBBtn = CreateBtn(rowMine.transform, "ROCK B", new Color(0.16f, 0.34f, 0.30f), () => OnCommandRequested?.Invoke("space:rock:B"));
            _spaceRockCBtn = CreateBtn(rowMine.transform, "ROCK C", new Color(0.16f, 0.34f, 0.30f), () => OnCommandRequested?.Invoke("space:rock:C"));
            _spaceNextRockBtn = CreateBtn(rowMine.transform, "NEXT ROCK", new Color(0.16f, 0.42f, 0.48f), () =>
            {
                if (!string.IsNullOrEmpty(_spaceNextRockId))
                    OnCommandRequested?.Invoke($"space:rock:{_spaceNextRockId}");
            });
            _spaceNextRockBtnLbl = _spaceNextRockBtn.GetComponentInChildren<Text>();
            _spaceTopOreRockBtn = CreateBtn(rowMine.transform, "TOP ORE", new Color(0.58f, 0.44f, 0.10f), () =>
            {
                if (_spaceTopOreRockBtn != null && _spaceTopOreRockBtn.interactable && !string.IsNullOrEmpty(_spaceTopOreRockId))
                    OnCommandRequested?.Invoke($"space:rock:{_spaceTopOreRockId}");
            });
            _spaceTopOreRockBtnImg = _spaceTopOreRockBtn.GetComponent<Image>();
            _spaceTopOreRockBtnLbl = _spaceTopOreRockBtn.GetComponentInChildren<Text>();
            _spaceTopOreRockBtn.gameObject.SetActive(false);
            _spaceBestAssayBtn = CreateBtn(rowMine.transform, "BEST ASSAY", new Color(0.16f, 0.50f, 0.44f), () =>
            {
                if (_spaceBestAssayBtn != null && _spaceBestAssayBtn.interactable && !string.IsNullOrEmpty(_spaceBestAssayRockId))
                    OnCommandRequested?.Invoke($"space:rock:{_spaceBestAssayRockId}");
            });
            _spaceBestAssayBtnImg = _spaceBestAssayBtn.GetComponent<Image>();
            _spaceBestAssayBtnLbl = _spaceBestAssayBtn.GetComponentInChildren<Text>();
            _spaceBestAssayBtn.gameObject.SetActive(false);
            _spaceMatchVelBtn = CreateBtn(rowMine.transform, "MATCH VEL", new Color(0.18f, 0.46f, 0.56f), () => OnCommandRequested?.Invoke("space:helm_match"));
            _spaceMiningLaserBtn = CreateBtn(rowMine.transform, "MINING LASER", new Color(0.12f, 0.50f, 0.44f), () => OnCommandRequested?.Invoke("space:mine_laser"));
            _spaceDroneSortieBtn = CreateBtn(rowMine.transform, "DRONE SORTIE", new Color(0.46f, 0.36f, 0.12f), () => OnCommandRequested?.Invoke("space:mine_drones"));
            _spaceStakeClaimBtn = CreateBtn(rowMine.transform, "STAKE CLAIM", new Color(0.24f, 0.42f, 0.26f), () => OnCommandRequested?.Invoke("space:mine_stake"));
            _spaceContestClaimBtn = CreateBtn(rowMine.transform, "CONTEST", new Color(0.46f, 0.26f, 0.16f), () =>
            {
                string rock = _space != null ? _space.SelectedRockId : null;
                string contest = string.IsNullOrEmpty(rock) ? "space:mine_contest" : TacSimSpaceCombatTactics.BuildMineContestCommand(rock);
                if (!_twice.Press(contest, _space != null ? _space.AuthoritativeMatchedRockId : string.Empty, _spaceContestClaimBtn, "CONTEST", "CONFIRM CONTEST"))
                    return;
                OnCommandRequested?.Invoke("space:mine_contest");
            });
            var collapseOpsBtn = CreateBtn(rowMine.transform, "▾ HIDE OPS", new Color(0.60f, 0.22f, 0.20f), () =>
            {
                SetOpsDrawerExpanded(false);
                OnCommandRequested?.Invoke("ui:sync_helm_bar");
            });
            var collapseOpsLe = collapseOpsBtn.gameObject.AddComponent<LayoutElement>();
            collapseOpsLe.flexibleWidth = 1.35f;

            var rowTac = CreatePanel(_orbitalOpsBar.transform, "NavalTacticalRow", new Vector2(0f, 0f), new Vector2(1f, 0.5f), new Vector2(8f, 4f), new Vector2(-8f, -2f), Color.clear);
            _navalTacticalRow = rowTac;
            var tHlg = rowTac.AddComponent<HorizontalLayoutGroup>();
            tHlg.spacing = 4f; tHlg.childControlWidth = true; tHlg.childControlHeight = true; tHlg.childForceExpandWidth = true;

            CreateStancePill(rowTac.transform, "Space Helm", new Color(0.18f, 0.42f, 0.72f, 0.96f), new Color(0.92f, 0.97f, 1f));
            _spaceScanSlotBtn = RegisterOverlayActionSlot(rowTac.transform, _spaceHelmSlotActions, _spaceHelmSlotLabels, 1, "SCAN", new Color(0.16f, 0.32f, 0.48f), () => OnCommandRequested?.Invoke("+tac/scan"));
            RegisterOverlayActionSlot(rowTac.transform, _spaceHelmSlotActions, _spaceHelmSlotLabels, 2, "TAC STATUS", new Color(0.22f, 0.30f, 0.44f), () => OnCommandRequested?.Invoke("+tac/status"));
            _spaceBeamSlotBtn = RegisterOverlayActionSlot(rowTac.transform, _spaceHelmSlotActions, _spaceHelmSlotLabels, 3, "FIRE BEAM", new Color(0.55f, 0.18f, 0.24f), () => OnCommandRequested?.Invoke("space:tac_beam"));
            _spaceBeamSlotLabel = _spaceBeamSlotBtn.GetComponentInChildren<Text>();
            _spaceRailgunSlotBtn = RegisterOverlayActionSlot(rowTac.transform, _spaceHelmSlotActions, _spaceHelmSlotLabels, 4, "RAILGUN", new Color(0.20f, 0.40f, 0.62f), () => OnCommandRequested?.Invoke("space:tac_railgun"));
            _spaceRailgunSlotLabel = _spaceRailgunSlotBtn.GetComponentInChildren<Text>();
            _spaceTorpedoSlotBtn = RegisterOverlayActionSlot(rowTac.transform, _spaceHelmSlotActions, _spaceHelmSlotLabels, 5, "TORPEDO", new Color(0.58f, 0.30f, 0.12f), () => OnCommandRequested?.Invoke("space:tac_torp"));
            _spaceTorpedoSlotLabel = _spaceTorpedoSlotBtn.GetComponentInChildren<Text>();
            _spaceLaserOffSlotBtn = RegisterOverlayActionSlot(rowTac.transform, _spaceHelmSlotActions, _spaceHelmSlotLabels, 6, "LASER OFFENSE", new Color(0.52f, 0.24f, 0.18f), () => OnCommandRequested?.Invoke("+tac/pdc offense"));
            _spaceLaserOffSlotBg = _spaceLaserOffSlotBtn.GetComponent<Image>();
            _spaceLaserOffSlotLabel = _spaceLaserOffSlotBtn.GetComponentInChildren<Text>();
            _spaceLaserDefSlotBtn = RegisterOverlayActionSlot(rowTac.transform, _spaceHelmSlotActions, _spaceHelmSlotLabels, 7, "LASER DEFENSE", new Color(0.18f, 0.38f, 0.50f), () => OnCommandRequested?.Invoke("+tac/pdc point"));
            _spaceLaserDefSlotBg = _spaceLaserDefSlotBtn.GetComponent<Image>();
            _spaceLaserDefSlotLabel = _spaceLaserDefSlotBtn.GetComponentInChildren<Text>();
            _spacePdcAutoSlotBtn = RegisterOverlayActionSlot(rowTac.transform, _spaceHelmSlotActions, _spaceHelmSlotLabels, 8, "PDC AUTO", new Color(0.22f, 0.34f, 0.42f), () => OnCommandRequested?.Invoke("+tac/pdc auto"));
            _spacePdcAutoSlotBg = _spacePdcAutoSlotBtn.GetComponent<Image>();
            _spacePdcAutoSlotLabel = _spacePdcAutoSlotBtn.GetComponentInChildren<Text>();
            _spaceRowTacSubmitPicketBtn = CreateBtn(rowTac.transform, "CUSTOMS SUBMIT", new Color(0.20f, 0.42f, 0.36f), () => OnCommandRequested?.Invoke("+helm/submit"));
            _spaceRowTacRunPicketBtn = CreateBtn(rowTac.transform, "RUN PICKET", new Color(0.56f, 0.24f, 0.16f), () =>
            {
                if (!_twice.Press("+helm/run", string.Empty, _spaceRowTacRunPicketBtn, "RUN PICKET", "CONFIRM RUN"))
                    return;
                OnCommandRequested?.Invoke("+helm/run");
            });

            // Wave D (P4): Orbital Mining Approach & Match Velocity Collar Reticle Strip
            _orbitalCollarBar = CreatePanel(
                _orbitalOpsBar.transform,
                "OrbitalCollarReticleBar",
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
                new Vector2(0f, 36f),
                new Vector2(0f, 68f),
                new Color(0.04f, 0.10f, 0.16f, 0.95f));
            _orbitalCollarBarRt = _orbitalCollarBar.GetComponent<RectTransform>();
            _orbitalCollarAccentImg = CreatePanel(
                _orbitalCollarBar.transform,
                "CollarAccent",
                new Vector2(0f, 0f),
                new Vector2(0f, 1f),
                Vector2.zero,
                new Vector2(3f, 0f),
                new Color(0.32f, 0.95f, 0.72f, 0.96f)).GetComponent<Image>();
            _orbitalCollarText = CreateTxt(
                _orbitalCollarBar.transform,
                "COLLAR: —",
                11,
                FontStyle.Bold,
                TextAnchor.UpperLeft,
                new Color(0.84f, 0.97f, 0.94f));
            _orbitalCollarText.supportRichText = false;
            SetRect(_orbitalCollarText.rectTransform, new Vector2(0f, 0.34f), new Vector2(1f, 1f), new Vector2(10f, 0f), new Vector2(-188f, -2f));

            var collarTrack = CreatePanel(
                _orbitalCollarBar.transform,
                "CollarEnvelopeTrack",
                new Vector2(0f, 0.10f),
                new Vector2(1f, 0.30f),
                new Vector2(10f, 0f),
                new Vector2(-188f, 0f),
                new Color(0.08f, 0.14f, 0.20f, 0.95f));
            _orbitalCollarTrackRt = collarTrack.GetComponent<RectTransform>();
            var collarFillGo = new GameObject("CollarEnvelopeFill", typeof(RectTransform), typeof(Image));
            collarFillGo.transform.SetParent(collarTrack.transform, false);
            _orbitalCollarFillImg = collarFillGo.GetComponent<Image>();
            TacSimUiTheme.ApplyBarFillChrome(_orbitalCollarFillImg, new Color(0.32f, 0.95f, 0.72f, 0.96f));
            SetRect(_orbitalCollarFillImg.rectTransform, Vector2.zero, new Vector2(0f, 1f), Vector2.zero, Vector2.zero);

            _orbitalCollarTargetBestBtn = CreateBtn(
                _orbitalCollarBar.transform,
                "TARGET ORE",
                new Color(0.58f, 0.44f, 0.10f),
                () => TriggerOrbitalCollarTargetBestForTests());
            _orbitalCollarTargetBestBtnImg = _orbitalCollarTargetBestBtn.GetComponent<Image>();
            _orbitalCollarTargetBestBtnLbl = _orbitalCollarTargetBestBtn.GetComponentInChildren<Text>();
            if (_orbitalCollarTargetBestBtnLbl != null) _orbitalCollarTargetBestBtnLbl.fontSize = 9;
            SetRect(_orbitalCollarTargetBestBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-482f, 3f), new Vector2(-356f, -3f));
            _orbitalCollarTargetBestBtn.gameObject.SetActive(false);

            _orbitalCollarFullDronesBtn = CreateBtn(
                _orbitalCollarBar.transform,
                "4x DRONES",
                new Color(0.52f, 0.38f, 0.10f),
                () => TriggerOrbitalCollarFullDronesForTests());
            _orbitalCollarFullDronesBtnLbl = _orbitalCollarFullDronesBtn.GetComponentInChildren<Text>();
            if (_orbitalCollarFullDronesBtnLbl != null) _orbitalCollarFullDronesBtnLbl.fontSize = 10;
            SetRect(_orbitalCollarFullDronesBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-350f, 3f), new Vector2(-276f, -3f));
            _orbitalCollarFullDronesBtn.gameObject.SetActive(false);

            _orbitalCollarStandoffResetBtn = CreateBtn(
                _orbitalCollarBar.transform,
                "RESET 600m",
                new Color(0.16f, 0.44f, 0.58f),
                () => TriggerOrbitalStandoffResetForTests());
            _orbitalCollarStandoffResetBtnLbl = _orbitalCollarStandoffResetBtn.GetComponentInChildren<Text>();
            if (_orbitalCollarStandoffResetBtnLbl != null) _orbitalCollarStandoffResetBtnLbl.fontSize = 9;
            SetRect(_orbitalCollarStandoffResetBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-572f, 3f), new Vector2(-486f, -3f));
            _orbitalCollarStandoffResetBtn.gameObject.SetActive(false);

            _orbitalCollarDronesBtn = CreateBtn(
                _orbitalCollarBar.transform,
                "DRONES",
                new Color(0.46f, 0.36f, 0.12f),
                () => TriggerOrbitalCollarDronesForTests());
            _orbitalCollarDronesBtnLbl = _orbitalCollarDronesBtn.GetComponentInChildren<Text>();
            if (_orbitalCollarDronesBtnLbl != null) _orbitalCollarDronesBtnLbl.fontSize = 10;
            SetRect(_orbitalCollarDronesBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-270f, 3f), new Vector2(-186f, -3f));
            _orbitalCollarDronesBtn.gameObject.SetActive(false);

            _orbitalCollarPrimaryBtn = CreateBtn(
                _orbitalCollarBar.transform,
                "MATCH VELOCITY",
                new Color(0.14f, 0.56f, 0.42f),
                () => TriggerOrbitalCollarPrimaryAction());
            _orbitalCollarPrimaryBtnImg = _orbitalCollarPrimaryBtn.GetComponent<Image>();
            _orbitalCollarPrimaryBtnLbl = _orbitalCollarPrimaryBtn.GetComponentInChildren<Text>();
            if (_orbitalCollarPrimaryBtnLbl != null) _orbitalCollarPrimaryBtnLbl.fontSize = 11;
            SetRect(_orbitalCollarPrimaryBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-180f, 3f), new Vector2(-6f, -3f));
            _orbitalCollarBar.SetActive(false);

            // Wave MF: Live Orbital Ore Hold Fill & Best Return-Port Banner (stacks cleanly above Collar & Quest Strip)
            _orbitalOreReturnBar = CreatePanel(
                _orbitalOpsBar.transform,
                "OrbitalOreReturnBar",
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
                new Vector2(0f, 72f),
                new Vector2(0f, 102f),
                new Color(0.04f, 0.11f, 0.18f, 0.95f));
            _orbitalOreReturnBarRt = _orbitalOreReturnBar.GetComponent<RectTransform>();
            _orbitalOreReturnAccentImg = CreatePanel(
                _orbitalOreReturnBar.transform,
                "OreReturnAccent",
                new Vector2(0f, 0f),
                new Vector2(0f, 1f),
                Vector2.zero,
                new Vector2(3f, 0f),
                new Color(0.32f, 0.80f, 0.98f, 0.95f)).GetComponent<Image>();
            _orbitalOreReturnText = CreateTxt(
                _orbitalOreReturnBar.transform,
                string.Empty,
                11,
                FontStyle.Bold,
                TextAnchor.MiddleLeft,
                new Color(0.86f, 0.97f, 0.96f));
            _orbitalOreReturnText.supportRichText = false;
            SetRect(_orbitalOreReturnText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-230f, -2f));
            _orbitalOreReturnPlanBtn = CreateBtn(
                _orbitalOreReturnBar.transform,
                "PLAN RETURN",
                new Color(0.14f, 0.44f, 0.58f),
                () =>
                {
                    if (_orbitalOreReturnPlanBtn != null && _orbitalOreReturnPlanBtn.interactable && !string.IsNullOrEmpty(_orbitalOreReturnPlanCmd))
                        OnCommandRequested?.Invoke(_orbitalOreReturnPlanCmd);
                });
            _orbitalOreReturnPlanBtnImg = _orbitalOreReturnPlanBtn.GetComponent<Image>();
            _orbitalOreReturnPlanLbl = _orbitalOreReturnPlanBtn.GetComponentInChildren<Text>();
            if (_orbitalOreReturnPlanLbl != null) _orbitalOreReturnPlanLbl.fontSize = 10;
            SetRect(_orbitalOreReturnPlanBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-222f, 3f), new Vector2(-6f, -3f));
            _orbitalOreReturnBar.SetActive(false);

            _orbitalOpsBar.SetActive(false);
        }

        private void CycleSpaceTorpedoSalvo()
        {
            int maxRounds = int.MaxValue;
            if (_space != null)
            {
                var inv = TacSimSpaceCombatTactics.SummarizeTorpedoInventory(_space.FireMounts);
                if (inv.HasMagazineCount && inv.TotalRounds > 0)
                    maxRounds = inv.TotalRounds;
            }
            int idx = Array.IndexOf(SpaceTorpedoSalvoPresets, _spaceTorpedoSalvoCount);
            if (idx < 0) idx = 0;
            for (int step = 1; step <= SpaceTorpedoSalvoPresets.Length; step++)
            {
                int cand = SpaceTorpedoSalvoPresets[(idx + step) % SpaceTorpedoSalvoPresets.Length];
                if (cand <= maxRounds)
                {
                    _spaceTorpedoSalvoCount = cand;
                    break;
                }
            }
            RefreshSpaceFireCard();
        }

        private void BuildSpaceFireControlCard(Transform parent)
        {
            _spaceFireCard = CreatePanel(parent, "SpaceFireControlCard", new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-430f, -488f), new Vector2(-16f, -74f), new Color(0.03f, 0.07f, 0.13f, 0.92f));

            _spaceFireHeaderText = CreateTxt(_spaceFireCard.transform, "FIRE CONTROL — MOUNTS, SALVO & 5-BAND LOCK", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.58f, 0.90f, 1.0f));
            _spaceFireHeaderText.supportRichText = true;
            SetRect(_spaceFireHeaderText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -24f), new Vector2(-10f, -4f));

            // Incoming Torpedo Threat Emergency Strip (visible only when torpedoes are live in the bubble)
            _spaceTorpedoAlertBar = CreatePanel(_spaceFireCard.transform, "SpaceTorpedoAlertBar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -52f), new Vector2(-8f, -26f), new Color(0.54f, 0.10f, 0.12f, 0.95f));
            _spaceTorpedoAlertText = CreateTxt(_spaceTorpedoAlertBar.transform, "INCOMING TORPEDO ALERT", 9, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.92f, 0.80f));
            Shrinks(_spaceTorpedoAlertText, 7);
            SetRect(_spaceTorpedoAlertText.rectTransform, new Vector2(0f, 0f), new Vector2(0.46f, 1f), new Vector2(6f, 0f), new Vector2(-2f, 0f));
            var torpDefBtn = CreateBtn(_spaceTorpedoAlertBar.transform, "PDC DEF", new Color(0.16f, 0.44f, 0.58f), () => OnCommandRequested?.Invoke("+tac/pdc point"));
            _spaceTorpDefBtn = torpDefBtn;
            _spaceTorpDefBg = torpDefBtn.GetComponent<Image>();
            SetRect(torpDefBtn.GetComponent<RectTransform>(), new Vector2(0.46f, 0f), new Vector2(0.64f, 1f), new Vector2(2f, 2f), new Vector2(-2f, -2f));
            var torpDefLbl = torpDefBtn.GetComponentInChildren<Text>();
            if (torpDefLbl != null) torpDefLbl.fontSize = 8;
            var torpAutoBtn = CreateBtn(_spaceTorpedoAlertBar.transform, "PDC AUTO", new Color(0.20f, 0.36f, 0.48f), () => OnCommandRequested?.Invoke("+tac/pdc auto"));
            _spaceTorpAutoBtn = torpAutoBtn;
            _spaceTorpAutoBg = torpAutoBtn.GetComponent<Image>();
            SetRect(torpAutoBtn.GetComponent<RectTransform>(), new Vector2(0.64f, 0f), new Vector2(0.82f, 1f), new Vector2(2f, 2f), new Vector2(-2f, -2f));
            var torpAutoLbl = torpAutoBtn.GetComponentInChildren<Text>();
            if (torpAutoLbl != null) torpAutoLbl.fontSize = 8;
            var torpEvadeBtn = CreateBtn(_spaceTorpedoAlertBar.transform, "EVADE", new Color(0.46f, 0.30f, 0.12f), () => OnCommandRequested?.Invoke(SpaceManeuverBurn("port")));
            _spaceTorpEvadeBtn = torpEvadeBtn;
            SetRect(torpEvadeBtn.GetComponent<RectTransform>(), new Vector2(0.82f, 0f), new Vector2(1f, 1f), new Vector2(2f, 2f), new Vector2(-4f, -2f));
            var torpEvadeLbl = torpEvadeBtn.GetComponentInChildren<Text>();
            if (torpEvadeLbl != null) torpEvadeLbl.fontSize = 8;
            _spaceTorpedoAlertBar.SetActive(false);

            _spaceLockSummaryText = CreateTxt(_spaceFireCard.transform, "NO ACTIVE LOCK — Click 3D contact or press <b>SCAN</b>", 11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.92f, 0.96f, 1.0f));
            _spaceLockSummaryText.supportRichText = true;
            Shrinks(_spaceLockSummaryText, 8);
            SetRect(_spaceLockSummaryText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -76f), new Vector2(-10f, -54f));

            // 5-Band Aspect Strip + Salvo Selector + Lock/Hail Quick Actions
            var lockCtrlRow = CreatePanel(_spaceFireCard.transform, "SpaceLockControlsRow", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -104f), new Vector2(-8f, -78f), Color.clear);
            _spaceBandDiagramText = CreateTxt(lockCtrlRow.transform, "F L R A T", 10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.74f, 0.88f, 1f));
            _spaceBandDiagramText.supportRichText = true;
            Shrinks(_spaceBandDiagramText, 8);
            SetRect(_spaceBandDiagramText.rectTransform, new Vector2(0f, 0f), new Vector2(0.24f, 1f), new Vector2(2f, 0f), new Vector2(-2f, 0f));

            var lockBtnsArea = CreatePanel(lockCtrlRow.transform, "LockBtnsArea", new Vector2(0.24f, 0f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, Color.clear);
            var lbHlg = lockBtnsArea.AddComponent<HorizontalLayoutGroup>();
            lbHlg.spacing = 2f; lbHlg.childControlWidth = true; lbHlg.childControlHeight = true; lbHlg.childForceExpandWidth = true;

            _spaceSalvoToggleBtn = CreateBtn(lockBtnsArea.transform, "SALVO x1", new Color(0.48f, 0.28f, 0.14f), CycleSpaceTorpedoSalvo);
            _spaceSalvoToggleLabel = _spaceSalvoToggleBtn.GetComponentInChildren<Text>();
            if (_spaceSalvoToggleLabel != null) _spaceSalvoToggleLabel.fontSize = 9;

            _spaceAimNoseBtn = CreateBtn(lockBtnsArea.transform, "AIM NOSE", new Color(0.18f, 0.42f, 0.56f), () => TriggerSpaceAimNose());
            _spaceAimNoseLabel = _spaceAimNoseBtn.GetComponentInChildren<Text>();
            if (_spaceAimNoseLabel != null) _spaceAimNoseLabel.fontSize = 9;
            _spaceAimNoseBtn.interactable = false;

            _spaceAlphaStrikeBtn = CreateBtn(lockBtnsArea.transform, "ALPHA", new Color(0.58f, 0.16f, 0.18f), () => TriggerSpaceAlphaStrike());
            _spaceAlphaStrikeLabel = _spaceAlphaStrikeBtn.GetComponentInChildren<Text>();
            if (_spaceAlphaStrikeLabel != null) _spaceAlphaStrikeLabel.fontSize = 9;
            _spaceAlphaStrikeBtn.interactable = false;

            _spaceHailLockBtn = CreateBtn(lockBtnsArea.transform, "HAIL", new Color(0.16f, 0.38f, 0.48f), () =>
            {
                string lockId = _space?.ActiveLock?.ShipId ?? _space?.LockedContactId;
                string cmd = TacSimSpaceCombatTactics.BuildHailCommand(lockId);
                if (!string.IsNullOrEmpty(cmd)) OnCommandRequested?.Invoke(cmd);
            });
            var hailLbl = _spaceHailLockBtn.GetComponentInChildren<Text>();
            if (hailLbl != null) hailLbl.fontSize = 9;

            _spaceClearLockBtn = CreateBtn(lockBtnsArea.transform, "CLR LOCK", new Color(0.36f, 0.20f, 0.22f), () => OnCommandRequested?.Invoke("+tac/lock off"));
            var clrLbl = _spaceClearLockBtn.GetComponentInChildren<Text>();
            if (clrLbl != null) clrLbl.fontSize = 9;

            _spaceNextHostileBtn = CreateBtn(lockBtnsArea.transform, "NEXT FOE", new Color(0.42f, 0.22f, 0.18f), () => TriggerSpaceNextHostile());
            _spaceNextHostileLabel = _spaceNextHostileBtn.GetComponentInChildren<Text>();
            if (_spaceNextHostileLabel != null) _spaceNextHostileLabel.fontSize = 8;
            _spaceNextHostileBtn.interactable = false;

            _spaceAdvisoryBtn = CreateBtn(lockBtnsArea.transform, string.Empty, new Color(0.46f, 0.30f, 0.10f), () =>
            {
                if (!string.IsNullOrEmpty(_boundSpaceAdvisoryCmd))
                    OnCommandRequested?.Invoke(_boundSpaceAdvisoryCmd);
            });
            _spaceAdvisoryLabel = _spaceAdvisoryBtn.GetComponentInChildren<Text>();
            if (_spaceAdvisoryLabel != null) _spaceAdvisoryLabel.fontSize = 8;
            _spaceAdvisoryBtn.gameObject.SetActive(false);

            _spaceSlewLockBtn = CreateBtn(lockBtnsArea.transform, "SLEW LOCK", new Color(0.14f, 0.36f, 0.54f), () =>
            {
                if (!string.IsNullOrEmpty(_boundSpaceSlewLockCmd))
                    OnCommandRequested?.Invoke(_boundSpaceSlewLockCmd);
            });
            var slewLbl = _spaceSlewLockBtn.GetComponentInChildren<Text>();
            if (slewLbl != null) slewLbl.fontSize = 8;
            _spaceSlewLockBtn.gameObject.SetActive(false);

            // Wave AC: 5-Band Armor Roll, Tactical Combat Micro-Burns & Post-Combat Salvage Tow Strip
            var maneuverRow = CreatePanel(_spaceFireCard.transform, "SpaceManeuverAndSalvageRow", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -134f), new Vector2(-8f, -108f), Color.clear);
            _spaceManeuvers = maneuverRow.GetComponent<RectTransform>();
            var maneuverGrid = maneuverRow.AddComponent<GridLayoutGroup>();
            maneuverGrid.cellSize = new Vector2(47f, ManeuverHeight - 2f);
            maneuverGrid.spacing = new Vector2(3f, 2f);

            Button AddSpaceManeuverBtn(string label, Color col, Action onClick)
            {
                var b = CreateBtn(maneuverRow.transform, label, col, onClick);
                var lbl = b.GetComponentInChildren<Text>();
                lbl.fontSize = 8;
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(1f, 0f), new Vector2(-1f, 0f));
                return b;
            }

            var rollNeg90Btn = AddSpaceManeuverBtn("ROLL -90", new Color(0.14f, 0.28f, 0.42f), () => OnCommandRequested?.Invoke(TacSimSpaceCombatTactics.BuildRollManeuverCommand(-90)));
            _spaceAttitudeBtns.Add(rollNeg90Btn);
            _spaceRollNeg90Bg = rollNeg90Btn.GetComponent<Image>();
            var roll0Btn = AddSpaceManeuverBtn("LVL 0", new Color(0.16f, 0.26f, 0.36f), () => OnCommandRequested?.Invoke(TacSimSpaceCombatTactics.BuildRollManeuverCommand(0)));
            _spaceAttitudeBtns.Add(roll0Btn);
            _spaceRoll0Bg = roll0Btn.GetComponent<Image>();
            var rollPos90Btn = AddSpaceManeuverBtn("ROLL +90", new Color(0.14f, 0.28f, 0.42f), () => OnCommandRequested?.Invoke(TacSimSpaceCombatTactics.BuildRollManeuverCommand(90)));
            _spaceAttitudeBtns.Add(rollPos90Btn);
            _spaceRollPos90Bg = rollPos90Btn.GetComponent<Image>();
            var roll180Btn = AddSpaceManeuverBtn("INV 180", new Color(0.14f, 0.26f, 0.40f), () => ClickSpaceInvertRollForTests());
            _spaceAttitudeBtns.Add(roll180Btn);
            _spaceRoll180Bg = roll180Btn.GetComponent<Image>();
            _spaceAttitudeBtns.Add(AddSpaceManeuverBtn("YAW -15", new Color(0.16f, 0.32f, 0.46f), () =>
            {
                int yaw = _space != null ? Mathf.RoundToInt(_space.ShipYawDeg) - 15 : -15;
                int pitch = _space != null ? Mathf.RoundToInt(_space.ShipPitchDeg) : 0;
                OnCommandRequested?.Invoke(TacSimSpaceCombatTactics.BuildAttitudeSlewCommand(yaw, pitch));
            }));
            _spaceAttitudeBtns.Add(AddSpaceManeuverBtn("YAW +15", new Color(0.16f, 0.32f, 0.46f), () =>
            {
                int yaw = _space != null ? Mathf.RoundToInt(_space.ShipYawDeg) + 15 : 15;
                int pitch = _space != null ? Mathf.RoundToInt(_space.ShipPitchDeg) : 0;
                OnCommandRequested?.Invoke(TacSimSpaceCombatTactics.BuildAttitudeSlewCommand(yaw, pitch));
            }));
            _spaceAttitudeBtns.Add(AddSpaceManeuverBtn("PIT -10", new Color(0.16f, 0.30f, 0.44f), () => ClickSpacePitchDownForTests()));
            _spaceAttitudeBtns.Add(AddSpaceManeuverBtn("PIT +10", new Color(0.16f, 0.30f, 0.44f), () => ClickSpacePitchUpForTests()));
            _spaceCombatBurnBtns.Add(AddSpaceManeuverBtn("AHEAD 50%", new Color(0.42f, 0.28f, 0.14f), () => OnCommandRequested?.Invoke(SpaceManeuverBurn("ahead"))));
            _spaceCombatBurnBtns.Add(AddSpaceManeuverBtn("BRAKE 50%", new Color(0.42f, 0.24f, 0.16f), () => ClickSpaceBrakeBurnForTests()));
            _spaceAheadLabel = _spaceCombatBurnBtns[0].GetComponentInChildren<Text>();
            _spaceBrakeLabel = _spaceCombatBurnBtns[1].GetComponentInChildren<Text>();
            _spaceManeuverCutThrustBtn = AddSpaceManeuverBtn("CUT 0%", new Color(0.46f, 0.20f, 0.18f), () => ClickSpaceCutThrustForTests());
            _spaceManeuverCutThrustBg = _spaceManeuverCutThrustBtn.GetComponent<Image>();
            _spaceManeuverCutThrustLabel = _spaceManeuverCutThrustBtn.GetComponentInChildren<Text>();
            _spaceCombatBurnBtns.Add(AddSpaceManeuverBtn("EVADE", new Color(0.36f, 0.30f, 0.14f), () => OnCommandRequested?.Invoke(SpaceManeuverBurn("port"))));
            _spaceCombatBurnBtns.Add(AddSpaceManeuverBtn("EVD STB", new Color(0.36f, 0.28f, 0.14f), () => ClickSpaceEvadeStbdForTests()));
            _spaceCombatBurnBtns.Add(AddSpaceManeuverBtn("EVADE UP", new Color(0.34f, 0.28f, 0.18f), () => ClickSpaceEvadeUpForTests()));
            _spaceCombatBurnBtns.Add(AddSpaceManeuverBtn("EVADE DN", new Color(0.34f, 0.28f, 0.18f), () => ClickSpaceEvadeDownForTests()));
            var decoupleBtn = AddSpaceManeuverBtn("DECOUPLE", new Color(0.20f, 0.30f, 0.44f), () => ClickSpaceDecoupleForTests());
            _spaceDecoupleBtn = decoupleBtn;
            _spaceDecoupleBg = decoupleBtn.GetComponent<Image>();
            _spaceDecoupleLabel = decoupleBtn.GetComponentInChildren<Text>();
            _spaceAlignProBtn = AddSpaceManeuverBtn("ALIGN PRO", new Color(0.16f, 0.38f, 0.44f), () => ClickSpaceAlignProForTests());
            _spaceAlignProBg = _spaceAlignProBtn.GetComponent<Image>();
            _spaceFlipRetroBtn = AddSpaceManeuverBtn("FLIP RETRO", new Color(0.24f, 0.34f, 0.48f), () => ClickSpaceFlipRetroForTests());
            _spaceFlipRetroBg = _spaceFlipRetroBtn.GetComponent<Image>();
            _spaceDoctrineBattleBtn = AddSpaceManeuverBtn("BATTLE", new Color(0.50f, 0.18f, 0.18f), () => TriggerSpaceDoctrinePreset("combat_ready"));
            _spaceDoctrineBattleBg = _spaceDoctrineBattleBtn.GetComponent<Image>();
            _spaceDoctrineSilentBtn = AddSpaceManeuverBtn("SILENT", new Color(0.14f, 0.28f, 0.42f), () => TriggerSpaceDoctrinePreset("silent_running"));
            _spaceDoctrineSilentBg = _spaceDoctrineSilentBtn.GetComponent<Image>();
            _spaceLockFoeBtn = AddSpaceManeuverBtn("LOCK FOE", new Color(0.54f, 0.18f, 0.20f), () => ClickLockNearestHostileForTests());
            _spaceLockFoeBg = _spaceLockFoeBtn.GetComponent<Image>();
            _spaceLockHulkBtn = AddSpaceManeuverBtn("LOCK HULK", new Color(0.14f, 0.42f, 0.36f), () => ClickLockNearestDerelictForTests());
            _spaceLockHulkBg = _spaceLockHulkBtn.GetComponent<Image>();
            _spaceApproachBtn = AddSpaceManeuverBtn("APPROACH", new Color(0.16f, 0.38f, 0.46f), () => ClickSpaceApproachLockForTests());
            _spaceMatchBtn = AddSpaceManeuverBtn("MATCH TGT", new Color(0.18f, 0.36f, 0.48f), () => ClickSpaceMatchLockForTests());
            _spaceDockBtn = AddSpaceManeuverBtn("DOCK TGT", new Color(0.16f, 0.36f, 0.52f), () => ClickDockSalvageTargetForTests());
            _spaceDockBg = _spaceDockBtn.GetComponent<Image>();
            _spaceDockLabel = _spaceDockBtn.GetComponentInChildren<Text>();
            _spaceTowBtn = AddSpaceManeuverBtn("TOW", new Color(0.14f, 0.42f, 0.34f), () => ClickSpaceTowButtonForTests());
            _spaceTowBg = _spaceTowBtn.GetComponent<Image>();
            _spaceTowLabel = _spaceTowBtn.GetComponentInChildren<Text>();
            _spaceRelTowBtn = AddSpaceManeuverBtn("REL TOW", new Color(0.32f, 0.22f, 0.22f), () =>
            {
                if (!_twice.Press(TacSimSpaceCombatTactics.BuildSalvageTowCommand(null, true), _space != null ? _space.ActiveTowTargetId : string.Empty, _spaceRelTowBtn, "REL TOW", "CONFIRM REL"))
                    return;
                OnCommandRequested?.Invoke(TacSimSpaceCombatTactics.BuildSalvageTowCommand(null, true));
            });
            _spaceRelTowBg = _spaceRelTowBtn.GetComponent<Image>();
            _spaceRelTowBtn.interactable = false;
            _spaceSeatCycleBtn = AddSpaceManeuverBtn("SEAT", new Color(0.18f, 0.28f, 0.40f), () => ClickCycleBridgeSeatForTests());
            _spaceSeatCycleBg = _spaceSeatCycleBtn.GetComponent<Image>();
            _spaceSeatCycleLabel = _spaceSeatCycleBtn.GetComponentInChildren<Text>();
            _spaceSeatVacateBtn = AddSpaceManeuverBtn("VACATE", new Color(0.30f, 0.22f, 0.24f), () => ClickVacateBridgeSeatForTests());
            _spaceSeatVacateBtn.interactable = false;

            // Wave AM: Live Naval Ship Vitals Bar (Hull %, Radiator Heat %, Remaining Delta-V, PDC Mode)
            _spaceVitalsBar = CreatePanel(_spaceFireCard.transform, "SpaceVitalsBar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -158f), new Vector2(-8f, -138f), new Color(0.04f, 0.09f, 0.16f, 0.94f));
            var hullTrack = CreatePanel(_spaceVitalsBar.transform, "SpaceHullBarTrack", new Vector2(0f, 0f), new Vector2(0.49f, 0f), Vector2.zero, new Vector2(0f, 2f), new Color(0.03f, 0.06f, 0.10f, 0.9f));
            var hullFill = CreatePanel(hullTrack.transform, "SpaceHullBarFill", new Vector2(0f, 0f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, new Color(0.24f, 0.88f, 0.56f, 0.95f));
            _spaceHullBarFill = hullFill.GetComponent<Image>();
            _spaceHullBarFillRect = hullFill.GetComponent<RectTransform>();
            var heatTrack = CreatePanel(_spaceVitalsBar.transform, "SpaceHeatBarTrack", new Vector2(0.51f, 0f), new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, 2f), new Color(0.03f, 0.06f, 0.10f, 0.9f));
            var heatFill = CreatePanel(heatTrack.transform, "SpaceHeatBarFill", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, Vector2.zero, new Color(0.24f, 0.78f, 0.96f, 0.95f));
            _spaceHeatBarFill = heatFill.GetComponent<Image>();
            _spaceHeatBarFillRect = heatFill.GetComponent<RectTransform>();
            _spaceVitalsText = CreateTxt(_spaceVitalsBar.transform, string.Empty, 9, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.86f, 0.94f, 1f));
            Shrinks(_spaceVitalsText, 7);
            _spaceVitalsText.supportRichText = true;
            SetRect(_spaceVitalsText.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 2f), new Vector2(-180f, -1f));
            _spaceEmconToggleBtn = CreateBtn(_spaceVitalsBar.transform, "EMCON: STD", new Color(0.16f, 0.28f, 0.42f), () => HandleSpaceEmconToggleClick());
            SetRect(_spaceEmconToggleBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-176f, 2f), new Vector2(-84f, -1f));
            _spaceEmconToggleBg = _spaceEmconToggleBtn.GetComponent<Image>();
            _spaceEmconToggleLabel = _spaceEmconToggleBtn.GetComponentInChildren<Text>();
            if (_spaceEmconToggleLabel != null) _spaceEmconToggleLabel.fontSize = 8;
            _spaceEmconToggleBtn.gameObject.SetActive(false);
            _spacePdcToggleBtn = CreateBtn(_spaceVitalsBar.transform, "PDC AUTO", new Color(0.14f, 0.36f, 0.48f), () => HandleSpacePdcToggleClick());
            SetRect(_spacePdcToggleBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-80f, 2f), new Vector2(-3f, -1f));
            _spacePdcToggleBg = _spacePdcToggleBtn.GetComponent<Image>();
            _spacePdcToggleLabel = _spacePdcToggleBtn.GetComponentInChildren<Text>();
            if (_spacePdcToggleLabel != null) _spacePdcToggleLabel.fontSize = 8;
            _spacePdcToggleBtn.gameObject.SetActive(false);
            _spaceVitalsBar.SetActive(false);

            // Wave NZ: Space Engineering & Countermeasures Strip (+helm/repair, +helm/coolant, +tac/decoy)
            _spaceEngineeringBar = CreatePanel(_spaceFireCard.transform, "SpaceEngineeringBar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -182f), new Vector2(-8f, -162f), new Color(0.06f, 0.10f, 0.18f, 0.94f));
            _spaceEngineeringText = CreateTxt(_spaceEngineeringBar.transform, string.Empty, 8, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.84f, 0.92f, 1f));
            _spaceEngineeringText.supportRichText = true;
            SetRect(_spaceEngineeringText.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 1f), new Vector2(-248f, -1f));
            _spaceCritRepairBtn = CreateBtn(_spaceEngineeringBar.transform, "REPAIR", new Color(0.62f, 0.16f, 0.16f), () => TryTriggerSpaceCritRepair());
            SetRect(_spaceCritRepairBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-244f, 1f), new Vector2(-160f, -1f));
            _spaceCritRepairLabel = _spaceCritRepairBtn.GetComponentInChildren<Text>();
            if (_spaceCritRepairLabel != null) _spaceCritRepairLabel.fontSize = 8;
            _spaceCritRepairBtn.gameObject.SetActive(false);
            _spaceCoolantBtn = CreateBtn(_spaceEngineeringBar.transform, "COOLANT", new Color(0.16f, 0.36f, 0.50f), () => TryTriggerSpaceCoolant());
            SetRect(_spaceCoolantBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-156f, 1f), new Vector2(-80f, -1f));
            _spaceCoolantBg = _spaceCoolantBtn.GetComponent<Image>();
            _spaceCoolantLabel = _spaceCoolantBtn.GetComponentInChildren<Text>();
            if (_spaceCoolantLabel != null) _spaceCoolantLabel.fontSize = 8;
            _spaceDecoyBtn = CreateBtn(_spaceEngineeringBar.transform, "DECOY (0)", new Color(0.24f, 0.30f, 0.48f), () => TryTriggerSpaceDecoy());
            SetRect(_spaceDecoyBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-76f, 1f), new Vector2(-3f, -1f));
            _spaceDecoyBg = _spaceDecoyBtn.GetComponent<Image>();
            _spaceDecoyLabel = _spaceDecoyBtn.GetComponentInChildren<Text>();
            if (_spaceDecoyLabel != null) _spaceDecoyLabel.fontSize = 8;
            _spaceEngineeringBar.SetActive(false);

            var mountsArea = CreatePanel(_spaceFireCard.transform, "SpaceMountsArea", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(8f, 54f), new Vector2(-8f, -162f), Color.clear);
            _spaceMountsAreaRect = mountsArea.GetComponent<RectTransform>();
            var vlg = mountsArea.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 3f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            for (int i = 0; i < MaxPooledSpaceMountRows; i++)
            {
                int capturedIdx = i;
                var rowGo = CreatePanel(mountsArea.transform, $"MountRow_{i}", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.08f, 0.15f, 0.22f, 0.90f));
                var rowHeight = rowGo.AddComponent<LayoutElement>();
                rowHeight.preferredHeight = 25f;
                rowHeight.minHeight = 15f;

                var row = new PooledSpaceMountRow
                {
                    Root = rowGo,
                    Background = rowGo.GetComponent<Image>()
                };

                var primaryBtn = CreateBtn(rowGo.transform, string.Empty, Color.clear, () =>
                {
                    if (!string.IsNullOrEmpty(row.BoundPrimaryCmd))
                        OnCommandRequested?.Invoke(row.BoundPrimaryCmd);
                });
                SetRect(primaryBtn.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0.76f, 1f), Vector2.zero, Vector2.zero);
                var lbl = primaryBtn.GetComponentInChildren<Text>();
                if (lbl != null)
                {
                    lbl.fontSize = 10;
                    TacSimFonts.Dress(lbl, FontStyle.Normal);
                    lbl.alignment = TextAnchor.MiddleLeft;
                    lbl.supportRichText = true;
                    SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 1f), new Vector2(-4f, -1f));
                }
                row.PrimaryButton = primaryBtn;
                row.Label = lbl;

                var modeBtn = CreateBtn(rowGo.transform, "TO DEF", new Color(0.14f, 0.34f, 0.48f), () =>
                {
                    if (!string.IsNullOrEmpty(row.BoundModeCmd))
                        OnCommandRequested?.Invoke(row.BoundModeCmd);
                });
                SetRect(modeBtn.GetComponent<RectTransform>(), new Vector2(0.77f, 0f), new Vector2(1f, 1f), new Vector2(2f, 2f), new Vector2(-4f, -2f));
                var modeLbl = modeBtn.GetComponentInChildren<Text>();
                if (modeLbl != null) modeLbl.fontSize = 9;
                modeBtn.gameObject.SetActive(false);
                row.ModeToggleButton = modeBtn;
                row.ModeToggleLabel = modeLbl;

                var magTrack = CreatePanel(rowGo.transform, "MagBarTrack", new Vector2(0f, 0f), new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, 3f), new Color(0.03f, 0.06f, 0.10f, 0.90f));
                var magFill = CreatePanel(magTrack.transform, "MagBarFill", new Vector2(0f, 0f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, new Color(0.22f, 0.74f, 0.96f, 0.95f));
                magTrack.SetActive(false);
                row.MagBarTrack = magTrack;
                row.MagBarFill = magFill.GetComponent<Image>();
                row.MagBarFillRect = magFill.GetComponent<RectTransform>();

                var cdTrack = CreatePanel(rowGo.transform, "CooldownTrack", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -2f), Vector2.zero, new Color(0.03f, 0.06f, 0.10f, 0.85f));
                var cdFill = CreatePanel(cdTrack.transform, "CooldownFill", new Vector2(0f, 0f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, new Color(0.98f, 0.75f, 0.16f, 0.95f));
                cdTrack.SetActive(false);
                row.CooldownTrack = cdTrack;
                row.CooldownFill = cdFill.GetComponent<Image>();
                row.CooldownFillRect = cdFill.GetComponent<RectTransform>();

                rowGo.SetActive(false);
                _spaceMountRowPool.Add(row);
            }

            var logPanel = CreatePanel(_spaceFireCard.transform, "SpaceCombatLogPanel", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(8f, 6f), new Vector2(-8f, 50f), new Color(0.02f, 0.05f, 0.09f, 0.94f));
            _spaceCombatLogText = CreateTxt(logPanel.transform, "<color=#667E94>ENGAGEMENT LOG: STANDBY</color>", 9, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.84f, 0.92f, 0.98f));
            _spaceCombatLogText.supportRichText = true;
            SetRect(_spaceCombatLogText.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 2f), new Vector2(-208f, -2f));
            var logFilterRow = CreatePanel(logPanel.transform, "SpaceLogFilterRow", new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-204f, -10f), new Vector2(-68f, 10f), Color.clear);
            var lfHlg = logFilterRow.AddComponent<HorizontalLayoutGroup>();
            lfHlg.spacing = 2f; lfHlg.childControlWidth = true; lfHlg.childControlHeight = true; lfHlg.childForceExpandWidth = true;
            string[] spaceFilterKeys = { "all", "weapons", "pdc", "alerts" };
            string[] spaceFilterLabels = { "ALL", "WPN", "PDC", "ALRT" };
            for (int f = 0; f < 4; f++)
            {
                string capturedKey = spaceFilterKeys[f];
                var fb = CreateBtn(logFilterRow.transform, spaceFilterLabels[f], new Color(0.11f, 0.19f, 0.28f), () => SetSpaceCombatLogFilter(capturedKey));
                var fl = fb.GetComponentInChildren<Text>();
                if (fl != null) fl.fontSize = 7;
                _spaceLogFilterBtns[f] = fb;
                _spaceLogFilterBgs[f] = fb.GetComponent<Image>();
                _spaceLogFilterLabels[f] = fl;
            }
            RefreshSpaceLogFilterVisuals();
            _spaceCopyLogBtn = CreateBtn(logPanel.transform, "COPY", new Color(0.18f, 0.30f, 0.44f), () => HandleCopySpaceLogClick());
            SetRect(_spaceCopyLogBtn.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-64f, 1f), new Vector2(-4f, 19f));
            _spaceCopyLogLabel = _spaceCopyLogBtn.GetComponentInChildren<Text>();
            if (_spaceCopyLogLabel != null) _spaceCopyLogLabel.fontSize = 7;
            _spaceCopyLogBtn.gameObject.SetActive(false);

            _spaceLogLockBtn = CreateBtn(logPanel.transform, "LOCK", new Color(0.54f, 0.24f, 0.16f), () =>
            {
                if (!string.IsNullOrEmpty(_boundSpaceLogLockTarget))
                    OnCommandRequested?.Invoke($"+tac/lock {_boundSpaceLogLockTarget}");
            });
            SetRect(_spaceLogLockBtn.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-64f, -19f), new Vector2(-4f, -1f));
            _spaceLogLockLabel = _spaceLogLockBtn.GetComponentInChildren<Text>();
            if (_spaceLogLockLabel != null) _spaceLogLockLabel.fontSize = 7;
            _spaceLogLockBtn.gameObject.SetActive(false);

            // Wave AO: Customs Picket / Interdiction Response Strip (docks cleanly below SpaceFireControlCard)
            _spacePicketAlertBar = CreatePanel(_spaceFireCard.transform, "SpacePicketAlertBar", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, -32f), new Vector2(0f, -4f), new Color(0.42f, 0.22f, 0.06f, 0.96f));
            _spacePicketAlertText = CreateTxt(_spacePicketAlertBar.transform, "CUSTOMS PICKET HAIL", 9, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.92f, 0.72f));
            SetRect(_spacePicketAlertText.rectTransform, new Vector2(0f, 0f), new Vector2(0.50f, 1f), new Vector2(8f, 0f), new Vector2(-2f, 0f));
            var pktStopBtn = CreateBtn(_spacePicketAlertBar.transform, "0% STOP", new Color(0.18f, 0.36f, 0.48f), () => OnCommandRequested?.Invoke("+helm/thrust 0"));
            _spacePicketStopBtn = pktStopBtn;
            SetRect(pktStopBtn.GetComponent<RectTransform>(), new Vector2(0.50f, 0f), new Vector2(0.66f, 1f), new Vector2(2f, 2f), new Vector2(-2f, -2f));
            if (pktStopBtn.GetComponentInChildren<Text>() != null) pktStopBtn.GetComponentInChildren<Text>().fontSize = 8;
            var pktSubBtn = CreateBtn(_spacePicketAlertBar.transform, "SUBMIT", new Color(0.16f, 0.46f, 0.36f), () => OnCommandRequested?.Invoke("+helm/submit"));
            _spacePicketSubmitBtn = pktSubBtn;
            SetRect(pktSubBtn.GetComponent<RectTransform>(), new Vector2(0.66f, 0f), new Vector2(0.83f, 1f), new Vector2(2f, 2f), new Vector2(-2f, -2f));
            if (pktSubBtn.GetComponentInChildren<Text>() != null) pktSubBtn.GetComponentInChildren<Text>().fontSize = 8;
            var pktRunBtn = CreateBtn(_spacePicketAlertBar.transform, "RUN", new Color(0.58f, 0.20f, 0.16f), () =>
            {
                if (!_twice.Press("+helm/run", string.Empty, _spacePicketRunBtn, "RUN", "CONFIRM"))
                    return;
                OnCommandRequested?.Invoke("+helm/run");
            });
            _spacePicketRunBtn = pktRunBtn;
            SetRect(pktRunBtn.GetComponent<RectTransform>(), new Vector2(0.83f, 0f), new Vector2(1f, 1f), new Vector2(2f, 2f), new Vector2(-4f, -2f));
            if (pktRunBtn.GetComponentInChildren<Text>() != null) pktRunBtn.GetComponentInChildren<Text>().fontSize = 8;
            _spacePicketAlertBar.SetActive(false);

            // Wave AW: Critical Ship Combat Vitals & Mount Alert Strip (docks below SpaceFireControlCard, avoiding Picket strip)
            _spaceCriticalAlertBar = CreatePanel(_spaceFireCard.transform, "SpaceCriticalAlertBar", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, -32f), new Vector2(0f, -4f), new Color(0.46f, 0.10f, 0.11f, 0.96f));
            _spaceCriticalAlertRect = _spaceCriticalAlertBar.GetComponent<RectTransform>();
            _spaceCriticalAlertText = CreateTxt(_spaceCriticalAlertBar.transform, string.Empty, 9, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.92f, 0.84f));
            _spaceCriticalAlertText.supportRichText = true;
            SetRect(_spaceCriticalAlertText.rectTransform, new Vector2(0f, 0f), new Vector2(0.74f, 1f), new Vector2(8f, 0f), new Vector2(-2f, 0f));
            _spaceCutThrustBtn = CreateBtn(_spaceCriticalAlertBar.transform, "CUT THRUST 0%", new Color(0.16f, 0.44f, 0.56f), () => OnCommandRequested?.Invoke("+helm/thrust 0"));
            SetRect(_spaceCutThrustBtn.GetComponent<RectTransform>(), new Vector2(0.74f, 0f), new Vector2(1f, 1f), new Vector2(2f, 2f), new Vector2(-4f, -2f));
            if (_spaceCutThrustBtn.GetComponentInChildren<Text>() != null) _spaceCutThrustBtn.GetComponentInChildren<Text>().fontSize = 8;
            _spaceCutThrustBtn.gameObject.SetActive(false);
            _spaceCriticalAlertBar.SetActive(false);

            _spaceFireCard.SetActive(false);
        }

        public static string FormatSpaceMountRowSummary(SpaceMountTelemetry m, bool isBestMount = false, bool suppressAtLockEffect = false, bool hullWrecked = false)
        {
            if (m == null) return string.Empty;
            string famLabel = m.Family switch
            {
                "tubes" => "TUBES",
                "spinal" => "SPINAL",
                "point_defence" => "POINT DEF",
                _ => "LASER"
            };

            string magOrMode = string.Empty;
            if (!string.IsNullOrEmpty(m.Mode))
            {
                magOrMode = $" · {MushProtocol.EscapeUnityRichText(m.Mode.ToUpperInvariant())}";
            }
            else if (m.Rounds >= 0 && m.RoundsMax > 0)
            {
                bool lowMag = m.Rounds > 0 && m.Rounds <= Math.Max(1, m.RoundsMax / 4);
                string col = m.Rounds == 0 ? "#FF6666" : (lowMag ? "#FF9944" : (m.Rounds < m.RoundsMax ? "#FFCC66" : "#BBEEFF"));
                magOrMode = $" · <color={col}>{m.Rounds}/{m.RoundsMax}{(lowMag ? "!" : string.Empty)}</color>";
            }
            else if (m.Rounds >= 0)
            {
                magOrMode = $" · {m.Rounds} LEFT";
            }

            string stateWord = hullWrecked
                ? "<color=#AA6666>OFFLINE</color>"
                : (m.State == "down"
                    ? "<color=#AA6666>DOWN</color>"
                    : (m.State == "empty" || m.Rounds == 0
                        ? "<color=#FF5555>EMPTY</color>"
                        : m.State switch
                        {
                            "cycling" => $"<color=#FFCC55>CYCLING {m.ReadyInMs / 1000f:0.0}s</color>",
                            "too_hot" => "<color=#FF7744>TOO HOT</color>",
                            "past_reach" => "<color=#CCBB77>PAST REACH</color>",
                            _ => m.Mode == "defense"
                                ? "<color=#66CCFF>DEFENSE SCREEN</color>"
                                : "<color=#55FF99>READY</color>"
                        }));

            string atLock = string.Empty;
            if (!suppressAtLockEffect)
            {
                if (m.DamageAtLock >= 0 && m.FlightMsAtLock >= 0)
                    atLock = $" · <b>{m.DamageAtLock} DMG</b> · <b>{m.FlightMsAtLock / 1000f:0.0}s FLIGHT</b>";
                else if (m.DamageAtLock >= 0)
                    atLock = $" · <b>{m.DamageAtLock} DMG</b>";
                else if (m.FlightMsAtLock >= 0)
                    atLock = $" · <b>{m.FlightMsAtLock / 1000f:0.0}s FLIGHT</b>";
            }

            string bestTag = isBestMount ? "<color=#FFD166><b>[BEST]</b></color> " : string.Empty;
            string safeId = MushProtocol.EscapeUnityRichText((m.Id ?? string.Empty).ToUpperInvariant());
            return $"{bestTag}<b>{safeId}</b> [{famLabel}{magOrMode}]  {stateWord}{atLock}";
        }

        /// <summary>The maneuvers take as many rows as they need, and what stands below them moves down.</summary>
        private void LayOutSpaceCard(bool engineering)
        {
            int shown = 0;
            foreach (Transform maneuver in _spaceManeuvers)
                if (maneuver.gameObject.activeSelf) shown++;
            float y = -108f - ManeuverHeight * ((shown + 7) / 8);
            _spaceManeuvers.offsetMin = new Vector2(8f, y);
            foreach (var bar in new[] { _spaceVitalsBar, _spaceEngineeringBar })
            {
                var place = bar.GetComponent<RectTransform>();
                y -= 4f;
                place.offsetMin = new Vector2(8f, y - 20f);
                place.offsetMax = new Vector2(-8f, y);
                y -= 20f;
                if (!engineering) break;
            }
            _spaceMountsAreaRect.offsetMax = new Vector2(-8f, y - 4f);
        }

        public void RefreshSpaceFireCard()
        {
            if (_spaceFireCard == null) return;
            RefreshSpaceFlightState();
            RefreshOrbitalOpsBarInteractivity();
            bool show = _seatedAtHelm && !_isHelmQuiet &&
                        _space != null &&
                        !_space.IsDockingActive &&
                        (_surface == null || !_surface.IsExcursionActive) &&
                        (_arena == null || !_arena.IsArenaActive) &&
                        (_space.FireMounts.Count > 0 || _space.ActiveLock != null || !string.IsNullOrEmpty(_space.LockedContactId) || _space.TryGetNearestDerelictContact(out _, out _, out _) || _space.DamagedSubsystems.Count > 0 || _space.PicketHailed || _space.HasAuthoritativeFireBlock);
            _spaceFireCard.SetActive(show);
            if (!show)
            {
                if (_space != null && !_space.IsDockingActive)
                {
                    if (_spaceDockLabel != null) _spaceDockLabel.text = "DOCK TGT";
                    if (_spaceDockBg != null) _spaceDockBg.color = new Color(0.16f, 0.36f, 0.52f);
                }
                if (_space != null && _space.IsDockingActive)
                {
                    bool dockWrecked = _space.IsHullWrecked;
                    if (_spaceSlewLockBtn != null) _spaceSlewLockBtn.gameObject.SetActive(false);
                    if (_spaceAdvisoryBtn != null)
                    {
                        _boundSpaceAdvisoryCmd = string.Empty;
                        _spaceAdvisoryBtn.interactable = false;
                        _spaceAdvisoryBtn.gameObject.SetActive(false);
                    }
                    ActiveSpaceVectorAlignmentSnapshot = string.Empty;
                    IsSpaceAimNoseAligned = false;
                    // Review B-46: `_spaceFireCard` is hidden during active docking (the visible Docking HUD / Helm Ops button handles ABORT DOCK).
                    if (_spaceDockLabel != null) _spaceDockLabel.text = "DOCK TGT";
                    if (_spaceDockBg != null) _spaceDockBg.color = new Color(0.16f, 0.36f, 0.52f);
                    IsSpaceLockInPdcRangeSnapshot = false;
                    if (_spaceBandDiagramText != null)
                    {
                        _spaceBandDiagramText.text = dockWrecked
                            ? "<color=#FF6655>F L R A T</color>  HULL WRECKED"
                            : "<color=#66DDFF>F L R A T</color>  DOCKING ACTIVE";
                    }
                    if (_spaceLockSummaryText != null && _space.ActiveLock != null)
                    {
                        var dlk = _space.ActiveLock;
                        string drng = dlk.RangeM >= 1000 ? $"{dlk.RangeM / 1000f:0.0} km" : $"{dlk.RangeM} m";
                        string dlbl = MushProtocol.EscapeUnityRichText((string.IsNullOrEmpty(dlk.Label) ? dlk.ShipId : dlk.Label).ToUpperInvariant());
                        string dtag = dockWrecked
                            ? "<color=#FF6655><b>[HULL WRECKED]</b></color>"
                            : "<color=#66DDFF><b>[DOCKING]</b></color>";
                        _spaceLockSummaryText.text = $"LOCK: <b>{dlbl}</b> ({MushProtocol.EscapeUnityRichText(dlk.ShipId ?? string.Empty)})  |  <b>{drng}</b>  |  {dtag}";
                    }
                    ActiveSpaceRollPresetSnapshot = string.Empty;
                    if (_spaceSalvoToggleBtn != null) _spaceSalvoToggleBtn.interactable = false;
                    if (_spaceAlphaStrikeLabel != null)
                        _spaceAlphaStrikeLabel.text = dockWrecked ? "HULL WRECKED" : "DOCKING";
                    if (string.Equals(ActiveSpaceDoctrinePresetSnapshot, "SILENT", StringComparison.Ordinal))
                        ActiveSpaceDoctrinePresetSnapshot = string.Empty;
                    var dockMounts = _space.FireMounts;
                    int dockShown = Mathf.Min(dockMounts.Count, _spaceMountRowPool.Count);
                    for (int mi = 0; mi < dockShown; mi++)
                    {
                        var dm = dockMounts[mi];
                        var slot = _spaceMountRowPool[mi];
                        if (slot.Label != null)
                            slot.Label.text = FormatSpaceMountRowSummary(dm, false, suppressAtLockEffect: true, hullWrecked: dockWrecked);
                        if (slot.Background != null)
                        {
                            slot.Background.color = (dockWrecked || dm.State == "down" || dm.State == "empty" || dm.Rounds == 0)
                                ? new Color(0.26f, 0.12f, 0.14f, 0.90f)
                                : new Color(0.09f, 0.16f, 0.24f, 0.90f);
                        }
                        if (slot.CooldownTrack != null && dockWrecked)
                            slot.CooldownTrack.SetActive(false);
                    }
                    ApplySpaceMountToActionSlot(dockMounts, "laser", 2, dockWrecked, dockingActive: true);
                    ApplySpaceMountToActionSlot(dockMounts, "spinal", 3, dockWrecked, dockingActive: true);
                    ApplySpaceMountToActionSlot(dockMounts, "tubes", 4, dockWrecked, dockingActive: true);
                    if (_orbitalCollarPrimaryBtn != null && _orbitalCollarBar != null && _orbitalCollarBar.activeSelf)
                    {
                        if (dockWrecked)
                        {
                            if (_orbitalCollarPrimaryBtnLbl != null)
                                _orbitalCollarPrimaryBtnLbl.text = "HULL WRECKED";
                        }
                        else if (string.Equals(_orbitalCollarPrimaryCmd, "space:helm_match", StringComparison.Ordinal))
                        {
                            if (_orbitalCollarPrimaryBtnLbl != null)
                                _orbitalCollarPrimaryBtnLbl.text = "DOCKING — MATCH";
                        }
                        else if (string.Equals(_orbitalCollarPrimaryCmd, "space:mine_laser", StringComparison.Ordinal))
                        {
                            if (_orbitalCollarPrimaryBtnLbl != null)
                                _orbitalCollarPrimaryBtnLbl.text = "DOCKING — LASER";
                        }
                    }
                    RefreshSpaceLogLockVisual();
                }
                RefreshSpaceOrderButtons();
                return;
            }

            bool lockHullWrecked = _space.IsHullWrecked;
            TacSimSpaceCombatTactics.SpaceEngagementSolutionResult activeSol = default;
            TacSimSpaceCombatTactics.SpaceInterceptAdvisoryResult activeInterceptAdv = default;
            if (_space.ActiveLock != null)
            {
                var lk = _space.ActiveLock;
                bool hasClose = _space.TryGetLockedContactClosingSpeedMps(out int closeMps);
                bool lockNonThreat = _space.IsLockedContactDerelictOrFriendly(out bool lockIsDerelict);
                if (!lockHullWrecked)
                {
                    activeSol = TacSimSpaceCombatTactics.EvaluateSpaceEngagementSolution(_space.FireMounts, hasLock: true, lockId: lk.ShipId, lockedIsNonThreat: lockNonThreat);
                    activeInterceptAdv = TacSimSpaceCombatTactics.EvaluateSpaceInterceptAdvisory(hasLock: true, lk.RangeM, lk.Facet, hasClose, closeMps, lockNonThreat);
                }
                if (_spaceLockSummaryText != null)
                {
                    string rangeTxt = lk.RangeM >= 1000 ? $"{lk.RangeM / 1000f:0.0} km" : $"{lk.RangeM} m";
                    string lbl = string.IsNullOrEmpty(lk.Label) ? lk.ShipId : lk.Label;
                    string safeLbl = MushProtocol.EscapeUnityRichText((lbl ?? string.Empty).ToUpperInvariant());
                    string safeShipId = MushProtocol.EscapeUnityRichText(lk.ShipId ?? string.Empty);
                    string safeFacet = MushProtocol.EscapeUnityRichText((lk.Facet ?? string.Empty).ToUpperInvariant());
                    string closeTag = string.Empty;
                    if (hasClose && closeMps != 0)
                    {
                        string eta = TacSimSpaceCombatTactics.FormatClosureEtaCompact(lk.RangeM, closeMps);
                        string etaPart = !string.IsNullOrEmpty(eta) ? $" ({eta})" : string.Empty;
                        closeTag = $"  |  {TacSimSpaceCombatTactics.FormatClosingSpeedRich(closeMps)}{etaPart}";
                    }
                    string burnTag = _space.TryGetLockedContactBurnAccelMps2(out float burnAccel)
                        ? $"  |  {TacSimSpaceCombatTactics.FormatContactBurnRich(burnAccel)}"
                        : string.Empty;
                    string altTag = string.Empty;
                    if (_space.TryGetLockedContactOffsetZKm(out double lkZKm))
                    {
                        string altCompact = TacSimSpaceCombatTactics.FormatAltitudeDeltaCompact(lkZKm);
                        if (!string.IsNullOrEmpty(altCompact))
                            altTag = $"  |  <color=#88EEFF><b>{altCompact}</b></color>";
                    }
                    string spinalTag = !lockHullWrecked && !lockNonThreat && _space.TryGetLockedContactBearingPitchDeg(out int lkBrg, out int lkPit)
                        ? $"  |  {TacSimSpaceCombatTactics.FormatSpinalAlignmentRich(_space.ShipYawDeg, _space.ShipPitchDeg, lkBrg, lkPit)}"
                        : string.Empty;
                    string solTag = !lockHullWrecked && activeSol.Valid && !string.IsNullOrEmpty(activeSol.RichBadge) ? $"  |  {activeSol.RichBadge}" : string.Empty;
                    string advTag = !lockHullWrecked && activeInterceptAdv.Valid && !string.IsNullOrEmpty(activeInterceptAdv.RichBadge) ? $"  |  {activeInterceptAdv.RichBadge}" : string.Empty;
                    bool lockInPdc = !lockHullWrecked && !lockNonThreat && _space.PdcRangeKm > 0.0 && lk.RangeM <= _space.PdcRangeKm * 1000.0;
                    IsSpaceLockInPdcRangeSnapshot = lockInPdc;
                    string pdcTag = lockInPdc ? "  |  <color=#FF7755><b>[IN PDC]</b></color>" : string.Empty;
                    bool lockIsNeutral = lockNonThreat && !lockIsDerelict && _space.IsLockedContactNeutral();
                    string bandPart = lockHullWrecked
                        ? "<color=#FF6655><b>[HULL WRECKED]</b></color>"
                        : (lockNonThreat
                            ? (lockIsDerelict
                                ? "<color=#55DDBB><b>[SALVAGE HULK]</b></color>"
                                : (lockIsNeutral
                                    ? "<color=#99BBCC><b>[NEUTRAL]</b></color>"
                                    : "<color=#66BBFF><b>[FRIENDLY]</b></color>"))
                            : $"BAND: <color=#FFBB55><b>[{safeFacet}]</b></color>");
                    _spaceLockSummaryText.text =
                        $"LOCK: <b>{safeLbl}</b> ({safeShipId})  |  <b>{rangeTxt}</b>  |  {bandPart}{pdcTag}{closeTag}{altTag}{burnTag}{spinalTag}{solTag}{advTag}";
                }
                else
                {
                    IsSpaceLockInPdcRangeSnapshot = !lockHullWrecked && !lockNonThreat && _space.PdcRangeKm > 0.0 && lk.RangeM <= _space.PdcRangeKm * 1000.0;
                }
            }
            else
            {
                IsSpaceLockInPdcRangeSnapshot = false;
                if (_spaceLockSummaryText != null)
                {
                    if (!string.IsNullOrEmpty(_space.LockedContactId))
                    {
                        _spaceLockSummaryText.text = $"LOCK DESIGNATED: <b>{MushProtocol.EscapeUnityRichText(_space.LockedContactId)}</b> (awaiting sensor solution)";
                    }
                    else
                    {
                        _spaceLockSummaryText.text = "NO ACTIVE LOCK — Click 3D contact or press <b>SCAN</b>";
                    }
                }
            }

            var mounts = _space.FireMounts;
            var forceTally = TacSimSpaceCombatTactics.SummarizeSpaceForces(_space.RadarBlips);
            bool hasLockForEmcon = _space.ActiveLock != null || !string.IsNullOrEmpty(_space.LockedContactId);
            bool hasThreatLockForEmcon = hasLockForEmcon && !_space.IsLockedContactDerelictOrFriendly(out _);
            var activeEmconAdv = TacSimSpaceCombatTactics.EvaluateSpaceEmconAdvisory(
                _space.EmconPosture, forceTally.Hostiles, _space.IncomingTorpedoCount, hasThreatLockForEmcon);
            bool hasBurnDv = !_space.HasDeltaV || _space.DeltaVMps > 0;
            bool hullWrecked = _space.IsHullWrecked;
            bool dockingActiveEarly = _space.IsDockingActive;
            if (_spaceAdvisoryBtn != null)
            {
                var advAct = TacSimSpaceCombatTactics.ResolveSpaceTacticalAdvisoryAction(activeEmconAdv, activeSol, activeInterceptAdv);
                _boundSpaceAdvisoryCmd = advAct.Valid ? advAct.Command : string.Empty;
                _spaceAdvisoryBtn.gameObject.SetActive(advAct.Valid);
                if (advAct.Valid && _spaceAdvisoryLabel != null)
                    _spaceAdvisoryLabel.text = advAct.ButtonLabel;
            }
            if (_spaceSlewLockBtn != null)
            {
                string slewCmd = string.Empty;
                bool showSlew = !hullWrecked && !dockingActiveEarly && hasThreatLockForEmcon &&
                    _space.TryGetLockedContactBearingPitchDeg(out int slewBrg, out int slewPit) &&
                    TacSimSpaceCombatTactics.TryBuildLockSlewCommand(_space.ShipYawDeg, _space.ShipPitchDeg, slewBrg, slewPit, out slewCmd);
                _boundSpaceSlewLockCmd = showSlew ? slewCmd : string.Empty;
                _spaceSlewLockBtn.gameObject.SetActive(showSlew);
            }
            if (_spaceFireHeaderText != null)
            {
                string readyPart = hullWrecked
                    ? "<color=#FF6655><b>HULL WRECKED</b></color>"
                    : $"<color=#88FFBB>{TacSimSpaceCombatTactics.FormatCombatReadinessBadge(mounts)}</color>";
                string attBadge = TacSimSpaceCombatTactics.FormatSpaceAttitudeBadge(_space.ShipYawDeg, _space.ShipPitchDeg, _space.ShipRollDeg, _space.ShipSpeedMps);
                string alignTag = _space.HasProgradeVector
                    ? TacSimSpaceCombatTactics.FormatProgradeAlignmentRich(
                        _space.ShipYawDeg, _space.ShipPitchDeg, _space.ProgradeBearingDeg, _space.ProgradePitchDeg, _space.ShipSpeedMps)
                    : string.Empty;
                string alignPart = !string.IsNullOrEmpty(alignTag) ? $"  ·  {alignTag}" : string.Empty;
                string outTorpPart = _space.OutboundTorpedoCount > 0
                    ? $"  ·  <color=#38BDF8><b>OUTBOUND ({_space.OutboundTorpedoCount}){(_space.MinOutboundTorpedoTtiSeconds >= 0 ? $" T-{_space.MinOutboundTorpedoTtiSeconds}s" : string.Empty)}</b></color>"
                    : string.Empty;
                string sectorPrefix = !string.IsNullOrEmpty(_space.BubbleTitle)
                    ? $"{MushProtocol.EscapeUnityRichText(_space.BubbleTitle.ToUpperInvariant())}  ·  "
                    : "FIRE CONTROL  ·  ";
                string forcePart = !string.IsNullOrEmpty(forceTally.RichSummary) ? $"  ·  {forceTally.RichSummary}" : string.Empty;
                string salvagePart = _space.TryGetNearestDerelictContact(out _, out string dLbl, out double dKm)
                    ? $"  ·  <color=#55EEBB><b>SALVAGE: {MushProtocol.EscapeUnityRichText(dLbl)} ({dKm:0.0} km)</b></color>"
                    : string.Empty;
                string emconRaw = (_space.EmconPosture ?? string.Empty).Trim();
                string emconPart = string.Empty;
                if (!string.IsNullOrEmpty(emconRaw) && !string.Equals(emconRaw, "standard", StringComparison.OrdinalIgnoreCase))
                {
                    string emUp = MushProtocol.EscapeUnityRichText(emconRaw.ToUpperInvariant());
                    string emCol = string.Equals(emconRaw, "combat", StringComparison.OrdinalIgnoreCase) ? "#FFAA55" : "#93C5FD";
                    emconPart = $"  ·  <color={emCol}><b>EMCON: {emUp}</b></color>";
                }
                string miningRaw = _space.HasClusterMiningTelemetry
                    ? TacSimSpaceCombatTactics.FormatSpaceMiningBadgeRich(
                        _space.AuthoritativeMatchedRockId,
                        _space.AuthoritativeApproachingRockId,
                        _space.AuthoritativeMiningLaserRockId,
                        _space.AuthoritativeActiveDroneCount)
                    : string.Empty;
                string miningPart = !string.IsNullOrEmpty(miningRaw) ? $"  ·  {miningRaw}" : string.Empty;
                string guidPart = !string.IsNullOrEmpty(_space.GuidanceMode)
                    ? $"  ·  <color=#66EEFF><b>GUID: {MushProtocol.EscapeUnityRichText(_space.GuidanceMode.ToUpperInvariant())}</b></color>"
                    : string.Empty;
                string towPart = !string.IsNullOrEmpty(SpaceTowTarget)
                    ? $"  ·  <color=#44EEBB><b>TOW {MushProtocol.EscapeUnityRichText(SpaceTowTarget)}</b></color>"
                    : string.Empty;
                string apPart = !string.IsNullOrEmpty(_space.AutopilotDestination)
                    ? $"  ·  <color=#88EEFF><b>AP: {MushProtocol.EscapeUnityRichText(_space.AutopilotDestination.ToUpperInvariant())}</b></color>"
                    : string.Empty;
                string seatPart = !string.IsNullOrEmpty(SpaceBridgeSeat)
                    ? $"  ·  <color=#99DDFF><b>SEAT: {MushProtocol.EscapeUnityRichText(SpaceBridgeSeat.ToUpperInvariant())}</b></color>"
                    : string.Empty;
                string dockPart = _space.IsDockingActive
                    ? "  ·  <color=#FFCC55><b>[6-DOF DOCKING]</b></color>"
                    : string.Empty;
                _spaceFireHeaderText.text = $"{sectorPrefix}{readyPart}  ·  <color=#99CCEE>{attBadge}</color>{alignPart}{guidPart}{apPart}{seatPart}{towPart}{dockPart}{emconPart}{forcePart}{salvagePart}{miningPart}{outTorpPart}";
            }
            if (_spaceVitalsBar != null)
            {
                bool showVitals = _space.HasHullVitals;
                _spaceVitalsBar.SetActive(showVitals);
                if (showVitals)
                {
                    if (_spaceVitalsText != null)
                    {
                        string vitalsBase = TacSimSpaceCombatTactics.FormatSpaceVitalsRich(_space.HullIntegrityPct, _space.HeatPermille, _space.DeltaVMps, _space.PdcModeLabel, _space.PdcRangeKm);
                        if (!hullWrecked)
                        {
                            float ownSpeedMps = _space.ShipSpeedMps > 0.5f ? _space.ShipSpeedMps : _space.OwnVelocityUnityMps.magnitude;
                            string burnEndurance = !dockingActiveEarly && hasBurnDv
                                ? TacSimSpaceCombatTactics.FormatOwnBurnEnduranceRich(_space.OwnAccelUnityMps2.magnitude, _space.DeltaVMps, ownSpeedMps)
                                : string.Empty;
                            if (!string.IsNullOrEmpty(burnEndurance))
                                vitalsBase = $"{vitalsBase}  ·  {burnEndurance}";
                            if (_space.HeatPermille >= 750)
                            {
                                int thermalMargin = Mathf.Max(0, 100 - Mathf.RoundToInt(_space.HeatPermille / 10f));
                                vitalsBase = $"{vitalsBase}  ·  <color=#FFAA44><b>THERMAL {thermalMargin}% LEFT</b></color>";
                            }
                        }
                        if (_space.IncomingTorpedoCount > 0)
                        {
                            string inTti = _space.MinTorpedoTtiSeconds >= 0 ? $" ({_space.MinTorpedoTtiSeconds}s)" : string.Empty;
                            vitalsBase = $"{vitalsBase}  ·  <color=#FF5544><b>IN {_space.IncomingTorpedoCount} TORP{inTti}</b></color>";
                        }
                        if (_space.OutboundTorpedoCount > 0)
                        {
                            string outTti = _space.MinOutboundTorpedoTtiSeconds >= 0 ? $" ({_space.MinOutboundTorpedoTtiSeconds}s)" : string.Empty;
                            vitalsBase = $"{vitalsBase}  ·  <color=#38BDF8><b>OUT {_space.OutboundTorpedoCount}{outTti}</b></color>";
                        }
                        string bodyRef = TacSimSpaceCombatTactics.FormatNearestCanopyBodyBadge(_space.CanopyBodies);
                        string vitalsWithBody = !string.IsNullOrEmpty(bodyRef)
                            ? $"{vitalsBase}  ·  <color=#A5D8FF>{bodyRef}</color>"
                            : vitalsBase;
                        _spaceVitalsText.text = !hullWrecked && activeEmconAdv.Valid && !string.IsNullOrEmpty(activeEmconAdv.RichBadge)
                            ? $"{vitalsWithBody}  ·  {activeEmconAdv.RichBadge}"
                            : vitalsWithBody;
                    }
                    if (_spaceEmconToggleBtn != null)
                    {
                        string emRaw = (_space.EmconPosture ?? string.Empty).Trim().ToLowerInvariant();
                        bool hasEmcon = !string.IsNullOrEmpty(emRaw);
                        _spaceEmconToggleBtn.gameObject.SetActive(hasEmcon);
                        if (hasEmcon)
                        {
                            string shortTag = emRaw == "standard" ? "STD" : emRaw.ToUpperInvariant();
                            if (_spaceEmconToggleLabel != null)
                                _spaceEmconToggleLabel.text = $"EMCON: {shortTag}";
                            if (_spaceEmconToggleBg != null)
                            {
                                _spaceEmconToggleBg.color = emRaw == "combat"
                                    ? new Color(0.56f, 0.28f, 0.12f, 0.96f)
                                    : (emRaw == "ghost" || emRaw == "passive"
                                        ? new Color(0.20f, 0.34f, 0.56f, 0.96f)
                                        : new Color(0.14f, 0.28f, 0.38f, 0.96f));
                            }
                        }
                    }
                    if (_spacePdcToggleBtn != null)
                    {
                        bool hasPdc = !string.IsNullOrEmpty(_space.PdcModeLabel);
                        _spacePdcToggleBtn.gameObject.SetActive(hasPdc);
                        if (hasPdc)
                        {
                            string pdcModeUp = _space.PdcModeLabel.Trim().ToUpperInvariant();
                            bool isAuto = pdcModeUp == "AUTO";
                            if (_spacePdcToggleLabel != null)
                                _spacePdcToggleLabel.text = isAuto ? "PDC AUTO" : "PDC MAN";
                            if (_spacePdcToggleBg != null)
                                _spacePdcToggleBg.color = isAuto
                                    ? new Color(0.14f, 0.42f, 0.56f, 0.96f)
                                    : new Color(0.56f, 0.30f, 0.12f, 0.96f);
                        }
                    }
                    float hullF = Mathf.Clamp01(_space.HullIntegrityPct / 100f);
                    if (_spaceHullBarFillRect != null)
                        _spaceHullBarFillRect.anchorMax = new Vector2(hullF, 1f);
                    if (_spaceHullBarFill != null)
                        _spaceHullBarFill.color = _space.HullIntegrityPct < 30
                            ? new Color(0.95f, 0.30f, 0.28f, 0.95f)
                            : (_space.HullIntegrityPct < 60 ? new Color(0.96f, 0.72f, 0.18f, 0.95f) : new Color(0.24f, 0.88f, 0.56f, 0.95f));
                    float heatF = Mathf.Clamp01(_space.HeatPermille / 1000f);
                    if (_spaceHeatBarFillRect != null)
                        _spaceHeatBarFillRect.anchorMax = new Vector2(heatF, 1f);
                    if (_spaceHeatBarFill != null)
                        _spaceHeatBarFill.color = _space.HeatPermille >= 850
                            ? new Color(0.95f, 0.30f, 0.28f, 0.95f)
                            : (_space.HeatPermille >= 650 ? new Color(0.96f, 0.66f, 0.18f, 0.95f) : new Color(0.24f, 0.78f, 0.96f, 0.95f));
                }
            }
            if (_spaceEngineeringBar != null)
            {
                var damaged = _space.DamagedSubsystems;
                bool showEng = _space.HasHullVitals && (damaged.Count > 0 || _space.HasPropellantKg || _space.HasDecoysRemaining || _space.ActiveDecoyMs > 0 || _space.HeatPermille >= 400);
                _spaceEngineeringBar.SetActive(showEng);
                LayOutSpaceCard(showEng);
                if (showEng)
                {
                    var coolant = SpaceOrder("+helm/coolant");
                    int decoySec = _space.ActiveDecoyMs > 0 ? (_space.ActiveDecoyMs + 999) / 1000 : 0;

                    var engParts = new List<string>();
                    if (damaged.Count > 0)
                    {
                        var critNames = new List<string>();
                        for (int ci = 0; ci < damaged.Count; ci++)
                        {
                            int patchMs = _space.SubsystemPatchRemainingMs(damaged[ci]);
                            string patch = patchMs > 0 ? $" (PATCHING {(patchMs + 999) / 1000}s)" : (patchMs == 0 ? " (PATCHED)" : string.Empty);
                            critNames.Add(FormatSubsystemCritLabel(damaged[ci]) + patch);
                        }
                        engParts.Add($"<color=#FF6655><b>CRITS: {string.Join(", ", critNames)}</b></color>");
                    }
                    else
                    {
                        engParts.Add("<color=#7EE787>SYS NOMINAL</color>");
                    }
                    if (_space.HasPropellantKg)
                    {
                        string propCol = _space.PropellantKg < 250 ? "#FF8855" : "#99DDFF";
                        engParts.Add($"<color={propCol}>PROP {_space.PropellantKg} kg</color>");
                    }
                    if (decoySec > 0)
                        engParts.Add($"<color=#66EEFF><b>ECM ACTIVE {decoySec}s</b></color>");
                    if (_spaceEngineeringText != null)
                    {
                        _spaceEngineeringText.text = string.Join("  ·  ", engParts);
                        // Without these orders the buttons are away, and the text takes their place.
                        _spaceEngineeringText.rectTransform.offsetMax = new Vector2(coolant.Offered ? -248f : -6f, -1f);
                    }

                    var repairable = _space.RepairableSubsystems();
                    if (repairable.Count > 0 && SpaceOrder("+helm/repair").Offered)
                    {
                        string firstSlug = repairable[0];
                        _boundSpaceCritRepairCmd = $"+helm/repair {firstSlug}";
                        if (_spaceCritRepairBtn != null)
                        {
                            _spaceCritRepairBtn.gameObject.SetActive(true);
                        }
                        if (_spaceCritRepairLabel != null)
                            _spaceCritRepairLabel.text = repairable.Count > 1
                                ? $"FIX {FormatSubsystemCritLabel(firstSlug)} (+{repairable.Count - 1})"
                                : $"FIX {FormatSubsystemCritLabel(firstSlug)}";
                    }
                    else
                    {
                        _boundSpaceCritRepairCmd = string.Empty;
                        if (_spaceCritRepairBtn != null)
                            _spaceCritRepairBtn.gameObject.SetActive(false);
                    }

                    if (_spaceCoolantLabel != null)
                        _spaceCoolantLabel.text = _space.HeatPermille >= 750 ? "BLOWDOWN!" : "COOLANT";
                    if (_spaceCoolantBg != null)
                        _spaceCoolantBg.color = coolant.Interactable && _space.HeatPermille >= 750
                            ? new Color(0.62f, 0.24f, 0.12f, 0.96f)
                            : new Color(0.16f, 0.36f, 0.50f, 0.96f);

                    if (_spaceDecoyBtn != null)
                    {
                        _spaceDecoyBtn.gameObject.SetActive(SpaceOrder("+tac/decoy").Offered && (_space.HasDecoysRemaining || decoySec > 0));
                    }
                    if (_spaceDecoyLabel != null)
                        _spaceDecoyLabel.text = decoySec > 0
                            ? $"ECM {decoySec}s ({_space.DecoysRemaining})"
                            : $"DECOY ({_space.DecoysRemaining})";
                    if (_spaceDecoyBg != null)
                        _spaceDecoyBg.color = decoySec > 0
                            ? new Color(0.16f, 0.48f, 0.58f, 0.96f)
                            : new Color(0.24f, 0.30f, 0.48f, 0.96f);
                }
                else
                {
                    _boundSpaceCritRepairCmd = string.Empty;
                }
            }
            var threat = TacSimSpaceCombatTactics.EvaluateThreatSummary(_space.RadarBlips, _space.IncomingTorpedoCount, mounts);
            if (_spaceTorpedoAlertBar != null)
            {
                _spaceTorpedoAlertBar.SetActive(threat.ShouldAlertTorpedoes);
                if (threat.ShouldAlertTorpedoes && _spaceTorpedoAlertText != null)
                {
                    int offLasersIdle = 0;
                    if (threat.DefenseLaserCount == 0 && mounts != null)
                    {
                        for (int mi = 0; mi < mounts.Count; mi++)
                        {
                            var m = mounts[mi];
                            if (m != null &&
                                string.Equals(m.Family, "laser", StringComparison.OrdinalIgnoreCase) &&
                                !string.Equals(m.State, "down", StringComparison.OrdinalIgnoreCase) &&
                                string.Equals(m.Mode, "offense", StringComparison.OrdinalIgnoreCase))
                            {
                                offLasersIdle++;
                            }
                        }
                    }
                    _spaceTorpedoAlertText.text = TacSimSpaceCombatTactics.FormatTorpedoAlertHeadline(
                        threat.LiveTorpedoCount,
                        _space.MinTorpedoTtiSeconds,
                        hullWrecked ? null : _space.PdcModeLabel,
                        (hullWrecked || dockingActiveEarly) ? 0 : _space.IncomingTorpedoesInPdcRange,
                        _space.NearestIncomingTorpedoKm,
                        hullWrecked ? 0 : offLasersIdle);
                }
            }
            if (_spacePicketAlertBar != null)
            {
                _spacePicketAlertBar.SetActive(_space.PicketHailed);
                if (_spacePicketAlertText != null)
                    _spacePicketAlertText.text = TacSimSpaceCombatTactics.FormatPicketBanner(_space.PicketPending);
            }
            if (_spaceCriticalAlertBar != null)
            {
                var shipAlerts = TacSimSpaceCombatTactics.EvaluateSpaceCombatAlerts(
                    _space.HasHullVitals, _space.HullIntegrityPct, _space.HeatPermille,
                    _space.HasDeltaV ? _space.DeltaVMps : int.MaxValue, mounts);
                bool showCrit = shipAlerts.Count > 0;
                _spaceCriticalAlertBar.SetActive(showCrit);
                if (showCrit)
                {
                    bool hasDanger = false;
                    bool offerCut = false;
                    var asb = new StringBuilder(140);
                    int cap = Mathf.Min(shipAlerts.Count, 3);
                    for (int ai = 0; ai < cap; ai++)
                    {
                        var al = shipAlerts[ai];
                        if (al.IsDanger) hasDanger = true;
                        if (al.OfferCutThrust) offerCut = true;
                        if (ai > 0) asb.Append("  |  ");
                        string c = al.IsDanger ? "#FF8888" : "#FFDD77";
                        asb.Append($"<color={c}><b>{MushProtocol.EscapeUnityRichText(al.Label)}</b></color> {MushProtocol.EscapeUnityRichText(al.Detail)}");
                    }
                    if (_spaceCriticalAlertText != null)
                        _spaceCriticalAlertText.text = asb.ToString();
                    var critBg = _spaceCriticalAlertBar.GetComponent<Image>();
                    if (critBg != null)
                        critBg.color = hasDanger ? new Color(0.46f, 0.10f, 0.11f, 0.96f) : new Color(0.38f, 0.24f, 0.07f, 0.96f);
                    if (_spaceCutThrustBtn != null)
                    {
                        _spaceCutThrustBtn.gameObject.SetActive(offerCut && !hullWrecked);
                    }
                    if (_spaceCriticalAlertRect != null)
                    {
                        bool picketShowing = _spacePicketAlertBar != null && _spacePicketAlertBar.activeSelf;
                        SetRect(_spaceCriticalAlertRect, new Vector2(0f, 0f), new Vector2(1f, 0f),
                            new Vector2(0f, picketShowing ? -64f : -32f),
                            new Vector2(0f, picketShowing ? -36f : -4f));
                    }
                }
            }

            string activeLockId = SpaceLockId;
            bool hasLock = activeLockId.Length > 0;

            if (_spaceBandDiagramText != null)
            {
                if (hullWrecked)
                {
                    _spaceBandDiagramText.text = "<color=#FF6655>F L R A T</color>  HULL WRECKED";
                }
                else if (_space.ActiveLock != null)
                {
                    if (_space.IsLockedContactDerelictOrFriendly(out bool lockIsDerelict))
                    {
                        bool lockIsNeutral = !lockIsDerelict && _space.IsLockedContactNeutral();
                        _spaceBandDiagramText.text = lockIsDerelict
                            ? "<color=#55DDBB>F L R A T</color>  SALVAGE HULK"
                            : (lockIsNeutral
                                ? "<color=#99BBCC>F L R A T</color>  NEUTRAL LOCK"
                                : "<color=#66BBFF>F L R A T</color>  FRIENDLY LOCK");
                    }
                    else
                    {
                        var band = TacSimSpaceCombatTactics.DescribeStrikeBand(_space.ActiveLock.Facet);
                        string calloutCol = band.IsExposed ? "#55FF99" : "#99CCEE";
                        _spaceBandDiagramText.text = $"{TacSimSpaceCombatTactics.FormatFiveBandStripRich(_space.ActiveLock.Facet)}  {band.ShortCode} <color={calloutCol}>({band.Callout})</color>";
                    }
                }
                else
                {
                    _spaceBandDiagramText.text = "<color=#667B90>F L R A T</color>  NO LOCK";
                }
            }
            if (_spaceManeuverCutThrustLabel != null || _spaceManeuverCutThrustBtn != null)
            {
                int pct = Mathf.RoundToInt(Mathf.Clamp(_space.ThrottlePermille, 0f, 1000f) / 10f);
                if (_spaceManeuverCutThrustLabel != null)
                    _spaceManeuverCutThrustLabel.text = pct >= 5 ? $"CUT {pct}%" : "CUT 0%";
                if (_spaceManeuverCutThrustBg != null)
                    _spaceManeuverCutThrustBg.color = (!hullWrecked && pct >= 5) ? new Color(0.68f, 0.20f, 0.18f) : new Color(0.28f, 0.20f, 0.22f);
            }
            bool canAttitude = SpaceOrder("+helm/roll").Interactable;
            bool canTurn = SpaceOrder("+helm/heading").Interactable;
            bool rollNeg90 = canAttitude && Mathf.Abs(Mathf.DeltaAngle(_space.ShipRollDeg, -90f)) <= 15f;
            bool roll0 = canAttitude && !rollNeg90 && Mathf.Abs(Mathf.DeltaAngle(_space.ShipRollDeg, 0f)) <= 15f;
            bool rollPos90 = canAttitude && !rollNeg90 && !roll0 && Mathf.Abs(Mathf.DeltaAngle(_space.ShipRollDeg, 90f)) <= 15f;
            bool roll180 = canAttitude && !rollNeg90 && !roll0 && !rollPos90 && Mathf.Abs(Mathf.DeltaAngle(_space.ShipRollDeg, 180f)) <= 15f;
            ActiveSpaceRollPresetSnapshot = rollNeg90 ? "-90" : (roll0 ? "0" : (rollPos90 ? "+90" : (roll180 ? "180" : string.Empty)));
            Color rollActiveCol = new Color(0.18f, 0.54f, 0.72f);
            if (_spaceRollNeg90Bg != null) _spaceRollNeg90Bg.color = rollNeg90 ? rollActiveCol : new Color(0.14f, 0.28f, 0.42f);
            if (_spaceRoll0Bg != null) _spaceRoll0Bg.color = roll0 ? rollActiveCol : new Color(0.16f, 0.26f, 0.36f);
            if (_spaceRollPos90Bg != null) _spaceRollPos90Bg.color = rollPos90 ? rollActiveCol : new Color(0.14f, 0.28f, 0.42f);
            if (_spaceRoll180Bg != null) _spaceRoll180Bg.color = roll180 ? rollActiveCol : new Color(0.14f, 0.26f, 0.40f);
            int vecAngle = _space.HasProgradeVector && _space.ShipSpeedMps > 0.5f
                ? TacSimSpaceCombatTactics.ComputeProgradeAngleDeg(_space.ShipYawDeg, _space.ShipPitchDeg, _space.ProgradeBearingDeg, _space.ProgradePitchDeg)
                : -1;
            bool proAligned = vecAngle >= 0 && vecAngle <= 15;
            bool retroAligned = vecAngle >= 165;
            ActiveSpaceVectorAlignmentSnapshot = (hullWrecked || dockingActiveEarly)
                ? string.Empty
                : (proAligned ? "PRO" : (retroAligned ? "RETRO" : string.Empty));
            bool canAlignVector = canTurn && _space.HasProgradeVector && _space.ShipSpeedMps >= 5f;
            if (_spaceAlignProBg != null)
                _spaceAlignProBg.color = (canAlignVector && proAligned) ? new Color(0.14f, 0.58f, 0.44f) : new Color(0.16f, 0.38f, 0.44f);
            if (_spaceFlipRetroBg != null)
                _spaceFlipRetroBg.color = (canAlignVector && retroAligned) ? new Color(0.62f, 0.44f, 0.14f) : new Color(0.24f, 0.34f, 0.48f);
            // In a bubble the push is a standing order at half thrust until CUT. Only free flight takes a short burn.
            bool shortBurn = SpaceFliesFree;
            if (_spaceAheadLabel != null) _spaceAheadLabel.text = shortBurn ? "BURN +5" : "AHEAD 50%";
            if (_spaceBrakeLabel != null) _spaceBrakeLabel.text = shortBurn ? "BRK -5" : "BRAKE 50%";
            RefreshSpaceBridgeSeatButtons();
            if (_orbitalCollarPrimaryBtn != null && _orbitalCollarBar != null && _orbitalCollarBar.activeSelf)
            {
                if (string.Equals(_orbitalCollarPrimaryCmd, "space:helm_match", StringComparison.Ordinal))
                {
                    if (_orbitalCollarPrimaryBtnLbl != null)
                        _orbitalCollarPrimaryBtnLbl.text = hullWrecked
                            ? "HULL WRECKED"
                            : (dockingActiveEarly
                                ? "DOCKING — MATCH"
                                : (hasBurnDv ? "MATCH VELOCITY" : "0 dV — MATCH"));
                }
                else if (string.Equals(_orbitalCollarPrimaryCmd, "space:mine_laser", StringComparison.Ordinal) ||
                         (_orbitalCollarPrimaryCmd != null && _orbitalCollarPrimaryCmd.StartsWith("space:mine_laser:", StringComparison.Ordinal)))
                {
                    bool holdFullEarly = _tradeState != null && _tradeState.HoldMassLimitTonnes > 0 && _tradeState.HoldMassTonnes >= _tradeState.HoldMassLimitTonnes;
                    if (_orbitalCollarPrimaryBtnLbl != null)
                    {
                        if (hullWrecked)
                            _orbitalCollarPrimaryBtnLbl.text = "HULL WRECKED";
                        else if (dockingActiveEarly)
                            _orbitalCollarPrimaryBtnLbl.text = "DOCKING — LASER";
                        else if (holdFullEarly)
                            _orbitalCollarPrimaryBtnLbl.text = "HOLD FULL — RETURN";
                    }
                }
            }

            string emconNorm = (_space.EmconPosture ?? string.Empty).Trim().ToLowerInvariant();
            bool battleReadyLive = !hullWrecked && emconNorm == "combat" && string.Equals(_space.PdcModeLabel, "AUTO", StringComparison.OrdinalIgnoreCase);
            bool silentRunLive = !hullWrecked && !dockingActiveEarly && !battleReadyLive && emconNorm == "ghost" && _space.ThrottlePermille <= 10;
            ActiveSpaceDoctrinePresetSnapshot = battleReadyLive ? "COMBAT" : (silentRunLive ? "SILENT" : string.Empty);
            if (_spaceDoctrineBattleBg != null)
                _spaceDoctrineBattleBg.color = battleReadyLive ? new Color(0.76f, 0.22f, 0.18f) : new Color(0.50f, 0.18f, 0.18f);
            if (_spaceDoctrineSilentBg != null)
                _spaceDoctrineSilentBg.color = silentRunLive ? new Color(0.14f, 0.54f, 0.68f) : new Color(0.14f, 0.28f, 0.42f);

            bool lockIsNonThreatForAlpha = _space.IsLockedContactDerelictOrFriendly(out bool lockIsDerelictForAlpha);
            bool lockIsNeutralForAlpha = lockIsNonThreatForAlpha && !lockIsDerelictForAlpha && _space.IsLockedContactNeutral();
            var beamReadiness = TacSimSpaceCombatTactics.SummarizeBeamReadiness(mounts);
            if (_spaceBeamSlotLabel != null)
            {
                _spaceBeamSlotLabel.text = beamReadiness.TotalLasers > 0 && !string.IsNullOrEmpty(beamReadiness.BadgeLabel)
                    ? $"[3] BEAM ({beamReadiness.BadgeLabel})"
                    : "[3] FIRE BEAM";
            }
            var laserPosture = TacSimSpaceCombatTactics.SummarizeLaserPosture(mounts);
            bool allOff = laserPosture.TotalLasers > 0 && laserPosture.DefenseCount == 0;
            bool allDef = laserPosture.TotalLasers > 0 && laserPosture.OffenseCount == 0;
            ActiveSpaceLaserPostureSnapshot = laserPosture.TotalLasers == 0
                ? string.Empty
                : (allOff ? "OFF" : (allDef ? "DEF" : "SPLIT"));
            if (_spaceTorpDefBg != null)
                _spaceTorpDefBg.color = (!hullWrecked && allDef) ? new Color(0.14f, 0.56f, 0.44f) : new Color(0.16f, 0.44f, 0.58f);
            if (_spaceLaserOffSlotBg != null)
                _spaceLaserOffSlotBg.color = (!hullWrecked && allOff) ? new Color(0.76f, 0.28f, 0.16f) : new Color(0.52f, 0.24f, 0.18f);
            if (_spaceLaserDefSlotBg != null)
                _spaceLaserDefSlotBg.color = (!hullWrecked && allDef) ? new Color(0.14f, 0.54f, 0.68f) : new Color(0.18f, 0.38f, 0.50f);
            if (_spaceLaserOffSlotLabel != null)
                _spaceLaserOffSlotLabel.text = laserPosture.TotalLasers > 0 ? $"[6] LASER OFF ({laserPosture.OffenseCount})" : "[6] LASER OFFENSE";
            if (_spaceLaserDefSlotLabel != null)
                _spaceLaserDefSlotLabel.text = laserPosture.TotalLasers > 0 ? $"[7] LASER DEF ({laserPosture.DefenseCount})" : "[7] LASER DEFENSE";
            var pdcInv = TacSimSpaceCombatTactics.SummarizePointDefenseInventory(mounts);
            bool pdcAutoOn = string.Equals(_space.PdcModeLabel, "AUTO", StringComparison.OrdinalIgnoreCase);
            if (_spacePdcAutoSlotBg != null)
                _spacePdcAutoSlotBg.color = (!hullWrecked && pdcAutoOn) ? new Color(0.14f, 0.54f, 0.44f) : new Color(0.22f, 0.34f, 0.42f);
            if (_spaceTorpAutoBg != null)
                _spaceTorpAutoBg.color = (!hullWrecked && pdcAutoOn) ? new Color(0.14f, 0.54f, 0.44f) : new Color(0.20f, 0.36f, 0.48f);
            if (_spacePdcAutoSlotLabel != null)
            {
                string pdcBase = pdcAutoOn
                    ? "[8] PDC AUTO [ON]"
                    : "[8] PDC AUTO";
                _spacePdcAutoSlotLabel.text = pdcInv.HasPointDefense && !string.IsNullOrEmpty(pdcInv.BadgeLabel)
                    ? $"{pdcBase} ({pdcInv.BadgeLabel})"
                    : pdcBase;
            }

            var torpInv = TacSimSpaceCombatTactics.SummarizeTorpedoInventory(mounts);
            var spinalInv = TacSimSpaceCombatTactics.SummarizeSpinalInventory(mounts);
            if (_spaceRailgunSlotLabel != null)
            {
                _spaceRailgunSlotLabel.text = spinalInv.HasSpinal && !string.IsNullOrEmpty(spinalInv.BadgeLabel)
                    ? $"[4] RAILGUN ({spinalInv.BadgeLabel})"
                    : "[4] RAILGUN";
            }
            if (_spaceTorpedoSlotLabel != null)
            {
                string torpSuffix = !string.IsNullOrEmpty(torpInv.StatusSuffix) ? $" · {torpInv.StatusSuffix}" : string.Empty;
                string torpBadge = torpInv.IsDry
                    ? "DRY"
                    : (torpInv.HasMagazineCount
                        ? (torpInv.TotalRoundsMax > 0 ? $"{torpInv.TotalRounds}/{torpInv.TotalRoundsMax}{torpSuffix}" : $"{torpInv.TotalRounds}{torpSuffix}")
                        : torpInv.StatusSuffix);
                _spaceTorpedoSlotLabel.text = torpInv.HasTubes && !string.IsNullOrEmpty(torpBadge)
                    ? $"[5] TORPEDO ({torpBadge})"
                    : "[5] TORPEDO";
            }
            if (torpInv.HasMagazineCount && torpInv.TotalRounds > 0 && _spaceTorpedoSalvoCount > torpInv.TotalRounds)
                _spaceTorpedoSalvoCount = torpInv.TotalRounds >= 2 ? 2 : 1;
            if (_spaceSalvoToggleLabel != null)
                _spaceSalvoToggleLabel.text = TacSimSpaceCombatTactics.FormatSalvoToggleLabel(_spaceTorpedoSalvoCount, torpInv);
            if (_spaceSalvoToggleBtn != null)
            {
                _spaceSalvoToggleBtn.interactable = !torpInv.IsDry && (!torpInv.HasMagazineCount || torpInv.TotalRounds > 1);
                var salvoImg = _spaceSalvoToggleBtn.GetComponent<Image>();
                if (salvoImg != null)
                {
                    salvoImg.color = (hullWrecked || torpInv.IsDry)
                        ? new Color(0.46f, 0.14f, 0.14f)
                        : (torpInv.IsLow ? new Color(0.56f, 0.34f, 0.10f) : new Color(0.48f, 0.28f, 0.14f));
                }
            }
            int aimBrg = 0;
            int aimPit = 0;
            bool hasAim = canTurn && _space.TryGetLockedContactBearingPitchDeg(out aimBrg, out aimPit);
            bool aimAligned = hasAim && TacSimSpaceCombatTactics.ComputeProgradeAngleDeg(_space.ShipYawDeg, _space.ShipPitchDeg, aimBrg, aimPit) <= 5;
            IsSpaceAimNoseAligned = aimAligned;
            if (_spaceAimNoseBtn != null)
            {
                var aimImg = _spaceAimNoseBtn.GetComponent<Image>();
                if (aimImg != null)
                    aimImg.color = aimAligned ? new Color(0.14f, 0.56f, 0.38f) : new Color(0.18f, 0.42f, 0.56f);
            }
            if (_spaceAimNoseLabel != null)
                _spaceAimNoseLabel.text = hasAim ? $"AIM {aimBrg:000}° {(aimPit >= 0 ? "+" : "")}{aimPit}°" : "AIM NOSE";
            var alphaSummary = TacSimSpaceCombatTactics.EvaluateSpaceAlphaStrike(mounts, activeLockId, _spaceTorpedoSalvoCount);
            if (_spaceAlphaStrikeLabel != null)
            {
                _spaceAlphaStrikeLabel.text = hullWrecked
                    ? "HULL WRECKED"
                    : (dockingActiveEarly
                        ? "DOCKING"
                        : (lockIsNonThreatForAlpha
                            ? (lockIsDerelictForAlpha ? "HULK LOCKED" : (lockIsNeutralForAlpha ? "NEUTRAL LOCKED" : "ALLY LOCKED"))
                            : alphaSummary.ButtonLabel));
            }
            if (_spaceNextHostileBtn != null)
            {
                string nextFoeId = TacSimSpaceCombatTactics.PickNextSpaceHostileId(_space.RadarBlips, activeLockId, +1);
                bool hasNextFoe = SpaceOrder("+tac/lock").Interactable && !string.IsNullOrEmpty(nextFoeId)
                                  && !string.Equals(nextFoeId, activeLockId, StringComparison.OrdinalIgnoreCase);
                if (_spaceNextHostileLabel != null)
                {
                    string shortNext = hasNextFoe && nextFoeId.Length > 8 ? nextFoeId.Substring(0, 8) : nextFoeId;
                    _spaceNextHostileLabel.text = hasNextFoe ? $"NEXT {shortNext.ToUpperInvariant()}" : "NEXT FOE";
                }
            }
            bool hasAnyHostileContact = _space.TryGetNearestHostileContactId(out string nearestHostileId);
            bool hasAnyDerelictContact = _space.TryGetNearestDerelictContact(out string nearestDerelictId, out _, out _);
            bool nearestFoeLocked = hasAnyHostileContact && !string.IsNullOrEmpty(activeLockId) &&
                string.Equals(nearestHostileId, activeLockId, StringComparison.OrdinalIgnoreCase);
            bool nearestHulkLocked = hasAnyDerelictContact && !string.IsNullOrEmpty(activeLockId) &&
                string.Equals(nearestDerelictId, activeLockId, StringComparison.OrdinalIgnoreCase);
            IsSpaceNearestFoeLockedSnapshot = nearestFoeLocked;
            IsSpaceNearestHulkLockedSnapshot = nearestHulkLocked;
            bool dockingActive = dockingActiveEarly;
            if (_spaceLockFoeBg != null)
                _spaceLockFoeBg.color = (!hullWrecked && nearestFoeLocked) ? new Color(0.14f, 0.56f, 0.42f) : new Color(0.54f, 0.18f, 0.20f);
            if (_spaceLockHulkBg != null)
                _spaceLockHulkBg.color = (!hullWrecked && nearestHulkLocked) ? new Color(0.14f, 0.58f, 0.44f) : new Color(0.14f, 0.42f, 0.36f);
            if (_spaceDockLabel != null) _spaceDockLabel.text = dockingActive ? "ABORT DOCK" : "DOCK TGT";
            if (_spaceDockBg != null) _spaceDockBg.color = dockingActive ? new Color(0.68f, 0.20f, 0.18f) : new Color(0.16f, 0.36f, 0.52f);
            RefreshSpaceLogLockVisual();

            string bestMountId = (hullWrecked || dockingActive)
                ? string.Empty
                : TacSimSpaceCombatTactics.PickBestReadySpaceMountId(mounts, hasLock && !lockIsNonThreatForAlpha);
            int shown = Mathf.Min(mounts.Count, _spaceMountRowPool.Count);
            for (int i = 0; i < shown; i++)
            {
                var m = mounts[i];
                var slot = _spaceMountRowPool[i];
                bool isBest = !string.IsNullOrEmpty(bestMountId) &&
                              string.Equals(m.Id, bestMountId, StringComparison.OrdinalIgnoreCase);
                bool isOffensiveFire =
                    !string.Equals(m.Family, "point_defence", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(m.Mode, "defense", StringComparison.OrdinalIgnoreCase);
                slot.Label.text = FormatSpaceMountRowSummary(
                    m,
                    isBest,
                    suppressAtLockEffect: hullWrecked || (isOffensiveFire && (lockIsNonThreatForAlpha || dockingActive)),
                    hullWrecked: hullWrecked);
                slot.BoundPrimaryCmd = TacSimSpaceCombatTactics.BuildMountPrimaryCommand(m, activeLockId, _spaceTorpedoSalvoCount);
                slot.BoundModeCmd = TacSimSpaceCombatTactics.BuildLaserModeToggleCommand(m);
                if (slot.ModeToggleButton != null)
                {
                    bool showToggle = !string.IsNullOrEmpty(slot.BoundModeCmd);
                    slot.ModeToggleButton.gameObject.SetActive(showToggle);
                    if (showToggle && slot.ModeToggleLabel != null)
                        slot.ModeToggleLabel.text = string.Equals(m.Mode, "defense", StringComparison.OrdinalIgnoreCase) ? "TO OFF" : "TO DEF";
                }
                slot.Background.color = (hullWrecked || m.State == "down" || m.State == "empty" || m.Rounds == 0)
                    ? new Color(0.26f, 0.12f, 0.14f, 0.90f)
                    : (isBest
                        ? new Color(0.14f, 0.28f, 0.16f, 0.94f)
                        : (!dockingActive && m.State == "ready" && m.Mode != "defense"
                            ? new Color(0.08f, 0.22f, 0.18f, 0.90f)
                            : new Color(0.09f, 0.16f, 0.24f, 0.90f)));
                if (slot.MagBarTrack != null)
                {
                    float magFrac = TacSimSpaceCombatTactics.ComputeMountMagazineFraction(m);
                    bool showMag = magFrac >= 0f;
                    slot.MagBarTrack.SetActive(showMag);
                    if (showMag && slot.MagBarFillRect != null && slot.MagBarFill != null)
                    {
                        slot.MagBarFillRect.anchorMax = new Vector2(Mathf.Clamp01(magFrac), 1f);
                        slot.MagBarFill.color = magFrac <= 0.001f
                            ? new Color(0.92f, 0.28f, 0.28f, 0.95f)
                            : (magFrac <= 0.30f
                                ? new Color(0.96f, 0.64f, 0.14f, 0.95f)
                                : new Color(0.22f, 0.76f, 0.96f, 0.95f));
                    }
                }
                if (slot.CooldownTrack != null)
                {
                    int refMs = 0;
                    if (!string.IsNullOrEmpty(m.Id))
                    {
                        if (!hullWrecked && m.Rounds != 0 && string.Equals(m.State, "cycling", StringComparison.OrdinalIgnoreCase) && m.ReadyInMs > 0)
                        {
                            if (!_spaceMountMaxCooldownMs.TryGetValue(m.Id, out refMs) || m.ReadyInMs > refMs)
                            {
                                refMs = m.ReadyInMs;
                                _spaceMountMaxCooldownMs[m.Id] = refMs;
                            }
                        }
                        else
                        {
                            _spaceMountMaxCooldownMs.Remove(m.Id);
                        }
                    }
                    float cdFrac = hullWrecked ? -1f : TacSimSpaceCombatTactics.ComputeMountCooldownFraction(m, refMs);
                    bool showCd = !hullWrecked && cdFrac >= 0f;
                    slot.CooldownTrack.SetActive(showCd);
                    if (showCd && slot.CooldownFillRect != null)
                        slot.CooldownFillRect.anchorMax = new Vector2(Mathf.Clamp01(cdFrac), 1f);
                }
                if (!slot.Root.activeSelf) slot.Root.SetActive(true);
            }
            for (int i = shown; i < _spaceMountRowPool.Count; i++)
            {
                _spaceMountRowPool[i].BoundPrimaryCmd = string.Empty;
                _spaceMountRowPool[i].BoundModeCmd = string.Empty;
                if (_spaceMountRowPool[i].Root.activeSelf)
                    _spaceMountRowPool[i].Root.SetActive(false);
            }

            RefreshSpaceOrderButtons();
            // Wave 203: Drive live readiness badges & cooldown fill sweeps on Space Helm `[3]`–`[5]` weapon slots
            ApplySpaceMountToActionSlot(mounts, "laser", 2, hullWrecked, dockingActive);
            ApplySpaceMountToActionSlot(mounts, "spinal", 3, hullWrecked, dockingActive);
            ApplySpaceMountToActionSlot(mounts, "tubes", 4, hullWrecked, dockingActive);
        }

        private void ApplySpaceMountToActionSlot(
            IReadOnlyList<SpaceMountTelemetry> mounts,
            string family,
            int slotIndex,
            bool hullWrecked = false,
            bool dockingActive = false)
        {
            SpaceMountTelemetry match = null;
            int bestRank = -1;
            int bestReadyMs = int.MaxValue;
            bool isLaserFamily = string.Equals(family, "laser", StringComparison.OrdinalIgnoreCase);

            for (int i = 0; i < mounts.Count; i++)
            {
                var cand = mounts[i];
                if (cand == null || !string.Equals(cand.Family, family, StringComparison.OrdinalIgnoreCase))
                    continue;
                string cst = (cand.State ?? string.Empty).Trim().ToLowerInvariant();
                bool cDef = isLaserFamily && string.Equals(cand.Mode, "defense", StringComparison.OrdinalIgnoreCase);
                bool cDry = cst == "empty" || cand.Rounds == 0;
                int rank;
                if (cst == "down") rank = 0;
                else if (cDry) rank = 1;
                else if (cDef) rank = 2;
                else if (cst == "past_reach") rank = 3;
                else if (cst == "too_hot") rank = 4;
                else if (cst == "cycling") rank = 5;
                else if (cst == "ready") rank = 6;
                else rank = 3;

                if (match == null || rank > bestRank || (rank == 5 && bestRank == 5 && cand.ReadyInMs < bestReadyMs))
                {
                    match = cand;
                    bestRank = rank;
                    bestReadyMs = cand.ReadyInMs;
                }
            }
            if (match == null)
            {
                SetOverlaySlotStatus("Space Helm", slotIndex, string.Empty, 0f);
                return;
            }
            if (hullWrecked)
            {
                SetOverlaySlotStatus("Space Helm", slotIndex, "Down", 1f, new Color(0.95f, 0.32f, 0.32f, 0.96f));
                return;
            }
            string st = (match.State ?? string.Empty).Trim().ToLowerInvariant();
            bool isDefenseLaser = isLaserFamily && string.Equals(match.Mode, "defense", StringComparison.OrdinalIgnoreCase);
            if (st == "down")
            {
                SetOverlaySlotStatus("Space Helm", slotIndex, "Down", 1f, new Color(0.95f, 0.32f, 0.32f, 0.96f));
            }
            else if (st == "empty" || match.Rounds == 0)
            {
                SetOverlaySlotStatus("Space Helm", slotIndex, "Empty", 1f, new Color(1f, 0.42f, 0.34f, 0.96f));
            }
            else if (isDefenseLaser)
            {
                SetOverlaySlotStatus("Space Helm", slotIndex, "PDC", 0f, new Color(0.45f, 0.88f, 1f, 0.96f));
            }
            else if (dockingActive)
            {
                SetOverlaySlotStatus("Space Helm", slotIndex, "Dock", 0f, new Color(0.58f, 0.72f, 0.84f, 0.90f));
            }
            else if (st == "ready")
            {
                string badge = match.Rounds > 0 ? $"{match.Rounds} rds" : "Ready";
                SetOverlaySlotStatus("Space Helm", slotIndex, badge, 0f, new Color(0.45f, 1f, 0.72f, 0.96f));
            }
            else if (st == "cycling")
            {
                int sec = Mathf.Max(1, Mathf.CeilToInt(match.ReadyInMs / 1000f));
                float frac = Mathf.Clamp01(match.ReadyInMs / 12000f);
                SetOverlaySlotStatus("Space Helm", slotIndex, $"{sec}s", frac, new Color(1f, 0.78f, 0.34f, 0.96f));
            }
            else if (st == "too_hot")
            {
                SetOverlaySlotStatus("Space Helm", slotIndex, "Hot", 1f, new Color(1f, 0.42f, 0.34f, 0.96f));
            }
            else if (st == "past_reach")
            {
                SetOverlaySlotStatus("Space Helm", slotIndex, "Range", 0.5f, new Color(1f, 0.84f, 0.42f, 0.96f));
            }
            else
            {
                SetOverlaySlotStatus("Space Helm", slotIndex, string.Empty, 0f);
            }
        }

        // ---- Small uGUI Helpers ----

        private Transform CreateRow(Transform parent, string name, float yMin, float yMax)
        {
            var p = CreatePanel(parent, name, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(20f, yMin), new Vector2(-20f, yMax), Color.clear);
            var hlg = p.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 8f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            return p.transform;
        }

        private static void HighlightPillGroup(List<Image> imgs, int selectedIdx, Color activeCol)
        {
            for (int i = 0; i < imgs.Count; i++)
            {
                if (imgs[i] == null) continue;
                imgs[i].color = i == selectedIdx ? activeCol : new Color(0.13f, 0.23f, 0.33f, 0.92f);
            }
        }

        private static GameObject CreatePanel(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax, Color bg)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            SetRect(go.GetComponent<RectTransform>(), anchorMin, anchorMax, offsetMin, offsetMax);
            var img = go.GetComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(img, bg);
            return go;
        }

        private Text CreateTxt(Transform parent, string content, int size, FontStyle style, TextAnchor align, Color color)
        {
            var t = TacSimFonts.CreateText(parent, "Txt", _font, content, size, style, align, color);
            t.supportRichText = false;
            t.raycastTarget = false;
            return t;
        }

        private Button CreateBtn(Transform parent, string label, Color bg, Action onClick)
        {
            var go = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            var btn = go.GetComponent<Button>();
            TacSimUiTheme.ApplyButtonChrome(img, btn, bg, tintViaColorBlock: false);
            btn.onClick.AddListener(() => onClick?.Invoke());

            var txt = CreateTxt(go.transform, label, 12, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 2f), new Vector2(-4f, -2f));
            return btn;
        }

        private void CreateStancePill(Transform parent, string stanceTitle, Color bg, Color fg)
        {
            var go = new GameObject("StancePill_" + stanceTitle, typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            TacSimUiTheme.ApplySlotChrome(img, bg);
            img.raycastTarget = false;
            var le = go.GetComponent<LayoutElement>();
            le.minWidth = 88f;
            le.preferredWidth = 98f;
            le.flexibleWidth = 0f;
            var txt = CreateTxt(go.transform, stanceTitle, 10, FontStyle.Bold, TextAnchor.MiddleCenter, fg);
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 1f), new Vector2(-4f, -1f));
        }

        private List<OverlaySlotChrome> ResolveSlotChromeList(string context)
        {
            if (context == "Space Helm") return _spaceHelmSlotChrome;
            if (context == "Ground Combat") return _arenaSlotChrome;
            return null;
        }

        public void SetOverlaySlotStatus(string context, int slotIndex, string statusBadge, float cooldownFrac = 0f, Color? tint = null)
        {
            var list = ResolveSlotChromeList(context);
            if (list == null || slotIndex < 0 || slotIndex >= list.Count) return;
            var chrome = list[slotIndex];
            string cleanBadge = statusBadge ?? string.Empty;
            float clampedFrac = Mathf.Clamp01(cooldownFrac);
            chrome.LastStatusBadge = cleanBadge;
            chrome.LastCooldownFrac = clampedFrac;
            if (chrome.StatusBadgeText != null)
            {
                chrome.StatusBadgeText.text = cleanBadge;
                chrome.StatusBadgeText.gameObject.SetActive(!string.IsNullOrEmpty(cleanBadge));
                if (tint.HasValue) chrome.StatusBadgeText.color = tint.Value;
            }
            if (chrome.CooldownSweepRect != null && chrome.CooldownSweepImage != null)
            {
                chrome.CooldownSweepRect.anchorMax = new Vector2(clampedFrac, 0f);
                chrome.CooldownSweepImage.gameObject.SetActive(clampedFrac > 0.01f);
                if (tint.HasValue) chrome.CooldownSweepImage.color = tint.Value;
            }
        }

        public string GetOverlaySlotStatusBadge(string context, int slotIndex)
        {
            var list = ResolveSlotChromeList(context);
            if (list == null || slotIndex < 0 || slotIndex >= list.Count) return string.Empty;
            return list[slotIndex].LastStatusBadge;
        }

        public float GetOverlaySlotCooldownFrac(string context, int slotIndex)
        {
            var list = ResolveSlotChromeList(context);
            if (list == null || slotIndex < 0 || slotIndex >= list.Count) return 0f;
            return list[slotIndex].LastCooldownFrac;
        }

        private Button RegisterOverlayActionSlot(
            Transform parent,
            List<Action> slotActions,
            List<string> slotLabels,
            int slotNumber,
            string label,
            Color bg,
            Action onClick)
        {
            var btn = CreateBtn(parent, label, bg, onClick);
            slotActions.Add(onClick);
            slotLabels.Add(label);
            var number = AttachSlotKeycapBadge(btn, slotNumber, new Color(0.58f, 0.92f, 1f, 0.95f));
            // The number and the state stand in a line of their own over the words.
            btn.GetComponentInChildren<Text>().rectTransform.offsetMax = new Vector2(-4f, -11f);

            var chrome = new OverlaySlotChrome { Button = btn, Number = number };
            var pip = CreateTxt(btn.transform, string.Empty, 9, FontStyle.Bold, TextAnchor.UpperRight, new Color(0.52f, 0.98f, 0.74f, 0.96f));
            SetRect(pip.rectTransform, new Vector2(0.35f, 1f), new Vector2(1f, 1f), new Vector2(0f, -13f), new Vector2(-4f, -1f));
            pip.gameObject.SetActive(false);
            chrome.StatusBadgeText = pip;

            var sweepGo = new GameObject("CooldownSweep", typeof(RectTransform), typeof(Image));
            sweepGo.transform.SetParent(btn.transform, false);
            var srt = sweepGo.GetComponent<RectTransform>();
            srt.anchorMin = new Vector2(0f, 0f);
            srt.anchorMax = new Vector2(0f, 0f);
            srt.offsetMin = new Vector2(2f, 1f);
            srt.offsetMax = new Vector2(-2f, 4f);
            var simg = sweepGo.GetComponent<Image>();
            TacSimUiTheme.ApplyBarFillChrome(simg, new Color(1f, 0.78f, 0.34f, 0.92f));
            simg.raycastTarget = false;
            sweepGo.SetActive(false);
            chrome.CooldownSweepImage = simg;
            chrome.CooldownSweepRect = srt;

            if (ReferenceEquals(slotActions, _spaceHelmSlotActions))
                _spaceHelmSlotChrome.Add(chrome);
            else if (ReferenceEquals(slotActions, _arenaSlotActions))
                _arenaSlotChrome.Add(chrome);

            return btn;
        }

        /// <summary>Lets a text have smaller letters where its place is too small for it.</summary>
        private static void Shrinks(Text text, int smallest)
        {
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = smallest;
            text.resizeTextMaxSize = text.fontSize;
        }

        private Text AttachSlotKeycapBadge(Button btn, int slotNumber, Color badgeColor)
        {
            if (btn == null || slotNumber < 1 || slotNumber > 9) return null;
            var badge = CreateTxt(btn.transform, slotNumber.ToString(), 10, FontStyle.Bold, TextAnchor.UpperLeft, badgeColor);
            SetRect(badge.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(4f, -15f), new Vector2(18f, -1f));
            return badge;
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
