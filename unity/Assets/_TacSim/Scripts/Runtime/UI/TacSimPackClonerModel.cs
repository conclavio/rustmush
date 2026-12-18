using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    /// <summary>
    /// Pure C# parity One-Click Pack &amp; Document Cloner (mirrors `web/src/lib/content/pack-cloner.ts`).
    /// Deep-clones any station, unit/ship, look, component, or mind script under a new slug,
    /// remapping `manifest.id`, resetting `version: 1` &amp; `digest`, and rewriting internal references.
    /// </summary>
    public static class TacSimPackClonerModel
    {
        private static readonly string ZeroDigest = new string('0', 64);

        public static WizardResult CloneDocumentWithNewSlug(
            JsonNode sourceDoc,
            string originalId,
            string originalRepoPath,
            string rawNewSlug,
            string rawNewLabel = "")
        {
            string slug = TacSimContentWizardModel.SanitizeSlug(rawNewSlug, "cloned_pack");
            string cleanRepo = (originalRepoPath ?? string.Empty).Trim();
            string newRepoPath = DeriveNewRepoPath(cleanRepo, slug);
            string newId = DeriveNewPackId(originalId ?? string.Empty, cleanRepo, slug);
            var tab = InferTabForPath(newRepoPath);
            string label = (rawNewLabel ?? string.Empty).Trim();

            var cloned = sourceDoc != null ? sourceDoc.Clone() : JsonNode.NewObject();

            if (!string.IsNullOrEmpty(originalId) &&
                originalId.StartsWith("neighborhood.", StringComparison.Ordinal) &&
                newId.StartsWith("neighborhood.", StringComparison.Ordinal))
            {
                cloned = ReplaceStringPrefixDeep(cloned, originalId, newId);
            }

            if (cleanRepo.StartsWith("units/", StringComparison.Ordinal) && cloned.IsObject && cloned["entries"].IsObject)
            {
                string oldUnitKey = string.Empty;
                foreach (var kv in cloned["entries"].AsObject())
                {
                    if (kv.Key.StartsWith("tacsim.unit.", StringComparison.Ordinal))
                    {
                        oldUnitKey = kv.Key;
                        break;
                    }
                }
                string nextUnitKey = "tacsim.unit." + slug;
                if (!string.IsNullOrEmpty(oldUnitKey) && !string.Equals(oldUnitKey, nextUnitKey, StringComparison.Ordinal))
                    cloned = ReplaceStringPrefixDeep(cloned, oldUnitKey, nextUnitKey);

                if (!string.IsNullOrEmpty(label) && cloned["entries"][nextUnitKey].IsObject && cloned["entries"][nextUnitKey]["def"].IsObject)
                    cloned["entries"][nextUnitKey]["def"]["label"] = JsonNode.FromString(label);
            }

            if (cleanRepo.StartsWith("crates/mush-pixel/looks/", StringComparison.Ordinal) && cloned.IsObject)
            {
                if (!string.IsNullOrEmpty(label))
                    cloned["label"] = JsonNode.FromString(label);
                var units = JsonNode.NewArray();
                units.Add(JsonNode.FromString("tacsim.unit." + slug));
                cloned["units"] = units;
            }

            if (cleanRepo.EndsWith(".rhai", StringComparison.Ordinal) && cloned.IsObject)
            {
                cloned["repo_path"] = JsonNode.FromString(newRepoPath);
                cloned["sha256"] = JsonNode.FromString(ZeroDigest);
            }

            if (cloned.IsObject && cloned["manifest"].IsObject)
            {
                cloned["manifest"]["id"] = JsonNode.FromString(newId);
                cloned["manifest"]["version"] = JsonNode.FromLong(1);
                cloned["manifest"]["digest"] = JsonNode.FromString(ZeroDigest);
            }

            return new WizardResult
            {
                Primary = new WizardGeneratedFile
                {
                    Id = newId,
                    RepoPath = newRepoPath,
                    Tab = tab,
                    Doc = cloned,
                },
                Summary = $"Cloned {cleanRepo} -> {newRepoPath} ({newId}) and staged into Workspace.",
            };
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
            if (originalRepoPath.StartsWith("crates/mush-pixel/looks/", StringComparison.Ordinal))
                return $"crates/mush-pixel/looks/{slug}.json";
            if (originalRepoPath.EndsWith(".rhai", StringComparison.Ordinal))
            {
                int slash = originalRepoPath.LastIndexOf('/');
                string dir = slash >= 0 ? originalRepoPath.Substring(0, slash + 1) : "minds/";
                return dir + slug + ".rhai";
            }
            int idx = originalRepoPath.LastIndexOf('/');
            if (idx >= 0) return originalRepoPath.Substring(0, idx + 1) + slug + ".json";
            return slug + ".json";
        }

        private static string DeriveNewPackId(string originalId, string originalRepoPath, string slug)
        {
            if (originalRepoPath.StartsWith("crates/mush-pixel/looks/", StringComparison.Ordinal))
                return $"crates/mush-pixel/looks/{slug}.json";
            if (originalRepoPath.EndsWith(".rhai", StringComparison.Ordinal))
                return $"minds/{slug}.rhai";
            if (originalId.StartsWith("neighborhood.", StringComparison.Ordinal)) return "neighborhood." + slug;
            if (originalId.StartsWith("tacsim.cast.", StringComparison.Ordinal)) return "tacsim.cast." + slug;
            if (originalId.StartsWith("tacsim.crew.", StringComparison.Ordinal)) return "tacsim.crew." + slug;
            if (originalId.StartsWith("tacsim.passengers.", StringComparison.Ordinal)) return "tacsim.passengers." + slug;
            if (originalId.StartsWith("tacsim.quests.", StringComparison.Ordinal)) return "tacsim.quests." + slug;
            return "tacsim.pack." + slug;
        }
    }
}
