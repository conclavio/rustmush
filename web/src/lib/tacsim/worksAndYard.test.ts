import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";

import {
  analyzeRefiningMargins,
  bayPartsNeeded,
  buildBayRefitPartsPlan,
  buildCargoDensityCubeOutOptimizer,
  buildCargoLiquidationPlan,
  buildDrayPBayPairingPlanner,
  buildGroundMunitionsRefitAdvisor,
  buildGroundWeaponMountCraftAdvisor,
  buildHeavyRecoveryFleetAdvisor,
  buildHullSelfSmeltAdvisor,
  buildMiningYieldAdvisor,
  buildMunitionsRestockPlan,
  buildModuleCraftVsBuyAdvisor,
  buildOrbitalClusterMiningPlanner,
  buildOreHaulPipelinePlan,
  buildOuterSystemBodiesAtlas,
  buildPowerPlantWorksAdvisor,
  buildRecipeProcurementPlan,
  buildRefitPlantAndCoreBudgetAdvisor,
  buildRelayManufacturingAdvisor,
  buildRelayServiceTariffAdvisor,
  buildRigLeaseVsBuildAdvisor,
  buildSalvagePortfolioAdvisor,
  buildSensorEwRefitAdvisor,
  buildShipInteriorAndStowageAtlas,
  buildShipyardHullCommissionScheduler,
  buildSpaceCombatMountAndScreenPlanner,
  buildSpaceOrdnanceReadinessAdvisor,
  buildSpaceOrdnanceWorksEstimator,
  buildSpaceRcsAndMagazineAtlas,
  buildTwoStageRelayChainPlanner,
  buildVendorOreIntakeSaturationAdvisor,
  buildWorkshopThroughputOptimizer,
  parseSalvageDeskLines,
  shipUnitKey,
  SHIPPED_REFIT_PARTS,
  YARD_RECIPES,
} from "./economy";
import { bayJob, bayOf } from "../fixtures/heldFeeds";
import { BEFORE_WORKS_FEE, BULK_MATERIALS_ONLY } from "./tradePlans";

/** The server's own source, so a sentence that changes there fails here. */
const rust = (path: string) => readFileSync(resolve(process.cwd(), "../crates", path), "utf8");
const one = (source: string, pattern: RegExp): string => {
  const found = pattern.exec(source)?.[1];
  if (!found) throw new Error(`the server no longer says ${pattern}`);
  return found;
};

/** The shipped packs' entries of one kind, by id. */
const entries = (path: string) => (JSON.parse(rust(path)) as { entries: Record<string, { kind: string; def: any }> }).entries;

describe("the player's ship on the cards (B-062)", () => {
  // The class words that `class_word` in `port/ship.rs` sends beside the unit id.
  const ship = rust("tacsim/src/port/ship.rs");
  const word = (name: string) => one(ship, new RegExp(`const ${name}: &str = "([^"]+)"`));
  const drayP = { hullClass: word("HULL_CLASS_PROSPECTOR"), hullUnit: "tacsim.unit.dray_p" };

  it("knows a Dray-P by her unit id on every card", () => {
    expect(drayP.hullClass).toBe("Dray-P");
    expect(shipUnitKey(drayP)).toBe("dray_p");
    expect(shipUnitKey({ hullClass: drayP.hullClass })).toBe("dray_p");
    expect(shipUnitKey({ hullClass: word("HULL_CLASS"), hullUnit: "tacsim.unit.dray" })).toBe("dray");
    expect(shipUnitKey(null)).toBe("");
    expect(buildDrayPBayPairingPlanner(drayP)).toMatchObject({ isDrayP: true, status: "bay_equipped" });
    expect(buildShipInteriorAndStowageAtlas(drayP).activeEntry).toMatchObject({ hullId: "dray_p", cargoMassT: 86 });
    expect(buildSpaceRcsAndMagazineAtlas(drayP).activeEntry).toMatchObject({ fitId: "dray_p", transMmpsPerFrame: 32 });
    expect(buildSpaceOrdnanceReadinessAdvisor(drayP).fitId).toBe("dray_p");
    expect(buildOrbitalClusterMiningPlanner(drayP).isProspectorHull).toBe(true);
    expect(buildCargoDensityCubeOutOptimizer(drayP).holdCapTonnes).toBe(86);
    for (const card of [buildSpaceCombatMountAndScreenPlanner(drayP)])
      expect(card.activeHullClass).toBe("dray_p");
    expect(buildOuterSystemBodiesAtlas(drayP).hullClass).toBe("dray_p");
  });
});

