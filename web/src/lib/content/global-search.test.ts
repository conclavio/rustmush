import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  countCatalogHitsByKind,
  findEntityReferences,
  previewWorkspaceFindReplace,
  refactorBlockedReasons,
  searchCatalog,
} from "./global-search";
import { emptyCatalog } from "./store";
import { ContentWorkspace } from "./workspace-pr";

function sampleCatalog() {
  const cat = emptyCatalog();
  cat.stations = [
    {
      pack_id: "neighborhood.ceres_freeport",
      repo_path: "atlas/neighborhood.ceres_freeport.json",
      version: 4,
      latched_version: 4,
      floors: [{ structure: "s1", index: 0, name: "Berth Deck", z_offset_m: 0, height_m: 4 }],
      items: [{ id: "item.exchange_kiosk", name: "Exchange Kiosk", room: "room.c01_berth_gallery" }],
      rooms: [
        {
          id: "room.c01_berth_gallery",
          name: "Berth Gallery",
          zone: "docks",
          floor: 0,
          tags: ["berth"],
          details: ["gantry"],
        },
      ],
    },
  ];
  cat.ports = [
    {
      id: "ceres_port",
      venue: "Ceres Freeport",
      location: "ceres_freeport",
      area: "neighborhood.ceres_freeport",
      rooms: { berth: "neighborhood.ceres_freeport.room.c01_berth_gallery" },
      orgs: ["occator"],
      vendors: ["occator"],
    },
  ];
  cat.npcs = [
    {
      pack_id: "tacsim.cast.ceres_freeport",
      entry_id: "npc.oduya",
      name: "Harbormaster Oduya",
      room_pack: "neighborhood.ceres_freeport",
      room: "room.c01_berth_gallery",
      tier: "major",
      role: "station",
      interfaces: ["help"],
      command_refs: ["+ship"],
      tags: ["port_ceres"],
      quest_count: 1,
      code_bound: true,
      code_bindings: ["crates/tacsim/src/port/relationships.rs"],
      latched: true,
    },
  ];
  cat.units = [
    {
      pack_id: "tacsim.pack.line_tank",
      repo_path: "units/line_tank.json",
      unit_id: "tacsim.unit.line_tank",
      label: "Line Tank",
      class: "armour",
      is_ship: false,
      total_armor: 2320,
      total_internals: 670,
      section_count: 5,
      weapon_count: 2,
      interior_room_count: 0,
      dry_mass_t: 45,
    },
  ];
  cat.looks = [
    {
      id: "crates/mush-pixel/looks/tracked_tank.json",
      repo_path: "crates/mush-pixel/looks/tracked_tank.json",
      label: "Tracked Tank",
      short: "TK",
      model: "mc.st.tank_lvl2",
      size_cm: [700, 250],
      units: ["tacsim.unit.line_tank"],
      has_doll: true,
      doll_view: "top",
      doll_size: [24, 16],
      has_sprites: false,
    },
  ];
  return cat;
}

