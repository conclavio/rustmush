using System;
using System.Collections.Generic;

namespace TacSim.UI
{
    public sealed class StudioGlobalSearchHit
    {
        public string Kind = string.Empty;
        public string EntityId = string.Empty;
        public string Title = string.Empty;
        public string Subtitle = string.Empty;
        public string PackId = string.Empty;
        public ContentStudioTab Tab;
        public string Badge = string.Empty;
        public int Score;
    }

    public sealed class StudioEntityReferenceHit
    {
        public string SourceKind = string.Empty;
        public string SourcePackId = string.Empty;
        public ContentStudioTab SourceTab;
        public string SourceLabel = string.Empty;
        public string Relation = string.Empty;
    }

    public sealed class StudioEntityReferenceReport
    {
        public string EntityId = string.Empty;
        public readonly List<StudioEntityReferenceHit> References = new List<StudioEntityReferenceHit>();
        public readonly List<string> CodeBoundWarnings = new List<string>();
        public bool Traced = true;
        public string UntracedReason = string.Empty;
        public bool SafeToRename => Traced && References.Count == 0 && CodeBoundWarnings.Count == 0;
    }

    /// <summary>
    /// Pure C# parity Global Cross-Pack Omnibox Search and Reverse-Reference Impact Analyzer
    /// (mirrors `web/src/lib/content/global-search.ts`).
    /// </summary>
    public static class TacSimGlobalSearchModel
    {
        public static List<StudioGlobalSearchHit> SearchCatalog(
            ContentStudioCatalog catalog,
            string query,
            string kindFilter = "all",
            int limit = 40)
        {
            var hits = new List<StudioGlobalSearchHit>();
            if (catalog == null) return hits;

            string q = (query ?? string.Empty).Trim().ToLowerInvariant();
            string filter = string.IsNullOrWhiteSpace(kindFilter) ? "all" : kindFilter.Trim().ToLowerInvariant();
            bool Allow(string k) => filter == "all" || filter == k;

            if (Allow("station") || Allow("room") || Allow("item"))
            {
                for (int i = 0; i < catalog.Stations.Count; i++)
                {
                    var st = catalog.Stations[i];
                    if (Allow("station"))
                    {
                        string displayTitle = !string.IsNullOrWhiteSpace(st.Name) ? st.Name : st.PackId;
                        string catBadge = st.Category == "relay_compound"
                            ? "Relay Compound"
                            : st.Category == "surface_site"
                                ? "Surface Site"
                                : "Station";
                        int sc = MatchScore(q, displayTitle, $"{st.PackId} {st.Category} {st.RepoPath} {st.Rooms.Count} rooms");
                        if (sc > 0)
                        {
                            hits.Add(new StudioGlobalSearchHit
                            {
                                Kind = "station",
                                EntityId = st.PackId,
                                Title = displayTitle,
                                Subtitle = $"{st.PackId} | {st.Rooms.Count} rooms | v{st.Version}",
                                PackId = st.PackId,
                                Tab = ContentStudioTab.Stations,
                                Badge = catBadge,
                                Score = sc + 2,
                            });
                        }
                    }
                    if (Allow("room"))
                    {
                        for (int r = 0; r < st.Rooms.Count; r++)
                        {
                            var rm = st.Rooms[r];
                            string sec = $"{rm.Id} {st.PackId} {rm.Zone} {string.Join(" ", rm.Tags)} {string.Join(" ", rm.Details)}";
                            int sc = MatchScore(q, rm.Name, sec);
                            if (sc > 0)
                            {
                                hits.Add(new StudioGlobalSearchHit
                                {
                                    Kind = "room",
                                    EntityId = rm.Id,
                                    Title = rm.Name,
                                    Subtitle = $"{rm.Id} @ {st.PackId}",
                                    PackId = st.PackId,
                                    Tab = ContentStudioTab.Stations,
                                    Badge = "Deck " + rm.FloorIndex,
                                    Score = sc,
                                });
                            }
                        }
                    }
                    if (Allow("item"))
                    {
                        for (int it = 0; it < st.Items.Count; it++)
                        {
                            var item = st.Items[it];
                            string title = string.IsNullOrWhiteSpace(item.Name) ? item.Id : item.Name;
                            int sc = MatchScore(q, title, $"{item.Id} {item.Room} {st.PackId}");
                            if (sc > 0)
                            {
                                hits.Add(new StudioGlobalSearchHit
                                {
                                    Kind = "item",
                                    EntityId = item.Id,
                                    Title = title,
                                    Subtitle = $"{item.Id} @ {item.Room} ({st.PackId})",
                                    PackId = st.PackId,
                                    Tab = ContentStudioTab.Stations,
                                    Badge = "Item",
                                    Score = sc - 1,
                                });
                            }
                        }
                    }
                }
            }

            if (Allow("npc"))
            {
                for (int i = 0; i < catalog.Npcs.Count; i++)
                {
                    var npc = catalog.Npcs[i];
                    string sec = $"{npc.EntryId} {npc.RoomPack} {npc.Room} {npc.Role} {string.Join(" ", npc.Interfaces)} {string.Join(" ", npc.Tags)}";
                    int sc = MatchScore(q, npc.Name, sec);
                    if (sc > 0)
                    {
                        hits.Add(new StudioGlobalSearchHit
                        {
                            Kind = "npc",
                            EntityId = npc.EntryId,
                            Title = npc.Name,
                            Subtitle = $"{npc.EntryId} @ {npc.RoomPack} :: {npc.Room}",
                            PackId = npc.PackId,
                            Tab = ContentStudioTab.Npcs,
                            Badge = npc.CodeBound ? "Code-Bound" : npc.Role,
                            Score = sc + (npc.CodeBound ? 3 : 0),
                        });
                    }
                }
            }

            if (Allow("lore"))
            {
                for (int i = 0; i < catalog.LorePools.Count; i++)
                {
                    var lp = catalog.LorePools[i];
                    int sc = MatchScore(q, lp.EntryId, $"{lp.EntryId} {lp.Tag} {lp.PackId} {lp.EntryCount} lore");
                    if (sc > 0)
                    {
                        hits.Add(new StudioGlobalSearchHit
                        {
                            Kind = "lore",
                            EntityId = lp.EntryId,
                            Title = $"{lp.EntryId} (#{lp.Tag})",
                            Subtitle = $"{lp.PackId} | {lp.EntryCount} lore line(s)",
                            PackId = lp.PackId,
                            Tab = ContentStudioTab.Npcs,
                            Badge = "Lore",
                            Score = sc - 1,
                        });
                    }
                }
            }

            if (Allow("unit"))
            {
                for (int i = 0; i < catalog.Units.Count; i++)
                {
                    var u = catalog.Units[i];
                    string sec = $"{u.UnitId} {u.PackId} {u.UnitClass} {(u.IsShip ? "ship spacecraft" : "ground vehicle")} {string.Join(" ", u.Sections)} {string.Join(" ", u.WeaponSlots)}";
                    int sc = MatchScore(q, u.Label, sec);
                    if (sc > 0)
                    {
                        hits.Add(new StudioGlobalSearchHit
                        {
                            Kind = "unit",
                            EntityId = u.UnitId,
                            Title = u.Label,
                            Subtitle = $"{u.UnitId} | armor {u.TotalArmor}",
                            PackId = u.PackId,
                            Tab = ContentStudioTab.Units,
                            Badge = u.IsShip ? "Ship" : "Unit",
                            Score = sc + 1,
                        });
                    }
                }
            }

            if (Allow("look"))
            {
                for (int i = 0; i < catalog.Looks.Count; i++)
                {
                    var lk = catalog.Looks[i];
                    string sec = $"{lk.Id} {lk.Model} {string.Join(" ", lk.Units)}";
                    int sc = MatchScore(q, lk.Label, sec);
                    if (sc > 0)
                    {
                        hits.Add(new StudioGlobalSearchHit
                        {
                            Kind = "look",
                            EntityId = lk.Id,
                            Title = $"{lk.Label} [{lk.Short}]",
                            Subtitle = $"{lk.RepoPath} | model {(string.IsNullOrEmpty(lk.Model) ? "none" : lk.Model)}",
                            PackId = lk.Id,
                            Tab = ContentStudioTab.Looks,
                            Badge = "Look",
                            Score = sc,
                        });
                    }
                }
            }

            if (Allow("model"))
            {
                for (int i = 0; i < catalog.Models.Count; i++)
                {
                    var m = catalog.Models[i];
                    int sc = MatchScore(q, m.Id, $"{m.AssetPack} {m.SizeWidthCm}x{m.SizeHeightCm}");
                    if (sc > 0)
                    {
                        string ownerLook = string.Empty;
                        for (int j = 0; j < catalog.Looks.Count; j++)
                        {
                            if (string.Equals(catalog.Looks[j].Model, m.Id, StringComparison.Ordinal))
                            {
                                ownerLook = catalog.Looks[j].Id;
                                break;
                            }
                        }
                        hits.Add(new StudioGlobalSearchHit
                        {
                            Kind = "model",
                            EntityId = m.Id,
                            Title = m.Id,
                            Subtitle = $"{m.SizeWidthCm}x{m.SizeHeightCm} cm | {m.AssetPack}",
                            PackId = !string.IsNullOrEmpty(ownerLook) ? ownerLook : (catalog.Looks.Count > 0 ? catalog.Looks[0].Id : string.Empty),
                            Tab = ContentStudioTab.Looks,
                            Badge = !string.IsNullOrEmpty(ownerLook) ? "In Use" : "Baked",
                            Score = sc - 2,
                        });
                    }
                }
            }

            if (Allow("port"))
            {
                string lanePackId = ResolveLanePackId(catalog);
                for (int i = 0; i < catalog.Ports.Count; i++)
                {
                    var p = catalog.Ports[i];
                    string sec = $"{p.Id} {p.Location} {p.Area} {string.Join(" ", p.Orgs)} {string.Join(" ", p.Vendors)}";
                    string venueLabel = string.IsNullOrEmpty(p.Venue) ? p.Id : p.Venue;
                    int sc = MatchScore(q, venueLabel, sec);
                    if (sc > 0)
                    {
                        hits.Add(new StudioGlobalSearchHit
                        {
                            Kind = "port",
                            EntityId = p.Id,
                            Title = $"{venueLabel} ({p.Id})",
                            Subtitle = $"{p.Area} | {p.Orgs.Count} org(s) | {p.Vendors.Count} vendor(s)",
                            PackId = lanePackId,
                            Tab = ContentStudioTab.Corridor,
                            Badge = "Port",
                            Score = sc,
                        });
                    }
                }
            }

            if (Allow("good"))
            {
                string goodsPackId = ResolveGoodsPackId(catalog);
                for (int i = 0; i < catalog.Goods.Count; i++)
                {
                    var g = catalog.Goods[i];
                    int sc = MatchScore(q, g.Label, $"{g.Id} {g.Family} {g.GoodClass} {g.Stowage} {g.ReferenceMajor}cr");
                    if (sc > 0)
                    {
                        hits.Add(new StudioGlobalSearchHit
                        {
                            Kind = "good",
                            EntityId = g.Id,
                            Title = g.Label,
                            Subtitle = $"{g.Id} | {g.ReferenceMajor} cr",
                            PackId = goodsPackId,
                            Tab = ContentStudioTab.Components,
                            Badge = "Good",
                            Score = sc,
                        });
                    }
                }
            }

            if (Allow("cluster"))
            {
                string clusterPackId = ResolveClustersPackId(catalog);
                for (int i = 0; i < catalog.SpaceClusters.Count; i++)
                {
                    var cl = catalog.SpaceClusters[i];
                    string title = string.IsNullOrWhiteSpace(cl.Title) ? cl.Id : cl.Title;
                    int sc = MatchScore(q, title, $"{cl.Id} {cl.Jurisdiction} {cl.RockCount} rocks asteroid claim");
                    if (sc > 0)
                    {
                        hits.Add(new StudioGlobalSearchHit
                        {
                            Kind = "cluster",
                            EntityId = cl.Id,
                            Title = title,
                            Subtitle = $"{cl.Id} | {cl.Jurisdiction} | {cl.RockCount} rock(s)",
                            PackId = clusterPackId,
                            Tab = ContentStudioTab.Corridor,
                            Badge = "Cluster",
                            Score = sc,
                        });
                    }
                }
            }

            if (Allow("pack"))
            {
                for (int i = 0; i < catalog.Packs.Count; i++)
                {
                    var pk = catalog.Packs[i];
                    int sc = MatchScore(q, pk.RepoPath, $"{pk.Id} {pk.Family} {pk.Kind}");
                    if (sc > 0)
                    {
                        hits.Add(new StudioGlobalSearchHit
                        {
                            Kind = "pack",
                            EntityId = pk.Id,
                            Title = pk.RepoPath,
                            Subtitle = $"{pk.Id} | {pk.Family} | v{pk.Version}",
                            PackId = pk.Id,
                            Tab = TabForPackFamily(pk.Family, pk.Id, pk.RepoPath),
                            Badge = pk.Family,
                            Score = sc - 4,
                        });
                    }
                }
            }

            hits.Sort((a, b) =>
            {
                int cmp = b.Score.CompareTo(a.Score);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.Title, b.Title);
            });
            int cap = Math.Max(1, limit);
            if (hits.Count > cap) hits.RemoveRange(cap, hits.Count - cap);
            return hits;
        }

