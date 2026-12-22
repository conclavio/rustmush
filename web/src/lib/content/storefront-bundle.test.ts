import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { buildStorefrontBundleDraft, validateStorefrontBundle, type StorefrontGoodSpec } from "./storefront-bundle";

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
        },
        { good: "carbon_ore", askPriceMajor: 0, stockQty: 0, bidPriceMajor: 50, intakeQty: 120 },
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
      entries: Record<string, { def: { orgs: Array<{ id: string }>; vendors: Array<{ storefront: string; signatory: string; stock: unknown[]; asks: unknown[]; bids?: unknown[] }> } }>;
    };
    const port = lane.entries.ceres_port!.def;
    expect(port.orgs[0]?.id).toBe("belt_alloys");
    expect(port.vendors[0]?.storefront).toBe(val.storefrontItemRef);
    expect(port.vendors[0]?.signatory).toBe(val.signatoryNpcRef);
    expect(port.vendors[0]?.stock).toHaveLength(1);
    expect(port.vendors[0]?.asks).toHaveLength(1);
    expect(port.vendors[0]?.bids?.length).toBe(1);
    // B-018: the station pack refuses `tags` on an item.
    const station = res.primary.doc as { entries: Record<string, { def: Record<string, unknown> }> };
    expect(Object.keys(station.entries["item.belt_alloys_manifold"]!.def)).toEqual(["name", "room", "desc"]);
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

  it("B-018: refuses a good that the vendor would both sell and buy", () => {
    const both = validateStorefrontBundle({
      stationSlug: "ceres_freeport",
      portId: "ceres_port",
      roomId: "room.c10_slack_line",
      vendorSlug: "bad_factor",
      orgName: "Bad Factor",
      clerkName: "A. Clerk",
      capitalMajor: 50000,
      faction: "company",
      goods: [{ good: "water", askPriceMajor: 100, stockQty: 50, bidPriceMajor: 60 }],
    });
    expect(both.ok).toBe(false);
    expect(both.errors).toEqual([
      "A vendor cannot both sell and buy water. Set its ask to 0 to buy it, or its bid to 0 to sell it.",
    ]);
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
        { good: "water", askPriceMajor: 0, stockQty: 0, bidPriceMajor: 60, intakeQty: 0 },
        { good: "WATER", askPriceMajor: 120, stockQty: 20 },
      ],
    });
    expect(dup.ok).toBe(false);
    expect(dup.errors.some((e) => e.includes("Duplicate commodity id"))).toBe(true);
    expect(dup.errors.some((e) => e.includes("Intake quantity"))).toBe(true);
  });

  it("B-68: patches over shipped ceres_phobos lane, station, and cast packs while preserving all existing entries", () => {
    const contentRoot = resolve(process.cwd(), "../crates/tacsim/content");
    const shippedStation = JSON.parse(
      readFileSync(resolve(contentRoot, "atlas/neighborhood.ceres_freeport.json"), "utf8"),
    ) as JsonValue;
    const shippedCast = JSON.parse(
      readFileSync(resolve(contentRoot, "cast/ceres_freeport.json"), "utf8"),
    ) as JsonValue;
    const shippedLane = JSON.parse(
      readFileSync(resolve(contentRoot, "lane/ceres_phobos.json"), "utf8"),
    ) as JsonValue;

    const origStationKeys = Object.keys((shippedStation as { entries: Record<string, unknown> }).entries);
    const origCastKeys = Object.keys((shippedCast as { entries: Record<string, unknown> }).entries);
    const origLaneKeys = Object.keys((shippedLane as { entries: Record<string, unknown> }).entries);
    expect(origLaneKeys.length).toBeGreaterThan(20);
    expect(origStationKeys.length).toBeGreaterThan(10);

    const spec = {
      stationSlug: "ceres_freeport",
      portId: "ceres_port",
      roomId: "room.c10_slack_line",
      vendorSlug: "belt_alloys_test",
      orgName: "Belt Alloys Test",
      clerkName: "Tamsin Sato",
      capitalMajor: 75000,
      faction: "company",
      goods: [{ good: "structural_alloys", askPriceMajor: 720, stockQty: 240 }],
    };
    const res = buildStorefrontBundleDraft(spec, shippedStation, shippedCast, shippedLane);

    const patchedStation = (res.primary.doc as { entries: Record<string, unknown> }).entries;
    const patchedCast = (res.companions[0]!.doc as { entries: Record<string, unknown> }).entries;
    const patchedLane = (res.companions[1]!.doc as { entries: Record<string, unknown> }).entries;

    for (const k of origStationKeys) expect(patchedStation[k]).toBeDefined();
    for (const k of origCastKeys) expect(patchedCast[k]).toBeDefined();
    for (const k of origLaneKeys) expect(patchedLane[k]).toBeDefined();
    expect(patchedStation["item.belt_alloys_test_manifold"]).toBeDefined();
    expect(patchedCast["npc.belt_alloys_test_clerk"]).toBeDefined();
  });

  it("run twice over its own packs edits its vendor and adds no second one", () => {
    const spec = (vendorSlug: string, askPriceMajor: number) => ({
      stationSlug: "ceres_freeport",
      portId: "ceres_port",
      roomId: "room.c10_slack_line",
      vendorSlug,
      orgName: "Belt Alloys Test",
      clerkName: "Tamsin Sato",
      capitalMajor: 75000,
      faction: "company",
      goods: [{ good: "structural_alloys", askPriceMajor, stockQty: 240 }],
    });
    const over = (last: ReturnType<typeof buildStorefrontBundleDraft>, next: ReturnType<typeof spec>) =>
      buildStorefrontBundleDraft(next, last.primary.doc, last.companions[0]!.doc, last.companions[1]!.doc);
    const vendors = (res: ReturnType<typeof buildStorefrontBundleDraft>) =>
      (res.companions[1]!.doc as {
        entries: Record<string, { def: { vendors: Array<{ org: string; asks: Array<{ price_major: number }> }> } }>;
      }).entries.ceres_port!.def.vendors.map((v) => [v.org, v.asks[0]!.price_major]);

    const first = buildStorefrontBundleDraft(spec("one", 720));
    expect(over(first, spec("one", 720))).toEqual(first);
    const second = over(over(first, spec("two", 300)), spec("one", 800));
    expect(vendors(second)).toEqual([["one", 800], ["two", 300]]);

    // What the author added to the vendor by hand, and the form cannot set, stays.
    const byHand = { mill: { later: 1 } };
    const lane = second.companions[1]!.doc as { entries: Record<string, { def: { vendors: object[] } }> };
    Object.assign(lane.entries.ceres_port!.def.vendors[0]!, byHand);
    const third = over(second, spec("one", 900));
    expect(vendors(third)).toEqual([["one", 900], ["two", 300]]);
    expect((third.companions[1]!.doc as typeof lane).entries.ceres_port!.def.vendors[0]).toMatchObject(byHand);
  });

  it("run again without a bid leaves no old bid on its vendor", () => {
    const run = (goods: StorefrontGoodSpec[], last?: ReturnType<typeof buildStorefrontBundleDraft>) =>
      buildStorefrontBundleDraft(
        {
          stationSlug: "ceres_freeport",
          portId: "ceres_port",
          roomId: "room.c10_slack_line",
          vendorSlug: "one",
          orgName: "Belt Alloys Test",
          clerkName: "Tamsin Sato",
          capitalMajor: 75000,
          faction: "company",
          goods,
        },
        last?.primary.doc,
        last?.companions[0]!.doc,
        last?.companions[1]!.doc,
      );
    const lines = (res: ReturnType<typeof buildStorefrontBundleDraft>) => {
      type Row = { good: string };
      const [vendor] = (res.companions[1]!.doc as {
        entries: Record<string, { def: { vendors: Array<{ asks: Row[]; bids?: Row[] }> } }>;
      }).entries.ceres_port!.def.vendors;
      return [vendor!.asks.map((a) => a.good), "bids" in vendor! ? vendor.bids!.map((b) => b.good) : null];
    };
    const alloys = { good: "structural_alloys", askPriceMajor: 720, stockQty: 240 };
    const buysOre = { good: "carbon_ore", askPriceMajor: 0, stockQty: 0, bidPriceMajor: 50, intakeQty: 120 };

    const first = run([alloys, buysOre]);
    expect(lines(first)).toEqual([["structural_alloys"], ["carbon_ore"]]);
    // The good that it bought is now for sale: the server refuses a good both asked and bid.
    const sellsOre = { good: "carbon_ore", askPriceMajor: 90, stockQty: 40 };
    expect(lines(run([alloys, sellsOre], first))).toEqual([["structural_alloys", "carbon_ore"], null]);
    // The row is taken off the form.
    expect(lines(run([alloys], first))).toEqual([["structural_alloys"], null]);
  });
});
