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
    /// <summary>The screen of a fight on the ground as it is until the new one stands (<see cref="TacSimMissionOverlays"/>).</summary>
    public sealed partial class TacSimMissionOverlays
    {
        private Image _mobRevBg;
        private Image _mobHalfBg;
        private Image _mobMaxBg;
        private Image _mobHdgNBg;
        private Image _mobHdgEBg;
        private Image _mobHdgSBg;
        private Image _mobHdgWBg;
        private Image _mobFlkLBg;
        private Image _mobFlkRBg;
        private Image _mobBreakBg;
        private Image _mobAngleBg;
        private Image _mobDriveOffBg;
        private Text _mobDriveOffLabel;
        private Button _mobAmbushBtn;
        private Image _mobAmbushBg;
        private Button _mobAssaultBtn;
        private Image _mobAssaultBg;
        private Button _squadEngageBtn;
        private Image _squadEngageBg;
        private Image _squadAdvanceBg;
        private Button _squadHoldBtn;
        private Image _squadHoldBg;
        private Button _squadScreenBtn;
        private Image _squadScreenBg;
        private Button _squadWithdrawBtn;
        private Image _squadWithdrawBg;
        private Button _squadSupportBtn;
        private Image _squadSupportBg;
        private Button _squadReleaseBtn;
        public string ArenaFireButtonLabelSnapshot => _fireBtnLabel != null ? _fireBtnLabel.text : string.Empty;
        public string ArenaWeaponTextSnapshot => _arenaWeaponText != null ? _arenaWeaponText.text : string.Empty;
        public bool IsAutoFireOddsArmedHighlight { get; private set; }
        public bool IsArenaInterceptingLockedTarget { get; private set; }
        public string TargetInterceptButtonLabelSnapshot => _targetInterceptLabel != null ? _targetInterceptLabel.text : string.Empty;
        public string ArenaBestWeaponSlotIdSnapshot { get; private set; } = string.Empty;
        public string ArenaWeaponReadoutSnapshot => _arenaWeaponText != null ? _arenaWeaponText.text : string.Empty;
        public string ArenaReceiverJammingSnapshot { get; private set; } = string.Empty;
        public string ArenaObjectiveStatusSnapshot { get; private set; } = string.Empty;
        public bool IsArenaStartupInteractable => _arenaStartupBtn != null && _arenaStartupBtn.interactable;
        public bool IsArenaAllStopActiveSnapshot { get; private set; }
        public bool IsArenaAllStopInteractable => _arenaAllStopBtn != null && _arenaAllStopBtn.interactable;
        public bool IsArenaSpeedPresetsInteractable => _mobMaxBtn != null && _mobMaxBtn.interactable;
        public bool IsArenaHeadingPresetsInteractable => _mobHdgNBtn != null && _mobHdgNBtn.interactable;
        public bool IsArenaTacticalManeuversInteractable => _mobFlkLBtn != null && _mobFlkLBtn.interactable;
        public string ArenaWeaponsFreeLabelSnapshot => _arenaWeaponsFreeLabel != null ? _arenaWeaponsFreeLabel.text : string.Empty;
        public string ArenaEmconLabelSnapshot => _emconBtnLabel != null ? _emconBtnLabel.text : string.Empty;
        public bool IsArenaEmconInteractable => _emconBtn != null && _emconBtn.interactable;
        public bool IsArenaScanInteractable => _arenaScanBtn != null && _arenaScanBtn.interactable;
        public bool IsArenaWeaponsFreeInteractable => _arenaHelmWeaponsFreeBtn != null && _arenaHelmWeaponsFreeBtn.interactable;
        public bool IsArenaFacingLockedTarget { get; private set; }
        public bool IsArenaArmorAngledSnapshot { get; private set; }
        public string ActiveArenaManeuverAspectSnapshot { get; private set; } = string.Empty;
        public string ActiveArenaSpeedPresetSnapshot { get; private set; } = string.Empty;
        public string ActiveArenaHeadingPresetSnapshot { get; private set; } = string.Empty;
        public string ActiveArenaDriveSnapshot { get; private set; } = string.Empty;
        public string ActiveArenaStancePresetSnapshot { get; private set; } = string.Empty;
        public string ActiveArenaSquadOrderSnapshot { get; private set; } = string.Empty;
        public string ArenaVolleyButtonLabelSnapshot => _hullVolleyLabel != null ? _hullVolleyLabel.text : string.Empty;
        public string TargetFireBestButtonLabelSnapshot => _targetFireBestLabel != null ? _targetFireBestLabel.text : string.Empty;
        public bool IsTargetFireBestInteractable => _targetFireBestBtn != null && _targetFireBestBtn.interactable;
        public bool IsTargetVolleyInteractable => _targetVolleyBtn != null && _targetVolleyBtn.interactable;
        public string BoundTargetBestWeaponIdSnapshot => _boundTargetBestWeaponId;
        public bool IsArenaFireMainInteractable => _fireMainBtn != null && _fireMainBtn.interactable;
        public bool IsArenaVolleyInteractable => _hullVolleyBtn != null && _hullVolleyBtn.interactable;
        public bool IsArenaSquadEngageInteractable => _squadEngageBtn != null && _squadEngageBtn.interactable;
        public bool IsArenaSquadAdvanceInteractable => _advanceBtn != null && _advanceBtn.interactable;
        public bool IsArenaSquadHoldInteractable => _squadHoldBtn != null && _squadHoldBtn.interactable;
        public bool IsArenaSquadScreenInteractable => _squadScreenBtn != null && _squadScreenBtn.interactable;
        public bool IsArenaSquadWithdrawInteractable => _squadWithdrawBtn != null && _squadWithdrawBtn.interactable;
        public bool IsArenaSquadSupportInteractable => _squadSupportBtn != null && _squadSupportBtn.interactable;
        public bool IsArenaSquadReleaseInteractable => _squadReleaseBtn != null && _squadReleaseBtn.interactable;
        public bool IsArenaTargetSquadEngageInteractable => _targetEngageBtn != null && _targetEngageBtn.interactable;
        public bool IsDetachmentAllOrderInteractable =>
            _detachmentSlotPool.Count > 0 && _detachmentSlotPool[0].Button != null && _detachmentSlotPool[0].Button.interactable;
        public bool IsArenaVolleyOverheatRisk { get; private set; }
        public bool TriggerGroundStancePreset(string preset)
        {
            if (_arena?.State?.IsWreck == true) return false;
            if (string.Equals(preset?.Trim(), "assault", StringComparison.OrdinalIgnoreCase) &&
                _arena != null &&
                (_arena.State == null || _arena.IsPowerNotOnline || !_arena.State.Armed || _arena.AreAllArenaWeaponsDry()))
            {
                return false;
            }
            bool hasEcm = _arena?.State == null || !_arena.State.EcmExplicitlyAbsent;
            bool canMove = _arena?.State == null || (!_arena.State.Immobile && !_arena.IsPowerNotOnline);
            var cmds = TacSimGroundCombatTactics.BuildGroundStancePresetCommands(preset, hasEcm, canMove);
            if (cmds == null || cmds.Length == 0) return false;
            for (int i = 0; i < cmds.Length; i++)
                OnArenaCockpitVerbRequested?.Invoke(cmds[i]);
            return true;
        }
        public bool IsArenaAutoRulesInteractableForTests =>
            _autoLockRuleBtn != null && _autoLockRuleBtn.interactable &&
            _autoFireRuleBtn != null && _autoFireRuleBtn.interactable &&
            _autoFireOddsBtn != null && _autoFireOddsBtn.interactable;
        public bool IsArenaHeadingNorthInteractableForTests => _mobHdgNBtn != null && _mobHdgNBtn.interactable;
        public bool IsArenaFlankLeftInteractableForTests => _mobFlkLBtn != null && _mobFlkLBtn.interactable;
        public bool IsArenaEvadeBreakInteractableForTests => _mobEvadeBtn != null && _mobEvadeBtn.interactable;
        public bool IsArenaAngleArmorInteractableForTests => _mobAngleBtn != null && _mobAngleBtn.interactable;
        public bool IsArenaFireMainInteractableForTests => _fireMainBtn != null && _fireMainBtn.interactable;
        public bool IsArenaTargetFaceInteractableForTests => _targetFaceBtn != null && _targetFaceBtn.interactable;
        public bool IsArenaTargetInterceptInteractableForTests => _targetInterceptBtn != null && _targetInterceptBtn.interactable;
        public bool IsArenaKeySpotInteractableForTests(int index) =>
            index >= 0 && index < _keySpotDriveButtons.Count &&
            _keySpotDriveButtons[index].Btn != null && _keySpotDriveButtons[index].Btn.interactable;

        private static bool IsArenaPowerOff(ArenaCockpitState s)
        {
            if (s == null || string.IsNullOrWhiteSpace(s.Power)) return false;
            return string.Equals(s.Power, "off", StringComparison.OrdinalIgnoreCase)
                || string.Equals(s.Power, "offline", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsArenaPowerStarting(ArenaCockpitState s)
        {
            return s != null && string.Equals(s.Power, "starting", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsArenaPowerNotOnline(ArenaCockpitState s)
        {
            return IsArenaPowerOff(s) || IsArenaPowerStarting(s);
        }
        public bool IsArenaActionBarActive => _arenaBattleHudRoot != null && _arenaBattleHudRoot.activeSelf;

        public bool TriggerArenaActionSlot(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= _arenaSlotActions.Count) return false;
            if (slotIndex < _arenaSlotChrome.Count && _arenaSlotChrome[slotIndex].Button != null && !_arenaSlotChrome[slotIndex].Button.interactable)
                return false;
            _arenaSlotActions[slotIndex]?.Invoke();
            return true;
        }

        // OOC Arena Active 3D Battlefield Cockpit HUD (with Pooled Contact Rows!)
        private GameObject _arenaBattleHudRoot;
        private Text _arenaScoreboardText;
        private GameObject _arenaShipSimBannerPanel;
        private Text _arenaShipSimBannerText;
        private GameObject _arenaCriticalAlertBar;
        private RectTransform _arenaCriticalAlertRect;
        private Text _arenaCriticalAlertText;
        private Button _arenaVentBtn;
        private Button _arenaAlertStartupBtn;
        private Button _arenaWeaponsFreeBtn;
        private Button _arenaAlertRescanBtn;
        private string _boundAlertRescanDesig = string.Empty;
        private Button _arenaAlertNextTargetBtn;
        private Text _arenaAlertNextTargetLabel;
        private string _boundAlertNextTargetDesig = string.Empty;
        private Text _arenaBannerText;
        private Text _arenaOwnArmorText;
        private Text _arenaWeaponText;
        private Image _arenaHeatCurrentFill;
        private Image _arenaHeatVolleyFill;
        private Text _arenaHeatBarLabel;
        private RawImage _arenaArmorDollImg;
        private Texture2D _arenaArmorDollTex;
        private Color32[] _arenaArmorDollPixels;
        private string _lastArmorDollSignature = string.Empty;
        private Button _fireMainBtn;
        private Text _fireBtnLabel;
        private Button _hullVolleyBtn;
        private Image _hullVolleyBg;
        private Text _hullVolleyLabel;
        private Button _mobRevBtn;
        private Button _mobHalfBtn;
        private Button _mobMaxBtn;
        private Button _mobHdgNBtn;
        private Button _mobHdgEBtn;
        private Button _mobHdgSBtn;
        private Button _mobHdgWBtn;
        private Button _mobFlkLBtn;
        private Button _mobFlkRBtn;
        private Button _mobBreakBtn;
        private Button _mobEvadeBtn;
        private Button _mobAngleBtn;
        private Button _mobDriveHoldBtn;
        private Button _mobDriveOffBtn;
        private Button _arenaStartupBtn;
        private Image _arenaStartupBg;
        private Text _arenaStartupLabel;
        private Button _arenaAllStopBtn;
        private Image _arenaAllStopBg;
        private Button _arenaScanBtn;
        private Button _emconBtn;
        private Image _emconBtnBg;
        private Text _emconBtnLabel;
        private Button _arenaHelmWeaponsFreeBtn;
        private Image _arenaWeaponsFreeBg;
        private Text _arenaWeaponsFreeLabel;
        private Image _opticsBtnBg;
        private Text _opticsBtnLabel;
        private Button _advanceBtn;
        private Text _advanceBtnLabel;
        private string _selectedAdvanceSpot;
        private Transform _arenaContactsListRoot;
        private Transform _arenaKeySpotsRowRoot;
        private string _lastKeySpotsSignature = string.Empty;
        private readonly List<(Button Btn, Image Bg, string Letter)> _keySpotDriveButtons =
            new List<(Button, Image, string)>(4);

        public int KeySpotDriveButtonCount => _keySpotDriveButtons.Count;
        public bool GetKeySpotDriveInteractableForTests(int index) =>
            index >= 0 && index < _keySpotDriveButtons.Count && _keySpotDriveButtons[index].Btn != null && _keySpotDriveButtons[index].Btn.interactable;
        public bool GetKeySpotDriveActiveForTests(int index)
        {
            if (index < 0 || index >= _keySpotDriveButtons.Count || _arena?.State == null) return false;
            var s = _arena.State;
            return !s.IsWreck && !s.Immobile && !IsArenaPowerNotOnline(s) &&
                   IsDrivingToKeySpot(s, _keySpotDriveButtons[index].Letter);
        }

        /// <summary>The drive's goal is a cell, so a named spot is compared by its cell.</summary>
        private bool IsDrivingToKeySpot(ArenaCockpitState s, string letter)
        {
            var spots = _arena?.TerrainGrid?.KeySpots;
            if (spots == null || !s.HasMotorGoalCell || !string.IsNullOrEmpty(s.MotorOutcome)) return false;
            for (int i = 0; i < spots.Count; i++)
            {
                if (string.Equals(spots[i].Letter, letter, StringComparison.OrdinalIgnoreCase))
                    return spots[i].CellX == s.MotorGoalCellX && spots[i].CellY == s.MotorGoalCellY;
            }
            return false;
        }

        public bool ClickKeySpotDriveForTests(int index)
        {
            if (index < 0 || index >= _keySpotDriveButtons.Count || _keySpotDriveButtons[index].Btn == null) return false;
            if (!_keySpotDriveButtons[index].Btn.interactable) return false;
            _keySpotDriveButtons[index].Btn.onClick.Invoke();
            return true;
        }
        public bool IsArenaDriveHoldInteractable => _mobDriveHoldBtn != null && _mobDriveHoldBtn.interactable;

        // OOC Arena Detachment Squad Command & Incoming Order Banner (`arena.cockpit.detachment`)
        private RectTransform _mobilityBarRect;
        private GridLayoutGroup _mobilityGrid;
        private float _arenaBarsTop = 146f;
        private GameObject _detachmentBar;
        private GameObject _detachmentOrderRow;
        private Text _detachmentOrderText;
        private Button _detachmentWilcoBtn;
        private Image _detachmentWilcoBg;
        private Button _detachmentNegativeBtn;
        private Image _detachmentNegativeBg;
        private Text _detachmentInvalidText;

        private sealed class PooledDetachmentSlotButton
        {
            public GameObject Root;
            public Image Background;
            public Button Button;
            public Text Label;
            public string BoundPrefill;
        }

        private const int MaxPooledDetachmentButtons = 7; // [ALL] + slots 1..6
        private readonly List<PooledDetachmentSlotButton> _detachmentSlotPool = new List<PooledDetachmentSlotButton>(MaxPooledDetachmentButtons);

        private sealed class PooledContactRow
        {
            public GameObject Root;
            public Image Background;
            public Button Button;
            public Text Label;
            public string BoundDesignator;
            public bool CanLock;
        }

        private const int MaxPooledContactRows = 8;
        private readonly List<PooledContactRow> _contactRowPool = new List<PooledContactRow>(MaxPooledContactRows);
        private readonly List<ArenaContactState> _sortedContactsScratch = new List<ArenaContactState>(24);
        private Button _lockBestHostileBtn;
        private Text _lockBestHostileBtnLabel;
        private Button _faceThreatBtn;
        private Text _faceThreatBtnLabel;
        private int _boundFaceThreatBearing = -1;
        private Button _arenaContactFilterBtn;
        private Text _arenaContactFilterLabel;
        private int _arenaContactFilterMode; // 0 = All, 1 = Hostiles, 2 = Allies
        private string _bestHostileDesignator = string.Empty;
        public int ActiveArenaContactFilter => _arenaContactFilterMode;
        public string ArenaContactFilterLabelSnapshot => _arenaContactFilterLabel != null ? _arenaContactFilterLabel.text : string.Empty;
        public void CycleArenaContactFilter()
        {
            _arenaContactFilterMode = (_arenaContactFilterMode + 1) % 3;
            if (_arena?.State != null)
                UpdatePooledContactRows(_arena.State);
            else if (_arenaContactFilterLabel != null)
                _arenaContactFilterLabel.text = _arenaContactFilterMode == 1 ? "FOE" : (_arenaContactFilterMode == 2 ? "ALLY" : "ALL");
        }

        public string ArenaOwnArmorSnapshot => _arenaOwnArmorText != null ? _arenaOwnArmorText.text : string.Empty;
        public string ArenaWeaponSnapshot => _arenaWeaponText != null ? _arenaWeaponText.text : string.Empty;
        public string LockBestHostileButtonSnapshot => _lockBestHostileBtnLabel != null ? _lockBestHostileBtnLabel.text : string.Empty;
        public bool IsLockBestHostileInteractable => _lockBestHostileBtn != null && _lockBestHostileBtn.interactable;
        public bool ClickLockBestHostileForTests() => HandleLockBestHostileClick();
        public string GetArenaContactRowLabelForTests(int index)
        {
            if (index < 0 || index >= _contactRowPool.Count || _contactRowPool[index].Root == null || !_contactRowPool[index].Root.activeSelf)
                return string.Empty;
            return _contactRowPool[index].Label != null ? (_contactRowPool[index].Label.text ?? string.Empty) : string.Empty;
        }

        // OOC Arena Standing Auto-Lock / Auto-Fire Rules & Pooled Per-Weapon Fire Deck
        private Button _autoLockRuleBtn;
        private Image _autoLockRuleBg;
        private Text _autoLockRuleLabel;
        private Button _autoFireRuleBtn;
        private Image _autoFireRuleBg;
        private Text _autoFireRuleLabel;
        private Button _autoFireOddsBtn;
        private Image _autoFireOddsBg;
        private Text _autoFireOddsLabel;
        private int _autoFireOddsPct = 60;
        private static readonly int[] AutoFireOddsPresets = { 40, 60, 80 };

        private sealed class PooledWeaponSlotButton
        {
            public GameObject Root;
            public Button Button;
            public Image Background;
            public Image CooldownFill;
            public Text Label;
            public string BoundWeaponId;
            public float CooldownFillFrac = 1f;
        }

        private const int MaxPooledWeaponSlotButtons = 4;
        private readonly List<PooledWeaponSlotButton> _weaponSlotPool = new List<PooledWeaponSlotButton>(MaxPooledWeaponSlotButtons);
        private readonly Dictionary<string, int> _weaponMaxCooldownMs = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        // OOC Arena Locked Target Inspection Paper-Doll Card (`contacts[i].condition` + `scan_tables`)
        private GameObject _targetInspectCard;
        private Text _targetInspectText;
        private Button _targetFireBestBtn;
        private Text _targetFireBestLabel;
        private Button _targetVolleyBtn;
        private Text _targetVolleyLabel;
        private string _boundTargetBestWeaponId = string.Empty;
        private string[] _boundTargetVolleyCommands = Array.Empty<string>();
        private Button _targetScanBtn;
        private Button _targetFaceBtn;
        private Image _targetFaceBg;
        private Button _targetInterceptBtn;
        private Image _targetInterceptBg;
        private Text _targetInterceptLabel;
        private Button _targetEngageBtn;
        private Button _targetNextHostileBtn;
        private Text _targetNextHostileLabel;
        private RawImage _targetArmorDollImg;
        private Texture2D _targetArmorDollTex;
        private Color32[] _targetArmorDollPixels;
        private string _lastTargetDollSignature = string.Empty;

        public string ArenaHeatBarSnapshot => _arenaHeatBarLabel != null ? _arenaHeatBarLabel.text : string.Empty;
        public string ArenaTargetInspectSnapshot => _targetInspectText != null ? _targetInspectText.text : string.Empty;
        public bool ClickFireBestLockedTargetForTests()
        {
            if (_targetFireBestBtn == null || !_targetFireBestBtn.interactable) return false;
            HandleFireBestLockedTargetClick();
            return true;
        }
        public bool ClickVolleyLockedTargetForTests()
        {
            if (_targetVolleyBtn == null || !_targetVolleyBtn.interactable) return false;
            HandleVolleyLockedTargetClick();
            return true;
        }
        public bool ClickAngleArmorForTests()
        {
            if (_arena == null || _arena.State == null || _arena.State.IsWreck) return false;
            var adv = TacSimGroundCombatTactics.EvaluateOwnArmorAdvisory(_arena.State.Sections);
            int offset = adv.AngleOffsetDeg != 0 ? adv.AngleOffsetDeg : 60;
            return _arena.FlankLockedTarget(offset);
        }
        public bool ClickLockClosestThreatForTests()
        {
            if (_arena == null || _arena.State == null || _arena.State.IsWreck) return false;
            var threat = TacSimGroundCombatTactics.EvaluateClosestThreatAdvisory(_arena.State.Contacts, _arena.State.HeadingDeg);
            if (!threat.Found || !MushProtocol.TryValidateSafeCommandToken(threat.Designator, out string safeDesig))
                return false;
            OnArenaCockpitVerbRequested?.Invoke($"lock {safeDesig}");
            return true;
        }
        public string FaceThreatButtonLabelSnapshot => _faceThreatBtnLabel != null ? _faceThreatBtnLabel.text : string.Empty;
        public bool IsFaceThreatInteractable => _faceThreatBtn != null && _faceThreatBtn.interactable;
        public bool ClickFaceClosestThreatForTests()
        {
            if (_arena == null || _arena.State == null || _arena.State.IsWreck || IsArenaPowerNotOnline(_arena.State)) return false;
            var threat = TacSimGroundCombatTactics.EvaluateClosestThreatAdvisory(_arena.State.Contacts, _arena.State.HeadingDeg);
            if (!threat.Found) return false;
            OnArenaCockpitVerbRequested?.Invoke($"HEADING {threat.BearingDeg} QUIET");
            return true;
        }
        public bool ClickLockExposedRearTargetForTests()
        {
            if (_arena == null || _arena.State == null || _arena.State.IsWreck) return false;
            var opp = TacSimGroundCombatTactics.EvaluateExposedRearOpportunity(_arena.State.Contacts, _arena.State.LockedDesignator);
            if (!opp.Found || !MushProtocol.TryValidateSafeCommandToken(opp.Designator, out string safeDesig))
                return false;
            OnArenaCockpitVerbRequested?.Invoke($"lock {safeDesig}");
            return true;
        }
        public bool ClickScanUnscannedContactForTests()
        {
            if (_arena == null || _arena.State == null || _arena.State.IsWreck) return false;
            var unscanned = TacSimGroundCombatTactics.EvaluateUnscannedContactAdvisory(_arena.State.Contacts);
            if (!unscanned.Found || !MushProtocol.TryValidateSafeCommandToken(unscanned.Designator, out string safeDesig))
                return false;
            OnArenaCockpitVerbRequested?.Invoke($"scan {safeDesig}");
            return true;
        }
        public bool ClickLockCrippledTargetForTests()
        {
            if (_arena == null || _arena.State == null || _arena.State.IsWreck) return false;
            var opp = TacSimGroundCombatTactics.EvaluateCrippledFinishOpportunity(_arena.State.Contacts, _arena.State.LockedDesignator);
            if (!opp.Found || !MushProtocol.TryValidateSafeCommandToken(opp.Designator, out string safeDesig))
                return false;
            OnArenaCockpitVerbRequested?.Invoke($"lock {safeDesig}");
            return true;
        }
        public bool IsArenaContactRowLockableForTests(int index)
        {
            if (index < 0 || index >= _contactRowPool.Count || _contactRowPool[index].Root == null || !_contactRowPool[index].Root.activeSelf)
                return false;
            return _contactRowPool[index].CanLock;
        }
        public bool IsArenaContactRowInteractableForTests(int index)
        {
            if (index < 0 || index >= _contactRowPool.Count || _contactRowPool[index].Root == null || !_contactRowPool[index].Root.activeSelf)
                return false;
            return _contactRowPool[index].Button != null && _contactRowPool[index].Button.interactable;
        }
        public bool IsMobEvadeInteractable => _mobEvadeBtn != null && _mobEvadeBtn.interactable;
        public bool ClickFaceLockedTargetForTests()
        {
            if (_targetFaceBtn == null || !_targetFaceBtn.interactable) return false;
            HandleFaceLockedTargetClick();
            return true;
        }
        public bool ClickInterceptLockedTargetForTests()
        {
            if (_targetInterceptBtn == null || !_targetInterceptBtn.interactable) return false;
            HandleInterceptLockedTargetClick();
            return true;
        }
        public string TargetNextHostileButtonLabelSnapshot => _targetNextHostileLabel != null ? _targetNextHostileLabel.text : string.Empty;
        public bool ClickTargetNextHostileForTests()
        {
            if (_targetNextHostileBtn == null || !_targetNextHostileBtn.interactable) return false;
            HandleNextHostileFromTargetCardClick();
            return true;
        }
        public bool IsTargetScanInteractable => _targetScanBtn != null && _targetScanBtn.interactable;
        public bool IsTargetFaceInteractable => _targetFaceBtn != null && _targetFaceBtn.interactable;
        public bool IsAutoFireRuleInteractable => _autoFireRuleBtn != null && _autoFireRuleBtn.interactable;
        public bool ClickSquadEngageLockedForTests()
        {
            if (_targetEngageBtn == null || !_targetEngageBtn.interactable) return false;
            HandleSquadEngageLockedTargetClick();
            return true;
        }

        // OOC Arena Sealed Mind Profile & Hull Posture Deck (`arena.cockpit.mind` + `posture`)
        private GameObject _mindStrip;
        private RectTransform _mindStripRect;
        private Text _mindHeaderText;
        private readonly List<PooledMindProfileButton> _mindProfilePool = new List<PooledMindProfileButton>(MaxPooledMindProfiles);
        private readonly Dictionary<string, (Button btn, Image bg)> _postureButtons = new Dictionary<string, (Button, Image)>(StringComparer.OrdinalIgnoreCase);

        private sealed class PooledMindProfileButton
        {
            public GameObject Root;
            public Button Button;
            public Image Background;
            public Text Label;
            public string BoundProfileName;
        }

        private const int MaxPooledMindProfiles = 4;

        // OOC Arena Live Combat & Kill Feed Ticker (docked mid-left cleanly below TacticalMinimap)
        private GameObject _combatFeedPanel;
        private Text _combatFeedEmptyLabel;
        private Button _combatFeedLockBtn;
        private Text _combatFeedLockLabel;
        private string _boundCombatFeedLockDesig = string.Empty;
        private string _arenaCombatFeedFilter = "all";
        private readonly Button[] _combatFeedFilterBtns = new Button[4];
        private readonly Image[] _combatFeedFilterBgs = new Image[4];
        private readonly Text[] _combatFeedFilterLabels = new Text[4];
        private readonly List<Text> _combatFeedLines = new List<Text>(MaxCombatFeedLines);
        private const int MaxCombatFeedLines = 5;

        // OOC Arena Wrecked / Match Debrief Card (appears cleanly in center-screen when hull wrecked)
        private GameObject _arenaDebriefCard;
        private Text _arenaDebriefText;
        private Button _debriefReplayBtn;
        private Text _debriefReplayBtnLabel;
        private Button _debriefCopyBtn;
        private Text _debriefCopyBtnLabel;
        private ulong _dismissedDebriefMatchId;
        private bool _dismissedDebriefNoMatch;
        private ulong _lastDebriefCopyMatchId;
        private ulong _lastWeaponCooldownMatchId;

        // OOC Arena Collapsible Standing Rules & Sealed Mind Inspector Drawer (`rules` + `mind.sealed_rules` + `order`)
        private GameObject _rulesDrawer;
        private RectTransform _rulesDrawerRect;
        private Text _rulesDrawerBodyText;
        private Button _rulesToggleBtn;
        private Text _rulesToggleBtnLabel;
        private bool _rulesDrawerOpen;
        private const int MaxPooledStandingRuleChips = 6;
        private readonly List<PooledStandingRuleChip> _ruleChipPool = new List<PooledStandingRuleChip>(MaxPooledStandingRuleChips);
        private Button _rulesClearAllBtn;

        private sealed class PooledStandingRuleChip
        {
            public GameObject Root;
            public Button Button;
            public Text Label;
            public int BoundSlot;
        }
        public bool IsDetachmentBarVisible => _detachmentBar != null && _detachmentBar.activeSelf;
        public bool IsDetachmentWilcoInteractable => _detachmentWilcoBtn != null && _detachmentWilcoBtn.interactable;
        public bool IsDetachmentNegativeInteractable => _detachmentNegativeBtn != null && _detachmentNegativeBtn.interactable;
        public string DetachmentRosterSnapshot { get; private set; } = string.Empty;
        public string DetachmentAckStateSnapshot { get; private set; } = string.Empty;
        public bool IsTargetInspectCardVisible => _targetInspectCard != null && _targetInspectCard.activeSelf;
        public string TargetInspectSummarySnapshot => _targetInspectText != null ? _targetInspectText.text : string.Empty;
        public Texture2D TargetArmorDollTexture => _targetArmorDollTex;
        public bool IsMindStripVisible => _mindStrip != null && _mindStrip.activeSelf;
        public string MindStripHeaderSnapshot => _mindHeaderText != null ? _mindHeaderText.text : string.Empty;
        public bool IsCombatFeedVisible => _combatFeedPanel != null && _combatFeedPanel.activeSelf;
        public bool IsCombatFeedLockVisible => _combatFeedLockBtn != null && _combatFeedLockBtn.gameObject.activeSelf;
        public bool IsCombatFeedLockInteractable => _combatFeedLockBtn != null && _combatFeedLockBtn.gameObject.activeSelf && _combatFeedLockBtn.interactable;
        public string CombatFeedLockLabelSnapshot => _combatFeedLockLabel != null ? _combatFeedLockLabel.text : string.Empty;
        public string CombatFeedLockTargetSnapshot => _boundCombatFeedLockDesig;
        public bool ClickCombatFeedLockForTests()
        {
            if (_combatFeedLockBtn == null || !_combatFeedLockBtn.gameObject.activeSelf || !_combatFeedLockBtn.interactable || string.IsNullOrEmpty(_boundCombatFeedLockDesig))
                return false;
            OnArenaCockpitVerbRequested?.Invoke($"lock {_boundCombatFeedLockDesig}");
            return true;
        }
        public bool IsArenaWeaponSlotInteractableForTests(int index) =>
            index >= 0 && index < _weaponSlotPool.Count && _weaponSlotPool[index].Root != null && _weaponSlotPool[index].Root.activeSelf && _weaponSlotPool[index].Button != null && _weaponSlotPool[index].Button.interactable;
        public string ArenaCombatFeedFilterSnapshot => _arenaCombatFeedFilter;
        public string GetArenaCombatFeedFilterLabelForTests(int index) =>
            index >= 0 && index < _combatFeedFilterLabels.Length && _combatFeedFilterLabels[index] != null
                ? (_combatFeedFilterLabels[index].text ?? string.Empty)
                : string.Empty;
        public bool IsArenaCombatFeedFilterInteractableForTests(int index) =>
            index >= 0 && index < _combatFeedFilterBtns.Length && _combatFeedFilterBtns[index] != null && _combatFeedFilterBtns[index].interactable;
        public void SetArenaCombatFeedFilter(string filter)
        {
            string norm = (filter ?? "all").Trim().ToLowerInvariant();
            _arenaCombatFeedFilter = (norm == "hits" || norm == "incoming" || norm == "alerts") ? norm : "all";
            RefreshArenaCombatFeedFilterVisuals();
            UpdateCombatFeed(_arena?.State);
        }
        private void RefreshArenaCombatFeedFilterVisuals()
        {
            string[] keys = { "all", "hits", "incoming", "alerts" };
            for (int i = 0; i < _combatFeedFilterBgs.Length && i < keys.Length; i++)
            {
                if (_combatFeedFilterBgs[i] == null) continue;
                _combatFeedFilterBgs[i].color = _arenaCombatFeedFilter == keys[i]
                    ? new Color(0.20f, 0.56f, 0.76f)
                    : new Color(0.11f, 0.19f, 0.28f);
            }
        }
        private static bool MatchesArenaCombatFeedFilter(ArenaCombatNotice n, string filter)
        {
            if (n == null) return false;
            if (string.IsNullOrEmpty(filter) || filter == "all") return true;
            string k = (n.Kind ?? string.Empty).Trim().ToLowerInvariant();
            if (filter == "hits")
                return k == "kill" || k == "target_section_lost" || k == "hit";
            if (filter == "incoming")
                return k == "struck" || k == "struck_spent" || k == "section_lost" || k == "destroyed" || k == "disabled";
            return k != "kill" && k != "target_section_lost" && k != "hit" &&
                   k != "struck" && k != "struck_spent" && k != "section_lost" && k != "destroyed" && k != "disabled";
        }
        public bool IsDebriefCardVisible => _arenaDebriefCard != null && _arenaDebriefCard.activeSelf;
        public string DebriefSummarySnapshot => _arenaDebriefText != null ? _arenaDebriefText.text : string.Empty;
        public string LastCopiedDebriefSummary { get; private set; } = string.Empty;
        public bool IsRulesDrawerOpen => _rulesDrawer != null && _rulesDrawer.activeSelf;
        public string RulesDrawerSnapshot => _rulesDrawerBodyText != null ? _rulesDrawerBodyText.text : string.Empty;
        public int VisibleStandingRulePillCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _ruleChipPool.Count; i++)
                    if (_ruleChipPool[i].Root != null && _ruleChipPool[i].Root.activeSelf) n++;
                return n;
            }
        }
        public bool IsTargetNextHostileInteractable => _targetNextHostileBtn != null && _targetNextHostileBtn.interactable;
        public bool IsArenaStanceAmbushInteractable => _mobAmbushBtn != null && _mobAmbushBtn.interactable;
        public bool IsArenaStanceAssaultInteractable => _mobAssaultBtn != null && _mobAssaultBtn.interactable;
        public bool IsStandingRulesClearAllInteractable => _rulesClearAllBtn != null && _rulesClearAllBtn.interactable;
        public bool GetStandingRuleChipInteractableForTests(int index) =>
            index >= 0 && index < _ruleChipPool.Count && _ruleChipPool[index].Button != null && _ruleChipPool[index].Button.interactable;
        public int VisibleCombatFeedEntryCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _combatFeedLines.Count; i++)
                    if (_combatFeedLines[i] != null && _combatFeedLines[i].gameObject.activeSelf && !string.IsNullOrEmpty(_combatFeedLines[i].text)) n++;
                return n;
            }
        }
        public string CombatFeedSnapshot
        {
            get
            {
                var sb = new StringBuilder(160);
                for (int i = 0; i < _combatFeedLines.Count; i++)
                {
                    if (_combatFeedLines[i] == null || !_combatFeedLines[i].gameObject.activeSelf) continue;
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append(_combatFeedLines[i].text);
                }
                return sb.ToString();
            }
        }
        public int VisibleMindProfileButtonCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _mindProfilePool.Count; i++)
                    if (_mindProfilePool[i].Root != null && _mindProfilePool[i].Root.activeSelf) n++;
                return n;
            }
        }
        public bool IsAutoLockArmedUi => _arena != null && _arena.HasAutoLockRule;
        public bool IsAutoFireArmedUi => _arena != null && _arena.HasAutoFireRule;
        public int AutoFireOddsThresholdPct => _autoFireOddsPct;
        public int ActiveWeaponSlotButtonCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _weaponSlotPool.Count; i++)
                    if (_weaponSlotPool[i].Root != null && _weaponSlotPool[i].Root.activeSelf) count++;
                return count;
            }
        }
        public bool IsDetachmentOrderBannerVisible => _detachmentOrderRow != null && _detachmentOrderRow.activeSelf;
        public bool IsDetachmentOrderPending => TacSimGroundCombatTactics.HasPendingDetachmentOrder(_arena?.State?.Detachment);
        public bool ClickDetachmentAckWilcoForTests()
        {
            if (!IsDetachmentOrderPending || string.IsNullOrEmpty(_arena?.State?.Detachment?.WilcoCommand)) return false;
            DispatchDetachmentWilco();
            return true;
        }
        public bool ClickDetachmentDeclineForTests()
        {
            if (!IsDetachmentOrderPending || string.IsNullOrEmpty(_arena?.State?.Detachment?.NegativeCommand)) return false;
            DispatchDetachmentNegative();
            return true;
        }
        public string DetachmentOrderText => _detachmentOrderText != null ? _detachmentOrderText.text : string.Empty;
        public bool IsArmorDollVisible => _arenaArmorDollImg != null && _arenaArmorDollImg.gameObject.activeSelf && _arenaArmorDollTex != null;
        public string ActiveArmorDollUnitType { get; private set; } = string.Empty;
        public Texture2D ArmorDollTexture => _arenaArmorDollTex;
        public int VisibleDetachmentSlotButtonCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _detachmentSlotPool.Count; i++)
                {
                    if (_detachmentSlotPool[i].Root != null && _detachmentSlotPool[i].Root.activeSelf)
                        n++;
                }
                return n;
            }
        }

        public string SelectedAdvanceSpot => ResolveAdvanceSpot();

        public void SelectAdvanceSpot(string spotLetterOrName)
        {
            _selectedAdvanceSpot = string.IsNullOrWhiteSpace(spotLetterOrName) ? null : spotLetterOrName.Trim();
            UpdateAdvanceButtonVisual();
        }

        public string ResolveAdvanceSpot()
        {
            var spots = _arena?.TerrainGrid?.KeySpots;
            string activeObjectiveLetter = (_arena?.State != null &&
                                            _arena.State.HasDynamicObjective &&
                                            !string.IsNullOrWhiteSpace(_arena.State.ObjectiveLetter))
                ? _arena.State.ObjectiveLetter.Trim()
                : null;
            if (spots != null && spots.Count > 0)
            {
                if (!string.IsNullOrEmpty(_selectedAdvanceSpot))
                {
                    for (int i = 0; i < spots.Count; i++)
                    {
                        if ((string.Equals(spots[i].Letter, _selectedAdvanceSpot, StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(spots[i].Name, _selectedAdvanceSpot, StringComparison.OrdinalIgnoreCase)) &&
                            MushProtocol.TryValidateSafeCommandToken(spots[i].Letter, out string matchedSpot, maxLen: 16))
                        {
                            return matchedSpot;
                        }
                    }
                }
                if (!string.IsNullOrEmpty(activeObjectiveLetter))
                {
                    for (int i = 0; i < spots.Count; i++)
                    {
                        if (string.Equals(spots[i].Letter, activeObjectiveLetter, StringComparison.OrdinalIgnoreCase) &&
                            MushProtocol.TryValidateSafeCommandToken(spots[i].Letter, out string objSpot, maxLen: 16))
                        {
                            return objSpot;
                        }
                    }
                    if (MushProtocol.TryValidateSafeCommandToken(activeObjectiveLetter, out string safeObj, maxLen: 16))
                        return safeObj;
                }
                for (int i = 0; i < spots.Count; i++)
                {
                    if (MushProtocol.TryValidateSafeCommandToken(spots[i].Letter, out string safeSpot, maxLen: 16))
                        return safeSpot;
                }
                return null;
            }
            if (!string.IsNullOrEmpty(_selectedAdvanceSpot) &&
                MushProtocol.TryValidateSafeCommandToken(_selectedAdvanceSpot, out string fallbackSpot, maxLen: 16))
                return fallbackSpot;
            if (!string.IsNullOrEmpty(activeObjectiveLetter) &&
                MushProtocol.TryValidateSafeCommandToken(activeObjectiveLetter, out string fallbackObj, maxLen: 16))
                return fallbackObj;
            return null;
        }

        private string ResolveSquadAllOrderPrefix()
        {
            var det = _arena?.State?.Detachment;
            if (det != null && !string.IsNullOrEmpty(det.AllOrderPrefill))
                return det.AllOrderPrefill;
            return "order all ";
        }

        public string ResolveSquadAdvanceCommand()
        {
            string spot = ResolveAdvanceSpot();
            return MushProtocol.TryValidateSafeCommandToken(spot, out string safeSpot, maxLen: 16)
                ? $"{ResolveSquadAllOrderPrefix()}advance {safeSpot}"
                : null;
        }

        public void DispatchDetachmentWilco()
        {
            if (_arena?.State == null || _arena.State.IsWreck) return;
            string cmd = _arena.State.Detachment?.WilcoCommand;
            if (!string.IsNullOrEmpty(cmd))
                OnArenaCockpitVerbRequested?.Invoke(cmd);
        }

        public void DispatchDetachmentNegative()
        {
            if (_arena?.State == null || _arena.State.IsWreck) return;
            string cmd = _arena.State.Detachment?.NegativeCommand;
            if (!string.IsNullOrEmpty(cmd))
                OnArenaCockpitVerbRequested?.Invoke(cmd);
        }

        public void PrefillDetachmentSlot(int buttonIndex)
        {
            if (_arena?.State?.IsWreck == true) return;
            if (buttonIndex < 0 || buttonIndex >= _detachmentSlotPool.Count) return;
            var btn = _detachmentSlotPool[buttonIndex];
            if (btn.Root != null && btn.Root.activeSelf && !string.IsNullOrEmpty(btn.BoundPrefill))
                OnPrefillChatRequested?.Invoke(btn.BoundPrefill);
        }

        private void UpdateAdvanceButtonVisual()
        {
            string spot = ResolveAdvanceSpot();
            bool wrecked = _arena?.State?.IsWreck == true;
            if (_advanceBtn != null)
                _advanceBtn.interactable = !wrecked && !string.IsNullOrEmpty(spot);
            if (_advanceBtnLabel != null)
                _advanceBtnLabel.text = !string.IsNullOrEmpty(spot) ? $"SQUAD: ADV [{spot}]" : "SQUAD: ADVANCE";
        }

        // ---- OOC SIMULATOR ARENA: ACTIVE 3D TANK/MECH COCKPIT HUD (POOLED CONTACT ROWS) ----

        private void BuildArenaBattleCockpitHud(Transform parent)
        {
            _arenaBattleHudRoot = CreatePanel(parent, "ArenaBattleCockpitHud", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.clear);

            var scorePanel = CreatePanel(_arenaBattleHudRoot.transform, "RedVsBlueScoreboard", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-340f, -118f), new Vector2(340f, -68f), new Color(0.03f, 0.06f, 0.10f, 0.93f));
            _arenaScoreboardText = CreateTxt(scorePanel.transform, "", 16, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            _arenaScoreboardText.supportRichText = true;
            Shrinks(_arenaScoreboardText, 9);
            SetRect(_arenaScoreboardText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-10f, 0f));

            // Wave 197: Compact Onboard Ship Engineering Sim Drill & Live Transit Telemetry Banner
            _arenaShipSimBannerPanel = CreatePanel(_arenaBattleHudRoot.transform, "OnboardShipSimDrillBanner", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-370f, -154f), new Vector2(370f, -122f), new Color(0.03f, 0.09f, 0.14f, 0.94f));
            CreatePanel(_arenaShipSimBannerPanel.transform, "ShipSimAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 0f), new Color(0.32f, 0.88f, 1.0f, 0.95f));
            _arenaShipSimBannerText = CreateTxt(_arenaShipSimBannerPanel.transform, "", 12, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.84f, 0.96f, 1f));
            _arenaShipSimBannerText.supportRichText = true;
            Shrinks(_arenaShipSimBannerText, 8);
            SetRect(_arenaShipSimBannerText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
            _arenaShipSimBannerPanel.SetActive(false);

            // Critical Combat Alert Strip & Emergency Vent Macro (docks cleanly below Scoreboard / ShipSim banner)
            _arenaCriticalAlertBar = CreatePanel(_arenaBattleHudRoot.transform, "ArenaCriticalAlertBar", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-340f, -154f), new Vector2(340f, -124f), new Color(0.36f, 0.08f, 0.09f, 0.94f));
            _arenaCriticalAlertRect = _arenaCriticalAlertBar.GetComponent<RectTransform>();
            _arenaCriticalAlertText = CreateTxt(_arenaCriticalAlertBar.transform, string.Empty, 10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.92f, 0.84f));
            _arenaCriticalAlertText.supportRichText = true;
            SetRect(_arenaCriticalAlertText.rectTransform, new Vector2(0f, 0f), new Vector2(0.66f, 1f), new Vector2(10f, 0f), new Vector2(-4f, 0f));

            _arenaVentBtn = CreateBtn(_arenaCriticalAlertBar.transform, "VENT (HOLD+STOP)", new Color(0.16f, 0.44f, 0.56f), HandleArenaEmergencyVentClick);
            SetRect(_arenaVentBtn.GetComponent<RectTransform>(), new Vector2(0.66f, 0f), new Vector2(0.86f, 1f), new Vector2(2f, 3f), new Vector2(-2f, -3f));
            var ventLbl = _arenaVentBtn.GetComponentInChildren<Text>();
            if (ventLbl != null) ventLbl.fontSize = 9;
            _arenaVentBtn.gameObject.SetActive(false);

            _arenaAlertStartupBtn = CreateBtn(_arenaCriticalAlertBar.transform, "STARTUP", new Color(0.16f, 0.48f, 0.34f), () => OnArenaCockpitVerbRequested?.Invoke("startup"));
            SetRect(_arenaAlertStartupBtn.GetComponent<RectTransform>(), new Vector2(0.86f, 0f), new Vector2(1f, 1f), new Vector2(2f, 3f), new Vector2(-6f, -3f));
            var stLbl = _arenaAlertStartupBtn.GetComponentInChildren<Text>();
            if (stLbl != null) stLbl.fontSize = 9;
            _arenaAlertStartupBtn.gameObject.SetActive(false);

            _arenaWeaponsFreeBtn = CreateBtn(_arenaCriticalAlertBar.transform, "WEAPONS FREE", new Color(0.18f, 0.48f, 0.30f), () => OnArenaCockpitVerbRequested?.Invoke("fire free"));
            SetRect(_arenaWeaponsFreeBtn.GetComponent<RectTransform>(), new Vector2(0.86f, 0f), new Vector2(1f, 1f), new Vector2(2f, 3f), new Vector2(-6f, -3f));
            var wfLbl = _arenaWeaponsFreeBtn.GetComponentInChildren<Text>();
            if (wfLbl != null) wfLbl.fontSize = 8;
            _arenaWeaponsFreeBtn.gameObject.SetActive(false);

            _arenaAlertRescanBtn = CreateBtn(_arenaCriticalAlertBar.transform, "RESCAN", new Color(0.16f, 0.36f, 0.54f), () =>
            {
                if (!string.IsNullOrEmpty(_boundAlertRescanDesig))
                    OnArenaCockpitVerbRequested?.Invoke($"scan {_boundAlertRescanDesig}");
            });
            SetRect(_arenaAlertRescanBtn.GetComponent<RectTransform>(), new Vector2(0.86f, 0f), new Vector2(1f, 1f), new Vector2(2f, 3f), new Vector2(-6f, -3f));
            var rscLbl = _arenaAlertRescanBtn.GetComponentInChildren<Text>();
            if (rscLbl != null) rscLbl.fontSize = 9;
            _arenaAlertRescanBtn.gameObject.SetActive(false);

            _arenaAlertNextTargetBtn = CreateBtn(_arenaCriticalAlertBar.transform, "NEXT FOE", new Color(0.58f, 0.30f, 0.14f), () =>
            {
                if (!string.IsNullOrEmpty(_boundAlertNextTargetDesig))
                    OnArenaCockpitVerbRequested?.Invoke($"lock {_boundAlertNextTargetDesig}");
            });
            SetRect(_arenaAlertNextTargetBtn.GetComponent<RectTransform>(), new Vector2(0.86f, 0f), new Vector2(1f, 1f), new Vector2(2f, 3f), new Vector2(-6f, -3f));
            _arenaAlertNextTargetLabel = _arenaAlertNextTargetBtn.GetComponentInChildren<Text>();
            if (_arenaAlertNextTargetLabel != null) _arenaAlertNextTargetLabel.fontSize = 8;
            _arenaAlertNextTargetBtn.gameObject.SetActive(false);
            _arenaCriticalAlertBar.SetActive(false);

            _arenaBannerText = CreateTxt(_arenaBattleHudRoot.transform, "", 24, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(1f, 0.88f, 0.35f));
            _arenaBannerText.name = "ArenaBannerLine";
            Shrinks(_arenaBannerText, 11);
            _arenaBannerText.supportRichText = false;
            SetRect(_arenaBannerText.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-420f, -206f), new Vector2(420f, -166f));

            var tacCard = CreatePanel(_arenaBattleHudRoot.transform, "ArenaContactsPanel", new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-390f, -422f), new Vector2(-16f, -74f), new Color(0.03f, 0.07f, 0.12f, 0.45f));
            CreatePanel(tacCard.transform, "ContactsHeader", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -32f), Vector2.zero, new Color(0.06f, 0.13f, 0.21f, 0.96f));
            var cHdr = CreateTxt(tacCard.transform, "CONTACTS", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.55f, 0.90f, 1f));
            SetRect(cHdr.rectTransform, new Vector2(0f, 1f), new Vector2(0.32f, 1f), new Vector2(10f, -28f), new Vector2(-2f, -4f));

            _arenaContactFilterBtn = CreateBtn(tacCard.transform, "ALL", new Color(0.14f, 0.28f, 0.40f), CycleArenaContactFilter);
            SetRect(_arenaContactFilterBtn.GetComponent<RectTransform>(), new Vector2(0.32f, 1f), new Vector2(0.50f, 1f), new Vector2(2f, -28f), new Vector2(-2f, -4f));
            _arenaContactFilterLabel = _arenaContactFilterBtn.GetComponentInChildren<Text>();
            if (_arenaContactFilterLabel != null) _arenaContactFilterLabel.fontSize = 10;

            _lockBestHostileBtn = CreateBtn(tacCard.transform, "NO HOSTILES", new Color(0.58f, 0.22f, 0.16f), () => HandleLockBestHostileClick());
            SetRect(_lockBestHostileBtn.GetComponent<RectTransform>(), new Vector2(0.51f, 1f), new Vector2(0.77f, 1f), new Vector2(2f, -28f), new Vector2(-2f, -4f));
            _lockBestHostileBtnLabel = _lockBestHostileBtn.GetComponentInChildren<Text>();
            if (_lockBestHostileBtnLabel != null) _lockBestHostileBtnLabel.fontSize = 9;
            _lockBestHostileBtn.interactable = false;

            _faceThreatBtn = CreateBtn(tacCard.transform, "FACE FOE", new Color(0.42f, 0.30f, 0.12f), () =>
            {
                if (_boundFaceThreatBearing >= 0 && _arena != null && _arena.State != null && !_arena.State.IsWreck && !IsArenaPowerNotOnline(_arena.State))
                    OnArenaCockpitVerbRequested?.Invoke($"HEADING {_boundFaceThreatBearing} QUIET");
            });
            SetRect(_faceThreatBtn.GetComponent<RectTransform>(), new Vector2(0.77f, 1f), new Vector2(1f, 1f), new Vector2(2f, -28f), new Vector2(-8f, -4f));
            _faceThreatBtnLabel = _faceThreatBtn.GetComponentInChildren<Text>();
            if (_faceThreatBtnLabel != null) _faceThreatBtnLabel.fontSize = 9;
            _faceThreatBtn.interactable = false;

            var spotsBar = CreatePanel(tacCard.transform, "KeySpotsDriveBar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -62f), new Vector2(-8f, -32f), Color.clear);
            var spHlg = spotsBar.AddComponent<HorizontalLayoutGroup>();
            spHlg.spacing = 5f; spHlg.childControlWidth = true; spHlg.childControlHeight = true; spHlg.childForceExpandWidth = true;
            _arenaKeySpotsRowRoot = spotsBar.transform;

            var listArea = CreatePanel(tacCard.transform, "ContactsButtonsArea", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(8f, 8f), new Vector2(-8f, -68f), Color.clear);
            var cVlg = listArea.AddComponent<VerticalLayoutGroup>();
            cVlg.spacing = 4f;
            cVlg.childControlWidth = true;
            cVlg.childControlHeight = false;
            cVlg.childForceExpandWidth = true;
            cVlg.childForceExpandHeight = false;
            _arenaContactsListRoot = listArea.transform;

            // Pre-allocate pooled contact row buttons (zero GC / zero Destroy churn during 2 Hz cockpit pulses!)
            for (int r = 0; r < MaxPooledContactRows; r++)
            {
                var pooled = new PooledContactRow();
                var btn = CreateBtn(_arenaContactsListRoot, string.Empty, new Color(0.18f, 0.16f, 0.16f, 0.85f), () =>
                {
                    if (pooled.CanLock && MushProtocol.TryValidateSafeCommandToken(pooled.BoundDesignator, out string safeDesig))
                        OnArenaCockpitVerbRequested?.Invoke($"lock {safeDesig}");
                });
                btn.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 28f);
                pooled.Root = btn.gameObject;
                pooled.Button = btn;
                pooled.Background = btn.GetComponent<Image>();
                pooled.Label = btn.GetComponentInChildren<Text>();
                if (pooled.Label != null)
                {
                    pooled.Label.fontSize = 10;
                    pooled.Label.supportRichText = true;
                    pooled.Label.alignment = TextAnchor.MiddleLeft;
                    SetRect(pooled.Label.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 0f), new Vector2(-6f, 0f));
                }
                pooled.Root.SetActive(false);
                _contactRowPool.Add(pooled);
            }

            // Locked Target Inspection Paper-Doll Card (docked right edge cleanly below ArenaContactsPanel `-422` and above OwnPlatformCard)
            _targetInspectCard = CreatePanel(_arenaBattleHudRoot.transform, "ArenaTargetInspectCard", new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-390f, -586f), new Vector2(-16f, -430f), new Color(0.04f, 0.07f, 0.12f, 0.93f));
            _targetInspectText = CreateTxt(_targetInspectCard.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.UpperLeft, Color.white);
            _targetInspectText.supportRichText = true;
            SetRect(_targetInspectText.rectTransform, new Vector2(0f, 0.24f), new Vector2(0.64f, 1f), new Vector2(10f, 2f), new Vector2(-4f, -8f));

            var tgtActionsRow = CreatePanel(_targetInspectCard.transform, "TargetInspectActionsRow", new Vector2(0f, 0f), new Vector2(0.64f, 0.24f), new Vector2(10f, 8f), new Vector2(-4f, -2f), Color.clear);
            var taHlg = tgtActionsRow.AddComponent<HorizontalLayoutGroup>();
            taHlg.spacing = 4f; taHlg.childControlWidth = true; taHlg.childControlHeight = true; taHlg.childForceExpandWidth = true;

            _targetFireBestBtn = CreateBtn(tgtActionsRow.transform, "FIRE", new Color(0.62f, 0.18f, 0.14f), HandleFireBestLockedTargetClick);
            _targetFireBestLabel = _targetFireBestBtn.GetComponentInChildren<Text>();
            if (_targetFireBestLabel != null) _targetFireBestLabel.fontSize = 9;

            _targetVolleyBtn = CreateBtn(tgtActionsRow.transform, "VOLLEY", new Color(0.56f, 0.22f, 0.12f), HandleVolleyLockedTargetClick);
            _targetVolleyLabel = _targetVolleyBtn.GetComponentInChildren<Text>();
            if (_targetVolleyLabel != null) _targetVolleyLabel.fontSize = 9;

            _targetScanBtn = CreateBtn(tgtActionsRow.transform, "SCAN", new Color(0.14f, 0.42f, 0.56f), HandleScanLockedTargetClick);
            var scanBtnLbl = _targetScanBtn.GetComponentInChildren<Text>();
            if (scanBtnLbl != null) scanBtnLbl.fontSize = 10;

            _targetFaceBtn = CreateBtn(tgtActionsRow.transform, "FACE", new Color(0.18f, 0.34f, 0.48f), HandleFaceLockedTargetClick);
            _targetFaceBg = _targetFaceBtn.GetComponent<Image>();
            var faceBtnLbl = _targetFaceBtn.GetComponentInChildren<Text>();
            if (faceBtnLbl != null) faceBtnLbl.fontSize = 10;

            _targetInterceptBtn = CreateBtn(tgtActionsRow.transform, "DRIVE", new Color(0.16f, 0.44f, 0.36f), HandleInterceptLockedTargetClick);
            _targetInterceptBg = _targetInterceptBtn.GetComponent<Image>();
            _targetInterceptLabel = _targetInterceptBtn.GetComponentInChildren<Text>();
            if (_targetInterceptLabel != null) _targetInterceptLabel.fontSize = 10;

            _targetEngageBtn = CreateBtn(tgtActionsRow.transform, "ENGAGE", new Color(0.54f, 0.24f, 0.16f), HandleSquadEngageLockedTargetClick);
            var engageBtnLbl = _targetEngageBtn.GetComponentInChildren<Text>();
            if (engageBtnLbl != null) engageBtnLbl.fontSize = 10;

            _targetNextHostileBtn = CreateBtn(tgtActionsRow.transform, "NEXT", new Color(0.22f, 0.36f, 0.48f), HandleNextHostileFromTargetCardClick);
            _targetNextHostileLabel = _targetNextHostileBtn.GetComponentInChildren<Text>();
            if (_targetNextHostileLabel != null) _targetNextHostileLabel.fontSize = 9;
            _targetNextHostileBtn.interactable = false;

            var tgtDollFrame = CreatePanel(_targetInspectCard.transform, "TargetArmorDollFrame", new Vector2(0.65f, 0f), new Vector2(1f, 1f), new Vector2(2f, 8f), new Vector2(-10f, -8f), new Color(0.02f, 0.04f, 0.08f, 0.96f));
            var tgtDollGo = new GameObject("TargetArmorDollImg", typeof(RectTransform), typeof(RawImage));
            tgtDollGo.transform.SetParent(tgtDollFrame.transform, false);
            _targetArmorDollImg = tgtDollGo.GetComponent<RawImage>();
            _targetArmorDollImg.color = Color.white;
            _targetArmorDollImg.raycastTarget = false;
            SetRect(_targetArmorDollImg.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 6f), new Vector2(-6f, -6f));
            tgtDollGo.SetActive(false);
            _targetInspectCard.SetActive(false);

            var hullCard = CreatePanel(_arenaBattleHudRoot.transform, "OwnPlatformCard", new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-430f, 18f), new Vector2(-16f, 352f), new Color(0.03f, 0.07f, 0.12f, 0.93f));
            _arenaOwnArmorText = CreateTxt(hullCard.transform, "", 11, FontStyle.Normal, TextAnchor.UpperLeft, Color.white);
            _arenaOwnArmorText.supportRichText = true;
            SetRect(_arenaOwnArmorText.rectTransform, new Vector2(0f, 0.66f), new Vector2(0.68f, 1f), new Vector2(10f, 0f), new Vector2(-4f, -8f));

            var dollFrame = CreatePanel(hullCard.transform, "ArmorPaperDollFrame", new Vector2(0.69f, 0.66f), new Vector2(1f, 1f), new Vector2(0f, 4f), new Vector2(-10f, -8f), new Color(0.02f, 0.04f, 0.08f, 0.96f));
            var dollGo = new GameObject("ArmorPaperDollImg", typeof(RectTransform), typeof(RawImage));
            dollGo.transform.SetParent(dollFrame.transform, false);
            _arenaArmorDollImg = dollGo.GetComponent<RawImage>();
            _arenaArmorDollImg.color = Color.white;
            _arenaArmorDollImg.raycastTarget = false;
            SetRect(_arenaArmorDollImg.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 6f), new Vector2(-6f, -6f));
            dollGo.SetActive(false);

            // Live Thermal & Volley Heat Projection Bar
            var heatBarBg = CreatePanel(hullCard.transform, "ArenaThermalHeatBar", new Vector2(0f, 0.58f), new Vector2(1f, 0.65f), new Vector2(10f, 2f), new Vector2(-10f, -2f), new Color(0.06f, 0.10f, 0.16f, 0.95f));
            var heatVolleyGo = CreatePanel(heatBarBg.transform, "HeatVolleyProjectionFill", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, Vector2.zero, new Color(0.96f, 0.54f, 0.18f, 0.42f));
            _arenaHeatVolleyFill = heatVolleyGo.GetComponent<Image>();
            _arenaHeatVolleyFill.raycastTarget = false;
            var heatCurGo = CreatePanel(heatBarBg.transform, "HeatCurrentFill", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, Vector2.zero, new Color(0.22f, 0.72f, 0.88f, 0.88f));
            _arenaHeatCurrentFill = heatCurGo.GetComponent<Image>();
            _arenaHeatCurrentFill.raycastTarget = false;
            _arenaHeatBarLabel = CreateTxt(heatBarBg.transform, "HEAT 0/1000", 10, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            _arenaHeatBarLabel.supportRichText = true;
            SetRect(_arenaHeatBarLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 0f), new Vector2(-6f, 0f));

            // Doc 21 Standing Rules Row: AUTO-LOCK, AUTO-FIRE, ODDS threshold stepper
            var autoRulesRow = CreatePanel(hullCard.transform, "ArenaStandingRulesRow", new Vector2(0f, 0.47f), new Vector2(1f, 0.57f), new Vector2(10f, 0f), new Vector2(-10f, 0f), Color.clear);
            var arHlg = autoRulesRow.AddComponent<HorizontalLayoutGroup>();
            arHlg.spacing = 4f; arHlg.childControlWidth = true; arHlg.childControlHeight = true; arHlg.childForceExpandWidth = true;

            _autoLockRuleBtn = CreateBtn(autoRulesRow.transform, "AUTO-LOCK: OFF [L]", new Color(0.14f, 0.24f, 0.34f), HandleAutoLockRuleClick);
            _autoLockRuleBg = _autoLockRuleBtn.GetComponent<Image>();
            _autoLockRuleLabel = _autoLockRuleBtn.GetComponentInChildren<Text>();
            if (_autoLockRuleLabel != null) _autoLockRuleLabel.fontSize = 10;

            _autoFireRuleBtn = CreateBtn(autoRulesRow.transform, "AUTO-FIRE: OFF", new Color(0.14f, 0.24f, 0.34f), HandleAutoFireRuleClick);
            _autoFireRuleBg = _autoFireRuleBtn.GetComponent<Image>();
            _autoFireRuleLabel = _autoFireRuleBtn.GetComponentInChildren<Text>();
            if (_autoFireRuleLabel != null) _autoFireRuleLabel.fontSize = 10;

            _autoFireOddsBtn = CreateBtn(autoRulesRow.transform, "ODDS >= 60%", new Color(0.20f, 0.28f, 0.38f), CycleAutoFireOddsPreset);
            _autoFireOddsBg = _autoFireOddsBtn.GetComponent<Image>();
            _autoFireOddsLabel = _autoFireOddsBtn.GetComponentInChildren<Text>();
            if (_autoFireOddsLabel != null) _autoFireOddsLabel.fontSize = 10;

            // Pooled clickable per-weapon fire buttons ([1]..[4])
            var wpnSlotsRow = CreatePanel(hullCard.transform, "ArenaWeaponSlotsRow", new Vector2(0f, 0.34f), new Vector2(1f, 0.46f), new Vector2(10f, 0f), new Vector2(-10f, 0f), Color.clear);
            var wsHlg = wpnSlotsRow.AddComponent<HorizontalLayoutGroup>();
            wsHlg.spacing = 4f; wsHlg.childControlWidth = true; wsHlg.childControlHeight = true; wsHlg.childForceExpandWidth = true;
            for (int wIdx = 0; wIdx < MaxPooledWeaponSlotButtons; wIdx++)
            {
                int capturedIdx = wIdx;
                var wSlot = new PooledWeaponSlotButton();
                var wBtn = CreateBtn(wpnSlotsRow.transform, string.Empty, new Color(0.18f, 0.32f, 0.26f), () => FireWeaponSlotAt(capturedIdx));
                var cdFillGo = CreatePanel(wBtn.transform, "CooldownFill", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(2f, 1f), new Vector2(-2f, 5f), new Color(0.32f, 0.96f, 0.60f, 0.95f));
                var cdFillImg = cdFillGo.GetComponent<Image>();
                cdFillImg.raycastTarget = false;
                wSlot.Root = wBtn.gameObject;
                wSlot.Button = wBtn;
                wSlot.Background = wBtn.GetComponent<Image>();
                wSlot.CooldownFill = cdFillImg;
                wSlot.Label = wBtn.GetComponentInChildren<Text>();
                if (wSlot.Label != null) wSlot.Label.fontSize = 10;
                wSlot.Root.SetActive(false);
                _weaponSlotPool.Add(wSlot);
            }

            _arenaWeaponText = CreateTxt(hullCard.transform, "", 10, FontStyle.Bold, TextAnchor.UpperLeft, new Color(0.65f, 0.95f, 0.80f));
            _arenaWeaponText.supportRichText = true;
            SetRect(_arenaWeaponText.rectTransform, new Vector2(0f, 0.16f), new Vector2(1f, 0.33f), new Vector2(10f, 0f), new Vector2(-10f, 0f));

            _fireMainBtn = CreateBtn(hullCard.transform, "FIRE MAIN WEAPON [SPACE]", new Color(0.72f, 0.18f, 0.16f), () => RequestArenaFire("fire"));
            SetRect(_fireMainBtn.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0.64f, 0.16f), new Vector2(10f, 8f), new Vector2(-4f, -2f));
            _fireBtnLabel = _fireMainBtn.GetComponentInChildren<Text>();

            _hullVolleyBtn = CreateBtn(hullCard.transform, "VOLLEY [G]", new Color(0.54f, 0.26f, 0.14f), () => RequestArenaFire("fire all"));
            _hullVolleyBg = _hullVolleyBtn.GetComponent<Image>();
            _hullVolleyLabel = _hullVolleyBtn.GetComponentInChildren<Text>();
            SetRect(_hullVolleyBtn.GetComponent<RectTransform>(), new Vector2(0.64f, 0f), new Vector2(1f, 0.16f), new Vector2(4f, 8f), new Vector2(-10f, -2f));

            // Anchored strictly between CommsDrawer (x=14..436) and OwnPlatformCard (x=-430..-16) so zero overlap on any aspect ratio.
            var squadBar = CreatePanel(_arenaBattleHudRoot.transform, "ArenaSquadOrderBar", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(452f, 16f), new Vector2(-446f, 108f), new Color(0.04f, 0.08f, 0.14f, 0.94f));

            var helmRow = CreatePanel(squadBar.transform, "ArenaHelmRow", new Vector2(0f, 0.5f), new Vector2(1f, 1f), new Vector2(8f, 2f), new Vector2(-8f, -6f), Color.clear);
            var hHlg = helmRow.AddComponent<HorizontalLayoutGroup>();
            hHlg.spacing = 5f; hHlg.childControlWidth = true; hHlg.childControlHeight = true; hHlg.childForceExpandWidth = true;

            CreateStancePill(helmRow.transform, "Ground Combat", new Color(0.68f, 0.18f, 0.20f, 0.96f), new Color(1f, 0.94f, 0.94f));
            // These four show no number: keys 1 to 4 are the throttle here (OocArenaController.IsThrottleKey).
            _arenaStartupBtn = RegisterOverlayActionSlot(helmRow.transform, _arenaSlotActions, _arenaSlotLabels, 0, "STARTUP", new Color(0.16f, 0.42f, 0.34f), () => OnArenaCockpitVerbRequested?.Invoke("startup"));
            _arenaStartupBg = _arenaStartupBtn.GetComponent<Image>();
            _arenaStartupLabel = _arenaStartupBtn.GetComponentInChildren<Text>();
            _arenaAllStopBtn = RegisterOverlayActionSlot(helmRow.transform, _arenaSlotActions, _arenaSlotLabels, 0, "ALL STOP [X]", new Color(0.36f, 0.26f, 0.16f), () => OnArenaCockpitVerbRequested?.Invoke("speed 0"));
            _arenaAllStopBg = _arenaAllStopBtn.GetComponent<Image>();
            _arenaScanBtn = RegisterOverlayActionSlot(helmRow.transform, _arenaSlotActions, _arenaSlotLabels, 0, "SCAN", new Color(0.14f, 0.38f, 0.48f), () => OnArenaCockpitVerbRequested?.Invoke("scan"));
            _emconBtn = RegisterOverlayActionSlot(helmRow.transform, _arenaSlotActions, _arenaSlotLabels, 0, "EMCON: ON", new Color(0.22f, 0.28f, 0.44f), () =>
            {
                bool silent = _arena != null && _arena.State.EmconSilent;
                OnArenaCockpitVerbRequested?.Invoke(silent ? "emcon on" : "emcon off");
            });
            _emconBtnBg = _emconBtn.GetComponent<Image>();
            _emconBtnLabel = _emconBtn.GetComponentInChildren<Text>();
            _arenaHelmWeaponsFreeBtn = RegisterOverlayActionSlot(helmRow.transform, _arenaSlotActions, _arenaSlotLabels, 5, "HOLD/FREE", new Color(0.32f, 0.26f, 0.42f), () =>
            {
                bool free = _arena != null && _arena.State.WeaponsFree;
                OnArenaCockpitVerbRequested?.Invoke(free ? "fire hold" : "fire free");
            });
            _arenaWeaponsFreeBg = _arenaHelmWeaponsFreeBtn.GetComponent<Image>();
            _arenaWeaponsFreeLabel = _arenaHelmWeaponsFreeBtn.GetComponentInChildren<Text>();

            var squadRow = CreatePanel(squadBar.transform, "ArenaSquadRow", new Vector2(0f, 0f), new Vector2(1f, 0.5f), new Vector2(8f, 6f), new Vector2(-8f, -2f), Color.clear);
            var sHlg = squadRow.AddComponent<HorizontalLayoutGroup>();
            sHlg.spacing = 5f; sHlg.childControlWidth = true; sHlg.childControlHeight = true; sHlg.childForceExpandWidth = true;

            _squadEngageBtn = RegisterOverlayActionSlot(squadRow.transform, _arenaSlotActions, _arenaSlotLabels, 6, "SQUAD: ENGAGE", new Color(0.52f, 0.24f, 0.16f), () =>
            {
                if (_arena?.State?.IsWreck == true) return;
                OnArenaCockpitVerbRequested?.Invoke($"{ResolveSquadAllOrderPrefix()}engage");
            });
            _squadEngageBg = _squadEngageBtn.GetComponent<Image>();
            _advanceBtn = RegisterOverlayActionSlot(squadRow.transform, _arenaSlotActions, _arenaSlotLabels, 7, "SQUAD: ADVANCE", new Color(0.46f, 0.34f, 0.14f), () =>
            {
                if (_arena?.State?.IsWreck == true) return;
                string advCmd = ResolveSquadAdvanceCommand();
                if (!string.IsNullOrEmpty(advCmd))
                    OnArenaCockpitVerbRequested?.Invoke(advCmd);
            });
            _squadAdvanceBg = _advanceBtn.GetComponent<Image>();
            _advanceBtnLabel = _advanceBtn.GetComponentInChildren<Text>();
            _squadHoldBtn = CreateBtn(squadRow.transform, "SQUAD: HOLD", new Color(0.20f, 0.36f, 0.46f), () =>
            {
                if (_arena?.State?.IsWreck == true) return;
                OnArenaCockpitVerbRequested?.Invoke($"{ResolveSquadAllOrderPrefix()}hold");
            });
            _squadHoldBg = _squadHoldBtn.GetComponent<Image>();
            CreateBtn(squadRow.transform, "CAM VIEW [V]", new Color(0.28f, 0.28f, 0.46f), () => OnToggleVehicleCameraViewRequested?.Invoke());
            var opticsBtn = CreateBtn(squadRow.transform, "OPTICS 1x [Q]", new Color(0.20f, 0.30f, 0.44f), () => OnCycleArenaOpticsRequested?.Invoke());
            _opticsBtnBg = opticsBtn.GetComponent<Image>();
            _opticsBtnLabel = opticsBtn.GetComponentInChildren<Text>();
            RegisterOverlayActionSlot(squadRow.transform, _arenaSlotActions, _arenaSlotLabels, 8, "EXIT POD", new Color(0.48f, 0.16f, 0.18f), () => OnArenaCockpitVerbRequested?.Invoke("exit"));

            // Tactical Mobility, Cardinal Heading Snap & Extended Squad Orders Bar (sits cleanly at y=112..140 above ArenaSquadOrderBar)
            var mobilityBar = CreatePanel(_arenaBattleHudRoot.transform, "ArenaMobilityBar", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(452f, 112f), new Vector2(-446f, 140f), new Color(0.03f, 0.07f, 0.12f, 0.92f));
            _mobilityBarRect = mobilityBar.GetComponent<RectTransform>();
            _mobilityGrid = mobilityBar.AddComponent<GridLayoutGroup>();
            _mobilityGrid.padding = new RectOffset(8, 8, 3, 3);
            _mobilityGrid.spacing = new Vector2(4f, 2f);

            Button AddMobBtn(string label, Color col, Action onClick)
            {
                var b = CreateBtn(mobilityBar.transform, label, col, onClick);
                var t = b.GetComponentInChildren<Text>();
                t.fontSize = 10;
                SetRect(t.rectTransform, Vector2.zero, Vector2.one, new Vector2(1f, 0f), new Vector2(-1f, 0f));
                return b;
            }

            _mobRevBtn = AddMobBtn("REV", new Color(0.32f, 0.22f, 0.18f), () =>
            {
                if (_arena?.State == null) return;
                TacSimGroundCombatTactics.ComputeSpeedPresets(_arena.State.MaxSpeedKph, _arena.State.ReverseSpeedKph, out int revKph, out _, out _);
                _arena.SetPresetSpeedKph(revKph);
            });
            _mobRevBg = _mobRevBtn.GetComponent<Image>();
            _mobHalfBtn = AddMobBtn("50% SPD", new Color(0.16f, 0.30f, 0.42f), () =>
            {
                if (_arena?.State == null) return;
                TacSimGroundCombatTactics.ComputeSpeedPresets(_arena.State.MaxSpeedKph, _arena.State.ReverseSpeedKph, out _, out int halfKph, out _);
                _arena.SetPresetSpeedKph(halfKph);
            });
            _mobHalfBg = _mobHalfBtn.GetComponent<Image>();
            _mobMaxBtn = AddMobBtn("MAX SPD", new Color(0.16f, 0.42f, 0.36f), () =>
            {
                if (_arena?.State == null) return;
                TacSimGroundCombatTactics.ComputeSpeedPresets(_arena.State.MaxSpeedKph, _arena.State.ReverseSpeedKph, out _, out _, out int maxKph);
                _arena.SetPresetSpeedKph(maxKph);
            });
            _mobMaxBg = _mobMaxBtn.GetComponent<Image>();
            _mobHdgNBtn = AddMobBtn("HDG N", new Color(0.14f, 0.24f, 0.36f), () => _arena?.SteerCardinalHeading(0));
            _mobHdgNBg = _mobHdgNBtn.GetComponent<Image>();
            _mobHdgEBtn = AddMobBtn("E", new Color(0.14f, 0.24f, 0.36f), () => _arena?.SteerCardinalHeading(90));
            _mobHdgEBg = _mobHdgEBtn.GetComponent<Image>();
            _mobHdgSBtn = AddMobBtn("S", new Color(0.14f, 0.24f, 0.36f), () => _arena?.SteerCardinalHeading(180));
            _mobHdgSBg = _mobHdgSBtn.GetComponent<Image>();
            _mobHdgWBtn = AddMobBtn("W", new Color(0.14f, 0.24f, 0.36f), () => _arena?.SteerCardinalHeading(270));
            _mobHdgWBg = _mobHdgWBtn.GetComponent<Image>();
            _mobFlkLBtn = AddMobBtn("FLK L", new Color(0.18f, 0.34f, 0.48f), () => _arena?.FlankLockedTarget(-45));
            _mobFlkLBg = _mobFlkLBtn.GetComponent<Image>();
            _mobFlkRBtn = AddMobBtn("FLK R", new Color(0.18f, 0.34f, 0.48f), () => _arena?.FlankLockedTarget(45));
            _mobFlkRBg = _mobFlkRBtn.GetComponent<Image>();
            _mobBreakBtn = AddMobBtn("BREAK", new Color(0.42f, 0.24f, 0.24f), () => _arena?.FlankLockedTarget(180));
            _mobBreakBg = _mobBreakBtn.GetComponent<Image>();
            _mobEvadeBtn = AddMobBtn("EVADE", new Color(0.50f, 0.26f, 0.16f), () => _arena?.EvadeBreakLockedTarget());
            _mobAngleBtn = AddMobBtn("ANGLE", new Color(0.28f, 0.34f, 0.44f), () => ClickAngleArmorForTests());
            _mobAngleBg = _mobAngleBtn.GetComponent<Image>();
            _mobAmbushBtn = AddMobBtn("AMBUSH", new Color(0.16f, 0.26f, 0.42f), () => TriggerGroundStancePreset("ambush"));
            _mobAmbushBg = _mobAmbushBtn.GetComponent<Image>();
            _mobAssaultBtn = AddMobBtn("ASSAULT", new Color(0.50f, 0.22f, 0.18f), () => TriggerGroundStancePreset("assault"));
            _mobAssaultBg = _mobAssaultBtn.GetComponent<Image>();
            _squadScreenBtn = AddMobBtn("SQD: SCREEN", new Color(0.24f, 0.34f, 0.46f), () =>
            {
                int hdg = _arena?.State != null ? ((Mathf.RoundToInt(_arena.State.HeadingDeg) % 360) + 360) % 360 : 0;
                _arena?.IssueSquadTacticalOrder("SCREEN", hdg.ToString());
            });
            _squadScreenBg = _squadScreenBtn.GetComponent<Image>();
            _squadWithdrawBtn = AddMobBtn("SQD: WITHDRAW", new Color(0.46f, 0.28f, 0.16f), () => _arena?.IssueSquadTacticalOrder("WITHDRAW"));
            _squadWithdrawBg = _squadWithdrawBtn.GetComponent<Image>();
            _squadSupportBtn = AddMobBtn("SQD: SUPPORT", new Color(0.20f, 0.40f, 0.36f), () => _arena?.IssueSquadTacticalOrder("SUPPORT"));
            _squadSupportBg = _squadSupportBtn.GetComponent<Image>();
            _squadReleaseBtn = AddMobBtn("SQD: RELEASE", new Color(0.24f, 0.28f, 0.34f), () => _arena?.IssueSquadTacticalOrder("RELEASE"));
            _mobDriveHoldBtn = AddMobBtn("DRIVE HOLD", new Color(0.18f, 0.34f, 0.42f), () => OnArenaCockpitVerbRequested?.Invoke("DRIVE HOLD"));
            _mobDriveOffBtn = AddMobBtn("DRIVE OFF", new Color(0.34f, 0.24f, 0.22f), () => OnArenaCockpitVerbRequested?.Invoke("DRIVE OFF"));
            _mobDriveOffBg = _mobDriveOffBtn.GetComponent<Image>();
            _mobDriveOffLabel = _mobDriveOffBtn.GetComponentInChildren<Text>();

            // Detachment Command Deck (stacked cleanly above ArenaMobilityBar, visible only when server projects `detachment`)
            _detachmentBar = CreatePanel(_arenaBattleHudRoot.transform, "ArenaDetachmentBar", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(452f, 146f), new Vector2(-446f, 216f), new Color(0.03f, 0.07f, 0.13f, 0.94f));

            _detachmentOrderRow = CreatePanel(_detachmentBar.transform, "DetachmentOrderRow", new Vector2(0f, 0.50f), new Vector2(1f, 1f), new Vector2(8f, 2f), new Vector2(-8f, -4f), new Color(0.08f, 0.12f, 0.18f, 0.92f));
            _detachmentOrderText = CreateTxt(_detachmentOrderRow.transform, "", 12, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
            _detachmentOrderText.supportRichText = true;
            SetRect(_detachmentOrderText.rectTransform, new Vector2(0f, 0f), new Vector2(0.72f, 1f), new Vector2(8f, 0f), new Vector2(-4f, 0f));

            _detachmentWilcoBtn = CreateBtn(_detachmentOrderRow.transform, "WILCO", new Color(0.14f, 0.48f, 0.30f), DispatchDetachmentWilco);
            _detachmentWilcoBg = _detachmentWilcoBtn.GetComponent<Image>();
            SetRect(_detachmentWilcoBtn.GetComponent<RectTransform>(), new Vector2(0.73f, 0f), new Vector2(0.86f, 1f), new Vector2(2f, 2f), new Vector2(-2f, -2f));

            _detachmentNegativeBtn = CreateBtn(_detachmentOrderRow.transform, "NEGATIVE", new Color(0.54f, 0.18f, 0.18f), DispatchDetachmentNegative);
            _detachmentNegativeBg = _detachmentNegativeBtn.GetComponent<Image>();
            SetRect(_detachmentNegativeBtn.GetComponent<RectTransform>(), new Vector2(0.86f, 0f), new Vector2(1f, 1f), new Vector2(2f, 2f), new Vector2(-2f, -2f));
            _detachmentOrderRow.SetActive(false);

            _detachmentInvalidText = CreateTxt(_detachmentBar.transform, "<color=#FF7766>DETACHMENT PROJECTION INVALID — COMMANDS DISABLED</color>", 12, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(1f, 0.52f, 0.46f));
            _detachmentInvalidText.supportRichText = true;
            SetRect(_detachmentInvalidText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(10f, 4f), new Vector2(-10f, -4f));
            _detachmentInvalidText.gameObject.SetActive(false);

            var detSlotsRow = CreatePanel(_detachmentBar.transform, "DetachmentSlotsRow", new Vector2(0f, 0f), new Vector2(1f, 0.50f), new Vector2(8f, 4f), new Vector2(-8f, -2f), Color.clear);
            var detHlg = detSlotsRow.AddComponent<HorizontalLayoutGroup>();
            detHlg.spacing = 4f; detHlg.childControlWidth = true; detHlg.childControlHeight = true; detHlg.childForceExpandWidth = true;

            for (int b = 0; b < MaxPooledDetachmentButtons; b++)
            {
                int capturedIdx = b;
                var slotBtn = new PooledDetachmentSlotButton();
                var btn = CreateBtn(detSlotsRow.transform, string.Empty, new Color(0.14f, 0.28f, 0.40f), () => PrefillDetachmentSlot(capturedIdx));
                slotBtn.Root = btn.gameObject;
                slotBtn.Button = btn;
                slotBtn.Background = btn.GetComponent<Image>();
                slotBtn.Label = btn.GetComponentInChildren<Text>();
                if (slotBtn.Label != null) slotBtn.Label.fontSize = 11;
                slotBtn.Root.SetActive(false);
                _detachmentSlotPool.Add(slotBtn);
            }
            _detachmentBar.SetActive(false);

            // Sealed Mind Profile Switcher & Hull Posture Deck (dynamically stacks above SquadOrderBar or DetachmentBar)
            _mindStrip = CreatePanel(_arenaBattleHudRoot.transform, "ArenaMindStrip", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(452f, 114f), new Vector2(-446f, 150f), new Color(0.03f, 0.08f, 0.13f, 0.94f));
            _mindStripRect = _mindStrip.GetComponent<RectTransform>();

            _mindHeaderText = CreateTxt(_mindStrip.transform, "MIND", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.56f, 0.92f, 1f));
            _mindHeaderText.supportRichText = true;
            Shrinks(_mindHeaderText, 8);
            SetRect(_mindHeaderText.rectTransform, new Vector2(0f, 0f), new Vector2(0.25f, 1f), new Vector2(10f, 2f), new Vector2(-4f, -2f));

            var mindProfRow = CreatePanel(_mindStrip.transform, "MindProfilesRow", new Vector2(0.25f, 0f), new Vector2(0.52f, 1f), new Vector2(4f, 4f), new Vector2(-4f, -4f), Color.clear);
            var mpHlg = mindProfRow.AddComponent<HorizontalLayoutGroup>();
            mpHlg.spacing = 4f; mpHlg.childControlWidth = true; mpHlg.childControlHeight = true; mpHlg.childForceExpandWidth = true;
            for (int p = 0; p < MaxPooledMindProfiles; p++)
            {
                int capturedP = p;
                var mpBtn = new PooledMindProfileButton();
                var btn = CreateBtn(mindProfRow.transform, string.Empty, new Color(0.14f, 0.30f, 0.42f), () => HandleMindProfileClick(capturedP));
                mpBtn.Root = btn.gameObject;
                mpBtn.Button = btn;
                mpBtn.Background = btn.GetComponent<Image>();
                mpBtn.Label = btn.GetComponentInChildren<Text>();
                if (mpBtn.Label != null) mpBtn.Label.fontSize = 10;
                mpBtn.Root.SetActive(false);
                _mindProfilePool.Add(mpBtn);
            }

            var postureRow = CreatePanel(_mindStrip.transform, "MindPostureRow", new Vector2(0.52f, 0f), new Vector2(0.88f, 1f), new Vector2(2f, 4f), new Vector2(-2f, -4f), Color.clear);
            var posHlg = postureRow.AddComponent<HorizontalLayoutGroup>();
            posHlg.spacing = 4f; posHlg.childControlWidth = true; posHlg.childControlHeight = true; posHlg.childForceExpandWidth = true;
            string[] postureWords = { "return", "guard", "hold" };
            for (int i = 0; i < postureWords.Length; i++)
            {
                string pw = postureWords[i];
                var pBtn = CreateBtn(postureRow.transform, pw.ToUpperInvariant(), new Color(0.16f, 0.24f, 0.34f), () => HandleMindPostureClick(pw));
                var lbl = pBtn.GetComponentInChildren<Text>();
                lbl.fontSize = 10;
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(1f, 0f), new Vector2(-1f, 0f));
                _postureButtons[pw] = (pBtn, pBtn.GetComponent<Image>());
            }

            _rulesToggleBtn = CreateBtn(_mindStrip.transform, "RULES", new Color(0.22f, 0.34f, 0.46f), ToggleRulesDrawer);
            SetRect(_rulesToggleBtn.GetComponent<RectTransform>(), new Vector2(0.88f, 0f), new Vector2(1f, 1f), new Vector2(2f, 4f), new Vector2(-6f, -4f));
            _rulesToggleBtnLabel = _rulesToggleBtn.GetComponentInChildren<Text>();
            if (_rulesToggleBtnLabel != null) _rulesToggleBtnLabel.fontSize = 10;
            _mindStrip.SetActive(false);

            // Collapsible Standing Rules & Sealed Mind Inspector Drawer (docks cleanly directly above ArenaMindStrip)
            _rulesDrawer = CreatePanel(_arenaBattleHudRoot.transform, "ArenaRulesDrawer", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(452f, 154f), new Vector2(-446f, 276f), new Color(0.03f, 0.06f, 0.11f, 0.96f));
            _rulesDrawerRect = _rulesDrawer.GetComponent<RectTransform>();
            var rdHdr = CreateTxt(_rulesDrawer.transform, "STANDING RULES (CLICK TO CLEAR) & SEALED MIND INSPECTOR", 10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.54f, 0.90f, 1f));
            SetRect(rdHdr.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -20f), new Vector2(-104f, -2f));
            _rulesClearAllBtn = CreateBtn(_rulesDrawer.transform, "CLEAR ALL", new Color(0.50f, 0.18f, 0.18f), HandleClearAllStandingRulesClick);
            SetRect(_rulesClearAllBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-98f, -20f), new Vector2(-8f, -2f));
            var clrRulesLbl = _rulesClearAllBtn.GetComponentInChildren<Text>();
            if (clrRulesLbl != null) clrRulesLbl.fontSize = 9;

            var chipsRow = CreatePanel(_rulesDrawer.transform, "StandingRuleChipsRow", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -46f), new Vector2(-8f, -22f), Color.clear);
            var rcHlg = chipsRow.AddComponent<HorizontalLayoutGroup>();
            rcHlg.spacing = 4f; rcHlg.childControlWidth = true; rcHlg.childControlHeight = true; rcHlg.childForceExpandWidth = true;
            for (int c = 0; c < MaxPooledStandingRuleChips; c++)
            {
                int capturedIdx = c;
                var chip = new PooledStandingRuleChip();
                var cBtn = CreateBtn(chipsRow.transform, string.Empty, new Color(0.36f, 0.22f, 0.16f), () => HandleRemoveStandingRuleClick(capturedIdx));
                chip.Root = cBtn.gameObject;
                chip.Button = cBtn;
                chip.Label = cBtn.GetComponentInChildren<Text>();
                if (chip.Label != null) chip.Label.fontSize = 10;
                chip.Root.SetActive(false);
                _ruleChipPool.Add(chip);
            }

            _rulesDrawerBodyText = CreateTxt(_rulesDrawer.transform, string.Empty, 10, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.84f, 0.92f, 0.98f));
            _rulesDrawerBodyText.supportRichText = true;
            SetRect(_rulesDrawerBodyText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(10f, 6f), new Vector2(-10f, -50f));
            _rulesDrawer.SetActive(false);

            // Live Arena Combat & Kill Feed Ticker (docked cleanly at Mid-Left below TacticalMinimap y=-412, well above CommsDrawer)
            _combatFeedPanel = CreatePanel(_arenaBattleHudRoot.transform, "ArenaCombatFeedPanel", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(16f, -530f), new Vector2(346f, -412f), new Color(0.03f, 0.06f, 0.10f, 0.86f));
            _combatFeedPanel.GetComponent<Image>().raycastTarget = false;
            var cfHdr = CreateTxt(_combatFeedPanel.transform, "COMBAT", 10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.54f, 0.88f, 1f));
            SetRect(cfHdr.rectTransform, new Vector2(0f, 1f), new Vector2(0.24f, 1f), new Vector2(8f, -18f), new Vector2(-2f, -2f));
            _combatFeedLockBtn = CreateBtn(_combatFeedPanel.transform, "LOCK", new Color(0.54f, 0.24f, 0.16f), () =>
            {
                if (!string.IsNullOrEmpty(_boundCombatFeedLockDesig))
                    OnArenaCockpitVerbRequested?.Invoke($"lock {_boundCombatFeedLockDesig}");
            });
            SetRect(_combatFeedLockBtn.GetComponent<RectTransform>(), new Vector2(0.24f, 1f), new Vector2(0.46f, 1f), new Vector2(0f, -18f), new Vector2(-2f, -2f));
            _combatFeedLockLabel = _combatFeedLockBtn.GetComponentInChildren<Text>();
            if (_combatFeedLockLabel != null) _combatFeedLockLabel.fontSize = 7;
            _combatFeedLockBtn.gameObject.SetActive(false);
            var cfFilterRow = CreatePanel(_combatFeedPanel.transform, "CombatFeedFilterRow", new Vector2(0.46f, 1f), new Vector2(1f, 1f), new Vector2(0f, -18f), new Vector2(-6f, -2f), Color.clear);
            var cfHlg = cfFilterRow.AddComponent<HorizontalLayoutGroup>();
            cfHlg.spacing = 2f; cfHlg.childControlWidth = true; cfHlg.childControlHeight = true; cfHlg.childForceExpandWidth = true;
            string[] arenaFilterKeys = { "all", "hits", "incoming", "alerts" };
            string[] arenaFilterLabels = { "ALL", "HITS", "INC", "WARN" };
            for (int f = 0; f < 4; f++)
            {
                string capturedKey = arenaFilterKeys[f];
                var fb = CreateBtn(cfFilterRow.transform, arenaFilterLabels[f], new Color(0.11f, 0.19f, 0.28f), () => SetArenaCombatFeedFilter(capturedKey));
                var fl = fb.GetComponentInChildren<Text>();
                if (fl != null) fl.fontSize = 7;
                _combatFeedFilterBtns[f] = fb;
                _combatFeedFilterBgs[f] = fb.GetComponent<Image>();
                _combatFeedFilterLabels[f] = fl;
            }
            RefreshArenaCombatFeedFilterVisuals();
            var cfList = CreatePanel(_combatFeedPanel.transform, "CombatFeedList", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(8f, 4f), new Vector2(-8f, -20f), Color.clear);
            var cfVlg = cfList.AddComponent<VerticalLayoutGroup>();
            cfVlg.spacing = 2f; cfVlg.childControlWidth = true; cfVlg.childControlHeight = true; cfVlg.childForceExpandWidth = true; cfVlg.childForceExpandHeight = true;
            for (int f = 0; f < MaxCombatFeedLines; f++)
            {
                var line = CreateTxt(cfList.transform, string.Empty, 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                line.supportRichText = true;
                line.gameObject.SetActive(false);
                _combatFeedLines.Add(line);
            }
            _combatFeedEmptyLabel = CreateTxt(_combatFeedPanel.transform, "No matching combat events.", 9, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.55f, 0.70f, 0.82f));
            SetRect(_combatFeedEmptyLabel.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(8f, 4f), new Vector2(-8f, -20f));
            _combatFeedEmptyLabel.gameObject.SetActive(false);
            _combatFeedPanel.SetActive(false);

            // Wrecked / Post-Match Debrief Card (appears cleanly center-screen when hull wrecked)
            _arenaDebriefCard = CreatePanel(_arenaBattleHudRoot.transform, "ArenaDebriefCard", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-240f, -72f), new Vector2(240f, 92f), new Color(0.05f, 0.06f, 0.11f, 0.96f));
            CreatePanel(_arenaDebriefCard.transform, "DebriefAccent", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -3f), Vector2.zero, new Color(0.95f, 0.26f, 0.22f, 0.95f));
            _arenaDebriefText = CreateTxt(_arenaDebriefCard.transform, string.Empty, 12, FontStyle.Normal, TextAnchor.UpperCenter, Color.white);
            _arenaDebriefText.supportRichText = true;
            SetRect(_arenaDebriefText.rectTransform, new Vector2(0f, 0.34f), new Vector2(1f, 1f), new Vector2(14f, 4f), new Vector2(-14f, -12f));

            var debriefBtns = CreatePanel(_arenaDebriefCard.transform, "DebriefActionsRow", new Vector2(0f, 0f), new Vector2(1f, 0.34f), new Vector2(12f, 10f), new Vector2(-12f, -4f), Color.clear);
            var dbHlg = debriefBtns.AddComponent<HorizontalLayoutGroup>();
            dbHlg.spacing = 6f; dbHlg.childControlWidth = true; dbHlg.childControlHeight = true; dbHlg.childForceExpandWidth = true;
            CreateBtn(debriefBtns.transform, "EXIT POD (exit)", new Color(0.62f, 0.18f, 0.18f), HandleDebriefExitClick);
            _debriefReplayBtn = CreateBtn(debriefBtns.transform, "REPLAY", new Color(0.18f, 0.44f, 0.34f), HandleDebriefWatchReplayClick);
            _debriefReplayBtnLabel = _debriefReplayBtn.GetComponentInChildren<Text>();
            _debriefCopyBtn = CreateBtn(debriefBtns.transform, "COPY DEBRIEF", new Color(0.24f, 0.36f, 0.50f), HandleDebriefCopyClick);
            _debriefCopyBtnLabel = _debriefCopyBtn.GetComponentInChildren<Text>();
            CreateBtn(debriefBtns.transform, "MATCH HISTORY", new Color(0.18f, 0.34f, 0.48f), () => OnCommandRequested?.Invoke("sim history"));
            CreateBtn(debriefBtns.transform, "KEEP WATCHING", new Color(0.22f, 0.26f, 0.34f), HandleDebriefDismissClick);
            _arenaDebriefCard.SetActive(false);

            _arenaBattleHudRoot.SetActive(false);
        }

        public string ArenaOpticsButtonSnapshot => _opticsBtnLabel != null ? _opticsBtnLabel.text : string.Empty;
        public string ArenaScoreboardSnapshot => _arenaScoreboardText != null ? _arenaScoreboardText.text : string.Empty;
        public bool IsShipSimDrillBannerVisible => _arenaShipSimBannerPanel != null && _arenaShipSimBannerPanel.activeSelf;
        public string ShipSimDrillBannerSnapshot => _arenaShipSimBannerText != null ? _arenaShipSimBannerText.text : string.Empty;

        public void UpdateArenaOpticsButton(int zoomLevel)
        {
            int lvl = Mathf.Clamp(zoomLevel, 0, 2);
            if (_opticsBtnLabel != null)
                _opticsBtnLabel.text = lvl == 2 ? "OPTICS 4x [Q]" : (lvl == 1 ? "OPTICS 2.5x [Q]" : "OPTICS 1x [Q]");
            if (_opticsBtnBg != null)
            {
                _opticsBtnBg.color = lvl == 2
                    ? new Color(0.14f, 0.56f, 0.68f, 0.98f)
                    : (lvl == 1 ? new Color(0.16f, 0.44f, 0.58f, 0.96f) : new Color(0.20f, 0.30f, 0.44f, 0.95f));
            }
        }

        private static string FormatCompactDuration(int totalSeconds)
        {
            int s = Mathf.Max(0, totalSeconds);
            int h = s / 3600;
            int m = (s % 3600) / 60;
            int rem = s % 60;
            if (h > 0) return $"{h}h {m:D2}m";
            if (m > 0) return $"{m}m {rem:D2}s";
            return $"{rem}s";
        }

        /// <summary>The orders to drive take as many rows as their names need, and what stands above them moves up.</summary>
        private void LayOutArenaBars()
        {
            const float around = 452f + 446f, gap = 4f, narrowest = 48f;
            float width = _arenaBattleHudRoot.GetComponent<RectTransform>().rect.width;
            float room = (width > 1f ? width : 1280f) - around - 16f;
            int columns = Mathf.Clamp(Mathf.FloorToInt((room + gap) / (narrowest + gap)), 1, _mobilityBarRect.childCount);
            int rows = (_mobilityBarRect.childCount + columns - 1) / columns;
            _mobilityGrid.cellSize = new Vector2((room + gap) / columns - gap, 20f);
            float top = 112f + 6f + rows * 22f;
            _mobilityBarRect.offsetMax = new Vector2(-446f, top);
            _arenaBarsTop = top + 6f;
            var detachment = _detachmentBar.GetComponent<RectTransform>();
            detachment.offsetMin = new Vector2(452f, _arenaBarsTop);
            detachment.offsetMax = new Vector2(-446f, _arenaBarsTop + 70f);
        }

        /// <summary>The new screen of a fight stands, so this one does not.</summary>
        internal bool StepsBackInFight { get; set; }

        public void RefreshArenaHud()
        {
            if (_arenaBattleHudRoot == null) return;
            bool active = _arena != null && _arena.IsArenaActive && !StepsBackInFight;
            _arenaBattleHudRoot.SetActive(active);

            if (!active) return;
            LayOutArenaBars();

            var s = _arena.State;
            string clockText = s.ClockRichText;
            string clockTag = clockText.Length > 0 ? $" · {clockText}" : string.Empty;
            string holdStr = s.Mode == "hold"
                ? $"  |  MATCH #{s.MatchId} [HOLD]{clockTag}"
                : $"  |  MATCH #{s.MatchId}{clockTag}";

            string tallyTag = !string.IsNullOrEmpty(s.ScoreText)
                ? $"  |  <color=#FFE066>{s.ScoreText}</color>"
                : string.Empty;

            string objTag = string.Empty;
            if (_arena != null && _arena.TryGetActiveObjectiveBearingDeg(out float objBrg, out float objRangeM, out string objLbl))
            {
                float radiusM = Math.Max(1, s.ObjectiveRadiusCells) * (_arena.TerrainGrid != null ? _arena.TerrainGrid.CellSizeM : 10f);
                string safeObj = MushProtocol.EscapeUnityRichText(objLbl);
                objTag = objRangeM <= radiusM
                    ? $"  |  <color=#55FF99><b>OBJ {safeObj}: ON POINT</b></color>"
                    : $"  |  <color=#77DDFF>OBJ {safeObj}: {Mathf.RoundToInt(objRangeM)}m @ {Mathf.RoundToInt(objBrg):000}°</color>";
            }

            bool hudPowerOff = IsArenaPowerOff(s);
            bool hudPowerStarting = IsArenaPowerStarting(s);
            bool hudPowerNotOnline = hudPowerOff || hudPowerStarting;
            bool hudAllDry = _arena != null && _arena.AreAllArenaWeaponsDry();
            bool suppressOffensiveScoreboard = s.IsWreck || hudPowerNotOnline || !s.Armed || hudAllDry;

            var closestThreat = s.IsWreck
                ? default
                : TacSimGroundCombatTactics.EvaluateClosestThreatAdvisory(s.Contacts, s.HeadingDeg);
            string threatTag = closestThreat.Found && (closestThreat.RearOrFlank || closestThreat.DangerClose)
                ? $"  |  {closestThreat.RichTag}"
                : string.Empty;
            var rearOpp = suppressOffensiveScoreboard
                ? default
                : TacSimGroundCombatTactics.EvaluateExposedRearOpportunity(s.Contacts, s.LockedDesignator);
            string rearTag = rearOpp.Found ? $"  |  {rearOpp.RichTag}" : string.Empty;
            var crippledOpp = suppressOffensiveScoreboard
                ? default
                : TacSimGroundCombatTactics.EvaluateCrippledFinishOpportunity(s.Contacts, s.LockedDesignator);
            string crippledTag = crippledOpp.Found ? $"  |  {crippledOpp.RichTag}" : string.Empty;
            var unscanned = s.IsWreck
                ? default
                : TacSimGroundCombatTactics.EvaluateUnscannedContactAdvisory(s.Contacts);
            string scanTag = unscanned.Found && unscanned.Unclassified ? $"  |  {unscanned.RichTag}" : string.Empty;

            _arenaScoreboardText.text =
                $"<color=#FF5544>RED ON SENSORS: {s.RedAliveCount}</color>    vs    <color=#55AAFF>BLUE ON SENSORS: {s.BlueAliveCount}</color>{holdStr}{objTag}{threatTag}{rearTag}{crippledTag}{scanTag}{tallyTag}";
            _arenaBannerText.text = !string.IsNullOrEmpty(s.MatchBanner)
                ? s.MatchBanner
                : (!string.IsNullOrEmpty(s.LastCatchupSummary) ? $"<color=#77DDFF>{MushProtocol.EscapeUnityRichText(s.LastCatchupSummary)}</color>" : string.Empty);

            if (_arenaShipSimBannerPanel != null && _arenaShipSimBannerText != null)
            {
                _arenaShipSimBannerPanel.SetActive(s.IsShipSimPod);
                if (s.IsShipSimPod)
                {
                    string safeHull = MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(s.ShipSimHullName) ? "SHIP POD" : s.ShipSimHullName.ToUpperInvariant());
                    string drillPart;
                    if (!string.IsNullOrEmpty(s.ActiveDrillId))
                    {
                        string title = MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(s.ActiveDrillTitle) ? s.ActiveDrillId.ToUpperInvariant() : s.ActiveDrillTitle);
                        string elapsed = TacSimArenaReplayModel.FormatClockText(s.ArenaClockMs);
                        string par = s.DrillTargetSeconds > 0 ? $" / PAR {TacSimArenaReplayModel.FormatClockText(s.DrillTargetSeconds * 1000L)}" : string.Empty;
                        string pb = s.DrillMyBestScore > 0 ? $" · <color=#FFE066>PB #{s.DrillMyBestRank} ({s.DrillMyBestScore}){FormatMedalRichTag(s.DrillMyBestMedal)}</color>" : string.Empty;
                        string pacePart = string.Empty;
                        if (!string.IsNullOrEmpty(s.DrillPaceTargetLabel) && s.DrillPaceTargetSeconds > 0)
                        {
                            long targetMs = s.DrillPaceTargetSeconds * 1000L;
                            long deltaSec = (targetMs - s.ArenaClockMs) / 1000L;
                            string safeTarget = MushProtocol.EscapeUnityRichText(s.DrillPaceTargetLabel);
                            string targetClock = TacSimArenaReplayModel.FormatClockText(targetMs);
                            string deltaCol = deltaSec >= 0 ? "#77FFAA" : "#FFAA55";
                            string deltaStr = deltaSec >= 0 ? $"+{deltaSec}s" : $"{deltaSec}s";
                            pacePart = $" · <color={deltaCol}>Pace {deltaStr} vs {safeTarget} {targetClock}</color>";
                        }
                        string leaderPart = string.Empty;
                        if (!string.IsNullOrEmpty(s.DrillLeaderPilot) && s.DrillLeaderScore > 0)
                        {
                            string safeLeader = MushProtocol.EscapeUnityRichText(s.DrillLeaderPilot);
                            string leaderClock = s.DrillLeaderElapsedSeconds > 0
                                ? $" · {TacSimArenaReplayModel.FormatClockText(s.DrillLeaderElapsedSeconds * 1000L)}"
                                : string.Empty;
                            leaderPart = $" · <color=#88EEFF>Leader: {safeLeader} ({s.DrillLeaderScore}{leaderClock})</color>";
                        }
                        drillPart = $"<color=#FFE066>DRILL: {title}</color> · {elapsed}{par}{pb}{leaderPart}{pacePart}";
                    }
                    else
                    {
                        string modeWord = MushProtocol.EscapeUnityRichText((s.Mode ?? "skirmish").ToUpperInvariant());
                        drillPart = $"<color=#77EECC>ONBOARD SIM · {safeHull}</color> ({modeWord})";
                    }

                    string transitPart;
                    if (!s.ShipSimDocked && !string.IsNullOrEmpty(s.ShipSimVoyageDest))
                    {
                        string dest = MushProtocol.EscapeUnityRichText(s.ShipSimVoyageDest);
                        string etaStr = s.ShipSimVoyageEtaSeconds > 0
                            ? $" · ETA {FormatCompactDuration(s.ShipSimVoyageEtaSeconds)}"
                            : string.Empty;
                        string lagStr = s.ShipSimRelayDelaySeconds > 0 ? $" · +{s.ShipSimRelayDelaySeconds}s lag" : string.Empty;
                        transitPart = $"<color=#66DDFF>TRANSIT → {dest} ({s.ShipSimVoyageProgressPct}%{etaStr}{lagStr})</color>";
                    }
                    else if (!s.ShipSimDocked)
                    {
                        string lagStr = s.ShipSimRelayDelaySeconds > 0 ? $" · +{s.ShipSimRelayDelaySeconds}s lag" : string.Empty;
                        transitPart = $"<color=#66DDFF>{safeHull} UNDER WAY{lagStr}</color>";
                    }
                    else
                    {
                        transitPart = $"<color=#77FFAA>{safeHull} DOCKED · PORT RELAY LIVE</color>";
                    }

                    _arenaShipSimBannerText.text = $"{drillPart}   |   {transitPart}";
                }
            }

            string pCol = s.Party == "R" ? "#FF6655" : "#55AAFF";
            string pwrCol = s.Power == "online" ? "#55FF99" : "#FFAA55";
            string gateTag = s.WeaponsFree
                ? "<color=#55FF99>[WEAPONS FREE]</color>"
                : "<color=#FFAA44>[HOLD FIRE]</color>";
            float setKph = _arena != null ? _arena.TargetCruiseSpeedKph : 0f;
            string safeCallsign = MushProtocol.EscapeUnityRichText(s.Callsign ?? string.Empty);
            string safeUnit = MushProtocol.EscapeUnityRichText((s.UnitType ?? string.Empty).Replace("tacsim.unit.", ""));
            string safePower = MushProtocol.EscapeUnityRichText((s.Power ?? string.Empty).ToUpperInvariant());
            string sectionsLine = string.Empty;
            if (s.Sections.Count > 0)
            {
                var secSb = new StringBuilder(128);
                secSb.Append("\nSECTIONS: ");
                int secCap = Mathf.Min(s.Sections.Count, 4);
                for (int si = 0; si < secCap; si++)
                {
                    if (si > 0) secSb.Append(" | ");
                    var sec = s.Sections[si];
                    int pct = sec.InternalsMax > 0 ? Mathf.Clamp(Mathf.RoundToInt(sec.Internals * 100f / sec.InternalsMax), 0, 100) : 0;
                    string sCol = pct <= 0 || string.Equals(sec.Condition, "destroyed", StringComparison.OrdinalIgnoreCase)
                        ? "#888894"
                        : (pct < 45 || string.Equals(sec.Condition, "crippled", StringComparison.OrdinalIgnoreCase)
                            ? "#FF5544"
                            : (pct < 80 ||
                               string.Equals(sec.Condition, "damaged", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(sec.Condition, "scarred", StringComparison.OrdinalIgnoreCase) ? "#FFCC55" : "#55FF99"));
                    string sName = MushProtocol.EscapeUnityRichText((sec.Id ?? "SEC").Replace("_", " ").ToUpperInvariant());
                    if (sName.Length > 7) sName = sName.Substring(0, 7);
                    secSb.Append($"<color={sCol}><b>{sName} {pct}%</b></color>");
                }
                sectionsLine = secSb.ToString();
            }
            string wpnReadinessRich = (s.IsWreck || hudPowerNotOnline || !s.Armed)
                ? string.Empty
                : TacSimGroundCombatTactics.FormatWeaponsReadinessRich(s.Weapons);
            string wpnPart = !string.IsNullOrEmpty(wpnReadinessRich) ? $"   {wpnReadinessRich}" : string.Empty;
            var armorAdv = s.IsWreck ? default : TacSimGroundCombatTactics.EvaluateOwnArmorAdvisory(s.Sections);
            string advPart = armorAdv.Valid && !string.IsNullOrEmpty(armorAdv.SummaryRich) ? $"   {armorAdv.SummaryRich}" : string.Empty;
            string floorTag = s.OddsFloorPercent > 0 ? $"   <color=#FFCC55><b>FLOOR {s.OddsFloorPercent}%</b></color>" : string.Empty;
            string scopeEcmTag = $"   {TacSimGroundCombatTactics.FormatScopeAndEcmBadgeRich(s.Scope, !s.IsWreck && !hudPowerNotOnline && s.HasEcm, s.EmconSilent)}";
            string rcvrTag = string.Empty;
            if (s.HasReceiver)
            {
                string rCol = s.ReceiverReachPercent < 50 ? "#FF5544" : "#FFBB44";
                ArenaReceiverJammingSnapshot = $"RCVR {s.ReceiverReachPercent}% ({s.ReceiverBudget}/{s.ReceiverBudgetMax})";
                rcvrTag = $"   <color={rCol}><b>[JAMMED RCVR {s.ReceiverReachPercent}% {s.ReceiverBudget}/{s.ReceiverBudgetMax}]</b></color>";
            }
            else
            {
                ArenaReceiverJammingSnapshot = string.Empty;
            }
            string modeTag = !string.IsNullOrEmpty(s.Mode) ? $"   <color=#AABBCC>[{MushProtocol.EscapeUnityRichText(s.Mode.ToUpperInvariant())}]</color>" : string.Empty;
            string ownObjTag = string.Empty;
            if (s.HasDynamicObjective)
            {
                float cellM = (_arena != null && _arena.TerrainGrid != null && _arena.TerrainGrid.CellSizeM > 0.1f)
                    ? _arena.TerrainGrid.CellSizeM
                    : 10f;
                float ownObjRangeM;
                float ownObjBrg;
                string ownObjLbl;
                if (_arena != null && _arena.TryGetActiveObjectiveBearingDeg(out float bDeg, out float rM, out string lbl))
                {
                    ownObjRangeM = rM;
                    ownObjBrg = bDeg;
                    ownObjLbl = string.IsNullOrEmpty(lbl) ? "OBJ" : lbl;
                }
                else
                {
                    float ox = (s.ObjectiveCellX + 0.5f) * cellM;
                    float oz = (s.ObjectiveCellY + 0.5f) * cellM;
                    float dx = ox - s.Xm;
                    float dz = oz - s.Zm;
                    ownObjRangeM = Mathf.Sqrt(dx * dx + dz * dz);
                    ownObjBrg = ownObjRangeM > 0.5f ? (((Mathf.Atan2(dx, dz) * Mathf.Rad2Deg) % 360f) + 360f) % 360f : s.HeadingDeg;
                    ownObjLbl = !string.IsNullOrEmpty(s.ObjectiveLetter) ? s.ObjectiveLetter : "OBJ";
                }
                string safeObjLbl = MushProtocol.EscapeUnityRichText(ownObjLbl.ToUpperInvariant());
                bool onObj = ownObjRangeM <= Mathf.Max(1f, s.ObjectiveRadiusCells * cellM);
                if (onObj)
                {
                    ArenaObjectiveStatusSnapshot = $"ON OBJ {ownObjLbl.ToUpperInvariant()}";
                    ownObjTag = $"   <color=#55FF99><b>[ON OBJ {safeObjLbl}]</b></color>";
                }
                else
                {
                    int distInt = Mathf.RoundToInt(ownObjRangeM);
                    int brgInt = Mathf.RoundToInt(ownObjBrg) % 360;
                    ArenaObjectiveStatusSnapshot = $"OBJ {ownObjLbl.ToUpperInvariant()} {distInt}m {brgInt:000}°";
                    ownObjTag = $"   <color=#FFDD55><b>[OBJ {safeObjLbl} {distInt}m {brgInt:000}°]</b></color>";
                }
            }
            else
            {
                ArenaObjectiveStatusSnapshot = string.Empty;
            }
            string mindBadge = TacSimGroundCombatTactics.FormatMindStatusBadgeRich(s.Mind);
            string mindTag = !string.IsNullOrEmpty(mindBadge) ? $"   {mindBadge}" : string.Empty;
            string balanceBadge = TacSimGroundCombatTactics.FormatGroundForceBalanceRich(s.Contacts, s.IsWreck);
            string balanceTag = !string.IsNullOrEmpty(balanceBadge) ? $"   {balanceBadge}" : string.Empty;
            string motorBadge = s.IsWreck
                ? string.Empty
                : TacSimGroundCombatTactics.FormatGroundMotorStatusRich(s.MotorGoal, s.MotorOutcome, s.Posture);
            string motorTag = !string.IsNullOrEmpty(motorBadge) ? $"   {motorBadge}" : string.Empty;
            string impactBadge = TacSimGroundCombatTactics.FormatIncomingHullImpactRich(s.RecentNotices);
            string impactTag = !string.IsNullOrEmpty(impactBadge) ? $"   {impactBadge}" : string.Empty;
            _arenaOwnArmorText.fontSize = s.Sections.Count > 0 ? 10 : 11;
            _arenaOwnArmorText.text =
                $"<color={pCol}><b>{safeCallsign}</b></color> [{safeUnit}]   PWR: <color={pwrCol}><b>{safePower}</b></color>  {gateTag}{floorTag}{scopeEcmTag}{rcvrTag}{modeTag}{ownObjTag}{mindTag}{balanceTag}\n" +
                $"SPD: <b>{s.SpeedKph:0} kph</b> <color=#99CCEE>(SET {setKph:0})</color>   HDG: <b>{s.HeadingDeg:000}°</b>   HEAT: <b>{s.Heat}/{s.HeatMax}</b>{motorTag}\n" +
                $"ARMOR — F: <b>{s.ArmorFrontPct}%</b> | L: <b>{s.ArmorLeftPct}%</b> | R: <b>{s.ArmorRightPct}%</b> | AFT: <b>{s.ArmorRearPct}%</b>{advPart}\n" +
                $"INTERNAL STRUCTURE: <b>{s.InternalsPct}%</b>{(s.IsWreck ? "  <color=#FF4444>[WRECKED]</color>" : "")}{impactTag}{wpnPart}{sectionsLine}";

            ArenaContactState lockedFireCt = null;
            bool hasLockedFireCt = !string.IsNullOrEmpty(s.LockedDesignator) &&
                _arena != null &&
                _arena.TryGetLockedContact(out lockedFireCt) &&
                lockedFireCt != null;
            bool lockedTargetWrecked = hasLockedFireCt && lockedFireCt.IsWreck;
            bool lockedTargetFriendly = hasLockedFireCt && TacSimGroundCombatTactics.IsFriendlyContact(lockedFireCt);
            bool lockedTargetNeutral = hasLockedFireCt && !lockedTargetFriendly && TacSimGroundCombatTactics.IsNeutralContact(lockedFireCt);
            bool suppressWeaponBest = lockedTargetWrecked || lockedTargetFriendly || lockedTargetNeutral;

            float? lockRangeForFit = null;
            if (!suppressWeaponBest && !string.IsNullOrEmpty(s.LockedDesignator))
            {
                if (s.LockRangeM > 0.5f)
                    lockRangeForFit = s.LockRangeM;
                else if (hasLockedFireCt)
                    lockRangeForFit = lockedFireCt.RangeM;
            }

            // Update visual thermal & volley heat projection bar
            var thermal = TacSimGroundCombatTactics.EvaluateThermalTelemetry(
                s.Heat,
                s.HeatMax,
                s.Overheated,
                (s.IsWreck || hudPowerNotOnline || !s.Armed) ? null : s.Weapons);
            if (_arenaHeatCurrentFill != null)
            {
                _arenaHeatCurrentFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(thermal.Percent / 100f), 1f);
                _arenaHeatCurrentFill.color = thermal.Overheated
                    ? new Color(0.95f, 0.22f, 0.18f, 0.94f)
                    : (thermal.Percent >= 80
                        ? new Color(0.94f, 0.36f, 0.18f, 0.92f)
                        : (thermal.Percent >= 55 ? new Color(0.92f, 0.70f, 0.22f, 0.90f) : new Color(0.20f, 0.72f, 0.88f, 0.88f)));
            }
            if (_arenaHeatVolleyFill != null)
            {
                _arenaHeatVolleyFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(thermal.VolleyProjectedPercent / 100f), 1f);
                _arenaHeatVolleyFill.color = thermal.VolleyWouldOverheat
                    ? new Color(1.0f, 0.24f, 0.18f, 0.55f)
                    : new Color(0.96f, 0.62f, 0.20f, 0.38f);
            }
            if (_arenaHeatBarLabel != null)
            {
                string volleyNote = thermal.ReadyVolleyHeat > 0
                    ? (thermal.VolleyWouldOverheat
                        ? $"  <color=#FF7766>+{thermal.ReadyVolleyHeat} VOLLEY OVERHEAT!</color>"
                        : $"  <color=#FFCC77>(+{thermal.ReadyVolleyHeat} VOLLEY)</color>")
                    : string.Empty;
                string stateTag = thermal.Overheated
                    ? " <color=#FF5544>[OVERHEATED]</color>"
                    : (thermal.Max > 0 ? $" <color=#99CCEE>(+{thermal.Headroom} MARGIN)</color>" : string.Empty);
                _arenaHeatBarLabel.text = $"HEAT {thermal.Current}/{thermal.Max} ({thermal.Percent}%){stateTag}{volleyNote}";
            }

            var bestLockWpn = suppressWeaponBest
                ? default
                : TacSimGroundCombatTactics.EvaluateBestWeaponForLock(s.Weapons, lockRangeForFit, s.Heat, s.HeatMax, s.Overheated);
            ArenaBestWeaponSlotIdSnapshot = bestLockWpn.Found ? (bestLockWpn.WeaponId ?? string.Empty) : string.Empty;
            if (!s.Armed)
            {
                _arenaWeaponText.text = "WPN: <b>UNARMED HULL</b>";
            }
            else if (s.Weapons.Count > 0)
            {
                var wsb = new StringBuilder(280);
                int showCount = Mathf.Min(s.Weapons.Count, 4);
                for (int i = 0; i < showCount; i++)
                {
                    if (i > 0) wsb.Append('\n');
                    var w = s.Weapons[i];
                    var fit = TacSimGroundCombatTactics.EvaluateWeaponFit(w, lockRangeForFit, s.Heat, s.HeatMax, s.Overheated);
                    bool isBest = bestLockWpn.Found && string.Equals(w.Id, bestLockWpn.WeaponId, StringComparison.OrdinalIgnoreCase);
                    bool wDry = w.RoundsMax > 0 && w.Rounds <= 0;
                    string rdy = s.IsWreck
                        ? "<color=#AA6666>OFFLINE</color>"
                        : (hudPowerOff
                            ? "<color=#99AABB>COLD</color>"
                            : (hudPowerStarting
                                ? "<color=#FFCC55>BOOT</color>"
                                : (wDry
                                    ? "<color=#FF5544>DRY</color>"
                                    : (w.Ready ? "<color=#55FF99>RDY</color>" : $"<color=#FFAA44>{w.ReadyInMs / 1000f:0.0}s</color>"))));
                    string ammoTxt = w.RoundsMax > 0 ? $"{w.Rounds}/{w.RoundsMax}" : $"{w.Rounds}";
                    string bandCol = fit.Fit == WeaponRangeFitKind.OutOfRange
                        ? "#FF6655"
                        : (fit.Fit == WeaponRangeFitKind.Close ? "#66FF99" : (fit.Fit == WeaponRangeFitKind.Effective ? "#77DDFF" : "#FFCC55"));
                    bool showRangeFit = !s.IsWreck && !hudPowerNotOnline && !wDry && fit.Fit != WeaponRangeFitKind.Unknown;
                    string bandTag = showRangeFit ? $" <color={bandCol}>[{fit.ShortBadge}]</color>" : string.Empty;
                    string heatTag = fit.IsColdGun
                        ? " <color=#88CCEE>COLD</color>"
                        : (!s.IsWreck && !hudPowerNotOnline && !wDry && fit.WouldOverheat
                            ? $" <color=#FF5544>+{w.HeatPerShot}H!</color>"
                            : $" <color=#FFBB66>+{w.HeatPerShot}H</color>");
                    string armSpec = TacSimGroundCombatTactics.FormatWeaponArmedSpecRich(w);
                    string armTxt = !string.IsNullOrEmpty(armSpec) ? $" {armSpec}" : string.Empty;
                    string bestTag = isBest ? " <color=#66FFAA><b>[BEST]</b></color>" : string.Empty;
                    string safeWpnId = MushProtocol.EscapeUnityRichText((w.Id ?? string.Empty).ToUpperInvariant());
                    wsb.Append($"<b>{safeWpnId}</b> [{rdy}]{bandTag} {ammoTxt}{heatTag}{armTxt}{bestTag}");
                }
                _arenaWeaponText.text = wsb.ToString();
            }
            else
            {
                _arenaWeaponText.text = "WPN: <b>UNARMED SCOUT</b>";
            }

            var wpnRdy = TacSimGroundCombatTactics.SummarizeWeaponsReadiness(s.Weapons);

            bool powerOff = hudPowerOff;
            bool powerStarting = hudPowerStarting;
            bool powerNotOnline = hudPowerNotOnline;

            if (_fireBtnLabel != null)
            {
                string lockTxt;
                if (s.IsWreck)
                {
                    lockTxt = "VEHICLE WRECKED";
                }
                else if (powerOff)
                {
                    lockTxt = "REACTOR COLD [Z]";
                }
                else if (powerStarting)
                {
                    lockTxt = "REACTOR STARTING...";
                }
                else if (!s.Armed)
                {
                    lockTxt = "UNARMED HULL";
                }
                else if (lockedTargetWrecked)
                {
                    lockTxt = "TARGET WRECKED [TAB]";
                }
                else if (lockedTargetFriendly)
                {
                    lockTxt = "FRIENDLY LOCKED [TAB]";
                }
                else if (wpnRdy.Total > 0 && wpnRdy.Dry == wpnRdy.Total)
                {
                    lockTxt = "OUT OF AMMO [DRY]";
                }
                else if (wpnRdy.Total > 0 && wpnRdy.Ready == 0 && wpnRdy.NextReadyMs > 0)
                {
                    lockTxt = $"RELOADING {wpnRdy.NextReadyMs / 1000f:0.0}s [SPACE]";
                }
                else
                {
                    lockTxt = !string.IsNullOrEmpty(s.LockedDesignator)
                        ? $"FIRE AT {s.LockedDesignator} ({s.LockHitPercent}% HIT) [SPACE]"
                        : "FIRE MAIN WEAPON [SPACE]";
                }
                _fireBtnLabel.text = lockTxt;
            }

            if (_arenaStartupBtn != null)
                _arenaStartupBtn.interactable = !s.IsWreck && powerOff;
            if (_arenaStartupBg != null)
                _arenaStartupBg.color = (!s.IsWreck && powerOff) ? new Color(0.18f, 0.56f, 0.40f) : new Color(0.12f, 0.22f, 0.20f);
            if (_arenaStartupLabel != null)
                _arenaStartupLabel.text = powerOff ? "STARTUP" : (powerStarting ? "STARTING..." : "POWER: ON");

            bool allStopActive = !s.IsWreck && Mathf.Abs(s.SpeedKph) < 1f;
            IsArenaAllStopActiveSnapshot = allStopActive;
            if (_arenaAllStopBtn != null)
                _arenaAllStopBtn.interactable = !s.IsWreck && !s.Immobile && !powerNotOnline;
            if (_arenaAllStopBg != null)
                _arenaAllStopBg.color = allStopActive ? new Color(0.62f, 0.42f, 0.16f) : new Color(0.36f, 0.26f, 0.16f);

            if (_arenaScanBtn != null)
                _arenaScanBtn.interactable = !s.IsWreck;
            if (_emconBtn != null)
                _emconBtn.interactable = !s.IsWreck && !powerNotOnline && s.HasEcm;
            if (_emconBtnLabel != null)
                _emconBtnLabel.text = s.IsWreck
                    ? "ECM OFF"
                    : (!s.HasEcm
                        ? "NO ECM"
                        : (powerOff
                            ? "ECM: COLD"
                            : (powerStarting
                                ? "ECM: BOOT"
                                : (s.EmconSilent ? "EMCON: OFF" : "EMCON: ON"))));
            if (_emconBtnBg != null)
                _emconBtnBg.color = (s.IsWreck || !s.HasEcm || powerNotOnline)
                    ? new Color(0.16f, 0.18f, 0.24f)
                    : (s.EmconSilent ? new Color(0.14f, 0.48f, 0.58f) : new Color(0.36f, 0.24f, 0.52f));

            bool helmUnarmed = !s.Armed;
            bool helmAllDry = _arena != null && _arena.AreAllArenaWeaponsDry();
            if (_arenaHelmWeaponsFreeBtn != null)
                _arenaHelmWeaponsFreeBtn.interactable = !s.IsWreck && !powerNotOnline && !helmUnarmed && !helmAllDry;
            if (_arenaWeaponsFreeLabel != null)
                _arenaWeaponsFreeLabel.text = helmUnarmed
                    ? "UNARMED"
                    : (helmAllDry ? "NO AMMO" : (s.WeaponsFree ? "FIRE FREE" : "HOLD FIRE"));
            if (_arenaWeaponsFreeBg != null)
                _arenaWeaponsFreeBg.color = (helmUnarmed || helmAllDry || powerNotOnline)
                    ? new Color(0.18f, 0.20f, 0.26f)
                    : (s.WeaponsFree ? new Color(0.64f, 0.20f, 0.18f) : new Color(0.24f, 0.30f, 0.44f));

            bool canMoveChassis = !s.IsWreck && !s.Immobile && !powerNotOnline;
            bool hasTacticalLock = !string.IsNullOrEmpty(s.LockedDesignator) && !lockedTargetWrecked;
            bool hasHostileLock = hasTacticalLock && !lockedTargetFriendly && !lockedTargetNeutral;
            if (_mobRevBtn != null) _mobRevBtn.interactable = canMoveChassis;
            if (_mobHalfBtn != null) _mobHalfBtn.interactable = canMoveChassis;
            if (_mobMaxBtn != null) _mobMaxBtn.interactable = canMoveChassis;
            if (_mobEvadeBtn != null) _mobEvadeBtn.interactable = canMoveChassis && hasHostileLock;
            if (_mobHdgNBtn != null) _mobHdgNBtn.interactable = canMoveChassis;
            if (_mobHdgEBtn != null) _mobHdgEBtn.interactable = canMoveChassis;
            if (_mobHdgSBtn != null) _mobHdgSBtn.interactable = canMoveChassis;
            if (_mobHdgWBtn != null) _mobHdgWBtn.interactable = canMoveChassis;
            if (_mobFlkLBtn != null) _mobFlkLBtn.interactable = canMoveChassis && hasHostileLock;
            if (_mobFlkRBtn != null) _mobFlkRBtn.interactable = canMoveChassis && hasHostileLock;
            if (_mobBreakBtn != null) _mobBreakBtn.interactable = canMoveChassis && hasHostileLock;
            if (_mobAngleBtn != null) _mobAngleBtn.interactable = canMoveChassis && hasHostileLock;
            if (_mobDriveHoldBtn != null) _mobDriveHoldBtn.interactable = canMoveChassis;
            if (_mobDriveOffBtn != null) _mobDriveOffBtn.interactable = !s.IsWreck;

            TacSimGroundCombatTactics.ComputeSpeedPresets(s.MaxSpeedKph, s.ReverseSpeedKph, out int revP, out int halfP, out int maxP);
            bool revActive = !s.Immobile && !s.IsWreck && !powerNotOnline && Mathf.Abs(s.SpeedKph - revP) <= 2f;
            bool halfActive = !s.Immobile && !s.IsWreck && !powerNotOnline && !revActive && Mathf.Abs(s.SpeedKph - halfP) <= 2f;
            bool maxActive = !s.Immobile && !s.IsWreck && !powerNotOnline && !revActive && !halfActive && Mathf.Abs(s.SpeedKph - maxP) <= 2f;
            ActiveArenaSpeedPresetSnapshot = revActive ? "REV" : (halfActive ? "HALF" : (maxActive ? "MAX" : string.Empty));
            if (_mobRevBg != null) _mobRevBg.color = revActive ? new Color(0.62f, 0.38f, 0.20f) : new Color(0.32f, 0.22f, 0.18f);
            if (_mobHalfBg != null) _mobHalfBg.color = halfActive ? new Color(0.18f, 0.50f, 0.68f) : new Color(0.16f, 0.30f, 0.42f);
            if (_mobMaxBg != null) _mobMaxBg.color = maxActive ? new Color(0.18f, 0.64f, 0.48f) : new Color(0.16f, 0.42f, 0.36f);

            bool hdgN = canMoveChassis && Mathf.Abs(Mathf.DeltaAngle(s.HeadingDeg, 0f)) <= 15f;
            bool hdgE = canMoveChassis && !hdgN && Mathf.Abs(Mathf.DeltaAngle(s.HeadingDeg, 90f)) <= 15f;
            bool hdgS = canMoveChassis && !hdgN && !hdgE && Mathf.Abs(Mathf.DeltaAngle(s.HeadingDeg, 180f)) <= 15f;
            bool hdgW = canMoveChassis && !hdgN && !hdgE && !hdgS && Mathf.Abs(Mathf.DeltaAngle(s.HeadingDeg, 270f)) <= 15f;
            ActiveArenaHeadingPresetSnapshot = hdgN ? "N" : (hdgE ? "E" : (hdgS ? "S" : (hdgW ? "W" : string.Empty)));
            Color hdgActiveCol = new Color(0.18f, 0.50f, 0.68f);
            Color hdgIdleCol = new Color(0.14f, 0.24f, 0.36f);
            if (_mobHdgNBg != null) _mobHdgNBg.color = hdgN ? hdgActiveCol : hdgIdleCol;
            if (_mobHdgEBg != null) _mobHdgEBg.color = hdgE ? hdgActiveCol : hdgIdleCol;
            if (_mobHdgSBg != null) _mobHdgSBg.color = hdgS ? hdgActiveCol : hdgIdleCol;
            if (_mobHdgWBg != null) _mobHdgWBg.color = hdgW ? hdgActiveCol : hdgIdleCol;

            bool motorLive = !s.IsWreck && !s.Immobile && !powerNotOnline && !string.IsNullOrEmpty(s.MotorGoal) && string.IsNullOrEmpty(s.MotorOutcome);
            ActiveArenaDriveSnapshot = motorLive ? $"DRIVING:{s.MotorGoal.Trim()}" : string.Empty;
            if (_mobDriveOffBg != null)
                _mobDriveOffBg.color = motorLive ? new Color(0.56f, 0.30f, 0.14f) : new Color(0.34f, 0.24f, 0.22f);
            if (_mobDriveOffLabel != null)
                _mobDriveOffLabel.text = motorLive ? $"DRV OFF ({s.MotorGoal.Trim().ToUpperInvariant()})" : "DRIVE OFF";

            bool ambushLive = !s.IsWreck && !powerNotOnline && !s.WeaponsFree && Mathf.Abs(s.SpeedKph) < 1f && (!s.HasEcm || s.EmconSilent);
            bool assaultLive = !s.IsWreck && !powerNotOnline && !helmUnarmed && !helmAllDry && !ambushLive && s.WeaponsFree && (!s.HasEcm || !s.EmconSilent);
            ActiveArenaStancePresetSnapshot = ambushLive ? "AMBUSH" : (assaultLive ? "ASSAULT" : string.Empty);
            if (_mobAmbushBtn != null) _mobAmbushBtn.interactable = !s.IsWreck;
            if (_mobAssaultBtn != null) _mobAssaultBtn.interactable = !s.IsWreck && !powerNotOnline && !helmUnarmed && !helmAllDry;
            if (_mobAmbushBg != null)
                _mobAmbushBg.color = ambushLive ? new Color(0.16f, 0.50f, 0.68f) : new Color(0.16f, 0.26f, 0.42f);
            if (_mobAssaultBg != null)
                _mobAssaultBg.color = assaultLive ? new Color(0.74f, 0.24f, 0.18f) : new Color(0.50f, 0.22f, 0.18f);

            // A hull with a pilot has no standing order of its own: the leader's order to it is in the
            // detachment block, as "HOLD" or "ADVANCE 14,18".
            string sqObj = s.IsWreck ? string.Empty
                : (s.Detachment?.MyOrder?.Objective ?? string.Empty).Trim().Split(' ')[0].ToLowerInvariant();
            bool sqEngage = sqObj == "engage";
            bool sqAdvance = sqObj == "advance";
            bool sqHold = sqObj == "hold";
            bool sqScreen = sqObj == "screen";
            bool sqWithdraw = sqObj == "withdraw";
            bool sqSupport = sqObj == "support";
            ActiveArenaSquadOrderSnapshot = sqEngage ? "ENGAGE"
                : (sqAdvance ? "ADVANCE"
                : (sqHold ? "HOLD"
                : (sqScreen ? "SCREEN"
                : (sqWithdraw ? "WITHDRAW"
                : (sqSupport ? "SUPPORT" : string.Empty)))));
            if (_squadEngageBtn != null) _squadEngageBtn.interactable = !s.IsWreck;
            if (_squadHoldBtn != null) _squadHoldBtn.interactable = !s.IsWreck;
            if (_squadScreenBtn != null) _squadScreenBtn.interactable = !s.IsWreck;
            if (_squadWithdrawBtn != null) _squadWithdrawBtn.interactable = !s.IsWreck;
            if (_squadSupportBtn != null) _squadSupportBtn.interactable = !s.IsWreck;
            if (_squadReleaseBtn != null) _squadReleaseBtn.interactable = !s.IsWreck;
            if (_squadEngageBg != null) _squadEngageBg.color = sqEngage ? new Color(0.76f, 0.28f, 0.16f) : new Color(0.52f, 0.24f, 0.16f);
            if (_squadAdvanceBg != null) _squadAdvanceBg.color = sqAdvance ? new Color(0.70f, 0.50f, 0.14f) : new Color(0.46f, 0.34f, 0.14f);
            if (_squadHoldBg != null) _squadHoldBg.color = sqHold ? new Color(0.18f, 0.54f, 0.68f) : new Color(0.20f, 0.36f, 0.46f);
            if (_squadScreenBg != null) _squadScreenBg.color = sqScreen ? new Color(0.20f, 0.52f, 0.72f) : new Color(0.24f, 0.34f, 0.46f);
            if (_squadWithdrawBg != null) _squadWithdrawBg.color = sqWithdraw ? new Color(0.72f, 0.40f, 0.16f) : new Color(0.46f, 0.28f, 0.16f);
            if (_squadSupportBg != null) _squadSupportBg.color = sqSupport ? new Color(0.16f, 0.62f, 0.48f) : new Color(0.20f, 0.40f, 0.36f);

            // Wave 203: Drive live readiness badges & heat sweep on Ground Combat `[1]` / `[4]` / `[5]` slots
            float heatFrac = s.HeatMax > 0 ? Mathf.Clamp01(s.Heat / (float)s.HeatMax) : 0f;
            string slot1Badge;
            Color slot1Color;
            if (s.IsWreck)
            {
                slot1Badge = "Wreck";
                slot1Color = new Color(0.86f, 0.42f, 0.36f, 0.92f);
            }
            else if (powerOff)
            {
                slot1Badge = "Cold";
                slot1Color = new Color(0.96f, 0.72f, 0.30f, 0.96f);
            }
            else if (powerStarting)
            {
                slot1Badge = "Boot";
                slot1Color = new Color(0.96f, 0.78f, 0.34f, 0.96f);
            }
            else if (lockedTargetWrecked)
            {
                slot1Badge = "Wreck";
                slot1Color = new Color(0.86f, 0.42f, 0.36f, 0.92f);
            }
            else if (lockedTargetFriendly)
            {
                slot1Badge = "Ally";
                slot1Color = new Color(0.42f, 0.78f, 1f, 0.96f);
            }
            else if (lockedTargetNeutral)
            {
                slot1Badge = "Neutral";
                slot1Color = new Color(0.66f, 0.81f, 0.90f, 0.96f);
            }
            else if (!s.Armed)
            {
                slot1Badge = "Unarmed";
                slot1Color = new Color(0.56f, 0.78f, 0.90f, 0.92f);
            }
            else if (wpnRdy.Total > 0 && wpnRdy.Dry == wpnRdy.Total)
            {
                slot1Badge = "Dry";
                slot1Color = new Color(0.95f, 0.42f, 0.36f, 0.95f);
            }
            else if (!string.IsNullOrEmpty(s.LockedDesignator))
            {
                bool hasDryWeapon = false;
                int bestLoadedHitPct = 0;
                bool hasLoadedHitPct = false;
                if (s.Weapons != null)
                {
                    for (int wi = 0; wi < s.Weapons.Count; wi++)
                    {
                        var w = s.Weapons[wi];
                        bool dry = w.RoundsMax > 0 && w.Rounds <= 0;
                        if (dry)
                        {
                            hasDryWeapon = true;
                        }
                        else if (w.HitPercent > 0 && (!hasLoadedHitPct || w.HitPercent > bestLoadedHitPct))
                        {
                            bestLoadedHitPct = w.HitPercent;
                            hasLoadedHitPct = true;
                        }
                    }
                }
                int displayHitPct = (hasDryWeapon && hasLoadedHitPct)
                    ? bestLoadedHitPct
                    : (s.LockHitPercent > 0 ? s.LockHitPercent : bestLoadedHitPct);
                slot1Badge = $"{displayHitPct}%";
                slot1Color = new Color(1f, 0.84f, 0.36f, 0.96f);
            }
            else
            {
                slot1Badge = "None";
                slot1Color = new Color(0.65f, 0.78f, 0.88f, 0.85f);
            }
            SetOverlaySlotStatus("Ground Combat", 0, slot1Badge, 0f, slot1Color);
            SetOverlaySlotStatus(
                "Ground Combat",
                3,
                s.IsWreck
                    ? "Down"
                    : (!s.HasEcm
                        ? "No ECM"
                        : (powerOff
                            ? "Cold"
                            : (powerStarting
                                ? "Boot"
                                : (s.EmconSilent ? "Silent" : "Active")))),
                0f,
                s.IsWreck
                    ? new Color(0.86f, 0.42f, 0.36f, 0.92f)
                    : (!s.HasEcm
                        ? new Color(0.58f, 0.66f, 0.74f, 0.85f)
                        : (powerNotOnline
                            ? new Color(0.96f, 0.74f, 0.32f, 0.96f)
                            : (s.EmconSilent ? new Color(0.48f, 0.92f, 1f, 0.96f) : new Color(0.75f, 0.86f, 0.95f, 0.85f)))));
            bool slot5Blocked = s.IsWreck || powerNotOnline || helmUnarmed || helmAllDry;
            string slot5Badge = s.IsWreck
                ? "Down"
                : (powerOff
                    ? "Cold"
                    : (powerStarting
                        ? "Boot"
                        : (helmUnarmed
                            ? "Unarmed"
                            : (helmAllDry ? "Dry" : (s.WeaponsFree ? "Free" : "Hold")))));
            Color slot5Color = s.IsWreck
                ? new Color(1f, 0.38f, 0.32f, 0.96f)
                : (powerNotOnline
                    ? new Color(0.96f, 0.74f, 0.32f, 0.96f)
                    : (helmUnarmed
                        ? new Color(0.56f, 0.78f, 0.90f, 0.92f)
                        : (helmAllDry || heatFrac > 0.75f
                            ? new Color(1f, 0.38f, 0.32f, 0.96f)
                            : new Color(0.48f, 0.98f, 0.70f, 0.95f))));
            SetOverlaySlotStatus(
                "Ground Combat",
                4,
                slot5Badge,
                slot5Blocked ? 0f : heatFrac,
                slot5Color);

            RebuildKeySpotButtonsIfChanged();
            SyncKeySpotButtonsState(s);
            UpdateAdvanceButtonVisual();
            UpdateDetachmentCommandDeck(s);
            UpdateMindStrip(s);
            UpdateStandingRulesAndWeaponDeck(s);
            UpdateArmorPaperDoll(s);
            UpdateTargetInspectionCard(s);
            UpdateCriticalAlertBar(s);
            UpdateCombatFeed(s);
            UpdateDebriefCard(s);
            UpdatePooledContactRows(s);
        }

        public bool IsArenaCriticalAlertVisible => _arenaCriticalAlertBar != null && _arenaCriticalAlertBar.activeSelf;
        public string ArenaCriticalAlertSnapshot => _arenaCriticalAlertText != null ? _arenaCriticalAlertText.text : string.Empty;
        public bool IsArenaVentInteractable => _arenaVentBtn != null && _arenaVentBtn.gameObject.activeSelf && _arenaVentBtn.interactable;
        public void ClickArenaVentForTests() => HandleArenaEmergencyVentClick();
        public bool IsArenaAlertNextTargetVisible => _arenaCriticalAlertBar != null && _arenaCriticalAlertBar.activeSelf && _arenaAlertNextTargetBtn != null && _arenaAlertNextTargetBtn.gameObject.activeSelf;
        public string ArenaAlertNextTargetSnapshot => _boundAlertNextTargetDesig;
        public bool ClickArenaAlertNextTargetForTests()
        {
            if (_arena?.State?.IsWreck == true || !IsArenaAlertNextTargetVisible || string.IsNullOrEmpty(_boundAlertNextTargetDesig))
                return false;
            OnArenaCockpitVerbRequested?.Invoke($"lock {_boundAlertNextTargetDesig}");
            return true;
        }
        public bool ClickArenaAlertRescanForTests()
        {
            if (_arena?.State?.IsWreck == true || _arenaCriticalAlertBar == null || !_arenaCriticalAlertBar.activeSelf || _arenaAlertRescanBtn == null || !_arenaAlertRescanBtn.gameObject.activeSelf || string.IsNullOrEmpty(_boundAlertRescanDesig))
                return false;
            OnArenaCockpitVerbRequested?.Invoke($"scan {_boundAlertRescanDesig}");
            return true;
        }

        private void HandleArenaEmergencyVentClick()
        {
            if (_arena?.State?.IsWreck == true) return;
            if (_arena?.State == null || _arena.State.Armed)
                OnArenaCockpitVerbRequested?.Invoke("fire hold");
            if (_arena?.State == null || (!_arena.State.Immobile && !_arena.IsPowerNotOnline))
                OnArenaCockpitVerbRequested?.Invoke("speed 0");
        }

        private void UpdateCriticalAlertBar(ArenaCockpitState s)
        {
            if (_arenaCriticalAlertBar == null) return;
            var alerts = TacSimGroundCombatTactics.EvaluateGroundCombatAlerts(s);
            if (alerts.Count == 0)
            {
                if (_arenaCriticalAlertBar.activeSelf) _arenaCriticalAlertBar.SetActive(false);
                return;
            }

            if (_arenaCriticalAlertRect != null)
            {
                bool simBannerVisible = _arenaShipSimBannerPanel != null && _arenaShipSimBannerPanel.activeSelf;
                float yTop = simBannerVisible ? -158f : -124f;
                SetRect(_arenaCriticalAlertRect, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-340f, yTop - 30f), new Vector2(340f, yTop));
            }

            bool anyVent = false;
            bool anyStartup = false;
            bool anyWeaponsFree = false;
            string rescanDesig = string.Empty;
            string nextTargetDesig = string.Empty;
            var sb = new StringBuilder(160);
            for (int i = 0; i < alerts.Count; i++)
            {
                var a = alerts[i];
                if (a.CanVent) anyVent = true;
                if (a.CanStartup) anyStartup = true;
                if (a.CanWeaponsFree) anyWeaponsFree = true;
                if (string.IsNullOrEmpty(rescanDesig) && !string.IsNullOrEmpty(a.RescanDesignator))
                    rescanDesig = a.RescanDesignator;
                if (string.IsNullOrEmpty(nextTargetDesig) && !string.IsNullOrEmpty(a.NextTargetDesignator))
                    nextTargetDesig = a.NextTargetDesignator;
                if (i > 0) sb.Append("  ·  ");
                string col = a.IsDanger ? "#FF6655" : "#FFCC55";
                sb.Append($"<color={col}><b>[{MushProtocol.EscapeUnityRichText(a.Label)}]</b></color> {MushProtocol.EscapeUnityRichText(a.Detail)}");
            }
            if (_arenaCriticalAlertText != null)
                _arenaCriticalAlertText.text = sb.ToString();
            if (_arenaVentBtn != null)
            {
                bool alertPowerNotOnline = _arena != null && _arena.IsPowerNotOnline;
                bool canHoldFire = s.Armed && s.WeaponsFree;
                bool canStopDrive = !s.Immobile && !alertPowerNotOnline && Mathf.Abs(s.SpeedKph) >= 1f;
                _arenaVentBtn.gameObject.SetActive(anyVent);
                _arenaVentBtn.interactable = anyVent && !s.IsWreck && (canHoldFire || canStopDrive);
            }
            if (_arenaAlertStartupBtn != null)
            {
                _arenaAlertStartupBtn.gameObject.SetActive(anyStartup && !s.IsWreck);
                _arenaAlertStartupBtn.interactable = anyStartup && !s.IsWreck;
            }
            if (_arenaWeaponsFreeBtn != null)
            {
                _arenaWeaponsFreeBtn.gameObject.SetActive(anyWeaponsFree && !anyStartup && !s.IsWreck);
                _arenaWeaponsFreeBtn.interactable = anyWeaponsFree && !anyStartup && !s.IsWreck;
            }
            _boundAlertRescanDesig = rescanDesig;
            if (_arenaAlertRescanBtn != null)
            {
                bool showRescan = !string.IsNullOrEmpty(rescanDesig) && !anyStartup && !anyWeaponsFree && !s.IsWreck;
                _arenaAlertRescanBtn.gameObject.SetActive(showRescan);
                _arenaAlertRescanBtn.interactable = showRescan;
            }
            _boundAlertNextTargetDesig = nextTargetDesig;
            if (_arenaAlertNextTargetBtn != null)
            {
                bool showNext = !string.IsNullOrEmpty(nextTargetDesig) && !anyStartup && !anyWeaponsFree && string.IsNullOrEmpty(rescanDesig) && !s.IsWreck;
                _arenaAlertNextTargetBtn.gameObject.SetActive(showNext);
                _arenaAlertNextTargetBtn.interactable = showNext;
                if (showNext && _arenaAlertNextTargetLabel != null)
                    _arenaAlertNextTargetLabel.text = $"NEXT {nextTargetDesig.ToUpperInvariant()}";
            }
            if (!_arenaCriticalAlertBar.activeSelf)
                _arenaCriticalAlertBar.SetActive(true);
        }

        public void ClickDebriefExitForTests() => HandleDebriefExitClick();
        public void ClickDebriefDismissForTests() => HandleDebriefDismissClick();
        public bool ClickDebriefWatchReplayForTests()
        {
            if (_arena?.State == null || _arena.State.MatchId == 0) return false;
            HandleDebriefWatchReplayClick();
            return true;
        }
        public bool ClickDebriefCopyForTests()
        {
            if (_arena?.State == null || !_arena.State.IsWreck) return false;
            HandleDebriefCopyClick();
            return !string.IsNullOrEmpty(LastCopiedDebriefSummary);
        }

        private void HandleDebriefCopyClick()
        {
            var s = _arena?.State;
            if (s == null) return;
            string summary = TacSimGroundCombatTactics.FormatGroundWreckDebriefSummary(s);
            if (string.IsNullOrEmpty(summary)) return;
            LastCopiedDebriefSummary = summary;
            _lastDebriefCopyMatchId = s.MatchId;
            try { GUIUtility.systemCopyBuffer = summary; } catch { }
            if (_debriefCopyBtnLabel != null)
                _debriefCopyBtnLabel.text = "COPIED";
        }

        private void HandleDebriefExitClick()
        {
            if (_arenaDebriefCard != null) _arenaDebriefCard.SetActive(false);
            OnArenaCockpitVerbRequested?.Invoke("exit");
        }

        private void HandleDebriefWatchReplayClick()
        {
            if (_arena?.State == null || _arena.State.MatchId == 0) return;
            OnCommandRequested?.Invoke($"sim replay {_arena.State.MatchId}");
        }

        private void HandleDebriefDismissClick()
        {
            if (_arena?.State != null)
            {
                if (_arena.State.MatchId > 0)
                    _dismissedDebriefMatchId = _arena.State.MatchId;
                else
                    _dismissedDebriefNoMatch = true;
            }
            else
            {
                _dismissedDebriefNoMatch = true;
            }
            if (_arenaDebriefCard != null) _arenaDebriefCard.SetActive(false);
        }

        private void UpdateDebriefCard(ArenaCockpitState s)
        {
            if (_arenaDebriefCard == null) return;
            if (s == null || !s.IsWreck)
                _dismissedDebriefNoMatch = false;
            bool dismissed = s != null && (s.MatchId > 0 ? _dismissedDebriefMatchId == s.MatchId : _dismissedDebriefNoMatch);
            bool shouldShow = s != null && s.IsWreck && !dismissed;
            if (_arenaDebriefCard.activeSelf != shouldShow)
                _arenaDebriefCard.SetActive(shouldShow);
            if (!shouldShow || _arenaDebriefText == null) return;

            string scoreTag = string.IsNullOrEmpty(s.ScoreText) ? "no shots" : s.ScoreText;
            string timeTag = s.ArenaClockMs > 0
                ? $"   |   TIME: <b>{TacSimArenaReplayModel.FormatClockText(s.ArenaClockMs)}</b>"
                : string.Empty;
            _arenaDebriefText.text =
                $"<color=#FF6655><b>VEHICLE DESTROYED — MATCH #{s.MatchId} DEBRIEF</b></color>\n" +
                $"SCORE: <b>{scoreTag}</b>{timeTag}   |   MODE: <b>{MushProtocol.EscapeUnityRichText((s.Mode ?? "skirmish").ToUpperInvariant())}</b>\n" +
                $"<color=#FF7766>RED ALIVE: {s.RedAliveCount}</color>   vs   <color=#66BBFF>BLUE ALIVE: {s.BlueAliveCount}</color>   |   HEAT: {s.Heat}/{s.HeatMax}";

            if (_debriefReplayBtn != null)
                _debriefReplayBtn.interactable = s.MatchId > 0;
            if (_debriefReplayBtnLabel != null)
                _debriefReplayBtnLabel.text = s.MatchId > 0 ? $"REPLAY #{s.MatchId}" : "REPLAY";
            if (_debriefCopyBtnLabel != null && _lastDebriefCopyMatchId != s.MatchId)
                _debriefCopyBtnLabel.text = "COPY DEBRIEF";
        }

        private void UpdateCombatFeed(ArenaCockpitState s)
        {
            if (_combatFeedPanel == null) return;
            var list = s?.RecentNotices;
            if (list == null || list.Count == 0)
            {
                if (_combatFeedPanel.activeSelf) _combatFeedPanel.SetActive(false);
                return;
            }

            if (!_combatFeedPanel.activeSelf) _combatFeedPanel.SetActive(true);
            int cAll = list.Count;
            int cHits = 0, cInc = 0, cAlrt = 0;
            for (int ci = 0; ci < list.Count; ci++)
            {
                var n = list[ci];
                if (MatchesArenaCombatFeedFilter(n, "hits")) cHits++;
                else if (MatchesArenaCombatFeedFilter(n, "incoming")) cInc++;
                else cAlrt++;
            }
            string[] feedBaseLbls = { "ALL", "HITS", "INC", "WARN" };
            string[] feedFilterKeys = { "all", "hits", "incoming", "alerts" };
            int[] feedCnts = { cAll, cHits, cInc, cAlrt };
            for (int fi = 0; fi < 4; fi++)
            {
                if (_combatFeedFilterLabels[fi] != null)
                    _combatFeedFilterLabels[fi].text = feedCnts[fi] > 0 ? $"{feedBaseLbls[fi]} ({feedCnts[fi]})" : feedBaseLbls[fi];
                if (_combatFeedFilterBtns[fi] != null)
                    _combatFeedFilterBtns[fi].interactable = fi == 0 || feedCnts[fi] > 0 || string.Equals(_arenaCombatFeedFilter, feedFilterKeys[fi], StringComparison.Ordinal);
            }
            var matched = new List<ArenaCombatNotice>(list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                if (MatchesArenaCombatFeedFilter(list[i], _arenaCombatFeedFilter))
                    matched.Add(list[i]);
            }
            int total = matched.Count;
            int shown = Mathf.Min(total, _combatFeedLines.Count);
            int startIdx = total - shown;
            for (int i = 0; i < shown; i++)
            {
                var line = _combatFeedLines[i];
                if (line == null) continue;
                line.text = FormatCombatFeedBadge(matched[startIdx + i]);
                if (!line.gameObject.activeSelf) line.gameObject.SetActive(true);
            }
            for (int i = shown; i < _combatFeedLines.Count; i++)
            {
                if (_combatFeedLines[i] != null && _combatFeedLines[i].gameObject.activeSelf)
                    _combatFeedLines[i].gameObject.SetActive(false);
            }
            string latestLockDesig = string.Empty;
            for (int i = matched.Count - 1; i >= 0; i--)
            {
                var mn = matched[i];
                if (mn == null || string.Equals(mn.Kind, "kill", StringComparison.OrdinalIgnoreCase)) continue;
                if (!MushProtocol.TryValidateSafeCommandToken(mn.Designator, out string safeFeedDesig, maxLen: 32))
                    continue;
                bool skipFeedTarget = false;
                if (s?.Contacts != null)
                {
                    for (int ci = 0; ci < s.Contacts.Count; ci++)
                    {
                        var ct = s.Contacts[ci];
                        if (ct != null && string.Equals(ct.Designator, safeFeedDesig, StringComparison.OrdinalIgnoreCase))
                        {
                            skipFeedTarget = ct.IsWreck || TacSimGroundCombatTactics.IsFriendlyContact(ct) || TacSimGroundCombatTactics.IsNeutralContact(ct);
                            break;
                        }
                    }
                }
                if (skipFeedTarget) continue;
                latestLockDesig = safeFeedDesig;
                break;
            }
            _boundCombatFeedLockDesig = latestLockDesig;
            bool feedTargetAlreadyLocked = !string.IsNullOrEmpty(latestLockDesig) && s != null &&
                string.Equals(s.LockedDesignator, latestLockDesig, StringComparison.OrdinalIgnoreCase);
            if (_combatFeedLockBtn != null)
            {
                bool showLock = !string.IsNullOrEmpty(latestLockDesig);
                _combatFeedLockBtn.gameObject.SetActive(showLock);
                _combatFeedLockBtn.interactable = showLock && s != null && !s.IsWreck && !feedTargetAlreadyLocked;
                var lockBg = _combatFeedLockBtn.GetComponent<Image>();
                if (lockBg != null)
                    lockBg.color = feedTargetAlreadyLocked ? new Color(0.14f, 0.56f, 0.40f) : new Color(0.54f, 0.24f, 0.16f);
                TacSimUiTheme.StayWhenOff(lockBg, feedTargetAlreadyLocked);
            }
            if (_combatFeedLockLabel != null && !string.IsNullOrEmpty(latestLockDesig))
                _combatFeedLockLabel.text = feedTargetAlreadyLocked
                    ? $"LOCKED {latestLockDesig.ToUpperInvariant()}"
                    : $"LOCK {latestLockDesig.ToUpperInvariant()}";
            if (_combatFeedEmptyLabel != null)
                _combatFeedEmptyLabel.gameObject.SetActive(shown == 0);
        }

        private static string FormatCombatFeedBadge(ArenaCombatNotice n)
        {
            if (n == null) return string.Empty;
            string desig = MushProtocol.EscapeUnityRichText(n.Designator ?? string.Empty);
            string sec = MushProtocol.EscapeUnityRichText((n.Section ?? string.Empty).Replace("_", " ").ToUpperInvariant());
            string wpn = MushProtocol.EscapeUnityRichText((n.Weapon ?? string.Empty).Replace("_", " ").ToUpperInvariant());
            switch (n.Kind)
            {
                case "kill":
                    return $"<color=#FF4444>[KILL]</color> <b>{desig}</b> DESTROYED!";
                case "target_section_lost":
                    return $"<color=#FFAA33>[CRIT]</color> <b>{desig}</b> {sec} DESTROYED";
                case "hit":
                    return $"<color=#77FFAA>[HIT]</color> <b>{desig}</b> {(string.IsNullOrEmpty(sec) ? wpn : sec)}{(n.Spent ? " (SPENT)" : "")}";
                case "miss":
                    return $"<color=#88BBDD>[MISS]</color> {(string.IsNullOrEmpty(wpn) ? "SHOT" : wpn)} -> {desig}";
                case "slot_fired":
                    return $"<color=#66DDFF>[AUTO #{n.Slot}]</color> {wpn} -> <b>{desig}</b> ({n.HitPercent}%)";
                case "struck":
                case "struck_spent":
                    return $"<color=#FF8844>[STRUCK]</color> OWN {(string.IsNullOrEmpty(sec) ? "HULL" : sec)} HIT";
                case "section_lost":
                    return $"<color=#FF3333>[BREACH]</color> LOST {(string.IsNullOrEmpty(sec) ? "SECTION" : sec)}!";
                case "destroyed":
                    return "<color=#FF2222>[WRECK]</color> VEHICLE DESTROYED!";
                case "disabled":
                    return "<color=#FF6633>[IMMOB]</color> MOBILITY DISABLED";
                case "refused":
                case "blocked":
                    string why = MushProtocol.EscapeUnityRichText(!string.IsNullOrEmpty(n.Refusal) ? n.Refusal : n.Cause);
                    string wpnTag = !string.IsNullOrEmpty(wpn) ? $"{wpn} " : string.Empty;
                    string extra = n.DetailSecs > 0.05f
                        ? $" ({n.DetailSecs:0.#}s)"
                        : (n.DetailFloorPercent > 0 ? $" (FLOOR {n.DetailFloorPercent}%)" : string.Empty);
                    return $"<color=#FFAA44>[WARN]</color> {wpnTag}{(string.IsNullOrEmpty(why) ? n.Kind : why).ToUpperInvariant()}{extra}";
                case "emcon_on":
                    return n.DetailRadiusM > 1f
                        ? $"<color=#CC88FF>[ECM]</color> POD ACTIVE ({n.DetailRadiusM:0}m RADIUS)"
                        : "<color=#CC88FF>[ECM]</color> POD ACTIVE";
                case "emcon_off":
                    return "<color=#88CCEE>[ECM]</color> EMCON SILENT";
                case "identified":
                    string wasTag = !string.IsNullOrEmpty(n.Was) ? $"{MushProtocol.EscapeUnityRichText(n.Was)} -> " : string.Empty;
                    return $"<color=#FFEE66>[ID]</color> {wasTag}<b>{desig}</b>";
                case "unidentified_again":
                    return $"<color=#CCAA66>[ID]</color> LOST ID ON {desig}";
                case "receiver_degraded":
                    return "<color=#FFCC44>[ECM]</color> SENSOR REACH DEGRADED";
                case "receiver_clear":
                    return "<color=#66EEAA>[ECM]</color> RECEIVER CLEAR";
                case "drive_arrived":
                    return "<color=#66EEFF>[NAV]</color> WAYPOINT ARRIVED";
                case "drive_no_route":
                    return "<color=#FF9955>[NAV]</color> NO ROUTE TO WAYPOINT";
                case "locked":
                    return $"<color=#FFEE66>[LOCK]</color> ACQUIRED <b>{desig}</b>";
                case "lock_lost":
                    return $"<color=#AA9988>[LOCK]</color> LOST {desig}";
                default:
                    string safeText = MushProtocol.EscapeUnityRichText(n.Text ?? n.Kind ?? string.Empty);
                    if (safeText.Length > 42) safeText = safeText.Substring(0, 42) + "...";
                    return $"<color=#AACCDE>[TAC]</color> {safeText}";
            }
        }

        public void ClickAutoLockToggleForTests() => HandleAutoLockRuleClick();
        public void ClickAutoFireToggleForTests() => HandleAutoFireRuleClick();
        public void CycleAutoFireOddsForTests() => CycleAutoFireOddsPreset();
        public void ClickWeaponSlotButtonForTests(int index) => FireWeaponSlotAt(index);
        public void ClickScanLockedTargetForTests() => HandleScanLockedTargetClick();
        public void ClickMindProfileForTests(int index) => HandleMindProfileClick(index);
        public void ClickMindPostureForTests(string postureWord) => HandleMindPostureClick(postureWord);
        public void ToggleRulesDrawerForTests() => ToggleRulesDrawer();
        public void ClickRemoveStandingRulePillForTests(int index) => HandleRemoveStandingRuleClick(index);

        private void ToggleRulesDrawer()
        {
            _rulesDrawerOpen = !_rulesDrawerOpen;
            if (_arena?.State != null)
                UpdateRulesDrawer(_arena.State);
            else if (_rulesDrawer != null)
                _rulesDrawer.SetActive(_rulesDrawerOpen);
        }

        private void HandleRemoveStandingRuleClick(int index)
        {
            if (_arena == null || _arena.State?.IsWreck == true || index < 0 || index >= _ruleChipPool.Count) return;
            int slot = _ruleChipPool[index].BoundSlot;
            if (slot > 0)
                _arena.ClearStandingRuleSlot(slot);
        }

        private void HandleClearAllStandingRulesClick()
        {
            if (_arena == null || _arena.State?.IsWreck == true) return;
            for (int i = 0; i < _ruleChipPool.Count; i++)
            {
                if (_ruleChipPool[i].Root != null && _ruleChipPool[i].Root.activeSelf && _ruleChipPool[i].BoundSlot > 0)
                    _arena.ClearStandingRuleSlot(_ruleChipPool[i].BoundSlot);
            }
        }

        private void HandleMindProfileClick(int index)
        {
            if (_arena == null || _arena.State?.IsWreck == true || index < 0 || index >= _mindProfilePool.Count) return;
            var mind = _arena.State?.Mind;
            if (mind != null && (mind.IsOff || string.Equals(mind.ClassWord, "0", StringComparison.OrdinalIgnoreCase) || _arena.State.IsMindSwitchCoolingDown))
                return;
            string prof = _mindProfilePool[index].BoundProfileName;
            if (!string.IsNullOrEmpty(prof))
                _arena.SwitchMindProfile(prof);
        }

        private void HandleMindPostureClick(string postureWord)
        {
            if (_arena == null || _arena.State?.IsWreck == true) return;
            var mind = _arena.State?.Mind;
            if (mind != null && (mind.IsOff || string.Equals(mind.ClassWord, "0", StringComparison.OrdinalIgnoreCase)))
                return;
            _arena.SetHullPosture(postureWord);
        }

        private void UpdateMindStrip(ArenaCockpitState s)
        {
            if (_mindStrip == null) return;
            var mind = s?.Mind;
            bool hasRulesOrOrder = s != null && (s.Rules.Count > 0 || s.StandingOrder != null);
            if (mind == null && !hasRulesOrOrder)
            {
                if (_mindStrip.activeSelf) _mindStrip.SetActive(false);
                if (_rulesDrawer != null && _rulesDrawer.activeSelf) _rulesDrawer.SetActive(false);
                return;
            }

            // Dynamically stack cleanly above DetachmentBar when present, else directly above ArenaMobilityBar
            float yBot = _arenaBarsTop + ((_detachmentBar != null && _detachmentBar.activeSelf) ? 76f : 0f);
            if (_mindStripRect != null)
                SetRect(_mindStripRect, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(452f, yBot), new Vector2(-446f, yBot + 36f));

            if (!_mindStrip.activeSelf) _mindStrip.SetActive(true);

            bool switchCooling = s != null && s.IsMindSwitchCoolingDown;
            long switchCooldownRemMs = s != null ? s.MindSwitchCooldownRemainingMs : 0L;
            bool mindOnRom = mind != null && (mind.IsOff || string.Equals(mind.ClassWord, "0", StringComparison.OrdinalIgnoreCase));

            if (_mindHeaderText != null)
            {
                if (mind != null)
                {
                    string safeName = string.IsNullOrEmpty(mind.Name)
                        ? "OWN MIND"
                        : MushProtocol.EscapeUnityRichText(mind.Name.ToUpperInvariant());
                    string classBadge = !string.IsNullOrEmpty(mind.ClassWord)
                        ? $" [{MushProtocol.EscapeUnityRichText(mind.ClassWord)}/{MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(mind.CoreWord) ? "-" : mind.CoreWord)}]"
                        : string.Empty;
                    string stateTag = mindOnRom ? " <color=#FF9966>[ROM]</color>" : string.Empty;
                    string cdTag = switchCooling ? $" <color=#FFCC55>CD {switchCooldownRemMs / 1000f:0.0}s</color>" : string.Empty;
                    _mindHeaderText.text = $"MIND: <b>{safeName}</b>{classBadge}{stateTag}{cdTag}";
                }
                else
                {
                    _mindHeaderText.text = $"STANDING RULES ({s.Rules.Count})";
                }
            }

            int shown = mind != null ? Mathf.Min(mind.Profiles.Count, _mindProfilePool.Count) : 0;
            for (int i = 0; i < shown; i++)
            {
                var slot = _mindProfilePool[i];
                string pName = mind.Profiles[i];
                bool isActive = i == mind.ActiveIndex;
                slot.BoundProfileName = pName;
                if (slot.Label != null)
                    slot.Label.text = isActive ? $"● {pName.ToUpperInvariant()}" : pName.ToUpperInvariant();
                if (slot.Background != null)
                    slot.Background.color = isActive ? new Color(0.14f, 0.52f, 0.34f) : ((switchCooling || mindOnRom) ? new Color(0.16f, 0.20f, 0.28f) : new Color(0.14f, 0.28f, 0.42f));
                if (slot.Button != null)
                    slot.Button.interactable = !s.IsWreck && !mindOnRom && !isActive && !switchCooling;
                TacSimUiTheme.StayWhenOff(slot.Background, isActive);
                if (slot.Root != null && !slot.Root.activeSelf)
                    slot.Root.SetActive(true);
            }
            for (int i = shown; i < _mindProfilePool.Count; i++)
            {
                _mindProfilePool[i].BoundProfileName = string.Empty;
                if (_mindProfilePool[i].Root != null && _mindProfilePool[i].Root.activeSelf)
                    _mindProfilePool[i].Root.SetActive(false);
            }

            string curPosture = (s.Posture ?? "return").Trim().ToLowerInvariant();
            foreach (var kv in _postureButtons)
            {
                bool isCur = string.Equals(kv.Key, curPosture, StringComparison.OrdinalIgnoreCase);
                if (kv.Value.bg != null)
                {
                    kv.Value.bg.color = (s.IsWreck || mindOnRom)
                        ? new Color(0.16f, 0.20f, 0.28f)
                        : (isCur ? new Color(0.48f, 0.36f, 0.14f) : new Color(0.14f, 0.22f, 0.32f));
                }
                if (kv.Value.btn != null)
                    kv.Value.btn.interactable = !s.IsWreck && !mindOnRom && !isCur;
                TacSimUiTheme.StayWhenOff(kv.Value.bg, isCur && !s.IsWreck && !mindOnRom);
            }

            if (_rulesToggleBtnLabel != null)
                _rulesToggleBtnLabel.text = s.Rules.Count > 0 ? $"RULES ({s.Rules.Count})" : "RULES";

            UpdateRulesDrawer(s, yBot + 40f);
        }

        private void UpdateRulesDrawer(ArenaCockpitState s, float? forcedBottomY = null)
        {
            if (_rulesDrawer == null) return;
            bool show = _rulesDrawerOpen && s != null;
            if (_rulesDrawer.activeSelf != show)
                _rulesDrawer.SetActive(show);
            if (!show) return;

            if (_rulesDrawerRect != null)
            {
                float yBot = forcedBottomY ?? _arenaBarsTop + ((_detachmentBar != null && _detachmentBar.activeSelf) ? 116f : 40f);
                SetRect(_rulesDrawerRect, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(452f, yBot), new Vector2(-446f, yBot + 122f));
            }

            int ruleCount = Mathf.Min(s.Rules.Count, _ruleChipPool.Count);
            if (_rulesClearAllBtn != null)
                _rulesClearAllBtn.interactable = !s.IsWreck && ruleCount > 0;
            for (int i = 0; i < ruleCount; i++)
            {
                var r = s.Rules[i];
                var chip = _ruleChipPool[i];
                chip.BoundSlot = r.Slot;
                string extra = !string.IsNullOrEmpty(r.Weapon)
                    ? $" {r.Weapon.ToUpperInvariant()}"
                    : (r.MinPercent > 0 ? $" >={r.MinPercent}%" : string.Empty);
                if (chip.Label != null)
                    chip.Label.text = $"S{r.Slot} {r.Action.ToUpperInvariant()}{extra} ×";
                if (chip.Button != null)
                    chip.Button.interactable = !s.IsWreck;
                if (chip.Root != null && !chip.Root.activeSelf)
                    chip.Root.SetActive(true);
            }
            for (int i = ruleCount; i < _ruleChipPool.Count; i++)
            {
                _ruleChipPool[i].BoundSlot = 0;
                if (_ruleChipPool[i].Root != null && _ruleChipPool[i].Root.activeSelf)
                    _ruleChipPool[i].Root.SetActive(false);
            }

            if (_rulesDrawerBodyText != null)
            {
                var sb = new StringBuilder(240);
                if (s.StandingOrder != null)
                {
                    var ord = s.StandingOrder;
                    string objUp = MushProtocol.EscapeUnityRichText((ord.Objective ?? string.Empty).ToUpperInvariant());
                    string dest = ord.HasToCell
                        ? $" -> ({ord.ToCellX},{ord.ToCellY})"
                        : (!string.IsNullOrEmpty(ord.Target) ? $" -> {MushProtocol.EscapeUnityRichText(ord.Target)}" : string.Empty);
                    string hf = ord.HoldFire ? " <color=#FFAA44>[HOLD FIRE]</color>" : string.Empty;
                    sb.Append($"<color=#FFEE66>ORDER:</color> <b>{objUp}</b>{dest}{hf}\n");
                }
                if (s.Mind != null)
                {
                    string schema = !string.IsNullOrEmpty(s.Mind.CardSchema) ? $" ({MushProtocol.EscapeUnityRichText(s.Mind.CardSchema)})" : string.Empty;
                    if (s.Mind.SealedRules.Count > 0)
                    {
                        sb.Append($"<color=#77DDFF>SEALED MIND{schema}:</color> ");
                        int cap = Mathf.Min(s.Mind.SealedRules.Count, 4);
                        for (int i = 0; i < cap; i++)
                        {
                            if (i > 0) sb.Append("  |  ");
                            sb.Append(MushProtocol.EscapeUnityRichText(s.Mind.SealedRules[i]));
                        }
                    }
                    else
                    {
                        sb.Append($"<color=#77DDFF>SEALED MIND{schema}:</color> No sealed rules listed.");
                    }
                    if (s.Mind.Channels.Count > 0)
                    {
                        sb.Append("  |  <color=#88EEAA>CHANNELS:</color> ");
                        for (int i = 0; i < s.Mind.Channels.Count; i++)
                        {
                            if (i > 0) sb.Append(", ");
                            sb.Append(MushProtocol.EscapeUnityRichText(s.Mind.Channels[i].ToUpperInvariant()));
                        }
                    }
                }
                else if (s.Rules.Count == 0)
                {
                    sb.Append("No active standing rules. Toggle AUTO-LOCK or AUTO-FIRE to arm.");
                }
                _rulesDrawerBodyText.text = sb.ToString();
            }
        }

        /// <summary>One press of a fire button. A neutral lock is asked about once for the press, not for each order.</summary>
        private void RequestArenaFire(params string[] orders)
        {
            if (_arena != null && !_arena.MayFireAtLock()) return;
            foreach (string order in orders)
                OnArenaCockpitVerbRequested?.Invoke(order);
        }

        private void HandleFireBestLockedTargetClick()
        {
            if (_arena == null || _arena.State == null || _arena.State.IsWreck) return;
            if (_targetFireBestBtn != null && !_targetFireBestBtn.interactable) return;
            if (!string.IsNullOrEmpty(_boundTargetBestWeaponId) &&
                MushProtocol.TryValidateSafeCommandToken(_boundTargetBestWeaponId, out string safeWpn))
            {
                RequestArenaFire($"fire {safeWpn}");
            }
            else
            {
                RequestArenaFire("fire");
            }
        }

        private void HandleVolleyLockedTargetClick()
        {
            if (_arena == null || _arena.State == null || _arena.State.IsWreck) return;
            if (_targetVolleyBtn != null && !_targetVolleyBtn.interactable) return;
            if (_boundTargetVolleyCommands != null && _boundTargetVolleyCommands.Length > 0)
                RequestArenaFire(_boundTargetVolleyCommands);
        }

        private void HandleScanLockedTargetClick()
        {
            if (_arena == null || _arena.State == null || _arena.State.IsWreck) return;
            if (_arena.TryGetLockedContact(out var lockedCt) && lockedCt != null && lockedCt.IsWreck) return;
            string desig = _arena.State.LockedDesignator;
            if (!MushProtocol.TryValidateSafeCommandToken(desig, out string safeDesig))
                return;
            OnArenaCockpitVerbRequested?.Invoke($"scan {safeDesig}");
        }

        private void HandleFaceLockedTargetClick()
        {
            _arena?.FaceLockedTarget();
        }

        private void HandleInterceptLockedTargetClick()
        {
            _arena?.InterceptLockedTarget();
        }

        private void HandleSquadEngageLockedTargetClick()
        {
            _arena?.EngageLockedTargetWithSquad();
        }

        private void HandleNextHostileFromTargetCardClick()
        {
            if (_arena == null || _arena.State?.IsWreck == true) return;
            if (!_arena.TryCycleHostileDesignator(+1, out string nextDesig, out _, out int total) ||
                total <= 0 ||
                string.Equals(nextDesig, _arena.State?.LockedDesignator, StringComparison.OrdinalIgnoreCase) ||
                !MushProtocol.TryValidateSafeCommandToken(nextDesig, out string safeNext))
            {
                return;
            }
            OnArenaCockpitVerbRequested?.Invoke($"lock {safeNext}");
        }

        private void UpdateTargetInspectionCard(ArenaCockpitState s)
        {
            if (_targetInspectCard == null) return;
            if (_arena == null || s == null || !_arena.TryGetLockedContact(out var ct) || ct == null)
            {
                IsArenaFacingLockedTarget = false;
                IsArenaArmorAngledSnapshot = false;
                ActiveArenaManeuverAspectSnapshot = string.Empty;
                if (_mobFlkLBg != null) _mobFlkLBg.color = new Color(0.18f, 0.34f, 0.48f);
                if (_mobFlkRBg != null) _mobFlkRBg.color = new Color(0.18f, 0.34f, 0.48f);
                if (_mobBreakBg != null) _mobBreakBg.color = new Color(0.42f, 0.24f, 0.24f);
                if (_mobAngleBg != null) _mobAngleBg.color = new Color(0.28f, 0.34f, 0.44f);
                IsArenaInterceptingLockedTarget = false;
                if (_targetInterceptBg != null) _targetInterceptBg.color = new Color(0.16f, 0.44f, 0.36f);
                if (_targetInterceptLabel != null) _targetInterceptLabel.text = "DRIVE";
                if (_targetInspectCard.activeSelf) _targetInspectCard.SetActive(false);
                return;
            }

            if (!_targetInspectCard.activeSelf) _targetInspectCard.SetActive(true);

            bool targetIsFriendly = TacSimGroundCombatTactics.IsFriendlyContact(ct);
            bool targetIsNeutral = !targetIsFriendly && TacSimGroundCombatTactics.IsNeutralContact(ct);
            bool suppressOffensive = ct.IsWreck || targetIsFriendly || targetIsNeutral;
            int tgtWpnTotal = s.Weapons != null ? s.Weapons.Count : 0;
            int tgtWpnNonDry = 0;
            if (s.Weapons != null)
            {
                for (int wi = 0; wi < s.Weapons.Count; wi++)
                {
                    var ww = s.Weapons[wi];
                    if (ww != null && (ww.RoundsMax <= 0 || ww.Rounds > 0))
                        tgtWpnNonDry++;
                }
            }
            bool powerOff = IsArenaPowerOff(s);
            bool powerStarting = IsArenaPowerStarting(s);
            bool powerNotOnline = powerOff || powerStarting;
            bool ownUnarmed = !s.Armed;
            bool ownAllDry = tgtWpnTotal > 0 && tgtWpnNonDry == 0;
            bool suppressWeaponReadouts = suppressOffensive || s.IsWreck || powerNotOnline || ownUnarmed || ownAllDry;
            string safeDesig = MushProtocol.EscapeUnityRichText(ct.Designator ?? string.Empty);
            string safeClass = MushProtocol.EscapeUnityRichText((ct.ClassLabel ?? "unit").ToUpperInvariant());
            string aspectUpper = (ct.Aspect ?? "front").ToUpperInvariant();
            string aspectCol = aspectUpper == "REAR"
                ? "#66FF99"
                : (aspectUpper == "LEFT" || aspectUpper == "RIGHT") ? "#FFCC55" : "#99CCEE";
            string aspectBadge = aspectUpper == "REAR"
                ? $"<color={aspectCol}><b>REAR EXPOSED</b></color>"
                : $"<color={aspectCol}><b>{aspectUpper}</b></color>";
            string bandTag = !string.IsNullOrEmpty(ct.Band) ? $" ({MushProtocol.EscapeUnityRichText(ct.Band.ToUpperInvariant())})" : string.Empty;
            string moveTag = ct.IsWreck
                ? "<color=#FF5555>[WRECK]</color>"
                : (ct.Moving ? "<color=#66EEFF>[MOVING]</color>" : "<color=#8899AA>[STATIC]</color>");
            string ageTag = ct.AgeMs >= 1000 ? $"{ct.AgeMs / 1000f:0.0}s" : $"{ct.AgeMs}ms";

            string arcBadge = TacSimGroundCombatTactics.FormatRelativeArcBadge(ct.BearingDeg, s.HeadingDeg);
            string clockBadge = TacSimGroundCombatTactics.FormatClockPosition(ct.BearingDeg, s.HeadingDeg);
            var ti = _arena.CurrentTerrainIntel;
            string coverAndLosTag = string.Empty;
            if (!suppressOffensive && ti.HasTargetSample)
            {
                if (ti.TargetHasCover && !string.IsNullOrEmpty(ti.TargetCoverLabel))
                    coverAndLosTag += $"  |  COVER: <color=#FBBF24><b>{MushProtocol.EscapeUnityRichText(ti.TargetCoverLabel)}</b></color>";
                if (ti.IsLineOfSightObstructed && !string.IsNullOrEmpty(ti.LineOfSightStatus))
                    coverAndLosTag += $"  |  LOS: <color=#FF7755><b>{MushProtocol.EscapeUnityRichText(ti.LineOfSightStatus)}</b></color>";
            }
            var sb = new StringBuilder(240);
            string lockHeader = targetIsFriendly && !ct.IsWreck
                ? $"<color=#66CCFF><b>LOCK {safeDesig} [ALLY]</b></color>"
                : (targetIsNeutral && !ct.IsWreck
                    ? $"<color=#A8CEE4><b>LOCK {safeDesig} [NEUT]</b></color>"
                    : $"<color=#FFEE66><b>LOCK {safeDesig}</b></color>");
            sb.Append($"{lockHeader} [{safeClass}] {moveTag}\n");
            sb.Append($"RNG: <b>{(int)ct.RangeM}m</b>{bandTag}  |  ARC: <color=#77DDFF><b>{arcBadge} ({clockBadge})</b></color>  |  ASPECT: {aspectBadge}{coverAndLosTag}  <color=#88A0B8>({ageTag})</color>\n");

            var scanSections = _arena.TryGetContactScanSections(ct);
            bool hasScan = scanSections != null && scanSections.Count > 0 && !string.IsNullOrEmpty(ct.ConditionBands);
            if (hasScan)
            {
                int scanAgeSec = ct.ConditionAgeMs / 1000;
                if (scanAgeSec >= 15)
                    sb.Append($"<color=#FFCC55><b>SCAN ({scanAgeSec}s):</b></color> ");
                else if (scanAgeSec >= 1)
                    sb.Append($"SCAN ({scanAgeSec}s): ");
                else
                    sb.Append("SCAN: ");
                int lim = Mathf.Min(scanSections.Count, ct.ConditionBands.Length);
                for (int i = 0; i < lim; i++)
                {
                    if (i > 0) sb.Append(' ');
                    char b = char.ToLowerInvariant(ct.ConditionBands[i]);
                    string bc = b == 'g' ? "#66EE88" : b == 'y' ? "#FFD255" : b == 'r' ? "#FF6655" : "#888894";
                    string sLabel = MushProtocol.EscapeUnityRichText(scanSections[i].Replace("_", " ").ToUpperInvariant());
                    if (sLabel.Length > 7) sLabel = sLabel.Substring(0, 7);
                    sb.Append($"<color={bc}>{sLabel}:{char.ToUpperInvariant(b)}</color>");
                }
                sb.Append('\n');
            }
            else
            {
                sb.Append(s.IsWreck
                    ? "<color=#88A8C0>NO HULL SCAN — SENSORS OFFLINE</color>\n"
                    : "<color=#88A8C0>NO HULL SCAN — CLICK SCAN TARGET</color>\n");
            }

            if (ct.FatalSections != null && ct.FatalSections.Count > 0)
            {
                sb.Append("<color=#FF8866>FATAL:</color> ");
                for (int i = 0; i < ct.FatalSections.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(MushProtocol.EscapeUnityRichText(ct.FatalSections[i].ToUpperInvariant()));
                }
                string vitalCrit = suppressWeaponReadouts
                    ? string.Empty
                    : TacSimGroundCombatTactics.FormatCriticalFatalVitalsRich(ct, scanSections);
                if (!string.IsNullOrEmpty(vitalCrit))
                    sb.Append($"  |  {vitalCrit}");
            }
            else if (ct.IsWreck)
            {
                sb.Append("STATUS: <color=#FF5555><b>DESTROYED WRECK</b></color>");
            }
            else if (targetIsFriendly)
            {
                sb.Append($"STATUS: <color=#66CCFF><b>FRIENDLY UNIT</b></color>  |  HEALTH: <b>{MushProtocol.EscapeUnityRichText((ct.HealthWord ?? "UNKNOWN").ToUpperInvariant())}</b>");
            }
            else if (targetIsNeutral)
            {
                sb.Append($"STATUS: <color=#A8CEE4><b>NEUTRAL UNIT</b></color>  |  HEALTH: <b>{MushProtocol.EscapeUnityRichText((ct.HealthWord ?? "UNKNOWN").ToUpperInvariant())}</b>");
            }
            else if (suppressWeaponReadouts)
            {
                string ownStatus = s.IsWreck
                    ? "<color=#FF5555><b>HULL WRECKED</b></color>"
                    : (powerOff
                        ? "<color=#FFBB44><b>REACTOR COLD</b></color>"
                        : (powerStarting
                            ? "<color=#FFBB44><b>REACTOR BOOT</b></color>"
                            : (ownUnarmed
                                ? "<color=#88CCEE><b>UNARMED HULL</b></color>"
                                : "<color=#FF6655><b>NO AMMO</b></color>")));
                sb.Append($"STATUS: {ownStatus}  |  HEALTH: <b>{MushProtocol.EscapeUnityRichText((ct.HealthWord ?? "UNKNOWN").ToUpperInvariant())}</b>");
            }
            else
            {
                sb.Append($"HIT ODDS: <b>{s.LockHitPercent}%</b>  |  HEALTH: <b>{MushProtocol.EscapeUnityRichText((ct.HealthWord ?? "UNKNOWN").ToUpperInvariant())}</b>");
            }

            float targetRange = s.LockRangeM > 0.5f ? s.LockRangeM : ct.RangeM;
            var bestMatch = suppressWeaponReadouts
                ? default
                : TacSimGroundCombatTactics.EvaluateBestWeaponForLock(s.Weapons, targetRange, s.Heat, s.HeatMax, s.Overheated);
            _boundTargetBestWeaponId = !suppressWeaponReadouts && bestMatch.Found ? bestMatch.WeaponId : string.Empty;
            string rangeAdviceRich = suppressWeaponReadouts
                ? string.Empty
                : TacSimGroundCombatTactics.FormatRangeAdviceRich(s.Weapons, targetRange);
            if (!suppressWeaponReadouts && bestMatch.Found)
            {
                string safeBest = MushProtocol.EscapeUnityRichText(bestMatch.WeaponId.ToUpperInvariant());
                string cycleTag = !bestMatch.Ready && bestMatch.ReadyInMs > 0
                    ? $" <color=#FFCC55>({bestMatch.ReadyInMs / 1000f:0.0}s)</color>"
                    : (bestMatch.WouldOverheat ? " <color=#FF6655>[HOT]</color>" : string.Empty);
                sb.Append($"\n<color=#77EEAA>BEST WPN:</color> <b>{safeBest}</b> {bestMatch.HitPercent}% [{bestMatch.RangeShortBadge}]{cycleTag}");
                if (!string.IsNullOrEmpty(rangeAdviceRich))
                    sb.Append($" {rangeAdviceRich}");
            }
            else if (!suppressWeaponReadouts && !string.IsNullOrEmpty(rangeAdviceRich))
            {
                sb.Append($"\n<color=#FFCC55>RANGE:</color> {rangeAdviceRich}");
            }
            int plotAgeSec = ct.AgeMs / 1000;
            if (!suppressOffensive && plotAgeSec >= 8)
            {
                sb.Append($"\n<color=#FFAA44><b>[STALE PLOT {plotAgeSec}s — RESCAN]</b></color>");
            }
            string wpnOddsLine = suppressWeaponReadouts
                ? string.Empty
                : TacSimGroundCombatTactics.FormatLockedWeaponOddsRich(s.Weapons);
            if (!string.IsNullOrEmpty(wpnOddsLine))
            {
                sb.Append($"\n{wpnOddsLine}");
            }

            if (_targetInspectText != null)
                _targetInspectText.text = sb.ToString();

            // Q-53-14: a neutral may be fired on. The advice on the best guns stays a hostile's, as on the web.
            bool canFireNeutral = targetIsNeutral && !ct.IsWreck && !s.IsWreck && !powerNotOnline && !ownUnarmed && !_arena.HasNoReadyArenaWeapon();
            bool canFireBest = canFireNeutral || !suppressWeaponReadouts &&
                (tgtWpnTotal == 0 || (bestMatch.Found && bestMatch.Ready));
            if (_targetFireBestBtn != null)
                _targetFireBestBtn.interactable = canFireBest;
            if (_targetFireBestLabel != null)
            {
                if (s.IsWreck)
                    _targetFireBestLabel.text = "WRECKED";
                else if (ct.IsWreck)
                    _targetFireBestLabel.text = "WRECK";
                else if (targetIsFriendly)
                    _targetFireBestLabel.text = "ALLY";
                else if (powerOff)
                    _targetFireBestLabel.text = "COLD";
                else if (powerStarting)
                    _targetFireBestLabel.text = "BOOT";
                else if (ownUnarmed)
                    _targetFireBestLabel.text = "UNARMED";
                else if (ownAllDry)
                    _targetFireBestLabel.text = "DRY";
                else if (targetIsNeutral)
                    _targetFireBestLabel.text = "FIRE";
                else if (bestMatch.Found && !bestMatch.Ready)
                    _targetFireBestLabel.text = bestMatch.ReadyInMs > 0
                        ? $"WAIT {bestMatch.ReadyInMs / 1000f:0.0}s"
                        : "CYCLING";
                else if (bestMatch.Found)
                    _targetFireBestLabel.text = bestMatch.WouldOverheat ? "FIRE BEST HOT" : "FIRE BEST";
                else if (tgtWpnTotal > 0)
                    _targetFireBestLabel.text = "OOR";
                else
                    _targetFireBestLabel.text = "FIRE";
            }
            var volleyPlan = suppressWeaponReadouts
                ? default
                : TacSimGroundCombatTactics.EvaluateGroundVolleyPlan(s, targetRange);
            _boundTargetVolleyCommands = volleyPlan.SafeCommands ?? Array.Empty<string>();
            if (_targetVolleyBtn != null)
                _targetVolleyBtn.interactable = !suppressWeaponReadouts && volleyPlan.SafeCount > 0;
            if (_targetVolleyLabel != null)
                _targetVolleyLabel.text = !suppressWeaponReadouts && volleyPlan.SafeCount > 0 ? volleyPlan.ButtonLabel : "VOLLEY";
            if (_targetScanBtn != null)
                _targetScanBtn.interactable = !s.IsWreck && !ct.IsWreck;
            bool canMoveToTarget = !s.IsWreck && !s.Immobile && !powerNotOnline && !ct.IsWreck;
            bool canOffensiveManeuver = canMoveToTarget && !suppressOffensive;
            if (_targetFaceBtn != null)
                _targetFaceBtn.interactable = canMoveToTarget;
            bool facingLocked = canMoveToTarget && Mathf.Abs(Mathf.DeltaAngle(s.HeadingDeg, ct.BearingDeg)) <= 15f;
            bool flankLeft = canOffensiveManeuver && !facingLocked && Mathf.Abs(Mathf.DeltaAngle(s.HeadingDeg, ct.BearingDeg - 45f)) <= 15f;
            bool flankRight = canOffensiveManeuver && !facingLocked && !flankLeft && Mathf.Abs(Mathf.DeltaAngle(s.HeadingDeg, ct.BearingDeg + 45f)) <= 15f;
            bool breaking = canOffensiveManeuver && !facingLocked && !flankLeft && !flankRight && Mathf.Abs(Mathf.DeltaAngle(s.HeadingDeg, ct.BearingDeg + 180f)) <= 15f;
            IsArenaFacingLockedTarget = facingLocked;
            ActiveArenaManeuverAspectSnapshot = facingLocked ? "FACE" : (flankLeft ? "FLK_L" : (flankRight ? "FLK_R" : (breaking ? "BREAK" : string.Empty)));
            if (_targetFaceBg != null)
                _targetFaceBg.color = facingLocked ? new Color(0.14f, 0.56f, 0.42f) : new Color(0.18f, 0.34f, 0.48f);
            if (_mobFlkLBg != null)
                _mobFlkLBg.color = flankLeft ? new Color(0.14f, 0.54f, 0.68f) : new Color(0.18f, 0.34f, 0.48f);
            if (_mobFlkRBg != null)
                _mobFlkRBg.color = flankRight ? new Color(0.14f, 0.54f, 0.68f) : new Color(0.18f, 0.34f, 0.48f);
            if (_mobBreakBg != null)
                _mobBreakBg.color = breaking ? new Color(0.72f, 0.30f, 0.16f) : new Color(0.42f, 0.24f, 0.24f);
            var angleAdv = TacSimGroundCombatTactics.EvaluateOwnArmorAdvisory(s.Sections);
            int angleOffset = angleAdv.AngleOffsetDeg != 0 ? angleAdv.AngleOffsetDeg : 60;
            bool armorAngled = canOffensiveManeuver && Mathf.Abs(Mathf.DeltaAngle(s.HeadingDeg, ct.BearingDeg + angleOffset)) <= 12f;
            IsArenaArmorAngledSnapshot = armorAngled;
            if (_mobAngleBg != null)
                _mobAngleBg.color = armorAngled ? new Color(0.14f, 0.56f, 0.42f) : new Color(0.28f, 0.34f, 0.44f);
            bool interceptingTarget = !s.IsWreck && !string.IsNullOrEmpty(s.MotorGoal) && string.IsNullOrEmpty(s.MotorOutcome)
                && ct.CellX >= 0 && ct.CellY >= 0
                && ((s.HasMotorGoalCell && s.MotorGoalCellX == ct.CellX && s.MotorGoalCellY == ct.CellY)
                    || string.Equals(s.MotorGoal.Trim(), $"{ct.CellX},{ct.CellY}", StringComparison.Ordinal));
            IsArenaInterceptingLockedTarget = interceptingTarget;
            if (_targetInterceptBtn != null)
                _targetInterceptBtn.interactable = canMoveToTarget;
            if (_targetInterceptBg != null)
                _targetInterceptBg.color = interceptingTarget ? new Color(0.14f, 0.58f, 0.42f) : new Color(0.16f, 0.44f, 0.36f);
            if (_targetInterceptLabel != null)
                _targetInterceptLabel.text = interceptingTarget ? "INTERCEPTING" : "DRIVE";
            if (_targetEngageBtn != null)
                _targetEngageBtn.interactable = !s.IsWreck && !suppressOffensive;
            if (_targetNextHostileBtn != null)
            {
                bool hasNext = _arena.TryCycleHostileDesignator(+1, out string nextDesig, out _, out int totalHostiles) &&
                    totalHostiles > 0 &&
                    !string.IsNullOrEmpty(nextDesig) &&
                    !string.Equals(nextDesig, ct.Designator, StringComparison.OrdinalIgnoreCase);
                _targetNextHostileBtn.interactable = !s.IsWreck && hasNext;
                if (_targetNextHostileLabel != null)
                    _targetNextHostileLabel.text = hasNext ? $"NEXT {nextDesig.ToUpperInvariant()}" : "NEXT";
            }

            if (_targetArmorDollImg != null)
            {
                string unitKey = !string.IsNullOrEmpty(ct.UnitType) ? ct.UnitType : ct.ClassLabel;
                var doll = TacSimArmorPaperDoll.FindForUnitType(unitKey);
                if (doll != null)
                {
                    string sig = $"{unitKey}|{(ct.IsWreck ? 'W' : 'A')}|{ct.ConditionTable}|{ct.ConditionBands}";
                    if (!string.Equals(sig, _lastTargetDollSignature, StringComparison.Ordinal) || _targetArmorDollTex == null)
                    {
                        _lastTargetDollSignature = sig;
                        _targetArmorDollTex = TacSimArmorPaperDoll.RenderContactScanToTexture(
                            doll, scanSections, ct.ConditionBands, ct.IsWreck, _targetArmorDollTex, ref _targetArmorDollPixels);
                        _targetArmorDollImg.texture = _targetArmorDollTex;
                    }
                    if (!_targetArmorDollImg.gameObject.activeSelf)
                        _targetArmorDollImg.gameObject.SetActive(true);
                }
                else if (_targetArmorDollImg.gameObject.activeSelf)
                {
                    _targetArmorDollImg.gameObject.SetActive(false);
                }
            }
        }

        private void HandleAutoLockRuleClick()
        {
            if (_arena?.State?.IsWreck == true) return;
            _arena?.ToggleAutoLockRule();
        }

        private void HandleAutoFireRuleClick()
        {
            if (_arena?.State?.IsWreck == true) return;
            _arena?.ToggleAutoFireRule(_autoFireOddsPct, "ALL");
        }

        private void CycleAutoFireOddsPreset()
        {
            if (_arena?.State?.IsWreck == true) return;
            if (_autoFireOddsBtn != null && !_autoFireOddsBtn.interactable) return;
            int floorPct = _arena?.State != null ? Mathf.Clamp(_arena.State.OddsFloorPercent, 0, 100) : 0;
            var lawful = new List<int>(AutoFireOddsPresets.Length + 1);
            if (floorPct > 0)
                lawful.Add(Mathf.Clamp(floorPct, 10, 100));
            for (int i = 0; i < AutoFireOddsPresets.Length; i++)
            {
                int p = AutoFireOddsPresets[i];
                if (p >= floorPct && !lawful.Contains(p))
                    lawful.Add(p);
            }
            if (lawful.Count == 0)
                lawful.Add(Mathf.Clamp(floorPct > 0 ? floorPct : 60, 10, 100));
            lawful.Sort();

            int nextPct = lawful[0];
            for (int i = 0; i < lawful.Count; i++)
            {
                if (lawful[i] > _autoFireOddsPct)
                {
                    nextPct = lawful[i];
                    break;
                }
            }
            _autoFireOddsPct = nextPct;
            if (_autoFireOddsLabel != null)
                _autoFireOddsLabel.text = $"ODDS >= {_autoFireOddsPct}%";
            if (_arena != null && _arena.HasAutoFireRule)
                _arena.SetAutoFireRule(_autoFireOddsPct, enable: true, weaponId: "ALL");
        }

        private void FireWeaponSlotAt(int index)
        {
            if (index < 0 || index >= _weaponSlotPool.Count) return;
            if (_weaponSlotPool[index].Button != null && !_weaponSlotPool[index].Button.interactable) return;
            string wpnId = _weaponSlotPool[index].BoundWeaponId;
            if (!MushProtocol.TryValidateSafeCommandToken(wpnId, out string safeWpn, maxLen: 32))
                return;
            RequestArenaFire($"fire {safeWpn}");
        }

        public float GetWeaponSlotCooldownFillForTests(int index)
        {
            if (index < 0 || index >= _weaponSlotPool.Count || _weaponSlotPool[index].Root == null || !_weaponSlotPool[index].Root.activeSelf)
                return -1f;
            return _weaponSlotPool[index].CooldownFillFrac;
        }

        public string GetWeaponSlotLabelForTests(int index)
        {
            if (index < 0 || index >= _weaponSlotPool.Count || _weaponSlotPool[index].Label == null || !_weaponSlotPool[index].Root.activeSelf)
                return string.Empty;
            return _weaponSlotPool[index].Label.text ?? string.Empty;
        }

        public bool IsWeaponSlotInteractableForTests(int index)
        {
            if (index < 0 || index >= _weaponSlotPool.Count || _weaponSlotPool[index].Button == null || !_weaponSlotPool[index].Root.activeSelf)
                return false;
            return _weaponSlotPool[index].Button.interactable;
        }

        public bool IsMindProfileButtonInteractableForTests(int index)
        {
            if (index < 0 || index >= _mindProfilePool.Count || _mindProfilePool[index].Button == null || !_mindProfilePool[index].Root.activeSelf)
                return false;
            return _mindProfilePool[index].Button.interactable;
        }

        public bool IsArenaPostureButtonInteractableForTests(string postureWord)
        {
            string key = (postureWord ?? string.Empty).Trim().ToLowerInvariant();
            return _postureButtons.TryGetValue(key, out var entry) && entry.btn != null && entry.btn.interactable;
        }

        private void UpdateStandingRulesAndWeaponDeck(ArenaCockpitState s)
        {
            if (s == null) return;

            if (s.MatchId != _lastWeaponCooldownMatchId)
            {
                _lastWeaponCooldownMatchId = s.MatchId;
                _weaponMaxCooldownMs.Clear();
            }

            bool autoLockOn = _arena != null && _arena.HasAutoLockRule;
            if (_autoLockRuleBtn != null)
                _autoLockRuleBtn.interactable = !s.IsWreck;
            if (_autoLockRuleLabel != null)
                _autoLockRuleLabel.text = autoLockOn ? "AUTO-LOCK: ON [L]" : "AUTO-LOCK: OFF [L]";
            if (_autoLockRuleBg != null)
                _autoLockRuleBg.color = autoLockOn ? new Color(0.14f, 0.52f, 0.36f) : new Color(0.14f, 0.24f, 0.34f);

            int wpnTotal = s.Weapons != null ? s.Weapons.Count : 0;
            int wpnReady = 0;
            int wpnNonDry = 0;
            int readyVolleyHeat = 0;
            if (s.Weapons != null)
            {
                for (int wi = 0; wi < s.Weapons.Count; wi++)
                {
                    var ww = s.Weapons[wi];
                    if (ww == null) continue;
                    bool dry = ww.RoundsMax > 0 && ww.Rounds <= 0;
                    if (!dry) wpnNonDry++;
                    if (ww.Ready && !dry)
                    {
                        wpnReady++;
                        readyVolleyHeat += Mathf.Max(0, ww.HeatPerShot);
                    }
                }
            }
            bool allWeaponsDry = wpnTotal > 0 && wpnNonDry == 0;
            bool arenaUnarmed = !s.Armed;
            bool powerNotOnline = IsArenaPowerNotOnline(s);
            bool autoFireOn = _arena != null && _arena.HasAutoFireRule;
            if (_autoFireRuleBtn != null)
                _autoFireRuleBtn.interactable = !s.IsWreck && (autoFireOn || (!powerNotOnline && !arenaUnarmed && !allWeaponsDry));
            if (_autoFireRuleLabel != null)
                _autoFireRuleLabel.text = autoFireOn ? "AUTO-FIRE: ON" : "AUTO-FIRE: OFF";
            if (_autoFireRuleBg != null)
                _autoFireRuleBg.color = autoFireOn ? new Color(0.64f, 0.30f, 0.14f) : new Color(0.14f, 0.24f, 0.34f);

            if (autoFireOn && s.Rules != null)
            {
                for (int rIdx = 0; rIdx < s.Rules.Count; rIdx++)
                {
                    var rr = s.Rules[rIdx];
                    if (rr != null && string.Equals(rr.Action, "fire", StringComparison.OrdinalIgnoreCase) && rr.MinPercent > 0)
                    {
                        _autoFireOddsPct = rr.MinPercent;
                        break;
                    }
                }
            }
            if (s.OddsFloorPercent > 0 && _autoFireOddsPct < s.OddsFloorPercent)
                _autoFireOddsPct = Mathf.Clamp(s.OddsFloorPercent, 10, 100);
            IsAutoFireOddsArmedHighlight = autoFireOn;
            if (_autoFireOddsBtn != null)
                _autoFireOddsBtn.interactable = !s.IsWreck && (autoFireOn || (!powerNotOnline && !arenaUnarmed && !allWeaponsDry));
            if (_autoFireOddsBg != null)
                _autoFireOddsBg.color = autoFireOn ? new Color(0.64f, 0.34f, 0.14f) : new Color(0.20f, 0.28f, 0.38f);
            if (_autoFireOddsLabel != null)
                _autoFireOddsLabel.text = $"ODDS >= {_autoFireOddsPct}%";

            ArenaContactState lockedWreckCt = null;
            bool hasLockedDeckCt = !string.IsNullOrEmpty(s.LockedDesignator) &&
                _arena != null &&
                _arena.TryGetLockedContact(out lockedWreckCt) &&
                lockedWreckCt != null;
            bool lockedTargetIsWreck = hasLockedDeckCt && lockedWreckCt.IsWreck;
            bool lockedTargetIsFriendly = hasLockedDeckCt && TacSimGroundCombatTactics.IsFriendlyContact(lockedWreckCt);
            bool lockedTargetNonFireable = lockedTargetIsWreck || lockedTargetIsFriendly;
            bool volleyCanFire = !s.IsWreck && !powerNotOnline && !arenaUnarmed && !lockedTargetNonFireable;
            // Review B-40: Server refuses heat strictly above ceiling (`now + per_shot > max`, `tacsim/src/arena/heat.rs:143`).
            bool volleyHot = volleyCanFire && wpnReady > 0 && s.HeatMax > 0 && (s.Heat + readyVolleyHeat) > s.HeatMax;
            IsArenaVolleyOverheatRisk = volleyHot;
            if (_fireMainBtn != null)
                _fireMainBtn.interactable = volleyCanFire && (wpnTotal == 0 || wpnReady > 0);
            if (_hullVolleyBtn != null)
                _hullVolleyBtn.interactable = volleyCanFire && (wpnTotal == 0 || wpnReady > 0);
            if (_hullVolleyLabel != null)
            {
                _hullVolleyLabel.text = arenaUnarmed
                    ? "UNARMED"
                    : (wpnTotal > 0
                        ? (volleyHot ? $"VOLLEY {wpnReady}/{wpnTotal} HOT [G]" : $"VOLLEY {wpnReady}/{wpnTotal} [G]")
                        : "VOLLEY [G]");
            }
            if (_hullVolleyBg != null)
            {
                _hullVolleyBg.color = !volleyCanFire
                    ? new Color(0.24f, 0.20f, 0.20f)
                    : (volleyHot
                        ? new Color(0.76f, 0.18f, 0.16f)
                        : (wpnReady > 0 ? new Color(0.58f, 0.30f, 0.14f) : new Color(0.24f, 0.20f, 0.20f)));
            }

            bool hasLock = !string.IsNullOrEmpty(s.LockedDesignator);
            bool hasLiveLock = hasLock && !lockedTargetNonFireable;
            float? lockRangeForSlot = null;
            if (hasLiveLock)
            {
                if (s.LockRangeM > 0.5f)
                    lockRangeForSlot = s.LockRangeM;
                else if (_arena != null && _arena.TryGetLockedContact(out var lc) && lc != null)
                    lockRangeForSlot = lc.RangeM;
            }
            var bestSlotWpn = hasLiveLock
                ? TacSimGroundCombatTactics.EvaluateBestWeaponForLock(s.Weapons, lockRangeForSlot, s.Heat, s.HeatMax, s.Overheated)
                : default;
            int shown = Mathf.Min(s.Weapons.Count, _weaponSlotPool.Count);
            for (int i = 0; i < shown; i++)
            {
                var w = s.Weapons[i];
                var slot = _weaponSlotPool[i];
                var fit = TacSimGroundCombatTactics.EvaluateWeaponFit(w, lockRangeForSlot, s.Heat, s.HeatMax, s.Overheated);
                bool isBestSlot = !s.IsWreck && !powerNotOnline && hasLiveLock && bestSlotWpn.Found && string.Equals(w.Id, bestSlotWpn.WeaponId, StringComparison.OrdinalIgnoreCase);
                string wKey = w.Id ?? $"W{i + 1}";
                slot.BoundWeaponId = w.Id ?? string.Empty;
                string shortName = wKey.Replace('_', ' ').ToUpperInvariant();

                bool outOfAmmo = fit.OutOfAmmo;
                bool lowAmmo = fit.LowAmmo;

                int maxCd = 1000;
                if (_weaponMaxCooldownMs.TryGetValue(wKey, out int knownMax))
                    maxCd = Mathf.Max(1000, knownMax);
                if (!w.Ready && w.ReadyInMs > maxCd)
                {
                    maxCd = w.ReadyInMs;
                    _weaponMaxCooldownMs[wKey] = maxCd;
                }
                else if (!w.Ready && !_weaponMaxCooldownMs.ContainsKey(wKey))
                {
                    maxCd = Mathf.Max(1000, w.ReadyInMs);
                    _weaponMaxCooldownMs[wKey] = maxCd;
                }

                float fillFrac = outOfAmmo
                    ? 0f
                    : (w.Ready ? 1f : Mathf.Clamp01(1f - w.ReadyInMs / (float)Mathf.Max(1000, maxCd)));
                slot.CooldownFillFrac = fillFrac;

                string statusTxt;
                if (outOfAmmo)
                    statusTxt = "OUT";
                else if (s.IsWreck || powerNotOnline)
                    statusTxt = "OFF";
                else if (w.Ready)
                {
                    string oddsPart = (hasLiveLock && w.HitPercent > 0 ? $"{w.HitPercent}%" : "RDY") + (lowAmmo ? "*" : string.Empty);
                    string fitPart = fit.Fit == WeaponRangeFitKind.OutOfRange
                        ? " OOR"
                        : (fit.WouldOverheat ? " HOT!" : (hasLiveLock && fit.Fit != WeaponRangeFitKind.Unknown && fit.Fit != WeaponRangeFitKind.NoLock ? $" {fit.ShortBadge}" : string.Empty));
                    statusTxt = oddsPart + fitPart;
                }
                else
                    statusTxt = $"{w.ReadyInMs / 1000f:0.0}s";

                if (slot.Label != null)
                    slot.Label.text = isBestSlot ? $"[{i + 1}] {shortName} {statusTxt} ★" : $"[{i + 1}] {shortName} {statusTxt}";
                if (slot.Button != null)
                    slot.Button.interactable = w.Ready && !outOfAmmo && !s.IsWreck && !powerNotOnline && !lockedTargetNonFireable;
                if (slot.Background != null)
                {
                    slot.Background.color = outOfAmmo
                        ? new Color(0.32f, 0.14f, 0.16f)
                        : ((s.IsWreck || powerNotOnline)
                            ? new Color(0.16f, 0.18f, 0.22f)
                            : (fit.WouldOverheat || fit.Fit == WeaponRangeFitKind.OutOfRange
                                ? new Color(0.46f, 0.18f, 0.14f)
                                : (isBestSlot
                                    ? new Color(0.14f, 0.56f, 0.34f)
                                    : (w.ArmedSlot > 0
                                        ? new Color(0.16f, 0.38f, 0.54f)
                                        : (w.Ready ? new Color(0.18f, 0.42f, 0.28f) : new Color(0.28f, 0.22f, 0.16f))))));
                }
                if (slot.CooldownFill != null)
                {
                    slot.CooldownFill.rectTransform.anchorMax = new Vector2(fillFrac, 0f);
                    slot.CooldownFill.color = outOfAmmo
                        ? new Color(0.86f, 0.24f, 0.22f, 0.90f)
                        : (w.Ready
                            ? (lowAmmo ? new Color(1.0f, 0.72f, 0.20f, 0.96f) : new Color(0.32f, 0.96f, 0.60f, 0.95f))
                            : new Color(1.0f, 0.76f, 0.26f, 0.95f));
                }
                if (slot.Root != null && !slot.Root.activeSelf)
                    slot.Root.SetActive(true);
            }
            for (int i = shown; i < _weaponSlotPool.Count; i++)
            {
                _weaponSlotPool[i].BoundWeaponId = string.Empty;
                _weaponSlotPool[i].CooldownFillFrac = 0f;
                if (_weaponSlotPool[i].Root != null && _weaponSlotPool[i].Root.activeSelf)
                    _weaponSlotPool[i].Root.SetActive(false);
            }
        }

        private void UpdateArmorPaperDoll(ArenaCockpitState s)
        {
            if (_arenaArmorDollImg == null || s == null) return;
            var doll = TacSimArmorPaperDoll.FindForUnitType(s.UnitType);
            if (doll == null)
            {
                if (_arenaArmorDollImg.gameObject.activeSelf) _arenaArmorDollImg.gameObject.SetActive(false);
                return;
            }

            var sigSb = new StringBuilder(160);
            sigSb.Append(s.UnitType ?? string.Empty).Append('|').Append(s.IsWreck ? 'W' : 'A').Append('|');
            if (s.Sections.Count > 0)
            {
                for (int i = 0; i < s.Sections.Count; i++)
                {
                    var sec = s.Sections[i];
                    sigSb.Append(sec.Id).Append(':').Append(sec.Condition).Append(':').Append(sec.Internals).Append('/').Append(sec.InternalsMax);
                    for (int f = 0; f < sec.Facets.Count; f++)
                        sigSb.Append(',').Append(sec.Facets[f].Id).Append('=').Append(sec.Facets[f].Armor).Append('/').Append(sec.Facets[f].ArmorMax);
                    sigSb.Append(';');
                }
            }
            else
            {
                sigSb.Append(s.ArmorFrontPct).Append(',').Append(s.ArmorLeftPct).Append(',').Append(s.ArmorRightPct).Append(',').Append(s.ArmorRearPct).Append(',').Append(s.InternalsPct);
            }

            string sig = sigSb.ToString();
            if (!string.Equals(sig, _lastArmorDollSignature, StringComparison.Ordinal) || _arenaArmorDollTex == null)
            {
                _lastArmorDollSignature = sig;
                ActiveArmorDollUnitType = s.UnitType ?? string.Empty;
                _arenaArmorDollTex = TacSimArmorPaperDoll.RenderToTexture(doll, s.Sections, s, _arenaArmorDollTex, ref _arenaArmorDollPixels);
                _arenaArmorDollImg.texture = _arenaArmorDollTex;
            }
            if (!_arenaArmorDollImg.gameObject.activeSelf)
                _arenaArmorDollImg.gameObject.SetActive(true);
        }

        private void UpdateDetachmentCommandDeck(ArenaCockpitState s)
        {
            if (_detachmentBar == null) return;
            var det = s?.Detachment;
            bool invalid = s != null && s.DetachmentProjectionInvalid;

            if (det == null && !invalid)
            {
                DetachmentRosterSnapshot = string.Empty;
                if (_detachmentBar.activeSelf) _detachmentBar.SetActive(false);
                return;
            }

            if (!_detachmentBar.activeSelf) _detachmentBar.SetActive(true);

            if (invalid || det == null)
            {
                DetachmentRosterSnapshot = string.Empty;
                if (_detachmentInvalidText != null) _detachmentInvalidText.gameObject.SetActive(true);
                if (_detachmentOrderRow != null) _detachmentOrderRow.SetActive(false);
                for (int i = 0; i < _detachmentSlotPool.Count; i++)
                {
                    _detachmentSlotPool[i].BoundPrefill = null;
                    if (_detachmentSlotPool[i].Root != null && _detachmentSlotPool[i].Root.activeSelf)
                        _detachmentSlotPool[i].Root.SetActive(false);
                }
                return;
            }

            if (_detachmentInvalidText != null) _detachmentInvalidText.gameObject.SetActive(false);

            // 1. Incoming Order Banner + WILCO / NEGATIVE controls
            if (_detachmentOrderRow != null)
            {
                bool hasOrder = det.MyOrder != null;
                _detachmentOrderRow.SetActive(hasOrder);
                if (hasOrder)
                {
                    bool isPending = TacSimGroundCombatTactics.HasPendingDetachmentOrder(det);
                    var orderBg = _detachmentOrderRow.GetComponent<Image>();
                    if (orderBg != null)
                    {
                        orderBg.color = isPending
                            ? new Color(0.32f, 0.22f, 0.05f, 0.96f)
                            : new Color(0.08f, 0.12f, 0.18f, 0.92f);
                    }
                    string safeFrom = MushProtocol.EscapeUnityRichText((det.MyOrder.From ?? string.Empty).ToUpperInvariant());
                    string safeObj = MushProtocol.EscapeUnityRichText(det.MyOrder.Objective ?? string.Empty);
                    string badge = det.MyOrder.Response == "wilco"
                        ? "<color=#55FF99>[WILCO]</color>"
                        : det.MyOrder.Response == "negative"
                            ? "<color=#FF7766>[NEGATIVE]</color>"
                            : "<color=#FFDD55>[AWAITING ACK]</color>";
                    if (_detachmentOrderText != null)
                        _detachmentOrderText.text = $"<color=#77CCFF>ORDER {safeFrom}:</color> {safeObj}  {badge}";
                    if (_detachmentWilcoBtn != null)
                        _detachmentWilcoBtn.interactable = !s.IsWreck && !string.IsNullOrEmpty(det.WilcoCommand) && det.MyOrder.Response != "wilco";
                    if (_detachmentNegativeBtn != null)
                        _detachmentNegativeBtn.interactable = !s.IsWreck && !string.IsNullOrEmpty(det.NegativeCommand) && det.MyOrder.Response != "negative";
                    bool isWilco = det.MyOrder.Response == "wilco";
                    bool isNeg = det.MyOrder.Response == "negative";
                    DetachmentAckStateSnapshot = isWilco ? "WILCO" : (isNeg ? "NEGATIVE" : "PENDING");
                    if (_detachmentWilcoBg != null)
                        _detachmentWilcoBg.color = isWilco ? new Color(0.16f, 0.66f, 0.42f) : new Color(0.14f, 0.48f, 0.30f);
                    if (_detachmentNegativeBg != null)
                        _detachmentNegativeBg.color = isNeg ? new Color(0.76f, 0.22f, 0.20f) : new Color(0.54f, 0.18f, 0.18f);
                    TacSimUiTheme.StayWhenOff(_detachmentWilcoBg, isWilco);
                    TacSimUiTheme.StayWhenOff(_detachmentNegativeBg, isNeg);
                }
                else
                {
                    DetachmentAckStateSnapshot = string.Empty;
                }
            }

            // 2. Pooled Slot Prefill Buttons: index 0 = [ALL], index 1..N = detachment slots
            string rosterSummary = TacSimGroundCombatTactics.FormatDetachmentRosterSummary(det);
            DetachmentRosterSnapshot = rosterSummary;
            int shown = 0;
            if (_detachmentSlotPool.Count > 0)
            {
                var allBtn = _detachmentSlotPool[0];
                allBtn.BoundPrefill = det.AllOrderPrefill;
                if (allBtn.Label != null)
                {
                    allBtn.Label.text = string.IsNullOrEmpty(rosterSummary)
                        ? $"ALL [DT:{det.Id}]"
                        : $"ALL · {rosterSummary}";
                }
                if (allBtn.Background != null) allBtn.Background.color = new Color(0.24f, 0.36f, 0.52f);
                if (allBtn.Button != null) allBtn.Button.interactable = !s.IsWreck;
                if (allBtn.Root != null && !allBtn.Root.activeSelf) allBtn.Root.SetActive(true);
                shown = 1;
            }

            for (int i = 0; i < det.Slots.Count && shown < _detachmentSlotPool.Count; i++)
            {
                var sl = det.Slots[i];
                var btn = _detachmentSlotPool[shown];
                bool isLeader = det.LeaderSlot.HasValue && det.LeaderSlot.Value == sl.Slot;
                string ctrlTag = sl.Controller == "player" ? "P" : sl.Controller == "npc" ? "NPC" : "AI";
                btn.BoundPrefill = sl.OrderPrefill;
                if (btn.Label != null)
                    btn.Label.text = $"{sl.Slot} {sl.Callsign}{(isLeader ? "*" : "")} [{ctrlTag}]";
                if (btn.Background != null)
                {
                    btn.Background.color = isLeader
                        ? new Color(0.46f, 0.34f, 0.14f)
                        : sl.Controller == "player"
                            ? new Color(0.14f, 0.38f, 0.48f)
                            : new Color(0.16f, 0.22f, 0.30f);
                }
                if (btn.Button != null) btn.Button.interactable = !s.IsWreck;
                if (btn.Root != null && !btn.Root.activeSelf) btn.Root.SetActive(true);
                shown++;
            }

            for (int r = shown; r < _detachmentSlotPool.Count; r++)
            {
                _detachmentSlotPool[r].BoundPrefill = null;
                if (_detachmentSlotPool[r].Root != null && _detachmentSlotPool[r].Root.activeSelf)
                    _detachmentSlotPool[r].Root.SetActive(false);
            }
        }

        private void RebuildKeySpotButtonsIfChanged()
        {
            if (_arenaKeySpotsRowRoot == null || _arena?.TerrainGrid == null) return;
            var spots = _arena.TerrainGrid.KeySpots;
            string sig = $"{_arena.TerrainGrid.Id}:{spots.Count}";
            if (sig == _lastKeySpotsSignature) return;
            _lastKeySpotsSignature = sig;

            for (int i = _arenaKeySpotsRowRoot.childCount - 1; i >= 0; i--)
            {
                var ch = _arenaKeySpotsRowRoot.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(ch);
                else DestroyImmediate(ch);
            }
            _keySpotDriveButtons.Clear();

            for (int i = 0; i < Mathf.Min(4, spots.Count); i++)
            {
                string letter = spots[i].Letter;
                if (!MushProtocol.TryValidateSafeCommandToken(letter, out string safeLetter, maxLen: 16))
                    continue;
                var btn = CreateBtn(_arenaKeySpotsRowRoot, $"DRIVE [{safeLetter}]", new Color(0.14f, 0.34f, 0.44f), () =>
                {
                    if (_arena?.State == null || _arena.State.IsWreck || _arena.State.Immobile || IsArenaPowerNotOnline(_arena.State)) return;
                    SelectAdvanceSpot(safeLetter);
                    OnArenaCockpitVerbRequested?.Invoke($"drive {safeLetter}");
                });
                _keySpotDriveButtons.Add((btn, btn.GetComponent<Image>(), safeLetter));
            }
            UpdateAdvanceButtonVisual();
        }

        private void SyncKeySpotButtonsState(ArenaCockpitState s)
        {
            if (s == null || _keySpotDriveButtons.Count == 0) return;
            bool canDrive = !s.IsWreck && !s.Immobile && !IsArenaPowerNotOnline(s);
            for (int i = 0; i < _keySpotDriveButtons.Count; i++)
            {
                var entry = _keySpotDriveButtons[i];
                if (entry.Btn != null) entry.Btn.interactable = canDrive;
                bool isActive = canDrive && IsDrivingToKeySpot(s, entry.Letter);
                if (entry.Bg != null)
                {
                    entry.Bg.color = !canDrive
                        ? new Color(0.16f, 0.20f, 0.24f)
                        : (isActive ? new Color(0.14f, 0.58f, 0.44f) : new Color(0.14f, 0.34f, 0.44f));
                }
            }
        }

        private bool HandleLockBestHostileClick()
        {
            if (_arena?.State?.IsWreck == true) return false;
            if (!MushProtocol.TryValidateSafeCommandToken(_bestHostileDesignator, out string safeDesig))
                return false;
            OnArenaCockpitVerbRequested?.Invoke($"lock {safeDesig}");
            return true;
        }

        internal int ShownContactRows { get; private set; }

        private void UpdatePooledContactRows(ArenaCockpitState s)
        {
            if (_contactRowPool.Count == 0) return;

            _sortedContactsScratch.Clear();
            if (s?.Contacts != null)
            {
                for (int i = 0; i < s.Contacts.Count; i++)
                {
                    if (s.Contacts[i] != null)
                        _sortedContactsScratch.Add(s.Contacts[i]);
                }
            }

            _sortedContactsScratch.Sort((a, b) =>
            {
                int ba = a.IsWreck ? 2 : ((TacSimGroundCombatTactics.IsFriendlyContact(a) || TacSimGroundCombatTactics.IsNeutralContact(a)) ? 1 : 0);
                int bb = b.IsWreck ? 2 : ((TacSimGroundCombatTactics.IsFriendlyContact(b) || TacSimGroundCombatTactics.IsNeutralContact(b)) ? 1 : 0);
                int cmp = ba.CompareTo(bb);
                if (cmp != 0) return cmp;
                if (ba == 0)
                {
                    int oddsCmp = b.HitOddsPct.CompareTo(a.HitOddsPct);
                    if (oddsCmp != 0) return oddsCmp;
                }
                return a.RangeM.CompareTo(b.RangeM);
            });

            int totalContactsCount = _sortedContactsScratch.Count;
            int hostileContactsCount = 0;
            int allyContactsCount = 0;
            for (int ci = 0; ci < totalContactsCount; ci++)
            {
                var sc = _sortedContactsScratch[ci];
                if (TacSimGroundCombatTactics.IsFriendlyContact(sc)) allyContactsCount++;
                else if (!TacSimGroundCombatTactics.IsNeutralContact(sc)) hostileContactsCount++;
            }
            if (_arenaContactFilterLabel != null)
            {
                _arenaContactFilterLabel.text = _arenaContactFilterMode == 1
                    ? $"FOE ({hostileContactsCount})"
                    : (_arenaContactFilterMode == 2 ? $"ALLY ({allyContactsCount})" : $"ALL ({totalContactsCount})");
            }

            ArenaContactState bestHostile = null;
            for (int i = 0; i < _sortedContactsScratch.Count; i++)
            {
                var c = _sortedContactsScratch[i];
                if (!TacSimGroundCombatTactics.IsFriendlyContact(c) && !TacSimGroundCombatTactics.IsNeutralContact(c) && !c.IsWreck)
                {
                    bestHostile = c;
                    break;
                }
            }

            bool suppressContactOdds = s.IsWreck || IsArenaPowerNotOnline(s) || !s.Armed || (_arena != null && _arena.AreAllArenaWeaponsDry());
            _bestHostileDesignator = bestHostile != null ? (bestHostile.Designator ?? string.Empty) : string.Empty;
            if (_lockBestHostileBtn != null)
                _lockBestHostileBtn.interactable = bestHostile != null && !s.IsWreck;
            if (_lockBestHostileBtnLabel != null)
            {
                _lockBestHostileBtnLabel.text = bestHostile != null
                    ? (!suppressContactOdds && bestHostile.HitOddsPct > 0 ? $"BEST: {bestHostile.Designator} ({bestHostile.HitOddsPct}%)" : $"BEST: {bestHostile.Designator}")
                    : "NO HOSTILES";
            }

            var closestFoe = TacSimGroundCombatTactics.EvaluateClosestThreatAdvisory(s.Contacts, s.HeadingDeg);
            _boundFaceThreatBearing = closestFoe.Found ? closestFoe.BearingDeg : -1;
            if (_faceThreatBtn != null)
                _faceThreatBtn.interactable = closestFoe.Found && !s.IsWreck && !IsArenaPowerNotOnline(s);
            if (_faceThreatBtnLabel != null)
                _faceThreatBtnLabel.text = closestFoe.Found ? $"FACE {closestFoe.Designator}" : "FACE FOE";

            int shown = 0;
            for (int idx = 0; idx < _sortedContactsScratch.Count && shown < _contactRowPool.Count; idx++)
            {
                var c = _sortedContactsScratch[idx];
                bool isFriendly = TacSimGroundCombatTactics.IsFriendlyContact(c);
                bool isNeutral = !isFriendly && TacSimGroundCombatTactics.IsNeutralContact(c);
                bool isNonHostile = isFriendly || isNeutral;
                if (_arenaContactFilterMode == 1 && isNonHostile) continue;
                if (_arenaContactFilterMode == 2 && !isFriendly) continue;
                int i = shown;
                shown++;
                bool isLocked = string.Equals(s.LockedDesignator, c.Designator, StringComparison.OrdinalIgnoreCase);
                Color rowBg = c.IsWreck ? new Color(0.18f, 0.16f, 0.16f, 0.85f)
                            : isLocked ? (isFriendly ? new Color(0.14f, 0.36f, 0.56f, 0.96f) : (isNeutral ? new Color(0.24f, 0.44f, 0.56f, 0.96f) : new Color(0.62f, 0.38f, 0.10f, 0.96f)))
                            : isFriendly ? new Color(0.10f, 0.24f, 0.36f, 0.90f)
                            : isNeutral ? new Color(0.14f, 0.22f, 0.28f, 0.90f)
                            : new Color(0.42f, 0.14f, 0.16f, 0.92f);

                string safeDesig = MushProtocol.EscapeUnityRichText(c.Designator ?? string.Empty);
                string safeClass = MushProtocol.EscapeUnityRichText(c.ClassLabel ?? "unit");
                string safeHealth = MushProtocol.EscapeUnityRichText((c.HealthWord ?? (c.IsWreck ? "wreck" : "intact")).ToUpperInvariant());
                string moveMark = (!c.IsWreck && c.Moving) ? " ▶" : string.Empty;

                string aspectBadge = string.Empty;
                if (!isNonHostile && !c.IsWreck && !string.IsNullOrEmpty(c.Aspect))
                {
                    string aspUp = c.Aspect.Trim().ToUpperInvariant();
                    if (aspUp == "REAR")
                        aspectBadge = " <color=#FFEE55><b>REAR</b></color>";
                    else if (aspUp == "LEFT" || aspUp == "RIGHT" || aspUp == "FLANK")
                        aspectBadge = $" <color=#FFAA44><b>{aspUp}</b></color>";
                }

                string bandBadge = string.Empty;
                if (!c.IsWreck && !string.IsNullOrEmpty(c.Band))
                {
                    string bLow = c.Band.Trim().ToLowerInvariant();
                    string bShort = bLow == "medium" ? "MED" : bLow.ToUpperInvariant();
                    bandBadge = $" <color=#88CCEE>{MushProtocol.EscapeUnityRichText(bShort)}</color>";
                }

                string odds = (!suppressContactOdds && !isNonHostile && !c.IsWreck)
                    ? $" | <color=#88FFAA><b>{c.HitOddsPct}%</b></color>"
                    : (isNeutral && !c.IsWreck ? " <color=#A8CEE4>[NEUT]</color>" : string.Empty);
                int brgDeg = ((Mathf.RoundToInt(c.BearingDeg) % 360) + 360) % 360;
                string clockTag = !c.IsWreck
                    ? $" ({TacSimGroundCombatTactics.FormatClockPosition(c.BearingDeg, s.HeadingDeg)})"
                    : string.Empty;
                string staleBadge = (!c.IsWreck && !isNonHostile && c.AgeMs >= 10000)
                    ? $" <color=#FFAA44><b>[STALE {c.AgeMs / 1000}s]</b></color>"
                    : string.Empty;
                string label = $"{(isLocked ? "<color=#FFEE55>>> </color>" : "")}<b>{safeDesig}</b>{moveMark} [{safeClass}] {(int)c.RangeM}m {brgDeg:000}°{clockTag}{bandBadge}{aspectBadge} {safeHealth}{staleBadge}{odds}";

                var slot = _contactRowPool[i];
                slot.BoundDesignator = c.Designator;
                slot.CanLock = !s.IsWreck && !isNonHostile && !c.IsWreck;
                if (slot.Button != null) slot.Button.interactable = slot.CanLock;
                if (slot.Background != null) slot.Background.color = rowBg;
                if (slot.Label != null) slot.Label.text = label;
                if (slot.Root != null && !slot.Root.activeSelf) slot.Root.SetActive(true);
            }

            ShownContactRows = shown;
            for (int r = shown; r < _contactRowPool.Count; r++)
            {
                if (_contactRowPool[r].Root != null && _contactRowPool[r].Root.activeSelf)
                    _contactRowPool[r].Root.SetActive(false);
            }
        }
    }
}
