// A run counts only what went into the hold of a ship.
import { describe, expect, it } from "vitest";

import { emptyPortTradeSnapshot } from "./tradePlans";
import {
  departureCheck, evaluateQuestStowageReadiness, extractActiveTradeNeeds, extractQuestSuggestedAction, formatQuestHoldReadinessSummary,
  matchesQuestTradeRow, needsOriginPortProcurement, QuestsStore, resolveContextualTradeNeed,
} from "../stores/quests.svelte";
import type { SectionView } from "../stores/portFeeds.svelte";
import { passageOfView } from "./passage";
import { purchaseUnrecorded, questPurchase } from "./questPurchase";
import { boughtElsewhere, hasNoPlace, lockerNote, type ShipPlace, waitWords } from "./runPurchase";
import { questShop } from "./shops";
import type { PortListingRow, PortTradeSnapshot } from "./trade";

type Json = Record<string, unknown>;

const RUN = { kind: "trade", origin: "ceres", destination: "stickney", commodity: "metals", quantity: 60 };
const BUY = { kind: "market_purchase", market: "ceres", commodity: "metals", quantity: 60 };
const BUYS = { have: 20, need: 60, pending: 0, stage: "buy" };

const HERE: ShipPlace = { venueId: "ceres", hullDocked: true, hullPort: "ceres_port" };
const AT_LUNA: ShipPlace = { ...HERE, hullPort: "luna_port" };
const LOCKER = { venueId: "ceres", hullDocked: false, hullPort: null, locker: { open: true } } as ShipPlace;

function active(...steps: { objective: Json; progress?: Json | null }[]) {
  const store = new QuestsStore();
  store.applyFrame({
    active: [{
      key: "q", title: "Metals Down the Corridor", next_step: "",
      checkpoints: steps.map((step, i) => ({ id: `s${i}`, title: "A step", instructions: "", room_entry: "room.p07_receiving", checked: false, live_ready: false, ...step })),
    }],
  });
  return store.active;
}
const need = (...steps: Parameters<typeof active>) => extractActiveTradeNeeds(active(...steps), "q")[0]!;

describe("where the goods of a run are bought", () => {
  const run = need({ objective: RUN, progress: BUYS });

  it("is at the port where it begins, with the ship there", () => {
    expect(boughtElsewhere(run, HERE)).toBeNull();
    for (const away of [AT_LUNA, LOCKER, { venueId: "ceres", berthState: "settled" as const }]) {
      expect(boughtElsewhere(run, away)).toBe("here once your ship is here");
    }
    expect(boughtElsewhere(run, { ...HERE, voyage: {} as never })).toBe("here, but your ship is cleared to leave");
    expect(boughtElsewhere(run, { ...HERE, venueId: "luna", hullPort: "luna_port" })).toBe("at Ceres Freeport");
    expect(waitWords(run, AT_LUNA)).toBe("40 t of metal concentrate, bought here once your ship is here");
  });

  it("is open while nobody has said where the ship is, and from a server that does not count", () => {
    expect(boughtElsewhere(run, { venueId: "ceres" })).toBeNull();
    expect(boughtElsewhere(run, null)).toBeNull();
    expect(boughtElsewhere(need({ objective: RUN }), AT_LUNA)).toBeNull();
  });

  it("does not hold up a purchase of its own, but one for a run of the same quest", () => {
    const count = { have: 0, need: 60, pending: 0, stage: null };
    expect(boughtElsewhere(need({ objective: BUY, progress: count }), AT_LUNA)).toBeNull();
    expect(boughtElsewhere(need({ objective: BUY, progress: count }, { objective: RUN, progress: BUYS }), AT_LUNA)).toBe("here once your ship is here");
    expect(boughtElsewhere(need({ objective: BUY, progress: count }, { objective: { ...RUN, origin: "luna" }, progress: BUYS }), AT_LUNA)).toBeNull();
  });

  it("lets nothing be bought for a quest while the ship is cleared to leave", () => {
    const cleared = { ...HERE, voyage: {} as never };
    const count = { have: 10, need: 60, pending: 0, stage: null };
    expect(waitWords(need({ objective: BUY, progress: count }), cleared)).toBe("50 t of metal concentrate, bought here, but your ship is cleared to leave");
    // All of it is bought, and she sails with it.
    expect(boughtElsewhere(need({ objective: RUN, progress: { have: 0, need: 60, pending: 0, stage: "sell" } }), cleared)).toBeNull();
    expect(boughtElsewhere(need({ objective: BUY, progress: { ...count, have: 60 } }), cleared)).toBeNull();
  });

  it("takes the purchase, the shop and the button of the quest away until she is here", () => {
    const ask = { listingId: 7, side: "ask", goodId: "metals", itemName: "metal concentrate", quantity: 90, unitPriceMinor: 100, unit: "t", shop: "metals" } as PortListingRow;
    const board = (place: ShipPlace): PortTradeSnapshot => ({ ...emptyPortTradeSnapshot(), ...place, asks: [ask], shops: [{ id: "metals", name: "Metals", keeperId: null, keeperName: null, rooms: [], ownList: false }] });
    const stowage = { cargoKg: 0, cargoMaxKg: 100_000, cargoL: 0, cargoMaxL: 120_000, propellantKg: 0, propellantMaxKg: 0, provisionsCrewDays: 0, provisionsMaxCrewDays: 0, cargoLines: [] };
    const [quest] = active({ objective: RUN, progress: BUYS });
    const of = (place: ShipPlace) => [
      questPurchase(run, stowage, board(place), new Map(), "ceres") !== null,
      questShop(run, board(place), "ceres") !== null,
      extractQuestSuggestedAction(quest!, stowage, "ceres", board(place))?.label ?? null,
    ];
    expect(of(HERE)).toEqual([true, true, "Buy Cargo (+market/list)"]);
    expect(of(AT_LUNA)).toEqual([false, false, null]);
  });
});

