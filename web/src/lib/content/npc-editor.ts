// Pure data model, validation bounds, port-cascade helpers, and JSON patchers
// for Cut CS.1 — NPC Studio (Station Cast, Crew, Passengers, and Lore Pools)
// (doc 34 §3, D-34-3, D-34-4, D-34-8, D-34-9).
import type { JsonValue } from "../proto";
import type { CatalogData, PackSummary } from "./store";

export type NpcRoleFilter = "all" | "station" | "crew" | "passenger" | "lore";

export const CREW_DUTIES: readonly string[] = ["mining", "combat", "recovery", "technician"];

export const NPC_BOUNDS = {
  maxNameBytes: 64,
  maxPersonaBytes: 8 * 1024,
  maxBackgroundBytes: 32 * 1024,
  maxSpeechBytes: 4 * 1024,
  maxListItems: 64,
  maxFallbackItems: 32,
  maxWatchItems: 128,
  maxItemBytes: 2 * 1024,
  maxPassengerTextBytes: 500,
} as const;

export interface LoreFactItem {
  tier: "public" | "guarded" | "secret";
  subject: string;
  fact: string;
  source: string;
}

export interface CrewTermsModel {
  schema: 1;
  npc: string;
  port: string;
  /** As the file has them: a duty that is not in `CREW_DUTIES` stays until the author removes it. */
  duties: string[];
  /** The game has no such term and nothing writes it. `cast-pack-audit.ts` still reads it. */
  fee_minor: number;
  entryKey?: string;
  entryKind?: "crew_offer" | "crew_for_hire";
  mission_scope?: string;
}

export interface PassengerTermsModel {
  npc: string;
  origin: string;
  destination: string;
  opening_fare_minor: number;
  max_fare_minor: number;
  funding_minor: number;
  /** The game has no such term and nothing writes it. `cast-pack-audit.ts` still reads it. */
  deadline_days: number;
  entryKey?: string;
}

/** The venue of the port of a station. The game offers a person only at the port of the station they stand in. */
export function venueOfStation(ports: CatalogData["ports"], roomPack: string): string {
  return ports.find((port) => port.area === roomPack)?.venue || "ceres";
}

/** The terms of a new crew hire. The port is a venue word, as the server matches it. */
export function newCrewTerms(npc: string, port = "ceres"): CrewTermsModel {
  return { schema: 1, npc, port, duties: ["recovery"], fee_minor: 0 };
}

/** The terms of a new passenger. The ports are venue words, as the server matches them, and they differ. */
export function newPassengerTerms(npc: string, origin = "ceres"): PassengerTermsModel {
  return {
    npc,
    origin,
    destination: origin === "stickney" ? "ceres" : "stickney",
    opening_fare_minor: 45_000,
    max_fare_minor: 45_000,
    funding_minor: 45_000,
    deadline_days: 1,
  };
}

export interface NpcEditorModel {
  slug: string;
  entryId: string;
  name: string;
  tier: "major" | "minor" | "extra";
  roomPack: string;
  room: string;
  enabled: boolean;
  cooldownS: number | null;
  dailyTokens: number | null;
  persona: string;
  background: string;
  speechStyle: string;
  goals: string[];
  knows: string[];
  doesNotKnow: string[];
  fallback: string[];
  watch: string[];
  interfaces: string[];
  commandRefs: string[];
  tags: string[];
  lore: LoreFactItem[];
  role: "station" | "crew" | "passenger";
  crewTerms: CrewTermsModel | null;
  passengerTerms: PassengerTermsModel | null;
}

export interface LorePoolEditorModel {
  entryId: string;
  tag: string;
  entries: LoreFactItem[];
}

export function utf8ByteLength(text: string): number {
  return new TextEncoder().encode(text).length;
}

/** Every quest that a prerequisite names, however it does so. */
export function namedQuests(prerequisite: unknown): string[] {
  if (typeof prerequisite === "string") return prerequisite.includes("quest.") ? [prerequisite] : [];
  return prerequisite && typeof prerequisite === "object" ? Object.values(prerequisite).flatMap(namedQuests) : [];
}

