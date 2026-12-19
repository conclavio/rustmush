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

  it("enforces canonical Rust SensorDef bounds (range, attenuation, classify, share, duplicate & >1000 signature) and normalizes cleanly", () => {
    const broken: JsonValue = {
      manifest: { id: "tacsim.pack.broken_sight", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.sensor.broken_sight": {
          kind: "sensor",
          def: {
            label: "Broken Sight",
            max_range_cells: 2048,
            max_attenuation: 150,
            classify_after_ms: 900_000,
            share_range_cells: 300,
            signature: [
              { class: "ground", moving_permille: 1200, stopped_permille: 900 },
              { class: "ground", moving_permille: 900, stopped_permille: 800 },
            ],
            emission: null,
            jamming: null,
          },
        },
      },
    };
    const def = (broken as Record<string, Record<string, Record<string, JsonValue>>>).entries?.["tacsim.sensor.broken_sight"]?.def ?? null;
    const before = analyzeSensorEwMatrix(def);
    const codes = new Set(before.findings.map((f) => f.code));
    expect(codes.has("RANGE_OUT_OF_BOUNDS")).toBe(true);
    expect(codes.has("ATTENUATION_OUT_OF_BOUNDS")).toBe(true);
    expect(codes.has("CLASSIFY_OUT_OF_BOUNDS")).toBe(true);
    expect(codes.has("SHARE_OUT_OF_BOUNDS")).toBe(true);
    expect(codes.has("DUPLICATE_SIGNATURE_CLASS")).toBe(true);
    expect(codes.has("SIGNATURE_OVER_1000")).toBe(true);

    const { doc: fixed, fixedCount } = normalizeSensorCounterBounds(
      broken,
      "tacsim.sensor.broken_sight",
    );
    expect(fixedCount).toBeGreaterThanOrEqual(6);
    const afterDef = (fixed as Record<string, Record<string, Record<string, JsonValue>>>).entries?.["tacsim.sensor.broken_sight"]?.def ?? null;
    expect(analyzeSensorEwMatrix(afterDef).findings).toHaveLength(0);
  });

  it("clamps negative share_range_cells to 0 (not max) and preserves valid single-axis counter-filters", () => {
    const negShare: JsonValue = {
      manifest: { id: "tacsim.pack.neg_share", version: 1 },
      entries: {
        "tacsim.sensor.neg": {
          kind: "sensor",
          def: {
            label: "Neg Share Sight",
            max_range_cells: 60,
            max_attenuation: 40,
            share_range_cells: -10,
          },
        },
      },
    };
    const { doc: fixedShare, fixedCount: shareFixes } = normalizeSensorCounterBounds(negShare, "tacsim.sensor.neg");
    expect(shareFixes).toBe(1);
    const shareDef = (fixedShare as Record<string, Record<string, Record<string, Record<string, unknown>>>>).entries!["tacsim.sensor.neg"]!.def!;
    expect(shareDef.share_range_cells).toBe(0);

    const sigOnlyFilter: JsonValue = {
      manifest: { id: "tacsim.pack.sig_filter", version: 1 },
      entries: {
        "tacsim.sensor.sig_filter": {
          kind: "sensor",
          def: {
            label: "Signal Filter",
            emission: { attenuation_recovery: 0, signature_recovery_permille: 150 },
          },
        },
      },
    };
    expect(normalizeSensorCounterBounds(sigOnlyFilter, "tacsim.sensor.sig_filter").fixedCount).toBe(0);
  });
});
