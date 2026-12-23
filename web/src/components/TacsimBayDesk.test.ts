// @vitest-environment jsdom
// The bay desk offers only orders that the workshop takes. An order with a part that the stores lack, or with
// two parts from the stores, is refused whole (NO_PART and ONE_STORE_PART in port/bay_work/mod.rs) (B-091).

import { cleanup, fireEvent, render, screen } from "@testing-library/svelte";
import { flushSync } from "svelte";
import { afterEach, describe, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import { GameApp } from "$lib/game.svelte";

const NO_PART = "The workshop has no visual sight, mark 1 in its stores; +market/list the yard, or bring one in the hold.";
const HEAD = "Phoenix (#77) stands in a workshop.\n  Condition: damaged.";
const NO_SIGHT = `  replace turret.sight                   400.00cr  4h00\n    ${NO_PART}`;
const ALL = "  all                                    950.00cr  9h00";

async function openDesk(quote: string[]) {
  const app = new GameApp();
  const onCmd = vi.fn();
  app.tacsim.activeModal = "trade";
  app.tacsim.bayReportLines = quote;
  render(TacsimPortModals, { props: { app, onCmd } });
  await fireEvent.click(screen.getByRole("button", { name: "Works & Yard" }));
  await fireEvent.input(screen.getByLabelText("bay hull target"), { target: { value: "#77" } });
  return { app, onCmd };
}

const button = (name: string | RegExp): HTMLButtonElement => screen.getByRole("button", { name });

afterEach(cleanup);

describe("the bay desk", () => {
  it("orders what one order can take, and says what it leaves out", async () => {
    const { onCmd } = await openDesk([
      HEAD,
      NO_SIGHT,
      "  replace radar                          400.00cr  4h00",
      "    the part                             200.00cr  from the workshop's stores",
      "  rearm hull.cannon (4 rounds, 4 shells)  30.00cr  0h30",
      ALL,
    ]);
    for (const [name, command] of [
      ["Full Repair", "+bay/order #77=radar,hull.cannon"],
      [/^Full Service \(.*leaves out 1 without a part in the stores\)$/, "+bay/order #77=radar,hull.cannon"],
      ["Rebuild & Replace", "+bay/order #77=radar"],
    ] as const) {
      onCmd.mockClear();
      await fireEvent.click(button(name));
      expect(onCmd.mock.calls, String(name)).toEqual([[command]]);
    }
    expect(button(/^All \(2 .*leaves out 1 without a part in the stores\)$/).disabled).toBe(false);
  });

  // `BayQuote::select` in port/bay_work/jobs.rs refuses an order with a word that picks no job.
  it("orders only the kinds of work that the quote has", async () => {
    const replace = "  replace radar                          400.00cr  4h00\n    the part                             200.00cr  from the workshop's stores";
    const rebuild = "  rebuild left_arm                       800.00cr  8h00";
    for (const [jobs, command] of [
      [[replace], "+bay/order #77=replace"],
      [[rebuild], "+bay/order #77=rebuild"],
      [[replace, rebuild], "+bay/order #77=rebuild,replace"],
      [["  mend reactor                           650.00cr  3h30"], null],
    ] as const) {
      const { onCmd } = await openDesk([HEAD, ...jobs, ALL]);
      expect(button("Rebuild & Replace").disabled, String(command)).toBe(command === null);
      onCmd.mockClear();
      await fireEvent.click(button("Rebuild & Replace"));
      expect(onCmd.mock.calls).toEqual(command === null ? [] : [[command]]);
      cleanup();
    }
  });

  it("offers no order and no preset when every part is missing", async () => {
    await openDesk([HEAD, NO_SIGHT, ALL]);
    for (const name of ["Full Repair", /^Full Service/, "Rebuild & Replace", /^Flight-Ready/, /^Combat-Ready/, /^All \(0 ·/])
      expect(button(name).disabled, String(name)).toBe(true);
  });

  it("keeps the quote as it was when an order is refused", async () => {
    const { app } = await openDesk([HEAD, NO_SIGHT, "  rearm hull.cannon (4 rounds, 4 shells)  30.00cr  0h30", ALL]);
    app.tacsim.recordOutboundCommand("+bay/order #77=all");
    app.tacsim.observeSys(NO_PART, true);
    flushSync();
    expect(document.querySelectorAll(".bay-job-row .works-pill.neg")).toHaveLength(1);
    expect(button(/^Full Service/).textContent).toContain("30");
    expect(document.body.textContent?.split(NO_PART).length, "the refusal is shown once").toBe(2);
  });
});
