// @vitest-environment jsdom
import { fireEvent, render, screen } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import type { JsonValue } from "$lib/proto";
import { emptyCatalog } from "$lib/content/store";
import ArenaPanel from "./ArenaPanel.svelte";

function makeArenaDoc(): JsonValue {
  return {
    manifest: { id: "tacsim.pack.proving_ground", version: 5, kind: "campaign_seed" },
    entries: {
      "tacsim.arena.proving_ground": {
        kind: "arena",
        def: {
          label: "The Proving Ground",
          pack: "tacsim.proving_ground",
          region: "region.proving_ground",
          cols: 256,
          rows: 256,
          cell_cm: 1000,
          entry_zones: [
            { team: "red", x0: 0, y0: 0, x1: 15, y1: 255 },
            { team: "blue", x0: 240, y0: 0, x1: 255, y1: 255 },
          ],
          key_spots: [{ name: "The Crossroads", x: 129, y: 97 }],
          waypoints: {
            nodes: [
              { id: "muster_red", x: 6, y: 97 },
              { id: "xroads", x: 129, y: 97 },
              { id: "muster_blue", x: 249, y: 97 },
            ],
            edges: [
              ["muster_red", "xroads"],
              ["xroads", "muster_blue"],
            ],
          },
          modes: [
            { mode: "hold", spot: "The Crossroads", radius_cells: 6, hold_ms: 120000 },
          ],
          tanks: [
            { id: "red_1", name: "Red Tank 1", team: "red", x: 6, y: 97, heading_mdeg: 90000, unit: "tacsim.unit.line_tank" },
            { id: "red_2", name: "Red Tank 2", team: "red", x: 6, y: 95, heading_mdeg: 90000, unit: "tacsim.unit.line_tank" },
            { id: "blue_1", name: "Blue Tank 1", team: "blue", x: 249, y: 97, heading_mdeg: 270000, unit: "tacsim.unit.line_tank" },
          ],
        },
      },
    },
  };
}

