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
