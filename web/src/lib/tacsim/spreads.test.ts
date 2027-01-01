// The runs of the free bulletin. `fixtures/spreads.json` holds the web and Unity (`TacSimSpreadsTests.cs`) to the same sums.

import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";

import { buildFallbackGoodsTable, emptyStowageSnapshot } from "./trade";
import { type BulletinCommoditySpreadRow, computeBestRoundTripBulletinLoops, computeBulletinSpreadMatrix, type MarketBulletinSnapshot } from "./tradePlans";

type Quote = { ask?: [number, number]; bid?: [number, number] };
type Bulletin = Record<string, Record<string, Quote>>;
type Run = { good: string; from: string; to: string; load: number | null; lacks_minor: number; cost_minor: number | null; left_minor: number | null; hour_minor: number | null; refined_more_minor: number };
type Loop = { out: string; to: string; back: string; out_load: number; back_load: number; out_minor: number; back_minor: number; share_minor: number };
type Hold = { cargo_kg: number; cargo_limit_kg: number; cargo_l: number; cargo_limit_l: number; tank_kg: number; stores_days: number };
type Flights = Record<string, { total_s: number; burn_t: number; crew_days: number }>;
type Case = { name: string; credits_minor: number | null; hold: Hold | null; bulletin?: Bulletin; flights?: Flights; share_permille?: number; runs: Run[]; loops: Loop[] };
type Fixture = { here: string; maneuver_t: number; bulletin: Bulletin; flights: Flights; cases: Case[] };

const fixture = JSON.parse(readFileSync(resolve(process.cwd(), "src/lib/fixtures/spreads.json"), "utf8")) as Fixture;

function bulletinOf(change: Bulletin | undefined): MarketBulletinSnapshot {
  const byGood: MarketBulletinSnapshot["byGood"] = {};
  for (const [good, ports] of Object.entries(fixture.bulletin))
    byGood[good] = Object.entries({ ...ports, ...change?.[good] }).map(([port, quote]) => ({
      venue: port, portId: port, portName: port, isCurrentPort: port === fixture.here,
      bestAskMinor: quote.ask?.[0] ?? null, bestAskText: null, askQty: quote.ask?.[1] ?? 0,
      bestBidMinor: quote.bid?.[0] ?? null, bestBidText: null, bidQty: quote.bid?.[1] ?? 0,
    }));
  return { publishedIcDay: 1, publishedIcSecs: 86_400, ageIcHours: 0, cadence: "daily", byGood };
}

const passagesOf = (it: Case) => ({
  port: fixture.here, maneuverT: fixture.maneuver_t,
  to: Object.fromEntries(Object.entries({ ...fixture.flights, ...it.flights }).map(([port, one]) => [port, { secs: one.total_s, burnT: one.burn_t, soloDays: one.crew_days }])),
});

function matrix(it: Case, loadNow: boolean, sortBy: "spread" | "net_per_hour" = "spread"): BulletinCommoditySpreadRow[] {
  const hold = it.hold;
  return computeBulletinSpreadMatrix({
    marketBulletins: bulletinOf(it.bulletin), goodsById: buildFallbackGoodsTable(), hasActiveHull: true, currentVenue: fixture.here, passages: passagesOf(it), sortBy,
    stowage: { ...emptyStowageSnapshot(), ...(hold && { cargoKg: hold.cargo_kg, cargoMaxKg: hold.cargo_limit_kg, cargoL: hold.cargo_l, cargoMaxL: hold.cargo_limit_l, propellantKg: hold.tank_kg, provisionsCrewDays: hold.stores_days }) },
    knowsSupplies: hold !== null,
    ...(loadNow && { loadNow: { cashMinor: it.credits_minor, knowsHold: hold !== null } }),
  });
}

describe("the runs of the bulletin", () => {
  it.each(fixture.cases)("$name", (it) => {
    const rows = matrix(it, true);
    const told = rows.map((row) => ({
      good: row.goodSlug, from: row.buyPortId, to: row.sellPortId, load: row.holdLoadQty, lacks_minor: row.suppliesShortMinor, cost_minor: row.estTripCostMinor, left_minor: row.estNetLoadProfitMinor,
      hour_minor: row.netProfitPerHourMinor, refined_more_minor: row.refinedExtraPerInputMinor,
    }));
    // This client has no word for a load that nobody knows, and shows the books in its place, as for a load of nothing.
    const wanted = it.runs.map((run) => ({
      good: run.good, from: run.from, to: run.to, load: run.load ?? 0, lacks_minor: run.lacks_minor, cost_minor: run.cost_minor, left_minor: run.left_minor, hour_minor: run.hour_minor, refined_more_minor: run.refined_more_minor,
    }));
    const key = (run: { good: string; from: string; to: string }): string => `${run.good} ${run.from} ${run.to}`;
    expect(told.sort((a, b) => key(a).localeCompare(key(b)))).toEqual(wanted.sort((a, b) => key(a).localeCompare(key(b))));
  });

  it.each(fixture.cases.filter((it) => it.hold !== null && it.credits_minor !== null))("home again: $name", (it) => {
    // This client offers for each way out the way home that gains the most.
    const loops = computeBestRoundTripBulletinLoops(matrix(it, false), true, it.credits_minor ?? 0, { coopSharePermille: it.share_permille }).map((loop) => ({
      out: loop.outGoodSlug, to: loop.portBId, back: loop.backGoodSlug, out_load: loop.outQty, back_load: loop.backQty, out_minor: loop.outProfitMinor, back_minor: loop.backProfitMinor, share_minor: loop.coopShareMinor,
    }));
    const best = new Map<string, Loop>();
    for (const loop of it.loops) if (loop.back_minor > (best.get(loop.out)?.back_minor ?? 0)) best.set(loop.out, loop);
    expect(new Set(loops)).toEqual(new Set(best.values()));
  });

  it("puts what is left an hour in order, and a run without a flight last", () => {
    const goods = [...new Set(matrix(fixture.cases[0]!, true, "net_per_hour").map((row) => row.goodSlug))];
    expect(goods.slice(0, 2)).toEqual(["volatiles", "metals"]);
  });

  it("without its own option takes what the hold and the books have room for, as the buyout and the sailing desk do", () => {
    const poor = matrix(fixture.cases.find((it) => it.credits_minor === 1_580_000)!, false).find((row) => row.goodSlug === "metals")!;
    expect([poor.holdLoadQty, poor.bookDepthQty]).toEqual([100, 800]);
  });
});
