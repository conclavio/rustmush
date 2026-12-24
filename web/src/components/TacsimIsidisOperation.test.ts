// @vitest-environment jsdom
// The Isidis operation in the World window (doc 53 unit CL.60), against the server's own sample.

import { fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import { LATENCY_MS, RecordedServer, sample } from "$lib/fixtures/recordedServer";
import { GATHER_MS } from "$lib/stores/portFeeds.svelte";

type Row = Record<string, unknown>;

const ANSWERED_MS = GATHER_MS + LATENCY_MS;
const ASKS = { feed: "port.network", params: { sections: ["isidis_operation"] } };
let server: RecordedServer;

beforeEach(() => {
  vi.useFakeTimers();
  server = new RecordedServer();
  vi.advanceTimersByTime(ANSWERED_MS);
  const held = sample("port_network_isidis.json");
  for (const key of ["isidis_operation", "now_ic", "now_utc"]) server.frames["port.network"]![key] = held[key];
});
afterEach(() => vi.useRealTimers());

const section = () => server.frames["port.network"]!["isidis_operation"] as Row;
const operation = () => section()["operation"] as Row;
const bidId = () => (section()["bid"] as Row)["listing_id"];
const jobs = () => (section()["work"] as { rows: Row[] }).rows;
const button = (name: string | RegExp) => screen.getByRole<HTMLButtonElement>("button", { name });
const body = () => screen.getByRole("dialog", { name: "World Affairs Desk" }).textContent!.replace(/\s+/g, " ");
const pass = async (ms = ANSWERED_MS) => {
  await tick();
  vi.advanceTimersByTime(ms);
  await tick();
};
const press = async (name: string | RegExp) => {
  await fireEvent.click(button(name));
  await tick();
};
const open = async () => {
  server.app.tacsim.openModal("world");
  render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => server.app.submit(cmd) } });
  await pass();
  await press(/^Territory/);
  await pass();
  server.commands.length = 0;
  server.asked.length = 0;
};

it("shows the operation, its work, the bid and the past ones", async () => {
  await open();
  for (const line of [
    "Operation #11 Notice",
    "The window opens in 27d (IC), about 27 real hours",
    "Occator Tank Farm (reaction mass) 2998 / 2905 t",
    "The Concession Review (the Republic) 6 / 6",
    "Haul #7 600.00cr",
    "Take it at Ceres Freeport. Accept: The goods wait at Ceres Freeport, and your hull is not docked there.",
    `The Republic's bid #${bidId()} 56.00cr a tonne`,
    "Isidis now: the Freeport administers the Concession",
    "Operation #7, declared 1d ago (IC): it ended with no change at Isidis.",
  ]) {
    expect(body()).toContain(line);
  }
  expect(button("Accept").disabled).toBe(true);
  expect(button(/^Territory/).textContent).toContain("Live");
  expect(server.commands).toEqual([]);
});

it("calls a decided operation decided, and offers no work for it", async () => {
  Object.assign(operation(), { phase: "decided", outcome: "freeport" });
  section()["bid"] = null;
  await open();
  expect(body()).toContain("Operation #11 Decided");
  expect(body()).toContain("Decided: the Freeport held the Concession.");
  expect(body()).not.toContain("Work for It");
  expect(button(/^Territory/).textContent).not.toContain("Live");
});

it("takes a job on the second press, names its figures on the first, and sends it once", async () => {
  await open();
  await press("Accept with Salt Moth");
  expect(server.commands).toEqual([]);
  expect(screen.getByText(/^Press again to send/).textContent).toContain(
    "takes escort #8 with Salt Moth for 400.00cr, with no bond, to be done within 28d (IC) of taking it",
  );
  await press("Confirm Accept with Salt Moth");
  expect(server.commands).toEqual(["+escort/accept 8 with=#411 go"]);
  const sent = button(/^Sent/);
  expect(sent.disabled).toBe(true);
  expect(button("Sell All").disabled).toBe(true);
  jobs().shift();
  await pass();
  expect(server.asked).toEqual([ASKS]);
  expect(body()).not.toContain("Escort #8");
  expect(button("Sell All").disabled).toBe(false);
});

it("asks anew when the terms on the screen have changed", async () => {
  await open();
  await press("Sell All");
  section()["bid"] = { ...(section()["bid"] as Row), unit_price_text: "41.00cr" };
  server.app.portFeeds.refresh("port.network", ["isidis_operation"]);
  await pass();
  await press("Sell All");
  expect(server.commands).toEqual([]);
  expect(screen.getByText(/^Press again to send/).textContent).toContain("200 t at most, for 41.00cr a tonne");
  await press("Confirm Sell All");
  expect(server.commands).toEqual([`+market/sell ${bidId()}=all`]);
});

it("asks once when the window has opened, and when the player comes to another place", async () => {
  operation()["opens_ic"] = (server.frames["port.network"]!["now_ic"] as number) + 240;
  await open();
  await pass(69_000);
  expect(server.asked).toEqual([]);
  server.frames["port.network"]!["now_ic"] = operation()["opens_ic"];
  operation()["phase"] = "open";
  await pass(2_000);
  await pass();
  expect(server.asked).toEqual([ASKS]);
  expect(body()).toContain("Operation #11 Open");
  await pass(120_000);
  expect(server.asked).toHaveLength(1);

  server.deliver("room", { id: "#9", name: "Pier", desc: [], contents: [], exits: [], zone: null, ambient: {} });
  await pass();
  expect(server.asked).toHaveLength(2);
});

it("asks nothing more by itself when the read at that time is refused", async () => {
  operation()["opens_ic"] = (server.frames["port.network"]!["now_ic"] as number) + 240;
  await open();
  server.refusal = "Not now.";
  for (let i = 0; i < 4; i += 1) await pass(80_000);
  expect(server.asked).toEqual([ASKS]);
});

// The pilot stays in the same room aboard. The number of the ship is not in the header of an answer of `port.network`.
it.each([true, false])("asks when the player's ship docks or leaves (header %s)", async (inHeader) => {
  server.numbersInHeader = inHeader;
  server.change("port.trade/ship");
  await open();
  expect(button("Accept").disabled).toBe(true);
  const haul = jobs()[1]!;
  Object.assign(haul, { can_take: true, take_blocked_text: null });
  server.change("port.trade/ship");
  await pass();
  expect(button("Accept").disabled).toBe(false);
  Object.assign(haul, { can_take: false });
  server.change("port.trade/ship");
  await pass();
  expect(button("Accept").disabled).toBe(true);
  expect(server.asked).toEqual([ASKS, ASKS]);
  server.change("port.finance/credit");
  await pass();
  expect(server.asked).toHaveLength(2);
  await press(/^Factions/);
  await pass();
  server.asked.length = 0;
  server.change("port.trade/ship");
  await pass();
  expect(server.asked).toEqual([]);
});

it("who types +operation reads the answer in the log", async () => {
  await open();
  server.app.submit("+operation");
  server.deliver("sys", [{ text: "The Isidis operation (operation 4): the Customs Office, for the Republic." }]);
  await tick();
  const log = server.app.scrollback.entries.flatMap((b) => b.lines.map((l) => l.map((s) => s.text).join("")));
  expect(log.join("\n")).toContain("The Isidis operation (operation 4)");
  expect(body()).not.toContain("operation 4");
});
