// Pure DOM-free Crew Offer & Passenger Charter Contract Integrity Auditor
// covering `crew_offer`, `crew_for_hire`, and `passenger` entries (PR 54).
import type { JsonValue } from "../proto";
import type { PortCatalogEntry } from "./store";

export type CharterContractFindingCode =
  | "ORPHAN_CONTRACT_NPC"
  | "EMPTY_CREW_DUTIES"
  | "UNKNOWN_CREW_DUTY"
  | "DUPLICATE_CREW_DUTY"
  | "MISSING_CONTRACT_PORT"
  | "UNKNOWN_CONTRACT_PORT"
  | "SAME_ORIGIN_DESTINATION"
  | "INVERTED_FARE_BAND"
  | "UNFUNDED_MAX_FARE"
  | "MISSING_CHARTER_COMMAND";

const VALID_CREW_DUTIES = new Set(["mining", "combat", "recovery", "technician"]);

export interface CharterContractFinding {
  code: CharterContractFindingCode;
  severity: "error" | "warn";
  entryId: string;
  message: string;
}

export interface CrewContractSummary {
  entryId: string;
  npcId: string;
  port: string;
  duties: string[];
  missionScope: string;
}

export interface PassengerContractSummary {
  entryId: string;
  npcId: string;
  origin: string;
  destination: string;
  openingFareCr: number;
  maxFareCr: number;
  fundingCr: number;
}

export interface CharterContractAuditReport {
  crewCount: number;
  passengerCount: number;
  dutyCounts: Record<string, number>;
  totalPassengerFundingCr: number;
  crewContracts: CrewContractSummary[];
  passengerContracts: PassengerContractSummary[];
  findings: CharterContractFinding[];
  errorCount: number;
  warnCount: number;
  contractScore: number;
}

function asRecord(val: unknown): Record<string, unknown> {
  return val && typeof val === "object" && !Array.isArray(val)
    ? (val as Record<string, unknown>)
    : {};
}

function asStringList(val: unknown): string[] {
  return Array.isArray(val)
    ? val.map((v) => String(v ?? "").trim()).filter(Boolean)
    : [];
}

function normalizeLocalNpcRef(rawRef: string, manifestId: string): string {
  const trimmed = rawRef.trim();
  if (!trimmed || !manifestId) return trimmed;
  const prefix = `${manifestId}.`;
  return trimmed.startsWith(prefix) ? trimmed.slice(prefix.length) : trimmed;
}

/**
 * Audit every `crew_offer`, `crew_for_hire`, and `passenger` entry in a cast,
 * crew, or passenger pack JSON document.
 */
