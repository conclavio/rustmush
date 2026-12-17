/**
 * Wave V: Pure state folders, parsers, and safe command builders for:
 * - Tactical Ground Field & ROE (`+field`, `+field/mark`, `+field/fire`, `+field/void`)
 * - Dray-P Terrain Vehicle Rig Bay (`+tv`, `/lease`, `/lease escort`, `/<n> board|leave|posture|lease return|plan clear`, `/bay`, `/quiet`)
 */

export interface FieldPartyMarkEntry {
  partyLetter: string;
  mark: string;
}

export type RigLeaseStatus = "active" | "past_term" | "forfeit" | "ended" | "empty" | "unlisted";

export interface TerrainRigSlotEntry {
  slot: number;
  isEmpty: boolean;
  mark: string;
  where: string;
  chargePct: number;
  leaseStatus: RigLeaseStatus;
  leaseDetail: string;
  hopper: string;
}

export interface FieldAndRigsState {
  hasFieldCheck: boolean;
  inField: boolean;
  fieldOrdinal: string;
  fieldSite: string;
  myPartyLetter: string;
  partiesCount: number;
  friendlyFireVoidPending: boolean;
  friendlyFireAlert: string;
  fieldNotice: string;
  partyMarks: FieldPartyMarkEntry[];

  hasRigsData: boolean;
  quietSoundings: boolean;
  pendingLeasePreviewCmd: string;
  pendingLeasePreviewText: string;
  pendingReturnSlot: number;
  pendingReturnPreviewText: string;
  rigsNotice: string;
  rigs: TerrainRigSlotEntry[];
}

export function emptyFieldAndRigsState(): FieldAndRigsState {
  return {
    hasFieldCheck: false,
    inField: false,
    fieldOrdinal: "",
    fieldSite: "",
    myPartyLetter: "",
    partiesCount: 0,
    friendlyFireVoidPending: false,
    friendlyFireAlert: "",
    fieldNotice: "",
    partyMarks: [],

    hasRigsData: false,
    quietSoundings: false,
    pendingLeasePreviewCmd: "",
    pendingLeasePreviewText: "",
    pendingReturnSlot: 0,
    pendingReturnPreviewText: "",
    rigsNotice: "",
    rigs: [],
  };
}

const VALID_BEARINGS = new Set(["n", "ne", "e", "se", "s", "sw", "w", "nw"]);
const VALID_BANDS = new Set(["close", "near", "far", "distant"]);

function grp(m: RegExpMatchArray, i: number): string {
  return (m[i] ?? "").trim();
}

function normBearing(raw: string | null | undefined): string | null {
  const t = (raw ?? "").trim().toLowerCase();
  return VALID_BEARINGS.has(t) ? t : null;
}

function normBand(raw: string | null | undefined): string | null {
  const t = (raw ?? "").trim().toLowerCase();
  return VALID_BANDS.has(t) ? t : null;
}

export function buildFieldMarkContactCommand(bearing: string, band?: string | null): string | null {
  const b = normBearing(bearing);
  if (!b) return null;
  const bd = normBand(band);
  return bd ? `+field/mark ${b} ${bd}=hostile` : `+field/mark ${b}=hostile`;
}

export function buildFieldFireContactCommand(bearing: string, band?: string | null): string | null {
  const b = normBearing(bearing);
  if (!b) return null;
  const bd = normBand(band);
  return bd ? `+field/fire ${b} ${bd}` : `+field/fire ${b}`;
}

export function buildFieldMarkPartyCommand(
  partyLetter: string,
  mark: "hostile" | "friendly" | "clear",
): string | null {
  const p = (partyLetter ?? "").trim().toUpperCase();
  if (!/^[A-Z]$/.test(p)) return null;
  return `+field/mark ${p}=${mark}`;
}

export function buildFieldVoidCommand(): string {
  return "+field/void";
}

export function buildTvLeaseCommand(escort: boolean, confirm: boolean): string {
  if (escort) return confirm ? "+tv/lease escort go" : "+tv/lease escort";
  return confirm ? "+tv/lease go" : "+tv/lease";
}

