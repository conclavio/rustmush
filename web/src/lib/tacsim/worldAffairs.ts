/**
 * Wave O: Pure state folders, parsers, and safe command builders for Corridor World Affairs
 * (`+factions`, `+faction <name>`, `+standing`, `+clocks`, `+territory`, `+operation`, `+chronicle`).
 */

export interface WorldFactionEntry {
  name: string;
  knownMembers: number;
  isMember: boolean;
  memberTitle: string;
  isHiddenStaff: boolean;
  hasStanding: boolean;
  standingBand: string;
  standingScore: number;
}

export interface StandingCauseReceipt {
  delta: number;
  reason: string;
  cause: string;
  voided: boolean;
}

export interface WorldClockEntry {
  title: string;
  filled: number;
  segments: number;
  faction: string;
  completed: boolean;
}

export interface TerritoryHoldingEntry {
  holder: string;
  kind: string;
  sinceDate: string;
  contestedBy: string[];
}

export interface TerritoryRegionEntry {
  name: string;
  isUnclaimed: boolean;
  mapFootprint: string;
  holdings: TerritoryHoldingEntry[];
}

export interface OperationWorkOffer {
  kind: "haul" | "escort" | "bid";
  jobId: string;
  summary: string;
  pay: string;
  venue: string;
  command?: string;
}

export interface OperationSnapshot {
  hasData: boolean;
  isActive: boolean;
  operationId: string;
  headline: string;
  stake: string;
  windowLine: string;
  decisionRule: string;
  tankFarmCurrentT: number | null;
  tankFarmThresholdT: number | null;
  tankFarmGood: string;
  holderLine: string;
  clocks: WorldClockEntry[];
  openWork: OperationWorkOffer[];
  pastOperations: string[];
}

export interface ChronicleEventEntry {
  summary: string;
  entities: string[];
  retconned: boolean;
}

export type WorldCaptureStream =
  | "none"
  | "factions"
  | "clocks"
  | "territory"
  | "chronicle"
  | "operation"
  | "dossier"
  | "receipts";

export interface WorldAffairsState {
  factions: WorldFactionEntry[];
  clocks: WorldClockEntry[];
  territories: TerritoryRegionEntry[];
  operation: OperationSnapshot;
  chronicle: ChronicleEventEntry[];
  chronicleArchivePage: number | null;
  chronicleNotice: string;
  selectedFactionName: string;
  selectedFactionDossierLines: string[];
  selectedFactionReceipts: StandingCauseReceipt[];
  captureStream: WorldCaptureStream;
  opSection: "body" | "work" | "past";
}

export function emptyOperationSnapshot(): OperationSnapshot {
  return {
    hasData: false,
    isActive: false,
    operationId: "",
    headline: "",
    stake: "",
    windowLine: "",
    decisionRule: "",
    tankFarmCurrentT: null,
    tankFarmThresholdT: null,
    tankFarmGood: "propellant",
    holderLine: "",
    clocks: [],
    openWork: [],
    pastOperations: [],
  };
}

export function emptyWorldAffairsState(): WorldAffairsState {
  return {
    factions: [],
    clocks: [],
    territories: [],
    operation: emptyOperationSnapshot(),
    chronicle: [],
    chronicleArchivePage: null,
    chronicleNotice: "",
    selectedFactionName: "",
    selectedFactionDossierLines: [],
    selectedFactionReceipts: [],
    captureStream: "none",
    opSection: "body",
  };
}

const FACTION_LIST_RE =
  /^(.+?)(?:\s+\[HIDDEN\])?\s+\((\d+)\s+known\s+members?\)(?:\s+[—-]\s+you\s+are\s+(.+))?$/i;
