// Relay Coverage <-> Station Room Cross-Checker & 1-Click Sync (PR 58).
// Unity parity with web/src/lib/content/relay-coverage-audit.ts.
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioRelayCoverageFinding
    {
        public string Severity = "warning";
        public string Code = string.Empty;
        public string NodeId = string.Empty;
        public string PackId = string.Empty;
        public string RoomId = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioRelayStationCoverageRow
    {
        public string StationPackId = string.Empty;
        public string NodeId = string.Empty;
        public int CoveredCount;
        public int TotalRooms;
        public int CoveragePct = 100;
        public readonly List<string> UncoveredRoomIds = new List<string>();
    }

    public sealed class StudioRelayCoverageAuditReport
    {
        public int NodeCount;
        public int TotalCoverageRefs;
        public int AuditedStationCount;
        public int UncoveredRoomCount;
        public int OrphanRefCount;
        public int DuplicateRefCount;
        public int ErrorCount;
        public int WarningCount;
        public int CoverageScore = 100;
        public readonly List<StudioRelayStationCoverageRow> Stations = new List<StudioRelayStationCoverageRow>();
        public readonly List<StudioRelayCoverageFinding> Findings = new List<StudioRelayCoverageFinding>();
    }

    public static class TacSimRelayCoverageAuditModel
    {
        private static string RoomKey(string pack, string entry) => pack + "::" + entry;

        public static StudioRelayCoverageAuditReport Audit(
            JsonNode relayDef,
            IReadOnlyList<StudioStationEntry> stationsCatalog = null)
        {
            var rep = new StudioRelayCoverageAuditReport();
            if (relayDef == null || !relayDef["nodes"].IsObject) return rep;

            var stationRoomsByPack = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var stationRoomSetByPack = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            if (stationsCatalog != null)
            {
                for (int i = 0; i < stationsCatalog.Count; i++)
                {
                    var st = stationsCatalog[i];
                    if (st == null || string.IsNullOrEmpty(st.PackId)) continue;
                    var list = new List<string>(st.Rooms.Count);
                    var set = new HashSet<string>(StringComparer.Ordinal);
                    for (int r = 0; r < st.Rooms.Count; r++)
                    {
                        string rid = st.Rooms[r].Id;
                        if (set.Add(rid)) list.Add(rid);
                    }
                    stationRoomsByPack[st.PackId] = list;
                    stationRoomSetByPack[st.PackId] = set;
                }
            }

            var globalSeen = new Dictionary<string, string>(StringComparer.Ordinal);
            var stationOwnerNode = new Dictionary<string, string>(StringComparer.Ordinal);
            var stationCoveredRooms = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

            foreach (var kv in relayDef["nodes"].AsObject())
            {
                string nodeId = kv.Key;
                var node = kv.Value;
                if (node == null || !node.IsObject) continue;
                rep.NodeCount++;

                var place = node["place"];
                string placePack = place.IsObject ? place.Str("pack", string.Empty).Trim() : string.Empty;
                string placeEntry = place.IsObject ? place.Str("entry", string.Empty).Trim() : string.Empty;
                var nodeCovered = new HashSet<string>(StringComparer.Ordinal);

                var coverage = node["coverage"].AsArray();
                if (coverage != null)
                {
                    for (int i = 0; i < coverage.Count; i++)
                    {
                        var r = coverage[i];
                        if (!r.IsObject) continue;
                        string pack = r.Str("pack", string.Empty).Trim();
                        string entry = r.Str("entry", string.Empty).Trim();
                        if (string.IsNullOrEmpty(pack) || string.IsNullOrEmpty(entry)) continue;
                        rep.TotalCoverageRefs++;

                        string key = RoomKey(pack, entry);
                        if (globalSeen.TryGetValue(key, out string prevOwner))
                        {
                            rep.DuplicateRefCount++;
                            AddFinding(rep, "warning", "DUPLICATE_COVERAGE_ROOM", nodeId, pack, entry,
                                prevOwner == nodeId
                                    ? $"Node \"{nodeId}\" lists \"{pack}/{entry}\" multiple times in coverage."
                                    : $"Room \"{pack}/{entry}\" is covered by both \"{prevOwner}\" and \"{nodeId}\".");
                        }
                        else
                        {
                            globalSeen[key] = nodeId;
                        }

                        nodeCovered.Add(key);

                        if (stationRoomSetByPack.TryGetValue(pack, out var validSet))
                        {
                            if (!validSet.Contains(entry))
                            {
                                rep.OrphanRefCount++;
                                AddFinding(rep, "error", "ORPHAN_COVERAGE_ROOM", nodeId, pack, entry,
                                    $"Node \"{nodeId}\" coverage references missing room \"{entry}\" in {pack}.");
                            }
                            else
                            {
                                if (!stationOwnerNode.ContainsKey(pack)) stationOwnerNode[pack] = nodeId;
                                if (!stationCoveredRooms.TryGetValue(pack, out var set))
                                {
                                    set = new HashSet<string>(StringComparer.Ordinal);
                                    stationCoveredRooms[pack] = set;
                                }
                                set.Add(entry);
                            }
                        }
                    }
                }

                if (!string.IsNullOrEmpty(placePack) && !string.IsNullOrEmpty(placeEntry))
                {
                    if (stationRoomSetByPack.TryGetValue(placePack, out var validPlace) && !validPlace.Contains(placeEntry))
                    {
                        rep.OrphanRefCount++;
                        AddFinding(rep, "error", "ORPHAN_NODE_PLACE", nodeId, placePack, placeEntry,
                            $"Node \"{nodeId}\" relay place \"{placeEntry}\" does not exist in {placePack}.");
                    }
                    else if (!nodeCovered.Contains(RoomKey(placePack, placeEntry)))
                    {
                        AddFinding(rep, "warning", "PLACE_NOT_IN_COVERAGE", nodeId, placePack, placeEntry,
                            $"Node \"{nodeId}\" host room \"{placePack}/{placeEntry}\" is missing from coverage.");
                    }
                }
            }

            foreach (var kv in stationOwnerNode)
            {
                string packId = kv.Key;
                string ownerNode = kv.Value;
                var allRooms = stationRoomsByPack[packId];
                var covered = stationCoveredRooms[packId];
                var row = new StudioRelayStationCoverageRow
                {
                    StationPackId = packId,
                    NodeId = ownerNode,
                    TotalRooms = allRooms.Count,
                };
                for (int i = 0; i < allRooms.Count; i++)
                {
                    string rid = allRooms[i];
                    if (!covered.Contains(rid))
                    {
                        row.UncoveredRoomIds.Add(rid);
                        rep.UncoveredRoomCount++;
                        AddFinding(rep, "warning", "UNCOVERED_STATION_ROOM", ownerNode, packId, rid,
                            $"Station {packId} room \"{rid}\" is not covered by relay node \"{ownerNode}\".");
                    }
                }
                row.CoveredCount = allRooms.Count - row.UncoveredRoomIds.Count;
                row.CoveragePct = allRooms.Count > 0 ? (int)Math.Round(row.CoveredCount * 100.0 / allRooms.Count, MidpointRounding.AwayFromZero) : 100;
                rep.Stations.Add(row);
            }

            rep.Stations.Sort((a, b) => string.CompareOrdinal(a.StationPackId, b.StationPackId));
            rep.AuditedStationCount = rep.Stations.Count;
            rep.CoverageScore = Math.Max(0, 100 - rep.ErrorCount * 16 - rep.WarningCount * 6);
            return rep;
        }

        public static JsonNode SyncCoverage(
            JsonNode doc,
            IReadOnlyList<StudioStationEntry> stationsCatalog,
            out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc["entries"].IsObject) return doc;

            string netEntryId = string.Empty;
            foreach (var kv in doc["entries"].AsObject())
            {
                if (kv.Value.IsObject && kv.Value.Str("kind", string.Empty) == "relay_network" && kv.Value["def"].IsObject)
                {
                    netEntryId = kv.Key;
                    break;
                }
            }
            if (string.IsNullOrEmpty(netEntryId)) return doc;

            var cloned = doc.Clone();
            var relayDef = cloned["entries"][netEntryId]["def"];
            var nodesObj = relayDef["nodes"].AsObject();
            if (nodesObj == null) return doc;

            var stationRoomsByPack = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var stationRoomSetByPack = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            if (stationsCatalog != null)
            {
                for (int i = 0; i < stationsCatalog.Count; i++)
                {
                    var st = stationsCatalog[i];
                    if (st == null || string.IsNullOrEmpty(st.PackId)) continue;
                    var list = new List<string>(st.Rooms.Count);
                    var set = new HashSet<string>(StringComparer.Ordinal);
                    for (int r = 0; r < st.Rooms.Count; r++)
                    {
                        string rid = st.Rooms[r].Id;
                        if (set.Add(rid)) list.Add(rid);
                    }
                    stationRoomsByPack[st.PackId] = list;
                    stationRoomSetByPack[st.PackId] = set;
                }
            }

            int changes = 0;
            var globalOwned = new HashSet<string>(StringComparer.Ordinal);
            var stationOwnerNode = new Dictionary<string, string>(StringComparer.Ordinal);
            var stationCovered = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

            foreach (var kv in nodesObj)
            {
                string nodeId = kv.Key;
                var node = kv.Value;
                if (node == null || !node.IsObject) continue;
                var nodeObj = node.AsObject();
                var rawCov = node["coverage"].AsArray();
                var nextCov = JsonNode.NewArray();
                var localSeen = new HashSet<string>(StringComparer.Ordinal);

                if (rawCov != null)
                {
                    for (int i = 0; i < rawCov.Count; i++)
                    {
                        var r = rawCov[i];
                        if (!r.IsObject) { changes++; continue; }
                        string pack = r.Str("pack", string.Empty).Trim();
                        string entry = r.Str("entry", string.Empty).Trim();
                        if (string.IsNullOrEmpty(pack) || string.IsNullOrEmpty(entry)) { changes++; continue; }
                        string key = RoomKey(pack, entry);
                        if (globalOwned.Contains(key)) { changes++; continue; }
                        if (stationRoomSetByPack.TryGetValue(pack, out var validSet) && !validSet.Contains(entry))
                        {
                            changes++;
                            continue;
                        }
                        globalOwned.Add(key);
                        localSeen.Add(key);
                        var item = JsonNode.NewObject();
                        item.AsObject()["pack"] = JsonNode.FromString(pack);
                        item.AsObject()["entry"] = JsonNode.FromString(entry);
                        nextCov.AsArray().Add(item);

                        if (stationRoomSetByPack.ContainsKey(pack))
                        {
                            if (!stationOwnerNode.ContainsKey(pack)) stationOwnerNode[pack] = nodeId;
                            if (!stationCovered.TryGetValue(pack, out var set))
                            {
                                set = new HashSet<string>(StringComparer.Ordinal);
                                stationCovered[pack] = set;
                            }
                            set.Add(entry);
                        }
                    }
                }

                var place = node["place"];
                string placePack = place.IsObject ? place.Str("pack", string.Empty).Trim() : string.Empty;
                string placeEntry = place.IsObject ? place.Str("entry", string.Empty).Trim() : string.Empty;
                if (!string.IsNullOrEmpty(placePack) && !string.IsNullOrEmpty(placeEntry))
                {
                    bool validPlace = !stationRoomSetByPack.TryGetValue(placePack, out var pSet) || pSet.Contains(placeEntry);
                    string key = RoomKey(placePack, placeEntry);
                    if (validPlace && !localSeen.Contains(key) && !globalOwned.Contains(key))
                    {
                        var item = JsonNode.NewObject();
                        item.AsObject()["pack"] = JsonNode.FromString(placePack);
                        item.AsObject()["entry"] = JsonNode.FromString(placeEntry);
                        nextCov.AsArray().Add(item);
                        globalOwned.Add(key);
                        localSeen.Add(key);
                        if (stationRoomSetByPack.ContainsKey(placePack))
                        {
                            if (!stationOwnerNode.ContainsKey(placePack)) stationOwnerNode[placePack] = nodeId;
                            if (!stationCovered.TryGetValue(placePack, out var set))
                            {
                                set = new HashSet<string>(StringComparer.Ordinal);
                                stationCovered[placePack] = set;
                            }
                            set.Add(placeEntry);
                        }
                        changes++;
                    }
                }

                nodeObj["coverage"] = nextCov;
            }

            foreach (var kv in stationOwnerNode)
            {
                string packId = kv.Key;
                string ownerNodeId = kv.Value;
                if (!nodesObj.TryGetValue(ownerNodeId, out var ownerNode)) continue;
                var covArr = ownerNode["coverage"].AsArray();
                if (covArr == null) continue;
                var allRooms = stationRoomsByPack[packId];
                var covered = stationCovered[packId];
                for (int i = 0; i < allRooms.Count; i++)
                {
                    string rid = allRooms[i];
                    string key = RoomKey(packId, rid);
                    if (!covered.Contains(rid) && !globalOwned.Contains(key))
                    {
                        var item = JsonNode.NewObject();
                        item.AsObject()["pack"] = JsonNode.FromString(packId);
                        item.AsObject()["entry"] = JsonNode.FromString(rid);
                        covArr.Add(item);
                        covered.Add(rid);
                        globalOwned.Add(key);
                        changes++;
                    }
                }
            }

            fixedCount = changes;
            return changes > 0 ? cloned : doc;
        }

        private static void AddFinding(
            StudioRelayCoverageAuditReport rep,
            string sev,
            string code,
            string nodeId,
            string packId,
            string roomId,
            string msg)
        {
            rep.Findings.Add(new StudioRelayCoverageFinding
            {
                Severity = sev,
                Code = code,
                NodeId = nodeId,
                PackId = packId,
                RoomId = roomId,
                Message = msg,
            });
            if (sev == "error") rep.ErrorCount++; else rep.WarningCount++;
        }
    }
}
