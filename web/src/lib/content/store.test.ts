import { describe, expect, it } from "vitest";
import {
  DocumentHistory,
  filterPacksForTab,
  historicalSnapshotPath,
  newPackRegistrationSnippet,
  parseCatalog,
} from "./store";

describe("Content Studio store & export helpers (CS.0a)", () => {
  it("parses a catalog snapshot with ports, stations, npcs, and packs", () => {
    const catalog = parseCatalog({
      ports: [
        {
          id: "ceres_port",
          venue: "ceres_exchange",
          location: "ceres_freeport",
          area: "neighborhood.ceres_freeport",
          rooms: { arrivals: "room.arrivals" },
          orgs: ["freeport_harbourmaster"],
          vendors: ["ceres_exchange"],
        },
      ],
      stations: [],
      npcs: [],
      lore_pools: [],
      goods: [],
      interfaces: ["hire", "quest"],
      command_refs: ["+sortie", "+quest"],
      space_clusters: [
        {
          id: "pallas_inclined_belt",
          title: "Pallas Inclined Belt",
          jurisdiction: "FrontierUnpoliced",
          rock_count: 6,
        },
      ],
      outer_bodies: ["saturn", "neptune"],
      packs: [],
    });
    expect(catalog.ports).toHaveLength(1);
    expect(catalog.ports[0]?.id).toBe("ceres_port");
    expect(catalog.interfaces).toEqual(["hire", "quest"]);
    expect(catalog.space_clusters).toHaveLength(1);
    expect(catalog.outer_bodies).toEqual(["saturn", "neptune"]);
  });

  it("maintains bounded undo/redo history for studio documents", () => {
    const history = new DocumentHistory<{ version: number }>(5);
    let doc = { version: 1 };
    history.record(doc);
    doc = { version: 2 };
    expect(history.canUndo).toBe(true);
    const undone = history.undo(doc);
    expect(undone).toEqual({ version: 1 });
    expect(history.canRedo).toBe(true);
    const redone = history.redo(undone!);
    expect(redone).toEqual({ version: 2 });
  });

  it("formats historical snapshot paths and says what a new pack needs (D-34-5, D-34-6)", () => {
    expect(historicalSnapshotPath("passengers/stickney.json", 1)).toBe(
      "passengers/stickney_v1.json",
    );
    expect(historicalSnapshotPath("crates\\tacsim\\content\\passengers\\stickney.json", 2)).toBe(
      "crates/tacsim/content/passengers/stickney_v2.json",
    );
    expect(historicalSnapshotPath("relays/luna_ceres.json", 1)).toBe(
      "relays/luna_ceres-v1.json",
    );
    const snippet = newPackRegistrationSnippet("tacsim.quests.ceres_arc", "quests/ceres_arc.json");
    // Q-53-25: a list in a data file ships it, so no Rust is left to write.
    expect(snippet).toContain("crates/tacsim/content/quests/ceres_arc.json");
    expect(snippet).toContain("crates/tacsim/content/shipped.json");
    expect(snippet).not.toContain("include_str!");
    // The encounter wizard gives its table an id like a pack's, and the table is none.
    for (const path of ["field/ambush.json", "minds/picket.manifest.json"]) {
      const said = newPackRegistrationSnippet("tacsim.field.ambush", path);
      expect(said).toContain(path);
      expect(said).toContain("a developer names it in the code");
      expect(said).not.toContain("shipped.json");
    }
  });

  it("parses units, enriched station floors/items/rects, and filters packs by tab", () => {
    const catalog = parseCatalog({
      ports: [],
      stations: [
        {
          pack_id: "neighborhood.ceres_freeport",
          repo_path: "atlas/neighborhood.ceres_freeport.json",
          version: 4,
          latched_version: 4,
          floors: [
            { structure: "structure.freeport_hub", index: 1, name: "Public Deck", z_offset_m: 6, height_m: 4.5 },
          ],
          items: [
            { id: "item.exchange_manifold", name: "Exchange manifold", room: "room.c15_maintenance" },
          ],
          exit_count: 13,
          feature_count: 12,
          rooms: [
            {
              id: "room.c01_berth_gallery",
              name: "Visiting Berth Gallery",
              zone: "",
              kind: "indoor",
              floor: 1,
              rect: [110, 110, 210, 125],
              tags: [],
              markers: ["port.dock"],
              details: ["berth board"],
            },
          ],
        },
      ],
      npcs: [],
      lore_pools: [],
      goods: [],
      units: [
        {
          pack_id: "tacsim.pack.dray",
          repo_path: "units/dray.json",
          unit_id: "tacsim.unit.dray",
          label: "Dray-class bulk hauler",
          class: "hauler",
          is_ship: true,
          total_armor: 570,
          total_internals: 1250,
          section_count: 3,
          weapon_count: 0,
          interior_room_count: 7,
          dry_mass_t: 240,
        },
      ],
      interfaces: [],
      command_refs: [],
      space_clusters: [],
      outer_bodies: [],
      packs: [
        { id: "neighborhood.ceres_freeport", repo_path: "atlas/neighborhood.ceres_freeport.json", family: "corridor", kind: "neighborhood", version: 4, entry_count: 45, latched_version: 4, retired: false },
        { id: "tacsim.pack.dray", repo_path: "units/dray.json", family: "unit", kind: "rules_definition", version: 5, entry_count: 1, latched_version: null, retired: false },
        { id: "tacsim.industry.recipes", repo_path: "industry/recipes-v2.json", family: "component", kind: "rules_definition", version: 5, entry_count: 25, latched_version: null, retired: false },
      ],
    });
    expect(catalog.units).toHaveLength(1);
    expect(catalog.units[0]?.is_ship).toBe(true);
    expect(catalog.stations[0]?.floors).toHaveLength(1);
    expect(catalog.stations[0]?.items).toHaveLength(1);
    expect(catalog.stations[0]?.rooms[0]?.rect).toEqual([110, 110, 210, 125]);
    expect(filterPacksForTab(catalog.packs, "stations").map((p) => p.id)).toEqual([
      "neighborhood.ceres_freeport",
    ]);
    expect(filterPacksForTab(catalog.packs, "units").map((p) => p.id)).toEqual([
      "tacsim.pack.dray",
    ]);
    expect(filterPacksForTab(catalog.packs, "components").map((p) => p.id)).toEqual([
      "tacsim.industry.recipes",
    ]);
  });

  it("B-409: the snippet for a look is its row in the list of the picture crate", () => {
    const path = "crates/mush-pixel/looks/abc.json";
    const snippet = newPackRegistrationSnippet(path, path);
    expect(snippet).toContain('("abc.json", include_str!("../looks/abc.json")),');
    expect(snippet).toContain("crates/mush-pixel/src/look.rs");
    expect(snippet).not.toContain("tacsim/content");
  });
});