describe("ArenaPanel, the arena beside the map studio's map", () => {
  it("renders the hold objective with its distance symmetry, and mirrors Red to Blue spawns", async () => {
    const onChange = vi.fn();
    const { getByRole, getByText } = render(ArenaPanel, {
      props: {
        doc: makeArenaDoc(),
        catalog: emptyCatalog(),
        onChange,
      },
    });

    expect(getByText(/Hold Objective & Distance Symmetry/i)).toBeTruthy();

    await fireEvent.click(
      getByRole("button", { name: /Mirror Red to Blue Spawns/i }),
    );
    expect(onChange).toHaveBeenCalledTimes(1);

    await fireEvent.click(getByRole("button", { name: /Add Node/i }));
    expect(onChange).toHaveBeenCalledTimes(2);

    const radiusInput = getByRole("spinbutton", { name: /Hold mode 1 radius cells/i });
    await fireEvent.change(radiusInput, { target: { value: "8" } });
    expect(onChange).toHaveBeenCalledTimes(3);
  });

  it("adds/removes key spots, waypoints, hold modes, and team spawns with canonical safety guards", async () => {
    const onChange = vi.fn();
    const { getByRole, rerender } = render(ArenaPanel, {
      props: {
        doc: makeArenaDoc(),
        catalog: emptyCatalog(),
        onChange,
      },
    });

    // Cannot remove the only key spot referenced by an active mode or the only blue tank
    expect((getByRole("button", { name: /Remove key spot The Crossroads/i }) as HTMLButtonElement).disabled).toBe(true);
    expect((getByRole("button", { name: /Remove spawn blue_1/i }) as HTMLButtonElement).disabled).toBe(true);

    // Add a new key spot ("North Ridge")
    await fireEvent.click(getByRole("button", { name: "Add Spot" }));
    const withSpot = onChange.mock.calls[0]![0] as JsonValue;
    await rerender({ doc: withSpot, catalog: emptyCatalog(), onChange });
    expect((getByRole("button", { name: /Remove key spot North Ridge/i }) as HTMLButtonElement).disabled).toBe(false);

    // Remove the unreferenced key spot
    await fireEvent.click(getByRole("button", { name: /Remove key spot North Ridge/i }));
    const afterRemSpot = onChange.mock.calls[1]![0] as {
      entries: { "tacsim.arena.proving_ground": { def: { key_spots: Array<{ name: string }> } } };
    };
    expect(afterRemSpot.entries["tacsim.arena.proving_ground"].def.key_spots.map((s) => s.name)).toEqual([
      "The Crossroads",
    ]);

    // Remove non-muster waypoint "xroads" and verify incident edges are cleaned up
    await fireEvent.click(getByRole("button", { name: "Remove waypoint xroads" }));
    const afterRemWp = onChange.mock.calls[2]![0] as {
      entries: { "tacsim.arena.proving_ground": { def: { waypoints: { nodes: Array<{ id: string }>; edges: unknown[] } } } };
    };
    expect(afterRemWp.entries["tacsim.arena.proving_ground"].def.waypoints.nodes.map((n) => n.id)).toEqual([
      "muster_red",
      "muster_blue",
    ]);
    expect(afterRemWp.entries["tacsim.arena.proving_ground"].def.waypoints.edges).toHaveLength(0);

    // Add a Blue spawn (places inside Blue entry zone with collision-free ID "blue_2")
    await fireEvent.click(getByRole("button", { name: "+ Blue Spawn" }));
    const withBlue = onChange.mock.calls[3]![0] as {
      entries: { "tacsim.arena.proving_ground": { def: { tanks: Array<{ id: string; team: string; x: number }> } } };
    };
    const blue2 = withBlue.entries["tacsim.arena.proving_ground"].def.tanks.find((t) => t.id === "blue_2");
    expect(blue2).toBeTruthy();
    expect(blue2!.team).toBe("blue");
    expect(blue2!.x).toBeGreaterThanOrEqual(240);

    // B-407: the server refuses a second hold, so the button is off.
    expect((getByRole("button", { name: "+ Hold Mode" }) as HTMLButtonElement).disabled).toBe(true);
  });

  it("applies symmetric arena tactical scenario presets in one click", async () => {
    const onChange = vi.fn();
    const { getByLabelText, getByRole } = render(ArenaPanel, {
      props: {
        doc: makeArenaDoc(),
        catalog: emptyCatalog(),
        onChange,
      },
    });

    const presetSelect = getByLabelText("Arena tactical scenario preset") as HTMLSelectElement;
    await fireEvent.change(presetSelect, { target: { value: "citadel_siege" } });
    await fireEvent.click(getByRole("button", { name: "Apply Scenario Preset" }));

    expect(onChange).toHaveBeenCalledTimes(1);
    const stamped = onChange.mock.calls[0]![0] as {
      entries: {
        "tacsim.arena.proving_ground": {
          def: {
            tanks: Array<{ team: string }>;
            waypoints: { nodes: unknown[]; edges: unknown[] };
            key_spots: Array<{ name: string }>;
          };
        };
      };
    };
    const def = stamped.entries["tacsim.arena.proving_ground"].def;
    expect(def.waypoints.nodes).toHaveLength(7);
    expect(def.waypoints.edges).toHaveLength(10);
    expect(def.tanks.filter((t) => t.team === "red")).toHaveLength(5);
    expect(def.tanks.filter((t) => t.team === "blue")).toHaveLength(5);
    expect(def.key_spots[0]?.name).toBe("Citadel Plaza");
  });

  it("displays Match Fairness contestation windows and auto-balances skewed team spawns & hold duration", async () => {
    const onChange = vi.fn();
    const { getByRole, getByTestId } = render(ArenaPanel, {
      props: {
        doc: makeArenaDoc(),
        catalog: emptyCatalog(),
        onChange,
      },
    });

    const fairBox = getByTestId("arena-match-fairness");
    expect(fairBox.textContent).toContain("Match Fairness: 75%");
    expect(fairBox.textContent).toContain("Contest +118s");

    await fireEvent.click(getByRole("button", { name: "Auto-Balance Fairness" }));
    // It shows what it would move first (Q-53-21).
    expect(onChange).not.toHaveBeenCalled();
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    const balanced = onChange.mock.calls[0]![0] as {
      entries: { "tacsim.arena.proving_ground": { def: { tanks: Array<{ team: string }> } } };
    };
    const tanks = balanced.entries["tacsim.arena.proving_ground"].def.tanks;
    expect(tanks.filter((t) => t.team === "red")).toHaveLength(2);
    expect(tanks.filter((t) => t.team === "blue")).toHaveLength(2);
  });

  it("renders the Arena Readiness bar and offers no full heal", async () => {
    let arenaDoc: JsonValue = makeArenaDoc();
    const { getByTestId, queryByTestId } = render(ArenaPanel, {
      props: {
        doc: arenaDoc,
        catalog: emptyCatalog(),
        onChange: (next: JsonValue) => {
          arenaDoc = next;
        },
      },
    });

    const barBefore = getByTestId("arena-readiness-bar");
    expect(barBefore.textContent).toContain("Arena advice score:");
    expect(barBefore.textContent).not.toContain("score: 100%");

    expect(queryByTestId("arena-heal-full-btn")).toBeNull();
  });

  it("renders multi-pack Arena Playlist Benchmark bar across active and staged arena packs and exports Markdown", async () => {
    const compactArena: JsonValue = {
      manifest: { id: "tacsim.pack.crater_sprint", version: 1, kind: "campaign_seed" },
      entries: {
        "tacsim.arena.crater_sprint": {
          kind: "arena",
          def: {
            label: "Crater Sprint",
            pack: "tacsim.crater_sprint",
            region: "region.crater_sprint",
            cols: 160,
            rows: 160,
            cell_cm: 1000,
            entry_zones: [
              { team: "red", x0: 0, y0: 0, x1: 10, y1: 159 },
              { team: "blue", x0: 149, y0: 0, x1: 159, y1: 159 },
            ],
            key_spots: [{ name: "The Crossroads", x: 80, y: 80 }],
            waypoints: {
              nodes: [
                { id: "muster_red", x: 5, y: 80 },
                { id: "xroads", x: 80, y: 80 },
                { id: "muster_blue", x: 154, y: 80 },
              ],
              edges: [
                ["muster_red", "xroads"],
                ["xroads", "muster_blue"],
              ],
            },
            modes: [{ mode: "hold", spot: "The Crossroads", radius_cells: 6, hold_ms: 60000 }],
            tanks: [
              { id: "red_1", name: "Red Scout 1", team: "red", x: 5, y: 80, heading_mdeg: 90000, unit: "tacsim.unit.scout_mk1" },
              { id: "blue_1", name: "Blue Scout 1", team: "blue", x: 154, y: 80, heading_mdeg: 270000, unit: "tacsim.unit.scout_mk1" },
            ],
          },
        },
      },
    };

    const { getByTestId } = render(ArenaPanel, {
      props: {
        doc: makeArenaDoc(),
        catalog: emptyCatalog(),
        stagedFiles: [
          {
            id: "tacsim.pack.crater_sprint",
            repoPath: "crates/tacsim/content/arenas/crater_sprint.json",
            baselineDoc: null,
            currentDoc: compactArena,
            checked: true,
            digest: null,
            refusals: [],
            cascade: false,
            latchedVersion: null,
            preserveHistorical: false,
          },
        ],
        onChange: vi.fn(),
      },
    });

    const benchBar = getByTestId("arena-suite-benchmark-bar");
    expect(benchBar.textContent).toContain("Playlist advice score:");
    expect(benchBar.textContent).toContain("2 map(s)");
    expect(benchBar.textContent).toContain("Scales 2/3");
    expect(benchBar.textContent).toContain("Pacings 2/3");
    expect(benchBar.textContent).toContain("2 hull(s)");

    await fireEvent.click(getByTestId("copy-arena-suite-md-btn"));
    expect(getByTestId("arena-suite-copy-note").textContent).toContain("Playlist Benchmark (.md)");
  });

  it("renames a key spot with the hold there, and says why a name is not taken", async () => {
    const onChange = vi.fn();
    render(ArenaPanel, { props: { doc: makeArenaDoc(), onChange } });
    const name = screen.getByLabelText("Name of spot The Crossroads") as HTMLInputElement;
    await fireEvent.change(name, { target: { value: "RA" } });
    expect(onChange).not.toHaveBeenCalled();
    expect(screen.getByRole("alert").textContent).toContain("designator");
    expect(name.value).toBe("The Crossroads");
    await fireEvent.change(name, { target: { value: "Old Gate" } });
    const text = JSON.stringify(onChange.mock.calls[0]![0]);
    expect(text).not.toContain("The Crossroads");
    expect(text).toContain('"spot":"Old Gate"');
  });

  it("takes every unit that ships, and the hold off the ground", async () => {
    const onChange = vi.fn();
    render(ArenaPanel, { props: { doc: makeArenaDoc(), onChange } });
    await fireEvent.change(screen.getByLabelText("Spawn red_1 unit"), { target: { value: "tacsim.unit.heavy_mk1" } });
    expect(JSON.stringify(onChange.mock.calls[0]![0])).toContain("tacsim.unit.heavy_mk1");
    await fireEvent.click(screen.getByRole("button", { name: "Remove hold mode 1" }));
    expect(JSON.stringify(onChange.mock.calls[1]![0])).not.toContain('"modes"');
  });

  it("opens a file that names two spots and two spawns alike", () => {
    const doc = JSON.parse(JSON.stringify(makeArenaDoc()).replace('"red_2"', '"red_1"')) as any;
    const def = doc.entries["tacsim.arena.proving_ground"].def;
    def.key_spots.push({ ...def.key_spots[0] });
    render(ArenaPanel, { props: { doc, onChange: vi.fn() } });
    expect(screen.getAllByLabelText("Name of spot The Crossroads")).toHaveLength(2);
    expect(screen.getAllByLabelText("Spawn red_1 unit")).toHaveLength(2);
  });
});

