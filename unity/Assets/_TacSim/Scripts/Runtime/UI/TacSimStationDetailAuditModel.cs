// Unity Content Studio Station Room Detail (`atlas:detail:<kw>`) Coverage Auditor
// & 1-Click Starter Detail Seeder — parity with web/src/lib/content/station-detail-audit.ts (PR 42).
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioStationDetailFinding
    {
        public string Severity = "warning";
        public string Code = string.Empty;
        public string RoomId = string.Empty;
        public string RoomName = string.Empty;
        public int DeckIndex = 1;
        public string Message = string.Empty;
    }

    public sealed class StudioStationRoomDetailMetric
    {
        public string RoomId = string.Empty;
        public string RoomName = string.Empty;
        public int DeckIndex = 1;
        public int DetailCount;
        public int ProseWordCount;
        public int StorefrontCount;
        public string Tier = "empty"; // "rich" | "standard" | "sparse" | "empty"
    }

    public sealed class StudioStationDetailAuditReport
    {
        public int TotalRooms;
        public int RoomsWithDetails;
        public int EmptyRoomCount;
        public int TotalDetails;
        public double AvgDetailsPerRoom;
        public int CoveragePct = 100;
        public int DetailScore = 100;
        public readonly List<StudioStationRoomDetailMetric> Rooms = new List<StudioStationRoomDetailMetric>();
        public readonly List<StudioStationDetailFinding> Findings = new List<StudioStationDetailFinding>();
    }

    public static class TacSimStationDetailAuditModel
    {
        public static StudioStationDetailAuditReport Audit(StationBlueprint blueprint)
        {
            var rep = new StudioStationDetailAuditReport();
            if (blueprint == null || blueprint.Rooms.Count == 0) return rep;

            string prefix = !string.IsNullOrEmpty(blueprint.PackId) ? blueprint.PackId + "." : string.Empty;
            var shopsByRoom = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            for (int i = 0; i < blueprint.Items.Count; i++)
            {
                var it = blueprint.Items[i];
                string rmKey = !string.IsNullOrEmpty(prefix) && it.Room.StartsWith(prefix, StringComparison.Ordinal)
                    ? it.Room.Substring(prefix.Length)
                    : it.Room;
                if (!shopsByRoom.TryGetValue(rmKey, out List<string> list))
                {
                    list = new List<string>();
                    shopsByRoom[rmKey] = list;
                }
                list.Add(it.Name);
            }

            int errors = 0;
            int warnings = 0;

            for (int i = 0; i < blueprint.Rooms.Count; i++)
            {
                var rm = blueprint.Rooms[i];
                int dCount = rm.Details != null ? rm.Details.Count : 0;
                rep.TotalDetails += dCount;
                if (dCount > 0) rep.RoomsWithDetails++;

                if (string.IsNullOrWhiteSpace(rm.Desc) || string.IsNullOrWhiteSpace(rm.ShortDesc))
                {
                    errors++;
                    rep.Findings.Add(new StudioStationDetailFinding
                    {
                        Severity = "error",
                        Code = "MISSING_ROOM_PROSE",
                        RoomId = rm.Id,
                        RoomName = rm.Name,
                        DeckIndex = rm.FloorIndex,
                        Message = $"{rm.Name} is missing room description or short_desc.",
                    });
                }

                if (dCount == 0)
                {
                    warnings++;
                    rep.Findings.Add(new StudioStationDetailFinding
                    {
                        Severity = "warning",
                        Code = "EMPTY_ROOM_DETAILS",
                        RoomId = rm.Id,
                        RoomName = rm.Name,
                        DeckIndex = rm.FloorIndex,
                        Message = $"{rm.Name} has zero examine details.",
                    });
                    if (shopsByRoom.TryGetValue(rm.Id, out List<string> shops) && shops.Count > 0)
                    {
                        warnings++;
                        rep.Findings.Add(new StudioStationDetailFinding
                        {
                            Severity = "warning",
                            Code = "STOREFRONT_MISSING_DETAIL",
                            RoomId = rm.Id,
                            RoomName = rm.Name,
                            DeckIndex = rm.FloorIndex,
                            Message = $"{rm.Name} hosts storefront(s) ({string.Join(", ", shops)}) with no examine counter detail.",
                        });
                    }
                }
                else
                {
                    var seen = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (var kv in rm.Details)
                    {
                        if (string.IsNullOrWhiteSpace(kv.Key))
                        {
                            errors++;
                            rep.Findings.Add(new StudioStationDetailFinding
                            {
                                Severity = "error",
                                Code = "EMPTY_DETAIL_KEYWORD",
                                RoomId = rm.Id,
                                RoomName = rm.Name,
                                DeckIndex = rm.FloorIndex,
                                Message = $"{rm.Name} contains a blank examine detail keyword.",
                            });
                        }
                        string trimmed = (kv.Value ?? string.Empty).Trim();
                        int byteLen = System.Text.Encoding.UTF8.GetByteCount(trimmed);
                        if (byteLen > TacSimStationLayoutModel.MaxAtlasTextBytes)
                        {
                            errors++;
                            rep.Findings.Add(new StudioStationDetailFinding
                            {
                                Severity = "error",
                                Code = "DETAIL_TOO_LONG",
                                RoomId = rm.Id,
                                RoomName = rm.Name,
                                DeckIndex = rm.FloorIndex,
                                Message = $"{rm.Name} detail '{kv.Key}' exceeds mush-atlas limit ({byteLen}/{TacSimStationLayoutModel.MaxAtlasTextBytes} bytes).",
                            });
                        }
                        else if (trimmed.Length < 20)
                        {
                            warnings++;
                            rep.Findings.Add(new StudioStationDetailFinding
                            {
                                Severity = "warning",
                                Code = "SHORT_DETAIL_PROSE",
                                RoomId = rm.Id,
                                RoomName = rm.Name,
                                DeckIndex = rm.FloorIndex,
                                Message = $"{rm.Name} detail '{kv.Key}' is only {trimmed.Length} chars.",
                            });
                        }
                        string norm = trimmed.ToLowerInvariant();
                        if (norm.Length >= 12)
                        {
                            if (seen.TryGetValue(norm, out string prior))
                            {
                                warnings++;
                                rep.Findings.Add(new StudioStationDetailFinding
                                {
                                    Severity = "warning",
                                    Code = "DUPLICATE_DETAIL_PROSE",
                                    RoomId = rm.Id,
                                    RoomName = rm.Name,
                                    DeckIndex = rm.FloorIndex,
                                    Message = $"{rm.Name} details '{kv.Key}' and '{prior}' share identical prose.",
                                });
                            }
                            else
                            {
                                seen[norm] = kv.Key;
                            }
                        }
                    }
                }
                string tier = dCount >= 3 ? "rich" : dCount == 2 ? "standard" : dCount == 1 ? "sparse" : "empty";
                int wordCount = string.IsNullOrWhiteSpace(rm.Desc)
                    ? 0
                    : rm.Desc.Trim().Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Length;
                int sfCount = shopsByRoom.TryGetValue(rm.Id, out List<string> sfList) ? sfList.Count : 0;
                rep.Rooms.Add(new StudioStationRoomDetailMetric
                {
                    RoomId = rm.Id,
                    RoomName = rm.Name,
                    DeckIndex = rm.FloorIndex,
                    DetailCount = dCount,
                    ProseWordCount = wordCount,
                    StorefrontCount = sfCount,
                    Tier = tier,
                });
            }

            rep.TotalRooms = blueprint.Rooms.Count;
            rep.EmptyRoomCount = rep.TotalRooms - rep.RoomsWithDetails;
            rep.CoveragePct = (int)Math.Round((rep.RoomsWithDetails * 100.0) / rep.TotalRooms, MidpointRounding.AwayFromZero);
            rep.AvgDetailsPerRoom = Math.Round((double)rep.TotalDetails / rep.TotalRooms, 1, MidpointRounding.AwayFromZero);
            rep.DetailScore = Math.Max(0, 100 - errors * 15 - warnings * 6);
            return rep;
        }

        public static JsonNode SeedMissingDetails(JsonNode doc, StationBlueprint blueprint, out int seededRooms, out int addedDetails)
        {
            seededRooms = 0;
            addedDetails = 0;
            if (doc == null || !doc.IsObject || blueprint == null) return doc;
            var next = doc.Clone();
            var entries = next["entries"];
            if (!entries.IsObject) return next;

            string prefix = !string.IsNullOrEmpty(blueprint.PackId) ? blueprint.PackId + "." : string.Empty;
            var shopsByRoom = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            for (int i = 0; i < blueprint.Items.Count; i++)
            {
                var it = blueprint.Items[i];
                string rmKey = !string.IsNullOrEmpty(prefix) && it.Room.StartsWith(prefix, StringComparison.Ordinal)
                    ? it.Room.Substring(prefix.Length)
                    : it.Room;
                if (!shopsByRoom.TryGetValue(rmKey, out List<string> list))
                {
                    list = new List<string>();
                    shopsByRoom[rmKey] = list;
                }
                list.Add(it.Name);
            }

            for (int i = 0; i < blueprint.Rooms.Count; i++)
            {
                var rm = blueprint.Rooms[i];
                if (rm.Details != null && rm.Details.Count > 0) continue;
                var entry = entries[rm.Id];
                if (!entry.IsObject || !entry["def"].IsObject) continue;
                var def = entry["def"];
                if (!def["details"].IsObject) def["details"] = JsonNode.NewObject();

                string hay = ((rm.Kind ?? string.Empty) + " " + (rm.Name ?? string.Empty)).ToLowerInvariant();
                string kw;
                string prose;
                if (hay.Contains("dock") || hay.Contains("berth") || hay.Contains("airlock"))
                {
                    kw = "berth manifest";
                    prose = $"Stamped cargo chits and arrival timestamps pinned beside the {rm.Name} pressure seal.";
                }
                else if (hay.Contains("yard") || hay.Contains("workshop") || hay.Contains("repair") || hay.Contains("engineering"))
                {
                    kw = "work bench";
                    prose = $"Heavy torque drivers, weld spools, and hull inspection tags racked along the {rm.Name} bulkhead.";
                }
                else if (hay.Contains("market") || hay.Contains("exchange") || hay.Contains("trade") || hay.Contains("concourse"))
                {
                    kw = "trade board";
                    prose = $"Chalked commodity bids and freight schedules mounted across the {rm.Name} gallery wall.";
                }
                else if (hay.Contains("bay"))
                {
                    kw = "berth manifest";
                    prose = $"Stamped cargo chits and arrival timestamps pinned beside the {rm.Name} pressure seal.";
                }
                else
                {
                    kw = "bulkhead plaque";
                    prose = $"Bolted station deck plate listing pressure ratings and wayfinding arrows for {rm.Name}.";
                }
                def["details"][kw] = JsonNode.FromString(prose);
                addedDetails++;

                if (shopsByRoom.TryGetValue(rm.Id, out List<string> shops) && shops.Count > 0)
                {
                    def["details"]["storefront counter"] = JsonNode.FromString(
                        $"Brass-edged ledger counter serving {string.Join(", ", shops)} with posted berth tariffs and stock chits.");
                    addedDetails++;
                }

                seededRooms++;
            }

            return seededRooms > 0 ? next : doc;
        }
    }
}
