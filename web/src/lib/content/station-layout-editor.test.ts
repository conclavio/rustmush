import fs from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  addStationDeck,
  addStationExit,
  addStationFeature,
  addStationRoom,
  addStationStorefrontItem,
  buildStationOverlays,
  extractStationBlueprint,
  removeStationRoom,
  snapToGrid,
  updateStationRoomMeta,
  updateStationRoomRect,
  upsertStationNpcInCastDoc,
  upsertStationStorefrontInLaneDoc,
  validateStationBlueprint,
} from "./station-layout-editor";

function sampleStationDoc(): JsonValue {
  return {
    manifest: {
      id: "neighborhood.ceres_freeport",
      kind: "neighborhood",
      version: 4,
      requires: [{ id: "region.ceres_freeport", version: 1 }],
      digest: "0".repeat(64),
    },
    entries: {
      neighborhood: {
        kind: "neighborhood",
        def: {
          name: "Ceres Freeport",
          region: "region.ceres_freeport",
          locality: "locality.ceres_freeport",
          setting: "station",
          footprint: [[100, 90], [220, 90], [220, 200], [100, 200]],
          room_budget: { target: 12, maximum: 16 },
        },
      },
      "site.freeport_hub": {
        kind: "site",
        def: {
          name: "Freeport Hub",
          site_kind: "site.transit",
          footprint: [[110, 100], [210, 100], [210, 190], [110, 190]],
        },
      },
      "structure.freeport_hub": {
        kind: "structure",
        def: {
          site: "site.freeport_hub",
          footprint: [[110, 100], [210, 100], [210, 190], [110, 190]],
          floors: [
            { index: 0, name: "Freight Deck", height_m: 6, z_offset_m: 0 },
            { index: 1, name: "Public Deck", height_m: 4.5, z_offset_m: 6 },
          ],
        },
      },
      "room.c01_berth": {
        kind: "room",
        def: {
          name: "Visiting Berth Gallery",
          short_desc: "Gallery over berths.",
          desc: "Long gallery.",
          kind: "indoor",
          markers: ["port.dock"],
          site: "site.freeport_hub",
          surface: { floor: ["structure.freeport_hub", 1] },
          footprint: { rect: [[110, 110], [210, 125]] },
          details: { cradles: "Hoses and clamps." },
        },
      },
      "room.c03_arrivals": {
        kind: "room",
        def: {
          name: "Port Watch Arrivals",
          short_desc: "Arrivals hall.",
          desc: "Customs desk.",
          kind: "indoor",
          site: "site.freeport_hub",
          surface: { floor: ["structure.freeport_hub", 1] },
          footprint: { rect: [[110, 125], [140, 150]] },
          details: {},
        },
      },
      "room.c14_dockmaster": {
        kind: "room",
        def: {
          name: "Dockmaster Office",
          short_desc: "Freight deck office.",
          desc: "Pump noise below.",
          kind: "indoor",
          site: "site.freeport_hub",
          surface: { floor: ["structure.freeport_hub", 0] },
          footprint: { rect: [[110, 125], [140, 150]] },
          details: {},
        },
      },
      "exit.c01_c03": {
        kind: "exit",
        def: {
          from: "room.c01_berth",
          to: "room.c03_arrivals",
          names: ["Arrivals <N>;n", "Berth <S>;s"],
          portal: { mode: "door" },
        },
      },
      "exit.c03_c14": {
        kind: "exit",
        def: {
          from: "room.c03_arrivals",
          to: "room.c14_dockmaster",
          names: ["Dockmaster <D>;d", "Arrivals <U>;u"],
          portal: { mode: "stair", dz_m: -6, at: [[125, 137.5, 6], [125, 137.5, 0]] },
        },
      },
      "item.occator_manifold": {
        kind: "item",
        def: {
          name: "Occator manifold",
          desc: "Volatiles stock.",
          room: "room.c14_dockmaster",
        },
      },
    },
  };
}

