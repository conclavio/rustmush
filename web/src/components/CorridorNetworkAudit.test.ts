// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render } from "@testing-library/svelte";
import CorridorStudio from "./CorridorStudio.svelte";
import type { JsonValue } from "$lib/proto";

describe("CorridorStudio Network Audit (PR 46)", () => {
  it("opens Network Audit tab, and reports an asymmetric pair with no button that changes it", async () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.lane.audit_test", version: 1, kind: "campaign_seed" },
      entries: {
        ceres_freeport: { kind: "location", def: { label: "Ceres", body: "ceres" } },
        ceres_orbital: { kind: "location", def: { label: "Ceres Orbital", body: "ceres" } },
        ceres_port: {
          kind: "port",
          def: {
            location: "ceres_freeport",
            venue: "ceres",
            orgs: [{ id: "ex", name: "Exchange", capital_major: 500000 }],
            vendors: [
              {
                org: "ex",
                asks: [
                  { good: "propellant", price_major: 40 },
                  { good: "provisions", price_major: 10 },
                ],
                bids: [],
              },
            ],
            routes: { orbital: ["ceres_orbital_fwd"] },
          },
        },
        orbital_port: {
          kind: "port",
          def: {
            location: "ceres_orbital",
            venue: "orbital",
            orgs: [{ id: "yard", name: "Ceres Orbital Yard", capital_major: 200000 }],
            vendors: [],
            routes: { ceres: ["ceres_orbital_rev"] },
          },
        },
        ceres_orbital_fwd: {
          kind: "route",
          def: {
            from: "ceres_freeport",
            to: "ceres_orbital",
            legs: [{ to: "ceres_orbital", base_s: 100000 }],
            propellant: 4,
          },
        },
        ceres_orbital_rev: {
          kind: "route",
          def: {
            from: "ceres_orbital",
            to: "ceres_freeport",
            legs: [{ to: "ceres_freeport", base_s: 200000 }],
            propellant: 10,
          },
        },
      },
    };

    const onChange = vi.fn();
    const { getByRole, getByTestId, queryByRole } = render(CorridorStudio, {
      props: { documentJson: doc, catalog: null, onChange },
    });

    await fireEvent.click(getByRole("button", { name: /Network Audit/i }));
    const panel = getByTestId("corridor-network-audit");
    expect(panel.textContent).toContain("700,000 cr org capital");
    expect(panel.textContent).toContain("ASYMMETRIC_ROUTE_PAIR");

    expect(queryByRole("button", { name: /Symmetrize/i })).toBeNull();
  });

  it("reports missing return legs, supplies and thin capital as advice, with no button that adds them", async () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.lane.heal_ui", version: 1, kind: "campaign_seed" },
      entries: {
        ceres_freeport: { kind: "location", def: { label: "Ceres", body: "ceres" } },
        vesta_station: { kind: "location", def: { label: "Vesta", body: "vesta" } },
        ceres_port: {
          kind: "port",
          def: {
            location: "ceres_freeport",
            venue: "Ceres",
            orgs: [{ id: "ex", name: "Exchange", capital_major: 250000 }],
            vendors: [{ org: "ex", asks: [{ good: "propellant", price_major: 45 }, { good: "provisions", price_major: 12 }], bids: [] }],
          },
        },
        vesta_port: {
          kind: "port",
          def: { location: "vesta_station", venue: "Vesta", orgs: [], vendors: [] },
        },
        ceres_vesta: {
          kind: "route",
          def: { from: "ceres_freeport", to: "vesta_station", legs: [{ to: "vesta_station", base_s: 50000 }], propellant: 20 },
        },
      },
    };
    const onChange = vi.fn();
    const { getByRole, getByTestId, queryByRole } = render(CorridorStudio, {
      props: { documentJson: doc, catalog: null, onChange },
    });

    await fireEvent.click(getByRole("button", { name: /Network Audit/i }));
    const bar = getByTestId("corridor-service-readiness");
    expect(bar.textContent).toContain("1 one-way leg");
    expect(bar.textContent).toContain("1 thin hub");

    expect(bar.textContent).not.toMatch(/Grade|ready/i);
    expect(queryByRole("button", { name: /Heal|Return Routes/i })).toBeNull();
  });
});
