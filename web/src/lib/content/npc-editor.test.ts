import { describe, expect, it } from "vitest";
import { emptyCatalog } from "./store";
import {
  applyAssistPatchToNpc,
  applyLorePoolToDoc,
  applyNpcModelToDoc,
  extractLorePools,
  extractNpcModels,
  newCrewTerms,
  newPassengerTerms,
  relocateNpcToPort,
} from "./npc-editor";

const SAMPLE_CREW_DOC = {
  brief: { prose: "Sample crew pack" },
  entries: {
    "crew_for_hire.sora_voss": {
      def: {
        daily_wage_minor: 2500,
        duties: ["recovery"],
        fee_minor: 50000,
        npc: "npc.sora_voss",
        port: "ceres_port",
        schema: 1,
      },
      kind: "crew_for_hire",
    },
    "npc.sora_voss": {
      def: {
        name: "Sora Voss",
        profile: {
          background: "Freeport hull tech",
          command_refs: ["+sortie"],
          fallback: ["Give me a minute on this weld."],
          goals: ["Keep the drive sealed"],
          interfaces: ["hire"],
          knows: ["Dray hull seals"],
          persona: "Steady maintenance specialist",
          speech_style: "Direct and clipped",
        },
        room: "room.c10_slack_line",
        room_pack: "neighborhood.ceres_freeport",
        tags: ["corridor_trade", "port_ceres"],
        tier: "minor",
      },
      kind: "npc",
    },
    "lore.port_ceres": {
      def: {
        entries: [
          {
            fact: "Ceres Freeport is the Hub of the Belt.",
            subject: "Ceres",
            tier: "public",
          },
        ],
        tag: "port_ceres",
      },
      kind: "lore",
    },
  },
  manifest: {
    digest: "0000000000000000000000000000000000000000000000000000000000000000",
    id: "tacsim.crew.ceres",
    kind: "campaign_seed",
    requires: [{ id: "neighborhood.ceres_freeport", version: 4 }],
    version: 1,
  },
};

/** A pack with one passenger whose `passenger` entry holds `terms`. */
function passengerDoc(terms: Record<string, number>) {
  return {
    manifest: { id: "tacsim.passengers.test", version: 1, requires: [] },
    entries: {
      "npc.rider": {
        kind: "npc",
        def: { name: "Rider", room: "room.c10_slack_line", room_pack: "neighborhood.ceres_freeport", tier: "minor", profile: {} },
      },
      "passenger.rider": {
        kind: "passenger",
        def: { npc: "npc.rider", origin: "ceres", destination: "stickney", ...terms },
      },
    },
  };
}

/** What the server's assist sends for a whole NPC (`content_studio.rs`). */
/** The ports as the server's catalog lists them. */
const PORTS = ["ceres", "stickney"].map((venue) => ({
  id: `${venue}_port`, venue, location: venue, area: "", rooms: {}, orgs: [], vendors: [],
}));

const FULL_DRAFT = {
  slug: "ito",
  name: "Ito",
  room_pack: "neighborhood.stickney_yards",
  room: "room.p10_shift_board",
  tier: "supporting",
  profile: {
    persona: "Counts bolts twice.",
    background: "Yard hand.",
    speech_style: "Short.",
    goals: ["Keep the rig running"],
    knows: ["Cradle 4"],
    does_not_know: ["The ledger"],
    fallback: ["Later."],
    watch: ["hull"],
    interfaces: ["hire"],
    command_refs: ["+sortie"],
  },
  terms: { schema: 1, port: "stickney_port", mission_scope: "subordinate_operator", duties: ["mining"] },
};

