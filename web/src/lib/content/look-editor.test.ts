import { readdirSync, readFileSync } from "node:fs";
import { beforeAll, describe, expect, it } from "vitest";
import {
  applyUnitLookToDoc,
  auditCatalogLookCoverage,
  auditLookUnitBinding,
  buildStarterDoll,
  checkLookAgainstUnits,
  computeUnitLookCoverage,
  paintDollCell,
  parseUnitLook,
  pruneUnusedLegend,
  resizeDollGrid,
  syncLookToBoundUnits,
  validateUnitLook,
} from "./look-editor";
import type { JsonValue } from "../proto";
import { PixelModule } from "../pixel/wasm";
import { emptyCatalog } from "./store";
import { unitCatalogRow, unitEntryOf } from "./unit-ship-editor";

const SAMPLE_LOOK = {
  units: ["tacsim.unit.line_tank", "tacsim.unit.target_mk1"],
  label: "Tracked tank",
  short: "TK",
  model: "mc.st.tank_lvl2",
  size_cm: [700, 250],
  weapons: { cannon: "105", machine_gun: "MG" },
  doll: {
    view: "top",
    rows: ["..FF..", ".LHHHR", "..BB.."],
    legend: {
      F: { section: "hull", facet: "front" },
      B: { section: "hull", facet: "rear" },
      L: { section: "hull", facet: "left" },
      R: { section: "hull", facet: "right" },
      H: { section: "hull" },
    },
  },
};

