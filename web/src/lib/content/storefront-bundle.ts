// Multi-File Storefront Bundle Composer: co-authors a cross-linked Station
// Manifold Item (`atlas/neighborhood.<station>.json`), Signatory Clerk NPC
// (`cast/<station>.json`), and Port Vendor + Org (`lane/ceres_phobos.json`)
// in one coordinated workspace bundle (Content Studio PR 14).
import type { JsonValue } from "../proto";
import { newPackRegistrationSnippet, type CatalogData } from "./store";
import { sanitizeSlug, type WizardResult } from "./studio-wizards";

/** One commodity line: the vendor sells it (an ask, with stock) or buys it (a bid), never both. */
export interface StorefrontGoodSpec {
  good: string;
  /** 0 on a line that only buys. */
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

/** A line that buys: a bid and no ask. */
function buysOnly(g: StorefrontGoodSpec): boolean {
  return (g.bidPriceMajor ?? 0) > 0 && !(g.askPriceMajor > 0);
}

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
    if (!buysOnly(g)) {
      if (g.askPriceMajor <= 0) errors.push(`Ask price for ${g.good} must be positive.`);
      if (g.stockQty <= 0) errors.push(`Initial stock for ${g.good} must be positive.`);
    }
    if (g.bidPriceMajor !== undefined) {
      if (!Number.isFinite(g.bidPriceMajor) || g.bidPriceMajor < 0) {
        errors.push(`Bid price for ${g.good} cannot be negative.`);
      } else if (g.bidPriceMajor > 0 && g.askPriceMajor > 0) {
        errors.push(
          `A vendor cannot both sell and buy ${g.good}. Set its ask to 0 to buy it, or its bid to 0 to sell it.`,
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
 * 1. Station storefront manifold item (`atlas/neighborhood.<station>.json`), in the port's staff
 *    spine, where the engine wants a vendor's store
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

  const lanePort = (
    (existingLaneDoc as { entries?: Record<string, { def?: { rooms?: Record<string, string> } }> } | null | undefined)
      ?.entries?.[portId]
  )?.def;
  const portRooms = lanePort?.rooms ?? {};
  const inStation = (ref: string): string =>
    ref.startsWith(`${stationPackId}.`) ? ref.slice(stationPackId.length + 1) : ref;
  const counterRoom = portRooms.spine ? inStation(portRooms.spine) : roomId;
  // The boards that show the vendor's lines: the port's own room roles, the clerk's room first.
  const boardRoles = Object.keys(portRooms).filter((role) => role !== "spine");
  const homeBoard =
    boardRoles.find((role) => inStation(portRooms[role]!) === roomId) ??
    (boardRoles.includes("exchange") ? "exchange" : boardRoles[0]);
  const askBoards = homeBoard === undefined ? [] : [homeBoard];
  const bidBoards =
    boardRoles.includes("receiving") && homeBoard !== "receiving" ? ["receiving", ...askBoards] : askBoards;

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
      room: counterRoom,
      desc: `A brass-bound factor counter and transfer manifold operated by ${orgName}.`,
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
  const sold = spec.goods.filter((g) => !buysOnly(g));
  const stock = sold.map((g) => ({
    good: g.good,
    qty: Math.max(1, Math.round(g.stockQty)),
    grade: 50,
    issue: 1,
  }));
  const asks = sold.map((g) => ({
    good: g.good,
    price_major: Math.max(1, Math.round(g.askPriceMajor)),
    boards: askBoards,
  }));
  const bids = spec.goods
    .filter((g) => typeof g.bidPriceMajor === "number" && g.bidPriceMajor > 0)
    .map((g) => ({
      good: g.good,
      price_major: Math.max(1, Math.round(g.bidPriceMajor!)),
      intake: Math.max(10, Math.round(g.intakeQty ?? 120)),
      boards: bidBoards,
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
  // The wizard run again over its own packs edits its vendor, and keeps what the form cannot set.
  // The form sets the bids: with none there, the old ones go, as an old ask or stock row does.
  const mine = vendors.findIndex((v) => v.org === vendorSlug && v.storefront === storefrontRef);
  const vendor = { ...vendors[mine], ...vendorObj };
  if (bids.length === 0) delete vendor.bids;
  vendors.splice(mine < 0 ? vendors.length : mine, 1, vendor);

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

export type StorefrontBundleGrade = "A" | "B" | "C" | "D" | "F";

export type StorefrontBundleFindingCode =
  | "VALIDATION_ERROR"
  | "UNKNOWN_STATION_PACK"
  | "UNKNOWN_STATION_ROOM"
  | "UNKNOWN_PORT_ID"
  | "UNKNOWN_COMMODITY"
  | "UNDERCAPITALIZED_BID_EXPOSURE"
  | "THIN_LIQUIDITY_BUFFER"
  | "EXTREME_ASK_PRICE_DEVIATION";

export interface StorefrontBundleFinding {
  severity: "error" | "warning";
  code: StorefrontBundleFindingCode;
  target: string;
  autoFixable: boolean;
  message: string;
}

export interface StorefrontBundleEconomicsReport {
  inventoryValueMajor: number;
  totalBidExposureMajor: number;
  capitalMajor: number;
  recommendedCapitalMajor: number;
  bidCoveragePct: number;
  errorCount: number;
  warningCount: number;
  autoFixableCount: number;
  readinessScore: number;
  grade: StorefrontBundleGrade;
  /** This client's own audits found no error. Only the server's Check says a pack is ready. */
  clientAuditsClean: boolean;
  findings: StorefrontBundleFinding[];
  summary: string;
}

export interface StorefrontBundleAutoTuneResult {
  tunedSpec: StorefrontBundleSpec;
  changed: boolean;
  tunedCapital: boolean;
  tunedPricesCount: number;
  fixedRoomOrPortCount: number;
  totalActions: number;
  beforeReport: StorefrontBundleEconomicsReport;
  afterReport: StorefrontBundleEconomicsReport;
  summary: string;
}

function cmpOrdinalSf(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function roundAwaySf(v: number): number {
  return v >= 0 ? Math.floor(v + 0.5) : -Math.floor(-v + 0.5);
}

function gradeForSfScore(score: number): StorefrontBundleGrade {
  if (score >= 90) return "A";
  if (score >= 75) return "B";
  if (score >= 60) return "C";
  if (score >= 40) return "D";
  return "F";
}

function pickStorefrontAnchorRoom(rooms: ReadonlyArray<{ id: string }>): string {
  const hints = ["exchange", "concourse", "slack", "market", "commons", "plaza"];
  for (const h of hints) {
    const m = rooms.find((r) => r.id.toLowerCase().includes(h));
    if (m) return m.id;
  }
  return rooms[0]?.id ?? "";
}

/**
 * Evaluate a 3-file Storefront Bundle specification for economic solvency,
 * reference price alignment, and live catalog cross-pack
 * integrity before staging (Engine #112).
 */
export function analyzeStorefrontBundleEconomics(
  spec: StorefrontBundleSpec,
  catalog: CatalogData | null = null,
): StorefrontBundleEconomicsReport {
  const validation = validateStorefrontBundle(spec);
  const findings: StorefrontBundleFinding[] = [];
  for (const err of validation.errors) {
    findings.push({
      severity: "error",
      code: "VALIDATION_ERROR",
      target: "spec",
      autoFixable: false,
      message: err,
    });
  }

  const stationSlug = sanitizeSlug(spec.stationSlug, "ceres_freeport");
  const stationPackId = `neighborhood.${stationSlug}`;
  const portId = sanitizeSlug(spec.portId, `${stationSlug}_port`);
  const roomId = spec.roomId.trim();

  if (catalog && catalog.stations.length > 0) {
    const matchedStation = catalog.stations.find((s) => s.pack_id === stationPackId) ?? null;
    if (!matchedStation) {
      findings.push({
        severity: "warning",
        code: "UNKNOWN_STATION_PACK",
        target: stationPackId,
        autoFixable: false,
        message: `Station pack '${stationPackId}' is not present in the loaded catalog.`,
      });
    } else if (roomId && matchedStation.rooms.length > 0) {
      const hasRoom = matchedStation.rooms.some((r) => r.id === roomId);
      if (!hasRoom) {
        findings.push({
          severity: "error",
          code: "UNKNOWN_STATION_ROOM",
          target: roomId,
          autoFixable: true,
          message: `Room '${roomId}' does not exist in '${stationPackId}'.`,
        });
      }
    }
  }

  if (catalog && catalog.ports.length > 0) {
    const hasPort = catalog.ports.some((p) => p.id === portId);
    if (!hasPort) {
      const matchingAreaPort = catalog.ports.find((p) => p.area === stationPackId) ?? null;
      findings.push({
        severity: "warning",
        code: "UNKNOWN_PORT_ID",
        target: portId,
        autoFixable: matchingAreaPort !== null,
        message: `Port '${portId}' is not present in the loaded corridor catalog.`,
      });
    }
  }

  const goodsById = new Map<string, number>();
  if (catalog && catalog.goods.length > 0) {
    for (const cg of catalog.goods) {
      goodsById.set(cg.id, cg.reference_major ?? 0);
    }
  }

  let inventoryValueMajor = 0;
  let totalBidExposureMajor = 0;

  for (const g of spec.goods) {
    const gid = g.good.trim();
    const ask = Number.isFinite(g.askPriceMajor) && g.askPriceMajor > 0 ? roundAwaySf(g.askPriceMajor) : 0;
    const stock = Number.isFinite(g.stockQty) && g.stockQty > 0 ? roundAwaySf(g.stockQty) : 0;
    inventoryValueMajor += ask * stock;

    if (gid && goodsById.size > 0) {
      if (!goodsById.has(gid)) {
        findings.push({
          severity: "warning",
          code: "UNKNOWN_COMMODITY",
          target: gid,
          autoFixable: false,
          message: `Commodity '${gid}' is not defined in the loaded market goods catalog.`,
        });
      } else {
        const refMajor = goodsById.get(gid) ?? 0;
        if (refMajor > 0 && ask > 0 && (ask < refMajor * 0.5 || ask > refMajor * 2.5)) {
          findings.push({
            severity: "warning",
            code: "EXTREME_ASK_PRICE_DEVIATION",
            target: gid,
            autoFixable: true,
            message: `Ask price (${ask} Cr) for '${gid}' deviates sharply from reference (${roundAwaySf(refMajor)} Cr).`,
          });
        }
      }
    }

    if (typeof g.bidPriceMajor === "number" && Number.isFinite(g.bidPriceMajor) && g.bidPriceMajor > 0) {
      const bid = roundAwaySf(g.bidPriceMajor);
      const intake =
        typeof g.intakeQty === "number" && Number.isFinite(g.intakeQty) && g.intakeQty > 0
          ? roundAwaySf(g.intakeQty)
          : 120;
      totalBidExposureMajor += bid * intake;
    }
  }

  const capitalMajor =
    Number.isFinite(spec.capitalMajor) && spec.capitalMajor > 0 ? roundAwaySf(spec.capitalMajor) : 0;
  const recommendedCapitalMajor = Math.max(
    25000,
    roundAwaySf(totalBidExposureMajor * 1.5),
    roundAwaySf(inventoryValueMajor * 0.25),
  );
  const bidCoveragePct =
    totalBidExposureMajor === 0
      ? 100
      : Math.min(999, roundAwaySf((capitalMajor * 100) / totalBidExposureMajor));

  if (totalBidExposureMajor > 0 && capitalMajor < totalBidExposureMajor) {
    findings.push({
      severity: "error",
      code: "UNDERCAPITALIZED_BID_EXPOSURE",
      target: "capitalMajor",
      autoFixable: true,
      message: `Starting capital (${capitalMajor} Cr) cannot cover full buyback bid exposure (${totalBidExposureMajor} Cr).`,
    });
  } else if (capitalMajor > 0 && capitalMajor < recommendedCapitalMajor) {
    findings.push({
      severity: "warning",
      code: "THIN_LIQUIDITY_BUFFER",
      target: "capitalMajor",
      autoFixable: true,
      message: `Starting capital (${capitalMajor} Cr) is below recommended solvency buffer (${recommendedCapitalMajor} Cr).`,
    });
  }

  findings.sort(
    (a, b) =>
      (a.severity === "error" ? 0 : 1) - (b.severity === "error" ? 0 : 1) ||
      cmpOrdinalSf(a.code, b.code) ||
      cmpOrdinalSf(a.target, b.target),
  );

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity === "warning").length;
  const autoFixableCount = findings.filter((f) => f.autoFixable).length;
  const rawScore = Math.max(0, 100 - errorCount * 22 - warningCount * 8);
  const readinessScore = errorCount > 0 ? Math.min(rawScore, 74) : rawScore;
  const grade = gradeForSfScore(readinessScore);
  const clientAuditsClean = errorCount === 0 && readinessScore >= 80;

  return {
    inventoryValueMajor,
    totalBidExposureMajor,
    capitalMajor,
    recommendedCapitalMajor,
    bidCoveragePct,
    errorCount,
    warningCount,
    autoFixableCount,
    readinessScore,
    grade,
    clientAuditsClean,
    findings,
    summary: `Storefront Grade ${grade} ${readinessScore}% · Stock ${inventoryValueMajor} Cr · Bid Exposure ${totalBidExposureMajor} Cr · Coverage ${bidCoveragePct}% · ${errorCount}e/${warningCount}w`,
  };
}

/**
 * 1-Click Strictly Idempotent Storefront Bundle Economic & Cross-Pack Auto-Tuner:
 * repairs room/port bindings against catalog, anchors extreme ask prices to catalog
 * reference +15%, and sizes org starting capital
 * to the recommended solvency buffer (Engine #112).
 */
export function autoTuneStorefrontBundleSpec(
  spec: StorefrontBundleSpec,
  catalog: CatalogData | null = null,
): StorefrontBundleAutoTuneResult {
  const beforeReport = analyzeStorefrontBundleEconomics(spec, catalog);
  const tuned: StorefrontBundleSpec = {
    ...spec,
    goods: spec.goods.map((g) => ({ ...g })),
  };

  let fixedRoomOrPortCount = 0;
  let tunedPricesCount = 0;
  let tunedCapital = false;

  const stationSlug = sanitizeSlug(tuned.stationSlug, "ceres_freeport");
  const stationPackId = `neighborhood.${stationSlug}`;

  if (catalog && catalog.stations.length > 0) {
    const matchedStation = catalog.stations.find((s) => s.pack_id === stationPackId) ?? null;
    if (matchedStation && matchedStation.rooms.length > 0) {
      const hasRoom = matchedStation.rooms.some((r) => r.id === tuned.roomId.trim());
      if (!hasRoom) {
        const anchor = pickStorefrontAnchorRoom(matchedStation.rooms);
        if (anchor) {
          tuned.roomId = anchor;
          fixedRoomOrPortCount += 1;
        }
      }
    }
  }

  if (catalog && catalog.ports.length > 0) {
    const portId = sanitizeSlug(tuned.portId, `${stationSlug}_port`);
    if (!catalog.ports.some((p) => p.id === portId)) {
      const matchPort = catalog.ports.find((p) => p.area === stationPackId) ?? null;
      if (matchPort) {
        tuned.portId = matchPort.id;
        fixedRoomOrPortCount += 1;
      }
    }
  }

  const goodsById = new Map<string, number>();
  if (catalog && catalog.goods.length > 0) {
    for (const cg of catalog.goods) goodsById.set(cg.id, cg.reference_major ?? 0);
  }

  let tunedInventoryValue = 0;
  let tunedBidExposure = 0;
  for (const g of tuned.goods) {
    const gid = g.good.trim();
    const refMajor = goodsById.get(gid) ?? 0;
    if (!buysOnly(g)) {
      if (
        !Number.isFinite(g.askPriceMajor) ||
        g.askPriceMajor <= 0 ||
        (refMajor > 0 && (g.askPriceMajor < refMajor * 0.5 || g.askPriceMajor > refMajor * 2.5))
      ) {
        g.askPriceMajor = Math.max(10, roundAwaySf(refMajor > 0 ? refMajor * 1.15 : 320));
        tunedPricesCount += 1;
      }
      if (!Number.isFinite(g.stockQty) || g.stockQty <= 0) {
        g.stockQty = 120;
        tunedPricesCount += 1;
      }
      tunedInventoryValue += roundAwaySf(g.askPriceMajor) * roundAwaySf(g.stockQty);
    }

    if (typeof g.bidPriceMajor === "number" && Number.isFinite(g.bidPriceMajor) && g.bidPriceMajor > 0) {
      if (g.intakeQty === undefined || !Number.isFinite(g.intakeQty) || g.intakeQty <= 0) {
        g.intakeQty = 120;
        tunedPricesCount += 1;
      }
      tunedBidExposure += roundAwaySf(g.bidPriceMajor) * roundAwaySf(g.intakeQty);
    }
  }

  const recCap = Math.max(
    25000,
    roundAwaySf(tunedBidExposure * 1.5),
    roundAwaySf(tunedInventoryValue * 0.25),
  );
  if (!Number.isFinite(tuned.capitalMajor) || roundAwaySf(tuned.capitalMajor) < recCap) {
    tuned.capitalMajor = recCap;
    tunedCapital = true;
  }

  const totalActions = fixedRoomOrPortCount + tunedPricesCount + (tunedCapital ? 1 : 0);
  const changed = totalActions > 0;
  const afterReport = changed ? analyzeStorefrontBundleEconomics(tuned, catalog) : beforeReport;

  return {
    tunedSpec: tuned,
    changed,
    tunedCapital,
    tunedPricesCount,
    fixedRoomOrPortCount,
    totalActions,
    beforeReport,
    afterReport,
    summary: changed
      ? `Auto-tuned storefront bundle (${totalActions} action(s): Grade ${beforeReport.grade} ${beforeReport.readinessScore}% -> Grade ${afterReport.grade} ${afterReport.readinessScore}%, capital ${tuned.capitalMajor} Cr).`
      : "Storefront bundle economics and bindings are already optimal.",
  };
}
