/**
 * Pure parser and state-folder for 1-click actionable offers spoken or printed
 * in chat (`+passage/accept`, `+passage/board`, `+sortie/hire`, `+sortie/board`,
 * `+quest/accept`, `+quest/decline`, `+survey/accept`, `+core/accept`, `+market/accept`).
 */

export interface ChatOfferAction {
  key: string;
  targetNpcId: string;
  label: string;
  command: string;
  isSecondary: boolean;
  hasSignedToken: boolean;
}

export const MAX_CHAT_OFFERS = 3;

const ACTOR_HEADER_RE = /^([^:()\r\n]{2,60}?)\s+\(#(\d+)\):/;
const PASSAGE_TOKEN_RE = /\+passage\/accept\s+#(\d+)=(\d+)\.(\d+)\.([0-9a-fA-F]{12,64})\b/i;
const PASSAGE_SHORT_RE = /\+passage\/accept\s+#(\d+)(?!=)\b/i;
const PASSAGE_BOARD_RE = /\+passage\/board\s+#(\d+)\b/i;
const CREW_HIRE_RE = /\+sortie\/hire\s+#(\d+)(?:=([0-9a-fA-F]{64}))?\b/i;
const CREW_BOARD_RE = /\+sortie\/board\s+#(\d+)\b/i;
const QUEST_ACCEPT_RE = /\+quest\/accept\s+#(\d+)=(\d+)\.([0-9a-fA-F]{12,64})\b/i;
const QUEST_DECLINE_RE = /\+quest\/decline\s+#(\d+)=(\d+)\.([0-9a-fA-F]{12,64})\b/i;
const SURVEY_ACCEPT_RE = /\+survey\/accept\s+([A-Za-z0-9_#-]+)\s+go\b/i;
const CORE_ACCEPT_RE = /\+core\/accept\s+#(\d+)=go\b/i;
const MARKET_ACCEPT_RE = /\+market\/accept\s+#?(\d+)\b/i;

function shortActorName(fullName: string | null | undefined): string {
  const trimmed = (fullName ?? "").trim();
  if (!trimmed) return "";
  const first = trimmed.split(/\s+/)[0] ?? trimmed;
  return first.replace(/[,:;]+$/, "");
}

function upsertOffer(list: ChatOfferAction[], next: ChatOfferAction): ChatOfferAction[] {
  const idx = list.findIndex((o) => o.key === next.key);
  if (idx >= 0) {
    const copy = list.slice();
    copy[idx] = next;
    return copy;
  }
  const copy = list.length >= MAX_CHAT_OFFERS ? list.slice(1) : list.slice();
  copy.push(next);
  return copy;
}

export function foldChatOffersFromLine(
  current: readonly ChatOfferAction[],
  knownActorNames: Map<string, string>,
  rawText: string,
  speakerName?: string | null,
): ChatOfferAction[] {
  if (!rawText || !rawText.trim()) return current as ChatOfferAction[];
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

  for (const rawLine of rawText.split(/\r?\n/)) {
    const line = rawLine.trim();
    if (!line) continue;

    const hdr = ACTOR_HEADER_RE.exec(line);
    if (hdr) {
      const name = hdr[1]?.trim();
      const id = `#${hdr[2]}`;
      if (name) knownActorNames.set(id, name);
    }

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

    const passShort = PASSAGE_SHORT_RE.exec(line);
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

    const passBoard = PASSAGE_BOARD_RE.exec(line);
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

    const crewBoard = CREW_BOARD_RE.exec(line);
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

    const surveyAcc = SURVEY_ACCEPT_RE.exec(line);
    if (surveyAcc && surveyAcc[1]) {
      const sid = surveyAcc[1];
      next = upsertOffer(next, {
        key: `survey:${sid}`,
        targetNpcId: sid,
        label: `Accept Survey ${sid}`,
        command: `+survey/accept ${sid} go`,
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
        label: `Buy Core ${cid}`,
        command: `+core/accept ${cid}=go`,
        isSecondary: false,
        hasSignedToken: false,
      });
      changed = true;
      continue;
    }

    const mktAcc = MARKET_ACCEPT_RE.exec(line);
    if (mktAcc && mktAcc[1]) {
      const qid = mktAcc[1];
      next = upsertOffer(next, {
        key: `market:${qid}`,
        targetNpcId: qid,
        label: `Accept Quote #${qid}`,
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