describe("the refit planner (B-067)", () => {
  it("asks for the part that the workshop names for a slot, and says which slot has no name", () => {
    const slot = (name: string, good: string | null) => ({ component: name, part: good && { good } });
    const bay = bayOf(
      { components: [slot("autocannon", "tacsim.part.weapon.autocannon_30"), slot("machine_gun", "tacsim.part.weapon.mg_coax"), slot("power", null)] },
      bayJob("replace:autocannon", 400),
      bayJob("mend:machine_gun", 200),
      bayJob("replace:power", 400),
    );
    expect(bayPartsNeeded(bay)).toEqual({ slots: new Map([["tacsim.part.weapon.autocannon_30", "autocannon"]]), unnamed: ["power"] });
    expect(bayPartsNeeded(null)).toEqual({ slots: new Map(), unnamed: [] });
    const hold = { stowage: { cargoLines: [{ good: "tacsim.part.weapon.autocannon_30", qty: 1 }, { good: "tacsim.part.weapon.cannon_105", qty: 1 }] } };
    const needed = buildBayRefitPartsPlan(hold, bay).filter((row) => row.neededByCurrentBay);
    expect(needed.map((row) => [row.partId, row.matchingBaySlot, row.verdict])).toEqual([["tacsim.part.weapon.autocannon_30", "autocannon", "stowed"]]);
  });
});

describe("the fixed works and yard commands (B-064)", () => {
  it("name only recipes that a works or a yard has", () => {
    const has = { works: Object.keys(entries("tacsim/content/industry/recipes-v2.json")), yard: Object.keys(entries("tacsim/content/industry/hulls-v2.json")) };
    expect(has.yard).toContain("dray");
    for (const file of ["lib/tacsim/economy.ts", "lib/tacsim/economyLines.ts", "components/TacsimPortModals.svelte", "components/TacsimSceneDeck.svelte"]) {
      const source = readFileSync(resolve(process.cwd(), "src", file), "utf8");
      for (const [, front, recipe] of source.matchAll(/\+(works|yard)\/(?:quote|order) ([a-z][a-z0-9_]*)/g))
        expect(has[front as "works" | "yard"], `${file}: +${front} ${recipe}`).toContain(recipe);
    }
  });
});

