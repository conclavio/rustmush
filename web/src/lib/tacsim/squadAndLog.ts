/**
 * The commands of a party, of the report of a private sale, of a character note and of a hull's black box
 * (`+hull/box #<hull> [n]`), which is only read. What the window shows comes from feeds: the parties in
 * `squadFeeds.ts`, the receipts and the notes in `worldFeeds.ts`.
 */

const SAFE_LABEL_RE = /^[A-Za-z0-9][A-Za-z0-9 .,'&_-]{0,47}$/;
const SAFE_ACTOR_RE = /^[#A-Za-z0-9][A-Za-z0-9 .,'_-]{0,47}$/;
const ACTOR_DBREF_RE = /\((#\d+)\)\s*$/;
/** The server's own rule for a category. */
const NOTE_CATEGORY_RE = /^[a-z0-9_.-]{1,64}$/;

export function stripNumericId(raw: string | null | undefined): string {
  const s = (raw ?? "").trim().replace(/^#/, "");
  return /^\d{1,16}$/.test(s) ? s : "";
}

/** Whom somebody typed: a name, a number, or `Name (#12)` as `+party` prints it. */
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

/** A command on somebody of one party. A player can be in several, so the party's number goes with each. */
function onSomebody(verb: string, rawPlayer: string, partyId: string): string | null {
  const [pid, who] = [stripNumericId(partyId), extractPartyActorTarget(rawPlayer)];
  return pid && who ? `+party/${verb} ${pid} ${who}` : null;
}

export const buildPartyInviteCommand = (rawPlayer: string, partyId: string): string | null =>
  onSomebody("invite", rawPlayer, partyId);
export const buildPartyUninviteCommand = (rawPlayer: string, partyId: string): string | null =>
  onSomebody("uninvite", rawPlayer, partyId);
export const buildPartyKickCommand = (rawPlayer: string, partyId: string): string | null =>
  onSomebody("kick", rawPlayer, partyId);

export function buildPartyAcceptCommand(partyId: string): string | null {
  const pid = stripNumericId(partyId);
  return pid ? `+party/accept ${pid}` : null;
}

export function buildPartyDeclineCommand(partyId: string): string | null {
  const pid = stripNumericId(partyId);
  return pid ? `+party/decline ${pid}` : null;
}

export function buildPartyLeaveCommand(partyId: string): string | null {
  const pid = stripNumericId(partyId);
  return pid ? `+party/leave ${pid}` : null;
}

export function buildPartyDisbandCommand(partyId: string): string | null {
  const pid = stripNumericId(partyId);
  return pid ? `+party/disband ${pid}` : null;
}

/** Without a role the member has none any more. */
export function buildPartyRoleCommand(rawPlayer: string, rawRole: string, partyId: string): string | null {
  const role = (rawRole ?? "").trim();
  const whom = onSomebody("role", rawPlayer, partyId);
  return whom && (role === "" || SAFE_LABEL_RE.test(role)) ? `${whom}=${role}` : null;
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
