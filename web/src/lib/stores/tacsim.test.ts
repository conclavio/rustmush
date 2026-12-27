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
import { BOARD_READS, readsOn } from "../tacsim/trade";
import { TacsimPortStore } from "./tacsim.svelte";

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

  it("keeps the rows behind a changed page on the open board until each page was read again", () => {
    store.activeModal = "trade";
    page(null, 40, 61, 51, 40);
    page(40, 21, 30, 21);
    page(21, null, 11, 10);
    page(null, 51, 71, 61, 51);
    expect(listed()).toEqual([71, 61, 51, 40, 30, 21, 11, 10]);
    expect(store.trade).toMatchObject({ hasMore: true, nextAfterId: 51 });
    // 40 and 21 are sold.
    page(51, 11, 30, 11);
    expect(listed()).toEqual([71, 61, 51, 30, 11, 10]);
    page(11, null);
    expect(listed()).toEqual([71, 61, 51, 30, 11]);
  });

  it("keeps no old rows behind the hundred that the open board reads by itself", () => {
    store.activeModal = "trade";
    const hundred = Array.from({ length: BOARD_READS }, (_, i) => 1_000 - i);
    page(null, 901, ...hundred);
    page(901, null, 900, 899);
    page(null, 902, 1_001, ...hundred.slice(0, 99));
    expect(listed()).toHaveLength(BOARD_READS);
    expect(readsOn(store.trade)).toBe(false);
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
    expect(refreshed.slice(1).map(([feed]) => feed)).toEqual(["port.trade", "port.finance", "port.industry", "port.jobs", "port.fleet", "port.operations"]);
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
