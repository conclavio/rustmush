// @vitest-environment jsdom
// The buttons near the chat (doc 53 unit CL.10b), against the recorded server.

import { cleanup, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import { LATENCY_MS, RecordedServer, sample } from "$lib/fixtures/recordedServer";
import { GATHER_MS } from "$lib/stores/portFeeds.svelte";
import SceneScreen from "./SceneScreen.svelte";
import SecondPressAsk from "./SecondPressAsk.svelte";

type Json = Record<string, unknown>;

let server: RecordedServer;
beforeEach(() => {
  vi.useFakeTimers();
  server = new RecordedServer();
  server.frames["port.jobs"] = sample("port_jobs_crew.json");
  render(SceneScreen, { props: { app: server.app, onCmd: () => {} } });
  render(SecondPressAsk, { props: { app: server.app } });
});
afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

const pass = async () => {
  await tick();
  vi.advanceTimersByTime(GATHER_MS + LATENCY_MS);
  await tick();
};
const offered = async (...ids: string[]) => {
  const rows = (sample("panel_offers.json")["offers"] as { rows: Json[] }).rows;
  const some = rows.filter(({ id }) => ids.some((start) => String(id).startsWith(start)));
  server.deliver("panel", { feed: "panel.offers", kind: "keyframe", data: { ...sample("panel_offers.json"), offers: { rows: some } } });
  await pass();
};
const press = async (name: string) => {
  screen.getByRole<HTMLButtonElement>("button", { name }).click();
  await tick();
};

it("asks with the figures, and the second press sends the server's line", async () => {
  await offered("hire_crew:#803");
  await press("Hire Rook Adeyemi (10.00cr an IC day)");
  expect(screen.getByRole("status").textContent).toContain("Hire Rook Adeyemi for 10.00cr an IC day");
  expect(server.commands).toEqual([]);
  await press("Confirm");
  expect(server.commands).toEqual(["+sortie/hire #803=ca1d3a514ffcbf9b60b954405a84b87e504f20dda472d976a2689440acee7f23"]);
});

it("a closed gate shows its reason, and a change of the row opens it", async () => {
  const board = (server.frames["port.jobs"]!["board"] as { rows: Json[] }).rows;
  Object.assign(board[0]!, { can_take: false, take_blocked_text: "You have a survey already." });
  await offered("accept_survey");
  const button = () => screen.getByRole<HTMLButtonElement>("button", { name: "Take Survey ahuna-a (500.00cr)" });
  expect(button().disabled).toBe(true);
  expect(screen.getByRole("region").textContent).toContain("You have a survey already.");
  Object.assign(board[0]!, { can_take: true, take_blocked_text: null });
  server.change("port.jobs/board");
  await pass();
  expect(button().disabled).toBe(false);
});

it("the cross takes the bar away, and a list without the offer does too", async () => {
  await offered("accept_fare");
  await offered();
  expect(screen.queryByRole("region")).toBeNull();
  await offered("accept_fare");
  await press("Dismiss chat offers");
  expect(screen.queryByRole("region")).toBeNull();
});
