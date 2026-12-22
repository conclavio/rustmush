// Pure C# parity Ship Interior Reachability BFS, Bulkhead Hatch Symmetry Audit,
// Crew Provisions Endurance & Payload Ceiling Analyzer, and Immutable Repairs
// (parity with web ship-interior-audit.ts, Content Studio PR 35).
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioShipAsymmetricHatch
    {
        public string FromRoomId = string.Empty;
        public string ToRoomId = string.Empty;
    }

    public sealed class StudioShipInteriorAuditReport
    {
        public bool HasInterior;
        public string AirlockRoomId = string.Empty;
        public string StoreRoomId = string.Empty;
        public int WalkableRoomCount;
        public int ReachableWalkableCount;
        public int BayRoomCount;
        public int Berths;
        public int? BerthsSlotMax;
        public bool BerthsInSync = true;
        public double ProvisionsMassKg;
        public double? CrewEnduranceDays;
        public double PayloadCeilingKg;
        public double TotalAllocatedPayloadKg;
        public double PayloadMarginKg;
        public int ErrorCount;
        public int WarningCount;
        public int ReadinessScore = 100;
        public readonly List<string> UnreachableRoomIds = new List<string>();
        public readonly List<StudioShipAsymmetricHatch> AsymmetricHatches = new List<StudioShipAsymmetricHatch>();
        public readonly List<string> Findings = new List<string>();
    }

    public static class TacSimShipInteriorAuditModel
    {
        private static bool TryLocateUnitDef(JsonNode doc, out JsonNode def)
        {
            def = null;
            if (doc == null || !doc.IsObject) return false;
            var entries = doc["entries"].AsObject();
            if (entries == null) return false;
            foreach (var kv in entries)
            {
                if (kv.Value.IsObject && kv.Value.Str("kind", string.Empty) == "unit" && kv.Value["def"].IsObject)
                {
                    def = kv.Value["def"];
                    return true;
                }
            }
            return false;
        }

        private static bool BayAcceptsTag(JsonNode bay, string tag)
        {
            if (bay == null || !bay.IsObject) return false;
            var acc = bay["accepts"];
            if (acc.Kind == JsonKind.String) return string.Equals(acc.AsString(), tag, StringComparison.Ordinal);
            var arr = acc.AsArray();
            if (arr != null)
            {
                for (int i = 0; i < arr.Count; i++)
                {
                    if (arr[i].Kind == JsonKind.String && string.Equals(arr[i].AsString(), tag, StringComparison.Ordinal))
                        return true;
                }
            }
            return false;
        }

        private static string ExitDisplayName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            int idx = raw.IndexOf(';');
            return (idx >= 0 ? raw.Substring(0, idx) : raw).Trim();
        }

        private static List<string> ExitAliases(string raw)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(raw)) return list;
            string[] parts = raw.Split(';');
            for (int i = 1; i < parts.Length; i++)
            {
                string a = parts[i].Trim().ToLowerInvariant();
                if (!string.IsNullOrEmpty(a)) list.Add(a);
            }
            return list;
        }

        private static string CanonicalPairKey(string a, string b)
        {
            return string.CompareOrdinal(a, b) < 0 ? a + "|" + b : b + "|" + a;
        }

        private static void AddFinding(StudioShipInteriorAuditReport rep, bool isError, string code, string message)
        {
            rep.Findings.Add($"[{code}] {message}");
            if (isError) rep.ErrorCount++;
            else rep.WarningCount++;
        }

        public static StudioShipInteriorAuditReport Analyze(JsonNode doc)
        {
            var rep = new StudioShipInteriorAuditReport();
            if (!TryLocateUnitDef(doc, out JsonNode def)) return rep;

            var logistics = def["logistics"];
            var interior = def["interior"];

            rep.Berths = logistics.IsObject ? Math.Max(0, logistics.Int("berths", 0)) : 0;
            double occKg = logistics.IsObject ? Math.Max(0.0, logistics.Double("occupant_allowance_kg", 100.0)) : 100.0;
            rep.PayloadCeilingKg = logistics.IsObject ? Math.Max(0.0, logistics.Double("payload_ceiling_kg", 0.0)) : 0.0;

            double totalStowKg = 0.0;
            double provisionsVolL = 0.0;
            var stowage = logistics.IsObject ? logistics["stowage"].AsObject() : null;
            if (stowage != null)
            {
                foreach (var kv in stowage)
                {
                    var limits = kv.Value["limits"];
                    double mass = limits.IsObject ? Math.Max(0.0, limits.Double("si.mass_kg", 0.0)) : 0.0;
                    double vol = limits.IsObject ? Math.Max(0.0, limits.Double("si.volume_l", 0.0)) : 0.0;
                    totalStowKg += mass;
                    if (string.Equals(kv.Key, "provisions", StringComparison.Ordinal) || BayAcceptsTag(kv.Value, "stow.provisions"))
                    {
                        rep.ProvisionsMassKg += mass;
                        provisionsVolL += vol;
                    }
                }
            }
            rep.TotalAllocatedPayloadKg = Math.Round(totalStowKg + rep.Berths * occKg, MidpointRounding.AwayFromZero);
            rep.PayloadMarginKg = rep.PayloadCeilingKg > 0 ? rep.PayloadCeilingKg - rep.TotalAllocatedPayloadKg : 0.0;
            if (rep.PayloadCeilingKg > 0 && rep.PayloadMarginKg < 0)
                AddFinding(rep, true, "PAYLOAD_OVER_CEILING", "Allocated stowage + crew mass exceeds payload_ceiling_kg.");

            if (rep.Berths > 0 && rep.ProvisionsMassKg > 0)
            {
                double massDays = rep.ProvisionsMassKg / (rep.Berths * TacSimShipLogisticsRailAuditModel.ProvisionsKgPerCrewDay);
                double days = provisionsVolL > 0.0 ? Math.Min(massDays, provisionsVolL / (rep.Berths * TacSimShipLogisticsRailAuditModel.ProvisionsLPerCrewDay)) : massDays;
                rep.CrewEnduranceDays = Math.Round(days, 1, MidpointRounding.AwayFromZero);
            }

            if (!interior.IsObject)
            {
                rep.ReadinessScore = rep.Findings.Count == 0 ? 100 : 75;
                return rep;
            }

            rep.HasInterior = true;
            rep.AirlockRoomId = interior.Str("space", string.Empty);
            rep.StoreRoomId = interior.Str("store", string.Empty);

            var bSlot = interior["berths_slot"];
            string berthsSlotId = bSlot.IsObject ? bSlot.Str("id", "berths") : "berths";
            if (bSlot.IsObject && bSlot.ContainsKey("maximum_items") && !bSlot["maximum_items"].IsNull)
                rep.BerthsSlotMax = bSlot.Int("maximum_items", 0);
            rep.BerthsInSync = !rep.BerthsSlotMax.HasValue || rep.BerthsSlotMax.Value == rep.Berths;
            if (!rep.BerthsInSync)
                AddFinding(rep, true, "BERTH_SLOT_MISMATCH", $"logistics.berths ({rep.Berths}) != berths_slot.maximum_items ({rep.BerthsSlotMax}).");

            var roomKindById = new Dictionary<string, string>(StringComparer.Ordinal);
            var walkableIds = new List<string>();
            var bayRoomIds = new List<string>();
            var rooms = interior["rooms"].AsArray();
            if (rooms != null)
            {
                for (int i = 0; i < rooms.Count; i++)
                {
                    var r = rooms[i];
                    if (!r.IsObject) continue;
                    string id = r.Str("id", string.Empty);
                    if (string.IsNullOrEmpty(id)) continue;
                    string kind = r.Str("kind", "walkable");
                    roomKindById[id] = kind;
                    if (kind == "walkable") walkableIds.Add(id);
                    else if (kind == "bay") bayRoomIds.Add(id);
                }
            }
            rep.WalkableRoomCount = walkableIds.Count;
            rep.BayRoomCount = bayRoomIds.Count;

            if (!string.IsNullOrEmpty(rep.AirlockRoomId))
            {
                if (!roomKindById.TryGetValue(rep.AirlockRoomId, out string ak))
                    AddFinding(rep, true, "MISSING_AIRLOCK", $"Boarding airlock '{rep.AirlockRoomId}' is missing.");
                else if (ak != "walkable")
                    AddFinding(rep, true, "MISSING_AIRLOCK", $"Boarding airlock '{rep.AirlockRoomId}' is not a walkable room.");
            }
            if (!string.IsNullOrEmpty(rep.StoreRoomId))
            {
                if (!roomKindById.TryGetValue(rep.StoreRoomId, out string sk))
                    AddFinding(rep, true, "MISSING_STORE_ROOM", $"Stowage room '{rep.StoreRoomId}' is missing.");
                else if (sk != "store")
                    AddFinding(rep, true, "INVALID_STORE_ROOM", $"Stowage room '{rep.StoreRoomId}' must have kind 'store'.");
            }

            var adj = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var directed = new HashSet<string>(StringComparer.Ordinal);
            var unorderedPairs = new HashSet<string>(StringComparer.Ordinal);
            var leavingAliases = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var edges = new List<(string from, string to, bool bidirectional)>();

            void AddEdge(string src, string dst)
            {
                directed.Add(src + "->" + dst);
                if (!adj.TryGetValue(src, out var list)) { list = new List<string>(); adj[src] = list; }
                list.Add(dst);
            }

            var exits = interior["exits"].AsArray();
            if (exits != null)
            {
                for (int i = 0; i < exits.Count; i++)
                {
                    var ex = exits[i];
                    if (!ex.IsObject) continue;
                    string f = ex.Str("from", string.Empty);
                    string t = ex.Str("to", string.Empty);
                    if (string.IsNullOrEmpty(f) || string.IsNullOrEmpty(t)) continue;

                    if (string.Equals(f, t, StringComparison.Ordinal))
                    {
                        AddFinding(rep, true, "EXIT_SELF_LOOP", $"Exit '{f}' -> '{t}' joins a room to itself.");
                        continue;
                    }

                    bool fWalk = roomKindById.TryGetValue(f, out string fk) && fk == "walkable";
                    bool tWalk = roomKindById.TryGetValue(t, out string tk) && tk == "walkable";
                    if (!fWalk || !tWalk)
                    {
                        AddFinding(rep, true, "EXIT_TOUCHES_NON_WALKABLE", $"Exit '{f}' -> '{t}' must connect two walkable rooms.");
                    }

                    string pairKey = CanonicalPairKey(f, t);
                    if (!unorderedPairs.Add(pairKey))
                    {
                        AddFinding(rep, true, "DUPLICATE_EXIT_PAIR", $"Multiple exits join '{f}' and '{t}'; encode both directions in one exit with two names.");
                    }

                    var namesArr = ex["names"].AsArray();
                    var names = new List<string>();
                    if (namesArr != null)
                    {
                        for (int j = 0; j < namesArr.Count; j++)
                        {
                            if (namesArr[j].Kind == JsonKind.String) names.Add(namesArr[j].AsString());
                        }
                    }

                    string fwdDisp = names.Count > 0 ? ExitDisplayName(names[0]) : string.Empty;
                    string revDisp = names.Count > 1 ? ExitDisplayName(names[1]) : string.Empty;
                    bool hasTwoValidNames = names.Count == 2 && !string.IsNullOrEmpty(fwdDisp) && !string.IsNullOrEmpty(revDisp);

                    if (names.Count > 2 || (names.Count > 0 && string.IsNullOrEmpty(fwdDisp)))
                    {
                        AddFinding(rep, true, "EXIT_INVALID_NAMES", $"Exit '{f}' -> '{t}' must carry two non-empty exit names (found {names.Count}).");
                    }

                    // Canonical Rust InteriorExitDef: names[0] leaves from -> to, names[1] leaves to -> from.
                    AddEdge(f, t);
                    if (hasTwoValidNames) AddEdge(t, f);
                    edges.Add((f, t, hasTwoValidNames));

                    for (int side = 0; side < 2; side++)
                    {
                        if (side >= names.Count) continue;
                        string srcRoom = side == 0 ? f : t;
                        if (!leavingAliases.TryGetValue(srcRoom, out var seen))
                        {
                            seen = new HashSet<string>(StringComparer.Ordinal);
                            leavingAliases[srcRoom] = seen;
                        }
                        var aliases = ExitAliases(names[side]);
                        for (int a = 0; a < aliases.Count; a++)
                        {
                            if (!seen.Add(aliases[a]))
                                AddFinding(rep, true, "DUPLICATE_EXIT_ALIAS", $"Exit alias '{aliases[a]}' leaves '{srcRoom}' more than once.");
                        }
                    }
                }
            }

            string startId = !string.IsNullOrEmpty(rep.AirlockRoomId) && roomKindById.TryGetValue(rep.AirlockRoomId, out string skind) && skind == "walkable"
                ? rep.AirlockRoomId
                : (walkableIds.Count > 0 ? walkableIds[0] : string.Empty);

            var visited = new HashSet<string>(StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(startId))
            {
                var q = new Queue<string>();
                q.Enqueue(startId);
                visited.Add(startId);
                while (q.Count > 0)
                {
                    string cur = q.Dequeue();
                    if (!adj.TryGetValue(cur, out var nexts)) continue;
                    for (int i = 0; i < nexts.Count; i++)
                        if (visited.Add(nexts[i])) q.Enqueue(nexts[i]);
                }
            }

            for (int i = 0; i < walkableIds.Count; i++)
                if (!visited.Contains(walkableIds[i])) rep.UnreachableRoomIds.Add(walkableIds[i]);
            rep.ReachableWalkableCount = rep.WalkableRoomCount - rep.UnreachableRoomIds.Count;
            if (rep.UnreachableRoomIds.Count > 0)
                AddFinding(rep, true, "UNREACHABLE_COMPARTMENT", $"Unreachable: {string.Join(", ", rep.UnreachableRoomIds)}.");

            for (int i = 0; i < edges.Count; i++)
            {
                if (!edges[i].bidirectional &&
                    !string.Equals(edges[i].from, edges[i].to, StringComparison.Ordinal) &&
                    !directed.Contains(edges[i].to + "->" + edges[i].from))
                {
                    rep.AsymmetricHatches.Add(new StudioShipAsymmetricHatch { FromRoomId = edges[i].from, ToRoomId = edges[i].to });
                    AddFinding(rep, true, "ONE_WAY_HATCH", $"Hatch {edges[i].from} -> {edges[i].to} lacks a return exit name.");
                }
            }

            var gauges = interior["gauges"].AsObject();
            if (gauges != null)
            {
                foreach (var kv in gauges)
                {
                    if (stowage == null || !stowage.ContainsKey(kv.Key))
                        AddFinding(rep, true, "GAUGE_UNKNOWN_STOWAGE", $"Interior gauge '{kv.Key}' names no logistics.stowage compartment.");
                    var gRooms = kv.Value.AsArray();
                    if (gRooms != null)
                    {
                        for (int i = 0; i < gRooms.Count; i++)
                        {
                            string rId = gRooms[i].Kind == JsonKind.String ? gRooms[i].AsString() : string.Empty;
                            if (!roomKindById.TryGetValue(rId, out string rKind) || rKind != "walkable")
                                AddFinding(rep, true, "GAUGE_NON_WALKABLE_ROOM", $"Interior gauge '{kv.Key}' is mounted in non-walkable room '{rId}'.");
                        }
                    }
                }
            }

            var bays = interior["bays"].AsArray();
            var namedBays = new HashSet<string>(StringComparer.Ordinal);
            if (bays != null)
            {
                if (bays.Count > 2)
                    AddFinding(rep, true, "BAY_INVALID_CONFIG", $"Interior declares {bays.Count} vehicle bays (max 2).");
                for (int i = 0; i < bays.Count; i++)
                {
                    var bay = bays[i];
                    if (!bay.IsObject) continue;
                    string bRoom = bay.Str("room", string.Empty);
                    if (!roomKindById.TryGetValue(bRoom, out string bKind) || bKind != "bay")
                        AddFinding(rep, true, "BAY_INVALID_CONFIG", $"Vehicle bay '{bRoom}' names no room with kind 'bay'.");
                    else if (!namedBays.Add(bRoom))
                        AddFinding(rep, true, "BAY_INVALID_CONFIG", $"Vehicle bay room '{bRoom}' is declared more than once.");

                    var slot = bay["slot"];
                    int maxItems = slot.IsObject ? slot.Int("maximum_items", 0) : 0;
                    string slotId = slot.IsObject ? slot.Str("id", string.Empty) : string.Empty;
                    if (maxItems < 1 || maxItems > 4)
                        AddFinding(rep, true, "BAY_INVALID_CONFIG", $"Vehicle bay '{bRoom}' maximum_items ({maxItems}) must be in 1..4.");
                    if (!string.IsNullOrEmpty(slotId) && string.Equals(slotId, berthsSlotId, StringComparison.Ordinal))
                        AddFinding(rep, true, "BAY_INVALID_CONFIG", $"Vehicle bay '{bRoom}' slot id '{slotId}' collides with berths_slot.");

                    var egress = bay["egress"];
                    long xCm = egress.IsObject ? egress.Long("x_cm", 0L) : 0L;
                    long yCm = egress.IsObject ? egress.Long("y_cm", 0L) : 0L;
                    int hMdeg = egress.IsObject ? egress.Int("heading_mdeg", 0) : 0;
                    if (Math.Abs(xCm) > 10_000L || Math.Abs(yCm) > 10_000L || hMdeg < 0 || hMdeg >= 360_000)
                        AddFinding(rep, true, "BAY_INVALID_CONFIG", $"Vehicle bay '{bRoom}' egress pose exceeds hull bounds.");
                }
            }
            for (int i = 0; i < bayRoomIds.Count; i++)
            {
                if (!namedBays.Contains(bayRoomIds[i]))
                    AddFinding(rep, true, "BAY_INVALID_CONFIG", $"Vehicle bay room '{bayRoomIds[i]}' has no matching entry in interior.bays.");
            }

            rep.ReadinessScore = Math.Max(0, Math.Min(100, 100 - rep.ErrorCount * 18 - rep.WarningCount * 8));
            return rep;
        }

        private static bool UpsertCanonicalExit(JsonNode exits, string fromRoomId, string toRoomId)
        {
            for (int i = 0; i < exits.Count; i++)
            {
                var ex = exits[i];
                if (!ex.IsObject) continue;
                string f = ex.Str("from", string.Empty);
                string t = ex.Str("to", string.Empty);
                if ((f == fromRoomId && t == toRoomId) || (f == toRoomId && t == fromRoomId))
                {
                    var nArr = ex["names"].AsArray();
                    string raw0 = nArr != null && nArr.Count > 0 && nArr[0].Kind == JsonKind.String ? nArr[0].AsString() : string.Empty;
                    string raw1 = nArr != null && nArr.Count > 1 && nArr[1].Kind == JsonKind.String ? nArr[1].AsString() : string.Empty;
                    string fwd = !string.IsNullOrEmpty(ExitDisplayName(raw0)) ? raw0 : t;
                    string rev = !string.IsNullOrEmpty(ExitDisplayName(raw1)) ? raw1 : f;
                    if (nArr != null && nArr.Count == 2 && raw0 == fwd && raw1 == rev)
                        return false;
                    var names = JsonNode.NewArray();
                    names.Add(JsonNode.FromString(fwd));
                    names.Add(JsonNode.FromString(rev));
                    ex["names"] = names;
                    return true;
                }
            }
            var item = JsonNode.NewObject();
            item["from"] = JsonNode.FromString(fromRoomId);
            item["to"] = JsonNode.FromString(toRoomId);
            var pair = JsonNode.NewArray();
            pair.Add(JsonNode.FromString(toRoomId));
            pair.Add(JsonNode.FromString(fromRoomId));
            item["names"] = pair;
            exits.Add(item);
            return true;
        }

        public static JsonNode RepairReturnHatch(JsonNode doc, string fromRoomId, string toRoomId)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(fromRoomId) || string.IsNullOrEmpty(toRoomId) || fromRoomId == toRoomId)
                return doc;
            var next = doc.Clone();
            if (!TryLocateUnitDef(next, out JsonNode def) || !def["interior"].IsObject) return doc;
            var interior = def["interior"];
            if (!interior["exits"].IsArray) interior["exits"] = JsonNode.NewArray();
            UpsertCanonicalExit(interior["exits"], fromRoomId, toRoomId);
            return next;
        }

        public static JsonNode ConnectCompartments(JsonNode doc, string roomA, string roomB)
        {
            return RepairReturnHatch(doc, roomA, roomB);
        }

        public static JsonNode SyncBerthSlotCapacity(JsonNode doc)
        {
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            if (!TryLocateUnitDef(next, out JsonNode def) || !def["logistics"].IsObject || !def["interior"].IsObject)
                return doc;
            int berths = Math.Max(1, def["logistics"].Int("berths", 1));
            if (!def["interior"]["berths_slot"].IsObject)
            {
                var slot = JsonNode.NewObject();
                slot["id"] = JsonNode.FromString("berths");
                def["interior"]["berths_slot"] = slot;
            }
            def["interior"]["berths_slot"]["maximum_items"] = JsonNode.FromLong(berths);
            return next;
        }

        public static JsonNode HealShipInterior(JsonNode doc, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            if (!TryLocateUnitDef(next, out JsonNode def) || !def["interior"].IsObject) return doc;
            var interior = def["interior"];
            var logistics = def["logistics"];

            int changes = 0;
            if (logistics.IsObject && interior["berths_slot"].IsObject)
            {
                int berths = Math.Max(1, logistics.Int("berths", 1));
                if (interior["berths_slot"].Int("maximum_items", -1) != berths)
                {
                    interior["berths_slot"]["maximum_items"] = JsonNode.FromLong(berths);
                    changes++;
                }
            }

            var walkableSet = new HashSet<string>(StringComparer.Ordinal);
            var walkableList = new List<string>();
            var rooms = interior["rooms"].AsArray();
            if (rooms != null)
            {
                for (int i = 0; i < rooms.Count; i++)
                {
                    if (!rooms[i].IsObject) continue;
                    string id = rooms[i].Str("id", string.Empty);
                    if (!string.IsNullOrEmpty(id) && rooms[i].Str("kind", "walkable") == "walkable")
                    {
                        walkableSet.Add(id);
                        walkableList.Add(id);
                    }
                }
            }

            string airlock = interior.Str("space", string.Empty);
            string anchor = walkableSet.Contains(airlock) ? airlock : (walkableList.Count > 0 ? walkableList[0] : string.Empty);
            if (!string.IsNullOrEmpty(anchor) && (string.IsNullOrEmpty(airlock) || !walkableSet.Contains(airlock)))
            {
                interior["space"] = JsonNode.FromString(anchor);
                changes++;
            }

            var pairOrder = new List<string>();
            var merged = new Dictionary<string, (string from, string to, string fwd, string rev)>(StringComparer.Ordinal);
            var rawExits = interior["exits"].AsArray();
            bool exitsChanged = false;
            if (rawExits != null)
            {
                for (int i = 0; i < rawExits.Count; i++)
                {
                    var ex = rawExits[i];
                    if (!ex.IsObject) { changes++; exitsChanged = true; continue; }
                    string f = ex.Str("from", string.Empty);
                    string t = ex.Str("to", string.Empty);
                    if (string.IsNullOrEmpty(f) || string.IsNullOrEmpty(t) || f == t || !walkableSet.Contains(f) || !walkableSet.Contains(t))
                    {
                        changes++;
                        exitsChanged = true;
                        continue;
                    }
                    var nArr = ex["names"].AsArray();
                    string raw0 = nArr != null && nArr.Count > 0 && nArr[0].Kind == JsonKind.String ? nArr[0].AsString() : string.Empty;
                    string raw1 = nArr != null && nArr.Count > 1 && nArr[1].Kind == JsonKind.String ? nArr[1].AsString() : string.Empty;
                    string fwd = !string.IsNullOrEmpty(ExitDisplayName(raw0)) ? raw0 : string.Empty;
                    string rev = !string.IsNullOrEmpty(ExitDisplayName(raw1)) ? raw1 : string.Empty;

                    string key = CanonicalPairKey(f, t);
                    if (merged.TryGetValue(key, out var existing))
                    {
                        changes++;
                        exitsChanged = true;
                        if (existing.from == t && existing.to == f && string.IsNullOrEmpty(existing.rev) && !string.IsNullOrEmpty(fwd))
                            merged[key] = (existing.from, existing.to, existing.fwd, fwd);
                        else if (existing.from == f && existing.to == t && string.IsNullOrEmpty(existing.rev) && !string.IsNullOrEmpty(rev))
                            merged[key] = (existing.from, existing.to, existing.fwd, rev);
                        continue;
                    }
                    if (nArr == null || nArr.Count != 2 || string.IsNullOrEmpty(fwd) || string.IsNullOrEmpty(rev))
                    {
                        changes++;
                        exitsChanged = true;
                    }
                    pairOrder.Add(key);
                    merged[key] = (f, t, fwd, rev);
                }
            }

            var rebuilt = JsonNode.NewArray();
            var adj = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            void LinkUndirected(string u, string v)
            {
                if (!adj.TryGetValue(u, out var a)) { a = new List<string>(); adj[u] = a; }
                a.Add(v);
                if (!adj.TryGetValue(v, out var b)) { b = new List<string>(); adj[v] = b; }
                b.Add(u);
            }
            for (int i = 0; i < pairOrder.Count; i++)
            {
                var item = merged[pairOrder[i]];
                var obj = JsonNode.NewObject();
                obj["from"] = JsonNode.FromString(item.from);
                obj["to"] = JsonNode.FromString(item.to);
                var names = JsonNode.NewArray();
                names.Add(JsonNode.FromString(string.IsNullOrEmpty(item.fwd) ? item.to : item.fwd));
                names.Add(JsonNode.FromString(string.IsNullOrEmpty(item.rev) ? item.from : item.rev));
                obj["names"] = names;
                rebuilt.Add(obj);
                LinkUndirected(item.from, item.to);
            }

            if (!string.IsNullOrEmpty(anchor))
            {
                var visited = new HashSet<string>(StringComparer.Ordinal);
                void ExploreFrom(string start)
                {
                    visited.Add(start);
                    var q = new Queue<string>();
                    q.Enqueue(start);
                    while (q.Count > 0)
                    {
                        string cur = q.Dequeue();
                        if (!adj.TryGetValue(cur, out var nexts)) continue;
                        for (int idx = 0; idx < nexts.Count; idx++)
                            if (visited.Add(nexts[idx])) q.Enqueue(nexts[idx]);
                    }
                }
                ExploreFrom(anchor);
                for (int i = 0; i < walkableList.Count; i++)
                {
                    string rId = walkableList[i];
                    if (!visited.Contains(rId))
                    {
                        var obj = JsonNode.NewObject();
                        obj["from"] = JsonNode.FromString(anchor);
                        obj["to"] = JsonNode.FromString(rId);
                        var names = JsonNode.NewArray();
                        names.Add(JsonNode.FromString(rId));
                        names.Add(JsonNode.FromString(anchor));
                        obj["names"] = names;
                        rebuilt.Add(obj);
                        LinkUndirected(anchor, rId);
                        ExploreFrom(rId);
                        changes++;
                        exitsChanged = true;
                    }
                }
            }
            if (exitsChanged)
                interior["exits"] = rebuilt;

            var gauges = interior["gauges"].AsObject();
            var stowage = logistics.IsObject ? logistics["stowage"].AsObject() : null;
            if (gauges != null)
            {
                var gaugeKeys = new List<string>(gauges.Keys);
                for (int k = 0; k < gaugeKeys.Count; k++)
                {
                    string gKey = gaugeKeys[k];
                    if (stowage == null || !stowage.ContainsKey(gKey))
                    {
                        gauges.Remove(gKey);
                        changes++;
                        continue;
                    }
                    var arr = gauges[gKey].AsArray();
                    if (arr != null)
                    {
                        var kept = JsonNode.NewArray();
                        int keptCount = 0;
                        for (int i = 0; i < arr.Count; i++)
                        {
                            string rId = arr[i].Kind == JsonKind.String ? arr[i].AsString() : string.Empty;
                            if (walkableSet.Contains(rId))
                            {
                                kept.Add(JsonNode.FromString(rId));
                                keptCount++;
                            }
                        }
                        if (keptCount != arr.Count)
                        {
                            gauges[gKey] = kept;
                            changes++;
                        }
                    }
                }
            }

            fixedCount = changes;
            return changes > 0 ? next : doc;
        }

        public sealed class StudioShipInteriorResilienceReport
        {
            public StudioShipInteriorAuditReport Audit = new StudioShipInteriorAuditReport();
            public bool HasInterior;
            public int MaxHopsFromAirlock;
            public double AvgHopsFromAirlock;
            public string FarthestRoomId = string.Empty;
            public readonly List<string> ChokePointRoomIds = new List<string>();
            public readonly List<string> DeadEndRoomIds = new List<string>();
            public int StoreRoomIssueCount;
            public int BayConfigIssueCount;
            public int GaugeIssueCount;
            public int AliasCollisionCount;
            public bool PayloadOverCeiling;
            public int ResilienceScore = 100;
            public string ResilienceGrade = "A";
            public bool NeedsHealing;
        }

        public sealed class StudioShipInteriorFullHealResult
        {
            public bool Healed;
            public int BaseFixes;
            public bool PayloadCeilingRaised;
            public int StoreRoomFixed;
            public int AliasesFixed;
            public int BaysFixed;
            public int TotalFixes;
            public int ScoreBefore = 100;
            public int ScoreAfter = 100;
            public string Summary = string.Empty;
        }

        private static string GradeForResilience(int score)
        {
            if (score >= 90) return "A";
            if (score >= 75) return "B";
            if (score >= 60) return "C";
            if (score >= 40) return "D";
            return "F";
        }

        private static string ExtractFindingCode(string formatted)
        {
            if (string.IsNullOrEmpty(formatted) || formatted[0] != '[') return string.Empty;
            int close = formatted.IndexOf(']');
            return close > 1 ? formatted.Substring(1, close - 1) : string.Empty;
        }

        public static StudioShipInteriorResilienceReport AnalyzeResilience(JsonNode doc)
        {
            var audit = Analyze(doc);
            var rep = new StudioShipInteriorResilienceReport
            {
                Audit = audit,
                HasInterior = audit.HasInterior,
                PayloadOverCeiling = audit.PayloadCeilingKg > 0 && audit.PayloadMarginKg < 0,
            };

            for (int i = 0; i < audit.Findings.Count; i++)
            {
                string code = ExtractFindingCode(audit.Findings[i]);
                if (code == "MISSING_STORE_ROOM" || code == "INVALID_STORE_ROOM") rep.StoreRoomIssueCount++;
                else if (code == "BAY_INVALID_CONFIG") rep.BayConfigIssueCount++;
                else if (code == "GAUGE_UNKNOWN_STOWAGE" || code == "GAUGE_NON_WALKABLE_ROOM") rep.GaugeIssueCount++;
                else if (code == "DUPLICATE_EXIT_ALIAS") rep.AliasCollisionCount++;
            }

            if (!audit.HasInterior)
            {
                rep.ResilienceScore = rep.PayloadOverCeiling ? 70 : 100;
                rep.ResilienceGrade = GradeForResilience(rep.ResilienceScore);
                rep.NeedsHealing = rep.PayloadOverCeiling;
                return rep;
            }

            if (!TryLocateUnitDef(doc, out JsonNode def) || !def["interior"].IsObject) return rep;
            var interior = def["interior"];

            var walkableIds = new List<string>();
            var walkableSet = new HashSet<string>(StringComparer.Ordinal);
            var rooms = interior["rooms"].AsArray();
            if (rooms != null)
            {
                for (int i = 0; i < rooms.Count; i++)
                {
                    if (!rooms[i].IsObject) continue;
                    string id = rooms[i].Str("id", string.Empty);
                    if (!string.IsNullOrEmpty(id) && rooms[i].Str("kind", "walkable") == "walkable" && walkableSet.Add(id))
                        walkableIds.Add(id);
                }
            }

            string startId = !string.IsNullOrEmpty(audit.AirlockRoomId) && walkableSet.Contains(audit.AirlockRoomId)
                ? audit.AirlockRoomId
                : (walkableIds.Count > 0 ? walkableIds[0] : string.Empty);

            var directedAdj = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var undirectedAdj = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            void AddDir(string u, string v)
            {
                if (!directedAdj.TryGetValue(u, out var s)) { s = new HashSet<string>(StringComparer.Ordinal); directedAdj[u] = s; }
                s.Add(v);
            }
            void AddUndir(string u, string v)
            {
                if (!undirectedAdj.TryGetValue(u, out var a)) { a = new HashSet<string>(StringComparer.Ordinal); undirectedAdj[u] = a; }
                a.Add(v);
                if (!undirectedAdj.TryGetValue(v, out var b)) { b = new HashSet<string>(StringComparer.Ordinal); undirectedAdj[v] = b; }
                b.Add(u);
            }

            var exits = interior["exits"].AsArray();
            if (exits != null)
            {
                for (int i = 0; i < exits.Count; i++)
                {
                    var ex = exits[i];
                    if (!ex.IsObject) continue;
                    string f = ex.Str("from", string.Empty);
                    string t = ex.Str("to", string.Empty);
                    if (string.IsNullOrEmpty(f) || string.IsNullOrEmpty(t) || f == t || !walkableSet.Contains(f) || !walkableSet.Contains(t))
                        continue;
                    var namesArr = ex["names"].AsArray();
                    var names = new List<string>();
                    if (namesArr != null)
                    {
                        for (int j = 0; j < namesArr.Count; j++)
                            if (namesArr[j].Kind == JsonKind.String) names.Add(namesArr[j].AsString());
                    }
                    string fwdDisp = names.Count > 0 ? ExitDisplayName(names[0]) : string.Empty;
                    string revDisp = names.Count > 1 ? ExitDisplayName(names[1]) : string.Empty;
                    bool hasTwoValidNames = names.Count == 2 && !string.IsNullOrEmpty(fwdDisp) && !string.IsNullOrEmpty(revDisp);
                    AddDir(f, t);
                    if (hasTwoValidNames) AddDir(t, f);
                    AddUndir(f, t);
                }
            }

            var dist = new Dictionary<string, int>(StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(startId))
            {
                dist[startId] = 0;
                var q = new Queue<string>();
                q.Enqueue(startId);
                while (q.Count > 0)
                {
                    string cur = q.Dequeue();
                    int curD = dist[cur];
                    if (!directedAdj.TryGetValue(cur, out var nextSet)) continue;
                    var nexts = new List<string>(nextSet);
                    nexts.Sort(StringComparer.Ordinal);
                    for (int i = 0; i < nexts.Count; i++)
                    {
                        if (!dist.ContainsKey(nexts[i]))
                        {
                            dist[nexts[i]] = curD + 1;
                            q.Enqueue(nexts[i]);
                        }
                    }
                }
            }

            var reachableSorted = new List<string>(dist.Keys);
            reachableSorted.Sort(StringComparer.Ordinal);
            int sumHops = 0;
            int nonStartCount = 0;
            for (int i = 0; i < reachableSorted.Count; i++)
            {
                string rid = reachableSorted[i];
                int d = dist[rid];
                if (rid != startId)
                {
                    sumHops += d;
                    nonStartCount++;
                }
                if (d > rep.MaxHopsFromAirlock)
                {
                    rep.MaxHopsFromAirlock = d;
                    rep.FarthestRoomId = rid;
                }
            }
            rep.AvgHopsFromAirlock = nonStartCount > 0
                ? Math.Round((double)sumHops / nonStartCount, 1, MidpointRounding.AwayFromZero)
                : 0.0;

            var reachableSet = new HashSet<string>(reachableSorted, StringComparer.Ordinal);
            if (reachableSorted.Count >= 2)
            {
                for (int i = 0; i < reachableSorted.Count; i++)
                {
                    string rid = reachableSorted[i];
                    int deg = 0;
                    if (undirectedAdj.TryGetValue(rid, out var nbs))
                    {
                        foreach (string nb in nbs)
                            if (reachableSet.Contains(nb)) deg++;
                    }
                    if (deg <= 1) rep.DeadEndRoomIds.Add(rid);
                }
            }

            if (reachableSorted.Count >= 3)
            {
                for (int i = 0; i < reachableSorted.Count; i++)
                {
                    string removed = reachableSorted[i];
                    string seed = reachableSorted[0] == removed ? reachableSorted[1] : reachableSorted[0];
                    var seen = new HashSet<string>(StringComparer.Ordinal) { seed };
                    var q = new Queue<string>();
                    q.Enqueue(seed);
                    while (q.Count > 0)
                    {
                        string cur = q.Dequeue();
                        if (!undirectedAdj.TryGetValue(cur, out var nbs)) continue;
                        foreach (string nb in nbs)
                        {
                            if (nb != removed && reachableSet.Contains(nb) && seen.Add(nb))
                                q.Enqueue(nb);
                        }
                    }
                    if (seen.Count < reachableSorted.Count - 1)
                        rep.ChokePointRoomIds.Add(removed);
                }
            }

            int penalty = Math.Min(72, audit.ErrorCount * 16) + Math.Min(28, audit.WarningCount * 7);
            rep.ResilienceScore = Math.Max(0, Math.Min(100, 100 - penalty));
            rep.ResilienceGrade = GradeForResilience(rep.ResilienceScore);
            rep.NeedsHealing = audit.ErrorCount > 0 || audit.WarningCount > 0;
            return rep;
        }

        public static JsonNode HealInteriorFull(JsonNode doc, out StudioShipInteriorFullHealResult result)
        {
            var before = AnalyzeResilience(doc);
            result = new StudioShipInteriorFullHealResult
            {
                ScoreBefore = before.ResilienceScore,
                ScoreAfter = before.ResilienceScore,
                Summary = "Ship interior topology, bays, gauges, and payload ceiling are already optimal.",
            };
            if (!before.NeedsHealing || doc == null || !doc.IsObject) return doc;

            // Stage 1: canonical base interior healer.
            var afterBase = HealShipInterior(doc, out int baseFixes);
            result.BaseFixes = baseFixes;
            var next = baseFixes > 0 ? afterBase.Clone() : doc.Clone();
            if (!TryLocateUnitDef(next, out JsonNode def)) return doc;

            // Stage 2: raise payload_ceiling_kg when allocated stowage + crew exceeds ceiling.
            var logistics = def["logistics"];
            if (logistics.IsObject)
            {
                var postBaseAudit = Analyze(next);
                if (postBaseAudit.PayloadCeilingKg > 0 && postBaseAudit.TotalAllocatedPayloadKg > postBaseAudit.PayloadCeilingKg)
                {
                    logistics["payload_ceiling_kg"] = JsonNode.FromLong((long)Math.Round(postBaseAudit.TotalAllocatedPayloadKg, MidpointRounding.AwayFromZero));
                    result.PayloadCeilingRaised = true;
                }
            }

            var interior = def["interior"];
            if (interior.IsObject)
            {
                if (!interior["rooms"].IsArray) interior["rooms"] = JsonNode.NewArray();
                var rooms = interior["rooms"].AsArray();
                var roomKindById = new Dictionary<string, string>(StringComparer.Ordinal);
                var bayRoomIds = new List<string>();
                string firstStoreRoomId = string.Empty;

                for (int i = 0; i < rooms.Count; i++)
                {
                    if (!rooms[i].IsObject) continue;
                    string id = rooms[i].Str("id", string.Empty);
                    if (string.IsNullOrEmpty(id)) continue;
                    string kind = rooms[i].Str("kind", "walkable");
                    roomKindById[id] = kind;
                    if (kind == "store" && string.IsNullOrEmpty(firstStoreRoomId)) firstStoreRoomId = id;
                    if (kind == "bay") bayRoomIds.Add(id);
                }

                // Stage 3: repair MISSING_STORE_ROOM / INVALID_STORE_ROOM.
                string storeId = interior.Str("store", string.Empty);
                if (!string.IsNullOrEmpty(storeId))
                {
                    if (!roomKindById.TryGetValue(storeId, out string existingKind))
                    {
                        if (!string.IsNullOrEmpty(firstStoreRoomId))
                        {
                            interior["store"] = JsonNode.FromString(firstStoreRoomId);
                        }
                        else
                        {
                            var stRoom = JsonNode.NewObject();
                            stRoom["id"] = JsonNode.FromString(storeId);
                            stRoom["name"] = JsonNode.FromString("Cargo Hold");
                            stRoom["kind"] = JsonNode.FromString("store");
                            rooms.Add(stRoom);
                            roomKindById[storeId] = "store";
                            firstStoreRoomId = storeId;
                        }
                        result.StoreRoomFixed++;
                    }
                    else if (existingKind != "store")
                    {
                        if (!string.IsNullOrEmpty(firstStoreRoomId))
                        {
                            interior["store"] = JsonNode.FromString(firstStoreRoomId);
                        }
                        else
                        {
                            string newStoreId = "stowage";
                            int suffix = 2;
                            while (roomKindById.ContainsKey(newStoreId))
                                newStoreId = $"cargo_hold_{suffix++}";
                            var stRoom = JsonNode.NewObject();
                            stRoom["id"] = JsonNode.FromString(newStoreId);
                            stRoom["name"] = JsonNode.FromString("Cargo Hold");
                            stRoom["kind"] = JsonNode.FromString("store");
                            rooms.Add(stRoom);
                            roomKindById[newStoreId] = "store";
                            firstStoreRoomId = newStoreId;
                            interior["store"] = JsonNode.FromString(newStoreId);
                        }
                        result.StoreRoomFixed++;
                    }
                }

                // Stage 4: deduplicate colliding exit aliases leaving the same room.
                var exits = interior["exits"].AsArray();
                if (exits != null)
                {
                    var leavingAliases = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
                    for (int i = 0; i < exits.Count; i++)
                    {
                        var ex = exits[i];
                        if (!ex.IsObject) continue;
                        string from = ex.Str("from", string.Empty);
                        string to = ex.Str("to", string.Empty);
                        var names = ex["names"].AsArray();
                        if (names == null) continue;
                        for (int side = 0; side < 2; side++)
                        {
                            string srcRoom = side == 0 ? from : to;
                            if (string.IsNullOrEmpty(srcRoom) || side >= names.Count || names[side].Kind != JsonKind.String)
                                continue;
                            string rawName = names[side].AsString();
                            string[] parts = rawName.Split(';');
                            if (parts.Length <= 1) continue;
                            string display = parts[0];
                            if (!leavingAliases.TryGetValue(srcRoom, out var seen))
                            {
                                seen = new HashSet<string>(StringComparer.Ordinal);
                                leavingAliases[srcRoom] = seen;
                            }
                            var keptAliases = new List<string>();
                            bool sideChanged = false;
                            for (int p = 1; p < parts.Length; p++)
                            {
                                string trimmed = parts[p].Trim();
                                string norm = trimmed.ToLowerInvariant();
                                if (string.IsNullOrEmpty(norm))
                                {
                                    sideChanged = true;
                                    continue;
                                }
                                if (!seen.Add(norm))
                                {
                                    sideChanged = true;
                                    result.AliasesFixed++;
                                    continue;
                                }
                                keptAliases.Add(trimmed);
                            }
                            if (sideChanged)
                            {
                                string rebuiltName = keptAliases.Count > 0 ? display + ";" + string.Join(";", keptAliases) : display;
                                names[side] = JsonNode.FromString(rebuiltName);
                            }
                        }
                    }
                }

                // Stage 5: repair BAY_INVALID_CONFIG.
                var berthsSlot = interior["berths_slot"];
                string berthsSlotId = berthsSlot.IsObject ? berthsSlot.Str("id", "berths") : "berths";
                var rawBays = interior["bays"].AsArray();
                var nextBays = JsonNode.NewArray();
                var usedBayRooms = new HashSet<string>(StringComparer.Ordinal);
                var usedSlotIds = new HashSet<string>(StringComparer.Ordinal) { berthsSlotId };

                string AllocSlotId(string bayRoomId)
                {
                    string candidate = bayRoomId + "_slot";
                    if (usedSlotIds.Add(candidate)) return candidate;
                    int idx = 1;
                    while (!usedSlotIds.Add($"bay_slot_{idx}")) idx++;
                    return $"bay_slot_{idx}";
                }

                if (rawBays != null)
                {
                    for (int i = 0; i < rawBays.Count; i++)
                    {
                        var bay = rawBays[i];
                        if (!bay.IsObject || nextBays.Count >= 2)
                        {
                            result.BaysFixed++;
                            continue;
                        }
                        string bayRoomId = bay.Str("room", string.Empty);
                        if (string.IsNullOrEmpty(bayRoomId) ||
                            !roomKindById.TryGetValue(bayRoomId, out string bKind) ||
                            bKind != "bay" ||
                            !usedBayRooms.Add(bayRoomId))
                        {
                            result.BaysFixed++;
                            continue;
                        }

                        var slot = bay["slot"];
                        if (!slot.IsObject)
                        {
                            var newSlot = JsonNode.NewObject();
                            newSlot["id"] = JsonNode.FromString(AllocSlotId(bayRoomId));
                            newSlot["maximum_items"] = JsonNode.FromLong(1L);
                            bay["slot"] = newSlot;
                            result.BaysFixed++;
                        }
                        else
                        {
                            int curMax = slot.Int("maximum_items", 0);
                            if (curMax < 1 || curMax > 4)
                            {
                                slot["maximum_items"] = JsonNode.FromLong(curMax < 1 ? 1L : 4L);
                                result.BaysFixed++;
                            }
                            string curId = slot.Str("id", string.Empty).Trim();
                            if (string.IsNullOrEmpty(curId) || !usedSlotIds.Add(curId))
                            {
                                slot["id"] = JsonNode.FromString(AllocSlotId(bayRoomId));
                                result.BaysFixed++;
                            }
                        }

                        var egress = bay["egress"];
                        if (!egress.IsObject)
                        {
                            var newEg = JsonNode.NewObject();
                            newEg["x_cm"] = JsonNode.FromLong(0L);
                            newEg["y_cm"] = JsonNode.FromLong(0L);
                            newEg["heading_mdeg"] = JsonNode.FromLong(0L);
                            bay["egress"] = newEg;
                            result.BaysFixed++;
                        }
                        else
                        {
                            long xCm = egress.Long("x_cm", 0L);
                            if (xCm < -10_000L || xCm > 10_000L)
                            {
                                egress["x_cm"] = JsonNode.FromLong(Math.Max(-10_000L, Math.Min(10_000L, xCm)));
                                result.BaysFixed++;
                            }
                            long yCm = egress.Long("y_cm", 0L);
                            if (yCm < -10_000L || yCm > 10_000L)
                            {
                                egress["y_cm"] = JsonNode.FromLong(Math.Max(-10_000L, Math.Min(10_000L, yCm)));
                                result.BaysFixed++;
                            }
                            int hMdeg = egress.Int("heading_mdeg", 0);
                            if (hMdeg < 0 || hMdeg >= 360_000)
                            {
                                int wrapped = ((hMdeg % 360_000) + 360_000) % 360_000;
                                egress["heading_mdeg"] = JsonNode.FromLong(wrapped);
                                result.BaysFixed++;
                            }
                        }
                        nextBays.Add(bay);
                    }
                }

                for (int i = 0; i < bayRoomIds.Count; i++)
                {
                    string bayRoomId = bayRoomIds[i];
                    if (usedBayRooms.Contains(bayRoomId)) continue;
                    if (nextBays.Count < 2)
                    {
                        var bayObj = JsonNode.NewObject();
                        bayObj["room"] = JsonNode.FromString(bayRoomId);
                        var slotObj = JsonNode.NewObject();
                        slotObj["id"] = JsonNode.FromString(AllocSlotId(bayRoomId));
                        slotObj["maximum_items"] = JsonNode.FromLong(1L);
                        bayObj["slot"] = slotObj;
                        var egObj = JsonNode.NewObject();
                        egObj["x_cm"] = JsonNode.FromLong(0L);
                        egObj["y_cm"] = JsonNode.FromLong(0L);
                        egObj["heading_mdeg"] = JsonNode.FromLong(0L);
                        bayObj["egress"] = egObj;
                        nextBays.Add(bayObj);
                        usedBayRooms.Add(bayRoomId);
                        result.BaysFixed++;
                    }
                }

                if (result.BaysFixed > 0)
                    interior["bays"] = nextBays;
            }

            result.TotalFixes =
                result.BaseFixes +
                (result.PayloadCeilingRaised ? 1 : 0) +
                result.StoreRoomFixed +
                result.AliasesFixed +
                result.BaysFixed;

            if (result.TotalFixes == 0)
            {
                result.Summary = "No automated ship interior repairs were applicable.";
                return doc;
            }

            var after = AnalyzeResilience(next);
            var summaryParts = new List<string>();
            if (result.BaseFixes > 0) summaryParts.Add($"{result.BaseFixes} hatch/gauge/berth fix(es)");
            if (result.PayloadCeilingRaised) summaryParts.Add("payload ceiling raised");
            if (result.StoreRoomFixed > 0) summaryParts.Add($"{result.StoreRoomFixed} store room(s) fixed");
            if (result.AliasesFixed > 0) summaryParts.Add($"{result.AliasesFixed} duplicate alias(es) removed");
            if (result.BaysFixed > 0) summaryParts.Add($"{result.BaysFixed} vehicle bay config(s) repaired");

            result.Healed = true;
            result.ScoreAfter = after.ResilienceScore;
            result.Summary = $"Healed ship interior ({result.TotalFixes} fix(es): {string.Join(", ", summaryParts)}) — resilience {before.ResilienceScore}% -> {after.ResilienceScore}%.";
            return next;
        }
    }
}
