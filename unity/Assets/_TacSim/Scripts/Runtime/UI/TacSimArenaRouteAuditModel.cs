// Tactical Arena Dijkstra Road-Network Arrival Timing & Graph Healer (PR 60).
// Unity parity with web/src/lib/content/arena-route-audit.ts.
using System;
using System.Collections.Generic;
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
    }
}
