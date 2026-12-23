// @vitest-environment jsdom
import fs from "node:fs";
import path from "node:path";
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import {
  analyzePowerPlant,
  REFERENCE_ENGAGEMENTS,
  RESOLUTION_CURVE_PRESETS,
  analyzeResolution,
  evaluateReferenceEngagements,
  normalizePowerPlant,
  normalizeResolutionCurve,
} from "../lib/content/ballistics-power-studio";
import type { JsonValue } from "../lib/proto";
import type { StagedWorkspaceFile } from "../lib/content/workspace-pr";
import ResolutionAmmoCorePlantStudio from "./ResolutionAmmoCorePlantStudio.svelte";

function loadShippedJson(relPath: string): Record<string, unknown> {
  const full = path.resolve(process.cwd(), "..", "crates", "tacsim", "content", relPath);
  return JSON.parse(fs.readFileSync(full, "utf-8")) as Record<string, unknown>;
}

describe("Direct-Fire Resolution Curve Editor, Reference Table & Plant Normalizer (PR 64)", () => {
  it("evaluates canonical Doc 16 engagements on shipped resolution.json", () => {
    const doc = loadShippedJson("resolution.json");
    const def = (
      (doc.entries as Record<string, Record<string, unknown>>)["tacsim.resolution.stock"] as Record<
        string,
        unknown
      >
    ).def as Record<string, unknown>;
    const analysis = analyzeResolution(def);
    expect(analysis.warnings).toEqual([]);

    const rows = evaluateReferenceEngagements(analysis);
    expect(rows).toHaveLength(6);
    // B-389: the band's 3 and 6 mrad and the stock gunnery term of 1 mrad, as `cone_urad` adds them.
    expect(rows[1]).toMatchObject({ label: "Line Tank Front @ 1.0km", errorConeMrad: 4, xRatio: 875, hitChancePct: 30 });
    expect(rows[2]).toMatchObject({ label: "Line Tank Front @ 2.0km", errorConeMrad: 7, xRatio: 250, hitChancePct: 5 });
  });

  it("takes the target widths of the reference table from the unit packs (B-389)", () => {
    const frontWidth = (pack: string) => {
      const doc = loadShippedJson(`units/${pack}.json`) as {
        entries: Record<string, { def: { silhouettes?: Array<{ band: string; width_cm: number }> } }>;
      };
      return Object.values(doc.entries)[0]!.def.silhouettes!.find((s) => s.band === "front")!.width_cm;
    };
    const packs = ["line_tank", "line_tank", "line_tank", "scout_mk1", "biped_mk1", "drone_mk1"];
    expect(REFERENCE_ENGAGEMENTS.map((r) => r.targetWidthCm)).toEqual(packs.map(frontWidth));
  });

  it("repairs inverted p_min/p_max once the author accepts and leaves an out-of-order hit_curve to the author", async () => {
    const brokenDef: Record<string, unknown> = {
      label: "Broken Curve",
      p_min: 800,
      p_max: 200,
      hit_curve: [
        [2000, 700],
        [500, 400],
        [500, 100],
      ],
      error_terms: {
        shooter_speed: -10,
        target_lateral_speed: 800,
        gunnery: 1000,
        sensor_condition: 500,
      },
    };
    let merged: Record<string, unknown> = { ...brokenDef };
    const { getByTestId, getByRole, queryByRole, rerender } = render(ResolutionAmmoCorePlantStudio, {
      props: {
        kind: "resolution",
        def: brokenDef,
        onPatch: (patch) => {
          merged = { ...merged, ...patch };
        },
      },
    });
    expect(getByTestId("resolution-curve-warnings")).toBeTruthy();
    expect(getByTestId("resolution-reference-table").textContent).toContain("Line Tank Front @ 1.0km");
    await fireEvent.click(getByRole("button", { name: /Normalize Hit Curve & Bounds/i }));
    expect(merged).toEqual(brokenDef);
    await fireEvent.click(getByTestId("heal-accept-btn"));

    const healed = analyzeResolution(merged);
    expect(merged.hit_curve).toEqual(brokenDef.hit_curve);
    expect(healed.warnings).toEqual([expect.stringContaining("hit_curve x-values must strictly increase")]);
    expect(healed.pMin).toBeLessThan(healed.pMax);
    expect(healed.errorTerms.shooterSpeed).toBe(0);

    expect(normalizeResolutionCurve(brokenDef).fixedCount).toBe(2);

    // The warning stays, and no button claims to mend it.
    await rerender({ def: merged });
    expect(getByTestId("resolution-curve-warnings")).toBeTruthy();
    expect(queryByRole("button", { name: /Normalize Hit Curve & Bounds/i })).toBeNull();
  });

  it("normalizes missing power plant lifecycle states and zero mass once the author accepts", async () => {
    const brokenPlant: Record<string, unknown> = {
      label: "Broken Plant",
      mass_kg: 0,
      states: ["online", "online"],
    };
    let merged: Record<string, unknown> = { ...brokenPlant };
    const { getByTestId, getByRole } = render(ResolutionAmmoCorePlantStudio, {
      props: {
        kind: "plant",
        def: brokenPlant,
        onPatch: (patch) => {
          merged = { ...merged, ...patch };
        },
      },
    });
    expect(getByTestId("plant-lifecycle-warnings")).toBeTruthy();
    await fireEvent.click(getByRole("button", { name: /Normalize Plant Lifecycle/i }));
    expect(merged).toEqual(brokenPlant);
    await fireEvent.click(getByTestId("heal-accept-btn"));

    const healed = analyzePowerPlant(merged);
    // The loader wants a mass and states with no repeats. It asks for no particular state.
    expect(healed.massKg).toBeGreaterThanOrEqual(1);
    expect(healed.states).toEqual(["online"]);

    const direct = normalizePowerPlant(brokenPlant);
    expect(direct.fixedCount).toBe(2);
  });

  it("keeps beam attenuation when a weight or a preset changes, and edits it", async () => {
    const def: Record<string, unknown> = {
      label: "Beam table",
      hit_curve: [[0, 0], [1000, 500]],
      error_terms: {
        shooter_speed: 9000,
        target_lateral_speed: 800,
        gunnery: 1000,
        sensor_condition: 500,
        beam_attenuation: 2500,
      },
      p_min: 10,
      p_max: 950,
    };
    const onPatch = vi.fn();
    const { getByLabelText, getByRole } = render(ResolutionAmmoCorePlantStudio, {
      props: { kind: "resolution", def, onPatch },
    });
    const lastTerms = (): unknown =>
      (onPatch.mock.lastCall?.[0] as { error_terms: unknown }).error_terms;
    await fireEvent.input(getByLabelText("Gunnery Weight"), { target: { value: "7000" } });
    expect(lastTerms()).toEqual({ ...(def.error_terms as object), gunnery: 7000 });
    await fireEvent.input(getByLabelText("Beam Attenuation"), { target: { value: "99999" } });
    expect(lastTerms()).toEqual({ ...(def.error_terms as object), beam_attenuation: 10000 });
    await fireEvent.click(getByRole("button", { name: RESOLUTION_CURVE_PRESETS[0]!.shortLabel }));
    expect(lastTerms()).toMatchObject({ beam_attenuation: 2500 });
  });

  it("renders multi-pack ground support suite matrix with cross-pack weapon linkage and copies Markdown", async () => {
    const ammoRaw = loadShippedJson("ammunition/he_105.json");
    const ammoDoc = ammoRaw as JsonValue;
    const weaponDoc = loadShippedJson("weapons/cannon_105.json") as JsonValue;
    const ammoEntry = (ammoRaw.entries as Record<string, Record<string, unknown>>)[
      "tacsim.ammunition.he_105"
    ];
    const ammoDef = (ammoEntry?.def ?? {}) as Record<string, unknown>;
    const stagedFiles: StagedWorkspaceFile[] = [
      {
        id: "tacsim.pack.cannon_105",
        repoPath: "weapons/cannon_105.json",
        baselineDoc: null,
        currentDoc: weaponDoc,
        checked: true,
        digest: "abc123",
        refusals: [],
        cascade: false,
        latchedVersion: 1,
        preserveHistorical: false,
      },
    ];

    const { getByTestId } = render(ResolutionAmmoCorePlantStudio, {
      props: {
        kind: "ammunition",
        def: ammoDef,
        documentJson: ammoDoc,
        stagedFiles,
        onPatch: () => {},
      },
    });

    const bar = getByTestId("catalog-ballistics-power-suite-bar");
    expect(bar.textContent).toContain("Ground Support Matrix");
    expect(bar.textContent).toContain("Weapons linked: 1/1");

    await fireEvent.click(getByTestId("copy-ballistics-power-suite-md-btn"));
    expect(getByTestId("ballistics-power-suite-copy-note").textContent).toContain("Support Matrix (.md)");
  });
});
