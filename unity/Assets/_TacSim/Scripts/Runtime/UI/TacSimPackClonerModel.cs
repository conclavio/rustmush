using System;
using System.Collections.Generic;
using System.Text;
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

        private static readonly string[] ScrubDefFields =
            { "area", "body", "location", "region", "station", "venue" };

        private static readonly string[] CollisionRemapPrefixes =
        {
            "tacsim.ammunition.",
            "tacsim.space_mount.",
            "tacsim.weapon.",
            "tacsim.sensor.",
            "tacsim.plant.",
            "tacsim.arena.",
            "tacsim.quest.",
            "tacsim.unit.",
            "tacsim.tool.",
            "structure.",
            "locality.",
            "region.",
            "route.",
            "relay.",
            "quest.",
            "room.",
            "site.",
            "lore.",
            "port.",
            "item.",
            "npc.",
        };

        private static string GradeForCloneScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 75) return "B";
            if (score >= 60) return "C";
            if (score >= 40) return "D";
            return "F";
        }

        private static string ExtractOldSlug(string originalId, string originalRepoPath)
        {
            string cleanRepo = NormalizeContentRepoPath(originalRepoPath);
            int slash = cleanRepo.LastIndexOf('/');
            string stem = slash >= 0 ? cleanRepo.Substring(slash + 1) : cleanRepo;
            string low = stem.ToLowerInvariant();
            if (low.EndsWith(".envelope.json", StringComparison.Ordinal)) stem = stem.Substring(0, stem.Length - ".envelope.json".Length);
            else if (low.EndsWith(".manifest.json", StringComparison.Ordinal)) stem = stem.Substring(0, stem.Length - ".manifest.json".Length);
            else if (low.EndsWith(".draft.json", StringComparison.Ordinal)) stem = stem.Substring(0, stem.Length - ".draft.json".Length);
            else if (low.EndsWith(".json", StringComparison.Ordinal)) stem = stem.Substring(0, stem.Length - ".json".Length);
            else if (low.EndsWith(".rhai", StringComparison.Ordinal)) stem = stem.Substring(0, stem.Length - ".rhai".Length);
            if (stem.StartsWith("neighborhood.", StringComparison.Ordinal)) stem = stem.Substring("neighborhood.".Length);
            else if (stem.StartsWith("region.", StringComparison.Ordinal)) stem = stem.Substring("region.".Length);
            if (!string.IsNullOrWhiteSpace(stem)) return stem.Trim();

            string id = (originalId ?? string.Empty).Trim();
            string[] prefixes =
            {
                "neighborhood.", "region.", "tacsim.passengers.", "tacsim.quests.",
                "tacsim.pack.", "tacsim.cast.", "tacsim.crew.", "tacsim.tool.",
            };
            for (int i = 0; i < prefixes.Length; i++)
            {
                if (id.StartsWith(prefixes[i], StringComparison.Ordinal))
                {
                    id = id.Substring(prefixes[i].Length);
                    break;
                }
            }
            return id;
        }

        private static string RemapCollidingEntryKey(string key, string newSlug)
        {
            for (int i = 0; i < CollisionRemapPrefixes.Length; i++)
            {
                string pfx = CollisionRemapPrefixes[i];
                if (key.StartsWith(pfx, StringComparison.Ordinal))
                {
                    string rest = key.Substring(pfx.Length);
                    if (rest.StartsWith(newSlug + "_", StringComparison.Ordinal)) return key;
                    return pfx + newSlug + "_" + rest;
                }
            }
            return key.StartsWith(newSlug + "_", StringComparison.Ordinal) ? key : newSlug + "_" + key;
        }

        private static List<JsonNode> DocsOf(IReadOnlyList<StagedContentFile> stagedFiles)
        {
            var docs = new List<JsonNode>();
            for (int i = 0; stagedFiles != null && i < stagedFiles.Count; i++)
                if (stagedFiles[i] != null) docs.Add(stagedFiles[i].CurrentDoc);
            return docs;
        }

        public static StudioCloneVerificationReport VerifyClonedPack(
            JsonNode sourceDoc,
            string originalId,
            string originalRepoPath,
            WizardResult cloneResult,
            ContentStudioCatalog catalog = null,
            IReadOnlyList<StagedContentFile> stagedFiles = null)
        {
            string targetId = cloneResult != null && cloneResult.Primary != null ? cloneResult.Primary.Id : string.Empty;
            string targetRepoPath = NormalizeContentRepoPath(cloneResult != null && cloneResult.Primary != null ? cloneResult.Primary.RepoPath : string.Empty);
            string oldSlug = ExtractOldSlug(originalId, originalRepoPath);
            string newSlug = ExtractOldSlug(targetId, targetRepoPath);

            var existingIds = new HashSet<string>(StringComparer.Ordinal);
            var existingPaths = new HashSet<string>(StringComparer.Ordinal);
            if (catalog != null && catalog.Packs != null)
            {
                for (int i = 0; i < catalog.Packs.Count; i++)
                {
                    if (!string.IsNullOrEmpty(catalog.Packs[i].Id)) existingIds.Add(catalog.Packs[i].Id);
                    if (!string.IsNullOrEmpty(catalog.Packs[i].RepoPath))
                        existingPaths.Add(NormalizeContentRepoPath(catalog.Packs[i].RepoPath).ToLowerInvariant());
                }
            }
            if (stagedFiles != null)
            {
                for (int i = 0; i < stagedFiles.Count; i++)
                {
                    if (!string.IsNullOrEmpty(stagedFiles[i].Id)) existingIds.Add(stagedFiles[i].Id);
                    if (!string.IsNullOrEmpty(stagedFiles[i].RepoPath))
                        existingPaths.Add(NormalizeContentRepoPath(stagedFiles[i].RepoPath).ToLowerInvariant());
                }
            }
            bool packIdCollision = existingIds.Contains(targetId) || existingPaths.Contains(targetRepoPath.ToLowerInvariant());

            var sourceEntries = sourceDoc != null && sourceDoc.IsObject && sourceDoc["entries"].IsObject
                ? sourceDoc["entries"].AsObject()
                : null;
            var clonedDoc = cloneResult != null && cloneResult.Primary != null ? cloneResult.Primary.Doc : null;
            var clonedEntries = clonedDoc != null && clonedDoc.IsObject && clonedDoc["entries"].IsObject
                ? clonedDoc["entries"].AsObject()
                : null;

            var rep = new StudioCloneVerificationReport
            {
                SourceId = originalId ?? string.Empty,
                TargetId = targetId,
                TargetRepoPath = targetRepoPath,
                OldSlug = oldSlug,
                NewSlug = newSlug,
                PackIdCollision = packIdCollision,
            };

            if (sourceEntries != null && clonedEntries != null && !string.Equals(targetId, originalId, StringComparison.Ordinal))
            {
                var keys = new List<string>(clonedEntries.Keys);
                keys.Sort(StringComparer.Ordinal);
                for (int i = 0; i < keys.Count; i++)
                {
                    string k = keys[i];
                    if (k == "neighborhood") continue;
                    if (sourceEntries.ContainsKey(k)) rep.CollidingEntryIds.Add(k);
                }
            }

            if (oldSlug.Length >= 3 && !string.Equals(oldSlug, newSlug, StringComparison.Ordinal))
            {
                if (clonedDoc != null && clonedDoc.IsObject && clonedDoc["manifest"].IsObject && clonedDoc["manifest"]["requires"].IsArray)
                {
                    var reqs = new List<string>();
                    var arr = clonedDoc["manifest"]["requires"].AsArray();
                    for (int i = 0; i < arr.Count; i++)
                    {
                        if (arr[i].Kind == JsonKind.String) reqs.Add(arr[i].AsString(string.Empty));
                    }
                    reqs.Sort(StringComparer.Ordinal);
                    for (int i = 0; i < reqs.Count; i++)
                        if (reqs[i].Contains(oldSlug)) rep.LeakedSlugPaths.Add("requires:" + reqs[i]);
                }
                if (clonedEntries != null)
                {
                    var keys = new List<string>(clonedEntries.Keys);
                    keys.Sort(StringComparer.Ordinal);
                    for (int i = 0; i < keys.Count; i++)
                    {
                        string k = keys[i];
                        if (k != "neighborhood" && k.Contains(oldSlug))
                            rep.LeakedSlugPaths.Add("entry:" + k);
                        var raw = clonedEntries[k];
                        if (raw == null || !raw.IsObject || !raw["def"].IsObject) continue;
                        var def = raw["def"];
                        for (int fi = 0; fi < ScrubDefFields.Length; fi++)
                        {
                            string fld = ScrubDefFields[fi];
                            if (def.ContainsKey(fld) && def[fld].Kind == JsonKind.String && def[fld].AsString(string.Empty).Contains(oldSlug))
                                rep.LeakedSlugPaths.Add($"def:{k}.{fld}");
                        }
                    }
                }
            }

            var rollup = TacSimWorkspaceQualityRollupModel.AnalyzeRollup(
                new List<StagedContentFile>
                {
                    new StagedContentFile
                    {
                        Id = targetId,
                        RepoPath = targetRepoPath,
                        CurrentDoc = clonedDoc,
                    },
                },
                catalog,
                DocsOf(stagedFiles));
            var row = rollup.Rows.Count > 0 ? rollup.Rows[0] : null;
            rep.Rollup = rollup;
            rep.Domain = row != null ? row.Domain : "unsupported";
            rep.QualityScore = rollup.OverallScore;
            rep.QualityGrade = rollup.OverallGrade;
            rep.QualityErrorCount = rollup.TotalErrors;
            rep.QualityWarningCount = rollup.TotalWarnings;
            rep.QualityAutoFixableCount = rollup.TotalAutoFixable;

            if (packIdCollision)
            {
                rep.Findings.Add(new StudioCloneVerificationFinding
                {
                    Severity = "error",
                    Code = "CLONE_PACK_ID_COLLISION",
                    Target = targetId,
                    AutoFixable = false,
                    Message = $"Target pack '{targetId}' ({targetRepoPath}) already exists in catalog or workspace.",
                });
            }
            for (int i = 0; i < rep.CollidingEntryIds.Count; i++)
            {
                string cid = rep.CollidingEntryIds[i];
                rep.Findings.Add(new StudioCloneVerificationFinding
                {
                    Severity = "error",
                    Code = "CLONE_ENTRY_ID_COLLISION",
                    Target = cid,
                    AutoFixable = true,
                    Message = $"Cloned entry '{cid}' collides with source pack '{originalId}'.",
                });
            }
            for (int i = 0; i < rep.LeakedSlugPaths.Count; i++)
            {
                string lp = rep.LeakedSlugPaths[i];
                rep.Findings.Add(new StudioCloneVerificationFinding
                {
                    Severity = "warning",
                    Code = "CLONE_OLD_SLUG_LEAK",
                    Target = lp,
                    AutoFixable = true,
                    Message = $"Cloned pack still references source slug '{oldSlug}' at {lp}.",
                });
            }
            if (rep.QualityErrorCount > 0)
            {
                rep.Findings.Add(new StudioCloneVerificationFinding
                {
                    Severity = "error",
                    Code = "CLONE_QUALITY_ERROR",
                    Target = targetId,
                    AutoFixable = rep.QualityAutoFixableCount > 0,
                    Message = (row != null && !string.IsNullOrEmpty(row.NextAction))
                        ? row.NextAction
                        : $"Cloned {rep.Domain} pack has {rep.QualityErrorCount} quality error(s).",
                });
            }
            else if (rep.QualityWarningCount > 0)
            {
                rep.Findings.Add(new StudioCloneVerificationFinding
                {
                    Severity = "warning",
                    Code = "CLONE_QUALITY_WARNING",
                    Target = targetId,
                    AutoFixable = rep.QualityAutoFixableCount > 0,
                    Message = (row != null && !string.IsNullOrEmpty(row.NextAction))
                        ? row.NextAction
                        : $"Cloned {rep.Domain} pack has {rep.QualityWarningCount} quality warning(s).",
                });
            }

            rep.Findings.Sort((a, b) =>
            {
                int sev = (a.Severity == "error" ? 0 : 1).CompareTo(b.Severity == "error" ? 0 : 1);
                if (sev != 0) return sev;
                int c = string.CompareOrdinal(a.Code, b.Code);
                if (c != 0) return c;
                return string.CompareOrdinal(a.Target, b.Target);
            });

            int errs = 0, warns = 0, autoFix = 0;
            for (int i = 0; i < rep.Findings.Count; i++)
            {
                if (rep.Findings[i].Severity == "error") errs++; else warns++;
                if (rep.Findings[i].AutoFixable) autoFix++;
            }
            rep.ErrorCount = errs;
            rep.WarningCount = warns;
            rep.AutoFixableCount = autoFix;

            int rawIntegrity = rep.QualityScore
                - (packIdCollision ? 40 : 0)
                - Math.Min(30, rep.CollidingEntryIds.Count * 10)
                - Math.Min(20, rep.LeakedSlugPaths.Count * 5);
            int clamped = Math.Max(0, Math.Min(100, rawIntegrity));
            rep.IntegrityScore = errs > 0 ? Math.Min(clamped, 74) : clamped;
            rep.Grade = GradeForCloneScore(rep.IntegrityScore);
            rep.ReadyToStage = errs == 0;
            rep.Summary = $"Clone Grade {rep.Grade} {rep.IntegrityScore}% ({rep.Domain} · {errs} err · {warns} warn · {rep.LeakedSlugPaths.Count} slug leak(s) · {rep.CollidingEntryIds.Count} collision(s))";
            return rep;
        }

        public static StudioVerifiedCloneResult CloneAndHealDocumentWithNewSlug(
            JsonNode sourceDoc,
            string originalId,
            string originalRepoPath,
            string rawNewSlug,
            string rawNewLabel = "",
            ContentStudioCatalog catalog = null,
            IReadOnlyList<StagedContentFile> stagedFiles = null)
        {
            var baseClone = CloneDocumentWithNewSlug(sourceDoc, originalId, originalRepoPath, rawNewSlug, rawNewLabel);
            var beforeVer = VerifyClonedPack(sourceDoc, originalId, originalRepoPath, baseClone, catalog, stagedFiles);

            string oldSlug = beforeVer.OldSlug;
            string newSlug = beforeVer.NewSlug;
            var workingDoc = baseClone.Primary.Doc != null ? baseClone.Primary.Doc.Clone() : JsonNode.NewObject();
            int scrubbedSlugLeaks = 0;
            int remappedCollisions = 0;

            if (oldSlug.Length >= 3 && !string.Equals(oldSlug, newSlug, StringComparison.Ordinal) &&
                workingDoc.IsObject && workingDoc["entries"].IsObject)
            {
                var leakKeys = new List<string>();
                foreach (var kv in workingDoc["entries"].AsObject())
                    if (kv.Key != "neighborhood" && kv.Key.Contains(oldSlug)) leakKeys.Add(kv.Key);
                leakKeys.Sort(StringComparer.Ordinal);
                for (int i = 0; i < leakKeys.Count; i++)
                {
                    string oldKey = leakKeys[i];
                    if (!workingDoc["entries"].ContainsKey(oldKey)) continue;
                    string nextKey = oldKey.Replace(oldSlug, newSlug);
                    if (!string.Equals(nextKey, oldKey, StringComparison.Ordinal) && !workingDoc["entries"].ContainsKey(nextKey))
                    {
                        workingDoc = ReplaceStringPrefixDeep(workingDoc, oldKey, nextKey);
                        scrubbedSlugLeaks++;
                    }
                }
                if (workingDoc.IsObject && workingDoc["entries"].IsObject)
                {
                    var keys = new List<string>(workingDoc["entries"].AsObject().Keys);
                    keys.Sort(StringComparer.Ordinal);
                    for (int i = 0; i < keys.Count; i++)
                    {
                        var raw = workingDoc["entries"][keys[i]];
                        if (raw == null || !raw.IsObject || !raw["def"].IsObject) continue;
                        var def = raw["def"];
                        for (int fi = 0; fi < ScrubDefFields.Length; fi++)
                        {
                            string fld = ScrubDefFields[fi];
                            if (def.ContainsKey(fld) && def[fld].Kind == JsonKind.String)
                            {
                                string v = def[fld].AsString(string.Empty);
                                if (v.Contains(oldSlug))
                                {
                                    def[fld] = JsonNode.FromString(v.Replace(oldSlug, newSlug));
                                    scrubbedSlugLeaks++;
                                }
                            }
                        }
                    }
                }
            }

            var sourceEntries = sourceDoc != null && sourceDoc.IsObject && sourceDoc["entries"].IsObject
                ? sourceDoc["entries"].AsObject()
                : null;
            if (sourceEntries != null &&
                !string.Equals(beforeVer.TargetId, originalId, StringComparison.Ordinal) &&
                workingDoc.IsObject && workingDoc["entries"].IsObject)
            {
                var colliding = new List<string>();
                foreach (var kv in workingDoc["entries"].AsObject())
                    if (kv.Key != "neighborhood" && sourceEntries.ContainsKey(kv.Key)) colliding.Add(kv.Key);
                colliding.Sort(StringComparer.Ordinal);
                for (int i = 0; i < colliding.Count; i++)
                {
                    string oldKey = colliding[i];
                    if (!workingDoc["entries"].ContainsKey(oldKey)) continue;
                    string nextKey = RemapCollidingEntryKey(oldKey, newSlug);
                    if (!string.Equals(nextKey, oldKey, StringComparison.Ordinal) && !workingDoc["entries"].ContainsKey(nextKey))
                    {
                        workingDoc = ReplaceStringPrefixDeep(workingDoc, oldKey, nextKey);
                        remappedCollisions++;
                    }
                }
            }

            var healRes = TacSimWorkspaceQualityRollupModel.HealStagedPacks(
                new List<StagedContentFile>
                {
                    new StagedContentFile
                    {
                        Id = baseClone.Primary.Id,
                        RepoPath = baseClone.Primary.RepoPath,
                        CurrentDoc = workingDoc,
                    },
                },
                catalog,
                DocsOf(stagedFiles));
            int domainHealActions = healRes.TotalActions;
            var finalDoc = healRes.HealedFiles.Count > 0 ? healRes.HealedFiles[0].NextDoc : workingDoc;

            int totalFixes = scrubbedSlugLeaks + remappedCollisions + domainHealActions;
            baseClone.Primary.Doc = finalDoc;
            var afterVer = VerifyClonedPack(sourceDoc, originalId, originalRepoPath, baseClone, catalog, stagedFiles);
            string summary = totalFixes > 0
                ? $"Cloned & healed {NormalizeContentRepoPath(originalRepoPath)} -> {baseClone.Primary.RepoPath} ({totalFixes} fix(es): {scrubbedSlugLeaks} slug leak, {remappedCollisions} collision, {domainHealActions} domain heal · Grade {beforeVer.Grade} {beforeVer.IntegrityScore}% -> Grade {afterVer.Grade} {afterVer.IntegrityScore}%)."
                : $"Cloned & verified {NormalizeContentRepoPath(originalRepoPath)} -> {baseClone.Primary.RepoPath} (Grade {afterVer.Grade} {afterVer.IntegrityScore}%, 0 fixes needed).";
            baseClone.Summary = summary;

            return new StudioVerifiedCloneResult
            {
                Result = baseClone,
                BeforeVerification = beforeVer,
                AfterVerification = afterVer,
                ScrubbedSlugLeaks = scrubbedSlugLeaks,
                RemappedCollisions = remappedCollisions,
                DomainHealActions = domainHealActions,
                TotalFixes = totalFixes,
                Summary = summary,
            };
        }

        public static List<StudioVariantCloneSpec> ParseVariantFamilySpecs(string rawCsv)
        {
            var list = new List<StudioVariantCloneSpec>();
            if (string.IsNullOrWhiteSpace(rawCsv)) return list;
            var parts = rawCsv.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                string trimmed = parts[i].Trim();
                if (string.IsNullOrEmpty(trimmed)) continue;
                int colon = trimmed.IndexOf(':');
                if (colon >= 0)
                {
                    string slug = trimmed.Substring(0, colon).Trim();
                    string label = trimmed.Substring(colon + 1).Trim();
                    if (!string.IsNullOrEmpty(slug))
                        list.Add(new StudioVariantCloneSpec { Slug = slug, Label = label });
                }
                else
                {
                    list.Add(new StudioVariantCloneSpec { Slug = trimmed, Label = string.Empty });
                }
            }
            return list;
        }

        public static StudioVariantFamilyBatchResult CloneVariantFamilyBatch(
            JsonNode sourceDoc,
            string originalId,
            string originalRepoPath,
            IReadOnlyList<StudioVariantCloneSpec> specs,
            ContentStudioCatalog catalog = null,
            IReadOnlyList<StagedContentFile> stagedFiles = null)
        {
            var cumulativeStaged = new List<StagedContentFile>();
            if (stagedFiles != null)
            {
                for (int i = 0; i < stagedFiles.Count; i++)
                {
                    var f = stagedFiles[i];
                    if (f != null) cumulativeStaged.Add(f);
                }
            }

            var seenBatchTargetIds = new HashSet<string>(StringComparer.Ordinal);
            var readyFiles = new List<WizardGeneratedFile>();
            var batch = new StudioVariantFamilyBatchResult
            {
                SourceId = originalId ?? string.Empty,
                SourceRepoPath = NormalizeContentRepoPath(originalRepoPath ?? string.Empty),
                LowestIntegrityScore = specs != null && specs.Count > 0 ? 100 : 0,
            };

            int scoreSum = 0;
            if (specs != null)
            {
                for (int i = 0; i < specs.Count; i++)
                {
                    var spec = specs[i];
                    string label = (spec.Label ?? string.Empty).Trim();
                    var preview = PreviewCloneTarget(originalId, originalRepoPath, spec.Slug);
                    bool dupInBatch = seenBatchTargetIds.Contains(preview.NewId);
                    var verified = CloneAndHealDocumentWithNewSlug(
                        sourceDoc,
                        originalId,
                        originalRepoPath,
                        spec.Slug,
                        label,
                        catalog,
                        cumulativeStaged);
                    var after = verified.AfterVerification;
                    if (dupInBatch) batch.DuplicateTargetCount++;

                    bool itemReady = after.ReadyToStage && !dupInBatch;
                    if (itemReady)
                    {
                        batch.ReadyCount++;
                        readyFiles.Add(verified.Result.Primary);
                    }
                    else
                    {
                        batch.BlockedCount++;
                    }

                    seenBatchTargetIds.Add(after.TargetId);
                    cumulativeStaged.Add(new StagedContentFile
                    {
                        Id = after.TargetId,
                        RepoPath = after.TargetRepoPath,
                        CurrentDoc = verified.Result.Primary.Doc,
                    });

                    batch.TotalFixesApplied += verified.TotalFixes;
                    scoreSum += after.IntegrityScore;
                    if (after.IntegrityScore < batch.LowestIntegrityScore)
                        batch.LowestIntegrityScore = after.IntegrityScore;

                    batch.Variants.Add(new StudioVariantFamilyCloneItem
                    {
                        Slug = after.NewSlug,
                        Label = label,
                        TargetId = after.TargetId,
                        TargetRepoPath = after.TargetRepoPath,
                        DuplicateInBatch = dupInBatch,
                        PackIdCollision = after.PackIdCollision,
                        ReadyToStage = itemReady,
                        IntegrityScore = after.IntegrityScore,
                        Grade = after.Grade,
                        TotalFixes = verified.TotalFixes,
                        ErrorCount = after.ErrorCount,
                        WarningCount = after.WarningCount,
                        WizardFile = verified.Result.Primary,
                        Summary = dupInBatch
                            ? $"Duplicate variant target '{after.TargetId}' inside batch."
                            : after.Summary,
                    });
                }
            }

            batch.RequestedCount = batch.Variants.Count;
            batch.AverageIntegrityScore = batch.RequestedCount > 0
                ? (int)Math.Round(scoreSum / (double)batch.RequestedCount, MidpointRounding.AwayFromZero)
                : 0;
            batch.BatchGrade = batch.RequestedCount == 0 ? "F" : GradeForCloneScore(batch.LowestIntegrityScore);
            batch.AllReadyToStage = batch.RequestedCount > 0 && batch.BlockedCount == 0;
            batch.Summary = batch.RequestedCount == 0
                ? "Variant Family Batch: 0 variants requested."
                : $"Variant Family Grade {batch.BatchGrade} ({batch.LowestIntegrityScore}% min / {batch.AverageIntegrityScore}% avg) · {batch.ReadyCount}/{batch.RequestedCount} ready · {batch.DuplicateTargetCount} dup · {batch.TotalFixesApplied} fix(es)";

            if (readyFiles.Count > 0)
            {
                var combined = new WizardResult
                {
                    Primary = readyFiles[0],
                    Summary = batch.Summary,
                };
                for (int i = 1; i < readyFiles.Count; i++)
                    combined.Companions.Add(readyFiles[i]);
                batch.CombinedWizardResult = combined;
            }

            var sb = new StringBuilder();
            sb.Append($"### Variant Family Clone Batch (Grade {batch.BatchGrade} · {batch.ReadyCount}/{batch.RequestedCount} ready)\n");
            sb.Append($"- **Source**: `{batch.SourceId}` (`{batch.SourceRepoPath}`)\n");
            sb.Append($"- **Integrity**: {batch.LowestIntegrityScore}% min / {batch.AverageIntegrityScore}% avg · **Total Fixes**: {batch.TotalFixesApplied} · **Duplicates**: {batch.DuplicateTargetCount}");
            if (batch.Variants.Count > 0)
            {
                sb.Append("\n\n| Slug | Target Pack | Path | Grade | Score | Fixes | Status |\n");
                sb.Append("| :--- | :--- | :--- | :---: | :---: | :---: | :---: |");
                for (int i = 0; i < batch.Variants.Count; i++)
                {
                    var v = batch.Variants[i];
                    string st = v.ReadyToStage ? "ready" : (v.DuplicateInBatch ? "duplicate" : "blocked");
                    sb.Append($"\n| `{v.Slug}` | `{v.TargetId}` | `{v.TargetRepoPath}` | {v.Grade} | {v.IntegrityScore}% | {v.TotalFixes} | {st} |");
                }
            }
            batch.MarkdownSummary = sb.ToString();
            return batch;
        }
    }

    public sealed class StudioCloneVerificationFinding
    {
        public string Severity = "error";
        public string Code = string.Empty;
        public string Target = string.Empty;
        public bool AutoFixable;
        public string Message = string.Empty;
    }

    public sealed class StudioCloneVerificationReport
    {
        public string SourceId = string.Empty;
        public string TargetId = string.Empty;
        public string TargetRepoPath = string.Empty;
        public string OldSlug = string.Empty;
        public string NewSlug = string.Empty;
        public string Domain = "unsupported";
        public bool PackIdCollision;
        public readonly List<string> CollidingEntryIds = new List<string>();
        public readonly List<string> LeakedSlugPaths = new List<string>();
        public int QualityScore = 100;
        public string QualityGrade = "A";
        public int QualityErrorCount;
        public int QualityWarningCount;
        public int QualityAutoFixableCount;
        public int ErrorCount;
        public int WarningCount;
        public int AutoFixableCount;
        public int IntegrityScore = 100;
        public string Grade = "A";
        public bool ReadyToStage = true;
        public readonly List<StudioCloneVerificationFinding> Findings = new List<StudioCloneVerificationFinding>();
        public StudioWorkspaceQualityRollupReport Rollup = new StudioWorkspaceQualityRollupReport();
        public string Summary = string.Empty;
    }

    public sealed class StudioVerifiedCloneResult
    {
        public WizardResult Result;
        public StudioCloneVerificationReport BeforeVerification;
        public StudioCloneVerificationReport AfterVerification;
        public int ScrubbedSlugLeaks;
        public int RemappedCollisions;
        public int DomainHealActions;
        public int TotalFixes;
        public string Summary = string.Empty;
    }

    public sealed class StudioVariantCloneSpec
    {
        public string Slug = string.Empty;
        public string Label = string.Empty;
    }

    public sealed class StudioVariantFamilyCloneItem
    {
        public string Slug = string.Empty;
        public string Label = string.Empty;
        public string TargetId = string.Empty;
        public string TargetRepoPath = string.Empty;
        public bool DuplicateInBatch;
        public bool PackIdCollision;
        public bool ReadyToStage;
        public int IntegrityScore;
        public string Grade = "F";
        public int TotalFixes;
        public int ErrorCount;
        public int WarningCount;
        public WizardGeneratedFile WizardFile;
        public string Summary = string.Empty;
    }

    public sealed class StudioVariantFamilyBatchResult
    {
        public string SourceId = string.Empty;
        public string SourceRepoPath = string.Empty;
        public int RequestedCount;
        public int ReadyCount;
        public int BlockedCount;
        public int DuplicateTargetCount;
        public int TotalFixesApplied;
        public int LowestIntegrityScore;
        public int AverageIntegrityScore;
        public string BatchGrade = "F";
        public bool AllReadyToStage;
        public readonly List<StudioVariantFamilyCloneItem> Variants = new List<StudioVariantFamilyCloneItem>();
        public WizardResult CombinedWizardResult;
        public string Summary = string.Empty;
        public string MarkdownSummary = string.Empty;
    }
}