const STANDING_ROW_RE = /^([^:]{2,72}):\s*([A-Za-z][A-Za-z -]{1,30})\s*\(([+-]?\d+)\)\.?$/;
const STANDING_RECEIPT_RE = /^([+-]\d+):\s*(.+?)\s+\[([^\]]+)\](\s+\(voided\))?$/i;
const CLOCK_ROW_RE = /^(.+?)\s+\[(\d+)\/(\d+)\]\s+[—-]\s+(.+)$/;
const TERRITORY_ROW_RE = /^(.+?)\s+[—-]\s+(.+)$/;
const TERRITORY_MAP_RE = /\s+\[map:\s*([^\]]+)\]\s*$/i;
// Review B-16: `since_date()` contains a comma (e.g. "March 1, 2350", `mush-faction/src/data.rs:521-524`).
const TERRITORY_HOLD_RE =
  /^(.+?)\s+\(([^,()]+?)\s+since\s+(.+?)(?:,\s*contested\s+by\s+([^)]+))?\)$/i;
const OP_ACTIVE_RE = /^The Isidis operation\s+\(operation\s+(\d+)\):/i;
const OP_DECISION_RE =
  /stands\s+at\s+(\d+)\s*t\s+of\s+(.+?)\s+when\s+the\s+window\s+closes\.(?:\s*It\s+holds\s+(\d+)\s*t\s+now\.)?/i;
const OP_CLOCK_RE = /^(.+?)\s+\(([^)]+)\):\s*(\d+)\s+of\s+(\d+)(,\s*filled)?\.?$/i;
const OP_HAUL_RE =
  /^Haul\s+(\d+)\s+for\s+the\s+Freeport:\s*(.+?);\s*pays\s+(.+?)\.\s*Take\s+it\s+at\s+([^:]+):/i;
const OP_ESCORT_RE =
  /^Escort\s+(\d+)\s+for\s+the\s+Freeport:\s*(.+?);\s*pays\s+(.+?)\.\s*Take\s+it\s+at\s+([^:]+):/i;
