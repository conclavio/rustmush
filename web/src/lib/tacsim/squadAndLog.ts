/**
 * What `+party` prints, until the parties move onto their feed (doc 53c unit CL.38a), and the safe builders of the
 * commands for a party, the report of a private sale, a character note and a hull's black box (`+hull/box #<hull> [n]`),
 * which is only read. The receipts and the notes themselves come from feeds (`worldFeeds.ts`).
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

export type SquadStreamMode = "none" | "parties_mine" | "parties_invites";

export interface SquadAndLogState {
  parties: PartyRecordEntry[];
  invitations: PartyInviteEntry[];
  partyNotice: string;
  stream: SquadStreamMode;
}

export function emptySquadAndLogState(): SquadAndLogState {
  return {
    parties: [],
    invitations: [],
    partyNotice: "",
    stream: "none",
  };
}

const PARTY_HEADER_RE =
  /^(#?\d+)\s+(.+?)\s+[—-]\s+(forming|locked to a job(?:\s*\([^)]+\))?|disbanded(?:\s*\([^)]+\))?),\s+led\s+by\s+(.+)$/i;
const PARTY_INVITE_RE = /^(#?\d+)\s+(.+?)\s+[—-]\s+from\s+(.+?)\s+\(\+party\/accept\b/i;
const MEMBER_ROLE_RE = /^(.+?)\s+\[([^\]]+)\]$/;
const SAFE_LABEL_RE = /^[A-Za-z0-9][A-Za-z0-9 .,'&_-]{0,47}$/;
const SAFE_ACTOR_RE = /^[#A-Za-z0-9][A-Za-z0-9 .,'_-]{0,47}$/;
const ACTOR_DBREF_RE = /\((#\d+)\)\s*$/;
/** The server's own rule for a category. */
const NOTE_CATEGORY_RE = /^[a-z0-9_.-]{1,64}$/;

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

export function buildLawReportCommand(quoteId: string): string | null {
  const q = stripNumericId(quoteId);
  return q ? `+law/report ${q} go` : null;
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

/** The whole new text of the player's own note. The server says when it is too long. A command is one line. */
export function buildNoteWriteCommand(rawCategory: string, rawText: string): string | null {
  const erase = buildNoteDeleteCommand(rawCategory);
  const body = (rawText ?? "").replace(/[\r\n]+/g, " ").trim();
  return erase && body ? `${erase}${body}` : null;
}

/** Without a text the note goes. */
export function buildNoteDeleteCommand(rawCategory: string): string | null {
  const category = (rawCategory ?? "").trim().toLowerCase();
  return NOTE_CATEGORY_RE.test(category) ? `+note me/${category}=` : null;
}

export function prepareFreshPartyQuery(state: SquadAndLogState): SquadAndLogState {
  return {
    ...state,
    stream: "none",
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

    default:
      return { next: state, changed: false };
  }
}

export function foldSquadAndLogOutput(
  current: SquadAndLogState,
  rawBlock: string,
): { next: SquadAndLogState; changed: boolean } {
  if (!rawBlock || !rawBlock.trim()) return { next: current, changed: false };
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
  return { next: state, changed: anyChanged };
}
