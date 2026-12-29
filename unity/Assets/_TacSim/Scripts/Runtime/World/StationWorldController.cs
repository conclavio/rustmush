using System;
using System.Collections.Generic;
using TacSim.Character;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TMPro;
using UnityEngine;

namespace TacSim.World
{
    /// <summary>
    /// Builds and drives the 3-deck Ceres Freeport 3D station directly from
    /// crates/tacsim/content/atlas/neighborhood.ceres_freeport.json, including seamless doorway/stair
    /// ExitPortalTriggers, the floodlit Visiting Berth Gallery overlooking docked hulls,
    /// world-space boards, and Ida Faber NPC cast spawners.
    /// </summary>
    public sealed partial class StationWorldController : MonoBehaviour
    {
        public TacSimAssetCatalog Catalog;
        public AtlasNeighborhoodPack Pack { get; private set; }
        public string LoadedPackId { get; private set; } = string.Empty;
        public string ActiveRoomEntryId { get; private set; } = "room.c03_arrivals";

        public event Action<WorldInteractable> OnInteractableTriggered;
        public event Action<ExitPortalTrigger, string, string> OnPortalCrossed;

        private readonly Dictionary<string, Transform> _roomRoots = new Dictionary<string, Transform>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<Light>> _roomLights = new Dictionary<string, List<Light>>(StringComparer.Ordinal);
        private readonly Dictionary<string, TextMeshPro> _roomBoards = new Dictionary<string, TextMeshPro>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> _roomBoardLines = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, GameObject> _spawnedActors = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private readonly Dictionary<string, CharacterVisualSpawner> _actorSpawners = new Dictionary<string, CharacterVisualSpawner>(StringComparer.Ordinal);
        private readonly Dictionary<string, TacSimAvatarProfile> _remotePlayerAvatars = new Dictionary<string, TacSimAvatarProfile>(StringComparer.Ordinal);
        public Transform PlayerTransform { get; set; }

        /// <summary>
        /// Wave 198: Triggers a procedural upper-body gesture (`Talk`, `Wave`, `Interact`, `Salute`)
        /// on a spawned station NPC or remote player avatar by dbref id or display name.
        /// </summary>
        public bool TriggerActorEmote(string actorIdOrName, CharacterEmoteKind kind, float durationSec = 2.2f)
        {
            if (string.IsNullOrWhiteSpace(actorIdOrName) || kind == CharacterEmoteKind.None)
                return false;
            if (_actorSpawners.TryGetValue(actorIdOrName, out var direct) && direct != null)
            {
                direct.TriggerEmote(kind, durationSec);
                return true;
            }
            foreach (var kv in _actorDisplayNames)
            {
                if (string.Equals(kv.Value, actorIdOrName, StringComparison.OrdinalIgnoreCase) &&
                    _actorSpawners.TryGetValue(kv.Key, out var sp) && sp != null)
                {
                    sp.TriggerEmote(kind, durationSec);
                    return true;
                }
            }
            return false;
        }
        private readonly Dictionary<string, string> _actorDisplayNames = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, Vector3> _actorTargetPositions = new Dictionary<string, Vector3>(StringComparer.Ordinal);
        private readonly Dictionary<string, WorldBillboard> _actorBillboards = new Dictionary<string, WorldBillboard>(StringComparer.Ordinal);
        private readonly Dictionary<string, TextMeshPro> _actorQuestMarkers = new Dictionary<string, TextMeshPro>(StringComparer.Ordinal);
        private readonly Dictionary<string, MushNpcQuestMarker> _actorQuestMarkerStates = new Dictionary<string, MushNpcQuestMarker>(StringComparer.Ordinal);
        private IReadOnlyList<MushNpcQuestMarker> _lastQuestMarkers;
        private bool _step6RigRecoveryBlocked;
        private readonly List<TacSimDockedHullRef> _lastBerthTradeHulls = new List<TacSimDockedHullRef>();
        private bool _hasAuthoritativeBerthHulls;
        /// <summary>The room that each figure stands in, and the door it walks through first when it changed rooms.</summary>
        private readonly Dictionary<string, string> _actorRooms = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, Vector3> _actorVia = new Dictionary<string, Vector3>(StringComparer.Ordinal);

        /// <summary>Who is in the rooms beside the player's own. Their figures stand there, and nothing can be done with them.</summary>
        public IReadOnlyList<MushRoomView> NextPeople { get; set; } = Array.Empty<MushRoomView>();

        public int ActiveQuestMarkerCount => _actorQuestMarkers.Count;

        public MushNpcQuestMarker GetNpcQuestMarker(string npcId)
        {
            if (string.IsNullOrEmpty(npcId)) return null;
            return _actorQuestMarkerStates.TryGetValue(npcId, out var m) ? m : null;
        }

        public string GetNpcQuestMarkerText(string npcId)
        {
            if (string.IsNullOrEmpty(npcId)) return string.Empty;
            return _actorQuestMarkers.TryGetValue(npcId, out var tmp) && tmp != null ? (tmp.text ?? string.Empty) : string.Empty;
        }

        public Color GetNpcQuestMarkerColor(string npcId)
        {
            if (string.IsNullOrEmpty(npcId)) return Color.clear;
            return _actorQuestMarkers.TryGetValue(npcId, out var tmp) && tmp != null ? tmp.color : Color.clear;
        }

        public string GetNpcPromptTitle(string npcId)
        {
            if (string.IsNullOrEmpty(npcId)) return string.Empty;
            if (!_spawnedActors.TryGetValue(npcId, out var go) || go == null) return string.Empty;
            var wi = go.GetComponent<WorldInteractable>();
            return wi != null ? (wi.promptTitle ?? string.Empty) : string.Empty;
        }

        private sealed class ExteriorPortShuttle
        {
            public Transform Root;
            public float StartX;
            public float EndX;
            public float BaseY;
            public float BaseZ;
            public float SpeedMps;
            public float PhaseOffset;
        }

        private Transform _actorsContainer;
        private Transform _dockedShipVisual;
        private readonly List<(Transform tr, float baseY)> _berthDrones = new List<(Transform, float)>();
        private readonly List<ExteriorPortShuttle> _exteriorTraffic = new List<ExteriorPortShuttle>();
        private readonly List<Transform> _viewPlanets = new List<Transform>();
        private readonly List<TextMeshPro> _cradleHullSigns = new List<TextMeshPro>();
        private readonly List<GameObject> _cradleHullObjects = new List<GameObject>();
        private WorldInteractable _airlockBoardInteractable;
        private string _builtGeometrySignature;

        public readonly struct StationCounterFootprint
        {
            public readonly string RoomId;
            public readonly float CenterAtlasX;
            public readonly float CenterAtlasY;
            public readonly float HalfWidthX;
            public readonly float HalfDepthY;
            public readonly float TopWorldY;

            public StationCounterFootprint(string roomId, float cx, float cy, float halfW, float halfD, float topY)
            {
                RoomId = roomId;
                CenterAtlasX = cx;
                CenterAtlasY = cy;
                HalfWidthX = halfW;
                HalfDepthY = halfD;
                TopWorldY = topY;
            }
        }

        private readonly Dictionary<string, StationCounterFootprint> _roomCounters = new Dictionary<string, StationCounterFootprint>(StringComparer.Ordinal);
        /// <summary>The boxes of a counter from west to east, each with its shop, or null for the room's own desk. Only of a counter that has several.</summary>
        private readonly Dictionary<string, List<(string Shop, float CenterAtlasX)>> _counterParts = new Dictionary<string, List<(string Shop, float CenterAtlasX)>>(StringComparer.Ordinal);
        private string _questDeskRoom = string.Empty;
        private string _questDeskGood = string.Empty;
        private GameObject _questDeskMark;
        private readonly List<(int floor, float yWall, float centerX, AtlasExitDef exit)> _builtHorizontalDoors = new List<(int, float, float, AtlasExitDef)>();
        private readonly List<(int floor, float xWall, float centerY, AtlasExitDef exit)> _builtVerticalDoors = new List<(int, float, float, AtlasExitDef)>();
        private readonly List<AtlasExitDef> _builtStairs = new List<AtlasExitDef>();

        public bool TryGetRoomCounterFootprint(string roomId, out StationCounterFootprint footprint)
        {
            if (string.IsNullOrEmpty(roomId))
            {
                footprint = default;
                return false;
            }
            return _roomCounters.TryGetValue(roomId, out footprint);
        }

        public Vector3 ComputeNpcStandSpotForTests(string roomEntryId, int idx)
        {
            if (Pack == null || string.IsNullOrEmpty(roomEntryId) || !Pack.Rooms.TryGetValue(roomEntryId, out var room))
                return Vector3.zero;
            return ComputeNpcStandSpot(room, Pack.GetFloorElevationY(room.FloorIndex), idx);
        }

        public int DoorwaySignCount { get; private set; }
        public int ExteriorTrafficShuttleCount => _exteriorTraffic.Count;

        public const int MaxViewportMullions = 64;
        public const int MaxViewingStanchions = 64;
        public const int MaxWallSlotScanSteps = 512;
        public const int MaxSpawnedRoomActors = 64;
        /// <summary>For all the next rooms together.</summary>
        public const int MaxNextRoomActors = 32;
        public const int MaxMooredCradleHulls = 16;

        // Shift atlas coordinates near Unity origin (0, y, 0) for crisp float precision across any port pack
        private float _originOffsetX = -160f;
        private float _originOffsetZ = -150f;

        public Vector3 AtlasToUnity(float atlasX, float elevationY, float atlasY)
        {
            return new Vector3(atlasX + _originOffsetX, elevationY, atlasY + _originOffsetZ);
        }

        public Vector3 GetRoomSpawnPosition(string roomEntryId)
        {
            if (Pack != null && Pack.Rooms.TryGetValue(roomEntryId, out var room))
            {
                float elev = Pack.GetFloorElevationY(room.FloorIndex);
                Vector2 c = room.Center2D;
                if (roomEntryId == "room.c03_arrivals")
                    return AtlasToUnity(c.x + 5f, elev + 0.15f, c.y + 4f);
                if (roomEntryId == "room.simulator_lobby")
                    return AtlasToUnity(c.x - 2f, elev + 0.15f, c.y);
                float sx = c.x;
                float sy = c.y;
                if (_roomCounters.TryGetValue(roomEntryId, out var counter) &&
                    Mathf.Abs(sx - counter.CenterAtlasX) <= counter.HalfWidthX + 0.75f &&
                    Mathf.Abs(sy - counter.CenterAtlasY) <= counter.HalfDepthY + 0.85f)
                {
                    float offset = counter.HalfDepthY + 1.45f;
                    float southY = counter.CenterAtlasY - offset;
                    float northY = counter.CenterAtlasY + offset;
                    sy = (counter.CenterAtlasY >= room.Center2D.y && southY >= room.MinY + 1.1f)
                        ? southY
                        : (northY <= room.MaxY - 1.1f ? northY : southY);
                }
                return AtlasToUnity(sx, elev + 0.15f, sy);
            }
            return new Vector3(0f, 6.15f, 0f);
        }

        public string FindContainingRoomEntry(Vector3 worldPos)
        {
            return TryFindContainingRoomWithHysteresis(worldPos, ActiveRoomEntryId, 0f);
        }

        public string TryFindContainingRoomWithHysteresis(Vector3 worldPos, string currentRoomEntryId, float hysteresisM = 0.85f)
        {
            if (Pack == null) return ActiveRoomEntryId;
            float ax = worldPos.x - _originOffsetX;
            float ay = worldPos.z - _originOffsetZ;

            // Keep current room within a generous doorway & stair threshold band (1.70 m doorway deadband, 1.0 m stair deadband)
            // so crossing a threshold or stepping up/down inter-floor stairs never oscillates between rooms.
            if (!string.IsNullOrEmpty(currentRoomEntryId) && hysteresisM > 0f &&
                Pack.Rooms.TryGetValue(currentRoomEntryId, out var cur))
            {
                float curElev = Pack.GetFloorElevationY(cur.FloorIndex);
                if (ax >= cur.MinX - hysteresisM && ax <= cur.MaxX + hysteresisM &&
                    ay >= cur.MinY - hysteresisM && ay <= cur.MaxY + hysteresisM &&
                    Mathf.Abs(worldPos.y - curElev) < 3.6f)
                {
                    return currentRoomEntryId;
                }
            }

            string best = null;
            float bestVert = float.MaxValue;
            float vertCaptureLimit = (!string.IsNullOrEmpty(currentRoomEntryId) && hysteresisM > 0f) ? 2.6f : 3.4f;
            foreach (var kv in Pack.Rooms)
            {
                var r = kv.Value;
                if (ax >= r.MinX && ax <= r.MaxX && ay >= r.MinY && ay <= r.MaxY)
                {
                    float elev = Pack.GetFloorElevationY(r.FloorIndex);
                    float dy = Mathf.Abs(worldPos.y - elev);
                    if (dy < vertCaptureLimit && dy < bestVert)
                    {
                        bestVert = dy;
                        best = r.EntryId;
                    }
                }
            }
            return best ?? currentRoomEntryId ?? ActiveRoomEntryId;
        }

        public List<(string command, string targetRoom)> FindExitPath(string fromRoomEntry, string toRoomEntry)
        {
            if (Pack == null) return new List<(string, string)>();
            return Pack.FindExitPath(fromRoomEntry, toRoomEntry);
        }

        /// <summary>The way on foot from one room to another, with one leg for each exit. Empty when there is none.</summary>
        internal List<FootLeg> FootRoute(string fromRoomEntry, string toRoomEntry)
        {
            var legs = new List<FootLeg>();
            string at = fromRoomEntry;
            foreach (var (command, next) in FindExitPath(fromRoomEntry, toRoomEntry))
            {
                legs.Add(FootLegBetween(Pack.Rooms[at], Pack.Rooms[next], command));
                at = next;
            }
            return legs;
        }

        private FootLeg FootLegBetween(AtlasRoomDef from, AtlasRoomDef to, string command)
        {
            bool Joins(AtlasExitDef ex) => !ex.Locked &&
                ((ex.FromRoom == from.EntryId && ex.ToRoom == to.EntryId) || (ex.FromRoom == to.EntryId && ex.ToRoom == from.EntryId));
            float stands = Pack.GetFloorElevationY(from.FloorIndex) + 0.15f;
            FootLeg OnFoot(Vector3 near, Vector3 far) => new FootLeg(from.EntryId, to.EntryId, command, near, far, onFoot: true);

            foreach (var d in _builtHorizontalDoors)
            {
                if (!Joins(d.exit)) continue;
                float ahead = to.Center2D.y > d.yWall ? 1f : -1f;
                return OnFoot(AtlasToUnity(d.centerX, stands, d.yWall - ahead * TacSimFootPath.BeforeM),
                              AtlasToUnity(d.centerX, stands, d.yWall + ahead * TacSimFootPath.BehindM));
            }
            foreach (var d in _builtVerticalDoors)
            {
                if (!Joins(d.exit)) continue;
                float ahead = to.Center2D.x > d.xWall ? 1f : -1f;
                return OnFoot(AtlasToUnity(d.xWall - ahead * TacSimFootPath.BeforeM, stands, d.centerY),
                              AtlasToUnity(d.xWall + ahead * TacSimFootPath.BehindM, stands, d.centerY));
            }
            foreach (var ex in _builtStairs)
            {
                if (Joins(ex) && TryGetStairEnds(ex, out Vector3 foot, out Vector3 head, out _))
                    return from.FloorIndex < to.FloorIndex ? OnFoot(foot, head) : OnFoot(head, foot);
            }
            return new FootLeg(from.EntryId, to.EntryId, command, TransitArchFloor(from, to, out _) + Vector3.up * 0.15f, GetRoomSpawnPosition(to.EntryId), onFoot: false);
        }

        /// <summary>Where a body stands before a stair, below and above, and the ground that its steps cover.</summary>
        private bool TryGetStairEnds(AtlasExitDef ex, out Vector3 foot, out Vector3 head, out Rect steps)
        {
            foot = head = Vector3.zero;
            steps = default;
            AtlasRoomDef a = Pack.Rooms[ex.FromRoom], b = Pack.Rooms[ex.ToRoom];
            AtlasRoomDef upper = a.FloorIndex > b.FloorIndex ? a : b;
            AtlasRoomDef lower = a.FloorIndex > b.FloorIndex ? b : a;
            if (!TryGetUpperStairOpening(upper, _builtStairs, out float hx0, out float hy0, out float hx1, out float hy1)) return false;

            ComputeInterFloorStairGeometry(ex, a, b, out Vector2 top, out Vector2 bottom, out _, out _, out bool runAlongX, out float width);
            Vector2 up = (top - bottom).normalized;
            Vector2 below = bottom - up * 0.6f;
            Vector2 above = runAlongX
                ? new Vector2(up.x > 0f ? hx1 + 0.5f : hx0 - 0.5f, top.y)
                : new Vector2(top.x, up.y > 0f ? hy1 + 0.5f : hy0 - 0.5f);
            foot = AtlasToUnity(below.x, Pack.GetFloorElevationY(lower.FloorIndex) + 0.15f, below.y);
            head = AtlasToUnity(above.x, Pack.GetFloorElevationY(upper.FloorIndex) + 0.15f, above.y);
            Vector2 half = runAlongX ? new Vector2(0.36f, width * 0.5f) : new Vector2(width * 0.5f, 0.36f);
            steps = OnTheGround(Mathf.Min(top.x, bottom.x) - half.x, Mathf.Min(top.y, bottom.y) - half.y,
                                Mathf.Max(top.x, bottom.x) + half.x, Mathf.Max(top.y, bottom.y) + half.y);
            return true;
        }

        /// <summary>A rectangle of the atlas as x and z of the world.</summary>
        private Rect OnTheGround(float minX, float minY, float maxX, float maxY) =>
            Rect.MinMaxRect(minX + _originOffsetX, minY + _originOffsetZ, maxX + _originOffsetX, maxY + _originOffsetZ);

        /// <summary>The way around what stands in one room, or null when there is none.</summary>
        internal List<Vector2> FootPathIn(string roomEntryId, Vector3 from, Vector3 to)
        {
            if (Pack == null || !Pack.Rooms.TryGetValue(roomEntryId, out var room)) return null;
            float floorY = Pack.GetFloorElevationY(room.FloorIndex);
            Rect? hole = TryGetUpperStairOpening(room, _builtStairs, out float hx0, out float hy0, out float hx1, out float hy1)
                ? OnTheGround(hx0, hy0, hx1, hy1)
                : (Rect?)null;

            var at = new Vector2(from.x, from.z);
            Vector2? offStair = null;
            foreach (var ex in _builtStairs)
            {
                if ((ex.FromRoom != roomEntryId && ex.ToRoom != roomEntryId) || !TryGetStairEnds(ex, out Vector3 foot, out Vector3 head, out Rect steps))
                    continue;
                bool above = Pack.Rooms[ex.FromRoom].FloorIndex + Pack.Rooms[ex.ToRoom].FloorIndex < 2 * room.FloorIndex;
                if (above ? hole.HasValue && hole.Value.Contains(at) : from.y > floorY + TacSimFootPath.StepM && steps.Contains(at))
                    offStair = above ? new Vector2(head.x, head.z) : new Vector2(foot.x, foot.z);
            }
            return TacSimFootPath.InRoom(transform, OnTheGround(room.MinX, room.MinY, room.MaxX, room.MaxY), floorY, hole, offStair, at, new Vector2(to.x, to.z));
        }

        private static bool IsCorridorStationRoomEntry(string roomEntry)
        {
            if (string.IsNullOrWhiteSpace(roomEntry)) return false;
            string low = roomEntry.Trim().ToLowerInvariant();
            if (!low.StartsWith("room.", StringComparison.Ordinal) || low.Length < 7) return false;
            char p = low[5];
            return (p == 'c' || p == 'p' || p == 'l' || p == 'd' || p == 't') && char.IsDigit(low[6]);
        }

        /// <summary>
        /// Resolves a quest's target room onto the currently loaded station pack:
        /// Step 3 surface expeditions resolve to the local `berth_gallery` (`isBoardingTarget = true`),
        /// same-station targets resolve directly, and cross-port targets resolve to the local Exchange /
        /// Chandlery / Service room while `needsOriginExchangeFirst` is true or to `berth_gallery` once ready to sail.
        /// </summary>
        private static bool TryParseStationRoomPrefixRole(string entry, out string prefix, out string role)
        {
            prefix = string.Empty;
            role = string.Empty;
            if (string.IsNullOrEmpty(entry) || !entry.StartsWith("room.", StringComparison.OrdinalIgnoreCase) || entry.Length < 8)
                return false;
            char code = char.ToLowerInvariant(entry[5]);
            if (code != 'c' && code != 'p' && code != 'l' && code != 'd' && code != 't')
                return false;
            int i = 6;
            while (i < entry.Length && char.IsDigit(entry[i])) i++;
            if (i == 6 || i >= entry.Length - 1 || entry[i] != '_')
                return false;
            prefix = entry.Substring(0, 6);
            role = entry.Substring(i + 1);
            return !string.IsNullOrEmpty(role);
        }

