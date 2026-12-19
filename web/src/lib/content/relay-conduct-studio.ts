// Pure DOM-free Relay Service Tariff / Congestion SLA Simulator and
// Safe-Conduct Convoy Escort & Transit Matrix Analyzer (Content Studio PR 32).
import type { JsonValue } from "../proto";

export interface RelayGovernmentEntry {
  port: string;
  institution: string;
  government: string;
}

export interface RelayServiceReport {
  bytesPerUnit: number;
  shortMessageBytes: number;
  burstUnits: number;
  standardDelayS: number;
  deferredMinS: number;
  windowPeriodS: number;
  windowStartS: number;
  windowDurationS: number;
  windowDutyCyclePct: number;
  agingS: number;
  scandalTitle: string;
  scandalSummary: string;
  retailStandardCr: number;
  retailPriorityCr: number;
  billingStandardCr: number;
  billingPriorityCr: number;
  billingSovereignCr: number;
  sampleBytes: number;
  sampleUnits: number;
  sampleFitsBurst: boolean;
  sampleRetailStandardCr: number;
  sampleRetailPriorityCr: number;
  governments: RelayGovernmentEntry[];
  warnings: string[];
}

export interface ConductCaseRow {
  name: string;
  inEscort: boolean;
  inTransit: boolean;
  uncovered: boolean;
}

export interface ProvingConductReport {
  name: string;
  escortUnit: string;
  carrierUnit: string;
  coreId: string;
  groundId: string;
  cargoCommodity: string;
  cargoQty: number;
  cargoGrade: number;
  cargoMaxMassKg: number;
  cargoMaxVolL: number;
  maximumS: number;
  seeds: number[];
  rows: ConductCaseRow[];
  escortCount: number;
  transitCount: number;
  warnings: string[];
}

type JsonObject = { [key: string]: JsonValue };

function asObject(val: JsonValue | undefined): JsonObject | null {
  if (val && typeof val === "object" && !Array.isArray(val)) {
    return val as JsonObject;
  }
  return null;
}

function asArray(val: JsonValue | undefined): JsonValue[] {
  return Array.isArray(val) ? val : [];
}

function asString(val: JsonValue | undefined, fallback = ""): string {
  return typeof val === "string" ? val : fallback;
}

function asNumber(val: JsonValue | undefined, fallback = 0): number {
  return typeof val === "number" && Number.isFinite(val) ? val : fallback;
}

function cloneJson<T extends JsonValue>(doc: T): T {
  return JSON.parse(JSON.stringify(doc)) as T;
}

export function analyzeRelayService(
  doc: JsonValue,
  sampleBytes = 1024,
): RelayServiceReport {
  const root = asObject(doc) ?? {};
  const policy = asObject(root.policy) ?? {};
  const retail = asObject(root.retail) ?? {};
  const billing = asObject(root.billing) ?? {};
  const tariff = asObject(billing.tariff) ?? {};
  const warnings: string[] = [];

  const bytesPerUnit = Math.max(0, Math.round(asNumber(policy.bytes_per_unit, 128)));
  const shortMessageBytes = Math.max(0, Math.round(asNumber(policy.short_message_bytes, 1024)));
  const burstUnits = Math.max(0, Math.round(asNumber(policy.burst_units, 8)));
  const standardDelayS = Math.max(0, Math.round(asNumber(policy.standard_delay_s, 60)));
  const deferredMinS = Math.max(0, Math.round(asNumber(policy.deferred_min_s, 7200)));
  const windowPeriodS = Math.max(1, Math.round(asNumber(policy.window_period_s, 86400)));
  const windowStartS = Math.max(0, Math.round(asNumber(policy.window_start_s, 0)));
  const windowDurationS = Math.max(0, Math.round(asNumber(policy.window_duration_s, 3600)));
  const agingS = Math.max(0, Math.round(asNumber(policy.aging_s, 300)));

  const retailStdMinor = Math.max(0, asNumber(retail.standard_minor, 100));
  const retailPriMinor = Math.max(0, asNumber(retail.priority_minor, 500));
  const billStdMinor = Math.max(0, asNumber(tariff.standard_minor, 2500));
  const billPriMinor = Math.max(0, asNumber(tariff.priority_minor, 10000));
  const billSovMinor = Math.max(0, asNumber(tariff.sovereign_minor, 50000));

  if (bytesPerUnit <= 0) {
    warnings.push("bytes_per_unit must be positive.");
  }
  if (windowDurationS > windowPeriodS) {
    warnings.push("window_duration_s exceeds window_period_s.");
  }
  if (retailPriMinor < retailStdMinor) {
    warnings.push("Retail priority tariff is below standard tariff.");
  }
  if (billPriMinor < billStdMinor || billSovMinor < billPriMinor) {
    warnings.push("Billing tariff ladder must satisfy standard <= priority <= sovereign.");
  }

  const safeSampleBytes = Math.max(1, Math.round(sampleBytes));
  const sampleUnits =
    bytesPerUnit > 0 ? Math.max(1, Math.ceil(safeSampleBytes / bytesPerUnit)) : 0;
  const sampleFitsBurst = sampleUnits <= burstUnits;

  const governments: RelayGovernmentEntry[] = asArray(billing.governments)
    .map((g) => asObject(g))
    .filter((g): g is JsonObject => g !== null)
    .map((g) => ({
      port: asString(g.port),
      institution: asString(g.institution),
      government: asString(g.government),
    }));

  return {
    bytesPerUnit,
    shortMessageBytes,
    burstUnits,
    standardDelayS,
    deferredMinS,
    windowPeriodS,
    windowStartS,
    windowDurationS,
    windowDutyCyclePct: Number(((windowDurationS / windowPeriodS) * 100).toFixed(2)),
    agingS,
    scandalTitle: asString(root.scandal_title),
    scandalSummary: asString(root.scandal_summary),
    retailStandardCr: Number((retailStdMinor / 100).toFixed(2)),
    retailPriorityCr: Number((retailPriMinor / 100).toFixed(2)),
    billingStandardCr: Number((billStdMinor / 100).toFixed(2)),
    billingPriorityCr: Number((billPriMinor / 100).toFixed(2)),
    billingSovereignCr: Number((billSovMinor / 100).toFixed(2)),
    sampleBytes: safeSampleBytes,
    sampleUnits,
    sampleFitsBurst,
    sampleRetailStandardCr: Number(((sampleUnits * retailStdMinor) / 100).toFixed(2)),
    sampleRetailPriorityCr: Number(((sampleUnits * retailPriMinor) / 100).toFixed(2)),
    governments,
    warnings,
  };
}