export function auditCharterContracts(
  doc: JsonValue | null,
  portsCatalog: readonly PortCatalogEntry[] = [],
): CharterContractAuditReport {
  const root = asRecord(doc);
  const manifest = asRecord(root.manifest);
  const manifestId = String(manifest.id ?? "").trim();
  const entries = asRecord(root.entries);

  const npcCommandsById = new Map<string, string[]>();
  for (const [id, raw] of Object.entries(entries)) {
    const e = asRecord(raw);
    if (e.kind !== "npc") continue;
    const prof = asRecord(asRecord(e.def).profile);
    npcCommandsById.set(id, asStringList(prof.command_refs));
  }

  const knownPortTokens = new Set<string>();
  for (const p of portsCatalog) {
    if (p.id) knownPortTokens.add(p.id);
    if (p.venue) knownPortTokens.add(p.venue);
    if (p.location) knownPortTokens.add(p.location);
  }

  const crewContracts: CrewContractSummary[] = [];
  const passengerContracts: PassengerContractSummary[] = [];
  const dutyCounts: Record<string, number> = {
    mining: 0,
    combat: 0,
    recovery: 0,
    technician: 0,
  };
  const findings: CharterContractFinding[] = [];
  let totalPassengerFundingCr = 0;

  for (const [entryId, raw] of Object.entries(entries)) {
    const e = asRecord(raw);
    const kind = String(e.kind ?? "");
    const def = asRecord(e.def);

    if (kind === "crew_offer" || kind === "crew_for_hire") {
      const npcId = normalizeLocalNpcRef(String(def.npc ?? ""), manifestId);
      const terms =
        kind === "crew_offer" && def.terms && typeof def.terms === "object"
          ? asRecord(def.terms)
          : def;
      const port = String(terms.port ?? "").trim();
      const duties = asStringList(terms.duties);
      const missionScope = String(terms.mission_scope ?? "crew_for_hire");

      for (const d of duties) {
        dutyCounts[d] = (dutyCounts[d] ?? 0) + 1;
      }

      crewContracts.push({ entryId, npcId, port, duties, missionScope });

      if (!npcId || !npcCommandsById.has(npcId)) {
        findings.push({
          code: "ORPHAN_CONTRACT_NPC",
          severity: "error",
          entryId,
          message: `Crew contract "${entryId}" references missing character "${npcId || "(empty)"}".`,
        });
      } else {
        const cmds = npcCommandsById.get(npcId) ?? [];
        if (!cmds.includes("+sortie") && !cmds.includes("+crew")) {
          findings.push({
            code: "MISSING_CHARTER_COMMAND",
            severity: "warn",
            entryId,
            message: `Crew character "${npcId}" lacks "+sortie" or "+crew" command ref.`,
          });
        }
      }

      if (duties.length === 0) {
        findings.push({
          code: "EMPTY_CREW_DUTIES",
          severity: "error",
          entryId,
          message: `Crew contract "${entryId}" declares zero duties.`,
        });
      } else {
        const seenDuties = new Set<string>();
        for (const d of duties) {
          if (!VALID_CREW_DUTIES.has(d)) {
            findings.push({
              code: "UNKNOWN_CREW_DUTY",
              severity: "error",
              entryId,
              message: `Crew contract "${entryId}" declares unknown duty "${d}" (expected mining, combat, recovery, or technician).`,
            });
          } else if (seenDuties.has(d)) {
            findings.push({
              code: "DUPLICATE_CREW_DUTY",
              severity: "warn",
              entryId,
              message: `Crew contract "${entryId}" lists duplicate duty "${d}".`,
            });
          } else {
            seenDuties.add(d);
          }
        }
      }
      if (knownPortTokens.size > 0 && (!port || !knownPortTokens.has(port))) {
        findings.push({
          code: "UNKNOWN_CONTRACT_PORT",
          severity: "warn",
          entryId,
          message: `Crew contract "${entryId}" port "${port || "(empty)"}" not found in corridor catalog.`,
        });
      }
    } else if (kind === "passenger") {
      const npcId = normalizeLocalNpcRef(String(def.npc ?? ""), manifestId);
      const origin = String(def.origin ?? "").trim();
      const destination = String(def.destination ?? "").trim();

      const openingMinor =
        typeof def.opening_fare_minor === "number"
          ? def.opening_fare_minor
          : typeof def.fare_minor === "number"
            ? def.fare_minor
            : 0;
      const maxMinor =
        typeof def.max_fare_minor === "number"
          ? def.max_fare_minor
          : openingMinor;
      const fundingMinor =
        typeof def.funding_minor === "number" ? def.funding_minor : maxMinor;

      const openingCr = Math.round(openingMinor / 100);
      const maxCr = Math.round(maxMinor / 100);
      const fundingCr = Math.round(fundingMinor / 100);
      totalPassengerFundingCr += Math.max(0, fundingCr);

      passengerContracts.push({
        entryId,
        npcId,
        origin,
        destination,
        openingFareCr: openingCr,
        maxFareCr: maxCr,
        fundingCr,
      });

      if (!npcId || !npcCommandsById.has(npcId)) {
        findings.push({
          code: "ORPHAN_CONTRACT_NPC",
          severity: "error",
          entryId,
          message: `Passenger contract "${entryId}" references missing character "${npcId || "(empty)"}".`,
        });
      } else {
        const cmds = npcCommandsById.get(npcId) ?? [];
        if (!cmds.includes("+passage")) {
          findings.push({
            code: "MISSING_CHARTER_COMMAND",
            severity: "warn",
            entryId,
            message: `Passenger character "${npcId}" lacks "+passage" command ref.`,
          });
        }
      }

      if (!origin || !destination) {
        findings.push({
          code: "MISSING_CONTRACT_PORT",
          severity: "error",
          entryId,
          message: `Passenger "${entryId}" requires both origin and destination ports.`,
        });
      } else if (origin === destination) {
        findings.push({
          code: "SAME_ORIGIN_DESTINATION",
          severity: "error",
          entryId,
          message: `Passenger "${entryId}" origin and destination are identical ("${origin}").`,
        });
      }
      if (openingMinor <= 0 || maxMinor < openingMinor) {
        findings.push({
          code: "INVERTED_FARE_BAND",
          severity: "error",
          entryId,
          message: `Passenger "${entryId}" opening fare (${openingCr} cr) exceeds or invalidates max fare (${maxCr} cr).`,
        });
      }
      if (fundingMinor < maxMinor) {
        findings.push({
          code: "UNFUNDED_MAX_FARE",
          severity: "error",
          entryId,
          message: `Passenger "${entryId}" max fare (${maxCr} cr) exceeds funded bankroll (${fundingCr} cr).`,
        });
      }
      if (knownPortTokens.size > 0) {
        if (origin && !knownPortTokens.has(origin)) {
          findings.push({
            code: "UNKNOWN_CONTRACT_PORT",
            severity: "warn",
            entryId,
            message: `Passenger "${entryId}" origin "${origin}" not found in corridor catalog.`,
          });
        }
        if (destination && !knownPortTokens.has(destination)) {
          findings.push({
            code: "UNKNOWN_CONTRACT_PORT",
            severity: "warn",
            entryId,
            message: `Passenger "${entryId}" destination "${destination}" not found in corridor catalog.`,
          });
        }
      }
    }
  }

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warnCount = findings.filter((f) => f.severity === "warn").length;
  const contractScore = Math.max(0, 100 - errorCount * 20 - warnCount * 8);

  return {
    crewCount: crewContracts.length,
    passengerCount: passengerContracts.length,
    dutyCounts,
    totalPassengerFundingCr,
    crewContracts,
    passengerContracts,
    findings,
    errorCount,
    warnCount,
    contractScore,
  };
}

/**
 * 1-click repair: balance inverted/unfunded passenger fare bands, fix matching
 * origin/destination, seed empty crew duties, and sync missing `+sortie`/`+passage`
 * command refs on linked characters.
 */
