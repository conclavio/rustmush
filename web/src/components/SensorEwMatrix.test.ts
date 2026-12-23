// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render } from "@testing-library/svelte";
import CatalogStudio from "./CatalogStudio.svelte";
import type { JsonValue } from "$lib/proto";

describe("CatalogStudio Sensor Counter-Detection Matrix (PR 53)", () => {
  it("displays Doc 16 540m -> 81m -> 121m matrix, and offers a mend only for a figure that the server refuses", async () => {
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
    const { getByRole, getByTestId, queryByRole, queryByTestId, rerender } = render(CatalogStudio, {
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

    // The server takes this row and this share radius, so nothing offers to change them.
    expect(queryByRole("button", { name: /Normalize Sensor Bounds/i })).toBeNull();
    expect(queryByTestId("sensor-ew-heal-pack-btn")).toBeNull();

    const refused = JSON.parse(JSON.stringify(doc).replace('"moving_permille":1000', '"moving_permille":1200')) as JsonValue;
    await rerender({ documentJson: refused, catalog: null, onChange });
    for (const button of [getByRole("button", { name: /Normalize Sensor Bounds/i }), getByTestId("sensor-ew-heal-pack-btn")]) {
      onChange.mockClear();
      await fireEvent.click(button);
      expect(onChange).not.toHaveBeenCalled();
      await fireEvent.click(getByTestId("heal-accept-btn"));
      expect(onChange).toHaveBeenCalledWith(doc);
    }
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
