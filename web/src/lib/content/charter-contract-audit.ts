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

  // The game matches a contract on the port's venue, never on its entry id or its location.
  const venues = new Set(portsCatalog.map((p) => p.venue).filter(Boolean));
  const unknownPort = (port: string): string => {
    const venue = portsCatalog.find((p) => p.id === port || p.location === port)?.venue;
    return venue
      ? `"${port}" is not a venue; the game looks for "${venue}"`
      : `"${port || "(empty)"}" not found in corridor catalog`;
  };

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
      if (venues.size > 0 && !venues.has(port)) {
        findings.push({
          code: "UNKNOWN_CONTRACT_PORT",
          severity: "warn",
          entryId,
          message: `Crew contract "${entryId}" port ${unknownPort(port)}.`,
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
      if (venues.size > 0) {
        if (origin && !venues.has(origin)) {
          findings.push({
            code: "UNKNOWN_CONTRACT_PORT",
            severity: "warn",
            entryId,
            message: `Passenger "${entryId}" origin ${unknownPort(origin)}.`,
          });
        }
        if (destination && !venues.has(destination)) {
          findings.push({
            code: "UNKNOWN_CONTRACT_PORT",
            severity: "warn",
            entryId,
            message: `Passenger "${entryId}" destination ${unknownPort(destination)}.`,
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

// =========================================================================
// Charter pack advice: contracts, duty coverage and return trips in one report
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
  /** Always 0: no charter fault has an automatic mend. */
  autoFixableCount: number;
  readinessScore: number;
  grade: CharterReadinessGrade;
  readyForRelease: boolean;
  findings: CharterReadinessFinding[];
  nextPriorityAction: string;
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

  const findings: CharterReadinessFinding[] = [];
  let orphanNpcCount = 0;
  let unknownPortCount = 0;

  for (const f of audit.findings) {
    if (f.code === "ORPHAN_CONTRACT_NPC") orphanNpcCount += 1;
    if (f.code === "UNKNOWN_CONTRACT_PORT") unknownPortCount += 1;

    findings.push(f);
  }

  const hasCharters = audit.crewCount > 0 || audit.passengerCount > 0;
  if (!hasCharters) {
    findings.push({
      severity: "error",
      code: "EMPTY_CHARTER_PACK",
      entryId: "",
      message: "Pack declares zero crew or passenger contracts.",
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
      });
    }
  }

  for (const routeKey of coverage.outboundOnlyRoutes) {
    findings.push({
      severity: "warn",
      code: "ONE_WAY_PASSENGER_CORRIDOR",
      entryId: "",
      message: `Passenger route "${routeKey}" has no return trip in this pack.`,
    });
  }

  let totalErrors = 0;
  let totalWarnings = 0;
  for (const f of findings) {
    if (f.severity === "error") totalErrors += 1;
    else totalWarnings += 1;
  }

  const readinessScore = Math.max(0, 100 - totalErrors * 15 - totalWarnings * 6);
  const grade = gradeFromCharterScore(readinessScore);
  const readyForRelease = totalErrors === 0 && readinessScore >= 80;

  let nextPriorityAction: string;
  if (totalErrors === 0 && totalWarnings === 0) {
    nextPriorityAction = "This audit found nothing to change.";
  } else {
    nextPriorityAction = `Review ${findings.length} charter audit finding(s).`;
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
    autoFixableCount: 0,
    readinessScore,
    grade,
    readyForRelease,
    findings,
    nextPriorityAction,
  };
}

// The charter heals are withdrawn: they invented routes, people, duties and fares (ruling
// Q-53-21). The NPC Studio still has their buttons, so these change nothing until those go.

export function repairCharterContracts(doc: JsonValue): { doc: JsonValue; fixedCount: number } {
  return { doc, fixedCount: 0 };
}

export function seedMissingCharterCoverage(doc: JsonValue, _options: { defaultPort: string }) {
  const none: string[] = [];
  return { doc, seededCrewDuties: none, seededReturnRoutes: none, totalSeeded: 0 };
}

export function healCharterPackFull(doc: JsonValue, _ports: readonly PortCatalogEntry[]) {
  return {
    doc,
    changed: false,
    totalActions: 0,
    beforeGrade: "",
    beforeScore: 0,
    afterGrade: "",
    afterScore: 0,
  };
}

// =========================================================================
// Multi-Pack Passenger, Crew & Corridor Traffic Charter Portfolio Matrix
// (PR 276 / Engine #158)
// =========================================================================

export type CharterPortfolioFindingCode =
  | "EMPTY_CHARTER_PORTFOLIO"
  | "CHARTER_PACK_INTEGRITY_ERROR"
  | "DUPLICATE_CHARTER_MANIFEST_VERSION"
  | "DUPLICATE_CHARTER_NPC_ID"
  | "UNROUTABLE_PASSENGER_CORRIDOR_LEG"
  | "ONE_WAY_PASSENGER_CORRIDOR"
  | "MISSING_CREW_DUTY_COVERAGE"
  | "FLAT_PASSENGER_FARE_BAND"
  | "MISSING_CREW_OFFER_PACK"
  | "MISSING_PASSENGER_CHARTER_PACK";

export interface CharterPortfolioPackInput {
  packId: string;
  doc: JsonValue;
}

export interface CharterPortfolioFinding {
  severity: "error" | "warning";
  code: CharterPortfolioFindingCode;
  targetId: string;
  message: string;
}

export interface CharterPortfolioPackRow {
  packId: string;
  manifestId: string;
  manifestVersion: number;
  isHistoricalSnapshot: boolean;
  crewCount: number;
  passengerCount: number;
  totalPassengerFundingCr: number;
  contractScore: number;
  grade: CharterReadinessGrade;
  readyForRelease: boolean;
  errorCount: number;
  warningCount: number;
}

export interface CatalogCharterPortfolioReport {
  totalCharterPacks: number;
  activePackCount: number;
  historicalSnapshotCount: number;
  readyPackCount: number;
  blockedPackCount: number;
  corridorPacksLinked: number;
  activeCrewCount: number;
  activePassengerCount: number;
  totalActiveFundingCr: number;
  coveredDuties: string[];
  missingDuties: string[];
  activeRouteLegs: string[];
  oneWayRouteLegs: string[];
  returnSymmetryPct: number;
  routablePassengerCount: number;
  unroutablePassengerCount: number;
  distinctActivePorts: string[];
  errorCount: number;
  warningCount: number;
  portfolioScore: number;
  grade: CharterReadinessGrade;
  packs: CharterPortfolioPackRow[];
  findings: CharterPortfolioFinding[];
  summary: string;
  markdownReport: string;
}

const CANONICAL_PORTFOLIO_DUTIES: readonly string[] = [
  "combat",
  "mining",
  "recovery",
  "technician",
];

/** Returns true if `doc` contains at least one `crew_offer`, `crew_for_hire`, or `passenger` entry. */
export function isCharterPortfolioPackDoc(doc: JsonValue | null | undefined): boolean {
  if (!doc || typeof doc !== "object" || Array.isArray(doc)) return false;
  const entries = (doc as Record<string, unknown>).entries;
  if (!entries || typeof entries !== "object" || Array.isArray(entries)) return false;
  for (const raw of Object.values(entries as Record<string, unknown>)) {
    const e = asRecord(raw);
    const kind = String(e.kind ?? "");
    if ((kind === "crew_offer" || kind === "crew_for_hire" || kind === "passenger") && typeof e.def === "object" && e.def !== null && !Array.isArray(e.def)) {
      return true;
    }
  }
  return false;
}

function isCorridorLaneDoc(doc: JsonValue | null | undefined): boolean {
  if (!doc || typeof doc !== "object" || Array.isArray(doc)) return false;
  const entries = (doc as Record<string, unknown>).entries;
  if (!entries || typeof entries !== "object" || Array.isArray(entries)) return false;
  for (const raw of Object.values(entries as Record<string, unknown>)) {
    const e = asRecord(raw);
    const kind = String(e.kind ?? "");
    if ((kind === "port" || kind === "route") && typeof e.def === "object" && e.def !== null && !Array.isArray(e.def)) {
      return true;
    }
  }
  return false;
}

function canReachCorridorLoc(
  adj: Map<string, Set<string>>,
  start: string,
  goal: string,
): boolean {
  if (!start || !goal) return false;
  if (start === goal) return true;
  const visited = new Set<string>([start]);
  const queue: string[] = [start];
  while (queue.length > 0) {
    const cur = queue.shift()!;
    const neighbors = adj.get(cur);
    if (!neighbors) continue;
    for (const nxt of neighbors) {
      if (nxt === goal) return true;
      if (!visited.has(nxt)) {
        visited.add(nxt);
        queue.push(nxt);
      }
    }
  }
  return false;
}

/**
 * Cross-audits multi-pack passenger charters (`passengers/*.json`), crew hire packs
 * (`crew/*.json`), and optional corridor lane packs (`lane/*.json`) for bidirectional
 * return symmetry, corridor flight routability, fleet crew duty coverage, duplicate
 * manifest/NPC detection, and preserved historical snapshot awareness.
 */
export function auditCatalogCharterPortfolio(
  inputs: readonly CharterPortfolioPackInput[],
  portsCatalog: readonly PortCatalogEntry[] = [],
): CatalogCharterPortfolioReport {
  const effectivePorts: PortCatalogEntry[] = [...portsCatalog];
  const tokenToVenue = new Map<string, string>();
  const tokenToLocation = new Map<string, string>();
  const corridorAdj = new Map<string, Set<string>>();
  let corridorPacksLinked = 0;
  let corridorRouteCount = 0;

  const registerPortAliases = (id: string, venue: string, location: string): void => {
    const canonVenue = venue || id || location;
    const canonLoc = location || id || venue;
    for (const tok of [id, venue, location]) {
      if (!tok) continue;
      if (!tokenToVenue.has(tok) && canonVenue) tokenToVenue.set(tok, canonVenue);
      if (!tokenToLocation.has(tok) && canonLoc) tokenToLocation.set(tok, canonLoc);
    }
  };

  for (const p of portsCatalog) {
    registerPortAliases(
      String(p.id ?? "").trim(),
      String(p.venue ?? "").trim(),
      String(p.location ?? "").trim(),
    );
  }

  interface StagedCharterPack {
    packId: string;
    manifestId: string;
    manifestVersion: number;
    doc: JsonValue;
  }
  const charterPacks: StagedCharterPack[] = [];
  const maxVersionByManifest = new Map<string, number>();
  const manifestVersionOwners = new Map<string, string[]>();

  for (let i = 0; i < inputs.length; i++) {
    const inp = inputs[i];
    if (!inp || !inp.doc) continue;

    if (isCorridorLaneDoc(inp.doc)) {
      corridorPacksLinked += 1;
      const laneEntries = asRecord((inp.doc as Record<string, unknown>).entries);
      for (const eid of Object.keys(laneEntries).sort(compareCharterOrdinal)) {
        const raw = asRecord(laneEntries[eid]);
        const kind = String(raw.kind ?? "");
        const def = asRecord(raw.def);
        if (kind === "port") {
          const venue = String(def.venue ?? "").trim();
          const loc = String(def.location ?? "").trim();
          registerPortAliases(eid, venue, loc);
          effectivePorts.push({
            id: eid,
            venue: venue || eid,
            location: loc || eid,
            area: "",
            rooms: {},
            orgs: [],
            vendors: [],
          });
        } else if (kind === "route") {
          const fromLoc = String(def.from ?? "").trim();
          const toLoc = String(def.to ?? "").trim();
          if (fromLoc && toLoc) {
            corridorRouteCount += 1;
            const set = corridorAdj.get(fromLoc) ?? new Set<string>();
            set.add(toLoc);
            corridorAdj.set(fromLoc, set);
          }
        }
      }
    }

    if (!isCharterPortfolioPackDoc(inp.doc)) continue;

    const root = asRecord(inp.doc);
    const manifest = asRecord(root.manifest);
    const manifestId = String(manifest.id ?? "").trim();
    const rawVer = Number(manifest.version ?? 0);
    const manifestVersion = Number.isFinite(rawVer) && rawVer > 0 ? Math.floor(rawVer) : 0;
    const trimmedPackId = (inp.packId ?? "").trim();
    const packId = trimmedPackId || manifestId || `charter_${i + 1}`;

    charterPacks.push({ packId, manifestId, manifestVersion, doc: inp.doc });

    if (manifestId) {
      if (manifestVersion > 0) {
        const curMax = maxVersionByManifest.get(manifestId) ?? 0;
        if (manifestVersion > curMax) maxVersionByManifest.set(manifestId, manifestVersion);
      }
      const verKey = `${manifestId}@v${manifestVersion}`;
      const owners = manifestVersionOwners.get(verKey) ?? [];
      owners.push(packId);
      manifestVersionOwners.set(verKey, owners);
    }
  }

  const findings: CharterPortfolioFinding[] = [];
  const packRows: CharterPortfolioPackRow[] = [];

  for (const [verKey, owners] of [...manifestVersionOwners.entries()].sort(([a], [b]) =>
    compareCharterOrdinal(a, b),
  )) {
    if (owners.length > 1) {
      const sortedOwners = [...owners].sort(compareCharterOrdinal);
      findings.push({
        severity: "error",
        code: "DUPLICATE_CHARTER_MANIFEST_VERSION",
        targetId: verKey,
        message: `Duplicate charter manifest '${verKey}' declared across packs: ${sortedOwners.join(", ")}.`,
      });
    }
  }

  let historicalSnapshotCount = 0;
  let activeCrewCount = 0;
  let activePassengerCount = 0;
  let totalActiveFundingCr = 0;
  let routablePassengerCount = 0;
  let unroutablePassengerCount = 0;

  const activeDutySeen = new Set<string>();
  const activePortsSet = new Set<string>();
  const activeNpcOwners = new Map<string, string[]>();
  const activeLegSet = new Set<string>();
  const activeLegPairs = new Map<string, { origin: string; dest: string }>();

  for (const cp of charterPacks) {
    let isHistoricalSnapshot = false;
    if (cp.manifestId && cp.manifestVersion > 0) {
      const maxVer = maxVersionByManifest.get(cp.manifestId) ?? cp.manifestVersion;
      if (cp.manifestVersion < maxVer) {
        isHistoricalSnapshot = true;
        historicalSnapshotCount += 1;
      }
    }

    const audit = auditCharterContracts(cp.doc, effectivePorts);
    const readyForRelease = audit.errorCount === 0 && audit.contractScore >= 80;

    if (!isHistoricalSnapshot && audit.errorCount > 0) {
      findings.push({
        severity: "error",
        code: "CHARTER_PACK_INTEGRITY_ERROR",
        targetId: cp.packId,
        message: `Charter pack '${cp.packId}' has ${audit.errorCount} contract integrity error(s) (score ${audit.contractScore}%).`,
      });
    }

    if (!isHistoricalSnapshot) {
      activeCrewCount += audit.crewCount;
      activePassengerCount += audit.passengerCount;
      totalActiveFundingCr += audit.totalPassengerFundingCr;

      const entries = asRecord(asRecord(cp.doc).entries);
      for (const eid of Object.keys(entries).sort(compareCharterOrdinal)) {
        const e = asRecord(entries[eid]);
        if (e.kind === "npc") {
          const owners = activeNpcOwners.get(eid) ?? [];
          owners.push(cp.packId);
          activeNpcOwners.set(eid, owners);
        }
      }

      for (const crew of audit.crewContracts) {
        const pTok = tokenToVenue.get(crew.port) ?? crew.port;
        if (pTok) activePortsSet.add(pTok);
        for (const d of crew.duties) {
          if (VALID_CREW_DUTIES.has(d)) activeDutySeen.add(d);
        }
      }

      for (const pass of audit.passengerContracts) {
        const origVenue = tokenToVenue.get(pass.origin) ?? pass.origin;
        const destVenue = tokenToVenue.get(pass.destination) ?? pass.destination;
        if (origVenue) activePortsSet.add(origVenue);
        if (destVenue) activePortsSet.add(destVenue);

        if (pass.openingFareCr > 0 && pass.maxFareCr === pass.openingFareCr) {
          findings.push({
            severity: "warning",
            code: "FLAT_PASSENGER_FARE_BAND",
            targetId: `${cp.packId}:${pass.entryId}`,
            message: `Passenger '${pass.entryId}' (${cp.packId}) has a flat fare band (${pass.openingFareCr} cr) with zero negotiation headroom.`,
          });
        }

        if (origVenue && destVenue && origVenue !== destVenue) {
          const legKey = `${origVenue}->${destVenue}`;
          activeLegSet.add(legKey);
          activeLegPairs.set(legKey, { origin: origVenue, dest: destVenue });
        }

        if (corridorRouteCount > 0 && pass.origin && pass.destination && pass.origin !== pass.destination) {
          const fromLoc = tokenToLocation.get(pass.origin) ?? pass.origin;
          const toLoc = tokenToLocation.get(pass.destination) ?? pass.destination;
          if (canReachCorridorLoc(corridorAdj, fromLoc, toLoc)) {
            routablePassengerCount += 1;
          } else {
            unroutablePassengerCount += 1;
            findings.push({
              severity: "error",
              code: "UNROUTABLE_PASSENGER_CORRIDOR_LEG",
              targetId: `${cp.packId}:${pass.entryId}`,
              message: `Passenger '${pass.entryId}' (${cp.packId}) route '${pass.origin} -> ${pass.destination}' has no connected corridor flight path.`,
            });
          }
        }
      }
    }

    packRows.push({
      packId: cp.packId,
      manifestId: cp.manifestId,
      manifestVersion: cp.manifestVersion,
      isHistoricalSnapshot,
      crewCount: audit.crewCount,
      passengerCount: audit.passengerCount,
      totalPassengerFundingCr: audit.totalPassengerFundingCr,
      contractScore: audit.contractScore,
      grade: gradeFromCharterScore(audit.contractScore),
      readyForRelease,
      errorCount: audit.errorCount,
      warningCount: audit.warnCount,
    });
  }

  for (const [npcId, owners] of [...activeNpcOwners.entries()].sort(([a], [b]) =>
    compareCharterOrdinal(a, b),
  )) {
    if (owners.length > 1) {
      const sortedOwners = [...owners].sort(compareCharterOrdinal);
      findings.push({
        severity: "error",
        code: "DUPLICATE_CHARTER_NPC_ID",
        targetId: npcId,
        message: `Duplicate active charter character '${npcId}' declared across packs: ${sortedOwners.join(", ")}.`,
      });
    }
  }

  const totalCharterPacks = packRows.length;
  const activePackCount = totalCharterPacks - historicalSnapshotCount;
  const readyPackCount = packRows.filter((p) => p.readyForRelease).length;
  const blockedPackCount = totalCharterPacks - readyPackCount;
  const coveredDuties = CANONICAL_PORTFOLIO_DUTIES.filter((d) => activeDutySeen.has(d));
  const missingDuties = CANONICAL_PORTFOLIO_DUTIES.filter((d) => !activeDutySeen.has(d));
  const activeRouteLegs = [...activeLegSet].sort(compareCharterOrdinal);
  const oneWayRouteLegs: string[] = [];

  for (const legKey of activeRouteLegs) {
    const pair = activeLegPairs.get(legKey)!;
    const reverseKey = `${pair.dest}->${pair.origin}`;
    if (!activeLegSet.has(reverseKey)) {
      oneWayRouteLegs.push(legKey);
      findings.push({
        severity: "warning",
        code: "ONE_WAY_PASSENGER_CORRIDOR",
        targetId: legKey,
        message: `Passenger corridor leg '${pair.origin} -> ${pair.dest}' has no active return passenger charter.`,
      });
    }
  }

  const returnSymmetryPct =
    activeRouteLegs.length === 0
      ? 100
      : roundAwayFromZeroCharter(
          ((activeRouteLegs.length - oneWayRouteLegs.length) / activeRouteLegs.length) * 100,
        );

  if (totalCharterPacks === 0) {
    findings.push({
      severity: "error",
      code: "EMPTY_CHARTER_PORTFOLIO",
      targetId: "portfolio",
      message: "No valid passenger charter or crew offer packs were supplied to audit.",
    });
  } else {
    if (activeCrewCount > 0) {
      for (const d of missingDuties) {
        findings.push({
          severity: "warning",
          code: "MISSING_CREW_DUTY_COVERAGE",
          targetId: d,
          message: `Crew roster has zero active '${d}' duty offers across the portfolio.`,
        });
      }
      if (activePassengerCount === 0) {
        findings.push({
          severity: "warning",
          code: "MISSING_PASSENGER_CHARTER_PACK",
          targetId: "passengers",
          message: "Charter portfolio defines crew offers without any active passenger charter packs.",
        });
      }
    } else if (activePassengerCount > 0) {
      findings.push({
        severity: "warning",
        code: "MISSING_CREW_OFFER_PACK",
        targetId: "crew",
        message: "Charter portfolio defines passenger charters without any active crew offer packs.",
      });
    }
  }

  packRows.sort(
    (a, b) =>
      (a.isHistoricalSnapshot ? 1 : 0) - (b.isHistoricalSnapshot ? 1 : 0) ||
      (a.readyForRelease ? 1 : 0) - (b.readyForRelease ? 1 : 0) ||
      a.contractScore - b.contractScore ||
      b.errorCount - a.errorCount ||
      compareCharterOrdinal(a.packId, b.packId),
  );

  findings.sort(
    (a, b) =>
      (a.severity === "error" ? 0 : 1) - (b.severity === "error" ? 0 : 1) ||
      compareCharterOrdinal(a.code, b.code) ||
      compareCharterOrdinal(a.targetId, b.targetId) ||
      compareCharterOrdinal(a.message, b.message),
  );

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.length - errorCount;
  const portfolioScore =
    totalCharterPacks === 0
      ? 0
      : Math.max(0, Math.min(100, 100 - errorCount * 16 - warningCount * 5));
  const grade = gradeFromCharterScore(portfolioScore);
  const distinctActivePorts = [...activePortsSet].sort(compareCharterOrdinal);

  const summary = `Charter portfolio: advice score ${portfolioScore}% · ${readyPackCount}/${totalCharterPacks} packs without errors (${historicalSnapshotCount} hist) · ${activeCrewCount} crew (${coveredDuties.length}/4 duties) · ${activePassengerCount} passengers (${returnSymmetryPct}% return, ${totalActiveFundingCr} cr) · ${errorCount}e/${warningCount}w`;

  const coveredStr = coveredDuties.length > 0 ? coveredDuties.join(", ") : "none";
  const portsStr = distinctActivePorts.length > 0 ? distinctActivePorts.join(", ") : "none";
  const mdLines: string[] = [
    "## Multi-Pack Passenger, Crew & Corridor Charter Portfolio Matrix",
    "",
    `- **Advice score:** ${portfolioScore}% — ${errorCount} error(s), ${warningCount} warning(s)`,
    `- **Packs:** ${totalCharterPacks} charter pack(s) (${activePackCount} active, ${historicalSnapshotCount} historical, ${readyPackCount}/${totalCharterPacks} without errors) · ${corridorPacksLinked} corridor pack(s) linked`,
    `- **Workforce & Travel:** ${activeCrewCount} active crew (${coveredDuties.length}/4 duties: ${coveredStr}) · ${activePassengerCount} active passenger(s) (${totalActiveFundingCr} cr total funding, ${returnSymmetryPct}% return symmetry)`,
    `- **Corridor Reach:** ${distinctActivePorts.length} active port(s) (${portsStr}) · ${routablePassengerCount} routable / ${unroutablePassengerCount} unroutable legs`,
  ];

  if (packRows.length > 0) {
    mdLines.push(
      "",
      "### Charter Packs (Weakest First)",
      "",
      "| Pack | Version | Crew | Passengers | Funding (cr) | Score | Status |",
      "| :--- | :---: | :---: | :---: | :---: | :---: | :---: |",
    );
    for (const pr of packRows) {
      const verStr = pr.manifestVersion > 0 ? `v${pr.manifestVersion}` : "-";
      const status = pr.isHistoricalSnapshot ? "historical" : pr.errorCount === 0 ? "no errors" : "has errors";
      mdLines.push(
        `| \`${pr.packId}\` | ${verStr} | ${pr.crewCount} | ${pr.passengerCount} | ${pr.totalPassengerFundingCr} | ${pr.contractScore}% | ${status} |`,
      );
    }
  }

  if (findings.length > 0) {
    mdLines.push("", "### Findings", "");
    for (const f of findings) {
      mdLines.push(`- **[${f.severity.toUpperCase()} / ${f.code}]** ${f.message}`);
    }
  }

  return {
    totalCharterPacks,
    activePackCount,
    historicalSnapshotCount,
    readyPackCount,
    blockedPackCount,
    corridorPacksLinked,
    activeCrewCount,
    activePassengerCount,
    totalActiveFundingCr,
    coveredDuties,
    missingDuties,
    activeRouteLegs,
    oneWayRouteLegs,
    returnSymmetryPct,
    routablePassengerCount,
    unroutablePassengerCount,
    distinctActivePorts,
    errorCount,
    warningCount,
    portfolioScore,
    grade,
    packs: packRows,
    findings,
    summary,
    markdownReport: mdLines.join("\n"),
  };
}
