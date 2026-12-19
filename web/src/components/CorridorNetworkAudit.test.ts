// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render } from "@testing-library/svelte";
import CorridorStudio from "./CorridorStudio.svelte";
import type { JsonValue } from "$lib/proto";

describe("CorridorStudio Network Audit (PR 46)", () => {
  it("opens Network Audit tab, surfaces isolated port and asymmetric routes, and symmetrizes in one click", async () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.lane.audit_test", version: 1, kind: "campaign_seed" },
      entries: {
        ceres_freeport: { kind: "location", def: { label: "Ceres", body: "ceres" } },
        stickney_yards: { kind: "location", def: { label: "Stickney", body: "phobos" } },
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
            routes: { stickney: ["ceres_stickney"] },
          },
        },
        stickney_port: {
          kind: "port",
          def: {
            location: "stickney_yards",
            venue: "stickney",
            orgs: [{ id: "yard", name: "Stickney Yards", capital_major: 200000 }],
            vendors: [],
            routes: { ceres: ["stickney_ceres"] },
          },
        },
        ceres_stickney: {
          kind: "route",
          def: {
            from: "ceres_freeport",
            to: "stickney_yards",
            legs: [{ to: "stickney_yards", base_s: 100000 }],
            propellant: 4,
          },
        },
        stickney_ceres: {
          kind: "route",
          def: {
            from: "stickney_yards",
            to: "ceres_freeport",
            legs: [{ to: "ceres_freeport", base_s: 200000 }],
            propellant: 10,
          },
        },
      },
    };

    const onChange = vi.fn();
    const { getByRole, getByTestId } = render(CorridorStudio, {
      props: { documentJson: doc, catalog: null, onChange },
    });

    await fireEvent.click(getByRole("button", { name: /Network Audit/i }));
    const panel = getByTestId("corridor-network-audit");
    expect(panel.textContent).toContain("700,000 cr org capital");
    expect(panel.textContent).toContain("ASYMMETRIC_ROUTE_PAIR");

    await fireEvent.click(
      getByRole("button", { name: /Symmetrize Asymmetric Routes/i }),
    );
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = (onChange.mock.calls[0]?.[0] ?? {}) as Record<
      string,
      Record<string, Record<string, Record<string, unknown>>>
    >;
    const fwdLegs = updated.entries?.ceres_stickney?.def?.legs as
      | Array<{ base_s: number }>
      | undefined;
    const revLegs = updated.entries?.stickney_ceres?.def?.legs as
      | Array<{ base_s: number }>
      | undefined;
    expect(fwdLegs?.[0]?.base_s).toBe(150000);
    expect(revLegs?.[0]?.base_s).toBe(150000);
  });
});
