// Pure DOM-free Tactical Arena Battlefield Map, Waypoint Road Graph, Canonical
// ArenaDef::check Validation, Objective Fairness Analyzer, and Immutable Mutators
// for the Unity Content Studio (parity with web arena-studio.ts).
using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioArenaObjectiveFairness
    {
        public string Spot = string.Empty;
        public string Mode = "hold";
        public int RadiusM;
        public int HoldSeconds;
        public int RedDistM;
        public int BlueDistM;
        public int DeltaM;
        public bool Balanced;
        public bool OverlapsEntryZone;
    }

    public sealed class StudioArenaReport
    {
        public string EntryId = string.Empty;
        public string Label = string.Empty;
        public string Region = string.Empty;
        public int Cols;
        public int Rows;
        public int CellCm;
        public int WidthM;
        public int HeightM;
        public int KeySpotCount;
        public int WaypointNodeCount;
        public int WaypointEdgeCount;
        public int ConnectedComponents;
        public bool MustersConnected;
        public double RoadNetworkKm;
        public int RedCount;
        public int BlueCount;
        public readonly List<string> IsolatedNodeIds = new List<string>();
        public readonly List<StudioArenaObjectiveFairness> Objectives = new List<StudioArenaObjectiveFairness>();
        public readonly List<string> Diagnostics = new List<string>();
    }

    public static class TacSimArenaStudioModel
    {
        public const int MaxArenaSide = 512;
        public const int MaxKeySpots = 22;
        public const int MaxSpotNameBytes = 40;
        public const int MaxWaypointNodes = 256;
        public const int MaxWaypointEdges = 1024;
        public const int MaxArenaUnits = 24;
        public const int MaxHoldRadiusCells = 32;
        public const int MinHoldMs = 10000;
        public const int MaxHoldMs = 3600000;

        private static bool TryLocateArena(JsonNode doc, out string entryId, out JsonNode def)
        {
            entryId = string.Empty;
            def = null;
            if (doc == null || !doc.IsObject) return false;
            var entries = doc["entries"].AsObject();
            if (entries == null) return false;
            foreach (var kv in entries)
            {
                var entry = kv.Value;
                if (!entry.IsObject) continue;
                if (string.Equals(entry.Str("kind", string.Empty), "arena", StringComparison.Ordinal))
                {
                    var d = entry["def"];
                    if (d.IsObject)
                    {
                        entryId = kv.Key;
                        def = d;
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool InBounds(int x, int y, int cols, int rows)
        {
            return x >= 0 && x < cols && y >= 0 && y < rows;
        }

        public static string HoldSquareOverlapsEntryZone(
            int spotX,
            int spotY,
            int radiusCells,
            int cols,
            int rows,
            IReadOnlyList<(string team, int x0, int y0, int x1, int y1)> zones)
        {
            if (zones == null) return null;
            int r = Math.Max(0, radiusCells);
            int x0 = Math.Max(0, spotX - r);
            int x1 = Math.Min(Math.Max(0, cols - 1), spotX + r);
            int y0 = Math.Max(0, spotY - r);
            int y1 = Math.Min(Math.Max(0, rows - 1), spotY + r);
            for (int i = 0; i < zones.Count; i++)
            {
                var z = zones[i];
                int zx0 = Math.Min(z.x0, z.x1);
                int zx1 = Math.Max(z.x0, z.x1);
                int zy0 = Math.Min(z.y0, z.y1);
                int zy1 = Math.Max(z.y0, z.y1);
                if (x0 <= zx1 && zx0 <= x1 && y0 <= zy1 && zy0 <= y1)
                    return z.team;
            }
            return null;
        }

        public static (int x, int y) PickFreeCellInBounds(
            int prefX,
            int prefY,
            int minX,
            int maxX,
            int minY,
            int maxY,
            HashSet<string> occupied)
        {
            int sx = Math.Max(minX, Math.Min(maxX, prefX));
            int sy = Math.Max(minY, Math.Min(maxY, prefY));
            if (occupied == null || !occupied.Contains(sx + "," + sy))
                return (sx, sy);

            int maxSpan = Math.Max(Math.Max(maxX - minX, maxY - minY), 1);
            for (int r = 1; r <= maxSpan; r++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                        int cx = sx + dx;
                        int cy = sy + dy;
                        if (cx < minX || cx > maxX || cy < minY || cy > maxY) continue;
                        if (!occupied.Contains(cx + "," + cy))
                            return (cx, cy);
                    }
                }
            }
            return (sx, sy);
        }

        public static StudioArenaReport Analyze(JsonNode doc)
        {
            if (!TryLocateArena(doc, out string entryId, out JsonNode def))
                return null;

            int cols = Math.Max(1, def.Int("cols", 256));
            int rows = Math.Max(1, def.Int("rows", 256));
            int cellCm = Math.Max(1, def.Int("cell_cm", 1000));
            double cellM = cellCm / 100.0;

            var report = new StudioArenaReport
            {
                EntryId = entryId,
                Label = def.Str("label", entryId),
                Region = def.Str("region", string.Empty),
                Cols = cols,
                Rows = rows,
                CellCm = cellCm,
                WidthM = (int)Math.Round(cols * cellM, MidpointRounding.AwayFromZero),
                HeightM = (int)Math.Round(rows * cellM, MidpointRounding.AwayFromZero),
            };

            if (cols > MaxArenaSide || rows > MaxArenaSide)
                report.Diagnostics.Add($"[ARENA_WINDOW_TOO_LARGE] Arena window {cols}x{rows} exceeds engine max {MaxArenaSide}x{MaxArenaSide}.");

            var zones = new List<(string team, int x0, int y0, int x1, int y1)>();
            var zoneByTeam = new Dictionary<string, (int x0, int y0, int x1, int y1)>(StringComparer.Ordinal);
            var rawZones = def["entry_zones"].AsArray();
            if (rawZones != null)
            {
                for (int i = 0; i < rawZones.Count; i++)
                {
                    var z = rawZones[i];
                    if (!z.IsObject) continue;
                    string team = z.Str("team", "red");
                    int x0 = z.Int("x0", 0);
                    int y0 = z.Int("y0", 0);
                    int x1 = z.Int("x1", 0);
                    int y1 = z.Int("y1", 0);
                    zones.Add((team, x0, y0, x1, y1));
                    zoneByTeam[team] = (x0, y0, x1, y1);
                    if (x0 > x1 || y0 > y1 || !InBounds(x0, y0, cols, rows) || !InBounds(x1, y1, cols, rows))
                        report.Diagnostics.Add($"[ENTRY_ZONE_BOUNDS] Entry zone for '{team}' lies outside grid ({cols}x{rows}).");
                }
            }

            var spotPos = new Dictionary<string, (int x, int y)>(StringComparer.Ordinal);
            var spots = def["key_spots"].AsArray();
            if (spots != null)
            {
                report.KeySpotCount = spots.Count;
                if (spots.Count > MaxKeySpots)
                    report.Diagnostics.Add($"[TOO_MANY_KEY_SPOTS] Arena declares {spots.Count} key spots (engine max {MaxKeySpots}).");
                for (int i = 0; i < spots.Count; i++)
                {
                    var s = spots[i];
                    if (!s.IsObject) continue;
                    string name = s.Str("name", string.Empty);
                    int x = s.Int("x", 0);
                    int y = s.Int("y", 0);
                    // A twin is reported below; every other reason is read here.
                    string problem = SpotNameProblem(name, Array.Empty<string>());
                    if (problem != null)
                        report.Diagnostics.Add($"[SPOT_NAME_INVALID] Key spot '{name}': {problem}.");
                    if (!string.IsNullOrEmpty(name))
                    {
                        if (new List<string>(spotPos.Keys).Exists(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
                            report.Diagnostics.Add($"[DUPLICATE_SPOT_NAME] Key spot '{name}' is declared twice.");
                        spotPos[name] = (x, y);
                    }
                    if (!InBounds(x, y, cols, rows))
                        report.Diagnostics.Add($"[SPOT_OUT_OF_BOUNDS] Key spot '{name}' ({x}, {y}) is outside grid.");
                }
            }

            var nodePos = new Dictionary<string, (int x, int y)>(StringComparer.Ordinal);
            var adj = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var wp = def["waypoints"];
            if (wp.IsObject)
            {
                var nodes = wp["nodes"].AsArray();
                int rawNodeCount = nodes != null ? nodes.Count : 0;
                if (nodes != null)
                {
                    for (int i = 0; i < nodes.Count; i++)
                    {
                        var n = nodes[i];
                        if (!n.IsObject) continue;
                        string id = n.Str("id", string.Empty);
                        if (string.IsNullOrEmpty(id)) continue;
                        int x = n.Int("x", 0);
                        int y = n.Int("y", 0);
                        if (nodePos.ContainsKey(id))
                            report.Diagnostics.Add($"[DUPLICATE_WAYPOINT_ID] Waypoint '{id}' is declared twice.");
                        nodePos[id] = (x, y);
                        if (!adj.ContainsKey(id)) adj[id] = new List<string>();
                        if (!InBounds(x, y, cols, rows))
                            report.Diagnostics.Add($"[WAYPOINT_OUT_OF_BOUNDS] Waypoint '{id}' ({x}, {y}) is outside grid.");
                    }
                }
                report.WaypointNodeCount = nodePos.Count;

                double roadMeters = 0.0;
                var edges = wp["edges"].AsArray();
                int rawEdgeCount = edges != null ? edges.Count : 0;
                if (rawNodeCount > MaxWaypointNodes || rawEdgeCount > MaxWaypointEdges)
                    report.Diagnostics.Add($"[TOO_MANY_WAYPOINTS] Waypoint graph ({rawNodeCount} nodes, {rawEdgeCount} edges) exceeds engine cap ({MaxWaypointNodes}/{MaxWaypointEdges}).");

                if (edges != null)
                {
                    report.WaypointEdgeCount = edges.Count;
                    var seenUndirectedEdges = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < edges.Count; i++)
                    {
                        var pair = edges[i].AsArray();
                        if (pair == null || pair.Count < 2) continue;
                        string a = pair[0].AsString(string.Empty);
                        string b = pair[1].AsString(string.Empty);
                        if (string.Equals(a, b, StringComparison.Ordinal))
                        {
                            report.Diagnostics.Add($"[SELF_LOOP_WAYPOINT_EDGE] Waypoint '{a}' has a self-loop edge.");
                            continue;
                        }
                        if (!nodePos.TryGetValue(a, out var pa) || !nodePos.TryGetValue(b, out var pb))
                        {
                            report.Diagnostics.Add($"[DANGLING_WAYPOINT_EDGE] Edge [{a}, {b}] references an unknown node.");
                            continue;
                        }
                        string edgeKey = string.CompareOrdinal(a, b) < 0 ? (a + "::" + b) : (b + "::" + a);
                        if (!seenUndirectedEdges.Add(edgeKey))
                        {
                            report.Diagnostics.Add($"[DUPLICATE_WAYPOINT_EDGE] Waypoint edge [{a}, {b}] is declared more than once.");
                            continue;
                        }
                        adj[a].Add(b);
                        adj[b].Add(a);
                        double dx = pb.x - pa.x;
                        double dy = pb.y - pa.y;
                        roadMeters += Math.Sqrt(dx * dx + dy * dy) * cellM;
                    }
                }
                report.RoadNetworkKm = Math.Round(roadMeters / 1000.0, 2, MidpointRounding.AwayFromZero);
            }

            var visited = new HashSet<string>(StringComparer.Ordinal);
            var compOf = new Dictionary<string, int>(StringComparer.Ordinal);
            int comps = 0;
            foreach (var kv in nodePos)
            {
                if (!adj.TryGetValue(kv.Key, out var degList) || degList.Count == 0)
                    report.IsolatedNodeIds.Add(kv.Key);
                if (visited.Contains(kv.Key)) continue;
                int cid = comps++;
                var q = new Queue<string>();
                q.Enqueue(kv.Key);
                visited.Add(kv.Key);
                compOf[kv.Key] = cid;
                while (q.Count > 0)
                {
                    string cur = q.Dequeue();
                    if (!adj.TryGetValue(cur, out var neighbors)) continue;
                    for (int i = 0; i < neighbors.Count; i++)
                    {
                        if (visited.Add(neighbors[i]))
                        {
                            compOf[neighbors[i]] = cid;
                            q.Enqueue(neighbors[i]);
                        }
                    }
                }
            }
            report.ConnectedComponents = comps;
            if (comps > 1)
                report.Diagnostics.Add($"[DISCONNECTED_WAYPOINTS] Waypoint graph is split into {comps} components.");

            report.MustersConnected =
                compOf.TryGetValue("muster_red", out int redComp) &&
                compOf.TryGetValue("muster_blue", out int blueComp) &&
                redComp == blueComp;

            double redX = 0, redY = 0, blueX = 0, blueY = 0;
            var tanks = def["tanks"].AsArray();
            if (tanks != null)
            {
                if (tanks.Count > MaxArenaUnits)
                    report.Diagnostics.Add($"[TOO_MANY_TANKS] Arena places {tanks.Count} units (engine max {MaxArenaUnits}).");
                var seenIds = new HashSet<string>(StringComparer.Ordinal);
                var seenCells = new Dictionary<string, string>(StringComparer.Ordinal);
                for (int i = 0; i < tanks.Count; i++)
                {
                    var t = tanks[i];
                    if (!t.IsObject) continue;
                    string id = t.Str("id", "?");
                    string team = t.Str("team", "red");
                    int x = t.Int("x", 0);
                    int y = t.Int("y", 0);
                    int hdg = t.Int("heading_mdeg", 0);

                    if (!seenIds.Add(id))
                        report.Diagnostics.Add($"[DUPLICATE_TANK_ID] Tank slot '{id}' is declared twice.");
                    string cellKey = x + "," + y;
                    if (seenCells.TryGetValue(cellKey, out string existingId))
                        report.Diagnostics.Add($"[DUPLICATE_TANK_CELL] Tank '{id}' shares spawn cell ({x}, {y}) with '{existingId}'.");
                    else
                        seenCells[cellKey] = id;

                    if (hdg < 0 || hdg >= 360000)
                        report.Diagnostics.Add($"[INVALID_TANK_HEADING] Tank '{id}' heading_mdeg ({hdg}) must be 0..359999.");

                    if (!InBounds(x, y, cols, rows))
                        report.Diagnostics.Add($"[TANK_OUT_OF_BOUNDS] Tank '{id}' ({x}, {y}) is outside grid.");

                    if (!zoneByTeam.TryGetValue(team, out var z))
                    {
                        report.Diagnostics.Add($"[NO_TEAM_ENTRY_ZONE] Tank '{id}' has no entry zone for team '{team}'.");
                    }
                    else
                    {
                        int minX = Math.Min(z.x0, z.x1);
                        int maxX = Math.Max(z.x0, z.x1);
                        int minY = Math.Min(z.y0, z.y1);
                        int maxY = Math.Max(z.y0, z.y1);
                        if (x < minX || x > maxX || y < minY || y > maxY)
                            report.Diagnostics.Add($"[TANK_OUTSIDE_ENTRY_ZONE] Tank '{id}' spawns outside {team} entry zone.");
                    }

                    if (team == "red") { report.RedCount++; redX += x; redY += y; }
                    else if (team == "blue") { report.BlueCount++; blueX += x; blueY += y; }
                }
            }

            if (report.RedCount != report.BlueCount)
                report.Diagnostics.Add($"[UNBALANCED_TEAM_SPAWNS] Spawn counts differ: Red ({report.RedCount}) vs Blue ({report.BlueCount}).");

            double rCx = report.RedCount > 0 ? redX / report.RedCount : 0.0;
            double rCy = report.RedCount > 0 ? redY / report.RedCount : 0.0;
            double bCx = report.BlueCount > 0 ? blueX / report.BlueCount : 0.0;
            double bCy = report.BlueCount > 0 ? blueY / report.BlueCount : 0.0;

            var seenModeWords = new HashSet<string>(StringComparer.Ordinal);
            var modes = def["modes"].AsArray();
            if (modes != null)
            {
                for (int i = 0; i < modes.Count; i++)
                {
                    var m = modes[i];
                    if (!m.IsObject) continue;
                    string mode = m.Str("mode", "hold");
                    string spot = m.Str("spot", string.Empty);
                    int radiusCells = m.Int("radius_cells", 0);
                    int holdMs = m.Int("hold_ms", 0);
                    int radiusM = (int)Math.Round(Math.Max(0, radiusCells) * cellM, MidpointRounding.AwayFromZero);
                    int holdSec = (int)Math.Round(Math.Max(0, holdMs) / 1000.0, MidpointRounding.AwayFromZero);

                    if (!seenModeWords.Add(mode))
                        report.Diagnostics.Add($"[DUPLICATE_MODE_WORD] Mode '{mode}' is declared twice.");
                    if (radiusCells < 1 || radiusCells > MaxHoldRadiusCells)
                        report.Diagnostics.Add($"[HOLD_RADIUS_OUT_OF_BOUNDS] Mode '{mode}' radius_cells ({radiusCells}) must be 1..{MaxHoldRadiusCells}.");
                    if (holdMs < MinHoldMs || holdMs > MaxHoldMs || holdMs % 1000 != 0)
                        report.Diagnostics.Add($"[HOLD_DURATION_INVALID] Mode '{mode}' hold_ms ({holdMs}) must be whole seconds in {MinHoldMs}..{MaxHoldMs}.");

                    if (!spotPos.TryGetValue(spot, out var sp))
                    {
                        report.Diagnostics.Add($"[UNKNOWN_MODE_SPOT] Mode '{mode}' targets unknown spot '{spot}'.");
                        report.Objectives.Add(new StudioArenaObjectiveFairness
                        {
                            Spot = spot,
                            Mode = mode,
                            RadiusM = radiusM,
                            HoldSeconds = holdSec,
                            RedDistM = 0,
                            BlueDistM = 0,
                            DeltaM = 0,
                            Balanced = false,
                            OverlapsEntryZone = false,
                        });
                        continue;
                    }
                    string hitTeam = HoldSquareOverlapsEntryZone(sp.x, sp.y, radiusCells, cols, rows, zones);
                    if (!string.IsNullOrEmpty(hitTeam))
                        report.Diagnostics.Add($"[HOLD_OVERLAPS_ENTRY_ZONE] Mode '{mode}' at '{spot}' (r={radiusCells}) reaches the {hitTeam} entry zone.");

                    int rDist = (int)Math.Round(Math.Sqrt((sp.x - rCx) * (sp.x - rCx) + (sp.y - rCy) * (sp.y - rCy)) * cellM, MidpointRounding.AwayFromZero);
                    int bDist = (int)Math.Round(Math.Sqrt((sp.x - bCx) * (sp.x - bCx) + (sp.y - bCy) * (sp.y - bCy)) * cellM, MidpointRounding.AwayFromZero);
                    int delta = Math.Abs(rDist - bDist);
                    report.Objectives.Add(new StudioArenaObjectiveFairness
                    {
                        Spot = spot,
                        Mode = mode,
                        RadiusM = radiusM,
                        HoldSeconds = holdSec,
                        RedDistM = rDist,
                        BlueDistM = bDist,
                        DeltaM = delta,
                        Balanced = delta <= 150,
                        OverlapsEntryZone = !string.IsNullOrEmpty(hitTeam),
                    });
                }
            }

            return report;
        }

        public static JsonNode MoveKeySpot(JsonNode doc, string spotName, int x, int y)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(spotName)) return doc;
            var next = doc.Clone();
            if (!TryLocateArena(next, out _, out JsonNode def)) return doc;
            int cols = Math.Max(1, def.Int("cols", 256));
            int rows = Math.Max(1, def.Int("rows", 256));
            int cx = Math.Max(0, Math.Min(cols - 1, x));
            int cy = Math.Max(0, Math.Min(rows - 1, y));

            var spots = def["key_spots"].AsArray();
            if (spots != null)
            {
                for (int i = 0; i < spots.Count; i++)
                {
                    var s = spots[i];
                    if (s.IsObject && string.Equals(s.Str("name", string.Empty), spotName, StringComparison.Ordinal))
                    {
                        s.AsObject()["x"] = JsonNode.FromLong(cx);
                        s.AsObject()["y"] = JsonNode.FromLong(cy);
                        break;
                    }
                }
            }
            return next;
        }

        public static JsonNode UpdateHoldMode(JsonNode doc, int modeIndex, string spot = null, int? radiusCells = null, int? holdMs = null)
        {
            if (doc == null || !doc.IsObject || modeIndex < 0) return doc;
            var next = doc.Clone();
            if (!TryLocateArena(next, out _, out JsonNode def)) return doc;
            var modes = def["modes"].AsArray();
            if (modes == null || modeIndex >= modes.Count || !modes[modeIndex].IsObject) return next;
            var target = modes[modeIndex].AsObject();

            if (!string.IsNullOrWhiteSpace(spot))
                target["spot"] = JsonNode.FromString(spot.Trim());
            if (radiusCells.HasValue)
                target["radius_cells"] = JsonNode.FromLong(Math.Max(1, Math.Min(MaxHoldRadiusCells, radiusCells.Value)));
            if (holdMs.HasValue)
            {
                int snapped = (int)(Math.Round(holdMs.Value / 1000.0, MidpointRounding.AwayFromZero) * 1000.0);
                target["hold_ms"] = JsonNode.FromLong(Math.Max(MinHoldMs, Math.Min(MaxHoldMs, snapped)));
            }
            return next;
        }

        public static JsonNode AddWaypointNode(JsonNode doc, string id, int x, int y, string connectToId = null)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrWhiteSpace(id)) return doc;
            var next = doc.Clone();
            if (!TryLocateArena(next, out _, out JsonNode def)) return doc;
            int cols = Math.Max(1, def.Int("cols", 256));
            int rows = Math.Max(1, def.Int("rows", 256));
            int cx = Math.Max(0, Math.Min(cols - 1, x));
            int cy = Math.Max(0, Math.Min(rows - 1, y));
            string cleanId = id.Trim();

            var wp = def["waypoints"];
            if (!wp.IsObject)
            {
                wp = JsonNode.NewObject();
                wp["nodes"] = JsonNode.NewArray();
                wp["edges"] = JsonNode.NewArray();
                def.AsObject()["waypoints"] = wp;
            }
            var nodes = wp["nodes"].AsArray();
            if (nodes == null)
            {
                var na = JsonNode.NewArray();
                wp.AsObject()["nodes"] = na;
                nodes = na.AsArray();
            }

            bool exists = false;
            for (int i = 0; i < nodes.Count; i++)
            {
                if (nodes[i].IsObject && string.Equals(nodes[i].Str("id", string.Empty), cleanId, StringComparison.Ordinal))
                {
                    exists = true;
                    break;
                }
            }
            if (!exists)
            {
                if (nodes.Count >= MaxWaypointNodes) return doc;
                var nodeObj = JsonNode.NewObject();
                nodeObj["id"] = JsonNode.FromString(cleanId);
                nodeObj["x"] = JsonNode.FromLong(cx);
                nodeObj["y"] = JsonNode.FromLong(cy);
                nodes.Add(nodeObj);
            }

            if (!string.IsNullOrWhiteSpace(connectToId) && !string.Equals(connectToId.Trim(), cleanId, StringComparison.Ordinal))
            {
                string peer = connectToId.Trim();
                bool peerExists = false;
                for (int i = 0; i < nodes.Count; i++)
                {
                    if (nodes[i].IsObject && string.Equals(nodes[i].Str("id", string.Empty), peer, StringComparison.Ordinal))
                    {
                        peerExists = true;
                        break;
                    }
                }
                var edges = wp["edges"].AsArray();
                if (edges == null)
                {
                    var ea = JsonNode.NewArray();
                    wp.AsObject()["edges"] = ea;
                    edges = ea.AsArray();
                }
                if (peerExists && edges.Count < MaxWaypointEdges)
                {
                    bool alreadyConnected = false;
                    for (int i = 0; i < edges.Count; i++)
                    {
                        var existing = edges[i].AsArray();
                        if (existing == null || existing.Count < 2) continue;
                        string ea = existing[0].AsString(string.Empty);
                        string eb = existing[1].AsString(string.Empty);
                        if ((string.Equals(ea, peer, StringComparison.Ordinal) && string.Equals(eb, cleanId, StringComparison.Ordinal)) ||
                            (string.Equals(ea, cleanId, StringComparison.Ordinal) && string.Equals(eb, peer, StringComparison.Ordinal)))
                        {
                            alreadyConnected = true;
                            break;
                        }
                    }
                    if (!alreadyConnected)
                    {
                        var pair = JsonNode.NewArray();
                        pair.AsArray().Add(JsonNode.FromString(peer));
                        pair.AsArray().Add(JsonNode.FromString(cleanId));
                        edges.Add(pair);
                    }
                }
            }

            return next;
        }

        public static JsonNode UpdateTankSpawn(JsonNode doc, string tankId, int? x = null, int? y = null, int? headingMdeg = null, string unit = null)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(tankId)) return doc;
            var next = doc.Clone();
            if (!TryLocateArena(next, out _, out JsonNode def)) return doc;
            int cols = Math.Max(1, def.Int("cols", 256));
            int rows = Math.Max(1, def.Int("rows", 256));
            var tanks = def["tanks"].AsArray();
            if (tanks == null) return next;

            for (int i = 0; i < tanks.Count; i++)
            {
                var t = tanks[i];
                if (!t.IsObject || !string.Equals(t.Str("id", string.Empty), tankId, StringComparison.Ordinal)) continue;
                string team = t.Str("team", "red");
                int minX = 0, maxX = cols - 1, minY = 0, maxY = rows - 1;
                var rawZones = def["entry_zones"].AsArray();
                if (rawZones != null)
                {
                    for (int zi = 0; zi < rawZones.Count; zi++)
                    {
                        var z = rawZones[zi];
                        if (z.IsObject && string.Equals(z.Str("team", string.Empty), team, StringComparison.Ordinal))
                        {
                            minX = Math.Max(0, Math.Min(z.Int("x0", 0), z.Int("x1", cols - 1)));
                            maxX = Math.Min(cols - 1, Math.Max(z.Int("x0", 0), z.Int("x1", cols - 1)));
                            minY = Math.Max(0, Math.Min(z.Int("y0", 0), z.Int("y1", rows - 1)));
                            maxY = Math.Min(rows - 1, Math.Max(z.Int("y0", 0), z.Int("y1", rows - 1)));
                            break;
                        }
                    }
                }
                var obj = t.AsObject();
                if (x.HasValue) obj["x"] = JsonNode.FromLong(Math.Max(minX, Math.Min(maxX, x.Value)));
                if (y.HasValue) obj["y"] = JsonNode.FromLong(Math.Max(minY, Math.Min(maxY, y.Value)));
                if (headingMdeg.HasValue) obj["heading_mdeg"] = JsonNode.FromLong(((headingMdeg.Value % 360000) + 360000) % 360000);
                if (!string.IsNullOrWhiteSpace(unit)) obj["unit"] = JsonNode.FromString(unit.Trim());
                break;
            }
            return next;
        }

        public static JsonNode MirrorRedToBlueSpawns(JsonNode doc)
        {
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            if (!TryLocateArena(next, out _, out JsonNode def)) return doc;

            int cols = Math.Max(1, def.Int("cols", 256));
            int rows = Math.Max(1, def.Int("rows", 256));
            var tanks = def["tanks"].AsArray();
            if (tanks == null) return next;

            int blueMinX = 0, blueMaxX = cols - 1, blueMinY = 0, blueMaxY = rows - 1;
            var rawZones = def["entry_zones"].AsArray();
            if (rawZones != null)
            {
                for (int i = 0; i < rawZones.Count; i++)
                {
                    var z = rawZones[i];
                    if (z.IsObject && string.Equals(z.Str("team", string.Empty), "blue", StringComparison.Ordinal))
                    {
                        blueMinX = Math.Max(0, Math.Min(z.Int("x0", 0), z.Int("x1", cols - 1)));
                        blueMaxX = Math.Min(cols - 1, Math.Max(z.Int("x0", 0), z.Int("x1", cols - 1)));
                        blueMinY = Math.Max(0, Math.Min(z.Int("y0", 0), z.Int("y1", rows - 1)));
                        blueMaxY = Math.Min(rows - 1, Math.Max(z.Int("y0", 0), z.Int("y1", rows - 1)));
                        break;
                    }
                }
            }

            var rebuilt = JsonNode.NewArray();
            var reds = new List<JsonNode>();
            var occupied = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < tanks.Count; i++)
            {
                if (tanks[i].IsObject && string.Equals(tanks[i].Str("team", string.Empty), "red", StringComparison.Ordinal))
                {
                    reds.Add(tanks[i].Clone());
                    rebuilt.Add(tanks[i].Clone());
                    occupied.Add(tanks[i].Int("x", 6) + "," + tanks[i].Int("y", 97));
                }
            }

            for (int i = 0; i < reds.Count; i++)
            {
                var r = reds[i];
                int rx = r.Int("x", 6);
                int ry = r.Int("y", 97);
                int hdg = r.Int("heading_mdeg", 90000);
                int normHdg = ((hdg % 360000) + 360000) % 360000;
                int mirroredHdg = (360000 - normHdg) % 360000;
                string redId = r.Str("id", "red_" + (i + 1));
                string blueId = redId.StartsWith("red_", StringComparison.Ordinal) ? "blue_" + redId.Substring(4) : "blue_" + (i + 1);
                string redName = r.Str("name", "Red Tank " + (i + 1));
                bool startsWithRedWord = redName.StartsWith("Red", StringComparison.OrdinalIgnoreCase) &&
                    (redName.Length == 3 || (!char.IsLetterOrDigit(redName[3]) && redName[3] != '_'));
                string blueName = startsWithRedWord ? "Blue" + redName.Substring(3) : redName;
                int prefX = Math.Max(0, Math.Min(cols - 1, cols - 1 - rx));
                var cell = PickFreeCellInBounds(prefX, ry, blueMinX, blueMaxX, blueMinY, blueMaxY, occupied);
                occupied.Add(cell.x + "," + cell.y);

                var b = JsonNode.NewObject();
                b["id"] = JsonNode.FromString(blueId);
                b["name"] = JsonNode.FromString(blueName);
                b["team"] = JsonNode.FromString("blue");
                b["x"] = JsonNode.FromLong(cell.x);
                b["y"] = JsonNode.FromLong(cell.y);
                b["heading_mdeg"] = JsonNode.FromLong(mirroredHdg);
                b["unit"] = JsonNode.FromString(r.Str("unit", "tacsim.unit.line_tank"));
                rebuilt.Add(b);
            }

            def["tanks"] = rebuilt;
            return next;
        }

        /// <summary>Why the server refuses a key spot's name beside the earlier ones, or null (check_spot_name and
        /// is_designator_shaped, crates/tacsim/src/definitions/arena.rs). R and B are the teams' letters.</summary>
        public static string SpotNameProblem(string name, IEnumerable<string> earlier)
        {
            name = name ?? string.Empty;
            int bytes = Encoding.UTF8.GetByteCount(name);
            if (bytes < 2 || bytes > MaxSpotNameBytes) return $"a spot's name is 2 to {MaxSpotNameBytes} bytes";
            foreach (char c in name)
                if (c < ' ' || c > '~') return "a spot's name is printable ASCII";
            if (name.Trim() != name || name.Trim().Length == 0) return "a spot's name neither starts nor ends with a space";
            foreach (string other in earlier)
                if (string.Equals(other, name, StringComparison.OrdinalIgnoreCase))
                    return $"a spot's name is its own whatever the case; {other} is taken";
            if (System.Text.RegularExpressions.Regex.IsMatch(name, "^([RrBb][A-Za-z]+|[Xx][0-9]+)$"))
                return "a spot's name may not read as a contact's designator";
            return null;
        }

        /// <summary>Why this arena cannot take a new key spot of this name, or null.</summary>
        public static string NewSpotProblem(JsonNode doc, string name)
        {
            if (!TryLocateArena(doc, out _, out JsonNode def)) return null;
            var names = new List<string>();
            var spots = def["key_spots"].AsArray();
            for (int i = 0; spots != null && i < spots.Count; i++)
                if (spots[i].IsObject) names.Add(spots[i].Str("name", string.Empty));
            return SpotNameProblem((name ?? string.Empty).Trim(), names);
        }

        public static JsonNode AddKeySpot(JsonNode doc, string name, int x, int y)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrWhiteSpace(name)) return doc;
            string cleanName = name.Trim();
            if (!TryLocateArena(doc, out _, out JsonNode probeDef)) return doc;
            var probeSpots = probeDef["key_spots"].AsArray();
            if (probeSpots != null && probeSpots.Count >= MaxKeySpots) return doc;
            if (NewSpotProblem(doc, cleanName) != null) return doc;

            var next = doc.Clone();
            TryLocateArena(next, out _, out JsonNode def);
            int cols = Math.Max(1, def.Int("cols", 256));
            int rows = Math.Max(1, def.Int("rows", 256));
            int cx = Math.Max(0, Math.Min(cols - 1, x));
            int cy = Math.Max(0, Math.Min(rows - 1, y));
            if (!def["key_spots"].IsArray) def["key_spots"] = JsonNode.NewArray();
            var spot = JsonNode.NewObject();
            spot["name"] = JsonNode.FromString(cleanName);
            spot["x"] = JsonNode.FromLong(cx);
            spot["y"] = JsonNode.FromLong(cy);
            def["key_spots"].Add(spot);
            return next;
        }

        public static JsonNode RemoveKeySpot(JsonNode doc, string spotName)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(spotName)) return doc;
            if (!TryLocateArena(doc, out _, out JsonNode probeDef)) return doc;
            var probeSpots = probeDef["key_spots"].AsArray();
            if (probeSpots == null || probeSpots.Count <= 1) return doc;
            bool exists = false;
            for (int i = 0; i < probeSpots.Count; i++)
            {
                if (probeSpots[i].IsObject && string.Equals(probeSpots[i].Str("name", string.Empty), spotName, StringComparison.Ordinal))
                {
                    exists = true;
                    break;
                }
            }
            if (!exists) return doc;
            var probeModes = probeDef["modes"].AsArray();
            if (probeModes != null)
            {
                for (int i = 0; i < probeModes.Count; i++)
                {
                    if (probeModes[i].IsObject && string.Equals(probeModes[i].Str("spot", string.Empty), spotName, StringComparison.Ordinal))
                        return doc;
                }
            }

            var next = doc.Clone();
            TryLocateArena(next, out _, out JsonNode def);
            var oldSpots = def["key_spots"].AsArray();
            var updated = JsonNode.NewArray();
            for (int i = 0; i < oldSpots.Count; i++)
            {
                if (oldSpots[i].IsObject && string.Equals(oldSpots[i].Str("name", string.Empty), spotName, StringComparison.Ordinal))
                    continue;
                updated.Add(oldSpots[i]);
            }
            def["key_spots"] = updated;
            return next;
        }

        public static JsonNode RemoveWaypointNode(JsonNode doc, string nodeId)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrWhiteSpace(nodeId)) return doc;
            string cleanId = nodeId.Trim();
            if (string.Equals(cleanId, "muster_red", StringComparison.Ordinal) ||
                string.Equals(cleanId, "muster_blue", StringComparison.Ordinal))
                return doc;
            if (!TryLocateArena(doc, out _, out JsonNode probeDef) || !probeDef["waypoints"].IsObject) return doc;
            var probeNodes = probeDef["waypoints"]["nodes"].AsArray();
            if (probeNodes == null) return doc;
            bool exists = false;
            for (int i = 0; i < probeNodes.Count; i++)
            {
                if (probeNodes[i].IsObject && string.Equals(probeNodes[i].Str("id", string.Empty), cleanId, StringComparison.Ordinal))
                {
                    exists = true;
                    break;
                }
            }
            if (!exists) return doc;

            var next = doc.Clone();
            TryLocateArena(next, out _, out JsonNode def);
            var wp = def["waypoints"];
            var oldNodes = wp["nodes"].AsArray();
            var nextNodes = JsonNode.NewArray();
            for (int i = 0; i < oldNodes.Count; i++)
            {
                if (oldNodes[i].IsObject && string.Equals(oldNodes[i].Str("id", string.Empty), cleanId, StringComparison.Ordinal))
                    continue;
                nextNodes.Add(oldNodes[i]);
            }
            wp["nodes"] = nextNodes;

            var oldEdges = wp["edges"].AsArray();
            var nextEdges = JsonNode.NewArray();
            if (oldEdges != null)
            {
                for (int i = 0; i < oldEdges.Count; i++)
                {
                    var pair = oldEdges[i].AsArray();
                    if (pair == null || pair.Count < 2) continue;
                    string ea = pair[0].AsString(string.Empty);
                    string eb = pair[1].AsString(string.Empty);
                    if (string.Equals(ea, cleanId, StringComparison.Ordinal) ||
                        string.Equals(eb, cleanId, StringComparison.Ordinal))
                        continue;
                    nextEdges.Add(oldEdges[i]);
                }
            }
            wp["edges"] = nextEdges;
            return next;
        }

        public static JsonNode ToggleWaypointEdge(JsonNode doc, string nodeA, string nodeB)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrWhiteSpace(nodeA) || string.IsNullOrWhiteSpace(nodeB)) return doc;
            string a = nodeA.Trim();
            string b = nodeB.Trim();
            if (string.Equals(a, b, StringComparison.Ordinal)) return doc;
            if (!TryLocateArena(doc, out _, out JsonNode probeDef) || !probeDef["waypoints"].IsObject) return doc;
            var probeNodes = probeDef["waypoints"]["nodes"].AsArray();
            if (probeNodes == null) return doc;
            bool hasA = false, hasB = false;
            for (int i = 0; i < probeNodes.Count; i++)
            {
                if (!probeNodes[i].IsObject) continue;
                string id = probeNodes[i].Str("id", string.Empty);
                if (string.Equals(id, a, StringComparison.Ordinal)) hasA = true;
                if (string.Equals(id, b, StringComparison.Ordinal)) hasB = true;
            }
            if (!hasA || !hasB) return doc;

            var probeEdges = probeDef["waypoints"]["edges"].AsArray();
            int matchIdx = -1;
            if (probeEdges != null)
            {
                for (int i = 0; i < probeEdges.Count; i++)
                {
                    var pair = probeEdges[i].AsArray();
                    if (pair == null || pair.Count < 2) continue;
                    string ea = pair[0].AsString(string.Empty);
                    string eb = pair[1].AsString(string.Empty);
                    if ((string.Equals(ea, a, StringComparison.Ordinal) && string.Equals(eb, b, StringComparison.Ordinal)) ||
                        (string.Equals(ea, b, StringComparison.Ordinal) && string.Equals(eb, a, StringComparison.Ordinal)))
                    {
                        matchIdx = i;
                        break;
                    }
                }
                if (matchIdx < 0 && probeEdges.Count >= MaxWaypointEdges) return doc;
            }

            var next = doc.Clone();
            TryLocateArena(next, out _, out JsonNode def);
            var wp = def["waypoints"];
            var oldEdges = wp["edges"].AsArray();
            var nextEdges = JsonNode.NewArray();
            if (oldEdges != null)
            {
                for (int i = 0; i < oldEdges.Count; i++)
                {
                    if (i == matchIdx) continue;
                    nextEdges.Add(oldEdges[i]);
                }
            }
            if (matchIdx < 0)
            {
                var pair = JsonNode.NewArray();
                pair.Add(JsonNode.FromString(a));
                pair.Add(JsonNode.FromString(b));
                nextEdges.Add(pair);
            }
            wp["edges"] = nextEdges;
            return next;
        }

        public static JsonNode AddHoldMode(JsonNode doc, string spot = null, int radiusCells = 6, int holdMs = 120000)
        {
            if (doc == null || !doc.IsObject) return doc;
            if (!TryLocateArena(doc, out _, out JsonNode probeDef)) return doc;
            string targetSpot = string.IsNullOrWhiteSpace(spot) ? string.Empty : spot.Trim();
            if (string.IsNullOrEmpty(targetSpot))
            {
                var probeSpots = probeDef["key_spots"].AsArray();
                if (probeSpots != null && probeSpots.Count > 0 && probeSpots[0].IsObject)
                    targetSpot = probeSpots[0].Str("name", string.Empty).Trim();
            }
            if (string.IsNullOrEmpty(targetSpot)) return doc;
            // The server refuses a mode word declared twice.
            var probeModes = probeDef["modes"].AsArray();
            if (probeModes != null && probeModes.Exists(m => m.IsObject && m.Str("mode", string.Empty) == "hold")) return doc;

            var next = doc.Clone();
            TryLocateArena(next, out _, out JsonNode def);
            if (!def["modes"].IsArray) def["modes"] = JsonNode.NewArray();
            int safeRadius = Math.Max(1, Math.Min(MaxHoldRadiusCells, radiusCells));
            int snappedMs = Math.Max(MinHoldMs, Math.Min(MaxHoldMs, (int)(Math.Round(holdMs / 1000.0, MidpointRounding.AwayFromZero) * 1000.0)));
            var mode = JsonNode.NewObject();
            mode["mode"] = JsonNode.FromString("hold");
            mode["spot"] = JsonNode.FromString(targetSpot);
            mode["radius_cells"] = JsonNode.FromLong(safeRadius);
            mode["hold_ms"] = JsonNode.FromLong(snappedMs);
            def["modes"].Add(mode);
            return next;
        }

        /// <summary>Remove a mode. A ground without one is fought to elimination, and its file then has no
        /// `modes`.</summary>
        public static JsonNode RemoveHoldMode(JsonNode doc, int modeIndex)
        {
            if (doc == null || !doc.IsObject || modeIndex < 0) return doc;
            if (!TryLocateArena(doc, out _, out JsonNode probeDef)) return doc;
            var probeModes = probeDef["modes"].AsArray();
            if (probeModes == null || modeIndex >= probeModes.Count) return doc;

            var next = doc.Clone();
            TryLocateArena(next, out _, out JsonNode def);
            var oldModes = def["modes"].AsArray();
            var nextModes = JsonNode.NewArray();
            for (int i = 0; i < oldModes.Count; i++)
            {
                if (i == modeIndex) continue;
                nextModes.Add(oldModes[i]);
            }
            if (nextModes.Count > 0) def["modes"] = nextModes;
            else def.RemoveKey("modes");
            return next;
        }

        public static JsonNode AddTankSpawn(JsonNode doc, string team, string unit = "tacsim.unit.line_tank")
        {
            if (doc == null || !doc.IsObject) return doc;
            if (!TryLocateArena(doc, out _, out JsonNode probeDef)) return doc;
            var probeTanks = probeDef["tanks"].AsArray();
            if (probeTanks != null && probeTanks.Count >= MaxArenaUnits) return doc;

            string normTeam = string.Equals(team, "blue", StringComparison.OrdinalIgnoreCase) ? "blue" : "red";
            var next = doc.Clone();
            TryLocateArena(next, out _, out JsonNode def);
            int cols = Math.Max(1, def.Int("cols", 256));
            int rows = Math.Max(1, def.Int("rows", 256));
            if (!def["tanks"].IsArray) def["tanks"] = JsonNode.NewArray();
            var tanks = def["tanks"].AsArray();

            var existingIds = new HashSet<string>(StringComparer.Ordinal);
            var occupied = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < tanks.Count; i++)
            {
                if (!tanks[i].IsObject) continue;
                existingIds.Add(tanks[i].Str("id", string.Empty));
                occupied.Add(tanks[i].Int("x", 0) + "," + tanks[i].Int("y", 0));
            }
            int n = 1;
            while (existingIds.Contains(normTeam + "_" + n)) n++;
            string tankId = normTeam + "_" + n;
            string labelPrefix = normTeam == "red" ? "Red" : "Blue";

            int minX = normTeam == "red" ? 0 : Math.Max(0, cols - 16);
            int maxX = normTeam == "red" ? Math.Min(cols - 1, 15) : cols - 1;
            int minY = 0;
            int maxY = rows - 1;
            var rawZones = def["entry_zones"].AsArray();
            if (rawZones != null)
            {
                for (int i = 0; i < rawZones.Count; i++)
                {
                    var z = rawZones[i];
                    if (z.IsObject && string.Equals(z.Str("team", string.Empty), normTeam, StringComparison.Ordinal))
                    {
                        minX = Math.Max(0, Math.Min(z.Int("x0", 0), z.Int("x1", cols - 1)));
                        maxX = Math.Min(cols - 1, Math.Max(z.Int("x0", 0), z.Int("x1", cols - 1)));
                        minY = Math.Max(0, Math.Min(z.Int("y0", 0), z.Int("y1", rows - 1)));
                        maxY = Math.Min(rows - 1, Math.Max(z.Int("y0", 0), z.Int("y1", rows - 1)));
                        break;
                    }
                }
            }

            int prefX = (minX + maxX) / 2;
            int prefY = (minY + maxY) / 2;
            var cell = PickFreeCellInBounds(prefX, prefY, minX, maxX, minY, maxY, occupied);
            string cleanUnit = string.IsNullOrWhiteSpace(unit) ? "tacsim.unit.line_tank" : unit.Trim();

            var spawn = JsonNode.NewObject();
            spawn["id"] = JsonNode.FromString(tankId);
            spawn["name"] = JsonNode.FromString(labelPrefix + " Tank " + n);
            spawn["team"] = JsonNode.FromString(normTeam);
            spawn["x"] = JsonNode.FromLong(cell.x);
            spawn["y"] = JsonNode.FromLong(cell.y);
            spawn["heading_mdeg"] = JsonNode.FromLong(normTeam == "red" ? 90000L : 270000L);
            spawn["unit"] = JsonNode.FromString(cleanUnit);
            def["tanks"].Add(spawn);
            return next;
        }

        public static JsonNode RemoveTankSpawn(JsonNode doc, string tankId)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(tankId)) return doc;
            if (!TryLocateArena(doc, out _, out JsonNode probeDef)) return doc;
            var probeTanks = probeDef["tanks"].AsArray();
            if (probeTanks == null) return doc;
            string targetTeam = null;
            for (int i = 0; i < probeTanks.Count; i++)
            {
                if (probeTanks[i].IsObject && string.Equals(probeTanks[i].Str("id", string.Empty), tankId, StringComparison.Ordinal))
                {
                    targetTeam = probeTanks[i].Str("team", string.Empty);
                    break;
                }
            }
            if (targetTeam == null) return doc;
            int teamCount = 0;
            for (int i = 0; i < probeTanks.Count; i++)
            {
                if (probeTanks[i].IsObject && string.Equals(probeTanks[i].Str("team", string.Empty), targetTeam, StringComparison.Ordinal))
                    teamCount++;
            }
            if (teamCount <= 1) return doc;

            var next = doc.Clone();
            TryLocateArena(next, out _, out JsonNode def);
            var oldTanks = def["tanks"].AsArray();
            var nextTanks = JsonNode.NewArray();
            for (int i = 0; i < oldTanks.Count; i++)
            {
                if (oldTanks[i].IsObject && string.Equals(oldTanks[i].Str("id", string.Empty), tankId, StringComparison.Ordinal))
                    continue;
                nextTanks.Add(oldTanks[i]);
            }
            def["tanks"] = nextTanks;
            return next;
        }

        public static readonly IReadOnlyList<(string Id, string Label)> ArenaScenarioPresets = new[]
        {
            ("crossroads_basin", "Crossroads Basin (3v3 Classic Hold)"),
            ("twin_ridge_corridor", "Twin Ridge Corridor (4v4 Dual-Lane)"),
            ("citadel_siege", "Central Citadel (5v5 Heavy Armor)"),
            ("recon_skirmish", "Fast Recon Skirmish (2v2 Light)"),
        };

        /// <summary>
        /// Apply one of 4 mathematically symmetric battlefield scenario presets scaled to
        /// the arena's grid dimensions (exact parity with web applyArenaScenarioPreset).
        /// </summary>
        public static JsonNode ApplyScenarioPreset(JsonNode doc, string presetId)
        {
            if (doc == null || !doc.IsObject) return doc;
            if (!TryLocateArena(doc, out _, out _)) return doc;
            var next = doc.Clone();
            TryLocateArena(next, out _, out JsonNode def);

            int cols = Math.Max(64, Math.Min(MaxArenaSide, def.Int("cols", 256)));
            int rows = Math.Max(64, Math.Min(MaxArenaSide, def.Int("rows", 256)));
            int midX = cols / 2;
            int midY = rows / 2;
            int zoneHalfW = Math.Max(6, Math.Min(10, (int)Math.Floor(cols * 0.035)));
            int redX = Math.Max(zoneHalfW + 2, (int)Math.Floor(cols * 0.08));
            int blueX = Math.Min(cols - 1 - zoneHalfW - 2, 2 * midX - redX);
            int effectiveRedX = 2 * midX - blueX;
            int zoneY0 = Math.Max(4, (int)Math.Floor(rows * 0.25));
            int zoneY1 = Math.Min(rows - 5, (int)Math.Floor(rows * 0.75));
            int flankOffsetY = Math.Max(16, (int)Math.Floor(rows * 0.25));
            int gateOffsetX = Math.Max(20, (int)Math.Floor((midX - effectiveRedX) * 0.5));
            int northY = Math.Min(rows - 12, midY + flankOffsetY);
            int southY = Math.Max(12, midY - flankOffsetY);

            var zonesArr = JsonNode.NewArray();
            var rz = JsonNode.NewObject();
            rz["team"] = JsonNode.FromString("red");
            rz["x0"] = JsonNode.FromLong(Math.Max(0, effectiveRedX - zoneHalfW));
            rz["y0"] = JsonNode.FromLong(zoneY0);
            rz["x1"] = JsonNode.FromLong(Math.Min(midX - 16, effectiveRedX + zoneHalfW));
            rz["y1"] = JsonNode.FromLong(zoneY1);
            zonesArr.Add(rz);

            var bz = JsonNode.NewObject();
            bz["team"] = JsonNode.FromString("blue");
            bz["x0"] = JsonNode.FromLong(Math.Max(midX + 16, blueX - zoneHalfW));
            bz["y0"] = JsonNode.FromLong(zoneY0);
            bz["x1"] = JsonNode.FromLong(Math.Min(cols - 1, blueX + zoneHalfW));
            bz["y1"] = JsonNode.FromLong(zoneY1);
            zonesArr.Add(bz);

            (string id, int x, int y)[] nodes;
            (string a, string b)[] edges;
            (string name, int x, int y)[] spots;
            (string mode, string spot, int radius, int holdMs)[] modes;
            string[] teamUnits;

            if (string.Equals(presetId, "twin_ridge_corridor", StringComparison.Ordinal))
            {
                nodes = new[]
                {
                    ("muster_red", effectiveRedX, midY),
                    ("red_staging", effectiveRedX + gateOffsetX, midY),
                    ("north_pass", midX, northY),
                    ("south_pass", midX, southY),
                    ("blue_staging", blueX - gateOffsetX, midY),
                    ("muster_blue", blueX, midY),
                };
                edges = new[]
                {
                    ("muster_red", "red_staging"),
                    ("red_staging", "north_pass"),
                    ("red_staging", "south_pass"),
                    ("north_pass", "south_pass"),
                    ("north_pass", "blue_staging"),
                    ("south_pass", "blue_staging"),
                    ("blue_staging", "muster_blue"),
                };
                spots = new[] { ("North Pass", midX, northY), ("South Pass", midX, southY) };
                // An arena declares each mode once, so one of the two passes is the one to hold.
                modes = new[] { ("hold", "North Pass", 5, 90000) };
                teamUnits = new[] { "tacsim.unit.line_tank", "tacsim.unit.line_tank", "tacsim.unit.biped_mk2", "tacsim.unit.scout_mk1" };
            }
            else if (string.Equals(presetId, "citadel_siege", StringComparison.Ordinal))
            {
                nodes = new[]
                {
                    ("muster_red", effectiveRedX, midY),
                    ("west_gate", effectiveRedX + gateOffsetX, midY),
                    ("north_flank", midX, northY),
                    ("citadel", midX, midY),
                    ("south_flank", midX, southY),
                    ("east_gate", blueX - gateOffsetX, midY),
                    ("muster_blue", blueX, midY),
                };
                edges = new[]
                {
                    ("muster_red", "west_gate"),
                    ("west_gate", "citadel"),
                    ("west_gate", "north_flank"),
                    ("west_gate", "south_flank"),
                    ("north_flank", "citadel"),
                    ("south_flank", "citadel"),
                    ("citadel", "east_gate"),
                    ("north_flank", "east_gate"),
                    ("south_flank", "east_gate"),
                    ("east_gate", "muster_blue"),
                };
                spots = new[] { ("Citadel Plaza", midX, midY), ("North Flank", midX, northY), ("South Flank", midX, southY) };
                modes = new[] { ("hold", "Citadel Plaza", 8, 180000) };
                teamUnits = new[] { "tacsim.unit.line_tank", "tacsim.unit.line_tank", "tacsim.unit.line_tank", "tacsim.unit.biped_mk2", "tacsim.unit.scout_mk1" };
            }
            else if (string.Equals(presetId, "recon_skirmish", StringComparison.Ordinal))
            {
                nodes = new[]
                {
                    ("muster_red", effectiveRedX, midY),
                    ("relay_alpha", midX, northY),
                    ("relay_center", midX, midY),
                    ("relay_beta", midX, southY),
                    ("muster_blue", blueX, midY),
                };
                edges = new[]
                {
                    ("muster_red", "relay_alpha"),
                    ("muster_red", "relay_center"),
                    ("muster_red", "relay_beta"),
                    ("relay_alpha", "muster_blue"),
                    ("relay_center", "muster_blue"),
                    ("relay_beta", "muster_blue"),
                };
                spots = new[] { ("Center Relay", midX, midY), ("Alpha Dish", midX, northY), ("Beta Dish", midX, southY) };
                modes = new[] { ("hold", "Center Relay", 5, 60000) };
                teamUnits = new[] { "tacsim.unit.scout_mk1", "tacsim.unit.scout_mk1" };
            }
            else
            {
                nodes = new[]
                {
                    ("muster_red", effectiveRedX, midY),
                    ("north_ridge", midX, northY),
                    ("xroads", midX, midY),
                    ("south_ford", midX, southY),
                    ("muster_blue", blueX, midY),
                };
                edges = new[]
                {
                    ("muster_red", "north_ridge"),
                    ("muster_red", "xroads"),
                    ("muster_red", "south_ford"),
                    ("north_ridge", "muster_blue"),
                    ("xroads", "muster_blue"),
                    ("south_ford", "muster_blue"),
                };
                spots = new[] { ("Crossroads", midX, midY), ("North Ridge", midX, northY), ("South Ford", midX, southY) };
                modes = new[] { ("hold", "Crossroads", 6, 120000) };
                teamUnits = new[] { "tacsim.unit.line_tank", "tacsim.unit.line_tank", "tacsim.unit.scout_mk1" };
            }

            var nodesArr = JsonNode.NewArray();
            for (int i = 0; i < nodes.Length; i++)
            {
                var n = JsonNode.NewObject();
                n["id"] = JsonNode.FromString(nodes[i].id);
                n["x"] = JsonNode.FromLong(nodes[i].x);
                n["y"] = JsonNode.FromLong(nodes[i].y);
                nodesArr.Add(n);
            }
            var edgesArr = JsonNode.NewArray();
            for (int i = 0; i < edges.Length; i++)
            {
                var e = JsonNode.NewArray();
                e.Add(JsonNode.FromString(edges[i].a));
                e.Add(JsonNode.FromString(edges[i].b));
                edgesArr.Add(e);
            }
            var wpObj = JsonNode.NewObject();
            wpObj["nodes"] = nodesArr;
            wpObj["edges"] = edgesArr;

            var spotsArr = JsonNode.NewArray();
            for (int i = 0; i < spots.Length; i++)
            {
                var s = JsonNode.NewObject();
                s["name"] = JsonNode.FromString(spots[i].name);
                s["x"] = JsonNode.FromLong(spots[i].x);
                s["y"] = JsonNode.FromLong(spots[i].y);
                spotsArr.Add(s);
            }

            var modesArr = JsonNode.NewArray();
            for (int i = 0; i < modes.Length; i++)
            {
                var m = JsonNode.NewObject();
                m["mode"] = JsonNode.FromString(modes[i].mode);
                m["spot"] = JsonNode.FromString(modes[i].spot);
                m["radius_cells"] = JsonNode.FromLong(modes[i].radius);
                m["hold_ms"] = JsonNode.FromLong(modes[i].holdMs);
                modesArr.Add(m);
            }

            var tanksArr = JsonNode.NewArray();
            int count = teamUnits.Length;
            int spanY = Math.Max(4, zoneY1 - zoneY0 - 4);
            for (int i = 0; i < count; i++)
            {
                int sy = count == 1 ? midY : (int)Math.Round(zoneY0 + 2 + (double)(spanY * i) / (count - 1), MidpointRounding.AwayFromZero);
                var t = JsonNode.NewObject();
                t["id"] = JsonNode.FromString($"red_{i + 1}");
                t["name"] = JsonNode.FromString($"Red Unit {i + 1}");
                t["team"] = JsonNode.FromString("red");
                t["x"] = JsonNode.FromLong(effectiveRedX);
                t["y"] = JsonNode.FromLong(sy);
                t["heading_mdeg"] = JsonNode.FromLong(90000L);
                t["unit"] = JsonNode.FromString(teamUnits[i]);
                tanksArr.Add(t);
            }
            for (int i = 0; i < count; i++)
            {
                int sy = count == 1 ? midY : (int)Math.Round(zoneY0 + 2 + (double)(spanY * i) / (count - 1), MidpointRounding.AwayFromZero);
                var t = JsonNode.NewObject();
                t["id"] = JsonNode.FromString($"blue_{i + 1}");
                t["name"] = JsonNode.FromString($"Blue Unit {i + 1}");
                t["team"] = JsonNode.FromString("blue");
                t["x"] = JsonNode.FromLong(blueX);
                t["y"] = JsonNode.FromLong(sy);
                t["heading_mdeg"] = JsonNode.FromLong(270000L);
                t["unit"] = JsonNode.FromString(teamUnits[i]);
                tanksArr.Add(t);
            }

            def["entry_zones"] = zonesArr;
            def["key_spots"] = spotsArr;
            def["waypoints"] = wpObj;
            def["modes"] = modesArr;
            def["tanks"] = tanksArr;
            return next;
        }
    }
}