describe("a price that only the server has", () => {
  const WORKS = rust("tacsim/src/port/works.rs");
  const ask = (goodId: string, unitPriceMinor: number, quantity = 400) => ({ goodId, unitPriceMinor, quantity, funded: true });
  /** A rich player at Stickney, where every works's product pays more than its inputs. */
  const rich = {
    venueId: "stickney",
    portName: "Stickney Yards",
    hullDocked: true,
    hullPort: "stickney",
    creditsMinor: 900_000_000,
    asks: [ask("structural_alloys", 40_000), ask("industrial_parts", 40_000), ask("metal_ore", 3_000), ask("carbon_ore", 5_000), ask("volatiles", 10_000), ask("ammo_he_105", 15_000)],
    bids: [ask("metals", 30_000), ask("metal_ore", 3_000), ask("structural_alloys", 45_000)],
    stowage: { cargoMaxKg: 100_000, cargoMaxL: 120_000, cargoLines: [{ good: "metal_ore", qty: 20 }, { good: "structural_alloys", qty: 5 }, { good: "industrial_parts", qty: 5 }] },
  };
  // No card may give a verdict that the fee, or the rest of a hull's bill, can turn.
  const VERDICT = /profit|sav(?:e|ing)s?\b|% off|afford|cheaper|\bROI\b|bargain|premium price|pays back|payback|break-even|\bfunded\b|frees|\+[\d,.]+k?cr/i;

  it("is in the server's quote: a works's fee, and a hull's parts beside her bulk goods", () => {
    expect(one(WORKS, /FEE_CLAUSE: &str = "([^"]+)"/)).toBe("; fee ");
    expect(WORKS).toContain("+yard/quote <recipe>                the bill (the hull's parts included), the days, the fee and the booking fee.");
  });

  it("is missing from each craft figure, which says so and gives no verdict (B-065)", () => {
    const cards = {
      throughput: buildWorkshopThroughputOptimizer(rich),
      modules: buildModuleCraftVsBuyAdvisor(rich),
      mounts: buildGroundWeaponMountCraftAdvisor(rich),
      plants: buildPowerPlantWorksAdvisor(rich),
      ordnance: buildSpaceOrdnanceWorksEstimator(rich),
      refitPlants: buildRefitPlantAndCoreBudgetAdvisor(rich),
      ammo: buildGroundMunitionsRefitAdvisor(rich),
      pods: buildSensorEwRefitAdvisor(rich),
      blanks: buildRelayManufacturingAdvisor(rich),
      relayChain: buildTwoStageRelayChainPlanner(rich),
      relayTariff: buildRelayServiceTariffAdvisor(rich),
      reload: buildSpaceOrdnanceReadinessAdvisor(rich),
      smelt: buildHullSelfSmeltAdvisor(rich),
    };
    for (const [name, card] of Object.entries(cards)) {
      expect(card.advisoryNote, name).toContain(BEFORE_WORKS_FEE);
      expect(`${card.statusLabel} ${card.advisoryNote}`, name).not.toMatch(VERDICT);
    }
    const intake = buildVendorOreIntakeSaturationAdvisor(rich).rows.find((row) => row.verdict === "refine_beats_bid");
    if (intake) expect(intake.verdictLabel).toContain(BEFORE_WORKS_FEE);
    expect(analyzeRefiningMargins(rich).find((row) => row.recipeId === "metals")?.verdict).toBe("ask_fee");
    expect(buildOreHaulPipelinePlan(rich).find((row) => row.id === "metal_ore_chain")?.bestStageLabel).toContain(BEFORE_WORKS_FEE);
    expect(buildMunitionsRestockPlan(rich).rows.find((row) => row.goodId === "ammo_he_105")?.verdictLabel).toBe("Quote Works Fee");
  });

  it("is no part of what a hold is worth (B-065)", () => {
    const cargo = buildCargoLiquidationPlan(rich).rows.find((row) => row.goodId === "metal_ore")!;
    expect(cargo).toMatchObject({ bestAction: "sell_local", bestValueMinor: 60_000, refinedValueMinor: 240_000 });
    const ore = buildMiningYieldAdvisor(rich).ores.find((row) => row.oreGood === "metal_ore")!;
    expect(ore.fullHoldRefinedValueMinor).toBeGreaterThan(ore.fullHoldRawValueMinor);
  });

  it("is missing from each hull figure, which says so and gives no verdict (B-073, B-074, B-086)", () => {
    const yard = buildShipyardHullCommissionScheduler(rich);
    const lease = buildRigLeaseVsBuildAdvisor(rich);
    const recovery = buildHeavyRecoveryFleetAdvisor(rich);
    for (const [name, card] of Object.entries({ yard, lease, recovery })) expect(card.advisoryNote, name).toContain(BULK_MATERIALS_ONLY);
    for (const card of [yard, lease]) expect(`${card.statusLabel} ${card.advisoryNote}`).not.toMatch(VERDICT);
    expect(recovery.statusLabel).toBe("Wrecker Lease Funded (36t Tow)");

    // The escort's bulk goods are all in the hold, and her bill still wants a part for each slot.
    const escort = buildRecipeProcurementPlan({ ...rich, stowage: { cargoLines: [{ good: "structural_alloys", qty: 5 }, { good: "industrial_parts", qty: 5 }] } }, "tv_escort")!;
    expect(escort).toMatchObject({ readinessPct: 100, isYard: true, leavesOut: BULK_MATERIALS_ONLY });
    expect(entries("tacsim/content/units/tv_escort.json")["tacsim.unit.tv_escort"]!.def.components.length).toBeGreaterThan(3);
    for (const recipe of YARD_RECIPES) expect(recipe.inputsSummary, recipe.id).toMatch(/^\d+ structural_alloys \+ \d+ industrial_parts$/);
    expect(buildRecipeProcurementPlan(rich, "metals")?.leavesOut).toBe(BEFORE_WORKS_FEE);

    const deals = buildSalvagePortfolioAdvisor(
      parseSalvageDeskLines([
        "Hulls for sale by the recovery houses:",
        "#950 Dray Freighter, restored by Ceres Recovery at Ceres: 150,000.00cr.",
        "#951 Escort Mk1, restored by Ceres Recovery at Ceres: 2,500.00cr.",
      ]),
      rich,
    ).forSaleDeals;
    expect(deals.map((deal) => [deal.hullRef, deal.estNewBuildMaterialMinor])).toEqual([["#951", 160_000], ["#950", 8_720_000]]);
    expect(JSON.stringify(deals)).not.toMatch(/verdict|bargain|premium|savings/i);
  });
});
