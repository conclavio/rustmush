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
    /// <summary>What is drawn on the ground: machines, rings, beacons, tracers and the words over them.</summary>
    public sealed partial class OocArenaController
    {
        public int ActiveShotTracerCount => _activeTracers.Count;
        public Vector3 LastShotTracerStartWorldForTests { get; private set; }
        public bool IsMuzzleFlashActive => _playerMuzzleFlash != null && _playerMuzzleFlash.gameObject.activeSelf;
        public bool IsLockedTargetGroundRingVisible => _lockedTargetGroundRing != null && _lockedTargetGroundRing.enabled;
        public bool IsDriveWaypointBeaconVisible => _driveWaypointRoot != null && _driveWaypointRoot.gameObject.activeSelf;
        public bool IsDriveCourseLineVisible => _driveCourseLine != null && _driveCourseLine.enabled;
        public Color LastTurretAimLineColorForTests => _playerTurretAimLine != null ? _playerTurretAimLine.startColor : Color.clear;
        public Color LastArenaLockBeamColorForTests => _arenaLockBeam != null ? _arenaLockBeam.startColor : Color.clear;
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
        public bool IsDynamicObjectiveRingVisible => _dynamicObjectiveRoot != null && _dynamicObjectiveRoot.gameObject.activeSelf;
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
        private LineRenderer _weaponEnvelopeRing;
        private LineRenderer _ecmJammerRing;
        private LineRenderer _arenaLockBeam;
        private LineRenderer _lockedTargetGroundRing;
        private Transform _driveWaypointRoot;
        private TextMeshPro _driveWaypointLabel;
        private LineRenderer _driveCourseLine;
        private LineRenderer _playerHeadingLine;
        private LineRenderer _playerTurretAimLine;
        private LineRenderer _arenaPerimeterLine;
        private Light _arenaSunLight;

        public bool IsArenaLockBeamActive => _arenaLockBeam != null && _arenaLockBeam.enabled;
        public bool IsArenaRangeRingVisible => _arenaRangeRing != null && _arenaRangeRing.enabled;
        public bool IsWeaponEnvelopeRingVisible => _weaponEnvelopeRing != null && _weaponEnvelopeRing.enabled;
        public Color WeaponEnvelopeRingColorForTests => _weaponEnvelopeRing != null ? _weaponEnvelopeRing.startColor : Color.clear;
        public bool IsEcmJammerRingVisible => _ecmJammerRing != null && _ecmJammerRing.enabled;
        public bool IsPlayerHeadingLineVisible => _playerHeadingLine != null && _playerHeadingLine.enabled;
        public bool IsPlayerTurretAimLineVisible => _playerTurretAimLine != null && _playerTurretAimLine.enabled;
        public float LastTurretAimLineYawDeg { get; private set; }
        public string ActiveHoldZoneVisualOwner { get; private set; } = "NEUTRAL";
        public int ActiveImpactBurstCount { get; private set; }
        public int ActiveWorldPopupCount { get; private set; }
        public string LastWorldPopupText { get; private set; } = string.Empty;
        public ArenaImpactKind LastImpactKind { get; private set; }

        public string GetContactNameplateTextForTests(string designator)
        {
            if (TryGetContactRig(designator, out var rig) && rig?.Billboard?.NameplateText != null)
                return rig.Billboard.NameplateText.text;
            return string.Empty;
        }

        public float GetContactHealthBarFillFracForTests(string designator)
        {
            return TryGetContactRig(designator, out var rig) && rig != null ? rig.CurrentHealthBarFillFrac : -1f;
        }

        public bool IsContactHealthBarVisibleForTests(string designator)
        {
            return TryGetContactRig(designator, out var rig) && rig != null && rig.IsHealthBarVisible;
        }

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
                pillar.GetComponent<MeshRenderer>().sharedMaterial = UrpMaterialFactory.GetHologramUnlit($"SpotBeam_{sp.Letter}", new Color(col.r, col.g, col.b, 0.42f));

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
                    Label = tmp
                });
            }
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
            _desiredLiveHeadingDeg = State.HeadingDeg;
        }

        private void SyncLiveContact3DRig(ArenaContactState cs)
        {
            if (_unitsRoot == null || TerrainGrid == null) return;
            Vector3 localPos = TerrainGrid.SiteCellToLocalPos(cs.CellX, cs.CellY, 0f);
            Vector3 worldPos = ArenaStageOrigin + localPos;

            string safeDesig = MushProtocol.EscapeUnityRichText(cs.Designator);
            string safeClass = MushProtocol.EscapeUnityRichText(cs.ClassLabel);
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
            if (rig.Billboard?.NameplateText != null)
            {
                bool locked = string.Equals(State.LockedDesignator, cs.Designator, StringComparison.OrdinalIgnoreCase);
                string lockMark = locked
                    ? (isFriendly
                        ? "<color=#66CCFF>>> ALLY LOCK <<</color>\n"
                        : (isNeutral ? "<color=#B0D4EA>>> NEUTRAL LOCK <<</color>\n" : "<color=#FFEE44>>> LOCKED <<</color>\n"))
                    : string.Empty;
                var sb = new System.Text.StringBuilder(72);
                sb.Append(lockMark).Append(safeDesig).Append(" [").Append(safeClass).Append("] ").Append((int)cs.RangeM).Append('m');
                if (cs.IsWreck)
                {
                    sb.Append(" <color=#FF6666>[WRECK]</color>");
                }
                else
                {
                    if (!isNonHostile && cs.HitOddsPct > 0)
                    {
                        string oddsHex = cs.HitOddsPct >= 70 ? "#55FF88" : (cs.HitOddsPct >= 40 ? "#FFCC44" : "#FF6655");
                        sb.Append(" · <color=").Append(oddsHex).Append('>').Append(cs.HitOddsPct).Append("%</color>");
                    }
                    if (!string.IsNullOrEmpty(cs.Aspect))
                    {
                        string aspUp = MushProtocol.EscapeUnityRichText(cs.Aspect.Replace("_", " ").Trim().ToUpperInvariant());
                        if (!isNonHostile && string.Equals(cs.Aspect, "rear", StringComparison.OrdinalIgnoreCase))
                            sb.Append(" · <color=#FFDD55>").Append(aspUp).Append("</color>");
                        else
                            sb.Append(" · ").Append(aspUp);
                    }
                    string hw = (cs.HealthWord ?? string.Empty).Trim().ToLowerInvariant();
                    if (hw == "crippled" || hw == "critical")
                        sb.Append(" <color=#FF5544>[CRIT]</color>");
                    else if (hw == "scarred" || hw == "damaged")
                        sb.Append(" <color=#FFAA44>[SCAR]</color>");
                    if (cs.Moving)
                        sb.Append(" <color=#66DDFF>▶</color>");
                }
                rig.Billboard.NameplateText.text = sb.ToString();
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
            PlayerRig.SetHealthBarFraction((minArmor + State.InternalsPct) / 200f, visible: !State.IsWreck);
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
            if (_dynamicObjectiveRoot.gameObject.activeSelf != show)
                _dynamicObjectiveRoot.gameObject.SetActive(show);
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
                if (_arenaLockBeam != null) _arenaLockBeam.enabled = false;
                if (_lockedTargetGroundRing != null) _lockedTargetGroundRing.enabled = false;
                if (_driveWaypointRoot != null) _driveWaypointRoot.gameObject.SetActive(false);
                if (_driveCourseLine != null) _driveCourseLine.enabled = false;
                if (_playerHeadingLine != null) _playerHeadingLine.enabled = false;
                if (_playerTurretAimLine != null) _playerTurretAimLine.enabled = false;
                if (_weaponEnvelopeRing != null) _weaponEnvelopeRing.enabled = false;
                if (_ecmJammerRing != null) _ecmJammerRing.enabled = false;
                return;
            }

            Vector3 ownPos = PlayerRig.Root.transform.position;
            SyncKeySpotBeaconsAndHoldZoneTint(ownPos);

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

            if (_playerTurretAimLine != null)
            {
                if (!ShowArenaTacticalRings || IsUnarmedHull)
                {
                    _playerTurretAimLine.enabled = false;
                }
                else
                {
                    float aimYawDeg = PlayerRig.TurretPivot != null
                        ? PlayerRig.TurretPivot.eulerAngles.y
                        : PlayerRig.Root.transform.eulerAngles.y;
                    LastTurretAimLineYawDeg = ((aimYawDeg % 360f) + 360f) % 360f;
                    float aimRad = aimYawDeg * Mathf.Deg2Rad;
                    Vector3 aimFwd = new Vector3(Mathf.Sin(aimRad), 0f, Mathf.Cos(aimRad));
                    ArenaContactState aimLockedCt = null;
                    bool hasLiveAimLock = TryGetLockedContact(out aimLockedCt) && !aimLockedCt.IsWreck;
                    bool aimLockedFriendly = hasLiveAimLock && TacSimGroundCombatTactics.IsFriendlyContact(aimLockedCt);
                    bool aimLockedNeutral = hasLiveAimLock && !aimLockedFriendly && TacSimGroundCombatTactics.IsNeutralContact(aimLockedCt);
                    Color aimCol = aimLockedFriendly
                        ? new Color(0.38f, 0.80f, 1.0f, 0.68f)
                        : (aimLockedNeutral
                            ? new Color(0.68f, 0.84f, 0.94f, 0.64f)
                            : (hasLiveAimLock
                                ? new Color(1.0f, 0.44f, 0.22f, 0.72f)
                                : new Color(1.0f, 0.82f, 0.28f, 0.56f)));
                    _playerTurretAimLine.sharedMaterial = UrpMaterialFactory.GetHologramUnlit(
                        aimLockedFriendly ? "ArenaTurretAimAllyMat" : (aimLockedNeutral ? "ArenaTurretAimNeutralMat" : "ArenaTurretAimMat"),
                        aimLockedFriendly
                            ? new Color(0.38f, 0.80f, 1.0f, 0.68f)
                            : (aimLockedNeutral ? new Color(0.68f, 0.84f, 0.94f, 0.64f) : new Color(1.0f, 0.80f, 0.26f, 0.68f)));
                    _playerTurretAimLine.startColor = aimCol;
                    _playerTurretAimLine.endColor = aimCol;
                    const int AimPts = 10;
                    _playerTurretAimLine.positionCount = AimPts;
                    for (int i = 0; i < AimPts; i++)
                    {
                        float dist = Mathf.Lerp(3.8f, 34.0f, i / (float)(AimPts - 1));
                        float wx = ownPos.x + aimFwd.x * dist;
                        float wz = ownPos.z + aimFwd.z * dist;
                        float wy = ArenaStageOrigin.y + TerrainGrid.SampleElevationMeters(wx - ArenaStageOrigin.x, wz - ArenaStageOrigin.z) + 0.72f;
                        _playerTurretAimLine.SetPosition(i, new Vector3(wx, wy, wz));
                    }
                    _playerTurretAimLine.enabled = true;
                }
            }

            if (_arenaRangeRing != null)
            {
                if (!ShowArenaTacticalRings)
                {
                    _arenaRangeRing.enabled = false;
                }
                else
                {
                    const int Segs = 40;
                    float rangeRadiusM = Mathf.Clamp(State.SightMeters > 10f ? State.SightMeters : 120f, 24f, 450f);
                    Color ringCol = string.Equals(State.Scope, "hostile", StringComparison.OrdinalIgnoreCase)
                        ? new Color(1.0f, 0.34f, 0.24f, 0.42f)
                        : (string.Equals(State.Scope, "unidentified", StringComparison.OrdinalIgnoreCase)
                            ? new Color(1.0f, 0.78f, 0.24f, 0.38f)
                            : new Color(0.24f, 0.86f, 0.96f, 0.32f));
                    _arenaRangeRing.startColor = ringCol;
                    _arenaRangeRing.endColor = ringCol;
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

            if (_weaponEnvelopeRing != null)
            {
                var ringWpn = TacSimGroundCombatTactics.PickActiveDisplayWeapon(State.Weapons);
                if (ringWpn == null || ringWpn.MaxRangeM <= 15f)
                {
                    if (TryGetPrimaryWeaponGunnery(out var fallbackWpn) && fallbackWpn.MaxRangeM > 15f)
                        ringWpn = fallbackWpn;
                }
                if (ShowArenaTacticalRings && !IsUnarmedHull && ringWpn != null && ringWpn.MaxRangeM > 15f)
                {
                    const int WpnSegs = 40;
                    float wpnRadiusM = Mathf.Clamp(ringWpn.MaxRangeM, 18f, 520f);
                    bool ringDry = ringWpn.RoundsMax > 0 && ringWpn.Rounds <= 0;
                    Color wCol = (ringDry || State.Overheated)
                        ? new Color(0.94f, 0.28f, 0.24f, 0.24f)
                        : (IsPowerNotOnline
                            ? new Color(0.95f, 0.72f, 0.24f, 0.22f)
                            : (ringWpn.Ready
                                ? new Color(0.45f, 0.94f, 0.56f, 0.30f)
                                : new Color(0.95f, 0.78f, 0.28f, 0.24f)));
                    _weaponEnvelopeRing.startColor = wCol;
                    _weaponEnvelopeRing.endColor = wCol;
                    _weaponEnvelopeRing.positionCount = WpnSegs;
                    for (int i = 0; i < WpnSegs; i++)
                    {
                        float ang = (i / (float)WpnSegs) * Mathf.PI * 2f;
                        float wx = ownPos.x + Mathf.Cos(ang) * wpnRadiusM;
                        float wz = ownPos.z + Mathf.Sin(ang) * wpnRadiusM;
                        float wy = ArenaStageOrigin.y + TerrainGrid.SampleElevationMeters(wx - ArenaStageOrigin.x, wz - ArenaStageOrigin.z) + 0.50f;
                        _weaponEnvelopeRing.SetPosition(i, new Vector3(wx, wy, wz));
                    }
                    _weaponEnvelopeRing.enabled = true;
                }
                else
                {
                    _weaponEnvelopeRing.enabled = false;
                }
            }

            if (_ecmJammerRing != null)
            {
                if (ShowArenaTacticalRings && !IsPowerNotOnline && State.IsEcmJammingActive)
                {
                    const int EcmSegs = 36;
                    float pulse = 1.0f + 0.03f * Mathf.Sin(Time.unscaledTime * 4.5f);
                    float ecmRadiusM = Mathf.Clamp(State.EcmRadiusMeters, 20f, 500f) * pulse;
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

            bool lockedIsFriendly = hasLiveLock && TacSimGroundCombatTactics.IsFriendlyContact(lockedCt);
            bool lockedIsNeutral = hasLiveLock && !lockedIsFriendly && TacSimGroundCombatTactics.IsNeutralContact(lockedCt);

            if (_arenaLockBeam != null)
            {
                if (hasLiveLock && !IsPowerNotOnline && !IsUnarmedHull && !AreAllArenaWeaponsDry())
                {
                    Color beamCol = lockedIsFriendly
                        ? (CurrentTerrainIntel.IsLineOfSightObstructed
                            ? new Color(0.36f, 0.74f, 0.92f, 0.44f)
                            : new Color(0.36f, 0.82f, 1.0f, 0.72f))
                        : (lockedIsNeutral
                            ? (CurrentTerrainIntel.IsLineOfSightObstructed
                                ? new Color(0.60f, 0.74f, 0.84f, 0.44f)
                                : new Color(0.68f, 0.84f, 0.94f, 0.68f))
                            : (CurrentTerrainIntel.IsLineOfSightObstructed
                                ? new Color(1.0f, 0.72f, 0.20f, 0.42f)
                                : new Color(1.0f, 0.30f, 0.20f, 0.72f)));
                    _arenaLockBeam.sharedMaterial = UrpMaterialFactory.GetHologramUnlit(
                        lockedIsFriendly ? "ArenaLockBeamAllyMat" : (lockedIsNeutral ? "ArenaLockBeamNeutralMat" : "ArenaLockBeamMat"),
                        lockedIsFriendly
                            ? new Color(0.36f, 0.82f, 1.0f, 0.68f)
                            : (lockedIsNeutral ? new Color(0.68f, 0.84f, 0.94f, 0.66f) : new Color(1.0f, 0.32f, 0.20f, 0.65f)));
                    _arenaLockBeam.startColor = beamCol;
                    _arenaLockBeam.endColor = beamCol;
                    _arenaLockBeam.SetPosition(0, ownPos + Vector3.up * 2.4f);
                    _arenaLockBeam.SetPosition(1, targetPos);
                    _arenaLockBeam.enabled = true;
                }
                else
                {
                    _arenaLockBeam.enabled = false;
                }
            }

            if (_lockedTargetGroundRing != null)
            {
                if (hasLiveLock)
                {
                    Color ringCol = lockedIsFriendly
                        ? new Color(0.36f, 0.82f, 1.0f, 0.85f)
                        : (lockedIsNeutral
                            ? new Color(0.68f, 0.84f, 0.94f, 0.82f)
                            : new Color(1.0f, 0.72f, 0.18f, 0.82f));
                    _lockedTargetGroundRing.sharedMaterial = UrpMaterialFactory.GetHologramUnlit(
                        lockedIsFriendly ? "ArenaLockGroundRingAllyMat" : (lockedIsNeutral ? "ArenaLockGroundRingNeutralMat" : "ArenaLockGroundRingMat"),
                        ringCol);
                    _lockedTargetGroundRing.startColor = ringCol;
                    _lockedTargetGroundRing.endColor = ringCol;
                    const int LockSegs = 28;
                    float pulse = 5.6f + Mathf.Sin(Time.unscaledTime * 5.2f) * 0.65f;
                    float rotOff = Time.unscaledTime * 1.4f;
                    _lockedTargetGroundRing.positionCount = LockSegs;
                    for (int i = 0; i < LockSegs; i++)
                    {
                        float ang = rotOff + (i / (float)LockSegs) * Mathf.PI * 2f;
                        float wx = targetPos.x + Mathf.Cos(ang) * pulse;
                        float wz = targetPos.z + Mathf.Sin(ang) * pulse;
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
                bool showWp = State.HasDriveWaypoint && !State.Immobile && !IsPowerNotOnline;
                if (showWp)
                {
                    Vector3 wpLocal = TerrainGrid.SiteCellToLocalPos(State.DriveWaypointCellX, State.DriveWaypointCellY, 0f);
                    Vector3 wpWorld = ArenaStageOrigin + wpLocal;
                    Vector2 flatDelta = new Vector2(wpWorld.x - ownPos.x, wpWorld.z - ownPos.z);
                    if (flatDelta.magnitude < 14f && string.IsNullOrEmpty(State.MotorGoal))
                    {
                        State.HasDriveWaypoint = false;
                        showWp = false;
                    }
                    else
                    {
                        _driveWaypointRoot.position = wpWorld;
                        if (_driveWaypointLabel != null)
                            _driveWaypointLabel.text = !string.IsNullOrEmpty(State.DriveWaypointLabel)
                                ? $"WAYPOINT {State.DriveWaypointLabel}"
                                : "DRIVE WAYPOINT";
                        const int CoursePts = 12;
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

        private void SyncKeySpotBeaconsAndHoldZoneTint(Vector3 ownPos)
        {
            if (TerrainGrid == null || State == null) return;

            // The server sends no score. The zone takes the color of the units that this pilot sees in it.
            Vector3 holdCenterWorld = ArenaStageOrigin + TerrainGrid.SiteCellToLocalPos(State.ObjectiveCellX, State.ObjectiveCellY, 0f);
            float holdRadiusM = Mathf.Max(15f, State.ObjectiveRadiusCells * TerrainGrid.CellSizeM);

            string owner = "NEUTRAL";
            if (State.HasDynamicObjective)
            {
                int redIn = 0;
                int blueIn = 0;
                float rSq = holdRadiusM * holdRadiusM;

                if (!State.IsWreck)
                {
                    float odx = ownPos.x - holdCenterWorld.x;
                    float odz = ownPos.z - holdCenterWorld.z;
                    if (odx * odx + odz * odz <= rSq)
                    {
                        if (string.Equals(State.Party, "R", StringComparison.OrdinalIgnoreCase)) redIn++;
                        else if (string.Equals(State.Party, "B", StringComparison.OrdinalIgnoreCase)) blueIn++;
                    }
                }

                for (int i = 0; i < State.Contacts.Count; i++)
                {
                    var ct = State.Contacts[i];
                    if (ct.IsWreck || ct.CellX < 0) continue;
                    Vector3 ctWorld = ArenaStageOrigin + TerrainGrid.SiteCellToLocalPos(ct.CellX, ct.CellY, 0f);
                    float cdx = ctWorld.x - holdCenterWorld.x;
                    float cdz = ctWorld.z - holdCenterWorld.z;
                    if (cdx * cdx + cdz * cdz <= rSq)
                    {
                        if (string.Equals(ct.Party, "R", StringComparison.OrdinalIgnoreCase)) redIn++;
                        else if (string.Equals(ct.Party, "B", StringComparison.OrdinalIgnoreCase)) blueIn++;
                    }
                }

                if (redIn > 0 && blueIn > 0) owner = "CONTESTED";
                else if (redIn > 0) owner = "RED";
                else if (blueIn > 0) owner = "BLUE";
            }

            PaintHoldZone(owner);

            string ownerSuffix = owner != "NEUTRAL" ? $" [{owner}]" : string.Empty;

            for (int i = 0; i < _keySpotBeacons.Count; i++)
            {
                var b = _keySpotBeacons[i];
                float dx = b.WorldPos.x - ownPos.x;
                float dz = b.WorldPos.z - ownPos.z;
                int distM = Mathf.RoundToInt(Mathf.Sqrt(dx * dx + dz * dz));

                if (b.Label != null)
                {
                    b.Label.text = $"[{b.Letter}] {b.DisplayName} · {distM}m";
                }
            }

            if (State.HasDynamicObjective && _dynamicObjectiveRoot != null && _dynamicObjectiveRoot.gameObject.activeSelf)
            {
                float dx = holdCenterWorld.x - ownPos.x;
                float dz = holdCenterWorld.z - ownPos.z;
                int distM = Mathf.RoundToInt(Mathf.Sqrt(dx * dx + dz * dz));
                if (_dynamicObjectiveLabel != null)
                {
                    string baseTxt = !string.IsNullOrEmpty(State.ObjectiveLetter)
                        ? $"[{State.ObjectiveLetter}] HOLD ZONE"
                        : "HOLD OBJECTIVE";
                    _dynamicObjectiveLabel.text = $"{baseTxt} · {distM}m{ownerSuffix}";
                }
            }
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