export function buildTvReturnCommand(slot: number, confirm: boolean): string | null {
  if (!Number.isInteger(slot) || slot < 1 || slot > 8) return null;
  return confirm ? `+tv/${slot} lease return go` : `+tv/${slot} lease return`;
}

export function buildTvBoardCommand(slot: number, board: boolean): string | null {
  if (!Number.isInteger(slot) || slot < 1 || slot > 8) return null;
  return board ? `+tv/${slot} board` : `+tv/${slot} leave`;
}

export function buildTvPostureCommand(
  slot: number,
  posture: "return" | "guard" | "hold",
): string | null {
  if (!Number.isInteger(slot) || slot < 1 || slot > 8) return null;
  return `+tv/${slot} posture ${posture}`;
}

export function buildTvPlanClearCommand(slot: number): string | null {
  if (!Number.isInteger(slot) || slot < 1 || slot > 8) return null;
  return `+tv/${slot} plan clear`;
}

export function buildTvBayCommand(enterBay: boolean): string {
  return enterBay ? "+tv/bay in" : "+tv/bay out";
}

export function buildTvQuietCommand(quietOn: boolean): string {
  return quietOn ? "+tv/quiet on" : "+tv/quiet off";
}

const FIELD_STATUS_RE =
  /^Field\s+(\d+)\s+is open on\s+(.+?)\.\s*Your party is\s+([A-Z]);\s*(\d+)\s+parties are on the ground\.$/;
const FIELD_OPENED_RE =
  /^Field\s+(\d+)\s+is open on\s+(.+?):\s*the ground there is tactical until it settles\.$/;
const FIELD_SETTLED_RE = /^Field\s+(\d+)\s+on\s+(.+?)\s+has settled:/;
const PARTY_MARKED_RE = /^Your party now marks party\s+([A-Z])\s+(Hostile|Friendly|unmarked)\.$/i;
const PARTY_CLEARED_STANDING_RE =
  /^Your party's mark on party\s+([A-Z])\s+is cleared to the standing Hostile\.$/i;

const RIG_ACTIVE_RE =
  /^Rig\s+(\d+):\s*([^,]+),\s*(.+?);\s*charge\s+(\d+)\s*%;\s*leased from Occator for\s+(.+?)\s+more;\s*hopper\s+(.+)\.$/i;
const RIG_PAST_TERM_RE =
  /^Rig\s+(\d+):\s*([^,]+),\s*(.+?);\s*charge\s+(\d+)\s*%;\s*past its term:\s*(.+?);\s*hopper\s+(.+)\.$/i;
const RIG_FORFEIT_RE =
  /^Rig\s+(\d+):\s*([^,]+),\s*(.+?);\s*charge\s+(\d+)\s*%;\s*its deposit is forfeit:\s*(.+?);\s*hopper\s+(.+)\.$/i;
const RIG_ENDED_RE =
  /^Rig\s+(\d+):\s*([^,]+),\s*(.+?);\s*charge\s+(\d+)\s*%;\s*its lease from Occator has ended:\s*(.+?);\s*hopper\s+(.+)\.$/i;
const RIG_EMPTY_RE = /^Rig\s+(\d+):\s*empty\.\s*(.*)$/i;
const LEASE_PREVIEW_RE = /To sign it,\s*type:\s*(\+tv\/lease(?:\s+[a-z0-9_-]+)?\s+go)\b/i;
const RETURN_PREVIEW_RE = /To sign it,\s*type:\s*\+tv\/(\d+)\s+lease return go\b/i;

function upsertPartyMark(
  list: FieldPartyMarkEntry[],
  partyLetter: string,
  mark: string,
): FieldPartyMarkEntry[] {
  const idx = list.findIndex((m) => m.partyLetter.toUpperCase() === partyLetter.toUpperCase());
  if (idx < 0) return [...list, { partyLetter, mark }];
  return list.map((m, i) => (i === idx ? { partyLetter, mark } : m));
}

