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

  it("renders unified readiness bar and runs 1-click suite healer in both relay_service and proving_conduct modes", async () => {
    const cat = makeCatalog();
    const brokenRelay: JsonValue = {
      policy: { bytes_per_unit: 128, short_message_bytes: 1024, burst_units: 8, standard_delay_s: 300, deferred_min_s: 7200, window_period_s: 86400, window_start_s: 0, window_duration_s: 600 },
      scandal_title: "",
      scandal_summary: "",
      retail: { standard_minor: 100, priority_minor: 500 },
      billing: { tariff: { standard_minor: 2500, priority_minor: 10000, sovereign_minor: 50000 }, governments: [{ port: "ghost_port", institution: "x", government: "Y" }] },
    };
    let nextDoc: JsonValue | null = null;
    const { getByTestId, rerender } = render(RelayServiceAndConductStudio, {
      props: {
        documentJson: brokenRelay,
        shape: "relay_service",
        catalog: cat,
        onChange: (d) => {
          nextDoc = d;
        },
      },
    });
    expect(getByTestId("relay-conduct-readiness-bar").textContent).toContain("Relay Service Readiness:");
    await fireEvent.click(getByTestId("relay-conduct-heal-btn"));
    expect(nextDoc).not.toBeNull();
    expect(analyzeRelayConductSuiteReadiness(nextDoc!, "relay_service", cat).readinessScore).toBe(100);

    const brokenConduct: JsonValue = {
      format: 1,
      name: "",
      escort: "tacsim.unit.ghost",
      carrier: "tacsim.unit.ghost2",
      core: "",
      ground: "",
      cargo: { compartment: "cargo", accepts: ["stow.liquid"], limits: { "si.mass_kg": 100, "si.volume_l": 50 }, commodity: "bogus_ore", quantity: 0, grade: 200 },
      seeds: [],
      maximum_ms: 1000,
      cases: [],
      escort_cases: [],
      transit_cases: [],
    };
    nextDoc = null;
    await rerender({
      documentJson: brokenConduct,
      shape: "proving_conduct",
      catalog: cat,
      onChange: (d) => {
        nextDoc = d;
      },
    });
    expect(getByTestId("relay-conduct-readiness-bar").textContent).toContain("Proving Conduct Readiness:");
    await fireEvent.click(getByTestId("relay-conduct-heal-btn"));
    expect(nextDoc).not.toBeNull();
    expect(analyzeRelayConductSuiteReadiness(nextDoc!, "proving_conduct", cat).readinessScore).toBe(100);
  });

  it("detects relay SLA window overflow & inverted tariffs and repairs them in one click", async () => {
    const broken: JsonValue = {
      policy: {
        bytes_per_unit: 128,
        short_message_bytes: 2048,
        burst_units: 8,
        standard_delay_s: 300,
        deferred_min_s: 120,
        window_period_s: 86400,
        window_start_s: 84000,
        window_duration_s: 3600,
      },
      retail: { standard_minor: 500, priority_minor: 100 },
      billing: {
        tariff: { standard_minor: 10000, priority_minor: 5000, sovereign_minor: 2000 },
        governments: [
          { port: "ceres_port", institution: "reg", government: "Freeport" },
          { port: "ceres_port", institution: "dup", government: "Freeport" },
        ],
      },
    };
    const cat = makeCatalog();
    let updated: JsonValue | null = null;
    const { getByTestId, getByRole } = render(RelayServiceAndConductStudio, {
      props: {
        documentJson: broken,
        shape: "relay_service",
        catalog: cat,
        onChange: (next) => {
          updated = next;
        },
      },
    });
    expect(getByTestId("relay-service-audit").textContent).toContain("WINDOW_OVERFLOW");
    await fireEvent.click(getByRole("button", { name: /Normalize Relay SLA & Tariffs/i }));
    expect(updated).not.toBeNull();
    const healed = auditRelayServiceSla(updated!, cat);
    expect(healed.errorCount).toBe(0);
    expect(healed.warningCount).toBe(0);
    expect(healed.slaScore).toBe(100);
  });

  it("detects incompatible cargo stowage, mass overflow, and orphan cases in proving_conduct and repairs them", async () => {
    const broken: JsonValue = {
      format: 1,
      name: "safe_conduct.broken",
      escort: "tacsim.unit.line_tank",
      carrier: "tacsim.unit.conduct_carrier",
      cargo: {
        compartment: "cargo",
        accepts: ["stow.liquid"],
        limits: { "si.mass_kg": 500, "si.volume_l": 100 },
        commodity: "metals",
        quantity: 2,
        grade: 50,
      },
      seeds: [2350, 2350],
      maximum_ms: 5000,
      cases: ["convoy", "withdraw"],
      escort_cases: ["convoy", "ghost_case"],
      transit_cases: [],
    };
    const cat = makeCatalog();
    let updated: JsonValue | null = null;
    const { getByTestId, getByRole } = render(RelayServiceAndConductStudio, {
      props: {
        documentJson: broken,
        shape: "proving_conduct",
        catalog: cat,
        onChange: (next) => {
          updated = next;
        },
      },
    });
    const text = getByTestId("proving-conduct-audit").textContent ?? "";
    expect(text).toContain("INCOMPATIBLE_CARGO_STOWAGE");
    expect(text).toContain("CARGO_EXCEEDS_MASS_LIMIT");
    expect(text).toContain("ORPHAN_ROLE_CASE");

    await fireEvent.click(getByRole("button", { name: /Repair Conduct Matrix & Cargo Bounds/i }));
    expect(updated).not.toBeNull();
    const healed = auditProvingConduct(updated!, cat);
    expect(healed.errorCount).toBe(0);
    expect(healed.warningCount).toBe(0);
    expect(healed.conductScore).toBe(100);
  });

  it("adds and removes relay concession governments and proving conduct cases with cleanup", async () => {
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

    // Proving conduct add/remove case + single-case guard
    let conductDoc: JsonValue = {
      format: 1,
      name: "safe_conduct.test",
      escort: "tacsim.unit.line_tank",
      carrier: "tacsim.unit.conduct_carrier",
      cargo: {
        compartment: "cargo",
        accepts: ["stow.bulk"],
        limits: { "si.mass_kg": 2000, "si.volume_l": 4000 },
        commodity: "metals",
        quantity: 1,
        grade: 50,
      },
      seeds: [2350],
      maximum_ms: 60000,
      cases: ["convoy"],
      escort_cases: ["convoy"],
      transit_cases: ["convoy"],
    };
    await rerender({
      documentJson: conductDoc,
      shape: "proving_conduct",
      catalog: makeCatalog(),
      onChange: (next) => {
        conductDoc = next;
      },
    });
    expect((getByRole("button", { name: "Remove conduct case convoy" }) as HTMLButtonElement).disabled).toBe(true);
    await fireEvent.input(getByLabelText("New proving conduct case"), { target: { value: "ambush_ridge" } });
    await fireEvent.click(getByRole("button", { name: "+ Add Case" }));
    expect((conductDoc as { cases: string[]; transit_cases: string[] }).cases).toEqual(["convoy", "ambush_ridge"]);
    expect((conductDoc as { transit_cases: string[] }).transit_cases).toContain("ambush_ridge");

    await rerender({
      documentJson: conductDoc,
      shape: "proving_conduct",
      catalog: makeCatalog(),
      onChange: (next) => {
        conductDoc = next;
      },
    });
    await fireEvent.click(getByRole("button", { name: "Remove conduct case ambush_ridge" }));
    expect((conductDoc as { cases: string[]; transit_cases: string[] }).cases).toEqual(["convoy"]);
    expect((conductDoc as { transit_cases: string[] }).transit_cases).not.toContain("ambush_ridge");
  });
});
