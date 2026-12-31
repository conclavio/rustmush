import { readFileSync } from "node:fs";

import { describe, expect, it } from "vitest";

import { spaceOrderGate } from "./spaceOrders";

interface OrderCase {
  frame: string;
  line: string;
  state: "on" | "off" | "none";
  reason?: string;
}

const read = (name: string): unknown =>
  JSON.parse(readFileSync(new URL(`../fixtures/space/${name}`, import.meta.url), "utf8"));

describe("the orders of the bridge (CL.8e, Q-53-1)", () => {
  const table = read("bridge_orders.json") as { frames: Record<string, unknown>; cases: OrderCase[] };

  it.each(table.cases)("$frame: `$line` is $state", ({ frame, line, state, reason }) => {
    const gate = spaceOrderGate(frame.endsWith(".json") ? read(frame) : table.frames[frame], line);
    const found = !gate.offered ? "none" : gate.disabled ? "off" : "on";
    expect(found).toBe(state);
    if (reason !== undefined) expect(gate.reason).toBe(reason);
    if (state !== "on") expect(gate.reason, "a key says why").toBeTruthy();
  });
});
