// @vitest-environment jsdom
/** The bars of the rigs that do something: from the frames of the server to the screen, and the buttons that are off meanwhile. */
import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { cleanup, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import { RecordedServer } from "$lib/fixtures/recordedServer";
import { hearIcRate } from "$lib/tacsim/icRate.svelte";
import Game from "./Game.svelte";
import RigProgress from "./RigProgress.svelte";
import TacsimPortModals from "./TacsimPortModals.svelte";
import TacsimSceneDeck from "./TacsimSceneDeck.svelte";

beforeEach(() => void vi.useFakeTimers({ toFake: ["Date", "performance", "setInterval", "clearInterval", "setTimeout", "clearTimeout"] }));
afterEach(() => {
  cleanup();
  vi.useRealTimers();
  hearIcRate(24);
});

// jsdom draws no `<dialog>`.
HTMLDialogElement.prototype.showModal ??= () => {};
HTMLDialogElement.prototype.close ??= () => {};

const NOW = 900_000;
const SCAN = { kind: "scan", started_ic: NOW, due_ic: NOW + 600 };
const MINE = { kind: "mine", started_ic: NOW, due_ic: NOW + 24 * 70, k: 2, cycles: 4, ore: "carbon ore" };

/** A room of the ship with number `hull`, or one ashore for null. */
const roomOf = (hull: number | null, rigs?: object[], ic = NOW, room = "bay") => ({
  id: "#7", name: "Salt Moth", desc: [], contents: [], exits: [],
  ambient: {
    ic_time: { unix: ic },
    ...(hull === null
      ? { atlas: { entry: "room.c07_exchange" } }
      : { tacsim: { mode: "interior", hull_id: `#${hull}`, hull_name: "Salt Moth", unit: "tacsim.unit.dray_p", room, docked: true, settled_pad: true, port: "ahuna_port", rigs } }),
  },
});
const OUT = [{ slot: 1, state: "out" }, { slot: 2, state: "out" }];

function boot(): RecordedServer {
  const server = new RecordedServer();
  server.deliver("hello", { proto: 1, server: "test", features: [], panels: ["tacsim.quests", "tv.status"] });
  return server;
}
const says = (server: RecordedServer, slot: number, doing: object | null, more: object = {}): void =>
  server.deliver("panel", { feed: "tv.status", kind: "keyframe", data: { rig: { slot, hull: 411, state: "out", doing, ...more } } });
const bars = (): string[] => screen.queryAllByRole("progressbar").map((it) => `${it.textContent!.trim().replace(/\s{2,}/g, " ")} ${it.getAttribute("aria-valuenow")}`);
const pass = async (seconds: number): Promise<void> => {
  vi.advanceTimersByTime(seconds * 1_000);
  await tick();
};

it("runs from the begin of an act to its end without a word from the server", async () => {
  const server = boot();
  server.deliver("room", roomOf(411, OUT));
  render(RigProgress, { props: { app: server.app } });
  expect(bars()).toEqual([]);

  says(server, 1, SCAN);
  await tick();
  expect(bars()).toEqual(["Rig 1: Scanning 0:25 left 0"]);
  await pass(10);
  expect(bars()).toEqual(["Rig 1: Scanning 0:15 left 40"]);
  await pass(60);
  expect(bars()).toEqual(["Rig 1: Scanning finishing 100"]);

  says(server, 1, null);
  await tick();
  expect(bars()).toEqual([]);
});

it("does not go back when the server corrects the clock, and begins anew with the next act", async () => {
  const server = boot();
  server.deliver("room", roomOf(411, OUT));
  render(RigProgress, { props: { app: server.app } });
  says(server, 1, SCAN);
  await tick();
  await pass(20);
  expect(bars()).toEqual(["Rig 1: Scanning 0:05 left 80"]);
  server.onmessage?.({ data: JSON.stringify({ seq: 0, ts: 20_001, t: "room", d: roomOf(411, OUT, NOW + 240) }) });
  await tick();
  expect(bars()).toEqual(["Rig 1: Scanning 0:15 left 80"]);
  says(server, 1, { ...SCAN, started_ic: NOW + 240, due_ic: NOW + 840 });
  await tick();
  expect(bars()).toEqual(["Rig 1: Scanning 0:25 left 0"]);
});

it("goes by the clock and the rate of every frame that has them", async () => {
  const server = boot();
  server.deliver("room", roomOf(411, OUT));
  render(RigProgress, { props: { app: server.app } });
  says(server, 1, SCAN);
  await tick();
  const panel = (data: object) => ({ t: "panel", d: { feed: "port.fleet", kind: "keyframe", data } });
  const sends = (ts: number, event: object): void => void server.onmessage?.({ data: JSON.stringify({ seq: 0, ts, ...event }) });
  // Staff let the clock run ahead: ten seconds at once.
  sends(1, { t: "reply", d: { id: 0, event: panel({ now_ic: NOW + 240, ic_rate: 24 }) } });
  await pass(1);
  expect(bars()).toEqual(["Rig 1: Scanning 0:14 left 44"]);
  sends(1_001, panel({ now_ic: NOW + 264, ic_rate: 48 }));
  await pass(1);
  expect(bars()).toEqual(["Rig 1: Scanning 0:06 left 52"]);
  sends(2_001, panel({ now_ic: NOW + 3_600, ic_rate: 48 }));
  await pass(1);
  expect(bars()).toEqual(["Rig 1: Scanning finishing 100"]);
});

it("goes by the begin of the next act when no other frame brings the clock", async () => {
  const server = boot();
  server.deliver("room", roomOf(411, OUT));
  render(RigProgress, { props: { app: server.app } });
  says(server, 1, SCAN);
  await tick();
  await pass(1);
  expect(bars()).toEqual(["Rig 1: Scanning 0:24 left 4"]);
  // Staff let the clock run ahead by 60 hours meanwhile.
  const later = NOW + 216_000;
  const data = { rig: { slot: 1, hull: 411, state: "out", doing: { ...SCAN, started_ic: later, due_ic: later + 600 } } };
  server.onmessage?.({ data: JSON.stringify({ seq: 0, ts: 1_001, t: "panel", d: { feed: "tv.status", kind: "keyframe", data } }) });
  await tick();
  expect(bars()).toEqual(["Rig 1: Scanning 0:25 left 0"]);
  await pass(10);
  expect(bars()).toEqual(["Rig 1: Scanning 0:15 left 40"]);
});

it("has a bar for each rig of the ship where the player is, also when the frame comes before the room", async () => {
  const server = boot();
  says(server, 2, MINE);
  says(server, 1, SCAN);
  // Rig 1 of another ship of the player.
  says(server, 1, { ...SCAN, kind: "drive" }, { hull: 500 });
  render(RigProgress, { props: { app: server.app } });
  expect(bars()).toEqual([]);
  server.deliver("room", roomOf(411, OUT));
  await tick();
  const both = ["Rig 1: Scanning 0:25 left 0", "Rig 2: Mining carbon ore, cycle 2 of 4 1:10 left 0"];
  expect(bars()).toEqual(both);
  // A crew member is not told which rigs she has.
  server.deliver("room", roomOf(411, undefined));
  await tick();
  expect(bars()).toEqual(both);
  server.deliver("room", roomOf(null));
  await tick();
  expect(bars()).toEqual([]);
  // Nor from the map of the site, which names no ship.
  const map = JSON.parse(readFileSync(resolve(process.cwd(), "src/lib/fixtures/site/site_map.json"), "utf8"));
  map.site.rigs[0].doing = SCAN;
  server.deliver("panel", { feed: "site.map", kind: "keyframe", data: map });
  await tick();
  expect(bars()).toEqual([]);
  server.deliver("room", roomOf(500, [{ slot: 1, state: "out" }]));
  await tick();
  expect(bars()).toEqual(["Rig 1: Driving 0:25 left 0"]);
  // That rig went back to the lessor.
  server.deliver("room", roomOf(500, []));
  await tick();
  expect(bars()).toEqual([]);
});

it("stands above the command box of the game, on each screen", async () => {
  const server = boot();
  server.deliver("room", roomOf(411, OUT));
  says(server, 1, SCAN);
  render(Game, { props: { app: server.app } });
  for (const id of ["scene", "channels", "sheet"]) {
    server.app.screens.active = id;
    await tick();
    expect(bars(), id).toEqual(["Rig 1: Scanning 0:25 left 0"]);
  }
});

it("turns off each button whose order the server would refuse", async () => {
  const server = boot();
  server.deliver("room", roomOf(411, [{ slot: 1, state: "bay" }]));
  const { app } = server;
  const onCmd = vi.fn();
  render(TacsimSceneDeck, { props: { app, onCmd } });
  app.tacsim.openModal("rig");
  render(TacsimPortModals, { props: { app, onCmd } });
  const orders = (): HTMLButtonElement[] => screen.getAllByRole<HTMLButtonElement>("button", { name: /Launch Rig 1|Recover Rig/ });
  expect(orders().length).toBeGreaterThan(1);
  expect(orders().filter((it) => it.disabled)).toEqual([]);

  says(server, 1, { ...MINE }, { state: "bay" });
  await tick();
  expect(orders().filter((it) => !it.disabled)).toEqual([]);
  expect(orders().map((it) => it.dataset["busy"] ?? it.textContent)).toEqual(orders().map(() => expect.stringContaining("Mining, 1:10")));
  says(server, 1, null, { state: "bay" });
  await tick();
  expect(orders().filter((it) => it.disabled)).toEqual([]);
});
