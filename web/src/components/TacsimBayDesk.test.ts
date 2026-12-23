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

  it("offers a kind of work only when the quote has it, and orders those kinds alone (B-071)", async () => {
    const { onCmd } = await openDesk([HEAD, "  unjam machine_gun                       15.00cr  0h30", ALL]);
    onCmd.mockClear();
    for (const name of ["Repair Armor", /^Rearm \(/]) expect(screen.queryByRole("button", { name }), String(name)).toBeNull();
    expect(button("Rearm Magazines").disabled).toBe(true);
    await fireEvent.click(button("Mend & Unjam"));
    expect(onCmd.mock.calls).toEqual([["+bay/order #77=unjam"]]);
  });

  it("says nothing of what the player can pay before a balance is read (B-271)", async () => {
    const { app } = await openDesk([HEAD, "  unjam machine_gun                       15.00cr  0h30", ALL]);
    await fireEvent.click(button(/^All \(1 /));
    const summary = screen.getByLabelText("selected repair budget summary");
    expect(app.tacsim.trade.hasCreditBalance).toBe(false);
    expect(summary.textContent).toContain("1 job(s)");
    expect(summary.textContent).not.toMatch(/Short|Fits credits/);
    expect(summary.classList.contains("warn")).toBe(false);
    app.tacsim.trade = { ...app.tacsim.trade, creditsMinor: 1_000, hasCreditBalance: true };
    flushSync();
    expect(summary.textContent).toContain("Short 5cr");
  });

  it("offers no kind of work from a reply that has no quote (B-071)", async () => {
    for (const reply of ["Phoenix is towed out of her carrier's bay and berthed in the workshop.", "Order 5 taken in the workshop: armor hull. 120.00cr is held until the work is done, in 4h00 IC time."]) {
      await openDesk([reply]);
      expect(screen.getByLabelText("ship bay and ordnance status")).toBeTruthy();
      // No button in the card acts on the default hull in its place.
      for (const name of ["Repair Armor", /^Rearm \(/, "Mend & Unjam", "Cancel Bay Order", "Stow to Carrier"])
        expect(screen.queryByRole("button", { name }), `${reply}: ${name}`).toBeNull();
      expect(button("Full Service").disabled, reply).toBe(true);
      expect(button("Full Service").title).toContain("names no hull");
      expect(document.querySelector(".bay-panel h3")?.textContent, reply).not.toContain("#77");
      // No quote is read yet, so the server decides.
      expect(button("Rearm Magazines").disabled).toBe(false);
      cleanup();
    }
  });

  it("says that a dead order button on the top row comes from the last report, and how to read a new one (B-071)", async () => {
    const quote = "  Condition: operational.\n  rearm cannon (10 rounds, 10 ammo_he_105)   30.00cr  0h30\n  all                                    30.00cr  0h30";
    const { app } = await openDesk(["Phoenix (#77) stands in a workshop.\n  Condition: operational.\n  Nothing needs doing."]);
    for (const name of ["Rearm Magazines", "Full Repair"]) {
      expect(button(name).disabled, name).toBe(true);
      expect(button(name).title, name).toContain("in the last bay report. Read Bay & Magazines again.");
    }
    app.tacsim.bayReportLines = [`Phoenix (#77) stands in a workshop.\n${quote}`];
    flushSync();
    for (const name of ["Rearm Magazines", "Full Repair"]) {
      expect(button(name).disabled, name).toBe(false);
      expect(button(name).title, name).not.toContain("last bay report");
    }
  });

  it("shows the hull that was asked for, and a workshop's buttons only in a workshop (B-058, B-059)", async () => {
    const doll = "  Condition: operational.\n    hull                         intact       100/100\n      cannon                     intact\n  Your right: title (everything).";
    const { app } = await openDesk([`Phoenix (#77) stands in a workshop.\n${doll}`]);
    expect(button("Scrap Hull").disabled).toBe(false);
    for (const head of [
      "Salt Moth (#99): That hull is in no bay and no workshop.",
      "Salt Moth (#99) stands in a carrier bay (at 2x the workshop's time).",
      "Salt Moth (#99) stands in a carrier bay away from port (at 2x the workshop's time, from her hold; no fee).",
    ]) {
      app.tacsim.recordOutboundCommand("+bay #99");
      app.tacsim.observeSys(`${head}\n${doll}`, false);
      flushSync();
      const panel = screen.getByLabelText("ship bay and ordnance status");
      expect(panel.querySelector("h3")?.textContent, head).toContain("Salt Moth (#99)");
      expect(panel.textContent, head).not.toContain("#77");
      for (const name of [/Strip/, "Return Bale", "Scrap Hull"])
        expect(screen.queryByRole("button", { name }), `${head}: ${name}`).toBeNull();
    }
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
