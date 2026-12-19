/**
 * Wave T: Pure state folders, parsers, and safe command builders for:
 * - RP Turn-Based Scenes & Narrative Recap Archive (`+scene`, `+timestop/*`, `+recap`, `+recap/archive`)
 * - Informant Intel Log (`+intel`, `+intel <subject>`, `+intel/clear`)
 * - Private NPC Relationships & Authored Lore (`+npc/relationship`, `+npc/lore`)
 */

export interface SceneParticipantEntry {
  name: string;
  isCurrentTurn: boolean;
}

export interface InformantIntelEntry {
  ago: string;
  subject: string;
  kind: string;
  room: string;
  detail: string;
  provenance: string;
  factionPool: string;
}

export interface NpcRelationshipSnapshot {
  hasData: boolean;
  targetNpc: string;
  familiarity: string;
  trust: string;
  disposition: string;
  factionName: string;
  factionStandingBand: string;
  notice: string;
}

export type SceneIntelStream =
  | "none"
  | "scene_participants"
  | "scene_consent"
  | "recap_lines"
  | "intel_list"
  | "npc_relationship"
  | "npc_lore";

export interface SceneAndNpcIntelState {
  hasSceneCheck: boolean;
  inScene: boolean;
  sceneId: string;
  sceneTitle: string;
  sceneStatus: string;
  sceneRound: number;
  turnLine: string;
  nudgeLine: string;
  participants: SceneParticipantEntry[];
  consentLines: string[];

  recapHeader: string;
  recapArchivePage: number | null;
  recapHasOlderArchive: boolean;
  recapNotice: string;
  recapLines: string[];

  hasIntelData: boolean;
  intelHeader: string;
  intelNotice: string;
  intelRecords: InformantIntelEntry[];

  relationship: NpcRelationshipSnapshot;
  loreTargetNpc: string;
  loreTopic: string;
  loreNotice: string;
  loreLines: string[];

  stream: SceneIntelStream;
  awaitingLoreReply: boolean;
}

export function emptySceneAndNpcIntelState(): SceneAndNpcIntelState {
  return {
    hasSceneCheck: false,
    inScene: false,
    sceneId: "",
    sceneTitle: "",
    sceneStatus: "",
    sceneRound: 0,
    turnLine: "",
    nudgeLine: "",
    participants: [],
    consentLines: [],

    recapHeader: "",
    recapArchivePage: null,
    recapHasOlderArchive: false,
    recapNotice: "",
    recapLines: [],

    hasIntelData: false,
    intelHeader: "",
    intelNotice: "",
    intelRecords: [],

    relationship: {
      hasData: false,
      targetNpc: "",
      familiarity: "",
      trust: "",
      disposition: "",
      factionName: "",
      factionStandingBand: "",
      notice: "",
    },
    loreTargetNpc: "",
    loreTopic: "",
    loreNotice: "",
    loreLines: [],

    stream: "none",
    awaitingLoreReply: false,
  };
}

function sanitizeToken(raw: string | null | undefined, maxLen: number): string {
  const cleaned = (raw ?? "").replace(/[\r\n]+/g, " ").trim();
  return cleaned.length > maxLen ? cleaned.slice(0, maxLen).trim() : cleaned;
}

function grp(m: RegExpMatchArray, i: number): string {
  return (m[i] ?? "").trim();
}

export type TimestopAction = "start" | "who" | "next" | "pause" | "resume" | "rewind" | "leave" | "end";

export function buildTimestopCommand(action: TimestopAction): string {
  return action === "start" ? "+timestop" : `+timestop/${action}`;
}

export function buildRecapCommand(archivePage?: number | null): string {
  if (archivePage === undefined || archivePage === null) return "+recap";
  const page = Math.max(0, Math.floor(archivePage));
  return `+recap/archive ${page}`;
}

export function buildIntelQueryCommand(subjectFilter?: string | null): string {
  const clean = sanitizeToken(subjectFilter, 64);
  return clean ? `+intel ${clean}` : "+intel";
}

export function buildIntelClearCommand(): string {
  return "+intel/clear";
}