export function repairCharterContracts(doc: JsonValue): {
  doc: JsonValue;
  fixedCount: number;
} {
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const manifest = asRecord(clone.manifest);
  const manifestId = String(manifest.id ?? "").trim();
  const entries = asRecord(clone.entries);
  let fixedCount = 0;

  for (const raw of Object.values(entries)) {
    const e = asRecord(raw);
    const kind = String(e.kind ?? "");
    const def = asRecord(e.def);

    if (kind === "crew_offer" || kind === "crew_for_hire") {
      const terms =
        kind === "crew_offer" && def.terms && typeof def.terms === "object"
          ? asRecord(def.terms)
          : def;
      const duties = asStringList(terms.duties);
      const validUniqueDuties: string[] = [];
      for (const d of duties) {
        if (VALID_CREW_DUTIES.has(d) && !validUniqueDuties.includes(d)) {
          validUniqueDuties.push(d);
        }
      }
      if (validUniqueDuties.length === 0) {
        terms.duties = ["recovery"];
        fixedCount++;
      } else if (validUniqueDuties.length !== duties.length) {
        terms.duties = validUniqueDuties;
        fixedCount++;
      }
      const npcId = normalizeLocalNpcRef(String(def.npc ?? ""), manifestId);
      const npcEntry = asRecord(entries[npcId]);
      if (npcEntry.kind === "npc") {
        const npcDef = asRecord(npcEntry.def);
        const prof = asRecord(npcDef.profile);
        const cmds = asStringList(prof.command_refs);
        if (!cmds.includes("+sortie") && !cmds.includes("+crew")) {
          prof.command_refs = [...cmds, "+sortie"];
          npcDef.profile = prof;
          fixedCount++;
        }
      }
    } else if (kind === "passenger") {
      let origin = String(def.origin ?? "").trim();
      let dest = String(def.destination ?? "").trim();
      if (!origin) {
        origin = dest === "ceres" ? "stickney" : "ceres";
        def.origin = origin;
        fixedCount++;
      }
      if (!dest) {
        dest = origin === "ceres" ? "stickney" : "ceres";
        def.destination = dest;
        fixedCount++;
      }
      if (origin === dest) {
        def.destination = origin === "ceres" ? "stickney" : "ceres";
        fixedCount++;
      }

      if (typeof def.opening_fare_minor === "number") {
        if (def.opening_fare_minor <= 0) {
          def.opening_fare_minor = 30000;
          fixedCount++;
        }
        const openVal = Number(def.opening_fare_minor);
        let maxVal =
          typeof def.max_fare_minor === "number" ? def.max_fare_minor : openVal;
        if (maxVal < openVal) {
          maxVal = openVal;
          def.max_fare_minor = maxVal;
          fixedCount++;
        }
        if (typeof def.funding_minor === "number" && def.funding_minor < maxVal) {
          def.funding_minor = maxVal;
          fixedCount++;
        }
      } else if (typeof def.fare_minor === "number") {
        if (def.fare_minor <= 0) {
          def.fare_minor = 30000;
          fixedCount++;
        }
        const openVal = Number(def.fare_minor);
        let maxVal =
          typeof def.max_fare_minor === "number" ? def.max_fare_minor : openVal;
        if (maxVal < openVal) {
          maxVal = openVal;
          def.max_fare_minor = maxVal;
          fixedCount++;
        }
        if (typeof def.funding_minor === "number" && def.funding_minor < maxVal) {
          def.funding_minor = maxVal;
          fixedCount++;
        }
      } else {
        def.opening_fare_minor = 30000;
        fixedCount++;
        let maxVal =
          typeof def.max_fare_minor === "number" ? def.max_fare_minor : 50000;
        if (typeof def.max_fare_minor !== "number" || maxVal < 30000) {
          maxVal = Math.max(30000, maxVal);
          def.max_fare_minor = maxVal;
          fixedCount++;
        }
        if (typeof def.funding_minor === "number" && def.funding_minor < maxVal) {
          def.funding_minor = maxVal;
          fixedCount++;
        }
      }

      const npcId = normalizeLocalNpcRef(String(def.npc ?? ""), manifestId);
      const npcEntry = asRecord(entries[npcId]);
      if (npcEntry.kind === "npc") {
        const npcDef = asRecord(npcEntry.def);
        const prof = asRecord(npcDef.profile);
        const cmds = asStringList(prof.command_refs);
        if (!cmds.includes("+passage")) {
          prof.command_refs = [...cmds, "+passage"];
          npcDef.profile = prof;
          fixedCount++;
        }
      }
    }
  }

  clone.entries = entries;
  return { doc: clone as unknown as JsonValue, fixedCount };
}

export const CANONICAL_CREW_DUTIES = [
  "mining",
  "combat",
  "recovery",
  "technician",
] as const;

export type CanonicalCrewDuty = (typeof CANONICAL_CREW_DUTIES)[number];

export interface CrewDutyCoverageRow {
  duty: CanonicalCrewDuty;
  crewCount: number;
  ports: string[];
  covered: boolean;
}

export interface PassengerRouteYieldRow {
  entryId: string;
  npcId: string;
  origin: string;
  destination: string;
  openingFareCr: number;
  maxFareCr: number;
  fundingCr: number;
  negotiationHeadroomCr: number;
  headroomPct: number;
  bankrollBufferCr: number;
  hasReturnRoute: boolean;
}

export interface CharterCoverageYieldReport {
  crewCount: number;
  passengerCount: number;
  dutyRows: CrewDutyCoverageRow[];
  coveredDutyCount: number;
  missingDuties: CanonicalCrewDuty[];
  dutyCoveragePct: number;
  distinctCrewPorts: string[];
  routes: PassengerRouteYieldRow[];
  distinctDirectedRouteCount: number;
  outboundOnlyRoutes: string[];
  returnCoveragePct: number;
  totalOpeningFarePoolCr: number;
  totalMaxFarePoolCr: number;
  totalFundingPoolCr: number;
  avgOpeningFareCr: number;
  avgMaxFareCr: number;
  avgHeadroomPct: number;
  charterReadinessScore: number;
  readinessGrade: "A" | "B" | "C" | "D";
}

function roundAwayFromZeroCharter(v: number): number {
  return v >= 0 ? Math.floor(v + 0.5) : -Math.floor(-v + 0.5);
}

function round1Charter(v: number): number {
  return roundAwayFromZeroCharter(v * 10) / 10;
}

/**
 * Analyze Crew Duty Coverage across the 4 canonical duties (`mining`, `combat`,
 * `recovery`, `technician`) and Passenger Route Yield / corridor return symmetry.
 */
