using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    public enum ContentStudioTab
    {
        Stations = 0,
        Npcs = 1,
        Quests = 2,
        Units = 3,
        Looks = 4,
        Components = 5,
        Corridor = 6,
        Workspace = 7
    }

    public enum ComponentDocShape
    {
        Unknown = 0,
        RulesPack = 1,
        GoodsTable = 2,
        ResourceTable = 3,
        ToolDef = 4,
        MindScript = 5,
        WorkshopTariff = 6,
        CabTemplates = 7,
        RaidersTable = 8,
        ProvingScenarios = 9,
        PicketCast = 10,
        RelayService = 11,
        ProvingConduct = 12,
        MindEnvelope = 13,
        MindManifest = 14
    }

    public sealed class StudioPortEntry
    {
        public string Id = string.Empty;
        public string Venue = string.Empty;
        public string Location = string.Empty;
        public string Area = string.Empty;
        public string Gallery = string.Empty;
        public readonly Dictionary<string, string> Rooms = new Dictionary<string, string>(StringComparer.Ordinal);
        public readonly List<string> Orgs = new List<string>();
        public readonly List<string> Vendors = new List<string>();
    }

    public sealed class StudioRoomEntry
    {
        public string Id = string.Empty;
        public string Name = string.Empty;
        public string Zone = string.Empty;
        public string Kind = "indoor";
        public string Access = string.Empty;
        public int FloorIndex;
        public bool HasRect;
        public float X0, Y0, X1, Y1;
        public readonly List<string> Tags = new List<string>();
        public readonly List<string> Markers = new List<string>();
        public readonly List<string> Details = new List<string>();
    }

    public sealed class StudioStationFloorEntry
    {
        public string Structure = string.Empty;
        public int Index;
        public string Name = "Deck";
        public double ZOffsetM;
        public double HeightM = 4.0;
    }

    public sealed class StudioStationItemEntry
    {
        public string Id = string.Empty;
        public string Name = string.Empty;
        public string Room = string.Empty;
    }

    public sealed class StudioStationEntry
    {
        public string PackId = string.Empty;
        public string Name = string.Empty;
        public string Category = "station";
        public string RepoPath = string.Empty;
        public int Version = 1;
        public int? LatchedVersion;
        public int ExitCount;
        public int FeatureCount;
        public readonly List<StudioStationFloorEntry> Floors = new List<StudioStationFloorEntry>();
        public readonly List<StudioStationItemEntry> Items = new List<StudioStationItemEntry>();
        public readonly List<StudioRoomEntry> Rooms = new List<StudioRoomEntry>();
    }

    public sealed class StudioNpcCatalogEntry
    {
        public string PackId = string.Empty;
        public string EntryId = string.Empty;
        public string Name = string.Empty;
        public string RoomPack = string.Empty;
        public string Room = string.Empty;
        public string Tier = "minor";
        public string Role = "station";
        /// <summary>A traveler's authored route, when the server sends it.</summary>
        public string Origin = string.Empty;
        public string Destination = string.Empty;
        public int QuestCount;
        public bool CodeBound;
        public bool Latched;
        public readonly List<string> Interfaces = new List<string>();
        public readonly List<string> CommandRefs = new List<string>();
        public readonly List<string> Tags = new List<string>();
        public readonly List<string> CodeBindings = new List<string>();
    }

    public sealed class StudioLorePoolEntry
    {
        public string PackId = string.Empty;
        public string EntryId = string.Empty;
        public string Tag = string.Empty;
        public int EntryCount;
    }

    public sealed class StudioGoodEntry
    {
        public string Id = string.Empty;
        public string Label = string.Empty;
        public string Family = string.Empty;
        public string GoodClass = string.Empty;
        public string LedgerUnit = string.Empty;
        public string QuoteUnit = string.Empty;
        public string Stowage = "stow.bulk";
        public double ReferenceMajor;
        public readonly Dictionary<string, double> Measures = new Dictionary<string, double>(StringComparer.Ordinal);
    }

    public sealed class StudioPackSummary
    {
        public string Id = string.Empty;
        public string RepoPath = string.Empty;
        public string Family = string.Empty;
        public string Kind = string.Empty;
        public int Version = 1;
        public int EntryCount;
        public int? LatchedVersion;
        public bool Retired;
        /// <summary>Only this world has the pack: the repository that the server was built from does not.</summary>
        public bool LiveOnly;
    }

    public sealed class StudioSpaceClusterEntry
    {
        public string Id = string.Empty;
        public string Title = string.Empty;
        public string Jurisdiction = string.Empty;
        public int RockCount;
    }

    public sealed class StudioUnitCatalogEntry
    {
        public string PackId = string.Empty;
        public string RepoPath = string.Empty;
        public string UnitId = string.Empty;
        public string Label = string.Empty;
        public string UnitClass = string.Empty;
        public bool IsShip;
        public int TotalArmor;
        public int TotalInternals;
        public int SectionCount;
        public readonly List<string> Sections = new List<string>();
        public readonly Dictionary<string, List<string>> SectionFacets = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        public int WeaponCount;
        public readonly List<string> WeaponSlots = new List<string>();
        public int InteriorRoomCount;
        public double DryMassT;
    }

    public sealed class StudioLookCatalogEntry
    {
        public string Id = string.Empty;
        public string RepoPath = string.Empty;
        public string Label = string.Empty;
        public string Short = string.Empty;
        public string Model = string.Empty;
        public int SizeWidthCm;
        public int SizeHeightCm;
        public readonly List<string> Units = new List<string>();
        public bool HasDoll;
        public string DollView = string.Empty;
        public int DollWidth;
        public int DollHeight;
        public bool HasSprites;
    }

    public sealed class StudioModelCatalogEntry
    {
        public string Id = string.Empty;
        public int SizeWidthCm;
        public int SizeHeightCm;
        public string AssetPack = string.Empty;
        public long Bytes;
        public bool HasSheet;
    }

    public sealed class ContentStudioCatalog
    {
        public readonly List<StudioPortEntry> Ports = new List<StudioPortEntry>();
        public readonly List<StudioStationEntry> Stations = new List<StudioStationEntry>();
        public readonly List<StudioNpcCatalogEntry> Npcs = new List<StudioNpcCatalogEntry>();
        public readonly List<StudioLorePoolEntry> LorePools = new List<StudioLorePoolEntry>();
        public readonly List<StudioGoodEntry> Goods = new List<StudioGoodEntry>();
        public readonly List<string> Interfaces = new List<string>();
        public readonly List<string> CommandRefs = new List<string>();
        public readonly List<StudioSpaceClusterEntry> SpaceClusters = new List<StudioSpaceClusterEntry>();
        public readonly List<string> OuterBodies = new List<string>();
        public readonly List<StudioPackSummary> Packs = new List<StudioPackSummary>();
        public readonly List<StudioUnitCatalogEntry> Units = new List<StudioUnitCatalogEntry>();
        public readonly List<StudioLookCatalogEntry> Looks = new List<StudioLookCatalogEntry>();
        public readonly List<StudioModelCatalogEntry> Models = new List<StudioModelCatalogEntry>();
        public StudioAuditSummary Audit;
        /// <summary>The server's gun, ammunition and space mount packs, as far as they are read.</summary>
        public readonly List<JsonNode> GunPacks = new List<JsonNode>();
        public bool GunPacksUnread;
        /// <summary>The last read of them failed. The next catalog reads them again.</summary>
        public bool GunPacksFailed;

        public static ContentStudioCatalog Empty()
        {
            var c = new ContentStudioCatalog();
            c.Interfaces.AddRange(new[] { "hire", "passenger", "quest", "help", "coop" });
            c.CommandRefs.AddRange(new[] { "+sortie", "+passage", "+ship", "+quest", "+market", "+coop" });
            return c;
        }

        public static ContentStudioCatalog Parse(JsonNode raw)
        {
            if (raw == null || !raw.IsObject)
                return Empty();

            var cat = new ContentStudioCatalog();

            var portsArr = raw["ports"].AsArray();
            if (portsArr != null)
            {
                for (int i = 0; i < portsArr.Count; i++)
                {
                    var p = portsArr[i];
                    if (!p.IsObject) continue;
                    var entry = new StudioPortEntry
                    {
                        Id = p.Str("id", string.Empty),
                        Venue = p.Str("venue", string.Empty),
                        Location = p.Str("location", string.Empty),
                        Area = p.Str("area", string.Empty),
                        Gallery = p.Str("gallery", string.Empty),
                    };
                    var roomsObj = p["rooms"].AsObject();
                    if (roomsObj != null)
                    {
                        foreach (var kv in roomsObj)
                            entry.Rooms[kv.Key] = kv.Value.AsString(string.Empty);
                    }
                    ReadStringList(p["orgs"], entry.Orgs);
                    ReadStringList(p["vendors"], entry.Vendors);
                    cat.Ports.Add(entry);
                }
            }

            var stationsArr = raw["stations"].AsArray();
            if (stationsArr != null)
            {
                for (int i = 0; i < stationsArr.Count; i++)
                {
                    var s = stationsArr[i];
                    if (!s.IsObject) continue;
                    var st = new StudioStationEntry
                    {
                        PackId = s.Str("pack_id", string.Empty),
                        Name = s.Str("name", string.Empty),
                        Category = s.Str("category", "station"),
                        RepoPath = s.Str("repo_path", string.Empty),
                        Version = s.Int("version", 1),
                        LatchedVersion = s.ContainsKey("latched_version") && !s["latched_version"].IsNull
                            ? (int?)s.Int("latched_version", 1)
                            : null,
                        ExitCount = s.Int("exit_count", 0),
                        FeatureCount = s.Int("feature_count", 0),
                    };
                    var floorsArr = s["floors"].AsArray();
                    if (floorsArr != null)
                    {
                        for (int f = 0; f < floorsArr.Count; f++)
                        {
                            var fl = floorsArr[f];
                            if (!fl.IsObject) continue;
                            st.Floors.Add(new StudioStationFloorEntry
                            {
                                Structure = fl.Str("structure", string.Empty),
                                Index = fl.Int("index", 0),
                                Name = fl.Str("name", "Deck"),
                                ZOffsetM = fl.Double("z_offset_m", 0.0),
                                HeightM = fl.Double("height_m", 4.0),
                            });
                        }
                    }
                    var itemsArr = s["items"].AsArray();
                    if (itemsArr != null)
                    {
                        for (int it = 0; it < itemsArr.Count; it++)
                        {
                            var itemNode = itemsArr[it];
                            if (!itemNode.IsObject) continue;
                            st.Items.Add(new StudioStationItemEntry
                            {
                                Id = itemNode.Str("id", string.Empty),
                                Name = itemNode.Str("name", string.Empty),
                                Room = itemNode.Str("room", string.Empty),
                            });
                        }
                    }
                    var roomsArr = s["rooms"].AsArray();
                    if (roomsArr != null)
                    {
                        for (int r = 0; r < roomsArr.Count; r++)
                        {
                            var rn = roomsArr[r];
                            if (!rn.IsObject) continue;
                            var room = new StudioRoomEntry
                            {
                                Id = rn.Str("id", string.Empty),
                                Name = rn.Str("name", string.Empty),
                                Zone = rn.Str("zone", string.Empty),
                                Kind = rn.Str("kind", "indoor"),
                                Access = rn.Str("access", string.Empty),
                                FloorIndex = rn.Int("floor", 0),
                            };
                            var rectArr = rn["rect"].AsArray();
                            if (rectArr != null && rectArr.Count == 4)
                            {
                                room.HasRect = true;
                                room.X0 = rectArr[0].AsFloat(0f);
                                room.Y0 = rectArr[1].AsFloat(0f);
                                room.X1 = rectArr[2].AsFloat(0f);
                                room.Y1 = rectArr[3].AsFloat(0f);
                            }
                            ReadStringList(rn["tags"], room.Tags);
                            ReadStringList(rn["markers"], room.Markers);
                            ReadStringList(rn["details"], room.Details);
                            st.Rooms.Add(room);
                        }
                    }
                    cat.Stations.Add(st);
                }
            }

            var npcsArr = raw["npcs"].AsArray();
            if (npcsArr != null)
            {
                for (int i = 0; i < npcsArr.Count; i++)
                {
                    var n = npcsArr[i];
                    if (!n.IsObject) continue;
                    var npc = new StudioNpcCatalogEntry
                    {
                        PackId = n.Str("pack_id", string.Empty),
                        EntryId = n.Str("entry_id", string.Empty),
                        Name = n.Str("name", string.Empty),
                        RoomPack = n.Str("room_pack", string.Empty),
                        Room = n.Str("room", string.Empty),
                        Tier = n.Str("tier", "minor"),
                        Role = n.Str("role", "station"),
                        Origin = n.Str("origin", string.Empty),
                        Destination = n.Str("destination", string.Empty),
                        QuestCount = n.Int("quest_count", 0),
                        CodeBound = n.Bool("code_bound", false),
                        Latched = n.Bool("latched", false),
                    };
                    ReadStringList(n["interfaces"], npc.Interfaces);
                    ReadStringList(n["command_refs"], npc.CommandRefs);
                    ReadStringList(n["tags"], npc.Tags);
                    ReadStringList(n["code_bindings"], npc.CodeBindings);
                    cat.Npcs.Add(npc);
                }
            }

            var loreArr = raw["lore_pools"].AsArray();
            if (loreArr != null)
            {
                for (int i = 0; i < loreArr.Count; i++)
                {
                    var l = loreArr[i];
                    if (!l.IsObject) continue;
                    cat.LorePools.Add(new StudioLorePoolEntry
                    {
                        PackId = l.Str("pack_id", string.Empty),
                        EntryId = l.Str("entry_id", string.Empty),
                        Tag = l.Str("tag", string.Empty),
                        EntryCount = l.Int("entry_count", 0),
                    });
                }
            }

            var goodsArr = raw["goods"].AsArray();
            if (goodsArr != null)
            {
                for (int i = 0; i < goodsArr.Count; i++)
                {
                    var g = goodsArr[i];
                    if (!g.IsObject) continue;
                    var good = new StudioGoodEntry
                    {
                        Id = g.Str("id", string.Empty),
                        Label = g.Str("label", string.Empty),
                        Family = g.Str("family", string.Empty),
                        GoodClass = g.Str("class", string.Empty),
                        LedgerUnit = g.Str("ledger_unit", string.Empty),
                        QuoteUnit = g.Str("quote_unit", string.Empty),
                        Stowage = g.Str("stowage", "stow.bulk"),
                        ReferenceMajor = g.Double("reference_major", 0.0),
                    };
                    var mObj = g["measures"].AsObject();
                    if (mObj != null)
                    {
                        foreach (var kv in mObj)
                            good.Measures[kv.Key] = kv.Value.AsDouble(0.0);
                    }
                    cat.Goods.Add(good);
                }
            }

            ReadStringList(raw["interfaces"], cat.Interfaces);
            ReadStringList(raw["command_refs"], cat.CommandRefs);
            ReadStringList(raw["outer_bodies"], cat.OuterBodies);

            var clustersArr = raw["space_clusters"].AsArray();
            if (clustersArr != null)
            {
                for (int i = 0; i < clustersArr.Count; i++)
                {
                    var c = clustersArr[i];
                    if (!c.IsObject) continue;
                    cat.SpaceClusters.Add(new StudioSpaceClusterEntry
                    {
                        Id = c.Str("id", string.Empty),
                        Title = c.Str("title", string.Empty),
                        Jurisdiction = c.Str("jurisdiction", string.Empty),
                        RockCount = c.Int("rock_count", 0),
                    });
                }
            }

            var packsArr = raw["packs"].AsArray();
            if (packsArr != null)
            {
                for (int i = 0; i < packsArr.Count; i++)
                {
                    var pk = packsArr[i];
                    if (!pk.IsObject) continue;
                    cat.Packs.Add(new StudioPackSummary
                    {
                        Id = pk.Str("id", string.Empty),
                        RepoPath = pk.Str("repo_path", string.Empty),
                        Family = pk.Str("family", string.Empty),
                        Kind = pk.Str("kind", string.Empty),
                        Version = pk.Int("version", 1),
                        EntryCount = pk.Int("entry_count", 0),
                        LatchedVersion = pk.ContainsKey("latched_version") && !pk["latched_version"].IsNull
                            ? (int?)pk.Int("latched_version", 1)
                            : null,
                        Retired = pk.Bool("retired", false),
                        LiveOnly = pk.Bool("live_only", false),
                    });
                }
            }

            var unitsArr = raw["units"].AsArray();
            if (unitsArr != null)
            {
                for (int i = 0; i < unitsArr.Count; i++)
                {
                    var u = unitsArr[i];
                    if (!u.IsObject) continue;
                    var unitEntry = new StudioUnitCatalogEntry
                    {
                        PackId = u.Str("pack_id", string.Empty),
                        RepoPath = u.Str("repo_path", string.Empty),
                        UnitId = u.Str("unit_id", string.Empty),
                        Label = u.Str("label", string.Empty),
                        UnitClass = u.Str("class", string.Empty),
                        IsShip = u.Bool("is_ship", false),
                        TotalArmor = u.Int("total_armor", 0),
                        TotalInternals = u.Int("total_internals", 0),
                        SectionCount = u.Int("section_count", 0),
                        WeaponCount = u.Int("weapon_count", 0),
                        InteriorRoomCount = u.Int("interior_room_count", 0),
                        DryMassT = u.Double("dry_mass_t", 0.0),
                    };
                    ReadStringList(u["sections"], unitEntry.Sections);
                    ReadStringList(u["weapon_slots"], unitEntry.WeaponSlots);
                    var sfObj = u["section_facets"].AsObject();
                    if (sfObj != null)
                    {
                        foreach (var kv in sfObj)
                        {
                            var fl = new List<string>();
                            ReadStringList(kv.Value, fl);
                            unitEntry.SectionFacets[kv.Key] = fl;
                        }
                    }
                    cat.Units.Add(unitEntry);
                }
            }

            var looksArr = raw["looks"].AsArray();
            if (looksArr != null)
            {
                for (int i = 0; i < looksArr.Count; i++)
                {
                    var lk = looksArr[i];
                    if (!lk.IsObject) continue;
                    var entry = new StudioLookCatalogEntry
                    {
                        Id = lk.Str("id", string.Empty),
                        RepoPath = lk.Str("repo_path", string.Empty),
                        Label = lk.Str("label", string.Empty),
                        Short = lk.Str("short", string.Empty),
                        Model = lk.Str("model", string.Empty),
                        HasDoll = lk.Bool("has_doll", false),
                        DollView = lk.Str("doll_view", string.Empty),
                        HasSprites = lk.Bool("has_sprites", false),
                    };
                    var sz = lk["size_cm"].AsArray();
                    if (sz != null && sz.Count >= 2)
                    {
                        entry.SizeWidthCm = sz[0].AsInt(0);
                        entry.SizeHeightCm = sz[1].AsInt(0);
                    }
                    var ds = lk["doll_size"].AsArray();
                    if (ds != null && ds.Count >= 2)
                    {
                        entry.DollWidth = ds[0].AsInt(0);
                        entry.DollHeight = ds[1].AsInt(0);
                    }
                    ReadStringList(lk["units"], entry.Units);
                    cat.Looks.Add(entry);
                }
            }

            var modelsArr = raw["models"].AsArray();
            if (modelsArr != null)
            {
                for (int i = 0; i < modelsArr.Count; i++)
                {
                    var m = modelsArr[i];
                    if (!m.IsObject) continue;
                    var entry = new StudioModelCatalogEntry
                    {
                        Id = m.Str("id", string.Empty),
                        AssetPack = m.Str("asset_pack", string.Empty),
                        Bytes = m.Long("bytes", 0L),
                        HasSheet = m.Bool("has_sheet", false),
                    };
                    var sz = m["size_cm"].AsArray();
                    if (sz != null && sz.Count >= 2)
                    {
                        entry.SizeWidthCm = sz[0].AsInt(0);
                        entry.SizeHeightCm = sz[1].AsInt(0);
                    }
                    cat.Models.Add(entry);
                }
            }

            if (raw["audit"].IsObject)
                cat.Audit = StudioAuditSummary.Parse(raw["audit"]);

            return cat;
        }

        public List<StudioPackSummary> FilterPacksForTab(ContentStudioTab tab)
        {
            var result = new List<StudioPackSummary>();
            for (int i = 0; i < Packs.Count; i++)
            {
                var p = Packs[i];
                bool match = false;
                switch (tab)
                {
                    case ContentStudioTab.Stations:
                        match = p.Id.StartsWith("neighborhood.", StringComparison.Ordinal) ||
                                p.RepoPath.StartsWith("atlas/neighborhood.", StringComparison.Ordinal);
                        break;
                    case ContentStudioTab.Npcs:
                        match = string.Equals(p.Family, "npc", StringComparison.Ordinal);
                        break;
                    case ContentStudioTab.Quests:
                        match = string.Equals(p.Family, "quest", StringComparison.Ordinal);
                        break;
                    case ContentStudioTab.Units:
                        match = string.Equals(p.Family, "unit", StringComparison.Ordinal) ||
                                p.RepoPath.StartsWith("units/", StringComparison.Ordinal);
                        break;
                    case ContentStudioTab.Looks:
                        match = string.Equals(p.Family, "look", StringComparison.Ordinal) ||
                                p.RepoPath.StartsWith("crates/mush-pixel/looks/", StringComparison.Ordinal);
                        break;
                    case ContentStudioTab.Components:
                        match = string.Equals(p.Family, "component", StringComparison.Ordinal);
                        break;
                    case ContentStudioTab.Corridor:
                        match = string.Equals(p.Family, "corridor", StringComparison.Ordinal);
                        break;
                    case ContentStudioTab.Workspace:
                        match = true;
                        break;
                }
                if (match)
                    result.Add(p);
            }
            return result;
        }

        /// <summary>
        /// Infer the owning Content Studio sub-tab for a document (live catalog or newly staged)
        /// so jumping from Workspace or Project Audit lands on the matching visual editor.
        /// </summary>
        public ContentStudioTab InferTabForPack(string packId, string repoPath = "", string family = "")
        {
            string id = (packId ?? string.Empty).Trim();
            string path = (repoPath ?? string.Empty).Trim().Replace('\\', '/').TrimStart('/');
            string fam = (family ?? string.Empty).Trim().ToLowerInvariant();
            if ((string.IsNullOrEmpty(path) || string.IsNullOrEmpty(fam)) && !string.IsNullOrEmpty(id))
            {
                for (int i = 0; i < Packs.Count; i++)
                {
                    if (string.Equals(Packs[i].Id, id, StringComparison.Ordinal))
                    {
                        if (string.IsNullOrEmpty(path))
                            path = (Packs[i].RepoPath ?? string.Empty).Trim().Replace('\\', '/').TrimStart('/');
                        if (string.IsNullOrEmpty(fam))
                            fam = (Packs[i].Family ?? string.Empty).Trim().ToLowerInvariant();
                        break;
                    }
                }
            }
            string rel = path.StartsWith("crates/tacsim/content/", StringComparison.Ordinal)
                ? path.Substring("crates/tacsim/content/".Length)
                : path;
            string relLower = rel.ToLowerInvariant();
            string pathLower = path.ToLowerInvariant();

            if (id.StartsWith("neighborhood.", StringComparison.Ordinal) ||
                relLower.StartsWith("atlas/neighborhood.", StringComparison.Ordinal))
            {
                return ContentStudioTab.Stations;
            }
            if (fam == "look" ||
                pathLower.StartsWith("crates/mush-pixel/looks/", StringComparison.Ordinal) ||
                id.StartsWith("look.", StringComparison.Ordinal))
            {
                return ContentStudioTab.Looks;
            }
            if (fam == "unit" ||
                relLower.StartsWith("units/", StringComparison.Ordinal) ||
                id.StartsWith("tacsim.unit.", StringComparison.Ordinal))
            {
                return ContentStudioTab.Units;
            }
            if (fam == "quest" ||
                relLower.StartsWith("quests/", StringComparison.Ordinal) ||
                id.StartsWith("tacsim.quests.", StringComparison.Ordinal))
            {
                return ContentStudioTab.Quests;
            }
            if (fam == "npc" ||
                relLower.StartsWith("cast/", StringComparison.Ordinal) ||
                relLower.StartsWith("crew/", StringComparison.Ordinal) ||
                relLower.StartsWith("passengers/", StringComparison.Ordinal) ||
                relLower.StartsWith("lore/", StringComparison.Ordinal))
            {
                return ContentStudioTab.Npcs;
            }
            // The relay service lies beside the relay network, but the component view edits it.
            if (fam == "component") return ContentStudioTab.Components;
            if (fam == "corridor" ||
                relLower.StartsWith("atlas/", StringComparison.Ordinal) ||
                relLower.StartsWith("corridor/", StringComparison.Ordinal) ||
                relLower.StartsWith("ports/", StringComparison.Ordinal) ||
                relLower.StartsWith("relays/", StringComparison.Ordinal) ||
                relLower.StartsWith("lane/", StringComparison.Ordinal) ||
                relLower.StartsWith("lanes/", StringComparison.Ordinal) ||
                relLower.StartsWith("ephemeris/", StringComparison.Ordinal) ||
                relLower.StartsWith("outer_bodies/", StringComparison.Ordinal))
            {
                return ContentStudioTab.Corridor;
            }
            return ContentStudioTab.Components;
        }

        /// <summary>
        /// Merge live catalog packs for the active tab with newly staged workspace drafts
        /// belonging to that tab so wizard-created and cloned files stay selectable.
        /// </summary>
        public List<StudioPackSummary> BuildTabPackList(ContentStudioTab tab, ContentWorkspaceChangeSet workspace)
        {
            var result = FilterPacksForTab(tab);
            if (workspace == null || workspace.Count == 0) return result;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < result.Count; i++) seen.Add(result[i].Id);

            var staged = workspace.GetAllFiles();
            var inserted = new List<StudioPackSummary>();
            for (int i = 0; i < staged.Count; i++)
            {
                var sf = staged[i];
                if (sf == null || string.IsNullOrEmpty(sf.Id) || seen.Contains(sf.Id)) continue;
                if (tab == ContentStudioTab.Workspace || InferTabForPack(sf.Id, sf.RepoPath) == tab)
                {
                    inserted.Add(new StudioPackSummary
                    {
                        Id = sf.Id,
                        RepoPath = sf.RepoPath,
                        Version = 0,
                        LatchedVersion = sf.LatchedVersion,
                    });
                    seen.Add(sf.Id);
                }
            }
            if (inserted.Count > 0)
            {
                inserted.AddRange(result);
                return inserted;
            }
            return result;
        }

        internal static void ReadStringList(JsonNode node, List<string> target)
        {
            var arr = node != null ? node.AsArray() : null;
            if (arr == null) return;
            for (int i = 0; i < arr.Count; i++)
            {
                string s = arr[i].AsString();
                if (s != null)
                    target.Add(s);
            }
        }
    }

    /// <summary>
    /// Bounded undo/redo stack for studio document snapshots (exact parity with web DocumentHistory).
    /// </summary>
    public sealed class StudioDocumentHistory
    {
        private readonly struct Step
        {
            public readonly string Text;
            public readonly bool Batch;
            public Step(string text, bool batch) { Text = text; Batch = batch; }
        }

        private readonly List<Step> _undo = new List<Step>();
        private readonly List<string> _redo = new List<string>();
        private readonly int _limit;

        public StudioDocumentHistory(int limit = 50)
        {
            _limit = Math.Max(1, limit);
        }

        public bool CanUndo => _undo.Count > 0;
        public bool CanRedo => _redo.Count > 0;
        /// <summary>Whether the step that Undo takes back next is that of a batch edit.</summary>
        public bool AtBatch => _undo.Count > 0 && _undo[_undo.Count - 1].Batch;
        public int UndoCount => _undo.Count;
        public int RedoCount => _redo.Count;

        /// <param name="batch">Marks the step of an edit that changed other packs too.</param>
        public void Record(JsonNode snapshot, bool batch = false)
        {
            if (snapshot == null) return;
            string encoded = snapshot.ToJson();
            if (!batch && _undo.Count > 0 && !AtBatch &&
                string.Equals(_undo[_undo.Count - 1].Text, encoded, StringComparison.Ordinal))
                return;
            _undo.Add(new Step(encoded, batch));
            if (_undo.Count > _limit)
                _undo.RemoveAt(0);
            _redo.Clear();
        }

        public JsonNode Undo(JsonNode current)
        {
            if (_undo.Count == 0) return null;
            string prev = _undo[_undo.Count - 1].Text;
            _undo.RemoveAt(_undo.Count - 1);
            if (current != null)
                _redo.Add(current.ToJson());
            return JsonNode.Parse(prev);
        }

        public JsonNode Redo(JsonNode current)
        {
            if (_redo.Count == 0) return null;
            string next = _redo[_redo.Count - 1];
            _redo.RemoveAt(_redo.Count - 1);
            if (current != null)
                _undo.Add(new Step(current.ToJson(), false));
            return JsonNode.Parse(next);
        }

        /// <summary>An undone batch edit cannot be redone for one document alone.</summary>
        public void DropRedo()
        {
            _redo.Clear();
        }

        public void Clear()
        {
            _undo.Clear();
            _redo.Clear();
        }
    }

    public sealed class CascadePackEntry
    {
        public string Id = string.Empty;
        public string RepoPath = string.Empty;
        public int Version = 1;
        public string Digest = string.Empty;
        public JsonNode Pack;
        public JsonNode Baseline;
    }

    public sealed class StagedContentFile
    {
        public string Id = string.Empty;
        public string RepoPath = string.Empty;
        public string BaselinePrettyJson = string.Empty;
        public JsonNode CurrentDoc;
        public JsonNode SignedDoc;
        public string Digest = string.Empty;
        public bool IsChecked;
        public bool IsPublished;
        public bool IsCascade;
        public int? LatchedVersion;
        public bool PreserveHistorical;
        public readonly List<string> Refusals = new List<string>();

        public string CurrentPrettyJson =>
            (SignedDoc ?? CurrentDoc) != null
                ? (SignedDoc ?? CurrentDoc).ToPrettyJson()
                : string.Empty;

        public bool HasChanges =>
            !string.Equals(BaselinePrettyJson, CurrentPrettyJson, StringComparison.Ordinal);

        /// <summary>
        /// The version in the repository's text of this pack, or 0 when that has none.
        /// </summary>
        public int BaselineVersion
        {
            get
            {
                if (string.IsNullOrWhiteSpace(BaselinePrettyJson)) return 0;
                try
                {
                    return TacSimContentPrCoordinator.VersionIn(RepoPath, JsonNode.Parse(BaselinePrettyJson));
                }
                catch (FormatException)
                {
                    return 0; // a script's baseline is its source text, which has no manifest
                }
            }
        }

        /// <summary>The version of the author's text, or 0.</summary>
        public int CurrentVersion => TacSimContentPrCoordinator.VersionIn(RepoPath, SignedDoc ?? CurrentDoc);

        /// <summary>
        /// The highest version that another text may be out under: that of the repository, and that of the
        /// running world. A changed text needs a higher one. 0 for a new document.
        /// </summary>
        public int TakenVersion => Math.Max(BaselineVersion, LatchedVersion ?? 0);

        /// <summary>
        /// The version that names the kept copy of the repository's text. A live publish that was
        /// never merged has a higher latched version, and the copy is not of that one.
        /// </summary>
        public int HistoricalVersion => BaselineVersion > 0 ? BaselineVersion : LatchedVersion ?? 1;
    }

    /// <summary>
    /// Multi-file workspace staging tray coordinating edits across station layouts, NPC casts,
    /// storefronts, ships/units, components, and cascade-resigned packs for PR submission.
    /// </summary>
    public sealed class ContentWorkspaceChangeSet
    {
        private readonly Dictionary<string, StagedContentFile> _files =
            new Dictionary<string, StagedContentFile>(StringComparer.Ordinal);

        // Counts the edits of each pack, and outlives its staged entry so that no count repeats.
        private readonly Dictionary<string, long> _revisions =
            new Dictionary<string, long>(StringComparer.Ordinal);

        public int Count => _files.Count;

        /// <summary>
        /// The edit count of a pack. A request notes it, and MarkChecked and MarkPublished compare
        /// it with the count when the reply arrives.
        /// </summary>
        public long RevisionOf(string id) =>
            !string.IsNullOrEmpty(id) && _revisions.TryGetValue(id, out long r) ? r : 0L;

        private void Touch(string id) => _revisions[id] = RevisionOf(id) + 1;

        public IReadOnlyList<StagedContentFile> GetAllFiles()
        {
            var list = new List<StagedContentFile>(_files.Values);
            list.Sort((a, b) => string.CompareOrdinal(a.RepoPath, b.RepoPath));
            return list;
        }

        public StagedContentFile Get(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            return _files.TryGetValue(id, out StagedContentFile f) ? f : null;
        }

        public void StageEdit(string id, string repoPath, JsonNode baselineDoc, JsonNode editedDoc, int? latchedVersion = null)
        {
            if (string.IsNullOrWhiteSpace(id) || editedDoc == null) return;
            if (!_files.TryGetValue(id, out StagedContentFile entry))
            {
                entry = new StagedContentFile
                {
                    Id = id,
                    RepoPath = repoPath ?? string.Empty,
                    BaselinePrettyJson = baselineDoc != null ? baselineDoc.ToPrettyJson() : string.Empty,
                    LatchedVersion = latchedVersion,
                };
                _files[id] = entry;
            }
            else if (string.IsNullOrEmpty(entry.BaselinePrettyJson) && baselineDoc != null)
            {
                entry.BaselinePrettyJson = baselineDoc.ToPrettyJson();
            }
            Touch(id);
            if (!string.IsNullOrEmpty(repoPath))
                entry.RepoPath = repoPath;
            if (latchedVersion.HasValue)
                entry.LatchedVersion = latchedVersion;
            entry.CurrentDoc = editedDoc.Clone();
            entry.SignedDoc = null;
            entry.IsChecked = false;
            entry.IsCascade = false;
            entry.Refusals.Clear();
        }

        /// <summary>
        /// Compare the staged file at <paramref name="path"/> with <paramref name="baseText"/> from now
        /// on, which is what the base branch holds, or null when it has no such file. The author's text
        /// stays as it is. Returns the pack's id, or null when no staged file has that path.
        /// </summary>
        public string Rebase(string path, string baseText)
        {
            string full = TacSimContentPrCoordinator.FullRepoPath(path);
            foreach (var entry in _files.Values)
            {
                if (!string.Equals(TacSimContentPrCoordinator.FullRepoPath(entry.RepoPath), full, StringComparison.Ordinal))
                    continue;
                if (baseText == null)
                {
                    entry.BaselinePrettyJson = string.Empty;
                    return entry.Id;
                }
                if (full.EndsWith(".rhai", StringComparison.OrdinalIgnoreCase))
                {
                    var script = JsonNode.NewObject();
                    script["kind"] = JsonNode.FromString("mind_script");
                    script["repo_path"] = JsonNode.FromString(entry.RepoPath);
                    script["source"] = JsonNode.FromString(baseText);
                    entry.BaselinePrettyJson = script.ToPrettyJson();
                    return entry.Id;
                }
                try
                {
                    entry.BaselinePrettyJson = JsonNode.Parse(baseText).ToPrettyJson();
                    return entry.Id;
                }
                catch (FormatException)
                {
                    return null;
                }
            }
            return null;
        }

        public void SetPreserveHistorical(string id, bool preserve)
        {
            if (string.IsNullOrEmpty(id)) return;
            if (_files.TryGetValue(id, out StagedContentFile entry))
                entry.PreserveHistorical = preserve;
        }

        /// <summary>
        /// Take the server's answer to a check. If the author has edited the pack since
        /// <paramref name="sentRevision"/>, the answer is about older text, so it is dropped and the
        /// pack stays unsigned. A pack that is not staged has no edits, and checking it stages
        /// nothing. Returns whether the answer was taken.
        /// </summary>
        public bool MarkChecked(
            string id,
            string repoPath,
            JsonNode signedDoc,
            string digest,
            IReadOnlyList<string> refusals,
            IReadOnlyList<CascadePackEntry> cascade,
            long sentRevision)
        {
            if (string.IsNullOrWhiteSpace(id) || sentRevision != RevisionOf(id)) return false;
            if (!_files.TryGetValue(id, out StagedContentFile entry)) return true;
            if (ServerPathApplies(entry, repoPath))
                entry.RepoPath = repoPath;
            entry.Refusals.Clear();
            if (refusals != null)
                entry.Refusals.AddRange(refusals);
            entry.Digest = digest ?? string.Empty;
            entry.SignedDoc = signedDoc != null ? signedDoc.Clone() : null;
            if (signedDoc != null)
                entry.CurrentDoc = signedDoc.Clone();
            entry.IsChecked = entry.Refusals.Count == 0 && signedDoc != null;

            var deps = new List<CascadePackEntry>();
            // Every pack whose version this answer raises: the checked one and each in its cascade.
            var raisedIds = new HashSet<string>(StringComparer.Ordinal) { id };
            if (cascade != null)
            {
                for (int i = 0; i < cascade.Count; i++)
                {
                    var dep = cascade[i];
                    if (dep == null || string.IsNullOrWhiteSpace(dep.Id) || dep.Pack == null) continue;
                    deps.Add(dep);
                    raisedIds.Add(dep.Id);
                }
            }
            for (int i = 0; i < deps.Count; i++)
            {
                var dep = deps[i];
                string depBaseJson = dep.Baseline != null && !dep.Baseline.IsNull
                    ? dep.Baseline.ToPrettyJson()
                    : string.Empty;
                if (_files.TryGetValue(dep.Id, out StagedContentFile prev) && prev.CurrentDoc != null)
                {
                    // B-69: the server builds a cascade from the shipped text, which knows neither the
                    // author's edits nor the pins that an earlier cascade raised, so only the new pins
                    // are taken over.
                    if (string.IsNullOrEmpty(prev.BaselinePrettyJson))
                        prev.BaselinePrettyJson = depBaseJson;
                    if (string.IsNullOrEmpty(prev.RepoPath))
                        prev.RepoPath = dep.RepoPath ?? string.Empty;
                    RewriteDependent(prev, MergeCascadeRequiresIntoDraft(prev.CurrentDoc, dep.Pack, raisedIds));
                }
                else
                {
                    _files[dep.Id] = new StagedContentFile
                    {
                        Id = dep.Id,
                        RepoPath = dep.RepoPath ?? string.Empty,
                        BaselinePrettyJson = depBaseJson,
                        CurrentDoc = dep.Pack.Clone(),
                        SignedDoc = dep.Pack.Clone(),
                        Digest = dep.Digest ?? string.Empty,
                        IsChecked = true,
                        IsCascade = true,
                    };
                }
            }
            if (entry.Refusals.Count == 0)
                SettlePins();
            // A dependent that ends just as the server built it keeps the server's signature.
            for (int i = 0; i < deps.Count; i++)
            {
                var dep = deps[i];
                var staged = _files[dep.Id];
                if (staged.IsChecked || !SameApartFromDigest(staged.CurrentDoc, dep.Pack)) continue;
                staged.CurrentDoc = dep.Pack.Clone();
                staged.SignedDoc = dep.Pack.Clone();
                staged.Digest = dep.Digest ?? string.Empty;
                staged.IsChecked = true;
            }
            return true;
        }

        // For a document it has read out, the server knows the file. For a new pack it only guesses
        // from the id, so the guess may correct a file name but not move the pack to another folder.
        private static bool ServerPathApplies(StagedContentFile file, string serverPath)
        {
            if (string.IsNullOrWhiteSpace(serverPath)) return false;
            if (!string.IsNullOrEmpty(file.BaselinePrettyJson) || string.IsNullOrEmpty(file.RepoPath)) return true;
            return string.Equals(FolderOf(file.RepoPath), FolderOf(serverPath), StringComparison.Ordinal);
        }

        private static string FolderOf(string repoPath)
        {
            string full = TacSimContentPrCoordinator.FullRepoPath(repoPath);
            return full.Substring(0, full.LastIndexOf('/') + 1);
        }

        private static bool SameApartFromDigest(JsonNode a, JsonNode b)
        {
            return string.Equals(TextWithoutDigest(a), TextWithoutDigest(b), StringComparison.Ordinal);
        }

        /// <summary>
        /// The text of a pack without what a check writes into it: the digest, the version and the
        /// versions it pins. Two texts that differ only there hold the same work of the author.
        /// </summary>
        public static string TextApartFromSigning(JsonNode doc)
        {
            var copy = doc.Clone();
            if (copy.IsObject && copy["manifest"].IsObject)
            {
                copy["manifest"].RemoveKey("version");
                if (copy["manifest"]["requires"].IsArray)
                    foreach (var req in copy["manifest"]["requires"].AsArray())
                        if (req.IsObject) req.RemoveKey("version");
            }
            return TextWithoutDigest(copy);
        }

        private static string TextWithoutDigest(JsonNode doc)
        {
            var copy = doc.Clone();
            if (copy.IsObject && copy["manifest"].IsObject)
                copy["manifest"].RemoveKey("digest");
            return TacSimContentPrCoordinator.SortJsonKeysDeep(copy).ToJson();
        }

        // Replace a dependent's text and drop its signature, unless nothing but the digest differs.
        private bool RewriteDependent(StagedContentFile entry, JsonNode nextDoc)
        {
            if (SameApartFromDigest(entry.CurrentDoc, nextDoc)) return false;
            Touch(entry.Id);
            entry.CurrentDoc = nextDoc;
            entry.SignedDoc = null;
            entry.Digest = string.Empty;
            entry.IsChecked = false;
            entry.Refusals.Clear();
            return true;
        }

        private static string ManifestId(StagedContentFile file)
        {
            string id = file.CurrentDoc["manifest"].Str("id", string.Empty);
            return string.IsNullOrEmpty(id) ? file.Id : id;
        }

        /// <summary>
        /// Hold every staged pack's pins to the staged versions of the packs it requires. A pack that
        /// changes for this gets a version above the shipped and the live one, which its own dependents must then
        /// pin, so this runs until nothing changes. Each pack is raised at most once, so it ends.
        /// </summary>
        private void SettlePins()
        {
            bool changed = true;
            while (changed)
            {
                changed = false;
                var staged = GetAllFiles();
                var versions = new Dictionary<string, long>(StringComparer.Ordinal);
                for (int i = 0; i < staged.Count; i++)
                {
                    var f = staged[i];
                    if (f.CurrentDoc != null && f.CurrentDoc["manifest"]["version"].IsNumber)
                        versions[ManifestId(f)] = f.CurrentDoc["manifest"].Long("version");
                }
                for (int i = 0; i < staged.Count; i++)
                {
                    var f = staged[i];
                    if (f.CurrentDoc == null || !f.CurrentDoc["manifest"]["requires"].IsArray) continue;
                    string ownId = ManifestId(f);
                    var nextDoc = f.CurrentDoc.Clone();
                    var manifest = nextDoc["manifest"];
                    var requires = manifest["requires"].AsArray();
                    bool drifted = false;
                    for (int r = 0; r < requires.Count; r++)
                    {
                        string reqId = requires[r].Str("id", string.Empty);
                        if (string.Equals(reqId, ownId, StringComparison.Ordinal) ||
                            !versions.TryGetValue(reqId, out long version) ||
                            requires[r].Long("version") == version)
                        {
                            continue;
                        }
                        TacSimPackDependencyDagModel.SetPinVersion(requires[r], version);
                        drifted = true;
                    }
                    if (!drifted) continue;
                    int taken = f.TakenVersion;
                    if (taken > 0 && manifest.Long("version") <= taken)
                        manifest["version"] = JsonNode.FromLong(taken + 1);
                    manifest["digest"] = JsonNode.FromString(new string('0', 64));
                    if (RewriteDependent(f, nextDoc)) changed = true;
                }
            }
        }

        // Raise the draft's pins to the versions of the cascade. A pin that the draft does not have is
        // not added: the author took that requirement out, and the cascade is built from older text.
        private static JsonNode MergeCascadeRequiresIntoDraft(JsonNode existingDoc, JsonNode cascadeDoc, HashSet<string> raisedIds)
        {
            var merged = existingDoc.Clone();
            if (!merged.IsObject || cascadeDoc == null || !cascadeDoc.IsObject) return merged;
            var mm = merged["manifest"];
            var cm = cascadeDoc["manifest"];
            if (!mm.IsObject || !cm.IsObject) return merged;

            var pinUpdates = new Dictionary<string, long>(StringComparer.Ordinal);
            var cReqs = cm["requires"].AsArray();
            if (cReqs != null)
            {
                for (int i = 0; i < cReqs.Count; i++)
                {
                    var r = cReqs[i];
                    if (!r.IsObject) continue;
                    string rid = r.Str("id", string.Empty);
                    long rver = r.Long("version", 0);
                    if (rver > 0 && raisedIds.Contains(rid))
                    {
                        pinUpdates[rid] = rver;
                    }
                }
            }

            bool pinned = false;
            var draftReqs = mm["requires"].AsArray();
            for (int i = 0; draftReqs != null && i < draftReqs.Count; i++)
            {
                if (!draftReqs[i].IsObject ||
                    !pinUpdates.TryGetValue(draftReqs[i].Str("id", string.Empty), out long nextVer)) continue;
                TacSimPackDependencyDagModel.SetPinVersion(draftReqs[i], nextVer);
                pinned = true;
            }
            if (!pinned) return merged;

            long cascadeVer = cm.Long("version", 0);
            long curVer = mm.Long("version", 1);
            if (cascadeVer > curVer)
                mm["version"] = JsonNode.FromLong(cascadeVer);

            mm["digest"] = JsonNode.FromString(new string('0', 64));
            return merged;
        }

        /// <summary>
        /// Take the server's answer to a publish, under the same rule as MarkChecked: text that the
        /// author has edited since <paramref name="sentRevision"/> stays as it is. When the server raised
        /// the version, the signature goes: the packs that pin this one must follow, and only a check
        /// names them.
        /// </summary>
        public bool MarkPublished(string id, JsonNode publishedDoc, long sentRevision)
        {
            if (string.IsNullOrWhiteSpace(id) || sentRevision != RevisionOf(id)) return false;
            if (_files.TryGetValue(id, out StagedContentFile entry))
            {
                entry.IsPublished = true;
                if (publishedDoc != null)
                {
                    if (!SameApartFromDigest(entry.CurrentDoc, publishedDoc))
                    {
                        entry.IsChecked = false;
                        entry.Digest = string.Empty;
                    }
                    entry.CurrentDoc = publishedDoc.Clone();
                    entry.SignedDoc = publishedDoc.Clone();
                }
            }
            return true;
        }

        public bool Remove(string id)
        {
            var gone = Get(id);
            if (gone == null) return false;
            _files.Remove(id);
            Touch(id);
            ReleasePins(gone);
            return true;
        }

        // A check raises the pins of the packs that require the checked one. When that one leaves, they go
        // back to the repository's version of it, and a pack in which nothing else changed leaves too.
        private void ReleasePins(StagedContentFile gone)
        {
            int version = gone.BaselineVersion;
            if (version <= 0 || gone.CurrentDoc == null) return;
            string goneId = ManifestId(gone);
            foreach (var f in GetAllFiles())
            {
                if (!_files.ContainsKey(f.Id) || f.CurrentDoc == null || !f.CurrentDoc["manifest"]["requires"].IsArray) continue;
                var nextDoc = f.CurrentDoc.Clone();
                bool released = false;
                foreach (var req in nextDoc["manifest"]["requires"].AsArray())
                {
                    if (req.Str("id", string.Empty) != goneId || req.Long("version") == version) continue;
                    TacSimPackDependencyDagModel.SetPinVersion(req, version);
                    released = true;
                }
                if (!released) continue;
                nextDoc["manifest"]["digest"] = JsonNode.FromString(new string('0', 64));
                RewriteDependent(f, nextDoc);
                if (f.BaselineVersion <= 0) continue;
                var atBaselineVersion = nextDoc.Clone();
                atBaselineVersion["manifest"]["version"] = JsonNode.FromLong(f.BaselineVersion);
                if (SameApartFromDigest(atBaselineVersion, JsonNode.Parse(f.BaselinePrettyJson))) Remove(f.Id);
            }
        }

        /// <summary>Take a staged file out when its text is that of its baseline. Returns whether it was.</summary>
        public bool RemoveIfUnchanged(string id)
        {
            var staged = Get(id);
            if (staged == null || string.IsNullOrEmpty(staged.BaselinePrettyJson)) return false;
            return string.Equals(
                TacSimContentPrCoordinator.FormatStagedFileContent(staged.RepoPath, staged.SignedDoc ?? staged.CurrentDoc),
                TacSimContentPrCoordinator.FormatBaselineContent(staged.RepoPath, staged.BaselinePrettyJson),
                StringComparison.Ordinal) && Remove(id);
        }

        public void Clear()
        {
            foreach (var staged in _files.Keys) Touch(staged);
            _files.Clear();
        }

        public string BuildDigestPinSummary()
        {
            var files = GetAllFiles();
            if (files.Count == 0) return "No staged content modifications.";
            var sb = new StringBuilder();
            for (int i = 0; i < files.Count; i++)
            {
                var f = files[i];
                string status = f.Refusals.Count > 0
                    ? $"REFUSED ({f.Refusals.Count})"
                    : (f.IsChecked ? "SIGNED" : "DRAFT");
                string dig = !string.IsNullOrEmpty(f.Digest) && f.Digest.Length >= 12
                    ? f.Digest.Substring(0, 12) + "..."
                    : "(unsigned)";
                sb.AppendLine($"- {TacSimContentPrCoordinator.FullRepoPath(f.RepoPath)} [{status}] digest={dig}");
            }
            return sb.ToString().TrimEnd();
        }

        public string ExportSnapshotJson()
        {
            var root = JsonNode.NewObject();
            root["schema"] = JsonNode.FromLong(1);
            root["kind"] = JsonNode.FromString("rustmush_content_workspace_snapshot");
            var arr = JsonNode.NewArray();
            var files = GetAllFiles();
            for (int i = 0; i < files.Count; i++)
            {
                var f = files[i];
                var item = JsonNode.NewObject();
                item["id"] = JsonNode.FromString(f.Id);
                item["repoPath"] = JsonNode.FromString(f.RepoPath);
                item["baselinePrettyJson"] = JsonNode.FromString(f.BaselinePrettyJson ?? string.Empty);
                JsonNode baselineNode = JsonNode.Null;
                if (!string.IsNullOrWhiteSpace(f.BaselinePrettyJson))
                {
                    try
                    {
                        var parsedBase = JsonNode.Parse(f.BaselinePrettyJson);
                        baselineNode = parsedBase ?? JsonNode.FromString(f.BaselinePrettyJson);
                    }
                    catch
                    {
                        baselineNode = JsonNode.FromString(f.BaselinePrettyJson);
                    }
                }
                item["baselineDoc"] = baselineNode;
                item["currentDoc"] = f.CurrentDoc != null ? f.CurrentDoc.Clone() : JsonNode.NewObject();
                item["checked"] = JsonNode.FromBool(f.IsChecked);
                item["digest"] = string.IsNullOrEmpty(f.Digest) ? JsonNode.Null : JsonNode.FromString(f.Digest);
                item["cascade"] = JsonNode.FromBool(f.IsCascade);
                if (f.LatchedVersion.HasValue)
                    item["latchedVersion"] = JsonNode.FromLong(f.LatchedVersion.Value);
                item["preserveHistorical"] = JsonNode.FromBool(f.PreserveHistorical);
                if (f.Refusals.Count > 0)
                {
                    var refArr = JsonNode.NewArray();
                    for (int r = 0; r < f.Refusals.Count; r++)
                        refArr.Add(JsonNode.FromString(f.Refusals[r]));
                    item["refusals"] = refArr;
                }
                arr.Add(item);
            }
            root["files"] = arr;
            return root.ToPrettyJson();
        }

        /// <summary>
        /// Restore a workspace from a snapshot. It takes any number of files, as ExportSnapshotJson
        /// writes them: only a pull request has a limit, and the payload gate holds that one.
        /// </summary>
        public bool ImportSnapshotJson(string rawJson, out int restoredCount, out string error)
        {
            restoredCount = 0;
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(rawJson))
            {
                error = "Empty workspace snapshot.";
                return false;
            }
            JsonNode parsed;
            try
            {
                parsed = JsonNode.Parse(rawJson);
            }
            catch (Exception ex)
            {
                error = "Invalid workspace snapshot JSON: " + ex.Message;
                return false;
            }
            if (parsed == null || !parsed.IsObject || parsed.Int("schema", 0) != 1 || !parsed["files"].IsArray)
            {
                error = "Workspace snapshot must have schema 1 and a files array.";
                return false;
            }
            var arr = parsed["files"].AsArray();
            var next = new Dictionary<string, StagedContentFile>(StringComparer.Ordinal);
            for (int i = 0; i < arr.Count; i++)
            {
                var f = arr[i];
                if (!f.IsObject) continue;
                string id = f.Str("id", string.Empty).Trim();
                string repoPath = f.Str("repoPath", string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(repoPath)) continue;
                string baseline = f.Str("baselinePrettyJson", string.Empty);
                if (string.IsNullOrEmpty(baseline) && f.ContainsKey("baselineDoc") && !f["baselineDoc"].IsNull)
                    baseline = f["baselineDoc"].ToPrettyJson();
                int? latchedVer = f.ContainsKey("latchedVersion") &&
                                  (f["latchedVersion"].Kind == JsonKind.Int || f["latchedVersion"].Kind == JsonKind.Float)
                    ? (int?)f.Int("latchedVersion", 0)
                    : null;
                var restored = new StagedContentFile
                {
                    Id = id,
                    RepoPath = repoPath,
                    BaselinePrettyJson = baseline,
                    CurrentDoc = f["currentDoc"].IsObject ? f["currentDoc"].Clone() : JsonNode.NewObject(),
                    IsChecked = f.Bool("checked", false),
                    Digest = f.Str("digest", string.Empty),
                    IsCascade = f.Bool("cascade", false),
                    LatchedVersion = latchedVer,
                    PreserveHistorical = f.Bool("preserveHistorical", false),
                };
                ContentStudioCatalog.ReadStringList(f["refusals"], restored.Refusals);
                next[id] = restored;
            }
            Clear();
            foreach (var kv in next)
            {
                Touch(kv.Key);
                _files[kv.Key] = kv.Value;
            }
            restoredCount = _files.Count;
            return true;
        }
    }

    // ---- Structured Domain Models (NPC, Quest, Component, Corridor) ----

    public sealed class StudioLoreFact
    {
        public string Tier = "public"; // "public" | "guarded" | "secret"
        public string Subject = string.Empty;
        public string Fact = string.Empty;
        public string Source = string.Empty;
    }

    public sealed class StudioCrewTerms
    {
        public int Schema = 1;
        public string Npc = string.Empty;
        public string Port = "ceres";
        /// <summary>As the file has them: a duty that is not in ValidCrewDuties stays.</summary>
        public readonly List<string> Duties = new List<string> { "recovery" };
        /// <summary>The game has no such term and nothing writes it. TacSimCastPackAuditModel still reads it.</summary>
        public long FeeMinor;
        public string EntryKey = string.Empty;
        public string EntryKind = "crew_offer";
        public string MissionScope = string.Empty;
    }

    public sealed class StudioPassengerTerms
    {
        public string Npc = string.Empty;
        public string Origin = "ceres";
        public string Destination = "stickney";
        public long OpeningFareMinor;
        public long MaxFareMinor;
        public long FundingMinor;
        /// <summary>The game has no such term and nothing writes it. TacSimCastPackAuditModel still reads it.</summary>
        public int DeadlineDays = 1;
        public string EntryKey = string.Empty;
    }

    public sealed class StudioNpcModel
    {
        public string Slug = string.Empty;
        public string EntryId = string.Empty;
        public string Name = string.Empty;
        public string Tier = "minor";
        public string RoomPack = "neighborhood.ceres_freeport";
        public string Room = "room.c04_concourse";
        public bool Enabled = true;
        public int? CooldownSeconds;
        public long? DailyTokens;
        public string Persona = string.Empty;
        public string Background = string.Empty;
        public string SpeechStyle = string.Empty;
        public string Role = "station"; // "station" | "crew" | "passenger"
        public readonly List<string> Goals = new List<string>();
        public readonly List<string> Knows = new List<string>();
        public readonly List<string> DoesNotKnow = new List<string>();
        public readonly List<string> Fallback = new List<string>();
        public readonly List<string> Watch = new List<string>();
        public readonly List<string> Interfaces = new List<string>();
        public readonly List<string> CommandRefs = new List<string>();
        public readonly List<string> Tags = new List<string>();
        public readonly List<StudioLoreFact> Lore = new List<StudioLoreFact>();
        public StudioCrewTerms CrewTerms;
        public StudioPassengerTerms PassengerTerms;
    }

    public sealed class StudioLorePoolModel
    {
        public string EntryId = string.Empty;
        public string Tag = string.Empty;
        public readonly List<StudioLoreFact> Entries = new List<StudioLoreFact>();
    }

    public sealed class StudioQuestObjective
    {
        public string Kind = "observation";
        public string Origin = "stickney";
        public string Destination = "ceres";
        public string Market = "ceres";
        public string Unit = "tacsim.unit.dray_p";
        public string Commodity = "industrial_parts";
        public int Quantity = 1;
        public string NpcPack = "neighborhood.ceres_freeport";
        public string Npc = "npc.akintola";
        public string Mode = "scan";
        public string Recipe = "metals";
        public int Runs = 1;
    }

    public sealed class StudioQuestCheckpoint
    {
        public string Id = "step_1";
        public string Title = string.Empty;
        public string RoomPack = "neighborhood.ceres_freeport";
        public string RoomEntry = "room.c05_registry";
        public string Detail = string.Empty;
        public string Instructions = string.Empty;
        public StudioQuestObjective Objective = new StudioQuestObjective();
    }

    public sealed class StudioQuestModel
    {
        public string EntryId = string.Empty;
        public string Npc = "npc.oduya";
        public string NpcPack = "neighborhood.ceres_freeport";
        public string TurnInNpc = string.Empty;
        public string TurnInNpcPack = string.Empty;
        public string TurnInDestination = string.Empty;
        /// <summary>`open`, `completed`, `paid_passage`, or a kind that this editor only shows and keeps as it is: `any_of`, `not_completed`.</summary>
        public string PrerequisiteKind = "open";
        /// <summary>The quest that it names, or all of them with a comma between.</summary>
        public string PrerequisiteQuest = string.Empty;
        /// <summary>The whole prerequisite of such another kind, as the document has it.</summary>
        internal JsonNode OtherPrerequisite;

        /// <summary>The quests that the prerequisite names. An empty name is one that is missing.</summary>
        internal string[] NamedQuests =>
            PrerequisiteKind == "open" || PrerequisiteKind == "paid_passage"
                ? Array.Empty<string>()
                : Array.ConvertAll((PrerequisiteQuest ?? string.Empty).Split(','), name => name.Trim());

        /// <summary>The quests after which this one opens: the one, or any of them.</summary>
        internal IEnumerable<string> OpensAfter =>
            PrerequisiteKind == "completed" || PrerequisiteKind == "any_of" ? NamedQuests.Where(name => name.Length > 0) : Array.Empty<string>();
        public string ChoiceGroup = string.Empty;
        public string ChoicePath = string.Empty;
        public string Category = string.Empty;
        public string RewardSummary = string.Empty;
        public bool AllowRestart;
        public string Title = string.Empty;
        public string Destination = "ceres";
        public string Introduction = string.Empty;
        public string Completion = string.Empty;
        public readonly List<StudioQuestCheckpoint> Checkpoints = new List<StudioQuestCheckpoint>();
    }

    public sealed class StudioQuestDagEdge
    {
        public string From = string.Empty;
        public string To = string.Empty;
        public bool CrossPack;
        public string ChoiceGroup;
    }

    public sealed class WeaponBandPreview
    {
        public int BandIndex;
        public double MaxRangeM;
        public double DispersionMrad;
        public double DispersionRadiusM;
        public double FlightTimeS;
    }

    public sealed class WeaponBallisticsSummary
    {
        public double MaxRangeM;
        public double RoundsPerMinute;
        public readonly List<WeaponBandPreview> Bands = new List<WeaponBandPreview>();
    }

    public sealed class HoldStowageSummary
    {
        public int DrayMaxUnits;
        public string DrayLimitingFactor = string.Empty;
        public int DrayPMaxUnits;
        public string DrayPLimitingFactor = string.Empty;
    }

    public sealed class CorridorEntrySummary
    {
        public string Id = string.Empty;
        public string Kind = string.Empty;
        public string Label = string.Empty;
        public string Subtitle = string.Empty;
        public bool ReadOnly;
        public JsonNode Def;
    }

    public sealed class PortOrgDraft
    {
        public string Id = string.Empty;
        public string Name = string.Empty;
        public double CapitalMajor = 50000.0;
        public string Faction = "freeport";
    }

    public sealed class PortVendorDraft
    {
        public string Org = string.Empty;
        public string Storefront = string.Empty;
        public string Agent = string.Empty;
        public string Signatory = string.Empty;
        public int StockCount;
        public int AskCount;
        public int BidCount;
        public int MillCount;
    }

    public sealed class StationRoomDetailDraft
    {
        public string Name = string.Empty;
        public string ShortDesc = string.Empty;
        public string Desc = string.Empty;
        public string Kind = "indoor";
        public readonly Dictionary<string, string> Details = new Dictionary<string, string>(StringComparer.Ordinal);
    }

    /// <summary>
    /// Pure Content Studio editing helpers, bounds validators, ballistics/stowage calculators,
    /// and repository export helpers (100% parity with web/src/lib/content/*).
    /// </summary>
    public static class TacSimContentStudioModel
    {
        public const int MaxNpcNameBytes = 64;
        public const int MaxNpcPersonaBytes = 8 * 1024;
        public const int MaxNpcBackgroundBytes = 32 * 1024;
        public const int MaxNpcSpeechBytes = 4 * 1024;
        public const int MaxNpcListItems = 64;
        public const int MaxNpcFallbackItems = 32;
        public const int MaxNpcWatchItems = 128;
        public const int MaxNpcItemBytes = 2 * 1024;

        public const int MaxQuestsPerNpc = 8;
        public const int MaxQuestCheckpoints = 8;
        public const int MaxQuestTitleBytes = 128;
        public const int MaxQuestDestinationBytes = 64;
        public const int MaxQuestIntroBytes = 2048;
        public const int MaxQuestCompletionBytes = 512;
        public const int MaxQuestInstructionsBytes = 1024;
        public const int MaxQuestRewardSummaryBytes = 512;

        public const int DrayHoldMassKg = 100000;
        public const int DrayHoldVolumeL = 120000;
        public const int DrayPHoldMassKg = 86000;
        public const int DrayPHoldVolumeL = 103200;

        public static readonly string[] ValidCrewDuties = { "mining", "combat", "recovery", "technician" };

        public static readonly string[] ValidObjectiveKinds =
        {
            "observation",
            "coop_enrolment",
            "survey_commission",
            "trade",
            "market_purchase",
            "market_sale",
            "works_order",
            "ship_refit",
            "surface_mine",
            "passenger",
            "contact",
            "paid_passage",
            "survey",
            "prospecting_license",
            "rig_aboard"
        };

        public static int Utf8ByteCount(string text)
        {
            return string.IsNullOrEmpty(text) ? 0 : Encoding.UTF8.GetByteCount(text);
        }

        public static string HistoricalSnapshotPath(string repoPath, int oldVersion)
        {
            string safePath = (repoPath ?? string.Empty).Trim().Replace('\\', '/').TrimStart('/');
            string relPath = safePath.StartsWith("crates/tacsim/content/", StringComparison.Ordinal)
                ? safePath.Substring("crates/tacsim/content/".Length)
                : safePath;
            string basePath = safePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                ? safePath.Substring(0, safePath.Length - 5)
                : safePath;
            string sep = relPath.StartsWith("passengers/", StringComparison.OrdinalIgnoreCase) ? "_v" : "-v";
            return $"{basePath}{sep}{Math.Max(1, oldVersion)}.json";
        }

        // The content folders that hold no signed pack.
        private static readonly string[] NoPackFolders = { "field/", "ground/", "market/", "minds/", "proving/", "tools/" };

        public static string NewPackRegistrationSnippet(string packId, string repoPath)
        {
            string id = packId ?? "tacsim.pack.custom";
            string path = repoPath ?? "packs/custom.json";
            const string looks = "crates/mush-pixel/looks/";
            if (path.StartsWith(looks, StringComparison.Ordinal) && path.EndsWith(".json", StringComparison.Ordinal))
            {
                string look = path.Substring(looks.Length);
                return "// Add this row to the list of looks in `crates/mush-pixel/src/look.rs`:\n" +
                    $"(\"{look}\", include_str!(\"../looks/{look}\")),";
            }
            if (Array.Exists(NoPackFolders, folder => path.StartsWith(folder, StringComparison.Ordinal)))
                return $"crates/tacsim/content/{path} is no pack, so content-pr does not list it. The game loads it only once a developer names it in the code.";
            return $"content-pr puts {id} (crates/tacsim/content/{path}) into crates/tacsim/content/shipped.json. Its notes say whether the next build loads it.";
        }

        /// <summary>The catalog's version, which is the repository's. The live world may be ahead of it with
        /// somebody's trial, which is in no file. The server raises a pin that is too old when it checks
        /// the pack, so an unknown pack starts at 1.</summary>
        private static int RequiredPackVersion(string packId, ContentStudioCatalog catalog)
        {
            if (catalog == null) return 1;
            for (int i = 0; i < catalog.Packs.Count; i++)
            {
                var pack = catalog.Packs[i];
                if (string.Equals(pack.Id, packId, StringComparison.Ordinal))
                    return pack.Version;
            }
            return 1;
        }

        private static bool IsNumericNode(JsonNode node)
        {
            return node != null && (node.Kind == JsonKind.Int || node.Kind == JsonKind.Float);
        }

        // ---- NPC & Cast ----

        /// <summary>
        /// The room that a new person or a new quest step of this pack starts in: one that the pack's own
        /// people or quests use, else the first room of the station that the pack belongs to or requires.
        /// The room is empty when the catalog does not know the station, and the author picks one.
        /// </summary>
        public static (string roomPack, string room, string detail) DefaultRoomOf(JsonNode doc, ContentStudioCatalog catalog)
        {
            string pack = null, room = null;
            var npc = ExtractNpcModels(doc).Find(n => !string.IsNullOrEmpty(n.RoomPack) && !string.IsNullOrEmpty(n.Room));
            if (npc != null) (pack, room) = (npc.RoomPack, npc.Room);
            foreach (var quest in ExtractQuestModels(doc))
            {
                var step = quest.Checkpoints.Find(c => !string.IsNullOrEmpty(c.RoomPack) && !string.IsNullOrEmpty(c.RoomEntry));
                if (pack == null && step != null) (pack, room) = (step.RoomPack, step.RoomEntry);
            }
            if (pack == null && doc != null && doc.IsObject)
            {
                var named = new List<string> { doc["manifest"].Str("id", string.Empty).Replace("tacsim.cast.", "neighborhood.") };
                var requires = doc["manifest"]["requires"].AsArray();
                for (int i = 0; requires != null && i < requires.Count; i++) named.Add(requires[i].Str("id", string.Empty));
                pack = named.Find(id => id.StartsWith("neighborhood.", StringComparison.Ordinal));
            }
            var stations = catalog != null ? catalog.Stations : new List<StudioStationEntry>();
            if (pack == null && stations.Count > 0) pack = stations[0].PackId;
            var rooms = stations.Find(s => s.PackId == pack)?.Rooms;
            var entry = rooms?.Find(r => room == null || r.Id == room);
            string detail = entry != null && entry.Details.Count > 0 ? entry.Details[0] : string.Empty;
            return (pack ?? string.Empty, room ?? entry?.Id ?? string.Empty, detail);
        }

        public static List<StudioNpcModel> ExtractNpcModels(JsonNode doc)
        {
            var result = new List<StudioNpcModel>();
            if (doc == null || !doc.IsObject) return result;
            var entries = doc["entries"].AsObject();
            if (entries == null) return result;

            string packId = doc["manifest"].IsObject ? doc["manifest"].Str("id", string.Empty) : string.Empty;

            var crewByNpc = new Dictionary<string, StudioCrewTerms>(StringComparer.Ordinal);
            var passengerByNpc = new Dictionary<string, StudioPassengerTerms>(StringComparer.Ordinal);

            foreach (var kv in entries)
            {
                var entry = kv.Value;
                if (!entry.IsObject) continue;
                string kind = entry.Str("kind", string.Empty);
                var def = entry["def"];
                if (!def.IsObject) continue;
                string npcRef = def.Str("npc", string.Empty);
                if (string.IsNullOrEmpty(npcRef)) continue;

                if (string.Equals(kind, "crew_for_hire", StringComparison.Ordinal) ||
                    string.Equals(kind, "crew_offer", StringComparison.Ordinal))
                {
                    var termsNode = string.Equals(kind, "crew_offer", StringComparison.Ordinal) && def["terms"].IsObject
                        ? def["terms"]
                        : def;
                    var ct = new StudioCrewTerms
                    {
                        Schema = 1,
                        Npc = npcRef,
                        Port = termsNode.Str("port", "ceres"),
                        FeeMinor = termsNode.Long("fee_minor", 0),
                        EntryKey = kv.Key,
                        EntryKind = string.Equals(kind, "crew_offer", StringComparison.Ordinal) ? "crew_offer" : "crew_for_hire",
                        MissionScope = termsNode.Str("mission_scope", string.Empty),
                    };
                    ct.Duties.Clear();
                    var dutiesArr = termsNode["duties"].AsArray();
                    if (dutiesArr != null)
                    {
                        for (int i = 0; i < dutiesArr.Count; i++)
                        {
                            string d = dutiesArr[i].AsString();
                            if (!string.IsNullOrEmpty(d))
                                ct.Duties.Add(d);
                        }
                    }
                    crewByNpc[npcRef] = ct;
                }
                else if (string.Equals(kind, "passenger", StringComparison.Ordinal))
                {
                    // Older packs of the studio hold one `fare_minor`, which the server refuses.
                    long openingFare = def.Long("opening_fare_minor", def.Long("fare_minor", 0));
                    long maxFare = def.Long("max_fare_minor", openingFare);
                    passengerByNpc[npcRef] = new StudioPassengerTerms
                    {
                        Npc = npcRef,
                        Origin = def.Str("origin", "ceres"),
                        Destination = def.Str("destination", "stickney"),
                        OpeningFareMinor = openingFare,
                        MaxFareMinor = maxFare,
                        FundingMinor = def.Long("funding_minor", maxFare),
                        DeadlineDays = def.Int("deadline_days", 1),
                        EntryKey = kv.Key,
                    };
                }
            }

            string defaultRoomPack = packId.StartsWith("tacsim.cast.", StringComparison.Ordinal)
                ? "neighborhood." + packId.Substring("tacsim.cast.".Length)
                : (packId.StartsWith("neighborhood.", StringComparison.Ordinal) ? packId : "neighborhood.ceres_freeport");

            var keys = new List<string>(entries.Keys);
            keys.Sort(StringComparer.Ordinal);
            for (int k = 0; k < keys.Count; k++)
            {
                string entryId = keys[k];
                var entry = entries[entryId];
                if (!entry.IsObject || !string.Equals(entry.Str("kind", string.Empty), "npc", StringComparison.Ordinal))
                    continue;
                var def = entry["def"];
                if (!def.IsObject) continue;
                var profile = def["profile"];

                string slug = entryId.StartsWith("npc.", StringComparison.Ordinal) ? entryId.Substring(4) : entryId;
                crewByNpc.TryGetValue(entryId, out StudioCrewTerms crewTerms);
                passengerByNpc.TryGetValue(entryId, out StudioPassengerTerms passengerTerms);

                string tier = def.Str("tier", "minor");
                if (tier != "major" && tier != "extra") tier = "minor";

                var model = new StudioNpcModel
                {
                    Slug = slug,
                    EntryId = entryId,
                    Name = def.Str("name", slug),
                    Tier = tier,
                    RoomPack = def.Str("room_pack", defaultRoomPack),
                    Room = def.Str("room", "room.c04_concourse"),
                    Enabled = !profile.IsObject || profile.Bool("enabled", true),
                    CooldownSeconds = profile.IsObject && profile.ContainsKey("cooldown_s") && IsNumericNode(profile["cooldown_s"])
                        ? (int?)profile.Int("cooldown_s", 15)
                        : null,
                    DailyTokens = profile.IsObject && profile.ContainsKey("daily_tokens") && IsNumericNode(profile["daily_tokens"])
                        ? (long?)profile.Long("daily_tokens", 0)
                        : null,
                    Persona = profile.IsObject ? profile.Str("persona", string.Empty) : string.Empty,
                    Background = profile.IsObject ? profile.Str("background", string.Empty) : string.Empty,
                    SpeechStyle = profile.IsObject ? profile.Str("speech_style", string.Empty) : string.Empty,
                    Role = crewTerms != null ? "crew" : (passengerTerms != null ? "passenger" : "station"),
                    CrewTerms = crewTerms,
                    PassengerTerms = passengerTerms,
                };

                if (profile.IsObject)
                {
                    ContentStudioCatalog.ReadStringList(profile["goals"], model.Goals);
                    ContentStudioCatalog.ReadStringList(profile["knows"], model.Knows);
                    ContentStudioCatalog.ReadStringList(profile["does_not_know"], model.DoesNotKnow);
                    ContentStudioCatalog.ReadStringList(profile["fallback"], model.Fallback);
                    ContentStudioCatalog.ReadStringList(profile["watch"], model.Watch);
                    ContentStudioCatalog.ReadStringList(profile["interfaces"], model.Interfaces);
                    ContentStudioCatalog.ReadStringList(profile["command_refs"], model.CommandRefs);
                }
                ContentStudioCatalog.ReadStringList(def["tags"], model.Tags);
                ParseLoreFacts(def["lore"], model.Lore);
                result.Add(model);
            }

            return result;
        }

        public static List<StudioLorePoolModel> ExtractLorePools(JsonNode doc)
        {
            var result = new List<StudioLorePoolModel>();
            if (doc == null || !doc.IsObject) return result;
            var entries = doc["entries"].AsObject();
            if (entries == null) return result;

            var keys = new List<string>(entries.Keys);
            keys.Sort(StringComparer.Ordinal);
            for (int k = 0; k < keys.Count; k++)
            {
                string entryId = keys[k];
                var entry = entries[entryId];
                if (!entry.IsObject || !string.Equals(entry.Str("kind", string.Empty), "lore", StringComparison.Ordinal))
                    continue;
                var def = entry["def"];
                if (!def.IsObject) continue;
                var pool = new StudioLorePoolModel
                {
                    EntryId = entryId,
                    Tag = def.Str("tag", entryId.StartsWith("lore.", StringComparison.Ordinal) ? entryId.Substring(5) : entryId),
                };
                ParseLoreFacts(def["entries"], pool.Entries);
                result.Add(pool);
            }
            return result;
        }

        private static void ParseLoreFacts(JsonNode node, List<StudioLoreFact> target)
        {
            var arr = node != null ? node.AsArray() : null;
            if (arr == null) return;
            for (int i = 0; i < arr.Count; i++)
            {
                var item = arr[i];
                if (!item.IsObject) continue;
                string tier = item.Str("tier", "public");
                if (tier != "guarded" && tier != "secret") tier = "public";
                target.Add(new StudioLoreFact
                {
                    Tier = tier,
                    Subject = item.Str("subject", string.Empty),
                    Fact = item.Str("fact", string.Empty),
                    Source = item.Str("source", string.Empty),
                });
            }
        }

        /// <summary>
        /// Write the edit from `before` to `after` into `stored`, which is what the file holds. A field that
        /// the editor does not know stays as it is, and so does a default that the author left out. A value
        /// that the editor could not read as it stands (`before` differs from it) gives way to `after`.
        /// A null node is a field that is not there.
        /// </summary>
        private static JsonNode MergeEdit(JsonNode stored, JsonNode before, JsonNode after)
        {
            if (stored != null && before != null && after != null && stored.IsArray && before.IsArray && after.IsArray)
            {
                if (stored.Count != before.Count) return SameNode(before, after) ? stored : after;
                var free = new List<int>();
                for (int i = 0; i < before.Count; i++) free.Add(i);
                var merged = JsonNode.NewArray();
                for (int i = 0; i < after.Count; i++)
                {
                    var item = after[i];
                    string id = item.Str("id");
                    int at = free.FindIndex(j => SameNode(before[j], item));
                    if (at < 0 && id != null) at = free.FindIndex(j => before[j].Str("id") == id);
                    if (at < 0 && before.Count == after.Count) at = free.IndexOf(i);
                    if (at < 0)
                    {
                        merged.Add(item);
                        continue;
                    }
                    int from = free[at];
                    free.RemoveAt(at);
                    merged.Add(MergeEdit(stored[from], before[from], item));
                }
                return merged;
            }
            if (stored != null && after != null && stored.IsObject && after.IsObject)
            {
                // Another kind of entry or objective has other fields, so nothing of the old one stays.
                if (stored.Str("kind") != after.Str("kind")) return after;
                var keys = new HashSet<string>(after.AsObject().Keys, StringComparer.Ordinal);
                if (before != null && before.IsObject) keys.UnionWith(before.AsObject().Keys);
                foreach (string key in keys)
                {
                    var value = MergeEdit(ChildOrNull(stored, key), ChildOrNull(before, key), ChildOrNull(after, key));
                    if (value == null) stored.RemoveKey(key);
                    else stored[key] = value;
                }
                return stored;
            }
            bool read = stored == null || before == null || SameNode(stored, before);
            return read && SameNode(before, after) ? stored : after;
        }

        private static JsonNode ChildOrNull(JsonNode node, string key) =>
            node != null && node.ContainsKey(key) ? node[key] : null;

        private static bool SameNode(JsonNode a, JsonNode b) =>
            a == null || b == null ? a == b : string.Equals(a.ToPrettyJson(), b.ToPrettyJson(), StringComparison.Ordinal);

        /// <summary>
        /// The `npc` entry that a model stands for. An empty field, and `enabled` when it is true, are what
        /// the server reads anyway, so they are left out as the web leaves them out (B-417).
        /// </summary>
        private static JsonNode RenderNpcEntry(StudioNpcModel model)
        {
            var profile = JsonNode.NewObject();
            void Text(string key, string value)
            {
                if (!string.IsNullOrWhiteSpace(value)) profile[key] = JsonNode.FromString(value);
            }
            void Items(JsonNode into, string key, List<string> values)
            {
                if (values != null && values.Count > 0) into[key] = ToStringArrayNode(values);
            }
            Text("persona", model.Persona);
            Text("background", model.Background);
            Text("speech_style", model.SpeechStyle);
            Items(profile, "goals", model.Goals);
            Items(profile, "knows", model.Knows);
            Items(profile, "does_not_know", model.DoesNotKnow);
            Items(profile, "fallback", model.Fallback);
            Items(profile, "watch", model.Watch);
            Items(profile, "interfaces", model.Interfaces);
            Items(profile, "command_refs", model.CommandRefs);
            if (!model.Enabled) profile["enabled"] = JsonNode.FromBool(false);
            if (model.CooldownSeconds.HasValue)
                profile["cooldown_s"] = JsonNode.FromLong(model.CooldownSeconds.Value);
            if (model.DailyTokens.HasValue)
                profile["daily_tokens"] = JsonNode.FromLong(model.DailyTokens.Value);

            var loreArr = JsonNode.NewArray();
            for (int i = 0; i < model.Lore.Count; i++)
            {
                var lf = model.Lore[i];
                var lNode = JsonNode.NewObject();
                lNode["tier"] = JsonNode.FromString(lf.Tier ?? "public");
                lNode["subject"] = JsonNode.FromString(lf.Subject ?? string.Empty);
                lNode["fact"] = JsonNode.FromString(lf.Fact ?? string.Empty);
                if (!string.IsNullOrEmpty(lf.Source))
                    lNode["source"] = JsonNode.FromString(lf.Source);
                loreArr.Add(lNode);
            }

            var npcDef = JsonNode.NewObject();
            npcDef["name"] = JsonNode.FromString(model.Name ?? string.Empty);
            npcDef["room"] = JsonNode.FromString(model.Room ?? string.Empty);
            if (!string.IsNullOrEmpty(model.RoomPack))
                npcDef["room_pack"] = JsonNode.FromString(model.RoomPack);
            npcDef["tier"] = JsonNode.FromString(model.Tier ?? "minor");
            Items(npcDef, "tags", model.Tags);
            if (loreArr.Count > 0) npcDef["lore"] = loreArr;
            npcDef["profile"] = profile;

            var npcEntry = JsonNode.NewObject();
            npcEntry["kind"] = JsonNode.FromString("npc");
            npcEntry["def"] = npcDef;
            return npcEntry;
        }

        /// <summary>
        /// The `crew_offer` or `passenger` entry that a model stands for, or null. The server refuses every
        /// other field (detachment/crew/content.rs, port/passenger/content.rs).
        /// </summary>
        private static JsonNode RenderTermsEntry(StudioNpcModel model)
        {
            var def = JsonNode.NewObject();
            def["npc"] = JsonNode.FromString(model.EntryId);
            var entry = JsonNode.NewObject();
            entry["def"] = def;
            if (model.Role == "crew" && model.CrewTerms != null)
            {
                var terms = JsonNode.NewObject();
                terms["duties"] = ToStringArrayNode(model.CrewTerms.Duties);
                terms["mission_scope"] = JsonNode.FromString(
                    !string.IsNullOrWhiteSpace(model.CrewTerms.MissionScope)
                        ? model.CrewTerms.MissionScope
                        : "subordinate_operator");
                terms["port"] = JsonNode.FromString(!string.IsNullOrWhiteSpace(model.CrewTerms.Port) ? model.CrewTerms.Port : "ceres");
                terms["schema"] = JsonNode.FromLong(1);
                def["terms"] = terms;
                entry["kind"] = JsonNode.FromString("crew_offer");
                return entry;
            }
            if (model.Role == "passenger" && model.PassengerTerms != null)
            {
                var pass = model.PassengerTerms;
                def["origin"] = JsonNode.FromString(!string.IsNullOrWhiteSpace(pass.Origin) ? pass.Origin : "ceres");
                def["destination"] = JsonNode.FromString(!string.IsNullOrWhiteSpace(pass.Destination) ? pass.Destination : "stickney");
                long openFare = Math.Max(1L, pass.OpeningFareMinor);
                long maxFare = Math.Max(openFare, pass.MaxFareMinor);
                def["opening_fare_minor"] = JsonNode.FromLong(openFare);
                def["max_fare_minor"] = JsonNode.FromLong(maxFare);
                def["funding_minor"] = JsonNode.FromLong(Math.Max(maxFare, pass.FundingMinor));
                entry["kind"] = JsonNode.FromString("passenger");
                return entry;
            }
            return null;
        }

        public static JsonNode ApplyNpcModelToDoc(JsonNode doc, StudioNpcModel model, ContentStudioCatalog catalog = null)
        {
            var next = doc != null && doc.IsObject ? doc.Clone() : JsonNode.NewObject();
            if (!next["entries"].IsObject)
                next["entries"] = JsonNode.NewObject();
            var entries = next["entries"];
            var before = ExtractNpcModels(doc).Find(n => n.EntryId == model.EntryId);
            entries[model.EntryId] = MergeEdit(
                ChildOrNull(entries, model.EntryId),
                before != null ? RenderNpcEntry(before) : null,
                RenderNpcEntry(model));

            string crewKey = model.CrewTerms != null && !string.IsNullOrWhiteSpace(model.CrewTerms.EntryKey)
                ? model.CrewTerms.EntryKey.Trim()
                : $"crew.{model.Slug}";
            string passKey = model.PassengerTerms != null && !string.IsNullOrWhiteSpace(model.PassengerTerms.EntryKey)
                ? model.PassengerTerms.EntryKey.Trim()
                : $"passenger.{model.Slug}";

            var termsEntry = RenderTermsEntry(model);
            string termsKey = termsEntry == null ? null : model.Role == "crew" ? crewKey : passKey;
            foreach (string key in new[]
                     { crewKey, $"crew.{model.Slug}", $"crew_for_hire.{model.Slug}", passKey, $"passenger.{model.Slug}" })
            {
                if (key != termsKey) entries.RemoveKey(key);
            }
            if (termsKey != null)
            {
                var stored = ChildOrNull(entries, termsKey);
                bool refused = model.Role == "passenger" && stored != null && !stored["def"].ContainsKey("opening_fare_minor");
                entries[termsKey] = refused
                    ? termsEntry
                    : MergeEdit(stored, before != null ? RenderTermsEntry(before) : null, termsEntry);
            }

            ReconcileRequires(next, doc, catalog);
            return next;
        }

        /// <summary>
        /// Put the draft of the server's assist into an NPC. A draft of a whole NPC has its texts under
        /// `profile`, and one of a single field has it at the top. The duties of a crew hand stay, because every
        /// draft names some. Returns whether anything was taken.
        /// </summary>
        public static bool ApplyAssistPatchToNpc(StudioNpcModel npc, JsonNode patch, ContentStudioCatalog catalog)
        {
            bool any = false;
            var profile = patch["profile"];
            string Text(JsonNode node, string key, string current)
            {
                if (node[key].Kind != JsonKind.String) return current;
                any = true;
                return node[key].AsString();
            }
            JsonNode Prose(string key) => profile.ContainsKey(key) ? profile : patch;
            void Items(string key, List<string> target)
            {
                if (!Prose(key)[key].IsArray) return;
                any = true;
                target.Clear();
                ContentStudioCatalog.ReadStringList(Prose(key)[key], target);
            }

            npc.Name = Text(patch, "name", npc.Name);
            if (patch["room"].Kind == JsonKind.String && patch["room_pack"].Kind == JsonKind.String)
            {
                npc.RoomPack = Text(patch, "room_pack", npc.RoomPack);
                npc.Room = Text(patch, "room", npc.Room);
            }
            string tier = patch.Str("tier");
            if (tier == "major" || tier == "minor" || tier == "extra") npc.Tier = Text(patch, "tier", npc.Tier);
            npc.Persona = Text(Prose("persona"), "persona", npc.Persona);
            npc.Background = Text(Prose("background"), "background", npc.Background);
            npc.SpeechStyle = Text(Prose("speech_style"), "speech_style", npc.SpeechStyle);
            Items("goals", npc.Goals);
            Items("knows", npc.Knows);
            Items("does_not_know", npc.DoesNotKnow);
            Items("fallback", npc.Fallback);
            Items("watch", npc.Watch);

            // Each draft has the terms and commands of a person for hire, also one for a person who is not.
            if (npc.Role == "crew" && npc.CrewTerms != null)
            {
                Items("interfaces", npc.Interfaces);
                Items("command_refs", npc.CommandRefs);
                // The server names a port by its entry id, and the terms hold its venue.
                string named = patch["terms"].Str("port");
                var port = catalog?.Ports.Find(p => p.Id == named || p.Venue == named);
                if (port != null && port.Venue.Length > 0)
                {
                    any = true;
                    npc.CrewTerms.Port = port.Venue;
                }
            }
            return any;
        }

        public static StudioNpcModel RelocateNpcToPort(StudioNpcModel model, string portId, ContentStudioCatalog catalog)
        {
            if (model == null || catalog == null) return model;
            StudioPortEntry port = null;
            for (int i = 0; i < catalog.Ports.Count; i++)
            {
                if (string.Equals(catalog.Ports[i].Id, portId, StringComparison.Ordinal) ||
                    string.Equals(catalog.Ports[i].Venue, portId, StringComparison.Ordinal))
                {
                    port = catalog.Ports[i];
                    break;
                }
            }
            if (port == null || string.IsNullOrEmpty(port.Area))
                return model;

            model.RoomPack = port.Area;
            for (int i = 0; i < catalog.Stations.Count; i++)
            {
                var st = catalog.Stations[i];
                if (!string.Equals(st.PackId, port.Area, StringComparison.Ordinal)) continue;
                bool hasCurrent = false;
                for (int r = 0; r < st.Rooms.Count; r++)
                {
                    if (string.Equals(st.Rooms[r].Id, model.Room, StringComparison.Ordinal))
                    {
                        hasCurrent = true;
                        break;
                    }
                }
                if (!hasCurrent && st.Rooms.Count > 0)
                    model.Room = st.Rooms[0].Id;
                break;
            }

            // The terms name a port by its venue word ("ceres"), which is what the server matches.
            if (model.CrewTerms != null)
                model.CrewTerms.Port = port.Venue;
            if (model.PassengerTerms != null)
            {
                model.PassengerTerms.Origin = port.Venue;
                if (string.Equals(model.PassengerTerms.Destination, port.Venue, StringComparison.Ordinal))
                {
                    model.PassengerTerms.Destination = string.Equals(port.Venue, "ceres", StringComparison.Ordinal)
                        ? "stickney"
                        : "ceres";
                }
            }

            string newPortTag = $"port_{port.Venue}";
            for (int i = model.Tags.Count - 1; i >= 0; i--)
            {
                if (model.Tags[i].StartsWith("port_", StringComparison.Ordinal))
                    model.Tags.RemoveAt(i);
            }
            if (!string.IsNullOrEmpty(port.Venue) && !model.Tags.Contains(newPortTag))
                model.Tags.Add(newPortTag);

            return model;
        }

        public static List<string> ValidateNpcBounds(StudioNpcModel model)
        {
            var issues = new List<string>();
            if (model == null)
            {
                issues.Add("NPC model is missing.");
                return issues;
            }
            if (string.IsNullOrWhiteSpace(model.Name))
                issues.Add("NPC name is required.");
            else if (Utf8ByteCount(model.Name) > MaxNpcNameBytes)
                issues.Add($"NPC name exceeds {MaxNpcNameBytes} bytes.");
            if (Utf8ByteCount(model.Persona) > MaxNpcPersonaBytes)
                issues.Add($"Persona exceeds {MaxNpcPersonaBytes} bytes.");
            if (Utf8ByteCount(model.Background) > MaxNpcBackgroundBytes)
                issues.Add($"Background exceeds {MaxNpcBackgroundBytes} bytes.");
            if (Utf8ByteCount(model.SpeechStyle) > MaxNpcSpeechBytes)
                issues.Add($"Speech style exceeds {MaxNpcSpeechBytes} bytes.");
            if (model.Goals.Count > MaxNpcListItems)
                issues.Add($"Goals list exceeds {MaxNpcListItems} items.");
            if (model.Knows.Count > MaxNpcListItems)
                issues.Add($"Knows list exceeds {MaxNpcListItems} items.");
            if (model.DoesNotKnow.Count > MaxNpcListItems)
                issues.Add($"Does-not-know list exceeds {MaxNpcListItems} items.");
            if (model.Fallback.Count > MaxNpcFallbackItems)
                issues.Add($"Fallback list exceeds {MaxNpcFallbackItems} lines.");
            if (model.Watch.Count > MaxNpcWatchItems)
                issues.Add($"Watch list exceeds {MaxNpcWatchItems} subjects.");
            return issues;
        }

        public static string NextUniqueEntryId(JsonNode doc, string prefix, string baseSlug)
        {
            var entries = doc != null && doc.IsObject ? doc["entries"].AsObject() : null;
            string cleanBase = string.IsNullOrWhiteSpace(baseSlug) ? "entry" : baseSlug.Trim().ToLowerInvariant();
            int idx = 1;
            while (true)
            {
                string candidate = $"{prefix}.{cleanBase}_{idx}";
                if (entries == null || !entries.ContainsKey(candidate))
                    return candidate;
                idx++;
            }
        }

        public static string NextUniqueCheckpointId(IReadOnlyList<StudioQuestCheckpoint> checkpoints, string baseName = "step")
        {
            var used = new HashSet<string>(StringComparer.Ordinal);
            if (checkpoints != null)
            {
                for (int i = 0; i < checkpoints.Count; i++)
                    if (!string.IsNullOrEmpty(checkpoints[i].Id)) used.Add(checkpoints[i].Id);
            }
            int idx = (checkpoints != null ? checkpoints.Count : 0) + 1;
            while (used.Contains($"{baseName}_{idx}")) idx++;
            return $"{baseName}_{idx}";
        }

        public static JsonNode DuplicateNpcInDoc(JsonNode doc, StudioNpcModel source, out string newEntryId)
        {
            newEntryId = string.Empty;
            if (doc == null || !doc.IsObject || source == null) return doc;
            var entries = doc["entries"].AsObject();
            string baseSlug = (string.IsNullOrWhiteSpace(source.Slug) ? "npc" : source.Slug) + "_copy";
            string slug = baseSlug;
            int n = 2;
            while (entries != null && entries.ContainsKey("npc." + slug))
                slug = $"{baseSlug}_{n++}";

            newEntryId = "npc." + slug;
            var copy = new StudioNpcModel
            {
                Slug = slug,
                EntryId = newEntryId,
                Name = (source.Name ?? "NPC") + " (Copy)",
                Tier = source.Tier,
                RoomPack = source.RoomPack,
                Room = source.Room,
                Enabled = source.Enabled,
                CooldownSeconds = source.CooldownSeconds,
                DailyTokens = source.DailyTokens,
                Persona = source.Persona,
                Background = source.Background,
                SpeechStyle = source.SpeechStyle,
                Role = source.Role,
            };
            copy.Goals.AddRange(source.Goals);
            copy.Knows.AddRange(source.Knows);
            copy.DoesNotKnow.AddRange(source.DoesNotKnow);
            copy.Fallback.AddRange(source.Fallback);
            copy.Watch.AddRange(source.Watch);
            copy.Interfaces.AddRange(source.Interfaces);
            copy.CommandRefs.AddRange(source.CommandRefs);
            copy.Tags.AddRange(source.Tags);
            for (int i = 0; i < source.Lore.Count; i++)
            {
                var l = source.Lore[i];
                copy.Lore.Add(new StudioLoreFact { Tier = l.Tier, Subject = l.Subject, Fact = l.Fact, Source = l.Source });
            }
            if (source.CrewTerms != null)
            {
                copy.CrewTerms = new StudioCrewTerms
                {
                    Schema = source.CrewTerms.Schema,
                    Npc = newEntryId,
                    Port = source.CrewTerms.Port,
                    EntryKind = source.CrewTerms.EntryKind,
                    EntryKey = string.Equals(source.CrewTerms.EntryKind, "crew_offer", StringComparison.Ordinal)
                        ? "crew_offer." + slug
                        : "crew_for_hire." + slug,
                    MissionScope = source.CrewTerms.MissionScope,
                };
                copy.CrewTerms.Duties.Clear();
                copy.CrewTerms.Duties.AddRange(source.CrewTerms.Duties);
            }
            if (source.PassengerTerms != null)
            {
                copy.PassengerTerms = new StudioPassengerTerms
                {
                    Npc = newEntryId,
                    Origin = source.PassengerTerms.Origin,
                    Destination = source.PassengerTerms.Destination,
                    OpeningFareMinor = source.PassengerTerms.OpeningFareMinor,
                    MaxFareMinor = source.PassengerTerms.MaxFareMinor,
                    FundingMinor = source.PassengerTerms.FundingMinor,
                    EntryKey = "passenger." + slug,
                };
            }
            return ApplyNpcModelToDoc(WithEntryCopied(doc, source.EntryId, newEntryId), copy);
        }

        public static JsonNode RemoveNpcFromDoc(JsonNode doc, string entryId, IReadOnlyList<string> codeBoundIds, out bool removed)
        {
            removed = false;
            if (doc == null || !doc.IsObject || string.IsNullOrWhiteSpace(entryId)) return doc;
            if (codeBoundIds != null)
            {
                for (int i = 0; i < codeBoundIds.Count; i++)
                {
                    if (string.Equals(codeBoundIds[i], entryId, StringComparison.Ordinal))
                        return doc;
                }
            }
            if (!doc["entries"].IsObject || !doc["entries"].ContainsKey(entryId)) return doc;
            var next = doc.Clone();
            var entries = next["entries"];
            entries.RemoveKey(entryId);
            var toRemove = new List<string>();
            foreach (var kv in entries.AsObject())
            {
                if (!kv.Value.IsObject) continue;
                string knd = kv.Value.Str("kind", string.Empty);
                if ((knd == "crew_for_hire" || knd == "crew_offer" || knd == "passenger") &&
                    kv.Value["def"].IsObject &&
                    string.Equals(kv.Value["def"].Str("npc", string.Empty), entryId, StringComparison.Ordinal))
                {
                    toRemove.Add(kv.Key);
                }
            }
            for (int i = 0; i < toRemove.Count; i++)
                entries.RemoveKey(toRemove[i]);
            removed = true;
            return next;
        }

        public static JsonNode RemoveLorePoolFromDoc(JsonNode doc, string entryId, out bool removed)
        {
            removed = false;
            if (doc == null || !doc.IsObject || string.IsNullOrWhiteSpace(entryId)) return doc;
            if (!doc["entries"].IsObject || !doc["entries"].ContainsKey(entryId)) return doc;
            var next = doc.Clone();
            next["entries"].RemoveKey(entryId);
            removed = true;
            return next;
        }

        public static bool MoveQuestCheckpoint(StudioQuestModel quest, int index, int delta)
        {
            if (quest == null || quest.Checkpoints == null) return false;
            int target = index + delta;
            if (index < 0 || index >= quest.Checkpoints.Count || target < 0 || target >= quest.Checkpoints.Count || index == target)
                return false;
            var item = quest.Checkpoints[index];
            quest.Checkpoints.RemoveAt(index);
            quest.Checkpoints.Insert(target, item);
            return true;
        }

        public static JsonNode DuplicateQuestInDoc(JsonNode doc, StudioQuestModel source, out string newEntryId)
        {
            newEntryId = string.Empty;
            if (doc == null || !doc.IsObject || source == null) return doc;
            var entries = doc["entries"].AsObject();
            string rawSlug = (source.EntryId ?? "quest").StartsWith("quest.", StringComparison.Ordinal)
                ? source.EntryId.Substring(6)
                : (source.EntryId ?? "quest");
            string baseSlug = rawSlug + "_copy";
            string slug = baseSlug;
            int n = 2;
            while (entries != null && entries.ContainsKey("quest." + slug))
                slug = $"{baseSlug}_{n++}";

            newEntryId = "quest." + slug;
            var copy = new StudioQuestModel
            {
                EntryId = newEntryId,
                Npc = source.Npc,
                NpcPack = source.NpcPack,
                TurnInNpc = source.TurnInNpc,
                TurnInNpcPack = source.TurnInNpcPack,
                TurnInDestination = source.TurnInDestination,
                PrerequisiteKind = source.PrerequisiteKind,
                PrerequisiteQuest = source.PrerequisiteQuest,
                OtherPrerequisite = source.OtherPrerequisite,
                ChoiceGroup = source.ChoiceGroup,
                ChoicePath = source.ChoicePath,
                Category = source.Category,
                RewardSummary = source.RewardSummary,
                AllowRestart = source.AllowRestart,
                Title = (source.Title ?? "Quest") + " (Copy)",
                Destination = source.Destination,
                Introduction = source.Introduction,
                Completion = source.Completion,
            };
            for (int i = 0; i < source.Checkpoints.Count; i++)
            {
                var cp = source.Checkpoints[i];
                copy.Checkpoints.Add(new StudioQuestCheckpoint
                {
                    Id = cp.Id,
                    Title = cp.Title,
                    RoomPack = cp.RoomPack,
                    RoomEntry = cp.RoomEntry,
                    Detail = cp.Detail,
                    Instructions = cp.Instructions,
                    Objective = new StudioQuestObjective
                    {
                        Kind = cp.Objective.Kind,
                        Origin = cp.Objective.Origin,
                        Destination = cp.Objective.Destination,
                        Market = cp.Objective.Market,
                        Unit = cp.Objective.Unit,
                        Commodity = cp.Objective.Commodity,
                        Quantity = cp.Objective.Quantity,
                        NpcPack = cp.Objective.NpcPack,
                        Npc = cp.Objective.Npc,
                        Mode = cp.Objective.Mode,
                        Recipe = cp.Objective.Recipe,
                        Runs = cp.Objective.Runs,
                    },
                });
            }
            return ApplyQuestModelToDoc(WithEntryCopied(doc, source.EntryId, newEntryId), copy);
        }

        // A copy starts from the whole entry, so that it has the fields that the editor does not know too.
        private static JsonNode WithEntryCopied(JsonNode doc, string fromId, string toId)
        {
            var next = doc.Clone();
            if (next["entries"].ContainsKey(fromId))
                next["entries"][toId] = next["entries"][fromId].Clone();
            return next;
        }

        public static JsonNode RemoveQuestFromDoc(JsonNode doc, string entryId, out bool removed)
        {
            removed = false;
            if (doc == null || !doc.IsObject || string.IsNullOrWhiteSpace(entryId)) return doc;
            if (!doc["entries"].IsObject || !doc["entries"].ContainsKey(entryId)) return doc;
            var next = doc.Clone();
            next["entries"].RemoveKey(entryId);
            removed = true;
            return next;
        }

        public static readonly IReadOnlyList<(string Id, string Label, string BaseSlug)> QuestTemplates = new[]
        {
            ("port_trade_run", "Port Trade Run (3 steps)", "trade_run"),
            ("station_inspection", "Station Inspection Tour (3 steps)", "inspection_tour"),
            ("passenger_charter", "Passenger Charter Lift (2 steps)", "passenger_charter"),
            ("surface_survey", "Surface Survey & Ore Sample (3 steps)", "surface_survey"),
        };

        /// <summary>
        /// A traveler that a paid passage in `packId` can name, by entry id or the first one. The server
        /// wants an authored traveler on exactly that route, from a pack that the quest's pack depends on.
        /// </summary>
        private static StudioNpcCatalogEntry FindQuestTraveler(ContentStudioCatalog catalog, string packId, string entryId = null)
        {
            return catalog?.Npcs.Find(n =>
                n.Role == "passenger" && n.Origin.Length > 0 && n.Destination.Length > 0 &&
                n.PackId != packId && (entryId == null || n.EntryId == entryId));
        }

        private static void NameTraveler(StudioQuestObjective objective, StudioNpcCatalogEntry traveler)
        {
            objective.Npc = traveler.EntryId;
            objective.NpcPack = traveler.PackId;
            objective.Origin = traveler.Origin;
            objective.Destination = traveler.Destination;
        }

        /// <summary>Why a template cannot be used in `packId`, or null when it can.</summary>
        public static string QuestTemplateProblem(string templateId, string packId, ContentStudioCatalog catalog)
        {
            return templateId == "passenger_charter" && FindQuestTraveler(catalog, packId) == null
                ? "The catalog lists no traveler with a route in another pack, and the server refuses a paid passage without one."
                : null;
        }

        /// <summary>The pack that a quest must name for an NPC of the catalog, or `fallback` for another NPC.</summary>
        public static string QuestPackOfNpc(ContentStudioCatalog catalog, string npcId, string fallback)
        {
            var npc = catalog?.Npcs.Find(n => n.EntryId == npcId);
            if (npc == null) return fallback;
            return npc.PackId.StartsWith("tacsim.cast.", StringComparison.Ordinal) ? npc.RoomPack : npc.PackId;
        }

        /// <summary>
        /// Bind missing/invalid checkpoint rooms, observation details, contact/passenger NPCs,
        /// and commodities against live catalog stations, cast, and goods (exact parity with web).
        /// </summary>
        public static int AutoWireQuestCheckpoints(StudioQuestModel quest, ContentStudioCatalog catalog, string packId = "")
        {
            if (quest == null) return 0;
            var stations = new List<StudioStationEntry>();
            if (catalog != null)
            {
                for (int i = 0; i < catalog.Stations.Count; i++)
                    if (catalog.Stations[i].Rooms.Count > 0) stations.Add(catalog.Stations[i]);
            }
            var npcs = catalog != null ? catalog.Npcs : null;
            var goods = catalog != null ? catalog.Goods : null;
            int changedCount = 0;

            for (int idx = 0; idx < quest.Checkpoints.Count; idx++)
            {
                var cp = quest.Checkpoints[idx];
                bool touched = false;
                if (cp.Objective == null) cp.Objective = new StudioQuestObjective();

                if (stations.Count > 0)
                {
                    StudioStationEntry station = null;
                    StudioRoomEntry room = null;
                    for (int s = 0; s < stations.Count; s++)
                    {
                        if (string.Equals(stations[s].PackId, cp.RoomPack, StringComparison.Ordinal))
                        {
                            station = stations[s];
                            for (int r = 0; r < station.Rooms.Count; r++)
                            {
                                if (string.Equals(station.Rooms[r].Id, cp.RoomEntry, StringComparison.Ordinal))
                                {
                                    room = station.Rooms[r];
                                    break;
                                }
                            }
                            break;
                        }
                    }
                    bool moved = station == null || room == null;
                    if (moved)
                    {
                        station = station ?? stations[0];
                        room = station.Rooms[idx % station.Rooms.Count];
                        if (!string.Equals(cp.RoomPack, station.PackId, StringComparison.Ordinal) ||
                            !string.Equals(cp.RoomEntry, room.Id, StringComparison.Ordinal))
                        {
                            cp.RoomPack = station.PackId;
                            cp.RoomEntry = room.Id;
                            touched = true;
                        }
                    }
                    if (string.Equals(cp.Objective.Kind, "observation", StringComparison.Ordinal))
                    {
                        // A filled-in detail is the author's own: only a step that moved to another room may need a new one.
                        string det = TacSimQuestIntegrityModel.FoldDetailKeyword(cp.Detail);
                        bool lost = moved && room.Details.Count > 0 &&
                            !room.Details.Exists(d => TacSimQuestIntegrityModel.FoldDetailKeyword(d) == det);
                        if (det.Length == 0 || lost)
                        {
                            cp.Detail = room.Details.Count > 0 ? room.Details[0] : "registry board";
                            touched = true;
                        }
                    }
                }
                else if (string.Equals(cp.Objective.Kind, "observation", StringComparison.Ordinal) &&
                         string.IsNullOrWhiteSpace(cp.Detail))
                {
                    cp.Detail = "registry board";
                    touched = true;
                }

                if (npcs != null && npcs.Count > 0)
                {
                    if (string.Equals(cp.Objective.Kind, "contact", StringComparison.Ordinal) &&
                        !ContainsNpcId(npcs, cp.Objective.Npc))
                    {
                        StudioNpcCatalogEntry picked = null;
                        for (int n = 0; n < npcs.Count; n++)
                        {
                            if (string.Equals(npcs[n].RoomPack, cp.RoomPack, StringComparison.Ordinal))
                            {
                                picked = npcs[n];
                                break;
                            }
                        }
                        picked = picked ?? npcs[0];
                        string pickedPack = picked.PackId.StartsWith("tacsim.cast.", StringComparison.Ordinal)
                            ? picked.RoomPack
                            : picked.PackId;
                        cp.Objective.Npc = picked.EntryId;
                        cp.Objective.NpcPack = !string.IsNullOrEmpty(pickedPack) ? pickedPack : cp.RoomPack;
                        touched = true;
                    }
                    else if (string.Equals(cp.Objective.Kind, "paid_passage", StringComparison.Ordinal))
                    {
                        // A traveler whose route the catalog does not give may be right, so they stay.
                        bool named = false;
                        for (int n = 0; n < npcs.Count; n++)
                            if (npcs[n].EntryId == cp.Objective.Npc && npcs[n].Role == "passenger") named = true;
                        var traveler = FindQuestTraveler(catalog, packId, named ? cp.Objective.Npc : null);
                        if (traveler != null &&
                            (traveler.EntryId != cp.Objective.Npc || traveler.Origin != cp.Objective.Origin || traveler.Destination != cp.Objective.Destination))
                        {
                            NameTraveler(cp.Objective, traveler);
                            touched = true;
                        }
                    }
                    else if (string.Equals(cp.Objective.Kind, "passenger", StringComparison.Ordinal) &&
                             !ContainsNpcId(npcs, cp.Objective.Npc))
                    {
                        StudioNpcCatalogEntry picked = null;
                        for (int n = 0; n < npcs.Count; n++)
                        {
                            if (string.Equals(npcs[n].Role, "passenger", StringComparison.Ordinal))
                            {
                                picked = npcs[n];
                                break;
                            }
                        }
                        picked = picked ?? npcs[0];
                        string pickedPack = picked.PackId.StartsWith("tacsim.cast.", StringComparison.Ordinal)
                            ? picked.RoomPack
                            : picked.PackId;
                        cp.Objective.Npc = picked.EntryId;
                        cp.Objective.NpcPack = !string.IsNullOrEmpty(pickedPack) ? pickedPack : cp.RoomPack;
                        touched = true;
                    }
                }

                if (goods != null && goods.Count > 0 &&
                    (cp.Objective.Kind == "trade" || cp.Objective.Kind == "market_purchase" ||
                     cp.Objective.Kind == "market_sale" || cp.Objective.Kind == "surface_mine"))
                {
                    bool foundGood = false;
                    for (int g = 0; g < goods.Count; g++)
                    {
                        if (string.Equals(goods[g].Id, cp.Objective.Commodity, StringComparison.Ordinal))
                        {
                            foundGood = true;
                            break;
                        }
                    }
                    if (!foundGood)
                    {
                        cp.Objective.Commodity = goods[0].Id;
                        touched = true;
                    }
                }

                if (touched) changedCount++;
            }
            return changedCount;
        }

        private static bool ContainsNpcId(IReadOnlyList<StudioNpcCatalogEntry> npcs, string entryId)
        {
            for (int i = 0; i < npcs.Count; i++)
                if (string.Equals(npcs[i].EntryId, entryId, StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>
        /// Make a quest from a template. `createdModel` is null, and the document is unchanged, when
        /// QuestTemplateProblem has a reason against the template.
        /// </summary>
        public static JsonNode CreateQuestFromTemplate(
            JsonNode doc,
            string templateId,
            string packId,
            ContentStudioCatalog catalog,
            out StudioQuestModel createdModel,
            StudioQuestModel chainFromQuest = null)
        {
            string id = templateId ?? "port_trade_run";
            createdModel = null;
            if (QuestTemplateProblem(id, (packId ?? string.Empty).Trim(), catalog) != null) return doc;
            string baseSlug = "trade_run";
            for (int i = 0; i < QuestTemplates.Count; i++)
            {
                if (string.Equals(QuestTemplates[i].Id, id, StringComparison.Ordinal))
                {
                    baseSlug = QuestTemplates[i].BaseSlug;
                    break;
                }
            }
            string entryId = NextUniqueEntryId(doc, "quest", baseSlug);

            StudioNpcCatalogEntry giver = null;
            if (catalog != null && catalog.Npcs.Count > 0)
            {
                for (int i = 0; i < catalog.Npcs.Count; i++)
                {
                    if (catalog.Npcs[i].Interfaces.Contains("quest") && catalog.Npcs[i].QuestCount < MaxQuestsPerNpc)
                    {
                        giver = catalog.Npcs[i];
                        break;
                    }
                }
                giver = giver ?? catalog.Npcs[0];
            }
            string npcId = giver != null ? giver.EntryId : "npc.oduya";
            string npcPack = giver != null
                ? (giver.PackId.StartsWith("tacsim.cast.", StringComparison.Ordinal) ? giver.RoomPack : giver.PackId)
                : "neighborhood.ceres_freeport";
            if (string.IsNullOrWhiteSpace(npcPack)) npcPack = "neighborhood.ceres_freeport";

            string trimmedPack = (packId ?? string.Empty).Trim();
            var model = new StudioQuestModel
            {
                EntryId = entryId,
                Npc = npcId,
                NpcPack = npcPack,
                PrerequisiteKind = chainFromQuest != null ? "completed" : "open",
                PrerequisiteQuest = chainFromQuest != null
                    ? (!string.IsNullOrEmpty(trimmedPack) ? $"{trimmedPack}/{chainFromQuest.EntryId}" : chainFromQuest.EntryId)
                    : string.Empty,
                Destination = "ceres",
            };

            if (string.Equals(id, "station_inspection", StringComparison.Ordinal))
            {
                model.Category = "station";
                model.Title = "Freeport Berth Inspection Tour";
                model.RewardSummary = "Registry clearance and local factor introduction.";
                model.Introduction = "Walk the concourse to check the posted registry board, confirm your co-op standing, and introduce yourself to the dock factor.";
                model.Completion = "The captain completed the station tour and logged in with the dock factor.";
                model.Checkpoints.Add(new StudioQuestCheckpoint
                {
                    Id = "step_1", Title = "Inspect Registry Notice", RoomPack = "neighborhood.ceres_freeport", RoomEntry = "room.c05_registry",
                    Instructions = "Examine the posted registry board and run +quest/check.",
                    Objective = new StudioQuestObjective { Kind = "observation" },
                });
                model.Checkpoints.Add(new StudioQuestCheckpoint
                {
                    Id = "step_2", Title = "Confirm Co-op Enrollment", RoomPack = "neighborhood.ceres_freeport", RoomEntry = "room.c05_registry",
                    Instructions = "Enroll with the local port cooperative via +coop.",
                    Objective = new StudioQuestObjective { Kind = "coop_enrolment" },
                });
                model.Checkpoints.Add(new StudioQuestCheckpoint
                {
                    Id = "step_3", Title = "Report to Port Contact", RoomPack = "neighborhood.ceres_freeport", RoomEntry = "room.c05_registry",
                    Instructions = "Check in with the assigned port factor to close the inspection.",
                    Objective = new StudioQuestObjective { Kind = "contact", NpcPack = "neighborhood.ceres_freeport", Npc = "npc.akintola" },
                });
            }
            else if (string.Equals(id, "passenger_charter", StringComparison.Ordinal))
            {
                model.Category = "passage";
                model.Title = "Corridor Passenger Charter";
                model.RewardSummary = "Negotiated cabin fare and corridor reputation.";
                model.Introduction = "Meet the waiting traveler, agree on a fair cabin rate, and deliver them safely to their port.";
                model.Completion = "The captain completed the paid passenger charter on time.";
                var traveler = FindQuestTraveler(catalog, trimmedPack);
                model.Checkpoints.Add(new StudioQuestCheckpoint
                {
                    Id = "step_1", Title = "Meet Prospective Passenger", RoomPack = traveler.RoomPack, RoomEntry = traveler.Room,
                    Instructions = "Introduce yourself to the waiting passenger and check berth terms.",
                    Objective = new StudioQuestObjective { Kind = "contact" },
                });
                model.Checkpoints.Add(new StudioQuestCheckpoint
                {
                    Id = "step_2", Title = "Complete Paid Passage", RoomPack = traveler.RoomPack, RoomEntry = traveler.Room,
                    Instructions = "Use +passage to accept and settle the charter.",
                    Objective = new StudioQuestObjective { Kind = "paid_passage" },
                });
                for (int i = 0; i < model.Checkpoints.Count; i++) NameTraveler(model.Checkpoints[i].Objective, traveler);
            }
            else if (string.Equals(id, "surface_survey", StringComparison.Ordinal))
            {
                model.Category = "survey";
                model.Title = "Belt Claim Survey & Core Sample";
                model.RewardSummary = "Claim assay data and raw metal ore haul.";
                model.Introduction = "Take a survey commission from the harbor office, run an orbital scan on an active cluster, and bring back a raw ore core.";
                model.Completion = "The captain logged the orbital scan and returned with an assayed ore sample.";
                model.Checkpoints.Add(new StudioQuestCheckpoint
                {
                    Id = "step_1", Title = "Accept Survey Commission", RoomPack = "neighborhood.ceres_freeport", RoomEntry = "room.c05_registry",
                    Instructions = "Claim an active survey commission at the registry desk.",
                    Objective = new StudioQuestObjective { Kind = "survey_commission" },
                });
                model.Checkpoints.Add(new StudioQuestCheckpoint
                {
                    Id = "step_2", Title = "Execute Orbital Scan", RoomPack = "neighborhood.ceres_freeport", RoomEntry = "room.c05_registry",
                    Instructions = "Scan a belt claim block with your survey scanner.",
                    Objective = new StudioQuestObjective { Kind = "survey", Mode = "scan" },
                });
                model.Checkpoints.Add(new StudioQuestCheckpoint
                {
                    Id = "step_3", Title = "Extract Surface Ore Sample", RoomPack = "neighborhood.ceres_freeport", RoomEntry = "room.c05_registry",
                    Instructions = "Mine 4 units of metal_ore from the surveyed surface block.",
                    Objective = new StudioQuestObjective { Kind = "surface_mine", Commodity = "metal_ore", Quantity = 4 },
                });
            }
            else
            {
                model.Category = "trade";
                model.Title = "Corridor Fittings Trade Run";
                model.RewardSummary = "Market spread profit and harbor trade standing.";
                model.Introduction = "Pick up a manifest of industrial fittings at Ceres, haul them down the corridor, and settle the sale on arrival.";
                model.Completion = "The captain delivered the fittings manifest and settled accounts on schedule.";
                model.Checkpoints.Add(new StudioQuestCheckpoint
                {
                    Id = "step_1", Title = "Acquire Industrial Fittings", RoomPack = "neighborhood.ceres_freeport", RoomEntry = "room.c05_registry",
                    Instructions = "Purchase 2 units of industrial_parts on the Ceres market board.",
                    Objective = new StudioQuestObjective { Kind = "market_purchase", Market = "ceres", Commodity = "industrial_parts", Quantity = 2 },
                });
                model.Checkpoints.Add(new StudioQuestCheckpoint
                {
                    Id = "step_2", Title = "Haul Corridor Cargo", RoomPack = "neighborhood.ceres_freeport", RoomEntry = "room.c05_registry",
                    Instructions = "Carry the fittings manifest from Ceres to Stickney.",
                    Objective = new StudioQuestObjective { Kind = "trade", Origin = "ceres", Destination = "stickney", Commodity = "industrial_parts", Quantity = 2 },
                });
                model.Checkpoints.Add(new StudioQuestCheckpoint
                {
                    Id = "step_3", Title = "Settle Sale at Destination", RoomPack = "neighborhood.ceres_freeport", RoomEntry = "room.c05_registry",
                    Instructions = "Sell 2 units of industrial_parts at the Stickney market counter.",
                    Objective = new StudioQuestObjective { Kind = "market_sale", Market = "stickney", Commodity = "industrial_parts", Quantity = 2 },
                });
            }

            AutoWireQuestCheckpoints(model, catalog, trimmedPack);
            createdModel = model;
            return ApplyQuestModelToDoc(doc, model, catalog);
        }

        // ---- Quests ----

        public static List<StudioQuestModel> ExtractQuestModels(JsonNode doc)
        {
            var result = new List<StudioQuestModel>();
            if (doc == null || !doc.IsObject) return result;
            var entries = doc["entries"].AsObject();
            if (entries == null) return result;

            // The server looks for a giver without `npc_pack` in the quest's own pack.
            string selfPackId = doc["manifest"].IsObject ? doc["manifest"].Str("id", string.Empty) : string.Empty;

            var keys = new List<string>(entries.Keys);
            keys.Sort(StringComparer.Ordinal);
            for (int k = 0; k < keys.Count; k++)
            {
                string entryId = keys[k];
                var entry = entries[entryId];
                if (!entry.IsObject || !string.Equals(entry.Str("kind", string.Empty), "quest", StringComparison.Ordinal))
                    continue;
                var def = entry["def"];
                if (!def.IsObject) continue;

                string prereqKind = "open";
                string prereqQuest = string.Empty;
                JsonNode otherPrereq = null;
                var prereq = def["prerequisite"];
                // The server's default is the paid passage, so a quest without the field has that gate.
                if (!def.ContainsKey("prerequisite") || string.Equals(prereq.AsString(), "paid_passage", StringComparison.Ordinal))
                {
                    prereqKind = "paid_passage";
                }
                else if (prereq.IsObject && prereq["completed"].IsObject)
                {
                    string q = prereq["completed"].Str("quest", string.Empty);
                    if (!string.IsNullOrEmpty(q))
                    {
                        prereqKind = "completed";
                        prereqQuest = q;
                    }
                }
                else if (prereq.IsObject)
                {
                    otherPrereq = prereq;
                    prereqKind = prereq.AsObject().Keys.FirstOrDefault() ?? "open";
                    prereqQuest = string.Join(", ", QuestsIn(prereq));
                }

                var choice = def["choice"];
                var model = new StudioQuestModel
                {
                    EntryId = entryId,
                    Npc = def.Str("npc", "npc.oduya"),
                    NpcPack = def.Str("npc_pack", selfPackId),
                    TurnInNpc = def.Str("turn_in_npc", string.Empty),
                    TurnInNpcPack = def.Str("turn_in_npc_pack", string.Empty),
                    TurnInDestination = def.Str("turn_in_destination", string.Empty),
                    PrerequisiteKind = prereqKind,
                    PrerequisiteQuest = prereqQuest,
                    OtherPrerequisite = otherPrereq,
                    ChoiceGroup = choice.IsObject ? choice.Str("group", string.Empty) : string.Empty,
                    ChoicePath = choice.IsObject ? choice.Str("path", string.Empty) : string.Empty,
                    Category = def.Str("category", string.Empty),
                    RewardSummary = def.Str("reward_summary", string.Empty),
                    AllowRestart = def.Bool("allow_restart", false),
                    Title = def.Str("title", entryId),
                    Destination = def.Str("destination", "ceres"),
                    Introduction = def.Str("introduction", string.Empty),
                    Completion = def.Str("completion", string.Empty),
                };

                var cps = def["checkpoints"].AsArray();
                if (cps != null)
                {
                    for (int i = 0; i < cps.Count; i++)
                    {
                        var c = cps[i];
                        if (!c.IsObject) continue;
                        var objNode = c["objective"];
                        var obj = new StudioQuestObjective
                        {
                            Kind = objNode.IsObject ? objNode.Str("kind", "observation") : "observation",
                            Origin = objNode.IsObject ? objNode.Str("origin", "stickney") : "stickney",
                            Destination = objNode.IsObject ? objNode.Str("destination", "ceres") : "ceres",
                            Market = objNode.IsObject ? objNode.Str("market", "ceres") : "ceres",
                            Unit = objNode.IsObject ? objNode.Str("unit", "tacsim.unit.dray_p") : "tacsim.unit.dray_p",
                            Commodity = objNode.IsObject ? objNode.Str("commodity", "industrial_parts") : "industrial_parts",
                            Quantity = objNode.IsObject ? objNode.Int("quantity", 1) : 1,
                            NpcPack = objNode.IsObject ? objNode.Str("npc_pack", "neighborhood.ceres_freeport") : "neighborhood.ceres_freeport",
                            Npc = objNode.IsObject ? objNode.Str("npc", "npc.akintola") : "npc.akintola",
                            Mode = objNode.IsObject && string.Equals(objNode.Str("mode", "scan"), "sound", StringComparison.Ordinal) ? "sound" : "scan",
                            Recipe = objNode.IsObject ? objNode.Str("recipe", "metals") : "metals",
                            Runs = objNode.IsObject ? objNode.Int("runs", 1) : 1,
                        };
                        model.Checkpoints.Add(new StudioQuestCheckpoint
                        {
                            Id = c.Str("id", $"step_{i + 1}"),
                            Title = c.Str("title", string.Empty),
                            RoomPack = c.Str("room_pack", "neighborhood.ceres_freeport"),
                            RoomEntry = c.Str("room_entry", "room.c05_registry"),
                            Detail = c.Str("detail", string.Empty),
                            Instructions = c.Str("instructions", string.Empty),
                            Objective = obj,
                        });
                    }
                }
                result.Add(model);
            }
            return result;
        }

        /// <summary>Every quest that a prerequisite names, however it does so.</summary>
        private static IEnumerable<string> QuestsIn(JsonNode node)
        {
            if (node.Kind == JsonKind.String) return node.AsString().Contains("quest.") ? new[] { node.AsString() } : Array.Empty<string>();
            return node.IsObject ? node.AsObject().Values.SelectMany(QuestsIn) : node.AsArray()?.SelectMany(QuestsIn) ?? Array.Empty<string>();
        }

        public static List<StudioQuestDagEdge> BuildQuestDagEdges(string packId, IReadOnlyList<StudioQuestModel> quests)
        {
            var edges = new List<StudioQuestDagEdge>();
            if (quests == null) return edges;
            string prefix = (packId ?? string.Empty) + "/";
            for (int i = 0; i < quests.Count; i++)
            {
                var q = quests[i];
                foreach (string src in q.OpensAfter)
                {
                    bool crossPack = src.Contains("/") && !src.StartsWith(prefix, StringComparison.Ordinal);
                    edges.Add(new StudioQuestDagEdge
                    {
                        From = src,
                        To = $"{packId}/{q.EntryId}",
                        CrossPack = crossPack,
                        ChoiceGroup = string.IsNullOrWhiteSpace(q.ChoiceGroup) ? null : q.ChoiceGroup.Trim(),
                    });
                }
            }
            return edges;
        }

        /// <summary>The `quest` entry that a model stands for.</summary>
        private static JsonNode RenderQuestEntry(StudioQuestModel quest, string selfPackId)
        {
            var def = JsonNode.NewObject();
            def["npc"] = JsonNode.FromString(quest.Npc ?? "npc.oduya");
            string npcPack = (quest.NpcPack ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(npcPack) && !string.Equals(npcPack, selfPackId, StringComparison.Ordinal))
                def["npc_pack"] = JsonNode.FromString(npcPack);
            def["title"] = JsonNode.FromString(quest.Title ?? string.Empty);
            def["destination"] = JsonNode.FromString(quest.Destination ?? "ceres");
            def["introduction"] = JsonNode.FromString(quest.Introduction ?? string.Empty);
            def["completion"] = JsonNode.FromString(quest.Completion ?? string.Empty);

            if (string.Equals(quest.PrerequisiteKind, "completed", StringComparison.Ordinal) &&
                !string.IsNullOrWhiteSpace(quest.PrerequisiteQuest))
            {
                var pre = JsonNode.NewObject();
                var comp = JsonNode.NewObject();
                comp["quest"] = JsonNode.FromString(quest.PrerequisiteQuest.Trim());
                pre["completed"] = comp;
                def["prerequisite"] = pre;
            }
            else if (quest.OtherPrerequisite != null && quest.PrerequisiteKind != "open" && quest.PrerequisiteKind != "completed" && quest.PrerequisiteKind != "paid_passage")
            {
                def["prerequisite"] = quest.OtherPrerequisite.Clone();
            }
            else if (!string.Equals(quest.PrerequisiteKind, "paid_passage", StringComparison.Ordinal))
            {
                def["prerequisite"] = JsonNode.FromString("open");
            }

            if (!string.IsNullOrWhiteSpace(quest.TurnInNpc))
                def["turn_in_npc"] = JsonNode.FromString(quest.TurnInNpc.Trim());
            string turnInPack = (quest.TurnInNpcPack ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(turnInPack) && !string.Equals(turnInPack, selfPackId, StringComparison.Ordinal))
                def["turn_in_npc_pack"] = JsonNode.FromString(turnInPack);
            if (!string.IsNullOrWhiteSpace(quest.TurnInDestination))
                def["turn_in_destination"] = JsonNode.FromString(quest.TurnInDestination.Trim());
            if (!string.IsNullOrWhiteSpace(quest.Category))
                def["category"] = JsonNode.FromString(quest.Category.Trim());
            if (!string.IsNullOrWhiteSpace(quest.RewardSummary))
                def["reward_summary"] = JsonNode.FromString(quest.RewardSummary.Trim());
            if (quest.AllowRestart)
                def["allow_restart"] = JsonNode.FromBool(true);

            if (!string.IsNullOrWhiteSpace(quest.ChoiceGroup) && !string.IsNullOrWhiteSpace(quest.ChoicePath))
            {
                var ch = JsonNode.NewObject();
                ch["group"] = JsonNode.FromString(quest.ChoiceGroup.Trim());
                ch["path"] = JsonNode.FromString(quest.ChoicePath.Trim());
                def["choice"] = ch;
            }

            var cpsArr = JsonNode.NewArray();
            for (int i = 0; i < quest.Checkpoints.Count; i++)
            {
                var cp = quest.Checkpoints[i];
                var cpNode = JsonNode.NewObject();
                cpNode["id"] = JsonNode.FromString(cp.Id ?? $"step_{i + 1}");
                cpNode["title"] = JsonNode.FromString(cp.Title ?? string.Empty);
                cpNode["room_pack"] = JsonNode.FromString(cp.RoomPack ?? "neighborhood.ceres_freeport");
                cpNode["room_entry"] = JsonNode.FromString(cp.RoomEntry ?? "room.c05_registry");
                cpNode["instructions"] = JsonNode.FromString(cp.Instructions ?? string.Empty);

                bool isObservation = cp.Objective == null ||
                                     string.Equals(cp.Objective.Kind, "observation", StringComparison.Ordinal);
                if (isObservation)
                {
                    if (!string.IsNullOrEmpty(cp.Detail))
                        cpNode["detail"] = JsonNode.FromString(cp.Detail);
                }
                else
                {
                    var objNode = SerializeQuestObjective(cp.Objective);
                    if (objNode != null) cpNode["objective"] = objNode;
                }
                cpsArr.Add(cpNode);
            }
            def["checkpoints"] = cpsArr;

            var entry = JsonNode.NewObject();
            entry["kind"] = JsonNode.FromString("quest");
            entry["def"] = def;
            return entry;
        }

        public static JsonNode ApplyQuestModelToDoc(JsonNode doc, StudioQuestModel quest, ContentStudioCatalog catalog = null)
        {
            var next = doc != null && doc.IsObject ? doc.Clone() : JsonNode.NewObject();
            if (!next["entries"].IsObject)
                next["entries"] = JsonNode.NewObject();
            string selfPackId = next["manifest"].Str("id", string.Empty).Trim();
            var before = ExtractQuestModels(doc).Find(q => q.EntryId == quest.EntryId);
            next["entries"][quest.EntryId] = MergeEdit(
                ChildOrNull(next["entries"], quest.EntryId),
                before != null ? RenderQuestEntry(before, selfPackId) : null,
                RenderQuestEntry(quest, selfPackId));

            ReconcileRequires(next, doc, catalog);
            return next;
        }

        private static JsonNode SerializeQuestObjective(StudioQuestObjective obj)
        {
            if (obj == null || string.Equals(obj.Kind, "observation", StringComparison.Ordinal))
                return null;
            var node = JsonNode.NewObject();
            node["kind"] = JsonNode.FromString(obj.Kind);
            switch (obj.Kind)
            {
                case "trade":
                    node["origin"] = JsonNode.FromString(obj.Origin ?? "stickney");
                    node["destination"] = JsonNode.FromString(obj.Destination ?? "ceres");
                    node["commodity"] = JsonNode.FromString(obj.Commodity ?? "industrial_parts");
                    node["quantity"] = JsonNode.FromLong(Math.Max(1, obj.Quantity));
                    break;
                case "market_purchase":
                case "market_sale":
                    node["market"] = JsonNode.FromString(string.IsNullOrEmpty(obj.Market) ? "ceres" : obj.Market);
                    node["commodity"] = JsonNode.FromString(obj.Commodity ?? "provisions");
                    node["quantity"] = JsonNode.FromLong(Math.Max(1, obj.Quantity));
                    break;
                case "works_order":
                    node["market"] = JsonNode.FromString(string.IsNullOrEmpty(obj.Market) ? "ceres" : obj.Market);
                    node["recipe"] = JsonNode.FromString(obj.Recipe ?? "metals");
                    node["runs"] = JsonNode.FromLong(Math.Max(1, obj.Runs));
                    break;
                case "ship_refit":
                    node["unit"] = JsonNode.FromString(string.IsNullOrEmpty(obj.Unit) ? "tacsim.unit.dray_p" : obj.Unit);
                    break;
                case "surface_mine":
                    node["commodity"] = JsonNode.FromString(obj.Commodity ?? "carbon_ore");
                    node["quantity"] = JsonNode.FromLong(Math.Max(1, obj.Quantity));
                    break;
                case "passenger":
                case "contact":
                    node["npc_pack"] = JsonNode.FromString(obj.NpcPack ?? "neighborhood.ceres_freeport");
                    node["npc"] = JsonNode.FromString(obj.Npc ?? "npc.akintola");
                    break;
                case "paid_passage":
                    node["origin"] = JsonNode.FromString(obj.Origin ?? "stickney");
                    node["destination"] = JsonNode.FromString(obj.Destination ?? "ceres");
                    node["npc_pack"] = JsonNode.FromString(obj.NpcPack ?? "neighborhood.ceres_freeport");
                    node["npc"] = JsonNode.FromString(obj.Npc ?? "npc.akintola");
                    break;
                case "survey":
                    node["mode"] = JsonNode.FromString(string.Equals(obj.Mode, "sound", StringComparison.Ordinal) ? "sound" : "scan");
                    break;
            }
            return node;
        }

        // ---- Components, Ballistics & Stowage ----

        public static ComponentDocShape DetectComponentDocShape(JsonNode doc)
        {
            if (doc == null || !doc.IsObject) return ComponentDocShape.Unknown;
            if (string.Equals(doc.Str("kind", string.Empty), "mind_script", StringComparison.Ordinal))
                return ComponentDocShape.MindScript;
            if (doc["manifest"].IsObject && doc["entries"].IsObject)
                return ComponentDocShape.RulesPack;
            if (doc["goods"].IsArray && doc["measures"].IsArray)
                return ComponentDocShape.GoodsTable;
            if (doc["resources"].IsArray)
                return ComponentDocShape.ResourceTable;
            if (!string.IsNullOrEmpty(doc.Str("id", string.Empty)) && !doc["role"].IsNull)
                return ComponentDocShape.ToolDef;
            if (doc["tariff"].IsObject)
                return ComponentDocShape.WorkshopTariff;
            if (doc["templates"].IsObject)
                return ComponentDocShape.CabTemplates;
            if (doc["raiders"].IsArray)
                return ComponentDocShape.RaidersTable;
            if (doc["scenarios"].IsArray
                && (doc["chassis"].IsObject
                    || doc["ground"].Kind == JsonKind.String
                    || doc["format"].Kind == JsonKind.Int
                    || doc["format"].Kind == JsonKind.Float))
                return ComponentDocShape.ProvingScenarios;
            if (doc["corvette"].IsObject && doc["raider"].IsObject)
                return ComponentDocShape.PicketCast;
            if (doc["policy"].IsObject && doc["retail"].IsObject && doc["billing"].IsObject)
                return ComponentDocShape.RelayService;
            if (doc["cases"].IsArray && doc["escort_cases"].IsArray && doc["transit_cases"].IsArray)
                return ComponentDocShape.ProvingConduct;
            if (doc["schema"].IsObject && doc["schema"]["sections"].IsArray)
                return ComponentDocShape.MindEnvelope;
            if (!string.IsNullOrEmpty(doc.Str("name", string.Empty))
                && (doc["ops_ceiling"].Kind == JsonKind.Int || doc["ops_ceiling"].Kind == JsonKind.Float || (!string.IsNullOrEmpty(doc.Str("source_sha256", string.Empty)) && doc["functions"].IsArray)))
                return ComponentDocShape.MindManifest;
            return ComponentDocShape.Unknown;
        }

        public static WeaponBallisticsSummary ComputeWeaponBallistics(JsonNode weaponDef)
        {
            var summary = new WeaponBallisticsSummary();
            if (weaponDef == null || !weaponDef.IsObject)
                return summary;

            double cycleMs = Math.Max(1000.0, weaponDef.Double("cycle_ms", 6000.0));
            double burst = Math.Max(1.0, weaponDef.Double("burst_rounds", 1.0));
            double speedCms = Math.Max(0.0, weaponDef.Double("muzzle_speed_cms", 0.0));

            var bandsArr = weaponDef["bands"].AsArray();
            if (bandsArr != null)
            {
                for (int i = 0; i < bandsArr.Count; i++)
                {
                    var b = bandsArr[i];
                    if (!b.IsObject) continue;
                    double maxRangeCm = b.Double("max_range_cm", 0.0);
                    double dispMrad = b.Double("dispersion_mrad", 0.0);
                    double maxRangeM = maxRangeCm / 100.0;
                    double dispRadiusM = Math.Round((maxRangeM * dispMrad) / 1000.0, 2, MidpointRounding.AwayFromZero);
                    double flightTimeS = speedCms > 0.0 ? Math.Round(maxRangeCm / speedCms, 2, MidpointRounding.AwayFromZero) : 0.0;
                    summary.Bands.Add(new WeaponBandPreview
                    {
                        BandIndex = i + 1,
                        MaxRangeM = maxRangeM,
                        DispersionMrad = dispMrad,
                        DispersionRadiusM = dispRadiusM,
                        FlightTimeS = flightTimeS,
                    });
                }
            }

            summary.MaxRangeM = summary.Bands.Count > 0 ? summary.Bands[summary.Bands.Count - 1].MaxRangeM : 0.0;
            summary.RoundsPerMinute = Math.Round((60000.0 / cycleMs) * burst, 1, MidpointRounding.AwayFromZero);
            return summary;
        }

        public static HoldStowageSummary ComputeHoldStowage(double massKg, double volumeL, string stowage)
        {
            double safeMass = !double.IsNaN(massKg) && !double.IsInfinity(massKg) ? Math.Max(1.0, massKg) : 1.0;
            double safeVol = !double.IsNaN(volumeL) && !double.IsInfinity(volumeL) ? Math.Max(1.0, volumeL) : 1.0;
            if (string.Equals(stowage, "stow.propellant", StringComparison.Ordinal) ||
                string.Equals(stowage, "stow.provisions", StringComparison.Ordinal))
            {
                int cap = string.Equals(stowage, "stow.propellant", StringComparison.Ordinal) ? 80 : 120;
                return new HoldStowageSummary
                {
                    DrayMaxUnits = cap,
                    DrayLimitingFactor = "tank/locker",
                    DrayPMaxUnits = cap,
                    DrayPLimitingFactor = "tank/locker",
                };
            }

            int drayByMass = (int)Math.Floor(DrayHoldMassKg / safeMass);
            int drayByVol = (int)Math.Floor(DrayHoldVolumeL / safeVol);
            bool drayCompatible = string.Equals(stowage, "stow.bulk", StringComparison.Ordinal);
            int drayMax = drayCompatible ? Math.Min(drayByMass, drayByVol) : 0;
            string drayFactor = !drayCompatible
                ? "incompatible hold"
                : (drayByMass <= drayByVol ? "mass (weighs out)" : "volume (cubes out)");

            int drayPByMass = (int)Math.Floor(DrayPHoldMassKg / safeMass);
            int drayPByVol = (int)Math.Floor(DrayPHoldVolumeL / safeVol);
            int drayPMax = Math.Min(drayPByMass, drayPByVol);
            string drayPFactor = drayPByMass <= drayPByVol ? "mass (weighs out)" : "volume (cubes out)";

            return new HoldStowageSummary
            {
                DrayMaxUnits = drayMax,
                DrayLimitingFactor = drayFactor,
                DrayPMaxUnits = drayPMax,
                DrayPLimitingFactor = drayPFactor,
            };
        }

        public static JsonNode UpdateRulesPackEntryDef(JsonNode doc, string entryId, JsonNode nextDef)
        {
            var next = doc != null && doc.IsObject ? doc.Clone() : JsonNode.NewObject();
            if (!next["entries"].IsObject) next["entries"] = JsonNode.NewObject();
            var existing = next["entries"][entryId];
            var entry = existing.IsObject ? existing.Clone() : JsonNode.NewObject();
            entry["def"] = nextDef != null ? nextDef.Clone() : JsonNode.NewObject();
            next["entries"][entryId] = entry;
            return next;
        }

        public static JsonNode UpdateGoodRow(JsonNode doc, string goodId, Action<JsonNode> mutator)
        {
            var next = doc != null && doc.IsObject ? doc.Clone() : JsonNode.NewObject();
            var goods = next["goods"].AsArray();
            if (goods == null || mutator == null) return next;
            for (int i = 0; i < goods.Count; i++)
            {
                if (goods[i].IsObject && string.Equals(goods[i].Str("id", string.Empty), goodId, StringComparison.Ordinal))
                {
                    mutator(goods[i]);
                    break;
                }
            }
            return next;
        }

        // ---- Corridor & Station Rooms ----

        public static List<CorridorEntrySummary> ExtractCorridorEntries(JsonNode doc)
        {
            var result = new List<CorridorEntrySummary>();
            if (doc == null || !doc.IsObject) return result;
            var entries = doc["entries"].AsObject();
            if (entries == null) return result;

            var keys = new List<string>(entries.Keys);
            keys.Sort(StringComparer.Ordinal);
            for (int k = 0; k < keys.Count; k++)
            {
                string id = keys[k];
                var entry = entries[id];
                if (!entry.IsObject) continue;
                string kind = entry.Str("kind", "entry");
                var def = entry["def"];
                if (!def.IsObject) def = JsonNode.NewObject();

                if (kind == "port")
                {
                    int orgs = def["orgs"].IsArray ? def["orgs"].Count : 0;
                    int vendors = def["vendors"].IsArray ? def["vendors"].Count : 0;
                    string area = def.Str("area", string.Empty);
                    bool hasSite = def["site"].IsObject;
                    result.Add(new CorridorEntrySummary
                    {
                        Id = id,
                        Kind = "port",
                        Label = def.Str("venue", id),
                        Subtitle = $"{area} | {orgs} orgs | {vendors} vendors{(hasSite ? " | mining site" : string.Empty)}",
                        ReadOnly = false,
                        Def = def,
                    });
                }
                else if (kind == "route")
                {
                    string origin = def.Str("origin", def.Str("from", "?"));
                    string dest = def.Str("destination", def.Str("to", "?"));
                    double durS;
                    if (def.ContainsKey("duration_seconds") && IsNumericNode(def["duration_seconds"]))
                    {
                        durS = def.Double("duration_seconds", 0.0);
                    }
                    else
                    {
                        durS = 0.0;
                        if (def["legs"].IsArray)
                        {
                            var legs = def["legs"].AsArray();
                            for (int i = 0; i < legs.Count; i++)
                                durS += legs[i].Double("base_s", 0.0);
                        }
                    }
                    double days = durS / 86400.0;
                    result.Add(new CorridorEntrySummary
                    {
                        Id = id,
                        Kind = "route",
                        Label = $"{origin} -> {dest}",
                        Subtitle = $"{days.ToString("F1", CultureInfo.InvariantCulture)} IC days ({(long)durS} s)",
                        ReadOnly = false,
                        Def = def,
                    });
                }
                else if (kind == "location")
                {
                    result.Add(new CorridorEntrySummary
                    {
                        Id = id,
                        Kind = "location",
                        Label = def.Str("label", id),
                        Subtitle = $"role: {def.Str("role", "place")} | region: {def.Str("region", def.Str("body", "sol"))}",
                        ReadOnly = false,
                        Def = def,
                    });
                }
                else if (kind == "body")
                {
                    int epochs = def["elements"].IsArray ? def["elements"].Count : 0;
                    result.Add(new CorridorEntrySummary
                    {
                        Id = id,
                        Kind = "body",
                        Label = id,
                        Subtitle = $"JPL Horizons ephemeris ({epochs} epochs, read-only)",
                        ReadOnly = true,
                        Def = def,
                    });
                }
                else if (kind == "room")
                {
                    int details = def["details"].IsObject ? def["details"].Count : 0;
                    result.Add(new CorridorEntrySummary
                    {
                        Id = id,
                        Kind = "room",
                        Label = def.Str("name", id),
                        Subtitle = $"{details} details | {def.Str("kind", "indoor")}",
                        ReadOnly = false,
                        Def = def,
                    });
                }
                else if (kind == "feature")
                {
                    result.Add(new CorridorEntrySummary
                    {
                        Id = id,
                        Kind = "feature",
                        Label = def.Str("name", id),
                        Subtitle = $"feature | {def.Str("feature_kind", def.Str("kind", "wall"))}",
                        ReadOnly = false,
                        Def = def,
                    });
                }
                else if (kind == "region")
                {
                    string name = def.Str("name", id);
                    string body = def.Str("body", string.Empty);
                    if (string.IsNullOrEmpty(body)) body = "sol";
                    string surface = def["background"].IsObject ? def["background"].Str("surface", "regolith") : "regolith";
                    double w = 0.0, h = 0.0;
                    var ext = def["extent"].AsArray();
                    if (ext != null && ext.Count >= 2 && ext[0].IsArray && ext[1].IsArray && ext[0].Count >= 2 && ext[1].Count >= 2)
                    {
                        w = Math.Abs(ext[1][0].AsDouble(0.0) - ext[0][0].AsDouble(0.0));
                        h = Math.Abs(ext[1][1].AsDouble(0.0) - ext[0][1].AsDouble(0.0));
                    }
                    string subtitle = (w > 0.0 && h > 0.0)
                        ? string.Format(CultureInfo.InvariantCulture, "{0} | {1} | {2:0.##}x{3:0.##}m", body, surface, w, h)
                        : $"{body} | {surface} | region";
                    result.Add(new CorridorEntrySummary
                    {
                        Id = id,
                        Kind = "region",
                        Label = name,
                        Subtitle = subtitle,
                        ReadOnly = false,
                        Def = def,
                    });
                }
                else
                {
                    int nodes = def["nodes"].IsObject ? def["nodes"].Count : 0;
                    int pairs = def["pairs"].IsObject ? def["pairs"].Count : 0;
                    string mappedKind = (nodes > 0 || kind == "recipe" || id == "network") ? "relay" : kind;
                    result.Add(new CorridorEntrySummary
                    {
                        Id = id,
                        Kind = mappedKind,
                        Label = def.Str("label", nodes > 0 ? $"Relay Network ({nodes} nodes, {pairs} pairs)" : id),
                        Subtitle = $"kind: {kind}",
                        ReadOnly = false,
                        Def = def,
                    });
                }
            }
            return result;
        }

        public static List<PortOrgDraft> ExtractPortOrgs(JsonNode portDef)
        {
            var list = new List<PortOrgDraft>();
            var arr = portDef != null && portDef.IsObject ? portDef["orgs"].AsArray() : null;
            if (arr == null) return list;
            for (int i = 0; i < arr.Count; i++)
            {
                var o = arr[i];
                if (!o.IsObject) continue;
                list.Add(new PortOrgDraft
                {
                    Id = o.Str("id", string.Empty),
                    Name = o.Str("name", string.Empty),
                    CapitalMajor = o.Double("capital_major", 50000.0),
                    Faction = o.Str("faction", "freeport"),
                });
            }
            return list;
        }

        public static string NextUniquePortOrgId(JsonNode portDef, string baseId = "org", bool asCopy = false)
        {
            var existing = new HashSet<string>(StringComparer.Ordinal);
            var arr = portDef != null && portDef.IsObject ? portDef["orgs"].AsArray() : null;
            if (arr != null)
            {
                for (int i = 0; i < arr.Count; i++)
                {
                    if (!arr[i].IsObject) continue;
                    string id = arr[i].Str("id", string.Empty);
                    if (!string.IsNullOrEmpty(id)) existing.Add(id);
                }
            }
            string cleanBase = string.IsNullOrWhiteSpace(baseId) ? "org" : baseId.Trim();
            if (asCopy)
            {
                string first = cleanBase + "_copy";
                if (!existing.Contains(first)) return first;
                int c = 2;
                while (existing.Contains(first + "_" + c.ToString(CultureInfo.InvariantCulture))) c++;
                return first + "_" + c.ToString(CultureInfo.InvariantCulture);
            }
            int n = 1;
            while (existing.Contains(cleanBase + "_" + n.ToString(CultureInfo.InvariantCulture))) n++;
            return cleanBase + "_" + n.ToString(CultureInfo.InvariantCulture);
        }

        public static JsonNode AddPortOrg(JsonNode portDef, PortOrgDraft org = null)
        {
            var next = portDef != null && portDef.IsObject ? portDef.Clone() : JsonNode.NewObject();
            if (!next["orgs"].IsArray) next["orgs"] = JsonNode.NewArray();
            var row = JsonNode.NewObject();
            row["id"] = JsonNode.FromString(org != null && !string.IsNullOrEmpty(org.Id) ? org.Id : NextUniquePortOrgId(portDef, "org", false));
            row["name"] = JsonNode.FromString(org != null && !string.IsNullOrEmpty(org.Name) ? org.Name : "New Port Organization");
            row["capital_major"] = JsonNode.FromDouble(org != null ? org.CapitalMajor : 50000.0);
            row["faction"] = JsonNode.FromString(org != null && !string.IsNullOrEmpty(org.Faction) ? org.Faction : "freeport");
            next["orgs"].Add(row);
            return next;
        }

        public static JsonNode DuplicatePortOrg(JsonNode portDef, int index)
        {
            if (portDef == null || !portDef.IsObject) return portDef;
            var rawOrgs = portDef["orgs"].AsArray();
            if (rawOrgs == null || index < 0 || index >= rawOrgs.Count) return portDef;
            var next = portDef.Clone();
            var oldOrgs = next["orgs"].AsArray();
            var cloned = oldOrgs[index].Clone();
            string baseId = cloned.Str("id", string.Empty);
            cloned["id"] = JsonNode.FromString(NextUniquePortOrgId(portDef, string.IsNullOrWhiteSpace(baseId) ? "org" : baseId, true));
            string name = cloned.Str("name", string.Empty);
            if (!string.IsNullOrWhiteSpace(name))
                cloned["name"] = JsonNode.FromString(name.Trim() + " (Copy)");
            var updated = JsonNode.NewArray();
            for (int i = 0; i < oldOrgs.Count; i++)
            {
                updated.Add(oldOrgs[i]);
                if (i == index) updated.Add(cloned);
            }
            next["orgs"] = updated;
            return next;
        }

        public static JsonNode RemovePortOrg(JsonNode portDef, int index)
        {
            if (portDef == null || !portDef.IsObject) return portDef;
            var rawOrgs = portDef["orgs"].AsArray();
            if (rawOrgs == null || index < 0 || index >= rawOrgs.Count) return portDef;
            var next = portDef.Clone();
            var oldOrgs = next["orgs"].AsArray();
            var updated = JsonNode.NewArray();
            for (int i = 0; i < oldOrgs.Count; i++)
            {
                if (i == index) continue;
                updated.Add(oldOrgs[i]);
            }
            next["orgs"] = updated;
            return next;
        }

        public static string NextUniqueVendorOrgId(JsonNode portDef, string baseOrg = "new_vendor", bool asCopy = false)
        {
            var existing = new HashSet<string>(StringComparer.Ordinal);
            var arr = portDef != null && portDef.IsObject ? portDef["vendors"].AsArray() : null;
            if (arr != null)
            {
                for (int i = 0; i < arr.Count; i++)
                {
                    if (!arr[i].IsObject) continue;
                    string id = arr[i].Str("org", arr[i].Str("id", string.Empty));
                    if (!string.IsNullOrEmpty(id)) existing.Add(id);
                }
            }
            string cleanBase = string.IsNullOrWhiteSpace(baseOrg) ? "new_vendor" : baseOrg.Trim();
            if (asCopy)
            {
                string first = cleanBase + "_copy";
                if (!existing.Contains(first)) return first;
                int c = 2;
                while (existing.Contains(first + "_" + c.ToString(CultureInfo.InvariantCulture))) c++;
                return first + "_" + c.ToString(CultureInfo.InvariantCulture);
            }
            if (!existing.Contains(cleanBase)) return cleanBase;
            int n = 2;
            while (existing.Contains(cleanBase + "_" + n.ToString(CultureInfo.InvariantCulture))) n++;
            return cleanBase + "_" + n.ToString(CultureInfo.InvariantCulture);
        }

        public static JsonNode AddPortVendor(JsonNode portDef, string portId)
        {
            var next = portDef != null && portDef.IsObject ? portDef.Clone() : JsonNode.NewObject();
            if (!next["vendors"].IsArray) next["vendors"] = JsonNode.NewArray();
            string area = next.Str("area", "neighborhood.ceres_freeport");
            if (string.IsNullOrWhiteSpace(area)) area = "neighborhood.ceres_freeport";
            var vendor = JsonNode.NewObject();
            vendor["org"] = JsonNode.FromString(NextUniqueVendorOrgId(portDef, "new_vendor", false));
            vendor["storefront"] = JsonNode.FromString(area + ".item.exchange_manifold");
            vendor["agent"] = JsonNode.FromString((string.IsNullOrWhiteSpace(portId) ? "port" : portId.Trim()) + ".clerk");
            vendor["signatory"] = JsonNode.FromString(string.Empty);
            vendor["stock"] = JsonNode.NewArray();
            vendor["asks"] = JsonNode.NewArray();
            vendor["bids"] = JsonNode.NewArray();
            next["vendors"].Add(vendor);
            return next;
        }

        public static JsonNode DuplicatePortVendor(JsonNode portDef, int index)
        {
            if (portDef == null || !portDef.IsObject) return portDef;
            var rawVendors = portDef["vendors"].AsArray();
            if (rawVendors == null || index < 0 || index >= rawVendors.Count) return portDef;
            var next = portDef.Clone();
            var oldVendors = next["vendors"].AsArray();
            var cloned = oldVendors[index].Clone();
            string baseOrg = cloned.Str("org", cloned.Str("id", string.Empty));
            cloned["org"] = JsonNode.FromString(NextUniqueVendorOrgId(portDef, string.IsNullOrWhiteSpace(baseOrg) ? "vendor" : baseOrg, true));
            var updated = JsonNode.NewArray();
            for (int i = 0; i < oldVendors.Count; i++)
            {
                updated.Add(oldVendors[i]);
                if (i == index) updated.Add(cloned);
            }
            next["vendors"] = updated;
            return next;
        }

        public static JsonNode RemovePortVendor(JsonNode portDef, int index)
        {
            if (portDef == null || !portDef.IsObject) return portDef;
            var rawVendors = portDef["vendors"].AsArray();
            if (rawVendors == null || index < 0 || index >= rawVendors.Count) return portDef;
            var next = portDef.Clone();
            var oldVendors = next["vendors"].AsArray();
            var updated = JsonNode.NewArray();
            for (int i = 0; i < oldVendors.Count; i++)
            {
                if (i == index) continue;
                updated.Add(oldVendors[i]);
            }
            next["vendors"] = updated;
            return next;
        }

        public static JsonNode AddVendorAsk(JsonNode portDef, int vendorIndex, string good, double priceMajor)
        {
            if (portDef == null || !portDef.IsObject) return portDef;
            var rawVendors = portDef["vendors"].AsArray();
            if (rawVendors == null || vendorIndex < 0 || vendorIndex >= rawVendors.Count || !rawVendors[vendorIndex].IsObject) return portDef;
            var next = portDef.Clone();
            var vendor = next["vendors"][vendorIndex];
            if (!vendor["asks"].IsArray) vendor["asks"] = JsonNode.NewArray();
            var row = JsonNode.NewObject();
            row["good"] = JsonNode.FromString(string.IsNullOrWhiteSpace(good) ? "metals" : good.Trim());
            row["price_major"] = JsonNode.FromDouble(Math.Max(1.0, priceMajor));
            var boards = JsonNode.NewArray();
            boards.Add(JsonNode.FromString("exchange"));
            row["boards"] = boards;
            vendor["asks"].Add(row);
            return next;
        }

        public static JsonNode RemoveVendorAsk(JsonNode portDef, int vendorIndex, int askIndex)
        {
            if (portDef == null || !portDef.IsObject) return portDef;
            var rawVendors = portDef["vendors"].AsArray();
            if (rawVendors == null || vendorIndex < 0 || vendorIndex >= rawVendors.Count || !rawVendors[vendorIndex].IsObject) return portDef;
            var rawAsks = rawVendors[vendorIndex]["asks"].AsArray();
            if (rawAsks == null || askIndex < 0 || askIndex >= rawAsks.Count) return portDef;
            var next = portDef.Clone();
            var oldAsks = next["vendors"][vendorIndex]["asks"].AsArray();
            var updated = JsonNode.NewArray();
            for (int i = 0; i < oldAsks.Count; i++)
            {
                if (i == askIndex) continue;
                updated.Add(oldAsks[i]);
            }
            next["vendors"][vendorIndex]["asks"] = updated;
            return next;
        }

        public static JsonNode AddVendorBid(JsonNode portDef, int vendorIndex, string good, double priceMajor, int intake)
        {
            if (portDef == null || !portDef.IsObject) return portDef;
            var rawVendors = portDef["vendors"].AsArray();
            if (rawVendors == null || vendorIndex < 0 || vendorIndex >= rawVendors.Count || !rawVendors[vendorIndex].IsObject) return portDef;
            var next = portDef.Clone();
            var vendor = next["vendors"][vendorIndex];
            if (!vendor["bids"].IsArray) vendor["bids"] = JsonNode.NewArray();
            var row = JsonNode.NewObject();
            row["good"] = JsonNode.FromString(string.IsNullOrWhiteSpace(good) ? "metal_ore" : good.Trim());
            row["price_major"] = JsonNode.FromDouble(Math.Max(1.0, priceMajor));
            row["intake"] = JsonNode.FromLong(Math.Max(1, intake));
            var boards = JsonNode.NewArray();
            boards.Add(JsonNode.FromString("exchange"));
            row["boards"] = boards;
            vendor["bids"].Add(row);
            return next;
        }

        public static JsonNode RemoveVendorBid(JsonNode portDef, int vendorIndex, int bidIndex)
        {
            if (portDef == null || !portDef.IsObject) return portDef;
            var rawVendors = portDef["vendors"].AsArray();
            if (rawVendors == null || vendorIndex < 0 || vendorIndex >= rawVendors.Count || !rawVendors[vendorIndex].IsObject) return portDef;
            var rawBids = rawVendors[vendorIndex]["bids"].AsArray();
            if (rawBids == null || bidIndex < 0 || bidIndex >= rawBids.Count) return portDef;
            var next = portDef.Clone();
            var oldBids = next["vendors"][vendorIndex]["bids"].AsArray();
            var updated = JsonNode.NewArray();
            for (int i = 0; i < oldBids.Count; i++)
            {
                if (i == bidIndex) continue;
                updated.Add(oldBids[i]);
            }
            next["vendors"][vendorIndex]["bids"] = updated;
            return next;
        }

        public static JsonNode AddVendorMill(JsonNode portDef, int vendorIndex, string ore, string into, int ratioOre = 5, int ratioProduct = 2, int batchT = 20, int perIcDayT = 40)
        {
            if (portDef == null || !portDef.IsObject) return portDef;
            var rawVendors = portDef["vendors"].AsArray();
            if (rawVendors == null || vendorIndex < 0 || vendorIndex >= rawVendors.Count || !rawVendors[vendorIndex].IsObject) return portDef;
            var next = portDef.Clone();
            var vendor = next["vendors"][vendorIndex];
            if (!vendor["mill"].IsArray) vendor["mill"] = JsonNode.NewArray();
            var row = JsonNode.NewObject();
            row["ore"] = JsonNode.FromString(string.IsNullOrWhiteSpace(ore) ? "metal_ore" : ore.Trim());
            row["into"] = JsonNode.FromString(string.IsNullOrWhiteSpace(into) ? "metals" : into.Trim());
            var ratio = JsonNode.NewObject();
            ratio["ore"] = JsonNode.FromLong(Math.Max(1, ratioOre));
            ratio["product"] = JsonNode.FromLong(Math.Max(1, ratioProduct));
            row["ratio"] = ratio;
            row["batch_t"] = JsonNode.FromLong(Math.Max(1, batchT));
            row["per_ic_day_t"] = JsonNode.FromLong(Math.Max(1, perIcDayT));
            vendor["mill"].Add(row);
            return next;
        }

        public static JsonNode RemoveVendorMill(JsonNode portDef, int vendorIndex, int millIndex)
        {
            if (portDef == null || !portDef.IsObject) return portDef;
            var rawVendors = portDef["vendors"].AsArray();
            if (rawVendors == null || vendorIndex < 0 || vendorIndex >= rawVendors.Count || !rawVendors[vendorIndex].IsObject) return portDef;
            var rawMill = rawVendors[vendorIndex]["mill"].AsArray();
            if (rawMill == null || millIndex < 0 || millIndex >= rawMill.Count) return portDef;
            var next = portDef.Clone();
            var oldMill = next["vendors"][vendorIndex]["mill"].AsArray();
            var updated = JsonNode.NewArray();
            for (int i = 0; i < oldMill.Count; i++)
            {
                if (i == millIndex) continue;
                updated.Add(oldMill[i]);
            }
            next["vendors"][vendorIndex]["mill"] = updated;
            return next;
        }

        public static List<PortVendorDraft> ExtractPortVendors(JsonNode portDef)
        {
            var list = new List<PortVendorDraft>();
            var arr = portDef != null && portDef.IsObject ? portDef["vendors"].AsArray() : null;
            if (arr == null) return list;
            for (int i = 0; i < arr.Count; i++)
            {
                var v = arr[i];
                if (!v.IsObject) continue;
                list.Add(new PortVendorDraft
                {
                    Org = v.Str("org", string.Empty),
                    Storefront = v.Str("storefront", string.Empty),
                    Agent = v.Str("agent", string.Empty),
                    Signatory = v.Str("signatory", string.Empty),
                    StockCount = v["stock"].IsArray ? v["stock"].Count : 0,
                    AskCount = v["asks"].IsArray ? v["asks"].Count : 0,
                    BidCount = v["bids"].IsArray ? v["bids"].Count : 0,
                    MillCount = v["mill"].IsArray ? v["mill"].Count : 0,
                });
            }
            return list;
        }

        public static StationRoomDetailDraft ExtractStationRoom(JsonNode roomDef)
        {
            var draft = new StationRoomDetailDraft();
            if (roomDef == null || !roomDef.IsObject) return draft;
            draft.Name = roomDef.Str("name", string.Empty);
            draft.ShortDesc = roomDef.Str("short_desc", string.Empty);
            draft.Desc = roomDef.Str("desc", string.Empty);
            draft.Kind = roomDef.Str("kind", "indoor");
            var detObj = roomDef["details"].AsObject();
            if (detObj != null)
            {
                foreach (var kv in detObj)
                    draft.Details[kv.Key] = kv.Value.AsString(string.Empty);
            }
            return draft;
        }

        public static JsonNode UpsertRoomDetail(JsonNode roomDef, string keyword, string prose)
        {
            var next = roomDef != null && roomDef.IsObject ? roomDef.Clone() : JsonNode.NewObject();
            string cleanKey = (keyword ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(cleanKey)) return next;
            if (!next["details"].IsObject) next["details"] = JsonNode.NewObject();
            next["details"][cleanKey] = JsonNode.FromString(prose ?? string.Empty);
            return next;
        }

        /// <summary>
        /// `old` with the fields of `changes` laid over it, object by object. A preset writes its figures so,
        /// and a field that it does not know stays.
        /// </summary>
        internal static JsonNode LaidOver(JsonNode old, JsonNode changes)
        {
            if (old == null || !old.IsObject || !changes.IsObject) return changes;
            var next = old.Clone();
            foreach (var kv in changes.AsObject()) next[kv.Key] = LaidOver(next[kv.Key], kv.Value);
            return next;
        }

        public static JsonNode RemoveRoomDetail(JsonNode roomDef, string keyword)
        {
            if (roomDef == null || !roomDef.IsObject || string.IsNullOrEmpty(keyword)) return roomDef;
            if (!roomDef["details"].IsObject || !roomDef["details"].ContainsKey(keyword)) return roomDef;
            var next = roomDef.Clone();
            next["details"].RemoveKey(keyword);
            return next;
        }

        private static JsonNode ToStringArrayNode(IReadOnlyList<string> items)
        {
            var arr = JsonNode.NewArray();
            if (items == null) return arr;
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] != null)
                    arr.Add(JsonNode.FromString(items[i]));
            }
            return arr;
        }

        /// <summary>Every pack that the people and quests of <paramref name="doc"/> name.</summary>
        private static SortedSet<string> NeededPacks(JsonNode doc)
        {
            var needed = new SortedSet<string>(StringComparer.Ordinal);
            void Need(string id)
            {
                if (!string.IsNullOrWhiteSpace(id)) needed.Add(id.Trim());
            }
            if (doc == null || !doc["entries"].IsObject) return needed;
            foreach (var entry in doc["entries"].AsObject().Values)
            {
                var def = entry["def"];
                if (entry.Str("kind") == "npc") Need(def.Str("room_pack"));
                if (entry.Str("kind") != "quest") continue;
                Need(def.Str("npc_pack"));
                Need(def.Str("turn_in_npc_pack"));
                string prereq = def["prerequisite"]["completed"].Str("quest", string.Empty);
                if (prereq.IndexOf('/') > 0) Need(prereq.Substring(0, prereq.IndexOf('/')));
                for (int i = 0; i < def["checkpoints"].Count; i++)
                {
                    Need(def["checkpoints"][i].Str("room_pack"));
                    Need(def["checkpoints"][i]["objective"].Str("npc_pack"));
                }
            }
            return needed;
        }

        /// <summary>Bring the pins of <paramref name="doc"/> in step with an edit of its entries: a pack that
        /// they name now is added, and one that only the text before the edit named goes. Every other pin
        /// stays as the author wrote it.</summary>
        private static void ReconcileRequires(JsonNode doc, JsonNode before, ContentStudioCatalog catalog)
        {
            var manifest = doc["manifest"];
            if (!manifest.IsObject) return;
            var needed = NeededPacks(doc);
            var neededBefore = NeededPacks(before);
            var pins = JsonNode.NewArray();
            var pinned = new HashSet<string>(StringComparer.Ordinal) { manifest.Str("id", string.Empty) };
            for (int i = 0; i < manifest["requires"].Count; i++)
            {
                var pin = manifest["requires"][i];
                string id = pin.Str("id", string.Empty);
                if (!needed.Contains(id) && neededBefore.Contains(id)) continue;
                pins.Add(pin);
                pinned.Add(id);
            }
            foreach (string id in needed)
            {
                if (!pinned.Add(id)) continue;
                var pin = JsonNode.NewObject();
                pin["id"] = JsonNode.FromString(id);
                pin["version"] = JsonNode.FromLong(RequiredPackVersion(id, catalog));
                pins.Add(pin);
            }
            manifest["requires"] = pins;
        }
    }
}
