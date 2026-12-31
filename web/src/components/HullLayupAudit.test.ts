// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import CatalogStudio from "./CatalogStudio.svelte";
import type { JsonValue } from "$lib/proto";
import { emptyCatalog, type UnitCatalogEntry } from "$lib/content/store";
import type { StagedWorkspaceFile } from "$lib/content/workspace-pr";

describe("CatalogStudio Shipyard Hull Layup Parity", () => {
  it("renders hull layup diagnostics and offers no mend for figures that load", async () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.industry.hulls", version: 3 },
      entries: {
        dray: {
          kind: "recipe",
          def: {
            label: "Dray hull",
            output_lots: "pooled",
            inputs: [
              { commodity: "structural_alloys", units: 163 },
              { commodity: "industrial_parts", units: 55 },
            ],
            outputs: [{ commodity: "tacsim.hull_kit.dray", units: 1 }],
            requires: ["tacsim.yard", "tacsim.yard.heavy"],
            work_units: 48,
          },
        },
      },
    };
    const cat = emptyCatalog();
    cat.units = [
      {
        pack_id: "tacsim.pack.dray",
        repo_path: "units/dray.json",
        unit_id: "tacsim.unit.dray",
        label: "Dray-class bulk hauler",
        class: "hauler",
        is_ship: true,
        total_armor: 570,
        total_internals: 1250,
        section_count: 3,
        weapon_count: 0,
        interior_room_count: 7,
        dry_mass_t: 240,
      },
    ];
    const onChange = vi.fn();

    render(CatalogStudio, { props: { documentJson: doc, catalog: cat, onChange } });

    const box = screen.getByTestId("hull-layup-audit");
    expect(box.textContent).toContain("Shipyard Hull Layup Parity");
    expect(box.textContent).toContain("WORK_UNITS_DRY_MASS_DRIFT");
    expect(box.textContent).toContain("HULL_OUTPUT_NOT_EACH");

    // All of it loads, so there is nothing to mend.
    expect(screen.queryByRole("button", { name: /Sync Hull|Mend/ })).toBeNull();
  });

  it("schedules shipyard slipway makespan across standard/heavy berths and stamps hull layup presets", async () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.industry.hulls", version: 3 },
      entries: {
        dray: {
          kind: "recipe",
          def: {
            label: "Dray hull",
            output_lots: "each",
            inputs: [
              { commodity: "structural_alloys", units: 163 },
              { commodity: "industrial_parts", units: 55 },
            ],
            outputs: [{ commodity: "tacsim.hull_kit.dray", units: 1 }],
            requires: ["tacsim.yard"],
            work_units: 288,
          },
        },
        biped_mk1: {
          kind: "recipe",
          def: {
            label: "Mk1 biped hull",
            output_lots: "each",
            inputs: [
              { commodity: "structural_alloys", units: 34 },
              { commodity: "industrial_parts", units: 15 },
            ],
            outputs: [{ commodity: "tacsim.hull_kit.biped_mk1", units: 1 }],
            requires: ["tacsim.yard", "tacsim.yard.heavy"],
            work_units: 72,
          },
        },
      },
    };
    const onChange = vi.fn();
    render(CatalogStudio, { props: { documentJson: doc, catalog: emptyCatalog(), onChange } });
    expect(screen.getByTestId("shipyard-queue-summary").textContent).toContain("12d makespan");
    expect(screen.getByTestId("shipyard-queue-summary").textContent).toContain("Bottleneck: standard");
    // B-295: one reference price for every yard, and the page says that it is one.
    expect(screen.getByTestId("shipyard-queue-summary").textContent).toContain("t parts (reference bill ");
    expect(screen.getByTestId("hull-layup-audit").textContent).toContain("· Reference bill: ");
    expect(screen.getByTestId("hull-layup-audit").textContent).toContain("+yard/quote tells a yard's own fee");

    await fireEvent.click(screen.getByRole("button", { name: "+ Line Tank" }));
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = onChange.mock.calls[0]?.[0] as { entries: Record<string, unknown> };
    expect(updated.entries.line_tank).toBeTruthy();
  });

  it("reports missing and orphan hulls and changes neither", async () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.industry.hulls", version: 3 },
      entries: {
        dray: {
          kind: "recipe",
          def: {
            label: "Dray hull",
            output_lots: "each",
            inputs: [
              { commodity: "structural_alloys", units: 163 },
              { commodity: "industrial_parts", units: 55 },
            ],
            outputs: [{ commodity: "tacsim.hull_kit.dray", units: 1 }],
            requires: ["tacsim.yard"],
            work_units: 288,
          },
        },
        ghost_hull: {
          kind: "recipe",
          def: {
            label: "Ghost hull",
            output_lots: "each",
            inputs: [
              { commodity: "structural_alloys", units: 20 },
              { commodity: "industrial_parts", units: 7 },
            ],
            outputs: [{ commodity: "tacsim.hull_kit.ghost_hull", units: 1 }],
            requires: ["tacsim.yard", "tacsim.yard.heavy"],
            work_units: 48,
          },
        },
      },
    };
    const cat = emptyCatalog();
    cat.units = [
      { pack_id: "tacsim.pack.dray", repo_path: "units/dray.json", unit_id: "tacsim.unit.dray", label: "Dray", class: "hauler", is_ship: true, total_armor: 570, total_internals: 1250, section_count: 3, weapon_count: 0, interior_room_count: 7, dry_mass_t: 240 },
      { pack_id: "tacsim.pack.heavy_mk2", repo_path: "units/heavy_mk2.json", unit_id: "tacsim.unit.heavy_mk2", label: "Heavy Mk2", class: "vehicle", is_ship: false, total_armor: 600, total_internals: 300, section_count: 4, weapon_count: 3, interior_room_count: 2, dry_mass_t: 65 },
    ];
    const onChange = vi.fn();
    render(CatalogStudio, { props: { documentJson: doc, catalog: cat, onChange } });

    const bar = screen.getByTestId("hull-layup-readiness-bar");
    expect(bar.textContent).toMatch(/Shipyard fleet advice score \d+%/);
    expect(bar.textContent).toContain("Fleet Coverage 50%");
    expect(bar.textContent).toContain("1 uncovered unit(s)");
    expect(bar.textContent).toContain("1 orphan hull(s)");

    expect(screen.queryByTestId("hull-heal-fleet-btn")).toBeNull();
  });

  it("counts a staged unit, and mends only a recipe of no work", async () => {
    const recipe = (id: string, work: number) => ({
      kind: "recipe",
      def: {
        label: id,
        output_lots: "each",
        inputs: [
          { commodity: "structural_alloys", units: 21 },
          { commodity: "industrial_parts", units: 7 },
        ],
        outputs: [{ commodity: `tacsim.hull_kit.${id}`, units: 1 }],
        requires: ["tacsim.yard"],
        work_units: work,
      },
    });
    const doc: JsonValue = {
      manifest: { id: "tacsim.industry.hulls", version: 3 },
      entries: { skiff: recipe("skiff", 0), ghost: recipe("ghost", 48) },
    };
    const unitDoc: JsonValue = {
      manifest: { id: "tacsim.pack.skiff", version: 1 },
      entries: {
        "tacsim.unit.skiff": {
          kind: "unit",
          def: {
            label: "Skiff",
            sections: [{ id: "hull", facets: [{ id: "front", armor: 5 }], internals: 9 }],
            logistics: { dry_mass_t: 30, berths: 1 },
          },
        },
      },
    };
    const onChange = vi.fn();
    const onServer = { unit_id: "tacsim.unit.dray", class: "hauler" } as UnitCatalogEntry;
    render(CatalogStudio, {
      props: {
        documentJson: doc,
        catalog: { ...emptyCatalog(), units: [onServer] },
        stagedFiles: [
          {
            id: "tacsim.pack.skiff",
            repoPath: "units/skiff.json",
            baselineDoc: null,
            currentDoc: unitDoc,
          } as unknown as StagedWorkspaceFile,
        ],
        onChange,
      },
    });
    expect(screen.getByTestId("hull-layup-readiness-bar").textContent).toContain("1 orphan hull(s)");
    await fireEvent.click(screen.getByTestId("hull-heal-fleet-btn"));
    expect(onChange).not.toHaveBeenCalled();
    await fireEvent.click(screen.getByTestId("heal-accept-btn"));
    const updated = onChange.mock.calls[0]?.[0] as { entries: Record<string, { def: Record<string, unknown> }> };
    expect(updated.entries.ghost).toEqual(recipe("ghost", 48));
    expect(updated.entries.skiff).toEqual(recipe("skiff", 48));
  });
});
