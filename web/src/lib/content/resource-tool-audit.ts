// Pure DOM-free Mineral Resource Table Cross-Reference Auditor and
// Doc 20 Mining Tool Sortie Endurance & Coverage Calculator (Content Studio PR 48).
import type { JsonValue } from "../proto";
import type { GoodCatalogEntry } from "./store";

export type ResourceAuditFindingCode =
  | "DUPLICATE_RESOURCE_ID"
  | "DUPLICATE_RESOURCE_CODE"
  | "INVALID_RESOURCE_CODE"
  | "ORPHAN_RESOURCE_FAMILY";

export interface ResourceAuditFinding {
  code: ResourceAuditFindingCode;
  severity: "error" | "warn";
  resourceId: string;
  message: string;
}

export interface ResourceCrossRefRow {
  id: string;
  code: string;
  label: string;
  family: string;
  scale: number;
  linkedGoods: string[];
  avgRefPriceCr: number | null;
}

export interface ResourceTableAuditReport {
  resourceCount: number;
  coveredFamilyCount: number;
  orphanFamilyCount: number;
  rows: ResourceCrossRefRow[];
  findings: ResourceAuditFinding[];
  errorCount: number;
  warnCount: number;
}

export type ToolSortieFindingCode =
  | "NON_POSITIVE_DRILL_PARAM"
  | "NON_MONOTONIC_YIELD"
  | "RESERVE_TOO_HIGH"
  | "RESERVE_ZERO"
  | "SLOW_BAY_RECHARGE"
  | "QUIET_EXCEEDS_SOUND_RADIUS"
  | "SOUND_EXCEEDS_SCAN_RADIUS";

export interface ToolSortieFinding {
  code: ToolSortieFindingCode;
  severity: "error" | "warn";
  message: string;
}

export interface ToolSortieAnalysis {
  toolId: string;
  label: string;
  roleKind: "drill" | "battery" | "scanner" | "unknown";
  headlineMetrics: Array<{ label: string; value: string }>;
  // Drill
  maxCyclesOnRefBattery: number;
  sortieHoursOnRefBattery: number;
  richYieldTonnesPerHour: number;
  richYieldPerSortieT: number;
  // Battery
  usableCapacityCu: number;
  reserveFloorCu: number;
  fullRechargeHours: number;
  regolithRangeKm: number;
  outAndBackRadiusKm: number;
  drillCyclesBeforeReserve: number;
  // Scanner
  scanSideM: number;
  scanAreaKm2: number;
  soundSideM: number;
  soundAreaKm2: number;
  quietSideM: number;
  scansPerRefBattery: number;
  soundingsPerRefBattery: number;
  findings: ToolSortieFinding[];
  errorCount: number;
  warnCount: number;
}

const REF_USABLE_BATTERY_CU = 95_000; // Mk1 battery 100k cu minus 5% reserve
const REF_DRILL_CYCLE_CU = 2_000;

function asRecord(val: unknown): Record<string, unknown> {
  return val && typeof val === "object" && !Array.isArray(val)
    ? (val as Record<string, unknown>)
    : {};
}

/**
 * Audit `resources.json` against `catalog.goods`, checking ID/code uniqueness,
 * 3-letter ticker hygiene, and trade-good family coverage.
 */
export function auditResourceTable(
  doc: JsonValue | null,
  goodsCatalog: readonly GoodCatalogEntry[] = [],
): ResourceTableAuditReport {
  const root = asRecord(doc);
  const rawList = Array.isArray(root.resources) ? root.resources : [];

  const goodsByFamily = new Map<string, GoodCatalogEntry[]>();
  for (const g of goodsCatalog) {
    if (!g.family) continue;
    const list = goodsByFamily.get(g.family) ?? [];
    list.push(g);
    goodsByFamily.set(g.family, list);
  }

  const seenIds = new Set<string>();
  const seenCodes = new Set<string>();
  const rows: ResourceCrossRefRow[] = [];
  const findings: ResourceAuditFinding[] = [];
  let coveredFamilyCount = 0;
  let orphanFamilyCount = 0;

  for (const raw of rawList) {
    const r = asRecord(raw);
    const id = String(r.id ?? "").trim();
    const code = String(r.code ?? "").trim();
    const label = String(r.label ?? id).trim();
    const family = String(r.family ?? "").trim();
    const scale = Number(r.scale ?? 0) || 0;

    if (id) {
      if (seenIds.has(id)) {
        findings.push({
          code: "DUPLICATE_RESOURCE_ID",
          severity: "error",
          resourceId: id,
          message: `Duplicate resource id "${id}".`,
        });
      }
      seenIds.add(id);
    }

    const upperCode = code.toUpperCase();
    if (!/^[A-Z0-9]{2,4}$/.test(code)) {
      findings.push({
        code: "INVALID_RESOURCE_CODE",
        severity: "warn",
        resourceId: id || code,
        message: `Resource "${label}" code "${code || "(empty)"}" should be 2–4 uppercase alphanumeric characters.`,
      });
    }
    if (upperCode) {
      if (seenCodes.has(upperCode)) {
        findings.push({
          code: "DUPLICATE_RESOURCE_CODE",
          severity: "error",
          resourceId: id || code,
          message: `Duplicate resource ticker code "${upperCode}".`,
        });
      }
      seenCodes.add(upperCode);
    }

    const matched = goodsByFamily.get(family) ?? [];
    let avgPrice: number | null = null;
    if (matched.length > 0) {
      coveredFamilyCount++;
      const sum = matched.reduce((acc, g) => acc + (g.reference_major || 0), 0);
      avgPrice = Math.round(sum / matched.length);
    } else if (goodsCatalog.length > 0) {
      orphanFamilyCount++;
      findings.push({
        code: "ORPHAN_RESOURCE_FAMILY",
        severity: "warn",
        resourceId: id,
        message: `Resource family "${family}" (${code}) has no trade goods assigned in market/goods.json.`,
      });
    }

    rows.push({
      id,
      code,
      label,
      family,
      scale,
      linkedGoods: matched.map((g) => g.id),
      avgRefPriceCr: avgPrice,
    });
  }

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warnCount = findings.filter((f) => f.severity === "warn").length;

  return {
    resourceCount: rows.length,
    coveredFamilyCount,
    orphanFamilyCount,
    rows,
    findings,
    errorCount,
    warnCount,
  };
}

/**
 * 1-click repair: uppercase and deduplicate resource ticker codes in `resources.json`.
 */
export function normalizeResourceCodes(doc: JsonValue): {
  doc: JsonValue;
  fixedCount: number;
} {
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const list = Array.isArray(clone.resources) ? clone.resources : [];
  const used = new Set<string>();
  let fixedCount = 0;

  for (const raw of list) {
    const r = asRecord(raw);
    const orig = String(r.code ?? "");
    let clean = orig.trim().toUpperCase().replace(/[^A-Z0-9]/g, "");
    if (clean.length < 2) {
      const seed = String(r.family ?? r.id ?? "RES")
        .toUpperCase()
        .replace(/[^A-Z0-9]/g, "");
      clean = (seed.slice(0, 3) || "RES").padEnd(3, "X");
    } else if (clean.length > 4) {
      clean = clean.slice(0, 4);
    }
    let candidate = clean;
    let suffix = 2;
    while (used.has(candidate)) {
      const sfx = String(suffix++);
      const prefixLen = Math.max(1, 4 - sfx.length);
      candidate = `${clean.slice(0, prefixLen)}${sfx}`;
    }
    used.add(candidate);
    if (candidate !== orig) {
      r.code = candidate;
      fixedCount++;
    }
  }

  clone.resources = list;
  return { doc: clone as unknown as JsonValue, fixedCount };
}

/**
 * Compute Doc 20 mining sortie endurance, range radius, yield throughput, and
 * survey footprint for `tools/drill_core_mk1.json`, `battery_mk1.json`, and
 * `scanner_mk1.json`.
 */
