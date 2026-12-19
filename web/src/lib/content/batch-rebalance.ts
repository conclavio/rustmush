// Multi-File Batch Rebalance Macro Runner & Dry-Run Previewer for Content Studio
// Workspace PR staging (Content Studio PR 22).
import type { JsonValue } from "../proto";
import type { StagedWorkspaceFile } from "./workspace-pr";

export type BatchMacroKind =
  | "scale_goods_prices"
  | "scale_unit_armor"
  | "scale_weapon_cycle_heat"
  | "scale_vendor_spreads"
  | "scale_recipe_work_units"
  | "scale_ship_payload_drive";

export interface BatchMacroSpec {
  kind: BatchMacroKind;
  deltaPct: number;
  filterText: string;
}

export interface BatchAffectedFile {
  id: string;
  repoPath: string;
  changesCount: number;
  sampleChanges: string[];
  nextDoc: JsonValue;
}

export interface BatchMacroPreview {
  kind: BatchMacroKind;
  deltaPct: number;
  filterText: string;
  summary: string;
  totalFieldsChanged: number;
  affectedFiles: BatchAffectedFile[];
}

export interface BatchMacroOption {
  kind: BatchMacroKind;
  label: string;
  filterPlaceholder: string;
  description: string;
}

export const BATCH_MACRO_OPTIONS: readonly BatchMacroOption[] = [
  {
    kind: "scale_goods_prices",
    label: "Scale Commodity Reference Prices",
    filterPlaceholder: "class/stowage/id filter (optional, e.g. raw or ore)",
    description: "Scales reference_major across market/goods.json rows.",
  },
  {
    kind: "scale_unit_armor",
    label: "Scale Unit Facet Armor & Internals",
    filterPlaceholder: "unit class/id filter (optional, e.g. tank or ship)",
    description: "Scales section armor/armor_max facets across units/*.json packs.",
  },
  {
    kind: "scale_weapon_cycle_heat",
    label: "Scale Weapon Cycle Time & Heat",
    filterPlaceholder: "weapon id/label filter (optional, e.g. cannon)",
    description: "Scales cycle_ms and heat_per_shot across weapons/*.json entries.",
  },
  {
    kind: "scale_vendor_spreads",
    label: "Scale Port Vendor Ask/Bid Prices",
    filterPlaceholder: "commodity id filter (optional, e.g. water)",
    description: "Scales vendor asks & bids price_major across lane/*.json ports.",
  },
  {
    kind: "scale_recipe_work_units",
    label: "Scale Industry Recipe Work Units",
    filterPlaceholder: "recipe id/label filter (optional, e.g. alloy)",
    description: "Scales work_units across recipe & hardware_recipe entries.",
  },
  {
    kind: "scale_ship_payload_drive",
    label: "Scale Ship Cargo Hold & Drive Thrust",
    filterPlaceholder: "ship class/id filter (optional, e.g. hauler or corvette)",
    description:
      "Scales cargo bay mass/volume and flip-drive accel_mg while keeping payload_ceiling_kg above stowage + crew rail.",
  },
];

function isRecord(v: unknown): v is Record<string, unknown> {
  return Boolean(v) && typeof v === "object" && !Array.isArray(v);
}

function isFiniteNumber(v: unknown): v is number {
  return typeof v === "number" && Number.isFinite(v);
}

function scaleInt(value: number, deltaPct: number, minVal = 1, maxVal?: number): number {
  const scaled = Math.round(value * (1 + deltaPct / 100));
  const floored = Math.max(minVal, scaled);
  return maxVal !== undefined ? Math.min(maxVal, floored) : floored;
}

function matchesFilter(filterLower: string, ...haystacks: Array<string | undefined>): boolean {
  if (!filterLower) return true;
  return haystacks.some((h) => Boolean(h && h.toLowerCase().includes(filterLower)));
}

