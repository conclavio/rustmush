// @vitest-environment jsdom
import fs from "node:fs";
import path from "node:path";
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../lib/proto";
import {
  auditRegionBiome,
  normalizeRegionBiomeBounds,
} from "../lib/content/station-prose-linter";
import RegionBiomePanel from "./RegionBiomePanel.svelte";
import CorridorStudio from "./CorridorStudio.svelte";

function loadShippedRegion(filename: string): Record<string, unknown> {
  const full = path.resolve(process.cwd(), "..", "crates", "tacsim", "content", "atlas", filename);
  return JSON.parse(fs.readFileSync(full, "utf-8")) as Record<string, unknown>;
}

describe("Atlas Region Biome Packs & Theme Auditor (PR 62)", () => {
  it("audits shipped wide-site region.urvara_reach and relay region.kirkwood_depot at 100% health", () => {
    const urvaraDoc = loadShippedRegion("region.urvara_reach.json");
    const urvaraDef = (
      (urvaraDoc.entries as Record<string, Record<string, unknown>>)["region.urvara_reach"] as Record<
        string,
        unknown
      >
    ).def as Record<string, unknown>;
    const urvaraAudit = auditRegionBiome(urvaraDef);
    expect(urvaraAudit.gridCols).toBe(512);
    expect(urvaraAudit.gridRows).toBe(512);
    expect(urvaraAudit.errorCount).toBe(0);
    expect(urvaraAudit.warningCount).toBe(0);
    expect(urvaraAudit.biomeScore).toBe(100);

    const kirkwoodDoc = loadShippedRegion("region.kirkwood_depot.json");
    const kirkwoodDef = (
      (kirkwoodDoc.entries as Record<string, Record<string, unknown>>)[
        "region.kirkwood_depot"
      ] as Record<string, unknown>
    ).def as Record<string, unknown>;
    const kirkwoodAudit = auditRegionBiome(kirkwoodDef);
    expect(kirkwoodAudit.gridCols).toBe(40);
    expect(kirkwoodAudit.gridRows).toBe(40);
    expect(kirkwoodAudit.biomeScore).toBe(100);
  });

  it("flags invalid extent/surface/relief/theme guardrails and repairs them in one click in RegionBiomePanel", async () => {
    const brokenDef: Record<string, unknown> = {
      name: "Broken Ridge",
      kind: "surface",
      body: "ceres",
      extent: [
        [400, 400],
        [0, 0],
      ],
      datum_m: 0,
      ground_resolution_cm: 0,
      background: {
        surface: "lava",
        relief_cm: 900,
        relief_period_cm: 50,
        seed: 7,
      },
      theme: {
        name: "",
        banned: ["warp"],
        pov_rules: "",
      },
    };

    const initialAudit = auditRegionBiome(brokenDef);
    expect(initialAudit.errorCount).toBeGreaterThanOrEqual(2);
    expect(initialAudit.warningCount).toBeGreaterThanOrEqual(2);

    let patched: Record<string, unknown> | null = null;
    const { getByTestId, getByRole } = render(RegionBiomePanel, {
      props: {
        def: brokenDef,
        onChangeDef: (nextDef) => {
          patched = nextDef;
        },
      },
    });

    expect(getByTestId("region-biome-audit").textContent).toContain("INVALID_EXTENT");
    await fireEvent.click(getByRole("button", { name: /Normalize Biome & Theme Bounds/i }));
    expect(patched).not.toBeNull();

    const healedAudit = auditRegionBiome(patched!);
    expect(healedAudit.errorCount).toBe(0);
    expect(healedAudit.warningCount).toBe(0);
    expect(healedAudit.biomeScore).toBe(100);

    const direct = normalizeRegionBiomeBounds(brokenDef);
    expect(direct.fixedCount).toBeGreaterThanOrEqual(6);
  });

  it("mounts RegionBiomePanel directly when CorridorStudio opens a shipped region pack", () => {
    const urvaraDoc = loadShippedRegion("region.urvara_reach.json");
    const { getByTestId } = render(CorridorStudio, {
      props: {
        documentJson: urvaraDoc as unknown as JsonValue,
        onChange: () => {},
      },
    });
    const auditEl = getByTestId("region-biome-audit");
    expect(auditEl.textContent).toContain("100%");
    expect(auditEl.textContent).toContain("ceres");
  });

  it("renders multi-pack Region Atlas Matrix bar across active + staged region packs and exports Markdown", async () => {
    const ceresDoc = loadShippedRegion("region.ceres_freeport.json") as unknown as JsonValue;
    const titanDoc = loadShippedRegion("region.ligeia_terminal.json") as unknown as JsonValue;
    const { getByTestId } = render(CorridorStudio, {
      props: {
        documentJson: ceresDoc,
        stagedFiles: [
          {
            id: "region.ligeia_terminal",
            repoPath: "crates/tacsim/content/atlas/region.ligeia_terminal.json",
            baselineDoc: null,
            currentDoc: titanDoc,
            checked: true,
            digest: null,
            refusals: [],
            cascade: false,
            latchedVersion: null,
            preserveHistorical: false,
          },
        ],
        onChange: () => {},
      },
    });

    const atlasBar = getByTestId("region-atlas-matrix-bar");
    expect(atlasBar.textContent).toContain("Region Atlas:");
    expect(atlasBar.textContent).toContain("2 pack(s)");
    expect(atlasBar.textContent).toContain("2 body(ies)");
    expect(atlasBar.textContent).toContain("2 locality(ies)");

    await fireEvent.click(getByTestId("copy-region-atlas-md-btn"));
    expect(getByTestId("region-atlas-copy-note").textContent).toContain("Atlas Matrix (.md)");
  });
});
