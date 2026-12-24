// The words of the works, the yard, the fitting shop and the register (doc 53 unit CL.36).
// `works_desk_words.json` is read by the tests of all three clients: the same answer makes the same lines, the
// same acts and the same reasons in each.

import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { describe, expect, it } from "vitest";

import { sample } from "../fixtures/recordedServer";
import { type BayGroup } from "./bayDesk";
import { coreDesk, registerDesk } from "./coreDesk";
import { asRow, type Row } from "./worldFeeds";
import { frontsDesk, orderFacts, ordersDesk, quoteDesk, quotedIn, quotedRow } from "./worksDesk";

interface Case {
  name: string;
  desk: "fronts" | "orders" | "quote" | "cores" | "register";
  /** One of the server's own sample files, or null for `frame`. */
  sample: string | null;
  frame: Row | null;
  /** Whom the player books an order for. */
  organization?: string;
  words: string[];
}

const { cases } = JSON.parse(readFileSync(resolve(process.cwd(), "src/lib/fixtures/works_desk_words.json"), "utf8")) as { cases: Case[] };

function groupsOf({ desk, sample: file, frame: made, organization }: Case): BayGroup[] {
  const frame = file ? sample(file) : made!;
  if (desk === "fronts") return [frontsDesk(frame["facilities"], frame)];
  if (desk === "orders") return ordersDesk(frame["orders"]);
  if (desk === "cores") return coreDesk(frame["core_shop"], frame["now_ic"]);
  if (desk === "register") return [registerDesk(frame["end_user"])];
  const { row, front } = quotedRow(frame["recipes"]);
  return [quoteDesk(row, front, asRow(frame["facilities"])[front], organization)];
}

/** The lines of a desk and their acts as the file has them. */
export function wordsOf(groups: BayGroup[]): string[] {
  return groups.flatMap(({ title, lines }) => [
    `== ${title}`,
    ...lines.flatMap(({ text, act }) => {
      if (!act) return [text];
      const does = `${act.names} -> ${act.command}${act.twice ? "" : " (one press)"}`;
      return [text, act.gate.disabled ? `  off: ${does}: ${act.gate.reason}` : `  ${does}`];
    }),
  ]);
}

describe("the works, the yard, the fitting shop and the register", () => {
  it.each(cases)("say the same as the other clients: $name", (of) => {
    expect(wordsOf(groupsOf(of))).toEqual(of.words);
  });

  it("cover every desk", () => {
    expect(new Set(cases.map(({ desk }) => desk)).size).toBe(5);
  });

  it("take the recipe of a card's own command, and of no other", () => {
    expect(quotedIn("+works/quote metals 5")).toEqual({ recipe: "metals", quantity: 5 });
    expect(quotedIn("+yard/quote dray")).toEqual({ recipe: "dray", quantity: 1 });
    expect(quotedIn("+works/order metals 5")).toBeNull();
  });

  it("tell the supply card what the open orders here lack, and nothing while they were not read", () => {
    expect(orderFacts(undefined)).toBeNull();
    expect(orderFacts(sample("port_industry.json")["orders"])).toEqual([
      { orderId: "170", recipe: "fittings", shortfalls: [{ goodSlug: "carbon_ore", requiredQty: 1 }] },
    ]);
  });
});
