// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import type { JsonValue } from "$lib/proto";
import { emptyCatalog } from "$lib/content/store";
import CorridorStudio from "./CorridorStudio.svelte";

function makePortPack(): JsonValue {
  return {
    manifest: { id: "tacsim.lane.ceres_phobos", version: 1, kind: "rules_definition" },
    entries: {
      ceres_port: {
        kind: "port",
        def: {
          venue: "Ceres Freeport",
          location: "ceres",
          area: "neighborhood.ceres_freeport",
          orgs: [{ id: "freeport_exchange", name: "Freeport Exchange", capital_major: 250000 }],
          vendors: [
            {
              org: "freeport_exchange",
              storefront: "neighborhood.ceres_freeport.item.exchange_manifold",
              agent: "ceres_port.clerk",
              signatory: "neighborhood.ceres_freeport.npc.sondergaard",
              stock: [{ good: "metals", qty: 4000, grade: 50, issue: 1 }],
              asks: [{ good: "metals", price_major: 200, boards: ["exchange"] }],
              bids: [
                { good: "metal_ore", price_major: 70, intake: 240, boards: ["exchange"] },
                { good: "metals", price_major: 215, intake: 50, boards: ["exchange"] },
              ],
              mill: [
                {
                  ore: "metal_ore",
                  into: "metals",
                  ratio: { ore: 5, product: 2 },
                  batch_t: 20,
                  per_ic_day_t: 40,
                },
              ],
            },
          ],
        },
      },
    },
  };
}

describe("CorridorStudio StorefrontEconomicsPanel", () => {
  it("displays storefront valuation, mill daily profit, and fixes inverted spread loops", async () => {
    const onChange = vi.fn();
    const { getAllByText, getByRole, getByText } = render(CorridorStudio, {
      props: {
        documentJson: makePortPack(),
        catalog: emptyCatalog(),
        onChange,
      },
    });

    expect(getByText(/Storefront Economics & Mill Yield/i)).toBeTruthy();
    expect(getAllByText(/\+400 cr\/day/i).length).toBeGreaterThanOrEqual(2);
    expect(getByText(/Exploit Loop: metals/i)).toBeTruthy();

    await fireEvent.click(
      getByRole("button", { name: /Fix Inverted Spreads/i }),
    );
    expect(onChange).toHaveBeenCalledTimes(1);

    await fireEvent.click(
      getByRole("button", { name: /Heal Storefronts/i }),
    );
    expect(onChange).toHaveBeenCalledTimes(2);
  });
});
