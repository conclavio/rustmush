// Procedural Unity 3D Live Turntable & Station Geometry Preview Bridge +
// In-World Staff Quick-Jump Context Resolver (Content Studio PR 10).
using System;
using System.Collections.Generic;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    public enum StudioPreview3DMode
    {
        None = 0,
        StationBlockout = 1,
        UnitTurntable = 2
    }

    public sealed class StudioJumpTarget
    {
        public ContentStudioTab Tab;
        public string PackId = string.Empty;
        public string EntryId = string.Empty;
        public string Label = string.Empty;
        public string Subtitle = string.Empty;
    }

    public static class TacSimInWorldShortcutResolver
    {
        public static StudioJumpTarget ResolveRoomShortcut(MushRoomView room, ContentStudioCatalog catalog)
        {
            if (room == null || catalog == null || catalog.Stations.Count == 0) return null;

            string atlasPack = room.Atlas != null
                ? (!string.IsNullOrWhiteSpace(room.Atlas.Pack) ? room.Atlas.Pack.Trim() : (room.Atlas.NeighborhoodPack ?? string.Empty).Trim())
                : string.Empty;
            string atlasEntry = room.Atlas != null
                ? (!string.IsNullOrWhiteSpace(room.Atlas.Entry) ? room.Atlas.Entry.Trim() : (room.Atlas.NeighborhoodEntry ?? string.Empty).Trim())
                : string.Empty;

            if (!string.IsNullOrEmpty(atlasPack))
            {
                for (int s = 0; s < catalog.Stations.Count; s++)
                {
                    var st = catalog.Stations[s];
                    if (!string.Equals(st.PackId, atlasPack, StringComparison.Ordinal)) continue;
                    StudioRoomEntry matched = null;
                    for (int r = 0; r < st.Rooms.Count; r++)
                    {
                        if (!string.IsNullOrEmpty(atlasEntry) && string.Equals(st.Rooms[r].Id, atlasEntry, StringComparison.Ordinal))
                        {
                            matched = st.Rooms[r];
                            break;
                        }
                    }
                    if (matched == null && !string.IsNullOrWhiteSpace(room.Name))
                    {
                        for (int r = 0; r < st.Rooms.Count; r++)
                        {
                            if (string.Equals(st.Rooms[r].Name, room.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                            {
                                matched = st.Rooms[r];
                                break;
                            }
                        }
                    }
                    if (matched == null && st.Rooms.Count > 0) matched = st.Rooms[0];
                    string eid = matched != null ? matched.Id : atlasEntry;
                    return new StudioJumpTarget
                    {
                        Tab = ContentStudioTab.Stations,
                        PackId = st.PackId,
                        EntryId = eid,
                        Label = matched != null && !string.IsNullOrEmpty(matched.Name) ? matched.Name : (room.Name ?? eid),
                        Subtitle = st.PackId + " :: " + eid,
                    };
                }
            }

            string targetName = (room.Name ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(targetName)) return null;

            for (int s = 0; s < catalog.Stations.Count; s++)
            {
                var st = catalog.Stations[s];
                for (int r = 0; r < st.Rooms.Count; r++)
                {
                    var rm = st.Rooms[r];
                    if (string.Equals(rm.Id, targetName, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(rm.Name, targetName, StringComparison.OrdinalIgnoreCase))
                    {
                        return new StudioJumpTarget
                        {
                            Tab = ContentStudioTab.Stations,
                            PackId = st.PackId,
                            EntryId = rm.Id,
                            Label = rm.Name,
                            Subtitle = st.PackId + " :: " + rm.Id,
                        };
                    }
                }
            }

            return null;
        }

        public static List<StudioJumpTarget> ResolveNearbyNpcShortcuts(
            MushRoomView room,
            ContentStudioCatalog catalog,
            int maxCount = 6)
        {
            var results = new List<StudioJumpTarget>();
            if (room == null || catalog == null || catalog.Npcs.Count == 0) return results;

            var occupantNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (room.Contents != null)
            {
                for (int i = 0; i < room.Contents.Count; i++)
                {
                    string nm = (room.Contents[i].Name ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(nm)) occupantNames.Add(nm);
                }
            }

            var roomTarget = ResolveRoomShortcut(room, catalog);
            var seen = new HashSet<string>(StringComparer.Ordinal);

            void TryAdd(StudioNpcCatalogEntry n)
            {
                if (results.Count >= maxCount || !seen.Add(n.EntryId)) return;
                results.Add(new StudioJumpTarget
                {
                    Tab = ContentStudioTab.Npcs,
                    PackId = n.PackId,
                    EntryId = n.EntryId,
                    Label = string.IsNullOrEmpty(n.Name) ? n.EntryId : n.Name,
                    Subtitle = n.Role + " | " + n.EntryId,
                });
            }

            for (int i = 0; i < catalog.Npcs.Count; i++)
            {
                var n = catalog.Npcs[i];
                if (!string.IsNullOrEmpty(n.Name) && occupantNames.Contains(n.Name.Trim()))
                    TryAdd(n);
            }

            if (roomTarget != null)
            {
                for (int i = 0; i < catalog.Npcs.Count; i++)
                {
                    var n = catalog.Npcs[i];
                    if (string.Equals(n.RoomPack, roomTarget.PackId, StringComparison.Ordinal) &&
                        string.Equals(n.Room, roomTarget.EntryId, StringComparison.Ordinal))
                    {
                        TryAdd(n);
                    }
                }
            }

            return results;
        }

        public static StudioJumpTarget ResolveUnitShortcut(string query, ContentStudioCatalog catalog)
        {
            if (string.IsNullOrWhiteSpace(query) || catalog == null || catalog.Units.Count == 0)
                return null;
            string q = query.Trim();
            StudioUnitCatalogEntry fuzzy = null;
            for (int i = 0; i < catalog.Units.Count; i++)
            {
                var u = catalog.Units[i];
                if (string.Equals(u.UnitId, q, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(u.Label, q, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(u.PackId, q, StringComparison.OrdinalIgnoreCase))
                {
                    return new StudioJumpTarget
                    {
                        Tab = ContentStudioTab.Units,
                        PackId = u.PackId,
                        EntryId = u.UnitId,
                        Label = u.Label,
                        Subtitle = u.UnitClass + " | " + u.RepoPath,
                    };
                }
                if (fuzzy == null &&
                    (u.UnitId.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                     u.Label.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    fuzzy = u;
                }
            }
            if (fuzzy == null) return null;
            return new StudioJumpTarget
            {
                Tab = ContentStudioTab.Units,
                PackId = fuzzy.PackId,
                EntryId = fuzzy.UnitId,
                Label = fuzzy.Label,
                Subtitle = fuzzy.UnitClass + " | " + fuzzy.RepoPath,
            };
        }
    }

    /// <summary>
    /// Isolated procedural 3D preview rig spawned below the live world (`y = -400`)
    /// so staff can inspect live Station multi-deck geometry blockouts and Ship/Unit
    /// armor turntables directly while authoring in the Unity Content Studio.
    /// </summary>
    public sealed class TacSimStudio3DPreviewBridge : IDisposable
    {
        private static readonly Vector3 IsolatedRigOrigin = new Vector3(0f, -400f, 0f);
        private const float PreviewScale = 0.08f;

        private GameObject _root;
        private Transform _stage;
        private Camera _previewCamera;
        private readonly List<GameObject> _spawned = new List<GameObject>();

        public bool IsEnabled { get; private set; }
        public bool SpinEnabled { get; set; } = true;
        public float YawDeg { get; private set; }
        public StudioPreview3DMode ActiveMode { get; private set; } = StudioPreview3DMode.None;
        public string SelectedFocusId { get; private set; } = string.Empty;
        public int SpawnedMeshCount => _spawned.Count;
        public GameObject RootObject => _root;
        public Camera PreviewCamera => _previewCamera;

        public void SetEnabled(bool enabled)
        {
            IsEnabled = enabled;
            if (!enabled)
            {
                ClearMeshes();
                ActiveMode = StudioPreview3DMode.None;
                if (_previewCamera != null) _previewCamera.enabled = false;
                if (_root != null) _root.SetActive(false);
                return;
            }
            EnsureRoot();
            _root.SetActive(true);
            if (_previewCamera != null) _previewCamera.enabled = true;
        }

        public void SetPreviewYaw(float degrees)
        {
            YawDeg = degrees % 360f;
            if (_stage != null)
                _stage.localRotation = Quaternion.Euler(0f, YawDeg, 0f);
        }

        public void StepTurntable(float deltaTimeSec, float degreesPerSec = 18f)
        {
            if (!IsEnabled || !SpinEnabled || _stage == null) return;
            SetPreviewYaw(YawDeg + deltaTimeSec * degreesPerSec);
        }

        public void RebuildStationBlockout(StationBlueprint blueprint, string selectedRoomId)
        {
            if (!IsEnabled) return;
            EnsureRoot();
            ClearMeshes();
            ActiveMode = StudioPreview3DMode.StationBlockout;
            SelectedFocusId = selectedRoomId ?? string.Empty;
            if (blueprint == null) return;

            float cx = (blueprint.MinX + blueprint.MaxX) * 0.5f;
            float cy = (blueprint.MinY + blueprint.MaxY) * 0.5f;
            float spanX = Math.Max(20f, blueprint.MaxX - blueprint.MinX);
            float spanY = Math.Max(20f, blueprint.MaxY - blueprint.MinY);

            var deckZ = new Dictionary<int, (float z, float h)>();
            for (int d = 0; d < blueprint.Decks.Count; d++)
            {
                var dk = blueprint.Decks[d];
                deckZ[dk.Index] = (dk.ZOffsetM, Math.Max(2.5f, dk.HeightM));
                var slab = SpawnPrimitive(
                    "Deck_" + dk.Index,
                    PrimitiveType.Cube,
                    new Vector3(0f, dk.ZOffsetM * PreviewScale - 0.04f, 0f),
                    new Vector3(spanX * PreviewScale + 0.6f, 0.06f, spanY * PreviewScale + 0.6f),
                    new Color(0.10f, 0.16f, 0.24f, 0.65f));
                _spawned.Add(slab);
            }

            var roomCenters = new Dictionary<string, Vector3>(StringComparer.Ordinal);
            for (int i = 0; i < blueprint.Rooms.Count; i++)
            {
                var rm = blueprint.Rooms[i];
                float zOff = 0f;
                float hM = 4.5f;
                if (deckZ.TryGetValue(rm.FloorIndex, out var dh))
                {
                    zOff = dh.z;
                    hM = dh.h;
                }
                else
                {
                    zOff = rm.FloorIndex * 5.0f;
                }

                float rw = rm.HasRect ? Math.Max(4f, Math.Abs(rm.X1 - rm.X0)) : 12f;
                float rd = rm.HasRect ? Math.Max(4f, Math.Abs(rm.Y1 - rm.Y0)) : 10f;
                float rx = rm.HasRect ? ((rm.X0 + rm.X1) * 0.5f - cx) : (i * 14f - blueprint.Rooms.Count * 7f);
                float ry = rm.HasRect ? ((rm.Y0 + rm.Y1) * 0.5f - cy) : 0f;

                Vector3 pos = new Vector3(rx * PreviewScale, (zOff + hM * 0.5f) * PreviewScale, ry * PreviewScale);
                Vector3 scale = new Vector3(rw * PreviewScale, hM * PreviewScale * 0.85f, rd * PreviewScale);
                bool isSel = string.Equals(rm.Id, selectedRoomId, StringComparison.Ordinal);
                Color col = isSel
                    ? new Color(0.24f, 0.86f, 1f, 0.95f)
                    : rm.Kind == "circulation"
                        ? new Color(0.20f, 0.42f, 0.66f, 0.85f)
                        : new Color(0.18f, 0.52f, 0.36f, 0.85f);

                _spawned.Add(SpawnPrimitive("Room_" + rm.Id, PrimitiveType.Cube, pos, scale, col));
                roomCenters[rm.Id] = pos;
            }

            for (int e = 0; e < blueprint.Exits.Count; e++)
            {
                var ex = blueprint.Exits[e];
                if (!roomCenters.TryGetValue(ex.From, out Vector3 a) || !roomCenters.TryGetValue(ex.To, out Vector3 b))
                    continue;
                Vector3 mid = (a + b) * 0.5f;
                float len = Math.Max(0.1f, Vector3.Distance(a, b));
                bool vertical = ex.DzM.HasValue && Math.Abs(ex.DzM.Value) > 0.1f;
                Color exCol = vertical ? new Color(0.95f, 0.72f, 0.22f) : new Color(0.45f, 0.84f, 1f);
                var beam = SpawnPrimitive(
                    "Exit_" + ex.Id,
                    PrimitiveType.Cube,
                    mid,
                    vertical ? new Vector3(0.14f, len, 0.14f) : new Vector3(len, 0.08f, 0.08f),
                    exCol);
                _spawned.Add(beam);
            }
        }

        public void RebuildUnitTurntable(UnitShipModel unit, string selectedSectionId)
        {
            if (!IsEnabled) return;
            EnsureRoot();
            ClearMeshes();
            ActiveMode = StudioPreview3DMode.UnitTurntable;
            SelectedFocusId = selectedSectionId ?? string.Empty;
            if (unit == null) return;

            int secCount = unit.Sections.Count;
            int maxArmor = 1;
            for (int i = 0; i < secCount; i++)
                if (unit.Sections[i].TotalArmor > maxArmor) maxArmor = unit.Sections[i].TotalArmor;

            float spacing = unit.IsShip ? 1.55f : 1.15f;
            float startZ = -((secCount - 1) * spacing) * 0.5f;
            var secPos = new Dictionary<string, Vector3>(StringComparer.Ordinal);

            for (int i = 0; i < secCount; i++)
            {
                var sec = unit.Sections[i];
                bool isSel = string.Equals(sec.Id, selectedSectionId, StringComparison.Ordinal);
                float heat = Mathf.Clamp01((float)sec.TotalArmor / maxArmor);
                Color col = isSel
                    ? new Color(0.28f, 0.90f, 1f)
                    : Color.Lerp(new Color(0.24f, 0.68f, 0.42f), new Color(0.92f, 0.34f, 0.24f), heat);

                float width = unit.IsShip ? 1.25f : 1.05f;
                float height = 0.55f + Mathf.Clamp01(sec.Internals / 400f) * 0.65f;
                Vector3 pos = new Vector3(0f, height * 0.5f, startZ + i * spacing);
                Vector3 scale = new Vector3(width, height, spacing * 0.84f);

                _spawned.Add(SpawnPrimitive("Section_" + sec.Id, PrimitiveType.Cube, pos, scale, col));
                secPos[sec.Id] = pos;
            }

            for (int c = 0; c < unit.Components.Count; c++)
            {
                var comp = unit.Components[c];
                Vector3 anchor = secPos.TryGetValue(comp.Section, out Vector3 sp) ? sp : Vector3.zero;
                float side = (c % 2 == 0 ? 1f : -1f) * (0.45f + (c / 2) * 0.18f);
                Vector3 pos = anchor + new Vector3(side, 0.45f, 0.2f);
                bool isWeapon = string.Equals(comp.RoleKind, "weapon", StringComparison.Ordinal);
                Color col = isWeapon ? new Color(0.96f, 0.56f, 0.22f) : new Color(0.60f, 0.52f, 0.94f);
                Vector3 scale = isWeapon ? new Vector3(0.14f, 0.14f, 0.72f) : new Vector3(0.24f, 0.24f, 0.24f);
                _spawned.Add(SpawnPrimitive(
                    "Hardpoint_" + comp.Id,
                    isWeapon ? PrimitiveType.Cylinder : PrimitiveType.Sphere,
                    pos,
                    scale,
                    col));
            }
        }

        public void ClearMeshes()
        {
            for (int i = 0; i < _spawned.Count; i++)
            {
                if (_spawned[i] != null)
                    UnityEngine.Object.DestroyImmediate(_spawned[i]);
            }
            _spawned.Clear();
        }

        public void Dispose()
        {
            ClearMeshes();
            if (_root != null)
            {
                UnityEngine.Object.DestroyImmediate(_root);
                _root = null;
                _stage = null;
                _previewCamera = null;
            }
            IsEnabled = false;
            ActiveMode = StudioPreview3DMode.None;
        }

        private void EnsureRoot()
        {
            if (_root != null) return;
            _root = new GameObject("ContentStudio3DPreviewRoot");
            _root.transform.position = IsolatedRigOrigin;
            var stageGo = new GameObject("TurntableStage");
            stageGo.transform.SetParent(_root.transform, false);
            _stage = stageGo.transform;
            _stage.localRotation = Quaternion.Euler(0f, YawDeg, 0f);

            // B-120: dedicated isolated preview camera observing the turntable rig.
            var camGo = new GameObject("ContentStudioPreviewCamera");
            camGo.transform.SetParent(_root.transform, false);
            camGo.transform.localPosition = new Vector3(0f, 3.2f, -5.5f);
            camGo.transform.LookAt(_stage.position);
            _previewCamera = camGo.AddComponent<Camera>();
            _previewCamera.fieldOfView = 45f;
            _previewCamera.nearClipPlane = 0.1f;
            _previewCamera.farClipPlane = 200f;
            _previewCamera.clearFlags = CameraClearFlags.SolidColor;
            _previewCamera.backgroundColor = new Color(0.03f, 0.05f, 0.09f, 1f);
            _previewCamera.depth = 10f;
            _previewCamera.enabled = IsEnabled;
        }

        private static string ColorCacheKey(Color color)
        {
            int r = Mathf.Clamp(Mathf.RoundToInt(color.r * 255f), 0, 255);
            int g = Mathf.Clamp(Mathf.RoundToInt(color.g * 255f), 0, 255);
            int b = Mathf.Clamp(Mathf.RoundToInt(color.b * 255f), 0, 255);
            int a = Mathf.Clamp(Mathf.RoundToInt(color.a * 255f), 0, 255);
            return $"studio3d_{r:x2}{g:x2}{b:x2}{a:x2}";
        }

        private GameObject SpawnPrimitive(string name, PrimitiveType type, Vector3 localPos, Vector3 localScale, Color color)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(_stage, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                // B-120: reuse cached URP-compatible materials from UrpMaterialFactory (no Standard shader, no per-refresh leak).
                mr.sharedMaterial = UrpMaterialFactory.GetOpaque(ColorCacheKey(color), color, smoothness: 0.35f, metallic: 0.2f);
            }
            return go;
        }
    }
}
