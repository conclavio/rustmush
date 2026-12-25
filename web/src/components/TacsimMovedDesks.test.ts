// @vitest-environment jsdom
// A card of the trade window whose command only prints what a desk shows from its feed opens that desk (doc 53c §5.1).

import { cleanup, fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import { LATENCY_MS, RecordedServer } from "$lib/fixtures/recordedServer";
import { GATHER_MS } from "$lib/stores/portFeeds.svelte";

let server: RecordedServer;
const pass = async (): Promise<void> => {
  await tick();
  vi.advanceTimersByTime(GATHER_MS + LATENCY_MS);
  await tick();
};

beforeEach(() => {
  vi.useFakeTimers();
  server = new RecordedServer();
});
afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

async function press(label: string): Promise<void> {
  server.app.tacsim.openModal("trade");
  render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => server.app.submit(cmd) } });
  await fireEvent.click(screen.getByRole("button", { name: "Works & Yard" }));
  await fireEvent.click(screen.getByRole("button", { name: "Smelt & Route Advisor" }));
  await pass();
  server.commands.length = 0;
  server.asked.length = 0;
  await fireEvent.click(screen.getAllByRole("button", { name: label })[0]!);
  await pass();
}

it.each([
  ["Rig Status", "squad", "port.operations", "rigs"],
  ["Law Receipts", "squad", "port.network", "law_receipts"],
  ["Territory", "world", "port.network", "regions"],
])("%s opens the %s window on its tab, and sends nothing", async (label, modal, feed, section) => {
  await press(label);
  expect(server.commands).toEqual([]);
  expect(server.app.tacsim.activeModal).toBe(modal);
  const asked = server.asked.filter((ask) => ask.feed === feed).flatMap((ask) => ask.params["sections"] as string[]);
  expect(asked).toContain(section);
}, 60_000);

it("Market opens the board of the port, and sends nothing", async () => {
  await press("Market");
  expect(server.commands).toEqual([]);
  expect(server.app.tacsim.activeModal).toBe("trade");
  expect(screen.queryByLabelText("governed core shop")).toBeNull();
  expect(screen.getByLabelText("filter exchange listings")).toBeTruthy();
}, 60_000);

it("Claims opens the quarry, where the claims are, and sends nothing", async () => {
  server.deliver("hello", { proto: 1, server: "test", features: [], panels: ["site.map"] });
  await press("Claims");
  expect(server.commands).toEqual([]);
  expect(server.app.screens.active).toBe("quarry");
  expect(server.app.tacsim.activeModal).toBeNull();
}, 60_000);
