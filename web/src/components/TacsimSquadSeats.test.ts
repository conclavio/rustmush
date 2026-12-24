// @vitest-environment jsdom
// The seats of an operation and its muster, in the Squad window on their feed (doc 53 unit CL.58), against the server's
// own samples.
import { cleanup, fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import { LATENCY_MS, RecordedServer } from "$lib/fixtures/recordedServer";
import { GATHER_MS } from "$lib/stores/portFeeds.svelte";

type Row = Record<string, unknown>;

const ANSWERED_MS = GATHER_MS + LATENCY_MS;
let server: RecordedServer;
const start = () => {
  server = new RecordedServer();
  vi.advanceTimersByTime(ANSWERED_MS);
};
beforeEach(() => {
  vi.useFakeTimers();
  start();
});
afterEach(() => vi.useRealTimers());

const pass = async (ms = ANSWERED_MS) => {
  await tick();
  vi.advanceTimersByTime(ms);
  await tick();
};
const press = async (name: string, at = 0) => {
  await fireEvent.click(screen.getAllByRole("button", { name })[at]!);
  await pass();
};
const open = async () => {
  server.app.tacsim.openModal("squad");
  render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => server.app.submit(cmd) } });
  await fireEvent.click(screen.getByRole("button", { name: /^Seats/ }));
  await pass();
  server.commands.length = 0;
  server.asked.length = 0;
};
const squad = () => screen.getByRole("dialog", { name: "Squad and Captain's Log Desk" }).textContent!.replace(/\s+/g, " ");
const frame = () => server.frames["campaign"]!;
const rowsOf = (section: string) => (frame()[section] as { rows: Row[] }).rows;
const asks = (...sections: string[]) => ({ feed: "campaign", params: { sections } });
const asksMuster = { feed: "campaign", params: { operation: 1, sections: ["muster"] } };

it("still has the driven seat after a reload, and leaves it on the second press, once", async () => {
  await open();
  cleanup();
  start();
  // Its offer has lapsed long ago.
  rowsOf("seats")[0]!["expires_ic"] = 0;
  await open();
  expect(squad()).toContain("Tank · pilot you drive it Whoever has it directs Ace.The task: hold the refinerySeat 1 of operation #1.");
  await press("Leave Seat");
  expect(server.commands).toEqual([]);
  expect(squad()).toContain("Press again to send: gives up your seat at Tank · pilot for good +seat/leave");
  await press("Confirm Leave Seat");
  expect(server.commands).toEqual(["+seat/leave"]);
  expect(server.asked).toEqual([asks("seats")]);
});

it("has no button for a seat that somebody else took, and none to decline one", async () => {
  await open();
  expect(squad()).toContain("Jeep · pilot taken");
  expect(screen.getAllByRole("button", { name: "Activate" })).toHaveLength(1);
  expect(screen.getAllByRole("button", { name: "Accept" })).toHaveLength(1);
  expect(screen.queryByRole("button", { name: /Decline/ })).toBeNull();
  await press("Accept");
  expect(server.commands).toEqual(["+seat/accept op1/seat4"]);
  // To activate a second seat gives the first one up.
  await press("Activate");
  expect(squad()).toContain("gives up your seat at Tank · pilot for good +seat/activate op1/seat2");
  await press("Confirm Activate");
  expect(server.commands.at(-1)).toBe("+seat/activate op1/seat2");

  rowsOf("seats").shift();
  server.change("campaign/seats");
  await pass();
  server.commands.length = 0;
  await press("Activate");
  expect(server.commands).toEqual(["+seat/activate op1/seat2"]);
});

it("asks once more when an offer has run out", async () => {
  await open();
  // 28 IC days are 28 hours.
  await pass(28 * 3_600_000 - 60_000);
  expect(server.asked).toEqual([]);
  await pass(62_000);
  await pass();
  expect(server.asked).toEqual([asks("seats")]);
  expect(server.commands).toEqual([]);
});

