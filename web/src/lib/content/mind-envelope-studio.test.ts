import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  addEnvelopePreset,
  analyzeDoctrineManifest,
  analyzeMindEnvelope,
  clampAndSyncEnvelopePresets,
  repairDoctrineManifest,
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

  it("repairs inverted slider bounds, invalid step/defaults, off-step values, and broken doctrine manifests", () => {
    const brokenSchema: JsonValue = {
      schema: {
        sections: [
          {
            id: "march",
            label: "Movement",
            station: "helm",
            fields: [
              {
                id: "band_permille",
                label: "Band",
                widget: {
                  kind: "slider",
                  min: 1000,
                  max: 500,
                  step: 0,
                  default: 1200,
                  scale: 1,
                  unit: "permille",
                },
              },
              {
                id: "role",
                label: "Role",
                widget: {
                  kind: "choice",
                  choices: ["escort", "transit"],
                  default: "bogus",
                },
              },
            ],
          },
        ],
      },
      presets: { Drill: { band_permille: 1400, role: "invalid" } },
      profiles: { Drill: { band_permille: 600, role: "escort", extra_drift: 1 } },
      declared_class: "II",
    };

    const before = analyzeMindEnvelope(brokenSchema);
    expect(before.findings.some((f) => f.code === "SLIDER_BOUNDS_INVALID")).toBe(true);
    expect(before.findings.some((f) => f.code === "SLIDER_STEP_INVALID")).toBe(true);
    expect(before.findings.some((f) => f.code === "CHOICE_DEFAULT_INVALID")).toBe(true);
    expect(before.findings.some((f) => f.code === "PRESET_PROFILE_DRIFT")).toBe(true);

    const { updated, fixedCount } = clampAndSyncEnvelopePresets(brokenSchema);
    expect(fixedCount).toBeGreaterThanOrEqual(5);
    const after = analyzeMindEnvelope(updated);
    expect(after.score).toBe(100);
    expect(after.fields[0]?.min).toBe(500);
    expect(after.fields[0]?.max).toBe(1000);
    expect(after.fields[0]?.step).toBe(1);
    expect(after.fields[1]?.defaultValue).toBe("escort");

    // Float-safe step check: 0.3 with min=0, step=0.1 must not false-positive
    const floatEnv: JsonValue = {
      schema: {
        sections: [
          {
            id: "s",
            label: "S",
            station: "helm",
            fields: [
              {
                id: "ratio",
                label: "Ratio",
                widget: { kind: "slider", min: 0, max: 1, step: 0.1, default: 0.3 },
              },
            ],
          },
        ],
      },
      presets: { P: { ratio: 0.3 } },
      declared_class: "I",
    };
    expect(analyzeMindEnvelope(floatEnv).findings).toHaveLength(0);

    // Doctrine manifest normalizer
    const brokenManifest: JsonValue = {
      name: "Broken Drill",
      content_id: "territorial_force.broken",
      declared_class: "II",
      ops_ceiling: 9000,
      source_sha256: "A".repeat(64),
      envelope_sha256: "B".repeat(64),
      functions: ["march"],
    };
    const mBefore = analyzeDoctrineManifest(brokenManifest);
    expect(mBefore.warnings.length).toBeGreaterThanOrEqual(4);
    const { updated: fixedMan, fixedCount: manFixes } = repairDoctrineManifest(brokenManifest);
    expect(manFixes).toBe(4);
    const mAfter = analyzeDoctrineManifest(fixedMan);
    expect(mAfter.opsCeiling).toBe(3000);
    expect(mAfter.functions).toContain("think");
    expect(mAfter.sourceShaValid).toBe(true);
    expect(mAfter.envelopeShaValid).toBe(true);
    expect(mAfter.warnings).toHaveLength(0);
  });
});
