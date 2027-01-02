using System;
using System.Collections.Generic;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace TacSim.Arena
{
    /// <summary>A replay, and the view of staff on a match that runs.</summary>
    public sealed partial class OocArenaController
    {
        public ArenaReplayDocument ActiveReplayDoc { get; private set; }
        public ArenaObserverPicture ActiveObserverPicture { get; private set; }
        public ArenaReplaySampledFrame LatestReplayFrame { get; private set; }
        public ulong ActiveSpectatorMatchId { get; private set; }
        public float ReplayCursorMs { get; private set; }
        public bool ReplayPlaying { get; set; }
        public float ReplayPlaybackSpeed { get; set; } = 1f;
        public int ReplayFocusUnitIndex { get; private set; }
        public int ActiveReplayRigCount => _replayRigs.Count;

        public Transform SpectatorFocusTransform
        {
            get
            {
                if (_replayRigs.Count > 0)
                {
                    if (_replayRigs.TryGetValue(ReplayFocusUnitIndex, out var focused) && focused?.Root != null && focused.Root.activeSelf)
                        return focused.Root.transform;
                    foreach (var kv in _replayRigs)
                    {
                        if (kv.Value?.Root != null && kv.Value.Root.activeSelf)
                            return kv.Value.Root.transform;
                    }
                }
                return _spectatorCenterAnchor;
            }
        }

        public Transform SpectatorFocusCupolaAnchor
        {
            get
            {
                if (_replayRigs.TryGetValue(ReplayFocusUnitIndex, out var focused) && focused?.CupolaCameraAnchor != null)
                    return focused.CupolaCameraAnchor;
                return null;
            }
        }
        private Transform _spectatorCenterAnchor;
        private readonly Dictionary<int, SpawnedGroundVehicleRig> _replayRigs = new Dictionary<int, SpawnedGroundVehicleRig>();
        private readonly List<ArenaReplayShot> _scratchWindowShots = new List<ArenaReplayShot>(16);
        private int _pendingOpenKeyframeIndex = -1;

        public void HandleReplayPanelFrame(JsonNode data)
        {
            if (data == null || !data.IsObject) return;
            // A pilot actively seated in a live arena pod stays in their cockpit.
            if (IsArenaActive) return;

            if (TacSimArenaReplayModel.IsReplayUnavailable(data))
            {
                if (IsReplayModeActive)
                    CloseReplayOrObserver();
                return;
            }

            if (TacSimArenaReplayModel.TryDecodeReplayGridTrigger(data, out ulong trigMatch, out int kfIndex))
            {
                bool sameMatch = IsReplayModeActive && ActiveSpectatorMatchId == trigMatch;
                IsLiveObserverActive = false;
                ActiveObserverPicture = null;
                IsReplayModeActive = true;
                ActiveSpectatorMatchId = trigMatch;
                _pendingOpenKeyframeIndex = kfIndex;
                if (TerrainGrid == null)
                    BuildArenaTerrain(Catalog, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));
                if (!sameMatch)
                {
                    ActiveReplayDoc = null;
                    LatestReplayFrame = null;
                    ReplayCursorMs = 0f;
                    ReplayFocusUnitIndex = 0;
                    ReplayPlaying = false;
                    ClearReplayRigs();
                }
                OnRequestReplayDocumentSubscribe?.Invoke();
                if (trigMatch != 0 && trigMatch != CachedMapMatchId)
                    OnRequestArenaMapSubscribe?.Invoke();
                OnReplayStateChanged?.Invoke();
                return;
            }

            if (TacSimArenaReplayModel.TryDecodeReplayDocument(data, out var doc))
            {
                IsLiveObserverActive = false;
                ActiveObserverPicture = null;
                IsReplayModeActive = true;
                ActiveSpectatorMatchId = doc.MatchId;
                if (doc.Mode == "hold")
                {
                    var arena = TacSimTerrainDecoder.LoadStaticArena(doc.ArenaName.Substring(doc.ArenaName.LastIndexOf('.') + 1));
                    doc.HoldSpot = arena.HoldSpot;
                    doc.HoldRadiusCells = arena.HoldRadiusCells;
                }
                ActiveReplayDoc = doc;
                if (TerrainGrid == null)
                    BuildArenaTerrain(Catalog, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));
                if (doc.MatchId != 0 && doc.MatchId != CachedMapMatchId)
                    OnRequestArenaMapSubscribe?.Invoke();

                if (_pendingOpenKeyframeIndex >= 0 && doc.Keyframes.Count > 0)
                {
                    int clampedKf = Mathf.Clamp(_pendingOpenKeyframeIndex, 0, doc.Keyframes.Count - 1);
                    ReplayCursorMs = doc.Keyframes[clampedKf].TimeMs;
                }
                else
                {
                    ReplayCursorMs = Mathf.Clamp(ReplayCursorMs, 0f, doc.EndMs);
                }
                _pendingOpenKeyframeIndex = -1;
                if (ReplayFocusUnitIndex >= doc.Roster.Count)
                    ReplayFocusUnitIndex = 0;

                ReplayPlaying = doc.EndMs > 0 && ReplayCursorMs < doc.EndMs;
                ClearReplayRigs();
                SyncReplay3DRigs(immediate: true);
                OnReplayStateChanged?.Invoke();
            }
        }

        public void HandleObserverPanelFrame(JsonNode data)
        {
            if (data == null || !data.IsObject) return;
            if (IsArenaActive) return;

            if (TacSimArenaReplayModel.IsObserverCleared(data))
            {
                if (IsLiveObserverActive)
                    CloseReplayOrObserver();
                return;
            }

            if (!TacSimArenaReplayModel.TryDecodeObserverPicture(data, out var pic))
                return;

            bool matchChanged = !IsLiveObserverActive || ActiveSpectatorMatchId != pic.MatchId;
            IsReplayModeActive = false;
            IsLiveObserverActive = true;
            ReplayPlaying = false;
            ActiveSpectatorMatchId = pic.MatchId;
            ActiveObserverPicture = pic;
            ActiveReplayDoc = TacSimArenaReplayModel.FromObserverPicture(pic);
            ReplayCursorMs = pic.NowMs;
            if (ReplayFocusUnitIndex >= pic.Units.Count)
                ReplayFocusUnitIndex = 0;

            if (TerrainGrid == null)
                BuildArenaTerrain(Catalog, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));
            if (matchChanged)
            {
                ClearReplayRigs();
                if (pic.MatchId != 0 && pic.MatchId != CachedMapMatchId)
                    OnRequestArenaMapSubscribe?.Invoke();
            }

            SyncReplay3DRigs(immediate: matchChanged);
            OnReplayStateChanged?.Invoke();
        }

        public void SeekReplayMs(float targetMs)
        {
            if (!IsReplayModeActive || ActiveReplayDoc == null) return;
            ClearActiveTracers();
            DeactivatePooledImpactsAndPopups();
            ReplayCursorMs = Mathf.Clamp(targetMs, 0f, ActiveReplayDoc.EndMs);
            SyncReplay3DRigs(immediate: true);
            OnReplayStateChanged?.Invoke();
        }

        public void ToggleReplayPlaying()
        {
            if (!IsReplayModeActive || ActiveReplayDoc == null) return;
            if (ActiveReplayDoc.EndMs <= 0)
            {
                if (ReplayPlaying)
                {
                    ReplayPlaying = false;
                    OnReplayStateChanged?.Invoke();
                }
                return;
            }
            if (!ReplayPlaying && ReplayCursorMs >= ActiveReplayDoc.EndMs - 5f && ActiveReplayDoc.EndMs > 0)
                ReplayCursorMs = 0f;
            ReplayPlaying = !ReplayPlaying;
            OnReplayStateChanged?.Invoke();
        }

        public void SetReplaySpeed(float speed)
        {
            ReplayPlaybackSpeed = Mathf.Clamp(speed, 0.25f, 8f);
            OnReplayStateChanged?.Invoke();
        }

        private static readonly float[] ReplaySpeedSteps = { 0.5f, 1f, 2f, 4f };

        public void StepReplaySpeed(int delta)
        {
            if (!IsReplayModeActive || ActiveReplayDoc == null || ActiveReplayDoc.EndMs <= 0) return;
            int idx = 1;
            float bestDiff = float.MaxValue;
            for (int i = 0; i < ReplaySpeedSteps.Length; i++)
            {
                float d = Mathf.Abs(ReplayPlaybackSpeed - ReplaySpeedSteps[i]);
                if (d < bestDiff)
                {
                    bestDiff = d;
                    idx = i;
                }
            }
            int next = Mathf.Clamp(idx + (delta < 0 ? -1 : 1), 0, ReplaySpeedSteps.Length - 1);
            SetReplaySpeed(ReplaySpeedSteps[next]);
        }

        public void StepReplayKeyframe(int delta)
        {
            if (!IsReplayModeActive || ActiveReplayDoc == null || ActiveReplayDoc.Keyframes.Count == 0) return;
            ReplayPlaying = false;
            float cur = ReplayCursorMs;
            long target = (long)cur;
            if (delta < 0)
            {
                for (int i = ActiveReplayDoc.Keyframes.Count - 1; i >= 0; i--)
                {
                    if (ActiveReplayDoc.Keyframes[i].TimeMs < cur - 1f)
                    {
                        target = ActiveReplayDoc.Keyframes[i].TimeMs;
                        break;
                    }
                }
            }
            else
            {
                for (int i = 0; i < ActiveReplayDoc.Keyframes.Count; i++)
                {
                    if (ActiveReplayDoc.Keyframes[i].TimeMs > cur + 1f)
                    {
                        target = ActiveReplayDoc.Keyframes[i].TimeMs;
                        break;
                    }
                }
            }
            SeekReplayMs(target);
        }

        public void SelectReplayFocusUnit(int rosterIndex)
        {
            int n = ActiveReplayDoc != null ? ActiveReplayDoc.Roster.Count : 0;
            if (n <= 0) return;
            ReplayFocusUnitIndex = ((rosterIndex % n) + n) % n;
            OnReplayStateChanged?.Invoke();
        }

        public void CycleReplayFocusUnit(int delta = 1)
        {
            SelectReplayFocusUnit(ReplayFocusUnitIndex + delta);
        }

        public void RestartReplayFromStart()
        {
            if (!IsReplayModeActive || ActiveReplayDoc == null) return;
            ClearActiveTracers();
            DeactivatePooledImpactsAndPopups();
            ReplayCursorMs = 0f;
            ReplayPlaying = ActiveReplayDoc.EndMs > 0;
            SyncReplay3DRigs(immediate: true);
            OnReplayStateChanged?.Invoke();
        }

        public bool TryGetReplayRigWorldPosition(int rosterIndex, out Vector3 worldPos)
        {
            worldPos = Vector3.zero;
            if (_replayRigs.TryGetValue(rosterIndex, out var rig) && rig?.Root != null && rig.Root.activeSelf)
            {
                worldPos = rig.Root.transform.position + Vector3.up * 2.2f;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Jumps the replay cursor to the next (`delta &gt; 0`) or previous (`delta &lt; 0`) combat highlight
        /// (any wreck or hit shot in `ActiveReplayDoc`) and pauses on that timestamp.
        /// </summary>
        public bool StepReplayToEvent(int delta)
        {
            if (!IsReplayModeActive || ActiveReplayDoc == null) return false;
            long? target = TacSimArenaReplayModel.FindAdjacentCombatHighlightMs(ActiveReplayDoc, ReplayCursorMs, delta);
            if (!target.HasValue) return false;
            ReplayPlaying = false;
            SeekReplayMs(target.Value);
            return true;
        }

        /// <summary>
        /// Jumps the replay cursor directly to the next (`delta &gt;= 0`) or previous (`delta &lt; 0`)
        /// unit wreck/kill timestamp in `ActiveReplayDoc` and pauses playback.
        /// </summary>
        public bool StepReplayToWreck(int delta)
        {
            if (!IsReplayModeActive || ActiveReplayDoc == null) return false;
            long? target = TacSimArenaReplayModel.FindAdjacentWreckMs(ActiveReplayDoc, ReplayCursorMs, delta);
            if (!target.HasValue) return false;
            ReplayPlaying = false;
            SeekReplayMs(target.Value);
            return true;
        }

        public void CloseReplayOrObserver()
        {
            if (!IsReplayModeActive && !IsLiveObserverActive) return;
            IsReplayModeActive = false;
            IsLiveObserverActive = false;
            ReplayPlaying = false;
            ActiveReplayDoc = null;
            ActiveObserverPicture = null;
            LatestReplayFrame = null;
            LastShipSimDebrief = null;
            ActiveSpectatorMatchId = 0;
            ReplayCursorMs = 0f;
            _pendingOpenKeyframeIndex = -1;
            ClearReplayRigs();
            ClearActiveTracers();
            DeactivatePooledImpactsAndPopups();
            if (_lockedTargetGroundRing != null)
                _lockedTargetGroundRing.enabled = false;
            OnReplayStateChanged?.Invoke();
            OnReplayClosed?.Invoke();
        }

        private void ClearReplayRigs()
        {
            foreach (var kv in _replayRigs)
            {
                if (kv.Value?.Root != null)
                {
                    if (Application.isPlaying) Destroy(kv.Value.Root);
                    else DestroyImmediate(kv.Value.Root);
                }
            }
            _replayRigs.Clear();
        }

        private Vector3 ReplayCellToWorldPos(float cellX, float cellY)
        {
            if (TerrainGrid == null) return ArenaStageOrigin;
            float siteCellM = TerrainGrid.CellSizeM / Math.Max(1, TerrainGrid.SpanCells);
            float lx = (cellX - TerrainGrid.OriginCellX + 0.5f) * siteCellM;
            float lz = (cellY - TerrainGrid.OriginCellY + 0.5f) * siteCellM;
            float maxX = TerrainGrid.Width * TerrainGrid.CellSizeM;
            float maxZ = TerrainGrid.Height * TerrainGrid.CellSizeM;
            lx = Mathf.Clamp(lx, 0f, maxX);
            lz = Mathf.Clamp(lz, 0f, maxZ);
            float ly = TerrainGrid.SampleElevationMeters(lx, lz);
            return ArenaStageOrigin + new Vector3(lx, ly, lz);
        }

        private void SyncReplay3DRigs(bool immediate, float dt = 0.016f)
        {
            if (ActiveReplayDoc == null || _unitsRoot == null || TerrainGrid == null) return;
            LatestReplayFrame = TacSimArenaReplayModel.SampleInterpolatedFrame(ActiveReplayDoc, ReplayCursorMs);

            if (PlayerRig?.Root != null && PlayerRig.Root.activeSelf)
                PlayerRig.Root.SetActive(false);
            var hold = ActiveReplayDoc.HoldSpot;
            PlaceObjectiveBeacon(hold != null, hold?.CellX ?? 0, hold?.CellY ?? 0, ActiveReplayDoc.HoldRadiusCells, hold?.Letter);
            // The live match may have left its last color on the zone. A tape does not say who holds it.
            PaintHoldZone("NEUTRAL");

            int n = ActiveReplayDoc.Roster.Count;
            for (int i = 0; i < n; i++)
            {
                var entry = ActiveReplayDoc.Roster[i];
                ArenaReplayUnitPose? pose = i < LatestReplayFrame.Units.Length ? LatestReplayFrame.Units[i] : null;
                bool wrecked = i < LatestReplayFrame.IsWrecked.Length && LatestReplayFrame.IsWrecked[i];

                if (!pose.HasValue)
                {
                    if (_replayRigs.TryGetValue(i, out var hidden) && hidden?.Root != null && hidden.Root.activeSelf)
                        hidden.Root.SetActive(false);
                    continue;
                }

                Vector3 worldPos = ReplayCellToWorldPos(pose.Value.CellX, pose.Value.CellY);
                Vector3 localPos = worldPos - ArenaStageOrigin;
                bool isBipedGuess = false;
                if (!_replayRigs.TryGetValue(i, out var rig) || rig?.Root == null)
                {
                    string safeCs = MushProtocol.EscapeUnityRichText(entry.Callsign);
                    rig = TacSimVehicleVisualFactory.SpawnArenaCombatUnit(Catalog, _unitsRoot, "line_tank", safeCs, entry.PartyCode, worldPos, pose.Value.HeadingDeg);
                    rig.Root.name = $"ReplayUnit_{i}_{entry.Callsign}";
                    _replayRigs[i] = rig;
                    isBipedGuess = rig.IsBiped;
                    rig.Root.transform.rotation = ComputeArenaChassisRotation(TerrainGrid, localPos, pose.Value.HeadingDeg, isBipedGuess, out _);
                }
                else
                {
                    if (!rig.Root.activeSelf) rig.Root.SetActive(true);
                    isBipedGuess = rig.IsBiped;
                    Vector3 prevPos = rig.Root.transform.position;
                    float blend = immediate ? 1f : (1f - Mathf.Exp(-14f * dt));
                    Quaternion slopeRot = ComputeArenaChassisRotation(TerrainGrid, localPos, pose.Value.HeadingDeg, isBipedGuess, out _);
                    rig.Root.transform.position = Vector3.Lerp(prevPos, worldPos, blend);
                    rig.Root.transform.rotation = Quaternion.Slerp(rig.Root.transform.rotation, slopeRot, blend);
                    float movedKph = !immediate && dt > 0.0001f ? (Vector3.Distance(prevPos, rig.Root.transform.position) / dt) * 3.6f : 0f;
                    rig.UpdateArticulation(dt, wrecked ? 0f : movedKph, null);
                }

                rig.SetWrecked(wrecked);
                if (rig.Billboard?.NameplateText != null)
                {
                    string focusMark = i == ReplayFocusUnitIndex ? "<color=#FFEE44>[CAM]</color> " : string.Empty;
                    string wreckTag = wrecked ? " <color=#FF6666>[WRECK]</color>" : string.Empty;
                    rig.Billboard.NameplateText.text = $"{focusMark}{MushProtocol.EscapeUnityRichText(entry.Callsign)}{wreckTag}";
                }
            }

            if (_lockedTargetGroundRing != null)
            {
                if (_replayRigs.TryGetValue(ReplayFocusUnitIndex, out var focRig) && focRig?.Root != null && focRig.Root.activeSelf)
                {
                    Vector3 fPos = focRig.Root.transform.position;
                    const int Segs = 28;
                    float rad = 5.4f;
                    _lockedTargetGroundRing.positionCount = Segs;
                    for (int s = 0; s < Segs; s++)
                    {
                        float ang = (s / (float)Segs) * Mathf.PI * 2f;
                        float wx = fPos.x + Mathf.Cos(ang) * rad;
                        float wz = fPos.z + Mathf.Sin(ang) * rad;
                        float wy = ArenaStageOrigin.y + TerrainGrid.SampleElevationMeters(wx - ArenaStageOrigin.x, wz - ArenaStageOrigin.z) + 0.55f;
                        _lockedTargetGroundRing.SetPosition(s, new Vector3(wx, wy, wz));
                    }
                    _lockedTargetGroundRing.enabled = true;
                }
                else
                {
                    _lockedTargetGroundRing.enabled = false;
                }
            }
        }

        public bool FocusTopGunReplayUnit()
        {
            if (!IsReplayModeActive || ActiveReplayDoc == null || ActiveReplayDoc.EndMs <= 0)
                return false;
            int topIdx = ActiveReplayDoc.Score.BestUnit;
            if (topIdx < 0 || topIdx >= ActiveReplayDoc.Roster.Count || topIdx == ReplayFocusUnitIndex)
                return false;
            SelectReplayFocusUnit(topIdx);
            return true;
        }

        public bool HandleReplayTheaterHotkey(KeyCode key, bool shiftHeld = false)
        {
            if (KeyboardSuspended || !IsSpectatorTheaterActive) return false;
            bool hasTimeline = IsReplayModeActive && ActiveReplayDoc != null && ActiveReplayDoc.EndMs > 0;
            switch (key)
            {
                case KeyCode.V:
                    OnToggleCameraViewRequested?.Invoke();
                    return true;
                case KeyCode.Q:
                    OnCycleOpticsZoomRequested?.Invoke();
                    return true;
                case KeyCode.Tab:
                {
                    int unitCount = ActiveReplayDoc != null
                        ? ActiveReplayDoc.Roster.Count
                        : (ActiveObserverPicture != null ? ActiveObserverPicture.Units.Count : 0);
                    if (unitCount <= 1) return false;
                    CycleReplayFocusUnit(shiftHeld ? -1 : +1);
                    return true;
                }
                case KeyCode.Space:
                    if (!hasTimeline) return false;
                    ToggleReplayPlaying();
                    return true;
                case KeyCode.LeftArrow:
                    if (!hasTimeline) return false;
                    if (shiftHeld) SeekReplayMs(ReplayCursorMs - 1000f);
                    else StepReplayKeyframe(-1);
                    return true;
                case KeyCode.RightArrow:
                    if (!hasTimeline) return false;
                    if (shiftHeld) SeekReplayMs(ReplayCursorMs + 1000f);
                    else StepReplayKeyframe(+1);
                    return true;
                case KeyCode.Minus:
                case KeyCode.KeypadMinus:
                    if (!hasTimeline) return false;
                    StepReplaySpeed(-1);
                    return true;
                case KeyCode.Equals:
                    if (!hasTimeline) return false;
                    StepReplaySpeed(+1);
                    return true;
                case KeyCode.LeftBracket:
                    if (!hasTimeline) return false;
                    return StepReplayToEvent(-1);
                case KeyCode.RightBracket:
                    if (!hasTimeline) return false;
                    return StepReplayToEvent(+1);
                case KeyCode.W:
                    if (!hasTimeline) return false;
                    return StepReplayToWreck(shiftHeld ? -1 : +1);
                case KeyCode.G:
                    if (!hasTimeline) return false;
                    return FocusTopGunReplayUnit();
                case KeyCode.R:
                    if (!hasTimeline) return false;
                    if (shiftHeld)
                    {
                        ReplayPlaying = false;
                        SeekReplayMs(ActiveReplayDoc.EndMs);
                    }
                    else
                    {
                        RestartReplayFromStart();
                    }
                    return true;
                case KeyCode.Alpha0:
                    if (!hasTimeline) return false;
                    ReplayPlaying = false;
                    SeekReplayMs(0f);
                    return true;
                case KeyCode.Alpha1:
                case KeyCode.Alpha2:
                case KeyCode.Alpha3:
                case KeyCode.Alpha4:
                case KeyCode.Alpha5:
                case KeyCode.Alpha6:
                {
                    int targetIdx = (int)key - (int)KeyCode.Alpha1;
                    if (ActiveReplayDoc != null && targetIdx >= 0 && targetIdx < ActiveReplayDoc.Roster.Count)
                    {
                        SelectReplayFocusUnit(targetIdx);
                        return true;
                    }
                    return false;
                }
                default:
                    return false;
            }
        }

        public void StepReplayPlaybackForTests(float dt)
        {
            UpdateSpectatorPlayback(Mathf.Max(0.0001f, dt));
        }

        private void UpdateSpectatorPlayback(float dt)
        {
            if (TakesKeys)
            {
                bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                if (Input.GetKeyDown(KeyCode.V)) HandleReplayTheaterHotkey(KeyCode.V);
                else if (Input.GetKeyDown(KeyCode.Q)) HandleReplayTheaterHotkey(KeyCode.Q);
                else if (Input.GetKeyDown(KeyCode.Tab)) HandleReplayTheaterHotkey(KeyCode.Tab, shift);
                else if (Input.GetKeyDown(KeyCode.Space)) HandleReplayTheaterHotkey(KeyCode.Space);
                else if (Input.GetKeyDown(KeyCode.LeftArrow)) HandleReplayTheaterHotkey(KeyCode.LeftArrow, shift);
                else if (Input.GetKeyDown(KeyCode.RightArrow)) HandleReplayTheaterHotkey(KeyCode.RightArrow, shift);
                else if (Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus)) HandleReplayTheaterHotkey(KeyCode.Minus);
                else if (Input.GetKeyDown(KeyCode.Equals)) HandleReplayTheaterHotkey(KeyCode.Equals);
                else if (Input.GetKeyDown(KeyCode.LeftBracket)) HandleReplayTheaterHotkey(KeyCode.LeftBracket);
                else if (Input.GetKeyDown(KeyCode.RightBracket)) HandleReplayTheaterHotkey(KeyCode.RightBracket);
                else if (Input.GetKeyDown(KeyCode.W)) HandleReplayTheaterHotkey(KeyCode.W, shift);
                else if (Input.GetKeyDown(KeyCode.G)) HandleReplayTheaterHotkey(KeyCode.G);
                else if (Input.GetKeyDown(KeyCode.R)) HandleReplayTheaterHotkey(KeyCode.R, shift);
                else if (Input.GetKeyDown(KeyCode.Alpha0)) HandleReplayTheaterHotkey(KeyCode.Alpha0);
                else if (Input.GetKeyDown(KeyCode.Alpha1)) HandleReplayTheaterHotkey(KeyCode.Alpha1);
                else if (Input.GetKeyDown(KeyCode.Alpha2)) HandleReplayTheaterHotkey(KeyCode.Alpha2);
                else if (Input.GetKeyDown(KeyCode.Alpha3)) HandleReplayTheaterHotkey(KeyCode.Alpha3);
                else if (Input.GetKeyDown(KeyCode.Alpha4)) HandleReplayTheaterHotkey(KeyCode.Alpha4);
                else if (Input.GetKeyDown(KeyCode.Alpha5)) HandleReplayTheaterHotkey(KeyCode.Alpha5);
                else if (Input.GetKeyDown(KeyCode.Alpha6)) HandleReplayTheaterHotkey(KeyCode.Alpha6);
            }

            if (IsReplayModeActive && ReplayPlaying && ActiveReplayDoc != null)
            {
                float prevMs = ReplayCursorMs;
                ReplayCursorMs += dt * 1000f * ReplayPlaybackSpeed;
                if (ReplayCursorMs >= ActiveReplayDoc.EndMs)
                {
                    ReplayCursorMs = ActiveReplayDoc.EndMs;
                    ReplayPlaying = false;
                    OnReplayStateChanged?.Invoke();
                }

                SyncReplay3DRigs(immediate: false, dt: dt);

                TacSimArenaReplayModel.CollectShotsInWindow(ActiveReplayDoc, prevMs, ReplayCursorMs, _scratchWindowShots);
                for (int i = 0; i < _scratchWindowShots.Count; i++)
                {
                    var shot = _scratchWindowShots[i];
                    if (_replayRigs.TryGetValue(shot.ShooterIndex, out var shRig) &&
                        _replayRigs.TryGetValue(shot.TargetIndex, out var tgRig) &&
                        shRig?.Root != null && tgRig?.Root != null)
                    {
                        Vector3 start = shRig.MuzzlePoint != null ? shRig.MuzzlePoint.position : shRig.Root.transform.position + Vector3.up * 1.8f;
                        Vector3 end = tgRig.Root.transform.position + Vector3.up * 1.6f;
                        bool isHit = string.Equals(shot.Outcome, "hit", StringComparison.OrdinalIgnoreCase);
                        bool isMiss = string.Equals(shot.Outcome, "miss", StringComparison.OrdinalIgnoreCase);
                        Vector3 impactPt = isHit ? end : (end + tgRig.Root.transform.right * 4.5f);
                        SpawnShotTracer(start, impactPt, isLaser: isHit);
                        shRig.PlayWeaponRecoil();
                        if (isHit)
                        {
                            tgRig.TriggerHitFlash(isCrit: false);
                            SpawnImpactBurst(impactPt, ArenaImpactKind.Hit);
                            SpawnWorldCombatPopup(impactPt + Vector3.up * 3.8f, "HIT!", new Color(1.0f, 0.86f, 0.36f), 1.0f);
                        }
                        else if (isMiss)
                        {
                            // Review B-209: Do not spawn Miss impact bursts for unresolved `"flying"` shots.
                            SpawnImpactBurst(impactPt, ArenaImpactKind.Miss);
                        }
                        OnWeaponShotFired?.Invoke(isHit);
                    }
                }

                var destroyed = ActiveReplayDoc.Destroyed;
                for (int i = 0; i < destroyed.Count; i++)
                {
                    var w = destroyed[i];
                    if (w.TimeMs > prevMs && w.TimeMs <= ReplayCursorMs &&
                        _replayRigs.TryGetValue(w.RosterIndex, out var wRig) &&
                        wRig?.Root != null)
                    {
                        Vector3 wPos = wRig.Root.transform.position + Vector3.up * 1.8f;
                        string cs = (w.RosterIndex >= 0 && w.RosterIndex < ActiveReplayDoc.Roster.Count)
                            ? ActiveReplayDoc.Roster[w.RosterIndex].Callsign
                            : $"U{w.RosterIndex + 1}";
                        wRig.TriggerHitFlash(isCrit: true);
                        SpawnImpactBurst(wPos, ArenaImpactKind.Kill);
                        SpawnWorldCombatPopup(wPos + Vector3.up * 5.0f, $"WRECKED! {cs}", new Color(1.0f, 0.28f, 0.20f), 1.35f);
                    }
                }
            }
            else if (IsLiveObserverActive && ActiveReplayDoc != null)
            {
                SyncReplay3DRigs(immediate: false, dt: dt);
            }
        }
    }
}
