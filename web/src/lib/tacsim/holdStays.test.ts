// What the sale of the whole hold leaves aboard. The table of steps is that of Unity's `TacSimHoldSalesTests`.
import { describe, expect, it } from "vitest";

import { type ActiveQuestView, QuestsStore } from "../stores/quests.svelte";
import { cargoOfTheQuests, holdStays, notCounted, portOfTheHold, staysWords } from "./holdStays";
import type { CargoLine } from "./spatial";

type Json = Record<string, unknown>;

const HAUL = { kind: "trade", origin: "ceres", destination: "stickney", commodity: "metals", quantity: 60 };
const SALE = { kind: "market_sale", market: "ceres", commodity: "metals", quantity: 20 };
const WORKS = { kind: "works_order", market: "ceres", recipe: "structural_alloys", runs: 4 };
const at = (have: number, need: number, pending: number, stage: string): Json => ({ have, need, pending, stage });

/** One quest for each step, as the feed brings them. */
function quests(...steps: { objective: Json | null; progress?: Json; done?: string }[]): ActiveQuestView[] {
  const store = new QuestsStore();
  store.applyFrame({
    active: steps.map(({ objective, progress, done }, i) => ({
      key: `q${i}`, title: `Quest ${i}`, next_step: "",
      checkpoints: [{ id: "s", title: "A step", instructions: "Sell the metals", checked: false, live_ready: false, objective, progress, ...(done ? { [done]: true } : {}) }],
    })),
  });
  return store.active;
}

const said = (active: ActiveQuestView[], here: string): string =>
  [...cargoOfTheQuests(active, here)].map(([good, { note, port }]) => `${good} ${note} ${port}`).join("|");

describe("what the quests want of the hold", () => {
  it.each([
    ["metals sell_there stickney", HAUL, undefined, "ceres"],
    ["metals sell_there stickney", HAUL, undefined, ""],
    ["metals sells_here stickney", HAUL, undefined, "stickney"],
    ["metals sell_there ceres", SALE, undefined, "stickney"],
    ["metals sells_here ceres", SALE, undefined, "ceres"],
    ["metals works ceres", WORKS, undefined, "ceres"],
    // All of it is bought for the quest or on its way, and none of it is sold.
    ["metals sell_there stickney", HAUL, at(40, 60, 20, "buy"), "ceres"],
    ["", HAUL, at(40, 60, 20, "sell"), "ceres"],
    ["metals sell_there stickney", HAUL, at(20, 60, 20, "sell"), "ceres"],
    // What lay aboard before the quest does not count, neither here nor where the quest sells it.
    ["", HAUL, at(0, 60, 0, "buy"), "stickney"],
    ["", HAUL, at(0, 60, 0, "buy"), "ceres"],
    ["metals sell_there stickney", HAUL, at(0, 60, 20, "buy"), "ceres"],
    ["metals works ceres", WORKS, at(0, 4, 4, "supply"), "ceres"],
    ["", WORKS, at(0, 4, 4, "working"), "ceres"],
    ["", { kind: "surface_mine", commodity: "metals", quantity: 1 }, undefined, "ceres"],
    ["", { ...WORKS, recipe: "of_a_later_build" }, undefined, "ceres"],
    ["", null, undefined, "ceres"],
  ])("is %j", (wants, objective, progress, here) => {
    expect(said(quests({ objective, progress }), here)).toBe(wants);
  });

  it("keeps it aboard when one of two quests does, and wants nothing for a step that is done", () => {
    for (const steps of [[SALE, WORKS, HAUL], [HAUL, WORKS, SALE]]) {
      expect(said(quests(...steps.map((objective) => ({ objective }))), "ceres")).toBe("metals sell_there stickney");
    }
    expect(said(quests({ objective: SALE }, { objective: WORKS }), "ceres")).toBe("metals works ceres");
    for (const done of ["checked", "live_ready"]) expect(said(quests({ objective: HAUL, done }), "ceres")).toBe("");
  });

  it("sells nothing here while the ship is elsewhere or cleared to leave", () => {
    const ship = { venueId: "ceres", hullDocked: true, hullPort: "ceres_port", voyage: null };
    expect(portOfTheHold(ship)).toBe("ceres");
    expect(portOfTheHold({ ...ship, hullPort: "luna_port" })).toBe("");
    expect(portOfTheHold({ ...ship, voyage: {} as never })).toBe("");
  });
});

describe("what stays aboard", () => {
  const lot = (good: string, label: string, more: Partial<CargoLine> = {}): CargoLine => ({ good, label, qty: 5, unit: "t", massKg: 5_000, ...more });
  const bidOf = (party?: "house" | "person") => ({ listingId: 9, unitPriceMinor: 100, priceText: "1.00cr", qty: 5, ...(party ? { party } : {}) });

  it("is what a quest wants elsewhere, finds, parts, kits and munitions, with Unity's words", () => {
    const stays = holdStays(
      [
        lot("metals", "metal concentrate"),
        lot("carbon_ore", "carbon ore, run-of-mine"),
        lot("tacsim.part.plant.light_mk1", "light plant", { unit: "each" }),
        lot("ammo_ball_762", "7.62 ball", { unit: "box" }),
        lot("ammo_he_105", "105 mm HE, fused", { unit: "round" }),
        lot("a_kit", "field kit", { unit: "each", category: "kit" }),
        lot("propellant", "reaction mass", { isSupply: true }),
        lot("volatiles", "water ice", { qty: 0 }),
      ],
      cargoOfTheQuests(quests({ objective: HAUL }), "ceres"),
    );
    expect(staysWords(stays)).toBe(
      "metal concentrate: for the quest; light plant: sold one at a time; 7.62 ball, 105 mm HE: munitions are sold by themselves; field kit: a kit is sold by itself",
    );
  });

  it("is not what the quest sells here, unless only a person buys it, for that counts for no quest", () => {
    const wants = cargoOfTheQuests(quests({ objective: SALE }), "ceres");
    const why = (party?: "house" | "person") => holdStays([lot("metals", "metal concentrate", { bidHere: bidOf(party) })], wants).map((one) => one.why);
    expect(why("house")).toEqual([]);
    expect(why()).toEqual([]);
    expect(why("person")).toEqual(["for the quest, but the buyer here is a person, and that does not count"]);
  });

  it("says of a sale to a person that it does not count, for goods that a quest sells and for no others", () => {
    const wants = cargoOfTheQuests(quests({ objective: SALE }), "ceres");
    const note = "the buyer here is a person, and that does not count";
    expect([notCounted("metals", bidOf("person"), wants), notCounted("metals", bidOf("house"), wants), notCounted("metals", null, wants)]).toEqual([note, null, null]);
    expect(notCounted("carbon_ore", bidOf("person"), wants)).toBeNull();
    expect(notCounted("metals", bidOf("person"), cargoOfTheQuests(quests({ objective: HAUL }), "ceres"))).toBe(note);
  });
});
