// The void after friendly fire (doc 53 unit CL.38a): the server drops it at the next command, so nothing that nobody
// typed may go out while it is open.
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import { LATENCY_MS, RecordedServer, sample } from "../fixtures/recordedServer";
import { GATHER_MS } from "../stores/portFeeds.svelte";

const ANSWERED_MS = GATHER_MS + LATENCY_MS;
let server: RecordedServer;
type Fields = { void_offer: Record<string, unknown> | null };
const none = () => sample("port_operations.json")["active_fields"] as Fields;
const offered = () => sample("port_operations_field.json")["active_fields"] as Fields;

beforeEach(() => {
  vi.useFakeTimers();
  server = new RecordedServer();
  vi.advanceTimersByTime(ANSWERED_MS);
  server.asked.length = 0;
});
afterEach(() => vi.useRealTimers());

/** The server offers a void, and its hint says so. The sample ends ten IC minutes after the answer. */
function offer(): void {
  const operations = server.frames["port.operations"]!;
  operations["active_fields"] = offered();
  operations["now_ic"] = sample("port_operations_field.json")["now_ic"];
  server.change("port.operations/active_fields");
  vi.advanceTimersByTime(ANSWERED_MS);
}

it("asks for nothing until a hint names it, and holds the client's own questions while it is open", () => {
  const { app } = server;
  server.change("port.operations/license");
  vi.advanceTimersByTime(ANSWERED_MS);
  expect(server.asked).toEqual([]);

  offer();
  expect(app.voidOffer.open).toBe(true);
  app.submitUiQuery("+seat/list");
  app.tacsim.refreshTravelSeatsOrders("command", true);
  app.tacsim.openModal("sailing");
  expect(server.commands).toEqual([]);
  // To ask for a feed is no command.
  app.portFeeds.show("port.operations", ["rigs"]);
  vi.advanceTimersByTime(ANSWERED_MS);
  expect(app.voidOffer.open).toBe(true);
});

it("ends with the command that the player sends, and is asked for again after it", () => {
  const { app } = server;
  offer();
  server.asked.length = 0;
  server.frames["port.operations"]!["active_fields"] = none();
  app.tacsim.refreshTravelSeatsOrders("command");
  app.submit("+who");
  expect(app.voidOffer.open).toBe(false);
  // What the offer held back does not count as asked, so this is not too soon.
  app.tacsim.refreshTravelSeatsOrders("command");
  expect(server.commands).toEqual(["+who", "+seat/list"]);
  vi.advanceTimersByTime(ANSWERED_MS);
  expect(server.asked).toEqual([{ feed: "port.operations", params: { sections: ["active_fields"] } }]);

  for (const send of [() => app.mailSwitchFolder("sent"), () => app.helm("HEADING 90")]) {
    offer();
    expect(app.voidOffer.open).toBe(true);
    send();
    expect(app.voidOffer.open).toBe(false);
  }
});

it("runs out by the clock of the game, and asks once", () => {
  const { app } = server;
  offer();
  const { until_ic } = offered().void_offer as { until_ic: number };
  const now = sample("port_operations_field.json")["now_ic"] as number;
  server.asked.length = 0;
  server.frames["port.operations"]!["active_fields"] = none();
  vi.advanceTimersByTime(((until_ic - now) / 24) * 1_000 - ANSWERED_MS);
  expect(app.voidOffer.open).toBe(true);
  vi.advanceTimersByTime(ANSWERED_MS);
  expect(app.voidOffer.open).toBe(false);
  vi.advanceTimersByTime(60_000);
  expect(server.asked).toHaveLength(1);
});

it("is not another character's", () => {
  offer();
  server.login("#8");
  expect(server.app.voidOffer.open).toBe(false);
});
