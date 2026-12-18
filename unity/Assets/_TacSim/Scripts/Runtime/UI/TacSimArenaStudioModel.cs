// Pure DOM-free Tactical Arena Battlefield Map, Waypoint Road Graph,
// Objective Fairness Analyzer, and Team Spawn Mirror for the Unity Content Studio
// (parity with web arena-studio.ts, Content Studio PR 29).
using System;
using System.Collections.Generic;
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
        public readonly List<StudioArenaObjectiveFairness> Objectives = new List<StudioArenaObjectiveFairness>();
        public readonly List<string> Diagnostics = new List<string>();
    }

    public static class TacSimArenaStudioModel
    {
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
                WidthM = (int)Math.Round(cols * cellM),
                HeightM = (int)Math.Round(rows * cellM),
            };

            var spotPos = new Dictionary<string, (int x, int y)>(StringComparer.Ordinal);
            var spots = def["key_spots"].AsArray();
            if (spots != null)
            {
                report.KeySpotCount = spots.Count;
                for (int i = 0; i < spots.Count; i++)
                {
                    var s = spots[i];
                    if (!s.IsObject) continue;
                    string name = s.Str("name", string.Empty);
                    int x = s.Int("x", 0);
                    int y = s.Int("y", 0);
                    if (!string.IsNullOrEmpty(name)) spotPos[name] = (x, y);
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
                        nodePos[id] = (x, y);
                        if (!adj.ContainsKey(id)) adj[id] = new List<string>();
                        if (!InBounds(x, y, cols, rows))
                            report.Diagnostics.Add($"[WAYPOINT_OUT_OF_BOUNDS] Waypoint '{id}' ({x}, {y}) is outside grid.");
                    }
                }
                report.WaypointNodeCount = nodePos.Count;

                double roadMeters = 0.0;
                var edges = wp["edges"].AsArray();
                if (edges != null)
                {
                    report.WaypointEdgeCount = edges.Count;
                    for (int i = 0; i < edges.Count; i++)
                    {
                        var pair = edges[i].AsArray();
                        if (pair == null || pair.Count < 2) continue;
                        string a = pair[0].AsString(string.Empty);
                        string b = pair[1].AsString(string.Empty);
                        if (!nodePos.TryGetValue(a, out var pa) || !nodePos.TryGetValue(b, out var pb))
                        {
                            report.Diagnostics.Add($"[DANGLING_WAYPOINT_EDGE] Edge [{a}, {b}] references an unknown node.");
                            continue;
                        }
                        adj[a].Add(b);
                        adj[b].Add(a);
                        double dx = pb.x - pa.x;
                        double dy = pb.y - pa.y;
                        roadMeters += Math.Sqrt(dx * dx + dy * dy) * cellM;
                    }
                }
                report.RoadNetworkKm = Math.Round(roadMeters / 1000.0, 2);
            }

            var visited = new HashSet<string>(StringComparer.Ordinal);
            var compOf = new Dictionary<string, int>(StringComparer.Ordinal);
            int comps = 0;
            foreach (var kv in nodePos)
            {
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
                for (int i = 0; i < tanks.Count; i++)
                {
                    var t = tanks[i];
                    if (!t.IsObject) continue;
                    string team = t.Str("team", "red");
                    int x = t.Int("x", 0);
                    int y = t.Int("y", 0);
                    if (!InBounds(x, y, cols, rows))
                        report.Diagnostics.Add($"[TANK_OUT_OF_BOUNDS] Tank '{t.Str("id", "?")}' ({x}, {y}) is outside grid.");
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

            var modes = def["modes"].AsArray();
            if (modes != null)
            {
                for (int i = 0; i < modes.Count; i++)
                {
                    var m = modes[i];
                    if (!m.IsObject) continue;
                    string mode = m.Str("mode", "hold");
                    string spot = m.Str("spot", string.Empty);
                    int radiusM = (int)Math.Round(m.Int("radius_cells", 0) * cellM);
                    int holdSec = (int)Math.Round(m.Int("hold_ms", 0) / 1000.0);
                    if (!spotPos.TryGetValue(spot, out var sp))
                    {
                        report.Diagnostics.Add($"[UNKNOWN_MODE_SPOT] Mode '{mode}' targets unknown spot '{spot}'.");
                        continue;
                    }
                    int rDist = (int)Math.Round(Math.Sqrt((sp.x - rCx) * (sp.x - rCx) + (sp.y - rCy) * (sp.y - rCy)) * cellM);
                    int bDist = (int)Math.Round(Math.Sqrt((sp.x - bCx) * (sp.x - bCx) + (sp.y - bCy) * (sp.y - bCy)) * cellM);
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
                    });
                }
            }

            return report;
        }

        public static JsonNode MirrorRedToBlueSpawns(JsonNode doc)
        {
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            if (!TryLocateArena(next, out _, out JsonNode def)) return doc;

            int cols = Math.Max(1, def.Int("cols", 256));
            var tanks = def["tanks"].AsArray();
            if (tanks == null) return next;

            var rebuilt = JsonNode.NewArray();
            var reds = new List<JsonNode>();
            for (int i = 0; i < tanks.Count; i++)
            {
                if (tanks[i].IsObject && string.Equals(tanks[i].Str("team", string.Empty), "red", StringComparison.Ordinal))
                {
                    reds.Add(tanks[i].Clone());
                    rebuilt.Add(tanks[i].Clone());
                }
            }

            for (int i = 0; i < reds.Count; i++)
            {
                var r = reds[i];
                int rx = r.Int("x", 6);
                int ry = r.Int("y", 97);
                int hdg = r.Int("heading_mdeg", 90000);
                int flippedHdg = (hdg + 180000) % 360000;
                string redId = r.Str("id", "red_" + (i + 1));
                string blueId = redId.StartsWith("red_", StringComparison.Ordinal) ? "blue_" + redId.Substring(4) : "blue_" + (i + 1);
                string redName = r.Str("name", "Red Tank " + (i + 1));
                string blueName = redName.StartsWith("Red", StringComparison.OrdinalIgnoreCase) ? "Blue" + redName.Substring(3) : redName;

                var b = JsonNode.NewObject();
                b["id"] = JsonNode.FromString(blueId);
                b["name"] = JsonNode.FromString(blueName);
                b["team"] = JsonNode.FromString("blue");
                b["x"] = JsonNode.FromLong(Math.Max(0, Math.Min(cols - 1, cols - 1 - rx)));
                b["y"] = JsonNode.FromLong(ry);
                b["heading_mdeg"] = JsonNode.FromLong(flippedHdg);
                b["unit"] = JsonNode.FromString(r.Str("unit", "tacsim.unit.line_tank"));
                rebuilt.Add(b);
            }

            def["tanks"] = rebuilt;
            return next;
        }
    }
}
