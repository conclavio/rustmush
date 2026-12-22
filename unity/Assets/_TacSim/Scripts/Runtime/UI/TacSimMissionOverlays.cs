using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TacSim.Arena;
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
    public sealed class TacSimMissionOverlays : MonoBehaviour
    {
        public event Action<string> OnCommandRequested;
        public event Action OnExitSurfaceExcursionRequested;
        public event Action OnOpenGroundChartRequested;
        public event Action<string> OnArenaCockpitVerbRequested;
        public event Action<string> OnPrefillChatRequested;
        public event Action<string> OnSimReceiptCopied;
        public event Action OnToggleVehicleCameraViewRequested;
        public event Action OnCycleArenaOpticsRequested;

        private Font _font;
        private SurfaceMiningController _surface;
        private OocArenaController _arena;
        private SpaceFlightController _space;
        private TacSimQuestJournal _questJournal;
        private TacSimTradeAndShipState _tradeState;
        private bool _seatedAtHelm;

        public bool HasSurfaceQuestChecklist { get; private set; }
        public string SurfaceGaugesTextForTests => _surfaceGaugesText != null ? _surfaceGaugesText.text : string.Empty;
        public string SurfaceReadingsTextForTests => _surfaceReadingsText != null ? _surfaceReadingsText.text : string.Empty;
        public string HighlightedSurfaceQuestStepForTests { get; private set; } = string.Empty;
        public bool IsSurfaceReturnPortButtonVisible => _surfReturnPortBtn != null && _surfReturnPortBtn.gameObject.activeSelf;
        public string SurfaceReturnPortButtonLabel => _surfReturnPortBtnLbl != null ? _surfReturnPortBtnLbl.text : string.Empty;
        public bool IsSurfaceDriveNearestVisible => _surfDriveNearestBtn != null && _surfDriveNearestBtn.gameObject.activeSelf;
        public string SurfaceDriveNearestLabelForTests => _surfDriveNearestBtnLbl != null ? _surfDriveNearestBtnLbl.text : string.Empty;
        public string SurfaceRigButtonLabelsSnapshot { get; private set; } = string.Empty;
        public string SurfaceOreMarketSnapshot { get; private set; } = string.Empty;
        public string SurfaceFleetExtractionSnapshot { get; private set; } = string.Empty;
        public string SurfaceAutomationStatusSnapshot { get; private set; } = string.Empty;
        public string SurfaceBayStatusSnapshot { get; private set; } = string.Empty;
        public string SurfaceFleetTriageSnapshot { get; private set; } = string.Empty;
        public string SurfaceReadingPortfolioSnapshot { get; private set; } = string.Empty;
        public bool IsSurfaceReadingFilterVisible => _surfReadingFilterBtn != null && _surfReadingFilterBtn.gameObject.activeSelf;
        public string SurfaceReadingFilterLabelSnapshot => _surfReadingFilterBtnLbl != null ? _surfReadingFilterBtnLbl.text : string.Empty;
        public bool CycleSurfaceReadingFilterForTests()
        {
            if (_surface == null || !IsSurfaceReadingFilterVisible) return false;
            _surface.CycleReadingFilterMode();
            RefreshSurfaceHud();
            return true;
        }
        public bool SetSurfaceReadingFilterForTests(TacSim.Surface.SurfaceReadingFilterMode mode)
        {
            if (_surface == null) return false;
            _surface.SetReadingFilterMode(mode);
            RefreshSurfaceHud();
            return true;
        }
        public bool IsSurfaceFleetTriageVisible => _surfFleetTriageBtn != null && _surfFleetTriageBtn.gameObject.activeSelf;
        public string SurfaceFleetTriageLabelSnapshot => _surfFleetTriageBtnLbl != null ? _surfFleetTriageBtnLbl.text : string.Empty;
        public bool TriggerSurfaceFleetTriageForTests()
        {
            if (!IsSurfaceFleetTriageVisible || string.IsNullOrEmpty(_surfFleetTriageCmd)) return false;
            if (_surfFleetTriageSlot > 0)
                _surface?.SelectRigSlot(_surfFleetTriageSlot);
            OnCommandRequested?.Invoke(_surfFleetTriageCmd);
            return true;
        }
        public bool IsSurfaceDrillInteractable => _surfMineBtn != null && _surfMineBtn.interactable;
        public bool IsSurfaceLaunchVisible => _surfLaunchBtn != null && _surfLaunchBtn.gameObject.activeSelf;
        public bool IsSurfaceLaunchInteractable => _surfLaunchBtn != null && _surfLaunchBtn.gameObject.activeSelf && _surfLaunchBtn.interactable;
        public string SurfaceLaunchLabelSnapshot => _surfLaunchBtnLbl != null ? _surfLaunchBtnLbl.text : string.Empty;
        public bool IsSurfaceDumpVisible => _surfDumpBtn != null && _surfDumpBtn.gameObject.activeSelf;
        public bool IsSurfaceDumpInteractable => _surfDumpBtn != null && _surfDumpBtn.gameObject.activeSelf && _surfDumpBtn.interactable;
        public string SurfaceDumpLabelSnapshot => _surfDumpBtnLbl != null ? _surfDumpBtnLbl.text : string.Empty;
        public bool IsSurfaceDumpArmed => _surfDumpArmed;
        public bool TriggerSurfaceLaunchForTests()
        {
            if (!IsSurfaceLaunchInteractable) return false;
            OnCommandRequested?.Invoke("surface:launch");
            return true;
        }
        public bool TriggerSurfaceDumpForTests()
        {
            if (!IsSurfaceDumpInteractable) return false;
            HandleSurfaceDumpClick();
            return true;
        }
        public bool IsSurfaceAutoPlanVisible => _surfAutoPlanBtn != null && _surfAutoPlanBtn.gameObject.activeSelf;
        public bool IsSurfaceAutoPlanInteractable => _surfAutoPlanBtn != null && _surfAutoPlanBtn.gameObject.activeSelf && _surfAutoPlanBtn.interactable;
        public string SurfaceAutoPlanLabelSnapshot => _surfAutoPlanBtnLbl != null ? _surfAutoPlanBtnLbl.text : string.Empty;
        public bool IsSurfaceStopRunVisible => _surfStopRunBtn != null && _surfStopRunBtn.gameObject.activeSelf;
        public bool IsSurfaceStopRunInteractable => _surfStopRunBtn != null && _surfStopRunBtn.gameObject.activeSelf && _surfStopRunBtn.interactable;
        public string SurfaceStopRunLabelSnapshot => _surfStopRunBtnLbl != null ? _surfStopRunBtnLbl.text : string.Empty;
        public bool TriggerSurfaceAutoPlanForTests()
        {
            if (!IsSurfaceAutoPlanInteractable || string.IsNullOrEmpty(_surfAutoPlanCmd)) return false;
            OnCommandRequested?.Invoke(_surfAutoPlanCmd);
            return true;
        }
        public bool TriggerSurfaceStopRunForTests()
        {
            if (!IsSurfaceStopRunInteractable) return false;
            OnCommandRequested?.Invoke("surface:mine_stop");
            return true;
        }
        // Wave OB: Surface Mining Depth, Stealth Sounding, Route Plan, Mind Launch & Field Recovery helpers
        private string _surfPostureMode = "return";
        private bool _surfScrapArmed;
        private Button _surfQuietSoundBtn;
        private Button _surfPostureBtn;
        private Text _surfPostureBtnLbl;
        private Button _surfScrapBtn;
        private Text _surfScrapBtnLbl;
        public string SurfacePostureModeSnapshot => _surfPostureMode;
        public bool IsSurfaceQuietSoundInteractable => _surfQuietSoundBtn != null && _surfQuietSoundBtn.interactable;
        public bool TriggerSurfaceQuietSoundForTests()
        {
            if (_surface == null || !_surface.IsExcursionActive) return false;
            OnCommandRequested?.Invoke("surface:sound_quiet");
            return true;
        }
        public bool TriggerSurfaceQuietAlertsForTests(bool mute)
        {
            OnCommandRequested?.Invoke(mute ? "surface:quiet_on" : "surface:quiet_off");
            return true;
        }
        public bool TriggerSurfaceTargetedMineForTests(string family, int? cycles)
        {
            if (_surface == null || !_surface.IsExcursionActive) return false;
            string fam = (family ?? string.Empty).Trim().ToLowerInvariant();
            string cyc = cycles.HasValue && cycles.Value > 0 ? cycles.Value.ToString() : string.Empty;
            OnCommandRequested?.Invoke($"surface:mine_targeted:{fam}:{cyc}");
            return true;
        }
        public bool TriggerSurfaceMindLaunchForTests(string mindRef, string orgName = "")
        {
            if (_surface == null || !_surface.IsExcursionActive) return false;
            OnCommandRequested?.Invoke($"surface:launch_mind:{mindRef ?? string.Empty}|{orgName ?? string.Empty}");
            return true;
        }
        public bool TriggerSurfacePostureCycleForTests()
        {
            _surfPostureMode = _surfPostureMode switch
            {
                "return" => "guard",
                "guard" => "hold",
                _ => "return"
            };
            if (_surfPostureBtnLbl != null)
                _surfPostureBtnLbl.text = $"POST: {_surfPostureMode.ToUpperInvariant()}";
            OnCommandRequested?.Invoke($"surface:posture:{_surfPostureMode}");
            return true;
        }
        public bool TriggerSurfaceFieldRecoveryForTests(string action, string targetRef = "")
        {
            if (_surface == null || !_surface.IsExcursionActive) return false;
            string act = (action ?? string.Empty).Trim().ToLowerInvariant();
            if (act == "tow" || act == "pickup" || act == "scrap")
            {
                string t = (targetRef ?? string.Empty).Trim();
                OnCommandRequested?.Invoke(string.IsNullOrEmpty(t) ? $"surface:{act}" : $"surface:{act}:{t}");
                return true;
            }
            if (act == "release" || act == "load")
            {
                OnCommandRequested?.Invoke($"surface:{act}");
                return true;
            }
            return false;
        }
        public bool TriggerSurfacePlanShowForTests()
        {
            if (_surface == null || !_surface.IsExcursionActive) return false;
            OnCommandRequested?.Invoke("surface:plan_show");
            return true;
        }
        public bool TriggerSurfacePermissionsForTests()
        {
            if (_surface == null || !_surface.IsExcursionActive) return false;
            OnCommandRequested?.Invoke("surface:permissions");
            return true;
        }
        public int InactiveRigAlertCountForTests { get; private set; }
        public bool TriggerSurfaceDriveNearestForTests()
        {
            if (!IsSurfaceDriveNearestVisible || _surface == null) return false;
            return _surface.DriveToBestOreBeacon();
        }
        public bool TriggerSurfaceReturnPortForTests()
        {
            if (!IsSurfaceReturnPortButtonVisible || !_surfReturnPortBtn.interactable || string.IsNullOrEmpty(_surfReturnPortId)) return false;
            OnCommandRequested?.Invoke($"+ship/plan {_surfReturnPortId}");
            return true;
        }
        public bool IsOrbitalQuestStripVisible => _orbitalQuestStrip != null && _orbitalQuestStrip.activeSelf;
        public string OrbitalQuestBannerSnapshot => _orbitalQuestText != null ? _orbitalQuestText.text : string.Empty;
        public string OrbitalQuestButtonLabel => _orbitalQuestBtnLbl != null ? _orbitalQuestBtnLbl.text : string.Empty;

        // Wave D (P4): Surface Prospecting Pipeline Strip & Orbital Mining Collar Reticle telemetry
        public int SurfacePipelineStageIndex { get; private set; }
        public string SurfacePipelineSnapshot { get; private set; } = string.Empty;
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
            OnCommandRequested?.Invoke($"space:rock:{_lastCollarActiveRock}");
            return true;
        }
        public bool TriggerOrbitalCollarDronesForTests()
        {
            if (!IsOrbitalCollarDronesInteractable) return false;
            if (_space != null && (_space.IsHullWrecked || _space.IsDockingActive)) return false;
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
            if (_space != null && (_space.IsHullWrecked || _space.IsDockingActive)) return false;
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
        public bool IsSpaceLicenseArmed => _spaceLicenseBuyArmed;
        public bool TriggerSpaceLicenseForTests()
        {
            return HandleSpaceLicenseClick();
        }
        private bool HandleSpaceLicenseClick()
        {
            if (!IsSpaceLicenseButtonVisible || !IsSpaceLicenseButtonInteractable || string.IsNullOrEmpty(_spaceLicenseCmd))
                return false;
            // Review B-85: Require 2-click confirm before spending 2,500 cr on `space:license_buy`.
            bool isPaidBuy = string.Equals(_spaceLicenseCmd, "space:license_buy", StringComparison.OrdinalIgnoreCase);
            if (isPaidBuy && !_spaceLicenseBuyArmed)
            {
                _spaceLicenseBuyArmed = true;
                _spaceLicenseArmedSig = _spaceLicenseCurrentSig;
                if (_spaceLicenseBtnLbl != null)
                    _spaceLicenseBtnLbl.text = _spaceLicenseIsGrace ? "CONFIRM RENEW (2500cr)" : "CONFIRM BUY (2500cr)";
                if (_spaceLicenseBtnImg != null)
                    _spaceLicenseBtnImg.color = new Color(0.74f, 0.24f, 0.14f);
                return false;
            }
            _spaceLicenseBuyArmed = false;
            _spaceLicenseArmedSig = string.Empty;
            OnCommandRequested?.Invoke(_spaceLicenseCmd);
            return true;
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
        public Color OrbitalQuestAccentColorSnapshot => _orbitalQuestAccentImg != null ? _orbitalQuestAccentImg.color : Color.clear;
        public Color OrbitalQuestButtonColorSnapshot =>
            _orbitalQuestBtn != null && _orbitalQuestBtn.GetComponent<Image>() != null
                ? _orbitalQuestBtn.GetComponent<Image>().color
                : Color.clear;

        public bool TriggerOrbitalQuestActionForTests()
        {
            if (!IsOrbitalQuestStripVisible) return false;
            return TriggerOrbitalQuestAction();
        }

        public void BindQuestJournal(TacSimQuestJournal journal)
        {
            if (_questJournal != null)
            {
                _questJournal.OnQuestsPanelUpdated -= RefreshSurfaceHud;
                _questJournal.OnQuestsPanelUpdated -= RefreshOrbitalQuestStrip;
            }
            _questJournal = journal;
            if (_questJournal != null)
            {
                _questJournal.OnQuestsPanelUpdated += RefreshSurfaceHud;
                _questJournal.OnQuestsPanelUpdated += RefreshOrbitalQuestStrip;
            }
            RefreshSurfaceHud();
            RefreshOrbitalQuestStrip();
        }

        public void BindTradeState(TacSimTradeAndShipState trade)
        {
            if (_tradeState != null)
            {
                _tradeState.OnStateChanged -= RefreshOrbitalQuestStrip;
                _tradeState.OnStateChanged -= RefreshSurfaceHud;
            }
            _tradeState = trade;
            if (_tradeState != null)
            {
                _tradeState.OnStateChanged += RefreshOrbitalQuestStrip;
                _tradeState.OnStateChanged += RefreshSurfaceHud;
            }
            RefreshOrbitalQuestStrip();
            RefreshSurfaceHud();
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
        private GameObject _orbitalQuestStrip;
        private Image _orbitalQuestStripImg;
        private Image _orbitalQuestAccentImg;
        private Text _orbitalQuestText;
        private Button _orbitalQuestBtn;
        private Text _orbitalQuestBtnLbl;
        private string _orbitalQuestCommand = string.Empty;
        private bool _orbitalQuestOpenGround;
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
        private bool _spacePicketAlertActive;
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
        private string _spaceGuidanceMode = string.Empty;
        private string _spaceTowTarget = string.Empty;
        private string _spaceAutopilotDest = string.Empty;
        private string _spaceBridgeSeat = string.Empty;
        private bool _spaceDecoupled;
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
        private Image _mobDriveHoldBg;
        private Text _mobDriveHoldLabel;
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
        private Image _spaceLicenseBtnImg;
        private Text _spaceLicenseBtnLbl;
        private string _spaceLicenseCmd = string.Empty;
        private bool _spaceLicenseBuyArmed;
        private bool _spaceLicenseIsGrace;
        private string _spaceLicenseCurrentSig = string.Empty;
        private string _spaceLicenseArmedSig = string.Empty;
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
        private Button _spaceLeadNoseBtn;
        private Text _spaceLeadNoseLabel;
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
        private int _spaceTallyFired;
        private int _spaceTallySalvos;
        private int _spaceTallyImpacts;
        private int _spaceTallyPdc;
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
        public bool IsSurfaceReturnPortInteractable => _surfReturnPortBtn != null && _surfReturnPortBtn.gameObject.activeSelf && _surfReturnPortBtn.interactable;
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
            if (_space != null && (_space.IsHullWrecked || _space.IsDockingActive)) return false;
            OnCommandRequested?.Invoke($"+tac/lock {_boundSpaceLogLockTarget}");
            return true;
        }
        public bool IsSpaceSlewLockButtonVisible => _spaceFireCard != null && _spaceFireCard.activeSelf && _spaceSlewLockBtn != null && _spaceSlewLockBtn.gameObject.activeSelf;
        public bool ClickSpaceSlewLockForTests()
        {
            if (!IsSpaceSlewLockButtonVisible || string.IsNullOrEmpty(_boundSpaceSlewLockCmd))
                return false;
            OnCommandRequested?.Invoke(_boundSpaceSlewLockCmd);
            return true;
        }
        public Button SpaceAimNoseButtonForTests => _spaceAimNoseBtn;
        public Button SpaceLeadNoseButtonForTests => _spaceLeadNoseBtn;
        public Button SpaceAlphaStrikeButtonForTests => _spaceAlphaStrikeBtn;
        public Button SpaceNextHostileButtonForTests => _spaceNextHostileBtn;

        public bool ClickSpaceNextHostileForTests() => TriggerSpaceNextHostile();
        public bool TriggerSpaceNextHostile()
        {
            if (_spaceNextHostileBtn != null && !_spaceNextHostileBtn.interactable) return false;
            if (_space == null || _space.IsHullWrecked || _space.IsDockingActive) return false;
            string curLock = !string.IsNullOrEmpty(_space.LockedContactId)
                ? _space.LockedContactId
                : (_space.ActiveLock != null ? _space.ActiveLock.ShipId : string.Empty);
            string nextId = TacSimSpaceCombatTactics.PickNextSpaceHostileId(_space.RadarBlips, curLock, +1);
            if (string.IsNullOrEmpty(nextId) ||
                string.Equals(nextId, curLock, StringComparison.OrdinalIgnoreCase) ||
                !MushProtocol.TryValidateSafeCommandToken(nextId, out string safeId))
                return false;
            OnCommandRequested?.Invoke($"+tac/lock {safeId}");
            return true;
        }
        public string ArenaFireButtonLabelSnapshot => _fireBtnLabel != null ? _fireBtnLabel.text : string.Empty;
        public string ArenaWeaponTextSnapshot => _arenaWeaponText != null ? _arenaWeaponText.text : string.Empty;
        public string SpaceAimNoseButtonLabelSnapshot => _spaceAimNoseLabel != null ? _spaceAimNoseLabel.text : string.Empty;
        public bool ClickAimNoseLockedForTests() => TriggerSpaceAimNose();
        public bool TriggerSpaceAimNose()
        {
            if (_spaceAimNoseBtn == null || !_spaceAimNoseBtn.interactable || _space == null) return false;
            if (_space.IsHullWrecked || _space.IsDockingActive) return false;
            if (!_space.TryGetLockedContactBearingPitchDeg(out int brg, out int pit)) return false;
            OnCommandRequested?.Invoke(TacSimSpaceCombatTactics.BuildAttitudeSlewCommand(brg, pit));
            return true;
        }
        public string SpaceLeadNoseButtonLabelSnapshot => _spaceLeadNoseLabel != null ? _spaceLeadNoseLabel.text : string.Empty;
        public bool IsSpaceLeadNoseInteractableForTests => _spaceLeadNoseBtn != null && _spaceLeadNoseBtn.interactable;
        public string SpaceAlphaStrikeLabelSnapshot => _spaceAlphaStrikeLabel != null ? _spaceAlphaStrikeLabel.text : string.Empty;
        public bool IsSpaceAlphaStrikeInteractable => _spaceAlphaStrikeBtn != null && _spaceAlphaStrikeBtn.interactable;
        public bool IsSpaceClearLockInteractable => _spaceClearLockBtn != null && _spaceClearLockBtn.interactable;
        public bool ClickSpaceLeadNoseForTests() => TriggerSpaceLeadNose();
        public bool TriggerSpaceLeadNose()
        {
            if (_spaceLeadNoseBtn == null || !_spaceLeadNoseBtn.interactable || _space == null) return false;
            if (_space.IsHullWrecked || _space.IsDockingActive) return false;
            if (_space.IsLockedContactDerelictOrFriendly(out _)) return false;
            if (!_space.TryGetLockedBallisticLeadDeg(out int brg, out int pit, out _)) return false;
            OnCommandRequested?.Invoke(TacSimSpaceCombatTactics.BuildAttitudeSlewCommand(brg, pit));
            return true;
        }
        public bool ClickSpaceAlphaStrikeForTests() => TriggerSpaceAlphaStrike();
        public bool TriggerSpaceAlphaStrike()
        {
            if (_spaceAlphaStrikeBtn == null || !_spaceAlphaStrikeBtn.interactable || _space == null) return false;
            if (_space.IsHullWrecked || _space.IsDockingActive) return false;
            if (_space.IsLockedContactDerelictOrFriendly(out _)) return false;
            string lockId = _space.ActiveLock != null ? _space.ActiveLock.ShipId : _space.LockedContactId;
            var alpha = TacSimSpaceCombatTactics.EvaluateSpaceAlphaStrike(_space.FireMounts, lockId, _spaceTorpedoSalvoCount);
            if (alpha.Commands == null || alpha.Commands.Length == 0) return false;
            for (int i = 0; i < alpha.Commands.Length; i++)
                OnCommandRequested?.Invoke(alpha.Commands[i]);
            return true;
        }
        public bool ClickFlipRetrogradeForTests()
        {
            if (_space == null || _space.IsHullWrecked || _space.IsDockingActive || !_space.HasProgradeVector || _space.ShipSpeedMps < 5f) return false;
            OnCommandRequested?.Invoke(TacSimSpaceCombatTactics.BuildProgradeSlewCommand(
                _space.ProgradeBearingDeg, _space.ProgradePitchDeg, retrograde: true));
            return true;
        }
        public bool ClickAlignProgradeForTests()
        {
            if (_space == null || _space.IsHullWrecked || _space.IsDockingActive || !_space.HasProgradeVector || _space.ShipSpeedMps < 5f) return false;
            OnCommandRequested?.Invoke(TacSimSpaceCombatTactics.BuildProgradeSlewCommand(
                _space.ProgradeBearingDeg, _space.ProgradePitchDeg, retrograde: false));
            return true;
        }
        public bool ClickLockNearestHostileForTests()
        {
            if (_space == null || _space.IsHullWrecked || _space.IsDockingActive || !_space.TryGetNearestHostileContactId(out string cid)) return false;
            if (!MushProtocol.TryValidateSafeCommandToken(cid, out string safeId)) return false;
            OnCommandRequested?.Invoke($"+tac/lock {safeId}");
            return true;
        }
        public bool ClickLockNearestDerelictForTests()
        {
            if (_space == null || _space.IsHullWrecked || _space.IsDockingActive || !_space.TryGetNearestDerelictContact(out string dId, out _, out _)) return false;
            if (!MushProtocol.TryValidateSafeCommandToken(dId, out string safeId)) return false;
            OnCommandRequested?.Invoke($"+tac/lock {safeId}");
            return true;
        }
        public string SpaceCutThrustButtonLabelSnapshot => _spaceManeuverCutThrustLabel != null ? _spaceManeuverCutThrustLabel.text : string.Empty;
        public bool IsSpaceCutThrustInteractable => _spaceManeuverCutThrustBtn != null && _spaceManeuverCutThrustBtn.interactable;
        public bool IsSpaceSalvoToggleInteractable => _spaceSalvoToggleBtn != null && _spaceSalvoToggleBtn.interactable;
        public string ActiveSpaceRollPresetSnapshot { get; private set; } = string.Empty;
        public string ActiveSpaceVectorAlignmentSnapshot { get; private set; } = string.Empty;
        public string ActiveSpaceDoctrinePresetSnapshot { get; private set; } = string.Empty;
        public string ActiveSpaceGuidanceModeSnapshot => _spaceGuidanceMode;
        public string ActiveSpaceTowTargetSnapshot => _spaceTowTarget;
        public string ActiveSpaceAutopilotDestSnapshot => _spaceAutopilotDest;
        public string ActiveSpaceBridgeSeatSnapshot => _spaceBridgeSeat;
        public string SpaceTowButtonLabelSnapshot => _spaceTowLabel != null ? _spaceTowLabel.text : string.Empty;
        public bool IsSpaceDecoupledSnapshot => _spaceDecoupled;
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
            if (_space == null || _space.IsHullWrecked || _space.IsDockingActive) return false;
            if (!TacSimSpaceCombatTactics.BridgeSeatHasChannel(_spaceBridgeSeat, "damage_control")) return false;
            string slug = !string.IsNullOrWhiteSpace(explicitSlug)
                ? explicitSlug.Trim().ToLowerInvariant()
                : (_space.ActiveSubsystemCrits.Count > 0 ? _space.ActiveSubsystemCrits[0] : string.Empty);
            if (string.IsNullOrEmpty(slug) || !MushProtocol.TryValidateSafeCommandToken(slug, out string safeSlug))
                return false;
            OnCommandRequested?.Invoke($"+helm/repair {safeSlug}");
            return true;
        }
        public bool TryTriggerSpaceCoolant()
        {
            if (_space == null || _space.IsHullWrecked || _space.IsDockingActive) return false;
            bool canCool = TacSimSpaceCombatTactics.BridgeSeatHasChannel(_spaceBridgeSeat, "damage_control") ||
                           TacSimSpaceCombatTactics.BridgeSeatHasChannel(_spaceBridgeSeat, "movement");
            if (!canCool || _space.HeatPermille <= 0) return false;
            if (_space.HasPropellantKg && _space.PropellantKg < 250) return false;
            OnCommandRequested?.Invoke("+helm/coolant");
            return true;
        }
        public bool TryTriggerSpaceDecoy()
        {
            if (_space == null || _space.IsHullWrecked || _space.IsDockingActive) return false;
            bool canDecoy = TacSimSpaceCombatTactics.BridgeSeatHasChannel(_spaceBridgeSeat, "fire") ||
                            TacSimSpaceCombatTactics.BridgeSeatHasChannel(_spaceBridgeSeat, "sensors");
            if (!canDecoy || !_space.HasDecoysRemaining || _space.DecoysRemaining <= 0) return false;
            OnCommandRequested?.Invoke("+tac/decoy");
            return true;
        }
        public bool IsAutoFireOddsArmedHighlight { get; private set; }
        public void ObserveSpaceSysLine(string plainLine, string selfActorName = null)
        {
            if (string.IsNullOrWhiteSpace(plainLine)) return;
            string trimmed = plainLine.Trim();
            string low = trimmed.ToLowerInvariant();
            bool changed = false;
            const string guidPrefix = "helm guidance mode set:";
            if (low.StartsWith(guidPrefix, StringComparison.Ordinal))
            {
                string rest = trimmed.Substring(guidPrefix.Length).Trim().TrimEnd('.').Trim('`', '\'', '"', ' ');
                if (!string.IsNullOrEmpty(rest))
                {
                    _spaceGuidanceMode = rest.ToUpperInvariant();
                    changed = true;
                }
            }
            else if (low.StartsWith("decoupled from corridor leg", StringComparison.Ordinal) ||
                     low.Contains("already decoupled in free flight"))
            {
                _spaceDecoupled = true;
                _spaceAutopilotDest = string.Empty;
                changed = true;
            }
            else if (low.StartsWith("autopilot engaged for ", StringComparison.Ordinal))
            {
                int bt1 = trimmed.IndexOf('`');
                int bt2 = bt1 >= 0 ? trimmed.IndexOf('`', bt1 + 1) : -1;
                if (bt2 > bt1 + 1)
                {
                    _spaceAutopilotDest = trimmed.Substring(bt1 + 1, bt2 - bt1 - 1).Trim().ToUpperInvariant();
                    changed = true;
                }
            }
            else if (low.Contains("tow line locked to disabled derelict"))
            {
                int hashIdx = trimmed.IndexOf('#');
                if (hashIdx >= 0)
                {
                    int end = hashIdx + 1;
                    while (end < trimmed.Length && char.IsDigit(trimmed[end])) end++;
                    if (end > hashIdx + 1)
                    {
                        _spaceTowTarget = trimmed.Substring(hashIdx, end - hashIdx);
                        if (_space != null) _space.ActiveTowTargetId = _spaceTowTarget;
                        changed = true;
                    }
                }
            }
            else if (low.Contains("tow line and collar clamp released") || low.Contains("no active tow line"))
            {
                if (!string.IsNullOrEmpty(_spaceTowTarget))
                {
                    _spaceTowTarget = string.Empty;
                    if (_space != null) _space.ActiveTowTargetId = string.Empty;
                    changed = true;
                }
            }
            else if (low.Contains("vacate your bridge station"))
            {
                if (!string.IsNullOrEmpty(_spaceBridgeSeat))
                {
                    _spaceBridgeSeat = string.Empty;
                    if (_space != null) _space.ActiveBridgeSeat = string.Empty;
                    changed = true;
                }
            }
            else if (low.Contains(" now holds `"))
            {
                // Review B-164 (B-22 parity): Server emits `{actor} now holds \`{station}\` on {ship}.`
                // to the whole bridge. Only update the local HUD seat pill when the actor is "You"
                // or matches our active character name.
                int holdsIdx = low.IndexOf(" now holds `", StringComparison.Ordinal);
                string actorPrefix = holdsIdx > 0 ? trimmed.Substring(0, holdsIdx).Trim() : string.Empty;
                bool isSelfActor = string.Equals(actorPrefix, "You", StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(selfActorName) &&
                     string.Equals(actorPrefix, selfActorName.Trim(), StringComparison.OrdinalIgnoreCase));
                int bt1 = trimmed.IndexOf('`');
                int bt2 = bt1 >= 0 ? trimmed.IndexOf('`', bt1 + 1) : -1;
                if (isSelfActor && bt2 > bt1 + 1)
                {
                    string seat = trimmed.Substring(bt1 + 1, bt2 - bt1 - 1).Trim().ToLowerInvariant();
                    if (seat == "command" || seat == "helm" || seat == "tactical" ||
                        seat == "ew" || seat == "engineering" || seat == "flight_ops")
                    {
                        _spaceBridgeSeat = seat.ToUpperInvariant();
                        if (_space != null) _space.ActiveBridgeSeat = seat;
                        changed = true;
                    }
                }
            }
            else if (low.Contains("docked at ") || low.Contains("docks at ") || low.Contains("settled on the pad"))
            {
                if (_spaceDecoupled || !string.IsNullOrEmpty(_spaceGuidanceMode) || !string.IsNullOrEmpty(_spaceAutopilotDest))
                {
                    _spaceDecoupled = false;
            ClearArmedSpaceConfirm();
                    _spaceGuidanceMode = string.Empty;
                    _spaceAutopilotDest = string.Empty;
                    changed = true;
                }
            }
            if (changed)
            {
                if (_spaceDecoupleBg != null)
                    _spaceDecoupleBg.color = _spaceDecoupled ? new Color(0.14f, 0.56f, 0.56f) : new Color(0.20f, 0.30f, 0.44f);
                if (_spaceDecoupleLabel != null)
                    _spaceDecoupleLabel.text = _spaceDecoupled ? "DECOUPLED" : "DECOUPLE";
                bool hasTow = !string.IsNullOrEmpty(_spaceTowTarget);
                if (_spaceTowBg != null)
                    _spaceTowBg.color = hasTow ? new Color(0.12f, 0.62f, 0.46f) : new Color(0.14f, 0.42f, 0.34f);
                if (_spaceTowLabel != null)
                    _spaceTowLabel.text = hasTow ? $"TOW {_spaceTowTarget}" : "TOW";
                if (_spaceRelTowBg != null)
                    _spaceRelTowBg.color = hasTow ? new Color(0.66f, 0.28f, 0.16f) : new Color(0.32f, 0.22f, 0.22f);
                if (_spaceRelTowBtn != null)
                    _spaceRelTowBtn.interactable = hasTow;
                RefreshSpaceBridgeSeatButtons();
                RefreshSpaceFireCard();
            }
        }
        public string SpaceBridgeSeatButtonLabelSnapshot => _spaceSeatCycleLabel != null ? _spaceSeatCycleLabel.text : string.Empty;
        public bool IsSpaceVacateSeatInteractable => _spaceSeatVacateBtn != null && _spaceSeatVacateBtn.interactable;
        public bool IsSpaceRowTacSubmitPicketInteractable => _spaceRowTacSubmitPicketBtn != null && _spaceRowTacSubmitPicketBtn.interactable;
        public bool IsSpaceRowTacRunPicketInteractable => _spaceRowTacRunPicketBtn != null && _spaceRowTacRunPicketBtn.interactable;
        public bool IsSpacePicketSubmitInteractable => _spacePicketSubmitBtn != null && _spacePicketSubmitBtn.interactable;

        public void ClickCycleBridgeSeatForTests()
        {
            string nextSeat = TacSimSpaceCombatTactics.NextSpaceBridgeSeat(_spaceBridgeSeat);
            OnCommandRequested?.Invoke($"+helm/station {nextSeat}");
        }

        public void ClickVacateBridgeSeatForTests()
        {
            if (string.IsNullOrEmpty(_spaceBridgeSeat)) return;
            OnCommandRequested?.Invoke("+helm/station off");
        }

        private void RefreshSpaceBridgeSeatButtons()
        {
            bool hasSeat = !string.IsNullOrEmpty(_spaceBridgeSeat);
            string shortSeat = TacSimSpaceCombatTactics.FormatBridgeSeatShortLabel(_spaceBridgeSeat);
            if (_spaceSeatCycleLabel != null)
                _spaceSeatCycleLabel.text = hasSeat && !string.IsNullOrEmpty(shortSeat) ? $"SEAT:{shortSeat}" : "SEAT";
            if (_spaceSeatCycleBg != null)
                _spaceSeatCycleBg.color = hasSeat ? new Color(0.14f, 0.44f, 0.54f) : new Color(0.18f, 0.28f, 0.40f);
            if (_spaceSeatVacateBtn != null)
                _spaceSeatVacateBtn.interactable = hasSeat;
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
        public bool IsSpaceLeadNoseAligned { get; private set; }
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
        public string ActiveArenaDriveHoldSnapshot { get; private set; } = string.Empty;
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
        public bool ClickSpaceInvertRollForTests()
        {
            if (_space == null) return false;
            OnCommandRequested?.Invoke(TacSimSpaceCombatTactics.BuildRollManeuverCommand(180));
            return true;
        }
        private string _armedSpaceConfirmKey = string.Empty;
        private Button _armedSpaceConfirmBtn;
        private string _armedSpaceConfirmBaseLabel = string.Empty;
        private float _armedSpaceConfirmUntil = -100f;

        private void ClearArmedSpaceConfirm()
        {
            if (_armedSpaceConfirmBtn != null && !string.IsNullOrEmpty(_armedSpaceConfirmBaseLabel))
            {
                var lbl = _armedSpaceConfirmBtn.GetComponentInChildren<Text>();
                if (lbl != null) lbl.text = _armedSpaceConfirmBaseLabel;
            }
            _armedSpaceConfirmKey = string.Empty;
            _armedSpaceConfirmBtn = null;
            _armedSpaceConfirmBaseLabel = string.Empty;
            _armedSpaceConfirmUntil = -100f;
        }

        private bool ConsumeOrArmSpaceConfirm(string key, Button btn, string baseLabel, string armedLabel)
        {
            float now = Time.unscaledTime;
            if (!string.IsNullOrEmpty(_armedSpaceConfirmKey) &&
                string.Equals(_armedSpaceConfirmKey, key, StringComparison.Ordinal) &&
                now <= _armedSpaceConfirmUntil)
            {
                ClearArmedSpaceConfirm();
                return true;
            }
            ClearArmedSpaceConfirm();
            _armedSpaceConfirmKey = key;
            _armedSpaceConfirmBtn = btn;
            _armedSpaceConfirmBaseLabel = baseLabel;
            _armedSpaceConfirmUntil = now + 6f;
            if (btn != null)
            {
                var lbl = btn.GetComponentInChildren<Text>();
                if (lbl != null) lbl.text = armedLabel;
            }
            return false;
        }

        private bool IsSpaceInDecoupledFreeFlight() =>
            _spaceDecoupled && (_space == null || !_space.IsInActiveSpaceBubble());

        public bool ClickSpaceEvadeUpForTests()
        {
            if (_space == null) return false;
            OnCommandRequested?.Invoke(TacSimSpaceCombatTactics.BuildSpaceManeuverBurnCommand(0, 0, 5, 10, IsSpaceInDecoupledFreeFlight()));
            return true;
        }
        public bool ClickSpaceEvadeDownForTests()
        {
            if (_space == null) return false;
            OnCommandRequested?.Invoke(TacSimSpaceCombatTactics.BuildSpaceManeuverBurnCommand(0, 0, -5, 10, IsSpaceInDecoupledFreeFlight()));
            return true;
        }
        public bool ClickSpacePitchDownForTests()
        {
            if (_space == null) return false;
            int yaw = Mathf.RoundToInt(_space.ShipYawDeg);
            int pitch = Mathf.RoundToInt(_space.ShipPitchDeg) - 10;
            OnCommandRequested?.Invoke(TacSimSpaceCombatTactics.BuildAttitudeSlewCommand(yaw, pitch));
            return true;
        }
        public bool ClickSpacePitchUpForTests()
        {
            if (_space == null) return false;
            int yaw = Mathf.RoundToInt(_space.ShipYawDeg);
            int pitch = Mathf.RoundToInt(_space.ShipPitchDeg) + 10;
            OnCommandRequested?.Invoke(TacSimSpaceCombatTactics.BuildAttitudeSlewCommand(yaw, pitch));
            return true;
        }
        public bool ClickSpaceBrakeBurnForTests()
        {
            if (_space == null) return false;
            OnCommandRequested?.Invoke(TacSimSpaceCombatTactics.BuildSpaceManeuverBurnCommand(-5, 0, 0, 10, IsSpaceInDecoupledFreeFlight()));
            return true;
        }
        public bool ClickSpaceEvadeStbdForTests()
        {
            if (_space == null) return false;
            OnCommandRequested?.Invoke(TacSimSpaceCombatTactics.BuildSpaceManeuverBurnCommand(0, -5, 0, 10, IsSpaceInDecoupledFreeFlight()));
            return true;
        }

        public bool ClickSpaceCutThrustForTests()
        {
            if (_space == null) return false;
            OnCommandRequested?.Invoke("+helm/thrust 0");
            return true;
        }
        public bool ClickTorpedoEvadeForTests()
        {
            if (_spaceTorpedoAlertBar == null || !_spaceTorpedoAlertBar.activeSelf) return false;
            if (_spaceTorpEvadeBtn != null && !_spaceTorpEvadeBtn.interactable) return false;
            OnCommandRequested?.Invoke(TacSimSpaceCombatTactics.BuildSpaceManeuverBurnCommand(0, 5, 0, 10, IsSpaceInDecoupledFreeFlight()));
            return true;
        }
        public bool ClickTowNearestDerelictForTests()
        {
            if (_space == null || !_space.TryGetNearestDerelictContact(out string dId, out _, out _)) return false;
            OnCommandRequested?.Invoke(TacSimSpaceCombatTactics.BuildSalvageTowCommand(dId, release: false));
            return true;
        }
        private bool TryResolveSpaceTowTargetId(out string targetId)
        {
            targetId = string.Empty;
            if (_space == null) return false;
            string lockId = _space.ActiveLock != null && !string.IsNullOrEmpty(_space.ActiveLock.ShipId)
                ? _space.ActiveLock.ShipId
                : _space.LockedContactId;
            if (!string.IsNullOrEmpty(lockId) && !_space.IsLockedContactKnownNonDerelict())
            {
                targetId = lockId;
                return true;
            }
            if (_space.TryGetNearestDerelictContact(out string dId, out _, out _) && !string.IsNullOrEmpty(dId))
            {
                targetId = dId;
                return true;
            }
            return false;
        }
        private void HandleSpaceTowButtonClick()
        {
            if (!string.IsNullOrEmpty(_spaceTowTarget)) return;
            if (!TryResolveSpaceTowTargetId(out string targetId)) return;
            string cmd = TacSimSpaceCombatTactics.BuildSalvageTowCommand(targetId, release: false);
            if (!string.IsNullOrEmpty(cmd))
                OnCommandRequested?.Invoke(cmd);
        }
        public bool ClickSpaceTowButtonForTests()
        {
            if (_spaceTowBtn != null && !_spaceTowBtn.interactable) return false;
            if (!string.IsNullOrEmpty(_spaceTowTarget)) return false;
            if (!TryResolveSpaceTowTargetId(out _)) return false;
            HandleSpaceTowButtonClick();
            return true;
        }
        public bool ClickDockSalvageTargetForTests()
        {
            if (_space == null) return false;
            if (_space.IsDockingActive)
            {
                OnCommandRequested?.Invoke("+helm/dock abort");
                return true;
            }
            if (_space.IsHullWrecked || (_space.HasDeltaV && _space.DeltaVMps <= 0))
                return false;
            string dockId = !string.IsNullOrEmpty(_space.LockedContactId) ? _space.LockedContactId : _space.ActiveLock?.ShipId;
            if (string.IsNullOrEmpty(dockId) && _space.TryGetNearestDerelictContact(out string dId, out _, out _))
                dockId = dId;
            if (string.IsNullOrEmpty(dockId) || !MushProtocol.TryValidateSafeCommandToken(dockId, out string safeId))
                return false;
            OnCommandRequested?.Invoke($"+helm/dock {safeId}");
            return true;
        }
        public bool ClickSpaceApproachLockForTests()
        {
            if (_space == null || _space.IsHullWrecked || _space.IsDockingActive || (_space.HasDeltaV && _space.DeltaVMps <= 0)) return false;
            string targetId = !string.IsNullOrEmpty(_space.LockedContactId) ? _space.LockedContactId : _space.ActiveLock?.ShipId;
            if (string.IsNullOrEmpty(targetId) && _space.TryGetNearestDerelictContact(out string dId, out _, out _))
                targetId = dId;
            if (string.IsNullOrEmpty(targetId) || !MushProtocol.TryValidateSafeCommandToken(targetId, out string safeId))
                return false;
            OnCommandRequested?.Invoke($"+helm/approach {safeId}");
            return true;
        }
        private static bool IsClusterAsteroidPocketId(string id)
        {
            string s = (id ?? string.Empty).Trim().ToUpperInvariant();
            return s == "A" || s == "B" || s == "C";
        }

        public bool ClickSpaceMatchLockForTests()
        {
            if (_space == null || _space.IsHullWrecked || _space.IsDockingActive || (_space.HasDeltaV && _space.DeltaVMps <= 0)) return false;
            // Review B-09: Server `+helm/match` accepts only asteroid pockets A/B/C inside a cluster (never ships or derelicts).
            string rockId = (_space.SelectedRockId ?? string.Empty).Trim().ToUpperInvariant();
            if (!IsClusterAsteroidPocketId(rockId))
                return false;
            OnCommandRequested?.Invoke($"+helm/match {rockId}");
            return true;
        }
        public bool ClickSpaceDecoupleForTests()
        {
            if (_space == null || _space.IsHullWrecked || _space.IsDockingActive) return false;
            OnCommandRequested?.Invoke("+helm/decouple");
            return true;
        }
        public bool ClickSpaceFlipRetroForTests()
        {
            if (_space == null || _space.IsHullWrecked || _space.IsDockingActive || !_space.HasProgradeVector) return false;
            OnCommandRequested?.Invoke(TacSimSpaceCombatTactics.BuildProgradeSlewCommand(_space.ProgradeBearingDeg, _space.ProgradePitchDeg, retrograde: true));
            return true;
        }
        public bool ClickSpaceAlignProForTests()
        {
            if (_space == null || _space.IsHullWrecked || _space.IsDockingActive || !_space.HasProgradeVector) return false;
            OnCommandRequested?.Invoke(TacSimSpaceCombatTactics.BuildProgradeSlewCommand(_space.ProgradeBearingDeg, _space.ProgradePitchDeg, retrograde: false));
            return true;
        }
        public bool ClickSpaceAimOrLeadForTests()
        {
            if (_space == null || _space.IsHullWrecked || _space.IsDockingActive) return false;
            if (_space.TryGetLockedBallisticLeadDeg(out int lBrg, out int lPit, out _))
            {
                OnCommandRequested?.Invoke(TacSimSpaceCombatTactics.BuildAttitudeSlewCommand(lBrg, lPit));
                return true;
            }
            if (_space.TryGetLockedContactBearingPitchDeg(out int brg, out int pit))
            {
                OnCommandRequested?.Invoke(TacSimSpaceCombatTactics.BuildAttitudeSlewCommand(brg, pit));
                return true;
            }
            return false;
        }
        public bool ClickSpaceInterceptActionForTests()
        {
            if (_space == null || _space.IsHullWrecked || _space.IsDockingActive) return false;
            bool hasLock = _space.ActiveLock != null || !string.IsNullOrEmpty(_space.LockedContactId);
            long rangeM = _space.ActiveLock != null ? _space.ActiveLock.RangeM : 0L;
            string facet = _space.ActiveLock != null ? _space.ActiveLock.Facet : string.Empty;
            bool hasClose = _space.TryGetLockedContactClosingSpeedMps(out int closeMps);
            bool lockNonThreat = _space.IsLockedContactDerelictOrFriendly(out _);
            var adv = TacSimSpaceCombatTactics.EvaluateSpaceInterceptAdvisory(hasLock, rangeM, facet, hasClose, closeMps, lockNonThreat);
            if (!adv.Valid || string.IsNullOrEmpty(adv.ActionCommand)) return false;
            OnCommandRequested?.Invoke(adv.ActionCommand);
            return true;
        }
        public bool ClickSpaceEmconAdvisoryForTests()
        {
            if (_space == null || _space.IsHullWrecked) return false;
            var tally = TacSimSpaceCombatTactics.SummarizeSpaceForces(_space.RadarBlips);
            bool hasLock = _space.ActiveLock != null || !string.IsNullOrEmpty(_space.LockedContactId);
            bool hasThreatLock = hasLock && !_space.IsLockedContactDerelictOrFriendly(out _);
            var adv = TacSimSpaceCombatTactics.EvaluateSpaceEmconAdvisory(
                _space.EmconPosture, tally.Hostiles, _space.IncomingTorpedoCount, hasThreatLock);
            if (!adv.Valid || string.IsNullOrEmpty(adv.ActionCommand)) return false;
            OnCommandRequested?.Invoke(adv.ActionCommand);
            return true;
        }
        public bool TriggerSpaceDoctrinePreset(string preset)
        {
            if (_space != null && _space.IsHullWrecked) return false;
            if (string.Equals(preset, "silent_running", StringComparison.OrdinalIgnoreCase) && _space != null && _space.IsDockingActive)
                return false;
            var cmds = TacSimSpaceCombatTactics.BuildSpaceDoctrinePresetCommands(preset);
            if (cmds == null || cmds.Length == 0) return false;
            for (int i = 0; i < cmds.Length; i++)
                OnCommandRequested?.Invoke(cmds[i]);
            return true;
        }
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
        public bool IsSpaceVitalsVisible => _spaceVitalsBar != null && _spaceVitalsBar.activeSelf;
        public string SpaceVitalsSnapshot => _spaceVitalsText != null ? _spaceVitalsText.text : string.Empty;
        public string SpacePdcToggleLabelSnapshot => _spacePdcToggleLabel != null ? _spacePdcToggleLabel.text : string.Empty;
        public bool ClickSpacePdcToggleForTests() => HandleSpacePdcToggleClick();
        public string SpaceEmconToggleLabelSnapshot => _spaceEmconToggleLabel != null ? _spaceEmconToggleLabel.text : string.Empty;
        public bool ClickSpaceEmconToggleForTests() => HandleSpaceEmconToggleClick();

        private bool HandleSpaceEmconToggleClick()
        {
            if (_space == null || _space.IsHullWrecked || !_space.HasHullVitals || string.IsNullOrEmpty(_space.EmconPosture))
                return false;
            string next = TacSimSpaceCombatTactics.NextSpaceEmconPosture(_space.EmconPosture);
            OnCommandRequested?.Invoke($"+helm/emcon {next}");
            return true;
        }

        private bool HandleSpacePdcToggleClick()
        {
            if (_space == null || _space.IsHullWrecked || !_space.HasHullVitals || string.IsNullOrEmpty(_space.PdcModeLabel))
                return false;
            bool isAuto = string.Equals(_space.PdcModeLabel, "AUTO", StringComparison.OrdinalIgnoreCase);
            OnCommandRequested?.Invoke(isAuto ? "+tac/pdc manual" : "+tac/pdc auto");
            return true;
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
                return k == "pdc";
            return k != "beam" && k != "railgun" && k != "torpedo" && k != "impact" && k != "pdc";
        }
        public string SpaceCombatTallySnapshot => TacSimSpaceCombatTactics.FormatSpaceCombatTallyRich(
            _spaceTallyFired, _spaceTallySalvos, _spaceTallyImpacts, _spaceTallyPdc);
        public string LastCopiedSpaceEngagementLog { get; private set; } = string.Empty;
        public bool ClickCopySpaceLogForTests() => HandleCopySpaceLogClick();
        public void ClearSpaceCombatLogForTests()
        {
            _spaceCombatLog.Clear();
            RefreshSpaceCombatLogDisplay();
        }

        private bool HandleCopySpaceLogClick()
        {
            if (_spaceCombatLog.Count == 0 && _spaceTallyFired == 0 && _spaceTallySalvos == 0 && _spaceTallyImpacts == 0 && _spaceTallyPdc == 0)
                return false;
            string report = TacSimSpaceCombatTactics.FormatSpaceEngagementReport(
                _space != null ? _space.BubbleTitle : string.Empty,
                _spaceTallyFired,
                _spaceTallySalvos,
                _spaceTallyImpacts,
                _spaceTallyPdc,
                _spaceCombatLog);
            if (string.IsNullOrEmpty(report)) return false;
            LastCopiedSpaceEngagementLog = report;
            try { GUIUtility.systemCopyBuffer = report; } catch { }
            if (_spaceCopyLogLabel != null)
                _spaceCopyLogLabel.text = "COPIED";
            return true;
        }

        public void AppendSpaceCombatEvent(SpaceCombatEventItem ev)
        {
            if (string.IsNullOrWhiteSpace(ev.Summary)) return;
            _spaceCombatLog.Add(ev);
            while (_spaceCombatLog.Count > 12)
                _spaceCombatLog.RemoveAt(0);
            string kind = (ev.Kind ?? string.Empty).Trim().ToLowerInvariant();
            if (kind == "beam" || kind == "railgun") _spaceTallyFired++;
            else if (kind == "torpedo") _spaceTallySalvos++;
            else if (kind == "impact") _spaceTallyImpacts++;
            else if (kind == "pdc") _spaceTallyPdc++;
            if (string.Equals(ev.Kind, "picket", StringComparison.OrdinalIgnoreCase))
            {
                _spacePicketAlertActive = ev.PicketActive;
                if (_spacePicketAlertText != null)
                    _spacePicketAlertText.text = $"PICKET: {MushProtocol.EscapeUnityRichText(ev.Summary)}";
                if (_spacePicketAlertBar != null)
                    _spacePicketAlertBar.SetActive(_spacePicketAlertActive);
                if (_space != null)
                {
                    bool picketHullWrecked = _space.IsHullWrecked;
                    if (_spacePicketStopBtn != null)
                        _spacePicketStopBtn.interactable = !picketHullWrecked && !_space.IsDockingActive && _space.ThrottlePermille > 0;
                    if (_spacePicketSubmitBtn != null)
                        _spacePicketSubmitBtn.interactable = !picketHullWrecked && !_space.IsDockingActive;
                    if (_spacePicketRunBtn != null)
                        _spacePicketRunBtn.interactable = !picketHullWrecked && !_space.IsDockingActive && (!_space.HasDeltaV || _space.DeltaVMps > 0);
                }
            }
            RefreshSpaceCombatLogDisplay();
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
            bool hullWrecked = _space != null && _space.IsHullWrecked;
            bool dockingActive = _space != null && _space.IsDockingActive;
            IsSpaceLogLockTargetAlreadyLocked = alreadyLocked;
            if (_spaceLogLockBtn != null)
            {
                _spaceLogLockBtn.gameObject.SetActive(hasTarget);
                _spaceLogLockBtn.interactable = hasTarget && !alreadyLocked && !hullWrecked && !dockingActive;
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
            public string LastStatusBadge = string.Empty;
            public float LastCooldownFrac;
        }

        // Wave 191: Unified WoW-style Context-Swapping Bottom Numbered Action Bar (`[1]`–`[8]`) slot tables
        private readonly List<Action> _spaceHelmSlotActions = new List<Action>(8);
        private readonly List<string> _spaceHelmSlotLabels = new List<string>(8);
        private readonly List<OverlaySlotChrome> _spaceHelmSlotChrome = new List<OverlaySlotChrome>(8);
        private readonly List<Action> _surfaceSlotActions = new List<Action>(8);
        private readonly List<string> _surfaceSlotLabels = new List<string>(8);
        private readonly List<OverlaySlotChrome> _surfaceSlotChrome = new List<OverlaySlotChrome>(8);
        private readonly List<Action> _arenaSlotActions = new List<Action>(8);
        private readonly List<string> _arenaSlotLabels = new List<string>(8);
        private readonly List<OverlaySlotChrome> _arenaSlotChrome = new List<OverlaySlotChrome>(8);

        public bool IsSpaceHelmActionBarActive => _seatedAtHelm && _orbitalOpsBar != null && _orbitalOpsBar.activeSelf;
        public bool IsSurfaceActionBarActive => _surfaceHudRoot != null && _surfaceHudRoot.activeSelf;
        public bool IsArenaActionBarActive => _arenaBattleHudRoot != null && _arenaBattleHudRoot.activeSelf;

        public bool TriggerSpaceHelmActionSlot(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= _spaceHelmSlotActions.Count) return false;
            if (slotIndex < _spaceHelmSlotChrome.Count && _spaceHelmSlotChrome[slotIndex].Button != null && !_spaceHelmSlotChrome[slotIndex].Button.interactable)
                return false;
            _spaceHelmSlotActions[slotIndex]?.Invoke();
            return true;
        }

        public bool TriggerSurfaceActionSlot(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= _surfaceSlotActions.Count) return false;
            // Slot 7 (index 6) dynamically triggers Return Port when ore is stowed and ready — respect live interactable guard (B-05).
            if (slotIndex == 6 && IsSurfaceReturnPortButtonVisible)
            {
                if (_surfReturnPortBtn == null || !_surfReturnPortBtn.interactable || string.IsNullOrEmpty(_surfReturnPortId))
                    return false;
                OnCommandRequested?.Invoke($"+ship/plan {_surfReturnPortId}");
                return true;
            }
            if (slotIndex < _surfaceSlotChrome.Count && _surfaceSlotChrome[slotIndex].Button != null && !_surfaceSlotChrome[slotIndex].Button.interactable)
                return false;
            _surfaceSlotActions[slotIndex]?.Invoke();
            return true;
        }

        public bool TriggerArenaActionSlot(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= _arenaSlotActions.Count) return false;
            if (slotIndex < _arenaSlotChrome.Count && _arenaSlotChrome[slotIndex].Button != null && !_arenaSlotChrome[slotIndex].Button.interactable)
                return false;
            _arenaSlotActions[slotIndex]?.Invoke();
            return true;
        }

        public string GetOverlayActionSlotLabel(string context, int slotIndex)
        {
            List<string> labels = context == "Space Helm" ? _spaceHelmSlotLabels
                : context == "Surface Rig" ? _surfaceSlotLabels
                : context == "Ground Combat" ? _arenaSlotLabels
                : null;
            if (labels == null || slotIndex < 0 || slotIndex >= labels.Count) return string.Empty;
            if (context == "Surface Rig" && slotIndex == 6 && IsSurfaceReturnPortButtonVisible && _surfReturnPortBtnLbl != null)
                return _surfReturnPortBtnLbl.text ?? string.Empty;
            return labels[slotIndex] ?? string.Empty;
        }

        // Slice 3: Surface Rover HUD
        private GameObject _surfaceHudRoot;
        private Text _surfaceHeaderText;
        private Text _surfaceGaugesText;
        private Text _surfaceReadingsText;
        private GameObject _surfaceRigRow;
        private readonly List<Image> _surfaceRigBtnImages = new List<Image>();
        private readonly List<Text> _surfaceRigBtnLabels = new List<Text>();
        private readonly List<int> _surfaceRigBtnSlots = new List<int>();
        private readonly List<Image> _familyBtnImages = new List<Image>();
        private readonly List<Text> _familyBtnLabels = new List<Text>();
        private Image _surfScanBtnBg;
        private Image _surfSoundBtnBg;
        private Button _surfMineBtn;
        private Image _surfMineBtnBg;
        private Image _surfUnloadBtnBg;
        private Image _surfRecoverBtnBg;
        private Button _surfDriveNearestBtn;
        private Text _surfDriveNearestBtnLbl;
        private GameObject _surfAutoOpsRow;
        private Button _surfAutoPlanBtn;
        private Image _surfAutoPlanBtnImg;
        private Text _surfAutoPlanBtnLbl;
        private string _surfAutoPlanCmd = string.Empty;
        private Button _surfStopRunBtn;
        private Image _surfStopRunBtnImg;
        private Text _surfStopRunBtnLbl;
        private Button _surfLaunchBtn;
        private Text _surfLaunchBtnLbl;
        private Button _surfDumpBtn;
        private Image _surfDumpBtnImg;
        private Text _surfDumpBtnLbl;
        private Button _surfFleetTriageBtn;
        private Image _surfFleetTriageBtnImg;
        private Text _surfFleetTriageBtnLbl;
        private Button _surfReadingFilterBtn;
        private Image _surfReadingFilterBtnImg;
        private Text _surfReadingFilterBtnLbl;
        private int _surfFleetTriageSlot = -1;
        private string _surfFleetTriageCmd = string.Empty;
        private bool _surfDumpArmed;
        private int _surfDumpArmedSlot = -1;
        private int _surfDumpArmedTonnes = -1;
        private readonly List<Image> _surfPipeBtnImages = new List<Image>(4);
        private readonly List<Text> _surfPipeBtnLabels = new List<Text>(4);
        private Button _surfReturnPortBtn;
        private Text _surfReturnPortBtnLbl;
        private string _surfReturnPortId = string.Empty;
        private static readonly string[] SurfaceFamilyNames = { "volatiles", "metals", "strategic", "carbon" };

        // Diegetic OOC Simulator & Onboard Ship Engineering Simulator Modal (`room.simulator_lobby` / `interior:engineering`)
        private GameObject _arenaLobbyModal;
        private Text _arenaLobbyTitleText;
        private Text _arenaLobbyRelayText;
        private Text _arenaLobbySummaryText;
        private Text _arenaLobbyChassisSpecText;
        private Text _arenaLobbyLiveRosterText;
        private Text _arenaLobbyTournamentText;
        private GameObject _arenaLobbyCareerBar;
        private Text _arenaLobbyCareerText;
        private Button _arenaLobbyRecommendedBtn;
        private Text _arenaLobbyRecommendedBtnLabel;
        private string _recommendedDrillId = string.Empty;
        private string _selectedTournamentFilter = string.Empty;
        private TournamentBoardScope _selectedTournamentScope = TournamentBoardScope.All;
        private Button _tournamentScopeBtn;
        private Text _tournamentScopeBtnLabel;
        private readonly List<(string id, Image bg)> _tournamentFilterTabs = new List<(string id, Image bg)>();
        private Text _arenaLobbyReplayHintText;
        private GameObject _arenaLobbyReplayBox;
        private GameObject _arenaLobbyDebriefBox;
        private Image _arenaLobbyDebriefAccent;
        private Text _arenaLobbyDebriefText;
        private Button _arenaLobbyReflyBtn;
        private Button _arenaLobbyNextDrillBtn;
        private Text _arenaLobbyNextDrillLabel;
        private Button _arenaLobbyCopyReceiptBtn;
        private Text _arenaLobbyCopyReceiptLabel;
        private Button _arenaLobbyShareReceiptBtn;
        private Button _arenaLobbyStartBtn;
        private Text _arenaLobbyStartBtnLabel;
        private GameObject _arenaLobbyWalkRedBtn;
        private GameObject _arenaLobbyWalkBlueBtn;
        private GameObject _arenaLobbyBoardBtn;
        private GameObject _arenaLobbyRangeBtn;
        private Button _arenaLobbyRangeButton;
        private GameObject _arenaLobbyReturnIcBtn;
        private readonly List<Image> _teamBtnImages = new List<Image>();
        private readonly List<Image> _unitBtnImages = new List<Image>();
        private readonly List<Image> _aiFillBtnImages = new List<Image>();
        private readonly List<Button> _aiFillButtons = new List<Button>();
        private readonly List<Button> _arenaLobbyDrillButtons = new List<Button>();
        private readonly List<(Button btn, Text label, int rawCount, string mode, string defaultLabel)> _lobbyQuickPresets =
            new List<(Button, Text, int, string, string)>();
        private readonly List<Image> _aiClassBtnImages = new List<Image>();
        private readonly List<Button> _aiClassButtons = new List<Button>();
        private readonly List<Image> _modeBtnImages = new List<Image>();
        private readonly List<Button> _modeButtons = new List<Button>();
        private int _selectedLobbyAiClassIdx = -1;
        private int _selectedLobbyAiMindIdx;
        private int _selectedLobbyOwnMindIdx = -1;
        private Text _lobbyAiMindCycleLabel;
        private Button _lobbyOwnMindCycleBtn;
        private Text _lobbyOwnMindCycleLabel;
        private const int MaxRecentReplayPills = 4;

        private sealed class PooledReplayPill
        {
            public GameObject Root;
            public Button Button;
            public Text Label;
            public ulong MatchId;
        }

        private readonly List<PooledReplayPill> _recentReplayPills = new List<PooledReplayPill>(MaxRecentReplayPills);
        private readonly List<(ulong matchId, string badge)> _parsedHistoryMatches = new List<(ulong, string)>(MaxRecentReplayPills);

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
                   !string.IsNullOrEmpty(s.MotorGoal) && string.IsNullOrEmpty(s.MotorOutcome) &&
                   string.Equals(s.MotorGoal.Trim(), _keySpotDriveButtons[index].Letter, StringComparison.OrdinalIgnoreCase);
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

        private const string DefaultLobbyRosterHint =
            "Walk north into <b>Red Room</b> or south into <b>Blue Room</b> after <b>SIM START</b>, then press <b>[E]</b> on your pod (or click <b>BOARD POD</b>)!";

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

        public bool IsLobbyModalOpen => _arenaLobbyModal != null && _arenaLobbyModal.activeSelf;
        public bool IsSpaceFireCardVisible => _spaceFireCard != null && _spaceFireCard.activeSelf;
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
            _font = sharedFont != null ? sharedFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _familyBtnImages.Clear();
            _familyBtnLabels.Clear();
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
            _surfaceSlotActions.Clear();
            _surfaceSlotLabels.Clear();
            _surfaceSlotChrome.Clear();
            _arenaSlotActions.Clear();
            _arenaSlotLabels.Clear();
            _arenaSlotChrome.Clear();

            if (gameplayHudRoot == null) return;

            // 1. Slice 2 Orbital Mining, Space Tactical Bar & Doc 49 (`CC.9`) Fire-Control Card
            BuildSlice2OrbitalOpsBar(gameplayHudRoot);
            BuildSpaceFireControlCard(gameplayHudRoot);

            // 2. Slice 3 Planetary Surface & Quarry HUD (shown when live rover excursion is active)
            BuildSlice3SurfaceHud(gameplayHudRoot);

            // 3. Diegetic OOC Simulator Selector Console GUI & Pooled 3D Cockpit HUD
            BuildArenaLobbyModal(gameplayHudRoot);
            BuildArenaBattleCockpitHud(gameplayHudRoot);
        }

        public void BindControllers(
            SurfaceMiningController surface,
            OocArenaController arena,
            SpaceFlightController space = null)
        {
            if (_surface != null) _surface.OnSurfaceTelemetryChanged -= RefreshSurfaceHud;
            if (_arena != null) _arena.OnArenaStateUpdated -= RefreshArenaHud;
            if (_space != null) _space.OnSpaceTelemetryChanged -= RefreshSpaceFireCard;

            _surface = surface;
            _arena = arena;
            _space = space;

            if (_surface != null) _surface.OnSurfaceTelemetryChanged += RefreshSurfaceHud;
            if (_arena != null) _arena.OnArenaStateUpdated += RefreshArenaHud;
            if (_space != null) _space.OnSpaceTelemetryChanged += RefreshSpaceFireCard;

            RefreshLobbySelectionHighlights();
            RefreshSurfaceHud();
            RefreshArenaHud();
            RefreshSpaceFireCard();
        }

        private void OnDestroy()
        {
            if (_surface != null) _surface.OnSurfaceTelemetryChanged -= RefreshSurfaceHud;
            if (_arena != null) _arena.OnArenaStateUpdated -= RefreshArenaHud;
            if (_space != null) _space.OnSpaceTelemetryChanged -= RefreshSpaceFireCard;
            if (_questJournal != null)
            {
                _questJournal.OnQuestsPanelUpdated -= RefreshSurfaceHud;
                _questJournal.OnQuestsPanelUpdated -= RefreshOrbitalQuestStrip;
            }
            if (_tradeState != null)
            {
                _tradeState.OnStateChanged -= RefreshOrbitalQuestStrip;
                _tradeState.OnStateChanged -= RefreshSurfaceHud;
            }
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
            _orbitalQuestCommand = string.Empty;
            _orbitalQuestOpenGround = false;
            _surfReturnPortId = string.Empty;
            HighlightedSurfaceQuestStepForTests = string.Empty;
            if (_orbitalOpsBar != null) _orbitalOpsBar.SetActive(false);
            if (_orbitalQuestStrip != null) _orbitalQuestStrip.SetActive(false);
            if (_surfReturnPortBtn != null) _surfReturnPortBtn.gameObject.SetActive(false);
            _boundTargetBestWeaponId = string.Empty;
            _boundTargetVolleyCommands = Array.Empty<string>();
            _spacePicketAlertActive = false;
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
            _spaceGuidanceMode = string.Empty;
            _spaceTowTarget = string.Empty;
            if (_space != null) _space.ActiveTowTargetId = string.Empty;
            _spaceAutopilotDest = string.Empty;
            _spaceBridgeSeat = string.Empty;
            if (_space != null) _space.ActiveBridgeSeat = string.Empty;
            RefreshSpaceBridgeSeatButtons();
            _spaceDecoupled = false;
            ClearArmedSpaceConfirm();
            if (_spaceDecoupleBg != null) _spaceDecoupleBg.color = new Color(0.20f, 0.30f, 0.44f);
            if (_spaceDecoupleLabel != null) _spaceDecoupleLabel.text = "DECOUPLE";
            if (_spaceTowBg != null) _spaceTowBg.color = new Color(0.14f, 0.42f, 0.34f);
            if (_spaceTowLabel != null) _spaceTowLabel.text = "TOW";
            if (_spaceRelTowBg != null) _spaceRelTowBg.color = new Color(0.32f, 0.22f, 0.22f);
            if (_spaceRelTowBtn != null) _spaceRelTowBtn.interactable = false;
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
            _spaceTallyFired = 0;
            _spaceTallySalvos = 0;
            _spaceTallyImpacts = 0;
            _spaceTallyPdc = 0;
            LastCopiedSpaceEngagementLog = string.Empty;
            RefreshSpaceCombatLogDisplay();
            if (_spacePicketAlertBar != null) _spacePicketAlertBar.SetActive(false);
            if (_spaceCriticalAlertBar != null) _spaceCriticalAlertBar.SetActive(false);
            if (_spaceFireCard != null) _spaceFireCard.SetActive(false);
            if (_surfaceHudRoot != null) _surfaceHudRoot.SetActive(false);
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
            _parsedHistoryMatches.Clear();
            RefreshRecentReplayPills();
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
            RefreshOrbitalQuestStrip();
            RefreshSpaceFireCard();
        }

        /// <summary>
        /// Declutters the Bridge HUD for commercial/new-player flight by hiding the 8-button Zero-G
        /// Mining row and 9-button Naval Combat row when no rocks, weapons, or hostile contacts are
        /// active unless the pilot explicitly opens the OPS / TAC drawer.
        /// </summary>
        public void RefreshOrbitalOpsVisibility()
        {
            bool showHelm = _seatedAtHelm &&
                            (_surface == null || !_surface.IsExcursionActive) &&
                            (_arena == null || !_arena.IsArenaActive);
            if (_orbitalOpsBar == null) return;
            _orbitalOpsBar.SetActive(showHelm);
            if (!showHelm) return;

            bool hasRock = false;
            bool hasHostile = false;
            if (_space != null)
            {
                if (_space.HasClusterMiningTelemetry || !string.IsNullOrEmpty(_space.SelectedRockId))
                    hasRock = true;
                var blips = _space.RadarBlips;
                if (blips != null)
                {
                    for (int i = 0; i < blips.Count; i++)
                    {
                        if (blips[i].IsRock) hasRock = true;
                        if (blips[i].IsHostile || blips[i].IsTorpedo) hasHostile = true;
                    }
                }
            }
            bool hasWeaponsOrLock = _space != null &&
                                    ((_space.FireMounts != null && _space.FireMounts.Count > 0) ||
                                     (_space.ActiveLock != null && !string.IsNullOrEmpty(_space.ActiveLock.ShipId)) ||
                                     hasHostile);

            bool showMining = IsOpsDrawerExpanded || hasRock;
            bool showTac = IsOpsDrawerExpanded || hasWeaponsOrLock;

            if (_zeroGMiningRow != null) _zeroGMiningRow.SetActive(showMining);
            if (_navalTacticalRow != null) _navalTacticalRow.SetActive(showTac);

            bool anyOpsRow = showMining || showTac;
            if (_orbitalOpsBarBg != null)
                _orbitalOpsBarBg.color = anyOpsRow ? new Color(0.03f, 0.08f, 0.14f, 0.92f) : Color.clear;
            if (_orbitalOpsBarRt != null)
            {
                // Keep exact horizontal anchor (`452..-16`) cleanly above HelmFlightDeckBar (`96..144`)
                // and collapse vertical height cleanly when docked/unarmed so `_orbitalQuestStrip` docks cleanly above.
                float topY = anyOpsRow ? 228f : 148f;
                _orbitalOpsBarRt.offsetMin = new Vector2(452f, 148f);
                _orbitalOpsBarRt.offsetMax = new Vector2(-16f, topY);
            }
            RefreshOrbitalOpsBarInteractivity();
        }

        private void RefreshOrbitalLicenseReadiness(out string collarLicenseTag)
        {
            collarLicenseTag = string.Empty;
            _spaceLicenseCmd = string.Empty;
            OrbitalLicenseStatusSnapshot = string.Empty;
            var standing = _tradeState != null
                ? TacSimEconomyParsers.ParseAccountStandingLines(_tradeState.AccountStandingLines)
                : new ParsedAccountStanding();

            bool showBtn = true;
            bool interactable = true;
            string btnLabel = "CHECK LICENSE";
            Color btnCol = new Color(0.16f, 0.38f, 0.50f);

            if (!standing.HasLicense)
            {
                OrbitalLicenseStatusSnapshot = "License: Unchecked";
                collarLicenseTag = " · License: Unchecked";
                _spaceLicenseCmd = "space:license_check";
                btnLabel = "CHECK LICENSE";
            }
            else if (string.Equals(standing.LicenseState, "active", StringComparison.OrdinalIgnoreCase))
            {
                string daysPart = standing.LicenseDaysLeft > 0 ? $" ({standing.LicenseDaysLeft}d)" : string.Empty;
                OrbitalLicenseStatusSnapshot = $"License: Active{daysPart}";
                collarLicenseTag = $" · License: Active{daysPart}";
                showBtn = false;
            }
            else if (string.Equals(standing.LicenseState, "grace", StringComparison.OrdinalIgnoreCase))
            {
                OrbitalLicenseStatusSnapshot = "License: Grace — Renew";
                collarLicenseTag = " · [LICENSE GRACE — RENEW]";
                _spaceLicenseCmd = "space:license_buy";
                btnLabel = "RENEW LICENSE";
                btnCol = new Color(0.58f, 0.42f, 0.10f);
            }
            else if (string.Equals(standing.LicenseState, "suspended", StringComparison.OrdinalIgnoreCase))
            {
                OrbitalLicenseStatusSnapshot = "License: Suspended";
                collarLicenseTag = " · [LICENSE SUSPENDED]";
                interactable = false;
                btnLabel = "LICENSE SUSPENDED";
                btnCol = new Color(0.42f, 0.16f, 0.16f);
            }
            else
            {
                string badge = !string.IsNullOrEmpty(standing.LicenseBadgeLabel) ? standing.LicenseBadgeLabel : "No License";
                OrbitalLicenseStatusSnapshot = $"License: {badge} (2,500cr)";
                collarLicenseTag = $" · [{badge.ToUpperInvariant()} — 2,500cr]";
                _spaceLicenseCmd = "space:license_buy";
                btnLabel = "BUY LICENSE";
                btnCol = new Color(0.56f, 0.24f, 0.14f);
            }

            bool isPaidBuy = string.Equals(_spaceLicenseCmd, "space:license_buy", StringComparison.OrdinalIgnoreCase);
            _spaceLicenseIsGrace = string.Equals(standing.LicenseState, "grace", StringComparison.OrdinalIgnoreCase);
            _spaceLicenseCurrentSig = $"{standing.HasLicense}:{standing.LicenseState}:{_spaceLicenseCmd}";
            if (!isPaidBuy || !string.Equals(_spaceLicenseArmedSig, _spaceLicenseCurrentSig, StringComparison.OrdinalIgnoreCase))
            {
                _spaceLicenseBuyArmed = false;
                _spaceLicenseArmedSig = string.Empty;
            }
            if (isPaidBuy && _spaceLicenseBuyArmed)
            {
                btnLabel = _spaceLicenseIsGrace ? "CONFIRM RENEW (2500cr)" : "CONFIRM BUY (2500cr)";
                btnCol = new Color(0.74f, 0.24f, 0.14f);
            }

            if (_spaceLicenseBtn != null)
            {
                _spaceLicenseBtn.gameObject.SetActive(showBtn);
                _spaceLicenseBtn.interactable = showBtn && interactable;
                if (_spaceLicenseBtnLbl != null) _spaceLicenseBtnLbl.text = btnLabel;
                if (_spaceLicenseBtnImg != null) _spaceLicenseBtnImg.color = btnCol;
            }
        }

        private void RefreshOrbitalOpsBarInteractivity()
        {
            bool hullWrecked = _space != null && _space.IsHullWrecked;
            bool dockingActive = _space != null && _space.IsDockingActive;
            bool hasBurnDv = _space == null || !_space.HasDeltaV || _space.DeltaVMps > 0;
            bool canMine = !hullWrecked && !dockingActive;
            bool canMineBurn = canMine && hasBurnDv;

            if (_spacePingRocksBtn != null) _spacePingRocksBtn.interactable = canMine;
            if (_spaceMineStatusBtn != null) _spaceMineStatusBtn.interactable = canMine;
            RefreshOrbitalLicenseReadiness(out _);
            // Review B-94 + B-141: Disable rock approach buttons when already matched to that rock OR while collector drones are out.
            string activeMatchedRock = _space != null ? _space.AuthoritativeMatchedRockId : string.Empty;
            string activeApproachRock = _space != null ? _space.AuthoritativeApproachingRockId : string.Empty;
            bool dronesOut = _space != null && _space.AuthoritativeActiveDroneCount > 0;
            bool canApproachRock = canMineBurn && !dronesOut;
            if (_spaceRockABtn != null) _spaceRockABtn.interactable = canApproachRock && !string.Equals(activeMatchedRock, "A", StringComparison.OrdinalIgnoreCase);
            if (_spaceRockBBtn != null) _spaceRockBBtn.interactable = canApproachRock && !string.Equals(activeMatchedRock, "B", StringComparison.OrdinalIgnoreCase);
            if (_spaceRockCBtn != null) _spaceRockCBtn.interactable = canApproachRock && !string.Equals(activeMatchedRock, "C", StringComparison.OrdinalIgnoreCase);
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
                _spaceNextRockBtn.interactable = canApproachRock && hasNextRock;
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
                    _spaceTopOreRockBtn.interactable = canApproachTop;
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
                    _spaceTopOreRockBtn.interactable = false;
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
                    _spaceBestAssayBtn.interactable = canApproachAssay;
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
                    _spaceBestAssayBtn.interactable = false;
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
            int opsActiveDrones = _space != null ? _space.AuthoritativeActiveDroneCount : 0;
            int opsMaxDrones = (_space != null && _space.AuthoritativeMaxDrones > 0) ? _space.AuthoritativeMaxDrones : MaxCollectorDroneSlots;
            bool opsProspectorReq = _space != null && _space.HasAuthoritativeProspectorFlag && !_space.AuthoritativeIsProspector;
            IsOrbitalProspectorRequired = opsProspectorReq;
            bool opsDroneBayFull = opsActiveDrones >= opsMaxDrones;
            bool opsLaserActive = _space != null && _space.IsAuthoritativeMiningLaserActive;
            if (_spaceMatchVelBtn != null) _spaceMatchVelBtn.interactable = canMineBurn;
            if (_spaceMiningLaserBtn != null) _spaceMiningLaserBtn.interactable = canMine && !activeDepletedNow && !opsLaserActive;
            if (_spaceDroneSortieBtn != null) _spaceDroneSortieBtn.interactable = canMine && !activeDepletedNow && !opsProspectorReq && !opsDroneBayFull && !IsOrbitalDroneStandoffBlocked;
            OrbitalAssaySummarySnapshot = _tradeState != null ? _tradeState.FormatOrbitalAssaySummary() : string.Empty;
            string tenureRockId = !string.IsNullOrEmpty(_lastCollarActiveRock)
                ? _lastCollarActiveRock
                : (!string.IsNullOrEmpty(activeMatchedRock)
                    ? activeMatchedRock
                    : (!string.IsNullOrEmpty(activeApproachRock)
                        ? activeApproachRock
                        : (_space != null ? _space.SelectedRockId : string.Empty)));
            ApplySpaceTenureButtonGuards(canMine, tenureRockId);
            if (_spaceScanSlotBtn != null) _spaceScanSlotBtn.interactable = !hullWrecked;
            if (_spacePdcAutoSlotBtn != null) _spacePdcAutoSlotBtn.interactable = !hullWrecked;
            if (_spaceRowTacSubmitPicketBtn != null) _spaceRowTacSubmitPicketBtn.interactable = !hullWrecked && !dockingActive;
            if (_spaceRowTacRunPicketBtn != null) _spaceRowTacRunPicketBtn.interactable = !hullWrecked && hasBurnDv && !dockingActive;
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
                if (_orbitalQuestStrip != null && _orbitalQuestStrip.activeSelf) yMin += 32f;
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
            if (_space != null && (_space.IsHullWrecked || _space.IsDockingActive))
                return false;
            OnCommandRequested?.Invoke(_orbitalCollarPrimaryCmd);
            return true;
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

            double rangeM = explicitRangeMeters;
            if (rangeM < 0.0 && _space != null && _space.RadarBlips != null)
            {
                for (int i = 0; i < _space.RadarBlips.Count; i++)
                {
                    var b = _space.RadarBlips[i];
                    if (b.IsRock && string.Equals(b.Id, activeRock, StringComparison.OrdinalIgnoreCase))
                    {
                        rangeM = Math.Max(0.0, b.RangeKm * 1000.0);
                        break;
                    }
                }
            }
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
                    long estCr = (long)Math.Round((lq.BestBidMinor * laserYield) / 100.0);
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
            bool collarInteractable = !hullWrecked && !dockingActive && !collarBlockedByFullHold && !collarBlockedByDepleted && !collarBlockedByLaserCycling && (!collarNeedsDv || hasCollarDv);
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
            else if (!collarInteractable)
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
                        long estUpsideCr = (long)Math.Round((freeT * (double)specVal.BestBidMinor) / 100.0);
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
                            fSb.Append($"{fo.OreLabel} ({fo.BestBidMinor / 100}cr/t)");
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
                targetFamilyTxt = $" · Target: {selectedFamOpt.OreLabel} ({selectedFamOpt.BestBidMinor / 100}cr/t)";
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
                var blipTenureKind = ParseLiveRockTenureKind(liveRkBlip.TenureKind);
                string tLbl = FormatLiveRockTenureLabel(blipTenureKind, liveRkBlip.TenureHolder, liveRkBlip.Contestable);
                if (!string.IsNullOrEmpty(tLbl))
                    assayTxt = $" · Tenure: {tLbl}";
                if (TacSimTradeAndShipState.IsOrbitalRockBloomRisk(effectiveZone, blipTenureKind))
                    assayRiskOrDepletedTxt = " · [+18 BLOOM HEAT RISK]";
            }
            int liveBloomHeat = Math.Max(
                _tradeState != null && _tradeState.OrbitalMiningStatus.Active ? _tradeState.OrbitalMiningStatus.FrontierBloomHeat : 0,
                _space != null ? _space.AuthoritativeFrontierBloomHeat : 0);
            if (liveBloomHeat > 0)
            {
                bloomHeatTxt = $" · Bloom Heat: {liveBloomHeat}";
            }
            string cycleForecastTxt = string.Empty;
            if (isMatched && !holdFull && !collarRockDepleted && freeT > 0)
            {
                int cyclesToFill = (int)Math.Ceiling(freeT / 4.0);
                cycleForecastTxt = $" · ~{cyclesToFill} laser cycles (~{cyclesToFill}m IC to fill)";
            }
            RefreshOrbitalLicenseReadiness(out string licenseCollarTxt);
            ApplySpaceTenureButtonGuards(!hullWrecked && !dockingActive, activeRock);
            if (_orbitalCollarText != null)
            {
                SetRect(_orbitalCollarText.rectTransform, new Vector2(0f, 0.34f), new Vector2(1f, 1f), new Vector2(10f, 0f), new Vector2(textRightInset, -2f));
                _orbitalCollarText.text = $"COLLAR: ROCK {activeRock}{spectralTxt} · {rangeTxt}{speedTxt}{etaTxt} · {statusTag}{laserTelemetryTxt}{dronesTxt}{droneWingTxt}{standoffTxt}{holdTxt}{cycleForecastTxt}{targetFamilyTxt}{assayTxt}{assayRiskOrDepletedTxt}{bloomHeatTxt}{licenseCollarTxt}{upsideOrAlertTxt}";
            }
            if (_orbitalCollarTrackRt != null)
            {
                SetRect(_orbitalCollarTrackRt, new Vector2(0f, 0.10f), new Vector2(1f, 0.30f), new Vector2(10f, 0f), new Vector2(textRightInset, 0f));
            }
            bool dronesCanLaunch = !hullWrecked && !dockingActive && !holdFull && !collarRockDepleted && !prospectorRequired && !droneBayFull && !dronesTooClose;
            if (_orbitalCollarDronesBtn != null)
            {
                _orbitalCollarDronesBtn.gameObject.SetActive(showCollarDrones);
                _orbitalCollarDronesBtn.interactable = dronesCanLaunch;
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
                _orbitalCollarFullDronesBtn.interactable = dronesCanLaunch;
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
                bool canResetStandoff = showStandoffReset && !hullWrecked && !dockingActive && hasCollarDv && !stationHeldByDrones;
                _orbitalCollarStandoffResetBtn.gameObject.SetActive(showStandoffReset);
                _orbitalCollarStandoffResetBtn.interactable = canResetStandoff;
                if (_orbitalCollarStandoffResetBtnLbl != null && showStandoffReset)
                {
                    _orbitalCollarStandoffResetBtnLbl.text = stationHeldByDrones
                        ? "DRONES OUT"
                        : (!hasCollarDv ? "0 dV" : "RESET 600m");
                }
            }
            if (_spaceMiningLaserBtn != null)
                _spaceMiningLaserBtn.interactable = !hullWrecked && !dockingActive && !collarRockDepleted && !anyLaserActive;
            if (_spaceDroneSortieBtn != null)
                _spaceDroneSortieBtn.interactable = !hullWrecked && !dockingActive && !collarRockDepleted && !prospectorRequired && !droneBayFull && !dronesTooClose;
            if (_orbitalCollarTargetBestBtn != null)
            {
                _orbitalCollarTargetBestBtn.gameObject.SetActive(showCollarTargetBest);
                _orbitalCollarTargetBestBtn.interactable = !hullWrecked && !dockingActive;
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
            if (_orbitalCollarPrimaryBtn != null)
                _orbitalCollarPrimaryBtn.interactable = collarInteractable;
            if (_orbitalCollarPrimaryBtnLbl != null)
                _orbitalCollarPrimaryBtnLbl.text = btnLabel;
            if (_orbitalCollarPrimaryBtnImg != null)
                _orbitalCollarPrimaryBtnImg.color = btnCol;

            if (_orbitalCollarBarRt != null)
            {
                bool questVisible = _orbitalQuestStrip != null && _orbitalQuestStrip.activeSelf;
                float yMin = questVisible ? 36f : 4f;
                _orbitalCollarBarRt.offsetMin = new Vector2(0f, yMin);
                _orbitalCollarBarRt.offsetMax = new Vector2(0f, yMin + 32f);
            }
            _orbitalCollarBar.SetActive(true);
        }

        private static TacSimTradeAndShipState.OrbitalRockTenureKind ParseLiveRockTenureKind(string rawKind)
        {
            switch ((rawKind ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "commons": return TacSimTradeAndShipState.OrbitalRockTenureKind.Commons;
                case "open": return TacSimTradeAndShipState.OrbitalRockTenureKind.Open;
                case "yours": return TacSimTradeAndShipState.OrbitalRockTenureKind.Yours;
                case "held": return TacSimTradeAndShipState.OrbitalRockTenureKind.Held;
                default: return TacSimTradeAndShipState.OrbitalRockTenureKind.Unknown;
            }
        }

        private static string FormatLiveRockTenureLabel(
            TacSimTradeAndShipState.OrbitalRockTenureKind kind,
            string holder,
            bool contestable)
        {
            string baseLbl;
            switch (kind)
            {
                case TacSimTradeAndShipState.OrbitalRockTenureKind.Commons: baseLbl = "Commons"; break;
                case TacSimTradeAndShipState.OrbitalRockTenureKind.Open: baseLbl = "Open"; break;
                case TacSimTradeAndShipState.OrbitalRockTenureKind.Yours: baseLbl = "Your Claim"; break;
                case TacSimTradeAndShipState.OrbitalRockTenureKind.Held:
                    baseLbl = !string.IsNullOrEmpty(holder) ? $"Held by {holder}" : "Held";
                    break;
                default: return string.Empty;
            }
            return contestable ? $"{baseLbl} [Contestable]" : baseLbl;
        }

        private void ApplySpaceTenureButtonGuards(bool canMine, string rockId)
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
                kind = ParseLiveRockTenureKind(rkBlip.TenureKind);
                liveContestable = rkBlip.Contestable;
            }
            bool stakeAllowed = canMine && (kind == TacSimTradeAndShipState.OrbitalRockTenureKind.Unknown ||
                                            kind == TacSimTradeAndShipState.OrbitalRockTenureKind.Open);
            bool contestAllowed = canMine && (kind == TacSimTradeAndShipState.OrbitalRockTenureKind.Unknown ||
                                              (kind == TacSimTradeAndShipState.OrbitalRockTenureKind.Held && (!hasLiveBlip || liveContestable)));

            if (_spaceStakeClaimBtn != null)
            {
                _spaceStakeClaimBtn.interactable = stakeAllowed;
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
                _spaceContestClaimBtn.interactable = contestAllowed;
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
            _spaceLicenseBtnImg = _spaceLicenseBtn.GetComponent<Image>();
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
                if (!ConsumeOrArmSpaceConfirm("space_contest_claim", _spaceContestClaimBtn, "CONTEST", "CONFIRM CONTEST"))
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
                if (!ConsumeOrArmSpaceConfirm("space_row_run_picket", _spaceRowTacRunPicketBtn, "RUN PICKET", "CONFIRM RUN"))
                    return;
                OnCommandRequested?.Invoke("+helm/run");
            });

            // Compact quest navigation & Step 6 surface-mining strip docked right above Orbital Ops Bar
            _orbitalQuestStrip = CreatePanel(
                _orbitalOpsBar.transform,
                "OrbitalQuestStrip",
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
                new Vector2(0f, 4f),
                new Vector2(0f, 32f),
                new Color(0.08f, 0.11f, 0.17f, 0.94f));
            _orbitalQuestStripImg = _orbitalQuestStrip.GetComponent<Image>();
            _orbitalQuestAccentImg = CreatePanel(
                _orbitalQuestStrip.transform,
                "QuestAccent",
                new Vector2(0f, 0f),
                new Vector2(0f, 1f),
                Vector2.zero,
                new Vector2(3f, 0f),
                new Color(1.0f, 0.80f, 0.28f, 0.96f)).GetComponent<Image>();
            _orbitalQuestText = CreateTxt(
                _orbitalQuestStrip.transform,
                string.Empty,
                11,
                FontStyle.Bold,
                TextAnchor.MiddleLeft,
                new Color(1.0f, 0.88f, 0.52f));
            _orbitalQuestText.supportRichText = false;
            SetRect(_orbitalQuestText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-190f, -2f));
            _orbitalQuestBtn = CreateBtn(
                _orbitalQuestStrip.transform,
                string.Empty,
                new Color(0.56f, 0.40f, 0.10f),
                () => TriggerOrbitalQuestAction());
            _orbitalQuestBtnLbl = _orbitalQuestBtn.GetComponentInChildren<Text>();
            if (_orbitalQuestBtnLbl != null) _orbitalQuestBtnLbl.fontSize = 11;
            SetRect(_orbitalQuestBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-184f, 3f), new Vector2(-6f, -3f));
            _orbitalQuestStrip.SetActive(false);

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

        private bool TryResolvePostMineReturnPort(QuestSurfaceMiningStatus qm, out string portId, out string portLabel)
        {
            portId = string.Empty;
            portLabel = string.Empty;
            if (!qm.MineDone || _questJournal == null) return false;
            if (_questJournal.TryGetActiveDestinationPort(out var retDest))
            {
                portId = retDest.PortId;
                portLabel = retDest.PortLabel;
                return !string.IsNullOrEmpty(portId);
            }
            var tracked = _questJournal.GetTrackedActiveQuest();
            string inferred = TacSimQuestJournal.InferStationPortFromRoomEntry(tracked?.NextRoomEntry);
            if (string.IsNullOrEmpty(inferred)) inferred = "ceres";
            portId = inferred;
            portLabel = inferred switch
            {
                "stickney" => "Stickney Yards",
                "luna" => "Aitken Basin",
                "deimos" => "Voltaire Base",
                "titan" => "Ligeia Dock",
                _ => "Ceres Freeport"
            };
            return true;
        }

        private static bool MatchesOrbitalPort(string rawPort, string portId, string portLabel)
        {
            if (string.IsNullOrWhiteSpace(rawPort)) return false;
            string low = rawPort.Trim().ToLowerInvariant();
            string pid = (portId ?? string.Empty).Trim().ToLowerInvariant();
            string plbl = (portLabel ?? string.Empty).Trim().ToLowerInvariant();
            return (!string.IsNullOrEmpty(pid) && (low == pid || low.Contains(pid, StringComparison.Ordinal))) ||
                   (!string.IsNullOrEmpty(plbl) && (low == plbl || low.Contains(plbl, StringComparison.Ordinal)));
        }

        private void SetOrbitalQuestTheme(Color panelBg, Color accentCol, Color textCol, Color buttonCol)
        {
            if (_orbitalQuestStripImg != null) _orbitalQuestStripImg.color = panelBg;
            if (_orbitalQuestAccentImg != null) _orbitalQuestAccentImg.color = accentCol;
            if (_orbitalQuestText != null) _orbitalQuestText.color = textCol;
            if (_orbitalQuestBtn != null)
            {
                var img = _orbitalQuestBtn.GetComponent<Image>();
                if (img != null) img.color = buttonCol;
            }
        }

        private void RefreshOrbitalQuestStrip()
        {
            if (_orbitalQuestStrip == null) return;
            string curPort = !string.IsNullOrEmpty(_tradeState?.ActiveVenue)
                ? _tradeState.ActiveVenue
                : _tradeState?.AboardDockedPortHint;
            string dockedPort = _tradeState?.AboardDockedPortHint ?? string.Empty;
            bool hasLiveStowage = _tradeState != null && !string.IsNullOrEmpty(_tradeState.ShipHullId);

            QuestDestinationHint hint = default;
            bool hasDest = _questJournal != null &&
                (_questJournal.TryGetActiveDestinationPort(out hint) ||
                 _questJournal.TryGetNextGuidedOfferDestination(curPort, out hint));
            QuestSurfaceMiningStatus activeQm = default;
            bool hasAnyMining = _questJournal != null &&
                _questJournal.TryGetActiveSurfaceMiningStatus(out activeQm);
            bool hasMiningStatus = !hasDest && hasAnyMining;

            var tracked = _questJournal?.GetTrackedActiveQuest();
            string stepSuffix = string.Empty;
            if (_questJournal != null)
            {
                int step = tracked != null ? TacSimQuestJournal.GuidedStepNumber(tracked.Key) : 0;
                if (step <= 0 && _questJournal.TryGetNextGuidedOffer(out var nextOffer))
                    step = nextOffer.Step;
                if (step > 0)
                    stepSuffix = $" [Step {step}/7]";
            }

            int heldOre = hasLiveStowage && hasAnyMining && activeQm.MineDone
                ? _tradeState.GetHoldCommodityQuantity(activeQm.TargetOreSlug)
                : -1;
            bool recoverRigFirst = hasAnyMining && activeQm.MineDone && heldOre == 0;
            bool oreHoldReady = hasAnyMining && activeQm.MineDone && heldOre > 0;

            Color goldPanel = new Color(0.08f, 0.11f, 0.17f, 0.94f);
            Color goldAccent = new Color(1.0f, 0.80f, 0.28f, 0.96f);
            Color goldText = new Color(1.0f, 0.88f, 0.52f);
            Color goldBtn = new Color(0.56f, 0.40f, 0.12f);

            Color greenPanel = new Color(0.05f, 0.18f, 0.13f, 0.95f);
            Color greenAccent = new Color(0.33f, 0.93f, 0.60f, 1.0f);
            Color greenText = new Color(0.72f, 0.98f, 0.84f);
            Color greenBtn = new Color(0.14f, 0.52f, 0.34f);

            Color warnPanel = new Color(0.16f, 0.11f, 0.06f, 0.95f);
            Color warnAccent = new Color(1.0f, 0.68f, 0.24f, 1.0f);
            Color warnText = new Color(1.0f, 0.86f, 0.52f);
            Color warnBtn = new Color(0.64f, 0.28f, 0.12f);

            Color recoverPanel = new Color(0.24f, 0.08f, 0.09f, 0.96f);
            Color recoverAccent = new Color(1.0f, 0.47f, 0.40f, 1.0f);
            Color recoverText = new Color(1.0f, 0.72f, 0.68f);
            Color recoverBtn = new Color(0.68f, 0.22f, 0.20f);

            if (recoverRigFirst)
            {
                _orbitalQuestCommand = "+tv/1 recover go";
                _orbitalQuestOpenGround = false;
                string oreName = string.IsNullOrEmpty(activeQm.TargetOreSlug)
                    ? "ore"
                    : activeQm.TargetOreSlug.Replace('_', ' ');
                if (_orbitalQuestText != null)
                    _orbitalQuestText.text = $"[RECOVER RIG FIRST] Hold 0t {oreName} — {activeQm.QuestTitle}{stepSuffix}";
                if (_orbitalQuestBtnLbl != null)
                    _orbitalQuestBtnLbl.text = "RECOVER RIG";
                SetOrbitalQuestTheme(recoverPanel, recoverAccent, recoverText, recoverBtn);
                _orbitalQuestStrip.SetActive(true);
            }
            else if (hasDest)
            {
                bool arrivedAtDest = !string.IsNullOrEmpty(dockedPort) &&
                    MatchesOrbitalPort(dockedPort, hint.PortId, hint.PortLabel) &&
                    (!hasAnyMining || oreHoldReady || (tracked != null && (tracked.CanFinishNow || tracked.ReadyToFinish)));
                _orbitalQuestOpenGround = false;
                if (arrivedAtDest)
                {
                    _orbitalQuestCommand = "+ship/leave";
                    if (_orbitalQuestText != null)
                        _orbitalQuestText.text = $"[QUEST ARRIVED] At {hint.PortLabel.ToUpperInvariant()} — {hint.QuestTitle}{stepSuffix}";
                    if (_orbitalQuestBtnLbl != null)
                        _orbitalQuestBtnLbl.text = "LEAVE SHIP";
                    SetOrbitalQuestTheme(greenPanel, greenAccent, greenText, greenBtn);
                }
                else if (oreHoldReady)
                {
                    _orbitalQuestCommand = $"+ship/plan {hint.PortId}";
                    bool isSurfacePad = TacSimQuestJournal.IsSurfaceLandingPadPort(curPort);
                    QuestSailingPreflightReadiness orePf = default;
                    bool orePfBlocked = hasLiveStowage &&
                        _questJournal != null &&
                        _questJournal.TryGetSailingPreflightReadiness(_tradeState, out orePf) &&
                        !orePf.Ready;
                    string padWarn = orePfBlocked && isSurfacePad
                        ? $" · [CHECK HOLD] — Surface pad (no market); restock at {hint.PortLabel}"
                        : string.Empty;
                    if (_orbitalQuestText != null)
                        _orbitalQuestText.text = $"[ORE HOLD READY] Return: {hint.PortLabel.ToUpperInvariant()} — {hint.QuestTitle}{stepSuffix}{padWarn}";
                    if (_orbitalQuestBtnLbl != null)
                        _orbitalQuestBtnLbl.text = $"PLAN: {hint.PortId.ToUpperInvariant()}";
                    SetOrbitalQuestTheme(orePfBlocked && isSurfacePad ? warnPanel : greenPanel,
                        orePfBlocked && isSurfacePad ? warnAccent : greenAccent,
                        orePfBlocked && isSurfacePad ? warnText : greenText,
                        orePfBlocked && isSurfacePad ? warnBtn : greenBtn);
                }
                else
                {
                    _orbitalQuestCommand = $"+ship/plan {hint.PortId}";
                    bool isSurfacePad = TacSimQuestJournal.IsSurfaceLandingPadPort(curPort);
                    string pfTag = string.Empty;
                    bool pfWarn = false;
                    QuestSailingPreflightReadiness pf = default;
                    bool hasPf = hasLiveStowage && _questJournal != null &&
                        _questJournal.TryGetSailingPreflightReadiness(_tradeState, out pf);
                    if (hasPf)
                    {
                        pfTag = pf.Ready ? " · [PRE-FLIGHT OK]" : " · [CHECK HOLD]";
                        pfWarn = !pf.Ready;
                    }
                    QuestTradeNeed originRestock = default;
                    bool hasOriginRestock = pfWarn &&
                        !string.IsNullOrEmpty(dockedPort) &&
                        _questJournal != null &&
                        _questJournal.TryGetOriginPortRestockNeed(tracked, out originRestock, dockedPort);
                    bool originBuyCargo = pfWarn &&
                        !hasOriginRestock &&
                        !string.IsNullOrEmpty(dockedPort) &&
                        !isSurfacePad &&
                        hasPf &&
                        !pf.CargoOk &&
                        pf.CargoNeedsBuy;
                    bool missingMinedOreOnly = pfWarn &&
                        !hasOriginRestock &&
                        !originBuyCargo &&
                        hasPf &&
                        !pf.CargoOk &&
                        !pf.CargoNeedsBuy;
                    string restockSuffix = hasOriginRestock
                        ? $" — Restock {originRestock.CommoditySlug} at {originRestock.RoomName} (+ship/leave)"
                        : (originBuyCargo
                            ? $" — Buy {pf.CargoLabel} at Exchange (+ship/leave)"
                            : (missingMinedOreOnly
                                ? $" — Stow/mine {pf.CargoLabel} (+tv/1 recover go | +chart/ground)"
                                : (pfWarn && isSurfacePad
                                    ? $" — Surface pad (no market); return to {hint.PortLabel} to restock"
                                    : string.Empty)));
                    if (hasOriginRestock || originBuyCargo)
                        _orbitalQuestCommand = "+ship/leave";
                    else if (missingMinedOreOnly)
                        _orbitalQuestCommand = "+tv/1 recover go";
                    if (_orbitalQuestText != null)
                        _orbitalQuestText.text = $"[QUEST] Dest: {hint.PortLabel.ToUpperInvariant()} — {hint.QuestTitle}{stepSuffix}{pfTag}{restockSuffix}";
                    if (_orbitalQuestBtnLbl != null)
                        _orbitalQuestBtnLbl.text = (hasOriginRestock || originBuyCargo)
                            ? "STEP ASHORE"
                            : (missingMinedOreOnly ? "RECOVER RIG" : $"PLAN: {hint.PortId.ToUpperInvariant()}");
                    if (pfWarn)
                        SetOrbitalQuestTheme(warnPanel, warnAccent, warnText, warnBtn);
                    else
                        SetOrbitalQuestTheme(goldPanel, goldAccent, goldText, goldBtn);
                }
                _orbitalQuestStrip.SetActive(true);
            }
            else if (hasMiningStatus && !activeQm.MineDone)
            {
                QuestTradeNeed preRestock = default;
                bool hasPreRestock = hasLiveStowage &&
                    !string.IsNullOrEmpty(dockedPort) &&
                    _questJournal != null &&
                    tracked != null &&
                    _questJournal.TryGetOriginPortRestockNeed(tracked, out preRestock, dockedPort);
                if (hasPreRestock)
                {
                    _orbitalQuestCommand = "+ship/leave";
                    _orbitalQuestOpenGround = false;
                    if (_orbitalQuestText != null)
                        _orbitalQuestText.text = $"[QUEST] Surface Mining: {activeQm.TargetOreSlug} — {activeQm.QuestTitle}{stepSuffix} · [CHECK HOLD] — Restock {preRestock.CommoditySlug} at {preRestock.RoomName} (+ship/leave)";
                    if (_orbitalQuestBtnLbl != null)
                        _orbitalQuestBtnLbl.text = "STEP ASHORE";
                    SetOrbitalQuestTheme(warnPanel, warnAccent, warnText, warnBtn);
                }
                else
                {
                    _orbitalQuestCommand = string.Empty;
                    _orbitalQuestOpenGround = true;
                    if (_orbitalQuestText != null)
                        _orbitalQuestText.text = $"[QUEST] Surface Mining: {activeQm.TargetOreSlug} — {activeQm.QuestTitle}{stepSuffix}";
                    if (_orbitalQuestBtnLbl != null)
                        _orbitalQuestBtnLbl.text = $"GROUND [G]: {activeQm.RecommendedFamily.ToUpperInvariant()}";
                    SetOrbitalQuestTheme(goldPanel, goldAccent, goldText, goldBtn);
                }
                _orbitalQuestStrip.SetActive(true);
            }
            else if (hasMiningStatus && TryResolvePostMineReturnPort(activeQm, out string retPortId, out string retPortLabel))
            {
                bool arrivedReturn = !string.IsNullOrEmpty(dockedPort) &&
                    MatchesOrbitalPort(dockedPort, retPortId, retPortLabel) &&
                    (oreHoldReady || (tracked != null && (tracked.CanFinishNow || tracked.ReadyToFinish)));
                _orbitalQuestOpenGround = false;
                if (arrivedReturn)
                {
                    _orbitalQuestCommand = "+ship/leave";
                    if (_orbitalQuestText != null)
                        _orbitalQuestText.text = $"[QUEST ARRIVED] At {retPortLabel.ToUpperInvariant()} — {activeQm.QuestTitle}{stepSuffix}";
                    if (_orbitalQuestBtnLbl != null)
                        _orbitalQuestBtnLbl.text = "LEAVE SHIP";
                    SetOrbitalQuestTheme(greenPanel, greenAccent, greenText, greenBtn);
                }
                else
                {
                    _orbitalQuestCommand = $"+ship/plan {retPortId}";
                    string tag = oreHoldReady ? "[ORE HOLD READY]" : "[QUEST]";
                    if (_orbitalQuestText != null)
                        _orbitalQuestText.text = $"{tag} Return: {retPortLabel.ToUpperInvariant()} — {activeQm.QuestTitle}{stepSuffix}";
                    if (_orbitalQuestBtnLbl != null)
                        _orbitalQuestBtnLbl.text = $"PLAN: {retPortId.ToUpperInvariant()}";
                    if (oreHoldReady)
                        SetOrbitalQuestTheme(greenPanel, greenAccent, greenText, greenBtn);
                    else
                        SetOrbitalQuestTheme(goldPanel, goldAccent, goldText, goldBtn);
                }
                _orbitalQuestStrip.SetActive(true);
            }
            else
            {
                _orbitalQuestCommand = string.Empty;
                _orbitalQuestOpenGround = false;
                _orbitalQuestStrip.SetActive(false);
            }
        }

        private bool TriggerOrbitalQuestAction()
        {
            if (_orbitalQuestOpenGround)
            {
                OnOpenGroundChartRequested?.Invoke();
                return true;
            }
            if (!string.IsNullOrEmpty(_orbitalQuestCommand))
            {
                OnCommandRequested?.Invoke(_orbitalQuestCommand);
                return true;
            }
            return false;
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
            var torpEvadeBtn = CreateBtn(_spaceTorpedoAlertBar.transform, "EVADE", new Color(0.46f, 0.30f, 0.12f), () => OnCommandRequested?.Invoke(TacSimSpaceCombatTactics.BuildSpaceManeuverBurnCommand(0, 5, 0, 10, IsSpaceInDecoupledFreeFlight())));
            _spaceTorpEvadeBtn = torpEvadeBtn;
            SetRect(torpEvadeBtn.GetComponent<RectTransform>(), new Vector2(0.82f, 0f), new Vector2(1f, 1f), new Vector2(2f, 2f), new Vector2(-4f, -2f));
            var torpEvadeLbl = torpEvadeBtn.GetComponentInChildren<Text>();
            if (torpEvadeLbl != null) torpEvadeLbl.fontSize = 8;
            _spaceTorpedoAlertBar.SetActive(false);

            _spaceLockSummaryText = CreateTxt(_spaceFireCard.transform, "NO ACTIVE LOCK — Click 3D contact or press <b>SCAN</b>", 11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.92f, 0.96f, 1.0f));
            _spaceLockSummaryText.supportRichText = true;
            SetRect(_spaceLockSummaryText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -76f), new Vector2(-10f, -54f));

            // 5-Band Aspect Strip + Salvo Selector + Lock/Hail Quick Actions
            var lockCtrlRow = CreatePanel(_spaceFireCard.transform, "SpaceLockControlsRow", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -104f), new Vector2(-8f, -78f), Color.clear);
            _spaceBandDiagramText = CreateTxt(lockCtrlRow.transform, "F L R A T", 10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.74f, 0.88f, 1f));
            _spaceBandDiagramText.supportRichText = true;
            SetRect(_spaceBandDiagramText.rectTransform, new Vector2(0f, 0f), new Vector2(0.38f, 1f), new Vector2(2f, 0f), new Vector2(-2f, 0f));

            var lockBtnsArea = CreatePanel(lockCtrlRow.transform, "LockBtnsArea", new Vector2(0.38f, 0f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, Color.clear);
            var lbHlg = lockBtnsArea.AddComponent<HorizontalLayoutGroup>();
            lbHlg.spacing = 4f; lbHlg.childControlWidth = true; lbHlg.childControlHeight = true; lbHlg.childForceExpandWidth = true;

            _spaceSalvoToggleBtn = CreateBtn(lockBtnsArea.transform, "SALVO x1", new Color(0.48f, 0.28f, 0.14f), CycleSpaceTorpedoSalvo);
            _spaceSalvoToggleLabel = _spaceSalvoToggleBtn.GetComponentInChildren<Text>();
            if (_spaceSalvoToggleLabel != null) _spaceSalvoToggleLabel.fontSize = 9;

            _spaceAimNoseBtn = CreateBtn(lockBtnsArea.transform, "AIM NOSE", new Color(0.18f, 0.42f, 0.56f), () => TriggerSpaceAimNose());
            _spaceAimNoseLabel = _spaceAimNoseBtn.GetComponentInChildren<Text>();
            if (_spaceAimNoseLabel != null) _spaceAimNoseLabel.fontSize = 9;
            _spaceAimNoseBtn.interactable = false;

            _spaceLeadNoseBtn = CreateBtn(lockBtnsArea.transform, "LEAD NOSE", new Color(0.24f, 0.44f, 0.34f), () => TriggerSpaceLeadNose());
            _spaceLeadNoseLabel = _spaceLeadNoseBtn.GetComponentInChildren<Text>();
            if (_spaceLeadNoseLabel != null) _spaceLeadNoseLabel.fontSize = 9;
            _spaceLeadNoseBtn.interactable = false;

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
            var mvHlg = maneuverRow.AddComponent<HorizontalLayoutGroup>();
            mvHlg.spacing = 3f; mvHlg.childControlWidth = true; mvHlg.childControlHeight = true; mvHlg.childForceExpandWidth = true;

            Button AddSpaceManeuverBtn(string label, Color col, Action onClick)
            {
                var b = CreateBtn(maneuverRow.transform, label, col, onClick);
                var lbl = b.GetComponentInChildren<Text>();
                if (lbl != null) lbl.fontSize = 8;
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
            _spaceCombatBurnBtns.Add(AddSpaceManeuverBtn("BURN +5", new Color(0.42f, 0.28f, 0.14f), () => OnCommandRequested?.Invoke(TacSimSpaceCombatTactics.BuildSpaceManeuverBurnCommand(5, 0, 0, 10, IsSpaceInDecoupledFreeFlight()))));
            _spaceCombatBurnBtns.Add(AddSpaceManeuverBtn("BRK -5", new Color(0.42f, 0.24f, 0.16f), () => ClickSpaceBrakeBurnForTests()));
            _spaceManeuverCutThrustBtn = AddSpaceManeuverBtn("CUT 0%", new Color(0.46f, 0.20f, 0.18f), () => ClickSpaceCutThrustForTests());
            _spaceManeuverCutThrustBg = _spaceManeuverCutThrustBtn.GetComponent<Image>();
            _spaceManeuverCutThrustLabel = _spaceManeuverCutThrustBtn.GetComponentInChildren<Text>();
            _spaceCombatBurnBtns.Add(AddSpaceManeuverBtn("EVADE", new Color(0.36f, 0.30f, 0.14f), () => OnCommandRequested?.Invoke(TacSimSpaceCombatTactics.BuildSpaceManeuverBurnCommand(0, 5, 0, 10, IsSpaceInDecoupledFreeFlight()))));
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
            _spaceTowBtn = AddSpaceManeuverBtn("TOW", new Color(0.14f, 0.42f, 0.34f), HandleSpaceTowButtonClick);
            _spaceTowBg = _spaceTowBtn.GetComponent<Image>();
            _spaceTowLabel = _spaceTowBtn.GetComponentInChildren<Text>();
            _spaceRelTowBtn = AddSpaceManeuverBtn("REL TOW", new Color(0.32f, 0.22f, 0.22f), () =>
            {
                if (!ConsumeOrArmSpaceConfirm("space_release_tow", _spaceRelTowBtn, "REL TOW", "CONFIRM REL"))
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
            _spaceVitalsText.supportRichText = true;
            SetRect(_spaceVitalsText.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 2f), new Vector2(-148f, -1f));
            _spaceEmconToggleBtn = CreateBtn(_spaceVitalsBar.transform, "EMCON: STD", new Color(0.16f, 0.28f, 0.42f), () => HandleSpaceEmconToggleClick());
            SetRect(_spaceEmconToggleBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-144f, 2f), new Vector2(-72f, -1f));
            _spaceEmconToggleBg = _spaceEmconToggleBtn.GetComponent<Image>();
            _spaceEmconToggleLabel = _spaceEmconToggleBtn.GetComponentInChildren<Text>();
            if (_spaceEmconToggleLabel != null) _spaceEmconToggleLabel.fontSize = 8;
            _spaceEmconToggleBtn.gameObject.SetActive(false);
            _spacePdcToggleBtn = CreateBtn(_spaceVitalsBar.transform, "PDC AUTO", new Color(0.14f, 0.36f, 0.48f), () => HandleSpacePdcToggleClick());
            SetRect(_spacePdcToggleBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-68f, 2f), new Vector2(-3f, -1f));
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
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            for (int i = 0; i < MaxPooledSpaceMountRows; i++)
            {
                int capturedIdx = i;
                var rowGo = CreatePanel(mountsArea.transform, $"MountRow_{i}", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.08f, 0.15f, 0.22f, 0.90f));
                rowGo.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 25f);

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
                    lbl.fontStyle = FontStyle.Normal;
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
            var pktSubBtn = CreateBtn(_spacePicketAlertBar.transform, "SUBMIT", new Color(0.16f, 0.46f, 0.36f), () =>
            {
                _spacePicketAlertActive = false;
                _spacePicketAlertBar.SetActive(false);
                OnCommandRequested?.Invoke("+helm/submit");
            });
            _spacePicketSubmitBtn = pktSubBtn;
            SetRect(pktSubBtn.GetComponent<RectTransform>(), new Vector2(0.66f, 0f), new Vector2(0.83f, 1f), new Vector2(2f, 2f), new Vector2(-2f, -2f));
            if (pktSubBtn.GetComponentInChildren<Text>() != null) pktSubBtn.GetComponentInChildren<Text>().fontSize = 8;
            var pktRunBtn = CreateBtn(_spacePicketAlertBar.transform, "RUN", new Color(0.58f, 0.20f, 0.16f), () =>
            {
                if (!ConsumeOrArmSpaceConfirm("space_picket_run", _spacePicketRunBtn, "RUN", "CONFIRM"))
                    return;
                _spacePicketAlertActive = false;
                _spacePicketAlertBar.SetActive(false);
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

        public void RefreshSpaceFireCard()
        {
            if (_spaceFireCard == null) return;
            RefreshOrbitalOpsBarInteractivity();
            bool show = _seatedAtHelm &&
                        _space != null &&
                        !_space.IsDockingActive &&
                        (_surface == null || !_surface.IsExcursionActive) &&
                        (_arena == null || !_arena.IsArenaActive) &&
                        (_space.FireMounts.Count > 0 || _space.ActiveLock != null || !string.IsNullOrEmpty(_space.LockedContactId) || _space.TryGetNearestDerelictContact(out _, out _, out _) || _space.ActiveSubsystemCrits.Count > 0 || _space.HasAuthoritativeFireBlock);
            _spaceFireCard.SetActive(show);
            if (!show)
            {
                if (_space != null && !_space.IsDockingActive)
                {
                    bool hiddenHullWrecked = _space.IsHullWrecked;
                    bool hiddenHasBurnDv = !_space.HasDeltaV || _space.DeltaVMps > 0;
                    if (_spaceBeamSlotBtn != null) _spaceBeamSlotBtn.interactable = !hiddenHullWrecked;
                    if (_spaceRailgunSlotBtn != null) _spaceRailgunSlotBtn.interactable = !hiddenHullWrecked;
                    if (_spaceTorpedoSlotBtn != null) _spaceTorpedoSlotBtn.interactable = !hiddenHullWrecked;
                    if (_spaceLaserOffSlotBtn != null) _spaceLaserOffSlotBtn.interactable = !hiddenHullWrecked;
                    if (_spaceLaserDefSlotBtn != null) _spaceLaserDefSlotBtn.interactable = !hiddenHullWrecked;
                    if (_spaceTorpDefBtn != null) _spaceTorpDefBtn.interactable = !hiddenHullWrecked;
                    if (_spaceTorpAutoBtn != null) _spaceTorpAutoBtn.interactable = !hiddenHullWrecked;
                    if (_spaceTorpEvadeBtn != null) _spaceTorpEvadeBtn.interactable = !hiddenHullWrecked && hiddenHasBurnDv;
                    if (_spacePicketSubmitBtn != null) _spacePicketSubmitBtn.interactable = !hiddenHullWrecked;
                    if (_spaceRowTacSubmitPicketBtn != null) _spaceRowTacSubmitPicketBtn.interactable = !hiddenHullWrecked;
                    if (_spacePicketRunBtn != null) _spacePicketRunBtn.interactable = !hiddenHullWrecked && hiddenHasBurnDv;
                    if (_spacePicketStopBtn != null) _spacePicketStopBtn.interactable = !hiddenHullWrecked && _space.ThrottlePermille > 0;
                    if (_spaceManeuverCutThrustBtn != null) _spaceManeuverCutThrustBtn.interactable = !hiddenHullWrecked && _space.ThrottlePermille > 0;
                    if (_spaceDockBtn != null) _spaceDockBtn.interactable = false;
                    if (_spaceDockLabel != null) _spaceDockLabel.text = "DOCK TGT";
                    if (_spaceDockBg != null) _spaceDockBg.color = new Color(0.16f, 0.36f, 0.52f);
                }
                if (_space != null && _space.IsDockingActive)
                {
                    bool dockWrecked = _space.IsHullWrecked;
                    if (_spaceApproachBtn != null) _spaceApproachBtn.interactable = false;
                    if (_spaceMatchBtn != null) _spaceMatchBtn.interactable = false;
                    if (_spaceAlignProBtn != null) _spaceAlignProBtn.interactable = false;
                    if (_spaceFlipRetroBtn != null) _spaceFlipRetroBtn.interactable = false;
                    if (_spaceAimNoseBtn != null) _spaceAimNoseBtn.interactable = false;
                    if (_spaceLeadNoseBtn != null) _spaceLeadNoseBtn.interactable = false;
                    if (_spaceSlewLockBtn != null) _spaceSlewLockBtn.gameObject.SetActive(false);
                    if (_spaceAdvisoryBtn != null)
                    {
                        _boundSpaceAdvisoryCmd = string.Empty;
                        _spaceAdvisoryBtn.interactable = false;
                        _spaceAdvisoryBtn.gameObject.SetActive(false);
                    }
                    ActiveSpaceVectorAlignmentSnapshot = string.Empty;
                    IsSpaceAimNoseAligned = false;
                    IsSpaceLeadNoseAligned = false;
                    // Review B-46: `_spaceFireCard` is hidden during active docking (the visible Docking HUD / Helm Ops button handles ABORT DOCK).
                    // Never mark the hidden card's dock button interactable or leave stale "ABORT DOCK" styling on it.
                    if (_spaceDockBtn != null) _spaceDockBtn.interactable = false;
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
                    for (int ai = 0; ai < _spaceAttitudeBtns.Count; ai++)
                    {
                        if (_spaceAttitudeBtns[ai] != null) _spaceAttitudeBtns[ai].interactable = false;
                    }
                    ActiveSpaceRollPresetSnapshot = string.Empty;
                    for (int bi = 0; bi < _spaceCombatBurnBtns.Count; bi++)
                    {
                        if (_spaceCombatBurnBtns[bi] != null) _spaceCombatBurnBtns[bi].interactable = false;
                    }
                    if (_spaceTorpEvadeBtn != null) _spaceTorpEvadeBtn.interactable = false;
                    if (_spaceCutThrustBtn != null) _spaceCutThrustBtn.interactable = false;
                    if (_spaceManeuverCutThrustBtn != null) _spaceManeuverCutThrustBtn.interactable = false;
                    if (_spacePicketStopBtn != null) _spacePicketStopBtn.interactable = false;
                    if (_spacePicketSubmitBtn != null) _spacePicketSubmitBtn.interactable = false;
                    if (_spaceRowTacSubmitPicketBtn != null) _spaceRowTacSubmitPicketBtn.interactable = false;
                    if (_spacePicketRunBtn != null) _spacePicketRunBtn.interactable = false;
                    if (_spaceRowTacRunPicketBtn != null) _spaceRowTacRunPicketBtn.interactable = false;
                    if (_spaceBeamSlotBtn != null) _spaceBeamSlotBtn.interactable = false;
                    if (_spaceRailgunSlotBtn != null) _spaceRailgunSlotBtn.interactable = false;
                    if (_spaceTorpedoSlotBtn != null) _spaceTorpedoSlotBtn.interactable = false;
                    if (_spaceSalvoToggleBtn != null) _spaceSalvoToggleBtn.interactable = false;
                    if (_spaceAlphaStrikeBtn != null) _spaceAlphaStrikeBtn.interactable = false;
                    if (_spaceAlphaStrikeLabel != null)
                        _spaceAlphaStrikeLabel.text = dockWrecked ? "HULL WRECKED" : "DOCKING";
                    if (_spaceDecoupleBtn != null) _spaceDecoupleBtn.interactable = false;
                    if (_spaceDoctrineBattleBtn != null) _spaceDoctrineBattleBtn.interactable = !dockWrecked;
                    if (_spaceDoctrineSilentBtn != null) _spaceDoctrineSilentBtn.interactable = false;
                    if (string.Equals(ActiveSpaceDoctrinePresetSnapshot, "SILENT", StringComparison.Ordinal))
                        ActiveSpaceDoctrinePresetSnapshot = string.Empty;
                    if (_spaceClearLockBtn != null) _spaceClearLockBtn.interactable = false;
                    if (_spaceNextHostileBtn != null) _spaceNextHostileBtn.interactable = false;
                    if (_spaceLockFoeBtn != null) _spaceLockFoeBtn.interactable = false;
                    if (_spaceLockHulkBtn != null) _spaceLockHulkBtn.interactable = false;
                    if (_spaceTowBtn != null) _spaceTowBtn.interactable = false;
                    var dockMounts = _space.FireMounts;
                    int dockShown = Mathf.Min(dockMounts.Count, _spaceMountRowPool.Count);
                    for (int mi = 0; mi < dockShown; mi++)
                    {
                        var dm = dockMounts[mi];
                        var slot = _spaceMountRowPool[mi];
                        bool isOff =
                            !string.Equals(dm.Family, "point_defence", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(dm.Mode, "defense", StringComparison.OrdinalIgnoreCase);
                        if (slot.Label != null)
                            slot.Label.text = FormatSpaceMountRowSummary(dm, false, suppressAtLockEffect: true, hullWrecked: dockWrecked);
                        if (slot.PrimaryButton != null && (dockWrecked || isOff))
                            slot.PrimaryButton.interactable = false;
                        if (slot.ModeToggleButton != null && dockWrecked)
                            slot.ModeToggleButton.interactable = false;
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
                            _orbitalCollarPrimaryBtn.interactable = false;
                            if (_orbitalCollarPrimaryBtnLbl != null)
                                _orbitalCollarPrimaryBtnLbl.text = "HULL WRECKED";
                        }
                        else if (string.Equals(_orbitalCollarPrimaryCmd, "space:helm_match", StringComparison.Ordinal))
                        {
                            _orbitalCollarPrimaryBtn.interactable = false;
                            if (_orbitalCollarPrimaryBtnLbl != null)
                                _orbitalCollarPrimaryBtnLbl.text = "DOCKING — MATCH";
                        }
                        else if (string.Equals(_orbitalCollarPrimaryCmd, "space:mine_laser", StringComparison.Ordinal))
                        {
                            _orbitalCollarPrimaryBtn.interactable = false;
                            if (_orbitalCollarPrimaryBtnLbl != null)
                                _orbitalCollarPrimaryBtnLbl.text = "DOCKING — LASER";
                        }
                    }
                    if (_orbitalCollarDronesBtn != null)
                        _orbitalCollarDronesBtn.interactable = false;
                    RefreshSpaceLogLockVisual();
                }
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
                bool advNeedsDv = advAct.Valid &&
                    (advAct.Command.StartsWith("+helm/guidance", StringComparison.Ordinal) ||
                     advAct.Command.StartsWith("+helm/approach", StringComparison.Ordinal) ||
                     advAct.Command.StartsWith("+helm/match", StringComparison.Ordinal));
                bool advCutIdle = advAct.Valid &&
                    string.Equals(advAct.Command, "+helm/thrust 0", StringComparison.Ordinal) &&
                    _space.ThrottlePermille <= 0;
                _spaceAdvisoryBtn.interactable = !hullWrecked && advAct.Valid && !(advNeedsDv && (!hasBurnDv || dockingActiveEarly)) && !advCutIdle;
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
            if (_spaceNextHostileBtn != null)
            {
                string curLock = !string.IsNullOrEmpty(_space.LockedContactId)
                    ? _space.LockedContactId
                    : (_space.ActiveLock != null ? _space.ActiveLock.ShipId : string.Empty);
                string nextId = TacSimSpaceCombatTactics.PickNextSpaceHostileId(_space.RadarBlips, curLock, +1);
                _spaceNextHostileBtn.interactable = !hullWrecked && !_space.IsDockingActive && !string.IsNullOrEmpty(nextId);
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
                string guidPart = !string.IsNullOrEmpty(_spaceGuidanceMode)
                    ? $"  ·  <color=#66EEFF><b>GUID: {MushProtocol.EscapeUnityRichText(_spaceGuidanceMode)}</b></color>"
                    : string.Empty;
                string towPart = !string.IsNullOrEmpty(_spaceTowTarget)
                    ? $"  ·  <color=#44EEBB><b>TOW {MushProtocol.EscapeUnityRichText(_spaceTowTarget)}</b></color>"
                    : string.Empty;
                string apPart = !string.IsNullOrEmpty(_spaceAutopilotDest)
                    ? $"  ·  <color=#88EEFF><b>AP: {MushProtocol.EscapeUnityRichText(_spaceAutopilotDest)}</b></color>"
                    : string.Empty;
                string seatPart = !string.IsNullOrEmpty(_spaceBridgeSeat)
                    ? $"  ·  <color=#99DDFF><b>SEAT: {MushProtocol.EscapeUnityRichText(_spaceBridgeSeat)}</b></color>"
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
                        _spaceEmconToggleBtn.interactable = !hullWrecked && hasEmcon;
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
                        _spacePdcToggleBtn.interactable = !hullWrecked && hasPdc;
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
                bool hasCrits = _space.ActiveSubsystemCrits.Count > 0;
                bool showEng = _space.HasHullVitals && (hasCrits || _space.HasPropellantKg || _space.HasDecoysRemaining || _space.ActiveDecoyMs > 0 || _space.HeatPermille >= 400);
                _spaceEngineeringBar.SetActive(showEng);
                if (_spaceMountsAreaRect != null)
                    _spaceMountsAreaRect.offsetMax = new Vector2(-8f, showEng ? -186f : -162f);
                if (showEng)
                {
                    bool canDc = !hullWrecked && !dockingActiveEarly && TacSimSpaceCombatTactics.BridgeSeatHasChannel(_spaceBridgeSeat, "damage_control");
                    bool canCoolSeat = !hullWrecked && !dockingActiveEarly && (TacSimSpaceCombatTactics.BridgeSeatHasChannel(_spaceBridgeSeat, "damage_control") || TacSimSpaceCombatTactics.BridgeSeatHasChannel(_spaceBridgeSeat, "movement"));
                    bool canCoolNow = canCoolSeat && _space.HeatPermille > 0 && (!_space.HasPropellantKg || _space.PropellantKg >= 250);
                    bool canDecoySeat = !hullWrecked && !dockingActiveEarly && (TacSimSpaceCombatTactics.BridgeSeatHasChannel(_spaceBridgeSeat, "fire") || TacSimSpaceCombatTactics.BridgeSeatHasChannel(_spaceBridgeSeat, "sensors"));
                    bool canDecoyNow = canDecoySeat && _space.HasDecoysRemaining && _space.DecoysRemaining > 0;
                    int decoySec = _space.ActiveDecoyMs > 0 ? (_space.ActiveDecoyMs + 999) / 1000 : 0;

                    var engParts = new List<string>();
                    if (hasCrits)
                    {
                        var critNames = new List<string>();
                        for (int ci = 0; ci < _space.ActiveSubsystemCrits.Count; ci++)
                            critNames.Add(FormatSubsystemCritLabel(_space.ActiveSubsystemCrits[ci]));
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
                        _spaceEngineeringText.text = string.Join("  ·  ", engParts);

                    if (hasCrits)
                    {
                        string firstSlug = _space.ActiveSubsystemCrits[0];
                        _boundSpaceCritRepairCmd = $"+helm/repair {firstSlug}";
                        if (_spaceCritRepairBtn != null)
                        {
                            _spaceCritRepairBtn.gameObject.SetActive(true);
                            _spaceCritRepairBtn.interactable = canDc;
                        }
                        if (_spaceCritRepairLabel != null)
                            _spaceCritRepairLabel.text = _space.ActiveSubsystemCrits.Count > 1
                                ? $"FIX {FormatSubsystemCritLabel(firstSlug)} (+{_space.ActiveSubsystemCrits.Count - 1})"
                                : $"FIX {FormatSubsystemCritLabel(firstSlug)}";
                    }
                    else
                    {
                        _boundSpaceCritRepairCmd = string.Empty;
                        if (_spaceCritRepairBtn != null)
                            _spaceCritRepairBtn.gameObject.SetActive(false);
                    }

                    if (_spaceCoolantBtn != null)
                    {
                        _spaceCoolantBtn.gameObject.SetActive(true);
                        _spaceCoolantBtn.interactable = canCoolNow;
                    }
                    if (_spaceCoolantLabel != null)
                        _spaceCoolantLabel.text = _space.HeatPermille >= 750 ? "BLOWDOWN!" : "COOLANT";
                    if (_spaceCoolantBg != null)
                        _spaceCoolantBg.color = canCoolNow && _space.HeatPermille >= 750
                            ? new Color(0.62f, 0.24f, 0.12f, 0.96f)
                            : new Color(0.16f, 0.36f, 0.50f, 0.96f);

                    if (_spaceDecoyBtn != null)
                    {
                        _spaceDecoyBtn.gameObject.SetActive(_space.HasDecoysRemaining || decoySec > 0);
                        _spaceDecoyBtn.interactable = canDecoyNow;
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
                        _spaceCutThrustBtn.interactable = !hullWrecked && !dockingActiveEarly && _space.ThrottlePermille > 0;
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

            string activeLockId = _space.ActiveLock != null && !string.IsNullOrEmpty(_space.ActiveLock.ShipId)
                ? _space.ActiveLock.ShipId
                : _space.LockedContactId;
            bool hasLock = !string.IsNullOrEmpty(activeLockId);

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
            bool seatCanMove = TacSimSpaceCombatTactics.BridgeSeatHasChannel(_spaceBridgeSeat, "movement");
            bool seatCanSensors = TacSimSpaceCombatTactics.BridgeSeatHasChannel(_spaceBridgeSeat, "sensors");
            bool seatCanFire = TacSimSpaceCombatTactics.BridgeSeatHasChannel(_spaceBridgeSeat, "fire");
            bool spaceDocked = _tradeState != null && !string.IsNullOrEmpty(_tradeState.ShipDockedPort) && !_tradeState.HasActiveVoyage;
            if (_spaceManeuverCutThrustLabel != null || _spaceManeuverCutThrustBtn != null)
            {
                int pct = Mathf.RoundToInt(Mathf.Clamp(_space.ThrottlePermille, 0f, 1000f) / 10f);
                if (_spaceManeuverCutThrustLabel != null)
                    _spaceManeuverCutThrustLabel.text = pct >= 5 ? $"CUT {pct}%" : "CUT 0%";
                if (_spaceManeuverCutThrustBtn != null)
                    _spaceManeuverCutThrustBtn.interactable = !hullWrecked && !dockingActiveEarly && !spaceDocked && seatCanMove && _space.ThrottlePermille > 0;
                if (_spacePicketStopBtn != null)
                    _spacePicketStopBtn.interactable = !hullWrecked && !dockingActiveEarly && !spaceDocked && seatCanMove && _space.ThrottlePermille > 0;
                if (_spaceManeuverCutThrustBg != null)
                    _spaceManeuverCutThrustBg.color = (!hullWrecked && pct >= 5) ? new Color(0.68f, 0.20f, 0.18f) : new Color(0.28f, 0.20f, 0.22f);
            }
            bool canAttitude = !hullWrecked && !dockingActiveEarly && !spaceDocked && seatCanMove;
            for (int ai = 0; ai < _spaceAttitudeBtns.Count; ai++)
            {
                if (_spaceAttitudeBtns[ai] != null) _spaceAttitudeBtns[ai].interactable = canAttitude;
            }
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
            if (_spaceDecoupleBtn != null) _spaceDecoupleBtn.interactable = !hullWrecked && !dockingActiveEarly && !spaceDocked && seatCanMove;
            if (_spaceDoctrineBattleBtn != null) _spaceDoctrineBattleBtn.interactable = !hullWrecked && seatCanSensors && seatCanFire;
            if (_spaceDoctrineSilentBtn != null) _spaceDoctrineSilentBtn.interactable = !hullWrecked && !dockingActiveEarly && seatCanSensors && seatCanMove;
            int vecAngle = _space.HasProgradeVector && _space.ShipSpeedMps > 0.5f
                ? TacSimSpaceCombatTactics.ComputeProgradeAngleDeg(_space.ShipYawDeg, _space.ShipPitchDeg, _space.ProgradeBearingDeg, _space.ProgradePitchDeg)
                : -1;
            bool proAligned = vecAngle >= 0 && vecAngle <= 15;
            bool retroAligned = vecAngle >= 165;
            ActiveSpaceVectorAlignmentSnapshot = (hullWrecked || dockingActiveEarly)
                ? string.Empty
                : (proAligned ? "PRO" : (retroAligned ? "RETRO" : string.Empty));
            bool canAlignVector = !hullWrecked && !dockingActiveEarly && !spaceDocked && seatCanMove && _space.HasProgradeVector && _space.ShipSpeedMps >= 5f;
            if (_spaceAlignProBtn != null) _spaceAlignProBtn.interactable = canAlignVector;
            if (_spaceFlipRetroBtn != null) _spaceFlipRetroBtn.interactable = canAlignVector;
            if (_spaceAlignProBg != null)
                _spaceAlignProBg.color = (canAlignVector && proAligned) ? new Color(0.14f, 0.58f, 0.44f) : new Color(0.16f, 0.38f, 0.44f);
            if (_spaceFlipRetroBg != null)
                _spaceFlipRetroBg.color = (canAlignVector && retroAligned) ? new Color(0.62f, 0.44f, 0.14f) : new Color(0.24f, 0.34f, 0.48f);
            for (int bi = 0; bi < _spaceCombatBurnBtns.Count; bi++)
            {
                if (_spaceCombatBurnBtns[bi] != null)
                    _spaceCombatBurnBtns[bi].interactable = !hullWrecked && hasBurnDv && !dockingActiveEarly && !spaceDocked && seatCanMove;
            }
            if (_spacePicketSubmitBtn != null)
                _spacePicketSubmitBtn.interactable = !hullWrecked && !dockingActiveEarly && seatCanMove;
            if (_spaceRowTacSubmitPicketBtn != null)
                _spaceRowTacSubmitPicketBtn.interactable = !hullWrecked && !dockingActiveEarly && seatCanMove;
            if (_spacePicketRunBtn != null)
                _spacePicketRunBtn.interactable = !hullWrecked && hasBurnDv && !dockingActiveEarly && seatCanMove;
            if (_spaceRowTacRunPicketBtn != null)
                _spaceRowTacRunPicketBtn.interactable = !hullWrecked && hasBurnDv && !dockingActiveEarly && seatCanMove;
            RefreshSpaceBridgeSeatButtons();
            if (_orbitalCollarPrimaryBtn != null && _orbitalCollarBar != null && _orbitalCollarBar.activeSelf)
            {
                if (string.Equals(_orbitalCollarPrimaryCmd, "space:helm_match", StringComparison.Ordinal))
                {
                    _orbitalCollarPrimaryBtn.interactable = !hullWrecked && hasBurnDv && !dockingActiveEarly;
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
                    _orbitalCollarPrimaryBtn.interactable = !hullWrecked && !dockingActiveEarly && !holdFullEarly;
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
            if (_orbitalCollarDronesBtn != null && _orbitalCollarDronesBtn.gameObject.activeSelf)
            {
                bool holdFullDrones = _tradeState != null && _tradeState.HoldMassLimitTonnes > 0 && _tradeState.HoldMassTonnes >= _tradeState.HoldMassLimitTonnes;
                _orbitalCollarDronesBtn.interactable = !hullWrecked && !dockingActiveEarly && !holdFullDrones && !IsActiveRockDepleted && !IsOrbitalDroneBayFull && !IsOrbitalDroneStandoffBlocked;
            }
            if (_orbitalCollarFullDronesBtn != null && _orbitalCollarFullDronesBtn.gameObject.activeSelf)
            {
                bool holdFullDrones = _tradeState != null && _tradeState.HoldMassLimitTonnes > 0 && _tradeState.HoldMassTonnes >= _tradeState.HoldMassLimitTonnes;
                _orbitalCollarFullDronesBtn.interactable = !hullWrecked && !dockingActiveEarly && !holdFullDrones && !IsActiveRockDepleted && !IsOrbitalDroneBayFull && !IsOrbitalDroneStandoffBlocked;
            }
            if (_orbitalCollarTargetBestBtn != null && _orbitalCollarTargetBestBtn.gameObject.activeSelf)
                _orbitalCollarTargetBestBtn.interactable = !hullWrecked && !dockingActiveEarly;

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
            if (_spaceBeamSlotBtn != null)
                _spaceBeamSlotBtn.interactable = !hullWrecked && !dockingActiveEarly && seatCanFire && !beamReadiness.IsBlocked && !lockIsNonThreatForAlpha;
            if (_spaceBeamSlotLabel != null)
            {
                _spaceBeamSlotLabel.text = beamReadiness.TotalLasers > 0 && !string.IsNullOrEmpty(beamReadiness.BadgeLabel)
                    ? $"[3] BEAM ({beamReadiness.BadgeLabel})"
                    : "[3] FIRE BEAM";
            }
            var laserPosture = TacSimSpaceCombatTactics.SummarizeLaserPosture(mounts);
            bool hasLasersOrNoMounts = !hullWrecked && seatCanFire && (mounts.Count == 0 || laserPosture.TotalLasers > 0);
            bool allOff = laserPosture.TotalLasers > 0 && laserPosture.DefenseCount == 0;
            bool allDef = laserPosture.TotalLasers > 0 && laserPosture.OffenseCount == 0;
            ActiveSpaceLaserPostureSnapshot = laserPosture.TotalLasers == 0
                ? string.Empty
                : (allOff ? "OFF" : (allDef ? "DEF" : "SPLIT"));
            if (_spaceLaserOffSlotBtn != null) _spaceLaserOffSlotBtn.interactable = hasLasersOrNoMounts;
            if (_spaceLaserDefSlotBtn != null) _spaceLaserDefSlotBtn.interactable = hasLasersOrNoMounts;
            if (_spaceTorpDefBtn != null) _spaceTorpDefBtn.interactable = hasLasersOrNoMounts;
            if (_spaceTorpDefBg != null)
                _spaceTorpDefBg.color = (!hullWrecked && allDef) ? new Color(0.14f, 0.56f, 0.44f) : new Color(0.16f, 0.44f, 0.58f);
            if (_spaceTorpEvadeBtn != null) _spaceTorpEvadeBtn.interactable = !hullWrecked && hasBurnDv && !dockingActiveEarly && seatCanMove;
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
            if (_spacePdcAutoSlotBtn != null) _spacePdcAutoSlotBtn.interactable = !hullWrecked && seatCanFire;
            if (_spaceTorpAutoBtn != null) _spaceTorpAutoBtn.interactable = !hullWrecked && seatCanFire;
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
            if (_spaceRailgunSlotBtn != null)
                _spaceRailgunSlotBtn.interactable = !hullWrecked && !dockingActiveEarly && seatCanFire && !spinalInv.IsBlocked && !lockIsNonThreatForAlpha;
            if (_spaceTorpedoSlotBtn != null)
                _spaceTorpedoSlotBtn.interactable = !hullWrecked && !dockingActiveEarly && seatCanFire && !torpInv.IsBlocked && !lockIsNonThreatForAlpha;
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
                _spaceSalvoToggleBtn.interactable = !hullWrecked && !dockingActiveEarly && seatCanFire && !torpInv.IsDry && (!torpInv.HasMagazineCount || torpInv.TotalRounds > 1);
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
            bool hasAim = !hullWrecked && !dockingActiveEarly && !spaceDocked && seatCanMove && _space.TryGetLockedContactBearingPitchDeg(out aimBrg, out aimPit);
            bool aimAligned = hasAim && TacSimSpaceCombatTactics.ComputeProgradeAngleDeg(_space.ShipYawDeg, _space.ShipPitchDeg, aimBrg, aimPit) <= 5;
            IsSpaceAimNoseAligned = aimAligned;
            if (_spaceAimNoseBtn != null)
            {
                _spaceAimNoseBtn.interactable = hasAim;
                var aimImg = _spaceAimNoseBtn.GetComponent<Image>();
                if (aimImg != null)
                    aimImg.color = aimAligned ? new Color(0.14f, 0.56f, 0.38f) : new Color(0.18f, 0.42f, 0.56f);
            }
            if (_spaceAimNoseLabel != null)
                _spaceAimNoseLabel.text = hasAim ? $"AIM {aimBrg:000}° {(aimPit >= 0 ? "+" : "")}{aimPit}°" : "AIM NOSE";
            int leadBrg = 0;
            int leadPit = 0;
            float leadFlightSec = 0f;
            bool hasLead = !hullWrecked && !dockingActiveEarly && !spaceDocked && seatCanMove && !lockIsNonThreatForAlpha && _space.TryGetLockedBallisticLeadDeg(out leadBrg, out leadPit, out leadFlightSec);
            bool leadAligned = hasLead && TacSimSpaceCombatTactics.ComputeProgradeAngleDeg(_space.ShipYawDeg, _space.ShipPitchDeg, leadBrg, leadPit) <= 5;
            IsSpaceLeadNoseAligned = leadAligned;
            if (_spaceLeadNoseBtn != null)
            {
                _spaceLeadNoseBtn.interactable = hasLead;
                var leadImg = _spaceLeadNoseBtn.GetComponent<Image>();
                if (leadImg != null)
                    leadImg.color = leadAligned ? new Color(0.14f, 0.58f, 0.36f) : new Color(0.24f, 0.44f, 0.34f);
            }
            if (_spaceLeadNoseLabel != null)
                _spaceLeadNoseLabel.text = hasLead
                    ? $"LEAD {leadBrg:000}° {(leadPit >= 0 ? "+" : "")}{leadPit}° ({leadFlightSec:0.0}s)"
                    : "LEAD NOSE";
            var alphaSummary = TacSimSpaceCombatTactics.EvaluateSpaceAlphaStrike(mounts, activeLockId, _spaceTorpedoSalvoCount);
            if (_spaceAlphaStrikeBtn != null)
                _spaceAlphaStrikeBtn.interactable = !hullWrecked && !dockingActiveEarly && seatCanFire && hasLock && !lockIsNonThreatForAlpha && alphaSummary.ReadyOffensiveCount > 0;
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
            if (_spaceHailLockBtn != null)
                _spaceHailLockBtn.interactable = !hullWrecked && hasLock;
            if (_spaceClearLockBtn != null)
                _spaceClearLockBtn.interactable = !hullWrecked && !dockingActiveEarly && seatCanSensors && hasLock;
            if (_spaceNextHostileBtn != null)
            {
                string nextFoeId = TacSimSpaceCombatTactics.PickNextSpaceHostileId(_space.RadarBlips, activeLockId, +1);
                bool hasNextFoe = !hullWrecked && !dockingActiveEarly && seatCanSensors && !string.IsNullOrEmpty(nextFoeId)
                                  && !string.Equals(nextFoeId, activeLockId, StringComparison.OrdinalIgnoreCase);
                _spaceNextHostileBtn.interactable = hasNextFoe;
                if (_spaceNextHostileLabel != null)
                {
                    string shortNext = hasNextFoe && nextFoeId.Length > 8 ? nextFoeId.Substring(0, 8) : nextFoeId;
                    _spaceNextHostileLabel.text = hasNextFoe ? $"NEXT {shortNext.ToUpperInvariant()}" : "NEXT FOE";
                }
            }
            bool hasAnyHostileContact = _space.TryGetNearestHostileContactId(out string nearestHostileId);
            bool hasAnyDerelictContact = _space.TryGetNearestDerelictContact(out string nearestDerelictId, out _, out _);
            bool hasManeuverTarget = hasLock || hasAnyDerelictContact;
            bool nearestFoeLocked = hasAnyHostileContact && !string.IsNullOrEmpty(activeLockId) &&
                string.Equals(nearestHostileId, activeLockId, StringComparison.OrdinalIgnoreCase);
            bool nearestHulkLocked = hasAnyDerelictContact && !string.IsNullOrEmpty(activeLockId) &&
                string.Equals(nearestDerelictId, activeLockId, StringComparison.OrdinalIgnoreCase);
            IsSpaceNearestFoeLockedSnapshot = nearestFoeLocked;
            IsSpaceNearestHulkLockedSnapshot = nearestHulkLocked;
            bool dockingActive = dockingActiveEarly;
            if (_spaceLockFoeBtn != null) _spaceLockFoeBtn.interactable = !hullWrecked && !dockingActive && seatCanSensors && hasAnyHostileContact && !nearestFoeLocked;
            if (_spaceLockFoeBg != null)
                _spaceLockFoeBg.color = (!hullWrecked && nearestFoeLocked) ? new Color(0.14f, 0.56f, 0.42f) : new Color(0.54f, 0.18f, 0.20f);
            if (_spaceLockHulkBtn != null) _spaceLockHulkBtn.interactable = !hullWrecked && !dockingActive && seatCanSensors && hasAnyDerelictContact && !nearestHulkLocked;
            if (_spaceLockHulkBg != null)
                _spaceLockHulkBg.color = (!hullWrecked && nearestHulkLocked) ? new Color(0.14f, 0.58f, 0.44f) : new Color(0.14f, 0.42f, 0.36f);
            if (_spaceApproachBtn != null) _spaceApproachBtn.interactable = !hullWrecked && !spaceDocked && seatCanMove && hasManeuverTarget && hasBurnDv && !dockingActive;
            bool hasClusterPocketMatch = IsClusterAsteroidPocketId(_space.SelectedRockId);
            if (_spaceMatchBtn != null) _spaceMatchBtn.interactable = !hullWrecked && !spaceDocked && seatCanMove && hasClusterPocketMatch && hasBurnDv && !dockingActive;
            if (_spaceDockBtn != null) _spaceDockBtn.interactable = dockingActive || (!hullWrecked && !spaceDocked && seatCanMove && hasManeuverTarget && hasBurnDv);
            if (_spaceDockLabel != null) _spaceDockLabel.text = dockingActive ? "ABORT DOCK" : "DOCK TGT";
            if (_spaceDockBg != null) _spaceDockBg.color = dockingActive ? new Color(0.68f, 0.20f, 0.18f) : new Color(0.16f, 0.36f, 0.52f);
            bool hasTowTarget = TryResolveSpaceTowTargetId(out _);
            if (_spaceTowBtn != null) _spaceTowBtn.interactable = !hullWrecked && !dockingActive && !spaceDocked && seatCanMove && hasTowTarget && string.IsNullOrEmpty(_spaceTowTarget);
            if (_spaceRelTowBtn != null) _spaceRelTowBtn.interactable = !hullWrecked && seatCanMove && !string.IsNullOrEmpty(_spaceTowTarget);
            if (_spaceScanSlotBtn != null) _spaceScanSlotBtn.interactable = !hullWrecked && seatCanSensors;
            if (_spaceEmconToggleBtn != null) _spaceEmconToggleBtn.interactable = !hullWrecked && seatCanSensors;
            if (_spacePdcToggleBtn != null) _spacePdcToggleBtn.interactable = !hullWrecked && seatCanFire;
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
                bool fireBlocked =
                    hullWrecked ||
                    m.State == "down" ||
                    m.State == "empty" ||
                    m.Rounds == 0 ||
                    (isOffensiveFire && (dockingActive || lockIsNonThreatForAlpha || m.State == "cycling" || m.State == "too_hot" || m.State == "past_reach"));
                if (slot.PrimaryButton != null)
                    slot.PrimaryButton.interactable = !fireBlocked;
                if (slot.ModeToggleButton != null)
                {
                    bool showToggle = !string.IsNullOrEmpty(slot.BoundModeCmd);
                    slot.ModeToggleButton.gameObject.SetActive(showToggle);
                    slot.ModeToggleButton.interactable = !hullWrecked && showToggle && m.State != "down";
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

        // ---- SLICE 3: PLANETARY SURFACE ROVER & QUARRY HUD ----

        private void BuildSlice3SurfaceHud(Transform parent)
        {
            _surfaceHudRoot = CreatePanel(parent, "SurfaceMiningHud", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.clear);

            var card = CreatePanel(_surfaceHudRoot.transform, "QuarryCard", new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-470f, -408f), new Vector2(-16f, -74f), new Color(0.04f, 0.08f, 0.12f, 0.92f));
            _surfaceHeaderText = CreateTxt(card.transform, "OCCATOR RIM — SURFACE PROSPECTOR RIG 1", 15, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.84f, 0.42f));
            SetRect(_surfaceHeaderText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -32f), new Vector2(-12f, -6f));

            _surfaceGaugesText = CreateTxt(card.transform, "HOPPER: 0 / 6 t  |  BATTERY: 100%  |  HOLD ROOM: 86 t", 13, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.55f, 0.95f, 0.78f));
            SetRect(_surfaceGaugesText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -56f), new Vector2(-12f, -34f));

            _surfaceRigRow = CreatePanel(card.transform, "MultiRigSwitcherRow", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -84f), new Vector2(-10f, -58f), Color.clear);
            var rHlg = _surfaceRigRow.AddComponent<HorizontalLayoutGroup>();
            rHlg.spacing = 5f; rHlg.childControlWidth = true; rHlg.childControlHeight = true; rHlg.childForceExpandWidth = true;
            _surfaceRigBtnImages.Clear();
            _surfaceRigBtnLabels.Clear();
            _surfaceRigBtnSlots.Clear();
            for (int i = 0; i < 4; i++)
            {
                int btnIdx = i;
                var rb = CreateBtn(_surfaceRigRow.transform, $"RIG {i + 1}", new Color(0.14f, 0.24f, 0.34f), () =>
                {
                    if (btnIdx < _surfaceRigBtnSlots.Count && _surfaceRigBtnSlots[btnIdx] > 0)
                        _surface?.SelectRigSlot(_surfaceRigBtnSlots[btnIdx]);
                });
                _surfaceRigBtnImages.Add(rb.GetComponent<Image>());
                _surfaceRigBtnLabels.Add(rb.GetComponentInChildren<Text>());
                _surfaceRigBtnSlots.Add(i + 1);
                rb.gameObject.SetActive(false);
            }
            _surfaceRigRow.SetActive(false);

            var famRow = CreatePanel(card.transform, "OreFamilyRow", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -116f), new Vector2(-10f, -88f), Color.clear);
            var fHlg = famRow.AddComponent<HorizontalLayoutGroup>();
            fHlg.spacing = 6f; fHlg.childControlWidth = true; fHlg.childControlHeight = true; fHlg.childForceExpandWidth = true;

            for (int i = 0; i < SurfaceFamilyNames.Length; i++)
            {
                int idx = i;
                string fam = SurfaceFamilyNames[i];
                var b = CreateBtn(famRow.transform, fam.ToUpperInvariant(), new Color(0.14f, 0.28f, 0.38f), () =>
                {
                    _surface?.SetOreFamilyFilter(fam);
                    HighlightPillGroup(_familyBtnImages, idx, new Color(0.22f, 0.65f, 0.85f));
                    OnCommandRequested?.Invoke($"surface:family:{fam}");
                });
                _familyBtnImages.Add(b.GetComponent<Image>());
                _familyBtnLabels.Add(b.GetComponentInChildren<Text>());
            }
            HighlightPillGroup(_familyBtnImages, 0, new Color(0.22f, 0.65f, 0.85f));

            // Wave D (P4): 4-Stage Tactile Surface Prospecting Pipeline Strip (SCAN -> SOUND -> DRILL -> RECOVER)
            var pipeRow = CreatePanel(card.transform, "SurfacePipelineStrip", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -148f), new Vector2(-10f, -120f), Color.clear);
            var pHlg = pipeRow.AddComponent<HorizontalLayoutGroup>();
            pHlg.spacing = 4f; pHlg.childControlWidth = true; pHlg.childControlHeight = true; pHlg.childForceExpandWidth = true;
            _surfPipeBtnImages.Clear();
            _surfPipeBtnLabels.Clear();
            var pipeSpecs = new (string label, string cmd)[]
            {
                ("1. SCAN", "surface:scan"),
                ("2. SOUND", "surface:sound"),
                ("3. DRILL", "surface:mine"),
                ("4. RECOVER", "surface:recover")
            };
            for (int i = 0; i < pipeSpecs.Length; i++)
            {
                string pCmd = pipeSpecs[i].cmd;
                var pb = CreateBtn(pipeRow.transform, pipeSpecs[i].label, new Color(0.10f, 0.18f, 0.26f), () => OnCommandRequested?.Invoke(pCmd));
                var pLbl = pb.GetComponentInChildren<Text>();
                if (pLbl != null) pLbl.fontSize = 10;
                _surfPipeBtnImages.Add(pb.GetComponent<Image>());
                _surfPipeBtnLabels.Add(pLbl);
            }

            // Wave LV: 1-Click Drive to Nearest Rich/Quest Ore Pocket CTA inside QuarryCard
            _surfDriveNearestBtn = CreateBtn(card.transform, "DRIVE NEAREST POCKET", new Color(0.14f, 0.44f, 0.56f), () =>
            {
                _surface?.DriveToBestOreBeacon();
            });
            _surfDriveNearestBtn.name = "SurfaceDriveNearestBtn";
            _surfDriveNearestBtnLbl = _surfDriveNearestBtn.GetComponentInChildren<Text>();
            if (_surfDriveNearestBtnLbl != null) _surfDriveNearestBtnLbl.fontSize = 11;
            SetRect(_surfDriveNearestBtn.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -176f), new Vector2(-10f, -152f));
            _surfDriveNearestBtn.gameObject.SetActive(false);

            // Wave MU: Automated Surface Fill-Plan Builder & Active Drill Run Stop Row inside QuarryCard
            _surfAutoOpsRow = CreatePanel(card.transform, "SurfaceAutoOpsRow", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -204f), new Vector2(-10f, -180f), Color.clear);
            var aoHlg = _surfAutoOpsRow.AddComponent<HorizontalLayoutGroup>();
            aoHlg.spacing = 5f; aoHlg.childControlWidth = true; aoHlg.childControlHeight = true; aoHlg.childForceExpandWidth = true;

            _surfAutoPlanBtn = CreateBtn(_surfAutoOpsRow.transform, "AUTO-FILL PLAN", new Color(0.14f, 0.50f, 0.36f), () =>
            {
                if (_surfAutoPlanBtn != null && _surfAutoPlanBtn.interactable && !string.IsNullOrEmpty(_surfAutoPlanCmd))
                    OnCommandRequested?.Invoke(_surfAutoPlanCmd);
            });
            _surfAutoPlanBtn.name = "SurfaceAutoPlanBtn";
            _surfAutoPlanBtnImg = _surfAutoPlanBtn.GetComponent<Image>();
            _surfAutoPlanBtnLbl = _surfAutoPlanBtn.GetComponentInChildren<Text>();
            if (_surfAutoPlanBtnLbl != null) _surfAutoPlanBtnLbl.fontSize = 10;
            _surfAutoPlanBtn.gameObject.SetActive(false);

            _surfStopRunBtn = CreateBtn(_surfAutoOpsRow.transform, "STOP RUN", new Color(0.58f, 0.18f, 0.18f), () =>
            {
                if (_surfStopRunBtn != null && _surfStopRunBtn.interactable)
                    OnCommandRequested?.Invoke("surface:mine_stop");
            });
            _surfStopRunBtn.name = "SurfaceStopRunBtn";
            _surfStopRunBtnImg = _surfStopRunBtn.GetComponent<Image>();
            _surfStopRunBtnLbl = _surfStopRunBtn.GetComponentInChildren<Text>();
            if (_surfStopRunBtnLbl != null) _surfStopRunBtnLbl.fontSize = 10;
            _surfStopRunBtn.gameObject.SetActive(false);

            _surfLaunchBtn = CreateBtn(_surfAutoOpsRow.transform, "LAUNCH RIG", new Color(0.16f, 0.56f, 0.36f), () =>
            {
                if (_surfLaunchBtn != null && _surfLaunchBtn.interactable)
                    OnCommandRequested?.Invoke("surface:launch");
            });
            _surfLaunchBtn.name = "SurfaceLaunchRigBtn";
            _surfLaunchBtnLbl = _surfLaunchBtn.GetComponentInChildren<Text>();
            if (_surfLaunchBtnLbl != null) _surfLaunchBtnLbl.fontSize = 10;
            _surfLaunchBtn.gameObject.SetActive(false);

            _surfDumpBtn = CreateBtn(_surfAutoOpsRow.transform, "DUMP SPOIL", new Color(0.52f, 0.28f, 0.14f), HandleSurfaceDumpClick);
            _surfDumpBtn.name = "SurfaceDumpSpoilBtn";
            _surfDumpBtnImg = _surfDumpBtn.GetComponent<Image>();
            _surfDumpBtnLbl = _surfDumpBtn.GetComponentInChildren<Text>();
            if (_surfDumpBtnLbl != null) _surfDumpBtnLbl.fontSize = 10;
            _surfDumpBtn.gameObject.SetActive(false);

            _surfFleetTriageBtn = CreateBtn(_surfAutoOpsRow.transform, "FLEET TRIAGE", new Color(0.60f, 0.26f, 0.14f), () =>
            {
                TriggerSurfaceFleetTriageForTests();
            });
            _surfFleetTriageBtn.name = "SurfaceFleetTriageBtn";
            _surfFleetTriageBtnImg = _surfFleetTriageBtn.GetComponent<Image>();
            _surfFleetTriageBtnLbl = _surfFleetTriageBtn.GetComponentInChildren<Text>();
            if (_surfFleetTriageBtnLbl != null) _surfFleetTriageBtnLbl.fontSize = 10;
            _surfFleetTriageBtn.gameObject.SetActive(false);

            _surfReadingFilterBtn = CreateBtn(_surfAutoOpsRow.transform, "POCKETS: ALL", new Color(0.16f, 0.34f, 0.46f), () =>
            {
                CycleSurfaceReadingFilterForTests();
            });
            _surfReadingFilterBtn.name = "SurfaceReadingFilterBtn";
            _surfReadingFilterBtnImg = _surfReadingFilterBtn.GetComponent<Image>();
            _surfReadingFilterBtnLbl = _surfReadingFilterBtn.GetComponentInChildren<Text>();
            if (_surfReadingFilterBtnLbl != null) _surfReadingFilterBtnLbl.fontSize = 10;
            _surfReadingFilterBtn.gameObject.SetActive(false);

            _surfAutoOpsRow.SetActive(false);

            // Wave OB: Stealth Sounding, Plan Inspection, Autonomy Posture & Surface Field Recovery Strip
            var fieldDepthRow = CreatePanel(card.transform, "SurfaceFieldDepthRow", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -230f), new Vector2(-10f, -208f), Color.clear);
            var fdHlg = fieldDepthRow.AddComponent<HorizontalLayoutGroup>();
            fdHlg.spacing = 4f; fdHlg.childControlWidth = true; fdHlg.childControlHeight = true; fdHlg.childForceExpandWidth = true;
            _surfQuietSoundBtn = CreateBtn(fieldDepthRow.transform, "QUIET SND", new Color(0.24f, 0.32f, 0.44f), () => OnCommandRequested?.Invoke("surface:sound_quiet"));
            if (_surfQuietSoundBtn.GetComponentInChildren<Text>() != null) _surfQuietSoundBtn.GetComponentInChildren<Text>().fontSize = 9;
            var planShowBtn = CreateBtn(fieldDepthRow.transform, "PLAN", new Color(0.18f, 0.34f, 0.42f), () => OnCommandRequested?.Invoke("surface:plan_show"));
            if (planShowBtn.GetComponentInChildren<Text>() != null) planShowBtn.GetComponentInChildren<Text>().fontSize = 9;
            _surfPostureBtn = CreateBtn(fieldDepthRow.transform, "POST: RETURN", new Color(0.22f, 0.30f, 0.46f), () => TriggerSurfacePostureCycleForTests());
            _surfPostureBtnLbl = _surfPostureBtn.GetComponentInChildren<Text>();
            if (_surfPostureBtnLbl != null) _surfPostureBtnLbl.fontSize = 9;
            var towBtn = CreateBtn(fieldDepthRow.transform, "TOW", new Color(0.32f, 0.34f, 0.18f), () => OnCommandRequested?.Invoke("surface:tow"));
            if (towBtn.GetComponentInChildren<Text>() != null) towBtn.GetComponentInChildren<Text>().fontSize = 9;
            var loadBtn = CreateBtn(fieldDepthRow.transform, "LOAD", new Color(0.16f, 0.44f, 0.36f), () => OnCommandRequested?.Invoke("surface:load"));
            if (loadBtn.GetComponentInChildren<Text>() != null) loadBtn.GetComponentInChildren<Text>().fontSize = 9;
            var pickupBtn = CreateBtn(fieldDepthRow.transform, "PICKUP", new Color(0.22f, 0.38f, 0.46f), () => OnCommandRequested?.Invoke("surface:pickup"));
            if (pickupBtn.GetComponentInChildren<Text>() != null) pickupBtn.GetComponentInChildren<Text>().fontSize = 9;
            _surfScrapBtn = CreateBtn(fieldDepthRow.transform, "SCRAP", new Color(0.50f, 0.22f, 0.16f), () =>
            {
                if (!_surfScrapArmed)
                {
                    _surfScrapArmed = true;
                    if (_surfScrapBtnLbl != null) _surfScrapBtnLbl.text = "CONFIRM";
                    return;
                }
                _surfScrapArmed = false;
                if (_surfScrapBtnLbl != null) _surfScrapBtnLbl.text = "SCRAP";
                OnCommandRequested?.Invoke("surface:scrap");
            });
            _surfScrapBtnLbl = _surfScrapBtn.GetComponentInChildren<Text>();
            if (_surfScrapBtnLbl != null) _surfScrapBtnLbl.fontSize = 9;

            _surfaceReadingsText = CreateTxt(card.transform, "WASD or Left-Click terrain to drive Rig 1.\n1) Click SCAN 9 FIELDS  2) Drive near beacon & SOUND  3) CORE / DRILL!", 12, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.84f, 0.92f, 0.98f));
            _surfaceReadingsText.supportRichText = true;
            SetRect(_surfaceReadingsText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(12f, 10f), new Vector2(-12f, -154f));

            var actionBar = CreatePanel(_surfaceHudRoot.transform, "SurfaceRoverActions", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(452f, 16f), new Vector2(-16f, 66f), new Color(0.05f, 0.09f, 0.13f, 0.94f));
            var aHlg = actionBar.AddComponent<HorizontalLayoutGroup>();
            aHlg.spacing = 5f; aHlg.padding = new RectOffset(8, 8, 6, 6);
            aHlg.childControlWidth = true; aHlg.childControlHeight = true; aHlg.childForceExpandWidth = true;

            CreateStancePill(actionBar.transform, "Surface Rig", new Color(0.10f, 0.50f, 0.36f, 0.96f), new Color(0.92f, 1f, 0.96f));
            _surfScanBtnBg = RegisterOverlayActionSlot(actionBar.transform, _surfaceSlotActions, _surfaceSlotLabels, 1, "SCAN 9 FIELDS", new Color(0.14f, 0.44f, 0.54f), () => OnCommandRequested?.Invoke("surface:scan")).GetComponent<Image>();
            _surfSoundBtnBg = RegisterOverlayActionSlot(actionBar.transform, _surfaceSlotActions, _surfaceSlotLabels, 2, "SOUND POCKETS", new Color(0.52f, 0.36f, 0.12f), () => OnCommandRequested?.Invoke("surface:sound")).GetComponent<Image>();
            _surfMineBtn = RegisterOverlayActionSlot(actionBar.transform, _surfaceSlotActions, _surfaceSlotLabels, 3, "CORE / DRILL", new Color(0.14f, 0.52f, 0.34f), () => OnCommandRequested?.Invoke("surface:mine"));
            _surfMineBtnBg = _surfMineBtn.GetComponent<Image>();
            RegisterOverlayActionSlot(actionBar.transform, _surfaceSlotActions, _surfaceSlotLabels, 4, "STAKE CLAIM", new Color(0.32f, 0.42f, 0.18f), () => OnCommandRequested?.Invoke("surface:claim_stake"));
            _surfUnloadBtnBg = RegisterOverlayActionSlot(actionBar.transform, _surfaceSlotActions, _surfaceSlotLabels, 5, "UNLOAD HOPPER", new Color(0.22f, 0.40f, 0.48f), () => OnCommandRequested?.Invoke("surface:unload")).GetComponent<Image>();
            _surfRecoverBtnBg = RegisterOverlayActionSlot(actionBar.transform, _surfaceSlotActions, _surfaceSlotLabels, 6, "RECOVER RAMP", new Color(0.28f, 0.28f, 0.44f), () => OnCommandRequested?.Invoke("surface:recover")).GetComponent<Image>();
            _surfReturnPortBtn = CreateBtn(actionBar.transform, "RETURN: CERES", new Color(0.18f, 0.54f, 0.32f), () =>
            {
                if (!string.IsNullOrEmpty(_surfReturnPortId))
                    OnCommandRequested?.Invoke($"+ship/plan {_surfReturnPortId}");
            });
            AttachSlotKeycapBadge(_surfReturnPortBtn, 7, new Color(0.42f, 0.98f, 0.70f, 0.98f));
            _surfReturnPortBtnLbl = _surfReturnPortBtn.GetComponentInChildren<Text>();
            _surfReturnPortBtn.gameObject.SetActive(false);
            RegisterOverlayActionSlot(actionBar.transform, _surfaceSlotActions, _surfaceSlotLabels, 7, "PLANET CHART [G]", new Color(0.14f, 0.38f, 0.44f), () => OnOpenGroundChartRequested?.Invoke());
            CreateBtn(actionBar.transform, "CAB / CHASE CAM", new Color(0.24f, 0.32f, 0.42f), () => OnToggleVehicleCameraViewRequested?.Invoke());
            RegisterOverlayActionSlot(actionBar.transform, _surfaceSlotActions, _surfaceSlotLabels, 8, "RETURN TO BAY", new Color(0.48f, 0.18f, 0.20f), () =>
            {
                OnExitSurfaceExcursionRequested?.Invoke();
            });

            _surfaceHudRoot.SetActive(false);
        }

        private void HandleSurfaceDumpClick()
        {
            if (_surface == null || !_surface.RigOnGround || _surface.HopperLoadedTonnes <= 0)
                return;
            if (!_surfDumpArmed || _surfDumpArmedSlot != _surface.AddressedRigSlot || _surfDumpArmedTonnes != _surface.HopperLoadedTonnes)
            {
                _surfDumpArmed = true;
                _surfDumpArmedSlot = _surface.AddressedRigSlot;
                _surfDumpArmedTonnes = _surface.HopperLoadedTonnes;
                if (_surfDumpBtnLbl != null)
                    _surfDumpBtnLbl.text = $"CONFIRM DUMP ({_surface.HopperLoadedTonnes}t)";
                if (_surfDumpBtnImg != null)
                    _surfDumpBtnImg.color = new Color(0.76f, 0.16f, 0.16f);
                return;
            }
            _surfDumpArmed = false;
            _surfDumpArmedSlot = -1;
            _surfDumpArmedTonnes = -1;
            OnCommandRequested?.Invoke("surface:dump");
            if (_surfDumpBtnLbl != null)
                _surfDumpBtnLbl.text = $"DUMP SPOIL ({_surface.HopperLoadedTonnes}t)";
            if (_surfDumpBtnImg != null)
                _surfDumpBtnImg.color = new Color(0.52f, 0.28f, 0.14f);
        }

        public void RefreshSurfaceHud()
        {
            if (_surfaceHudRoot == null) return;
            bool show = _surface != null && _surface.IsExcursionActive && (_arena == null || !_arena.IsArenaActive);
            _surfaceHudRoot.SetActive(show);
            if (!show) return;

            bool isHopperFull = _surface.HopperCapacityTonnes > 0 && _surface.HopperLoadedTonnes >= _surface.HopperCapacityTonnes;
            bool isLowBattery = _surface.BatteryPct <= 25;
            string gaugeAlertTag = isLowBattery && isHopperFull
                ? "   [HOPPER FULL · LOW BATTERY]"
                : (isHopperFull ? "   [HOPPER FULL]" : (isLowBattery ? "   [LOW BATTERY]" : string.Empty));
            _surfaceHeaderText.text = $"{_surface.ActiveSiteTitle.ToUpperInvariant()} — RIG {_surface.AddressedRigSlot} [{_surface.ActiveOreFamily.ToUpperInvariant()}]";
            _surfaceGaugesText.text = $"HOPPER: {_surface.HopperLoadedTonnes} / {_surface.HopperCapacityTonnes} t   |   BATTERY: {_surface.BatteryPct}%   |   HOLD FREE: {_surface.HoldUnreservedTonnes} t{gaugeAlertTag}";
            _surfaceGaugesText.color = isLowBattery
                ? new Color(1.0f, 0.48f, 0.42f)
                : (isHopperFull ? new Color(1.0f, 0.80f, 0.32f) : new Color(0.55f, 0.95f, 0.78f));

            bool hasBestBeacon = _surface.TryFindBestOreBeacon(out var bestBeacon, out int bestBeaconDistM, out string bestBeaconDir);
            if (_surfDriveNearestBtn != null)
            {
                _surfDriveNearestBtn.gameObject.SetActive(hasBestBeacon);
                if (hasBestBeacon && _surfDriveNearestBtnLbl != null)
                {
                    string tag = bestBeacon.IsQuestTarget ? "QUEST POCKET" : (bestBeacon.IsRich ? "RICH POCKET" : "POCKET");
                    string distClause = bestBeaconDistM <= 0 ? "HERE" : $"{bestBeaconDistM}m {bestBeaconDir}";
                    _surfDriveNearestBtnLbl.text = bestBeaconDistM <= 0
                        ? $"AT {tag} ({distClause})"
                        : $"DRIVE {tag} ({distClause})";
                    var dImg = _surfDriveNearestBtn.GetComponent<Image>();
                    if (dImg != null)
                        dImg.color = bestBeacon.IsQuestTarget
                            ? new Color(0.64f, 0.48f, 0.12f)
                            : (bestBeacon.IsRich ? new Color(0.14f, 0.52f, 0.36f) : new Color(0.14f, 0.44f, 0.56f));
                }
            }
            // Wave MU + MW: Automated Fill-Plan Builder, Active Drill Run Stop, Bay Launch & Guarded Spoil Dump Controls
            bool isRigAway = _surface.AddressedRigIsAway;
            bool isRigInBay = !isRigAway && _surface.OwnedRigs != null && _surface.OwnedRigs.Count > 0 && !_surface.RigOnGround;
            bool isBatteryDead = _surface.BatteryPct <= 0;
            SurfaceBayStatusSnapshot = isRigAway
                ? $"AWAY — RIG {_surface.AddressedRigSlot} ON ANOTHER SITE"
                : (isRigInBay ? $"IN BAY — LAUNCH RIG {_surface.AddressedRigSlot}" : "ON GROUND");
            if (_surfDumpArmed && (_surfDumpArmedSlot != _surface.AddressedRigSlot || _surfDumpArmedTonnes != _surface.HopperLoadedTonnes || isRigInBay || isRigAway || _surface.HopperLoadedTonnes <= 0))
            {
                _surfDumpArmed = false;
                _surfDumpArmedSlot = -1;
                _surfDumpArmedTonnes = -1;
            }
            if (_surfLaunchBtn != null)
            {
                _surfLaunchBtn.gameObject.SetActive(isRigInBay);
                _surfLaunchBtn.interactable = isRigInBay;
                if (_surfLaunchBtnLbl != null && isRigInBay)
                    _surfLaunchBtnLbl.text = $"LAUNCH RIG {_surface.AddressedRigSlot}";
            }
            bool showDump = !isRigInBay && !isRigAway && _surface.HopperLoadedTonnes > 0;
            if (_surfDumpBtn != null)
            {
                _surfDumpBtn.gameObject.SetActive(showDump);
                _surfDumpBtn.interactable = showDump;
                if (showDump)
                {
                    if (_surfDumpBtnLbl != null)
                        _surfDumpBtnLbl.text = _surfDumpArmed
                            ? $"CONFIRM DUMP ({_surface.HopperLoadedTonnes}t)"
                            : $"DUMP SPOIL ({_surface.HopperLoadedTonnes}t)";
                    if (_surfDumpBtnImg != null)
                        _surfDumpBtnImg.color = _surfDumpArmed
                            ? new Color(0.76f, 0.16f, 0.16f)
                            : new Color(0.52f, 0.28f, 0.14f);
                }
            }

            _surfAutoPlanCmd = string.Empty;
            SurfaceAutomationStatusSnapshot = string.Empty;
            var autoParts = new List<string>(2);
            bool showAutoPlan = false;
            bool autoPlanInteractable = false;
            if (_surface.HasActivePlan)
            {
                showAutoPlan = true;
                autoPlanInteractable = true;
                _surfAutoPlanCmd = "surface:plan_clear";
                string pState = string.IsNullOrEmpty(_surface.ActivePlanState) ? "live" : _surface.ActivePlanState;
                string prog = _surface.ActivePlanSteps > 0 ? $" ({_surface.ActivePlanStep}/{_surface.ActivePlanSteps})" : string.Empty;
                autoParts.Add($"PLAN {pState.ToUpperInvariant()}{prog}");
                if (_surfAutoPlanBtnLbl != null)
                    _surfAutoPlanBtnLbl.text = string.Equals(pState, "ended", StringComparison.OrdinalIgnoreCase)
                        ? $"STRIKE PLAN{prog}"
                        : $"CLEAR PLAN{prog}";
                if (_surfAutoPlanBtnImg != null)
                    _surfAutoPlanBtnImg.color = new Color(0.58f, 0.30f, 0.14f);
            }
            else if (!isRigInBay && !isRigAway && _surface.SoundedPocketTargets != null && _surface.SoundedPocketTargets.Count > 0)
            {
                showAutoPlan = true;
                // Review B-144: Server has no 25% charge floor for fill plans; only disable at 0% dead battery.
                autoPlanInteractable = !isBatteryDead;
                string targetsCsv = string.Join(",", _surface.SoundedPocketTargets);
                string canonFam = TacSim.Surface.SurfaceMiningController.NormalizeCanonicalOreFamilyToken(_surface.ActiveOreFamily);
                _surfAutoPlanCmd = string.IsNullOrEmpty(canonFam)
                    ? $"surface:plan:{targetsCsv}"
                    : $"surface:plan:{targetsCsv}:{canonFam}";
                autoParts.Add($"AUTO-FILL READY: {targetsCsv}");
                if (_surfAutoPlanBtnLbl != null)
                    _surfAutoPlanBtnLbl.text = isBatteryDead
                        ? "0% BAT — PLAN"
                        : (isLowBattery
                            ? $"LOW BAT ({_surface.BatteryPct}%) — PLAN"
                            : $"AUTO-FILL ({targetsCsv})");
                if (_surfAutoPlanBtnImg != null)
                    _surfAutoPlanBtnImg.color = !autoPlanInteractable
                        ? new Color(0.24f, 0.24f, 0.28f)
                        : (isLowBattery ? new Color(0.54f, 0.34f, 0.12f) : new Color(0.14f, 0.50f, 0.36f));
            }
            if (_surfAutoPlanBtn != null)
            {
                _surfAutoPlanBtn.gameObject.SetActive(showAutoPlan);
                _surfAutoPlanBtn.interactable = autoPlanInteractable;
            }

            bool showStopRun = _surface.HasActiveRun;
            bool stopRunInteractable = showStopRun && !_surface.ActiveRunStopping;
            if (showStopRun)
            {
                string rProg = _surface.ActiveRunCyclesTotal > 0 ? $" ({_surface.ActiveRunCyclesDone}/{_surface.ActiveRunCyclesTotal})" : string.Empty;
                autoParts.Add(_surface.ActiveRunStopping ? $"RUN STOPPING{rProg}" : $"RUN ACTIVE{rProg}");
                if (_surfStopRunBtnLbl != null)
                    _surfStopRunBtnLbl.text = _surface.ActiveRunStopping ? $"STOPPING...{rProg}" : $"STOP RUN{rProg}";
                if (_surfStopRunBtnImg != null)
                    _surfStopRunBtnImg.color = stopRunInteractable
                        ? new Color(0.60f, 0.18f, 0.18f)
                        : new Color(0.32f, 0.22f, 0.22f);
            }
            if (_surfStopRunBtn != null)
            {
                _surfStopRunBtn.gameObject.SetActive(showStopRun);
                _surfStopRunBtn.interactable = stopRunInteractable;
            }
            // Wave NC: Multi-Rig Fleet Triage Posture & Priority Action (Recover Low-Bat > Unload Full > Launch Bay)
            SurfaceFleetTriageSnapshot = string.Empty;
            _surfFleetTriageSlot = -1;
            _surfFleetTriageCmd = string.Empty;
            bool showFleetTriage = false;
            if (_surface.OwnedRigs != null && _surface.OwnedRigs.Count >= 2)
            {
                var fleet = _surface.OwnedRigs;
                int onGroundCnt = 0;
                int inBayCnt = 0;
                int drillingCnt = 0;
                int fullCnt = 0;
                int lowBatCnt = 0;
                TacSim.Surface.SurfaceRigSummary lowBatPick = null;
                TacSim.Surface.SurfaceRigSummary fullPick = null;
                TacSim.Surface.SurfaceRigSummary bayUnloadPick = null;
                TacSim.Surface.SurfaceRigSummary bayPick = null;

                for (int fi = 0; fi < fleet.Count; fi++)
                {
                    var fr = fleet[fi];
                    if (fr == null) continue;
                    if (fr.OnGround) onGroundCnt++;
                    else if (!fr.IsAway) inBayCnt++;
                    bool isLivePlan = fr.HasActivePlan && string.Equals(fr.PlanState, "live", StringComparison.OrdinalIgnoreCase);
                    bool isBusy = fr.HasActiveRun || isLivePlan || !string.IsNullOrEmpty(fr.QueuedText);
                    if (fr.HasActiveRun || isLivePlan)
                        drillingCnt++;
                    if (fr.OnGround && fr.IsHopperFull)
                    {
                        fullCnt++;
                        // Review B-95: Skip busy rigs (`RIG_BUSY`); full rigs on the ground must recover first (`UNLOAD_OUT`).
                        if (!isBusy && fullPick == null) fullPick = fr;
                    }
                    if (fr.OnGround && fr.IsLowBattery)
                    {
                        lowBatCnt++;
                        if (!isBusy && (lowBatPick == null || fr.ChargePct < lowBatPick.ChargePct))
                            lowBatPick = fr;
                    }
                    if (!fr.OnGround && !fr.IsAway && !isBusy)
                    {
                        if (fr.HopperLoadedTonnes > 0 && bayUnloadPick == null)
                            bayUnloadPick = fr;
                        else if (fr.HopperLoadedTonnes == 0 && bayPick == null)
                            bayPick = fr;
                    }
                }

                var fParts = new List<string>(5) { $"{onGroundCnt} ON GROUND" };
                if (inBayCnt > 0) fParts.Add($"{inBayCnt} IN BAY");
                if (drillingCnt > 0) fParts.Add($"{drillingCnt} DRILLING");
                if (fullCnt > 0) fParts.Add($"{fullCnt} FULL");
                if (lowBatCnt > 0) fParts.Add($"{lowBatCnt} LOW BAT");
                if (lowBatPick == null && fullPick == null && bayUnloadPick == null && bayPick == null)
                    fParts.Add("ALL CLEAR");
                SurfaceFleetTriageSnapshot = $"FLEET ({fleet.Count}): {string.Join(" · ", fParts)}";

                if (lowBatPick != null)
                {
                    showFleetTriage = true;
                    _surfFleetTriageSlot = lowBatPick.Slot;
                    _surfFleetTriageCmd = $"+tv/{lowBatPick.Slot} recover go";
                    if (_surfFleetTriageBtnLbl != null)
                        _surfFleetTriageBtnLbl.text = $"RECOVER RIG #{lowBatPick.Slot} ({lowBatPick.ChargePct}%)";
                    if (_surfFleetTriageBtnImg != null)
                        _surfFleetTriageBtnImg.color = new Color(0.70f, 0.18f, 0.16f);
                }
                else if (fullPick != null)
                {
                    showFleetTriage = true;
                    _surfFleetTriageSlot = fullPick.Slot;
                    _surfFleetTriageCmd = $"+tv/{fullPick.Slot} recover go";
                    if (_surfFleetTriageBtnLbl != null)
                        _surfFleetTriageBtnLbl.text = $"RECOVER RIG #{fullPick.Slot} ({fullPick.HopperLoadedTonnes}t)";
                    if (_surfFleetTriageBtnImg != null)
                        _surfFleetTriageBtnImg.color = new Color(0.64f, 0.40f, 0.10f);
                }
                else if (bayUnloadPick != null)
                {
                    showFleetTriage = true;
                    _surfFleetTriageSlot = bayUnloadPick.Slot;
                    _surfFleetTriageCmd = $"+tv/{bayUnloadPick.Slot} unload go";
                    if (_surfFleetTriageBtnLbl != null)
                        _surfFleetTriageBtnLbl.text = $"UNLOAD RIG #{bayUnloadPick.Slot} ({bayUnloadPick.HopperLoadedTonnes}t)";
                    if (_surfFleetTriageBtnImg != null)
                        _surfFleetTriageBtnImg.color = new Color(0.64f, 0.40f, 0.10f);
                }
                else if (bayPick != null)
                {
                    showFleetTriage = true;
                    _surfFleetTriageSlot = bayPick.Slot;
                    _surfFleetTriageCmd = $"+tv/{bayPick.Slot} launch go";
                    if (_surfFleetTriageBtnLbl != null)
                        _surfFleetTriageBtnLbl.text = $"LAUNCH RIG #{bayPick.Slot} (BAY)";
                    if (_surfFleetTriageBtnImg != null)
                        _surfFleetTriageBtnImg.color = new Color(0.14f, 0.54f, 0.36f);
                }
            }
            if (_surfFleetTriageBtn != null)
            {
                _surfFleetTriageBtn.gameObject.SetActive(showFleetTriage);
                _surfFleetTriageBtn.interactable = showFleetTriage;
            }

            // Wave NH: Pocket Yield Portfolio Summary & Rich/Fair Filter Toggle
            var portfolio = _surface.ReadingPortfolio;
            SurfaceReadingPortfolioSnapshot = string.Empty;
            bool showReadingFilter = portfolio.TotalCount >= 2 && (portfolio.RichCount > 0 || portfolio.FairCount > 0);
            if (portfolio.TotalCount > 0)
            {
                string filterSuffix = _surface.ReadingFilterMode == TacSim.Surface.SurfaceReadingFilterMode.RichOnly
                    ? $" [FILTER: RICH {portfolio.FilteredCount}/{portfolio.TotalCount}]"
                    : (_surface.ReadingFilterMode == TacSim.Surface.SurfaceReadingFilterMode.RichAndFair
                        ? $" [FILTER: RICH+ {portfolio.FilteredCount}/{portfolio.TotalCount}]"
                        : string.Empty);
                SurfaceReadingPortfolioSnapshot = portfolio.SummaryText + filterSuffix;
            }
            if (_surfReadingFilterBtn != null)
            {
                _surfReadingFilterBtn.gameObject.SetActive(showReadingFilter);
                _surfReadingFilterBtn.interactable = showReadingFilter;
                if (showReadingFilter)
                {
                    if (_surfReadingFilterBtnLbl != null)
                    {
                        _surfReadingFilterBtnLbl.text = _surface.ReadingFilterMode switch
                        {
                            TacSim.Surface.SurfaceReadingFilterMode.RichAndFair => $"RICH+ ({portfolio.FilteredCount}/{portfolio.TotalCount})",
                            TacSim.Surface.SurfaceReadingFilterMode.RichOnly => $"RICH ({portfolio.FilteredCount}/{portfolio.TotalCount})",
                            _ => $"ALL POCKETS ({portfolio.TotalCount})"
                        };
                    }
                    if (_surfReadingFilterBtnImg != null)
                    {
                        _surfReadingFilterBtnImg.color = _surface.ReadingFilterMode switch
                        {
                            TacSim.Surface.SurfaceReadingFilterMode.RichOnly => new Color(0.62f, 0.44f, 0.10f),
                            TacSim.Surface.SurfaceReadingFilterMode.RichAndFair => new Color(0.14f, 0.48f, 0.36f),
                            _ => new Color(0.16f, 0.34f, 0.46f)
                        };
                    }
                }
            }

            bool showAutoRow = showAutoPlan || showStopRun || isRigInBay || showDump || showFleetTriage || showReadingFilter;
            if (_surfAutoOpsRow != null)
            {
                _surfAutoOpsRow.SetActive(showAutoRow);
                float autoTop = hasBestBeacon ? -180f : -152f;
                SetRect(_surfAutoOpsRow.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, autoTop - 24f), new Vector2(-10f, autoTop));
            }
            if (autoParts.Count > 0)
                SurfaceAutomationStatusSnapshot = string.Join(" · ", autoParts);

            if (_surfaceReadingsText != null)
            {
                float readingsTop = hasBestBeacon
                    ? (showAutoRow ? -210f : -182f)
                    : (showAutoRow ? -182f : -154f);
                SetRect(_surfaceReadingsText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(12f, 10f), new Vector2(-12f, readingsTop));
            }

            float hopperFrac = _surface.HopperCapacityTonnes > 0
                ? Mathf.Clamp01(_surface.HopperLoadedTonnes / (float)_surface.HopperCapacityTonnes)
                : 0f;
            SetOverlaySlotStatus("Surface Rig", 2, $"{_surface.BatteryPct}%", 1f - Mathf.Clamp01(_surface.BatteryPct / 100f), new Color(0.45f, 0.98f, 0.72f, 0.95f));
            SetOverlaySlotStatus("Surface Rig", 4, _surface.HopperLoadedTonnes > 0 ? $"{_surface.HopperLoadedTonnes}t" : "Empty", hopperFrac, new Color(0.55f, 0.90f, 1f, 0.95f));

            SurfaceRigButtonLabelsSnapshot = string.Empty;
            InactiveRigAlertCountForTests = 0;
            var inactiveRigAlerts = new List<string>(3);
            if (_surfaceRigRow != null)
            {
                var rigs = _surface.OwnedRigs;
                bool multiRig = rigs != null && rigs.Count >= 2;
                _surfaceRigRow.SetActive(multiRig);
                if (multiRig)
                {
                    var rigBtnSb = new StringBuilder(160);
                    for (int i = 0; i < _surfaceRigBtnImages.Count; i++)
                    {
                        if (i < rigs.Count)
                        {
                            var r = rigs[i];
                            _surfaceRigBtnSlots[i] = r.Slot;
                            bool sel = r.Slot == _surface.AddressedRigSlot;
                            Color rigBtnCol;
                            if (sel)
                                rigBtnCol = new Color(0.20f, 0.60f, 0.78f, 1f);
                            else if (r.IsLowBattery)
                                rigBtnCol = new Color(0.62f, 0.18f, 0.16f, 0.96f);
                            else if (r.IsHopperFull)
                                rigBtnCol = new Color(0.60f, 0.38f, 0.10f, 0.96f);
                            else
                                rigBtnCol = new Color(0.12f, 0.22f, 0.32f, 0.94f);
                            _surfaceRigBtnImages[i].color = rigBtnCol;

                            string hopSuffix = r.HopperCapacityTonnes > 0
                                ? $" · {r.HopperLoadedTonnes}/{r.HopperCapacityTonnes}t"
                                : string.Empty;
                            string alertTag = r.IsHopperFull && r.IsLowBattery
                                ? " FULL/LOW"
                                : (r.IsHopperFull ? " FULL" : (r.IsLowBattery ? " LOW" : string.Empty));
                            string bayTag = r.OnGround ? string.Empty : (r.IsAway ? " AWAY" : " BAY");
                            string btnTxt = $"RIG {r.Slot} ({r.ChargePct}%{hopSuffix}{alertTag}{bayTag})";
                            if (_surfaceRigBtnLabels[i] != null)
                                _surfaceRigBtnLabels[i].text = btnTxt;
                            if (rigBtnSb.Length > 0) rigBtnSb.Append(" | ");
                            rigBtnSb.Append(btnTxt);
                            _surfaceRigBtnImages[i].gameObject.SetActive(true);

                            if (!sel && r.NeedsAttention)
                            {
                                InactiveRigAlertCountForTests++;
                                string reason = r.IsHopperFull && r.IsLowBattery
                                    ? "HOPPER FULL · LOW BATTERY"
                                    : (r.IsHopperFull ? "HOPPER FULL" : $"LOW BATTERY ({r.ChargePct}%)");
                                inactiveRigAlerts.Add($"<color=#FFAA44><b>[RIG {r.Slot} ALERT: {reason}]</b></color> Switch to Rig {r.Slot} to unload or recover.");
                            }
                        }
                        else
                        {
                            _surfaceRigBtnSlots[i] = 0;
                            _surfaceRigBtnImages[i].gameObject.SetActive(false);
                        }
                    }
                    SurfaceRigButtonLabelsSnapshot = rigBtnSb.ToString();
                }
            }

            var sb = new StringBuilder(384);
            HasSurfaceQuestChecklist = false;
            HighlightedSurfaceQuestStepForTests = string.Empty;
            _surfReturnPortId = string.Empty;
            if (_surfScanBtnBg != null) _surfScanBtnBg.color = new Color(0.14f, 0.44f, 0.54f);
            if (_surfSoundBtnBg != null) _surfSoundBtnBg.color = new Color(0.52f, 0.36f, 0.12f);
            // Review B-144: Server has no 25% charge floor for core/drill; only disable when in bay, away, hopper full, or 0% dead battery.
            if (_surfMineBtn != null) _surfMineBtn.interactable = !isRigInBay && !isRigAway && !isHopperFull && !isBatteryDead;
            if (_surfMineBtnBg != null) _surfMineBtnBg.color = (isRigInBay || isRigAway || isHopperFull || isBatteryDead) ? new Color(0.24f, 0.24f, 0.28f) : (isLowBattery ? new Color(0.52f, 0.34f, 0.12f) : new Color(0.14f, 0.52f, 0.34f));
            if (_surfUnloadBtnBg != null) _surfUnloadBtnBg.color = isHopperFull ? new Color(0.76f, 0.44f, 0.12f) : new Color(0.22f, 0.40f, 0.48f);
            if (_surfRecoverBtnBg != null) _surfRecoverBtnBg.color = isLowBattery ? new Color(0.76f, 0.22f, 0.18f) : new Color(0.28f, 0.28f, 0.44f);
            if (_surfReturnPortBtn != null) _surfReturnPortBtn.gameObject.SetActive(false);
            if (isRigInBay)
                sb.AppendLine($"<color=#77FFBB><b>[IN VEHICLE BAY — LAUNCH RIG {_surface.AddressedRigSlot}]</b></color> Click LAUNCH RIG to drive down the ramp onto the site.");
            if (isHopperFull)
                sb.AppendLine($"<color=#FFCC55><b>[HOPPER FULL — UNLOAD/RECOVER]</b></color> Hopper at {_surface.HopperLoadedTonnes}/{_surface.HopperCapacityTonnes}t — unload at pad or recover rig.");
            if (isLowBattery)
                sb.AppendLine($"<color=#FF7766><b>[LOW BATTERY — RETURN TO PAD]</b></color> Rig charge at {_surface.BatteryPct}% — recover rig to recharge.");
            for (int a = 0; a < inactiveRigAlerts.Count; a++)
                sb.AppendLine(inactiveRigAlerts[a]);
            if (!string.IsNullOrEmpty(SurfaceFleetTriageSnapshot))
                sb.AppendLine($"<color=#77DDFF><b>{MushProtocol.EscapeUnityRichText(SurfaceFleetTriageSnapshot)}</b></color>");
            if (!string.IsNullOrEmpty(_surface.ActiveRunSummary))
            {
                string runProg = _surface.ActiveRunCyclesTotal > 0 ? $" [{_surface.ActiveRunCyclesDone}/{_surface.ActiveRunCyclesTotal}]" : string.Empty;
                string stopTag = _surface.ActiveRunStopping ? " (STOPPING)" : string.Empty;
                sb.AppendLine($"<color=#66DDFF><b>ACTIVE RUN{runProg}{stopTag}:</b></color> {MushProtocol.EscapeUnityRichText(_surface.ActiveRunSummary)}");
            }
            if (!string.IsNullOrEmpty(_surface.ActivePlanSummary))
            {
                string planProg = _surface.ActivePlanSteps > 0 ? $" [{_surface.ActivePlanStep}/{_surface.ActivePlanSteps}]" : string.Empty;
                sb.AppendLine($"<color=#88CCEE><b>FILL PLAN{planProg}:</b></color> {MushProtocol.EscapeUnityRichText(_surface.ActivePlanSummary)}");
            }
            SurfaceOreMarketSnapshot = string.Empty;
            SurfaceFleetExtractionSnapshot = string.Empty;
            long siteBestBidMinor = 0;
            if (_tradeState != null && _tradeState.TryResolveWashFamilyOreMarket(_surface.ActiveOreFamily, out var siteOreQ))
            {
                siteBestBidMinor = siteOreQ.BestBidMinor;
                long crPerT = (long)Math.Round(siteOreQ.BestBidMinor / 100.0);
                string hopperClause = string.Empty;
                if (_surface.HopperLoadedTonnes > 0)
                {
                    long hopCr = (long)Math.Round(siteOreQ.BestBidMinor * _surface.HopperLoadedTonnes / 100.0);
                    hopperClause = $" · Hopper ({_surface.HopperLoadedTonnes}t): ~{hopCr:0}cr";
                }
                else if (_surface.HopperCapacityTonnes > 0)
                {
                    long capCr = (long)Math.Round(siteOreQ.BestBidMinor * _surface.HopperCapacityTonnes / 100.0);
                    hopperClause = $" · Full {_surface.HopperCapacityTonnes}t Hopper: ~{capCr:0}cr";
                }
                string holdClause = siteOreQ.EstFullHoldMinor > 0
                    ? $" · Free Hold ({siteOreQ.FreeHoldTonnes}t): ~{Math.Round(siteOreQ.EstFullHoldMinor / 100.0):0}cr"
                    : string.Empty;
                SurfaceOreMarketSnapshot = $"SITE ORE MARKET: {siteOreQ.OreLabel} {crPerT:0}cr/t @ {siteOreQ.BestPortLabel}{hopperClause}{holdClause}";
                sb.AppendLine($"<color=#66EECC><b>SITE ORE MARKET:</b></color> {MushProtocol.EscapeUnityRichText(siteOreQ.OreLabel)} <b>{crPerT:0}cr/t</b> @ {MushProtocol.EscapeUnityRichText(siteOreQ.BestPortLabel)}{MushProtocol.EscapeUnityRichText(hopperClause)}{MushProtocol.EscapeUnityRichText(holdClause)}");
            }
            // Wave MS: Fleet-wide hopper extraction estimator & remaining loads to fill ship hold
            int fleetLoadedT = 0;
            int fleetCapT = 0;
            if (_surface.OwnedRigs != null && _surface.OwnedRigs.Count > 0)
            {
                for (int ri = 0; ri < _surface.OwnedRigs.Count; ri++)
                {
                    fleetLoadedT += Math.Max(0, _surface.OwnedRigs[ri].HopperLoadedTonnes);
                    fleetCapT += Math.Max(0, _surface.OwnedRigs[ri].HopperCapacityTonnes);
                }
            }
            else
            {
                fleetLoadedT = Math.Max(0, _surface.HopperLoadedTonnes);
                fleetCapT = Math.Max(0, _surface.HopperCapacityTonnes);
            }
            int freeHoldEstT = _surface.HoldUnreservedTonnes > 0
                ? _surface.HoldUnreservedTonnes
                : (_tradeState != null && _tradeState.HoldMassLimitTonnes > 0
                    ? Math.Max(0, _tradeState.HoldMassLimitTonnes - _tradeState.HoldMassTonnes)
                    : 0);
            int unitCapT = _surface.HopperCapacityTonnes > 0 ? _surface.HopperCapacityTonnes : fleetCapT;
            if (fleetCapT > 0)
            {
                int remToFillT = Math.Max(0, freeHoldEstT - fleetLoadedT);
                int estLoads = (remToFillT > 0 && unitCapT > 0)
                    ? (int)Math.Ceiling(remToFillT / (double)unitCapT)
                    : 0;
                string fleetValPart = (fleetLoadedT > 0 && siteBestBidMinor > 0)
                    ? $" (~{Math.Round(siteBestBidMinor * fleetLoadedT / 100.0):0}cr)"
                    : string.Empty;
                string loadsPart = freeHoldEstT > 0
                    ? (estLoads > 0
                        ? $" · ~{estLoads} {(estLoads == 1 ? "load" : "loads")} to fill {freeHoldEstT}t hold"
                        : $" · Hold fill ready ({freeHoldEstT}t free)")
                    : string.Empty;
                SurfaceFleetExtractionSnapshot = $"FLEET HOPPERS: {fleetLoadedT}/{fleetCapT}t{fleetValPart}{loadsPart}";
                sb.AppendLine($"<color=#99DDFF><b>FLEET HOPPERS:</b></color> {fleetLoadedT}/{fleetCapT}t{MushProtocol.EscapeUnityRichText(fleetValPart)}{MushProtocol.EscapeUnityRichText(loadsPart)}");
            }
            if (!string.IsNullOrEmpty(SurfaceReadingPortfolioSnapshot))
            {
                sb.AppendLine($"<color=#FFDD77><b>{MushProtocol.EscapeUnityRichText(SurfaceReadingPortfolioSnapshot)}</b></color>");
            }
            string recommendedFam = string.Empty;
            QuestSurfaceMiningStatus activeQuestMine = default;
            bool hasIncompleteQuestMine = false;
            if (_questJournal != null && _questJournal.TryGetActiveSurfaceMiningStatus(out var qMine))
            {
                activeQuestMine = qMine;
                hasIncompleteQuestMine = !qMine.MineDone;
                HasSurfaceQuestChecklist = true;
                Color questGold = new Color(0.72f, 0.54f, 0.12f);
                bool hasStowage = _tradeState != null && !string.IsNullOrEmpty(_tradeState.ShipHullId);
                int holdOre = _tradeState != null ? _tradeState.GetHoldCommodityQuantity(qMine.TargetOreSlug) : 0;
                bool oreStowedInHold = qMine.MineDone && holdOre > 0 && _surface.HopperLoadedTonnes <= 0;
                bool needsRigRecovery = qMine.MineDone && !oreStowedInHold && (hasStowage || _surface.HopperLoadedTonnes > 0);
                if (!qMine.ScanDone)
                {
                    HighlightedSurfaceQuestStepForTests = "scan";
                    if (_surfScanBtnBg != null) _surfScanBtnBg.color = questGold;
                }
                else if (!qMine.SoundDone)
                {
                    HighlightedSurfaceQuestStepForTests = "sound";
                    if (_surfSoundBtnBg != null) _surfSoundBtnBg.color = questGold;
                }
                else if (!qMine.MineDone)
                {
                    HighlightedSurfaceQuestStepForTests = "mine";
                    if (_surfMineBtnBg != null) _surfMineBtnBg.color = questGold;
                }
                else if (oreStowedInHold)
                {
                    HighlightedSurfaceQuestStepForTests = "return";
                }
                else
                {
                    HighlightedSurfaceQuestStepForTests = "recover";
                    if (_surfRecoverBtnBg != null)
                        _surfRecoverBtnBg.color = needsRigRecovery
                            ? new Color(0.76f, 0.22f, 0.18f)
                            : questGold;
                }
                if (!qMine.MineDone)
                    recommendedFam = qMine.RecommendedFamily ?? string.Empty;

                string scanMark = qMine.ScanDone ? "<color=#55EE99>[✓]</color>" : "<color=#99BBCC>[ ]</color>";
                string soundMark = qMine.SoundDone ? "<color=#55EE99>[✓]</color>" : "<color=#99BBCC>[ ]</color>";
                string mineMark = qMine.MineDone ? "<color=#55EE99>[✓]</color>" : "<color=#99BBCC>[ ]</color>";
                var trackedMine = _questJournal.GetTrackedActiveQuest();
                int stepNo = TacSimQuestJournal.GuidedStepNumber(trackedMine?.Key);
                string stepTag = stepNo > 0 ? $" [Step {stepNo}/7]" : string.Empty;
                string oreName = (qMine.TargetOreSlug ?? string.Empty).Replace('_', ' ');
                string holdStatusBadge = qMine.MineDone
                    ? (oreStowedInHold
                        ? "   <color=#55EE99><b>[ORE HOLD READY]</b></color>"
                        : "   <color=#FF7766><b>[RECOVER RIG FIRST]</b></color>")
                    : string.Empty;
                sb.AppendLine($"<color=#FFDD44><b>[QUEST]{stepTag} {MushProtocol.EscapeUnityRichText(qMine.QuestTitle)}</b></color>");
                sb.AppendLine($"{scanMark} Scan Site   {soundMark} Sound Pocket   {mineMark} Mine {MushProtocol.EscapeUnityRichText(qMine.TargetOreSlug)}");
                sb.AppendLine($"<color=#FFEE88>Hold: {holdOre}t {MushProtocol.EscapeUnityRichText(oreName)}   |   Hopper: {_surface.HopperLoadedTonnes}t</color>{holdStatusBadge}");
                if (!oreStowedInHold)
                    sb.AppendLine($"<color=#77DDFF>{MushProtocol.EscapeUnityRichText(qMine.FormatPrepHintLine())}</color>");
                if (!needsRigRecovery && TryResolvePostMineReturnPort(qMine, out string retPortId, out string retPortLabel))
                {
                    bool surfHullWrecked = _space != null && _space.IsHullWrecked;
                    bool surfDocking = _space != null && _space.IsDockingActive;
                    bool canReturnPlan = !surfHullWrecked && !surfDocking;
                    _surfReturnPortId = retPortId;
                    if (_surfReturnPortBtnLbl != null)
                        _surfReturnPortBtnLbl.text = surfHullWrecked
                            ? "HULL WRECKED"
                            : (surfDocking ? "DOCKING" : $"RETURN: {retPortId.ToUpperInvariant()}");
                    if (_surfReturnPortBtn != null)
                    {
                        _surfReturnPortBtn.gameObject.SetActive(true);
                        _surfReturnPortBtn.interactable = canReturnPlan;
                        var retImg = _surfReturnPortBtn.GetComponent<Image>();
                        if (retImg != null)
                            retImg.color = !canReturnPlan
                                ? new Color(0.28f, 0.16f, 0.18f)
                                : (oreStowedInHold ? questGold : new Color(0.18f, 0.56f, 0.34f));
                    }
                    sb.AppendLine($"<color=#66FFAA><b>Return:</b> {MushProtocol.EscapeUnityRichText(retPortLabel)} (+ship/plan {MushProtocol.EscapeUnityRichText(retPortId)})</color>");
                    if (oreStowedInHold && hasStowage)
                    {
                        int tankT = Mathf.Max(0, _tradeState.TankTonnes);
                        int storesD = Mathf.Max(0, _tradeState.StoresCrewDays);
                        bool pfOk = tankT > 0 && storesD > 0;
                        string pfCol = pfOk ? "#55EE99" : "#FFD166";
                        string pfTag = pfOk ? "[PRE-FLIGHT OK]" : "[CHECK BEFORE UNDOCK]";
                        string payoutNote = _tradeState.TryEstimateDestinationCargoPayout(retPortId, out var qOrePayout)
                            ? $" | Cargo ~{qOrePayout.EstimatedGrossMinor / 100}cr"
                            : string.Empty;
                        sb.AppendLine($"<color={pfCol}><b>{pfTag}</b></color> Fuel {tankT}t | Stores {storesD}d{payoutNote}");
                    }
                }
            }
            else if (_tradeState != null && !string.IsNullOrEmpty(_tradeState.ShipHullId))
            {
                // Wave 189: Sandbox prospector live ship return vitals, ore payout, & hopper recovery guard
                int tankT = Mathf.Max(0, _tradeState.TankTonnes);
                int tankMaxT = Mathf.Max(0, _tradeState.TankLimitTonnes);
                int storesD = Mathf.Max(0, _tradeState.StoresCrewDays);
                int holdT = Mathf.Max(0, _tradeState.HoldMassTonnes);
                int holdMaxT = Mathf.Max(0, _tradeState.HoldMassLimitTonnes);
                bool pfOk = tankT > 0 && storesD > 0;
                string pfCol = pfOk ? "#55EE99" : "#FFD166";
                string pfTag = pfOk ? "Pad Return Ready" : "Check Return Supplies";
                sb.AppendLine($"<color={pfCol}><b>[{pfTag}]</b></color> Fuel {tankT}/{tankMaxT}t | Stores {storesD}d | Hold {holdT}/{holdMaxT}t");

                bool hasPayout = _tradeState.TryEstimateBestDestinationCargoPayout(out string bestPortId, out var bestPay);
                string retPortId = hasPayout ? bestPortId : "ceres";
                string retPortLabel = hasPayout ? bestPay.DestinationLabel : "Ceres Freeport";
                if (hasPayout)
                {
                    sb.AppendLine($"<color=#66FFAA><b>Stowed Cargo:</b> {MushProtocol.EscapeUnityRichText(bestPay.ItemSummary)} · Est. ~{bestPay.EstimatedGrossMinor / 100}cr at {MushProtocol.EscapeUnityRichText(bestPay.DestinationLabel)}</color>");
                }

                if (_surface.HopperLoadedTonnes > 0)
                {
                    if (_surfRecoverBtnBg != null)
                        _surfRecoverBtnBg.color = new Color(0.76f, 0.42f, 0.14f);
                    sb.AppendLine($"<color=#FFCC66><b>Rig Hopper:</b> {_surface.HopperLoadedTonnes}t — recover rig (+tv/{_surface.AddressedRigSlot} recover go) before undocking</color>");
                }
                else if (holdT > 0 || hasPayout)
                {
                    bool surfHullWrecked = _space != null && _space.IsHullWrecked;
                    bool surfDocking = _space != null && _space.IsDockingActive;
                    bool canReturnPlan = !surfHullWrecked && !surfDocking;
                    _surfReturnPortId = retPortId;
                    if (_surfReturnPortBtnLbl != null)
                        _surfReturnPortBtnLbl.text = surfHullWrecked
                            ? "HULL WRECKED"
                            : (surfDocking ? "DOCKING" : $"Return: {retPortId.ToUpperInvariant()}");
                    if (_surfReturnPortBtn != null)
                    {
                        _surfReturnPortBtn.gameObject.SetActive(true);
                        _surfReturnPortBtn.interactable = canReturnPlan;
                        var retImg = _surfReturnPortBtn.GetComponent<Image>();
                        if (retImg != null)
                            retImg.color = !canReturnPlan
                                ? new Color(0.28f, 0.16f, 0.18f)
                                : new Color(0.18f, 0.56f, 0.34f);
                    }
                    sb.AppendLine($"<color=#66FFAA><b>Return:</b> {MushProtocol.EscapeUnityRichText(retPortLabel)} (+ship/plan {MushProtocol.EscapeUnityRichText(retPortId)})</color>");
                }
            }
            for (int i = 0; i < _familyBtnLabels.Count && i < SurfaceFamilyNames.Length; i++)
            {
                if (_familyBtnLabels[i] == null) continue;
                string famUp = SurfaceFamilyNames[i].ToUpperInvariant();
                bool isQuestFam = !string.IsNullOrEmpty(recommendedFam) &&
                                  string.Equals(SurfaceFamilyNames[i], recommendedFam, StringComparison.OrdinalIgnoreCase);
                _familyBtnLabels[i].text = isQuestFam ? $"[Q] {famUp}" : famUp;
            }

            RefreshSurfacePipelineStrip(HasSurfaceQuestChecklist ? activeQuestMine : (QuestSurfaceMiningStatus?)null);
            sb.AppendLine($"<color=#FFEE77>{MushProtocol.EscapeUnityRichText(_surface.StatusSummaryLine)}</color>");
            if (!string.IsNullOrEmpty(_surface.ActiveRunSummary))
                sb.AppendLine($"<color=#66FFAA>[RUN] {MushProtocol.EscapeUnityRichText(_surface.ActiveRunSummary)}</color>");
            if (!string.IsNullOrEmpty(_surface.ActivePlanSummary))
                sb.AppendLine($"<color=#77DDFF>[PLAN] {MushProtocol.EscapeUnityRichText(_surface.ActivePlanSummary)}</color>");
            if (!string.IsNullOrEmpty(_surface.ActiveQueuedSummary))
                sb.AppendLine($"<color=#FFCC66>[QUEUED] {MushProtocol.EscapeUnityRichText(_surface.ActiveQueuedSummary)}</color>");
            if (!string.IsNullOrEmpty(_surface.PresenceLine))
                sb.AppendLine($"<color=#FFAA88>{MushProtocol.EscapeUnityRichText(_surface.PresenceLine)}</color>");
            var lines = _surface.RecentSiteLines;
            if (hasIncompleteQuestMine && lines.Count > 0)
            {
                string slug = (activeQuestMine.TargetOreSlug ?? string.Empty).ToLowerInvariant();
                string spaced = slug.Replace('_', ' ');
                string fam = (activeQuestMine.RecommendedFamily ?? string.Empty).ToLowerInvariant();
                var matchedIdx = new List<int>(3);
                for (int i = lines.Count - 1; i >= 0 && matchedIdx.Count < 3; i--)
                {
                    string low = (lines[i] ?? string.Empty).ToLowerInvariant();
                    if ((!string.IsNullOrEmpty(slug) && low.Contains(slug, StringComparison.Ordinal)) ||
                        (!string.IsNullOrEmpty(spaced) && low.Contains(spaced, StringComparison.Ordinal)) ||
                        (!string.IsNullOrEmpty(fam) && low.Contains(fam, StringComparison.Ordinal)))
                    {
                        matchedIdx.Add(i);
                    }
                }
                matchedIdx.Reverse();
                for (int m = 0; m < matchedIdx.Count; m++)
                {
                    sb.AppendLine("<color=#FFDD44><b>[QUEST]</b></color> " + MushProtocol.EscapeUnityRichText(lines[matchedIdx[m]]));
                }
                int remaining = 3 - matchedIdx.Count;
                if (remaining > 0)
                {
                    var otherIdx = new List<int>(remaining);
                    for (int i = lines.Count - 1; i >= 0 && otherIdx.Count < remaining; i--)
                    {
                        if (!matchedIdx.Contains(i))
                            otherIdx.Add(i);
                    }
                    otherIdx.Reverse();
                    for (int k = 0; k < otherIdx.Count; k++)
                        sb.AppendLine("• " + MushProtocol.EscapeUnityRichText(lines[otherIdx[k]]));
                }
            }
            else
            {
                for (int i = Mathf.Max(0, lines.Count - 3); i < lines.Count; i++)
                    sb.AppendLine("• " + MushProtocol.EscapeUnityRichText(lines[i]));
            }
            sb.Append("<color=#88CCFF>[WASD / LMB Terrain] Drive   [RMB + Scroll] Orbit   [G] Ground Chart</color>");
            _surfaceReadingsText.text = sb.ToString();
        }

        public bool TriggerSurfacePipelineNextStage()
        {
            if (_surfaceHudRoot == null || !_surfaceHudRoot.activeSelf) return false;
            string cmd = SurfacePipelineStageIndex switch
            {
                0 => "surface:scan",
                1 => "surface:sound",
                2 => "surface:mine",
                3 => "surface:recover",
                _ => !string.IsNullOrEmpty(_surfReturnPortId) ? $"+ship/plan {_surfReturnPortId}" : string.Empty
            };
            if (string.IsNullOrEmpty(cmd)) return false;
            OnCommandRequested?.Invoke(cmd);
            return true;
        }

        private void RefreshSurfacePipelineStrip(QuestSurfaceMiningStatus? qMine)
        {
            if (_surfPipeBtnImages.Count < 4 || _surface == null)
                return;

            bool scanDone;
            bool soundDone;
            bool drillDone;
            bool recoverDone;

            if (qMine.HasValue)
            {
                var q = qMine.Value;
                scanDone = q.ScanDone;
                soundDone = q.SoundDone;
                drillDone = q.MineDone;
                int holdOre = _tradeState != null ? _tradeState.GetHoldCommodityQuantity(q.TargetOreSlug) : 0;
                recoverDone = q.MineDone && holdOre > 0 && _surface.HopperLoadedTonnes <= 0;
            }
            else
            {
                bool hasReadings = _surface.RecentSiteLines != null && _surface.RecentSiteLines.Count > 0;
                bool hasSounded = false;
                if (_surface.RecentSiteLines != null)
                {
                    for (int i = 0; i < _surface.RecentSiteLines.Count; i++)
                    {
                        string l = _surface.RecentSiteLines[i] ?? string.Empty;
                        if (l.IndexOf("pocket", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            l.IndexOf("sound", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            l.IndexOf("vein", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            hasSounded = true;
                            break;
                        }
                    }
                }
                bool hopperHasOre = _surface.HopperLoadedTonnes > 0;
                scanDone = hasReadings || hopperHasOre;
                soundDone = hasSounded || hopperHasOre;
                drillDone = hopperHasOre;
                recoverDone = false;
            }

            int nextStage = !scanDone ? 0 : (!soundDone ? 1 : (!drillDone ? 2 : (!recoverDone ? 3 : 4)));
            SurfacePipelineStageIndex = nextStage;

            string[] baseLabels = { "1. SCAN", "2. SOUND", "3. DRILL", "4. RECOVER" };
            bool[] doneFlags = { scanDone, soundDone, drillDone, recoverDone };
            Color colDone = new Color(0.12f, 0.46f, 0.30f, 0.96f);
            Color colActive = new Color(0.74f, 0.52f, 0.10f, 0.98f);
            Color colRecoverUrgent = new Color(0.76f, 0.24f, 0.18f, 0.98f);
            Color colPending = new Color(0.10f, 0.18f, 0.26f, 0.90f);

            var snapParts = new List<string>(4);
            for (int i = 0; i < 4; i++)
            {
                bool isDone = doneFlags[i];
                bool isNext = i == nextStage;
                string prefix = isDone ? "✓ " : (isNext ? "▸ " : "");
                string txt = prefix + baseLabels[i];
                if (_surfPipeBtnLabels[i] != null)
                    _surfPipeBtnLabels[i].text = txt;
                if (_surfPipeBtnImages[i] != null)
                {
                    _surfPipeBtnImages[i].color = isDone
                        ? colDone
                        : (isNext
                            ? (i == 3 ? colRecoverUrgent : colActive)
                            : colPending);
                }
                snapParts.Add(txt);
            }
            SurfacePipelineSnapshot = string.Join(" -> ", snapParts);
        }

        // ---- DIEGETIC OOC SIMULATOR SELECTOR CONSOLE MODAL (PURE LIVE MUSHD VERBS) ----

        private void BuildArenaLobbyModal(Transform parent)
        {
            _recentReplayPills.Clear();
            _arenaLobbyModal = CreatePanel(parent, "OocArenaLobbyModal", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-470f, -404f), new Vector2(470f, 404f), new Color(0.04f, 0.07f, 0.12f, 0.99f));
            var lobbyHdrBar = CreatePanel(_arenaLobbyModal.transform, "ArenaLobbyHeaderChrome", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -60f), new Vector2(-8f, -4f), new Color(0.06f, 0.12f, 0.20f, 0.96f));
            TacSimUiTheme.ApplyHeaderChrome(lobbyHdrBar.GetComponent<Image>(), new Color(0.06f, 0.12f, 0.20f, 0.96f), new Color(0.32f, 0.88f, 1f));

            _arenaLobbyTitleText = CreateTxt(_arenaLobbyModal.transform, "OOC SIMULATOR SELECTOR CONSOLE — RED vs BLUE", 19, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.58f, 0.48f));
            SetRect(_arenaLobbyTitleText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(20f, -40f), new Vector2(-130f, -6f));

            _arenaLobbyRelayText = CreateTxt(_arenaLobbyModal.transform, "Hull-isolated combat simulation & Co-op Async Tournaments", 11, FontStyle.Italic, TextAnchor.MiddleLeft, new Color(0.64f, 0.86f, 0.96f));
            _arenaLobbyRelayText.supportRichText = true;
            SetRect(_arenaLobbyRelayText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(20f, -58f), new Vector2(-130f, -38f));

            var closeBtn = CreateBtn(_arenaLobbyModal.transform, "CLOSE [ESC]", new Color(0.42f, 0.16f, 0.18f), () => _arenaLobbyModal.SetActive(false));
            SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-120f, -44f), new Vector2(-16f, -10f));

            // Row 0 (Wave 196): 1-Click Async Sim Tournament Drills (works instantly from Engineering while in transit!)
            _arenaLobbyDrillButtons.Clear();
            var drillRow = CreateRow(_arenaLobbyModal.transform, "AsyncTournamentDrillsRow", -102f, -64f);
            _arenaLobbyDrillButtons.Add(CreateBtn(drillRow, "DRILL: GUNNERY (1v3)", new Color(0.16f, 0.46f, 0.56f), () => LaunchTournamentDrill("gunnery")));
            _arenaLobbyDrillButtons.Add(CreateBtn(drillRow, "DRILL: GAUNTLET (1v2)", new Color(0.20f, 0.42f, 0.58f), () => LaunchTournamentDrill("gauntlet")));
            _arenaLobbyDrillButtons.Add(CreateBtn(drillRow, "DRILL: HOLD FORD (2v2)", new Color(0.42f, 0.34f, 0.14f), () => LaunchTournamentDrill("ford_hold")));
            _arenaLobbyDrillButtons.Add(CreateBtn(drillRow, "DRILL: BIPED DUEL (1v1)", new Color(0.28f, 0.44f, 0.28f), () => LaunchTournamentDrill("biped_duel")));
            CreateBtn(drillRow, "LEADERBOARD", new Color(0.24f, 0.28f, 0.42f), () => OnCommandRequested?.Invoke("sim tournament"));

            // Row 0b (Wave 205): Onboard Sim Career Medal Cabinet & 1-Click Next Recommended Drill CTA
            _arenaLobbyCareerBar = CreatePanel(_arenaLobbyModal.transform, "LobbySimCareerCabinetBar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(20f, -140f), new Vector2(-20f, -106f), new Color(0.06f, 0.11f, 0.18f, 0.96f));
            CreatePanel(_arenaLobbyCareerBar.transform, "CareerAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 0f), new Color(0.35f, 0.92f, 1.0f, 0.95f));
            _arenaLobbyCareerText = CreateTxt(_arenaLobbyCareerBar.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.88f, 0.96f, 1f));
            _arenaLobbyCareerText.supportRichText = true;
            SetRect(_arenaLobbyCareerText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(-276f, -2f));
            _arenaLobbyRecommendedBtn = CreateBtn(_arenaLobbyCareerBar.transform, "Launch Next Drill", new Color(0.48f, 0.36f, 0.12f), () =>
            {
                if (!string.IsNullOrEmpty(_recommendedDrillId))
                    LaunchTournamentDrill(_recommendedDrillId);
            });
            SetRect(_arenaLobbyRecommendedBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-268f, 4f), new Vector2(-8f, -4f));
            _arenaLobbyRecommendedBtnLabel = _arenaLobbyRecommendedBtn.GetComponentInChildren<Text>();
            if (_arenaLobbyRecommendedBtnLabel != null) _arenaLobbyRecommendedBtnLabel.fontSize = 11;
            _arenaLobbyCareerBar.SetActive(false);

            // Async Tournament Filterable Leaderboard Card (Wave 197)
            _tournamentFilterTabs.Clear();
            var tourBox = CreatePanel(_arenaLobbyModal.transform, "AsyncTournamentBoardBox", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(20f, -262f), new Vector2(-20f, -144f), new Color(0.05f, 0.09f, 0.14f, 0.96f));
            CreatePanel(tourBox.transform, "TourAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 0f), new Color(1.0f, 0.76f, 0.24f, 0.95f));
            var tabBar = CreatePanel(tourBox.transform, "TournamentFilterTabRow", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -30f), new Vector2(-10f, -4f), Color.clear);
            var tabHlg = tabBar.AddComponent<HorizontalLayoutGroup>();
            tabHlg.spacing = 6f;
            tabHlg.childControlWidth = true;
            tabHlg.childControlHeight = true;
            tabHlg.childForceExpandWidth = true;
            (string id, string label)[] tourTabs =
            {
                (string.Empty, "ALL LEADERS"),
                ("gunnery", "GUNNERY"),
                ("gauntlet", "GAUNTLET"),
                ("ford_hold", "HOLD FORD"),
                ("biped_duel", "BIPED DUEL")
            };
            for (int t = 0; t < tourTabs.Length; t++)
            {
                string filterId = tourTabs[t].id;
                var tb = CreateBtn(tabBar.transform, tourTabs[t].label, new Color(0.14f, 0.22f, 0.34f), () => SelectTournamentLeaderboardFilter(filterId));
                var tLbl = tb.GetComponentInChildren<Text>();
                if (tLbl != null) tLbl.fontSize = 10;
                _tournamentFilterTabs.Add((filterId, tb.GetComponent<Image>()));
            }
            _tournamentScopeBtn = CreateBtn(tabBar.transform, "SCOPE: All Hulls", new Color(0.16f, 0.30f, 0.38f), CycleTournamentScopeFilter);
            _tournamentScopeBtnLabel = _tournamentScopeBtn.GetComponentInChildren<Text>();
            if (_tournamentScopeBtnLabel != null) _tournamentScopeBtnLabel.fontSize = 10;
            _arenaLobbyTournamentText = CreateTxt(tourBox.transform, "<color=#FFCC55><b>ASYNC TOURNAMENTS:</b></color> Launch any standardized drill above — deterministic ledger digests rank across all vessels.", 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.94f, 1f));
            _arenaLobbyTournamentText.supportRichText = true;
            SetRect(_arenaLobbyTournamentText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 6f), new Vector2(-10f, -34f));

            // Row 1: Claim Team Slot (`SIM TEAM red|blue`)
            var teamRow = CreateRow(_arenaLobbyModal.transform, "TeamRow", -308f, -268f);
            var redBtn = CreateBtn(teamRow, "CLAIM RED TEAM SLOT (SIM TEAM RED)", new Color(0.68f, 0.18f, 0.18f), () =>
            {
                if (_arena != null) _arena.SelectedLobbyTeam = "red";
                RefreshLobbySelectionHighlights();
                OnCommandRequested?.Invoke("sim team red");
            });
            var blueBtn = CreateBtn(teamRow, "CLAIM BLUE TEAM SLOT (SIM TEAM BLUE)", new Color(0.16f, 0.42f, 0.78f), () =>
            {
                if (_arena != null) _arena.SelectedLobbyTeam = "blue";
                RefreshLobbySelectionHighlights();
                OnCommandRequested?.Invoke("sim team blue");
            });
            _teamBtnImages.Add(redBtn.GetComponent<Image>());
            _teamBtnImages.Add(blueBtn.GetComponent<Image>());

            // Row 2: Select Unit Chassis (`SIM UNIT <type>`)
            var unitRow = CreateRow(_arenaLobbyModal.transform, "UnitRow", -356f, -314f);
            (string id, string label)[] units =
            {
                ("line_tank", "Line Tank"),
                ("line_tank_laser", "Laser Tank"),
                ("heavy_mk1", "Heavy Mk1"),
                ("biped_mk1", "Biped Mk1"),
                ("biped_mk2", "Biped Mk2"),
                ("scout_mk1", "Scout Mk1")
            };
            for (int i = 0; i < units.Length; i++)
            {
                string uId = units[i].id;
                var ub = CreateBtn(unitRow, units[i].label, new Color(0.14f, 0.25f, 0.36f), () =>
                {
                    if (_arena != null) _arena.SelectedLobbyUnit = uId;
                    RefreshLobbySelectionHighlights();
                    OnCommandRequested?.Invoke($"sim unit {uId}");
                });
                _unitBtnImages.Add(ub.GetComponent<Image>());
            }

            // Chassis Tactical Dossier Strip (authentic specs from crates/tacsim/content/units/*.json)
            var specCard = CreatePanel(_arenaLobbyModal.transform, "LobbyChassisSpecCard", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(20f, -402f), new Vector2(-20f, -362f), new Color(0.05f, 0.10f, 0.16f, 0.96f));
            CreatePanel(specCard.transform, "SpecAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 0f), new Color(0.32f, 0.88f, 1.0f, 0.95f));
            _arenaLobbyChassisSpecText = CreateTxt(specCard.transform, ResolveChassisTacticalSpecs("line_tank"), 12, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.84f, 0.94f, 1f));
            _arenaLobbyChassisSpecText.supportRichText = true;
            SetRect(_arenaLobbyChassisSpecText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(-10f, -2f));

            // Row 3: AI Wingman Fill (`SIM AI <n>`)
            // Visual order: 1v1, 2v2, 3v3 (shown on 3v3 ship bays), 4v4, 6v6; list indices stay [1, 2, 4, 6, 3].
            var aiRow = CreateRow(_arenaLobbyModal.transform, "AiFillRow", -450f, -408f);
            (int count, string label)[] aiFills =
            {
                (1, "SIM AI 1 (1v1)"),
                (2, "SIM AI 2 (2v2)"),
                (3, "SIM AI 3 (3v3)"),
                (4, "SIM AI 4 (4v4)"),
                (6, "SIM AI 6 (6v6 FULL)")
            };
            Button aiThreeBtn = null;
            for (int i = 0; i < aiFills.Length; i++)
            {
                int n = aiFills[i].count;
                var ab = CreateBtn(aiRow, aiFills[i].label, new Color(0.14f, 0.25f, 0.36f), () =>
                {
                    if (_arena != null) _arena.SelectedLobbyAiCount = n;
                    RefreshLobbySelectionHighlights();
                    OnCommandRequested?.Invoke($"sim ai {n}");
                });
                if (n == 3)
                {
                    aiThreeBtn = ab;
                }
                else
                {
                    _aiFillButtons.Add(ab);
                    _aiFillBtnImages.Add(ab.GetComponent<Image>());
                }
            }
            if (aiThreeBtn != null)
            {
                _aiFillButtons.Add(aiThreeBtn);
                _aiFillBtnImages.Add(aiThreeBtn.GetComponent<Image>());
            }
            var mindCycleBtn = CreateBtn(aiRow, "AI MIND: LINE", new Color(0.20f, 0.30f, 0.44f), () =>
            {
                _selectedLobbyAiMindIdx = (_selectedLobbyAiMindIdx + 1) % TacSimGroundCombatTactics.SimDoctrineProfiles.Length;
                string prof = TacSimGroundCombatTactics.SimDoctrineProfiles[_selectedLobbyAiMindIdx];
                if (_lobbyAiMindCycleLabel != null)
                    _lobbyAiMindCycleLabel.text = $"AI MIND: {prof.ToUpperInvariant()}";
                OnCommandRequested?.Invoke(TacSimGroundCombatTactics.BuildSimMindProfileCommand(prof, forAiFill: true));
            });
            _lobbyAiMindCycleLabel = mindCycleBtn.GetComponentInChildren<Text>();
            _lobbyOwnMindCycleBtn = CreateBtn(aiRow, "MY MIND: DEFAULT", new Color(0.18f, 0.32f, 0.38f), () =>
            {
                var profs = TacSimGroundCombatTactics.SimDoctrineProfiles;
                _selectedLobbyOwnMindIdx++;
                if (_selectedLobbyOwnMindIdx >= profs.Length)
                {
                    _selectedLobbyOwnMindIdx = -1;
                    if (_lobbyOwnMindCycleLabel != null)
                        _lobbyOwnMindCycleLabel.text = "MY MIND: DEFAULT";
                    OnCommandRequested?.Invoke(TacSimGroundCombatTactics.BuildSimMindProfileCommand("none", forAiFill: false));
                }
                else
                {
                    string prof = profs[_selectedLobbyOwnMindIdx];
                    if (_lobbyOwnMindCycleLabel != null)
                        _lobbyOwnMindCycleLabel.text = $"MY MIND: {prof.ToUpperInvariant()}";
                    OnCommandRequested?.Invoke(TacSimGroundCombatTactics.BuildSimMindProfileCommand(prof, forAiFill: false));
                }
            });
            _lobbyOwnMindCycleLabel = _lobbyOwnMindCycleBtn.GetComponentInChildren<Text>();

            // Row 4: Match Rule (`SIM MODE skirmish|hold`)
            _modeButtons.Clear();
            var modeRow = CreateRow(_arenaLobbyModal.transform, "ModeRow", -496f, -456f);
            (string mode, string label)[] modes =
            {
                ("skirmish", "SIM MODE SKIRMISH (ELIMINATION)"),
                ("hold", "SIM MODE HOLD (OBJECTIVE ZONE)")
            };
            for (int i = 0; i < modes.Length; i++)
            {
                string md = modes[i].mode;
                var mdb = CreateBtn(modeRow, modes[i].label, new Color(0.14f, 0.25f, 0.36f), () =>
                {
                    if (IsLobbyLaunchBlocked()) return;
                    if (_arena != null) _arena.SelectedLobbyMode = md;
                    RefreshLobbySelectionHighlights();
                    OnCommandRequested?.Invoke($"sim mode {md}");
                });
                _modeButtons.Add(mdb);
                _modeBtnImages.Add(mdb.GetComponent<Image>());
            }

            // Row 4b: 1-Click Quick Match Presets & AI Core Class Cap (`sim ai class 0|I|II|III`)
            _lobbyQuickPresets.Clear();
            _aiClassButtons.Clear();
            var quickRow = CreateRow(_arenaLobbyModal.transform, "LobbyQuickPresetsRow", -536f, -502f);
            (int rawCount, string mode, string label, Color bg)[] quickSpecs =
            {
                (1, "skirmish", "1v1 DUEL", new Color(0.22f, 0.34f, 0.46f)),
                (4, "skirmish", "4v4 SKIRMISH", new Color(0.24f, 0.40f, 0.38f)),
                (6, "hold", "6v6 HOLD", new Color(0.46f, 0.32f, 0.14f))
            };
            for (int q = 0; q < quickSpecs.Length; q++)
            {
                int qCount = quickSpecs[q].rawCount;
                string qMode = quickSpecs[q].mode;
                string qDef = quickSpecs[q].label;
                var qb = CreateBtn(quickRow, qDef, quickSpecs[q].bg, () => ApplyLobbyQuickPreset(qCount, qMode));
                _lobbyQuickPresets.Add((qb, qb.GetComponentInChildren<Text>(), qCount, qMode, qDef));
            }
            string[] aiClassTiers = { "0", "I", "II", "III" };
            for (int c = 0; c < aiClassTiers.Length; c++)
            {
                int tierIdx = c;
                string tier = aiClassTiers[c];
                var cb = CreateBtn(quickRow, $"AI CLASS {tier}", new Color(0.16f, 0.24f, 0.34f), () =>
                {
                    if (IsLobbyLaunchBlocked()) return;
                    _selectedLobbyAiClassIdx = tierIdx;
                    HighlightPillGroup(_aiClassBtnImages, _selectedLobbyAiClassIdx, new Color(0.24f, 0.62f, 0.84f));
                    OnCommandRequested?.Invoke(TacSimGroundCombatTactics.BuildSimAiClassCommand(tier));
                });
                _aiClassButtons.Add(cb);
                _aiClassBtnImages.Add(cb.GetComponent<Image>());
            }

            // Live Centre / Bay Status, Ready Checklist & Claimed Slots Readout
            _arenaLobbySummaryText = CreateTxt(_arenaLobbyModal.transform, "", 12, FontStyle.Normal, TextAnchor.MiddleCenter, new Color(0.86f, 0.94f, 1f));
            _arenaLobbySummaryText.supportRichText = true;
            SetRect(_arenaLobbySummaryText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(20f, -578f), new Vector2(-20f, -542f));

            _arenaLobbyLiveRosterText = CreateTxt(_arenaLobbyModal.transform, DefaultLobbyRosterHint, 12, FontStyle.Normal, TextAnchor.MiddleCenter, new Color(0.68f, 0.90f, 0.84f));
            _arenaLobbyLiveRosterText.supportRichText = true;
            SetRect(_arenaLobbyLiveRosterText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(20f, -624f), new Vector2(-20f, -580f));

            // Row 5: Start Boarding & Enter Pod Bays (adapts cleanly for Onboard Ship Engineering vs OOC Centre)
            var startRow = CreateRow(_arenaLobbyModal.transform, "SimStartAndBayRow", -676f, -630f);
            _arenaLobbyStartBtn = CreateBtn(startRow, "OPEN PODS (SIM START)", new Color(0.16f, 0.54f, 0.36f), () =>
            {
                if (IsLobbyLaunchBlocked())
                    return;
                if (_arena != null && _arena.IsShipSimBay)
                    _arenaLobbyModal.SetActive(false);
                OnCommandRequested?.Invoke("sim start");
            });
            _arenaLobbyStartBtnLabel = _arenaLobbyStartBtn.GetComponentInChildren<Text>();
            _arenaLobbyRangeButton = CreateBtn(startRow, "TARGET RANGE (3 TARGETS)", new Color(0.48f, 0.36f, 0.14f), () =>
            {
                if (IsLobbyLaunchBlocked())
                    return;
                _arenaLobbyModal.SetActive(false);
                OnCommandRequested?.Invoke("sim range 3");
                OnCommandRequested?.Invoke("sim start");
            });
            _arenaLobbyRangeBtn = _arenaLobbyRangeButton.gameObject;
            _arenaLobbyRangeBtn.SetActive(false);
            _arenaLobbyWalkRedBtn = CreateBtn(startRow, "WALK TO RED BAY", new Color(0.56f, 0.18f, 0.20f), () =>
            {
                _arenaLobbyModal.SetActive(false);
                OnCommandRequested?.Invoke("red");
            }).gameObject;
            _arenaLobbyWalkBlueBtn = CreateBtn(startRow, "WALK TO BLUE BAY", new Color(0.16f, 0.38f, 0.68f), () =>
            {
                _arenaLobbyModal.SetActive(false);
                OnCommandRequested?.Invoke("blue");
            }).gameObject;
            _arenaLobbyBoardBtn = CreateBtn(startRow, "BOARD POD (BOARD)", new Color(0.52f, 0.34f, 0.12f), () =>
            {
                _arenaLobbyModal.SetActive(false);
                OnCommandRequested?.Invoke("board");
            }).gameObject;

            // Row 6: Centre / Bay Management, Match History, Debrief & Return IC
            var mgmtRow = CreateRow(_arenaLobbyModal.transform, "SimMgmtRow", -726f, -682f);
            CreateBtn(mgmtRow, "STATUS", new Color(0.16f, 0.28f, 0.40f), () => OnCommandRequested?.Invoke("sim status"));
            CreateBtn(mgmtRow, "HISTORY", new Color(0.24f, 0.36f, 0.48f), () => OnCommandRequested?.Invoke("sim history"));
            CreateBtn(mgmtRow, "DEBRIEF", new Color(0.22f, 0.38f, 0.44f), () => OnCommandRequested?.Invoke("sim report"));
            CreateBtn(mgmtRow, "LEAVE", new Color(0.38f, 0.24f, 0.20f), () => OnCommandRequested?.Invoke("sim leave"));
            CreateBtn(mgmtRow, "CONCEDE", new Color(0.44f, 0.26f, 0.14f), () => OnCommandRequested?.Invoke("sim concede"));
            CreateBtn(mgmtRow, "ABORT", new Color(0.46f, 0.18f, 0.20f), () => OnCommandRequested?.Invoke("sim abort"));
            _arenaLobbyReturnIcBtn = CreateBtn(mgmtRow, "RETURN IC (+ic)", new Color(0.16f, 0.40f, 0.36f), () =>
            {
                _arenaLobbyModal.SetActive(false);
                OnCommandRequested?.Invoke("+ic");
            }).gameObject;

            // Row 7: Pooled Quick-Launch 3D Match Replay Pills (populated from authoritative `SIM HISTORY` lines)
            _arenaLobbyReplayBox = CreatePanel(_arenaLobbyModal.transform, "LobbyRecentReplaysBox", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(20f, -786f), new Vector2(-20f, -734f), new Color(0.05f, 0.08f, 0.13f, 0.94f));
            var rLbl = CreateTxt(_arenaLobbyReplayBox.transform, "RECENT 3D REPLAYS:", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1.0f, 0.80f, 0.36f));
            SetRect(rLbl.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(10f, 4f), new Vector2(148f, -4f));

            _arenaLobbyReplayHintText = CreateTxt(_arenaLobbyReplayBox.transform, "Click MATCH HISTORY above to load clickable 3D Replay Theater buttons.", 11, FontStyle.Italic, TextAnchor.MiddleLeft, new Color(0.64f, 0.78f, 0.88f));
            SetRect(_arenaLobbyReplayHintText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(154f, 4f), new Vector2(-10f, -4f));

            var replayBtnsRow = CreatePanel(_arenaLobbyReplayBox.transform, "RecentReplayPillsRow", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(154f, 7f), new Vector2(-10f, -7f), Color.clear);
            var rpHlg = replayBtnsRow.AddComponent<HorizontalLayoutGroup>();
            rpHlg.spacing = 6f;
            rpHlg.childControlWidth = true;
            rpHlg.childControlHeight = true;
            rpHlg.childForceExpandWidth = true;

            for (int r = 0; r < MaxRecentReplayPills; r++)
            {
                int capturedIdx = r;
                var pill = new PooledReplayPill();
                var btn = CreateBtn(replayBtnsRow.transform, string.Empty, new Color(0.24f, 0.34f, 0.48f), () => HandleRecentReplayPillClick(capturedIdx));
                pill.Root = btn.gameObject;
                pill.Button = btn;
                pill.Label = btn.GetComponentInChildren<Text>();
                if (pill.Label != null) pill.Label.fontSize = 11;
                pill.Root.SetActive(false);
                _recentReplayPills.Add(pill);
            }

            // Row 7b (Wave 200): Onboard Engineering Sim After-Action Debrief, PB Badge & 1-Click Rematch / Next Drill
            _arenaLobbyDebriefBox = CreatePanel(_arenaLobbyModal.transform, "LobbyShipSimDebriefBox", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(20f, -792f), new Vector2(-20f, -732f), new Color(0.06f, 0.11f, 0.17f, 0.97f));
            var debriefAccentGo = CreatePanel(_arenaLobbyDebriefBox.transform, "DebriefAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(4f, 0f), new Color(1.0f, 0.80f, 0.28f, 0.98f));
            _arenaLobbyDebriefAccent = debriefAccentGo.GetComponent<Image>();
            _arenaLobbyDebriefText = CreateTxt(_arenaLobbyDebriefBox.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.90f, 0.96f, 1f));
            _arenaLobbyDebriefText.supportRichText = true;
            SetRect(_arenaLobbyDebriefText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(12f, 4f), new Vector2(-436f, -4f));

            var debriefBtns = CreatePanel(_arenaLobbyDebriefBox.transform, "DebriefActionButtons", new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-428f, 10f), new Vector2(-10f, -10f), Color.clear);
            var dbHlg = debriefBtns.AddComponent<HorizontalLayoutGroup>();
            dbHlg.spacing = 5f;
            dbHlg.childControlWidth = true;
            dbHlg.childControlHeight = true;
            dbHlg.childForceExpandWidth = true;
            _arenaLobbyReflyBtn = CreateBtn(debriefBtns.transform, "RE-FLY DRILL", new Color(0.16f, 0.48f, 0.58f), () =>
            {
                if (_arena?.LastShipSimDebrief != null)
                    LaunchTournamentDrill(_arena.LastShipSimDebrief.DrillId);
            });
            var reflyLbl = _arenaLobbyReflyBtn.GetComponentInChildren<Text>();
            if (reflyLbl != null) reflyLbl.fontSize = 10;

            _arenaLobbyNextDrillBtn = CreateBtn(debriefBtns.transform, "NEXT DRILL", new Color(0.46f, 0.34f, 0.12f), () =>
            {
                if (_arena?.LastShipSimDebrief != null && !string.IsNullOrEmpty(_arena.LastShipSimDebrief.NextDrillId))
                    LaunchTournamentDrill(_arena.LastShipSimDebrief.NextDrillId);
            });
            _arenaLobbyNextDrillLabel = _arenaLobbyNextDrillBtn.GetComponentInChildren<Text>();
            if (_arenaLobbyNextDrillLabel != null) _arenaLobbyNextDrillLabel.fontSize = 10;

            _arenaLobbyCopyReceiptBtn = CreateBtn(debriefBtns.transform, "COPY RECEIPT", new Color(0.18f, 0.30f, 0.46f), CopyLastSimReceiptToClipboard);
            _arenaLobbyCopyReceiptLabel = _arenaLobbyCopyReceiptBtn.GetComponentInChildren<Text>();
            if (_arenaLobbyCopyReceiptLabel != null) _arenaLobbyCopyReceiptLabel.fontSize = 10;

            _arenaLobbyShareReceiptBtn = CreateBtn(debriefBtns.transform, "SHARE", new Color(0.20f, 0.40f, 0.32f), ShareLastSimReceiptToChat);
            var shareLbl = _arenaLobbyShareReceiptBtn.GetComponentInChildren<Text>();
            if (shareLbl != null) shareLbl.fontSize = 10;
            _arenaLobbyDebriefBox.SetActive(false);

            _arenaLobbyModal.SetActive(false);
        }

        private bool IsLobbyShipHullWrecked() =>
            _arena != null && _arena.IsShipSimBay && _space != null && _space.IsHullWrecked;

        private bool IsLobbyLaunchBlocked() =>
            (_arena != null && string.Equals(_arena.LiveLobbyMatchState, "running", StringComparison.OrdinalIgnoreCase)) ||
            IsLobbyShipHullWrecked();

        private void LaunchTournamentDrill(string drillSlug)
        {
            if (string.IsNullOrWhiteSpace(drillSlug)) return;
            if (IsLobbyLaunchBlocked()) return;
            if (_arenaLobbyModal != null) _arenaLobbyModal.SetActive(false);
            OnCommandRequested?.Invoke($"sim drill {drillSlug}");
        }

        public enum TournamentBoardScope
        {
            All = 0,
            ThisHull = 1,
            MyBest = 2
        }

        public string SelectedTournamentFilter => _selectedTournamentFilter;
        public TournamentBoardScope SelectedTournamentScope => _selectedTournamentScope;
        public string TournamentScopeButtonLabelForTests => _tournamentScopeBtnLabel != null ? _tournamentScopeBtnLabel.text : string.Empty;
        public string TournamentLeaderboardSnapshot => _arenaLobbyTournamentText != null ? _arenaLobbyTournamentText.text : string.Empty;

        public void SelectTournamentLeaderboardFilter(string drillId)
        {
            _selectedTournamentFilter = drillId ?? string.Empty;
            RefreshTournamentLeaderboardDisplay();
        }

        public void SelectTournamentScopeFilter(TournamentBoardScope scope)
        {
            _selectedTournamentScope = scope;
            RefreshTournamentLeaderboardDisplay();
        }

        public void CycleTournamentScopeFilter()
        {
            _selectedTournamentScope = _selectedTournamentScope switch
            {
                TournamentBoardScope.All => TournamentBoardScope.ThisHull,
                TournamentBoardScope.ThisHull => TournamentBoardScope.MyBest,
                _ => TournamentBoardScope.All
            };
            RefreshTournamentLeaderboardDisplay();
        }

        public void ClickTournamentScopeForTests() => _tournamentScopeBtn?.onClick.Invoke();

        /// <summary>
        /// Wave 216: Formats a run's elapsed time against drill PAR target (`-X.Xs vs PAR`, `+X.Xs vs PAR`, or `ON PAR`).
        /// </summary>
        public static string FormatSimSplitPaceDelta(long elapsedMs, int targetSeconds)
        {
            if (targetSeconds <= 0 || elapsedMs <= 0) return string.Empty;
            long deltaMs = elapsedMs - targetSeconds * 1000L;
            if (Math.Abs(deltaMs) < 50L) return "ON PAR";
            double absSec = Math.Abs(deltaMs) / 1000.0;
            string sign = deltaMs < 0 ? "-" : "+";
            return string.Format(CultureInfo.InvariantCulture, "{0}{1:0.0}s vs PAR", sign, absSec);
        }

        /// <summary>
        /// Wave 216: Formats a pilot's score delta against the current drill #1 leader.
        /// </summary>
        public static string FormatSimLeaderGap(int myScore, int leaderScore)
        {
            if (myScore <= 0 || leaderScore <= 0) return string.Empty;
            if (myScore > leaderScore) return "Leads #1";
            if (myScore == leaderScore) return "Tied #1";
            return string.Format(CultureInfo.InvariantCulture, "-{0} to #1", leaderScore - myScore);
        }

        /// <summary>
        /// Wave 216: Filters tournament leaderboard rows by active scope (`All`, `ThisHull`, `MyBest`).
        /// </summary>
        public static List<TacSimTournamentRow> FilterTournamentRows(
            IReadOnlyList<TacSimTournamentRow> rows,
            TournamentBoardScope scope,
            string activeHullName,
            int myBestRank,
            int myBestScore)
        {
            var result = new List<TacSimTournamentRow>();
            if (rows == null || rows.Count == 0) return result;
            if (scope == TournamentBoardScope.All)
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    if (rows[i] != null) result.Add(rows[i]);
                }
                return result;
            }
            string hullNeedle = (activeHullName ?? string.Empty).Trim();
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row == null) continue;
                if (scope == TournamentBoardScope.ThisHull)
                {
                    if (!string.IsNullOrEmpty(hullNeedle) &&
                        !string.IsNullOrEmpty(row.HullName) &&
                        (string.Equals(row.HullName.Trim(), hullNeedle, StringComparison.OrdinalIgnoreCase) ||
                         row.HullName.IndexOf(hullNeedle, StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        result.Add(row);
                    }
                }
                else if (scope == TournamentBoardScope.MyBest)
                {
                    bool matchesRank = myBestRank > 0 && row.Rank == myBestRank;
                    bool matchesScore = myBestScore > 0 && row.Score == myBestScore;
                    if (matchesRank || matchesScore)
                        result.Add(row);
                }
            }
            return result;
        }

        private static string FormatTournamentScopeLabel(TournamentBoardScope scope)
        {
            return scope switch
            {
                TournamentBoardScope.ThisHull => "This Hull",
                TournamentBoardScope.MyBest => "My Best",
                _ => "All Hulls"
            };
        }

        public sealed class ShipSimCareerSummary
        {
            public int TotalDrills;
            public int ClearedDrills;
            public int AceCount;
            public int GoldCount;
            public int SilverCount;
            public int BronzeCount;
            public int CareerScore;
            public bool AllAce;
            public string RecommendedDrillId = string.Empty;
            public string RecommendedDrillTitle = string.Empty;
            public string RecommendedReason = string.Empty;
            public string RecommendedNextMedal = string.Empty;
            public string RecommendedActionLabel = string.Empty;
            public string MedalTallyText = string.Empty;
            public string PlainSummaryText = string.Empty;
        }

        public static string ClassifyShipSimMedal(int score, string explicitMedal)
        {
            if (!string.IsNullOrWhiteSpace(explicitMedal))
            {
                string trimmed = explicitMedal.Trim();
                if (string.Equals(trimmed, "Ace", StringComparison.OrdinalIgnoreCase)) return "Ace";
                if (string.Equals(trimmed, "Gold", StringComparison.OrdinalIgnoreCase)) return "Gold";
                if (string.Equals(trimmed, "Silver", StringComparison.OrdinalIgnoreCase)) return "Silver";
                if (string.Equals(trimmed, "Bronze", StringComparison.OrdinalIgnoreCase)) return "Bronze";
            }
            if (score >= 10500) return "Ace";
            if (score >= 9000) return "Gold";
            if (score >= 7500) return "Silver";
            if (score > 0) return "Bronze";
            return "None";
        }

        private static int MedalTierRank(string medal)
        {
            if (string.Equals(medal, "Ace", StringComparison.Ordinal)) return 4;
            if (string.Equals(medal, "Gold", StringComparison.Ordinal)) return 3;
            if (string.Equals(medal, "Silver", StringComparison.Ordinal)) return 2;
            if (string.Equals(medal, "Bronze", StringComparison.Ordinal)) return 1;
            return 0;
        }

        private static string NextMedalForTier(string medal)
        {
            if (string.Equals(medal, "Bronze", StringComparison.Ordinal)) return "Silver";
            if (string.Equals(medal, "Silver", StringComparison.Ordinal)) return "Gold";
            if (string.Equals(medal, "Gold", StringComparison.Ordinal)) return "Ace";
            return "Ace";
        }

        /// <summary>
        /// Wave 205: Computes the pilot's onboard simulator medal cabinet and deterministic
        /// next recommended drill (first uncleared drill -> lowest medal tier upgrade -> lowest-score Ace defense).
        /// </summary>
        public static ShipSimCareerSummary ComputeShipSimCareerSummary(IReadOnlyList<TacSimTournamentDrill> drills)
        {
            if (drills == null || drills.Count == 0) return null;

            var summary = new ShipSimCareerSummary { TotalDrills = drills.Count };
            TacSimTournamentDrill firstUncleared = null;
            TacSimTournamentDrill upgradeTarget = null;
            int upgradeRank = int.MaxValue;
            int upgradeScore = int.MaxValue;
            string upgradeMedal = string.Empty;
            TacSimTournamentDrill defendTarget = null;
            int defendScore = int.MaxValue;

            for (int i = 0; i < drills.Count; i++)
            {
                var d = drills[i];
                if (d == null || string.IsNullOrWhiteSpace(d.Id)) continue;
                int score = Math.Max(0, d.MyBestScore);
                string medal = ClassifyShipSimMedal(score, d.MyBestMedal);
                int rank = MedalTierRank(medal);
                if (score > 0 || rank > 0)
                {
                    summary.ClearedDrills++;
                    summary.CareerScore += score;
                    if (rank == 4) summary.AceCount++;
                    else if (rank == 3) summary.GoldCount++;
                    else if (rank == 2) summary.SilverCount++;
                    else if (rank == 1) summary.BronzeCount++;

                    if (rank < 4)
                    {
                        if (upgradeTarget == null || rank < upgradeRank || (rank == upgradeRank && score < upgradeScore))
                        {
                            upgradeTarget = d;
                            upgradeRank = rank;
                            upgradeScore = score;
                            upgradeMedal = medal;
                        }
                    }
                    else if (defendTarget == null || score < defendScore)
                    {
                        defendTarget = d;
                        defendScore = score;
                    }
                }
                else if (firstUncleared == null)
                {
                    firstUncleared = d;
                }
            }

            summary.AllAce = summary.TotalDrills > 0 && summary.AceCount == summary.TotalDrills;
            var tallyParts = new List<string>(4);
            if (summary.AceCount > 0) tallyParts.Add($"{summary.AceCount} Ace");
            if (summary.GoldCount > 0) tallyParts.Add($"{summary.GoldCount} Gold");
            if (summary.SilverCount > 0) tallyParts.Add($"{summary.SilverCount} Silver");
            if (summary.BronzeCount > 0) tallyParts.Add($"{summary.BronzeCount} Bronze");
            summary.MedalTallyText = tallyParts.Count > 0 ? string.Join(" · ", tallyParts) : "No medals yet";

            if (firstUncleared != null)
            {
                string title = string.IsNullOrWhiteSpace(firstUncleared.Title) ? firstUncleared.Id : firstUncleared.Title;
                summary.RecommendedDrillId = firstUncleared.Id;
                summary.RecommendedDrillTitle = title;
                summary.RecommendedReason = "Next Uncleared";
                summary.RecommendedNextMedal = "Bronze";
                summary.RecommendedActionLabel = $"Launch Next: {title}";
            }
            else if (upgradeTarget != null)
            {
                string title = string.IsNullOrWhiteSpace(upgradeTarget.Title) ? upgradeTarget.Id : upgradeTarget.Title;
                string nextMedal = NextMedalForTier(upgradeMedal);
                summary.RecommendedDrillId = upgradeTarget.Id;
                summary.RecommendedDrillTitle = title;
                summary.RecommendedReason = $"Upgrade {upgradeMedal} -> {nextMedal}";
                summary.RecommendedNextMedal = nextMedal;
                summary.RecommendedActionLabel = $"Chase {nextMedal}: {title}";
            }
            else if (defendTarget != null)
            {
                string title = string.IsNullOrWhiteSpace(defendTarget.Title) ? defendTarget.Id : defendTarget.Title;
                summary.RecommendedDrillId = defendTarget.Id;
                summary.RecommendedDrillTitle = title;
                summary.RecommendedReason = "All Ace · Defend";
                summary.RecommendedNextMedal = "Ace";
                summary.RecommendedActionLabel = $"Defend Ace: {title}";
            }

            summary.PlainSummaryText = summary.ClearedDrills > 0
                ? $"{summary.ClearedDrills}/{summary.TotalDrills} Cleared · {summary.MedalTallyText} · {summary.CareerScore} pts"
                : $"0/{summary.TotalDrills} Cleared · Run your first transit drill";
            return summary;
        }

        private void RefreshShipSimCareerBar()
        {
            if (_arenaLobbyCareerBar == null) return;
            var career = ComputeShipSimCareerSummary(_arena?.TournamentDrills);
            if (career == null)
            {
                _recommendedDrillId = string.Empty;
                _arenaLobbyCareerBar.SetActive(false);
                return;
            }

            _arenaLobbyCareerBar.SetActive(true);
            _recommendedDrillId = career.RecommendedDrillId ?? string.Empty;
            if (_arenaLobbyCareerText != null)
            {
                var medalRich = new List<string>(4);
                if (career.AceCount > 0) medalRich.Add($"<color=#55EEFF><b>{career.AceCount} Ace</b></color>");
                if (career.GoldCount > 0) medalRich.Add($"<color=#FFE066><b>{career.GoldCount} Gold</b></color>");
                if (career.SilverCount > 0) medalRich.Add($"<color=#D8E6F2><b>{career.SilverCount} Silver</b></color>");
                if (career.BronzeCount > 0) medalRich.Add($"<color=#E59A5C><b>{career.BronzeCount} Bronze</b></color>");
                string tallyPart = medalRich.Count > 0
                    ? string.Join(" · ", medalRich)
                    : "<color=#88AABB>No medals yet</color>";
                string scorePart = career.CareerScore > 0 ? $" · <color=#77FFAA><b>{career.CareerScore} pts</b></color>" : string.Empty;
                string headTag = career.AllAce
                    ? "<color=#55EEFF><b>★ ALL ACE CAREER:</b></color>"
                    : "<color=#FFCC55><b>SIM CAREER:</b></color>";
                _arenaLobbyCareerText.text = $"{headTag} <b>{career.ClearedDrills}/{career.TotalDrills} Cleared</b> · {tallyPart}{scorePart}";
            }

            if (_arenaLobbyRecommendedBtn != null)
            {
                bool hasRec = !string.IsNullOrEmpty(_recommendedDrillId);
                _arenaLobbyRecommendedBtn.gameObject.SetActive(hasRec);
                _arenaLobbyRecommendedBtn.interactable = hasRec && !IsLobbyLaunchBlocked();
                if (hasRec && _arenaLobbyRecommendedBtnLabel != null)
                    _arenaLobbyRecommendedBtnLabel.text = career.RecommendedActionLabel;
            }
        }

        private static string FormatMedalRichTag(string medal)
        {
            if (string.IsNullOrWhiteSpace(medal) || string.Equals(medal, "None", StringComparison.OrdinalIgnoreCase))
                return string.Empty;
            string clean = MushProtocol.EscapeUnityRichText(medal.Trim());
            string hex;
            if (string.Equals(clean, "Ace", StringComparison.OrdinalIgnoreCase)) hex = "#55EEFF";
            else if (string.Equals(clean, "Gold", StringComparison.OrdinalIgnoreCase)) hex = "#FFE066";
            else if (string.Equals(clean, "Silver", StringComparison.OrdinalIgnoreCase)) hex = "#D8E6F2";
            else hex = "#E59A5C";
            return $" <color={hex}><b>[{clean}]</b></color>";
        }

        private void RefreshShipSimDebriefCard(bool shipBay)
        {
            if (_arenaLobbyDebriefBox == null) return;
            var d = shipBay ? _arena?.LastShipSimDebrief : null;
            if (d == null)
            {
                _arenaLobbyDebriefBox.SetActive(false);
                return;
            }

            _arenaLobbyDebriefBox.SetActive(true);
            bool isWin = string.Equals(d.Outcome, "win", StringComparison.OrdinalIgnoreCase);
            if (_arenaLobbyDebriefAccent != null)
            {
                _arenaLobbyDebriefAccent.color = d.IsNewPb
                    ? new Color(1.0f, 0.82f, 0.24f, 0.98f)
                    : (isWin ? new Color(0.28f, 0.86f, 1.0f, 0.95f) : new Color(0.95f, 0.45f, 0.36f, 0.95f));
            }

            string safeTitle = MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(d.DrillTitle) ? d.DrillId : d.DrillTitle);
            string safeDigest = MushProtocol.EscapeUnityRichText(d.Digest ?? string.Empty);
            long totalS = Math.Max(0L, d.ElapsedMs / 1000L);
            string timeStr = $"{totalS / 60L:00}:{totalS % 60L:00}";
            string lagStr = d.RelayDelaySeconds > 0 ? $"+{d.RelayDelaySeconds}s lag" : "port LAN";
            string headline;
            if (d.IsNewPb)
            {
                string rankPart = d.Rank > 0 ? $" #{d.Rank}" : string.Empty;
                string deltaPart = d.PreviousBestScore > 0 && d.Score > d.PreviousBestScore
                    ? $" (+{d.Score - d.PreviousBestScore} pts)"
                    : string.Empty;
                headline = $"<color=#FFE066><b>★ NEW PERSONAL BEST{rankPart}{deltaPart}</b></color> — <b>{safeTitle}</b>";
            }
            else
            {
                string outCol = isWin ? "#77FFAA" : "#FF9988";
                string outTag = MushProtocol.EscapeUnityRichText((d.Outcome ?? "done").ToUpperInvariant());
                headline = $"<color={outCol}><b>LAST DRILL ({outTag})</b></color> — <b>{safeTitle}</b>";
            }

            if (_arenaLobbyDebriefText != null)
            {
                string medalTag = FormatMedalRichTag(d.Medal);
                string nextMedalPart = !string.IsNullOrEmpty(d.NextMedal) && d.NextMedalScore > d.Score
                    ? $" · <color=#99CCEE>+{d.NextMedalScore - d.Score} to {MushProtocol.EscapeUnityRichText(d.NextMedal)}</color>"
                    : string.Empty;
                string splitPacePart = string.Empty;
                if (_arena != null && _arena.TournamentDrills != null && !string.IsNullOrEmpty(d.DrillId))
                {
                    for (int i = 0; i < _arena.TournamentDrills.Count; i++)
                    {
                        var td = _arena.TournamentDrills[i];
                        if (td != null && string.Equals(td.Id, d.DrillId, StringComparison.OrdinalIgnoreCase))
                        {
                            string pace = FormatSimSplitPaceDelta(d.ElapsedMs, td.TargetSeconds);
                            if (!string.IsNullOrEmpty(pace))
                            {
                                string paceCol = pace.StartsWith("-", StringComparison.Ordinal) || pace == "ON PAR" ? "#66EEBB" : "#FFBB77";
                                splitPacePart = $" <color={paceCol}>({pace})</color>";
                            }
                            break;
                        }
                    }
                }
                _arenaLobbyDebriefText.text =
                    $"{headline}{medalTag}\n" +
                    $"<color=#77FFAA><b>{d.Score} pts</b></color>{nextMedalPart} · {timeStr}{splitPacePart} · {d.Kills} kills · {d.Hits}/{d.Shots} hits ({d.AccuracyPct}%) · {d.IntegrityPct}% hull · {safeDigest} <color=#88AABB>({lagStr})</color>";
            }

            bool debriefLaunchBlocked = IsLobbyLaunchBlocked();
            if (_arenaLobbyReflyBtn != null)
                _arenaLobbyReflyBtn.interactable = !debriefLaunchBlocked;
            if (_arenaLobbyNextDrillBtn != null)
            {
                bool hasNext = !string.IsNullOrEmpty(d.NextDrillId);
                _arenaLobbyNextDrillBtn.gameObject.SetActive(hasNext);
                _arenaLobbyNextDrillBtn.interactable = hasNext && !debriefLaunchBlocked;
                if (hasNext && _arenaLobbyNextDrillLabel != null)
                    _arenaLobbyNextDrillLabel.text = $"NEXT: {d.NextDrillId.Replace('_', ' ').ToUpperInvariant()}";
            }
            if (_arenaLobbyCopyReceiptLabel != null)
                _arenaLobbyCopyReceiptLabel.text = "COPY RECEIPT";
        }

        /// <summary>
        /// Wave 212: Formats a deterministic, shareable Onboard Ship Simulator run receipt
        /// including medal tier, score, elapsed clock, kills, accuracy, hull integrity, rank, and digest.
        /// </summary>
        public static string FormatShipSimRunReceipt(TacSimShipSimDebrief d)
        {
            if (d == null) return string.Empty;
            string title = !string.IsNullOrWhiteSpace(d.DrillTitle) ? d.DrillTitle.Trim() : (d.DrillId ?? "Drill");
            string medalPart = !string.IsNullOrWhiteSpace(d.Medal) &&
                               !string.Equals(d.Medal, "None", StringComparison.OrdinalIgnoreCase)
                ? $" ({d.Medal.Trim()})"
                : string.Empty;
            long totalS = Math.Max(0L, d.ElapsedMs / 1000L);
            string timeStr = $"{totalS / 60L:00}:{totalS % 60L:00}";
            string rankPart = d.Rank > 0 ? $" · #{d.Rank}" : string.Empty;
            string digestPart = !string.IsNullOrWhiteSpace(d.Digest) ? $" · digest:{d.Digest.Trim()}" : string.Empty;
            string lagPart = d.RelayDelaySeconds > 0 ? $" (+{d.RelayDelaySeconds}s lag)" : " (port LAN)";
            return $"[SIM] {title} · {d.Score} pts{medalPart} · {timeStr} · {d.Kills}K · {d.AccuracyPct}% acc · {d.IntegrityPct}% hull{rankPart}{digestPart}{lagPart}";
        }

        private void CopyLastSimReceiptToClipboard()
        {
            var d = _arena?.LastShipSimDebrief;
            if (d == null) return;
            string receipt = FormatShipSimRunReceipt(d);
            if (string.IsNullOrEmpty(receipt)) return;
            GUIUtility.systemCopyBuffer = receipt;
            if (_arenaLobbyCopyReceiptLabel != null)
                _arenaLobbyCopyReceiptLabel.text = "COPIED!";
            OnSimReceiptCopied?.Invoke(receipt);
        }

        private void ShareLastSimReceiptToChat()
        {
            var d = _arena?.LastShipSimDebrief;
            if (d == null) return;
            string receipt = FormatShipSimRunReceipt(d);
            if (string.IsNullOrEmpty(receipt)) return;
            if (_arenaLobbyModal != null)
                _arenaLobbyModal.SetActive(false);
            OnPrefillChatRequested?.Invoke($"say {receipt}");
        }

        public void ClickCopySimReceiptForTests() => _arenaLobbyCopyReceiptBtn?.onClick.Invoke();
        public void ClickShareSimReceiptForTests() => _arenaLobbyShareReceiptBtn?.onClick.Invoke();
        public string CopySimReceiptButtonLabelForTests => _arenaLobbyCopyReceiptLabel != null ? _arenaLobbyCopyReceiptLabel.text : string.Empty;

        private void RefreshTournamentLeaderboardDisplay()
        {
            for (int i = 0; i < _tournamentFilterTabs.Count; i++)
            {
                var tab = _tournamentFilterTabs[i];
                if (tab.bg == null) continue;
                bool active = string.Equals(tab.id, _selectedTournamentFilter, StringComparison.OrdinalIgnoreCase);
                tab.bg.color = active
                    ? new Color(0.54f, 0.38f, 0.10f, 0.98f)
                    : new Color(0.12f, 0.18f, 0.28f, 0.92f);
            }
            string scopeLabel = FormatTournamentScopeLabel(_selectedTournamentScope);
            if (_tournamentScopeBtnLabel != null)
                _tournamentScopeBtnLabel.text = $"SCOPE: {scopeLabel}";
            if (_tournamentScopeBtn != null)
            {
                var sImg = _tournamentScopeBtn.GetComponent<Image>();
                if (sImg != null)
                {
                    sImg.color = _selectedTournamentScope == TournamentBoardScope.All
                        ? new Color(0.16f, 0.30f, 0.38f, 0.94f)
                        : new Color(0.18f, 0.48f, 0.42f, 0.98f);
                }
            }

            if (_arenaLobbyTournamentText == null) return;
            if (_arena == null || _arena.TournamentDrills == null || _arena.TournamentDrills.Count == 0)
            {
                _arenaLobbyTournamentText.text = "<color=#FFCC55><b>ASYNC TOURNAMENTS:</b></color> Click any drill button above to launch a deterministic solo run — verified ledger digests rank across all ships.";
                return;
            }

            string activeHull = _arena.ShipSimHullName ?? string.Empty;
            var sb = new System.Text.StringBuilder(512);
            if (string.IsNullOrEmpty(_selectedTournamentFilter))
            {
                string scopeTag = _selectedTournamentScope == TournamentBoardScope.All
                    ? "(click a drill tab above for ranked entries)"
                    : $"[{scopeLabel}{(_selectedTournamentScope == TournamentBoardScope.ThisHull && !string.IsNullOrEmpty(activeHull) ? ": " + MushProtocol.EscapeUnityRichText(activeHull) : string.Empty)}]";
                sb.Append($"<color=#FFCC55><b>CO-OP ASYNC TOURNAMENT LEADERS</b></color> <color=#88AABB>{scopeTag}</color>");
                for (int i = 0; i < _arena.TournamentDrills.Count; i++)
                {
                    var d = _arena.TournamentDrills[i];
                    var filtered = FilterTournamentRows(d.Leaderboard, _selectedTournamentScope, activeHull, d.MyBestRank, d.MyBestScore);
                    if (_selectedTournamentScope == TournamentBoardScope.MyBest && d.MyBestScore <= 0 && filtered.Count == 0)
                        continue;

                    string dSlug = MushProtocol.EscapeUnityRichText((d.Id ?? string.Empty).ToUpperInvariant());
                    string title = MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(d.Title) ? dSlug : d.Title);
                    sb.Append("\n");
                    if (filtered.Count > 0)
                    {
                        var top = filtered[0];
                        string pName = MushProtocol.EscapeUnityRichText(top.PilotName ?? string.Empty);
                        string hull = MushProtocol.EscapeUnityRichText(top.HullName ?? string.Empty);
                        string timeStr = TacSimArenaReplayModel.FormatClockText(top.ElapsedMs);
                        string pace = FormatSimSplitPaceDelta(top.ElapsedMs, d.TargetSeconds);
                        string pacePart = !string.IsNullOrEmpty(pace) ? $" ({pace})" : string.Empty;
                        sb.Append($"<b>{dSlug}</b> ({title}): #{top.Rank} {pName} <color=#88CCEE>({hull})</color> · <color=#77FFAA>{top.Score} pts</color> · {timeStr}{pacePart}");
                    }
                    else
                    {
                        string emptyMsg = _selectedTournamentScope == TournamentBoardScope.All
                            ? "No verified runs yet — set the pace!"
                            : $"No runs matching {scopeLabel} yet";
                        sb.Append($"<b>{dSlug}</b> ({title}): <color=#88AABB>{emptyMsg}</color>");
                    }
                    if (d.MyBestScore > 0)
                    {
                        string myMedal = FormatMedalRichTag(ClassifyShipSimMedal(d.MyBestScore, d.MyBestMedal));
                        int leaderScore = d.Leaderboard != null && d.Leaderboard.Count > 0 ? d.Leaderboard[0].Score : 0;
                        string gap = FormatSimLeaderGap(d.MyBestScore, leaderScore);
                        string gapPart = !string.IsNullOrEmpty(gap) ? $" · {gap}" : string.Empty;
                        sb.Append($" <color=#FFE066>[Your PB #{d.MyBestRank}: {d.MyBestScore}]{gapPart}</color>{myMedal}");
                    }
                }
            }
            else
            {
                TacSimTournamentDrill chosen = null;
                for (int i = 0; i < _arena.TournamentDrills.Count; i++)
                {
                    if (string.Equals(_arena.TournamentDrills[i].Id, _selectedTournamentFilter, StringComparison.OrdinalIgnoreCase))
                    {
                        chosen = _arena.TournamentDrills[i];
                        break;
                    }
                }
                if (chosen == null)
                {
                    sb.Append("<color=#FFCC55><b>DRILL LEADERBOARD:</b></color> No telemetry yet for selected drill.");
                }
                else
                {
                    string title = MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(chosen.Title) ? chosen.Id : chosen.Title);
                    string parStr = chosen.TargetSeconds > 0 ? $" · PAR {TacSimArenaReplayModel.FormatClockText(chosen.TargetSeconds * 1000L)}" : string.Empty;
                    int leaderScore = chosen.Leaderboard != null && chosen.Leaderboard.Count > 0 ? chosen.Leaderboard[0].Score : 0;
                    string gap = FormatSimLeaderGap(chosen.MyBestScore, leaderScore);
                    string gapPart = !string.IsNullOrEmpty(gap) ? $" · {gap}" : string.Empty;
                    string pbStr = chosen.MyBestScore > 0 ? $" · <color=#FFE066>YOUR PB #{chosen.MyBestRank} ({chosen.MyBestScore} pts){gapPart}</color>" : string.Empty;
                    string scopeHead = _selectedTournamentScope == TournamentBoardScope.All ? string.Empty : $" <color=#66EEBB>[{scopeLabel}]</color>";
                    sb.Append($"<color=#FFCC55><b>{title.ToUpperInvariant()}</b></color>{scopeHead}{parStr}{pbStr}");
                    var filtered = FilterTournamentRows(chosen.Leaderboard, _selectedTournamentScope, activeHull, chosen.MyBestRank, chosen.MyBestScore);
                    if (filtered.Count == 0)
                    {
                        string emptyMsg = _selectedTournamentScope == TournamentBoardScope.All
                            ? "No verified runs recorded yet. Launch this drill above to post the first cryptographic digest!"
                            : $"No verified runs matching {scopeLabel} yet. Switch scope or launch this drill above!";
                        sb.Append($"\n<color=#88AABB>{emptyMsg}</color>");
                    }
                    else
                    {
                        int rows = Math.Min(filtered.Count, 4);
                        for (int r = 0; r < rows; r++)
                        {
                            var row = filtered[r];
                            string pName = MushProtocol.EscapeUnityRichText(row.PilotName ?? string.Empty);
                            string hull = MushProtocol.EscapeUnityRichText(row.HullName ?? string.Empty);
                            string digest = MushProtocol.EscapeUnityRichText(row.Digest ?? string.Empty);
                            string timeStr = TacSimArenaReplayModel.FormatClockText(row.ElapsedMs);
                            string pace = FormatSimSplitPaceDelta(row.ElapsedMs, chosen.TargetSeconds);
                            string pacePart = !string.IsNullOrEmpty(pace) ? $" ({pace})" : string.Empty;
                            string lagStr = row.RelayDelaySeconds > 0 ? $"+{row.RelayDelaySeconds}s lag" : "port LAN";
                            string rankCol = row.Rank == 1 ? "#FFE066" : (row.Rank == 2 ? "#D8E6F2" : "#B8D0E4");
                            string rowMedal = FormatMedalRichTag(row.Medal);
                            sb.Append($"\n<color={rankCol}><b>#{row.Rank}</b> {pName}</color> ({hull}) · <color=#77FFAA>{row.Score} pts</color>{rowMedal} · {timeStr}{pacePart} · {digest} · <color=#88AABB>{lagStr}</color>");
                        }
                    }
                }
            }
            _arenaLobbyTournamentText.text = sb.ToString();
        }

        public bool IsArenaLobbyModalOpen => _arenaLobbyModal != null && _arenaLobbyModal.activeSelf;
        public string LobbyTitleSnapshot => _arenaLobbyTitleText != null ? _arenaLobbyTitleText.text : string.Empty;
        public string LobbyRelaySnapshot => _arenaLobbyRelayText != null ? _arenaLobbyRelayText.text : string.Empty;
        public string LobbyTournamentSnapshot => _arenaLobbyTournamentText != null ? _arenaLobbyTournamentText.text : string.Empty;
        public bool IsShipSimDebriefVisible => _arenaLobbyDebriefBox != null && _arenaLobbyDebriefBox.activeSelf;
        public string ShipSimDebriefSnapshot => _arenaLobbyDebriefText != null ? _arenaLobbyDebriefText.text : string.Empty;
        public TacSim.Arena.OocArenaController BoundArena => _arena;
        public bool IsLobbyCareerBarVisible => _arenaLobbyCareerBar != null && _arenaLobbyCareerBar.activeSelf;
        public string LobbyCareerSnapshot => _arenaLobbyCareerText != null ? _arenaLobbyCareerText.text : string.Empty;
        public string LobbyRecommendedDrillLabel => _arenaLobbyRecommendedBtnLabel != null ? _arenaLobbyRecommendedBtnLabel.text : string.Empty;
        public void ClickRecommendedDrillForTests() => _arenaLobbyRecommendedBtn?.onClick.Invoke();
        public void ClickDebriefReflyForTests() => _arenaLobbyReflyBtn?.onClick.Invoke();
        public void ClickDebriefNextDrillForTests() => _arenaLobbyNextDrillBtn?.onClick.Invoke();
        public void LaunchTournamentDrillForTests(string drillSlug) => LaunchTournamentDrill(drillSlug);

        public string LobbyChassisSpecSnapshot => _arenaLobbyChassisSpecText != null ? _arenaLobbyChassisSpecText.text : string.Empty;
        public string LobbySummarySnapshot => _arenaLobbySummaryText != null ? _arenaLobbySummaryText.text : string.Empty;
        public int RecentReplayPillCount => _parsedHistoryMatches.Count;
        public bool IsLobbyReplayBoxVisible => _arenaLobbyReplayBox != null && _arenaLobbyReplayBox.activeSelf;
        public string LobbyOwnMindLabelSnapshot => _lobbyOwnMindCycleLabel != null ? _lobbyOwnMindCycleLabel.text : string.Empty;
        public string LobbyAiMindLabelSnapshot => _lobbyAiMindCycleLabel != null ? _lobbyAiMindCycleLabel.text : string.Empty;
        public void ClickLobbyOwnMindCycleForTests() => _lobbyOwnMindCycleBtn?.onClick.Invoke();
        public bool IsLobbyStartInteractable => _arenaLobbyStartBtn != null && _arenaLobbyStartBtn.interactable;
        public string LobbyStartButtonLabelForTests => _arenaLobbyStartBtnLabel != null ? _arenaLobbyStartBtnLabel.text : string.Empty;
        public bool IsLobbyRangeInteractable => _arenaLobbyRangeButton != null && _arenaLobbyRangeButton.interactable;
        public bool IsLobbyDrillsInteractable => _arenaLobbyDrillButtons.Count > 0 && _arenaLobbyDrillButtons[0] != null && _arenaLobbyDrillButtons[0].interactable;
        public bool IsLobbyRecommendedDrillInteractable => _arenaLobbyRecommendedBtn != null && _arenaLobbyRecommendedBtn.gameObject.activeSelf && _arenaLobbyRecommendedBtn.interactable;
        public bool IsLobbyDebriefReflyInteractable => _arenaLobbyReflyBtn != null && _arenaLobbyReflyBtn.interactable;
        public bool IsLobbyDebriefNextDrillInteractable => _arenaLobbyNextDrillBtn != null && _arenaLobbyNextDrillBtn.gameObject.activeSelf && _arenaLobbyNextDrillBtn.interactable;
        public bool IsLobbyModeInteractable => _modeButtons.Count > 0 && _modeButtons[0] != null && _modeButtons[0].interactable;
        public bool IsLobbyQuickPresetInteractable => _lobbyQuickPresets.Count > 0 && _lobbyQuickPresets[0].btn != null && _lobbyQuickPresets[0].btn.interactable;
        public bool IsLobbyAiClassInteractable => _aiClassButtons.Count > 0 && _aiClassButtons[0] != null && _aiClassButtons[0].interactable;
        public string GetLobbyQuickPresetLabelForTests(int index) =>
            (index >= 0 && index < _lobbyQuickPresets.Count && _lobbyQuickPresets[index].label != null)
                ? (_lobbyQuickPresets[index].label.text ?? string.Empty)
                : string.Empty;
        public bool IsLobbyAiFillInteractableForTests(int index)
        {
            if (index < 0 || index >= _aiFillButtons.Count || _aiFillButtons[index] == null)
                return false;
            return _aiFillButtons[index].interactable;
        }
        public bool IsLobbyAiFillVisibleForTests(int index)
        {
            if (index < 0 || index >= _aiFillButtons.Count || _aiFillButtons[index] == null)
                return false;
            return _aiFillButtons[index].gameObject.activeSelf;
        }

        public void ApplyLobbyQuickPreset(int aiCount, string mode)
        {
            if (IsLobbyLaunchBlocked()) return;
            int maxCap = (_arena != null && _arena.IsShipSimBay) ? Mathf.Max(1, _arena.ShipSimMaxAi) : 6;
            int safeCount = Mathf.Clamp(aiCount, 1, maxCap);
            string safeMode = string.Equals(mode, "hold", StringComparison.OrdinalIgnoreCase) ? "hold" : "skirmish";
            if (_arena != null)
            {
                _arena.SelectedLobbyAiCount = safeCount;
                _arena.SelectedLobbyMode = safeMode;
            }
            RefreshLobbySelectionHighlights();
            OnCommandRequested?.Invoke($"sim ai {safeCount}");
            OnCommandRequested?.Invoke($"sim mode {safeMode}");
        }

        public bool ClickRecentReplayPillForTests(int index) => HandleRecentReplayPillClick(index);

        private bool HandleRecentReplayPillClick(int index)
        {
            if (index < 0 || index >= _recentReplayPills.Count) return false;
            var pill = _recentReplayPills[index];
            if (pill == null || pill.MatchId == 0 || !pill.Root.activeSelf) return false;
            if (_arenaLobbyModal != null) _arenaLobbyModal.SetActive(false);
            OnCommandRequested?.Invoke($"sim replay {pill.MatchId}");
            return true;
        }

        public static string ResolveChassisTacticalSpecs(string unitId)
        {
            string key = (unitId ?? "line_tank").Trim().ToLowerInvariant().Replace("tacsim.unit.", string.Empty);
            switch (key)
            {
                case "line_tank_laser":
                    return "<color=#66EEFF><b>LASER TANK</b></color> — Front 400 / Turret 350 · Weapons: <b>105mm Cannon + Mk1 Laser + Coax MG</b> · Visual Mk1 · Thermal-managed energy/ballistic hunter.";
                case "heavy_mk1":
                    return "<color=#FFAA55><b>HEAVY MK1</b></color> — Front 700 / Turret 550 · Weapons: <b>105mm Cannon + Long-Range Missiles + Coax MG</b> · Visual Mk1 · Heavy breakthrough juggernaut.";
                case "biped_mk1":
                    return "<color=#77FFAA><b>BIPED MK1</b></color> — Torso 450 / Legs 260 · Weapons: <b>Arm 105mm Cannon + Coax MG</b> · Visual Mk1 · Agile all-terrain combat walker.";
                case "biped_mk2":
                    return "<color=#FF88EE><b>BIPED MK2</b></color> — Torso 520 / Legs 300 · Weapons: <b>105mm Cannon + Mk1 Laser + Coax MG</b> · <b>Thermal Mk1</b> · Heavy thermal-optics assault mech.";
                case "scout_mk1":
                    return "<color=#FFEE66><b>SCOUT MK1</b></color> — Front 200 / Turret 150 · Weapons: <b>30mm Autocannon + Coax MG</b> · Visual Mk1 · High-speed flanker & recon car.";
                default:
                    return "<color=#66EEFF><b>LINE TANK</b></color> — Front 400 / Turret 350 · Weapons: <b>105mm Cannon + Coax MG</b> · Visual Mk1 · Balanced main battle tank.";
            }
        }

        /// <summary>
        /// Parses authoritative `SIM HISTORY` rows (`  #42  red wins [hold]  3m12s  4 v 4 ...`)
        /// into clickable `sim replay <id>` quick-launch pills inside the Simulator Selector Console.
        /// </summary>
        public bool IngestSimHistoryOutput(string plainText)
        {
            if (string.IsNullOrWhiteSpace(plainText)) return false;
            string[] lines = plainText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            bool changed = false;

            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].Trim();
                if (trimmed.Length < 8 || trimmed[0] != '#') continue;

                int idx = 1;
                while (idx < trimmed.Length && char.IsDigit(trimmed[idx])) idx++;
                if (idx <= 1 || idx >= trimmed.Length || !char.IsWhiteSpace(trimmed[idx])) continue;

                string numStr = trimmed.Substring(1, idx - 1);
                if (!ulong.TryParse(numStr, out ulong matchId) || matchId == 0) continue;

                string rest = trimmed.Substring(idx).Trim();
                bool looksLikeHistory =
                    rest.IndexOf(" v ", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rest.IndexOf("wins", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rest.IndexOf("draw", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rest.IndexOf("aborted", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rest.IndexOf("void", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!looksLikeHistory) continue;

                string badge = rest.IndexOf("[hold]", StringComparison.OrdinalIgnoreCase) >= 0 ? "HOLD"
                    : (rest.IndexOf("red", StringComparison.OrdinalIgnoreCase) >= 0 ? "RED"
                        : (rest.IndexOf("blue", StringComparison.OrdinalIgnoreCase) >= 0 ? "BLUE" : "MATCH"));

                bool exists = false;
                for (int e = 0; e < _parsedHistoryMatches.Count; e++)
                {
                    if (_parsedHistoryMatches[e].matchId == matchId)
                    {
                        exists = true;
                        break;
                    }
                }
                if (exists) continue;

                _parsedHistoryMatches.Add((matchId, badge));
                changed = true;
            }

            if (changed)
            {
                _parsedHistoryMatches.Sort((a, b) => b.matchId.CompareTo(a.matchId));
                if (_parsedHistoryMatches.Count > MaxRecentReplayPills)
                    _parsedHistoryMatches.RemoveRange(MaxRecentReplayPills, _parsedHistoryMatches.Count - MaxRecentReplayPills);
                RefreshRecentReplayPills();
            }
            return changed;
        }

        private void RefreshRecentReplayPills()
        {
            int count = Mathf.Min(_parsedHistoryMatches.Count, _recentReplayPills.Count);
            if (_arenaLobbyReplayHintText != null)
                _arenaLobbyReplayHintText.gameObject.SetActive(count == 0);

            for (int i = 0; i < _recentReplayPills.Count; i++)
            {
                var pill = _recentReplayPills[i];
                if (pill == null || pill.Root == null) continue;
                if (i < count)
                {
                    var item = _parsedHistoryMatches[i];
                    pill.MatchId = item.matchId;
                    if (pill.Label != null)
                        pill.Label.text = $"REPLAY #{item.matchId} ({item.badge})";
                    pill.Root.SetActive(true);
                }
                else
                {
                    pill.MatchId = 0;
                    pill.Root.SetActive(false);
                }
            }
        }

        public void ShowArenaLobbyModal(bool visible)
        {
            if (_arenaLobbyModal == null) return;
            _arenaLobbyModal.SetActive(visible);
            if (visible) RefreshLobbySelectionHighlights();
        }

        public void RefreshLobbySelectionHighlights()
        {
            if (_arena == null) return;
            bool shipBay = _arena.IsShipSimBay;
            if (_arenaLobbyTitleText != null)
            {
                if (shipBay)
                {
                    string rig = !string.IsNullOrWhiteSpace(_arena.ShipSimRigName) ? _arena.ShipSimRigName.ToUpperInvariant() : "ONBOARD ENGINEERING SIMULATOR";
                    string hull = !string.IsNullOrWhiteSpace(_arena.ShipSimHullName) ? $" — {_arena.ShipSimHullName.ToUpperInvariant()}" : string.Empty;
                    _arenaLobbyTitleText.text = $"{rig}{hull}";
                    _arenaLobbyTitleText.color = new Color(0.45f, 0.90f, 1.0f);
                }
                else
                {
                    _arenaLobbyTitleText.text = "OOC SIMULATOR SELECTOR CONSOLE — RED vs BLUE";
                    _arenaLobbyTitleText.color = new Color(1f, 0.58f, 0.48f);
                }
            }
            if (_arenaLobbyRelayText != null)
            {
                if (shipBay)
                {
                    string relay = !string.IsNullOrWhiteSpace(_arena.ShipSimRelaySummary)
                        ? _arena.ShipSimRelaySummary
                        : (_arena.ShipSimRelayDelaySeconds > 0
                            ? $"Under way — ~{_arena.ShipSimRelayDelaySeconds} IC s one-way light delay; pods run hull-isolated, tournament digests sync async."
                            : "Docked — local hull LAN (0 IC s relay to port).");
                    _arenaLobbyRelayText.text = $"<color=#77EECC>HULL-ISOLATED BAY ({_arena.ShipSimMaxPods} PODS · MAX {_arena.ShipSimMaxAi}v{_arena.ShipSimMaxAi} AI):</color> {MushProtocol.EscapeUnityRichText(relay)}";
                }
                else
                {
                    _arenaLobbyRelayText.text = "OOC Simulator Center terminal — full 6v6 arenas & Co-op Async Tournament Leaderboard.";
                }
            }
            bool matchRunning = string.Equals(_arena.LiveLobbyMatchState, "running", StringComparison.OrdinalIgnoreCase);
            bool shipSimWrecked = IsLobbyShipHullWrecked();
            bool launchBlocked = matchRunning || shipSimWrecked;
            if (_arenaLobbyStartBtn != null)
                _arenaLobbyStartBtn.interactable = !launchBlocked;
            if (_arenaLobbyStartBtnLabel != null)
                _arenaLobbyStartBtnLabel.text = shipSimWrecked
                    ? "HULL WRECKED"
                    : (matchRunning
                        ? "MATCH RUNNING"
                        : (shipBay ? "JACK IN & LAUNCH (SIM START)" : "OPEN PODS (SIM START)"));
            if (_arenaLobbyRangeBtn != null) _arenaLobbyRangeBtn.SetActive(shipBay);
            if (_arenaLobbyRangeButton != null) _arenaLobbyRangeButton.interactable = !launchBlocked;
            for (int di = 0; di < _arenaLobbyDrillButtons.Count; di++)
            {
                if (_arenaLobbyDrillButtons[di] != null)
                    _arenaLobbyDrillButtons[di].interactable = !launchBlocked;
            }
            for (int mi = 0; mi < _modeButtons.Count; mi++)
            {
                if (_modeButtons[mi] != null)
                    _modeButtons[mi].interactable = !launchBlocked;
            }
            for (int ci = 0; ci < _aiClassButtons.Count; ci++)
            {
                if (_aiClassButtons[ci] != null)
                    _aiClassButtons[ci].interactable = !launchBlocked;
            }
            if (_arenaLobbyWalkRedBtn != null) _arenaLobbyWalkRedBtn.SetActive(!shipBay);
            if (_arenaLobbyWalkBlueBtn != null) _arenaLobbyWalkBlueBtn.SetActive(!shipBay);
            if (_arenaLobbyBoardBtn != null) _arenaLobbyBoardBtn.SetActive(!shipBay);
            if (_arenaLobbyReturnIcBtn != null) _arenaLobbyReturnIcBtn.SetActive(!shipBay);
            if (_arenaLobbyReplayBox != null)
                _arenaLobbyReplayBox.SetActive(!shipBay || (_arena.LastShipSimDebrief == null && _parsedHistoryMatches.Count > 0));

            RefreshShipSimCareerBar();
            RefreshShipSimDebriefCard(shipBay);
            RefreshTournamentLeaderboardDisplay();

            int teamIdx = _arena.SelectedLobbyTeam.StartsWith("b", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            if (_teamBtnImages.Count >= 2)
            {
                _teamBtnImages[0].color = teamIdx == 0 ? new Color(0.92f, 0.24f, 0.22f) : new Color(0.32f, 0.14f, 0.15f);
                _teamBtnImages[1].color = teamIdx == 1 ? new Color(0.22f, 0.56f, 0.96f) : new Color(0.14f, 0.22f, 0.36f);
            }

            string[] uIds = { "line_tank", "line_tank_laser", "heavy_mk1", "biped_mk1", "biped_mk2", "scout_mk1" };
            int uIdx = Mathf.Max(0, Array.IndexOf(uIds, _arena.SelectedLobbyUnit));
            HighlightPillGroup(_unitBtnImages, uIdx, new Color(0.22f, 0.64f, 0.86f));

            if (_arenaLobbyChassisSpecText != null)
                _arenaLobbyChassisSpecText.text = ResolveChassisTacticalSpecs(_arena.SelectedLobbyUnit);

            int maxCap = shipBay ? Mathf.Max(1, _arena.ShipSimMaxAi) : 6;
            int[] aiCounts = { 1, 2, 4, 6, 3 };
            int aiIdx = Array.IndexOf(aiCounts, Mathf.Min(_arena.SelectedLobbyAiCount, maxCap));
            HighlightPillGroup(_aiFillBtnImages, aiIdx, new Color(0.22f, 0.64f, 0.86f));
            for (int i = 0; i < _aiFillButtons.Count && i < aiCounts.Length; i++)
            {
                bool isThreePill = aiCounts[i] == 3;
                bool showPill = !isThreePill || (shipBay && maxCap == 3);
                if (_aiFillButtons[i] != null && _aiFillButtons[i].gameObject.activeSelf != showPill)
                    _aiFillButtons[i].gameObject.SetActive(showPill);
                bool allowed = showPill && aiCounts[i] <= maxCap && !launchBlocked;
                if (_aiFillButtons[i] != null) _aiFillButtons[i].interactable = allowed;
                if (!allowed && i < _aiFillBtnImages.Count && _aiFillBtnImages[i] != null)
                    _aiFillBtnImages[i].color = new Color(0.10f, 0.14f, 0.19f, 0.55f);
            }
            for (int q = 0; q < _lobbyQuickPresets.Count; q++)
            {
                var qp = _lobbyQuickPresets[q];
                if (qp.btn != null) qp.btn.interactable = !launchBlocked;
                if (qp.label == null) continue;
                int eff = Math.Min(qp.rawCount, maxCap);
                qp.label.text = eff < qp.rawCount
                    ? $"{eff}v{eff} {(string.Equals(qp.mode, "hold", StringComparison.OrdinalIgnoreCase) ? "HOLD" : "SKIRMISH")}"
                    : qp.defaultLabel;
            }

            int mdIdx = _arena.SelectedLobbyMode == "hold" ? 1 : 0;
            HighlightPillGroup(_modeBtnImages, mdIdx, new Color(0.22f, 0.64f, 0.86f));

            if (_arenaLobbySummaryText != null)
            {
                string tColor = teamIdx == 0 ? "#FF6655" : "#55AAFF";
                string mState = string.IsNullOrEmpty(_arena.LiveLobbyMatchState) ? "IDLE" : _arena.LiveLobbyMatchState.ToUpperInvariant();
                int sideN = Mathf.Clamp(_arena.SelectedLobbyAiCount, 1, maxCap);
                string nextStep = string.Equals(mState, "BOARDING", StringComparison.OrdinalIgnoreCase)
                    ? "<color=#66FFAA>WALK TO BAY & BOARD POD</color>"
                    : (string.Equals(mState, "RUNNING", StringComparison.OrdinalIgnoreCase)
                        ? "<color=#FFCC55>MATCH IN PROGRESS</color>"
                        : (shipBay
                            ? "<color=#88EEFF>CLICK A DRILL OR JACK IN (SIM START)</color>"
                            : "<color=#88EEFF>CLICK OPEN PODS (SIM START)</color>"));
                string prefix = shipBay ? "BAY" : "CENTER";
                _arenaLobbySummaryText.text =
                    $"{prefix}: <b>{MushProtocol.EscapeUnityRichText(mState)}</b>   |   CHECKLIST: " +
                    $"<color={tColor}><b>{MushProtocol.EscapeUnityRichText(_arena.SelectedLobbyTeam.ToUpperInvariant())}</b></color> · " +
                    $"<b>{MushProtocol.EscapeUnityRichText(_arena.SelectedLobbyUnit.ToUpperInvariant())}</b> · " +
                    $"<b>{sideN}v{sideN} {MushProtocol.EscapeUnityRichText(_arena.SelectedLobbyMode.ToUpperInvariant())}</b>  ->  {nextStep}";
            }

            if (_arenaLobbyLiveRosterText != null)
            {
                _arenaLobbyLiveRosterText.text = !string.IsNullOrEmpty(_arena.LiveLobbySlotSummary)
                    ? _arena.LiveLobbySlotSummary
                    : (shipBay
                        ? "Engineering pods clear — train solo against AI, run an Async Tournament drill, or invite shipmates standing in Engineering."
                        : DefaultLobbyRosterHint);
            }

            RefreshRecentReplayPills();
        }

        // ---- OOC SIMULATOR ARENA: ACTIVE 3D TANK/MECH COCKPIT HUD (POOLED CONTACT ROWS) ----

        private void BuildArenaBattleCockpitHud(Transform parent)
        {
            _arenaBattleHudRoot = CreatePanel(parent, "ArenaBattleCockpitHud", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.clear);

            var scorePanel = CreatePanel(_arenaBattleHudRoot.transform, "RedVsBlueScoreboard", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-340f, -118f), new Vector2(340f, -68f), new Color(0.03f, 0.06f, 0.10f, 0.93f));
            _arenaScoreboardText = CreateTxt(scorePanel.transform, "", 16, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            _arenaScoreboardText.supportRichText = true;
            SetRect(_arenaScoreboardText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-10f, 0f));

            // Wave 197: Compact Onboard Ship Engineering Sim Drill & Live Transit Telemetry Banner
            _arenaShipSimBannerPanel = CreatePanel(_arenaBattleHudRoot.transform, "OnboardShipSimDrillBanner", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-370f, -154f), new Vector2(370f, -122f), new Color(0.03f, 0.09f, 0.14f, 0.94f));
            CreatePanel(_arenaShipSimBannerPanel.transform, "ShipSimAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 0f), new Color(0.32f, 0.88f, 1.0f, 0.95f));
            _arenaShipSimBannerText = CreateTxt(_arenaShipSimBannerPanel.transform, "", 12, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.84f, 0.96f, 1f));
            _arenaShipSimBannerText.supportRichText = true;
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
            _arenaBannerText.supportRichText = false;
            SetRect(_arenaBannerText.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-420f, -206f), new Vector2(420f, -166f));

            var tacCard = CreatePanel(_arenaBattleHudRoot.transform, "ArenaContactsPanel", new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-390f, -422f), new Vector2(-16f, -74f), new Color(0.03f, 0.07f, 0.12f, 0.90f));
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

            _fireMainBtn = CreateBtn(hullCard.transform, "FIRE MAIN WEAPON [SPACE]", new Color(0.72f, 0.18f, 0.16f), () => OnArenaCockpitVerbRequested?.Invoke("fire"));
            SetRect(_fireMainBtn.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0.64f, 0.16f), new Vector2(10f, 8f), new Vector2(-4f, -2f));
            _fireBtnLabel = _fireMainBtn.GetComponentInChildren<Text>();

            _hullVolleyBtn = CreateBtn(hullCard.transform, "VOLLEY [G]", new Color(0.54f, 0.26f, 0.14f), () => OnArenaCockpitVerbRequested?.Invoke("fire all"));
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
            var mobHlg = mobilityBar.AddComponent<HorizontalLayoutGroup>();
            mobHlg.spacing = 4f; mobHlg.padding = new RectOffset(8, 8, 3, 3);
            mobHlg.childControlWidth = true; mobHlg.childControlHeight = true; mobHlg.childForceExpandWidth = true;

            Button AddMobBtn(string label, Color col, Action onClick)
            {
                var b = CreateBtn(mobilityBar.transform, label, col, onClick);
                var t = b.GetComponentInChildren<Text>();
                if (t != null) t.fontSize = 10;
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
            _mobDriveHoldBg = _mobDriveHoldBtn.GetComponent<Image>();
            _mobDriveHoldLabel = _mobDriveHoldBtn.GetComponentInChildren<Text>();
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
            SetRect(_mindHeaderText.rectTransform, new Vector2(0f, 0f), new Vector2(0.32f, 1f), new Vector2(10f, 2f), new Vector2(-4f, -2f));

            var mindProfRow = CreatePanel(_mindStrip.transform, "MindProfilesRow", new Vector2(0.32f, 0f), new Vector2(0.72f, 1f), new Vector2(4f, 4f), new Vector2(-4f, -4f), Color.clear);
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

            var postureRow = CreatePanel(_mindStrip.transform, "MindPostureRow", new Vector2(0.73f, 0f), new Vector2(0.90f, 1f), new Vector2(4f, 4f), new Vector2(-4f, -4f), Color.clear);
            var posHlg = postureRow.AddComponent<HorizontalLayoutGroup>();
            posHlg.spacing = 4f; posHlg.childControlWidth = true; posHlg.childControlHeight = true; posHlg.childForceExpandWidth = true;
            string[] postureWords = { "return", "guard", "hold" };
            for (int i = 0; i < postureWords.Length; i++)
            {
                string pw = postureWords[i];
                var pBtn = CreateBtn(postureRow.transform, pw.ToUpperInvariant(), new Color(0.16f, 0.24f, 0.34f), () => HandleMindPostureClick(pw));
                var lbl = pBtn.GetComponentInChildren<Text>();
                if (lbl != null) lbl.fontSize = 10;
                _postureButtons[pw] = (pBtn, pBtn.GetComponent<Image>());
            }

            _rulesToggleBtn = CreateBtn(_mindStrip.transform, "RULES", new Color(0.22f, 0.34f, 0.46f), ToggleRulesDrawer);
            SetRect(_rulesToggleBtn.GetComponent<RectTransform>(), new Vector2(0.905f, 0f), new Vector2(1f, 1f), new Vector2(2f, 4f), new Vector2(-6f, -4f));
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
            _combatFeedPanel = CreatePanel(_arenaBattleHudRoot.transform, "ArenaCombatFeedPanel", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(16f, -542f), new Vector2(346f, -424f), new Color(0.03f, 0.06f, 0.10f, 0.86f));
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

        public void RefreshArenaHud()
        {
            if (_arenaBattleHudRoot == null) return;
            bool active = _arena != null && _arena.IsArenaActive;
            _arenaBattleHudRoot.SetActive(active);

            if (!active) return;

            var s = _arena.State;
            string clockTag = s.ArenaClockMs > 0
                ? $" · {TacSimArenaReplayModel.FormatClockText(s.ArenaClockMs)}"
                : string.Empty;
            // Review B-197 / B-41: Server never emits `hold_score`; only display a hold control score
            // when explicitly populated, avoiding permanent fake `HOLD ZONE: RED +0%`.
            string holdStr = s.Mode == "hold" && s.HasHoldControlScore
                ? $"  |  HOLD ZONE: {(s.HoldControlScore >= 0 ? $"<color=#FF6655>RED +{s.HoldControlScore}%</color>" : $"<color=#55AAFF>BLUE {Mathf.Abs(s.HoldControlScore)}%</color>")}{clockTag}"
                : (s.Mode == "hold"
                    ? $"  |  MATCH #{s.MatchId} [HOLD]{clockTag}"
                    : $"  |  MATCH #{s.MatchId}{clockTag}");

            int totalShots = s.MatchHits + s.MatchMisses;
            string tallyTag = (s.MatchKills > 0 || totalShots > 0)
                ? $"  |  <color=#FFE066>{s.MatchKills}K · {s.MatchHits}/{totalShots}{(totalShots > 0 ? $" ({Mathf.RoundToInt((s.MatchHits * 100f) / totalShots)}%)" : "")}</color>"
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
                else if (lockedTargetNeutral)
                {
                    lockTxt = "NEUTRAL LOCKED [TAB]";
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
            bool canSteerChassis = !s.IsWreck && !powerNotOnline;
            bool hasTacticalLock = !string.IsNullOrEmpty(s.LockedDesignator) && !lockedTargetWrecked;
            bool hasHostileLock = hasTacticalLock && !lockedTargetFriendly && !lockedTargetNeutral;
            if (_mobRevBtn != null) _mobRevBtn.interactable = canMoveChassis;
            if (_mobHalfBtn != null) _mobHalfBtn.interactable = canMoveChassis;
            if (_mobMaxBtn != null) _mobMaxBtn.interactable = canMoveChassis;
            if (_mobEvadeBtn != null) _mobEvadeBtn.interactable = canMoveChassis && hasHostileLock;
            if (_mobHdgNBtn != null) _mobHdgNBtn.interactable = canSteerChassis;
            if (_mobHdgEBtn != null) _mobHdgEBtn.interactable = canSteerChassis;
            if (_mobHdgSBtn != null) _mobHdgSBtn.interactable = canSteerChassis;
            if (_mobHdgWBtn != null) _mobHdgWBtn.interactable = canSteerChassis;
            if (_mobFlkLBtn != null) _mobFlkLBtn.interactable = canSteerChassis && hasHostileLock;
            if (_mobFlkRBtn != null) _mobFlkRBtn.interactable = canSteerChassis && hasHostileLock;
            if (_mobBreakBtn != null) _mobBreakBtn.interactable = canSteerChassis && hasHostileLock;
            if (_mobAngleBtn != null) _mobAngleBtn.interactable = canSteerChassis && hasHostileLock;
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

            bool hdgN = canSteerChassis && Mathf.Abs(Mathf.DeltaAngle(s.HeadingDeg, 0f)) <= 15f;
            bool hdgE = canSteerChassis && !hdgN && Mathf.Abs(Mathf.DeltaAngle(s.HeadingDeg, 90f)) <= 15f;
            bool hdgS = canSteerChassis && !hdgN && !hdgE && Mathf.Abs(Mathf.DeltaAngle(s.HeadingDeg, 180f)) <= 15f;
            bool hdgW = canSteerChassis && !hdgN && !hdgE && !hdgS && Mathf.Abs(Mathf.DeltaAngle(s.HeadingDeg, 270f)) <= 15f;
            ActiveArenaHeadingPresetSnapshot = hdgN ? "N" : (hdgE ? "E" : (hdgS ? "S" : (hdgW ? "W" : string.Empty)));
            Color hdgActiveCol = new Color(0.18f, 0.50f, 0.68f);
            Color hdgIdleCol = new Color(0.14f, 0.24f, 0.36f);
            if (_mobHdgNBg != null) _mobHdgNBg.color = hdgN ? hdgActiveCol : hdgIdleCol;
            if (_mobHdgEBg != null) _mobHdgEBg.color = hdgE ? hdgActiveCol : hdgIdleCol;
            if (_mobHdgSBg != null) _mobHdgSBg.color = hdgS ? hdgActiveCol : hdgIdleCol;
            if (_mobHdgWBg != null) _mobHdgWBg.color = hdgW ? hdgActiveCol : hdgIdleCol;

            bool motorLive = !s.IsWreck && !s.Immobile && !powerNotOnline && !string.IsNullOrEmpty(s.MotorGoal) && string.IsNullOrEmpty(s.MotorOutcome);
            bool driveHoldLive = motorLive && string.Equals(s.MotorGoal.Trim(), "hold", StringComparison.OrdinalIgnoreCase);
            bool driveNavLive = motorLive && !driveHoldLive;
            ActiveArenaDriveHoldSnapshot = driveHoldLive
                ? "HOLDING"
                : (driveNavLive ? $"DRIVING:{s.MotorGoal.Trim().ToUpperInvariant()}" : string.Empty);
            if (_mobDriveHoldBg != null)
                _mobDriveHoldBg.color = driveHoldLive ? new Color(0.14f, 0.56f, 0.52f) : new Color(0.18f, 0.34f, 0.42f);
            if (_mobDriveHoldLabel != null)
                _mobDriveHoldLabel.text = driveHoldLive ? "HOLDING" : "DRIVE HOLD";
            if (_mobDriveOffBg != null)
                _mobDriveOffBg.color = driveNavLive ? new Color(0.56f, 0.30f, 0.14f) : new Color(0.34f, 0.24f, 0.22f);
            if (_mobDriveOffLabel != null)
                _mobDriveOffLabel.text = driveNavLive ? $"DRV OFF ({s.MotorGoal.Trim().ToUpperInvariant()})" : "DRIVE OFF";

            bool ambushLive = !s.IsWreck && !powerNotOnline && !s.WeaponsFree && Mathf.Abs(s.SpeedKph) < 1f && (!s.HasEcm || s.EmconSilent);
            bool assaultLive = !s.IsWreck && !powerNotOnline && !helmUnarmed && !helmAllDry && !ambushLive && s.WeaponsFree && (!s.HasEcm || !s.EmconSilent);
            ActiveArenaStancePresetSnapshot = ambushLive ? "AMBUSH" : (assaultLive ? "ASSAULT" : string.Empty);
            if (_mobAmbushBtn != null) _mobAmbushBtn.interactable = !s.IsWreck;
            if (_mobAssaultBtn != null) _mobAssaultBtn.interactable = !s.IsWreck && !powerNotOnline && !helmUnarmed && !helmAllDry;
            if (_mobAmbushBg != null)
                _mobAmbushBg.color = ambushLive ? new Color(0.16f, 0.50f, 0.68f) : new Color(0.16f, 0.26f, 0.42f);
            if (_mobAssaultBg != null)
                _mobAssaultBg.color = assaultLive ? new Color(0.74f, 0.24f, 0.18f) : new Color(0.50f, 0.22f, 0.18f);

            string sqObj = (!s.IsWreck && s.StandingOrder != null && !string.IsNullOrWhiteSpace(s.StandingOrder.Objective))
                ? s.StandingOrder.Objective.Trim().ToLowerInvariant()
                : string.Empty;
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

            int shots = s.MatchHits + s.MatchMisses;
            int accPct = shots > 0 ? Mathf.RoundToInt((s.MatchHits * 100f) / shots) : 0;
            string accStr = shots > 0 ? $"{s.MatchHits}/{shots} ({accPct}%)" : "0/0";
            string timeTag = s.ArenaClockMs > 0
                ? $"   |   TIME: <b>{TacSimArenaReplayModel.FormatClockText(s.ArenaClockMs)}</b>"
                : string.Empty;
            _arenaDebriefText.text =
                $"<color=#FF6655><b>VEHICLE DESTROYED — MATCH #{s.MatchId} DEBRIEF</b></color>\n" +
                $"KILLS: <b>{s.MatchKills}</b>   |   HITS: <b>{accStr}</b>{timeTag}   |   MODE: <b>{MushProtocol.EscapeUnityRichText((s.Mode ?? "skirmish").ToUpperInvariant())}</b>\n" +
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
            float yBot = (_detachmentBar != null && _detachmentBar.activeSelf) ? 222f : 146f;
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
                float yBot = forcedBottomY ?? ((_detachmentBar != null && _detachmentBar.activeSelf) ? 262f : 186f);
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

        private void HandleFireBestLockedTargetClick()
        {
            if (_arena == null || _arena.State == null || _arena.State.IsWreck) return;
            if (_targetFireBestBtn != null && !_targetFireBestBtn.interactable) return;
            if (!string.IsNullOrEmpty(_boundTargetBestWeaponId) &&
                MushProtocol.TryValidateSafeCommandToken(_boundTargetBestWeaponId, out string safeWpn))
            {
                OnArenaCockpitVerbRequested?.Invoke($"fire {safeWpn}");
            }
            else
            {
                OnArenaCockpitVerbRequested?.Invoke("fire");
            }
        }

        private void HandleVolleyLockedTargetClick()
        {
            if (_arena == null || _arena.State == null || _arena.State.IsWreck) return;
            if (_targetVolleyBtn != null && !_targetVolleyBtn.interactable) return;
            if (_boundTargetVolleyCommands != null && _boundTargetVolleyCommands.Length > 0)
            {
                for (int i = 0; i < _boundTargetVolleyCommands.Length; i++)
                    OnArenaCockpitVerbRequested?.Invoke(_boundTargetVolleyCommands[i]);
            }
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

            bool canFireBest = !suppressWeaponReadouts &&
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
                else if (targetIsNeutral)
                    _targetFireBestLabel.text = "NEUT";
                else if (powerOff)
                    _targetFireBestLabel.text = "COLD";
                else if (powerStarting)
                    _targetFireBestLabel.text = "BOOT";
                else if (ownUnarmed)
                    _targetFireBestLabel.text = "UNARMED";
                else if (ownAllDry)
                    _targetFireBestLabel.text = "DRY";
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
            bool canSteerTarget = !s.IsWreck && !powerNotOnline && !ct.IsWreck;
            bool canMoveToTarget = canSteerTarget && !s.Immobile;
            bool canOffensiveManeuver = canSteerTarget && !suppressOffensive;
            if (_targetFaceBtn != null)
                _targetFaceBtn.interactable = canSteerTarget;
            bool facingLocked = canSteerTarget && Mathf.Abs(Mathf.DeltaAngle(s.HeadingDeg, ct.BearingDeg)) <= 15f;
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
            OnArenaCockpitVerbRequested?.Invoke($"fire {safeWpn}");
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
            bool lockedTargetIsNeutral = hasLockedDeckCt && !lockedTargetIsFriendly && TacSimGroundCombatTactics.IsNeutralContact(lockedWreckCt);
            bool lockedTargetNonFireable = lockedTargetIsWreck || lockedTargetIsFriendly || lockedTargetIsNeutral;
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
                string shortName = wKey.ToUpperInvariant();
                if (shortName.Length > 8) shortName = shortName.Substring(0, 8);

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
                    slot.Button.interactable = !outOfAmmo && !s.IsWreck && !powerNotOnline && !lockedTargetNonFireable;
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
            bool motorLive = canDrive && !string.IsNullOrEmpty(s.MotorGoal) && string.IsNullOrEmpty(s.MotorOutcome);
            string activeGoal = motorLive ? s.MotorGoal.Trim() : string.Empty;
            for (int i = 0; i < _keySpotDriveButtons.Count; i++)
            {
                var entry = _keySpotDriveButtons[i];
                if (entry.Btn != null) entry.Btn.interactable = canDrive;
                bool isActive = motorLive && string.Equals(activeGoal, entry.Letter, StringComparison.OrdinalIgnoreCase);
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
                            : isLocked ? (isFriendly ? new Color(0.14f, 0.36f, 0.56f, 0.96f) : (isNeutral ? new Color(0.22f, 0.36f, 0.46f, 0.96f) : new Color(0.62f, 0.38f, 0.10f, 0.96f)))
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

            for (int r = shown; r < _contactRowPool.Count; r++)
            {
                if (_contactRowPool[r].Root != null && _contactRowPool[r].Root.activeSelf)
                    _contactRowPool[r].Root.SetActive(false);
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
            if (context == "Surface Rig") return _surfaceSlotChrome;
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
            AttachSlotKeycapBadge(btn, slotNumber, new Color(0.58f, 0.92f, 1f, 0.95f));

            var chrome = new OverlaySlotChrome { Button = btn };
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
            else if (ReferenceEquals(slotActions, _surfaceSlotActions))
                _surfaceSlotChrome.Add(chrome);
            else if (ReferenceEquals(slotActions, _arenaSlotActions))
                _arenaSlotChrome.Add(chrome);

            return btn;
        }

        private void AttachSlotKeycapBadge(Button btn, int slotNumber, Color badgeColor)
        {
            if (btn == null || slotNumber < 1 || slotNumber > 9) return;
            var badge = CreateTxt(btn.transform, slotNumber.ToString(), 10, FontStyle.Bold, TextAnchor.UpperLeft, badgeColor);
            SetRect(badge.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(4f, -15f), new Vector2(18f, -1f));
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