/** Every pack that the people and quests of `entries` name. */
function neededPacks(entries: Record<string, unknown>): Set<string> {
  const needed = new Set<string>();
  const need = (id: unknown): void => {
    if (typeof id === "string" && id.trim()) needed.add(id.trim());
  };
  for (const raw of Object.values(entries)) {
    const entry = asRecord(raw);
    const def = asRecord(entry.def);
    if (entry.kind === "npc") need(def.room_pack);
    if (entry.kind !== "quest") continue;
    need(def.npc_pack);
    need(def.turn_in_npc_pack);
    // Only a quest that must be completed binds its pack, as in the server's own rule. `any_of` and
    // `not_completed` do not: two packs may name each other's quests so, and neither can load first.
    const after = asRecord(asRecord(def.prerequisite).completed).quest;
    if (typeof after === "string" && after.includes("/")) need(after.split("/")[0]);
    for (const step of Array.isArray(def.checkpoints) ? def.checkpoints : []) {
      need(asRecord(step).room_pack);
      need(asRecord(asRecord(step).objective).npc_pack);
    }
  }
  return needed;
}

/**
 * Bring `requires` in `doc` in step with an edit of its entries: a pack that they name now is added,
 * and one that only the text before the edit named goes. Every other pin stays as the author wrote it.
 * A new pin takes the catalog's version, which is the repository's. The live world may be ahead of it
 * with a trial, which is in no file. The server raises a pin that is too old when it checks the pack, so
 * an unknown pack starts at 1.
 */
export function reconcileRequires(
  doc: Record<string, unknown>,
  before: JsonValue,
  packs: readonly PackSummary[] = [],
): void {
  const manifest = asRecord(doc.manifest);
  doc.manifest = manifest;
  const needed = neededPacks(asRecord(doc.entries));
  const neededBefore = neededPacks(asRecord(asRecord(before).entries));
  const pins = (Array.isArray(manifest.requires) ? manifest.requires : []).filter((pin) => {
    const id = asRecord(pin).id as string;
    return needed.has(id) || !neededBefore.has(id);
  });
  for (const id of [...needed].sort()) {
    if (id !== manifest.id && !pins.some((pin) => asRecord(pin).id === id)) {
      pins.push({ id, version: packs.find((pack) => pack.id === id)?.version ?? 1 });
    }
  }
  manifest.requires = pins;
}

function asRecord(val: unknown): Record<string, unknown> {
  return val && typeof val === "object" && !Array.isArray(val)
    ? (val as Record<string, unknown>)
    : {};
}

function asStringArray(val: unknown): string[] {
  return Array.isArray(val) ? val.filter((v): v is string => typeof v === "string") : [];
}

function finiteNum(val: unknown): number | null {
  return typeof val === "number" && Number.isFinite(val) ? val : null;
}

/**
 * Write the edit from `before` to `after` into `stored`, which is what the file holds. A field that
 * the editor does not know stays as it is, and so does a default that the author left out. A value
 * that the editor could not read as it stands (`before` differs from it) gives way to `after`.
 */
export function mergeEdit(stored: unknown, before: unknown, after: unknown): unknown {
  const same = (a: unknown, b: unknown): boolean => JSON.stringify(a) === JSON.stringify(b);
  if (Array.isArray(stored) && Array.isArray(before) && Array.isArray(after)) {
    if (stored.length !== before.length) return same(before, after) ? stored : after;
    const free = before.map((_, i) => i);
    return after.map((item, i) => {
      const id = asRecord(item).id;
      let at = free.findIndex((j) => same(before[j], item));
      if (at < 0 && id !== undefined) at = free.findIndex((j) => asRecord(before[j]).id === id);
      if (at < 0 && before.length === after.length) at = free.indexOf(i);
      if (at < 0) return item;
      const [from] = free.splice(at, 1);
      return mergeEdit(stored[from!], before[from!], item);
    });
  }
  const isObject = (v: unknown): boolean => v !== null && typeof v === "object" && !Array.isArray(v);
  if (isObject(stored) && isObject(after)) {
    const old = asRecord(before);
    const next = asRecord(after);
    // Another kind of entry or objective has other fields, so nothing of the old one stays.
    if (asRecord(stored).kind !== next.kind) return after;
    const out = { ...asRecord(stored) };
    for (const key of new Set([...Object.keys(old), ...Object.keys(next)])) {
      const value = mergeEdit(out[key], old[key], next[key]);
      if (value === undefined) delete out[key];
      else out[key] = value;
    }
    return out;
  }
  const read = stored === undefined || before === undefined || same(stored, before);
  return read && same(before, after) ? stored : after;
}