describe("npc-editor (Cut CS.1)", () => {
  it("writes an edited fare to the three fields that the server reads", () => {
    const doc = passengerDoc({ opening_fare_minor: 30_000, max_fare_minor: 50_000, funding_minor: 50_000 });
    const [npc] = extractNpcModels(doc);
    const save = (edit: object): unknown =>
      (applyNpcModelToDoc(doc, {
        ...npc!,
        passengerTerms: { ...npc!.passengerTerms!, ...edit },
      }) as typeof doc).entries["passenger.rider"].def;
    const route = { npc: "npc.rider", origin: "ceres", destination: "stickney" };

    expect(save({ opening_fare_minor: 40_000 })).toEqual({
      ...route, opening_fare_minor: 40_000, max_fare_minor: 50_000, funding_minor: 50_000,
    });
    expect(save({ max_fare_minor: 60_000 })).toEqual({
      ...route, opening_fare_minor: 30_000, max_fare_minor: 60_000, funding_minor: 60_000,
    });
    expect(save({ opening_fare_minor: 70_000 })).toEqual({
      ...route, opening_fare_minor: 70_000, max_fare_minor: 70_000, funding_minor: 70_000,
    });
  });

  it("writes fares that the server refuses again in its shape and order", () => {
    const heal = (terms: Record<string, number>): unknown => {
      const doc = passengerDoc(terms);
      const [npc] = extractNpcModels(doc);
      return (applyNpcModelToDoc(doc, npc!) as typeof doc).entries["passenger.rider"].def;
    };
    const route = { npc: "npc.rider", origin: "ceres", destination: "stickney" };
    const flat = { ...route, opening_fare_minor: 35_000, max_fare_minor: 35_000, funding_minor: 35_000 };
    expect(heal({ fare_minor: 35_000, deadline_days: 14 })).toEqual(flat);
    // Nothing writes the deadline, but the cast audit still reads it.
    expect(extractNpcModels(passengerDoc({ fare_minor: 1, deadline_days: 0 }))[0]!.passengerTerms!.deadline_days).toBe(0);
    expect(heal({ opening_fare_minor: 35_000, max_fare_minor: 20_000, funding_minor: 1 })).toEqual(flat);
  });

  it("writes only the terms that the server knows for a new crew hire and a new passenger", () => {
    const doc = passengerDoc({ opening_fare_minor: 1, max_fare_minor: 1, funding_minor: 1 });
    const [npc] = extractNpcModels(doc);
    const crew = applyNpcModelToDoc(doc, { ...npc!, role: "crew", crewTerms: newCrewTerms("npc.rider") }) as {
      entries: Record<string, { def: Record<string, unknown> }>;
    };
    expect(crew.entries["passenger.rider"]).toBeUndefined();
    expect(crew.entries["crew.rider"]).toEqual({
      kind: "crew_offer",
      def: {
        npc: "npc.rider",
        terms: { schema: 1, port: "ceres", mission_scope: "subordinate_operator", duties: ["recovery"] },
      },
    });
    const back = applyNpcModelToDoc(doc, { ...npc!, passengerTerms: newPassengerTerms("npc.rider") }) as typeof crew;
    expect(Object.keys(back.entries["passenger.rider"]!.def).sort()).toEqual([
      "destination", "funding_minor", "max_fare_minor", "npc", "opening_fare_minor", "origin",
    ]);
  });

  it("keeps the technician duty, and one that it does not know, when another field is edited", () => {
    const doc = {
      manifest: { id: "tacsim.crew.test", version: 1, requires: [] },
      entries: {
        "npc.tech": {
          kind: "npc",
          def: { name: "Tech", room: "room.c10_slack_line", room_pack: "neighborhood.ceres_freeport", tier: "minor", profile: {} },
        },
        "crew.tech": {
          kind: "crew_offer",
          def: {
            npc: "npc.tech",
            terms: { schema: 1, port: "ceres", mission_scope: "subordinate_operator", duties: ["technician", "later_duty"] },
          },
        },
      },
    };
    const [npc] = extractNpcModels(doc);
    expect(npc!.crewTerms!.duties).toEqual(["technician", "later_duty"]);
    const saved = applyNpcModelToDoc(doc, { ...npc!, name: "Edited" }) as typeof doc;
    expect(saved.entries["crew.tech"]).toEqual(doc.entries["crew.tech"]);
    const added = applyNpcModelToDoc(doc, {
      ...npc!,
      crewTerms: { ...npc!.crewTerms!, duties: [...npc!.crewTerms!.duties, "mining"] },
    }) as typeof doc;
    expect(added.entries["crew.tech"].def.terms.duties).toEqual(["technician", "later_duty", "mining"]);
  });

  it("reads a whole draft from where the server puts it, and says when it held nothing", () => {
    const [crew] = extractNpcModels(SAMPLE_CREW_DOC);
    const drafted = applyAssistPatchToNpc(crew!, "full", FULL_DRAFT, PORTS);
    expect(drafted).toMatchObject({
      name: "Ito",
      roomPack: "neighborhood.stickney_yards",
      room: "room.p10_shift_board",
      tier: "minor",
      persona: "Counts bolts twice.",
      background: "Yard hand.",
      speechStyle: "Short.",
      goals: ["Keep the rig running"],
      knows: ["Cradle 4"],
      doesNotKnow: ["The ledger"],
      fallback: ["Later."],
      watch: ["hull"],
      crewTerms: { port: "stickney", duties: ["recovery"] },
    });

    // A technician stays one, a new hand takes the duties of the draft, and an unknown port changes nothing.
    const terms = { ...newCrewTerms(crew!.entryId), duties: ["technician", "later_duty"] };
    const technician = applyAssistPatchToNpc({ ...crew!, crewTerms: terms }, "full", FULL_DRAFT, PORTS);
    expect(technician.crewTerms).toEqual({ ...terms, port: "stickney" });
    expect(applyAssistPatchToNpc({ ...crew!, crewTerms: null }, "full", FULL_DRAFT, PORTS).crewTerms).toMatchObject({
      port: "stickney",
      duties: ["mining"],
    });
    expect(applyAssistPatchToNpc({ ...crew!, crewTerms: terms }, "full", FULL_DRAFT, []).crewTerms).toEqual(terms);

    const station = { ...crew!, role: "station" as const, crewTerms: null, interfaces: ["quest"], commandRefs: ["+quest"] };
    expect(applyAssistPatchToNpc(station, "full", FULL_DRAFT, PORTS)).toMatchObject({
      persona: "Counts bolts twice.",
      crewTerms: null,
      interfaces: ["quest"],
      commandRefs: ["+quest"],
    });

    expect(applyAssistPatchToNpc(crew!, "goals", { goals: ["One"] }, PORTS).goals).toEqual(["One"]);
    expect(applyAssistPatchToNpc(crew!, "full", { note: "sorry" }, PORTS)).toBe(crew);
    expect(applyAssistPatchToNpc(crew!, "persona", { goals: ["One"] }, PORTS)).toBe(crew);
  });

  it("extracts paired crew NPCs and lore pools from a pack document", () => {
    const npcs = extractNpcModels(SAMPLE_CREW_DOC);
    expect(npcs).toHaveLength(1);
    expect(npcs[0]?.name).toBe("Sora Voss");
    expect(npcs[0]?.role).toBe("crew");
    expect(npcs[0]?.crewTerms?.schema).toBe(1);
    expect(npcs[0]?.crewTerms?.duties).toEqual(["recovery"]);

    const pools = extractLorePools(SAMPLE_CREW_DOC);
    expect(pools).toHaveLength(1);
    expect(pools[0]?.tag).toBe("port_ceres");
  });

  it("relocates an NPC from Ceres to Stickney and updates manifest.requires on apply", () => {
    const catalog = emptyCatalog();
    catalog.ports = [
      {
        id: "ceres_port",
        venue: "ceres",
        location: "ceres_freeport",
        area: "neighborhood.ceres_freeport",
        rooms: { hiring: "room.c10_slack_line" },
        orgs: [],
        vendors: [],
      },
      {
        id: "stickney_port",
        venue: "stickney",
        location: "stickney_yards",
        area: "neighborhood.stickney_yards",
        rooms: { hiring: "room.p10_shift_board" },
        orgs: [],
        vendors: [],
      },
    ];
    catalog.stations = [
      {
        pack_id: "neighborhood.stickney_yards",
        version: 4,
        latched_version: 4,
        rooms: [
          {
            id: "room.p10_shift_board",
            name: "Shift Board",
            zone: "public",
            tags: [],
            details: [],
          },
        ],
      },
    ];

    const [npc] = extractNpcModels(SAMPLE_CREW_DOC);
    expect(npc).toBeDefined();
    const relocated = relocateNpcToPort(npc!, "stickney_port", catalog);
    expect(relocated.roomPack).toBe("neighborhood.stickney_yards");
    expect(relocated.room).toBe("room.p10_shift_board");
    // The server matches a port by its venue, never by its entry id (B-015).
    expect(relocated.crewTerms?.port).toBe("stickney");
    const passenger = relocateNpcToPort(
      {
        ...npc!,
        crewTerms: null,
        passengerTerms: newPassengerTerms(npc!.entryId),
      },
      "stickney_port",
      catalog,
    );
    expect(passenger.passengerTerms?.origin).toBe("stickney");
    expect(passenger.passengerTerms?.destination).toBe("ceres");

    catalog.packs = [
      {
        id: "neighborhood.stickney_yards",
        repo_path: "atlas/neighborhood.stickney_yards.json",
        family: "corridor",
        kind: "neighborhood",
        version: 4,
        entry_count: 1,
        latched_version: 5,
        retired: false,
      },
    ];
    const updatedDoc = applyNpcModelToDoc(SAMPLE_CREW_DOC, relocated, catalog.packs) as Record<
      string,
      unknown
    >;
    const manifest = updatedDoc.manifest as { requires: Array<{ id: string; version: number }> };
    expect(manifest.requires).toEqual([
      { id: "neighborhood.stickney_yards", version: 4 },
    ]);
  });

  it("applies LLM assist patches for both full drafts and single-field regenerations", () => {
    const [npc] = extractNpcModels(SAMPLE_CREW_DOC);
    const regen = applyAssistPatchToNpc(npc!, "persona", {
      persona: "Updated veteran hull inspector persona.",
    }, PORTS);
    expect(regen.persona).toBe("Updated veteran hull inspector persona.");
    expect(regen.background).toBe("Freeport hull tech");

    const pools = extractLorePools(SAMPLE_CREW_DOC);
    const nextDoc = applyLorePoolToDoc(SAMPLE_CREW_DOC, {
      ...pools[0]!,
      entries: [
        ...pools[0]!.entries,
        {
          tier: "guarded",
          subject: "Dock 4",
          fact: "Cradle 4 runs an extra shift on Thursdays.",
          source: "Harbourmaster log",
        },
      ],
    });
    expect(extractLorePools(nextDoc)[0]?.entries).toHaveLength(2);
  });

  it("never adds self pack ID to manifest.requires and guards non-finite numeric fields", () => {
    const selfDoc = {
      manifest: { id: "neighborhood.ceres_freeport", version: 4, kind: "neighborhood", requires: [] },
      entries: {
        "npc.local": {
          kind: "npc",
          def: {
            name: "Local",
            room: "room.c01",
            room_pack: "neighborhood.ceres_freeport",
            profile: { cooldown_s: Number.NaN, daily_tokens: Number.POSITIVE_INFINITY },
          },
        },
      },
    };
    const [npc] = extractNpcModels(selfDoc);
    expect(npc?.cooldownS).toBeNull();
    expect(npc?.dailyTokens).toBeNull();
    const applied = applyNpcModelToDoc(selfDoc, npc!) as { manifest: { requires: Array<{ id: string }> } };
    expect(applied.manifest.requires.some((r) => r.id === "neighborhood.ceres_freeport")).toBe(false);
  });
});