describe("global-search & workspace snapshots", () => {
  it("ranks cross-pack search hits across rooms, NPCs, units, looks, and ports", () => {
    const cat = sampleCatalog();
    const berthHits = searchCatalog(cat, "berth");
    expect(berthHits.some((h) => h.kind === "room" && h.entityId === "room.c01_berth_gallery")).toBe(true);

    const npcHits = searchCatalog(cat, "oduya", "npc");
    expect(npcHits.length).toBe(1);
    expect(npcHits[0]?.badge).toBe("Code-Bound");

    // Region biome packs route to corridor tab and relay compound stations show category badge
    cat.stations.push({
      pack_id: "neighborhood.phobos_exchange",
      name: "Phobos Exchange Compound",
      category: "relay_compound",
      repo_path: "atlas/neighborhood.phobos_exchange.json",
      version: 1,
      latched_version: null,
      rooms: [],
    });
    cat.packs.push({
      id: "region.ceres_freeport",
      repo_path: "atlas/region.ceres_freeport.json",
      family: "corridor",
      kind: "region",
      version: 1,
      entry_count: 2,
      latched_version: null,
      retired: false,
    });
    const relayHit = searchCatalog(cat, "phobos exchange", "station")[0];
    expect(relayHit?.title).toBe("Phobos Exchange Compound");
    expect(relayHit?.badge).toBe("Relay Compound");
    const regionHit = searchCatalog(cat, "region.ceres_freeport", "pack")[0];
    expect(regionHit?.tab).toBe("corridor");
  });

  it("traces reverse references and code-bound warnings for rooms and units", () => {
    const cat = sampleCatalog();
    const roomImpact = findEntityReferences("room.c01_berth_gallery", cat);
    expect(roomImpact.safeToRename).toBe(false);
    expect(roomImpact.references.some((r) => r.sourceKind === "Port Room Binding")).toBe(true);
    expect(roomImpact.references.some((r) => r.sourceKind === "NPC")).toBe(true);
    expect(roomImpact.references.some((r) => r.sourceKind === "Storefront Item")).toBe(true);
    expect(roomImpact.codeBoundWarnings.length).toBeGreaterThan(0);

    const unitImpact = findEntityReferences("tacsim.unit.line_tank", cat);
    expect(unitImpact.references.some((r) => r.sourceKind === "Unit Look")).toBe(true);

    const safeImpact = findEntityReferences("room.unused_closet", cat);
    expect(safeImpact.safeToRename).toBe(true);

    // Search trade goods by resource family & reverse-reference bare port room bindings using full pack.room ref
    cat.goods.push({
      id: "water",
      label: "Potable Water",
      family: "ice_ore",
      class: "consumable",
      ledger_unit: "t",
      quote_unit: "t",
      stowage: "stow.tank",
      measures: {},
      reference_major: 40,
    });
    expect(searchCatalog(cat, "ice_ore", "good")[0]?.entityId).toBe("water");

    cat.ports[0]!.rooms["dock"] = "room.c02_dock";
    const fqImpact = findEntityReferences("neighborhood.ceres_freeport.room.c02_dock", cat);
    expect(fqImpact.safeToRename).toBe(false);
    expect(fqImpact.references.some((r) => r.sourceKind === "Port Room Binding")).toBe(true);

    // B-130: goods, units, and packs never claim safeToRename / "Zero cross-references" client-side
    const goodImpact = findEntityReferences("water", cat, "good");
    expect(goodImpact.traced).toBe(false);
    expect(goodImpact.safeToRename).toBe(false);
    expect(goodImpact.untracedReason).toContain("Not traced for goods");

    const unitAutoImpact = findEntityReferences("tacsim.unit.line_tank", cat);
    expect(unitAutoImpact.traced).toBe(false);
    expect(unitAutoImpact.safeToRename).toBe(false);
  });

  it("exports and restores portable multi-file workspace snapshots cleanly", () => {
    const ws1 = new ContentWorkspace();
    ws1.stageEdit("tacsim.pack.line_tank", "units/line_tank.json", { a: 1 }, { a: 2 }, 1);
    ws1.stageEdit("crates/mush-pixel/looks/tracked_tank.json", "crates/mush-pixel/looks/tracked_tank.json", null, { label: "Tank" }, null);

    const snap = ws1.exportSnapshotJson();
    const ws2 = new ContentWorkspace();
    const res = ws2.importSnapshotJson(snap);
    expect(res.ok).toBe(true);
    if (res.ok) expect(res.count).toBe(2);
    expect(ws2.get("tacsim.pack.line_tank")?.currentDoc).toEqual({ a: 2 });

    const bad = ws2.importSnapshotJson("{invalid");
    expect(bad.ok).toBe(false);
  });

  it("resolves dynamic lane pack IDs for port hits and reverse references", () => {
    const cat = sampleCatalog();
    cat.packs.push({
      id: "tacsim.lane.vesta_pallas",
      repo_path: "lane/vesta_pallas.json",
      family: "corridor",
      kind: "campaign_seed",
      version: 1,
      entry_count: 5,
      latched_version: null,
      retired: false,
    });
    const portHit = searchCatalog(cat, "ceres_port", "port", Number.NaN)[0];
    expect(portHit?.packId).toBe("tacsim.lane.vesta_pallas");
    const impact = findEntityReferences("neighborhood.ceres_freeport", cat);
    expect(impact.references.find((r) => r.sourceKind === "Port")?.sourcePackId).toBe(
      "tacsim.lane.vesta_pallas",
    );
  });

  it("indexes storefront items, lore pools, space clusters, live kind counts, and item/cluster reverse references", () => {
    const cat = sampleCatalog();
    cat.lore_pools.push({
      pack_id: "tacsim.cast.ceres_freeport",
      entry_id: "lore.ceres_dock_rumors",
      tag: "ceres_rumors",
      entry_count: 6,
    });
    cat.space_clusters.push({
      id: "cluster.trojan_l4",
      title: "Trojan L4 Belt",
      jurisdiction: "ceres_port",
      rock_count: 14,
    });
    cat.packs.push(
      {
        id: "tacsim.market.goods",
        repo_path: "market/goods.json",
        family: "components",
        kind: "goods_table",
        version: 1,
        entry_count: 12,
        latched_version: null,
        retired: false,
      },
      {
        id: "tacsim.space.clusters",
        repo_path: "space/clusters.json",
        family: "corridor",
        kind: "space_clusters",
        version: 1,
        entry_count: 4,
        latched_version: null,
        retired: false,
      },
    );
    cat.goods.push({
      id: "titanium_ore",
      label: "Titanium Ore",
      family: "metals",
      class: "raw",
      ledger_unit: "t",
      quote_unit: "t",
      stowage: "stow.bulk",
      measures: {},
      reference_major: 210,
    });

    expect(searchCatalog(cat, "Exchange Kiosk", "item")[0]?.entityId).toBe("item.exchange_kiosk");
    expect(searchCatalog(cat, "ceres_rumors", "lore")[0]?.entityId).toBe("lore.ceres_dock_rumors");
    const clHit = searchCatalog(cat, "Trojan L4", "cluster")[0];
    expect(clHit?.entityId).toBe("cluster.trojan_l4");
    expect(clHit?.packId).toBe("tacsim.space.clusters");
    expect(searchCatalog(cat, "Titanium", "good")[0]?.packId).toBe("tacsim.market.goods");

    const counts = countCatalogHitsByKind(cat, "");
    expect(counts.item).toBe(1);
    expect(counts.lore).toBe(1);
    expect(counts.cluster).toBe(1);
    expect(counts.all).toBeGreaterThanOrEqual(8);

    const itemImpact = findEntityReferences("item.exchange_kiosk", cat);
    expect(itemImpact.safeToRename).toBe(false);
    expect(itemImpact.references.some((r) => r.sourceKind === "Station Room")).toBe(true);

    const clusterImpact = findEntityReferences("ceres_port", cat);
    expect(clusterImpact.references.some((r) => r.sourceKind === "Mining Cluster")).toBe(true);
  });

  it("B-159: Find and Replace leaves pack ids, requirements and entry kinds alone", () => {
    const path = "atlas/neighborhood.occator_rim.json";
    const doc = JSON.parse(
      readFileSync(resolve(process.cwd(), "../crates/tacsim/content", path), "utf8"),
    ) as { manifest: unknown; entries: Record<string, { kind: string; def: { region?: string } }> };
    const file = (repoPath: string) => {
      const text = JSON.parse(
        readFileSync(resolve(process.cwd(), "../crates/tacsim/content", repoPath), "utf8"),
      ) as { manifest: { id: string } };
      return { id: text.manifest.id, repoPath, baselineDoc: text as JsonValue, currentDoc: text as JsonValue };
    };
    const staged = file(path);
    const region = file("atlas/region.occator_rim.json");
    const lane = file("lane/ceres_phobos.json");
    const preview = (files: typeof staged[], findText: string, replaceText: string, cat = emptyCatalog()) =>
      previewWorkspaceFindReplace(
        files,
        { findText, replaceText, includeKeys: true, exactStringOnly: false, matchCase: true, fileFilter: "" },
        cat,
      );
    const run = (findText: string, replaceText: string) =>
      preview([staged], findText, replaceText).updatedDocs[0]!.nextDoc as typeof doc;

    // The region pack is not staged, so the new region name would be in no pack.
    const alone = preview([staged], "occator_rim", "occator_edge");
    expect((alone.updatedDocs[0]!.nextDoc as typeof doc).manifest).toEqual(doc.manifest);
    expect([alone.safetyVerdict, alone.crossPackBrokenDelta]).toEqual(["blocked", 1]);
    expect(refactorBlockedReasons(alone)).toEqual(["breaks 1 reference(s) between packs"]);
    // With it, both ends get the new name.
    const both = preview([staged, region], "occator_rim", "occator_edge");
    expect(both.crossPackBrokenDelta).toBe(0);
    // A port names the pack itself, whose id stays.
    expect(preview([staged, region, lane], "occator_rim", "occator_edge").safetyVerdict).toBe("blocked");
    expect(preview([lane], "ceres_freeport", "ceres_hub").safetyVerdict).toBe("blocked");
    // A text that names nothing, and a reference to a room that the catalog has, stay possible.
    expect(preview([lane], "Ceres Freeport", "Ceres Hub").safetyVerdict).toBe("safe");
    const cat = sampleCatalog();
    cat.stations[0]!.rooms.push({ ...cat.stations[0]!.rooms[0]!, id: "room.c02_pressure" });
    expect(preview([lane], "room.c01_berth_gallery", "room.c02_pressure", cat).safetyVerdict).toBe("safe");
    expect(preview([lane], "room.c01_berth_gallery", "room.c99_gone", cat).safetyVerdict).toBe("blocked");

    // The catalog does not list localities: a new one is not checked, unless the old one is in a staged pack.
    const moved = preview([staged], "locality.occator_rim", "locality.ahuna_flank");
    expect([moved.safetyVerdict, moved.crossPackBrokenDelta]).toEqual(["caution", 0]);
    expect(moved.summary).toContain("Not checked, because no staged pack holds it: locality.ahuna_flank.");
    const lost = previewWorkspaceFindReplace([staged, region], {
      findText: "locality.occator_rim", replaceText: "locality.gone", includeKeys: true, exactStringOnly: false,
      matchCase: true, fileFilter: "neighborhood",
    });
    expect([lost.safetyVerdict, lost.crossPackBrokenDelta]).toEqual(["blocked", 1]);
    // A region is known from its pack, whatever that pack is called.
    const arena = file("arenas/mars_canyon.json");
    cat.packs.push({ ...cat.packs[0]!, id: "tacsim.winter_valley", kind: "region" });
    expect(preview([arena], "region.mars_canyon", "region.winter_valley", cat).crossPackBrokenDelta).toBe(0);
    expect(preview([arena], "region.mars_canyon", "region.gone", cat).crossPackBrokenDelta).toBe(1);
    // A site kind and an NPC interface are words from a list, not references.
    const stickney = file("atlas/neighborhood.stickney_yards.json");
    expect(preview([stickney], "site.transit", "site.bar").safetyVerdict).toBe("safe");
    expect(preview([file("cast/ceres_freeport.json")], "npc.lore", "npc.relationship").crossPackBrokenDelta).toBe(0);

    const kinds = (d: typeof doc) => Object.values(d.entries).map((e) => e.kind).sort();
    expect(kinds(doc)).toContain("room");
    expect(kinds(run("room", "chamber"))).toEqual(kinds(doc));
  });
});