export function analyzeCharterCoverageAndYield(
  doc: JsonValue | null,
  portsCatalog: readonly PortCatalogEntry[] = [],
): CharterCoverageYieldReport {
  const audit = auditCharterContracts(doc, portsCatalog);

  const dutyCrewCount = new Map<CanonicalCrewDuty, number>([
    ["mining", 0],
    ["combat", 0],
    ["recovery", 0],
    ["technician", 0],
  ]);
  const dutyPortSets = new Map<CanonicalCrewDuty, Set<string>>([
    ["mining", new Set()],
    ["combat", new Set()],
    ["recovery", new Set()],
    ["technician", new Set()],
  ]);
  const allCrewPorts = new Set<string>();

  for (const c of audit.crewContracts) {
    if (c.port) allCrewPorts.add(c.port);
    const seen = new Set<string>();
    for (const d of c.duties) {
      if (!VALID_CREW_DUTIES.has(d) || seen.has(d)) continue;
      seen.add(d);
      const duty = d as CanonicalCrewDuty;
      dutyCrewCount.set(duty, (dutyCrewCount.get(duty) ?? 0) + 1);
      if (c.port) dutyPortSets.get(duty)?.add(c.port);
    }
  }

  const dutyRows: CrewDutyCoverageRow[] = CANONICAL_CREW_DUTIES.map((duty) => {
    const count = dutyCrewCount.get(duty) ?? 0;
    const ports = Array.from(dutyPortSets.get(duty) ?? []).sort((a, b) => a.localeCompare(b));
    return { duty, crewCount: count, ports, covered: count > 0 };
  });
  const missingDuties = dutyRows.filter((r) => !r.covered).map((r) => r.duty);
  const coveredDutyCount = CANONICAL_CREW_DUTIES.length - missingDuties.length;
  const dutyCoveragePct = roundAwayFromZeroCharter((coveredDutyCount / CANONICAL_CREW_DUTIES.length) * 100);
  const distinctCrewPorts = Array.from(allCrewPorts).sort((a, b) => a.localeCompare(b));

  const validDirectedSet = new Set<string>();
  for (const p of audit.passengerContracts) {
    if (p.origin && p.destination && p.origin !== p.destination) {
      validDirectedSet.add(`${p.origin}->${p.destination}`);
    }
  }

  const routes: PassengerRouteYieldRow[] = audit.passengerContracts.map((p) => {
    const headroomCr = Math.max(0, p.maxFareCr - p.openingFareCr);
    const headroomPct =
      p.openingFareCr > 0 ? round1Charter((headroomCr / p.openingFareCr) * 100) : 0;
    const hasReturnRoute =
      Boolean(p.origin) &&
      Boolean(p.destination) &&
      p.origin !== p.destination &&
      validDirectedSet.has(`${p.destination}->${p.origin}`);
    return {
      entryId: p.entryId,
      npcId: p.npcId,
      origin: p.origin,
      destination: p.destination,
      openingFareCr: p.openingFareCr,
      maxFareCr: p.maxFareCr,
      fundingCr: p.fundingCr,
      negotiationHeadroomCr: headroomCr,
      headroomPct,
      bankrollBufferCr: p.fundingCr - p.maxFareCr,
      hasReturnRoute,
    };
  });
  routes.sort(
    (a, b) =>
      a.origin.localeCompare(b.origin) ||
      a.destination.localeCompare(b.destination) ||
      a.entryId.localeCompare(b.entryId),
  );

  const outboundOnlyRoutes = Array.from(validDirectedSet)
    .filter((key) => {
      const [orig, dest] = key.split("->");
      return !validDirectedSet.has(`${dest}->${orig}`);
    })
    .sort((a, b) => a.localeCompare(b));

  const distinctDirectedRouteCount = validDirectedSet.size;
  const returnCoveragePct =
    distinctDirectedRouteCount === 0
      ? 100
      : roundAwayFromZeroCharter(
          ((distinctDirectedRouteCount - outboundOnlyRoutes.length) / distinctDirectedRouteCount) * 100,
        );

  let totalOpeningFarePoolCr = 0;
  let totalMaxFarePoolCr = 0;
  let totalFundingPoolCr = 0;
  let sumHeadroomPct = 0;
  for (const r of routes) {
    totalOpeningFarePoolCr += Math.max(0, r.openingFareCr);
    totalMaxFarePoolCr += Math.max(0, r.maxFareCr);
    totalFundingPoolCr += Math.max(0, r.fundingCr);
    sumHeadroomPct += r.headroomPct;
  }

  const avgOpeningFareCr =
    routes.length === 0 ? 0 : roundAwayFromZeroCharter(totalOpeningFarePoolCr / routes.length);
  const avgMaxFareCr =
    routes.length === 0 ? 0 : roundAwayFromZeroCharter(totalMaxFarePoolCr / routes.length);
  const avgHeadroomPct =
    routes.length === 0 ? 0 : round1Charter(sumHeadroomPct / routes.length);

  const crewGapPenalty = audit.crewCount > 0 ? missingDuties.length * 10 : 0;
  const returnGapPenalty = Math.min(30, outboundOnlyRoutes.length * 10);
  const charterReadinessScore = Math.max(
    0,
    100 - audit.errorCount * 20 - audit.warnCount * 8 - crewGapPenalty - returnGapPenalty,
  );
  const readinessGrade: "A" | "B" | "C" | "D" =
    charterReadinessScore >= 90
      ? "A"
      : charterReadinessScore >= 75
        ? "B"
        : charterReadinessScore >= 55
          ? "C"
          : "D";

  return {
    crewCount: audit.crewCount,
    passengerCount: audit.passengerCount,
    dutyRows,
    coveredDutyCount,
    missingDuties,
    dutyCoveragePct,
    distinctCrewPorts,
    routes,
    distinctDirectedRouteCount,
    outboundOnlyRoutes,
    returnCoveragePct,
    totalOpeningFarePoolCr,
    totalMaxFarePoolCr,
    totalFundingPoolCr,
    avgOpeningFareCr,
    avgMaxFareCr,
    avgHeadroomPct,
    charterReadinessScore,
    readinessGrade,
  };
}

function nextUniqueCharterKey(entries: Record<string, unknown>, base: string): string {
  if (!(base in entries)) return base;
  let n = 2;
  while (`${base}_${n}` in entries) n += 1;
  return `${base}_${n}`;
}

function slugToken(raw: string): string {
  const cleaned = raw.trim().toLowerCase().replace(/[^a-z0-9]+/g, "_").replace(/^_+|_+$/g, "");
  return cleaned || "port";
}

export interface SeedCharterCoverageOptions {
  seedMissingCrewDuties?: boolean;
  seedReturnCharters?: boolean;
  defaultPort?: string;
}

export interface SeedCharterCoverageResult {
  doc: JsonValue;
  seededCrewDuties: CanonicalCrewDuty[];
  seededReturnRoutes: string[];
  totalSeeded: number;
}

const CREW_DUTY_PROFILES: Record<
  CanonicalCrewDuty,
  { name: string; persona: string; background: string }
