// @vitest-environment jsdom
import { describe, expect, it } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import CatalogStudio from "./CatalogStudio.svelte";
import { emptyCatalog } from "$lib/content/store";
import type { JsonValue } from "$lib/proto";

describe("CatalogStudio Encounter & Scenario Visualizers", () => {
  it("renders frontier raiders drop-zone map and adds armed hulls", async () => {
    let latestDoc: JsonValue = {
      schema: 5,
      brief: "Raiders",
      raiders: [
        {
          id: "tacsim.raider.ahuna_skulks",
          label: "Skulk raiders",
          leader: "Varga Teodor",
          organization: "Skulk Syndicate",
          resolve_permille: 400,
          site: "ahuna_port",
          carrier: { unit: "tacsim.unit.dray", name: "Skulk Barge", cell: [28, -2], heading_mdeg: 90000, ramp: [31, -2] },
          units: [{ unit: "tacsim.unit.line_tank", name: "Skulk One", heading_mdeg: 90000 }],
          director: { presence_flights: 3, ore_kg: 1000, cooldown_ic_s: 43200, threat: 2 },
        },
      ],
    };

    render(CatalogStudio, {
      props: {
        documentJson: latestDoc,
        catalog: emptyCatalog(),
        onChange: (next: JsonValue) => {
          latestDoc = next;
        },
      },
    });

    expect(screen.getByLabelText("Raider carrier drop zone map")).toBeTruthy();
    expect(screen.getByText(/Ramp Reach: 3\/4 cells/)).toBeTruthy();
    await fireEvent.click(screen.getByRole("button", { name: "Add Hull" }));
    const parties = (latestDoc as { raiders: Array<{ units: unknown[] }> }).raiders;
    expect(parties[0]!.units.length).toBe(2);
  });

  it("renders orbital picket intercept radar with closing speed and closest approach", () => {
    const picketDoc: JsonValue = {
      corvette: {
        commander: "Customs Picket Commander",
        organization: "Republic Customs",
        hull_name: "Corvette",
        unit: "tacsim.unit.corvette",
        overlay: "tacsim.unit.corvette",
        doctrine: "kirkwood_picket",
        doctrine_sha256: "00dad81833f56d4b97759e0b9081e9487fb03221cbce1e74096488c6ece9d77e",
        pos_m: [-6000, 400, 0],
        vel_mmps: [13800, 0, 0],
      },
      raider: {
        commander: "Kaelen Vane",
        organization: "Kirkwood Corsairs",
        hull_name: "Belt Raider",
        unit: "tacsim.unit.raider_heavy",
        overlay: "tacsim.unit.raider_heavy",
        doctrine: "belt_raider",
        doctrine_sha256: "47ca72c7efdaabd92c741850138258314966394fa9ee501309ce7140f05ccbe4",
        pos_m: [120000, 0, 0],
        vel_mmps: [-20000, 0, 0],
      },
      interdictor: {
        commander: "Interdictor",
        organization: null,
        hull_name: "Interdictor",
        unit: "tacsim.unit.corvette",
        overlay: "tacsim.unit.corvette_interdictor",
        doctrine: "interdictor_patrol",
        doctrine_sha256: "dce6882f4a92a7f69aab1cee83a314e9bcbb458a46e43d94eb0d87d052256eda",
        pos_m: [18000, 0, 0],
        vel_mmps: [-20000, 0, 0],
      },
      drone: {
        doctrine: "drone_mining",
        doctrine_sha256: "f4dc7cde619e84175685b66d228a19c2c66001d114b6d94f70e8d026627eda04",
      },
    };

    render(CatalogStudio, {
      props: {
        documentJson: picketDoc,
        catalog: emptyCatalog(),
        onChange: () => {},
      },
    });

    expect(screen.getByLabelText("Orbital picket intercept radar")).toBeTruthy();
    expect(screen.getByText(/Closing: 33\.8 m\/s/)).toBeTruthy();
  });
});
