// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render } from "@testing-library/svelte";
import CatalogStudio from "./CatalogStudio.svelte";
import type { JsonValue } from "$lib/proto";
import { analyzeSpaceMountPackReadiness } from "$lib/content/space-mount-ballistics";

describe("CatalogStudio Space Mount Ballistics & Engagement Envelope (PR 52)", () => {
  it("renders laser engagement envelope, flags Doc 49 violations, repairs mount bounds, and heals ordnance pack", async () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.pack.space_mounts", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.space_mount.turret_laser": {
          kind: "space_mount",
          def: {
            label: "Dual-mode turret laser",
            family: {
              laser: {
                base_damage: 30,
                falloff_half_m: 25000,
                max_range_m: 100000,
                defence_range_m: 120000,
                heat_per_shot_permille: 250,
                modes: {
                  offence: { cycle_ms: 2000 },
                  defence: { cycle_ms: 4000 },
                },
              },
            },
          },
        },
      },
    };
    const onChange = vi.fn();
    const { getByRole, getByTestId } = render(CatalogStudio, {
      props: { documentJson: doc, catalog: null, onChange },
    });

    const box = getByTestId("space-mount-ballistics");
    expect(box.textContent).toContain("15 dmg");
    expect(box.textContent).toContain("DEFENSE_EXCEEDS_MAX_RANGE");
    expect(box.textContent).toContain("LASER_CYCLE_UNDER_FLOOR");
    expect(getByTestId("space-mount-pack-readiness-bar").textContent).toMatch(/Ordnance advice score \d+%/);

    await fireEvent.click(getByRole("button", { name: /Normalize Mount Bounds/i }));
    expect(onChange).not.toHaveBeenCalled();
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = (onChange.mock.calls[0]?.[0] ?? {}) as Record<
      string,
      Record<string, Record<string, Record<string, Record<string, Record<string, unknown>>>>>
    >;
    const laser = updated.entries?.["tacsim.space_mount.turret_laser"]?.def?.family?.laser;
    expect(laser?.defence_range_m).toBe(120000);
    expect((laser?.modes as Record<string, Record<string, number>>)?.offence?.cycle_ms).toBe(5000);

    await fireEvent.click(getByTestId("space-mount-heal-pack-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(2);
    const healedDoc = onChange.mock.calls[1]![0] as JsonValue;
    const after = analyzeSpaceMountPackReadiness(healedDoc);
    expect(after.totalErrors).toBe(0);
    // The healer adds no stock mount for a family the pack does not hold.
    expect(after.mountCount).toBe(1);
  });
});
