// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import type { JsonValue } from "$lib/proto";
import { emptyCatalog } from "$lib/content/store";
import CorridorStudio from "./CorridorStudio.svelte";

function makeOuterBodiesPack(): JsonValue {
  return {
    manifest: { id: "tacsim.sky.outer_bodies", version: 1, kind: "rules_definition" },
    entries: {
      ceres_halo: {
        kind: "body",
        def: {
          outer_kind: "asteroid_cluster",
          orbit_au: 2.86563,
          period_days: 1681.861,
          phase_deg_at_epoch: 10,
          radius_km: 500,
          surface_mg: 1,
          zone: "core",
          ore_families: ["ice_ore", "metal_ore"],
          spectral_classes: ["c_type"],
          elements: [
            [73794240000, 2.767, 0.077, 10.53, 75.5, 82.0, 308.5, 0.214],
          ],
        },
      },
      uranus: {
        kind: "body",
        def: {
          outer_kind: "planet",
          orbit_au: 20.025,
          period_days: 30705.9,
          phase_deg_at_epoch: 190,
          radius_km: 25362,
          surface_mg: 887,
          elements: [
            [73794240000, 20.025, 0.047, 0.77, 74.0, 96.9, 142.2, 0.0117],
          ],
        },
      },
    },
  };
}

