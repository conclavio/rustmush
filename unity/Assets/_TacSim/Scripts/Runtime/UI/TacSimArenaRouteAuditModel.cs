// Tactical Arena Dijkstra Road-Network Arrival Timing & Graph Healer (PR 60).
// Unity parity with web/src/lib/content/arena-route-audit.ts.
using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioArenaRouteFinding
    {
        public string Severity = "error";
        public string Code = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioArenaObjectiveRoadTiming
    {
        public string SpotName = string.Empty;
        public string TargetNodeId = string.Empty;
        public int SpotRoadGapM;
        public bool RedReachable;
        public bool BlueReachable;
        public int RedRoadM;
        public int BlueRoadM;
        public int RoadDeltaM;
        public int RedTankS;
        public int BlueTankS;
        public int RedScoutS;
        public int BlueScoutS;
        public int RedWalkerS;
        public int BlueWalkerS;
        public bool Balanced;
        public readonly List<string> RedPathNodeIds = new List<string>();
        public readonly List<string> BluePathNodeIds = new List<string>();
    }

    public sealed class StudioArenaRouteAuditReport
    {
        public string RedMusterNodeId = string.Empty;
        public string BlueMusterNodeId = string.Empty;
        public int ComponentCount;
        public int DanglingEdgeCount;
        public int OutOfZoneSpawnCount;
        public int DuplicateSpawnCellCount;
        public int InvalidModeCount;
        public int OffRoadKeySpotCount;
        public int ErrorCount;
        public int WarningCount;
        public int RouteHealthScore = 100;
        public readonly List<StudioArenaObjectiveRoadTiming> Objectives = new List<StudioArenaObjectiveRoadTiming>();
        public readonly List<StudioArenaRouteFinding> Findings = new List<StudioArenaRouteFinding>();
    }

    public sealed class StudioArenaHoldContestationWindow
    {
        public int ModeIndex;
        public string SpotName = string.Empty;
        public int HoldSeconds;
        public int RedTankS;
        public int BlueTankS;
        public string FirstArrivalTeam = "tie";
        public int ArrivalAdvantageS;
        public int EarliestCaptureWindowS;
        public int ContestMarginS;
        public bool ContestedBeforeCapture;
    }

    public sealed class StudioArenaMatchFairnessReport
    {
        public int RedSpawnCount;
        public int BlueSpawnCount;
        public int SpawnDelta;
        public int RedEntryAreaCells;
        public int BlueEntryAreaCells;
        public int EntryAreaDeltaPct;
        public int MinSpotSeparationM;
        public int MaxArrivalAdvantageS;
        public int UncontestableModeCount;
        public readonly List<StudioArenaHoldContestationWindow> HoldWindows = new List<StudioArenaHoldContestationWindow>();
        public int MatchFairnessScore = 100;
        public string FairnessGrade = "A";
        public readonly List<StudioArenaRouteFinding> Findings = new List<StudioArenaRouteFinding>();
    }

    public static class TacSimArenaRouteAuditModel
    {
        public const double TrackedTankSpeedMps = 15.0;
        public const double WheeledScoutSpeedMps = 22.0;
        public const double BipedWalkerSpeedMps = 10.0;
        public const int RoadFairnessDeltaM = 250;
        public const double MaxKeySpotRoadGapM = 250.0;

        private struct NodePt
        {
            public string Id;
            public int X;
            public int Y;
        }

        private static bool TryLocateArena(JsonNode doc, out string entryId, out JsonNode def)
        {
            entryId = string.Empty;
            def = null;
            if (doc == null || !doc["entries"].IsObject) return false;
            foreach (var kv in doc["entries"].AsObject())
            {
                if (kv.Value.IsObject && kv.Value.Str("kind", string.Empty) == "arena" && kv.Value["def"].IsObject)
                {
                    entryId = kv.Key;
                    def = kv.Value["def"];
                    return true;
                }
            }
            return false;
        }

        private static double DistM(double x0, double y0, double x1, double y1, int cellCm)
        {
            double dx = x0 - x1;
            double dy = y0 - y1;
            return Math.Sqrt(dx * dx + dy * dy) * cellCm / 100.0;
        }

        private static bool TryNearestNode(List<NodePt> nodes, double x, double y, int cellCm, out NodePt best, out double bestDist)
        {
            best = default;
            bestDist = double.PositiveInfinity;
            bool found = false;
            for (int i = 0; i < nodes.Count; i++)
            {
                double d = DistM(nodes[i].X, nodes[i].Y, x, y, cellCm);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = nodes[i];
                    found = true;
                }
            }
            return found;
        }

        private static bool RunDijkstra(
            Dictionary<string, List<(string to, double w)>> adj,
            string startId,
            string goalId,
            out double distOut,
            List<string> pathOut)
        {
            distOut = 0.0;
            pathOut.Clear();
            if (string.IsNullOrEmpty(startId) || string.IsNullOrEmpty(goalId) || !adj.ContainsKey(startId) || !adj.ContainsKey(goalId))
                return false;
            if (startId == goalId)
            {
                pathOut.Add(startId);
                return true;
            }

            var dist = new Dictionary<string, double>(StringComparer.Ordinal);
            var prev = new Dictionary<string, string>(StringComparer.Ordinal);
            var unvisited = new HashSet<string>(adj.Keys, StringComparer.Ordinal);
            dist[startId] = 0.0;

            while (unvisited.Count > 0)
            {
                string cur = null;
                double bestD = double.PositiveInfinity;
                foreach (var id in unvisited)
                {
                    double d = dist.TryGetValue(id, out double v) ? v : double.PositiveInfinity;
                    if (d < bestD)
                    {
                        bestD = d;
                        cur = id;
                    }
                }
                if (cur == null || double.IsInfinity(bestD)) break;
                if (cur == goalId) break;
                unvisited.Remove(cur);

                var edges = adj[cur];
                for (int i = 0; i < edges.Count; i++)
                {
                    var e = edges[i];
                    if (!unvisited.Contains(e.to)) continue;
                    double alt = bestD + e.w;
                    double curTo = dist.TryGetValue(e.to, out double existing) ? existing : double.PositiveInfinity;
                    if (alt < curTo)
                    {
                        dist[e.to] = alt;
                        prev[e.to] = cur;
                    }
                }
            }

            if (!dist.TryGetValue(goalId, out double finalD) || double.IsInfinity(finalD))
                return false;

            distOut = finalD;
            string cursor = goalId;
            while (!string.IsNullOrEmpty(cursor))
            {
                pathOut.Add(cursor);
                if (!prev.TryGetValue(cursor, out cursor)) break;
            }
            pathOut.Reverse();
            return true;
        }

        private static List<List<string>> FindComponents(
            List<NodePt> nodes,
            Dictionary<string, List<(string to, double w)>> adj)
        {
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var comps = new List<List<string>>();
            for (int i = 0; i < nodes.Count; i++)
            {
                string id = nodes[i].Id;
                if (!visited.Add(id)) continue;
                var comp = new List<string>();
                var queue = new Queue<string>();
                queue.Enqueue(id);
                while (queue.Count > 0)
                {
                    string cur = queue.Dequeue();
                    comp.Add(cur);
                    if (!adj.TryGetValue(cur, out var edges)) continue;
                    for (int e = 0; e < edges.Count; e++)
                    {
                        if (visited.Add(edges[e].to)) queue.Enqueue(edges[e].to);
                    }
                }
                comps.Add(comp);
            }
            return comps;
        }

        public static StudioArenaRouteAuditReport Analyze(JsonNode doc)
        {
            if (!TryLocateArena(doc, out _, out var def)) return null;
            var rep = new StudioArenaRouteAuditReport();
            int cols = Math.Max(1, def.Int("cols", 256));
            int rows = Math.Max(1, def.Int("rows", 256));
            int cellCm = Math.Max(1, def.Int("cell_cm", 1000));

            var nodes = new List<NodePt>();
            var nodeById = new Dictionary<string, NodePt>(StringComparer.Ordinal);
            var adj = new Dictionary<string, List<(string to, double w)>>(StringComparer.Ordinal);

            var wp = def["waypoints"];
            var rawNodes = wp.IsObject ? wp["nodes"].AsArray() : null;
            if (rawNodes != null)
            {
                for (int i = 0; i < rawNodes.Count; i++)
                {
                    var n = rawNodes[i];
                    if (!n.IsObject) continue;
                    string id = n.Str("id", string.Empty);
                    if (string.IsNullOrEmpty(id) || nodeById.ContainsKey(id)) continue;
                    var pt = new NodePt { Id = id, X = n.Int("x", 0), Y = n.Int("y", 0) };
                    nodes.Add(pt);
                    nodeById[id] = pt;
                    adj[id] = new List<(string to, double w)>();
                }
            }

            var rawEdges = wp.IsObject ? wp["edges"].AsArray() : null;
            if (rawEdges != null)
            {
                var seenUndirectedEdges = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < rawEdges.Count; i++)
                {
                    var e = rawEdges[i].AsArray();
                    if (e == null || e.Count < 2) continue;
                    string a = e[0].AsString(string.Empty);
                    string b = e[1].AsString(string.Empty);
                    if (string.Equals(a, b, StringComparison.Ordinal))
                    {
                        rep.DanglingEdgeCount++;
                        AddFinding(rep, "error", "SELF_LOOP_WAYPOINT_EDGE", $"Waypoint \"{a}\" has a self-loop edge.");
                        continue;
                    }
                    if (!nodeById.TryGetValue(a, out var na) || !nodeById.TryGetValue(b, out var nb))
                    {
                        rep.DanglingEdgeCount++;
                        AddFinding(rep, "error", "DANGLING_WAYPOINT_EDGE", $"Waypoint edge \"{a} -> {b}\" references a missing node.");
                        continue;
                    }
                    string edgeKey = string.CompareOrdinal(a, b) < 0 ? (a + "::" + b) : (b + "::" + a);
                    if (!seenUndirectedEdges.Add(edgeKey))
                    {
                        AddFinding(rep, "warning", "DUPLICATE_WAYPOINT_EDGE", $"Waypoint edge \"{a} <-> {b}\" is declared more than once.");
                        continue;
                    }
                    double w = DistM(na.X, na.Y, nb.X, nb.Y, cellCm);
                    adj[a].Add((b, w));
                    adj[b].Add((a, w));
                }
            }

            var comps = FindComponents(nodes, adj);
            rep.ComponentCount = comps.Count;
            if (comps.Count > 1)
                AddFinding(rep, "error", "DISCONNECTED_WAYPOINT_COMPONENT", $"Waypoint road graph is split into {comps.Count} disconnected components.");

            var zonesList = new List<(string team, int x0, int y0, int x1, int y1)>();
            var zoneByTeam = new Dictionary<string, (int x0, int y0, int x1, int y1)>(StringComparer.Ordinal);
            var rawZones = def["entry_zones"].AsArray();
            if (rawZones != null)
            {
                for (int i = 0; i < rawZones.Count; i++)
                {
                    var z = rawZones[i];
                    if (!z.IsObject) continue;
                    string team = z.Str("team", string.Empty);
                    var zTuple = (z.Int("x0", 0), z.Int("y0", 0), z.Int("x1", 0), z.Int("y1", 0));
                    zoneByTeam[team] = zTuple;
                    zonesList.Add((team, zTuple.Item1, zTuple.Item2, zTuple.Item3, zTuple.Item4));
                }
            }

            var rawTanks = def["tanks"].AsArray();
            var occupiedCells = new Dictionary<string, string>(StringComparer.Ordinal);
            if (rawTanks != null)
            {
                for (int i = 0; i < rawTanks.Count; i++)
                {
                    var t = rawTanks[i];
                    if (!t.IsObject) continue;
                    string id = t.Str("id", string.Empty);
                    string team = t.Str("team", string.Empty);
                    int tx = t.Int("x", 0);
                    int ty = t.Int("y", 0);
                    int hdg = t.Int("heading_mdeg", 0);

                    string cellKey = tx + "," + ty;
                    if (occupiedCells.TryGetValue(cellKey, out string priorId))
                    {
                        rep.DuplicateSpawnCellCount++;
                        AddFinding(rep, "error", "DUPLICATE_TANK_CELL",
                            $"Spawn \"{id}\" shares cell ({tx},{ty}) with \"{priorId}\".");
                    }
                    else
                    {
                        occupiedCells[cellKey] = id;
                    }

                    if (hdg < 0 || hdg >= 360000)
                    {
                        AddFinding(rep, "error", "INVALID_TANK_HEADING",
                            $"Spawn \"{id}\" heading_mdeg ({hdg}) is outside 0..359999.");
                    }

                    if (!zoneByTeam.TryGetValue(team, out var z)) continue;
                    int minX = Math.Min(z.x0, z.x1);
                    int maxX = Math.Max(z.x0, z.x1);
                    int minY = Math.Min(z.y0, z.y1);
                    int maxY = Math.Max(z.y0, z.y1);
                    if (tx < minX || tx > maxX || ty < minY || ty > maxY)
                    {
                        rep.OutOfZoneSpawnCount++;
                        AddFinding(rep, "warning", "SPAWN_OUTSIDE_ENTRY_ZONE",
                            $"Spawn \"{id}\" ({tx},{ty}) is outside {team} entry zone.");
                    }
                }
            }

            var spots = new List<(string name, int x, int y)>();
            var spotByName = new Dictionary<string, (string name, int x, int y)>(StringComparer.Ordinal);
            var rawSpots = def["key_spots"].AsArray();
            if (rawSpots != null)
            {
                for (int i = 0; i < rawSpots.Count; i++)
                {
                    var s = rawSpots[i];
                    if (!s.IsObject) continue;
                    var sp = (s.Str("name", "Spot"), s.Int("x", 0), s.Int("y", 0));
                    spots.Add(sp);
                    spotByName[sp.Item1] = sp;
                    if (TryNearestNode(nodes, sp.Item2, sp.Item3, cellCm, out var nearN, out double gapM) && gapM > MaxKeySpotRoadGapM)
                    {
                        rep.OffRoadKeySpotCount++;
                        AddFinding(rep, "warning", "OFF_ROAD_KEY_SPOT",
                            $"Key spot \"{sp.Item1}\" is {Math.Round(gapM, MidpointRounding.AwayFromZero)}m from nearest waypoint \"{nearN.Id}\".");
                    }
                }
            }

            string ResolveMuster(string team)
            {
                string exact = team == "red" ? "muster_red" : "muster_blue";
                if (nodeById.ContainsKey(exact)) return exact;
                if (zoneByTeam.TryGetValue(team, out var z) &&
                    TryNearestNode(nodes, (z.x0 + z.x1) / 2.0, (z.y0 + z.y1) / 2.0, cellCm, out var hit, out _))
                    return hit.Id;
                return nodes.Count > 0 ? nodes[0].Id : string.Empty;
            }

            rep.RedMusterNodeId = ResolveMuster("red");
            rep.BlueMusterNodeId = ResolveMuster("blue");

            var objectiveSpots = new List<(string name, int x, int y)>();
            var rawModes = def["modes"].AsArray();
            if (rawModes != null)
            {
                for (int i = 0; i < rawModes.Count; i++)
                {
                    var m = rawModes[i];
                    if (!m.IsObject) continue;
                    string modeWord = m.Str("mode", "hold");
                    string spName = m.Str("spot", string.Empty);
                    int radiusCells = m.Int("radius_cells", 0);
                    int holdMs = m.Int("hold_ms", 0);

                    if (radiusCells < 1 || radiusCells > TacSimArenaStudioModel.MaxHoldRadiusCells ||
                        holdMs < TacSimArenaStudioModel.MinHoldMs || holdMs > TacSimArenaStudioModel.MaxHoldMs ||
                        holdMs % 1000 != 0)
                    {
                        rep.InvalidModeCount++;
                        AddFinding(rep, "error", "HOLD_MODE_INVALID_BOUNDS",
                            $"Mode \"{modeWord}\" on \"{spName}\" violates canonical radius or hold_ms bounds.");
                    }

                    if (spotByName.TryGetValue(spName, out var found))
                    {
                        string hitTeam = TacSimArenaStudioModel.HoldSquareOverlapsEntryZone(found.x, found.y, radiusCells, cols, rows, zonesList);
                        if (!string.IsNullOrEmpty(hitTeam))
                        {
                            rep.InvalidModeCount++;
                            AddFinding(rep, "error", "HOLD_OVERLAPS_ENTRY_ZONE",
                                $"Hold square for \"{spName}\" (r={radiusCells}) overlaps {hitTeam} entry zone.");
                        }
                        objectiveSpots.Add(found);
                    }
                }
            }
            if ((rawModes == null || rawModes.Count == 0) && spots.Count > 0)
                objectiveSpots.Add(spots[0]);

            for (int i = 0; i < objectiveSpots.Count; i++)
            {
                var sp = objectiveSpots[i];
                if (!TryNearestNode(nodes, sp.x, sp.y, cellCm, out var nearN, out double gapM)) continue;
                var row = new StudioArenaObjectiveRoadTiming
                {
                    SpotName = sp.name,
                    TargetNodeId = nearN.Id,
                    SpotRoadGapM = (int)Math.Round(gapM, MidpointRounding.AwayFromZero),
                };
                row.RedReachable = RunDijkstra(adj, rep.RedMusterNodeId, nearN.Id, out double redD, row.RedPathNodeIds);
                row.BlueReachable = RunDijkstra(adj, rep.BlueMusterNodeId, nearN.Id, out double blueD, row.BluePathNodeIds);
                if (row.RedReachable)
                {
                    row.RedRoadM = (int)Math.Round(redD + gapM, MidpointRounding.AwayFromZero);
                    row.RedTankS = (int)Math.Round(row.RedRoadM / TrackedTankSpeedMps, MidpointRounding.AwayFromZero);
                    row.RedScoutS = (int)Math.Round(row.RedRoadM / WheeledScoutSpeedMps, MidpointRounding.AwayFromZero);
                    row.RedWalkerS = (int)Math.Round(row.RedRoadM / BipedWalkerSpeedMps, MidpointRounding.AwayFromZero);
                }
                if (row.BlueReachable)
                {
                    row.BlueRoadM = (int)Math.Round(blueD + gapM, MidpointRounding.AwayFromZero);
                    row.BlueTankS = (int)Math.Round(row.BlueRoadM / TrackedTankSpeedMps, MidpointRounding.AwayFromZero);
                    row.BlueScoutS = (int)Math.Round(row.BlueRoadM / WheeledScoutSpeedMps, MidpointRounding.AwayFromZero);
                    row.BlueWalkerS = (int)Math.Round(row.BlueRoadM / BipedWalkerSpeedMps, MidpointRounding.AwayFromZero);
                }
                if (row.RedReachable && row.BlueReachable)
                {
                    row.RoadDeltaM = Math.Abs(row.RedRoadM - row.BlueRoadM);
                    row.Balanced = row.RoadDeltaM <= RoadFairnessDeltaM;
                    if (!row.Balanced)
                        AddFinding(rep, "warning", "ROAD_ARRIVAL_IMBALANCE",
                            $"Road distance to \"{sp.name}\" is unbalanced: Red {row.RedRoadM}m vs Blue {row.BlueRoadM}m (delta {row.RoadDeltaM}m).");
                }
                rep.Objectives.Add(row);
            }

            rep.RouteHealthScore = Math.Max(0, 100 - rep.ErrorCount * 20 - rep.WarningCount * 8);
            return rep;
        }

        public static JsonNode HealGraphAndSpawns(JsonNode doc, out int fixedCount)
        {
            fixedCount = 0;
            if (!TryLocateArena(doc, out string entryId, out _)) return doc;
            var cloned = doc.Clone();
            var def = cloned["entries"][entryId]["def"];
            var defObj = def.AsObject();
            if (defObj == null) return doc;

            int cols = Math.Max(1, def.Int("cols", 256));
            int rows = Math.Max(1, def.Int("rows", 256));
            int cellCm = Math.Max(1, def.Int("cell_cm", 1000));
            int changes = 0;

            var nodes = new List<NodePt>();
            var nodeById = new Dictionary<string, NodePt>(StringComparer.Ordinal);
            var adj = new Dictionary<string, List<(string to, double w)>>(StringComparer.Ordinal);

            var wp = def["waypoints"];
            var rawNodes = wp.IsObject ? wp["nodes"].AsArray() : null;
            if (rawNodes != null)
            {
                for (int i = 0; i < rawNodes.Count; i++)
                {
                    var n = rawNodes[i];
                    if (!n.IsObject) continue;
                    string id = n.Str("id", string.Empty);
                    if (string.IsNullOrEmpty(id) || nodeById.ContainsKey(id)) continue;
                    var pt = new NodePt { Id = id, X = n.Int("x", 0), Y = n.Int("y", 0) };
                    nodes.Add(pt);
                    nodeById[id] = pt;
                    adj[id] = new List<(string to, double w)>();
                }
            }

            var validEdges = new List<(string a, string b)>();
            var seenEdges = new HashSet<string>(StringComparer.Ordinal);
            var rawEdges = wp.IsObject ? wp["edges"].AsArray() : null;
            if (rawEdges != null)
            {
                for (int i = 0; i < rawEdges.Count; i++)
                {
                    var e = rawEdges[i].AsArray();
                    if (e == null || e.Count < 2) { changes++; continue; }
                    string a = e[0].AsString(string.Empty);
                    string b = e[1].AsString(string.Empty);
                    if (!nodeById.TryGetValue(a, out var na) || !nodeById.TryGetValue(b, out var nb) || a == b)
                    {
                        changes++;
                        continue;
                    }
                    string key = string.CompareOrdinal(a, b) < 0 ? (a + "::" + b) : (b + "::" + a);
                    if (!seenEdges.Add(key)) { changes++; continue; }
                    validEdges.Add((a, b));
                    double w = DistM(na.X, na.Y, nb.X, nb.Y, cellCm);
                    adj[a].Add((b, w));
                    adj[b].Add((a, w));
                }
            }

            var comps = FindComponents(nodes, adj);
            while (comps.Count > 1)
            {
                var mainComp = comps[0];
                string bestA = null;
                string bestB = null;
                double bestD = double.PositiveInfinity;
                for (int c = 1; c < comps.Count; c++)
                {
                    var other = comps[c];
                    for (int i = 0; i < mainComp.Count; i++)
                    {
                        var na = nodeById[mainComp[i]];
                        for (int j = 0; j < other.Count; j++)
                        {
                            var nb = nodeById[other[j]];
                            double d = DistM(na.X, na.Y, nb.X, nb.Y, cellCm);
                            if (d < bestD)
                            {
                                bestD = d;
                                bestA = na.Id;
                                bestB = nb.Id;
                            }
                        }
                    }
                }
                if (bestA == null || bestB == null) break;
                validEdges.Add((bestA, bestB));
                adj[bestA].Add((bestB, bestD));
                adj[bestB].Add((bestA, bestD));
                changes++;
                comps = FindComponents(nodes, adj);
            }

            if (changes > 0 && wp.IsObject)
            {
                var nextEdges = JsonNode.NewArray();
                for (int i = 0; i < validEdges.Count; i++)
                {
                    var pair = JsonNode.NewArray();
                    pair.AsArray().Add(JsonNode.FromString(validEdges[i].a));
                    pair.AsArray().Add(JsonNode.FromString(validEdges[i].b));
                    nextEdges.AsArray().Add(pair);
                }
                wp.AsObject()["edges"] = nextEdges;
            }

            var zonesList = new List<(string team, int x0, int y0, int x1, int y1)>();
            var zoneByTeam = new Dictionary<string, (int x0, int y0, int x1, int y1)>(StringComparer.Ordinal);
            var rawZones = def["entry_zones"].AsArray();
            if (rawZones != null)
            {
                for (int i = 0; i < rawZones.Count; i++)
                {
                    var z = rawZones[i];
                    if (!z.IsObject) continue;
                    string team = z.Str("team", string.Empty);
                    var zTuple = (z.Int("x0", 0), z.Int("y0", 0), z.Int("x1", 0), z.Int("y1", 0));
                    zoneByTeam[team] = zTuple;
                    zonesList.Add((team, zTuple.Item1, zTuple.Item2, zTuple.Item3, zTuple.Item4));
                }
            }

            var spotByName = new Dictionary<string, (int x, int y)>(StringComparer.Ordinal);
            var rawSpots = def["key_spots"].AsArray();
            if (rawSpots != null)
            {
                for (int i = 0; i < rawSpots.Count; i++)
                {
                    var s = rawSpots[i];
                    if (!s.IsObject) continue;
                    string sName = s.Str("name", string.Empty);
                    if (!string.IsNullOrEmpty(sName))
                        spotByName[sName] = (s.Int("x", 0), s.Int("y", 0));
                }
            }

            var rawTanks = def["tanks"].AsArray();
            if (rawTanks != null)
            {
                var occupied = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < rawTanks.Count; i++)
                {
                    var t = rawTanks[i];
                    if (!t.IsObject) continue;
                    string team = t.Str("team", string.Empty);
                    int minX = 0, maxX = cols - 1, minY = 0, maxY = rows - 1;
                    if (zoneByTeam.TryGetValue(team, out var z))
                    {
                        minX = Math.Max(0, Math.Min(z.x0, z.x1));
                        maxX = Math.Min(cols - 1, Math.Max(z.x0, z.x1));
                        minY = Math.Max(0, Math.Min(z.y0, z.y1));
                        maxY = Math.Min(rows - 1, Math.Max(z.y0, z.y1));
                    }
                    int tx = t.Int("x", 0);
                    int ty = t.Int("y", 0);
                    var cell = TacSimArenaStudioModel.PickFreeCellInBounds(tx, ty, minX, maxX, minY, maxY, occupied);
                    occupied.Add(cell.x + "," + cell.y);
                    if (cell.x != tx || cell.y != ty)
                    {
                        t.AsObject()["x"] = JsonNode.FromLong(cell.x);
                        t.AsObject()["y"] = JsonNode.FromLong(cell.y);
                        changes++;
                    }
                    int hdg = t.Int("heading_mdeg", 0);
                    if (hdg < 0 || hdg >= 360000)
                    {
                        t.AsObject()["heading_mdeg"] = JsonNode.FromLong(((hdg % 360000) + 360000) % 360000);
                        changes++;
                    }
                }
            }

            var rawModes = def["modes"].AsArray();
            if (rawModes != null)
            {
                for (int i = 0; i < rawModes.Count; i++)
                {
                    var m = rawModes[i];
                    if (!m.IsObject) continue;
                    int r = m.Int("radius_cells", 0);
                    int nextR = Math.Max(1, Math.Min(TacSimArenaStudioModel.MaxHoldRadiusCells, r));
                    string spotName = m.Str("spot", string.Empty);
                    if (spotByName.TryGetValue(spotName, out var sp) &&
                        !string.IsNullOrEmpty(TacSimArenaStudioModel.HoldSquareOverlapsEntryZone(sp.x, sp.y, nextR, cols, rows, zonesList)))
                    {
                        int candidate = nextR - 1;
                        while (candidate >= 1 &&
                               !string.IsNullOrEmpty(TacSimArenaStudioModel.HoldSquareOverlapsEntryZone(sp.x, sp.y, candidate, cols, rows, zonesList)))
                        {
                            candidate--;
                        }
                        if (candidate >= 1)
                            nextR = candidate;
                    }
                    if (nextR != r)
                    {
                        m.AsObject()["radius_cells"] = JsonNode.FromLong(nextR);
                        changes++;
                    }
                    int h = m.Int("hold_ms", 0);
                    int snappedH = Math.Max(
                        TacSimArenaStudioModel.MinHoldMs,
                        Math.Min(TacSimArenaStudioModel.MaxHoldMs, (int)(Math.Round(h / 1000.0, MidpointRounding.AwayFromZero) * 1000.0)));
                    if (snappedH != h)
                    {
                        m.AsObject()["hold_ms"] = JsonNode.FromLong(snappedH);
                        changes++;
                    }
                }
            }

            fixedCount = changes;
            return changes > 0 ? cloned : doc;
        }

        public static StudioArenaMatchFairnessReport AnalyzeMatchFairness(JsonNode doc)
        {
            if (!TryLocateArena(doc, out _, out var def)) return null;
            var routeAudit = Analyze(doc);
            if (routeAudit == null) return null;

            int cellCm = Math.Max(1, def.Int("cell_cm", 1000));
            var rep = new StudioArenaMatchFairnessReport();

            var rawTanks = def["tanks"].AsArray();
            if (rawTanks != null)
            {
                for (int i = 0; i < rawTanks.Count; i++)
                {
                    if (!rawTanks[i].IsObject) continue;
                    string team = rawTanks[i].Str("team", string.Empty);
                    if (team == "red") rep.RedSpawnCount++;
                    else if (team == "blue") rep.BlueSpawnCount++;
                }
            }
            rep.SpawnDelta = Math.Abs(rep.RedSpawnCount - rep.BlueSpawnCount);

            var rawZones = def["entry_zones"].AsArray();
            if (rawZones != null)
            {
                for (int i = 0; i < rawZones.Count; i++)
                {
                    var z = rawZones[i];
                    if (!z.IsObject) continue;
                    int area = (Math.Abs(z.Int("x1", 0) - z.Int("x0", 0)) + 1) * (Math.Abs(z.Int("y1", 0) - z.Int("y0", 0)) + 1);
                    string team = z.Str("team", string.Empty);
                    if (team == "red") rep.RedEntryAreaCells += area;
                    else if (team == "blue") rep.BlueEntryAreaCells += area;
                }
            }
            int maxArea = Math.Max(rep.RedEntryAreaCells, rep.BlueEntryAreaCells);
            rep.EntryAreaDeltaPct = maxArea > 0
                ? (int)Math.Round((Math.Abs(rep.RedEntryAreaCells - rep.BlueEntryAreaCells) / (double)maxArea) * 100.0, MidpointRounding.AwayFromZero)
                : 0;

            var spots = new List<(string name, int x, int y)>();
            var rawSpots = def["key_spots"].AsArray();
            if (rawSpots != null)
            {
                for (int i = 0; i < rawSpots.Count; i++)
                {
                    var s = rawSpots[i];
                    if (!s.IsObject) continue;
                    spots.Add((s.Str("name", string.Empty), s.Int("x", 0), s.Int("y", 0)));
                }
            }
            if (spots.Count >= 2)
            {
                double minD = double.PositiveInfinity;
                for (int i = 0; i < spots.Count; i++)
                {
                    for (int j = i + 1; j < spots.Count; j++)
                    {
                        double d = DistM(spots[i].x, spots[i].y, spots[j].x, spots[j].y, cellCm);
                        if (d < minD) minD = d;
                    }
                }
                if (!double.IsPositiveInfinity(minD))
                    rep.MinSpotSeparationM = (int)Math.Round(minD, MidpointRounding.AwayFromZero);
            }

            var timingBySpot = new Dictionary<string, StudioArenaObjectiveRoadTiming>(StringComparer.Ordinal);
            for (int i = 0; i < routeAudit.Objectives.Count; i++)
                timingBySpot[routeAudit.Objectives[i].SpotName] = routeAudit.Objectives[i];

            var rawModes = def["modes"].AsArray();
            if (rawModes != null)
            {
                for (int i = 0; i < rawModes.Count; i++)
                {
                    var m = rawModes[i];
                    if (!m.IsObject) continue;
                    string spotName = m.Str("spot", string.Empty);
                    int holdSec = (int)Math.Round(m.Int("hold_ms", 0) / 1000.0, MidpointRounding.AwayFromZero);
                    timingBySpot.TryGetValue(spotName, out var timing);
                    int redS = timing != null ? timing.RedTankS : 0;
                    int blueS = timing != null ? timing.BlueTankS : 0;
                    int advS = Math.Abs(redS - blueS);
                    string firstTeam = advS <= 3 ? "tie" : (redS < blueS ? "red" : "blue");
                    int earliestCap = Math.Min(redS, blueS) + holdSec;
                    int marginS = earliestCap - Math.Max(redS, blueS);
                    bool contested = marginS > 0;
                    if (advS > rep.MaxArrivalAdvantageS) rep.MaxArrivalAdvantageS = advS;
                    if (!contested) rep.UncontestableModeCount++;

                    rep.HoldWindows.Add(new StudioArenaHoldContestationWindow
                    {
                        ModeIndex = i,
                        SpotName = spotName,
                        HoldSeconds = holdSec,
                        RedTankS = redS,
                        BlueTankS = blueS,
                        FirstArrivalTeam = firstTeam,
                        ArrivalAdvantageS = advS,
                        EarliestCaptureWindowS = earliestCap,
                        ContestMarginS = marginS,
                        ContestedBeforeCapture = contested,
                    });
                }
            }

            int score = 100;
            if (rep.SpawnDelta > 0)
            {
                score -= 25;
                rep.Findings.Add(new StudioArenaRouteFinding
                {
                    Severity = "error",
                    Code = "UNEQUAL_TEAM_SPAWNS",
                    Message = $"Unequal team force count: Red {rep.RedSpawnCount} vs Blue {rep.BlueSpawnCount}.",
                });
            }
            if (rep.UncontestableModeCount > 0)
            {
                score -= Math.Min(40, rep.UncontestableModeCount * 20);
                for (int i = 0; i < rep.HoldWindows.Count; i++)
                {
                    var hw = rep.HoldWindows[i];
                    if (!hw.ContestedBeforeCapture)
                    {
                        rep.Findings.Add(new StudioArenaRouteFinding
                        {
                            Severity = "error",
                            Code = "UNCONTESTABLE_HOLD_MODE",
                            Message = $"Hold on \"{hw.SpotName}\" ({hw.HoldSeconds}s) completes before the slower team can arrive ({hw.ArrivalAdvantageS}s skew).",
                        });
                    }
                }
            }
            if (rep.MaxArrivalAdvantageS > 15)
            {
                score -= 15;
                rep.Findings.Add(new StudioArenaRouteFinding
                {
                    Severity = "warning",
                    Code = "SEVERE_ARRIVAL_SKEW",
                    Message = $"Team tank arrival skew reaches {rep.MaxArrivalAdvantageS}s (recommend <= 15s).",
                });
            }
            if (rep.RedEntryAreaCells > 0 && rep.BlueEntryAreaCells > 0 && rep.EntryAreaDeltaPct > 25)
            {
                score -= 10;
                rep.Findings.Add(new StudioArenaRouteFinding
                {
                    Severity = "warning",
                    Code = "ASYMMETRIC_ENTRY_ZONES",
                    Message = $"Entry zone footprint differs by {rep.EntryAreaDeltaPct}% (Red {rep.RedEntryAreaCells} vs Blue {rep.BlueEntryAreaCells} cells).",
                });
            }
            if (spots.Count >= 2 && rep.MinSpotSeparationM < 250)
            {
                score -= 10;
                rep.Findings.Add(new StudioArenaRouteFinding
                {
                    Severity = "warning",
                    Code = "CLUSTERED_KEY_SPOTS",
                    Message = $"Closest key spots are only {rep.MinSpotSeparationM}m apart (recommend >= 250m).",
                });
            }
            if (rep.HoldWindows.Count == 0)
            {
                score -= 10;
                rep.Findings.Add(new StudioArenaRouteFinding
                {
                    Severity = "warning",
                    Code = "NO_HOLD_OBJECTIVES",
                    Message = "Arena defines zero Hold capture objectives.",
                });
            }

            rep.MatchFairnessScore = Math.Max(0, score);
            rep.FairnessGrade = rep.MatchFairnessScore >= 90 ? "A"
                : rep.MatchFairnessScore >= 75 ? "B"
                : rep.MatchFairnessScore >= 60 ? "C" : "D";
            return rep;
        }

        public static JsonNode AutoBalanceFairness(JsonNode doc, out int fixesCount)
        {
            fixesCount = 0;
            if (!TryLocateArena(doc, out string entryId, out var origDef)) return doc;
            var fairness = AnalyzeMatchFairness(doc);
            if (fairness == null) return doc;

            int cols = Math.Max(1, origDef.Int("cols", 256));
            JsonNode work = doc.Clone();
            int changes = 0;

            if (fairness.RedEntryAreaCells > 0 && fairness.EntryAreaDeltaPct > 25)
            {
                var rawZones = work["entries"][entryId]["def"]["entry_zones"].AsArray();
                JsonNode redZ = null, blueZ = null;
                if (rawZones != null)
                {
                    for (int i = 0; i < rawZones.Count; i++)
                    {
                        if (!rawZones[i].IsObject) continue;
                        string tm = rawZones[i].Str("team", string.Empty);
                        if (tm == "red" && redZ == null) redZ = rawZones[i];
                        else if (tm == "blue" && blueZ == null) blueZ = rawZones[i];
                    }
                }
                if (redZ != null && blueZ != null)
                {
                    int rx0 = redZ.Int("x0", 0);
                    int rx1 = redZ.Int("x1", 0);
                    int ry0 = redZ.Int("y0", 0);
                    int ry1 = redZ.Int("y1", 0);
                    blueZ.AsObject()["x0"] = JsonNode.FromLong(Math.Max(0, cols - 1 - Math.Max(rx0, rx1)));
                    blueZ.AsObject()["x1"] = JsonNode.FromLong(Math.Min(cols - 1, cols - 1 - Math.Min(rx0, rx1)));
                    blueZ.AsObject()["y0"] = JsonNode.FromLong(ry0);
                    blueZ.AsObject()["y1"] = JsonNode.FromLong(ry1);
                    changes++;
                }
            }

            if (fairness.SpawnDelta > 0 && fairness.RedSpawnCount > 0)
            {
                work = TacSimArenaStudioModel.MirrorRedToBlueSpawns(work);
                changes++;
            }

            var def = work["entries"][entryId]["def"];
            var rawModes = def["modes"].AsArray();
            if (rawModes != null)
            {
                for (int i = 0; i < fairness.HoldWindows.Count; i++)
                {
                    var hw = fairness.HoldWindows[i];
                    if (!hw.ContestedBeforeCapture && hw.ModeIndex < rawModes.Count && rawModes[hw.ModeIndex].IsObject)
                    {
                        int targetSec = (int)(Math.Ceiling((hw.ArrivalAdvantageS + 15) / 5.0) * 5);
                        int nextMs = Math.Max(TacSimArenaStudioModel.MinHoldMs, Math.Min(TacSimArenaStudioModel.MaxHoldMs, targetSec * 1000));
                        rawModes[hw.ModeIndex].AsObject()["hold_ms"] = JsonNode.FromLong(nextMs);
                        changes++;
                    }
                }
            }
            if ((rawModes == null || rawModes.Count == 0) && def["key_spots"].IsArray && def["key_spots"].AsArray().Count > 0)
            {
                string firstSpot = def["key_spots"].AsArray()[0].Str("name", string.Empty);
                var modesArr = JsonNode.NewArray();
                var mObj = JsonNode.NewObject();
                mObj["mode"] = JsonNode.FromString("hold");
                mObj["spot"] = JsonNode.FromString(firstSpot);
                mObj["radius_cells"] = JsonNode.FromLong(6);
                mObj["hold_ms"] = JsonNode.FromLong(60000);
                modesArr.Add(mObj);
                def.AsObject()["modes"] = modesArr;
                changes++;
            }

            fixesCount = changes;
            return changes > 0 ? work : doc;
        }

        private static void AddFinding(StudioArenaRouteAuditReport rep, string sev, string code, string msg)
        {
            rep.Findings.Add(new StudioArenaRouteFinding { Severity = sev, Code = code, Message = msg });
            if (sev == "error") rep.ErrorCount++; else rep.WarningCount++;
        }

        // =========================================================================
        // Unified Arena Geometry, Route & Match Fairness Readiness Scorecard
        // & 1-Click 4-Stage Full Arena Healer (PR 211 / Engine #93)
        // =========================================================================

        public sealed class StudioArenaReadinessFinding
        {
            public bool IsError;
            public string Code = string.Empty;
            public bool AutoFixable;
            public string Message = string.Empty;
        }

        public sealed class StudioArenaReadinessReport
        {
            public bool IsArenaPack;
            public string ArenaId = string.Empty;
            public int RedSpawnCount;
            public int BlueSpawnCount;
            public int WaypointNodeCount;
            public int WaypointEdgeCount;
            public int ComponentCount;
            public int KeySpotCount;
            public int HoldModeCount;
            public int RouteHealthScore = 100;
            public int MatchFairnessScore = 100;
            public int TotalErrors;
            public int TotalWarnings;
            public int AutoFixableCount;
            public int ManualActionCount;
            public int ReadinessScore;
            public string Grade = "F";
            public bool ReadyForRelease;
            public readonly List<StudioArenaReadinessFinding> Findings = new List<StudioArenaReadinessFinding>();
        }

        public sealed class StudioArenaFullHealResult
        {
            public JsonNode Doc;
            public bool Changed;
            public int SynthesizedAnchors;
            public int ConnectedOffRoadSpots;
            public int HealedGraphAndSpawns;
            public int BalancedFairnessFixes;
            public int TotalActions;
            public StudioArenaReadinessReport BeforeReadiness;
            public StudioArenaReadinessReport AfterReadiness;
        }

        private static string ComputeArenaReadinessGrade(int score)
        {
            if (score >= 90) return "A";
            if (score >= 75) return "B";
            if (score >= 60) return "C";
            if (score >= 40) return "D";
            return "F";
        }

        private static string SlugifySpurId(string name)
        {
            if (string.IsNullOrEmpty(name)) return "spur_spot";
            var sb = new System.Text.StringBuilder();
            bool prevUnderscore = true;
            for (int i = 0; i < name.Length; i++)
            {
                char ch = char.ToLowerInvariant(name[i]);
                if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
                {
                    sb.Append(ch);
                    prevUnderscore = false;
                }
                else if (!prevUnderscore)
                {
                    sb.Append('_');
                    prevUnderscore = true;
                }
            }
            string cleaned = sb.ToString().Trim('_');
            return string.IsNullOrEmpty(cleaned) ? "spur_spot" : "spur_" + cleaned;
        }

        public static StudioArenaReadinessReport AnalyzeArenaReadiness(JsonNode doc)
        {
            var res = new StudioArenaReadinessReport();
            if (!TryLocateArena(doc, out string entryId, out var def))
                return res;

            var routeAudit = Analyze(doc);
            var fairness = AnalyzeMatchFairness(doc);
            res.IsArenaPack = true;
            res.ArenaId = entryId;
            res.RedSpawnCount = fairness != null ? fairness.RedSpawnCount : 0;
            res.BlueSpawnCount = fairness != null ? fairness.BlueSpawnCount : 0;
            res.ComponentCount = routeAudit != null ? routeAudit.ComponentCount : 0;
            res.RouteHealthScore = routeAudit != null ? routeAudit.RouteHealthScore : 100;
            res.MatchFairnessScore = fairness != null ? fairness.MatchFairnessScore : 100;

            var rawNodes = def["waypoints"].IsObject ? def["waypoints"]["nodes"].AsArray() : null;
            var rawEdges = def["waypoints"].IsObject ? def["waypoints"]["edges"].AsArray() : null;
            var rawZones = def["entry_zones"].AsArray();
            var rawSpots = def["key_spots"].AsArray();
            var rawTanks = def["tanks"].AsArray();
            var rawModes = def["modes"].AsArray();

            int wpNodeCount = 0;
            if (rawNodes != null)
            {
                var seenWp = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < rawNodes.Count; i++)
                {
                    if (!rawNodes[i].IsObject) continue;
                    string id = rawNodes[i].Str("id", string.Empty);
                    if (!string.IsNullOrEmpty(id) && seenWp.Add(id)) wpNodeCount++;
                }
            }
            res.WaypointNodeCount = wpNodeCount;
            res.WaypointEdgeCount = rawEdges != null ? rawEdges.Count : 0;
            res.KeySpotCount = rawSpots != null ? rawSpots.Count : 0;
            res.HoldModeCount = rawModes != null ? rawModes.Count : 0;

            int penalty = 0;
            void Push(bool isError, string code, bool autoFixable, string msg, int pts)
            {
                res.Findings.Add(new StudioArenaReadinessFinding
                {
                    IsError = isError,
                    Code = code,
                    AutoFixable = autoFixable,
                    Message = msg,
                });
                penalty += pts;
            }

            bool hasRedZone = false;
            bool hasBlueZone = false;
            if (rawZones != null)
            {
                for (int i = 0; i < rawZones.Count; i++)
                {
                    if (!rawZones[i].IsObject) continue;
                    string tm = rawZones[i].Str("team", string.Empty);
                    if (tm == "red") hasRedZone = true;
                    else if (tm == "blue") hasBlueZone = true;
                }
            }
            if (!hasRedZone) Push(true, "MISSING_RED_ENTRY_ZONE", true, "Arena is missing a red team entry zone.", 20);
            if (!hasBlueZone) Push(true, "MISSING_BLUE_ENTRY_ZONE", true, "Arena is missing a blue team entry zone.", 20);
            if (res.KeySpotCount == 0) Push(true, "NO_KEY_SPOTS", true, "Arena defines zero tactical key spots.", 20);
            if (res.WaypointNodeCount == 0) Push(true, "NO_WAYPOINT_NODES", true, "Arena defines zero waypoint road nodes.", 20);

            int tankCount = rawTanks != null ? rawTanks.Count : 0;
            if (tankCount == 0) Push(true, "NO_ARENA_SPAWNS", true, "Arena defines zero team tank spawns.", 20);
            if (tankCount > TacSimArenaStudioModel.MaxArenaUnits)
                Push(true, "TOO_MANY_ARENA_SPAWNS", true, $"Arena defines {tankCount} spawns, exceeding canonical cap ({TacSimArenaStudioModel.MaxArenaUnits}).", 16);

            var spotNames = new HashSet<string>(StringComparer.Ordinal);
            if (rawSpots != null)
            {
                for (int i = 0; i < rawSpots.Count; i++)
                {
                    if (rawSpots[i].IsObject) spotNames.Add(rawSpots[i].Str("name", string.Empty));
                }
            }
            if (rawModes != null)
            {
                for (int i = 0; i < rawModes.Count; i++)
                {
                    if (!rawModes[i].IsObject) continue;
                    string spName = rawModes[i].Str("spot", string.Empty);
                    if (!spotNames.Contains(spName))
                        Push(true, "MODE_UNKNOWN_SPOT", true, $"Mode \"{rawModes[i].Str("mode", "hold")}\" references unknown key spot \"{spName}\".", 16);
                }
            }

            if (routeAudit != null)
            {
                for (int i = 0; i < routeAudit.Findings.Count; i++)
                {
                    var rf = routeAudit.Findings[i];
                    bool isErr = string.Equals(rf.Severity, "error", StringComparison.Ordinal);
                    bool autoFix = !string.Equals(rf.Code, "ROAD_ARRIVAL_IMBALANCE", StringComparison.Ordinal);
                    Push(isErr, rf.Code, autoFix, rf.Message, isErr ? 16 : 6);
                }
            }
            if (fairness != null)
            {
                for (int i = 0; i < fairness.Findings.Count; i++)
                {
                    var ff = fairness.Findings[i];
                    bool isErr = string.Equals(ff.Severity, "error", StringComparison.Ordinal);
                    bool autoFix = ff.Code == "UNEQUAL_TEAM_SPAWNS"
                        || ff.Code == "UNCONTESTABLE_HOLD_MODE"
                        || ff.Code == "ASYMMETRIC_ENTRY_ZONES"
                        || ff.Code == "NO_HOLD_OBJECTIVES";
                    Push(isErr, ff.Code, autoFix, ff.Message, isErr ? 16 : 6);
                }
            }

            int errs = 0;
            int autoCount = 0;
            for (int i = 0; i < res.Findings.Count; i++)
            {
                if (res.Findings[i].IsError) errs++;
                if (res.Findings[i].AutoFixable) autoCount++;
            }
            res.TotalErrors = errs;
            res.TotalWarnings = res.Findings.Count - errs;
            res.AutoFixableCount = autoCount;
            res.ManualActionCount = res.Findings.Count - autoCount;
            res.ReadinessScore = Math.Max(0, Math.Min(100, 100 - penalty));
            res.Grade = ComputeArenaReadinessGrade(res.ReadinessScore);
            res.ReadyForRelease = errs == 0 && res.ReadinessScore >= 85;
            return res;
        }

        public static StudioArenaFullHealResult HealArenaFull(JsonNode doc)
        {
            var before = AnalyzeArenaReadiness(doc);
            if (!before.IsArenaPack || before.AutoFixableCount == 0)
            {
                return new StudioArenaFullHealResult
                {
                    Doc = doc != null ? doc.Clone() : JsonNode.NewObject(),
                    Changed = false,
                    BeforeReadiness = before,
                    AfterReadiness = before,
                };
            }

            var workingDoc = doc.Clone();
            int synthesizedAnchors = 0;
            int connectedOffRoadSpots = 0;
            int healedGraphAndSpawns = 0;
            int balancedFairnessFixes = 0;

            // Stage 1: Structural anchors
            if (TryLocateArena(workingDoc, out _, out var def))
            {
                int cols = Math.Max(1, def.Int("cols", 256));
                int rows = Math.Max(1, def.Int("rows", 256));
                int depth = Math.Min(15, Math.Max(4, cols / 16));

                if (!def["entry_zones"].IsArray) def["entry_zones"] = JsonNode.NewArray();
                var zones = def["entry_zones"].AsArray();
                bool hasRedZ = false, hasBlueZ = false;
                JsonNode redZoneNode = null;
                for (int i = 0; i < zones.Count; i++)
                {
                    if (!zones[i].IsObject) continue;
                    string tm = zones[i].Str("team", string.Empty);
                    if (tm == "red") { hasRedZ = true; if (redZoneNode == null) redZoneNode = zones[i]; }
                    else if (tm == "blue") hasBlueZ = true;
                }
                if (!hasRedZ)
                {
                    var rz = JsonNode.NewObject();
                    rz["team"] = JsonNode.FromString("red");
                    rz["x0"] = JsonNode.FromLong(0);
                    rz["y0"] = JsonNode.FromLong(0);
                    rz["x1"] = JsonNode.FromLong(depth);
                    rz["y1"] = JsonNode.FromLong(rows - 1);
                    zones.Add(rz);
                    redZoneNode = rz;
                    synthesizedAnchors++;
                }
                if (!hasBlueZ)
                {
                    var bz = JsonNode.NewObject();
                    bz["team"] = JsonNode.FromString("blue");
                    bz["x0"] = JsonNode.FromLong(Math.Max(0, cols - 1 - depth));
                    bz["y0"] = JsonNode.FromLong(0);
                    bz["x1"] = JsonNode.FromLong(cols - 1);
                    bz["y1"] = JsonNode.FromLong(rows - 1);
                    zones.Add(bz);
                    synthesizedAnchors++;
                }

                if (!def["key_spots"].IsArray) def["key_spots"] = JsonNode.NewArray();
                var spots = def["key_spots"].AsArray();
                if (spots.Count == 0)
                {
                    var sp = JsonNode.NewObject();
                    sp["name"] = JsonNode.FromString("The Crossroads");
                    sp["x"] = JsonNode.FromLong(cols / 2);
                    sp["y"] = JsonNode.FromLong(rows / 2);
                    spots.Add(sp);
                    synthesizedAnchors++;
                }

                if (!def["waypoints"].IsObject) def["waypoints"] = JsonNode.NewObject();
                var wp = def["waypoints"];
                if (!wp["nodes"].IsArray) wp["nodes"] = JsonNode.NewArray();
                if (!wp["edges"].IsArray) wp["edges"] = JsonNode.NewArray();
                var wpNodes = wp["nodes"].AsArray();
                var wpEdges = wp["edges"].AsArray();
                if (wpNodes.Count == 0)
                {
                    int midX = cols / 2;
                    int midY = rows / 2;
                    int redX = Math.Min(cols - 1, Math.Max(1, depth / 2));
                    int blueX = Math.Max(0, cols - 1 - redX);
                    JsonNode MakeNode(string id, int x, int y)
                    {
                        var n = JsonNode.NewObject();
                        n["id"] = JsonNode.FromString(id);
                        n["x"] = JsonNode.FromLong(x);
                        n["y"] = JsonNode.FromLong(y);
                        return n;
                    }
                    JsonNode MakeEdge(string a, string b)
                    {
                        var e = JsonNode.NewArray();
                        e.Add(JsonNode.FromString(a));
                        e.Add(JsonNode.FromString(b));
                        return e;
                    }
                    wpNodes.Add(MakeNode("muster_red", redX, midY));
                    wpNodes.Add(MakeNode("xroads", midX, midY));
                    wpNodes.Add(MakeNode("muster_blue", blueX, midY));
                    wpEdges.Add(MakeEdge("muster_red", "xroads"));
                    wpEdges.Add(MakeEdge("xroads", "muster_blue"));
                    synthesizedAnchors++;
                }

                var validSpotNames = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < spots.Count; i++)
                    if (spots[i].IsObject) validSpotNames.Add(spots[i].Str("name", string.Empty));
                string firstSpotName = spots.Count > 0 && spots[0].IsObject ? spots[0].Str("name", "The Crossroads") : "The Crossroads";
                var rawModes = def["modes"].AsArray();
                if (rawModes != null)
                {
                    for (int i = 0; i < rawModes.Count; i++)
                    {
                        if (!rawModes[i].IsObject) continue;
                        if (!validSpotNames.Contains(rawModes[i].Str("spot", string.Empty)))
                        {
                            rawModes[i]["spot"] = JsonNode.FromString(firstSpotName);
                            synthesizedAnchors++;
                        }
                    }
                }

                if (!def["tanks"].IsArray) def["tanks"] = JsonNode.NewArray();
                var tanks = def["tanks"].AsArray();
                if (tanks.Count > TacSimArenaStudioModel.MaxArenaUnits)
                {
                    int half = TacSimArenaStudioModel.MaxArenaUnits / 2;
                    var trimmed = JsonNode.NewArray();
                    int rc = 0, bc = 0;
                    for (int i = 0; i < tanks.Count; i++)
                    {
                        if (!tanks[i].IsObject) continue;
                        if (tanks[i].Str("team", string.Empty) == "red" && rc < half)
                        {
                            trimmed.Add(tanks[i].Clone());
                            rc++;
                        }
                    }
                    for (int i = 0; i < tanks.Count; i++)
                    {
                        if (!tanks[i].IsObject) continue;
                        if (tanks[i].Str("team", string.Empty) == "blue" && bc < TacSimArenaStudioModel.MaxArenaUnits - rc)
                        {
                            trimmed.Add(tanks[i].Clone());
                            bc++;
                        }
                    }
                    def["tanks"] = trimmed;
                    synthesizedAnchors++;
                }
                else if (tanks.Count == 0)
                {
                    int rx = redZoneNode != null
                        ? (redZoneNode.Int("x0", 0) + redZoneNode.Int("x1", depth)) / 2
                        : depth / 2;
                    int midY = rows / 2;
                    int bx = Math.Max(0, cols - 1 - rx);
                    JsonNode MakeTank(string id, string name, string team, int x, int y, int hdg)
                    {
                        var t = JsonNode.NewObject();
                        t["id"] = JsonNode.FromString(id);
                        t["name"] = JsonNode.FromString(name);
                        t["team"] = JsonNode.FromString(team);
                        t["x"] = JsonNode.FromLong(x);
                        t["y"] = JsonNode.FromLong(y);
                        t["heading_mdeg"] = JsonNode.FromLong(hdg);
                        t["unit"] = JsonNode.FromString("tacsim.unit.line_tank");
                        return t;
                    }
                    tanks.Add(MakeTank("red_1", "Red Tank 1", "red", rx, midY, 90000));
                    tanks.Add(MakeTank("red_2", "Red Tank 2", "red", rx, Math.Max(0, midY - 2), 90000));
                    tanks.Add(MakeTank("blue_1", "Blue Tank 1", "blue", bx, midY, 270000));
                    tanks.Add(MakeTank("blue_2", "Blue Tank 2", "blue", bx, Math.Max(0, midY - 2), 270000));
                    synthesizedAnchors++;
                }
                else
                {
                    int rc = 0;
                    var blues = new List<JsonNode>();
                    for (int i = 0; i < tanks.Count; i++)
                    {
                        if (!tanks[i].IsObject) continue;
                        string tm = tanks[i].Str("team", string.Empty);
                        if (tm == "red") rc++;
                        else if (tm == "blue") blues.Add(tanks[i]);
                    }
                    if (rc == 0 && blues.Count > 0)
                    {
                        for (int i = 0; i < blues.Count; i++)
                        {
                            var b = blues[i];
                            int bx = b.Int("x", 0);
                            int by = b.Int("y", 0);
                            int bHdg = b.Int("heading_mdeg", 270000);
                            var r = JsonNode.NewObject();
                            r["id"] = JsonNode.FromString($"red_{i + 1}");
                            r["name"] = JsonNode.FromString($"Red Tank {i + 1}");
                            r["team"] = JsonNode.FromString("red");
                            r["x"] = JsonNode.FromLong(Math.Max(0, Math.Min(cols - 1, cols - 1 - bx)));
                            r["y"] = JsonNode.FromLong(by);
                            r["heading_mdeg"] = JsonNode.FromLong((360000 - (bHdg % 360000)) % 360000);
                            r["unit"] = JsonNode.FromString(b.Str("unit", "tacsim.unit.line_tank"));
                            tanks.Add(r);
                        }
                        synthesizedAnchors++;
                    }
                }
            }

            // Stage 2: Connect off-road key spots via spur nodes & edges
            if (TryLocateArena(workingDoc, out _, out var def2))
            {
                int cellCm = Math.Max(1, def2.Int("cell_cm", 1000));
                if (!def2["waypoints"].IsObject) def2["waypoints"] = JsonNode.NewObject();
                var wp = def2["waypoints"];
                if (!wp["nodes"].IsArray) wp["nodes"] = JsonNode.NewArray();
                if (!wp["edges"].IsArray) wp["edges"] = JsonNode.NewArray();
                var rawNodes = wp["nodes"].AsArray();
                var rawEdges = wp["edges"].AsArray();

                var liveNodes = new List<NodePt>();
                var usedIds = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < rawNodes.Count; i++)
                {
                    if (!rawNodes[i].IsObject) continue;
                    string id = rawNodes[i].Str("id", string.Empty);
                    if (!string.IsNullOrEmpty(id) && usedIds.Add(id))
                        liveNodes.Add(new NodePt { Id = id, X = rawNodes[i].Int("x", 0), Y = rawNodes[i].Int("y", 0) });
                }

                var rawSpots = def2["key_spots"].AsArray();
                if (rawSpots != null)
                {
                    for (int i = 0; i < rawSpots.Count; i++)
                    {
                        var sp = rawSpots[i];
                        if (!sp.IsObject) continue;
                        string spName = sp.Str("name", "Spot");
                        int sx = sp.Int("x", 0);
                        int sy = sp.Int("y", 0);
                        if (TryNearestNode(liveNodes, sx, sy, cellCm, out var nearN, out double gapM) && gapM > MaxKeySpotRoadGapM)
                        {
                            string baseId = SlugifySpurId(spName);
                            string spurId = baseId;
                            int suffix = 2;
                            while (usedIds.Contains(spurId))
                            {
                                spurId = $"{baseId}_{suffix}";
                                suffix++;
                            }
                            usedIds.Add(spurId);
                            liveNodes.Add(new NodePt { Id = spurId, X = sx, Y = sy });
                            var nodeObj = JsonNode.NewObject();
                            nodeObj["id"] = JsonNode.FromString(spurId);
                            nodeObj["x"] = JsonNode.FromLong(sx);
                            nodeObj["y"] = JsonNode.FromLong(sy);
                            rawNodes.Add(nodeObj);
                            var edgeArr = JsonNode.NewArray();
                            edgeArr.Add(JsonNode.FromString(nearN.Id));
                            edgeArr.Add(JsonNode.FromString(spurId));
                            rawEdges.Add(edgeArr);
                            connectedOffRoadSpots++;
                        }
                    }
                }
            }

            // Stage 3: Graph, spawn, heading, and hold-mode repairs
            workingDoc = HealGraphAndSpawns(workingDoc, out int graphFixes);
            healedGraphAndSpawns += graphFixes;

            // Stage 4: Match fairness auto-balance + post-balance safety snap
            workingDoc = AutoBalanceFairness(workingDoc, out int fairFixes);
            if (fairFixes > 0)
            {
                balancedFairnessFixes += fairFixes;
                workingDoc = HealGraphAndSpawns(workingDoc, out int postGraphFixes);
                healedGraphAndSpawns += postGraphFixes;
            }

            var after = AnalyzeArenaReadiness(workingDoc);
            int totalActions =
                synthesizedAnchors + connectedOffRoadSpots + healedGraphAndSpawns + balancedFairnessFixes;
            return new StudioArenaFullHealResult
            {
                Doc = workingDoc,
                Changed = totalActions > 0,
                SynthesizedAnchors = synthesizedAnchors,
                ConnectedOffRoadSpots = connectedOffRoadSpots,
                HealedGraphAndSpawns = healedGraphAndSpawns,
                BalancedFairnessFixes = balancedFairnessFixes,
                TotalActions = totalActions,
                BeforeReadiness = before,
                AfterReadiness = after,
            };
        }

        // =========================================================================
        // Multi-Pack Arena Map Suite Diversity, Scale & Competitive Balance Benchmark
        // (PR 263 / Engine #145)
        // =========================================================================

        public sealed class StudioArenaSuitePackInput
        {
            public string PackId = string.Empty;
            public JsonNode Doc;
        }

        public sealed class StudioArenaSuiteFinding
        {
            public string Severity = "error";
            public string Code = string.Empty;
            public string ArenaId = string.Empty;
            public string Message = string.Empty;
        }

        public sealed class StudioArenaSuiteMapEntry
        {
            public string PackId = string.Empty;
            public string EntryId = string.Empty;
            public string Label = string.Empty;
            public string Region = string.Empty;
            public int WidthM;
            public int HeightM;
            public string ScaleTier = "medium";
            public string PacingTier = "none";
            public int PrimaryHoldSeconds;
            public int RedSpawns;
            public int BlueSpawns;
            public int TotalSpawns;
            public int HoldModeCount;
            public int KeySpotCount;
            public readonly List<string> DistinctUnitHulls = new List<string>();
            public int RouteHealthScore;
            public int MatchFairnessScore;
            public int ReadinessScore;
            public string Grade = "F";
            public bool ReadyForRelease;
            public int ErrorCount;
            public int WarningCount;
        }

        public sealed class StudioArenaSuiteBenchmarkReport
        {
            public int TotalMaps;
            public int ReadyMapCount;
            public int BlockedMapCount;
            public int TotalSpawns;
            public int AverageReadinessScore;
            public int AverageFairnessScore;
            public int AverageRouteScore;
            public int CompactCount;
            public int MediumCount;
            public int LargeCount;
            public int NonePacingCount;
            public int RapidPacingCount;
            public int StandardPacingCount;
            public int EndurancePacingCount;
            public readonly List<string> CoveredScaleTiers = new List<string>();
            public readonly List<string> MissingScaleTiers = new List<string>();
            public readonly List<string> CoveredPacingTiers = new List<string>();
            public readonly List<string> MissingPacingTiers = new List<string>();
            public readonly List<string> DistinctUnitHulls = new List<string>();
            public readonly List<string> DistinctRegions = new List<string>();
            public int ErrorCount;
            public int WarningCount;
            public int PlaylistScore;
            public string Grade = "F";
            public readonly List<StudioArenaSuiteMapEntry> Maps = new List<StudioArenaSuiteMapEntry>();
            public readonly List<StudioArenaSuiteFinding> Findings = new List<StudioArenaSuiteFinding>();
            public string Summary = string.Empty;
            public string MarkdownReport = string.Empty;
        }

        private static readonly string[] AllScaleTiers = { "compact", "medium", "large" };
        private static readonly string[] AllPacingTiers = { "rapid", "standard", "endurance" };

        private static int RoundIntAwayArena(double value)
        {
            return value >= 0.0
                ? (int)Math.Floor(value + 0.5)
                : -(int)Math.Floor(-value + 0.5);
        }

        private static string ClassifyArenaScaleTier(int widthM, int heightM)
        {
            int spanM = Math.Max(widthM, heightM);
            if (spanM < 2000) return "compact";
            if (spanM < 4000) return "medium";
            return "large";
        }

        private static string ClassifyArenaPacingTier(int holdModeCount, int primaryHoldSeconds)
        {
            if (holdModeCount <= 0) return "none";
            if (primaryHoldSeconds <= 90) return "rapid";
            if (primaryHoldSeconds <= 150) return "standard";
            return "endurance";
        }

        public static StudioArenaSuiteBenchmarkReport BenchmarkArenaSuite(
            IReadOnlyList<StudioArenaSuitePackInput> packs)
        {
            var rep = new StudioArenaSuiteBenchmarkReport();
            var allHulls = new HashSet<string>(StringComparer.Ordinal);
            var allRegions = new HashSet<string>(StringComparer.Ordinal);
            var idOwners = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var labelOwners = new Dictionary<string, (string display, List<string> ids)>(StringComparer.Ordinal);
            var regionOwners = new Dictionary<string, (string display, List<string> ids)>(StringComparer.Ordinal);

            if (packs != null)
            {
                for (int i = 0; i < packs.Count; i++)
                {
                    var input = packs[i];
                    if (input == null || input.Doc == null) continue;
                    if (!TryLocateArena(input.Doc, out string entryId, out var def)) continue;

                    var readiness = AnalyzeArenaReadiness(input.Doc);
                    int cols = Math.Max(1, def.Int("cols", 256));
                    int rows = Math.Max(1, def.Int("rows", 256));
                    int cellCm = Math.Max(1, def.Int("cell_cm", 1000));
                    int widthM = RoundIntAwayArena((cols * (double)cellCm) / 100.0);
                    int heightM = RoundIntAwayArena((rows * (double)cellCm) / 100.0);
                    string scaleTier = ClassifyArenaScaleTier(widthM, heightM);

                    var rawModes = def["modes"].AsArray();
                    int holdModeCount = 0;
                    int primaryHoldSeconds = 0;
                    if (rawModes != null)
                    {
                        for (int m = 0; m < rawModes.Count; m++)
                        {
                            if (!rawModes[m].IsObject) continue;
                            if (holdModeCount == 0)
                            {
                                int holdMs = rawModes[m].Int("hold_ms", 0);
                                primaryHoldSeconds = RoundIntAwayArena(holdMs / 1000.0);
                            }
                            holdModeCount++;
                        }
                    }
                    string pacingTier = ClassifyArenaPacingTier(holdModeCount, primaryHoldSeconds);

                    var rawSpots = def["key_spots"].AsArray();
                    int keySpotCount = 0;
                    if (rawSpots != null)
                    {
                        for (int s = 0; s < rawSpots.Count; s++)
                        {
                            if (rawSpots[s].IsObject) keySpotCount++;
                        }
                    }

                    var rawTanks = def["tanks"].AsArray();
                    var hullSet = new HashSet<string>(StringComparer.Ordinal);
                    int redSpawns = 0;
                    int blueSpawns = 0;
                    int totalTankSpawns = 0;
                    if (rawTanks != null)
                    {
                        for (int t = 0; t < rawTanks.Count; t++)
                        {
                            var tank = rawTanks[t];
                            if (!tank.IsObject) continue;
                            string tankId = tank.Str("id", string.Empty);
                            if (string.IsNullOrEmpty(tankId)) continue;
                            totalTankSpawns++;
                            string team = tank.Str("team", "red");
                            if (team == "red") redSpawns++;
                            else if (team == "blue") blueSpawns++;
                            string unitId = tank.Str("unit", "tacsim.unit.line_tank").Trim();
                            if (!string.IsNullOrEmpty(unitId))
                            {
                                hullSet.Add(unitId);
                                allHulls.Add(unitId);
                            }
                        }
                    }

                    var distinctHulls = new List<string>(hullSet);
                    distinctHulls.Sort(StringComparer.Ordinal);

                    string trimmedPackId = (input.PackId ?? string.Empty).Trim();
                    string packId = !string.IsNullOrEmpty(trimmedPackId)
                        ? trimmedPackId
                        : (!string.IsNullOrEmpty(entryId) ? entryId : $"arena_{i + 1}");
                    string trimmedRegion = def.Str("region", string.Empty).Trim();
                    string rawLabel = def.Str("label", entryId).Trim();
                    string trimmedLabel = string.IsNullOrEmpty(rawLabel) ? entryId : rawLabel;

                    if (!string.IsNullOrEmpty(trimmedRegion))
                        allRegions.Add(trimmedRegion);

                    if (scaleTier == "compact") rep.CompactCount++;
                    else if (scaleTier == "medium") rep.MediumCount++;
                    else rep.LargeCount++;

                    if (pacingTier == "rapid") rep.RapidPacingCount++;
                    else if (pacingTier == "standard") rep.StandardPacingCount++;
                    else if (pacingTier == "endurance") rep.EndurancePacingCount++;
                    else rep.NonePacingCount++;

                    if (!idOwners.TryGetValue(entryId, out var ownerPacks))
                    {
                        ownerPacks = new List<string>();
                        idOwners[entryId] = ownerPacks;
                    }
                    ownerPacks.Add(packId);

                    string lowerLabel = trimmedLabel.ToLowerInvariant();
                    if (!labelOwners.TryGetValue(lowerLabel, out var labelBucket))
                    {
                        labelBucket = (trimmedLabel, new List<string>());
                        labelOwners[lowerLabel] = labelBucket;
                    }
                    labelBucket.ids.Add(entryId);

                    if (!string.IsNullOrEmpty(trimmedRegion))
                    {
                        string lowerRegion = trimmedRegion.ToLowerInvariant();
                        if (!regionOwners.TryGetValue(lowerRegion, out var regionBucket))
                        {
                            regionBucket = (trimmedRegion, new List<string>());
                            regionOwners[lowerRegion] = regionBucket;
                        }
                        regionBucket.ids.Add(entryId);
                    }

                    var entry = new StudioArenaSuiteMapEntry
                    {
                        PackId = packId,
                        EntryId = entryId,
                        Label = trimmedLabel,
                        Region = trimmedRegion,
                        WidthM = widthM,
                        HeightM = heightM,
                        ScaleTier = scaleTier,
                        PacingTier = pacingTier,
                        PrimaryHoldSeconds = primaryHoldSeconds,
                        RedSpawns = redSpawns,
                        BlueSpawns = blueSpawns,
                        TotalSpawns = totalTankSpawns,
                        HoldModeCount = holdModeCount,
                        KeySpotCount = keySpotCount,
                        RouteHealthScore = readiness.RouteHealthScore,
                        MatchFairnessScore = readiness.MatchFairnessScore,
                        ReadinessScore = readiness.ReadinessScore,
                        Grade = readiness.Grade,
                        ReadyForRelease = readiness.ReadyForRelease,
                        ErrorCount = readiness.TotalErrors,
                        WarningCount = readiness.TotalWarnings,
                    };
                    entry.DistinctUnitHulls.AddRange(distinctHulls);
                    rep.Maps.Add(entry);
                }
            }

            // Sort weakest-first deterministically
            rep.Maps.Sort((a, b) =>
            {
                int c = a.ReadinessScore.CompareTo(b.ReadinessScore);
                if (c != 0) return c;
                c = a.MatchFairnessScore.CompareTo(b.MatchFairnessScore);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.EntryId, b.EntryId);
                if (c != 0) return c;
                return string.CompareOrdinal(a.PackId, b.PackId);
            });

            int ScaleCount(string tier) => tier == "compact" ? rep.CompactCount : tier == "medium" ? rep.MediumCount : rep.LargeCount;
            int PacingCount(string tier) => tier == "rapid" ? rep.RapidPacingCount : tier == "standard" ? rep.StandardPacingCount : rep.EndurancePacingCount;

            for (int i = 0; i < AllScaleTiers.Length; i++)
            {
                string t = AllScaleTiers[i];
                if (ScaleCount(t) > 0) rep.CoveredScaleTiers.Add(t);
                else rep.MissingScaleTiers.Add(t);
            }
            for (int i = 0; i < AllPacingTiers.Length; i++)
            {
                string t = AllPacingTiers[i];
                if (PacingCount(t) > 0) rep.CoveredPacingTiers.Add(t);
                else rep.MissingPacingTiers.Add(t);
            }

            rep.DistinctUnitHulls.AddRange(allHulls);
            rep.DistinctUnitHulls.Sort(StringComparer.Ordinal);
            rep.DistinctRegions.AddRange(allRegions);
            rep.DistinctRegions.Sort(StringComparer.Ordinal);

            if (rep.Maps.Count == 0)
            {
                rep.Findings.Add(new StudioArenaSuiteFinding
                {
                    Severity = "error",
                    Code = "EMPTY_ARENA_SUITE",
                    ArenaId = "suite",
                    Message = "No valid tactical arena packs were supplied to benchmark.",
                });
            }
            else
            {
                for (int i = 0; i < rep.Maps.Count; i++)
                {
                    var m = rep.Maps[i];
                    if (!m.ReadyForRelease)
                    {
                        rep.Findings.Add(new StudioArenaSuiteFinding
                        {
                            Severity = "error",
                            Code = "ARENA_NOT_READY",
                            ArenaId = m.EntryId,
                            Message = $"Arena '{m.Label}' ({m.EntryId}) is not release-ready (Grade {m.Grade} {m.ReadinessScore}%, {m.ErrorCount}e/{m.WarningCount}w).",
                        });
                    }
                }

                var sortedIds = new List<string>(idOwners.Keys);
                sortedIds.Sort(StringComparer.Ordinal);
                for (int i = 0; i < sortedIds.Count; i++)
                {
                    string id = sortedIds[i];
                    var owners = idOwners[id];
                    if (owners.Count > 1)
                    {
                        var sortedOwners = new List<string>(owners);
                        sortedOwners.Sort(StringComparer.Ordinal);
                        rep.Findings.Add(new StudioArenaSuiteFinding
                        {
                            Severity = "error",
                            Code = "DUPLICATE_ARENA_ID",
                            ArenaId = id,
                            Message = $"Duplicate arena entry '{id}' declared across packs: {string.Join(", ", sortedOwners)}.",
                        });
                    }
                }

                var sortedLabels = new List<string>(labelOwners.Keys);
                sortedLabels.Sort(StringComparer.Ordinal);
                for (int i = 0; i < sortedLabels.Count; i++)
                {
                    string lk = sortedLabels[i];
                    var bucket = labelOwners[lk];
                    if (bucket.ids.Count > 1)
                    {
                        var sortedMapIds = new List<string>(bucket.ids);
                        sortedMapIds.Sort(StringComparer.Ordinal);
                        rep.Findings.Add(new StudioArenaSuiteFinding
                        {
                            Severity = "warning",
                            Code = "DUPLICATE_ARENA_LABEL",
                            ArenaId = sortedMapIds.Count > 0 ? sortedMapIds[0] : lk,
                            Message = $"Duplicate arena label '{bucket.display}' shared by: {string.Join(", ", sortedMapIds)}.",
                        });
                    }
                }

                var sortedRegions = new List<string>(regionOwners.Keys);
                sortedRegions.Sort(StringComparer.Ordinal);
                for (int i = 0; i < sortedRegions.Count; i++)
                {
                    string rk = sortedRegions[i];
                    var bucket = regionOwners[rk];
                    if (bucket.ids.Count > 1)
                    {
                        var sortedMapIds = new List<string>(bucket.ids);
                        sortedMapIds.Sort(StringComparer.Ordinal);
                        rep.Findings.Add(new StudioArenaSuiteFinding
                        {
                            Severity = "warning",
                            Code = "DUPLICATE_ARENA_REGION",
                            ArenaId = sortedMapIds.Count > 0 ? sortedMapIds[0] : rk,
                            Message = $"Multiple arenas reuse region '{bucket.display}': {string.Join(", ", sortedMapIds)}.",
                        });
                    }
                }

                if (rep.Maps.Count >= 2 && rep.CoveredScaleTiers.Count < 2)
                {
                    rep.Findings.Add(new StudioArenaSuiteFinding
                    {
                        Severity = "warning",
                        Code = "NARROW_SCALE_VARIETY",
                        ArenaId = "suite",
                        Message = $"Playlist maps all share the '{rep.CoveredScaleTiers[0]}' scale tier; consider adding {string.Join(" or ", rep.MissingScaleTiers)} arenas.",
                    });
                }
                if (rep.Maps.Count >= 2 && rep.CoveredPacingTiers.Count < 2)
                {
                    string covTxt = rep.CoveredPacingTiers.Count > 0 ? string.Join(", ", rep.CoveredPacingTiers) : "none";
                    rep.Findings.Add(new StudioArenaSuiteFinding
                    {
                        Severity = "warning",
                        Code = "NARROW_PACING_VARIETY",
                        ArenaId = "suite",
                        Message = $"Playlist maps lack hold-pacing variety (covered: {covTxt}; missing: {string.Join(", ", rep.MissingPacingTiers)}).",
                    });
                }
                if (rep.DistinctUnitHulls.Count < 2)
                {
                    rep.Findings.Add(new StudioArenaSuiteFinding
                    {
                        Severity = "warning",
                        Code = "NARROW_UNIT_ROSTER",
                        ArenaId = "suite",
                        Message = $"Playlist spawns only {rep.DistinctUnitHulls.Count} distinct unit hull(s); mix scouts, walkers, or heavy armor for combined-arms variety.",
                    });
                }
            }

            int readyCount = 0;
            int totalSpawns = 0;
            int sumReadiness = 0;
            int sumFairness = 0;
            int sumRoute = 0;
            for (int i = 0; i < rep.Maps.Count; i++)
            {
                var m = rep.Maps[i];
                if (m.ReadyForRelease) readyCount++;
                totalSpawns += m.TotalSpawns;
                sumReadiness += m.ReadinessScore;
                sumFairness += m.MatchFairnessScore;
                sumRoute += m.RouteHealthScore;
            }

            rep.TotalMaps = rep.Maps.Count;
            rep.ReadyMapCount = readyCount;
            rep.BlockedMapCount = rep.TotalMaps - readyCount;
            rep.TotalSpawns = totalSpawns;
            rep.AverageReadinessScore = rep.TotalMaps == 0 ? 0 : RoundIntAwayArena(sumReadiness / (double)rep.TotalMaps);
            rep.AverageFairnessScore = rep.TotalMaps == 0 ? 0 : RoundIntAwayArena(sumFairness / (double)rep.TotalMaps);
            rep.AverageRouteScore = rep.TotalMaps == 0 ? 0 : RoundIntAwayArena(sumRoute / (double)rep.TotalMaps);

            for (int i = 0; i < rep.Findings.Count; i++)
            {
                if (rep.Findings[i].Severity == "error") rep.ErrorCount++;
                else rep.WarningCount++;
            }

            rep.PlaylistScore = rep.TotalMaps == 0
                ? 0
                : Math.Max(0, Math.Min(100, 100 - rep.ErrorCount * 18 - rep.WarningCount * 6));
            rep.Grade = ComputeArenaReadinessGrade(rep.PlaylistScore);

            rep.Summary = $"Arena Suite Grade {rep.Grade} ({rep.PlaylistScore}%) · {rep.TotalMaps} map(s) · {rep.ReadyMapCount}/{rep.TotalMaps} ready · {rep.CoveredScaleTiers.Count}/3 scales · {rep.CoveredPacingTiers.Count}/3 pacings · {rep.DistinctUnitHulls.Count} hull(s) · {rep.ErrorCount}e/{rep.WarningCount}w";

            var sb = new StringBuilder();
            sb.Append("## Arena Map Suite Diversity & Balance Benchmark\n\n");
            sb.Append($"- **Score:** Grade {rep.Grade} ({rep.PlaylistScore}%) — {rep.ErrorCount} error(s), {rep.WarningCount} warning(s)\n");
            sb.Append($"- **Playlist:** {rep.TotalMaps} arena(s) · {rep.ReadyMapCount}/{rep.TotalMaps} release-ready · {rep.TotalSpawns} spawn(s) · avg readiness {rep.AverageReadinessScore}% · avg fairness {rep.AverageFairnessScore}% · avg route {rep.AverageRouteScore}%\n");
            sb.Append($"- **Scale Coverage:** {rep.CoveredScaleTiers.Count}/3 ({(rep.CoveredScaleTiers.Count > 0 ? string.Join(", ", rep.CoveredScaleTiers) : "none")})\n");
            sb.Append($"- **Hold Pacing:** {rep.CoveredPacingTiers.Count}/3 ({(rep.CoveredPacingTiers.Count > 0 ? string.Join(", ", rep.CoveredPacingTiers) : "none")})\n");
            sb.Append($"- **Unit Hull Roster:** {rep.DistinctUnitHulls.Count} distinct hull(s){(rep.DistinctUnitHulls.Count > 0 ? $" ({string.Join(", ", rep.DistinctUnitHulls)})" : string.Empty)}");

            if (rep.Maps.Count > 0)
            {
                sb.Append("\n\n### Arena Map Matrix (Weakest First)\n\n");
                sb.Append("| Arena | Scale | Pacing | Spawns | Hulls | Route | Fairness | Readiness |\n");
                sb.Append("| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: |");
                for (int i = 0; i < rep.Maps.Count; i++)
                {
                    var m = rep.Maps[i];
                    string pacingCell = m.PrimaryHoldSeconds > 0 ? $"{m.PacingTier} ({m.PrimaryHoldSeconds}s)" : m.PacingTier;
                    sb.Append($"\n| `{m.EntryId}` ({m.Label}) | {m.ScaleTier} ({m.WidthM}x{m.HeightM}m) | {pacingCell} | {m.RedSpawns}v{m.BlueSpawns} | {m.DistinctUnitHulls.Count} | {m.RouteHealthScore}% | {m.MatchFairnessScore}% | {m.Grade} ({m.ReadinessScore}%) |");
                }
            }

            if (rep.Findings.Count > 0)
            {
                sb.Append("\n\n### Findings\n");
                for (int i = 0; i < rep.Findings.Count; i++)
                {
                    var f = rep.Findings[i];
                    sb.Append($"\n- **[{f.Severity.ToUpperInvariant()} / {f.Code}]** {f.Message}");
                }
            }

            rep.MarkdownReport = sb.ToString();
            return rep;
        }
    }
}
