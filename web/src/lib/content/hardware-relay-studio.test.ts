import { describe, expect, it } from "vitest";
import {
  analyzeGovernedHardware,
  analyzeHardwareRecipe,
  analyzeRelayNetwork,
  mutateDieChainLine,
  updateHardwareClassTuple,
} from "./hardware-relay-studio";
import type { GoodCatalogEntry } from "./store";

const SAMPLE_GOODS: GoodCatalogEntry[] = [
  { id: "instrument_boards", label: "Instrument Boards", family: null, class: "manufactured", ledger_unit: "unit", quote_unit: "unit", stowage: "stow.general", measures: {}, reference_major: 500 },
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
      good: "strategic_ore",
      units: 3,
    });
    const chainReport = analyzeGovernedHardware(
      (addedChain as typeof doc).entries["tacsim.hardware.catalogue"].def,
      SAMPLE_GOODS,
    );
    expect(chainReport.tiers[0]!.dieChain.length).toBe(3);
    expect(chainReport.tiers[0]!.materialCostCr).toBe(1300);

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
          halves: [{ id: "a", node: "malapert" }, { id: "b", node: "phobos" }],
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
});
