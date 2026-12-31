// A run counts only what went into the hold of a ship.
import { describe, expect, it } from "vitest";

import { emptyPortTradeSnapshot } from "./tradePlans";
import { extractQuestSuggestedAction, extractActiveTradeNeeds, matchesQuestTradeRow, QuestsStore, resolveContextualTradeNeed } from "../stores/quests.svelte";
import { questPurchase } from "./questPurchase";
import { boughtElsewhere, lockerNote, type ShipPlace, waitWords } from "./runPurchase";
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

describe("a purchase by hand into the locker", () => {
  const words = '. The goods go into your locker here and do not count for "Metals Down the Corridor", which wants them bought into the hold of your ship';
  it("says that it does not count for an open run of the good", () => {
    const quests = active({ objective: RUN, progress: BUYS });
    expect(lockerNote(quests, ["tacsim:metals"], AT_LUNA)).toBe(words);
    expect(lockerNote(quests, ["metals"], LOCKER)).toBe(words);
    expect(lockerNote(quests, ["metals"], HERE)).toBe("");
    expect(lockerNote(quests, ["carbon_ore"], AT_LUNA)).toBe("");
    // The run has all that it needs, or the purchase is a step of its own.
    expect(lockerNote(active({ objective: RUN, progress: { ...BUYS, stage: "sell" } }), ["metals"], AT_LUNA)).toBe("");
    expect(lockerNote(active({ objective: BUY, progress: BUYS }), ["metals"], AT_LUNA)).toBe("");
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