        public static Dictionary<string, int> CountCatalogHitsByKind(ContentStudioCatalog catalog, string query)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["all"] = 0,
                ["station"] = 0,
                ["room"] = 0,
                ["item"] = 0,
                ["npc"] = 0,
                ["lore"] = 0,
                ["unit"] = 0,
                ["look"] = 0,
                ["model"] = 0,
                ["port"] = 0,
                ["good"] = 0,
                ["cluster"] = 0,
                ["pack"] = 0,
            };
            var allHits = SearchCatalog(catalog, query, "all", int.MaxValue);
            counts["all"] = allHits.Count;
            for (int i = 0; i < allHits.Count; i++)
            {
                string k = allHits[i].Kind;
                counts[k] = counts.TryGetValue(k, out int prev) ? prev + 1 : 1;
            }
            return counts;
        }

        public static StudioEntityReferenceReport FindEntityReferences(
            string entityId,
            ContentStudioCatalog catalog,
            string entityKind = null)
        {
            string id = (entityId ?? string.Empty).Trim();
            var report = new StudioEntityReferenceReport { EntityId = id };
            if (string.IsNullOrEmpty(id) || catalog == null) return report;

            string effectiveKind = string.IsNullOrWhiteSpace(entityKind) || string.Equals(entityKind, "all", StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : entityKind.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(effectiveKind))
            {
                for (int i = 0; i < catalog.Goods.Count; i++)
                {
                    if (string.Equals(catalog.Goods[i].Id, id, StringComparison.Ordinal)) { effectiveKind = "good"; break; }
                }
                if (string.IsNullOrEmpty(effectiveKind))
                {
                    for (int i = 0; i < catalog.Units.Count; i++)
                    {
                        if (string.Equals(catalog.Units[i].UnitId, id, StringComparison.Ordinal)) { effectiveKind = "unit"; break; }
                    }
                }
                if (string.IsNullOrEmpty(effectiveKind))
                {
                    bool isPack = false;
                    bool isStation = false;
                    for (int i = 0; i < catalog.Packs.Count; i++)
                        if (string.Equals(catalog.Packs[i].Id, id, StringComparison.Ordinal)) { isPack = true; break; }
                    for (int i = 0; i < catalog.Stations.Count; i++)
                        if (string.Equals(catalog.Stations[i].PackId, id, StringComparison.Ordinal)) { isStation = true; break; }
                    if (isPack && !isStation) effectiveKind = "pack";
                }
            }

            string lanePackId = ResolveLanePackId(catalog);
            for (int i = 0; i < catalog.Ports.Count; i++)
            {
                var p = catalog.Ports[i];
                if (string.Equals(p.Area, id, StringComparison.Ordinal))
                {
                    report.References.Add(new StudioEntityReferenceHit
                    {
                        SourceKind = "Port",
                        SourcePackId = lanePackId,
                        SourceTab = ContentStudioTab.Corridor,
                        SourceLabel = p.Id,
                        Relation = "Port area binds to this station neighborhood pack",
                    });
                }
                foreach (var kv in p.Rooms)
                {
                    if (string.Equals(kv.Value, id, StringComparison.Ordinal) ||
                        kv.Value.EndsWith("." + id, StringComparison.Ordinal) ||
                        (!string.IsNullOrEmpty(p.Area) && string.Equals($"{p.Area}.{kv.Value}", id, StringComparison.Ordinal)))
                    {
                        report.References.Add(new StudioEntityReferenceHit
                        {
                            SourceKind = "Port Room Binding",
                            SourcePackId = lanePackId,
                            SourceTab = ContentStudioTab.Corridor,
                            SourceLabel = $"{p.Id} :: {kv.Key}",
                            Relation = $"Port role '{kv.Key}' points to {kv.Value}",
                        });
                    }
                }
                if (p.Vendors.Contains(id) || p.Orgs.Contains(id))
                {
                    report.References.Add(new StudioEntityReferenceHit
                    {
                        SourceKind = "Port Vendor/Org",
                        SourcePackId = lanePackId,
                        SourceTab = ContentStudioTab.Corridor,
                        SourceLabel = p.Id,
                        Relation = "Listed in port orgs/vendors",
                    });
                }
            }

            for (int i = 0; i < catalog.Npcs.Count; i++)
            {
                var npc = catalog.Npcs[i];
                if (string.Equals(npc.EntryId, id, StringComparison.Ordinal) && npc.CodeBound)
                {
                    for (int b = 0; b < npc.CodeBindings.Count; b++)
                        report.CodeBoundWarnings.Add("Code-bound in Rust: " + npc.CodeBindings[b]);
                }
                if (string.Equals(npc.Room, id, StringComparison.Ordinal) ||
                    string.Equals(npc.RoomPack, id, StringComparison.Ordinal) ||
                    string.Equals($"{npc.RoomPack}.{npc.Room}", id, StringComparison.Ordinal))
                {
                    report.References.Add(new StudioEntityReferenceHit
                    {
                        SourceKind = "NPC",
                        SourcePackId = npc.PackId,
                        SourceTab = ContentStudioTab.Npcs,
                        SourceLabel = $"{npc.Name} ({npc.EntryId})",
                        Relation = $"Stationed in {npc.RoomPack} :: {npc.Room}",
                    });
                    if (npc.CodeBound)
                        report.CodeBoundWarnings.Add($"NPC {npc.Name} ({npc.EntryId}) in this location is code-bound.");
                }
            }

            for (int i = 0; i < catalog.Stations.Count; i++)
            {
                var st = catalog.Stations[i];
                for (int j = 0; j < st.Items.Count; j++)
                {
                    var item = st.Items[j];
                    if (string.Equals(item.Room, id, StringComparison.Ordinal) ||
                        string.Equals($"{st.PackId}.{item.Room}", id, StringComparison.Ordinal))
                    {
                        report.References.Add(new StudioEntityReferenceHit
                        {
                            SourceKind = "Storefront Item",
                            SourcePackId = st.PackId,
                            SourceTab = ContentStudioTab.Stations,
                            SourceLabel = $"{item.Name} ({item.Id})",
                            Relation = $"Placed in {item.Room}",
                        });
                    }
                }
            }

            for (int i = 0; i < catalog.Looks.Count; i++)
            {
                var lk = catalog.Looks[i];
                if (lk.Units.Contains(id))
                {
                    report.References.Add(new StudioEntityReferenceHit
                    {
                        SourceKind = "Unit Look",
                        SourcePackId = lk.Id,
                        SourceTab = ContentStudioTab.Looks,
                        SourceLabel = $"{lk.Label} [{lk.Short}]",
                        Relation = "Renders this unit's paper-doll & look",
                    });
                }
                if (string.Equals(lk.Model, id, StringComparison.Ordinal))
                {
                    report.References.Add(new StudioEntityReferenceHit
                    {
                        SourceKind = "Unit Look Model",
                        SourcePackId = lk.Id,
                        SourceTab = ContentStudioTab.Looks,
                        SourceLabel = lk.Label,
                        Relation = "Uses this baked 3D model",
                    });
                }
            }

            for (int i = 0; i < catalog.LorePools.Count; i++)
            {
                var lp = catalog.LorePools[i];
                if (string.Equals(lp.PackId, id, StringComparison.Ordinal) ||
                    string.Equals(lp.EntryId, id, StringComparison.Ordinal))
                {
                    report.References.Add(new StudioEntityReferenceHit
                    {
                        SourceKind = "Lore Pool",
                        SourcePackId = lp.PackId,
                        SourceTab = ContentStudioTab.Npcs,
                        SourceLabel = $"{lp.EntryId} (#{lp.Tag})",
                        Relation = $"{lp.EntryCount} lore lines",
                    });
                }
            }

            for (int i = 0; i < catalog.Stations.Count; i++)
            {
                var st = catalog.Stations[i];
                for (int j = 0; j < st.Items.Count; j++)
                {
                    var item = st.Items[j];
                    if (string.Equals(item.Id, id, StringComparison.Ordinal) ||
                        string.Equals($"{st.PackId}.{item.Id}", id, StringComparison.Ordinal))
                    {
                        string stName = string.IsNullOrWhiteSpace(st.Name) ? st.PackId : st.Name;
                        string itemName = string.IsNullOrWhiteSpace(item.Name) ? item.Id : item.Name;
                        report.References.Add(new StudioEntityReferenceHit
                        {
                            SourceKind = "Station Room",
                            SourcePackId = st.PackId,
                            SourceTab = ContentStudioTab.Stations,
                            SourceLabel = $"{stName} :: {item.Room}",
                            Relation = $"Hosts storefront item {itemName}",
                        });
                    }
                }
            }

            string clusterPackId = ResolveClustersPackId(catalog);
            for (int i = 0; i < catalog.SpaceClusters.Count; i++)
            {
                var cl = catalog.SpaceClusters[i];
                if (string.Equals(cl.Jurisdiction, id, StringComparison.Ordinal) ||
                    string.Equals(cl.Id, id, StringComparison.Ordinal))
                {
                    string clTitle = string.IsNullOrWhiteSpace(cl.Title) ? cl.Id : cl.Title;
                    report.References.Add(new StudioEntityReferenceHit
                    {
                        SourceKind = "Mining Cluster",
                        SourcePackId = clusterPackId,
                        SourceTab = ContentStudioTab.Corridor,
                        SourceLabel = $"{clTitle} ({cl.Id})",
                        Relation = $"Jurisdiction '{cl.Jurisdiction}' | {cl.RockCount} rock(s)",
                    });
                }
            }

            if (effectiveKind == "good")
            {
                report.Traced = false;
                report.UntracedReason = "Not traced for goods: markets, hardware chains, recipes, and quests are not scanned client-side.";
            }
            else if (effectiveKind == "unit")
            {
                report.Traced = false;
                report.UntracedReason = "Partial trace only: unit looks are checked, but arenas, encounters, picket cast, and ship rosters are not scanned client-side.";
            }
            else if (effectiveKind == "pack")
            {
                report.Traced = false;
                report.UntracedReason = "Partial trace only: pack manifest requires, cross-pack room exits, and quest prerequisites are not scanned client-side.";
            }

            return report;
        }

        private static string ResolveGoodsPackId(ContentStudioCatalog catalog)
        {
            if (catalog != null)
            {
                for (int i = 0; i < catalog.Packs.Count; i++)
                {
                    var pk = catalog.Packs[i];
                    string rp = pk.RepoPath ?? string.Empty;
                    string id = pk.Id ?? string.Empty;
                    if (string.Equals(rp, "market/goods.json", StringComparison.Ordinal) ||
                        rp.EndsWith("/market/goods.json", StringComparison.Ordinal) ||
                        id.IndexOf("goods", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return id;
                    }
                }
            }
            return "market/goods.json";
        }

        private static string ResolveClustersPackId(ContentStudioCatalog catalog)
        {
            if (catalog != null)
            {
                for (int i = 0; i < catalog.Packs.Count; i++)
                {
                    var pk = catalog.Packs[i];
                    string rp = pk.RepoPath ?? string.Empty;
                    string id = pk.Id ?? string.Empty;
                    if (rp.IndexOf("clusters", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        id.IndexOf("clusters", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        string.Equals(pk.Kind, "space_clusters", StringComparison.Ordinal))
                    {
                        return id;
                    }
                }
            }
            return "space/clusters.json";
        }

        private static string ResolveLanePackId(ContentStudioCatalog catalog)
        {
            if (catalog != null)
            {
                for (int i = 0; i < catalog.Packs.Count; i++)
                {
                    var pk = catalog.Packs[i];
                    string rp = pk.RepoPath ?? string.Empty;
                    string id = pk.Id ?? string.Empty;
                    if (rp.StartsWith("lane/", StringComparison.Ordinal) ||
                        rp.Contains("/lane/") ||
                        id.StartsWith("tacsim.lane.", StringComparison.Ordinal))
                    {
                        return id;
                    }
                }
            }
            return "tacsim.lane.ceres_phobos";
        }

        private static ContentStudioTab TabForPackFamily(string family, string id, string repoPath)
        {
            string cid = id ?? string.Empty;
            string rp = repoPath ?? string.Empty;
            if (cid.StartsWith("neighborhood.", StringComparison.Ordinal) ||
                rp.StartsWith("atlas/neighborhood.", StringComparison.Ordinal) ||
                rp.Contains("/atlas/neighborhood."))
                return ContentStudioTab.Stations;
            if (cid.StartsWith("region.", StringComparison.Ordinal) ||
                rp.StartsWith("atlas/region.", StringComparison.Ordinal) ||
                rp.Contains("/atlas/region."))
                return ContentStudioTab.Corridor;
            if (family == "npc") return ContentStudioTab.Npcs;
            if (family == "quest") return ContentStudioTab.Quests;
            if (family == "unit" || rp.StartsWith("units/", StringComparison.Ordinal) || rp.Contains("/units/"))
                return ContentStudioTab.Units;
            if (family == "look" || rp.StartsWith("crates/mush-pixel/looks/", StringComparison.Ordinal)) return ContentStudioTab.Looks;
            if (family == "corridor") return ContentStudioTab.Corridor;
            return ContentStudioTab.Components;
        }

        private static int MatchScore(string q, string primary, string secondary)
        {
            if (string.IsNullOrEmpty(q)) return 10;
            string p = (primary ?? string.Empty).ToLowerInvariant();
            string s = (secondary ?? string.Empty).ToLowerInvariant();
            if (p == q) return 100;
            if (p.StartsWith(q, StringComparison.Ordinal)) return 80;
            if (p.Contains(q)) return 60;
            if (s.Contains(q)) return 35;
            string[] tokens = q.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length > 1)
            {
                string combined = p + " " + s;
                bool all = true;
                for (int i = 0; i < tokens.Length; i++)
                {
                    if (!combined.Contains(tokens[i]))
                    {
                        all = false;
                        break;
                    }
                }
                if (all) return 45;
            }
            return 0;
        }
    }
}