> = {
  mining: {
    name: "Field Drill Operator",
    persona: "A steady prospecting rig operator who checks core logs before taking a shift.",
    background: "Available at port for contracted mining sorties.",
  },
  combat: {
    name: "Armed Escort Specialist",
    persona: "A disciplined convoy guard who reviews rules of engagement before boarding.",
    background: "Available at port for contracted escort and picket duty.",
  },
  recovery: {
    name: "Salvage Recovery Lead",
    persona: "A calm winch and recovery specialist who inspects tow rigging before undocking.",
    background: "Available at port for contracted vessel and hull recovery sorties.",
  },
  technician: {
    name: "Dockyard Systems Technician",
    persona: "A methodical propulsion and hull technician with a tool roll over one shoulder.",
    background: "Available at port for contracted maintenance and field repair sorties.",
  },
};

/**
 * 1-click coverage seeder: adds canonical `npc` + `crew_offer` pairs for any missing
 * crew duties (when crew contracts exist in the pack) and canonical `npc` + `passenger`
 * return charters for any outbound-only passenger routes.
 */
export function seedMissingCharterCoverage(
  doc: JsonValue,
  options: SeedCharterCoverageOptions = {},
): SeedCharterCoverageResult {
  const seedCrew = options.seedMissingCrewDuties ?? true;
  const seedReturns = options.seedReturnCharters ?? true;
  const report = analyzeCharterCoverageAndYield(doc);
  const needsCrew = seedCrew && report.crewCount > 0 && report.missingDuties.length > 0;
  const needsReturns = seedReturns && report.outboundOnlyRoutes.length > 0;

  if (!needsCrew && !needsReturns) {
    return { doc, seededCrewDuties: [], seededReturnRoutes: [], totalSeeded: 0 };
  }

  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(clone.entries);
  clone.entries = entries;

  let roomPack = "neighborhood.ceres_freeport";
  let roomEntry = "room.c10_slack_line";
  for (const raw of Object.values(entries)) {
    const e = asRecord(raw);
    if (e.kind !== "npc") continue;
    const def = asRecord(e.def);
    if (typeof def.room_pack === "string" && def.room_pack.trim()) {
      roomPack = def.room_pack.trim();
    }
    if (typeof def.room === "string" && def.room.trim()) {
      roomEntry = def.room.trim();
    }
    break;
  }

  const primaryPort =
    report.distinctCrewPorts[0] ||
    (options.defaultPort && options.defaultPort.trim()) ||
    "ceres";

  const seededCrewDuties: CanonicalCrewDuty[] = [];
  if (needsCrew) {
    for (const duty of report.missingDuties) {
      const prof = CREW_DUTY_PROFILES[duty];
      const npcId = nextUniqueCharterKey(entries, `npc.crew_${duty}`);
      const crewId = nextUniqueCharterKey(entries, `crew.${duty}`);
      entries[npcId] = {
        kind: "npc",
        def: {
          name: prof.name,
          room_pack: roomPack,
          room: roomEntry,
          tier: "minor",
          profile: {
            persona: prof.persona,
            background: prof.background,
            speech_style: "Plain and practical.",
            interfaces: ["help"],
            command_refs: ["+sortie"],
            fallback: ["Check +sortie/crew for my standing contract terms."],
          },
          tags: ["corridor_trade"],
        },
      };
      entries[crewId] = {
        kind: "crew_offer",
        def: {
          npc: npcId,
          terms: {
            schema: 1,
            port: primaryPort,
            mission_scope: "subordinate_operator",
            duties: [duty],
          },
        },
      };
      seededCrewDuties.push(duty);
    }
  }

  const seededReturnRoutes: string[] = [];
  if (needsReturns) {
    for (const routeKey of report.outboundOnlyRoutes) {
      const [origin, dest] = routeKey.split("->");
      if (!origin || !dest) continue;
      const sample = report.routes.find((r) => r.origin === origin && r.destination === dest);
      const openMinor = Math.max(10000, (sample?.openingFareCr ?? 300) * 100);
      const maxMinor = Math.max(openMinor, (sample?.maxFareCr ?? 500) * 100);
      const slug = `${slugToken(dest)}_to_${slugToken(origin)}`;
      const npcId = nextUniqueCharterKey(entries, `npc.return_${slug}`);
      const passId = nextUniqueCharterKey(entries, `passenger.return_${slug}`);

      entries[npcId] = {
        kind: "npc",
        def: {
          name: `Return Traveler (${dest} to ${origin})`,
          room_pack: roomPack,
          room: roomEntry,
          tier: "minor",
          profile: {
            persona: `A corridor traveler seeking return passage from ${dest} back to ${origin}.`,
            background: `Finishing an assignment at ${dest} and booking a return berth to ${origin}.`,
            speech_style: "Direct and courteous.",
            interfaces: ["passenger", "help"],
            command_refs: ["+passage", "+ship"],
            fallback: [`Check +passage for my return terms from ${dest} to ${origin}.`],
          },
          tags: ["corridor_trade"],
        },
      };
      entries[passId] = {
        kind: "passenger",
        def: {
          npc: npcId,
          origin: dest,
          destination: origin,
          opening_fare_minor: openMinor,
          max_fare_minor: maxMinor,
          funding_minor: maxMinor,
        },
      };
      seededReturnRoutes.push(`${dest}->${origin}`);
    }
  }

  return {
    doc: clone as unknown as JsonValue,
    seededCrewDuties,
    seededReturnRoutes,
    totalSeeded: seededCrewDuties.length + seededReturnRoutes.length,
  };
}

// =========================================================================
// Unified Charter Contract & Passenger Economy Readiness Scorecard &
// 1-Click 4-Stage Full Charter Healer (PR 214, Engine #96)
// =========================================================================

export type CharterReadinessGrade = "A" | "B" | "C" | "D" | "F";

export type CharterReadinessFindingCode =
  | CharterContractFindingCode
  | "EMPTY_CHARTER_PACK"
  | "FLAT_FARE_BAND"
  | "MISSING_CREW_DUTY_COVERAGE"
  | "ONE_WAY_PASSENGER_CORRIDOR";