describe("CorridorStudio OuterBodiesStudio view", () => {
  it("renders orbital ephemeris orrery, flip-burn transit planner, and toggles asteroid cluster ores", async () => {
    const onChange = vi.fn();
    const { getByRole, getByText } = render(CorridorStudio, {
      props: {
        documentJson: makeOuterBodiesPack(),
        catalog: emptyCatalog(),
        onChange,
      },
    });

    expect(getByText(/Orbital Ephemeris Orrery/i)).toBeTruthy();
    expect(getByText(/Flip-Burn Transit Planner/i)).toBeTruthy();
    expect(getByText(/Best Window/i)).toBeTruthy();
    expect(getByText(/Propellant:/i)).toBeTruthy();

    await fireEvent.click(getByRole("button", { name: "strategic_ore" }));
    expect(onChange).toHaveBeenCalledTimes(1);
  });

  it("adds, duplicates, edits orbital/physical fields, and removes outer bodies with parent-dependency guards", async () => {
    let currentDoc = makeOuterBodiesPack();
    const onChange = vi.fn((next: JsonValue) => {
      currentDoc = next;
    });
    const { getByRole, getByLabelText, rerender } = render(CorridorStudio, {
      props: {
        documentJson: currentDoc,
        catalog: emptyCatalog(),
        onChange,
      },
    });

    // Add a new moon orbiting Jupiter
    await fireEvent.input(getByLabelText("New outer body id"), { target: { value: "callisto" } });
    await fireEvent.change(getByLabelText("New outer body kind"), { target: { value: "moon" } });
    await fireEvent.click(getByRole("button", { name: "+ Add Body" }));
    const entriesAfterAdd = (currentDoc as { entries: Record<string, { def: { outer_kind: string; parent?: string } }> }).entries;
    expect(entriesAfterAdd.callisto).toBeTruthy();
    expect(entriesAfterAdd.callisto!.def.outer_kind).toBe("moon");
    expect(entriesAfterAdd.callisto!.def.parent).toBe("jupiter");

    // Duplicate currently active body (callisto or ceres_halo) -> creates *_copy shifted by +15 deg
    await rerender({ documentJson: currentDoc, catalog: emptyCatalog(), onChange });
    await fireEvent.click(getByRole("button", { name: "Duplicate Body" }));
    const keysAfterDup = Object.keys((currentDoc as { entries: Record<string, unknown> }).entries);
    expect(keysAfterDup.some((k) => k.endsWith("_copy"))).toBe(true);

    // Edit Orbit AU & recompute Keplerian period on heliocentric ceres_halo
    await rerender({ documentJson: currentDoc, catalog: emptyCatalog(), onChange });
    await fireEvent.change(getByLabelText("Body parent"), { target: { value: "" } });
    await rerender({ documentJson: currentDoc, catalog: emptyCatalog(), onChange });
    await fireEvent.change(getByLabelText("Orbit AU"), { target: { value: "4" } });
    await rerender({ documentJson: currentDoc, catalog: emptyCatalog(), onChange });
    await fireEvent.click(getByRole("button", { name: "Kepler" }));
    const countBeforeRemove = Object.keys((currentDoc as { entries: Record<string, unknown> }).entries).length;
    await rerender({ documentJson: currentDoc, catalog: emptyCatalog(), onChange });
    await fireEvent.click(getByRole("button", { name: "Remove Body" }));
    expect(Object.keys((currentDoc as { entries: Record<string, unknown> }).entries).length).toBe(
      countBeforeRemove - 1,
    );
  });

  it("stamps outer body archetype presets and displays clickable Dray tankage transfer matrix", async () => {
    let currentDoc = makeOuterBodiesPack();
    const onChange = vi.fn((next: JsonValue) => {
      currentDoc = next;
    });
    const { getByRole, getByLabelText, getByTestId, rerender } = render(CorridorStudio, {
      props: {
        documentJson: currentDoc,
        catalog: emptyCatalog(),
        onChange,
      },
    });

    await fireEvent.change(getByLabelText("Outer body preset"), {
      target: { value: "trojan_ice_cluster" },
    });
    await fireEvent.click(getByRole("button", { name: "Stamp Preset Body" }));
    const entries = (currentDoc as { entries: Record<string, { def: { zone: string } }> }).entries;
    expect(entries.trojan_ice_cluster).toBeTruthy();
    expect(entries.trojan_ice_cluster!.def.zone).toBe("frontier");

    await rerender({ documentJson: currentDoc, catalog: emptyCatalog(), onChange });
    const matrixEl = getByTestId("outer-transfer-matrix");
    expect(matrixEl.textContent).toContain("Reachable on 80t Dray tank:");
    expect(matrixEl.textContent).toContain("trojan_ice_cluster");

    const circuitEl = getByTestId("outer-mining-circuit");
    expect(circuitEl.textContent).toContain("Mining Circuit");
    expect(circuitEl.textContent).toContain("ceres_halo -> trojan_ice_cluster -> ceres_halo");
    expect(circuitEl.textContent).toContain("ice_ore");
  });

  it("shows each change of a heal, and makes it only when the author accepts", async () => {
    let currentDoc = makeOuterBodiesPack();
    const onChange = vi.fn((next: JsonValue) => {
      currentDoc = next;
    });
    const { getByTestId, queryByTestId, rerender } = render(CorridorStudio, {
      props: {
        documentJson: currentDoc,
        catalog: emptyCatalog(),
        onChange,
      },
    });

    const bar = getByTestId("outer-bodies-readiness-bar");
    expect(bar.textContent).toContain("Advice score:");
    expect(bar.textContent).not.toMatch(/Grade|[Rr]eady/);
    expect(bar.textContent).toContain("2/4 ores");

    await fireEvent.click(getByTestId("outer-bodies-heal-btn"));
    expect(getByTestId("heal-preview").textContent).toContain("epoch_ic");
    expect(onChange).not.toHaveBeenCalled();
    await fireEvent.click(getByTestId("heal-cancel-btn"));
    expect(queryByTestId("heal-preview")).toBeNull();
    expect(onChange).not.toHaveBeenCalled();

    await fireEvent.click(getByTestId("outer-bodies-heal-btn"));
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);

    await rerender({ documentJson: currentDoc, catalog: emptyCatalog(), onChange });
    // The heal does not add ore families or bodies.
    expect(getByTestId("outer-bodies-readiness-bar").textContent).toContain("2/4 ores");
    expect(queryByTestId("outer-bodies-heal-btn")).toBeNull();
  });

  it("makes the orbit of a body with many rows read-only", async () => {
    const doc = makeOuterBodiesPack();
    const { ceres_halo } = (doc as { entries: Record<string, { def: { elements: number[][] } }> }).entries;
    ceres_halo!.def.elements.push([73809878400, 2.766, 0.077, 10.53, 75.5, 82.0, 347.4, 0.214]);
    const { getByLabelText, getByText } = render(CorridorStudio, {
      props: { documentJson: doc, catalog: emptyCatalog(), onChange: vi.fn() },
    });
    await fireEvent.click(getByText("Physical & Mining Profile — ceres_halo"));
    for (const label of ["Orbit AU", "Period days", "Epoch phase deg"]) {
      expect((getByLabelText(label) as HTMLInputElement).disabled, label).toBe(true);
    }
    expect((getByLabelText("Radius km") as HTMLInputElement).disabled).toBe(false);
  });
});