function upsertRig(list: TerrainRigSlotEntry[], entry: TerrainRigSlotEntry): TerrainRigSlotEntry[] {
  const idx = list.findIndex((r) => r.slot === entry.slot);
  const next = idx < 0 ? [...list, entry] : list.map((r, i) => (i === idx ? entry : r));
  return next.sort((a, b) => a.slot - b.slot);
}

function foldLine(
  state: FieldAndRigsState,
  rawLine: string,
): { next: FieldAndRigsState; changed: boolean } {
  if (!rawLine || !rawLine.trim()) return { next: state, changed: false };
  const trimmed = rawLine.trim();

  if (trimmed === "No field holds a party of yours.") {
    return {
      next: { ...state, hasFieldCheck: true, inField: false, fieldNotice: trimmed },
      changed: true,
    };
  }

  const fs = trimmed.match(FIELD_STATUS_RE);
  if (fs) {
    return {
      next: {
        ...state,
        hasFieldCheck: true,
        inField: true,
        fieldOrdinal: grp(fs, 1),
        fieldSite: grp(fs, 2),
        myPartyLetter: grp(fs, 3),
        partiesCount: Number.parseInt(grp(fs, 4), 10) || 0,
        fieldNotice: trimmed,
      },
      changed: true,
    };
  }

  const fo = trimmed.match(FIELD_OPENED_RE);
  if (fo) {
    return {
      next: {
        ...state,
        hasFieldCheck: true,
        inField: true,
        fieldOrdinal: grp(fo, 1),
        fieldSite: grp(fo, 2),
        fieldNotice: trimmed,
      },
      changed: true,
    };
  }

  const fset = trimmed.match(FIELD_SETTLED_RE);
  if (fset) {
    return {
      next: {
        ...state,
        hasFieldCheck: true,
        inField: false,
        fieldOrdinal: grp(fset, 1),
        fieldSite: grp(fset, 2),
        fieldNotice: trimmed,
      },
      changed: true,
    };
  }

  const pm = trimmed.match(PARTY_MARKED_RE);
  if (pm) {
    return {
      next: {
        ...state,
        partyMarks: upsertPartyMark(state.partyMarks, grp(pm, 1), grp(pm, 2)),
        fieldNotice: trimmed,
      },
      changed: true,
    };
  }

  const pcs = trimmed.match(PARTY_CLEARED_STANDING_RE);
  if (pcs) {
    return {
      next: {
        ...state,
        partyMarks: upsertPartyMark(state.partyMarks, grp(pcs, 1), "Hostile"),
        fieldNotice: trimmed,
      },
      changed: true,
    };
  }

  if (trimmed.toLowerCase().includes("+field/void cancels")) {
    return {
      next: { ...state, friendlyFireVoidPending: true, friendlyFireAlert: trimmed },
      changed: true,
    };
  }

  if (
    trimmed.startsWith("Voided as friendly fire:") ||
    trimmed === "Nothing your party's fire cost is yours to void now."
  ) {
    return {
      next: {
        ...state,
        friendlyFireVoidPending: false,
        friendlyFireAlert: "",
        fieldNotice: trimmed,
      },
      changed: true,
    };
  }

  // ---- Dray-P Rig Bay (+tv) ----
  const ra = trimmed.match(RIG_ACTIVE_RE);
  if (ra) {
    return {
      next: {
        ...state,
        hasRigsData: true,
        rigs: upsertRig(state.rigs, {
          slot: Number.parseInt(grp(ra, 1), 10) || 1,
          isEmpty: false,
          mark: grp(ra, 2),
          where: grp(ra, 3),
          chargePct: Number.parseInt(grp(ra, 4), 10) || 0,
          leaseStatus: "active",
          leaseDetail: `${grp(ra, 5)} left`,
          hopper: grp(ra, 6),
        }),
      },
      changed: true,
    };
  }

  const rpt = trimmed.match(RIG_PAST_TERM_RE);
  if (rpt) {
    return {
      next: {
        ...state,
        hasRigsData: true,
        rigs: upsertRig(state.rigs, {
          slot: Number.parseInt(grp(rpt, 1), 10) || 1,
          isEmpty: false,
          mark: grp(rpt, 2),
          where: grp(rpt, 3),
          chargePct: Number.parseInt(grp(rpt, 4), 10) || 0,
          leaseStatus: "past_term",
          leaseDetail: grp(rpt, 5),
          hopper: grp(rpt, 6),
        }),
      },
      changed: true,
    };
  }

  const rf = trimmed.match(RIG_FORFEIT_RE);
  if (rf) {
    return {
      next: {
        ...state,
        hasRigsData: true,
        rigs: upsertRig(state.rigs, {
          slot: Number.parseInt(grp(rf, 1), 10) || 1,
          isEmpty: false,
          mark: grp(rf, 2),
          where: grp(rf, 3),
          chargePct: Number.parseInt(grp(rf, 4), 10) || 0,
          leaseStatus: "forfeit",
          leaseDetail: grp(rf, 5),
          hopper: grp(rf, 6),
        }),
      },
      changed: true,
    };
  }

  const re = trimmed.match(RIG_ENDED_RE);
  if (re) {
    return {
      next: {
        ...state,
        hasRigsData: true,
        rigs: upsertRig(state.rigs, {
          slot: Number.parseInt(grp(re, 1), 10) || 1,
          isEmpty: false,
          mark: grp(re, 2),
          where: grp(re, 3),
          chargePct: Number.parseInt(grp(re, 4), 10) || 0,
          leaseStatus: "ended",
          leaseDetail: grp(re, 5),
          hopper: grp(re, 6),
        }),
      },
      changed: true,
    };
  }

  const remp = trimmed.match(RIG_EMPTY_RE);
  if (remp) {
    return {
      next: {
        ...state,
        hasRigsData: true,
        rigs: upsertRig(state.rigs, {
          slot: Number.parseInt(grp(remp, 1), 10) || 1,
          isEmpty: true,
          mark: "",
          where: "",
          chargePct: 0,
          leaseStatus: "empty",
          leaseDetail: grp(remp, 2),
          hopper: "",
        }),
      },
      changed: true,
    };
  }

  const lp = trimmed.match(LEASE_PREVIEW_RE);
  if (lp) {
    return {
      next: {
        ...state,
        pendingLeasePreviewCmd: grp(lp, 1),
        pendingLeasePreviewText: trimmed,
      },
      changed: true,
    };
  }

  if (trimmed.startsWith("Occator Water & Propellant leases you ")) {
    return {
      next: {
        ...state,
        pendingLeasePreviewCmd: "",
        pendingLeasePreviewText: "",
        rigsNotice: trimmed,
      },
      changed: true,
    };
  }

  const rp = trimmed.match(RETURN_PREVIEW_RE);
  if (rp) {
    return {
      next: {
        ...state,
        pendingReturnSlot: Number.parseInt(grp(rp, 1), 10) || 0,
        pendingReturnPreviewText: trimmed,
      },
      changed: true,
    };
  }

  if (
    trimmed.startsWith("You hand ") &&
    trimmed.toLowerCase().includes("back across occator's counter")
  ) {
    return {
      next: {
        ...state,
        pendingReturnSlot: 0,
        pendingReturnPreviewText: "",
        rigsNotice: trimmed,
      },
      changed: true,
    };
  }

  if (trimmed === "You will not hear other rigs' soundings.") {
    return { next: { ...state, quietSoundings: true, rigsNotice: trimmed }, changed: true };
  }

  if (trimmed === "You will hear other rigs' soundings again.") {
    return { next: { ...state, quietSoundings: false, rigsNotice: trimmed }, changed: true };
  }

  return { next: state, changed: false };
}

export function foldFieldAndRigsOutput(
  state: FieldAndRigsState,
  text: string,
): { next: FieldAndRigsState; changed: boolean } {
  if (!text) return { next: state, changed: false };
  let cur = state;
  let changed = false;
  for (const line of text.replace(/\r\n/g, "\n").split("\n")) {
    const res = foldLine(cur, line);
    cur = res.next;
    if (res.changed) changed = true;
  }
  return { next: cur, changed };
}
