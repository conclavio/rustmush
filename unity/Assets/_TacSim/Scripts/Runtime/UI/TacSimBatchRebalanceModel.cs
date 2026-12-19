using System;
using System.Collections.Generic;
using System.Text;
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
        ScaleShipPayloadDrive = 5,
        ScaleAmmoDamageLoad = 6,
        ScaleSensorRange = 7,
        ScaleSpaceMountDamageRange = 8,
        ScalePortMillThroughput = 9,
        ScalePassengerFares = 10,
        ScalePortOrgCapital = 11,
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
            if (stagedFiles == null || spec == null || double.IsNaN(spec.DeltaPct) || double.IsInfinity(spec.DeltaPct) || Math.Abs(spec.DeltaPct) < 1e-9)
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

        public static string FormatBatchPreviewSummary(StudioBatchMacroPreview preview)
        {
            if (preview == null) return string.Empty;
            var sb = new StringBuilder();
            sb.AppendLine("### Batch Rebalance Preview");
            sb.AppendLine($"- {preview.Summary}");
            for (int i = 0; i < preview.AffectedFiles.Count; i++)
            {
                var af = preview.AffectedFiles[i];
                string plural = af.ChangesCount == 1 ? string.Empty : "s";
                sb.AppendLine($"- `{af.RepoPath}` ({af.ChangesCount} change{plural}): {string.Join("; ", af.SampleChanges)}");
            }
            return sb.ToString();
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
                    if (!g.IsObject || !IsNumeric(g["reference_major"])) continue;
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
                        string secId = sec.Str("id", "sec");
                        if (IsNumeric(sec["internals"]))
                        {
                            long beforeInt = sec.Long("internals", 0);
                            long afterInt = ScaleLong(beforeInt, deltaPct, 1);
                            if (afterInt != beforeInt)
                            {
                                sec["internals"] = JsonNode.FromLong(afterInt);
                                Record($"{kv.Key}.{secId}.internals: {beforeInt} -> {afterInt}");
                            }
                        }
                        var facets = sec["facets"].AsArray();
                        if (facets == null) continue;
                        for (int f = 0; f < facets.Count; f++)
                        {
                            var fac = facets[f];
                            if (!fac.IsObject) continue;
                            if (IsNumeric(fac["armor"]))
                            {
                                long before = fac.Long("armor", 0);
                                long after = ScaleLong(before, deltaPct, 1);
                                if (after != before)
                                {
                                    fac["armor"] = JsonNode.FromLong(after);
                                    if (IsNumeric(fac["armor_max"])) fac["armor_max"] = JsonNode.FromLong(after);
                                    Record($"{kv.Key}.{secId}.{fac.Str("id", "facet")}: {before} -> {after}");
                                }
                            }
                            else if (IsNumeric(fac["armor_max"]))
                            {
                                long before = fac.Long("armor_max", 0);
                                long after = ScaleLong(before, deltaPct, 1);
                                if (after != before)
                                {
                                    fac["armor_max"] = JsonNode.FromLong(after);
                                    Record($"{kv.Key}.{secId}.{fac.Str("id", "facet")}: {before} -> {after}");
                                }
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
                    if (IsNumeric(def["cycle_ms"]))
                    {
                        long before = def.Long("cycle_ms", 0);
                        // Doc 49 CC.2 floor: ground weapon cycle_ms must stay within 5,000..3,600,000 ms
                        long after = ScaleLong(before, deltaPct, 5000, 3600000);
                        if (after != before)
                        {
                            def["cycle_ms"] = JsonNode.FromLong(after);
                            Record($"{kv.Key}.cycle_ms: {before} -> {after}");
                        }
                    }
                    if (IsNumeric(def["heat_per_shot"]))
                    {
                        long before = def.Long("heat_per_shot", 0);
                        long after = ScaleLong(before, deltaPct, 0, 100000);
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
                        if (!vend.IsObject) continue;
                        var scaledRows = new List<(string side, string good, long before, JsonNode row)>();
                        var maxBidByGood = new Dictionary<string, long>(StringComparer.Ordinal);
                        string[] sides = { "asks", "bids" };
                        for (int sd = 0; sd < sides.Length; sd++)
                        {
                            var rows = vend[sides[sd]].AsArray();
                            if (rows == null) continue;
                            for (int r = 0; r < rows.Count; r++)
                            {
                                var row = rows[r];
                                if (!row.IsObject || !IsNumeric(row["price_major"])) continue;
                                string good = row.Str("good", string.Empty);
                                if (!Matches(filterLower, good, kv.Key)) continue;
                                long before = row.Long("price_major", 0);
                                long after = ScaleLong(before, deltaPct, 1);
                                row["price_major"] = JsonNode.FromLong(after);
                                scaledRows.Add((sides[sd], good, before, row));
                                if (sides[sd] == "bids" && !string.IsNullOrEmpty(good))
                                {
                                    if (!maxBidByGood.TryGetValue(good, out long prevMax) || after > prevMax)
                                        maxBidByGood[good] = after;
                                }
                            }
                        }

                        // Preserve strict non-inverted spread (bid < ask) so sharp downward scaling never creates arbitrage loops
                        for (int sr = 0; sr < scaledRows.Count; sr++)
                        {
                            var item = scaledRows[sr];
                            if (item.side == "asks" && !string.IsNullOrEmpty(item.good) && maxBidByGood.TryGetValue(item.good, out long maxBid))
                            {
                                long curAsk = item.row.Long("price_major", 0);
                                if (curAsk <= maxBid)
                                    item.row["price_major"] = JsonNode.FromLong(maxBid + 1);
                            }
                            long finalPrice = item.row.Long("price_major", 0);
                            if (finalPrice != item.before)
                                Record($"{kv.Key} {item.side} {item.good}: {item.before} -> {finalPrice} cr");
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
                        long prevTier = 1;
                        for (int j = 0; j < arr.Count; j++)
                        {
                            if (!IsNumeric(arr[j]))
                            {
                                nextArr.Add(arr[j].Clone());
                                continue;
                            }
                            long before = arr[j].AsLong(1);
                            long after = Math.Max(prevTier, ScaleLong(before, deltaPct, 1));
                            prevTier = after;
                            if (after != before) diff = true;
                            nextArr.Add(JsonNode.FromLong(after));
                        }
                        if (diff)
                        {
                            def["work_units"] = nextArr;
                            Record($"{kv.Key}.work_units scaled");
                        }
                    }
                    else if (IsNumeric(def["work_units"]))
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
            else if (kind == StudioBatchMacroKind.ScaleShipPayloadDrive && root["entries"].IsObject)
            {
                foreach (var kv in root["entries"].AsObject())
                {
                    if (!kv.Value.IsObject || kv.Value.Str("kind", string.Empty) != "unit" || !kv.Value["def"].IsObject) continue;
                    var def = kv.Value["def"];
                    var log = def["logistics"];
                    if (!log.IsObject) continue;
                    if (!Matches(filterLower, kv.Key, def.Str("label", string.Empty), def.Str("class", string.Empty))) continue;

                    var stow = log["stowage"];
                    if (stow.IsObject)
                    {
                        foreach (var bayKv in stow.AsObject())
                        {
                            var bay = bayKv.Value;
                            if (!bay.IsObject || !bay["limits"].IsObject) continue;
                            string bayKey = bayKv.Key;
                            var acceptsArr = bay["accepts"].AsArray();
                            bool hasAccepts = acceptsArr != null && acceptsArr.Count > 0;
                            bool allUtility = hasAccepts;
                            bool hasCargoTag = false;
                            if (acceptsArr != null)
                            {
                                for (int ai = 0; ai < acceptsArr.Count; ai++)
                                {
                                    string tag = acceptsArr[ai].Kind == JsonKind.String ? acceptsArr[ai].AsString() : string.Empty;
                                    if (tag != "stow.propellant" && tag != "stow.provisions") allUtility = false;
                                    if (tag == "stow.bulk" || tag == "stow.general" || tag == "stow.ore" || tag == "stow.cargo" || tag == "stow.container")
                                        hasCargoTag = true;
                                }
                            }
                            bool isUtilityBay = bayKey == "propellant" || bayKey == "provisions" || allUtility;
                            bool isCargoBay = bayKey == "cargo" || (!isUtilityBay && hasCargoTag);
                            if (!isCargoBay) continue;

                            var lim = bay["limits"];
                            if (IsNumeric(lim["si.mass_kg"]))
                            {
                                long before = lim.Long("si.mass_kg", 0);
                                long after = ScaleLong(before, deltaPct, 1000);
                                if (after != before)
                                {
                                    lim["si.mass_kg"] = JsonNode.FromLong(after);
                                    Record($"{kv.Key}.{bayKey}.mass_kg: {before} -> {after}");
                                }
                            }
                            if (IsNumeric(lim["si.volume_l"]))
                            {
                                long before = lim.Long("si.volume_l", 0);
                                long after = ScaleLong(before, deltaPct, 1000);
                                if (after != before)
                                {
                                    lim["si.volume_l"] = JsonNode.FromLong(after);
                                    Record($"{kv.Key}.{bayKey}.volume_l: {before} -> {after}");
                                }
                            }
                        }
                    }

                    var flip = log["drive"].IsObject && log["drive"]["law"].IsObject ? log["drive"]["law"]["flip"] : null;
                    if (flip != null && flip.IsObject && IsNumeric(flip["accel_mg"]))
                    {
                        long before = flip.Long("accel_mg", 0);
                        long after = ScaleLong(before, deltaPct, 50);
                        if (after != before)
                        {
                            flip["accel_mg"] = JsonNode.FromLong(after);
                            Record($"{kv.Key}.flip.accel_mg: {before} -> {after}");
                        }
                    }

                    // Preserve Doc 18 §4.2 rail invariant: payload_ceiling_kg >= stowage + berths * occupant_allowance_kg
                    if (stow.IsObject && IsNumeric(log["payload_ceiling_kg"]))
                    {
                        long totalStowKg = 0;
                        foreach (var bayKv in stow.AsObject())
                        {
                            var lim = bayKv.Value.IsObject ? bayKv.Value["limits"] : null;
                            if (lim != null && lim.IsObject && IsNumeric(lim["si.mass_kg"]))
                                totalStowKg += Math.Max(0L, lim.Long("si.mass_kg", 0));
                        }
                        long berths = Math.Max(0L, log.Long("berths", 0));
                        long occ = Math.Max(0L, log.Long("occupant_allowance_kg", 100));
                        long floorKg = totalStowKg + berths * occ;
                        long curRail = log.Long("payload_ceiling_kg", 0);
                        if (curRail < floorKg)
                        {
                            long nextRail = ((floorKg + 999L) / 1000L) * 1000L;
                            log["payload_ceiling_kg"] = JsonNode.FromLong(nextRail);
                            Record($"{kv.Key}.payload_ceiling_kg: {curRail} -> {nextRail}");
                        }
                    }
                }
            }
            else if (kind == StudioBatchMacroKind.ScaleAmmoDamageLoad && root["entries"].IsObject)
            {
                foreach (var kv in root["entries"].AsObject())
                {
                    if (!kv.Value.IsObject || kv.Value.Str("kind", string.Empty) != "ammunition" || !kv.Value["def"].IsObject) continue;
                    var def = kv.Value["def"];
                    if (!Matches(filterLower, kv.Key, def.Str("label", string.Empty), def.Str("penetration_class", string.Empty))) continue;
                    if (IsNumeric(def["damage"]))
                    {
                        long before = def.Long("damage", 1);
                        long after = ScaleLong(before, deltaPct, 1);
                        if (after != before)
                        {
                            def["damage"] = JsonNode.FromLong(after);
                            Record($"{kv.Key}.damage: {before} -> {after}");
                        }
                    }
                    if (IsNumeric(def["count_per_load"]))
                    {
                        long before = def.Long("count_per_load", 1);
                        long after = ScaleLong(before, deltaPct, 1);
                        if (after != before)
                        {
                            def["count_per_load"] = JsonNode.FromLong(after);
                            Record($"{kv.Key}.count_per_load: {before} -> {after}");
                        }
                    }
                }
            }
            else if (kind == StudioBatchMacroKind.ScaleSensorRange && root["entries"].IsObject)
            {
                foreach (var kv in root["entries"].AsObject())
                {
                    if (!kv.Value.IsObject || kv.Value.Str("kind", string.Empty) != "sensor" || !kv.Value["def"].IsObject) continue;
                    var def = kv.Value["def"];
                    if (!Matches(filterLower, kv.Key, def.Str("label", string.Empty))) continue;
                    long maxRangeCap = 500;
                    if (IsNumeric(def["max_range_cells"]))
                    {
                        long before = def.Long("max_range_cells", 1);
                        long after = ScaleLong(before, deltaPct, 1, 500);
                        maxRangeCap = after;
                        if (after != before)
                        {
                            def["max_range_cells"] = JsonNode.FromLong(after);
                            Record($"{kv.Key}.max_range_cells: {before} -> {after}");
                        }
                    }
                    if (IsNumeric(def["share_range_cells"]))
                    {
                        long before = def.Long("share_range_cells", 1);
                        long after = ScaleLong(before, deltaPct, 1, maxRangeCap);
                        if (after != before)
                        {
                            def["share_range_cells"] = JsonNode.FromLong(after);
                            Record($"{kv.Key}.share_range_cells: {before} -> {after}");
                        }
                    }
                    if (IsNumeric(def["classify_after_ms"]))
                    {
                        long before = def.Long("classify_after_ms", 100);
                        long after = ScaleLong(before, deltaPct, 100, 60000);
                        if (after != before)
                        {
                            def["classify_after_ms"] = JsonNode.FromLong(after);
                            Record($"{kv.Key}.classify_after_ms: {before} -> {after}");
                        }
                    }
                }
            }
            else if (kind == StudioBatchMacroKind.ScaleSpaceMountDamageRange && root["entries"].IsObject)
            {
                foreach (var kv in root["entries"].AsObject())
                {
                    if (!kv.Value.IsObject || kv.Value.Str("kind", string.Empty) != "space_mount" || !kv.Value["def"].IsObject) continue;
                    var def = kv.Value["def"];
                    var fam = def["family"];
                    if (!fam.IsObject) continue;
                    var famKeys = new List<string>(fam.AsObject().Keys);
                    var filterFields = new List<string> { kv.Key, def.Str("label", string.Empty) };
                    filterFields.AddRange(famKeys);
                    if (!Matches(filterLower, filterFields.ToArray())) continue;

                    var tubes = fam["tubes"];
                    if (tubes.IsObject)
                    {
                        if (IsNumeric(tubes["warhead_damage"]))
                        {
                            long before = tubes.Long("warhead_damage", 1);
                            long after = ScaleLong(before, deltaPct, 1, 100000);
                            if (after != before) { tubes["warhead_damage"] = JsonNode.FromLong(after); Record($"{kv.Key}.warhead_damage: {before} -> {after}"); }
                        }
                        if (IsNumeric(tubes["dv_mps"]))
                        {
                            long before = tubes.Long("dv_mps", 100);
                            long after = ScaleLong(before, deltaPct, 100, 100000);
                            if (after != before) { tubes["dv_mps"] = JsonNode.FromLong(after); Record($"{kv.Key}.dv_mps: {before} -> {after}"); }
                        }
                    }
                    var laser = fam["laser"];
                    if (laser.IsObject)
                    {
                        if (IsNumeric(laser["base_damage"]))
                        {
                            long before = laser.Long("base_damage", 1);
                            long after = ScaleLong(before, deltaPct, 1, 100000);
                            if (after != before) { laser["base_damage"] = JsonNode.FromLong(after); Record($"{kv.Key}.base_damage: {before} -> {after}"); }
                        }
                        long? rangeCap = null;
                        if (IsNumeric(laser["max_range_m"]))
                        {
                            long before = laser.Long("max_range_m", 1000);
                            long after = ScaleLong(before, deltaPct, 1000, 2000000);
                            rangeCap = after;
                            if (after != before) { laser["max_range_m"] = JsonNode.FromLong(after); Record($"{kv.Key}.max_range_m: {before} -> {after}"); }
                        }
                        if (IsNumeric(laser["falloff_half_m"]))
                        {
                            long before = laser.Long("falloff_half_m", 1000);
                            long after = ScaleLong(before, deltaPct, 1000, rangeCap ?? 2000000);
                            if (after != before) { laser["falloff_half_m"] = JsonNode.FromLong(after); Record($"{kv.Key}.falloff_half_m: {before} -> {after}"); }
                        }
                        if (IsNumeric(laser["defence_range_m"]))
                        {
                            long before = laser.Long("defence_range_m", 1000);
                            long after = ScaleLong(before, deltaPct, 1000, rangeCap ?? 2000000);
                            if (after != before) { laser["defence_range_m"] = JsonNode.FromLong(after); Record($"{kv.Key}.defence_range_m: {before} -> {after}"); }
                        }
                    }
                    var spinal = fam["spinal"];
                    if (spinal.IsObject)
                    {
                        if (IsNumeric(spinal["round_damage"]))
                        {
                            long before = spinal.Long("round_damage", 1);
                            long after = ScaleLong(before, deltaPct, 1, 100000);
                            if (after != before) { spinal["round_damage"] = JsonNode.FromLong(after); Record($"{kv.Key}.round_damage: {before} -> {after}"); }
                        }
                        if (IsNumeric(spinal["max_range_m"]))
                        {
                            long before = spinal.Long("max_range_m", 1000);
                            long after = ScaleLong(before, deltaPct, 1000, 2000000);
                            if (after != before) { spinal["max_range_m"] = JsonNode.FromLong(after); Record($"{kv.Key}.max_range_m: {before} -> {after}"); }
                        }
                    }
                    var pd = fam["point_defence"];
                    if (pd.IsObject)
                    {
                        if (IsNumeric(pd["envelope_m"]))
                        {
                            long before = pd.Long("envelope_m", 500);
                            long after = ScaleLong(before, deltaPct, 500, 2000000);
                            if (after != before) { pd["envelope_m"] = JsonNode.FromLong(after); Record($"{kv.Key}.envelope_m: {before} -> {after}"); }
                        }
                        if (IsNumeric(pd["burst_rounds"]))
                        {
                            long before = pd.Long("burst_rounds", 1);
                            long after = ScaleLong(before, deltaPct, 1, 10000);
                            if (after != before) { pd["burst_rounds"] = JsonNode.FromLong(after); Record($"{kv.Key}.burst_rounds: {before} -> {after}"); }
                        }
                    }
                }
            }
            else if (kind == StudioBatchMacroKind.ScalePortMillThroughput && root["entries"].IsObject)
            {
                foreach (var kv in root["entries"].AsObject())
                {
                    if (!kv.Value.IsObject || kv.Value.Str("kind", string.Empty) != "port" || !kv.Value["def"].IsObject) continue;
                    var vendors = kv.Value["def"]["vendors"].AsArray();
                    if (vendors == null) continue;
                    for (int v = 0; v < vendors.Count; v++)
                    {
                        var vend = vendors[v];
                        if (!vend.IsObject) continue;
                        string org = vend.Str("org", string.Empty);
                        var mills = vend["mill"].AsArray();
                        if (mills == null) continue;
                        for (int m = 0; m < mills.Count; m++)
                        {
                            var mill = mills[m];
                            if (!mill.IsObject) continue;
                            string ore = mill.Str("ore", string.Empty);
                            string into = mill.Str("into", string.Empty);
                            if (!Matches(filterLower, ore, into, org, kv.Key)) continue;
                            long? dailyCap = null;
                            if (IsNumeric(mill["per_ic_day_t"]))
                            {
                                long before = mill.Long("per_ic_day_t", 1);
                                long after = ScaleLong(before, deltaPct, 1);
                                dailyCap = after;
                                if (after != before)
                                {
                                    mill["per_ic_day_t"] = JsonNode.FromLong(after);
                                    Record($"{kv.Key} {ore}->{into} per_ic_day_t: {before} -> {after}");
                                }
                            }
                            if (IsNumeric(mill["batch_t"]))
                            {
                                long before = mill.Long("batch_t", 1);
                                long after = ScaleLong(before, deltaPct, 1, dailyCap);
                                if (after != before)
                                {
                                    mill["batch_t"] = JsonNode.FromLong(after);
                                    Record($"{kv.Key} {ore}->{into} batch_t: {before} -> {after}");
                                }
                            }
                        }
                    }
                }
            }
            else if (kind == StudioBatchMacroKind.ScalePassengerFares && root["entries"].IsObject)
            {
                foreach (var kv in root["entries"].AsObject())
                {
                    if (!kv.Value.IsObject || kv.Value.Str("kind", string.Empty) != "passenger" || !kv.Value["def"].IsObject) continue;
                    var def = kv.Value["def"];
                    if (!Matches(filterLower, kv.Key, def.Str("npc", string.Empty), def.Str("origin", string.Empty), def.Str("destination", string.Empty)))
                        continue;
                    long minMax = 1;
                    if (IsNumeric(def["opening_fare_minor"]))
                    {
                        long before = def.Long("opening_fare_minor", 1);
                        long after = ScaleLong(before, deltaPct, 1);
                        minMax = after;
                        if (after != before)
                        {
                            def["opening_fare_minor"] = JsonNode.FromLong(after);
                            Record($"{kv.Key}.opening_fare_minor: {before} -> {after}");
                        }
                    }
                    long minFunding = minMax;
                    if (IsNumeric(def["max_fare_minor"]))
                    {
                        long before = def.Long("max_fare_minor", minMax);
                        long after = ScaleLong(before, deltaPct, minMax);
                        minFunding = after;
                        if (after != before)
                        {
                            def["max_fare_minor"] = JsonNode.FromLong(after);
                            Record($"{kv.Key}.max_fare_minor: {before} -> {after}");
                        }
                    }
                    if (IsNumeric(def["funding_minor"]))
                    {
                        long before = def.Long("funding_minor", minFunding);
                        long after = ScaleLong(before, deltaPct, minFunding);
                        if (after != before)
                        {
                            def["funding_minor"] = JsonNode.FromLong(after);
                            Record($"{kv.Key}.funding_minor: {before} -> {after}");
                        }
                    }
                    if (IsNumeric(def["fare_minor"]))
                    {
                        long before = def.Long("fare_minor", 1);
                        long after = ScaleLong(before, deltaPct, 1);
                        if (after != before)
                        {
                            def["fare_minor"] = JsonNode.FromLong(after);
                            Record($"{kv.Key}.fare_minor: {before} -> {after}");
                        }
                    }
                }
            }
            else if (kind == StudioBatchMacroKind.ScalePortOrgCapital && root["entries"].IsObject)
            {
                foreach (var kv in root["entries"].AsObject())
                {
                    if (!kv.Value.IsObject || kv.Value.Str("kind", string.Empty) != "port" || !kv.Value["def"].IsObject) continue;
                    var def = kv.Value["def"];
                    string venue = def.Str("venue", string.Empty);
                    var orgs = def["orgs"].AsArray();
                    if (orgs == null) continue;
                    for (int oi = 0; oi < orgs.Count; oi++)
                    {
                        var org = orgs[oi];
                        if (!org.IsObject || !IsNumeric(org["capital_major"])) continue;
                        string orgId = org.Str("id", string.Empty);
                        string orgName = org.Str("name", string.Empty);
                        string faction = org.Str("faction", string.Empty);
                        if (!Matches(filterLower, kv.Key, venue, orgId, orgName, faction))
                            continue;
                        long before = org.Long("capital_major", 1);
                        long after = ScaleLong(before, deltaPct, 1);
                        if (after != before)
                        {
                            org["capital_major"] = JsonNode.FromLong(after);
                            Record($"{kv.Key} {orgId}.capital_major: {before} -> {after} cr");
                        }
                    }
                }
            }

            return changed;
        }

        private static bool IsNumeric(JsonNode node)
        {
            return node != null && (node.Kind == JsonKind.Int || node.Kind == JsonKind.Float);
        }

        private static long ScaleLong(long val, double deltaPct, long minVal, long? maxVal = null)
        {
            long scaled = (long)Math.Round(val * (1.0 + deltaPct / 100.0), MidpointRounding.AwayFromZero);
            long floored = Math.Max(minVal, scaled);
            return maxVal.HasValue ? Math.Min(maxVal.Value, floored) : floored;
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
