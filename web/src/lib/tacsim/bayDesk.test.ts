// The words of the bay desk (doc 53 unit CL.35). `bay_desk_words.json` is read by the tests of all three
// clients: the same row makes the same lines, the same acts and the same reasons in each.

import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { describe, expect, it } from "vitest";

import { bayJob, bayOf, bayRow } from "../fixtures/heldFeeds";
import { sample } from "../fixtures/recordedServer";
import { type BayLine, bayDesk, bayFacts, bayTitle, orderPicked, repairBudget } from "./bayDesk";
import { listOf, type Row } from "./worldFeeds";

interface Case {
  name: string;
  /** Null for the row of the server's own sample file. */
  row: Row | null;
  picked: string[];
  words: string[];
  together: string | null;
}

const { cases } = JSON.parse(readFileSync(resolve(process.cwd(), "src/lib/fixtures/bay_desk_words.json"), "utf8")) as { cases: Case[] };
const ofSample = (): Row => listOf(sample("port_industry_bay.json")["bay"])![0]!;

/** A line and its act as the file has them. */
function words({ text, act }: Pick<BayLine, "text" | "act">): string[] {
  if (!act) return [text];
  const does = `${act.names} -> ${act.command}${act.twice ? "" : " (one press)"}`;
  return [text, act.gate.disabled ? `  off: ${does}: ${act.gate.reason}` : `  ${does}`];
}

describe("the bay desk", () => {
  it.each(cases)("says the same as the other clients: $name", ({ row, picked, words: expected, together }) => {
    const hull = row ?? ofSample();
    const said = bayDesk(hull).flatMap((group) => [`== ${group.title}`, ...group.lines.flatMap(words)]);
    expect([bayTitle(hull), ...said]).toEqual(expected);
    const { act } = orderPicked(hull, picked);
    expect(act ? words({ text: "", act })[1]!.trim() : null).toEqual(together);
  });

  // A client that adds two jobs up can name less than the order costs.
  it("adds up the picked jobs only where their sum is the price", () => {
    const tube = (n: number) => bayJob(`magazine:tube.${n}`, 1, { job: { kind: "magazine", good: "torpedo_lr" } });
    const row = bayRow({}, bayJob("unjam:cannon", 15), bayJob("armor:hull", 120), tube(1), tube(2), bayJob("replace:radar", 400), bayJob("replace:sight", 400));
    const order = (...picked: string[]) => orderPicked(row, picked).act;
    expect(order("unjam:cannon", "armor:hull")).toMatchObject({ names: "Order unjam cannon, armor hull for 135cr, in 1h00 IC time", gate: { disabled: false } });
    expect(order("unjam:cannon", "magazine:tube.1")).toMatchObject({ names: "Order unjam cannon, magazine tube.1 for 16cr, in 1h00 IC time" });
    expect(order("magazine:tube.1", "magazine:tube.2")?.gate).toMatchObject({ disabled: true, reason: expect.stringContaining("two of them load the same rounds") });
    expect(order("replace:radar", "replace:sight")?.gate).toMatchObject({ disabled: true, reason: expect.stringContaining("one part from its stores an order") });
    // A job that has left the quote, or that the bay no longer takes, leaves the order too.
    expect(order("mend:drive")).toBeNull();
    expect(orderPicked(row, ["mend:drive", "armor:hull"]).picks).toEqual(["armor:hull"]);
  });

  it("puts into one order what the balance pays for, the cheapest first", () => {
    const refused = { can_order: false, order_blocked_text: "The workshop has no radar, mark 1 in its stores." };
    const bay = bayOf({}, bayJob("rebuild:hull", 400), bayJob("mend:drive", 300), bayJob("rearm:cannon", 250), bayJob("replace:radar", 500, refused), bayJob("mend:paint", 150));
    const plan = repairBudget(bay, 80_000);
    expect(plan).toMatchObject({ tone: "warn", label: "Fund 3/5 Now", note: "3 of the 5 jobs of Phoenix (#77) go into one order for 700cr, the cheapest first." });
    expect(plan.order?.command).toBe("+bay/order #77=mend:drive,rearm:cannon,mend:paint");
    expect(repairBudget(bay, 10_000)).toMatchObject({ label: "Short of Cash", note: "Your balance does not pay for the cheapest job, 150cr.", order: null });
    expect(repairBudget(bay, null)).toMatchObject({ label: "Balance Unknown", order: null });
    expect(repairBudget(bayOf({}, bayJob("replace:radar", 500, refused)), 80_000)).toMatchObject({ label: "Nothing To Order", order: null });
    expect(repairBudget(bayOf(), 80_000).label).toBe("No Quoted Repairs");
    expect(repairBudget(bayOf({ quote: null }), 80_000).label).toBe("No Quoted Repairs");
    expect(repairBudget(null, 80_000)).toMatchObject({ label: "Work Unknown", order: null });
    expect(repairBudget(bayFacts({}), 80_000).label).toBe("Work Unknown");
    // Two parts from the stores are never one order.
    const parts = repairBudget(bayOf({}, bayJob("replace:radar", 400), bayJob("replace:sight", 500)), 1_000_000);
    expect(parts.order?.command).toBe("+bay/order #77=replace:radar");
  });

  it("tells the cards what is not known", () => {
    expect(bayFacts(null)).toBeNull();
    expect(bayFacts({})).toMatchObject({ needsRepair: null, shortOfRounds: null, hasOpenOrder: null, laborMinor: null });
    expect(bayOf()).toMatchObject({ needsRepair: false, shortOfRounds: false, hasOpenOrder: false, laborMinor: 0 });
    expect(bayOf({ magazines: [{ rounds: 2, rounds_max: 4 }] }).shortOfRounds).toBe(true);
    expect(bayOf({ magazines: null }).shortOfRounds).toBeNull();
  });
});