// 20 t were bought into the locker and 40 t into the hold, and then the 20 t were loaded: all 60 t are aboard.
describe("a run whose goods are not all bought into the hold", () => {
  const steps = [{ objective: RUN, progress: { have: 40, need: 60, pending: 0, stage: "buy" } }];
  const run = need(...steps);
  const holding = (qty: number) => ({
    ...emptyPortTradeSnapshot().stowage, cargoMaxKg: 100_000, cargoMaxL: 120_000, propellantKg: 50_000, provisionsCrewDays: 90,
    cargoLines: [{ good: "metals", label: "metal concentrate", qty, unit: "t", massKg: qty * 1_000 }],
  });
  const ask = { listingId: 7, side: "ask", goodId: "metals", itemName: "metal concentrate", quantity: 90, unitPriceMinor: 100, unit: "t" } as PortListingRow;
  const board: PortTradeSnapshot = { ...emptyPortTradeSnapshot(), ...HERE, asks: [ask] };

  it("still buys what the server misses, whatever lies aboard", () => {
    for (const aboard of [40, 60, 75]) {
      const hold = holding(aboard);
      expect(resolveContextualTradeNeed([run], hold, [ask])).toMatchObject({ wantsBuy: true, leftToBuy: 20 });
      expect(evaluateQuestStowageReadiness(run, hold)).toMatchObject({ currentQty: 40, targetQty: 60, ready: false });
      expect(questPurchase(run, hold, board, new Map(), "ceres")?.qty).toBe(20);
      const [quest] = active(...steps);
      expect(extractQuestSuggestedAction(quest!, hold, "ceres", board)?.label).toBe("Buy Cargo (+market/list)");
      expect(formatQuestHoldReadinessSummary(quest!, hold)).toMatchObject({ tag: "[HOLD]", text: "METALS: 40/60 u", ready: false });
      expect(needsOriginPortProcurement([quest!], "q", hold)).toBe(true);
      // The words of the step say why some of it does not count.
      expect(purchaseUnrecorded([run], hold)).toBeNull();
      const unread = passageOfView({ state: "loading", data: null } as unknown as SectionView);
      const dest = { questTitle: "", portId: "stickney", portLabel: "Stickney Yards" };
      expect(departureCheck(dest, run, hold, unread)).toMatchObject({ tag: "[CARGO MISSING]", cargoQty: 40, cargoOk: false });
    }
  });

  it("has no more of it than lies in the hold, and none that was all there before", () => {
    expect(evaluateQuestStowageReadiness(run, holding(15))).toMatchObject({ currentQty: 15, ready: false });
    const none = need({ objective: RUN, progress: { have: 0, need: 60, pending: 0, stage: "buy" } });
    expect(evaluateQuestStowageReadiness(none, holding(60))).toMatchObject({ currentQty: 0, ready: false });
    expect(questPurchase(none, holding(60), board, new Map(), "ceres")?.qty).toBe(60);
  });

  it("goes on when the server has counted it all, and by the hold for a server that does not count", () => {
    const sells = need({ objective: RUN, progress: { have: 0, need: 60, pending: 0, stage: "sell" } });
    for (const it of [sells, need({ objective: RUN })]) {
      expect(resolveContextualTradeNeed([it], holding(60), [ask])).toMatchObject({ wantsBuy: false, wantsSell: true });
      expect(questPurchase(it, holding(60), board, new Map(), "ceres")).toBeNull();
    }
  });

  it("buys for a purchase of its own what the server misses too", () => {
    const own = need({ objective: BUY, progress: { have: 20, need: 60, pending: 0, stage: null } });
    // 20 t of it lie in the locker, or 60 t were aboard before.
    for (const aboard of [0, 60]) expect(questPurchase(own, holding(aboard), board, new Map(), "ceres")?.qty).toBe(40);
  });
});