function parseLoreArray(val: unknown): LoreFactItem[] {
  if (!Array.isArray(val)) return [];
  return val.map((item) => {
    const obj = asRecord(item);
    const tier =
      obj.tier === "guarded" || obj.tier === "secret" ? obj.tier : "public";
    return {
      tier,
      subject: typeof obj.subject === "string" ? obj.subject : "",
      fact: typeof obj.fact === "string" ? obj.fact : "",
      source: typeof obj.source === "string" ? obj.source : "",
    };
  });
}

/** Extract all NPC models (paired with crew/passenger companion entries) from a pack JSON document. */
export function extractNpcModels(doc: JsonValue | null): NpcEditorModel[] {
  const root = asRecord(doc);
  const entries = asRecord(root.entries);
  const manifest = asRecord(root.manifest);
  const packId = typeof manifest.id === "string" ? manifest.id : "";

  const crewByNpc = new Map<string, CrewTermsModel>();
  const passengerByNpc = new Map<string, PassengerTermsModel>();

  for (const [entryKey, rawEntry] of Object.entries(entries)) {
    const entry = asRecord(rawEntry);
    const kind = entry.kind;
    const def = asRecord(entry.def);
    if (
      (kind === "crew_for_hire" || kind === "crew_offer") &&
      typeof def.npc === "string"
    ) {
      const terms =
        kind === "crew_offer" && def.terms && typeof def.terms === "object"
          ? asRecord(def.terms)
          : def;
      crewByNpc.set(def.npc, {
        ...newCrewTerms(def.npc),
        port: typeof terms.port === "string" ? terms.port : "ceres",
        duties: asStringArray(terms.duties),
        fee_minor: finiteNum(terms.fee_minor) ?? 0,
        entryKey,
        entryKind: kind === "crew_offer" ? "crew_offer" : "crew_for_hire",
        mission_scope:
          typeof terms.mission_scope === "string"
            ? terms.mission_scope
            : undefined,
      });
    } else if (kind === "passenger" && typeof def.npc === "string") {
      // Older packs of the studio hold one `fare_minor`, which the server refuses.
      const openingFare = finiteNum(def.opening_fare_minor) ?? finiteNum(def.fare_minor) ?? 0;
      const maxFare = finiteNum(def.max_fare_minor) ?? openingFare;
      passengerByNpc.set(def.npc, {
        ...newPassengerTerms(def.npc),
        origin: typeof def.origin === "string" ? def.origin : "ceres",
        destination:
          typeof def.destination === "string" ? def.destination : "stickney",
        opening_fare_minor: openingFare,
        max_fare_minor: maxFare,
        funding_minor: finiteNum(def.funding_minor) ?? maxFare,
        deadline_days: finiteNum(def.deadline_days) ?? 1,
        entryKey,
      });
    }
  }

  const out: NpcEditorModel[] = [];
  for (const [entryId, rawEntry] of Object.entries(entries)) {
    const entry = asRecord(rawEntry);
    if (entry.kind !== "npc") continue;
    const def = asRecord(entry.def);
    const profile = asRecord(def.profile);
    const slug = entryId.startsWith("npc.") ? entryId.slice(4) : entryId;
    const crewTerms = crewByNpc.get(entryId) ?? null;
    const passengerTerms = passengerByNpc.get(entryId) ?? null;
    const role: "station" | "crew" | "passenger" = crewTerms
      ? "crew"
      : passengerTerms
        ? "passenger"
        : "station";
    const defaultRoomPack = packId.startsWith("tacsim.cast.")
      ? `neighborhood.${packId.slice("tacsim.cast.".length)}`
      : packId.startsWith("neighborhood.")
        ? packId
        : "neighborhood.ceres_freeport";

    const tierRaw = def.tier;
    const tier: "major" | "minor" | "extra" =
      tierRaw === "major" || tierRaw === "extra" ? tierRaw : "minor";

    out.push({
      slug,
      entryId,
      name: typeof def.name === "string" ? def.name : slug,
      tier,
      roomPack: typeof def.room_pack === "string" ? def.room_pack : defaultRoomPack,
      room: typeof def.room === "string" ? def.room : "room.c04_concourse",
      enabled: profile.enabled !== false,
      cooldownS: finiteNum(profile.cooldown_s),
      dailyTokens: finiteNum(profile.daily_tokens),
      persona: typeof profile.persona === "string" ? profile.persona : "",
      background: typeof profile.background === "string" ? profile.background : "",
      speechStyle:
        typeof profile.speech_style === "string" ? profile.speech_style : "",
      goals: asStringArray(profile.goals),
      knows: asStringArray(profile.knows),
      doesNotKnow: asStringArray(profile.does_not_know),
      fallback: asStringArray(profile.fallback),
      watch: asStringArray(profile.watch),
      interfaces: asStringArray(profile.interfaces),
      commandRefs: asStringArray(profile.command_refs),
      tags: asStringArray(def.tags),
      lore: parseLoreArray(def.lore),
      role,
      crewTerms,
      passengerTerms,
    });
  }
  return out;
}

