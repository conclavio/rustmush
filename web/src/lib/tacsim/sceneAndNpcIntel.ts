/**
 * Wave T: Pure state folders, parsers, and safe command builders for:
 * - RP Turn-Based Scenes (`+scene`, `+timestop/*`)
 * - Informant Intel Log (`+intel`, `+intel <subject>`, `+intel/clear`)
 * The recap (`+recap`), a relationship and an NPC's lore (`+npc/*`) are only read, so the window shows the
 * server's words.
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

export type SceneIntelStream =
  | "none"
  | "scene_participants"
  | "scene_consent"
  | "intel_list";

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

  hasIntelData: boolean;
  intelHeader: string;
  intelNotice: string;
  intelRecords: InformantIntelEntry[];

  stream: SceneIntelStream;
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

    hasIntelData: false,
    intelHeader: "",
    intelNotice: "",
    intelRecords: [],

    stream: "none",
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

const SCENE_HEADER_RE = /^(.+?)\s+\(scene\s+#(\d+)\)\s+[—-]+\s+(.+)$/;
const ROUND_TURN_RE = /^Round\s+(\d+)\s+[—-]+\s+(.+)$/;
const INTEL_HEADER_RE =
  /^(?:Your intel log|Intel about\s+.+?)\s+[—-]+\s+\d+\s+records?,\s+newest first:$/i;
const INTEL_ROW_RE =
  /^(\S+)\s+ago\s+(.+?)\s+\[([^\]]+)\](?:\s+in\s+([^:]+))?:\s*(.+?)\s{2,}\(([^)]+)\)(?:\s{2,}\[to\s+([^\]]+)\])?$/;

function foldLine(
  state: SceneAndNpcIntelState,
  rawLine: string,
): { next: SceneAndNpcIntelState; changed: boolean } {
  if (!rawLine || !rawLine.trim()) return { next: state, changed: false };
  const indented = rawLine.startsWith("  ");
  const trimmed = rawLine.trim();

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

  if (!indented && state.stream !== "none") {
    return { next: { ...state, stream: "none" }, changed: false };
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