function applyMacroToSingleDoc(
  doc: JsonValue,
  spec: BatchMacroSpec,
): { changed: number; samples: string[]; nextDoc: JsonValue } {
  if (!isRecord(doc) || !Number.isFinite(spec.deltaPct) || spec.deltaPct === 0) {
    return { changed: 0, samples: [], nextDoc: doc };
  }

  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const filterLower = spec.filterText.trim().toLowerCase();
  const samples: string[] = [];
  let changed = 0;

  const pushSample = (line: string) => {
    changed++;
    if (samples.length < 8) samples.push(line);
  };

  if (spec.kind === "scale_goods_prices" && Array.isArray(clone.goods)) {
    for (const raw of clone.goods) {
      if (!isRecord(raw) || !isFiniteNumber(raw.reference_major)) continue;
      const id = String(raw.id ?? "");
      const label = String(raw.label ?? "");
      const cls = String(raw.class ?? "");
      const stow = String(raw.stowage ?? "");
      if (!matchesFilter(filterLower, id, label, cls, stow)) continue;
      const before = raw.reference_major;
      const after = scaleInt(before, spec.deltaPct, 1);
      if (after !== before) {
        raw.reference_major = after;
        pushSample(`${id}: ${before} -> ${after} cr`);
      }
    }
  } else if (spec.kind === "scale_unit_armor" && isRecord(clone.entries)) {
    for (const [entryId, rawEntry] of Object.entries(clone.entries)) {
      if (!isRecord(rawEntry) || rawEntry.kind !== "unit" || !isRecord(rawEntry.def)) continue;
      const def = rawEntry.def;
      const cls = String(def.class ?? "");
      const label = String(def.label ?? "");
      if (!matchesFilter(filterLower, entryId, label, cls)) continue;
      const sections = Array.isArray(def.sections) ? def.sections : [];
      for (const sec of sections) {
        if (!isRecord(sec)) continue;
        const secId = String(sec.id ?? "section");
        if (isFiniteNumber(sec.internals)) {
          const before = sec.internals;
          const after = scaleInt(before, spec.deltaPct, 1);
          if (after !== before) {
            sec.internals = after;
            pushSample(`${entryId}.${secId}.internals: ${before} -> ${after}`);
          }
        }
        if (Array.isArray(sec.facets)) {
          for (const fac of sec.facets) {
            if (!isRecord(fac)) continue;
            const fId = String(fac.id ?? "facet");
            if (isFiniteNumber(fac.armor)) {
              const before = fac.armor;
              const after = scaleInt(before, spec.deltaPct, 1);
              if (after !== before) {
                fac.armor = after;
                if (isFiniteNumber(fac.armor_max)) fac.armor_max = after;
                pushSample(`${entryId}.${secId}.${fId}: ${before} -> ${after}`);
              }
            } else if (isFiniteNumber(fac.armor_max)) {
              const before = fac.armor_max;
              const after = scaleInt(before, spec.deltaPct, 1);
              if (after !== before) {
                fac.armor_max = after;
                pushSample(`${entryId}.${secId}.${fId}: ${before} -> ${after}`);
              }
            }
          }
        }
      }
    }
  } else if (spec.kind === "scale_weapon_cycle_heat" && isRecord(clone.entries)) {
    for (const [entryId, rawEntry] of Object.entries(clone.entries)) {
      if (!isRecord(rawEntry) || rawEntry.kind !== "weapon" || !isRecord(rawEntry.def)) continue;
      const def = rawEntry.def;
      const label = String(def.label ?? "");
      if (!matchesFilter(filterLower, entryId, label)) continue;
      if (isFiniteNumber(def.cycle_ms)) {
        const before = def.cycle_ms;
        // Doc 49 CC.2 floor: ground weapon cycle_ms must stay within 5,000..3,600,000 ms
        const after = scaleInt(before, spec.deltaPct, 5_000, 3_600_000);
        if (after !== before) {
          def.cycle_ms = after;
          pushSample(`${entryId}.cycle_ms: ${before} -> ${after}`);
        }
      }
      if (isFiniteNumber(def.heat_per_shot)) {
        const before = def.heat_per_shot;
        const after = scaleInt(before, spec.deltaPct, 0, 100_000);
        if (after !== before) {
          def.heat_per_shot = after;
          pushSample(`${entryId}.heat_per_shot: ${before} -> ${after}`);
        }
      }
    }
  } else if (spec.kind === "scale_vendor_spreads" && isRecord(clone.entries)) {
    for (const [entryId, rawEntry] of Object.entries(clone.entries)) {
      if (!isRecord(rawEntry) || rawEntry.kind !== "port" || !isRecord(rawEntry.def)) continue;
      const vendors = Array.isArray(rawEntry.def.vendors) ? rawEntry.def.vendors : [];
      for (const v of vendors) {
        if (!isRecord(v)) continue;
        const scaledRows: Array<{
          side: "asks" | "bids";
          good: string;
          before: number;
          row: Record<string, unknown>;
        }> = [];
        const maxBidByGood = new Map<string, number>();

        for (const side of ["asks", "bids"] as const) {
          const list = Array.isArray(v[side]) ? (v[side] as unknown[]) : [];
          for (const row of list) {
            if (!isRecord(row) || !isFiniteNumber(row.price_major)) continue;
            const good = String(row.good ?? "");
            if (!matchesFilter(filterLower, good, entryId)) continue;
            const before = row.price_major;
            const after = scaleInt(before, spec.deltaPct, 1);
            row.price_major = after;
            scaledRows.push({ side, good, before, row });
            if (side === "bids" && good) {
              const prevMax = maxBidByGood.get(good) ?? 0;
              if (after > prevMax) maxBidByGood.set(good, after);
            }
          }
        }

        // Preserve strict non-inverted spread (bid < ask) so sharp downward scaling never creates arbitrage loops
        for (const item of scaledRows) {
          if (item.side === "asks" && item.good) {
            const maxBid = maxBidByGood.get(item.good);
            if (maxBid !== undefined && typeof item.row.price_major === "number" && item.row.price_major <= maxBid) {
              item.row.price_major = maxBid + 1;
            }
          }
          const finalPrice = item.row.price_major;
          if (typeof finalPrice === "number" && finalPrice !== item.before) {
            pushSample(`${entryId} ${item.side} ${item.good}: ${item.before} -> ${finalPrice} cr`);
          }
        }
      }
    }
  } else if (spec.kind === "scale_recipe_work_units" && isRecord(clone.entries)) {
    for (const [entryId, rawEntry] of Object.entries(clone.entries)) {
      if (!isRecord(rawEntry) || !isRecord(rawEntry.def)) continue;
      const kind = String(rawEntry.kind ?? "");
      if (kind !== "recipe" && kind !== "hardware_recipe") continue;
      const def = rawEntry.def;
      const label = String(def.label ?? "");
      if (!matchesFilter(filterLower, entryId, label)) continue;
      if (isFiniteNumber(def.work_units)) {
        const before = def.work_units;
        const after = scaleInt(before, spec.deltaPct, 1);
        if (after !== before) {
          def.work_units = after;
          pushSample(`${entryId}.work_units: ${before} -> ${after}`);
        }
      } else if (Array.isArray(def.work_units)) {
        let prevTier = 1;
        const nextArr = (def.work_units as unknown[]).map((u) => {
          if (!isFiniteNumber(u)) return u;
          const scaled = Math.max(prevTier, scaleInt(u, spec.deltaPct, 1));
          prevTier = scaled;
          return scaled;
        });
        if (JSON.stringify(nextArr) !== JSON.stringify(def.work_units)) {
          const beforeStr = (def.work_units as unknown[]).join("/");
          def.work_units = nextArr;
          pushSample(`${entryId}.work_units: [${beforeStr}] -> [${nextArr.join("/")}]`);
        }
      }
    }
  } else if (spec.kind === "scale_ship_payload_drive" && isRecord(clone.entries)) {
    for (const [entryId, rawEntry] of Object.entries(clone.entries)) {
      if (!isRecord(rawEntry) || rawEntry.kind !== "unit" || !isRecord(rawEntry.def)) continue;
      const def = rawEntry.def;
      const log = isRecord(def.logistics) ? def.logistics : null;
      if (!log) continue;
      const cls = String(def.class ?? "");
      const label = String(def.label ?? "");
      if (!matchesFilter(filterLower, entryId, label, cls)) continue;

      const stow = isRecord(log.stowage) ? log.stowage : null;
      if (stow) {
        for (const [bayKey, rawBay] of Object.entries(stow)) {
          if (!isRecord(rawBay) || !isRecord(rawBay.limits)) continue;
          const accepts = Array.isArray(rawBay.accepts)
            ? rawBay.accepts.filter((a): a is string => typeof a === "string")
            : [];
          const isUtilityBay =
            bayKey === "propellant" ||
            bayKey === "provisions" ||
            (accepts.length > 0 &&
              accepts.every((a) => a === "stow.propellant" || a === "stow.provisions"));
          const isCargoBay =
            bayKey === "cargo" ||
            (!isUtilityBay &&
              accepts.some(
                (a) =>
                  a === "stow.bulk" ||
                  a === "stow.general" ||
                  a === "stow.ore" ||
                  a === "stow.cargo" ||
                  a === "stow.container",
              ));
          if (!isCargoBay) continue;
          const cargoLimits = rawBay.limits;
          if (isFiniteNumber(cargoLimits["si.mass_kg"])) {
            const before = cargoLimits["si.mass_kg"];
            const after = scaleInt(before, spec.deltaPct, 1_000);
            if (after !== before) {
              cargoLimits["si.mass_kg"] = after;
              pushSample(`${entryId}.${bayKey}.mass_kg: ${before} -> ${after}`);
            }
          }
          if (isFiniteNumber(cargoLimits["si.volume_l"])) {
            const before = cargoLimits["si.volume_l"];
            const after = scaleInt(before, spec.deltaPct, 1_000);
            if (after !== before) {
              cargoLimits["si.volume_l"] = after;
              pushSample(`${entryId}.${bayKey}.volume_l: ${before} -> ${after}`);
            }
          }
        }
      }

      const flip = isRecord(log.drive) && isRecord(log.drive.law) && isRecord(log.drive.law.flip)
        ? log.drive.law.flip
        : null;
      if (flip && isFiniteNumber(flip.accel_mg)) {
        const before = flip.accel_mg;
        const after = scaleInt(before, spec.deltaPct, 50);
        if (after !== before) {
          flip.accel_mg = after;
          pushSample(`${entryId}.flip.accel_mg: ${before} -> ${after}`);
        }
      }

      // Preserve Doc 18 §4.2 rail invariant: payload_ceiling_kg >= stowage + berths * occupant_allowance_kg
      if (stow && isFiniteNumber(log.payload_ceiling_kg)) {
        let totalStowKg = 0;
        for (const rawBay of Object.values(stow)) {
          const lim = isRecord(rawBay) && isRecord(rawBay.limits) ? rawBay.limits : null;
          if (lim && typeof lim["si.mass_kg"] === "number") {
            totalStowKg += Math.max(0, lim["si.mass_kg"]);
          }
        }
        const berths = typeof log.berths === "number" ? Math.max(0, log.berths) : 0;
        const occ = typeof log.occupant_allowance_kg === "number" ? Math.max(0, log.occupant_allowance_kg) : 100;
        const floorKg = totalStowKg + berths * occ;
        if (log.payload_ceiling_kg < floorKg) {
          const beforeRail = log.payload_ceiling_kg;
          const nextRail = Math.ceil(floorKg / 1000) * 1000;
          log.payload_ceiling_kg = nextRail;
          pushSample(`${entryId}.payload_ceiling_kg: ${beforeRail} -> ${nextRail}`);
        }
      }
    }
  }

  return { changed, samples, nextDoc: changed > 0 ? (clone as JsonValue) : doc };
}

