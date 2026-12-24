// A unit design: a unit under an id of the designs' own namespace (doc 31 D-31-9). The server keeps a
// published one in the running world's registry, with its look, and fields it after the next restart without
// a new build. The Content Studio edits its two files like those of any other unit.
// Mirrors web/src/lib/designer/unit-design.ts.
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    /// <summary>What the server's registry takes of a design.</summary>
    public sealed class StudioUnitDesign
    {
        public string Id = string.Empty;
        public int Version = 1;
        public JsonNode Rules;
    }

    public static class TacSimUnitDesignModel
    {
        /// <summary>The prefix of a design's unit id (`DESIGN_UNIT_PREFIX` in crates/tacsim/src/design.rs).</summary>
        public const string DesignPrefix = "tacsim.unit.design.";
        public const string DesignPackPrefix = "tacsim.pack.design.";

        /// <summary>The design in a unit pack, or null for a unit that is none and for any other document.</summary>
        public static StudioUnitDesign DesignOf(JsonNode pack)
        {
            if (pack == null || !pack.IsObject || !TacSimUnitDesignerModel.TryFindUnitDef(pack, out string unitId, out JsonNode def)) return null;
            if (!unitId.StartsWith(DesignPrefix, StringComparison.Ordinal)) return null;
            return new StudioUnitDesign
            {
                Id = unitId,
                Version = pack["manifest"].IsObject ? pack["manifest"].Int("version", 1) : 1,
                Rules = def,
            };
        }

        /// <summary>Whether a look draws the unit.</summary>
        public static bool DrawsUnit(JsonNode look, string unitId)
        {
            var units = look != null && look.IsObject ? look["units"].AsArray() : null;
            return units != null && units.Exists(u => u.Kind == JsonKind.String && u.AsString() == unitId);
        }

        /// <summary>Set the version of a pack. A published design never changes, so a change to it needs the next one.</summary>
        public static JsonNode SetPackVersion(JsonNode doc, int version)
        {
            if (doc == null || !doc.IsObject || !doc["manifest"].IsObject) return doc;
            var next = doc.Clone();
            next["manifest"]["version"] = JsonNode.FromLong(Math.Max(1, version));
            return next;
        }

        /// <summary>
        /// A new design called <paramref name="name"/> that starts from the unit in <paramref name="unitPack"/>
        /// and from <paramref name="look"/>, which draws that unit. Without a look it gets a bare one. Of the
        /// short names for guns it takes those of this unit: one look can draw many units, and the game refuses
        /// a name that no unit of the look carries.
        /// </summary>
        public static WizardResult NewDesignFrom(JsonNode unitPack, JsonNode look, string name)
        {
            if (unitPack == null || !unitPack.IsObject) return null;
            var pack = unitPack.Clone();
            if (!TacSimUnitDesignerModel.TryFindUnitDef(pack, out string sourceId, out JsonNode def)) return null;
            string label = (name ?? string.Empty).Trim();
            string slug = TacSimContentWizardModel.SanitizeSlug(name, "unnamed");
            string unitId = DesignPrefix + slug;
            string packId = DesignPackPrefix + slug;

            def["label"] = JsonNode.FromString(label);
            if (!pack["manifest"].IsObject) pack["manifest"] = JsonNode.NewObject();
            pack["manifest"]["id"] = JsonNode.FromString(packId);
            pack["manifest"]["version"] = JsonNode.FromLong(1);
            pack["manifest"]["digest"] = JsonNode.FromString(new string('0', 64));
            var entries = JsonNode.NewObject();
            foreach (var kv in pack["entries"].AsObject()) entries[kv.Key == sourceId ? unitId : kv.Key] = kv.Value;
            pack["entries"] = entries;

            var drawn = look != null && look.IsObject ? look.Clone() : JsonNode.Parse("{\"short\":\"??\",\"size_cm\":[500,250]}");
            var units = JsonNode.NewArray();
            units.Add(JsonNode.FromString(unitId));
            drawn["units"] = units;
            drawn["label"] = JsonNode.FromString(label);
            var names = drawn["weapons"].AsObject();
            if (names != null)
            {
                var guns = TacSimUnitDesignerModel.UnitCatalogRow(string.Empty, string.Empty, unitId, def)?.WeaponSlots ?? new List<string>();
                var own = JsonNode.NewObject();
                foreach (var kv in names)
                    if (guns.Contains(kv.Key)) own[kv.Key] = kv.Value;
                if (own.AsObject().Count > 0) drawn["weapons"] = own;
                else drawn.RemoveKey("weapons");
            }

            // The names of the files say `design`, as the ids do, so that they are no shipped unit's or look's.
            string lookPath = $"crates/mush-pixel/looks/design_{slug}.json";
            var result = new WizardResult
            {
                Primary = FileOf(packId, $"units/design_{slug}.json", ContentStudioTab.Units, pack),
                Summary = $"Started the design {label} ({unitId}) from {sourceId}, with {(look != null ? "a copy of its look" : "a bare look")}. Publish keeps it in the world's registry, and the game fields it after the next restart.",
            };
            result.Companions.Add(FileOf(lookPath, lookPath, ContentStudioTab.Looks, drawn));
            return result;
        }

        private static WizardGeneratedFile FileOf(string id, string repoPath, ContentStudioTab tab, JsonNode doc)
        {
            return new WizardGeneratedFile
            {
                Id = id,
                RepoPath = repoPath,
                Tab = tab,
                Doc = doc,
                RegistrationSnippet = TacSimContentStudioModel.NewPackRegistrationSnippet(id, repoPath),
            };
        }
    }
}
