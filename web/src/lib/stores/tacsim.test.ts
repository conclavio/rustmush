// The Corridor port store's content sync and history capture (48e L8).
//
// clients:G1 — the server answers a `tacsim.content` pack only to
// `{ op: "pack", id }`; anything else is the manifest again. The store asks for
// each pack once, so a manifest repeat asks for nothing and a missing pack is
// never re-asked.

import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import type { RoomView } from "../proto";
import { classifyPendingParserFamilies, TacsimPortStore, type PendingSysParserFamily } from "./tacsim.svelte";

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
  const { store } = storeWithCalls();
  /** The answer to a request for the page after a listing, or for the first page. */
  const page = (after: number | null, next: number | null, ...ids: number[]) =>
    store.observePortTrade({
      params: after === null ? { sections: ["listings"] } : { after, sections: ["listings"] },
      venue: "ceres",
      next_after: next,
      listings: ids.map((id) => ({ id, side: id % 2 ? "ask" : "bid", good: "metals", available_qty: 5, unit_price_minor: 100 })),
    });
  const listed = () => [...store.trade.asks, ...store.trade.bids].map((r) => r.listingId).sort((a, b) => b - a);

  it("puts each page under the ones before it, once, and begins again with the first", () => {
    page(null, 30, 51, 40, 30);
    store.loadMoreListings();
    expect(store.tradePage).toBe(30);
    page(30, 21, 25, 21);
    page(30, 21, 25, 21);
    expect(listed()).toEqual([51, 40, 30, 25, 21]);
    // An answer with other sections leaves the board and its pages as they are.
    store.observePortTrade({ params: { sections: ["ship"] }, venue: "ceres", ship: null });
    expect(listed()).toEqual([51, 40, 30, 25, 21]);
    store.loadMoreListings();
    expect(store.tradePage).toBe(21);

    // The board is read again, and a new listing has moved its pages: the old page would leave a gap.
    page(null, 40, 61, 51, 40);
    expect(store.tradePage).toBeNull();
    page(21, null, 11, 10);
    expect(listed()).toEqual([61, 51, 40]);
  });
});

describe("what comes with a hint", () => {
  it("calls the first hold that it reads no purchase, and the goods that land later one", () => {
    const { store } = storeWithCalls();
    const ship = (kg: number) => ({ hull_id: "#1", docked: true, stowage: { tank_kg: kg, tank_limit_kg: 80_000, items: [] } });
    const texts = () => store.tradeDeltas.map((delta) => delta.text);
    store.observePortTrade({ params: { sections: ["simulator"] }, balance_minor: 50_000, simulator: null });
    store.observePortTrade({ params: { sections: ["ship"] }, balance_minor: 50_000, ship: ship(20_000) });
    expect(texts()).toEqual([]);
    store.observePortTrade({ params: { sections: ["ship"] }, balance_minor: 40_000, ship: ship(30_000) });
    expect(texts()).toEqual(["-100.00cr", "+10t Propellant"]);
  });

  it("asks for the simulator alone on a line, and only while a player stands in its lobby", () => {
    const refreshed: [string, readonly string[]][] = [];
    const store = new TacsimPortStore({
      hasPanel: () => true,
      subscribePanel: () => true,
      refreshFeed: (feed, sections) => refreshed.push([feed, sections]),
      sendCommand: () => {},
      selfCharacterId: () => null,
    });
    const line = () => store.observeNarrative({ kind: "emit", text: "A pod hums." });
    line();
    store.activeModal = "trade";
    line();
    expect(refreshed).toEqual([]);
    store.activeModal = null;
    store.serverStationRoomEntry = "room.simulator_lobby";
    line();
    line();
    expect(refreshed).toEqual([["port.trade", ["simulator"]]]);
    expect(store.roomSections).toEqual(["simulator"]);
    store.serverStationRoomEntry = "room.c05_berth_gallery";
    expect(store.roomSections).toContain("berth");
    // Another room can be another port, with a board of its own. The same room again is none.
    const room = (id: string) => store.observeRoom({ id, name: "A room", desc: [], contents: [], exits: [], ambient: {} } as unknown as RoomView);
    room("#1");
    room("#1");
    expect(refreshed).toHaveLength(1);
    room("#2");
    expect(refreshed.slice(1).map(([feed]) => feed)).toEqual(["port.trade", "port.finance"]);
    // The simulator center and the bay of a ship have lists of their own.
    expect(refreshed[1]![1]).toContain("simulator_history");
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

describe("the desk that a reply feeds", () => {
  // Every parser family with the verbs that print its lines. A new family does not compile without a row.
  const VERBS: Record<PendingSysParserFamily, string[]> = {
    jobBoard: ["+market/jobs", "+sortie/crew"],
    industry: ["+works", "+works/order", "+yard", "+yard/order"],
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
    inventoryLots: ["@inv/lots 1", "@inv/lot 1"],
    bayReport: ["+bay", "+bay/order #1=all"],
    coreDesk: ["+core", "+core/offers", "+enduser", "+enduser/show", "+enduser/apply"],
    accountStanding: ["+license", "+license/buy"],
    pilotCondition: ["+sortie/condition", "+sortie/extract"],
    miningClaims: ["+mine", "+claim/list", "+registry"],
    orbitalAssay: ["+mine/status"],
    worldAffairs: ["+operation"],
    complianceAndTickets: ["+enduser", "+enduser/apply"],
    worldgenBuilder: ["+build"],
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
      "+travel", "+travel/status", "+travel/cancel", "+stakeout", "+stakeout/end", "+intercept Ann", "+intercept/release #2",
      "+seat/list", "+seat/accept op1/seat4", "+crewcall/list", "+muster op1", "+muster/lock op1",
      "+relaypair", "+relaypair/stock", "+relayfleet", "+relayfleet/fund",
      "+home", "+home/leave 4", "+guest", "+guest/add Ilse", "+party", "+party/leave 4", "+field", "+field/void", "+focus", "+focus/release",
      "+market/history volatiles", "+market/depth volatiles", "+market/mine", "+market/orders", "+market/show 1", "+market/quote 1",
      "+market/accept 1", "+debts", "+debts/pay 1", "+credit", "+locker",
      "@mind/prove a VS b", "@mind/proves", "@mind/proving 4", "@mind/report 4", "@mind/cancel 4", "@mind/forget 4",
      "@formation/list", "@formation/show fm1", "@force/create lance=1", "+market/sell #412=#88", "sim history",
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
