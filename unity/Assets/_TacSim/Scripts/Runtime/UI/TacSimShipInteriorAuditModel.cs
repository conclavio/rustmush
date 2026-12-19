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

            // Shipped market/goods.json provisions ration: 4 kg and 10 L per crew-day.
            if (rep.Berths > 0 && rep.ProvisionsMassKg > 0)
            {
                double massDays = rep.ProvisionsMassKg / (rep.Berths * 4.0);
                double days = provisionsVolL > 0.0 ? Math.Min(massDays, provisionsVolL / (rep.Berths * 10.0)) : massDays;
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
                AddFinding(rep, false, "BERTH_SLOT_MISMATCH", $"logistics.berths ({rep.Berths}) != berths_slot.maximum_items ({rep.BerthsSlotMax}).");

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
                    AddFinding(rep, false, "MISSING_STORE_ROOM", $"Stowage room '{rep.StoreRoomId}' is missing.");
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
                    AddFinding(rep, false, "ONE_WAY_HATCH", $"Hatch {edges[i].from} -> {edges[i].to} lacks a return exit name.");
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
    }
}
