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

  it("duplicates and removes raider parties, edits ramp coordinates, and edits the proving scenarios without changing the set", async () => {
    let raiderDoc: JsonValue = {
      schema: 5,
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

    const { rerender } = render(CatalogStudio, {
      props: {
        documentJson: raiderDoc,
        catalog: emptyCatalog(),
        onChange: (next: JsonValue) => {
          raiderDoc = next;
        },
      },
    });

    // Single raider party cannot be removed; duplicating creates unique copy and allows removal
    expect((screen.getByRole("button", { name: "Remove Party" }) as HTMLButtonElement).disabled).toBe(true);
    await fireEvent.click(screen.getByRole("button", { name: "Duplicate Party" }));
    const dupParties = (raiderDoc as { raiders: Array<{ id: string; label: string }> }).raiders;
    expect(dupParties).toHaveLength(2);
    expect(dupParties[1]!.id).toBe("tacsim.raider.ahuna_skulks_copy");
    expect(dupParties[1]!.label).toBe("Skulk raiders (Copy)");

    await rerender({
      documentJson: raiderDoc,
      catalog: emptyCatalog(),
      onChange: (next: JsonValue) => {
        raiderDoc = next;
      },
    });
    await fireEvent.input(screen.getByLabelText("Ramp cell X"), { target: { value: "30" } });
    expect((raiderDoc as { raiders: Array<{ carrier: { ramp: number[] } }> }).raiders[1]!.carrier.ramp[0]).toBe(30);

    await fireEvent.click(screen.getByRole("button", { name: "Remove Party" }));
    expect((raiderDoc as { raiders: unknown[] }).raiders).toHaveLength(1);

    // The server fixes the set of proving scenarios, so nothing here adds, renames or removes one (53a B-197).
    let scDoc: JsonValue = {
      format: 1,
      ground: "tacsim.arena.proving_ground",
      chassis: { I: "tacsim.unit.line_tank", II: "tacsim.unit.line_tank", III: "tacsim.unit.heavy_mk1" },
      scenarios: [
        { name: "duel", mode: "skirmish", red: [[100, 97], [102, 99]], blue: [[150, 97]] },
      ],
    };
    await rerender({
      documentJson: scDoc,
      catalog: emptyCatalog(),
      onChange: (next: JsonValue) => {
        scDoc = next;
      },
    });
    for (const name of ["Duplicate Scenario", "Remove Scenario", "Add Formation Preset"]) {
      expect(screen.queryByRole("button", { name })).toBeNull();
    }
    expect(screen.queryByLabelText("Scenario Name")).toBeNull();
    expect(screen.getByTestId("scenarios-audit").textContent).toContain("INVALID_SCENARIO_SET");
    expect((screen.getByRole("button", { name: "Remove Blue spawn 1" }) as HTMLButtonElement).disabled).toBe(true);

    await fireEvent.click(screen.getByRole("button", { name: "Remove Red spawn 2" }));
    expect((scDoc as { scenarios: Array<{ red: unknown[] }> }).scenarios[0]!.red).toHaveLength(1);

    await fireEvent.change(screen.getByLabelText("Scenario Mode"), { target: { value: "hold" } });
    expect((scDoc as { scenarios: Array<{ name: string; mode: string }> }).scenarios.map((s) => `${s.name} ${s.mode}`)).toEqual([
      "duel hold",
    ]);
  });

  it("stamps raider wave presets with live threat budget telemetry", async () => {
    let raiderDoc: JsonValue = {
      schema: 5,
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
          director: { presence_flights: 3, ore_kg: 1000, cooldown_ic_s: 43200, threat: 1 },
        },
      ],
    };

    const { rerender } = render(CatalogStudio, {
      props: {
        documentJson: raiderDoc,
        catalog: emptyCatalog(),
        onChange: (next: JsonValue) => {
          raiderDoc = next;
        },
      },
    });

    const waveSelect = screen.getByLabelText("Raider wave preset") as HTMLSelectElement;
    await fireEvent.change(waveSelect, { target: { value: "heavy_siege_line" } });
    await fireEvent.click(screen.getByRole("button", { name: "Stamp Raider Wave" }));
    const parties = (raiderDoc as { raiders: Array<{ id: string; units: unknown[] }> }).raiders;
    expect(parties).toHaveLength(2);
    expect(parties[1]!.id).toBe("tacsim.raider.heavy_siege_line");
    expect(parties[1]!.units).toHaveLength(6);

    await rerender({
      documentJson: raiderDoc,
      catalog: emptyCatalog(),
      onChange: (next: JsonValue) => {
        raiderDoc = next;
      },
    });
    expect(screen.getByTestId("raider-budget-bar").textContent).toContain("4788 (extreme)");
  });

  it("applies space picket engagement vector presets and simulates weapon-range intercept envelopes", async () => {
    let picketDoc: JsonValue = {
      corvette: {
        commander: "Picket",
        organization: "Republic Customs",
        hull_name: "Corvette",
        unit: "tacsim.unit.corvette",
        overlay: "tacsim.unit.corvette",
        doctrine: "kirkwood_picket",
        doctrine_sha256: "a".repeat(64),
        pos_m: [-6000, 400, 0],
        vel_mmps: [13800, 0, 0],
      },
      raider: {
        commander: "Raider",
        organization: "Kirkwood Corsairs",
        hull_name: "Belt Raider",
        unit: "tacsim.unit.raider_heavy",
        overlay: "tacsim.unit.raider_heavy",
        doctrine: "belt_raider",
        doctrine_sha256: "b".repeat(64),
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
        doctrine_sha256: "c".repeat(64),
        pos_m: [18000, 0, 0],
        vel_mmps: [-20000, 0, 0],
      },
      drone: { doctrine: "drone_mining", doctrine_sha256: "d".repeat(64) },
    };

    const { rerender } = render(CatalogStudio, {
      props: {
        documentJson: picketDoc,
        catalog: emptyCatalog(),
        onChange: (next: JsonValue) => {
          picketDoc = next;
        },
      },
    });

    expect(screen.getByTestId("picket-engagement-sim").textContent).toContain("point blank merge");
    expect(screen.getByTestId("picket-engagement-sim").textContent).toContain("3610.1s");

    await fireEvent.click(screen.getByRole("button", { name: "Long Intercept" }));
    await rerender({
      documentJson: picketDoc,
      catalog: emptyCatalog(),
      onChange: (next: JsonValue) => {
        picketDoc = next;
      },
    });
    expect(screen.getByTestId("picket-engagement-sim").textContent).toContain("laser brawl");
    expect(screen.getByTestId("picket-engagement-sim").textContent).toContain("1257.2s");
    expect(screen.getByTestId("picket-engagement-sim").textContent).toContain("3762s");
  });

  it("renders campaign escalation curve diagnostics as advice, with no tool that rewrites the schedules", async () => {
    const raiderDoc: JsonValue = {
      schema: 5,
      raiders: [
        {
          id: "raider_heavy",
          label: "Bastion Spearhead",
          leader: "Vex Korin",
          organization: "Red Bastion Reavers",
          resolve_permille: 800,
          site: "ahuna_port",
          carrier: { unit: "tacsim.unit.dray", name: "Bastion Barge", cell: [32, 0], heading_mdeg: 90000, ramp: [35, 0] },
          units: [
            { unit: "tacsim.unit.heavy_mk1", name: "Bastion One", heading_mdeg: 90000 },
            { unit: "tacsim.unit.heavy_mk1", name: "Bastion Two", heading_mdeg: 90000 },
            { unit: "tacsim.unit.line_tank", name: "Escort One", heading_mdeg: 90000 },
            { unit: "tacsim.unit.line_tank", name: "Escort Two", heading_mdeg: 90000 },
          ],
          director: { presence_flights: 2, ore_kg: 1000, cooldown_ic_s: 1800, threat: 2 },
        },
        {
          id: "raider_scout",
          label: "Outrider Probe",
          leader: "Dario Kest",
          organization: "Belt Outriders",
          resolve_permille: 400,
          site: "ahuna_port",
          carrier: { unit: "tacsim.unit.dray", name: "Outrider Skiff", cell: [24, 0], heading_mdeg: 90000, ramp: [27, 0] },
          units: [
            { unit: "tacsim.unit.line_tank", name: "Scout One", heading_mdeg: 90000 },
            { unit: "tacsim.unit.line_tank", name: "Scout Two", heading_mdeg: 90000 },
          ],
          director: { presence_flights: 1, ore_kg: 500, cooldown_ic_s: 28800, threat: 2 },
        },
        {
          id: "raider_mid",
          label: "Picket Lance",
          leader: "Sora Lind",
          organization: "Iron Picket Guild",
          resolve_permille: 500,
          site: "ahuna_port",
          carrier: { unit: "tacsim.unit.dray", name: "Picket Barge", cell: [28, 4], heading_mdeg: 90000, ramp: [31, 4] },
          units: [
            { unit: "tacsim.unit.line_tank", name: "Picket One", heading_mdeg: 90000 },
            { unit: "tacsim.unit.line_tank", name: "Picket Two", heading_mdeg: 90000 },
            { unit: "tacsim.unit.heavy_mk1", name: "Picket Hammer", heading_mdeg: 90000 },
          ],
          director: { presence_flights: 2, ore_kg: 1000, cooldown_ic_s: 36000, threat: 3 },
        },
      ],
    };

    render(CatalogStudio, {
      props: { documentJson: raiderDoc, catalog: emptyCatalog(), onChange: () => {} },
    });

    const curveBefore = screen.getByTestId("raider-campaign-curve");
    expect(curveBefore.textContent).toContain("48%");
    expect(curveBefore.textContent).not.toContain("Grade");
    expect(curveBefore.textContent).toContain("INVERTED_THREAT_GATE");
    expect(curveBefore.textContent).toContain("DIFFICULTY_SPIKE");
    expect(curveBefore.textContent).toContain("COOLDOWN_STARVATION");
    expect(curveBefore.textContent).toContain("DUPLICATE_DIRECTOR_GATE");

    expect(screen.queryByRole("button", { name: /Auto-Tune/ })).toBeNull();
    expect(screen.queryByTestId("encounter-suite-heal-btn")).toBeNull();
  });

  it("shows what a heal would change before it changes anything, and gives a score with no letter", async () => {
    let scDoc: JsonValue = {
      format: 2,
      ground: "tacsim.arena.proving_ground",
      chassis: { I: "tacsim.unit.line_tank", II: "tacsim.unit.line_tank", III: "tacsim.unit.heavy_mk1" },
      scenarios: ["duel", "muster", "hold"].map((name) => ({
        name,
        mode: name === "hold" ? "hold" : "skirmish",
        red: [],
        blue: [],
      })),
    };
    const props = () => ({
      documentJson: scDoc,
      catalog: emptyCatalog(),
      onChange: (next: JsonValue) => {
        scDoc = next;
      },
    });
    const { rerender } = render(CatalogStudio, { props: props() });

    const bar = screen.getByTestId("encounter-suite-readiness-bar");
    expect(bar.textContent).toMatch(/Advice score:\s+84%/);
    expect(bar.textContent).not.toContain("Grade");

    await fireEvent.click(screen.getByTestId("encounter-suite-heal-btn"));
    expect(screen.getByTestId("heal-preview").textContent).toContain("format");
    expect((scDoc as { format: number }).format).toBe(2);
    await fireEvent.click(screen.getByTestId("heal-cancel-btn"));
    expect((scDoc as { format: number }).format).toBe(2);

    await fireEvent.click(screen.getByTestId("encounter-suite-heal-btn"));
    await fireEvent.click(screen.getByTestId("heal-accept-btn"));
    expect((scDoc as { format: number }).format).toBe(1);
    await rerender(props());
    expect(screen.getByTestId("encounter-suite-readiness-bar").textContent).toContain("100%");
    expect(screen.queryByTestId("encounter-suite-heal-btn")).toBeNull();
  });

  it("renders multi-pack Encounter Portfolio Matrix bar across active + staged encounter pillars and exports Markdown", async () => {
    const raidersDoc: JsonValue = {
      schema: 5,
      raiders: [
        {
          id: "tacsim.raider.probe",
          label: "Probe",
          leader: "Maren",
          organization: "Belt",
          resolve_permille: 450,
          site: "ahuna_port",
          carrier: { unit: "tacsim.unit.dray", name: "Barge", cell: [24, 0], heading_mdeg: 90000, ramp: [26, 0] },
          units: [{ unit: "tacsim.unit.scout_mk1", name: "Scout One", heading_mdeg: 90000 }],
          director: { presence_flights: 1, ore_kg: 500, cooldown_ic_s: 21600, threat: 1 },
        },
      ],
    };
    const picketDoc: JsonValue = {
      corvette: {
        commander: "Picket",
        organization: "Republic Customs",
        hull_name: "Corvette",
        unit: "tacsim.unit.corvette",
        overlay: "tacsim.unit.corvette",
        doctrine: "kirkwood_picket",
        doctrine_sha256: "a".repeat(64),
        pos_m: [-6000, 400, 0],
        vel_mmps: [13800, 0, 0],
      },
      raider: {
        commander: "Raider",
        organization: "Corsairs",
        hull_name: "Belt Raider",
        unit: "tacsim.unit.raider_heavy",
        overlay: "tacsim.unit.raider_heavy",
        doctrine: "belt_raider",
        doctrine_sha256: "b".repeat(64),
        pos_m: [120000, 0, 0],
        vel_mmps: [-20000, 0, 0],
      },
      drone: { doctrine: "drone_mining", doctrine_sha256: "d".repeat(64) },
    };

    render(CatalogStudio, {
      props: {
        documentJson: raidersDoc,
        catalog: emptyCatalog(),
        stagedFiles: [
          {
            id: "space.picket_cast",
            repoPath: "crates/tacsim/content/space/picket_cast.json",
            baselineDoc: null,
            currentDoc: picketDoc,
            checked: true,
            digest: null,
            refusals: [],
            cascade: false,
            latchedVersion: null,
            preserveHistorical: false,
          },
        ],
        onChange: () => {},
      },
    });

    const portBar = screen.getByTestId("encounter-portfolio-matrix-bar");
    expect(portBar.textContent).toContain("Encounter Portfolio:");
    expect(portBar.textContent).toContain("2 pack(s)");
    expect(portBar.textContent).toContain("2/3 pillars");
    expect(portBar.textContent).toContain("4 hull(s)");
    expect(portBar.textContent).not.toContain("Grade");

    await fireEvent.click(screen.getByTestId("copy-encounter-portfolio-md-btn"));
    expect(screen.getByTestId("encounter-portfolio-copy-note").textContent).toContain("Encounter Matrix (.md)");
  });
});
