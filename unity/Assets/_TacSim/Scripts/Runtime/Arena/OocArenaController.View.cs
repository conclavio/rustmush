using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace TacSim.Arena
{
    /// <summary>What is drawn on the ground: machines, rings, beacons, tracers and the words over them.</summary>
    public sealed partial class OocArenaController
    {
        public int ActiveShotTracerCount => _activeTracers.Count;
        public Vector3 LastShotTracerStartWorldForTests { get; private set; }
        public bool IsMuzzleFlashActive => _playerMuzzleFlash != null && _playerMuzzleFlash.gameObject.activeSelf;
        public bool IsLockedTargetGroundRingVisible => _lockedTargetGroundRing != null && _lockedTargetGroundRing.enabled;
        public bool IsDriveWaypointBeaconVisible => _driveWaypointRoot != null && _driveWaypointRoot.gameObject.activeSelf;
        public bool IsDriveCourseLineVisible => _driveCourseLine != null && _driveCourseLine.enabled;
        public Color LastLockedTargetRingColorForTests => _lockedTargetGroundRing != null ? _lockedTargetGroundRing.startColor : Color.clear;

        public bool TryGetContactWorldPosition(string designator, out Vector3 worldPos)
        {
            worldPos = Vector3.zero;
            if (string.IsNullOrWhiteSpace(designator)) return false;
            string key = designator.Trim();
            if (_contactRigs.TryGetValue(key, out var rig) && rig?.Root != null)
            {
                worldPos = rig.Root.transform.position + Vector3.up * 2.6f;
                return true;
            }
            if (TerrainGrid != null && State?.Contacts != null)
            {
                for (int i = 0; i < State.Contacts.Count; i++)
                {
                    var ct = State.Contacts[i];
                    if (string.Equals(ct.Designator, key, StringComparison.OrdinalIgnoreCase))
                    {
                        if (ct.CellX < 0 || ct.CellY < 0) return false;
                        worldPos = ArenaStageOrigin + TerrainGrid.SiteCellToLocalPos(ct.CellX, ct.CellY, 2.6f);
                        return true;
                    }
                }
            }
            return false;
        }

        public bool TryGetActiveObjectiveWorldPos(out Vector3 worldPos, out string label)
        {
            worldPos = Vector3.zero;
            label = string.Empty;
            if (TerrainGrid == null || State == null) return false;

            if (!State.HasDynamicObjective) return false;
            worldPos = ArenaStageOrigin + TerrainGrid.SiteCellToLocalPos(State.ObjectiveCellX, State.ObjectiveCellY, 6f);
            label = !string.IsNullOrEmpty(State.ObjectiveLetter) ? State.ObjectiveLetter : "OBJ";
            return true;
        }

        public bool TryGetActiveObjectiveBearingDeg(out float bearingDeg, out float rangeM, out string label)
        {
            bearingDeg = 0f;
            rangeM = 0f;
            label = string.Empty;
            if (TerrainGrid == null || State == null || !State.HasDynamicObjective) return false;

            Vector3 targetLocal = TerrainGrid.SiteCellToLocalPos(State.ObjectiveCellX, State.ObjectiveCellY, 0f);
            label = !string.IsNullOrEmpty(State.ObjectiveLetter) ? State.ObjectiveLetter : "OBJ";

            Vector3 ownLocal = PlayerRig?.Root != null
                ? PlayerRig.Root.transform.position - ArenaStageOrigin
                : ArenaWorldMetersToLocalPos(State.Xm, State.Zm);
            float dx = targetLocal.x - ownLocal.x;
            float dz = targetLocal.z - ownLocal.z;
            rangeM = Mathf.Sqrt(dx * dx + dz * dz);
            bearingDeg = rangeM > 0.5f ? (((Mathf.Atan2(dx, dz) * Mathf.Rad2Deg) % 360f) + 360f) % 360f : State.HeadingDeg;
            return true;
        }

        public bool TryGetDriveWaypointWorldPos(out Vector3 worldPos, out string label)
        {
            worldPos = Vector3.zero;
            label = string.Empty;
            if (TerrainGrid == null || State == null || !State.HasDriveWaypoint || State.IsWreck) return false;
            worldPos = ArenaStageOrigin + TerrainGrid.SiteCellToLocalPos(State.DriveWaypointCellX, State.DriveWaypointCellY, 6f);
            label = !string.IsNullOrEmpty(State.DriveWaypointLabel)
                ? State.DriveWaypointLabel
                : $"CELL {State.DriveWaypointCellX},{State.DriveWaypointCellY}";
            return true;
        }

        public bool TryGetDriveWaypointBearingDeg(out float bearingDeg, out float rangeM, out string label)
        {
            bearingDeg = 0f;
            rangeM = 0f;
            label = string.Empty;
            if (!TryGetDriveWaypointWorldPos(out Vector3 wpWorld, out label)) return false;

            Vector3 ownWorld = PlayerRig?.Root != null
                ? PlayerRig.Root.transform.position
                : ArenaStageOrigin + ArenaWorldMetersToLocalPos(State.Xm, State.Zm);
            float dx = wpWorld.x - ownWorld.x;
            float dz = wpWorld.z - ownWorld.z;
            rangeM = Mathf.Sqrt(dx * dx + dz * dz);
            bearingDeg = rangeM > 0.5f ? (((Mathf.Atan2(dx, dz) * Mathf.Rad2Deg) % 360f) + 360f) % 360f : State.HeadingDeg;
            return true;
        }
        public bool IsDynamicObjectiveRingVisible => IsZoneFenced || _dynamicObjectiveRoot != null && _dynamicObjectiveRoot.gameObject.activeSelf;
        public bool IsPlayerDustPlumeActive => _playerDustRoot != null && _playerDustRoot.gameObject.activeSelf;
        private Transform _dynamicObjectiveRoot;
        private Transform _dynamicObjectiveRing;
        private MeshRenderer _dynamicObjectivePillarRenderer;
        private MeshRenderer _dynamicObjectiveRingRenderer;
        private TextMeshPro _dynamicObjectiveLabel;
        private readonly List<TrackedKeySpotBeacon> _keySpotBeacons = new List<TrackedKeySpotBeacon>(8);
        private Transform _playerDustRoot;
        private readonly Transform[] _playerDustPuffs = new Transform[3];
        private Transform _playerMuzzleFlash;
        private MeshRenderer _playerMuzzleFlashRenderer;
        private float _playerMuzzleFlashUntil = -1f;

        private readonly Dictionary<string, SpawnedGroundVehicleRig> _contactRigs = new Dictionary<string, SpawnedGroundVehicleRig>(StringComparer.OrdinalIgnoreCase);
        private readonly List<ActiveShotTracer> _activeTracers = new List<ActiveShotTracer>();
        private readonly List<PooledImpactBurst> _impactBurstPool = new List<PooledImpactBurst>(8);
        private readonly List<PooledWorldPopup> _worldPopupPool = new List<PooledWorldPopup>(10);
        private int _nextImpactPoolCursor;
        private int _nextPopupPoolCursor;
        private Transform _radarPulseRing;
        private float _radarPulseScale = -1f;
        private LineRenderer _arenaRangeRing;
        private LineRenderer _ecmJammerRing;
        private LineRenderer _lockedTargetGroundRing;
        private Transform _driveWaypointRoot;
        private TextMeshPro _driveWaypointLabel;
        private LineRenderer _driveCourseLine;
        private LineRenderer _playerHeadingLine;
        private LineRenderer _arenaPerimeterLine;
        private Light _arenaSunLight;

        public bool IsArenaRangeRingVisible => _arenaRangeRing != null && _arenaRangeRing.enabled;
        public bool IsEcmJammerRingVisible => _ecmJammerRing != null && _ecmJammerRing.enabled;
        public bool IsPlayerHeadingLineVisible => _playerHeadingLine != null && _playerHeadingLine.enabled;
        public string ActiveHoldZoneVisualOwner { get; private set; } = "NEUTRAL";
        public int ActiveImpactBurstCount { get; private set; }
        public int ActiveWorldPopupCount { get; private set; }
        public string LastWorldPopupText { get; private set; } = string.Empty;
        public ArenaImpactKind LastImpactKind { get; private set; }

        /// <summary>Nothing of the older words over a unit is seen in a fight: the screen of the fight has the names.</summary>
        internal bool HasOldWordsOver(string designator) => TryGetContactRig(designator, out var rig) && rig.Billboard != null && rig.Billboard.gameObject.activeSelf;


        public string GetKeySpotLabelForTests(string letter)
        {
            if (string.IsNullOrWhiteSpace(letter)) return string.Empty;
            for (int i = 0; i < _keySpotBeacons.Count; i++)
            {
                if (string.Equals(_keySpotBeacons[i].Letter, letter.Trim(), StringComparison.OrdinalIgnoreCase) &&
                    _keySpotBeacons[i].Label != null)
                {
                    return _keySpotBeacons[i].Label.text;
                }
            }
            return string.Empty;
        }

        private sealed class TrackedKeySpotBeacon
        {
            public string Letter = string.Empty;
            public string DisplayName = string.Empty;
            public int CellX;
            public int CellY;
            public Vector3 WorldPos;
            public TextMeshPro Label;
            public GameObject Root;
            public MeshRenderer Pole;
        }

        private sealed class PooledImpactBurst
        {
            public GameObject Root;
            public Transform CoreSphere;
            public MeshRenderer CoreRenderer;
            public Transform ShockRing;
            public MeshRenderer RingRenderer;
            public ArenaImpactKind Kind;
            public float Elapsed;
            public float Duration;
            public bool Active;
        }

        private sealed class PooledWorldPopup
        {
            public GameObject Root;
            public TextMeshPro Label;
            public Vector3 BasePos;
            public float BaseScale = 1f;
            public float Elapsed;
            public float Duration;
            public bool Active;
        }

        private sealed class ActiveShotTracer
        {
            public LineRenderer Line;
            public Transform ProjectileBolt;
            public Transform ImpactFlash;
            public Transform ShockwaveRing;
            public Vector3 StartWorld;
            public Vector3 EndWorld;
            public bool IsLaser;
            public float Elapsed;
            public float Duration;
        }

        private void BuildKeySpots()
        {
            if (TerrainGrid == null || _beaconsRoot == null) return;
            _keySpotBeacons.Clear();

            for (int i = 0; i < TerrainGrid.KeySpots.Count; i++)
            {
                var sp = TerrainGrid.KeySpots[i];
                Vector3 localPos = TerrainGrid.SiteCellToLocalPos(sp.CellX, sp.CellY, 0f);
                Vector3 worldPos = ArenaStageOrigin + localPos;

                Color col = new Color(0.35f, 0.90f, 1.0f);

                var spotRoot = new GameObject($"KeySpot_{sp.Letter}");
                spotRoot.transform.SetParent(_beaconsRoot, false);
                spotRoot.transform.position = worldPos;

                var sc = spotRoot.AddComponent<SphereCollider>();
                sc.radius = 12f;

                var pillar = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                pillar.transform.SetParent(spotRoot.transform, false);
                pillar.transform.localPosition = new Vector3(0f, 14f, 0f);
                pillar.transform.localScale = new Vector3(1.4f, 14f, 1.4f);
                var pc = pillar.GetComponent<Collider>();
                if (pc != null) { if (Application.isPlaying) Destroy(pc); else DestroyImmediate(pc); }
                var pole = pillar.GetComponent<MeshRenderer>();
                pole.sharedMaterial = UrpMaterialFactory.GetHologramUnlit($"SpotBeam_{sp.Letter}", new Color(col.r, col.g, col.b, 0.42f));

                var bbGo = new GameObject("SpotLabel");
                bbGo.transform.SetParent(spotRoot.transform, false);
                bbGo.transform.localPosition = new Vector3(0f, 30f, 0f);
                var bb = bbGo.AddComponent<WorldBillboard>();
                var txtGo = new GameObject("Txt");
                txtGo.transform.SetParent(bbGo.transform, false);
                var tmp = txtGo.AddComponent<TextMeshPro>();
                tmp.richText = false;
                string safeLetter = MushProtocol.EscapeUnityRichText(sp.Letter ?? string.Empty);
                string safeSpotName = MushProtocol.EscapeUnityRichText((sp.Name ?? string.Empty).ToUpperInvariant());
                tmp.text = $"[{safeLetter}] {safeSpotName}";
                tmp.fontSize = 16f;
                tmp.color = col;
                tmp.alignment = TextAlignmentOptions.Center;
                tmp.textWrappingMode = TextWrappingModes.NoWrap;
                tmp.rectTransform.sizeDelta = new Vector2(104f, 8f);
                bb.NameplateText = tmp;

                _keySpotBeacons.Add(new TrackedKeySpotBeacon
                {
                    Letter = safeLetter,
                    DisplayName = safeSpotName,
                    CellX = sp.CellX,
                    CellY = sp.CellY,
                    WorldPos = worldPos,
                    Label = tmp,
                    Root = spotRoot,
                    Pole = pole
                });
            }
            _markersAreOfFight = null;
        }

        private void BuildDynamicObjectiveBeacon()
        {
            if (_beaconsRoot == null) return;
            var objGo = new GameObject("DynamicObjectiveZone");
            objGo.transform.SetParent(_beaconsRoot, false);
            _dynamicObjectiveRoot = objGo.transform;

            var pillar = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pillar.name = "ObjectivePillar";
            pillar.transform.SetParent(_dynamicObjectiveRoot, false);
            pillar.transform.localPosition = new Vector3(0f, 18f, 0f);
            pillar.transform.localScale = new Vector3(1.8f, 18f, 1.8f);
            var pc = pillar.GetComponent<Collider>();
            if (pc != null) { if (Application.isPlaying) Destroy(pc); else DestroyImmediate(pc); }
            _dynamicObjectivePillarRenderer = pillar.GetComponent<MeshRenderer>();
            _dynamicObjectivePillarRenderer.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("DynamicObjPillar_NEUTRAL", new Color(1.0f, 0.84f, 0.22f, 0.45f));

            var capRing = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            capRing.name = "ObjectivePerimeterRing";
            capRing.transform.SetParent(_dynamicObjectiveRoot, false);
            capRing.transform.localPosition = new Vector3(0f, 0.4f, 0f);
            capRing.transform.localScale = new Vector3(60f, 0.14f, 60f);
            var cc = capRing.GetComponent<Collider>();
            if (cc != null) { if (Application.isPlaying) Destroy(cc); else DestroyImmediate(cc); }
            _dynamicObjectiveRingRenderer = capRing.GetComponent<MeshRenderer>();
            _dynamicObjectiveRingRenderer.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("DynamicObjRing_NEUTRAL", new Color(1.0f, 0.80f, 0.18f, 0.22f));
            _dynamicObjectiveRing = capRing.transform;

            var bbGo = new GameObject("ObjectiveLabel");
            bbGo.transform.SetParent(_dynamicObjectiveRoot, false);
            bbGo.transform.localPosition = new Vector3(0f, 38f, 0f);
            var bb = bbGo.AddComponent<WorldBillboard>();
            var txtGo = new GameObject("Txt");
            txtGo.transform.SetParent(bbGo.transform, false);
            var tmp = txtGo.AddComponent<TextMeshPro>();
            tmp.richText = false;
            tmp.text = "OBJECTIVE";
            tmp.fontSize = 18f;
            tmp.color = new Color(1f, 0.88f, 0.30f);
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.rectTransform.sizeDelta = new Vector2(96f, 10f);
            bb.NameplateText = tmp;
            _dynamicObjectiveLabel = tmp;

            objGo.SetActive(false);
        }

        private void BuildPlayerDustTrailVisual()
        {
            if (_vfxRoot == null) return;
            var root = new GameObject("PlayerTrackDustPlume");
            root.transform.SetParent(_vfxRoot, false);
            _playerDustRoot = root.transform;
            Material dustMat = UrpMaterialFactory.GetHologramUnlit("ArenaTrackDust", new Color(0.76f, 0.68f, 0.56f, 0.34f));

            for (int i = 0; i < _playerDustPuffs.Length; i++)
            {
                var puff = GameObject.CreatePrimitive(PrimitiveType.Cube);
                puff.name = $"DustPuff_{i}";
                puff.transform.SetParent(_playerDustRoot, false);
                var col = puff.GetComponent<Collider>();
                if (col != null) { if (Application.isPlaying) Destroy(col); else DestroyImmediate(col); }
                puff.GetComponent<MeshRenderer>().sharedMaterial = dustMat;
                _playerDustPuffs[i] = puff.transform;
            }
            root.SetActive(false);
        }

        private void BuildPlayerMuzzleFlashVisual()
        {
            if (_vfxRoot == null) return;
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "PlayerMuzzleFlash";
            go.transform.SetParent(_vfxRoot, false);
            go.transform.localScale = new Vector3(1.5f, 1.5f, 2.2f);
            var col = go.GetComponent<Collider>();
            if (col != null) { if (Application.isPlaying) Destroy(col); else DestroyImmediate(col); }
            _playerMuzzleFlashRenderer = go.GetComponent<MeshRenderer>();
            _playerMuzzleFlashRenderer.sharedMaterial = UrpMaterialFactory.GetEmissive(
                "ArenaMuzzleBallistic",
                new Color(1.0f, 0.88f, 0.38f),
                new Color(1.0f, 0.82f, 0.25f) * 3.2f);
            go.SetActive(false);
            _playerMuzzleFlash = go.transform;
        }

        public bool TryGetContactRig(string designator, out SpawnedGroundVehicleRig rig)
        {
            rig = null;
            if (string.IsNullOrWhiteSpace(designator)) return false;
            return _contactRigs.TryGetValue(designator.Trim(), out rig) && rig?.Root != null;
        }

        private void EnsurePlayerRigSpawned(string unitType, string callsign, string party)
        {
            if (_unitsRoot == null) return;
            if (PlayerRig?.Root != null)
            {
                if (Application.isPlaying) Destroy(PlayerRig.Root);
                else DestroyImmediate(PlayerRig.Root);
            }

            Vector3 wp = ArenaStageOrigin + ArenaWorldMetersToLocalPos(State.Xm, State.Zm);
            string safeCallsign = MushProtocol.EscapeUnityRichText(callsign);
            PlayerRig = TacSimVehicleVisualFactory.SpawnArenaCombatUnit(Catalog, _unitsRoot, unitType, $"{safeCallsign} [YOU]", party, wp, State.HeadingDeg);
            QuietRig(PlayerRig);
            _desiredLiveHeadingDeg = State.HeadingDeg;
        }

        private void SyncLiveContact3DRig(ArenaContactState cs)
        {
            if (_unitsRoot == null || TerrainGrid == null) return;
            Vector3 localPos = TerrainGrid.SiteCellToLocalPos(cs.CellX, cs.CellY, 0f);
            Vector3 worldPos = ArenaStageOrigin + localPos;

            string safeDesig = MushProtocol.EscapeUnityRichText(cs.Designator);
            // The paint is chosen when the unit is built, so a contact that changes side is built again.
            if (_contactRigs.TryGetValue(cs.Designator, out var rig) && rig?.Root != null && rig.TeamPartyCode != cs.Party)
            {
                if (Application.isPlaying) Destroy(rig.Root);
                else DestroyImmediate(rig.Root);
                rig = null;
            }
            if (rig?.Root == null)
            {
                rig = TacSimVehicleVisualFactory.SpawnArenaCombatUnit(Catalog, _unitsRoot, cs.UnitType, safeDesig, cs.Party, worldPos, cs.FacingDeg);
                rig.Root.name = $"ArenaContact_{cs.Designator}";
                QuietRig(rig);
                _contactRigs[cs.Designator] = rig;
            }
            else
            {
                Quaternion slopeRot = ComputeArenaChassisRotation(TerrainGrid, localPos, cs.FacingDeg, rig.IsBiped, out _);
                rig.Root.transform.position = Vector3.Lerp(rig.Root.transform.position, worldPos, 0.45f);
                rig.Root.transform.rotation = Quaternion.Slerp(rig.Root.transform.rotation, slopeRot, 0.45f);
            }

            bool isFriendly = TacSimGroundCombatTactics.IsFriendlyContact(cs);
            bool isNeutral = !isFriendly && TacSimGroundCombatTactics.IsNeutralContact(cs);
            bool isNonHostile = isFriendly || isNeutral;
            rig.SetDamageState(cs.HealthWord, cs.IsWreck);
            if (!cs.IsWreck)
            {
                float? contactAimYaw = null;
                if (!isNonHostile)
                {
                    Vector3 ownWorld = PlayerRig?.Root != null
                        ? PlayerRig.Root.transform.position
                        : ArenaStageOrigin + ArenaWorldMetersToLocalPos(State.Xm, State.Zm);
                    Vector3 toOwn = ownWorld - rig.Root.transform.position;
                    if (toOwn.sqrMagnitude > 1f)
                        contactAimYaw = Mathf.Atan2(toOwn.x, toOwn.z) * Mathf.Rad2Deg;
                }
                rig.UpdateArticulation(0.16f, 0f, contactAimYaw);
            }
        }

        private void ClearContactRigs()
        {
            foreach (var kv in _contactRigs)
            {
                if (kv.Value?.Root != null)
                {
                    if (Application.isPlaying) Destroy(kv.Value.Root);
                    else DestroyImmediate(kv.Value.Root);
                }
            }
            _contactRigs.Clear();
        }

        public bool IsRadarPulseVfxActive => _radarPulseRing != null && _radarPulseRing.gameObject.activeSelf;

        private void TriggerRadarPulseVfx()
        {
            if (_radarPulseRing == null || PlayerRig?.Root == null) return;
            _radarPulseScale = 4f;
            _radarPulseRing.position = PlayerRig.Root.transform.position + Vector3.up * 0.8f;
            _radarPulseRing.gameObject.SetActive(true);
        }

        private void UpdateOwnPlayerRigPose(float dt)
        {
            if (PlayerRig?.Root == null || TerrainGrid == null) return;
            Vector3 localPos = ArenaWorldMetersToLocalPos(State.Xm, State.Zm);
            Vector3 targetPos = ArenaStageOrigin + localPos;
            float shownHeading = PredictedHeadingDeg;
            Quaternion slopeRot = ComputeArenaChassisRotation(TerrainGrid, localPos, shownHeading, PlayerRig.IsBiped, out float tiltDeg);
            LastPlayerSlopeTiltDeg = tiltDeg;

            Vector3 shownPos = PlayerRig.Root.transform.position;
            Vector3 step = (targetPos - shownPos) * (1f - Mathf.Exp(-14f * dt));
            // A late frame puts the tank behind where it is drawn. It waits there until its place has caught up, and does not go back.
            if (IsDriving)
            {
                Vector3 travel = Quaternion.Euler(0f, shownHeading, 0f) * (State.SpeedKph > 0f ? Vector3.forward : Vector3.back);
                float along = Vector3.Dot(step, travel);
                if (along < 0f)
                    step = Vector3.Dot(shownPos - targetPos, travel) <= LeadMarginM + _lateLeadM ? step - travel * along : targetPos - shownPos;
            }
            PlayerRig.Root.transform.position = shownPos + step;
            PlayerRig.Root.transform.rotation = Quaternion.Slerp(PlayerRig.Root.transform.rotation, slopeRot, 1f - Mathf.Exp(-18f * dt));
            int minArmor = Mathf.Min(Mathf.Min(State.ArmorFrontPct, State.ArmorLeftPct), Mathf.Min(State.ArmorRightPct, State.ArmorRearPct));
            string ownHealthWord = State.IsWreck
                ? "wreck"
                : (State.InternalsPct < 50 || minArmor < 35)
                    ? "crippled"
                    : (State.InternalsPct < 90 || minArmor < 75)
                        ? "damaged"
                        : "intact";
            PlayerRig.SetDamageState(ownHealthWord, State.IsWreck);
            PlayerRig.SetOperationalBeacon(State.Overheated, State.Immobile, State.IsWreck);

            float? aimYaw = null;
            bool playerCanOperate = !State.IsWreck && !IsPowerNotOnline;
            if (playerCanOperate &&
                !IsUnarmedHull &&
                TryGetLockedContact(out var lockedCtForAim) &&
                lockedCtForAim != null &&
                !lockedCtForAim.IsWreck &&
                !TacSimGroundCombatTactics.IsFriendlyContact(lockedCtForAim) &&
                !TacSimGroundCombatTactics.IsNeutralContact(lockedCtForAim) &&
                _contactRigs.TryGetValue(lockedCtForAim.Designator, out var lockedRig) &&
                lockedRig?.Root != null)
            {
                Vector3 d = lockedRig.Root.transform.position - PlayerRig.Root.transform.position;
                if (d.sqrMagnitude > 1f)
                    aimYaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            }
            float artSpeed = (playerCanOperate && !State.Immobile) ? State.SpeedKph : 0f;
            PlayerRig.UpdateArticulation(dt, artSpeed, aimYaw);
            SyncLiveContactsArticulation(dt);
            SyncPlayerDustPlume(shownHeading);
            SyncArenaTacticalVisuals();
        }

        private void SyncLiveContactsArticulation(float dt)
        {
            if (State?.Contacts == null || _contactRigs.Count == 0) return;
            Vector3 ownWorld = PlayerRig?.Root != null
                ? PlayerRig.Root.transform.position
                : ArenaStageOrigin + ArenaWorldMetersToLocalPos(State.Xm, State.Zm);

            for (int i = 0; i < State.Contacts.Count; i++)
            {
                var cs = State.Contacts[i];
                if (!_contactRigs.TryGetValue(cs.Designator, out var rig) || rig?.Root == null) continue;
                if (cs.IsWreck)
                {
                    rig.UpdateArticulation(dt, 0f, null);
                    continue;
                }
                float? contactAimYaw = null;
                if (!State.IsWreck && !TacSimGroundCombatTactics.IsFriendlyContact(cs) && !TacSimGroundCombatTactics.IsNeutralContact(cs))
                {
                    Vector3 toOwn = ownWorld - rig.Root.transform.position;
                    if (toOwn.sqrMagnitude > 1f)
                        contactAimYaw = Mathf.Atan2(toOwn.x, toOwn.z) * Mathf.Rad2Deg;
                }
                rig.UpdateArticulation(dt, cs.Moving ? 28f : 0f, contactAimYaw);
            }
        }

        private void SyncPlayerDustPlume(float headingDeg)
        {
            if (_playerDustRoot == null) return;
            bool active = PlayerRig?.Root != null && !State.IsWreck && !State.Immobile && !IsPowerNotOnline && Mathf.Abs(State.SpeedKph) > 4f;
            if (_playerDustRoot.gameObject.activeSelf != active)
                _playerDustRoot.gameObject.SetActive(active);
            if (!active) return;

            float rad = headingDeg * Mathf.Deg2Rad;
            Vector3 back = new Vector3(-Mathf.Sin(rad), 0f, -Mathf.Cos(rad));
            Vector3 side = new Vector3(Mathf.Cos(rad), 0f, -Mathf.Sin(rad));
            Vector3 basePos = PlayerRig.Root.transform.position;
            float t = Time.unscaledTime * 3.8f;

            for (int i = 0; i < _playerDustPuffs.Length; i++)
            {
                var puff = _playerDustPuffs[i];
                if (puff == null) continue;
                float phase = (t + i * 0.33f) % 1f;
                float trailDist = 2.8f + phase * 4.5f;
                float latSign = (i % 2 == 0) ? -1.15f : 1.15f;
                puff.position = basePos + back * trailDist + side * latSign + Vector3.up * (0.45f + phase * 1.15f);
                float sz = 0.7f + phase * 1.25f;
                puff.localScale = new Vector3(sz, sz * 0.65f, sz);
            }
        }

        private void PlaceObjectiveBeacon(bool show, int cellX, int cellY, int radiusCells, string letter)
        {
            if (_dynamicObjectiveRoot == null || TerrainGrid == null) return;
            // In a fight the zone is a square on the ground, in its true size, and its words are those of the screen.
            bool isBeacon = show && !IsArenaActive;
            if (_dynamicObjectiveRoot.gameObject.activeSelf != isBeacon)
                _dynamicObjectiveRoot.gameObject.SetActive(isBeacon);
            FenceZone(show && IsArenaActive, cellX, cellY, radiusCells);
            MarkersFor(IsArenaActive);
            if (!show) return;
            _dynamicObjectiveRoot.position = ArenaStageOrigin + TerrainGrid.SiteCellToLocalPos(cellX, cellY, 0f);
            if (_dynamicObjectiveRing != null)
            {
                float dia = Mathf.Max(20f, radiusCells * TerrainGrid.CellSizeM * 2f);
                _dynamicObjectiveRing.localScale = new Vector3(dia, 0.14f, dia);
            }
            if (_dynamicObjectiveLabel != null)
                _dynamicObjectiveLabel.text = !string.IsNullOrEmpty(letter) ? $"[{letter}] HOLD ZONE" : "HOLD OBJECTIVE";
        }

        public void SyncArenaTacticalVisuals()
        {
            if (State != null)
                PlaceObjectiveBeacon(State.HasDynamicObjective, State.ObjectiveCellX, State.ObjectiveCellY, State.ObjectiveRadiusCells, State.ObjectiveLetter);

            if (PlayerRig?.Root == null || TerrainGrid == null || State == null || State.IsWreck)
            {
                if (_arenaRangeRing != null) _arenaRangeRing.enabled = false;
                if (_lockedTargetGroundRing != null) _lockedTargetGroundRing.enabled = false;
                if (_driveWaypointRoot != null) _driveWaypointRoot.gameObject.SetActive(false);
                if (_driveCourseLine != null) _driveCourseLine.enabled = false;
                if (_playerHeadingLine != null) _playerHeadingLine.enabled = false;
                if (_ecmJammerRing != null) _ecmJammerRing.enabled = false;
                return;
            }

            Vector3 ownPos = PlayerRig.Root.transform.position;

            if (_playerHeadingLine != null)
            {
                if (!ShowArenaTacticalRings)
                {
                    _playerHeadingLine.enabled = false;
                }
                else
                {
                    float hdgRad = PredictedHeadingDeg * Mathf.Deg2Rad;
                    Vector3 hdgFwd = new Vector3(Mathf.Sin(hdgRad), 0f, Mathf.Cos(hdgRad));
                    const int HdgPts = 8;
                    _playerHeadingLine.positionCount = HdgPts;
                    for (int i = 0; i < HdgPts; i++)
                    {
                        float dist = Mathf.Lerp(3.2f, 18.0f, i / (float)(HdgPts - 1));
                        float wx = ownPos.x + hdgFwd.x * dist;
                        float wz = ownPos.z + hdgFwd.z * dist;
                        float wy = ArenaStageOrigin.y + TerrainGrid.SampleElevationMeters(wx - ArenaStageOrigin.x, wz - ArenaStageOrigin.z) + 0.55f;
                        _playerHeadingLine.SetPosition(i, new Vector3(wx, wy, wz));
                    }
                    _playerHeadingLine.enabled = true;
                }
            }

            if (_arenaRangeRing != null)
            {
                // A machine without a sight has no ring, and nobody knows how far one sees that the server did not tell of.
                if (!ShowArenaTacticalRings || !(SightToldM > 0))
                {
                    _arenaRangeRing.enabled = false;
                }
                else
                {
                    const int Segs = 96;
                    float rangeRadiusM = SightToldM.Value;
                    _arenaRangeRing.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("ArenaSightQuiet", SightInk);
                    _arenaRangeRing.startColor = _arenaRangeRing.endColor = SightInk;
                    _arenaRangeRing.positionCount = Segs;
                    for (int i = 0; i < Segs; i++)
                    {
                        float ang = (i / (float)Segs) * Mathf.PI * 2f;
                        float wx = ownPos.x + Mathf.Cos(ang) * rangeRadiusM;
                        float wz = ownPos.z + Mathf.Sin(ang) * rangeRadiusM;
                        float wy = ArenaStageOrigin.y + TerrainGrid.SampleElevationMeters(wx - ArenaStageOrigin.x, wz - ArenaStageOrigin.z) + 0.65f;
                        _arenaRangeRing.SetPosition(i, new Vector3(wx, wy, wz));
                    }
                    _arenaRangeRing.enabled = true;
                }
            }

            if (_ecmJammerRing != null)
            {
                if (ShowArenaTacticalRings && !IsPowerNotOnline && State.IsEcmJammingActive && _jammerToldIn == State.MatchId)
                {
                    const int EcmSegs = 36;
                    float ecmRadiusM = State.EcmRadiusMeters;
                    Color eCol = new Color(0.80f, 0.44f, 1.0f, 0.44f);
                    _ecmJammerRing.startColor = eCol;
                    _ecmJammerRing.endColor = eCol;
                    _ecmJammerRing.positionCount = EcmSegs;
                    for (int i = 0; i < EcmSegs; i++)
                    {
                        float ang = (i / (float)EcmSegs) * Mathf.PI * 2f;
                        float wx = ownPos.x + Mathf.Cos(ang) * ecmRadiusM;
                        float wz = ownPos.z + Mathf.Sin(ang) * ecmRadiusM;
                        float wy = ArenaStageOrigin.y + TerrainGrid.SampleElevationMeters(wx - ArenaStageOrigin.x, wz - ArenaStageOrigin.z) + 1.05f;
                        _ecmJammerRing.SetPosition(i, new Vector3(wx, wy, wz));
                    }
                    _ecmJammerRing.enabled = true;
                }
                else
                {
                    _ecmJammerRing.enabled = false;
                }
            }

            Vector3 targetPos = Vector3.zero;
            bool hasLiveLock = TryGetLockedContact(out var lockedCt) &&
                               !lockedCt.IsWreck &&
                               TryGetContactWorldPosition(State.LockedDesignator, out targetPos);

            Vector3 ownLocalForIntel = ownPos - ArenaStageOrigin;
            Vector3 tgtLocalForIntel = hasLiveLock ? (targetPos - ArenaStageOrigin) : Vector3.zero;
            CurrentTerrainIntel = TacSimArenaEnvironmentBuilder.EvaluateUnitTerrainContext(
                TerrainGrid,
                ownLocalForIntel.x,
                ownLocalForIntel.z,
                State.SensorHeightM,
                hasLiveLock,
                tgtLocalForIntel.x,
                tgtLocalForIntel.z);

            if (_lockedTargetGroundRing != null)
            {
                if (hasLiveLock)
                {
                    _lockedTargetGroundRing.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("ArenaLockGroundRingQuiet", LockInk);
                    _lockedTargetGroundRing.startColor = _lockedTargetGroundRing.endColor = LockInk;
                    const int LockSegs = 40;
                    _lockedTargetGroundRing.positionCount = LockSegs;
                    for (int i = 0; i < LockSegs; i++)
                    {
                        float ang = (i / (float)LockSegs) * Mathf.PI * 2f;
                        float wx = targetPos.x + Mathf.Cos(ang) * LockRingM;
                        float wz = targetPos.z + Mathf.Sin(ang) * LockRingM;
                        float wy = ArenaStageOrigin.y + TerrainGrid.SampleElevationMeters(wx - ArenaStageOrigin.x, wz - ArenaStageOrigin.z) + 0.55f;
                        _lockedTargetGroundRing.SetPosition(i, new Vector3(wx, wy, wz));
                    }
                    _lockedTargetGroundRing.enabled = true;
                }
                else
                {
                    _lockedTargetGroundRing.enabled = false;
                }
            }

            if (_driveWaypointRoot != null && _driveCourseLine != null)
            {
                var goal = GoalInView;
                if (goal is { } cell)
                {
                    Vector3 wpWorld = ArenaStageOrigin + TerrainGrid.SiteCellToLocalPos(cell.X, cell.Y, 0f);
                    if (new Vector2(wpWorld.x - ownPos.x, wpWorld.z - ownPos.z).magnitude < 14f && !State.HasMotorGoalCell)
                    {
                        State.HasDriveWaypoint = false;
                        goal = null;
                    }
                    else
                    {
                        _driveWaypointRoot.position = wpWorld;
                        const int CoursePts = 24;
                        _driveCourseLine.positionCount = CoursePts;
                        for (int i = 0; i < CoursePts; i++)
                        {
                            float u = i / (float)(CoursePts - 1);
                            float wx = Mathf.Lerp(ownPos.x, wpWorld.x, u);
                            float wz = Mathf.Lerp(ownPos.z, wpWorld.z, u);
                            float wy = ArenaStageOrigin.y + TerrainGrid.SampleElevationMeters(wx - ArenaStageOrigin.x, wz - ArenaStageOrigin.z) + 0.85f;
                            _driveCourseLine.SetPosition(i, new Vector3(wx, wy, wz));
                        }
                    }
                }
                bool showWp = goal != null;
                if (_driveWaypointLabel != null && _driveWaypointLabel.gameObject.activeSelf) _driveWaypointLabel.gameObject.SetActive(false);
                if (_driveWaypointRoot.gameObject.activeSelf != showWp)
                    _driveWaypointRoot.gameObject.SetActive(showWp);
                _driveCourseLine.enabled = showWp;
            }
        }

        private void PaintHoldZone(string owner)
        {
            ActiveHoldZoneVisualOwner = owner;

            Color holdColor;
            switch (owner)
            {
                case "RED":
                    holdColor = new Color(0.98f, 0.26f, 0.22f);
                    break;
                case "BLUE":
                    holdColor = new Color(0.24f, 0.64f, 1.0f);
                    break;
                case "CONTESTED":
                    holdColor = new Color(1.0f, 0.86f, 0.20f);
                    break;
                default:
                    holdColor = new Color(0.98f, 0.78f, 0.26f);
                    break;
            }

            if (_dynamicObjectiveRingRenderer != null)
                _dynamicObjectiveRingRenderer.sharedMaterial = UrpMaterialFactory.GetHologramUnlit($"DynamicObjRing_{owner}", new Color(holdColor.r, holdColor.g, holdColor.b, owner == "NEUTRAL" ? 0.22f : 0.30f));
            if (_dynamicObjectivePillarRenderer != null)
                _dynamicObjectivePillarRenderer.sharedMaterial = UrpMaterialFactory.GetHologramUnlit($"DynamicObjPillar_{owner}", new Color(holdColor.r, holdColor.g, holdColor.b, 0.48f));
            if (_dynamicObjectiveLabel != null)
                _dynamicObjectiveLabel.color = holdColor;
        }

        // ---- The quiet view of a fight -----------------------------------------------------------------------

        /// <summary>How far the machine sees, as the server told it: 0 for one without a sight, or null.</summary>
        internal int? SightToldM { get; private set; }
        /// <summary>In which match the server told how far the own jammer reaches.</summary>
        private ulong? _jammerToldIn;
        internal const float LockRingM = 5.6f;
        /// <summary>
        /// The ring under the lock is the only one under a unit. It is light, whoever it is: the mark beside the name says that. The material of all of these adds its color
        /// to what is behind it and knows no alpha, so a faint one is dark.
        /// </summary>
        internal static readonly Color LockInk = new Color(0.80f, 0.84f, 0.88f), SightInk = new Color(0.17f, 0.19f, 0.22f);
        private static readonly Color FenceInk = new Color(0.55f, 0.58f, 0.62f), FenceFill = new Color(0.030f, 0.033f, 0.037f), PoleInk = new Color(0.24f, 0.27f, 0.31f);

        /// <summary>A unit of a fight has no words, no bar for its health and no disk in the color of its side: the names of the screen say what was told.</summary>
        private static void QuietRig(SpawnedGroundVehicleRig rig)
        {
            if (rig?.Billboard != null) rig.Billboard.gameObject.SetActive(false);
            if (rig?.GroundIffRingRenderer != null) rig.GroundIffRingRenderer.enabled = false;
        }

        /// <summary>A hit at the target in the words of the log: `Hit: turret`, `Turret destroyed`, `BA destroyed` or `Miss`.</summary>
        internal static string HitWords(string kind, string section, string name)
        {
            string part = MushProtocol.EscapeUnityRichText(TacSimFightWords.Inside(section));
            return kind switch
            {
                "kill" => $"{MushProtocol.EscapeUnityRichText(name)} destroyed",
                "target_section_lost" => part.Length == 0 ? "Part destroyed" : $"{char.ToUpperInvariant(part[0])}{part.Substring(1)} destroyed",
                "miss" => "Miss",
                _ => part.Length == 0 ? "Hit" : $"Hit: {part}",
            };
        }

        /// <summary>Where the machine drives to: as the server tells it, or as it was ordered here a moment ago.</summary>
        internal (int X, int Y)? GoalInView => State == null || State.IsWreck || State.Immobile || IsPowerNotOnline ? null
            : State.HasMotorGoalCell && State.MotorOutcome.Length == 0 ? (State.MotorGoalCellX, State.MotorGoalCellY)
            : State.HasDriveWaypoint ? (State.DriveWaypointCellX, State.DriveWaypointCellY) : ((int, int)?)null;

        /// <summary>Where a cell of the arena is in the view, so far over the ground, or null without a ground.</summary>
        internal Vector3? InView((int X, int Y) cell, float up) => TerrainGrid == null ? (Vector3?)null : ArenaStageOrigin + TerrainGrid.SiteCellToLocalPos(cell.X, cell.Y, up);

        /// <summary>Where the name of a contact stands, over its machine, or null for one that is not in the view.</summary>
        internal Vector3? OverContact(string designator) => TryGetContactRig(designator, out var rig) && rig.Root.activeSelf ? rig.Root.transform.position + Vector3.up * (rig.IsBiped ? 7f : 4.6f) : (Vector3?)null;

        /// <summary>A new ground took everything that stood on the last one. The next frame comes only when something changes, so what is known stands there again at once.</summary>
        private void StandOnNewGround()
        {
            foreach (var contact in State.Contacts)
                if (contact != null && contact.CellX >= 0 && contact.CellY >= 0) SyncLiveContact3DRig(contact);
            SyncArenaTacticalVisuals();
        }

        private bool? _markersAreOfFight;

        /// <summary>
        /// The poles of the named places. In a fight they have no words of their own, and those of a ground that only stands in for the real one are not there. In a
        /// replay they are as they were.
        /// </summary>
        private void MarkersFor(bool fight)
        {
            bool isReal = !fight || GroundTold != null && (ulong)GroundTold.Match == State.MatchId;
            foreach (var spot in _keySpotBeacons)
                if (spot.Root != null && spot.Root.activeSelf != isReal) spot.Root.SetActive(isReal);
            if (_markersAreOfFight == fight) return;
            _markersAreOfFight = fight;
            if (_propsRoot != null && _propsRoot.Find(TacSimArenaEnvironmentBuilder.RoadMarkersName) is { } posts && posts.GetComponent<MeshRenderer>() is { } caps) caps.sharedMaterial = TacSimArenaEnvironmentBuilder.RoadMarkers(fight);
            foreach (var spot in _keySpotBeacons)
            {
                if (spot.Label != null) spot.Label.gameObject.SetActive(!fight);
                if (spot.Pole != null) spot.Pole.sharedMaterial = fight ? UrpMaterialFactory.GetHologramUnlit("SpotPoleQuiet", PoleInk) : UrpMaterialFactory.GetHologramUnlit($"SpotBeam_{spot.Letter}", new Color(0.35f, 0.90f, 1.0f, 0.42f));
            }
        }

        internal const string FenceName = "HoldZoneFence";
        private LineRenderer _fence;
        private MeshRenderer _fenceFill;
        private (int X, int Y, int Radius)? _fenced;

        internal bool IsZoneFenced => _fence != null && _fence.gameObject.activeSelf;
        /// <summary>The corners and edges of the fence as it stands, in the view.</summary>
        internal IReadOnlyList<Vector3> FenceEdge { get; private set; } = Array.Empty<Vector3>();

        /// <summary>The ground is built anew, and what stood on it is gone.</summary>
        private void ForgetZoneFence() => (_fence, _fenceFill, _fenced) = (null, null, null);

        /// <summary>
        /// The zone that has to be held, on the ground: the middle cell and so many to each side, which is what the server counts. Who holds it is not told, so it has
        /// one color.
        /// </summary>
        private void FenceZone(bool show, int cellX, int cellY, int radius)
        {
            if (_fence == null)
            {
                if (!show || _beaconsRoot == null) return;
                var go = new GameObject(FenceName);
                go.transform.SetParent(_beaconsRoot, false);
                _fence = go.AddComponent<LineRenderer>();
                (_fence.useWorldSpace, _fence.loop, _fence.startWidth, _fence.endWidth) = (true, true, 0.8f, 0.8f);
                _fence.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("HoldZoneFence", FenceInk);
                _fence.startColor = _fence.endColor = FenceInk;
                _fence.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var fill = new GameObject("HoldZoneFill", typeof(MeshFilter), typeof(MeshRenderer));
                fill.transform.SetParent(go.transform, false);
                _fenceFill = fill.GetComponent<MeshRenderer>();
                _fenceFill.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _fenceFill.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("HoldZoneFill", FenceFill);
            }
            if (_fence.gameObject.activeSelf != show) _fence.gameObject.SetActive(show);
            if (!show || _fenced == (cellX, cellY, radius)) return;
            _fenced = (cellX, cellY, radius);
            float cell = TerrainGrid.CellSizeM / Mathf.Max(1, TerrainGrid.SpanCells);
            int side = 2 * radius + 1;
            var corner = TerrainGrid.SiteCellToLocalPos(cellX, cellY, 0f) - new Vector3(side * cell / 2f, 0f, side * cell / 2f);
            Vector3 On(int x, int y, float up)
            {
                float east = corner.x + x * cell, north = corner.z + y * cell;
                return ArenaStageOrigin + new Vector3(east, TerrainGrid.SampleElevationMeters(east, north) + up, north);
            }
            var edge = new List<Vector3>();
            for (int i = 0; i < side; i++) edge.Add(On(i, 0, 0.9f));
            for (int i = 0; i < side; i++) edge.Add(On(side, i, 0.9f));
            for (int i = side; i > 0; i--) edge.Add(On(i, side, 0.9f));
            for (int i = side; i > 0; i--) edge.Add(On(0, i, 0.9f));
            FenceEdge = edge;
            _fence.positionCount = edge.Count;
            _fence.SetPositions(edge.ToArray());

            var points = new List<Vector3>();
            var faces = new List<int>();
            for (int y = 0; y <= side; y++)
                for (int x = 0; x <= side; x++)
                {
                    points.Add(On(x, y, 0.35f));
                    if (x == side || y == side) continue;
                    int at = y * (side + 1) + x;
                    faces.AddRange(new[] { at, at + side + 1, at + 1, at + 1, at + side + 1, at + side + 2 });
                }
            var mesh = new Mesh { name = "HoldZoneFill" };
            mesh.SetVertices(points);
            mesh.SetTriangles(faces, 0);
            mesh.RecalculateBounds();
            var filter = _fenceFill.GetComponent<MeshFilter>();
            if (filter.sharedMesh != null)
            {
                if (Application.isPlaying) Destroy(filter.sharedMesh);
                else DestroyImmediate(filter.sharedMesh);
            }
            filter.sharedMesh = mesh;
            _fenceFill.transform.position = Vector3.zero;
        }

        private void TriggerPlayerMuzzleFlash(bool isLaser)
        {
            if (_playerMuzzleFlash == null || PlayerRig == null) return;
            Transform anchor = PlayerRig.MuzzlePoint != null ? PlayerRig.MuzzlePoint : PlayerRig.Root?.transform;
            if (anchor == null) return;
            _playerMuzzleFlash.position = anchor.position;
            _playerMuzzleFlash.rotation = anchor.rotation;
            _playerMuzzleFlash.localScale = isLaser ? new Vector3(1.1f, 1.1f, 1.8f) : new Vector3(1.7f, 1.7f, 2.5f);
            if (_playerMuzzleFlashRenderer != null)
            {
                Color col = isLaser ? new Color(1.0f, 0.25f, 0.42f) : new Color(1.0f, 0.88f, 0.36f);
                _playerMuzzleFlashRenderer.sharedMaterial = UrpMaterialFactory.GetEmissive(
                    isLaser ? "ArenaMuzzleLaser" : "ArenaMuzzleBallistic",
                    col,
                    col * 3.4f);
            }
            _playerMuzzleFlashUntil = 0.09f;
            _playerMuzzleFlash.gameObject.SetActive(true);
        }

        private void SpawnShotTracer(Vector3 startWorld, Vector3 endWorld, bool isLaser)
        {
            if (_vfxRoot == null) return;
            LastShotTracerStartWorldForTests = startWorld;
            var go = new GameObject("ShotTracer");
            go.transform.SetParent(_vfxRoot, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.positionCount = 2;
            lr.SetPosition(0, startWorld);
            lr.SetPosition(1, isLaser ? endWorld : Vector3.Lerp(startWorld, endWorld, 0.28f));
            lr.startWidth = isLaser ? 0.42f : 0.26f;
            lr.endWidth = isLaser ? 0.26f : 0.10f;
            Color col = isLaser ? new Color(1.0f, 0.22f, 0.35f, 0.95f) : new Color(1.0f, 0.85f, 0.32f, 0.95f);
            lr.sharedMaterial = UrpMaterialFactory.GetHologramUnlit(isLaser ? "ArenaLaser" : "ArenaShell", col);

            Transform boltTransform = null;
            if (!isLaser)
            {
                var bolt = GameObject.CreatePrimitive(PrimitiveType.Cube);
                bolt.name = "ShellBolt";
                bolt.transform.SetParent(_vfxRoot, false);
                bolt.transform.position = startWorld;
                Vector3 dir = endWorld - startWorld;
                if (dir.sqrMagnitude > 1e-4f)
                    bolt.transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
                bolt.transform.localScale = new Vector3(0.45f, 0.45f, 3.6f);
                var bc = bolt.GetComponent<Collider>();
                if (bc != null)
                {
                    if (Application.isPlaying) Destroy(bc);
                    else DestroyImmediate(bc);
                }
                bolt.GetComponent<MeshRenderer>().sharedMaterial = UrpMaterialFactory.GetEmissive("ArenaShellBolt", col, col * 3.2f);
                boltTransform = bolt.transform;
            }

            var flash = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            flash.name = "ImpactFlash";
            flash.transform.SetParent(_vfxRoot, false);
            flash.transform.position = endWorld;
            flash.transform.localScale = isLaser ? Vector3.one * 2.4f : Vector3.one * 0.4f;
            var fc = flash.GetComponent<Collider>();
            if (fc != null)
            {
                if (Application.isPlaying) Destroy(fc);
                else DestroyImmediate(fc);
            }
            flash.GetComponent<MeshRenderer>().sharedMaterial = UrpMaterialFactory.GetEmissive("HitFlash", col, col * 2.8f);
            if (!isLaser)
                flash.SetActive(false);

            var ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ring.name = "ImpactShockwave";
            ring.transform.SetParent(_vfxRoot, false);
            ring.transform.position = endWorld;
            ring.transform.localScale = new Vector3(1.2f, 0.08f, 1.2f);
            var rc = ring.GetComponent<Collider>();
            if (rc != null)
            {
                if (Application.isPlaying) Destroy(rc);
                else DestroyImmediate(rc);
            }
            ring.GetComponent<MeshRenderer>().sharedMaterial = UrpMaterialFactory.GetHologramUnlit(
                isLaser ? "ArenaLaserShock" : "ArenaShellShock",
                new Color(col.r, col.g, col.b, 0.55f));
            if (!isLaser)
                ring.SetActive(false);

            _activeTracers.Add(new ActiveShotTracer
            {
                Line = lr,
                ProjectileBolt = boltTransform,
                ImpactFlash = flash.transform,
                ShockwaveRing = ring.transform,
                StartWorld = startWorld,
                EndWorld = endWorld,
                IsLaser = isLaser,
                Elapsed = 0f,
                Duration = isLaser ? 0.34f : 0.28f
            });
        }

        public void StepTracersForTests(float dt)
        {
            UpdateTracers(Mathf.Max(0.0001f, dt));
        }

        private void UpdateTracers(float dt)
        {
            if (_playerMuzzleFlashUntil > 0f && _playerMuzzleFlash != null)
            {
                _playerMuzzleFlashUntil -= dt;
                if (_playerMuzzleFlashUntil <= 0f)
                {
                    _playerMuzzleFlashUntil = -1f;
                    _playerMuzzleFlash.gameObject.SetActive(false);
                }
                else if (PlayerRig?.MuzzlePoint != null)
                {
                    _playerMuzzleFlash.position = PlayerRig.MuzzlePoint.position;
                }
            }

            if (_radarPulseScale >= 0f && _radarPulseRing != null)
            {
                _radarPulseScale += dt * 420f;
                if (PlayerRig?.Root != null)
                    _radarPulseRing.position = PlayerRig.Root.transform.position + Vector3.up * 0.8f;
                _radarPulseRing.localScale = new Vector3(_radarPulseScale, 0.14f, _radarPulseScale);
                if (_radarPulseScale > 900f)
                {
                    _radarPulseScale = -1f;
                    _radarPulseRing.gameObject.SetActive(false);
                }
            }

            for (int i = _activeTracers.Count - 1; i >= 0; i--)
            {
                var tr = _activeTracers[i];
                tr.Elapsed += dt;
                float u = Mathf.Clamp01(tr.Elapsed / Mathf.Max(0.01f, tr.Duration));

                if (tr.Elapsed >= tr.Duration)
                {
                    DestroyTracerObject(tr.Line != null ? tr.Line.gameObject : null);
                    DestroyTracerObject(tr.ProjectileBolt != null ? tr.ProjectileBolt.gameObject : null);
                    DestroyTracerObject(tr.ImpactFlash != null ? tr.ImpactFlash.gameObject : null);
                    DestroyTracerObject(tr.ShockwaveRing != null ? tr.ShockwaveRing.gameObject : null);
                    _activeTracers.RemoveAt(i);
                    continue;
                }

                if (tr.IsLaser)
                {
                    float fade = 1f - u;
                    if (tr.Line != null)
                    {
                        tr.Line.startWidth = 0.42f * fade;
                        tr.Line.endWidth = 0.24f * fade;
                    }
                    if (tr.ImpactFlash != null)
                    {
                        float s = 2.6f * (0.4f + fade * 0.8f);
                        tr.ImpactFlash.localScale = Vector3.one * s;
                    }
                    if (tr.ShockwaveRing != null)
                    {
                        float ringDia = 1.6f + u * 6.5f;
                        tr.ShockwaveRing.localScale = new Vector3(ringDia, 0.08f, ringDia);
                    }
                }
                else
                {
                    // Ballistic shell travels during u in [0..0.55], bursts into impact flash & shockwave during [0.55..1.0]
                    float flightU = Mathf.Clamp01(u / 0.55f);
                    float tailU = Mathf.Clamp01((u - 0.16f) / 0.55f);
                    Vector3 headPos = Vector3.Lerp(tr.StartWorld, tr.EndWorld, flightU);
                    Vector3 tailPos = Vector3.Lerp(tr.StartWorld, tr.EndWorld, tailU);

                    if (tr.Line != null)
                    {
                        tr.Line.SetPosition(0, tailPos);
                        tr.Line.SetPosition(1, headPos);
                        float fade = 1f - u * 0.7f;
                        tr.Line.startWidth = 0.14f * fade;
                        tr.Line.endWidth = 0.26f * fade;
                    }
                    if (tr.ProjectileBolt != null)
                    {
                        bool inFlight = u < 0.58f;
                        if (tr.ProjectileBolt.gameObject.activeSelf != inFlight)
                            tr.ProjectileBolt.gameObject.SetActive(inFlight);
                        if (inFlight)
                            tr.ProjectileBolt.position = headPos;
                    }
                    if (u >= 0.52f)
                    {
                        float impU = Mathf.Clamp01((u - 0.52f) / 0.48f);
                        if (tr.ImpactFlash != null)
                        {
                            if (!tr.ImpactFlash.gameObject.activeSelf) tr.ImpactFlash.gameObject.SetActive(true);
                            float fScale = Mathf.Lerp(3.2f, 0.5f, impU);
                            tr.ImpactFlash.localScale = Vector3.one * fScale;
                        }
                        if (tr.ShockwaveRing != null)
                        {
                            if (!tr.ShockwaveRing.gameObject.activeSelf) tr.ShockwaveRing.gameObject.SetActive(true);
                            float ringDia = 1.4f + impU * 8.5f;
                            tr.ShockwaveRing.localScale = new Vector3(ringDia, 0.10f, ringDia);
                        }
                    }
                }
            }

            StepPooledImpactsAndPopups(dt);
        }

        private void EnsureImpactBurstPool()
        {
            if (_vfxRoot == null || _impactBurstPool.Count >= 8) return;
            for (int i = _impactBurstPool.Count; i < 8; i++)
            {
                var root = new GameObject($"ImpactBurst_{i}");
                root.transform.SetParent(_vfxRoot, false);

                var core = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                core.name = "FireballCore";
                core.transform.SetParent(root.transform, false);
                var cc = core.GetComponent<Collider>();
                if (cc != null)
                {
                    if (Application.isPlaying) Destroy(cc);
                    else DestroyImmediate(cc);
                }

                var ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                ring.name = "BlastShockwave";
                ring.transform.SetParent(root.transform, false);
                var rc = ring.GetComponent<Collider>();
                if (rc != null)
                {
                    if (Application.isPlaying) Destroy(rc);
                    else DestroyImmediate(rc);
                }

                root.SetActive(false);
                _impactBurstPool.Add(new PooledImpactBurst
                {
                    Root = root,
                    CoreSphere = core.transform,
                    CoreRenderer = core.GetComponent<MeshRenderer>(),
                    ShockRing = ring.transform,
                    RingRenderer = ring.GetComponent<MeshRenderer>(),
                    Active = false
                });
            }
        }

        public void SpawnImpactBurst(Vector3 worldPos, ArenaImpactKind kind)
        {
            if (_vfxRoot == null) return;
            EnsureImpactBurstPool();
            if (_impactBurstPool.Count == 0) return;

            var burst = _impactBurstPool[_nextImpactPoolCursor % _impactBurstPool.Count];
            _nextImpactPoolCursor = (_nextImpactPoolCursor + 1) % _impactBurstPool.Count;

            burst.Kind = kind;
            burst.Elapsed = 0f;
            burst.Duration = kind == ArenaImpactKind.Kill
                ? 1.15f
                : (kind == ArenaImpactKind.SectionCrit ? 0.68f : (kind == ArenaImpactKind.Hit ? 0.46f : 0.40f));
            burst.Active = true;
            LastImpactKind = kind;

            if (burst.Root != null)
            {
                burst.Root.transform.position = worldPos;
                burst.Root.SetActive(true);
            }

            Color coreCol;
            Color ringCol;
            string key;
            switch (kind)
            {
                case ArenaImpactKind.Kill:
                    coreCol = new Color(1.0f, 0.28f, 0.14f);
                    ringCol = new Color(1.0f, 0.56f, 0.18f, 0.65f);
                    key = "ArenaImpactKill";
                    break;
                case ArenaImpactKind.SectionCrit:
                    coreCol = new Color(1.0f, 0.64f, 0.14f);
                    ringCol = new Color(1.0f, 0.80f, 0.22f, 0.58f);
                    key = "ArenaImpactCrit";
                    break;
                case ArenaImpactKind.Miss:
                    coreCol = new Color(0.66f, 0.62f, 0.54f);
                    ringCol = new Color(0.72f, 0.68f, 0.60f, 0.36f);
                    key = "ArenaImpactMiss";
                    break;
                default:
                    coreCol = new Color(1.0f, 0.82f, 0.28f);
                    ringCol = new Color(1.0f, 0.88f, 0.40f, 0.50f);
                    key = "ArenaImpactHit";
                    break;
            }

            if (burst.CoreRenderer != null)
                burst.CoreRenderer.sharedMaterial = UrpMaterialFactory.GetEmissive(key + "_Core", coreCol, coreCol * (kind == ArenaImpactKind.Miss ? 1.0f : 3.2f));
            if (burst.RingRenderer != null)
                burst.RingRenderer.sharedMaterial = UrpMaterialFactory.GetHologramUnlit(key + "_Ring", ringCol);

            if (burst.CoreSphere != null)
                burst.CoreSphere.localScale = Vector3.one * (kind == ArenaImpactKind.Kill ? 2.4f : 1.1f);
            if (burst.ShockRing != null)
                burst.ShockRing.localScale = new Vector3(1.5f, 0.09f, 1.5f);

            RecountActivePooledVfx();
        }

        private void EnsureWorldPopupPool()
        {
            if (_vfxRoot == null || _worldPopupPool.Count >= 10) return;
            for (int i = _worldPopupPool.Count; i < 10; i++)
            {
                var go = new GameObject($"WorldCombatPopup_{i}");
                go.transform.SetParent(_vfxRoot, false);
                var tmp = go.AddComponent<TextMeshPro>();
                tmp.fontSize = 10f;
                tmp.fontStyle = FontStyles.Bold;
                tmp.alignment = TextAlignmentOptions.Center;
                tmp.text = string.Empty;
                go.AddComponent<WorldBillboard>();
                go.SetActive(false);

                _worldPopupPool.Add(new PooledWorldPopup
                {
                    Root = go,
                    Label = tmp,
                    Active = false
                });
            }
        }

        public void SpawnWorldCombatPopup(Vector3 worldPos, string text, Color color, float scale = 1.0f)
        {
            if (!ShowArenaCombatPopups || _vfxRoot == null || string.IsNullOrWhiteSpace(text)) return;
            EnsureWorldPopupPool();
            if (_worldPopupPool.Count == 0) return;

            var pop = _worldPopupPool[_nextPopupPoolCursor % _worldPopupPool.Count];
            _nextPopupPoolCursor = (_nextPopupPoolCursor + 1) % _worldPopupPool.Count;

            pop.BasePos = worldPos;
            pop.BaseScale = Mathf.Clamp(scale, 0.7f, 1.6f);
            pop.Elapsed = 0f;
            pop.Duration = 1.35f;
            pop.Active = true;
            LastWorldPopupText = text;

            if (pop.Label != null)
            {
                pop.Label.text = text;
                pop.Label.color = color;
            }
            if (pop.Root != null)
            {
                pop.Root.transform.position = worldPos;
                pop.Root.transform.localScale = Vector3.one * pop.BaseScale;
                pop.Root.SetActive(true);
            }

            RecountActivePooledVfx();
        }

        private void ClearActiveTracers()
        {
            for (int i = _activeTracers.Count - 1; i >= 0; i--)
            {
                var tr = _activeTracers[i];
                DestroyTracerObject(tr.Line != null ? tr.Line.gameObject : null);
                DestroyTracerObject(tr.ProjectileBolt != null ? tr.ProjectileBolt.gameObject : null);
                DestroyTracerObject(tr.ImpactFlash != null ? tr.ImpactFlash.gameObject : null);
                DestroyTracerObject(tr.ShockwaveRing != null ? tr.ShockwaveRing.gameObject : null);
            }
            _activeTracers.Clear();
            _radarPulseScale = -1f;
            if (_radarPulseRing != null)
                _radarPulseRing.gameObject.SetActive(false);
        }

        private void DeactivatePooledImpactsAndPopups()
        {
            for (int i = 0; i < _impactBurstPool.Count; i++)
            {
                _impactBurstPool[i].Active = false;
                if (_impactBurstPool[i].Root != null)
                    _impactBurstPool[i].Root.SetActive(false);
            }
            for (int i = 0; i < _worldPopupPool.Count; i++)
            {
                _worldPopupPool[i].Active = false;
                if (_worldPopupPool[i].Root != null)
                    _worldPopupPool[i].Root.SetActive(false);
            }
            ActiveImpactBurstCount = 0;
            ActiveWorldPopupCount = 0;
        }

        private void StepPooledImpactsAndPopups(float dt)
        {
            int activeImpacts = 0;
            for (int i = 0; i < _impactBurstPool.Count; i++)
            {
                var b = _impactBurstPool[i];
                if (!b.Active) continue;
                b.Elapsed += dt;
                if (b.Elapsed >= b.Duration)
                {
                    b.Active = false;
                    if (b.Root != null) b.Root.SetActive(false);
                    continue;
                }
                activeImpacts++;
                float u = Mathf.Clamp01(b.Elapsed / Mathf.Max(0.01f, b.Duration));
                float coreMax = b.Kind == ArenaImpactKind.Kill ? 6.8f
                    : (b.Kind == ArenaImpactKind.SectionCrit ? 4.2f : (b.Kind == ArenaImpactKind.Hit ? 2.8f : 2.2f));
                float ringMax = b.Kind == ArenaImpactKind.Kill ? 19.0f
                    : (b.Kind == ArenaImpactKind.SectionCrit ? 11.5f : (b.Kind == ArenaImpactKind.Hit ? 7.5f : 5.0f));

                float coreEnv = u < 0.25f ? Mathf.Lerp(0.45f, 1.0f, u / 0.25f) : Mathf.Lerp(1.0f, 0.12f, (u - 0.25f) / 0.75f);
                if (b.CoreSphere != null)
                    b.CoreSphere.localScale = Vector3.one * (coreMax * coreEnv);
                if (b.ShockRing != null)
                {
                    float ringDia = Mathf.Lerp(1.4f, ringMax, u);
                    b.ShockRing.localScale = new Vector3(ringDia, 0.08f * (1f - u * 0.6f), ringDia);
                }
            }
            ActiveImpactBurstCount = activeImpacts;

            int activePopups = 0;
            for (int i = 0; i < _worldPopupPool.Count; i++)
            {
                var p = _worldPopupPool[i];
                if (!p.Active) continue;
                p.Elapsed += dt;
                if (p.Elapsed >= p.Duration)
                {
                    p.Active = false;
                    if (p.Root != null) p.Root.SetActive(false);
                    continue;
                }
                activePopups++;
                float u = Mathf.Clamp01(p.Elapsed / Mathf.Max(0.01f, p.Duration));
                if (p.Root != null)
                {
                    p.Root.transform.position = p.BasePos + Vector3.up * (u * 5.2f);
                    float popScale = p.BaseScale * (u < 0.15f ? Mathf.Lerp(0.75f, 1.15f, u / 0.15f) : Mathf.Lerp(1.15f, 0.90f, (u - 0.15f) / 0.85f));
                    p.Root.transform.localScale = Vector3.one * popScale;
                }
            }
            ActiveWorldPopupCount = activePopups;
        }

        private void RecountActivePooledVfx()
        {
            int imp = 0;
            for (int i = 0; i < _impactBurstPool.Count; i++)
                if (_impactBurstPool[i].Active) imp++;
            ActiveImpactBurstCount = imp;

            int pop = 0;
            for (int i = 0; i < _worldPopupPool.Count; i++)
                if (_worldPopupPool[i].Active) pop++;
            ActiveWorldPopupCount = pop;
        }

        private static void DestroyTracerObject(GameObject go)
        {
            if (go == null) return;
            if (Application.isPlaying) Destroy(go);
            else DestroyImmediate(go);
        }
    }
}
