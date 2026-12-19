import { describe, expect, it } from "vitest";
import { buildStorefrontBundleDraft, validateStorefrontBundle } from "./storefront-bundle";

describe("storefront-bundle", () => {
  it("validates and builds a 3-file cross-linked storefront bundle", () => {
    const spec = {
      stationSlug: "ceres_freeport",
      portId: "ceres_port",
      roomId: "room.c10_slack_line",
      vendorSlug: "belt_alloys",
      orgName: "Belt Alloys Factor",
      clerkName: "Tamsin Sato",
      capitalMajor: 75000,
      faction: "company",
      goods: [
        {
          good: "structural_alloys",
          askPriceMajor: 720,
          stockQty: 240,
          bidPriceMajor: 540,
          intakeQty: 120,
        },
      ],
    };

    const val = validateStorefrontBundle(spec);
    expect(val.ok).toBe(true);
    expect(val.storefrontItemRef).toBe("neighborhood.ceres_freeport.item.belt_alloys_manifold");
    expect(val.signatoryNpcRef).toBe("neighborhood.ceres_freeport.npc.belt_alloys_clerk");

    const res = buildStorefrontBundleDraft(spec);
    expect(res.primary.repoPath).toBe("atlas/neighborhood.ceres_freeport.json");
    expect(res.companions.length).toBe(2);
    expect(res.companions[0]?.repoPath).toBe("cast/ceres_freeport.json");
    expect(res.companions[1]?.repoPath).toBe("lane/ceres_phobos.json");

    const lane = res.companions[1]!.doc as {
      entries: Record<string, { def: { orgs: Array<{ id: string }>; vendors: Array<{ storefront: string; signatory: string; bids?: unknown[] }> } }>;
    };
    const port = lane.entries.ceres_port!.def;
    expect(port.orgs[0]?.id).toBe("belt_alloys");
    expect(port.vendors[0]?.storefront).toBe(val.storefrontItemRef);
    expect(port.vendors[0]?.signatory).toBe(val.signatoryNpcRef);
    expect(port.vendors[0]?.bids?.length).toBe(1);
  });

  it("reports validation errors on missing room or empty goods", () => {
    const val = validateStorefrontBundle({
      stationSlug: "ceres_freeport",
      portId: "ceres_port",
      roomId: "",
      vendorSlug: "x",
      orgName: "",
      clerkName: "A",
      capitalMajor: -10,
      faction: "company",
      goods: [],
    });
    expect(val.ok).toBe(false);
    expect(val.errors.length).toBeGreaterThanOrEqual(3);
  });

  it("rejects inverted or negative vendor bid spreads before staging", () => {
    const inverted = validateStorefrontBundle({
      stationSlug: "ceres_freeport",
      portId: "ceres_port",
      roomId: "room.c10_slack_line",
      vendorSlug: "bad_factor",
      orgName: "Bad Factor",
      clerkName: "A. Clerk",
      capitalMajor: 50000,
      faction: "company",
      goods: [{ good: "water", askPriceMajor: 100, stockQty: 50, bidPriceMajor: 100 }],
    });
    expect(inverted.ok).toBe(false);
    expect(inverted.errors.some((e) => e.includes("strictly below ask"))).toBe(true);
  });

  it("rejects duplicate commodity ids and non-positive bid intake quantities", () => {
    const dup = validateStorefrontBundle({
      stationSlug: "ceres_freeport",
      portId: "ceres_port",
      roomId: "room.c10_slack_line",
      vendorSlug: "dup_factor",
      orgName: "Dup Factor",
      clerkName: "B. Clerk",
      capitalMajor: 50000,
      faction: "syndicate",
      goods: [
        { good: "water", askPriceMajor: 100, stockQty: 50, bidPriceMajor: 60, intakeQty: 0 },
        { good: "WATER", askPriceMajor: 120, stockQty: 20 },
      ],
    });
    expect(dup.ok).toBe(false);
    expect(dup.errors.some((e) => e.includes("Duplicate commodity id"))).toBe(true);
    expect(dup.errors.some((e) => e.includes("Intake quantity"))).toBe(true);
  });
});
