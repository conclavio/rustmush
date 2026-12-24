// @vitest-environment jsdom
// The berth for a mind on the Works & Yard tab against a recorded server (doc 53 unit CL.36b). What its lines say is in
// `mindBerth.test.ts`. This holds what it asks for and what a press does.

import { cleanup, fireEvent, render, screen, within } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import TacsimPortModals from "./TacsimPortModals.svelte";
import { LATENCY_MS, RecordedServer } from "$lib/fixtures/recordedServer";
import { GATHER_MS } from "$lib/stores/portFeeds.svelte";

type Frame = Record<string, unknown>;
const HULLS = { feed: "port.fleet", params: { sections: ["hulls"] } };

let server: RecordedServer;
/** What was asked of the ships. The window asks for passages too. */
const asked = () => server.asked.filter(({ feed }) => feed === HULLS.feed);
const ship = (): Frame => (server.frames["port.fleet"]!["hulls"] as { rows: Frame[] }).rows[0]!;
const pass = async (): Promise<void> => {
  await tick();
  vi.advanceTimersByTime(GATHER_MS + LATENCY_MS);
  await tick();
};
const button = (name: string | RegExp): HTMLButtonElement => within(screen.getByLabelText("mind aboard")).getByRole("button", { name });

async function open(row: Frame): Promise<void> {
  Object.assign(ship(), row);
  server.app.tacsim.openModal("trade");
  render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => server.app.submit(cmd) } });
  await fireEvent.click(screen.getByRole("button", { name: "Works & Yard" }));
  await pass();
  server.commands.length = 0;
  server.asked.length = 0;
  await fireEvent.click(screen.getByRole("button", { name: "Ship Mind & Wrecks" }));
  await pass();
}

beforeEach(() => {
  vi.useFakeTimers();
  server = new RecordedServer();
});
afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

it("asks for the ships when it opens, and sends no command", async () => {
  await open({});
  expect(server.commands).toEqual([]);
  expect(asked()).toEqual([HULLS]);
  const name = String(ship()["hull_name"]);
  expect(screen.getByLabelText("mind aboard").textContent).toContain(`No mind is sealed aboard the ${name}.`);
  expect(button("Seal").disabled).toBe(true);
  expect(screen.getByLabelText("mind aboard").textContent).toContain(String(ship()["seal_blocked_text"]));
});

it("seals on the second press, which says what it does, and goes out once", async () => {
  await open({ can_seal: true, seal_blocked_text: null });
  await fireEvent.input(screen.getByLabelText("mind license number"), { target: { value: "21" } });
  await fireEvent.input(screen.getByLabelText("mind license organization"), { target: { value: "house_kestrel" } });
  const seal = button("Seal");
  await fireEvent.click(seal);
  expect(server.commands).toEqual([]);
  expect(seal.textContent).toContain(`Confirm: Seal license 21 aboard the ${String(ship()["hull_name"])} for house_kestrel: its mind takes her helm`);
  await fireEvent.click(seal);
  await fireEvent.click(seal);
  expect(server.commands).toEqual(["+ship/mind filed:21 org=house_kestrel go"]);
  await pass();
  expect(asked()).toEqual([HULLS, HULLS]);
});

it("unseals the mind that the feed names, and follows its hint", async () => {
  await open({ can_unseal: true, unseal_blocked_text: null, mind: { record_unreadable: false, state: "aboard", name: "Line <b>Sentry", license_id: 42, holds_hull: true } });
  expect(screen.getByLabelText("mind aboard").textContent).toContain("Line <b>Sentry is sealed aboard");
  await fireEvent.click(button("Unseal"));
  await fireEvent.click(button(/^Confirm: Unseal/));
  expect(server.commands).toEqual(["+ship/mind off go"]);
  await pass();
  Object.assign(ship(), { mind: { record_unreadable: false, state: "closing", name: null, license_id: null, holds_hull: true } });
  server.change("port.fleet/hulls");
  await pass();
  expect(screen.getByLabelText("mind aboard").textContent).toContain("is closing.");
});
