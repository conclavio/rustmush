// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import CatalogStudio from "./CatalogStudio.svelte";
import type { JsonValue } from "$lib/proto";
import { emptyCatalog } from "$lib/content/store";

describe("CatalogStudio Shipyard Hull Layup Parity", () => {
  it("renders hull layup diagnostics and repairs drifted work_units/yard tier in one click", async () => {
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

    await fireEvent.click(screen.getByRole("button", { name: "Sync Hull Layup BOM" }));
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = onChange.mock.calls[0]?.[0] as Record<string, unknown>;
    const entries = updated.entries as Record<string, Record<string, unknown>>;
    const drayDef = entries.dray?.def as Record<string, unknown>;
    expect(drayDef.output_lots).toBe("each");
    expect(drayDef.work_units).toBe(288);
    expect(drayDef.requires).toEqual(["tacsim.yard"]);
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

    await fireEvent.click(screen.getByRole("button", { name: "+ Line Tank" }));
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = onChange.mock.calls[0]?.[0] as { entries: Record<string, unknown> };
    expect(updated.entries.line_tank).toBeTruthy();
  });
});
