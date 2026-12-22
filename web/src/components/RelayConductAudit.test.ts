// @vitest-environment jsdom
import fs from "node:fs";
import path from "node:path";
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../lib/proto";
import {
  analyzeRelayConductSuiteReadiness,
  auditProvingConduct,
  auditRelayServiceSla,
} from "../lib/content/relay-conduct-studio";
import { emptyCatalog, type CatalogData } from "../lib/content/store";
import RelayServiceAndConductStudio from "./RelayServiceAndConductStudio.svelte";

function loadShipped(relPath: string): JsonValue {
  const full = path.resolve(process.cwd(), "..", "crates", "tacsim", "content", relPath);
  return JSON.parse(fs.readFileSync(full, "utf-8")) as JsonValue;
}

function makeCatalog(): CatalogData {
  return {
    ...emptyCatalog(),
    ports: ["luna_port", "deimos_port", "ceres_port", "titan_port"].map((id) => ({
      id,
      venue: id,
      location: id,
      area: "",
      rooms: {},
      orgs: [],
      vendors: [],
    })),
    units: ["tacsim.unit.line_tank", "tacsim.unit.conduct_carrier"].map((unit_id) => ({
      pack_id: unit_id,
      repo_path: `units/${unit_id}.json`,
      unit_id,
      label: unit_id,
      class: "vehicle",
      is_ship: false,
      total_armor: 400,
      total_internals: 200,
      section_count: 4,
      weapon_count: 1,
      interior_room_count: 1,
      dry_mass_t: 40,
    })),
    goods: [
      {
        id: "metals",
        label: "Metals",
        family: "metals",
        class: "trade",
        ledger_unit: "t",
        quote_unit: "t",
        stowage: "stow.bulk",
        measures: { "si.mass_kg": 1000, "si.volume_l": 400 },
        reference_major: 1500,
      },
    ],
  };
}

describe("Relay Service SLA & Safe-Conduct Cross-Pack Auditors (PR 63)", () => {
  it("audits shipped relays/service-v1.json and proving/conduct.json at 100% health", () => {
    const cat = makeCatalog();
    const relayAudit = auditRelayServiceSla(loadShipped("relays/service-v1.json"), cat);
    expect(relayAudit.errorCount).toBe(0);
    expect(relayAudit.warningCount).toBe(0);
    expect(relayAudit.slaScore).toBe(100);
    expect(relayAudit.governmentsVerified).toBe(4);

    const conductAudit = auditProvingConduct(loadShipped("proving/conduct.json"), cat);
    expect(conductAudit.errorCount).toBe(0);
    expect(conductAudit.warningCount).toBe(0);
    expect(conductAudit.conductScore).toBe(100);
    expect(conductAudit.cargoLotMassKg).toBe(1000);

    const relayReady = analyzeRelayConductSuiteReadiness(loadShipped("relays/service-v1.json"), "relay_service", cat);
    expect(relayReady.readinessScore).toBe(100);
    expect(relayReady.grade).toBe("A");
    expect(relayReady.readyForRelease).toBe(true);
    expect(relayReady.autoFixableCount).toBe(0);

    const conductReady = analyzeRelayConductSuiteReadiness(loadShipped("proving/conduct.json"), "proving_conduct", cat);
    expect(conductReady.readinessScore).toBe(100);
    expect(conductReady.grade).toBe("A");
    expect(conductReady.readyForRelease).toBe(true);
    expect(conductReady.autoFixableCount).toBe(0);
  });

  it("shows an advice score with no letter, and heals after the changes were seen", async () => {
    const cat = makeCatalog();
    const brokenRelay: JsonValue = {
      ...(loadShipped("relays/service-v1.json") as Record<string, JsonValue>),
      retail: { version: 1, standard_minor: 100, priority_minor: 50, quote_secs: 600, reservation_secs: 86400 },
    };
    let nextDoc: JsonValue | null = null;
    const { getByTestId, getByRole, queryByTestId, rerender } = render(RelayServiceAndConductStudio, {
      props: {
        documentJson: brokenRelay,
        shape: "relay_service",
        catalog: cat,
        onChange: (d) => {
          nextDoc = d;
        },
      },
    });
    expect(getByTestId("relay-conduct-readiness-bar").textContent).toMatch(/Relay Service advice score: \d+%/);
    await fireEvent.click(getByTestId("relay-conduct-heal-btn"));
    expect(nextDoc).toBeNull();
    await fireEvent.click(getByRole("button", { name: /Apply|Accept/ }));
    expect(nextDoc).not.toBeNull();
    expect(nextDoc).toEqual(loadShipped("relays/service-v1.json"));

    const brokenConduct = { ...(loadShipped("proving/conduct.json") as Record<string, JsonValue>), maximum_ms: 180000 };
    nextDoc = null;
    await rerender({
      documentJson: brokenConduct,
      shape: "proving_conduct",
      catalog: cat,
      onChange: (d) => {
        nextDoc = d;
      },
    });
    expect(getByTestId("relay-conduct-readiness-bar").textContent).toMatch(/Proving Conduct advice score: \d+%/);
    await fireEvent.click(getByTestId("relay-conduct-heal-btn"));
    await fireEvent.click(getByRole("button", { name: /Apply|Accept/ }));
    expect(nextDoc).toEqual(loadShipped("proving/conduct.json"));
    await rerender({ documentJson: nextDoc!, shape: "proving_conduct", catalog: cat, onChange: () => {} });
    expect(queryByTestId("relay-conduct-heal-btn")).toBeNull();
  });

  it("adds and removes relay concession governments", async () => {
    const relayDoc: JsonValue = {
      policy: {
        bytes_per_unit: 128,
        short_message_bytes: 512,
        burst_units: 8,
        standard_delay_s: 60,
        deferred_min_s: 3600,
        window_period_s: 86400,
        window_start_s: 0,
        window_duration_s: 3600,
      },
      retail: { standard_minor: 100, priority_minor: 500 },
      billing: {
        tariff: { standard_minor: 2500, priority_minor: 10000, sovereign_minor: 50000 },
        governments: [{ port: "ceres_port", institution: "reg", government: "Freeport" }],
      },
    };
    let latestRelay: JsonValue = relayDoc;
    const { getByLabelText, getByRole, rerender } = render(RelayServiceAndConductStudio, {
      props: {
        documentJson: latestRelay,
        shape: "relay_service",
        catalog: makeCatalog(),
        onChange: (next) => {
          latestRelay = next;
        },
      },
    });
    await fireEvent.input(getByLabelText("New concession port"), { target: { value: "titan_port" } });
    await fireEvent.click(getByRole("button", { name: "+ Add Concession" }));
    expect((latestRelay as { billing: { governments: Array<{ port: string }> } }).billing.governments.map((g) => g.port)).toEqual([
      "ceres_port",
      "titan_port",
    ]);

    await rerender({
      documentJson: latestRelay,
      shape: "relay_service",
      catalog: makeCatalog(),
      onChange: (next) => {
        latestRelay = next;
      },
    });
    await fireEvent.click(getByRole("button", { name: "Remove concession titan_port" }));
    expect((latestRelay as { billing: { governments: Array<{ port: string }> } }).billing.governments.map((g) => g.port)).toEqual([
      "ceres_port",
    ]);

  });
});
