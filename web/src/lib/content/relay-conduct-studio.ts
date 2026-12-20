// Pure DOM-free Relay Service Tariff / Congestion SLA Simulator and
// Safe-Conduct Convoy Escort & Transit Matrix Analyzer (Content Studio PR 32).
import type { JsonValue } from "../proto";
import type { CatalogData } from "./store";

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

  if (bytesPerUnit !== 128) {
    warnings.push("bytes_per_unit must be 128 (fixed runtime constant).");
  }
  if (shortMessageBytes !== 1024) {
    warnings.push("short_message_bytes must be 1024 (fixed runtime constant).");
  }
  if (burstUnits < 8 || burstUnits > 1_000_000) {
    warnings.push("burst_units must be within 8..=1,000,000.");
  }
  if (windowDurationS > windowPeriodS) {
    warnings.push("window_duration_s exceeds window_period_s.");
  }
  if (retailPriMinor <= retailStdMinor) {
    warnings.push("Retail priority tariff must strictly exceed standard tariff.");
  }
  if (billPriMinor <= billStdMinor || billSovMinor <= billPriMinor) {
    warnings.push("Billing tariff ladder must satisfy standard < priority < sovereign.");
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
  let clamped = Math.max(0, Math.round(value));
  if (section === "policy") {
    if (field === "bytes_per_unit") clamped = 128;
    else if (field === "short_message_bytes") clamped = 1024;
    else if (field === "burst_units") clamped = Math.max(8, Math.min(1_000_000, clamped));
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

export type RelayServiceAuditCode =
  | "INVALID_UNIT_OR_BURST"
  | "WINDOW_OVERFLOW"
  | "INVERTED_DEFERRED_DELAY"
  | "SHORT_MSG_EXCEEDS_BURST"
  | "NON_POSITIVE_TARIFF"
  | "INVERTED_RETAIL_TARIFF"
  | "INVERTED_BILLING_LADDER"
  | "UNKNOWN_GOV_PORT"
  | "DUPLICATE_GOV_PORT";

export interface RelayServiceAuditFinding {
  severity: "error" | "warning";
  code: RelayServiceAuditCode;
  message: string;
}

export interface RelayServiceAuditReport {
  burstBytesCap: number;
  windowEndS: number;
  governmentsVerified: number;
  errorCount: number;
  warningCount: number;
  slaScore: number;
  findings: RelayServiceAuditFinding[];
}

export function auditRelayServiceSla(
  doc: JsonValue,
  catalog: CatalogData | null = null,
): RelayServiceAuditReport {
  const root = asObject(doc) ?? {};
  const policy = asObject(root.policy) ?? {};
  const retail = asObject(root.retail) ?? {};
  const billing = asObject(root.billing) ?? {};
  const tariff = asObject(billing.tariff) ?? {};
  const findings: RelayServiceAuditFinding[] = [];

  const bytesPerUnit = Math.round(asNumber(policy.bytes_per_unit, 0));
  const shortMsgBytes = Math.round(asNumber(policy.short_message_bytes, 0));
  const burstUnits = Math.round(asNumber(policy.burst_units, 0));
  const stdDelayS = Math.round(asNumber(policy.standard_delay_s, 60));
  const defMinS = Math.round(asNumber(policy.deferred_min_s, 7200));
  const periodS = Math.round(asNumber(policy.window_period_s, 86400));
  const startS = Math.round(asNumber(policy.window_start_s, 0));
  const durS = Math.round(asNumber(policy.window_duration_s, 3600));

  if (bytesPerUnit !== 128 || shortMsgBytes !== 1024 || burstUnits < 8 || burstUnits > 1_000_000) {
    findings.push({
      severity: "error",
      code: "INVALID_UNIT_OR_BURST",
      message: `Relay policy requires bytes_per_unit=128 (got ${bytesPerUnit}), short_message_bytes=1024 (got ${shortMsgBytes}), and burst_units in 8..=1,000,000 (got ${burstUnits}).`,
    });
  }

  const burstBytesCap = Math.max(0, bytesPerUnit) * Math.max(0, burstUnits);
  if (burstBytesCap > 0 && shortMsgBytes > burstBytesCap) {
    findings.push({
      severity: "warning",
      code: "SHORT_MSG_EXCEEDS_BURST",
      message: `short_message_bytes (${shortMsgBytes} B) exceeds burst capacity (${burstBytesCap} B).`,
    });
  }

  const windowEndS = startS + durS;
  if (periodS <= 0 || durS <= 0 || startS < 0 || windowEndS > periodS) {
    findings.push({
      severity: "error",
      code: "WINDOW_OVERFLOW",
      message: `Transmission window [${startS}s .. ${windowEndS}s] does not fit within period ${periodS}s.`,
    });
  }

  if (stdDelayS < 0 || defMinS <= stdDelayS) {
    findings.push({
      severity: "warning",
      code: "INVERTED_DEFERRED_DELAY",
      message: `standard_delay_s (${stdDelayS}s) must be non-negative and below deferred_min_s (${defMinS}s).`,
    });
  }

  const rStd = asNumber(retail.standard_minor, 0);
  const rPri = asNumber(retail.priority_minor, 0);
  if (rStd <= 0 || rPri <= 0) {
    findings.push({
      severity: "error",
      code: "NON_POSITIVE_TARIFF",
      message: `Retail tariffs (standard=${rStd}, priority=${rPri}) must both be positive.`,
    });
  }
  if (rPri <= rStd) {
    findings.push({
      severity: "error",
      code: "INVERTED_RETAIL_TARIFF",
      message: `Retail priority (${rPri}) must strictly exceed standard (${rStd}).`,
    });
  }

  const bStd = asNumber(tariff.standard_minor, 0);
  const bPri = asNumber(tariff.priority_minor, 0);
  const bSov = asNumber(tariff.sovereign_minor, 0);
  if (bStd <= 0 || bPri <= 0 || bSov <= 0) {
    findings.push({
      severity: "error",
      code: "NON_POSITIVE_TARIFF",
      message: `Billing tariff tiers (${bStd} / ${bPri} / ${bSov}) must all be positive.`,
    });
  }
  if (bPri <= bStd || bSov <= bPri) {
    findings.push({
      severity: "error",
      code: "INVERTED_BILLING_LADDER",
      message: `Billing tariff ladder (${bStd} / ${bPri} / ${bSov}) must satisfy standard < priority < sovereign.`,
    });
  }

  const knownPorts = new Set((catalog?.ports ?? []).map((p) => p.id));
  const seenPorts = new Set<string>();
  let governmentsVerified = 0;
  for (const rawGov of asArray(billing.governments)) {
    const gov = asObject(rawGov);
    if (!gov) continue;
    const portId = asString(gov.port).trim();
    if (!portId) continue;
    if (seenPorts.has(portId)) {
      findings.push({
        severity: "warning",
        code: "DUPLICATE_GOV_PORT",
        message: `Government concession port "${portId}" appears multiple times.`,
      });
    } else {
      seenPorts.add(portId);
    }
    if (knownPorts.size > 0) {
      if (!knownPorts.has(portId)) {
        findings.push({
          severity: "error",
          code: "UNKNOWN_GOV_PORT",
          message: `Government concession port "${portId}" is not declared in corridor ports.`,
        });
      } else {
        governmentsVerified++;
      }
    }
  }

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.length - errorCount;
  const slaScore = Math.max(0, 100 - errorCount * 20 - warningCount * 8);
  return {
    burstBytesCap,
    windowEndS,
    governmentsVerified,
    errorCount,
    warningCount,
    slaScore,
    findings,
  };
}

export function repairRelayServiceSla(doc: JsonValue): { doc: JsonValue; fixedCount: number } {
  const next = cloneJson(doc);
  const root = asObject(next);
  if (!root) return { doc: next, fixedCount: 0 };
  let fixedCount = 0;

  const policy = asObject(root.policy) ?? {};
  root.policy = policy;
  let bytesPerUnit = Math.round(asNumber(policy.bytes_per_unit, 0));
  if (bytesPerUnit !== 128) {
    bytesPerUnit = 128;
    policy.bytes_per_unit = bytesPerUnit;
    fixedCount++;
  }
  let burstUnits = Math.round(asNumber(policy.burst_units, 0));
  if (burstUnits < 8 || burstUnits > 1_000_000) {
    burstUnits = burstUnits < 8 ? 8 : 1_000_000;
    policy.burst_units = burstUnits;
    fixedCount++;
  }
  const shortMsg = Math.round(asNumber(policy.short_message_bytes, 0));
  if (shortMsg !== 1024) {
    policy.short_message_bytes = 1024;
    fixedCount++;
  }
  let periodS = Math.round(asNumber(policy.window_period_s, 86400));
  if (periodS <= 0) {
    periodS = 86400;
    policy.window_period_s = periodS;
    fixedCount++;
  }
  let startS = Math.round(asNumber(policy.window_start_s, 0));
  let durS = Math.round(asNumber(policy.window_duration_s, 3600));
  if (startS < 0 || startS >= periodS) {
    startS = 0;
    policy.window_start_s = 0;
    fixedCount++;
  }
  if (durS <= 0 || startS + durS > periodS) {
    durS = Math.max(1, Math.min(3600, periodS - startS));
    policy.window_duration_s = durS;
    fixedCount++;
  }
  let stdDelayS = Math.round(asNumber(policy.standard_delay_s, 60));
  if (stdDelayS < 0) {
    stdDelayS = 60;
    policy.standard_delay_s = stdDelayS;
    fixedCount++;
  }
  const defMinS = Math.round(asNumber(policy.deferred_min_s, 7200));
  if (defMinS <= stdDelayS) {
    policy.deferred_min_s = stdDelayS + 3600;
    fixedCount++;
  }

  const retail = asObject(root.retail) ?? {};
  root.retail = retail;
  let rStd = Math.round(asNumber(retail.standard_minor, 0));
  if (rStd <= 0) {
    rStd = 100;
    retail.standard_minor = rStd;
    fixedCount++;
  }
  const rPri = Math.round(asNumber(retail.priority_minor, rStd * 5));
  if (rPri <= 0 || rPri <= rStd) {
    retail.priority_minor = Math.max(rStd + 1, rStd * 5);
    fixedCount++;
  }

  const billing = asObject(root.billing) ?? {};
  root.billing = billing;
  const tariff = asObject(billing.tariff) ?? {};
  billing.tariff = tariff;
  let bStd = Math.round(asNumber(tariff.standard_minor, 0));
  if (bStd <= 0) {
    bStd = 2500;
    tariff.standard_minor = bStd;
    fixedCount++;
  }
  let bPri = Math.round(asNumber(tariff.priority_minor, bStd * 4));
  let bSov = Math.round(asNumber(tariff.sovereign_minor, bPri * 5));
  if (bPri <= 0 || bPri <= bStd) {
    bPri = Math.max(bStd + 1, bStd * 4);
    tariff.priority_minor = bPri;
    fixedCount++;
  }
  if (bSov <= 0 || bSov <= bPri) {
    bSov = Math.max(bPri + 1, bPri * 5);
    tariff.sovereign_minor = bSov;
    fixedCount++;
  }

  if (Array.isArray(billing.governments)) {
    const seen = new Set<string>();
    const deduped: JsonValue[] = [];
    for (const rawGov of billing.governments) {
      const gov = asObject(rawGov);
      const portId = gov ? asString(gov.port).trim() : "";
      if (portId && seen.has(portId)) {
        fixedCount++;
        continue;
      }
      if (portId) seen.add(portId);
      deduped.push(rawGov);
    }
    billing.governments = deduped;
  }

  return { doc: fixedCount > 0 ? next : doc, fixedCount };
}

export type ProvingConductAuditCode =
  | "UNKNOWN_ESCORT_UNIT"
  | "UNKNOWN_CARRIER_UNIT"
  | "UNKNOWN_CARGO_COMMODITY"
  | "INVALID_CARGO_QTY"
  | "INVALID_CARGO_GRADE"
  | "INCOMPATIBLE_CARGO_STOWAGE"
  | "CARGO_EXCEEDS_MASS_LIMIT"
  | "CARGO_EXCEEDS_VOLUME_LIMIT"
  | "INVALID_MAXIMUM_MS"
  | "EMPTY_OR_DUP_SEEDS"
  | "ORPHAN_ROLE_CASE"
  | "UNCOVERED_CASE";

export interface ProvingConductAuditFinding {
  severity: "error" | "warning";
  code: ProvingConductAuditCode;
  message: string;
}

export interface ProvingConductAuditReport {
  cargoLotMassKg: number;
  cargoLotVolL: number;
  cargoLimitMassKg: number;
  cargoLimitVolL: number;
  cargoStowage: string;
  errorCount: number;
  warningCount: number;
  conductScore: number;
  findings: ProvingConductAuditFinding[];
}

export function auditProvingConduct(
  doc: JsonValue,
  catalog: CatalogData | null = null,
): ProvingConductAuditReport {
  const root = asObject(doc) ?? {};
  const cargo = asObject(root.cargo) ?? {};
  const limits = asObject(cargo.limits) ?? {};
  const findings: ProvingConductAuditFinding[] = [];

  const escort = asString(root.escort).trim();
  const carrier = asString(root.carrier).trim();
  const knownUnits = new Set((catalog?.units ?? []).map((u) => u.unit_id));
  if (knownUnits.size > 0) {
    if (!knownUnits.has(escort)) {
      findings.push({
        severity: "error",
        code: "UNKNOWN_ESCORT_UNIT",
        message: `Escort unit "${escort || "(empty)"}" is not in the live unit catalog.`,
      });
    }
    if (!knownUnits.has(carrier)) {
      findings.push({
        severity: "error",
        code: "UNKNOWN_CARRIER_UNIT",
        message: `Carrier unit "${carrier || "(empty)"}" is not in the live unit catalog.`,
      });
    }
  }

  const commodity = asString(cargo.commodity).trim();
  const rawQty = Math.round(asNumber(cargo.quantity, 0));
  const qty = Math.max(0, rawQty);
  if (asObject(root.cargo) && rawQty <= 0) {
    findings.push({
      severity: "error",
      code: "INVALID_CARGO_QTY",
      message: `Cargo quantity (${rawQty}) must be a positive integer.`,
    });
  }
  if (asObject(root.cargo) && typeof cargo.grade === "number") {
    const grade = Math.round(cargo.grade);
    if (!Number.isFinite(cargo.grade) || grade < 0 || grade > 100) {
      findings.push({
        severity: "error",
        code: "INVALID_CARGO_GRADE",
        message: `Cargo grade (${cargo.grade}) must lie within 0..=100.`,
      });
    }
  }
  const limitMassKg = Math.max(0, asNumber(limits["si.mass_kg"], 0));
  const limitVolL = Math.max(0, asNumber(limits["si.volume_l"], 0));
  const accepts = asArray(cargo.accepts)
    .map((v) => asString(v).trim())
    .filter((v) => v.length > 0);

  let lotMassKg = 0;
  let lotVolL = 0;
  let cargoStowage = "";
  const goods = catalog?.goods ?? [];
  if (goods.length > 0 && commodity) {
    const matched = goods.find((g) => g.id === commodity);
    if (!matched) {
      findings.push({
        severity: "error",
        code: "UNKNOWN_CARGO_COMMODITY",
        message: `Cargo commodity "${commodity}" is not declared in market/goods.json.`,
      });
    } else {
      cargoStowage = matched.stowage ?? "";
      lotMassKg = qty * Number(matched.measures?.["si.mass_kg"] ?? 0);
      lotVolL = qty * Number(matched.measures?.["si.volume_l"] ?? 0);
      if (cargoStowage && accepts.length > 0 && !accepts.includes(cargoStowage)) {
        findings.push({
          severity: "error",
          code: "INCOMPATIBLE_CARGO_STOWAGE",
          message: `Commodity "${commodity}" requires stowage "${cargoStowage}", not accepted by [${accepts.join(", ")}].`,
        });
      }
      if (limitMassKg > 0 && lotMassKg > limitMassKg) {
        findings.push({
          severity: "error",
          code: "CARGO_EXCEEDS_MASS_LIMIT",
          message: `Cargo lot mass (${lotMassKg} kg) exceeds compartment limit (${limitMassKg} kg).`,
        });
      }
      if (limitVolL > 0 && lotVolL > limitVolL) {
        findings.push({
          severity: "error",
          code: "CARGO_EXCEEDS_VOLUME_LIMIT",
          message: `Cargo lot volume (${lotVolL} L) exceeds compartment limit (${limitVolL} L).`,
        });
      }
    }
  }

  const maxMs = Math.round(asNumber(root.maximum_ms, 0));
  if (maxMs < 10000) {
    findings.push({
      severity: "error",
      code: "INVALID_MAXIMUM_MS",
      message: `maximum_ms (${maxMs} ms) must be at least 10,000 ms for convoy transit.`,
    });
  }

  const rawSeedVals = asArray(root.seeds);
  const seeds = rawSeedVals
    .map((v) => Math.round(asNumber(v, -1)))
    .filter((v) => v >= 0);
  if (
    seeds.length === 0 ||
    seeds.length !== rawSeedVals.length ||
    new Set(seeds).size !== seeds.length
  ) {
    findings.push({
      severity: "warning",
      code: "EMPTY_OR_DUP_SEEDS",
      message:
        seeds.length === 0
          ? "At least one deterministic proving seed is required."
          : seeds.length !== rawSeedVals.length
            ? "Deterministic seeds must be non-negative integers."
            : "Duplicate deterministic seeds found in seeds list.",
    });
  }

  const cases = asArray(root.cases)
    .map((v) => asString(v).trim())
    .filter((v) => v.length > 0);
  const caseSet = new Set(cases);
  const escortCases = asArray(root.escort_cases)
    .map((v) => asString(v).trim())
    .filter((v) => v.length > 0);
  const transitCases = asArray(root.transit_cases)
    .map((v) => asString(v).trim())
    .filter((v) => v.length > 0);

  for (const c of escortCases) {
    if (!caseSet.has(c)) {
      findings.push({
        severity: "error",
        code: "ORPHAN_ROLE_CASE",
        message: `escort_cases references unknown case "${c}".`,
      });
    }
  }
  for (const c of transitCases) {
    if (!caseSet.has(c)) {
      findings.push({
        severity: "error",
        code: "ORPHAN_ROLE_CASE",
        message: `transit_cases references unknown case "${c}".`,
      });
    }
  }
  const escortSet = new Set(escortCases);
  const transitSet = new Set(transitCases);
  for (const c of cases) {
    if (!escortSet.has(c) && !transitSet.has(c)) {
      findings.push({
        severity: "warning",
        code: "UNCOVERED_CASE",
        message: `Proving case "${c}" is assigned to neither Escort nor Transit.`,
      });
    }
  }

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.length - errorCount;
  const conductScore = Math.max(0, 100 - errorCount * 18 - warningCount * 8);
  return {
    cargoLotMassKg: lotMassKg,
    cargoLotVolL: lotVolL,
    cargoLimitMassKg: limitMassKg,
    cargoLimitVolL: limitVolL,
    cargoStowage,
    errorCount,
    warningCount,
    conductScore,
    findings,
  };
}

export function repairProvingConduct(
  doc: JsonValue,
  catalog: CatalogData | null = null,
): { doc: JsonValue; fixedCount: number } {
  const next = cloneJson(doc);
  const root = asObject(next);
  if (!root) return { doc: next, fixedCount: 0 };
  let fixedCount = 0;

  // 1. Timeout floor
  if (Math.round(asNumber(root.maximum_ms, 0)) < 10000) {
    root.maximum_ms = 60000;
    fixedCount++;
  }

  // 2. Seeds non-empty, non-negative, & unique
  const rawSeedArr = asArray(root.seeds);
  const rawSeeds = rawSeedArr
    .map((v) => Math.round(asNumber(v, -1)))
    .filter((v) => v >= 0);
  const uniqueSeeds = Array.from(new Set(rawSeeds));
  if (uniqueSeeds.length === 0) {
    root.seeds = [2350];
    fixedCount++;
  } else if (uniqueSeeds.length !== rawSeedArr.length) {
    root.seeds = uniqueSeeds;
    fixedCount++;
  }

  // 3. Prune orphan role cases & cover uncovered cases
  const cases = asArray(root.cases)
    .map((v) => asString(v).trim())
    .filter((v) => v.length > 0);
  const caseSet = new Set(cases);
  const rawEscort = asArray(root.escort_cases).map((v) => asString(v).trim());
  const rawTransit = asArray(root.transit_cases).map((v) => asString(v).trim());
  const cleanEscort = Array.from(new Set(rawEscort.filter((c) => caseSet.has(c))));
  const cleanTransit = Array.from(new Set(rawTransit.filter((c) => caseSet.has(c))));
  if (cleanEscort.length !== rawEscort.length) {
    fixedCount += Math.abs(rawEscort.length - cleanEscort.length);
  }
  if (cleanTransit.length !== rawTransit.length) {
    fixedCount += Math.abs(rawTransit.length - cleanTransit.length);
  }
  const eSet = new Set(cleanEscort);
  const tSet = new Set(cleanTransit);
  for (const c of cases) {
    if (!eSet.has(c) && !tSet.has(c)) {
      cleanTransit.push(c);
      tSet.add(c);
      fixedCount++;
    }
  }
  root.escort_cases = cleanEscort;
  root.transit_cases = cleanTransit;

  // 4. Cargo quantity, grade, stowage compatibility & mass/volume limits against goods catalog
  const cargo = asObject(root.cargo);
  if (cargo) {
    if (Math.round(asNumber(cargo.quantity, 0)) <= 0) {
      cargo.quantity = 1;
      fixedCount++;
    }
    if (typeof cargo.grade === "number") {
      const clamped = Math.max(0, Math.min(100, Math.round(cargo.grade || 0)));
      if (!Number.isFinite(cargo.grade) || clamped !== cargo.grade) {
        cargo.grade = clamped;
        fixedCount++;
      }
    }
  }
  const goods = catalog?.goods ?? [];
  if (cargo && goods.length > 0) {
    const commodity = asString(cargo.commodity).trim();
    const matched = goods.find((g) => g.id === commodity);
    if (matched) {
      const accepts = asArray(cargo.accepts)
        .map((v) => asString(v).trim())
        .filter((v) => v.length > 0);
      if (matched.stowage && !accepts.includes(matched.stowage)) {
        accepts.push(matched.stowage);
        cargo.accepts = accepts;
        fixedCount++;
      }
      const qty = Math.max(0, Math.round(asNumber(cargo.quantity, 0)));
      const reqMass = qty * Number(matched.measures?.["si.mass_kg"] ?? 0);
      const reqVol = qty * Number(matched.measures?.["si.volume_l"] ?? 0);
      const limits = asObject(cargo.limits) ?? {};
      cargo.limits = limits;
      if (reqMass > 0 && asNumber(limits["si.mass_kg"], 0) < reqMass) {
        limits["si.mass_kg"] = Math.ceil(reqMass);
        fixedCount++;
      }
      if (reqVol > 0 && asNumber(limits["si.volume_l"], 0) < reqVol) {
        limits["si.volume_l"] = Math.ceil(reqVol);
        fixedCount++;
      }
    }
  }

  return { doc: fixedCount > 0 ? next : doc, fixedCount };
}

/** Append a new government concession row to `billing.governments[]` (guards empty/duplicate port). */
export function addRelayGovernment(
  doc: JsonValue,
  port: string,
  government: string,
  institution: string,
): JsonValue {
  const cleanPort = port.trim();
  if (!cleanPort) return doc;
  const probe = asObject(doc);
  const probeBilling = asObject(probe?.billing);
  const probeGovs = asArray(probeBilling?.governments);
  if (probeGovs.some((g) => asString(asObject(g)?.port).trim() === cleanPort)) {
    return doc;
  }
  const next = cloneJson(doc);
  const root = asObject(next);
  if (!root) return doc;
  const billing = asObject(root.billing) ?? {};
  root.billing = billing;
  const govs = asArray(billing.governments);
  govs.push({
    port: cleanPort,
    government: government.trim() || "Port Authority",
    institution: institution.trim() || "relay_concession",
  });
  billing.governments = govs;
  return next;
}

/** Remove a government concession row from `billing.governments[]`. */
export function removeRelayGovernment(doc: JsonValue, index: number): JsonValue {
  const probe = asObject(doc);
  const probeBilling = asObject(probe?.billing);
  const probeGovs = asArray(probeBilling?.governments);
  if (index < 0 || index >= probeGovs.length) return doc;
  const next = cloneJson(doc);
  const root = asObject(next)!;
  const billing = asObject(root.billing)!;
  const govs = asArray(billing.governments);
  govs.splice(index, 1);
  billing.governments = govs;
  return next;
}

/** Add a unique proving conduct case to `cases[]` and assign it to `transit_cases[]`. */
export function addProvingConductCase(doc: JsonValue, caseName: string): JsonValue {
  const clean = caseName.trim();
  if (!clean) return doc;
  const probe = asObject(doc);
  if (!probe) return doc;
  const existing = asArray(probe.cases).map((v) => asString(v).trim());
  if (existing.includes(clean)) return doc;

  const next = cloneJson(doc);
  const root = asObject(next)!;
  const cases = asArray(root.cases);
  cases.push(clean);
  root.cases = cases;
  const transit = asArray(root.transit_cases);
  if (!transit.some((v) => asString(v).trim() === clean)) {
    transit.push(clean);
  }
  root.transit_cases = transit;
  return next;
}

/** Remove a proving conduct case from `cases[]`, `escort_cases[]`, and `transit_cases[]` (keeps >= 1 case). */
export function removeProvingConductCase(doc: JsonValue, caseName: string): JsonValue {
  const clean = caseName.trim();
  const probe = asObject(doc);
  if (!probe || !clean) return doc;
  const rawCases = asArray(probe.cases).map((v) => asString(v).trim());
  if (rawCases.length <= 1 || !rawCases.includes(clean)) return doc;

  const next = cloneJson(doc);
  const root = asObject(next)!;
  root.cases = asArray(root.cases).filter((v) => asString(v).trim() !== clean);
  root.escort_cases = asArray(root.escort_cases).filter((v) => asString(v).trim() !== clean);
  root.transit_cases = asArray(root.transit_cases).filter((v) => asString(v).trim() !== clean);
  return next;
}

export interface RelayServicePreset {
  id: string;
  label: string;
  summary: string;
  burstUnits: number;
  standardDelayS: number;
  deferredMinS: number;
  windowPeriodS: number;
  windowStartS: number;
  windowDurationS: number;
  agingS: number;
  retailStandardMinor: number;
  retailPriorityMinor: number;
  billingStandardMinor: number;
  billingPriorityMinor: number;
  billingSovereignMinor: number;
}

export const RELAY_SERVICE_PRESETS: readonly RelayServicePreset[] = [
  {
    id: "exchange_standard",
    label: "Exchange Std (1h)",
    summary: "Baseline Malapert Exchange tariff & 1h transmission window (8u burst).",
    burstUnits: 8,
    standardDelayS: 60,
    deferredMinS: 7200,
    windowPeriodS: 86400,
    windowStartS: 0,
    windowDurationS: 3600,
    agingS: 300,
    retailStandardMinor: 100,
    retailPriorityMinor: 500,
    billingStandardMinor: 2500,
    billingPriorityMinor: 10000,
    billingSovereignMinor: 50000,
  },
  {
    id: "priority_express",
    label: "Priority Express (4h)",
    summary: "Low-latency corridor dispatch with 4h daily window & 24u burst cap.",
    burstUnits: 24,
    standardDelayS: 20,
    deferredMinS: 3600,
    windowPeriodS: 86400,
    windowStartS: 0,
    windowDurationS: 14400,
    agingS: 180,
    retailStandardMinor: 150,
    retailPriorityMinor: 800,
    billingStandardMinor: 4000,
    billingPriorityMinor: 18000,
    billingSovereignMinor: 75000,
  },
  {
    id: "high_traffic_clearing",
    label: "High-Traffic (8h)",
    summary: "High-capacity clearinghouse schedule with 8h window & 64u burst cap.",
    burstUnits: 64,
    standardDelayS: 15,
    deferredMinS: 1800,
    windowPeriodS: 86400,
    windowStartS: 0,
    windowDurationS: 28800,
    agingS: 120,
    retailStandardMinor: 200,
    retailPriorityMinor: 1200,
    billingStandardMinor: 6000,
    billingPriorityMinor: 25000,
    billingSovereignMinor: 100000,
  },
];

/** Apply a canonical zero-warning Relay Service SLA & tariff schedule preset while preserving governments & metadata. */
export function applyRelayServicePreset(doc: JsonValue, presetId: string): JsonValue {
  const preset = RELAY_SERVICE_PRESETS.find((p) => p.id === presetId);
  if (!preset) return doc;
  const next = cloneJson(doc);
  const root = asObject(next);
  if (!root) return doc;

  const policy = asObject(root.policy) ?? {};
  policy.bytes_per_unit = 128;
  policy.short_message_bytes = 1024;
  policy.burst_units = preset.burstUnits;
  policy.standard_delay_s = preset.standardDelayS;
  policy.deferred_min_s = preset.deferredMinS;
  policy.window_period_s = preset.windowPeriodS;
  policy.window_start_s = preset.windowStartS;
  policy.window_duration_s = preset.windowDurationS;
  policy.aging_s = preset.agingS;
  root.policy = policy;

  const retail = asObject(root.retail) ?? {};
  retail.standard_minor = preset.retailStandardMinor;
  retail.priority_minor = preset.retailPriorityMinor;
  root.retail = retail;

  const billing = asObject(root.billing) ?? {};
  const tariff = asObject(billing.tariff) ?? {};
  tariff.standard_minor = preset.billingStandardMinor;
  tariff.priority_minor = preset.billingPriorityMinor;
  tariff.sovereign_minor = preset.billingSovereignMinor;
  billing.tariff = tariff;
  root.billing = billing;

  return next;
}

export interface RelayDailyThroughputReport {
  dailyMessages: number;
  avgMessageBytes: number;
  prioritySharePct: number;
  unitsPerMessage: number;
  totalDailyUnits: number;
  burstWindowsPerDay: number;
  windowCapacityUnits: number;
  utilizationPct: number;
  backlogUnits: number;
  congested: boolean;
  dailyRetailRevenueCr: number;
}

function roundAwayFromZero(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

/**
 * Estimate daily relay queue congestion, backlog units, and retail billing revenue
 * under a configurable message volume, average payload size, and priority share.
 */
export function estimateRelayDailyThroughput(
  doc: JsonValue,
  dailyMessages = 100,
  avgMessageBytes = 1024,
  prioritySharePct = 25,
): RelayDailyThroughputReport {
  const root = asObject(doc) ?? {};
  const policy = asObject(root.policy) ?? {};
  const retail = asObject(root.retail) ?? {};

  const msgs = Math.max(1, Math.min(100_000, Math.round(dailyMessages)));
  const avgBytes = Math.max(1, Math.min(65_536, Math.round(avgMessageBytes)));
  const priPct = Math.max(0, Math.min(100, Math.round(prioritySharePct)));

  const bytesPerUnit = Math.max(1, Math.round(asNumber(policy.bytes_per_unit, 128)));
  const burstUnits = Math.max(1, Math.round(asNumber(policy.burst_units, 8)));
  const stdDelayS = Math.max(1, Math.round(asNumber(policy.standard_delay_s, 60)));
  const winDurS = Math.max(0, Math.round(asNumber(policy.window_duration_s, 3600)));
  const rStdMinor = Math.max(0, Math.round(asNumber(retail.standard_minor, 100)));
  const rPriMinor = Math.max(0, Math.round(asNumber(retail.priority_minor, 500)));

  const unitsPerMessage = Math.max(1, Math.ceil(avgBytes / bytesPerUnit));
  const totalDailyUnits = msgs * unitsPerMessage;
  const burstWindowsPerDay = Math.floor(winDurS / stdDelayS);
  const windowCapacityUnits = burstWindowsPerDay * burstUnits;
  const backlogUnits = Math.max(0, totalDailyUnits - windowCapacityUnits);
  const utilizationPct =
    windowCapacityUnits > 0
      ? roundAwayFromZero((totalDailyUnits / windowCapacityUnits) * 1000) / 10
      : 100;
  const priorityMsgs = roundAwayFromZero((msgs * priPct) / 100);
  const standardMsgs = Math.max(0, msgs - priorityMsgs);
  const revenueMinor =
    standardMsgs * unitsPerMessage * rStdMinor + priorityMsgs * unitsPerMessage * rPriMinor;
  const dailyRetailRevenueCr = roundAwayFromZero(revenueMinor) / 100;

  return {
    dailyMessages: msgs,
    avgMessageBytes: avgBytes,
    prioritySharePct: priPct,
    unitsPerMessage,
    totalDailyUnits,
    burstWindowsPerDay,
    windowCapacityUnits,
    utilizationPct,
    backlogUnits,
    congested: backlogUnits > 0,
    dailyRetailRevenueCr,
  };
}

export type ProvingConductPresetId =
  | "standard_convoy"
  | "heavy_escort"
  | "contested_corridor";

export interface ProvingConductPreset {
  id: ProvingConductPresetId;
  shortLabel: string;
  summary: string;
  escort: string;
  carrier: string;
  core: string;
  commodity: string;
  quantity: number;
  grade: number;
  limitMassKg: number;
  limitVolL: number;
  seeds: number[];
  maximumMs: number;
  cases: string[];
  escortCases: string[];
  transitCases: string[];
}

const CANONICAL_CONDUCT_CASES = [
  "convoy",
  "escort_threat",
  "missing_charge",
  "foreign_charge",
  "hold_fire",
  "threat_stop_resume",
  "blocked_route",
  "withdraw",
];

export const PROVING_CONDUCT_PRESETS: readonly ProvingConductPreset[] = [
  {
    id: "standard_convoy",
    shortLabel: "Std Convoy",
    summary: "Shipped line-tank + carrier 1t metals convoy across 5 deterministic seeds.",
    escort: "tacsim.unit.line_tank",
    carrier: "tacsim.unit.conduct_carrier",
    core: "tacsim.core.line",
    commodity: "metals",
    quantity: 1,
    grade: 50,
    limitMassKg: 2000,
    limitVolL: 4000,
    seeds: [2350, 2351, 2352, 2353, 2354],
    maximumMs: 120000,
    cases: CANONICAL_CONDUCT_CASES,
    escortCases: ["convoy", "escort_threat", "missing_charge", "foreign_charge", "hold_fire", "withdraw"],
    transitCases: ["convoy", "missing_charge", "hold_fire", "threat_stop_resume", "blocked_route", "withdraw"],
  },
  {
    id: "heavy_escort",
    shortLabel: "Heavy Escort",
    summary: "Heavy tank escort hauling 2t structural alloys (grade 75) with extended 180s cap.",
    escort: "tacsim.unit.heavy_mk1",
    carrier: "tacsim.unit.conduct_carrier",
    core: "tacsim.core.command",
    commodity: "structural_alloys",
    quantity: 2,
    grade: 75,
    limitMassKg: 3000,
    limitVolL: 4000,
    seeds: [2350, 2351, 2352, 2353, 2354],
    maximumMs: 180000,
    cases: CANONICAL_CONDUCT_CASES,
    escortCases: ["convoy", "escort_threat", "missing_charge", "foreign_charge", "hold_fire", "blocked_route", "withdraw"],
    transitCases: ["convoy", "missing_charge", "hold_fire", "threat_stop_resume", "blocked_route", "withdraw"],
  },
  {
    id: "contested_corridor",
    shortLabel: "Contested Run",
    summary: "Full dual-role stress test across all 8 cases and 7 seeds (240s cap, crated parts).",
    escort: "tacsim.unit.line_tank",
    carrier: "tacsim.unit.conduct_carrier",
    core: "tacsim.core.line",
    commodity: "industrial_parts",
    quantity: 1,
    grade: 60,
    limitMassKg: 2000,
    limitVolL: 4000,
    seeds: [2350, 2351, 2352, 2353, 2354, 2355, 2356],
    maximumMs: 240000,
    cases: CANONICAL_CONDUCT_CASES,
    escortCases: CANONICAL_CONDUCT_CASES,
    transitCases: CANONICAL_CONDUCT_CASES,
  },
];

/** Apply a canonical zero-warning safe-conduct proving preset while preserving document metadata. */
export function applyProvingConductPreset(
  doc: JsonValue,
  presetId: ProvingConductPresetId | string,
): JsonValue {
  const preset = PROVING_CONDUCT_PRESETS.find((p) => p.id === presetId);
  if (!preset) return doc;
  const next = cloneJson(doc);
  const root = asObject(next);
  if (!root) return doc;

  root.escort = preset.escort;
  root.carrier = preset.carrier;
  root.core = preset.core;
  root.maximum_ms = preset.maximumMs;
  root.seeds = [...preset.seeds];
  root.cases = [...preset.cases];
  root.escort_cases = [...preset.escortCases];
  root.transit_cases = [...preset.transitCases];
  root.cargo = {
    compartment: "cargo",
    accepts: ["stow.bulk"],
    limits: {
      "si.mass_kg": preset.limitMassKg,
      "si.volume_l": preset.limitVolL,
    },
    commodity: preset.commodity,
    quantity: preset.quantity,
    grade: preset.grade,
  };
  return next;
}

// =========================================================================
// Unified Relay Service & Proving Conduct Readiness Scorecard &
// 1-Click 2-Format Suite Healer (PR 215, Engine #97)
// =========================================================================

export type RelayConductSuiteKind = "relay_service" | "proving_conduct";
export type RelayConductReadinessGrade = "A" | "B" | "C" | "D" | "F";

export type RelayConductReadinessFindingCode =
  | RelayServiceAuditCode
  | "MISSING_GOV_CONCESSIONS"
  | "MISSING_SCANDAL_COPY"
  | "RELAY_QUEUE_CONGESTED"
  | ProvingConductAuditCode
  | "EMPTY_CONDUCT_CASES"
  | "MISSING_ROLE_ASSIGNMENT"
  | "MISSING_CONDUCT_METADATA";

export interface RelayConductReadinessFinding {
  severity: "error" | "warning";
  code: RelayConductReadinessFindingCode;
  message: string;
  autoFixable: boolean;
}

export interface RelayConductSuiteReadinessReport {
  suiteKind: RelayConductSuiteKind;
  relayAudit: RelayServiceAuditReport | null;
  relayThroughput: RelayDailyThroughputReport | null;
  conductAudit: ProvingConductAuditReport | null;
  itemCount: number;
  baselineUtilizationPct: number;
  baselineCongested: boolean;
  escortCaseCount: number;
  transitCaseCount: number;
  totalErrors: number;
  totalWarnings: number;
  autoFixableCount: number;
  readinessScore: number;
  grade: RelayConductReadinessGrade;
  readyForRelease: boolean;
  findings: RelayConductReadinessFinding[];
  nextPriorityAction: string;
}

export interface RelayConductSuiteHealResult {
  suiteKind: RelayConductSuiteKind;
  doc: JsonValue;
  changed: boolean;
  repairedPolicyAndSchemaCount: number;
  reboundCatalogRefsCount: number;
  capacityAndRoleFixesCount: number;
  metadataAndConcessionFixesCount: number;
  totalActions: number;
  beforeScore: number;
  afterScore: number;
  beforeGrade: RelayConductReadinessGrade;
  afterGrade: RelayConductReadinessGrade;
  afterReadiness: RelayConductSuiteReadinessReport;
}

const DEFAULT_RELAY_BASELINE_MSGS = 50;
const DEFAULT_RELAY_BASELINE_BYTES = 1024;
const DEFAULT_RELAY_BASELINE_PRI_PCT = 25;

function gradeFromRelayConductScore(score: number): RelayConductReadinessGrade {
  if (score >= 90) return "A";
  if (score >= 80) return "B";
  if (score >= 70) return "C";
  if (score >= 60) return "D";
  return "F";
}

/**
 * Unified release readiness scorecard for both `relay_service` (`relays/service-v1.json`)
 * and `proving_conduct` (`proving/conduct.json`) suites.
 */
export function analyzeRelayConductSuiteReadiness(
  doc: JsonValue,
  suiteKind: RelayConductSuiteKind,
  catalog: CatalogData | null = null,
): RelayConductSuiteReadinessReport {
  const findings: RelayConductReadinessFinding[] = [];
  const root = asObject(doc) ?? {};

  if (suiteKind === "relay_service") {
    const relayRep = analyzeRelayService(doc, DEFAULT_RELAY_BASELINE_BYTES);
    const relayAudit = auditRelayServiceSla(doc, catalog);
    const relayThroughput = estimateRelayDailyThroughput(
      doc,
      DEFAULT_RELAY_BASELINE_MSGS,
      DEFAULT_RELAY_BASELINE_BYTES,
      DEFAULT_RELAY_BASELINE_PRI_PCT,
    );

    for (const f of relayAudit.findings) {
      findings.push({
        severity: f.severity,
        code: f.code,
        message: f.message,
        autoFixable: true,
      });
    }

    if (relayRep.governments.length === 0) {
      findings.push({
        severity: "warning",
        code: "MISSING_GOV_CONCESSIONS",
        message: "Relay billing declares zero port government concessions.",
        autoFixable: true,
      });
    }

    if (!relayRep.scandalTitle.trim() || !relayRep.scandalSummary.trim()) {
      findings.push({
        severity: "warning",
        code: "MISSING_SCANDAL_COPY",
        message: "Relay board scandal_title or scandal_summary copy is blank.",
        autoFixable: true,
      });
    }

    if (relayThroughput.congested) {
      findings.push({
        severity: "warning",
        code: "RELAY_QUEUE_CONGESTED",
        message: `Baseline corridor load (${relayThroughput.totalDailyUnits} u/d) exceeds daily window capacity (${relayThroughput.windowCapacityUnits} u/d, ${relayThroughput.utilizationPct}% util).`,
        autoFixable: true,
      });
    }

    let totalErrors = 0;
    let totalWarnings = 0;
    let autoFixableCount = 0;
    for (const f of findings) {
      if (f.severity === "error") totalErrors += 1;
      else totalWarnings += 1;
      if (f.autoFixable) autoFixableCount += 1;
    }
    const readinessScore = Math.max(0, 100 - totalErrors * 15 - totalWarnings * 6);
    const grade = gradeFromRelayConductScore(readinessScore);
    const readyForRelease = totalErrors === 0 && readinessScore >= 80;
    const nextPriorityAction =
      totalErrors === 0 && totalWarnings === 0
        ? "Relay service SLA, tariffs, concessions, and daily capacity are release-ready."
        : `Run Heal Relay Service to auto-repair ${autoFixableCount} SLA, tariff, concession, and capacity issue(s).`;

    return {
      suiteKind,
      relayAudit,
      relayThroughput,
      conductAudit: null,
      itemCount: relayRep.governments.length,
      baselineUtilizationPct: relayThroughput.utilizationPct,
      baselineCongested: relayThroughput.congested,
      escortCaseCount: 0,
      transitCaseCount: 0,
      totalErrors,
      totalWarnings,
      autoFixableCount,
      readinessScore,
      grade,
      readyForRelease,
      findings,
      nextPriorityAction,
    };
  }

  // Proving Conduct mode
  const conductRep = analyzeProvingConduct(doc);
  const conductAudit = auditProvingConduct(doc, catalog);
  const hasUnitsCatalog = (catalog?.units.length ?? 0) > 0;
  const hasGoodsCatalog = (catalog?.goods.length ?? 0) > 0;

  for (const f of conductAudit.findings) {
    let autoFixable = true;
    if (f.code === "UNKNOWN_ESCORT_UNIT" || f.code === "UNKNOWN_CARRIER_UNIT") {
      autoFixable = hasUnitsCatalog;
    } else if (f.code === "UNKNOWN_CARGO_COMMODITY") {
      autoFixable = hasGoodsCatalog;
    }
    findings.push({
      severity: f.severity,
      code: f.code,
      message: f.message,
      autoFixable,
    });
  }

  if (conductRep.rows.length === 0) {
    findings.push({
      severity: "error",
      code: "EMPTY_CONDUCT_CASES",
      message: "Proving conduct declares zero test cases; seed canonical convoy matrix.",
      autoFixable: true,
    });
  } else if (conductRep.escortCount === 0 || conductRep.transitCount === 0) {
    findings.push({
      severity: "warning",
      code: "MISSING_ROLE_ASSIGNMENT",
      message: `Both Escort (${conductRep.escortCount}) and Transit (${conductRep.transitCount}) roles must cover at least one proving case.`,
      autoFixable: true,
    });
  }

  const rawName = asString(root.name).trim();
  const rawCore = asString(root.core).trim();
  const rawGround = asString(root.ground).trim();
  if (!rawName || !rawCore || !rawGround) {
    findings.push({
      severity: "warning",
      code: "MISSING_CONDUCT_METADATA",
      message: "Proving conduct requires non-empty name, core, and ground identifiers.",
      autoFixable: true,
    });
  }

  let totalErrors = 0;
  let totalWarnings = 0;
  let autoFixableCount = 0;
  for (const f of findings) {
    if (f.severity === "error") totalErrors += 1;
    else totalWarnings += 1;
    if (f.autoFixable) autoFixableCount += 1;
  }
  const readinessScore = Math.max(0, 100 - totalErrors * 15 - totalWarnings * 6);
  const grade = gradeFromRelayConductScore(readinessScore);
  const readyForRelease = totalErrors === 0 && readinessScore >= 80;
  const nextPriorityAction =
    totalErrors === 0 && totalWarnings === 0
      ? "Safe-conduct convoy matrix, cargo stowage, seeds, and units are release-ready."
      : autoFixableCount > 0
        ? `Run Heal Proving Conduct to auto-repair ${autoFixableCount} unit, cargo, seed, metadata, and role-matrix issue(s).`
        : `Review remaining ${findings.length} proving conduct audit finding(s) before release.`;

  return {
    suiteKind,
    relayAudit: null,
    relayThroughput: null,
    conductAudit,
    itemCount: conductRep.rows.length,
    baselineUtilizationPct: 0,
    baselineCongested: false,
    escortCaseCount: conductRep.escortCount,
    transitCaseCount: conductRep.transitCount,
    totalErrors,
    totalWarnings,
    autoFixableCount,
    readinessScore,
    grade,
    readyForRelease,
    findings,
    nextPriorityAction,
  };
}

/**
 * 1-click 2-format suite healer for `relay_service` and `proving_conduct`.
 */
export function healRelayConductSuite(
  doc: JsonValue,
  suiteKind: RelayConductSuiteKind,
  catalog: CatalogData | null = null,
): RelayConductSuiteHealResult {
  const before = analyzeRelayConductSuiteReadiness(doc, suiteKind, catalog);
  if (typeof doc !== "object" || doc === null || Array.isArray(doc)) {
    return {
      suiteKind,
      doc,
      changed: false,
      repairedPolicyAndSchemaCount: 0,
      reboundCatalogRefsCount: 0,
      capacityAndRoleFixesCount: 0,
      metadataAndConcessionFixesCount: 0,
      totalActions: 0,
      beforeScore: before.readinessScore,
      afterScore: before.readinessScore,
      beforeGrade: before.grade,
      afterGrade: before.grade,
      afterReadiness: before,
    };
  }

  let repairedPolicyAndSchemaCount = 0;
  let reboundCatalogRefsCount = 0;
  let capacityAndRoleFixesCount = 0;
  let metadataAndConcessionFixesCount = 0;
  let workDoc: JsonValue = cloneJson(doc);

  if (suiteKind === "relay_service") {
    // Stage 1: Canonical SLA, window, tariff & duplicate-port repair
    const s1 = repairRelayServiceSla(workDoc);
    workDoc = cloneJson(s1.doc);
    repairedPolicyAndSchemaCount = s1.fixedCount;

    const root = asObject(workDoc)!;
    const billing = asObject(root.billing) ?? {};
    root.billing = billing;

    // Stage 2: Prune unknown government concession ports against catalog
    const ports = catalog?.ports ?? [];
    if (ports.length > 0 && Array.isArray(billing.governments)) {
      const knownPorts = new Set(ports.map((p) => p.id));
      const kept: JsonValue[] = [];
      for (const rawGov of billing.governments) {
        const gObj = asObject(rawGov);
        const portId = gObj ? asString(gObj.port).trim() : "";
        if (portId && !knownPorts.has(portId)) {
          reboundCatalogRefsCount += 1;
          continue;
        }
        kept.push(rawGov);
      }
      if (reboundCatalogRefsCount > 0) {
        billing.governments = kept;
      }
    }

    // Stage 3: Backfill missing scandal copy and empty concessions
    if (!asString(root.scandal_title).trim()) {
      root.scandal_title = "The Exchange congestion board";
      metadataAndConcessionFixesCount += 1;
    }
    if (!asString(root.scandal_summary).trim()) {
      root.scandal_summary =
        "Published service receipts show that the Malapert Exchange delayed Standard traffic while capacity was available.";
      metadataAndConcessionFixesCount += 1;
    }
    const curGovs = asArray(billing.governments).filter((g) => asObject(g) !== null);
    if (curGovs.length === 0) {
      const fallbackPort = ports[0]?.id ?? "ceres_port";
      billing.governments = [
        {
          port: fallbackPort,
          institution: "freeport_registry",
          government: "Port Authority",
        },
      ];
      metadataAndConcessionFixesCount += 1;
    }

    // Stage 4: Relieve baseline corridor congestion (50 msgs/day @ 1024 B)
    const tp = estimateRelayDailyThroughput(
      workDoc,
      DEFAULT_RELAY_BASELINE_MSGS,
      DEFAULT_RELAY_BASELINE_BYTES,
      DEFAULT_RELAY_BASELINE_PRI_PCT,
    );
    if (tp.congested) {
      const policy = asObject(root.policy) ?? {};
      root.policy = policy;
      const periodS = Math.max(1, Math.round(asNumber(policy.window_period_s, 86400)));
      const startS = Math.max(0, Math.round(asNumber(policy.window_start_s, 0)));
      let durS = Math.max(1, Math.round(asNumber(policy.window_duration_s, 3600)));
      let stdDelayS = Math.max(1, Math.round(asNumber(policy.standard_delay_s, 60)));
      const burstUnits = Math.max(8, Math.round(asNumber(policy.burst_units, 8)));

      const maxAvailDur = Math.max(1, periodS - startS);
      const targetDur = Math.min(maxAvailDur, Math.max(durS, 3600));
      if (targetDur > durS) {
        durS = targetDur;
        policy.window_duration_s = durS;
        capacityAndRoleFixesCount += 1;
      }
      if (stdDelayS > durS) {
        stdDelayS = Math.max(1, Math.min(60, durS));
        policy.standard_delay_s = stdDelayS;
        const curDef = Math.round(asNumber(policy.deferred_min_s, 7200));
        if (curDef <= stdDelayS) policy.deferred_min_s = stdDelayS + 3600;
        capacityAndRoleFixesCount += 1;
      }
      const burstWindows = Math.max(1, Math.floor(durS / stdDelayS));
      const neededBurst = Math.max(
        8,
        Math.min(1_000_000, Math.ceil(tp.totalDailyUnits / burstWindows)),
      );
      if (burstUnits < neededBurst) {
        policy.burst_units = neededBurst;
        capacityAndRoleFixesCount += 1;
      }
    }
  } else {
    // Proving Conduct mode
    const root = asObject(workDoc)!;

    // Stage 1: Metadata defaults
    if (!asString(root.name).trim()) {
      root.name = "safe_conduct.ground.v1";
      metadataAndConcessionFixesCount += 1;
    }
    if (!asString(root.core).trim()) {
      root.core = "tacsim.core.line";
      metadataAndConcessionFixesCount += 1;
    }
    if (!asString(root.ground).trim()) {
      root.ground = "tacsim.arena.proving_ground";
      metadataAndConcessionFixesCount += 1;
    }

    // Stage 2: Rebind unknown escort/carrier units and cargo commodity against catalog
    const units = catalog?.units ?? [];
    if (units.length > 0) {
      const knownUnits = new Set(units.map((u) => u.unit_id));
      let escort = asString(root.escort).trim();
      let carrier = asString(root.carrier).trim();
      if (!knownUnits.has(escort)) {
        const picked =
          (knownUnits.has("tacsim.unit.line_tank") ? "tacsim.unit.line_tank" : "") ||
          units.find((u) => !u.is_ship)?.unit_id ||
          units[0]!.unit_id;
        root.escort = picked;
        escort = picked;
        reboundCatalogRefsCount += 1;
      }
      if (!knownUnits.has(carrier)) {
        const picked =
          (knownUnits.has("tacsim.unit.conduct_carrier") ? "tacsim.unit.conduct_carrier" : "") ||
          units.find((u) => u.unit_id !== escort)?.unit_id ||
          units[0]!.unit_id;
        root.carrier = picked;
        reboundCatalogRefsCount += 1;
      }
    }

    const goods = catalog?.goods ?? [];
    const cargo = asObject(root.cargo);
    if (cargo && goods.length > 0) {
      const comm = asString(cargo.commodity).trim();
      if (comm && !goods.some((g) => g.id === comm)) {
        const picked = goods.find((g) => g.id === "metals")?.id ?? goods[0]!.id;
        cargo.commodity = picked;
        reboundCatalogRefsCount += 1;
      }
    }

    // Stage 3: Seed canonical 8 cases if cases array is empty
    const existingCases = asArray(root.cases)
      .map((v) => asString(v).trim())
      .filter((v) => v.length > 0);
    if (existingCases.length === 0) {
      root.cases = [...CANONICAL_CONDUCT_CASES];
      root.escort_cases = [
        "convoy",
        "escort_threat",
        "missing_charge",
        "foreign_charge",
        "hold_fire",
        "withdraw",
      ];
      root.transit_cases = [
        "convoy",
        "missing_charge",
        "hold_fire",
        "threat_stop_resume",
        "blocked_route",
        "withdraw",
      ];
      capacityAndRoleFixesCount += 1;
    }

    // Stage 4: Canonical timeout, seeds, cargo stowage/limits & role matrix repair + empty-role guard
    const s4 = repairProvingConduct(workDoc, catalog);
    workDoc = cloneJson(s4.doc);
    repairedPolicyAndSchemaCount = s4.fixedCount;

    const postRoot = asObject(workDoc)!;
    const postCases = asArray(postRoot.cases)
      .map((v) => asString(v).trim())
      .filter((v) => v.length > 0);
    if (postCases.length > 0) {
      const postEscort = asArray(postRoot.escort_cases)
        .map((v) => asString(v).trim())
        .filter((v) => v.length > 0);
      const postTransit = asArray(postRoot.transit_cases)
        .map((v) => asString(v).trim())
        .filter((v) => v.length > 0);
      if (postEscort.length === 0) {
        postRoot.escort_cases = [postCases[0]!];
        capacityAndRoleFixesCount += 1;
      }
      if (postTransit.length === 0) {
        postRoot.transit_cases = [postCases[0]!];
        capacityAndRoleFixesCount += 1;
      }
    }
  }

  const totalActions =
    repairedPolicyAndSchemaCount +
    reboundCatalogRefsCount +
    capacityAndRoleFixesCount +
    metadataAndConcessionFixesCount;
  const changed = totalActions > 0;
  const finalDoc = changed ? workDoc : doc;
  const afterReadiness = analyzeRelayConductSuiteReadiness(finalDoc, suiteKind, catalog);

  return {
    suiteKind,
    doc: finalDoc,
    changed,
    repairedPolicyAndSchemaCount,
    reboundCatalogRefsCount,
    capacityAndRoleFixesCount,
    metadataAndConcessionFixesCount,
    totalActions,
    beforeScore: before.readinessScore,
    afterScore: afterReadiness.readinessScore,
    beforeGrade: before.grade,
    afterGrade: afterReadiness.grade,
    afterReadiness,
  };
}