export function analyzeToolSortie(doc: JsonValue | null): ToolSortieAnalysis {
  const root = asRecord(doc);
  const toolId = String(root.id ?? "tool");
  const label = String(root.label ?? toolId);
  const role = asRecord(root.role);

  const out: ToolSortieAnalysis = {
    toolId,
    label,
    roleKind: "unknown",
    headlineMetrics: [],
    maxCyclesOnRefBattery: 0,
    sortieHoursOnRefBattery: 0,
    richYieldTonnesPerHour: 0,
    richYieldPerSortieT: 0,
    usableCapacityCu: 0,
    reserveFloorCu: 0,
    fullRechargeHours: 0,
    regolithRangeKm: 0,
    outAndBackRadiusKm: 0,
    drillCyclesBeforeReserve: 0,
    scanSideM: 0,
    scanAreaKm2: 0,
    soundSideM: 0,
    soundAreaKm2: 0,
    quietSideM: 0,
    scansPerRefBattery: 0,
    soundingsPerRefBattery: 0,
    findings: [],
    errorCount: 0,
    warnCount: 0,
  };

  if (role.drill && typeof role.drill === "object") {
    out.roleKind = "drill";
    const d = asRecord(role.drill);
    const cycleS = Number(d.cycle_s ?? 0);
    const energyCu = Number(d.energy_cu ?? 0);
    const y = asRecord(d.yield_t);
    const lean = Number(y.lean ?? 1);
    const fair = Number(y.fair ?? 2);
    const rich = Number(y.rich ?? 3);

    if (cycleS <= 0 || energyCu <= 0) {
      out.findings.push({
        code: "NON_POSITIVE_DRILL_PARAM",
        severity: "error",
        message: "Drill cycle_s and energy_cu must both be positive.",
      });
    }
    if (lean > fair || fair > rich) {
      out.findings.push({
        code: "NON_MONOTONIC_YIELD",
        severity: "warn",
        message: `Yield schedule (lean ${lean} / fair ${fair} / rich ${rich} t) should increase monotonically.`,
      });
    }

    const safeEnergy = Math.max(1, energyCu);
    const safeCycle = Math.max(1, cycleS);
    out.maxCyclesOnRefBattery = Math.floor(REF_USABLE_BATTERY_CU / safeEnergy);
    out.sortieHoursOnRefBattery = Number(
      ((out.maxCyclesOnRefBattery * safeCycle) / 3600).toFixed(1),
    );
    out.richYieldTonnesPerHour = Number((rich / (safeCycle / 3600)).toFixed(1));
    out.richYieldPerSortieT = out.maxCyclesOnRefBattery * Math.max(0, rich);

    out.headlineMetrics.push(
      { label: "Sortie Cycles (Mk1 Battery)", value: `${out.maxCyclesOnRefBattery} cycles` },
      { label: "Continuous Drilling", value: `${out.sortieHoursOnRefBattery} hr` },
      { label: "Rich Throughput", value: `${out.richYieldTonnesPerHour} t/hr` },
      { label: "Max Rich Lift / Charge", value: `${out.richYieldPerSortieT} t` },
    );
  } else if (role.battery && typeof role.battery === "object") {
    out.roleKind = "battery";
    const b = asRecord(role.battery);
    const cap = Number(b.capacity_cu ?? 0);
    const recharge = Number(b.bay_recharge_cu_per_ic_hour ?? 0);
    const driveCu = Number(b.drive_cu_per_nominal_cell ?? 15);
    const reservePm = Number(b.reserve_permille ?? 50);

    if (reservePm <= 0) {
      out.findings.push({
        code: "RESERVE_ZERO",
        severity: "warn",
        message: "Reserve floor is 0 permille; rigs risk stranding with no return charge.",
      });
    } else if (reservePm > 300) {
      out.findings.push({
        code: "RESERVE_TOO_HIGH",
        severity: "warn",
        message: `Reserve floor (${reservePm} permille) locks out more than 30% of battery capacity.`,
      });
    }

    out.reserveFloorCu = Math.round((Math.max(0, cap) * Math.max(0, reservePm)) / 1000);
    out.usableCapacityCu = Math.max(0, Math.round(cap - out.reserveFloorCu));
    out.fullRechargeHours = Number(
      (Math.max(0, cap) / Math.max(1, recharge)).toFixed(2),
    );
    if (out.fullRechargeHours > 8) {
      out.findings.push({
        code: "SLOW_BAY_RECHARGE",
        severity: "warn",
        message: `Full bay recharge takes ${out.fullRechargeHours} hr (above 8 hr turnaround ceiling).`,
      });
    }

    const regolithCuPerCell = Math.max(0.1, driveCu * 1.5);
    out.regolithRangeKm = Number(
      ((out.usableCapacityCu / regolithCuPerCell) * 0.01).toFixed(1),
    );
    out.outAndBackRadiusKm = Number((out.regolithRangeKm / 2).toFixed(1));
    out.drillCyclesBeforeReserve = Math.floor(
      out.usableCapacityCu / REF_DRILL_CYCLE_CU,
    );

    out.headlineMetrics.push(
      { label: "Usable Charge", value: `${out.usableCapacityCu.toLocaleString()} cu (floor ${out.reserveFloorCu.toLocaleString()} cu)` },
      { label: "Regolith Range", value: `${out.regolithRangeKm} km (${out.outAndBackRadiusKm} km radius)` },
      { label: "Full Bay Recharge", value: `${out.fullRechargeHours} hr` },
      { label: "Mk1 Drill Endurance", value: `${out.drillCyclesBeforeReserve} cycles` },
    );
  } else if (role.scanner && typeof role.scanner === "object") {
    out.roleKind = "scanner";
    const s = asRecord(role.scanner);
    const scanR = Number(s.scan_radius_cells ?? 0);
    const soundR = Number(s.sound_radius_cells ?? 0);
    const quietR = Number(s.quiet_radius_cells ?? 0);
    const scanCu = Number(s.scan_cu ?? 1000);
    const soundCu = Number(s.sound_cu ?? 2000);

    if (quietR > soundR) {
      out.findings.push({
        code: "QUIET_EXCEEDS_SOUND_RADIUS",
        severity: "error",
        message: `Quiet sounding radius (${quietR} cells) exceeds full sounding radius (${soundR} cells).`,
      });
    }
    if (soundR > scanR) {
      out.findings.push({
        code: "SOUND_EXCEEDS_SCAN_RADIUS",
        severity: "warn",
        message: `Sounding radius (${soundR} cells) exceeds wide scan radius (${scanR} cells).`,
      });
    }

    out.scanSideM = (2 * Math.max(0, scanR) + 1) * 10;
    out.scanAreaKm2 = Number(((out.scanSideM / 1000) ** 2).toFixed(2));
    out.soundSideM = (2 * Math.max(0, soundR) + 1) * 10;
    out.soundAreaKm2 = Number(((out.soundSideM / 1000) ** 2).toFixed(3));
    out.quietSideM = (2 * Math.max(0, quietR) + 1) * 10;
    out.scansPerRefBattery = Math.floor(REF_USABLE_BATTERY_CU / Math.max(1, scanCu));
    out.soundingsPerRefBattery = Math.floor(REF_USABLE_BATTERY_CU / Math.max(1, soundCu));

    out.headlineMetrics.push(
      { label: "Wide Scan Footprint", value: `${out.scanSideM}m × ${out.scanSideM}m (${out.scanAreaKm2} km²)` },
      { label: "Sounding Footprint", value: `${out.soundSideM}m × ${out.soundSideM}m (${out.soundAreaKm2} km²)` },
      { label: "Quiet Sounding Span", value: `${out.quietSideM}m square` },
      { label: "Survey Endurance", value: `${out.scansPerRefBattery} scans / ${out.soundingsPerRefBattery} soundings` },
    );
  }

  out.errorCount = out.findings.filter((f) => f.severity === "error").length;
  out.warnCount = out.findings.filter((f) => f.severity === "warn").length;
  return out;
}

/**
 * 1-click repair: normalize monotonic drill yields, clamp battery reserve into
 * `[50, 250]` permille, or order scanner radii (`quiet <= sound <= scan`).
 */
