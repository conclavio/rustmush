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
        public int Berths;
        public int? BerthsSlotMax;
        public bool BerthsInSync = true;
        public double ProvisionsMassKg;
        public double? CrewEnduranceDays;
        public double PayloadCeilingKg;
        public double TotalAllocatedPayloadKg;
        public double PayloadMarginKg;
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
            var stowage = logistics.IsObject ? logistics["stowage"].AsObject() : null;
            if (stowage != null)
            {
                foreach (var kv in stowage)
                {
                    var limits = kv.Value["limits"];
                    double mass = limits.IsObject ? Math.Max(0.0, limits.Double("si.mass_kg", 0.0)) : 0.0;
                    totalStowKg += mass;
                    if (string.Equals(kv.Key, "provisions", StringComparison.Ordinal))
                        rep.ProvisionsMassKg = mass;
                }
            }
            rep.TotalAllocatedPayloadKg = Math.Round(totalStowKg + rep.Berths * occKg);
            rep.PayloadMarginKg = rep.PayloadCeilingKg > 0 ? rep.PayloadCeilingKg - rep.TotalAllocatedPayloadKg : 0.0;
            if (rep.PayloadCeilingKg > 0 && rep.PayloadMarginKg < 0)
                rep.Findings.Add("[PAYLOAD_OVER_CEILING] Allocated stowage + crew mass exceeds payload_ceiling_kg.");

            if (rep.Berths > 0 && rep.ProvisionsMassKg > 0)
                rep.CrewEnduranceDays = Math.Round(rep.ProvisionsMassKg / (rep.Berths * 2.0), 1);

            if (!interior.IsObject)
            {
                rep.ReadinessScore = rep.Findings.Count == 0 ? 100 : 75;
                return rep;
            }

            rep.HasInterior = true;
            rep.AirlockRoomId = interior.Str("space", string.Empty);
            rep.StoreRoomId = interior.Str("store", string.Empty);

            var bSlot = interior["berths_slot"];
            if (bSlot.IsObject && bSlot.ContainsKey("maximum_items") && !bSlot["maximum_items"].IsNull)
                rep.BerthsSlotMax = bSlot.Int("maximum_items", 0);
            rep.BerthsInSync = !rep.BerthsSlotMax.HasValue || rep.BerthsSlotMax.Value == rep.Berths;
            if (!rep.BerthsInSync)
                rep.Findings.Add($"[BERTH_SLOT_MISMATCH] logistics.berths ({rep.Berths}) != berths_slot.maximum_items ({rep.BerthsSlotMax}).");

            var roomIds = new HashSet<string>(StringComparer.Ordinal);
            var walkableIds = new List<string>();
            var rooms = interior["rooms"].AsArray();
            if (rooms != null)
            {
                for (int i = 0; i < rooms.Count; i++)
                {
                    var r = rooms[i];
                    if (!r.IsObject) continue;
                    string id = r.Str("id", string.Empty);
                    if (string.IsNullOrEmpty(id)) continue;
                    roomIds.Add(id);
                    if (r.Str("kind", "walkable") == "walkable") walkableIds.Add(id);
                }
            }
            rep.WalkableRoomCount = walkableIds.Count;

            if (!string.IsNullOrEmpty(rep.AirlockRoomId) && !roomIds.Contains(rep.AirlockRoomId))
                rep.Findings.Add($"[MISSING_AIRLOCK] Boarding airlock '{rep.AirlockRoomId}' is missing.");
            if (!string.IsNullOrEmpty(rep.StoreRoomId) && !roomIds.Contains(rep.StoreRoomId))
                rep.Findings.Add($"[MISSING_STORE_ROOM] Stowage room '{rep.StoreRoomId}' is missing.");

            var adj = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var directed = new HashSet<string>(StringComparer.Ordinal);
            var edges = new List<(string from, string to)>();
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
                    edges.Add((f, t));
                    directed.Add(f + "->" + t);
                    if (!adj.TryGetValue(f, out var list)) { list = new List<string>(); adj[f] = list; }
                    list.Add(t);
                }
            }

            string startId = !string.IsNullOrEmpty(rep.AirlockRoomId) && roomIds.Contains(rep.AirlockRoomId)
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
                rep.Findings.Add($"[UNREACHABLE_COMPARTMENT] Unreachable: {string.Join(", ", rep.UnreachableRoomIds)}.");

            for (int i = 0; i < edges.Count; i++)
            {
                if (!string.Equals(edges[i].from, edges[i].to, StringComparison.Ordinal) &&
                    !directed.Contains(edges[i].to + "->" + edges[i].from))
                {
                    rep.AsymmetricHatches.Add(new StudioShipAsymmetricHatch { FromRoomId = edges[i].from, ToRoomId = edges[i].to });
                    rep.Findings.Add($"[ONE_WAY_HATCH] Hatch {edges[i].from} -> {edges[i].to} lacks a return hatch.");
                }
            }

            int errCount = (rep.UnreachableRoomIds.Count > 0 ? 1 : 0) + (rep.PayloadCeilingKg > 0 && rep.PayloadMarginKg < 0 ? 1 : 0);
            int warnCount = Math.Max(0, rep.Findings.Count - errCount);
            rep.ReadinessScore = Math.Max(0, Math.Min(100, 100 - errCount * 18 - warnCount * 8));
            return rep;
        }

        public static JsonNode RepairReturnHatch(JsonNode doc, string fromRoomId, string toRoomId)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(fromRoomId) || string.IsNullOrEmpty(toRoomId))
                return doc;
            var next = doc.Clone();
            if (!TryLocateUnitDef(next, out JsonNode def) || !def["interior"].IsObject) return doc;
            var interior = def["interior"];
            if (!interior["exits"].IsArray) interior["exits"] = JsonNode.NewArray();
            var exits = interior["exits"];
            for (int i = 0; i < exits.Count; i++)
            {
                if (exits[i].Str("from", string.Empty) == toRoomId && exits[i].Str("to", string.Empty) == fromRoomId)
                    return next;
            }
            var item = JsonNode.NewObject();
            item["from"] = JsonNode.FromString(toRoomId);
            item["to"] = JsonNode.FromString(fromRoomId);
            var names = JsonNode.NewArray();
            names.Add(JsonNode.FromString(fromRoomId));
            item["names"] = names;
            exits.Add(item);
            return next;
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
    }
}
