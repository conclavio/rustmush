/**
 * Wave O: Pure state folder and safe command builder for the Isidis operation (`+operation`), until doc 53 unit CL.60
 * gives it a feed. The factions and the territory of the World window come from `port.network` (`worldFeeds.ts`).
 */

export interface WorldClockEntry {
  title: string;
  filled: number;
  segments: number;
  faction: string;
  completed: boolean;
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

export interface WorldAffairsState {
  operation: OperationSnapshot;
  captureStream: "none" | "operation";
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
    operation: emptyOperationSnapshot(),
    captureStream: "none",
    opSection: "body",
  };
}

const OP_ACTIVE_RE = /^The Isidis operation\s+\(operation\s+(\d+)\):/i;
const OP_DECISION_RE =
  /stands\s+at\s+(\d+)\s*t\s+of\s+(.+?)\s+when\s+the\s+window\s+closes\.(?:\s*It\s+holds\s+(\d+)\s*t\s+now\.)?/i;
const OP_CLOCK_RE = /^(.+?)\s+\(([^)]+)\):\s*(\d+)\s+of\s+(\d+)(,\s*filled)?\.?$/i;
const OP_HAUL_RE =
  /^Haul\s+(\d+)\s+for\s+the\s+Freeport:\s*(.+?);\s*pays\s+(.+?)\.\s*Take\s+it\s+at\s+([^:]+):/i;
const OP_ESCORT_RE =
  /^Escort\s+(\d+)\s+for\s+the\s+Freeport:\s*(.+?);\s*pays\s+(.+?)\.\s*Take\s+it\s+at\s+([^:]+):/i;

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

function foldSingleWorldAffairsLine(
  state: WorldAffairsState,
  rawLine: string,
): { next: WorldAffairsState; changed: boolean } {
  if (!rawLine || !rawLine.trim()) return { next: state, changed: false };
  const indented = rawLine.length >= 2 && rawLine[0] === " " && rawLine[1] === " ";
  const trimmed = rawLine.trim();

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

  switch (state.captureStream) {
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
): { next: WorldAffairsState; changed: boolean } {
  if (!rawBlock || !rawBlock.trim()) return { next: current, changed: false };
  let state = current;
  let anyChanged = false;
  for (const line of rawBlock.replace(/\r\n/g, "\n").split("\n")) {
    const res = foldSingleWorldAffairsLine(state, line);
    state = res.next;
    if (res.changed) anyChanged = true;
  }
  return { next: state, changed: anyChanged };
}
