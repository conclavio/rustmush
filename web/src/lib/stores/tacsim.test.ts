// The Corridor port store's content sync and history capture (48e L8).
//
// clients:G1 — the server answers a `tacsim.content` pack only to
// `{ op: "pack", id }`; anything else is the manifest again. The store asks for
// each pack once, so a manifest repeat asks for nothing and a missing pack is
// never re-asked.
// clients:G5 — a `+market/history` reply is a heading and up to 24 week rows;
// the store keeps the whole reply, however many other lines the log shows.

import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { classifyPendingParserFamilies, TacsimPortStore, type PendingSysParserFamily } from "./tacsim.svelte";
import { parseMarketHistoryLines } from "../tacsim/economy";

type Call = [string, Record<string, unknown> | undefined];

function storeWithCalls(): { store: TacsimPortStore; calls: Call[] } {
  const calls: Call[] = [];
  const store = new TacsimPortStore({
    hasPanel: () => true,
    subscribePanel: (feed, params) => {
      calls.push([feed, params]);
      return true;
    },
    sendCommand: () => {},
    selfCharacterId: () => null,
  });
  return { store, calls };
}

describe("further market pages (B-475)", () => {
  const { store, calls } = storeWithCalls();
  const page = (venue: string, next: number | null, ...ids: number[]) =>
    store.observePortTrade({
      enabled: true,
      venue,
      next_after: next,
      listings: ids.map((id) => ({ id, side: id % 2 ? "ask" : "bid", good: "metals", available_qty: 5, unit_price_minor: 100 })),
    });
  const listed = () => [...store.trade.asks, ...store.trade.bids].map((r) => r.listingId).sort((a, b) => b - a);
  const loadMore = () => {
    store.requestPortTrade(store.trade.nextAfterId!);
    return calls.at(-1)![1]!["after"];
  };

  it("keeps page 1 when the reply to a refresh lands before page 2, or page 2 is answered twice", () => {
    page("ceres", 30, 51, 40, 30);
    expect([loadMore(), loadMore()]).toEqual([30, 30]);
    store.requestPortTrade();
    page("ceres", 30, 61, 40, 30);
    expect(listed()).toEqual([61, 40, 30]);
    page("ceres", 21, 25, 21);
    expect(listed()).toEqual([61, 40, 30, 25, 21]);
    // A third press lands between the two answers to the first ones.
    expect(loadMore()).toBe(21);
    page("ceres", 21, 25, 21);
    page("ceres", null, 11, 10);
    expect(listed()).toEqual([61, 40, 30, 25, 21, 11, 10]);

    page("ceres", 30, 61, 40, 30);
    expect(listed()).toEqual([61, 40, 30]);
    // Another port's list is no further page, although its ids are lower.
    page("stickney", null, 9, 8);
    page("stickney", null, 8);
    expect(listed()).toEqual([8]);
  });
});

const GOODS_JSON = readFileSync(
  resolve(__dirname, "../../../../crates/tacsim/content/market/goods.json"),
  "utf-8",
);

describe("tacsim.content pack sync (48e L8, clients:G1)", () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });
  afterEach(() => {
    vi.useRealTimers();
  });

  it("asks each wanted pack once with op pack, and never again", () => {
    const { store, calls } = storeWithCalls();
    const manifest = {
      op: "manifest",
      packs: [
        { id: "neighborhood.ceres_freeport", category: "neighborhood", sha256: "a" },
        { id: "cast.ceres_freeport", category: "cast", sha256: "b" },
        { id: "dray", category: "unit", sha256: "c" },
        { id: "goods", category: "market", sha256: "d" },
        { id: "arena.proving_ground", category: "arena", sha256: "e" },
      ],
    };
    store.observeContentFeed(manifest);
    vi.advanceTimersByTime(2_000);
    expect(calls).toEqual([
      ["tacsim.content", { op: "pack", id: "neighborhood.ceres_freeport" }],
      ["tacsim.content", { op: "pack", id: "cast.ceres_freeport" }],
      ["tacsim.content", { op: "pack", id: "dray" }],
      ["tacsim.content", { op: "pack", id: "goods" }],
    ]);

    // A manifest repeat (what the old `{ pack }` request got back each time)
    // and a pack the server no longer has ask for nothing more.
    calls.length = 0;
    store.observeContentFeed(manifest);
    store.observeContentFeed({ op: "pack", found: false, id: "dray" });
    store.observeContentFeed(manifest);
    vi.advanceTimersByTime(2_000);
    expect(calls).toEqual([]);

    // The pack reply loads.
    store.observeContentFeed({
      op: "pack",
      found: true,
      id: "goods",
      requested_id: "goods",
      category: "market",
      sha256: "d",
      json: GOODS_JSON,
    });
    expect(store.goodsById.get("torpedo")?.label).toBe("space torpedoes, canistered");
  });
});

