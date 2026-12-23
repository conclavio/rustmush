import { readFileSync, readdirSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { buildEffectiveWorkspaceCatalog } from "./staged-catalog-overlay";
import type { CatalogData, PortCatalogEntry } from "./store";
import { extractStationBlueprint, validateStationBlueprint } from "./station-layout-editor";
import {
  analyzeStationReleaseGate,
  auditCatalogStationPortfolioMatrix,
  healStationReleaseGateFull,
  isCastPackDoc,
  isStationPackDoc,
  type StationPortfolioPackInput,
} from "./station-release-gate";

function makeCatalog(ports: PortCatalogEntry[] = []): CatalogData {
  return {
    packs: [],
    npcs: [],
    units: [],
    stations: [],
    ports,
    goods: [],
    looks: [],
    models: [],
    lore_pools: [],
    interfaces: [],
    command_refs: [],
    space_clusters: [],
    outer_bodies: [],
    audit: undefined,
  };
}

/** A 300 m square hull: the ground every station here stands on. */
const HULL = [[0, 0], [300, 0], [300, 300], [0, 300]];

const requires = (slug: string) => [{ id: `region.${slug}`, version: 1 }];

function makeBrokenStationDoc(): JsonValue {
  return {
    manifest: {
      id: "neighborhood.broken_freeport",
      version: 1,
      kind: "neighborhood",
      requires: requires("broken_freeport"),
    },
    entries: {
      neighborhood: {
        kind: "neighborhood",
        def: {
          name: "Broken Freeport",
          region: "region.broken_freeport",
          locality: "locality.broken_freeport",
          setting: "station",
          footprint: HULL,
          room_budget: { target: 4, maximum: 8 },
        },
      },
      "site.hub": {
        kind: "site",
        def: { name: "Broken Hub", site_kind: "site.transit", footprint: HULL },
      },
      "structure.hub": {
        kind: "structure",
        def: {
          site: "site.hub",
          footprint: HULL,
          floors: [
            { index: 0, name: "Freight Deck", z_offset_m: 0, height_m: 4.5 },
            { index: 1, name: "Concourse Deck", z_offset_m: 4.5, height_m: 4.5 },
          ],
        },
      },
      "room.arrivals": {
        kind: "room",
        def: {
          name: "Arrivals Hall",
          short_desc: "Arrival hall.",
          desc: "You see warp travelers crossing gravity plating.",
          kind: "hangar_invalid",
          access: "lobby",
          surface: { floor: ["structure.hub", 1] },
          footprint: { rect: [[10, 10], [40, 35]] },
          markers: ["port.dock", "port.dock", "invalid.flag"],
          details: {
            "   ": "blank key",
            plaque: "Too short",
          },
        },
      },
      "room.overlap_shop": {
        kind: "room",
        def: {
          name: "Overlap Market",
          short_desc: "",
          desc: "Tiny.",
          kind: "indoor",
          surface: { floor: ["structure.hub", 1] },
          footprint: { rect: [[25, 15], [55, 40]] },
          details: {},
        },
      },
      "room.orphan_bay": {
        kind: "room",
        def: {
          name: "Orphan Freight Bay",
          short_desc: "Freight bay.",
          desc: "Heavy hydraulic loaders and pallet tracks line the lower freight bay floor.",
          kind: "indoor",
          footprint: { rect: [[10, 60], [40, 85]] },
          details: {},
        },
      },
      "exit.one_way": {
        kind: "exit",
        def: {
          from: "room.arrivals",
          to: "room.overlap_shop",
          names: ["east"],
          portal: { mode: "door" },
        },
      },
      "exit.self_loop": {
        kind: "exit",
        def: {
          from: "room.arrivals",
          to: "room.arrivals",
          names: ["spin"],
          portal: { mode: "door" },
        },
      },
      "item.dangling_kiosk": {
        kind: "item",
        def: {
          name: "Customs Kiosk",
          desc: "A brass-framed customs manifold.",
          room: "room.ghost_chamber",
        },
      },
    },
  };
}

function makeBrokenPortCatalog(): CatalogData {
  return makeCatalog([
    {
      id: "broken_freeport",
      venue: "Broken Freeport",
      location: "broken_freeport",
      area: "neighborhood.broken_freeport",
      gallery: "neighborhood.broken_freeport.room.berth_gallery",
      rooms: {
        arrivals: "neighborhood.broken_freeport.room.arrivals",
        exchange: "neighborhood.broken_freeport.room.exchange",
      },
      orgs: [],
      vendors: [],
    },
  ]);
}

describe("station-release-gate", () => {
  it("flags all broken multi-pillar defects and heals all but the words and the missing rooms, idempotently", () => {
    const doc = makeBrokenStationDoc();
    const cat = makeBrokenPortCatalog();

    const before = analyzeStationReleaseGate(doc, cat);
    expect(before.readyForRelease).toBe(false);
    expect(before.errorCount).toBeGreaterThanOrEqual(5);
    expect(before.findings.some((f) => f.code === "LAYOUT_SCHEMA_ERROR")).toBe(true);
    expect(before.findings.some((f) => f.code === "UNREACHABLE_ROOMS")).toBe(true);
    expect(before.findings.some((f) => f.code === "PROSE_LINT_ERROR")).toBe(true);
    expect(before.findings.some((f) => f.code === "DETAIL_READINESS_ERROR")).toBe(true);
    expect(before.findings.some((f) => f.code === "PORT_BINDING_ERROR")).toBe(true);

    const healed = healStationReleaseGateFull(doc, cat);
    expect(healed.healed).toBe(true);
    expect(healed.layoutSchemaFixes).toBeGreaterThan(0);
    expect(healed.walkabilityFixes).toBeGreaterThan(0);
    expect(healed.detailFixes).toBeGreaterThan(0);
    // The arrivals hall uses banned terms, the market's description is short and it has no short description, and
    // the port names two rooms that are not here. All of that is the author's to write (B-055).
    const left = healed.reportAfter.findings.filter((f) => f.severity === "error");
    expect(left).toMatchObject([
      { code: "PROSE_LINT_ERROR", focusId: "room.arrivals", autoFixable: false },
      { code: "DETAIL_READINESS_ERROR", focusId: "room.overlap_shop", autoFixable: false },
      { code: "PORT_BINDING_ERROR", focusId: "room.berth_gallery", autoFixable: false },
    ]);
    expect(left[2]!.message).toContain("yours to add: room.berth_gallery, room.exchange.");
    expect(healed.reportAfter.roomCount).toBe(before.roomCount);
    expect(healed.doc).toMatchObject({
      entries: {
        "room.arrivals": { def: { desc: "You see warp travelers crossing gravity plating.", markers: ["port.dock"] } },
        "room.overlap_shop": { def: { desc: "Tiny.", short_desc: "", details: {} } },
      },
    });

    // The author adds the two rooms. Then the heal marks the dock and joins the exchange.
    const withRooms = structuredClone(doc) as { entries: Record<string, unknown> };
    const room = (name: string, x: number) => ({
      kind: "room",
      def: { name, short_desc: `${name}.`, desc: `Painted lanes cross the floor of the ${name}.`, kind: "indoor", surface: { floor: ["structure.hub", 1] }, footprint: { rect: [[x, 100], [x + 25, 120]] }, details: {} },
    });
    withRooms.entries["room.berth_gallery"] = room("berth gallery", 100);
    withRooms.entries["room.exchange"] = room("exchange hall", 140);
    const joined = healStationReleaseGateFull(withRooms as unknown as JsonValue, cat);
    expect(joined.portAccessFixes).toBeGreaterThan(0);
    expect(joined.reportAfter.findings.filter((f) => f.pillar === "port")).toEqual([]);
    const proseOf = (report: typeof before) =>
      report.findings.filter((f) => f.pillar === "prose").map((f) => `${f.code} ${f.autoFixable}`);
    expect(proseOf(before)).toEqual(["PROSE_LINT_ERROR false", "PROSE_LINT_WARNING false"]);
    expect(proseOf(healed.reportAfter)).toEqual(["PROSE_LINT_ERROR false", "PROSE_LINT_WARNING false"]);
    // A text over the server's limit is the one fault of the prose that has one right answer.
    const long = structuredClone(healed.doc) as { entries: Record<string, { def: { desc: string } }> };
    long.entries["room.overlap_shop"]!.def.desc = "Crates stand along the wall. ".repeat(600);
    const longDoc = long as unknown as JsonValue;
    expect(proseOf(analyzeStationReleaseGate(longDoc, cat))).toEqual(["PROSE_LINT_ERROR true"]);
    expect(healStationReleaseGateFull(longDoc, cat)).toMatchObject({ healed: true, proseFixes: 1, totalActions: 1 });

    // The scores are advice: no letter, and only the server's Check says what can go live (B-154).
    expect(healed.summary).toMatch(/advice score \d+% -> \d+%\.$/);

    // Strictly idempotent on second pass
    const second = healStationReleaseGateFull(healed.doc, cat);
    expect(second.healed).toBe(false);
    expect(second.totalActions).toBe(0);
  });

  it("says that a station has no room, and leaves the first one to the author (Q-53-21, B-055)", () => {
    const emptyDoc: JsonValue = {
      manifest: {
        id: "neighborhood.blank_outpost",
        version: 1,
        kind: "neighborhood",
        requires: requires("blank_outpost"),
      },
      entries: {
        neighborhood: {
          kind: "neighborhood",
          def: {
            name: "Blank Outpost",
            region: "region.blank_outpost",
            locality: "locality.blank_outpost",
            setting: "station",
            footprint: HULL,
            room_budget: { target: 4, maximum: 8 },
          },
        },
        "site.outpost": {
          kind: "site",
          def: { name: "Outpost Core", site_kind: "site.transit", footprint: HULL },
        },
        "structure.outpost": {
          kind: "structure",
          def: { site: "site.outpost", footprint: HULL, floors: [{ index: 0, name: "Deck 0", z_offset_m: 0, height_m: 4.5 }] },
        },
      },
    };
    const before = analyzeStationReleaseGate(emptyDoc, null);
    expect(before.roomCount).toBe(0);
    expect(before.readinessScore).toBe(0);
    expect(before.readyForRelease).toBe(false);
    expect(before.findings.map((f) => f.code)).toEqual(["EMPTY_STATION_LAYOUT"]);

    expect(before.findings[0]!.message).toContain("has no room");
    expect(before.nextPriorityAction).toContain("Add Room");
    expect(before.autoFixableCount).toBe(0);

    const healed = healStationReleaseGateFull(emptyDoc, null);
    expect(healed.healed).toBe(false);
    expect(healed.doc).toBe(emptyDoc);
  });

  it("installs an emergency escape hatch for a public room trapped behind a locked door", () => {
    const trappedDoc: JsonValue = {
      manifest: {
        id: "neighborhood.trapped_test",
        version: 1,
        kind: "neighborhood",
        requires: requires("trapped_test"),
      },
      entries: {
        neighborhood: {
          kind: "neighborhood",
          def: {
            name: "Trapped Test",
            region: "region.trapped_test",
            locality: "locality.trapped_test",
            setting: "station",
            footprint: HULL,
            room_budget: { target: 4, maximum: 8 },
          },
        },
        "site.hub": {
          kind: "site",
          def: { name: "Trapped Test", site_kind: "site.transit", footprint: HULL },
        },
        "structure.hub": {
          kind: "structure",
          def: { site: "site.hub", footprint: HULL, floors: [{ index: 0, name: "Deck 0", z_offset_m: 0, height_m: 4.5 }] },
        },
        "room.berth": {
          kind: "room",
          def: {
            name: "Berth Airlock",
            short_desc: "Main docking berth airlock.",
            desc: "Bolted deck plates and umbilical clamps ring the main docking berth airlock.",
            kind: "indoor",
            surface: { floor: ["structure.hub", 0] },
            footprint: { rect: [[0, 0], [20, 20]] },
            markers: ["port.dock"],
            details: { clamps: "Heavy hydraulic umbilical clamps bolted along the airlock rim." },
          },
        },
        "room.vault": {
          kind: "room",
          def: {
            name: "Sealed Lounge",
            short_desc: "A locked passenger lounge.",
            desc: "Bench rows and status monitors line the sealed passenger waiting lounge.",
            kind: "indoor",
            surface: { floor: ["structure.hub", 0] },
            footprint: { rect: [[40, 0], [60, 20]] },
            details: { monitors: "Amber departure timetables mounted above the passenger benches." },
          },
        },
        "exit.locked_door": {
          kind: "exit",
          def: {
            from: "room.berth",
            to: "room.vault",
            names: ["east", "west"],
            lock: "staff",
            portal: { mode: "door", distance_m: 20 },
          },
        },
      },
    };
    const before = analyzeStationReleaseGate(trappedDoc, null);
    expect(before.findings.some((f) => f.code === "TRAPPED_EVACUATION_ROOMS")).toBe(true);

    const healed = healStationReleaseGateFull(trappedDoc, null);
    expect(healed.healed).toBe(true);
    expect(healed.reportAfter.evacuation.trappedRoomIds).toHaveLength(0);
    expect(healed.reportAfter.errorCount).toBe(0);
    expect(healed.reportAfter.readyForRelease).toBe(true);
    expect(healStationReleaseGateFull(healed.doc, null).healed).toBe(false);
  });

  it("audits and idempotently heals all 17 shipped station neighborhood packs", () => {
    const atlasDir = resolve(process.cwd(), "../crates/tacsim/content/atlas");
    const lanePath = resolve(process.cwd(), "../crates/tacsim/content/lane/ceres_phobos.json");
    const laneRaw = JSON.parse(readFileSync(lanePath, "utf8")) as {
      entries?: Record<string, { kind?: string; def?: Record<string, unknown> }>;
    };
    const ports: PortCatalogEntry[] = [];
    for (const [id, entry] of Object.entries(laneRaw.entries ?? {})) {
      if (entry.kind !== "port" || !entry.def) continue;
      ports.push({
        id,
        venue: String(entry.def.venue ?? id),
        location: String(entry.def.location ?? id),
        area: String(entry.def.area ?? ""),
        gallery: typeof entry.def.gallery === "string" ? entry.def.gallery : undefined,
        rooms: (entry.def.rooms as Record<string, string>) ?? {},
        orgs: [],
        vendors: [],
      });
    }
    const catalog = makeCatalog(ports);
    const files = readdirSync(atlasDir)
      .filter((f) => f.startsWith("neighborhood.") && f.endsWith(".json"))
      .sort();
    expect(files.length).toBeGreaterThanOrEqual(17);

    for (const file of files) {
      const doc = JSON.parse(readFileSync(resolve(atlasDir, file), "utf8")) as JsonValue;
      const before = analyzeStationReleaseGate(doc, catalog);
      expect(before.roomCount, `${file} roomCount`).toBeGreaterThan(0);

      const healed = healStationReleaseGateFull(doc, catalog);
      expect(healed.reportAfter.errorCount, `${file} errors after heal`).toBe(0);
      expect(healed.reportAfter.readyForRelease, `${file} readyForRelease`).toBe(true);
      expect(healed.reportAfter.readinessScore, `${file} score`).toBeGreaterThanOrEqual(90);

      const second = healStationReleaseGateFull(healed.doc, catalog);
      expect(second.healed, `${file} idempotent`).toBe(false);
    }
  });

  it("cross-audits all 17 shipped station neighborhoods + 6 cast packs with 100% room placement (PR 273)", () => {
    const atlasDir = resolve(process.cwd(), "../crates/tacsim/content/atlas");
    const castDir = resolve(process.cwd(), "../crates/tacsim/content/cast");
    const stFiles = readdirSync(atlasDir)
      .filter((f) => f.startsWith("neighborhood.") && f.endsWith(".json"))
      .sort();
    const castFiles = readdirSync(castDir)
      .filter((f) => f.endsWith(".json"))
      .sort();

    const inputs: StationPortfolioPackInput[] = [
      ...stFiles.map((f) => {
        const doc = JSON.parse(readFileSync(resolve(atlasDir, f), "utf8")) as JsonValue;
        expect(isStationPackDoc(doc), `${f} isStationPackDoc`).toBe(true);
        return { packId: `atlas/${f}`, doc };
      }),
      ...castFiles.map((f) => {
        const doc = JSON.parse(readFileSync(resolve(castDir, f), "utf8")) as JsonValue;
        expect(isCastPackDoc(doc), `${f} isCastPackDoc`).toBe(true);
        return { packId: `cast/${f}`, doc };
      }),
    ];

    expect(isStationPackDoc(null)).toBe(false);
    expect(isCastPackDoc(null)).toBe(false);

    const rep = auditCatalogStationPortfolioMatrix(inputs, null);
    expect(rep.stationPackCount).toBe(17);
    expect(rep.readyStationCount).toBe(17);
    expect(rep.blockedStationCount).toBe(0);
    expect(rep.castPackCount).toBe(6);
    expect(rep.majorHubCount).toBe(6);
    expect(rep.populatedHubCount).toBe(6);
    expect(rep.totalNpcs).toBe(54);
    expect(rep.placedNpcCount).toBe(54);
    expect(rep.orphanNpcCount).toBe(0);
    expect(rep.markdownReport).toContain("## Multi-Pack Station Portfolio & Cast Placement Matrix");

    const empty = auditCatalogStationPortfolioMatrix([], null);
    expect(empty.portfolioScore).toBe(0);
    expect(empty.findings.map((f) => f.code)).toEqual(["EMPTY_STATION_PORTFOLIO"]);
  });

  it("looks a station or a cast that is not among the files up in the catalog (B-172)", () => {
    const pack = (repoPath: string) => {
      const doc = JSON.parse(readFileSync(resolve(process.cwd(), "../crates/tacsim/content", repoPath), "utf8"));
      return { id: String(doc.manifest.id), packId: repoPath, repoPath, baselineDoc: doc, currentDoc: doc, doc };
    };
    const ceres = pack("atlas/neighborhood.ceres_freeport.json");
    const stickney = pack("atlas/neighborhood.stickney_yards.json");
    const ceresCast = pack("cast/ceres_freeport.json");
    const stickneyCast = pack("cast/stickney_yards.json");
    const live = buildEffectiveWorkspaceCatalog([ceres, stickney, ceresCast, stickneyCast], null).catalog;
    const audit = (inputs: StationPortfolioPackInput[], catalog: CatalogData | null) => {
      const rep = auditCatalogStationPortfolioMatrix(inputs, catalog);
      return { ...rep, codes: rep.findings.map((f) => f.code) };
    };

    // The cast stands in the shipped yards, and the shipped Ceres cast stands in the open Freeport.
    const both = audit([ceres, stickneyCast], live);
    expect(both).toMatchObject({ codes: [], orphanNpcCount: 0, uncheckedNpcCount: 0, populatedHubCount: 1 });
    expect(both.placedNpcCount).toBe(both.totalNpcs);
    expect(audit([ceres], live).codes).toEqual([]);
    expect(audit([stickneyCast], live).codes).toEqual([]);

    // A station or a room that nobody has is still an error.
    const lost = structuredClone(stickneyCast.doc);
    const [first, second] = Object.keys(lost.entries).filter((id) => lost.entries[id].kind === "npc");
    lost.entries[first!].def.room_pack = "neighborhood.stickney_yrads";
    lost.entries[second!].def.room = "room.gone";
    expect(audit([ceres, { packId: "lost", doc: lost }], live).codes).toEqual(["ORPHAN_NPC_ROOM_ID", "ORPHAN_NPC_STATION_PACK"]);

    // Without a catalog the yards may exist, so their cast is not checked.
    const offline = audit([ceres, stickneyCast], null);
    expect(offline).toMatchObject({ orphanNpcCount: 0, uncheckedNpcCount: offline.totalNpcs });
    expect(offline.codes).not.toContain("ORPHAN_NPC_STATION_PACK");
    expect(offline.summary).toContain(`(${offline.totalNpcs} not checked)`);
  });

  it("B-380: the healer keeps an exit to Limbo, one with the pack's own prefix and one to a room that is not there", () => {
    const doc = makeBrokenStationDoc() as { entries: Record<string, { kind: string; def: Record<string, unknown> }> };
    const exit = (to: string) => ({ kind: "exit", def: { from: "room.arrivals", to, names: ["way", "back"], portal: { mode: "door" } } });
    const kept = {
      "exit.limbo": exit("limbo"),
      "exit.prefixed": { kind: "exit", def: { ...exit("neighborhood.broken_freeport.room.overlap_shop").def, names: ["shop", "hall"] } },
      "exit.dangling": exit("room.ghost_chamber"),
    };
    doc.entries["room.overlap_shop"]!.def.footprint = { rect: [[40, 15], [70, 40]] };
    Object.assign(doc.entries, kept);
    const dangling = (d: JsonValue): Array<string | undefined> =>
      validateStationBlueprint(extractStationBlueprint(d)!).filter((i) => i.code === "dangling_exit").map((i) => i.focusId);
    expect(dangling(doc as unknown as JsonValue)).toEqual(["exit.dangling"]);

    const healed = healStationReleaseGateFull(doc as unknown as JsonValue, makeBrokenPortCatalog());
    expect(healed.doc).toMatchObject({ entries: kept });
    expect(dangling(healed.doc)).toEqual(["exit.dangling"]);
    expect(healed.reportAfter.autoFixableCount).toBe(0);
  });
});
