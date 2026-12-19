using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class CloneTargetPreview
    {
        public string Slug = string.Empty;
        public string NewId = string.Empty;
        public string NewRepoPath = string.Empty;
        public ContentStudioTab Tab;
    }

    /// <summary>
    /// Pure C# parity One-Click Pack &amp; Document Cloner (mirrors `web/src/lib/content/pack-cloner.ts`).
    /// Deep-clones any station, region biome, unit/ship, look, weapon/sensor/space-mount/ammo/arena/recipe,
    /// cast, quest, or mind script under a fresh slug, remapping `manifest.id`, collision-prone entry keys,
    /// internal references, optional display labels, and resetting `version: 1` &amp; `digest`.
    /// </summary>
    public static class TacSimPackClonerModel
    {
        private static readonly string ZeroDigest = new string('0', 64);

        private static readonly (string folder, string entryPrefix)[] FamilyEntryPrefixes =
        {
            ("units/", "tacsim.unit."),
            ("weapons/", "tacsim.weapon."),
            ("sensors/", "tacsim.sensor."),
            ("ammunition/", "tacsim.ammunition."),
            ("plants/", "tacsim.plant."),
            ("space/", "tacsim.space_mount."),
            ("arenas/", "tacsim.arena."),
        };

        private static string NormalizeContentRepoPath(string raw)
        {
            string trimmed = (raw ?? string.Empty).Trim().Replace('\\', '/');
            if (trimmed.StartsWith("crates/tacsim/content/", StringComparison.Ordinal))
                return trimmed.Substring("crates/tacsim/content/".Length);
            return trimmed;
        }

        public static CloneTargetPreview PreviewCloneTarget(
            string originalId,
            string originalRepoPath,
            string rawNewSlug)
        {
            string slug = TacSimContentWizardModel.SanitizeSlug(rawNewSlug, "cloned_pack");
            string cleanRepo = NormalizeContentRepoPath(originalRepoPath);
            string newRepoPath = DeriveNewRepoPath(cleanRepo, slug);
            string newId = DeriveNewPackId(originalId ?? string.Empty, cleanRepo, slug);
            var tab = InferTabForPath(newRepoPath);
            return new CloneTargetPreview
            {
                Slug = slug,
                NewId = newId,
                NewRepoPath = newRepoPath,
                Tab = tab,
            };
        }

        public static WizardResult CloneDocumentWithNewSlug(
            JsonNode sourceDoc,
            string originalId,
            string originalRepoPath,
            string rawNewSlug,
            string rawNewLabel = "")
        {
            var preview = PreviewCloneTarget(originalId, originalRepoPath, rawNewSlug);
            string slug = preview.Slug;
            string cleanRepo = NormalizeContentRepoPath(originalRepoPath);
            string newRepoPath = preview.NewRepoPath;
            string newId = preview.NewId;
            var tab = preview.Tab;
            string label = (rawNewLabel ?? string.Empty).Trim();
            var remappedNotes = new List<string>();

            var cloned = sourceDoc != null ? sourceDoc.Clone() : JsonNode.NewObject();

            // 1. Station neighborhood pack: remap `neighborhood.<old>` references & optional display name
            bool isNeighborhood = (!string.IsNullOrEmpty(originalId) && originalId.StartsWith("neighborhood.", StringComparison.Ordinal)) ||
                                  cleanRepo.StartsWith("atlas/neighborhood.", StringComparison.Ordinal);
            if (isNeighborhood && newId.StartsWith("neighborhood.", StringComparison.Ordinal))
            {
                if (!string.IsNullOrEmpty(originalId) && !string.Equals(originalId, newId, StringComparison.Ordinal))
                {
                    cloned = ReplaceStringPrefixDeep(cloned, originalId, newId);
                    remappedNotes.Add($"{originalId} -> {newId}");
                }
                if (!string.IsNullOrEmpty(label) && cloned.IsObject && cloned["entries"].IsObject)
                {
                    var entriesObj = cloned["entries"];
                    var nb = entriesObj["neighborhood"];
                    string oldName = nb.IsObject && nb["def"].IsObject ? nb["def"].Str("name", string.Empty) : string.Empty;
                    if (nb.IsObject && nb["def"].IsObject)
                        nb["def"]["name"] = JsonNode.FromString(label);

                    if (!string.IsNullOrEmpty(oldName))
                    {
                        foreach (var kv in entriesObj.AsObject())
                        {
                            if (!kv.Value.IsObject || !kv.Value["def"].IsObject) continue;
                            string kind = kv.Value.Str("kind", string.Empty);
                            if ((kind == "site" || kind == "locality" || kind == "structure") &&
                                string.Equals(kv.Value["def"].Str("name", string.Empty), oldName, StringComparison.Ordinal))
                            {
                                kv.Value["def"]["name"] = JsonNode.FromString(label);
                            }
                        }
                    }
                }
            }

            // 2. Region biome pack (`atlas/region.<slug>.json`): remap `region.<old>` & `locality.<old>`
            bool isRegion = (!string.IsNullOrEmpty(originalId) && originalId.StartsWith("region.", StringComparison.Ordinal)) ||
                            cleanRepo.StartsWith("atlas/region.", StringComparison.Ordinal);
            if (isRegion && newId.StartsWith("region.", StringComparison.Ordinal) && cloned.IsObject && cloned["entries"].IsObject)
            {
                string oldRegionKey = string.Empty;
                foreach (var kv in cloned["entries"].AsObject())
                {
                    if (kv.Key.StartsWith("region.", StringComparison.Ordinal))
                    {
                        oldRegionKey = kv.Key;
                        break;
                    }
                }
                if (!string.IsNullOrEmpty(oldRegionKey) && !string.Equals(oldRegionKey, newId, StringComparison.Ordinal))
                {
                    cloned = ReplaceStringPrefixDeep(cloned, oldRegionKey, newId);
                    remappedNotes.Add($"{oldRegionKey} -> {newId}");
                    string oldStem = oldRegionKey.Substring("region.".Length);
                    string oldLocKey = "locality." + oldStem;
                    string newLocKey = "locality." + slug;
                    if (!string.IsNullOrEmpty(oldStem) &&
                        cloned["entries"].IsObject &&
                        cloned["entries"].ContainsKey(oldLocKey) &&
                        !string.Equals(oldLocKey, newLocKey, StringComparison.Ordinal))
                    {
                        cloned = ReplaceStringPrefixDeep(cloned, oldLocKey, newLocKey);
                        remappedNotes.Add($"{oldLocKey} -> {newLocKey}");
                    }
                }
                if (!string.IsNullOrEmpty(label) && cloned["entries"].IsObject)
                {
                    if (cloned["entries"][newId].IsObject && cloned["entries"][newId]["def"].IsObject)
                        cloned["entries"][newId]["def"]["name"] = JsonNode.FromString(label);
                    string locKey = "locality." + slug;
                    if (cloned["entries"][locKey].IsObject && cloned["entries"][locKey]["def"].IsObject)
                        cloned["entries"][locKey]["def"]["name"] = JsonNode.FromString(label);
                }
            }

            // 3. Single-entry rules/seed packs: remap family entry ID to avoid load-time duplicate ID collisions
            bool remappedSingleFamily = false;
            for (int i = 0; i < FamilyEntryPrefixes.Length; i++)
            {
                var fam = FamilyEntryPrefixes[i];
                if (cleanRepo.StartsWith(fam.folder, StringComparison.Ordinal))
                {
                    cloned = RemapSingleMatchingEntry(cloned, fam.entryPrefix, fam.entryPrefix + slug, label, out string note);
                    if (!string.IsNullOrEmpty(note))
                    {
                        remappedNotes.Add(note);
                        remappedSingleFamily = true;
                    }
                    break;
                }
            }

            // 3b. Single-entry quest or industry recipe pack
            if (!remappedSingleFamily && cleanRepo.StartsWith("quests/", StringComparison.Ordinal) && cloned.IsObject && cloned["entries"].IsObject)
            {
                var qKeys = new List<string>();
                foreach (var kv in cloned["entries"].AsObject())
                {
                    if (kv.Key.StartsWith("quest.", StringComparison.Ordinal) || kv.Key.StartsWith("tacsim.quest.", StringComparison.Ordinal))
                        qKeys.Add(kv.Key);
                }
                if (qKeys.Count == 1)
                {
                    string prefix = qKeys[0].StartsWith("tacsim.quest.", StringComparison.Ordinal) ? "tacsim.quest." : "quest.";
                    cloned = RemapSingleMatchingEntry(cloned, prefix, prefix + slug, label, out string note);
                    if (!string.IsNullOrEmpty(note))
                    {
                        remappedNotes.Add(note);
                        remappedSingleFamily = true;
                    }
                }
            }
            else if (!remappedSingleFamily && cleanRepo.StartsWith("industry/", StringComparison.Ordinal) && cloned.IsObject && cloned["entries"].IsObject)
            {
                var entriesDict = cloned["entries"].AsObject();
                if (entriesDict.Count == 1)
                {
                    foreach (var kv in entriesDict)
                    {
                        if (kv.Value.IsObject && kv.Value.Str("kind", string.Empty) == "recipe" &&
                            !string.Equals(kv.Key, slug, StringComparison.Ordinal))
                        {
                            string oldKey = kv.Key;
                            var nextEntry = ReplaceStringPrefixDeep(
                                kv.Value,
                                "tacsim.hull_kit." + oldKey,
                                "tacsim.hull_kit." + slug);
                            var nextEntries = JsonNode.NewObject();
                            nextEntries[slug] = nextEntry;
                            cloned["entries"] = nextEntries;
                            remappedNotes.Add($"{oldKey} -> {slug}");
                            remappedSingleFamily = true;
                        }
                        break;
                    }
                }
            }

            // 3c. Cast/crew/passenger pack: when all NPC IDs share `npc.<oldStem>_`, remap prefix to `npc.<slug>_`
            if ((cleanRepo.StartsWith("cast/", StringComparison.Ordinal) ||
                 cleanRepo.StartsWith("crew/", StringComparison.Ordinal) ||
                 cleanRepo.StartsWith("passengers/", StringComparison.Ordinal)) &&
                cloned.IsObject && cloned["entries"].IsObject)
            {
                int slash = cleanRepo.LastIndexOf('/');
                string fileName = slash >= 0 ? cleanRepo.Substring(slash + 1) : cleanRepo;
                string stem = fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                    ? fileName.Substring(0, fileName.Length - 5)
                    : fileName;
                string oldNpcPrefix = !string.IsNullOrEmpty(stem) ? "npc." + stem + "_" : string.Empty;
                string newNpcPrefix = "npc." + slug + "_";

                var npcKeys = new List<string>();
                foreach (var kv in cloned["entries"].AsObject())
                {
                    if (kv.Key.StartsWith("npc.", StringComparison.Ordinal)) npcKeys.Add(kv.Key);
                }
                if (!string.IsNullOrEmpty(oldNpcPrefix) &&
                    !string.Equals(oldNpcPrefix, newNpcPrefix, StringComparison.Ordinal) &&
                    npcKeys.Count > 0)
                {
                    bool allMatch = true;
                    for (int i = 0; i < npcKeys.Count; i++)
                    {
                        if (!npcKeys[i].StartsWith(oldNpcPrefix, StringComparison.Ordinal))
                        {
                            allMatch = false;
                            break;
                        }
                    }
                    if (allMatch)
                    {
                        cloned = ReplaceStringPrefixDeep(cloned, oldNpcPrefix, newNpcPrefix);
                        remappedNotes.Add($"{oldNpcPrefix}* -> {newNpcPrefix}*");
                    }
                }
            }

            // 4. Look JSON: update label and bind matching unit slug
            if (cleanRepo.StartsWith("crates/mush-pixel/looks/", StringComparison.Ordinal) && cloned.IsObject)
            {
                if (!string.IsNullOrEmpty(label))
                    cloned["label"] = JsonNode.FromString(label);
                var units = JsonNode.NewArray();
                units.Add(JsonNode.FromString("tacsim.unit." + slug));
                cloned["units"] = units;
            }

            // 5. Mind script wrapper, mind envelope/manifest JSON, or flat tool JSON
            if (cleanRepo.EndsWith(".rhai", StringComparison.OrdinalIgnoreCase) && cloned.IsObject)
            {
                cloned["repo_path"] = JsonNode.FromString(newRepoPath);
                cloned["sha256"] = JsonNode.FromString(ZeroDigest);
            }
            else if (cleanRepo.StartsWith("minds/", StringComparison.Ordinal) && cloned.IsObject)
            {
                if (!string.IsNullOrEmpty(label))
                {
                    if (cloned.ContainsKey("name") && cloned["name"].Kind == JsonKind.String)
                        cloned["name"] = JsonNode.FromString(label);
                    else if (cloned.ContainsKey("label") && cloned["label"].Kind == JsonKind.String)
                        cloned["label"] = JsonNode.FromString(label);
                }
                if (cloned.ContainsKey("id") && cloned["id"].Kind == JsonKind.String)
                {
                    string oldMindId = cloned.Str("id", string.Empty);
                    if (!string.IsNullOrWhiteSpace(oldMindId) && !string.Equals(oldMindId, slug, StringComparison.Ordinal))
                    {
                        cloned["id"] = JsonNode.FromString(slug);
                        remappedNotes.Add($"{oldMindId} -> {slug}");
                    }
                }
            }
            else if (cleanRepo.StartsWith("tools/", StringComparison.Ordinal) && cloned.IsObject && !cloned["entries"].IsObject)
            {
                string oldToolId = cloned.Str("id", string.Empty);
                string nextToolId = "tacsim.tool." + slug;
                cloned["id"] = JsonNode.FromString(nextToolId);
                if (!string.IsNullOrEmpty(oldToolId) && !string.Equals(oldToolId, nextToolId, StringComparison.Ordinal))
                    remappedNotes.Add($"{oldToolId} -> {nextToolId}");
                if (!string.IsNullOrEmpty(label))
                    cloned["label"] = JsonNode.FromString(label);
            }

            // 6. Standard signed pack manifest reset (`id`, `version: 1`, `digest`) + single-entry label update
            if (cloned.IsObject && cloned["manifest"].IsObject)
            {
                cloned["manifest"]["id"] = JsonNode.FromString(newId);
                cloned["manifest"]["version"] = JsonNode.FromLong(1);
                cloned["manifest"]["digest"] = JsonNode.FromString(ZeroDigest);

                if (!string.IsNullOrEmpty(label) && cloned["entries"].IsObject)
                {
                    var dict = cloned["entries"].AsObject();
                    if (dict.Count == 1)
                    {
                        foreach (var kv in dict)
                        {
                            if (kv.Value.IsObject && kv.Value["def"].IsObject)
                            {
                                var def = kv.Value["def"];
                                if (def.ContainsKey("label") && def["label"].Kind == JsonKind.String)
                                    def["label"] = JsonNode.FromString(label);
                                else if (def.ContainsKey("name") && def["name"].Kind == JsonKind.String)
                                    def["name"] = JsonNode.FromString(label);
                            }
                            break;
                        }
                    }
                }
            }

            string remapSuffix = remappedNotes.Count > 0 ? $" [remapped: {string.Join(", ", remappedNotes)}]" : string.Empty;

            return new WizardResult
            {
                Primary = new WizardGeneratedFile
                {
                    Id = newId,
                    RepoPath = newRepoPath,
                    Tab = tab,
                    Doc = cloned,
                    RegistrationSnippet = TacSimContentStudioModel.NewPackRegistrationSnippet(newId, newRepoPath),
                },
                Summary = $"Cloned {cleanRepo} -> {newRepoPath} ({newId}){remapSuffix} and staged into Workspace.",
            };
        }

        private static JsonNode RemapSingleMatchingEntry(
            JsonNode cloned,
            string prefix,
            string nextKey,
            string label,
            out string remappedNote)
        {
            remappedNote = string.Empty;
            if (cloned == null || !cloned.IsObject || !cloned["entries"].IsObject) return cloned;
            var matches = new List<string>();
            foreach (var kv in cloned["entries"].AsObject())
            {
                if (kv.Key.StartsWith(prefix, StringComparison.Ordinal))
                    matches.Add(kv.Key);
            }
            if (matches.Count != 1) return cloned;
            string oldKey = matches[0];
            JsonNode nextDoc = cloned;
            if (!string.Equals(oldKey, nextKey, StringComparison.Ordinal))
            {
                nextDoc = ReplaceStringPrefixDeep(cloned, oldKey, nextKey);
                remappedNote = $"{oldKey} -> {nextKey}";
            }
            if (!string.IsNullOrEmpty(label) && nextDoc["entries"][nextKey].IsObject && nextDoc["entries"][nextKey]["def"].IsObject)
            {
                var def = nextDoc["entries"][nextKey]["def"];
                if (def.ContainsKey("label") || !def.ContainsKey("name"))
                    def["label"] = JsonNode.FromString(label);
                else
                    def["name"] = JsonNode.FromString(label);
            }
            return nextDoc;
        }

        private static JsonNode ReplaceStringPrefixDeep(JsonNode node, string oldPrefix, string newPrefix)
        {
            if (node == null || string.IsNullOrEmpty(oldPrefix) || string.Equals(oldPrefix, newPrefix, StringComparison.Ordinal))
                return node;

            if (node.Kind == JsonKind.String)
            {
                string s = node.AsString(string.Empty);
                return s.Contains(oldPrefix) ? JsonNode.FromString(s.Replace(oldPrefix, newPrefix)) : node;
            }
            if (node.IsArray)
            {
                var outArr = JsonNode.NewArray();
                var arr = node.AsArray();
                for (int i = 0; i < arr.Count; i++)
                    outArr.Add(ReplaceStringPrefixDeep(arr[i], oldPrefix, newPrefix));
                return outArr;
            }
            if (node.IsObject)
            {
                var outObj = JsonNode.NewObject();
                foreach (var kv in node.AsObject())
                {
                    string nk = kv.Key.Contains(oldPrefix) ? kv.Key.Replace(oldPrefix, newPrefix) : kv.Key;
                    outObj[nk] = ReplaceStringPrefixDeep(kv.Value, oldPrefix, newPrefix);
                }
                return outObj;
            }
            return node;
        }

        private static ContentStudioTab InferTabForPath(string repoPath)
        {
            if (repoPath.StartsWith("atlas/neighborhood.", StringComparison.Ordinal)) return ContentStudioTab.Stations;
            if (repoPath.StartsWith("atlas/region.", StringComparison.Ordinal)) return ContentStudioTab.Corridor;
            if (repoPath.StartsWith("units/", StringComparison.Ordinal)) return ContentStudioTab.Units;
            if (repoPath.StartsWith("crates/mush-pixel/looks/", StringComparison.Ordinal)) return ContentStudioTab.Looks;
            if (repoPath.StartsWith("cast/", StringComparison.Ordinal) ||
                repoPath.StartsWith("crew/", StringComparison.Ordinal) ||
                repoPath.StartsWith("passengers/", StringComparison.Ordinal)) return ContentStudioTab.Npcs;
            if (repoPath.StartsWith("quests/", StringComparison.Ordinal)) return ContentStudioTab.Quests;
            if (repoPath.StartsWith("lane/", StringComparison.Ordinal) ||
                repoPath.StartsWith("relays/", StringComparison.Ordinal) ||
                repoPath.StartsWith("sky/", StringComparison.Ordinal)) return ContentStudioTab.Corridor;
            return ContentStudioTab.Components;
        }

        private static string DeriveNewRepoPath(string originalRepoPath, string slug)
        {
            if (originalRepoPath.StartsWith("atlas/neighborhood.", StringComparison.Ordinal))
                return $"atlas/neighborhood.{slug}.json";
            if (originalRepoPath.StartsWith("atlas/region.", StringComparison.Ordinal))
                return $"atlas/region.{slug}.json";
            if (originalRepoPath.StartsWith("crates/mush-pixel/looks/", StringComparison.Ordinal))
                return $"crates/mush-pixel/looks/{slug}.json";
            if (originalRepoPath.EndsWith(".rhai", StringComparison.OrdinalIgnoreCase))
            {
                int slash = originalRepoPath.LastIndexOf('/');
                string dir = slash >= 0 ? originalRepoPath.Substring(0, slash + 1) : "minds/";
                return dir + slug + ".rhai";
            }
            if (originalRepoPath.EndsWith(".envelope.json", StringComparison.OrdinalIgnoreCase))
            {
                int slash = originalRepoPath.LastIndexOf('/');
                string dir = slash >= 0 ? originalRepoPath.Substring(0, slash + 1) : "minds/";
                return dir + slug + ".envelope.json";
            }
            if (originalRepoPath.EndsWith(".manifest.json", StringComparison.OrdinalIgnoreCase))
            {
                int slash = originalRepoPath.LastIndexOf('/');
                string dir = slash >= 0 ? originalRepoPath.Substring(0, slash + 1) : "minds/";
                return dir + slug + ".manifest.json";
            }
            int idx = originalRepoPath.LastIndexOf('/');
            if (idx >= 0) return originalRepoPath.Substring(0, idx + 1) + slug + ".json";
            return slug + ".json";
        }

        private static string DeriveNewPackId(string originalId, string originalRepoPath, string slug)
        {
            if (originalRepoPath.StartsWith("crates/mush-pixel/looks/", StringComparison.Ordinal))
                return $"crates/mush-pixel/looks/{slug}.json";
            if (originalRepoPath.EndsWith(".rhai", StringComparison.OrdinalIgnoreCase))
                return $"minds/{slug}.rhai";
            if (originalRepoPath.EndsWith(".envelope.json", StringComparison.OrdinalIgnoreCase))
                return $"minds/{slug}.envelope.json";
            if (originalRepoPath.EndsWith(".manifest.json", StringComparison.OrdinalIgnoreCase))
                return $"minds/{slug}.manifest.json";
            if (originalRepoPath.StartsWith("minds/", StringComparison.Ordinal))
                return $"minds/{slug}.json";
            if (originalRepoPath.StartsWith("tools/", StringComparison.Ordinal))
                return "tacsim.tool." + slug;
            if (originalId.StartsWith("neighborhood.", StringComparison.Ordinal) ||
                originalRepoPath.StartsWith("atlas/neighborhood.", StringComparison.Ordinal))
                return "neighborhood." + slug;
            if (originalId.StartsWith("region.", StringComparison.Ordinal) ||
                originalRepoPath.StartsWith("atlas/region.", StringComparison.Ordinal))
                return "region." + slug;
            if (originalId.StartsWith("tacsim.cast.", StringComparison.Ordinal)) return "tacsim.cast." + slug;
            if (originalId.StartsWith("tacsim.crew.", StringComparison.Ordinal)) return "tacsim.crew." + slug;
            if (originalId.StartsWith("tacsim.passengers.", StringComparison.Ordinal)) return "tacsim.passengers." + slug;
            if (originalId.StartsWith("tacsim.quests.", StringComparison.Ordinal)) return "tacsim.quests." + slug;
            return "tacsim.pack." + slug;
        }
    }
}
