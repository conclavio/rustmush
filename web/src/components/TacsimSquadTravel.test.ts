// @vitest-environment jsdom
// The journey, the checkpoints and what is held, in the Squad window on their feed (doc 53 unit CL.57a), against the
// server's own samples.
import { cleanup, fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import { LATENCY_MS, RecordedServer, sample } from "$lib/fixtures/recordedServer";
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
const press = async (name: string) => {
  await fireEvent.click(screen.getByRole("button", { name }));
  await pass();
};
const open = async () => {
  server.app.tacsim.openModal("squad");
  render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => server.app.submit(cmd) } });
  await fireEvent.click(screen.getByRole("button", { name: /^Travel/ }));
  await pass();
  server.commands.length = 0;
  server.asked.length = 0;
};
const squad = () => screen.getByRole("dialog", { name: "Squad and Captain's Log Desk" }).textContent!.replace(/\s+/g, " ");
const frame = () => server.frames["atlas.travel"]!;
const watch = () => frame()["watch"] as Row;
const asks = (section: string) => ({ feed: "atlas.travel", params: { sections: [section] } });
const list = (...rows: Row[]) => ({ rows, total: rows.length, truncated: false });

it("still has the watch, the order to wait and the hold after a reload, and ends each", async () => {
  await open();
  cleanup();
  start();
  await open();
  expect(squad()).toContain("You are not traveling.");
  expect(squad()).toContain("You watch Water Tower On the Studio Tour.Whatever comes along stops in front of you.");
  // The reason stands once for all of them.
  expect(squad().split("Watch Checkpoint: You are already staking a checkpoint out")).toHaveLength(2);
  expect(squad()).toContain("You wait for Ann If they come to where you are, you stop them.");
  expect(squad()).toContain("You hold Studio Tour Bus at Water Tower It lasts as long as somebody stays at the checkpoint.");
  expect(squad()).toContain("Hold Vehicle: The Studio Tour Bus is already stopped here.");

  await press("End Watch");
  await press("Stop Waiting");
  await press("Let Go");
  expect(server.commands).toEqual(["+stakeout/end", "+intercept/release #92", "+intercept/release #2"]);
  expect(server.asked).toEqual([asks("watch"), asks("watch"), asks("watch")]);
});

it("has no button for a passenger to turn back, and one for somebody on their own feet", async () => {
  server.frames["atlas.travel"] = sample("atlas_travel_passenger.json");
  await open();
  expect(squad()).toContain("Aboard the Studio Tour Bus, on the Studio Tour Stopped at Water Tower by Watcher");
  expect(screen.queryByRole("button", { name: /Turn Back|Stop Here/ })).toBeNull();

  Object.assign(frame()["journey"] as Row, { kind: "road", can_cancel: true, cancel_blocked_text: null });
  server.change("atlas.travel/journey");
  await pass();
  expect(server.asked).toEqual([asks("journey")]);
  expect(squad()).toContain("Stop Here leaves you on the road, where you are.");
  await press("Stop Here");
  expect(server.commands).toEqual(["+travel/cancel"]);
  expect(server.asked).toEqual([asks("journey"), asks("journey")]);
});

it("counts a hold down, and lets a vehicle and a checkpoint be taken from their gates", async () => {
  Object.assign(watch(), {
    watching: null, waiting_for: null,
    holding: list({ id: "#7", name: "Gil", at: "Depot", by: "intercept", ends_utc: (frame()["now_utc"] as number) + 600 }),
    checkpoints: list({ name: "Security Gate", ways: ["Studio Tour"], can_watch: true, watch_blocked_text: null }),
    vehicle_here: { id: "#2", name: "Studio Tour Bus", can_hold: true, hold_blocked_text: null },
  });
  await open();
  expect(squad()).toContain("You hold Gil at Depot It ends by itself in about");
  await pass(301_000);
  expect(squad()).toContain("It ends by itself in about 4m.");
  expect([server.commands, server.asked]).toEqual([[], []]);

  await press("Watch Checkpoint");
  await press("Hold Vehicle");
  expect(server.commands).toEqual(["+stakeout Security Gate", "+intercept #2"]);
});

it("keeps a typed name until the watch has it", async () => {
  await open();
  const whom = screen.getByLabelText<HTMLInputElement>("Traveler or vehicle to intercept");
  const send = () => screen.getByRole<HTMLButtonElement>("button", { name: "Intercept" });
  await fireEvent.input(whom, { target: { value: "gil" } });
  await fireEvent.click(send());
  await fireEvent.submit(whom.form!);
  expect([server.commands, send().disabled]).toEqual([["+intercept gil"], true]);
  server.deliver("sys", [{ text: "No such traveler." }]);
  await pass();
  expect([whom.value, send().disabled]).toEqual(["gil", false]);
  watch()["waiting_for"] = { id: "#7", name: "Gil" };
  await press("Intercept");
  expect(whom.value).toBe("");
  expect(squad()).toContain("You wait for Gil");
});