/** Extract all shared `lore.*` pool entries from a pack JSON document. */
export function extractLorePools(doc: JsonValue | null): LorePoolEditorModel[] {
  const root = asRecord(doc);
  const entries = asRecord(root.entries);
  const out: LorePoolEditorModel[] = [];
  for (const [entryId, rawEntry] of Object.entries(entries)) {
    const entry = asRecord(rawEntry);
    if (entry.kind !== "lore") continue;
    const def = asRecord(entry.def);
    out.push({
      entryId,
      tag:
        typeof def.tag === "string"
          ? def.tag
          : entryId.startsWith("lore.")
            ? entryId.slice(5)
            : entryId,
      entries: parseLoreArray(def.entries),
    });
  }
  return out;
}

/**
 * Relocate an NPC model to a target corridor port (`portId`) using the live catalog:
 * updates `roomPack`, picks the first room in that station neighborhood (or keeps
 * the current room if already in that neighborhood), and updates `crewTerms.port`
 * or `passengerTerms.origin` (D-34-9). Those terms name the port by its venue word (`ceres`), which
 * is what the server matches, and never by its entry id (`ceres_port`).
 */
export function relocateNpcToPort(
  model: NpcEditorModel,
  portId: string,
  catalog: CatalogData,
): NpcEditorModel {
  const port = catalog.ports.find((p) => p.id === portId);
  const area = port?.area ?? "neighborhood.ceres_freeport";
  const venue = port?.venue ?? "ceres";
  const station = catalog.stations.find((s) => s.pack_id === area);
  const firstRoom =
    station?.rooms[0]?.id ??
    Object.values(port?.rooms ?? {})[0] ??
    model.room;
  const nextRoom = model.roomPack === area ? model.room : firstRoom;

  const next: NpcEditorModel = {
    ...model,
    roomPack: area,
    room: nextRoom,
  };
  if (next.crewTerms) {
    next.crewTerms = {
      ...next.crewTerms,
      port: venue,
    };
  }
  if (next.passengerTerms) {
    const nextDest =
      next.passengerTerms.destination === venue
        ? venue === "ceres"
          ? "stickney"
          : "ceres"
        : next.passengerTerms.destination;
    next.passengerTerms = {
      ...next.passengerTerms,
      origin: venue,
      destination: nextDest,
    };
  }
  return next;
}

function renderLoreFact(l: LoreFactItem): Record<string, unknown> {
  const item: Record<string, unknown> = { fact: l.fact, subject: l.subject, tier: l.tier };
  if (l.source.trim()) item.source = l.source;
  return item;
}

function renderLorePoolEntry(pool: LorePoolEditorModel): Record<string, unknown> {
  return { def: { entries: pool.entries.map(renderLoreFact), tag: pool.tag }, kind: "lore" };
}