/** Run a non-mutating dry-run batch rebalance preview across all staged workspace files. */
export function previewBatchMacro(
  stagedFiles: readonly Pick<StagedWorkspaceFile, "id" | "repoPath" | "currentDoc">[],
  spec: BatchMacroSpec,
): BatchMacroPreview {
  const affectedFiles: BatchAffectedFile[] = [];
  let totalFieldsChanged = 0;

  for (const file of stagedFiles) {
    const res = applyMacroToSingleDoc(file.currentDoc, spec);
    if (res.changed > 0) {
      totalFieldsChanged += res.changed;
      affectedFiles.push({
        id: file.id,
        repoPath: file.repoPath,
        changesCount: res.changed,
        sampleChanges: res.samples,
        nextDoc: res.nextDoc,
      });
    }
  }

  const sign = spec.deltaPct >= 0 ? "+" : "";
  const opt = BATCH_MACRO_OPTIONS.find((o) => o.kind === spec.kind);
  const filterNote = spec.filterText.trim() ? ` [filter: "${spec.filterText.trim()}"]` : "";
  const summary =
    affectedFiles.length > 0
      ? `${opt?.label ?? spec.kind} (${sign}${spec.deltaPct}%${filterNote}): ${totalFieldsChanged} field(s) across ${affectedFiles.length} staged file(s).`
      : `No staged files matched ${opt?.label ?? spec.kind} (${sign}${spec.deltaPct}%${filterNote}).`;

  return {
    kind: spec.kind,
    deltaPct: spec.deltaPct,
    filterText: spec.filterText,
    summary,
    totalFieldsChanged,
    affectedFiles,
  };
}
