// @vitest-environment jsdom
// The Co-op's yard on the Works & Yard tab against a recorded server (doc 53 unit CL.35b). What its lines say is in
// `refitDesk.test.ts`. This holds what it asks for and what a press does.

import { cleanup, fireEvent, render, screen, within } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import { LATENCY_MS, RecordedServer } from "$lib/fixtures/recordedServer";
import { GATHER_MS } from "$lib/stores/portFeeds.svelte";
import { WORKS_RECIPES } from "$lib/tacsim/economy";

type Frame = Record<string, unknown>;
const HULLS = { feed: "port.fleet", params: { sections: ["hulls"] } };

let server: RecordedServer;
const asked = () => server.asked.filter(({ feed }) => feed === HULLS.feed);
const ship = (): Frame => (server.frames["port.fleet"]!["hulls"] as { rows: Frame[] }).rows[0]!;
const choice = (to: string): Frame => (ship()["refit"] as Frame[]).find((row) => row["to"] === to)!;
const pass = async (): Promise<void> => {
  await tick();
  vi.advanceTimersByTime(GATHER_MS + LATENCY_MS);
  await tick();
};
const yard = (): HTMLElement => screen.getByLabelText("coop yard");
const refits = (): HTMLButtonElement[] => within(yard()).getAllByRole("button", { name: /^(Refit|Confirm|Sent)/ }) as HTMLButtonElement[];

async function open(): Promise<void> {
  server.app.tacsim.openModal("trade");
  render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => server.app.submit(cmd) } });
  await fireEvent.click(screen.getByRole("button", { name: "Works & Yard" }));
  await pass();
  await pass();
  server.asked.length = 0;
}

beforeEach(() => {
  vi.useFakeTimers();
  server = new RecordedServer();
});
afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

it("shows why the yard does not take her, sends no command, and shuts each button", async () => {
  await open();
  expect(server.commands).toEqual([]);
  expect(yard().textContent).toContain(String(choice("prospector")["refit_blocked_text"]));
  expect(refits().map((button) => button.disabled)).toEqual([true, true]);
});

it("refits on the second press, which says what it does, and goes out once", async () => {
  Object.assign(choice("prospector"), { can_refit: true, refit_blocked_text: null });
  await open();
  expect(refits().map((button) => button.disabled)).toEqual([false, true]);
  const refit = refits()[0]!;
  await fireEvent.click(refit);
  expect(server.commands).toEqual([]);
  expect(refit.textContent).toContain(`Confirm: Refit the ${String(ship()["hull_name"])} as a Dray-P. The yard takes no money and no time for it`);
  await fireEvent.click(refit);
  await fireEvent.click(refit);
  expect(server.commands).toEqual(["+coop/refit prospector"]);
  await pass();
  expect(asked()).toEqual([HULLS]);
});

it("is where a quick action of the Registry leads, and a plain opening still starts on the board", async () => {
  render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => server.app.submit(cmd) } });
  server.app.tacsim.executeUiOrMushAction("ui:open_yard");
  await pass();
  expect(yard()).toBeTruthy();
  server.app.tacsim.closeModal();
  await pass();
  server.app.tacsim.openModal("trade");
  await pass();
  expect(screen.queryByLabelText("coop yard")).toBeNull();
  expect(server.commands).toEqual([]);
});

it("asks for her again when her hold, the bay or her rigs have changed, for no hint of hers tells of those", async () => {
  await open();
  for (const section of ["port.trade/ship", "port.industry/bay", "port.operations/rigs"]) {
    server.asked.length = 0;
    server.change(section);
    await pass();
    await pass();
    expect(asked(), section).toEqual([HULLS]);
  }
  Object.assign(choice("standard"), { can_refit: true, refit_blocked_text: null });
  server.asked.length = 0;
  server.app.tacsim.requestPortTrade();
  await pass();
  await pass();
  expect(asked().length).toBeGreaterThan(0);
  expect(refits().map((button) => button.disabled)).toEqual([true, false]);
});

it("counts the works recipes of a kind, so a new one is in the number", async () => {
  await open();
  for (const [label, kind] of [["Refining", "refining"], ["Munitions", "munitions"], ["Parts", "parts"], ["Modules", "modules"]]) {
    const count = WORKS_RECIPES.filter(({ category }) => category === kind).length;
    expect(screen.getByRole("button", { name: `${label} (${count})` })).toBeTruthy();
  }
});