/** The `npc` entry that a model stands for. */
function renderNpcEntry(model: NpcEditorModel): Record<string, unknown> {
  const profile: Record<string, unknown> = {};
  if (model.background.trim()) profile.background = model.background;
  if (model.commandRefs.length > 0) profile.command_refs = model.commandRefs;
  if (model.cooldownS !== null) profile.cooldown_s = model.cooldownS;
  if (model.dailyTokens !== null) profile.daily_tokens = model.dailyTokens;
  if (model.doesNotKnow.length > 0) profile.does_not_know = model.doesNotKnow;
  if (!model.enabled) profile.enabled = false;
  if (model.fallback.length > 0) profile.fallback = model.fallback;
  if (model.goals.length > 0) profile.goals = model.goals;
  if (model.interfaces.length > 0) profile.interfaces = model.interfaces;
  if (model.knows.length > 0) profile.knows = model.knows;
  if (model.persona.trim()) profile.persona = model.persona;
  if (model.speechStyle.trim()) profile.speech_style = model.speechStyle;
  if (model.watch.length > 0) profile.watch = model.watch;

  const npcDef: Record<string, unknown> = {
    name: model.name,
    profile,
    room: model.room,
    room_pack: model.roomPack,
    tier: model.tier,
  };
  if (model.lore.length > 0) npcDef.lore = model.lore.map(renderLoreFact);
  if (model.tags.length > 0) {
    npcDef.tags = model.tags;
  }

  return { def: npcDef, kind: "npc" };
}

/**
 * The `crew_offer` or `passenger` entry that a model stands for. Rust refuses every other field
 * (`detachment/crew/content.rs`, `port/passenger/content.rs`).
 */
function renderTermsEntry(model: NpcEditorModel): Record<string, unknown> | undefined {
  if (model.role === "crew" && model.crewTerms) {
    return {
      def: {
        npc: model.entryId,
        terms: {
          duties: model.crewTerms.duties,
          mission_scope: model.crewTerms.mission_scope ?? "subordinate_operator",
          port: model.crewTerms.port || "ceres",
          schema: 1,
        },
      },
      kind: "crew_offer",
    };
  }
  if (model.role === "passenger" && model.passengerTerms) {
    const terms = model.passengerTerms;
    const openingFare = Math.max(1, Math.round(terms.opening_fare_minor));
    const maxFare = Math.max(openingFare, Math.round(terms.max_fare_minor));
    return {
      def: {
        destination: terms.destination || "stickney",
        funding_minor: Math.max(maxFare, Math.round(terms.funding_minor)),
        max_fare_minor: maxFare,
        npc: model.entryId,
        opening_fare_minor: openingFare,
        origin: terms.origin || "ceres",
      },
      kind: "passenger",
    };
  }
  return undefined;
}

/** Write an updated `NpcEditorModel` back into the pack JSON document and reconcile `manifest.requires`. */
export function applyNpcModelToDoc(
  doc: JsonValue,
  model: NpcEditorModel,
  packs: readonly PackSummary[] = [],
): JsonValue {
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(clone.entries);
  clone.entries = entries;
  const before = extractNpcModels(doc).find((n) => n.entryId === model.entryId);

  entries[model.entryId] = mergeEdit(
    entries[model.entryId],
    before && renderNpcEntry(before),
    renderNpcEntry(model),
  );

  const crewKey = model.crewTerms?.entryKey ?? `crew.${model.slug}`;
  const passengerKey =
    model.passengerTerms?.entryKey ?? `passenger.${model.slug}`;
  const terms = renderTermsEntry(model);
  const termsKey = terms && (model.role === "crew" ? crewKey : passengerKey);
  for (const key of [
    crewKey,
    `crew.${model.slug}`,
    `crew_for_hire.${model.slug}`,
    passengerKey,
    `passenger.${model.slug}`,
  ]) {
    if (key !== termsKey) delete entries[key];
  }
  if (termsKey) {
    const stored = entries[termsKey];
    const refused =
      model.role === "passenger" && asRecord(asRecord(stored).def).opening_fare_minor === undefined;
    entries[termsKey] = refused
      ? terms
      : mergeEdit(stored, before && renderTermsEntry(before), terms);
  }

  reconcileRequires(clone, doc, packs);
  return clone as JsonValue;
}

