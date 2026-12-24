/**
 * Wave T: Safe command builders for turn-based scenes (`+timestop/*`), the intel log (`+intel/clear`), and what is only
 * read: the recap (`+recap`), a relationship and an NPC's lore (`+npc/*`). The scene and the intel log themselves come
 * from the feeds `scenes` and `intel` (`worldFeeds.ts`).
 */

function sanitizeToken(raw: string | null | undefined, maxLen: number): string {
  const cleaned = (raw ?? "").replace(/[\r\n]+/g, " ").trim();
  return cleaned.length > maxLen ? cleaned.slice(0, maxLen).trim() : cleaned;
}

export type TimestopAction = "start" | "next" | "pause" | "resume" | "rewind" | "leave" | "end";

export function buildTimestopCommand(action: TimestopAction): string {
  return action === "start" ? "+timestop" : `+timestop/${action}`;
}

export function buildRecapCommand(archivePage?: number | null): string {
  if (archivePage === undefined || archivePage === null) return "+recap";
  const page = Math.max(0, Math.floor(archivePage));
  return `+recap/archive ${page}`;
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
