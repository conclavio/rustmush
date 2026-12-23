// The guns, ammunition, space mounts and units that the studio's gun tools read. The base is the
// shipped content packs; a caller lays the server's and the staged packs over it, so that an edited
// or new entry is judged by its own figures (1:1 twin of web/src/lib/content/shipped-guns.ts).
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class GunCatalogEntry
    {
        public string PackId = string.Empty;
        public long PackVersion = 1L;
        public JsonNode Def;
    }

    public sealed class GunCatalog
    {
        public readonly Dictionary<string, GunCatalogEntry> Guns = new Dictionary<string, GunCatalogEntry>(StringComparer.Ordinal);
        public readonly Dictionary<string, GunCatalogEntry> Ammunition = new Dictionary<string, GunCatalogEntry>(StringComparer.Ordinal);
        public readonly Dictionary<string, GunCatalogEntry> Units = new Dictionary<string, GunCatalogEntry>(StringComparer.Ordinal);
        public readonly Dictionary<string, GunCatalogEntry> Mounts = new Dictionary<string, GunCatalogEntry>(StringComparer.Ordinal);
        /// <summary>The ids of the packs that are known to exist.</summary>
        public readonly HashSet<string> Packs = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Set while some of the server's packs are not read.</summary>
        public bool Unread;
    }

    /// <summary>What the loader needs to know of a space_mount row to judge a slot that names it.</summary>
    public sealed class SpaceMountRow
    {
        /// <summary>"laser", "tubes", "spinal" or "point_defence".</summary>
        public string Family = string.Empty;
        /// <summary>The modes a laser row works in.</summary>
        public readonly List<string> LaserModes = new List<string>();
        /// <summary>The rounds a rotary or spinal mount fires at once, and the time to its next burst. 0 for the others.</summary>
        public double BurstRounds;
        public double CycleMs;
    }

    /// <summary>What one gun does with the ammunition it names.</summary>
    public sealed class GunFigures
    {
        public string Id = string.Empty;
        public string Label = string.Empty;
        public string Delivery = "direct";
        public double CycleMs;
        public double BurstRounds;
        public double DamagePerHit;
        public double HeatPerShot;
        public double CountPerLoad;
        public readonly List<(double MaxRangeM, double DispersionMrad)> Bands = new List<(double, double)>();
    }

    /// <summary>The heat ceiling and cooling a gun is judged against, and the unit they come from.</summary>
    public sealed class GunHeatBudget
    {
        public string UnitId = string.Empty;
        public double HeatMax;
        public double DissipationPerS;
    }

    public static class TacSimGunCatalogModel
    {
        private static readonly Lazy<GunCatalog> ShippedCatalog = new Lazy<GunCatalog>(() =>
        {
            var packs = TacSimShippedGunPacks.All;
            var docs = new JsonNode[packs.Length];
            for (int i = 0; i < packs.Length; i++) docs[i] = JsonNode.Parse(packs[i].Json);
            return Lay(docs, new GunCatalog());
        });

        /// <summary>The guns, their ammunition and the units that mount them, as shipped.</summary>
        public static GunCatalog Shipped => ShippedCatalog.Value;

        /// <summary>
        /// What a multi-pack summary's counts cover when only the open file is handed to it. A reference is
        /// looked up in the whole catalog.
        /// </summary>
        public const string SuiteScopeNote = " Counts the open file only.";

        private static double Num(JsonNode value) => value.IsNumber ? value.AsDouble() : 0.0;

        /// <summary>Lay packs over a catalog, by default the shipped one. A later pack wins.</summary>
        public static GunCatalog Lay(IEnumerable<JsonNode> docs, GunCatalog baseCatalog = null)
        {
            var under = baseCatalog ?? Shipped;
            var res = new GunCatalog();
            foreach (var kv in under.Guns) res.Guns[kv.Key] = kv.Value;
            foreach (var kv in under.Ammunition) res.Ammunition[kv.Key] = kv.Value;
            foreach (var kv in under.Units) res.Units[kv.Key] = kv.Value;
            foreach (var kv in under.Mounts) res.Mounts[kv.Key] = kv.Value;
            res.Packs.UnionWith(under.Packs);
            res.Unread = under.Unread;
            if (docs == null) return res;
            foreach (var doc in docs)
            {
                if (doc == null || !doc.IsObject) continue;
                string packId = doc["manifest"].IsObject ? doc["manifest"].Str("id", string.Empty) : string.Empty;
                long packVersion = doc["manifest"].IsObject ? doc["manifest"].Long("version", 1L) : 1L;
                if (packId.Length > 0) res.Packs.Add(packId);
                if (!doc["entries"].IsObject) continue;
                foreach (var kv in doc["entries"].AsObject())
                {
                    if (!kv.Value.IsObject || !kv.Value["def"].IsObject) continue;
                    var row = new GunCatalogEntry
                    {
                        PackId = packId,
                        PackVersion = packVersion == 0L ? 1L : packVersion,
                        Def = kv.Value["def"],
                    };
                    switch (kv.Value.Str("kind", string.Empty))
                    {
                        case "weapon": res.Guns[kv.Key] = row; break;
                        case "ammunition": res.Ammunition[kv.Key] = row; break;
                        case "unit": res.Units[kv.Key] = row; break;
                        case "space_mount": res.Mounts[kv.Key] = row; break;
                    }
                }
            }
            return res;
        }

        /// <summary>
        /// The catalog a studio page judges by: the shipped packs, then the server's, then
        /// <paramref name="docs"/>, which are the staged packs and the open document.
        /// </summary>
        public static GunCatalog ForStudio(ContentStudioCatalog catalog, IEnumerable<JsonNode> docs)
        {
            var under = catalog != null ? Lay(catalog.GunPacks) : Shipped;
            var res = Lay(docs, under);
            if (catalog == null) return res;
            for (int i = 0; i < catalog.Packs.Count; i++) res.Packs.Add(catalog.Packs[i].Id);
            res.Unread = catalog.GunPacksUnread;
            return res;
        }

        /// <summary>
        /// True when a reference that the catalog lacks may still be good: a server pack is unread, or
        /// <paramref name="doc"/> requires a pack that nobody here has seen, such as one published live and
        /// never merged.
        /// </summary>
        public static bool MayMissReferences(JsonNode doc, GunCatalog catalog)
        {
            if (catalog.Unread) return true;
            if (doc == null || !doc.IsObject || !doc["manifest"].IsObject) return false;
            var requires = doc["manifest"]["requires"];
            for (int i = 0; requires.IsArray && i < requires.Count; i++)
            {
                string id = requires[i].IsObject ? requires[i].Str("id", string.Empty).Trim() : string.Empty;
                if (id.Length > 0 && !catalog.Packs.Contains(id)) return true;
            }
            return false;
        }

        private static readonly string[] SpaceMountFamilies = { "laser", "tubes", "spinal", "point_defence" };

        /// <summary>The row a fit's slot names, or null if no known pack declares it.</summary>
        public static SpaceMountRow MountRow(string mountId, GunCatalog catalog = null)
        {
            if (!(catalog ?? Shipped).Mounts.TryGetValue((mountId ?? string.Empty).Trim(), out var mount)) return null;
            var block = mount.Def["family"];
            string family = block.IsObject ? Array.Find(SpaceMountFamilies, f => block[f].IsObject) : null;
            if (family == null) return null;
            var row = new SpaceMountRow { Family = family };
            var modes = family == "laser" ? block["laser"]["modes"] : null;
            foreach (string word in new[] { "offence", "defence" })
                if (modes != null && modes.IsObject && modes[word].IsObject) row.LaserModes.Add(word);
            if (family == "point_defence" || family == "spinal")
            {
                row.BurstRounds = family == "spinal" ? 1.0 : Num(block[family]["burst_rounds"]);
                row.CycleMs = Num(block[family]["cycle_ms"]);
            }
            return row;
        }

        /// <summary>A gun's figures, or null if the catalog holds no such gun or not the ammunition it names.</summary>
        public static GunFigures Figures(string gunId, GunCatalog catalog = null)
        {
            var guns = catalog ?? Shipped;
            if (gunId == null || !guns.Guns.TryGetValue(gunId, out var gun)) return null;
            string ammoId = gun.Def.Str("ammunition", string.Empty).Trim();
            if (!guns.Ammunition.TryGetValue(ammoId, out var ammo)) return null;
            string label = gun.Def.Str("label", string.Empty);
            var res = new GunFigures
            {
                Id = gunId,
                Label = string.IsNullOrEmpty(label) ? gunId : label,
                Delivery = gun.Def.Str("delivery", string.Empty) == "beam" ? "beam" : "direct",
                CycleMs = Num(gun.Def["cycle_ms"]),
                BurstRounds = Num(gun.Def["burst_rounds"]),
                DamagePerHit = Num(ammo.Def["damage"]),
                HeatPerShot = Num(gun.Def["heat_per_shot"]),
                CountPerLoad = Num(ammo.Def["count_per_load"]),
            };
            var bands = gun.Def["bands"];
            for (int i = 0; bands.IsArray && i < bands.Count; i++)
            {
                res.Bands.Add(bands[i].IsObject
                    ? (Num(bands[i]["max_range_cm"]) / 100.0, Num(bands[i]["dispersion_mrad"]))
                    : (0.0, 0.0));
            }
            return res;
        }

        private static bool MountsGun(JsonNode unit, string gunId)
        {
            var components = unit["components"];
            for (int i = 0; components.IsArray && i < components.Count; i++)
            {
                if (!components[i].IsObject || !components[i]["role"].IsObject) continue;
                var role = components[i]["role"];
                if (role.Str("kind", string.Empty) != "weapon") continue;
                if (gunId == null || role.Str("weapon", string.Empty) == gunId) return true;
            }
            return false;
        }

        /// <summary>
        /// The tightest heat budget among the units that mount <paramref name="gunId"/>. A gun that no unit
        /// with a heat ceiling mounts yet is judged against the tightest gun-carrying unit that has one.
        /// </summary>
        public static GunHeatBudget HeatBudget(string gunId, GunCatalog catalog = null)
        {
            GunHeatBudget best = null;
            bool bestMounts = false;
            foreach (var kv in (catalog ?? Shipped).Units)
            {
                var def = kv.Value.Def;
                double heatMax = Num(def["heat_max"]);
                if (heatMax <= 0.0 || !MountsGun(def, null)) continue;
                var row = new GunHeatBudget
                {
                    UnitId = kv.Key,
                    HeatMax = heatMax,
                    DissipationPerS = Num(def["heat_dissipation_per_s"]),
                };
                bool mounts = MountsGun(def, gunId ?? string.Empty);
                if (best == null || (mounts && !bestMounts) || (mounts == bestMounts && IsTighter(row, best)))
                {
                    best = row;
                    bestMounts = mounts;
                }
            }
            return best ?? new GunHeatBudget();
        }

        private static bool IsTighter(GunHeatBudget a, GunHeatBudget b)
        {
            int c = a.DissipationPerS.CompareTo(b.DissipationPerS);
            if (c == 0) c = a.HeatMax.CompareTo(b.HeatMax);
            if (c == 0) c = string.CompareOrdinal(a.UnitId, b.UnitId);
            return c < 0;
        }

        /// <summary>
        /// Units that mount <paramref name="gunId"/> and have no heat ceiling. The loader refuses such a unit
        /// once the gun makes heat: <c>Catalog::build</c> in crates/tacsim/src/definitions/mod.rs.
        /// </summary>
        public static List<string> UnitsWithoutHeatCeiling(string gunId, GunCatalog catalog = null)
        {
            var res = new List<string>();
            foreach (var kv in (catalog ?? Shipped).Units)
            {
                if (Num(kv.Value.Def["heat_max"]) <= 0.0 && MountsGun(kv.Value.Def, gunId ?? string.Empty))
                    res.Add(kv.Key);
            }
            res.Sort(StringComparer.Ordinal);
            return res;
        }
    }
}
