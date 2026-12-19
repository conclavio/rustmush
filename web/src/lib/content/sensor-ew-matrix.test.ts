import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeSensorEwMatrix,
  normalizeSensorCounterBounds,
} from "./sensor-ew-matrix";

describe("analyzeSensorEwMatrix & normalizeSensorCounterBounds", () => {
  it("matches Doc 16 §9 visual sight 540m -> 81m -> 121m arithmetic and repairs inverted signature rows", () => {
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
            signature: [
              { class: "ground", moving_permille: 900, stopped_permille: 900 },
              { class: "woods_heavy", moving_permille: 500, stopped_permille: 800 },
            ],
            emission: null,
            jamming: null,
          },
        },
      },
    };

    const def = (doc as Record<string, Record<string, Record<string, JsonValue>>>).entries?.["tacsim.sensor.visual_mk1"]?.def ?? null;
    const rep = analyzeSensorEwMatrix(def);
    expect(rep.role).toBe("sight");
    expect(rep.clearRangeM).toBe(540);
    expect(rep.jammedOnePodRangeM).toBe(81);
    expect(rep.burnThroughOnePodRangeM).toBe(121);
    expect(rep.piercesLightWoodsClear).toBe(true);
    expect(rep.piercesHeavyWoodsClear).toBe(false);
    expect(rep.findings.some((f) => f.code === "SHARE_EXCEEDS_RANGE")).toBe(true);
    expect(rep.findings.some((f) => f.code === "STOPPED_EXCEEDS_MOVING")).toBe(true);

    const { doc: fixed, fixedCount } = normalizeSensorCounterBounds(
      doc,
      "tacsim.sensor.visual_mk1",
    );
    expect(fixedCount).toBe(2);
    const afterDef = (fixed as Record<string, Record<string, Record<string, JsonValue>>>).entries?.["tacsim.sensor.visual_mk1"]?.def ?? null;
    expect(analyzeSensorEwMatrix(afterDef).findings).toHaveLength(0);
  });

  it("flags over-recovery counter-filter and normalizes recovery permille", () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.pack.eccm_mk1", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.sensor.eccm_mk1": {
          kind: "sensor",
          def: {
            label: "Mk1 filter",
            emission: { attenuation_recovery: 25, signature_recovery_permille: 900 },
            jamming: null,
          },
        },
      },
    };
    const def = (doc as Record<string, Record<string, Record<string, JsonValue>>>).entries?.["tacsim.sensor.eccm_mk1"]?.def ?? null;
    const rep = analyzeSensorEwMatrix(def);
    expect(rep.role).toBe("filter");
    expect(rep.findings.some((f) => f.code === "OVER_RECOVERY_FILTER")).toBe(true);

    const { doc: fixed, fixedCount } = normalizeSensorCounterBounds(
      doc,
      "tacsim.sensor.eccm_mk1",
    );
    expect(fixedCount).toBe(1);
    const afterDef = (fixed as Record<string, Record<string, Record<string, JsonValue>>>).entries?.["tacsim.sensor.eccm_mk1"]?.def ?? null;
    expect(analyzeSensorEwMatrix(afterDef).findings).toHaveLength(0);
  });
});
