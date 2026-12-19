using System;
using System.Collections.Generic;
using TacSim.Arena;
using TacSim.Core;
using TacSim.Space;
using TacSim.Surface;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    public enum ArenaHitmarkerKind
    {
        None = 0,
        Hit = 1,
        SectionCrit = 2,
        Kill = 3,
        Miss = 4
    }

    /// <summary>
    /// Pooled 3D Screen-Space Tactical HUD Brackets &amp; Diegetic Combat Schematics:
    /// - Orbital Space (`ShipHelmSeated`): interactive click-to-lock/approach corner brackets projected over
    ///   3D ships &amp; ore asteroids with IFF colors, distance km, `[LOCKED]` reticle, and off-screen edge clamping.
    /// - Planetary Surface (`PlanetarySurface`): projected 3D waypoint &amp; ore vein rings + bottom-center
    ///   rover heading/speed/drill compass strip.
    /// - OOC Simulator Arena (`SimulatorArena`): projected 3D tank/mech target brackets (`[HIT XX%]` + click-to-lock)
    ///   and a live 4-quadrant MechWarrior/Tank directional armor + heat schematic at bottom-center.
    /// Zero per-frame GameObject allocations.
    /// </summary>
    public sealed class TacSimTacticalBrackets : MonoBehaviour
    {
        public event Action<string, bool> OnOrbitalBracketClicked; // (id, isRock)
        public event Action<string> OnArenaBracketClicked;         // (designator)
        public event Action<int> OnReplayBracketClicked;           // (rosterIndex)
        public event Action OnDockAbortClicked;
        public event Action OnDockDampenersToggleClicked;
        public event Action OnDockAssistToggleClicked;
        public event Action OnDockBrakeClicked;
        public Func<Vector3, Vector3> ScreenProjectionOverrideForTests;

        private Vector3 ProjectToScreen(Camera cam, Vector3 worldPos) =>
            ScreenProjectionOverrideForTests != null ? ScreenProjectionOverrideForTests(worldPos) : cam.WorldToScreenPoint(worldPos);

        private const int MaxBrackets = 12;

        private sealed class PooledBracket
        {
            public GameObject Root;
            public RectTransform Rect;
            public Button Button;
            public readonly Image[] CornerStrokes = new Image[8];
            public Image CenterFill;
            public Text TagLabel;
            public Text SubLabel;
            public string BoundId;
            public bool BoundIsRock;
            public bool BoundIsArena;
            public int BoundReplayRosterIndex = -1;
        }

        private Font _font;
        private RectTransform _layerRect;
        private readonly List<PooledBracket> _pool = new List<PooledBracket>(MaxBrackets);

        // Arena 4-Quadrant Directional Armor & Heat Schematic (bottom-center, zero overlap)
        private GameObject _arenaArmorWidget;
        private Text _arenaArmorHeaderTxt;
        private Image _armorFrontImg;
        private Image _armorLeftImg;
        private Image _armorRightImg;
        private Image _armorRearImg;
        private Image _armorCoreImg;
        private Text _armorFrontTxt;
        private Text _armorLeftTxt;
        private Text _armorRightTxt;
        private Text _armorRearTxt;
        private Text _armorCoreTxt;
        private Image _arenaHeatFill;
        private Text _arenaHeatLabel;
        private Text _arenaDriveStrip;
        private Text _arenaGunneryStrip;

        // Arena Top-Center 360-deg Scrolling Compass Tape & Tactical Telemetry Strip
        private const float ArenaCompassWidthPx = 420f;
        private const float ArenaCompassFovDeg = 140f;
        private GameObject _arenaCompassWidget;
        private Text _arenaCompassHeadingTxt;
        private Text _arenaCompassTelemetryTxt;
        private readonly RectTransform[] _compassTickRects = new RectTransform[8];
        private readonly Text[] _compassTickLabels = new Text[8];
        private static readonly float[] CompassTickBearings = { 0f, 45f, 90f, 135f, 180f, 225f, 270f, 315f };
        private static readonly string[] CompassTickNames = { "N", "045", "E", "135", "S", "225", "W", "315" };
        private RectTransform _compassOrderBugPip;
        private RectTransform _compassLockPip;
        private RectTransform _compassObjectivePip;
        private Text _compassObjectivePipLabel;
        private RectTransform _compassWaypointPip;

        // Arena Screen-Center Hitmarker, 4-Quadrant Directional Damage Arcs & Critical Status Banner
        private GameObject _arenaHitmarkerRoot;
        private readonly Image[] _hitmarkerTicks = new Image[4];
        private readonly RectTransform[] _hitmarkerTickRects = new RectTransform[4];
        private ArenaHitmarkerKind _activeHitmarkerKind = ArenaHitmarkerKind.None;
        private float _hitmarkerRemainSec;
        private float _hitmarkerTotalSec = 0.35f;

        private GameObject _arenaDamageArcsRoot;
        private Image _dmgArcFront;
        private Image _dmgArcRear;
        private Image _dmgArcLeft;
        private Image _dmgArcRight;
        private float _dmgAlphaFront;
        private float _dmgAlphaRear;
        private float _dmgAlphaLeft;
        private float _dmgAlphaRight;

        private GameObject _arenaCritBannerRoot;
        private Image _arenaCritBannerBg;
        private Text _arenaCritBannerText;

        // Arena Diegetic Gunner Optics Crosshair & Laser Rangefinder Reticle (active when zoomed or in cupola view)
        private GameObject _arenaOpticsReticleRoot;
        private Text _opticsModeLabel;
        private Text _opticsWeaponStatusLabel;
        private Text _opticsRangefinderLabel;
        private Image _opticsRangefinderBg;
        private readonly List<Image> _opticsFrameStrokes = new List<Image>(16);

        // Surface Rover Compass & Drill Strip (bottom-center above SurfaceRoverActions)
        private GameObject _surfaceCompassWidget;
        private Text _surfaceCompassText;
        private Image _surfaceDrillIndicator;

        // Space Center Flight Reticle (subtle center pip when seated at helm)
        private GameObject _spaceReticleWidget;
        private readonly Image[] _spaceReticlePips = new Image[4];
        private Text _spaceReticleStatusText;
        private GameObject _spaceQuestBannerWidget;
        private Text _spaceQuestBannerText;
        private string _spaceQuestPortId = string.Empty;
        private string _spaceQuestPortLabel = string.Empty;

        // 6-DOF Bow Docking Alignment Crosshair HUD Reticle (active during IsDockingActive)
        private GameObject _dockingReticleWidget;
        private RectTransform _dockLateralPip;
        private Image _dockLateralPipImg;
        private RectTransform _dockAttitudePip;
        private Image _dockAttitudePipImg;
        private RectTransform _dockRollBar;
        private Image _dockRollBarImg;
        private Image _dockClosureFill;
        private Text _dockStatusText;
        private Image _dockDampImg;
        private Button _dockDampBtn;
        private Text _dockDampText;
        private Image _dockAssistImg;
        private Button _dockAssistBtn;
        private Text _dockAssistText;
        private GameObject _dockBrakeGo;
        private Button _dockBrakeBtn;

        private SpaceFlightController _space;
        private SurfaceMiningController _surface;
        private OocArenaController _arena;

        public int ActiveBracketCount { get; private set; }
        public bool IsArenaArmorSchematicVisible => _arenaArmorWidget != null && _arenaArmorWidget.activeSelf;
        public string ArenaArmorHeaderSnapshot => _arenaArmorHeaderTxt != null ? _arenaArmorHeaderTxt.text : string.Empty;
        public string ArenaHeatLabelSnapshot => _arenaHeatLabel != null ? _arenaHeatLabel.text : string.Empty;
        public bool IsArenaCompassVisible => _arenaCompassWidget != null && _arenaCompassWidget.activeSelf;
        public string ArenaCompassHeadingSnapshot => _arenaCompassHeadingTxt != null ? _arenaCompassHeadingTxt.text : string.Empty;
        public string ArenaCompassTelemetrySnapshot => _arenaCompassTelemetryTxt != null ? _arenaCompassTelemetryTxt.text : string.Empty;
        public string ArenaTerrainBadgeSnapshot { get; private set; } = string.Empty;
        public bool ArenaCompassLockPipVisible => _compassLockPip != null && _compassLockPip.gameObject.activeSelf;
        public bool ArenaCompassObjectivePipVisible => _compassObjectivePip != null && _compassObjectivePip.gameObject.activeSelf;
        public bool ArenaCompassWaypointPipVisible => _compassWaypointPip != null && _compassWaypointPip.gameObject.activeSelf;
        public bool ArenaCompassOrderBugVisible => _compassOrderBugPip != null && _compassOrderBugPip.gameObject.activeSelf;
        public bool IsSurfaceCompassVisible => _surfaceCompassWidget != null && _surfaceCompassWidget.activeSelf;
        public bool IsSpaceQuestBannerVisible => _spaceQuestBannerWidget != null && _spaceQuestBannerWidget.activeSelf;
        public bool HasThemedHudSchematics =>
            _spaceQuestBannerWidget != null &&
            _surfaceCompassWidget != null &&
            _arenaArmorWidget != null &&
            _arenaCompassWidget != null &&
            _spaceQuestBannerWidget.GetComponent<Image>()?.sprite != null &&
            _surfaceCompassWidget.GetComponent<Image>()?.sprite != null &&
            _arenaArmorWidget.GetComponent<Image>()?.sprite != null &&
            _arenaCompassWidget.GetComponent<Image>()?.sprite != null;
        public string SpaceQuestBannerSnapshot => _spaceQuestBannerText != null ? _spaceQuestBannerText.text : string.Empty;
        public string SpaceReticleStatusSnapshot => _spaceReticleStatusText != null ? _spaceReticleStatusText.text : string.Empty;
        public string DockingReticleStatusSnapshot => _dockStatusText != null ? _dockStatusText.text : string.Empty;
        public string DockDampenersButtonLabelSnapshot => _dockDampText != null ? _dockDampText.text : string.Empty;
        public string DockAssistButtonLabelSnapshot => _dockAssistText != null ? _dockAssistText.text : string.Empty;
        public bool IsDockingReticleVisible => _dockingReticleWidget != null && _dockingReticleWidget.activeSelf;
        public bool ClickDockAbortForTests()
        {
            if (!IsDockingReticleVisible) return false;
            OnDockAbortClicked?.Invoke();
            return true;
        }
        public bool ClickDockDampenersForTests()
        {
            if (!IsDockingReticleVisible || _space == null || _space.IsHullWrecked) return false;
            if (_dockDampBtn != null && !_dockDampBtn.interactable) return false;
            if (!_space.TriggerDockingDampenerToggle()) return false;
            OnDockDampenersToggleClicked?.Invoke();
            return true;
        }
        public bool ClickDockAssistForTests()
        {
            if (!IsDockingReticleVisible || _space == null || _space.IsHullWrecked) return false;
            if (_dockAssistBtn != null && !_dockAssistBtn.interactable) return false;
            if (!_space.TriggerDockingAssistToggle()) return false;
            OnDockAssistToggleClicked?.Invoke();
            return true;
        }

        public void SetSpaceQuestDestination(string portId, string portLabel)
        {
            _spaceQuestPortId = (portId ?? string.Empty).Trim();
            _spaceQuestPortLabel = (portLabel ?? string.Empty).Trim();
            if (_spaceQuestBannerText != null)
            {
                if (!string.IsNullOrEmpty(_spaceQuestPortId))
                {
                    string lbl = string.IsNullOrEmpty(_spaceQuestPortLabel) ? _spaceQuestPortId : _spaceQuestPortLabel;
                    _spaceQuestBannerText.text = $"[QUEST] DEST: {lbl.ToUpperInvariant()} (+ship/plan {_spaceQuestPortId})";
                }
                else
                {
                    _spaceQuestBannerText.text = string.Empty;
                }
            }
            if (_spaceQuestBannerWidget != null && string.IsNullOrEmpty(_spaceQuestPortId))
                _spaceQuestBannerWidget.SetActive(false);
        }
        public Vector2 DockingLateralPipPos => _dockLateralPip != null ? _dockLateralPip.anchoredPosition : Vector2.zero;
        public float DockingRollBarAngleDeg { get; private set; }
        public bool DockingReticleAllGreen { get; private set; }
        public bool DockingClosureDanger { get; private set; }
        public bool DockingCollarScrapeDanger { get; private set; }
        public bool IsDockingBrakeButtonVisible => _dockBrakeGo != null && _dockBrakeGo.activeSelf;
        public bool IsDockingDampButtonInteractable => _dockDampBtn != null && _dockDampBtn.interactable;
        public bool IsDockingAssistButtonInteractable => _dockAssistBtn != null && _dockAssistBtn.interactable;
        public string DockingStatusTextSnapshot => _dockStatusText != null ? _dockStatusText.text : string.Empty;
        public bool ClickDockingBrakeForTests()
        {
            if (!IsDockingBrakeButtonVisible || _space == null || _space.IsHullWrecked || _space.ActiveDockingSession == null) return false;
            if (!_space.TriggerDockingBrakePulse()) return false;
            OnDockBrakeClicked?.Invoke();
            return true;
        }
        public string SurfaceCompassSnapshot => _surfaceCompassText != null ? _surfaceCompassText.text : string.Empty;
        public string ArenaArmorSummarySnapshot => _arenaDriveStrip != null ? _arenaDriveStrip.text : string.Empty;
        public string ArenaGunnerySnapshot => _arenaGunneryStrip != null ? _arenaGunneryStrip.text : string.Empty;
        public string ArenaArmorPlatesSnapshot =>
            $"{(_armorFrontTxt != null ? _armorFrontTxt.text : "")}|" +
            $"{(_armorLeftTxt != null ? _armorLeftTxt.text : "")}|" +
            $"{(_armorRightTxt != null ? _armorRightTxt.text : "")}|" +
            $"{(_armorRearTxt != null ? _armorRearTxt.text : "")}|" +
            $"{(_armorCoreTxt != null ? _armorCoreTxt.text : "")}";
        public bool ArenaObjectiveBracketActive { get; private set; }
        public bool ArenaDriveWaypointBracketActive { get; private set; }
        public int OffscreenThreatBracketCount { get; private set; }
        public int QuestOreBracketCount { get; private set; }
        public string GetActiveBracketTagSnapshot(int index) =>
            (index >= 0 && index < ActiveBracketCount && index < _pool.Count && _pool[index].TagLabel != null)
                ? (_pool[index].TagLabel.text ?? string.Empty)
                : string.Empty;
        public string GetActiveBracketSubSnapshot(int index) =>
            (index >= 0 && index < ActiveBracketCount && index < _pool.Count && _pool[index].SubLabel != null)
                ? (_pool[index].SubLabel.text ?? string.Empty)
                : string.Empty;
        public bool IsActiveBracketInteractableForTests(int index) =>
            index >= 0 && index < ActiveBracketCount && index < _pool.Count && _pool[index].Button != null && _pool[index].Button.interactable;
        public Color GetActiveBracketColorSnapshot(int index) =>
            (index >= 0 && index < ActiveBracketCount && index < _pool.Count && _pool[index].TagLabel != null)
                ? _pool[index].TagLabel.color
                : Color.clear;
        public bool ClickBracketForTests(int index)
        {
            if (index < 0 || index >= ActiveBracketCount || index >= _pool.Count) return false;
            var b = _pool[index];
            if (b.Button == null || !b.Button.interactable) return false;
            if (b.BoundReplayRosterIndex >= 0)
            {
                OnReplayBracketClicked?.Invoke(b.BoundReplayRosterIndex);
                return true;
            }
            if (string.IsNullOrEmpty(b.BoundId)) return false;
            if (b.BoundIsArena) OnArenaBracketClicked?.Invoke(b.BoundId);
            else OnOrbitalBracketClicked?.Invoke(b.BoundId, b.BoundIsRock);
            return true;
        }
        public bool IsHitmarkerVisible => _arenaHitmarkerRoot != null && _arenaHitmarkerRoot.activeSelf && _hitmarkerRemainSec > 0f;
        public ArenaHitmarkerKind ActiveHitmarkerKind => _activeHitmarkerKind;
        public bool IsCriticalStatusBannerVisible => _arenaCritBannerRoot != null && _arenaCritBannerRoot.activeSelf;
        public string CriticalStatusBannerText => _arenaCritBannerText != null ? _arenaCritBannerText.text : string.Empty;
        public bool IsGunnerOpticsReticleVisible => _arenaOpticsReticleRoot != null && _arenaOpticsReticleRoot.activeSelf;
        public string GunnerOpticsModeSnapshot => _opticsModeLabel != null ? _opticsModeLabel.text : string.Empty;
        public string GunnerOpticsRangefinderSnapshot => _opticsRangefinderLabel != null ? _opticsRangefinderLabel.text : string.Empty;
        public string GunnerOpticsWeaponStatusSnapshot => _opticsWeaponStatusLabel != null ? _opticsWeaponStatusLabel.text : string.Empty;

        public float GetDamageArcAlpha(string facetLabel)
        {
            string up = (facetLabel ?? string.Empty).Trim().ToUpperInvariant();
            switch (up)
            {
                case "FRONT": return _dmgAlphaFront;
                case "REAR": return _dmgAlphaRear;
                case "LEFT": return _dmgAlphaLeft;
                case "RIGHT": return _dmgAlphaRight;
                default: return Mathf.Max(Mathf.Max(_dmgAlphaFront, _dmgAlphaRear), Mathf.Max(_dmgAlphaLeft, _dmgAlphaRight));
            }
        }

        public void TriggerArenaHitmarker(ArenaHitmarkerKind kind)
        {
            if (kind == ArenaHitmarkerKind.None || _arenaHitmarkerRoot == null) return;
            _activeHitmarkerKind = kind;
            _hitmarkerTotalSec = kind == ArenaHitmarkerKind.Kill
                ? 0.65f
                : (kind == ArenaHitmarkerKind.SectionCrit ? 0.45f : (kind == ArenaHitmarkerKind.Miss ? 0.22f : 0.30f));
            _hitmarkerRemainSec = _hitmarkerTotalSec;
            _arenaHitmarkerRoot.SetActive(true);
            ApplyHitmarkerVisual(1f);
        }

        public void TriggerDirectionalDamageArc(string facetLabel, bool internalBreach)
        {
            string up = (facetLabel ?? string.Empty).Trim().ToUpperInvariant();
            if (internalBreach || up == "INTERNALS" || up == "HULL")
            {
                _dmgAlphaFront = Mathf.Max(_dmgAlphaFront, 0.85f);
                _dmgAlphaRear = Mathf.Max(_dmgAlphaRear, 0.85f);
                _dmgAlphaLeft = Mathf.Max(_dmgAlphaLeft, 0.85f);
                _dmgAlphaRight = Mathf.Max(_dmgAlphaRight, 0.85f);
            }
            else if (up == "FRONT") _dmgAlphaFront = 0.92f;
            else if (up == "REAR") _dmgAlphaRear = 0.92f;
            else if (up == "LEFT") _dmgAlphaLeft = 0.92f;
            else if (up == "RIGHT") _dmgAlphaRight = 0.92f;
            else _dmgAlphaFront = Mathf.Max(_dmgAlphaFront, 0.72f);

            if (_arenaDamageArcsRoot != null)
                _arenaDamageArcsRoot.SetActive(true);
            ApplyDamageArcAlphas();
        }

        public void StepCombatFeedbackForTests(float dt) => StepCombatFeedback(Mathf.Max(0f, dt));

        private void Update()
        {
            StepCombatFeedback(Time.unscaledDeltaTime);
        }

        private void StepCombatFeedback(float dt)
        {
            if (dt <= 0f) return;

            if (_hitmarkerRemainSec > 0f)
            {
                _hitmarkerRemainSec = Mathf.Max(0f, _hitmarkerRemainSec - dt);
                float frac = _hitmarkerTotalSec > 0.001f ? Mathf.Clamp01(_hitmarkerRemainSec / _hitmarkerTotalSec) : 0f;
                if (_hitmarkerRemainSec <= 0f)
                {
                    _activeHitmarkerKind = ArenaHitmarkerKind.None;
                    if (_arenaHitmarkerRoot != null) _arenaHitmarkerRoot.SetActive(false);
                }
                else
                {
                    ApplyHitmarkerVisual(frac);
                }
            }

            if (_dmgAlphaFront > 0f || _dmgAlphaRear > 0f || _dmgAlphaLeft > 0f || _dmgAlphaRight > 0f)
            {
                float decay = dt * 0.95f;
                _dmgAlphaFront = Mathf.Max(0f, _dmgAlphaFront - decay);
                _dmgAlphaRear = Mathf.Max(0f, _dmgAlphaRear - decay);
                _dmgAlphaLeft = Mathf.Max(0f, _dmgAlphaLeft - decay);
                _dmgAlphaRight = Mathf.Max(0f, _dmgAlphaRight - decay);
                ApplyDamageArcAlphas();
                bool any = _dmgAlphaFront > 0.005f || _dmgAlphaRear > 0.005f || _dmgAlphaLeft > 0.005f || _dmgAlphaRight > 0.005f;
                if (!any && _arenaDamageArcsRoot != null && _arenaDamageArcsRoot.activeSelf)
                    _arenaDamageArcsRoot.SetActive(false);
            }
        }

        private void ApplyHitmarkerVisual(float lifeFrac)
        {
            Color col;
            float baseSpread;
            float tickLen;
            switch (_activeHitmarkerKind)
            {
                case ArenaHitmarkerKind.Kill:
                    col = new Color(1.0f, 0.24f, 0.20f, Mathf.Clamp01(lifeFrac * 1.4f));
                    baseSpread = 14f + (1f - lifeFrac) * 14f;
                    tickLen = 18f;
                    break;
                case ArenaHitmarkerKind.SectionCrit:
                    col = new Color(1.0f, 0.72f, 0.16f, Mathf.Clamp01(lifeFrac * 1.4f));
                    baseSpread = 12f + (1f - lifeFrac) * 10f;
                    tickLen = 15f;
                    break;
                case ArenaHitmarkerKind.Miss:
                    col = new Color(0.54f, 0.86f, 0.96f, Mathf.Clamp01(lifeFrac * 0.9f));
                    baseSpread = 10f + (1f - lifeFrac) * 6f;
                    tickLen = 9f;
                    break;
                default:
                    col = new Color(1.0f, 0.96f, 0.82f, Mathf.Clamp01(lifeFrac * 1.4f));
                    baseSpread = 10f + (1f - lifeFrac) * 8f;
                    tickLen = 13f;
                    break;
            }

            Vector2[] dirs =
            {
                new Vector2(0.7071f, 0.7071f),
                new Vector2(-0.7071f, 0.7071f),
                new Vector2(-0.7071f, -0.7071f),
                new Vector2(0.7071f, -0.7071f)
            };
            for (int i = 0; i < 4; i++)
            {
                if (_hitmarkerTicks[i] != null) _hitmarkerTicks[i].color = col;
                if (_hitmarkerTickRects[i] != null)
                {
                    _hitmarkerTickRects[i].anchoredPosition = dirs[i] * baseSpread;
                    _hitmarkerTickRects[i].sizeDelta = new Vector2(tickLen, _activeHitmarkerKind == ArenaHitmarkerKind.Kill ? 3.5f : 2.5f);
                }
            }
        }

        private void ApplyDamageArcAlphas()
        {
            if (_dmgArcFront != null) _dmgArcFront.color = new Color(1.0f, 0.18f, 0.14f, _dmgAlphaFront * 0.55f);
            if (_dmgArcRear != null) _dmgArcRear.color = new Color(1.0f, 0.18f, 0.14f, _dmgAlphaRear * 0.55f);
            if (_dmgArcLeft != null) _dmgArcLeft.color = new Color(1.0f, 0.18f, 0.14f, _dmgAlphaLeft * 0.55f);
            if (_dmgArcRight != null) _dmgArcRight.color = new Color(1.0f, 0.18f, 0.14f, _dmgAlphaRight * 0.55f);
        }

        public void BuildLayer(Transform hudRoot, Font sharedFont)
        {
            _font = sharedFont != null ? sharedFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _pool.Clear();

            var layerGo = new GameObject("TacticalBracketsLayer", typeof(RectTransform));
            layerGo.transform.SetParent(hudRoot, false);
            _layerRect = layerGo.GetComponent<RectTransform>();
            SetRect(_layerRect, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            for (int i = 0; i < MaxBrackets; i++)
                _pool.Add(CreatePooledBracket(_layerRect, i));

            BuildSpaceCenterReticle(_layerRect);
            BuildDockingAlignmentReticle(_layerRect);
            BuildSurfaceCompassStrip(_layerRect);
            BuildArenaArmorSchematic(_layerRect);
            BuildArenaCompassTape(_layerRect);
            BuildArenaCombatFeedbackWidgets(_layerRect);
            BuildArenaGunnerOpticsReticle(_layerRect);
        }

        public void BindControllers(SpaceFlightController space, SurfaceMiningController surface, OocArenaController arena)
        {
            _space = space;
            _surface = surface;
            _arena = arena;
        }

        public void ResetSessionState()
        {
            HideAllBrackets();
            if (_spaceReticleWidget != null) _spaceReticleWidget.SetActive(false);
            if (_spaceReticleStatusText != null) _spaceReticleStatusText.text = string.Empty;
            if (_spaceQuestBannerWidget != null) _spaceQuestBannerWidget.SetActive(false);
            _spaceQuestPortId = string.Empty;
            _spaceQuestPortLabel = string.Empty;
            if (_spaceQuestBannerText != null) _spaceQuestBannerText.text = string.Empty;
            if (_dockingReticleWidget != null) _dockingReticleWidget.SetActive(false);
            if (_surfaceCompassWidget != null) _surfaceCompassWidget.SetActive(false);
            if (_arenaArmorWidget != null) _arenaArmorWidget.SetActive(false);
            if (_arenaCompassWidget != null) _arenaCompassWidget.SetActive(false);
            if (_arenaHitmarkerRoot != null) _arenaHitmarkerRoot.SetActive(false);
            if (_arenaDamageArcsRoot != null) _arenaDamageArcsRoot.SetActive(false);
            if (_arenaCritBannerRoot != null) _arenaCritBannerRoot.SetActive(false);
            if (_arenaOpticsReticleRoot != null) _arenaOpticsReticleRoot.SetActive(false);
            _activeHitmarkerKind = ArenaHitmarkerKind.None;
            _hitmarkerRemainSec = 0f;
            _dmgAlphaFront = _dmgAlphaRear = _dmgAlphaLeft = _dmgAlphaRight = 0f;
            DockingRollBarAngleDeg = 0f;
            DockingReticleAllGreen = false;
        }

        /// <summary>
        /// Pure-math signed horizontal pixel offset on a 360-degree scrolling compass tape.
        /// Wraps shortest angular delta cleanly across North (355° -> 005° = +10°).
        /// </summary>
        public static float ComputeCompassTapeOffsetPx(
            float centerHeadingDeg,
            float markerBearingDeg,
            float tapeWidthPx,
            float fovDeg,
            out bool withinTape)
        {
            float delta = Mathf.DeltaAngle(centerHeadingDeg, markerBearingDeg);
            float halfFov = Mathf.Max(20f, fovDeg * 0.5f);
            withinTape = Mathf.Abs(delta) <= halfFov;
            float clamped = Mathf.Clamp(delta, -halfFov, halfFov);
            return (clamped / halfFov) * (tapeWidthPx * 0.5f - 14f);
        }

        public static void ComputeDockingReticleOffsets(
            long dxMm,
            long dyMm,
            long yawMdeg,
            long pitchMdeg,
            long rollMdeg,
            long vzMmps,
            out Vector2 lateralPx,
            out Vector2 attitudePx,
            out float rollDeg,
            out float closureNorm)
        {
            // ±150mm lateral gate maps cleanly inside the ±26px center capture box; clamp at ±108px
            float lx = Mathf.Clamp((dxMm / 150f) * 26f, -108f, 108f);
            float ly = Mathf.Clamp((dyMm / 150f) * 26f, -108f, 108f);
            lateralPx = new Vector2(lx, ly);

            // ±3 deg (3000 mdeg) attitude gate maps inside ±24px; clamp at ±104px
            float ax = Mathf.Clamp((yawMdeg / 3000f) * 24f, -104f, 104f);
            float ay = Mathf.Clamp((-pitchMdeg / 3000f) * 24f, -104f, 104f);
            attitudePx = new Vector2(ax, ay);

            rollDeg = Mathf.Clamp(-rollMdeg / 1000f, -65f, 65f);
            closureNorm = Mathf.Clamp01(vzMmps / 1000f);
        }

        /// <summary>
        /// Pure-math viewport projection into normalized Canvas coordinates with smooth edge clamping
        /// when a tracked target lies off-screen or behind the camera.
        /// </summary>
        public static void ComputeCanvasPositionFromScreenPoint(
            Vector3 screenPos,
            float screenWidth,
            float screenHeight,
            Vector2 canvasSize,
            float edgeMarginPx,
            out Vector2 anchoredPos,
            out bool isBehind,
            out bool isClamped)
        {
            float sw = Mathf.Max(1f, screenWidth);
            float sh = Mathf.Max(1f, screenHeight);
            float cw = Mathf.Max(100f, canvasSize.x);
            float ch = Mathf.Max(100f, canvasSize.y);

            isBehind = screenPos.z < 0f;
            float nx = screenPos.x / sw;
            float ny = screenPos.y / sh;

            if (isBehind)
            {
                // Mirror behind-camera vector to perimeter edge so the pilot knows which way to turn
                nx = 1f - nx;
                ny = 1f - ny;
                float dx = nx - 0.5f;
                float dy = ny - 0.5f;
                if (Mathf.Abs(dx) < 0.001f && Mathf.Abs(dy) < 0.001f) dy = -1f;
                float scale = 0.48f / Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy));
                nx = 0.5f + dx * scale;
                ny = 0.5f + dy * scale;
            }

            float rawX = (nx - 0.5f) * cw;
            float rawY = (ny - 0.5f) * ch;

            float halfW = cw * 0.5f - edgeMarginPx;
            float halfH = ch * 0.5f - edgeMarginPx;
            float topLimit = ch * 0.5f - Mathf.Max(edgeMarginPx, 86f);
            float botLimit = -ch * 0.5f + Mathf.Max(edgeMarginPx, 130f);

            float clampedX = Mathf.Clamp(rawX, -halfW, halfW);
            float clampedY = Mathf.Clamp(rawY, botLimit, topLimit);

            isClamped = isBehind || Mathf.Abs(clampedX - rawX) > 0.5f || Mathf.Abs(clampedY - rawY) > 0.5f;
            anchoredPos = new Vector2(clampedX, clampedY);
        }

        public void SyncBrackets(TacSimActiveStage stage, Camera cam, bool hideForOverlay = false, int arenaOpticsZoomLevel = 0, bool arenaCupolaView = false)
        {
            if (_layerRect == null) return;

            if (hideForOverlay || stage == TacSimActiveStage.StationWalk || stage == TacSimActiveStage.ShipInteriorWalk)
            {
                HideAllBrackets();
                if (_spaceReticleWidget != null) _spaceReticleWidget.SetActive(false);
            if (_spaceReticleStatusText != null) _spaceReticleStatusText.text = string.Empty;
                if (_spaceQuestBannerWidget != null) _spaceQuestBannerWidget.SetActive(false);
                if (_dockingReticleWidget != null) _dockingReticleWidget.SetActive(false);
                if (_surfaceCompassWidget != null) _surfaceCompassWidget.SetActive(false);
                if (_arenaArmorWidget != null) _arenaArmorWidget.SetActive(false);
                if (_arenaCompassWidget != null) _arenaCompassWidget.SetActive(false);
                if (_arenaCritBannerRoot != null) _arenaCritBannerRoot.SetActive(false);
                if (_arenaOpticsReticleRoot != null) _arenaOpticsReticleRoot.SetActive(false);
                return;
            }

            Vector2 canvasSize = _layerRect.rect.width > 10f && _layerRect.rect.height > 10f
                ? new Vector2(_layerRect.rect.width, _layerRect.rect.height)
                : new Vector2(1920f, 1080f);
            float sw = Mathf.Max(1f, Screen.width > 0 ? Screen.width : 1920f);
            float sh = Mathf.Max(1f, Screen.height > 0 ? Screen.height : 1080f);

            bool dockingActive = stage == TacSimActiveStage.ShipHelmSeated && _space != null && _space.IsDockingActive && _space.ActiveDockingSession != null;
            bool spaceHullWrecked = stage == TacSimActiveStage.ShipHelmSeated && _space != null && _space.IsHullWrecked;
            bool spectatorArena = stage == TacSimActiveStage.SimulatorArena && _arena != null && _arena.IsSpectatorTheaterActive;
            bool liveArena = stage == TacSimActiveStage.SimulatorArena && !spectatorArena;

            if (_spaceReticleWidget != null)
                _spaceReticleWidget.SetActive(stage == TacSimActiveStage.ShipHelmSeated && !dockingActive);
            if (_spaceQuestBannerWidget != null)
                _spaceQuestBannerWidget.SetActive(stage == TacSimActiveStage.ShipHelmSeated && !dockingActive && !spaceHullWrecked && !string.IsNullOrEmpty(_spaceQuestPortId));
            if (_dockingReticleWidget != null)
                _dockingReticleWidget.SetActive(dockingActive);
            if (_surfaceCompassWidget != null)
                _surfaceCompassWidget.SetActive(stage == TacSimActiveStage.PlanetarySurface);
            if (_arenaArmorWidget != null)
                _arenaArmorWidget.SetActive(liveArena);
            if (_arenaCompassWidget != null)
                _arenaCompassWidget.SetActive(liveArena);
            if (_arenaCritBannerRoot != null && !liveArena)
                _arenaCritBannerRoot.SetActive(false);
            if (_arenaOpticsReticleRoot != null && !liveArena)
                _arenaOpticsReticleRoot.SetActive(false);

            if (dockingActive)
            {
                HideAllBrackets();
                SyncDockingAlignmentReticle(_space.ActiveDockingSession);
                return;
            }

            switch (stage)
            {
                case TacSimActiveStage.ShipHelmSeated:
                    SyncSpaceBrackets(cam, sw, sh, canvasSize);
                    break;
                case TacSimActiveStage.PlanetarySurface:
                    SyncSurfaceBracketsAndCompass(cam, sw, sh, canvasSize);
                    break;
                case TacSimActiveStage.SimulatorArena:
                    if (spectatorArena)
                        SyncReplaySpectatorBrackets(cam, sw, sh, canvasSize);
                    else
                        SyncArenaBracketsAndArmor(cam, sw, sh, canvasSize, arenaOpticsZoomLevel, arenaCupolaView);
                    break;
                default:
                    HideAllBrackets();
                    break;
            }
        }

        private static string ResolveEffectiveSpaceLockId(SpaceFlightController space)
        {
            if (space == null) return string.Empty;
            string contactId = space.LockedContactId ?? string.Empty;
            string activeId = space.ActiveLock?.ShipId ?? string.Empty;
            var blips = space.RadarBlips;
            if (blips != null && blips.Count > 0)
            {
                bool contactInBlips = false;
                bool activeInBlips = false;
                for (int i = 0; i < blips.Count; i++)
                {
                    var b = blips[i];
                    if (b.IsTorpedo || string.IsNullOrEmpty(b.Id)) continue;
                    if (!contactInBlips && !string.IsNullOrEmpty(contactId) &&
                        string.Equals(b.Id, contactId, StringComparison.OrdinalIgnoreCase))
                        contactInBlips = true;
                    if (!activeInBlips && !string.IsNullOrEmpty(activeId) &&
                        string.Equals(b.Id, activeId, StringComparison.OrdinalIgnoreCase))
                        activeInBlips = true;
                }
                if (contactInBlips) return contactId;
                if (activeInBlips) return activeId;
                return string.Empty;
            }
            return !string.IsNullOrEmpty(contactId) ? contactId : activeId;
        }

        private void SyncSpaceBrackets(Camera cam, float sw, float sh, Vector2 canvasSize)
        {
            SyncSpaceCenterReticle();
            if (_space == null || (cam == null && ScreenProjectionOverrideForTests == null) || _space.IsDockingActive)
            {
                HideAllBrackets();
                return;
            }

            var blips = _space.RadarBlips;
            string liveLockId = ResolveEffectiveSpaceLockId(_space);
            bool hasLiveLockId = !string.IsNullOrEmpty(liveLockId);
            int used = 0;
            bool spaceDryDv = _space.HasDeltaV && _space.DeltaVMps <= 0;
            bool spaceWrecked = _space.IsHullWrecked;
            for (int i = 0; i < blips.Count && used < MaxBrackets; i++)
            {
                var b = blips[i];
                if (string.IsNullOrEmpty(b.Id)) continue;
                bool blipLocked = !b.IsTorpedo &&
                    !spaceWrecked &&
                    (hasLiveLockId
                        ? string.Equals(b.Id, liveLockId, StringComparison.OrdinalIgnoreCase)
                        : b.IsLocked);

                Vector3 worldPos;
                if (b.IsTorpedo)
                {
                    if (!_space.TryGetTorpedoPosition(b.Id, out worldPos)) continue;
                }
                else
                {
                    if (!_space.TryGetTargetPosition(b.Id, out worldPos)) continue;
                }

                Vector3 sp = ProjectToScreen(cam, worldPos);
                ComputeCanvasPositionFromScreenPoint(sp, sw, sh, canvasSize, 52f, out Vector2 pos, out _, out bool clamped);

                Color col = b.IsTorpedo
                    ? (b.IsFriendly ? new Color(0.28f, 0.86f, 1.0f, 0.94f) : new Color(1.0f, 0.44f, 0.16f, 0.98f))
                    : (b.IsDerelict
                        ? new Color(0.28f, 0.96f, 0.74f, blipLocked ? 0.98f : 0.94f)
                        : (b.IsFriendly
                            ? new Color(0.32f, 0.92f, 1.0f, blipLocked ? 0.98f : 0.90f)
                            : (blipLocked
                                ? new Color(1.0f, 0.34f, 0.24f, 0.96f)
                                : (b.IsRock
                                    ? new Color(0.95f, 0.78f, 0.28f, 0.92f)
                                    : (b.IsHostile
                                        ? new Color(1.0f, 0.42f, 0.36f, 0.92f)
                                        : new Color(0.32f, 0.90f, 1.0f, 0.90f))))));

                string prefix = clamped ? "» " : string.Empty;
                string display = string.IsNullOrEmpty(b.Label) ? b.Id : b.Label;
                string tag = b.IsTorpedo
                    ? (b.IsFriendly ? $"{prefix}[SALVO] {display}" : $"{prefix}[TORP] {display}")
                    : (blipLocked
                        ? (b.IsDerelict
                            ? $"{prefix}[LOCK HULK] {display}"
                            : (b.IsFriendly ? $"{prefix}[LOCK ALLY] {display}" : $"{prefix}[LOCK] {display}"))
                        : (b.IsDerelict
                            ? $"{prefix}[HULK] {display}"
                            : (b.IsFriendly
                                ? $"{prefix}[ALLY] {display}"
                                : (b.IsRock ? $"{prefix}ROCK {b.Id}" : $"{prefix}{display}"))));
                string sub = b.RangeKm >= 1.0 ? $"{b.RangeKm:0.0} km" : $"{b.RangeKm * 1000.0:0} m";
                if (b.IsTorpedo && b.TorpedoTtiSeconds >= 0)
                {
                    sub = $"{sub} · T-{b.TorpedoTtiSeconds}s";
                }
                else if (!b.IsTorpedo && !b.IsRock)
                {
                    if (b.HasBearingPitch)
                    {
                        string pitPart = b.PitchDeg != 0 ? (b.PitchDeg > 0 ? $" +{b.PitchDeg}°" : $" {b.PitchDeg}°") : string.Empty;
                        sub = $"{sub} · {b.BearingDeg:000}°{pitPart}";
                    }
                    if (b.HasClosingSpeed && b.ClosingMps != 0)
                    {
                        string closePart = b.ClosingMps > 0 ? $"+{b.ClosingMps}m/s" : $"{b.ClosingMps}m/s";
                        string eta = b.ClosingMps > 5
                            ? TacSim.Space.TacSimSpaceCombatTactics.FormatClosureEtaCompact(b.RangeKm * 1000.0, b.ClosingMps)
                            : string.Empty;
                        sub = !string.IsNullOrEmpty(eta) ? $"{sub} · {closePart} {eta}" : $"{sub} · {closePart}";
                    }
                    if (b.AccelMps2 >= 0.5f)
                        sub = $"{sub} · {TacSim.Space.TacSimSpaceCombatTactics.FormatContactBurnCompact(b.AccelMps2)}";
                    string altTag = TacSim.Space.TacSimSpaceCombatTactics.FormatAltitudeDeltaCompact(b.OffsetZKm);
                    if (!string.IsNullOrEmpty(altTag))
                        sub = $"{sub} · {altTag}";
                    if (!spaceWrecked && blipLocked && !b.IsDerelict && !b.IsFriendly && _space.ActiveLock != null && !string.IsNullOrEmpty(_space.ActiveLock.Facet) &&
                        string.Equals(_space.ActiveLock.ShipId, b.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        var band = TacSim.Space.TacSimSpaceCombatTactics.DescribeStrikeBand(_space.ActiveLock.Facet);
                        if (!string.IsNullOrEmpty(band.ShortCode))
                            sub = $"{sub} · [{band.ShortCode}]";
                    }
                    if (!spaceWrecked && !b.IsFriendly && !b.IsDerelict && b.IsHostile && _space.PdcRangeKm > 0.05 && b.RangeKm > 0.001 && b.RangeKm <= _space.PdcRangeKm)
                        sub = $"{sub} · [IN PDC]";
                }
                else if (b.IsRock && spaceDryDv)
                {
                    sub = $"{sub} · 0 dV";
                }

                ConfigureBracket(_pool[used], pos, blipLocked ? 72f : (b.IsTorpedo ? 48f : 56f), col, tag, sub, b.IsTorpedo ? string.Empty : b.Id, b.IsRock, isArena: false, interactive: !spaceWrecked && !b.IsTorpedo && !(b.IsRock && spaceDryDv));
                used++;
            }

            HideUnusedBracketsFrom(used);
        }

        private void SyncSpaceCenterReticle()
        {
            if (_space == null || _spaceReticleStatusText == null) return;
            Color pipCol = new Color(0.42f, 0.88f, 1.0f, 0.50f);
            Color txtCol = new Color(0.70f, 0.92f, 1.0f, 0.92f);
            string status;
            if (_space.IsHullWrecked)
            {
                pipCol = new Color(1.0f, 0.24f, 0.20f, 0.94f);
                txtCol = new Color(1.0f, 0.36f, 0.30f, 1.0f);
                status = "HULL WRECKED · SYSTEMS OFFLINE";
            }
            else if (_space.IncomingTorpedoesInPdcRange > 0)
            {
                pipCol = new Color(1.0f, 0.28f, 0.22f, 0.92f);
                txtCol = new Color(1.0f, 0.45f, 0.36f, 1.0f);
                string pdcTag = string.Empty;
                if (!string.IsNullOrEmpty(_space.PdcModeLabel))
                {
                    string pdcUp = _space.PdcModeLabel.Trim().ToUpperInvariant();
                    bool pdcGap = pdcUp == "MAN" || pdcUp == "MANUAL";
                    pdcTag = pdcGap ? $" · PDC {pdcUp}!" : $" · PDC {pdcUp}";
                }
                string torpDistTag = _space.NearestIncomingTorpedoKm > 0.05
                    ? $" · {_space.NearestIncomingTorpedoKm:0.0} KM"
                    : string.Empty;
                status = _space.MinTorpedoTtiSeconds >= 0
                    ? $"INCOMING TORP (T-{_space.MinTorpedoTtiSeconds}s)!{pdcTag}{torpDistTag}"
                    : $"INCOMING TORPEDO ALERT!{pdcTag}{torpDistTag}";
            }
            else if ((_space.ActiveLock != null || !string.IsNullOrEmpty(_space.LockedContactId)) &&
                     _space.TryGetLockedContactBearingPitchDeg(out int lkBrg, out int lkPit))
            {
                int offDeg = TacSim.Space.TacSimSpaceCombatTactics.ComputeProgradeAngleDeg(
                    _space.ShipYawDeg, _space.ShipPitchDeg, lkBrg, lkPit);
                string rngStr = _space.ActiveLock != null && _space.ActiveLock.RangeM > 0
                    ? (_space.ActiveLock.RangeM >= 1000 ? $" · {_space.ActiveLock.RangeM / 1000f:0.0} KM" : $" · {_space.ActiveLock.RangeM} M")
                    : string.Empty;
                string closeStr = string.Empty;
                if (_space.TryGetLockedContactClosingSpeedMps(out int closeMps) && Math.Abs(closeMps) >= 5)
                {
                    string eta = closeMps > 5 && _space.ActiveLock != null && _space.ActiveLock.RangeM > 0
                        ? TacSim.Space.TacSimSpaceCombatTactics.FormatClosureEtaCompact(_space.ActiveLock.RangeM, closeMps)
                        : string.Empty;
                    string etaPart = !string.IsNullOrEmpty(eta) ? $" ({eta})" : string.Empty;
                    closeStr = closeMps > 0 ? $" · +{closeMps} m/s{etaPart}" : $" · {closeMps} m/s";
                }
                string altStr = string.Empty;
                if (_space.TryGetLockedContactOffsetZKm(out double lkZKm))
                {
                    string altCompact = TacSim.Space.TacSimSpaceCombatTactics.FormatAltitudeDeltaCompact(lkZKm);
                    if (!string.IsNullOrEmpty(altCompact))
                        altStr = $" · {altCompact}";
                }
                string burnStr = _space.TryGetLockedContactBurnAccelMps2(out float lkBurn)
                    ? $" · {TacSim.Space.TacSimSpaceCombatTactics.FormatContactBurnCompact(lkBurn)}"
                    : string.Empty;
                bool lockedNonThreat = _space.IsLockedContactDerelictOrFriendly(out bool lockedIsDerelict);
                string exposedTag = string.Empty;
                if (!lockedNonThreat && _space.ActiveLock != null && !string.IsNullOrEmpty(_space.ActiveLock.Facet))
                {
                    string lf = _space.ActiveLock.Facet.Trim().ToLowerInvariant();
                    if (lf == "rear" || lf == "aft") exposedTag = " · [AFT]";
                    else if (lf == "top" || lf == "dorsal") exposedTag = " · [TOP]";
                }
                string pdcInTag = (!lockedNonThreat && _space.ActiveLock != null && _space.PdcRangeKm > 0.0 && _space.ActiveLock.RangeM > 0 && _space.ActiveLock.RangeM <= _space.PdcRangeKm * 1000.0)
                    ? " · [IN PDC]"
                    : string.Empty;
                string cycleTag = string.Empty;
                if (_space.FireMounts != null && _space.FireMounts.Count > 0)
                {
                    bool hasOffensive = false;
                    bool hasDefLaser = false;
                    bool anyReady = false;
                    bool anyHot = false;
                    bool anyFar = false;
                    bool anyDown = false;
                    bool allDry = true;
                    int minCycleMs = int.MaxValue;
                    for (int mi = 0; mi < _space.FireMounts.Count; mi++)
                    {
                        var m = _space.FireMounts[mi];
                        if (m == null) continue;
                        if (string.Equals(m.Family, "point_defence", StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (string.Equals(m.Mode, "defense", StringComparison.OrdinalIgnoreCase))
                        {
                            if (string.Equals(m.Family, "laser", StringComparison.OrdinalIgnoreCase))
                                hasDefLaser = true;
                            continue;
                        }
                        hasOffensive = true;
                        bool isEmpty = string.Equals(m.State, "empty", StringComparison.OrdinalIgnoreCase) || m.Rounds == 0;
                        if (isEmpty)
                            continue;
                        allDry = false;
                        if (string.Equals(m.State, "ready", StringComparison.OrdinalIgnoreCase))
                        {
                            anyReady = true;
                            break;
                        }
                        if (string.Equals(m.State, "cycling", StringComparison.OrdinalIgnoreCase) && m.ReadyInMs > 0 && m.ReadyInMs < minCycleMs)
                            minCycleMs = m.ReadyInMs;
                        else if (string.Equals(m.State, "too_hot", StringComparison.OrdinalIgnoreCase))
                            anyHot = true;
                        else if (string.Equals(m.State, "past_reach", StringComparison.OrdinalIgnoreCase))
                            anyFar = true;
                        else if (string.Equals(m.State, "down", StringComparison.OrdinalIgnoreCase))
                            anyDown = true;
                    }
                    if (hasOffensive && !anyReady)
                    {
                        if (minCycleMs < int.MaxValue) cycleTag = $" · CYCLE {minCycleMs / 1000f:0.0}s";
                        else if (anyHot) cycleTag = " · WPN HOT";
                        else if (anyFar && !lockedNonThreat) cycleTag = " · PAST REACH";
                        else if (allDry) cycleTag = " · WPN DRY";
                        else if (anyDown) cycleTag = " · WPN DOWN";
                    }
                    else if (!hasOffensive && hasDefLaser && !lockedNonThreat)
                    {
                        cycleTag = " · DEF SCREEN";
                    }
                }
                string emconUp = (_space.EmconPosture ?? string.Empty).Trim().ToUpperInvariant();
                string emconTag = emconUp == "GHOST"
                    ? " · GHOST"
                    : (emconUp == "PASSIVE"
                        ? " · PASSIVE"
                        : ((emconUp == "SILENT" || emconUp == "QUIET") ? " · SILENT" : string.Empty));
                string inboundCue = _space.IncomingTorpedoCount > 0
                    ? $" · {_space.IncomingTorpedoCount} IN{(_space.MinTorpedoTtiSeconds >= 0 ? $" T-{_space.MinTorpedoTtiSeconds}s" : string.Empty)}"
                    : string.Empty;
                string salvoTag = _space.OutboundTorpedoCount > 0
                    ? $" · {_space.OutboundTorpedoCount} {(_space.OutboundTorpedoCount == 1 ? "SALVO" : "SALVOS")}{(_space.MinOutboundTorpedoTtiSeconds >= 0 ? $" T-{_space.MinOutboundTorpedoTtiSeconds}s" : string.Empty)}"
                    : string.Empty;
                int heatPct = _space.HeatPermille >= 850 ? Mathf.Clamp(Mathf.RoundToInt(_space.HeatPermille / 10f), 0, 100) : 0;
                string heatTag = heatPct >= 85 ? $" · HEAT {heatPct}%!" : string.Empty;
                bool zeroDv = _space.HasDeltaV && _space.DeltaVMps <= 0;
                bool lowDv = _space.HasDeltaV && _space.DeltaVMps > 0 && _space.DeltaVMps < 100;
                string dvTag = zeroDv ? " · 0 dV!" : (lowDv ? " · LOW dV!" : string.Empty);
                bool lockedDanger = heatPct >= 95 || zeroDv || _space.IncomingTorpedoCount > 0;
                if (lockedNonThreat)
                {
                    string roleWord = lockedIsDerelict ? "HULK" : "ALLY";
                    Color safePip = lockedIsDerelict
                        ? new Color(0.28f, 0.90f, 0.68f, 0.88f)
                        : new Color(0.38f, 0.80f, 1.0f, 0.88f);
                    Color safeTxt = lockedIsDerelict
                        ? new Color(0.45f, 0.98f, 0.78f, 0.98f)
                        : new Color(0.56f, 0.88f, 1.0f, 0.98f);
                    if (lockedDanger)
                    {
                        pipCol = new Color(1.0f, 0.34f, 0.24f, 0.92f);
                        txtCol = new Color(1.0f, 0.52f, 0.36f, 0.98f);
                    }
                    else if (heatPct >= 85 || lowDv)
                    {
                        pipCol = new Color(1.0f, 0.78f, 0.24f, 0.82f);
                        txtCol = new Color(1.0f, 0.84f, 0.42f, 0.96f);
                    }
                    else
                    {
                        pipCol = safePip;
                        txtCol = safeTxt;
                    }
                    string leadPrefix = offDeg <= 5 ? $"ALIGNED {roleWord}" : $"{roleWord} {offDeg}°";
                    status = $"{leadPrefix}{rngStr}{closeStr}{altStr}{burnStr}{inboundCue}{salvoTag}{cycleTag}{heatTag}{dvTag}{emconTag}";
                }
                else if (offDeg <= 5)
                {
                    pipCol = lockedDanger ? new Color(1.0f, 0.34f, 0.24f, 0.92f) : new Color(0.24f, 0.98f, 0.56f, 0.88f);
                    txtCol = lockedDanger ? new Color(1.0f, 0.52f, 0.36f, 0.98f) : new Color(0.45f, 1.0f, 0.68f, 0.98f);
                    status = $"SPINAL ON BORE{rngStr}{closeStr}{altStr}{burnStr}{exposedTag}{pdcInTag}{inboundCue}{salvoTag}{cycleTag}{heatTag}{dvTag}{emconTag}";
                }
                else if (offDeg <= 20)
                {
                    pipCol = lockedDanger ? new Color(1.0f, 0.34f, 0.24f, 0.92f) : new Color(1.0f, 0.78f, 0.24f, 0.82f);
                    txtCol = lockedDanger ? new Color(1.0f, 0.52f, 0.36f, 0.98f) : new Color(1.0f, 0.84f, 0.42f, 0.96f);
                    status = $"SLEW {offDeg}°{rngStr}{closeStr}{altStr}{burnStr}{exposedTag}{pdcInTag}{inboundCue}{salvoTag}{cycleTag}{heatTag}{dvTag}{emconTag}";
                }
                else
                {
                    if (lockedDanger)
                    {
                        pipCol = new Color(1.0f, 0.34f, 0.24f, 0.92f);
                        txtCol = new Color(1.0f, 0.52f, 0.36f, 0.98f);
                    }
                    else if (heatPct >= 85 || lowDv)
                    {
                        pipCol = new Color(1.0f, 0.78f, 0.24f, 0.82f);
                        txtCol = new Color(1.0f, 0.84f, 0.42f, 0.96f);
                    }
                    status = $"OFF-BORE {offDeg}°{rngStr}{closeStr}{altStr}{burnStr}{exposedTag}{pdcInTag}{inboundCue}{salvoTag}{cycleTag}{heatTag}{dvTag}{emconTag}";
                }
            }
            else
            {
                int hdg = (((Mathf.RoundToInt(_space.ShipYawDeg) % 360) + 360) % 360);
                string burnTag = _space.OwnBurnGLoad >= 0.05f ? $" · {_space.OwnBurnGLoad:0.0}G" : string.Empty;
                int heatPct = _space.HeatPermille >= 850 ? Mathf.Clamp(Mathf.RoundToInt(_space.HeatPermille / 10f), 0, 100) : 0;
                string heatTag = heatPct >= 85 ? $" · HEAT {heatPct}%!" : string.Empty;
                bool zeroDv = _space.HasDeltaV && _space.DeltaVMps <= 0;
                bool lowDv = _space.HasDeltaV && _space.DeltaVMps > 0 && _space.DeltaVMps < 100;
                string dvTag = zeroDv ? " · 0 dV!" : (lowDv ? " · LOW dV!" : string.Empty);
                string emconUp = (_space.EmconPosture ?? string.Empty).Trim().ToUpperInvariant();
                string emconTag = emconUp == "GHOST"
                    ? " · GHOST"
                    : (emconUp == "PASSIVE"
                        ? " · PASSIVE"
                        : ((emconUp == "SILENT" || emconUp == "QUIET") ? " · SILENT" : string.Empty));
                string torpCue = _space.IncomingTorpedoCount > 0
                    ? $" · {_space.IncomingTorpedoCount} IN{(_space.MinTorpedoTtiSeconds >= 0 ? $" T-{_space.MinTorpedoTtiSeconds}s" : string.Empty)}"
                    : string.Empty;
                string nearestFoeCue = string.Empty;
                if (string.IsNullOrEmpty(torpCue) && _space.RadarBlips != null)
                {
                    double bestKm = double.PositiveInfinity;
                    string bestLbl = string.Empty;
                    for (int bi = 0; bi < _space.RadarBlips.Count; bi++)
                    {
                        var rb = _space.RadarBlips[bi];
                        if (rb.IsRock || rb.IsTorpedo || rb.IsDerelict || !rb.IsHostile || string.IsNullOrEmpty(rb.Id)) continue;
                        if (rb.RangeKm < bestKm)
                        {
                            bestKm = rb.RangeKm;
                            bestLbl = !string.IsNullOrEmpty(rb.Label) ? rb.Label : rb.Id;
                        }
                    }
                    if (!string.IsNullOrEmpty(bestLbl))
                    {
                        string distTxt = bestKm >= 1.0 ? $"{bestKm:0.0}KM" : $"{bestKm * 1000.0:0}M";
                        nearestFoeCue = $" · FOE {bestLbl.Trim().ToUpperInvariant()} {distTxt} [TAB]";
                    }
                }
                if (heatPct >= 95 || zeroDv || _space.IncomingTorpedoCount > 0)
                {
                    pipCol = new Color(1.0f, 0.34f, 0.24f, 0.92f);
                    txtCol = new Color(1.0f, 0.52f, 0.36f, 0.98f);
                }
                else if (heatPct >= 85 || lowDv || !string.IsNullOrEmpty(nearestFoeCue))
                {
                    pipCol = new Color(1.0f, 0.78f, 0.24f, 0.82f);
                    txtCol = new Color(1.0f, 0.84f, 0.42f, 0.96f);
                }
                status = $"HDG {hdg:000}° · {_space.ShipSpeedMps:0} m/s{burnTag}{torpCue}{nearestFoeCue}{heatTag}{dvTag}{emconTag}";
            }

            _spaceReticleStatusText.text = status;
            _spaceReticleStatusText.color = txtCol;
            for (int i = 0; i < _spaceReticlePips.Length; i++)
            {
                if (_spaceReticlePips[i] != null)
                    _spaceReticlePips[i].color = pipCol;
            }
        }

        private void SyncSurfaceBracketsAndCompass(Camera cam, float sw, float sh, Vector2 canvasSize)
        {
            QuestOreBracketCount = 0;
            if (_surface == null)
            {
                HideAllBrackets();
                return;
            }

            if (_surfaceCompassText != null)
            {
                float hdg = (_surface.RoverHeadingDeg % 360f + 360f) % 360f;
                string drillStr = _surface.IsDrillingActive ? "DRILLING" : "DRILL READY";
                string questTag = !string.IsNullOrEmpty(_surface.QuestTargetOreSlug)
                    ? $"  |  QUEST: {_surface.QuestTargetOreSlug.Replace('_', ' ').ToUpperInvariant()}"
                    : string.Empty;
                _surfaceCompassText.text =
                    $"HDG {hdg:000}°  |  {_surface.RoverSpeedKph:0} kph  |  CELL ({_surface.AuthoritativeSiteCellX},{_surface.AuthoritativeSiteCellY})  |  {drillStr}{questTag}";
            }
            if (_surfaceDrillIndicator != null)
            {
                _surfaceDrillIndicator.color = _surface.IsDrillingActive
                    ? new Color(1.0f, 0.72f, 0.18f, 1f)
                    : new Color(0.22f, 0.80f, 0.56f, 0.9f);
            }

            if (cam == null && ScreenProjectionOverrideForTests == null)
            {
                HideAllBrackets();
                return;
            }

            int used = 0;
            if (_surface.TryGetActiveWaypointWorldPos(out Vector3 wpPos, out string wpLabel) && used < MaxBrackets)
            {
                Vector3 sp = ProjectToScreen(cam, wpPos);
                ComputeCanvasPositionFromScreenPoint(sp, sw, sh, canvasSize, 52f, out Vector2 pos, out _, out bool clamped);
                float distM = _surface.RoverTransform != null ? Vector3.Distance(_surface.RoverTransform.position, wpPos) : 0f;
                ConfigureBracket(
                    _pool[used],
                    pos,
                    58f,
                    new Color(0.32f, 0.96f, 1.0f, 0.95f),
                    clamped ? $"» {wpLabel}" : wpLabel,
                    $"{distM:0} m",
                    string.Empty,
                    isRock: false,
                    isArena: false,
                    interactive: false);
                used++;
            }

            var beacons = _surface.OreBeacons;
            for (int i = 0; i < beacons.Count && used < MaxBrackets; i++)
            {
                var bc = beacons[i];
                Vector3 sp = ProjectToScreen(cam, bc.WorldPos);
                if (sp.z < 0f && !bc.IsQuestTarget) continue; // Keep off-screen non-quest ore beacons clean
                ComputeCanvasPositionFromScreenPoint(sp, sw, sh, canvasSize, 48f, out Vector2 pos, out _, out bool clamped);
                if (clamped && !bc.IsQuestTarget) continue;
                float distM = _surface.RoverTransform != null ? Vector3.Distance(_surface.RoverTransform.position, bc.WorldPos) : 0f;
                if (bc.IsQuestTarget)
                {
                    QuestOreBracketCount++;
                    Color qCol = new Color(1.0f, 0.88f, 0.24f, 0.98f);
                    string qTag = clamped ? "» [QUEST] ORE" : "[QUEST] ORE";
                    ConfigureBracket(_pool[used], pos, 56f, qCol, qTag, $"{distM:0} m", string.Empty, false, false, interactive: false);
                }
                else
                {
                    Color col = bc.IsRich ? new Color(0.24f, 1.0f, 0.58f, 0.94f) : new Color(0.95f, 0.78f, 0.28f, 0.88f);
                    ConfigureBracket(_pool[used], pos, 46f, col, bc.IsRich ? "RICH ORE" : "ORE VEIN", $"{distM:0} m", string.Empty, false, false, interactive: false);
                }
                used++;
            }

            HideUnusedBracketsFrom(used);
        }

        private void SyncArenaBracketsAndArmor(Camera cam, float sw, float sh, Vector2 canvasSize, int opticsZoomLevel = 0, bool cupolaView = false)
        {
            if (_arena == null || _arena.State == null)
            {
                if (_arenaOpticsReticleRoot != null) _arenaOpticsReticleRoot.SetActive(false);
                HideAllBrackets();
                return;
            }

            var st = _arena.State;
            SetArmorPlate(_armorFrontImg, _armorFrontTxt, "F", st.IsWreck ? 0 : st.ArmorFrontPct);
            SetArmorPlate(_armorLeftImg, _armorLeftTxt, "L", st.IsWreck ? 0 : st.ArmorLeftPct);
            SetArmorPlate(_armorRightImg, _armorRightTxt, "R", st.IsWreck ? 0 : st.ArmorRightPct);
            SetArmorPlate(_armorRearImg, _armorRearTxt, "B", st.IsWreck ? 0 : st.ArmorRearPct);
            SetArmorPlate(_armorCoreImg, _armorCoreTxt, "INT", st.IsWreck ? 0 : st.InternalsPct);
            if (_arenaArmorHeaderTxt != null)
            {
                int intCur = 0;
                int intMax = 0;
                if (st.Sections != null)
                {
                    for (int si = 0; si < st.Sections.Count; si++)
                    {
                        var sec = st.Sections[si];
                        if (sec != null && sec.InternalsMax > 0)
                        {
                            intCur += Mathf.Max(0, sec.Internals);
                            intMax += sec.InternalsMax;
                        }
                    }
                }
                int hullPct = intMax > 0
                    ? Mathf.Clamp(Mathf.RoundToInt(intCur * 100f / intMax), 0, 100)
                    : Mathf.Clamp(st.InternalsPct, 0, 100);
                if (st.IsWreck)
                {
                    _arenaArmorHeaderTxt.text = "WRECKED  |  HULL 0%";
                    _arenaArmorHeaderTxt.color = new Color(1.0f, 0.30f, 0.26f);
                }
                else
                {
                    string pwrLow = (st.Power ?? string.Empty).Trim().ToLowerInvariant();
                    bool powerCold = pwrLow == "off" || pwrLow == "offline";
                    bool powerStarting = pwrLow == "starting";
                    bool showHoldFireHdr = !st.WeaponsFree && !powerCold && !powerStarting &&
                        !(_arena != null && (_arena.IsUnarmedHull || _arena.AreAllArenaWeaponsDry()));
                    bool receiverJammed = st.ReceiverReachPercent > 0 && st.ReceiverReachPercent < 100;
                    if (powerCold || powerStarting || st.Overheated || showHoldFireHdr || receiverJammed)
                    {
                        var hdrSb = new System.Text.StringBuilder(64);
                        hdrSb.Append($"HULL {hullPct}%");
                        if (powerCold) hdrSb.Append("  |  REACTOR COLD");
                        else if (powerStarting) hdrSb.Append("  |  STARTING");
                        if (st.Overheated) hdrSb.Append("  |  OVERHEAT");
                        if (showHoldFireHdr) hdrSb.Append("  |  HOLD FIRE");
                        if (receiverJammed) hdrSb.Append($"  |  JAMMED {st.ReceiverReachPercent}%");
                        _arenaArmorHeaderTxt.text = hdrSb.ToString();
                        bool crit = hullPct < 35 || st.Overheated || (receiverJammed && st.ReceiverReachPercent <= 50);
                        _arenaArmorHeaderTxt.color = crit
                            ? new Color(1.0f, 0.36f, 0.30f)
                            : new Color(1.0f, 0.80f, 0.32f);
                    }
                    else
                    {
                        _arenaArmorHeaderTxt.text = $"HULL {hullPct}%  |  ARMOR & HEAT";
                        _arenaArmorHeaderTxt.color = hullPct < 35
                            ? new Color(1.0f, 0.36f, 0.30f)
                            : (hullPct < 70 ? new Color(1.0f, 0.80f, 0.32f) : new Color(0.62f, 0.88f, 1f));
                    }
                }
            }

            float heatFrac = st.IsWreck ? 0f : (st.HeatMax > 0 ? Mathf.Clamp01(st.Heat / (float)st.HeatMax) : 0f);
            if (_arenaHeatFill != null)
            {
                _arenaHeatFill.rectTransform.anchorMax = new Vector2(Mathf.Max(0.02f, heatFrac), 1f);
                _arenaHeatFill.color = st.IsWreck
                    ? new Color(0.28f, 0.24f, 0.26f, 0.72f)
                    : (st.Overheated || heatFrac > 0.78f
                        ? new Color(1.0f, 0.24f, 0.20f, 0.98f)
                        : (heatFrac > 0.45f ? new Color(0.96f, 0.64f, 0.16f, 0.96f) : new Color(0.24f, 0.76f, 0.95f, 0.94f)));
            }
            if (_arenaHeatLabel != null)
                _arenaHeatLabel.text = st.IsWreck
                    ? "HEAT OFFLINE"
                    : (st.Overheated ? $"OVERHEAT {st.Heat}/{st.HeatMax}" : $"HEAT {st.Heat}/{st.HeatMax}");

            string arenaPwrLow = (st.Power ?? string.Empty).Trim().ToLowerInvariant();
            bool arenaPwrCold = arenaPwrLow == "off" || arenaPwrLow == "offline";
            bool arenaPwrStarting = arenaPwrLow == "starting";
            bool arenaUnarmed = _arena != null && _arena.IsUnarmedHull;
            bool arenaAllWeaponsDry = false;
            if (st.Weapons != null && st.Weapons.Count > 0)
            {
                arenaAllWeaponsDry = true;
                for (int wi = 0; wi < st.Weapons.Count; wi++)
                {
                    var wm = st.Weapons[wi];
                    if (wm != null && (wm.RoundsMax <= 0 || wm.Rounds > 0))
                    {
                        arenaAllWeaponsDry = false;
                        break;
                    }
                }
            }

            if (_arenaDriveStrip != null)
            {
                float hdg = (_arena.PredictedHeadingDeg % 360f + 360f) % 360f;
                if (st.IsWreck)
                {
                    _arenaDriveStrip.text = $"HDG {hdg:000}° | 0 kph [WRECK] | SYSTEMS OFFLINE";
                }
                else
                {
                    string gearTag = TacSimGroundCombatTactics.FormatGroundThrottleGearBadge(st.SpeedKph, st.MaxSpeedKph, st.ReverseSpeedKph, st.Immobile);
                    ArenaContactState driveLkCt = null;
                    bool hasDriveLkCt = !string.IsNullOrEmpty(st.LockedDesignator) &&
                        _arena.TryGetLockedContact(out driveLkCt) && driveLkCt != null;
                    bool lockedDriveWreck = hasDriveLkCt && driveLkCt.IsWreck;
                    bool lockedDriveFriendly = hasDriveLkCt && !lockedDriveWreck && TacSimGroundCombatTactics.IsFriendlyContact(driveLkCt);
                    bool lockedDriveNeutral = hasDriveLkCt && !lockedDriveWreck && !lockedDriveFriendly && TacSimGroundCombatTactics.IsNeutralContact(driveLkCt);
                    string lockTag = !string.IsNullOrEmpty(st.LockedDesignator)
                        ? (lockedDriveWreck
                            ? $" | LOCK {st.LockedDesignator} [WRECK]"
                            : (lockedDriveFriendly
                                ? $" | LOCK {st.LockedDesignator} [ALLY]"
                                : (lockedDriveNeutral
                                    ? $" | LOCK {st.LockedDesignator} [NEUT]"
                                    : (arenaPwrCold
                                        ? $" | LOCK {st.LockedDesignator} [COLD]"
                                        : (arenaPwrStarting
                                            ? $" | LOCK {st.LockedDesignator} [BOOT]"
                                            : (arenaUnarmed
                                                ? $" | LOCK {st.LockedDesignator} [UNARM]"
                                                : (arenaAllWeaponsDry
                                                    ? $" | LOCK {st.LockedDesignator} [DRY]"
                                                    : $" | LOCK {st.LockedDesignator} ({st.LockHitPercent}%)")))))))
                        : " | TAB: LOCK";
                    var ownAdv = TacSimGroundCombatTactics.EvaluateOwnArmorAdvisory(st.Sections);
                    string weakTag = ownAdv.Valid && ownAdv.WeakestPct <= 50 && !string.IsNullOrEmpty(ownAdv.WeakestFacet)
                        ? $" | WEAK {ownAdv.WeakestFacet.ToUpperInvariant()} {ownAdv.WeakestPct}%"
                        : string.Empty;
                    _arenaDriveStrip.text = $"HDG {hdg:000}° | {st.SpeedKph:0} kph {gearTag}{lockTag}{weakTag}";
                }
            }

            if (_arenaGunneryStrip != null)
            {
                string gunTxt;
                if (st.IsWreck)
                {
                    gunTxt = "WEAPONS OFFLINE";
                }
                else if (arenaPwrCold)
                {
                    gunTxt = "REACTOR COLD · WEAPONS OFFLINE";
                }
                else if (arenaPwrStarting)
                {
                    gunTxt = "REACTOR STARTING";
                }
                else if (arenaUnarmed)
                {
                    gunTxt = "UNARMED CHASSIS";
                }
                else if (arenaAllWeaponsDry)
                {
                    gunTxt = "ALL WEAPONS DRY";
                }
                else if (_arena.TryGetPrimaryWeaponGunnery(out var primary) && primary.RangeBandTotal > 0)
                {
                    gunTxt = $"BAND {primary.RangeBandIndex}/{primary.RangeBandTotal} · {primary.MaxRangeM:0}m · {primary.DispersionMrad}mr";
                }
                else if (_arena.TryGetPrimaryWeaponGunnery(out var primaryRange) && primaryRange.MaxRangeM > 1f)
                {
                    gunTxt = $"REACH {primaryRange.MaxRangeM:0}m";
                }
                else
                {
                    gunTxt = "GUNNERY READY";
                }
                int shots = st.MatchHits + st.MatchMisses;
                if (shots > 0 || st.MatchKills > 0)
                    gunTxt += $" · {st.MatchKills}K {st.MatchHits}/{shots}H";
                if (!st.IsWreck && st.MovementBlocked)
                    gunTxt += " · [BLOCKED]";
                _arenaGunneryStrip.text = gunTxt;
                _arenaGunneryStrip.color = (st.IsWreck || arenaAllWeaponsDry)
                    ? new Color(1.0f, 0.36f, 0.30f)
                    : ((arenaPwrCold || arenaPwrStarting || arenaUnarmed)
                        ? new Color(1.0f, 0.76f, 0.26f)
                        : (st.MovementBlocked
                            ? new Color(1.0f, 0.56f, 0.24f)
                            : new Color(0.68f, 0.90f, 0.96f)));
            }

            SyncArenaCompassTape();
            SyncArenaCriticalBanner();
            SyncArenaGunnerOpticsReticle(opticsZoomLevel, cupolaView);

            ArenaObjectiveBracketActive = false;
            ArenaDriveWaypointBracketActive = false;
            OffscreenThreatBracketCount = 0;
            if (cam == null && ScreenProjectionOverrideForTests == null)
            {
                HideAllBrackets();
                return;
            }

            int used = 0;

            // 1. Project 3D Hold Objective / Dynamic Objective world bracket (faction-tinted, edge-clamped so always visible)
            if (_arena.TryGetActiveObjectiveWorldPos(out Vector3 objWorldPos, out string objLetter) && used < MaxBrackets)
            {
                Vector3 osp = ProjectToScreen(cam, objWorldPos);
                ComputeCanvasPositionFromScreenPoint(osp, sw, sh, canvasSize, 52f, out Vector2 objPos, out _, out bool objClamped);
                float objDistM = _arena.PlayerVehicleTransform != null
                    ? Vector3.Distance(_arena.PlayerVehicleTransform.position, objWorldPos)
                    : 0f;
                string owner = _arena.ActiveHoldZoneVisualOwner ?? "NEUTRAL";
                Color objCol = owner == "RED"
                    ? new Color(1.0f, 0.34f, 0.28f, 0.96f)
                    : (owner == "BLUE"
                        ? new Color(0.32f, 0.72f, 1.0f, 0.96f)
                        : new Color(1.0f, 0.84f, 0.24f, 0.96f));
                string objPrefix = objClamped ? "» " : string.Empty;
                string objOwnerTag = owner != "NEUTRAL" ? $" · {owner}" : string.Empty;
                string objTag = $"{objPrefix}[{objLetter}] HOLD ZONE{objOwnerTag}";
                ConfigureBracket(
                    _pool[used],
                    objPos,
                    58f,
                    objCol,
                    objTag,
                    $"{objDistM:0} m",
                    string.Empty,
                    isRock: false,
                    isArena: true,
                    interactive: false);
                ArenaObjectiveBracketActive = true;
                used++;
            }

            // 2. Project active Drive Waypoint cyan world bracket (edge-clamped so pilot can always steer toward destination)
            if (!st.IsWreck && !st.Immobile && !arenaPwrCold && !arenaPwrStarting &&
                _arena.TryGetDriveWaypointWorldPos(out Vector3 wpWorldPos, out string wpLabel) && used < MaxBrackets)
            {
                Vector3 wsp = ProjectToScreen(cam, wpWorldPos);
                ComputeCanvasPositionFromScreenPoint(wsp, sw, sh, canvasSize, 52f, out Vector2 wpPos, out _, out bool wpClamped);
                float wpDistM = _arena.PlayerVehicleTransform != null
                    ? Vector3.Distance(_arena.PlayerVehicleTransform.position, wpWorldPos)
                    : 0f;
                string wpPrefix = wpClamped ? "» " : string.Empty;
                ConfigureBracket(
                    _pool[used],
                    wpPos,
                    52f,
                    new Color(0.28f, 0.94f, 1.0f, 0.95f),
                    $"{wpPrefix}[WP] {wpLabel}",
                    $"{wpDistM:0} m",
                    string.Empty,
                    isRock: false,
                    isArena: true,
                    interactive: false);
                ArenaDriveWaypointBracketActive = true;
                used++;
            }

            // 3. Project locked target (always clamped) + on-screen contacts, while queuing closest off-screen hostile threats
            var offscreenHostiles = new List<(ArenaContactState contact, Vector2 pos, bool isLeftEdge)>(4);

            for (int i = 0; i < st.Contacts.Count && used < MaxBrackets; i++)
            {
                var ct = st.Contacts[i];
                if (ct.IsWreck || string.IsNullOrEmpty(ct.Designator)) continue;
                if (!_arena.TryGetContactWorldPosition(ct.Designator, out Vector3 worldPos)) continue;

                bool isLocked = !st.IsWreck && string.Equals(ct.Designator, st.LockedDesignator, StringComparison.OrdinalIgnoreCase);
                Vector3 sp = ProjectToScreen(cam, worldPos);
                ComputeCanvasPositionFromScreenPoint(sp, sw, sh, canvasSize, 52f, out Vector2 pos, out bool isBehind, out bool clamped);
                bool isOffscreen = isBehind || clamped;

                bool isFriendly = TacSimGroundCombatTactics.IsFriendlyContact(ct);
                bool isNeutral = !isFriendly && TacSimGroundCombatTactics.IsNeutralContact(ct);
                bool isNonHostile = isFriendly || isNeutral;
                if (!isLocked && isOffscreen)
                {
                    if (!isNonHostile)
                        offscreenHostiles.Add((ct, pos, pos.x < 0f));
                    continue;
                }

                bool isUnknown = !isNonHostile && string.Equals(ct.Relation, "unknown", StringComparison.OrdinalIgnoreCase);
                Color col = isFriendly
                    ? new Color(0.28f, 0.92f, 0.72f, isLocked ? 0.98f : 0.90f)
                    : (isNeutral
                        ? new Color(0.64f, 0.84f, 0.94f, isLocked ? 0.96f : 0.88f)
                        : (isLocked
                            ? new Color(1.0f, 0.30f, 0.22f, 0.98f)
                            : (isUnknown ? new Color(0.98f, 0.78f, 0.28f, 0.92f) : new Color(1.0f, 0.56f, 0.24f, 0.92f))));

                string prefix = clamped ? "» " : string.Empty;
                string aspectSuffix = !string.IsNullOrEmpty(ct.Aspect) && !string.Equals(ct.Aspect, "front", StringComparison.OrdinalIgnoreCase)
                    ? $" · {ct.Aspect.ToUpperInvariant()}"
                    : string.Empty;
                string tag = isLocked
                    ? (isFriendly
                        ? $"{prefix}[{ct.Designator}] ALLY"
                        : (isNeutral
                            ? $"{prefix}[{ct.Designator}] NEUT"
                            : (arenaPwrCold
                                ? $"{prefix}[{ct.Designator}] COLD{aspectSuffix}"
                                : (arenaPwrStarting
                                    ? $"{prefix}[{ct.Designator}] BOOT{aspectSuffix}"
                                    : (arenaUnarmed
                                        ? $"{prefix}[{ct.Designator}] UNARM{aspectSuffix}"
                                        : (arenaAllWeaponsDry
                                            ? $"{prefix}[{ct.Designator}] DRY{aspectSuffix}"
                                            : $"{prefix}[{ct.Designator}] HIT {st.LockHitPercent}%{aspectSuffix}"))))))
                    : (isUnknown
                        ? $"{prefix}[{ct.Designator}] UNID"
                        : (isFriendly
                            ? $"{prefix}[{ct.Designator}] ALLY {(string.IsNullOrEmpty(ct.ClassLabel) ? ct.Party : ct.ClassLabel)}"
                            : (isNeutral
                                ? $"{prefix}[{ct.Designator}] NEUT {(string.IsNullOrEmpty(ct.ClassLabel) ? ct.Party : ct.ClassLabel)}"
                                : (!st.IsWreck && !arenaPwrCold && !arenaPwrStarting && !arenaUnarmed && !arenaAllWeaponsDry && ct.HitOddsPct > 0
                                    ? $"{prefix}[{ct.Designator}] {ct.HitOddsPct}%{aspectSuffix}"
                                    : $"{prefix}[{ct.Designator}] {(string.IsNullOrEmpty(ct.ClassLabel) ? ct.Party : ct.ClassLabel)}"))));
                string bandPart = !string.IsNullOrEmpty(ct.Band) ? $" {ct.Band.ToUpperInvariant()}" : string.Empty;
                string dmgPart = string.Equals(ct.HealthWord, "crippled", StringComparison.OrdinalIgnoreCase)
                    ? " · CRIT"
                    : (string.Equals(ct.HealthWord, "damaged", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(ct.HealthWord, "scarred", StringComparison.OrdinalIgnoreCase)
                        ? " · DMG"
                        : string.Empty);
                IReadOnlyList<string> scanTable = ct.ConditionTable >= 0 && ct.ConditionTable < st.ScanTables.Count
                    ? st.ScanTables[ct.ConditionTable]
                    : null;
                string vitalPart = !st.IsWreck && !arenaPwrCold && !arenaPwrStarting && !arenaUnarmed && !arenaAllWeaponsDry &&
                    !isNonHostile && !string.IsNullOrEmpty(TacSimGroundCombatTactics.FormatCriticalFatalVitalsRich(ct, scanTable))
                    ? " · VITAL!"
                    : string.Empty;
                string movePart = ct.Moving ? " · MOV" : string.Empty;
                string stalePart = ct.AgeMs >= 10000 ? $" · STALE {ct.AgeMs / 1000}s" : string.Empty;
                string sub = $"{ct.RangeM:0}m{bandPart}{dmgPart}{vitalPart}{movePart}{stalePart}";

                ConfigureBracket(_pool[used], pos, isLocked ? 74f : 54f, col, tag, sub, ct.Designator, isRock: false, isArena: true, interactive: !st.IsWreck && !isNonHostile);
                used++;
            }

            // 4. Clamp up to 2 closest off-screen non-locked hostile contacts as clickable peripheral threat edge chevrons
            if (!st.IsWreck && offscreenHostiles.Count > 0 && used < MaxBrackets)
            {
                offscreenHostiles.Sort((a, b) => a.contact.RangeM.CompareTo(b.contact.RangeM));
                int maxThreats = Mathf.Min(2, offscreenHostiles.Count);
                for (int t = 0; t < maxThreats && used < MaxBrackets; t++)
                {
                    var item = offscreenHostiles[t];
                    var ct = item.contact;
                    string tag = item.isLeftEdge
                        ? $"« [{ct.Designator}] THREAT"
                        : $"[{ct.Designator}] THREAT »";
                    string clockWord = TacSimGroundCombatTactics.FormatClockPosition(ct.BearingDeg, st.HeadingDeg);
                    string sub = !st.IsWreck && !arenaPwrCold && !arenaPwrStarting && !arenaUnarmed && !arenaAllWeaponsDry && ct.HitOddsPct > 0
                        ? $"{ct.RangeM:0}m · {clockWord} · {ct.HitOddsPct}%"
                        : $"{ct.RangeM:0}m · {clockWord}";
                    ConfigureBracket(
                        _pool[used],
                        item.pos,
                        42f,
                        new Color(1.0f, 0.36f, 0.22f, 0.94f),
                        tag,
                        sub,
                        ct.Designator,
                        isRock: false,
                        isArena: true,
                        interactive: !st.IsWreck);
                    used++;
                    OffscreenThreatBracketCount++;
                }
            }

            HideUnusedBracketsFrom(used);
        }

        private void SyncReplaySpectatorBrackets(Camera cam, float sw, float sh, Vector2 canvasSize)
        {
            ArenaObjectiveBracketActive = false;
            ArenaDriveWaypointBracketActive = false;
            OffscreenThreatBracketCount = 0;
            if (_arena == null || (cam == null && ScreenProjectionOverrideForTests == null) || _arena.ActiveReplayDoc == null)
            {
                HideAllBrackets();
                return;
            }

            var doc = _arena.ActiveReplayDoc;
            var frame = _arena.LatestReplayFrame;
            int nRoster = doc.Roster.Count;
            int[] unitShots = null;
            int[] unitHits = null;
            int[] unitKills = null;
            if (!_arena.IsLiveObserverActive && nRoster > 0)
            {
                unitShots = new int[nRoster];
                unitHits = new int[nRoster];
                unitKills = new int[nRoster];
                float curMs = _arena.ReplayCursorMs;
                for (int si = 0; si < doc.Shots.Count; si++)
                {
                    var shObj = doc.Shots[si];
                    if (shObj.TimeMs > curMs) continue;
                    if (shObj.ShooterIndex >= 0 && shObj.ShooterIndex < nRoster)
                    {
                        unitShots[shObj.ShooterIndex]++;
                        if (string.Equals(shObj.Outcome, "hit", StringComparison.OrdinalIgnoreCase))
                            unitHits[shObj.ShooterIndex]++;
                    }
                }
                for (int wi = 0; wi < doc.Destroyed.Count; wi++)
                {
                    var wObj = doc.Destroyed[wi];
                    if (wObj.TimeMs > curMs) continue;
                    int killer = -1;
                    long bestHitMs = -1;
                    for (int si = 0; si < doc.Shots.Count; si++)
                    {
                        var shObj = doc.Shots[si];
                        if (shObj.TimeMs > wObj.TimeMs) continue;
                        if (shObj.TargetIndex == wObj.RosterIndex &&
                            string.Equals(shObj.Outcome, "hit", StringComparison.OrdinalIgnoreCase) &&
                            shObj.ShooterIndex >= 0 && shObj.ShooterIndex < nRoster &&
                            shObj.TimeMs >= bestHitMs)
                        {
                            bestHitMs = shObj.TimeMs;
                            killer = shObj.ShooterIndex;
                        }
                    }
                    if (killer >= 0) unitKills[killer]++;
                }
            }
            int used = 0;

            for (int i = 0; i < doc.Roster.Count && used < MaxBrackets; i++)
            {
                if (!_arena.TryGetReplayRigWorldPosition(i, out Vector3 worldPos)) continue;
                var entry = doc.Roster[i];
                bool focused = i == _arena.ReplayFocusUnitIndex;
                bool wrecked = frame != null && i < frame.IsWrecked.Length && frame.IsWrecked[i];

                Vector3 sp = ProjectToScreen(cam, worldPos);
                ComputeCanvasPositionFromScreenPoint(sp, sw, sh, canvasSize, 52f, out Vector2 pos, out bool isBehind, out bool clamped);
                if (!focused && (isBehind || clamped)) continue;

                Color col = focused
                    ? new Color(1.0f, 0.86f, 0.24f, 0.98f)
                    : (wrecked
                        ? new Color(0.56f, 0.52f, 0.54f, 0.72f)
                        : (entry.IsBlue ? new Color(0.32f, 0.72f, 1.0f, 0.92f) : new Color(1.0f, 0.36f, 0.30f, 0.92f)));

                string prefix = clamped ? "» " : string.Empty;
                string tag = focused
                    ? $"{prefix}[CAM] {entry.Callsign}"
                    : $"{prefix}[{entry.Callsign}]";
                string tallyPart = string.Empty;
                if (unitShots != null && i < unitShots.Length && (unitShots[i] > 0 || unitKills[i] > 0))
                {
                    tallyPart = unitKills[i] > 0
                        ? $"{unitHits[i]}H/{unitShots[i]}S {unitKills[i]}K"
                        : $"{unitHits[i]}H/{unitShots[i]}S";
                }
                string baseSub = wrecked
                    ? "WRECK"
                    : (focused
                        ? (entry.IsBlue ? "BLUE · TRACKING" : "RED · TRACKING")
                        : (entry.IsBlue ? "BLUE · CLICK CAM" : "RED · CLICK CAM"));
                string sub = !string.IsNullOrEmpty(tallyPart) ? $"{tallyPart} · {baseSub}" : baseSub;

                ConfigureBracket(
                    _pool[used],
                    pos,
                    focused ? 68f : 48f,
                    col,
                    tag,
                    sub,
                    entry.Callsign,
                    isRock: false,
                    isArena: true,
                    interactive: true,
                    replayRosterIndex: i);
                used++;
            }

            HideUnusedBracketsFrom(used);
        }

        private void ConfigureBracket(
            PooledBracket b,
            Vector2 anchoredPos,
            float sizePx,
            Color color,
            string topTag,
            string subTag,
            string boundId,
            bool isRock,
            bool isArena,
            bool interactive,
            int replayRosterIndex = -1)
        {
            b.BoundId = boundId;
            b.BoundIsRock = isRock;
            b.BoundIsArena = isArena;
            b.BoundReplayRosterIndex = replayRosterIndex;
            b.Rect.anchoredPosition = anchoredPos;
            b.Rect.sizeDelta = new Vector2(sizePx, sizePx);
            b.Button.interactable = interactive && (replayRosterIndex >= 0 || !string.IsNullOrEmpty(boundId));
            b.CenterFill.raycastTarget = b.Button.interactable;
            b.CenterFill.color = new Color(color.r, color.g, color.b, interactive ? 0.05f : 0.01f);

            for (int i = 0; i < b.CornerStrokes.Length; i++)
                b.CornerStrokes[i].color = color;

            b.TagLabel.text = topTag;
            b.TagLabel.color = color;
            b.SubLabel.text = subTag;
            b.SubLabel.color = new Color(0.86f, 0.94f, 1f, 0.92f);

            if (!b.Root.activeSelf)
                b.Root.SetActive(true);
        }

        private void HideAllBrackets() => HideUnusedBracketsFrom(0);

        private void HideUnusedBracketsFrom(int startIdx)
        {
            ActiveBracketCount = startIdx;
            for (int i = startIdx; i < _pool.Count; i++)
            {
                if (_pool[i].Root != null && _pool[i].Root.activeSelf)
                    _pool[i].Root.SetActive(false);
            }
        }

        private PooledBracket CreatePooledBracket(Transform parent, int index)
        {
            var b = new PooledBracket();
            var go = new GameObject($"TacBracket_{index}", typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            b.Root = go;
            b.Rect = go.GetComponent<RectTransform>();
            b.Rect.anchorMin = new Vector2(0.5f, 0.5f);
            b.Rect.anchorMax = new Vector2(0.5f, 0.5f);
            b.Rect.pivot = new Vector2(0.5f, 0.5f);
            b.Rect.sizeDelta = new Vector2(56f, 56f);

            b.CenterFill = go.GetComponent<Image>();
            b.CenterFill.color = new Color(0f, 0f, 0f, 0.01f);
            b.CenterFill.raycastTarget = true;

            b.Button = go.GetComponent<Button>();
            b.Button.targetGraphic = b.CenterFill;
            b.Button.onClick.AddListener(() =>
            {
                if (b.BoundReplayRosterIndex >= 0)
                {
                    OnReplayBracketClicked?.Invoke(b.BoundReplayRosterIndex);
                    return;
                }
                if (string.IsNullOrEmpty(b.BoundId)) return;
                if (b.BoundIsArena) OnArenaBracketClicked?.Invoke(b.BoundId);
                else OnOrbitalBracketClicked?.Invoke(b.BoundId, b.BoundIsRock);
            });

            // 4 crisp sci-fi L-corners (8 thin strokes)
            const float L = 12f;
            const float T = 2.5f;
            b.CornerStrokes[0] = CreateStroke(go.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -T), new Vector2(L, 0f));
            b.CornerStrokes[1] = CreateStroke(go.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -L), new Vector2(T, 0f));
            b.CornerStrokes[2] = CreateStroke(go.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-L, -T), new Vector2(0f, 0f));
            b.CornerStrokes[3] = CreateStroke(go.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-T, -L), new Vector2(0f, 0f));
            b.CornerStrokes[4] = CreateStroke(go.transform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(L, T));
            b.CornerStrokes[5] = CreateStroke(go.transform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(T, L));
            b.CornerStrokes[6] = CreateStroke(go.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-L, 0f), new Vector2(0f, T));
            b.CornerStrokes[7] = CreateStroke(go.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-T, 0f), new Vector2(0f, L));

            b.TagLabel = CreateText(go.transform, string.Empty, 11, FontStyle.Bold, TextAnchor.LowerCenter, Color.cyan);
            SetRect(b.TagLabel.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-90f, 3f), new Vector2(90f, 20f));

            b.SubLabel = CreateText(go.transform, string.Empty, 10, FontStyle.Normal, TextAnchor.UpperCenter, Color.white);
            SetRect(b.SubLabel.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(-70f, -17f), new Vector2(70f, -2f));

            go.SetActive(false);
            return b;
        }

        private void BuildSpaceCenterReticle(Transform parent)
        {
            _spaceReticleWidget = new GameObject("SpaceFlightCenterReticle", typeof(RectTransform));
            _spaceReticleWidget.transform.SetParent(parent, false);
            var rt = _spaceReticleWidget.GetComponent<RectTransform>();
            SetRect(rt, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-24f, -24f), new Vector2(24f, 24f));

            Color pip = new Color(0.42f, 0.88f, 1.0f, 0.45f);
            _spaceReticlePips[0] = CreateStroke(_spaceReticleWidget.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-20f, -1f), new Vector2(-7f, 1f), pip);
            _spaceReticlePips[1] = CreateStroke(_spaceReticleWidget.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(7f, -1f), new Vector2(20f, 1f), pip);
            _spaceReticlePips[2] = CreateStroke(_spaceReticleWidget.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-1f, 7f), new Vector2(1f, 20f), pip);
            _spaceReticlePips[3] = CreateStroke(_spaceReticleWidget.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-1f, -20f), new Vector2(1f, -7f), pip);
            _spaceReticleStatusText = CreateText(_spaceReticleWidget.transform, string.Empty, 10, FontStyle.Bold, TextAnchor.UpperCenter, new Color(0.70f, 0.92f, 1.0f, 0.92f));
            SetRect(_spaceReticleStatusText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-120f, -42f), new Vector2(120f, -24f));
            _spaceReticleWidget.SetActive(false);

            // Top-center golden in-flight Quest Destination HUD strip (active during ShipHelmSeated when a destination quest is tracked)
            _spaceQuestBannerWidget = new GameObject("SpaceQuestDestinationBanner", typeof(RectTransform), typeof(Image));
            _spaceQuestBannerWidget.transform.SetParent(parent, false);
            var qrt = _spaceQuestBannerWidget.GetComponent<RectTransform>();
            SetRect(qrt, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-240f, -86f), new Vector2(240f, -58f));
            var qbg = _spaceQuestBannerWidget.GetComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(qbg, new Color(0.11f, 0.08f, 0.02f, 0.90f), TacSimUiTheme.ChromeKind.Panel);
            qbg.raycastTarget = false;
            CreateStroke(_spaceQuestBannerWidget.transform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 0f), new Vector2(0f, 2f), new Color(1f, 0.82f, 0.24f, 0.92f));
            _spaceQuestBannerText = CreateText(_spaceQuestBannerWidget.transform, string.Empty, 12, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(1f, 0.90f, 0.45f, 1f));
            SetRect(_spaceQuestBannerText.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 2f), new Vector2(-8f, -2f));
            _spaceQuestBannerWidget.SetActive(false);
        }

        private void BuildDockingAlignmentReticle(Transform parent)
        {
            _dockingReticleWidget = new GameObject("DockingAlignmentReticle", typeof(RectTransform));
            _dockingReticleWidget.transform.SetParent(parent, false);
            var rt = _dockingReticleWidget.GetComponent<RectTransform>();
            SetRect(rt, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-130f, -130f), new Vector2(130f, 130f));

            // Center collar tolerance box (±26px = ±150 mm)
            Color boxCol = new Color(0.34f, 0.88f, 1.0f, 0.58f);
            CreateStroke(_dockingReticleWidget.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-26f, 25f), new Vector2(26f, 27f), boxCol);
            CreateStroke(_dockingReticleWidget.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-26f, -27f), new Vector2(26f, -25f), boxCol);
            CreateStroke(_dockingReticleWidget.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-27f, -26f), new Vector2(-25f, 26f), boxCol);
            CreateStroke(_dockingReticleWidget.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(25f, -26f), new Vector2(27f, 26f), boxCol);

            // Outer reference axes
            Color axisCol = new Color(0.32f, 0.74f, 0.88f, 0.30f);
            CreateStroke(_dockingReticleWidget.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-115f, -1f), new Vector2(-32f, 1f), axisCol);
            CreateStroke(_dockingReticleWidget.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(32f, -1f), new Vector2(115f, 1f), axisCol);
            CreateStroke(_dockingReticleWidget.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-1f, 32f), new Vector2(1f, 115f), axisCol);
            CreateStroke(_dockingReticleWidget.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-1f, -115f), new Vector2(1f, -32f), axisCol);

            // Live rotating Roll Horizon Wing Bar
            var rollGo = new GameObject("RollHorizonBar", typeof(RectTransform), typeof(Image));
            rollGo.transform.SetParent(_dockingReticleWidget.transform, false);
            _dockRollBar = rollGo.GetComponent<RectTransform>();
            SetRect(_dockRollBar, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-72f, -2f), new Vector2(72f, 2f));
            _dockRollBarImg = rollGo.GetComponent<Image>();
            _dockRollBarImg.color = new Color(1.0f, 0.72f, 0.22f, 0.85f);
            _dockRollBarImg.raycastTarget = false;

            // Live Lateral Offset Pip (Dx, Dy)
            var latGo = new GameObject("LateralOffsetPip", typeof(RectTransform), typeof(Image));
            latGo.transform.SetParent(_dockingReticleWidget.transform, false);
            _dockLateralPip = latGo.GetComponent<RectTransform>();
            SetRect(_dockLateralPip, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-7f, -7f), new Vector2(7f, 7f));
            _dockLateralPip.localRotation = Quaternion.Euler(0f, 0f, 45f);
            _dockLateralPipImg = latGo.GetComponent<Image>();
            _dockLateralPipImg.color = new Color(1.0f, 0.64f, 0.20f, 0.95f);
            _dockLateralPipImg.raycastTarget = false;

            // Live Pitch/Yaw Attitude Vector Pip
            var attGo = new GameObject("AttitudeVectorPip", typeof(RectTransform), typeof(Image));
            attGo.transform.SetParent(_dockingReticleWidget.transform, false);
            _dockAttitudePip = attGo.GetComponent<RectTransform>();
            SetRect(_dockAttitudePip, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-4f, -4f), new Vector2(4f, 4f));
            _dockAttitudePipImg = attGo.GetComponent<Image>();
            _dockAttitudePipImg.color = new Color(0.38f, 0.92f, 1.0f, 0.95f);
            _dockAttitudePipImg.raycastTarget = false;

            // Vertical Closure Velocity Gauge on right edge of reticle (100..800 mm/s green zone)
            var clBg = CreatePanel(_dockingReticleWidget.transform, "ClosureBarBg", new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(10f, -70f), new Vector2(20f, 70f), new Color(0.06f, 0.11f, 0.17f, 0.88f));
            clBg.GetComponent<Image>().raycastTarget = false;
            var clFill = CreatePanel(clBg.transform, "ClosureBarFill", new Vector2(0f, 0f), new Vector2(1f, 0.35f), Vector2.zero, Vector2.zero, new Color(0.24f, 0.92f, 0.56f, 0.95f));
            _dockClosureFill = clFill.GetComponent<Image>();
            _dockClosureFill.raycastTarget = false;

            _dockStatusText = CreateText(_dockingReticleWidget.transform, "6-DOF COLLAR ALIGNMENT  |  0/5 GATES", 11, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.75f, 0.95f, 1f));
            SetRect(_dockStatusText.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(-210f, -38f), new Vector2(210f, -4f));

            var dampGo = CreatePanel(_dockingReticleWidget.transform, "DockDampButton", new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(-218f, -64f), new Vector2(-78f, -42f), new Color(0.14f, 0.36f, 0.44f, 0.94f));
            _dockDampImg = dampGo.GetComponent<Image>();
            _dockDampBtn = dampGo.AddComponent<Button>();
            _dockDampBtn.targetGraphic = _dockDampImg;
            _dockDampBtn.onClick.AddListener(() =>
            {
                if (_space != null && !_space.TriggerDockingDampenerToggle()) return;
                OnDockDampenersToggleClicked?.Invoke();
            });
            _dockDampText = CreateText(dampGo.transform, "DAMP: COUPLED [X]", 9, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.88f, 0.97f, 1f));
            SetRect(_dockDampText.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            var assistGo = CreatePanel(_dockingReticleWidget.transform, "DockAssistButton", new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(-72f, -64f), new Vector2(68f, -42f), new Color(0.18f, 0.28f, 0.38f, 0.94f));
            _dockAssistImg = assistGo.GetComponent<Image>();
            _dockAssistBtn = assistGo.AddComponent<Button>();
            _dockAssistBtn.targetGraphic = _dockAssistImg;
            _dockAssistBtn.onClick.AddListener(() =>
            {
                if (_space != null && !_space.TriggerDockingAssistToggle()) return;
                OnDockAssistToggleClicked?.Invoke();
            });
            _dockAssistText = CreateText(assistGo.transform, "ASSIST: OFF [G]", 9, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.88f, 0.96f, 1f));
            SetRect(_dockAssistText.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            var abortGo = CreatePanel(_dockingReticleWidget.transform, "DockAbortButton", new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(74f, -64f), new Vector2(218f, -42f), new Color(0.56f, 0.14f, 0.16f, 0.94f));
            var abortBtn = abortGo.AddComponent<Button>();
            abortBtn.targetGraphic = abortGo.GetComponent<Image>();
            abortBtn.onClick.AddListener(() => OnDockAbortClicked?.Invoke());
            var abortTxt = CreateText(abortGo.transform, "ABORT DOCK [BKSP]", 9, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(1f, 0.92f, 0.90f));
            SetRect(abortTxt.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            _dockBrakeGo = CreatePanel(_dockingReticleWidget.transform, "DockBrakeButton", new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(-92f, -90f), new Vector2(92f, -68f), new Color(0.78f, 0.14f, 0.14f, 0.96f));
            _dockBrakeBtn = _dockBrakeGo.AddComponent<Button>();
            _dockBrakeBtn.targetGraphic = _dockBrakeGo.GetComponent<Image>();
            _dockBrakeBtn.onClick.AddListener(() =>
            {
                if (_space != null && !_space.TriggerDockingBrakePulse()) return;
                OnDockBrakeClicked?.Invoke();
            });
            var brakeTxt = CreateText(_dockBrakeGo.transform, "BRAKE RETRO [F]", 9, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(1f, 0.96f, 0.94f));
            SetRect(brakeTxt.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _dockBrakeGo.SetActive(false);

            _dockingReticleWidget.SetActive(false);
        }

        private void SyncDockingAlignmentReticle(DockingClientSession session)
        {
            if (session == null) return;
            var gates = session.EvaluateGates();
            bool spaceWrecked = _space != null && _space.IsHullWrecked;
            DockingReticleAllGreen = !spaceWrecked && gates.AllGreen;

            ComputeDockingReticleOffsets(
                session.DxMm,
                session.DyMm,
                session.YawMdeg,
                session.PitchMdeg,
                session.RollMdeg,
                session.VzMmps,
                out Vector2 latPx,
                out Vector2 attPx,
                out float rollDeg,
                out float closureNorm);

            DockingRollBarAngleDeg = rollDeg;

            Color green = new Color(0.22f, 1.0f, 0.56f, 0.96f);
            Color amber = new Color(1.0f, 0.62f, 0.18f, 0.96f);
            Color cyan = new Color(0.38f, 0.90f, 1.0f, 0.95f);

            Color deadCol = new Color(0.56f, 0.24f, 0.24f, 0.78f);
            if (_dockLateralPip != null) _dockLateralPip.anchoredPosition = latPx;
            if (_dockLateralPipImg != null) _dockLateralPipImg.color = spaceWrecked ? deadCol : (gates.LateralOk ? green : amber);

            if (_dockAttitudePip != null) _dockAttitudePip.anchoredPosition = attPx;
            if (_dockAttitudePipImg != null) _dockAttitudePipImg.color = spaceWrecked ? deadCol : (gates.AttitudeOk ? green : cyan);

            if (_dockRollBar != null) _dockRollBar.localRotation = Quaternion.Euler(0f, 0f, rollDeg);
            if (_dockRollBarImg != null) _dockRollBarImg.color = spaceWrecked ? deadCol : (gates.RollOk ? green : amber);

            bool closureDanger = session.VzMmps > DockingClientSession.GateClosureMaxMmps;
            bool collarScrapeDanger = closureDanger && session.DzMm <= 1200;
            DockingClosureDanger = !spaceWrecked && closureDanger;
            DockingCollarScrapeDanger = !spaceWrecked && collarScrapeDanger;
            bool showBrake = closureDanger && !spaceWrecked;
            if (_dockBrakeGo != null && _dockBrakeGo.activeSelf != showBrake)
                _dockBrakeGo.SetActive(showBrake);
            if (_dockBrakeBtn != null) _dockBrakeBtn.interactable = showBrake;
            if (_dockDampBtn != null) _dockDampBtn.interactable = !spaceWrecked;
            if (_dockAssistBtn != null) _dockAssistBtn.interactable = !spaceWrecked;
            if (_dockClosureFill != null)
            {
                _dockClosureFill.rectTransform.anchorMax = new Vector2(1f, Mathf.Max(0.03f, closureNorm));
                _dockClosureFill.color = (spaceWrecked || closureDanger)
                    ? new Color(1.0f, 0.28f, 0.24f, 0.98f)
                    : (gates.ClosureOk ? green : amber);
            }

            if (_dockStatusText != null)
            {
                if (spaceWrecked)
                {
                    _dockStatusText.text = "HULL WRECKED  |  RCS OFFLINE — ABORT DOCK [BKSP]";
                    _dockStatusText.color = new Color(1.0f, 0.36f, 0.32f, 0.98f);
                }
                else
                {
                    string guidance = TacSimSpaceCombatTactics.FormatDockingGuidanceHint(
                        gates.LateralOk,
                        gates.AttitudeOk,
                        gates.RollOk,
                        gates.ClosureOk,
                        gates.AllGreen,
                        session.VzMmps,
                        session.DzMm,
                        includeEtaPrefix: false);
                    if (closureDanger)
                        guidance = collarScrapeDanger
                            ? $"OVER-SPEED! COLLAR SCRAPE RISK — {guidance}"
                            : $"OVER-SPEED! {guidance}";
                    string etaPart = (session.DzMm > 0 && session.VzMmps > 20)
                        ? $"  |  ETA {session.DzMm / (float)session.VzMmps:0.0}s"
                        : string.Empty;
                    string dampPart = session.DampenersOn ? "DAMP: COUPLED" : "DAMP: FREE";
                    string readyPrefix = gates.AllGreen ? "CAPTURE READY  |  " : string.Empty;
                    _dockStatusText.text =
                        $"{readyPrefix}GATES {gates.GreenCount}/5  |  Z {session.DzMm / 1000f:0.00} m  |  LAT {session.DxMm},{session.DyMm}mm  |  Vz {session.VzMmps} mm/s{etaPart}  |  ATT {session.PitchMdeg / 1000f:0.0}/{session.YawMdeg / 1000f:0.0}/{session.RollMdeg / 1000f:0.0}°  |  {dampPart}\n{guidance}";
                    _dockStatusText.color = closureDanger
                        ? new Color(1.0f, 0.44f, 0.36f, 0.98f)
                        : (gates.AllGreen ? green : new Color(0.84f, 0.95f, 1f));
                }
            }
            if (_dockDampText != null)
                _dockDampText.text = spaceWrecked
                    ? "RCS OFFLINE"
                    : (session.DampenersOn ? "DAMP: COUPLED [X]" : "DAMP: FREE [X]");
            if (_dockDampImg != null)
                _dockDampImg.color = spaceWrecked
                    ? new Color(0.22f, 0.14f, 0.16f, 0.72f)
                    : (session.DampenersOn
                        ? new Color(0.14f, 0.38f, 0.46f, 0.94f)
                        : new Color(0.52f, 0.32f, 0.10f, 0.94f));
            bool assistOn = !spaceWrecked && _space != null && _space.GuidanceAssistEnabled;
            if (_dockAssistText != null)
                _dockAssistText.text = spaceWrecked
                    ? "ASSIST: OFFLINE"
                    : (assistOn ? "ASSIST: ON [G]" : "ASSIST: OFF [G]");
            if (_dockAssistImg != null)
                _dockAssistImg.color = spaceWrecked
                    ? new Color(0.22f, 0.14f, 0.16f, 0.72f)
                    : (assistOn
                        ? new Color(0.14f, 0.46f, 0.28f, 0.94f)
                        : new Color(0.18f, 0.28f, 0.38f, 0.94f));
        }

        private void BuildSurfaceCompassStrip(Transform parent)
        {
            _surfaceCompassWidget = CreatePanel(
                parent,
                "SurfaceRoverCompassStrip",
                new Vector2(0.5f, 0f),
                new Vector2(0.5f, 0f),
                new Vector2(-215f, 72f),
                new Vector2(215f, 102f),
                new Color(0.03f, 0.07f, 0.11f, 0.90f));
            TacSimUiTheme.ApplyPanelChrome(_surfaceCompassWidget.GetComponent<Image>(), new Color(0.03f, 0.07f, 0.11f, 0.90f), TacSimUiTheme.ChromeKind.Panel);

            var dotGo = CreatePanel(_surfaceCompassWidget.transform, "DrillLed", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10f, -5f), new Vector2(20f, 5f), new Color(0.24f, 0.84f, 0.58f, 1f));
            _surfaceDrillIndicator = dotGo.GetComponent<Image>();

            _surfaceCompassText = CreateText(_surfaceCompassWidget.transform, "HDG 180°  |  0 kph  |  CELL (128,124)  |  DRILL READY", 12, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.84f, 0.95f, 1f));
            SetRect(_surfaceCompassText.rectTransform, Vector2.zero, Vector2.one, new Vector2(26f, 0f), new Vector2(-10f, 0f));

            _surfaceCompassWidget.SetActive(false);
        }

        private void BuildArenaArmorSchematic(Transform parent)
        {
            // Sits cleanly at bottom-center between CommsDrawer (x=14..436) and OwnPlatformCard (x=-430..-16)
            _arenaArmorWidget = CreatePanel(
                parent,
                "ArenaArmorSchematic",
                new Vector2(0.5f, 0f),
                new Vector2(0.5f, 0f),
                new Vector2(-128f, 18f),
                new Vector2(128f, 190f),
                new Color(0.03f, 0.06f, 0.11f, 0.92f));
            TacSimUiTheme.ApplyPanelChrome(_arenaArmorWidget.GetComponent<Image>(), new Color(0.03f, 0.06f, 0.11f, 0.92f), TacSimUiTheme.ChromeKind.Panel);

            _arenaArmorHeaderTxt = CreateText(_arenaArmorWidget.transform, "HULL 100%  |  ARMOR & HEAT", 10, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.62f, 0.88f, 1f));
            SetRect(_arenaArmorHeaderTxt.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(6f, -18f), new Vector2(-6f, -2f));

            // 4-quadrant directional armor plates + internals core
            BuildArmorPlate(_arenaArmorWidget.transform, "FrontPlate", new Vector2(0.5f, 1f), new Vector2(-42f, -44f), new Vector2(42f, -22f), out _armorFrontImg, out _armorFrontTxt);
            BuildArmorPlate(_arenaArmorWidget.transform, "LeftPlate", new Vector2(0.5f, 1f), new Vector2(-92f, -84f), new Vector2(-44f, -48f), out _armorLeftImg, out _armorLeftTxt);
            BuildArmorPlate(_arenaArmorWidget.transform, "CorePlate", new Vector2(0.5f, 1f), new Vector2(-40f, -84f), new Vector2(40f, -48f), out _armorCoreImg, out _armorCoreTxt);
            BuildArmorPlate(_arenaArmorWidget.transform, "RightPlate", new Vector2(0.5f, 1f), new Vector2(44f, -84f), new Vector2(92f, -48f), out _armorRightImg, out _armorRightTxt);
            BuildArmorPlate(_arenaArmorWidget.transform, "RearPlate", new Vector2(0.5f, 1f), new Vector2(-42f, -110f), new Vector2(42f, -88f), out _armorRearImg, out _armorRearTxt);

            // Heat bar
            var heatBg = CreatePanel(_arenaArmorWidget.transform, "HeatBarBg", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(12f, 40f), new Vector2(-12f, 56f), new Color(0.10f, 0.14f, 0.20f, 1f));
            var heatFill = CreatePanel(heatBg.transform, "HeatBarFill", Vector2.zero, new Vector2(0.05f, 1f), Vector2.zero, Vector2.zero, new Color(0.24f, 0.76f, 0.95f, 0.95f));
            _arenaHeatFill = heatFill.GetComponent<Image>();
            TacSimUiTheme.ApplyBarFillChrome(_arenaHeatFill, new Color(0.24f, 0.76f, 0.95f, 0.95f));
            _arenaHeatLabel = CreateText(heatBg.transform, "HEAT 0/1000", 10, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            SetRect(_arenaHeatLabel.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            _arenaDriveStrip = CreateText(_arenaArmorWidget.transform, "HDG 090° | 0 kph | TAB: LOCK", 10, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.84f, 0.94f, 1f));
            SetRect(_arenaDriveStrip.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(6f, 20f), new Vector2(-6f, 37f));

            _arenaGunneryStrip = CreateText(_arenaArmorWidget.transform, "GUNNERY READY", 9, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.68f, 0.90f, 0.96f));
            SetRect(_arenaGunneryStrip.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(6f, 3f), new Vector2(-6f, 19f));

            _arenaArmorWidget.SetActive(false);
        }

        private void BuildArenaCompassTape(Transform parent)
        {
            // Sits cleanly below RedVsBlueScoreboard (y = -118..-68) and above ArenaBanner (-206..-166)
            _arenaCompassWidget = CreatePanel(
                parent,
                "ArenaCompassTape",
                new Vector2(0.5f, 1f),
                new Vector2(0.5f, 1f),
                new Vector2(-ArenaCompassWidthPx * 0.5f, -160f),
                new Vector2(ArenaCompassWidthPx * 0.5f, -122f),
                new Color(0.03f, 0.06f, 0.11f, 0.90f));
            TacSimUiTheme.ApplyPanelChrome(_arenaCompassWidget.GetComponent<Image>(), new Color(0.03f, 0.06f, 0.11f, 0.90f), TacSimUiTheme.ChromeKind.Panel);
            _arenaCompassWidget.GetComponent<Image>().raycastTarget = false;

            // Subtle top & bottom horizon hairlines + center bearing notch
            CreateStroke(_arenaCompassWidget.transform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(4f, -2f), new Vector2(-4f, 0f), new Color(0.28f, 0.72f, 0.90f, 0.48f));
            CreateStroke(_arenaCompassWidget.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-1f, -14f), new Vector2(1f, 0f), new Color(0.45f, 0.95f, 1f, 0.92f));

            // 8 pooled cardinal/intercardinal labels scrolling smoothly along top track
            for (int i = 0; i < CompassTickNames.Length; i++)
            {
                bool cardinal = i % 2 == 0;
                var lbl = CreateText(
                    _arenaCompassWidget.transform,
                    CompassTickNames[i],
                    cardinal ? 11 : 10,
                    cardinal ? FontStyle.Bold : FontStyle.Normal,
                    TextAnchor.MiddleCenter,
                    cardinal ? new Color(0.84f, 0.96f, 1f, 0.95f) : new Color(0.54f, 0.72f, 0.84f, 0.80f));
                SetRect(lbl.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-18f, -20f), new Vector2(18f, -4f));
                _compassTickRects[i] = lbl.rectTransform;
                _compassTickLabels[i] = lbl;
            }

            // Ordered Helm Bug chevron (cyan)
            var bugGo = CreatePanel(_arenaCompassWidget.transform, "CompassHelmBug", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-4f, -9f), new Vector2(4f, -1f), new Color(0.28f, 0.96f, 1f, 0.95f));
            bugGo.GetComponent<Image>().raycastTarget = false;
            _compassOrderBugPip = bugGo.GetComponent<RectTransform>();
            _compassOrderBugPip.localRotation = Quaternion.Euler(0f, 0f, 45f);
            bugGo.SetActive(false);

            // Locked Hostile Target diamond (crimson)
            var lockGo = CreatePanel(_arenaCompassWidget.transform, "CompassLockPip", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-5f, -19f), new Vector2(5f, -9f), new Color(1.0f, 0.28f, 0.20f, 0.98f));
            lockGo.GetComponent<Image>().raycastTarget = false;
            _compassLockPip = lockGo.GetComponent<RectTransform>();
            _compassLockPip.localRotation = Quaternion.Euler(0f, 0f, 45f);
            lockGo.SetActive(false);

            // Active Objective / Hold Zone marker (gold)
            var objGo = CreatePanel(_arenaCompassWidget.transform, "CompassObjectivePip", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-9f, -20f), new Vector2(9f, -4f), new Color(0.95f, 0.76f, 0.16f, 0.94f));
            objGo.GetComponent<Image>().raycastTarget = false;
            _compassObjectivePip = objGo.GetComponent<RectTransform>();
            _compassObjectivePipLabel = CreateText(objGo.transform, "B", 10, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.06f, 0.08f, 0.10f, 1f));
            SetRect(_compassObjectivePipLabel.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            objGo.SetActive(false);

            // Active Drive Waypoint marker (cyan)
            var wpGo = CreatePanel(_arenaCompassWidget.transform, "CompassWaypointPip", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-8f, -20f), new Vector2(8f, -5f), new Color(0.24f, 0.92f, 1.0f, 0.96f));
            wpGo.GetComponent<Image>().raycastTarget = false;
            _compassWaypointPip = wpGo.GetComponent<RectTransform>();
            var wpLbl = CreateText(wpGo.transform, "W", 9, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.03f, 0.08f, 0.12f, 1f));
            SetRect(wpLbl.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            wpGo.SetActive(false);

            // Center digital heading readout pill + telemetry line below
            var hdgBg = CreatePanel(_arenaCompassWidget.transform, "CompassCenterHeadingBg", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-26f, -21f), new Vector2(26f, -3f), new Color(0.06f, 0.14f, 0.22f, 0.96f));
            hdgBg.GetComponent<Image>().raycastTarget = false;
            _arenaCompassHeadingTxt = CreateText(hdgBg.transform, "090°", 11, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.42f, 0.96f, 1f));
            SetRect(_arenaCompassHeadingTxt.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            _arenaCompassTelemetryTxt = CreateText(_arenaCompassWidget.transform, "SCOPE CLEAR  |  TEMPO ALERT  |  SIGHT 120m  |  RCVR 100%", 10, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.74f, 0.90f, 0.98f));
            SetRect(_arenaCompassTelemetryTxt.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(6f, 2f), new Vector2(-6f, 16f));

            _arenaCompassWidget.SetActive(false);
        }

        private void SyncArenaCompassTape()
        {
            if (_arenaCompassWidget == null || _arena == null || _arena.State == null) return;
            var st = _arena.State;
            float centerHdg = ((_arena.PredictedHeadingDeg % 360f) + 360f) % 360f;

            if (_arenaCompassHeadingTxt != null)
                _arenaCompassHeadingTxt.text = $"{Mathf.RoundToInt(centerHdg) % 360:000}°";

            for (int i = 0; i < _compassTickRects.Length; i++)
            {
                var rt = _compassTickRects[i];
                if (rt == null) continue;
                float xOff = ComputeCompassTapeOffsetPx(centerHdg, CompassTickBearings[i], ArenaCompassWidthPx, ArenaCompassFovDeg, out bool visible);
                if (rt.gameObject.activeSelf != visible) rt.gameObject.SetActive(visible);
                if (visible)
                    rt.anchoredPosition = new Vector2(xOff, -12f);
            }

            // Ordered Helm Bug (shown whenever an ordered helm heading differs from current heading)
            if (_compassOrderBugPip != null)
            {
                bool showBug = !st.IsWreck && !_arena.IsPowerNotOnline && _arena.Helm != null && _arena.Helm.OrderedMdeg.HasValue;
                float bugDeg = showBug ? (_arena.Helm.OrderedMdeg.Value * 0.001f) : centerHdg;
                if (showBug && Mathf.Abs(Mathf.DeltaAngle(centerHdg, bugDeg)) < 1.5f)
                    showBug = false;
                if (_compassOrderBugPip.gameObject.activeSelf != showBug)
                    _compassOrderBugPip.gameObject.SetActive(showBug);
                if (showBug)
                {
                    float xOff = ComputeCompassTapeOffsetPx(centerHdg, bugDeg, ArenaCompassWidthPx, ArenaCompassFovDeg, out _);
                    _compassOrderBugPip.anchoredPosition = new Vector2(xOff, -5f);
                }
            }

            // Locked Hostile Contact Pip
            bool lockNonHostile = _arena.TryGetLockedContact(out var compassLk) && compassLk != null &&
                (compassLk.IsWreck || TacSimGroundCombatTactics.IsFriendlyContact(compassLk) || TacSimGroundCombatTactics.IsNeutralContact(compassLk));
            if (_compassLockPip != null)
            {
                float lockBearing = 0f;
                bool hasLock = !st.IsWreck && !lockNonHostile && _arena.TryGetLockedContactBearingDeg(out lockBearing);
                if (_compassLockPip.gameObject.activeSelf != hasLock)
                    _compassLockPip.gameObject.SetActive(hasLock);
                if (hasLock)
                {
                    float xOff = ComputeCompassTapeOffsetPx(centerHdg, lockBearing, ArenaCompassWidthPx, ArenaCompassFovDeg, out _);
                    _compassLockPip.anchoredPosition = new Vector2(xOff, -14f);
                }
            }

            // Active Dynamic Objective / Hold Spot Pip
            if (_compassObjectivePip != null)
            {
                bool hasObj = _arena.TryGetActiveObjectiveBearingDeg(out float objBearing, out _, out string objLabel);
                if (_compassObjectivePip.gameObject.activeSelf != hasObj)
                    _compassObjectivePip.gameObject.SetActive(hasObj);
                if (hasObj)
                {
                    float xOff = ComputeCompassTapeOffsetPx(centerHdg, objBearing, ArenaCompassWidthPx, ArenaCompassFovDeg, out _);
                    _compassObjectivePip.anchoredPosition = new Vector2(xOff, -12f);
                    if (_compassObjectivePipLabel != null)
                        _compassObjectivePipLabel.text = string.IsNullOrEmpty(objLabel) ? "O" : objLabel;
                }
            }

            // Active Drive Waypoint Pip (cyan "W")
            if (_compassWaypointPip != null)
            {
                float wpBearing = 0f;
                bool hasWp = !st.IsWreck && _arena.TryGetDriveWaypointBearingDeg(out wpBearing, out _, out _);
                if (_compassWaypointPip.gameObject.activeSelf != hasWp)
                    _compassWaypointPip.gameObject.SetActive(hasWp);
                if (hasWp)
                {
                    float xOff = ComputeCompassTapeOffsetPx(centerHdg, wpBearing, ArenaCompassWidthPx, ArenaCompassFovDeg, out _);
                    _compassWaypointPip.anchoredPosition = new Vector2(xOff, -12f);
                }
            }

            if (_arenaCompassTelemetryTxt != null)
            {
                if (st.IsWreck)
                {
                    ArenaTerrainBadgeSnapshot = string.Empty;
                    _arenaCompassTelemetryTxt.text = "HULL WRECKED | SENSORS OFFLINE";
                    _arenaCompassTelemetryTxt.color = new Color(1.0f, 0.34f, 0.28f);
                }
                else
                {
                    string scopeUp = (st.Scope ?? "clear").ToUpperInvariant();
                    string tempoUp = (st.Tempo ?? "alert").ToUpperInvariant();
                    string postureUp = (st.Posture ?? "return").ToUpperInvariant();
                    string rcvrTag = st.HasReceiver ? $" | RCVR {st.ReceiverReachPercent}%" : string.Empty;

                    var ti = _arena.CurrentTerrainIntel;
                    string coverPart = !string.IsNullOrEmpty(ti.CoverLabel) ? ti.CoverLabel : "OPEN";
                    string elevPart = string.Empty;
                    if (!lockNonHostile && ti.HasTargetSample)
                    {
                        if (ti.ElevationDeltaM >= 3.0f) elevPart = $" HIGH +{Mathf.RoundToInt(ti.ElevationDeltaM)}m";
                        else if (ti.ElevationDeltaM <= -3.0f) elevPart = $" LOW {Mathf.RoundToInt(ti.ElevationDeltaM)}m";
                    }
                    string losPart = (!lockNonHostile && ti.HasTargetSample && ti.IsLineOfSightObstructed && !string.IsNullOrEmpty(ti.LineOfSightStatus))
                        ? $" · {ti.LineOfSightStatus} LOS"
                        : string.Empty;
                    ArenaTerrainBadgeSnapshot = $"{coverPart}{elevPart}{losPart}";

                    _arenaCompassTelemetryTxt.text = $"SCOPE {scopeUp} | SIGHT {st.SightMeters:0}m | {postureUp}{rcvrTag} | {ArenaTerrainBadgeSnapshot}";
                    _arenaCompassTelemetryTxt.color = string.Equals(st.Scope, "hostile", StringComparison.OrdinalIgnoreCase)
                        ? new Color(1.0f, 0.44f, 0.36f)
                        : (string.Equals(st.Scope, "unidentified", StringComparison.OrdinalIgnoreCase) || (st.HasReceiver && st.ReceiverReachPercent < 85)
                            ? new Color(1.0f, 0.80f, 0.34f)
                            : new Color(0.68f, 0.92f, 1.0f));
                }
            }
        }

        private void BuildArenaCombatFeedbackWidgets(Transform parent)
        {
            // 1. Dynamic 4-stroke screen-center hitmarker
            _arenaHitmarkerRoot = new GameObject("ArenaCenterHitmarker", typeof(RectTransform));
            _arenaHitmarkerRoot.transform.SetParent(parent, false);
            var hrt = _arenaHitmarkerRoot.GetComponent<RectTransform>();
            SetRect(hrt, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-44f, -44f), new Vector2(44f, 44f));

            float[] angles = { 45f, 135f, 225f, 315f };
            for (int i = 0; i < 4; i++)
            {
                var tickGo = new GameObject($"HitTick_{i}", typeof(RectTransform), typeof(Image));
                tickGo.transform.SetParent(_arenaHitmarkerRoot.transform, false);
                var trt = tickGo.GetComponent<RectTransform>();
                trt.anchorMin = new Vector2(0.5f, 0.5f);
                trt.anchorMax = new Vector2(0.5f, 0.5f);
                trt.pivot = new Vector2(0.5f, 0.5f);
                trt.sizeDelta = new Vector2(13f, 2.5f);
                trt.localRotation = Quaternion.Euler(0f, 0f, angles[i]);
                var img = tickGo.GetComponent<Image>();
                img.color = Color.white;
                img.raycastTarget = false;
                _hitmarkerTicks[i] = img;
                _hitmarkerTickRects[i] = trt;
            }
            _arenaHitmarkerRoot.SetActive(false);

            // 2. 4-Quadrant Directional Incoming-Hit Damage Arcs (non-blocking perimeter flash strips)
            _arenaDamageArcsRoot = new GameObject("ArenaDirectionalDamageArcs", typeof(RectTransform));
            _arenaDamageArcsRoot.transform.SetParent(parent, false);
            SetRect(_arenaDamageArcsRoot.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            _dmgArcFront = CreateStroke(_arenaDamageArcsRoot.transform, new Vector2(0.22f, 1f), new Vector2(0.78f, 1f), new Vector2(0f, -14f), Vector2.zero, Color.clear);
            _dmgArcRear = CreateStroke(_arenaDamageArcsRoot.transform, new Vector2(0.22f, 0f), new Vector2(0.78f, 0f), Vector2.zero, new Vector2(0f, 14f), Color.clear);
            _dmgArcLeft = CreateStroke(_arenaDamageArcsRoot.transform, new Vector2(0f, 0.22f), new Vector2(0f, 0.78f), Vector2.zero, new Vector2(14f, 0f), Color.clear);
            _dmgArcRight = CreateStroke(_arenaDamageArcsRoot.transform, new Vector2(1f, 0.22f), new Vector2(1f, 0.78f), new Vector2(-14f, 0f), Vector2.zero, Color.clear);
            _arenaDamageArcsRoot.SetActive(false);

            // 3. Thermal Overheat / Critical Hull Warning Bar (sits cleanly below compass tape at y=-192..-164)
            _arenaCritBannerRoot = CreatePanel(
                parent,
                "ArenaCriticalStatusBanner",
                new Vector2(0.5f, 1f),
                new Vector2(0.5f, 1f),
                new Vector2(-210f, -192f),
                new Vector2(210f, -164f),
                new Color(0.58f, 0.12f, 0.10f, 0.90f));
            _arenaCritBannerBg = _arenaCritBannerRoot.GetComponent<Image>();
            _arenaCritBannerBg.raycastTarget = false;
            _arenaCritBannerText = CreateText(_arenaCritBannerRoot.transform, string.Empty, 11, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(1f, 0.92f, 0.78f));
            SetRect(_arenaCritBannerText.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 0f), new Vector2(-8f, 0f));
            _arenaCritBannerRoot.SetActive(false);
        }

        private void SyncArenaCriticalBanner()
        {
            if (_arenaCritBannerRoot == null || _arena?.State == null) return;
            var st = _arena.State;
            string msg = string.Empty;
            Color bg = new Color(0.58f, 0.12f, 0.10f, 0.90f);

            if (st.IsWreck)
            {
                msg = "VEHICLE DESTROYED — EXIT POD OR WATCH MATCH";
                bg = new Color(0.52f, 0.08f, 0.10f, 0.94f);
            }
            else if (string.Equals(st.Power, "off", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(st.Power, "offline", StringComparison.OrdinalIgnoreCase))
            {
                msg = "REACTOR COLD — PRESS [Z] TO STARTUP";
                bg = new Color(0.58f, 0.34f, 0.08f, 0.92f);
            }
            else if (string.Equals(st.Power, "starting", StringComparison.OrdinalIgnoreCase))
            {
                msg = "REACTOR STARTING — STAND BY";
                bg = new Color(0.54f, 0.38f, 0.10f, 0.90f);
            }
            else if (st.Overheated)
            {
                msg = $"THERMAL OVERHEAT ({st.Heat}/{st.HeatMax}) — VENTING HEAT";
                bg = new Color(0.68f, 0.22f, 0.08f, 0.92f);
            }
            else if (st.Immobile)
            {
                msg = "DRIVETRAIN DISABLED — HULL IMMOBILE";
                bg = new Color(0.62f, 0.30f, 0.08f, 0.92f);
            }
            else if (st.InternalsPct < 40)
            {
                msg = $"CRITICAL INTERNAL DAMAGE ({st.InternalsPct}% STRUCTURE)";
                bg = new Color(0.62f, 0.10f, 0.10f, 0.92f);
            }

            bool show = !string.IsNullOrEmpty(msg);
            if (_arenaCritBannerRoot.activeSelf != show)
                _arenaCritBannerRoot.SetActive(show);
            if (show)
            {
                float pulse = 0.80f + 0.20f * Mathf.Sin(Time.unscaledTime * 6.5f);
                if (_arenaCritBannerBg != null) _arenaCritBannerBg.color = new Color(bg.r, bg.g, bg.b, bg.a * pulse);
                if (_arenaCritBannerText != null) _arenaCritBannerText.text = msg;
            }
        }

        private void BuildArenaGunnerOpticsReticle(Transform parent)
        {
            _opticsFrameStrokes.Clear();
            _arenaOpticsReticleRoot = new GameObject("ArenaGunnerOpticsReticle", typeof(RectTransform));
            _arenaOpticsReticleRoot.transform.SetParent(parent, false);
            var rt = _arenaOpticsReticleRoot.GetComponent<RectTransform>();
            SetRect(rt, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-190f, -134f), new Vector2(190f, 134f));

            Color strokeCol = new Color(0.32f, 0.92f, 1.0f, 0.55f);

            // Outer optical visor corner L-brackets (non-blocking)
            const float cLen = 28f;
            const float cThick = 2f;
            _opticsFrameStrokes.Add(CreateStroke(_arenaOpticsReticleRoot.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -cThick), new Vector2(cLen, 0f), strokeCol));
            _opticsFrameStrokes.Add(CreateStroke(_arenaOpticsReticleRoot.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -cLen), new Vector2(cThick, 0f), strokeCol));
            _opticsFrameStrokes.Add(CreateStroke(_arenaOpticsReticleRoot.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-cLen, -cThick), Vector2.zero, strokeCol));
            _opticsFrameStrokes.Add(CreateStroke(_arenaOpticsReticleRoot.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-cThick, -cLen), Vector2.zero, strokeCol));
            _opticsFrameStrokes.Add(CreateStroke(_arenaOpticsReticleRoot.transform, new Vector2(0f, 0f), new Vector2(0f, 0f), Vector2.zero, new Vector2(cLen, cThick), strokeCol));
            _opticsFrameStrokes.Add(CreateStroke(_arenaOpticsReticleRoot.transform, new Vector2(0f, 0f), new Vector2(0f, 0f), Vector2.zero, new Vector2(cThick, cLen), strokeCol));
            _opticsFrameStrokes.Add(CreateStroke(_arenaOpticsReticleRoot.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-cLen, 0f), new Vector2(0f, cThick), strokeCol));
            _opticsFrameStrokes.Add(CreateStroke(_arenaOpticsReticleRoot.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-cThick, 0f), new Vector2(0f, cLen), strokeCol));

            // Center open-aperture mil-dot crosshairs + ballistic drop stadia ticks
            _opticsFrameStrokes.Add(CreateStroke(_arenaOpticsReticleRoot.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-92f, -1f), new Vector2(-14f, 1f), strokeCol));
            _opticsFrameStrokes.Add(CreateStroke(_arenaOpticsReticleRoot.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(14f, -1f), new Vector2(92f, 1f), strokeCol));
            _opticsFrameStrokes.Add(CreateStroke(_arenaOpticsReticleRoot.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-1f, 14f), new Vector2(1f, 54f), strokeCol));
            _opticsFrameStrokes.Add(CreateStroke(_arenaOpticsReticleRoot.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-1f, -68f), new Vector2(1f, -14f), strokeCol));

            // Stadia range drop ticks along bottom vertical hair
            _opticsFrameStrokes.Add(CreateStroke(_arenaOpticsReticleRoot.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-18f, -28f), new Vector2(18f, -26f), strokeCol));
            _opticsFrameStrokes.Add(CreateStroke(_arenaOpticsReticleRoot.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-12f, -44f), new Vector2(12f, -42f), strokeCol));
            _opticsFrameStrokes.Add(CreateStroke(_arenaOpticsReticleRoot.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-7f, -60f), new Vector2(7f, -58f), strokeCol));

            // Top-left magnification badge & top-right weapon readiness readout
            _opticsModeLabel = CreateText(_arenaOpticsReticleRoot.transform, "OPTICS 2.5x · GUNNER", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.45f, 0.96f, 1f));
            _opticsModeLabel.supportRichText = true;
            SetRect(_opticsModeLabel.rectTransform, new Vector2(0f, 1f), new Vector2(0.56f, 1f), new Vector2(8f, -22f), new Vector2(0f, -4f));

            _opticsWeaponStatusLabel = CreateText(_arenaOpticsReticleRoot.transform, "RDY · MAIN GUN", 11, FontStyle.Bold, TextAnchor.MiddleRight, new Color(0.38f, 0.98f, 0.64f));
            _opticsWeaponStatusLabel.supportRichText = true;
            SetRect(_opticsWeaponStatusLabel.rectTransform, new Vector2(0.44f, 1f), new Vector2(1f, 1f), new Vector2(0f, -22f), new Vector2(-8f, -4f));

            // Bottom-center live laser rangefinder & firing solution bar
            var rfBar = CreatePanel(_arenaOpticsReticleRoot.transform, "OpticsRangefinderBar", new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(-186f, 6f), new Vector2(186f, 26f), new Color(0.02f, 0.06f, 0.10f, 0.78f));
            _opticsRangefinderBg = rfBar.GetComponent<Image>();
            _opticsRangefinderBg.raycastTarget = false;
            _opticsRangefinderLabel = CreateText(rfBar.transform, "NO LOCK · TAB TO ACQUIRE", 10, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.74f, 0.94f, 1f));
            SetRect(_opticsRangefinderLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 0f), new Vector2(-6f, 0f));

            _arenaOpticsReticleRoot.SetActive(false);
        }

        private void SyncArenaGunnerOpticsReticle(int opticsZoomLevel, bool cupolaView)
        {
            if (_arenaOpticsReticleRoot == null) return;
            bool show = _arena != null && _arena.State != null && (opticsZoomLevel > 0 || cupolaView);
            if (_arenaOpticsReticleRoot.activeSelf != show)
                _arenaOpticsReticleRoot.SetActive(show);
            if (!show) return;

            var st = _arena.State;
            var ti = _arena.CurrentTerrainIntel;
            bool powerCold = string.Equals(st.Power, "off", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(st.Power, "offline", StringComparison.OrdinalIgnoreCase);
            bool powerStarting = string.Equals(st.Power, "starting", StringComparison.OrdinalIgnoreCase);

            if (_opticsModeLabel != null)
            {
                if (opticsZoomLevel >= 2)
                    _opticsModeLabel.text = cupolaView ? "OPTICS 4.0x · CUPOLA" : "OPTICS 4.0x · SNIPER";
                else if (opticsZoomLevel == 1)
                    _opticsModeLabel.text = cupolaView ? "OPTICS 2.5x · CUPOLA" : "OPTICS 2.5x · GUNNER";
                else
                    _opticsModeLabel.text = "CUPOLA VISOR 1.0x";
                if (st.IsWreck)
                {
                    _opticsModeLabel.text = $"{_opticsModeLabel.text} · <color=#FF5544><b>HULL WRECKED</b></color>";
                    int opticsShotsWreck = st.MatchHits + st.MatchMisses;
                    if (opticsShotsWreck > 0 || st.MatchKills > 0)
                        _opticsModeLabel.text = $"{_opticsModeLabel.text} · <color=#FFE066><b>{st.MatchKills}K {st.MatchHits}/{opticsShotsWreck}H</b></color>";
                }
                else
                {
                    if (st.HasReceiver && st.ReceiverReachPercent < 100)
                    {
                        string jCol = st.ReceiverReachPercent < 50 ? "#FF6655" : "#FFCC55";
                        _opticsModeLabel.text = $"{_opticsModeLabel.text} · <color={jCol}><b>JAM {st.ReceiverReachPercent}%</b></color>";
                    }
                    else if (!powerCold && !powerStarting && st.HasEcm && !st.EmconSilent)
                    {
                        _opticsModeLabel.text = $"{_opticsModeLabel.text} · <color=#66EEFF><b>ECM ON</b></color>";
                    }
                    else if (!powerCold && !powerStarting && st.HasEcm && st.EmconSilent)
                    {
                        _opticsModeLabel.text = $"{_opticsModeLabel.text} · <color=#94A3B8><b>ECM OFF</b></color>";
                    }
                    if (st.Rules != null && st.Rules.Count > 0)
                    {
                        string rWord = st.Rules.Count == 1 ? "RULE" : "RULES";
                        _opticsModeLabel.text = $"{_opticsModeLabel.text} · <color=#A5F3FC><b>{st.Rules.Count} {rWord}</b></color>";
                    }
                    int opticsShots = st.MatchHits + st.MatchMisses;
                    if (opticsShots > 0 || st.MatchKills > 0)
                    {
                        _opticsModeLabel.text = $"{_opticsModeLabel.text} · <color=#FFE066><b>{st.MatchKills}K {st.MatchHits}/{opticsShots}H</b></color>";
                    }
                    if (st.Immobile)
                    {
                        _opticsModeLabel.text = $"{_opticsModeLabel.text} · <color=#FF6655><b>IMMOBILE</b></color>";
                    }
                    if (st.MovementBlocked)
                    {
                        _opticsModeLabel.text = $"{_opticsModeLabel.text} · <color=#FF9944><b>BLOCKED</b></color>";
                    }
                    var unidAdv = TacSimGroundCombatTactics.EvaluateUnscannedContactAdvisory(st.Contacts);
                    if (unidAdv.Found && unidAdv.Unclassified && !string.IsNullOrEmpty(unidAdv.RichTag))
                    {
                        _opticsModeLabel.text = $"{_opticsModeLabel.text} · {unidAdv.RichTag}";
                    }
                    if (st.StandingOrder != null && !string.IsNullOrEmpty(st.StandingOrder.Objective))
                    {
                        string ordObj = TacSim.Net.MushProtocol.EscapeUnityRichText(st.StandingOrder.Objective.Trim().ToUpperInvariant());
                        string ordTgt = !string.IsNullOrEmpty(st.StandingOrder.Target)
                            ? $" {TacSim.Net.MushProtocol.EscapeUnityRichText(st.StandingOrder.Target.Trim().ToUpperInvariant())}"
                            : string.Empty;
                        _opticsModeLabel.text = $"{_opticsModeLabel.text} · <color=#FDE047><b>ORD: {ordObj}{ordTgt}</b></color>";
                    }
                    if (TacSimGroundCombatTactics.HasPendingDetachmentOrder(st.Detachment))
                    {
                        _opticsModeLabel.text = $"{_opticsModeLabel.text} · <color=#FFAA44><b>ACK ORDER [Y/N]</b></color>";
                    }
                    if (st.Mind != null)
                    {
                        bool mindRom = st.Mind.IsOff || string.Equals((st.Mind.ClassWord ?? string.Empty).Trim(), "0", StringComparison.Ordinal);
                        if (mindRom)
                        {
                            _opticsModeLabel.text = $"{_opticsModeLabel.text} · <color=#FF9944><b>MIND: ROM</b></color>";
                        }
                        else if (!string.IsNullOrEmpty(st.Mind.ActiveProfileName))
                        {
                            string profUp = TacSim.Net.MushProtocol.EscapeUnityRichText(st.Mind.ActiveProfileName.Trim().ToUpperInvariant());
                            _opticsModeLabel.text = $"{_opticsModeLabel.text} · <color=#93C5FD><b>MIND: {profUp}</b></color>";
                        }
                    }
                    if (!string.IsNullOrEmpty(st.MotorGoal))
                    {
                        string goalUp = TacSim.Net.MushProtocol.EscapeUnityRichText(st.MotorGoal.Trim().ToUpperInvariant());
                        if (string.IsNullOrEmpty(st.MotorOutcome) && !st.Immobile && !powerCold && !powerStarting)
                        {
                            _opticsModeLabel.text = $"{_opticsModeLabel.text} · <color=#38BDF8><b>DRIVE: {goalUp}</b></color>";
                        }
                        else if (string.Equals(st.MotorOutcome, "no_route", StringComparison.OrdinalIgnoreCase))
                        {
                            _opticsModeLabel.text = $"{_opticsModeLabel.text} · <color=#FF7766><b>NO ROUTE: {goalUp}</b></color>";
                        }
                    }
                    string posLow = (st.Posture ?? string.Empty).Trim().ToLowerInvariant();
                    if (posLow == "hold" || posLow == "guard")
                    {
                        _opticsModeLabel.text = $"{_opticsModeLabel.text} · <color=#A7F3D0><b>POSTURE: {posLow.ToUpperInvariant()}</b></color>";
                    }
                    string modeLow = (st.Mode ?? string.Empty).Trim().ToLowerInvariant();
                    if (modeLow == "hold")
                    {
                        string holdTxt = st.HoldControlScore > 0 ? $"HOLD {st.HoldControlScore}" : "HOLD";
                        _opticsModeLabel.text = $"{_opticsModeLabel.text} · <color=#FDE047><b>{holdTxt}</b></color>";
                    }
                    else if (modeLow == "range")
                    {
                        _opticsModeLabel.text = $"{_opticsModeLabel.text} · <color=#93C5FD><b>RANGE</b></color>";
                    }
                }
                if (st.Contacts != null && st.Contacts.Count > 0)
                {
                    int liveAllies = 0;
                    int liveHostiles = 0;
                    for (int ci = 0; ci < st.Contacts.Count; ci++)
                    {
                        var ct = st.Contacts[ci];
                        if (ct == null || ct.IsWreck) continue;
                        string rel = (ct.Relation ?? string.Empty).Trim().ToLowerInvariant();
                        if (TacSimGroundCombatTactics.IsFriendlyContact(ct))
                            liveAllies++;
                        else if (rel == "hostile" || (!TacSimGroundCombatTactics.IsNeutralContact(ct) && rel != "unknown"))
                            liveHostiles++;
                    }
                    if (liveHostiles > 0)
                    {
                        int ownSide = (st.IsWreck ? 0 : 1) + liveAllies;
                        string balCol = ownSide < liveHostiles ? "#FF7766" : (ownSide > liveHostiles ? "#66FF99" : "#A5F3FC");
                        _opticsModeLabel.text = $"{_opticsModeLabel.text} · <color={balCol}><b>{ownSide}v{liveHostiles}</b></color>";
                    }
                }
            }

            if (_opticsWeaponStatusLabel != null)
            {
                if (st.IsWreck)
                {
                    _opticsWeaponStatusLabel.text = "HULL WRECKED";
                    _opticsWeaponStatusLabel.color = new Color(1.0f, 0.30f, 0.24f);
                }
                else if (string.Equals(st.Power, "off", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(st.Power, "offline", StringComparison.OrdinalIgnoreCase))
                {
                    _opticsWeaponStatusLabel.text = "REACTOR COLD";
                    _opticsWeaponStatusLabel.color = new Color(1.0f, 0.76f, 0.26f);
                }
                else if (string.Equals(st.Power, "starting", StringComparison.OrdinalIgnoreCase))
                {
                    _opticsWeaponStatusLabel.text = "REACTOR STARTING";
                    _opticsWeaponStatusLabel.color = new Color(1.0f, 0.76f, 0.26f);
                }
                else if (!st.Armed)
                {
                    _opticsWeaponStatusLabel.text = "UNARMED HULL";
                    _opticsWeaponStatusLabel.color = new Color(0.68f, 0.78f, 0.88f);
                }
                else if (st.Overheated)
                {
                    _opticsWeaponStatusLabel.text = $"OVERHEAT {st.Heat}/{st.HeatMax}";
                    _opticsWeaponStatusLabel.color = new Color(1.0f, 0.34f, 0.22f);
                }
                else if (!st.WeaponsFree && !(_arena != null && _arena.AreAllArenaWeaponsDry()))
                {
                    _opticsWeaponStatusLabel.text = "HOLD FIRE";
                    _opticsWeaponStatusLabel.color = new Color(1.0f, 0.76f, 0.26f);
                }
                else if (TacSim.Arena.TacSimGroundCombatTactics.PickActiveDisplayWeapon(st.Weapons) is ArenaWeaponSlotState primary)
                {
                    string wpn = (primary.Id ?? "MAIN").Replace("_", " ").ToUpperInvariant();
                    bool hasAmmoCap = primary.RoundsMax > 0;
                    bool isEmpty = hasAmmoCap && primary.Rounds <= 0;
                    bool isLow = hasAmmoCap && !isEmpty && primary.Rounds <= Math.Max(1, primary.RoundsMax / 5);
                    string ammoPart = hasAmmoCap
                        ? $" ({primary.Rounds}/{primary.RoundsMax}{(isLow ? "!" : string.Empty)})"
                        : string.Empty;
                    string batteryPart = string.Empty;
                    if (st.Weapons != null && st.Weapons.Count > 1)
                    {
                        int rdyCount = 0;
                        for (int wi = 0; wi < st.Weapons.Count; wi++)
                        {
                            var wm = st.Weapons[wi];
                            if (wm != null && wm.Ready && (wm.RoundsMax <= 0 || wm.Rounds > 0))
                                rdyCount++;
                        }
                        batteryPart = $" [{rdyCount}/{st.Weapons.Count}]";
                    }
                    if (isEmpty)
                    {
                        _opticsWeaponStatusLabel.text = $"EMPTY · {wpn}{ammoPart}{batteryPart}";
                        _opticsWeaponStatusLabel.color = new Color(1.0f, 0.36f, 0.26f);
                    }
                    else if (primary.Ready)
                    {
                        _opticsWeaponStatusLabel.text = $"RDY · {wpn}{ammoPart}{batteryPart}";
                        _opticsWeaponStatusLabel.color = isLow ? new Color(1.0f, 0.78f, 0.26f) : new Color(0.38f, 0.98f, 0.64f);
                    }
                    else
                    {
                        _opticsWeaponStatusLabel.text = $"CYCLE {primary.ReadyInMs / 1000f:0.0}s · {wpn}{ammoPart}{batteryPart}";
                        _opticsWeaponStatusLabel.color = new Color(1.0f, 0.74f, 0.24f);
                    }
                }
                else
                {
                    _opticsWeaponStatusLabel.text = "WEAPONS READY";
                    _opticsWeaponStatusLabel.color = new Color(0.38f, 0.98f, 0.64f);
                }
                string impactOpticsTag = !st.IsWreck
                    ? TacSim.Arena.TacSimGroundCombatTactics.FormatIncomingHullImpactRich(st.RecentNotices)
                    : string.Empty;
                if (!string.IsNullOrEmpty(impactOpticsTag))
                    _opticsWeaponStatusLabel.text = $"{_opticsWeaponStatusLabel.text} · {impactOpticsTag}";
            }

            bool lockedOpticsNonThreat = false;
            if (!string.IsNullOrEmpty(st.LockedDesignator) && st.Contacts != null)
            {
                for (int li = 0; li < st.Contacts.Count; li++)
                {
                    var lc = st.Contacts[li];
                    if (lc != null && string.Equals(lc.Designator, st.LockedDesignator, StringComparison.OrdinalIgnoreCase))
                    {
                        lockedOpticsNonThreat = lc.IsWreck || TacSimGroundCombatTactics.IsFriendlyContact(lc) || TacSimGroundCombatTactics.IsNeutralContact(lc);
                        break;
                    }
                }
            }
            bool obstructed = !lockedOpticsNonThreat && ti.HasTargetSample && ti.IsLineOfSightObstructed;
            if (_opticsRangefinderLabel != null)
            {
                string objOpticsTag = _arena.TryGetActiveObjectiveBearingDeg(out float objBrg, out float objDistM, out string objLbl)
                    ? $" · OBJ {objLbl} {objDistM:0}m ({TacSim.Arena.TacSimGroundCombatTactics.FormatClockPosition(objBrg, st.HeadingDeg)})"
                    : string.Empty;
                if (st.IsWreck)
                {
                    _opticsRangefinderLabel.text = "HULL WRECKED · OPTICS OFFLINE";
                    _opticsRangefinderLabel.color = new Color(1.0f, 0.30f, 0.24f);
                }
                else if (!string.IsNullOrEmpty(st.LockedDesignator))
                {
                    ArenaContactState locked = null;
                    for (int i = 0; i < st.Contacts.Count; i++)
                    {
                        if (string.Equals(st.Contacts[i].Designator, st.LockedDesignator, StringComparison.OrdinalIgnoreCase))
                        {
                            locked = st.Contacts[i];
                            break;
                        }
                    }

                    float rangeM = st.LockRangeM > 0.5f ? st.LockRangeM : (locked != null ? locked.RangeM : 0f);
                    string clockTag = locked != null
                        ? $" · {TacSim.Arena.TacSimGroundCombatTactics.FormatClockPosition(locked.BearingDeg, st.HeadingDeg)}"
                        : string.Empty;
                    if (locked != null && locked.IsWreck)
                    {
                        _opticsRangefinderLabel.text = $"LOCK {st.LockedDesignator}{clockTag} · {rangeM:0}m · [WRECK] · TAB NEXT{objOpticsTag}";
                        _opticsRangefinderLabel.color = new Color(1.0f, 0.74f, 0.24f);
                    }
                    else if (locked != null && TacSimGroundCombatTactics.IsFriendlyContact(locked))
                    {
                        _opticsRangefinderLabel.text = $"LOCK {st.LockedDesignator}{clockTag} · {rangeM:0}m · [FRIENDLY] · TAB NEXT{objOpticsTag}";
                        _opticsRangefinderLabel.color = new Color(0.45f, 0.86f, 1.0f);
                    }
                    else if (locked != null && TacSimGroundCombatTactics.IsNeutralContact(locked))
                    {
                        _opticsRangefinderLabel.text = $"LOCK {st.LockedDesignator}{clockTag} · {rangeM:0}m · [NEUTRAL] · TAB NEXT{objOpticsTag}";
                        _opticsRangefinderLabel.color = new Color(0.68f, 0.86f, 0.96f);
                    }
                    else
                    {
                    bool allWeaponsDry = false;
                    int bestLoadedHitPct = -1;
                    if (st.Weapons != null && st.Weapons.Count > 0)
                    {
                        allWeaponsDry = true;
                        for (int wi = 0; wi < st.Weapons.Count; wi++)
                        {
                            var wm = st.Weapons[wi];
                            if (wm != null && (wm.RoundsMax <= 0 || wm.Rounds > 0))
                            {
                                allWeaponsDry = false;
                                if (wm.HitPercent > bestLoadedHitPct)
                                    bestLoadedHitPct = wm.HitPercent;
                            }
                        }
                    }
                    bool unarmedHull = _arena != null && _arena.IsUnarmedHull;
                    bool weaponsUnavailable = powerCold || powerStarting || unarmedHull || allWeaponsDry;
                    string aspectTag = locked != null && !string.IsNullOrEmpty(locked.Aspect)
                        ? $" · {locked.Aspect.ToUpperInvariant()}"
                        : string.Empty;
                    string dmgTag = string.Empty;
                    if (locked != null)
                    {
                        IReadOnlyList<string> lockedScanTable = locked.ConditionTable >= 0 && locked.ConditionTable < st.ScanTables.Count
                            ? st.ScanTables[locked.ConditionTable]
                            : null;
                        if (!weaponsUnavailable && !string.IsNullOrEmpty(TacSim.Arena.TacSimGroundCombatTactics.FormatCriticalFatalVitalsRich(locked, lockedScanTable)))
                            dmgTag = " · VITAL!";
                        else if (string.Equals(locked.HealthWord, "crippled", StringComparison.OrdinalIgnoreCase))
                            dmgTag = " · CRIT";
                        else if (string.Equals(locked.HealthWord, "damaged", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(locked.HealthWord, "scarred", StringComparison.OrdinalIgnoreCase))
                            dmgTag = " · DMG";
                        else if (!string.IsNullOrEmpty(locked.ConditionBands))
                        {
                            string lowBands = locked.ConditionBands.ToLowerInvariant();
                            if (lowBands.IndexOf('r') >= 0 || lowBands.IndexOf('d') >= 0)
                                dmgTag = " · CRIT";
                            else if (lowBands.IndexOf('y') >= 0)
                                dmgTag = " · DMG";
                        }
                    }
                    string movTag = locked != null && locked.Moving ? " · MOV" : string.Empty;
                    string elevTag = string.Empty;
                    if (ti.HasTargetSample && Mathf.Abs(ti.ElevationDeltaM) >= 3.0f)
                        elevTag = ti.ElevationDeltaM > 0f ? $" · +{Mathf.RoundToInt(ti.ElevationDeltaM)}m" : $" · {Mathf.RoundToInt(ti.ElevationDeltaM)}m";
                    string tgtCoverTag = ti.HasTargetSample && ti.TargetHasCover && !string.IsNullOrEmpty(ti.TargetCoverLabel)
                        ? $" · TGT {ti.TargetCoverLabel}"
                        : string.Empty;
                    string losTag = obstructed && !string.IsNullOrEmpty(ti.LineOfSightStatus)
                        ? $" · {ti.LineOfSightStatus} LOS"
                        : " · CLEAR LOS";
                    bool stalePlot = locked != null && locked.AgeMs >= 10000;
                    string staleTag = stalePlot ? $" · STALE {locked.AgeMs / 1000}s!" : string.Empty;
                    bool staleScan = locked != null && !string.IsNullOrEmpty(locked.ConditionBands) && locked.ConditionAgeMs >= 15000;
                    string staleScanTag = staleScan ? $" · SCAN {locked.ConditionAgeMs / 1000}s!" : string.Empty;

                    int displayHitPct = bestLoadedHitPct > 0 ? bestLoadedHitPct : st.LockHitPercent;
                    string hitOrAmmoTag = powerCold
                        ? "REACTOR COLD"
                        : (powerStarting
                            ? "REACTOR STARTING"
                            : (unarmedHull
                                ? "UNARMED"
                                : (allWeaponsDry ? "NO AMMO" : $"HIT {displayHitPct}%")));
                    _opticsRangefinderLabel.text = $"LOCK {st.LockedDesignator}{clockTag} · {rangeM:0}m · {hitOrAmmoTag}{aspectTag}{dmgTag}{movTag}{elevTag}{tgtCoverTag}{losTag}{staleTag}{staleScanTag}{objOpticsTag}";
                    _opticsRangefinderLabel.color = (powerCold || powerStarting || unarmedHull)
                        ? new Color(1.0f, 0.76f, 0.26f)
                        : (allWeaponsDry
                            ? new Color(1.0f, 0.36f, 0.26f)
                            : (obstructed || stalePlot || staleScan
                                ? new Color(1.0f, 0.74f, 0.24f)
                                : (displayHitPct >= 65 ? new Color(0.45f, 1.0f, 0.68f) : new Color(0.84f, 0.96f, 1.0f))));
                    }
                }
                else
                {
                    string cover = !string.IsNullOrEmpty(ti.CoverLabel) ? ti.CoverLabel : "OPEN";
                    ArenaContactState nearestHostile = null;
                    for (int hi = 0; hi < st.Contacts.Count; hi++)
                    {
                        var hc = st.Contacts[hi];
                        if (hc == null || hc.IsWreck || TacSimGroundCombatTactics.IsFriendlyContact(hc) ||
                            TacSimGroundCombatTactics.IsNeutralContact(hc) ||
                            string.IsNullOrEmpty(hc.Designator)) continue;
                        if (nearestHostile == null || hc.RangeM < nearestHostile.RangeM)
                            nearestHostile = hc;
                    }
                    if (nearestHostile != null)
                    {
                        string nearClock = TacSim.Arena.TacSimGroundCombatTactics.FormatClockPosition(nearestHostile.BearingDeg, st.HeadingDeg);
                        _opticsRangefinderLabel.text = $"NO LOCK · NEAREST {nearestHostile.Designator} {nearestHostile.RangeM:0}m ({nearClock}) · TAB · {cover}{objOpticsTag}";
                        _opticsRangefinderLabel.color = new Color(1.0f, 0.84f, 0.42f);
                    }
                    else
                    {
                        _opticsRangefinderLabel.text = $"NO LOCK · TAB TO ACQUIRE · SIGHT {st.SightMeters:0}m · {cover}{objOpticsTag}";
                        _opticsRangefinderLabel.color = new Color(0.68f, 0.88f, 0.96f);
                    }
                }
            }

            float frameAlpha = opticsZoomLevel >= 2 ? 0.72f : (opticsZoomLevel == 1 ? 0.56f : 0.34f);
            Color frameColor = st.IsWreck
                ? new Color(1.0f, 0.30f, 0.24f, frameAlpha)
                : (obstructed
                    ? new Color(1.0f, 0.68f, 0.22f, frameAlpha)
                    : new Color(0.32f, 0.92f, 1.0f, frameAlpha));
            for (int i = 0; i < _opticsFrameStrokes.Count; i++)
            {
                if (_opticsFrameStrokes[i] != null)
                    _opticsFrameStrokes[i].color = frameColor;
            }
        }

        private void BuildArmorPlate(Transform parent, string name, Vector2 anchor, Vector2 minOff, Vector2 maxOff, out Image bg, out Text txt)
        {
            var go = CreatePanel(parent, name, anchor, anchor, minOff, maxOff, new Color(0.16f, 0.68f, 0.44f, 0.90f));
            bg = go.GetComponent<Image>();
            bg.raycastTarget = false;
            txt = CreateText(go.transform, "100%", 10, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        }

        private static void SetArmorPlate(Image bg, Text txt, string code, int pct)
        {
            int clamped = Mathf.Clamp(pct, 0, 100);
            if (bg != null)
            {
                if (clamped >= 70) bg.color = new Color(0.14f, 0.64f, 0.42f, 0.92f);
                else if (clamped >= 35) bg.color = new Color(0.84f, 0.56f, 0.14f, 0.94f);
                else bg.color = new Color(0.82f, 0.18f, 0.18f, 0.96f);
            }
            if (txt != null)
                txt.text = $"{code} {clamped}%";
        }

        private Image CreateStroke(Transform parent, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, Color? col = null)
        {
            var go = new GameObject("Stroke", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.color = col ?? Color.cyan;
            img.raycastTarget = false;
            SetRect(go.GetComponent<RectTransform>(), aMin, aMax, oMin, oMax);
            return img;
        }

        private GameObject CreatePanel(Transform parent, string name, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, Color bg)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.color = bg;
            img.raycastTarget = bg.a > 0.01f;
            SetRect(go.GetComponent<RectTransform>(), aMin, aMax, oMin, oMax);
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

        private static void SetRect(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;
        }
    }
}
