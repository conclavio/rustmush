using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public enum StudioBatchMacroKind
    {
        ScaleGoodsPrices = 0,
        ScaleUnitArmor = 1,
        ScaleWeaponCycleHeat = 2,
        ScaleVendorSpreads = 3,
        ScaleRecipeWorkUnits = 4,
    }

    public sealed class StudioBatchMacroSpec
    {
        public StudioBatchMacroKind Kind = StudioBatchMacroKind.ScaleGoodsPrices;
        public double DeltaPct = 10.0;
        public string FilterText = string.Empty;
    }

    public sealed class StudioBatchAffectedFile
    {
        public string Id = string.Empty;
        public string RepoPath = string.Empty;
        public int ChangesCount;
        public readonly List<string> SampleChanges = new List<string>();
        public JsonNode NextDoc;
    }

    public sealed class StudioBatchMacroPreview
    {
        public StudioBatchMacroKind Kind;
        public double DeltaPct;
        public string FilterText = string.Empty;
        public string Summary = string.Empty;
        public int TotalFieldsChanged;
        public readonly List<StudioBatchAffectedFile> AffectedFiles = new List<StudioBatchAffectedFile>();
    }

    /// <summary>
    /// Pure C# parity Multi-File Batch Rebalance Macro Runner &amp; Dry-Run Previewer
    /// (mirrors `web/src/lib/content/batch-rebalance.ts`).
    /// </summary>
    public static class TacSimBatchRebalanceModel
    {
        public static StudioBatchMacroPreview PreviewBatchMacro(
            IReadOnlyList<StagedContentFile> stagedFiles,
            StudioBatchMacroSpec spec)
        {
            var preview = new StudioBatchMacroPreview
            {
                Kind = spec != null ? spec.Kind : StudioBatchMacroKind.ScaleGoodsPrices,
                DeltaPct = spec != null ? spec.DeltaPct : 0.0,
                FilterText = spec?.FilterText ?? string.Empty,
            };
            if (stagedFiles == null || spec == null || Math.Abs(spec.DeltaPct) < 1e-9)
            {
                preview.Summary = "No batch changes.";
                return preview;
            }

            string filterLower = (spec.FilterText ?? string.Empty).Trim().ToLowerInvariant();
            for (int i = 0; i < stagedFiles.Count; i++)
            {
                var file = stagedFiles[i];
                if (file == null || string.IsNullOrEmpty(file.CurrentPrettyJson)) continue;
                var doc = JsonNode.Parse(file.CurrentPrettyJson);
                if (doc == null || !doc.IsObject) continue;

                var samples = new List<string>();
                int changed = ApplyToDoc(doc, spec.Kind, spec.DeltaPct, filterLower, samples);
                if (changed > 0)
                {
                    preview.TotalFieldsChanged += changed;
                    preview.AffectedFiles.Add(new StudioBatchAffectedFile
                    {
                        Id = file.Id,
                        RepoPath = file.RepoPath,
                        ChangesCount = changed,
                        NextDoc = doc,
                    });
                    preview.AffectedFiles[preview.AffectedFiles.Count - 1].SampleChanges.AddRange(samples);
                }
            }

            string sign = spec.DeltaPct >= 0 ? "+" : string.Empty;
            preview.Summary = preview.AffectedFiles.Count > 0
                ? $"{spec.Kind} ({sign}{spec.DeltaPct:0.#}%): {preview.TotalFieldsChanged} field(s) across {preview.AffectedFiles.Count} file(s)."
                : $"No staged files matched {spec.Kind}.";
            return preview;
        }

        public static int ApplyBatchToWorkspace(
            ContentWorkspaceChangeSet workspace,
            StudioBatchMacroSpec spec,
            out StudioBatchMacroPreview preview)
        {
            preview = PreviewBatchMacro(workspace?.GetAllFiles(), spec);
            if (workspace == null || preview.AffectedFiles.Count == 0) return 0;

            int applied = 0;
            var existingById = new Dictionary<string, StagedContentFile>(StringComparer.Ordinal);
            var all = workspace.GetAllFiles();
            for (int i = 0; i < all.Count; i++) existingById[all[i].Id] = all[i];

            for (int i = 0; i < preview.AffectedFiles.Count; i++)
            {
                var af = preview.AffectedFiles[i];
                existingById.TryGetValue(af.Id, out var prev);
                JsonNode baseline = prev != null && !string.IsNullOrEmpty(prev.BaselinePrettyJson)
                    ? JsonNode.Parse(prev.BaselinePrettyJson)
                    : null;
                workspace.StageEdit(af.Id, af.RepoPath, baseline, af.NextDoc);
                applied++;
            }
            return applied;
        }

        private static int ApplyToDoc(
            JsonNode root,
            StudioBatchMacroKind kind,
            double deltaPct,
            string filterLower,
            List<string> samples)
        {
            int changed = 0;
            void Record(string msg)
            {
                changed++;
                if (samples.Count < 8) samples.Add(msg);
            }

            if (kind == StudioBatchMacroKind.ScaleGoodsPrices && root["goods"].IsArray)
            {
                var goods = root["goods"].AsArray();
                for (int i = 0; i < goods.Count; i++)
                {
                    var g = goods[i];
                    if (!g.IsObject || !g.ContainsKey("reference_major")) continue;
                    string id = g.Str("id", string.Empty);
                    if (!Matches(filterLower, id, g.Str("label", string.Empty), g.Str("class", string.Empty), g.Str("stowage", string.Empty)))
                        continue;
                    long before = g.Long("reference_major", 0);
                    long after = ScaleLong(before, deltaPct, 1);
                    if (after != before)
                    {
                        g["reference_major"] = JsonNode.FromLong(after);
                        Record($"{id}: {before} -> {after} cr");
                    }
                }
            }
            else if (kind == StudioBatchMacroKind.ScaleUnitArmor && root["entries"].IsObject)
            {
                foreach (var kv in root["entries"].AsObject())
                {
                    if (!kv.Value.IsObject || kv.Value.Str("kind", string.Empty) != "unit" || !kv.Value["def"].IsObject) continue;
                    var def = kv.Value["def"];
                    if (!Matches(filterLower, kv.Key, def.Str("label", string.Empty), def.Str("class", string.Empty))) continue;
                    var sections = def["sections"].AsArray();
                    if (sections == null) continue;
                    for (int s = 0; s < sections.Count; s++)
                    {
                        var sec = sections[s];
                        var facets = sec["facets"].AsArray();
                        if (facets == null) continue;
                        string secId = sec.Str("id", "sec");
                        for (int f = 0; f < facets.Count; f++)
                        {
                            var fac = facets[f];
                            if (!fac.IsObject || !fac.ContainsKey("armor")) continue;
                            long before = fac.Long("armor", 0);
                            long after = ScaleLong(before, deltaPct, 1);
                            if (after != before)
                            {
                                fac["armor"] = JsonNode.FromLong(after);
                                if (fac.ContainsKey("armor_max")) fac["armor_max"] = JsonNode.FromLong(after);
                                Record($"{kv.Key}.{secId}.{fac.Str("id", "facet")}: {before} -> {after}");
                            }
                        }
                    }
                }
            }
            else if (kind == StudioBatchMacroKind.ScaleWeaponCycleHeat && root["entries"].IsObject)
            {
                foreach (var kv in root["entries"].AsObject())
                {
                    if (!kv.Value.IsObject || kv.Value.Str("kind", string.Empty) != "weapon" || !kv.Value["def"].IsObject) continue;
                    var def = kv.Value["def"];
                    if (!Matches(filterLower, kv.Key, def.Str("label", string.Empty))) continue;
                    if (def.ContainsKey("cycle_ms"))
                    {
                        long before = def.Long("cycle_ms", 0);
                        long after = ScaleLong(before, deltaPct, 500);
                        if (after != before)
                        {
                            def["cycle_ms"] = JsonNode.FromLong(after);
                            Record($"{kv.Key}.cycle_ms: {before} -> {after}");
                        }
                    }
                    if (def.ContainsKey("heat_per_shot"))
                    {
                        long before = def.Long("heat_per_shot", 0);
                        long after = ScaleLong(before, deltaPct, 0);
                        if (after != before)
                        {
                            def["heat_per_shot"] = JsonNode.FromLong(after);
                            Record($"{kv.Key}.heat_per_shot: {before} -> {after}");
                        }
                    }
                }
            }
            else if (kind == StudioBatchMacroKind.ScaleVendorSpreads && root["entries"].IsObject)
            {
                foreach (var kv in root["entries"].AsObject())
                {
                    if (!kv.Value.IsObject || kv.Value.Str("kind", string.Empty) != "port" || !kv.Value["def"].IsObject) continue;
                    var vendors = kv.Value["def"]["vendors"].AsArray();
                    if (vendors == null) continue;
                    for (int v = 0; v < vendors.Count; v++)
                    {
                        var vend = vendors[v];
                        string[] sides = { "asks", "bids" };
                        for (int sd = 0; sd < sides.Length; sd++)
                        {
                            var rows = vend[sides[sd]].AsArray();
                            if (rows == null) continue;
                            for (int r = 0; r < rows.Count; r++)
                            {
                                var row = rows[r];
                                if (!row.IsObject || !row.ContainsKey("price_major")) continue;
                                string good = row.Str("good", string.Empty);
                                if (!Matches(filterLower, good, kv.Key)) continue;
                                long before = row.Long("price_major", 0);
                                long after = ScaleLong(before, deltaPct, 1);
                                if (after != before)
                                {
                                    row["price_major"] = JsonNode.FromLong(after);
                                    Record($"{kv.Key} {sides[sd]} {good}: {before} -> {after} cr");
                                }
                            }
                        }
                    }
                }
            }
            else if (kind == StudioBatchMacroKind.ScaleRecipeWorkUnits && root["entries"].IsObject)
            {
                foreach (var kv in root["entries"].AsObject())
                {
                    if (!kv.Value.IsObject || !kv.Value["def"].IsObject) continue;
                    string k = kv.Value.Str("kind", string.Empty);
                    if (k != "recipe" && k != "hardware_recipe") continue;
                    var def = kv.Value["def"];
                    if (!Matches(filterLower, kv.Key, def.Str("label", string.Empty))) continue;
                    if (def["work_units"].IsArray)
                    {
                        var arr = def["work_units"].AsArray();
                        var nextArr = JsonNode.NewArray();
                        bool diff = false;
                        for (int j = 0; j < arr.Count; j++)
                        {
                            long before = arr[j].AsLong(1);
                            long after = ScaleLong(before, deltaPct, 1);
                            if (after != before) diff = true;
                            nextArr.Add(JsonNode.FromLong(after));
                        }
                        if (diff)
                        {
                            def["work_units"] = nextArr;
                            Record($"{kv.Key}.work_units scaled");
                        }
                    }
                    else if (def.ContainsKey("work_units"))
                    {
                        long before = def.Long("work_units", 1);
                        long after = ScaleLong(before, deltaPct, 1);
                        if (after != before)
                        {
                            def["work_units"] = JsonNode.FromLong(after);
                            Record($"{kv.Key}.work_units: {before} -> {after}");
                        }
                    }
                }
            }

            return changed;
        }

        private static long ScaleLong(long val, double deltaPct, long minVal)
        {
            long scaled = (long)Math.Round(val * (1.0 + deltaPct / 100.0));
            return Math.Max(minVal, scaled);
        }

        private static bool Matches(string filterLower, params string[] fields)
        {
            if (string.IsNullOrEmpty(filterLower)) return true;
            for (int i = 0; i < fields.Length; i++)
            {
                if (!string.IsNullOrEmpty(fields[i]) && fields[i].ToLowerInvariant().Contains(filterLower))
                    return true;
            }
            return false;
        }
    }
}
