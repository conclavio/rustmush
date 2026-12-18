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
        public bool SafeToRename => References.Count == 0 && CodeBoundWarnings.Count == 0;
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

            if (Allow("station") || Allow("room"))
            {
                for (int i = 0; i < catalog.Stations.Count; i++)
                {
                    var st = catalog.Stations[i];
                    if (Allow("station"))
                    {
                        int sc = MatchScore(q, st.PackId, st.RepoPath);
                        if (sc > 0)
                        {
                            hits.Add(new StudioGlobalSearchHit
                            {
                                Kind = "station",
                                EntityId = st.PackId,
                                Title = st.PackId,
                                Subtitle = $"{st.Rooms.Count} rooms | v{st.Version}",
                                PackId = st.PackId,
                                Tab = ContentStudioTab.Stations,
                                Badge = "Station",
                                Score = sc + 2,
                            });
                        }
                    }
                    if (Allow("room"))
                    {
                        for (int r = 0; r < st.Rooms.Count; r++)
                        {
                            var rm = st.Rooms[r];
                            string sec = $"{rm.Id} {st.PackId} {rm.Zone} {string.Join(" ", rm.Tags)}";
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
                }
            }

            if (Allow("npc"))
            {
                for (int i = 0; i < catalog.Npcs.Count; i++)
                {
                    var npc = catalog.Npcs[i];
                    string sec = $"{npc.EntryId} {npc.RoomPack} {npc.Room} {npc.Role} {string.Join(" ", npc.Tags)}";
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

            if (Allow("unit"))
            {
                for (int i = 0; i < catalog.Units.Count; i++)
                {
                    var u = catalog.Units[i];
                    string sec = $"{u.UnitId} {u.PackId} {u.UnitClass}";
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
                            Subtitle = $"{lk.RepoPath} | model {lk.Model}",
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
                    int sc = MatchScore(q, m.Id, m.AssetPack);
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
                for (int i = 0; i < catalog.Ports.Count; i++)
                {
                    var p = catalog.Ports[i];
                    string sec = $"{p.Id} {p.Location} {p.Area}";
                    int sc = MatchScore(q, string.IsNullOrEmpty(p.Venue) ? p.Id : p.Venue, sec);
                    if (sc > 0)
                    {
                        hits.Add(new StudioGlobalSearchHit
                        {
                            Kind = "port",
                            EntityId = p.Id,
                            Title = $"{p.Venue} ({p.Id})",
                            Subtitle = $"{p.Area} | {p.Vendors.Count} vendor(s)",
                            PackId = "tacsim.lane.ceres_phobos",
                            Tab = ContentStudioTab.Corridor,
                            Badge = "Port",
                            Score = sc,
                        });
                    }
                }
            }

            if (Allow("good"))
            {
                for (int i = 0; i < catalog.Goods.Count; i++)
                {
                    var g = catalog.Goods[i];
                    int sc = MatchScore(q, g.Label, $"{g.Id} {g.Stowage}");
                    if (sc > 0)
                    {
                        hits.Add(new StudioGlobalSearchHit
                        {
                            Kind = "good",
                            EntityId = g.Id,
                            Title = g.Label,
                            Subtitle = $"{g.Id} | {g.ReferenceMajor} cr",
                            PackId = "market/goods.json",
                            Tab = ContentStudioTab.Components,
                            Badge = "Good",
                            Score = sc,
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

        public static StudioEntityReferenceReport FindEntityReferences(string entityId, ContentStudioCatalog catalog)
        {
            string id = (entityId ?? string.Empty).Trim();
            var report = new StudioEntityReferenceReport { EntityId = id };
            if (string.IsNullOrEmpty(id) || catalog == null) return report;

            for (int i = 0; i < catalog.Ports.Count; i++)
            {
                var p = catalog.Ports[i];
                if (string.Equals(p.Area, id, StringComparison.Ordinal))
                {
                    report.References.Add(new StudioEntityReferenceHit
                    {
                        SourceKind = "Port",
                        SourcePackId = "tacsim.lane.ceres_phobos",
                        SourceTab = ContentStudioTab.Corridor,
                        SourceLabel = p.Id,
                        Relation = "Port area binds to this station neighborhood pack",
                    });
                }
                foreach (var kv in p.Rooms)
                {
                    if (string.Equals(kv.Value, id, StringComparison.Ordinal) || kv.Value.EndsWith("." + id, StringComparison.Ordinal))
                    {
                        report.References.Add(new StudioEntityReferenceHit
                        {
                            SourceKind = "Port Room Binding",
                            SourcePackId = "tacsim.lane.ceres_phobos",
                            SourceTab = ContentStudioTab.Corridor,
                            SourceLabel = $"{p.Id} :: {kv.Key}",
                            Relation = $"Port role '{kv.Key}' points to {kv.Value}",
                        });
                    }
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

            return report;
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
            return 0;
        }
    }
}
