// Pure DOM-free Live Staged-Catalog Overlay & Cross-Pack Staged Reference
// Consistency Auditor + 1-Click Auto-Sync for Unity Content Studio
// (parity with web/src/lib/content/staged-catalog-overlay.ts — Engine #105).
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using TacSim.Core;

namespace TacSim.UI
{
    public static class TacSimStagedCatalogOverlayModel
    {
        public sealed class StudioStagedCatalogOverlaySummary
        {
            public int OverlaidStationCount;
            public int OverlaidRoomCount;
            public int OverlaidNpcCount;
            public int OverlaidLorePoolCount;
            public int OverlaidGoodCount;
            public int OverlaidUnitCount;
            public int OverlaidPortCount;
            public readonly List<string> RemovedRoomRefs = new List<string>();
            public readonly Dictionary<string, string> RenamedRoomMap = new Dictionary<string, string>(StringComparer.Ordinal);
            public readonly List<string> RemovedGoodIds = new List<string>();
            public readonly Dictionary<string, string> RenamedGoodMap = new Dictionary<string, string>(StringComparer.Ordinal);
        }

        public sealed class StudioEffectiveCatalogResult
        {
            public ContentStudioCatalog Catalog = ContentStudioCatalog.Empty();
            public StudioStagedCatalogOverlaySummary Summary = new StudioStagedCatalogOverlaySummary();
        }

        public sealed class StudioWorkspaceCrossPackFinding
        {
            public string Code = string.Empty;
            public string Severity = "error";
            public string SourceFileId = string.Empty;
            public string SourceEntryId = string.Empty;
            public string TargetRef = string.Empty;
            public bool CausedByStagedEdit;
            public bool AutoSyncable;
            public string SuggestedTarget = string.Empty;
            public string Message = string.Empty;
        }

        public sealed class StudioWorkspaceCrossPackAuditReport
        {
            public StudioStagedCatalogOverlaySummary OverlaySummary = new StudioStagedCatalogOverlaySummary();
            public int TotalLinksChecked;
            public int BrokenLinksCount;
            public int CausedByStagedEditCount;
            public int AutoSyncableCount;
            public int ConsistencyScore = 100;
            public string Grade = "A";
            public bool Clean = true;
            public readonly List<StudioWorkspaceCrossPackFinding> Findings = new List<StudioWorkspaceCrossPackFinding>();
            public string Summary = string.Empty;
        }

        public sealed class StudioWorkspaceCrossPackSyncResult
        {
            public bool Synced;
            public int SyncedFilesCount;
            public int LinksRepaired;
            public int NpcRoomsSynced;
            public int QuestRefsSynced;
            public int RelayRefsSynced;
            public int GoodRefsSynced;
            public readonly List<TacSimPrReadinessModel.StudioWorkspaceDocUpdate> UpdatedDocs =
                new List<TacSimPrReadinessModel.StudioWorkspaceDocUpdate>();
            public StudioWorkspaceCrossPackAuditReport ReportBefore;
            public StudioWorkspaceCrossPackAuditReport ReportAfter;
            public string Summary = string.Empty;
        }

        private static readonly string[] AnchorRoomHints =
        {
            "concourse", "slack", "bar", "gallery", "arrivals", "exchange", "plaza", "commons",
        };

        private static readonly Regex RoomPrefixRegex =
            new Regex(@"^room\.([a-z]+\d+)_", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static string GradeForScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 75) return "B";
            if (score >= 60) return "C";
            if (score >= 40) return "D";
            return "F";
        }

        private static string ReadManifestId(JsonNode doc, string fallbackId)
        {
            if (doc == null || !doc.IsObject) return fallbackId ?? string.Empty;
            var m = doc["manifest"];
            if (m != null && m.IsObject)
            {
                string id = m.Str("id", string.Empty).Trim();
                if (!string.IsNullOrEmpty(id)) return id;
            }
            return fallbackId ?? string.Empty;
        }

        private static int ReadManifestVersion(JsonNode doc)
        {
            if (doc == null || !doc.IsObject) return 1;
            var m = doc["manifest"];
            if (m != null && m.IsObject)
            {
                int v = m.Int("version", 1);
                if (v >= 1) return v;
            }
            return 1;
        }

        private static JsonNode TryParseBaseline(string baselinePrettyJson)
        {
            if (string.IsNullOrWhiteSpace(baselinePrettyJson)) return null;
            try { return JsonNode.Parse(baselinePrettyJson); }
            catch { return null; }
        }

        private static List<StudioRoomEntry> ExtractRoomsFromStationDoc(JsonNode doc)
        {
            var rooms = new List<StudioRoomEntry>();
            if (doc == null || !doc.IsObject || !doc["entries"].IsObject) return rooms;
            var entriesObj = doc["entries"].AsObject();
            var keys = new List<string>(entriesObj.Keys);
            keys.Sort(StringComparer.Ordinal);
            for (int i = 0; i < keys.Count; i++)
            {
                string k = keys[i];
                var entry = entriesObj[k];
                if (entry == null || !entry.IsObject || entry.Str("kind", string.Empty) != "room") continue;
                var def = entry["def"];
                if (def == null || !def.IsObject) continue;
                string name = def.Str("name", string.Empty).Trim();
                if (string.IsNullOrEmpty(name)) name = k;
                string zone = def.Str("zone", string.Empty).Trim();
                if (string.IsNullOrEmpty(zone)) zone = "public";
                var room = new StudioRoomEntry
                {
                    Id = k,
                    Name = name,
                    Zone = zone,
                    Access = def.Str("access", string.Empty).Trim(),
                };
                if (def["tags"].IsArray)
                {
                    var arr = def["tags"].AsArray();
                    for (int t = 0; t < arr.Count; t++)
                    {
                        string tag = arr[t].AsString(string.Empty).Trim();
                        if (!string.IsNullOrEmpty(tag)) room.Tags.Add(tag);
                    }
                }
                if (def["details"].IsObject)
                {
                    var dk = new List<string>(def["details"].AsObject().Keys);
                    dk.Sort(StringComparer.Ordinal);
                    room.Details.AddRange(dk);
                }
                rooms.Add(room);
            }
            return rooms;
        }

        private static string ExtractRoomPrefix(string roomId)
        {
            if (string.IsNullOrEmpty(roomId)) return string.Empty;
            var m = RoomPrefixRegex.Match(roomId.Trim());
            return m.Success ? m.Groups[1].Value.ToLowerInvariant() : string.Empty;
        }

        private static string PickAnchorRoom(List<string> rooms)
        {
            if (rooms == null || rooms.Count == 0) return string.Empty;
            for (int h = 0; h < AnchorRoomHints.Length; h++)
            {
                string hint = AnchorRoomHints[h];
                for (int r = 0; r < rooms.Count; r++)
                {
                    if (rooms[r].ToLowerInvariant().Contains(hint)) return rooms[r];
                }
            }
            return rooms[0];
        }

