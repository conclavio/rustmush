// @vitest-environment jsdom
import fs from "node:fs";
import path from "node:path";
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../lib/proto";
import {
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
});