export function normalizeToolSortieParams(doc: JsonValue): {
  doc: JsonValue;
  fixedCount: number;
} {
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const role = asRecord(clone.role);
  let fixedCount = 0;

  if (role.drill && typeof role.drill === "object") {
    const d = asRecord(role.drill);
    if (Number(d.cycle_s ?? 0) <= 0) {
      d.cycle_s = 1800;
      fixedCount++;
    }
    if (Number(d.energy_cu ?? 0) <= 0) {
      d.energy_cu = 2000;
      fixedCount++;
    }
    const y = asRecord(d.yield_t);
    const rawVals = [
      Number(y.lean ?? 1),
      Number(y.fair ?? 2),
      Number(y.rich ?? 3),
    ];
    const clamped = rawVals.map((v) => Math.max(1, Number.isFinite(v) ? v : 1));
    const sorted = [...clamped].sort((a, b) => a - b);
    if (rawVals[0] !== sorted[0] || rawVals[1] !== sorted[1] || rawVals[2] !== sorted[2]) {
      y.lean = sorted[0];
      y.fair = sorted[1];
      y.rich = sorted[2];
      d.yield_t = y;
      fixedCount++;
    }
    role.drill = d;
  } else if (role.battery && typeof role.battery === "object") {
    const b = asRecord(role.battery);
    const rawCap = Number(b.capacity_cu ?? 0);
    const cap = rawCap > 0 ? rawCap : 100000;
    if (rawCap <= 0) {
      b.capacity_cu = cap;
      fixedCount++;
    }
    const rawRecharge = Number(b.bay_recharge_cu_per_ic_hour ?? 0);
    if (rawRecharge <= 0 || cap / rawRecharge > 8) {
      b.bay_recharge_cu_per_ic_hour = Math.ceil(cap / 8);
      fixedCount++;
    }
    const pm = Number(b.reserve_permille ?? 50);
    if (pm < 50 || pm > 250) {
      b.reserve_permille = Math.max(50, Math.min(250, Math.round(pm || 50)));
      fixedCount++;
    }
    role.battery = b;
  } else if (role.scanner && typeof role.scanner === "object") {
    const s = asRecord(role.scanner);
    const rawScanR = Number(s.scan_radius_cells ?? 48);
    const rawSoundR = Number(s.sound_radius_cells ?? 16);
    const rawQuietR = Number(s.quiet_radius_cells ?? 8);
    const scanR = Math.max(4, rawScanR);
    if (scanR !== rawScanR) {
      s.scan_radius_cells = scanR;
      fixedCount++;
    }
    let soundR = Math.max(2, rawSoundR);
    if (soundR > scanR) {
      soundR = scanR;
    }
    if (soundR !== rawSoundR) {
      s.sound_radius_cells = soundR;
      fixedCount++;
    }
    let quietR = Math.max(1, rawQuietR);
    if (quietR > soundR) {
      quietR = Math.max(1, Math.floor(soundR / 2));
    }
    if (quietR !== rawQuietR) {
      s.quiet_radius_cells = quietR;
      fixedCount++;
    }
    role.scanner = s;
  }

  clone.role = role;
  return { doc: clone as unknown as JsonValue, fixedCount };
}

export type MiningToolRoleKind = "drill" | "battery" | "scanner";
export type MiningRichness = "lean" | "fair" | "rich";

export interface MiningToolPreset {
  id: string;
  roleKind: MiningToolRoleKind;
  label: string;
  shortLabel: string;
  summary: string;
  params: Record<string, unknown>;
}

export const MINING_TOOL_PRESETS: readonly MiningToolPreset[] = [
  {
    id: "drill_mk1_core",
    roleKind: "drill",
    label: "Mk1 Core Drill",
    shortLabel: "Mk1 Core",
    summary: "Doc 20 baseline 30m cycle, 2,000 cu, 1/2/3 t yields.",
    params: { cycle_s: 1800, rock_factor: 2, energy_cu: 2000, yield_t: { lean: 1, fair: 2, rich: 3 } },
  },
  {
    id: "drill_fast_auger",
    roleKind: "drill",
    label: "Fast Regolith Auger",
    shortLabel: "Fast Auger",
    summary: "Rapid 20m cycle, 1,600 cu, soft-regolith rock_factor 1, 1/2/4 t yields.",
    params: { cycle_s: 1200, rock_factor: 1, energy_cu: 1600, yield_t: { lean: 1, fair: 2, rich: 4 } },
  },
  {
    id: "drill_deep_bore",
    roleKind: "drill",
    label: "Deep-Rock Bore",
    shortLabel: "Deep Bore",
    summary: "Heavy 40m cycle, 3,200 cu, rock_factor 3, high 2/4/6 t yields.",
    params: { cycle_s: 2400, rock_factor: 3, energy_cu: 3200, yield_t: { lean: 2, fair: 4, rich: 6 } },
  },
  {
    id: "battery_mk1_pack",
    roleKind: "battery",
    label: "Mk1 Rig Pack (100k)",
    shortLabel: "Mk1 100k",
    summary: "Doc 20 baseline 100k cu pack, 50k/hr bay umbilical, 5% reserve.",
    params: { capacity_cu: 100000, bay_recharge_cu_per_ic_hour: 50000, drive_cu_per_nominal_cell: 15, reserve_permille: 50 },
  },
  {
    id: "battery_rapid_bay",
    roleKind: "battery",
    label: "Rapid-Charge Pack (80k)",
    shortLabel: "Rapid 80k",
    summary: "Fast-turnaround 80k cu pack, 60k/hr bay umbilical, 8% reserve.",
    params: { capacity_cu: 80000, bay_recharge_cu_per_ic_hour: 60000, drive_cu_per_nominal_cell: 14, reserve_permille: 80 },
  },
  {
    id: "battery_long_haul",
    roleKind: "battery",
    label: "Deep-Range Pack (160k)",
    shortLabel: "Long 160k",
    summary: "Extended 160k cu expedition pack, 40k/hr recharge, 12 cu/cell drive.",
    params: { capacity_cu: 160000, bay_recharge_cu_per_ic_hour: 40000, drive_cu_per_nominal_cell: 12, reserve_permille: 100 },
  },
  {
    id: "scanner_mk1_mast",
    roleKind: "scanner",
    label: "Mk1 Survey Mast",
    shortLabel: "Mk1 Mast",
    summary: "Doc 20 baseline 48c wide scan / 16c sounding / 8c quiet mast.",
    params: { scan_s: 600, scan_radius_cells: 48, mast_cm: 250, scan_cu: 1000, sound_s: 1200, sound_radius_cells: 16, quiet_radius_cells: 8, sound_cu: 2000 },
  },
  {
    id: "scanner_wide_sweep",
    roleKind: "scanner",
    label: "Wide-Sweep Mast",
    shortLabel: "Wide 64c",
    summary: "Extended 64c wide scan / 20c sounding / 10c quiet prospecting mast.",
    params: { scan_s: 900, scan_radius_cells: 64, mast_cm: 350, scan_cu: 1500, sound_s: 1200, sound_radius_cells: 20, quiet_radius_cells: 10, sound_cu: 2400 },
  },
  {
    id: "scanner_quiet_probe",
    roleKind: "scanner",
    label: "Stealth Core Probe",
    shortLabel: "Stealth",
    summary: "Low-draw 32c scan / 12c sounding / 10c quiet emissions mast.",
    params: { scan_s: 450, scan_radius_cells: 32, mast_cm: 180, scan_cu: 750, sound_s: 900, sound_radius_cells: 12, quiet_radius_cells: 10, sound_cu: 1400 },
  },
];

/** Apply a canonical zero-warning mining tool role preset while preserving tool metadata. */
export function applyMiningToolPreset(doc: JsonValue, presetId: string): JsonValue {
  const preset = MINING_TOOL_PRESETS.find((p) => p.id === presetId);
  if (!preset) return doc;
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  clone.role = {
    [preset.roleKind]: JSON.parse(JSON.stringify(preset.params)),
  };
  return clone as unknown as JsonValue;
}

export interface MiningShiftParams {
  shiftHours?: number;
  siteDistanceKm?: number;
  richness?: MiningRichness;
  hopperCapT?: number;
  orePriceCrPerT?: number;
}

export interface MiningShiftSimulationReport {
  shiftHours: number;
  siteDistanceKm: number;
  richness: MiningRichness;
  hopperCapT: number;
  orePriceCrPerT: number;
  reachable: boolean;
  transitCu: number;
  usableCu: number;
  cyclesPerSortie: number;
  tonnesPerSortie: number;
  energyPerSortieCu: number;
  bayTurnaroundMin: number;
  sortieCycleMin: number;
  sortiesPerShift: number;
  totalTonnes: number;
  tonnesPerHour: number;
  grossRevenueCr: number;
  limitingFactor: "range" | "battery" | "hopper";
}