export interface CharterReadinessFinding {
  severity: "error" | "warn";
  code: CharterReadinessFindingCode;
  entryId: string;
  message: string;
  autoFixable: boolean;
}

export interface CharterPackReadinessReport {
  audit: CharterContractAuditReport;
  coverage: CharterCoverageYieldReport;
  hasCharters: boolean;
  crewCount: number;
  passengerCount: number;
  coveredDutyCount: number;
  dutyCoveragePct: number;
  returnCoveragePct: number;
  totalPassengerFundingCr: number;
  avgHeadroomPct: number;
  flatFareCount: number;
  orphanNpcCount: number;
  unknownPortCount: number;
  totalErrors: number;
  totalWarnings: number;
  autoFixableCount: number;
  readinessScore: number;
  grade: CharterReadinessGrade;
  readyForRelease: boolean;
  findings: CharterReadinessFinding[];
  nextPriorityAction: string;
}

export interface CharterPackFullHealResult {
  doc: JsonValue;
  changed: boolean;
  bootstrappedContractsCount: number;
  synthesizedNpcCount: number;
  reboundPortCount: number;
  repairedContractCount: number;
  expandedFlatFareCount: number;
  seededCoverageCount: number;
  totalActions: number;
  beforeScore: number;
  afterScore: number;
  beforeGrade: CharterReadinessGrade;
  afterGrade: CharterReadinessGrade;
}