/** Write an updated `LorePoolEditorModel` back into the pack JSON document. */
export function applyLorePoolToDoc(
  doc: JsonValue,
  pool: LorePoolEditorModel,
): JsonValue {
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(clone.entries);
  clone.entries = entries;
  const before = extractLorePools(doc).find((p) => p.entryId === pool.entryId);
  entries[pool.entryId] = mergeEdit(
    entries[pool.entryId],
    before && renderLorePoolEntry(before),
    renderLorePoolEntry(pool),
  );
  return clone as JsonValue;
}

const ASSIST_TEXTS = { persona: "persona", background: "background", speech_style: "speechStyle" } as const;
const ASSIST_LISTS = {
  goals: "goals",
  knows: "knows",
  does_not_know: "doesNotKnow",
  fallback: "fallback",
  watch: "watch",
} as const;

/**
 * Merge an LLM Assist `patch` response into an `NpcEditorModel` (`scope: "full"` or a single field).
 * The server puts one field at the top of the patch, and the prose of a full draft under `profile`.
 * Returns `model` itself when the patch holds nothing that it takes. A crew hand without `crewTerms`
 * is a new one and takes the duties of the draft, and any other keeps the duties that they have.
 */
export function applyAssistPatchToNpc(
  model: NpcEditorModel,
  scope: string,
  patch: JsonValue,
  ports: CatalogData["ports"],
): NpcEditorModel {
  const p = asRecord(patch);
  const profile = asRecord(p.profile);
  const prose = { ...p, ...profile };
  const single = scope in ASSIST_TEXTS || scope in ASSIST_LISTS;
  const edit: Partial<NpcEditorModel> = {};

  for (const [wire, field] of Object.entries(ASSIST_TEXTS)) {
    const text = prose[wire];
    if ((!single || scope === wire) && typeof text === "string") edit[field] = text;
  }
  for (const [wire, field] of Object.entries(ASSIST_LISTS)) {
    const list = prose[wire];
    if ((!single || scope === wire) && Array.isArray(list)) edit[field] = asStringArray(list);
  }

  if (!single) {
    if (typeof p.name === "string") edit.name = p.name;
    if (typeof p.room_pack === "string" && typeof p.room === "string") {
      edit.roomPack = p.room_pack;
      edit.room = p.room;
    }
    if (p.tier === "major" || p.tier === "minor" || p.tier === "extra") edit.tier = p.tier;
    if (Array.isArray(p.tags)) edit.tags = asStringArray(p.tags);

    // Each draft has the terms and commands of a person for hire, also one for a person who is not.
    const terms = asRecord(p.terms);
    // The server names a port by its entry id, and the terms hold its venue.
    const venue = (port: unknown): string | undefined =>
      ports.find((known) => known.id === port || known.venue === port)?.venue;
    const home = venueOfStation(ports, edit.roomPack ?? model.roomPack);
    if (model.role === "crew") {
      if (Array.isArray(profile.interfaces)) edit.interfaces = asStringArray(profile.interfaces);
      if (Array.isArray(profile.command_refs)) edit.commandRefs = asStringArray(profile.command_refs);
      const port = venue(terms.port);
      if (model.crewTerms) {
        if (port) edit.crewTerms = { ...model.crewTerms, port };
      } else if (Object.keys(edit).length > 0) {
        const fresh = newCrewTerms(model.entryId, home);
        const duties = asStringArray(terms.duties).filter((d) => CREW_DUTIES.includes(d));
        edit.crewTerms = {
          ...fresh,
          port: port ?? fresh.port,
          duties: duties.length > 0 ? duties : fresh.duties,
        };
      }
    } else if (model.role === "passenger" && typeof terms.opening_fare_minor === "number") {
      const passenger = model.passengerTerms ?? newPassengerTerms(model.entryId, home);
      edit.passengerTerms = {
        ...passenger,
        origin: venue(terms.origin) ?? passenger.origin,
        destination: venue(terms.destination) ?? passenger.destination,
        opening_fare_minor: terms.opening_fare_minor,
        max_fare_minor: finiteNum(terms.max_fare_minor) ?? passenger.max_fare_minor,
        funding_minor: finiteNum(terms.funding_minor) ?? passenger.funding_minor,
      };
    }
  }
  return Object.keys(edit).length > 0 ? { ...model, ...edit } : model;
}