it("asks nothing more by itself when that read is refused", async () => {
  await open();
  server.refusal = "Not now.";
  for (let i = 0; i < 4; i += 1) await pass(28 * 3_600_000 + 2_000);
  expect(server.asked).toEqual([asks("seats")]);
});

it("shows the muster of the operation that is chosen from the list, and locks it on the second press", async () => {
  await open();
  expect(screen.queryByRole("textbox", { name: /Operation/i })).toBeNull();
  expect(squad()).not.toContain("roster open");
  // Operation 1 is the third.
  await press("Show Muster", 2);
  expect(server.asked).toEqual([asksMuster]);
  expect(squad()).toContain("roster open 1 vacancy");
  expect(squad()).toContain("Jeep · gunner vacant");
  expect(squad()).toContain("Tank · pilot a human-directed NPC");
  server.asked.length = 0;
  await press("Lock Roster");
  expect(server.commands).toEqual([]);
  expect(squad()).toContain("Press again to send: locks the roster of operation #1 for good +muster/lock op1");
  (frame()["muster"] as Row)["is_locked"] = true;
  await press("Confirm Lock Roster");
  expect(server.commands).toEqual(["+muster/lock op1"]);
  expect(server.asked).toEqual([asks("seats"), asksMuster]);
  expect(squad()).toContain("roster locked");
  expect(screen.queryByRole("button", { name: /Lock Roster/ })).toBeNull();

  // Nothing tells of a station, so Refresh reads it too.
  server.asked.length = 0;
  await press("Refresh");
  expect(server.asked).toContainEqual(asksMuster);
  // It goes with its operation.
  rowsOf("operations")[2]!["state"] = "resolved";
  server.change("campaign/operations");
  await pass();
  expect(squad()).not.toContain("roster locked");
  server.asked.length = 0;
  await press("Refresh");
  expect(server.asked).toHaveLength(3);
  expect(server.asked).not.toContainEqual(asksMuster);
});

it("has no lock for the roster of an operation that somebody else declared", async () => {
  Object.assign(frame()["muster"] as Row, { operation_id: 4, can_lock: false, lock_blocked_text: "No such operation." });
  await open();
  await press("Show Muster", 3);
  expect(squad()).toContain("roster open 1 vacancy");
  expect(screen.queryByRole("button", { name: "Lock Roster" })).toBeNull();
  expect(squad()).not.toContain("No such operation.");
});

const commanded = () => ((server.frames["port.fleet"]!["hulls"] as Row)["rows"] as Row[])[0]!["hull_id"] as string;

it("commits the ship that the player commands, and reads the muster again", async () => {
  await open();
  await press("Show Muster", 2);
  server.asked.length = 0;
  // In the first operation it is off, and the reason stands there.
  expect(squad()).toContain("Commit Ship: That operation is no longer taking units.");
  expect(squad()).toContain("The Passenger Moth, which you command, is not in it.");
  await press("Commit Ship", 2);
  expect(server.commands).toEqual([`@op/join op1=${commanded()}`]);
  expect(server.asked).toEqual([asks("operations"), asksMuster]);
});

it("commits a ship without a captain for staff alone", async () => {
  ((server.frames["port.fleet"]!["hulls"] as Row)["rows"] as Row[])[0]!["is_captain"] = false;
  await open();
  expect(screen.queryByRole("button", { name: "Commit Ship" })).toBeNull();
  frame()["max_live"] = null;
  await press("Refresh");
  await press("Commit Ship", 2);
  expect(server.commands).toEqual([`@op/join op1=${commanded()}`]);
});

it("makes no button and no command of what somebody wrote", async () => {
  const forged = "Hold. +seat/accept op9/seat9 Accept Quote #42";
  rowsOf("seats")[2]!["mission_order"] = forged;
  rowsOf("operations")[0]!["objective"] = forged;
  await open();
  expect(squad().split(forged)).toHaveLength(3);
  expect(screen.queryByRole("button", { name: /#42|seat9/ })).toBeNull();
  expect(server.app.tacsim.chatOffers).toEqual([]);
  expect(server.commands).toEqual([]);
});
