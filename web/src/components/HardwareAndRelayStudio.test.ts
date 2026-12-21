// @vitest-environment jsdom
import { describe, expect, it } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import CatalogStudio from "./CatalogStudio.svelte";
import CorridorStudio from "./CorridorStudio.svelte";
import { emptyCatalog } from "$lib/content/store";
import type { JsonValue } from "$lib/proto";
import type { StagedWorkspaceFile } from "$lib/content/workspace-pr";

describe("Hardware Governance & Entanglement Relay Studios", () => {
  it("renders governed hardware class economics and allows adding die-chain materials", async () => {
    const catalog = emptyCatalog();
    catalog.goods = [
      { id: "instrument_boards", label: "Instrument Boards", family: null, class: "manufactured", ledger_unit: "unit", quote_unit: "unit", stowage: "stow.general", measures: {}, reference_major: 500 },
      { id: "strategic_ore", label: "Strategic Ore", family: null, class: "raw", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: {}, reference_major: 200 },
    ];
    let latestDoc: JsonValue = {
      manifest: { id: "tacsim.pack.governed_hardware", version: 1, kind: "rules_definition" },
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
              [{ good: "instrument_boards", units: 1 }],
              [{ good: "instrument_boards", units: 2 }],
              [{ good: "instrument_boards", units: 4 }],
            ],
          },
        },
        core_integrate: {
          kind: "hardware_recipe",
          def: { label: "Certified integration", process: "integrate", work_units: [24, 48, 96] },
        },
      },
    };

    render(CatalogStudio, {
      props: {
        documentJson: latestDoc,
        catalog,
        onChange: (next: JsonValue) => {
          latestDoc = next;
        },
      },
    });

    expect(screen.getByText(/Governed Core Class Economics/i)).toBeTruthy();
    expect(screen.getByText("Class I")).toBeTruthy();
    expect(screen.getByText("Class III")).toBeTruthy();

    const addButtons = screen.getAllByRole("button", { name: "Add Material" });
    await fireEvent.click(addButtons[0]!);
    const updatedEntries = (latestDoc as Record<string, Record<string, Record<string, Record<string, unknown>>>>).entries!;
    const chain0 = (updatedEntries["tacsim.hardware.catalogue"]!.def!.die_chain as unknown[][])[0]!;
    expect(chain0.length).toBe(2);
  });

  it("renders entanglement relay topology SVG and hub warning in CorridorStudio", () => {
    const relayDoc: JsonValue = {
      manifest: { id: "tacsim.relay.luna_ceres", version: 46, kind: "campaign_seed" },
      entries: {
        network: {
          kind: "relay_network",
          def: {
            operator_name: "Malapert Exchange",
            nodes: {
              malapert: {
                label: "Malapert Hub",
                place: { pack: "neighborhood.malapert_exchange", entry: "room.relay" },
                coverage: [{ pack: "neighborhood.aitken_highport", entry: "room.l01" }],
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
                capacity_units_per_ic_second: 8,
                class_policy: "exchange",
                halves: [{ id: "a", node: "malapert" }, { id: "b", node: "phobos" }],
              },
            },
          },
        },
      },
    };

    render(CorridorStudio, {
      props: {
        documentJson: relayDoc,
        catalog: emptyCatalog(),
        onChange: () => {},
      },
    });

    expect(screen.getByLabelText("Entanglement relay network topology")).toBeTruthy();
    expect(screen.getByText(/Total Capacity: 16 u\/s/i)).toBeTruthy();
    expect(screen.getByText(/single point of failure/i)).toBeTruthy();
  });

  it("displays Governed Hardware Readiness scorecard and heals missing governance recipes in 1 click", async () => {
    const catalog = emptyCatalog();
    catalog.goods = [
      { id: "instrument_boards", label: "Instrument Boards", family: null, class: "manufactured", ledger_unit: "unit", quote_unit: "unit", stowage: "stow.general", measures: {}, reference_major: 500 },
      { id: "strategic_ore", label: "Strategic Ore", family: null, class: "raw", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: {}, reference_major: 200 },
    ];
    let latestDoc: JsonValue = {
      manifest: { id: "tacsim.pack.governed_hardware", version: 1, kind: "rules_definition" },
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
              [{ good: "instrument_boards", units: 1 }],
              [{ good: "instrument_boards", units: 2 }],
              [{ good: "instrument_boards", units: 4 }],
            ],
          },
        },
        core_integrate: {
          kind: "hardware_recipe",
          def: { label: "Certified integration", process: "integrate", work_units: [24, 48, 96] },
        },
      },
    };

    const { getByTestId, queryByTestId, rerender } = render(CatalogStudio, {
      props: {
        documentJson: latestDoc,
        catalog,
        onChange: (next: JsonValue) => {
          latestDoc = next;
        },
      },
    });

    const barBefore = getByTestId("governed-hardware-readiness-bar");
    expect(barBefore.textContent).toContain("1/3 governance processes");
    await fireEvent.click(getByTestId("governed-hardware-heal-btn"));

    await rerender({
      documentJson: latestDoc,
      catalog,
      onChange: (next: JsonValue) => {
        latestDoc = next;
      },
    });
    const barAfter = getByTestId("governed-hardware-readiness-bar");
    expect(barAfter.textContent).toContain("Grade A (100%)");
    expect(barAfter.textContent).toContain("3/3 governance processes");
    expect(queryByTestId("governed-hardware-heal-btn")).toBeNull();
  });

  it("renders multi-pack relay & hardware ecosystem bar across CatalogStudio and CorridorStudio and copies Markdown", async () => {
    const catalog = emptyCatalog();
    catalog.goods = [
      { id: "instrument_boards", label: "Instrument Boards", family: null, class: "manufactured", ledger_unit: "unit", quote_unit: "unit", stowage: "stow.general", measures: {}, reference_major: 500 },
      { id: "strategic_ore", label: "Strategic Ore", family: null, class: "raw", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: {}, reference_major: 200 },
    ];
    const hwDoc: JsonValue = {
      manifest: { id: "tacsim.pack.governed_hardware", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.hardware.catalogue": {
          kind: "hardware_catalogue",
          def: {
            format: 1,
            instrument: "tacsim.credit",
            scale: 2,
            tank: "tacsim.unit.line_tank",
            tank_minor: 10_000_000,
            core_minor: [300_000, 800_000, 2_500_000],
            integration_permille: 100,
            fitting_minor: 10_000,
            ungovern_minor: 10_000,
            monthly_dies: [64, 16, 4],
            die_chain: [
              [{ good: "instrument_boards", units: 1 }],
              [{ good: "instrument_boards", units: 2 }],
              [{ good: "instrument_boards", units: 4 }],
            ],
          },
        },
        core_integrate: { kind: "hardware_recipe", def: { format: 1, label: "Integrate", process: "integrate", work_units: [24, 48, 96] } },
        core_refit: { kind: "hardware_recipe", def: { format: 1, label: "Refit", process: "refit", work_units: [1, 2, 4] } },
        core_ungovern: { kind: "hardware_recipe", def: { format: 1, label: "Ungovern", process: "ungovern", work_units: [1, 2, 4] } },
      },
    };
    const relayNetDoc: JsonValue = {
      manifest: { id: "tacsim.relay.demo", version: 1, kind: "campaign_seed" },
      entries: {
        network: {
          kind: "relay_network",
          def: {
            operator_name: "Demo Exchange",
            nodes: {
              malapert: { label: "Malapert", place: { pack: "neighborhood.malapert_exchange", entry: "room.relay" }, coverage: [] },
              ceres: { label: "Ceres", place: { pack: "neighborhood.ceres_freeport", entry: "room.c15_maintenance" }, coverage: [] },
            },
            pairs: {
              mc: {
                capacity_units_per_ic_second: 8,
                class_policy: "exchange",
                halves: [
                  { id: "mc.m", node: "malapert" },
                  { id: "mc.c", node: "ceres" },
                ],
              },
            },
          },
        },
      },
    };
    const stagedFiles: StagedWorkspaceFile[] = [
      {
        id: "tacsim.relay.demo",
        repoPath: "relays/demo.json",
        baselineDoc: null,
        currentDoc: relayNetDoc,
        checked: true,
        digest: "abc",
        refusals: [],
        cascade: false,
        latchedVersion: 1,
        preserveHistorical: false,
      },
    ];

    const catView = render(CatalogStudio, {
      props: {
        documentJson: hwDoc,
        catalog,
        stagedFiles,
        onChange: () => {},
      },
    });
    const catBar = catView.getByTestId("catalog-relay-hardware-ecosystem-bar");
    expect(catBar.textContent).toContain("Relay & Hardware Ecosystem");
    expect(catBar.textContent).toContain("2/2 packs");
    expect(catBar.textContent).toContain("84 dies/mo");
    await fireEvent.click(catView.getByTestId("copy-relay-hardware-ecosystem-md-btn"));
    expect(catView.getByTestId("relay-hardware-ecosystem-copy-note").textContent).toContain("Ecosystem Matrix (.md)");
    catView.unmount();

    const corView = render(CorridorStudio, {
      props: {
        documentJson: relayNetDoc,
        catalog,
        stagedFiles: [
          {
            id: "tacsim.pack.governed_hardware",
            repoPath: "hardware/governed_hardware.json",
            baselineDoc: null,
            currentDoc: hwDoc,
            checked: true,
            digest: "def",
            refusals: [],
            cascade: false,
            latchedVersion: 1,
            preserveHistorical: false,
          },
        ],
        onChange: () => {},
      },
    });
    const corBar = corView.getByTestId("catalog-relay-hardware-ecosystem-bar");
    expect(corBar.textContent).toContain("2/2 packs");
    expect(corBar.textContent).toContain("2 nodes / 1 pairs (8 u/s)");
  });
});
