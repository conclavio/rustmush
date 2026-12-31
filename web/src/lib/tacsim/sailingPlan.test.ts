// The filed sailing plan (doc 53 unit CL.33). The same file of cases and words is read by
// `TacSimSailingPlanTests.cs` and by the terminal's `sailing_plan/tests.rs`.
import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { afterEach, describe, expect, it, vi } from "vitest";

import { buy, depart, filedPlan, sampledHulls, sell, step } from "../fixtures/hulls";
import { planProfit } from "./planProfit";
import { departPorts, sailingPlan, type SailingPlan, whyNotFiled } from "./sailingPlan";
import { type Act, whyOff } from "./squadFeeds";

type Row = Record<string, unknown>;
interface Case {
  name: string;
  sample: string;
  set?: Row;
  drop?: string[];
  says: unknown;
}
const { cases } = JSON.parse(readFileSync(resolve(process.cwd(), "src/lib/fixtures/sailing_plan.json"), "utf8")) as { cases: Case[] };

const on = (acts: readonly Act[]): string[] => acts.filter((it) => it.command !== null).map((it) => `${it.label}: ${it.command}`);

function said(plan: SailingPlan): unknown {
  return {
    title: plan.title,
    next_due: plan.nextDue,
    steps: plan.steps.map((step) => [step.head, step.state, step.where, step.why, step.forecast, ...on(step.acts)]),
    acts: on(plan.acts),
    off: whyOff([...plan.acts, ...plan.steps.flatMap((step) => step.acts)]),
    not_filed: [whyNotFiled(plan, 1), whyNotFiled(plan, 14)],
  };
}

describe("the words of the plan", () => {
  it.each(cases)("$name", ({ sample: file, set, drop, says }) => {
    expect(said(sailingPlan(sampledHulls(file, set, drop)))).toEqual(says);
  });
});

describe("the hours of a filed order", () => {
  afterEach(() => void vi.restoreAllMocks());

  it("are the player's own, with UTC in brackets", () => {
    vi.spyOn(Date.prototype, "getTimezoneOffset").mockReturnValue(420);
    const set = {
      "/now_utc": 1_798_280_940,
      "/hulls/rows/0/orders_plan/steps/rows/2/summary": "depart for Ceres Freeport at 11:18 UTC today, to be there by 05:10 UTC tomorrow",
      "/hulls/rows/0/orders_plan/next_due/text": "order 3, departure for Ceres Freeport, 11:18 UTC today.",
    };
    const plan = sailingPlan(sampledHulls("port_fleet_plan", set));
    const summary = "depart for Ceres Freeport at 04:18 (11:18 UTC) today, to be there by 22:10 (05:10 UTC) today";
    expect(plan.steps[2]).toMatchObject({ head: `3. ${summary}`, strikeNames: `strikes "${summary}"` });
    expect(plan.nextDue).toBe("Next due: order 3, departure for Ceres Freeport, 04:18 (11:18 UTC) today.");
  });
});

it("offers every port for a departure only once she leaves from another one first", () => {
  const clears = [{ venue: "ceres", name: "Ceres Freeport", isSite: false, via: [], about: null }];
  const [stays, leaves] = [filedPlan([step(1, "", buy("metals", 1), "stickney")]), filedPlan([step(1, "", depart("ceres"), "stickney")])];
  const venues = (plan: SailingPlan, underWay: boolean): string[] => departPorts(plan, underWay, clears).map((port) => port.venue);
  expect(venues(stays, false)).toEqual(["ceres"]);
  for (const all of [venues(stays, true), venues(leaves, false)]) {
    expect(all[0]).toBe("ceres");
    expect(all).toContain("stickney");
    expect(new Set(all).size).toBe(all.length);
  }
});

describe("the profit of the plan", () => {
  const quote = (venue: string, ask: number | null, bid: number | null) => ({
    venue, portId: venue, portName: venue, bestAskMinor: ask, askQty: ask ? 50 : 0, bestBidMinor: bid, bidQty: bid ? 50 : 0, isCurrentPort: false,
  });
  const trade = {
    venueId: "ceres", hullPort: null, asks: [], bids: [],
    marketBulletins: { byGood: { metals: [quote("ceres", 20_000, null), quote("stickney", null, 30_000)] } },
  } as unknown as Parameters<typeof planProfit>[1];
  const run = (limit: number | null, bought: Row = {}, sold: number | null = null, words = "") =>
    planProfit(
      filedPlan([
        step(1, words, buy("metals", 20, limit), "ceres", bought),
        step(2, words, depart("stickney"), "ceres"),
        step(3, words, sell("metals", "all", sold), "stickney"),
      ]).steps,
      trade,
      null,
    );

  it("is of what each step is, whatever its words are", () => {
    const text = "The plan buys for about 4000cr and sells for about 6000cr, +2000cr before fuel, stores and duty.";
    expect(run(21_000)).toEqual({ spentMinor: 400_000, earnedMinor: 600_000, netMinor: 200_000, text });
    expect(run(21_000, {}, null, "sell volatiles, 900 t")).toEqual(run(21_000));
  });

  it("takes the server's forecast where there is one, and keeps to the limits of a step", () => {
    const forecast = { units: 5, unit_price_minor: 19_000, unit_price_text: "190.00cr", vendor_name: "Kasei Metals", cut_by_text: "funds" };
    expect(run(21_000, { forecast })).toMatchObject({ spentMinor: 95_000, earnedMinor: 150_000 });
    const passed = { units: 0, unit_price_minor: null, unit_price_text: null, vendor_name: null, cut_by_text: "it would be passed over." };
    // Nothing is bought, so there is nothing to sell.
    expect(run(21_000, { forecast: passed })).toBeNull();
    expect(run(19_000)).toBeNull();
    expect(run(21_000, {}, 31_000)).toMatchObject({ earnedMinor: 0, text: "The plan buys for about 4000cr." });
  });

  it("says nothing of a plan without trades", () => {
    expect(planProfit(filedPlan([step(1, "", depart("stickney"), "ceres")]).steps, trade, null)).toBeNull();
  });
});
