import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  auditWorkspaceCrossPackRefs,
  buildEffectiveWorkspaceCatalog,
  syncWorkspaceCrossPackRefs,
  type CrossPackOverlayFileInput,
} from "./staged-catalog-overlay";

describe("staged-catalog-overlay", () => {
  it("validates brand-new staged station + cast + unit + space_fit with zero false positives", () => {
    const staged: CrossPackOverlayFileInput[] = [
      {
        id: "neighborhood.new_outpost",
        repoPath: "atlas/neighborhood.new_outpost.json",
        baselineDoc: null,
        currentDoc: {
          manifest: { id: "neighborhood.new_outpost", version: 1, kind: "neighborhood" },
          entries: {
            "room.o01_dock": { kind: "room", def: { name: "Dock", zone: "public" } },
            "room.o02_concourse": { kind: "room", def: { name: "Outpost Concourse", zone: "public" } },
          },
        },
      },
      {
        id: "tacsim.cast.new_outpost",
        repoPath: "cast/new_outpost.json",
        baselineDoc: null,
        currentDoc: {
          manifest: { id: "tacsim.cast.new_outpost", version: 1, kind: "campaign_seed" },
          entries: {
            "npc.warden": {
              kind: "npc",
              def: { name: "Warden", room_pack: "neighborhood.new_outpost", room: "room.o02_concourse", tier: "minor", profile: {} },
            },
          },
        },
      },
      {
        id: "tacsim.unit.new_frigate",
        repoPath: "units/new_frigate.json",
        baselineDoc: null,
        currentDoc: {
          manifest: { id: "tacsim.unit.new_frigate", version: 1, kind: "rules_definition" },
          entries: {
            "tacsim.unit.new_frigate": { kind: "unit", def: { label: "New Frigate", class: "ship" } },
          },
        },
      },
      {
        id: "tacsim.space.fits",
        repoPath: "space/fits.json",
        baselineDoc: null,
        currentDoc: {
          manifest: { id: "tacsim.space.fits", version: 1, kind: "rules_definition" },
          entries: {
            "fit.new_frigate": { kind: "space_fit", def: { hull: "tacsim.unit.new_frigate" } },
          },
        },
      },
    ];

    const eff = buildEffectiveWorkspaceCatalog(staged, null);
    expect(eff.summary.overlaidStationCount).toBe(1);
    expect(eff.summary.overlaidNpcCount).toBe(1);
    expect(eff.summary.overlaidUnitCount).toBe(1);

    const audit = auditWorkspaceCrossPackRefs(staged, null);
    expect(audit.clean).toBe(true);
    expect(audit.brokenLinksCount).toBe(0);
    expect(audit.totalLinksChecked).toBe(2);
    expect(audit.consistencyScore).toBe(100);
  });

  it("audits real shipped Ceres station, cast, goods, and industry packs cleanly together", () => {
    const root = resolve(process.cwd(), "../crates/tacsim/content");
    const load = (rel: string): JsonValue =>
      JSON.parse(readFileSync(resolve(root, rel), "utf8")) as JsonValue;

    const staged: CrossPackOverlayFileInput[] = [
      {
        id: "neighborhood.ceres_freeport",
        repoPath: "atlas/neighborhood.ceres_freeport.json",
        baselineDoc: load("atlas/neighborhood.ceres_freeport.json"),
        currentDoc: load("atlas/neighborhood.ceres_freeport.json"),
      },
      {
        id: "tacsim.cast.ceres_freeport",
        repoPath: "cast/ceres_freeport.json",
        baselineDoc: load("cast/ceres_freeport.json"),
        currentDoc: load("cast/ceres_freeport.json"),
      },
      {
        id: "tacsim.market.goods",
        repoPath: "market/goods.json",
        baselineDoc: load("market/goods.json"),
        currentDoc: load("market/goods.json"),
      },
      {
        id: "tacsim.industry.recipes",
        repoPath: "industry/recipes-v2.json",
        baselineDoc: load("industry/recipes-v2.json"),
        currentDoc: load("industry/recipes-v2.json"),
      },
    ];

    const audit = auditWorkspaceCrossPackRefs(staged, null);
    expect(audit.totalLinksChecked).toBeGreaterThanOrEqual(20);
    expect(audit.brokenLinksCount).toBe(0);
    expect(audit.clean).toBe(true);
    expect(syncWorkspaceCrossPackRefs(staged, null).synced).toBe(false);
  });
});
