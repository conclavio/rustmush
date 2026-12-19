/**
 * Wave P: Pure state folders, parsers, and safe command builders for:
 * - Party & Squadron Desk (`+party` & switches)
 * - Customs & Law Receipts (`+law` / `+law/report`)
 * - Hull Black Box Flight Recorder (`+hull/box #<hull> [n]`)
 * - Captain's Character Notes (`+notes` / `+note <char>/<cat>=<text>`)
 */

export interface PartyMemberEntry {
  name: string;
  role: string;
}

export interface PartyRecordEntry {
  id: string;
  name: string;
  status: string;
  isLocked: boolean;
  leader: string;
  members: PartyMemberEntry[];
  invited: string[];
}

export interface PartyInviteEntry {
  partyId: string;
  partyName: string;
  fromLeader: string;
}

export interface LawReceiptEntry {
  quoteId: string;
  side: "bought" | "sold";
  units: string;
  good: string;
  venue: string;
  reported: boolean;
}

export interface BlackBoxTripEntry {
  timestamp: string;
  direction: "out" | "in";
  headline: string;
  sealDetail: string;
  hasNoSeal: boolean;
  ungoverned: boolean;
}

export interface CharacterNoteEntry {
  category: string;
  text: string;
  approved: boolean;
  staffOnly: boolean;
}

export type SquadStreamMode = "none" | "parties_mine" | "parties_invites" | "law" | "notes";

export interface SquadAndLogState {
  parties: PartyRecordEntry[];
  invitations: PartyInviteEntry[];
  partyNotice: string;
  lawReceipts: LawReceiptEntry[];
  lawNotice: string;
  pendingReportDraftQuote?: string;
  pendingReportPreviewQuote: string;
  pendingReportPreviewText: string;
  blackBoxTrips: BlackBoxTripEntry[];
  blackBoxFooter: string;
  blackBoxNotice: string;
  expectingFreshBox: boolean;
  notes: CharacterNoteEntry[];
  notesNotice: string;
  stream: SquadStreamMode;
}

export function emptySquadAndLogState(): SquadAndLogState {
  return {
    parties: [],
    invitations: [],
    partyNotice: "",
    lawReceipts: [],
    lawNotice: "",
    pendingReportDraftQuote: "",
    pendingReportPreviewQuote: "",
    pendingReportPreviewText: "",
    blackBoxTrips: [],
    blackBoxFooter: "",
    blackBoxNotice: "",
    expectingFreshBox: false,
    notes: [],
    notesNotice: "",
    stream: "none",
  };
}

