import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  addEnvelopePreset,
  analyzeDoctrineManifest,
  analyzeMindEnvelope,
  clampAndSyncEnvelopePresets,
  updateEnvelopePresetValue,
  updateEnvelopeWidgetField,
} from "./mind-envelope-studio";

const SAMPLE_ENVELOPE: JsonValue = {
  schema: {
    sections: [
      {
        id: "march",
        label: "Movement drill",
        station: "helm",
        fields: [
          {
            id: "band_permille",
            label: "Firing drill band",
            widget: {
              kind: "slider",
              min: 500,
              max: 1000,
              step: 50,
              default: 600,
              scale: 1,
              unit: "permille",
              help: "Fraction of native weapon reach.",
            },
          },
          {
            id: "stance",
            label: "Engagement",
            widget: {
              kind: "choice",
              choices: ["hold", "orbit", "close"],
              default: "hold",
              help: "Engagement posture.",
            },
          },
          {
            id: "opening",
            label: "Wait near entry",
            widget: {
              kind: "toggle",
              default: true,
              help: "Seek cover near entry.",
            },
          },
        ],
      },
    ],
  },
  presets: {
    Drill: { band_permille: 600, stance: "hold", opening: true },
    Guard: { band_permille: 850, stance: "orbit", opening: false },
  },
  profiles: {
    Drill: { band_permille: 600, stance: "hold", opening: true },
    Guard: { band_permille: 850, stance: "orbit", opening: false },
  },
  declared_class: "II",
  mind_abi: "rhai=1.26.0;api=10;stock=3",
};

describe("mind-envelope-studio", () => {
  it("parses slider/choice/toggle widgets, flags out-of-range presets & drift, and repairs them", () => {
    const clean = analyzeMindEnvelope(SAMPLE_ENVELOPE);
    expect(clean.score).toBe(100);
    expect(clean.presetNames).toEqual(["Drill", "Guard"]);
    expect(clean.comparisonRows.every((r) => r.differsAcrossPresets)).toBe(true);

    // Inject out-of-range slider, invalid choice, and preset/profile drift
    const broken = JSON.parse(JSON.stringify(SAMPLE_ENVELOPE)) as Record<
      string,
      Record<string, Record<string, unknown>>
    >;
    const drillPreset = broken.presets?.Drill;
    if (drillPreset) {
      drillPreset.band_permille = 1500;
      drillPreset.stance = "invalid_mode";
    }
    const audited = analyzeMindEnvelope(broken as unknown as JsonValue);
    expect(audited.errorCount).toBeGreaterThanOrEqual(2);
    expect(audited.findings.some((f) => f.code === "PRESET_OUT_OF_RANGE")).toBe(true);
    expect(audited.findings.some((f) => f.code === "PRESET_INVALID_CHOICE")).toBe(true);
    expect(audited.findings.some((f) => f.code === "PRESET_PROFILE_DRIFT")).toBe(true);

    const { updated, fixedCount } = clampAndSyncEnvelopePresets(
      broken as unknown as JsonValue,
    );
    expect(fixedCount).toBeGreaterThanOrEqual(3);
    const after = analyzeMindEnvelope(updated);
    expect(after.score).toBe(100);
    expect(after.presets.Drill?.band_permille).toBe(1000);
    expect(after.presets.Drill?.stance).toBe("hold");
  });

  it("updates preset values, widget bounds, adds presets, and analyzes house manifests", () => {
    let doc = updateEnvelopePresetValue(SAMPLE_ENVELOPE, "Drill", "band_permille", 750);
    doc = updateEnvelopeWidgetField(doc, "march", "band_permille", { max: 950 });
    doc = addEnvelopePreset(doc, "Patrol");
    const rep = analyzeMindEnvelope(doc);
    expect(rep.presetNames).toContain("Patrol");
    expect(rep.presets.Drill?.band_permille).toBe(750);
    expect(rep.fields[0]?.max).toBe(950);

    const houseManifest: JsonValue = {
      name: "Coprates Drill",
      content_id: "territorial_force.coprates_drill",
      content_version: 3,
      declared_class: "II",
      ops_ceiling: 3000,
      mind_abi: "rhai=1.26.0;api=10;stock=3",
      source_sha256: "a".repeat(64),
      source_bytes: 4986,
      envelope_sha256: "b".repeat(64),
      profiles: [{ name: "Drill", behavior: "Stationary firing drill." }],
      memory_keys: ["goal", "blocked"],
      functions: ["march", "think"],
    };
    const mRep = analyzeDoctrineManifest(houseManifest);
    expect(mRep.isHouseOrAcceptance).toBe(true);
    expect(mRep.warnings).toHaveLength(0);
    expect(mRep.functions).toContain("think");
  });
});
