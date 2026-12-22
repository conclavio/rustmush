/**
 * Pure parser and state-folder for the offers spoken or printed in chat (`+passage/accept`,
 * `+passage/board`, `+sortie/hire`, `+sortie/board`, `+quest/accept`, `+quest/decline`,
 * `+survey/accept`, `+core/accept`, `+market/accept`). A chip only fills the input line; the
 * player sends it (Q-53-6).
 */
import type { RichText } from "../proto/RichText";

export interface ChatOfferAction {
  key: string;
  targetNpcId: string;
  label: string;
  command: string;
  isSecondary: boolean;
  hasSignedToken: boolean;
}

export const MAX_CHAT_OFFERS = 3;

/**
 * The tag the server puts on a command it offers (`mush_proto::OFFER_TAG`). A mail, a note, a
 * recap or an order reaches the client as a system line too, so the words alone never prove who
 * wrote them: a system line gives a chip only for a span with this tag.
 */
export const OFFER_TAG = "offer";

/** The commands the server itself offers in this text. */
export function serverOffersIn(text: RichText): string[] {
  return text.filter((span) => span.tag === OFFER_TAG).map((span) => span.text.trim());
}

/**
 * The tag the server puts on words another person wrote (`mush_proto::PLAYER_TEXT_TAG`). They are
 * shown, and no command, price or state is ever read from them.
 */
export const PLAYER_TEXT_TAG = "player_text";

/**
 * How much of a system line another person wrote: `"part"` when the server's own words open the
 * line, `"whole"` when theirs do. One event is one line, so a line break inside one makes the
 * next line theirs too.
 */
export type PlayerText = "none" | "part" | "whole";

export function playerTextIn(text: RichText): PlayerText {
  const first = text.findIndex((span) => span.tag === PLAYER_TEXT_TAG);
  if (first < 0) return "none";
  const serverOpens = text.slice(0, first).some((span) => span.text.trim().length > 0);
  return serverOpens && !text.some((span) => /[\r\n]/.test(span.text)) ? "part" : "whole";
}