/** Allocate a collision-free `entries` key (`<prefix>.<base>_N`) even after earlier deletions. */
export function nextUniqueEntryId(
  doc: JsonValue | null,
  prefix: "npc" | "lore" | "quest",
  baseSlug: string,
): { slug: string; entryId: string } {
  const entries = asRecord(asRecord(doc).entries);
  const cleanBase =
    baseSlug
      .trim()
      .toLowerCase()
      .replace(/[^a-z0-9_]+/g, "_")
      .replace(/^_+|_+$/g, "") || "entry";
  let idx = 1;
  while (true) {
    const slug = `${cleanBase}_${idx}`;
    const entryId = `${prefix}.${slug}`;
    if (!(entryId in entries)) {
      return { slug, entryId };
    }
    idx++;
  }
}

/** Clone an existing NPC (and its crew/passenger companion terms) under a collision-free entry ID. */
export function duplicateNpcInDoc(
  doc: JsonValue,
  npc: NpcEditorModel,
): { doc: JsonValue; entryId: string } {
  const entries = asRecord(asRecord(doc).entries);
  const baseSlug = `${npc.slug}_copy`;
  let slug = baseSlug;
  let n = 2;
  while (`npc.${slug}` in entries) {
    slug = `${baseSlug}_${n++}`;
  }
  const entryId = `npc.${slug}`;
  const clone: NpcEditorModel = {
    ...npc,
    slug,
    entryId,
    name: `${npc.name} (Copy)`,
    goals: [...npc.goals],
    knows: [...npc.knows],
    doesNotKnow: [...npc.doesNotKnow],
    fallback: [...npc.fallback],
    watch: [...npc.watch],
    interfaces: [...npc.interfaces],
    commandRefs: [...npc.commandRefs],
    tags: [...npc.tags],
    lore: npc.lore.map((l) => ({ ...l })),
    crewTerms: npc.crewTerms
      ? {
          ...npc.crewTerms,
          npc: entryId,
          duties: [...npc.crewTerms.duties],
          entryKey: `crew.${slug}`,
          entryKind: "crew_offer",
        }
      : null,
    passengerTerms: npc.passengerTerms
      ? {
          ...npc.passengerTerms,
          npc: entryId,
          entryKey: `passenger.${slug}`,
        }
      : null,
  };
  const copied = { ...asRecord(doc), entries: { ...entries, [entryId]: entries[npc.entryId] } };
  return { doc: applyNpcModelToDoc(copied as JsonValue, clone), entryId };
}

/**
 * Remove an NPC entry and any companion `crew_for_hire`/`crew_offer`/`passenger` entries
 * bound to it, guarding against deleting code-bound entries (D-34-9).
 */
export function removeNpcFromDoc(
  doc: JsonValue,
  entryId: string,
  codeBoundIds: ReadonlyArray<string> = [],
): { doc: JsonValue; removed: boolean; reason?: string } {
  if (!entryId || codeBoundIds.includes(entryId)) {
    return {
      doc,
      removed: false,
      reason: `Cannot remove code-bound NPC ${entryId}.`,
    };
  }
  const root = asRecord(doc);
  const srcEntries = asRecord(root.entries);
  if (!(entryId in srcEntries)) {
    return { doc, removed: false, reason: `Entry ${entryId} not found.` };
  }
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(clone.entries);
  delete entries[entryId];
  for (const [k, raw] of Object.entries(entries)) {
    const rec = asRecord(raw);
    const kind = rec.kind;
    if (kind === "crew_for_hire" || kind === "crew_offer" || kind === "passenger") {
      const def = asRecord(rec.def);
      if (def.npc === entryId) {
        delete entries[k];
      }
    }
  }
  return { doc: clone as JsonValue, removed: true };
}

/** Remove a shared `lore_pool` entry from the pack document. */
export function removeLorePoolFromDoc(
  doc: JsonValue,
  entryId: string,
): { doc: JsonValue; removed: boolean } {
  const root = asRecord(doc);
  const srcEntries = asRecord(root.entries);
  if (!entryId || !(entryId in srcEntries)) {
    return { doc, removed: false };
  }
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(clone.entries);
  delete entries[entryId];
  return { doc: clone as JsonValue, removed: true };
}
