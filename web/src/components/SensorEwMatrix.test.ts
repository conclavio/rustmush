// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render } from "@testing-library/svelte";
import CatalogStudio from "./CatalogStudio.svelte";
import type { JsonValue } from "$lib/proto";
import { analyzeSensorEwPackReadiness } from "$lib/content/sensor-ew-matrix";

describe("CatalogStudio Sensor Counter-Detection Matrix (PR 53)", () => {
  it("displays Doc 16 540m -> 81m -> 121m matrix, normalizes inverted signature row, and heals sensor/EW pack", async () => {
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
    expect(getByTestId("sensor-ew-pack-readiness-bar").textContent).toMatch(
      /EW Suite Readiness Grade/i,
    );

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

    await fireEvent.click(getByTestId("sensor-ew-heal-pack-btn"));
    expect(onChange).toHaveBeenCalledTimes(2);
    const healedDoc = onChange.mock.calls[1]![0] as JsonValue;
    const after = analyzeSensorEwPackReadiness(healedDoc);
    expect(after.readinessScore).toBe(100);
    expect(after.grade).toBe("A");
    expect(after.readyForRelease).toBe(true);
  });

  it("renders Multi-Pack EW Suite bar across active + staged sensor/EW packs and copies Markdown report (PR 268)", async () => {
    const visualDoc: JsonValue = {
      manifest: { id: "tacsim.pack.visual_mk1", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.sensor.visual_mk1": {
          kind: "sensor",
          def: {
            label: "Mk1 visual sight",
            max_range_cells: 60,
            max_attenuation: 40,
            share_range_cells: 40,
            classify_after_ms: 3000,
            sees_wrecks: false,
            signature: [{ class: "ground", moving_permille: 900, stopped_permille: 900 }],
            emission: null,
            jamming: null,
          },
        },
      },
    };
    const ecmDoc: JsonValue = {
      manifest: { id: "tacsim.pack.ecm_mk1", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.sensor.ecm_mk1": {
          kind: "sensor",
          def: {
            label: "Mk1 jamming pod",
            max_range_cells: 1,
            max_attenuation: 0,
            classify_after_ms: 1000,
            jamming: { radius_cells: 6, attenuation_cost: 25, signature_permille: 150 },
            emission: null,
          },
        },
      },
    };
    const eccmDoc: JsonValue = {
      manifest: { id: "tacsim.pack.eccm_mk1", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.sensor.eccm_mk1": {
          kind: "sensor",
          def: {
            label: "Mk1 burn-through filter",
            max_range_cells: 1,
            max_attenuation: 0,
            classify_after_ms: 1000,
            jamming: null,
            emission: { attenuation_recovery: 25, signature_recovery_permille: 75 },
          },
        },
      },
    };

    const stagedFiles = [
      {
        id: "tacsim.pack.ecm_mk1",
        repoPath: "sensors/ecm_mk1.json",
        baselineDoc: ecmDoc,
        currentDoc: ecmDoc,
        checked: true,
        digest: "a",
        refusals: [],
        cascade: false,
        latchedVersion: 1,
        preserveHistorical: false,
      },
      {
        id: "tacsim.pack.eccm_mk1",
        repoPath: "sensors/eccm_mk1.json",
        baselineDoc: eccmDoc,
        currentDoc: eccmDoc,
        checked: true,
        digest: "b",
        refusals: [],
        cascade: false,
        latchedVersion: 1,
        preserveHistorical: false,
      },
    ];

    const { getByTestId } = render(CatalogStudio, {
      props: { documentJson: visualDoc, catalog: null, stagedFiles, onChange: vi.fn() },
    });

    const suiteBar = getByTestId("catalog-sensor-ew-suite-bar");
    expect(suiteBar.textContent).toContain("Multi-Pack EW Suite: Grade A (100%)");
    expect(suiteBar.textContent).toContain("3 entry(s) in 3 pack(s)");
    expect(suiteBar.textContent).toContain("1 sight / 1 jammer / 1 filter");
    expect(suiteBar.textContent).toContain("540m → 81m → 121m (+7%)");

    await fireEvent.click(getByTestId("copy-sensor-ew-suite-md-btn"));
    expect(getByTestId("sensor-ew-suite-copy-note").textContent).toMatch(/EW Suite Matrix \(\.md\)/);
  });
});
