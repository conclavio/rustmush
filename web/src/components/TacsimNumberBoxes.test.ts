// @vitest-environment jsdom
// A number box stores a number, and null when it is empty. Code that takes its draft for text throws,
// and the page stops there (B-003).

import { cleanup, fireEvent, screen } from "@testing-library/svelte";
import { flushSync } from "svelte";
import { afterEach, describe, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import { render } from "$lib/fixtures/passages";
import { heldFeeds } from "$lib/fixtures/heldFeeds";
import { shipWith } from "$lib/fixtures/hulls";
import { GameApp } from "$lib/game.svelte";

function open(modal: "sailing" | "trade", onCmd = vi.fn()): void {
  const app = new GameApp();
  app.tacsim.selectedDestination = "stickney";
  app.tacsim.activeModal = modal;
  // No step can be filed before the sailing plan was read.
  Object.assign(app, { portFeeds: heldFeeds({ "port.fleet/hulls": shipWith() }) });
  render(TacsimPortModals, { props: { app, onCmd } });
}

async function type(box: HTMLElement, value: string): Promise<void> {
  await fireEvent.input(box, { target: { value } });
  flushSync();
}

async function press(label: string): Promise<void> {
  const button = [...document.querySelectorAll<HTMLButtonElement>("button")].find((b) => b.textContent?.trim() === label);
  expect(button, label).toBeDefined();
  await fireEvent.click(button!);
  flushSync();
}

const legCheck = (): string => document.querySelector(".lps-text")?.textContent ?? "";

afterEach(cleanup);

describe("the number boxes of the trade windows", () => {
  it("takes a price limit on a buy leg and on a sell leg, and an empty box again (B-003)", async () => {
    const onCmd = vi.fn();
    open("sailing", onCmd);
    const limit = screen.getByLabelText("order leg price limit credits");
    await type(limit, "50");
    expect(legCheck()).toContain("Est 500.00 Cr");
    await press("Queue Leg");
    expect(onCmd).toHaveBeenCalledWith(expect.stringMatching(/^\+ship\/order buy metals 10 max=50\b/));
    await type(limit, "70");
    expect(legCheck()).toContain("Est 700.00 Cr");
    await type(limit, "");
    expect(legCheck()).not.toContain("700.00");

    await press("Sell");
    await type(limit, "60");
    await press("Queue Leg");
    expect(onCmd).toHaveBeenCalledWith(expect.stringMatching(/^\+ship\/order sell metals \S+ min=60\b/));
    await type(limit, "");
    expect(legCheck()).not.toBe("");
  });

  it("takes a number and an empty box on every tab", async () => {
    const boxes = new Set<string>();
    open("trade");
    for (const tab of ["Commodity Exchange", "24-Week History", "Jobs & Crew", "Works & Yard", "Sailing Plan & Route"]) {
      await press(tab);
      for (const box of document.querySelectorAll<HTMLInputElement>('input[type="number"]')) {
        boxes.add(box.getAttribute("aria-label") ?? box.placeholder);
        await type(box, "7");
        await type(box, "");
      }
    }
    expect(boxes.size, [...boxes].join(", ")).toBeGreaterThan(5);
  });
});