describe("a purchase by hand into the locker", () => {
  const words = '. The goods go into your locker here and do not count for "Metals Down the Corridor", which wants them bought into the hold of your ship';
  it("says that it does not count for an open run of the good", () => {
    const quests = active({ objective: RUN, progress: BUYS });
    const open = { ...AT_LUNA, locker: { open: true } } as ShipPlace;
    expect(lockerNote(quests, ["tacsim:metals"], open)).toBe(words);
    expect(lockerNote(quests, ["metals"], LOCKER)).toBe(words);
    expect(lockerNote(quests, ["metals"], HERE)).toBe("");
    expect(lockerNote(quests, ["carbon_ore"], open)).toBe("");
    // Nothing goes into a locker that nobody has opened, nor into one that was not read.
    for (const locker of [null, { open: false }]) expect(lockerNote(quests, ["metals"], { ...AT_LUNA, locker } as ShipPlace)).toBe("");
    // The run has all that it needs, or the purchase is a step of its own.
    expect(lockerNote(active({ objective: RUN, progress: { ...BUYS, stage: "sell" } }), ["metals"], open)).toBe("");
    expect(lockerNote(active({ objective: BUY, progress: BUYS }), ["metals"], open)).toBe("");
  });

  it("is off only where the server says that no locker is open and the ship does not lie here", () => {
    const closed = { open: false } as ShipPlace["locker"];
    const at = (place: ShipPlace): boolean => hasNoPlace(place);
    expect([at({ ...AT_LUNA, locker: closed }), at({ venueId: "ceres", hullDocked: false, locker: closed })]).toEqual([true, true]);
    expect([at({ ...HERE, locker: closed }), at(LOCKER), at(AT_LUNA), at({ ...AT_LUNA, locker: null })]).toEqual([false, false, false, false]);
  });
});

describe("a row that a person posted", () => {
  const both = need({ objective: RUN });
  it("is for no quest, on either side, and a row without the field is as before", () => {
    for (const isBid of [false, true]) {
      expect(matchesQuestTradeRow(both, { goodId: "metals", party: "person" }, isBid)).toBe(false);
      for (const party of ["house", "organization", undefined] as const) expect(matchesQuestTradeRow(both, { goodId: "metals", party }, isBid)).toBe(true);
    }
    const [first, second] = [{ ...both, commoditySlug: "carbon_ore" }, both];
    const picked = (party: "house" | "person") => resolveContextualTradeNeed([first, second], null, [{ goodId: "metals", party }])?.commoditySlug;
    expect([picked("house"), picked("person")]).toEqual(["metals", "carbon_ore"]);
  });
});