function compareCharterOrdinal(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function gradeFromCharterScore(score: number): CharterReadinessGrade {
  if (score >= 90) return "A";
  if (score >= 80) return "B";
  if (score >= 70) return "C";
  if (score >= 60) return "D";
  return "F";
}

function collectCanonicalPorts(portsCatalog: readonly PortCatalogEntry[]): {
  canonicalPorts: string[];
  knownPortTokens: Set<string>;
} {
  const canonicalPorts: string[] = [];
  const seenCanonical = new Set<string>();
  const knownPortTokens = new Set<string>();
  for (const p of portsCatalog) {
    const id = String(p.id ?? "").trim();
    const venue = String(p.venue ?? "").trim();
    const location = String(p.location ?? "").trim();
    if (id) knownPortTokens.add(id);
    if (venue) knownPortTokens.add(venue);
    if (location) knownPortTokens.add(location);
    const primary = id || venue || location;
    if (primary && !seenCanonical.has(primary)) {
      seenCanonical.add(primary);
      canonicalPorts.push(primary);
    }
  }
  return { canonicalPorts, knownPortTokens };
}

/**
 * Unified release readiness scorecard combining contract schema/NPC/port audit,
 * flat-fare headroom checks, crew duty coverage, and passenger corridor return symmetry.
 */
export function analyzeCharterPackReadiness(
  doc: JsonValue | null,
  portsCatalog: readonly PortCatalogEntry[] = [],
): CharterPackReadinessReport {
  const audit = auditCharterContracts(doc, portsCatalog);
  const coverage = analyzeCharterCoverageAndYield(doc, portsCatalog);
  const { canonicalPorts } = collectCanonicalPorts(portsCatalog);

  const crewIds = new Set(audit.crewContracts.map((c) => c.entryId));
  const findings: CharterReadinessFinding[] = [];
  let orphanNpcCount = 0;
  let unknownPortCount = 0;

  for (const f of audit.findings) {
    if (f.code === "ORPHAN_CONTRACT_NPC") orphanNpcCount += 1;
    if (f.code === "UNKNOWN_CONTRACT_PORT") unknownPortCount += 1;

    let autoFixable = true;
    if (f.code === "UNKNOWN_CONTRACT_PORT") {
      autoFixable = crewIds.has(f.entryId)
        ? canonicalPorts.length >= 1
        : canonicalPorts.length >= 2;
    }

    findings.push({
      severity: f.severity,
      code: f.code,
      entryId: f.entryId,
      message: f.message,
      autoFixable,
    });
  }

  const hasCharters = audit.crewCount > 0 || audit.passengerCount > 0;
  if (!hasCharters) {
    findings.push({
      severity: "error",
      code: "EMPTY_CHARTER_PACK",
      entryId: "",
      message: "Pack declares zero crew or passenger contracts; bootstrap starter charters.",
      autoFixable: true,
    });
  }

  let flatFareCount = 0;
  for (const p of audit.passengerContracts) {
    if (p.openingFareCr > 0 && p.maxFareCr === p.openingFareCr) {
      flatFareCount += 1;
      findings.push({
        severity: "warn",
        code: "FLAT_FARE_BAND",
        entryId: p.entryId,
        message: `Passenger "${p.entryId}" has flat fare (${p.openingFareCr} cr) with 0% negotiation headroom.`,
        autoFixable: true,
      });
    }
  }

  if (audit.crewCount > 0) {
    for (const duty of coverage.missingDuties) {
      findings.push({
        severity: "warn",
        code: "MISSING_CREW_DUTY_COVERAGE",
        entryId: "",
        message: `No crew contract covers canonical "${duty}" duty.`,
        autoFixable: true,
      });
    }
  }

  for (const routeKey of coverage.outboundOnlyRoutes) {
    findings.push({
      severity: "warn",
      code: "ONE_WAY_PASSENGER_CORRIDOR",
      entryId: "",
      message: `Outbound passenger route "${routeKey}" lacks a return charter.`,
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
  const grade = gradeFromCharterScore(readinessScore);
  const readyForRelease = totalErrors === 0 && readinessScore >= 80;

  let nextPriorityAction: string;
  if (totalErrors === 0 && totalWarnings === 0) {
    nextPriorityAction =
      "Charter pack is release-ready with complete duty coverage, funded fares, and symmetric return routes.";
  } else if (!hasCharters) {
    nextPriorityAction =
      "Run Heal Charter Pack to bootstrap starter crew and bidirectional passenger charters.";
  } else if (autoFixableCount > 0) {
    nextPriorityAction = `Run Heal Charter Pack to auto-repair ${autoFixableCount} contract, NPC, port, fare, and coverage issue(s).`;
  } else {
    nextPriorityAction = `Review remaining ${findings.length} charter audit finding(s) before release.`;
  }

  return {
    audit,
    coverage,
    hasCharters,
    crewCount: audit.crewCount,
    passengerCount: audit.passengerCount,
    coveredDutyCount: coverage.coveredDutyCount,
    dutyCoveragePct: coverage.dutyCoveragePct,
    returnCoveragePct: coverage.returnCoveragePct,
    totalPassengerFundingCr: audit.totalPassengerFundingCr,
    avgHeadroomPct: coverage.avgHeadroomPct,
    flatFareCount,
    orphanNpcCount,
    unknownPortCount,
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
 * 1-click 4-stage full charter healer:
 * 1) Bootstrap empty charter packs + synthesize missing companion NPC entries (`ORPHAN_CONTRACT_NPC`)
 * 2) Rebind unknown/empty corridor ports against `portsCatalog` + run `repairCharterContracts`
 * 3) Expand flat passenger fare bands (`max === opening`) to +50% negotiation headroom & align funding
 * 4) Seed missing crew duties & outbound-only passenger return routes (`seedMissingCharterCoverage`)
 */
export function healCharterPackFull(
  doc: JsonValue,
  portsCatalog: readonly PortCatalogEntry[] = [],
): CharterPackFullHealResult {
  const before = analyzeCharterPackReadiness(doc, portsCatalog);
  if (typeof doc !== "object" || doc === null || Array.isArray(doc)) {
    return {
      doc,
      changed: false,
      bootstrappedContractsCount: 0,
      synthesizedNpcCount: 0,
      reboundPortCount: 0,
      repairedContractCount: 0,
      expandedFlatFareCount: 0,
      seededCoverageCount: 0,
      totalActions: 0,
      beforeScore: before.readinessScore,
      afterScore: before.readinessScore,
      beforeGrade: before.grade,
      afterGrade: before.grade,
    };
  }

  const { canonicalPorts, knownPortTokens } = collectCanonicalPorts(portsCatalog);
  const defaultOrigin = canonicalPorts[0] ?? "ceres";
  const defaultDest =
    canonicalPorts[1] ?? (defaultOrigin === "ceres" ? "stickney" : "ceres");

  let workDoc: JsonValue = JSON.parse(JSON.stringify(doc)) as JsonValue;
  const workRoot = workDoc as Record<string, unknown>;
  if (
    typeof workRoot.entries !== "object" ||
    workRoot.entries === null ||
    Array.isArray(workRoot.entries)
  ) {
    workRoot.entries = {};
  }
  const entries = workRoot.entries as Record<string, unknown>;
  const manifest = asRecord(workRoot.manifest);
  const manifestId = String(manifest.id ?? "").trim();

  // Locate canonical room anchor from first NPC in ordinal key order.
  let roomPack = "neighborhood.ceres_freeport";
  let roomEntry = "room.c10_slack_line";
  for (const id of Object.keys(entries).sort(compareCharterOrdinal)) {
    const e = asRecord(entries[id]);
    if (e.kind !== "npc") continue;
    const d = asRecord(e.def);
    if (typeof d.room_pack === "string" && d.room_pack.trim()) {
      roomPack = d.room_pack.trim();
    }
    if (typeof d.room === "string" && d.room.trim()) {
      roomEntry = d.room.trim();
    }
    break;
  }

  let bootstrappedContractsCount = 0;
  let synthesizedNpcCount = 0;
  let reboundPortCount = 0;

  // Stage 1a: Bootstrap empty charter pack
  if (!before.hasCharters) {
    const crewNpcId = nextUniqueCharterKey(entries, "npc.crew_recovery");
    const crewId = nextUniqueCharterKey(entries, "crew.recovery");
    const prof = CREW_DUTY_PROFILES.recovery;
    entries[crewNpcId] = {
      kind: "npc",
      def: {
        name: prof.name,
        room_pack: roomPack,
        room: roomEntry,
        tier: "minor",
        profile: {
          persona: prof.persona,
          background: prof.background,
          speech_style: "Plain and practical.",
          interfaces: ["help"],
          command_refs: ["+sortie"],
          fallback: ["Check +sortie/crew for my standing contract terms."],
        },
        tags: ["corridor_trade"],
      },
    };
    entries[crewId] = {
      kind: "crew_offer",
      def: {
        npc: crewNpcId,
        terms: {
          schema: 1,
          port: defaultOrigin,
          mission_scope: "subordinate_operator",
          duties: ["recovery"],
        },
      },
    };

    const passNpcId = nextUniqueCharterKey(entries, "npc.passenger_starter");
    const passId = nextUniqueCharterKey(entries, "passenger.starter");
    entries[passNpcId] = {
      kind: "npc",
      def: {
        name: `Corridor Traveler (${defaultOrigin} to ${defaultDest})`,
        room_pack: roomPack,
        room: roomEntry,
        tier: "minor",
        profile: {
          persona: `A steady traveler seeking passage from ${defaultOrigin} to ${defaultDest}.`,
          background: `Wrapping up work at ${defaultOrigin} and booking a berth to ${defaultDest}.`,
          speech_style: "Direct and courteous.",
          interfaces: ["passenger", "help"],
          command_refs: ["+passage", "+ship"],
          fallback: [`Check +passage for my current fare terms to ${defaultDest}.`],
        },
        tags: ["corridor_trade"],
      },
    };
    entries[passId] = {
      kind: "passenger",
      def: {
        npc: passNpcId,
        origin: defaultOrigin,
        destination: defaultDest,
        opening_fare_minor: 30000,
        max_fare_minor: 50000,
        funding_minor: 50000,
      },
    };
    bootstrappedContractsCount = 2;
  }

  // Stage 1b: Synthesize missing companion NPC entries (`ORPHAN_CONTRACT_NPC`)
  for (const entryId of Object.keys(entries).sort(compareCharterOrdinal)) {
    const e = asRecord(entries[entryId]);
    const kind = String(e.kind ?? "");
    if (kind !== "crew_offer" && kind !== "crew_for_hire" && kind !== "passenger") {
      continue;
    }
    if (typeof e.def !== "object" || e.def === null || Array.isArray(e.def)) {
      e.def = {};
    }
    const def = e.def as Record<string, unknown>;
    const rawNpc = String(def.npc ?? "").trim();
    const localNpcId = normalizeLocalNpcRef(rawNpc, manifestId);
    const existingNpc = localNpcId ? asRecord(entries[localNpcId]) : null;
    if (!localNpcId || !existingNpc || existingNpc.kind !== "npc") {
      const canUseLocal = Boolean(localNpcId) && !(localNpcId in entries);
      const targetNpcId = canUseLocal
        ? localNpcId
        : nextUniqueCharterKey(entries, `npc.${slugToken(entryId)}`);
      const isPass = kind === "passenger";
      entries[targetNpcId] = {
        kind: "npc",
        def: {
          name: isPass ? `Charter Passenger (${entryId})` : `Contract Crew (${entryId})`,
          room_pack: roomPack,
          room: roomEntry,
          tier: "minor",
          profile: {
            persona: isPass
              ? "A punctual corridor traveler reviewing berth availability."
              : "A practical contracted operator waiting for sortie orders.",
            background: isPass
              ? "Booked for independent corridor passage."
              : "Available at port for contracted sortie duties.",
            speech_style: "Plain and direct.",
            interfaces: isPass ? ["passenger", "help"] : ["help"],
            command_refs: isPass ? ["+passage", "+ship"] : ["+sortie"],
            fallback: [
              isPass
                ? "Check +passage for my current travel terms."
                : "Check +sortie/crew for my standing contract terms.",
            ],
          },
          tags: ["corridor_trade"],
        },
      };
      def.npc = targetNpcId;
      synthesizedNpcCount += 1;
    }
  }

  // Stage 2a: Rebind unknown/empty corridor ports against `portsCatalog`
  if (knownPortTokens.size > 0) {
    for (const entryId of Object.keys(entries).sort(compareCharterOrdinal)) {
      const e = asRecord(entries[entryId]);
      const kind = String(e.kind ?? "");
      const def = asRecord(e.def);
      if ((kind === "crew_offer" || kind === "crew_for_hire") && canonicalPorts.length >= 1) {
        const terms =
          kind === "crew_offer" && def.terms && typeof def.terms === "object" && !Array.isArray(def.terms)
            ? (def.terms as Record<string, unknown>)
            : def;
        const port = String(terms.port ?? "").trim();
        if (!port || !knownPortTokens.has(port)) {
          terms.port = canonicalPorts[0];
          reboundPortCount += 1;
        }
      } else if (kind === "passenger" && canonicalPorts.length >= 2) {
        let origin = String(def.origin ?? "").trim();
        let dest = String(def.destination ?? "").trim();
        if (!origin || !knownPortTokens.has(origin)) {
          origin = canonicalPorts.find((p) => p !== dest) ?? canonicalPorts[0]!;
          def.origin = origin;
          reboundPortCount += 1;
        }
        if (!dest || !knownPortTokens.has(dest) || dest === origin) {
          dest = canonicalPorts.find((p) => p !== origin) ?? canonicalPorts[1]!;
          def.destination = dest;
          reboundPortCount += 1;
        }
      }
    }
  }

  // Stage 2b: Canonical contract schema, duties, fares & command refs repair
  const s2 = repairCharterContracts(workDoc);
  workDoc = s2.doc;
  const repairedContractCount = s2.fixedCount;

  // Stage 3: Expand flat fare bands (`max === opening`) to +50% negotiation headroom
  let expandedFlatFareCount = 0;
  const s3Clone = JSON.parse(JSON.stringify(workDoc)) as Record<string, unknown>;
  const s3Entries = asRecord(s3Clone.entries);
  for (const entryId of Object.keys(s3Entries).sort(compareCharterOrdinal)) {
    const e = asRecord(s3Entries[entryId]);
    if (e.kind !== "passenger") continue;
    const def = asRecord(e.def);
    const openMinor =
      typeof def.opening_fare_minor === "number"
        ? def.opening_fare_minor
        : typeof def.fare_minor === "number"
          ? def.fare_minor
          : 0;
    const maxMinor =
      typeof def.max_fare_minor === "number" ? def.max_fare_minor : openMinor;
    const openCr = Math.round(openMinor / 100);
    const maxCr = Math.round(maxMinor / 100);
    if (openCr > 0 && maxCr === openCr) {
      const nextMaxMinor = Math.max(
        openMinor + 10000,
        roundAwayFromZeroCharter(openMinor * 1.5),
      );
      def.max_fare_minor = nextMaxMinor;
      if (typeof def.funding_minor !== "number" || def.funding_minor < nextMaxMinor) {
        def.funding_minor = nextMaxMinor;
      }
      expandedFlatFareCount += 1;
    }
  }
  if (expandedFlatFareCount > 0) {
    workDoc = s3Clone as unknown as JsonValue;
  }

  // Stage 4: Seed missing crew duties & outbound-only passenger return routes
  const s4 = seedMissingCharterCoverage(workDoc, {
    seedMissingCrewDuties: true,
    seedReturnCharters: true,
    defaultPort: defaultOrigin,
  });
  workDoc = s4.doc;
  const seededCoverageCount = s4.totalSeeded;

  const totalActions =
    bootstrappedContractsCount +
    synthesizedNpcCount +
    reboundPortCount +
    repairedContractCount +
    expandedFlatFareCount +
    seededCoverageCount;
  const changed = totalActions > 0;
  const finalDoc = changed ? workDoc : doc;
  const after = analyzeCharterPackReadiness(finalDoc, portsCatalog);

  return {
    doc: finalDoc,
    changed,
    bootstrappedContractsCount,
    synthesizedNpcCount,
    reboundPortCount,
    repairedContractCount,
    expandedFlatFareCount,
    seededCoverageCount,
    totalActions,
    beforeScore: before.readinessScore,
    afterScore: after.readinessScore,
    beforeGrade: before.grade,
    afterGrade: after.grade,
  };
}
