// Multi-File Batch Rebalance Macro Runner & Dry-Run Previewer for Content Studio
// Workspace PR staging (Content Studio PR 22).
import type { JsonValue } from "../proto";
import type { CatalogData } from "./store";
import type { StagedWorkspaceFile } from "./workspace-pr";
import {
  analyzeWorkspaceQualityRollup,
  healWorkspaceStagedPacks,
  type WorkspaceQualityDomain,
  type WorkspaceQualityFileInput,
  type WorkspaceQualityGrade,
} from "./workspace-quality-rollup";

export type BatchMacroKind =
  | "scale_goods_prices"
  | "scale_unit_armor"
  | "scale_weapon_cycle_heat"
  | "scale_vendor_spreads"
  | "scale_recipe_work_units"
  | "scale_ship_payload_drive"
  | "scale_ammo_damage_load"
  | "scale_sensor_range"
  | "scale_space_mount_damage_range"
  | "scale_port_mill_throughput"
  | "scale_passenger_fares"
  | "scale_port_org_capital";

export const BATCH_DELTA_PRESETS: readonly number[] = [-25, -10, 10, 25, 50];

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
  {
    kind: "scale_ammo_damage_load",
    label: "Scale Ammunition Damage & Load Size",
    filterPlaceholder: "ammo id/label/class filter (optional, e.g. ap or 105)",
    description: "Scales damage and count_per_load across ammunition/*.json entries.",
  },
  {
    kind: "scale_sensor_range",
    label: "Scale Sensor Range & Classification",
    filterPlaceholder: "sensor id/label filter (optional, e.g. thermal or visual)",
    description:
      "Scales max_range_cells, share_range_cells (clamped to max range), and classify_after_ms across sensors/*.json.",
  },
  {
    kind: "scale_space_mount_damage_range",
    label: "Scale Space Mount Damage & Range",
    filterPlaceholder: "mount id/label/family filter (optional, e.g. laser or spinal)",
    description:
      "Scales tubes, laser, spinal, and point-defense damage, range, and envelope parameters across space/mounts.json.",
  },
  {
    kind: "scale_port_mill_throughput",
    label: "Scale Port Mill Daily Throughput",
    filterPlaceholder: "ore/product/org/port filter (optional, e.g. ice_ore or metals)",
    description:
      "Scales vendor mill per_ic_day_t and batch_t across lane/*.json ports while keeping batch_t <= per_ic_day_t.",
  },
  {
    kind: "scale_passenger_fares",
    label: "Scale Passenger Fares & Budgets",
    filterPlaceholder: "passenger/origin/destination filter (optional, e.g. ceres or stickney)",
    description:
      "Scales opening_fare_minor, max_fare_minor, and funding_minor across passengers/*.json while preserving opening <= max <= funding.",
  },
  {
    kind: "scale_port_org_capital",
    label: "Scale Port Organization Capital",
    filterPlaceholder: "org/faction/venue filter (optional, e.g. freeport or republic)",
    description:
      "Scales orgs[].capital_major across lane/*.json ports while preserving positive operating capital.",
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
  } else if (spec.kind === "scale_ammo_damage_load" && isRecord(clone.entries)) {
    for (const [entryId, rawEntry] of Object.entries(clone.entries)) {
      if (!isRecord(rawEntry) || rawEntry.kind !== "ammunition" || !isRecord(rawEntry.def)) continue;
      const def = rawEntry.def;
      if (!matchesFilter(filterLower, entryId, String(def.label ?? ""), String(def.penetration_class ?? ""))) {
        continue;
      }
      if (isFiniteNumber(def.damage)) {
        const before = def.damage;
        const after = scaleInt(before, spec.deltaPct, 1);
        if (after !== before) {
          def.damage = after;
          pushSample(`${entryId}.damage: ${before} -> ${after}`);
        }
      }
      if (isFiniteNumber(def.count_per_load)) {
        const before = def.count_per_load;
        const after = scaleInt(before, spec.deltaPct, 1);
        if (after !== before) {
          def.count_per_load = after;
          pushSample(`${entryId}.count_per_load: ${before} -> ${after}`);
        }
      }
    }
  } else if (spec.kind === "scale_sensor_range" && isRecord(clone.entries)) {
    for (const [entryId, rawEntry] of Object.entries(clone.entries)) {
      if (!isRecord(rawEntry) || rawEntry.kind !== "sensor" || !isRecord(rawEntry.def)) continue;
      const def = rawEntry.def;
      if (!matchesFilter(filterLower, entryId, String(def.label ?? ""))) continue;
      let maxRangeCap = 500;
      if (isFiniteNumber(def.max_range_cells)) {
        const before = def.max_range_cells;
        const after = scaleInt(before, spec.deltaPct, 1, 500);
        maxRangeCap = after;
        if (after !== before) {
          def.max_range_cells = after;
          pushSample(`${entryId}.max_range_cells: ${before} -> ${after}`);
        }
      }
      if (isFiniteNumber(def.share_range_cells)) {
        const before = def.share_range_cells;
        const after = scaleInt(before, spec.deltaPct, 1, maxRangeCap);
        if (after !== before) {
          def.share_range_cells = after;
          pushSample(`${entryId}.share_range_cells: ${before} -> ${after}`);
        }
      }
      if (isFiniteNumber(def.classify_after_ms)) {
        const before = def.classify_after_ms;
        const after = scaleInt(before, spec.deltaPct, 100, 60_000);
        if (after !== before) {
          def.classify_after_ms = after;
          pushSample(`${entryId}.classify_after_ms: ${before} -> ${after}`);
        }
      }
    }
  } else if (spec.kind === "scale_space_mount_damage_range" && isRecord(clone.entries)) {
    for (const [entryId, rawEntry] of Object.entries(clone.entries)) {
      if (!isRecord(rawEntry) || rawEntry.kind !== "space_mount" || !isRecord(rawEntry.def)) continue;
      const def = rawEntry.def;
      const fam = isRecord(def.family) ? def.family : null;
      if (!fam) continue;
      const famKeys = Object.keys(fam);
      if (!matchesFilter(filterLower, entryId, String(def.label ?? ""), ...famKeys)) continue;

      if (isRecord(fam.tubes)) {
        if (isFiniteNumber(fam.tubes.warhead_damage)) {
          const before = fam.tubes.warhead_damage;
          const after = scaleInt(before, spec.deltaPct, 1, 100_000);
          if (after !== before) {
            fam.tubes.warhead_damage = after;
            pushSample(`${entryId}.warhead_damage: ${before} -> ${after}`);
          }
        }
        if (isFiniteNumber(fam.tubes.dv_mps)) {
          const before = fam.tubes.dv_mps;
          const after = scaleInt(before, spec.deltaPct, 100, 100_000);
          if (after !== before) {
            fam.tubes.dv_mps = after;
            pushSample(`${entryId}.dv_mps: ${before} -> ${after}`);
          }
        }
      }
      if (isRecord(fam.laser)) {
        if (isFiniteNumber(fam.laser.base_damage)) {
          const before = fam.laser.base_damage;
          const after = scaleInt(before, spec.deltaPct, 1, 100_000);
          if (after !== before) {
            fam.laser.base_damage = after;
            pushSample(`${entryId}.base_damage: ${before} -> ${after}`);
          }
        }
        let rangeCap: number | undefined;
        if (isFiniteNumber(fam.laser.max_range_m)) {
          const before = fam.laser.max_range_m;
          const after = scaleInt(before, spec.deltaPct, 1_000, 2_000_000);
          rangeCap = after;
          if (after !== before) {
            fam.laser.max_range_m = after;
            pushSample(`${entryId}.max_range_m: ${before} -> ${after}`);
          }
        }
        if (isFiniteNumber(fam.laser.falloff_half_m)) {
          const before = fam.laser.falloff_half_m;
          const after = scaleInt(before, spec.deltaPct, 1_000, rangeCap ?? 2_000_000);
          if (after !== before) {
            fam.laser.falloff_half_m = after;
            pushSample(`${entryId}.falloff_half_m: ${before} -> ${after}`);
          }
        }
        if (isFiniteNumber(fam.laser.defence_range_m)) {
          const before = fam.laser.defence_range_m;
          const after = scaleInt(before, spec.deltaPct, 1_000, rangeCap ?? 2_000_000);
          if (after !== before) {
            fam.laser.defence_range_m = after;
            pushSample(`${entryId}.defence_range_m: ${before} -> ${after}`);
          }
        }
      }
      if (isRecord(fam.spinal)) {
        if (isFiniteNumber(fam.spinal.round_damage)) {
          const before = fam.spinal.round_damage;
          const after = scaleInt(before, spec.deltaPct, 1, 100_000);
          if (after !== before) {
            fam.spinal.round_damage = after;
            pushSample(`${entryId}.round_damage: ${before} -> ${after}`);
          }
        }
        if (isFiniteNumber(fam.spinal.max_range_m)) {
          const before = fam.spinal.max_range_m;
          const after = scaleInt(before, spec.deltaPct, 1_000, 2_000_000);
          if (after !== before) {
            fam.spinal.max_range_m = after;
            pushSample(`${entryId}.max_range_m: ${before} -> ${after}`);
          }
        }
      }
      if (isRecord(fam.point_defence)) {
        if (isFiniteNumber(fam.point_defence.envelope_m)) {
          const before = fam.point_defence.envelope_m;
          const after = scaleInt(before, spec.deltaPct, 500, 2_000_000);
          if (after !== before) {
            fam.point_defence.envelope_m = after;
            pushSample(`${entryId}.envelope_m: ${before} -> ${after}`);
          }
        }
        if (isFiniteNumber(fam.point_defence.burst_rounds)) {
          const before = fam.point_defence.burst_rounds;
          const after = scaleInt(before, spec.deltaPct, 1, 10_000);
          if (after !== before) {
            fam.point_defence.burst_rounds = after;
            pushSample(`${entryId}.burst_rounds: ${before} -> ${after}`);
          }
        }
      }
    }
  } else if (spec.kind === "scale_port_mill_throughput" && isRecord(clone.entries)) {
    for (const [entryId, rawEntry] of Object.entries(clone.entries)) {
      if (!isRecord(rawEntry) || rawEntry.kind !== "port" || !isRecord(rawEntry.def)) continue;
      const vendors = Array.isArray(rawEntry.def.vendors) ? rawEntry.def.vendors : [];
      for (const v of vendors) {
        if (!isRecord(v)) continue;
        const org = String(v.org ?? "");
        const mills = Array.isArray(v.mill) ? v.mill : [];
        for (const m of mills) {
          if (!isRecord(m)) continue;
          const ore = String(m.ore ?? "");
          const into = String(m.into ?? "");
          if (!matchesFilter(filterLower, ore, into, org, entryId)) continue;
          let dailyCap: number | undefined;
          if (isFiniteNumber(m.per_ic_day_t)) {
            const before = m.per_ic_day_t;
            const after = scaleInt(before, spec.deltaPct, 1);
            dailyCap = after;
            if (after !== before) {
              m.per_ic_day_t = after;
              pushSample(`${entryId} ${ore}->${into} per_ic_day_t: ${before} -> ${after}`);
            }
          }
          if (isFiniteNumber(m.batch_t)) {
            const before = m.batch_t;
            const after = scaleInt(before, spec.deltaPct, 1, dailyCap);
            if (after !== before) {
              m.batch_t = after;
              pushSample(`${entryId} ${ore}->${into} batch_t: ${before} -> ${after}`);
            }
          }
        }
      }
    }
  } else if (spec.kind === "scale_passenger_fares" && isRecord(clone.entries)) {
    for (const [entryId, rawEntry] of Object.entries(clone.entries)) {
      if (!isRecord(rawEntry) || rawEntry.kind !== "passenger" || !isRecord(rawEntry.def)) continue;
      const def = rawEntry.def;
      if (
        !matchesFilter(
          filterLower,
          entryId,
          String(def.npc ?? ""),
          String(def.origin ?? ""),
          String(def.destination ?? ""),
        )
      ) {
        continue;
      }
      let minMax = 1;
      if (isFiniteNumber(def.opening_fare_minor)) {
        const before = def.opening_fare_minor;
        const after = scaleInt(before, spec.deltaPct, 1);
        minMax = after;
        if (after !== before) {
          def.opening_fare_minor = after;
          pushSample(`${entryId}.opening_fare_minor: ${before} -> ${after}`);
        }
      }
      let minFunding = minMax;
      if (isFiniteNumber(def.max_fare_minor)) {
        const before = def.max_fare_minor;
        const after = scaleInt(before, spec.deltaPct, minMax);
        minFunding = after;
        if (after !== before) {
          def.max_fare_minor = after;
          pushSample(`${entryId}.max_fare_minor: ${before} -> ${after}`);
        }
      }
      if (isFiniteNumber(def.funding_minor)) {
        const before = def.funding_minor;
        const after = scaleInt(before, spec.deltaPct, minFunding);
        if (after !== before) {
          def.funding_minor = after;
          pushSample(`${entryId}.funding_minor: ${before} -> ${after}`);
        }
      }
      if (isFiniteNumber(def.fare_minor)) {
        const before = def.fare_minor;
        const after = scaleInt(before, spec.deltaPct, 1);
        if (after !== before) {
          def.fare_minor = after;
          pushSample(`${entryId}.fare_minor: ${before} -> ${after}`);
        }
      }
    }
  } else if (spec.kind === "scale_port_org_capital" && isRecord(clone.entries)) {
    for (const [entryId, rawEntry] of Object.entries(clone.entries)) {
      if (!isRecord(rawEntry) || rawEntry.kind !== "port" || !isRecord(rawEntry.def)) continue;
      const venue = String(rawEntry.def.venue ?? "");
      const orgs = Array.isArray(rawEntry.def.orgs) ? rawEntry.def.orgs : [];
      for (const org of orgs) {
        if (!isRecord(org) || !isFiniteNumber(org.capital_major)) continue;
        const orgId = String(org.id ?? "");
        const orgName = String(org.name ?? "");
        const faction = String(org.faction ?? "");
        if (!matchesFilter(filterLower, entryId, venue, orgId, orgName, faction)) {
          continue;
        }
        const before = org.capital_major;
        const after = scaleInt(before, spec.deltaPct, 1);
        if (after !== before) {
          org.capital_major = after;
          pushSample(`${entryId} ${orgId}.capital_major: ${before} -> ${after} cr`);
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

/** Format a copyable Markdown changelog summary for a batch rebalance preview. */
export function formatBatchPreviewSummary(preview: BatchMacroPreview): string {
  const lines = [`### Batch Rebalance Preview`, `- ${preview.summary}`];
  for (const af of preview.affectedFiles) {
    lines.push(
      `- \`${af.repoPath}\` (${af.changesCount} change${af.changesCount === 1 ? "" : "s"}): ${af.sampleChanges.join("; ")}`,
    );
  }
  return `${lines.join("\n")}\n`;
}

export type BatchBundlePresetId =
  | "high_lethality_pass"
  | "durable_brawler_pass"
  | "economic_boom_pass"
  | "industrial_austerity_pass";

export interface BatchBundleStepSpec {
  kind: BatchMacroKind;
  deltaPct: number;
}

export interface BatchBundlePreset {
  id: BatchBundlePresetId;
  label: string;
  description: string;
  steps: readonly BatchBundleStepSpec[];
}

export const BATCH_BUNDLE_PRESETS: readonly BatchBundlePreset[] = [
  {
    id: "high_lethality_pass",
    label: "High-Lethality Combat Pass",
    description: "Armor -15%, ammo damage +15%, space mounts +10%.",
    steps: [
      { kind: "scale_unit_armor", deltaPct: -15 },
      { kind: "scale_ammo_damage_load", deltaPct: 15 },
      { kind: "scale_space_mount_damage_range", deltaPct: 10 },
    ],
  },
  {
    id: "durable_brawler_pass",
    label: "Durable Brawler Pass",
    description: "Armor +20%, weapon cycle & heat +10%.",
    steps: [
      { kind: "scale_unit_armor", deltaPct: 20 },
      { kind: "scale_weapon_cycle_heat", deltaPct: 10 },
    ],
  },
  {
    id: "economic_boom_pass",
    label: "Economic Boom Pass",
    description: "Goods +15%, vendor spreads +15%, port capital +20%, fares +10%.",
    steps: [
      { kind: "scale_goods_prices", deltaPct: 15 },
      { kind: "scale_vendor_spreads", deltaPct: 15 },
      { kind: "scale_port_org_capital", deltaPct: 20 },
      { kind: "scale_passenger_fares", deltaPct: 10 },
    ],
  },
  {
    id: "industrial_austerity_pass",
    label: "Industrial Austerity Pass",
    description: "Goods -10%, recipe work units +15%, mill throughput -10%.",
    steps: [
      { kind: "scale_goods_prices", deltaPct: -10 },
      { kind: "scale_recipe_work_units", deltaPct: 15 },
      { kind: "scale_port_mill_throughput", deltaPct: -10 },
    ],
  },
];

export interface BatchBundleStepReport {
  stepIndex: number;
  kind: BatchMacroKind;
  deltaPct: number;
  affectedFileCount: number;
  fieldsChanged: number;
}

export interface BatchBundleGuardrail {
  severity: "error" | "warning";
  code: string;
  message: string;
}

export type BatchBundleSafetyGrade = "safe" | "caution" | "noop" | "blocked";

export interface BatchBundlePreview {
  bundleId: string;
  label: string;
  filterText: string;
  steps: BatchBundleStepReport[];
  affectedFiles: BatchAffectedFile[];
  totalFieldsChanged: number;
  activeStepCount: number;
  maxFileChanges: number;
  guardrails: BatchBundleGuardrail[];
  safetyGrade: BatchBundleSafetyGrade;
  summary: string;
}

/**
 * Chain a curated multi-macro rebalance bundle across staged workspace files
 * without mutating input documents, and evaluate safety guardrails.
 */
export function previewBatchBundle(
  stagedFiles: readonly Pick<StagedWorkspaceFile, "id" | "repoPath" | "currentDoc">[],
  bundleId: BatchBundlePresetId | string,
  filterText = "",
): BatchBundlePreview {
  const preset =
    BATCH_BUNDLE_PRESETS.find((b) => b.id === bundleId) ?? BATCH_BUNDLE_PRESETS[0]!;
  return previewBatchStepSequence(stagedFiles, preset.id, preset.label, preset.steps, filterText);
}

export function previewBatchStepSequence(
  stagedFiles: readonly Pick<StagedWorkspaceFile, "id" | "repoPath" | "currentDoc">[],
  bundleId: string,
  label: string,
  steps: readonly BatchBundleStepSpec[],
  filterText = "",
): BatchBundlePreview {
  const working = stagedFiles.map((f) => ({
    id: f.id,
    repoPath: f.repoPath,
    currentDoc: f.currentDoc,
    changesCount: 0,
    sampleChanges: [] as string[],
  }));
  const byId = new Map(working.map((w) => [w.id, w]));

  const stepReports: BatchBundleStepReport[] = [];
  let activeStepCount = 0;

  for (let si = 0; si < steps.length; si++) {
    const step = steps[si]!;
    const sub = previewBatchMacro(working, {
      kind: step.kind,
      deltaPct: step.deltaPct,
      filterText,
    });
    if (sub.totalFieldsChanged > 0) activeStepCount++;
    stepReports.push({
      stepIndex: si,
      kind: step.kind,
      deltaPct: step.deltaPct,
      affectedFileCount: sub.affectedFiles.length,
      fieldsChanged: sub.totalFieldsChanged,
    });
    for (const af of sub.affectedFiles) {
      const target = byId.get(af.id);
      if (!target) continue;
      target.currentDoc = af.nextDoc;
      target.changesCount += af.changesCount;
      for (const s of af.sampleChanges) {
        if (target.sampleChanges.length < 8) target.sampleChanges.push(s);
      }
    }
  }

  const affectedFiles: BatchAffectedFile[] = [];
  let totalFieldsChanged = 0;
  let maxFileChanges = 0;
  let maxFilePath = "";
  for (const w of working) {
    if (w.changesCount > 0) {
      totalFieldsChanged += w.changesCount;
      if (w.changesCount > maxFileChanges) {
        maxFileChanges = w.changesCount;
        maxFilePath = w.repoPath;
      }
      affectedFiles.push({
        id: w.id,
        repoPath: w.repoPath,
        changesCount: w.changesCount,
        sampleChanges: w.sampleChanges,
        nextDoc: w.currentDoc,
      });
    }
  }

  const guardrails: BatchBundleGuardrail[] = [];
  if (affectedFiles.length === 0) {
    guardrails.push({
      severity: "warning",
      code: "EMPTY_BUNDLE_NOOP",
      message: "Bundle matched 0 staged files; stage target packs before applying.",
    });
  } else {
    if (activeStepCount < steps.length) {
      guardrails.push({
        severity: "warning",
        code: "PARTIAL_BUNDLE_COVERAGE",
        message: `Only ${activeStepCount}/${steps.length} bundle steps matched staged packs; companion packs may drift out of sync.`,
      });
    }
    if (maxFileChanges > 20) {
      guardrails.push({
        severity: "warning",
        code: "HIGH_SINGLE_FILE_CHURN",
        message: `File '${maxFilePath}' has ${maxFileChanges} field mutations in one pass; review diff carefully.`,
      });
    }
    const goodsStep = stepReports.find((s) => s.kind === "scale_goods_prices");
    const vendorStep = stepReports.find((s) => s.kind === "scale_vendor_spreads");
    if (
      goodsStep &&
      vendorStep &&
      (goodsStep.fieldsChanged > 0) !== (vendorStep.fieldsChanged > 0)
    ) {
      guardrails.push({
        severity: "warning",
        code: "ASYMMETRIC_ECONOMY_SHIFT",
        message:
          "Commodity reference prices and port vendor spreads moved asymmetrically; stage both market/goods.json and lane/*.json together.",
      });
    }
  }

  const safetyGrade: BatchBundleSafetyGrade = guardrails.some((g) => g.severity === "error")
    ? "blocked"
    : affectedFiles.length === 0
      ? "noop"
      : guardrails.length > 0
        ? "caution"
        : "safe";

  const summary = `${label}: ${totalFieldsChanged} field(s) across ${affectedFiles.length} file(s) (${activeStepCount}/${steps.length} steps active, ${safetyGrade}).`;

  return {
    bundleId,
    label,
    filterText,
    steps: stepReports,
    affectedFiles,
    totalFieldsChanged,
    activeStepCount,
    maxFileChanges,
    guardrails,
    safetyGrade,
    summary,
  };
}

// ---------------------------------------------------------------------------
// Batch Rebalance Dry-Run Quality Safety Guard & 1-Click Auto-Heal Regressions
// (Content Studio PR 224 — Engine #106)
// ---------------------------------------------------------------------------

export type BatchSafetyVerdict = "safe" | "caution" | "blocked";
export type BatchSafetyFileVerdict = "blocked" | "caution" | "safe" | "improved";

export interface BatchSafetyFileRow {
  id: string;
  repoPath: string;
  domain: WorkspaceQualityDomain;
  supported: boolean;
  scoreBefore: number;
  scoreAfter: number;
  scoreDelta: number;
  gradeBefore: WorkspaceQualityGrade;
  gradeAfter: WorkspaceQualityGrade;
  errorsBefore: number;
  errorsAfter: number;
  warningsBefore: number;
  warningsAfter: number;
  readyBefore: boolean;
  readyAfter: boolean;
  autoFixableAfter: number;
  verdict: BatchSafetyFileVerdict;
}

export interface BatchSafetyGuardReport {
  affectedFileCount: number;
  auditedAffectedCount: number;
  scoreBefore: number;
  scoreAfter: number;
  scoreDelta: number;
  gradeBefore: WorkspaceQualityGrade;
  gradeAfter: WorkspaceQualityGrade;
  errorsBefore: number;
  errorsAfter: number;
  newErrorsCount: number;
  warningsBefore: number;
  warningsAfter: number;
  newWarningsCount: number;
  blockedFileIds: string[];
  regressedFileIds: string[];
  improvedFileIds: string[];
  safetyVerdict: BatchSafetyVerdict;
  autoHealAvailable: boolean;
  rows: BatchSafetyFileRow[];
  summary: string;
}

export interface BatchApplyWithHealResult {
  finalUpdates: Array<{ id: string; repoPath: string; nextDoc: JsonValue }>;
  healedFileIds: string[];
  healActionsCount: number;
  resolvedRegressionsCount: number;
  safetyBeforeHeal: BatchSafetyGuardReport;
  safetyAfterHeal: BatchSafetyGuardReport;
  summary: string;
}

function cmpOrdinalSafety(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function fileVerdictRank(v: BatchSafetyFileVerdict): number {
  switch (v) {
    case "blocked":
      return 0;
    case "caution":
      return 1;
    case "safe":
      return 2;
    case "improved":
      return 3;
  }
}

/** The staged documents that a batch leaves alone. Its files may name their entries. */
function docsBesideBatch(
  stagedFiles: ReadonlyArray<Pick<StagedWorkspaceFile, "id" | "currentDoc">>,
  affectedFiles: ReadonlyArray<Pick<BatchAffectedFile, "id">>,
): JsonValue[] {
  const affectedIds = new Set(affectedFiles.map((f) => f.id));
  return stagedFiles.filter((f) => !affectedIds.has(f.id)).map((f) => f.currentDoc);
}

/**
 * Evaluate a dry-run batch rebalance macro or bundle preview across all 30 Content Studio
 * quality domains to detect newly introduced errors, blocked release gates, or score regressions
 * before applying edits to the workspace.
 */
export function evaluateBatchSafetyGuard(
  stagedFiles: ReadonlyArray<Pick<StagedWorkspaceFile, "id" | "repoPath" | "currentDoc">>,
  affectedFiles: ReadonlyArray<Pick<BatchAffectedFile, "id" | "repoPath" | "nextDoc">>,
  catalog: CatalogData | null = null,
): BatchSafetyGuardReport {
  if (affectedFiles.length === 0) {
    return {
      affectedFileCount: 0,
      auditedAffectedCount: 0,
      scoreBefore: 100,
      scoreAfter: 100,
      scoreDelta: 0,
      gradeBefore: "A",
      gradeAfter: "A",
      errorsBefore: 0,
      errorsAfter: 0,
      newErrorsCount: 0,
      warningsBefore: 0,
      warningsAfter: 0,
      newWarningsCount: 0,
      blockedFileIds: [],
      regressedFileIds: [],
      improvedFileIds: [],
      safetyVerdict: "safe",
      autoHealAvailable: false,
      rows: [],
      summary: "No files affected by batch macro.",
    };
  }

  const stagedById = new Map(stagedFiles.map((f) => [f.id, f]));
  const sortedAffected = [...affectedFiles].sort((a, b) => cmpOrdinalSafety(a.id, b.id));

  const beforeSlice: WorkspaceQualityFileInput[] = [];
  const afterSlice: WorkspaceQualityFileInput[] = [];
  for (const af of sortedAffected) {
    const existing = stagedById.get(af.id);
    const repoPath = existing?.repoPath || af.repoPath;
    beforeSlice.push({
      id: af.id,
      repoPath,
      currentDoc: existing ? existing.currentDoc : af.nextDoc,
    });
    afterSlice.push({
      id: af.id,
      repoPath,
      currentDoc: af.nextDoc,
    });
  }

  const besideDocs = docsBesideBatch(stagedFiles, affectedFiles);
  const beforeRollup = analyzeWorkspaceQualityRollup(beforeSlice, catalog, besideDocs);
  const afterRollup = analyzeWorkspaceQualityRollup(afterSlice, catalog, besideDocs);
  const beforeRowById = new Map(beforeRollup.rows.map((r) => [r.id, r]));
  const afterRowById = new Map(afterRollup.rows.map((r) => [r.id, r]));

  const rows: BatchSafetyFileRow[] = [];
  const blockedFileIds: string[] = [];
  const regressedFileIds: string[] = [];
  const improvedFileIds: string[] = [];

  for (const af of sortedAffected) {
    const bRow = beforeRowById.get(af.id);
    const aRow = afterRowById.get(af.id);
    if (!bRow || !aRow) continue;

    const scoreDelta = aRow.readinessScore - bRow.readinessScore;
    const errorDelta = aRow.errorCount - bRow.errorCount;
    const warningDelta = aRow.warningCount - bRow.warningCount;
    const becameBlocked = bRow.readyForRelease && !aRow.readyForRelease;
    const regressed =
      aRow.supported && (scoreDelta < 0 || errorDelta > 0 || becameBlocked);
    const improved =
      aRow.supported &&
      !regressed &&
      (scoreDelta > 0 ||
        errorDelta < 0 ||
        warningDelta < 0 ||
        (!bRow.readyForRelease && aRow.readyForRelease));

    const verdict: BatchSafetyFileVerdict =
      aRow.supported && (errorDelta > 0 || becameBlocked)
        ? "blocked"
        : regressed
          ? "caution"
          : improved
            ? "improved"
            : "safe";

    if (verdict === "blocked") {
      blockedFileIds.push(af.id);
      regressedFileIds.push(af.id);
    } else if (verdict === "caution") {
      regressedFileIds.push(af.id);
    } else if (verdict === "improved") {
      improvedFileIds.push(af.id);
    }

    rows.push({
      id: af.id,
      repoPath: aRow.repoPath,
      domain: aRow.domain,
      supported: aRow.supported,
      scoreBefore: bRow.readinessScore,
      scoreAfter: aRow.readinessScore,
      scoreDelta,
      gradeBefore: bRow.grade,
      gradeAfter: aRow.grade,
      errorsBefore: bRow.errorCount,
      errorsAfter: aRow.errorCount,
      warningsBefore: bRow.warningCount,
      warningsAfter: aRow.warningCount,
      readyBefore: bRow.readyForRelease,
      readyAfter: aRow.readyForRelease,
      autoFixableAfter: aRow.autoFixableCount,
      verdict,
    });
  }

  blockedFileIds.sort(cmpOrdinalSafety);
  regressedFileIds.sort(cmpOrdinalSafety);
  improvedFileIds.sort(cmpOrdinalSafety);
  rows.sort(
    (a, b) =>
      fileVerdictRank(a.verdict) - fileVerdictRank(b.verdict) ||
      a.scoreDelta - b.scoreDelta ||
      cmpOrdinalSafety(a.id, b.id),
  );

  const scoreDelta = afterRollup.overallScore - beforeRollup.overallScore;
  const newErrorsCount = Math.max(0, afterRollup.totalErrors - beforeRollup.totalErrors);
  const newWarningsCount = Math.max(0, afterRollup.totalWarnings - beforeRollup.totalWarnings);
  const safetyVerdict: BatchSafetyVerdict =
    blockedFileIds.length > 0 || newErrorsCount > 0
      ? "blocked"
      : regressedFileIds.length > 0 || newWarningsCount > 0 || scoreDelta < 0
        ? "caution"
        : "safe";
  const autoHealAvailable = afterRollup.healableFiles > 0;

  const summary =
    safetyVerdict === "blocked"
      ? `Blocked: batch macro introduces ${newErrorsCount} new error(s) across ${blockedFileIds.length} file(s) (Grade ${beforeRollup.overallGrade} ${beforeRollup.overallScore}% -> Grade ${afterRollup.overallGrade} ${afterRollup.overallScore}%).`
      : safetyVerdict === "caution"
        ? `Caution: batch macro reduces quality on ${regressedFileIds.length} file(s) (Grade ${beforeRollup.overallGrade} ${beforeRollup.overallScore}% -> Grade ${afterRollup.overallGrade} ${afterRollup.overallScore}%).`
        : `Safe: ${afterRollup.auditedFiles} affected pack(s) pass quality checks (Grade ${beforeRollup.overallGrade} ${beforeRollup.overallScore}% -> Grade ${afterRollup.overallGrade} ${afterRollup.overallScore}%).`;

  return {
    affectedFileCount: sortedAffected.length,
    auditedAffectedCount: afterRollup.auditedFiles,
    scoreBefore: beforeRollup.overallScore,
    scoreAfter: afterRollup.overallScore,
    scoreDelta,
    gradeBefore: beforeRollup.overallGrade,
    gradeAfter: afterRollup.overallGrade,
    errorsBefore: beforeRollup.totalErrors,
    errorsAfter: afterRollup.totalErrors,
    newErrorsCount,
    warningsBefore: beforeRollup.totalWarnings,
    warningsAfter: afterRollup.totalWarnings,
    newWarningsCount,
    blockedFileIds,
    regressedFileIds,
    improvedFileIds,
    safetyVerdict,
    autoHealAvailable,
    rows,
    summary,
  };
}

/**
 * 1-click "Apply & Auto-Heal Regressions": applies a batch rebalance macro or bundle preview
 * and immediately runs the 30-domain healer across affected files to repair any newly
 * introduced economic, structural, or balance-guardrail regressions while preserving clean edits.
 */
export function applyBatchWithRegressionHeal(
  stagedFiles: ReadonlyArray<Pick<StagedWorkspaceFile, "id" | "repoPath" | "currentDoc">>,
  affectedFiles: ReadonlyArray<Pick<BatchAffectedFile, "id" | "repoPath" | "nextDoc">>,
  catalog: CatalogData | null = null,
): BatchApplyWithHealResult {
  const safetyBeforeHeal = evaluateBatchSafetyGuard(stagedFiles, affectedFiles, catalog);
  if (affectedFiles.length === 0) {
    return {
      finalUpdates: [],
      healedFileIds: [],
      healActionsCount: 0,
      resolvedRegressionsCount: 0,
      safetyBeforeHeal,
      safetyAfterHeal: safetyBeforeHeal,
      summary: "No files affected by batch macro.",
    };
  }

  const stagedById = new Map(stagedFiles.map((f) => [f.id, f]));
  const sortedAffected = [...affectedFiles].sort((a, b) => cmpOrdinalSafety(a.id, b.id));
  const postMacroSlice: WorkspaceQualityFileInput[] = sortedAffected.map((af) => ({
    id: af.id,
    repoPath: stagedById.get(af.id)?.repoPath || af.repoPath,
    currentDoc: af.nextDoc,
  }));

  const healRes = healWorkspaceStagedPacks(
    postMacroSlice,
    catalog,
    docsBesideBatch(stagedFiles, affectedFiles),
  );
  const healedDocById = new Map<string, JsonValue>(
    healRes.healedFiles.map((hf) => [hf.id, hf.nextDoc]),
  );
  const healedFileIds = healRes.healedFiles.map((hf) => hf.id).sort(cmpOrdinalSafety);

  const finalUpdates = sortedAffected.map((af) => ({
    id: af.id,
    repoPath: stagedById.get(af.id)?.repoPath || af.repoPath,
    nextDoc: healedDocById.get(af.id) ?? af.nextDoc,
  }));

  const safetyAfterHeal = evaluateBatchSafetyGuard(stagedFiles, finalUpdates, catalog);
  const resolvedRegressionsCount = Math.max(
    0,
    safetyBeforeHeal.regressedFileIds.length - safetyAfterHeal.regressedFileIds.length,
  );

  const summary =
    healRes.totalActions > 0
      ? `Applied batch (${finalUpdates.length} file(s)) & healed ${healRes.totalActions} regression action(s) across ${healedFileIds.length} file(s) — Grade ${safetyBeforeHeal.gradeAfter} (${safetyBeforeHeal.scoreAfter}%) -> Grade ${safetyAfterHeal.gradeAfter} (${safetyAfterHeal.scoreAfter}%).`
      : `Applied batch across ${finalUpdates.length} file(s) with no auto-heal repairs needed (Grade ${safetyAfterHeal.gradeAfter} ${safetyAfterHeal.scoreAfter}%).`;

  return {
    finalUpdates,
    healedFileIds,
    healActionsCount: healRes.totalActions,
    resolvedRegressionsCount,
    safetyBeforeHeal,
    safetyAfterHeal,
    summary,
  };
}
