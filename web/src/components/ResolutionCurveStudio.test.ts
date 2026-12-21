// @vitest-environment jsdom
import fs from "node:fs";
import path from "node:path";
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it } from "vitest";
import {
  analyzePowerPlant,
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
    const tank1km = rows.find((r) => r.label.includes("1.0km"));
    const tank2km = rows.find((r) => r.label.includes("2.0km"));
    expect(tank1km).toBeDefined();
    expect(tank1km!.hitChancePct).toBeGreaterThan(38);
    expect(tank1km!.hitChancePct).toBeLessThan(41);
    expect(tank2km).toBeDefined();
    expect(tank2km!.hitChancePct).toBeGreaterThan(5);
    expect(tank2km!.hitChancePct).toBeLessThan(8);
  });

  it("repairs inverted p_min/p_max and non-monotonic hit_curve knots in one click", async () => {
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
    const { getByTestId, getByRole } = render(ResolutionAmmoCorePlantStudio, {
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

    const healed = analyzeResolution(merged);
    expect(healed.warnings).toEqual([]);
    expect(healed.pMin).toBeLessThan(healed.pMax);
    expect(healed.errorTerms.shooterSpeed).toBe(0);

    const direct = normalizeResolutionCurve(brokenDef);
    expect(direct.fixedCount).toBeGreaterThanOrEqual(3);
  });

  it("normalizes missing power plant lifecycle states and zero mass in one click", async () => {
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

    const healed = analyzePowerPlant(merged);
    expect(healed.warnings).toEqual([]);
    expect(healed.massKg).toBeGreaterThanOrEqual(50);
    expect(healed.states).toContain("off");
    expect(healed.states).toContain("starting");
    expect(healed.states).toContain("online");

    const direct = normalizePowerPlant(brokenPlant);
    expect(direct.fixedCount).toBeGreaterThanOrEqual(3);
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
