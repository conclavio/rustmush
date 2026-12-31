// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import type { JsonValue } from "$lib/proto";
import { emptyCatalog } from "$lib/content/store";
import CorridorStudio from "./CorridorStudio.svelte";

function lane(): JsonValue {
  return {
    manifest: { id: "tacsim.lane.ceres_phobos", version: 1 },
    entries: {
      ceres_port: {
        kind: "port",
        def: {
          venue: "Ceres Freeport",
          location: "ceres",
          vendors: [
            { org: "exchange", asks: [], bids: [{ good: "metals", price_major: 260 }] },
            { org: "coop", asks: [{ good: "ice_ore", price_major: 40 }], bids: [] },
          ],
        },
      },
      stickney_port: {
        kind: "port",
        def: {
          venue: "Stickney Yards",
          location: "stickney",
          vendors: [{ org: "yards", asks: [], bids: [{ good: "ice_ore", price_major: 95 }] }],
        },
      },
    },
  };
}

async function open(onChange = vi.fn()) {
  const view = render(CorridorStudio, {
    props: { documentJson: lane(), catalog: emptyCatalog(), onChange },
  });
  await fireEvent.click(view.getByRole("button", { name: /Trade Arbitrage/i }));
  return { ...view, onChange };
}

describe("the quick trade leg of the corridor studio", () => {
  it("judges no voyage: it has no invented costs, loops or grades (53a, B-188)", async () => {
    const { container, getByTestId } = await open();
    expect(getByTestId("quick-trade-leg-builder")).toBeTruthy();
    expect(container.textContent).not.toMatch(/Freighter Voyage|Trade Loops|Convoy Mix|Backhaul|Op Cost/);
  });

  it("says which vendor cannot sell the good, and takes the vendor that the author picks", async () => {
    const { getByLabelText, getByRole, getByTestId, onChange } = await open();
    const apply = getByRole("button", { name: "Apply Trade Leg" });
    await fireEvent.click(apply);
    expect(onChange).not.toHaveBeenCalled();
    expect(getByTestId("quick-trade-leg-builder").textContent).toContain("exchange bids for metals already");

    await fireEvent.change(getByLabelText("Trade leg selling vendor"), { target: { value: "coop" } });
    await fireEvent.click(apply);
    expect(onChange).toHaveBeenCalledTimes(1);
    const next = onChange.mock.calls[0]![0] as {
      entries: { ceres_port: { def: { vendors: Array<{ asks: unknown[]; stock?: unknown[] }> } } };
    };
    expect(next.entries.ceres_port.def.vendors[1]!.asks).toContainEqual({ good: "metals", price_major: 100 });
    expect(next.entries.ceres_port.def.vendors[1]!.stock).toEqual([{ good: "metals", qty: 100, grade: 50, issue: 1 }]);
  });
});
