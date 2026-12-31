// @vitest-environment jsdom
// The shell asks where the ship is that the player is aboard, on every screen (doc 53 unit CL.32).
import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { cleanup, render } from "@testing-library/svelte";
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import { RecordedServer } from "$lib/fixtures/recordedServer";
import Game from "./Game.svelte";

const { cases } = JSON.parse(readFileSync(resolve(process.cwd(), "src/lib/fixtures/voyage_strip.json"), "utf8")) as {
  cases: { name: string; ship: Record<string, unknown> }[];
};
const shipOf = (name: string): Record<string, unknown> => cases.find((one) => one.name === name)!.ship;

// jsdom draws no dialog.
HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) {
  this.open = true;
};
HTMLDialogElement.prototype.close ??= function (this: HTMLDialogElement) {
  this.open = false;
};

beforeEach(() => vi.useFakeTimers({ now: 1_000_000 }));
afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

const room = (tacsim: object | null): object => ({
  id: tacsim ? "#201" : "#10",
  name: tacsim ? "Salt Moth — Bridge" : "Concourse",
  desc: [],
  contents: [],
  exits: [],
  ambient: tacsim ? { tacsim } : {},
});

it("asks for the ship alone while the player is aboard: on a hint, and once when her time has passed", async () => {
  const server = new RecordedServer();
  server.numbersInHeader = true;
  server.deliver("hello", { proto: 1, server: "test", features: [], panels: ["port.trade"] });
  const asks = (): unknown[] => server.asked.filter(({ feed }) => feed === "port.trade").map(({ params }) => params["sections"]);
  const show = (name: string): void => {
    server.frames["port.trade"] = { ...server.frames["port.trade"], ship: shipOf(name) };
  };
  show("on the first leg");
  render(Game, { props: { app: server.app } });
  await vi.advanceTimersByTimeAsync(1_000);
  expect(asks()).toEqual([]);

  const aboard = { mode: "interior", hull_id: "#411", hull_name: "Salt Moth", unit: "tacsim.unit.dray", room: "bridge" };
  server.deliver("room", room({ ...aboard, docked: false, settled_pad: false }));
  await vi.advanceTimersByTimeAsync(1_000);
  expect(asks()).toEqual([["ship"]]);

  server.change("port.trade/ship");
  await vi.advanceTimersByTimeAsync(1_000);
  expect(asks()).toHaveLength(2);

  // She has 82 seconds to go. Something on the way holds her, so she is still out when they have passed.
  await vi.advanceTimersByTimeAsync(80_000);
  expect(asks()).toHaveLength(2);
  server.frames["port.trade"] = {
    ...server.frames["port.trade"],
    ship: { ...shipOf("on the first leg"), voyage: { ...(shipOf("on the first leg")["voyage"] as object), eta_real_seconds: 0 } },
  };
  await vi.advanceTimersByTimeAsync(5_000);
  expect(asks()).toHaveLength(3);
  await vi.advanceTimersByTimeAsync(600_000);
  expect(asks()).toHaveLength(3);

  // Ashore nothing shows her.
  server.deliver("room", room(null));
  await vi.advanceTimersByTimeAsync(1_000);
  const before = asks().length;
  server.change("port.trade/ship");
  await vi.advanceTimersByTimeAsync(1_000);
  expect(asks()).toHaveLength(before);
  expect(server.commands).toEqual([]);
});
