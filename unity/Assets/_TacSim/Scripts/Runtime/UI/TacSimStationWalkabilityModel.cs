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
                    curDoc = TacSimStationAutoLayoutModel.AutoArrangeDeck(curDoc, deckIdx, out int moved, 0f, 5f);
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
    }
}
