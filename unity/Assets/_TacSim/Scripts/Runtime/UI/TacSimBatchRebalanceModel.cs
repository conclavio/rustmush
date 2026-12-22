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

        public static readonly StudioBatchBundlePreset[] BundlePresets =
        {
            new StudioBatchBundlePreset
            {
                Id = "high_lethality_pass",
                Label = "High-Lethality Combat Pass",
                Description = "Armor -15%, ammo damage +15%, space mounts +10%.",
                Steps = new[]
                {
                    new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleUnitArmor, DeltaPct = -15.0 },
                    new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleAmmoDamageLoad, DeltaPct = 15.0 },
                    new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleSpaceMountDamageRange, DeltaPct = 10.0 },
                },
            },
            new StudioBatchBundlePreset
            {
                Id = "durable_brawler_pass",
                Label = "Durable Brawler Pass",
                Description = "Armor +20%, weapon cycle & heat +10%.",
                Steps = new[]
                {
                    new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleUnitArmor, DeltaPct = 20.0 },
                    new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleWeaponCycleHeat, DeltaPct = 10.0 },
                },
            },
            new StudioBatchBundlePreset
            {
                Id = "economic_boom_pass",
                Label = "Economic Boom Pass",
                Description = "Goods +15%, vendor spreads +15%, port capital +20%, fares +10%.",
                Steps = new[]
                {
                    new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleGoodsPrices, DeltaPct = 15.0 },
                    new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleVendorSpreads, DeltaPct = 15.0 },
                    new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScalePortOrgCapital, DeltaPct = 20.0 },
                    new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScalePassengerFares, DeltaPct = 10.0 },
                },
            },
            new StudioBatchBundlePreset
            {
                Id = "industrial_austerity_pass",
                Label = "Industrial Austerity Pass",
                Description = "Goods -10%, recipe work units +15%, mill throughput -10%.",
                Steps = new[]
                {
                    new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleGoodsPrices, DeltaPct = -10.0 },
                    new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleRecipeWorkUnits, DeltaPct = 15.0 },
                    new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScalePortMillThroughput, DeltaPct = -10.0 },
                },
            },
        };

        private sealed class WorkingBundleFile
        {
            public string Id;
            public string RepoPath;
            public JsonNode CurrentDoc;
            public int ChangesCount;
            public readonly List<string> SampleChanges = new List<string>();
        }

        public static StudioBatchBundlePreview PreviewBatchBundle(
            IReadOnlyList<StagedContentFile> stagedFiles,
            string bundleId,
            string filterText = "")
        {
            StudioBatchBundlePreset preset = BundlePresets[0];
            for (int i = 0; i < BundlePresets.Length; i++)
            {
                if (string.Equals(BundlePresets[i].Id, bundleId, StringComparison.Ordinal))
                {
                    preset = BundlePresets[i];
                    break;
                }
            }
            return PreviewBatchStepSequence(stagedFiles, preset.Id, preset.Label, preset.Steps, filterText);
        }

        public static StudioBatchBundlePreview PreviewBatchStepSequence(
            IReadOnlyList<StagedContentFile> stagedFiles,
            string bundleId,
            string label,
            IReadOnlyList<StudioBatchMacroSpec> steps,
            string filterText = "")
        {
            var preview = new StudioBatchBundlePreview
            {
                BundleId = bundleId ?? string.Empty,
                Label = label ?? string.Empty,
                FilterText = filterText ?? string.Empty,
            };
            string filterLower = (filterText ?? string.Empty).Trim().ToLowerInvariant();

            var working = new List<WorkingBundleFile>();
            if (stagedFiles != null)
            {
                for (int i = 0; i < stagedFiles.Count; i++)
                {
                    var f = stagedFiles[i];
                    if (f == null || string.IsNullOrEmpty(f.CurrentPrettyJson)) continue;
                    var parsed = JsonNode.Parse(f.CurrentPrettyJson);
                    if (parsed == null || !parsed.IsObject) continue;
                    working.Add(new WorkingBundleFile
                    {
                        Id = f.Id,
                        RepoPath = f.RepoPath,
                        CurrentDoc = parsed,
                    });
                }
            }

            int stepCount = steps != null ? steps.Count : 0;
            for (int si = 0; si < stepCount; si++)
            {
                var step = steps[si];
                int stepFiles = 0;
                int stepFields = 0;
                if (step != null && !double.IsNaN(step.DeltaPct) && !double.IsInfinity(step.DeltaPct) && Math.Abs(step.DeltaPct) >= 1e-9)
                {
                    for (int wi = 0; wi < working.Count; wi++)
                    {
                        var wf = working[wi];
                        var clone = wf.CurrentDoc.Clone();
                        var samples = new List<string>();
                        int ch = ApplyToDoc(clone, step.Kind, step.DeltaPct, filterLower, samples);
                        if (ch > 0)
                        {
                            wf.CurrentDoc = clone;
                            wf.ChangesCount += ch;
                            for (int k = 0; k < samples.Count && wf.SampleChanges.Count < 8; k++)
                                wf.SampleChanges.Add(samples[k]);
                            stepFiles++;
                            stepFields += ch;
                        }
                    }
                }
                if (stepFields > 0) preview.ActiveStepCount++;
                preview.Steps.Add(new StudioBatchBundleStepReport
                {
                    StepIndex = si,
                    Kind = step != null ? step.Kind : StudioBatchMacroKind.ScaleGoodsPrices,
                    DeltaPct = step != null ? step.DeltaPct : 0.0,
                    AffectedFileCount = stepFiles,
                    FieldsChanged = stepFields,
                });
            }

            string maxFilePath = string.Empty;
            for (int wi = 0; wi < working.Count; wi++)
            {
                var wf = working[wi];
                if (wf.ChangesCount <= 0) continue;
                preview.TotalFieldsChanged += wf.ChangesCount;
                if (wf.ChangesCount > preview.MaxFileChanges)
                {
                    preview.MaxFileChanges = wf.ChangesCount;
                    maxFilePath = wf.RepoPath;
                }
                var af = new StudioBatchAffectedFile
                {
                    Id = wf.Id,
                    RepoPath = wf.RepoPath,
                    ChangesCount = wf.ChangesCount,
                    NextDoc = wf.CurrentDoc,
                };
                af.SampleChanges.AddRange(wf.SampleChanges);
                preview.AffectedFiles.Add(af);
            }

            if (preview.AffectedFiles.Count == 0)
            {
                preview.Guardrails.Add(new StudioBatchBundleGuardrail
                {
                    Severity = "warning",
                    Code = "EMPTY_BUNDLE_NOOP",
                    Message = "Bundle matched 0 staged files; stage target packs before applying.",
                });
            }
            else
            {
                if (preview.ActiveStepCount < stepCount)
                {
                    preview.Guardrails.Add(new StudioBatchBundleGuardrail
                    {
                        Severity = "warning",
                        Code = "PARTIAL_BUNDLE_COVERAGE",
                        Message = $"Only {preview.ActiveStepCount}/{stepCount} bundle steps matched staged packs; companion packs may drift out of sync.",
                    });
                }
                if (preview.MaxFileChanges > 20)
                {
                    preview.Guardrails.Add(new StudioBatchBundleGuardrail
                    {
                        Severity = "warning",
                        Code = "HIGH_SINGLE_FILE_CHURN",
                        Message = $"File '{maxFilePath}' has {preview.MaxFileChanges} field mutations in one pass; review diff carefully.",
                    });
                }
                StudioBatchBundleStepReport goodsStep = null;
                StudioBatchBundleStepReport vendorStep = null;
                for (int i = 0; i < preview.Steps.Count; i++)
                {
                    if (preview.Steps[i].Kind == StudioBatchMacroKind.ScaleGoodsPrices && goodsStep == null)
                        goodsStep = preview.Steps[i];
                    if (preview.Steps[i].Kind == StudioBatchMacroKind.ScaleVendorSpreads && vendorStep == null)
                        vendorStep = preview.Steps[i];
                }
                if (goodsStep != null && vendorStep != null &&
                    ((goodsStep.FieldsChanged > 0) != (vendorStep.FieldsChanged > 0)))
                {
                    preview.Guardrails.Add(new StudioBatchBundleGuardrail
                    {
                        Severity = "warning",
                        Code = "ASYMMETRIC_ECONOMY_SHIFT",
                        Message = "Commodity reference prices and port vendor spreads moved asymmetrically; stage both market/goods.json and lane/*.json together.",
                    });
                }
            }

            bool hasErr = false;
            for (int i = 0; i < preview.Guardrails.Count; i++)
                if (preview.Guardrails[i].Severity == "error") { hasErr = true; break; }
            preview.SafetyGrade = hasErr
                ? "blocked"
                : (preview.AffectedFiles.Count == 0 ? "noop" : (preview.Guardrails.Count > 0 ? "caution" : "safe"));
            preview.Summary = $"{preview.Label}: {preview.TotalFieldsChanged} field(s) across {preview.AffectedFiles.Count} file(s) ({preview.ActiveStepCount}/{stepCount} steps active, {preview.SafetyGrade}).";
            return preview;
        }

        public static int ApplyBatchBundleToWorkspace(
            ContentWorkspaceChangeSet workspace,
            string bundleId,
            string filterText,
            out StudioBatchBundlePreview preview)
        {
            preview = PreviewBatchBundle(workspace?.GetAllFiles(), bundleId, filterText);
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

        // -------------------------------------------------------------------
        // Batch Rebalance Dry-Run Safety Guard & 1-Click Auto-Heal Regressions
        // (Content Studio PR 224 — Engine #106)
        // -------------------------------------------------------------------

        public sealed class StudioBatchSafetyFileRow
        {
            public string Id = string.Empty;
            public string RepoPath = string.Empty;
            public string Domain = "unsupported";
            public bool Supported;
            public int ScoreBefore = 100;
            public int ScoreAfter = 100;
            public int ScoreDelta;
            public string GradeBefore = "A";
            public string GradeAfter = "A";
            public int ErrorsBefore;
            public int ErrorsAfter;
            public int WarningsBefore;
            public int WarningsAfter;
            public bool ReadyBefore = true;
            public bool ReadyAfter = true;
            public int AutoFixableAfter;
            public string Verdict = "safe";
        }

        public sealed class StudioBatchSafetyGuardReport
        {
            public int AffectedFileCount;
            public int AuditedAffectedCount;
            public int ScoreBefore = 100;
            public int ScoreAfter = 100;
            public int ScoreDelta;
            public string GradeBefore = "A";
            public string GradeAfter = "A";
            public int ErrorsBefore;
            public int ErrorsAfter;
            public int NewErrorsCount;
            public int WarningsBefore;
            public int WarningsAfter;
            public int NewWarningsCount;
            public readonly List<string> BlockedFileIds = new List<string>();
            public readonly List<string> RegressedFileIds = new List<string>();
            public readonly List<string> ImprovedFileIds = new List<string>();
            public string SafetyVerdict = "safe";
            public bool AutoHealAvailable;
            public readonly List<StudioBatchSafetyFileRow> Rows = new List<StudioBatchSafetyFileRow>();
            public string Summary = string.Empty;
        }

        public sealed class StudioBatchApplyWithHealResult
        {
            public readonly List<StudioBatchAffectedFile> FinalUpdates = new List<StudioBatchAffectedFile>();
            public readonly List<string> HealedFileIds = new List<string>();
            public int HealActionsCount;
            public int ResolvedRegressionsCount;
            public StudioBatchSafetyGuardReport SafetyBeforeHeal;
            public StudioBatchSafetyGuardReport SafetyAfterHeal;
            public string Summary = string.Empty;
        }

        private static int FileVerdictRank(string v)
        {
            switch (v)
            {
                case "blocked": return 0;
                case "caution": return 1;
                case "safe": return 2;
                case "improved": return 3;
                default: return 4;
            }
        }

        // The staged documents that a batch leaves alone. Its files may name their entries.
        private static List<JsonNode> DocsBesideBatch(
            IReadOnlyList<StagedContentFile> stagedFiles, List<StudioBatchAffectedFile> affected)
        {
            var docs = new List<JsonNode>();
            for (int i = 0; stagedFiles != null && i < stagedFiles.Count; i++)
            {
                var f = stagedFiles[i];
                if (f != null && !affected.Exists(a => string.Equals(a.Id, f.Id, StringComparison.Ordinal)))
                    docs.Add(f.CurrentDoc);
            }
            return docs;
        }

        public static StudioBatchSafetyGuardReport EvaluateBatchSafetyGuard(
            IReadOnlyList<StagedContentFile> stagedFiles,
            IReadOnlyList<StudioBatchAffectedFile> affectedFiles,
            ContentStudioCatalog catalog = null)
        {
            var rep = new StudioBatchSafetyGuardReport();
            if (affectedFiles == null || affectedFiles.Count == 0)
            {
                rep.Summary = "No files affected by batch macro.";
                return rep;
            }

            var stagedById = new Dictionary<string, StagedContentFile>(StringComparer.Ordinal);
            if (stagedFiles != null)
            {
                for (int i = 0; i < stagedFiles.Count; i++)
                {
                    if (stagedFiles[i] != null && !string.IsNullOrEmpty(stagedFiles[i].Id))
                        stagedById[stagedFiles[i].Id] = stagedFiles[i];
                }
            }

            var sortedAffected = new List<StudioBatchAffectedFile>(affectedFiles);
            sortedAffected.Sort((a, b) => string.CompareOrdinal(a.Id ?? string.Empty, b.Id ?? string.Empty));

            var beforeSlice = new List<StagedContentFile>(sortedAffected.Count);
            var afterSlice = new List<StagedContentFile>(sortedAffected.Count);
            for (int i = 0; i < sortedAffected.Count; i++)
            {
                var af = sortedAffected[i];
                stagedById.TryGetValue(af.Id ?? string.Empty, out var existing);
                string rp = existing != null && !string.IsNullOrEmpty(existing.RepoPath) ? existing.RepoPath : (af.RepoPath ?? string.Empty);
                beforeSlice.Add(new StagedContentFile
                {
                    Id = af.Id,
                    RepoPath = rp,
                    CurrentDoc = existing != null ? existing.CurrentDoc : af.NextDoc,
                });
                afterSlice.Add(new StagedContentFile
                {
                    Id = af.Id,
                    RepoPath = rp,
                    CurrentDoc = af.NextDoc,
                });
            }

            var besideDocs = DocsBesideBatch(stagedFiles, sortedAffected);
            var beforeRollup = TacSimWorkspaceQualityRollupModel.AnalyzeRollup(beforeSlice, catalog, besideDocs);
            var afterRollup = TacSimWorkspaceQualityRollupModel.AnalyzeRollup(afterSlice, catalog, besideDocs);
            var beforeRowById = new Dictionary<string, StudioWorkspaceFileQualityRow>(StringComparer.Ordinal);
            var afterRowById = new Dictionary<string, StudioWorkspaceFileQualityRow>(StringComparer.Ordinal);
            for (int i = 0; i < beforeRollup.Rows.Count; i++) beforeRowById[beforeRollup.Rows[i].Id] = beforeRollup.Rows[i];
            for (int i = 0; i < afterRollup.Rows.Count; i++) afterRowById[afterRollup.Rows[i].Id] = afterRollup.Rows[i];

            for (int i = 0; i < sortedAffected.Count; i++)
            {
                var af = sortedAffected[i];
                if (!beforeRowById.TryGetValue(af.Id, out var bRow) || !afterRowById.TryGetValue(af.Id, out var aRow))
                    continue;
                int scoreDelta = aRow.ReadinessScore - bRow.ReadinessScore;
                int errorDelta = aRow.ErrorCount - bRow.ErrorCount;
                int warningDelta = aRow.WarningCount - bRow.WarningCount;
                bool becameBlocked = bRow.ReadyForRelease && !aRow.ReadyForRelease;
                bool regressed = aRow.Supported && (scoreDelta < 0 || errorDelta > 0 || becameBlocked);
                bool improved = aRow.Supported && !regressed && (scoreDelta > 0 || errorDelta < 0 || warningDelta < 0 || (!bRow.ReadyForRelease && aRow.ReadyForRelease));
                string verdict = (aRow.Supported && (errorDelta > 0 || becameBlocked))
                    ? "blocked"
                    : regressed ? "caution" : improved ? "improved" : "safe";

                if (verdict == "blocked")
                {
                    rep.BlockedFileIds.Add(af.Id);
                    rep.RegressedFileIds.Add(af.Id);
                }
                else if (verdict == "caution") rep.RegressedFileIds.Add(af.Id);
                else if (verdict == "improved") rep.ImprovedFileIds.Add(af.Id);

                rep.Rows.Add(new StudioBatchSafetyFileRow
                {
                    Id = af.Id,
                    RepoPath = aRow.RepoPath,
                    Domain = aRow.Domain,
                    Supported = aRow.Supported,
                    ScoreBefore = bRow.ReadinessScore,
                    ScoreAfter = aRow.ReadinessScore,
                    ScoreDelta = scoreDelta,
                    GradeBefore = bRow.Grade,
                    GradeAfter = aRow.Grade,
                    ErrorsBefore = bRow.ErrorCount,
                    ErrorsAfter = aRow.ErrorCount,
                    WarningsBefore = bRow.WarningCount,
                    WarningsAfter = aRow.WarningCount,
                    ReadyBefore = bRow.ReadyForRelease,
                    ReadyAfter = aRow.ReadyForRelease,
                    AutoFixableAfter = aRow.AutoFixableCount,
                    Verdict = verdict,
                });
            }

            rep.BlockedFileIds.Sort(StringComparer.Ordinal);
            rep.RegressedFileIds.Sort(StringComparer.Ordinal);
            rep.ImprovedFileIds.Sort(StringComparer.Ordinal);
            rep.Rows.Sort((a, b) =>
            {
                int vr = FileVerdictRank(a.Verdict).CompareTo(FileVerdictRank(b.Verdict));
                if (vr != 0) return vr;
                int sd = a.ScoreDelta.CompareTo(b.ScoreDelta);
                if (sd != 0) return sd;
                return string.CompareOrdinal(a.Id, b.Id);
            });

            rep.AffectedFileCount = sortedAffected.Count;
            rep.AuditedAffectedCount = afterRollup.AuditedFiles;
            rep.ScoreBefore = beforeRollup.OverallScore;
            rep.ScoreAfter = afterRollup.OverallScore;
            rep.ScoreDelta = afterRollup.OverallScore - beforeRollup.OverallScore;
            rep.GradeBefore = beforeRollup.OverallGrade;
            rep.GradeAfter = afterRollup.OverallGrade;
            rep.ErrorsBefore = beforeRollup.TotalErrors;
            rep.ErrorsAfter = afterRollup.TotalErrors;
            rep.NewErrorsCount = Math.Max(0, afterRollup.TotalErrors - beforeRollup.TotalErrors);
            rep.WarningsBefore = beforeRollup.TotalWarnings;
            rep.WarningsAfter = afterRollup.TotalWarnings;
            rep.NewWarningsCount = Math.Max(0, afterRollup.TotalWarnings - beforeRollup.TotalWarnings);
            rep.SafetyVerdict = (rep.BlockedFileIds.Count > 0 || rep.NewErrorsCount > 0)
                ? "blocked"
                : (rep.RegressedFileIds.Count > 0 || rep.NewWarningsCount > 0 || rep.ScoreDelta < 0)
                    ? "caution"
                    : "safe";
            rep.AutoHealAvailable = afterRollup.HealableFiles > 0;
            rep.Summary = rep.SafetyVerdict == "blocked"
                ? $"Blocked: batch macro introduces {rep.NewErrorsCount} new error(s) across {rep.BlockedFileIds.Count} file(s) (Grade {rep.GradeBefore} {rep.ScoreBefore}% -> Grade {rep.GradeAfter} {rep.ScoreAfter}%)."
                : rep.SafetyVerdict == "caution"
                    ? $"Caution: batch macro reduces quality on {rep.RegressedFileIds.Count} file(s) (Grade {rep.GradeBefore} {rep.ScoreBefore}% -> Grade {rep.GradeAfter} {rep.ScoreAfter}%)."
                    : $"Safe: {rep.AuditedAffectedCount} affected pack(s) pass quality checks (Grade {rep.GradeBefore} {rep.ScoreBefore}% -> Grade {rep.GradeAfter} {rep.ScoreAfter}%).";
            return rep;
        }

        public static StudioBatchApplyWithHealResult ApplyBatchWithRegressionHeal(
            IReadOnlyList<StagedContentFile> stagedFiles,
            IReadOnlyList<StudioBatchAffectedFile> affectedFiles,
            ContentStudioCatalog catalog = null)
        {
            var safetyBeforeHeal = EvaluateBatchSafetyGuard(stagedFiles, affectedFiles, catalog);
            var res = new StudioBatchApplyWithHealResult
            {
                SafetyBeforeHeal = safetyBeforeHeal,
                SafetyAfterHeal = safetyBeforeHeal,
            };
            if (affectedFiles == null || affectedFiles.Count == 0)
            {
                res.Summary = "No files affected by batch macro.";
                return res;
            }

            var stagedById = new Dictionary<string, StagedContentFile>(StringComparer.Ordinal);
            if (stagedFiles != null)
            {
                for (int i = 0; i < stagedFiles.Count; i++)
                {
                    if (stagedFiles[i] != null && !string.IsNullOrEmpty(stagedFiles[i].Id))
                        stagedById[stagedFiles[i].Id] = stagedFiles[i];
                }
            }

            var sortedAffected = new List<StudioBatchAffectedFile>(affectedFiles);
            sortedAffected.Sort((a, b) => string.CompareOrdinal(a.Id ?? string.Empty, b.Id ?? string.Empty));
            var postMacroSlice = new List<StagedContentFile>(sortedAffected.Count);
            for (int i = 0; i < sortedAffected.Count; i++)
            {
                var af = sortedAffected[i];
                stagedById.TryGetValue(af.Id ?? string.Empty, out var existing);
                string rp = existing != null && !string.IsNullOrEmpty(existing.RepoPath) ? existing.RepoPath : (af.RepoPath ?? string.Empty);
                postMacroSlice.Add(new StagedContentFile
                {
                    Id = af.Id,
                    RepoPath = rp,
                    CurrentDoc = af.NextDoc,
                });
            }

            var healRes = TacSimWorkspaceQualityRollupModel.HealStagedPacks(
                postMacroSlice, catalog, DocsBesideBatch(stagedFiles, sortedAffected));
            var healedDocById = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
            for (int i = 0; i < healRes.HealedFiles.Count; i++)
            {
                healedDocById[healRes.HealedFiles[i].Id] = healRes.HealedFiles[i].NextDoc;
                res.HealedFileIds.Add(healRes.HealedFiles[i].Id);
            }
            res.HealedFileIds.Sort(StringComparer.Ordinal);

            for (int i = 0; i < sortedAffected.Count; i++)
            {
                var af = sortedAffected[i];
                stagedById.TryGetValue(af.Id ?? string.Empty, out var existing);
                string rp = existing != null && !string.IsNullOrEmpty(existing.RepoPath) ? existing.RepoPath : (af.RepoPath ?? string.Empty);
                res.FinalUpdates.Add(new StudioBatchAffectedFile
                {
                    Id = af.Id,
                    RepoPath = rp,
                    ChangesCount = af.ChangesCount,
                    NextDoc = healedDocById.TryGetValue(af.Id, out var healed) ? healed : af.NextDoc,
                });
            }

            res.HealActionsCount = healRes.TotalActions;
            res.SafetyAfterHeal = EvaluateBatchSafetyGuard(stagedFiles, res.FinalUpdates, catalog);
            res.ResolvedRegressionsCount = Math.Max(0, safetyBeforeHeal.RegressedFileIds.Count - res.SafetyAfterHeal.RegressedFileIds.Count);
            res.Summary = res.HealActionsCount > 0
                ? $"Applied batch ({res.FinalUpdates.Count} file(s)) & healed {res.HealActionsCount} regression action(s) across {res.HealedFileIds.Count} file(s) — Grade {safetyBeforeHeal.GradeAfter} ({safetyBeforeHeal.ScoreAfter}%) -> Grade {res.SafetyAfterHeal.GradeAfter} ({res.SafetyAfterHeal.ScoreAfter}%)."
                : $"Applied batch across {res.FinalUpdates.Count} file(s) with no auto-heal repairs needed (Grade {res.SafetyAfterHeal.GradeAfter} {res.SafetyAfterHeal.ScoreAfter}%).";
            return res;
        }
    }

    public sealed class StudioBatchBundlePreset
    {
        public string Id = string.Empty;
        public string Label = string.Empty;
        public string Description = string.Empty;
        public StudioBatchMacroSpec[] Steps = Array.Empty<StudioBatchMacroSpec>();
    }

    public sealed class StudioBatchBundleStepReport
    {
        public int StepIndex;
        public StudioBatchMacroKind Kind;
        public double DeltaPct;
        public int AffectedFileCount;
        public int FieldsChanged;
    }

    public sealed class StudioBatchBundleGuardrail
    {
        public string Severity = "warning";
        public string Code = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioBatchBundlePreview
    {
        public string BundleId = string.Empty;
        public string Label = string.Empty;
        public string FilterText = string.Empty;
        public readonly List<StudioBatchBundleStepReport> Steps = new List<StudioBatchBundleStepReport>();
        public readonly List<StudioBatchAffectedFile> AffectedFiles = new List<StudioBatchAffectedFile>();
        public int TotalFieldsChanged;
        public int ActiveStepCount;
        public int MaxFileChanges;
        public readonly List<StudioBatchBundleGuardrail> Guardrails = new List<StudioBatchBundleGuardrail>();
        public string SafetyGrade = "noop";
        public string Summary = string.Empty;
    }
}
