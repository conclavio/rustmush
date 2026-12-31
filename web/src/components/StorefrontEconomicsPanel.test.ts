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
  it("displays storefront valuation, mill daily profit and an exploit loop", async () => {
    const onChange = vi.fn();
    const { getAllByText, getByText } = render(CorridorStudio, {
      props: {
        documentJson: makePortPack(),
        catalog: emptyCatalog(),
        onChange,
      },
    });

    expect(getByText(/Storefront Economics & Mill Yield/i)).toBeTruthy();
    expect(getAllByText(/\+400 cr\/day/i).length).toBeGreaterThanOrEqual(2);
    expect(getByText(/Exploit Loop: metals/i)).toBeTruthy();
  });

  it("stamps a preset at a counter and a signatory the author picks, and switches the traffic load", async () => {
    const onChange = vi.fn();
    const area = "neighborhood.ceres_freeport";
    const catalog = {
      ...emptyCatalog(),
      stations: [
        {
          pack_id: area,
          version: 1,
          latched_version: null,
          rooms: [],
          items: [
            { id: "item.exchange_manifold", name: "Exchange Manifold", room: "room.c07_exchange" },
            { id: "item.spare_cage", name: "Spare Cage", room: "room.c07_exchange" },
          ],
        },
      ],
      npcs: [{ entry_id: "npc.qureshi", name: "Qureshi", room_pack: area }] as never[],
    };
    const { getByLabelText, getByRole, getByText, getByTestId } = render(CorridorStudio, {
      props: { documentJson: makePortPack(), catalog, onChange },
    });

    expect(getByText(/30d Solvency:/i)).toBeTruthy();
    await fireEvent.click(getByRole("button", { name: "100%" }));
    expect(getByText(/Stockout: metals d21/i)).toBeTruthy();

    const stamp = getByRole("button", { name: /\+ Stamp Storefront/i }) as HTMLButtonElement;
    expect(stamp.disabled).toBe(true);
    const counter = getByLabelText("Counter for the new storefront") as HTMLSelectElement;
    // The counter that already backs a vendor is not offered.
    expect([...counter.options].map((o) => o.text)).toEqual(["Pick a counter", "Spare Cage"]);
    await fireEvent.change(counter, { target: { value: `${area}.item.spare_cage` } });
    await fireEvent.change(getByLabelText("Signatory for the new storefront"), {
      target: { value: `${area}.npc.qureshi` },
    });
    expect(stamp.disabled).toBe(false);

    // This port has no refinery, so nobody may run a foundry here.
    const preset = getByLabelText(/Storefront vendor archetype preset/i);
    await fireEvent.change(preset, { target: { value: "alloy_foundry" } });
    expect(stamp.disabled).toBe(true);
    expect(getByTestId("storefront-preset-blocker").textContent).toContain("refinery");

    await fireEvent.change(preset, { target: { value: "ore_smelter" } });
    await fireEvent.click(stamp);
    expect(onChange).toHaveBeenCalledTimes(1);
    const vendors = onChange.mock.calls[0]![0].entries.ceres_port.def.vendors;
    expect(vendors[1]).toMatchObject({
      org: "ore_smelter",
      storefront: `${area}.item.spare_cage`,
      signatory: `${area}.npc.qureshi`,
      agent: "ceres_port.clerk",
    });
  });

  it("gives advice with no letter and no button that changes prices, stock or capital", () => {
    const { getByTestId, queryByRole } = render(CorridorStudio, {
      props: { documentJson: makePortPack(), catalog: emptyCatalog(), onChange: vi.fn() },
    });
    const bar = getByTestId("storefront-readiness-bar");
    expect(bar.textContent).toContain("Storefront advice:");
    expect(bar.textContent).not.toMatch(/Grade|ready/i);
    expect(queryByRole("button", { name: /Heal|Fix Inverted|Stabilize/i })).toBeNull();
  });

  it("shows no storefront audit at a mining site (B-186)", () => {
    const pack = makePortPack() as { entries: { ceres_port: { def: Record<string, unknown> } } };
    const def = pack.entries.ceres_port.def;
    def.orgs = [];
    def.vendors = [];
    def.site = { name: "Kerwan" };
    const { getByTestId, queryByTestId } = render(CorridorStudio, {
      props: { documentJson: pack as unknown as JsonValue, catalog: emptyCatalog(), onChange: vi.fn() },
    });
    expect(getByTestId("storefront-site-note").textContent).toContain("mining site");
    expect(queryByTestId("storefront-readiness-bar")).toBeNull();
  });
});