const ACTOR_HEADER_RE = /^([^:()\r\n]{2,60}?)\s+\(#(\d+)\):/;
const PASSAGE_TOKEN_RE = /\+passage\/accept\s+#(\d+)=(\d+)\.(\d+)\.([0-9a-fA-F]{12,64})\b/i;
const PASSAGE_SHORT_RE = /\+passage\/accept\s+#(\d+)(?!=)\b/i;
const PASSAGE_BOARD_RE = /\+passage\/board\s+#(\d+)\b/i;
const CREW_HIRE_RE = /\+sortie\/hire\s+#(\d+)(?:=([0-9a-fA-F]{64}))?\b/i;
const CREW_BOARD_RE = /\+sortie\/board\s+#(\d+)\b/i;
const QUEST_ACCEPT_RE = /\+quest\/accept\s+#(\d+)=(\d+)\.([0-9a-fA-F]{12,64})\b/i;
const QUEST_DECLINE_RE = /\+quest\/decline\s+#(\d+)=(\d+)\.([0-9a-fA-F]{12,64})\b/i;
const SURVEY_ACCEPT_RE = /^\+survey\/accept\s+([A-Za-z0-9_#-]+)$/i;
const CORE_ACCEPT_RE = /^\+core\/accept\s+#(\d+)$/i;
const MARKET_ACCEPT_RE = /\+market\/accept\s+#?(\d+)\b/i;
/**
 * The total on the server's own quote line, `Quote #42: 5 × 10.00 cr = 50.00 cr — good until …`,
 * or on its price refusal, `Price moved: quote #42 priced at 50.00 cr (above your …`.
 */
const QUOTE_TOTAL_RE =
  /^(?:Quote #\d+: .+? = (.+?) — good until |Price moved: quote #\d+ priced at (.+?) \(above your )/;

function shortActorName(fullName: string | null | undefined): string {
  const trimmed = (fullName ?? "").trim();
  if (!trimmed) return "";
  const first = trimmed.split(/\s+/)[0] ?? trimmed;
  return first.replace(/[,:;]+$/, "");
}

/** A chip whose command only prints the terms of an offer. */
const REVIEW_KEY_RE = /^(?:survey|core):/;

/**
 * Adds or replaces a chip. On a full bar the oldest one goes, but a review chip never pushes out
 * an offer the server signed: that one runs out, and the player cannot ask for it again.
 */
function upsertOffer(list: ChatOfferAction[], next: ChatOfferAction): ChatOfferAction[] {
  const idx = list.findIndex((o) => o.key === next.key);
  if (idx >= 0) {
    const copy = list.slice();
    copy[idx] = next;
    return copy;
  }
  const copy = list.slice();
  if (copy.length >= MAX_CHAT_OFFERS) {
    const out = REVIEW_KEY_RE.test(next.key) ? copy.findIndex((o) => !o.hasSignedToken) : 0;
    if (out < 0) return list;
    copy.splice(out, 1);
  }
  copy.push(next);
  return copy;
}

/** The last line of a job on a board. Its command belongs on the job's card, not in the chip bar. */
export const JOB_LISTING_RE = /; posted by .+?\. Take it: \+/;

export type ChatOfferSource = "sys" | "npc_narrative" | "player_narrative";

/**
 * Folds one event into the offer chips. A `sys` line gives a chip only for the commands in
 * `serverOffers`; its other words teach actor names and the quoted total, nothing more.
 */
export function foldChatOffersFromLine(
  current: readonly ChatOfferAction[],
  knownActorNames: Map<string, string>,
  rawText: string,
  speakerName?: string | null,
  source: ChatOfferSource = "sys",
  serverOffers: readonly string[] = [],
): ChatOfferAction[] {
  // Review B-29: Never synthesize clickable offer chips from player say/page/pose/channel lines.
  if (source === "player_narrative") return current as ChatOfferAction[];
  if (!rawText || !rawText.trim()) return current as ChatOfferAction[];
  const signedOnly = source === "npc_narrative";
  let next: ChatOfferAction[] = current as ChatOfferAction[];
  let changed = false;

  const remember = (npcId: string, name?: string | null) => {
    const clean = (name ?? "").trim();
    if (npcId && clean) knownActorNames.set(npcId, clean);
  };
  const labelActor = (npcId: string): string => {
    const chosen = shortActorName(speakerName) || shortActorName(knownActorNames.get(npcId));
    return chosen || npcId;
  };

  const lines = rawText.split(/\r?\n/).map((l) => l.trim());
  for (const line of lines) {
    const hdr = ACTOR_HEADER_RE.exec(line);
    const name = hdr?.[1]?.trim();
    if (name) knownActorNames.set(`#${hdr?.[2]}`, name);
  }

  for (const line of source === "sys" ? serverOffers : lines) {
    if (!line) continue;

    const passTok = PASSAGE_TOKEN_RE.exec(line);
    if (passTok && passTok[1] && passTok[2] && passTok[3] && passTok[4]) {
      const npcId = `#${passTok[1]}`;
      const fareRaw = passTok[2];
      const untilRaw = passTok[3];
      const hashRaw = passTok[4];
      remember(npcId, speakerName);
      const fareMinor = Number.parseInt(fareRaw, 10);
      const fareLabel = Number.isFinite(fareMinor) ? `${(fareMinor / 100).toFixed(2)}cr` : "";
      const who = labelActor(npcId);
      next = upsertOffer(next, {
        key: `passage:${npcId}`,
        targetNpcId: npcId,
        label: fareLabel ? `Accept Passage (${fareLabel} · ${who})` : `Accept Passage (${who})`,
        command: `+passage/accept ${npcId}=${fareRaw}.${untilRaw}.${hashRaw}`,
        isSecondary: false,
        hasSignedToken: true,
      });
      changed = true;
      continue;
    }

    const passShort = !signedOnly ? PASSAGE_SHORT_RE.exec(line) : null;
    if (passShort) {
      const npcId = `#${passShort[1]}`;
      remember(npcId, speakerName);
      const key = `passage:${npcId}`;
      const existing = next.find((o) => o.key === key);
      if (!existing || !existing.hasSignedToken) {
        const who = labelActor(npcId);
        next = upsertOffer(next, {
          key,
          targetNpcId: npcId,
          label: `Accept Passage (${who})`,
          command: `+passage/accept ${npcId}`,
          isSecondary: false,
          hasSignedToken: false,
        });
        changed = true;
      }
      continue;
    }

    const passBoard = !signedOnly ? PASSAGE_BOARD_RE.exec(line) : null;
    if (passBoard) {
      const npcId = `#${passBoard[1]}`;
      remember(npcId, speakerName);
      const who = labelActor(npcId);
      next = upsertOffer(next, {
        key: `passage:${npcId}`,
        targetNpcId: npcId,
        label: `Invite ${who} Aboard`,
        command: `+passage/board ${npcId}`,
        isSecondary: false,
        hasSignedToken: false,
      });
      changed = true;
      continue;
    }

    const crewHire = CREW_HIRE_RE.exec(line);
    if (crewHire) {
      const npcId = `#${crewHire[1]}`;
      const hash = crewHire[2] ?? "";
      if (signedOnly && !hash) continue;
      const who = labelActor(npcId);
      next = upsertOffer(next, {
        key: `crew:${npcId}`,
        targetNpcId: npcId,
        label: `Hire Crew (${who})`,
        command: hash ? `+sortie/hire ${npcId}=${hash}` : `+sortie/hire ${npcId}`,
        isSecondary: false,
        hasSignedToken: Boolean(hash),
      });
      changed = true;
      continue;
    }

    const crewBoard = !signedOnly ? CREW_BOARD_RE.exec(line) : null;
    if (crewBoard) {
      const npcId = `#${crewBoard[1]}`;
      const who = labelActor(npcId);
      next = upsertOffer(next, {
        key: `crew:${npcId}`,
        targetNpcId: npcId,
        label: `Board Crew (${who})`,
        command: `+sortie/board ${npcId}`,
        isSecondary: false,
        hasSignedToken: false,
      });
      changed = true;
      continue;
    }

    const qAcc = QUEST_ACCEPT_RE.exec(line);
    if (qAcc) {
      const npcId = `#${qAcc[1]}`;
      remember(npcId, speakerName);
      const who = labelActor(npcId);
      next = upsertOffer(next, {
        key: `quest_accept:${npcId}`,
        targetNpcId: npcId,
        label: `Accept Quest (${who})`,
        command: `+quest/accept ${npcId}=${qAcc[2]}.${qAcc[3]}`,
        isSecondary: false,
        hasSignedToken: true,
      });
      changed = true;
      continue;
    }

    const qDec = QUEST_DECLINE_RE.exec(line);
    if (qDec) {
      const npcId = `#${qDec[1]}`;
      remember(npcId, speakerName);
      const who = labelActor(npcId);
      next = upsertOffer(next, {
        key: `quest_decline:${npcId}`,
        targetNpcId: npcId,
        label: `Decline (${who})`,
        command: `+quest/decline ${npcId}=${qDec[2]}.${qDec[3]}`,
        isSecondary: true,
        hasSignedToken: true,
      });
      changed = true;
      continue;
    }

    // Review B-29: Unsigned commerce / contract offers (`+survey/accept`, `+core/accept`,
    // `+market/accept`) come only from the server's own marked offers, never from speech.
    if (signedOnly) continue;

    const surveyAcc = SURVEY_ACCEPT_RE.exec(line);
    if (surveyAcc && surveyAcc[1]) {
      const sid = surveyAcc[1];
      next = upsertOffer(next, {
        key: `survey:${sid}`,
        targetNpcId: sid,
        // The server states the terms and files nothing until the player adds `go`.
        label: `Review Survey ${sid}`,
        command: `+survey/accept ${sid}`,
        isSecondary: false,
        hasSignedToken: false,
      });
      changed = true;
      continue;
    }

    const coreAcc = CORE_ACCEPT_RE.exec(line);
    if (coreAcc) {
      const cid = `#${coreAcc[1]}`;
      next = upsertOffer(next, {
        key: `core:${cid}`,
        targetNpcId: cid,
        // The server states the price and takes nothing until the player adds `=go`.
        label: `Review Core ${cid}`,
        command: `+core/accept ${cid}`,
        isSecondary: false,
        hasSignedToken: false,
      });
      changed = true;
      continue;
    }

    const mktAcc = MARKET_ACCEPT_RE.exec(line);
    if (mktAcc && mktAcc[1]) {
      const qid = mktAcc[1];
      const quoted = QUOTE_TOTAL_RE.exec(lines[0] ?? "");
      const total = quoted?.[1] ?? quoted?.[2];
      next = upsertOffer(next, {
        key: `market:${qid}`,
        targetNpcId: qid,
        label: total ? `Accept Quote #${qid} (${total})` : `Accept Quote #${qid}`,
        command: `+market/accept ${qid}`,
        isSecondary: false,
        hasSignedToken: false,
      });
      changed = true;
    }
  }

  return changed ? next : (current as ChatOfferAction[]);
}

export function consumeChatOfferKey(
  current: readonly ChatOfferAction[],
  key: string,
): ChatOfferAction[] {
  const chosen = current.find((o) => o.key === key);
  if (!chosen) return current.slice();
  if (chosen.key.startsWith("quest_") && chosen.targetNpcId) {
    return current.filter(
      (o) => !(o.key.startsWith("quest_") && o.targetNpcId === chosen.targetNpcId),
    );
  }
  return current.filter((o) => o.key !== key);
}

const PASSAGE_TOKEN_LINE_RE = /^\s*\+passage\/accept\s+#\d+=\d+\.\d+\.[0-9a-fA-F]{12,64}\s*$/i;
const PASSAGE_SHORT_HINT_RE = /\(Or simply type:\s*\+passage\/accept\s+#\d+\)\s*/gi;
const QUEST_TOKEN_LINE_RE = /^\s*\+quest\/(?:accept|decline)\s+#\d+=\d+\.[0-9a-fA-F]{12,64}\s*$/i;
const INLINE_PASSAGE_TOKEN_RE = /\+passage\/accept\s+#\d+=\d+\.\d+\.[0-9a-fA-F]{12,64}/gi;
const INLINE_QUEST_TOKEN_RE = /\+quest\/(?:accept|decline)\s+#\d+=\d+\.[0-9a-fA-F]{12,64}/gi;

const SILENT_EXACT_OR_PREFIX_VERBS = new Set([
  "+market/jobs",
  "+market/history",
  "+market/depth",
  "+market/mine",
  "+market/orders",
  "+market/list",
  "+works",
  "+yard",
  "+core",
  "+bay",
  "+debts",
  "+ship/orders",
  "+ship/hold",
  "+credit",
  "@account/list",
  "@account/show",
  "@econ/approvals",
  "@econ/history",
  "@hold/list",
  "@hold/show",
  "@obligation/list",
  "@obligation/show",
  "@contract/list",
  "@contract/show",
  "@asset/list",
  "@asset/show",
  "@vault/list",
  "@vault/show",
  "@unitgrant/list",
  "@unitgrant/check",
  "@facility/show",
  "@wo/list",
  "@wo/show",
  "@wo/quote",
  "@deposit/list",
  "@deposit/show",
  "@claim/show",
  "@license/show",
  "@license",
  "@salvage/status",
  "@inv/show",
  "@inv/reservations",
  "+salvage",
  "+salvage/forsale",
  "+salvage/inspect",
  "+salvage/jobs",
  "+sortie/crew",
  "+sortie/contract",
  "+coop/statement",
  "+locker",
  "@facility/list",
  "+factions",
  "+faction",
  "+standing",
  "+clocks",
  "+territory",
  "+operation",
  "+chronicle",
  "+chronicle/archive",
  "+hull/box",
  "+notes",
  "+stations",
  "+relay/outbox",
  "+relay/purchases",
  "+relay/receipts",
  "+record",
  "+enduser",
  "+enduser/show",
  "+jobs",
  "+job",
  "+travel/status",
  "+seat/list",
  "+crewcall/list",
  "+timestop/who",
  "+recap",
  "+recap/archive",
  "+intel",
  "+npc/relationship",
  "+npc/lore",
  "+muster",
  "+build/status",
  "+build/show",
  "+ship/captives",
  "@corridor/show",
  "@corridor/rules",
  "@corridor/domain",
  "+minds",
  "+minds/next",
  "+minds/holdings",
  "+sortie/plans",
  "+sortie/invitations",
  "+sortie/plan",
  "+sortie/active",
  "+sortie/preflight",
  "+sortie/operation",
  "+sortie/history",
  "+sortie/command-grants",
  "@station/show",
  "@journey",
  "@journey/show",
  "@journey/plan",
  "@mind/list",
  "@mind/info",
  "@mind/check",
  "@mind/doctrine",
  "@mind/proves",
  "@mind/proving",
  "@mind/report",
  "@recovery/status",
  "+contacts",
  "+contact",
  "@prop/envelopes",
  "@formation/list",
  "@formation/show",
  "@op/list",
  "@op/show",
  "@op/brief",
  "@op/full",
]);

const SILENT_BARE_ONLY_VERBS = new Set([
  "+haul",
  "+escort",
  "+survey",
  "+passage",
  "+party",
  "+law",
  "+home",
  "+guest",
  "+focus",
  "+relay",
  "+travel",
  "+stakeout",
  "+orders",
  "+scene",
  "+relaypair",
  "+relayfleet",
  "+field",
  "+tv",
  "+build",
  "+ship/mind",
  "+ship/posture",
  "+tv/permissions",
  "+tv/1/permissions",
  "+tv/2/permissions",
  "+tv/3/permissions",
  "+tv/4/permissions",
]);

/**
 * Wave A (P1): Classifies read-only UI hydration queries so modal tab switches do not spam
 * raw `> +works` echoes and ASCII tables into the player's RP scrollback.
 */
export function isBackgroundUiQuery(cmd: string): boolean {
  const trimmed = (cmd ?? "").trim();
  if (!trimmed) return false;
  if (/^\+tv(?:\/[1-4])?\s+posture$/i.test(trimmed)) return true;
  if (/^@tacsim\/time\s+show$/i.test(trimmed)) return true;
  if (/^@tacsim\/pack\s+(?:list|show\b)/i.test(trimmed)) return true;
  const sp = trimmed.indexOf(" ");
  const verb = (sp > 0 ? trimmed.slice(0, sp) : trimmed).toLowerCase();
  const rest = sp > 0 ? trimmed.slice(sp + 1).trim() : "";
  if (SILENT_EXACT_OR_PREFIX_VERBS.has(verb)) return true;
  if (SILENT_BARE_ONLY_VERBS.has(verb)) return rest.length === 0;
  return false;
}

/**
 * Urgent errors, refusals, departures, arrivals, or combat events that should always
 * appear in the main scrollback even during a silent UI query window.
 */
export function shouldAlwaysShowSysInScrollback(plainLine: string): boolean {
  if (!plainLine || !plainLine.trim()) return false;
  return /\b(?:refused|cannot|error|clearance granted|berth clamps|docked at|settled on the pad|fired|launched torpedo|doing that too fast|too many commands queued|too many actions are committing|still committing)\b/i.test(
    plainLine,
  );
}

/**
 * Wave A (P1): Strips raw signed HMAC offer tokens (`+passage/accept #801=30000...`,
 * `+quest/accept #18=...`) from graphical chat prose & 3D speech bubbles AFTER
 * `foldChatOffersFromLine` has extracted the offer chip.
 */
export function sanitizeChatOfferProse(rawText: string): string {
  if (!rawText) return rawText;
  const hasRawToken =
    INLINE_PASSAGE_TOKEN_RE.test(rawText) ||
    PASSAGE_SHORT_HINT_RE.test(rawText) ||
    INLINE_QUEST_TOKEN_RE.test(rawText);
  INLINE_PASSAGE_TOKEN_RE.lastIndex = 0;
  PASSAGE_SHORT_HINT_RE.lastIndex = 0;
  INLINE_QUEST_TOKEN_RE.lastIndex = 0;
  if (!hasRawToken) return rawText;

  const lines = rawText.replace(/\r\n/g, "\n").split("\n");
  const kept: string[] = [];
  let sawPassage = false;
  let sawQuest = false;

  for (const rawLine of lines) {
    if (PASSAGE_TOKEN_LINE_RE.test(rawLine)) {
      sawPassage = true;
      continue;
    }
    if (QUEST_TOKEN_LINE_RE.test(rawLine)) {
      sawQuest = true;
      continue;
    }
    let cleaned = rawLine;
    if (PASSAGE_SHORT_HINT_RE.test(cleaned)) {
      sawPassage = true;
      PASSAGE_SHORT_HINT_RE.lastIndex = 0;
      cleaned = cleaned.replace(PASSAGE_SHORT_HINT_RE, "");
    }
    if (INLINE_PASSAGE_TOKEN_RE.test(cleaned)) {
      sawPassage = true;
      INLINE_PASSAGE_TOKEN_RE.lastIndex = 0;
      cleaned = cleaned.replace(INLINE_PASSAGE_TOKEN_RE, "the Accept Passage button");
    }
    if (INLINE_QUEST_TOKEN_RE.test(cleaned)) {
      sawQuest = true;
      INLINE_QUEST_TOKEN_RE.lastIndex = 0;
      cleaned = cleaned.replace(INLINE_QUEST_TOKEN_RE, "the Quest button");
    }
    cleaned = cleaned.replace(
      /If those exact terms suit you,\s*confirm:\s*$/i,
      "Use the Accept Passage button below to confirm.",
    );
    if (cleaned.trim()) kept.push(cleaned.trim());
  }

  if (kept.length === 0) {
    if (sawPassage) kept.push("Use the Accept Passage button below to confirm.");
    else if (sawQuest) kept.push("Use the Quest buttons below to respond.");
  }

  return kept.join(" ");
}
