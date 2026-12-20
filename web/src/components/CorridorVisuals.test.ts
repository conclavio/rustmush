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

  it("shows live filter counts, filters entries by search, duplicates orgs/vendors with unique IDs, and deletes asks/bids/mills", async () => {
    const onChange = vi.fn();
    const laneDoc = {
      manifest: { id: "tacsim.lane.ceres_phobos", version: 55 },
      entries: {
        ceres_port: {
          kind: "port",
          def: {
            location: "ceres_freeport",
            venue: "Ceres Freeport",
            area: "neighborhood.ceres_freeport",
            orgs: [
              { id: "org_1", name: "Freeport Exchange", capital_major: 90000, faction: "freeport" },
              { id: "org_3", name: "Belt Guild", capital_major: 45000, faction: "freeport" },
            ],
            vendors: [
              {
                org: "org_1",
                storefront: "neighborhood.ceres_freeport.item.exchange_manifold",
                agent: "ceres_port.clerk",
                signatory: "",
                stock: [{ good: "metals", qty: 500, grade: 50, issue: 1 }],
                asks: [{ good: "metals", price_major: 100, boards: ["exchange"] }],
                bids: [{ good: "metal_ore", price_major: 50, intake: 100, boards: ["exchange"] }],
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

    const { container } = render(CorridorStudio, {
      documentJson: laneDoc,
      catalog: emptyCatalog(),
      onChange,
    });

    // Live filter pill counts reflect loaded document (not hardcoded 11/20)
    expect(screen.getByRole("button", { name: "Ports (1)" })).toBeTruthy();
    expect(screen.getByRole("button", { name: "Routes (1)" })).toBeTruthy();

    // Add Org uses collision-free ID "org_2" (skipping existing org_1 & org_3)
    await fireEvent.click(screen.getByRole("button", { name: "+ Add Org" }));
    const afterAddOrg = onChange.mock.calls[0]![0] as {
      entries: { ceres_port: { def: { orgs: Array<{ id: string }> } } };
    };
    expect(afterAddOrg.entries.ceres_port.def.orgs.map((o) => o.id)).toEqual([
      "org_1",
      "org_3",
      "org_2",
    ]);

    // Duplicate Org & Duplicate Vendor
    await fireEvent.click(screen.getAllByRole("button", { name: "Duplicate Org" })[0]!);
    const afterDupOrg = onChange.mock.calls[1]![0] as {
      entries: { ceres_port: { def: { orgs: Array<{ id: string; name: string }> } } };
    };
    expect(afterDupOrg.entries.ceres_port.def.orgs[1]!.id).toBe("org_1_copy");
    expect(afterDupOrg.entries.ceres_port.def.orgs[1]!.name).toBe("Freeport Exchange (Copy)");

    await fireEvent.click(screen.getByRole("button", { name: "Duplicate Vendor" }));
    const afterDupVendor = onChange.mock.calls[2]![0] as {
      entries: { ceres_port: { def: { vendors: Array<{ org: string }> } } };
    };
    expect(afterDupVendor.entries.ceres_port.def.vendors.map((v) => v.org)).toEqual([
      "org_1",
      "org_1_copy",
    ]);

    // Delete Ask, Bid, and Mill recipe rows
    await fireEvent.click(screen.getByRole("button", { name: "Remove ask metals" }));
    const afterRemAsk = onChange.mock.calls[3]![0] as {
      entries: { ceres_port: { def: { vendors: Array<{ asks: unknown[] }> } } };
    };
    expect(afterRemAsk.entries.ceres_port.def.vendors[0]!.asks).toHaveLength(0);

    await fireEvent.click(screen.getByRole("button", { name: "Remove bid metal_ore" }));
    const afterRemBid = onChange.mock.calls[4]![0] as {
      entries: { ceres_port: { def: { vendors: Array<{ bids: unknown[] }> } } };
    };
    expect(afterRemBid.entries.ceres_port.def.vendors[0]!.bids).toHaveLength(0);

    await fireEvent.click(screen.getByRole("button", { name: "Remove mill metal_ore" }));
    const afterRemMill = onChange.mock.calls[5]![0] as {
      entries: { ceres_port: { def: { vendors: Array<{ mill: unknown[] }> } } };
    };
    expect(afterRemMill.entries.ceres_port.def.vendors[0]!.mill).toHaveLength(0);

    // Search filters corridor entry list cleanly
    const searchInput = screen.getByLabelText("Filter corridor entries") as HTMLInputElement;
    await fireEvent.input(searchInput, { target: { value: "stickney" } });
    const visibleCards = Array.from(container.querySelectorAll(".entry-card"));
    expect(visibleCards).toHaveLength(1);
    expect(visibleCards[0]!.textContent).toContain("ceres_stickney");
  });

  it("adjusts voyage fuel/fill sensitivity live and applies balanced trade legs from Arbitrage tab", async () => {
    const onChange = vi.fn();
    const catalog = emptyCatalog();
    catalog.goods = [
      {
        id: "metals",
        label: "Metals",
        family: null,
        class: "trade",
        ledger_unit: "t",
        quote_unit: "t",
        stowage: "stow.bulk",
        measures: { "si.mass_kg": 1000, "si.volume_l": 1000 },
        reference_major: 100,
      },
      {
        id: "water",
        label: "Water",
        family: null,
        class: "trade",
        ledger_unit: "t",
        quote_unit: "t",
        stowage: "stow.bulk",
        measures: { "si.mass_kg": 1000, "si.volume_l": 1000 },
        reference_major: 30,
      },
    ];
    const laneDoc = {
      manifest: { id: "tacsim.lane.ceres_phobos", version: 55, requires: [] },
      entries: {
        ceres_port: {
          kind: "port",
          def: {
            venue: "Ceres",
            location: "ceres_freeport",
            vendors: [
              {
                org: "org_ceres",
                stock: [{ good: "metals", qty: 200 }],
                asks: [{ good: "metals", price_major: 100 }],
                bids: [],
              },
            ],
          },
        },
        stickney_port: {
          kind: "port",
          def: {
            venue: "Stickney",
            location: "stickney_yards",
            vendors: [
              {
                org: "org_stickney",
                stock: [],
                asks: [],
                bids: [{ good: "metals", price_major: 200, intake: 90 }],
              },
            ],
          },
        },
        route_c_s: {
          kind: "route",
          def: { from: "ceres_freeport", to: "stickney_yards", duration_days: 4 },
        },
      },
    };

    render(CorridorStudio, {
      documentJson: laneDoc,
      catalog,
      onChange,
    });

    await fireEvent.click(screen.getByRole("button", { name: /Trade Arbitrage/i }));
    expect(screen.getByTestId("voyage-sensitivity-controls")).toBeTruthy();
    expect(screen.getByTestId("voyage-profitable-chip").textContent).toContain("1/1 profitable");

    const fillSlider = screen.getByLabelText("Hold fill percentage") as HTMLInputElement;
    await fireEvent.input(fillSlider, { target: { value: "20" } });
    expect(screen.getByTestId("voyage-profitable-chip").textContent).toContain("0/1 profitable");

    const goodSelect = screen.getByLabelText("Trade leg commodity") as HTMLSelectElement;
    await fireEvent.change(goodSelect, { target: { value: "water" } });
    await fireEvent.click(screen.getByRole("button", { name: "Apply Trade Leg" }));

    expect(onChange).toHaveBeenCalledTimes(1);
    const nextDoc = onChange.mock.calls[0]![0] as {
      entries: {
        ceres_port: { def: { vendors: Array<{ asks: Array<{ good: string }> }> } };
        stickney_port: { def: { vendors: Array<{ bids: Array<{ good: string }> }> } };
      };
    };
    expect(nextDoc.entries.ceres_port.def.vendors[0]!.asks.some((a) => a.good === "water")).toBe(true);
    expect(nextDoc.entries.stickney_port.def.vendors[0]!.bids.some((b) => b.good === "water")).toBe(true);
  });

  it("simulates relay single-node outages and hardens star topology into a resilient ring", async () => {
    const onChange = vi.fn();
    const relayDoc = {
      manifest: { id: "tacsim.relay.luna_ceres", version: 46, kind: "campaign_seed" },
      entries: {
        network: {
          kind: "relay_network",
          def: {
            operator_name: "Malapert Exchange",
            nodes: {
              ceres: { label: "Ceres", place: { pack: "p", entry: "r" }, coverage: [{ pack: "p", entry: "r" }] },
              kirkwood: { label: "Kirkwood", place: { pack: "p", entry: "r" }, coverage: [{ pack: "p", entry: "r" }] },
              malapert: { label: "Malapert", place: { pack: "p", entry: "r" }, coverage: [{ pack: "p", entry: "r" }] },
              mercury: { label: "Mercury", place: { pack: "p", entry: "r" }, coverage: [{ pack: "p", entry: "r" }] },
              phobos: { label: "Phobos", place: { pack: "p", entry: "r" }, coverage: [{ pack: "p", entry: "r" }] },
            },
            pairs: {
              luna_ceres: { capacity_units_per_ic_second: 8, class_policy: "exchange", halves: [{ id: "lc.a", node: "malapert" }, { id: "lc.b", node: "ceres" }] },
              luna_kirkwood: { capacity_units_per_ic_second: 8, class_policy: "exchange", halves: [{ id: "lk.a", node: "malapert" }, { id: "lk.b", node: "kirkwood" }] },
              luna_mercury: { capacity_units_per_ic_second: 8, class_policy: "exchange", halves: [{ id: "lm.a", node: "malapert" }, { id: "lm.b", node: "mercury" }] },
              luna_phobos: { capacity_units_per_ic_second: 8, class_policy: "exchange", halves: [{ id: "lp.a", node: "malapert" }, { id: "lp.b", node: "phobos" }] },
            },
          },
        },
      },
    };

    render(CorridorStudio, {
      documentJson: relayDoc,
      catalog: emptyCatalog(),
      onChange,
    });

    expect(screen.getByTestId("relay-failover-sim").textContent).toContain("0% (FRAGILE)");
    expect(screen.getByTestId("relay-failover-detail").textContent).toContain("0/6 pairs reachable (0%)");

    await fireEvent.click(screen.getByRole("button", { name: /Cut ceres/i }));
    expect(screen.getByTestId("relay-failover-detail").textContent).toContain("6/6 pairs reachable (100%)");
    expect(screen.getByTestId("relay-failover-detail").textContent).toContain("24/32 u/s retained (75%)");

    await fireEvent.click(screen.getByRole("button", { name: "Harden Redundancy Ring" }));
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = onChange.mock.calls[0]![0] as {
      entries: { network: { def: { pairs: Record<string, unknown> } } };
    };
    expect(Object.keys(updated.entries.network.def.pairs)).toHaveLength(8);
  });

  it("renders the live arbitrage stability gate and auto-stabilizes intra-port loops in 1 click", async () => {
    const onChange = vi.fn();
    const exploitableDoc = {
      manifest: { id: "tacsim.lane.ui_arb_test", version: 1 },
      entries: {
        ceres_port: {
          kind: "port",
          def: {
            venue: "Ceres Freeport",
            location: "ceres_freeport",
            vendors: [
              {
                org: "freeport_exchange",
                asks: [{ good: "metals", price_major: 200 }],
                bids: [{ good: "metals", price_major: 240, intake: 80 }],
              },
            ],
          },
        },
        stickney_port: {
          kind: "port",
          def: {
            venue: "Stickney Yards",
            location: "stickney_yards",
            vendors: [
              {
                org: "kasei",
                asks: [],
                bids: [{ good: "metals", price_major: 280, intake: 200 }],
              },
            ],
          },
        },
      },
    };

    render(CorridorStudio, {
      documentJson: exploitableDoc,
      catalog: emptyCatalog(),
      onChange,
    });

    await fireEvent.click(screen.getByRole("button", { name: /Trade Arbitrage/i }));
    const card = screen.getByTestId("corridor-arbitrage-stability");
    expect(card.textContent).toContain("INTRA_PORT_ARBITRAGE_LOOP");

    await fireEvent.click(screen.getByTestId("corridor-stabilize-arbitrage-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    const fixed = onChange.mock.calls[0]![0] as {
      entries: { ceres_port: { def: { vendors: Array<{ bids: Array<{ price_major: number }> }> } } };
    };
    expect(fixed.entries.ceres_port.def.vendors[0]!.bids[0]!.price_major).toBe(190);
  });
});