function sampleCastDoc(): JsonValue {
  return {
    manifest: { id: "tacsim.cast.ceres_freeport", kind: "campaign_seed", version: 1, requires: [], digest: "0".repeat(64) },
    entries: {
      "npc.qureshi": {
        kind: "npc",
        def: {
          name: "Rosalind Qureshi",
          room_pack: "neighborhood.ceres_freeport",
          room: "room.c03_arrivals",
          tier: "major",
          profile: { persona: "Careful registrar.", interfaces: ["coop"], command_refs: ["+coop"] },
        },
      },
    },
  };
}

function sampleLaneDoc(): JsonValue {
  return {
    manifest: { id: "tacsim.lane.ceres_phobos", kind: "campaign_seed", version: 55, requires: [], digest: "0".repeat(64) },
    entries: {
      ceres_port: {
        kind: "port",
        def: {
          area: "neighborhood.ceres_freeport",
          gallery: "neighborhood.ceres_freeport.room.c01_berth",
          rooms: { arrivals: "neighborhood.ceres_freeport.room.c03_arrivals" },
          orgs: [{ id: "occator", name: "Occator W&P", faction: "freeport", capital_major: 50000 }],
          vendors: [
            {
              org: "occator",
              storefront: "neighborhood.ceres_freeport.item.occator_manifold",
              agent: "ceres_port.clerk",
              signatory: "neighborhood.ceres_freeport.npc.qureshi",
              stock: [{ good: "volatiles", qty: 9600, grade: 50, issue: 1 }],
              asks: [{ good: "volatiles", price_major: 100, boards: ["exchange"] }],
              bids: [{ good: "ice_ore", price_major: 35, intake: 240, boards: ["exchange"] }],
            },
          ],
        },
      },
    },
  };
}