export function buildNpcRelationshipCommand(npcName: string): string | null {
  const clean = sanitizeToken(npcName, 64).replace(/=/g, "").trim();
  return clean ? `+npc/relationship ${clean}` : null;
}

export function buildNpcLoreCommand(npcName: string, topic: string): string | null {
  const cleanNpc = sanitizeToken(npcName, 64).replace(/=/g, "").trim();
  const cleanTopic = sanitizeToken(topic, 128);
  if (!cleanNpc || !cleanTopic) return null;
  return `+npc/lore ${cleanNpc}=${cleanTopic}`;
}

export function prepareRecapQuery(
  state: SceneAndNpcIntelState,
  archivePage: number | null,
): SceneAndNpcIntelState {
  return {
    ...state,
    recapArchivePage: archivePage,
    recapLines: [],
    recapNotice: "",
    stream: "recap_lines",
  };
}

export function prepareRelationshipQuery(
  state: SceneAndNpcIntelState,
  npcName: string,
): SceneAndNpcIntelState {
  return {
    ...state,
    relationship: {
      ...state.relationship,
      targetNpc: sanitizeToken(npcName, 64),
      notice: "",
    },
  };
}

export function prepareLoreQuery(
  state: SceneAndNpcIntelState,
  npcName: string,
  topic: string,
): SceneAndNpcIntelState {
  return {
    ...state,
    loreTargetNpc: sanitizeToken(npcName, 64),
    loreTopic: sanitizeToken(topic, 128),
    loreNotice: "",
    loreLines: [],
    awaitingLoreReply: true,
    stream: "npc_lore",
  };
}