        private bool TryFindSameStationRoleRoom(string targetRoomEntry, out string matchedRoomEntry)
        {
            matchedRoomEntry = string.Empty;
            if (Pack == null || !TryParseStationRoomPrefixRole(targetRoomEntry, out string wantPrefix, out string wantRole))
                return false;
            foreach (var kv in Pack.Rooms)
            {
                if (TryParseStationRoomPrefixRole(kv.Key, out string p, out string r) &&
                    string.Equals(p, wantPrefix, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(r, wantRole, StringComparison.OrdinalIgnoreCase))
                {
                    matchedRoomEntry = kv.Key;
                    return true;
                }
            }
            return false;
        }

        public bool TryResolveLocalQuestRoom(
            string targetRoomEntry,
            bool needsOriginExchangeFirst,
            bool needsShipExpedition,
            out string localRoomEntry,
            out bool isBoardingTarget)
        {
            localRoomEntry = string.Empty;
            isBoardingTarget = false;
            if (Pack == null || (string.IsNullOrEmpty(targetRoomEntry) && !needsShipExpedition))
                return false;

            if (needsShipExpedition)
            {
                foreach (var kv in Pack.Rooms)
                {
                    if (kv.Key.IndexOf("berth_gallery", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        localRoomEntry = kv.Key;
                        isBoardingTarget = true;
                        return true;
                    }
                }
                return false;
            }

            if (Pack.Rooms.ContainsKey(targetRoomEntry))
            {
                localRoomEntry = targetRoomEntry;
                return true;
            }

            if (TryFindSameStationRoleRoom(targetRoomEntry, out string roleMatch))
            {
                localRoomEntry = roleMatch;
                return true;
            }

            if (!IsCorridorStationRoomEntry(targetRoomEntry))
                return false;

            if (needsOriginExchangeFirst)
            {
                string exchangeEntry = null;
                string fallbackEntry = null;
                foreach (var kv in Pack.Rooms)
                {
                    if (kv.Key.IndexOf("exchange", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        exchangeEntry = kv.Key;
                        break;
                    }
                    if (fallbackEntry == null &&
                        (kv.Key.IndexOf("chandlery", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         kv.Key.IndexOf("service", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        fallbackEntry = kv.Key;
                    }
                }
                string tradeRoom = !string.IsNullOrEmpty(exchangeEntry) ? exchangeEntry : fallbackEntry;
                if (!string.IsNullOrEmpty(tradeRoom))
                {
                    localRoomEntry = tradeRoom;
                    return true;
                }
            }

            foreach (var kv in Pack.Rooms)
            {
                if (kv.Key.IndexOf("berth_gallery", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    localRoomEntry = kv.Key;
                    isBoardingTarget = true;
                    return true;
                }
            }
            return false;
        }

        public bool TryGetNextQuestExitBreadcrumb(
            string fromRoomEntry,
            string targetRoomEntry,
            out string nextRoomEntry,
            out string nextRoomName,
            out string nextCommand,
            out int hopCount,
            bool needsOriginExchangeFirst = false,
            bool needsShipExpedition = false)
        {
            nextRoomEntry = string.Empty;
            nextRoomName = string.Empty;
            nextCommand = string.Empty;
            hopCount = 0;

            if (Pack == null || string.IsNullOrEmpty(fromRoomEntry) || (string.IsNullOrEmpty(targetRoomEntry) && !needsShipExpedition))
                return false;
            if (!needsShipExpedition && string.Equals(fromRoomEntry, targetRoomEntry, StringComparison.Ordinal))
                return false;

            string effectiveTarget = targetRoomEntry ?? string.Empty;
            bool boardingCrossPort = false;
            if (needsShipExpedition)
            {
                string berthEntry = null;
                foreach (var kv in Pack.Rooms)
                {
                    if (kv.Key.IndexOf("berth_gallery", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        berthEntry = kv.Key;
                        break;
                    }
                }
                if (string.IsNullOrEmpty(berthEntry))
                    return false;

                if (string.Equals(fromRoomEntry, berthEntry, StringComparison.Ordinal))
                {
                    nextRoomEntry = "ship";
                    nextRoomName = "Board Ship";
                    nextCommand = "+ship/board";
                    hopCount = 1;
                    return true;
                }
                effectiveTarget = berthEntry;
                boardingCrossPort = true;
            }
            else if (!Pack.Rooms.ContainsKey(effectiveTarget) && TryFindSameStationRoleRoom(effectiveTarget, out string roleMatch))
            {
                if (string.Equals(fromRoomEntry, roleMatch, StringComparison.Ordinal))
                    return false;
                effectiveTarget = roleMatch;
            }
            else if (!Pack.Rooms.ContainsKey(effectiveTarget))
            {
                if (!IsCorridorStationRoomEntry(effectiveTarget))
                    return false;

                if (needsOriginExchangeFirst)
                {
                    string exchangeEntry = null;
                    string fallbackEntry = null;
                    foreach (var kv in Pack.Rooms)
                    {
                        if (kv.Key.IndexOf("exchange", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            exchangeEntry = kv.Key;
                            break;
                        }
                        if (fallbackEntry == null &&
                            (kv.Key.IndexOf("chandlery", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             kv.Key.IndexOf("service", StringComparison.OrdinalIgnoreCase) >= 0))
                        {
                            fallbackEntry = kv.Key;
                        }
                    }
                    string tradeRoom = !string.IsNullOrEmpty(exchangeEntry) ? exchangeEntry : fallbackEntry;
                    if (!string.IsNullOrEmpty(tradeRoom))
                    {
                        if (string.Equals(fromRoomEntry, tradeRoom, StringComparison.Ordinal))
                            return false;
                        effectiveTarget = tradeRoom;
                    }
                }

                if (string.Equals(effectiveTarget, targetRoomEntry ?? string.Empty, StringComparison.Ordinal))
                {
                    string berthEntry = null;
                    foreach (var kv in Pack.Rooms)
                    {
                        if (kv.Key.IndexOf("berth_gallery", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            berthEntry = kv.Key;
                            break;
                        }
                    }
                    if (string.IsNullOrEmpty(berthEntry))
                        return false;

                    if (string.Equals(fromRoomEntry, berthEntry, StringComparison.Ordinal))
                    {
                        nextRoomEntry = "ship";
                        nextRoomName = "Board Ship";
                        nextCommand = "+ship/board";
                        hopCount = 1;
                        return true;
                    }
                    effectiveTarget = berthEntry;
                    boardingCrossPort = true;
                }
            }

            var path = Pack.FindExitPath(fromRoomEntry, effectiveTarget);
            if (path == null || path.Count == 0)
                return false;

            nextCommand = path[0].command ?? string.Empty;
            nextRoomEntry = path[0].targetRoom ?? string.Empty;
            hopCount = boardingCrossPort ? path.Count + 1 : path.Count;
            if (Pack.Rooms.TryGetValue(nextRoomEntry, out var nextRoom) && !string.IsNullOrEmpty(nextRoom.Name))
                nextRoomName = nextRoom.Name;
            else
                nextRoomName = nextRoomEntry;
            return !string.IsNullOrEmpty(nextCommand);
        }

        public bool AreRoomsConnectedWithinHops(string roomA, string roomB, int maxHops = 3)
        {
            if (string.IsNullOrEmpty(roomA) || string.IsNullOrEmpty(roomB)) return false;
            if (string.Equals(roomA, roomB, StringComparison.Ordinal)) return true;
            var path = FindExitPath(roomA, roomB);
            return path.Count > 0 && path.Count <= maxHops;
        }

        public bool RebuildStationIfContentChanged(TacSimAssetCatalog catalog, string packId)
        {
            var candidate = TacSimContentLoader.LoadNeighborhoodPackById(packId);
            string newSig = candidate.ComputeGeometrySignature();
            if (Pack != null && string.Equals(_builtGeometrySignature, newSig, StringComparison.Ordinal))
            {
                // Geometry & exits are identical (e.g. post-login sync confirming local pack); refresh metadata/cast in-place without tearing down 3D colliders or lights!
                Pack = candidate;
                LoadedPackId = candidate.PackId;
                return false;
            }
            BuildLoadedStationPack(catalog, candidate, newSig);
            return true;
        }

        public void BuildStation(TacSimAssetCatalog catalog, string packId = "neighborhood.ceres_freeport")
        {
            var loaded = TacSimContentLoader.LoadNeighborhoodPackById(packId);
            BuildLoadedStationPack(catalog, loaded, loaded.ComputeGeometrySignature());
        }

        private void BuildLoadedStationPack(TacSimAssetCatalog catalog, AtlasNeighborhoodPack loadedPack, string geometrySignature)
        {
            Catalog = catalog;
            Pack = loadedPack;
            LoadedPackId = Pack.PackId;
            _builtGeometrySignature = geometrySignature;

            Vector2 center = Pack.GetBoundsCenter2D();
            _originOffsetX = -center.x;
            _originOffsetZ = -center.y;
            ActiveRoomEntryId = Pack.GetDefaultSpawnRoomEntry();

            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                var ch = transform.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(ch);
                else DestroyImmediate(ch);
            }
            _roomRoots.Clear();
            _roomLights.Clear();
            _roomBoards.Clear();
            _roomBoardLines.Clear();
            ClearAllSpawnedActors();
            _berthDrones.Clear();
            _exteriorTraffic.Clear();
            _viewPlanets.Clear();
            _roomCounters.Clear();
            _counterParts.Clear();
            _desks.Clear();
            _builtHorizontalDoors.Clear();
            _builtVerticalDoors.Clear();
            _builtStairs.Clear();
            DoorwaySignCount = 0;
            _cradleHullSigns.Clear();
            _cradleHullObjects.Clear();
            _airlockBoardInteractable = null;
            _dockedShipVisual = null;

            _actorsContainer = new GameObject("LiveStationActors").transform;
            _actorsContainer.SetParent(transform, false);

            // Map shared wall doorways, non-adjacent transit portals, & inter-floor stairs/ladders across ANY corridor port pack
            var horizontalDoors = new List<(int floor, float yWall, float centerX, AtlasExitDef exit)>();
            var verticalDoors = new List<(int floor, float xWall, float centerY, AtlasExitDef exit)>();
            var interFloorExits = new List<AtlasExitDef>();
            var nonAdjacentExits = new List<AtlasExitDef>();

            foreach (var ex in Pack.Exits)
            {
                if (ex.Hidden)
                    continue;

                if (!Pack.Rooms.TryGetValue(ex.FromRoom, out var rA) || !Pack.Rooms.TryGetValue(ex.ToRoom, out var rB))
                    continue;

                if (rA.FloorIndex != rB.FloorIndex)
                {
                    if (!ex.Hidden && !ex.Locked)
                        interFloorExits.Add(ex);
                    continue;
                }

                // Shared horizontal wall (Y constant)
                bool matchedWall = false;
                if (Mathf.Abs(rA.MaxY - rB.MinY) < 0.25f || Mathf.Abs(rB.MaxY - rA.MinY) < 0.25f)
                {
                    float yShared = Mathf.Abs(rA.MaxY - rB.MinY) < 0.25f ? rA.MaxY : rA.MinY;
                    float xOverlapMin = Mathf.Max(rA.MinX, rB.MinX);
                    float xOverlapMax = Mathf.Min(rA.MaxX, rB.MaxX);
                    if (xOverlapMax - xOverlapMin >= 2.2f)
                    {
                        horizontalDoors.Add((rA.FloorIndex, yShared, (xOverlapMin + xOverlapMax) * 0.5f, ex));
                        matchedWall = true;
                    }
                }
                // Shared vertical wall (X constant)
                else if (Mathf.Abs(rA.MaxX - rB.MinX) < 0.25f || Mathf.Abs(rB.MaxX - rA.MinX) < 0.25f)
                {
                    float xShared = Mathf.Abs(rA.MaxX - rB.MinX) < 0.25f ? rA.MaxX : rA.MinX;
                    float yOverlapMin = Mathf.Max(rA.MinY, rB.MinY);
                    float yOverlapMax = Mathf.Min(rA.MaxY, rB.MaxY);
                    if (yOverlapMax - yOverlapMin >= 2.2f)
                    {
                        verticalDoors.Add((rA.FloorIndex, xShared, (yOverlapMin + yOverlapMax) * 0.5f, ex));
                        matchedWall = true;
                    }
                }

                if (!matchedWall && !ex.Locked)
                {
                    nonAdjacentExits.Add(ex);
                }
            }

            _builtHorizontalDoors.AddRange(horizontalDoors);
            _builtVerticalDoors.AddRange(verticalDoors);
            _builtStairs.AddRange(interFloorExits);

            foreach (var kv in Pack.Rooms)
            {
                BuildRoomGeometry(kv.Value, horizontalDoors, verticalDoors, interFloorExits);
            }

            BuildPortalTriggers(horizontalDoors, verticalDoors, interFloorExits, nonAdjacentExits);
            BuildCountersAndServiceDesks(horizontalDoors, verticalDoors);
            MarkQuestDesk(_questDeskRoom, _questDeskGood);
            BuildOocSimulatorCentreProps();
            if (LoadedPackId != "neighborhood.ooc_area")
            {
                BuildExteriorBerthCradles();
            }
        }

        /// <summary>How far below the floor above the walls of a room end. The slab is 0.28 m thick, so no gap shows.</summary>
        private const float FloorAboveClearanceM = 0.05f;

        private void BuildRoomGeometry(
            AtlasRoomDef room,
            List<(int floor, float yWall, float centerX, AtlasExitDef exit)> hDoors,
            List<(int floor, float xWall, float centerY, AtlasExitDef exit)> vDoors,
            List<AtlasExitDef> interFloorExits)
        {
            var root = new GameObject(room.EntryId).transform;
            root.SetParent(transform, false);
            _roomRoots[room.EntryId] = root;

            float elev = Pack.GetFloorElevationY(room.FloorIndex);
            float height = Pack.GetFloorHeight(room.FloorIndex);
            Vector2 center2d = room.Center2D;
            Vector2 size2d = room.Size2D;

            bool isStickneyOrRock = LoadedPackId.Contains("stickney") || LoadedPackId.Contains("kirkwood") || LoadedPackId.Contains("voltaire");
            bool isLunar = LoadedPackId.Contains("aitken");

            Color wallTint = room.EntryId == "room.sim_red" ? new Color(0.46f, 0.24f, 0.25f)
                           : room.EntryId == "room.sim_blue" ? new Color(0.24f, 0.34f, 0.48f)
                           : isStickneyOrRock ? new Color(0.42f, 0.35f, 0.30f)
                           : isLunar ? new Color(0.46f, 0.50f, 0.55f)
                           : new Color(0.36f, 0.40f, 0.45f);
            Material trimMat = UrpMaterialFactory.GetOpaque("StationTrim", new Color(0.32f, 0.36f, 0.42f), 0.45f, 0.55f);

            // Check if an inter-floor stair/ladder opens down through this upper room's floor
            if (TryGetUpperStairOpening(room, interFloorExits, out float hx0, out float hy0, out float hx1, out float hy1))
            {
                if (hx0 > room.MinX + 0.3f) CreateTexturedFloorSlab(root, "Floor_West", room.EntryId, room.MinX, room.MinY, hx0, room.MaxY, elev);
                if (room.MaxX > hx1 + 0.3f) CreateTexturedFloorSlab(root, "Floor_East", room.EntryId, hx1, room.MinY, room.MaxX, room.MaxY, elev);
                if (hy0 > room.MinY + 0.3f) CreateTexturedFloorSlab(root, "Floor_South", room.EntryId, hx0, room.MinY, hx1, hy0, elev);
                if (room.MaxY > hy1 + 0.3f) CreateTexturedFloorSlab(root, "Floor_North", room.EntryId, hx0, hy1, hx1, room.MaxY, elev);
            }
            else
            {
                CreateTexturedFloorSlab(root, "Floor", room.EntryId, room.MinX, room.MinY, room.MaxX, room.MaxY, elev);
            }

            // The beams and walls end inside the slab of a floor above: level with its top they would flicker through it.
            bool floorAbove = HasUpperFloorSlabCovering(room);
            float wallTop = floorAbove ? height - FloorAboveClearanceM : height;

            // Overhead ceiling beams (kept open enough for 3rd-person camera comfort while framing the architecture)
            float rimBottom = height - 0.3f;
            float rimMid = elev + (rimBottom + wallTop) * 0.5f;
            var rimSize = new Vector3(size2d.x, wallTop - rimBottom, 0.6f);
            CreateBox(root, "CeilingRim_N", AtlasToUnity(center2d.x, rimMid, room.MaxY - 0.3f), rimSize, trimMat, false);
            CreateBox(root, "CeilingRim_S", AtlasToUnity(center2d.x, rimMid, room.MinY + 0.3f), rimSize, trimMat, false);

            // The berth gallery of any port has one window along its whole south wall. Every other room has those of its pack.
            bool isBerthGallery = room.EntryId.IndexOf("berth_gallery", StringComparison.OrdinalIgnoreCase) >= 0;
            var viewWindows = WindowsOf(room, wallTop);
            var windows = new List<RoomWindow>(viewWindows);
            if (isBerthGallery)
                windows.Add(new RoomWindow(alongX: true, room.MinY, inward: 1f, room.MinX, room.MaxX, bottom: 0.55f, top: wallTop));
            for (int i = 0; i < windows.Count; i++)
                BuildWindow(root, windows[i], elev, wallTop, trimMat,
                    GetWallMaterialForSpan(room.EntryId, wallTint, windows[i].To - windows[i].From, 0.6f, isStickneyOrRock));
            for (int i = 0; i < viewWindows.Count; i++)
            {
                // One view behind each wall that has a window.
                if (!viewWindows.GetRange(0, i).Exists(w => w.SharesWallWith(viewWindows[i])))
                    BuildWindowView(root, viewWindows.FindAll(w => w.SharesWallWith(viewWindows[i])), elev);
            }

            BuildHorizontalWallIfCanonical(root, room, room.MinY, isSouthOfRoom: true, elev, wallTop, wallTint, isStickneyOrRock, hDoors, windows);
            BuildHorizontalWallIfCanonical(root, room, room.MaxY, isSouthOfRoom: false, elev, wallTop, wallTint, isStickneyOrRock, hDoors, windows);
            BuildVerticalWallIfCanonical(root, room, room.MinX, isWestOfRoom: true, elev, wallTop, wallTint, isStickneyOrRock, vDoors, windows);
            BuildVerticalWallIfCanonical(root, room, room.MaxX, isWestOfRoom: false, elev, wallTop, wallTint, isStickneyOrRock, vDoors, windows);

            // Overhead matte coffered ceiling when no upper-deck floor slab sits directly above this room
            if (!floorAbove)
            {
                Vector2 ceilTiling = new Vector2(Mathf.Max(1f, Mathf.Round(size2d.x / 4.0f)), Mathf.Max(1f, Mathf.Round(size2d.y / 4.0f)));
                Material ceilMat = UrpMaterialFactory.GetStationCeilingMaterial($"Roof_{room.EntryId}", wallTint, ceilTiling);
                CreateBox(root, "RoofCeiling", AtlasToUnity(center2d.x, elev + height + 0.03f, center2d.y), new Vector3(size2d.x, 0.06f, size2d.y), ceilMat, withCollider: false);
            }

            // Recessed architectural ceiling luminaire + soft diffused room light (no bare glaring ceiling hotspot!)
            Color lightColor = GetRoomLightColor(room.EntryId, isStickneyOrRock);
            var lamps = InteriorLighting.LampGrid(size2d);
            var lampArea = new Vector2(size2d.x / lamps.x, size2d.y / lamps.y);
            float fixtureLenX = Mathf.Clamp(lampArea.x * 0.28f, 1.8f, 4.4f);
            Material housingMat = UrpMaterialFactory.GetOpaque("CeilingFixtureHousing", new Color(0.14f, 0.17f, 0.21f), 0.22f, 0.45f);
            Material diffuserMat = UrpMaterialFactory.GetEmissive("CeilingDiffuser_" + room.EntryId, lightColor * 0.85f, lightColor * 1.15f);
            var roomLights = new List<Light>();
            _roomLights[room.EntryId] = roomLights;
            for (int i = 0; i < lamps.x * lamps.y; i++)
            {
                float lampX = room.MinX + (i % lamps.x + 0.5f) * lampArea.x;
                float lampY = room.MinY + (i / lamps.x + 0.5f) * lampArea.y;
                CreateBox(root, "CeilingFixtureHousing", AtlasToUnity(lampX, elev + height - 0.06f, lampY), new Vector3(fixtureLenX, 0.10f, 0.62f), housingMat, withCollider: false);
                CreateBox(root, "CeilingLightDiffuser", AtlasToUnity(lampX, elev + height - 0.11f, lampY), new Vector3(fixtureLenX - 0.16f, 0.03f, 0.44f), diffuserMat, withCollider: false);

                var lightGo = new GameObject("RoomLight");
                lightGo.transform.SetParent(root, false);
                lightGo.transform.position = AtlasToUnity(lampX, elev + height - 1.25f, lampY);
                var lt = lightGo.AddComponent<Light>();
                lt.type = LightType.Point;
                lt.color = lightColor;
                lt.range = Mathf.Max(lampArea.x, lampArea.y) * InteriorLighting.LampReach;
                lt.intensity = InteriorLighting.OtherRoomLamp;
                roomLights.Add(lt);
            }

            // Floating architectural sector header
            Color signCol = room.EntryId == "room.sim_red" ? new Color(1f, 0.42f, 0.38f)
                          : room.EntryId == "room.sim_blue" ? new Color(0.42f, 0.78f, 1f)
                          : new Color(0.65f, 0.88f, 1.0f);
            // The name and the board hang on the north wall, or on the south wall where the north wall is glass.
            bool northIsGlass = viewWindows.Exists(w => w.AlongX && w.Inward < 0f);
            float signWallY = northIsGlass ? room.MinY : room.MaxY;
            float signInward = northIsGlass ? 1f : -1f;
            Quaternion signRot = northIsGlass ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity;
            CreateWorldSign(root, room.Name.ToUpperInvariant(), AtlasToUnity(center2d.x, elev + 3.55f, signWallY + signInward * 0.28f), signRot, 2.1f, signCol);

            // World-space live status / market board across all ports & Simulator Lobby
            if (isBerthGallery ||
                room.EntryId.IndexOf("concourse", StringComparison.OrdinalIgnoreCase) >= 0 ||
                room.EntryId.IndexOf("registry", StringComparison.OrdinalIgnoreCase) >= 0 ||
                room.EntryId.IndexOf("exchange", StringComparison.OrdinalIgnoreCase) >= 0 ||
                room.EntryId.IndexOf("chandlery", StringComparison.OrdinalIgnoreCase) >= 0 ||
                room.EntryId.IndexOf("commissary", StringComparison.OrdinalIgnoreCase) >= 0 ||
                room.EntryId.IndexOf("dockmaster", StringComparison.OrdinalIgnoreCase) >= 0 ||
                room.EntryId.IndexOf("harbourmaster", StringComparison.OrdinalIgnoreCase) >= 0 ||
                room.EntryId == "room.simulator_lobby")
            {
                float boardX = SelectClearHorizontalWallX(room, signWallY, hDoors, room.MinX + 4.2f, halfClearanceM: 2.8f);
                Vector3 boardPos = AtlasToUnity(boardX, elev + 2.10f, signWallY + signInward * 0.18f);
                var boardTmp = CreateDiegeticBoard(root, room, boardPos, signRot);
                _roomBoards[room.EntryId] = boardTmp;
            }

            // Spawn up to 3 authored room detail plaques as grounded, non-overlapping [E] inspection terminals:
            // enforce >= 3.6m separation along the south wall, spilling onto clear East / West wall spans in narrow offices!
            var placedSouthXs = new List<float>();
            var placedEastYs = new List<float>();
            var placedWestYs = new List<float>();
            int detailIdx = 0;
            if (viewWindows.Count > 0)
            {
                // The details of a room with a view are what can be seen through its windows: a label at the glass for each.
                foreach (var det in room.Details)
                    CreateDetailPlaque(root, det.Key, det.Value, GlassSpot(viewWindows, (detailIdx++ + 0.5f) / room.Details.Count, elev), atGlass: true);
            }
            else foreach (var det in room.Details)
            {
                if (detailIdx >= 3) break;
                float desiredX = Mathf.Lerp(room.MinX + 3.4f, room.MaxX - 3.4f, (detailIdx + 1f) / (Mathf.Min(3, room.Details.Count) + 1f));
                if (TrySelectNonOverlappingHorizontalWallX(room, room.MinY, hDoors, placedSouthXs, desiredX, halfClearanceM: 2.2f, minPlaqueSpacingM: 3.6f, out float southX))
                {
                    placedSouthXs.Add(southX);
                    float pz = isBerthGallery ? room.MinY + 1.65f : room.MinY + 0.68f;
                    CreateDetailPlaque(root, det.Key, det.Value, AtlasToUnity(southX, elev, pz), inwardYawDeg: 0f);
                }
                else if (TrySelectNonOverlappingVerticalWallY(room, room.MaxX, vDoors, placedEastYs, room.Center2D.y, halfClearanceM: 2.2f, minPlaqueSpacingM: 3.4f, out float eastY))
                {
                    placedEastYs.Add(eastY);
                    CreateDetailPlaque(root, det.Key, det.Value, AtlasToUnity(room.MaxX - 0.72f, elev, eastY), inwardYawDeg: -90f);
                }
                else if (TrySelectNonOverlappingVerticalWallY(room, room.MinX, vDoors, placedWestYs, room.Center2D.y, halfClearanceM: 2.2f, minPlaqueSpacingM: 3.4f, out float westY))
                {
                    placedWestYs.Add(westY);
                    CreateDetailPlaque(root, det.Key, det.Value, AtlasToUnity(room.MinX + 0.72f, elev, westY), inwardYawDeg: 90f);
                }
                else
                {
                    float fallbackX = SelectClearHorizontalWallX(room, room.MinY, hDoors, desiredX, halfClearanceM: 2.0f);
                    float pz = isBerthGallery ? room.MinY + 1.65f : room.MinY + 0.68f;
                    CreateDetailPlaque(root, det.Key, det.Value, AtlasToUnity(fallbackX, elev, pz), inwardYawDeg: 0f);
                }
                detailIdx++;
            }

            // Heavy Station Kit & Gllow3D architectural dressing per room role
            DressRoomInterior(root, room, elev, height, hDoors, vDoors, northIsGlass);
        }

        /// <summary>A window in one wall of a room, in atlas metres. Heights are above the deck.</summary>
        private readonly struct RoomWindow
        {
            public readonly bool AlongX; // the wall runs east and west
            public readonly float Wall;
            public readonly float Inward; // +1 or -1: the way from the wall into the room
            public readonly float From;
            public readonly float To;
            public readonly float Bottom;
            public readonly float Top;

            public RoomWindow(bool alongX, float wall, float inward, float from, float to, float bottom, float top)
            {
                AlongX = alongX;
                Wall = wall;
                Inward = inward;
                From = from;
                To = to;
                Bottom = bottom;
                Top = top;
            }

            public bool SharesWallWith(RoomWindow other) => AlongX == other.AlongX && Inward == other.Inward;
        }

        /// <summary>The windows that the pack puts in the walls of <paramref name="room"/>.</summary>
        private List<RoomWindow> WindowsOf(AtlasRoomDef room, float wallTop)
        {
            var found = new List<RoomWindow>();
            foreach (var f in Pack.Features)
            {
                if (f.FeatureKind != "window" || f.RoomId != room.EntryId) continue;
                bool alongX = Mathf.Abs(f.PointA.y - f.PointB.y) < 0.25f;
                if (!alongX && Mathf.Abs(f.PointA.x - f.PointB.x) >= 0.25f) continue;
                float wall = alongX ? f.PointA.y : f.PointA.x;
                float low = alongX ? room.MinY : room.MinX;
                float high = alongX ? room.MaxY : room.MaxX;
                bool atLow = Mathf.Abs(wall - low) < 0.25f;
                if (!atLow && !(Mathf.Abs(wall - high) < 0.25f)) continue;
                float a = alongX ? f.PointA.x : f.PointA.y;
                float b = alongX ? f.PointB.x : f.PointB.y;
                float from = Mathf.Max(Mathf.Min(a, b), alongX ? room.MinX : room.MinY);
                float to = Mathf.Min(Mathf.Max(a, b), alongX ? room.MaxX : room.MaxY);
                float bottom = Mathf.Max(0f, f.BottomM);
                float top = Mathf.Min(wallTop, f.BottomM + f.HeightM);
                if (to - from > 0.5f && top - bottom > 0.5f)
                    found.Add(new RoomWindow(alongX, atLow ? low : high, atLow ? 1f : -1f, from, to, bottom, top));
            }
            return found;
        }

        /// <summary>A point <paramref name="inM"/> metres into the room from the wall of the window, or outside it if negative.</summary>
        private Vector3 AtWindow(RoomWindow w, float along, float y, float inM)
        {
            float across = w.Wall + w.Inward * inM;
            return w.AlongX ? AtlasToUnity(along, y, across) : AtlasToUnity(across, y, along);
        }

        private static Vector3 AlongWindow(RoomWindow w, float length, float height, float depth) =>
            w.AlongX ? new Vector3(length, height, depth) : new Vector3(depth, height, length);

        /// <summary>The place at the glass that lies at <paramref name="u"/> (0 to 1) of the length of all the windows together.</summary>
        private Vector3 GlassSpot(List<RoomWindow> windows, float u, float elev)
        {
            float left = 0f;
            for (int i = 0; i < windows.Count; i++) left += (windows[i].To - windows[i].From) * u;
            for (int i = 0; i < windows.Count - 1; i++)
            {
                float length = windows[i].To - windows[i].From;
                if (left <= length) return AtWindow(windows[i], windows[i].From + left, elev, 0.45f);
                left -= length;
            }
            var last = windows[windows.Count - 1];
            return AtWindow(last, last.From + left, elev, 0.45f);
        }

        /// <summary>Framed armourglass with its sill, lintel, mullions every 8 m and the guardrail inside.</summary>
        private void BuildWindow(Transform root, RoomWindow w, float elev, float height, Material trimMat, Material wallMat)
        {
            Material glassMat = UrpMaterialFactory.GetArmourglass("BerthGlass", new Color(0.32f, 0.68f, 0.90f, 0.11f));
            float mid = (w.From + w.To) * 0.5f;
            float span = w.To - w.From;
            if (w.Bottom > 0.05f)
                CreateBox(root, "ViewportSill", AtWindow(w, mid, elev + w.Bottom * 0.5f, 0f), AlongWindow(w, span, w.Bottom, 0.34f), wallMat, true);
            CreateBox(root, "Armourglass_Viewport", AtWindow(w, mid, elev + (w.Bottom + w.Top) * 0.5f, 0f), AlongWindow(w, span, w.Top - w.Bottom, 0.08f), glassMat, true);
            if (height - w.Top > 0.1f)
                CreateBox(root, "ViewportLintel", AtWindow(w, mid, elev + (w.Top + height) * 0.5f, 0f), AlongWindow(w, span, height - w.Top, 0.32f), wallMat, true);

            float safeSpan = (float.IsNaN(span) || float.IsInfinity(span)) ? 8.0f : Mathf.Clamp(span, 1.0f, TacSimContentLoader.MaxRoomSpanMeters);
            int mullionCount = Mathf.Clamp(Mathf.RoundToInt(safeSpan / 8.0f), 2, MaxViewportMullions);
            for (int m = 0; m <= mullionCount; m++)
            {
                float at = Mathf.Lerp(w.From + 0.15f, w.To - 0.15f, m / (float)mullionCount);
                CreateBox(root, $"ViewportMullion_{m}", AtWindow(w, at, elev + height * 0.5f, 0f), AlongWindow(w, 0.24f, height, 0.28f), trimMat, false);
            }

            // Grounded brushed-steel observation guardrail with stanchion posts + flush muted deck safety strip (no floating yellow bar!)
            Material railSteel = UrpMaterialFactory.GetOpaque("ObservationHandrail", new Color(0.26f, 0.30f, 0.35f), 0.48f, 0.72f);
            Material safetyLineMat = UrpMaterialFactory.GetOpaque("DeckSafetyLine", new Color(0.48f, 0.36f, 0.14f), 0.18f, 0.12f);
            float railSpan = Mathf.Clamp(safeSpan - 4f, 2f, TacSimContentLoader.MaxRoomSpanMeters);
            const float railIn = 0.92f;
            CreateBox(root, "ViewingHandrail", AtWindow(w, mid, elev + 0.96f, railIn), AlongWindow(w, railSpan, 0.055f, 0.065f), railSteel, false);
            CreateBox(root, "ViewingKneeRail", AtWindow(w, mid, elev + 0.52f, railIn), AlongWindow(w, railSpan, 0.030f, 0.030f), railSteel, false);
            CreateBox(root, "DeckSafetyInlay", AtWindow(w, mid, elev + 0.004f, railIn + 0.22f), AlongWindow(w, railSpan, 0.006f, 0.065f), safetyLineMat, false);

            int stanchions = Mathf.Clamp(Mathf.RoundToInt(railSpan / 6.0f), 2, MaxViewingStanchions);
            for (int st = 0; st <= stanchions; st++)
            {
                float at = Mathf.Lerp(mid - railSpan * 0.5f, mid + railSpan * 0.5f, st / (float)stanchions);
                CreateBox(root, $"ViewingStanchion_{st}", AtWindow(w, at, elev + 0.48f, railIn), AlongWindow(w, 0.055f, 0.96f, 0.055f), railSteel, false);
            }
        }

        /// <summary>
        /// What lies outside the windows of one wall: the crater floor, four cradles in two rows, the stars and the planet
        /// that the bridge shows for this port. The planet fills 42 degrees, as Mars does from Phobos.
        /// </summary>
        private void BuildWindowView(Transform root, List<RoomWindow> wall, float elev)
        {
            var w = wall[0];
            float mid = 0f;
            for (int i = 0; i < wall.Count; i++) mid += (wall[i].From + wall[i].To) * 0.5f / wall.Count;
            var view = new GameObject("WindowView").transform;
            view.SetParent(root, false);

            float ground = elev - 7.5f;
            Material regolith = UrpMaterialFactory.GetOpaque("CraterFloor", new Color(0.17f, 0.15f, 0.13f), 0.05f, 0f);
            Material lamp = UrpMaterialFactory.GetEmissive("CradleWorkLamp", new Color(1f, 0.86f, 0.62f), new Color(1f, 0.82f, 0.52f) * 2.6f);
            CreateBox(view, "CraterFloor", AtWindow(w, mid, ground - 0.5f, -61f), AlongWindow(w, 240f, 1f, 120f), regolith, false);
            for (int i = 0; i < 4; i++)
            {
                float outM = i < 2 ? 32f : 66f;
                float at = mid + (i % 2 == 0 ? -1f : 1f) * outM * 0.55f;
                Quaternion facing = w.AlongX ? Quaternion.identity : Quaternion.Euler(0f, 90f, 0f);
                SpawnCradle(view, i, AtWindow(w, at, ground + 4.5f, -outM), facing);
                CreateBox(view, $"CradleLamp_{i}", AtWindow(w, at, ground + 8f, -outM + 8f), Vector3.one * 0.5f, lamp, false);
            }
            BuildStars(view, 3f, (rx, ry, rz) => AtWindow(w, mid + (rx - 0.5f) * 600f, elev - 40f + ry * 230f, -290f - rz * 40f));

            var planet = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            planet.name = "WindowViewPlanet";
            planet.transform.SetParent(view, false);
            planet.transform.position = AtWindow(w, mid, elev + 32f, -200f);
            planet.transform.localScale = Vector3.one * 150f;
            var col = planet.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying) Destroy(col);
                else DestroyImmediate(col);
            }
            var mr = planet.GetComponent<MeshRenderer>();
            mr.sharedMaterial = ShipInteriorController.VistaBodyMaterial(Catalog, LoadedPackId.ToLowerInvariant(), out _);
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _viewPlanets.Add(planet.transform);
        }

        /// <summary>65 stars, each at the place that <paramref name="place"/> gives for three random numbers from 0 to 1.</summary>
        private static void BuildStars(Transform parent, float sizeScale, Func<float, float, float, Vector3> place)
        {
            Material starMat = UrpMaterialFactory.GetEmissive("BerthBackdropStar", Color.white, new Color(0.85f, 0.92f, 1.0f) * 2.4f);
            var starsRoot = new GameObject("ExteriorVacuumStarfield").transform;
            starsRoot.SetParent(parent, false);
            var rng = new System.Random(2350);
            for (int s = 0; s < 65; s++)
            {
                Vector3 at = place((float)rng.NextDouble(), (float)rng.NextDouble(), (float)rng.NextDouble());
                CreateBox(starsRoot, $"Star_{s}", at, Vector3.one * (sizeScale * (0.09f + (float)rng.NextDouble() * 0.14f)), starMat, false);
            }
        }

        private void SpawnCradle(Transform parent, int index, Vector3 pos, Quaternion facing)
        {
            if (Catalog != null && Catalog.shipyardCradlePrefab != null)
            {
                PrefabFittingHelper.SpawnCentered(Catalog.shipyardCradlePrefab, parent, $"ShipyardCradle_{index}", pos, facing, 26f, keepColliders: false);
                return;
            }
            // Open skeletal mooring cradle frame when commercial shipyard prefabs are absent
            Material cradleMat = UrpMaterialFactory.GetOpaque("CradleTruss", new Color(0.20f, 0.23f, 0.28f), 0.38f, 0.72f);
            CreateBox(parent, $"CradleKeel_{index}", pos + new Vector3(0f, -4.2f, 0f), new Vector3(1.2f, 0.6f, 22f), cradleMat, false).transform.rotation = facing;
            CreateBox(parent, $"CradleRibFore_{index}", pos + facing * new Vector3(0f, -1.2f, 7.5f), new Vector3(11.5f, 0.5f, 0.7f), cradleMat, false).transform.rotation = facing;
            CreateBox(parent, $"CradleRibAft_{index}", pos + facing * new Vector3(0f, -1.2f, -7.5f), new Vector3(11.5f, 0.5f, 0.7f), cradleMat, false).transform.rotation = facing;
        }

        private bool TryGetUpperStairOpening(AtlasRoomDef room, List<AtlasExitDef> interFloorExits, out float hx0, out float hy0, out float hx1, out float hy1)
        {
            hx0 = hy0 = hx1 = hy1 = 0f;
            if (room.EntryId == "room.c03_arrivals")
            {
                (hx0, hy0, hx1, hy1) = (122f, 143f, 128f, 154f);
                return true;
            }
            if (interFloorExits == null) return false;
            for (int i = 0; i < interFloorExits.Count; i++)
            {
                var ex = interFloorExits[i];
                if (!Pack.Rooms.TryGetValue(ex.FromRoom, out var rA) || !Pack.Rooms.TryGetValue(ex.ToRoom, out var rB))
                    continue;
                AtlasRoomDef upper = rA.FloorIndex > rB.FloorIndex ? rA : rB;
                if (upper != room) continue;

                ComputeInterFloorStairGeometry(ex, rA, rB, out Vector2 topXY, out Vector2 botXY, out _, out _, out bool runAlongX, out float stairWidth);
                float halfW = stairWidth * 0.5f + 0.25f;
                if (runAlongX)
                {
                    hx0 = Mathf.Max(room.MinX + 0.4f, Mathf.Min(topXY.x, botXY.x) - 0.7f);
                    hx1 = Mathf.Min(room.MaxX - 0.4f, Mathf.Max(topXY.x, botXY.x) + 0.7f);
                    hy0 = Mathf.Max(room.MinY + 0.4f, topXY.y - halfW);
                    hy1 = Mathf.Min(room.MaxY - 0.4f, topXY.y + halfW);
                }
                else
                {
                    hx0 = Mathf.Max(room.MinX + 0.4f, topXY.x - halfW);
                    hx1 = Mathf.Min(room.MaxX - 0.4f, topXY.x + halfW);
                    hy0 = Mathf.Max(room.MinY + 0.4f, Mathf.Min(topXY.y, botXY.y) - 0.7f);
                    hy1 = Mathf.Min(room.MaxY - 0.4f, Mathf.Max(topXY.y, botXY.y) + 0.7f);
                }
                return (hx1 - hx0 > 1.5f) && (hy1 - hy0 > 1.5f);
            }
            return false;
        }

        private void ComputeInterFloorStairGeometry(
            AtlasExitDef ex,
            AtlasRoomDef rA,
            AtlasRoomDef rB,
            out Vector2 topXY,
            out Vector2 botXY,
            out float elevTop,
            out float elevBot,
            out bool runAlongX,
            out float stairWidth)
        {
            if (LoadedPackId == "neighborhood.ceres_freeport" && (rA.EntryId == "room.c03_arrivals" || rB.EntryId == "room.c03_arrivals"))
            {
                topXY = new Vector2(125f, 153.5f);
                botXY = new Vector2(125f, 143.5f);
                elevTop = 5.85f;
                elevBot = 0.15f;
                runAlongX = false;
                stairWidth = 4.8f;
                return;
            }

            AtlasRoomDef upper = rA.FloorIndex > rB.FloorIndex ? rA : rB;
            AtlasRoomDef lower = rA.FloorIndex > rB.FloorIndex ? rB : rA;
            elevTop = Pack.GetFloorElevationY(upper.FloorIndex) - 0.15f;
            elevBot = Pack.GetFloorElevationY(lower.FloorIndex) + 0.15f;

            // Clamp stair strictly inside the horizontal intersection of upper & lower rooms so stairs NEVER pierce adjacent walls/floors!
            float ovMinX = Mathf.Max(upper.MinX, lower.MinX);
            float ovMaxX = Mathf.Min(upper.MaxX, lower.MaxX);
            float ovMinY = Mathf.Max(upper.MinY, lower.MinY);
            float ovMaxY = Mathf.Min(upper.MaxY, lower.MaxY);

            bool hasOverlap = (ovMaxX - ovMinX) > 2.0f && (ovMaxY - ovMinY) > 2.0f;
            float boundMinX = hasOverlap ? ovMinX : upper.MinX;
            float boundMaxX = hasOverlap ? ovMaxX : upper.MaxX;
            float boundMinY = hasOverlap ? ovMinY : upper.MinY;
            float boundMaxY = hasOverlap ? ovMaxY : upper.MaxY;

            float spanX = boundMaxX - boundMinX;
            float spanY = boundMaxY - boundMinY;

            Vector3 portalMid = (ex.HasExplicitPortal && ex.PortalB.sqrMagnitude > 0.01f)
                ? (ex.PortalA + ex.PortalB) * 0.5f
                : ex.PortalA;
            float anchorX = ex.HasExplicitPortal ? portalMid.x : (boundMinX + boundMaxX) * 0.5f;
            float anchorY = ex.HasExplicitPortal ? portalMid.z : (boundMinY + boundMaxY) * 0.5f;

            // Orient stair along the longer overlap axis when the Y depth is too shallow (e.g. Aitken Highport l07_exchange <-> l08_receiving).
            runAlongX = spanY < 9.0f && spanX > spanY;
            if (runAlongX)
            {
                stairWidth = Mathf.Clamp(spanY - 1.2f, 2.2f, 4.4f);
                float halfRun = Mathf.Min(4.2f, Mathf.Max(1.4f, spanX * 0.5f - 0.8f));
                float safeY = Mathf.Clamp(anchorY, boundMinY + stairWidth * 0.5f + 0.4f, boundMaxY - stairWidth * 0.5f - 0.4f);
                float safeCx = Mathf.Clamp(anchorX, boundMinX + halfRun + 0.5f, boundMaxX - halfRun - 0.5f);
                topXY = new Vector2(safeCx + halfRun, safeY);
                botXY = new Vector2(safeCx - halfRun, safeY);
            }
            else
            {
                stairWidth = Mathf.Clamp(spanX - 1.2f, 2.2f, 4.8f);
                float halfRun = Mathf.Min(4.2f, Mathf.Max(1.4f, spanY * 0.5f - 0.8f));
                float safeX = Mathf.Clamp(anchorX, boundMinX + stairWidth * 0.5f + 0.4f, boundMaxX - stairWidth * 0.5f - 0.4f);
                float safeCy = Mathf.Clamp(anchorY, boundMinY + halfRun + 0.5f, boundMaxY - halfRun - 0.5f);
                topXY = new Vector2(safeX, safeCy + halfRun);
                botXY = new Vector2(safeX, safeCy - halfRun);
            }
        }

        private static bool IsPointClearOfRoomDoors(
            int floor,
            float atlasX,
            float atlasY,
            List<(int floor, float yWall, float centerX, AtlasExitDef exit)> hDoors,
            List<(int floor, float xWall, float centerY, AtlasExitDef exit)> vDoors,
            float minClearanceM)
        {
            float minSq = minClearanceM * minClearanceM;
            if (hDoors != null)
            {
                for (int i = 0; i < hDoors.Count; i++)
                {
                    var d = hDoors[i];
                    if (d.floor != floor) continue;
                    float dx = atlasX - d.centerX;
                    float dy = atlasY - d.yWall;
                    if (dx * dx + dy * dy < minSq) return false;
                }
            }
            if (vDoors != null)
            {
                for (int i = 0; i < vDoors.Count; i++)
                {
                    var d = vDoors[i];
                    if (d.floor != floor) continue;
                    float dx = atlasX - d.xWall;
                    float dy = atlasY - d.centerY;
                    if (dx * dx + dy * dy < minSq) return false;
                }
            }
            return true;
        }

        private void DressRoomInterior(
            Transform root,
            AtlasRoomDef room,
            float elev,
            float height,
            List<(int floor, float yWall, float centerX, AtlasExitDef exit)> hDoors,
            List<(int floor, float xWall, float centerY, AtlasExitDef exit)> vDoors,
            bool northIsGlass)
        {
            if (Catalog == null) return;

            // 1. Structural corner support ribs (clear of doorways & central concourse paths)
            if (Catalog.stationSupportProp != null)
            {
                float inset = 0.65f;
                PrefabFittingHelper.SpawnGrounded(Catalog.stationSupportProp, root, "Rib_SW", AtlasToUnity(room.MinX + inset, elev, room.MinY + inset), Quaternion.Euler(0f, 45f, 0f), height - 0.2f, 2.2f, false);
                PrefabFittingHelper.SpawnGrounded(Catalog.stationSupportProp, root, "Rib_SE", AtlasToUnity(room.MaxX - inset, elev, room.MinY + inset), Quaternion.Euler(0f, -45f, 0f), height - 0.2f, 2.2f, false);
                PrefabFittingHelper.SpawnGrounded(Catalog.stationSupportProp, root, "Rib_NW", AtlasToUnity(room.MinX + inset, elev, room.MaxY - inset), Quaternion.Euler(0f, 135f, 0f), height - 0.2f, 2.2f, false);
                PrefabFittingHelper.SpawnGrounded(Catalog.stationSupportProp, root, "Rib_NE", AtlasToUnity(room.MaxX - inset, elev, room.MaxY - inset), Quaternion.Euler(0f, -135f, 0f), height - 0.2f, 2.2f, false);
            }

            // 2. Vertical utility pipe risers tucked strictly in corners clear of every doorway (never hanging in doorway paths!)
            if (Catalog.stationPipeProp != null)
            {
                float pipeY = elev + height - 0.45f;
                float cornerInsetX = Mathf.Min(1.25f, room.Size2D.x * 0.14f);
                float cornerInsetY = Mathf.Min(0.85f, room.Size2D.y * 0.14f);
                float nwX = room.MinX + cornerInsetX;
                float nwY = room.MaxY - cornerInsetY;
                if (!northIsGlass && IsPointClearOfRoomDoors(room.FloorIndex, nwX, nwY, hDoors, vDoors, 3.4f))
                {
                    PrefabFittingHelper.SpawnCentered(Catalog.stationPipeProp, root, "OverheadPipe_NW", AtlasToUnity(nwX, pipeY, nwY), Quaternion.identity, 2.4f, false, scaleUpToTarget: false);
                }
                if (room.EntryId == "room.c02_pressure" || room.EntryId == "room.c14_dockmaster" || room.EntryId == "room.c15_maintenance")
                {
                    float seX = room.MaxX - cornerInsetX;
                    float seY = room.MinY + cornerInsetY;
                    if (IsPointClearOfRoomDoors(room.FloorIndex, seX, seY, hDoors, vDoors, 3.4f))
                    {
                        PrefabFittingHelper.SpawnCentered(Catalog.stationPipeProp, root, "OverheadPipe_SE", AtlasToUnity(seX, pipeY, seY), Quaternion.identity, 2.4f, false, scaleUpToTarget: false);
                    }
                }
            }

            // 3. Wall power console near NE corner (only if clear of doorways and of glass)
            if (Catalog.stationPowerConsoleProp != null && !room.Restricted && !northIsGlass)
            {
                float pwx = room.MaxX - 1.4f;
                float pwy = room.MaxY - 0.7f;
                if (IsPointClearOfRoomDoors(room.FloorIndex, pwx, pwy, hDoors, vDoors, 2.8f))
                    SpawnWallAlignedConsoleProp(Catalog.stationPowerConsoleProp, root, "WallPowerUnit", AtlasToUnity(pwx, elev, pwy), inwardYawDeg: 180f, targetHeightM: 2.0f, maxDimensionM: 2.2f);
            }

            // 4. Room-specific commercial set dressing
            switch (room.EntryId)
            {
                case "room.c01_berth_gallery":
                    // Stacked ready-cargo & batteries along east gallery + static Gllow3D dockworkers watching the cradles
                    SpawnPropCluster(root, AtlasToUnity(room.MaxX - 3.2f, elev, room.MinY + 3.4f), includeBarrels: true, includeBattery: true);
                    SpawnAmbientDockWorker(root, 0, AtlasToUnity(146f, elev, room.MinY + 2.1f), Quaternion.Euler(0f, 180f, 0f), "BerthSpotter_01");
                    SpawnAmbientDockWorker(root, 1, AtlasToUnity(174f, elev, room.MinY + 2.2f), Quaternion.Euler(0f, 195f, 0f), "BerthEngineer_02");
                    break;

                case "room.c03_arrivals":
                    SpawnAmbientDockWorker(root, 2, AtlasToUnity(room.MaxX - 2.4f, elev, room.MinY + 2.8f), Quaternion.Euler(0f, -90f, 0f), "PortWatchGuard");
                    break;

                case "room.c04_concourse":
                    // Central concourse holo-directory pillar (display lifted cleanly above plinth to prevent z-fighting)
                    Material pillarMat = UrpMaterialFactory.GetOpaque("ConcourseKiosk", new Color(0.14f, 0.20f, 0.28f), 0.55f, 0.5f);
                    Material plinthMat = UrpMaterialFactory.GetOpaque("ConcourseKioskPlinth", new Color(0.08f, 0.11f, 0.16f), 0.45f, 0.6f);
                    Vector3 kioskPos = AtlasToUnity(room.Center2D.x, elev, room.Center2D.y);
                    CreateBox(root, "DirectoryBase", kioskPos + Vector3.up * 0.55f, new Vector3(1.8f, 1.1f, 1.8f), pillarMat, true);
                    CreateBox(root, "DirectoryMountPlinth", kioskPos + Vector3.up * 1.125f, new Vector3(1.1f, 0.05f, 1.1f), plinthMat, false);
                    if (Catalog.stationDisplayProp != null)
                        PrefabFittingHelper.SpawnGrounded(Catalog.stationDisplayProp, root, "ConcourseHoloDisplay", kioskPos + Vector3.up * 1.175f, Quaternion.identity, 1.1f, 1.6f, false);
                    break;

                case "room.c07_exchange":
                    if (Catalog.stationDisplayProp != null)
                    {
                        PrefabFittingHelper.SpawnGrounded(Catalog.stationDisplayProp, root, "ExchangeTicker_W", AtlasToUnity(room.MinX + 2.4f, elev + 1.1f, room.MaxY - 0.6f), Quaternion.Euler(0f, 180f, 0f), 1.0f, 1.8f, false);
                        PrefabFittingHelper.SpawnGrounded(Catalog.stationDisplayProp, root, "ExchangeTicker_E", AtlasToUnity(room.MaxX - 3.4f, elev + 1.1f, room.MaxY - 0.6f), Quaternion.Euler(0f, 180f, 0f), 1.0f, 1.8f, false);
                    }
                    SpawnAmbientDockWorker(root, 3, AtlasToUnity(room.MaxX - 2.6f, elev, room.MinY + 3.0f), Quaternion.Euler(0f, -45f, 0f), "ExchangeBroker");
                    break;

                case "room.c08_chandlery":
                case "room.c14_dockmaster":
                    SpawnPropCluster(root, AtlasToUnity(room.MaxX - 2.6f, elev, room.MinY + 2.6f), includeBarrels: true, includeBattery: true);
                    SpawnPropCluster(root, AtlasToUnity(room.MinX + 2.6f, elev, room.MinY + 2.6f), includeBarrels: true, includeBattery: false);
                    break;

                case "room.c10_slack_line":
                    // Crew bar booths & warm amber tables
                    Material boothMat = UrpMaterialFactory.GetOpaque("SlackBooth", new Color(0.28f, 0.17f, 0.13f), 0.35f, 0.2f);
                    Material tableMat = UrpMaterialFactory.GetEmissive("SlackTable", new Color(0.22f, 0.18f, 0.15f), new Color(0.85f, 0.45f, 0.12f) * 0.35f);
                    for (int b = 0; b < 2; b++)
                    {
                        Vector3 bPos = AtlasToUnity(room.MinX + 4.5f + b * 7.5f, elev, room.MinY + 3.6f);
                        CreateBox(root, $"BoothTable_{b}", bPos + Vector3.up * 0.42f, new Vector3(1.6f, 0.84f, 1.1f), tableMat, true);
                        CreateBox(root, $"BoothBenchL_{b}", bPos + new Vector3(-1.35f, 0.28f, 0f), new Vector3(0.65f, 0.56f, 1.4f), boothMat, true);
                        CreateBox(root, $"BoothBenchR_{b}", bPos + new Vector3(1.35f, 0.28f, 0f), new Vector3(0.65f, 0.56f, 1.4f), boothMat, true);
                    }
                    SpawnPropCluster(root, AtlasToUnity(room.MaxX - 2.3f, elev, room.MaxY - 2.3f), includeBarrels: true, includeBattery: false);
                    break;

                default:
                    if (!room.Restricted)
                        SpawnPropCluster(root, AtlasToUnity(room.MaxX - 2.3f, elev, room.MinY + 2.3f), includeBarrels: false, includeBattery: false);
                    break;
            }
        }

        private void SpawnPropCluster(Transform parent, Vector3 basePos, bool includeBarrels, bool includeBattery)
        {
            if (Catalog.stationCrateProp != null)
            {
                PrefabFittingHelper.SpawnGrounded(Catalog.stationCrateProp, parent, "FreightCrate_A", basePos, Quaternion.Euler(0f, 18f, 0f), 1.05f, 1.8f, true);
                PrefabFittingHelper.SpawnGrounded(Catalog.stationCrateProp, parent, "FreightCrate_B", basePos + new Vector3(-1.25f, 0f, 0.35f), Quaternion.Euler(0f, -12f, 0f), 0.85f, 1.5f, true);
            }
            if (includeBarrels && Catalog.stationBarrelProp != null)
            {
                PrefabFittingHelper.SpawnGrounded(Catalog.stationBarrelProp, parent, "Drum_A", basePos + new Vector3(0.95f, 0f, -0.35f), Quaternion.identity, 0.95f, 0.95f, false);
                PrefabFittingHelper.SpawnGrounded(Catalog.stationBarrelProp, parent, "Drum_B", basePos + new Vector3(1.55f, 0f, 0.15f), Quaternion.Euler(0f, 40f, 0f), 0.95f, 0.95f, false);
            }
            if (includeBattery && Catalog.stationBatteryProp != null)
            {
                PrefabFittingHelper.SpawnGrounded(Catalog.stationBatteryProp, parent, "PowerCell", basePos + new Vector3(-0.3f, 0f, -1.05f), Quaternion.Euler(0f, 90f, 0f), 0.85f, 1.3f, false);
            }
        }

        private void SpawnAmbientDockWorker(Transform parent, int index, Vector3 floorPos, Quaternion rot, string label)
        {
            if (Catalog == null || Catalog.ambientWorkerModels == null || Catalog.ambientWorkerModels.Count == 0)
                return;
            int pick = index % Catalog.ambientWorkerModels.Count;
            GameObject mdl = Catalog.ambientWorkerModels[pick];
            if (mdl == null) return;
            Texture albedo = (Catalog.ambientWorkerAlbedos != null && pick < Catalog.ambientWorkerAlbedos.Count)
                ? Catalog.ambientWorkerAlbedos[pick]
                : null;
            PrefabFittingHelper.SpawnGrounded(mdl, parent, label, floorPos, rot, targetHeightM: 1.78f, maxDimensionM: 2.0f, keepColliders: false, overrideAlbedo: albedo);
        }

        private static List<(float start, float end)> SubtractIntervals(float min, float max, List<(float start, float end)> cuts)
        {
            var result = new List<(float start, float end)> { (min, max) };
            if (cuts == null || cuts.Count == 0)
                return result;

            var sorted = new List<(float start, float end)>(cuts);
            sorted.Sort((a, b) => a.start.CompareTo(b.start));

            for (int c = 0; c < sorted.Count; c++)
            {
                float cutStart = sorted[c].start;
                float cutEnd = sorted[c].end;
                if (cutEnd <= cutStart) continue;

                var next = new List<(float start, float end)>(result.Count + 1);
                for (int i = 0; i < result.Count; i++)
                {
                    float s = result[i].start;
                    float e = result[i].end;
                    if (cutEnd <= s || cutStart >= e)
                    {
                        next.Add((s, e));
                    }
                    else
                    {
                        if (cutStart > s + 0.05f) next.Add((s, cutStart));
                        if (cutEnd < e - 0.05f) next.Add((cutEnd, e));
                    }
                }
                result = next;
                if (result.Count == 0) break;
            }
            return result;
        }

        private void BuildHorizontalWallIfCanonical(
            Transform parent,
            AtlasRoomDef room,
            float yCoord,
            bool isSouthOfRoom,
            float elev,
            float height,
            Color wallTint,
            bool isRockCut,
            List<(int floor, float yWall, float centerX, AtlasExitDef exit)> hDoors,
            List<RoomWindow> windows)
        {
            // Subtract ONLY the exact spans owned by adjacent south neighbors (prevents both double walls AND partial-overlap voids!).
            var neighborCuts = new List<(float start, float end)>();
            if (isSouthOfRoom)
            {
                foreach (var other in Pack.Rooms.Values)
                {
                    if (other != room && other.FloorIndex == room.FloorIndex &&
                        Mathf.Abs(other.MaxY - yCoord) < 0.2f)
                    {
                        float ovMin = Mathf.Max(room.MinX, other.MinX);
                        float ovMax = Mathf.Min(room.MaxX, other.MaxX);
                        if (ovMax - ovMin > 0.2f)
                            neighborCuts.Add((ovMin, ovMax));
                    }
                }
            }

            foreach (var w in windows)
            {
                if (w.AlongX && w.Inward > 0f == isSouthOfRoom) neighborCuts.Add((w.From, w.To));
            }

            var ownedSpans = SubtractIntervals(room.MinX, room.MaxX, neighborCuts);
            if (ownedSpans.Count == 0)
                return;

            // Collect ALL doorways along this horizontal wall edge (multi-door walls like Stickney Concourse cut every door!).
            float doorHeight = 3.1f;
            var doorIntervals = new List<(float start, float end)>();
            foreach (var d in hDoors)
            {
                if (d.floor == room.FloorIndex && Mathf.Abs(d.yWall - yCoord) < 0.25f &&
                    d.centerX > room.MinX + 0.5f && d.centerX < room.MaxX - 0.5f)
                {
                    float halfW = (d.exit.Mode == "open" ? 7.5f : 4.2f) * 0.5f;
                    float ds = Mathf.Max(room.MinX + 0.1f, d.centerX - halfW);
                    float de = Mathf.Min(room.MaxX - 0.1f, d.centerX + halfW);
                    if (de - ds > 0.5f)
                        doorIntervals.Add((ds, de));
                }
            }

            int segIdx = 0;
            int lintelIdx = 0;
            float lintelH = Mathf.Max(0.3f, height - doorHeight);

            for (int s = 0; s < ownedSpans.Count; s++)
            {
                float spanMin = ownedSpans[s].start;
                float spanMax = ownedSpans[s].end;
                var spanDoors = new List<(float start, float end)>();
                for (int d = 0; d < doorIntervals.Count; d++)
                {
                    float ds = Mathf.Max(spanMin, doorIntervals[d].start);
                    float de = Mathf.Min(spanMax, doorIntervals[d].end);
                    if (de - ds > 0.4f)
                        spanDoors.Add((ds, de));
                }

                var solidSegs = SubtractIntervals(spanMin, spanMax, spanDoors);
                for (int k = 0; k < solidSegs.Count; k++)
                {
                    float w = solidSegs[k].end - solidSegs[k].start;
                    if (w <= 0.15f) continue;
                    string segName = solidSegs.Count == 1 && spanDoors.Count == 0 ? "Wall_H" : $"Wall_H_Seg_{segIdx++}";
                    CreateBox(parent, segName, AtlasToUnity((solidSegs[k].start + solidSegs[k].end) * 0.5f, elev + height * 0.5f, yCoord),
                        new Vector3(w, height, 0.32f), GetWallMaterialForSpan(room.EntryId, wallTint, w, height, isRockCut), true);
                }

                for (int d = 0; d < spanDoors.Count; d++)
                {
                    float dw = spanDoors[d].end - spanDoors[d].start;
                    float dcx = (spanDoors[d].start + spanDoors[d].end) * 0.5f;
                    string lintelName = lintelIdx == 0 ? "Wall_H_Lintel" : $"Wall_H_Lintel_{lintelIdx}";
                    lintelIdx++;
                    CreateBox(parent, lintelName, AtlasToUnity(dcx, elev + doorHeight + lintelH * 0.5f, yCoord),
                        new Vector3(dw, lintelH, 0.32f), GetWallMaterialForSpan(room.EntryId, wallTint, dw, lintelH, isRockCut), true);
                }
            }
        }

        private void BuildVerticalWallIfCanonical(
            Transform parent,
            AtlasRoomDef room,
            float xCoord,
            bool isWestOfRoom,
            float elev,
            float height,
            Color wallTint,
            bool isRockCut,
            List<(int floor, float xWall, float centerY, AtlasExitDef exit)> vDoors,
            List<RoomWindow> windows)
        {
            // Subtract ONLY the exact spans owned by adjacent west neighbors.
            var neighborCuts = new List<(float start, float end)>();
            if (isWestOfRoom)
            {
                foreach (var other in Pack.Rooms.Values)
                {
                    if (other != room && other.FloorIndex == room.FloorIndex &&
                        Mathf.Abs(other.MaxX - xCoord) < 0.2f)
                    {
                        float ovMin = Mathf.Max(room.MinY, other.MinY);
                        float ovMax = Mathf.Min(room.MaxY, other.MaxY);
                        if (ovMax - ovMin > 0.2f)
                            neighborCuts.Add((ovMin, ovMax));
                    }
                }
            }

            foreach (var w in windows)
            {
                if (!w.AlongX && w.Inward > 0f == isWestOfRoom) neighborCuts.Add((w.From, w.To));
            }

            var ownedSpans = SubtractIntervals(room.MinY, room.MaxY, neighborCuts);
            if (ownedSpans.Count == 0)
                return;

            // Collect ALL doorways along this vertical wall edge.
            float doorHeight = 3.1f;
            var doorIntervals = new List<(float start, float end)>();
            foreach (var d in vDoors)
            {
                if (d.floor == room.FloorIndex && Mathf.Abs(d.xWall - xCoord) < 0.25f &&
                    d.centerY > room.MinY + 0.5f && d.centerY < room.MaxY - 0.5f)
                {
                    float halfW = (d.exit.Mode == "open" ? 8.0f : 4.2f) * 0.5f;
                    float ds = Mathf.Max(room.MinY + 0.1f, d.centerY - halfW);
                    float de = Mathf.Min(room.MaxY - 0.1f, d.centerY + halfW);
                    if (de - ds > 0.5f)
                        doorIntervals.Add((ds, de));
                }
            }

            int segIdx = 0;
            int lintelIdx = 0;
            float lintelH = Mathf.Max(0.3f, height - doorHeight);

            for (int s = 0; s < ownedSpans.Count; s++)
            {
                float spanMin = ownedSpans[s].start;
                float spanMax = ownedSpans[s].end;
                var spanDoors = new List<(float start, float end)>();
                for (int d = 0; d < doorIntervals.Count; d++)
                {
                    float ds = Mathf.Max(spanMin, doorIntervals[d].start);
                    float de = Mathf.Min(spanMax, doorIntervals[d].end);
                    if (de - ds > 0.4f)
                        spanDoors.Add((ds, de));
                }

                var solidSegs = SubtractIntervals(spanMin, spanMax, spanDoors);
                for (int k = 0; k < solidSegs.Count; k++)
                {
                    float len = solidSegs[k].end - solidSegs[k].start;
                    if (len <= 0.15f) continue;
                    string segName = solidSegs.Count == 1 && spanDoors.Count == 0 ? "Wall_V" : $"Wall_V_Seg_{segIdx++}";
                    CreateBox(parent, segName, AtlasToUnity(xCoord, elev + height * 0.5f, (solidSegs[k].start + solidSegs[k].end) * 0.5f),
                        new Vector3(0.32f, height, len), GetWallMaterialForSpan(room.EntryId, wallTint, len, height, isRockCut), true);
                }

                for (int d = 0; d < spanDoors.Count; d++)
                {
                    float dw = spanDoors[d].end - spanDoors[d].start;
                    float dcy = (spanDoors[d].start + spanDoors[d].end) * 0.5f;
                    string lintelName = lintelIdx == 0 ? "Wall_V_Lintel" : $"Wall_V_Lintel_{lintelIdx}";
                    lintelIdx++;
                    CreateBox(parent, lintelName, AtlasToUnity(xCoord, elev + doorHeight + lintelH * 0.5f, dcy),
                        new Vector3(0.32f, lintelH, dw), GetWallMaterialForSpan(room.EntryId, wallTint, dw, lintelH, isRockCut), true);
                }
            }
        }

        private void BuildPortalTriggers(
            List<(int floor, float yWall, float centerX, AtlasExitDef exit)> hDoors,
            List<(int floor, float xWall, float centerY, AtlasExitDef exit)> vDoors,
            List<AtlasExitDef> interFloorExits,
            List<AtlasExitDef> nonAdjacentExits)
        {
            var portalsRoot = new GameObject("ExitPortals").transform;
            portalsRoot.SetParent(transform, false);

            foreach (var d in hDoors)
            {
                if (!Pack.Rooms.TryGetValue(d.exit.FromRoom, out var rA) || !Pack.Rooms.TryGetValue(d.exit.ToRoom, out var rB))
                    continue;
                float elev = Pack.GetFloorElevationY(d.floor);
                Vector3 pos = AtlasToUnity(d.centerX, elev + 1.5f, d.yWall);
                Vector3 axis = rB.Center2D.y > rA.Center2D.y ? Vector3.forward : Vector3.back;
                CreatePortalTrigger(portalsRoot, d.exit, pos, new Vector3(4.0f, 3.0f, 1.6f), axis, horizontal: true);
            }

            foreach (var d in vDoors)
            {
                if (!Pack.Rooms.TryGetValue(d.exit.FromRoom, out var rA) || !Pack.Rooms.TryGetValue(d.exit.ToRoom, out var rB))
                    continue;
                float elev = Pack.GetFloorElevationY(d.floor);
                Vector3 pos = AtlasToUnity(d.xWall, elev + 1.5f, d.centerY);
                Vector3 axis = rB.Center2D.x > rA.Center2D.x ? Vector3.right : Vector3.left;
                CreatePortalTrigger(portalsRoot, d.exit, pos, new Vector3(1.6f, 3.0f, 4.0f), axis, horizontal: false);
            }

            // Spawn explicit transit portal arches for non-adjacent same-floor exits (e.g. OOC exit.hall_simulator_lobby)
            if (nonAdjacentExits != null)
            {
                for (int i = 0; i < nonAdjacentExits.Count; i++)
                {
                    var ex = nonAdjacentExits[i];
                    if (!Pack.Rooms.TryGetValue(ex.FromRoom, out var rA) || !Pack.Rooms.TryGetValue(ex.ToRoom, out var rB))
                        continue;
                    SpawnTransitPortalArch(portalsRoot, ex, rA, rB, isForward: true);
                    SpawnTransitPortalArch(portalsRoot, ex, rB, rA, isForward: false);
                }
            }

            // Build walkable 3D steel staircases / spoke ramps for every inter-floor exit in the pack
            Material stairMat = UrpMaterialFactory.GetOpaque("SteelStair", new Color(0.28f, 0.30f, 0.33f), 0.5f, 0.7f);
            if (interFloorExits != null)
            {
                for (int s = 0; s < interFloorExits.Count; s++)
                {
                    var ex = interFloorExits[s];
                    if (!Pack.Rooms.TryGetValue(ex.FromRoom, out var rA) || !Pack.Rooms.TryGetValue(ex.ToRoom, out var rB))
                        continue;

                    ComputeInterFloorStairGeometry(ex, rA, rB, out Vector2 topXY, out Vector2 botXY, out float elevTop, out float elevBot, out bool runAlongX, out float stairWidth);
                    var stairRoot = new GameObject($"InterFloorStair_{ex.EntryId}").transform;
                    stairRoot.SetParent(transform, false);
                    int steps = 18;
                    Vector3 stepScale = runAlongX ? new Vector3(0.72f, 0.34f, stairWidth) : new Vector3(stairWidth, 0.34f, 0.72f);
                    for (int i = 0; i < steps; i++)
                    {
                        float t = (i + 0.5f) / steps;
                        float y = Mathf.Lerp(elevTop, elevBot, t);
                        float ax = Mathf.Lerp(topXY.x, botXY.x, t);
                        float ay = Mathf.Lerp(topXY.y, botXY.y, t);
                        CreateBox(stairRoot, $"Step_{i}", AtlasToUnity(ax, y, ay), stepScale, stairMat, true);
                    }

                    // Architectural dark-steel stair side stringers & handrails
                    Material railMat = UrpMaterialFactory.GetOpaque("StairRailSteel", new Color(0.20f, 0.23f, 0.27f), 0.32f, 0.65f);
                    Vector3 topMid = AtlasToUnity(topXY.x, elevTop + 0.85f, topXY.y);
                    Vector3 botMid = AtlasToUnity(botXY.x, elevBot + 0.85f, botXY.y);
                    Vector3 spanDelta = botMid - topMid;
                    float spanLen = spanDelta.magnitude;
                    if (spanLen > 0.5f)
                    {
                        Quaternion slopeRot = Quaternion.LookRotation(spanDelta.normalized, Vector3.up);
                        Vector3 midCenter = (topMid + botMid) * 0.5f;
                        Vector3 sideOffset = runAlongX
                            ? new Vector3(0f, 0f, stairWidth * 0.5f + 0.06f)
                            : new Vector3(stairWidth * 0.5f + 0.06f, 0f, 0f);
                        var railL = CreateBox(stairRoot, "StairRail_L", midCenter - sideOffset, new Vector3(0.10f, 0.12f, spanLen), railMat, false);
                        railL.transform.rotation = slopeRot;
                        var railR = CreateBox(stairRoot, "StairRail_R", midCenter + sideOffset, new Vector3(0.10f, 0.12f, spanLen), railMat, false);
                        railR.transform.rotation = slopeRot;
                    }

                    Vector2 midXY = (topXY + botXY) * 0.5f;
                    Vector3 trigAxis = (botMid - topMid).sqrMagnitude > 0.01f ? (botMid - topMid).normalized : (Vector3.down + Vector3.back).normalized;
                    Vector3 trigSize = runAlongX ? new Vector3(3.0f, 3.0f, stairWidth) : new Vector3(stairWidth, 3.0f, 3.0f);
                    CreatePortalTrigger(
                        portalsRoot,
                        ex,
                        AtlasToUnity(midXY.x, (elevTop + elevBot) * 0.5f, midXY.y),
                        trigSize,
                        trigAxis,
                        horizontal: !runAlongX);
                }
            }
        }

        /// <summary>Where the arch stands that leads to a room with no shared wall.</summary>
        private Vector3 TransitArchFloor(AtlasRoomDef srcRoom, AtlasRoomDef dstRoom, out bool onVerticalWall)
        {
            float elev = Pack.GetFloorElevationY(srcRoom.FloorIndex);
            Vector2 delta = dstRoom.Center2D - srcRoom.Center2D;
            float px, py;
            onVerticalWall = Mathf.Abs(delta.x) >= Mathf.Abs(delta.y);
            if (onVerticalWall)
            {
                px = delta.x >= 0f ? srcRoom.MaxX - 1.15f : srcRoom.MinX + 1.15f;
                py = srcRoom.Center2D.y;
            }
            else
            {
                px = srcRoom.Center2D.x;
                py = delta.y >= 0f ? srcRoom.MaxY - 1.15f : srcRoom.MinY + 1.15f;
            }
            return AtlasToUnity(px, elev, py);
        }

        private void SpawnTransitPortalArch(Transform parent, AtlasExitDef ex, AtlasRoomDef srcRoom, AtlasRoomDef dstRoom, bool isForward)
        {
            Vector2 delta = dstRoom.Center2D - srcRoom.Center2D;
            Vector3 floorPos = TransitArchFloor(srcRoom, dstRoom, out bool onVerticalWall);
            string suffix = isForward ? "Fwd" : "Rev";
            var root = new GameObject($"TransitPortal_{ex.EntryId}_{suffix}");
            root.transform.SetParent(parent, false);
            root.transform.position = floorPos;
            root.transform.localScale = Vector3.one;

            var bc = root.AddComponent<BoxCollider>();
            bc.isTrigger = true;
            bc.center = new Vector3(0f, 1.5f, 0f);
            bc.size = onVerticalWall ? new Vector3(1.6f, 3.0f, 3.2f) : new Vector3(3.2f, 3.0f, 1.6f);

            // Visual arch posts + lintel + destination sign
            Vector3 postOff = onVerticalWall ? new Vector3(0f, 1.5f, 1.4f) : new Vector3(1.4f, 1.5f, 0f);
            Vector3 postMirror = onVerticalWall ? new Vector3(0f, 1.5f, -1.4f) : new Vector3(-1.4f, 1.5f, 0f);
            Material portalMat = DoorSteel();
            CreateBox(root.transform, "TransitPost_A", floorPos + postOff, new Vector3(0.18f, 3.0f, 0.18f), portalMat, false);
            CreateBox(root.transform, "TransitPost_B", floorPos + postMirror, new Vector3(0.18f, 3.0f, 0.18f), portalMat, false);
            Vector3 lintelScale = onVerticalWall ? new Vector3(0.22f, 0.22f, 3.0f) : new Vector3(3.0f, 0.22f, 0.22f);
            CreateBox(root.transform, "TransitLintel", floorPos + new Vector3(0f, 3.05f, 0f), lintelScale, portalMat, false);
            AddDoorLine(root.transform, floorPos + new Vector3(0f, 2.94f, 0f), 2.6f, alongX: !onVerticalWall);

            string label = isForward ? ex.ForwardLabel : ex.ReverseLabel;
            string cmd = TacSimContentLoader.FormatSafeExitCommand(isForward ? ex.ForwardCommand : ex.ReverseCommand);
            string revCmd = TacSimContentLoader.FormatSafeExitCommand(isForward ? ex.ReverseCommand : ex.ForwardCommand);
            float signYaw = onVerticalWall ? (delta.x >= 0f ? 90f : -90f) : (delta.y >= 0f ? 0f : 180f);
            CreateWorldSign(root.transform, $"TRANSIT -> {(label ?? dstRoom.Name).ToUpperInvariant()}", floorPos + new Vector3(0f, 3.45f, 0f), Quaternion.Euler(0f, signYaw, 0f), 1.9f, new Color(0.45f, 0.95f, 1f));

            var trig = root.AddComponent<ExitPortalTrigger>();
            trig.roomA = srcRoom.EntryId;
            trig.roomB = dstRoom.EntryId;
            trig.commandAToB = cmd ?? string.Empty;
            trig.commandBToA = revCmd ?? string.Empty;
            trig.labelAToB = label;
            trig.labelBToA = isForward ? ex.ReverseLabel : ex.ForwardLabel;
            trig.axisAToB = new Vector3(delta.x, 0f, delta.y).normalized;
            trig.isLocked = ex.Locked;
            trig.OnPortalCrossed = (p, target, c) => OnPortalCrossed?.Invoke(p, target, c);

            if (!string.IsNullOrEmpty(cmd))
            {
                var wi = root.AddComponent<WorldInteractable>();
                wi.kind = InteractableKind.GenericCommand;
                wi.promptTitle = $"Transit to {dstRoom.Name}";
                wi.promptSubtitle = $"Step through transit arch ({cmd})";
                wi.commandOrKey = cmd;
                wi.maxInteractDistance = 4.2f;
                wi.OnInteracted = item => OnInteractableTriggered?.Invoke(item);
            }
        }

        /// <summary>The plain steel of every door frame that stands open.</summary>
        private static Material DoorSteel() =>
            UrpMaterialFactory.GetOpaque("DoorwayJambFrame", new Color(0.20f, 0.25f, 0.31f), 0.55f, 0.55f);

        /// <summary>A thin dim line of light on the underside of a door header.</summary>
        private static void AddDoorLine(Transform door, Vector3 undersideOfHeader, float length, bool alongX) =>
            CreateBox(door, "DoorHeaderLine", undersideOfHeader, alongX ? new Vector3(length, 0.02f, 0.04f) : new Vector3(0.04f, 0.02f, length),
                UrpMaterialFactory.GetEmissive("DoorHeaderLine", InteriorLighting.DoorLine, InteriorLighting.DoorLine), false);

        private void CreatePortalTrigger(Transform parent, AtlasExitDef ex, Vector3 pos, Vector3 boxSize, Vector3 axisAToB, bool horizontal)
        {
            var go = new GameObject($"Portal_{ex.EntryId}");
            go.transform.SetParent(parent, false);
            go.transform.position = pos;

            var bc = go.AddComponent<BoxCollider>();
            bc.isTrigger = true;
            bc.size = boxSize;

            var trig = go.AddComponent<ExitPortalTrigger>();
            trig.roomA = ex.FromRoom;
            trig.roomB = ex.ToRoom;
            trig.commandAToB = TacSimContentLoader.FormatSafeExitCommand(ex.ForwardCommand) ?? string.Empty;
            trig.commandBToA = TacSimContentLoader.FormatSafeExitCommand(ex.ReverseCommand) ?? string.Empty;
            trig.labelAToB = ex.ForwardLabel;
            trig.labelBToA = ex.ReverseLabel;
            trig.axisAToB = axisAToB;
            trig.isLocked = ex.Locked;
            trig.OnPortalCrossed = (p, target, cmd) => OnPortalCrossed?.Invoke(p, target, cmd);

            bool isStairOrLadder = ex.Mode == "stair" || ex.Mode == "ladder";

            // Symmetric flanking doorway jambs strictly outside the 4.0m walkthrough opening (no center struts narrowing doorways!)
            if (!isStairOrLadder)
            {
                Vector3 floorCenter = new Vector3(pos.x, pos.y - boxSize.y * 0.5f, pos.z);
                if (ex.Locked)
                {
                    // Always place a solid physics bulkhead blocker across locked doorways so the player avatar cannot walk into a restricted room
                    Vector3 blockerSize = horizontal ? new Vector3(4.3f, 3.2f, 0.36f) : new Vector3(0.36f, 3.2f, 4.3f);
                    Material sealedMat = UrpMaterialFactory.GetOpaque("SealedBulkheadLeaf", new Color(0.24f, 0.20f, 0.20f), new Color(0.24f, 0.20f, 0.20f).r, 0.65f);
                    CreateBox(go.transform, "SealedBulkheadBlocker", floorCenter + Vector3.up * 1.6f, blockerSize, sealedMat, withCollider: true);
                    if (Catalog != null && Catalog.stationLockedDoor != null)
                    {
                        SpawnAlignedDoorwayPrefab(Catalog.stationLockedDoor, go.transform, "LockedBulkheadDoor", floorCenter, horizontal, 3.1f, 4.2f, keepColliders: true);
                    }
                    else
                    {
                        Material lockedPostMat = UrpMaterialFactory.GetEmissive("LockedDoorGlow", new Color(0.55f, 0.14f, 0.12f), new Color(1.0f, 0.25f, 0.18f) * 1.1f);
                        Vector3 stripOffset = horizontal ? new Vector3(boxSize.x * 0.5f + 0.12f, 0f, 0f) : new Vector3(0f, 0f, boxSize.z * 0.5f + 0.12f);
                        CreateBox(go.transform, "DoorPost_A", pos - stripOffset, new Vector3(0.18f, boxSize.y, 0.18f), lockedPostMat, false);
                        CreateBox(go.transform, "DoorPost_B", pos + stripOffset, new Vector3(0.18f, boxSize.y, 0.18f), lockedPostMat, false);
                    }
                }
                else
                {
                    Material jambMat = DoorSteel();
                    float halfOpening = Mathf.Max(2.05f, (horizontal ? boxSize.x : boxSize.z) * 0.5f + 0.10f);
                    Vector3 jambOffset = horizontal ? new Vector3(halfOpening, 0f, 0f) : new Vector3(0f, 0f, halfOpening);
                    Vector3 jambSize = horizontal ? new Vector3(0.24f, boxSize.y + 0.2f, 0.42f) : new Vector3(0.42f, boxSize.y + 0.2f, 0.24f);
                    Vector3 lintelSize = horizontal ? new Vector3(halfOpening * 2f + 0.24f, 0.24f, 0.44f) : new Vector3(0.44f, 0.24f, halfOpening * 2f + 0.24f);

                    CreateBox(go.transform, "DoorJamb_A", pos - jambOffset, jambSize, jambMat, false);
                    CreateBox(go.transform, "DoorJamb_B", pos + jambOffset, jambSize, jambMat, false);
                    CreateBox(go.transform, "DoorHeaderBeam", new Vector3(pos.x, floorCenter.y + boxSize.y + 0.12f, pos.z), lintelSize, jambMat, false);
                    AddDoorLine(go.transform, floorCenter + Vector3.up * boxSize.y, halfOpening * 2f - 0.4f, alongX: horizontal);
                }

                SpawnDoorwayDestinationLintels(go.transform, ex, pos, boxSize, axisAToB, horizontal);
            }
        }

        private void SpawnDoorwayDestinationLintels(Transform portalRoot, AtlasExitDef ex, Vector3 pos, Vector3 boxSize, Vector3 axisAToB, bool horizontal)
        {
            if (Pack == null || ex == null) return;
            float lintelY = pos.y + boxSize.y * 0.5f + 0.34f;
            Vector3 normal = axisAToB.sqrMagnitude > 0.01f
                ? new Vector3(axisAToB.x, 0f, axisAToB.z).normalized
                : (horizontal ? Vector3.forward : Vector3.right);
            float backingWidth = horizontal ? 3.2f : 0.14f;
            float backingDepth = horizontal ? 0.14f : 3.2f;
            Material backingMat = UrpMaterialFactory.GetOpaque("DoorLintelBacking", new Color(0.05f, 0.08f, 0.12f), 0.25f, 0.45f);

            if (ex.Locked)
            {
                Color redCol = new Color(1.0f, 0.36f, 0.30f);
                Quaternion rotA = Quaternion.LookRotation(normal, Vector3.up);
                Quaternion rotB = Quaternion.LookRotation(-normal, Vector3.up);
                CreateBox(portalRoot, "LockedLintelStrip", new Vector3(pos.x, lintelY, pos.z), new Vector3(backingWidth, 0.42f, backingDepth), backingMat, false);
                CreateWorldSign(portalRoot, "RESTRICTED — SEALED", new Vector3(pos.x, lintelY, pos.z) - normal * 0.24f, rotA, 1.35f, redCol);
                CreateWorldSign(portalRoot, "RESTRICTED — SEALED", new Vector3(pos.x, lintelY, pos.z) + normal * 0.24f, rotB, 1.35f, redCol);
                DoorwaySignCount += 2;
                return;
            }

            string nameB = Pack.Rooms.TryGetValue(ex.ToRoom, out var roomB) && !string.IsNullOrWhiteSpace(roomB.Name) ? roomB.Name : ex.ForwardLabel;
            string nameA = Pack.Rooms.TryGetValue(ex.FromRoom, out var roomA) && !string.IsNullOrWhiteSpace(roomA.Name) ? roomA.Name : ex.ReverseLabel;
            Color signCol = new Color(0.45f, 0.94f, 1.0f);

            CreateBox(portalRoot, "DoorLintelBacking", new Vector3(pos.x, lintelY, pos.z), new Vector3(backingWidth, 0.42f, backingDepth), backingMat, false);

            // Side facing Room A points toward Room B; side facing Room B points toward Room A
            if (!string.IsNullOrWhiteSpace(nameB))
            {
                Quaternion rotFaceA = Quaternion.LookRotation(normal, Vector3.up);
                CreateWorldSign(portalRoot, $"-> {nameB.ToUpperInvariant()}", new Vector3(pos.x, lintelY, pos.z) - normal * 0.24f, rotFaceA, 1.45f, signCol);
                DoorwaySignCount++;
            }
            if (!string.IsNullOrWhiteSpace(nameA))
            {
                Quaternion rotFaceB = Quaternion.LookRotation(-normal, Vector3.up);
                CreateWorldSign(portalRoot, $"-> {nameA.ToUpperInvariant()}", new Vector3(pos.x, lintelY, pos.z) + normal * 0.24f, rotFaceB, 1.45f, signCol);
                DoorwaySignCount++;
            }
        }

        private static void SpawnAlignedDoorwayPrefab(
            GameObject prefab,
            Transform parent,
            string instanceName,
            Vector3 floorCenter,
            bool horizontalWallAlongX,
            float targetHeightM,
            float maxDimensionM,
            bool keepColliders)
        {
            var inst = PrefabFittingHelper.SpawnGrounded(prefab, parent, instanceName, floorCenter, Quaternion.identity, targetHeightM, maxDimensionM, keepColliders);
            if (inst == null) return;

            if (PrefabFittingHelper.TryComputeRendererBounds(inst, out Bounds b))
            {
                // A doorway frame/leaf is wider across the doorway opening than it is thick through the wall.
                // Align its wider horizontal axis with the wall tangent (X for horizontal walls, Z for vertical walls)!
                bool wideAlongZ = b.size.z > b.size.x;
                bool needsQuarterTurn = (horizontalWallAlongX && wideAlongZ) || (!horizontalWallAlongX && !wideAlongZ);
                if (needsQuarterTurn)
                {
                    inst.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
                    if (PrefabFittingHelper.TryComputeRendererBounds(inst, out Bounds bRot))
                    {
                        inst.transform.position += new Vector3(floorCenter.x - bRot.center.x, floorCenter.y - bRot.min.y, floorCenter.z - bRot.center.z);
                    }
                }
            }
        }

        private void BuildCountersAndServiceDesks(
            List<(int floor, float yWall, float centerX, AtlasExitDef exit)> hDoors,
            List<(int floor, float xWall, float centerY, AtlasExitDef exit)> vDoors)
        {
            Material counterMat = UrpMaterialFactory.GetOpaque("Counter", new Color(0.26f, 0.22f, 0.19f), 0.55f, 0.35f);
            Material displayPlinthMat = UrpMaterialFactory.GetOpaque("CounterDisplayPlinth", new Color(0.09f, 0.12f, 0.16f), 0.45f, 0.6f);
            var roomsWithCounter = new HashSet<string>(StringComparer.Ordinal);
            const float counterDepth = 1.05f;
            const float deskDisplayLiftM = 0.065f;
            const float deskConsoleLiftM = 0.025f;

            foreach (var feat in Pack.Features)
            {
                if (feat.FeatureKind != "counter") continue;
                roomsWithCounter.Add(feat.RoomId);
                float elev = Pack.GetFloorElevationY(feat.FloorIndex);
                float rawMidX = (feat.PointA.x + feat.PointB.x) * 0.5f;
                float rawMidY = (feat.PointA.y + feat.PointB.y) * 0.5f;
                float rawLen = Vector2.Distance(feat.PointA, feat.PointB);
                float counterLen = Mathf.Clamp(rawLen * 0.42f, 2.2f, 10.5f);

                float placedX = rawMidX;
                float placedY = rawMidY;
                if (Pack.Rooms.TryGetValue(feat.RoomId, out var room))
                {
                    float maxAllowedLen = Mathf.Max(2.2f, room.Size2D.x - 6.0f);
                    counterLen = Mathf.Min(counterLen, maxAllowedLen);
                    float halfW = counterLen * 0.5f;
                    float minX = room.MinX + halfW + 2.6f;
                    float maxX = room.MaxX - halfW - 2.6f;
                    placedX = minX <= maxX ? Mathf.Clamp(rawMidX, minX, maxX) : room.Center2D.x;

                    // Keep wide walking clearance (>= 4.6m center-to-door-wall) away from north/south doorways
                    // so counters never crowd doorway thresholds and clerks still have clean standing room behind them.
                    bool hasNorthDoor = false;
                    bool hasSouthDoor = false;
                    if (hDoors != null)
                    {
                        for (int i = 0; i < hDoors.Count; i++)
                        {
                            var d = hDoors[i];
                            if (d.floor != room.FloorIndex) continue;
                            bool overlapsX = d.centerX >= (placedX - halfW - 2.8f) && d.centerX <= (placedX + halfW + 2.8f);
                            if (!overlapsX) continue;
                            if (Mathf.Abs(d.yWall - room.MaxY) < 0.35f) hasNorthDoor = true;
                            if (Mathf.Abs(d.yWall - room.MinY) < 0.35f) hasSouthDoor = true;
                        }
                    }

                    float northDoorClearY = hasNorthDoor ? room.MaxY - Mathf.Min(5.0f, room.Size2D.y * 0.30f) : room.MaxY - 2.2f;
                    float southDoorClearY = hasSouthDoor ? room.MinY + Mathf.Min(5.0f, room.Size2D.y * 0.30f) : room.MinY + 2.2f;
                    if (southDoorClearY <= northDoorClearY)
                        placedY = Mathf.Clamp(rawMidY, southDoorClearY, northDoorClearY);
                    else
                        placedY = room.Center2D.y;

                    // Also keep clear of west/east vertical doorways if the counter approaches either end wall.
                    if (vDoors != null)
                    {
                        for (int i = 0; i < vDoors.Count; i++)
                        {
                            var d = vDoors[i];
                            if (d.floor != room.FloorIndex) continue;
                            if (Mathf.Abs(placedY - d.centerY) > 2.6f) continue;
                            if (Mathf.Abs(d.xWall - room.MinX) < 0.35f && (placedX - halfW) < room.MinX + 3.2f)
                                placedX = Mathf.Min(maxX, room.MinX + halfW + 3.2f);
                            if (Mathf.Abs(d.xWall - room.MaxX) < 0.35f && (placedX + halfW) > room.MaxX - 3.2f)
                                placedX = Mathf.Max(minX, room.MaxX - halfW - 3.2f);
                        }
                    }
                }

                Vector3 mid = AtlasToUnity(placedX, elev + feat.HeightM * 0.5f, placedY);
                BuildCounter($"Counter_{feat.EntryId}", feat.RoomId, mid, new Vector3(counterLen, feat.HeightM, counterDepth), counterMat, placedX, placedY);

                if (Catalog != null)
                {
                    Vector3 counterTop = new Vector3(mid.x, elev + feat.HeightM, mid.z);
                    if (Catalog.stationConsoleProp != null)
                        SpawnWallAlignedConsoleProp(Catalog.stationConsoleProp, transform, $"DeskConsole_{feat.EntryId}", counterTop + new Vector3(-0.65f, deskConsoleLiftM, 0f), inwardYawDeg: 180f, targetHeightM: 0.68f, maxDimensionM: 1.1f);
                    if (Catalog.stationDisplayProp != null)
                    {
                        // Raised dark aluminum plinth + 6.5cm Y lift eliminates coplanar depth-buffer z-fighting against counter top!
                        CreateBox(transform, $"DeskDisplayPlinth_{feat.EntryId}", counterTop + new Vector3(0.65f, 0.022f, 0f), new Vector3(0.76f, 0.044f, 0.46f), displayPlinthMat, false);
                        SpawnWallAlignedConsoleProp(Catalog.stationDisplayProp, transform, $"DeskDisplay_{feat.EntryId}", counterTop + new Vector3(0.65f, deskDisplayLiftM, 0f), inwardYawDeg: 180f, targetHeightM: 0.58f, maxDimensionM: 0.95f);
                    }
                }
            }

            // Ensure service rooms in multi-port packs (Stickney, Aitken, Voltaire, Ligeia) without polyline features still get an interactive desk!
            foreach (var kv in Pack.Rooms)
            {
                if (roomsWithCounter.Contains(kv.Key) || kv.Value.Restricted) continue;
                if (!HasServiceDeskRole(kv.Key)) continue;

                var r = kv.Value;
                float elev = Pack.GetFloorElevationY(r.FloorIndex);
                float deskLen = Mathf.Min(3.4f, Mathf.Max(2.2f, r.Size2D.x - 5.2f));
                float deskX = r.Center2D.x;
                float deskY = r.MaxY - 2.6f;

                bool northDoorBlocks = false;
                if (hDoors != null)
                {
                    for (int i = 0; i < hDoors.Count; i++)
                    {
                        var d = hDoors[i];
                        if (d.floor == r.FloorIndex &&
                            Mathf.Abs(d.yWall - r.MaxY) < 0.35f &&
                            Mathf.Abs(d.centerX - deskX) < deskLen * 0.5f + 2.8f)
                        {
                            northDoorBlocks = true;
                            break;
                        }
                    }
                }
                if (northDoorBlocks)
                    deskY = Mathf.Clamp(r.MaxY - Mathf.Min(4.8f, r.Size2D.y * 0.32f), r.MinY + 2.6f, r.MaxY - 2.6f);

                Vector3 deskPos = AtlasToUnity(deskX, elev + 0.55f, deskY);
                BuildCounter($"PortDesk_{r.EntryId}", r.EntryId, deskPos, new Vector3(deskLen, 1.1f, counterDepth), counterMat, deskX, deskY);
            }

            // Berth Gallery Airlock Boarding Hatch across ANY corridor port!
            string galleryEntry = Pack.GetBerthGalleryRoomEntry();
            if (!string.IsNullOrEmpty(galleryEntry) && Pack.Rooms.TryGetValue(galleryEntry, out var gallery))
            {
                float elev = Pack.GetFloorElevationY(gallery.FloorIndex);
                float lockAtlasX = galleryEntry == "room.c01_berth_gallery" ? 125f : gallery.MinX + Mathf.Min(15f, gallery.Size2D.x * 0.3f);
                Vector3 lockPos = AtlasToUnity(lockAtlasX, elev, gallery.MinY + 1.2f);
                var lockRoot = new GameObject("BerthAirlockBoardingGate");
                lockRoot.transform.SetParent(transform, false);
                lockRoot.transform.position = lockPos;

                Material lockMat = UrpMaterialFactory.GetOpaque("AirlockRing", new Color(0.25f, 0.30f, 0.36f), 0.5f, 0.7f);
                Material greenBeacon = UrpMaterialFactory.GetEmissive("AirlockReady", new Color(0.1f, 0.5f, 0.25f), new Color(0.2f, 1.0f, 0.45f) * 2.0f);
                CreateBox(lockRoot.transform, "CollarFrame", lockPos + Vector3.up * 1.6f, new Vector3(2.8f, 3.2f, 0.6f), lockMat, true);
                if (Catalog != null && Catalog.shipAirlockDoorPrefab != null)
                {
                    PrefabFittingHelper.SpawnGrounded(Catalog.shipAirlockDoorPrefab, lockRoot.transform, "VattalusAirlockHatch", lockPos + new Vector3(0f, 0f, 0.22f), Quaternion.identity, 3.15f, 3.6f, keepColliders: false);
                }
                CreateBox(lockRoot.transform, "SealBeacon", lockPos + new Vector3(0f, 3.35f, 0.25f), new Vector3(1.8f, 0.22f, 0.22f), greenBeacon, false);
                CreateWorldSign(lockRoot.transform, "CRADLE 01 — UMBILICAL LOCK", lockPos + new Vector3(0f, 3.75f, 0.3f), Quaternion.Euler(0f, 180f, 0f), 2.5f, new Color(0.35f, 1f, 0.65f));

                _airlockBoardInteractable = lockRoot.AddComponent<WorldInteractable>();
                _airlockBoardInteractable.kind = InteractableKind.AirlockBoard;
                _airlockBoardInteractable.promptTitle = "Cycle Airlock & Board Ship";
                _airlockBoardInteractable.promptSubtitle = "Step aboard your chartered hull (+ship/board)";
                _airlockBoardInteractable.commandOrKey = "+ship/board";
                _airlockBoardInteractable.maxInteractDistance = 4.5f;
                _airlockBoardInteractable.OnInteracted = item => OnInteractableTriggered?.Invoke(item);
            }
        }

        private static bool HasServiceDeskRole(string roomId)
        {
            if (string.IsNullOrEmpty(roomId)) return false;
            string low = roomId.ToLowerInvariant();
            return low.Contains("registry") || low.Contains("exchange") || low.Contains("chandlery") ||
                   low.Contains("commissary") || low.Contains("victualling") || low.Contains("clearing") ||
                   low.Contains("dockmaster") || low.Contains("harbourmaster") || low.Contains("service") ||
                   TacSimShops.CountersIn(roomId).Count > 0;
        }

        /// <summary>Builds the counter of a room: one box, or for several uses as many boxes end to end, which together have its size.</summary>
        private void BuildCounter(string name, string roomId, Vector3 mid, Vector3 size, Material mat, float atlasX, float atlasY)
        {
            _roomCounters[roomId] = new StationCounterFootprint(roomId, atlasX, atlasY, size.x * 0.5f, size.z * 0.5f, mid.y + size.y * 0.5f);
            var uses = UsesOfCounter(roomId);
            int count = Mathf.Max(1, uses.Count);
            var parts = new List<(string Shop, float CenterAtlasX)>();
            float width = size.x / count;
            for (int i = 0; i < count; i++)
            {
                float fromMid = (i + 0.5f) * width - size.x * 0.5f;
                var box = CreateBox(transform, count == 1 ? name : $"{name}_{i + 1}", mid + new Vector3(fromMid, 0f, 0f), new Vector3(width, size.y, size.z), mat, true);
                if (uses.Count == 0) continue;
                parts.Add((uses[i].Shop, atlasX + fromMid));
                AttachServiceDeskInteractable(box, roomId, atlasX + fromMid, uses[i]);
            }
            if (parts.Count > 1) _counterParts[roomId] = parts;
        }

        /// <summary>The uses of a room's counter from west to east: the desk of the room itself, and then its shops.</summary>
        private List<(string Title, string Subtitle, string Command, string Shop)> UsesOfCounter(string roomId)
        {
            var uses = new List<(string Title, string Subtitle, string Command, string Shop)>();
            var shops = TacSimShops.CountersIn(roomId);
            string title = null;
            string subtitle = null;
            string cmd = null;
            string low = (roomId ?? string.Empty).ToLowerInvariant();

            if (low.Contains("registry"))
            {
                title = "Registry & Co-op Desk";
                subtitle = "Charter terms, prospecting licences (+licence), or hull enrolment";
                cmd = "desk:coop";
            }
            else if (shops.Count == 0 && (low.Contains("exchange") || low.Contains("receiving")))
            {
                title = $"{Pack.Name} Commodity Exchange";
                subtitle = "Browse live volatiles, concentrate, ore & alloy lots";
                cmd = "desk:exchange";
            }
            else if (shops.Count == 0 && (low.Contains("chandlery") || low.Contains("commissary") || low.Contains("victualling")))
            {
                title = "Stores, Chandlery & Bunkering";
                subtitle = "Provisions (crew-days) & reaction mass schedule";
                cmd = "desk:chandlery";
            }
            else if (low.Contains("clearing"))
            {
                title = "Clearing House Teller";
                subtitle = "Check Luna-mirrored credit balance (+credit)";
                cmd = "+credit";
            }
            else if (low.Contains("dockmaster") || low.Contains("harbourmaster"))
            {
                title = "Harbourmaster / Sailing-Plan Counter";
                subtitle = "Review corridor departures & captain's standing orders";
                cmd = "desk:dockmaster";
            }
            else if (low.Contains("service"))
            {
                title = "Yard Refit & Service Desk";
                subtitle = "Refit Dray-P Prospector (+coop/refit prospector), yard works (+works) & rig status (+tv)";
                cmd = "desk:refit";
            }

            if (title != null) uses.Add((title, subtitle, cmd, null));
            foreach (var (id, name, goods) in shops) uses.Add((name, goods, TacSimShops.Desk + id, id));
            return uses;
        }

        private void AttachServiceDeskInteractable(GameObject counterGo, string roomId, float atlasX, (string Title, string Subtitle, string Command, string Shop) use)
        {
            var wi = counterGo.AddComponent<WorldInteractable>();
            _desks.Add((roomId, use.Shop, wi));
            wi.kind = InteractableKind.StationServiceDesk;
            wi.promptTitle = use.Title;
            wi.promptSubtitle = use.Subtitle;
            wi.commandOrKey = use.Command;
            wi.maxInteractDistance = 4.2f;
            if (!string.IsNullOrEmpty(roomId) &&
                _roomCounters.TryGetValue(roomId, out var cf) &&
                Pack != null && Pack.Rooms.TryGetValue(roomId, out var room))
            {
                float elev = Pack.GetFloorElevationY(room.FloorIndex);
                float sideSign = room.Center2D.y > cf.CenterAtlasY + 0.25f ? 1f : -1f;
                float ringAtlasY = Mathf.Clamp(
                    cf.CenterAtlasY + sideSign * (cf.HalfDepthY + 0.72f),
                    room.MinY + 0.9f,
                    room.MaxY - 0.9f);
                wi.hasCustomTargetRingWorldPos = true;
                wi.customTargetRingWorldPos = AtlasToUnity(atlasX, elev, ringAtlasY);
            }
            wi.OnInteracted = item => OnInteractableTriggered?.Invoke(item);
        }

        /// <summary>
        /// Hangs a gold ◆ over the desk of the room that a quest needs, and takes it off any other. It is a plate
        /// and no letter, because the font of the signs has no such letter. Of a counter with several uses it is over the shop that
        /// trades <paramref name="good"/>, and over the room's own desk when the quest is there for no good.
        /// </summary>
        public void MarkQuestDesk(string roomEntryId, string good = "")
        {
            _questDeskRoom = roomEntryId;
            _questDeskGood = good ?? string.Empty;
            if (_questDeskMark != null)
            {
                if (Application.isPlaying) Destroy(_questDeskMark);
                else DestroyImmediate(_questDeskMark);
                _questDeskMark = null;
            }
            if (!TryGetRoomCounterFootprint(roomEntryId, out var desk)) return;
            _questDeskMark = new GameObject("QuestDeskMark");
            _questDeskMark.transform.SetParent(transform, false);
            string shop = _questDeskGood.Length > 0 ? TacSimShops.CounterFor(roomEntryId, good) : null;
            float atlasX = desk.CenterAtlasX;
            if (_counterParts.TryGetValue(roomEntryId, out var parts) && (shop != null || _questDeskGood.Length == 0))
            {
                int part = parts.FindIndex(one => one.Shop == shop);
                if (part >= 0) atlasX = parts[part].CenterAtlasX;
            }
            _questDeskMark.transform.position = AtlasToUnity(atlasX, desk.TopWorldY + 1.15f, desk.CenterAtlasY);
            _questDeskMark.AddComponent<WorldBillboard>();
            Material gold = UrpMaterialFactory.GetEmissive("QuestDeskMark", new Color(0.60f, 0.48f, 0.08f), new Color(1.0f, 0.84f, 0.16f) * 1.4f);
            var plate = CreateBox(_questDeskMark.transform, "Plate", _questDeskMark.transform.position, new Vector3(0.34f, 0.34f, 0.05f), gold, false);
            plate.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);
        }

        private void BuildOocSimulatorCentreProps()
        {
            if (LoadedPackId != "neighborhood.ooc_area") return;

            // 1. Simulator Lobby: Red vs Blue Match Selector Console + Return to IC Port Gate (unscaled (1,1,1) roots so TMP signs never stretch!)
            if (Pack.Rooms.TryGetValue("room.simulator_lobby", out var lobby))
            {
                float elev = Pack.GetFloorElevationY(lobby.FloorIndex);
                Vector3 selPos = AtlasToUnity(lobby.Center2D.x + 2.5f, elev, lobby.Center2D.y);

                Material consoleMat = UrpMaterialFactory.GetOpaque("SimLobbyDesk", new Color(0.14f, 0.18f, 0.24f), 0.6f, 0.5f);
                Material redGlow = UrpMaterialFactory.GetEmissive("SimRedBtn", new Color(0.85f, 0.18f, 0.16f), new Color(1.0f, 0.25f, 0.20f) * 2.0f);
                Material blueGlow = UrpMaterialFactory.GetEmissive("SimBlueBtn", new Color(0.16f, 0.45f, 0.92f), new Color(0.22f, 0.58f, 1.0f) * 2.0f);

                var selDesk = new GameObject("SimulatorSelectorConsole");
                selDesk.transform.SetParent(transform, false);
                selDesk.transform.position = selPos;
                selDesk.transform.localScale = Vector3.one;
                CreateBox(selDesk.transform, "SelectorDeskBody", selPos + Vector3.up * 0.58f, new Vector3(3.4f, 1.16f, 1.4f), consoleMat, true);
                CreateBox(selDesk.transform, "RedTeamBeacon", selPos + new Vector3(-0.9f, 1.24f, 0f), new Vector3(0.9f, 0.16f, 0.6f), redGlow, false);
                CreateBox(selDesk.transform, "BlueTeamBeacon", selPos + new Vector3(0.9f, 1.24f, 0f), new Vector3(0.9f, 0.16f, 0.6f), blueGlow, false);
                CreateWorldSign(selDesk.transform, "RED vs BLUE SIMULATOR SELECTOR", selPos + new Vector3(0f, 2.05f, 0f), Quaternion.Euler(0f, 180f, 0f), 2.4f, new Color(1f, 0.88f, 0.45f), standsFree: true);
                var selCol = selDesk.AddComponent<BoxCollider>();
                selCol.center = new Vector3(0f, 0.58f, 0f);
                selCol.size = new Vector3(3.4f, 1.16f, 1.4f);

                var wi = selDesk.AddComponent<WorldInteractable>();
                wi.kind = InteractableKind.StationServiceDesk;
                wi.promptTitle = "Open Red vs Blue Simulator Console";
                wi.promptSubtitle = "Pick Red/Blue Team, Tank/Biped Unit, AI Wingmen & Start Match";
                wi.commandOrKey = "desk:sim_lobby";
                wi.maxInteractDistance = 4.6f;
                wi.OnInteracted = item => OnInteractableTriggered?.Invoke(item);

                // Return to IC Port kiosk (unscaled (1,1,1) root)
                Vector3 icPos = AtlasToUnity(lobby.MinX + 2.4f, elev, lobby.MinY + 2.4f);
                var icStand = new GameObject("ReturnToIcKiosk");
                icStand.transform.SetParent(transform, false);
                icStand.transform.position = icPos;
                icStand.transform.localScale = Vector3.one;
                CreateBox(icStand.transform, "IcKioskBody", icPos + Vector3.up * 0.9f, new Vector3(1.2f, 1.8f, 0.6f),
                    UrpMaterialFactory.GetEmissive("IcGate", new Color(0.12f, 0.42f, 0.34f), new Color(0.20f, 0.90f, 0.65f) * 1.3f), true);
                CreateWorldSign(icStand.transform, "RETURN TO IC PORT (+IC)", icPos + new Vector3(0f, 2.25f, 0f), Quaternion.identity, 2.0f, new Color(0.45f, 1f, 0.78f), standsFree: true);
                var icCol = icStand.AddComponent<BoxCollider>();
                icCol.center = new Vector3(0f, 0.9f, 0f);
                icCol.size = new Vector3(1.2f, 1.8f, 0.6f);
                var icWi = icStand.AddComponent<WorldInteractable>();
                icWi.kind = InteractableKind.GenericCommand;
                icWi.promptTitle = "Return to IC Corridor Port";
                icWi.promptSubtitle = "Step back to your stamped IC berth (+ic)";
                icWi.commandOrKey = "+ic";
                icWi.maxInteractDistance = 4.0f;
                icWi.OnInteracted = item => OnInteractableTriggered?.Invoke(item);
            }

            // 2. Spawn 6 Red Sim Pods in room.sim_red & 6 Blue Sim Pods in room.sim_blue!
            SpawnTeamSimPods("room.sim_red", isRed: true);
            SpawnTeamSimPods("room.sim_blue", isRed: false);
        }

        private void SpawnTeamSimPods(string roomEntryId, bool isRed)
        {
            if (!Pack.Rooms.TryGetValue(roomEntryId, out var room)) return;
            float elev = Pack.GetFloorElevationY(room.FloorIndex);

            Color teamCol = isRed ? new Color(0.86f, 0.20f, 0.18f) : new Color(0.18f, 0.50f, 0.94f);
            Material podShell = UrpMaterialFactory.GetOpaque(isRed ? "RedPodShell" : "BluePodShell", new Color(0.19f, 0.22f, 0.26f), 0.52f, 0.65f);
            Material stripeMat = UrpMaterialFactory.GetEmissive(isRed ? "RedPodStripe" : "BluePodStripe", teamCol, teamCol * 2.1f);
            string teamWord = isRed ? "RED" : "BLUE";

            // Bold team wall stripe across back wall
            float stripeY = isRed ? room.MaxY - 0.22f : room.MinY + 0.22f;
            CreateBox(transform, $"{teamWord}_WallBanner", AtlasToUnity(room.Center2D.x, elev + 2.4f, stripeY), new Vector3(Mathf.Max(4f, room.Size2D.x - 1.5f), 0.45f, 0.12f), stripeMat, false);

            for (int i = 0; i < 6; i++)
            {
                int slot = i + 1;
                int colIdx = i % 3;
                int rowIdx = i / 3;
                float px = Mathf.Lerp(room.MinX + 4.2f, room.MaxX - 4.2f, colIdx / 2f);
                float py = Mathf.Lerp(room.MinY + 4.5f, room.MaxY - 4.5f, rowIdx == 0 ? 0.22f : 0.78f);
                Vector3 podPos = AtlasToUnity(px, elev, py);

                var podGo = new GameObject($"{teamWord}_Pod_{slot}");
                podGo.transform.SetParent(transform, false);
                podGo.transform.position = podPos;
                podGo.transform.localScale = Vector3.one;
                CreateBox(podGo.transform, "PodShell", podPos + Vector3.up * 1.35f, new Vector3(2.1f, 2.7f, 2.3f), podShell, true);
                CreateBox(podGo.transform, "TeamChevron", podPos + new Vector3(0f, 2.45f, 1.18f), new Vector3(1.65f, 0.28f, 0.08f), stripeMat, false);
                CreateWorldSign(podGo.transform, $"{teamWord} {slot}", podPos + new Vector3(0f, 3.05f, 0f), Quaternion.identity, 2.6f, teamCol, standsFree: true);
                var podCol = podGo.AddComponent<BoxCollider>();
                podCol.center = new Vector3(0f, 1.35f, 0f);
                podCol.size = new Vector3(2.1f, 2.7f, 2.3f);

                var wi = podGo.AddComponent<WorldInteractable>();
                wi.kind = InteractableKind.SimulatorPodBoard;
                wi.promptTitle = $"Climb Into {teamWord} Pod {slot}";
                wi.promptSubtitle = "Board armored cockpit pod & launch 3D Arena (BOARD)";
                wi.commandOrKey = $"pod:{teamWord.ToLowerInvariant()}:{slot}";
                wi.maxInteractDistance = 3.8f;
                wi.OnInteracted = item => OnInteractableTriggered?.Invoke(item);
            }
        }

        private void BuildExteriorBerthCradles()
        {
            string galleryEntry = Pack.GetBerthGalleryRoomEntry();
            float galleryMinY = 110f;
            float galleryMinX = 110f;
            float galleryMaxX = 210f;
            float galleryElev = 4.5f;
            if (!string.IsNullOrEmpty(galleryEntry) && Pack.Rooms.TryGetValue(galleryEntry, out var gal))
            {
                galleryMinY = gal.MinY;
                galleryMinX = gal.MinX;
                galleryMaxX = gal.MaxX;
                galleryElev = Pack.GetFloorElevationY(gal.FloorIndex) - 0.6f;
            }

            var berthsRoot = new GameObject("ExteriorFloodlitCradles").transform;
            berthsRoot.SetParent(transform, false);

            Material cradleMat = UrpMaterialFactory.GetOpaque("CradleTruss", new Color(0.20f, 0.23f, 0.28f), 0.38f, 0.72f);
            Material darkCradleMat = UrpMaterialFactory.GetOpaque("UnlitSquadronTruss", new Color(0.06f, 0.08f, 0.11f), 0.25f, 0.6f);
            Material hullMat = UrpMaterialFactory.GetOpaque("DrayHullPlate", new Color(0.48f, 0.46f, 0.42f), 0.38f, 0.55f);
            Material beaconRed = UrpMaterialFactory.GetEmissive("BerthNavLight", new Color(0.9f, 0.2f, 0.15f), new Color(1f, 0.25f, 0.18f) * 2.2f);

            // Backdrop starfield pinpoints beyond the cradles so the window clearly opens onto deep space
            BuildStars(berthsRoot, 1f, (rx, ry, rz) => AtlasToUnity(
                Mathf.Lerp(galleryMinX - 35f, galleryMaxX + 35f, rx), galleryElev - 6f + ry * 24f, galleryMinY - 42f - rz * 55f));

            string[] defaultNames = { "CRADLE 01 — SLACK WATER", "CRADLE 02 — COLD COMFORT", "CRADLE 03 — NINTH LEDGER", "CRADLE 04 — PATIENCE WEN", "CRADLE 05 — TALLY HO" };
            Material boomSteel = UrpMaterialFactory.GetOpaque("MooringBoomSteel", new Color(0.16f, 0.19f, 0.23f), 0.35f, 0.72f);
            int cradleCount = 5;
            for (int i = 0; i < cradleCount; i++)
            {
                float cx = Mathf.Lerp(galleryMinX + 12f, galleryMaxX - 16f, i / (float)(cradleCount - 1));
                Vector3 cPos = AtlasToUnity(cx, galleryElev + 1.8f, galleryMinY - 22.0f);
                SpawnCradle(berthsRoot, i, cPos, Quaternion.identity);

                // Sleek dark-steel docking collar boom connecting station exterior bulkhead to cradle bow (no giant orange blocks!)
                Vector3 stationAnchor = AtlasToUnity(cx, galleryElev + 0.8f, galleryMinY - 5.2f);
                CreateBox(berthsRoot, $"DockingBoom_{i}", stationAnchor, new Vector3(0.42f, 0.34f, 9.6f), boomSteel, false);
                CreateBox(berthsRoot, $"DockingCollarRing_{i}", stationAnchor + new Vector3(0f, 0f, -4.8f), new Vector3(1.35f, 1.15f, 0.35f), cradleMat, false);
                CreateBox(berthsRoot, $"CradleBeacon_{i}", stationAnchor + new Vector3(-0.62f, 0.58f, -4.8f), new Vector3(0.14f, 0.14f, 0.14f), beaconRed, false);

                // Hard floodlight illuminating the moored hull so it stands out brightly through the glass!
                var floodGo = new GameObject($"CradleFloodlight_{i}");
                floodGo.transform.SetParent(berthsRoot, false);
                floodGo.transform.position = cPos + new Vector3(3.5f, 8.5f, 11.5f);
                var pt = floodGo.AddComponent<Light>();
                pt.type = LightType.Point;
                pt.range = 36f;
                pt.intensity = 7.5f;
                pt.color = new Color(0.86f, 0.94f, 1.0f);

                GameObject hullPrefab = (i % 2 == 0 && Catalog != null && Catalog.drayExteriorHullPrefab != null)
                    ? Catalog.drayExteriorHullPrefab
                    : (i == 4 && Catalog != null && Catalog.corvetteExteriorPrefab != null)
                    ? Catalog.corvetteExteriorPrefab
                    : (Catalog != null ? Catalog.visitingFreighterPrefab : null);

                Quaternion shipYaw = Quaternion.Euler(0f, (i % 2 == 0) ? -14f : 12f, 0f);
                GameObject shipGo = hullPrefab != null
                    ? PrefabFittingHelper.SpawnCentered(hullPrefab, berthsRoot, $"CradledHull_{i + 1}", cPos, shipYaw, 20f, keepColliders: false)
                    : BuildSculptedDrayExterior(berthsRoot, cPos, hullMat, cradleMat, $"CradledDray_{i + 1}");
                if (shipGo != null)
                {
                    var hullAnims = shipGo.GetComponentsInChildren<Animator>(true);
                    for (int ai = 0; ai < hullAnims.Length; ai++) hullAnims[ai].enabled = false;
                    var legacyAnims = shipGo.GetComponentsInChildren<Animation>(true);
                    for (int ai = 0; ai < legacyAnims.Length; ai++) { legacyAnims[ai].Stop(); legacyAnims[ai].enabled = false; }
                }

                if (i == 0 && shipGo != null) _dockedShipVisual = shipGo.transform;
                _cradleHullObjects.Add(shipGo);

                // Hull callsign sign framed cleanly above each moored ship
                var signTmp = CreateTmp3D(berthsRoot, $"CradleHullSign_{i}", Vector3.zero, defaultNames[i], 2.7f, new Color(0.72f, 0.94f, 1f));
                signTmp.rectTransform.sizeDelta = new Vector2(16f, 2.2f);
                signTmp.transform.position = cPos + new Vector3(0f, 7.4f, 9.5f);
                signTmp.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
                _cradleHullSigns.Add(signTmp);

                if (i < 2 && Catalog != null && Catalog.collectorDronePrefab != null)
                {
                    var drone = PrefabFittingHelper.SpawnCentered(
                        Catalog.collectorDronePrefab,
                        berthsRoot,
                        $"YardTenderDrone_{i}",
                        cPos + new Vector3(7.4f, 3.6f, 6.0f),
                        Quaternion.Euler(0f, -125f, 0f),
                        3.6f,
                        keepColliders: false);
                    if (drone != null) _berthDrones.Add((drone.transform, drone.transform.position.y));
                }
            }

            // "The dark": distant unlit working & Squadron berths continuing beyond the floodlit cradles (using real shipyard gantries, never flat grey slabs!)
            for (int u = 0; u < 2; u++)
            {
                Vector3 darkPos = AtlasToUnity(galleryMaxX + 16f + u * 24f, galleryElev + 1.0f, galleryMinY - 28f - u * 10f);
                if (Catalog != null && Catalog.shipyardCradlePrefab != null)
                {
                    PrefabFittingHelper.SpawnCentered(Catalog.shipyardCradlePrefab, berthsRoot, $"UnlitSquadronCradle_{u}", darkPos, Quaternion.Euler(0f, -10f, 0f), 24f, keepColliders: false);
                }
                else
                {
                    CreateBox(berthsRoot, $"UnlitTrussSpine_{u}", darkPos + new Vector3(0f, -3.5f, 0f), new Vector3(0.8f, 0.5f, 18f), darkCradleMat, false);
                    CreateBox(berthsRoot, $"UnlitTrussArch_{u}", darkPos + new Vector3(0f, 2.5f, 4f), new Vector3(9.5f, 0.45f, 0.45f), darkCradleMat, false);
                }
            }

            // Animated 3D Exterior Port Traffic Shuttles / Dockyard Tugs transiting the deep-space orbital lane beyond the cradles
            BuildExteriorPortTrafficShuttles(berthsRoot, galleryMinX, galleryMaxX, galleryMinY, galleryElev);
        }

        private void BuildExteriorPortTrafficShuttles(Transform berthsRoot, float galleryMinX, float galleryMaxX, float galleryMinY, float galleryElev)
        {
            var trafficRoot = new GameObject("ExteriorPortTraffic").transform;
            trafficRoot.SetParent(berthsRoot, false);

            Material shuttleHull = UrpMaterialFactory.GetOpaque("PortShuttleHull", new Color(0.56f, 0.60f, 0.66f), 0.45f, 0.60f);
            Material shuttleTrim = UrpMaterialFactory.GetOpaque("PortShuttleTrim", new Color(0.22f, 0.26f, 0.32f), 0.50f, 0.70f);
            Material driveGlow = UrpMaterialFactory.GetEmissive("PortShuttlePlume", new Color(0.32f, 0.88f, 1.0f), new Color(0.40f, 0.96f, 1.0f) * 2.4f);
            Material portRed = UrpMaterialFactory.GetEmissive("PortShuttleNavRed", new Color(1f, 0.22f, 0.18f), new Color(1f, 0.3f, 0.22f) * 2.2f);
            Material stbdGreen = UrpMaterialFactory.GetEmissive("PortShuttleNavGrn", new Color(0.20f, 1f, 0.42f), new Color(0.28f, 1f, 0.50f) * 2.2f);

            float laneMinX = galleryMinX - 55f;
            float laneMaxX = galleryMaxX + 55f;
            for (int i = 0; i < 3; i++)
            {
                bool eastbound = (i % 2) == 0;
                float startX = eastbound ? laneMinX : laneMaxX;
                float endX = eastbound ? laneMaxX : laneMinX;
                float baseY = galleryElev + 3.2f + i * 3.8f;
                float baseZ = galleryMinY - 38f - i * 8.5f;

                var root = new GameObject($"PortTrafficShuttle_{i + 1}").transform;
                root.SetParent(trafficRoot, false);
                Vector3 initPos = AtlasToUnity(Mathf.Lerp(startX, endX, i * 0.33f), baseY, baseZ);
                root.position = initPos;
                root.rotation = Quaternion.identity;

                float tailSign = eastbound ? -1f : 1f;
                CreateBox(root, "HullCore", initPos, new Vector3(4.6f, 1.0f, 1.5f), shuttleHull, false);
                CreateBox(root, "WingPods", initPos, new Vector3(1.8f, 0.42f, 3.4f), shuttleTrim, false);
                CreateBox(root, "DrivePlume", initPos + new Vector3(tailSign * 2.8f, 0f, 0f), new Vector3(1.4f, 0.52f, 0.62f), driveGlow, false);
                CreateBox(root, "NavLight_Port", initPos + new Vector3(0f, 0.2f, eastbound ? 1.8f : -1.8f), Vector3.one * 0.22f, portRed, false);
                CreateBox(root, "NavLight_Stbd", initPos + new Vector3(0f, 0.2f, eastbound ? -1.8f : 1.8f), Vector3.one * 0.22f, stbdGreen, false);

                _exteriorTraffic.Add(new ExteriorPortShuttle
                {
                    Root = root,
                    StartX = startX,
                    EndX = endX,
                    BaseY = baseY,
                    BaseZ = baseZ,
                    SpeedMps = 6.5f + i * 2.4f,
                    PhaseOffset = i * 0.33f
                });
            }
        }

        private void Update()
        {
            for (int i = 0; i < _berthDrones.Count; i++)
            {
                var entry = _berthDrones[i];
                if (entry.tr == null) continue;
                Vector3 p = entry.tr.position;
                p.y = entry.baseY + Mathf.Sin(Time.time * 1.35f + i * 2.1f) * 0.14f;
                entry.tr.position = p;
            }

            for (int i = 0; i < _exteriorTraffic.Count; i++)
            {
                var sh = _exteriorTraffic[i];
                if (sh?.Root == null) continue;
                float span = Mathf.Max(20f, Mathf.Abs(sh.EndX - sh.StartX));
                float u = Mathf.Repeat(sh.PhaseOffset + (Time.time * sh.SpeedMps) / span, 1f);
                float curX = Mathf.Lerp(sh.StartX, sh.EndX, u);
                float curY = sh.BaseY + Mathf.Sin(Time.time * 0.65f + i * 1.9f) * 0.65f;
                sh.Root.position = AtlasToUnity(curX, curY, sh.BaseZ);
            }

            // Seen from Phobos, Mars turns once in 11 hours of the game: 0.22 degrees a second at the live clock of 24 to 1.
            for (int i = 0; i < _viewPlanets.Count; i++)
            {
                if (_viewPlanets[i] != null)
                    _viewPlanets[i].Rotate(Vector3.up, Time.deltaTime * 0.22f, UnityEngine.Space.Self);
            }

            float dt = Mathf.Max(0.001f, Time.deltaTime);
            foreach (var kv in _spawnedActors)
            {
                var actorGo = kv.Value;
                if (actorGo == null || !_actorTargetPositions.TryGetValue(kv.Key, out Vector3 targetPos))
                    continue;

                Vector3 curPos = actorGo.transform.position;
                if (_actorVia.TryGetValue(kv.Key, out Vector3 door))
                {
                    if ((door - curPos).magnitude > 0.02f) targetPos = door;
                    else _actorVia.Remove(kv.Key);
                }
                Vector3 delta = targetPos - curPos;
                float dist = delta.magnitude;
                _actorSpawners.TryGetValue(kv.Key, out var spawner);

                if (dist > 0.02f)
                {
                    float stepSpeed = Gait.PaceOver(dist);
                    actorGo.transform.position = Vector3.MoveTowards(curPos, targetPos, stepSpeed * dt);
                    Vector3 flat = new Vector3(delta.x, 0f, delta.z);
                    if (flat.sqrMagnitude > 0.001f)
                    {
                        Quaternion face = Quaternion.LookRotation(flat.normalized, Vector3.up);
                        actorGo.transform.rotation = Quaternion.Slerp(actorGo.transform.rotation, face, dt * 8f);
                    }
                    spawner?.UpdateLocomotion(stepSpeed, false, false, dt);
                }
                else
                {
                    actorGo.transform.position = targetPos;
                    float npcLookYaw = 0f;
                    float npcLookPitch = 0f;
                    bool isSpeaking = _actorBillboards.TryGetValue(kv.Key, out var speechBb) && speechBb != null && speechBb.IsSpeechActive;
                    if (PlayerTransform != null)
                    {
                        float curYaw = actorGo.transform.eulerAngles.y;
                        CharacterVisualSpawner.ComputeConversationalAttention(
                            curYaw,
                            targetPos,
                            PlayerTransform.position,
                            isSpeaking,
                            dt,
                            out float nextBodyYaw,
                            out npcLookYaw,
                            out npcLookPitch);
                        if (Mathf.Abs(Mathf.DeltaAngle(curYaw, nextBodyYaw)) > 0.05f)
                            actorGo.transform.rotation = Quaternion.Euler(0f, nextBodyYaw, 0f);
                    }
                    spawner?.UpdateLocomotion(0f, false, false, dt, 0f, 0f, npcLookYaw, 0f, npcLookPitch);
                }
            }

            if (_actorQuestMarkers.Count > 0)
            {
                int idx = 0;
                foreach (var kv in _actorQuestMarkers)
                {
                    if (kv.Value != null)
                    {
                        float bob = Mathf.Sin(Time.time * 3.0f + idx * 0.9f) * 0.08f;
                        kv.Value.transform.localPosition = new Vector3(0f, 0.78f + bob, 0f);
                    }
                    idx++;
                }
            }
        }

        public static GameObject BuildSculptedDrayExterior(Transform parent, Vector3 pos, Material hullMat, Material trimMat, string name)
        {
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.position = pos;
            root.transform.localRotation = Quaternion.identity;

            // Build all structural sub-parts in LOCAL space so rotating parent/cRoot rotates the entire Dray cleanly!
            CreateLocalBox(root.transform, "HullSpine", Vector3.zero, new Vector3(6.2f, 5.2f, 20f), hullMat, false);
            CreateLocalBox(root.transform, "BowCollar", new Vector3(0f, 0.2f, 11.2f), new Vector3(3.8f, 3.8f, 2.6f), trimMat, false);
            CreateLocalBox(root.transform, "PortPod", new Vector3(-4.6f, -0.3f, -1f), new Vector3(3.0f, 4.2f, 13f), hullMat, false);
            CreateLocalBox(root.transform, "StarboardPod", new Vector3(4.6f, -0.3f, -1f), new Vector3(3.0f, 4.2f, 13f), hullMat, false);
            CreateLocalBox(root.transform, "BridgeSuperstructure", new Vector3(0f, 3.4f, 5.5f), new Vector3(4.6f, 2.0f, 5.6f), trimMat, false);
            CreateLocalBox(root.transform, "DriveBell", new Vector3(0f, 0f, -11.8f), new Vector3(4.2f, 4.2f, 3.6f), trimMat, false);
            return root;
        }

        public bool TryMatchStationRoom(MushRoomView rv, out string entryId)
        {
            entryId = null;
            if (rv == null) return false;

            // Dynamically stream any corridor port OR OOC Simulator Centre neighborhood pack when RoomView arrives!
            string incomingPack = rv.Atlas != null && !string.IsNullOrEmpty(rv.Atlas.Pack)
                ? rv.Atlas.Pack
                : (rv.Atlas != null ? rv.Atlas.NeighborhoodPack : null);

            if (string.IsNullOrEmpty(incomingPack) && !string.IsNullOrEmpty(rv.Name))
            {
                string rn = rv.Name.Trim();
                if (string.Equals(rn, "Simulator Lobby", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(rn, "Red Room", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(rn, "Blue Room", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(rn, "Welcome Hall", StringComparison.OrdinalIgnoreCase))
                {
                    incomingPack = "neighborhood.ooc_area";
                }
            }

            if (!string.IsNullOrEmpty(incomingPack) &&
                incomingPack.StartsWith("neighborhood.", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(LoadedPackId, incomingPack, StringComparison.OrdinalIgnoreCase))
            {
                BuildStation(Catalog, incomingPack);
            }

            if (rv.Atlas != null && !string.IsNullOrEmpty(rv.Atlas.Entry) &&
                (Pack == null || Pack.Rooms.ContainsKey(rv.Atlas.Entry)))
            {
                entryId = rv.Atlas.Entry;
                return true;
            }

            // Fallback name match for servers not yet publishing ambient["atlas"]
            if (Pack != null && !string.IsNullOrEmpty(rv.Name))
            {
                string trimmed = rv.Name.Trim();
                foreach (var kv in Pack.Rooms)
                {
                    if (string.Equals(kv.Value.Name, trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        entryId = kv.Key;
                        return true;
                    }
                }
            }
            return false;
        }

        public string ResolveEntryIdForRoomView(MushRoomView rv)
        {
            return TryMatchStationRoom(rv, out string matched) ? matched : ActiveRoomEntryId;
        }

        public void HighlightActiveRoom(string roomEntryId)
        {
            if (string.IsNullOrEmpty(roomEntryId)) return;
            ActiveRoomEntryId = roomEntryId;
            foreach (var kv in _roomLights)
            {
                float lamp = kv.Key == ActiveRoomEntryId ? InteriorLighting.ActiveRoomLamp : InteriorLighting.OtherRoomLamp;
                foreach (var light in kv.Value) light.intensity = lamp;
            }
        }

        public void ApplyRoomView(MushRoomView rv, string selfActorId = null, bool updateHighlight = true)
        {
            if (rv == null) return;
            bool matched = TryMatchStationRoom(rv, out string resolvedEntry);
            if (matched && updateHighlight)
                HighlightActiveRoom(resolvedEntry);

            // Update Berth Gallery airlock prompt with player's live chartered hull name!
            if (rv.TacSim != null && rv.TacSim.Mode == "berth_gallery" && _airlockBoardInteractable != null)
            {
                if (!string.IsNullOrEmpty(rv.TacSim.OwnHullName))
                {
                    _airlockBoardInteractable.promptTitle = rv.TacSim.OwnHullDockedHere
                        ? $"Board {rv.TacSim.OwnHullName}"
                        : $"{rv.TacSim.OwnHullName} (Not Cradled Here)";
                    _airlockBoardInteractable.promptSubtitle = rv.TacSim.OwnHullDockedHere
                        ? $"Cradled at {rv.TacSim.PortEntry} — Press [E] to cycle airlock (+ship/board)"
                        : "Enrol or recall your hull at the Co-op Desk";
                }
                if (_dockedShipVisual != null)
                    _dockedShipVisual.gameObject.SetActive(rv.TacSim.DockedCount > 0 || rv.TacSim.OwnHullDockedHere);
            }

            // Sync visible NPCs & remote players in the room `rv` actually describes (filtering out disabled/dormant placeholders)
            SyncPeople(rv, selfActorId, matched ? resolvedEntry : ActiveRoomEntryId);
        }

        /// <summary>The figures of the people in the room `entry`, and nothing else of the view.</summary>
        public void SyncPeople(MushRoomView rv, string selfActorId, string entry)
        {
            SyncRoomOccupants(rv, selfActorId, entry);
            LinkPeopleToDesks();
            // The people are new; the marks over them come in a frame of their own.
            ApplyQuestMarkers(_lastQuestMarkers, _step6RigRecoveryBlocked);
        }

        public void RefreshQuestMarkersForRecoveryState(bool step6RigRecoveryBlocked)
        {
            if (_step6RigRecoveryBlocked == step6RigRecoveryBlocked) return;
            _step6RigRecoveryBlocked = step6RigRecoveryBlocked;
            if (_lastQuestMarkers != null)
                ApplyQuestMarkers(_lastQuestMarkers, step6RigRecoveryBlocked);
        }

        /// <summary>
        /// Renders or clears floating WoW-style 3D overhead quest markers above live NPCs:
        /// Gold '!' (available), Gold '?' (ready for turn-in), Silver '?' (in progress),
        /// or Coral '!' (Step 3 rig recovery required before turn-in).
        /// Prioritizes `turn_in` -> `available` -> `in_progress` (and guided tour steps ahead of optional
        /// quests at equal urgency) when an NPC has multiple quests.
        /// Also updates the NPC's `[E]` interaction banner prompt so players immediately see quest actions.
        /// </summary>
        public void ApplyQuestMarkers(IReadOnlyList<MushNpcQuestMarker> markers, bool step6RigRecoveryBlocked = false)
        {
            _lastQuestMarkers = markers;
            _step6RigRecoveryBlocked = step6RigRecoveryBlocked;
            var incoming = new Dictionary<string, MushNpcQuestMarker>(StringComparer.Ordinal);
            var keysById = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var keysByName = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            if (markers != null)
            {
                for (int i = 0; i < markers.Count; i++)
                {
                    var m = markers[i];
                    if (m == null) continue;
                    string qKey = !string.IsNullOrEmpty(m.QuestKey) ? m.QuestKey : $"{m.Marker}:{m.QuestTitle}";
                    if (!string.IsNullOrEmpty(m.NpcId))
                    {
                        if (!incoming.TryGetValue(m.NpcId, out var existing) || TacSim.UI.TacSimQuestJournal.CompareQuestMarkers(m, existing) < 0)
                            incoming[m.NpcId] = m;
                        if (!keysById.TryGetValue(m.NpcId, out var idSet))
                        {
                            idSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            keysById[m.NpcId] = idSet;
                        }
                        idSet.Add(qKey);
                    }
                    if (!string.IsNullOrEmpty(m.NpcName))
                    {
                        if (!keysByName.TryGetValue(m.NpcName, out var nameSet))
                        {
                            nameSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            keysByName[m.NpcName] = nameSet;
                        }
                        nameSet.Add(qKey);
                    }
                }
            }

            foreach (var kv in _spawnedActors)
            {
                string actorId = kv.Key;
                GameObject actorGo = kv.Value;
                if (actorGo == null) continue;

                incoming.TryGetValue(actorId, out var marker);
                string dispName = _actorDisplayNames.TryGetValue(actorId, out string dn) ? dn : string.Empty;
                if (marker == null && markers != null && !string.IsNullOrEmpty(dispName))
                {
                    for (int i = 0; i < markers.Count; i++)
                    {
                        var candidate = markers[i];
                        if (candidate != null &&
                            string.Equals(candidate.NpcName, dispName, StringComparison.OrdinalIgnoreCase) &&
                            (marker == null || TacSim.UI.TacSimQuestJournal.CompareQuestMarkers(candidate, marker) < 0))
                        {
                            marker = candidate;
                        }
                    }
                }

                var distinctKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (keysById.TryGetValue(actorId, out var idKeys))
                    distinctKeys.UnionWith(idKeys);
                if (!string.IsNullOrEmpty(dispName) && keysByName.TryGetValue(dispName, out var nameKeys))
                    distinctKeys.UnionWith(nameKeys);
                // The server sends one marker per NPC and carries the total in `quest_count`.
                int reportedQuests = marker != null ? marker.QuestCount : 0;
                int extraQuests = Math.Max(0, Math.Max(distinctKeys.Count, reportedQuests) - 1);

                var wi = actorGo.GetComponent<WorldInteractable>();
                // Somebody in a next room has no mark, whatever the name.
                if (wi != null && !wi.enabled) marker = null;
                string rawActorName = dispName;
                string safeActorName = MushProtocol.EscapeUnityRichText(rawActorName);

                if (marker != null && !string.IsNullOrEmpty(marker.Symbol))
                {
                    _actorQuestMarkerStates[actorId] = marker;
                    bool isRecoverRig = step6RigRecoveryBlocked &&
                                        string.Equals(marker.Marker, "turn_in", StringComparison.OrdinalIgnoreCase) &&
                                        (string.IsNullOrEmpty(marker.QuestKey) ||
                                         marker.QuestKey.IndexOf("surface_mining", StringComparison.OrdinalIgnoreCase) >= 0);
                    if (_actorBillboards.TryGetValue(actorId, out var bb) && bb != null)
                    {
                        if (!_actorQuestMarkers.TryGetValue(actorId, out var tmp) || tmp == null)
                        {
                            tmp = CreateTmp3D(bb.transform, "QuestMarker", new Vector3(0f, 0.78f, 0f), marker.Symbol, 3.2f, Color.yellow, allowRichText: false);
                            tmp.fontStyle = FontStyles.Bold;
                            tmp.rectTransform.sizeDelta = new Vector2(1.4f, 1.4f);
                            _actorQuestMarkers[actorId] = tmp;
                        }
                        if (isRecoverRig)
                        {
                            tmp.text = "!";
                            tmp.color = new Color(1.0f, 0.47f, 0.40f, 1f);
                        }
                        else if (string.Equals(marker.Marker, "passenger", StringComparison.OrdinalIgnoreCase))
                        {
                            tmp.text = "$";
                            tmp.color = new Color(0.28f, 0.96f, 0.56f, 1f);
                        }
                        else if (string.Equals(marker.Marker, "crew_hire", StringComparison.OrdinalIgnoreCase))
                        {
                            tmp.text = "#";
                            tmp.color = new Color(0.32f, 0.88f, 1.0f, 1f);
                        }
                        else
                        {
                            bool isGold = string.Equals(marker.Marker, "available", StringComparison.OrdinalIgnoreCase) ||
                                          string.Equals(marker.Marker, "turn_in", StringComparison.OrdinalIgnoreCase);
                            tmp.text = marker.Symbol;
                            tmp.color = isGold ? new Color(1.0f, 0.84f, 0.16f, 1f) : new Color(0.74f, 0.82f, 0.90f, 1f);
                        }
                        tmp.gameObject.SetActive(true);
                    }

                    if (wi != null)
                    {
                        string stepSuffix = TacSim.UI.TacSimQuestJournal.StepSuffix(TacSim.UI.TacSimQuestJournal.GuidedStepNumber(marker.QuestKey));
                        string moreSuffix = extraQuests > 0 ? $" (+{extraQuests} more)" : string.Empty;
                        if (isRecoverRig)
                        {
                            wi.promptTitle = $"[!] {safeActorName} — Recover Rig First{stepSuffix}";
                            wi.promptSubtitle = $"Stow mined ore ({TacSimRecoverRig.Command}) before turning in{moreSuffix}";
                        }
                        else if (string.Equals(marker.Marker, "passenger", StringComparison.OrdinalIgnoreCase))
                        {
                            wi.promptTitle = $"[$] {safeActorName} — Seeking Passage";
                            wi.promptSubtitle = !string.IsNullOrEmpty(marker.QuestTitle)
                                ? MushProtocol.EscapeUnityRichText(marker.QuestTitle)
                                : "Wants to pay for passage — talk to negotiate";
                        }
                        else if (string.Equals(marker.Marker, "crew_hire", StringComparison.OrdinalIgnoreCase))
                        {
                            wi.promptTitle = $"[#] {safeActorName} — Crew for Hire";
                            wi.promptSubtitle = !string.IsNullOrEmpty(marker.QuestTitle)
                                ? MushProtocol.EscapeUnityRichText(marker.QuestTitle)
                                : "Available for crew hire (+sortie/crew)";
                        }
                        else
                        {
                            string roleTag = string.Equals(marker.Marker, "turn_in", StringComparison.OrdinalIgnoreCase)
                                ? "Turn In Quest"
                                : string.Equals(marker.Marker, "available", StringComparison.OrdinalIgnoreCase)
                                    ? "Quest Available"
                                    : "Quest In Progress";
                            wi.promptTitle = $"[{marker.Symbol}] {safeActorName} — {roleTag}{stepSuffix}";
                            if (!string.IsNullOrEmpty(marker.QuestTitle))
                                wi.promptSubtitle = $"{MushProtocol.EscapeUnityRichText(marker.QuestTitle)}{moreSuffix}";
                            else if (extraQuests > 0)
                                wi.promptSubtitle = $"{roleTag}{moreSuffix}";
                        }
                    }
                }
                else
                {
                    bool hadMarker = _actorQuestMarkerStates.Remove(actorId);
                    if (_actorQuestMarkers.TryGetValue(actorId, out var oldTmp))
                    {
                        if (oldTmp != null)
                        {
                            if (Application.isPlaying) Destroy(oldTmp.gameObject);
                            else DestroyImmediate(oldTmp.gameObject);
                        }
                        _actorQuestMarkers.Remove(actorId);
                    }
                    if (hadMarker && wi != null && !string.IsNullOrEmpty(safeActorName))
                    {
                        wi.promptTitle = $"Talk to {safeActorName}";
                    }
                }
            }
        }

        public void ResetSessionState()
        {
            ClearAllSpawnedActors();
            ClearRemoteAvatars();
            _lastQuestMarkers = null;
            _step6RigRecoveryBlocked = false;
            NextPeople = Array.Empty<MushRoomView>();
            _lastBerthTradeHulls.Clear();
            _hasAuthoritativeBerthHulls = false;
            _roomBoardLines.Clear();
            ApplyCradleLabels(Array.Empty<string>());
        }

        public void ApplyBerthDockedHulls(
            IReadOnlyList<TacSimDockedHullRef> hulls,
            string ownHullId = null,
            string ownHullName = null,
            bool ownHullDockedHere = false)
        {
            _hasAuthoritativeBerthHulls = true;
            _lastBerthTradeHulls.Clear();
            if (hulls != null)
            {
                for (int i = 0; i < hulls.Count; i++)
                {
                    if (hulls[i] != null)
                        _lastBerthTradeHulls.Add(hulls[i]);
                }
            }

            var labels = new List<string>();
            if (ownHullDockedHere && !string.IsNullOrEmpty(ownHullName))
                labels.Add($"CRADLE 01 — {MushProtocol.EscapeUnityRichText(ownHullName.ToUpperInvariant())} [YOUR HULL]");

            for (int i = 0; i < _lastBerthTradeHulls.Count; i++)
            {
                var dh = _lastBerthTradeHulls[i];
                if (string.IsNullOrEmpty(dh.Name)) continue;
                string upper = MushProtocol.EscapeUnityRichText(dh.Name.ToUpperInvariant());
                bool dup = false;
                for (int m = 0; m < labels.Count; m++)
                {
                    if (labels[m].IndexOf(upper, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        dup = true;
                        break;
                    }
                }
                if (!dup)
                {
                    string markSuffix = !string.IsNullOrEmpty(dh.Mark) ? $" ({MushProtocol.EscapeUnityRichText(dh.Mark)})" : string.Empty;
                    bool isOwn = !string.IsNullOrEmpty(ownHullId) && string.Equals(dh.Id, ownHullId, StringComparison.Ordinal);
                    string ownTag = isOwn ? " [YOUR HULL]" : string.Empty;
                    labels.Add($"CRADLE {labels.Count + 1:D2} — {upper}{markSuffix}{ownTag}");
                }
            }

            ApplyCradleLabels(labels);
        }

        private void ApplyCradleLabels(IReadOnlyList<string> mooredLabelsForCradles)
        {
            int count = mooredLabelsForCradles != null ? mooredLabelsForCradles.Count : 0;
            for (int c = 0; c < _cradleHullSigns.Count; c++)
            {
                bool hasShip = c < count;
                if (_cradleHullObjects.Count > c && _cradleHullObjects[c] != null)
                    _cradleHullObjects[c].SetActive(hasShip);
                if (_cradleHullSigns[c] != null)
                {
                    _cradleHullSigns[c].gameObject.SetActive(hasShip);
                    if (hasShip) _cradleHullSigns[c].text = MushProtocol.EscapeUnityRichText(mooredLabelsForCradles[c]);
                }
            }
            if (_dockedShipVisual != null)
                _dockedShipVisual.gameObject.SetActive(count > 0);
        }

        public void AppendBoardLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            if (_roomBoards.TryGetValue(ActiveRoomEntryId, out var tmp) && tmp != null)
            {
                if (!_roomBoardLines.TryGetValue(ActiveRoomEntryId, out var lines))
                {
                    lines = new List<string>();
                    _roomBoardLines[ActiveRoomEntryId] = lines;
                }
                lines.Add(MushProtocol.EscapeUnityRichText(line.Trim()));
                while (lines.Count > 8)
                    lines.RemoveAt(0);
                tmp.text = string.Join("\n", lines);
            }
        }

        /// <summary>
        /// Wave 214: Detects when an actor's spoken line explicitly opens with another present actor's
        /// name or given name followed by `,` or `:` (a colleague referral handoff).
        /// </summary>
        public static bool TryDetectAddressedColleagueId(
            string speakerId,
            string speechText,
            IReadOnlyDictionary<string, string> actorDisplayNames,
            out string colleagueId)
        {
            colleagueId = null;
            if (string.IsNullOrWhiteSpace(speechText) || actorDisplayNames == null || actorDisplayNames.Count < 2)
                return false;
            string trimmed = speechText.TrimStart();
            if (trimmed.StartsWith("hey ", StringComparison.OrdinalIgnoreCase))
                trimmed = trimmed.Substring(4).TrimStart();
            else if (trimmed.StartsWith("hi ", StringComparison.OrdinalIgnoreCase))
                trimmed = trimmed.Substring(3).TrimStart();
            int sep = trimmed.IndexOfAny(new[] { ',', ':' });
            if (sep <= 0 || sep > 48) return false;
            string lead = trimmed.Substring(0, sep).Trim().TrimStart('@');
            if (lead.Length < 2) return false;

            foreach (var kv in actorDisplayNames)
            {
                if (string.Equals(kv.Key, speakerId, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(kv.Value))
                    continue;
                string full = kv.Value.Trim();
                if (string.Equals(full, lead, StringComparison.OrdinalIgnoreCase))
                {
                    colleagueId = kv.Key;
                    return true;
                }
                int space = full.IndexOf(' ');
                if (space >= 2)
                {
                    string first = full.Substring(0, space).Trim('"', '\'');
                    if (string.Equals(first, lead, StringComparison.OrdinalIgnoreCase))
                    {
                        colleagueId = kv.Key;
                        return true;
                    }
                }
            }
            return false;
        }

        public void ShowActorSpeech(string actorId, string actorName, string text)
        {
            string safeText = MushProtocol.EscapeUnityRichText(text);
            if (!string.IsNullOrEmpty(actorId) && _actorBillboards.TryGetValue(actorId, out var bb) && bb != null)
            {
                bb.ShowSpeech(safeText);
                if (_actorSpawners.TryGetValue(actorId, out var sp) && sp != null)
                {
                    bool isHandoff = TryDetectAddressedColleagueId(actorId, text, _actorDisplayNames, out _);
                    sp.TriggerEmote(isHandoff ? CharacterEmoteKind.Handoff : CharacterEmoteKind.Talk, 3.2f);
                }
                return;
            }
            if (!string.IsNullOrWhiteSpace(actorName))
            {
                string trimmed = actorName.Trim();
                foreach (var kv in _actorDisplayNames)
                {
                    if (string.Equals(kv.Value, trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        if (_actorBillboards.TryGetValue(kv.Key, out var b2) && b2 != null)
                            b2.ShowSpeech(safeText);
                        if (_actorSpawners.TryGetValue(kv.Key, out var sp2) && sp2 != null)
                        {
                            bool isHandoff = TryDetectAddressedColleagueId(kv.Key, text, _actorDisplayNames, out _);
                            sp2.TriggerEmote(isHandoff ? CharacterEmoteKind.Handoff : CharacterEmoteKind.Talk, 3.2f);
                        }
                        break;
                    }
                }
            }
        }

        public void SetActorComposing(string actorId, string actorName, bool composing)
        {
            SetActorTransientBubble(actorId, actorName, composing, "...", 8.5f);
        }

        public int RemoteAvatarCountForTests => _remotePlayerAvatars.Count;
        public bool HasRemoteAvatarForTests(string actorId) =>
            !string.IsNullOrEmpty(actorId) && _remotePlayerAvatars.ContainsKey(actorId);

        public void ClearRemoteAvatars()
        {
            if (_remotePlayerAvatars.Count == 0) return;
            var ids = new List<string>(_remotePlayerAvatars.Keys);
            _remotePlayerAvatars.Clear();
            for (int i = 0; i < ids.Count; i++)
                ResetSpawnedRemoteAvatarVisual(ids[i]);
        }

        public void ReconcileRemoteAvatars(HashSet<string> keepActorIds)
        {
            if (_remotePlayerAvatars.Count == 0) return;
            var stale = new List<string>();
            foreach (var kv in _remotePlayerAvatars)
            {
                if (keepActorIds == null || !keepActorIds.Contains(kv.Key))
                    stale.Add(kv.Key);
            }
            for (int i = 0; i < stale.Count; i++)
            {
                _remotePlayerAvatars.Remove(stale[i]);
                ResetSpawnedRemoteAvatarVisual(stale[i]);
            }
        }

        private void ResetSpawnedRemoteAvatarVisual(string actorId)
        {
            if (_actorSpawners.TryGetValue(actorId, out var spawner) && spawner != null)
            {
                string displayName = _actorDisplayNames.TryGetValue(actorId, out var dn) ? dn : actorId;
                bool isMale = TacSimContentLoader.InferIsMale(displayName, null);
                spawner.BuildNpcVisual(Catalog, displayName, isRemotePlayer: true, isMale: isMale);
            }
        }

        public void ApplyRemoteAvatar(string actorId, TacSimAvatarProfile profile)
        {
            if (string.IsNullOrWhiteSpace(actorId)) return;
            // The server says "no look" again with each step. To build the same figure anew is a flash.
            if (profile == null && !_remotePlayerAvatars.ContainsKey(actorId)) return;
            if (profile != null)
                _remotePlayerAvatars[actorId] = profile.Clone();
            else
                _remotePlayerAvatars.Remove(actorId);

            if (_actorSpawners.TryGetValue(actorId, out var spawner) && spawner != null)
            {
                if (profile != null)
                    spawner.BuildAvatarVisual(Catalog, profile);
                else
                    ResetSpawnedRemoteAvatarVisual(actorId);
            }
        }

        public void SetActorThinking(string actorId, string actorName, bool thinking)
        {
            SetActorTransientBubble(actorId, actorName, thinking, "thinking...", 18.0f);
            if (!string.IsNullOrEmpty(actorId) && _actorSpawners.TryGetValue(actorId, out var sp) && sp != null)
            {
                if (thinking) sp.TriggerEmote(CharacterEmoteKind.Think, 18.0f);
                else sp.ClearEmote(CharacterEmoteKind.Think);
                return;
            }
            if (!string.IsNullOrWhiteSpace(actorName))
            {
                string trimmed = actorName.Trim();
                foreach (var kv in _actorDisplayNames)
                {
                    if (string.Equals(kv.Value, trimmed, StringComparison.OrdinalIgnoreCase) &&
                        _actorSpawners.TryGetValue(kv.Key, out var sp2) && sp2 != null)
                    {
                        if (thinking) sp2.TriggerEmote(CharacterEmoteKind.Think, 18.0f);
                        else sp2.ClearEmote(CharacterEmoteKind.Think);
                        break;
                    }
                }
            }
        }

        public string GetActorSpeechText(string actorId)
        {
            if (!string.IsNullOrEmpty(actorId) &&
                _actorBillboards.TryGetValue(actorId, out var bb) &&
                bb != null && bb.IsSpeechActive)
            {
                return bb.CurrentSpeechText;
            }
            return string.Empty;
        }

        private void SetActorTransientBubble(string actorId, string actorName, bool active, string marker, float durationSec)
        {
            if (!string.IsNullOrEmpty(actorId) && _actorBillboards.TryGetValue(actorId, out var bb) && bb != null)
            {
                if (active)
                    bb.ShowSpeech(marker, durationSec);
                else if (bb.SpeechBubbleText != null && bb.SpeechBubbleText.text == marker)
                    bb.SpeechBubbleText.gameObject.SetActive(false);
                return;
            }
            if (!string.IsNullOrWhiteSpace(actorName))
            {
                string trimmed = actorName.Trim();
                foreach (var kv in _actorDisplayNames)
                {
                    if (string.Equals(kv.Value, trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        if (_actorBillboards.TryGetValue(kv.Key, out var b2) && b2 != null)
                        {
                            if (active) b2.ShowSpeech(marker, durationSec);
                            else if (b2.SpeechBubbleText != null && b2.SpeechBubbleText.text == marker) b2.SpeechBubbleText.gameObject.SetActive(false);
                        }
                        break;
                    }
                }
            }
        }

        private void ClearAllSpawnedActors()
        {
            foreach (var kv in _spawnedActors)
            {
                if (kv.Value != null)
                {
                    if (Application.isPlaying) Destroy(kv.Value);
                    else DestroyImmediate(kv.Value);
                }
            }
            _spawnedActors.Clear();
            _actorSpawners.Clear();
            _actorDisplayNames.Clear();
            _actorTargetPositions.Clear();
            _actorRooms.Clear();
            _actorVia.Clear();
            _actorBillboards.Clear();
            _actorQuestMarkers.Clear();
            _actorQuestMarkerStates.Clear();
        }

        /// <summary>The middle of the door that joins two rooms, at the floor.</summary>
        private bool TryGetDoorBetween(string a, string b, out Vector3 door)
        {
            bool Joins(AtlasExitDef exit) => (exit.FromRoom == a && exit.ToRoom == b) || (exit.FromRoom == b && exit.ToRoom == a);
            foreach (var (floor, yWall, centerX, exit) in _builtHorizontalDoors)
            {
                if (!Joins(exit)) continue;
                door = AtlasToUnity(centerX, Pack.GetFloorElevationY(floor), yWall);
                return true;
            }
            foreach (var (floor, xWall, centerY, exit) in _builtVerticalDoors)
            {
                if (!Joins(exit)) continue;
                door = AtlasToUnity(xWall, Pack.GetFloorElevationY(floor), centerY);
                return true;
            }
            door = default;
            return false;
        }

        private void SyncRoomOccupants(MushRoomView rv, string selfActorId, string targetRoomEntry)
        {
            string lookupEntry = !string.IsNullOrEmpty(targetRoomEntry) ? targetRoomEntry : ActiveRoomEntryId;
            if (!Pack.Rooms.TryGetValue(lookupEntry, out var room))
            {
                Pack.Rooms.TryGetValue("room.c03_arrivals", out room);
                if (room == null)
                {
                    ClearAllSpawnedActors();
                    return;
                }
            }

            bool isBerthGallery = lookupEntry.IndexOf("berth_gallery", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  (rv.TacSim != null && rv.TacSim.Mode == "berth_gallery");

            var dockedHullIds = new HashSet<string>(StringComparer.Ordinal);
            var dockedHullNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var mooredLabelsForCradles = new List<string>();

            if (rv.TacSim != null)
            {
                if (rv.TacSim.OwnHullDockedHere && !string.IsNullOrEmpty(rv.TacSim.OwnHullName))
                {
                    string safeOwnHull = MushProtocol.EscapeUnityRichText(rv.TacSim.OwnHullName.ToUpperInvariant());
                    mooredLabelsForCradles.Add($"CRADLE 01 — {safeOwnHull} [YOUR HULL]");
                    if (!string.IsNullOrEmpty(rv.TacSim.OwnHull))
                        dockedHullIds.Add(rv.TacSim.OwnHull);
                }

                // Prefer structured `ambient.tacsim.docked_hulls` or live `port.trade.berth.docked_hulls` from mushd!
                IReadOnlyList<TacSimDockedHullRef> sourceHulls = rv.TacSim.DockedHulls.Count > 0
                    ? (IReadOnlyList<TacSimDockedHullRef>)rv.TacSim.DockedHulls
                    : (_hasAuthoritativeBerthHulls ? (IReadOnlyList<TacSimDockedHullRef>)_lastBerthTradeHulls : rv.TacSim.DockedHulls);
                int hullCap = Math.Min(sourceHulls.Count, MaxMooredCradleHulls);
                for (int h = 0; h < hullCap; h++)
                {
                    var dh = sourceHulls[h];
                    if (!string.IsNullOrEmpty(dh.Id)) dockedHullIds.Add(dh.Id);
                    if (!string.IsNullOrEmpty(dh.Name))
                    {
                        dockedHullNames.Add(dh.Name);
                        string upper = MushProtocol.EscapeUnityRichText(dh.Name.ToUpperInvariant());
                        bool dup = false;
                        for (int m = 0; m < mooredLabelsForCradles.Count; m++)
                        {
                            if (mooredLabelsForCradles[m].IndexOf(upper, StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                dup = true;
                                break;
                            }
                        }
                        if (!dup && mooredLabelsForCradles.Count < MaxMooredCradleHulls)
                        {
                            string markSuffix = !string.IsNullOrEmpty(dh.Mark) ? $" ({MushProtocol.EscapeUnityRichText(dh.Mark)})" : string.Empty;
                            mooredLabelsForCradles.Add($"CRADLE {mooredLabelsForCradles.Count + 1:D2} — {upper}{markSuffix}");
                        }
                    }
                }
            }

            bool hasAuthoritativeThingTyping = rv.ThingIds.Count > 0 || rv.PlayerIds.Count > 0;
            var seenActorIds = new HashSet<string>(StringComparer.Ordinal);
            int nextActors = 0;

            // The people of one room. The spot of each goes by the order of the list, so it is the same when the player
            // comes into the room.
            void Draw(MushRoomView view, AtlasRoomDef there, bool own)
            {
                float elev = Pack.GetFloorElevationY(there.FloorIndex);
                int actorIdx = 0;
                int ownActors = 0;
                // A keeper stands at their own part of the counter, and nobody else there.
                var keepers = new Dictionary<string, Vector3>(StringComparer.Ordinal);
                foreach (var one in view.Contents)
                {
                    if (!view.PlayerIds.Contains(one.Id) && !view.DormantNpcIds.Contains(one.Id) && TryGetKeeperSpot(there, elev, one.Name, out var spot)) keepers[one.Id] = spot;
                }
                var taken = new List<Vector3>(keepers.Values);
                bool IsTaken(Vector3 at) => taken.Exists(spot => (spot - at).sqrMagnitude < 0.64f);
                for (int i = 0; i < view.Contents.Count; i++)
                {
                    var item = view.Contents[i];
                    if (!string.IsNullOrEmpty(selfActorId) && item.Id == selfActorId)
                        continue;
                    if (!own && (seenActorIds.Contains(item.Id) || !(view.NpcIds.Contains(item.Id) || view.PlayerIds.Contains(item.Id))))
                        continue;

                    if (view.DormantNpcIds.Contains(item.Id))
                        continue;

                    var seedNpc = Pack.FindSeedNpcByName(item.Name);
                    if (seedNpc != null && !seedNpc.Enabled)
                        continue;

                    bool isNpc = view.NpcIds.Contains(item.Id) || (seedNpc != null && seedNpc.Enabled);
                    bool isExplicitThing = view.ThingIds.Contains(item.Id);
                    bool isExplicitPlayer = view.PlayerIds.Contains(item.Id);
                    bool isDockedShip = !isNpc && !isExplicitPlayer && (
                        dockedHullIds.Contains(item.Id) ||
                        dockedHullNames.Contains(item.Name) ||
                        (view.TacSim != null && !string.IsNullOrEmpty(view.TacSim.OwnHull) && item.Id == view.TacSim.OwnHull) ||
                        LooksLikeShipOrVehicleThing(item.Name));

                    if (isDockedShip)
                    {
                        if (isBerthGallery && mooredLabelsForCradles.Count < MaxMooredCradleHulls)
                        {
                            string upper = MushProtocol.EscapeUnityRichText((item.Name ?? string.Empty).ToUpperInvariant());
                            bool alreadyAdded = false;
                            for (int m = 0; m < mooredLabelsForCradles.Count; m++)
                            {
                                if (mooredLabelsForCradles[m].IndexOf(upper, StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    alreadyAdded = true;
                                    break;
                                }
                            }
                            if (!alreadyAdded)
                                mooredLabelsForCradles.Add($"CRADLE {mooredLabelsForCradles.Count + 1:D2} — {upper}");
                        }
                        continue;
                    }

                    // Never spawn inanimate Things (sim pods, selector consoles, hulls, plaques) as humanoid avatars!
                    if (isExplicitThing)
                        continue;
                    if (!isNpc && !isExplicitPlayer && (hasAuthoritativeThingTyping || isBerthGallery || LooksLikeStaticRoomThing(item.Name, there)))
                        continue;

                    if (own ? ownActors >= MaxSpawnedRoomActors : nextActors >= MaxNextRoomActors)
                        break;
                    if (own) ownActors++;
                    else nextActors++;

                    seenActorIds.Add(item.Id);
                    if (!keepers.TryGetValue(item.Id, out Vector3 pos))
                    {
                        // In a crowd the spots run out, and then two stand close.
                        int tries = 0;
                        do pos = ComputeNpcStandSpot(there, elev, actorIdx++);
                        while (keepers.Count > 0 && ++tries < 8 && IsTaken(pos));
                        taken.Add(pos);
                    }
                    _actorTargetPositions[item.Id] = pos;

                    Vector3 roomMinW = AtlasToUnity(there.MinX, elev, there.MinY);
                    Vector3 roomMaxW = AtlasToUnity(there.MaxX, elev, there.MaxY);

                    // Reuse the existing GameObject of whoever is still in view, so `look` / `RoomView` updates
                    // never destroy/recreate characters, flash T-poses, or drop active speech bubbles!
                    if (_spawnedActors.TryGetValue(item.Id, out var existingGo) && existingGo != null)
                    {
                        existingGo.GetComponent<WorldInteractable>().enabled = own;
                        string from = _actorRooms[item.Id];
                        if (from == there.EntryId) continue;
                        _actorRooms[item.Id] = there.EntryId;
                        _actorBillboards[item.Id].SetRoomSafeBounds(roomMinW.x, roomMaxW.x, roomMinW.z, roomMaxW.z, wallMarginM: 1.50f);
                        if (TryGetDoorBetween(from, there.EntryId, out Vector3 door))
                        {
                            _actorVia[item.Id] = door;
                        }
                        else
                        {
                            _actorVia.Remove(item.Id);
                            existingGo.transform.position = pos;
                        }
                        continue;
                    }

                    var npcGo = new GameObject($"Actor_{item.Id}_{item.Name}");
                    npcGo.transform.SetParent(_actorsContainer, false);
                    npcGo.transform.position = pos;
                    npcGo.transform.rotation = Quaternion.Euler(0f, 180f, 0f);

                    var cap = npcGo.AddComponent<CapsuleCollider>();
                    cap.height = 1.8f;
                    cap.radius = 0.38f;
                    cap.center = new Vector3(0f, 0.9f, 0f);

                    var spawner = npcGo.AddComponent<CharacterVisualSpawner>();
                    bool isMale = seedNpc != null ? seedNpc.IsMale : TacSimContentLoader.InferIsMale(item.Name, null);
                    TacSimAvatarProfile remoteAvatar = null;
                    if (!isNpc && !string.IsNullOrEmpty(item.Id))
                        _remotePlayerAvatars.TryGetValue(item.Id, out remoteAvatar);
                    spawner.BuildNpcVisual(Catalog, item.Name, isRemotePlayer: !isNpc, isMale: isMale, remoteAvatar: remoteAvatar);

                    var bbGo = new GameObject("Billboard");
                    bbGo.transform.SetParent(npcGo.transform, false);
                    bbGo.transform.localPosition = new Vector3(0f, 2.08f, 0f);
                    var bb = bbGo.AddComponent<WorldBillboard>();
                    bb.AnchorLocalY = 2.08f;
                    bb.SetRoomSafeBounds(roomMinW.x, roomMaxW.x, roomMinW.z, roomMaxW.z, wallMarginM: 1.50f);

                    string safeActorName = MushProtocol.EscapeUnityRichText(item.Name);
                    bb.NameplateText = CreateTmp3D(bbGo.transform, "Nameplate", Vector3.zero, isNpc ? $"{safeActorName}\n<size=68%><color=#88CCFF>[NPC]</color></size>" : safeActorName, 1.32f, Color.white, allowRichText: isNpc);
                    bb.NameplateText.rectTransform.sizeDelta = new Vector2(2.60f, 0.58f);

                    // Bottom-anchored compact speech bubble so multi-line dialogue grows UPWARD above the nameplate without clipping into walls!
                    bb.SpeechBubbleText = CreateTmp3D(bbGo.transform, "SpeechBubble", new Vector3(0f, 0.34f, 0f), "", 1.05f, new Color(1f, 0.95f, 0.65f), allowRichText: false);
                    bb.SpeechBubbleText.rectTransform.pivot = new Vector2(0.5f, 0.0f);
                    bb.SpeechBubbleText.rectTransform.sizeDelta = new Vector2(2.50f, 2.20f);
                    bb.SpeechBubbleText.alignment = TextAlignmentOptions.Bottom;
                    bb.SpeechBubbleText.gameObject.SetActive(false);

                    var wi = npcGo.AddComponent<WorldInteractable>();
                    wi.kind = InteractableKind.NpcActor;
                    wi.isRemotePlayer = !isNpc;
                    wi.actorId = item.Id ?? string.Empty;
                    wi.promptTitle = $"Talk to {MushProtocol.EscapeUnityRichText(item.Name)}";
                    wi.promptSubtitle = isNpc
                        ? (!string.IsNullOrEmpty(seedNpc?.ShortDesc) ? seedNpc.ShortDesc : "Speak in-character or ask about the port")
                        : "Greet pilot";
                    wi.detailBody = seedNpc?.ShortDesc ?? string.Empty;
                    wi.commandOrKey = MushProtocol.TryValidateSafeKeywordOrName(item.Name, out string safeNpcName) ? safeNpcName : string.Empty;
                    wi.maxInteractDistance = 4.2f;
                    wi.OnInteracted = target => OnInteractableTriggered?.Invoke(target);
                    // Focus, click, Tab and [E] pass over it until the player is in the room.
                    wi.enabled = own;

                    _spawnedActors[item.Id] = npcGo;
                    _actorRooms[item.Id] = there.EntryId;
                    _actorSpawners[item.Id] = spawner;
                    _actorDisplayNames[item.Id] = item.Name ?? string.Empty;
                    _actorBillboards[item.Id] = bb;
                }
            }

            Draw(rv, room, own: true);
            foreach (var next in NextPeople)
            {
                if (string.Equals(next.Atlas?.Pack, LoadedPackId, StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrEmpty(next.Atlas.Entry) &&
                    Pack.Rooms.TryGetValue(next.Atlas.Entry, out var beside) && beside != room)
                    Draw(next, beside, own: false);
            }

            if (_spawnedActors.Count > seenActorIds.Count)
            {
                var departedIds = new List<string>();
                foreach (var kv in _spawnedActors)
                {
                    if (!seenActorIds.Contains(kv.Key))
                        departedIds.Add(kv.Key);
                }
                for (int i = 0; i < departedIds.Count; i++)
                {
                    string depId = departedIds[i];
                    if (_spawnedActors.TryGetValue(depId, out var depGo) && depGo != null)
                    {
                        if (Application.isPlaying) Destroy(depGo);
                        else DestroyImmediate(depGo);
                    }
                    _spawnedActors.Remove(depId);
                    _actorSpawners.Remove(depId);
                    _actorDisplayNames.Remove(depId);
                    _actorTargetPositions.Remove(depId);
                    _actorRooms.Remove(depId);
                    _actorVia.Remove(depId);
                    _actorBillboards.Remove(depId);
                    _actorQuestMarkers.Remove(depId);
                    _actorQuestMarkerStates.Remove(depId);
                }
            }

            // Always update exterior 3D ship cradles when in Berth Gallery (including clearing all placeholder cradles on 0 hulls!).
            if (isBerthGallery && (rv.TacSim != null || _hasAuthoritativeBerthHulls || mooredLabelsForCradles.Count > 0))
            {
                ApplyCradleLabels(mooredLabelsForCradles);
            }
        }

        /// <summary>
        /// Returns all active targetable interactables in the current station room (live NPCs &amp; remote pilots first,
        /// followed by room terminals/plaques) for WoW/EQ [Tab] target cycling.
        /// </summary>
        public List<WorldInteractable> GetActiveRoomTargetables()
        {
            var result = new List<WorldInteractable>();
            var seen = new HashSet<WorldInteractable>();

            foreach (var kv in _spawnedActors)
            {
                if (kv.Value == null || !kv.Value.activeInHierarchy) continue;
                var wi = kv.Value.GetComponent<WorldInteractable>();
                if (wi != null && wi.isActiveAndEnabled && seen.Add(wi))
                    result.Add(wi);
            }

            if (!string.IsNullOrEmpty(ActiveRoomEntryId) && _roomRoots.TryGetValue(ActiveRoomEntryId, out var roomRoot) && roomRoot != null)
            {
                var roomItems = roomRoot.GetComponentsInChildren<WorldInteractable>(false);
                for (int i = 0; i < roomItems.Length; i++)
                {
                    if (roomItems[i] != null && roomItems[i].isActiveAndEnabled && seen.Add(roomItems[i]))
                        result.Add(roomItems[i]);
                }
            }
            return result;
        }

        private static bool LooksLikeShipOrVehicleThing(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            string low = name.ToLowerInvariant();
            return low.Contains("lifter") || low.Contains("dray") || low.Contains("corvette") ||
                   low.Contains("crawler") || low.Contains("prospector") || low.Contains("tender") ||
                   low.Contains("freighter") || low.Contains("hauler") || low.Contains("halcyon") ||
                   low == "slack water" || low == "cold comfort" || low == "ninth ledger" ||
                   low == "patience wen" || low == "kirkwood lamp" || low == "long division" ||
                   low == "dry season" || low == "tally ho";
        }

        private static bool LooksLikeStaticRoomThing(string name, AtlasRoomDef room)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;
            if (room != null && room.Details.ContainsKey(name)) return true;
            string low = name.ToLowerInvariant();
            return low.StartsWith("the ") ||
                   low.Contains("cage") || low.Contains("manifold") || low.Contains("board") ||
                   low.Contains("pod ") || low.Contains("selector") || low.Contains("pamphlet") ||
                   low.Contains("box") || low.Contains("console") || low.Contains("terminal") ||
                   low.Contains("counter") || low.Contains("plaque") || low.Contains("ledger") ||
                   low.Contains("screen") || low.Contains("rack") || low.Contains("door") ||
                   low.Contains("window") || low.Contains("glass") || low.Contains("cradle");
        }

        private Vector3 ComputeNpcStandSpot(AtlasRoomDef room, float elev, int idx)
        {
            float safeMinX = room.MinX + 1.45f;
            float safeMaxX = room.MaxX - 1.45f;
            float safeMinY = room.MinY + 1.10f;
            float safeMaxY = room.MaxY - 1.10f;

            // Stand cleanly outside the room's actual placed counter footprint (never clipped inside!).
            if (_roomCounters.TryGetValue(room.EntryId, out var counter))
            {
                float spanHalf = Mathf.Max(0.45f, counter.HalfWidthX - 0.85f);
                float[] offsets = { 0.52f, -0.52f, 0.0f, 0.82f, -0.82f };
                float frac = idx < offsets.Length ? offsets[idx] : ((((idx * 37) % 100) / 50f) - 1f) * 0.85f;
                return ComputeStandSpotAt(room, elev, counter, counter.CenterAtlasX + frac * spanHalf);
            }

            Vector2 c = room.Center2D;
            float angle = idx * 1.35f;
            float rx = safeMinX < safeMaxX ? Mathf.Clamp(c.x + Mathf.Cos(angle) * 2.8f, safeMinX, safeMaxX) : c.x;
            float ry = safeMinY < safeMaxY ? Mathf.Clamp(c.y + Mathf.Sin(angle) * 2.2f, safeMinY, safeMaxY) : c.y;
            return AtlasToUnity(rx, elev, ry);
        }

        /// <summary>Where the keeper of a shop stands, when the counter of the room has several uses.</summary>
        private bool TryGetKeeperSpot(AtlasRoomDef room, float elev, string name, out Vector3 spot)
        {
            spot = default;
            if (!_counterParts.TryGetValue(room.EntryId, out var parts)) return false;
            string shop = TacSimShops.CounterOf(room.EntryId, name);
            int part = shop != null ? parts.FindIndex(one => one.Shop == shop) : -1;
            if (part < 0) return false;
            spot = ComputeStandSpotAt(room, elev, _roomCounters[room.EntryId], parts[part].CenterAtlasX);
            return true;
        }

        /// <summary>The place at a counter for one who stands at this part of its length.</summary>
        private Vector3 ComputeStandSpotAt(AtlasRoomDef room, float elev, StationCounterFootprint counter, float atlasX)
        {
            float safeMinY = room.MinY + 1.10f;
            float safeMaxY = room.MaxY - 1.10f;
            float cx = Mathf.Clamp(atlasX, room.MinX + 1.45f, room.MaxX - 1.45f);

            // Stand >= HalfDepthY + 0.78m away from counter center so capsule (r=0.38m) clears counter edge with margin.
            float minClearDist = counter.HalfDepthY + 0.78f;
            float northY = counter.CenterAtlasY + minClearDist;
            float southY = counter.CenterAtlasY - minClearDist;
            bool preferNorth = counter.CenterAtlasY >= room.Center2D.y;

            bool northFits = northY <= safeMaxY &&
                             IsPointClearOfRoomDoors(room.FloorIndex, cx, northY, _builtHorizontalDoors, _builtVerticalDoors, 1.85f);
            bool southFits = southY >= safeMinY &&
                             IsPointClearOfRoomDoors(room.FloorIndex, cx, southY, _builtHorizontalDoors, _builtVerticalDoors, 1.85f);

            float standY;
            if (preferNorth)
                standY = northFits ? northY : (southFits ? southY : (northY <= room.MaxY - 0.65f ? northY : southY));
            else
                standY = southFits ? southY : (northFits ? northY : (southY >= room.MinY + 0.65f ? southY : northY));

            return AtlasToUnity(cx, elev, standY);
        }

        private Material GetWallMaterialForSpan(string entryId, Color wallTint, float spanM, float heightM, bool isRockCut)
        {
            bool isFreight = entryId.IndexOf("dockmaster", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             entryId.IndexOf("maintenance", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             entryId.IndexOf("chandlery", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             entryId.IndexOf("pressure", StringComparison.OrdinalIgnoreCase) >= 0;

            // Note: DOTTEAM Heavy Station Kit's `B2_Walls*_A.png` and `B2_Floors_A.png` are non-tileable UV-unwrap trim atlases
            // authored for custom 3D mesh UVs; use seamless 2K rock textures only on rock-cut ports, and use seamless procedural
            // architectural bulkhead/deck PBR + normal maps on pressurized station walls & floors!
            Texture alb = null;
            Texture nrm = null;
            if (isRockCut && Catalog != null && Catalog.stationRockAlbedo != null)
            {
                alb = Catalog.stationRockAlbedo;
                nrm = Catalog.stationRockNormal;
            }

            Color tinted = isFreight && !isRockCut
                ? new Color(wallTint.r * 0.98f, wallTint.g * 0.92f, wallTint.b * 0.84f, 1f)
                : wallTint;

            Vector2 tiling = new Vector2(Mathf.Max(1f, Mathf.Round(spanM / 4.2f)), Mathf.Max(1f, Mathf.Round(heightM / 4.5f)));
            return UrpMaterialFactory.GetTiledPbrSurface(
                $"Wall_{LoadedPackId}_{entryId}",
                alb,
                nrm,
                null,
                tinted,
                tiling,
                isFloor: false,
                smoothness: isRockCut ? 0.18f : 0.26f,
                metallic: isRockCut ? 0.08f : 0.36f);
        }

        private Material GetFloorMaterialForSlab(string entryId, float widthX, float depthZ)
        {
            Color floorTint;
            float smooth = 0.22f;
            float metal = 0.34f;
            switch (entryId)
            {
                case "room.c06_clearing":
                    floorTint = new Color(0.40f, 0.44f, 0.49f);
                    smooth = 0.28f;
                    metal = 0.28f;
                    break;
                case "room.c09_tycho":
                case "room.c16_authority":
                    floorTint = new Color(0.34f, 0.38f, 0.45f);
                    smooth = 0.18f;
                    metal = 0.16f;
                    break;
                case "room.c10_slack_line":
                    floorTint = new Color(0.32f, 0.26f, 0.24f);
                    smooth = 0.20f;
                    metal = 0.25f;
                    break;
                case "room.c14_dockmaster":
                case "room.c15_maintenance":
                    floorTint = new Color(0.34f, 0.32f, 0.29f);
                    smooth = 0.22f;
                    metal = 0.40f;
                    break;
                default:
                    floorTint = new Color(0.30f, 0.35f, 0.41f);
                    break;
            }

            Vector2 tiling = new Vector2(Mathf.Max(1f, Mathf.Round(widthX / 4.0f)), Mathf.Max(1f, Mathf.Round(depthZ / 4.0f)));
            return UrpMaterialFactory.GetTiledPbrSurface($"Floor_{entryId}", null, null, null, floorTint, tiling, isFloor: true, smoothness: smooth, metallic: metal);
        }

        private static Color GetRoomLightColor(string entryId, bool isRockCutPort = false)
        {
            if (entryId == "room.sim_red") return new Color(1.0f, 0.55f, 0.52f);
            if (entryId == "room.sim_blue") return new Color(0.52f, 0.78f, 1.0f);
            if (entryId == "room.simulator_lobby") return new Color(0.92f, 0.94f, 1.0f);
            if (isRockCutPort) return new Color(1.0f, 0.80f, 0.55f);

            switch (entryId)
            {
                case "room.c01_berth_gallery": return new Color(0.75f, 0.88f, 1.0f);
                case "room.c03_arrivals":      return new Color(1.0f, 0.86f, 0.62f);
                case "room.c10_slack_line":    return new Color(1.0f, 0.72f, 0.48f);
                case "room.c14_dockmaster":    return new Color(1.0f, 0.68f, 0.32f);
                default:                       return new Color(0.86f, 0.93f, 1.0f);
            }
        }

        private bool HasUpperFloorSlabCovering(AtlasRoomDef room)
        {
            if (Pack == null) return false;
            Vector2 c = room.Center2D;
            foreach (var other in Pack.Rooms.Values)
            {
                if (other.FloorIndex == room.FloorIndex + 1 &&
                    c.x >= other.MinX && c.x <= other.MaxX &&
                    c.y >= other.MinY && c.y <= other.MaxY)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool TrySelectNonOverlappingHorizontalWallX(
            AtlasRoomDef room,
            float yWall,
            List<(int floor, float yWall, float centerX, AtlasExitDef exit)> hDoors,
            List<float> existingXs,
            float desiredX,
            float halfClearanceM,
            float minPlaqueSpacingM,
            out float chosenX)
        {
            chosenX = desiredX;
            float minSafe = room.MinX + halfClearanceM;
            float maxSafe = room.MaxX - halfClearanceM;
            if (minSafe >= maxSafe)
                return false;

            float clamped = Mathf.Clamp(desiredX, minSafe, maxSafe);
            if (IsHorizontalSlotClear(room.FloorIndex, yWall, clamped, halfClearanceM + 2.2f, hDoors, existingXs, minPlaqueSpacingM))
            {
                chosenX = clamped;
                return true;
            }

            float span = maxSafe - minSafe;
            if (float.IsNaN(span) || float.IsInfinity(span) || span <= 0f)
                return false;
            int maxSteps = Math.Min(MaxWallSlotScanSteps, (int)Math.Ceiling(Math.Min(span, MaxWallSlotScanSteps)));
            for (int step = 1; step <= maxSteps; step++)
            {
                float offset = step * 1.0f;
                float right = clamped + offset;
                if (right <= maxSafe && IsHorizontalSlotClear(room.FloorIndex, yWall, right, halfClearanceM + 2.2f, hDoors, existingXs, minPlaqueSpacingM))
                {
                    chosenX = right;
                    return true;
                }
                float left = clamped - offset;
                if (left >= minSafe && IsHorizontalSlotClear(room.FloorIndex, yWall, left, halfClearanceM + 2.2f, hDoors, existingXs, minPlaqueSpacingM))
                {
                    chosenX = left;
                    return true;
                }
            }
            return false;
        }

        private static bool IsHorizontalSlotClear(
            int floor,
            float yWall,
            float candidateX,
            float doorDistM,
            List<(int floor, float yWall, float centerX, AtlasExitDef exit)> hDoors,
            List<float> existingXs,
            float minPlaqueSpacingM)
        {
            if (ConflictsWithHorizontalDoor(floor, yWall, candidateX, doorDistM, hDoors))
                return false;
            if (existingXs != null)
            {
                for (int i = 0; i < existingXs.Count; i++)
                {
                    if (Mathf.Abs(existingXs[i] - candidateX) < minPlaqueSpacingM)
                        return false;
                }
            }
            return true;
        }

        private static bool TrySelectNonOverlappingVerticalWallY(
            AtlasRoomDef room,
            float xWall,
            List<(int floor, float xWall, float centerY, AtlasExitDef exit)> vDoors,
            List<float> existingYs,
            float desiredY,
            float halfClearanceM,
            float minPlaqueSpacingM,
            out float chosenY)
        {
            chosenY = desiredY;
            float minSafe = room.MinY + halfClearanceM;
            float maxSafe = room.MaxY - halfClearanceM;
            if (minSafe >= maxSafe)
                return false;

            float clamped = Mathf.Clamp(desiredY, minSafe, maxSafe);
            if (IsVerticalSlotClear(room.FloorIndex, xWall, clamped, halfClearanceM + 2.2f, vDoors, existingYs, minPlaqueSpacingM))
            {
                chosenY = clamped;
                return true;
            }

            float span = maxSafe - minSafe;
            if (float.IsNaN(span) || float.IsInfinity(span) || span <= 0f)
                return false;
            int maxSteps = Math.Min(MaxWallSlotScanSteps, (int)Math.Ceiling(Math.Min(span, MaxWallSlotScanSteps)));
            for (int step = 1; step <= maxSteps; step++)
            {
                float offset = step * 1.0f;
                float north = clamped + offset;
                if (north <= maxSafe && IsVerticalSlotClear(room.FloorIndex, xWall, north, halfClearanceM + 2.2f, vDoors, existingYs, minPlaqueSpacingM))
                {
                    chosenY = north;
                    return true;
                }
                float south = clamped - offset;
                if (south >= minSafe && IsVerticalSlotClear(room.FloorIndex, xWall, south, halfClearanceM + 2.2f, vDoors, existingYs, minPlaqueSpacingM))
                {
                    chosenY = south;
                    return true;
                }
            }
            return false;
        }

        private static bool IsVerticalSlotClear(
            int floor,
            float xWall,
            float candidateY,
            float doorDistM,
            List<(int floor, float xWall, float centerY, AtlasExitDef exit)> vDoors,
            List<float> existingYs,
            float minPlaqueSpacingM)
        {
            if (vDoors != null)
            {
                for (int i = 0; i < vDoors.Count; i++)
                {
                    var d = vDoors[i];
                    if (d.floor == floor && Mathf.Abs(d.xWall - xWall) < 0.35f && Mathf.Abs(d.centerY - candidateY) < doorDistM)
                        return false;
                }
            }
            if (existingYs != null)
            {
                for (int i = 0; i < existingYs.Count; i++)
                {
                    if (Mathf.Abs(existingYs[i] - candidateY) < minPlaqueSpacingM)
                        return false;
                }
            }
            return true;
        }

        private static float SelectClearHorizontalWallX(
            AtlasRoomDef room,
            float yWall,
            List<(int floor, float yWall, float centerX, AtlasExitDef exit)> hDoors,
            float desiredX,
            float halfClearanceM)
        {
            float minSafe = room.MinX + halfClearanceM;
            float maxSafe = room.MaxX - halfClearanceM;
            if (minSafe >= maxSafe)
                return (room.MinX + room.MaxX) * 0.5f;

            float clamped = Mathf.Clamp(desiredX, minSafe, maxSafe);
            if (!ConflictsWithHorizontalDoor(room.FloorIndex, yWall, clamped, halfClearanceM + 2.3f, hDoors))
                return clamped;

            // Scan left and right along the wall for the nearest non-doorway span (bounded integer steps to avoid float infinite loops).
            float span = maxSafe - minSafe;
            if (float.IsNaN(span) || float.IsInfinity(span) || span <= 0f)
                return clamped;
            int maxSteps = Math.Min(MaxWallSlotScanSteps, (int)Math.Ceiling(Math.Min(span, MaxWallSlotScanSteps * 1.5f) / 1.5f));
            for (int step = 1; step <= maxSteps; step++)
            {
                float offset = step * 1.5f;
                float right = clamped + offset;
                if (right <= maxSafe && !ConflictsWithHorizontalDoor(room.FloorIndex, yWall, right, halfClearanceM + 2.3f, hDoors))
                    return right;
                float left = clamped - offset;
                if (left >= minSafe && !ConflictsWithHorizontalDoor(room.FloorIndex, yWall, left, halfClearanceM + 2.3f, hDoors))
                    return left;
            }
            return clamped;
        }

        private static bool ConflictsWithHorizontalDoor(
            int floor,
            float yWall,
            float candidateX,
            float minDistM,
            List<(int floor, float yWall, float centerX, AtlasExitDef exit)> hDoors)
        {
            if (hDoors == null) return false;
            for (int i = 0; i < hDoors.Count; i++)
            {
                var d = hDoors[i];
                if (d.floor == floor && Mathf.Abs(d.yWall - yWall) < 0.35f && Mathf.Abs(d.centerX - candidateX) < minDistM)
                    return true;
            }
            return false;
        }

        /// <summary>Stands a console so that its screen looks along <paramref name="inwardYawDeg"/>, at a station and aboard a ship.</summary>
        internal static GameObject SpawnWallAlignedConsoleProp(
            GameObject prefab,
            Transform parent,
            string instanceName,
            Vector3 floorPos,
            float inwardYawDeg,
            float targetHeightM,
            float maxDimensionM)
        {
            // Spawn grounded at identity first to inspect the vendor mesh's unrotated wide desk axis, then rotate by `inwardYawDeg`
            // (plus -90 deg if the mesh's wide desk axis is Z rather than X) so the console screen always faces into the room!
            var inst = PrefabFittingHelper.SpawnGrounded(prefab, parent, instanceName, floorPos, Quaternion.identity, targetHeightM, maxDimensionM, keepColliders: false);
            if (inst == null) return null;

            if (PrefabFittingHelper.TryComputeRendererBounds(inst, out Bounds b))
            {
                bool wideAlongZ = b.size.z > b.size.x * 1.05f;
                float baseOffsetYaw = wideAlongZ ? -90f : 0f;
                inst.transform.rotation = Quaternion.Euler(0f, inwardYawDeg + baseOffsetYaw, 0f);
                if (PrefabFittingHelper.TryComputeRendererBounds(inst, out Bounds bAligned))
                {
                    inst.transform.position += new Vector3(
                        floorPos.x - bAligned.center.x,
                        floorPos.y - bAligned.min.y,
                        floorPos.z - bAligned.center.z);
                }
            }
            return inst;
        }

        private TextMeshPro CreateDiegeticBoard(Transform parent, AtlasRoomDef room, Vector3 pos, Quaternion rot)
        {
            // Keep StatusBoardRoot at uniform scale (1, 1, 1) so BoardText NEVER inherits non-uniform cube scaling across doorways!
            var boardRoot = new GameObject("StatusBoardRoot");
            boardRoot.transform.SetParent(parent, false);
            boardRoot.transform.SetPositionAndRotation(pos, rot);

            var backing = CreateBox(boardRoot.transform, "StatusBoardBacking", pos, new Vector3(4.6f, 1.85f, 0.10f),
                UrpMaterialFactory.GetOpaque("BoardFrame", new Color(0.06f, 0.09f, 0.13f), 0.6f, 0.4f), true);
            backing.transform.localRotation = Quaternion.identity;

            string safeTitle = MushProtocol.EscapeUnityRichText(room.Name.ToUpperInvariant());
            string safeShort = MushProtocol.EscapeUnityRichText(room.ShortDesc);
            string summary = $"{safeTitle}\n<color=#88CCFF>{safeShort}</color>";
            var tmp = CreateTmp3D(boardRoot.transform, "BoardText", new Vector3(0f, 0f, -0.07f), summary, 1.45f, new Color(0.82f, 0.95f, 1f), allowRichText: true);
            tmp.rectTransform.sizeDelta = new Vector2(4.30f, 1.65f);
            tmp.alignment = TextAlignmentOptions.TopLeft;
            tmp.overflowMode = TextOverflowModes.Ellipsis;
            _roomBoardLines[room.EntryId] = new List<string> { safeTitle, $"<color=#88CCFF>{safeShort}</color>" };

            var wi = backing.AddComponent<WorldInteractable>();
            wi.kind = InteractableKind.RoomDetailPlaque;
            wi.promptTitle = $"Read {room.Name} Board";
            wi.promptSubtitle = "Inspect live port postings";
            wi.detailBody = room.Desc;
            wi.OnInteracted = item => OnInteractableTriggered?.Invoke(item);
            return tmp;
        }

        private void CreateDetailPlaque(Transform parent, string keyword, string textBody, Vector3 floorPos, float inwardYawDeg = 0f, bool atGlass = false)
        {
            var plaqueRoot = new GameObject($"Plaque_{keyword}");
            plaqueRoot.transform.SetParent(parent, false);
            plaqueRoot.transform.SetPositionAndRotation(floorPos, Quaternion.Euler(0f, inwardYawDeg, 0f));

            var bc = plaqueRoot.AddComponent<BoxCollider>();
            bc.size = new Vector3(0.95f, 1.35f, 0.75f);
            bc.center = new Vector3(0f, 0.68f, 0f);
            bc.isTrigger = atGlass; // nothing stands there, so nobody bumps into it

            if (atGlass)
            {
                bc.size = new Vector3(0.95f, 2.0f, 0.75f);
                bc.center = new Vector3(0f, 1.0f, 0f);
            }
            else if (Catalog != null && Catalog.stationConsoleProp != null)
            {
                SpawnWallAlignedConsoleProp(Catalog.stationConsoleProp, plaqueRoot.transform, "ObservationConsole", floorPos, inwardYawDeg, targetHeightM: 1.12f, maxDimensionM: 1.25f);
            }
            else
            {
                Material postMat = UrpMaterialFactory.GetOpaque("LecternPost", new Color(0.16f, 0.20f, 0.25f), 0.45f, 0.65f);
                Material screenMat = UrpMaterialFactory.GetEmissive("LecternScreen", new Color(0.08f, 0.22f, 0.30f), new Color(0.15f, 0.65f, 0.85f) * 0.8f);
                var ped = CreateBox(plaqueRoot.transform, "LecternPedestal", floorPos + new Vector3(0f, 0.48f, 0f), new Vector3(0.22f, 0.96f, 0.22f), postMat, false);
                ped.transform.localRotation = Quaternion.identity;
                var face = CreateBox(plaqueRoot.transform, "LecternPlate", floorPos + plaqueRoot.transform.forward * 0.04f + new Vector3(0f, 0.98f, 0f), new Vector3(0.68f, 0.08f, 0.42f), screenMat, false);
                face.transform.localRotation = Quaternion.Euler(28f, 0f, 0f);
            }

            // Orient toward a viewer inside the room AND attach WorldBillboard so the label is never mirrored!
            var labelGo = new GameObject("PlaqueLabelBillboard");
            labelGo.transform.SetParent(plaqueRoot.transform, false);
            labelGo.transform.localPosition = new Vector3(0f, 1.44f, 0f);
            labelGo.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            var bb = labelGo.AddComponent<WorldBillboard>();
            string safeDisplayKeyword = MushProtocol.EscapeUnityRichText((keyword ?? string.Empty).ToUpperInvariant());
            var labelTmp = CreateTmp3D(labelGo.transform, "PlaqueTitle", Vector3.zero, $"[{safeDisplayKeyword}]", 1.08f, new Color(0.55f, 0.90f, 1f), allowRichText: false);
            labelTmp.rectTransform.sizeDelta = new Vector2(2.40f, 0.48f);
            bb.NameplateText = labelTmp;

            bool validKw = MushProtocol.TryValidateSafeKeywordOrName(keyword, out string safeCmdKeyword);
            var wi = plaqueRoot.AddComponent<WorldInteractable>();
            wi.kind = InteractableKind.RoomDetailPlaque;
            wi.promptTitle = $"Inspect {MushProtocol.EscapeUnityRichText(keyword)}";
            wi.promptSubtitle = validKw ? $"look {safeCmdKeyword}" : "Inspect plaque";
            wi.commandOrKey = validKw ? $"look {safeCmdKeyword}" : string.Empty;
            wi.detailBody = textBody;
            wi.OnInteracted = item => OnInteractableTriggered?.Invoke(item);
        }

        private void CreateTexturedFloorSlab(Transform parent, string name, string entryId, float minX, float minY, float maxX, float maxY, float elev)
        {
            float w = Mathf.Max(0.2f, maxX - minX);
            float d = Mathf.Max(0.2f, maxY - minY);
            float cx = (minX + maxX) * 0.5f + _originOffsetX;
            float cz = (minY + maxY) * 0.5f + _originOffsetZ;
            Material mat = GetFloorMaterialForSlab(entryId, w, d);
            CreateBox(parent, name, new Vector3(cx, elev - 0.14f, cz), new Vector3(w, 0.28f, d), mat, true);

            // Attach a matte coffered ceiling soffit underneath any upper-deck floor slab so rooms below see a true
            // architectural ceiling (preserving all staircase cutouts!) rather than upside-down floor tiles!
            if (elev > 0.5f)
            {
                Vector2 ceilTiling = new Vector2(Mathf.Max(1f, Mathf.Round(w / 4.0f)), Mathf.Max(1f, Mathf.Round(d / 4.0f)));
                Material ceilMat = UrpMaterialFactory.GetStationCeilingMaterial($"Soffit_{entryId}", new Color(0.32f, 0.36f, 0.42f), ceilTiling);
                CreateBox(parent, name + "_CeilingSoffit", new Vector3(cx, elev - 0.30f, cz), new Vector3(w, 0.04f, d), ceilMat, withCollider: false);
            }
        }

        private static GameObject CreateLocalBox(Transform parent, string name, Vector3 localPos, Vector3 scale, Material mat, bool withCollider)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = scale;
            if (!withCollider)
            {
                var col = go.GetComponent<Collider>();
                if (col != null)
                {
                    if (Application.isPlaying) Destroy(col);
                    else DestroyImmediate(col);
                }
            }
            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null) mr.sharedMaterial = mat;
            return go;
        }

        private static GameObject CreateBox(Transform parent, string name, Vector3 worldPos, Vector3 scale, Material mat, bool withCollider)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, true);
            go.transform.position = worldPos;
            go.transform.localScale = scale;
            if (!withCollider)
            {
                var col = go.GetComponent<Collider>();
                if (col != null)
                {
                    if (Application.isPlaying) Destroy(col);
                    else DestroyImmediate(col);
                }
            }
            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null) mr.sharedMaterial = mat;
            return go;
        }

        /// <summary>A sign that <paramref name="standsFree"/> has no wall behind it and turns to the reader. From behind its words would be mirrored.</summary>
        private static void CreateWorldSign(Transform parent, string label, Vector3 worldPos, Quaternion rot, float fontSize, Color color, bool standsFree = false)
        {
            string safeLabel = MushProtocol.EscapeUnityRichText(label);
            var tmp = CreateTmp3D(parent, "Sign_" + safeLabel, Vector3.zero, safeLabel, fontSize, color, allowRichText: false);
            tmp.transform.position = worldPos;
            tmp.transform.rotation = rot;
            if (standsFree) tmp.gameObject.AddComponent<WorldBillboard>();
        }

        private static TextMeshPro CreateTmp3D(Transform parent, string name, Vector3 localPos, string text, float fontSize, Color color, bool allowRichText = false)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var tmp = go.AddComponent<TextMeshPro>();
            tmp.richText = allowRichText;
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.color = color;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.textWrappingMode = TextWrappingModes.Normal;
            tmp.rectTransform.sizeDelta = new Vector2(6f, 1.6f);
            return tmp;
        }
    }
}