function roundAwayFromZero(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

/**
 * Simulate a full multi-hour Doc 20 mining shift pairing the edited tool
 * (`drill`, `battery`, or `scanner`) with canonical Mk1 companions for the
 * remaining rig slots. Computes round-trip regolith transit energy, bay
 * umbilical recharge turnaround (floor 600s unload), sorties per shift,
 * tonnes lifted, and projected gross shift ore revenue.
 */
export function simulateMiningShift(
  doc: JsonValue | null,
  params: MiningShiftParams = {},
): MiningShiftSimulationReport {
  const shiftHours = Math.max(1, Math.min(24, Math.round(params.shiftHours ?? 8)));
  const siteDistanceKm = Math.max(
    0.5,
    Math.min(25, roundAwayFromZero((params.siteDistanceKm ?? 2) * 10) / 10),
  );
  const richness: MiningRichness =
    params.richness === "lean" || params.richness === "rich" ? params.richness : "fair";
  const hopperCapT = Math.max(2, Math.min(100, Math.round(params.hopperCapT ?? 12)));
  const orePriceCrPerT = Math.max(1, Math.min(10000, Math.round(params.orePriceCrPerT ?? 70)));

  // Canonical Doc 20 Mk1 companions
  let drillCycleS = 1800;
  let drillEnergyCu = 2000;
  let yieldLean = 1;
  let yieldFair = 2;
  let yieldRich = 3;

  let capacityCu = 100000;
  let bayRechargeCuPerHr = 50000;
  let driveCuPerCell = 15;
  let reservePm = 50;

  let scanS = 600;
  let scanCu = 1000;
  let soundS = 1200;
  let soundCu = 2000;

  const root = asRecord(doc);
  const role = asRecord(root.role);
  if (role.drill && typeof role.drill === "object") {
    const d = asRecord(role.drill);
    drillCycleS = Math.max(1, Number(d.cycle_s ?? drillCycleS) || drillCycleS);
    drillEnergyCu = Math.max(1, Number(d.energy_cu ?? drillEnergyCu) || drillEnergyCu);
    const y = asRecord(d.yield_t);
    yieldLean = Math.max(1, Math.round(Number(y.lean ?? yieldLean) || yieldLean));
    yieldFair = Math.max(1, Math.round(Number(y.fair ?? yieldFair) || yieldFair));
    yieldRich = Math.max(1, Math.round(Number(y.rich ?? yieldRich) || yieldRich));
  } else if (role.battery && typeof role.battery === "object") {
    const b = asRecord(role.battery);
    capacityCu = Math.max(1, Number(b.capacity_cu ?? capacityCu) || capacityCu);
    bayRechargeCuPerHr = Math.max(
      1,
      Number(b.bay_recharge_cu_per_ic_hour ?? bayRechargeCuPerHr) || bayRechargeCuPerHr,
    );
    driveCuPerCell = Math.max(
      1,
      Number(b.drive_cu_per_nominal_cell ?? driveCuPerCell) || driveCuPerCell,
    );
    reservePm = Math.max(0, Math.min(900, Math.round(Number(b.reserve_permille ?? reservePm))));
  } else if (role.scanner && typeof role.scanner === "object") {
    const s = asRecord(role.scanner);
    scanS = Math.max(0, Math.round(Number(s.scan_s ?? scanS)));
    scanCu = Math.max(0, Math.round(Number(s.scan_cu ?? scanCu)));
    soundS = Math.max(0, Math.round(Number(s.sound_s ?? soundS)));
    soundCu = Math.max(0, Math.round(Number(s.sound_cu ?? soundCu)));
  }

  const roundTripKm = roundAwayFromZero(siteDistanceKm * 20) / 10;
  const regolithCuPerKm = driveCuPerCell * 1.5 * 100;
  const transitCu = roundAwayFromZero(roundTripKm * regolithCuPerKm);
  const reserveFloorCu = roundAwayFromZero((capacityCu * reservePm) / 1000);
  const usableCu = Math.max(0, roundAwayFromZero(capacityCu) - reserveFloorCu);
  const surveyCu = scanCu + soundCu;
  const reachable = usableCu > transitCu;

  const drillingBudgetCu = Math.max(0, usableCu - transitCu - surveyCu);
  const maxCyclesByBattery = Math.floor(drillingBudgetCu / drillEnergyCu);
  const yieldPerCycleT =
    richness === "lean" ? yieldLean : richness === "rich" ? yieldRich : yieldFair;
  const maxCyclesByHopper = Math.ceil(hopperCapT / yieldPerCycleT);
  const cyclesPerSortie = reachable ? Math.min(maxCyclesByBattery, maxCyclesByHopper) : 0;
  const tonnesPerSortie = Math.min(hopperCapT, cyclesPerSortie * yieldPerCycleT);

  const transitTimeS = roundAwayFromZero((roundTripKm * 1000) / 4.0);
  const workTimeS = scanS + soundS + cyclesPerSortie * Math.round(drillCycleS);
  const energyPerSortieCu = reachable
    ? transitCu + surveyCu + cyclesPerSortie * Math.round(drillEnergyCu)
    : 0;
  const rechargeTimeS = roundAwayFromZero((energyPerSortieCu / bayRechargeCuPerHr) * 3600);
  const bayTurnaroundS = Math.max(600, rechargeTimeS);
  const sortieCycleS = transitTimeS + workTimeS + bayTurnaroundS;

  const bayTurnaroundMin = roundAwayFromZero((bayTurnaroundS / 60) * 10) / 10;
  const sortieCycleMin = roundAwayFromZero((sortieCycleS / 60) * 10) / 10;
  const shiftSeconds = shiftHours * 3600;
  const sortiesPerShift =
    reachable && cyclesPerSortie > 0 && sortieCycleS > 0
      ? Math.floor(shiftSeconds / sortieCycleS)
      : 0;
  const totalTonnes = sortiesPerShift * tonnesPerSortie;
  const tonnesPerHour = roundAwayFromZero((totalTonnes / shiftHours) * 10) / 10;
  const grossRevenueCr = totalTonnes * orePriceCrPerT;
  const limitingFactor: "range" | "battery" | "hopper" = !reachable
    ? "range"
    : maxCyclesByBattery < maxCyclesByHopper
      ? "battery"
      : "hopper";

  return {
    shiftHours,
    siteDistanceKm,
    richness,
    hopperCapT,
    orePriceCrPerT,
    reachable,
    transitCu,
    usableCu,
    cyclesPerSortie,
    tonnesPerSortie,
    energyPerSortieCu,
    bayTurnaroundMin,
    sortieCycleMin,
    sortiesPerShift,
    totalTonnes,
    tonnesPerHour,
    grossRevenueCr,
    limitingFactor,
  };
}

export interface ResourceRowPreset {
  id: string;
  label: string;
  resourceId: string;
  family: string;
  code: string;
  resourceLabel: string;
  note: string;
}

export const RESOURCE_ROW_PRESETS: readonly ResourceRowPreset[] = [
  {
    id: "raw_ore",
    label: "+ Raw Ore",
    resourceId: "tacsim.raw_ore",
    family: "metals",
    code: "ORE",
    resourceLabel: "Raw metallic ore",
    note: "Run-of-mine metallic ore linked to the metals family.",
  },
  {
    id: "refined_alloy",
    label: "+ Alloy Billet",
    resourceId: "tacsim.alloy_billet",
    family: "structural_alloys",
    code: "BIL",
    resourceLabel: "Refined alloy billet",
    note: "Smelted structural alloy billet stock for yard layup.",
  },
  {
    id: "operational_spares",
    label: "+ Field Spares",
    resourceId: "tacsim.field_spares",
    family: "industrial_parts",
    code: "SPR",
    resourceLabel: "Field maintenance spares",
    note: "Operational replacement parts linked to industrial_parts.",
  },
];

/** Stamp a canonical zero-warning resource row with collision-free ID and 3-char ticker code. */
export function stampResourcePreset(
  doc: JsonValue,
  presetId: string,
): { doc: JsonValue; createdId: string; createdCode: string } {
  const preset = RESOURCE_ROW_PRESETS.find((p) => p.id === presetId);
  if (!preset) return { doc, createdId: "", createdCode: "" };
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const list = Array.isArray(clone.resources) ? [...clone.resources] : [];

  const usedIds = new Set<string>();
  const usedCodes = new Set<string>();
  for (const raw of list) {
    const r = asRecord(raw);
    const id = String(r.id ?? "").trim();
    const code = String(r.code ?? "").trim().toUpperCase();
    if (id) usedIds.add(id);
    if (code) usedCodes.add(code);
  }

  let createdId = preset.resourceId;
  let idSuffix = 2;
  while (usedIds.has(createdId)) {
    createdId = `${preset.resourceId}_${idSuffix++}`;
  }

  let createdCode = preset.code;
  let codeSuffix = 2;
  while (usedCodes.has(createdCode)) {
    const sfx = String(codeSuffix++);
    const prefixLen = Math.max(1, 4 - sfx.length);
    createdCode = `${preset.code.slice(0, prefixLen)}${sfx}`;
  }

  list.push({
    id: createdId,
    family: preset.family,
    code: createdCode,
    label: preset.resourceLabel,
    scale: 0,
    note: preset.note,
  });
  clone.resources = list;
  return { doc: clone as unknown as JsonValue, createdId, createdCode };
}

export const MINING_BENCHMARK_DISTANCES_KM: readonly number[] = [1.0, 2.5, 5.0];
export const MINING_BENCHMARK_RICHNESS: readonly MiningRichness[] = ["lean", "fair", "rich"];

export interface MiningBenchmarkCell {
  siteDistanceKm: number;
  richness: MiningRichness;
  reachable: boolean;
  sortiesPerShift: number;
  totalTonnes: number;
  tonnesPerHour: number;
  grossRevenueCr: number;
  limitingFactor: "range" | "battery" | "hopper";
}

export interface MiningPresetBenchmarkRow {
  presetId: string;
  label: string;
  reachableCellCount: number;
  avgTonnesPerHour: number;
  avgShiftRevenueCr: number;
  peakShiftRevenueCr: number;
}

export interface MiningToolBenchmarkReport {
  roleKind: "drill" | "battery" | "scanner" | "unknown";
  shiftHours: number;
  hopperCapT: number;
  orePriceCrPerT: number;
  cells: MiningBenchmarkCell[];
  reachableCellCount: number;
  avgTonnesPerHour: number;
  avgShiftRevenueCr: number;
  peakShiftRevenueCr: number;
  bestCellLabel: string;
  rangeLimitedCount: number;
  batteryLimitedCount: number;
  hopperLimitedCount: number;
  dominantBottleneck: "range" | "battery" | "hopper";
  presetBenchmarks: MiningPresetBenchmarkRow[];
  bestPresetId: string;
  bestPresetAvgRevenueCr: number;
  revenueDeltaVsBestPresetCr: number;
  currentRank: number;
  benchmarkScore: number;
  efficiencyGrade: "A" | "B" | "C" | "D";
}

function evaluateNineCellEnvelope(
  doc: JsonValue | null,
  shiftHours: number,
  hopperCapT: number,
  orePriceCrPerT: number,
): {
  cells: MiningBenchmarkCell[];
  reachableCellCount: number;
  avgTonnesPerHour: number;
  avgShiftRevenueCr: number;
  peakShiftRevenueCr: number;
  bestCellLabel: string;
  rangeLimitedCount: number;
  batteryLimitedCount: number;
  hopperLimitedCount: number;
  dominantBottleneck: "range" | "battery" | "hopper";
} {
  const cells: MiningBenchmarkCell[] = [];
  let reachableCellCount = 0;
  let totalTonnesSum = 0;
  let totalRevenueSum = 0;
  let peakShiftRevenueCr = 0;
  let bestCellLabel = "";
  let rangeLimitedCount = 0;
  let batteryLimitedCount = 0;
  let hopperLimitedCount = 0;

  for (const distKm of MINING_BENCHMARK_DISTANCES_KM) {
    for (const richness of MINING_BENCHMARK_RICHNESS) {
      const sim = simulateMiningShift(doc, {
        shiftHours,
        siteDistanceKm: distKm,
        richness,
        hopperCapT,
        orePriceCrPerT,
      });
      if (sim.reachable) reachableCellCount += 1;
      totalTonnesSum += sim.totalTonnes;
      totalRevenueSum += sim.grossRevenueCr;
      if (sim.grossRevenueCr > peakShiftRevenueCr) {
        peakShiftRevenueCr = sim.grossRevenueCr;
        bestCellLabel = `${distKm}km ${richness}`;
      }
      if (sim.limitingFactor === "range") rangeLimitedCount += 1;
      else if (sim.limitingFactor === "battery") batteryLimitedCount += 1;
      else hopperLimitedCount += 1;

      cells.push({
        siteDistanceKm: distKm,
        richness,
        reachable: sim.reachable,
        sortiesPerShift: sim.sortiesPerShift,
        totalTonnes: sim.totalTonnes,
        tonnesPerHour: sim.tonnesPerHour,
        grossRevenueCr: sim.grossRevenueCr,
        limitingFactor: sim.limitingFactor,
      });
    }
  }

  const avgTonnesPerHour =
    roundAwayFromZero((totalTonnesSum / (cells.length * shiftHours)) * 10) / 10;
  const avgShiftRevenueCr = roundAwayFromZero(totalRevenueSum / cells.length);
  const dominantBottleneck: "range" | "battery" | "hopper" =
    rangeLimitedCount >= batteryLimitedCount && rangeLimitedCount >= hopperLimitedCount
      ? "range"
      : batteryLimitedCount >= hopperLimitedCount
        ? "battery"
        : "hopper";

  return {
    cells,
    reachableCellCount,
    avgTonnesPerHour,
    avgShiftRevenueCr,
    peakShiftRevenueCr,
    bestCellLabel,
    rangeLimitedCount,
    batteryLimitedCount,
    hopperLimitedCount,
    dominantBottleneck,
  };
}

/**
 * Benchmark a mining tool across the 9-cell (1/2.5/5 km × lean/fair/rich) operational
 * field envelope and rank it head-to-head against all canonical same-role presets.
 */
export function benchmarkMiningToolMatrix(
  doc: JsonValue | null,
  opts: {
    shiftHours?: number;
    hopperCapT?: number;
    orePriceCrPerT?: number;
  } = {},
): MiningToolBenchmarkReport {
  const shiftHours = Math.max(1, Math.min(24, Math.round(opts.shiftHours ?? 8)));
  const hopperCapT = Math.max(2, Math.min(100, Math.round(opts.hopperCapT ?? 12)));
  const orePriceCrPerT = Math.max(1, Math.min(10000, Math.round(opts.orePriceCrPerT ?? 70)));
  const roleKind = analyzeToolSortie(doc).roleKind;

  const env = evaluateNineCellEnvelope(doc, shiftHours, hopperCapT, orePriceCrPerT);

  const presetBenchmarks: MiningPresetBenchmarkRow[] = MINING_TOOL_PRESETS.filter(
    (p) => p.roleKind === roleKind,
  ).map((preset) => {
    const syntheticDoc: JsonValue = {
      version: 1,
      id: preset.id,
      label: preset.label,
      role: { [preset.roleKind]: preset.params as JsonValue },
    };
    const pEnv = evaluateNineCellEnvelope(syntheticDoc, shiftHours, hopperCapT, orePriceCrPerT);
    return {
      presetId: preset.id,
      label: preset.label,
      reachableCellCount: pEnv.reachableCellCount,
      avgTonnesPerHour: pEnv.avgTonnesPerHour,
      avgShiftRevenueCr: pEnv.avgShiftRevenueCr,
      peakShiftRevenueCr: pEnv.peakShiftRevenueCr,
    };
  });

  presetBenchmarks.sort(
    (a, b) =>
      b.avgShiftRevenueCr - a.avgShiftRevenueCr ||
      b.reachableCellCount - a.reachableCellCount ||
      (a.presetId < b.presetId ? -1 : a.presetId > b.presetId ? 1 : 0),
  );

  const bestPresetId = presetBenchmarks[0]?.presetId ?? "";
  const bestPresetAvgRevenueCr = presetBenchmarks[0]?.avgShiftRevenueCr ?? 0;
  const revenueDeltaVsBestPresetCr = env.avgShiftRevenueCr - bestPresetAvgRevenueCr;
  let currentRank = 1;
  for (const pb of presetBenchmarks) {
    if (pb.avgShiftRevenueCr > env.avgShiftRevenueCr) currentRank += 1;
  }

  let benchmarkScore: number;
  if (bestPresetAvgRevenueCr <= 0) {
    benchmarkScore = env.reachableCellCount > 0 ? 100 : 0;
  } else {
    const revPct = Math.min(
      100,
      roundAwayFromZero((env.avgShiftRevenueCr / bestPresetAvgRevenueCr) * 100),
    );
    const reachPct = roundAwayFromZero((env.reachableCellCount / env.cells.length) * 100);
    benchmarkScore = Math.max(0, Math.min(100, roundAwayFromZero(revPct * 0.7 + reachPct * 0.3)));
  }

  const efficiencyGrade: "A" | "B" | "C" | "D" =
    benchmarkScore >= 90
      ? "A"
      : benchmarkScore >= 75
        ? "B"
        : benchmarkScore >= 55
          ? "C"
          : "D";

  return {
    roleKind,
    shiftHours,
    hopperCapT,
    orePriceCrPerT,
    cells: env.cells,
    reachableCellCount: env.reachableCellCount,
    avgTonnesPerHour: env.avgTonnesPerHour,
    avgShiftRevenueCr: env.avgShiftRevenueCr,
    peakShiftRevenueCr: env.peakShiftRevenueCr,
    bestCellLabel: env.bestCellLabel,
    rangeLimitedCount: env.rangeLimitedCount,
    batteryLimitedCount: env.batteryLimitedCount,
    hopperLimitedCount: env.hopperLimitedCount,
    dominantBottleneck: env.dominantBottleneck,
    presetBenchmarks,
    bestPresetId,
    bestPresetAvgRevenueCr,
    revenueDeltaVsBestPresetCr,
    currentRank,
    benchmarkScore,
    efficiencyGrade,
  };
}

/**
 * 1-click optimal preset applicator: upgrades an underperforming mining tool to the
 * top-ranked canonical preset for its role while leaving equal or stronger custom tools untouched.
 */
export function applyOptimalMiningPreset(
  doc: JsonValue,
  opts: {
    shiftHours?: number;
    hopperCapT?: number;
    orePriceCrPerT?: number;
  } = {},
): { doc: JsonValue; appliedPresetId: string; expectedGainCr: number } {
  const report = benchmarkMiningToolMatrix(doc, opts);
  if (!report.bestPresetId || report.revenueDeltaVsBestPresetCr >= 0) {
    return { doc, appliedPresetId: "", expectedGainCr: 0 };
  }
  const nextDoc = applyMiningToolPreset(doc, report.bestPresetId);
  return {
    doc: nextDoc,
    appliedPresetId: report.bestPresetId,
    expectedGainCr: -report.revenueDeltaVsBestPresetCr,
  };
}

// =========================================================================
// Resource Table & Mining Tool Readiness Scorecards & 4-Stage Healers (PR 205)
// =========================================================================

export type ResourceToolReadinessGrade = "A" | "B" | "C" | "D" | "F";

export interface ResourceTableReadinessReport {
  audit: ResourceTableAuditReport;
  resourceCount: number;
  missingMetadataCount: number;
  invalidScaleCount: number;
  missingGoodsFamilies: string[];
  goodsFamilyCoveragePct: number;
  totalErrors: number;
  totalWarnings: number;
  autoFixableCount: number;
  readinessScore: number;
  grade: ResourceToolReadinessGrade;
  readyForRelease: boolean;
  nextPriorityAction: string;
}

export interface ResourceTableHealResult {
  doc: JsonValue;
  changed: boolean;
  repairedMetadataRows: number;
  normalizedScaleRows: number;
  normalizedCodeRows: number;
  synthesizedFamilyRows: number;
  synthesizedFamilies: string[];
  totalActions: number;
  scoreBefore: number;
  scoreAfter: number;
  gradeBefore: ResourceToolReadinessGrade;
  gradeAfter: ResourceToolReadinessGrade;
  summary: string;
}

export interface MiningToolReadinessReport {
  sortie: ToolSortieAnalysis;
  benchmark: MiningToolBenchmarkReport;
  missingMetadata: boolean;
  unknownRole: boolean;
  roleParamIssues: string[];
  unroutableShift: boolean;
  totalErrors: number;
  totalWarnings: number;
  autoFixableCount: number;
  readinessScore: number;
  grade: ResourceToolReadinessGrade;
  readyForRelease: boolean;
  nextPriorityAction: string;
}

export interface MiningToolHealResult {
  doc: JsonValue;
  changed: boolean;
  repairedMetadata: number;
  synthesizedRole: number;
  repairedRoleParams: number;
  normalizedSortieFields: number;
  totalActions: number;
  scoreBefore: number;
  scoreAfter: number;
  gradeBefore: ResourceToolReadinessGrade;
  gradeAfter: ResourceToolReadinessGrade;
  summary: string;
}

function ordinalCompareRt(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function rtGradeFromScore(score: number): ResourceToolReadinessGrade {
  if (score >= 90) return "A";
  if (score >= 80) return "B";
  if (score >= 70) return "C";
  if (score >= 60) return "D";
  return "F";
}

function humanizeFamilyLabel(family: string): string {
  const parts = family
    .split(/[_\-\s]+/)
    .filter((p) => p.length > 0)
    .map((p) => p[0]!.toUpperCase() + p.slice(1).toLowerCase());
  return parts.length > 0 ? parts.join(" ") : "Resource";
}

function sanitizeSlug(raw: string): string {
  const cleaned = raw.toLowerCase().replace(/[^a-z0-9_]+/g, "_").replace(/^_+|_+$/g, "");
  return cleaned.length > 0 ? cleaned : "resource";
}

function isScaleValid(rawScale: unknown): boolean {
  if (rawScale === undefined || rawScale === null) return true;
  if (typeof rawScale === "string" && rawScale.trim() === "") return false;
  const n = Number(rawScale);
  return Number.isFinite(n) && Number.isInteger(n) && n >= 0 && n <= 6;
}

/**
 * Evaluates Doc 10 mineral resource table readiness: row metadata integrity,
 * decimal scale bounds (0..6), ticker hygiene, and market goods family coverage.
 */
export function analyzeResourceTableReadiness(
  doc: JsonValue | null,
  goodsCatalog: readonly GoodCatalogEntry[] = [],
): ResourceTableReadinessReport {
  const audit = auditResourceTable(doc, goodsCatalog);
  const root = asRecord(doc);
  const rawList = Array.isArray(root.resources) ? root.resources : [];

  let missingMetadataCount = 0;
  let invalidScaleCount = 0;
  const presentFamilies = new Set<string>();

  for (const raw of rawList) {
    const r = asRecord(raw);
    const id = String(r.id ?? "").trim();
    const label = String(r.label ?? "").trim();
    const family = String(r.family ?? "").trim();
    if (!id || !label || !family) missingMetadataCount++;
    if (!isScaleValid(r.scale)) invalidScaleCount++;
    if (family) presentFamilies.add(family);
  }

  const goodsFamiliesSet = new Set<string>();
  for (const g of goodsCatalog) {
    const fam = typeof g.family === "string" ? g.family.trim() : "";
    if (fam) goodsFamiliesSet.add(fam);
  }
  const goodsFamilies = Array.from(goodsFamiliesSet).sort(ordinalCompareRt);
  const missingGoodsFamilies: string[] = [];
  let coveredGoodsFamilies = 0;
  for (const fam of goodsFamilies) {
    if (presentFamilies.has(fam)) coveredGoodsFamilies++;
    else missingGoodsFamilies.push(fam);
  }

  const invalidCodeWarnCount = audit.findings.filter(
    (f) => f.code === "INVALID_RESOURCE_CODE",
  ).length;
  const resourceCount = audit.resourceCount;
  const goodsFamilyCoveragePct =
    goodsFamilies.length === 0
      ? resourceCount > 0
        ? 100
        : 0
      : roundAwayFromZero((coveredGoodsFamilies / goodsFamilies.length) * 100);

  const totalErrors = audit.errorCount + missingMetadataCount + invalidScaleCount;
  const totalWarnings = audit.warnCount + missingGoodsFamilies.length;
  const autoFixableCount = totalErrors + invalidCodeWarnCount + missingGoodsFamilies.length;
  const readinessScore =
    resourceCount === 0
      ? 0
      : Math.max(0, Math.min(100, 100 - totalErrors * 15 - totalWarnings * 6));
  const grade = rtGradeFromScore(readinessScore);
  const readyForRelease =
    resourceCount > 0 && totalErrors === 0 && autoFixableCount === 0 && readinessScore >= 90;

  let nextPriorityAction: string;
  if (resourceCount === 0 && missingGoodsFamilies.length > 0) {
    nextPriorityAction = `Synthesize resource rows for ${missingGoodsFamilies.length} market goods family(s).`;
  } else if (resourceCount === 0) {
    nextPriorityAction = "Add mineral resource rows or stamp a resource preset.";
  } else if (missingMetadataCount > 0) {
    nextPriorityAction = `Repair missing id/family/label metadata on ${missingMetadataCount} resource row(s).`;
  } else if (invalidScaleCount > 0) {
    nextPriorityAction = `Normalize invalid decimal scale on ${invalidScaleCount} resource row(s) to 0..6.`;
  } else if (audit.errorCount > 0) {
    nextPriorityAction = `Deduplicate ${audit.errorCount} colliding resource ID(s) / ticker code(s).`;
  } else if (invalidCodeWarnCount > 0) {
    nextPriorityAction = `Format ${invalidCodeWarnCount} invalid resource ticker code(s) to 2-4 uppercase alphanumeric chars.`;
  } else if (missingGoodsFamilies.length > 0) {
    nextPriorityAction = `Synthesize ${missingGoodsFamilies.length} missing resource row(s) for market families: ${missingGoodsFamilies.join(", ")}.`;
  } else if (audit.orphanFamilyCount > 0) {
    nextPriorityAction = `All ${resourceCount} resource row(s) valid (${audit.orphanFamilyCount} reserved family(s) awaiting market goods).`;
  } else {
    nextPriorityAction = `All ${resourceCount} resource row(s) pass Doc 10 ticker, scale, and market-family checks.`;
  }

  return {
    audit,
    resourceCount,
    missingMetadataCount,
    invalidScaleCount,
    missingGoodsFamilies,
    goodsFamilyCoveragePct,
    totalErrors,
    totalWarnings,
    autoFixableCount,
    readinessScore,
    grade,
    readyForRelease,
    nextPriorityAction,
  };
}

/**
 * 1-click idempotent 4-stage Doc 10 resource table healer:
 * 1. Repairs missing id/family/label metadata and deduplicates colliding resource IDs.
 * 2. Normalizes invalid decimal scales into integer `0..6`.
 * 3. Formats and deduplicates 2-4 char uppercase resource ticker codes.
 * 4. Synthesizes missing resource rows for uncovered `goodsCatalog` families.
 */
export function healResourceTable(
  doc: JsonValue,
  goodsCatalog: readonly GoodCatalogEntry[] = [],
): ResourceTableHealResult {
  const before = analyzeResourceTableReadiness(doc, goodsCatalog);
  if (!doc || typeof doc !== "object" || Array.isArray(doc)) {
    return {
      doc,
      changed: false,
      repairedMetadataRows: 0,
      normalizedScaleRows: 0,
      normalizedCodeRows: 0,
      synthesizedFamilyRows: 0,
      synthesizedFamilies: [],
      totalActions: 0,
      scoreBefore: before.readinessScore,
      scoreAfter: before.readinessScore,
      gradeBefore: before.grade,
      gradeAfter: before.grade,
      summary: "No resource table available to heal.",
    };
  }

  let workingDoc = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const list = Array.isArray(workingDoc.resources) ? [...workingDoc.resources] : [];
  workingDoc.resources = list;

  let repairedMetadataRows = 0;
  let normalizedScaleRows = 0;
  let normalizedCodeRows = 0;
  let synthesizedFamilyRows = 0;
  const synthesizedFamilies: string[] = [];

  // Stage 1: Repair missing id/family/label metadata & deduplicate IDs
  const seenIds = new Set<string>();
  for (let i = 0; i < list.length; i++) {
    const r = { ...asRecord(list[i]) };
    let rowChanged = false;
    let family = String(r.family ?? "").trim();
    let id = String(r.id ?? "").trim();
    let label = String(r.label ?? "").trim();

    if (!family) {
      family = id ? sanitizeSlug(id.replace(/^tacsim\./, "")) : `resource_${i + 1}`;
      r.family = family;
      rowChanged = true;
    }
    if (!id) {
      id = `tacsim.${sanitizeSlug(family)}`;
      r.id = id;
      rowChanged = true;
    }
    if (seenIds.has(id)) {
      let suffix = 2;
      let cand = `${id}_${suffix}`;
      while (seenIds.has(cand)) {
        suffix++;
        cand = `${id}_${suffix}`;
      }
      id = cand;
      r.id = id;
      rowChanged = true;
    }
    seenIds.add(id);

    if (!label) {
      label = humanizeFamilyLabel(id.replace(/^tacsim\./, ""));
      r.label = label;
      rowChanged = true;
    }

    if (rowChanged) {
      repairedMetadataRows++;
    }
    list[i] = r;
  }

  // Stage 2: Normalize decimal scale into integer 0..6
  for (let i = 0; i < list.length; i++) {
    const r = { ...asRecord(list[i]) };
    if (!isScaleValid(r.scale)) {
      const n = Number(r.scale);
      r.scale = Number.isFinite(n) ? Math.max(0, Math.min(6, Math.round(n))) : 0;
      normalizedScaleRows++;
      list[i] = r;
    }
  }
  workingDoc.resources = list;

  // Stage 3: Format and deduplicate ticker codes
  const codeNorm = normalizeResourceCodes(workingDoc as unknown as JsonValue);
  if (codeNorm.fixedCount > 0) {
    workingDoc = codeNorm.doc as unknown as Record<string, unknown>;
    normalizedCodeRows = codeNorm.fixedCount;
  }

  // Stage 4: Synthesize missing rows for uncovered goodsCatalog families
  const rowsAfterCode = Array.isArray(workingDoc.resources) ? [...workingDoc.resources] : [];
  const presentFamilies = new Set<string>();
  const usedIds = new Set<string>();
  const usedCodes = new Set<string>();
  for (const raw of rowsAfterCode) {
    const r = asRecord(raw);
    const fam = String(r.family ?? "").trim();
    const id = String(r.id ?? "").trim();
    const code = String(r.code ?? "").trim().toUpperCase();
    if (fam) presentFamilies.add(fam);
    if (id) usedIds.add(id);
    if (code) usedCodes.add(code);
  }
  const goodsFamiliesSet = new Set<string>();
  for (const g of goodsCatalog) {
    const fam = typeof g.family === "string" ? g.family.trim() : "";
    if (fam) goodsFamiliesSet.add(fam);
  }
  const missingFams = Array.from(goodsFamiliesSet)
    .filter((f) => !presentFamilies.has(f))
    .sort(ordinalCompareRt);

  for (const fam of missingFams) {
    const baseId = `tacsim.${sanitizeSlug(fam)}`;
    let newId = baseId;
    let idSfx = 2;
    while (usedIds.has(newId)) newId = `${baseId}_${idSfx++}`;
    usedIds.add(newId);

    const alpha = fam.toUpperCase().replace(/[^A-Z0-9]/g, "");
    const baseCode = (alpha.slice(0, 3) || "RES").padEnd(3, "X");
    let newCode = baseCode;
    let codeSfx = 2;
    while (usedCodes.has(newCode)) {
      const sfx = String(codeSfx++);
      const prefLen = Math.max(1, 4 - sfx.length);
      newCode = `${baseCode.slice(0, prefLen)}${sfx}`;
    }
    usedCodes.add(newCode);

    rowsAfterCode.push({
      id: newId,
      family: fam,
      code: newCode,
      label: humanizeFamilyLabel(fam),
      scale: 0,
      note: `Synthesized resource row for market goods family '${fam}'.`,
    });
    presentFamilies.add(fam);
    synthesizedFamilies.push(fam);
    synthesizedFamilyRows++;
  }
  workingDoc.resources = rowsAfterCode;

  const totalActions =
    repairedMetadataRows + normalizedScaleRows + normalizedCodeRows + synthesizedFamilyRows;
  const changed = totalActions > 0;
  const outDoc = changed ? (workingDoc as unknown as JsonValue) : doc;
  const after = analyzeResourceTableReadiness(outDoc, goodsCatalog);
  const summary = changed
    ? `Healed resource table (${totalActions} action(s): ${repairedMetadataRows} metadata row(s), ${normalizedScaleRows} scale fix(es), ${normalizedCodeRows} ticker code(s), ${synthesizedFamilyRows} synthesized family row(s); ${before.readinessScore}% ${before.grade} -> ${after.readinessScore}% ${after.grade}).`
    : `Resource table already clean (${after.readinessScore}% Grade ${after.grade}).`;

  return {
    doc: outDoc,
    changed,
    repairedMetadataRows,
    normalizedScaleRows,
    normalizedCodeRows,
    synthesizedFamilyRows,
    synthesizedFamilies,
    totalActions,
    scoreBefore: before.readinessScore,
    scoreAfter: after.readinessScore,
    gradeBefore: before.grade,
    gradeAfter: after.grade,
    summary,
  };
}

/**
 * Evaluates Doc 20 mining tool compliance & field readiness: metadata, role block,
 * full role parameter bounds (including rock_factor, drive draw, survey timing/mast/energy),
 * 9-cell shift reachability, and sortie audit warnings.
 */
export function analyzeMiningToolReadiness(
  doc: JsonValue | null,
  shiftHours = 8,
): MiningToolReadinessReport {
  const root = asRecord(doc);
  const sortie = analyzeToolSortie(doc);
  const benchmark = benchmarkMiningToolMatrix(doc, { shiftHours });

  const id = typeof root.id === "string" ? root.id.trim() : "";
  const label = typeof root.label === "string" ? root.label.trim() : "";
  const missingMetadata = !id || !label;
  const unknownRole = sortie.roleKind === "unknown";

  const role = asRecord(root.role);
  const roleParamIssues: string[] = [];
  if (sortie.roleKind === "drill") {
    const d = asRecord(role.drill);
    if (d.rock_factor !== undefined && Number(d.rock_factor) < 1) {
      roleParamIssues.push("NON_POSITIVE_ROCK_FACTOR");
    }
  } else if (sortie.roleKind === "battery") {
    const b = asRecord(role.battery);
    if (Number(b.capacity_cu ?? 0) <= 0) roleParamIssues.push("NON_POSITIVE_CAPACITY");
    if (Number(b.bay_recharge_cu_per_ic_hour ?? 0) <= 0) roleParamIssues.push("NON_POSITIVE_RECHARGE");
    if (b.drive_cu_per_nominal_cell !== undefined && Number(b.drive_cu_per_nominal_cell) <= 0) {
      roleParamIssues.push("NON_POSITIVE_DRIVE_DRAW");
    }
  } else if (sortie.roleKind === "scanner") {
    const s = asRecord(role.scanner);
    if (
      (s.scan_s !== undefined && Number(s.scan_s) <= 0) ||
      (s.sound_s !== undefined && Number(s.sound_s) <= 0)
    ) {
      roleParamIssues.push("NON_POSITIVE_SURVEY_TIME");
    }
    if (s.mast_cm !== undefined && Number(s.mast_cm) <= 0) {
      roleParamIssues.push("NON_POSITIVE_MAST_HEIGHT");
    }
    if (
      (s.scan_cu !== undefined && Number(s.scan_cu) <= 0) ||
      (s.sound_cu !== undefined && Number(s.sound_cu) <= 0)
    ) {
      roleParamIssues.push("NON_POSITIVE_SURVEY_ENERGY");
    }
  }

  const unroutableShift = !unknownRole && benchmark.reachableCellCount === 0;
  const totalErrors =
    sortie.errorCount +
    (missingMetadata ? 1 : 0) +
    (unknownRole ? 1 : 0) +
    roleParamIssues.length +
    (unroutableShift ? 1 : 0);
  const totalWarnings = sortie.warnCount;
  const autoFixableCount = totalErrors + totalWarnings;
  const readinessScore = unknownRole
    ? 0
    : Math.max(0, Math.min(100, 100 - totalErrors * 18 - totalWarnings * 8));
  const grade = rtGradeFromScore(readinessScore);
  const readyForRelease =
    !unknownRole && totalErrors === 0 && totalWarnings === 0 && readinessScore >= 90;

  let nextPriorityAction: string;
  if (unknownRole) {
    nextPriorityAction = "Assign a Doc 20 mining tool role (drill, battery, or scanner).";
  } else if (missingMetadata) {
    nextPriorityAction = "Populate missing tool id and label metadata.";
  } else if (totalErrors > 0) {
    nextPriorityAction = `Repair ${totalErrors} Doc 20 mining tool bound / energy error(s).`;
  } else if (totalWarnings > 0) {
    nextPriorityAction = `Resolve ${totalWarnings} mining tool sortie warning(s) (yield order, reserve floor, recharge, or scan radius).`;
  } else {
    nextPriorityAction = `Mining tool '${sortie.label}' passes all Doc 20 sortie compliance checks (9-cell benchmark ${benchmark.benchmarkScore}% Grade ${benchmark.efficiencyGrade}).`;
  }

  return {
    sortie,
    benchmark,
    missingMetadata,
    unknownRole,
    roleParamIssues,
    unroutableShift,
    totalErrors,
    totalWarnings,
    autoFixableCount,
    readinessScore,
    grade,
    readyForRelease,
    nextPriorityAction,
  };
}

/**
 * 1-click idempotent 4-stage Doc 20 mining tool compliance healer:
 * 1. Repairs missing version/id/label metadata.
 * 2. Synthesizes canonical role block when unknown/missing.
 * 3. Repairs role-specific physics bounds (rock_factor, drive draw, survey times/mast/energy, unroutable battery capacity).
 * 4. Runs `normalizeToolSortieParams` (monotonic yields, reserve 50..250, <= 8h recharge, quiet <= sound <= scan).
 */
export function healMiningTool(
  doc: JsonValue,
  shiftHours = 8,
): MiningToolHealResult {
  const before = analyzeMiningToolReadiness(doc, shiftHours);
  if (!doc || typeof doc !== "object" || Array.isArray(doc)) {
    return {
      doc,
      changed: false,
      repairedMetadata: 0,
      synthesizedRole: 0,
      repairedRoleParams: 0,
      normalizedSortieFields: 0,
      totalActions: 0,
      scoreBefore: before.readinessScore,
      scoreAfter: before.readinessScore,
      gradeBefore: before.grade,
      gradeAfter: before.grade,
      summary: "No mining tool document available to heal.",
    };
  }

  let workingDoc = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  let repairedMetadata = 0;
  let synthesizedRole = 0;
  let repairedRoleParams = 0;
  let normalizedSortieFields = 0;

  // Stage 2 (Role inference first so Stage 1 can name missing id/label accurately)
  const preRoleKind = analyzeToolSortie(workingDoc as unknown as JsonValue).roleKind;
  let resolvedRoleKind = preRoleKind;
  if (preRoleKind === "unknown") {
    const hay = `${String(workingDoc.id ?? "")} ${String(workingDoc.label ?? "")}`.toLowerCase();
    const presetId =
      hay.includes("battery") || hay.includes("cell") || hay.includes("pack")
        ? "battery_mk1_pack"
        : hay.includes("scan") || hay.includes("mast") || hay.includes("probe")
          ? "scanner_mk1_mast"
          : "drill_mk1_core";
    workingDoc = applyMiningToolPreset(workingDoc as unknown as JsonValue, presetId) as unknown as Record<string, unknown>;
    resolvedRoleKind = analyzeToolSortie(workingDoc as unknown as JsonValue).roleKind;
    synthesizedRole = 1;
  }

  // Stage 1: Repair missing version/id/label metadata
  {
    const id = typeof workingDoc.id === "string" ? workingDoc.id.trim() : "";
    const label = typeof workingDoc.label === "string" ? workingDoc.label.trim() : "";
    if (!id) {
      workingDoc.id = `tacsim.tool.${resolvedRoleKind === "unknown" ? "drill" : resolvedRoleKind}`;
      repairedMetadata++;
    }
    if (!label) {
      workingDoc.label =
        resolvedRoleKind === "battery"
          ? "Mk1 rig battery"
          : resolvedRoleKind === "scanner"
            ? "Mk1 survey mast"
            : "Mk1 core drill";
      repairedMetadata++;
    }
    if (workingDoc.version === undefined || Number(workingDoc.version) < 1) {
      workingDoc.version = 1;
    }
  }

  // Stage 3: Repair role-specific physics bounds & unroutable battery capacity
  {
    const role = asRecord(workingDoc.role);
    if (resolvedRoleKind === "drill" && role.drill && typeof role.drill === "object") {
      const d = asRecord(role.drill);
      if (d.rock_factor !== undefined && Number(d.rock_factor) < 1) {
        d.rock_factor = 2;
        repairedRoleParams++;
      }
      role.drill = d;
    } else if (resolvedRoleKind === "battery" && role.battery && typeof role.battery === "object") {
      const b = asRecord(role.battery);
      if (b.drive_cu_per_nominal_cell !== undefined && Number(b.drive_cu_per_nominal_cell) <= 0) {
        b.drive_cu_per_nominal_cell = 15;
        repairedRoleParams++;
      }
      const curBench = benchmarkMiningToolMatrix(workingDoc as unknown as JsonValue, { shiftHours });
      if (curBench.reachableCellCount === 0 && Number(b.capacity_cu ?? 0) < 100000) {
        b.capacity_cu = 100000;
        repairedRoleParams++;
      }
      role.battery = b;
    } else if (resolvedRoleKind === "scanner" && role.scanner && typeof role.scanner === "object") {
      const s = asRecord(role.scanner);
      if (s.scan_s !== undefined && Number(s.scan_s) <= 0) {
        s.scan_s = 600;
        repairedRoleParams++;
      }
      if (s.sound_s !== undefined && Number(s.sound_s) <= 0) {
        s.sound_s = 1200;
        repairedRoleParams++;
      }
      if (s.mast_cm !== undefined && Number(s.mast_cm) <= 0) {
        s.mast_cm = 250;
        repairedRoleParams++;
      }
      if (s.scan_cu !== undefined && Number(s.scan_cu) <= 0) {
        s.scan_cu = 1000;
        repairedRoleParams++;
      }
      if (s.sound_cu !== undefined && Number(s.sound_cu) <= 0) {
        s.sound_cu = 2000;
        repairedRoleParams++;
      }
      role.scanner = s;
    }
    workingDoc.role = role;
  }

  // Stage 4: Run normalizeToolSortieParams
  {
    const norm = normalizeToolSortieParams(workingDoc as unknown as JsonValue);
    if (norm.fixedCount > 0) {
      workingDoc = norm.doc as unknown as Record<string, unknown>;
      normalizedSortieFields = norm.fixedCount;
    }
  }

  const totalActions =
    repairedMetadata + synthesizedRole + repairedRoleParams + normalizedSortieFields;
  const changed = totalActions > 0;
  const outDoc = changed ? (workingDoc as unknown as JsonValue) : doc;
  const after = analyzeMiningToolReadiness(outDoc, shiftHours);
  const summary = changed
    ? `Healed mining tool (${totalActions} action(s): ${repairedMetadata} metadata, ${synthesizedRole} role synthesis, ${repairedRoleParams} physics param(s), ${normalizedSortieFields} sortie bound(s); ${before.readinessScore}% ${before.grade} -> ${after.readinessScore}% ${after.grade}).`
    : `Mining tool already clean (${after.readinessScore}% Grade ${after.grade}).`;

  return {
    doc: outDoc,
    changed,
    repairedMetadata,
    synthesizedRole,
    repairedRoleParams,
    normalizedSortieFields,
    totalActions,
    scoreBefore: before.readinessScore,
    scoreAfter: after.readinessScore,
    gradeBefore: before.grade,
    gradeAfter: after.grade,
    summary,
  };
}
