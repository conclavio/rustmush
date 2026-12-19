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
});
