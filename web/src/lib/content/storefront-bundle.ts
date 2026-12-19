// Multi-File Storefront Bundle Composer: co-authors a cross-linked Station
// Manifold Item (`atlas/neighborhood.<station>.json`), Signatory Clerk NPC
// (`cast/<station>.json`), and Port Vendor + Org (`lane/ceres_phobos.json`)
// in one coordinated workspace bundle (Content Studio PR 14).
import type { JsonValue } from "../proto";
import { newPackRegistrationSnippet } from "./store";
import { sanitizeSlug, type WizardResult } from "./studio-wizards";

export interface StorefrontGoodSpec {
  good: string;
  askPriceMajor: number;
  stockQty: number;
  bidPriceMajor?: number;
  intakeQty?: number;
}

export interface StorefrontBundleSpec {
  stationSlug: string;
  portId: string;
  roomId: string;
  vendorSlug: string;
  orgName: string;
  clerkName: string;
  capitalMajor: number;
  faction: string;
  goods: StorefrontGoodSpec[];
}

export interface StorefrontBundleValidation {
  ok: boolean;
  errors: string[];
  storefrontItemRef: string;
  signatoryNpcRef: string;
  orgId: string;
}

const ZERO_DIGEST = "0".repeat(64);

/** Validate a multi-file storefront bundle specification before staging. */
export function validateStorefrontBundle(
  spec: StorefrontBundleSpec,
): StorefrontBundleValidation {
  const errors: string[] = [];
  const stationSlug = sanitizeSlug(spec.stationSlug, "ceres_freeport");
  const vendorSlug = sanitizeSlug(spec.vendorSlug, "belt_factor");
  const roomId = spec.roomId.trim();

  if (!roomId) errors.push("Room entry id is required (e.g. room.c10_slack_line).");
  if (!spec.orgName.trim()) errors.push("Organization display name cannot be empty.");
  if (!spec.clerkName.trim()) errors.push("Signatory clerk name cannot be empty.");
  if (!Number.isFinite(spec.capitalMajor) || spec.capitalMajor <= 0) {
    errors.push("Organization starting capital must be positive.");
  }
  if (spec.goods.length === 0) {
    errors.push("At least one stocked commodity is required for the storefront.");
  }
  const seenGoods = new Set<string>();
  for (const g of spec.goods) {
    const trimmedGood = g.good.trim();
    if (!trimmedGood) {
      errors.push("Commodity id cannot be empty.");
    } else {
      const normalized = trimmedGood.toLowerCase();
      if (seenGoods.has(normalized)) {
        errors.push(`Duplicate commodity id "${trimmedGood}".`);
      } else {
        seenGoods.add(normalized);
      }
    }
    if (g.askPriceMajor <= 0) errors.push(`Ask price for ${g.good} must be positive.`);
    if (g.stockQty <= 0) errors.push(`Initial stock for ${g.good} must be positive.`);
    if (g.bidPriceMajor !== undefined) {
      if (!Number.isFinite(g.bidPriceMajor) || g.bidPriceMajor < 0) {
        errors.push(`Bid price for ${g.good} cannot be negative.`);
      } else if (g.bidPriceMajor > 0 && g.bidPriceMajor >= g.askPriceMajor) {
        errors.push(
          `Bid price (${g.bidPriceMajor}) for ${g.good} must be strictly below ask price (${g.askPriceMajor}).`,
        );
      } else if (
        g.bidPriceMajor > 0 &&
        g.intakeQty !== undefined &&
        (!Number.isFinite(g.intakeQty) || g.intakeQty <= 0)
      ) {
        errors.push(`Intake quantity for ${g.good} must be positive.`);
      }
    }
  }

  return {
    ok: errors.length === 0,
    errors,
    storefrontItemRef: `neighborhood.${stationSlug}.item.${vendorSlug}_manifold`,
    signatoryNpcRef: `neighborhood.${stationSlug}.npc.${vendorSlug}_clerk`,
    orgId: vendorSlug,
  };
}