export function updateRelayServiceField(
  doc: JsonValue,
  section: "policy" | "retail" | "billing_tariff",
  field: string,
  value: number,
): JsonValue {
  const next = cloneJson(doc);
  const root = asObject(next);
  if (!root) return next;
  const clamped = Math.max(0, Math.round(value));
  if (section === "policy") {
    const p = asObject(root.policy) ?? {};
    p[field] = clamped;
    root.policy = p;
  } else if (section === "retail") {
    const r = asObject(root.retail) ?? {};
    r[field] = clamped;
    root.retail = r;
  } else {
    const b = asObject(root.billing) ?? {};
    const t = asObject(b.tariff) ?? {};
    t[field] = clamped;
    b.tariff = t;
    root.billing = b;
  }
  return next;
}

export function analyzeProvingConduct(doc: JsonValue): ProvingConductReport {
  const root = asObject(doc) ?? {};
  const cargo = asObject(root.cargo) ?? {};
  const limits = asObject(cargo.limits) ?? {};
  const warnings: string[] = [];

  const cases = asArray(root.cases)
    .map((v) => asString(v))
    .filter((v) => v.length > 0);
  const escortSet = new Set(
    asArray(root.escort_cases)
      .map((v) => asString(v))
      .filter((v) => v.length > 0),
  );
  const transitSet = new Set(
    asArray(root.transit_cases)
      .map((v) => asString(v))
      .filter((v) => v.length > 0),
  );
  const caseSet = new Set(cases);

  for (const ec of escortSet) {
    if (!caseSet.has(ec)) {
      warnings.push(`escort_cases references unknown case '${ec}'.`);
    }
  }
  for (const tc of transitSet) {
    if (!caseSet.has(tc)) {
      warnings.push(`transit_cases references unknown case '${tc}'.`);
    }
  }

  const rows: ConductCaseRow[] = cases.map((name) => {
    const inEscort = escortSet.has(name);
    const inTransit = transitSet.has(name);
    const uncovered = !inEscort && !inTransit;
    if (uncovered) {
      warnings.push(`Case '${name}' is assigned to neither Escort nor Transit.`);
    }
    return { name, inEscort, inTransit, uncovered };
  });

  const seeds = asArray(root.seeds)
    .map((v) => Math.round(asNumber(v, -1)))
    .filter((v) => v >= 0);
  if (seeds.length === 0) {
    warnings.push("At least one deterministic seed is required.");
  }

  return {
    name: asString(root.name, "safe_conduct"),
    escortUnit: asString(root.escort),
    carrierUnit: asString(root.carrier),
    coreId: asString(root.core),
    groundId: asString(root.ground),
    cargoCommodity: asString(cargo.commodity),
    cargoQty: Math.max(0, Math.round(asNumber(cargo.quantity, 0))),
    cargoGrade: Math.max(0, Math.round(asNumber(cargo.grade, 0))),
    cargoMaxMassKg: Math.max(0, Math.round(asNumber(limits["si.mass_kg"], 0))),
    cargoMaxVolL: Math.max(0, Math.round(asNumber(limits["si.volume_l"], 0))),
    maximumS: Math.round(asNumber(root.maximum_ms, 0) / 1000),
    seeds,
    rows,
    escortCount: rows.filter((r) => r.inEscort).length,
    transitCount: rows.filter((r) => r.inTransit).length,
    warnings,
  };
}

export function toggleConductRoleCase(
  doc: JsonValue,
  roleKey: "escort_cases" | "transit_cases",
  caseName: string,
): JsonValue {
  const next = cloneJson(doc);
  const root = asObject(next);
  if (!root) return next;

  const list = asArray(root[roleKey])
    .map((v) => asString(v))
    .filter((v) => v.length > 0);
  const idx = list.indexOf(caseName);
  if (idx >= 0) {
    list.splice(idx, 1);
  } else {
    list.push(caseName);
  }
  root[roleKey] = list;
  return next;
}
