// @vitest-environment jsdom
import fs from "node:fs";
import path from "node:path";
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it } from "vitest";
import type { StagedWorkspaceFile } from "../lib/content/workspace-pr";
import type { JsonValue } from "../lib/proto";
import {
  auditPicketCast,
  auditProvingScenarios,
  auditRaidersEncounter,
} from "../lib/content/encounter-studio";
import { emptyCatalog, type CatalogData } from "../lib/content/store";
import EncounterStudio from "./EncounterStudio.svelte";

function loadShipped(relPath: string): JsonValue {
  const full = path.resolve(process.cwd(), "..", "crates", "tacsim", "content", relPath);
  return JSON.parse(fs.readFileSync(full, "utf-8")) as JsonValue;
}

function makeCatalog(): CatalogData {
  return {
    ...emptyCatalog(),
    ports: ["ahuna_port", "urvara_port"].map((id) => ({
      id,
      venue: id,
      location: id,
      area: "",
      rooms: {},
      orgs: [],
      vendors: [],
    })),
    units: [
      "tacsim.unit.dray",
      "tacsim.unit.line_tank",
      "tacsim.unit.heavy_mk1",
      "tacsim.unit.corvette",
      "tacsim.unit.raider_heavy",
    ].map((unit_id) => ({
      pack_id: unit_id,
      repo_path: `units/${unit_id}.json`,
      unit_id,
      label: unit_id,
      class: "vehicle",
      is_ship: unit_id.includes("dray") || unit_id.includes("corvette") || unit_id.includes("raider"),
      total_armor: 400,
      total_internals: 200,
      section_count: 4,
      weapon_count: 1,
      interior_room_count: 1,
      dry_mass_t: 40,
    })),
  };
}

describe("Encounter Studio Cross-Pack Auditors (PR 65) and the heal", () => {
  it("audits shipped field/raiders.json, proving/scenarios.json, and space/picket_cast.json at 100% health", () => {
    const cat = makeCatalog();
    expect(auditRaidersEncounter(loadShipped("field/raiders.json"), cat).encounterScore).toBe(100);
    expect(auditProvingScenarios(loadShipped("proving/scenarios.json"), cat).encounterScore).toBe(100);
    expect(auditPicketCast(loadShipped("space/picket_cast.json"), cat).encounterScore).toBe(100);
  });

  it("repairs a raider's ramp, resolve and heading after the author accepts the changes", async () => {
    const broken: JsonValue = {
      schema: 5,
      raiders: [
        {
          id: "tacsim.raider.test",
          label: "Broken Raiders",
          leader: "Test",
          organization: "Syndicate",
          resolve_permille: 1500,
          site: "ahuna_port",
          carrier: { unit: "tacsim.unit.dray", name: "Barge", cell: [10, 10], ramp: [30, 10] },
          units: [{ unit: "tacsim.unit.line_tank", name: "One", heading_mdeg: -90000 }],
          director: { presence_flights: 3, ore_kg: 1000, cooldown_ic_s: 0, threat: 1 },
        },
      ],
    };
    const cat = makeCatalog();
    let updated: JsonValue | null = null;
    const { getByTestId } = render(EncounterStudio, {
      props: {
        documentJson: broken,
        shape: "raiders_table",
        catalog: cat,
        onChange: (next) => {
          updated = next;
        },
      },
    });
    expect(getByTestId("raiders-audit").textContent).toContain("RAMP_OUT_OF_REACH");
    await fireEvent.click(getByTestId("encounter-suite-heal-btn"));
    expect(updated).toBeNull();
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect(updated).not.toBeNull();
    expect(auditRaidersEncounter(updated!, cat).encounterScore).toBe(100);
  });

  // 53a B-196: the chip said "SHA-256 Valid" from the format of the digest alone.
  it("says whether a picket's pin was checked, and pins a doctrine that the workspace holds", async () => {
    const script: StagedWorkspaceFile = {
      id: "minds/new_tactic.rhai",
      repoPath: "crates/tacsim/content/minds/new_tactic.rhai",
      baselineDoc: null,
      currentDoc: { kind: "mind_script", repo_path: "minds/new_tactic.rhai", sha256: "", source: "fn think(v, c) {}\n" },
      checked: false,
      digest: null,
      refusals: [],
      cascade: false,
      latchedVersion: null,
      preserveHistorical: false,
    };
    let doc = loadShipped("space/picket_cast.json");
    const props = () => ({
      documentJson: doc,
      shape: "picket_cast" as const,
      catalog: makeCatalog(),
      stagedFiles: [script],
      onChange: (next: JsonValue) => {
        doc = next;
      },
    });
    const { getByTestId, getByLabelText, getAllByLabelText, queryByTestId, rerender } = render(EncounterStudio, {
      props: props(),
    });
    const chip = () => getByTestId("picket-digest-raider").textContent!.trim();
    expect(chip()).toBe("Digest not checked");

    await fireEvent.input(getAllByLabelText("Doctrine")[1]!, { target: { value: "new_tactic" } });
    await rerender(props());
    expect(chip()).toBe("Digest matches");
    expect(auditPicketCast(doc, null, { new_tactic: "fn think(v, c) {}\n" }).errorCount).toBe(0);

    // A digest typed over it is out of date, and the heal puts the right one back.
    const pinned = (doc as { raider: { doctrine_sha256: string } }).raider.doctrine_sha256;
    await fireEvent.input(getByLabelText("Doctrine SHA-256 of raider"), { target: { value: "a".repeat(64) } });
    await rerender(props());
    expect(chip()).toBe("Digest out of date");
    await fireEvent.click(getByTestId("encounter-suite-heal-btn"));
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect((doc as { raider: { doctrine_sha256: string } }).raider.doctrine_sha256).toBe(pinned);
    await rerender(props());
    expect(queryByTestId("encounter-suite-heal-btn")).toBeNull();
  });
});