/**
 * Generate a 3-file coordinated Storefront Bundle ready to stage into the
 * Multi-File Workspace & GitHub PR Drawer:
 * 1. Station storefront manifold item (`atlas/neighborhood.<station>.json`)
 * 2. Signatory clerk NPC (`cast/<station>.json`)
 * 3. Port org + vendor entry (`lane/<vendor>_storefront.json` or patched port snippet)
 */
export function buildStorefrontBundleDraft(
  spec: StorefrontBundleSpec,
  existingStationDoc?: JsonValue | null,
  existingCastDoc?: JsonValue | null,
  existingLaneDoc?: JsonValue | null,
): WizardResult {
  const stationSlug = sanitizeSlug(spec.stationSlug, "ceres_freeport");
  const vendorSlug = sanitizeSlug(spec.vendorSlug, "belt_factor");
  const portId = sanitizeSlug(spec.portId, `${stationSlug}_port`);
  const roomId = spec.roomId.trim() || "room.concourse";
  const orgName = spec.orgName.trim() || "Belt Factor Syndicate";
  const clerkName = spec.clerkName.trim() || "Factor Clerk";
  const capitalMajor = Math.max(1000, Math.round(spec.capitalMajor));
  const faction = spec.faction.trim() || "company";

  const stationPackId = `neighborhood.${stationSlug}`;
  const castPackId = `tacsim.cast.${stationSlug}`;
  const itemEntryId = `item.${vendorSlug}_manifold`;
  const npcEntryId = `npc.${vendorSlug}_clerk`;
  const storefrontRef = `${stationPackId}.${itemEntryId}`;
  const signatoryRef = `${stationPackId}.${npcEntryId}`;

  // 1. Station neighborhood pack (patch existing if provided, else scaffold)
  const stationDoc: Record<string, unknown> =
    existingStationDoc && typeof existingStationDoc === "object" && !Array.isArray(existingStationDoc)
      ? (JSON.parse(JSON.stringify(existingStationDoc)) as Record<string, unknown>)
      : {
          manifest: {
            id: stationPackId,
            version: 1,
            kind: "campaign_seed",
            digest: ZERO_DIGEST,
            requires: [],
          },
          entries: {},
        };
  const stationEntries = ((stationDoc.entries ?? {}) as Record<string, unknown>);
  stationEntries[itemEntryId] = {
    kind: "item",
    def: {
      name: `${orgName} Counter`,
      room: roomId,
      desc: `A brass-bound factor counter and transfer manifold operated by ${orgName}.`,
      tags: ["storefront", "trade"],
    },
  };
  stationDoc.entries = stationEntries;

  // 2. Station cast pack (patch existing if provided, else scaffold)
  const castDoc: Record<string, unknown> =
    existingCastDoc && typeof existingCastDoc === "object" && !Array.isArray(existingCastDoc)
      ? (JSON.parse(JSON.stringify(existingCastDoc)) as Record<string, unknown>)
      : {
          manifest: {
            id: castPackId,
            version: 1,
            kind: "campaign_seed",
            digest: ZERO_DIGEST,
            requires: [{ id: stationPackId, version: 1 }],
          },
          entries: {},
        };
  const castEntries = ((castDoc.entries ?? {}) as Record<string, unknown>);
  castEntries[npcEntryId] = {
    kind: "npc",
    def: {
      name: clerkName,
      tier: "minor",
      room_pack: stationPackId,
      room: roomId,
      tags: ["trade", `org_${vendorSlug}`],
      profile: {
        persona: `${clerkName} is the bonded signatory for ${orgName}, keeping transfer chits, warehouse seals, and spot quotes squared to the half-ton.`,
        background: `Worked corridor brokerage counters before taking the signatory stamp for ${orgName} at ${stationSlug}.`,
        speech_style: "Crisp, ledger-minded, and attentive to cargo manifests.",
        goals: [
          `Maintain stocked inventory at ${orgName}'s counter.`,
          "Verify bills of lading and issue timely settlement chits.",
        ],
        knows: [
          `Current ${orgName} spot asks and warehouse intake quotas.`,
          "Station berth schedules and transfer manifold procedures.",
        ],
        does_not_know: ["Confidential fleet patrol orders."],
        fallback: ["Show your manifest at the manifold and I will quote a firm rate."],
        interfaces: ["help", "coop"],
        command_refs: ["+market", "+coop", "look"],
      },
    },
  };
  castDoc.entries = castEntries;

  // 3. Corridor lane pack vendor + org (patch existing lane doc if provided, else scaffold)
  const laneDoc: Record<string, unknown> =
    existingLaneDoc && typeof existingLaneDoc === "object" && !Array.isArray(existingLaneDoc)
      ? (JSON.parse(JSON.stringify(existingLaneDoc)) as Record<string, unknown>)
      : {
          manifest: {
            id: "tacsim.lane.ceres_phobos",
            version: 1,
            kind: "campaign_seed",
            digest: ZERO_DIGEST,
            requires: [],
          },
          entries: {
            [portId]: {
              kind: "port",
              def: {
                location: stationSlug,
                venue: stationSlug,
                area: stationPackId,
                orgs: [],
                vendors: [],
              },
            },
          },
        };
  const laneEntries = ((laneDoc.entries ?? {}) as Record<string, Record<string, unknown>>);
  const portEntry = laneEntries[portId] ?? {
    kind: "port",
    def: {
      location: stationSlug,
      venue: stationSlug,
      area: stationPackId,
      orgs: [],
      vendors: [],
    },
  };
  const portDef = (portEntry.def ?? {}) as Record<string, unknown>;
  const orgs = Array.isArray(portDef.orgs) ? [...(portDef.orgs as Array<Record<string, unknown>>)] : [];
  if (!orgs.some((o) => o.id === vendorSlug)) {
    orgs.push({
      id: vendorSlug,
      name: orgName,
      capital_major: capitalMajor,
      faction,
      roles: ["acceptor"],
    });
  }
  const vendors = Array.isArray(portDef.vendors)
    ? [...(portDef.vendors as Array<Record<string, unknown>>)]
    : [];
  const stock = spec.goods.map((g) => ({
    good: g.good,
    qty: Math.max(1, Math.round(g.stockQty)),
    grade: 50,
    issue: 1,
  }));
  const asks = spec.goods.map((g) => ({
    good: g.good,
    price_major: Math.max(1, Math.round(g.askPriceMajor)),
    boards: ["exchange"],
  }));
  const bids = spec.goods
    .filter((g) => typeof g.bidPriceMajor === "number" && g.bidPriceMajor > 0)
    .map((g) => ({
      good: g.good,
      price_major: Math.max(1, Math.round(g.bidPriceMajor!)),
      intake: Math.max(10, Math.round(g.intakeQty ?? 120)),
      boards: ["receiving", "exchange"],
      refresh: { per_ic_day: 20, cap: Math.max(20, Math.round(g.intakeQty ?? 120)) },
    }));
  const vendorObj: Record<string, unknown> = {
    org: vendorSlug,
    storefront: storefrontRef,
    agent: `${portId}.clerk`,
    signatory: signatoryRef,
    stock,
    asks,
  };
  if (bids.length > 0) vendorObj.bids = bids;
  vendors.push(vendorObj);

  portDef.orgs = orgs;
  portDef.vendors = vendors;
  portEntry.def = portDef;
  laneEntries[portId] = portEntry;
  laneDoc.entries = laneEntries;

  return {
    primary: {
      id: stationPackId,
      repoPath: `atlas/${stationPackId}.json`,
      tab: "stations",
      doc: stationDoc as JsonValue,
      registrationSnippet: newPackRegistrationSnippet(stationPackId, `atlas/${stationPackId}.json`),
    },
    companions: [
      {
        id: castPackId,
        repoPath: `cast/${stationSlug}.json`,
        tab: "npcs",
        doc: castDoc as JsonValue,
        registrationSnippet: newPackRegistrationSnippet(castPackId, `cast/${stationSlug}.json`),
      },
      {
        id: "tacsim.lane.ceres_phobos",
        repoPath: "lane/ceres_phobos.json",
        tab: "corridor",
        doc: laneDoc as JsonValue,
        registrationSnippet: newPackRegistrationSnippet("tacsim.lane.ceres_phobos", "lane/ceres_phobos.json"),
      },
    ],
    summary: `Staged 3-file Storefront Bundle for "${orgName}" (${storefrontRef} + ${signatoryRef} + port vendor on ${portId}).`,
  };
}
