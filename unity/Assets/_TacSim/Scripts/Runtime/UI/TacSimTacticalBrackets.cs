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
    /// - A replay of a match: brackets over its units. A live fight has its own names (<see cref="TacSimFightNames"/>) and
    ///   takes the mark of a hit, the edge at the side of an own hit and the cross of the optics from here.
    /// Zero per-frame GameObject allocations.
    /// </summary>
    public sealed class TacSimTacticalBrackets : MonoBehaviour
    {
        public event Action<string, bool> OnOrbitalBracketClicked; // (id, isRock)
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
            public int BoundReplayRosterIndex = -1;
        }

        private Font _font;
        private RectTransform _layerRect;
        private readonly List<PooledBracket> _pool = new List<PooledBracket>(MaxBrackets);

        // Arena Screen-Center Hitmarker, 4-Quadrant Directional Damage Arcs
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

        // The cross of the optics, while they are in
        private GameObject _arenaOpticsReticleRoot;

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
        private Button _dockAbortBtn;
        private Text _dockAssistText;
        private GameObject _dockBrakeGo;
        private Button _dockBrakeBtn;

        private SpaceFlightController _space;
        private OocArenaController _arena;

        public int ActiveBracketCount { get; private set; }
        public bool IsSpaceQuestBannerVisible => _spaceQuestBannerWidget != null && _spaceQuestBannerWidget.activeSelf;
        public bool HasThemedHudSchematics => _spaceQuestBannerWidget != null && _spaceQuestBannerWidget.GetComponent<Image>()?.sprite != null;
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
            if (!IsDockingReticleVisible || _space == null) return false;
            if (_dockDampBtn != null && !_dockDampBtn.interactable) return false;
            if (!_space.TriggerDockingDampenerToggle()) return false;
            OnDockDampenersToggleClicked?.Invoke();
            return true;
        }
        public bool ClickDockAssistForTests()
        {
            if (!IsDockingReticleVisible || _space == null) return false;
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
            if (!IsDockingBrakeButtonVisible || _space == null || _space.ActiveDockingSession == null) return false;
            if (!_space.TriggerDockingBrakePulse()) return false;
            OnDockBrakeClicked?.Invoke();
            return true;
        }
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
            OnOrbitalBracketClicked?.Invoke(b.BoundId, b.BoundIsRock);
            return true;
        }
        public bool IsHitmarkerVisible => _arenaHitmarkerRoot != null && _arenaHitmarkerRoot.activeSelf && _hitmarkerRemainSec > 0f;
        public ArenaHitmarkerKind ActiveHitmarkerKind => _activeHitmarkerKind;
        public bool IsGunnerOpticsReticleVisible => _arenaOpticsReticleRoot != null && _arenaOpticsReticleRoot.activeSelf;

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
                    // A fight on the ground has no amber. There the strokes of a lost part are longer and thicker than those of a hit.
                    col = OnlyHits ? new Color(1.0f, 0.96f, 0.82f, Mathf.Clamp01(lifeFrac * 1.4f)) : new Color(1.0f, 0.72f, 0.16f, Mathf.Clamp01(lifeFrac * 1.4f));
                    baseSpread = 12f + (1f - lifeFrac) * 10f;
                    tickLen = OnlyHits ? 22f : 15f;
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
                    _hitmarkerTickRects[i].sizeDelta = new Vector2(tickLen, _activeHitmarkerKind == ArenaHitmarkerKind.Kill || OnlyHits && _activeHitmarkerKind == ArenaHitmarkerKind.SectionCrit ? 3.5f : 2.5f);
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
            _font = sharedFont != null ? sharedFont : TacSimFonts.Base;
            _pool.Clear();

            var layerGo = new GameObject("TacticalBracketsLayer", typeof(RectTransform));
            layerGo.transform.SetParent(hudRoot, false);
            _layerRect = layerGo.GetComponent<RectTransform>();
            SetRect(_layerRect, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            for (int i = 0; i < MaxBrackets; i++)
                _pool.Add(CreatePooledBracket(_layerRect, i));

            BuildSpaceCenterReticle(_layerRect);
            BuildDockingAlignmentReticle(_layerRect);
            BuildArenaCombatFeedbackWidgets(_layerRect);
            BuildArenaGunnerOpticsReticle(_layerRect);
        }

        public void BindControllers(SpaceFlightController space, OocArenaController arena)
        {
            _space = space;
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
            if (_arenaHitmarkerRoot != null) _arenaHitmarkerRoot.SetActive(false);
            if (_arenaDamageArcsRoot != null) _arenaDamageArcsRoot.SetActive(false);
            if (_arenaOpticsReticleRoot != null) _arenaOpticsReticleRoot.SetActive(false);
            _activeHitmarkerKind = ArenaHitmarkerKind.None;
            _hitmarkerRemainSec = 0f;
            _dmgAlphaFront = _dmgAlphaRear = _dmgAlphaLeft = _dmgAlphaRight = 0f;
            DockingRollBarAngleDeg = 0f;
            DockingReticleAllGreen = false;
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

        /// <summary>The quiet helm stands: the marks and the reticle are for a ship that somebody flies.</summary>
        internal bool StepsBack { get; set; }

        /// <summary>
        /// A fight on the ground has all of it on cards of its own, but for what happens in the view itself: the mark of a hit in the middle, the edge at the side from
        /// which an own plate was hit, and the cross while the optics are in. None of them has words.
        /// </summary>
        internal bool OnlyHits { get; set; }

        public void SyncBrackets(TacSimActiveStage stage, Camera cam, bool hideForOverlay = false, int arenaOpticsZoomLevel = 0)
        {
            if (_layerRect == null) return;

            if (hideForOverlay || StepsBack || stage == TacSimActiveStage.StationWalk || stage == TacSimActiveStage.ShipInteriorWalk)
            {
                HideAllBrackets();
                if (_spaceReticleWidget != null) _spaceReticleWidget.SetActive(false);
            if (_spaceReticleStatusText != null) _spaceReticleStatusText.text = string.Empty;
                if (_spaceQuestBannerWidget != null) _spaceQuestBannerWidget.SetActive(false);
                if (_dockingReticleWidget != null) _dockingReticleWidget.SetActive(false);
                if (_arenaOpticsReticleRoot != null) _arenaOpticsReticleRoot.SetActive(OnlyHits && !hideForOverlay && arenaOpticsZoomLevel > 0);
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

            if (_spaceReticleWidget != null)
                _spaceReticleWidget.SetActive(stage == TacSimActiveStage.ShipHelmSeated && !dockingActive);
            if (_spaceQuestBannerWidget != null)
                _spaceQuestBannerWidget.SetActive(stage == TacSimActiveStage.ShipHelmSeated && !dockingActive && !spaceHullWrecked && !string.IsNullOrEmpty(_spaceQuestPortId));
            if (_dockingReticleWidget != null)
                _dockingReticleWidget.SetActive(dockingActive);
            if (_arenaOpticsReticleRoot != null)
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
                case TacSimActiveStage.SimulatorArena:
                    if (spectatorArena)
                        SyncReplaySpectatorBrackets(cam, sw, sh, canvasSize);
                    else
                        HideAllBrackets();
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

                ConfigureBracket(_pool[used], pos, blipLocked ? 72f : (b.IsTorpedo ? 48f : 56f), col, tag, sub, b.IsTorpedo ? string.Empty : b.Id, b.IsRock, interactive: !b.IsTorpedo);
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
                string speedTxt = (_space.ShipSpeedMps <= 0.5f && _space.IsInOrbitalCruiseMode)
                    ? SpaceFlightController.FormatOrbitalBurnPhaseTag(_space.CurrentOrbitalBurnPhase)
                    : TacSimSpaceCombatTactics.FormatShipSpeed(_space.ShipSpeedMps);
                status = $"HDG {hdg:000}° · {speedTxt}{burnTag}{torpCue}{nearestFoeCue}{heatTag}{dvTag}{emconTag}";
            }

            _spaceReticleStatusText.text = status;
            _spaceReticleStatusText.color = txtCol;
            for (int i = 0; i < _spaceReticlePips.Length; i++)
            {
                if (_spaceReticlePips[i] != null)
                    _spaceReticlePips[i].color = pipCol;
            }
        }

        private void SyncReplaySpectatorBrackets(Camera cam, float sw, float sh, Vector2 canvasSize)
        {
            if (_arena == null || (cam == null && ScreenProjectionOverrideForTests == null) || _arena.ActiveReplayDoc == null)
            {
                HideAllBrackets();
                return;
            }

            var doc = _arena.ActiveReplayDoc;
            var frame = _arena.LatestReplayFrame;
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
                string tallyPart = TacSim.Net.MushProtocol.EscapeUnityRichText(doc.Score.OfUnit(i));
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
            bool interactive,
            int replayRosterIndex = -1)
        {
            b.BoundId = boundId;
            b.BoundIsRock = isRock;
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
                OnOrbitalBracketClicked?.Invoke(b.BoundId, b.BoundIsRock);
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
            _dockStatusText.name = "DockStatusLine";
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
            _dockAssistText = CreateText(assistGo.transform, "ASSIST: OFF", 9, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.88f, 0.96f, 1f));
            SetRect(_dockAssistText.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            var abortGo = CreatePanel(_dockingReticleWidget.transform, "DockAbortButton", new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(74f, -64f), new Vector2(218f, -42f), new Color(0.56f, 0.14f, 0.16f, 0.94f));
            _dockAbortBtn = abortGo.AddComponent<Button>();
            _dockAbortBtn.targetGraphic = abortGo.GetComponent<Image>();
            _dockAbortBtn.onClick.AddListener(() => OnDockAbortClicked?.Invoke());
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
            foreach (var button in new[] { _dockBrakeBtn, _dockDampBtn, _dockAssistBtn, _dockAbortBtn })
                TacSimOrderButton.Show(button, _space, "+helm/dock abort", keepPlace: true);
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
                    : (assistOn ? "ASSIST: ON" : "ASSIST: OFF");
            if (_dockAssistImg != null)
                _dockAssistImg.color = spaceWrecked
                    ? new Color(0.22f, 0.14f, 0.16f, 0.72f)
                    : (assistOn
                        ? new Color(0.14f, 0.46f, 0.28f, 0.94f)
                        : new Color(0.18f, 0.28f, 0.38f, 0.94f));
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
        }

        private static readonly Color CrossInk = new Color(0.90f, 0.93f, 0.96f, 0.70f);

        /// <summary>The cross of the optics: four strokes around an open middle, and no word.</summary>
        private void BuildArenaGunnerOpticsReticle(Transform parent)
        {
            _arenaOpticsReticleRoot = new GameObject("ArenaGunnerOpticsReticle", typeof(RectTransform));
            _arenaOpticsReticleRoot.transform.SetParent(parent, false);
            SetRect(_arenaOpticsReticleRoot.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-190f, -134f), new Vector2(190f, 134f));
            var middle = new Vector2(0.5f, 0.5f);
            void Stroke(float left, float bottom, float right, float top) => CreateStroke(_arenaOpticsReticleRoot.transform, middle, middle, new Vector2(left, bottom), new Vector2(right, top), CrossInk);
            Stroke(-92f, -1f, -14f, 1f);
            Stroke(14f, -1f, 92f, 1f);
            Stroke(-1f, 14f, 1f, 54f);
            Stroke(-1f, -68f, 1f, -14f);
            _arenaOpticsReticleRoot.SetActive(false);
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
            var t = TacSimFonts.CreateText(parent, "Text", _font, content, size, style, align, color);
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
