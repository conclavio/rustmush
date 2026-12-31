// What a sailing plan earns, for the sailing desk. It needs the trade planner, which comes with the windows over the
// scene. `sailingPlan.ts` loads with the login page, since any button may ask before a departure.

import type { SailingStep } from "./sailingPlan";
import type { StowageSnapshot } from "./spatial";
import { canonicalCargoGoodSlug, type PortTradeSnapshot, resolveCanonicalVenuePortId } from "./trade";
import { resolveOrderPortAsk, resolveOrderPortBid } from "./tradePlans";
import { asRow, numberIn, said } from "./worldFeeds";

/**
 * What the buys and sales of the plan cost and bring, from what each step is and not from its words. The server's
 * forecast counts where there is one. Behind the next departure it is the daily bulletin.
 */
export function planProfit(
  steps: readonly SailingStep[],
  trade: Pick<PortTradeSnapshot, "asks" | "bids" | "marketBulletins" | "venueId" | "hullPort"> | null | undefined,
  stowage: StowageSnapshot | null | undefined,
): { spentMinor: number; earnedMinor: number; netMinor: number; text: string } | null {
  let port = resolveCanonicalVenuePortId(trade?.venueId || trade?.hullPort || "");
  // One hold through the whole plan: a buy adds to it and a sale takes from it (53a B-333).
  const aboard = new Map<string, number>();
  for (const line of stowage?.cargoLines ?? []) {
    if (!line || line.qty <= 0) continue;
    const good = canonicalCargoGoodSlug(line.good) || canonicalCargoGoodSlug(line.label);
    if (good) aboard.set(good, (aboard.get(good) ?? 0) + line.qty);
  }
  const spent = { count: 0, minor: 0 };
  const earned = { count: 0, minor: 0 };
  for (const { what, venue, trade: told } of steps) {
    if (venue) port = resolveCanonicalVenuePortId(venue);
    if (what["kind"] === "depart") port = resolveCanonicalVenuePortId(said(asRow(what["to"])["venue"]));
    const buys = what["kind"] === "buy";
    if (!buys && what["kind"] !== "sell") continue;
    const good = canonicalCargoGoodSlug(said(what["good"]));
    if (!good || good === "propellant" || good === "provisions") continue;
    const held = aboard.get(good) ?? 0;
    const wanted = numberIn(what["qty"]) ?? (what["qty"] === "all" ? held : 0);
    if (wanted <= 0) continue;
    const board = buys ? resolveOrderPortAsk(port, good, trade) : resolveOrderPortBid(port, good, trade, wanted);
    const limit = numberIn(what[buys ? "max_unit_price_minor" : "min_unit_price_minor"]);
    const refused = limit !== null && (buys ? board.unitMinor > limit : board.unitMinor < limit);
    const unitMinor = told ? told.unitMinor : refused ? 0 : board.unitMinor;
    if (unitMinor <= 0) continue;
    const units = told ? told.units : Math.min(wanted, board.qty, buys ? wanted : held);
    const side = buys ? spent : earned;
    side.count += 1;
    side.minor += unitMinor * units;
    aboard.set(good, buys ? held + units : Math.max(0, held - units));
  }
  if (spent.count + earned.count === 0) return null;
  const netMinor = earned.minor - spent.minor;
  const credits = (minor: number): string => `${Math.round(minor / 100)}cr`;
  const parts = [
    ...(spent.count > 0 ? [`buys for about ${credits(spent.minor)}`] : []),
    ...(earned.count > 0 ? [`sells for about ${credits(earned.minor)}`] : []),
  ];
  const net = parts.length === 2 ? `, ${netMinor < 0 ? "-" : "+"}${credits(Math.abs(netMinor))} before fuel, stores and duty` : "";
  return { spentMinor: spent.minor, earnedMinor: earned.minor, netMinor, text: `The plan ${parts.join(" and ")}${net}.` };
}
