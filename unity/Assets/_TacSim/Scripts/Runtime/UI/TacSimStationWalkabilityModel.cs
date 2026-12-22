using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioAsymmetricExit
    {
        public string ExitId = string.Empty;
        public string FromRoomId = string.Empty;
        public string ToRoomId = string.Empty;
        public string SuggestedReturnName = "back";
    }

    public sealed class StudioRoomOverlapPair
    {
        public string RoomAId = string.Empty;
        public string RoomBId = string.Empty;
        public int FloorIndex;
        public double OverlapAreaSqM;
    }

    public sealed class StudioStationWalkabilityReport
    {
        public string StartRoomId = string.Empty;
        public int TotalRooms;
        public int ReachableCount;
        public readonly Dictionary<string, int> HopDistance = new Dictionary<string, int>(StringComparer.Ordinal);
        public readonly List<string> UnreachableRoomIds = new List<string>();
        public readonly List<string> OneWayTrapRoomIds = new List<string>();
        public readonly List<StudioAsymmetricExit> AsymmetricExits = new List<StudioAsymmetricExit>();
        public readonly List<StudioRoomOverlapPair> OverlappingPairs = new List<StudioRoomOverlapPair>();
        public int WalkabilityScore = 100;
    }

    public sealed class StudioShortestPathStep
    {
        public string FromRoomId = string.Empty;
        public string ToRoomId = string.Empty;
        public string ExitId = string.Empty;
        public string ExitName = string.Empty;
        public bool CrossDeck;
        public string PortalMode = "door";
        public double DistanceM;
        public double StepSeconds;
    }

    public sealed class StudioShortestPathResult
    {
        public bool Found;
        public string FromRoomId = string.Empty;
        public string ToRoomId = string.Empty;
        public readonly List<string> RoomIds = new List<string>();
        public readonly List<StudioShortestPathStep> Steps = new List<StudioShortestPathStep>();
        public double TotalDistanceM;
        public double EstimatedWalkSeconds;
        public int DeckTransitions;
    }

    public sealed class StudioMultiDeckStackRoom
    {
        public string RoomId = string.Empty;
        public string Name = string.Empty;
        public int DeckIndex;
        public double Nx0;
        public double Ny0;
        public double Nx1;
        public double Ny1;
        public double Ncx;
        public double Ncy;
        public bool IsDock;
        public bool IsRestricted;
    }

    public sealed class StudioMultiDeckStackLayer
    {
        public int DeckIndex;
        public string Name = string.Empty;
        public double ZOffsetM;
        public readonly List<StudioMultiDeckStackRoom> Rooms = new List<StudioMultiDeckStackRoom>();
    }

    public sealed class StudioMultiDeckShaftLink
    {
        public string ExitId = string.Empty;
        public string FromRoomId = string.Empty;
        public string ToRoomId = string.Empty;
        public int FromDeck;
        public int ToDeck;
        public string PortalMode = "stair";
        public double DzM;
        public double FromNx;
        public double FromNy;
        public double ToNx;
        public double ToNy;
    }

    public sealed class StudioMultiDeckStackSummary
    {
        public readonly List<StudioMultiDeckStackLayer> Layers = new List<StudioMultiDeckStackLayer>();
        public readonly List<StudioMultiDeckShaftLink> Shafts = new List<StudioMultiDeckShaftLink>();
    }

    /// <summary>
    /// Pure C# parity Station Walkability, Reachability, One-Way Trap Detector, Shortest-Path
    /// Finder, and Same-Deck Spatial Overlap Analyzer (mirrors `web/src/lib/content/station-walkability.ts`).
    /// </summary>
    public static class TacSimStationWalkabilityModel
    {
        public const double WalkSpeedMps = 1.4;
        public const double VerticalClimbSpeedMps = 0.55;
        public const double DoorTraversalS = 1.5;
        public static string ResolveDefaultStartRoom(StationBlueprint blueprint)
        {
            if (blueprint == null || blueprint.Rooms.Count == 0) return string.Empty;
            for (int i = 0; i < blueprint.Rooms.Count; i++)
            {
                if (blueprint.Rooms[i].Markers.Contains("port.dock"))
                    return blueprint.Rooms[i].Id;
            }
            for (int i = 0; i < blueprint.Rooms.Count; i++)
            {
                string hay = (blueprint.Rooms[i].Id + " " + blueprint.Rooms[i].Name).ToLowerInvariant();
                if (hay.Contains("berth") || hay.Contains("dock") || hay.Contains("pad") || hay.Contains("airlock") || hay.Contains("arrival"))
                    return blueprint.Rooms[i].Id;
            }
            return blueprint.Rooms[0].Id;
        }

        public static StudioStationWalkabilityReport Analyze(StationBlueprint blueprint, string preferredStartRoomId = "")
        {
            var report = new StudioStationWalkabilityReport();
            if (blueprint == null) return report;

            var roomSet = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < blueprint.Rooms.Count; i++)
                roomSet.Add(blueprint.Rooms[i].Id);

            string start = !string.IsNullOrEmpty(preferredStartRoomId) && roomSet.Contains(preferredStartRoomId)
                ? preferredStartRoomId
                : ResolveDefaultStartRoom(blueprint);
            report.StartRoomId = start;
            report.TotalRooms = blueprint.Rooms.Count;

            var forward = new Dictionary<string, List<(string to, string exitId, List<string> names)>>(StringComparer.Ordinal);
            var reverse = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var edgePairs = new HashSet<string>(StringComparer.Ordinal);
            foreach (var r in blueprint.Rooms)
            {
                forward[r.Id] = new List<(string, string, List<string>)>();
                reverse[r.Id] = new List<string>();
            }

            var normExits = new List<(string id, string from, string to, List<string> names)>();
            for (int i = 0; i < blueprint.Exits.Count; i++)
            {
                var ex = blueprint.Exits[i];
                string f = NormalizeRoomRef(ex.From, roomSet, blueprint.PackId);
                string t = NormalizeRoomRef(ex.To, roomSet, blueprint.PackId);
                if (string.IsNullOrEmpty(f) || string.IsNullOrEmpty(t) || f == t) continue;
                bool bidirectional = ex.Names.Count >= 2;
                bool locked = !string.IsNullOrWhiteSpace(ex.Lock);
                // Locked exits are not public ways (mush-atlas/src/validate.rs: `let public = def.lock.is_none();`).
                if (!locked)
                {
                    forward[f].Add((t, ex.Id, ex.Names));
                    reverse[t].Add(f);
                    if (bidirectional)
                    {
                        // Canonical mush-atlas 2-name exit defines both directions on one entry.
                        forward[t].Add((f, ex.Id, new List<string> { ex.Names[1] }));
                        reverse[f].Add(t);
                    }
                }
                edgePairs.Add(f + "->" + t);
                if (bidirectional) edgePairs.Add(t + "->" + f);
                normExits.Add((ex.Id, f, t, ex.Names));
            }

            // Forward BFS
            if (!string.IsNullOrEmpty(start))
            {
                var q = new Queue<string>();
                q.Enqueue(start);
                report.HopDistance[start] = 0;
                while (q.Count > 0)
                {
                    string cur = q.Dequeue();
                    int dist = report.HopDistance[cur];
                    var edges = forward[cur];
                    for (int i = 0; i < edges.Count; i++)
                    {
                        if (!report.HopDistance.ContainsKey(edges[i].to))
                        {
                            report.HopDistance[edges[i].to] = dist + 1;
                            q.Enqueue(edges[i].to);
                        }
                    }
                }
            }

            // Reverse BFS
            var canReturn = new HashSet<string>(StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(start))
            {
                var rq = new Queue<string>();
                rq.Enqueue(start);
                canReturn.Add(start);
                while (rq.Count > 0)
                {
                    string cur = rq.Dequeue();
                    var prevs = reverse[cur];
                    for (int i = 0; i < prevs.Count; i++)
                    {
                        if (canReturn.Add(prevs[i]))
                            rq.Enqueue(prevs[i]);
                    }
                }
            }

            for (int i = 0; i < blueprint.Rooms.Count; i++)
            {
                var rm = blueprint.Rooms[i];
                if (string.Equals(rm.Access, "restricted", StringComparison.Ordinal)) continue;
                string rid = rm.Id;
                if (!report.HopDistance.ContainsKey(rid))
                    report.UnreachableRoomIds.Add(rid);
                else if (!canReturn.Contains(rid))
                    report.OneWayTrapRoomIds.Add(rid);
            }

            // Asymmetric exits
            var seenAsym = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < normExits.Count; i++)
            {
                var ex = normExits[i];
                string key = ex.from + "->" + ex.to;
                if (!edgePairs.Contains(ex.to + "->" + ex.from) && seenAsym.Add(key))
                {
                    report.AsymmetricExits.Add(new StudioAsymmetricExit
                    {
                        ExitId = ex.id,
                        FromRoomId = ex.from,
                        ToRoomId = ex.to,
                        SuggestedReturnName = OppositeDirectionName(ex.names),
                    });
                }
            }

            // Same-deck spatial overlaps
            var rectRooms = new List<StationRoomInfo>();
            for (int i = 0; i < blueprint.Rooms.Count; i++)
            {
                if (blueprint.Rooms[i].HasRect) rectRooms.Add(blueprint.Rooms[i]);
            }
            for (int i = 0; i < rectRooms.Count; i++)
            {
                var a = rectRooms[i];
                for (int j = i + 1; j < rectRooms.Count; j++)
                {
                    var b = rectRooms[j];
                    if (a.FloorIndex != b.FloorIndex) continue;
                    double ix = Math.Min(a.X1, b.X1) - Math.Max(a.X0, b.X0);
                    double iy = Math.Min(a.Y1, b.Y1) - Math.Max(a.Y0, b.Y0);
                    if (ix > 0.1 && iy > 0.1)
                    {
                        report.OverlappingPairs.Add(new StudioRoomOverlapPair
                        {
                            RoomAId = a.Id,
                            RoomBId = b.Id,
                            FloorIndex = a.FloorIndex,
                            OverlapAreaSqM = Math.Round(ix * iy, 1, MidpointRounding.AwayFromZero),
                        });
                    }
                }
            }

            report.ReachableCount = report.HopDistance.Count;
            int penalty =
                report.UnreachableRoomIds.Count * 18 +
                report.OneWayTrapRoomIds.Count * 12 +
                report.OverlappingPairs.Count * 10 +
                Math.Min(20, report.AsymmetricExits.Count * 4);
            report.WalkabilityScore = report.TotalRooms == 0 ? 100 : Math.Max(0, Math.Min(100, 100 - penalty));
            return report;
        }

        public static StudioShortestPathResult FindShortestPath(StationBlueprint blueprint, string fromRoomId, string toRoomId, bool includeLocked = false)
        {
            var result = new StudioShortestPathResult { FromRoomId = fromRoomId ?? string.Empty, ToRoomId = toRoomId ?? string.Empty };
            if (blueprint == null) return result;

            var roomMap = new Dictionary<string, StationRoomInfo>(StringComparer.Ordinal);
            var roomSet = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < blueprint.Rooms.Count; i++)
            {
                roomMap[blueprint.Rooms[i].Id] = blueprint.Rooms[i];
                roomSet.Add(blueprint.Rooms[i].Id);
            }
            if (!roomSet.Contains(result.FromRoomId) || !roomSet.Contains(result.ToRoomId)) return result;
            if (result.FromRoomId == result.ToRoomId)
            {
                result.Found = true;
                result.RoomIds.Add(result.FromRoomId);
                return result;
            }

            var adj = new Dictionary<string, List<(string to, string exitId, string exitName, string portalMode, double? explicitDistM, double? dzM)>>(StringComparer.Ordinal);
            var deckZ = new Dictionary<int, double>();
            for (int i = 0; i < blueprint.Decks.Count; i++)
                deckZ[blueprint.Decks[i].Index] = blueprint.Decks[i].ZOffsetM;
            foreach (var r in blueprint.Rooms) adj[r.Id] = new List<(string, string, string, string, double?, double?)>();
            for (int i = 0; i < blueprint.Exits.Count; i++)
            {
                var ex = blueprint.Exits[i];
                if (!includeLocked && !string.IsNullOrWhiteSpace(ex.Lock)) continue;
                string f = NormalizeRoomRef(ex.From, roomSet, blueprint.PackId);
                string t = NormalizeRoomRef(ex.To, roomSet, blueprint.PackId);
                if (string.IsNullOrEmpty(f) || string.IsNullOrEmpty(t) || f == t) continue;
                string eName = ex.Names.Count > 0 ? ex.Names[0] : ex.Id;
                string pMode = string.IsNullOrEmpty(ex.PortalMode) ? "door" : ex.PortalMode;
                double? expDist = ex.DistanceM.HasValue && ex.DistanceM.Value > 0 ? (double?)ex.DistanceM.Value : null;
                double? dz = ex.DzM.HasValue ? (double?)ex.DzM.Value : null;
                adj[f].Add((t, ex.Id, eName, pMode, expDist, dz));
                if (ex.Names.Count >= 2)
                {
                    string revName = !string.IsNullOrEmpty(ex.Names[1]) ? ex.Names[1] : ex.Id;
                    adj[t].Add((f, ex.Id, revName, pMode, expDist, dz.HasValue ? (double?)(-dz.Value) : null));
                }
            }

            var parent = new Dictionary<string, (string prev, string exitId, string exitName, string portalMode, double? explicitDistM, double? dzM)>(StringComparer.Ordinal);
            var visited = new HashSet<string>(StringComparer.Ordinal) { result.FromRoomId };
            var q = new Queue<string>();
            q.Enqueue(result.FromRoomId);

            while (q.Count > 0)
            {
                string cur = q.Dequeue();
                if (cur == result.ToRoomId) break;
                var edges = adj[cur];
                for (int i = 0; i < edges.Count; i++)
                {
                    if (visited.Add(edges[i].to))
                    {
                        parent[edges[i].to] = (cur, edges[i].exitId, edges[i].exitName, edges[i].portalMode, edges[i].explicitDistM, edges[i].dzM);
                        q.Enqueue(edges[i].to);
                    }
                }
            }

            if (!visited.Contains(result.ToRoomId)) return result;
            result.Found = true;
            string cursor = result.ToRoomId;
            while (cursor != result.FromRoomId)
            {
                result.RoomIds.Add(cursor);
                var p = parent[cursor];
                var rFrom = roomMap[p.prev];
                var rTo = roomMap[cursor];
                bool crossDeck = rFrom.FloorIndex != rTo.FloorIndex;
                double horizM;
                if (p.explicitDistM.HasValue)
                {
                    horizM = p.explicitDistM.Value;
                }
                else
                {
                    double fx = (rFrom.X0 + rFrom.X1) * 0.5;
                    double fy = (rFrom.Y0 + rFrom.Y1) * 0.5;
                    double tx = (rTo.X0 + rTo.X1) * 0.5;
                    double ty = (rTo.Y0 + rTo.Y1) * 0.5;
                    double dx = tx - fx;
                    double dy = ty - fy;
                    horizM = Math.Max(4.0, Math.Sqrt(dx * dx + dy * dy));
                }
                double vertM = 0.0;
                if (crossDeck)
                {
                    if (p.dzM.HasValue)
                    {
                        vertM = Math.Abs(p.dzM.Value);
                    }
                    else
                    {
                        double zf = deckZ.TryGetValue(rFrom.FloorIndex, out double zfv) ? zfv : rFrom.FloorIndex * 4.5;
                        double zt = deckZ.TryGetValue(rTo.FloorIndex, out double ztv) ? ztv : rTo.FloorIndex * 4.5;
                        vertM = Math.Abs(zt - zf);
                    }
                }
                double distM = Math.Round(horizM + vertM, 1, MidpointRounding.AwayFromZero);
                double doorOverhead = string.Equals(p.portalMode, "open", StringComparison.Ordinal) ? 0.0 : DoorTraversalS;
                double stepSec = Math.Round(horizM / WalkSpeedMps + vertM / VerticalClimbSpeedMps + doorOverhead, 1, MidpointRounding.AwayFromZero);

                result.Steps.Add(new StudioShortestPathStep
                {
                    FromRoomId = p.prev,
                    ToRoomId = cursor,
                    ExitId = p.exitId,
                    ExitName = p.exitName,
                    CrossDeck = crossDeck,
                    PortalMode = p.portalMode,
                    DistanceM = distM,
                    StepSeconds = stepSec,
                });
                cursor = p.prev;
            }
            result.RoomIds.Add(result.FromRoomId);
            result.RoomIds.Reverse();
            result.Steps.Reverse();

            double totalDist = 0.0;
            double totalSec = 0.0;
            int deckTrans = 0;
            for (int i = 0; i < result.Steps.Count; i++)
            {
                totalDist += result.Steps[i].DistanceM;
                totalSec += result.Steps[i].StepSeconds;
                if (result.Steps[i].CrossDeck) deckTrans++;
            }
            result.TotalDistanceM = Math.Round(totalDist, 1, MidpointRounding.AwayFromZero);
            result.EstimatedWalkSeconds = Math.Round(totalSec, 1, MidpointRounding.AwayFromZero);
            result.DeckTransitions = deckTrans;
            return result;
        }

        public static StudioMultiDeckStackSummary ExtractMultiDeckStack(StationBlueprint blueprint)
        {
            var summary = new StudioMultiDeckStackSummary();
            if (blueprint == null) return summary;
            double spanX = Math.Max(10.0, blueprint.MaxX - blueprint.MinX);
            double spanY = Math.Max(10.0, blueprint.MaxY - blueprint.MinY);
            Func<double, double> clamp01 = v => Math.Max(0.0, Math.Min(1.0, Math.Round(v, 3, MidpointRounding.AwayFromZero)));

            var sortedDecks = new List<StationDeckInfo>(blueprint.Decks);
            sortedDecks.Sort((a, b) => a.Index.CompareTo(b.Index));

            var roomNormById = new Dictionary<string, StudioMultiDeckStackRoom>(StringComparer.Ordinal);
            var roomSet = new HashSet<string>(StringComparer.Ordinal);
            var deckZ = new Dictionary<int, double>();
            for (int i = 0; i < blueprint.Rooms.Count; i++) roomSet.Add(blueprint.Rooms[i].Id);

            for (int di = 0; di < sortedDecks.Count; di++)
            {
                var d = sortedDecks[di];
                deckZ[d.Index] = d.ZOffsetM;
                var layer = new StudioMultiDeckStackLayer
                {
                    DeckIndex = d.Index,
                    Name = d.Name,
                    ZOffsetM = d.ZOffsetM,
                };
                for (int ri = 0; ri < blueprint.Rooms.Count; ri++)
                {
                    var r = blueprint.Rooms[ri];
                    if (r.FloorIndex != d.Index) continue;
                    double nx0 = clamp01((r.X0 - blueprint.MinX) / spanX);
                    double nx1 = clamp01((r.X1 - blueprint.MinX) / spanX);
                    double ny0 = clamp01((r.Y0 - blueprint.MinY) / spanY);
                    double ny1 = clamp01((r.Y1 - blueprint.MinY) / spanY);
                    var item = new StudioMultiDeckStackRoom
                    {
                        RoomId = r.Id,
                        Name = r.Name,
                        DeckIndex = r.FloorIndex,
                        Nx0 = nx0,
                        Ny0 = ny0,
                        Nx1 = nx1,
                        Ny1 = ny1,
                        Ncx = Math.Round((nx0 + nx1) * 0.5, 3, MidpointRounding.AwayFromZero),
                        Ncy = Math.Round((ny0 + ny1) * 0.5, 3, MidpointRounding.AwayFromZero),
                        IsDock = r.Markers.Contains("port.dock"),
                        IsRestricted = r.Access == "staff" || r.Access == "restricted",
                    };
                    layer.Rooms.Add(item);
                    roomNormById[r.Id] = item;
                }
                summary.Layers.Add(layer);
            }

            var seenPairs = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < blueprint.Exits.Count; i++)
            {
                var ex = blueprint.Exits[i];
                string f = NormalizeRoomRef(ex.From, roomSet, blueprint.PackId);
                string t = NormalizeRoomRef(ex.To, roomSet, blueprint.PackId);
                if (string.IsNullOrEmpty(f) || string.IsNullOrEmpty(t) || f == t) continue;
                if (!roomNormById.TryGetValue(f, out var rf) || !roomNormById.TryGetValue(t, out var rt)) continue;
                if (rf.DeckIndex == rt.DeckIndex) continue;
                string pairKey = string.CompareOrdinal(f, t) < 0 ? (f + "|" + t) : (t + "|" + f);
                if (!seenPairs.Add(pairKey)) continue;
                double dz = ex.DzM.HasValue
                    ? ex.DzM.Value
                    : Math.Round((deckZ.TryGetValue(rt.DeckIndex, out double zt) ? zt : rt.DeckIndex * 4.5) - (deckZ.TryGetValue(rf.DeckIndex, out double zf) ? zf : rf.DeckIndex * 4.5), 1, MidpointRounding.AwayFromZero);
                summary.Shafts.Add(new StudioMultiDeckShaftLink
                {
                    ExitId = ex.Id,
                    FromRoomId = f,
                    ToRoomId = t,
                    FromDeck = rf.DeckIndex,
                    ToDeck = rt.DeckIndex,
                    PortalMode = string.IsNullOrEmpty(ex.PortalMode) ? "stair" : ex.PortalMode,
                    DzM = dz,
                    FromNx = rf.Ncx,
                    FromNy = rf.Ncy,
                    ToNx = rt.Ncx,
                    ToNy = rt.Ncy,
                });
            }
            return summary;
        }

        public static JsonNode RepairMissingReturnExit(JsonNode doc, string fromRoomId, string toRoomId, out string createdExitId, string returnName = "back")
        {
            createdExitId = string.Empty;
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(fromRoomId) || string.IsNullOrEmpty(toRoomId))
                return doc;

            var bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            var roomSet = new HashSet<string>(StringComparer.Ordinal);
            if (bp != null)
            {
                for (int i = 0; i < bp.Rooms.Count; i++) roomSet.Add(bp.Rooms[i].Id);
            }
            string packId = bp != null ? bp.PackId : string.Empty;

            var clone = doc.Clone();
            var entries = clone["entries"].AsObject();
            if (entries != null)
            {
                string targetExitId = null;
                JsonNode targetDef = null;
                foreach (var kv in entries)
                {
                    if (!kv.Value.IsObject || kv.Value.Str("kind", string.Empty) != "exit" || !kv.Value["def"].IsObject)
                        continue;
                    var def = kv.Value["def"];
                    string rawFrom = def.Str("from", string.Empty);
                    string rawTo = def.Str("to", string.Empty);
                    string normFrom = NormalizeRoomRef(rawFrom, roomSet, packId);
                    if (string.IsNullOrEmpty(normFrom)) normFrom = rawFrom;
                    string normTo = NormalizeRoomRef(rawTo, roomSet, packId);
                    if (string.IsNullOrEmpty(normTo)) normTo = rawTo;

                    bool samePair =
                        (string.Equals(normFrom, fromRoomId, StringComparison.Ordinal) && string.Equals(normTo, toRoomId, StringComparison.Ordinal)) ||
                        (string.Equals(normFrom, toRoomId, StringComparison.Ordinal) && string.Equals(normTo, fromRoomId, StringComparison.Ordinal));
                    if (!samePair) continue;

                    var namesList = new List<string>();
                    ContentStudioCatalog.ReadStringList(def["names"], namesList);
                    namesList.RemoveAll(string.IsNullOrWhiteSpace);
                    if (namesList.Count >= 2)
                    {
                        createdExitId = kv.Key;
                        return doc;
                    }
                    if (string.Equals(normFrom, toRoomId, StringComparison.Ordinal) && string.Equals(normTo, fromRoomId, StringComparison.Ordinal))
                    {
                        createdExitId = kv.Key;
                        return doc;
                    }
                    if (targetDef == null)
                    {
                        targetExitId = kv.Key;
                        targetDef = def;
                    }
                }
                if (targetDef != null)
                {
                    var existing = new List<string>();
                    ContentStudioCatalog.ReadStringList(targetDef["names"], existing);
                    existing.RemoveAll(string.IsNullOrWhiteSpace);
                    string fwd = existing.Count > 0 ? existing[0] : toRoomId;
                    string rev = string.IsNullOrWhiteSpace(returnName) ? "back" : returnName.Trim();
                    var pair = JsonNode.NewArray();
                    pair.Add(JsonNode.FromString(fwd));
                    pair.Add(JsonNode.FromString(rev));
                    targetDef["names"] = pair;
                    createdExitId = targetExitId;
                    return clone;
                }
            }

            return TacSimStationLayoutModel.AddExit(doc, fromRoomId, toRoomId, out createdExitId, reverseName: returnName);
        }

        public static JsonNode RepairAllWalkabilityIssues(JsonNode doc, out int fixedCount, string preferredStartRoomId = "")
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject) return doc;
            JsonNode curDoc = doc;

            var bp = TacSimStationLayoutModel.ParseBlueprint(curDoc);
            if (bp == null) return curDoc;
            var rep = Analyze(bp, preferredStartRoomId);

            // 1. Add missing return exits for every asymmetric 1-way portal
            for (int i = 0; i < rep.AsymmetricExits.Count; i++)
            {
                var asym = rep.AsymmetricExits[i];
                curDoc = RepairMissingReturnExit(curDoc, asym.FromRoomId, asym.ToRoomId, out _, asym.SuggestedReturnName);
                fixedCount++;
            }

            // 2. Connect unreachable isolated rooms/islands back to the reachable network (1 bridge per component)
            bp = TacSimStationLayoutModel.ParseBlueprint(curDoc);
            if (bp != null)
            {
                rep = Analyze(bp, preferredStartRoomId);
                var roomSet = new HashSet<string>(StringComparer.Ordinal);
                var adj = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                for (int r = 0; r < bp.Rooms.Count; r++)
                {
                    roomSet.Add(bp.Rooms[r].Id);
                    adj[bp.Rooms[r].Id] = new List<string>();
                }
                for (int e = 0; e < bp.Exits.Count; e++)
                {
                    var ex = bp.Exits[e];
                    if (!string.IsNullOrWhiteSpace(ex.Lock)) continue;
                    string f = NormalizeRoomRef(ex.From, roomSet, bp.PackId);
                    string t = NormalizeRoomRef(ex.To, roomSet, bp.PackId);
                    if (string.IsNullOrEmpty(f) || string.IsNullOrEmpty(t) || f == t) continue;
                    adj[f].Add(t);
                    if (ex.Names.Count >= 2) adj[t].Add(f);
                }

                var reachable = new HashSet<string>(rep.HopDistance.Keys, StringComparer.Ordinal);
                void MarkReachableBfs(string seedId)
                {
                    var q = new Queue<string>();
                    reachable.Add(seedId);
                    q.Enqueue(seedId);
                    while (q.Count > 0)
                    {
                        string cur = q.Dequeue();
                        if (!adj.TryGetValue(cur, out var nexts)) continue;
                        for (int idx = 0; idx < nexts.Count; idx++)
                            if (reachable.Add(nexts[idx])) q.Enqueue(nexts[idx]);
                    }
                }

                for (int i = 0; i < rep.UnreachableRoomIds.Count; i++)
                {
                    string orphanId = rep.UnreachableRoomIds[i];
                    if (reachable.Contains(orphanId)) continue;
                    StationRoomInfo orphan = null;
                    for (int r = 0; r < bp.Rooms.Count; r++)
                        if (string.Equals(bp.Rooms[r].Id, orphanId, StringComparison.Ordinal)) { orphan = bp.Rooms[r]; break; }
                    if (orphan == null) continue;

                    StationRoomInfo anchor = null;
                    double bestDist = double.PositiveInfinity;
                    double ox = (orphan.X0 + orphan.X1) * 0.5;
                    double oy = (orphan.Y0 + orphan.Y1) * 0.5;
                    for (int r = 0; r < bp.Rooms.Count; r++)
                    {
                        var cand = bp.Rooms[r];
                        if (!reachable.Contains(cand.Id) || cand.FloorIndex != orphan.FloorIndex) continue;
                        double dx = (cand.X0 + cand.X1) * 0.5 - ox;
                        double dy = (cand.Y0 + cand.Y1) * 0.5 - oy;
                        double dist = Math.Sqrt(dx * dx + dy * dy);
                        if (dist < bestDist) { bestDist = dist; anchor = cand; }
                    }

                    string targetId = anchor != null ? anchor.Id : rep.StartRoomId;
                    if (string.IsNullOrEmpty(targetId) || string.Equals(targetId, orphanId, StringComparison.Ordinal))
                        continue;
                    bool crossDeck = anchor == null;
                    curDoc = TacSimStationLayoutModel.AddExit(
                        curDoc,
                        targetId,
                        orphanId,
                        out _,
                        forwardName: crossDeck ? "up" : "passage",
                        reverseName: crossDeck ? "down" : "back");
                    if (adj.TryGetValue(targetId, out var tList)) tList.Add(orphanId);
                    if (adj.TryGetValue(orphanId, out var oList)) oList.Add(targetId);
                    MarkReachableBfs(orphanId);
                    fixedCount += 1;
                }
            }

            // 3. Auto-arrange any deck that still has overlapping room rectangles
            bp = TacSimStationLayoutModel.ParseBlueprint(curDoc);
            if (bp != null)
            {
                rep = Analyze(bp, preferredStartRoomId);
                var overlapDecks = new HashSet<int>();
                for (int i = 0; i < rep.OverlappingPairs.Count; i++)
                    overlapDecks.Add(rep.OverlappingPairs[i].FloorIndex);
                foreach (int deckIdx in overlapDecks)
                {
                    curDoc = TacSimStationAutoLayoutModel.AutoArrangeDeck(curDoc, deckIdx, out int moved, out _, 0f, 5f);
                    fixedCount += moved;
                }
            }

            return curDoc;
        }

        private static string NormalizeRoomRef(string raw, HashSet<string> roomSet, string packId)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            if (roomSet.Contains(raw)) return raw;
            string prefix = packId + ".";
            if (!string.IsNullOrEmpty(packId) && raw.StartsWith(prefix, StringComparison.Ordinal))
            {
                string stripped = raw.Substring(prefix.Length);
                if (roomSet.Contains(stripped)) return stripped;
            }
            int idx = raw.LastIndexOf(".room.", StringComparison.Ordinal);
            if (idx >= 0)
            {
                string cand = raw.Substring(idx + 1);
                if (roomSet.Contains(cand)) return cand;
            }
            return string.Empty;
        }

        private static string OppositeDirectionName(List<string> names)
        {
            string raw = names != null && names.Count > 0 ? (names[0] ?? string.Empty) : string.Empty;
            int semi = raw.IndexOf(';');
            if (semi >= 0) raw = raw.Substring(0, semi);
            int lt = raw.IndexOf('<');
            while (lt >= 0)
            {
                int gt = raw.IndexOf('>', lt + 1);
                if (gt < 0) break;
                raw = raw.Remove(lt, gt - lt + 1);
                lt = raw.IndexOf('<');
            }
            string first = raw.Trim().ToLowerInvariant();
            switch (first)
            {
                case "north":
                case "n": return "south";
                case "south":
                case "s": return "north";
                case "east":
                case "e": return "west";
                case "west":
                case "w": return "east";
                case "up":
                case "u": return "down";
                case "down":
                case "d": return "up";
                case "in": return "out";
                case "out": return "in";
                case "fore":
                case "forward": return "aft";
                case "aft": return "fore";
                case "port": return "starboard";
                case "starboard": return "port";
                default: return "back";
            }
        }

        public sealed class StudioEvacuationRoomRow
        {
            public string RoomId = string.Empty;
            public string Name = string.Empty;
            public int FloorIndex;
            public bool IsEgress;
            public bool Trapped;
            public double? EvacuationSeconds;
            public int HopsToEgress;
            public string NearestEgressId = string.Empty;
            public int TransitTrafficCount;
        }

        public sealed class StudioStationEvacuationReport
        {
            public readonly List<string> EgressRoomIds = new List<string>();
            public int PublicRoomCount;
            public int EvacuableCount;
            public readonly List<string> TrappedRoomIds = new List<string>();
            public double MaxEvacuationS;
            public double AverageEvacuationS;
            public string WorstEvacuableRoomId = string.Empty;
            public string PriorityFixRoomId = string.Empty;
            public string BottleneckRoomId = string.Empty;
            public int BottleneckTrafficCount;
            public double BottleneckSharePct;
            public int SafetyScore = 100;
            public string SafetyGrade = "A";
            public readonly List<StudioEvacuationRoomRow> Rooms = new List<StudioEvacuationRoomRow>();
        }

        private static bool IsEgressRoom(StationRoomInfo r)
        {
            if (r == null) return false;
            if (r.Markers.Contains("port.dock") || r.Markers.Contains("airlock") || r.Markers.Contains("egress"))
                return true;
            string hay = ((r.Id ?? string.Empty) + " " + (r.Name ?? string.Empty)).ToLowerInvariant();
            return hay.Contains("airlock") || hay.Contains("dock") || hay.Contains("berth") ||
                   hay.Contains("pad") || hay.Contains("hangar") || hay.Contains("landing");
        }

        public static StudioStationEvacuationReport AnalyzeEvacuation(StationBlueprint blueprint)
        {
            var rep = new StudioStationEvacuationReport();
            if (blueprint == null || blueprint.Rooms.Count == 0) return rep;

            var roomMap = new Dictionary<string, StationRoomInfo>(StringComparer.Ordinal);
            var roomSet = new HashSet<string>(StringComparer.Ordinal);
            var allIds = new List<string>(blueprint.Rooms.Count);
            for (int i = 0; i < blueprint.Rooms.Count; i++)
            {
                var r = blueprint.Rooms[i];
                roomMap[r.Id] = r;
                roomSet.Add(r.Id);
                allIds.Add(r.Id);
            }
            allIds.Sort(StringComparer.Ordinal);

            var deckZ = new Dictionary<int, double>();
            for (int i = 0; i < blueprint.Decks.Count; i++)
                deckZ[blueprint.Decks[i].Index] = blueprint.Decks[i].ZOffsetM;

            for (int i = 0; i < blueprint.Rooms.Count; i++)
            {
                var r = blueprint.Rooms[i];
                if (r.Access != "restricted" && IsEgressRoom(r))
                    rep.EgressRoomIds.Add(r.Id);
            }
            rep.EgressRoomIds.Sort(StringComparer.Ordinal);
            if (rep.EgressRoomIds.Count == 0)
            {
                string defStart = ResolveDefaultStartRoom(blueprint);
                if (!string.IsNullOrEmpty(defStart)) rep.EgressRoomIds.Add(defStart);
            }
            var egressSet = new HashSet<string>(rep.EgressRoomIds, StringComparer.Ordinal);

            var revAdj = new Dictionary<string, Dictionary<string, double>>(StringComparer.Ordinal);
            for (int i = 0; i < allIds.Count; i++)
                revAdj[allIds[i]] = new Dictionary<string, double>(StringComparer.Ordinal);

            double CalcStepSeconds(string fromId, string toId, string portalMode, double? explicitDistM, double? dzM)
            {
                roomMap.TryGetValue(fromId, out var rFrom);
                roomMap.TryGetValue(toId, out var rTo);
                bool crossDeck = rFrom != null && rTo != null && rFrom.FloorIndex != rTo.FloorIndex;
                double horizM = 10.0;
                if (explicitDistM.HasValue && explicitDistM.Value > 0.0)
                {
                    horizM = explicitDistM.Value;
                }
                else if (rFrom != null && rTo != null)
                {
                    double fx = (rFrom.X0 + rFrom.X1) * 0.5;
                    double fy = (rFrom.Y0 + rFrom.Y1) * 0.5;
                    double tx = (rTo.X0 + rTo.X1) * 0.5;
                    double ty = (rTo.Y0 + rTo.Y1) * 0.5;
                    horizM = Math.Max(4.0, Math.Sqrt((tx - fx) * (tx - fx) + (ty - fy) * (ty - fy)));
                }
                double vertM = 0.0;
                if (crossDeck)
                {
                    if (dzM.HasValue)
                    {
                        vertM = Math.Abs(dzM.Value);
                    }
                    else if (rFrom != null && rTo != null)
                    {
                        double zf = deckZ.TryGetValue(rFrom.FloorIndex, out double dzf) ? dzf : rFrom.FloorIndex * 4.5;
                        double zt = deckZ.TryGetValue(rTo.FloorIndex, out double dzt) ? dzt : rTo.FloorIndex * 4.5;
                        vertM = Math.Abs(zt - zf);
                    }
                }
                double doorOverhead = portalMode == "open" ? 0.0 : DoorTraversalS;
                return Math.Round(horizM / WalkSpeedMps + vertM / VerticalClimbSpeedMps + doorOverhead, 1, MidpointRounding.AwayFromZero);
            }

            void AddRevEdge(string fromId, string toId, double sec)
            {
                var bucket = revAdj[toId];
                if (!bucket.TryGetValue(fromId, out double prev) || sec < prev)
                    bucket[fromId] = sec;
            }

            for (int i = 0; i < blueprint.Exits.Count; i++)
            {
                var ex = blueprint.Exits[i];
                if (!string.IsNullOrWhiteSpace(ex.Lock)) continue;
                string f = NormalizeRoomRef(ex.From, roomSet, blueprint.PackId);
                string t = NormalizeRoomRef(ex.To, roomSet, blueprint.PackId);
                if (string.IsNullOrEmpty(f) || string.IsNullOrEmpty(t) || f == t) continue;
                string pMode = string.IsNullOrEmpty(ex.PortalMode) ? "door" : ex.PortalMode;
                double? explDist = ex.DistanceM.HasValue && ex.DistanceM.Value > 0f ? (double?)ex.DistanceM.Value : null;
                double? dz = ex.DzM.HasValue ? (double?)ex.DzM.Value : null;
                AddRevEdge(f, t, CalcStepSeconds(f, t, pMode, explDist, dz));
                if (ex.Names.Count >= 2)
                    AddRevEdge(t, f, CalcStepSeconds(t, f, pMode, explDist, dz.HasValue ? (double?)(-dz.Value) : null));
            }

            var dist = new Dictionary<string, double>(StringComparer.Ordinal);
            var hops = new Dictionary<string, int>(StringComparer.Ordinal);
            var nextHop = new Dictionary<string, string>(StringComparer.Ordinal);
            var nearestEgress = new Dictionary<string, string>(StringComparer.Ordinal);
            var settled = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < rep.EgressRoomIds.Count; i++)
            {
                string eid = rep.EgressRoomIds[i];
                dist[eid] = 0.0;
                hops[eid] = 0;
                nearestEgress[eid] = eid;
            }

            for (int iter = 0; iter < allIds.Count; iter++)
            {
                string cur = string.Empty;
                double bestD = double.PositiveInfinity;
                int bestH = int.MaxValue;
                for (int i = 0; i < allIds.Count; i++)
                {
                    string id = allIds[i];
                    if (settled.Contains(id) || !dist.TryGetValue(id, out double d)) continue;
                    int h = hops.TryGetValue(id, out int hv) ? hv : 0;
                    if (d < bestD - 1e-6 || (Math.Abs(d - bestD) <= 1e-6 && (h < bestH || (h == bestH && string.CompareOrdinal(id, cur) < 0))))
                    {
                        bestD = d;
                        bestH = h;
                        cur = id;
                    }
                }
                if (string.IsNullOrEmpty(cur)) break;
                settled.Add(cur);
                string curEgress = nearestEgress.TryGetValue(cur, out string ce) ? ce : cur;
                foreach (var kv in revAdj[cur])
                {
                    string prevId = kv.Key;
                    if (settled.Contains(prevId)) continue;
                    double nd = Math.Round(bestD + kv.Value, 1, MidpointRounding.AwayFromZero);
                    int nh = bestH + 1;
                    bool hasOld = dist.TryGetValue(prevId, out double oldD);
                    int oldH = hops.TryGetValue(prevId, out int oh) ? oh : int.MaxValue;
                    string oldNext = nextHop.TryGetValue(prevId, out string on) ? on : string.Empty;
                    if (!hasOld || nd < oldD - 1e-6 || (Math.Abs(nd - oldD) <= 1e-6 && (nh < oldH || (nh == oldH && string.CompareOrdinal(cur, oldNext) < 0))))
                    {
                        dist[prevId] = nd;
                        hops[prevId] = nh;
                        nextHop[prevId] = cur;
                        nearestEgress[prevId] = curEgress;
                    }
                }
            }

            var publicRooms = new List<StationRoomInfo>();
            for (int i = 0; i < blueprint.Rooms.Count; i++)
                if (blueprint.Rooms[i].Access != "restricted") publicRooms.Add(blueprint.Rooms[i]);
            publicRooms.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));

            var traffic = new Dictionary<string, int>(StringComparer.Ordinal);
            double evacSum = 0.0;
            int nonEgressEvac = 0;

            for (int i = 0; i < publicRooms.Count; i++)
            {
                var r = publicRooms[i];
                if (!dist.TryGetValue(r.Id, out double d))
                {
                    rep.TrappedRoomIds.Add(r.Id);
                    continue;
                }
                rep.EvacuableCount++;
                evacSum += d;
                if (!egressSet.Contains(r.Id))
                {
                    nonEgressEvac++;
                    if (d > rep.MaxEvacuationS + 1e-6 || (Math.Abs(d - rep.MaxEvacuationS) <= 1e-6 && (string.IsNullOrEmpty(rep.WorstEvacuableRoomId) || string.CompareOrdinal(r.Id, rep.WorstEvacuableRoomId) < 0)))
                    {
                        rep.MaxEvacuationS = d;
                        rep.WorstEvacuableRoomId = r.Id;
                    }
                    string cursor = r.Id;
                    int guard = 0;
                    while (nextHop.TryGetValue(cursor, out string nxt) && guard++ < allIds.Count)
                    {
                        if (!egressSet.Contains(nxt))
                            traffic[nxt] = (traffic.TryGetValue(nxt, out int tc) ? tc : 0) + 1;
                        cursor = nxt;
                    }
                }
            }

            for (int i = 0; i < publicRooms.Count; i++)
            {
                string id = publicRooms[i].Id;
                int tc = traffic.TryGetValue(id, out int v) ? v : 0;
                if (tc > rep.BottleneckTrafficCount)
                {
                    rep.BottleneckTrafficCount = tc;
                    rep.BottleneckRoomId = id;
                }
            }

            rep.PublicRoomCount = publicRooms.Count;
            rep.BottleneckSharePct = nonEgressEvac > 0 && rep.BottleneckTrafficCount > 0
                ? Math.Round((rep.BottleneckTrafficCount / (double)nonEgressEvac) * 100.0, 1, MidpointRounding.AwayFromZero)
                : 0.0;
            rep.AverageEvacuationS = rep.EvacuableCount > 0
                ? Math.Round(evacSum / rep.EvacuableCount, 1, MidpointRounding.AwayFromZero)
                : 0.0;
            rep.PriorityFixRoomId = rep.TrappedRoomIds.Count > 0 ? rep.TrappedRoomIds[0] : rep.WorstEvacuableRoomId;

            int penalty = rep.TrappedRoomIds.Count * 25;
            if (rep.MaxEvacuationS > 90.0) penalty += 20;
            else if (rep.MaxEvacuationS > 60.0) penalty += 10;
            if (rep.BottleneckSharePct >= 75.0 && rep.BottleneckTrafficCount >= 3) penalty += 10;
            rep.SafetyScore = Math.Max(0, Math.Min(100, 100 - penalty));
            rep.SafetyGrade = rep.SafetyScore >= 90 ? "A" : rep.SafetyScore >= 75 ? "B" : rep.SafetyScore >= 60 ? "C" : rep.SafetyScore >= 40 ? "D" : "F";

            for (int i = 0; i < publicRooms.Count; i++)
            {
                var r = publicRooms[i];
                bool ok = dist.TryGetValue(r.Id, out double d);
                rep.Rooms.Add(new StudioEvacuationRoomRow
                {
                    RoomId = r.Id,
                    Name = r.Name,
                    FloorIndex = r.FloorIndex,
                    IsEgress = egressSet.Contains(r.Id),
                    Trapped = !ok,
                    EvacuationSeconds = ok ? (double?)d : null,
                    HopsToEgress = hops.TryGetValue(r.Id, out int hv) ? hv : 0,
                    NearestEgressId = nearestEgress.TryGetValue(r.Id, out string ne) ? ne : string.Empty,
                    TransitTrafficCount = traffic.TryGetValue(r.Id, out int tc) ? tc : 0,
                });
            }

            return rep;
        }

        public static JsonNode AddEmergencyBulkheadEscape(
            JsonNode doc,
            out string createdExitId,
            out string srcRoomId,
            out string toEgressId,
            string fromRoomId = "")
        {
            createdExitId = string.Empty;
            srcRoomId = string.Empty;
            toEgressId = string.Empty;
            var bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            if (bp == null) return doc;
            var evac = AnalyzeEvacuation(bp);

            StationRoomInfo srcRoom = null;
            string candSrc = !string.IsNullOrEmpty(fromRoomId) ? fromRoomId : evac.PriorityFixRoomId;
            for (int i = 0; i < bp.Rooms.Count; i++)
                if (string.Equals(bp.Rooms[i].Id, candSrc, StringComparison.Ordinal)) { srcRoom = bp.Rooms[i]; break; }
            if (srcRoom == null && !string.IsNullOrEmpty(evac.PriorityFixRoomId))
            {
                for (int i = 0; i < bp.Rooms.Count; i++)
                    if (string.Equals(bp.Rooms[i].Id, evac.PriorityFixRoomId, StringComparison.Ordinal)) { srcRoom = bp.Rooms[i]; break; }
            }
            // A hatch into a restricted room would need a lock, and a locked hatch lets nobody out.
            var openEgressIds = evac.EgressRoomIds.FindAll(id => !bp.Rooms.Exists(r => r.Id == id && r.Access == "restricted"));
            if (srcRoom == null || openEgressIds.Count == 0 || evac.EgressRoomIds.Contains(srcRoom.Id))
                return doc;

            double sx = (srcRoom.X0 + srcRoom.X1) * 0.5;
            double sy = (srcRoom.Y0 + srcRoom.Y1) * 0.5;
            string bestEgressId = openEgressIds[0];
            bool bestSameDeck = false;
            double bestDist = double.PositiveInfinity;
            for (int i = 0; i < openEgressIds.Count; i++)
            {
                string eid = openEgressIds[i];
                StationRoomInfo er = null;
                for (int j = 0; j < bp.Rooms.Count; j++)
                    if (string.Equals(bp.Rooms[j].Id, eid, StringComparison.Ordinal)) { er = bp.Rooms[j]; break; }
                if (er == null) continue;
                bool sameDeck = er.FloorIndex == srcRoom.FloorIndex;
                double ex = (er.X0 + er.X1) * 0.5;
                double ey = (er.Y0 + er.Y1) * 0.5;
                double d = Math.Sqrt((ex - sx) * (ex - sx) + (ey - sy) * (ey - sy));
                if ((sameDeck && !bestSameDeck) || (sameDeck == bestSameDeck && d < bestDist))
                {
                    bestSameDeck = sameDeck;
                    bestDist = d;
                    bestEgressId = eid;
                }
            }

            srcRoomId = srcRoom.Id;
            toEgressId = bestEgressId;
            return TacSimStationLayoutModel.AddExit(
                doc,
                srcRoom.Id,
                bestEgressId,
                out createdExitId,
                mode: "hatch",
                forwardName: "emergency hatch;hatch;evac",
                reverseName: "emergency hatch;hatch;back");
        }

        public sealed class StudioStationArticulationPoint
        {
            public string RoomId = string.Empty;
            public string Name = string.Empty;
            public int FloorIndex;
            public int IsolatedCount;
            public readonly List<string> IsolatedRoomIds = new List<string>();
            public int SafeSideCount;
        }

        public sealed class StudioStationBridgeCorridor
        {
            public string ExitId = string.Empty;
            public string FromRoomId = string.Empty;
            public string ToRoomId = string.Empty;
            public int IsolatedCount;
            public readonly List<string> IsolatedRoomIds = new List<string>();
        }

        public sealed class StudioStationBypassRecommendation
        {
            public string FromRoomId = string.Empty;
            public string ToRoomId = string.Empty;
            public string TargetChokeId = string.Empty;
            public int IsolatedCount;
            public bool SameDeck;
            public double DistanceM;
        }

        public sealed class StudioStationStructuralResilienceReport
        {
            public readonly List<string> EgressRoomIds = new List<string>();
            public int PublicRoomCount;
            public int ReachablePublicCount;
            public bool SingleEgressRisk;
            public readonly List<StudioStationArticulationPoint> ArticulationPoints = new List<StudioStationArticulationPoint>();
            public readonly List<StudioStationBridgeCorridor> BridgeCorridors = new List<StudioStationBridgeCorridor>();
            public readonly List<string> VulnerableRoomIds = new List<string>();
            public int RedundantRoomCount;
            public double RedundancyPct = 100.0;
            public int ResilienceScore = 100;
            public string ResilienceGrade = "A";
            public StudioStationBypassRecommendation RecommendedBypass;
        }

        private sealed class UndirectedEdgeBucket
        {
            public string A;
            public string B;
            public string ExitId;
            public int Count;
        }

        private static StudioStationBypassRecommendation PickBestBypassCandidate(
            List<string> isolatedIds,
            List<string> safeIds,
            string targetChokeId,
            Dictionary<string, StationRoomInfo> publicRoomMap,
            Dictionary<string, HashSet<string>> adj,
            bool skipExistingEdge)
        {
            string bestU = string.Empty;
            string bestW = string.Empty;
            bool bestSameDeck = false;
            double bestDistM = double.PositiveInfinity;

            for (int i = 0; i < isolatedIds.Count; i++)
            {
                string u = isolatedIds[i];
                if (!publicRoomMap.TryGetValue(u, out var ru)) continue;
                double ux = (ru.X0 + ru.X1) * 0.5;
                double uy = (ru.Y0 + ru.Y1) * 0.5;
                adj.TryGetValue(u, out var adjU);

                for (int j = 0; j < safeIds.Count; j++)
                {
                    string w = safeIds[j];
                    if (string.Equals(u, w, StringComparison.Ordinal)) continue;
                    if (skipExistingEdge && adjU != null && adjU.Contains(w)) continue;
                    if (!publicRoomMap.TryGetValue(w, out var rw)) continue;
                    bool sameDeck = ru.FloorIndex == rw.FloorIndex;
                    double wx = (rw.X0 + rw.X1) * 0.5;
                    double wy = (rw.Y0 + rw.Y1) * 0.5;
                    double distM = Math.Round(
                        Math.Sqrt((wx - ux) * (wx - ux) + (wy - uy) * (wy - uy)),
                        1,
                        MidpointRounding.AwayFromZero);

                    bool better =
                        string.IsNullOrEmpty(bestU) ||
                        (sameDeck && !bestSameDeck) ||
                        (sameDeck == bestSameDeck &&
                            (distM < bestDistM - 1e-6 ||
                                (Math.Abs(distM - bestDistM) <= 1e-6 &&
                                    (string.CompareOrdinal(u, bestU) < 0 ||
                                        (string.Equals(u, bestU, StringComparison.Ordinal) && string.CompareOrdinal(w, bestW) < 0)))));
                    if (better)
                    {
                        bestU = u;
                        bestW = w;
                        bestSameDeck = sameDeck;
                        bestDistM = distM;
                    }
                }
            }

            if (string.IsNullOrEmpty(bestU) || string.IsNullOrEmpty(bestW)) return null;
            return new StudioStationBypassRecommendation
            {
                FromRoomId = bestU,
                ToRoomId = bestW,
                TargetChokeId = targetChokeId ?? string.Empty,
                IsolatedCount = isolatedIds.Count,
                SameDeck = bestSameDeck,
                DistanceM = bestDistM,
            };
        }

        public static StudioStationStructuralResilienceReport AnalyzeStructuralResilience(StationBlueprint blueprint)
        {
            var rep = new StudioStationStructuralResilienceReport();
            if (blueprint == null || blueprint.Rooms.Count == 0) return rep;

            var allRoomSet = new HashSet<string>(StringComparer.Ordinal);
            var publicRooms = new List<StationRoomInfo>();
            var publicRoomMap = new Dictionary<string, StationRoomInfo>(StringComparer.Ordinal);
            for (int i = 0; i < blueprint.Rooms.Count; i++)
            {
                var r = blueprint.Rooms[i];
                allRoomSet.Add(r.Id);
                if (!string.Equals(r.Access, "restricted", StringComparison.Ordinal))
                {
                    publicRooms.Add(r);
                    publicRoomMap[r.Id] = r;
                }
            }
            if (publicRooms.Count == 0) return rep;
            publicRooms.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            var publicRoomSet = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < publicRooms.Count; i++) publicRoomSet.Add(publicRooms[i].Id);

            for (int i = 0; i < publicRooms.Count; i++)
            {
                if (IsEgressRoom(publicRooms[i])) rep.EgressRoomIds.Add(publicRooms[i].Id);
            }
            if (rep.EgressRoomIds.Count == 0)
            {
                string defStart = ResolveDefaultStartRoom(blueprint);
                if (!string.IsNullOrEmpty(defStart) && publicRoomSet.Contains(defStart))
                    rep.EgressRoomIds.Add(defStart);
                else
                    rep.EgressRoomIds.Add(publicRooms[0].Id);
            }
            var egressSet = new HashSet<string>(rep.EgressRoomIds, StringComparer.Ordinal);
            rep.PublicRoomCount = publicRooms.Count;
            rep.SingleEgressRisk = publicRooms.Count > 1 && rep.EgressRoomIds.Count <= 1;

            var adj = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            for (int i = 0; i < publicRooms.Count; i++)
                adj[publicRooms[i].Id] = new HashSet<string>(StringComparer.Ordinal);

            var edgeMap = new Dictionary<string, UndirectedEdgeBucket>(StringComparer.Ordinal);
            for (int i = 0; i < blueprint.Exits.Count; i++)
            {
                var ex = blueprint.Exits[i];
                if (!string.IsNullOrWhiteSpace(ex.Lock)) continue;
                string f = NormalizeRoomRef(ex.From, allRoomSet, blueprint.PackId);
                string t = NormalizeRoomRef(ex.To, allRoomSet, blueprint.PackId);
                if (string.IsNullOrEmpty(f) || string.IsNullOrEmpty(t) || string.Equals(f, t, StringComparison.Ordinal)) continue;
                if (!publicRoomSet.Contains(f) || !publicRoomSet.Contains(t)) continue;
                string a = string.CompareOrdinal(f, t) < 0 ? f : t;
                string b = string.CompareOrdinal(f, t) < 0 ? t : f;
                string key = a + "|" + b;
                if (edgeMap.TryGetValue(key, out var bucket))
                    bucket.Count++;
                else
                    edgeMap[key] = new UndirectedEdgeBucket { A = a, B = b, ExitId = ex.Id, Count = 1 };
                adj[a].Add(b);
                adj[b].Add(a);
            }

            HashSet<string> BfsReachable(List<string> seeds, string skipRoomId, string skipEdgeKey)
            {
                var visited = new HashSet<string>(StringComparer.Ordinal);
                var q = new Queue<string>();
                for (int i = 0; i < seeds.Count; i++)
                {
                    string s = seeds[i];
                    if (string.Equals(s, skipRoomId, StringComparison.Ordinal) || !publicRoomSet.Contains(s)) continue;
                    if (visited.Add(s)) q.Enqueue(s);
                }
                while (q.Count > 0)
                {
                    string cur = q.Dequeue();
                    if (!adj.TryGetValue(cur, out var nbrs)) continue;
                    foreach (var nxt in nbrs)
                    {
                        if (string.Equals(nxt, skipRoomId, StringComparison.Ordinal) || visited.Contains(nxt)) continue;
                        if (!string.IsNullOrEmpty(skipEdgeKey))
                        {
                            string ea = string.CompareOrdinal(cur, nxt) < 0 ? cur : nxt;
                            string eb = string.CompareOrdinal(cur, nxt) < 0 ? nxt : cur;
                            if (string.Equals(ea + "|" + eb, skipEdgeKey, StringComparison.Ordinal)) continue;
                        }
                        visited.Add(nxt);
                        q.Enqueue(nxt);
                    }
                }
                return visited;
            }

            var baselineReachable = BfsReachable(rep.EgressRoomIds, string.Empty, string.Empty);
            var baselineList = new List<string>();
            for (int i = 0; i < publicRooms.Count; i++)
                if (baselineReachable.Contains(publicRooms[i].Id)) baselineList.Add(publicRooms[i].Id);
            rep.ReachablePublicCount = baselineList.Count;

            for (int i = 0; i < baselineList.Count; i++)
            {
                string rid = baselineList[i];
                if (rep.EgressRoomIds.Count <= 1 && egressSet.Contains(rid)) continue;
                var seeds = new List<string>();
                for (int j = 0; j < rep.EgressRoomIds.Count; j++)
                    if (!string.Equals(rep.EgressRoomIds[j], rid, StringComparison.Ordinal)) seeds.Add(rep.EgressRoomIds[j]);
                var reached = BfsReachable(seeds, rid, string.Empty);
                var iso = new List<string>();
                for (int j = 0; j < baselineList.Count; j++)
                {
                    string u = baselineList[j];
                    if (!string.Equals(u, rid, StringComparison.Ordinal) && !reached.Contains(u)) iso.Add(u);
                }
                if (iso.Count > 0)
                {
                    var rm = publicRoomMap[rid];
                    var ap = new StudioStationArticulationPoint
                    {
                        RoomId = rid,
                        Name = rm.Name,
                        FloorIndex = rm.FloorIndex,
                        IsolatedCount = iso.Count,
                        SafeSideCount = reached.Count,
                    };
                    ap.IsolatedRoomIds.AddRange(iso);
                    rep.ArticulationPoints.Add(ap);
                }
            }
            rep.ArticulationPoints.Sort((x, y) =>
            {
                int c = y.IsolatedCount.CompareTo(x.IsolatedCount);
                return c != 0 ? c : string.CompareOrdinal(x.RoomId, y.RoomId);
            });

            var uniqueEdges = new List<UndirectedEdgeBucket>(edgeMap.Values);
            uniqueEdges.Sort((x, y) =>
            {
                int c = string.CompareOrdinal(x.ExitId, y.ExitId);
                if (c != 0) return c;
                c = string.CompareOrdinal(x.A, y.A);
                return c != 0 ? c : string.CompareOrdinal(x.B, y.B);
            });
            for (int i = 0; i < uniqueEdges.Count; i++)
            {
                var edge = uniqueEdges[i];
                if (edge.Count > 1) continue;
                if (!baselineReachable.Contains(edge.A) || !baselineReachable.Contains(edge.B)) continue;
                string edgeKey = edge.A + "|" + edge.B;
                var reached = BfsReachable(rep.EgressRoomIds, string.Empty, edgeKey);
                var iso = new List<string>();
                for (int j = 0; j < baselineList.Count; j++)
                    if (!reached.Contains(baselineList[j])) iso.Add(baselineList[j]);
                if (iso.Count > 0)
                {
                    var br = new StudioStationBridgeCorridor
                    {
                        ExitId = edge.ExitId,
                        FromRoomId = edge.A,
                        ToRoomId = edge.B,
                        IsolatedCount = iso.Count,
                    };
                    br.IsolatedRoomIds.AddRange(iso);
                    rep.BridgeCorridors.Add(br);
                }
            }
            rep.BridgeCorridors.Sort((x, y) =>
            {
                int c = y.IsolatedCount.CompareTo(x.IsolatedCount);
                return c != 0 ? c : string.CompareOrdinal(x.ExitId, y.ExitId);
            });

            var vulnerableSet = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < rep.ArticulationPoints.Count; i++)
                for (int j = 0; j < rep.ArticulationPoints[i].IsolatedRoomIds.Count; j++)
                    vulnerableSet.Add(rep.ArticulationPoints[i].IsolatedRoomIds[j]);
            for (int i = 0; i < rep.BridgeCorridors.Count; i++)
                for (int j = 0; j < rep.BridgeCorridors[i].IsolatedRoomIds.Count; j++)
                    vulnerableSet.Add(rep.BridgeCorridors[i].IsolatedRoomIds[j]);
            rep.VulnerableRoomIds.AddRange(vulnerableSet);
            rep.VulnerableRoomIds.Sort(StringComparer.Ordinal);

            int nonEgressReachable = 0;
            int redundantCount = 0;
            for (int i = 0; i < baselineList.Count; i++)
            {
                string id = baselineList[i];
                if (egressSet.Contains(id)) continue;
                nonEgressReachable++;
                if (!vulnerableSet.Contains(id)) redundantCount++;
            }
            rep.RedundantRoomCount = redundantCount;
            rep.RedundancyPct = nonEgressReachable > 0
                ? Math.Round((redundantCount / (double)nonEgressReachable) * 100.0, 1, MidpointRounding.AwayFromZero)
                : 100.0;

            if (rep.ArticulationPoints.Count > 0)
            {
                var ap = rep.ArticulationPoints[0];
                var isoSet = new HashSet<string>(ap.IsolatedRoomIds, StringComparer.Ordinal);
                var safeIds = new List<string>();
                for (int i = 0; i < baselineList.Count; i++)
                {
                    string id = baselineList[i];
                    if (!string.Equals(id, ap.RoomId, StringComparison.Ordinal) && !isoSet.Contains(id))
                        safeIds.Add(id);
                }
                rep.RecommendedBypass = PickBestBypassCandidate(ap.IsolatedRoomIds, safeIds, ap.RoomId, publicRoomMap, adj, true);
            }
            if (rep.RecommendedBypass == null && rep.BridgeCorridors.Count > 0)
            {
                var br = rep.BridgeCorridors[0];
                var isoSet = new HashSet<string>(br.IsolatedRoomIds, StringComparer.Ordinal);
                var safeIds = new List<string>();
                for (int i = 0; i < baselineList.Count; i++)
                    if (!isoSet.Contains(baselineList[i])) safeIds.Add(baselineList[i]);
                rep.RecommendedBypass =
                    PickBestBypassCandidate(br.IsolatedRoomIds, safeIds, br.ExitId, publicRoomMap, adj, true) ??
                    PickBestBypassCandidate(br.IsolatedRoomIds, safeIds, br.ExitId, publicRoomMap, adj, false);
            }

            int penalty =
                Math.Min(40, rep.ArticulationPoints.Count * 14) +
                Math.Min(30, rep.BridgeCorridors.Count * 8) +
                (rep.SingleEgressRisk ? 10 : 0);
            rep.ResilienceScore = Math.Max(0, Math.Min(100, 100 - penalty));
            rep.ResilienceGrade = rep.ResilienceScore >= 90 ? "A" : rep.ResilienceScore >= 75 ? "B" : rep.ResilienceScore >= 60 ? "C" : rep.ResilienceScore >= 40 ? "D" : "F";
            return rep;
        }

        public static JsonNode LinkRedundantBypassCorridor(
            JsonNode doc,
            out string createdExitId,
            out string fromRoomId,
            out string toRoomId,
            out string bypassedChokeId,
            string targetChokeRoomId = "")
        {
            createdExitId = string.Empty;
            fromRoomId = string.Empty;
            toRoomId = string.Empty;
            bypassedChokeId = string.Empty;
            var bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            if (bp == null) return doc;
            var rep = AnalyzeStructuralResilience(bp);
            var rec = rep.RecommendedBypass;

            if (!string.IsNullOrWhiteSpace(targetChokeRoomId))
            {
                string trimmed = targetChokeRoomId.Trim();
                StudioStationArticulationPoint targetAp = null;
                for (int i = 0; i < rep.ArticulationPoints.Count; i++)
                {
                    if (string.Equals(rep.ArticulationPoints[i].RoomId, trimmed, StringComparison.Ordinal))
                    {
                        targetAp = rep.ArticulationPoints[i];
                        break;
                    }
                }
                if (targetAp != null)
                {
                    var allRoomSet = new HashSet<string>(StringComparer.Ordinal);
                    var publicRoomMap = new Dictionary<string, StationRoomInfo>(StringComparer.Ordinal);
                    for (int i = 0; i < bp.Rooms.Count; i++)
                    {
                        var r = bp.Rooms[i];
                        allRoomSet.Add(r.Id);
                        if (!string.Equals(r.Access, "restricted", StringComparison.Ordinal))
                            publicRoomMap[r.Id] = r;
                    }
                    var adj = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
                    foreach (var id in publicRoomMap.Keys) adj[id] = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < bp.Exits.Count; i++)
                    {
                        var ex = bp.Exits[i];
                        if (!string.IsNullOrWhiteSpace(ex.Lock)) continue;
                        string f = NormalizeRoomRef(ex.From, allRoomSet, bp.PackId);
                        string t = NormalizeRoomRef(ex.To, allRoomSet, bp.PackId);
                        if (string.IsNullOrEmpty(f) || string.IsNullOrEmpty(t) || string.Equals(f, t, StringComparison.Ordinal)) continue;
                        if (!publicRoomMap.ContainsKey(f) || !publicRoomMap.ContainsKey(t)) continue;
                        adj[f].Add(t);
                        adj[t].Add(f);
                    }
                    var isoSet = new HashSet<string>(targetAp.IsolatedRoomIds, StringComparer.Ordinal);
                    var safeVisited = new HashSet<string>(StringComparer.Ordinal);
                    var sq = new Queue<string>();
                    for (int i = 0; i < rep.EgressRoomIds.Count; i++)
                    {
                        string eid = rep.EgressRoomIds[i];
                        if (string.Equals(eid, targetAp.RoomId, StringComparison.Ordinal) || !publicRoomMap.ContainsKey(eid)) continue;
                        if (safeVisited.Add(eid)) sq.Enqueue(eid);
                    }
                    while (sq.Count > 0)
                    {
                        string cur = sq.Dequeue();
                        if (!adj.TryGetValue(cur, out var nbrs)) continue;
                        foreach (var nxt in nbrs)
                        {
                            if (string.Equals(nxt, targetAp.RoomId, StringComparison.Ordinal)) continue;
                            if (safeVisited.Add(nxt)) sq.Enqueue(nxt);
                        }
                    }
                    var safeIds = new List<string>();
                    foreach (var id in safeVisited)
                        if (!isoSet.Contains(id)) safeIds.Add(id);
                    safeIds.Sort(StringComparer.Ordinal);
                    var specific = PickBestBypassCandidate(targetAp.IsolatedRoomIds, safeIds, targetAp.RoomId, publicRoomMap, adj, true);
                    if (specific != null) rec = specific;
                }
            }

            if (rec == null) return doc;
            fromRoomId = rec.FromRoomId;
            toRoomId = rec.ToRoomId;
            bypassedChokeId = rec.TargetChokeId;
            return TacSimStationLayoutModel.AddExit(
                doc,
                rec.FromRoomId,
                rec.ToRoomId,
                out createdExitId,
                mode: "door",
                forwardName: "bypass corridor;bypass;service",
                reverseName: "bypass corridor;bypass;back");
        }
    }
}