        private static ContentStudioCatalog CloneCatalogBase(ContentStudioCatalog baseCat)
        {
            var cat = ContentStudioCatalog.Empty();
            if (baseCat == null) return cat;
            for (int i = 0; i < baseCat.Ports.Count; i++)
            {
                var p = baseCat.Ports[i];
                var copy = new StudioPortEntry { Id = p.Id, Venue = p.Venue, Location = p.Location, Area = p.Area, Gallery = p.Gallery };
                foreach (var kv in p.Rooms) copy.Rooms[kv.Key] = kv.Value;
                copy.Orgs.AddRange(p.Orgs);
                copy.Vendors.AddRange(p.Vendors);
                cat.Ports.Add(copy);
            }
            for (int i = 0; i < baseCat.Stations.Count; i++)
            {
                var s = baseCat.Stations[i];
                var copy = new StudioStationEntry { PackId = s.PackId, Name = s.Name, Category = s.Category, RepoPath = s.RepoPath, Version = s.Version, LatchedVersion = s.LatchedVersion };
                for (int r = 0; r < s.Rooms.Count; r++)
                {
                    var rm = s.Rooms[r];
                    var rc = new StudioRoomEntry { Id = rm.Id, Name = rm.Name, Zone = rm.Zone, Access = rm.Access };
                    rc.Tags.AddRange(rm.Tags);
                    rc.Details.AddRange(rm.Details);
                    copy.Rooms.Add(rc);
                }
                cat.Stations.Add(copy);
            }
            for (int i = 0; i < baseCat.Goods.Count; i++)
            {
                var g = baseCat.Goods[i];
                var copy = new StudioGoodEntry { Id = g.Id, Label = g.Label, Family = g.Family, GoodClass = g.GoodClass, LedgerUnit = g.LedgerUnit, QuoteUnit = g.QuoteUnit, Stowage = g.Stowage, ReferenceMajor = g.ReferenceMajor };
                foreach (var kv in g.Measures) copy.Measures[kv.Key] = kv.Value;
                cat.Goods.Add(copy);
            }
            for (int i = 0; i < baseCat.Units.Count; i++)
            {
                var u = baseCat.Units[i];
                cat.Units.Add(new StudioUnitCatalogEntry { PackId = u.PackId, RepoPath = u.RepoPath, UnitId = u.UnitId, Label = u.Label, UnitClass = u.UnitClass, IsShip = u.IsShip, SectionCount = u.SectionCount });
            }
            for (int i = 0; i < baseCat.Npcs.Count; i++)
            {
                var n = baseCat.Npcs[i];
                var copy = new StudioNpcCatalogEntry { PackId = n.PackId, EntryId = n.EntryId, Name = n.Name, RoomPack = n.RoomPack, Room = n.Room, Tier = n.Tier, Role = n.Role, CodeBound = n.CodeBound, Latched = n.Latched };
                copy.Interfaces.AddRange(n.Interfaces);
                copy.CommandRefs.AddRange(n.CommandRefs);
                copy.Tags.AddRange(n.Tags);
                copy.CodeBindings.AddRange(n.CodeBindings);
                cat.Npcs.Add(copy);
            }
            for (int i = 0; i < baseCat.LorePools.Count; i++)
            {
                var lp = baseCat.LorePools[i];
                cat.LorePools.Add(new StudioLorePoolEntry { PackId = lp.PackId, EntryId = lp.EntryId, Tag = lp.Tag, EntryCount = lp.EntryCount });
            }
            for (int i = 0; i < baseCat.Packs.Count; i++) cat.Packs.Add(baseCat.Packs[i]);
            for (int i = 0; i < baseCat.Models.Count; i++) cat.Models.Add(baseCat.Models[i]);
            for (int i = 0; i < baseCat.Looks.Count; i++) cat.Looks.Add(baseCat.Looks[i]);
            return cat;
        }

        /// <summary>
        /// The units that a hull recipe may name: the server's, with the staged packs laid over them. Empty while
        /// the server's units are not known, because then nobody can say that a hull has no unit.
        /// </summary>
        public static IReadOnlyList<StudioUnitCatalogEntry> HullUnits(
            IReadOnlyList<StagedContentFile> stagedFiles,
            ContentStudioCatalog catalog)
        {
            if (catalog == null || catalog.Units.Count == 0) return Array.Empty<StudioUnitCatalogEntry>();
            return BuildEffectiveCatalog(stagedFiles, catalog).Catalog.Units;
        }

