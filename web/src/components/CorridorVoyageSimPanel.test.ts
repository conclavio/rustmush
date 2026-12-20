// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import type { JsonValue } from "$lib/proto";
import { emptyCatalog } from "$lib/content/store";
import CorridorStudio from "./CorridorStudio.svelte";

function makeTradeCorridorDoc(): JsonValue {
  return {
    manifest: { id: "tacsim.lane.ceres_phobos", version: 1 },
    entries: {
      ceres_port: {
        kind: "port",
        def: {
          venue: "Ceres Freeport",
          location: "ceres",
          vendors: [
            {
              asks: [
                { good: "metals", price_major: 200 },
                { good: "ice_ore", price_major: 40 },
                { good: "strategic_ore", price_major: 200 },
              ],
              bids: [],
            },
          ],
        },
      },
      stickney_port: {
        kind: "port",
        def: {
          venue: "Stickney Yards",
          location: "stickney",
          vendors: [
            {
              asks: [],
              bids: [
                { good: "metals", price_major: 260 },
                { good: "ice_ore", price_major: 95 },
                { good: "strategic_ore", price_major: 1500 },
              ],
            },
          ],
        },
      },
      "route.ceres_stickney": {
        kind: "route",
        def: { from: "ceres", to: "stickney", duration_days: 4, hazard: 2 },
      },
    },
  };
}

describe("CorridorStudio Freighter Voyage Simulator", () => {
  it("switches to Trade Arbitrage, displays voyage net profit after fuel/op cost, and switches hull preset", async () => {
    const { getAllByText, getByLabelText, getByRole, getByText } = render(CorridorStudio, {
      props: {
        documentJson: makeTradeCorridorDoc(),
        catalog: emptyCatalog(),
        onChange: vi.fn(),
      },
    });

    await fireEvent.click(getByRole("button", { name: /Trade Arbitrage/i }));
    expect(getByText(/Freighter Voyage Economics & Outlier Audit/i)).toBeTruthy();
    expect(getByText(/1 outlier\(s\)/i)).toBeTruthy();

    const hullSelect = getByLabelText(/Voyage simulator hull preset/i) as HTMLSelectElement;
    await fireEvent.change(hullSelect, { target: { value: "dray_p" } });
    expect(getAllByText(/86 u/i)).toHaveLength(3);
  });

  it("displays Multi-Hop Trade Loops deadhead balance and seeds return backhaul in one click", async () => {
    const onChange = vi.fn();
    const { getByRole, getByTestId } = render(CorridorStudio, {
      props: {
        documentJson: makeTradeCorridorDoc(),
        catalog: emptyCatalog(),
        onChange,
      },
    });

    await fireEvent.click(getByRole("button", { name: /Trade Arbitrage/i }));
    const loopsBar = getByTestId("corridor-trade-loops");
    expect(loopsBar.textContent).toContain("2-Way Balance: 0%");
    expect(loopsBar.textContent).toContain("1 Deadhead");

    await fireEvent.click(getByRole("button", { name: "Seed Return Backhaul" }));
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = onChange.mock.calls[0]![0] as {
      entries: {
        stickney_port: { def: { vendors: Array<{ asks: Array<{ good: string; price_major: number }> }> } };
        ceres_port: { def: { vendors: Array<{ bids: Array<{ good: string; price_major: number }> }> } };
      };
    };
    expect(updated.entries.stickney_port.def.vendors[0]?.asks.some((a) => a.price_major === 180)).toBe(true);
    expect(updated.entries.ceres_port.def.vendors[0]?.bids.some((b) => b.price_major === 243)).toBe(true);
  });

  it("renders Multi-Hull Fleet Convoy Mix strip and switches active hull preset on chip click (PR 249)", async () => {
    const { getAllByText, getByRole, getByTestId } = render(CorridorStudio, {
      props: {
        documentJson: makeTradeCorridorDoc(),
        catalog: emptyCatalog(),
        onChange: vi.fn(),
      },
    });

    await fireEvent.click(getByRole("button", { name: /Trade Arbitrage/i }));
    const matrixBar = getByTestId("fleet-convoy-matrix");
    expect(matrixBar.textContent).toContain("Fleet Convoy Mix");
    expect(matrixBar.textContent).toContain("Combined:");

    await fireEvent.click(getByTestId("fleet-hull-chip-dray_p"));
    expect(getAllByText(/86 u/i)).toHaveLength(3);
  });
});
