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

  it("stamps a canonical storefront preset and switches 30-day solvency stress traffic load", async () => {
    const onChange = vi.fn();
    const { getByLabelText, getByRole, getByText } = render(CorridorStudio, {
      props: {
        documentJson: makePortPack(),
        catalog: emptyCatalog(),
        onChange,
      },
    });

    expect(getByText(/30d Solvency:/i)).toBeTruthy();

    await fireEvent.click(getByRole("button", { name: "100%" }));
    expect(getByText(/Stockout: metals d21/i)).toBeTruthy();

    const presetSelect = getByLabelText(
      /Storefront vendor archetype preset/i,
    ) as HTMLSelectElement;
    await fireEvent.change(presetSelect, { target: { value: "alloy_foundry" } });
    await fireEvent.click(
      getByRole("button", { name: /\+ Stamp Storefront/i }),
    );

    expect(onChange).toHaveBeenCalledTimes(1);
    const nextDoc = onChange.mock.calls[0]?.[0] as {
      entries: {
        ceres_port: {
          def: {
            orgs: Array<{ id: string }>;
            vendors: Array<{ org: string }>;
          };
        };
      };
    };
    expect(
      nextDoc.entries.ceres_port.def.orgs.some((o) => o.id === "alloy_foundry"),
    ).toBe(true);
    expect(
      nextDoc.entries.ceres_port.def.vendors.some(
        (v) => v.org === "alloy_foundry",
      ),
    ).toBe(true);
  });

  it("stabilizes 100% traffic stockout via 1-click Stabilize Solvency button", async () => {
    let doc: JsonValue = makePortPack();
    const { getByRole, getByText, rerender } = render(CorridorStudio, {
      props: {
        documentJson: doc,
        catalog: emptyCatalog(),
        onChange: (next: JsonValue) => {
          doc = next;
        },
      },
    });

    await fireEvent.click(getByRole("button", { name: "100%" }));
    expect(getByText(/Stockout: metals d21/i)).toBeTruthy();

    await fireEvent.click(getByRole("button", { name: /Stabilize Solvency/i }));
    await rerender({
      documentJson: doc,
      catalog: emptyCatalog(),
      onChange: (next: JsonValue) => {
        doc = next;
      },
    });

    expect(getByText(/1 healthy · 0 stockout · 0 insolvent/i)).toBeTruthy();
  });

  it("renders unified Storefront Readiness bar and runs 1-click full port economy healer", async () => {
    let doc: JsonValue = makePortPack();
    const { getByTestId, rerender } = render(CorridorStudio, {
      props: {
        documentJson: doc,
        catalog: emptyCatalog(),
        onChange: (next: JsonValue) => {
          doc = next;
        },
      },
    });

    const bar = getByTestId("storefront-readiness-bar");
    expect(bar.textContent).toContain("Storefront Readiness:");
    await fireEvent.click(getByTestId("storefront-heal-full-btn"));
    await rerender({
      documentJson: doc,
      catalog: emptyCatalog(),
      onChange: (next: JsonValue) => {
        doc = next;
      },
    });
    expect(getByTestId("storefront-readiness-bar").textContent).toContain("Grade A (100%)");
  });
});
