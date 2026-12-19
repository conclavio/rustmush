// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render } from "@testing-library/svelte";
import CatalogStudio from "./CatalogStudio.svelte";
import type { JsonValue } from "$lib/proto";

describe("CatalogStudio Sensor Counter-Detection Matrix (PR 53)", () => {
  it("displays Doc 16 540m -> 81m -> 121m matrix and normalizes inverted signature row in one click", async () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.pack.visual_mk1", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.sensor.visual_mk1": {
          kind: "sensor",
          def: {
            label: "Mk1 visual sight",
            max_range_cells: 60,
            max_attenuation: 40,
            share_range_cells: 90,
            classify_after_ms: 3000,
            sees_wrecks: false,
            signature: [
              { class: "ground", moving_permille: 1000, stopped_permille: 900 },
              { class: "woods_heavy", moving_permille: 500, stopped_permille: 800 },
            ],
            emission: null,
            jamming: null,
          },
        },
      },
    };
    const onChange = vi.fn();
    const { getByRole, getByTestId } = render(CatalogStudio, {
      props: { documentJson: doc, catalog: null, onChange },
    });

    const box = getByTestId("sensor-ew-matrix");
    expect(box.textContent).toContain("540m clear");
    expect(box.textContent).toContain("81m jammed");
    expect(box.textContent).toContain("121m filtered");
    expect(box.textContent).toContain("STOPPED_EXCEEDS_MOVING");

    await fireEvent.click(getByRole("button", { name: /Normalize Sensor Bounds/i }));
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = (onChange.mock.calls[0]?.[0] ?? {}) as Record<
      string,
      Record<string, Record<string, Record<string, unknown>>>
    >;
    const def = updated.entries?.["tacsim.sensor.visual_mk1"]?.def;
    expect(def?.share_range_cells).toBe(60);
    const sig = def?.signature as Array<{ stopped_permille: number }> | undefined;
    expect(sig?.[1]?.stopped_permille).toBe(500);
  });
});
