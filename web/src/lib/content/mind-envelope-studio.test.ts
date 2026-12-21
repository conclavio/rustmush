import { readdirSync, readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  addEnvelopePreset,
  analyzeDoctrineManifest,
  analyzeMindEnvelope,
  analyzeMindSuiteReadiness,
  auditDoctrineTriad,
  auditMindDoctrineFleetMatrix,
  clampAndSyncEnvelopePresets,
  healMindSuite,
  repairDoctrineManifest,
  sha256HexUtf8,
  syncManifestToTriad,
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

  it("enforces schema.rs uniqueness/scale/missing-field/profile-cap checks and audits + syncs full doctrine triads", () => {
    const schemaViolations: JsonValue = {
      schema: {
        sections: [
          {
            id: "dup_sec",
            label: "First",
            station: "helm",
            fields: [
              {
                id: "band",
                label: "Band",
                widget: { kind: "slider", min: 0, max: 100, step: 10, default: 50, scale: 7 },
              },
              {
                id: "mode",
                label: "Mode",
                widget: { kind: "choice", choices: ["hold", "hold", "orbit"], default: "hold" },
              },
            ],
          },
          {
            id: "dup_sec",
            label: "Second",
            station: "fire",
            fields: [
              {
                id: "band",
                label: "Dup Band",
                widget: { kind: "slider", min: 0, max: 100, step: 10, default: 50, scale: 1 },
              },
            ],
          },
        ],
      },
      presets: {
        Drill: { band: 50 }, // missing 'mode'
        drill: { band: 50, mode: "hold" }, // case collision
      },
      profiles: {
        A: { band: 50, mode: "hold" },
        B: { band: 50, mode: "hold" },
        C: { band: 50, mode: "hold" }, // exceeds Class I cap (2)
      },
      declared_class: "I",
    };

    const rep = analyzeMindEnvelope(schemaViolations);
    expect(rep.findings.some((f) => f.code === "DUPLICATE_SECTION_ID")).toBe(true);
    expect(rep.findings.some((f) => f.code === "DUPLICATE_FIELD_ID")).toBe(true);
    expect(rep.findings.some((f) => f.code === "SLIDER_SCALE_INVALID")).toBe(true);
    expect(rep.findings.some((f) => f.code === "CHOICE_DUPLICATE_OPTION")).toBe(true);
    expect(rep.findings.some((f) => f.code === "PRESET_MISSING_FIELD")).toBe(true);
    expect(rep.findings.some((f) => f.code === "CASE_COLLISION_CARD_NAME")).toBe(true);
    expect(rep.findings.some((f) => f.code === "PROFILE_COUNT_EXCEEDS_CLASS")).toBe(true);

    // Repair fixes invalid scale, duplicate choices, and backfills missing preset fields
    const singleSecBroken: JsonValue = {
      schema: {
        sections: [
          {
            id: "s1",
            label: "S1",
            station: "helm",
            fields: [
              {
                id: "band",
                label: "Band",
                widget: { kind: "slider", min: 0, max: 100, step: 10, default: 50, scale: 3 },
              },
              {
                id: "mode",
                label: "Mode",
                widget: { kind: "choice", choices: ["hold", "hold", "orbit"], default: "hold" },
              },
            ],
          },
        ],
      },
      presets: { Drill: { band: 50 } },
      declared_class: "I",
    };
    const { updated: repairedEnv } = clampAndSyncEnvelopePresets(singleSecBroken);
    const cleanRep = analyzeMindEnvelope(repairedEnv);
    expect(cleanRep.score).toBe(100);
    expect(cleanRep.presets.Drill?.mode).toBe("hold");

    // Cross-document triad audit + 1-click manifest sync
    const script = [
      "fn helper(v) { hold(); }",
      "fn think(v, c) {",
      "    this.goal = [1, 2];",
      "    let b = c.get(\"band_permille\");",
      "    let s = c.get(\"stance\");",
      "    let o = c.get(\"opening\");",
      "    let ghost = c.get(\"undeclared_param\");",
      "    if b > 0 && s != \"\" && o && ghost > 0 { helper(v); }",
      "}",
    ].join("\n");
    const driftedManifest: JsonValue = {
      name: "Test Triad",
      content_id: "house.test_triad",
      declared_class: "I",
      ops_ceiling: 1500,
      mind_abi: "rhai=1.26.0;api=9;stock=3",
      source_bytes: 12,
      memory_keys: [],
      functions: ["think"],
    };

    const triadBefore = auditDoctrineTriad(script, SAMPLE_ENVELOPE, driftedManifest);
    expect(triadBefore.findings.some((f) => f.code === "UNDECLARED_CARD_PARAM" && f.symbol === "undeclared_param")).toBe(true);
    expect(triadBefore.findings.some((f) => f.code === "UNDECLARED_MEMORY_KEY" && f.symbol === "goal")).toBe(true);
    expect(triadBefore.findings.some((f) => f.code === "UNDECLARED_MANIFEST_FN" && f.symbol === "helper")).toBe(true);
    expect(triadBefore.findings.some((f) => f.code === "TRIAD_CLASS_MISMATCH")).toBe(true);
    expect(triadBefore.findings.some((f) => f.code === "TRIAD_ABI_MISMATCH")).toBe(true);
    expect(triadBefore.findings.some((f) => f.code === "SOURCE_BYTES_DRIFT")).toBe(true);

    const { updated: syncedMan, fixedCount } = syncManifestToTriad(script, SAMPLE_ENVELOPE, driftedManifest);
    expect(fixedCount).toBe(5);
    const cleanScript = script.replace("let ghost = c.get(\"undeclared_param\");", "let ghost = 1;");
    const { updated: syncedClean } = syncManifestToTriad(cleanScript, SAMPLE_ENVELOPE, syncedMan);
    const triadAfter = auditDoctrineTriad(cleanScript, SAMPLE_ENVELOPE, syncedClean);
    expect(triadAfter.score).toBe(100);
    expect(triadAfter.findings).toEqual([]);
  });

  it("snaps off-step slider max/default and deduplicates functions + strips empty memory_keys even when think is missing", () => {
    const offStepEnv: JsonValue = {
      schema: {
        sections: [
          {
            id: "s1",
            label: "S1",
            station: "helm",
            fields: [
              {
                id: "range_m",
                label: "Range",
                widget: { kind: "slider", min: 0, max: 105, step: 10, default: 25 },
              },
            ],
          },
        ],
      },
      presets: { P: { range_m: 105 } },
      declared_class: "I",
    };
    expect(analyzeMindEnvelope(offStepEnv).findings.some((f) => f.code === "SLIDER_MAX_OFF_STEP")).toBe(true);
    const { updated: snappedEnv, fixedCount: envFixes } = clampAndSyncEnvelopePresets(offStepEnv);
    expect(envFixes).toBeGreaterThanOrEqual(3);
    const afterEnv = analyzeMindEnvelope(snappedEnv);
    expect(afterEnv.score).toBe(100);
    expect(afterEnv.fields[0]?.max).toBe(100);
    expect(afterEnv.fields[0]?.defaultValue).toBe(30);

    const dupMissingThink: JsonValue = {
      name: "Dup Manifest",
      content_id: "house.dup",
      declared_class: "I",
      ops_ceiling: 1500,
      functions: ["helper", "helper"],
      memory_keys: ["goal", "", "goal"],
    };
    const { updated: fixedMan, fixedCount: mFixes } = repairDoctrineManifest(dupMissingThink);
    expect(mFixes).toBeGreaterThanOrEqual(3);
    const mRep = analyzeDoctrineManifest(fixedMan);
    expect(mRep.functions).toEqual(["helper", "think"]);
    expect(mRep.memoryKeys).toEqual(["goal"]);
    expect(mRep.warnings).toEqual([]);
  });

  it("detects and recomputes stale source_sha256 and envelope_sha256 digests in doctrine triads (B-127)", () => {
    expect(sha256HexUtf8("")).toBe(
      "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
    );
    expect(sha256HexUtf8("abc")).toBe(
      "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
    );
    const script =
      'fn think(v, c) {\n  let b = c.get("band_permille");\n  let s = c.get("stance");\n  let o = c.get("opening");\n  if b > 0 && s != "" && o { hold(); }\n}\n';
    const pinnedManifest: JsonValue = {
      name: "Pinned Drill",
      content_id: "house.pinned",
      declared_class: "II",
      ops_ceiling: 3000,
      mind_abi: "rhai=1.26.0;api=10;stock=3",
      source_bytes: new TextEncoder().encode(script).length,
      source_sha256: "0".repeat(64),
      envelope_sha256: "f".repeat(64),
      functions: ["think"],
      memory_keys: [],
    };
    const before = auditDoctrineTriad(script, SAMPLE_ENVELOPE, pinnedManifest);
    expect(before.findings.some((f) => f.code === "SOURCE_SHA256_MISMATCH")).toBe(true);
    expect(before.findings.some((f) => f.code === "ENVELOPE_SHA256_MISMATCH")).toBe(true);

    const { updated, fixedCount } = syncManifestToTriad(script, SAMPLE_ENVELOPE, pinnedManifest);
    expect(fixedCount).toBe(2);
    const after = auditDoctrineTriad(script, SAMPLE_ENVELOPE, updated);
    expect(after.findings).toEqual([]);
    expect(after.score).toBe(100);
  });

  it("verifies all shipped TacSim mind envelopes, manifests, and Rhai scripts pass Mind Suite readiness", () => {
    const mindsRoot = path.resolve(process.cwd(), "../crates/tacsim/content/minds");
    const walk = (dir: string): string[] => {
      const out: string[] = [];
      for (const ent of readdirSync(dir, { withFileTypes: true })) {
        const full = path.join(dir, ent.name);
        if (ent.isDirectory()) out.push(...walk(full));
        else out.push(full);
      }
      return out;
    };
    const files = walk(mindsRoot);
    let envCount = 0;
    let manCount = 0;
    let rhaiCount = 0;

    for (const full of files) {
      const rel = path.relative(mindsRoot, full).replace(/\\/g, "/");
      if (full.endsWith(".envelope.json")) {
        envCount++;
        const doc = JSON.parse(readFileSync(full, "utf8")) as JsonValue;
        const rep = analyzeMindSuiteReadiness(doc, "mind_envelope");
        expect(rep.totalErrors, `${rel} errors`).toBe(0);
        expect(rep.totalWarnings, `${rel} warnings`).toBe(0);
        expect(rep.readinessScore, `${rel} score`).toBe(100);
        expect(rep.readyForRelease, `${rel} ready`).toBe(true);
        expect(healMindSuite(doc, "mind_envelope").changed, `${rel} no-op`).toBe(false);
      } else if (full.endsWith(".json")) {
        manCount++;
        const doc = JSON.parse(readFileSync(full, "utf8")) as JsonValue;
        const rep = analyzeMindSuiteReadiness(doc, "mind_manifest");
        expect(rep.totalErrors, `${rel} errors`).toBe(0);
        expect(rep.totalWarnings, `${rel} warnings`).toBe(0);
        expect(rep.readinessScore, `${rel} score`).toBe(100);
        expect(rep.readyForRelease, `${rel} ready`).toBe(true);
        expect(healMindSuite(doc, "mind_manifest").changed, `${rel} no-op`).toBe(false);
      } else if (full.endsWith(".rhai")) {
        rhaiCount++;
        const source = readFileSync(full, "utf8");
        const doc: JsonValue = { kind: "mind_script", repo_path: `minds/${rel}`, source };
        const rep = analyzeMindSuiteReadiness(doc, "mind_script");
        expect(rep.totalErrors, `${rel} errors`).toBe(0);
        expect(rep.autoFixableCount, `${rel} autoFixable`).toBe(0);
        expect(rep.readyForRelease, `${rel} ready`).toBe(true);
        expect(healMindSuite(doc, "mind_script").changed, `${rel} no-op`).toBe(false);
      }
    }

    expect(envCount).toBeGreaterThanOrEqual(4);
    expect(manCount).toBeGreaterThanOrEqual(10);
    expect(rhaiCount).toBeGreaterThanOrEqual(10);
  });

  it("synthesizes Standard preset on presetless envelope and trims D-UM-25/30 manifest overflows", () => {
    const emptyPresetsEnv: JsonValue = {
      declared_class: "II",
      schema: {
        sections: [
          {
            id: "helm",
            label: "Helm",
            station: "helm",
            fields: [
              { id: "band_m", label: "Band", widget: { kind: "slider", min: 100, max: 500, step: 50, default: 300 } },
            ],
          },
        ],
      },
      presets: {},
    };
    const eHeal = healMindSuite(emptyPresetsEnv, "mind_envelope");
    expect(eHeal.changed).toBe(true);
    expect(eHeal.synthesizedItems).toBe(1);
    expect(eHeal.afterReadiness.presetCount).toBe(1);
    expect(eHeal.afterReadiness.readinessScore).toBe(100);
    expect(healMindSuite(eHeal.doc, "mind_envelope").changed).toBe(false);

    const overflowManifest: JsonValue = {
      name: "Overflow Doctrine",
      content_id: "house.overflow",
      declared_class: "0",
      ops_ceiling: 1500,
      functions: [...Array.from({ length: 34 }, (_, i) => `fn_${i}`), "think"],
      memory_keys: Array.from({ length: 20 }, (_, i) => `k_${i}`),
    };
    const mHeal = healMindSuite(overflowManifest, "mind_manifest");
    expect(mHeal.changed).toBe(true);
    expect(mHeal.prunedOrTrimmedItems).toBe(7); // 3 excess fns + 4 excess mem keys (Class 0 cap = 16)
    expect(mHeal.afterReadiness.readinessScore).toBe(100);
    const afterFns = (mHeal.doc as { functions: string[] }).functions;
    expect(afterFns).toHaveLength(32);
    expect(afterFns).toContain("think");
    expect(healMindSuite(mHeal.doc, "mind_manifest").changed).toBe(false);
  });

  it("audits all 4 live shipped Mind doctrine triads in crates/tacsim/content/minds/ with canonical ABI alignment", () => {
    const mindsRoot = path.resolve(__dirname, "../../../../crates/tacsim/content/minds");
    const shippedSpecs = [
      { dir: "house", stem: "coprates_drill" },
      { dir: "house", stem: "meridiani_field" },
      { dir: "house", stem: "safe_conduct" },
      { dir: "acceptance", stem: "field_pilot" },
    ];
    const bundles = shippedSpecs.map(({ dir, stem }) => {
      const base = path.join(mindsRoot, dir, stem);
      const manifestDoc = JSON.parse(readFileSync(`${base}.manifest.json`, "utf-8")) as JsonValue;
      const envelopeRawText = readFileSync(`${base}.envelope.json`, "utf-8");
      const envelopeDoc = JSON.parse(envelopeRawText) as JsonValue;
      const scriptSource = readFileSync(`${base}.rhai`, "utf-8");
      return { id: stem, manifestDoc, envelopeDoc, envelopeRawText, scriptSource };
    });

    const rep = auditMindDoctrineFleetMatrix(bundles);
    expect(rep.totalDoctrines).toBe(4);
    expect(rep.completeTriadCount).toBe(4);
    expect(rep.abiAlignedCount).toBe(4);
    expect(rep.abiDriftedCount).toBe(0);
    expect(rep.coveredClassCount).toBe(1); // All 4 shipped triads are Class II
    expect(rep.missingClasses).toEqual(["I", "III"]);
    expect(rep.markdownMatrix).toContain("## Mind Doctrine Fleet Compatibility & ABI Matrix");

    const empty = auditMindDoctrineFleetMatrix([]);
    expect(empty.fleetScore).toBe(0);
    expect(empty.grade).toBe("F");
    expect(empty.findings[0]?.code).toBe("EMPTY_MIND_FLEET");
  });
});