describe("Station Layout & Storefront Editor model", () => {
  it("extracts multi-deck blueprint and validates clean connectivity with zero issues", () => {
    const bp = extractStationBlueprint(sampleStationDoc())!;
    expect(bp).not.toBeNull();
    expect(bp.decks).toHaveLength(2);
    expect(bp.rooms).toHaveLength(3);
    expect(bp.exits).toHaveLength(2);
    expect(bp.items).toHaveLength(1);

    const overlays = buildStationOverlays(bp, null, sampleCastDoc(), sampleLaneDoc());
    expect(overlays.portId).toBe("ceres_port");
    expect(overlays.npcs).toHaveLength(1);
    expect(overlays.npcs[0]?.signatoryOf).toEqual(["occator"]);
    expect(overlays.vendors).toHaveLength(1);
    expect(overlays.vendors[0]?.resolvedRoomId).toBe("room.c14_dockmaster");
    expect(overlays.roomRoles["room.c03_arrivals"]).toContain("arrivals");

    const issues = validateStationBlueprint(bp, overlays);
    expect(issues).toEqual([]);
  });

  it("supports adding decks, rooms, exits (auto dz_m), features, items, and flags overlaps/unreachability", () => {
    let doc = addStationDeck(sampleStationDoc(), { name: "Office Deck", heightM: 3.5 });
    const added = addStationRoom(doc, {
      name: "Council Office",
      floorIndex: 2,
      rect: [110, 125, 160, 150],
      access: "restricted",
    });
    doc = added.doc;
    expect(added.roomId).toBe("room.council_office");

    // Unconnected room triggers unreachable_room warning
    let bp = extractStationBlueprint(doc)!;
    expect(bp.decks).toHaveLength(3);
    expect(validateStationBlueprint(bp).some((i) => i.code === "unreachable_room")).toBe(true);

    // Connect stair from Public Deck (z=6) to Office Deck (z=10.5 -> dz_m = 4.5)
    const exitAdded = addStationExit(doc, {
      from: "room.c03_arrivals",
      to: added.roomId,
      lock: "staff",
    });
    doc = exitAdded.doc;
    bp = extractStationBlueprint(doc)!;
    const stair = bp.exits.find((e) => e.id === exitAdded.exitId);
    expect(stair?.dzM).toBe(4.5);
    expect(stair?.portalMode).toBe("stair");
    expect(stair?.hasPortalAt).toBe(true);
    expect(validateStationBlueprint(bp)).toEqual([]);

    // Moving room.c03_arrivals to overlap room.c01_berth on Deck 1 flags room_overlap
    doc = updateStationRoomRect(doc, "room.c03_arrivals", [110, 115, 145, 145]);
    bp = extractStationBlueprint(doc)!;
    expect(validateStationBlueprint(bp).some((i) => i.code === "room_overlap")).toBe(true);

    // Feature + storefront item + room meta + room removal cleanup
    const feat = addStationFeature(doc, {
      featureKind: "counter",
      room: "room.c03_arrivals",
      floorIndex: 1,
      polyline: [[112, 130], [135, 130]],
    });
    doc = feat.doc;
    const item = addStationStorefrontItem(doc, {
      name: "Parts Cage",
      desc: "Alloy spares.",
      room: added.roomId,
    });
    doc = item.doc;
    doc = updateStationRoomMeta(doc, added.roomId, {
      details: { ledger: "Signed quarterly." },
    });
    doc = removeStationRoom(doc, added.roomId);
    bp = extractStationBlueprint(doc)!;
    expect(bp.rooms.find((r) => r.id === added.roomId)).toBeUndefined();
    expect(bp.exits.find((e) => e.id === exitAdded.exitId)).toBeUndefined();
    // The room's own item goes with it, so nothing is left pointing at it.
    expect(bp.items.map((it) => it.id)).toEqual(["item.occator_manifold"]);
    expect(validateStationBlueprint(bp).some((i) => i.code === "dangling_item_room")).toBe(false);
    expect(snapToGrid(113, 5)).toBe(115);
  });

  it("writes no stock text into a person who is there already", () => {
    type Npc = { room: string; tags?: string[]; profile: Record<string, unknown> };
    const defOf = (doc: JsonValue, id: string) =>
      (doc as unknown as { entries: Record<string, { def: Npc }> }).entries[id]!.def;
    const place = { room: "room.c03_arrivals", tier: "minor" };
    const bare = {
      entries: { "npc.lee": { kind: "npc", def: { name: "Lee", tier: "minor", profile: { persona: "Quiet." } } } },
    } as JsonValue;
    const edit = { ...place, entryId: "npc.lee", name: "Lee", persona: "" };
    const kept = defOf(upsertStationNpcInCastDoc(bare, "neighborhood.ceres_freeport", edit).doc, "npc.lee");
    expect(kept.profile).toEqual({ persona: "Quiet." });
    expect("tags" in kept).toBe(false);
    expect(kept.room).toBe("room.c03_arrivals");

    const added = { ...place, name: "Ash", persona: "" };
    const made = defOf(upsertStationNpcInCastDoc(bare, "neighborhood.ceres_freeport", added).doc, "npc.ash");
    expect(Object.keys(made.profile).sort()).toEqual([
      "background", "does_not_know", "fallback", "knows", "persona", "speech_style",
    ]);
    expect(made.tags).toEqual(["corridor_trade"]);
  });

  it("co-edits station NPCs in cast pack and storefront vendors in lane pack", () => {
    const npcResult = upsertStationNpcInCastDoc(sampleCastDoc(), "neighborhood.ceres_freeport", {
      name: "Mira Chen",
      room: "room.c03_arrivals",
      tier: "supporting",
      persona: "Sharp quartermaster.",
      background: "Runs chandlery intake.",
      speechStyle: "Terse.",
      interfaces: ["help"],
      commandRefs: ["+market"],
    });
    expect(npcResult.entryId).toBe("npc.mira_chen");

    const updatedLane = upsertStationStorefrontInLaneDoc(sampleLaneDoc(), "ceres_port", null, {
      org: "occator",
      storefront: "neighborhood.ceres_freeport.item.occator_manifold",
      signatory: `neighborhood.ceres_freeport.${npcResult.entryId}`,
      stock: [{ good: "propellant", qty: 5000, grade: 50, issue: 1 }],
      asks: [{ good: "propellant", priceMajor: 40, boards: ["exchange"] }],
      bids: [],
    });

    const bp = extractStationBlueprint(sampleStationDoc())!;
    const overlays = buildStationOverlays(bp, null, npcResult.doc, updatedLane);
    expect(overlays.npcs).toHaveLength(2);
    expect(overlays.vendors).toHaveLength(2);
    expect(overlays.npcs.find((n) => n.entryId === "npc.mira_chen")?.signatoryOf).toContain("occator");
    expect(validateStationBlueprint(bp, overlays)).toEqual([]);
  });

  it("normalizes degenerate room rects and guards non-finite snap/deck/dz_m inputs", () => {
    expect(snapToGrid(Number.NaN, 5)).toBe(0);
    const deckDoc = addStationDeck(sampleStationDoc(), { name: "Aux", heightM: Number.NaN });
    const deckBp = extractStationBlueprint(deckDoc)!;
    expect(deckBp.decks.find((d) => d.name === "Aux")?.heightM).toBe(4.5);

    const added = addStationRoom(sampleStationDoc(), {
      name: "Tiny Locker",
      floorIndex: 1,
      rect: [150, 150, 150, 150],
    });
    const room = extractStationBlueprint(added.doc)!.rooms.find((r) => r.id === added.roomId)!;
    expect(room.rect[2] - room.rect[0]).toBeGreaterThanOrEqual(2);
    expect(room.rect[3] - room.rect[1]).toBeGreaterThanOrEqual(2);
  });

  it("writes ground surface on structure-less packs, creates site on Add Deck, adds portal.distance_m, and flags invalid kind/access/portal gaps (B-75)", () => {
    const ahunaPath = path.resolve(
      process.cwd(),
      "../crates/tacsim/content/atlas/neighborhood.ahuna_flank.json",
    );
    const ahunaDoc = JSON.parse(fs.readFileSync(ahunaPath, "utf-8")) as JsonValue;
    // The shipped budget holds one room; this story adds a second.
    (ahunaDoc as { entries: { neighborhood: { def: { room_budget: { maximum: number } } } } })
      .entries.neighborhood.def.room_budget.maximum = 2;
    // Add Room and Add Feature on a structure-less surface pack must emit surface: "ground"
    const addedRoom = addStationRoom(ahunaDoc, {
      name: "Survey Camp",
      floorIndex: 0,
      rect: [1320, 1260, 1360, 1300],
      access: "staff",
    });
    const roomDef = (addedRoom.doc as { entries: Record<string, { def: Record<string, unknown> }> }).entries[addedRoom.roomId]!.def;
    expect(roomDef.surface).toBe("ground");
    expect(roomDef.access).toBe("restricted"); // normalized from invalid "staff"

    const addedFeat = addStationFeature(addedRoom.doc, {
      featureKind: "wall",
      room: addedRoom.roomId,
      floorIndex: 0,
      polyline: [[1320, 1260], [1360, 1260]],
    });
    const featDef = (addedFeat.doc as { entries: Record<string, { def: Record<string, unknown> }> }).entries[addedFeat.featureId]!.def;
    expect(featDef.surface).toBe("ground");

    // Connecting non-touching same-surface rooms writes portal.distance_m
    const nonTouchExit = addStationExit(addedFeat.doc, {
      from: "room.pad",
      to: addedRoom.roomId,
    });
    const exitDef = (nonTouchExit.doc as { entries: Record<string, { def: { portal: Record<string, unknown> } }> }).entries[nonTouchExit.exitId]!.def;
    expect(exitDef.portal.distance_m).toBe(20);
    expect(validateStationBlueprint(extractStationBlueprint(nonTouchExit.doc)!)).toEqual([]);

    // Add Deck on a structure-less pack creates a site + structure with site and footprint
    const withDeck = addStationDeck(ahunaDoc, { name: "Operations Loft" }) as {
      entries: Record<string, { kind: string; def: Record<string, unknown> }>;
    };
    const structEntry = Object.values(withDeck.entries).find((e) => e.kind === "structure");
    expect(structEntry).toBeTruthy();
    expect(typeof structEntry!.def.site).toBe("string");
    expect(withDeck.entries[structEntry!.def.site as string]?.kind).toBe("site");
    expect(Array.isArray(structEntry!.def.footprint)).toBe(true);

    // Validator catches invalid kind ("pad"), invalid access ("staff"), missing surface, and portal gaps
    const badDoc: JsonValue = {
      manifest: { id: "neighborhood.bad", kind: "neighborhood", version: 1, requires: [], digest: "0".repeat(64) },
      entries: {
        "room.a": {
          kind: "room",
          def: { name: "Pad", kind: "pad", access: "staff", footprint: { rect: [[0, 0], [10, 10]] } },
        },
        "room.b": {
          kind: "room",
          def: { name: "Detached", kind: "indoor", surface: "ground", footprint: { rect: [[30, 0], [40, 10]] } },
        },
        "exit.ab": {
          kind: "exit",
          def: { from: "room.a", to: "room.b", names: ["East", "West"], portal: { mode: "door" } },
        },
      },
    };
    const codes = new Set(validateStationBlueprint(extractStationBlueprint(badDoc)!).map((i) => i.code));
    expect(codes.has("invalid_room_kind")).toBe(true);
    expect(codes.has("invalid_room_access")).toBe(true);
    expect(codes.has("missing_room_surface")).toBe(true);
    expect(codes.has("non_touching_missing_portal_distance")).toBe(true);
  });

  // 53a, B-014: the vendor cards show four fields of a bid, and the shipped bids carry more.
  it("changes only the edited figure of a shipped vendor, whichever vendor it is", () => {
    const contentDir = path.resolve(process.cwd(), "../crates/tacsim/content");
    const read = (rel: string): JsonValue =>
      JSON.parse(fs.readFileSync(path.join(contentDir, rel), "utf8")) as JsonValue;
    type Row = Record<string, unknown>;
    type Vendor = { stock?: Row[]; asks?: Row[]; bids?: Row[] };
    type Lane = { entries: Record<string, { kind: string; def: { area: string; vendors?: Vendor[] } }> };

    let vendors = 0;
    let refreshed = 0;
    for (const file of fs.readdirSync(path.join(contentDir, "lane"))) {
      const lane = read(`lane/${file}`);
      for (const [portId, entry] of Object.entries((lane as unknown as Lane).entries)) {
        const authored = entry.kind === "port" ? (entry.def.vendors ?? []) : [];
        if (authored.length === 0) continue;
        const blueprint = extractStationBlueprint(read(`atlas/${entry.def.area}.json`))!;
        const overlays = buildStationOverlays(blueprint, null, null, lane);
        expect(overlays.portId).toBe(portId);
        for (const v of overlays.vendors) {
          vendors += 1;
          const at = `${file} ${portId} ${v.org}`;
          const save = (patch: Partial<typeof v>): JsonValue =>
            upsertStationStorefrontInLaneDoc(lane, portId, v.index, { ...v, ...patch });
          const expected = (list: "stock" | "asks" | "bids", key: string): JsonValue => {
            const copy = JSON.parse(JSON.stringify(lane)) as Lane;
            const row = copy.entries[portId]!.def.vendors![v.index]![list]![0]!;
            row[key] = (row[key] as number) + 1;
            return copy as unknown as JsonValue;
          };

          expect(save({}), `${at}: saved as it was`).toEqual(lane);
          if (v.stock.length > 0) {
            const stock = v.stock.map((s, i) => (i === 0 ? { ...s, qty: s.qty + 1 } : s));
            expect(save({ stock }), `${at}: stock`).toEqual(expected("stock", "qty"));
          }
          if (v.asks.length > 0) {
            const asks = v.asks.map((a, i) => (i === 0 ? { ...a, priceMajor: a.priceMajor + 1 } : a));
            expect(save({ asks }), `${at}: ask`).toEqual(expected("asks", "price_major"));
          }
          if (v.bids.length > 0) {
            const bids = v.bids.map((b, i) => (i === 0 ? { ...b, priceMajor: b.priceMajor + 1 } : b));
            expect(save({ bids }), `${at}: bid`).toEqual(expected("bids", "price_major"));
          }
          refreshed += (authored[v.index]!.bids ?? []).filter((b) => "refresh" in b).length;
        }
      }
    }
    expect(vendors).toBeGreaterThan(0);
    // Without a bid that carries a refresh this test would show nothing.
    expect(refreshed).toBeGreaterThan(0);
  });
});
