// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import CorridorStudio from "./CorridorStudio.svelte";
import { emptyCatalog } from "$lib/content/store";

describe("CorridorStudio.svelte visuals", () => {
  it("renders Solar Corridor Orbital Map SVG, switches to Trade Arbitrage Matrix, and renders Claim Block Heatmap", async () => {
    const catalog = emptyCatalog();
    catalog.goods = [
      {
        id: "metals",
        label: "Metal concentrate",
        family: "metals",
        class: "commodity",
        ledger_unit: "t",
        quote_unit: "t",
        stowage: "stow.bulk",
        measures: { "si.mass_kg": 1000, "si.volume_l": 400 },
        reference_major: 120,
      },
    ];
    const laneDoc = {
      manifest: { id: "tacsim.lane.ceres_phobos", version: 55 },
      entries: {
        ceres_port: {
          kind: "port",
          def: {
            location: "ceres_freeport",
            venue: "ceres",
            vendors: [{ org: "org.ex", asks: [{ good: "metals", price_major: 100 }], bids: [] }],
          },
        },
        stickney_port: {
          kind: "port",
          def: {
            location: "stickney_yards",
            venue: "stickney",
            vendors: [{ org: "org.yd", asks: [], bids: [{ good: "metals", price_major: 180, intake: 100 }] }],
          },
        },
        commons_port: {
          kind: "port",
          def: {
            location: "freeport_commons",
            venue: "commons",
            site: {
              name: "Freeport Commons",
              tenure: { default: "commons" },
              blocks: { A: { worked_permille: 400 } },
            },
          },
        },
        ceres_stickney: {
          kind: "route",
          def: {
            from: "ceres_freeport",
            to: "stickney_yards",
            legs: [{ to: "stickney_yards", base_s: 864000 }],
          },
        },
      },
    };

    render(CorridorStudio, {
      documentJson: laneDoc,
      catalog,
      onChange: vi.fn(),
    });

    expect(screen.getByLabelText("Solar corridor orbital port and route map")).toBeTruthy();

    await fireEvent.click(screen.getByRole("button", { name: /Trade Arbitrage/i }));
    expect(screen.getByLabelText("Cross-port trade arbitrage matrix")).toBeTruthy();
    expect(screen.getByText(/\+8,000 cr/i)).toBeTruthy();

    // Jump to mining site port to inspect 4x4 claim block heatmap
    await fireEvent.click(screen.getByRole("button", { name: /commons/i }));
    expect(screen.getByLabelText("Mining site claim blocks heatmap")).toBeTruthy();
  });
});