const PARTY_HEADER_RE =
  /^(#?\d+)\s+(.+?)\s+[—-]\s+(forming|locked to a job(?:\s*\([^)]+\))?|disbanded(?:\s*\([^)]+\))?),\s+led\s+by\s+(.+)$/i;
const PARTY_INVITE_RE = /^(#?\d+)\s+(.+?)\s+[—-]\s+from\s+(.+?)\s+\(\+party\/accept\b/i;
const MEMBER_ROLE_RE = /^(.+?)\s+\[([^\]]+)\]$/;
const LAW_RECEIPT_RE =
  /^sale\s+(\d+):\s+(bought|sold)\s+(\d+)\s+(.+?)\s+at\s+(.+?)(\s+\(reported\))?$/i;
// Review B-17: server emits literal `+law/report <quote> go` (`crates/tacsim/src/port/law_report.rs:103`).
const LAW_PREVIEW_RE = /^Report\s+.+?\s+for\s+that\s+sale\..*?\+law\/report\s+(\d+|<quote>)\s+go/i;
// Review B-15: server `ic_stamp` emits `"MM-DD HH:MM"` (`crates/tacsim/src/port/licence.rs:466-476`).
const BOX_OUT_RE = /^((?:\d{4}-)?\d{2}-\d{2}\s+\d{2}:\d{2}[^·]*?)\s+out\s+·\s+(.+)$/;
const BOX_IN_RE = /^((?:\d{4}-)?\d{2}-\d{2}\s+\d{2}:\d{2}[^·]*?)\s+in\s+·\s+(.+)$/;
const NOTE_ROW_RE =
  /^([A-Za-z0-9_.-]{1,32})\s+((?:\[(?:staff-only|approved|unapproved)\]\s*)+)\s+(.+)$/i;

const SAFE_LABEL_RE = /^[A-Za-z0-9][A-Za-z0-9 .,'&_-]{0,47}$/;
const SAFE_ACTOR_RE = /^[#A-Za-z0-9][A-Za-z0-9 .,'_-]{0,47}$/;
const ACTOR_DBREF_RE = /\((#\d+)\)\s*$/;
const SAFE_NOTE_CAT_RE = /^[A-Za-z0-9][A-Za-z0-9_-]{0,23}$/;

export function stripNumericId(raw: string | null | undefined): string {
  const s = (raw ?? "").trim().replace(/^#/, "");
  return /^\d{1,16}$/.test(s) ? s : "";
}

/**
 * Review B-13: Server renders party members & invitees as `Name (#12)` (`mush-party/src/module.rs:312`).
 * Extract the canonical `#12` dbref when present so kick/uninvite/role work on real roster rows.
 */
export function extractPartyActorTarget(rawPlayer: string | null | undefined): string {
  const trimmed = (rawPlayer ?? "").trim();
  if (!trimmed) return "";
  const idMatch = ACTOR_DBREF_RE.exec(trimmed);
  if (idMatch && idMatch[1]) return idMatch[1];
  return SAFE_ACTOR_RE.test(trimmed) ? trimmed : "";
}

export function prepareLawReportPreview(
  state: SquadAndLogState,
  quoteId: string,
): SquadAndLogState {
  const q = stripNumericId(quoteId);
  return {
    ...state,
    pendingReportDraftQuote: q,
  };
}

export function buildPartyCreateCommand(rawName: string): string | null {
  const clean = (rawName ?? "").trim();
  return SAFE_LABEL_RE.test(clean) ? `+party/create ${clean}` : null;
}

export function buildPartyInviteCommand(rawPlayer: string, partyId?: string | null): string | null {
  const who = extractPartyActorTarget(rawPlayer);
  if (!who) return null;
  const pid = stripNumericId(partyId);
  return pid ? `+party/invite ${pid} ${who}` : `+party/invite ${who}`;
}

export function buildPartyUninviteCommand(
  rawPlayer: string,
  partyId?: string | null,
): string | null {
  const who = extractPartyActorTarget(rawPlayer);
  if (!who) return null;
  const pid = stripNumericId(partyId);
  return pid ? `+party/uninvite ${pid} ${who}` : `+party/uninvite ${who}`;
}

export function buildPartyAcceptCommand(partyId: string): string | null {
  const pid = stripNumericId(partyId);
  return pid ? `+party/accept ${pid}` : null;
}

export function buildPartyDeclineCommand(partyId: string): string | null {
  const pid = stripNumericId(partyId);
  return pid ? `+party/decline ${pid}` : null;
}

export function buildPartyLeaveCommand(partyId?: string | null): string {
  const pid = stripNumericId(partyId);
  return pid ? `+party/leave ${pid}` : "+party/leave";
}

export function buildPartyDisbandCommand(partyId?: string | null): string {
  const pid = stripNumericId(partyId);
  return pid ? `+party/disband ${pid}` : "+party/disband";
}

export function buildPartyKickCommand(rawPlayer: string, partyId?: string | null): string | null {
  const who = extractPartyActorTarget(rawPlayer);
  if (!who) return null;
  const pid = stripNumericId(partyId);
  return pid ? `+party/kick ${pid} ${who}` : `+party/kick ${who}`;
}

export function buildPartyRoleCommand(
  rawPlayer: string,
  rawRole: string,
  partyId?: string | null,
): string | null {
  const who = extractPartyActorTarget(rawPlayer);
  if (!who) return null;
  const role = (rawRole ?? "").trim();
  if (role.length > 0 && !SAFE_LABEL_RE.test(role)) return null;
  const pid = stripNumericId(partyId);
  return pid ? `+party/role ${pid} ${who}=${role}` : `+party/role ${who}=${role}`;
}

export function buildLawReportCommand(quoteId: string, confirm: boolean): string | null {
  const q = stripNumericId(quoteId);
  if (!q) return null;
  return confirm ? `+law/report ${q} go` : `+law/report ${q}`;
}

export function buildBlackBoxCommand(
  hullId: string | null | undefined,
  count = 24,
): string | null {
  const id = stripNumericId(hullId);
  if (!id) return null;
  const clamped = Math.max(1, Math.min(32, Math.trunc(count)));
  return `+hull/box #${id} ${clamped}`;
}

export function buildNoteWriteCommand(
  actorTarget: string | null | undefined,
  rawCategory: string,
  rawText: string,
): string | null {
  const who = (actorTarget ?? "").trim() || "me";
  if (!SAFE_ACTOR_RE.test(who)) return null;
  const cat = (rawCategory ?? "").trim();
  if (!SAFE_NOTE_CAT_RE.test(cat)) return null;
  const body = (rawText ?? "").replace(/[\r\n]+/g, " ").trim();
  if (!body || body.length > 400) return null;
  return `+note ${who}/${cat}=${body}`;
}

export function buildNoteDeleteCommand(
  actorTarget: string | null | undefined,
  rawCategory: string,
): string | null {
  const who = (actorTarget ?? "").trim() || "me";
  if (!SAFE_ACTOR_RE.test(who)) return null;
  const cat = (rawCategory ?? "").trim();
  if (!SAFE_NOTE_CAT_RE.test(cat)) return null;
  return `+note ${who}/${cat}=`;
}

export function prepareFreshPartyQuery(state: SquadAndLogState): SquadAndLogState {
  return {
    ...state,
    stream: "none",
  };
}

export function prepareFreshBlackBox(state: SquadAndLogState): SquadAndLogState {
  return {
    ...state,
    blackBoxTrips: [],
    blackBoxFooter: "",
    blackBoxNotice: "",
    expectingFreshBox: true,
  };
}

function foldSingleLine(
  state: SquadAndLogState,
  rawLine: string,
): { next: SquadAndLogState; changed: boolean } {
  if (!rawLine || !rawLine.trim()) return { next: state, changed: false };
  const indented2 = rawLine.startsWith("  ");
  const indented4 = rawLine.startsWith("    ");
  const trimmed = rawLine.trim();

  if (trimmed === "You are not in a party.") {
    return {
      next: { ...state, parties: [], invitations: [], partyNotice: trimmed, stream: "none" },
      changed: true,
    };
  }
  if (trimmed === "Parties you are in:") {
    // Review B-13: Server prints "Parties you are in:" BEFORE "Invitations:" and omits
    // "Invitations:" when empty — clear both lists so stale invites never survive.
    return {
      next: { ...state, parties: [], invitations: [], partyNotice: "", stream: "parties_mine" },
      changed: true,
    };
  }
  if (trimmed === "Invitations:") {
    // Review B-13: If "Invitations:" starts a reply without a preceding "Parties you are in:",
    // clear stale party memberships too.
    return {
      next: {
        ...state,
        parties: state.stream === "parties_mine" ? state.parties : [],
        invitations: [],
        partyNotice: "",
        stream: "parties_invites",
      },
      changed: true,
    };
  }

  if (trimmed === "You hold no receipts of private sales of restricted goods.") {
    return {
      next: { ...state, lawReceipts: [], lawNotice: trimmed, stream: "none" },
      changed: true,
    };
  }
  if (trimmed === "Your receipts of private sales of restricted goods:") {
    return {
      next: { ...state, lawReceipts: [], lawNotice: "", stream: "law" },
      changed: true,
    };
  }
  const lp = LAW_PREVIEW_RE.exec(trimmed);
  if (lp) {
    const idx = trimmed.toLowerCase().indexOf("to file the report");
    const cleanText = idx > 0 ? trimmed.slice(0, idx).trim() : trimmed;
    const rawTok = (lp[1] ?? "").trim();
    const numericTok = stripNumericId(rawTok);
    const resolvedQuote =
      numericTok ||
      stripNumericId(state.pendingReportDraftQuote) ||
      state.lawReceipts.find((r) => !r.reported)?.quoteId ||
      "";
    return {
      next: {
        ...state,
        pendingReportPreviewQuote: resolvedQuote,
        pendingReportPreviewText: cleanText,
      },
      changed: true,
    };
  }
  if (trimmed === "Your report is filed with the port's authority.") {
    return {
      next: {
        ...state,
        pendingReportPreviewQuote: "",
        pendingReportPreviewText: "",
        lawNotice: trimmed,
      },
      changed: true,
    };
  }

  if (trimmed === "That hull has no box you can read." || trimmed.startsWith("The box is dark;")) {
    return {
      next: {
        ...state,
        blackBoxTrips: [],
        blackBoxFooter: "",
        blackBoxNotice: trimmed,
        expectingFreshBox: false,
      },
      changed: true,
    };
  }
  const bo = !indented2 ? BOX_OUT_RE.exec(trimmed) : null;
  if (bo) {
    const baseTrips = state.expectingFreshBox ? [] : state.blackBoxTrips;
    const headline = (bo[2] ?? "").trim();
    const trip: BlackBoxTripEntry = {
      timestamp: (bo[1] ?? "").trim(),
      direction: "out",
      headline,
      sealDetail: "",
      hasNoSeal: headline.toLowerCase().includes("no seal"),
      ungoverned: false,
    };
    return {
      next: {
        ...state,
        blackBoxTrips: [...baseTrips, trip],
        blackBoxFooter: state.expectingFreshBox ? "" : state.blackBoxFooter,
        blackBoxNotice: "",
        expectingFreshBox: false,
        stream: "none",
      },
      changed: true,
    };
  }
  const bi = !indented2 ? BOX_IN_RE.exec(trimmed) : null;
  if (bi) {
    const baseTrips = state.expectingFreshBox ? [] : state.blackBoxTrips;
    const trip: BlackBoxTripEntry = {
      timestamp: (bi[1] ?? "").trim(),
      direction: "in",
      headline: (bi[2] ?? "").trim(),
      sealDetail: "",
      hasNoSeal: false,
      ungoverned: false,
    };
    return {
      next: {
        ...state,
        blackBoxTrips: [...baseTrips, trip],
        blackBoxFooter: state.expectingFreshBox ? "" : state.blackBoxFooter,
        blackBoxNotice: "",
        expectingFreshBox: false,
        stream: "none",
      },
      changed: true,
    };
  }
  if (
    indented2 &&
    state.stream === "none" &&
    state.blackBoxTrips.length > 0 &&
    trimmed.toLowerCase().includes(" · seal ")
  ) {
    const lastIdx = state.blackBoxTrips.length - 1;
    const last = state.blackBoxTrips[lastIdx]!;
    if (last.direction === "out" && !last.sealDetail) {
      const copy = state.blackBoxTrips.slice();
      copy[lastIdx] = {
        ...last,
        sealDetail: trimmed,
        ungoverned: trimmed.toLowerCase().includes("ungoverned"),
      };
      return { next: { ...state, blackBoxTrips: copy }, changed: true };
    }
  }
  if (trimmed.startsWith("… and ") && trimmed.toLowerCase().includes("sealed in the box")) {
    return { next: { ...state, blackBoxFooter: trimmed }, changed: true };
  }
  if (trimmed.toLowerCase().includes("in the box could not be read.")) {
    return {
      next: {
        ...state,
        blackBoxFooter: state.blackBoxFooter ? `${state.blackBoxFooter} ${trimmed}` : trimmed,
      },
      changed: true,
    };
  }

  if (trimmed === "You have no notes.") {
    return {
      next: { ...state, notes: [], notesNotice: trimmed, stream: "none" },
      changed: true,
    };
  }
  if (trimmed === "Your notes:") {
    return {
      next: { ...state, notes: [], notesNotice: "", stream: "notes" },
      changed: true,
    };
  }

  switch (state.stream) {
    case "parties_mine": {
      if (!indented2) return { next: { ...state, stream: "none" }, changed: false };
      if (!indented4) {
        const ph = PARTY_HEADER_RE.exec(trimmed);
        if (!ph) return { next: state, changed: false };
        const status = (ph[3] ?? "").trim();
        const entry: PartyRecordEntry = {
          id: stripNumericId(ph[1]),
          name: (ph[2] ?? "").trim(),
          status,
          isLocked: status.toLowerCase().startsWith("locked"),
          leader: (ph[4] ?? "").trim(),
          members: [],
          invited: [],
        };
        return { next: { ...state, parties: [...state.parties, entry] }, changed: true };
      }
      if (state.parties.length === 0) return { next: state, changed: false };
      const idx = state.parties.length - 1;
      const cur = state.parties[idx]!;
      if (trimmed.toLowerCase().startsWith("invited:")) {
        const invited = trimmed
          .slice("invited:".length)
          .split(",")
          .map((x) => x.trim())
          .filter(Boolean);
        const copy = state.parties.slice();
        copy[idx] = { ...cur, invited: [...cur.invited, ...invited] };
        return { next: { ...state, parties: copy }, changed: true };
      }
      if (trimmed.toLowerCase() !== "(nobody)") {
        const members: PartyMemberEntry[] = trimmed
          .split(",")
          .map((x) => x.trim())
          .filter(Boolean)
          .map((m) => {
            const rm = MEMBER_ROLE_RE.exec(m);
            return rm
              ? { name: (rm[1] ?? "").trim(), role: (rm[2] ?? "").trim() }
              : { name: m, role: "" };
          });
        const copy = state.parties.slice();
        copy[idx] = { ...cur, members: [...cur.members, ...members] };
        return { next: { ...state, parties: copy }, changed: true };
      }
      return { next: state, changed: false };
    }

    case "parties_invites": {
      if (!indented2) return { next: { ...state, stream: "none" }, changed: false };
      const im = PARTY_INVITE_RE.exec(trimmed);
      if (!im) return { next: state, changed: false };
      const inv: PartyInviteEntry = {
        partyId: stripNumericId(im[1]),
        partyName: (im[2] ?? "").trim(),
        fromLeader: (im[3] ?? "").trim(),
      };
      return { next: { ...state, invitations: [...state.invitations, inv] }, changed: true };
    }

    case "law": {
      if (!indented2) return { next: { ...state, stream: "none" }, changed: false };
      const lr = LAW_RECEIPT_RE.exec(trimmed);
      if (!lr) return { next: state, changed: false };
      const rec: LawReceiptEntry = {
        quoteId: lr[1] ?? "",
        side: (lr[2] ?? "bought").toLowerCase() === "sold" ? "sold" : "bought",
        units: lr[3] ?? "0",
        good: (lr[4] ?? "").trim(),
        venue: (lr[5] ?? "").trim(),
        reported: Boolean(lr[6]),
      };
      return { next: { ...state, lawReceipts: [...state.lawReceipts, rec] }, changed: true };
    }

    case "notes": {
      if (!indented2) return { next: { ...state, stream: "none" }, changed: false };
      const nr = NOTE_ROW_RE.exec(trimmed);
      if (!nr) return { next: state, changed: false };
      const tags = (nr[2] ?? "").toLowerCase();
      const note: CharacterNoteEntry = {
        category: (nr[1] ?? "").trim(),
        approved: tags.includes("[approved]"),
        staffOnly: tags.includes("[staff-only]"),
        text: (nr[3] ?? "").trim(),
      };
      return { next: { ...state, notes: [...state.notes, note] }, changed: true };
    }

    default:
      return { next: state, changed: false };
  }
}

export function foldSquadAndLogOutput(
  current: SquadAndLogState,
  rawBlock: string,
): SquadAndLogState | null {
  if (!rawBlock || !rawBlock.trim()) return null;
  const lines = rawBlock.replace(/\r\n/g, "\n").split("\n");
  const nonEmpty = lines.map((l) => l.trim()).filter(Boolean);
  let state =
    nonEmpty.length > 1 && nonEmpty[0] === "Invitations:"
      ? { ...current, stream: "none" as const }
      : current;
  let anyChanged = false;
  for (const line of lines) {
    const res = foldSingleLine(state, line);
    state = res.next;
    if (res.changed) anyChanged = true;
  }
  return anyChanged ? state : null;
}