const CHRONICLE_ARCHIVE_RE = /^Previously,\s+in\s+the\s+chronicle\s+\(archive\s+page\s+(\d+)\):/i;
const CHRONICLE_ENTITIES_RE = /\s+\[([^\]]+)\]\s*$/;
const SAFE_FACTION_NAME_RE = /^[A-Za-z0-9][A-Za-z0-9 .,'&_-]{0,63}$/;

export function sanitizeFactionName(raw: string): string {
  const trimmed = (raw ?? "").trim();
  if (!SAFE_FACTION_NAME_RE.test(trimmed)) return "";
  return trimmed;
}

export function buildFactionInspectCommand(factionName: string): string | null {
  const safe = sanitizeFactionName(factionName);
  return safe ? `+faction ${safe}` : null;
}

export function buildStandingInspectCommand(factionName: string): string | null {
  const safe = sanitizeFactionName(factionName);
  return safe ? `+standing ${safe}` : null;
}

export function buildOperationAcceptCommand(
  offer: OperationWorkOffer,
  hullId: string | null | undefined,
): string | null {
  const job = (offer.jobId ?? "").trim();
  if (!/^\d+$/.test(job)) return null;
  if (offer.kind === "haul") return `+haul/accept ${job}`;
  if (offer.kind === "bid") return `+market/sell ${job}=all`;
  const rawHull = (hullId ?? "").trim();
  if (rawHull) {
    const normalized = rawHull.startsWith("#") ? rawHull : `#${rawHull}`;
    if (/^#\d+$/.test(normalized)) {
      return `+escort/accept ${job} with=${normalized}`;
    }
  }
  return `+escort/accept ${job}`;
}

export function normalizeStandingPercent(score: number): number {
  const clamped = Math.max(-100, Math.min(100, score));
  return Math.round(((clamped + 100) / 200) * 100);
}

export function standingTone(
  score: number,
  band: string,
): "allied" | "warm" | "neutral" | "cold" | "hostile" {
  const b = (band ?? "").trim().toLowerCase();
  if (score >= 60 || b.includes("allied") || b.includes("devoted") || b.includes("champion")) {
    return "allied";
  }
  if (score >= 25 || b.includes("trusted") || b.includes("warm") || b.includes("friendly")) {
    return "warm";
  }
  if (score <= -50 || b.includes("hostile") || b.includes("enemy") || b.includes("hated")) {
    return "hostile";
  }
  if (score <= -15 || b.includes("cold") || b.includes("unfriendly") || b.includes("wary")) {
    return "cold";
  }
  return "neutral";
}

export function selectWorldFaction(
  current: WorldAffairsState,
  factionName: string,
): WorldAffairsState {
  const safe = sanitizeFactionName(factionName);
  if (!safe) return current;
  return {
    ...current,
    selectedFactionName: safe,
    selectedFactionDossierLines: [],
    selectedFactionReceipts: [],
  };
}

function upsertFaction(
  list: WorldFactionEntry[],
  name: string,
  updater: (entry: WorldFactionEntry) => WorldFactionEntry,
): WorldFactionEntry[] {
  const idx = list.findIndex((f) => f.name.toLowerCase() === name.toLowerCase());
  if (idx >= 0) {
    const next = list.slice();
    next[idx] = updater(next[idx]!);
    return next;
  }
  const created: WorldFactionEntry = {
    name,
    knownMembers: 0,
    isMember: false,
    memberTitle: "",
    isHiddenStaff: false,
    hasStanding: false,
    standingBand: "",
    standingScore: 0,
  };
  return [...list, updater(created)];
}

function foldSingleWorldAffairsLine(
  state: WorldAffairsState,
  rawLine: string,
): { next: WorldAffairsState; changed: boolean } {
  if (!rawLine || !rawLine.trim()) return { next: state, changed: false };
  const indented = rawLine.length >= 2 && rawLine[0] === " " && rawLine[1] === " ";
  const trimmed = rawLine.trim();

  if (trimmed === "Factions:") {
    return {
      next: {
        ...state,
        captureStream: "factions",
        factions: state.factions.map((f) => ({ ...f, knownMembers: 0 })),
      },
      changed: true,
    };
  }
  if (trimmed === "No factions are known.") {
    return { next: { ...state, captureStream: "none", factions: [] }, changed: true };
  }

  if (trimmed === "Faction clocks you know of:") {
    return { next: { ...state, captureStream: "clocks", clocks: [] }, changed: true };
  }
  if (trimmed === "You know of no active faction clocks.") {
    return { next: { ...state, captureStream: "none", clocks: [] }, changed: true };
  }

  if (trimmed === "Territory:") {
    return { next: { ...state, captureStream: "territory", territories: [] }, changed: true };
  }
  if (trimmed === "No territory is mapped.") {
    return { next: { ...state, captureStream: "none", territories: [] }, changed: true };
  }

  if (trimmed === "Previously, in the chronicle:") {
    return {
      next: {
        ...state,
        captureStream: "chronicle",
        chronicle: [],
        chronicleArchivePage: null,
        chronicleNotice: "",
      },
      changed: true,
    };
  }
  const archMatch = CHRONICLE_ARCHIVE_RE.exec(trimmed);
  if (archMatch) {
    const page = Number.parseInt(archMatch[1] ?? "0", 10);
    return {
      next: {
        ...state,
        captureStream: "chronicle",
        chronicle: [],
        chronicleArchivePage: Number.isFinite(page) ? page : 0,
        chronicleNotice: "",
      },
      changed: true,
    };
  }
  if (trimmed === "The chronicle is empty so far.") {
    return {
      next: {
        ...state,
        captureStream: "none",
        chronicle: [],
        chronicleArchivePage: null,
        chronicleNotice: trimmed,
      },
      changed: true,
    };
  }
  if (
    trimmed.startsWith("Nothing of the chronicle is archived yet") ||
    trimmed === "No such archive page." ||
    trimmed.startsWith("Reading archive page ")
  ) {
    return { next: { ...state, chronicleNotice: trimmed }, changed: true };
  }

  const opActive = OP_ACTIVE_RE.exec(trimmed);
  if (opActive || trimmed.startsWith("No operation is declared at Isidis.")) {
    return {
      next: {
        ...state,
        captureStream: "operation",
        opSection: "body",
        operation: {
          ...emptyOperationSnapshot(),
          hasData: true,
          isActive: Boolean(opActive),
          operationId: opActive?.[1] ?? "",
          headline: trimmed,
        },
      },
      changed: true,
    };
  }

  if (!indented) {
    const standing = STANDING_ROW_RE.exec(trimmed);
    if (standing) {
      const fName = (standing[1] ?? "").trim();
      const band = (standing[2] ?? "").trim();
      const score = Number.parseInt(standing[3] ?? "0", 10) || 0;
      const factions = upsertFaction(state.factions, fName, (f) => ({
        ...f,
        hasStanding: true,
        standingBand: band,
        standingScore: score,
      }));
      const matchesSelected =
        state.selectedFactionName.length > 0 &&
        state.selectedFactionName.toLowerCase() === fName.toLowerCase();
      return {
        next: {
          ...state,
          factions,
          selectedFactionReceipts: matchesSelected ? [] : state.selectedFactionReceipts,
          captureStream: matchesSelected ? "receipts" : state.captureStream,
        },
        changed: true,
      };
    }

    if (
      state.selectedFactionName.length > 0 &&
      (trimmed.toLowerCase() === state.selectedFactionName.toLowerCase() ||
        trimmed.toLowerCase().startsWith(`${state.selectedFactionName.toLowerCase()}  (also known as `))
    ) {
      return {
        next: {
          ...state,
          captureStream: "dossier",
          selectedFactionDossierLines: [trimmed],
        },
        changed: true,
      };
    }
  }

  switch (state.captureStream) {
    case "factions": {
      if (!indented) return { next: { ...state, captureStream: "none" }, changed: false };
      const m = FACTION_LIST_RE.exec(trimmed);
      if (!m) return { next: state, changed: false };
      const name = (m[1] ?? "").trim();
      const count = Number.parseInt(m[2] ?? "0", 10) || 0;
      const rawRole = (m[3] ?? "").trim();
      const hidden = trimmed.includes("[HIDDEN]");
      const factions = upsertFaction(state.factions, name, (f) => ({
        ...f,
        knownMembers: count,
        isHiddenStaff: hidden,
        isMember: rawRole.length > 0,
        memberTitle: rawRole.toLowerCase() === "a member" ? "Member" : rawRole,
      }));
      return { next: { ...state, factions }, changed: true };
    }

    case "clocks": {
      if (!indented) return { next: { ...state, captureStream: "none" }, changed: false };
      const m = CLOCK_ROW_RE.exec(trimmed);
      if (!m) return { next: state, changed: false };
      const filled = Number.parseInt(m[2] ?? "0", 10) || 0;
      const segments = Math.max(1, Number.parseInt(m[3] ?? "1", 10) || 1);
      const entry: WorldClockEntry = {
        title: (m[1] ?? "").trim(),
        filled,
        segments,
        faction: (m[4] ?? "").trim(),
        completed: filled >= segments,
      };
      return { next: { ...state, clocks: [...state.clocks, entry] }, changed: true };
    }

    case "territory": {
      if (!indented) return { next: { ...state, captureStream: "none" }, changed: false };
      const m = TERRITORY_ROW_RE.exec(trimmed);
      if (!m) return { next: state, changed: false };
      const name = (m[1] ?? "").trim();
      let rest = (m[2] ?? "").trim();
      let mapFootprint = "";
      const mm = TERRITORY_MAP_RE.exec(rest);
      if (mm) {
        mapFootprint = (mm[1] ?? "").trim();
        rest = rest.slice(0, mm.index).trim();
      }
      const isUnclaimed = rest.toLowerCase() === "unclaimed";
      const holdings: TerritoryHoldingEntry[] = [];
      if (!isUnclaimed) {
        for (const rawPart of rest.split(";")) {
          const part = rawPart.trim();
          if (!part) continue;
          const hm = TERRITORY_HOLD_RE.exec(part);
          if (hm) {
            const contestRaw = hm[4] ?? "";
            holdings.push({
              holder: (hm[1] ?? "").trim(),
              kind: (hm[2] ?? "").trim(),
              sinceDate: (hm[3] ?? "").trim(),
              contestedBy: contestRaw
                ? contestRaw
                    .split(",")
                    .map((c) => c.trim())
                    .filter(Boolean)
                : [],
            });
          } else {
            holdings.push({ holder: part, kind: "", sinceDate: "", contestedBy: [] });
          }
        }
      }
      const region: TerritoryRegionEntry = { name, isUnclaimed, mapFootprint, holdings };
      return { next: { ...state, territories: [...state.territories, region] }, changed: true };
    }

    case "chronicle": {
      if (!indented) return { next: { ...state, captureStream: "none" }, changed: false };
      if (trimmed.toLowerCase().startsWith("(nothing you may see")) {
        return { next: { ...state, chronicleNotice: trimmed }, changed: true };
      }
      let body = trimmed;
      let retconned = false;
      if (body.toLowerCase().endsWith("(retconned)")) {
        retconned = true;
        body = body.slice(0, body.length - "(retconned)".length).trim();
      }
      let entities: string[] = [];
      const em = CHRONICLE_ENTITIES_RE.exec(body);
      if (em) {
        entities = (em[1] ?? "")
          .split(",")
          .map((e) => e.trim())
          .filter(Boolean);
        body = body.slice(0, em.index).trim();
      }
      if (!body) return { next: state, changed: false };
      return {
        next: {
          ...state,
          chronicle: [...state.chronicle, { summary: body, entities, retconned }],
        },
        changed: true,
      };
    }

    case "dossier": {
      if (!indented) return { next: { ...state, captureStream: "none" }, changed: false };
      if (state.selectedFactionDossierLines.length >= 32) {
        return { next: state, changed: false };
      }
      return {
        next: {
          ...state,
          selectedFactionDossierLines: [...state.selectedFactionDossierLines, trimmed],
        },
        changed: true,
      };
    }

    case "receipts": {
      if (!indented) return { next: { ...state, captureStream: "none" }, changed: false };
      const rm = STANDING_RECEIPT_RE.exec(trimmed);
      if (!rm) return { next: { ...state, captureStream: "none" }, changed: false };
      const receipt: StandingCauseReceipt = {
        delta: Number.parseInt(rm[1] ?? "0", 10) || 0,
        reason: (rm[2] ?? "").trim(),
        cause: (rm[3] ?? "").trim(),
        voided: Boolean(rm[4]),
      };
      return {
        next: {
          ...state,
          selectedFactionReceipts: [...state.selectedFactionReceipts, receipt],
        },
        changed: true,
      };
    }

    case "operation": {
      const op = state.operation;
      if (trimmed === "Clocks:") {
        return { next: { ...state, opSection: "body" }, changed: true };
      }
      if (trimmed === "Work for it:") {
        return { next: { ...state, opSection: "work" }, changed: true };
      }
      if (trimmed === "Past operations:") {
        return { next: { ...state, opSection: "past" }, changed: true };
      }
      if (trimmed.startsWith("Isidis now:")) {
        return {
          next: {
            ...state,
            opSection: "body",
            operation: { ...op, holderLine: trimmed.slice("Isidis now:".length).trim() },
          },
          changed: true,
        };
      }
      if (!indented) {
        return { next: { ...state, captureStream: "none" }, changed: false };
      }
      if (trimmed.startsWith("The stake:")) {
        return {
          next: {
            ...state,
            operation: { ...op, stake: trimmed.slice("The stake:".length).trim() },
          },
          changed: true,
        };
      }
      if (
        trimmed.startsWith("Declared ") ||
        trimmed.startsWith("Notice runs:") ||
        trimmed.startsWith("The window is open:") ||
        trimmed.startsWith("Decided:")
      ) {
        return {
          next: { ...state, operation: { ...op, windowLine: trimmed } },
          changed: true,
        };
      }
      if (trimmed.startsWith("How it is decided:")) {
        const dm = OP_DECISION_RE.exec(trimmed);
        const threshold = dm?.[1] ? Number.parseInt(dm[1], 10) : op.tankFarmThresholdT;
        const good = dm?.[2] ? dm[2].trim() : op.tankFarmGood;
        const current = dm?.[3] ? Number.parseInt(dm[3], 10) : op.tankFarmCurrentT;
        return {
          next: {
            ...state,
            operation: {
              ...op,
              decisionRule: trimmed.slice("How it is decided:".length).trim(),
              tankFarmThresholdT: Number.isFinite(threshold ?? NaN) ? threshold : null,
              tankFarmGood: good,
              tankFarmCurrentT: Number.isFinite(current ?? NaN) ? current : null,
            },
          },
          changed: true,
        };
      }
      if (state.opSection === "past") {
        return {
          next: {
            ...state,
            operation: { ...op, pastOperations: [...op.pastOperations, trimmed] },
          },
          changed: true,
        };
      }
      if (state.opSection === "work") {
        if (/^No job is posted for it now\.?$/i.test(trimmed)) {
          return { next: state, changed: true };
        }
        // Review B-182: Parse `"The Republic's bid: ... Sell into it there: +market/sell <id>=<qty>"` (`op_page.rs:518-533`).
        const bidM =
          /^The Republic's bid:\s*(.+?)\s+at\s+(.+?)\s+a\s+tonne\s+at\s+([^.]+)\.\s*Sell into it there:\s*(\+market\/sell\s+(\d+)=<qty>)/i.exec(
            trimmed,
          );
        if (bidM) {
          const offer: OperationWorkOffer = {
            kind: "bid",
            jobId: bidM[5] ?? "",
            summary: `Republic's bid: ${(bidM[1] ?? "").trim()}`,
            pay: `${(bidM[2] ?? "").trim()}/t`,
            venue: (bidM[3] ?? "").trim(),
            command: (bidM[4] ?? "").trim(),
          };
          return {
            next: { ...state, operation: { ...op, openWork: [...op.openWork, offer] } },
            changed: true,
          };
        }
        const hm = OP_HAUL_RE.exec(trimmed);
        if (hm) {
          const offer: OperationWorkOffer = {
            kind: "haul",
            jobId: hm[1] ?? "",
            summary: (hm[2] ?? "").trim(),
            pay: (hm[3] ?? "").trim(),
            venue: (hm[4] ?? "").trim(),
          };
          return {
            next: { ...state, operation: { ...op, openWork: [...op.openWork, offer] } },
            changed: true,
          };
        }
        const em = OP_ESCORT_RE.exec(trimmed);
        if (em) {
          const offer: OperationWorkOffer = {
            kind: "escort",
            jobId: em[1] ?? "",
            summary: (em[2] ?? "").trim(),
            pay: (em[3] ?? "").trim(),
            venue: (em[4] ?? "").trim(),
          };
          return {
            next: { ...state, operation: { ...op, openWork: [...op.openWork, offer] } },
            changed: true,
          };
        }
        return { next: state, changed: false };
      }

      if (/^No clock is running\b/i.test(trimmed) || /^[^:]+:\s*not running\.?$/i.test(trimmed)) {
        return { next: state, changed: true };
      }
      const cm = OP_CLOCK_RE.exec(trimmed);
      if (cm) {
        const filled = Number.parseInt(cm[3] ?? "0", 10) || 0;
        const segments = Math.max(1, Number.parseInt(cm[4] ?? "1", 10) || 1);
        const clock: WorldClockEntry = {
          title: (cm[1] ?? "").trim(),
          faction: (cm[2] ?? "").trim(),
          filled,
          segments,
          completed: Boolean(cm[5]) || filled >= segments,
        };
        return {
          next: { ...state, operation: { ...op, clocks: [...op.clocks, clock] } },
          changed: true,
        };
      }
      return { next: state, changed: false };
    }

    default:
      return { next: state, changed: false };
  }
}

export function foldWorldAffairsOutput(
  current: WorldAffairsState,
  rawBlock: string,
): WorldAffairsState | null {
  if (!rawBlock || !rawBlock.trim()) return null;
  let state = current;
  let anyChanged = false;
  for (const line of rawBlock.replace(/\r\n/g, "\n").split("\n")) {
    const res = foldSingleWorldAffairsLine(state, line);
    state = res.next;
    if (res.changed) anyChanged = true;
  }
  return anyChanged ? state : null;
}
