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
