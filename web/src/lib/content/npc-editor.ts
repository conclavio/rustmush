// Pure data model, validation bounds, port-cascade helpers, and JSON patchers
// for Cut CS.1 — NPC Studio (Station Cast, Crew, Passengers, and Lore Pools)
// (doc 34 §3, D-34-3, D-34-4, D-34-8, D-34-9).
import type { JsonValue } from "../proto";
import type { CatalogData, PackSummary } from "./store";

export type NpcRoleFilter = "all" | "station" | "crew" | "passenger" | "lore";

export const CREW_DUTIES = ["mining", "combat", "recovery"] as const;
export type CrewDuty = (typeof CREW_DUTIES)[number];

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
  duties: CrewDuty[];
  fee_minor: number;
  daily_wage_minor: number;
  entryKey?: string;
  entryKind?: "crew_offer" | "crew_for_hire";
  mission_scope?: string;
}

export interface PassengerTermsModel {
  npc: string;
  origin: string;
  destination: string;
  fare_minor: number;
  opening_fare_minor?: number;
  max_fare_minor?: number;
  funding_minor?: number;
  deadline_days: number;
  opening: string;
  settled: string;
  entryKey?: string;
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

/**
 * Write the pins of every pack in `needed` over the pins `keep` holds on to. A pin that the document
 * has already stands; a new one takes the catalog's version, which is the repository's. The live world
 * may be ahead of it with somebody's trial, which is in no file. The server raises a pin that is too old when it checks the pack, so an unknown pack starts at 1.
 */
export function writeRequiredPins(
  manifest: Record<string, unknown>,
  needed: ReadonlySet<string>,
  packs: readonly PackSummary[] = [],
  keep: (packId: string) => boolean = () => false,
): void {
  const pins = new Map<string, number>();
  if (Array.isArray(manifest.requires)) {
    for (const raw of manifest.requires) {
      const pin = asRecord(raw);
      const version = finiteNum(pin.version);
      if (typeof pin.id === "string" && version !== null && (needed.has(pin.id) || keep(pin.id))) {
        pins.set(pin.id, version);
      }
    }
  }
  for (const id of needed) {
    if (pins.has(id)) continue;
    const pack = packs.find((p) => p.id === id);
    pins.set(id, pack?.version ?? 1);
  }
  manifest.requires = Array.from(pins.entries())
    .sort(([a], [b]) => a.localeCompare(b))
    .map(([id, version]) => ({ id, version }));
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
      const rawDuties = asStringArray(terms.duties).filter((d): d is CrewDuty =>
        (CREW_DUTIES as readonly string[]).includes(d),
      );
      crewByNpc.set(def.npc, {
        schema: 1,
        npc: def.npc,
        port: typeof terms.port === "string" ? terms.port : "ceres",
        duties: rawDuties.length > 0 ? rawDuties : ["recovery"],
        fee_minor: finiteNum(terms.fee_minor) ?? 50_000,
        daily_wage_minor: finiteNum(terms.daily_wage_minor) ?? 2_500,
        entryKey,
        entryKind: kind === "crew_offer" ? "crew_offer" : "crew_for_hire",
        mission_scope:
          typeof terms.mission_scope === "string"
            ? terms.mission_scope
            : undefined,
      });
    } else if (kind === "passenger" && typeof def.npc === "string") {
      const openingFare = finiteNum(def.opening_fare_minor) ?? undefined;
      const maxFare = finiteNum(def.max_fare_minor) ?? undefined;
      const funding = finiteNum(def.funding_minor) ?? undefined;
      passengerByNpc.set(def.npc, {
        npc: def.npc,
        origin: typeof def.origin === "string" ? def.origin : "ceres",
        destination:
          typeof def.destination === "string" ? def.destination : "stickney",
        fare_minor: finiteNum(def.fare_minor) ?? openingFare ?? 40_000,
        opening_fare_minor: openingFare,
        max_fare_minor: maxFare,
        funding_minor: funding,
        deadline_days: finiteNum(def.deadline_days) ?? 14,
        opening: typeof def.opening === "string" ? def.opening : "",
        settled: typeof def.settled === "string" ? def.settled : "",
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

/** Write an updated `NpcEditorModel` back into the pack JSON document and reconcile `manifest.requires`. */
export function applyNpcModelToDoc(
  doc: JsonValue,
  model: NpcEditorModel,
  packs: readonly PackSummary[] = [],
): JsonValue {
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(clone.entries);
  clone.entries = entries;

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
  if (model.lore.length > 0) {
    npcDef.lore = model.lore.map((l) => {
      const item: Record<string, unknown> = {
        fact: l.fact,
        subject: l.subject,
        tier: l.tier,
      };
      if (l.source.trim()) item.source = l.source;
      return item;
    });
  }
  if (model.tags.length > 0) {
    npcDef.tags = model.tags;
  }

  entries[model.entryId] = {
    def: npcDef,
    kind: "npc",
  };

  const crewKey = model.crewTerms?.entryKey ?? `crew.${model.slug}`;
  const passengerKey =
    model.passengerTerms?.entryKey ?? `passenger.${model.slug}`;
  if (model.role === "crew" && model.crewTerms) {
    delete entries[passengerKey];
    delete entries[`passenger.${model.slug}`];
    delete entries[`crew_for_hire.${model.slug}`];
    // Rust loader (`tacsim/src/detachment/crew/content.rs:17-29`) only accepts `kind: "crew_offer"`
    // with `{ npc, terms: { schema: 1, port, mission_scope, duties } }`.
    entries[crewKey] = {
      def: {
        npc: model.entryId,
        terms: {
          duties: model.crewTerms.duties.length > 0 ? model.crewTerms.duties : ["recovery"],
          mission_scope:
            model.crewTerms.mission_scope ?? "subordinate_operator",
          port: model.crewTerms.port || "ceres",
          schema: 1,
        },
      },
      kind: "crew_offer",
    };
  } else if (model.role === "passenger" && model.passengerTerms) {
    delete entries[crewKey];
    delete entries[`crew_for_hire.${model.slug}`];
    delete entries[`crew.${model.slug}`];
    // Rust loader (`tacsim/src/port/passenger/content.rs:32-41`) uses `#[serde(deny_unknown_fields)]`
    // and accepts only `{ npc, origin, destination, opening_fare_minor, max_fare_minor, funding_minor }`.
    const openingFare = Math.max(
      1,
      Math.round(model.passengerTerms.opening_fare_minor ?? model.passengerTerms.fare_minor ?? 30_000),
    );
    const maxFare = Math.max(
      openingFare,
      Math.round(model.passengerTerms.max_fare_minor ?? openingFare),
    );
    const funding = Math.max(
      maxFare,
      Math.round(model.passengerTerms.funding_minor ?? maxFare),
    );
    const pDef: Record<string, unknown> = {
      destination: model.passengerTerms.destination || "stickney",
      funding_minor: funding,
      max_fare_minor: maxFare,
      npc: model.entryId,
      opening_fare_minor: openingFare,
      origin: model.passengerTerms.origin || "ceres",
    };
    entries[passengerKey] = {
      def: pDef,
      kind: "passenger",
    };
  } else {
    delete entries[crewKey];
    delete entries[`crew_for_hire.${model.slug}`];
    delete entries[`crew.${model.slug}`];
    delete entries[passengerKey];
    delete entries[`passenger.${model.slug}`];
  }

  // Reconcile manifest.requires for every npc's room_pack in the pack
  const manifest = asRecord(clone.manifest);
  clone.manifest = manifest;
  const selfPackId = typeof manifest.id === "string" ? manifest.id.trim() : "";
  const needed = new Set<string>();
  for (const raw of Object.values(entries)) {
    const e = asRecord(raw);
    if (e.kind === "npc") {
      const d = asRecord(e.def);
      if (typeof d.room_pack === "string" && d.room_pack.trim() && d.room_pack.trim() !== selfPackId) {
        needed.add(d.room_pack.trim());
      }
    }
  }
  writeRequiredPins(
    manifest,
    needed,
    packs,
    (id) => id !== selfPackId && !id.startsWith("neighborhood."),
  );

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
  entries[pool.entryId] = {
    def: {
      entries: pool.entries.map((l) => {
        const item: Record<string, unknown> = {
          fact: l.fact,
          subject: l.subject,
          tier: l.tier,
        };
        if (l.source.trim()) item.source = l.source;
        return item;
      }),
      tag: pool.tag,
    },
    kind: "lore",
  };
  return clone as JsonValue;
}

/** Merge an LLM Assist `patch` response into an `NpcEditorModel` (`scope: "full"` or single field). */
export function applyAssistPatchToNpc(
  model: NpcEditorModel,
  scope: string,
  patch: JsonValue,
): NpcEditorModel {
  const p = asRecord(patch);
  const next: NpcEditorModel = { ...model };

  if (scope === "persona" && typeof p.persona === "string") {
    next.persona = p.persona;
    return next;
  }
  if (scope === "background" && typeof p.background === "string") {
    next.background = p.background;
    return next;
  }
  if (scope === "speech_style" && typeof p.speech_style === "string") {
    next.speechStyle = p.speech_style;
    return next;
  }
  if (scope === "goals" && Array.isArray(p.goals)) {
    next.goals = asStringArray(p.goals);
    return next;
  }
  if (scope === "knows" && Array.isArray(p.knows)) {
    next.knows = asStringArray(p.knows);
    return next;
  }
  if (scope === "does_not_know" && Array.isArray(p.does_not_know)) {
    next.doesNotKnow = asStringArray(p.does_not_know);
    return next;
  }
  if (scope === "fallback" && Array.isArray(p.fallback)) {
    next.fallback = asStringArray(p.fallback);
    return next;
  }

  // Full NPC draft synthesis (`scope: "full"`)
  const npcObj = asRecord(p.npc);
  const profileObj = asRecord(npcObj.profile);
  if (typeof npcObj.name === "string") next.name = npcObj.name;
  if (typeof npcObj.room_pack === "string") next.roomPack = npcObj.room_pack;
  if (typeof npcObj.room === "string") next.room = npcObj.room;
  if (
    npcObj.tier === "major" ||
    npcObj.tier === "minor" ||
    npcObj.tier === "extra"
  ) {
    next.tier = npcObj.tier;
  }
  if (Array.isArray(npcObj.tags)) next.tags = asStringArray(npcObj.tags);
  if (typeof profileObj.persona === "string") next.persona = profileObj.persona;
  if (typeof profileObj.background === "string")
    next.background = profileObj.background;
  if (typeof profileObj.speech_style === "string")
    next.speechStyle = profileObj.speech_style;
  if (Array.isArray(profileObj.goals))
    next.goals = asStringArray(profileObj.goals);
  if (Array.isArray(profileObj.knows))
    next.knows = asStringArray(profileObj.knows);
  if (Array.isArray(profileObj.does_not_know))
    next.doesNotKnow = asStringArray(profileObj.does_not_know);
  if (Array.isArray(profileObj.fallback))
    next.fallback = asStringArray(profileObj.fallback);
  if (Array.isArray(profileObj.interfaces))
    next.interfaces = asStringArray(profileObj.interfaces);
  if (Array.isArray(profileObj.command_refs))
    next.commandRefs = asStringArray(profileObj.command_refs);

  const termsObj = asRecord(p.terms);
  if (p.role === "crew" && Object.keys(termsObj).length > 0) {
    next.role = "crew";
    const duties = asStringArray(termsObj.duties).filter((d): d is CrewDuty =>
      (CREW_DUTIES as readonly string[]).includes(d),
    );
    next.crewTerms = {
      schema: 1,
      npc: next.entryId,
      port: typeof termsObj.port === "string" ? termsObj.port : "ceres",
      duties: duties.length > 0 ? duties : ["recovery"],
      fee_minor: finiteNum(termsObj.fee_minor) ?? 50_000,
      daily_wage_minor: finiteNum(termsObj.daily_wage_minor) ?? 2_500,
    };
  } else if (p.role === "passenger" && Object.keys(termsObj).length > 0) {
    next.role = "passenger";
    next.passengerTerms = {
      npc: next.entryId,
      origin:
        typeof termsObj.origin === "string" ? termsObj.origin : "ceres",
      destination:
        typeof termsObj.destination === "string"
          ? termsObj.destination
          : "stickney",
      fare_minor: finiteNum(termsObj.fare_minor) ?? 40_000,
      deadline_days: finiteNum(termsObj.deadline_days) ?? 14,
      opening: typeof termsObj.opening === "string" ? termsObj.opening : "",
      settled: typeof termsObj.settled === "string" ? termsObj.settled : "",
    };
  }
  return next;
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
  return { doc: applyNpcModelToDoc(doc, clone), entryId };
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
