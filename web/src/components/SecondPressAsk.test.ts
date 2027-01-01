// @vitest-environment jsdom
// What the first press of a departure says (Q-53-7, the owner's ruling of 2026-12-26).
import { cleanup, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import { buy, planOf, sampledHulls, shipWith, step } from "$lib/fixtures/hulls";
import { LATENCY_MS, RecordedServer } from "$lib/fixtures/recordedServer";
import { GATHER_MS, PASSAGE_FEED } from "$lib/stores/portFeeds.svelte";
import SecondPressAsk from "./SecondPressAsk.svelte";

type Row = Record<string, unknown>;

beforeEach(() => {
  vi.useFakeTimers();
  vi.setSystemTime(new Date("2026-12-26T10:29:00Z"));
});
afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

const pass = async (): Promise<void> => {
  await tick();
  await vi.advanceTimersByTimeAsync(GATHER_MS + LATENCY_MS + 10);
  await tick();
};

function atBerth(hulls: unknown): RecordedServer {
  const server = new RecordedServer();
  const frame = server.frames[PASSAGE_FEED]!;
  server.frames[PASSAGE_FEED] = { ...frame, passage: { ...(frame["passage"] as Row), burn_t: 50, total_ic_secs: 347_044 } };
  server.frames["port.fleet"] = { ...server.frames["port.fleet"], hulls, params: { sections: ["hulls"] } };
  render(SecondPressAsk, { props: { app: server.app } });
  return server;
}
const FIGURES = "Ceres Freeport: 4.0 IC days, ~4h 01m real, there about 14:30 UTC today. Takes 50 of 108 t of fuel and 10 of 146 d of provisions. 1 t of fuel stays aboard for maneuvers.";

it("asks before she undocks, says what the voyage takes when the server has said it, and lets her out once", async () => {
  const server = atBerth(shipWith());
  const { app } = server;
  app.press("+ship/undock ceres");
  await tick();
  expect(screen.getByRole("status").textContent).toContain("takes her out now, and nobody can call her back");
  expect(screen.queryByText(FIGURES)).toBeNull();
  await pass();
  expect(screen.getByText(FIGURES)).toBeTruthy();
  expect(server.asked.filter((ask) => ask.feed === PASSAGE_FEED).map((ask) => ask.params)).toEqual([{ to: "ceres" }]);
  expect(server.commands).toEqual([]);

  // Another throttle is another act.
  app.press("+ship/undock ceres throttle=500");
  expect(server.commands).toEqual([]);
  app.press("+ship/undock ceres");
  // A minute later on the clock she would arrive a minute later, and it is the same act.
  vi.setSystemTime(Date.now() + 60_000);
  await tick();
  app.press("+ship/undock ceres");
  await pass();
  expect(server.commands).toEqual(["+ship/undock ceres"]);
  expect(screen.queryByRole("status")).toBeNull();
});

it("sends a line that the player typed at once", () => {
  const server = atBerth(shipWith());
  server.app.submit("+ship/undock ceres");
  expect(server.commands).toEqual(["+ship/undock ceres"]);
});

it("gives a filed departure the figures of this berth only when no other departure comes first", async () => {
  const planned = sampledHulls("port_fleet_plan") as { data: unknown };
  // While she does not leave at once, nobody can say when she arrives.
  const later = `At her load now: ${FIGURES.replace(", there about 14:30 UTC today", "")}`;
  const buys = step(1, "buy 2 metals", buy("metals", 2));
  for (const [hulls, figures] of [
    [shipWith(), FIGURES], [shipWith(planOf([])), FIGURES], [planned.data, null],
    [shipWith(planOf([buys])), later], [shipWith(planOf([], { state: "paused" })), later],
  ] as const) {
    const server = atBerth(hulls);
    server.app.press("+ship/order depart ceres");
    // One answer has the plan, and the next one the passage.
    await pass();
    await pass();
    expect(screen.getByRole("status").textContent).toContain("she leaves by herself when it is due");
    expect(screen.queryByText(/of 108 t of fuel/)?.textContent ?? null).toBe(figures);
    expect(server.asked.some((ask) => ask.feed === PASSAGE_FEED)).toBe(figures !== null);
    server.app.press("+ship/order depart ceres");
    expect(server.commands).toEqual(["+ship/order depart ceres"]);
    cleanup();
  }
});

it("shows no figures by a plan that changed while no window showed it", async () => {
  const server = atBerth(shipWith());
  const { portFeeds } = server.app;
  const close = portFeeds.show("port.fleet", ["hulls"]);
  await pass();
  close();
  const planned = sampledHulls("port_fleet_plan") as { data: unknown };
  server.frames["port.fleet"] = { ...server.frames["port.fleet"], hulls: planned.data };
  server.change("port.fleet/hulls");
  server.app.press("+ship/order depart ceres");
  await pass();
  await pass();
  expect(screen.getByRole("status").textContent).toContain("she leaves by herself when it is due");
  expect(server.asked.map((ask) => ask.feed)).toEqual(["port.fleet", "port.fleet"]);
});
