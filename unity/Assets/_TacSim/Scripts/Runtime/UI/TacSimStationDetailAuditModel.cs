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
    }
}
