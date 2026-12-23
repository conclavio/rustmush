// Unity Content Studio Station Room Detail (`atlas:detail:<kw>`) Coverage Auditor — parity with web/src/lib/content/station-detail-audit.ts (PR 42 + PR 251).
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
        }

        public sealed class StudioStationDetailHealResult
        {
            public int RoomsTouched;
            public int BlankKeywordsDropped;
            public int LongDetailsClamped;
            public int TotalFixes;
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
            return rep;
        }

        /// <summary>
        /// Drop each blank keyword and cut each text over the limit, for the loader refuses both. Every
        /// other finding needs words, and those are the author's to write.
        /// </summary>
        public static JsonNode HealDetails(JsonNode doc, out StudioStationDetailHealResult result)
        {
            result = new StudioStationDetailHealResult();
            if (doc == null || !doc["entries"].IsObject) return doc;
            var next = doc.Clone();
            foreach (var entry in next["entries"].AsObject())
            {
                if (entry.Value.Str("kind", string.Empty) != "room") continue;
                var details = entry.Value["def"]["details"].AsObject();
                if (details == null) continue;
                int before = result.BlankKeywordsDropped + result.LongDetailsClamped;
                foreach (string keyword in new List<string>(details.Keys))
                {
                    string text = details[keyword].AsString(string.Empty).Trim();
                    if (string.IsNullOrWhiteSpace(keyword))
                    {
                        details.Remove(keyword);
                        result.BlankKeywordsDropped++;
                    }
                    else if (Utf8ByteCount(text) > TacSimStationLayoutModel.MaxAtlasTextBytes)
                    {
                        details[keyword] = JsonNode.FromString(ClampUtf8WithEllipsis(text, TacSimStationLayoutModel.MaxAtlasTextBytes));
                        result.LongDetailsClamped++;
                    }
                }
                if (result.BlankKeywordsDropped + result.LongDetailsClamped > before) result.RoomsTouched++;
            }
            result.TotalFixes = result.BlankKeywordsDropped + result.LongDetailsClamped;
            return result.TotalFixes > 0 ? next : doc;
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
