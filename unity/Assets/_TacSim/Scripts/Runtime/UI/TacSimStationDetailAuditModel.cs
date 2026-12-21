// Unity Content Studio Station Room Detail (`atlas:detail:<kw>`) Coverage Auditor
// & 1-Click Starter Detail Seeder — parity with web/src/lib/content/station-detail-audit.ts (PR 42 + PR 251).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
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

        public sealed class StudioStationDetailReadinessReport
        {
            public StudioStationDetailAuditReport Audit = new StudioStationDetailAuditReport();
            public int RichRoomCount;
            public int StandardRoomCount;
            public int SparseRoomCount;
            public int EmptyRoomCount;
            public int MissingRoomProseCount;
            public int EmptyKeywordCount;
            public int OverflowDetailCount;
            public int ShortProseCount;
            public int IntraRoomDuplicateCount;
            public int StorefrontDetailGapCount;
            public int CrossRoomDuplicateCount;
            public readonly List<string> CrossRoomDuplicateRoomIds = new List<string>();
            public int UniqueDetailProseCount;
            public double UniquenessPct = 100.0;
            public int ReadinessScore = 100;
            public string ReadinessGrade = "A";
            public bool NeedsHealing;
        }

        public sealed class StudioStationDetailHealResult
        {
            public bool Healed;
            public int RoomsTouched;
            public int RoomProseFilled;
            public int BlankKeywordsDropped;
            public int ShortDetailsExpanded;
            public int LongDetailsClamped;
            public int DuplicatesDifferentiated;
            public int EmptyRoomsSeeded;
            public int DetailsAdded;
            public int TotalFixes;
            public int ScoreBefore = 100;
            public int ScoreAfter = 100;
            public string Summary = string.Empty;
        }

        private static string GradeForScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 75) return "B";
            if (score >= 60) return "C";
            if (score >= 40) return "D";
            return "F";
        }

        private static int Utf8ByteCount(string text)
        {
            return string.IsNullOrEmpty(text) ? 0 : System.Text.Encoding.UTF8.GetByteCount(text);
        }

        private static string ClampUtf8WithEllipsis(string text, int maxBytes)
        {
            if (Utf8ByteCount(text) <= maxBytes) return text ?? string.Empty;
            int target = Math.Max(0, maxBytes - 3);
            int bytes = 0;
            int end = 0;
            for (int i = 0; i < text.Length;)
            {
                int step = (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) ? 2 : 1;
                int cb = System.Text.Encoding.UTF8.GetByteCount(text, i, step);
                if (bytes + cb > target) break;
                bytes += cb;
                i += step;
                end = i;
            }
            return text.Substring(0, end).TrimEnd() + "...";
        }

        private static void DefaultStarterDetail(StationRoomInfo rm, out string kw, out string prose)
        {
            string hay = ((rm.Kind ?? string.Empty) + " " + (rm.Name ?? string.Empty)).ToLowerInvariant();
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
                prose = $"Bolted station deck plate listing pressure ratings, emergency seals, and wayfinding arrows for {rm.Name}.";
            }
        }

        public static StudioStationDetailReadinessReport AnalyzeReadiness(StationBlueprint blueprint)
        {
            var audit = Audit(blueprint);
            var rep = new StudioStationDetailReadinessReport { Audit = audit };
            if (blueprint == null || blueprint.Rooms.Count == 0) return rep;

            for (int i = 0; i < audit.Rooms.Count; i++)
            {
                string tier = audit.Rooms[i].Tier;
                if (tier == "rich") rep.RichRoomCount++;
                else if (tier == "standard") rep.StandardRoomCount++;
                else if (tier == "sparse") rep.SparseRoomCount++;
                else rep.EmptyRoomCount++;
            }

            for (int i = 0; i < audit.Findings.Count; i++)
            {
                string code = audit.Findings[i].Code;
                if (code == "MISSING_ROOM_PROSE") rep.MissingRoomProseCount++;
                else if (code == "EMPTY_DETAIL_KEYWORD") rep.EmptyKeywordCount++;
                else if (code == "DETAIL_TOO_LONG") rep.OverflowDetailCount++;
                else if (code == "SHORT_DETAIL_PROSE") rep.ShortProseCount++;
                else if (code == "DUPLICATE_DETAIL_PROSE") rep.IntraRoomDuplicateCount++;
                else if (code == "STOREFRONT_MISSING_DETAIL") rep.StorefrontDetailGapCount++;
            }

            var roomsSorted = new List<StationRoomInfo>(blueprint.Rooms);
            roomsSorted.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));

            var firstSeenByProse = new Dictionary<string, string>(StringComparer.Ordinal);
            var distinctProse = new HashSet<string>(StringComparer.Ordinal);
            var crossDupRoomSet = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < roomsSorted.Count; i++)
            {
                var rm = roomsSorted[i];
                if (rm.Details == null || rm.Details.Count == 0) continue;
                var keys = new List<string>(rm.Details.Keys);
                keys.Sort(StringComparer.Ordinal);
                for (int k = 0; k < keys.Count; k++)
                {
                    string trimmed = (rm.Details[keys[k]] ?? string.Empty).Trim();
                    string norm = trimmed.ToLowerInvariant();
                    if (norm.Length > 0) distinctProse.Add(norm);
                    if (norm.Length >= 12)
                    {
                        if (!firstSeenByProse.TryGetValue(norm, out string firstRoom))
                        {
                            firstSeenByProse[norm] = rm.Id;
                        }
                        else if (firstRoom != rm.Id)
                        {
                            rep.CrossRoomDuplicateCount++;
                            crossDupRoomSet.Add(rm.Id);
                        }
                    }
                }
            }

            rep.CrossRoomDuplicateRoomIds.AddRange(crossDupRoomSet);
            rep.CrossRoomDuplicateRoomIds.Sort(StringComparer.Ordinal);
            rep.UniqueDetailProseCount = distinctProse.Count;
            rep.UniquenessPct = audit.TotalDetails > 0
                ? Math.Round(rep.UniqueDetailProseCount * 100.0 / audit.TotalDetails, 1, MidpointRounding.AwayFromZero)
                : 100.0;

            int penalty = 0;
            penalty += Math.Min(30, rep.MissingRoomProseCount * 15);
            penalty += Math.Min(20, rep.EmptyKeywordCount * 10);
            penalty += Math.Min(20, rep.OverflowDetailCount * 10);
            penalty += Math.Min(18, rep.EmptyRoomCount * 6);
            penalty += Math.Min(12, rep.StorefrontDetailGapCount * 6);
            penalty += Math.Min(12, rep.ShortProseCount * 4);
            penalty += Math.Min(12, rep.IntraRoomDuplicateCount * 6);
            penalty += Math.Min(12, rep.CrossRoomDuplicateCount * 4);

            rep.ReadinessScore = Math.Max(0, Math.Min(100, 100 - penalty));
            rep.ReadinessGrade = GradeForScore(rep.ReadinessScore);
            rep.NeedsHealing = audit.Findings.Count > 0 || rep.CrossRoomDuplicateCount > 0;
            return rep;
        }

        public static JsonNode HealDetails(
            JsonNode doc,
            StationBlueprint blueprint,
            out StudioStationDetailHealResult result)
        {
            var before = AnalyzeReadiness(blueprint);
            result = new StudioStationDetailHealResult
            {
                ScoreBefore = before.ReadinessScore,
                ScoreAfter = before.ReadinessScore,
                Summary = "Station room prose and examine details are already polished.",
            };
            if (!before.NeedsHealing || doc == null || !doc.IsObject || blueprint == null) return doc;

            var next = doc.Clone();
            var entries = next["entries"];
            if (!entries.IsObject) return doc;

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

            var roomsSorted = new List<StationRoomInfo>(blueprint.Rooms);
            roomsSorted.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            var globalSeenProse = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < roomsSorted.Count; i++)
            {
                var rm = roomsSorted[i];
                var entry = entries[rm.Id];
                if (!entry.IsObject || !entry["def"].IsObject) continue;
                var def = entry["def"];
                var defObj = def.AsObject();

                bool roomChanged = false;
                string kindLabel = string.IsNullOrWhiteSpace(rm.Kind) ? "station" : rm.Kind.Trim();

                // Step A: fill missing room short_desc / desc prose.
                if (string.IsNullOrWhiteSpace(def.Str("short_desc", string.Empty)))
                {
                    defObj["short_desc"] = JsonNode.FromString($"{rm.Name} ({kindLabel} deck {rm.FloorIndex})");
                    result.RoomProseFilled++;
                    roomChanged = true;
                }
                if (string.IsNullOrWhiteSpace(def.Str("desc", string.Empty)))
                {
                    defObj["desc"] = JsonNode.FromString($"{rm.Name} forms a pressurized {kindLabel} compartment on deck {rm.FloorIndex}, fitted with service conduits and bulkhead signage.");
                    result.RoomProseFilled++;
                    roomChanged = true;
                }

                // Step B: clean blank keys, clamp overlong text, expand short stubs, differentiate duplicate prose.
                var nextDetails = JsonNode.NewObject();
                var nextDetailsObj = nextDetails.AsObject();
                var localSeenProse = new HashSet<string>(StringComparer.Ordinal);

                var rawDetailsObj = def["details"].IsObject ? def["details"].AsObject() : null;
                if (rawDetailsObj != null)
                {
                    var rawKeys = new List<string>(rawDetailsObj.Keys);
                    rawKeys.Sort(StringComparer.Ordinal);

                    for (int k = 0; k < rawKeys.Count; k++)
                    {
                        string rawKw = rawKeys[k];
                        string kw = rawKw.Trim();
                        if (string.IsNullOrEmpty(kw))
                        {
                            result.BlankKeywordsDropped++;
                            roomChanged = true;
                            continue;
                        }
                        if (nextDetailsObj.ContainsKey(kw))
                        {
                            result.BlankKeywordsDropped++;
                            roomChanged = true;
                            continue;
                        }
                        if (kw != rawKw) roomChanged = true;

                        string text = rawDetailsObj[rawKw].AsString(string.Empty).Trim();
                        if (Utf8ByteCount(text) > TacSimStationLayoutModel.MaxAtlasTextBytes)
                        {
                            text = ClampUtf8WithEllipsis(text, TacSimStationLayoutModel.MaxAtlasTextBytes);
                            result.LongDetailsClamped++;
                            roomChanged = true;
                        }
                        else if (text.Length < 20)
                        {
                            if (text.Length == 0)
                            {
                                text = $"Weathered {kw} mounted along the {rm.Name} bulkhead with station inspection markings.";
                            }
                            else
                            {
                                string baseText = text.EndsWith(".", StringComparison.Ordinal) ? text.Substring(0, text.Length - 1) : text;
                                text = $"{baseText} — bolted along the {rm.Name} bulkhead with stamped station inspection markings.";
                            }
                            result.ShortDetailsExpanded++;
                            roomChanged = true;
                        }

                        string norm = text.ToLowerInvariant();
                        if (norm.Length >= 12 && (localSeenProse.Contains(norm) || globalSeenProse.Contains(norm)))
                        {
                            string suffix = $" (Noted on the {kw} in {rm.Name}.)";
                            if (Utf8ByteCount(text + suffix) > TacSimStationLayoutModel.MaxAtlasTextBytes)
                            {
                                int maxBase = Math.Max(20, TacSimStationLayoutModel.MaxAtlasTextBytes - Utf8ByteCount(suffix));
                                text = ClampUtf8WithEllipsis(text, maxBase) + suffix;
                            }
                            else
                            {
                                text += suffix;
                            }
                            result.DuplicatesDifferentiated++;
                            roomChanged = true;
                            norm = text.ToLowerInvariant();
                        }

                        nextDetailsObj[kw] = JsonNode.FromString(text);
                        if (norm.Length >= 12)
                        {
                            localSeenProse.Add(norm);
                            globalSeenProse.Add(norm);
                        }
                    }
                }

                // Step C: seed starter detail (and storefront counter detail) for rooms with zero details.
                if (nextDetailsObj.Count == 0)
                {
                    DefaultStarterDetail(rm, out string kw, out string starterProse);
                    if (globalSeenProse.Contains(starterProse.ToLowerInvariant()))
                        starterProse = $"{starterProse} [{rm.Id}]";
                    nextDetailsObj[kw] = JsonNode.FromString(starterProse);
                    globalSeenProse.Add(starterProse.ToLowerInvariant());
                    result.DetailsAdded++;

                    if (shopsByRoom.TryGetValue(rm.Id, out List<string> shops) && shops.Count > 0)
                    {
                        string shopProse = $"Brass-edged ledger counter in {rm.Name} serving {string.Join(", ", shops)} with posted berth tariffs and stock chits.";
                        if (globalSeenProse.Contains(shopProse.ToLowerInvariant()))
                            shopProse = $"{shopProse} [{rm.Id}]";
                        nextDetailsObj["storefront counter"] = JsonNode.FromString(shopProse);
                        globalSeenProse.Add(shopProse.ToLowerInvariant());
                        result.DetailsAdded++;
                    }

                    result.EmptyRoomsSeeded++;
                    roomChanged = true;
                }

                if (roomChanged)
                {
                    defObj["details"] = nextDetails;
                    result.RoomsTouched++;
                }
            }

            result.TotalFixes =
                result.RoomProseFilled +
                result.BlankKeywordsDropped +
                result.ShortDetailsExpanded +
                result.LongDetailsClamped +
                result.DuplicatesDifferentiated +
                result.DetailsAdded;

            if (result.TotalFixes == 0)
            {
                result.Summary = "No automated station detail repairs were applicable.";
                return doc;
            }

            var afterBp = TacSimStationLayoutModel.ParseBlueprint(next);
            var after = AnalyzeReadiness(afterBp);
            var parts = new List<string>();
            if (result.RoomProseFilled > 0) parts.Add($"{result.RoomProseFilled} room prose field(s) filled");
            if (result.BlankKeywordsDropped > 0) parts.Add($"{result.BlankKeywordsDropped} blank keyword(s) dropped");
            if (result.ShortDetailsExpanded > 0) parts.Add($"{result.ShortDetailsExpanded} stub(s) expanded");
            if (result.LongDetailsClamped > 0) parts.Add($"{result.LongDetailsClamped} overlong detail(s) clamped");
            if (result.DuplicatesDifferentiated > 0) parts.Add($"{result.DuplicatesDifferentiated} duplicate(s) differentiated");
            if (result.DetailsAdded > 0) parts.Add($"{result.DetailsAdded} detail(s) seeded");

            result.Healed = true;
            result.ScoreAfter = after.ReadinessScore;
            result.Summary = $"Polished station details ({result.TotalFixes} fix(es) across {result.RoomsTouched} room(s): {string.Join(", ", parts)}) — detail readiness {before.ReadinessScore}% -> {after.ReadinessScore}%.";
            return next;
        }

        public sealed class StudioStationAtmosphereRow
        {
            public string PackId = string.Empty;
            public string StationName = string.Empty;
            public string Category = "station";
            public int RoomCount;
            public int RoomsWithDetails;
            public int EmptyRoomCount;
            public int RichRoomCount;
            public int TotalDetailKeywords;
            public double AvgDetailsPerRoom;
            public int DetailCoveragePct;
            public int NpcCount;
            public int StorefrontCount;
            public bool HasDockMarker;
            public int AtmosphereScore;
            public string Grade = "F";
            public string Tier = "hollow"; // "flagship" | "solid" | "sparse" | "hollow"
            public string PriorityAction = string.Empty;
        }

        public sealed class StudioCatalogStationAtmosphereBenchmark
        {
            public int TotalStations;
            public int TotalRooms;
            public int TotalDetailKeywords;
            public int TotalEmptyRooms;
            public int FlagshipCount;
            public int SolidCount;
            public int SparseCount;
            public int HollowCount;
            public int MeanAtmosphereScore = 100;
            public string OverallGrade = "A";
            public int OverallDetailCoveragePct = 100;
            public string TopStationPackId = string.Empty;
            public string WeakestStationPackId = string.Empty;
            public readonly List<StudioStationAtmosphereRow> Stations = new List<StudioStationAtmosphereRow>();
            public string Summary = string.Empty;
            public string Markdown = string.Empty;
        }

        private static bool IsDockArrivalMarker(string marker)
        {
            string norm = (marker ?? string.Empty).Trim().ToLowerInvariant();
            return norm == "port.dock" ||
                norm == "dock" ||
                norm == "docking" ||
                norm == "berth" ||
                norm == "airlock" ||
                norm.EndsWith(".dock", StringComparison.Ordinal) ||
                norm.EndsWith(".berth", StringComparison.Ordinal) ||
                norm.EndsWith(".airlock", StringComparison.Ordinal);
        }

        private static string AtmosphereTierForScore(int score)
        {
            if (score >= 85) return "flagship";
            if (score >= 65) return "solid";
            if (score >= 40) return "sparse";
            return "hollow";
        }

        /// <summary>
        /// Benchmark atmospheric examine-detail density, rich-room ratio, docking markers,
        /// storefront presence, and station cast liveliness across every station in the catalog.
        /// </summary>
        public static StudioCatalogStationAtmosphereBenchmark AuditCatalogAtmosphere(ContentStudioCatalog catalog)
        {
            var rep = new StudioCatalogStationAtmosphereBenchmark();
            var catalogStations = catalog != null ? catalog.Stations : null;
            var catalogNpcs = catalog != null ? catalog.Npcs : null;

            var npcCountByPack = new Dictionary<string, int>(StringComparer.Ordinal);
            if (catalogNpcs != null)
            {
                for (int i = 0; i < catalogNpcs.Count; i++)
                {
                    string pk = (catalogNpcs[i].RoomPack ?? string.Empty).Trim();
                    if (string.IsNullOrEmpty(pk)) continue;
                    npcCountByPack[pk] = npcCountByPack.TryGetValue(pk, out int cur) ? cur + 1 : 1;
                }
            }

            int totalRoomsWithDetails = 0;
            int scoreSum = 0;

            if (catalogStations != null)
            {
                for (int i = 0; i < catalogStations.Count; i++)
                {
                    var st = catalogStations[i];
                    string packId = (st.PackId ?? string.Empty).Trim();
                    string stationName = !string.IsNullOrWhiteSpace(st.Name) ? st.Name.Trim() : packId;
                    string category = !string.IsNullOrWhiteSpace(st.Category) ? st.Category.Trim() : "station";
                    int roomCount = st.Rooms.Count;
                    int roomsWithDetails = 0;
                    int richRoomCount = 0;
                    int stDetailKeywords = 0;
                    bool hasDockMarker = false;

                    for (int r = 0; r < roomCount; r++)
                    {
                        var rm = st.Rooms[r];
                        int detCount = rm.Details.Count;
                        stDetailKeywords += detCount;
                        if (detCount > 0) roomsWithDetails++;
                        if (detCount >= 3) richRoomCount++;
                        if (!hasDockMarker)
                        {
                            for (int m = 0; m < rm.Markers.Count; m++)
                            {
                                if (IsDockArrivalMarker(rm.Markers[m]))
                                {
                                    hasDockMarker = true;
                                    break;
                                }
                            }
                        }
                    }

                    int emptyRoomCount = roomCount - roomsWithDetails;
                    int npcCount = npcCountByPack.TryGetValue(packId, out int nc) ? nc : 0;
                    int storefrontCount = st.Items.Count;

                    int detailCoveragePct = 0;
                    double avgDetailsPerRoom = 0.0;
                    int atmosphereScore = 0;

                    if (roomCount > 0)
                    {
                        detailCoveragePct = (int)Math.Round((roomsWithDetails * 100.0) / roomCount, MidpointRounding.AwayFromZero);
                        avgDetailsPerRoom = Math.Round((double)stDetailKeywords / roomCount, 1, MidpointRounding.AwayFromZero);
                        int coveragePts = (int)Math.Round((roomsWithDetails * 55.0) / roomCount, MidpointRounding.AwayFromZero);
                        double depthRatio = Math.Min(2.5, (double)stDetailKeywords / roomCount);
                        int depthPts = Math.Min(25, (int)Math.Round(depthRatio * 10.0, MidpointRounding.AwayFromZero));
                        int livingPts =
                            (npcCount > 0 ? 10 : 0) +
                            (hasDockMarker ? 5 : 0) +
                            (richRoomCount > 0 ? 5 : 0);
                        atmosphereScore = Math.Max(0, Math.Min(100, coveragePts + depthPts + livingPts));
                    }

                    string grade = GradeForScore(atmosphereScore);
                    string tier = AtmosphereTierForScore(atmosphereScore);
                    if (tier == "flagship") rep.FlagshipCount++;
                    else if (tier == "solid") rep.SolidCount++;
                    else if (tier == "sparse") rep.SparseCount++;
                    else rep.HollowCount++;

                    string priorityAction;
                    if (roomCount == 0)
                        priorityAction = "Add rooms and floorplan layout";
                    else if (emptyRoomCount > 0)
                        priorityAction = $"Seed examine details in {emptyRoomCount} empty room(s)";
                    else if (npcCount == 0)
                        priorityAction = "Assign station cast NPCs";
                    else if (!hasDockMarker)
                        priorityAction = "Mark a docking or airlock arrival room";
                    else if (richRoomCount == 0)
                        priorityAction = "Enrich a hub room to 3+ examine details";
                    else
                        priorityAction = "Atmosphere benchmark met";

                    rep.TotalRooms += roomCount;
                    totalRoomsWithDetails += roomsWithDetails;
                    rep.TotalDetailKeywords += stDetailKeywords;
                    rep.TotalEmptyRooms += emptyRoomCount;
                    scoreSum += atmosphereScore;

                    rep.Stations.Add(new StudioStationAtmosphereRow
                    {
                        PackId = packId,
                        StationName = stationName,
                        Category = category,
                        RoomCount = roomCount,
                        RoomsWithDetails = roomsWithDetails,
                        EmptyRoomCount = emptyRoomCount,
                        RichRoomCount = richRoomCount,
                        TotalDetailKeywords = stDetailKeywords,
                        AvgDetailsPerRoom = avgDetailsPerRoom,
                        DetailCoveragePct = detailCoveragePct,
                        NpcCount = npcCount,
                        StorefrontCount = storefrontCount,
                        HasDockMarker = hasDockMarker,
                        AtmosphereScore = atmosphereScore,
                        Grade = grade,
                        Tier = tier,
                        PriorityAction = priorityAction,
                    });
                }
            }

            rep.Stations.Sort((a, b) =>
            {
                if (a.AtmosphereScore != b.AtmosphereScore)
                    return a.AtmosphereScore.CompareTo(b.AtmosphereScore);
                if (a.EmptyRoomCount != b.EmptyRoomCount)
                    return b.EmptyRoomCount.CompareTo(a.EmptyRoomCount);
                return string.CompareOrdinal(a.PackId, b.PackId);
            });

            rep.TotalStations = rep.Stations.Count;
            rep.MeanAtmosphereScore = rep.TotalStations > 0
                ? (int)Math.Round((double)scoreSum / rep.TotalStations, MidpointRounding.AwayFromZero)
                : 100;
            rep.OverallGrade = GradeForScore(rep.MeanAtmosphereScore);
            rep.OverallDetailCoveragePct = rep.TotalRooms > 0
                ? (int)Math.Round((totalRoomsWithDetails * 100.0) / rep.TotalRooms, MidpointRounding.AwayFromZero)
                : 100;

            StudioStationAtmosphereRow topRow = null;
            for (int i = 0; i < rep.Stations.Count; i++)
            {
                var row = rep.Stations[i];
                if (topRow == null ||
                    row.AtmosphereScore > topRow.AtmosphereScore ||
                    (row.AtmosphereScore == topRow.AtmosphereScore && row.TotalDetailKeywords > topRow.TotalDetailKeywords) ||
                    (row.AtmosphereScore == topRow.AtmosphereScore && row.TotalDetailKeywords == topRow.TotalDetailKeywords &&
                     string.CompareOrdinal(row.PackId, topRow.PackId) < 0))
                {
                    topRow = row;
                }
            }
            if (topRow != null) rep.TopStationPackId = topRow.PackId;
            if (rep.TotalStations > 0) rep.WeakestStationPackId = rep.Stations[0].PackId;

            rep.Summary = rep.TotalStations == 0
                ? "No stations in catalog to benchmark."
                : $"Catalog Station Atmosphere {rep.OverallGrade} ({rep.MeanAtmosphereScore}%): {rep.TotalStations} station(s) ({rep.FlagshipCount} flagship / {rep.SolidCount} solid / {rep.SparseCount} sparse / {rep.HollowCount} hollow) · {rep.TotalDetailKeywords} examine kw across {rep.TotalRooms} room(s) ({rep.TotalEmptyRooms} empty).";

            var sb = new StringBuilder();
            sb.Append("### Catalog Station Atmosphere Benchmark\n\n");
            sb.Append(rep.Summary);
            if (rep.Stations.Count > 0)
            {
                sb.Append("\n\n| Station | Category | Score | Tier | Rooms (Empty) | Details (Avg) | Cast | Next Action |\n");
                sb.Append("| --- | --- | ---: | --- | ---: | ---: | ---: | --- |");
                for (int i = 0; i < rep.Stations.Count; i++)
                {
                    var row = rep.Stations[i];
                    sb.Append($"\n| {row.PackId} | {row.Category} | {row.AtmosphereScore}% ({row.Grade}) | {row.Tier} | {row.RoomCount} ({row.EmptyRoomCount}) | {row.TotalDetailKeywords} ({row.AvgDetailsPerRoom.ToString("0.0", CultureInfo.InvariantCulture)}) | {row.NpcCount} | {row.PriorityAction} |");
                }
            }
            rep.Markdown = sb.ToString();
            return rep;
        }
    }
}
