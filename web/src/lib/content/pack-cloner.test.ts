import { describe, expect, it } from "vitest";
import { cloneDocumentWithNewSlug } from "./pack-cloner";

describe("pack-cloner", () => {
  it("clones a unit pack with remapped manifest id, unit entry key, label, and reset version/digest", () => {
    const unitDoc = {
      manifest: { id: "tacsim.pack.corvette", version: 5, kind: "rules_definition", digest: "deadbeef" },
      entries: {
        "tacsim.unit.corvette": {
          kind: "unit",
          def: { label: "Republic Corvette", class: "capital" },
        },
      },
    };
    const res = cloneDocumentWithNewSlug(
      unitDoc,
      "tacsim.pack.corvette",
      "units/corvette.json",
      "corvette_escort",
      "Belt Escort Corvette",
    );
    expect(res.primary.id).toBe("tacsim.pack.corvette_escort");
    expect(res.primary.repoPath).toBe("units/corvette_escort.json");
    expect(res.primary.tab).toBe("units");

    const cloned = res.primary.doc as {
      manifest: { id: string; version: number; digest: string };
      entries: Record<string, { def: { label: string } }>;
    };
    expect(cloned.manifest.id).toBe("tacsim.pack.corvette_escort");
    expect(cloned.manifest.version).toBe(1);
    expect(cloned.manifest.digest).toBe("0".repeat(64));
    expect(cloned.entries["tacsim.unit.corvette_escort"]?.def.label).toBe("Belt Escort Corvette");
    expect(cloned.entries["tacsim.unit.corvette"]).toBeUndefined();
  });

  it("clones a station neighborhood pack and rewrites internal neighborhood references", () => {
    const stDoc = {
      manifest: { id: "neighborhood.ceres_freeport", version: 12, kind: "campaign_seed", digest: "abc" },
      entries: {
        "room.c01": {
          kind: "room",
          def: { name: "Dock", link: "neighborhood.ceres_freeport.room.c02" },
        },
      },
    };
    const res = cloneDocumentWithNewSlug(
      stDoc,
      "neighborhood.ceres_freeport",
      "atlas/neighborhood.ceres_freeport.json",
      "pallas_hub",
    );
    expect(res.primary.id).toBe("neighborhood.pallas_hub");
    expect(res.primary.repoPath).toBe("atlas/neighborhood.pallas_hub.json");
    const cloned = res.primary.doc as { entries: { "room.c01": { def: { link: string } } } };
    expect(cloned.entries["room.c01"].def.link).toBe("neighborhood.pallas_hub.room.c02");
  });
});
