// @vitest-environment jsdom
// The legs of a passage on the Sailing tab against a recorded server (doc 53 unit CL.53). What the lines say is in
// `voyageLegs.test.ts`. This holds that they show with no seat on the bridge and no command, count down, and are read again.

import { cleanup, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import { LATENCY_MS, RecordedServer, sample } from "$lib/fixtures/recordedServer";
import { GATHER_MS } from "$lib/stores/portFeeds.svelte";
import { icRate } from "$lib/tacsim/icRate.svelte";
import { formatVoyageRealCountdown } from "$lib/tacsim/trade";

type Frame = Record<string, unknown>;
interface Leg {
  to_name: string;
  due_ic: number;
}
interface Ship {
  hull_name: string;
  voyage: { legs: Leg[]; stopped_text: string | null };
}

let server: RecordedServer;
const shipOf = (frame: Frame): Ship => (frame["hulls"] as { rows: Ship[] }).rows[0]!;
const asks = (): number => server.asked.filter(({ feed }) => feed === "port.fleet").length;
const pass = async (ms = GATHER_MS + LATENCY_MS + 10): Promise<void> => {
  await tick();
  await vi.advanceTimersByTimeAsync(ms);
  await tick();
};
const passage = (): string => screen.queryByRole("group", { name: /^The passage of the / })?.textContent ?? "";

async function open(frame: Frame): Promise<void> {
  server.frames["port.fleet"] = { ...frame, params: { sections: ["hulls"] } };
  server.app.tacsim.openModal("sailing");
  render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => server.app.press(cmd) } });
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

it("shows every leg of her passage with the real time left, and sends no command", async () => {
  const frame = sample("port_fleet_under_way.json");
  const { hull_name: name, voyage } = shipOf(frame);
  await open(frame);
  expect(passage()).toContain(name);
  const [leg] = voyage.legs;
  const left = (leg!.due_ic - (frame["now_ic"] as number)) / icRate();
  // The answer is some milliseconds old, so a second of it can have gone.
  const either = [left, left - 1].map((secs) => `Leg 1 to ${leg!.to_name}: arrives in ${formatVoyageRealCountdown(secs)}`);
  expect(either.some((words) => passage().includes(words)), passage()).toBe(true);
  expect(server.commands).toEqual([]);
});

it("says why she stopped, and shows none for a ship at her berth", async () => {
  const frame = sample("port_fleet_stopped.json");
  await open(frame);
  expect(passage()).toContain(shipOf(frame).voyage.stopped_text);
  cleanup();
  await open(sample("port_fleet.json"));
  expect(passage()).toBe("");
});

it("counts down, never calls a time ahead that has passed, and asks for her once then", async () => {
  const frame = sample("port_fleet_under_way.json");
  const leg = shipOf(frame).voyage.legs[0]!;
  leg.due_ic = (frame["now_ic"] as number) + 100 * icRate();
  await open(frame);
  expect(passage()).toMatch(/arrives in 01:(39|40)/);
  await pass(50_000);
  expect(passage()).toMatch(/arrives in 00:(48|49|50)/);
  await pass(55_000);
  expect(passage()).toContain("due now");
  expect(asks()).toBe(0);
  // The answer says the same of her: something may hold her, and her time is over by it.
  server.frames["port.fleet"] = { ...server.frames["port.fleet"], now_ic: leg.due_ic + icRate() };
  await pass(120_000);
  expect(asks()).toBe(1);
  expect(passage()).toContain("due now");
  expect(server.commands).toEqual([]);
});

it("does not ask again and again when the answer is lost", async () => {
  const frame = sample("port_fleet_under_way.json");
  shipOf(frame).voyage.legs[0]!.due_ic = (frame["now_ic"] as number) + 10 * icRate();
  await open(frame);
  server.silent = true;
  await pass(300_000);
  // The store sends a request twice before it gives up.
  expect(asks()).toBeLessThanOrEqual(2);
  expect(passage()).toContain("due now");
});