describe("ArenaPanel road timing and graph healer", () => {
  it("renders road timing diagnostics and heals split waypoint graph + out-of-zone spawn", async () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.pack.mars_canyon", version: 1 },
      entries: {
        "tacsim.arena.mars_canyon": {
          kind: "arena",
          def: {
            label: "Mars Canyon",
            cols: 256,
            rows: 256,
            cell_cm: 1000,
            entry_zones: [
              { team: "red", x0: 0, y0: 0, x1: 15, y1: 255 },
              { team: "blue", x0: 240, y0: 0, x1: 255, y1: 255 },
            ],
            key_spots: [{ name: "The Crossroads", x: 128, y: 100 }],
            waypoints: {
              nodes: [
                { id: "muster_red", x: 8, y: 100 },
                { id: "xroads", x: 128, y: 100 },
                { id: "muster_blue", x: 248, y: 100 },
              ],
              edges: [
                ["muster_red", "xroads"],
                ["xroads", "ghost"],
              ],
            },
            modes: [{ mode: "hold", spot: "The Crossroads", radius_cells: 6, hold_ms: 120000 }],
            tanks: [
              { id: "red_1", name: "Red 1", team: "red", x: 55, y: 100, heading_mdeg: 90000, unit: "tacsim.unit.line_tank" },
              { id: "blue_1", name: "Blue 1", team: "blue", x: 248, y: 100, heading_mdeg: 270000, unit: "tacsim.unit.line_tank" },
            ],
          },
        },
      },
    };
    const onChange = vi.fn();

    render(ArenaPanel, { props: { doc, onChange } });

    const box = screen.getByTestId("arena-route-audit");
    expect(box.textContent).toContain("DANGLING_WAYPOINT_EDGE");
    expect(box.textContent).toContain("DISCONNECTED_WAYPOINT_COMPONENT");
    expect(box.textContent).toContain("SPAWN_OUTSIDE_ENTRY_ZONE");

    await fireEvent.click(
      screen.getByRole("button", { name: /Heal Waypoint Graph & Spawns/i }),
    );
    await fireEvent.click(document.querySelector('[data-testid="heal-accept-btn"]')!);
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = onChange.mock.calls[0]?.[0] as Record<string, Record<string, Record<string, Record<string, unknown>>>>;
    const def = updated.entries?.["tacsim.arena.mars_canyon"]?.def;
    const tanks = def?.tanks as Array<Record<string, number>>;
    expect(tanks[0]?.x).toBe(15);
    const wp = def?.waypoints as Record<string, unknown>;
    const edges = wp?.edges as Array<[string, string]>;
    // No road is invented, and the edge to an unknown waypoint is for the author.
    expect(edges).toEqual([["muster_red", "xroads"], ["xroads", "ghost"]]);
  });
});