const SCENE_HEADER_RE = /^(.+?)\s+\(scene\s+#(\d+)\)\s+[—-]+\s+(.+)$/;
const ROUND_TURN_RE = /^Round\s+(\d+)\s+[—-]+\s+(.+)$/;
const RECAP_HEADER_RE =
  /^Recap of\s+(.+?)\s+\(scene\s+#(\d+)\)(?:\s+[—-]+\s+as you witnessed it:|:\s*(.+))$/;
// Review B-43: server emits `Recap of {title} (scene #{id}), archive page {page} — as you witnessed it:` (`mush-scenes/src/commands.rs:1418`).
const RECAP_ARCHIVE_HEADER_RE =
  /^(?:Recap of\s+.+?\s+\(scene\s+#\d+\),\s*archive\s+page\s+(\d+)\s+[—-]+\s+as you witnessed it:|(?:Archive recap|Recap archive)\b.*page\s+(\d+))/i;
const INTEL_HEADER_RE =
  /^(?:Your intel log|Intel about\s+.+?)\s+[—-]+\s+\d+\s+records?,\s+newest first:$/i;
const INTEL_ROW_RE =
  /^(\S+)\s+ago\s+(.+?)\s+\[([^\]]+)\](?:\s+in\s+([^:]+))?:\s*(.+?)\s{2,}\(([^)]+)\)(?:\s{2,}\[to\s+([^\]]+)\])?$/;
const REL_FAMILIARITY_RE = /^Familiarity:\s*([^.]+)\.?$/i;
const REL_TRUST_RE = /^Trust:\s*([^.]+)\.?$/i;
const REL_DISPOSITION_RE = /^Disposition:\s*([^.]+)\.?$/i;
const REL_STANDING_RE = /^Public standing with\s+(.+?):\s*([^.]+)\./i;
const LORE_ENTRY_RE = /^([^:]{1,128}):\s+(.+)$/;

function foldLine(
  state: SceneAndNpcIntelState,
  rawLine: string,
): { next: SceneAndNpcIntelState; changed: boolean } {
  if (!rawLine || !rawLine.trim()) return { next: state, changed: false };
  const indented = rawLine.startsWith("  ");
  const trimmed = rawLine.trim();

  // ---- Narrative Recap (+recap / +recap/archive) — check archive BEFORE RECAP_HEADER_RE ----
  if (
    /^Nothing of scene #\d+ is archived yet;/i.test(trimmed) ||
    trimmed === "No such archive page."
  ) {
    return {
      next: {
        ...state,
        recapNotice: trimmed,
        recapHasOlderArchive: false,
        stream: "none",
      },
      changed: true,
    };
  }
  const rah = trimmed.match(RECAP_ARCHIVE_HEADER_RE);
  if (rah) {
    const pageStr = grp(rah, 1) || grp(rah, 2);
    return {
      next: {
        ...state,
        recapHeader: trimmed,
        recapArchivePage: Number.parseInt(pageStr, 10) || 0,
        recapLines: [],
        recapNotice: "",
        stream: "recap_lines",
      },
      changed: true,
    };
  }

  const rh = trimmed.match(RECAP_HEADER_RE);
  if (rh) {
    const inlineMsg = grp(rh, 3);
    if (inlineMsg) {
      return {
        next: {
          ...state,
          recapHeader: trimmed,
          recapLines: [],
          recapNotice: inlineMsg,
          recapHasOlderArchive: inlineMsg.toLowerCase().includes("+recap/archive"),
          stream: "none",
        },
        changed: true,
      };
    }
    return {
      next: {
        ...state,
        recapHeader: trimmed,
        recapLines: [],
        recapNotice: "",
        recapHasOlderArchive: false,
        stream: "recap_lines",
      },
      changed: true,
    };
  }

  // ---- RP Scene (+scene / +timestop/who) ----
  if (trimmed === "You are not in a scene.") {
    return {
      next: {
        ...state,
        hasSceneCheck: true,
        inScene: false,
        sceneTitle: "",
        sceneStatus: "idle",
        sceneRound: 0,
        turnLine: "",
        participants: [],
        consentLines: [],
        recapNotice: trimmed,
        stream: "none",
      },
      changed: true,
    };
  }

  const sh = trimmed.match(SCENE_HEADER_RE);
  if (sh) {
    return {
      next: {
        ...state,
        hasSceneCheck: true,
        inScene: true,
        sceneTitle: grp(sh, 1),
        sceneId: grp(sh, 2),
        sceneStatus: grp(sh, 3),
        participants: [],
        consentLines: [],
        nudgeLine: "",
        stream: "none",
      },
      changed: true,
    };
  }

  const rt = trimmed.match(ROUND_TURN_RE);
  if (rt && state.inScene) {
    return {
      next: {
        ...state,
        sceneRound: Number.parseInt(grp(rt, 1), 10) || 0,
        turnLine: trimmed,
      },
      changed: true,
    };
  }

  if (trimmed === "Participants (turn order):") {
    return {
      next: { ...state, participants: [], stream: "scene_participants" },
      changed: true,
    };
  }

  if (trimmed === "Consent:") {
    return {
      next: { ...state, consentLines: [], stream: "scene_consent" },
      changed: true,
    };
  }

  if (trimmed.startsWith("Nudge:")) {
    return {
      next: { ...state, nudgeLine: trimmed, stream: "none" },
      changed: true,
    };
  }

  if (indented && state.stream === "scene_participants") {
    if (trimmed.toLowerCase().startsWith("(paused by")) {
      return { next: { ...state, nudgeLine: trimmed }, changed: true };
    }
    const isCurrentTurn = trimmed.endsWith("<=");
    const name = isCurrentTurn ? trimmed.slice(0, -2).trim() : trimmed;
    if (name) {
      return {
        next: {
          ...state,
          participants: [...state.participants, { name, isCurrentTurn }],
        },
        changed: true,
      };
    }
  }

  if (indented && state.stream === "scene_consent") {
    return {
      next: { ...state, consentLines: [...state.consentLines, trimmed] },
      changed: true,
    };
  }

  if (indented && state.stream === "recap_lines") {
    if (trimmed.toLowerCase().includes("+recap/archive")) {
      return {
        next: { ...state, recapHasOlderArchive: true, recapNotice: trimmed },
        changed: true,
      };
    }
    return {
      next: { ...state, recapLines: [...state.recapLines, trimmed] },
      changed: true,
    };
  }

  // ---- Informant Intel Log (+intel) ----
  if (
    trimmed.startsWith("You have no intel on file.") ||
    trimmed.startsWith("No intel on file about ")
  ) {
    return {
      next: {
        ...state,
        hasIntelData: true,
        intelHeader: "",
        intelRecords: [],
        intelNotice: trimmed,
        stream: "none",
      },
      changed: true,
    };
  }

  if (trimmed.startsWith("Cleared ") && trimmed.toLowerCase().includes("personal intel")) {
    return {
      next: { ...state, intelNotice: trimmed, stream: "none" },
      changed: true,
    };
  }

  if (INTEL_HEADER_RE.test(trimmed)) {
    return {
      next: {
        ...state,
        hasIntelData: true,
        intelHeader: trimmed,
        intelNotice: "",
        intelRecords: [],
        stream: "intel_list",
      },
      changed: true,
    };
  }

  if (indented && state.stream === "intel_list") {
    const im = trimmed.match(INTEL_ROW_RE);
    if (im) {
      return {
        next: {
          ...state,
          intelRecords: [
            ...state.intelRecords,
            {
              ago: grp(im, 1),
              subject: grp(im, 2),
              kind: grp(im, 3),
              room: grp(im, 4),
              detail: grp(im, 5),
              provenance: grp(im, 6),
              factionPool: grp(im, 7),
            },
          ],
        },
        changed: true,
      };
    }
  }

  // ---- Private NPC Relationship (+npc/relationship) ----
  if (trimmed === "Your relationship with this NPC:") {
    return {
      next: {
        ...state,
        relationship: {
          ...state.relationship,
          hasData: true,
          familiarity: "",
          trust: "",
          disposition: "",
          factionName: "",
          factionStandingBand: "",
          notice: "",
        },
        stream: "npc_relationship",
      },
      changed: true,
    };
  }

  if (trimmed === "No relationship is available here.") {
    return {
      next: {
        ...state,
        relationship: {
          ...state.relationship,
          hasData: false,
          notice: trimmed,
        },
        stream: "none",
      },
      changed: true,
    };
  }

  if (state.stream === "npc_relationship") {
    const fm = trimmed.match(REL_FAMILIARITY_RE);
    if (fm) {
      return {
        next: { ...state, relationship: { ...state.relationship, familiarity: grp(fm, 1) } },
        changed: true,
      };
    }
    const tm = trimmed.match(REL_TRUST_RE);
    if (tm) {
      return {
        next: { ...state, relationship: { ...state.relationship, trust: grp(tm, 1) } },
        changed: true,
      };
    }
    const dm = trimmed.match(REL_DISPOSITION_RE);
    if (dm) {
      return {
        next: { ...state, relationship: { ...state.relationship, disposition: grp(dm, 1) } },
        changed: true,
      };
    }
    const sm = trimmed.match(REL_STANDING_RE);
    if (sm) {
      return {
        next: {
          ...state,
          relationship: {
            ...state.relationship,
            factionName: grp(sm, 1),
            factionStandingBand: grp(sm, 2),
          },
        },
        changed: true,
      };
    }
    if (trimmed.startsWith("Personal feelings and public reputation")) {
      return {
        next: {
          ...state,
          relationship: { ...state.relationship, notice: trimmed },
          stream: "none",
        },
        changed: true,
      };
    }
  }

  // ---- Private NPC Lore (+npc/lore) ----
  if (trimmed === "No lore is available on that topic.") {
    return {
      next: {
        ...state,
        loreLines: [],
        loreNotice: trimmed,
        awaitingLoreReply: false,
        stream: "none",
      },
      changed: true,
    };
  }

  if (state.awaitingLoreReply && state.stream === "npc_lore") {
    if (LORE_ENTRY_RE.test(trimmed)) {
      return {
        next: {
          ...state,
          loreLines: [...state.loreLines, trimmed],
          loreNotice: "",
        },
        changed: true,
      };
    }
    return {
      next: { ...state, awaitingLoreReply: false, stream: "none" },
      changed: false,
    };
  }

  if (!indented && (state.stream !== "none" || state.awaitingLoreReply)) {
    return {
      next: { ...state, stream: "none", awaitingLoreReply: false },
      changed: false,
    };
  }
  return { next: state, changed: false };
}

export function foldSceneAndNpcIntelOutput(
  state: SceneAndNpcIntelState,
  text: string,
): { next: SceneAndNpcIntelState; changed: boolean } {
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