describe("+market/history capture (48e L8, clients:G5)", () => {
  it("keeps a 24-week reply whole, heading and newest week included", () => {
    const { store } = storeWithCalls();
    store.openModal("trade");
    store.recordOutboundCommand("+market/history volatiles");
    store.observeSys("You check the board.");
    store.observeSys("House prices of Volatiles here, by IC week, newest first (24):");
    store.observeSys("  this IC week: ask 100.00 cr, bid 90.00 cr");
    store.observeSys("  last IC week: ask 99.00 cr, bid 89.00 cr");
    for (let n = 2; n < 24; n += 1) {
      store.observeSys(`  ${n} IC weeks ago: ask ${(100 - n).toFixed(2)} cr, bid 80.00 cr`);
    }
    store.observeSys("Margit says, \"Anything else?\"");

    const parsed = parseMarketHistoryLines(store.marketHistoryLines);
    expect(parsed.goodLabel).toBe("Volatiles");
    expect(parsed.rowsNewestFirst).toHaveLength(24);
    expect(parsed.latestAsk).toBe("100.00 cr");

    // A new heading starts a fresh reply: an earlier good's rows are gone.
    store.observeSys("House prices of Metals here, by IC week, newest first (1):");
    store.observeSys("  this IC week: ask 210.00 cr, bid 190.00 cr");
    store.observeSys("  last IC week: ask 1.00 cr, bid 1.00 cr");
    const metals = parseMarketHistoryLines(store.marketHistoryLines);
    expect(metals.goodLabel).toBe("Metals");
    expect(metals.rowsNewestFirst.map((r) => r.askText)).toEqual(["210.00 cr"]);
  });
});

describe("the desk that a reply feeds", () => {
  // Every parser family with the verbs that print its lines. A new family does not compile without a row.
  const VERBS: Record<PendingSysParserFamily, string[]> = {
    marketHistory: ["+market/history volatiles"],
    marketDepth: ["+market/depth volatiles"],
    jobBoard: ["+market/jobs", "+sortie/crew"],
    industry: ["+works", "+works/order", "+yard", "+yard/order"],
    debts: ["+debts", "+debts/pay 1"],
    sailingOrders: ["+ship", "+ship/orders", "+ship/order", "+ship/plan ceres", "+ship/hold"],
    coopStatement: ["+coop", "+coop/statement"],
    activeRoster: ["+sortie/contract", "+passage", "+passage/accept 1"],
    activeContracts: ["+haul", "+escort", "+survey", "+salvage", "+salvage/jobs"],
    salvageDesk: ["+salvage", "+salvage/forsale"],
    treasuryDesk: ["@account", "@econ/pay", "@hold", "@obligation", "@contract"],
    fleetCustody: ["@asset", "@vault", "@unitgrant/list"],
    wreckAndLedger: ["@salvage/status", "@inv/show 1", "@inv/reservations 1", "+ship/mind", "+bay"],
    autonomyAndCaptives: ["+ship", "+ship/posture", "+ship/captives", "@station/handoff", "+tv"],
    mindMarket: ["+minds", "+minds/mine", "@mind/publish"],
    stations: ["@station/show", "+stations"],
    journeyWorkshop: ["@journey", "@mind", "@mind/show 1"],
    campaignForcesOps: ["@op", "@op/full op1"],
    personalMarket: ["+market/mine", "+market/quote 1", "+market/orders"],
    inventoryLots: ["@inv/lots 1", "@inv/lot 1"],
    marketDirectory: ["+market/show 1"],
    bayReport: ["+bay", "+bay/order #1=all"],
    coreDesk: ["+core", "+core/offers", "+enduser", "+enduser/show", "+enduser/apply"],
    accountStanding: ["+credit", "+license", "+license/buy"],
    pilotCondition: ["+sortie/condition", "+sortie/extract"],
    miningClaims: ["+mine", "+claim/list", "+registry"],
    orbitalAssay: ["+mine/status"],
    worldAffairs: ["+operation"],
    squadAndLog: ["+party", "+party/leave 4"],
    quartersAndRelay: ["+home", "+guest", "+stations", "+focus"],
    complianceAndTickets: ["+enduser", "+enduser/apply"],
    travelSeatsOrders: ["+travel", "+stakeout", "+intercept", "+seat", "+crewcall"],
    relayFoundryAndMuster: ["+relaypair", "+relayfleet", "+muster"],
    fieldAndRigs: ["+field", "+tv", "+tv/1"],
    worldgenBuilder: ["+build"],
    simHistory: ["sim history"],
  };

  it("is reached from each of its own verbs (B-125)", () => {
    for (const [family, verbs] of Object.entries(VERBS))
      for (const verb of verbs) expect(classifyPendingParserFamilies(verb), verb).toContain(family);
  });

  it("has no reader for what is only read, for a desk that is gone, nor for one that reads a feed", () => {
    for (const verb of [
      "+clocks", "+chronicle", "+chronicle/archive 0", "+recap", "+npc/lore Ilse=charter", "+hull/box #91 24", "+relay/receipts",
      "@corridor/show ceres_stickney", "@tacsim/time show", "@tacsim/pack list", "@mind/doctrine Line",
      "@facility/list", "@wo/list", "@deposit/list", "@license/show", "@recovery/status", "+market/vendors",
      "+factions", "+faction Concord", "+standing", "+territory", "+relay", "+orders", "+orders/ack #1", "+order Ann=Go",
      "+record", "+jobs", "+job #1", "+request Lamp=Out", "+scene", "+timestop", "+intel", "+contacts", "+contact a1b2",
      "+order/report Ann=a1b2", "@prop/envelopes me", "+law", "+law/report 2 go", "+notes", "+note me/route=Go",
      "@formation/list", "@formation/show fm1", "@force/create lance=1", "+market/sell #412=#88",
    ])
      expect(classifyPendingParserFamilies(verb), verb).toEqual([]);
  });

  it("offers to confirm the end-user registration once the server shows its fee (B-125)", () => {
    const { store } = storeWithCalls();
    store.recordOutboundCommand("+enduser/apply");
    store.observeSys(
      "The Registry registers you as a Class III end user for 2500.00cr, once. To register, type: +enduser/apply go",
    );
    expect(store.complianceAndTickets.endUserPreviewArmed).toBe(true);
    expect(store.coreDeskLines).toHaveLength(1);
  });
});
