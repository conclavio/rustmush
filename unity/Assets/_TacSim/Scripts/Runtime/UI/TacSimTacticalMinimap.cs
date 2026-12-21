using System;
using System.Collections.Generic;
using TacSim.Arena;
using TacSim.Core;
using TacSim.Space;
using TacSim.Surface;
using TacSim.World;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// Unified WoW / EverQuest-style Corner Tactical Minimap supporting all 5 TacSim gameplay stages:
    /// - Station Walk: live multi-deck room blueprint + player arrow + deck switcher + click room to walk
    /// - Ship Interior: 6-compartment hull deckplan + active compartment highlight + click to move
    /// - Orbital Space: live 360° holo-radar of ships, asteroids, and torpedoes + click blip to lock/approach
    /// - Planetary Surface: live `site.map` terrain &amp; ore wash radar + click cell to drive rover
    /// - OOC Arena: live `arena.map` tactical battlefield radar + team pips + key spots
    ///
    /// Automatically shifts cleanly to Mid-Left (below Player Unit Frame, above CommsDrawer) whenever a
    /// top-right tactical card (DockingHud, SpaceFireControlCard, QuarryCard, ArenaContactsPanel) is active.
    /// </summary>
    public sealed class TacSimTacticalMinimap : MonoBehaviour
    {
        public event Action<string> OnStationRoomClicked;
        public event Action<string> OnShipCompartmentClicked;
        public event Action<string, bool> OnOrbitalBlipClicked;
        public event Action<int, int> OnSurfaceCellClicked;
        public event Action<string> OnArenaMinimapContactClicked;
        public event Action<int, int> OnArenaMinimapCellClicked;
        public event Action<int> OnReplayMinimapUnitClicked;
        public event Action OnOpenSolarChartRequested;

        public bool IsCollapsed { get; private set; }
        public bool IsDockedMidLeft { get; private set; }
        public bool IsVisible => _root != null && _root.activeSelf;
        public TacSimActiveStage ActiveStage { get; private set; } = TacSimActiveStage.StationWalk;
        public int InspectedStationFloor { get; private set; }
        public string HeaderText => _headerText != null ? _headerText.text : string.Empty;
        public Color HeaderColor => _headerText != null ? _headerText.color : Color.clear;
        public string SpaceRadarRingsScaleSnapshot => _spaceRangeRingsText != null && _spaceRangeRingsText.gameObject.activeSelf ? (_spaceRangeRingsText.text ?? string.Empty) : string.Empty;
        public int LastArenaMinimapContactBlipCount => _arenaContactHits.Count;
        public int LastReplayMinimapUnitCount => _replayUnitHits.Count;
        public bool LastArenaMinimapHasSensorRing { get; private set; }
        public bool LastArenaMinimapHasWeaponRangeRing { get; private set; }
        public bool LastArenaMinimapHasEcmRing { get; private set; }
        public bool LastArenaMinimapHasObjective { get; private set; }
        public bool LastArenaMinimapHasWaypoint { get; private set; }
        public bool LastArenaMinimapHasLockLine { get; private set; }
        public Color32 LastArenaMinimapLockRingColor { get; private set; }
        public bool LastSpaceMinimapHasPdcRing { get; private set; }
        public bool LastSpaceMinimapPdcAlert { get; private set; }
        public bool LastSpaceMinimapHasLockLine { get; private set; }
        public Color32 LastSpaceMinimapLockLineColor { get; private set; }
        public int LastSpaceMinimapDerelictCount { get; private set; }
        public int LastSpaceMinimapHostileCount { get; private set; }
        public int LastSpaceMinimapInboundTorpedoCount { get; private set; }
        public int LastSpaceMinimapOutboundTorpedoCount { get; private set; }
        public int LastSpaceMinimapVelocityVectorCount { get; private set; }
        public bool LastSpaceMinimapHasOwnVelocityVector { get; private set; }
        public bool LastSpaceMinimapHasOwnBurnVector { get; private set; }
        public int LastSpaceMinimapTorpedoTrajectoryCount { get; private set; }
        public bool LastSpaceMinimapHasSpinalCone { get; private set; }
        public bool LastSpaceMinimapSpinalOnBore { get; private set; }
        public bool LastSpaceMinimapHasLeadPip { get; private set; }
        public string LastArenaMinimapHoldOwner { get; private set; } = "NEUTRAL";
        public int LastReplayMinimapShotLineCount { get; private set; }
        public bool LastStationMinimapHasQuestBeacon { get; private set; }
        public int LastStationMinimapQuestFloorDelta { get; private set; }
        public int LastStationMinimapDoorCount { get; private set; }
        public int LastStationMinimapStairCount { get; private set; }
        public int LastStationMinimapLabelCount { get; private set; }
        public string QuestObjectiveRoomEntry { get; private set; } = string.Empty;
        public string GetStationMinimapRoomLabelForTests(string roomEntryId)
        {
            if (string.IsNullOrEmpty(roomEntryId)) return string.Empty;
            return _stationRoomLabelTextByEntry.TryGetValue(roomEntryId, out string lbl) ? lbl : string.Empty;
        }
        public bool LastShipMinimapHasQuestBeacon { get; private set; }
        public int LastShipMinimapLabelCount { get; private set; }
        public int LastShipMinimapHatchCount { get; private set; }
        public bool LastShipMinimapHasSimBeacon { get; private set; }
        public string QuestShipCompartment { get; private set; } = string.Empty;
        public string GetShipMinimapCompartmentLabelForTests(string compId)
        {
            if (string.IsNullOrEmpty(compId)) return string.Empty;
            return _stationRoomLabelTextByEntry.TryGetValue(compId, out string lbl) ? lbl : string.Empty;
        }
        public Texture2D MinimapTexture => _mapTex;
        public Color32 SampleMinimapPixelForTests(int x, int y)
        {
            if (_pixels == null || (uint)x >= MapTexSize || (uint)y >= MapTexSize)
                return default;
            return _pixels[y * MapTexSize + x];
        }

        public void SetHiddenByHudPreset(bool hidden)
        {
            if (_root != null && _root.activeSelf == hidden)
                _root.SetActive(!hidden);
        }

        private const int MapTexSize = 196;

        private Font _font;
        private GameObject _root;
        private RectTransform _rootRect;
        private GameObject _bodyContainer;
        private Text _headerText;
        private Text _spaceRangeRingsText;
        private Text _collapseBtnLabel;
        private RawImage _mapImage;
        private RectTransform _mapRect;
        private Texture2D _mapTex;
        private Color32[] _pixels;

        private StationWorldController _station;
        private ShipInteriorController _ship;
        private SpaceFlightController _space;
        private SurfaceMiningController _surface;
        private OocArenaController _arena;

        private float _zoom = 1.0f;
        private Button _zoomOutBtn;
        private Button _zoomInBtn;
        public bool IsZoomOutInteractable => _zoomOutBtn != null && _zoomOutBtn.interactable;
        public bool IsZoomInInteractable => _zoomInBtn != null && _zoomInBtn.interactable;
        private int _lastStationFloor = int.MinValue;
        private string _lastStationRoomEntryId = string.Empty;
        private TacSimActiveStage _lastSyncedStage = TacSimActiveStage.StationWalk;
        private float _nextRedrawAt;
        private bool _questObjectiveIsTurnIn;
        private bool _questCurrentRoomHasOffer;
        private string _questStepTag = string.Empty;
        private bool _questRecoverRigFirst;
        private bool _questOreHoldReady;

        // Cached clickable bounds in UV space `[0,1]` for Station rooms / Ship compartments / Orbital blips
        private readonly List<(Rect uvRect, string id)> _stationRoomHitRects = new List<(Rect, string)>();
        private readonly List<Text> _stationRoomLabelsPool = new List<Text>();
        private readonly Dictionary<string, string> _stationRoomLabelTextByEntry = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private Transform _stationLabelsRoot;
        private readonly List<(Rect uvRect, string id)> _shipCompHitRects = new List<(Rect, string)>();
        private readonly List<(Vector2 uv, string id, bool isRock)> _orbitalBlipHits = new List<(Vector2, string, bool)>();
        private readonly List<(Vector2 uv, string designator, bool canLock)> _arenaContactHits = new List<(Vector2, string, bool)>();
        private readonly List<(Vector2 uv, int rosterIndex)> _replayUnitHits = new List<(Vector2, int)>();
        private float _arenaMinCellX;
        private float _arenaMinCellY;
        private float _arenaSpanCellsX = 64f;
        private float _arenaSpanCellsY = 64f;
        private int _surfaceOriginX;
        private int _surfaceOriginY;
        private int _surfaceSpanCells = 32;

        private sealed class MinimapClickRelay : MonoBehaviour, IPointerClickHandler
        {
            public TacSimTacticalMinimap Owner;
            public void OnPointerClick(PointerEventData eventData) => Owner?.HandleMapClick(eventData);
        }

        public void BuildMinimap(Transform hudRoot, Font sharedFont)
        {
            _font = sharedFont != null ? sharedFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (_root != null)
            {
                if (Application.isPlaying) Destroy(_root);
                else DestroyImmediate(_root);
                _root = null;
            }

            _root = CreatePanel(hudRoot, "TacticalMinimap", new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-232f, -348f), new Vector2(-16f, -112f), new Color(0.03f, 0.06f, 0.10f, 0.91f));
            _rootRect = _root.GetComponent<RectTransform>();

            // Header bar (24px) — clicking header snaps back to player's active deck if inspecting another floor
            var headerBar = CreatePanel(_root.transform, "MinimapHeader", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, new Vector2(0f, 0f), new Color(0.06f, 0.12f, 0.20f, 0.95f));
            SetRect(headerBar.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -24f), Vector2.zero);
            var headerBtn = headerBar.AddComponent<Button>();
            headerBtn.transition = Selectable.Transition.None;
            headerBtn.onClick.AddListener(() =>
            {
                if (ActiveStage == TacSimActiveStage.StationWalk)
                    SnapToActiveStationFloor();
            });

            _headerText = CreateText(headerBar.transform, "DECK 1 — STATION", 10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.52f, 0.90f, 1f));
            _headerText.resizeTextForBestFit = true;
            _headerText.resizeTextMinSize = 8;
            _headerText.resizeTextMaxSize = 11;
            SetRect(_headerText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(8f, 0f), new Vector2(-30f, 0f));

            var colBtn = CreateSmallButton(headerBar.transform, "—", new Color(0.16f, 0.26f, 0.38f), ToggleCollapsed, out _collapseBtnLabel);
            SetRect(colBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-26f, 2f), new Vector2(-2f, -2f));

            // Collapsible body (196x196 map + 24px micro footer)
            _bodyContainer = CreatePanel(_root.transform, "MinimapBody", Vector2.zero, Vector2.one, new Vector2(0f, 0f), new Vector2(0f, -24f), Color.clear);

            var mapGo = new GameObject("MinimapCanvas", typeof(RectTransform), typeof(RawImage));
            mapGo.transform.SetParent(_bodyContainer.transform, false);
            _mapRect = mapGo.GetComponent<RectTransform>();
            SetRect(_mapRect, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(8f, 28f), new Vector2(-8f, -4f));

            _mapTex = new Texture2D(MapTexSize, MapTexSize, TextureFormat.RGBA32, false)
            {
                name = "TacSimTacticalMinimapTex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Point
            };
            _pixels = new Color32[MapTexSize * MapTexSize];
            _mapImage = mapGo.GetComponent<RawImage>();
            _mapImage.texture = _mapTex;
            _mapImage.color = Color.white;
            _mapImage.raycastTarget = true;

            var relay = mapGo.AddComponent<MinimapClickRelay>();
            relay.Owner = this;

            // Overlay container for crisp station room short-code labels (ARR, EXCH, CO-OP, CHND, BERTH...)
            var labelsGo = new GameObject("StationRoomLabels", typeof(RectTransform));
            labelsGo.transform.SetParent(mapGo.transform, false);
            SetRect(labelsGo.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _stationLabelsRoot = labelsGo.transform;
            _stationRoomLabelsPool.Clear();
            _stationRoomLabelTextByEntry.Clear();

            // North compass badge at top-center of map
            var northLbl = CreateText(mapGo.transform, "N", 10, FontStyle.Bold, TextAnchor.UpperCenter, new Color(0.95f, 0.85f, 0.45f));
            SetRect(northLbl.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-10f, -15f), new Vector2(10f, -1f));

            // Space Orbital Radar concentric ring scale readout at bottom-left
            _spaceRangeRingsText = CreateText(mapGo.transform, string.Empty, 8, FontStyle.Normal, TextAnchor.LowerLeft, new Color(0.58f, 0.76f, 0.90f));
            _spaceRangeRingsText.raycastTarget = false;
            SetRect(_spaceRangeRingsText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(4f, 2f), new Vector2(-4f, 14f));
            _spaceRangeRingsText.gameObject.SetActive(false);

            // Micro control footer
            var footer = CreatePanel(_bodyContainer.transform, "MinimapFooter", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(6f, 3f), new Vector2(-6f, 25f), Color.clear);
            var hlg = footer.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 4f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;

            CreateSmallButton(footer.transform, "▲", new Color(0.13f, 0.24f, 0.34f), () => StepInspectedFloor(+1), out _);
            CreateSmallButton(footer.transform, "▼", new Color(0.13f, 0.24f, 0.34f), () => StepInspectedFloor(-1), out _);
            _zoomOutBtn = CreateSmallButton(footer.transform, "-", new Color(0.13f, 0.24f, 0.34f), () => AdjustZoom(-0.25f), out _);
            _zoomInBtn = CreateSmallButton(footer.transform, "+", new Color(0.13f, 0.24f, 0.34f), () => AdjustZoom(+0.25f), out _);
            CreateSmallButton(footer.transform, "MAP", new Color(0.18f, 0.38f, 0.52f), () => OnOpenSolarChartRequested?.Invoke(), out _);

            RefreshZoomButtonStates();
            ApplyDockPlacement();
        }

        public void BindWorldSources(
            StationWorldController station,
            ShipInteriorController ship,
            SpaceFlightController space,
            SurfaceMiningController surface,
            OocArenaController arena)
        {
            _station = station;
            _ship = ship;
            _space = space;
            _surface = surface;
            _arena = arena;
        }

        public void ResetSessionState()
        {
            _lastStationFloor = int.MinValue;
            _lastStationRoomEntryId = string.Empty;
            _lastSyncedStage = TacSimActiveStage.StationWalk;
            InspectedStationFloor = 0;
            _zoom = 1.0f;
            RefreshZoomButtonStates();
            IsCollapsed = false;
            QuestObjectiveRoomEntry = string.Empty;
            _questObjectiveIsTurnIn = false;
            _questCurrentRoomHasOffer = false;
            _questStepTag = string.Empty;
            _questRecoverRigFirst = false;
            _questOreHoldReady = false;
            LastStationMinimapHasQuestBeacon = false;
            LastStationMinimapQuestFloorDelta = 0;
            LastStationMinimapLabelCount = 0;
            HideStationRoomLabels();
            QuestShipCompartment = string.Empty;
            LastShipMinimapHasQuestBeacon = false;
            if (_bodyContainer != null) _bodyContainer.SetActive(true);
            if (_collapseBtnLabel != null) _collapseBtnLabel.text = "—";
            ApplyDockPlacement();
        }

        /// <summary>
        /// Highlights the active quest target compartment (`bridge`, `bay`, `hold`, `airlock`)
        /// on the Ship Interior Deckplan Minimap with a golden outline, beacon, and header tag.
        /// </summary>
        public void SetQuestShipCompartment(string compartmentId, string stepTag = null, bool recoverRigFirst = false, bool oreHoldReady = false)
        {
            string normalized = compartmentId ?? string.Empty;
            string normStep = stepTag ?? string.Empty;
            if (string.Equals(QuestShipCompartment, normalized, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(_questStepTag, normStep, StringComparison.Ordinal) &&
                _questRecoverRigFirst == recoverRigFirst &&
                _questOreHoldReady == oreHoldReady)
                return;
            QuestShipCompartment = normalized;
            if (stepTag != null) _questStepTag = normStep;
            _questRecoverRigFirst = recoverRigFirst;
            _questOreHoldReady = oreHoldReady;
            _nextRedrawAt = 0f;
        }

        /// <summary>
        /// Highlights the active quest objective room (or current-room quest offer) on the Station Minimap
        /// with a golden beacon (or coral alert when Step 6 rig recovery is pending) and cross-deck elevation tag.
        /// </summary>
        public void SetQuestObjectiveRoom(string roomEntry, bool isTurnIn = false, bool currentRoomHasOffer = false, string stepTag = null, bool recoverRigFirst = false)
        {
            string normalized = roomEntry ?? string.Empty;
            string normStep = stepTag ?? string.Empty;
            bool effectiveTurnIn = isTurnIn && !recoverRigFirst;
            if (string.Equals(QuestObjectiveRoomEntry, normalized, StringComparison.OrdinalIgnoreCase) &&
                _questObjectiveIsTurnIn == effectiveTurnIn &&
                _questCurrentRoomHasOffer == currentRoomHasOffer &&
                _questRecoverRigFirst == recoverRigFirst &&
                (stepTag == null || string.Equals(_questStepTag, normStep, StringComparison.Ordinal)))
            {
                return;
            }
            QuestObjectiveRoomEntry = normalized;
            _questObjectiveIsTurnIn = effectiveTurnIn;
            _questCurrentRoomHasOffer = currentRoomHasOffer;
            _questRecoverRigFirst = recoverRigFirst;
            if (stepTag != null) _questStepTag = normStep;
            _nextRedrawAt = 0f;
        }

        public void ToggleCollapsed()
        {
            IsCollapsed = !IsCollapsed;
            if (_bodyContainer != null) _bodyContainer.SetActive(!IsCollapsed);
            if (_collapseBtnLabel != null) _collapseBtnLabel.text = IsCollapsed ? "+" : "—";
            ApplyDockPlacement();
        }

        public void SetDockMidLeft(bool dockMidLeft)
        {
            if (IsDockedMidLeft == dockMidLeft) return;
            IsDockedMidLeft = dockMidLeft;
            ApplyDockPlacement();
        }

        public void SnapToActiveStationFloor()
        {
            var pack = _station?.Pack;
            if (pack == null || pack.Rooms.Count == 0) return;
            int activeFloor = 0;
            string curRoomId = _station.ActiveRoomEntryId ?? string.Empty;
            if (!string.IsNullOrEmpty(curRoomId) &&
                pack.Rooms.TryGetValue(curRoomId, out var matchedRoom))
            {
                activeFloor = matchedRoom.FloorIndex;
            }
            _lastStationFloor = activeFloor;
            _lastStationRoomEntryId = curRoomId;
            InspectedStationFloor = activeFloor;
            _nextRedrawAt = 0f;
        }

        public void StepInspectedFloor(int delta)
        {
            if (_station?.Pack == null || _station.Pack.Rooms.Count == 0 || delta == 0) return;
            // Review B-194: Step across actual sorted distinct floor indices (handling sparse floors cleanly).
            var floors = new List<int>();
            foreach (var r in _station.Pack.Rooms.Values)
            {
                if (!floors.Contains(r.FloorIndex))
                    floors.Add(r.FloorIndex);
            }
            if (floors.Count == 0) return;
            floors.Sort();
            int curIdx = floors.IndexOf(InspectedStationFloor);
            if (curIdx < 0)
            {
                int bestIdx = 0;
                int bestDist = int.MaxValue;
                for (int i = 0; i < floors.Count; i++)
                {
                    int dist = Math.Abs(floors[i] - InspectedStationFloor);
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        bestIdx = i;
                    }
                }
                curIdx = bestIdx;
            }
            int nextIdx = Mathf.Clamp(curIdx + (delta > 0 ? 1 : -1), 0, floors.Count - 1);
            InspectedStationFloor = floors[nextIdx];
            _nextRedrawAt = 0f;
        }

        public void AdjustZoom(float delta)
        {
            _zoom = Mathf.Clamp(_zoom + delta, 0.65f, 2.5f);
            RefreshZoomButtonStates();
            _nextRedrawAt = 0f;
        }

        private void RefreshZoomButtonStates()
        {
            if (_zoomOutBtn != null) _zoomOutBtn.interactable = _zoom > 0.66f;
            if (_zoomInBtn != null) _zoomInBtn.interactable = _zoom < 2.49f;
        }

        /// <summary>
        /// Refreshes the radar/minimap for the active stage at a clean ~8 Hz cadence (or immediately when forced).
        /// </summary>
        public void SyncMinimap(TacSimActiveStage stage, Vector3 playerWorldPos, float playerYawDeg, bool rightCornerOccupied, bool forceRedraw = false)
        {
            if (stage != _lastSyncedStage)
            {
                _lastSyncedStage = stage;
                if (stage == TacSimActiveStage.StationWalk)
                {
                    _lastStationFloor = int.MinValue;
                    _lastStationRoomEntryId = string.Empty;
                    forceRedraw = true;
                }
            }
            ActiveStage = stage;
            SetDockMidLeft(rightCornerOccupied);

            if (IsCollapsed || _mapTex == null) return;
            if (!forceRedraw && Application.isPlaying && Time.unscaledTime < _nextRedrawAt)
                return;
            _nextRedrawAt = Time.unscaledTime + 0.12f;

            if (stage != TacSimActiveStage.StationWalk && stage != TacSimActiveStage.ShipInteriorWalk)
                HideStationRoomLabels();
            if (stage != TacSimActiveStage.ShipHelmSeated && _spaceRangeRingsText != null && _spaceRangeRingsText.gameObject.activeSelf)
                _spaceRangeRingsText.gameObject.SetActive(false);

            switch (stage)
            {
                case TacSimActiveStage.StationWalk:
                    DrawStationMinimap(playerWorldPos, playerYawDeg);
                    break;
                case TacSimActiveStage.ShipInteriorWalk:
                    DrawShipInteriorMinimap(playerWorldPos, playerYawDeg);
                    break;
                case TacSimActiveStage.ShipHelmSeated:
                    DrawOrbitalRadar(playerYawDeg);
                    break;
                case TacSimActiveStage.PlanetarySurface:
                    DrawSurfaceMinimap(playerYawDeg);
                    break;
                case TacSimActiveStage.SimulatorArena:
                    DrawArenaMinimap();
                    break;
            }

            _mapTex.SetPixels32(_pixels);
            _mapTex.Apply(false, false);
        }

        public bool HandleClickAtUv(Vector2 uv)
        {
            if (uv.x < 0f || uv.x > 1f || uv.y < 0f || uv.y > 1f) return false;

            if (ActiveStage == TacSimActiveStage.StationWalk)
            {
                for (int i = 0; i < _stationRoomHitRects.Count; i++)
                {
                    if (_stationRoomHitRects[i].uvRect.Contains(uv))
                    {
                        OnStationRoomClicked?.Invoke(_stationRoomHitRects[i].id);
                        return true;
                    }
                }
            }
            else if (ActiveStage == TacSimActiveStage.ShipInteriorWalk)
            {
                if (_space != null && _space.IsDockingActive)
                    return false;
                for (int i = 0; i < _shipCompHitRects.Count; i++)
                {
                    if (_shipCompHitRects[i].uvRect.Contains(uv))
                    {
                        OnShipCompartmentClicked?.Invoke(_shipCompHitRects[i].id);
                        return true;
                    }
                }
            }
            else if (ActiveStage == TacSimActiveStage.ShipHelmSeated)
            {
                bool spaceWrecked = _space != null && _space.IsHullWrecked;
                if (spaceWrecked || (_space != null && _space.IsDockingActive))
                    return false;
                bool spaceDryDv = _space != null && _space.HasDeltaV && _space.DeltaVMps <= 0;
                string bestId = null;
                bool bestRock = false;
                float bestSq = 0.085f * 0.085f;
                for (int i = 0; i < _orbitalBlipHits.Count; i++)
                {
                    if (spaceDryDv && _orbitalBlipHits[i].isRock) continue;
                    float dx = _orbitalBlipHits[i].uv.x - uv.x;
                    float dy = _orbitalBlipHits[i].uv.y - uv.y;
                    float sq = dx * dx + dy * dy;
                    if (sq < bestSq)
                    {
                        bestSq = sq;
                        bestId = _orbitalBlipHits[i].id;
                        bestRock = _orbitalBlipHits[i].isRock;
                    }
                }
                if (!string.IsNullOrEmpty(bestId))
                {
                    OnOrbitalBlipClicked?.Invoke(bestId, bestRock);
                    return true;
                }
            }
            else if (ActiveStage == TacSimActiveStage.PlanetarySurface && _surface?.TerrainGrid != null)
            {
                var sGrid = _surface.TerrainGrid;
                int sSpan = Math.Max(1, sGrid.SpanCells);
                int maxCellX = sGrid.OriginCellX + Math.Max(1, sGrid.Width * sSpan) - 1;
                int maxCellY = sGrid.OriginCellY + Math.Max(1, sGrid.Height * sSpan) - 1;
                int cx = Mathf.Clamp(_surfaceOriginX + Mathf.FloorToInt(uv.x * _surfaceSpanCells), sGrid.OriginCellX, maxCellX);
                int cy = Mathf.Clamp(_surfaceOriginY + Mathf.FloorToInt(uv.y * _surfaceSpanCells), sGrid.OriginCellY, maxCellY);
                OnSurfaceCellClicked?.Invoke(cx, cy);
                return true;
            }
            else if (ActiveStage == TacSimActiveStage.SimulatorArena && _arena?.TerrainGrid != null)
            {
                if (_arena.IsSpectatorTheaterActive)
                {
                    if (_replayUnitHits.Count == 0)
                        return false;
                    int bestIdx = -1;
                    float bestReplaySq = 0.085f * 0.085f;
                    for (int i = 0; i < _replayUnitHits.Count; i++)
                    {
                        float dx = _replayUnitHits[i].uv.x - uv.x;
                        float dy = _replayUnitHits[i].uv.y - uv.y;
                        float sq = dx * dx + dy * dy;
                        if (sq < bestReplaySq)
                        {
                            bestReplaySq = sq;
                            bestIdx = _replayUnitHits[i].rosterIndex;
                        }
                    }
                    if (bestIdx >= 0)
                    {
                        OnReplayMinimapUnitClicked?.Invoke(bestIdx);
                        return true;
                    }
                    return false;
                }

                if (_arena?.State?.IsWreck == true)
                    return false;

                string bestDesig = null;
                float bestSq = 0.075f * 0.075f;
                for (int i = 0; i < _arenaContactHits.Count; i++)
                {
                    if (!_arenaContactHits[i].canLock) continue;
                    float dx = _arenaContactHits[i].uv.x - uv.x;
                    float dy = _arenaContactHits[i].uv.y - uv.y;
                    float sq = dx * dx + dy * dy;
                    if (sq < bestSq)
                    {
                        bestSq = sq;
                        bestDesig = _arenaContactHits[i].designator;
                    }
                }
                if (!string.IsNullOrEmpty(bestDesig))
                {
                    OnArenaMinimapContactClicked?.Invoke(bestDesig);
                    return true;
                }

                if (_arena?.State?.Immobile == true || _arena?.IsPowerNotOnline == true)
                    return false;

                var grid = _arena.TerrainGrid;
                int span = Math.Max(1, grid.SpanCells);
                int maxCellX = grid.OriginCellX + Math.Max(1, grid.Width * span) - 1;
                int maxCellY = grid.OriginCellY + Math.Max(1, grid.Height * span) - 1;
                int cx = Mathf.Clamp(Mathf.FloorToInt(_arenaMinCellX + uv.x * _arenaSpanCellsX), grid.OriginCellX, maxCellX);
                int cy = Mathf.Clamp(Mathf.FloorToInt(_arenaMinCellY + uv.y * _arenaSpanCellsY), grid.OriginCellY, maxCellY);
                OnArenaMinimapCellClicked?.Invoke(cx, cy);
                return true;
            }
            return false;
        }

        private void HandleMapClick(PointerEventData eventData)
        {
            if (_mapRect == null || eventData == null) return;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_mapRect, eventData.position, eventData.pressEventCamera, out Vector2 local))
                return;
            Rect r = _mapRect.rect;
            if (r.width <= 1f || r.height <= 1f) return;
            Vector2 uv = new Vector2((local.x - r.x) / r.width, (local.y - r.y) / r.height);
            HandleClickAtUv(uv);
        }

        private void ApplyDockPlacement()
        {
            if (_rootRect == null) return;
            float h = IsCollapsed ? 24f : 236f;
            if (IsDockedMidLeft)
            {
                // Dock neatly on Mid-Left below Player Unit Frame (`y = -164`) and well above CommsDrawer
                SetRect(_rootRect, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(16f, -164f - h), new Vector2(232f, -164f));
            }
            else
            {
                // Dock neatly below the Top-Right Clock & Network Status pill (`y = -108..-68`)
                SetRect(_rootRect, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-232f, -112f - h), new Vector2(-16f, -112f));
            }
        }

        private static readonly Color DefaultHeaderColor = new Color(0.52f, 0.90f, 1f);
        private static readonly Color RecoverHeaderColor = new Color(1.0f, 0.56f, 0.48f);
        private static readonly Color ReadyHeaderColor = new Color(0.45f, 0.96f, 0.66f);

        private void DrawStationMinimap(Vector3 playerWorldPos, float playerYawDeg)
        {
            ClearPixels(new Color32(8, 13, 22, 255));
            _stationRoomHitRects.Clear();
            LastStationMinimapHasQuestBeacon = false;
            LastStationMinimapQuestFloorDelta = 0;
            LastStationMinimapDoorCount = 0;
            LastStationMinimapStairCount = 0;
            LastStationMinimapLabelCount = 0;
            HideStationRoomLabels();

            var pack = _station?.Pack;
            if (pack == null || pack.Rooms.Count == 0)
            {
                if (_headerText != null)
                {
                    _headerText.color = DefaultHeaderColor;
                    _headerText.text = "STATION RADAR";
                }
                return;
            }

            // Follow the player's deck automatically when the player changes floors or enters a new room
            int activeFloor = 0;
            AtlasRoomDef activeRoom = null;
            string curRoomId = _station.ActiveRoomEntryId ?? string.Empty;
            if (!string.IsNullOrEmpty(curRoomId) &&
                pack.Rooms.TryGetValue(curRoomId, out var matchedRoom))
            {
                activeRoom = matchedRoom;
                activeFloor = activeRoom.FloorIndex;
            }
            bool roomChanged = !string.IsNullOrEmpty(curRoomId) &&
                !string.Equals(curRoomId, _lastStationRoomEntryId, StringComparison.OrdinalIgnoreCase);
            if (activeFloor != _lastStationFloor || roomChanged)
            {
                _lastStationFloor = activeFloor;
                _lastStationRoomEntryId = curRoomId;
                InspectedStationFloor = activeFloor;
            }

            AtlasRoomDef questRoom = null;
            if (!string.IsNullOrEmpty(QuestObjectiveRoomEntry) &&
                pack.Rooms.TryGetValue(QuestObjectiveRoomEntry, out var matchedQuestRoom))
            {
                questRoom = matchedQuestRoom;
            }
            if (questRoom != null)
                LastStationMinimapQuestFloorDelta = questRoom.FloorIndex - InspectedStationFloor;

            if (_headerText != null)
            {
                _headerText.color = _questRecoverRigFirst ? new Color(1f, 0.48f, 0.42f, 1f) : DefaultHeaderColor;
                string deckTag = InspectedStationFloor == activeFloor ? $"DECK {InspectedStationFloor + 1}" : $"DECK {InspectedStationFloor + 1} (VIEW)";
                string portName = !string.IsNullOrEmpty(pack.Name) ? pack.Name.ToUpperInvariant() : "STATION";
                string stepPart = string.IsNullOrEmpty(_questStepTag) ? string.Empty : $" {_questStepTag}";
                string questTag = string.Empty;
                if (questRoom != null && LastStationMinimapQuestFloorDelta != 0)
                {
                    string arrow = LastStationMinimapQuestFloorDelta > 0 ? "▲" : "▼";
                    string sym = (!_questRecoverRigFirst && _questObjectiveIsTurnIn) ? "?" : "!";
                    string recPart = _questRecoverRigFirst ? " RECOVER RIG" : string.Empty;
                    questTag = $" [{arrow} D{questRoom.FloorIndex + 1}{sym}{recPart}{stepPart}]";
                }
                else if (questRoom != null && (_questRecoverRigFirst || !string.IsNullOrEmpty(_questStepTag)))
                {
                    string sym = (!_questRecoverRigFirst && _questObjectiveIsTurnIn) ? "?" : "!";
                    string recPart = _questRecoverRigFirst ? " RECOVER RIG" : string.Empty;
                    questTag = $" [{sym}{recPart}{stepPart}]";
                }
                _headerText.text = $"{deckTag} — {portName}{questTag}";
            }

            float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
            foreach (var r in pack.Rooms.Values)
            {
                if (r.FloorIndex != InspectedStationFloor) continue;
                if (r.MinX < minX) minX = r.MinX;
                if (r.MaxX > maxX) maxX = r.MaxX;
                if (r.MinY < minY) minY = r.MinY;
                if (r.MaxY > maxY) maxY = r.MaxY;
            }
            if (minX >= maxX || minY >= maxY) return;

            float cx = (minX + maxX) * 0.5f;
            float cy = (minY + maxY) * 0.5f;
            float span = Mathf.Max(Mathf.Max(maxX - minX, maxY - minY), 20f) * 1.12f / _zoom;

            // If zoomed in on active deck, center near active room
            if (_zoom > 1.1f && activeRoom != null && InspectedStationFloor == activeFloor)
            {
                cx = activeRoom.Center2D.x;
                cy = activeRoom.Center2D.y;
            }

            Vector2 AtlasToUv(float ax, float ay) => new Vector2(0.5f + (ax - cx) / span, 0.5f + (ay - cy) / span);

            // Draw room boxes on inspected deck and place crisp short-code labels
            int labelIdx = 0;
            foreach (var r in pack.Rooms.Values)
            {
                if (r.FloorIndex != InspectedStationFloor) continue;
                Vector2 u0 = AtlasToUv(r.MinX, r.MinY);
                Vector2 u1 = AtlasToUv(r.MaxX, r.MaxY);
                _stationRoomHitRects.Add((new Rect(u0.x, u0.y, u1.x - u0.x, u1.y - u0.y), r.EntryId));

                bool isCur = string.Equals(r.EntryId, _station.ActiveRoomEntryId, StringComparison.OrdinalIgnoreCase);
                bool isQuestRoom = questRoom != null && string.Equals(r.EntryId, questRoom.EntryId, StringComparison.OrdinalIgnoreCase);
                Color32 fill = isCur
                    ? new Color32(28, 84, 112, 255)
                    : (isQuestRoom
                        ? (_questRecoverRigFirst ? new Color32(78, 30, 28, 255) : new Color32(62, 52, 22, 255))
                        : (r.Restricted ? new Color32(48, 28, 34, 255) : new Color32(20, 34, 52, 255)));
                Color32 border = isQuestRoom
                    ? (_questRecoverRigFirst ? new Color32(255, 118, 98, 255) : new Color32(255, 214, 48, 255))
                    : (isCur ? new Color32(92, 226, 255, 255) : new Color32(68, 102, 134, 255));
                FillRectUv(u0, u1, fill);
                DrawRectOutlineUv(u0, u1, border);

                float rw = Mathf.Abs(u1.x - u0.x);
                float rh = Mathf.Abs(u1.y - u0.y);
                float minUx = Mathf.Min(u0.x, u1.x);
                float maxUx = Mathf.Max(u0.x, u1.x);
                float minUy = Mathf.Min(u0.y, u1.y);
                float maxUy = Mathf.Max(u0.y, u1.y);
                if (rw >= 0.12f && rh >= 0.08f && maxUx > 0.02f && minUx < 0.98f && maxUy > 0.02f && minUy < 0.98f)
                {
                    string shortCode = ResolveStationRoomShortCode(r);
                    if (!string.IsNullOrEmpty(shortCode))
                    {
                        Color lblColor = isQuestRoom
                            ? (_questRecoverRigFirst ? new Color(1f, 0.78f, 0.72f, 0.96f) : new Color(1f, 0.92f, 0.56f, 0.96f))
                            : (isCur ? new Color(0.84f, 0.98f, 1f, 0.96f) : new Color(0.66f, 0.80f, 0.92f, 0.84f));
                        PlaceStationRoomLabel(
                            ref labelIdx,
                            r.EntryId,
                            shortCode,
                            new Vector2(Mathf.Clamp01(minUx), Mathf.Clamp01(minUy)),
                            new Vector2(Mathf.Clamp01(maxUx), Mathf.Clamp01(maxUy)),
                            lblColor);
                    }
                }
            }
            LastStationMinimapLabelCount = labelIdx;

            // Draw doorway gap/threshold indicators on shared room walls and stair markers for inter-floor exits
            DrawStationMinimapExits(pack, AtlasToUv, _station.ActiveRoomEntryId);

            // Draw glowing gold quest objective beacon on inspected deck
            AtlasRoomDef beaconRoom = null;
            if (questRoom != null && questRoom.FloorIndex == InspectedStationFloor)
                beaconRoom = questRoom;
            else if (questRoom == null && _questCurrentRoomHasOffer && activeRoom != null && activeRoom.FloorIndex == InspectedStationFloor)
                beaconRoom = activeRoom;

            if (beaconRoom != null)
            {
                Vector2 qUv = AtlasToUv(beaconRoom.Center2D.x, beaconRoom.Center2D.y);
                if (qUv.x >= 0f && qUv.x <= 1f && qUv.y >= 0f && qUv.y <= 1f)
                {
                    DrawQuestBeaconPx(UvToPx(qUv), _questObjectiveIsTurnIn, isRecoverRig: _questRecoverRigFirst);
                    LastStationMinimapHasQuestBeacon = true;
                }
            }

            // Draw player arrow on active deck
            if (InspectedStationFloor == activeFloor && activeRoom != null)
            {
                // Approximate player atlas position from activeRoom center + world delta
                Vector3 roomSpawn = _station.GetRoomSpawnPosition(activeRoom.EntryId);
                float pax = activeRoom.Center2D.x + (playerWorldPos.x - roomSpawn.x);
                float pay = activeRoom.Center2D.y + (playerWorldPos.z - roomSpawn.z);
                Vector2 pUv = AtlasToUv(pax, pay);
                DrawHeadingArrowUv(pUv, playerYawDeg, new Color32(110, 255, 180, 255));
            }
        }

        private void HideStationRoomLabels()
        {
            _stationRoomLabelTextByEntry.Clear();
            for (int i = 0; i < _stationRoomLabelsPool.Count; i++)
            {
                if (_stationRoomLabelsPool[i] != null && _stationRoomLabelsPool[i].gameObject.activeSelf)
                    _stationRoomLabelsPool[i].gameObject.SetActive(false);
            }
        }

        private void PlaceStationRoomLabel(ref int idx, string roomEntryId, string shortCode, Vector2 uvMin, Vector2 uvMax, Color color)
        {
            if (!string.IsNullOrEmpty(roomEntryId))
                _stationRoomLabelTextByEntry[roomEntryId] = shortCode;
            if (_stationLabelsRoot == null)
            {
                idx++;
                return;
            }
            Text lbl;
            if (idx < _stationRoomLabelsPool.Count && _stationRoomLabelsPool[idx] != null)
            {
                lbl = _stationRoomLabelsPool[idx];
            }
            else
            {
                lbl = CreateText(_stationLabelsRoot, shortCode, 8, FontStyle.Bold, TextAnchor.MiddleCenter, color);
                lbl.horizontalOverflow = HorizontalWrapMode.Overflow;
                lbl.verticalOverflow = VerticalWrapMode.Overflow;
                if (idx < _stationRoomLabelsPool.Count) _stationRoomLabelsPool[idx] = lbl;
                else _stationRoomLabelsPool.Add(lbl);
            }
            lbl.text = shortCode;
            lbl.color = color;
            SetRect(lbl.rectTransform, uvMin, uvMax, Vector2.zero, Vector2.zero);
            if (!lbl.gameObject.activeSelf) lbl.gameObject.SetActive(true);
            idx++;
        }

        public static string ResolveStationRoomShortCode(AtlasRoomDef room)
        {
            if (room == null) return string.Empty;
            string low = $"{room.EntryId} {room.Name}".ToLowerInvariant();
            if (low.Contains("arrivals")) return "ARR";
            if (low.Contains("concourse")) return "CONC";
            if (low.Contains("chandlery")) return "CHND";
            if (low.Contains("registry") || low.Contains("co-op") || low.Contains("coop")) return "CO-OP";
            if (low.Contains("exchange")) return "EXCH";
            if (low.Contains("berth") || low.Contains("gallery") || low.Contains("dock")) return "BERTH";
            if (low.Contains("commons") || low.Contains("bar") || low.Contains("cantina") || low.Contains("saloon")) return "BAR";
            if (low.Contains("receiving")) return "RECV";
            if (low.Contains("service")) return "SVC";
            if (low.Contains("sim_red")) return "SIM-R";
            if (low.Contains("sim_blue")) return "SIM-B";
            if (low.Contains("sim")) return "SIM";
            if (low.Contains("tycho") || low.Contains("mutual") || low.Contains("agency")) return "TYCH";
            if (low.Contains("clearing") || low.Contains("bank")) return "CLRG";
            if (low.Contains("assay") || low.Contains("mining")) return "ASSAY";
            if (low.Contains("yard") || low.Contains("repair")) return "YARD";
            string rawName = string.IsNullOrWhiteSpace(room.Name) ? room.EntryId : room.Name;
            if (string.IsNullOrWhiteSpace(rawName)) return string.Empty;
            var parts = rawName.Split(new[] { ' ', '-', '_', '.' }, StringSplitOptions.RemoveEmptyEntries);
            string word = parts.Length > 0 ? parts[parts.Length - 1] : rawName;
            return word.Length > 4 ? word.Substring(0, 4).ToUpperInvariant() : word.ToUpperInvariant();
        }

        private void DrawStationMinimapExits(AtlasNeighborhoodPack pack, Func<float, float, Vector2> atlasToUv, string activeRoomEntryId)
        {
            if (pack == null || pack.Exits == null || pack.Exits.Count == 0)
                return;

            var drawnPairs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Color32 activeDoorColor = new Color32(150, 255, 224, 255);
            Color32 openDoorColor = new Color32(95, 206, 190, 255);
            Color32 openGapColor = new Color32(18, 42, 62, 255);
            Color32 lockedDoorColor = new Color32(236, 86, 78, 255);
            Color32 jambColor = new Color32(215, 248, 255, 255);

            for (int i = 0; i < pack.Exits.Count; i++)
            {
                var ex = pack.Exits[i];
                if (ex == null || ex.Hidden) continue;
                if (!pack.Rooms.TryGetValue(ex.FromRoom, out var rA) || !pack.Rooms.TryGetValue(ex.ToRoom, out var rB))
                    continue;

                // Inter-floor stair/ladder chevron on the inspected deck
                if (rA.FloorIndex != rB.FloorIndex)
                {
                    if (ex.Locked) continue;
                    AtlasRoomDef onFloor = rA.FloorIndex == InspectedStationFloor
                        ? rA
                        : (rB.FloorIndex == InspectedStationFloor ? rB : null);
                    if (onFloor == null) continue;
                    AtlasRoomDef otherFloor = ReferenceEquals(onFloor, rA) ? rB : rA;
                    bool goesUp = otherFloor.FloorIndex > onFloor.FloorIndex;
                    float ax = ex.HasExplicitPortal ? ex.PortalA.x : (onFloor.MinX + onFloor.Size2D.x * 0.22f);
                    float ay = ex.HasExplicitPortal ? ex.PortalA.z : (onFloor.MaxY - onFloor.Size2D.y * 0.22f);
                    ax = Mathf.Clamp(ax, onFloor.MinX + 2.5f, onFloor.MaxX - 2.5f);
                    ay = Mathf.Clamp(ay, onFloor.MinY + 2.5f, onFloor.MaxY - 2.5f);
                    Vector2 sUv = atlasToUv(ax, ay);
                    if (sUv.x >= 0.02f && sUv.x <= 0.98f && sUv.y >= 0.02f && sUv.y <= 0.98f)
                    {
                        DrawStairChevronPx(UvToPx(sUv), goesUp);
                        LastStationMinimapStairCount++;
                    }
                    continue;
                }

                if (rA.FloorIndex != InspectedStationFloor)
                    continue;

                string pairKey = string.Compare(rA.EntryId, rB.EntryId, StringComparison.OrdinalIgnoreCase) <= 0
                    ? rA.EntryId + "|" + rB.EntryId
                    : rB.EntryId + "|" + rA.EntryId;
                if (!drawnPairs.Add(pairKey))
                    continue;

                bool touchesActiveRoom = !string.IsNullOrEmpty(activeRoomEntryId) &&
                    (string.Equals(rA.EntryId, activeRoomEntryId, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(rB.EntryId, activeRoomEntryId, StringComparison.OrdinalIgnoreCase));
                Color32 doorColor = touchesActiveRoom ? activeDoorColor : openDoorColor;
                int halfSpan = touchesActiveRoom ? 6 : 5;

                // Compute segment midpoint when portal.at encodes a full shared-wall segment [PortalA, PortalB]
                // so doorway indicators sit centered on the shared wall rather than pinned to the segment's min corner.
                Vector3 portalMid = (ex.HasExplicitPortal && ex.PortalB.sqrMagnitude > 0.01f)
                    ? (ex.PortalA + ex.PortalB) * 0.5f
                    : ex.PortalA;

                // Shared horizontal wall (Y constant) -> doorway sits on horizontal border
                if (Mathf.Abs(rA.MaxY - rB.MinY) < 0.25f || Mathf.Abs(rB.MaxY - rA.MinY) < 0.25f)
                {
                    float yShared = Mathf.Abs(rA.MaxY - rB.MinY) < 0.25f ? rA.MaxY : rA.MinY;
                    float xMin = Mathf.Max(rA.MinX, rB.MinX);
                    float xMax = Mathf.Min(rA.MaxX, rB.MaxX);
                    if (xMax - xMin < 2.2f) continue;
                    float marginX = Mathf.Min(3.5f, (xMax - xMin) * 0.25f);
                    bool usableExplicitX = ex.HasExplicitPortal && portalMid.x >= xMin - 0.5f && portalMid.x <= xMax + 0.5f;
                    float cx = usableExplicitX ? Mathf.Clamp(portalMid.x, xMin + marginX, xMax - marginX) : (xMin + xMax) * 0.5f;
                    Vector2 dUv = atlasToUv(cx, yShared);
                    if (dUv.x < 0f || dUv.x > 1f || dUv.y < 0f || dUv.y > 1f) continue;
                    DrawDoorwayThresholdPx(UvToPx(dUv), isHorizontalWall: true, ex.Locked, doorColor, openGapColor, lockedDoorColor, jambColor, halfSpan);
                    LastStationMinimapDoorCount++;
                }
                // Shared vertical wall (X constant) -> doorway sits on vertical border
                else if (Mathf.Abs(rA.MaxX - rB.MinX) < 0.25f || Mathf.Abs(rB.MaxX - rA.MinX) < 0.25f)
                {
                    float xShared = Mathf.Abs(rA.MaxX - rB.MinX) < 0.25f ? rA.MaxX : rA.MinX;
                    float yMin = Mathf.Max(rA.MinY, rB.MinY);
                    float yMax = Mathf.Min(rA.MaxY, rB.MaxY);
                    if (yMax - yMin < 2.2f) continue;
                    float marginY = Mathf.Min(3.5f, (yMax - yMin) * 0.25f);
                    bool usableExplicitY = ex.HasExplicitPortal && portalMid.z >= yMin - 0.5f && portalMid.z <= yMax + 0.5f;
                    float cy = usableExplicitY ? Mathf.Clamp(portalMid.z, yMin + marginY, yMax - marginY) : (yMin + yMax) * 0.5f;
                    Vector2 dUv = atlasToUv(xShared, cy);
                    if (dUv.x < 0f || dUv.x > 1f || dUv.y < 0f || dUv.y > 1f) continue;
                    DrawDoorwayThresholdPx(UvToPx(dUv), isHorizontalWall: false, ex.Locked, doorColor, openGapColor, lockedDoorColor, jambColor, halfSpan);
                    LastStationMinimapDoorCount++;
                }
            }
        }

        private void DrawDoorwayThresholdPx(
            Vector2 center,
            bool isHorizontalWall,
            bool locked,
            Color32 openBar,
            Color32 gapFill,
            Color32 lockedBar,
            Color32 jambCol,
            int halfSpan = 5)
        {
            int cx = Mathf.RoundToInt(center.x);
            int cy = Mathf.RoundToInt(center.y);
            Color32 barCol = locked ? lockedBar : openBar;

            if (isHorizontalWall)
            {
                // Carve open threshold through horizontal wall border
                for (int dx = -halfSpan; dx <= halfSpan; dx++)
                {
                    Plot(cx + dx, cy - 1, gapFill);
                    Plot(cx + dx, cy, barCol);
                    Plot(cx + dx, cy + 1, gapFill);
                }
                // Crisp vertical jamb ticks flanking the opening
                for (int dy = -2; dy <= 2; dy++)
                {
                    Plot(cx - halfSpan - 1, cy + dy, jambCol);
                    Plot(cx + halfSpan + 1, cy + dy, jambCol);
                }
            }
            else
            {
                // Carve open threshold through vertical wall border
                for (int dy = -halfSpan; dy <= halfSpan; dy++)
                {
                    Plot(cx - 1, cy + dy, gapFill);
                    Plot(cx, cy + dy, barCol);
                    Plot(cx + 1, cy + dy, gapFill);
                }
                // Crisp horizontal jamb ticks flanking the opening
                for (int dx = -2; dx <= 2; dx++)
                {
                    Plot(cx + dx, cy - halfSpan - 1, jambCol);
                    Plot(cx + dx, cy + halfSpan + 1, jambCol);
                }
            }
        }

        private void DrawStairChevronPx(Vector2 center, bool goesUp)
        {
            int cx = Mathf.RoundToInt(center.x);
            int cy = Mathf.RoundToInt(center.y);
            Color32 col = goesUp ? new Color32(110, 232, 255, 255) : new Color32(255, 198, 84, 255);
            int dir = goesUp ? 1 : -1;
            // Draw small ▲ / ▼ chevron
            Plot(cx, cy + dir * 2, col);
            for (int dx = -1; dx <= 1; dx++) Plot(cx + dx, cy + dir, col);
            for (int dx = -2; dx <= 2; dx++) Plot(cx + dx, cy, col);
            Plot(cx - 3, cy - dir, col);
            Plot(cx + 3, cy - dir, col);
        }

        private void DrawQuestBeaconPx(Vector2 center, bool isTurnIn, bool isRecoverRig = false, bool isOreReady = false)
        {
            Color32 core = isRecoverRig
                ? new Color32(255, 118, 98, 255)
                : (isOreReady
                    ? new Color32(84, 238, 152, 255)
                    : (isTurnIn ? new Color32(255, 226, 72, 255) : new Color32(255, 212, 42, 255)));
            Color32 ring = isRecoverRig
                ? new Color32(255, 182, 168, 255)
                : (isOreReady ? new Color32(162, 255, 204, 255) : new Color32(255, 240, 140, 255));
            int cx = Mathf.RoundToInt(center.x);
            int cy = Mathf.RoundToInt(center.y);
            const int r = 5;
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Mathf.Abs(dx) + Mathf.Abs(dy) <= r)
                        Plot(cx + dx, cy + dy, core);
                }
            }
            DrawCircleOutline(center, 8.5f, ring);
        }

        public static string ResolveShipCompartmentShortCode(string compId)
        {
            string key = (compId ?? string.Empty).Trim().ToLowerInvariant();
            switch (key)
            {
                case "bridge": return "BRG";
                case "passage": return "PSG";
                case "crew": return "CRW";
                case "airlock": return "LCK";
                case "hold": return "HLD";
                case "bay": return "BAY";
                case "engineering": return "SIM";
                default: return key.Length > 3 ? key.Substring(0, 3).ToUpperInvariant() : key.ToUpperInvariant();
            }
        }

        private void DrawShipInteriorMinimap(Vector3 playerWorldPos, float playerYawDeg)
        {
            ClearPixels(new Color32(8, 14, 24, 255));
            _shipCompHitRects.Clear();
            HideStationRoomLabels();
            LastShipMinimapHasQuestBeacon = false;
            LastShipMinimapLabelCount = 0;
            LastShipMinimapHatchCount = 0;
            LastShipMinimapHasSimBeacon = false;

            bool deckWrecked = _space != null && _space.IsHullWrecked;
            bool deckDocking = _space != null && _space.IsDockingActive;
            string activeId = _ship != null ? _ship.ActiveCompartmentId : "bridge";
            string effectiveTarget = deckDocking ? string.Empty : (QuestShipCompartment ?? string.Empty);
            if (!string.IsNullOrEmpty(effectiveTarget) &&
                string.Equals(effectiveTarget, "bay", StringComparison.OrdinalIgnoreCase) &&
                _ship?.Template != null &&
                !_ship.Template.Compartments.ContainsKey("bay") &&
                _ship.Template.Compartments.ContainsKey("hold"))
            {
                effectiveTarget = "hold";
            }

            if (_headerText != null)
            {
                _headerText.color = (deckWrecked || _questRecoverRigFirst)
                    ? RecoverHeaderColor
                    : (_questOreHoldReady ? ReadyHeaderColor : DefaultHeaderColor);
                string stepPart = string.IsNullOrEmpty(_questStepTag) ? string.Empty : $" {_questStepTag}";
                string questTag = string.Empty;
                if (!deckDocking && !string.IsNullOrEmpty(effectiveTarget) &&
                    !string.Equals(effectiveTarget, activeId, StringComparison.OrdinalIgnoreCase))
                {
                    if (_questRecoverRigFirst &&
                        string.Equals(QuestShipCompartment, "bay", StringComparison.OrdinalIgnoreCase))
                        questTag = $" [RECOVER RIG -> {effectiveTarget.ToUpperInvariant()}!{stepPart}]";
                    else
                        questTag = $" [→ {effectiveTarget.ToUpperInvariant()}!{stepPart}]";
                }
                else if (!deckDocking && _questRecoverRigFirst)
                {
                    questTag = $" [RECOVER RIG!{stepPart}]";
                }
                string stateTag = (deckWrecked ? " [WRECK]" : string.Empty) + (deckDocking ? " [DOCKING]" : string.Empty);
                _headerText.text = $"HULL DECKPLAN — {(activeId ?? "ABOARD").ToUpperInvariant()}{stateTag}{questTag}";
            }

            // Clean schematic layout of Dray / Corvette compartments (Review B-194: filter to hull template when present).
            var baseLayout = new (string id, Rect r)[]
            {
                ("bridge",      new Rect(0.32f, 0.72f, 0.36f, 0.20f)),
                ("passage",     new Rect(0.36f, 0.44f, 0.28f, 0.24f)),
                ("crew",        new Rect(0.08f, 0.44f, 0.24f, 0.24f)),
                ("airlock",     new Rect(0.68f, 0.44f, 0.24f, 0.24f)),
                ("hold",        new Rect(0.28f, 0.16f, 0.44f, 0.24f)),
                ("bay",         new Rect(0.08f, 0.16f, 0.18f, 0.24f)),
                ("engineering", new Rect(0.74f, 0.16f, 0.18f, 0.24f)),
            };
            var shipTemplateComps = _ship?.Template?.Compartments;
            var layoutList = new List<(string id, Rect r)>(baseLayout.Length);
            if (shipTemplateComps != null && shipTemplateComps.Count > 0)
            {
                for (int i = 0; i < baseLayout.Length; i++)
                {
                    if (shipTemplateComps.ContainsKey(baseLayout[i].id))
                        layoutList.Add(baseLayout[i]);
                }
            }
            if (layoutList.Count == 0)
            {
                for (int i = 0; i < baseLayout.Length; i++)
                    layoutList.Add(baseLayout[i]);
            }
            var layout = layoutList.ToArray();

            var rectById = new Dictionary<string, Rect>(layout.Length, StringComparer.OrdinalIgnoreCase);
            bool recoverBayTarget = _questRecoverRigFirst &&
                string.Equals(QuestShipCompartment, "bay", StringComparison.OrdinalIgnoreCase);
            Vector2 activeCenter = new Vector2(0.5f, 0.5f);
            Vector2? beaconCenter = null;
            Vector2? simCenter = null;
            int labelIdx = 0;

            for (int i = 0; i < layout.Length; i++)
            {
                var item = layout[i];
                rectById[item.id] = item.r;
                _shipCompHitRects.Add((item.r, item.id));
                bool isCur = string.Equals(item.id, activeId, StringComparison.OrdinalIgnoreCase);
                bool isQuest = !string.IsNullOrEmpty(effectiveTarget) &&
                               string.Equals(item.id, effectiveTarget, StringComparison.OrdinalIgnoreCase);
                bool isSimBay = string.Equals(item.id, "engineering", StringComparison.OrdinalIgnoreCase);
                Color32 questFill = recoverBayTarget
                    ? new Color32(82, 26, 28, 255)
                    : (_questOreHoldReady ? new Color32(18, 66, 46, 255) : new Color32(62, 52, 22, 255));
                Color32 questBorder = recoverBayTarget
                    ? new Color32(255, 118, 98, 255)
                    : (_questOreHoldReady ? new Color32(84, 238, 152, 255) : new Color32(255, 214, 48, 255));
                Color32 fill = isCur
                    ? new Color32(28, 92, 118, 255)
                    : (isQuest ? questFill : (isSimBay ? new Color32(16, 48, 68, 255) : new Color32(18, 34, 52, 255)));
                Color32 border = isQuest
                    ? questBorder
                    : (isCur ? new Color32(102, 234, 255, 255) : (isSimBay ? new Color32(72, 208, 245, 255) : new Color32(66, 98, 128, 255)));
                FillRectUv(item.r.min, item.r.max, fill);
                DrawRectOutlineUv(item.r.min, item.r.max, border);

                string shortCode = ResolveShipCompartmentShortCode(item.id);
                Color lblCol = isCur
                    ? new Color(0.88f, 0.99f, 1.0f, 1f)
                    : (isQuest ? new Color(1.0f, 0.93f, 0.54f, 1f) : (isSimBay ? new Color(0.55f, 0.94f, 1.0f, 1f) : new Color(0.72f, 0.84f, 0.94f, 0.95f)));
                PlaceStationRoomLabel(ref labelIdx, item.id, shortCode, item.r.min, item.r.max, lblCol);
                LastShipMinimapLabelCount++;

                if (isCur) activeCenter = item.r.center;
                if (isQuest) beaconCenter = item.r.center;
                if (isSimBay) simCenter = new Vector2(item.r.xMax - 0.035f, item.r.yMax - 0.035f);
            }

            // Wave 208: Draw hatch / stair connectors linking adjacent compartments
            var hatchLinks = new (string a, string b, bool isStair)[]
            {
                ("bridge",  "passage",     true),
                ("crew",    "passage",     false),
                ("passage", "airlock",     false),
                ("passage", "hold",        true),
                ("bay",     "hold",        false),
                ("hold",    "engineering", false),
            };
            Color32 activeHatchCol = new Color32(150, 255, 224, 255);
            Color32 normalHatchCol = new Color32(95, 206, 190, 255);
            for (int h = 0; h < hatchLinks.Length; h++)
            {
                var link = hatchLinks[h];
                if (!rectById.TryGetValue(link.a, out var rA) || !rectById.TryGetValue(link.b, out var rB))
                    continue;
                bool touchesActive = string.Equals(link.a, activeId, StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(link.b, activeId, StringComparison.OrdinalIgnoreCase);
                Color32 hCol = touchesActive ? activeHatchCol : normalHatchCol;
                Vector2 midUv = (rA.center + rB.center) * 0.5f;
                Vector2 pA = UvToPx(rA.center);
                Vector2 pB = UvToPx(rB.center);
                Vector2 segMid = UvToPx(midUv);
                bool verticalLink = Mathf.Abs(rA.center.y - rB.center.y) >= Mathf.Abs(rA.center.x - rB.center.x);
                if (verticalLink)
                {
                    float yEdge = rA.center.y > rB.center.y ? (rA.yMin + rB.yMax) * 0.5f : (rB.yMin + rA.yMax) * 0.5f;
                    float xMid = (Mathf.Max(rA.xMin, rB.xMin) + Mathf.Min(rA.xMax, rB.xMax)) * 0.5f;
                    segMid = UvToPx(new Vector2(xMid, yEdge));
                    DrawLine(new Vector2(segMid.x, segMid.y - 4f), new Vector2(segMid.x, segMid.y + 4f), hCol);
                    DrawLine(new Vector2(segMid.x - 1f, segMid.y - 4f), new Vector2(segMid.x - 1f, segMid.y + 4f), hCol);
                }
                else
                {
                    float xEdge = rA.center.x < rB.center.x ? (rA.xMax + rB.xMin) * 0.5f : (rB.xMax + rA.xMin) * 0.5f;
                    float yMid = (Mathf.Max(rA.yMin, rB.yMin) + Mathf.Min(rA.yMax, rB.yMax)) * 0.5f;
                    segMid = UvToPx(new Vector2(xEdge, yMid));
                    DrawLine(new Vector2(segMid.x - 4f, segMid.y), new Vector2(segMid.x + 4f, segMid.y), hCol);
                    DrawLine(new Vector2(segMid.x - 4f, segMid.y - 1f), new Vector2(segMid.x + 4f, segMid.y - 1f), hCol);
                }
                if (link.isStair)
                {
                    bool goesUp = string.Equals(link.a, "bridge", StringComparison.OrdinalIgnoreCase);
                    DrawStairChevronPx(new Vector2(segMid.x + 10f, segMid.y), goesUp);
                }
                LastShipMinimapHatchCount++;
            }

            if (simCenter.HasValue)
            {
                Vector2 sPx = UvToPx(simCenter.Value);
                DrawFilledCircle(sPx, 2.5f, new Color32(84, 232, 255, 255));
                LastShipMinimapHasSimBeacon = true;
            }
            if (beaconCenter.HasValue)
            {
                Vector2 bPx = UvToPx(beaconCenter.Value);
                DrawQuestBeaconPx(bPx, isTurnIn: false, isRecoverRig: recoverBayTarget, isOreReady: !recoverBayTarget && _questOreHoldReady);
                if (recoverBayTarget)
                    DrawCircleOutline(bPx, 11f, new Color32(255, 118, 98, 255));
                LastShipMinimapHasQuestBeacon = true;
            }
            DrawHeadingArrowUv(activeCenter, playerYawDeg, new Color32(110, 255, 180, 255));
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

        private void DrawOrbitalRadar(float shipYawDeg)
        {
            ClearPixels(new Color32(6, 11, 19, 255));
            _orbitalBlipHits.Clear();
            LastSpaceMinimapHasPdcRing = false;
            LastSpaceMinimapPdcAlert = false;
            LastSpaceMinimapHasLockLine = false;
            LastSpaceMinimapLockLineColor = default;
            LastSpaceMinimapDerelictCount = 0;
            LastSpaceMinimapHostileCount = 0;
            LastSpaceMinimapInboundTorpedoCount = 0;
            LastSpaceMinimapOutboundTorpedoCount = 0;
            LastSpaceMinimapVelocityVectorCount = 0;
            LastSpaceMinimapHasOwnVelocityVector = false;
            LastSpaceMinimapHasOwnBurnVector = false;
            LastSpaceMinimapTorpedoTrajectoryCount = 0;
            LastSpaceMinimapHasSpinalCone = false;
            LastSpaceMinimapSpinalOnBore = false;
            LastSpaceMinimapHasLeadPip = false;

            double rangeKm = _space != null ? Math.Max(1.0, _space.RadarRangeKm / _zoom) : 1000.0;
            if (_spaceRangeRingsText != null)
            {
                // Review B-194 / B-48: Preserve one decimal place on sub-10 km non-integer rings.
                string FormatRingKm(double km)
                {
                    double safe = Math.Max(0.1, km);
                    double rounded = Math.Round(safe);
                    if (safe >= 10.0 || Math.Abs(safe - rounded) < 0.05)
                        return ((int)rounded).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    return safe.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
                }
                string r1 = FormatRingKm(rangeKm * (0.16 / 0.46));
                string r2 = FormatRingKm(rangeKm * (0.32 / 0.46));
                string r3 = FormatRingKm(rangeKm);
                _spaceRangeRingsText.text = $"RINGS {r1}/{r2}/{r3} KM";
                if (!_spaceRangeRingsText.gameObject.activeSelf)
                    _spaceRangeRingsText.gameObject.SetActive(true);
            }
            bool spaceDryDv = _space != null && _space.HasDeltaV && _space.DeltaVMps <= 0;
            bool spaceWrecked = _space != null && _space.IsHullWrecked;
            bool spaceDocking = _space != null && _space.IsDockingActive;
            bool pdcAlert = !spaceWrecked && !spaceDocking && _space != null && _space.IncomingTorpedoesInPdcRange > 0;
            int hostileCount = 0;
            int derelictHeaderCount = 0;
            string liveLockId = ResolveEffectiveSpaceLockId(_space);
            bool hasLiveLockId = !string.IsNullOrEmpty(liveLockId);
            bool IsBlipLocked(TacSim.Space.OrbitalRadarBlip blip) =>
                !blip.IsTorpedo &&
                (hasLiveLockId
                    ? string.Equals(blip.Id, liveLockId, StringComparison.OrdinalIgnoreCase)
                    : blip.IsLocked);
            bool useActiveLock = _space != null && _space.ActiveLock != null &&
                (!hasLiveLockId || string.Equals(_space.ActiveLock.ShipId, liveLockId, StringComparison.OrdinalIgnoreCase));
            string lockedHeaderLabel = useActiveLock
                ? (!string.IsNullOrEmpty(_space.ActiveLock.Label) ? _space.ActiveLock.Label : _space.ActiveLock.ShipId)
                : string.Empty;
            bool lockedIsDerelict = false;
            bool lockedNonThreat = _space != null && _space.IsLockedContactDerelictOrFriendly(out lockedIsDerelict);
            bool lockedIsNeutral = lockedNonThreat && !lockedIsDerelict && _space != null && _space.IsLockedContactNeutral();
            bool lockedIsFriendly = lockedNonThreat && !lockedIsDerelict && !lockedIsNeutral;
            bool lockedInPdc = !spaceWrecked && !spaceDocking && !lockedNonThreat && useActiveLock && _space.PdcRangeKm > 0.05 &&
                _space.ActiveLock.RangeM > 0.0 && _space.ActiveLock.RangeM <= _space.PdcRangeKm * 1000.0;
            var headerBlips = _space?.RadarBlips;
            if (headerBlips != null)
            {
                for (int hi = 0; hi < headerBlips.Count; hi++)
                {
                    var hb = headerBlips[hi];
                    if (hb.IsTorpedo || hb.IsRock) continue;
                    if (IsBlipLocked(hb))
                    {
                        if (string.IsNullOrEmpty(lockedHeaderLabel))
                            lockedHeaderLabel = !string.IsNullOrEmpty(hb.Label) ? hb.Label : hb.Id;
                        if (hb.IsDerelict)
                        {
                            lockedIsDerelict = true;
                            lockedIsFriendly = false;
                            lockedIsNeutral = false;
                            lockedInPdc = false;
                        }
                        else if (hb.IsFriendly)
                        {
                            lockedIsFriendly = true;
                            lockedIsDerelict = false;
                            lockedIsNeutral = false;
                            lockedInPdc = false;
                        }
                        else if (!hb.IsHostile)
                        {
                            lockedIsNeutral = true;
                            lockedIsFriendly = false;
                            lockedIsDerelict = false;
                            lockedInPdc = false;
                        }
                        else if (!spaceWrecked && !spaceDocking && !lockedInPdc && _space != null && _space.PdcRangeKm > 0.05)
                        {
                            double distKm = Math.Sqrt(hb.OffsetXKm * hb.OffsetXKm + hb.OffsetYKm * hb.OffsetYKm + hb.OffsetZKm * hb.OffsetZKm);
                            if (distKm > 0.001 && distKm <= _space.PdcRangeKm)
                                lockedInPdc = true;
                        }
                    }
                    if (hb.IsDerelict)
                        derelictHeaderCount++;
                    else if (hb.IsHostile)
                        hostileCount++;
                }
            }
            LastSpaceMinimapHostileCount = hostileCount;
            if (_headerText != null)
            {
                _headerText.color = (spaceWrecked || pdcAlert || spaceDryDv) ? RecoverHeaderColor : DefaultHeaderColor;
                string foePart = hostileCount > 0
                    ? $" · {hostileCount} {(hostileCount == 1 ? "FOE" : "FOES")}"
                    : string.Empty;
                string hulkPart = derelictHeaderCount > 0
                    ? $" · {derelictHeaderCount} {(derelictHeaderCount == 1 ? "HULK" : "HULKS")}"
                    : string.Empty;
                string lockRoleTag = lockedIsDerelict
                    ? " [HULK]"
                    : (lockedIsFriendly
                        ? " [ALLY]"
                        : (lockedIsNeutral ? " [NEUTRAL]" : (lockedInPdc ? " [IN PDC]" : string.Empty)));
                string lockPart = !string.IsNullOrEmpty(lockedHeaderLabel)
                    ? $" · LOCK {lockedHeaderLabel.Trim().ToUpperInvariant()}{lockRoleTag}"
                    : string.Empty;
                string outTorpPart = _space != null && _space.OutboundTorpedoCount > 0
                    ? $" · {_space.OutboundTorpedoCount} OUT{(_space.MinOutboundTorpedoTtiSeconds >= 0 ? $" T-{_space.MinOutboundTorpedoTtiSeconds}s" : string.Empty)}"
                    : string.Empty;
                string inTorpPart = _space != null && _space.IncomingTorpedoCount > 0
                    ? $" · {_space.IncomingTorpedoCount} IN{(_space.MinTorpedoTtiSeconds >= 0 ? $" T-{_space.MinTorpedoTtiSeconds}s" : string.Empty)}"
                    : string.Empty;
                string burnPart = !spaceWrecked && !spaceDocking && _space != null && _space.OwnBurnGLoad >= 0.05f
                    ? $" · {_space.OwnBurnGLoad:0.0}G"
                    : string.Empty;
                string wreckPart = spaceWrecked ? " [WRECK]" : string.Empty;
                string dvPart = spaceDryDv ? " [0 dV]" : string.Empty;
                string dockPart = (_space != null && _space.IsDockingActive) ? " [DOCKING]" : string.Empty;
                string pdcPart = pdcAlert ? " [PDC ALERT]" : string.Empty;
                _headerText.text =
                    $"ORBITAL RADAR ({rangeKm:0} KM){foePart}{hulkPart}{lockPart}{outTorpPart}{inTorpPart}{burnPart}{wreckPart}{dvPart}{dockPart}{pdcPart}";
            }

            Vector2 center = new Vector2(MapTexSize * 0.5f, MapTexSize * 0.5f);
            Color32 ringCol = new Color32(34, 62, 86, 255);
            DrawCircleOutline(center, MapTexSize * 0.16f, ringCol);
            DrawCircleOutline(center, MapTexSize * 0.32f, ringCol);
            DrawCircleOutline(center, MapTexSize * 0.46f, ringCol);
            DrawLine(new Vector2(center.x, 6), new Vector2(center.x, MapTexSize - 6), ringCol);
            DrawLine(new Vector2(6, center.y), new Vector2(MapTexSize - 6, center.y), ringCol);

            if (_space != null && _space.PdcRangeKm > 0.05)
            {
                float pdcRadiusPx = Mathf.Clamp((float)(_space.PdcRangeKm / rangeKm) * MapTexSize * 0.46f, 8f, MapTexSize * 0.46f);
                Color32 pdcCol = pdcAlert ? new Color32(255, 68, 68, 255) : new Color32(56, 189, 248, 255);
                DrawCircleOutline(center, pdcRadiusPx, pdcCol);
                LastSpaceMinimapHasPdcRing = true;
                LastSpaceMinimapPdcAlert = pdcAlert;
            }

            // Own-ship velocity / prograde vector tick (cyan) from center when moving
            if (_space != null)
            {
                float vxRight = _space.OwnVelocityUnityMps.x;
                float vyUp = _space.OwnVelocityUnityMps.z;
                float spdMps = Mathf.Sqrt(vxRight * vxRight + vyUp * vyUp);
                if (spdMps <= 5f && _space.HasProgradeVector && _space.ShipSpeedMps > 5f)
                {
                    float rad = _space.ProgradeBearingDeg * Mathf.Deg2Rad;
                    vxRight = Mathf.Sin(rad) * _space.ShipSpeedMps;
                    vyUp = Mathf.Cos(rad) * _space.ShipSpeedMps;
                    spdMps = _space.ShipSpeedMps;
                }
                if (spdMps > 5f)
                {
                    float lenPx = Mathf.Clamp((float)(Math.Log10(1.0 + (spdMps / 1000.0) * 20.0) * 18.0), 12f, 26f);
                    Vector2 tip = center + new Vector2((vxRight / spdMps) * lenPx, (vyUp / spdMps) * lenPx);
                    DrawLine(center, tip, new Color32(56, 189, 248, 255));
                    DrawFilledCircle(tip, 2.0f, new Color32(125, 211, 252, 255));
                    LastSpaceMinimapHasOwnVelocityVector = true;
                }

                // Own-ship live thrust/burn vector (amber-orange) when accelerating (suppressed on wrecked hull or active docking)
                if (!spaceWrecked && !spaceDocking)
                {
                    float axRight = _space.OwnAccelUnityMps2.x;
                    float ayUp = _space.OwnAccelUnityMps2.z;
                    float accPlanar = Mathf.Sqrt(axRight * axRight + ayUp * ayUp);
                    if (accPlanar >= 0.5f)
                    {
                        float aLenPx = Mathf.Clamp((float)(Math.Log10(1.0 + accPlanar) * 16.0), 12f, 28f);
                        Vector2 aTip = center + new Vector2((axRight / accPlanar) * aLenPx, (ayUp / accPlanar) * aLenPx);
                        DrawLine(center, aTip, new Color32(251, 146, 60, 255));
                        DrawFilledCircle(aTip, 2.2f, new Color32(253, 186, 116, 255));
                        LastSpaceMinimapHasOwnBurnVector = true;
                    }
                }
            }

            // Spinal boresight ±6° nose aim cone (turns emerald when locked target sits on bore; suppressed when wrecked or docking)
            var blips = _space?.RadarBlips;
            bool spinalOnBore = false;
            if (!spaceWrecked && !spaceDocking && blips != null)
            {
                for (int i = 0; i < blips.Count; i++)
                {
                    var lb = blips[i];
                    if (!IsBlipLocked(lb) || lb.IsTorpedo || lb.IsRock || lb.IsDerelict || lb.IsFriendly || !lb.IsHostile) continue;
                    if (Math.Abs(lb.OffsetXKm) > 1e-4 || Math.Abs(lb.OffsetYKm) > 1e-4)
                    {
                        float brg = (float)((Math.Atan2(lb.OffsetYKm, lb.OffsetXKm) * (180.0 / Math.PI) + 360.0) % 360.0);
                        float delta = Mathf.Abs(Mathf.DeltaAngle(shipYawDeg, brg));
                        if (delta <= 6f) spinalOnBore = true;
                    }
                    break;
                }
            }
            float coneLen = MapTexSize * 0.46f;
            float leftRad = (90f - (shipYawDeg - 6f)) * Mathf.Deg2Rad;
            float rightRad = (90f - (shipYawDeg + 6f)) * Mathf.Deg2Rad;
            Vector2 coneL = center + new Vector2(Mathf.Cos(leftRad) * coneLen, Mathf.Sin(leftRad) * coneLen);
            Vector2 coneR = center + new Vector2(Mathf.Cos(rightRad) * coneLen, Mathf.Sin(rightRad) * coneLen);
            Color32 coneCol = spinalOnBore ? new Color32(72, 242, 168, 255) : new Color32(48, 126, 164, 255);
            DrawLine(center, coneL, coneCol);
            DrawLine(center, coneR, coneCol);
            DrawLine(coneL, coneR, coneCol);
            LastSpaceMinimapHasSpinalCone = true;
            LastSpaceMinimapSpinalOnBore = spinalOnBore;

            // Own-ship chevron at center
            DrawHeadingArrowUv(new Vector2(0.5f, 0.5f), shipYawDeg, new Color32(82, 255, 178, 255));

            if (blips == null) return;
            static Vector2 ClampRadialRadar(double eastKm, double northKm, double rKm)
            {
                Vector2 v = new Vector2((float)(eastKm / rKm), (float)(northKm / rKm));
                float mag = v.magnitude;
                if (mag > 0.95f)
                    v = v * (0.95f / mag);
                return v;
            }
            for (int i = 0; i < blips.Count; i++)
            {
                var b = blips[i];
                // Review B-194: Clamp radially to the circular radar rim so bearings never distort to 45° corners.
                Vector2 normPt = ClampRadialRadar(b.OffsetYKm, b.OffsetXKm, rangeKm);
                Vector2 uv = new Vector2(0.5f + normPt.x * 0.46f, 0.5f + normPt.y * 0.46f);
                Vector2 px = UvToPx(uv);

                if (b.IsDerelict)
                    LastSpaceMinimapDerelictCount++;
                if (b.IsTorpedo)
                {
                    if (b.IsFriendly) LastSpaceMinimapOutboundTorpedoCount++;
                    else LastSpaceMinimapInboundTorpedoCount++;
                }

                Color32 col = b.IsTorpedo
                    ? (b.IsFriendly ? new Color32(56, 189, 248, 255) : new Color32(255, 96, 36, 255))
                    : (b.IsDerelict
                        ? new Color32(52, 211, 153, 255)
                        : (b.IsRock
                            ? (spaceDryDv ? new Color32(138, 118, 80, 255) : new Color32(236, 194, 78, 255))
                            : (b.IsHostile
                                ? new Color32(255, 82, 76, 255)
                                : (b.IsFriendly ? new Color32(86, 232, 148, 255) : new Color32(102, 198, 248, 255)))));

                bool blipLocked = IsBlipLocked(b);
                Color32 lockAccentCol = b.IsDerelict
                    ? new Color32(52, 211, 153, 255)
                    : (b.IsFriendly
                        ? new Color32(82, 184, 255, 255)
                        : (!b.IsHostile ? new Color32(148, 184, 214, 255) : new Color32(255, 224, 96, 255)));
                if (!spaceWrecked && !spaceDocking && blipLocked)
                {
                    DrawLine(center, px, lockAccentCol);
                    LastSpaceMinimapHasLockLine = true;
                    LastSpaceMinimapLockLineColor = lockAccentCol;
                    int flightMs = _space != null ? _space.BestBallisticFlightMs : 0;
                    if (!spaceWrecked && !spaceDocking && !b.IsTorpedo && !b.IsRock && !b.IsDerelict && !b.IsFriendly && b.IsHostile && flightMs > 0 &&
                        TacSim.Space.TacSimSpaceCombatTactics.ComputeBallisticLeadOffsetKm(
                            b.OffsetXKm, b.OffsetYKm, b.OffsetZKm,
                            b.RelVelXKmS, b.RelVelYKmS, b.RelVelZKmS,
                            flightMs,
                            out double leadXKm, out double leadYKm, out _, out _, out _))
                    {
                        Vector2 leadNorm = ClampRadialRadar(leadYKm, leadXKm, rangeKm);
                        Vector2 leadPx = UvToPx(new Vector2(0.5f + leadNorm.x * 0.46f, 0.5f + leadNorm.y * 0.46f));
                        DrawLine(px, leadPx, new Color32(110, 231, 183, 255));
                        Color32 pipCol = new Color32(250, 204, 21, 255);
                        DrawLine(leadPx + new Vector2(0f, 4f), leadPx + new Vector2(4f, 0f), pipCol);
                        DrawLine(leadPx + new Vector2(4f, 0f), leadPx + new Vector2(0f, -4f), pipCol);
                        DrawLine(leadPx + new Vector2(0f, -4f), leadPx + new Vector2(-4f, 0f), pipCol);
                        DrawLine(leadPx + new Vector2(-4f, 0f), leadPx + new Vector2(0f, 4f), pipCol);
                        LastSpaceMinimapHasLeadPip = true;
                    }
                }
                if (!b.IsTorpedo && !b.IsRock)
                {
                    double vMag = Math.Sqrt(b.RelVelXKmS * b.RelVelXKmS + b.RelVelYKmS * b.RelVelYKmS);
                    if (vMag > 0.005)
                    {
                        float lenPx = Mathf.Clamp((float)(Math.Log10(1.0 + vMag * 20.0) * 11.0), 6f, 16f);
                        Vector2 tip = px + new Vector2((float)(b.RelVelYKmS / vMag) * lenPx, (float)(b.RelVelXKmS / vMag) * lenPx);
                        DrawLine(px, tip, (b.IsHostile && !b.IsDerelict) ? new Color32(255, 165, 165, 255) : new Color32(148, 198, 232, 255));
                        LastSpaceMinimapVelocityVectorCount++;
                    }
                }
                if (b.IsTorpedo && b.HasTargetOffset)
                {
                    Vector2 tgtNorm = ClampRadialRadar(b.TargetOffsetYKm, b.TargetOffsetXKm, rangeKm);
                    Vector2 tgtPx = UvToPx(new Vector2(0.5f + tgtNorm.x * 0.46f, 0.5f + tgtNorm.y * 0.46f));
                    DrawLine(px, tgtPx, b.IsFriendly ? new Color32(56, 189, 248, 255) : new Color32(251, 146, 60, 255));
                    LastSpaceMinimapTorpedoTrajectoryCount++;
                }
                DrawFilledCircle(px, b.IsTorpedo ? 2.5f : 3.5f, col);
                if (!spaceWrecked && !spaceDocking && blipLocked)
                    DrawCircleOutline(px, 6.5f, lockAccentCol);

                if (!b.IsTorpedo && !string.IsNullOrEmpty(b.Id))
                    _orbitalBlipHits.Add((uv, b.Id, b.IsRock));
            }
        }

        private void DrawSurfaceMinimap(float roverYawDeg)
        {
            ClearPixels(new Color32(14, 16, 20, 255));
            if (_headerText != null)
            {
                _headerText.color = _questRecoverRigFirst
                    ? RecoverHeaderColor
                    : (_questOreHoldReady ? ReadyHeaderColor : DefaultHeaderColor);
                string fam = (_surface?.ActiveOreFamily ?? "VOLATILES").ToUpperInvariant();
                string stepPart = string.IsNullOrEmpty(_questStepTag) ? string.Empty : $" {_questStepTag}";
                string qTag = _questRecoverRigFirst
                    ? $" [RECOVER RIG{stepPart}]"
                    : (_questOreHoldReady
                        ? $" [ORE READY{stepPart}]"
                        : (!string.IsNullOrEmpty(_questStepTag) ? $" [{_questStepTag}]" : string.Empty));
                _headerText.text = $"QUARRY — {fam}{qTag}";
            }

            var grid = _surface?.TerrainGrid;
            if (grid == null || grid.Width <= 0 || grid.Height <= 0)
            {
                DrawHeadingArrowUv(new Vector2(0.5f, 0.5f), roverYawDeg, new Color32(110, 255, 180, 255));
                return;
            }

            // Review B-169: Account for windowed `OriginCellX`/`OriginCellY` and `SpanCells`
            // (matching `site_map_512_drive.json` and `site_map_512_site.json`).
            int span = Math.Max(1, grid.SpanCells);
            int originX = grid.OriginCellX;
            int originY = grid.OriginCellY;
            int totalCellsX = Math.Max(1, grid.Width * span);
            int totalCellsY = Math.Max(1, grid.Height * span);
            int maxTotalCells = Math.Max(totalCellsX, totalCellsY);
            int roverCellX = _surface?.AuthoritativeSiteCellX ?? (originX + totalCellsX / 2);
            int roverCellY = _surface?.AuthoritativeSiteCellY ?? (originY + totalCellsY / 2);

            _surfaceSpanCells = Mathf.Clamp(Mathf.RoundToInt(maxTotalCells / _zoom), Math.Min(12, maxTotalCells), maxTotalCells);
            _surfaceOriginX = Mathf.Clamp(roverCellX - _surfaceSpanCells / 2, originX, originX + Math.Max(0, totalCellsX - _surfaceSpanCells));
            _surfaceOriginY = Mathf.Clamp(roverCellY - _surfaceSpanCells / 2, originY, originY + Math.Max(0, totalCellsY - _surfaceSpanCells));

            for (int py = 0; py < MapTexSize; py++)
            {
                float siteY = _surfaceOriginY + ((py + 0.5f) / MapTexSize) * _surfaceSpanCells;
                int gy = Mathf.Clamp(Mathf.FloorToInt((siteY - originY) / span), 0, grid.Height - 1);
                int row = py * MapTexSize;
                for (int px = 0; px < MapTexSize; px++)
                {
                    float siteX = _surfaceOriginX + ((px + 0.5f) / MapTexSize) * _surfaceSpanCells;
                    int gx = Mathf.Clamp(Mathf.FloorToInt((siteX - originX) / span), 0, grid.Width - 1);
                    float h = SampleGridElev(grid, gx, gy);
                    byte shade = (byte)Mathf.Clamp(Mathf.RoundToInt(26 + h * 18f), 18, 125);
                    _pixels[row + px] = new Color32((byte)(shade * 0.78f), (byte)(shade * 0.86f), shade, 255);
                }
            }

            float rU = (roverCellX - _surfaceOriginX) / (float)Math.Max(1, _surfaceSpanCells);
            float rV = (roverCellY - _surfaceOriginY) / (float)Math.Max(1, _surfaceSpanCells);
            DrawHeadingArrowUv(new Vector2(Mathf.Clamp01(rU), Mathf.Clamp01(rV)), roverYawDeg, new Color32(110, 255, 180, 255));
        }

        private static float SampleGridElev(DecodedTerrainGrid grid, int gx, int gy)
        {
            if (grid == null || grid.ElevMeters == null || grid.Width <= 0 || grid.Height <= 0)
                return 0f;
            int idx = gy * grid.Width + gx;
            return (uint)idx < (uint)grid.ElevMeters.Length ? grid.ElevMeters[idx] : 0f;
        }

        private static Color32 ClassifyArenaTerrainColor(TerrainCellClass cellClass, float elevM)
        {
            float relief = Mathf.Clamp(elevM * 0.045f, -0.20f, 0.35f);
            float mul = 1f + relief;
            Color32 baseCol;
            switch (cellClass)
            {
                case TerrainCellClass.WoodsLight:
                    baseCol = new Color32(34, 88, 48, 255);
                    break;
                case TerrainCellClass.WoodsHeavy:
                    baseCol = new Color32(22, 68, 34, 255);
                    break;
                case TerrainCellClass.Water:
                    baseCol = new Color32(22, 62, 108, 255);
                    break;
                case TerrainCellClass.WaterDeep:
                    baseCol = new Color32(14, 42, 82, 255);
                    break;
                case TerrainCellClass.Road:
                case TerrainCellClass.Paved:
                    baseCol = new Color32(84, 78, 66, 255);
                    break;
                case TerrainCellClass.Wall:
                case TerrainCellClass.Door:
                case TerrainCellClass.Platform:
                    baseCol = new Color32(114, 120, 132, 255);
                    break;
                case TerrainCellClass.Rock:
                case TerrainCellClass.Rubble:
                    baseCol = new Color32(78, 72, 62, 255);
                    break;
                case TerrainCellClass.Sand:
                    baseCol = new Color32(96, 86, 62, 255);
                    break;
                case TerrainCellClass.Ice:
                    baseCol = new Color32(86, 118, 134, 255);
                    break;
                case TerrainCellClass.Grass:
                    baseCol = new Color32(34, 58, 44, 255);
                    break;
                default:
                    baseCol = new Color32(30, 42, 56, 255);
                    break;
            }
            return new Color32(
                (byte)Mathf.Clamp(Mathf.RoundToInt(baseCol.r * mul), 8, 210),
                (byte)Mathf.Clamp(Mathf.RoundToInt(baseCol.g * mul), 8, 220),
                (byte)Mathf.Clamp(Mathf.RoundToInt(baseCol.b * mul), 8, 230),
                255);
        }

        private void DrawArenaMinimap()
        {
            ClearPixels(new Color32(10, 14, 22, 255));
            _arenaContactHits.Clear();
            _replayUnitHits.Clear();
            LastArenaMinimapHasSensorRing = false;
            LastArenaMinimapHasWeaponRangeRing = false;
            LastArenaMinimapHasEcmRing = false;
            LastArenaMinimapHasObjective = false;
            LastArenaMinimapHasWaypoint = false;
            LastArenaMinimapHasLockLine = false;
            LastArenaMinimapLockRingColor = default;
            LastArenaMinimapHoldOwner = "NEUTRAL";
            LastReplayMinimapShotLineCount = 0;

            bool isSpectator = _arena != null && _arena.IsSpectatorTheaterActive && _arena.ActiveReplayDoc != null;
            var st = _arena?.State;
            bool arenaPowerNotOnline = _arena != null && _arena.IsPowerNotOnline;
            bool arenaUnarmed = _arena != null && _arena.IsUnarmedHull;
            bool arenaAllWeaponsDry = false;
            if (st?.Weapons != null && st.Weapons.Count > 0)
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
            string holdOwner = _arena?.ActiveHoldZoneVisualOwner ?? "NEUTRAL";
            Color32 holdRingCol = holdOwner == "RED"
                ? new Color32(248, 74, 66, 255)
                : (holdOwner == "BLUE"
                    ? new Color32(66, 168, 255, 255)
                    : new Color32(255, 214, 66, 255));
            if (_headerText != null)
            {
                _headerText.color = DefaultHeaderColor;
                if (isSpectator)
                    _headerText.text = _arena.IsLiveObserverActive
                        ? $"OBSERVER — MATCH #{_arena.ActiveSpectatorMatchId}"
                        : $"REPLAY — MATCH #{_arena.ActiveSpectatorMatchId}";
                else if (st != null)
                {
                    int liveFoes = 0;
                    int unidCount = 0;
                    if (st.Contacts != null)
                    {
                        for (int ci = 0; ci < st.Contacts.Count; ci++)
                        {
                            var ct = st.Contacts[ci];
                            if (ct == null || ct.IsWreck || TacSimGroundCombatTactics.IsFriendlyContact(ct) ||
                                TacSimGroundCombatTactics.IsNeutralContact(ct))
                                continue;
                            string rel = (ct.Relation ?? string.Empty).Trim().ToLowerInvariant();
                            if (rel == "unknown")
                                unidCount++;
                            liveFoes++;
                        }
                    }
                    string foeTag = liveFoes > 0
                        ? $" · {liveFoes} {(liveFoes == 1 ? "FOE" : "FOES")}"
                        : " · CLEAR";
                    string unidTag = unidCount > 0 ? $" · {unidCount} UNID" : string.Empty;
                    ArenaContactState hdrLockCt = null;
                    bool hasHdrLockCt = !string.IsNullOrEmpty(st.LockedDesignator) &&
                        _arena.TryGetLockedContact(out hdrLockCt) && hdrLockCt != null;
                    bool lockedTargetWrecked = hasHdrLockCt && hdrLockCt.IsWreck;
                    bool lockedTargetFriendly = hasHdrLockCt && !hdrLockCt.IsWreck &&
                        TacSimGroundCombatTactics.IsFriendlyContact(hdrLockCt);
                    bool lockedTargetNeutral = hasHdrLockCt && !hdrLockCt.IsWreck && !lockedTargetFriendly &&
                        TacSimGroundCombatTactics.IsNeutralContact(hdrLockCt);
                    string lockTag = !string.IsNullOrEmpty(st.LockedDesignator)
                        ? (lockedTargetWrecked
                            ? $" · LOCK {st.LockedDesignator} [WRECK]"
                            : (lockedTargetFriendly
                                ? $" · LOCK {st.LockedDesignator} [ALLY]"
                                : (lockedTargetNeutral
                                    ? $" · LOCK {st.LockedDesignator} [NEUT]"
                                    : $" · LOCK {st.LockedDesignator}")))
                        : string.Empty;
                    string pwrLow = (st.Power ?? string.Empty).Trim().ToLowerInvariant();
                    string pwrTag = (pwrLow == "off" || pwrLow == "offline")
                        ? " [COLD]"
                        : (pwrLow == "starting" ? " [BOOT]" : string.Empty);
                    string statusTag = st.IsWreck
                        ? " [WRECK]"
                        : $"{pwrTag}{(arenaUnarmed ? " [UNARM]" : string.Empty)}{(arenaAllWeaponsDry ? " [DRY]" : string.Empty)}{(st.Immobile ? " [IMMOB]" : string.Empty)}{(st.ReceiverReachPercent > 0 && st.ReceiverReachPercent < 100 ? $" · JAM {st.ReceiverReachPercent}%" : string.Empty)}{(st.Overheated ? " [HOT]" : string.Empty)}";
                    if (st.IsWreck || st.Overheated || st.Immobile || arenaUnarmed || arenaAllWeaponsDry || !string.IsNullOrEmpty(pwrTag))
                        _headerText.color = RecoverHeaderColor;
                    _headerText.text = $"ARENA — {st.Callsign} ({st.Mode.ToUpperInvariant()}){foeTag}{unidTag}{lockTag}{statusTag}";
                }
                else
                    _headerText.text = "ARENA RADAR";
            }

            var grid = _arena?.TerrainGrid;
            int gw = grid != null && grid.Width > 0 ? grid.Width : 64;
            int gh = grid != null && grid.Height > 0 ? grid.Height : 64;
            int span = grid != null ? Math.Max(1, grid.SpanCells) : 1;
            int originX = grid != null ? grid.OriginCellX : 0;
            int originY = grid != null ? grid.OriginCellY : 0;
            float cellSizeM = grid != null && grid.CellSizeM > 0.1f ? grid.CellSizeM : 10f;
            float siteCellM = cellSizeM / span;
            float totalCellsX = gw * span;
            float totalCellsY = gh * span;

            float ownCellX = originX + totalCellsX * 0.5f;
            float ownCellY = originY + totalCellsY * 0.5f;
            if (!isSpectator && st != null && siteCellM > 0.01f)
            {
                ownCellX = st.Xm / siteCellM;
                ownCellY = st.Zm / siteCellM;
            }
            else if (isSpectator && _arena.LatestReplayFrame != null &&
                     _arena.ReplayFocusUnitIndex >= 0 &&
                     _arena.ReplayFocusUnitIndex < _arena.LatestReplayFrame.Units.Length &&
                     _arena.LatestReplayFrame.Units[_arena.ReplayFocusUnitIndex].HasValue)
            {
                var fp = _arena.LatestReplayFrame.Units[_arena.ReplayFocusUnitIndex].Value;
                ownCellX = fp.CellX;
                ownCellY = fp.CellY;
            }

            float zoomClamped = Mathf.Clamp(_zoom, 1.0f, 2.5f);
            float winCellsX = totalCellsX / zoomClamped;
            float winCellsY = totalCellsY / zoomClamped;
            float minCellX = originX;
            float minCellY = originY;
            if (zoomClamped > 1.01f)
            {
                minCellX = Mathf.Clamp(ownCellX - winCellsX * 0.5f, originX, originX + Math.Max(0f, totalCellsX - winCellsX));
                minCellY = Mathf.Clamp(ownCellY - winCellsY * 0.5f, originY, originY + Math.Max(0f, totalCellsY - winCellsY));
            }
            _arenaMinCellX = minCellX;
            _arenaMinCellY = minCellY;
            _arenaSpanCellsX = Mathf.Max(1f, winCellsX);
            _arenaSpanCellsY = Mathf.Max(1f, winCellsY);

            Vector2 CellToUv(float cx, float cy) => new Vector2(
                (cx - _arenaMinCellX) / _arenaSpanCellsX,
                (cy - _arenaMinCellY) / _arenaSpanCellsY);

            if (grid != null && grid.Width > 0 && grid.Height > 0)
            {
                for (int py = 0; py < MapTexSize; py += 2)
                {
                    float cellY = _arenaMinCellY + ((py + 0.5f) / MapTexSize) * _arenaSpanCellsY;
                    int gy = Mathf.Clamp(Mathf.FloorToInt((cellY - originY) / span), 0, gh - 1);
                    for (int px = 0; px < MapTexSize; px += 2)
                    {
                        float cellX = _arenaMinCellX + ((px + 0.5f) / MapTexSize) * _arenaSpanCellsX;
                        int gx = Mathf.Clamp(Mathf.FloorToInt((cellX - originX) / span), 0, gw - 1);
                        int idx = gy * gw + gx;
                        TerrainCellClass cls = (grid.Classes != null && (uint)idx < (uint)grid.Classes.Length)
                            ? grid.Classes[idx]
                            : TerrainCellClass.Ground;
                        float elev = SampleGridElev(grid, gx, gy);
                        Color32 c = ClassifyArenaTerrainColor(cls, elev);
                        Plot(px, py, c); Plot(px + 1, py, c); Plot(px, py + 1, c); Plot(px + 1, py + 1, c);
                    }
                }

                // Draw surveyed KeySpots
                if (grid.KeySpots != null)
                {
                    for (int i = 0; i < grid.KeySpots.Count; i++)
                    {
                        var sp = grid.KeySpots[i];
                        Vector2 spUv = CellToUv(sp.CellX + 0.5f, sp.CellY + 0.5f);
                        if (spUv.x < 0f || spUv.x > 1f || spUv.y < 0f || spUv.y > 1f) continue;
                        bool isHold = string.Equals(sp.Letter, grid.HoldSpotLetter, StringComparison.OrdinalIgnoreCase);
                        Color32 spCol = isHold ? holdRingCol : new Color32(92, 224, 248, 255);
                        Vector2 spPx = UvToPx(spUv);
                        DrawFilledCircle(spPx, 2.5f, spCol);
                        if (isHold && (isSpectator || st == null || !st.HasDynamicObjective))
                        {
                            float holdRadPx = Mathf.Clamp((grid.HoldRadiusCells * span / _arenaSpanCellsX) * MapTexSize, 6f, MapTexSize * 0.4f);
                            DrawCircleOutline(spPx, holdRadPx, holdRingCol);
                            LastArenaMinimapHasObjective = true;
                            LastArenaMinimapHoldOwner = holdOwner;
                        }
                    }
                }
            }

            if (isSpectator)
            {
                var doc = _arena.ActiveReplayDoc;
                var frame = _arena.LatestReplayFrame;
                if (doc != null && frame != null)
                {
                    int n = Mathf.Min(doc.Roster.Count, frame.Units.Length);
                    // Draw live firefight shot tracers within [curMs - 1500ms .. curMs] underneath unit arrows
                    if (_arena.IsReplayModeActive && doc.Shots != null && doc.Shots.Count > 0)
                    {
                        float curMs = _arena.ReplayCursorMs;
                        float winStart = curMs - 1500f;
                        for (int sIdx = 0; sIdx < doc.Shots.Count; sIdx++)
                        {
                            var shot = doc.Shots[sIdx];
                            if (shot.TimeMs > curMs || shot.TimeMs < winStart) continue;
                            if (shot.ShooterIndex < 0 || shot.ShooterIndex >= n || shot.TargetIndex < 0 || shot.TargetIndex >= n) continue;
                            var shPose = frame.Units[shot.ShooterIndex];
                            var tgPose = frame.Units[shot.TargetIndex];
                            if (!shPose.HasValue || !tgPose.HasValue) continue;
                            Vector2 shUv = CellToUv(shPose.Value.CellX + 0.5f, shPose.Value.CellY + 0.5f);
                            Vector2 tgUv = CellToUv(tgPose.Value.CellX + 0.5f, tgPose.Value.CellY + 0.5f);
                            Color32 shotCol = string.Equals(shot.Outcome, "hit", StringComparison.OrdinalIgnoreCase)
                                ? new Color32(255, 216, 72, 255)
                                : (string.Equals(shot.Outcome, "flying", StringComparison.OrdinalIgnoreCase)
                                    ? new Color32(104, 224, 255, 255)
                                    : new Color32(152, 172, 190, 255));
                            DrawLine(UvToPx(new Vector2(Mathf.Clamp01(shUv.x), Mathf.Clamp01(shUv.y))),
                                     UvToPx(new Vector2(Mathf.Clamp01(tgUv.x), Mathf.Clamp01(tgUv.y))),
                                     shotCol);
                            LastReplayMinimapShotLineCount++;
                        }
                    }

                    for (int i = 0; i < n; i++)
                    {
                        var pose = frame.Units[i];
                        if (!pose.HasValue) continue;
                        Vector2 uv = CellToUv(pose.Value.CellX + 0.5f, pose.Value.CellY + 0.5f);
                        if (uv.x < 0f || uv.x > 1f || uv.y < 0f || uv.y > 1f) continue;
                        bool wrecked = i < frame.IsWrecked.Length && frame.IsWrecked[i];
                        Color32 col = wrecked
                            ? new Color32(115, 115, 122, 255)
                            : (doc.Roster[i].IsBlue ? new Color32(82, 184, 255, 255) : new Color32(255, 84, 78, 255));
                        Vector2 p = UvToPx(uv);
                        if (wrecked)
                            DrawFilledCircle(p, 3.0f, col);
                        else
                            DrawHeadingArrowUv(uv, pose.Value.HeadingDeg, col);

                        if (i == _arena.ReplayFocusUnitIndex)
                            DrawCircleOutline(p, 7.5f, new Color32(255, 224, 86, 255));

                        _replayUnitHits.Add((uv, i));
                    }
                }
                return;
            }

            if (st != null)
            {
                Vector2 ownUv = new Vector2(Mathf.Clamp01(CellToUv(ownCellX, ownCellY).x), Mathf.Clamp01(CellToUv(ownCellX, ownCellY).y));
                Vector2 ownPx = UvToPx(ownUv);

                // Dynamic Hold Objective perimeter (faction-tinted)
                if (st.HasDynamicObjective)
                {
                    Vector2 objUv = CellToUv(st.ObjectiveCellX + 0.5f, st.ObjectiveCellY + 0.5f);
                    if (objUv.x >= -0.1f && objUv.x <= 1.1f && objUv.y >= -0.1f && objUv.y <= 1.1f)
                    {
                        Vector2 objPx = UvToPx(objUv);
                        float radPx = Mathf.Clamp((st.ObjectiveRadiusCells * span / _arenaSpanCellsX) * MapTexSize, 7f, MapTexSize * 0.42f);
                        DrawCircleOutline(objPx, radPx, holdRingCol);
                        DrawFilledCircle(objPx, 2.5f, holdRingCol);
                        LastArenaMinimapHasObjective = true;
                        LastArenaMinimapHoldOwner = holdOwner;
                    }
                }

                // Active Autopilot Drive Waypoint + Route Line
                if (st.HasDriveWaypoint && !st.IsWreck && !st.Immobile && !arenaPowerNotOnline)
                {
                    Vector2 wpUv = CellToUv(st.DriveWaypointCellX + 0.5f, st.DriveWaypointCellY + 0.5f);
                    Vector2 wpPx = UvToPx(new Vector2(Mathf.Clamp01(wpUv.x), Mathf.Clamp01(wpUv.y)));
                    DrawLine(ownPx, wpPx, new Color32(72, 230, 255, 255));
                    DrawCircleOutline(wpPx, 4.5f, new Color32(96, 245, 255, 255));
                    LastArenaMinimapHasWaypoint = true;
                }

                // Own SightMeters Sensor Ring colored by Scope
                float sightPx = 22f;
                if (!st.IsWreck && st.SightMeters > 5f && siteCellM > 0.01f)
                {
                    float sightCells = st.SightMeters / siteCellM;
                    sightPx = Mathf.Clamp((sightCells / _arenaSpanCellsX) * MapTexSize, 8f, MapTexSize * 0.48f);
                    Color32 ringCol = string.Equals(st.Scope, "hostile", StringComparison.OrdinalIgnoreCase)
                        ? new Color32(220, 86, 72, 255)
                        : (string.Equals(st.Scope, "unidentified", StringComparison.OrdinalIgnoreCase)
                            ? new Color32(228, 184, 64, 255)
                            : new Color32(58, 174, 206, 255));
                    DrawCircleOutline(ownPx, sightPx, ringCol);
                    LastArenaMinimapHasSensorRing = true;
                }

                // Primary Weapon Max-Range Envelope Ring (subtle emerald-gold outline; suppressed when wrecked, reactor offline, or all weapons dry)
                if (!st.IsWreck && !arenaPowerNotOnline && !arenaUnarmed && !arenaAllWeaponsDry && siteCellM > 0.01f && _arena.TryGetPrimaryWeaponGunnery(out var primaryWpn) && primaryWpn.MaxRangeM > 15f)
                {
                    float wpnCells = primaryWpn.MaxRangeM / siteCellM;
                    float wpnPx = Mathf.Clamp((wpnCells / _arenaSpanCellsX) * MapTexSize, 10f, MapTexSize * 0.49f);
                    DrawCircleOutline(ownPx, wpnPx, new Color32(118, 212, 134, 255));
                    LastArenaMinimapHasWeaponRangeRing = true;
                }

                // Active ECM Jammer Bubble Ring (violet-magenta outline; suppressed when wrecked or reactor offline)
                if (!st.IsWreck && !arenaPowerNotOnline && st.IsEcmJammingActive && siteCellM > 0.01f)
                {
                    float ecmCells = Mathf.Max(20f, st.EcmRadiusMeters) / siteCellM;
                    float ecmPx = Mathf.Clamp((ecmCells / _arenaSpanCellsX) * MapTexSize, 7f, MapTexSize * 0.46f);
                    DrawCircleOutline(ownPx, ecmPx, new Color32(204, 118, 255, 255));
                    LastArenaMinimapHasEcmRing = true;
                }

                // Subtle Forward Sight Cone Wedge (±28° from own hull heading)
                float shownHeading = _arena != null ? _arena.PredictedHeadingDeg : st.HeadingDeg;
                if (!st.IsWreck)
                {
                    float coneLen = Mathf.Clamp(sightPx * 0.72f, 12f, 34f);
                    float leftRad = (shownHeading - 28f) * Mathf.Deg2Rad;
                    float rightRad = (shownHeading + 28f) * Mathf.Deg2Rad;
                    Color32 coneCol = new Color32(72, 196, 174, 255);
                    DrawLine(ownPx, ownPx + new Vector2(Mathf.Sin(leftRad) * coneLen, Mathf.Cos(leftRad) * coneLen), coneCol);
                    DrawLine(ownPx, ownPx + new Vector2(Mathf.Sin(rightRad) * coneLen, Mathf.Cos(rightRad) * coneLen), coneCol);
                }

                // Contacts + click-to-lock hit table + Locked Target Fire-Control Sightline Vector
                for (int i = 0; i < st.Contacts.Count; i++)
                {
                    var ct = st.Contacts[i];
                    Vector2 uv = CellToUv(ct.CellX + 0.5f, ct.CellY + 0.5f);
                    if (uv.x < 0f || uv.x > 1f || uv.y < 0f || uv.y > 1f) continue;
                    string cRel = (ct.Relation ?? string.Empty).Trim().ToLowerInvariant();
                    bool isFriendly = TacSimGroundCombatTactics.IsFriendlyContact(ct);
                    bool isNeutral = !isFriendly && TacSimGroundCombatTactics.IsNeutralContact(ct);
                    bool isNonHostile = isFriendly || isNeutral;
                    bool isUnknown = !isNonHostile && cRel == "unknown";
                    Color32 col = ct.IsWreck
                        ? new Color32(110, 110, 115, 255)
                        : (isFriendly
                            ? new Color32(82, 184, 255, 255)
                            : (isNeutral
                                ? new Color32(168, 206, 228, 255)
                                : (isUnknown ? new Color32(236, 194, 68, 255) : new Color32(255, 84, 78, 255))));
                    Vector2 p = UvToPx(uv);
                    if (!st.IsWreck && !arenaPowerNotOnline && !arenaUnarmed && !arenaAllWeaponsDry && !ct.IsWreck && !isNonHostile &&
                        !string.IsNullOrEmpty(st.LockedDesignator) &&
                        string.Equals(ct.Designator, st.LockedDesignator, StringComparison.OrdinalIgnoreCase))
                    {
                        DrawLine(ownPx, p, new Color32(255, 110, 68, 255));
                        LastArenaMinimapHasLockLine = true;
                    }
                    DrawFilledCircle(p, 3.5f, col);
                    if (!st.IsWreck && string.Equals(ct.Designator, st.LockedDesignator, StringComparison.OrdinalIgnoreCase))
                    {
                        Color32 ringCol = ct.IsWreck
                            ? new Color32(156, 162, 174, 255)
                            : (isFriendly
                                ? new Color32(82, 184, 255, 255)
                                : (isNeutral ? new Color32(168, 206, 228, 255) : new Color32(255, 224, 96, 255)));
                        DrawCircleOutline(p, 6.5f, ringCol);
                        LastArenaMinimapLockRingColor = ringCol;
                    }
                    if (!string.IsNullOrEmpty(ct.Designator))
                        _arenaContactHits.Add((uv, ct.Designator, !st.IsWreck && !isNonHostile && !ct.IsWreck));
                }

                DrawHeadingArrowUv(ownUv, shownHeading, new Color32(110, 255, 180, 255));
            }
        }

        private void OnDestroy()
        {
            if (_mapTex != null)
            {
                if (Application.isPlaying) Destroy(_mapTex);
                else DestroyImmediate(_mapTex);
                _mapTex = null;
            }
        }

        private void ClearPixels(Color32 c)
        {
            for (int i = 0; i < _pixels.Length; i++)
                _pixels[i] = c;
        }

        private static Vector2 UvToPx(Vector2 uv) => new Vector2(uv.x * (MapTexSize - 1), uv.y * (MapTexSize - 1));

        private void Plot(int x, int y, Color32 c)
        {
            if ((uint)x >= MapTexSize || (uint)y >= MapTexSize) return;
            _pixels[y * MapTexSize + x] = c;
        }

        private void FillRectUv(Vector2 u0, Vector2 u1, Color32 c)
        {
            int x0 = Mathf.Clamp(Mathf.RoundToInt(Mathf.Min(u0.x, u1.x) * (MapTexSize - 1)), 0, MapTexSize - 1);
            int x1 = Mathf.Clamp(Mathf.RoundToInt(Mathf.Max(u0.x, u1.x) * (MapTexSize - 1)), 0, MapTexSize - 1);
            int y0 = Mathf.Clamp(Mathf.RoundToInt(Mathf.Min(u0.y, u1.y) * (MapTexSize - 1)), 0, MapTexSize - 1);
            int y1 = Mathf.Clamp(Mathf.RoundToInt(Mathf.Max(u0.y, u1.y) * (MapTexSize - 1)), 0, MapTexSize - 1);
            for (int y = y0; y <= y1; y++)
            {
                int row = y * MapTexSize;
                for (int x = x0; x <= x1; x++)
                    _pixels[row + x] = c;
            }
        }

        private void DrawRectOutlineUv(Vector2 u0, Vector2 u1, Color32 c)
        {
            Vector2 p00 = UvToPx(new Vector2(u0.x, u0.y));
            Vector2 p10 = UvToPx(new Vector2(u1.x, u0.y));
            Vector2 p11 = UvToPx(new Vector2(u1.x, u1.y));
            Vector2 p01 = UvToPx(new Vector2(u0.x, u1.y));
            DrawLine(p00, p10, c);
            DrawLine(p10, p11, c);
            DrawLine(p11, p01, c);
            DrawLine(p01, p00, c);
        }

        private void DrawHeadingArrowUv(Vector2 uv, float yawDeg, Color32 col)
        {
            Vector2 p = UvToPx(uv);
            float rad = (90f - yawDeg) * Mathf.Deg2Rad;
            Vector2 dir = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
            Vector2 perp = new Vector2(-dir.y, dir.x);
            Vector2 tip = p + dir * 7.5f;
            Vector2 left = p - dir * 4.0f + perp * 4.2f;
            Vector2 right = p - dir * 4.0f - perp * 4.2f;
            DrawLine(tip, left, col);
            DrawLine(tip, right, col);
            DrawLine(left, right, col);
            DrawFilledCircle(p, 2.2f, col);
        }

        private void DrawFilledCircle(Vector2 center, float radius, Color32 col)
        {
            int cx = Mathf.RoundToInt(center.x);
            int cy = Mathf.RoundToInt(center.y);
            int r = Mathf.CeilToInt(radius);
            float rSq = radius * radius;
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                    if (dx * dx + dy * dy <= rSq)
                        Plot(cx + dx, cy + dy, col);
        }

        private void DrawCircleOutline(Vector2 center, float radius, Color32 col)
        {
            int segs = Mathf.Clamp(Mathf.RoundToInt(radius * 3f), 20, 96);
            Vector2 prev = Vector2.zero;
            for (int i = 0; i <= segs; i++)
            {
                float a = (Mathf.PI * 2f * i) / segs;
                Vector2 p = new Vector2(center.x + Mathf.Cos(a) * radius, center.y + Mathf.Sin(a) * radius);
                if (i > 0) DrawLine(prev, p, col);
                prev = p;
            }
        }

        private void DrawLine(Vector2 a, Vector2 b, Color32 col)
        {
            int x0 = Mathf.RoundToInt(a.x);
            int y0 = Mathf.RoundToInt(a.y);
            int x1 = Mathf.RoundToInt(b.x);
            int y1 = Mathf.RoundToInt(b.y);
            int dx = Mathf.Abs(x1 - x0);
            int dy = Mathf.Abs(y1 - y0);
            int sx = x0 < x1 ? 1 : -1;
            int sy = y0 < y1 ? 1 : -1;
            int err = dx - dy;
            int guard = MapTexSize * 3;
            while (guard-- > 0)
            {
                Plot(x0, y0, col);
                if (x0 == x1 && y0 == y1) break;
                int e2 = err * 2;
                if (e2 > -dy) { err -= dy; x0 += sx; }
                if (e2 < dx) { err += dx; y0 += sy; }
            }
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

        private Button CreateSmallButton(Transform parent, string label, Color bg, Action onClick, out Text labelOut)
        {
            var go = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            var btn = go.GetComponent<Button>();
            TacSimUiTheme.ApplyButtonChrome(img, btn, bg, tintViaColorBlock: true);
            btn.onClick.AddListener(() => onClick?.Invoke());
            labelOut = CreateText(go.transform, label, 10, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            SetRect(labelOut.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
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