        public static StudioEffectiveCatalogResult BuildEffectiveCatalog(
            IReadOnlyList<StagedContentFile> stagedFiles,
            ContentStudioCatalog baseCatalog = null)
        {
            var res = new StudioEffectiveCatalogResult
            {
                Catalog = CloneCatalogBase(baseCatalog),
            };
            if (stagedFiles == null || stagedFiles.Count == 0) return res;

            var sorted = new List<StagedContentFile>(stagedFiles);
            sorted.Sort((a, b) => string.CompareOrdinal(a.Id ?? string.Empty, b.Id ?? string.Empty));
            var removedRoomSet = new HashSet<string>(StringComparer.Ordinal);
            var removedGoodSet = new HashSet<string>(StringComparer.Ordinal);

            for (int fi = 0; fi < sorted.Count; fi++)
            {
                var f = sorted[fi];
                string fileId = f.Id ?? string.Empty;
                string repoPath = f.RepoPath ?? string.Empty;
                string domain = TacSimWorkspaceQualityRollupModel.DetectPackDomain(f.CurrentDoc, repoPath);
                string packId = ReadManifestId(f.CurrentDoc, fileId);
                var baseDoc = TryParseBaseline(f.BaselinePrettyJson);

                if (domain == "station")
                {
                    var curRooms = ExtractRoomsFromStationDoc(f.CurrentDoc);
                    var stEntry = new StudioStationEntry
                    {
                        PackId = packId,
                        RepoPath = repoPath,
                        Version = ReadManifestVersion(f.CurrentDoc),
                    };
                    stEntry.Rooms.AddRange(curRooms);
                    int idx = res.Catalog.Stations.FindIndex(s => string.Equals(s.PackId, packId, StringComparison.Ordinal));
                    if (idx >= 0) res.Catalog.Stations[idx] = stEntry;
                    else res.Catalog.Stations.Add(stEntry);
                    res.Summary.OverlaidStationCount++;
                    res.Summary.OverlaidRoomCount += curRooms.Count;

                    if (baseDoc != null)
                    {
                        var baseRooms = ExtractRoomsFromStationDoc(baseDoc);
                        var curIds = new HashSet<string>(StringComparer.Ordinal);
                        var baseIds = new HashSet<string>(StringComparer.Ordinal);
                        for (int r = 0; r < curRooms.Count; r++) curIds.Add(curRooms[r].Id);
                        for (int r = 0; r < baseRooms.Count; r++) baseIds.Add(baseRooms[r].Id);
                        var addedRooms = new List<StudioRoomEntry>();
                        for (int r = 0; r < curRooms.Count; r++)
                            if (!baseIds.Contains(curRooms[r].Id)) addedRooms.Add(curRooms[r]);

                        for (int r = 0; r < baseRooms.Count; r++)
                        {
                            var br = baseRooms[r];
                            if (curIds.Contains(br.Id)) continue;
                            string refKey = $"{packId}::{br.Id}";
                            removedRoomSet.Add(refKey);
                            string baseNameLower = (br.Name ?? string.Empty).Trim().ToLowerInvariant();
                            string basePrefix = ExtractRoomPrefix(br.Id);
                            StudioRoomEntry matched = null;
                            for (int a = 0; a < addedRooms.Count; a++)
                            {
                                if ((addedRooms[a].Name ?? string.Empty).Trim().ToLowerInvariant() == baseNameLower)
                                {
                                    matched = addedRooms[a];
                                    break;
                                }
                            }
                            if (matched == null && !string.IsNullOrEmpty(basePrefix))
                            {
                                for (int a = 0; a < addedRooms.Count; a++)
                                {
                                    if (ExtractRoomPrefix(addedRooms[a].Id) == basePrefix)
                                    {
                                        matched = addedRooms[a];
                                        break;
                                    }
                                }
                            }
                            if (matched != null) res.Summary.RenamedRoomMap[refKey] = matched.Id;
                        }
                    }
                }
                else if ((domain == "cast" || domain == "charter") && f.CurrentDoc != null && f.CurrentDoc["entries"].IsObject)
                {
                    res.Catalog.Npcs.RemoveAll(n => string.Equals(n.PackId, packId, StringComparison.Ordinal));
                    res.Catalog.LorePools.RemoveAll(lp => string.Equals(lp.PackId, packId, StringComparison.Ordinal));

                    var entriesObj = f.CurrentDoc["entries"].AsObject();
                    var keys = new List<string>(entriesObj.Keys);
                    keys.Sort(StringComparer.Ordinal);
                    string defaultRoomPack = packId.StartsWith("tacsim.cast.", StringComparison.Ordinal)
                        ? "neighborhood." + packId.Substring("tacsim.cast.".Length)
                        : packId;

                    for (int i = 0; i < keys.Count; i++)
                    {
                        string key = keys[i];
                        var raw = entriesObj[key];
                        if (raw == null || !raw.IsObject || !raw["def"].IsObject) continue;
                        string kind = raw.Str("kind", string.Empty);
                        var def = raw["def"];
                        if (kind == "npc")
                        {
                            string name = def.Str("name", string.Empty).Trim();
                            if (string.IsNullOrEmpty(name)) name = key;
                            string rp = def.Str("room_pack", string.Empty).Trim();
                            if (string.IsNullOrEmpty(rp)) rp = defaultRoomPack;
                            var npc = new StudioNpcCatalogEntry
                            {
                                PackId = packId,
                                EntryId = key,
                                Name = name,
                                RoomPack = rp,
                                Room = def.Str("room", string.Empty).Trim(),
                                Tier = def.Str("tier", "minor"),
                                Role = domain == "charter" ? "crew" : "station",
                            };
                            res.Catalog.Npcs.Add(npc);
                            res.Summary.OverlaidNpcCount++;
                        }
                        else if (kind == "lore")
                        {
                            string tag = def.Str("tag", string.Empty).Trim();
                            if (string.IsNullOrEmpty(tag))
                                tag = key.StartsWith("lore.", StringComparison.Ordinal) ? key.Substring(5) : key;
                            int cnt = def["entries"].IsArray ? def["entries"].AsArray().Count : 0;
                            res.Catalog.LorePools.Add(new StudioLorePoolEntry
                            {
                                PackId = packId,
                                EntryId = key,
                                Tag = tag,
                                EntryCount = cnt,
                            });
                            res.Summary.OverlaidLorePoolCount++;
                        }
                    }
                }
                else if (domain == "goods" && f.CurrentDoc != null && f.CurrentDoc["goods"].IsArray)
                {
                    var curGoodsMap = new Dictionary<string, StudioGoodEntry>(StringComparer.Ordinal);
                    var arr = f.CurrentDoc["goods"].AsArray();
                    for (int i = 0; i < arr.Count; i++)
                    {
                        var raw = arr[i];
                        if (raw == null || !raw.IsObject) continue;
                        string gid = raw.Str("id", string.Empty).Trim();
                        if (string.IsNullOrEmpty(gid)) continue;
                        string lbl = raw.Str("label", string.Empty).Trim();
                        if (string.IsNullOrEmpty(lbl)) lbl = gid;
                        curGoodsMap[gid] = new StudioGoodEntry
                        {
                            Id = gid,
                            Label = lbl,
                            Family = raw.Str("family", string.Empty),
                            GoodClass = raw.Str("class", "raw"),
                            LedgerUnit = raw.Str("ledger_unit", "t"),
                            QuoteUnit = raw.Str("quote_unit", "t"),
                            Stowage = raw.Str("stowage", "stow.bulk"),
                            ReferenceMajor = raw.Double("reference_major", 100.0),
                        };
                    }

                    var baseGoodLabels = new Dictionary<string, string>(StringComparer.Ordinal);
                    if (baseDoc != null && baseDoc["goods"].IsArray)
                    {
                        var bArr = baseDoc["goods"].AsArray();
                        for (int i = 0; i < bArr.Count; i++)
                        {
                            var raw = bArr[i];
                            if (raw == null || !raw.IsObject) continue;
                            string gid = raw.Str("id", string.Empty).Trim();
                            if (string.IsNullOrEmpty(gid)) continue;
                            string lbl = raw.Str("label", string.Empty).Trim();
                            baseGoodLabels[gid] = string.IsNullOrEmpty(lbl) ? gid : lbl;
                        }
                    }

                    var addedGoods = new List<StudioGoodEntry>();
                    foreach (var kv in curGoodsMap)
                        if (baseGoodLabels.Count > 0 && !baseGoodLabels.ContainsKey(kv.Key))
                            addedGoods.Add(kv.Value);
                    addedGoods.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));

                    var baseKeys = new List<string>(baseGoodLabels.Keys);
                    baseKeys.Sort(StringComparer.Ordinal);
                    for (int i = 0; i < baseKeys.Count; i++)
                    {
                        string bid = baseKeys[i];
                        if (curGoodsMap.ContainsKey(bid)) continue;
                        removedGoodSet.Add(bid);
                        res.Catalog.Goods.RemoveAll(g => string.Equals(g.Id, bid, StringComparison.Ordinal));
                        string lblLower = baseGoodLabels[bid].ToLowerInvariant();
                        for (int a = 0; a < addedGoods.Count; a++)
                        {
                            if (addedGoods[a].Label.ToLowerInvariant() == lblLower)
                            {
                                res.Summary.RenamedGoodMap[bid] = addedGoods[a].Id;
                                break;
                            }
                        }
                    }

                    var curGoodKeys = new List<string>(curGoodsMap.Keys);
                    curGoodKeys.Sort(StringComparer.Ordinal);
                    for (int i = 0; i < curGoodKeys.Count; i++)
                    {
                        string gid = curGoodKeys[i];
                        var entry = curGoodsMap[gid];
                        int idx = res.Catalog.Goods.FindIndex(g => string.Equals(g.Id, gid, StringComparison.Ordinal));
                        if (idx >= 0) res.Catalog.Goods[idx] = entry;
                        else res.Catalog.Goods.Add(entry);
                        res.Summary.OverlaidGoodCount++;
                    }
                }
                else if (domain == "unit" && f.CurrentDoc != null && f.CurrentDoc["entries"].IsObject)
                {
                    var curUnitIds = new HashSet<string>(StringComparer.Ordinal);
                    var entriesObj = f.CurrentDoc["entries"].AsObject();
                    var keys = new List<string>(entriesObj.Keys);
                    keys.Sort(StringComparer.Ordinal);
                    for (int i = 0; i < keys.Count; i++)
                    {
                        string key = keys[i];
                        var raw = entriesObj[key];
                        if (raw == null || !raw.IsObject || raw.Str("kind", string.Empty) != "unit" || !raw["def"].IsObject) continue;
                        curUnitIds.Add(key);
                        var u = TacSimUnitDesignerModel.UnitCatalogRow(packId, repoPath, key, raw["def"]);
                        if (u == null) continue;
                        int idx = res.Catalog.Units.FindIndex(x => string.Equals(x.UnitId, key, StringComparison.Ordinal));
                        if (idx >= 0) res.Catalog.Units[idx] = u;
                        else res.Catalog.Units.Add(u);
                        res.Summary.OverlaidUnitCount++;
                    }
                    if (baseDoc != null && baseDoc["entries"].IsObject)
                    {
                        foreach (var kv in baseDoc["entries"].AsObject())
                        {
                            if (kv.Value != null && kv.Value.IsObject && kv.Value.Str("kind", string.Empty) == "unit" && !curUnitIds.Contains(kv.Key))
                                res.Catalog.Units.RemoveAll(u => string.Equals(u.UnitId, kv.Key, StringComparison.Ordinal));
                        }
                    }
                }
                else if (domain == "corridor" && f.CurrentDoc != null && f.CurrentDoc["entries"].IsObject)
                {
                    var curPortIds = new HashSet<string>(StringComparer.Ordinal);
                    var entriesObj = f.CurrentDoc["entries"].AsObject();
                    var keys = new List<string>(entriesObj.Keys);
                    keys.Sort(StringComparer.Ordinal);
                    for (int i = 0; i < keys.Count; i++)
                    {
                        string key = keys[i];
                        var raw = entriesObj[key];
                        if (raw == null || !raw.IsObject || raw.Str("kind", string.Empty) != "port" || !raw["def"].IsObject) continue;
                        curPortIds.Add(key);
                        var def = raw["def"];
                        var p = new StudioPortEntry
                        {
                            Id = key,
                            Venue = def.Str("venue", key),
                            Location = def.Str("location", key),
                            Area = def.Str("area", string.Empty),
                        };
                        if (def["rooms"].IsObject)
                        {
                            foreach (var rk in def["rooms"].AsObject())
                                p.Rooms[rk.Key] = rk.Value.AsString(string.Empty);
                        }
                        int idx = res.Catalog.Ports.FindIndex(x => string.Equals(x.Id, key, StringComparison.Ordinal));
                        if (idx >= 0) res.Catalog.Ports[idx] = p;
                        else res.Catalog.Ports.Add(p);
                        res.Summary.OverlaidPortCount++;
                    }
                    if (baseDoc != null && baseDoc["entries"].IsObject)
                    {
                        foreach (var kv in baseDoc["entries"].AsObject())
                        {
                            if (kv.Value != null && kv.Value.IsObject && kv.Value.Str("kind", string.Empty) == "port" && !curPortIds.Contains(kv.Key))
                                res.Catalog.Ports.RemoveAll(p => string.Equals(p.Id, kv.Key, StringComparison.Ordinal));
                        }
                    }
                }
            }

            res.Summary.RemovedRoomRefs.AddRange(removedRoomSet);
            res.Summary.RemovedRoomRefs.Sort(StringComparer.Ordinal);
            res.Summary.RemovedGoodIds.AddRange(removedGoodSet);
            res.Summary.RemovedGoodIds.Sort(StringComparer.Ordinal);
            return res;
        }

        public static StudioWorkspaceCrossPackAuditReport AuditCrossPackRefs(
            IReadOnlyList<StagedContentFile> stagedFiles,
            ContentStudioCatalog baseCatalog = null)
        {
            var effective = BuildEffectiveCatalog(stagedFiles, baseCatalog);
            var catalog = effective.Catalog;
            var overlaySummary = effective.Summary;
            var rep = new StudioWorkspaceCrossPackAuditReport { OverlaySummary = overlaySummary };
            if (stagedFiles == null || stagedFiles.Count == 0)
            {
                rep.Summary = "All 0 cross-pack link(s) consistent across staged overlay.";
                return rep;
            }

            var removedRoomSet = new HashSet<string>(overlaySummary.RemovedRoomRefs, StringComparer.Ordinal);
            var removedGoodSet = new HashSet<string>(overlaySummary.RemovedGoodIds, StringComparer.Ordinal);

            var stationRoomsByPack = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var stationRoomSetByPack = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var nonEmptyStationPacks = new List<string>();
            for (int i = 0; i < catalog.Stations.Count; i++)
            {
                var st = catalog.Stations[i];
                if (string.IsNullOrEmpty(st.PackId)) continue;
                var list = new List<string>(st.Rooms.Count);
                var set = new HashSet<string>(StringComparer.Ordinal);
                for (int r = 0; r < st.Rooms.Count; r++)
                {
                    list.Add(st.Rooms[r].Id);
                    set.Add(st.Rooms[r].Id);
                }
                stationRoomsByPack[st.PackId] = list;
                stationRoomSetByPack[st.PackId] = set;
                if (list.Count > 0) nonEmptyStationPacks.Add(st.PackId);
            }
            nonEmptyStationPacks.Sort(StringComparer.Ordinal);
            string fallbackStationPack = nonEmptyStationPacks.Count > 0 ? nonEmptyStationPacks[0] : string.Empty;

            var allNpcIds = new HashSet<string>(StringComparer.Ordinal);
            var sortedNpcs = new List<StudioNpcCatalogEntry>(catalog.Npcs);
            sortedNpcs.Sort((a, b) => string.CompareOrdinal(a.EntryId, b.EntryId));
            for (int i = 0; i < sortedNpcs.Count; i++) allNpcIds.Add(sortedNpcs[i].EntryId);

            var knownGoodIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < catalog.Goods.Count; i++) knownGoodIds.Add(catalog.Goods[i].Id);
            var knownUnitIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < catalog.Units.Count; i++) knownUnitIds.Add(catalog.Units[i].UnitId);

            bool TrySuggestRoom(string packId, string brokenRoomId, out string outPack, out string outRoom)
            {
                if (overlaySummary.RenamedRoomMap.TryGetValue($"{packId}::{brokenRoomId}", out string renamed) &&
                    stationRoomSetByPack.TryGetValue(packId, out var pSet) &&
                    pSet.Contains(renamed))
                {
                    outPack = packId;
                    outRoom = renamed;
                    return true;
                }
                if (stationRoomsByPack.TryGetValue(packId, out var packRooms) && packRooms.Count > 0)
                {
                    outPack = packId;
                    outRoom = PickAnchorRoom(packRooms);
                    return true;
                }
                if (!string.IsNullOrEmpty(fallbackStationPack))
                {
                    outPack = fallbackStationPack;
                    outRoom = PickAnchorRoom(stationRoomsByPack[fallbackStationPack]);
                    return true;
                }
                outPack = string.Empty;
                outRoom = string.Empty;
                return false;
            }

            var sorted = new List<StagedContentFile>(stagedFiles);
            sorted.Sort((a, b) => string.CompareOrdinal(a.Id ?? string.Empty, b.Id ?? string.Empty));

            for (int fi = 0; fi < sorted.Count; fi++)
            {
                var f = sorted[fi];
                if (f.CurrentDoc == null || !f.CurrentDoc.IsObject || !f.CurrentDoc["entries"].IsObject) continue;
                string fileId = f.Id ?? string.Empty;
                string domain = TacSimWorkspaceQualityRollupModel.DetectPackDomain(f.CurrentDoc, f.RepoPath ?? string.Empty);
                string packId = ReadManifestId(f.CurrentDoc, fileId);
                var entriesObj = f.CurrentDoc["entries"].AsObject();
                var keys = new List<string>(entriesObj.Keys);
                keys.Sort(StringComparer.Ordinal);

                if ((domain == "cast" || domain == "charter") && stationRoomsByPack.Count > 0)
                {
                    string defaultRoomPack = packId.StartsWith("tacsim.cast.", StringComparison.Ordinal)
                        ? "neighborhood." + packId.Substring("tacsim.cast.".Length)
                        : "neighborhood.ceres_freeport";
                    for (int ki = 0; ki < keys.Count; ki++)
                    {
                        string key = keys[ki];
                        var raw = entriesObj[key];
                        if (raw == null || !raw.IsObject || raw.Str("kind", string.Empty) != "npc" || !raw["def"].IsObject) continue;
                        var def = raw["def"];
                        string roomPack = def.Str("room_pack", string.Empty).Trim();
                        if (string.IsNullOrEmpty(roomPack)) roomPack = defaultRoomPack;
                        string room = def.Str("room", string.Empty).Trim();
                        string roomNorm = !string.IsNullOrEmpty(roomPack) && room.StartsWith(roomPack + ".", StringComparison.Ordinal)
                            ? room.Substring(roomPack.Length + 1)
                            : room;
                        rep.TotalLinksChecked++;

                        if (!stationRoomSetByPack.TryGetValue(roomPack, out var validSet))
                        {
                            bool hasSugg = TrySuggestRoom(roomPack, roomNorm, out string sp, out string sr);
                            rep.Findings.Add(new StudioWorkspaceCrossPackFinding
                            {
                                Code = "CAST_NPC_BROKEN_STATION",
                                Severity = "error",
                                SourceFileId = fileId,
                                SourceEntryId = key,
                                TargetRef = $"{roomPack}::{room}",
                                CausedByStagedEdit = false,
                                AutoSyncable = hasSugg,
                                SuggestedTarget = hasSugg ? $"{sp}::{sr}" : string.Empty,
                                Message = $"{key} references unknown station '{roomPack}'.",
                            });
                        }
                        else if (!validSet.Contains(room) && !validSet.Contains(roomNorm))
                        {
                            bool caused = removedRoomSet.Contains($"{roomPack}::{room}") || removedRoomSet.Contains($"{roomPack}::{roomNorm}");
                            bool hasSugg = TrySuggestRoom(roomPack, roomNorm, out string sp, out string sr);
                            rep.Findings.Add(new StudioWorkspaceCrossPackFinding
                            {
                                Code = "CAST_NPC_BROKEN_ROOM",
                                Severity = "error",
                                SourceFileId = fileId,
                                SourceEntryId = key,
                                TargetRef = $"{roomPack}::{room}",
                                CausedByStagedEdit = caused,
                                AutoSyncable = hasSugg,
                                SuggestedTarget = hasSugg ? $"{sp}::{sr}" : string.Empty,
                                Message = caused
                                    ? $"{key} points to room '{room}' removed or renamed in staged {roomPack}."
                                    : $"{key} points to missing room '{room}' in {roomPack}.",
                            });
                        }
                    }
                }
                else if (domain == "quest")
                {
                    for (int ki = 0; ki < keys.Count; ki++)
                    {
                        string key = keys[ki];
                        var raw = entriesObj[key];
                        if (raw == null || !raw.IsObject || raw.Str("kind", string.Empty) != "quest" || !raw["def"].IsObject) continue;
                        var def = raw["def"];

                        string npcId = def.Str("npc", string.Empty).Trim();
                        string npcPack = def.Str("npc_pack", string.Empty).Trim();
                        if (allNpcIds.Count > 0 && !string.IsNullOrEmpty(npcId))
                        {
                            rep.TotalLinksChecked++;
                            if (!allNpcIds.Contains(npcId))
                            {
                                StudioNpcCatalogEntry fallbackNpc = null;
                                for (int ni = 0; ni < sortedNpcs.Count; ni++)
                                {
                                    if (sortedNpcs[ni].RoomPack == npcPack || sortedNpcs[ni].PackId == npcPack)
                                    {
                                        fallbackNpc = sortedNpcs[ni];
                                        break;
                                    }
                                }
                                if (fallbackNpc == null && sortedNpcs.Count > 0) fallbackNpc = sortedNpcs[0];
                                rep.Findings.Add(new StudioWorkspaceCrossPackFinding
                                {
                                    Code = "QUEST_GIVER_MISSING_NPC",
                                    Severity = "error",
                                    SourceFileId = fileId,
                                    SourceEntryId = key,
                                    TargetRef = npcId,
                                    CausedByStagedEdit = false,
                                    AutoSyncable = fallbackNpc != null,
                                    SuggestedTarget = fallbackNpc != null ? fallbackNpc.EntryId : string.Empty,
                                    Message = $"{key} references missing giver '{npcId}'.",
                                });
                            }
                        }

                        if (stationRoomsByPack.Count > 0 && def["checkpoints"].IsArray)
                        {
                            var cps = def["checkpoints"].AsArray();
                            for (int ci = 0; ci < cps.Count; ci++)
                            {
                                var cp = cps[ci];
                                if (cp == null || !cp.IsObject) continue;
                                string cpPack = cp.Str("room_pack", string.Empty).Trim();
                                string cpRoom = cp.Str("room_entry", string.Empty).Trim();
                                if (string.IsNullOrEmpty(cpRoom)) cpRoom = cp.Str("room", string.Empty).Trim();
                                if (string.IsNullOrEmpty(cpPack) || string.IsNullOrEmpty(cpRoom)) continue;
                                rep.TotalLinksChecked++;
                                string cpId = cp.Str("id", string.Empty).Trim();
                                if (string.IsNullOrEmpty(cpId)) cpId = $"cp_{ci}";

                                if (!stationRoomSetByPack.TryGetValue(cpPack, out var validSet))
                                {
                                    bool hasSugg = TrySuggestRoom(cpPack, cpRoom, out string sp, out string sr);
                                    rep.Findings.Add(new StudioWorkspaceCrossPackFinding
                                    {
                                        Code = "QUEST_CHECKPOINT_BROKEN_STATION",
                                        Severity = "error",
                                        SourceFileId = fileId,
                                        SourceEntryId = $"{key}/{cpId}",
                                        TargetRef = $"{cpPack}::{cpRoom}",
                                        CausedByStagedEdit = false,
                                        AutoSyncable = hasSugg,
                                        SuggestedTarget = hasSugg ? $"{sp}::{sr}" : string.Empty,
                                        Message = $"{key}/{cpId} references unknown station '{cpPack}'.",
                                    });
                                }
                                else if (!validSet.Contains(cpRoom))
                                {
                                    bool caused = removedRoomSet.Contains($"{cpPack}::{cpRoom}");
                                    bool hasSugg = TrySuggestRoom(cpPack, cpRoom, out string sp, out string sr);
                                    rep.Findings.Add(new StudioWorkspaceCrossPackFinding
                                    {
                                        Code = "QUEST_CHECKPOINT_BROKEN_ROOM",
                                        Severity = "error",
                                        SourceFileId = fileId,
                                        SourceEntryId = $"{key}/{cpId}",
                                        TargetRef = $"{cpPack}::{cpRoom}",
                                        CausedByStagedEdit = caused,
                                        AutoSyncable = hasSugg,
                                        SuggestedTarget = hasSugg ? $"{sp}::{sr}" : string.Empty,
                                        Message = caused
                                            ? $"{key}/{cpId} points to room '{cpRoom}' removed or renamed in staged {cpPack}."
                                            : $"{key}/{cpId} points to missing room '{cpRoom}' in {cpPack}.",
                                    });
                                }
                            }
                        }
                    }
                }
                else if (domain == "relay_network" && stationRoomsByPack.Count > 0)
                {
                    for (int ki = 0; ki < keys.Count; ki++)
                    {
                        var raw = entriesObj[keys[ki]];
                        if (raw == null || !raw.IsObject || raw.Str("kind", string.Empty) != "relay_network" || !raw["def"].IsObject) continue;
                        if (!raw["def"]["nodes"].IsObject) continue;
                        var nodesObj = raw["def"]["nodes"].AsObject();
                        var nodeKeys = new List<string>(nodesObj.Keys);
                        nodeKeys.Sort(StringComparer.Ordinal);
                        for (int ni = 0; ni < nodeKeys.Count; ni++)
                        {
                            string nodeId = nodeKeys[ni];
                            var node = nodesObj[nodeId];
                            if (node == null || !node.IsObject) continue;
                            if (node["place"].IsObject)
                            {
                                string pPack = node["place"].Str("pack", string.Empty).Trim();
                                string pEntry = node["place"].Str("entry", string.Empty).Trim();
                                if (!string.IsNullOrEmpty(pPack) && !string.IsNullOrEmpty(pEntry))
                                {
                                    rep.TotalLinksChecked++;
                                    if (stationRoomSetByPack.TryGetValue(pPack, out var validSet) && !validSet.Contains(pEntry))
                                    {
                                        bool caused = removedRoomSet.Contains($"{pPack}::{pEntry}");
                                        bool hasSugg = TrySuggestRoom(pPack, pEntry, out string sp, out string sr);
                                        rep.Findings.Add(new StudioWorkspaceCrossPackFinding
                                        {
                                            Code = "RELAY_PLACE_BROKEN_ROOM",
                                            Severity = "error",
                                            SourceFileId = fileId,
                                            SourceEntryId = $"{nodeId}.place",
                                            TargetRef = $"{pPack}::{pEntry}",
                                            CausedByStagedEdit = caused,
                                            AutoSyncable = hasSugg,
                                            SuggestedTarget = hasSugg ? $"{sp}::{sr}" : string.Empty,
                                            Message = caused
                                                ? $"Relay node '{nodeId}' host anchor '{pEntry}' was removed or renamed in staged {pPack}."
                                                : $"Relay node '{nodeId}' host anchor '{pEntry}' is missing from {pPack}.",
                                        });
                                    }
                                }
                            }
                            if (node["coverage"].IsArray)
                            {
                                var covArr = node["coverage"].AsArray();
                                for (int ci = 0; ci < covArr.Count; ci++)
                                {
                                    var covItem = covArr[ci];
                                    if (covItem == null || !covItem.IsObject) continue;
                                    string cPack = covItem.Str("pack", string.Empty).Trim();
                                    string cEntry = covItem.Str("entry", string.Empty).Trim();
                                    if (string.IsNullOrEmpty(cPack) || string.IsNullOrEmpty(cEntry)) continue;
                                    rep.TotalLinksChecked++;
                                    if (stationRoomSetByPack.TryGetValue(cPack, out var validSet) && !validSet.Contains(cEntry))
                                    {
                                        bool caused = removedRoomSet.Contains($"{cPack}::{cEntry}");
                                        overlaySummary.RenamedRoomMap.TryGetValue($"{cPack}::{cEntry}", out string renamed);
                                        rep.Findings.Add(new StudioWorkspaceCrossPackFinding
                                        {
                                            Code = "RELAY_COVERAGE_BROKEN_ROOM",
                                            Severity = "warning",
                                            SourceFileId = fileId,
                                            SourceEntryId = $"{nodeId}.coverage",
                                            TargetRef = $"{cPack}::{cEntry}",
                                            CausedByStagedEdit = caused,
                                            AutoSyncable = true,
                                            SuggestedTarget = !string.IsNullOrEmpty(renamed) ? $"{cPack}::{renamed}" : string.Empty,
                                            Message = caused
                                                ? $"Relay node '{nodeId}' coverage room '{cEntry}' was removed or renamed in staged {cPack}."
                                                : $"Relay node '{nodeId}' coverage room '{cEntry}' is missing from {cPack}.",
                                        });
                                    }
                                }
                            }
                        }
                    }
                }
                else if (domain == "industry" && knownGoodIds.Count > 0)
                {
                    for (int ki = 0; ki < keys.Count; ki++)
                    {
                        string key = keys[ki];
                        var raw = entriesObj[key];
                        if (raw == null || !raw.IsObject || raw.Str("kind", string.Empty) != "recipe" || !raw["def"].IsObject) continue;
                        var def = raw["def"];
                        string[] listKeys = { "inputs", "outputs" };
                        for (int lk = 0; lk < listKeys.Length; lk++)
                        {
                            if (!def[listKeys[lk]].IsArray) continue;
                            var arr = def[listKeys[lk]].AsArray();
                            for (int ii = 0; ii < arr.Count; ii++)
                            {
                                var item = arr[ii];
                                if (item == null || !item.IsObject) continue;
                                string comm = item.Str("commodity", string.Empty).Trim();
                                if (string.IsNullOrEmpty(comm)) continue;
                                rep.TotalLinksChecked++;
                                if (!knownGoodIds.Contains(comm))
                                {
                                    bool caused = removedGoodSet.Contains(comm);
                                    bool hasRenamed = overlaySummary.RenamedGoodMap.TryGetValue(comm, out string renamed) && knownGoodIds.Contains(renamed);
                                    rep.Findings.Add(new StudioWorkspaceCrossPackFinding
                                    {
                                        Code = "INDUSTRY_UNKNOWN_GOOD",
                                        Severity = "error",
                                        SourceFileId = fileId,
                                        SourceEntryId = key,
                                        TargetRef = comm,
                                        CausedByStagedEdit = caused,
                                        AutoSyncable = hasRenamed,
                                        SuggestedTarget = hasRenamed ? renamed : string.Empty,
                                        Message = caused
                                            ? $"Recipe '{key}' uses commodity '{comm}' removed or renamed in staged goods catalog."
                                            : $"Recipe '{key}' references unknown commodity '{comm}'.",
                                    });
                                }
                            }
                        }
                    }
                }
                else if ((domain == "space_fit" || domain == "hull_layup") && knownUnitIds.Count > 0)
                {
                    for (int ki = 0; ki < keys.Count; ki++)
                    {
                        string key = keys[ki];
                        var raw = entriesObj[key];
                        if (raw == null || !raw.IsObject || !raw["def"].IsObject) continue;
                        string kind = raw.Str("kind", string.Empty);
                        var def = raw["def"];
                        if (domain == "space_fit" && kind == "space_fit")
                        {
                            string hull = def.Str("hull", string.Empty).Trim();
                            if (string.IsNullOrEmpty(hull)) hull = def.Str("unit", string.Empty).Trim();
                            if (string.IsNullOrEmpty(hull)) continue;
                            rep.TotalLinksChecked++;
                            if (!knownUnitIds.Contains(hull))
                            {
                                rep.Findings.Add(new StudioWorkspaceCrossPackFinding
                                {
                                    Code = "SPACE_FIT_UNKNOWN_UNIT",
                                    Severity = "error",
                                    SourceFileId = fileId,
                                    SourceEntryId = key,
                                    TargetRef = hull,
                                    CausedByStagedEdit = false,
                                    AutoSyncable = false,
                                    Message = $"Space fit '{key}' targets unknown unit '{hull}'.",
                                });
                            }
                        }
                        else if (domain == "hull_layup" && kind == "hull_layup")
                        {
                            string unitId = def.Str("unit", string.Empty).Trim();
                            if (string.IsNullOrEmpty(unitId)) continue;
                            rep.TotalLinksChecked++;
                            if (!knownUnitIds.Contains(unitId))
                            {
                                rep.Findings.Add(new StudioWorkspaceCrossPackFinding
                                {
                                    Code = "HULL_LAYUP_UNKNOWN_UNIT",
                                    Severity = "error",
                                    SourceFileId = fileId,
                                    SourceEntryId = key,
                                    TargetRef = unitId,
                                    CausedByStagedEdit = false,
                                    AutoSyncable = false,
                                    Message = $"Hull layup '{key}' targets unknown unit '{unitId}'.",
                                });
                            }
                        }
                    }
                }
            }

            rep.Findings.Sort((a, b) =>
            {
                int c = (a.CausedByStagedEdit ? 0 : 1).CompareTo(b.CausedByStagedEdit ? 0 : 1);
                if (c != 0) return c;
                int code = string.CompareOrdinal(a.Code, b.Code);
                if (code != 0) return code;
                int sf = string.CompareOrdinal(a.SourceFileId, b.SourceFileId);
                if (sf != 0) return sf;
                int se = string.CompareOrdinal(a.SourceEntryId, b.SourceEntryId);
                if (se != 0) return se;
                return string.CompareOrdinal(a.TargetRef, b.TargetRef);
            });

            rep.BrokenLinksCount = rep.Findings.Count;
            for (int i = 0; i < rep.Findings.Count; i++)
            {
                if (rep.Findings[i].CausedByStagedEdit) rep.CausedByStagedEditCount++;
                if (rep.Findings[i].AutoSyncable) rep.AutoSyncableCount++;
            }
            rep.ConsistencyScore = Math.Max(0, 100 - Math.Min(100, rep.BrokenLinksCount * 15));
            rep.Grade = GradeForScore(rep.ConsistencyScore);
            rep.Clean = rep.BrokenLinksCount == 0;
            rep.Summary = rep.Clean
                ? $"All {rep.TotalLinksChecked} cross-pack link(s) consistent across staged overlay."
                : $"{rep.BrokenLinksCount} broken cross-pack link(s) ({rep.CausedByStagedEditCount} from staged edits, {rep.AutoSyncableCount} auto-syncable).";
            return rep;
        }

        public static StudioWorkspaceCrossPackSyncResult SyncCrossPackRefs(
            IReadOnlyList<StagedContentFile> stagedFiles,
            ContentStudioCatalog baseCatalog = null)
        {
            var reportBefore = AuditCrossPackRefs(stagedFiles, baseCatalog);
            var res = new StudioWorkspaceCrossPackSyncResult
            {
                ReportBefore = reportBefore,
                ReportAfter = reportBefore,
                Summary = "No auto-syncable cross-pack reference repairs needed.",
            };
            if (reportBefore.AutoSyncableCount == 0 || stagedFiles == null || stagedFiles.Count == 0)
                return res;

            var effective = BuildEffectiveCatalog(stagedFiles, baseCatalog);
            var catalog = effective.Catalog;
            var overlaySummary = effective.Summary;

            var stationRoomsByPack = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var stationRoomSetByPack = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var nonEmptyStationPacks = new List<string>();
            for (int i = 0; i < catalog.Stations.Count; i++)
            {
                var st = catalog.Stations[i];
                if (string.IsNullOrEmpty(st.PackId)) continue;
                var list = new List<string>(st.Rooms.Count);
                var set = new HashSet<string>(StringComparer.Ordinal);
                for (int r = 0; r < st.Rooms.Count; r++)
                {
                    list.Add(st.Rooms[r].Id);
                    set.Add(st.Rooms[r].Id);
                }
                stationRoomsByPack[st.PackId] = list;
                stationRoomSetByPack[st.PackId] = set;
                if (list.Count > 0) nonEmptyStationPacks.Add(st.PackId);
            }
            nonEmptyStationPacks.Sort(StringComparer.Ordinal);
            string fallbackStationPack = nonEmptyStationPacks.Count > 0 ? nonEmptyStationPacks[0] : string.Empty;

            var allNpcIds = new HashSet<string>(StringComparer.Ordinal);
            var sortedNpcs = new List<StudioNpcCatalogEntry>(catalog.Npcs);
            sortedNpcs.Sort((a, b) => string.CompareOrdinal(a.EntryId, b.EntryId));
            for (int i = 0; i < sortedNpcs.Count; i++) allNpcIds.Add(sortedNpcs[i].EntryId);

            var knownGoodIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < catalog.Goods.Count; i++) knownGoodIds.Add(catalog.Goods[i].Id);

            bool TryResolveRoom(string packId, string brokenRoomId, out string outPack, out string outRoom)
            {
                if (overlaySummary.RenamedRoomMap.TryGetValue($"{packId}::{brokenRoomId}", out string renamed) &&
                    stationRoomSetByPack.TryGetValue(packId, out var pSet) &&
                    pSet.Contains(renamed))
                {
                    outPack = packId;
                    outRoom = renamed;
                    return true;
                }
                if (stationRoomsByPack.TryGetValue(packId, out var packRooms) && packRooms.Count > 0)
                {
                    outPack = packId;
                    outRoom = PickAnchorRoom(packRooms);
                    return true;
                }
                if (!string.IsNullOrEmpty(fallbackStationPack))
                {
                    outPack = fallbackStationPack;
                    outRoom = PickAnchorRoom(stationRoomsByPack[fallbackStationPack]);
                    return true;
                }
                outPack = string.Empty;
                outRoom = string.Empty;
                return false;
            }

            var sorted = new List<StagedContentFile>(stagedFiles);
            sorted.Sort((a, b) => string.CompareOrdinal(a.Id ?? string.Empty, b.Id ?? string.Empty));
            var nextFiles = new List<StagedContentFile>(sorted.Count);

            for (int fi = 0; fi < sorted.Count; fi++)
            {
                var f = sorted[fi];
                if (f.CurrentDoc == null || !f.CurrentDoc.IsObject || !f.CurrentDoc["entries"].IsObject)
                {
                    nextFiles.Add(f);
                    continue;
                }
                string fileId = f.Id ?? string.Empty;
                string domain = TacSimWorkspaceQualityRollupModel.DetectPackDomain(f.CurrentDoc, f.RepoPath ?? string.Empty);
                var cloned = f.CurrentDoc.Clone();
                var entriesObj = cloned["entries"].AsObject();
                var keys = new List<string>(entriesObj.Keys);
                keys.Sort(StringComparer.Ordinal);
                string packId = ReadManifestId(cloned, fileId);
                bool fileChanged = false;

                if ((domain == "cast" || domain == "charter") && stationRoomsByPack.Count > 0)
                {
                    string defaultRoomPack = packId.StartsWith("tacsim.cast.", StringComparison.Ordinal)
                        ? "neighborhood." + packId.Substring("tacsim.cast.".Length)
                        : "neighborhood.ceres_freeport";
                    for (int ki = 0; ki < keys.Count; ki++)
                    {
                        var raw = entriesObj[keys[ki]];
                        if (raw == null || !raw.IsObject || raw.Str("kind", string.Empty) != "npc" || !raw["def"].IsObject) continue;
                        var defObj = raw["def"].AsObject();
                        string roomPack = raw["def"].Str("room_pack", string.Empty).Trim();
                        if (string.IsNullOrEmpty(roomPack)) roomPack = defaultRoomPack;
                        string room = raw["def"].Str("room", string.Empty).Trim();
                        string roomNorm = !string.IsNullOrEmpty(roomPack) && room.StartsWith(roomPack + ".", StringComparison.Ordinal)
                            ? room.Substring(roomPack.Length + 1)
                            : room;
                        if (!stationRoomSetByPack.TryGetValue(roomPack, out var validSet) || (!validSet.Contains(room) && !validSet.Contains(roomNorm)))
                        {
                            if (TryResolveRoom(roomPack, roomNorm, out string sp, out string sr))
                            {
                                defObj["room_pack"] = JsonNode.FromString(sp);
                                defObj["room"] = JsonNode.FromString(sr);
                                res.NpcRoomsSynced++;
                                fileChanged = true;
                            }
                        }
                    }
                }
                else if (domain == "quest")
                {
                    for (int ki = 0; ki < keys.Count; ki++)
                    {
                        var raw = entriesObj[keys[ki]];
                        if (raw == null || !raw.IsObject || raw.Str("kind", string.Empty) != "quest" || !raw["def"].IsObject) continue;
                        var def = raw["def"];
                        var defObj = def.AsObject();
                        string npcId = def.Str("npc", string.Empty).Trim();
                        string npcPack = def.Str("npc_pack", string.Empty).Trim();
                        if (allNpcIds.Count > 0 && !string.IsNullOrEmpty(npcId) && !allNpcIds.Contains(npcId))
                        {
                            StudioNpcCatalogEntry fallbackNpc = null;
                            for (int ni = 0; ni < sortedNpcs.Count; ni++)
                            {
                                if (sortedNpcs[ni].RoomPack == npcPack || sortedNpcs[ni].PackId == npcPack)
                                {
                                    fallbackNpc = sortedNpcs[ni];
                                    break;
                                }
                            }
                            if (fallbackNpc == null && sortedNpcs.Count > 0) fallbackNpc = sortedNpcs[0];
                            if (fallbackNpc != null)
                            {
                                defObj["npc"] = JsonNode.FromString(fallbackNpc.EntryId);
                                res.QuestRefsSynced++;
                                fileChanged = true;
                            }
                        }
                        if (stationRoomsByPack.Count > 0 && def["checkpoints"].IsArray)
                        {
                            var cps = def["checkpoints"].AsArray();
                            for (int ci = 0; ci < cps.Count; ci++)
                            {
                                var cp = cps[ci];
                                if (cp == null || !cp.IsObject) continue;
                                var cpObj = cp.AsObject();
                                string cpPack = cp.Str("room_pack", string.Empty).Trim();
                                bool hasRoomEntry = !string.IsNullOrEmpty(cp.Str("room_entry", string.Empty).Trim());
                                string cpRoom = hasRoomEntry ? cp.Str("room_entry", string.Empty).Trim() : cp.Str("room", string.Empty).Trim();
                                if (string.IsNullOrEmpty(cpPack) || string.IsNullOrEmpty(cpRoom)) continue;
                                if (!stationRoomSetByPack.TryGetValue(cpPack, out var validSet) || !validSet.Contains(cpRoom))
                                {
                                    if (TryResolveRoom(cpPack, cpRoom, out string sp, out string sr))
                                    {
                                        cpObj["room_pack"] = JsonNode.FromString(sp);
                                        if (hasRoomEntry || cpObj.ContainsKey("room_entry"))
                                            cpObj["room_entry"] = JsonNode.FromString(sr);
                                        else
                                            cpObj["room"] = JsonNode.FromString(sr);
                                        res.QuestRefsSynced++;
                                        fileChanged = true;
                                    }
                                }
                            }
                        }
                    }
                }
                else if (domain == "relay_network" && stationRoomsByPack.Count > 0)
                {
                    for (int ki = 0; ki < keys.Count; ki++)
                    {
                        var raw = entriesObj[keys[ki]];
                        if (raw == null || !raw.IsObject || raw.Str("kind", string.Empty) != "relay_network" || !raw["def"].IsObject) continue;
                        if (!raw["def"]["nodes"].IsObject) continue;
                        var nodesObj = raw["def"]["nodes"].AsObject();
                        var nodeKeys = new List<string>(nodesObj.Keys);
                        nodeKeys.Sort(StringComparer.Ordinal);
                        for (int ni = 0; ni < nodeKeys.Count; ni++)
                        {
                            var node = nodesObj[nodeKeys[ni]];
                            if (node == null || !node.IsObject) continue;
                            if (node["place"].IsObject)
                            {
                                var placeObj = node["place"].AsObject();
                                string pPack = node["place"].Str("pack", string.Empty).Trim();
                                string pEntry = node["place"].Str("entry", string.Empty).Trim();
                                if (!string.IsNullOrEmpty(pPack) && !string.IsNullOrEmpty(pEntry) &&
                                    stationRoomSetByPack.TryGetValue(pPack, out var validSet) && !validSet.Contains(pEntry))
                                {
                                    if (TryResolveRoom(pPack, pEntry, out string sp, out string sr))
                                    {
                                        placeObj["pack"] = JsonNode.FromString(sp);
                                        placeObj["entry"] = JsonNode.FromString(sr);
                                        res.RelayRefsSynced++;
                                        fileChanged = true;
                                    }
                                }
                            }
                            if (node["coverage"].IsArray)
                            {
                                var covArr = node["coverage"].AsArray();
                                var seen = new HashSet<string>(StringComparer.Ordinal);
                                var nextCov = JsonNode.NewArray();
                                var nextList = nextCov.AsArray();
                                bool covChanged = false;
                                for (int ci = 0; ci < covArr.Count; ci++)
                                {
                                    var covItem = covArr[ci];
                                    if (covItem == null || !covItem.IsObject)
                                    {
                                        nextList.Add(covItem);
                                        continue;
                                    }
                                    string cPack = covItem.Str("pack", string.Empty).Trim();
                                    string cEntry = covItem.Str("entry", string.Empty).Trim();
                                    if (!string.IsNullOrEmpty(cPack) && !string.IsNullOrEmpty(cEntry) &&
                                        stationRoomSetByPack.TryGetValue(cPack, out var validSet) && !validSet.Contains(cEntry))
                                    {
                                        if (overlaySummary.RenamedRoomMap.TryGetValue($"{cPack}::{cEntry}", out string renamed) && validSet.Contains(renamed))
                                        {
                                            string dk = $"{cPack}::{renamed}";
                                            if (seen.Add(dk))
                                            {
                                                var repl = covItem.Clone();
                                                repl.AsObject()["pack"] = JsonNode.FromString(cPack);
                                                repl.AsObject()["entry"] = JsonNode.FromString(renamed);
                                                nextList.Add(repl);
                                            }
                                        }
                                        res.RelayRefsSynced++;
                                        covChanged = true;
                                    }
                                    else
                                    {
                                        string dk = $"{cPack}::{cEntry}";
                                        if (seen.Add(dk)) nextList.Add(covItem.Clone());
                                    }
                                }
                                if (covChanged)
                                {
                                    node.AsObject()["coverage"] = nextCov;
                                    fileChanged = true;
                                }
                            }
                        }
                    }
                }
                else if (domain == "industry" && knownGoodIds.Count > 0)
                {
                    for (int ki = 0; ki < keys.Count; ki++)
                    {
                        var raw = entriesObj[keys[ki]];
                        if (raw == null || !raw.IsObject || raw.Str("kind", string.Empty) != "recipe" || !raw["def"].IsObject) continue;
                        var def = raw["def"];
                        string[] listKeys = { "inputs", "outputs" };
                        for (int lk = 0; lk < listKeys.Length; lk++)
                        {
                            if (!def[listKeys[lk]].IsArray) continue;
                            var arr = def[listKeys[lk]].AsArray();
                            for (int ii = 0; ii < arr.Count; ii++)
                            {
                                var item = arr[ii];
                                if (item == null || !item.IsObject) continue;
                                string comm = item.Str("commodity", string.Empty).Trim();
                                if (!string.IsNullOrEmpty(comm) && !knownGoodIds.Contains(comm) &&
                                    overlaySummary.RenamedGoodMap.TryGetValue(comm, out string renamed) && knownGoodIds.Contains(renamed))
                                {
                                    item.AsObject()["commodity"] = JsonNode.FromString(renamed);
                                    res.GoodRefsSynced++;
                                    fileChanged = true;
                                }
                            }
                        }
                    }
                }

                if (fileChanged)
                {
                    res.UpdatedDocs.Add(new TacSimPrReadinessModel.StudioWorkspaceDocUpdate
                    {
                        Id = fileId,
                        NextDoc = cloned,
                    });
                    nextFiles.Add(new StagedContentFile
                    {
                        Id = f.Id,
                        RepoPath = f.RepoPath,
                        BaselinePrettyJson = f.BaselinePrettyJson,
                        CurrentDoc = cloned,
                        LatchedVersion = f.LatchedVersion,
                        PreserveHistorical = f.PreserveHistorical,
                    });
                }
                else
                {
                    nextFiles.Add(f);
                }
            }

            res.LinksRepaired = res.NpcRoomsSynced + res.QuestRefsSynced + res.RelayRefsSynced + res.GoodRefsSynced;
            res.Synced = res.LinksRepaired > 0;
            res.SyncedFilesCount = res.UpdatedDocs.Count;
            res.ReportAfter = res.Synced ? AuditCrossPackRefs(nextFiles, baseCatalog) : reportBefore;
            res.Summary = res.Synced
                ? $"Synced {res.LinksRepaired} cross-pack ref(s) across {res.SyncedFilesCount} file(s) — consistency {reportBefore.ConsistencyScore}% -> {res.ReportAfter.ConsistencyScore}%."
                : "No auto-syncable cross-pack reference repairs needed.";
            return res;
        }
    }
}