describe("look-editor", () => {
  it("parses, paints with horizontal mirror symmetry, resizes, and validates looks", () => {
    const parsed = parseUnitLook(SAMPLE_LOOK);
    expect(parsed).not.toBeNull();
    expect(parsed?.doll?.width).toBe(6);
    expect(parsed?.doll?.height).toBe(3);

    const painted = paintDollCell(parsed!.doll!, 0, 0, "F", true);
    expect(painted.rows[0]).toBe("F.FF.F");

    const resized = resizeDollGrid(painted, 8, 4);
    expect(resized.width).toBe(8);
    expect(resized.height).toBe(4);
    expect(resized.rows[0]).toBe("F.FF.F..");
    expect(resized.rows[3]).toBe("........");

    const models = [
      {
        id: "mc.st.tank_lvl2",
        size_cm: [700, 250] as [number, number],
        asset_pack: "Tanks",
        bytes: 1_000_000,
        has_sheet: true,
      },
    ];
    expect(validateUnitLook({ ...parsed!, doll: resized }, models)).toEqual([]);

    const serialized = applyUnitLookToDoc(SAMPLE_LOOK, { ...parsed!, doll: resized });
    expect((serialized as Record<string, unknown>).label).toBe("Tracked tank");
  });

  it("flags unknown models and unused legend glyphs, and prunes unused glyphs cleanly", () => {
    const starter = buildStarterDoll("upright");
    const withUnused = {
      ...starter,
      legend: [...starter.legend, { glyph: "Z", section: "reactor", facet: null }],
    };
    const look = {
      units: ["tacsim.unit.biped_mk1"],
      label: "Biped",
      short: "BP",
      model: "missing.model",
      size_cm: [900, 1100],
      sizeWidthCm: 900,
      sizeHeightCm: 1100,
      weapons: {},
      doll: withUnused,
      hasSprites: false,
    };
    const issues = validateUnitLook(look, [
      {
        id: "mc.lt.fox_biped",
        size_cm: [963, 1100],
        asset_pack: "Mechs",
        bytes: 1_100_000,
        has_sheet: true,
      },
    ]);
    expect(issues.some((i) => i.message.includes("missing.model"))).toBe(true);
    expect(issues.some((i) => i.message.includes('Legend glyph "Z"'))).toBe(true);

    const pruned = pruneUnusedLegend(withUnused);
    expect(pruned.legend.some((e) => e.glyph === "Z")).toBe(false);
  });

  it("computes unit-to-look coverage across shipped units", () => {
    const cat = emptyCatalog();
    cat.units = [
      {
        pack_id: "tacsim.pack.line_tank",
        repo_path: "units/line_tank.json",
        unit_id: "tacsim.unit.line_tank",
        label: "Line tank",
        class: "armour",
        is_ship: false,
        total_armor: 2320,
        total_internals: 670,
        section_count: 5,
        weapon_count: 2,
        interior_room_count: 0,
        dry_mass_t: 45,
      },
      {
        pack_id: "tacsim.pack.custom_mech",
        repo_path: "units/custom_mech.json",
        unit_id: "tacsim.unit.custom_mech",
        label: "Custom mech",
        class: "biped",
        is_ship: false,
        total_armor: 900,
        total_internals: 300,
        section_count: 4,
        weapon_count: 1,
        interior_room_count: 0,
        dry_mass_t: 25,
      },
    ];
    cat.looks = [
      {
        id: "crates/mush-pixel/looks/tracked_tank.json",
        repo_path: "crates/mush-pixel/looks/tracked_tank.json",
        label: "Tracked tank",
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
    const cov = computeUnitLookCoverage(cat);
    expect(cov[0]?.coveredByLookId).toBe("crates/mush-pixel/looks/tracked_tank.json");
    expect(cov[1]?.coveredByLookId).toBeNull();
  });

  it("flags orphan weapon short labels not fitted to bound units and prunes them in syncLookToBoundUnits", () => {
    const look = parseUnitLook({
      units: ["tacsim.unit.line_tank_laser"],
      label: "Laser Tank",
      short: "LT",
      size_cm: [700, 250],
      weapons: { cannon: "105", laser: "LSR" },
      doll: {
        view: "top",
        rows: ["HH"],
        legend: { H: { section: "hull" } },
      },
    })!;
    const units = [
      {
        pack_id: "tacsim.pack.line_tank_laser",
        repo_path: "units/line_tank_laser.json",
        unit_id: "tacsim.unit.line_tank_laser",
        label: "Laser Tank",
        class: "armour",
        is_ship: false,
        total_armor: 400,
        total_internals: 200,
        section_count: 1,
        sections: ["hull"],
        weapon_count: 1,
        weapon_slots: ["laser"],
        interior_room_count: 0,
        dry_mass_t: 45,
      },
    ];
    const rep = auditLookUnitBinding(look, units);
    expect(rep.orphanWeaponSlots).toEqual(["cannon"]);
    expect(rep.findings.some((f) => f.code === "ORPHAN_WEAPON_SHORT_LABEL" && f.severity === "error")).toBe(true);

    const { look: synced, fixedCount } = syncLookToBoundUnits(look, units);
    expect(fixedCount).toBe(1);
    expect(synced.weapons).toEqual({ laser: "LSR" });
    expect(auditLookUnitBinding(synced, units).findings).toEqual([]);
  });

  it("pads ragged doll rows when painting and catches duplicate legend glyphs and duplicate/blank unit bindings", () => {
    const raggedDoll = {
      view: "top" as const,
      width: 6,
      height: 2,
      rows: ["..FF..", "H"],
      legend: [
        { glyph: "F", section: "hull", facet: "front" },
        { glyph: "H", section: "hull", facet: null },
        { glyph: "H", section: "turret", facet: null },
      ],
    };
    const painted = paintDollCell(raggedDoll, 5, 1, "F", false);
    expect(painted.rows[1]).toBe("H....F");

    const issues = validateUnitLook({
      units: ["tacsim.unit.line_tank", "tacsim.unit.line_tank", "  "],
      label: "Tank",
      short: "TK",
      model: "",
      sizeWidthCm: 400,
      sizeHeightCm: 200,
      weapons: {},
      doll: painted,
      hasSprites: false,
    });
    expect(issues.some((i) => i.message.includes("blank unit id"))).toBe(true);
    expect(issues.some((i) => i.message.includes("Duplicate unit binding"))).toBe(true);
    expect(issues.some((i) => i.message.includes('Legend glyph "H" is declared more than once'))).toBe(true);
    expect(issues.some((i) => i.message.includes("neither a baked model nor hand-drawn sprites"))).toBe(true);
  });

  it("trims padded unit ids and weapon keys in syncLookToBoundUnits and preserves reference on no-op", () => {
    const units = [
      {
        pack_id: "tacsim.pack.line_tank",
        repo_path: "units/line_tank.json",
        unit_id: "tacsim.unit.line_tank",
        label: "Line Tank",
        class: "armour",
        is_ship: false,
        total_armor: 400,
        total_internals: 200,
        section_count: 1,
        sections: ["hull"],
        weapon_count: 1,
        weapon_slots: ["cannon"],
        interior_room_count: 0,
        dry_mass_t: 45,
      },
    ];
    const padded = parseUnitLook({
      units: ["  tacsim.unit.line_tank  "],
      label: "Tank",
      short: "TK",
      size_cm: [700, 250],
      weapons: { " cannon ": "105" },
      doll: { view: "top", rows: ["HH"], legend: { H: { section: "hull" } } },
    })!;
    const { look: synced, fixedCount } = syncLookToBoundUnits(padded, units);
    expect(fixedCount).toBe(2);
    expect(synced.units).toEqual(["tacsim.unit.line_tank"]);
    expect(synced.weapons).toEqual({ cannon: "105" });

    const noop = syncLookToBoundUnits(synced, units);
    expect(noop.fixedCount).toBe(0);
    expect(noop.look).toBe(synced);
  });

  it("audits catalog-wide Look & Sprite-Sheet coverage, conflicts, view mismatches, and scaffold targets (PR 248)", () => {
    const rep = auditCatalogLookCoverage({
      ...emptyCatalog(),
      models: [{ id: "mc.tank.line", size_cm: [520, 320], asset_pack: "Armor", bytes: 1000, has_sheet: true }],
      units: [
        {
          pack_id: "tacsim.pack.line_tank",
          repo_path: "units/line_tank.json",
          unit_id: "tacsim.unit.line_tank",
          label: "Line Tank",
          class: "armour",
          is_ship: false,
          total_armor: 600,
          total_internals: 200,
          section_count: 2,
          weapon_count: 2,
          interior_room_count: 0,
          dry_mass_t: 45,
        },
        {
          pack_id: "tacsim.pack.biped_mk1",
          repo_path: "units/biped_mk1.json",
          unit_id: "tacsim.unit.biped_mk1",
          label: "Biped Mk1",
          class: "walker",
          is_ship: false,
          total_armor: 480,
          total_internals: 220,
          section_count: 4,
          weapon_count: 2,
          interior_room_count: 0,
          dry_mass_t: 36,
        },
      ],
      looks: [
        {
          id: "look.line_tank",
          repo_path: "looks/line_tank.json",
          label: "Line Tank",
          short: "TNK",
          model: "mc.tank.line",
          size_cm: [520, 320],
          units: ["tacsim.unit.line_tank"],
          has_doll: true,
          doll_view: "top",
          doll_size: [14, 8],
          has_sprites: true,
        },
      ],
    });
    expect(rep.groundUnitCount).toBe(2);
    expect(rep.coveredGroundUnitCount).toBe(1);
    expect(rep.coveragePct).toBe(50);
    expect(rep.scaffoldTargets).toHaveLength(1);
    expect(rep.scaffoldTargets[0]?.spriteKind).toBe("walker");
    expect(rep.scaffoldTargets[0]?.recommendedDollView).toBe("upright");
    expect(rep.markdownMatrix).toContain("### Catalog Look & Sprite Coverage Matrix");
  });
});

describe("a look file on save", () => {
  it("keeps every field that the editor does not know, and their order", () => {
    const { label, ...rest } = SAMPLE_LOOK;
    const doc = {
      label,
      livery: { red: 3 },
      ...rest,
      doll: {
        ...SAMPLE_LOOK.doll,
        scale: 2,
        legend: { ...SAMPLE_LOOK.doll.legend, H: { section: "hull", hue: 7 } },
      },
      sprites: { width: 4 },
    } as unknown as JsonValue;
    const look = parseUnitLook(doc)!;
    expect(JSON.stringify(applyUnitLookToDoc(doc, look))).toBe(JSON.stringify(doc));
    expect(applyUnitLookToDoc(doc, { ...look, short: "T2" })).toEqual({ ...(doc as object), short: "T2" });
    const bare = applyUnitLookToDoc(doc, { ...look, model: "", weapons: {}, doll: null }) as Record<string, JsonValue>;
    expect(Object.keys(bare)).toEqual(["label", "livery", "units", "short", "size_cm", "sprites"]);
  });
});

describe("the picture module's check of a look beside its units", () => {
  const crates = new URL("../../../../crates/", import.meta.url);
  const json = (path: string) => JSON.parse(readFileSync(new URL(path, crates), "utf8")) as JsonValue;
  const files = (dir: string) => readdirSync(new URL(dir, crates)).filter((n) => n.endsWith(".json"));
  const units = files("tacsim/content/units/").map((name) => {
    const doc = json(`tacsim/content/units/${name}`);
    const { unitId, def } = unitEntryOf(doc)!;
    return unitCatalogRow("", name, unitId, def as JsonValue)!;
  });
  let module: PixelModule;
  beforeAll(async () => {
    const wasm = readFileSync(new URL("../pixel/mush_pixel.wasm", import.meta.url));
    module = new PixelModule((await WebAssembly.instantiate(wasm, {})).instance);
  });
  const check = (look: JsonValue) => checkLookAgainstUnits(look, units, (l, rules) => module.checkLook(l, rules));

  it("takes every shipped look, also one that draws many units", () => {
    for (const name of files("mush-pixel/looks/")) {
      expect(check(json(`mush-pixel/looks/${name}`)).refusals, name).toEqual([]);
    }
  });

  it("names a facet that a section lacks, a gun that no unit has, and a size far from the model's", () => {
    const tank = json("mush-pixel/looks/tracked_tank.json") as Record<string, any>;
    const glyph = Object.keys(tank.doll.legend)[0]!;
    tank.doll.legend[glyph].facet = "belly";
    tank.weapons.railgun = "RG";
    tank.size_cm = [700, 900];
    const { refusals } = check(tank as JsonValue);
    expect(refusals).toContain("Tracked tank: weapon railgun is fitted to none of its units");
    expect(refusals.filter((r) => r.includes("cm tall"))).toHaveLength(1);
    // The laser is on one of the units, so it is no fault; the facet is one for each unit.
    expect(refusals.some((r) => r.includes("weapon laser"))).toBe(false);
    expect(refusals.filter((r) => r.includes("has no facet belly"))).toHaveLength(tank.units.length);
  });

  it("says nothing of a unit that the catalog does not list", () => {
    expect(check({ units: ["tacsim.unit.nobody"], label: "x", short: "x", size_cm: [1, 1] })).toEqual({ refusals: [], notes: [] });
  });
});
