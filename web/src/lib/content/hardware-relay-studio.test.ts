import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import {
  analyzeGovernedHardware,
  analyzeGovernedHardwarePackReadiness,
  analyzeHardwareRecipe,
  analyzeRelayNetwork,
  auditCatalogRelayHardwareEcosystem,
  classifyRelayHardwarePackRole,
  hardenRelayRedundancy,
  healGovernedHardwarePack,
  isRelayHardwareEcosystemPackDoc,
  mutateDieChainLine,
  repairGovernedHardware,
  updateHardwareClassTuple,
  type RelayHardwareEcosystemPackInput,
} from "./hardware-relay-studio";
import type { JsonValue } from "../proto";
import type { GoodCatalogEntry } from "./store";

const SAMPLE_GOODS: GoodCatalogEntry[] = [
  { id: "instrument_boards", label: "Instrument Boards", family: null, class: "manufactured", ledger_unit: "unit", quote_unit: "unit", stowage: "stow.general", measures: {}, reference_major: 500 },
  { id: "refined_alloy", label: "Refined Alloy", family: null, class: "manufactured", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: {}, reference_major: 200 },
  { id: "strategic_ore", label: "Strategic Ore", family: null, class: "raw", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: {}, reference_major: 200 },
];

describe("hardware-relay-studio", () => {
  it("computes governed hardware tier margins, monthly caps, die-chain edits, and recipe scaling", () => {
    const doc = {
      entries: {
        "tacsim.hardware.catalogue": {
          kind: "hardware_catalogue",
          def: {
            tank: "tacsim.unit.line_tank",
            scale: 2,
            tank_minor: 10_000_000,
            core_minor: [300_000, 800_000, 2_500_000],
            integration_permille: 100,
            fitting_minor: 10_000,
            ungovern_minor: 10_000,
            monthly_dies: [64, 16, 4],
            die_chain: [
              [{ good: "instrument_boards", units: 1 }, { good: "strategic_ore", units: 1 }],
              [{ good: "instrument_boards", units: 2 }, { good: "strategic_ore", units: 1 }],
              [{ good: "instrument_boards", units: 4 }, { good: "strategic_ore", units: 2 }],
            ],
          },
        },
        core_integrate: {
          kind: "hardware_recipe",
          def: { label: "Certified integration", process: "integrate", work_units: [24, 48, 96] },
        },
      },
    };

    const report = analyzeGovernedHardware(doc.entries["tacsim.hardware.catalogue"].def, SAMPLE_GOODS);
    expect(report.tankPriceCr).toBe(100_000);
    expect(report.tiers[0]!.corePriceCr).toBe(3000);
    expect(report.tiers[0]!.materialCostCr).toBe(700);
    expect(report.tiers[0]!.grossMarginCr).toBe(2300);
    expect(report.tiers[2]!.monthlyCapValueCr).toBe(100_000);
    expect(report.warnings).toEqual([]);

    const bumped = updateHardwareClassTuple(doc, "tacsim.hardware.catalogue", "monthly_dies", 2, 8);
    const updatedDef = (bumped as typeof doc).entries["tacsim.hardware.catalogue"].def;
    expect(updatedDef.monthly_dies[2]).toBe(8);

    const addedChain = mutateDieChainLine(bumped, "tacsim.hardware.catalogue", 0, {
      type: "add",
      good: "refined_alloy",
      units: 3,
    });
    const chainReport = analyzeGovernedHardware(
      (addedChain as typeof doc).entries["tacsim.hardware.catalogue"].def,
      SAMPLE_GOODS,
    );
    expect(chainReport.tiers[0]!.dieChain.length).toBe(3);
    expect(chainReport.tiers[0]!.materialCostCr).toBe(1300);
    // Rejects duplicate good and disallowed tacsim.electronics (B-121)
    expect(
      mutateDieChainLine(addedChain, "tacsim.hardware.catalogue", 0, {
        type: "add",
        good: "strategic_ore",
        units: 1,
      }),
    ).toBe(addedChain);
    expect(
      mutateDieChainLine(addedChain, "tacsim.hardware.catalogue", 0, {
        type: "add",
        good: "tacsim.electronics",
        units: 1,
      }),
    ).toBe(addedChain);

    const recReport = analyzeHardwareRecipe(doc.entries.core_integrate.def);
    expect(recReport.scaleClass2).toBe(2);
    expect(recReport.scaleClass3).toBe(4);
    expect(recReport.warnings).toEqual([]);
  });

  it("lays out relay network topology, sums room coverage & bandwidth, and flags hub single-point-of-failure", () => {
    const relayDef = {
      operator_name: "Malapert Exchange",
      nodes: {
        malapert: {
          label: "Malapert Hub",
          place: { pack: "neighborhood.malapert_exchange", entry: "room.relay" },
          coverage: [
            { pack: "neighborhood.aitken_highport", entry: "room.l01" },
            { pack: "neighborhood.aitken_highport", entry: "room.l02" },
          ],
        },
        ceres: {
          label: "Ceres Endpoint",
          place: { pack: "neighborhood.ceres_freeport", entry: "room.c15" },
          coverage: [{ pack: "neighborhood.ceres_freeport", entry: "room.c01" }],
        },
        phobos: {
          label: "Phobos Endpoint",
          place: { pack: "neighborhood.phobos_exchange", entry: "room.relay" },
          coverage: [{ pack: "neighborhood.phobos_exchange", entry: "room.relay" }],
        },
      },
      pairs: {
        luna_ceres: {
          capacity_units_per_ic_second: 8,
          class_policy: "exchange",
          halves: [{ id: "a", node: "malapert" }, { id: "b", node: "ceres" }],
        },
        luna_phobos: {
          capacity_units_per_ic_second: 6,
          class_policy: "priority",
          halves: [{ id: "c", node: "malapert" }, { id: "d", node: "phobos" }],
        },
      },
    };

    const report = analyzeRelayNetwork(relayDef);
    expect(report.totalBandwidth).toBe(14);
    expect(report.totalCoveredRooms).toBe(4);
    expect(report.distinctStations).toBe(4);
    expect(report.singlePointOfFailureNode).toBe("malapert");
    expect(report.nodes.find((n) => n.id === "malapert")?.isHub).toBe(true);
    expect(report.warnings.some((w) => w.includes("single point of failure"))).toBe(true);
  });

  it("repairs inverted governed hardware quotas/margins/duplicates and detects relay self-loops and multi-node articulation SPOFs", () => {
    const brokenHw = {
      entries: {
        "tacsim.hardware.catalogue": {
          kind: "hardware_catalogue",
          def: {
            scale: 2,
            tank_minor: 10_000_000,
            core_minor: [50_000, 40_000, 30_000],
            integration_permille: 1500,
            monthly_dies: [0, 8, 16],
            die_chain: [
              [{ good: "instrument_boards", units: 1 }, { good: "instrument_boards", units: 1 }],
              [{ good: "instrument_boards", units: 2 }],
              [{ good: "instrument_boards", units: 4 }],
            ],
          },
        },
        core_refit: {
          kind: "hardware_recipe",
          def: { label: "Refit", process: "refit", work_units: [4, 2, 0] },
        },
      },
    };
    const badCat = analyzeGovernedHardware(brokenHw.entries["tacsim.hardware.catalogue"].def, SAMPLE_GOODS);
    expect(badCat.warnings.length).toBeGreaterThanOrEqual(4);

    const { doc: fixedCat, fixedCount: c1 } = repairGovernedHardware(brokenHw, "tacsim.hardware.catalogue", SAMPLE_GOODS);
    expect(c1).toBeGreaterThanOrEqual(4);
    const postCat = analyzeGovernedHardware(
      (fixedCat as typeof brokenHw).entries["tacsim.hardware.catalogue"].def,
      SAMPLE_GOODS,
    );
    expect(postCat.warnings).toEqual([]);

    const { doc: fixedRec, fixedCount: c2 } = repairGovernedHardware(fixedCat, "core_refit", SAMPLE_GOODS);
    expect(c2).toBe(1);
    const postRec = analyzeHardwareRecipe((fixedRec as typeof brokenHw).entries.core_refit.def);
    expect(postRec.warnings).toEqual([]);

    // Chain A - B - C - D has TWO articulation points (B and C), plus a self-loop pair
    const chainRelay = {
      operator_name: "Chain Net",
      nodes: {
        a: { label: "A", coverage: [] },
        b: { label: "B", coverage: [] },
        c: { label: "C", coverage: [] },
        d: { label: "D", coverage: [] },
      },
      pairs: {
        ab: { capacity_units_per_ic_second: 4, halves: [{ node: "a" }, { node: "b" }] },
        bc: { capacity_units_per_ic_second: 4, halves: [{ node: "b" }, { node: "c" }] },
        cd: { capacity_units_per_ic_second: 4, halves: [{ node: "c" }, { node: "d" }] },
        self_a: { capacity_units_per_ic_second: 4, halves: [{ node: "a" }, { node: "a" }] },
      },
    };
    const chainRep = analyzeRelayNetwork(chainRelay);
    expect(chainRep.articulationNodes).toEqual(["b", "c"]);
    expect(chainRep.warnings.some((w) => w.includes("loops node"))).toBe(true);
    expect(chainRep.nodes.find((n) => n.id === "a")?.degree).toBe(1);
    // Self-loop pair must NOT inflate active totalBandwidth (only ab+bc+cd = 12)
    expect(chainRep.totalBandwidth).toBe(12);
  });

  it("flags negative hardware fees, zero tank_minor, and invalid die-chain lines and repairs them", () => {
    const doc = {
      entries: {
        "tacsim.hardware.catalogue": {
          kind: "hardware_catalogue",
          def: {
            scale: 2,
            tank_minor: 0,
            fitting_minor: -500,
            ungovern_minor: -100,
            core_minor: [300_000, 800_000, 2_500_000],
            integration_permille: 100,
            monthly_dies: [64, 16, 4],
            die_chain: [
              [{ good: "instrument_boards", units: 0 }, { good: "", units: 2 }],
            ],
          },
        },
      },
    };
    const before = analyzeGovernedHardware(doc.entries["tacsim.hardware.catalogue"].def, SAMPLE_GOODS);
    expect(before.warnings.some((w) => w.includes("tank_minor"))).toBe(true);
    expect(before.warnings.some((w) => w.includes("negative"))).toBe(true);
    expect(before.warnings.some((w) => w.includes("non-positive units"))).toBe(true);

    const { doc: repaired, fixedCount } = repairGovernedHardware(doc, "tacsim.hardware.catalogue", SAMPLE_GOODS);
    expect(fixedCount).toBeGreaterThanOrEqual(4);
    const after = analyzeGovernedHardware(
      (repaired as typeof doc).entries["tacsim.hardware.catalogue"].def,
      SAMPLE_GOODS,
    );
    expect(after.warnings).toEqual([]);
    expect(after.tankPriceCr).toBe(100_000);
  });

  it("handles non-numeric die-chain units without NaN corruption and avoids duplicate-link degree inflation", () => {
    const malformedHw = {
      entries: {
        "tacsim.hardware.catalogue": {
          kind: "hardware_catalogue",
          def: {
            scale: 2,
            tank_minor: 10_000_000,
            core_minor: [300_000, 800_000, 2_500_000],
            integration_permille: "bad" as unknown as number,
            monthly_dies: [64, 16, 4],
            die_chain: [[{ good: "instrument_boards", units: "not_a_number" as unknown as number }], [], []],
          },
        },
      },
    };
    const repaired = repairGovernedHardware(malformedHw, "tacsim.hardware.catalogue", SAMPLE_GOODS);
    expect(repaired.fixedCount).toBeGreaterThanOrEqual(2);
    const rep = analyzeGovernedHardware(
      (repaired.doc as typeof malformedHw).entries["tacsim.hardware.catalogue"].def,
      SAMPLE_GOODS,
    );
    expect(rep.integrationPermille).toBe(100);
    expect(rep.tiers[0]?.dieChain[0]?.units).toBe(1);
    expect(Number.isFinite(rep.tiers[0]!.materialCostCr)).toBe(true);

    const dupRelay = {
      operator_name: "Dup Pair Net",
      nodes: { a: { label: "A", coverage: [] }, b: { label: "B", coverage: [] } },
      pairs: {
        p1: { capacity_units_per_ic_second: 5, halves: [{ node: "a" }, { node: "b" }] },
        p2: { capacity_units_per_ic_second: 7, halves: [{ node: "b" }, { node: "a" }] },
      },
    };
    const dupRep = analyzeRelayNetwork(dupRelay);
    expect(dupRep.nodes.find((n) => n.id === "a")?.degree).toBe(1);
    expect(dupRep.nodes.find((n) => n.id === "a")?.isHub).toBe(false);
    expect(dupRep.totalBandwidth).toBe(12);
    expect(dupRep.warnings.some((w) => w.includes("duplicates existing link"))).toBe(true);
  });

  it("enforces CorePrices 1..999 permille, HardwareRecipe 1..167 work_units, and RelayNetwork loader bounds", () => {
    const hw0 = analyzeGovernedHardware(
      {
        scale: 2,
        tank_minor: 10_000_000,
        fitting_minor: 10_000,
        ungovern_minor: 10_000,
        core_minor: [300_000, 800_000, 2_500_000],
        integration_permille: 0,
        monthly_dies: [64, 16, 4],
        die_chain: [[], [], []],
      },
      SAMPLE_GOODS,
    );
    expect(hw0.warnings.some((w) => w.includes("1..999"))).toBe(true);

    const recOver = analyzeHardwareRecipe({
      label: "Weekly overflow",
      process: "integrate",
      work_units: [24, 48, 200],
    });
    expect(recOver.warnings.some((w) => w.includes("167"))).toBe(true);

    const relayOver = analyzeRelayNetwork({
      operator_name: "Test",
      nodes: { a: { label: "A", coverage: [] }, b: { label: "B", coverage: [] } },
      pairs: {
        p1: {
          capacity_units_per_ic_second: 2_000_000,
          halves: [
            { id: "dup_half", node: "a" },
            { id: "dup_half", node: "b" },
          ],
        },
      },
    });
    expect(relayOver.warnings.some((w) => w.includes("reuses half identity"))).toBe(true);
    expect(relayOver.warnings.some((w) => w.includes("1000000"))).toBe(true);
  });

  it("scores shipped governed_hardware.json 100% Grade A and heals empty/duplicate packs in 1 click", () => {
    const hwPath = path.resolve(
      process.cwd(),
      "..",
      "crates",
      "tacsim",
      "content",
      "hardware",
      "governed_hardware.json",
    );
    const goodsPath = path.resolve(
      process.cwd(),
      "..",
      "crates",
      "tacsim",
      "content",
      "market",
      "goods.json",
    );
    const shippedHw = JSON.parse(readFileSync(hwPath, "utf8"));
    const shippedGoodsRaw = JSON.parse(readFileSync(goodsPath, "utf8")) as {
      goods: GoodCatalogEntry[];
    };
    const shippedReady = analyzeGovernedHardwarePackReadiness(shippedHw, shippedGoodsRaw.goods);
    expect(shippedReady.readinessScore).toBe(100);
    expect(shippedReady.grade).toBe("A");
    expect(shippedReady.readyForRelease).toBe(true);
    expect(shippedReady.autoFixableCount).toBe(0);
    expect(shippedReady.coveredProcesses).toEqual(["integrate", "refit", "ungovern"]);
    expect(healGovernedHardwarePack(shippedHw, shippedGoodsRaw.goods).changed).toBe(false);

    // Empty pack synthesizes Concord Standard catalogue + all 3 governance recipes
    const emptyDoc = {
      manifest: { id: "tacsim.pack.governed_hardware", version: 1, kind: "rules_definition" },
      entries: {},
    };
    const healedEmpty = healGovernedHardwarePack(emptyDoc, SAMPLE_GOODS);
    expect(healedEmpty.synthesizedCatalogue).toBe(1);
    expect(healedEmpty.synthesizedRecipes).toBe(3);
    expect(healedEmpty.afterReadiness.readinessScore).toBe(100);
    expect(healedEmpty.afterReadiness.grade).toBe("A");
    expect(healedEmpty.afterReadiness.readyForRelease).toBe(true);
    expect(healGovernedHardwarePack(healedEmpty.doc, SAMPLE_GOODS).changed).toBe(false);
  });

  it("cross-audits all shipped relay, service, manufacture, hardware, and 8 station packs (and hits 100% after redundancy hardening)", () => {
    const contentRoot = path.resolve(process.cwd(), "..", "crates", "tacsim", "content");
    const loadDoc = (rel: string): JsonValue =>
      JSON.parse(readFileSync(path.join(contentRoot, rel), "utf8")) as JsonValue;

    const goodsRaw = loadDoc("market/goods.json") as unknown as { goods: GoodCatalogEntry[] };
    const relPaths = [
      "relays/luna_ceres.json",
      "relays/luna_ceres-v1.json",
      "relays/service-v1.json",
      "relays/manufacture-v1.json",
      "hardware/governed_hardware.json",
      "atlas/neighborhood.aitken_highport.json",
      "atlas/neighborhood.ceres_freeport.json",
      "atlas/neighborhood.malapert_exchange.json",
      "atlas/neighborhood.phobos_exchange.json",
      "atlas/neighborhood.kirkwood_depot.json",
      "atlas/neighborhood.mercury_relay.json",
      "atlas/neighborhood.stickney_yards.json",
      "atlas/neighborhood.voltaire_anchorage.json",
    ];
    const inputs: RelayHardwareEcosystemPackInput[] = relPaths.map((rel) => ({
      packId: rel,
      doc: loadDoc(rel),
    }));

    expect(classifyRelayHardwarePackRole(inputs[0]?.doc)).toBe("relay_network");
    expect(classifyRelayHardwarePackRole(inputs[2]?.doc)).toBe("relay_service");
    expect(classifyRelayHardwarePackRole(inputs[3]?.doc)).toBe("relay_manufacture");
    expect(classifyRelayHardwarePackRole(inputs[4]?.doc)).toBe("governed_hardware");
    expect(isRelayHardwareEcosystemPackDoc(inputs[5]?.doc)).toBe(false);
    expect(isRelayHardwareEcosystemPackDoc(null)).toBe(false);

    const report = auditCatalogRelayHardwareEcosystem(inputs, goodsRaw.goods);
    expect(report.totalEcosystemPacks).toBe(5);
    expect(report.activePackCount).toBe(4);
    expect(report.historicalSnapshotCount).toBe(1);
    expect(report.readyPackCount).toBe(5);
    expect(report.activeRelayNodeCount).toBe(5);
    expect(report.activeRelayPairCount).toBe(4);
    expect(report.activeTotalBandwidth).toBe(32);
    expect(report.distinctStationsCovered).toBe(8);
    expect(report.verifiedStationRoomRefs).toBe(62);
    expect(report.brokenStationRoomRefs).toBe(0);
    expect(report.billingGovernmentCount).toBe(4);
    expect(report.relayManufactureProducts).toEqual(["relay_blank", "relay_pair"]);
    expect(report.totalMonthlyHardwareDies).toBe(84);
    expect(report.errorCount).toBe(0);
    expect(report.warningCount).toBe(1);
    expect(report.findings.map((f) => f.code)).toEqual(["RELAY_NETWORK_SPOF"]);
    expect(report.ecosystemScore).toBe(95);
    expect(report.grade).toBe("A");
    expect(report.markdownReport).toContain("## Multi-Pack Relay Infrastructure & Governed Hardware Ecosystem Matrix");

    // Hardening the live relay topology ring eliminates the hub SPOF and reaches 100% Grade A (0e/0w)
    const hardenedLuna = JSON.parse(JSON.stringify(inputs[0]?.doc)) as Record<string, Record<string, Record<string, unknown>>>;
    const netEntry = hardenedLuna.entries?.network;
    if (netEntry?.def && typeof netEntry.def === "object") {
      netEntry.def = hardenRelayRedundancy(netEntry.def as Record<string, unknown>).def;
    }
    const hardenedInputs: RelayHardwareEcosystemPackInput[] = [
      { packId: "relays/luna_ceres.json", doc: hardenedLuna as unknown as JsonValue },
      ...inputs.slice(1),
    ];
    const hardenedReport = auditCatalogRelayHardwareEcosystem(hardenedInputs, goodsRaw.goods);
    expect(hardenedReport.errorCount).toBe(0);
    expect(hardenedReport.warningCount).toBe(0);
    expect(hardenedReport.ecosystemScore).toBe(100);
    expect(hardenedReport.grade).toBe("A");

    // Empty ecosystem guard
    const emptyReport = auditCatalogRelayHardwareEcosystem([], goodsRaw.goods);
    expect(emptyReport.totalEcosystemPacks).toBe(0);
    expect(emptyReport.ecosystemScore).toBe(0);
    expect(emptyReport.grade).toBe("F");
    expect(emptyReport.findings.map((f) => f.code)).toEqual(["EMPTY_INFRASTRUCTURE_ECOSYSTEM"]);
  });
});
