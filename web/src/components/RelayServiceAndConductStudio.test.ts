// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import type { JsonValue } from "$lib/proto";
import { emptyCatalog } from "$lib/content/store";
import CatalogStudio from "./CatalogStudio.svelte";

const RELAY_SERVICE_DOC: JsonValue = {
  policy: {
    version: 1,
    bytes_per_unit: 128,
    short_message_bytes: 1024,
    burst_units: 8,
    standard_delay_s: 60,
    deferred_min_s: 7200,
    window_period_s: 86400,
    window_start_s: 0,
    window_duration_s: 3600,
    aging_s: 300,
  },
  scandal_title: "The Exchange congestion board",
  scandal_summary: "Delayed standard traffic.",
  retail: { version: 1, standard_minor: 100, priority_minor: 500 },
  billing: {
    tariff: {
      version: 1,
      period_secs: 86400,
      standard_minor: 2500,
      priority_minor: 10000,
      sovereign_minor: 50000,
    },
    governments: [
      { port: "ceres_port", institution: "freeport_registry", government: "Ceres Freeport" },
    ],
  },
};

const CONDUCT_DOC: JsonValue = {
  format: 1,
  name: "safe_conduct.ground.v1",
  escort: "tacsim.unit.line_tank",
  carrier: "tacsim.unit.conduct_carrier",
  core: "tacsim.core.line",
  ground: "tacsim.arena.proving_ground",
  cargo: {
    compartment: "cargo",
    limits: { "si.mass_kg": 2000, "si.volume_l": 4000 },
    commodity: "metals",
    quantity: 1,
    grade: 50,
  },
  seeds: [2350, 2351],
  maximum_ms: 120000,
  cases: ["convoy", "blocked_route"],
  escort_cases: ["convoy"],
  transit_cases: ["convoy", "blocked_route"],
};

describe("CatalogStudio RelayService & ProvingConduct views", () => {
  it("renders relay payload billing simulator and concession governments", () => {
    const { getByText } = render(CatalogStudio, {
      props: {
        documentJson: RELAY_SERVICE_DOC,
        catalog: emptyCatalog(),
        onChange: vi.fn(),
      },
    });
    expect(getByText(/Payload Billing & Burst Simulator/i)).toBeTruthy();
    expect(getByText(/Ceres Freeport/i)).toBeTruthy();
  });

  it("applies relay SLA schedule presets and simulates daily congestion and retail revenue", async () => {
    const onChange = vi.fn();
    const { getByRole, getByTestId } = render(CatalogStudio, {
      props: {
        documentJson: RELAY_SERVICE_DOC,
        catalog: emptyCatalog(),
        onChange,
      },
    });
    // B-402: the file holds no relay capacity, so the page claims no congestion.
    expect(getByTestId("relay-congestion-result").textContent).not.toContain("Congested");
    expect(getByTestId("relay-congestion-result").textContent).not.toContain("Util");
    expect(getByTestId("relay-congestion-result").textContent).toContain("1600 cr");

    await fireEvent.click(getByRole("button", { name: "500 msgs/d" }));
    expect(getByTestId("relay-congestion-result").textContent).toContain("8000 cr");

    await fireEvent.click(getByRole("button", { name: "Priority Express (4h)" }));
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = onChange.mock.calls[0]![0] as {
      policy: { burst_units: number; window_duration_s: number };
      retail: { priority_minor: number };
    };
    expect(updated.policy.burst_units).toBe(24);
    expect(updated.policy.window_duration_s).toBe(14400);
    expect(updated.retail.priority_minor).toBe(800);
  });

  // B-199: the server fixes the cases, so the matrix is there to read.
  it("shows the safe-conduct role matrix read only, with the shipped convoy as its one preset", async () => {
    const onChange = vi.fn();
    const { getByRole, getByText, getByTestId, queryByRole } = render(CatalogStudio, {
      props: {
        documentJson: CONDUCT_DOC,
        catalog: emptyCatalog(),
        onChange,
      },
    });
    expect(getByText(/Safe-Conduct Role Coverage Matrix/i)).toBeTruthy();
    expect(getByRole("row", { name: "blocked_route Off Assigned" })).toBeTruthy();
    expect(queryByRole("button", { name: /case/i })).toBeNull();
    expect(getByTestId("proving-conduct-presets").querySelectorAll("button")).toHaveLength(1);
    expect(getByTestId("proving-conduct-audit").textContent).toContain("PINNED_CONDUCT_FIELD");

    await fireEvent.click(getByRole("button", { name: "Std Convoy" }));
    expect(onChange.mock.calls[0]![0]).toMatchObject({ seeds: [2350, 2351, 2352, 2353, 2354], maximum_ms: 120000 });
  });
});
